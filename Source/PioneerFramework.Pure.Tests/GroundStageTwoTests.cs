using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.ShipCoreTests
{
    internal static class StageTwoTestKit
    {
        internal static readonly Dictionary<string, GroundPartInfo> Parts = new()
        {
            ["tank"] = new GroundPartInfo { category = "tank", massKg = 2000f, tankCapacityKg = 20000f, bounds = new Vector3(3f, 10f, 3f) },
            ["thruster"] = new GroundPartInfo { category = "thruster", massKg = 500f, bounds = new Vector3(2f, 4f, 2f) },
            ["control"] = new GroundPartInfo { category = "control", massKg = 100f, bounds = new Vector3(1f, 2f, 1f) },
            ["mount"] = new GroundPartInfo { category = "misc", massKg = 80f, bounds = new Vector3(2f, 1f, 2f) },
            ["heavy"] = new GroundPartInfo { category = "misc", massKg = 300f, bounds = new Vector3(2f, 2f, 2f) },
            ["radiator"] = new GroundPartInfo { category = "radiator", massKg = 150f, bounds = new Vector3(6f, 2f, 1f), folds = true },
            ["crew"] = new GroundPartInfo { category = "cabin", massKg = 400f, bounds = new Vector3(2f, 2f, 2f), crewCapacity = 4f }
        };

        internal static GroundPartInfo? Lookup(string name)
            => Parts.TryGetValue(name, out GroundPartInfo info) ? info : (GroundPartInfo?)null;

        internal static GroundCraftOrder? Order(GroundFlowState state, GroundFlowTestHost host, CraftDesign design,
            GroundCraftRole role, float work = 1f, bool standalone = false,
            Func<string, GroundPartInfo?>? lookup = null, RecoveredStageQuote? quote = null, int stageId = -1)
            => GroundFlowEngine.CreateOrder(state, host, design, role, 10, out _, standalone: standalone,
                workRequired: work, partLookup: lookup ?? Lookup, reuseQuote: quote, recoveredStageId: stageId);

        internal static CraftHullSpec Hull(float x, float y, float z, CraftPartInterfaceDef[]? interfaces = null)
            => new()
            {
                instanceId = "hull", bounds = new Vector3(x, y, z), hasMap = false,
                interfaces = interfaces != null ? interfaces.ToList() : new List<CraftPartInterfaceDef>()
            };

        internal static CraftPartInterfaceDef Dock(string id, float width = 2f, float height = 2f)
            => new() { id = id, kind = CraftMountKind.Docking, width = width, height = height };

        /// <summary>回收一级来源：单级运载器（tank + thruster 在 stage 1）。</summary>
        internal static CraftDesign StageSource(CraftHullSpec? hull = null)
        {
            var d = new CraftDesign
            {
                designId = "lv-stage-src", name = "旧型号运载器", kind = CraftKind.LaunchVehicle, revision = 2,
                hull = hull ?? Hull(6f, 4f, 6f)
            };
            d.parts.Add(new PartPlacement { instanceId = "src-tank", defName = "tank", parentPartId = "hull", stageId = 1, localPosition = new Vector3(0f, 0f, 0f) });
            d.parts.Add(new PartPlacement { instanceId = "src-thr", defName = "thruster", parentPartId = "src-tank", parentInterfaceId = "surface+x", stageId = 1, localPosition = new Vector3(0f, 0f, -3f) });
            return d;
        }

        /// <summary>另一型号目标：一级（stage 1）与来源同 Part 定义；上面级（stage 0）为缺失件。实例 id 与来源不同。</summary>
        internal static CraftDesign TargetModel(CraftHullSpec? hull = null, bool upperStage = true, bool sameStageDefs = true)
        {
            var d = new CraftDesign
            {
                designId = "lv-target", name = "新型号运载器", kind = CraftKind.LaunchVehicle, revision = 1,
                hull = hull ?? Hull(8f, 5f, 8f)
            };
            if (upperStage)
            {
                d.parts.Add(new PartPlacement { instanceId = "tgt-ctrl", defName = "control", parentPartId = "hull", stageId = 0 });
                d.parts.Add(new PartPlacement { instanceId = "tgt-rad", defName = "radiator", parentPartId = "hull", stageId = 0 });
            }
            d.parts.Add(new PartPlacement { instanceId = "tgt-tank", defName = "tank", parentPartId = "hull", stageId = 1 });
            d.parts.Add(new PartPlacement
            {
                instanceId = "tgt-thr", defName = sameStageDefs ? "thruster" : "heavy", parentPartId = "tgt-tank",
                parentInterfaceId = "surface+x", stageId = 1
            });
            return d;
        }

        /// <summary>带图载人载荷设计（Payload + hasMap + crewCapacity>0）：阶段二 Shipyard 例外条款的对象。</summary>
        internal static CraftDesign MapCrewedPayload()
        {
            var d = new CraftDesign
            {
                designId = "map-crewed-payload", name = "带图载人载荷", kind = CraftKind.Payload, revision = 1,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", bounds = new Vector3(8f, 4f, 8f), hasMap = true, mapWidth = 12, mapHeight = 12
                }
            };
            d.parts.Add(new PartPlacement { instanceId = "cabin", defName = "crew", parentPartId = "hull", stageId = 0 });
            return d;
        }

        internal static CraftDesign MaplessCrewedShip()
        {
            var d = new CraftDesign
            {
                designId = "mapless-crewed", name = "无图载人艇", kind = CraftKind.Ship, revision = 1,
                hull = new CraftHullSpec { instanceId = "hull", bounds = new Vector3(5f, 3f, 6f), hasMap = false }
            };
            d.parts.Add(new PartPlacement { instanceId = "cabin", defName = "crew", parentPartId = "hull", stageId = 0 });
            d.parts.Add(new PartPlacement { instanceId = "tank", defName = "tank", parentPartId = "hull", stageId = 0 });
            d.parts.Add(new PartPlacement { instanceId = "thr", defName = "thruster", parentPartId = "tank", stageId = 0 });
            return d;
        }
    }

    /// <summary>S01 地表船坞门槛纯核：带图船/站/载人飞船必须 Shipyard；无图核心舱/无图载人艇/载荷可用普通 Foundry；制造中能力变化安全失败。</summary>
    public sealed class GroundStageTwoGateTests
    {
        private static (GroundFlowState state, GroundFlowTestHost host) World(CraftCapabilities foundryCaps, bool capabilitiesKnown = true)
        {
            var state = new GroundFlowState();
            var host = new GroundFlowTestHost();
            GroundFacilityInfo foundry = host.AddFacility(10, GroundFacilityRole.Foundry, 2, 2, workPerSecond: 60f, ticksPerCell: 2);
            foundry.label = "测试制造车间";
            foundry.capabilitiesKnown = capabilitiesKnown;
            foundry.capabilities = foundryCaps;
            host.AddFacility(20, GroundFacilityRole.FinalAssembly, 10, 2, ticksPerCell: 2);
            host.AddFacility(30, GroundFacilityRole.LaunchPad, 20, 2, ticksPerCell: 2);
            return (state, host);
        }

        [Fact]
        public void MapShip_RequiresShipyard_RejectedAtPlainFoundry_AcceptedAtShipyard()
        {
            CraftDesign ship = GroundFlowAdapterTests.ShipDesign();
            Assert.True(ship.hull.hasMap);
            (GroundFlowState plainState, GroundFlowTestHost plainHost) = World(CraftCapabilities.None);
            GroundCraftOrder? rejected = GroundFlowEngine.CreateOrder(plainState, plainHost, ship, GroundCraftRole.Ship, 10, out string error);
            Assert.Null(rejected);
            Assert.Contains("船坞", error);
            Assert.Contains("Shipyard", error);
            Assert.Contains("缺少能力", error);
            Assert.Empty(plainState.orders);

            (GroundFlowState yardState, GroundFlowTestHost yardHost) = World(CraftCapabilities.Shipyard);
            GroundCraftOrder? accepted = GroundFlowEngine.CreateOrder(yardState, yardHost, ship, GroundCraftRole.Ship, 10, out string ok,
                workRequired: 2f, partLookup: StageTwoTestKit.Lookup);
            Assert.NotNull(accepted);
            Assert.Equal("", ok);
            Assert.Equal(CraftCapabilities.Shipyard, accepted!.requiredCapabilities);
            // 船坞能力设施可正常开工并完成制造。
            GroundFlowEngine.Tick(yardState, yardHost, 1);
            Assert.Equal(GroundOrderStage.Manufacturing, accepted.stage);
            GroundFlowEngine.Tick(yardState, yardHost, 2);
            Assert.Equal(GroundOrderStage.AwaitingTransport, accepted.stage);
            Assert.NotNull(yardState.FindKit(accepted.kitId));
        }

        [Fact]
        public void MapCrewedPayload_UsesDesignCrewCapacity_NotKindOnly()
        {
            CraftDesign payload = StageTwoTestKit.MapCrewedPayload();
            Assert.True(payload.hull.hasMap);
            // 乘员容量来自 Part 的 ShipPartDef.crewCapacity=4 ⇒ 带图载人载荷按带图载人航天器处理，要求 Shipyard。
            (GroundFlowState plainState, GroundFlowTestHost plainHost) = World(CraftCapabilities.None);
            GroundCraftOrder? rejected = GroundFlowEngine.CreateOrder(plainState, plainHost, payload, GroundCraftRole.Payload, 10,
                out string error, partLookup: StageTwoTestKit.Lookup);
            Assert.Null(rejected);
            Assert.Contains("乘员容量 4", error);
            Assert.Contains("Shipyard", error);

            // 同一设计若目录未声明乘员容量（缺 Def/0），带图纯载荷不在此列 ⇒ 普通 Foundry 允许（不偷改 hasMap）。
            Func<string, GroundPartInfo?> noCrew = name =>
            {
                GroundPartInfo? info = StageTwoTestKit.Lookup(name);
                if (!info.HasValue) return null;
                GroundPartInfo copy = info.Value;
                copy.crewCapacity = 0f;
                return copy;
            };
            GroundCraftOrder? allowed = GroundFlowEngine.CreateOrder(plainState, plainHost, payload, GroundCraftRole.Payload, 10,
                out string ok, partLookup: noCrew);
            Assert.NotNull(allowed);
            Assert.Equal("", ok);
            Assert.Equal(CraftCapabilities.None, allowed!.requiredCapabilities);
        }

        [Fact]
        public void MaplessCrewedCraft_AndCoreModulePayload_AreAllowedAtPlainFoundry()
        {
            (GroundFlowState state, GroundFlowTestHost host) = World(CraftCapabilities.None);
            CraftDesign maplessCrewed = StageTwoTestKit.MaplessCrewedShip();
            Assert.False(maplessCrewed.hull.hasMap);
            GroundCraftOrder? crewOrder = GroundFlowEngine.CreateOrder(state, host, maplessCrewed, GroundCraftRole.Ship, 10,
                out string crewErr, workRequired: 1f, partLookup: StageTwoTestKit.Lookup);
            Assert.NotNull(crewOrder);
            Assert.Equal("", crewErr);
            Assert.Equal(CraftCapabilities.None, crewOrder!.requiredCapabilities);
            // 无图核心舱/载荷：同样不要求船坞。
            CraftDesign satellite = GroundFlowAdapterTests.PurePartSatellite();
            GroundCraftOrder? satOrder = GroundFlowEngine.CreateOrder(state, host, satellite, GroundCraftRole.Payload, 10,
                out string satErr, workRequired: 1f, partLookup: StageTwoTestKit.Lookup);
            Assert.NotNull(satOrder);
            Assert.Equal("", satErr);
            Assert.Equal(CraftCapabilities.None, satOrder!.requiredCapabilities);
            // 普通 Foundry 下三张订单都能走到待转运。
            GroundFlowEngine.Tick(state, host, 2);
            Assert.Equal(GroundOrderStage.AwaitingTransport, crewOrder.stage);
            Assert.Equal(GroundOrderStage.AwaitingTransport, satOrder.stage);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, crewOrder.stage);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, satOrder.stage);
        }

        [Fact]
        public void LosingShipyardDuringManufacturing_FailsWithReason_AndResumesAfterRestore()
        {
            CraftDesign ship = GroundFlowAdapterTests.ShipDesign();
            (GroundFlowState state, GroundFlowTestHost host) = World(CraftCapabilities.Shipyard);
            GroundCraftOrder order = GroundFlowEngine.CreateOrder(state, host, ship, GroundCraftRole.Ship, 10, out _,
                workRequired: 2f, partLookup: StageTwoTestKit.Lookup)!;
            Assert.NotNull(order);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.Manufacturing, order.stage);
            GroundFlowEngine.Tick(state, host, 1); // 推进 1 工时
            Assert.Equal(1f, order.workDone, 3);

            host.Facilities[10].capabilities = CraftCapabilities.None; // 设施失去船坞能力（拆设备/覆写 tags）
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.Failed, order.stage);
            Assert.Contains("制造中设施能力变化", order.failureReason);
            Assert.Contains("Shipyard", order.failureReason);
            Assert.Equal("facility:10:capability:Shipyard", order.failureTarget);
            Assert.Equal(1f, order.workDone, 3); // 已投入工时保留
            Assert.Null(state.FindKit(order.kitId)); // 不生成 kit、不重复收费

            host.Facilities[10].capabilities = CraftCapabilities.Shipyard; // 补足能力后重试
            Assert.True(GroundFlowEngine.RetryOrder(state, host, order.orderId, out string retryWhy), retryWhy);
            Assert.Equal(GroundOrderStage.Manufacturing, order.stage);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            Assert.NotNull(state.FindKit(order.kitId));
            Assert.Equal(2f, order.workDone, 3); // 继续用剩余工时完成，不重头收费
        }

        [Fact]
        public void LegacyPureFacilitySnapshot_WithoutCapabilityInfo_DoesNotBreakExistingHosts()
        {
            // 既有 GroundFlowCoreTests 的假设施不填 capabilitiesKnown（旧纯核宿主）：保留兼容、不拦截；
            // 运行时 CompGroundCraftFacility.DescribeFacility 始终 capabilitiesKnown=true（见运行时测试）。
            CraftDesign ship = GroundFlowAdapterTests.ShipDesign();
            (GroundFlowState state, GroundFlowTestHost host) = World(CraftCapabilities.None, capabilitiesKnown: false);
            GroundCraftOrder? order = GroundFlowEngine.CreateOrder(state, host, ship, GroundCraftRole.Ship, 10, out string err, workRequired: 1f);
            Assert.NotNull(order);
            Assert.Equal("", err);
        }

        [Fact]
        public void PublicShipyardGate_MatchesFacilityGate_ForSubmodulesAndAssemblers()
        {
            CraftDesign ship = GroundFlowAdapterTests.ShipDesign();
            GroundManufacturingCheck missing = GroundManufacturingGate.Check(ship,
                new GroundFacilityInfo { facilityId = 1, label = "普通车间", exists = true, operational = true, capabilitiesKnown = true, capabilities = CraftCapabilities.None },
                StageTwoTestKit.Lookup);
            Assert.False(missing.allowed);
            Assert.Equal(CraftCapabilities.Shipyard, missing.missing);
            GroundManufacturingCheck ok = GroundManufacturingGate.Check(ship,
                new GroundFacilityInfo { facilityId = 2, label = "船坞", exists = true, operational = true, capabilitiesKnown = true, capabilities = CraftCapabilities.Shipyard },
                StageTwoTestKit.Lookup);
            Assert.True(ok.allowed);
            Assert.Equal(CraftCapabilities.None, ok.missing);
            // 复算 S01：带图 Ship 无论乘员容量都要求 Shipyard；无图一律不要求。
            Assert.Equal(CraftCapabilities.Shipyard, GroundManufacturingGate.RequiredCapabilities(ship, StageTwoTestKit.Lookup));
            Assert.Equal(CraftCapabilities.Shipyard, GroundManufacturingGate.RequiredCapabilities(StageTwoTestKit.MapCrewedPayload(), StageTwoTestKit.Lookup));
            Assert.Equal(CraftCapabilities.None, GroundManufacturingGate.RequiredCapabilities(StageTwoTestKit.MaplessCrewedShip(), StageTwoTestKit.Lookup));
        }
    }

    /// <summary>S04 可见实物：AwaitingTransport / AssemblyComplete 待运 / AtLaunchPad 待发射始终有停放可选实体（复用 GroundTransportState.parked）。</summary>
    public sealed class GroundStageTwoVisibilityTests
    {
        private static (GroundFlowState state, GroundFlowTestHost host) World(bool withAssembly, bool withPad)
        {
            var state = new GroundFlowState();
            var host = new GroundFlowTestHost();
            host.AddFacility(10, GroundFacilityRole.Foundry, 2, 2, workPerSecond: 60f, ticksPerCell: 2);
            if (withAssembly) host.AddFacility(20, GroundFacilityRole.FinalAssembly, 10, 2, ticksPerCell: 2);
            if (withPad) host.AddFacility(30, GroundFacilityRole.LaunchPad, 20, 2, ticksPerCell: 2);
            return (state, host);
        }

        [Fact]
        public void AwaitingTransport_WithoutAssemblyFacility_KeepsParkedVisibleUnit_ThenReplacesWithTransport()
        {
            (GroundFlowState state, GroundFlowTestHost host) = World(withAssembly: false, withPad: false);
            CraftDesign ship = GroundFlowAdapterTests.ShipDesign(hasMap: false);
            GroundCraftOrder order = GroundFlowEngine.CreateOrder(state, host, ship, GroundCraftRole.Ship, 10, out _,
                workRequired: 1f, partLookup: StageTwoTestKit.Lookup)!;
            GroundFlowEngine.Tick(state, host, 2); // Design→Mfg→完工待转运
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            GroundCraftKit kit = state.FindKit(order.kitId)!;
            // 没有总装设施时订单停在待转运；如果只靠 transport 列表，地图上就没有实体了 ⇒ 必须有停放单位。
            GroundTransportState parked = Assert.Single(state.transports);
            Assert.True(parked.parked);
            Assert.False(parked.active);
            Assert.Equal(order.orderId, parked.orderId);
            Assert.Equal(kit.kitId, parked.kitId);
            Assert.Equal(GroundCraftRole.Ship, parked.role);
            Assert.Equal(1, parked.mapId);
            Assert.Equal((2, 2), (parked.plan.Current.x, parked.plan.Current.z));
            Assert.Equal(GroundTransportDestination.FinalAssembly, parked.destination);
            Assert.Equal(parked.transportId, order.parkedTransportId);
            GroundFlowEngine.Tick(state, host, 1); // 下一 tick 才寻找总装设施并写等待原因
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            Assert.Single(state.transports);
            Assert.True(state.transports[0].parked);
            Assert.Contains("未找到可用总装设施", order.waitingReason);
            GroundFlowEngine.Tick(state, host, 20);
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            Assert.Single(state.transports);
            Assert.True(state.transports[0].parked);
            // 深拷贝保留停放状态（读档重关联依赖 transportId/orderId/kitId + parked/plan）。
            GroundFlowState copy = state.Clone();
            GroundTransportState cloned = Assert.Single(copy.transports);
            Assert.True(cloned.parked);
            Assert.Equal(parked.transportId, cloned.transportId);
            Assert.Equal(order.orderId, cloned.orderId);
            Assert.Equal(kit.kitId, cloned.kitId);

            // 建好总装设施：停放实体被同一机制的在途运输单元替换，不重复生成。
            host.AddFacility(20, GroundFacilityRole.FinalAssembly, 10, 2, ticksPerCell: 2);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, order.stage);
            GroundTransportState moving = Assert.Single(state.transports);
            Assert.False(moving.parked);
            Assert.True(moving.active);
            Assert.Equal(20, moving.toFacilityId);
        }

        [Fact]
        public void AssemblyComplete_WaitingForLaunchPad_KeepsStackParkedVisible_ThenMovesToPad()
        {
            (GroundFlowState state, GroundFlowTestHost host) = World(withAssembly: true, withPad: false);
            CraftDesign ship = GroundFlowAdapterTests.ShipDesign();
            // 用船坞能力本身不影响本测试（设施能力保持旧版默认不拦截）。
            GroundCraftOrder shipOrder = GroundFlowEngine.CreateOrder(state, host, ship, GroundCraftRole.Ship, 10, out _, workRequired: 1f)!;
            CraftDesign launcher = GroundFlowAdapterTests.LauncherDesign();
            GroundCraftOrder lvOrder = GroundFlowEngine.CreateOrder(state, host, launcher, GroundCraftRole.LaunchVehicle, 10, out _, workRequired: 1f)!;
            GroundFlowEngine.Tick(state, host, 3); // 两张订单都已进入转运
            Assert.Equal(GroundOrderStage.TransportingToAssembly, shipOrder.stage);
            GroundFlowEngine.Tick(state, host, 16); // 到达总装 + 自动总装
            GroundCraftOrder stack = state.orders.Single(o => o.IsStack);
            Assert.Equal(GroundOrderStage.AssemblyComplete, stack.stage);
            GroundTransportState parked = Assert.Single(state.transports);
            Assert.True(parked.parked);
            Assert.Equal(stack.orderId, parked.orderId);
            Assert.Equal(stack.kitId, parked.kitId);
            Assert.Equal(GroundCraftRole.RocketStack, parked.role);
            Assert.Equal((10, 2), (parked.plan.Current.x, parked.plan.Current.z));
            Assert.Equal(GroundKitState.AssembledStack, state.FindKit(stack.kitId)!.state);
            // 等待发射台期间保持可见可选（停放整箭）。
            GroundFlowEngine.Tick(state, host, 10);
            Assert.Equal(GroundOrderStage.AssemblyComplete, stack.stage);
            Assert.Single(state.transports);
            Assert.True(state.transports[0].parked);
            Assert.Contains("未找到可用发射台", stack.waitingReason);
            // 建好发射台后发运：停放替换为在途，到达后成为发射台停放整箭。
            host.AddFacility(30, GroundFacilityRole.LaunchPad, 20, 2, ticksPerCell: 2);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToLaunchPad, stack.stage);
            GroundTransportState moving = Assert.Single(state.transports);
            Assert.False(moving.parked);
            GroundFlowEngine.Tick(state, host, 20);
            Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage);
            GroundTransportState atPad = Assert.Single(state.transports);
            Assert.True(atPad.parked);
            Assert.Equal((20, 2), (atPad.plan.Current.x, atPad.plan.Current.z));
        }
    }

    /// <summary>S04 整级复用与既有地表订单衔接：报价只含缺失件、0 工时整级复用、不重复收费、退化新造。</summary>
    public sealed class GroundStageTwoReuseFlowTests
    {
        private static (GroundFlowState state, GroundFlowTestHost host) World()
        {
            var state = new GroundFlowState();
            var host = new GroundFlowTestHost();
            host.AddFacility(10, GroundFacilityRole.Foundry, 2, 2, workPerSecond: 6000f, ticksPerCell: 2);
            host.AddFacility(20, GroundFacilityRole.FinalAssembly, 10, 2, ticksPerCell: 2);
            host.AddFacility(30, GroundFacilityRole.LaunchPad, 20, 2, ticksPerCell: 2);
            return (state, host);
        }

        [Fact]
        public void ReuseOrder_ChargesOnlyMissingParts_AndMarksKitReuse()
        {
            CraftDesign source = StageTwoTestKit.StageSource();
            RecoveredStageRecord stage = RecoveredStageCore.FromDesign(7, source, remainingFuelKg: 1200f)!;
            CraftDesign target = StageTwoTestKit.TargetModel();
            RecoveredStageQuote quote = RecoveredStageCore.EvaluateReuse(stage, target,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.True(quote.compatible, quote.reason);
            Assert.True(quote.usable);
            Assert.Equal(2, quote.reusedParts.Count);
            Assert.Equal(2, quote.missingParts.Count);
            Assert.Equal(125f, quote.reusedWork, 3); // tank 80 + thruster 45
            Assert.Equal(82.5f, quote.missingWork, 3); // control 41 + radiator 41.5
            Assert.Equal(quote.missingWork, quote.remainingWork, 3);
            Assert.Equal(quote.reusedWork + quote.missingWork, quote.fullWork, 3);
            Assert.True(quote.remainingWork < quote.fullWork);
            Assert.Equal(1200f, quote.reusedFuelKg, 3); // 剩余燃料随级保留
            Assert.Equal(20000f, quote.targetFuelCapacityKg, 3);

            (GroundFlowState state, GroundFlowTestHost host) = World();
            GroundCraftOrder order = GroundFlowEngine.CreateOrder(state, host, target, GroundCraftRole.LaunchVehicle, 10,
                out string error, workRequired: quote.remainingWork, partLookup: StageTwoTestKit.Lookup,
                reuseQuote: quote, recoveredStageId: 7)!;
            Assert.Equal("", error);
            Assert.NotNull(order);
            Assert.True(order.reuseApplied);
            Assert.Equal(7, order.recoveredStageId);
            Assert.True(order.workRequiredFixed);
            Assert.Equal(quote.remainingWork, order.workRequired, 3);
            Assert.Equal(quote.reusedWork, order.reuseWorkSaved, 3);
            Assert.Equal(2, order.reuseReusedPartCount);
            Assert.Equal(2, order.reuseMissingPartCount);
            Assert.Contains("可整级复用", order.reuseSummary);

            GroundFlowEngine.Tick(state, host, 1); // 进入制造
            Assert.Equal(GroundOrderStage.Manufacturing, order.stage);
            GroundFlowEngine.Tick(state, host, 1); // workPerSecond=6000 ⇒ 100/tick，82.5 一 tick 完成
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            GroundCraftKit kit = state.FindKit(order.kitId)!;
            Assert.True(kit.reuseApplied);
            Assert.Equal(7, kit.recoveredStageId);
            Assert.Equal(82.5f, order.workDone, 3); // 只结算缺失件
            Assert.Equal(125f, kit.reuseWorkSaved, 3); // 免工时字段保留
            Assert.Equal(2, kit.reuseReusedPartCount);
            Assert.Equal(2, kit.reuseMissingPartCount);
            // 运输/总装/发射链路照旧；整箭 kit 继承运载器订单的复用来源。
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 16);
            Assert.Equal(GroundOrderStage.AtAssembly, order.stage); // 单件（非 standalone）等待飞船配套件
            Assert.Single(state.transports); // 一到总装就有停放实体
        }

        [Fact]
        public void FullyReusedStage_HasZeroManufacturingWork_AndStillCreatesKit()
        {
            CraftDesign source = StageTwoTestKit.StageSource();
            RecoveredStageRecord stage = RecoveredStageCore.FromDesign(11, source)!;
            CraftDesign target = StageTwoTestKit.StageSource(); // 同型号、同 Part 定义（实例 id 相同也可）
            target.designId = "lv-target-identical";
            target.name = "同型新造运载器";
            RecoveredStageQuote quote = RecoveredStageCore.EvaluateReuse(stage, target,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.True(quote.compatible, quote.reason);
            Assert.Equal(2, quote.reusedParts.Count);
            Assert.Empty(quote.missingParts);
            Assert.Equal(0f, quote.remainingWork); // 整级复用不重复收费
            Assert.Equal(125f, quote.savedWork, 3);

            (GroundFlowState state, GroundFlowTestHost host) = World();
            GroundCraftOrder order = GroundFlowEngine.CreateOrder(state, host, target, GroundCraftRole.LaunchVehicle, 10,
                out string error, partLookup: StageTwoTestKit.Lookup, reuseQuote: quote, recoveredStageId: 11)!;
            Assert.Equal("", error);
            Assert.True(order.workRequiredFixed);
            Assert.Equal(0f, order.workRequired, 3);
            Assert.Equal(0, order.reuseMissingPartCount);
            GroundFlowEngine.Tick(state, host, 2);
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            Assert.NotNull(state.FindKit(order.kitId));
            Assert.Equal(0f, order.workDone, 3);
            Assert.Equal(0f, order.workRequired, 3);
        }

        [Fact]
        public void IncompatibleRecoveredStage_ReportsReasons_AndFallsBackToFullNewBuildQuote()
        {
            CraftDesign source = StageTwoTestKit.StageSource();
            RecoveredStageRecord stage = RecoveredStageCore.FromDesign(5, source)!;
            // 1) 尺寸超限：目标外廓 5×4×5 小于回收级 6×4×6。
            CraftDesign smallTarget = StageTwoTestKit.TargetModel(hull: StageTwoTestKit.Hull(5f, 4f, 5f));
            RecoveredStageQuote small = RecoveredStageCore.EvaluateReuse(stage, smallTarget,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.False(small.compatible);
            Assert.False(small.usable);
            Assert.Contains(small.blockers, b => b.code == "size-width");
            Assert.Contains(small.blockers, b => b.code == "size-depth");
            Assert.Equal(small.fullWork, small.remainingWork, 3); // 退化新造按全量报价
            Assert.Equal(0f, small.savedWork, 3);
            Assert.Empty(small.reusedParts);
            Assert.Equal(4, small.missingParts.Count);
            Assert.Contains("尺寸不兼容", small.reason);

            // 2) Part 定义不兼容：目标一级把 thruster 换成 heavy。
            CraftDesign partTarget = StageTwoTestKit.TargetModel(sameStageDefs: false);
            RecoveredStageQuote partMismatch = RecoveredStageCore.EvaluateReuse(stage, partTarget,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.False(partMismatch.compatible);
            Assert.Contains(partMismatch.blockers, b => b.code == "part-def-missing");
            Assert.Contains("thruster", partMismatch.reason);
            Assert.Equal(partMismatch.fullWork, partMismatch.remainingWork, 3);

            // 3) 接口缺失 / 接口尺寸不足。
            CraftDesign withDock = StageTwoTestKit.StageSource(StageTwoTestKit.Hull(6f, 4f, 6f, new[] { StageTwoTestKit.Dock("dock-a", 2f, 2f) }));
            RecoveredStageRecord dockStage = RecoveredStageCore.FromDesign(6, withDock)!;
            CraftDesign targetNoDock = StageTwoTestKit.TargetModel();
            RecoveredStageQuote noDock = RecoveredStageCore.EvaluateReuse(dockStage, targetNoDock,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.False(noDock.compatible);
            Assert.Contains(noDock.blockers, b => b.code == "interface-missing" && b.message.Contains("dock-a"));

            CraftDesign targetSmallDock = StageTwoTestKit.TargetModel(hull: StageTwoTestKit.Hull(8f, 5f, 8f, new[] { StageTwoTestKit.Dock("dock-a", 1f, 1f) }));
            RecoveredStageQuote smallDock = RecoveredStageCore.EvaluateReuse(dockStage, targetSmallDock,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.False(smallDock.compatible);
            Assert.Contains(smallDock.blockers, b => b.code == "interface-size");

            // 4) 兼容接口：同 id/同 kind/尺寸足够 ⇒ 可复用。
            CraftDesign targetOkDock = StageTwoTestKit.TargetModel(hull: StageTwoTestKit.Hull(8f, 5f, 8f, new[] { StageTwoTestKit.Dock("dock-a", 3f, 3f) }));
            RecoveredStageQuote okDock = RecoveredStageCore.EvaluateReuse(dockStage, targetOkDock,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.True(okDock.compatible, okDock.reason);
            Assert.Equal(2, okDock.reusedParts.Count);
        }

        [Fact]
        public void UnavailableStage_AndNonLauncherTarget_AreRejectedWithReasons()
        {
            CraftDesign source = StageTwoTestKit.StageSource();
            RecoveredStageRecord stage = RecoveredStageCore.FromDesign(9, source)!;
            stage.status = RecoveredStageStatus.Reserved;
            stage.reservedByOrderId = 42;
            CraftDesign target = StageTwoTestKit.TargetModel();
            RecoveredStageQuote reserved = RecoveredStageCore.EvaluateReuse(stage, target,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.False(reserved.compatible);
            Assert.Contains(reserved.blockers, b => b.code == "stage-unavailable");
            Assert.Contains("预留订单 #42", reserved.reason);
            Assert.Equal(reserved.fullWork, reserved.remainingWork, 3);

            stage.status = RecoveredStageStatus.Available;
            stage.reservedByOrderId = -1;
            CraftDesign ship = GroundFlowAdapterTests.ShipDesign();
            RecoveredStageQuote wrongKind = RecoveredStageCore.EvaluateReuse(stage, ship,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.False(wrongKind.compatible);
            Assert.Contains(wrongKind.blockers, b => b.code == "target-kind");

            // 缺少来源设计的惰性回收件：不能假装可复用，原因明确。
            var lazy = new RecoveredStageRecord { stageId = 3, label = "惰性回收一级", status = RecoveredStageStatus.Available };
            RecoveredStageQuote lazyQuote = RecoveredStageCore.EvaluateReuse(lazy, target,
                new RecoveredStageReuseOptions { PartLookup = StageTwoTestKit.Lookup });
            Assert.False(lazyQuote.compatible);
            Assert.Contains(lazyQuote.blockers, b => b.code == "stage-no-part-info");
        }
    }
}
