using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>T2 整船挂载/组合发射/按挂载关系分离（托管，不启动游戏）。</summary>
    public sealed class CraftMountRuntimeTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftDeploymentService Deployment;
            public readonly CraftFuelingService Fueling;
            public readonly GroundCraftProductService Products;
            public readonly CraftMountService Mounts;
            public readonly SpaceGameComp SpaceGame;
            public readonly SpaceDebrisTracker Tracker;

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
                Mounts = CraftMountService.Require();
                SpaceGame = new SpaceGameComp(Game);
                Tracker = new SpaceDebrisTracker(Game);
                Game.components.Add(SpaceGame);
                Game.components.Add(Tracker);
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestDefs : IDisposable
        {
            private readonly ShipPartDef[] previousParts = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            private readonly CraftModuleDef[] previousModules = DefDatabase<CraftModuleDef>.AllDefsListForReading.ToArray();

            public TestDefs()
            {
                ComponentRegistry.RegisterBuiltIns();
                AddPart(new ShipPartDef { defName = "PFT_T2Tank", label = "T2 母箭罐", category = "tank", massKg = 1000f, boundsX = 3f, boundsY = 6f, boundsZ = 3f, tankCapacityKg = 5000f, propellantDefName = "PF_Propellant_Chemical", tankInitialKg = 0f });
                AddPart(new ShipPartDef { defName = "PFT_T2Engine", label = "T2 母箭引擎", category = "thruster", massKg = 500f, boundsX = 2f, boundsY = 4f, boundsZ = 2f, exhaustVelocity = 3000f, massFlowRate = 200f, propellantDefName = "PF_Propellant_Chemical" });
                AddPart(new ShipPartDef { defName = "PFT_T2Control", label = "T2 母箭控制", category = "control", massKg = 100f, boundsX = 1f, boundsY = 2f, boundsZ = 1f });
                var core = new ShipPartDef
                {
                    defName = "PFT_T2Core", label = "T2 核心舱", category = "thruster", massKg = 12000f,
                    boundsX = 8f, boundsY = 30f, boundsZ = 8f, stackLengthMeters = 30f, shape = InertiaTensor.Shape.Cylinder,
                    exhaustVelocity = 3000f, massFlowRate = 100f, propellantDefName = "PF_Propellant_Chemical",
                    tankCapacityKg = 20000f, tankInitialKg = 0f,
                    capabilityTags = new List<string> { "Mobility", "Autonomous", "RemoteControl", "Communication", "Refuel" }
                };
                core.presets.Add(new PartComponentPreset
                {
                    typeId = "PropellantTankComponentData",
                    parameters = new List<PartComponentPresetParam>
                    {
                        new() { key = "capacityKg", value = "20000" },
                        new() { key = "massKg", value = "20000" },
                        new() { key = "propellant", value = "PF_Propellant_Chemical" }
                    }
                });
                core.presets.Add(new PartComponentPreset { typeId = "ControlCoreComponentData" });
                AddPart(core);
                var layout = new CraftLayoutSnapshot { width = 3, height = 3, hull = new CraftHullSpec { bounds = new Vector3(3f, 4f, 3f) } };
                for (int z = 0; z < 3; z++) for (int x = 0; x < 3; x++) layout.cells.Add(new CraftLayoutCell(x, z, "Concrete", "RoofConstructed"));
                DefDatabase<CraftModuleDef>.Add(new CraftModuleDef
                {
                    defName = "PFT_T2CoreModule", label = "T2 核心舱模块", category = CraftModuleCategory.Core,
                    crewCapacity = 0f, requiresHostCore = false, layout = layout,
                    deploymentMethod = ModuleDeploymentRules.DeploymentMethodIndependentMap, resultKind = CraftKind.Station
                });
            }

            private static void AddPart(ShipPartDef def) => DefDatabase<ShipPartDef>.Add(def);

            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previousParts);
                DefDatabase<CraftModuleDef>.Clear();
                DefDatabase<CraftModuleDef>.Add(previousModules);
            }
        }

        private static RocketDesignSpec HostDesign() => new()
        {
            rocketDefName = "PFT_T2Rocket", CabinType = RocketCabinType.None, frameSize = 3, mapWidth = 60, mapHeight = 60,
            parts = new List<DesignPartSpec>
            {
                new() { defName = "PFT_T2Tank", category = "tank", quantity = 1, parallelCount = 1, stageId = 0, installPosition = "" },
                new() { defName = "PFT_T2Engine", category = "thruster", quantity = 1, parallelCount = 1, stageId = 0, installPosition = "" },
                new() { defName = "PFT_T2Control", category = "control", quantity = 1, parallelCount = 1, stageId = 0, installPosition = "" }
            },
            payloads = new List<RocketPayloadSpec>()
        };

        private static RocketDesignSpec CoreDesign() => new()
        {
            rocketDefName = "PFT_T2Rocket", CabinType = RocketCabinType.None, frameSize = 3, mapWidth = 60, mapHeight = 60,
            parts = new List<DesignPartSpec>
            {
                new() { defName = "PFT_T2Core", category = "thruster", quantity = 1, parallelCount = 1, stageId = 0, installPosition = "" }
            },
            payloads = new List<RocketPayloadSpec>()
        };

        private static CraftRecord Host(FakeGame world, double fuelKg)
        {
            CraftRecord host = world.Registry.CreateCraft(null, CraftKind.RocketStack, "T2 母箭", 0);
            host.state = CraftState.Ready;
            host.assemblyDesign = HostDesign();
            world.Fueling.RegisterTank(host.craftId, new FuelTankRecord
            {
                partId = "host-tank", partDefName = "PFT_T2Tank", propellantDefName = "PF_Propellant_Chemical", stageId = 0,
                capacityKg = 5000f, actualKg = (float)fuelKg, isManual = true
            }, markManual: true);
            return host;
        }

        private static (CraftRecord craft, CraftProductResult result) Core(FakeGame world, string name, double fuelKg, float hp)
        {
            var request = new GroundCraftProductRequest
            {
                moduleDefName = "PFT_T2CoreModule", name = name, designId = "pft-t2-core", designName = name,
                category = CraftModuleCategory.Core, resultKind = CraftKind.Payload, factionId = 0, layoutVersion = 1
            };
            CraftProductResult made = world.Products.CompleteBuild(request, CoreDesign(), "pad:2:order:" + name);
            Assert.True(made.success, made.message);
            Assert.True(world.Products.MarkParked(made.productId, 1, 5, 7));
            CraftRecord craft = world.Registry.Get(made.craftId)!;
            craft.installedParts[0].hp = hp;
            PartPlacement part = craft.installedParts[0];
            world.Fueling.RegisterTank(craft.craftId, new FuelTankRecord
            {
                partId = part.instanceId, partDefName = part.defName, propellantDefName = "PF_Propellant_Chemical", stageId = part.stageId,
                capacityKg = 20000f, actualKg = (float)fuelKg, isManual = true
            }, markManual: true);
            return (craft, made);
        }

        private static (SpaceEntityGroup group, SpaceEntity entity) LaunchGroup(FakeGame world, CraftMountFlightAssembly assembly)
        {
            List<SpacePart> parts = DesignPartAssembler.BuildParts(assembly.design, 60, 60, out _, includeUnknownDefs: false, includeCabin: false,
                stageGapMeters: RocketDesignRules.StageGapMeters);
            var group = new SpaceEntityGroup(900, 0)
            {
                IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 0,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)new DVector3(7000000, 0, 0),
                    velocitySystem = (SystemVec3)new DVector3(0, 0, 7500),
                    rotation = DQuaternion.identity
                }
            };
            group.angularVelocity = new DVector3(0, 0.01, 0);
            var entity = new SpaceEntity(901, 0)
            {
                GroupId = 900, HasMap = false, IsMovable = true, IsAffectedByGravity = true, CanInteract = false, IsSelectable = true
            };
            entity.SetParts(parts);
            world.SpaceGame.RegisterGroup(group);
            world.SpaceGame.RegisterEntity(entity);
            return (group, entity);
        }

        [Fact]
        public void MountPreservesFrozenState_AndCombinedAssemblyKeepsChildFuelAsInertMass()
        {
            using var world = new FakeGame();
            using var defs = new TestDefs();
            CraftRecord host = Host(world, 3000);
            (CraftRecord c1, CraftProductResult p1) = Core(world, "C1", 5000, 37f);
            (CraftRecord c2, CraftProductResult p2) = Core(world, "C2", 8000, 100f);
            c1.installedParts[0].condition = 0.6f;
            c1.installedParts[0].isDestroyed = false;

            CraftMountPreview preview = world.Mounts.PreviewMount(host.craftId, c1.craftId);
            Assert.True(preview.allowed, preview.message);
            Assert.Equal(5000, preview.childFuelKg, 3);
            Assert.Equal(12000, preview.childDryMassKg, 3);

            CraftMountResult mounted = world.Mounts.TryMount(host.craftId, c1.craftId, "top", "op-mount-1");
            Assert.True(mounted.success, mounted.message);
            Assert.Equal(CraftState.InTransit, c1.state);
            CraftMountRecord record = world.Mounts.Get(mounted.mountId)!;
            Assert.Single(record.childParts);
            Assert.Equal(37f, record.childParts[0].hp, 3);
            Assert.Equal(0.6f, record.childParts[0].condition, 3);
            Assert.Equal(5000f, record.childTanks.Single().actualKg, 3);

            CraftMountFlightAssembly? assembly = world.Mounts.BuildFlightAssembly(mounted.mountId, HostDesign(), out string why);
            Assert.NotNull(assembly);
            Assert.Equal("", why);
            Assert.Equal(4, assembly!.hostPartCount + assembly.childPartCount);
            Assert.Equal(1, assembly.childPartCount);
            Assert.Contains(assembly.design.parts, p => p.stageId < 0 && p.defName == "PFT_T2Core");
            // C 的油存在、计入质量，但不进入 L 的活动级；活动级只剩 L 的 0 级。
            HashSet<int> active = StagePartition.ActiveStages(DesignPartAssembler.BuildParts(assembly.design, 60, 60, out _,
                includeUnknownDefs: false, includeCabin: false, stageGapMeters: RocketDesignRules.StageGapMeters));
            Assert.DoesNotContain(-1, active);
            Assert.Contains(0, active);
            Assert.Equal(3000, assembly.hostFuelKg, 3);
            Assert.Equal(5000, assembly.childFuelKg, 3);
            Assert.Equal(3000 + 5000, assembly.load.Tanks.Sum(t => t.MassKg), 3);
            // 同型号不同油量：C2 的组合质量应更大，且两艘 C 的 craftId 不同。
            CraftMountResult mounted2 = world.Mounts.TryMount(host.craftId, c2.craftId, "top", "op-mount-2");
            Assert.False(mounted2.success);
            Assert.Equal(CraftMountCodes.HostBusy, mounted2.code);
            Assert.NotEqual(c1.craftId, c2.craftId);

            // 发射前解挂：返回待选状态，原船籍/成品记录保留。
            Assert.True(world.Mounts.TryUnmount(mounted.mountId, out string unmountWhy), unmountWhy);
            Assert.Equal(CraftState.Ready, c1.state);
            Assert.NotNull(world.Products.FindByCraftId(c1.craftId));
            Assert.Same(c1, world.Registry.Get(c1.craftId));
            Assert.True(world.Mounts.TryMount(host.craftId, c1.craftId, "top", "op-mount-3").success);
        }

        [Fact]
        public void SeparationMovesOnlyMountedChildParts_AndWritesBackHpAndFuel()
        {
            using var world = new FakeGame();
            using var defs = new TestDefs();
            CraftRecord host = Host(world, 3000);
            (CraftRecord child, _) = Core(world, "C-sep", 5000, 37f);
            child.installedParts[0].condition = 0.6f;
            CraftMountResult mounted = world.Mounts.TryMount(host.craftId, child.craftId, "top", "op-sep-1");
            Assert.True(mounted.success, mounted.message);
            CraftMountFlightAssembly assembly = world.Mounts.BuildFlightAssembly(mounted.mountId, HostDesign(), out string why)!;
            Assert.NotNull(assembly);
            (SpaceEntityGroup parentGroup, SpaceEntity parentEntity) = LaunchGroup(world, assembly);
            Assert.Single(parentEntity.Parts.Where(p => p.stageId < 0));
            Assert.True(world.Mounts.BindAfterLaunch(mounted.mountId, 77, parentGroup.GroupId, parentEntity.EntityId, out string bindWhy), bindWhy);
            Assert.Equal(CraftState.InTransit, child.state);
            Assert.Equal(-1, child.groupId);
            Assert.Equal(37f, parentEntity.Parts.Single(p => p.stageId < 0).hp, 3);
            // 飞行中消耗 C 的 1200 kg 油，分离后必须写回原 C 的账本。
            PropellantTankComponentData tank = parentEntity.Parts.Single(p => p.stageId < 0).GetComponent<PropellantTankComponentData>()!;
            tank.massKg = 3800.0;

            List<int> hostPartIds = parentEntity.Parts.Where(p => p.stageId >= 0).Select(p => p.partId).ToList();
            CraftMountSeparationResult sep = world.Mounts.TrySeparate(mounted.mountId);
            Assert.True(sep.success, sep.message);
            Assert.Equal(CraftMountCodes.Ok, sep.code);
            Assert.Equal(CraftState.Ready, child.state);
            Assert.Equal(sep.childGroupId, child.groupId);
            Assert.Equal(sep.childEntityId, child.entityId);
            Assert.NotEqual(parentGroup.GroupId, child.groupId);
            SpaceEntityGroup? childGroup = world.SpaceGame.GetGroupById(child.groupId);
            SpaceEntity? childEntity = world.SpaceGame.GetEntityById(child.entityId);
            Assert.NotNull(childGroup);
            Assert.NotNull(childEntity);
            Assert.False(childGroup!.IsDebris);
            Assert.True(childGroup.IsCollidable);
            Assert.Equal(parentGroup.CelestialBodyId, childGroup.CelestialBodyId);
            Assert.Equal(parentGroup.CurrentOrbit.rotation, childGroup.CurrentOrbit.rotation);
            Assert.Equal(parentGroup.angularVelocity, childGroup.angularVelocity);
            Assert.Equal(1, childEntity!.Parts.Count);
            Assert.All(childEntity.Parts, p => Assert.Equal(0, p.stageId));
            Assert.All(parentEntity.Parts, p => Assert.Contains(p.partId, hostPartIds));
            Assert.DoesNotContain(parentEntity.Parts, p => p.stageId < 0);
            // 分离冲量：两组的原点/速度不同且都有限，C 不再继承零速度。
            Assert.NotEqual(parentGroup.CurrentOrbit.positionSystem.v, childGroup.CurrentOrbit.positionSystem.v);
            Assert.NotEqual(parentGroup.CurrentOrbit.velocitySystem.v, childGroup.CurrentOrbit.velocitySystem.v);
            Assert.True(childGroup.CurrentOrbit.positionSystem.v.magnitude > 6.9e6);
            Assert.True(childGroup.CurrentOrbit.velocitySystem.v.magnitude > 7000);
            // 原 C 的损伤/维护/油量写回。
            Assert.Equal(37f, child.installedParts[0].hp, 3);
            Assert.Equal(0.6f, child.installedParts[0].condition, 3);
            Assert.False(child.installedParts[0].isDestroyed);
            Assert.Equal(3800f, world.Fueling.GetActualFuel(child.craftId).totalActualKg, 3);
            // 重复分离/解挂幂等/拒绝。
            CraftMountSeparationResult again = world.Mounts.TrySeparate(mounted.mountId);
            Assert.True(again.success);
            Assert.Equal(CraftMountCodes.AlreadySeparated, again.code);
            Assert.False(world.Mounts.TryUnmount(mounted.mountId, out string unmountWhy));
            Assert.NotEqual("", unmountWhy);
            // 母组保留 L，不产生空母组；C 独立组不是碎片。
            Assert.Single(parentGroup.GetEntityIds());
            Assert.Single(childGroup.GetEntityIds());
        }
    }
}
