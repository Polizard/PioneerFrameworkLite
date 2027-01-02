using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>阶段二 S01 部署运行时（不创建真实 Map）：无 Map 载荷创建/绑定/模块注册、模块条件拒绝、失败回滚与载荷记录 Scribe 往返。
    public sealed class ModuleDeploymentRuntimeTests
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
                Current.Game = Game;
                CraftRegistry.Require();
            }
            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestDefs : IDisposable
        {
            private readonly ShipPartDef[] previousParts = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            private readonly CraftModuleDef[] previousModules = DefDatabase<CraftModuleDef>.AllDefsListForReading.ToArray();

            public void AddModule(CraftModuleDef def) => DefDatabase<CraftModuleDef>.Add(def);

            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previousParts);
                DefDatabase<CraftModuleDef>.Clear();
                DefDatabase<CraftModuleDef>.Add(previousModules);
            }
        }

        private static CraftLayoutSnapshot Layout(int w, int h)
        {
            var layout = new CraftLayoutSnapshot { width = w, height = h, hull = new CraftHullSpec { bounds = new Vector3(w, 4f, h) } };
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    layout.cells.Add(new CraftLayoutCell(x, z, "Concrete", "RoofConstructed"));
            return layout;
        }

        private static void SafeStop()
        {
            if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
        }

        [Fact]
        public void CreatePayload_IsMaplessWithModuleRecord_AndDoesNotHardcodeHabitatCapability()
        {
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService svc = CraftDeploymentService.Require();
                CraftPayloadResult r = svc.CreatePayload(new CraftModulePayloadRequest
                {
                    name = "测试核心载荷",
                    category = CraftModuleCategory.Core,
                    layout = Layout(3, 3),
                    crewCapacity = 4f,
                    fuelCapacityKg = 800f,
                    propellantDefName = "PF_Propellant_Chemical",
                    factionId = 0
                });
                Assert.True(r.success, r.message);
                Assert.Equal(ModuleDeploymentCodes.Ok, r.code);
                Assert.True(r.craftId > 0);
                Assert.Equal(CraftModuleCategory.Core, r.category);
                Assert.Equal(-1, r.mapId);
                Assert.Equal(4f, r.crewCapacity, 3);
                Assert.Equal(800f, r.fuelCapacityKg, 3);

                CraftRecord? craft = CraftRegistry.Instance!.Get(r.craftId);
                Assert.NotNull(craft);
                Assert.Equal(CraftKind.Payload, craft!.kind);
                Assert.Equal(-1, craft.mapId);
                Assert.Equal(CraftState.Ready, craft.state);
                Assert.False(craft.isBaseCraft);
                Assert.Equal(new Vector3(3f, 4f, 3f), craft.hullBounds);

                // 部署前不得有栖息/船坞能力：不写死 IndependentMapHabitat/Shipyard，也不靠旧版回退。
                CraftCapabilityReport report = CraftCapabilityService.Evaluate(craft);
                Assert.False(report.Has(CraftCapabilities.IndependentMapHabitat));
                Assert.False(report.Has(CraftCapabilities.Shipyard));
                Assert.False(report.Has(CraftCapabilities.PrimaryMapKeeper));
                Assert.False(report.Has(CraftCapabilities.DockHost));
                Assert.False(report.Has(CraftCapabilities.MaplessCrewed));
                Assert.False(report.legacyFallbackUsed);
                Assert.Equal(CraftCapabilities.None, report.capabilities);

                CraftModulePayload? payload = svc.FindPayload(r.craftId);
                Assert.NotNull(payload);
                Assert.False(payload!.deployed);
                Assert.Equal(-1, payload.deployedMapId);
                Assert.Equal(-1, payload.hostCraftId);
                Assert.Equal(9, payload.Layout.cells.Count);
                Assert.Equal(4f, payload.crewCapacity, 3);
                Assert.Equal(800f, payload.fuelCapacityKg, 3);
                Assert.Equal("PF_Propellant_Chemical", payload.propellantDefName);

                // 无图载人：容量来自模块载荷记录，路径为运输舱式容纳。
                CrewContainmentStatus status = CraftCrewContainmentService.Require().GetStatus(r.craftId);
                Assert.True(status.craftExists);
                Assert.False(status.hasMap);
                Assert.Equal(CrewBoardingPath.MaplessContainment, status.boardingPath);
                Assert.Equal(4, status.capacity);
                Assert.Equal(4f, status.crewCapacity, 3);

                // 载荷级燃料记录：默认目标=加满，实际 0。
                FuelSummary fuel = CraftFuelingService.Require().GetActualFuel(r.craftId);
                Assert.Single(fuel.tanks);
                Assert.True(fuel.tanks[0].isPayload);
                Assert.Equal(800f, fuel.totalCapacityKg, 3);
                Assert.Equal(800f, fuel.totalTargetKg, 3);
                Assert.Equal(0f, fuel.totalActualKg, 3);
            }
            finally
            {
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void CreatePayload_WithModuleDef_RegistersWithLayoutAndCrewCapacity_AndMissingDefIsRejected()
        {
            using var defs = new TestDefs();
            using var world = new FakeGame();
            try
            {
                var module = new CraftModuleDef
                {
                    defName = "PFT_TestCoreModule", label = "测试核心模块", category = CraftModuleCategory.Core,
                    crewCapacity = 2f, requiresHostCore = false, layout = Layout(2, 2),
                    deploymentMethod = ModuleDeploymentRules.DeploymentMethodIndependentMap, resultKind = CraftKind.Station
                };
                defs.AddModule(module);

                CraftDeploymentService svc = CraftDeploymentService.Require();
                CraftPayloadResult r = svc.CreatePayload(new CraftModulePayloadRequest { moduleDefName = "PFT_TestCoreModule", factionId = 0 });
                Assert.True(r.success, r.message);
                Assert.Equal("PFT_TestCoreModule", r.moduleDefName);
                Assert.Equal(CraftModuleCategory.Core, r.category);
                Assert.Equal(2f, r.crewCapacity, 3);
                CraftRecord? craft = CraftRegistry.Instance!.Get(r.craftId);
                Assert.Equal("测试核心模块", craft!.name);
                Assert.Equal(-1, craft.mapId);
                CraftModulePayload payload = svc.FindPayload(r.craftId)!;
                Assert.Equal(4, payload.Layout.cells.Count);
                Assert.Equal(new Vector3(2f, 4f, 2f), payload.Layout.hull.bounds);
                Assert.False(payload.Layout.hull.hasMap);

                CraftPayloadResult missing = svc.CreatePayload(new CraftModulePayloadRequest { moduleDefName = "PFT_NoSuchModule" });
                Assert.False(missing.success);
                Assert.Equal(ModuleDeploymentCodes.ModuleDefMissing, missing.code);
                Assert.Contains("找不到模块 Def", missing.message);
            }
            finally
            {
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void BindPayload_BindsExistingNoMapCraft_AndRejectsMapCraft()
        {
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService svc = CraftDeploymentService.Require();
                CraftRegistry registry = CraftRegistry.Require();
                CraftRecord manufactured = registry.CreateCraft(null, CraftKind.Payload, "制造完成载荷", 0);
                manufactured.state = CraftState.Ready;

                CraftPayloadResult bound = svc.BindPayload(manufactured.craftId, new CraftModulePayloadRequest
                {
                    category = CraftModuleCategory.Core,
                    layout = Layout(3, 3),
                    crewCapacity = 3f
                });
                Assert.True(bound.success, bound.message);
                Assert.True(bound.boundExisting);
                Assert.Equal(manufactured.craftId, bound.craftId);
                Assert.Equal(CraftKind.Payload, manufactured.kind);
                Assert.Equal(-1, manufactured.mapId);
                Assert.Equal(CraftState.Ready, manufactured.state);
                Assert.NotNull(svc.FindPayload(manufactured.craftId));
                Assert.Equal(3f, svc.FindPayload(manufactured.craftId)!.crewCapacity, 3);

                CraftRecord mapped = registry.CreateCraft(null, CraftKind.Ship, "带图飞船", 0);
                mapped.mapId = 99;
                mapped.state = CraftState.Ready;
                CraftPayloadResult rejected = svc.BindPayload(mapped.craftId, new CraftModulePayloadRequest { layout = Layout(3, 3) });
                Assert.False(rejected.success);
                Assert.Equal(ModuleDeploymentCodes.CraftHasMap, rejected.code);
                Assert.Contains("无 Map", rejected.message);
                Assert.Null(svc.FindPayload(mapped.craftId));
                Assert.Equal(99, mapped.mapId);
            }
            finally
            {
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void DeployCore_InFakeWorld_FailsCleanly_AndRollsBackPayloadAndCraft()
        {
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService svc = CraftDeploymentService.Require();
                CraftPayloadResult created = svc.CreatePayload(new CraftModulePayloadRequest
                {
                    name = "回滚测试核心载荷", layout = Layout(3, 3), category = CraftModuleCategory.Core, crewCapacity = 2f, factionId = 0
                });
                Assert.True(created.success, created.message);
                CraftRegistry registry = CraftRegistry.Require();
                int craftCountBefore = registry.Crafts.Count;

                ModuleDeploymentResult r = svc.DeployCore(created.craftId);
                Assert.False(r.success);
                Assert.False(string.IsNullOrEmpty(r.code));
                Assert.True(r.code == ModuleDeploymentCodes.WorldUnavailable || r.code == ModuleDeploymentCodes.Failed, r.code + ": " + r.message);
                Assert.False(string.IsNullOrWhiteSpace(r.message));
                Assert.NotEqual("ok", r.code);

                // 失败回滚：不留半成品地图/记录，载荷仍为未部署、无 Map 载荷。
                CraftRecord craft = registry.Get(created.craftId)!;
                Assert.Equal(-1, craft.mapId);
                Assert.Equal(CraftKind.Payload, craft.kind);
                Assert.Equal(CraftState.Ready, craft.state);
                Assert.False(craft.isBaseCraft);
                Assert.Equal(CraftCapabilities.None, craft.capabilities);
                CraftModulePayload payload = svc.FindPayload(created.craftId)!;
                Assert.False(payload.deployed);
                Assert.Equal(-1, payload.deployedMapId);
                Assert.Equal(craftCountBefore, registry.Crafts.Count);

                // 不存在的船籍：明确失败而不是抛异常。
                ModuleDeploymentResult missing = svc.DeployCore(99999);
                Assert.False(missing.success);
                Assert.Equal(ModuleDeploymentCodes.CraftMissing, missing.code);
            }
            finally
            {
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void DeployExpansion_RejectsCategoryMismatch_AndMissingHost_WithReadableReasons()
        {
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService svc = CraftDeploymentService.Require();
                CraftPayloadResult core = svc.CreatePayload(new CraftModulePayloadRequest { layout = Layout(3, 3), category = CraftModuleCategory.Core, crewCapacity = 1f, factionId = 0 });
                Assert.True(core.success, core.message);

                ModuleDeploymentResult mismatch = svc.DeployExpansion(core.craftId, 999);
                Assert.False(mismatch.success);
                Assert.Equal(ModuleDeploymentCodes.CategoryMismatch, mismatch.code);
                Assert.Contains("类别", mismatch.message);

                CraftPayloadResult expansion = svc.CreatePayload(new CraftModulePayloadRequest { layout = Layout(5, 5), category = CraftModuleCategory.Expansion, factionId = 0 });
                Assert.True(expansion.success, expansion.message);
                ModuleDeploymentResult noHost = svc.DeployExpansion(expansion.craftId, 999);
                Assert.False(noHost.success);
                Assert.Equal(ModuleDeploymentCodes.ConditionNotMet, noHost.code);
                Assert.Contains("宿主", noHost.message);
                Assert.Equal(-1, CraftRegistry.Require().Get(expansion.craftId)!.mapId);
                Assert.False(svc.FindPayload(expansion.craftId)!.deployed);
            }
            finally
            {
                ModuleDeploymentRegistry.Clear();
            }
        }

        [Fact]
        public void PayloadLedger_ScribeRoundTrip_PreservesModuleRecordAndLayout()
        {
            SafeStop();
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pfl_deploy_{Guid.NewGuid():N}.xml");
            using var world = new FakeGame();
            try
            {
                CraftDeploymentService src = CraftDeploymentService.Require();
                CraftLayoutSnapshot layout = Layout(3, 2);
                layout.buildings.Add(new CraftLayoutBuilding { x = 0, z = 0, width = 1, height = 1, defName = "Wall", stuffDefName = "Steel" });
                CraftPayloadResult created = src.CreatePayload(new CraftModulePayloadRequest
                {
                    name = "存档测试载荷", layout = layout, category = CraftModuleCategory.Core, crewCapacity = 3f,
                    fuelCapacityKg = 600f, propellantDefName = "PF_Propellant_Chemical", factionId = 0
                });
                Assert.True(created.success, created.message);
                CraftModulePayload payload = src.FindPayload(created.craftId)!;
                payload.deployed = true;
                payload.deployedMapId = 42;
                payload.hostCraftId = 7;
                payload.deployedTick = 1234;

                Scribe.saver.InitSaving(path, "craftDeployment");
                src.ExposeData();
                Scribe.saver.FinalizeSaving();

                var dst = new CraftDeploymentService(world.Game);
                Scribe.loader.InitLoading(path);
                dst.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.Single(dst.Payloads);
                CraftModulePayload loaded = dst.Payloads[0];
                Assert.Equal(created.craftId, loaded.craftId);
                Assert.Equal(CraftModuleCategory.Core, loaded.category);
                Assert.Equal(3f, loaded.crewCapacity, 3);
                Assert.Equal(600f, loaded.fuelCapacityKg, 3);
                Assert.Equal("PF_Propellant_Chemical", loaded.propellantDefName);
                Assert.True(loaded.deployed);
                Assert.Equal(42, loaded.deployedMapId);
                Assert.Equal(7, loaded.hostCraftId);
                Assert.Equal(1234, loaded.deployedTick);
                Assert.Equal(6, loaded.Layout.cells.Count);
                Assert.Single(loaded.Layout.buildings);
                Assert.Equal("Wall", loaded.Layout.buildings[0].defName);
                Assert.Equal("Steel", loaded.Layout.buildings[0].stuffDefName);
            }
            finally
            {
                SafeStop();
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
                ModuleDeploymentRegistry.Clear();
            }
        }
    }
}
