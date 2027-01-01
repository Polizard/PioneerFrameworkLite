using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// T1 独立成品（首站核心舱）回归：完成回调重放只产生一个船籍/一条成品记录；
    /// 绑定模块载荷保留真实设计/已装件/油量；预留冲突、取消释放、再次选择与读档不增生成品。
    /// 不启动游戏、不建真实地图（真实工位/摆位由游戏内验收）。
    /// </summary>
    public sealed class GroundCraftProductRuntimeTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftDeploymentService Deployment;
            public readonly CraftFuelingService Fueling;
            public readonly GroundCraftProductService Products;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.components = new List<GameComponent>();
                Game.uniqueIDsManager = new UniqueIDsManager();
                typeof(Game).GetField("maps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(Game, new List<Map>());
                Current.Game = Game;
                Registry = CraftRegistry.Require();
                Deployment = CraftDeploymentService.Require();
                Fueling = CraftFuelingService.Require();
                Products = GroundCraftProductService.Require();
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestDefs : IDisposable
        {
            private readonly ShipPartDef[] previousParts = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            private readonly CraftModuleDef[] previousModules = DefDatabase<CraftModuleDef>.AllDefsListForReading.ToArray();

            public TestDefs()
            {
                DefDatabase<ShipPartDef>.Add(new ShipPartDef
                {
                    defName = "PFT_T1StationCore", label = "T1 测试核心舱外部件", category = "thruster",
                    massKg = 12000f, boundsX = 8f, boundsY = 30f, boundsZ = 8f,
                    exhaustVelocity = 3000f, massFlowRate = 100f,
                    propellantDefName = "PF_Propellant_Chemical", tankCapacityKg = 20000f, tankInitialKg = 20000f,
                    capabilityTags = new List<string> { "Mobility", "Autonomous", "RemoteControl", "Communication" }
                });
                var layout = new CraftLayoutSnapshot { width = 3, height = 3, hull = new CraftHullSpec { bounds = new Vector3(3f, 4f, 3f) } };
                for (int z = 0; z < 3; z++)
                    for (int x = 0; x < 3; x++)
                        layout.cells.Add(new CraftLayoutCell(x, z, "Concrete", "RoofConstructed"));
                DefDatabase<CraftModuleDef>.Add(new CraftModuleDef
                {
                    defName = "PFT_T1CoreModule", label = "T1 测试核心舱", category = CraftModuleCategory.Core,
                    crewCapacity = 0f, requiresHostCore = false, layout = layout,
                    deploymentMethod = ModuleDeploymentRules.DeploymentMethodIndependentMap, resultKind = CraftKind.Station
                });
            }

            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previousParts);
                DefDatabase<CraftModuleDef>.Clear();
                DefDatabase<CraftModuleDef>.Add(previousModules);
            }
        }

        private static RocketDesignSpec Design() => new()
        {
            rocketDefName = "PFT_TestRocket",
            CabinType = RocketCabinType.None,
            frameSize = 3,
            mapWidth = 60,
            mapHeight = 60,
            parts = new List<DesignPartSpec>
            {
                new()
                {
                    defName = "PFT_T1StationCore", category = "thruster", quantity = 1, parallelCount = 1,
                    stageId = 0, installPosition = ""
                }
            }
        };

        private static GroundCraftProductRequest Request() => new()
        {
            moduleDefName = "PFT_T1CoreModule",
            name = "首站核心舱 #1",
            designId = "pft-t1-core",
            designName = "首站核心舱",
            resultKind = CraftKind.Payload,
            factionId = 0,
            layoutVersion = 1,
        };

        [Fact]
        public void CompleteBuild_ReplayedTwice_RegistersOneProductAndOneCraft()
        {
            using var world = new FakeGame();
            using var defs = new TestDefs();

            RocketDesignSpec design = Design();
            GroundCraftProductRequest request = Request();
            CraftProductResult first = world.Products.CompleteBuild(request, design, "pad:7:order:1");
            Assert.True(first.success, first.message);
            Assert.True(first.created);
            Assert.True(first.craftId > 0);
            Assert.True(first.productId > 0);

            CraftProductResult second = world.Products.CompleteBuild(request, design, "pad:7:order:1");
            Assert.True(second.success, second.message);
            Assert.False(second.created);
            Assert.Equal(first.productId, second.productId);
            Assert.Equal(first.craftId, second.craftId);
            Assert.Single(world.Products.Products);
            Assert.Single(world.Products.GetAvailableProducts());
            Assert.Single(world.Registry.Crafts);

            CraftRecord craft = world.Registry.Get(first.craftId)!;
            Assert.Equal("首站核心舱 #1", craft.name);
            Assert.Equal(CraftState.Ready, craft.state);
            Assert.Equal(-1, craft.mapId);
            Assert.Equal(CraftKind.Payload, craft.kind);
            Assert.NotNull(craft.assemblyDesign);
            Assert.Single(craft.assemblyDesign!.parts);
            Assert.Equal("PFT_T1StationCore", craft.assemblyDesign.parts[0].defName);
            Assert.Single(craft.installedParts);
            Assert.Equal("PFT_T1StationCore", craft.installedParts[0].defName);
            Assert.NotNull(world.Deployment.FindPayload(first.craftId));
            Assert.Equal("PFT_T1CoreModule", world.Deployment.FindPayload(first.craftId)!.moduleDefName);
            Assert.Equal(1, world.Deployment.FindPayload(first.craftId)!.layoutVersion);
            Assert.Equal(0, world.Deployment.FindPayload(first.craftId)!.crewCapacity);
            FuelSummary fuel = world.Fueling.GetActualFuel(first.craftId);
            Assert.Single(fuel.tanks);
            Assert.Equal(20000f, fuel.totalCapacityKg, 3);
            Assert.Equal(20000f, fuel.totalActualKg, 3);
        }

        [Fact]
        public void Reservations_ConflictAndRelease_ProductRemainsSelectableForAnotherCarrier()
        {
            using var world = new FakeGame();
            using var defs = new TestDefs();

            CraftProductResult made = world.Products.CompleteBuild(Request(), Design(), "pad:7:order:2");
            Assert.True(made.success, made.message);
            Assert.True(world.Products.MarkParked(made.productId, 3, 12, 9));
            CraftRecord craft = world.Registry.Get(made.craftId)!;
            int craftCount = world.Registry.Crafts.Count;

            Assert.True(world.Products.TryReserve(made.craftId, "order:31", out string reason), reason);
            Assert.False(world.Products.TryReserve(made.craftId, "order:32", out string conflict));
            Assert.Contains("已预留", conflict);
            Assert.Single(world.Products.GetAvailableProducts());

            // 运输任务取消/换箭：只释放预留，不动船籍、成品记录与状态。
            Assert.True(world.Products.Release(made.craftId, "order:31", out reason), reason);
            Assert.True(world.Products.TryReserve(made.craftId, "order:32", out reason), reason);
            Assert.Equal(craftCount, world.Registry.Crafts.Count);
            Assert.Same(craft, world.Registry.Get(made.craftId));
            Assert.Equal(CraftState.Ready, craft.state);
            Assert.Equal(-1, craft.mapId);
            Assert.Equal(1, world.Products.Products.Count);
            Assert.Equal("order:32", world.Products.FindByCraftId(made.craftId)!.reservedBy);
        }

        [Fact]
        public void ProductService_ScribeRoundTrip_KeepsOneProductAndRejectsDuplicateRegistration()
        {
            using var world = new FakeGame();
            using var defs = new TestDefs();
            CraftProductResult made = world.Products.CompleteBuild(Request(), Design(), "pad:7:order:3");
            Assert.True(made.success, made.message);
            Assert.True(world.Products.MarkParked(made.productId, 3, 5, 6));

            string path = Path.Combine(Path.GetTempPath(), "pfl-t1-product-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                Scribe.saver.InitSaving(path, "product-test");
                world.Products.ExposeData();
                Scribe.saver.FinalizeSaving();

                var loaded = new GroundCraftProductService(world.Game);
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.Single(loaded.Products);
                GroundCraftProductRecord restored = loaded.Products[0];
                Assert.Equal(made.productId, restored.productId);
                Assert.Equal(made.craftId, restored.craftId);
                Assert.Equal("pad:7:order:3", restored.buildKey);
                Assert.Equal(GroundCraftProductState.Parked, restored.state);
                Assert.Equal(3, restored.mapId);
                Assert.Equal(5, restored.cellX);
                Assert.Equal(6, restored.cellZ);
                CraftProductResult replay = loaded.CompleteBuild(Request(), Design(), "pad:7:order:3");
                Assert.True(replay.success, replay.message);
                Assert.False(replay.created);
                Assert.Equal(made.craftId, replay.craftId);
                Assert.Single(loaded.Products);
                Assert.Single(world.Registry.Crafts);
            }
            finally
            {
                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
