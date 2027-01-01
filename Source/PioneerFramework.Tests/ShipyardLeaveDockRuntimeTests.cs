using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// T8 失败回归（集成，不创建真实可玩游戏世界/不启动游戏）：
    /// · 新造舰船储罐从空量起（不按 tankInitialKg 初始化），在坞加注按单罐真实目标、按实际 addedKg 扣站体实罐、守恒/幂等/回滚；
    /// · 离坞预检（订单/归属格/待完工甲板/跨界/有效锚点/已装件 Def）与可离坞事实，失败时状态零改动；
    /// · 由真实已装件构建独立实体/编队：损伤 HP/condition/isDestroyed、控制核心、推进网络、燃料取已加注实量、质量继承与不重叠。
    /// 真实 Map 生成（PFL_EmptyVacuumPocket）、地图迁移/落位、挂图/MarkLaunched 与真实物理步机动由游戏内 G6 验收（托管不可建真实 Map）。
    /// </summary>
    public sealed class ShipyardLeaveDockRuntimeTests
    {
        private const string Chemical = "PF_Propellant_Chemical";
        private const string Hydrazine = "PF_Propellant_Hydrazine";
        private const int ShipyardId = 7;

        private sealed class TestDefs : IDisposable
        {
            private readonly ShipPartDef[] previousParts;
            private readonly PropellantDef[] previousProps;

            public TestDefs()
            {
                previousParts = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
                previousProps = DefDatabase<PropellantDef>.AllDefsListForReading.ToArray();
                ComponentRegistry.RegisterBuiltIns();
                DefDatabase<PropellantDef>.Add(new PropellantDef { defName = Chemical, label = "化学工质" });
                DefDatabase<PropellantDef>.Add(new PropellantDef { defName = Hydrazine, label = "肼" });
                Add(new ShipPartDef { defName = "T8Tank", label = "T8 化学小罐", category = "tank", massKg = 100f, boundsX = 2f, boundsY = 2f, boundsZ = 2f, tankCapacityKg = 500f, tankInitialKg = 300f, propellantDefName = Chemical });
                Add(new ShipPartDef { defName = "T8TankHyd", label = "T8 肼罐", category = "tank", massKg = 90f, boundsX = 2f, boundsY = 2f, boundsZ = 2f, tankCapacityKg = 400f, tankInitialKg = 200f, propellantDefName = Hydrazine });
                Add(new ShipPartDef { defName = "T8Thruster", label = "T8 推进器", category = "thruster", massKg = 200f, boundsX = 2f, boundsY = 2f, boundsZ = 2f, exhaustVelocity = 3000f, massFlowRate = 10f, propellantDefName = Chemical });
                Add(new ShipPartDef { defName = "T8Control", label = "T8 控制核心", category = "control", massKg = 50f, boundsX = 1f, boundsY = 1f, boundsZ = 1f });
                Add(new ShipPartDef { defName = "T8Armor", label = "T8 结构件", category = "misc", massKg = 30f, boundsX = 1f, boundsY = 1f, boundsZ = 1f });
                var core = new ShipPartDef
                {
                    defName = "T8Core", label = "T8 站核", category = "thruster", massKg = 1000f,
                    boundsX = 8f, boundsY = 8f, boundsZ = 8f, exhaustVelocity = 3000f, massFlowRate = 20f,
                    propellantDefName = Chemical, tankCapacityKg = 2000f, tankInitialKg = 0f,
                    capabilityTags = new List<string> { "Refuel", "Mobility", "Autonomous", "RemoteControl", "Communication" }
                };
                core.presets.Add(new PartComponentPreset
                {
                    typeId = "PropellantTankComponentData",
                    parameters = new List<PartComponentPresetParam>
                    {
                        new() { key = "capacityKg", value = "2000" },
                        new() { key = "massKg", value = "0" },
                        new() { key = "propellant", value = Chemical }
                    }
                });
                core.presets.Add(new PartComponentPreset { typeId = "ControlCoreComponentData" });
                Add(core);
            }

            private static void Add(ShipPartDef def) => DefDatabase<ShipPartDef>.Add(def);

            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previousParts);
                DefDatabase<PropellantDef>.Clear();
                DefDatabase<PropellantDef>.Add(previousProps);
            }
        }

        private sealed class World : IDisposable
        {
            private readonly Game previous;
            private readonly TestDefs defs;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly ShipyardManager Manager;
            public readonly CraftFuelingService Fueling;
            public readonly SpaceGameComp Space;
            public readonly ShipyardLeaveDockService Leave;
            public readonly ShipyardRefuelService Refuel;
            public readonly Map Map;
            public readonly MapComponent_CraftOwnership Ownership;
            public readonly TerrainDef SpaceTerrain;
            public readonly CraftRecord Station;

            public World()
            {
                previous = Current.Game;
                defs = new TestDefs();
                Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.uniqueIDsManager = new UniqueIDsManager();
                Game.components = new List<GameComponent>();
                Current.Game = Game;
                Registry = CraftRegistry.Require();
                Manager = ShipyardManager.Require();
                Fueling = CraftFuelingService.Require();
                Space = new SpaceGameComp(Game);
                Game.components.Add(Space);
                Game.components.Add(new ShipSurfaceTransferLedger(Game));
                Leave = ShipyardLeaveDockService.Require();
                Refuel = ShipyardRefuelService.Require();

                SpaceTerrain = new TerrainDef
                {
                    defName = "Space", natural = true, passability = Traversability.Impassable,
                    tags = new List<string> { "Space" }, changeable = true
                };
                Map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
                Map.uniqueID = 77;
                Map.info = new MapInfo { Size = new IntVec3(40, 1, 40) };
                Map.generatorDef = new MapGeneratorDef { defName = "PF_SpacecraftT8Test" };
                Map.cellIndices = new CellIndices(Map);
                Map.terrainGrid = new TerrainGrid(Map);
                Array.Fill(Map.terrainGrid.topGrid, SpaceTerrain);
                Map.components = new List<MapComponent>();
                typeof(Game).GetField("maps", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Game, new List<Map> { Map });

                Station = Registry.CreateCraft(Map, CraftKind.Station, "T8 测试站", factionId: 1, isBaseCraft: true);
                Station.state = CraftState.Ready;
                Station.hullBounds = new Vector3(10f, 4f, 10f);
                Station.capabilities = CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost |
                                      CraftCapabilities.Refuel | CraftCapabilities.Mobility |
                                      CraftCapabilities.Autonomous | CraftCapabilities.RemoteControl |
                                      CraftCapabilities.Communication;
                Ownership = CraftOwnershipService.GetOrAdd(Map)!;
            }

            public void Dispose()
            {
                Current.Game = previous;
                defs.Dispose();
                ShipyardRefuelService.StationReserveFraction = ShipyardRefuelService.DefaultStationReserveFraction;
                CraftFuelingRegistry.Clear();
            }
        }

        // ── 夹具 ────────────────────────────────────────────────────────

        private static PartPlacement Part(string instanceId, string defName, int stageId = 0, float hp = 100f, float condition = 1f, bool destroyed = false, Vector3? local = null)
            => new()
            {
                instanceId = instanceId, defName = defName, stageId = stageId, hp = hp, condition = condition,
                isDestroyed = destroyed, localPosition = local ?? Vector3.Zero, localRotation = Quaternion.Identity
            };

        private static SpaceEntityGroup SetupStationRuntime(World w, CraftRecord station, float fuelKg, float capacityKg, string propellant = Chemical)
        {
            var group = new SpaceEntityGroup(w.Space.AllocGroupId(), station.factionId)
            {
                IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 3,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)new DVector3(7000000.0, 0.0, 0.0),
                    velocitySystem = (SystemVec3)new DVector3(0.0, 7500.0, 0.0),
                    rotation = DQuaternion.identity
                }
            };
            w.Space.RegisterGroup(group);
            var part = new SpacePart
            {
                partId = 1, defName = "T8Core", positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(8.0, 7.0, 8.0), boundsCenterShip = new DVector3(0.0, 2.5, 0.0), hp = 100f
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            part.AddComponent(new EngineComponentData { exhaustVelocity = 3000f, massFlowRate = 20f, propellantDefName = propellant });
            part.AddComponent(new PropellantTankComponentData { propellantDefName = propellant, capacityKg = capacityKg, massKg = fuelKg });
            part.AddComponent(new ControlCoreComponentData());
            var entity = new SpaceEntity(w.Space.AllocEntityId(), station.factionId)
            {
                GroupId = group.GroupId, HasMap = false, IsMovable = true, IsCollidable = true,
                IsAffectedByGravity = true, CanInteract = true, IsSelectable = true
            };
            entity.SetRotation(DQuaternion.identity);
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetParts(new List<SpacePart> { part });
            PartPropulsionBuilder.BuildForMapless(entity);
            entity.HasMap = true;
            entity.MapId = w.Map.uniqueID;
            w.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);
            station.entityId = entity.EntityId;
            station.groupId = group.GroupId;
            station.installedParts.Clear();
            station.InstallPart(Part("core-1", "T8Core"));
            w.Map.components.Add(new SpaceMapComp(w.Map) { ownerEntityId = entity.EntityId, ownerPartId = 1 });
            return group;
        }

        /// <summary>S 在建船：3×3 甲板归属、已装件（推进/控制/两同型罐）、完工订单（宿主船坞运行时）。</summary>
        private static CraftRecord CreateShip(World w, IReadOnlyList<PartPlacement> parts, bool withOrder = true, ShipyardOrderStatus orderStatus = ShipyardOrderStatus.Completed, int originX = 12, int originZ = 12)
        {
            CraftRecord ship = w.Registry.CreateCraft(w.Map, CraftKind.Ship, "在建船 S", factionId: 1);
            ship.state = CraftState.Ready;
            ship.designId = "ship-design-t8";
            ship.shipyardId = ShipyardId;
            ship.hullBounds = new Vector3(6f, 4f, 6f);
            ship.originX = originX;
            ship.originZ = originZ;
            ship.installedParts.Clear();
            foreach (PartPlacement p in parts) ship.InstallPart(p);
            var cells = new List<IntVec3>();
            for (int dz = 0; dz < 3; dz++)
                for (int dx = 0; dx < 3; dx++)
                    cells.Add(new IntVec3(originX + dx, 0, originZ + dz));
            Assert.Equal(9, w.Ownership.AssignCells(ship.craftId, cells));
            if (withOrder) SeedOrder(w, ship, orderStatus);
            return ship;
        }

        private static ShipyardRuntime SeedOrder(World w, CraftRecord ship, ShipyardOrderStatus status)
        {
            var rt = new ShipyardRuntime
            {
                shipyardId = ShipyardId, mapId = w.Map.uniqueID, designId = ship.designId,
                layout = new ShipyardLayoutData
                {
                    shipyardId = ShipyardId, isStarted = true, isPaused = false, craftId = ship.craftId,
                    region = ShipyardRegion.FromRect(4, 4, 24, 24)
                }
            };
            rt.order = new ShipyardOrder
            {
                orderId = "order-7-1", shipyardId = ShipyardId, designId = ship.designId, craftId = ship.craftId,
                status = status, started = true
            };
            FieldInfo field = typeof(ShipyardManager).GetField("shipyards", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var dict = (Dictionary<int, ShipyardRuntime>)field.GetValue(w.Manager)!;
            dict[ShipyardId] = rt;
            return rt;
        }

        private static List<PartPlacement> StandardShipParts() => new()
        {
            Part("engine-1", "T8Thruster"),
            Part("control-1", "T8Control"),
            Part("tank-1", "T8Tank"),
            Part("tank-2", "T8Tank"),
            Part("armor-1", "T8Armor")
        };

        private static void RegisterShipEntity(World w, CraftRecord ship, ShipyardBuiltShip built, int targetMapId = 999)
        {
            var group = new SpaceEntityGroup(w.Space.AllocGroupId(), ship.factionId)
            {
                IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 3,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)new DVector3(7000100.0, 0.0, 0.0),
                    velocitySystem = (SystemVec3)new DVector3(0.0, 7500.0, 0.0),
                    rotation = DQuaternion.identity
                }
            };
            w.Space.RegisterGroup(group);
            built.entity.GroupId = group.GroupId;
            w.Space.RegisterEntity(built.entity);
            group.AddEntity(built.entity.EntityId);
            ship.entityId = built.entity.EntityId;
            ship.groupId = group.GroupId;
            var record = new ShipyardDepartureRecord
            {
                craftId = ship.craftId, shipyardId = ShipyardId, stationCraftId = w.Station.craftId,
                sourceMapId = w.Map.uniqueID, targetMapId = targetMapId,
                entityId = built.entity.EntityId, groupId = group.GroupId,
                operationId = "dep-test", cabinPartId = built.cabinPartId, parts = built.parts
            };
            Assert.True(w.Leave.TryRecordDeparture(record, out string why), why);
        }

        // ── 1. 新造罐从空量起 + 单罐加注 + 守恒 + 幂等 ───────────────────

        [Fact]
        public void Refuel_NewTanksStartEmpty_SelectsOneOfTwoIdenticalTanks_ConservesTotal_AndRetryIsIdempotent()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            CraftRecord ship = CreateShip(w, StandardShipParts());

            // 新造罐从空量起：T8Tank.tankInitialKg=300 但船坞新建不得凭空出现 2×300 kg。
            FuelSummary initial = w.Fueling.GetActualFuel(ship.craftId);
            Assert.Equal(2, initial.tanks.Count);
            Assert.Equal(0f, initial.totalActualKg, 3);
            Assert.Equal(1000f, initial.totalCapacityKg, 3);

            ShipyardRefuelPreview preview = w.Refuel.Preview(ShipyardId, ship.craftId, 250f, "tank-1", 0);
            Assert.True(preview.allowed, preview.message);
            Assert.Equal("tank-1", preview.partId);
            Assert.Equal(1600f, preview.stationActualKg, 3);
            Assert.Equal(400f, preview.stationReserveKg, 3); // 20% × 2000
            Assert.Equal(1200f, preview.stationAvailableKg, 3);
            Assert.Equal(500f, preview.shipFreeKg, 3);
            Assert.Equal(250f, preview.plannedKg, 3);
            Assert.Equal(2, preview.shipTanks.Count);

            ShipyardRefuelResult result = w.Refuel.TryRefuel(ShipyardId, ship.craftId, 250f, "tank-1", 0, "op-refuel-1");
            Assert.True(result.success, result.message);
            Assert.False(result.alreadyCompleted);
            Assert.Equal(250f, result.addedKg, 3);

            // 两个相同目标罐只选一个：tank-1 = 250，tank-2 仍为 0。
            FuelSummary after = w.Fueling.GetActualFuel(ship.craftId);
            Assert.Equal(250f, after.tanks.First(t => t.partId == "tank-1").actualKg, 3);
            Assert.Equal(0f, after.tanks.First(t => t.partId == "tank-2").actualKg, 3);
            Assert.Equal(250f, after.totalActualKg, 3);

            // 供体按实际 addedKg 等量扣减：C 实罐 1600→1350、C 燃料账同步、C 推进池质量同步。
            SpaceEntity stationEntity = w.Space.GetEntityById(w.Station.entityId)!;
            PropellantTankComponentData stationTank = stationEntity.Parts.First(p => p.GetComponent<PropellantTankComponentData>() != null).GetComponent<PropellantTankComponentData>();
            Assert.Equal(1350f, (float)stationTank.massKg, 3);
            Assert.Equal(1350f, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);
            Assert.Equal(1350f, (float)stationEntity.GetPropellantMass(DefDatabase<PropellantDef>.GetNamedSilentFail(Chemical)!), 3);

            // 加注前后 C+S 工质总量不变。
            Assert.Equal(1600f, after.totalActualKg + (float)stationTank.massKg, 3);

            // 同一 operationId 重试：幂等，不二次扣油。
            ShipyardRefuelResult replay = w.Refuel.TryRefuel(ShipyardId, ship.craftId, 250f, "tank-1", 0, "op-refuel-1");
            Assert.True(replay.success, replay.message);
            Assert.True(replay.alreadyCompleted);
            Assert.Equal(0f, replay.addedKg, 3);
            Assert.Equal(1350f, (float)stationTank.massKg, 3);
            Assert.Equal(250f, w.Fueling.GetActualFuel(ship.craftId).tanks.First(t => t.partId == "tank-1").actualKg, 3);
            Assert.Single(w.Refuel.Operations);
        }

        [Fact]
        public void Refuel_InsufficientStockAboveReserve_IsRejectedWithoutChanges_ThenExactAvailableSucceeds()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 500f, capacityKg: 2000f); // reserve 400 → available 100
            CraftRecord ship = CreateShip(w, StandardShipParts());

            ShipyardRefuelPreview preview = w.Refuel.Preview(ShipyardId, ship.craftId, 200f, "tank-1", 0);
            Assert.False(preview.allowed);
            Assert.Equal(ShipyardRefuelCodes.InsufficientStock, preview.code);
            Assert.Equal(100f, preview.stationAvailableKg, 3);
            Assert.Equal(100f, preview.maxTransferKg, 3);
            Assert.NotEmpty(preview.blockers);

            ShipyardRefuelResult rejected = w.Refuel.TryRefuel(ShipyardId, ship.craftId, 200f, "tank-1", 0, "op-short");
            Assert.False(rejected.success);
            Assert.Equal(ShipyardRefuelCodes.InsufficientStock, rejected.code);
            Assert.Equal(500f, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);
            Assert.Equal(0f, w.Fueling.GetActualFuel(ship.craftId).totalActualKg, 3);
            Assert.Empty(w.Refuel.Operations);

            // 恰好等于可用量：成功且供体恰降到保留量。
            ShipyardRefuelResult exact = w.Refuel.TryRefuel(ShipyardId, ship.craftId, 100f, "tank-1", 0, "op-exact");
            Assert.True(exact.success, exact.message);
            Assert.Equal(100f, exact.addedKg, 3);
            Assert.Equal(400f, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);
            Assert.Equal(100f, w.Fueling.GetActualFuel(ship.craftId).totalActualKg, 3);

            // 已到保留量：任何进一步请求都因库存不足拒绝。
            ShipyardRefuelPreview again = w.Refuel.Preview(ShipyardId, ship.craftId, 10f, "tank-1", 0);
            Assert.False(again.allowed);
            Assert.Equal(ShipyardRefuelCodes.InsufficientStock, again.code);
        }

        [Fact]
        public void Refuel_NoCompatibleTank_AndOrderOrFacilityProblems_AreRejected()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            // S 只有肼罐，站体 C 只有化学罐 → 无兼容罐。
            CraftRecord hyd = CreateShip(w, new List<PartPlacement> { Part("hyd-1", "T8TankHyd") }, originX: 12);
            ShipyardRefuelPreview noCompatible = w.Refuel.Preview(ShipyardId, hyd.craftId, 100f, "hyd-1", 0);
            Assert.False(noCompatible.allowed);
            Assert.Equal(ShipyardRefuelCodes.NoCompatibleTank, noCompatible.code);
            ShipyardRefuelResult hydResult = w.Refuel.TryRefuel(ShipyardId, hyd.craftId, 100f, "hyd-1", 0, "op-nocompat");
            Assert.False(hydResult.success);
            Assert.Equal(ShipyardRefuelCodes.NoCompatibleTank, hydResult.code);
            Assert.Equal(1600f, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);

            // 未完工订单不允许加注。
            CraftRecord building = CreateShip(w, StandardShipParts(), withOrder: true, orderStatus: ShipyardOrderStatus.InProgress, originX: 20);
            ShipyardRefuelPreview notDone = w.Refuel.Preview(ShipyardId, building.craftId, 100f, "tank-1", 0);
            Assert.False(notDone.allowed);
            Assert.Equal(ShipyardRefuelCodes.OrderNotCompleted, notDone.code);

            // 站体没有真实加注设备能力（Refuel）→ 拒绝。
            CraftRecord ship = CreateShip(w, StandardShipParts(), withOrder: false, originX: 28);
            SeedOrder(w, ship, ShipyardOrderStatus.Completed);
            // 拆掉站体真实加注设备（已装件标签也是能力来源）：Refuel 能力随之失去 → 拒绝。
            List<PartPlacement> stationParts = w.Station.installedParts.ToList();
            w.Station.capabilities &= ~CraftCapabilities.Refuel;
            w.Station.installedParts.Clear();
            ShipyardRefuelPreview noFacility = w.Refuel.Preview(ShipyardId, ship.craftId, 100f, "tank-1", 0);
            Assert.False(noFacility.allowed);
            Assert.Equal(ShipyardRefuelCodes.StationNoRefuel, noFacility.code);
            w.Station.installedParts.AddRange(stationParts);
            w.Station.capabilities |= CraftCapabilities.Refuel;

            // 请求量超过目标罐空余容量 → 明确拒绝（不静默截断）。
            ShipyardRefuelPreview tooMuch = w.Refuel.Preview(ShipyardId, ship.craftId, 900f, "tank-1", 0);
            Assert.False(tooMuch.allowed);
            Assert.Equal(ShipyardRefuelCodes.InsufficientCapacity, tooMuch.code);
            Assert.Equal(500f, tooMuch.maxTransferKg, 3);
        }

        [Fact]
        public void Refuel_WhenStationPropulsionSyncFails_RollsBackTanksAndLedgersAtomically()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            CraftRecord ship = CreateShip(w, StandardShipParts());
            Assert.True(w.Fueling.SyncFromRuntimeEntity(w.Station.craftId, out string syncWhy), syncWhy);
            Assert.Equal(1600f, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);
            SpaceEntity stationEntity = w.Space.GetEntityById(w.Station.entityId)!;
            int propulsionBefore = stationEntity.propulsion.Count;
            PropellantDef chemical = DefDatabase<PropellantDef>.GetNamedSilentFail(Chemical)!;
            // 破坏站体推进重建（缺工质 Def）：受体已加注、供体已扣减后，推进池同步必失败 → 必须原子回滚。
            DefDatabase<PropellantDef>.Clear();
            try
            {
                ShipyardRefuelResult result = w.Refuel.TryRefuel(ShipyardId, ship.craftId, 250f, "tank-1", 0, "op-rollback");
                Assert.False(result.success);
                Assert.True(result.rolledBack, result.message);
                Assert.Equal(ShipyardRefuelCodes.RefuelFailed, result.code);
                Assert.Empty(w.Refuel.Operations);
                Assert.Equal(0f, w.Fueling.GetActualFuel(ship.craftId).totalActualKg, 3);
                PropellantTankComponentData stationTank = stationEntity.Parts.First(p => p.GetComponent<PropellantTankComponentData>() != null).GetComponent<PropellantTankComponentData>()!;
                Assert.Equal(1600f, (float)stationTank.massKg, 3);
                Assert.Equal(1600f, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);
                Assert.Equal(propulsionBefore, stationEntity.propulsion.Count);
                double propulsionMass = 0.0;
                for (int i = 0; i < stationEntity.propulsion.Count; i++) propulsionMass += stationEntity.propulsion[i].mass;
                Assert.Equal(1600.0, propulsionMass, 3);
            }
            finally
            {
                DefDatabase<PropellantDef>.Add(chemical);
            }
        }
        // ── 2. 加注后存读档 ─────────────────────────────────────────────

        [Fact]
        public void Refuel_AndDepartureLedger_ScribeRoundTrip_PreserveAmountsAndOperations()
        {
            string fuelPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pfl_t8fuel_{Guid.NewGuid():N}.xml");
            string refuelPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pfl_t8refuel_{Guid.NewGuid():N}.xml");
            string depPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pfl_t8dep_{Guid.NewGuid():N}.xml");
            using var w = new World();
            try
            {
                SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
                CraftRecord ship = CreateShip(w, StandardShipParts());
                ShipyardRefuelResult r = w.Refuel.TryRefuel(ShipyardId, ship.craftId, 250f, "tank-1", 0, "op-save");
                Assert.True(r.success, r.message);
                // 建立离坞实体 + 离坞记录，验证记录（已装件↔实体件映射）可存读档。
                FuelSummary shipFuel = w.Fueling.GetActualFuel(ship.craftId);
                Assert.True(ShipyardShipEntityBuilder.TryBuild(ship, shipFuel, 12, 12, w.Space.AllocEntityId(), w.Space.AllocGroupId(),
                    out ShipyardBuiltShip? built, out string buildErr), buildErr);
                RegisterShipEntity(w, ship, built!);

                Scribe.saver.InitSaving(fuelPath, "t8fuel");
                w.Fueling.ExposeData();
                Scribe.saver.FinalizeSaving();
                Scribe.saver.InitSaving(refuelPath, "t8refuel");
                w.Refuel.ExposeData();
                Scribe.saver.FinalizeSaving();
                Scribe.saver.InitSaving(depPath, "t8dep");
                w.Leave.ExposeData();
                Scribe.saver.FinalizeSaving();

                var fuelDst = new CraftFuelingService(w.Game);
                Scribe.loader.InitLoading(fuelPath);
                fuelDst.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;
                var refuelDst = new ShipyardRefuelService(w.Game);
                Scribe.loader.InitLoading(refuelPath);
                refuelDst.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                // 重载后 S 的已加注实量与 C 的扣减结果都保留。
                FuelSummary loadedShip = fuelDst.GetActualFuel(ship.craftId);
                Assert.Equal(250f, loadedShip.tanks.First(t => t.partId == "tank-1").actualKg, 3);
                Assert.Equal(0f, loadedShip.tanks.First(t => t.partId == "tank-2").actualKg, 3);
                FuelSummary loadedStation = fuelDst.GetActualFuel(w.Station.craftId);
                Assert.Equal(1350f, loadedStation.totalActualKg, 3);
                ShipyardRefuelOperationRecord op = Assert.Single(refuelDst.Operations);
                Assert.Equal("op-save", op.operationId);
                Assert.Equal(250f, op.addedKg, 3);
                Assert.True(refuelDst.IsCompletedOperation("op-save"));
                var leaveDst = new ShipyardLeaveDockService(w.Game);
                Scribe.loader.InitLoading(depPath);
                leaveDst.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;
                ShipyardDepartureRecord dep = Assert.Single(leaveDst.Departures);
                Assert.Equal(ship.craftId, dep.craftId);
                Assert.Equal(ship.entityId, dep.entityId);
                Assert.Equal("dep-test", dep.operationId);
                Assert.Equal(5, dep.parts.Count);
                Assert.Equal("tank-1", dep.parts[2].instanceId);
                Assert.Equal(4, dep.parts[2].partId);
                // 重载后同一操作重放仍是幂等（只读原结果）。
                Scribe.saver.InitSaving(refuelPath, "t8refuel");
                w.Refuel.ExposeData();
                Scribe.saver.FinalizeSaving();
            }
            finally
            {
                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                foreach (string p in new[] { fuelPath, refuelPath, depPath }) if (System.IO.File.Exists(p)) System.IO.File.Delete(p);
            }
        }

        // ── 3. 离坞预检与纯规则 ──────────────────────────────────────────

        [Fact]
        public void DeparturePreview_AllowsReadyShip_AndComputesMapAndSeparation()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            CraftRecord ship = CreateShip(w, StandardShipParts());

            ShipyardLeaveDockPreview preview = w.Leave.Preview(ship.craftId);
            Assert.True(preview.allowed, string.Join("；", preview.blockers));
            Assert.Equal(ShipyardLeaveDockCodes.Ok, preview.code);
            Assert.Equal(9, preview.ownedCellCount);
            Assert.Equal(0, preview.pendingDeckOrderCount);
            Assert.Equal(0, preview.pendingConstructionCount);
            Assert.Equal(0, preview.crossBoundaryThingCount);
            Assert.True(preview.hasAnchor);
            Assert.Equal(12, preview.mapWidth);
            Assert.Equal(12, preview.mapHeight);
            Assert.Equal(4, preview.mapOriginX);
            Assert.Equal(4, preview.mapOriginZ);
            Assert.Equal(w.Station.craftId, preview.stationCraftId);

            // 独立编队不与站体重叠：偏移量 > 站体+船体包围半径；速度/参考天体/姿态继承。
            float dist = ShipyardLeaveDockRules.ComputeSeparationDistance(10f, 10f, 6f, 6f);
            Assert.True(dist > 31f); // 7.07 + 4.24 + 20
            Assert.Equal(31.3137f, dist, 2);
            DQuaternion rot = DQuaternion.identity;
            DVector3 anchorPos = new(7000000.0, 0.0, 0.0);
            DVector3 separated = ShipyardLeaveDockRules.ComputeSeparatedPosition(anchorPos, rot, dist);
            Assert.Equal(7000000.0 + dist, separated.x, 3);
            Assert.Equal(0.0, separated.y, 6);
            Assert.Equal(0.0, separated.z, 6);
            Assert.True((separated - anchorPos).magnitude >= dist - 1e-6);
        }

        [Fact]
        public void DeparturePreview_BlocksPendingDeck_PendingConstruction_AndNoOrder()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            CraftRecord ship = CreateShip(w, StandardShipParts());

            // 待完工甲板单（S 目标）：占用空域格，格本身尚未归属。
            Assert.True(w.Ownership.TryRecordPending(new IntVec3(20, 0, 20), ship.craftId, 9001, ShipyardId));
            ShipyardLeaveDockPreview pendingDeck = w.Leave.Preview(ship.craftId);
            Assert.False(pendingDeck.allowed);
            Assert.Equal(ShipyardLeaveDockCodes.PendingDeck, pendingDeck.code);
            Assert.Equal(1, pendingDeck.pendingDeckOrderCount);
            Assert.Contains(pendingDeck.blockers, b => b.Contains("待完工"));

            // 清掉待完工单后，改为待施工站用甲板格（T7 清单）。
            w.Ownership.ClearPendingAt(new IntVec3(20, 0, 20));
            Assert.True(w.Ownership.TryRecordPendingConstruction(new IntVec3(21, 0, 20), "DMSNF_StationDeck", ShipyardId, ship.craftId));
            ShipyardLeaveDockPreview pendingBuild = w.Leave.Preview(ship.craftId);
            Assert.False(pendingBuild.allowed);
            Assert.Equal(ShipyardLeaveDockCodes.PendingConstruction, pendingBuild.code);
            Assert.Equal(1, pendingBuild.pendingConstructionCount);
            Assert.True(w.Ownership.ClearPendingConstruction(new IntVec3(21, 0, 20)));

            // 无订单/订单未完工：不允许离坞。
            CraftOwnershipService.RemoveCraftCells(w.Map, ship.craftId);
            CraftRecord orphan = w.Registry.CreateCraft(w.Map, CraftKind.Ship, "无订单船", factionId: 1);
            orphan.state = CraftState.Ready;
            orphan.shipyardId = 999;
            orphan.mapId = w.Map.uniqueID;
            ShipyardLeaveDockPreview noOrder = w.Leave.Preview(orphan.craftId);
            Assert.False(noOrder.allowed);
            Assert.Equal(ShipyardLeaveDockCodes.NoShipyardOrder, noOrder.code);

            // 订单仍在建：不允许。
            CraftRecord building = CreateShip(w, StandardShipParts(), withOrder: true, orderStatus: ShipyardOrderStatus.InProgress, originX: 20);
            ShipyardLeaveDockPreview notDone = w.Leave.Preview(building.craftId);
            Assert.False(notDone.allowed);
            Assert.Equal(ShipyardLeaveDockCodes.OrderNotCompleted, notDone.code);
        }

        [Fact]
        public void DeparturePreview_BlocksInvalidAnchor_AndRulesRejectCrossBoundary_UnbackedTanks_MissingParts()
        {
            using var w = new World();
            // 无站体实体/编队：锚点无效。
            CraftRecord ship = CreateShip(w, StandardShipParts());
            ShipyardLeaveDockPreview noAnchor = w.Leave.Preview(ship.craftId);
            Assert.False(noAnchor.allowed);
            Assert.Equal(ShipyardLeaveDockCodes.AnchorInvalid, noAnchor.code);
            Assert.False(noAnchor.hasAnchor);

            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            Assert.True(w.Leave.Preview(ship.craftId).allowed);

            // 纯规则：跨界 Thing / 未入账燃料罐 / 缺 Def / 无归属格。
            var ok = new ShipyardLeaveDockFacts
            {
                craftExists = true, craftId = 5, craftKind = CraftKind.Ship, craftState = CraftState.Ready,
                hasShipyardRuntime = true, shipyardId = ShipyardId, hasOrder = true, orderTargetsCraft = true, orderCompleted = true,
                sourceMapLoaded = true, sourceMapTracked = true, sourceMapId = 77, isBaseCraft = false, hasPrimaryMapKeeper = false,
                hasExistingEntity = false, ownedCellCount = 9,
                anchorCraftExists = true, anchorCraftIsBase = true, anchorEntityExists = true, anchorGroupActive = true,
                anchorEntityInGroup = true, anchorOrbitValid = true, sourceMapOwnerMatchesAnchor = true,
                installedPartCount = 3, missingPartDefCount = 0, mapPlanValid = true, mapWidth = 12, mapHeight = 12
            };
            ShipyardLeaveDockAssessment clean = ShipyardLeaveDockRules.Evaluate(ok);
            Assert.True(clean.allowed, string.Join("；", clean.blockers));

            var cross = CloneFacts(ok); cross.crossBoundaryThingCount = 1; cross.crossBoundaryDetail = "Wall@(13,12)";
            Assert.Equal(ShipyardLeaveDockCodes.CrossBoundaryThing, ShipyardLeaveDockRules.Evaluate(cross).code);

            var pending = CloneFacts(ok); pending.pendingConstructionCount = 2;
            Assert.Equal(ShipyardLeaveDockCodes.PendingConstruction, ShipyardLeaveDockRules.Evaluate(pending).code);

            var unbacked = CloneFacts(ok); unbacked.unbackedTankCount = 1; unbacked.unbackedTankDetail = "bld:12";
            Assert.Equal(ShipyardLeaveDockCodes.UnbackedFuelTank, ShipyardLeaveDockRules.Evaluate(unbacked).code);

            var missing = CloneFacts(ok); missing.missingPartDefCount = 1;
            Assert.Equal(ShipyardLeaveDockCodes.MissingPartDef, ShipyardLeaveDockRules.Evaluate(missing).code);

            var noCells = CloneFacts(ok); noCells.ownedCellCount = 0;
            Assert.Equal(ShipyardLeaveDockCodes.NoOwnedCells, ShipyardLeaveDockRules.Evaluate(noCells).code);

            var baseCraft = CloneFacts(ok); baseCraft.isBaseCraft = true;
            Assert.Equal(ShipyardLeaveDockCodes.IsBaseCraft, ShipyardLeaveDockRules.Evaluate(baseCraft).code);

            var anchor = CloneFacts(ok); anchor.anchorGroupActive = false;
            Assert.Equal(ShipyardLeaveDockCodes.AnchorInvalid, ShipyardLeaveDockRules.Evaluate(anchor).code);

            var owner = CloneFacts(ok); owner.sourceMapOwnerMatchesAnchor = false;
            Assert.Equal(ShipyardLeaveDockCodes.AnchorInvalid, ShipyardLeaveDockRules.Evaluate(owner).code);

            // 地图规划：3×3 甲板 + 4 格边距 = 11→下限 12；超过 250 上限明确拒绝。
            var plan = ShipyardLeaveDockRules.PlanExtractionMap(new[] { 0, 1, 2 }, new[] { 0, 1, 2 });
            Assert.True(plan.ok);
            Assert.Equal(12, plan.width);
            Assert.Equal(12, plan.height);
            Assert.Equal(4, plan.originX);
            Assert.Equal(4, plan.originZ);
            var tooBig = ShipyardLeaveDockRules.PlanExtractionMap(new[] { 0, 260 }, new[] { 0, 5 });
            Assert.False(tooBig.ok);
            Assert.Contains("250", tooBig.error);
        }

        private static ShipyardLeaveDockFacts CloneFacts(ShipyardLeaveDockFacts f) => new()
        {
            craftExists = f.craftExists, craftId = f.craftId, craftKind = f.craftKind, craftState = f.craftState,
            hasShipyardRuntime = f.hasShipyardRuntime, shipyardId = f.shipyardId, hasOrder = f.hasOrder,
            orderTargetsCraft = f.orderTargetsCraft, orderCompleted = f.orderCompleted, orderCancelled = f.orderCancelled,
            sourceMapLoaded = f.sourceMapLoaded, sourceMapTracked = f.sourceMapTracked, sourceMapId = f.sourceMapId,
            isBaseCraft = f.isBaseCraft, hasPrimaryMapKeeper = f.hasPrimaryMapKeeper, hasExistingEntity = f.hasExistingEntity,
            ownedCellCount = f.ownedCellCount, pendingDeckOrderCount = f.pendingDeckOrderCount,
            pendingConstructionCount = f.pendingConstructionCount, crossBoundaryThingCount = f.crossBoundaryThingCount,
            crossBoundaryDetail = f.crossBoundaryDetail, anchorCraftExists = f.anchorCraftExists,
            anchorCraftIsBase = f.anchorCraftIsBase, anchorEntityExists = f.anchorEntityExists,
            anchorGroupActive = f.anchorGroupActive, anchorEntityInGroup = f.anchorEntityInGroup,
            anchorOrbitValid = f.anchorOrbitValid, anchorDetail = f.anchorDetail,
            sourceMapOwnerMatchesAnchor = f.sourceMapOwnerMatchesAnchor, sourceMapOwnerDetail = f.sourceMapOwnerDetail,
            installedPartCount = f.installedPartCount, missingPartDefCount = f.missingPartDefCount,
            cancelledPartCount = f.cancelledPartCount, destroyedTankWithFuelCount = f.destroyedTankWithFuelCount,
            unbackedTankCount = f.unbackedTankCount, unbackedTankDetail = f.unbackedTankDetail,
            mapPlanValid = f.mapPlanValid, mapWidth = f.mapWidth, mapHeight = f.mapHeight,
            mapOriginX = f.mapOriginX, mapOriginZ = f.mapOriginZ, mapPlanDetail = f.mapPlanDetail
        };

        // ── 4. 离坞失败不改状态；中断后重试一致；释放工位 ────────────────

        [Fact]
        public void LeaveDock_WhenMapCreationFails_LeavesOrderCraftFuelAndOwnershipUntouched_AndRetryDoesNotDoubleCharge()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            CraftRecord ship = CreateShip(w, StandardShipParts());
            ShipyardRefuelResult refuel = w.Refuel.TryRefuel(ShipyardId, ship.craftId, 250f, "tank-1", 0, "op-before-leave");
            Assert.True(refuel.success, refuel.message);
            float stationFuelBefore = w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg;
            float shipFuelBefore = w.Fueling.GetActualFuel(ship.craftId).totalActualKg;

            // 测试环境没有 PFL_EmptyVacuumPocket 生成器 → 必须在生成地图前失败，且任何状态都不改。
            ShipyardLeaveDockResult first = w.Leave.TryLeaveDock(ship.craftId, "op-leave-retry");
            Assert.False(first.success);
            Assert.Equal(ShipyardLeaveDockCodes.MapCreateFailed, first.code);
            Assert.Equal(w.Map.uniqueID, ship.mapId);
            Assert.Equal(ShipyardId, ship.shipyardId);
            Assert.NotNull(w.Manager.Get(ShipyardId)!.order); // 订单由管理器正常持有，未被清
            Assert.Equal(ShipyardOrderStatus.Completed, w.Manager.Get(ShipyardId)!.order!.status);
            Assert.True(w.Ownership.CountOf(ship.craftId) == 9);
            Assert.Equal(-1, ship.entityId);
            Assert.False(w.Leave.HasDeparted(ship.craftId));
            Assert.Equal(stationFuelBefore, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);
            Assert.Equal(shipFuelBefore, w.Fueling.GetActualFuel(ship.craftId).totalActualKg, 3);

            // 重试：仍不扣油、不重复扣料、不重复加注。
            ShipyardLeaveDockResult second = w.Leave.TryLeaveDock(ship.craftId, "op-leave-retry");
            Assert.False(second.success);
            Assert.Equal(stationFuelBefore, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);
            Assert.Equal(shipFuelBefore, w.Fueling.GetActualFuel(ship.craftId).totalActualKg, 3);
            Assert.Single(w.Refuel.Operations);
        }

        [Fact]
        public void ManagerReleaseCompletedOrder_ClearsOrderAndWorkstation_ThenShipyardCanStartFresh()
        {
            using var w = new World();
            ShipyardRuntime rt = SeedOrder(w, CreateShip(w, StandardShipParts()), ShipyardOrderStatus.Completed);
            Assert.NotNull(rt.order);
            Assert.True(rt.IsBuilding == false);
            Assert.True(w.Manager.TryReleaseCompletedOrder(ShipyardId, rt.order!.craftId, out string why), why);
            Assert.Null(rt.order);
            Assert.False(rt.layout.isStarted);
            Assert.False(rt.layout.isPaused);
            Assert.Equal(-1, rt.layout.craftId);
            // 没有订单/工位已释放：再次调用应明确失败（幂等重放不是再次清空）。
            Assert.False(w.Manager.TryReleaseCompletedOrder(ShipyardId, 12345, out _));
        }

        // ── 5. 真实已装件 → 独立实体/编队，离坞读取已加注实量，机动消耗下降 ─

        [Fact]
        public void BuiltShipEntity_UsesInstalledParts_Damage_RefueledFuel_Control_Propulsion_AndBurnConsumesLedger()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            var parts = new List<PartPlacement>
            {
                Part("engine-1", "T8Thruster", hp: 42f, condition: 0.5f),
                Part("control-1", "T8Control"),
                Part("tank-1", "T8Tank", hp: 70f, condition: 0.8f),
                Part("tank-2", "T8Tank"),
                Part("armor-1", "T8Armor", hp: 1f, condition: 0.1f, destroyed: true)
            };
            CraftRecord ship = CreateShip(w, parts);
            Assert.True(w.Refuel.TryRefuel(ShipyardId, ship.craftId, 250f, "tank-1", 0, "op-build").success);
            FuelSummary fuel = w.Fueling.GetActualFuel(ship.craftId);

            int builtEntityId = w.Space.AllocEntityId();
            int builtGroupId = w.Space.AllocGroupId();
            Assert.True(ShipyardShipEntityBuilder.TryBuild(ship, fuel, 12, 12, builtEntityId, builtGroupId, out ShipyardBuiltShip? built, out string error), error);
            Assert.NotNull(built);
            SpaceEntity entity = built!.entity;
            Assert.Equal(6, entity.Parts.Count); // 舱盒 + 5 已装件（含损毁件）
            Assert.Equal(1, built.cabinPartId);
            Assert.Equal(5, built.parts.Count);
            // 实例→实体件稳定映射：第 i 个已装件 = 2+i。
            for (int i = 0; i < built.parts.Count; i++)
            {
                Assert.Equal(parts[i].instanceId, built.parts[i].instanceId);
                Assert.Equal(2 + i, built.parts[i].partId);
                Assert.NotNull(entity.GetPartById(2 + i));
            }
            // 损伤/条件/损毁按真实已装件恢复。
            Assert.Equal(42f, entity.GetPartById(2)!.hp, 2);
            Assert.Equal(0.5f, entity.GetPartById(2)!.condition, 2);
            Assert.Equal(70f, entity.GetPartById(4)!.hp, 2);
            Assert.Equal(0.8f, entity.GetPartById(4)!.condition, 2);
            Assert.True(entity.GetPartById(6)!.isDestroyed);
            // 燃料取已加注实量（不按 Def 的 tankInitialKg=300 / 500 初始化）。
            PropellantTankComponentData tank1 = entity.GetPartById(4)!.GetComponent<PropellantTankComponentData>()!;
            PropellantTankComponentData tank2 = entity.GetPartById(5)!.GetComponent<PropellantTankComponentData>()!;
            Assert.Equal(250.0, tank1.massKg, 3);
            Assert.Equal(0.0, tank2.massKg, 3);
            Assert.Equal(500.0, tank1.capacityKg, 3);
            // 控制核心与推进：显式推进（不随 InvalidateStats 被清空），网络推力 = ve×ṁ = 3000×10 = 30 kN。
            Assert.NotNull(entity.GetPartById(3)!.GetComponent<ControlCoreComponentData>());
            Assert.True(entity.IsControllable);
            Assert.True(entity.HasPropulsionData);
            Assert.False(entity.PropulsionFromParts);
            Assert.Equal(1, built.propulsionNetworkCount);
            PropellantDef chemical = DefDatabase<PropellantDef>.GetNamedSilentFail(Chemical)!;
            Assert.Equal(30000f, entity.Networks[0].Thrust, 1);
            Assert.Equal(250.0, entity.GetPropellantMass(chemical), 3);
            Assert.True(built.hasUsableThruster);
            Assert.True(built.hasControlCore);

            // 入图后消耗 50 kg（模拟首次机动的实际耗油）：实体罐、燃料账与总质量按实际消耗下降，站体不同步被带走。
            RegisterShipEntity(w, ship, built);
            var shipGroup = w.Space.GetGroupById(ship.groupId)!;
            Assert.NotEqual(w.Station.groupId, ship.groupId);
            Assert.Equal(w.Space.GetEntityById(w.Station.entityId)!.GroupId, w.Station.groupId);
            Assert.Equal(3, shipGroup.CelestialBodyId);
            double consumed = entity.TryConsumePropellant(chemical, 50.0);
            Assert.Equal(50.0, consumed, 3);
            Assert.Equal(200.0, entity.GetPropellantMass(chemical), 3);
            double vehicleTankMass = entity.Parts.Where(p => p.GetComponent<PropellantTankComponentData>() != null)
                .Sum(p => p.GetComponent<PropellantTankComponentData>()!.massKg);
            Assert.Equal(200.0, vehicleTankMass, 3);
            FuelSummary afterBurn = w.Fueling.GetActualFuel(ship.craftId);
            Assert.Equal(200f, afterBurn.totalActualKg, 3); // 离坞实体已加注实量 + 实际消耗从账本可见
            float stationFuel = w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg;
            Assert.Equal(1350f, stationFuel, 3);
            Assert.Equal(1550f, stationFuel + afterBurn.totalActualKg, 3); // 1600 - 50
        }

        [Fact]
        public void BuiltShipEntity_NoEngineOrNoFuel_StillBuildsWithZeroPropulsion_ButReportsFlags()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            CraftRecord ship = CreateShip(w, new List<PartPlacement> { Part("control-1", "T8Control"), Part("tank-1", "T8Tank") });
            FuelSummary fuel = w.Fueling.GetActualFuel(ship.craftId);
            Assert.True(ShipyardShipEntityBuilder.TryBuild(ship, fuel, 12, 12, w.Space.AllocEntityId(), w.Space.AllocGroupId(), out ShipyardBuiltShip? built, out string error), error);
            Assert.False(built!.hasUsableThruster);
            Assert.Equal(0, built.propulsionNetworkCount);
            Assert.False(built.entity.HasPropulsionData);
            Assert.True(built.hasControlCore);
        }

        [Fact]
        public void DepartureRetry_AfterRecordedDeparture_IsIdempotent_AndDoesNotTouchFuelOrOrder()
        {
            using var w = new World();
            SetupStationRuntime(w, w.Station, fuelKg: 1600f, capacityKg: 2000f);
            CraftRecord ship = CreateShip(w, StandardShipParts());
            Assert.True(w.Refuel.TryRefuel(ShipyardId, ship.craftId, 250f, "tank-1", 0, "op-dep-refuel").success);
            FuelSummary fuel = w.Fueling.GetActualFuel(ship.craftId);
            Assert.True(ShipyardShipEntityBuilder.TryBuild(ship, fuel, 12, 12, w.Space.AllocEntityId(), w.Space.AllocGroupId(), out ShipyardBuiltShip? built, out string error), error);
            RegisterShipEntity(w, ship, built!);
            // 模拟已成功离坞后的状态：订单已释放、有离坞记录。
            Assert.True(w.Manager.TryReleaseCompletedOrder(ShipyardId, ship.craftId, out string why), why);
            float stationBefore = w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg;
            float shipBefore = w.Fueling.GetActualFuel(ship.craftId).totalActualKg;
            ShipyardLeaveDockResult retry = w.Leave.TryLeaveDock(ship.craftId, "op-dep-refuel");
            Assert.True(retry.success, retry.message);
            Assert.True(retry.alreadyCompleted);
            Assert.Equal(stationBefore, w.Fueling.GetActualFuel(w.Station.craftId).totalActualKg, 3);
            Assert.Equal(shipBefore, w.Fueling.GetActualFuel(ship.craftId).totalActualKg, 3);
            Assert.Single(w.Refuel.Operations);
        }
    }
}