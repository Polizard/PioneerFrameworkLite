using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.ShipCoreTests
{
    /// <summary>
    /// 地表分体总装纯核测试（工作项 G / T03 / T13；交接稿 §2.2、§6）。
    /// 覆盖：适配保留部件/父件/位姿/折叠/带图标记；纯 Part 卫星无 fake cabin；对接偏移可测；
    /// 转运路径/阶段推进/自动执行/暂停取消重试幂等/设施丢失失败定位；发射三态分离；订单快照往返。
    /// </summary>
    public sealed class GroundFlowAdapterTests
    {
        private static readonly Dictionary<string, GroundPartInfo> Info = new()
        {
            ["tank"] = new GroundPartInfo { category = "tank", massKg = 2000f, tankCapacityKg = 20000f, bounds = new Vector3(3f, 10f, 3f) },
            ["thruster"] = new GroundPartInfo { category = "thruster", massKg = 500f, bounds = new Vector3(2f, 4f, 2f) },
            ["control"] = new GroundPartInfo { category = "control", massKg = 100f, bounds = new Vector3(1f, 2f, 1f) },
            ["mount"] = new GroundPartInfo { category = "misc", massKg = 80f, bounds = new Vector3(2f, 1f, 2f) },
            ["heavy"] = new GroundPartInfo { category = "misc", massKg = 300f, bounds = new Vector3(2f, 2f, 2f) },
            ["radiator"] = new GroundPartInfo { category = "radiator", massKg = 150f, bounds = new Vector3(6f, 2f, 1f), folds = true }
        };

        private static GroundPartInfo? Lookup(string name) => Info.TryGetValue(name, out GroundPartInfo i) ? i : (GroundPartInfo?)null;

        private static bool ShapeLookup(string name, out CraftPartShape shape)
        {
            if (Info.TryGetValue(name, out GroundPartInfo i))
            {
                shape = new CraftPartShape
                {
                    defName = name, bounds = i.bounds, foldedBounds = i.bounds, folds = i.folds,
                    surfaceMountable = true, interfaces = Array.Empty<CraftPartInterfaceDef>()
                };
                return true;
            }
            shape = default;
            return false;
        }

        private static GroundRocketAdapterOptions Options(float gap = 0.5f)
            => new() { PartLookup = Lookup, StackGapMeters = gap };

        internal static CraftDesign ShipDesign(bool hasMap = true, int mapW = 30, int mapH = 20)
        {
            var d = new CraftDesign
            {
                designId = "ship-1", name = "测试飞船", kind = CraftKind.Ship, revision = 3,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", defName = "", bounds = new Vector3(8f, 4f, 10f),
                    hasMap = hasMap, mapWidth = mapW, mapHeight = mapH, surfaceMountable = true
                }
            };
            Assert.True(ShipGeometry.TryAddPart(d, "mount", "", "surface+y", ShapeLookup, out PartPlacement? mount, out _));
            Assert.True(ShipGeometry.TryAddPart(d, "heavy", mount!.instanceId, "surface+y", ShapeLookup, out PartPlacement? heavy, out _));
            heavy!.stageId = 0;
            d.parts.Add(new PartPlacement
            {
                instanceId = "rad-1", defName = "radiator", parentPartId = "hull", parentInterfaceId = "",
                localPosition = new Vector3(3.5f, 0f, -2f),
                localRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f),
                foldState = CraftFoldState.Folded, stageId = 0, blockId = 2
            });
            return d;
        }

        internal static CraftDesign LauncherDesign()
        {
            var d = new CraftDesign
            {
                designId = "lv-1", name = "测试运载器", kind = CraftKind.LaunchVehicle, revision = 2,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", defName = "", bounds = new Vector3(6f, 4f, 6f),
                    hasMap = false, surfaceMountable = true
                }
            };
            Assert.True(ShipGeometry.TryAddPart(d, "tank", "", "surface+y", ShapeLookup, out PartPlacement? tank, out _));
            Assert.True(ShipGeometry.TryAddPart(d, "thruster", tank!.instanceId, "surface+x", ShapeLookup, out _, out _));
            return d;
        }

        internal static CraftDesign PurePartSatellite()
        {
            var d = new CraftDesign
            {
                designId = "sat-1", name = "纯 Part 卫星", kind = CraftKind.Payload, revision = 1,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", defName = "", bounds = new Vector3(4f, 4f, 4f),
                    hasMap = false, mapWidth = 0, mapHeight = 0, surfaceMountable = true
                }
            };
            Assert.True(ShipGeometry.TryAddPart(d, "tank", "", "surface+y", ShapeLookup, out PartPlacement? tank, out _));
            Assert.True(ShipGeometry.TryAddPart(d, "thruster", "", "surface-y", ShapeLookup, out _, out _));
            Assert.True(ShipGeometry.TryAddPart(d, "control", tank!.instanceId, "surface+x", ShapeLookup, out _, out _));
            return d;
        }

        internal static void AssertClose(float expected, float actual, float tol = 1e-3f)
            => Assert.True(MathF.Abs(expected - actual) <= tol, $"expected {expected}, got {actual}");

        private static void AssertVec(Vector3 expected, DVector3 actual, float tol = 1e-3f)
        {
            Assert.True(MathF.Abs(expected.X - (float)actual.x) <= tol, $"x expected {expected.X}, got {actual.x}");
            Assert.True(MathF.Abs(expected.Y - (float)actual.y) <= tol, $"y expected {expected.Y}, got {actual.y}");
            Assert.True(MathF.Abs(expected.Z - (float)actual.z) <= tol, $"z expected {expected.Z}, got {actual.z}");
        }

        [Fact]
        public void SplitAssembly_PreservesPartsParentsPosesFoldingAndMap()
        {
            CraftDesign ship = ShipDesign();
            CraftDesign launcher = LauncherDesign();
            GroundRocketPlan plan = GroundRocketAdapter.BuildPlan(ship, launcher, Options());

            Assert.True(plan.hasShip);
            Assert.True(plan.hasLauncher);
            Assert.False(plan.HasFatalBlockers, string.Join(" | ", plan.FatalBlockerMessages()));
            Assert.Equal(ship.ActiveParts.Count() + launcher.ActiveParts.Count(), plan.parts.Count);
            Assert.Equal(ship.ActiveParts.Count(), plan.shipPartCount);
            Assert.Equal(launcher.ActiveParts.Count(), plan.launcherPartCount);

            // 带图标记 + 地图尺寸完整保留（CabinType.Spacecraft 由运行时 ToRocketSpec 映射）
            Assert.True(plan.hasMap);
            Assert.Equal(30, plan.mapWidth);
            Assert.Equal(20, plan.mapHeight);
            Assert.Contains(plan.mapReferences, r => r.designId == "ship-1" && r.hasMap && r.mapWidth == 30 && r.mapHeight == 20);
            Assert.Contains(plan.mapReferences, r => r.designId == "lv-1" && !r.hasMap);
            Assert.Contains(plan.assumptions, a => a.Contains("CabinType.Spacecraft") && a.Contains("includeCabin:false"));

            // 父件索引：heavy 的 parentIndex 指向 mount 行；tank/engine 跨设计偏移到 launcher 段
            string mountId = ship.FindByDef("mount")!.instanceId;
            string heavyId = ship.FindByDef("heavy")!.instanceId;
            string tankId = launcher.FindByDef("tank")!.instanceId;
            string engineId = launcher.FindByDef("thruster")!.instanceId;
            int mountIdx = plan.parts.FindIndex(p => p.instanceId == mountId);
            int heavyIdx = plan.parts.FindIndex(p => p.instanceId == heavyId);
            int tankIdx = plan.parts.FindIndex(p => p.instanceId == tankId);
            int engineIdx = plan.parts.FindIndex(p => p.instanceId == engineId);
            Assert.True(mountIdx >= 0 && heavyIdx > mountIdx && tankIdx >= 0 && engineIdx > tankIdx);
            Assert.Equal(-1, plan.parts[mountIdx].parentIndex);
            Assert.Equal(mountIdx, plan.parts[heavyIdx].parentIndex);
            Assert.Equal(mountId, plan.parts[heavyIdx].parentPartId);
            Assert.Equal("surface+y", plan.parts[heavyIdx].parentInterfaceId);
            Assert.Equal(-1, plan.parts[tankIdx].parentIndex);
            Assert.Equal(tankIdx, plan.parts[engineIdx].parentIndex);
            Assert.Equal(tankId, plan.parts[engineIdx].parentPartId);
            Assert.Equal("surface+x", plan.parts[engineIdx].parentInterfaceId);
            Assert.True(plan.parts[heavyIdx].useExplicitPose);
            Assert.True(plan.parts[engineIdx].useExplicitPose);

            // 位姿与 ShipGeometry 解析一致（飞船段不偏移）
            Assert.True(ShipGeometry.TryResolveWorld(ship, ship.FindByDef("heavy")!, ShapeLookup, out PartWorldTransform heavyWorld));
            AssertVec(heavyWorld.position, plan.parts[heavyIdx].localPosition);
            Assert.Equal(heavyWorld.rotation.X, (float)plan.parts[heavyIdx].localRotation.x, 4);
            Assert.Equal(heavyWorld.rotation.Y, (float)plan.parts[heavyIdx].localRotation.y, 4);
            Assert.Equal(heavyWorld.rotation.Z, (float)plan.parts[heavyIdx].localRotation.z, 4);
            Assert.Equal(heavyWorld.rotation.W, (float)plan.parts[heavyIdx].localRotation.w, 4);

            // 折叠状态 + 旋转保留（rad-1 是 Folded，45° yaw）
            GroundPartPlan radiator = plan.FindPartByInstanceId("rad-1")!;
            Assert.Equal(CraftFoldState.Folded, radiator.foldState);
            Assert.True(plan.hasFoldedParts);
            Assert.Contains(plan.assumptions, a => a.Contains("折叠") || a.Contains("fold"));
            Assert.Equal(2, radiator.blockId);
            Assert.Equal(2, radiator.sourceIndex);
            AssertClose(MathF.Sqrt(0.5f), (float)radiator.localRotation.y, 1e-3f);
            AssertClose(MathF.Sqrt(0.5f), (float)radiator.localRotation.w, 1e-3f);

            // 分体总装对接偏移：运载器整体沿 -Z 置于飞船底部下方，偏移量明确可测
            AssertClose(0f, (float)plan.dockingOffset.x);
            AssertClose(0f, (float)plan.dockingOffset.y);
            AssertClose(-8.5f, (float)plan.dockingOffset.z, 1e-2f);
            AssertClose(-5f, plan.shipBottomZ, 1e-3f);
            AssertClose(3f, plan.launcherTopZ, 1e-3f);
            AssertClose(plan.shipBottomZ - 0.5f, plan.launcherTopZ + (float)plan.dockingOffset.z, 1e-3f);
            Assert.True(ShipGeometry.TryResolveWorld(launcher, launcher.FindByDef("thruster")!, ShapeLookup, out PartWorldTransform engineWorld));
            AssertVec(new Vector3(engineWorld.position.X, engineWorld.position.Y, engineWorld.position.Z + (float)plan.dockingOffset.z),
                plan.parts[engineIdx].localPosition);

            // 运载器阶段号整体后移（ship 0 → launcher 1），各自父链保留
            Assert.Equal(0, plan.parts[heavyIdx].stageId);
            Assert.Equal(1, plan.parts[tankIdx].stageId);
            Assert.Equal(1, plan.parts[engineIdx].stageId);
            Assert.Contains(plan.assumptions, a => a.Contains("分体总装") && a.Contains("-Z"));
        }

        [Fact]
        public void SplitAssembly_IsDeterministicAndSupportsCustomGap()
        {
            CraftDesign ship = ShipDesign();
            CraftDesign launcher = LauncherDesign();
            GroundRocketPlan a = GroundRocketAdapter.BuildPlan(ship, launcher, Options(0.5f));
            GroundRocketPlan b = GroundRocketAdapter.BuildPlan(ship, launcher, Options(1.25f));
            Assert.Equal(a.parts.Count, b.parts.Count);
            AssertClose(-8.5f, (float)a.dockingOffset.z, 1e-2f);
            AssertClose(-9.25f, (float)b.dockingOffset.z, 1e-2f);
            Assert.Equal(a.parts.Select(p => p.instanceId), b.parts.Select(p => p.instanceId));
            Assert.Equal(a.parts.Select(p => p.parentIndex), b.parts.Select(p => p.parentIndex));
            // 同一输入两次适配结果逐字段一致
            GroundRocketPlan again = GroundRocketAdapter.BuildPlan(ship, launcher, Options(0.5f));
            for (int i = 0; i < a.parts.Count; i++)
            {
                Assert.Equal(a.parts[i].localPosition, again.parts[i].localPosition);
                Assert.Equal(a.parts[i].localRotation, again.parts[i].localRotation);
                Assert.Equal(a.parts[i].stageId, again.parts[i].stageId);
            }
        }

        [Fact]
        public void PurePartSatellite_HasNoCabinOrFakeMap()
        {
            CraftDesign sat = PurePartSatellite();
            GroundRocketPlan plan = GroundRocketAdapter.BuildForDesign(sat, Options());

            Assert.True(plan.hasShip);
            Assert.False(plan.hasLauncher);
            Assert.False(plan.hasMap);
            Assert.Equal(0, plan.mapWidth);
            Assert.Equal(0, plan.mapHeight);
            Assert.False(plan.HasFatalBlockers, string.Join(" | ", plan.FatalBlockerMessages()));
            Assert.Equal(sat.ActiveParts.Count(), plan.parts.Count);
            // 适配层不生成任何 fake cabin / PF_ShipPart_Cube 行
            Assert.DoesNotContain(plan.parts, p => p.defName == "PF_ShipPart_Cube" || p.defName == "PF_ShipPart_Cabin");
            Assert.Equal(sat.ActiveParts.Select(p => p.instanceId).OrderBy(x => x), plan.parts.Select(p => p.instanceId).OrderBy(x => x));
            Assert.Contains(plan.assumptions, a => a.Contains("CabinType.None") && a.Contains("不生成舱盒"));
            AssertClose(0f, (float)plan.dockingOffset.z);
            AssertClose(20000f, plan.fuelAmount); // 只来自真实 tank 件
            // 每个零件都携带可追踪 installPosition（ship:/launcher:）
            Assert.All(plan.parts, p => Assert.StartsWith("ship:", p.installPosition));
        }

        [Fact]
        public void Adapter_ReportsBlockersForMissingCatalogMissingMapAndNoPropulsion()
        {
            var bad = new CraftDesign
            {
                designId = "bad", name = "坏设计", kind = CraftKind.Ship,
                hull = new CraftHullSpec { instanceId = "hull", bounds = new Vector3(4f, 4f, 4f), hasMap = true, mapWidth = 0, mapHeight = 0 }
            };
            bad.parts.Add(new PartPlacement { instanceId = "ghost", defName = "ghost-part", parentPartId = "missing-parent", parentInterfaceId = "", localPosition = Vector3.Zero });
            GroundRocketPlan plan = GroundRocketAdapter.BuildPlan(bad, null, Options());
            Assert.True(plan.HasFatalBlockers);
            Assert.Contains(plan.blockers, b => b.code == "missing-map-size" && b.fatal);
            Assert.Contains(plan.blockers, b => b.code == "catalog-missing" && b.partId == "ghost" && b.fatal);
            Assert.Contains(plan.blockers, b => b.code == "unresolved-parent" && b.partId == "ghost");
            Assert.Contains(plan.blockers, b => b.code == "no-thruster");
            Assert.Contains(plan.blockers, b => b.code == "no-fuel");
            Assert.Equal(-1, plan.FindPartByInstanceId("ghost")!.parentIndex);
        }

        [Fact]
        public void WholeRocketDirectRoute_IsNotDuplicatedByGroundFlow()
        {
            var stackDesign = new CraftDesign { designId = "r7", name = "整箭", kind = CraftKind.RocketStack, hull = new CraftHullSpec() };
            var host = new GroundFlowTestHost();
            host.AddFacility(10, GroundFacilityRole.Foundry, 2, 2);
            var state = new GroundFlowState();
            GroundCraftOrder? order = GroundFlowEngine.CreateOrder(state, host, stackDesign, GroundCraftRole.RocketStack, 10, out string error);
            Assert.Null(order);
            Assert.Contains("CompRocketAssembler", error);
            Assert.Empty(state.orders);
            // 角色映射仍清晰保留 RocketStack 这个类型（既有整箭路线由 CompRocketAssembler 承担）
            Assert.Equal(GroundCraftRole.RocketStack, GroundCraftWork.RoleForKind(CraftKind.RocketStack));
            Assert.False(GroundCraftWork.IsGroundDesignKind(CraftKind.RocketStack));
            Assert.True(GroundCraftWork.IsGroundDesignKind(CraftKind.Ship));
            Assert.True(GroundCraftWork.IsGroundDesignKind(CraftKind.LaunchVehicle));
            Assert.True(GroundCraftWork.IsGroundDesignKind(CraftKind.Payload));
        }

        [Fact]
        public void WorkFormula_MatchesExistingMassAndTankCoefficientsAndClamps()
        {
            CraftDesign sat = PurePartSatellite(); // tank 2000kg/20000 + thruster 500kg + control 100kg
            float work = GroundCraftWork.WorkRequired(sat, Lookup);
            // tank: 40+20+20=80；thruster: 40+5=45；control: 40+1=41；合计 166
            AssertClose(166f, work, 1e-3f);
            var empty = new CraftDesign { designId = "empty", kind = CraftKind.Ship, hull = new CraftHullSpec() };
            Assert.Equal(GroundCraftWork.MinWork, GroundCraftWork.WorkRequired(empty, Lookup));
            Assert.Equal(0f, GroundCraftWork.WorkRequired(null, Lookup));
        }
    }

    /// <summary>纯测试宿主：显式设施表 + 可走格集合 + 事件记录。</summary>
    public sealed class GroundFlowTestHost : IGroundFlowHost
    {
        public readonly Dictionary<int, GroundFacilityInfo> Facilities = new();
        public readonly List<GroundFlowEvent> Events = new();
        public readonly HashSet<(int x, int z)> Blocked = new();
        public int MapWidth = 64;
        public int MapHeight = 64;

        public GroundFacilityInfo AddFacility(int id, GroundFacilityRole role, int cellX, int cellZ, int mapId = 1,
            float workPerSecond = 60f, int ticksPerCell = 2, bool autoAssemble = true)
        {
            var f = new GroundFacilityInfo
            {
                facilityId = id, role = role, mapId = mapId, cellX = cellX, cellZ = cellZ,
                mapWidth = MapWidth, mapHeight = MapHeight, exists = true, operational = true,
                workPerSecond = workPerSecond, ticksPerCell = ticksPerCell, autoAssemble = autoAssemble
            };
            Facilities[id] = f;
            return f;
        }

        public GroundFacilityInfo? FindFacility(int facilityId)
            => Facilities.TryGetValue(facilityId, out GroundFacilityInfo? f) ? f : null;

        public GroundFacilityInfo? FindNearestFacility(int mapId, GroundFacilityRole role, int fromX, int fromZ)
        {
            GroundFacilityInfo? best = null;
            int bestDist = int.MaxValue;
            foreach (GroundFacilityInfo f in Facilities.Values)
            {
                if (!f.exists || !f.operational || f.role != role || f.mapId != mapId) continue;
                int d = Math.Abs(f.cellX - fromX) + Math.Abs(f.cellZ - fromZ);
                if (best == null || d < bestDist || (d == bestDist && f.facilityId < best.facilityId))
                {
                    best = f;
                    bestDist = d;
                }
            }
            return best;
        }

        public bool IsCellWalkable(int mapId, int x, int z)
        {
            if (x < 0 || z < 0 || x >= MapWidth || z >= MapHeight) return false;
            return !Blocked.Contains((x, z));
        }

        public void OnEvent(GroundFlowEvent evt) => Events.Add(evt);

        public IEnumerable<GroundFlowEvent> StageEvents(int orderId)
            => Events.Where(e => e.orderId == orderId && e.kind == GroundFlowEventKind.OrderStageChanged);
    }

    public sealed class GroundTransportPlanTests
    {
        [Fact]
        public void LPath_WithoutWalkable_IsDeterministicAndStepsPerCell()
        {
            GroundTransportPlan plan = GroundTransportPlan.Build(0, 0, 2, 2, 0, 0, null, ticksPerCell: 2);
            Assert.True(plan.pathFound);
            Assert.Equal(new[] { (0, 0), (1, 0), (2, 0), (2, 1), (2, 2) }, plan.cells.Select(c => (c.x, c.z)).ToArray());
            Assert.Equal((0, 0), (plan.Current.x, plan.Current.z));
            Assert.False(plan.Step(1));
            Assert.Equal((0, 0), (plan.Current.x, plan.Current.z));
            Assert.True(plan.Step(1));
            Assert.Equal((1, 0), (plan.Current.x, plan.Current.z));
            float last = plan.Progress01;
            while (!plan.Arrived)
            {
                plan.Step(1);
                Assert.True(plan.Progress01 >= last);
                last = plan.Progress01;
            }
            Assert.True(plan.Arrived);
            Assert.Equal((2, 2), (plan.Current.x, plan.Current.z));
            Assert.Equal(1f, plan.Progress01);
            Assert.False(plan.Step(10)); // 到达后幂等
        }

        [Fact]
        public void Bfs_AvoidsObstacleWall_AndTakesShortestWayAround()
        {
            bool Walkable(int x, int z) => !(x == 5 && z < 9);
            GroundTransportPlan plan = GroundTransportPlan.Build(2, 2, 10, 2, 20, 12, Walkable, ticksPerCell: 2);
            Assert.True(plan.pathFound);
            Assert.Equal((2, 2), (plan.cells[0].x, plan.cells[0].z));
            Assert.Equal((10, 2), (plan.Goal.x, plan.Goal.z));
            Assert.DoesNotContain(plan.cells, c => c.x == 5 && c.z < 9);
            // 连续格曼哈顿距离必须为 1（不穿墙、不跳跃）
            for (int i = 1; i < plan.cells.Count; i++)
                Assert.Equal(1, Math.Abs(plan.cells[i].x - plan.cells[i - 1].x) + Math.Abs(plan.cells[i].z - plan.cells[i - 1].z));
            // 绕墙必然经过 z=9
            Assert.Contains(plan.cells, c => c.z == 9);
            Assert.True(plan.cells.Count > 8);
        }

        [Fact]
        public void Bfs_Unreachable_ReportsPathFailureWithEndpoints()
        {
            bool Walkable(int x, int z) => x != 5;
            GroundTransportPlan plan = GroundTransportPlan.Build(2, 2, 10, 2, 20, 12, Walkable, ticksPerCell: 2);
            Assert.False(plan.pathFound);
            Assert.False(plan.Arrived);
            Assert.Contains("无可行转运路径", plan.failureReason);
            Assert.Contains("(2,2)", plan.failureReason);
            Assert.Contains("(10,2)", plan.failureReason);
            Assert.Empty(plan.cells);
            Assert.False(plan.Step(100));
        }

        [Fact]
        public void SameCell_IsImmediatelyArrived_AndPersistsIndexAccumulator()
        {
            GroundTransportPlan plan = GroundTransportPlan.Build(3, 3, 3, 3, 10, 10, (x, z) => true, 5);
            Assert.Single(plan.cells);
            Assert.True(plan.Arrived);
            Assert.Equal(1f, plan.Progress01);
            GroundTransportPlan moved = GroundTransportPlan.Build(0, 0, 4, 0, 10, 10, (x, z) => true, 3);
            moved.Step(3);
            moved.Step(1);
            Assert.Equal(1, moved.index);
            Assert.Equal(1, moved.tickAccumulator);
            GroundTransportPlan copy = moved.Clone();
            Assert.Equal(moved.index, copy.index);
            Assert.Equal(moved.tickAccumulator, copy.tickAccumulator);
            Assert.Equal(moved.cells.Select(c => (c.x, c.z)), copy.cells.Select(c => (c.x, c.z)));
        }
    }

    public sealed class GroundFlowEngineTests
    {
        private static (GroundFlowState state, GroundFlowTestHost host) NewWorld(bool autoAssemble = true)
        {
            var state = new GroundFlowState();
            var host = new GroundFlowTestHost();
            host.AddFacility(10, GroundFacilityRole.Foundry, 2, 2, workPerSecond: 60f, ticksPerCell: 2);
            host.AddFacility(20, GroundFacilityRole.FinalAssembly, 10, 2, ticksPerCell: 2, autoAssemble: autoAssemble);
            host.AddFacility(30, GroundFacilityRole.LaunchPad, 20, 2, ticksPerCell: 2);
            return (state, host);
        }

        private static GroundCraftOrder ShipOrder(GroundFlowState state, GroundFlowTestHost host, float work = 2f)
        {
            CraftDesign ship = GroundFlowAdapterTests.ShipDesign();
            GroundCraftOrder? order = GroundFlowEngine.CreateOrder(state, host, ship, GroundCraftRole.Ship, 10, out string error, standalone: false, workRequired: work);
            Assert.NotNull(order);
            Assert.Equal("", error);
            return order!;
        }

        private static GroundCraftOrder LauncherOrder(GroundFlowState state, GroundFlowTestHost host, float work = 2f)
        {
            CraftDesign lv = GroundFlowAdapterTests.LauncherDesign();
            GroundCraftOrder? order = GroundFlowEngine.CreateOrder(state, host, lv, GroundCraftRole.LaunchVehicle, 10, out string error, standalone: false, workRequired: work);
            Assert.NotNull(order);
            Assert.Equal("", error);
            return order!;
        }

        [Fact]
        public void SplitFlow_RunsFullT13Chain_WithVisibleTransportsAndAutoAssembly()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            GroundCraftOrder shipOrder = ShipOrder(state, host);
            GroundCraftOrder lvOrder = LauncherOrder(state, host);
            Assert.Equal(GroundOrderStage.Design, shipOrder.stage);

            // Tick 1：设计 → 制造中
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.Manufacturing, shipOrder.stage);
            Assert.Equal(GroundOrderStage.Manufacturing, lvOrder.stage);
            Assert.Empty(state.kits); // 还没造完，不提前生成 kit

            // workRequired=2，workPerSecond=60 ⇒ 每 tick 1；再 2 tick 完工 → 待转运
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.Manufacturing, shipOrder.stage);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.AwaitingTransport, shipOrder.stage);
            Assert.Equal(GroundOrderStage.AwaitingTransport, lvOrder.stage);
            Assert.Equal(2, state.kits.Count);
            Assert.NotNull(state.FindKit(shipOrder.kitId));
            Assert.NotNull(state.FindKit(lvOrder.kitId));

            // 下一 tick：生成两条可见运输 → 转运到总装
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, shipOrder.stage);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, lvOrder.stage);
            Assert.Equal(2, state.transports.Count);
            GroundTransportState tr0 = state.transports.First(t => t.orderId == shipOrder.orderId);
            Assert.Equal(GroundTransportDestination.FinalAssembly, tr0.destination);
            Assert.Equal(2, tr0.plan.ticksPerCell);
            Assert.Equal(20, tr0.toFacilityId);
            Assert.Equal(10, tr0.plan.Goal.x);
            Assert.Equal(2, tr0.plan.Goal.z);

            // 转运途中每 tick 可见位置逐步推进
            GroundFlowEngine.Tick(state, host, 4); // 4 tick = 前进 2 格
            Assert.Equal(4, tr0.plan.Current.x);
            Assert.Equal(2, tr0.plan.Current.z);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, shipOrder.stage);

            // 剩余 12 tick 到达（8 步 × 2 tick = 16，已走 4）→ AtAssembly → 自动总装
            GroundFlowEngine.Tick(state, host, 12);
            Assert.Equal(GroundOrderStage.AssemblyComplete, shipOrder.stage);
            Assert.Equal(GroundOrderStage.AssemblyComplete, lvOrder.stage);
            Assert.True(shipOrder.IsMergedSource);
            Assert.True(lvOrder.IsMergedSource);
            GroundCraftOrder stack = state.orders.Single(o => o.IsStack);
            Assert.Equal(2, stack.sourceOrderIds.Count);
            Assert.Contains(shipOrder.orderId, stack.sourceOrderIds);
            Assert.Contains(lvOrder.orderId, stack.sourceOrderIds);
            Assert.Equal(GroundOrderStage.AssemblyComplete, stack.stage);
            Assert.Equal(GroundCraftRole.RocketStack, stack.role);
            Assert.NotNull(stack.design);
            Assert.NotNull(stack.launcherDesign);
            Assert.Equal("ship-1", stack.design!.designId);
            Assert.Equal("lv-1", stack.launcherDesign!.designId);
            Assert.True(stack.design.hull.hasMap);
            Assert.Equal(30, stack.design.hull.mapWidth);
            GroundCraftKit stackKit = state.FindKit(stack.kitId)!;
            Assert.True(stackKit.hasMap);
            Assert.Equal(GroundKitState.AssembledStack, stackKit.state);
            Assert.Equal(5, stackKit.partCount); // ship mount/heavy/radiator=3 + launcher tank/thruster=2
            Assert.Equal(GroundKitState.ConsumedInStack, state.FindKit(shipOrder.kitId)!.state);
            Assert.Equal(GroundKitState.ConsumedInStack, state.FindKit(lvOrder.kitId)!.state);
            Assert.Contains(host.Events, e => e.kind == GroundFlowEventKind.AssemblyCompleted && e.orderId == stack.orderId);
            Assert.Contains(host.Events, e => e.kind == GroundFlowEventKind.OrderStageChanged && e.orderId == shipOrder.orderId && e.message.Contains("总装"));

            // 下一 tick：总装完成 → 生成整箭运输单元，转运到发射台
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToLaunchPad, stack.stage);
            Assert.Single(state.transports);
            GroundTransportState stackTr = state.transports[0];
            Assert.Equal(GroundCraftRole.RocketStack, stackTr.role);
            Assert.Equal(GroundTransportDestination.LaunchPad, stackTr.destination);
            Assert.Equal(30, stackTr.toFacilityId);
            GroundFlowEngine.Tick(state, host, 4);
            Assert.Equal(12, stackTr.plan.Current.x); // (10,2) → (20,2)，2 步

            // 剩余 16 tick 到达发射台；整箭停靠可见（parked），等待玩家触发
            GroundFlowEngine.Tick(state, host, 16);
            Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage);
            GroundCraftKit atPad = state.FindKit(stack.kitId)!;
            Assert.Equal(GroundKitState.AtLaunchPad, atPad.state);
            Assert.Single(state.transports);
            Assert.True(state.transports[0].parked);
            Assert.Equal(20, state.transports[0].plan.Current.x);
            // 阶段链路（源订单 + 整箭订单）都应被记录，不能跳过待转运/总装完成
            List<string> shipMsgs = host.StageEvents(shipOrder.orderId).Select(e => e.message).ToList();
            Assert.Contains(shipMsgs, m => m.Contains("开始制造"));
            Assert.Contains(shipMsgs, m => m.Contains("制造完成"));
            Assert.Contains(shipMsgs, m => m.Contains("转运中"));
            Assert.Contains(shipMsgs, m => m.Contains("入站总装"));
            List<string> stackMsgs = host.StageEvents(stack.orderId).Select(e => e.message).ToList();
            Assert.Contains(stackMsgs, m => m.Contains("转运中 → 发射台"));
            Assert.Contains(stackMsgs, m => m.Contains("到达发射台"));
            Assert.Contains(host.Events, e => e.kind == GroundFlowEventKind.TransportCreated && e.orderId == stack.orderId);
        }

        [Fact]
        public void Pause_HaltsManufacturingAndTransport_AndIsIdempotent()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            GroundCraftOrder order = ShipOrder(state, host, work: 2f);
            GroundFlowEngine.Tick(state, host, 2); // 进入 Manufacturing 且 workDone=1
            Assert.Equal(GroundOrderStage.Manufacturing, order.stage);
            GroundFlowAdapterTests.AssertClose(1f, order.workDone);

            Assert.True(GroundFlowEngine.PauseOrder(state, order.orderId, out string why));
            Assert.Equal("", why);
            Assert.False(GroundFlowEngine.PauseOrder(state, order.orderId, out why)); // 幂等：第二次不改变状态
            Assert.True(order.paused);
            GroundFlowEngine.Tick(state, host, 10);
            Assert.Equal(GroundOrderStage.Manufacturing, order.stage);
            GroundFlowAdapterTests.AssertClose(1f, order.workDone); // 暂停期间不推进
            Assert.False(GroundFlowEngine.ResumeOrder(state, 999, out _));
            Assert.True(GroundFlowEngine.ResumeOrder(state, order.orderId, out _));
            Assert.False(GroundFlowEngine.ResumeOrder(state, order.orderId, out _)); // 幂等
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowAdapterTests.AssertClose(2f, order.workDone);

            // 转运途中暂停：运输单元格子停住；继续后恢复移动
            GroundFlowEngine.Tick(state, host, 1); // AwaitingTransport
            GroundFlowEngine.Tick(state, host, 1); // TransportingToAssembly
            GroundTransportState tr = state.transports.Single();
            GroundFlowEngine.Tick(state, host, 2);
            int beforeX = tr.plan.Current.x;
            Assert.True(GroundFlowEngine.PauseOrder(state, order.orderId, out _));
            GroundFlowEngine.Tick(state, host, 10);
            Assert.Equal(beforeX, tr.plan.Current.x);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, order.stage);
            Assert.True(GroundFlowEngine.ResumeOrder(state, order.orderId, out _));
            GroundFlowEngine.Tick(state, host, 2);
            Assert.True(tr.plan.Current.x > beforeX);
        }

        [Fact]
        public void Cancel_IsIdempotent_PreservesKit_AndRetryResumesWithoutDuplicates()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            GroundCraftOrder order = ShipOrder(state, host, work: 1f);
            GroundFlowEngine.Tick(state, host, 1); // Manufacturing
            GroundFlowEngine.Tick(state, host, 1); // AwaitingTransport
            GroundFlowEngine.Tick(state, host, 1); // TransportingToAssembly
            Assert.Single(state.transports);
            int kitCount = state.kits.Count;
            int kitId = order.kitId;

            Assert.True(GroundFlowEngine.CancelOrder(state, host, order.orderId, out _));
            Assert.Equal(GroundOrderStage.Cancelled, order.stage);
            Assert.Empty(state.transports);
            Assert.Equal(GroundKitState.Ready, state.FindKit(kitId)!.state);
            Assert.False(GroundFlowEngine.CancelOrder(state, host, order.orderId, out string why)); // 幂等
            Assert.Contains("已取消", why);
            GroundFlowEngine.Tick(state, host, 10);
            Assert.Equal(GroundOrderStage.Cancelled, order.stage);
            Assert.Empty(state.transports);
            Assert.Equal(kitCount, state.kits.Count);

            // 重试：回到待转运，不重复造 kit，只生成一条运输单元；重复重试幂等
            Assert.True(GroundFlowEngine.RetryOrder(state, host, order.orderId, out _));
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            Assert.False(GroundFlowEngine.RetryOrder(state, host, order.orderId, out string retryWhy));
            Assert.Contains("只有失败或已取消", retryWhy);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, order.stage);
            Assert.Single(state.transports);
            Assert.Equal(kitCount, state.kits.Count);
            Assert.Equal(kitId, order.kitId);
            Assert.Equal(GroundKitState.InTransitToAssembly, state.FindKit(kitId)!.state);
        }

        [Fact]
        public void LostAssemblyFacility_FailsWithLocatedTarget_AndRetryReroutesAfterRestore()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            GroundCraftOrder order = ShipOrder(state, host, work: 1f);
            GroundFlowEngine.Tick(state, host, 1); // Manufacturing
            GroundFlowEngine.Tick(state, host, 1); // AwaitingTransport
            GroundFlowEngine.Tick(state, host, 1); // TransportingToAssembly
            Assert.Equal(GroundOrderStage.TransportingToAssembly, order.stage);
            GroundCraftKit kit = state.FindKit(order.kitId)!;
            host.Facilities[20].exists = false; // 目标总装设施被拆
            GroundFlowEngine.Tick(state, host, 1);

            Assert.Equal(GroundOrderStage.Failed, order.stage);
            Assert.Equal("facility:20", order.failureTarget);
            Assert.Contains("转运目标丢失", order.failureReason);
            Assert.Contains("总装工位", order.failureReason);
            Assert.Empty(state.transports);
            Assert.Equal(GroundKitState.Ready, kit.state);
            Assert.Equal((2, 2), (kit.lastCellX, kit.lastCellZ)); // kit 仍在制造设施原位
            Assert.True(GroundFlowEngine.CancelOrder(state, host, order.orderId, out _)); // Failed 可取消（幂等路径）
            Assert.Equal(GroundOrderStage.Cancelled, order.stage);
            Assert.True(GroundFlowEngine.RetryOrder(state, host, order.orderId, out _));
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            // 失败状态下直接重试也支持（新开一份订单验证）
            host.Facilities[20].exists = true;
            GroundCraftOrder order2 = ShipOrder(state, host, work: 1f);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            host.Facilities[20].exists = false;
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.Failed, order2.stage);
            Assert.Equal("facility:20", order2.failureTarget);
            host.Facilities[20].exists = true; // 重建总装设施
            Assert.True(GroundFlowEngine.RetryOrder(state, host, order2.orderId, out _));
            Assert.Equal(GroundOrderStage.AwaitingTransport, order2.stage);
            Assert.Equal("", order2.failureReason);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, order2.stage);
            Assert.Single(state.transports);
            Assert.Equal(2, state.kits.Count(k => k.kind == CraftKind.Ship));
        }

        [Fact]
        public void UnreachableTransportPath_FailsWithPathTarget_AndRecoversOnRetry()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            // 封死总装锚点四邻格 → BFS 无路
            host.Blocked.Add((9, 2));
            host.Blocked.Add((11, 2));
            host.Blocked.Add((10, 1));
            host.Blocked.Add((10, 3));
            GroundCraftOrder order = ShipOrder(state, host, work: 1f);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1); // AwaitingTransport → 尝试建路径
            Assert.Equal(GroundOrderStage.Failed, order.stage);
            Assert.Equal("path:(2,2)->(10,2)", order.failureTarget);
            Assert.Contains("无可行转运路径", order.failureReason);
            Assert.Empty(state.transports);
            Assert.Equal(GroundKitState.Ready, state.FindKit(order.kitId)!.state);

            host.Blocked.Clear();
            Assert.True(GroundFlowEngine.RetryOrder(state, host, order.orderId, out _));
            Assert.Equal(GroundOrderStage.AwaitingTransport, order.stage);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToAssembly, order.stage);
            Assert.Single(state.transports);
        }

        [Fact]
        public void ManualAssembly_WaitsForButtonWhenAutoDisabled_ThenAssemblesPair()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld(autoAssemble: false);
            GroundCraftOrder ship = ShipOrder(state, host, work: 1f);
            GroundCraftOrder lv = LauncherOrder(state, host, work: 1f);
            GroundFlowEngine.Tick(state, host, 3); // Manufacturing x2? → AwaitingTransport
            GroundFlowEngine.Tick(state, host, 1); // TransportingToAssembly
            GroundFlowEngine.Tick(state, host, 16); // 到达总装
            Assert.Equal(GroundOrderStage.AtAssembly, ship.stage);
            Assert.Equal(GroundOrderStage.AtAssembly, lv.stage);
            Assert.DoesNotContain(state.orders, o => o.IsStack); // autoAssemble=false：不自动总装
            Assert.Contains("等待手动总装", ship.waitingReason);

            Assert.True(GroundFlowEngine.RequestAssembly(state, host, ship.orderId, out string why));
            Assert.Equal("", why);
            GroundCraftOrder stack = state.orders.Single(o => o.IsStack);
            Assert.Equal(GroundOrderStage.AssemblyComplete, stack.stage);
            Assert.Equal(GroundOrderStage.AssemblyComplete, ship.stage);
            Assert.Equal(GroundOrderStage.AssemblyComplete, lv.stage);
            Assert.Equal(2, stack.sourceOrderIds.Count);
            Assert.Contains("运载器", lv.designName);
            // 重复请求幂等：已是合并源/整箭
            Assert.False(GroundFlowEngine.RequestAssembly(state, host, ship.orderId, out _));
            Assert.False(GroundFlowEngine.RequestAssembly(state, host, stack.orderId, out _));
            Assert.Single(state.orders.Where(o => o.IsStack));
        }

        [Fact]
        public void SinglePartPayload_StandaloneAssemblesAndReachesLaunchPad()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            CraftDesign sat = GroundFlowAdapterTests.PurePartSatellite();
            GroundCraftOrder? order = GroundFlowEngine.CreateOrder(state, host, sat, GroundCraftRole.Payload, 10, out string error,
                standalone: true, workRequired: 1f);
            Assert.NotNull(order);
            Assert.Equal("", error);
            GroundFlowEngine.Tick(state, host, 1); // Manufacturing
            GroundFlowEngine.Tick(state, host, 1); // AwaitingTransport
            GroundFlowEngine.Tick(state, host, 1); // TransportingToAssembly
            GroundFlowEngine.Tick(state, host, 16); // 到达 → 单件总装
            GroundCraftOrder stack = state.orders.Single(o => o.IsStack);
            Assert.Equal(GroundOrderStage.AssemblyComplete, stack.stage);
            Assert.Equal(1, stack.sourceOrderIds.Count);
            Assert.Equal(CraftKind.Payload, stack.designKind);
            Assert.NotNull(stack.design);
            Assert.False(stack.design!.hull.hasMap);
            Assert.Null(stack.launcherDesign);
            GroundCraftKit kit = state.FindKit(stack.kitId)!;
            Assert.False(kit.hasMap);
            Assert.Equal(0, kit.mapWidth);
            Assert.Equal(0, kit.mapHeight);
            GroundFlowEngine.Tick(state, host, 1); // 发往发射台
            GroundFlowEngine.Tick(state, host, 20); // (10,2)→(20,2) 10 步 ×2
            Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage);
        }

        [Fact]
        public void CancelAtLaunchPad_KeepsParkedStack_RetryReturnsToAtLaunchPad()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            CraftDesign sat = GroundFlowAdapterTests.PurePartSatellite();
            GroundCraftOrder order = GroundFlowEngine.CreateOrder(state, host, sat, GroundCraftRole.Payload, 10, out _,
                standalone: true, workRequired: 1f)!;
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 16);
            GroundCraftOrder stack = state.orders.Single(o => o.IsStack);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 20);
            Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage);
            Assert.Single(state.transports);
            Assert.True(state.transports[0].parked);

            Assert.True(GroundFlowEngine.CancelOrder(state, host, stack.orderId, out _));
            Assert.Equal(GroundOrderStage.Cancelled, stack.stage);
            Assert.Single(state.transports); // 停靠的整箭仍可见
            Assert.True(state.transports[0].parked);
            Assert.Equal(GroundKitState.AtLaunchPad, state.FindKit(stack.kitId)!.state);
            Assert.False(GroundFlowEngine.CancelOrder(state, host, stack.orderId, out _));

            Assert.True(GroundFlowEngine.RetryOrder(state, host, stack.orderId, out _));
            Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage);
            Assert.Single(state.transports);
            Assert.Equal("", stack.failureReason);
            Assert.False(GroundFlowEngine.RetryOrder(state, host, stack.orderId, out _));
        }

        [Fact]
        public void StackAtAssemblyComplete_LostAssemblyFacility_FailsThenRetryStillReachesLaunchPad()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            CraftDesign sat = GroundFlowAdapterTests.PurePartSatellite();
            GroundCraftOrder order = GroundFlowEngine.CreateOrder(state, host, sat, GroundCraftRole.Payload, 10, out _,
                standalone: true, workRequired: 1f)!;
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 16);
            GroundCraftOrder stack = state.orders.Single(o => o.IsStack);
            Assert.Equal(GroundOrderStage.AssemblyComplete, stack.stage);
            Assert.Equal((10, 2), (state.FindKit(stack.kitId)!.lastCellX, state.FindKit(stack.kitId)!.lastCellZ));

            host.Facilities[20].exists = false; // 总装工位在整箭待发运时被拆
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.Failed, stack.stage);
            Assert.Equal("facility:20", stack.failureTarget);
            Assert.Contains("总装设施", stack.failureReason);
            Assert.Contains("整箭 kit", stack.failureReason);
            Assert.Empty(state.transports);

            // 重试：总装原点设施没了，但整箭位置与发射台都在 ⇒ 仍能从原位发往发射台。
            Assert.True(GroundFlowEngine.RetryOrder(state, host, stack.orderId, out _));
            Assert.Equal(GroundOrderStage.AssemblyComplete, stack.stage);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.Equal(GroundOrderStage.TransportingToLaunchPad, stack.stage);
            GroundTransportState tr = Assert.Single(state.transports);
            Assert.Equal(GroundTransportDestination.LaunchPad, tr.destination);
            Assert.Equal(30, tr.toFacilityId);
            Assert.Equal(-1, tr.fromFacilityId);
            GroundFlowEngine.Tick(state, host, 20);
            Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage);
            Assert.Equal(20, tr.plan.Current.x);
        }
        [Fact]
        public void OrderSnapshots_AreIndependentFromDesignStoreEdits_AndCloneRoundTripsState()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            CraftDesign design = GroundFlowAdapterTests.ShipDesign();
            GroundCraftOrder order = GroundFlowEngine.CreateOrder(state, host, design, GroundCraftRole.Ship, 10, out _,
                standalone: false, workRequired: 2f)!;
            // 下单后改设计库里的对象：订单快照不受影响
            design.name = "被改名的设计";
            design.hull.mapWidth = 99;
            design.parts.Clear();
            Assert.Equal("测试飞船", order.designName);
            Assert.Equal("测试飞船", order.design!.name);
            Assert.Equal(30, order.design.hull.mapWidth);
            Assert.True(order.design.hull.hasMap);
            Assert.NotEmpty(order.design.parts);
            Assert.Equal("ship-1", order.designId);
            Assert.Equal(3, order.designRevision);

            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1); // 运输中
            GroundFlowEngine.Tick(state, host, 3);

            GroundFlowState copy = state.Clone();
            Assert.Equal(state.orders.Count, copy.orders.Count);
            Assert.Equal(state.kits.Count, copy.kits.Count);
            Assert.Equal(state.transports.Count, copy.transports.Count);
            Assert.Equal(state.currentTick, copy.currentTick);
            Assert.Equal(state.nextOrderId, copy.nextOrderId);
            Assert.Equal(state.nextKitId, copy.nextKitId);
            Assert.Equal(state.nextTransportId, copy.nextTransportId);
            GroundCraftOrder copyOrder = copy.orders[0];
            Assert.Equal(order.orderId, copyOrder.orderId);
            Assert.Equal(order.stage, copyOrder.stage);
            Assert.Equal(order.kitId, copyOrder.kitId);
            Assert.Equal("测试飞船", copyOrder.design!.name);
            Assert.Equal(30, copyOrder.design.hull.mapWidth);
            Assert.Equal(order.design.parts.Count, copyOrder.design.parts.Count);
            GroundTransportState copyTr = copy.transports[0];
            Assert.Equal(state.transports[0].plan.index, copyTr.plan.index);
            Assert.Equal(state.transports[0].plan.cells.Select(c => (c.x, c.z)), copyTr.plan.cells.Select(c => (c.x, c.z)));

            // 修改原状态，不影响 copy（深拷贝）
            int copyIndexBefore = copy.transports[0].plan.index;
            order.design!.name = "原位修改";
            order.workDone = 999f;
            state.transports[0].plan.index = 0;
            Assert.Equal("测试飞船", copy.orders[0].design!.name);
            Assert.Equal(copyIndexBefore, copy.transports[0].plan.index);
            copyOrder.design!.name = "副本修改";
            Assert.Equal("副本修改", copy.orders[0].design!.name);
            // 身份唯一：订单/kit/transport id 不冲突
            Assert.Single(copy.orders.Select(o => o.orderId).Distinct());
            Assert.Single(copy.kits.Select(k => k.kitId).Distinct());
            Assert.Single(copy.transports.Select(t => t.transportId).Distinct());
        }

        [Fact]
        public void DuplicateTriggerAndPauseOnTerminal_AreRejectedIdempotently()
        {
            (GroundFlowState state, GroundFlowTestHost host) = NewWorld();
            GroundCraftOrder order = ShipOrder(state, host, work: 1f);
            GroundFlowEngine.Tick(state, host, 1);
            Assert.True(GroundFlowEngine.PauseOrder(state, order.orderId, out _));
            Assert.False(GroundFlowEngine.PauseOrder(state, order.orderId, out _));
            Assert.True(GroundFlowEngine.CancelOrder(state, host, order.orderId, out _));
            Assert.False(GroundFlowEngine.PauseOrder(state, order.orderId, out string why));
            Assert.Contains("不能暂停", why);
            Assert.False(GroundFlowEngine.ResumeOrder(state, order.orderId, out _));
            Assert.False(GroundFlowEngine.CancelOrder(state, host, order.orderId, out _));
        }
    }

    public sealed class GroundLaunchTriStateTests
    {
        private static (GroundFlowState state, GroundFlowTestHost host, GroundCraftOrder stack) AtLaunchPad()
        {
            var state = new GroundFlowState();
            var host = new GroundFlowTestHost();
            host.AddFacility(10, GroundFacilityRole.Foundry, 2, 2, workPerSecond: 60f, ticksPerCell: 2);
            host.AddFacility(20, GroundFacilityRole.FinalAssembly, 10, 2, ticksPerCell: 2);
            host.AddFacility(30, GroundFacilityRole.LaunchPad, 20, 2, ticksPerCell: 2);
            CraftDesign sat = GroundFlowAdapterTests.PurePartSatellite();
            GroundCraftOrder order = GroundFlowEngine.CreateOrder(state, host, sat, GroundCraftRole.Payload, 10, out _,
                standalone: true, workRequired: 1f)!;
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 16);
            GroundCraftOrder stack = state.orders.Single(o => o.IsStack);
            GroundFlowEngine.Tick(state, host, 1);
            GroundFlowEngine.Tick(state, host, 20);
            Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage);
            return (state, host, stack);
        }

        private static GroundOrbitEvidence Evidence(bool groupExists, int entityCount, bool circular, bool pendingCircularize = false,
            bool landed = false, double pos = 6_600_000.0)
            => new()
            {
                groupExists = groupExists, trackedEntityExists = groupExists && entityCount > 0, trackedEntityInGroup = groupExists && entityCount > 0,
                groupEntityCount = entityCount, isCircularOrbit = circular, hasPendingCircularize = pendingCircularize,
                landed = landed, orbitPositionMagnitude = pos
            };

        [Fact]
        public void OrbitClassification_RequiresActualGroupEntityAndCircularOrbit_NotJustIgnition()
        {
            Assert.Equal(GroundOrbitState.Failed, GroundLaunchResultEvaluator.ClassifyOrbit(Evidence(false, 0, false)));
            Assert.Equal(GroundOrbitState.Failed, GroundLaunchResultEvaluator.ClassifyOrbit(Evidence(true, 0, false)));
            Assert.Equal(GroundOrbitState.Failed, GroundLaunchResultEvaluator.ClassifyOrbit(Evidence(true, 1, true, landed: true)));
            // 仅 BeginCircularize（HasPendingCircularize=true）不算入轨
            Assert.Equal(GroundOrbitState.Pending, GroundLaunchResultEvaluator.ClassifyOrbit(Evidence(true, 1, false, pendingCircularize: true)));
            Assert.Equal(GroundOrbitState.Pending, GroundLaunchResultEvaluator.ClassifyOrbit(Evidence(true, 1, false)));
            Assert.Equal(GroundOrbitState.Pending, GroundLaunchResultEvaluator.ClassifyOrbit(Evidence(true, 1, true, pos: 0.0)));
            Assert.Equal(GroundOrbitState.Achieved, GroundLaunchResultEvaluator.ClassifyOrbit(Evidence(true, 1, true)));
            Assert.Equal(GroundOrbitState.Unknown, GroundLaunchResultEvaluator.ClassifyOrbit(null));
        }

        [Fact]
        public void TriggeredOnly_IsNotOrbitAchieved_AndPayloadDefaultsUnknown()
        {
            (GroundFlowState state, GroundFlowTestHost host, GroundCraftOrder stack) = AtLaunchPad();
            Assert.Null(state.FindResult(stack.launchResultId));
            GroundLaunchResult? result = GroundFlowEngine.RecordLaunchTriggered(state, host, stack.orderId, entityId: 7001, groupId: 8001);
            Assert.NotNull(result);
            // 触发成功：订单只能是 LaunchTriggered，不能因触发/点火直接变 OrbitAchieved
            Assert.Equal(GroundOrderStage.LaunchTriggered, stack.stage);
            Assert.NotEqual(GroundOrderStage.OrbitAchieved, stack.stage);
            Assert.Equal(GroundLaunchTriggerState.Triggered, result!.trigger);
            Assert.Equal(GroundOrbitState.Pending, result.orbit);
            Assert.Equal(GroundPayloadOperatingState.Unknown, result.payloadOperating);
            Assert.Equal(7001, result.entityId);
            Assert.Equal(8001, result.groupId);
            Assert.Equal(GroundKitState.Launched, state.FindKit(stack.kitId)!.state);
            // 触发后不再保留停靠运输物；地图未随发射链进入轨道（既有 LaunchService 限制）
            Assert.Empty(state.transports);
            Assert.False(result.mapCarriedToOrbit);
            Assert.False(result.cabinBoxSpawned);
            Assert.Contains("includeCabin:false", result.mapNote);

            // 重复触发幂等：返回同一结果，不新建结果/不改阶段
            int resultCount = state.launchResults.Count;
            GroundLaunchResult? again = GroundFlowEngine.RecordLaunchTriggered(state, host, stack.orderId, 7002, 8002);
            Assert.Same(result, again);
            Assert.Equal(resultCount, state.launchResults.Count);
            Assert.Equal(result.resultId, stack.launchResultId);
            Assert.Equal(7001, result.entityId);

            // 仅 Pending 证据：仍不能报已入轨
            bool changed = GroundFlowEngine.RecordOrbitEvidence(state, host, stack.orderId, Evidence(true, 1, false, pendingCircularize: true));
            Assert.False(changed);
            Assert.Equal(GroundOrderStage.LaunchTriggered, stack.stage);
            Assert.Equal(GroundOrbitState.Pending, result.orbit);
            Assert.Contains("hasPendingCircularize=True", result.orbitEvidence);
            Assert.True(GroundFlowEngine.RecordOrbitEvidence(state, host, stack.orderId, Evidence(true, 1, true)));

            // 实际圆轨证据：才转 OrbitAchieved
            Assert.Equal(GroundOrderStage.OrbitAchieved, stack.stage);
            Assert.Equal(GroundOrbitState.Achieved, result.orbit);
            Assert.Equal(GroundPayloadOperatingState.Unknown, result.payloadOperating); // 载荷仍未被核实
            // 载荷钩子：Reported ≠ Verified；默认 Unknown 不被自动改写
            Assert.True(GroundFlowEngine.ReportPayloadOperating(state, stack.orderId, GroundPayloadOperatingState.Reported, "载荷自身报告开机"));
            Assert.Equal(GroundPayloadOperatingState.Reported, result.payloadOperating);
            Assert.NotEqual(GroundPayloadOperatingState.Verified, result.payloadOperating);
            Assert.Equal(GroundOrderStage.OrbitAchieved, stack.stage);
        }

        [Fact]
        public void RejectedLaunch_StaysAtLaunchPad_WithReason_AndCanRetryTrigger()
        {
            (GroundFlowState state, GroundFlowTestHost host, GroundCraftOrder stack) = AtLaunchPad();
            GroundLaunchResult? rejected = GroundFlowEngine.RecordLaunchRejected(state, host, stack.orderId, "发射前检查未通过：缺少推进器");
            Assert.NotNull(rejected);
            Assert.Equal(GroundOrderStage.AtLaunchPad, stack.stage); // 留在待发射，可修正后重试
            Assert.Equal(GroundLaunchTriggerState.Rejected, rejected!.trigger);
            Assert.Equal(GroundOrbitState.Unknown, rejected.orbit);
            Assert.Equal(GroundPayloadOperatingState.Unknown, rejected.payloadOperating);
            Assert.Equal("launch", stack.failureTarget);
            Assert.Contains("缺少推进器", stack.failureReason);
            Assert.False(rejected.mapCarriedToOrbit);

            // 修正后再次触发：新结果覆盖 latest，旧结果留作历史
            GroundLaunchResult? triggered = GroundFlowEngine.RecordLaunchTriggered(state, host, stack.orderId, 9001, 9002);
            Assert.NotNull(triggered);
            Assert.NotSame(rejected, triggered);
            Assert.Equal(GroundOrderStage.LaunchTriggered, stack.stage);
            Assert.Equal(GroundLaunchTriggerState.Triggered, triggered!.trigger);
            Assert.Equal(GroundOrbitState.Pending, triggered.orbit);
            Assert.Equal(2, state.launchResults.Count);
            Assert.Equal("", stack.failureReason);
            Assert.Equal("", stack.failureTarget);
        }

        [Fact]
        public void LostOrbitGroup_MarksFailed_AndCannotRetryInPlace()
        {
            (GroundFlowState state, GroundFlowTestHost host, GroundCraftOrder stack) = AtLaunchPad();
            GroundLaunchResult? result = GroundFlowEngine.RecordLaunchTriggered(state, host, stack.orderId, 9101, 9102)!;
            Assert.True(GroundFlowEngine.RecordOrbitEvidence(state, host, stack.orderId, Evidence(false, 0, false)));
            Assert.Equal(GroundOrderStage.Failed, stack.stage);
            Assert.Equal(GroundOrbitState.Failed, result.orbit);
            Assert.Equal($"orbit:group:{result.groupId}", stack.failureTarget);
            Assert.Contains("入轨未达成", stack.failureReason);
            Assert.Equal(GroundKitState.Lost, state.FindKit(stack.kitId)!.state);
            Assert.False(GroundFlowEngine.RetryOrder(state, host, stack.orderId, out string why));
            Assert.Contains("无法原地重试", why);
            // 失联后不再被轮询改回 Pending/Achieved
            Assert.False(GroundFlowEngine.RecordOrbitEvidence(state, host, stack.orderId, Evidence(true, 1, true)));
            Assert.Equal(GroundOrderStage.Failed, stack.stage);
            Assert.Equal(GroundOrbitState.Failed, result.orbit);
        }
    }
}
