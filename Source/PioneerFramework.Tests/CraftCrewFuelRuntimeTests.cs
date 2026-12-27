using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>阶段二 无图载人容纳 + 加注运行时（不创建真实 Map）：ThingOwner 真实容器、容量/拒绝、任务绑定；默认满/目标/规则/实际燃料/性能对接/推荐只读；Scribe 往返。
    public sealed class CraftCrewFuelRuntimeTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.components = new List<GameComponent>();
                // 未初始化 Game 的字段初始化器不会运行：ThingOwner 通知需要 Find.Maps 非空，拆分堆叠需要 UniqueIDsManager。
                Game.uniqueIDsManager = new UniqueIDsManager();
                // maps 是私有字段；用反射初始化，使 Find.Maps/ThingOwner 通知在无游戏环境下也安全。
                typeof(Game).GetField("maps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(Game, new List<Map>());
                Current.Game = Game;
                CraftRegistry.Require();
            }
            public void Dispose() => Current.Game = previous;
        }

        private static CraftLayoutSnapshot Layout(int w = 3, int h = 3)
        {
            var layout = new CraftLayoutSnapshot { width = w, height = h, hull = new CraftHullSpec { bounds = new Vector3(w, 4f, h) } };
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    layout.cells.Add(new CraftLayoutCell(x, z, "Concrete", "RoofConstructed"));
            return layout;
        }

        private static int CreatePayloadCraft(CraftDeploymentService svc, float crewCapacity, float fuelCapacityKg, string name)
        {
            CraftPayloadResult r = svc.CreatePayload(new CraftModulePayloadRequest
            {
                name = name,
                layout = Layout(),
                category = CraftModuleCategory.Core,
                crewCapacity = crewCapacity,
                fuelCapacityKg = fuelCapacityKg,
                propellantDefName = "PF_Propellant_Chemical",
                factionId = 0
            });
            Assert.True(r.success, r.message);
            return r.craftId;
        }

        private static Pawn FakePawn(string name)
        {
            // 最小 Pawn 夹具：ThingOwner/Pawn 需要合法 def 类别与堆叠上限（否则容器会拒绝/拆分类逻辑缺 thingClass）。
            var def = new ThingDef { defName = name, label = name, category = ThingCategory.Pawn, stackLimit = 1, thingClass = typeof(Pawn) };
            return new Pawn { def = def, stackCount = 1 };
        }

        private static ThingWithComps FakeCargo(string name, int stackCount = 1)
        {
            return new ThingWithComps
            {
                def = new ThingDef { defName = name, label = name, category = ThingCategory.Item, stackLimit = 10, thingClass = typeof(ThingWithComps) },
                stackCount = stackCount
            };
        }

        private static void SafeStop()
        {
            if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
        }

        private sealed class RefuelCapabilityRule : ICraftFuelingRule
        {
            public string Id => "test.refuel-rule";
            public FuelingRuleDecision Evaluate(FuelingRuleContext context)
            {
                if ((context.craftCapabilities & CraftCapabilities.Refuel) == CraftCapabilities.None)
                    return FuelingRuleDecision.Reject(FuelingCodes.RuleRejected, $"#{context.craftId} 缺少 Refuel 能力/加注设备。");
                return FuelingRuleDecision.Allow();
            }
        }

        private sealed class FixedRecommendationProvider : IRecommendedFuelProvider
        {
            public string Id => "test.fixed-rec";
            public float TotalKg;
            public FuelRecommendation? Recommend(FuelRecommendationContext context)
                => new() { totalKg = TotalKg, reason = "仅建议", entries = { new FuelRecommendationEntry { partId = "payload", targetKg = TotalKg } } };
        }

        [Fact]
        public void CrewContainment_UsesRealThingOwner_CapacityAndRejections_AndMapCraftIsRejected()
        {
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService dep = CraftDeploymentService.Require();
                CraftCrewContainmentService svc = CraftCrewContainmentService.Require();
                int craftId = CreatePayloadCraft(dep, 2f, 0f, "无图载人艇");
                CraftRegistry registry = CraftRegistry.Require();

                Pawn p1 = FakePawn("TestPawn1");
                Pawn p2 = FakePawn("TestPawn2");
                Pawn p3 = FakePawn("TestPawn3");
                CrewContainmentResult b1 = svc.Board(craftId, p1);
                Assert.True(b1.success, b1.message);
                Assert.Equal(1, b1.addedCount);
                Assert.Equal(1, b1.occupantCount);
                Assert.Equal(2, b1.capacity);
                Assert.Same(p1, svc.GetContents(craftId)[0]);
                Assert.False(p1.Spawned);

                CrewContainmentResult b2 = svc.TryAdd(craftId, p2);
                Assert.True(b2.success, b2.message);
                CrewContainmentStatus fullStatus = svc.GetStatus(craftId);
                Assert.Equal(2, fullStatus.occupantPawns);
                Assert.Equal(2, fullStatus.capacity);
                Assert.True(fullStatus.canUnload);
                Assert.True(fullStatus.canBoard); // 乘员已满，但货物仍可装（canBoard 反映任一可容纳路径）；乘员继续登舰见下

                CrewContainmentResult full = svc.Board(craftId, p3);
                Assert.False(full.success);
                Assert.Equal(CrewContainmentCodes.Full, full.code);
                Assert.Contains("容量不足", full.message);
                Assert.Equal(2, svc.GetContents(craftId).Count);
                Assert.DoesNotContain(p3, svc.GetContents(craftId));

                // 物品作为货物：不占乘员容量（容量 2 已满仍可装），但保留真实 Thing 引用。
                ThingWithComps cargo = FakeCargo("TestCargo", 5);
                CrewContainmentResult cargoResult = svc.Board(craftId, cargo);
                Assert.True(cargoResult.success, cargoResult.message);
                Assert.Equal(5, cargoResult.addedCount);
                Assert.Contains(cargo, svc.GetContents(craftId));
                Assert.Equal(1, svc.GetStatus(craftId).occupantThings);
                Assert.Equal(2, svc.GetStatus(craftId).occupantPawns);

                // 从容器取出真实对象（不复制清单）：同一引用返回。
                CrewContainmentResult remove = svc.TryRemove(craftId, p1);
                Assert.True(remove.success, remove.message);
                Assert.Same(p1, remove.thing);
                Assert.Equal(1, remove.removedCount);
                Assert.DoesNotContain(p1, svc.GetContents(craftId));
                Assert.Equal(1, svc.GetStatus(craftId).occupantPawns);
                CrewContainmentResult removeAgain = svc.TryRemove(craftId, p1);
                Assert.False(removeAgain.success);
                Assert.Equal(CrewContainmentCodes.NotFound, removeAgain.code);

                // 任务/登舰关系：绑定任务号（不复制乘员清单）；卸载到不存在的地图必须拒绝。
                CrewContainmentResult bind = svc.BindMission(craftId, "mission-42");
                Assert.True(bind.success, bind.message);
                Assert.Equal("mission-42", svc.GetStatus(craftId).boundMissionId);
                CrewContainmentResult noMap = svc.Unload(craftId, null, default);
                Assert.False(noMap.success);
                Assert.Equal(CrewContainmentCodes.WorldError, noMap.code);
                Assert.Equal(2, svc.GetContents(craftId).Count); // p2 + cargo 仍在容器里

                // 有独立地图的载人飞船：走船坞/本地 Map 逻辑，本服务拒绝无图容纳/任务绑定。
                int mappedCraftId = CreatePayloadCraft(dep, 2f, 0f, "带图载人船");
                CraftRecord mapped = registry.Get(mappedCraftId)!;
                mapped.mapId = 77;
                Pawn p4 = FakePawn("TestPawn4");
                CrewContainmentResult mappedResult = svc.Board(mappedCraftId, p4);
                Assert.False(mappedResult.success);
                Assert.Equal(CrewContainmentCodes.HasMap, mappedResult.code);
                Assert.Contains("独立地图", mappedResult.message);
                Assert.Equal(0, svc.CountHeldObjects(mappedCraftId));
                CrewContainmentResult mappedBind = svc.BindMission(mappedCraftId, "m");
                Assert.False(mappedBind.success);
                Assert.Equal(CrewContainmentCodes.HasMap, mappedBind.code);

                // 未声明乘员容量：明确拒绝。
                int uncrewedId = CreatePayloadCraft(dep, 0f, 0f, "无容量载荷");
                Pawn p5 = FakePawn("TestPawn5");
                CrewContainmentResult uncrewed = svc.Board(uncrewedId, p5);
                Assert.False(uncrewed.success);
                Assert.Equal(CrewContainmentCodes.NoCrewCapacity, uncrewed.code);
                Assert.Equal(CrewBoardingPath.None, svc.GetStatus(uncrewedId).boardingPath);

                // 无效对象：明确拒绝。
                Assert.Equal(CrewContainmentCodes.InvalidThing, svc.TryAdd(craftId, null).code);
            }
            finally
            {
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void CrewContainment_WholeStackBoard_HoldsRequestedCount()
        {
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService dep = CraftDeploymentService.Require();
                CraftCrewContainmentService svc = CraftCrewContainmentService.Require();
                int craftId = CreatePayloadCraft(dep, 1f, 0f, "部分堆叠容纳艇");
                // 整堆容纳：不触发 Thing.SplitOff（其 ThingMaker/StatDef 需要完整游戏初始化；部分拆分在游戏内人验）。
                ThingWithComps cargo = FakeCargo("PartialCargo", 3);
                CrewContainmentResult r = svc.TryAdd(craftId, cargo);
                Assert.True(r.success, r.message);
                Assert.Equal(3, r.addedCount);
                Assert.Equal(3, r.thing!.stackCount);
                Assert.Equal(1, svc.GetContents(craftId).Count);
                Assert.Same(r.thing, svc.GetContents(craftId)[0]);
            }
            finally
            {
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void Fueling_DefaultFull_Targets_Rules_ActualFuel_RecommendationReadOnly_AndPerformanceBridge()
        {
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService dep = CraftDeploymentService.Require();
                CraftFuelingService svc = CraftFuelingService.Require();
                CraftRegistry registry = CraftRegistry.Require();
                int craftId = CreatePayloadCraft(dep, 0f, 500f, "加注测试载荷");
                CraftRecord craft = registry.Get(craftId)!;

                FuelSummary initial = svc.GetActualFuel(craftId);
                Assert.Single(initial.tanks);
                Assert.True(initial.tanks[0].isPayload);
                Assert.Equal(500f, initial.totalCapacityKg, 3);
                Assert.Equal(500f, initial.totalTargetKg, 3); // 默认目标=加满
                Assert.Equal(0f, initial.totalActualKg, 3);

                var provider = new FixedRecommendationProvider { TotalKg = 77f };
                try
                {
                    CraftFuelingRegistry.ClearRules();
                    CraftFuelingRegistry.ClearRecommendedFuelProviders();
                    Assert.True(CraftFuelingRegistry.RegisterRule(new RefuelCapabilityRule(), out string ruleErr), ruleErr);

                    // 目标调整本身不执行加注；即使规则会拒绝实际加注，玩家仍可先设目标。
                    FuelingResult target = svc.SetPayloadTarget(craftId, 200f);
                    Assert.True(target.success, target.message);
                    Assert.Equal(200f, svc.GetActualFuel(craftId).totalTargetKg, 3);

                    // 规则拒绝：不执行任何加注（不自动执行无权限加注）。
                    FuelingResult denied = svc.FillToTargets(craftId, FuelingCore.AllStages, "payload");
                    Assert.False(denied.success);
                    Assert.Equal(FuelingCodes.RuleRejected, denied.code);
                    Assert.Contains("Refuel", denied.message);
                    Assert.Equal(0f, svc.GetActualFuel(craftId).totalActualKg, 3);

                    // 目标仍可调整（规则只拦实际加注）。
                    Assert.True(svc.SetPayloadTarget(craftId, 250f).success);

                    // 子模组授予真实能力后（测试用显式授予模拟设备授予），规则放行并真正加注。
                    CraftCapabilityService.Grant(craft, CraftCapabilities.Refuel);
                    FuelingResult filled = svc.FillToTargets(craftId, FuelingCore.AllStages, "payload");
                    Assert.True(filled.success, filled.message);
                    Assert.Equal(250f, filled.addedKg, 3);
                    Assert.Equal(250f, filled.totalActualKg, 3);
                    Assert.Equal(250f, svc.GetActualFuel(craftId).totalActualKg, 3);

                    FuelingResult noop = svc.FillToTargets(craftId, FuelingCore.AllStages, "payload");
                    Assert.True(noop.success);
                    Assert.Equal(FuelingCodes.NothingToDo, noop.code);
                    Assert.Equal(0f, noop.addedKg, 3);

                    // 显式指定 kg：不超过目标；降低目标后可达。
                    FuelingResult addAtTarget = svc.AddFuel(craftId, FuelingCore.AllStages, "payload", 100f);
                    Assert.True(addAtTarget.success);
                    Assert.Equal(FuelingCodes.NothingToDo, addAtTarget.code);
                    Assert.True(svc.SetPayloadTarget(craftId, 400f).success);
                    FuelingResult added = svc.AddFuel(craftId, FuelingCore.AllStages, "payload", 100f);
                    Assert.True(added.success, added.message);
                    Assert.Equal(100f, added.addedKg, 3);
                    Assert.Equal(350f, svc.GetActualFuel(craftId).totalActualKg, 3);

                    FuelingResult drained = svc.DrainFuel(craftId, FuelingCore.AllStages, "payload", 50f);
                    Assert.True(drained.success, drained.message);
                    Assert.Equal(50f, drained.removedKg, 3);
                    Assert.Equal(300f, svc.GetActualFuel(craftId).totalActualKg, 3);

                    // 推荐加注量只读：拿到建议，但实际/目标不变，不会自动应用。
                    Assert.True(CraftFuelingRegistry.RegisterRecommendedFuelProvider(provider, out string recErr), recErr);
                    FuelSummary beforeRec = svc.GetActualFuel(craftId);
                    FuelRecommendation? rec = svc.GetRecommendedFuel(craftId);
                    Assert.NotNull(rec);
                    Assert.Equal("test.fixed-rec", rec!.providerId);
                    Assert.Equal(77f, rec.totalKg, 3);
                    FuelSummary afterRec = svc.GetActualFuel(craftId);
                    Assert.Equal(beforeRec.totalActualKg, afterRec.totalActualKg, 3);
                    Assert.Equal(beforeRec.totalTargetKg, afterRec.totalTargetKg, 3);
                    Assert.Equal(300f, afterRec.totalActualKg, 3);
                    Assert.Equal(400f, afterRec.totalTargetKg, 3);

                    // 手动储罐 + 性能/发射对接。
                    FuelingResult manual = svc.RegisterTank(craftId, new FuelTankRecord
                    {
                        partId = "tank-1", partDefName = "PF_ShipPart_Tank_Debug", propellantDefName = "PF_Propellant_Chemical",
                        stageId = 0, capacityKg = 1000f, actualKg = 250f
                    });
                    Assert.True(manual.success, manual.message);
                    FuelSummary all = svc.GetActualFuel(craftId);
                    Assert.Equal(2, all.tanks.Count);
                    Assert.Equal(550f, all.totalActualKg, 3);
                    Assert.Equal(1500f, all.totalCapacityKg, 3);
                    FuelPerformanceInput input = svc.ComputePerformanceInput(craftId);
                    Assert.True(input.hasTanks);
                    Assert.Equal(550f, input.totalActualKg, 3);
                    Assert.Equal(1500f, input.totalCapacityKg, 3);

                    var contributions = new List<PerformanceContribution>
                    {
                        new() { planKey = CraftPerformancePlanKeys.ForExternalPart("tank-1"), kind = PerformanceSourceKind.InstalledPart, propellantCapacityKg = 1000f, propellantMassKg = 1000f, dryMassKg = 1000f, thrustNewtons = 10000f, massFlowKgPerSecond = 5f }
                    };
                    int updated = svc.ApplyActualFuelToContributions(craftId, contributions);
                    Assert.Equal(1, updated);
                    Assert.Equal(250f, contributions[0].propellantMassKg, 3);
                    CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(contributions);
                    Assert.True(forecast.current.deltaVAvailable);
                    Assert.Equal(1250f, forecast.current.totalMassKg, 3);

                    var spec = new RocketDesignSpec { fuelAmount = 9999f };
                    Assert.True(svc.TryApplyToRocketDesignSpec(craftId, spec, out string note));
                    Assert.Equal(550f, spec.fuelAmount, 3);
                    Assert.Contains("实际", note);

                    // 分阶段/按 Part 目标分别调整；重置为满。
                    Assert.True(svc.SetPartTarget(craftId, "tank-1", 600f).success);
                    Assert.Equal(600f, FuelingRules.EffectiveTargetKg(svc.GetActualFuel(craftId).tanks.First(t => t.partId == "tank-1")), 2);
                    Assert.True(svc.SetStageTarget(craftId, 0, 300f).success);
                    Assert.Equal(300f, FuelingRules.EffectiveTargetKg(svc.GetActualFuel(craftId).tanks.First(t => t.partId == "tank-1")), 2);
                    Assert.True(svc.ResetTargetsToFull(craftId).success);
                    Assert.Equal(1500f, svc.GetActualFuel(craftId).totalTargetKg, 3);
                }
                finally
                {
                    CraftFuelingRegistry.Clear();
                }
            }
            finally
            {
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void CrewAndFuelServices_ScribeRoundTrip_PreserveHoldMetadataAndFuelTargets()
        {
            SafeStop();
            string crewPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pfl_crew_{Guid.NewGuid():N}.xml");
            string fuelPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pfl_fuel_{Guid.NewGuid():N}.xml");
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService dep = CraftDeploymentService.Require();
                int craftId = CreatePayloadCraft(dep, 2f, 500f, "存档往返载荷");
                CraftFuelingService fuel = CraftFuelingService.Require();
                Assert.True(fuel.SetPayloadTarget(craftId, 200f).success);
                FuelingResult fill = fuel.FillToTargets(craftId, FuelingCore.AllStages, "payload");
                Assert.True(fill.success, fill.message);
                Assert.Equal(200f, fuel.GetActualFuel(craftId).totalActualKg, 3);
                Assert.True(fuel.RegisterTank(craftId, new FuelTankRecord { partId = "manual-tank", capacityKg = 300f, actualKg = 100f, stageId = 1 }).success);

                CraftCrewContainmentService crew = CraftCrewContainmentService.Require();
                CrewContainmentResult bind = crew.BindMission(craftId, "mission-roundtrip");
                Assert.True(bind.success, bind.message);
                CrewCrewHoldSetup(crew, craftId);

                Scribe.saver.InitSaving(crewPath, "craftCrew");
                crew.ExposeData();
                Scribe.saver.FinalizeSaving();
                Scribe.saver.InitSaving(fuelPath, "craftFuel");
                fuel.ExposeData();
                Scribe.saver.FinalizeSaving();

                var crewDst = new CraftCrewContainmentService(world.Game);
                Scribe.loader.InitLoading(crewPath);
                crewDst.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;
                CraftCrewHold loadedHold = crewDst.FindHold(craftId)!;
                Assert.NotNull(loadedHold);
                Assert.Equal(3, loadedHold.capacity);
                Assert.True(loadedHold.explicitCapacity);
                Assert.Equal("mission-roundtrip", loadedHold.boundMissionId);
                Assert.Equal(0, loadedHold.contents.Count);

                var fuelDst = new CraftFuelingService(world.Game);
                Scribe.loader.InitLoading(fuelPath);
                fuelDst.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;
                FuelSummary loadedFuel = fuelDst.GetActualFuel(craftId);
                Assert.Equal(2, loadedFuel.tanks.Count);
                Assert.Equal(300f, loadedFuel.totalActualKg, 3); // 200 payload + 100 manual
                FuelTankRecord payloadTank = loadedFuel.tanks.First(t => t.isPayload);
                Assert.Equal(200f, payloadTank.actualKg, 3);
                Assert.True(payloadTank.targetOverridden);
                Assert.Equal(200f, FuelingRules.EffectiveTargetKg(payloadTank), 2);
                FuelTankRecord manualTank = loadedFuel.tanks.First(t => t.partId == "manual-tank");
                Assert.True(manualTank.isManual);
                Assert.Equal(300f, manualTank.capacityKg, 3);
                Assert.Equal(100f, manualTank.actualKg, 3);
            }
            finally
            {
                SafeStop();
                if (System.IO.File.Exists(crewPath)) System.IO.File.Delete(crewPath);
                if (System.IO.File.Exists(fuelPath)) System.IO.File.Delete(fuelPath);
                CraftFuelingRegistry.Clear();
                ModuleDeploymentRegistry.Clear();
            }
        }

        private static void CrewCrewHoldSetup(CraftCrewContainmentService crew, int craftId)
        {
            // 显式容量 3：不依赖 Pawn 序列化；验证 CraftCrewHold 的字段/空 ThingOwner 随 Scribe 往返。
            crew.EnsureHold(craftId, 3);
        }
    }
}
