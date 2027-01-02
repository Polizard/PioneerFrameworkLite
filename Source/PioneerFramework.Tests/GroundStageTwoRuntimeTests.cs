using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using HarmonyLib;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 阶段二 S01/S04 运行时适配测试（不启动游戏、不建真实地图）：
    /// · CompGroundCraftFacility 的 capabilityTags → CraftCapabilities（含 CompCraftCapabilitySource 合并）；
    /// · GroundShipyardGate 整箭/设施公共门槛（CabinType/乘员容量/能力）；
    /// · RecoveredStageService：登记→报价→预留→消耗/释放/丢失失败；发射队列与回收件配对登记；
    /// · GroundFlowState / RecoveredStageService 的 Scribe 往返（停放实体与复用字段读档保留）；
    /// · CompCraftTransportUnit inspect：停放等待原因/订单关联/整级复用说明。
    /// 真实地图/寻路/回收实体落地/发射回收/读档重关联由游戏内人验（UNCHECKED）。
    /// </summary>
    public sealed class GroundStageTwoRuntimeTests
    {
        internal static readonly Dictionary<string, GroundPartInfo> Parts = new()
        {
            ["r-tank"] = new GroundPartInfo { category = "tank", massKg = 2000f, tankCapacityKg = 20000f, bounds = new Vector3(3f, 10f, 3f) },
            ["r-thruster"] = new GroundPartInfo { category = "thruster", massKg = 500f, bounds = new Vector3(2f, 4f, 2f) },
            ["r-control"] = new GroundPartInfo { category = "control", massKg = 100f, bounds = new Vector3(1f, 2f, 1f) },
            ["r-heavier"] = new GroundPartInfo { category = "misc", massKg = 300f, bounds = new Vector3(2f, 2f, 2f) },
            ["r-radiator"] = new GroundPartInfo { category = "radiator", massKg = 150f, bounds = new Vector3(6f, 2f, 1f) }
        };

        internal static GroundPartInfo? Lookup(string name)
            => Parts.TryGetValue(name, out GroundPartInfo info) ? info : (GroundPartInfo?)null;

        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly RecoveredStageService Recovery;
            public readonly GroundCraftService Ground;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Recovery = new RecoveredStageService(Game);
                Ground = new GroundCraftService(Game);
                Game.components = new List<GameComponent> { Recovery, Ground };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestDefs : IDisposable
        {
            private readonly ShipPartDef[] previousParts = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            private readonly ThingDef[] previousThings = DefDatabase<ThingDef>.AllDefsListForReading.ToArray();
            private readonly RocketRecoveryDef[] previousRecovery = DefDatabase<RocketRecoveryDef>.AllDefsListForReading.ToArray();

            public TestDefs()
            {
                DefDatabase<ShipPartDef>.Add(new ShipPartDef
                {
                    defName = "GateCrewPart", label = "船坞门槛测试乘员舱", category = "cabin", crewCapacity = 2f,
                    massKg = 300f, boundsX = 2f, boundsY = 2f, boundsZ = 2f
                });
            }

            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previousParts);
                DefDatabase<ThingDef>.Clear();
                DefDatabase<ThingDef>.Add(previousThings);
                DefDatabase<RocketRecoveryDef>.Clear();
                DefDatabase<RocketRecoveryDef>.Add(previousRecovery);
            }
        }

        private static CraftDesign StageSource(CraftHullSpec? hull = null)
        {
            var d = new CraftDesign
            {
                designId = "rt-stage-src", name = "旧型号运载器", kind = CraftKind.LaunchVehicle, revision = 3,
                hull = hull ?? new CraftHullSpec
                {
                    instanceId = "hull", bounds = new Vector3(6f, 4f, 6f), hasMap = false,
                    interfaces = new List<CraftPartInterfaceDef>
                    {
                        new() { id = "dock-a", kind = CraftMountKind.Docking, width = 2f, height = 2f }
                    }
                }
            };
            d.parts.Add(new PartPlacement { instanceId = "s-tank", defName = "r-tank", parentPartId = "hull", stageId = 1 });
            d.parts.Add(new PartPlacement { instanceId = "s-thr", defName = "r-thruster", parentPartId = "s-tank", stageId = 1 });
            return d;
        }

        private static CraftDesign TargetModel()
        {
            var d = new CraftDesign
            {
                designId = "rt-stage-tgt", name = "新型号运载器", kind = CraftKind.LaunchVehicle, revision = 1,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", bounds = new Vector3(8f, 5f, 8f), hasMap = false,
                    interfaces = new List<CraftPartInterfaceDef>
                    {
                        new() { id = "dock-a", kind = CraftMountKind.Docking, width = 3f, height = 3f }
                    }
                }
            };
            d.parts.Add(new PartPlacement { instanceId = "t-ctrl", defName = "r-control", parentPartId = "hull", stageId = 0 });
            d.parts.Add(new PartPlacement { instanceId = "t-rad", defName = "r-radiator", parentPartId = "hull", stageId = 0 });
            d.parts.Add(new PartPlacement { instanceId = "t-tank", defName = "r-tank", parentPartId = "hull", stageId = 1 });
            d.parts.Add(new PartPlacement { instanceId = "t-thr", defName = "r-thruster", parentPartId = "t-tank", stageId = 1 });
            return d;
        }

        private static RecoveredStageReuseOptions ReuseOptions() => new() { PartLookup = Lookup };

        /// <summary>ThingWithComps.comps 是私有字段：测试里按既有做法用 AccessTools 注入（不经过 ThingMaker）。</summary>
        private static void SetComps(ThingWithComps thing, params ThingComp[] comps)
            => AccessTools.Field(typeof(ThingWithComps), "comps").SetValue(thing, comps.ToList());

        [Fact]
        public void FacilityCapabilities_FromTagProps_AndCombinedWithCapabilitySource()
        {
            using var defs = new TestDefs();
            var thing = new ThingWithComps { def = new ThingDef { defName = "TestGroundFacility" } };
            var facility = new CompGroundCraftFacility
            {
                parent = thing,
                props = new CompProperties_GroundCraftFacility { capabilityTags = new List<string> { "Shipyard" } }
            };
            SetComps(thing, facility);
            Assert.Equal(CraftCapabilities.Shipyard, facility.Capabilities);
            Assert.True(facility.HasCapability(CraftCapabilities.Shipyard));
            Assert.False(facility.HasCapability(CraftCapabilities.DockHost));
            Assert.Equal(CraftCapabilities.Shipyard, GroundShipyardGate.CapabilitiesOf(thing));

            var source = new CompCraftCapabilitySource
            {
                parent = thing,
                props = new CompProperties_CraftCapabilitySource { capabilityTags = new List<string> { "DockHost" } }
            };
            SetComps(thing, facility, source);
            Assert.Equal(CraftCapabilities.Shipyard | CraftCapabilities.DockHost, facility.Capabilities);
            Assert.Equal(CraftCapabilities.Shipyard | CraftCapabilities.DockHost, GroundShipyardGate.CapabilitiesOf(thing));

            // 未知标签不凭空授予能力；无标签（普通 Foundry 默认）→ None。
            var plainThing = new ThingWithComps { def = new ThingDef { defName = "TestPlainFacility" } };
            var plain = new CompGroundCraftFacility
            {
                parent = plainThing,
                props = new CompProperties_GroundCraftFacility { capabilityTags = new List<string> { "NotACapability" } }
            };
            SetComps(plainThing, plain);
            Assert.Equal(CraftCapabilities.None, plain.Capabilities);
            Assert.False(plain.HasCapability(CraftCapabilities.Shipyard));
            Assert.Equal(CraftCapabilities.None, GroundShipyardGate.CapabilitiesOf(plainThing));
        }

        [Fact]
        public void WholeRocketGate_RequiresShipyardForSpacecraftCabin_AndUsesPartCrewCapacity()
        {
            using var defs = new TestDefs();
            Func<string, ShipPartDef?> catalog = name => DefDatabase<ShipPartDef>.GetNamedSilentFail(name);
            var spacecraft = new RocketDesignSpec { CabinType = RocketCabinType.Spacecraft, rocketDefName = "PF_Building_Rocket_Recoverable_Basic" };
            spacecraft.parts.Add(new DesignPartSpec { defName = "GateCrewPart", category = "cabin", quantity = 1, parallelCount = 2, stageId = 0 });
            Assert.Equal(4f, GroundShipyardGate.WholeRocketCrewCapacity(spacecraft, catalog), 3);
            Assert.True(GroundShipyardGate.WholeRocketRequiresShipyard(spacecraft));
            GroundManufacturingCheck none = GroundShipyardGate.CheckWholeRocketCapabilities(CraftCapabilities.None, spacecraft, catalog);
            Assert.False(none.allowed);
            Assert.Equal(CraftCapabilities.Shipyard, none.missing);
            Assert.Contains("乘员容量 4", none.reason);
            Assert.Contains("Shipyard", none.reason);
            GroundManufacturingCheck yard = GroundShipyardGate.CheckWholeRocketCapabilities(CraftCapabilities.Shipyard, spacecraft, catalog);
            Assert.True(yard.allowed);

            // 建筑入口（CompGroundCraftFacility/CompCraftCapabilitySource）：无能力建筑拒绝带图整箭；有 Shipyard 通过。
            var plainThing = new ThingWithComps { def = new ThingDef { defName = "TestPlainAssembler" } };
            Assert.False(GroundShipyardGate.CanBuildWholeRocket(plainThing, spacecraft, out string plainReason, catalog));
            Assert.Contains("船坞", plainReason);
            Assert.True(GroundShipyardGate.CanBuildWholeRocket(plainThing, new RocketDesignSpec { CabinType = RocketCabinType.None }, out string noneReason, catalog));
            Assert.Equal("", noneReason);
            var yardThing = new ThingWithComps { def = new ThingDef { defName = "TestShipyardAssembler" } };
            SetComps(yardThing, new CompGroundCraftFacility
            {
                parent = yardThing,
                props = new CompProperties_GroundCraftFacility { capabilityTags = new List<string> { "Shipyard" } }
            });
            Assert.True(GroundShipyardGate.CanBuildWholeRocket(yardThing, spacecraft, out string yardReason, catalog));
            Assert.Equal("", yardReason);
            // 无图整箭（CabinType.None）不必船坞（与 CrewedCraftRules 的无图路径一致）。
            Assert.False(GroundShipyardGate.WholeRocketRequiresShipyard(new RocketDesignSpec { CabinType = RocketCabinType.None }));
        }

        [Fact]
        public void RecoveredStageService_RegisterQuoteReserveConsumeReleaseLost()
        {
            using var world = new FakeGame();
            using var defs = new TestDefs();
            RecoveredStageService service = world.Recovery;
            CraftDesign source = StageSource();
            RecoveredStageRecord record = service.RegisterFromDesign(source, "测试回收一级", -1,
                sourceRocketDefName: "TestRocket", sourceRecoveryDefName: "TestRecovery",
                returnedThingDefName: "TestReturned", remainingFuelKg: 900f,
                resources: new[] { new RecoveredStageResourceEntry("Steel", 40f, "钢") });
            Assert.Equal(1, record.stageId);
            Assert.Equal(source.designId, record.sourceDesignId);
            Assert.Equal(2, record.partDefNames.Count);
            Assert.Equal(1, record.sourceStageId);
            Assert.NotNull(record.stageDesign);
            Assert.Equal(900f, record.remainingFuelKg, 3);
            Assert.Single(record.remainingResources);
            Assert.Equal(RecoveredStageStatus.Available, record.status);
            Assert.Equal("dock-a", Assert.Single(record.interfaces).id);

            CraftDesign target = TargetModel();
            RecoveredStageQuote quote = service.QuoteReuse(record.stageId, target, ReuseOptions());
            Assert.True(quote.compatible, quote.reason);
            Assert.Equal(2, quote.reusedParts.Count);
            Assert.Equal(2, quote.missingParts.Count);
            Assert.Equal(125f, quote.reusedWork, 3);
            Assert.Equal(82.5f, quote.remainingWork, 3);
            Assert.Equal(900f, quote.reusedFuelKg, 3);

            // 预留后不可被再次复用/预留；对账后状态保持。
            Assert.True(service.ReserveStage(record.stageId, 10, out string reserveReason), reserveReason);
            Assert.Equal(RecoveredStageStatus.Reserved, record.status);
            Assert.False(service.ReserveStage(record.stageId, 11, out string again));
            Assert.Contains("已被订单预留", again);
            RecoveredStageQuote reservedQuote = service.QuoteReuse(record.stageId, target, ReuseOptions());
            Assert.False(reservedQuote.compatible);
            Assert.Contains(reservedQuote.blockers, b => b.code == "stage-unavailable");

            var flow = new GroundFlowState();
            var order = new GroundCraftOrder
            {
                orderId = 10, role = GroundCraftRole.LaunchVehicle, recoveredStageId = record.stageId,
                reuseApplied = true, workRequiredFixed = true, stage = GroundOrderStage.Manufacturing, kitId = -1
            };
            flow.orders.Add(order);
            service.ReconcileWithFlow(flow, null);
            Assert.Equal(RecoveredStageStatus.Reserved, record.status);
            Assert.Equal(10, record.reservedByOrderId);

            // kit 生成：回收级 Consumed（不重复收费），回收级不可再用于新订单；预留订单完成后不释放。
            var kit = new GroundCraftKit { kitId = 5, orderId = 10, recoveredStageId = record.stageId, reuseApplied = true };
            flow.kits.Add(kit);
            order.kitId = 5;
            service.ReconcileWithFlow(flow, null);
            Assert.Equal(RecoveredStageStatus.Consumed, record.status);
            Assert.Equal(10, record.consumedByOrderId);
            Assert.Equal(-1, record.reservedByOrderId);
            service.ReconcileWithFlow(flow, null);
            Assert.Equal(RecoveredStageStatus.Consumed, record.status);

            // 取消/失败订单：预留释放回 Available。
            RecoveredStageRecord second = service.RegisterFromDesign(source, "第二件", -1);
            Assert.True(service.ReserveStage(second.stageId, 20, out _));
            var flow2 = new GroundFlowState();
            flow2.orders.Add(new GroundCraftOrder
            {
                orderId = 20, role = GroundCraftRole.LaunchVehicle, recoveredStageId = second.stageId,
                reuseApplied = true, stage = GroundOrderStage.Cancelled
            });
            service.ReconcileWithFlow(flow2, null);
            Assert.Equal(RecoveredStageStatus.Available, second.status);
            Assert.Equal(-1, second.reservedByOrderId);

            // 回收级丢失：预留订单明确失败并定位 recovered-stage。
            RecoveredStageRecord third = service.RegisterFromDesign(source, "第三件", -1);
            Assert.True(service.ReserveStage(third.stageId, 30, out _));
            third.status = RecoveredStageStatus.Lost;
            var flow3 = new GroundFlowState();
            var order30 = new GroundCraftOrder
            {
                orderId = 30, role = GroundCraftRole.LaunchVehicle, recoveredStageId = third.stageId,
                reuseApplied = true, stage = GroundOrderStage.Manufacturing, kitId = -1
            };
            flow3.orders.Add(order30);
            service.ReconcileWithFlow(flow3, null);
            Assert.Equal(GroundOrderStage.Failed, order30.stage);
            Assert.Equal($"recovered-stage:{third.stageId}", order30.failureTarget);
            Assert.Contains("已不可用", order30.failureReason);

            // 可废弃不可用件；被预留的不可废弃。
            Assert.False(service.DiscardStage(record.stageId, out _));
            RecoveredStageRecord fourth = service.RegisterFromDesign(source, "第四件", -1);
            Assert.True(service.DiscardStage(fourth.stageId, out string discardReason), discardReason);
            Assert.Equal(RecoveredStageStatus.Discarded, fourth.status);
        }

        [Fact]
        public void PendingLaunch_PairsWithReturnedBooster_AndReusesSourceDesign()
        {
            using var world = new FakeGame();
            using var defs = new TestDefs();
            var rocketDef = new ThingDef { defName = GroundRocketAdapterOptions.DefaultRocketDefName, label = "测试可回收火箭" };
            var returnedDef = new ThingDef { defName = "TestReturnedBooster", label = "测试回收一级" };
            DefDatabase<ThingDef>.Add(rocketDef);
            DefDatabase<ThingDef>.Add(returnedDef);
            DefDatabase<RocketRecoveryDef>.Add(new RocketRecoveryDef
            {
                defName = "TestRecovery", launchedRocketDef = rocketDef, returnedThingDef = returnedDef
            });

            RecoveredStageService service = world.Recovery;
            CraftDesign source = StageSource();
            var order = new GroundCraftOrder
            {
                orderId = 77, role = GroundCraftRole.RocketStack, designKind = CraftKind.LaunchVehicle,
                launcherDesign = GroundDesignCopy.Clone(source), stage = GroundOrderStage.LaunchTriggered
            };
            service.NotifyLaunchTriggered(order, null);
            Assert.Single(service.State.pendingLaunches);
            Assert.Equal(77, service.State.pendingLaunches[0].orderId);

            var thing = new ThingWithComps { def = returnedDef, Position = new IntVec3(3, 0, 4) };
            var comp = new CompReturnedBooster { parent = thing };
            SetComps(thing, comp);
            Assert.True(service.TryRegisterReturnedBooster(thing, out RecoveredStageRecord? registered, out string error), error);
            Assert.NotNull(registered);
            Assert.Empty(service.State.pendingLaunches);
            Assert.Equal(comp.recoveredStageId, registered!.stageId);
            Assert.Equal(source.designId, registered.sourceDesignId);
            Assert.Equal(source.name, registered.sourceDesignName);
            Assert.Equal(3, registered.sourceDesignRevision);
            Assert.Equal(rocketDef.defName, registered.sourceRocketDefName);
            Assert.Equal("TestRecovery", registered.sourceRecoveryDefName);
            Assert.Equal("TestReturnedBooster", registered.returnedThingDefName);
            Assert.Equal(2, registered.partDefNames.Count);
            Assert.Equal(RecoveredStageStatus.Available, registered.status);
            Assert.Same(registered, service.GetStageForThing(thing));
            // 幂等：再次登记不重复建记录。
            Assert.True(service.TryRegisterReturnedBooster(thing, out RecoveredStageRecord? again, out _));
            Assert.Same(registered, again);
            Assert.Single(service.Stages);
            // inspect 说明成品身份/接口/资源。
            Assert.Contains("回收一级", comp.CompInspectStringExtra());
            Assert.Contains("dock-a", comp.CompInspectStringExtra());
            // 登记后可对另一型号整级复用。
            RecoveredStageQuote quote = service.QuoteReuse(registered.stageId, TargetModel(), ReuseOptions());
            Assert.True(quote.compatible, quote.reason);
            Assert.Equal(2, quote.reusedParts.Count);
        }

        [Fact]
        public void TransportUnitInspect_ShowsParkedWaitingReason_OrderAssociation_AndReuse()
        {
            using var world = new FakeGame();
            using var defs = new TestDefs();
            GroundCraftService ground = world.Ground;
            var order = new GroundCraftOrder
            {
                orderId = 4, role = GroundCraftRole.LaunchVehicle, designKind = CraftKind.LaunchVehicle,
                designName = "待运飞船", stage = GroundOrderStage.AwaitingTransport, kitId = 8,
                waitingReason = "未找到可用总装设施（等待建造）", recoveredStageId = 2, reuseApplied = true,
                reuseReusedPartCount = 2, reuseMissingPartCount = 1, reuseWorkSaved = 125f, workRequired = 60f,
                workRequiredFixed = true,
                reuseSummary = "回收一级 #2 可整级复用：复用 2 件（免工时 125），缺失 1 件（需工时 60）"
            };
            var kit = new GroundCraftKit
            {
                kitId = 8, orderId = 4, role = GroundCraftRole.LaunchVehicle, label = "待运飞船",
                state = GroundKitState.Ready, recoveredStageId = 2, reuseApplied = true,
                reuseReusedPartCount = 2, reuseMissingPartCount = 1, reuseWorkSaved = 125f, reuseSummary = order.reuseSummary
            };
            var tr = new GroundTransportState
            {
                transportId = 12, orderId = 4, kitId = 8, role = GroundCraftRole.LaunchVehicle, label = "待运飞船",
                mapId = 1, fromFacilityId = 10, toFacilityId = 10, destination = GroundTransportDestination.FinalAssembly,
                plan = GroundTransportPlan.FromCells(new[] { new GroundCell(2, 2) }, 1), parked = true, active = false
            };
            ground.State.orders.Add(order);
            ground.State.kits.Add(kit);
            ground.State.transports.Add(tr);

            var unit = new CompCraftTransportUnit
            {
                parent = new ThingWithComps { def = new ThingDef { defName = "PF_GroundTransportUnit" } }
            };
            unit.Bind(tr);
            string inspect = unit.CompInspectStringExtra();
            Assert.Contains("转运物：运载器", inspect);
            Assert.Contains("订单 #4", inspect);
            Assert.Contains("停放等待转运", inspect);
            Assert.Contains("未找到可用总装设施", inspect);
            Assert.Contains("整级复用", inspect);
            Assert.Contains("回收一级 #2", inspect);
        }

        [Fact]
        public void GroundFlowState_ScribeRoundTrip_PreservesParkedTransport_AndReuseFields()
        {
            string path = Path.Combine(Path.GetTempPath(), "pfl-groundstage2-" + Guid.NewGuid().ToString("N") + ".rws");
            Game previousGame = Current.Game;
            try
            {
                CraftDesign target = TargetModel();
                var state = new GroundFlowState { currentTick = 19, nextOrderId = 5, nextKitId = 9, nextTransportId = 13 };
                var order = new GroundCraftOrder
                {
                    orderId = 4, groupId = -1, role = GroundCraftRole.LaunchVehicle, designKind = CraftKind.LaunchVehicle,
                    designId = target.designId, designName = target.name, design = target, designRevision = 3,
                    stage = GroundOrderStage.AwaitingTransport, foundryFacilityId = 10, kitId = 8,
                    workRequired = 82.5f, workDone = 82.5f, workRequiredFixed = true,
                    requiredCapabilities = CraftCapabilities.None, designCrewCapacity = 0f,
                    recoveredStageId = 7, reuseApplied = true, reuseWorkSaved = 125f,
                    reuseReusedPartCount = 2, reuseMissingPartCount = 2,
                    reuseSummary = "回收一级 #7 可整级复用：复用 2 件（免工时 125），缺失 2 件（需工时 82.5）",
                    waitingReason = "未找到可用总装设施（等待建造）", parkedTransportId = 12,
                    stageChangedTick = 17, createdTick = 10
                };
                var kit = new GroundCraftKit
                {
                    kitId = 8, orderId = 4, role = GroundCraftRole.LaunchVehicle, kind = CraftKind.LaunchVehicle,
                    designId = target.designId, designName = target.name, label = target.name, partCount = 4,
                    state = GroundKitState.Ready, lastFacilityId = 10, lastCellX = 2, lastCellZ = 2, mapId = 1,
                    sourceOrderId = 4, recoveredStageId = 7, reuseApplied = true, reuseWorkSaved = 125f,
                    reuseReusedPartCount = 2, reuseMissingPartCount = 2, reuseSummary = order.reuseSummary
                };
                var tr = new GroundTransportState
                {
                    transportId = 12, orderId = 4, kitId = 8, role = GroundCraftRole.LaunchVehicle, label = target.name,
                    mapId = 1, fromFacilityId = 10, toFacilityId = 10, destination = GroundTransportDestination.FinalAssembly,
                    plan = GroundTransportPlan.FromCells(new[] { new GroundCell(2, 2) }, 1), parked = true, active = false
                };
                state.orders.Add(order);
                state.kits.Add(kit);
                state.transports.Add(tr);

                Scribe.saver.InitSaving(path, "groundFlow");
                state.ExposeData();
                Scribe.saver.FinalizeSaving();
                Assert.True(File.Exists(path));

                var loaded = new GroundFlowState();
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                GroundCraftOrder lo = Assert.Single(loaded.orders);
                Assert.Equal(4, lo.orderId);
                Assert.Equal(GroundOrderStage.AwaitingTransport, lo.stage);
                Assert.Equal(82.5f, lo.workRequired, 3);
                Assert.True(lo.workRequiredFixed);
                Assert.Equal(7, lo.recoveredStageId);
                Assert.True(lo.reuseApplied);
                Assert.Equal(125f, lo.reuseWorkSaved, 3);
                Assert.Equal(2, lo.reuseReusedPartCount);
                Assert.Equal(2, lo.reuseMissingPartCount);
                Assert.Contains("可整级复用", lo.reuseSummary);
                Assert.Equal(12, lo.parkedTransportId);
                Assert.Equal(GroundCraftRole.LaunchVehicle, lo.role);
                Assert.NotNull(lo.design);
                Assert.Equal(4, lo.design!.parts.Count);
                GroundCraftKit lk = Assert.Single(loaded.kits);
                Assert.True(lk.reuseApplied);
                Assert.Equal(7, lk.recoveredStageId);
                Assert.Equal(2, lk.reuseReusedPartCount);
                Assert.Equal(2, lk.reuseMissingPartCount);
                Assert.Equal(125f, lk.reuseWorkSaved, 3);
                GroundTransportState lt = Assert.Single(loaded.transports);
                Assert.True(lt.parked);
                Assert.False(lt.active);
                Assert.Equal(12, lt.transportId);
                Assert.Equal(4, lt.orderId);
                Assert.Equal(8, lt.kitId);
                Assert.Equal((2, 2), (lt.plan.Current.x, lt.plan.Current.z));
                Assert.Equal(loaded.nextOrderId, 5);
                Assert.Equal(loaded.nextTransportId, 13);
            }
            finally
            {
                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                Current.Game = previousGame;
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void RecoveredStageService_ScribeRoundTrip_PreservesIdentityResourcesAndDesign()
        {
            string path = Path.Combine(Path.GetTempPath(), "pfl-recoveredstage-" + Guid.NewGuid().ToString("N") + ".rws");
            Game previousGame = Current.Game;
            try
            {
                using var world = new FakeGame();
                using var defs = new TestDefs();
                RecoveredStageService service = world.Recovery;
                CraftDesign source = StageSource();
                RecoveredStageRecord record = service.RegisterFromDesign(source, "可复用回收一级", -1,
                    sourceRocketDefName: "TestRocket", sourceRecoveryDefName: "TestRecovery",
                    returnedThingDefName: "TestReturned", remainingFuelKg: 450f,
                    resources: new[] { new RecoveredStageResourceEntry("Steel", 25f, "钢") });
                record.returnedThingId = 4321;
                record.mapId = 2;
                record.cellX = 15;
                record.cellZ = 16;
                service.State.pendingLaunches.Add(new RecoveredStagePendingLaunch
                {
                    pendingId = 3, orderId = 99, rocketDefName = "PF_Building_Rocket_Recoverable_Basic",
                    stageDesign = GroundDesignCopy.Clone(source), createdTick = 50, notes = "pending"
                });

                Scribe.saver.InitSaving(path, "recoveredStageState");
                service.ExposeData();
                Scribe.saver.FinalizeSaving();
                Assert.True(File.Exists(path));

                var loaded = new RecoveredStageService(world.Game);
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.NotNull(loaded.State);
                RecoveredStageRecord lr = Assert.Single(loaded.State.stages);
                Assert.Equal(record.stageId, lr.stageId);
                Assert.Equal("可复用回收一级", lr.label);
                Assert.Equal("TestRocket", lr.sourceRocketDefName);
                Assert.Equal("TestRecovery", lr.sourceRecoveryDefName);
                Assert.Equal("TestReturned", lr.returnedThingDefName);
                Assert.Equal(4321, lr.returnedThingId);
                Assert.Equal(2, lr.mapId);
                Assert.Equal(15, lr.cellX);
                Assert.Equal(450f, lr.remainingFuelKg, 3);
                Assert.Equal(RecoveredStageStatus.Available, lr.status);
                Assert.Equal(1, lr.sourceStageId);
                Assert.Equal(2, lr.partDefNames.Count);
                Assert.Equal("dock-a", Assert.Single(lr.interfaces).id);
                Assert.Single(lr.remainingResources);
                Assert.Equal("Steel", lr.remainingResources[0].defName);
                Assert.Equal(25f, lr.remainingResources[0].amount, 3);
                Assert.NotNull(lr.stageDesign);
                Assert.Equal(source.designId, lr.stageDesign!.designId);
                Assert.Equal(2, lr.stageDesign.parts.Count);
                // 读档后仍可整级复用报价（来源设计/接口/Part 定义完整保留）。
                RecoveredStageQuote quote = loaded.QuoteReuse(lr.stageId, TargetModel(), ReuseOptions());
                Assert.True(quote.compatible, quote.reason);
                Assert.Equal(2, quote.reusedParts.Count);
                Assert.Equal(450f, quote.reusedFuelKg, 3);
                RecoveredStagePendingLaunch lp = Assert.Single(loaded.State.pendingLaunches);
                Assert.Equal(3, lp.pendingId);
                Assert.Equal(99, lp.orderId);
                Assert.NotNull(lp.stageDesign);
                Assert.Equal(2, lp.stageDesign!.parts.Count);
            }
            finally
            {
                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                Current.Game = previousGame;
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
