using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 对接/共享地图纯核的规则测试（交接稿 §5.2/§5.3，验收 T11/T12 的纯逻辑部分）。
    /// 只验证几何/格网/规划规则，不启动游戏、不创建真实 Map；真实地图/寻路/存档另列未验证。
    /// </summary>
    public class DockingCoreTests
    {
        // ── 夹具：主船 6x4x6（原点居中，东侧 +X 面有可通行接口）；来船 4x4x4 ──
        private static CraftPartInterfaceDef Dock(string id, float x, float y, float z, float nx, float ny, float nz,
            float ux, float uy, float uz, bool traversable = true, bool mechanical = true,
            float min = 1f, float max = 2f, float width = 2f, float height = 2f,
            bool sharePower = true, bool shareFuel = false, bool shareCargo = true)
            => new()
            {
                id = id, kind = CraftMountKind.Docking, x = x, y = y, z = z,
                normalX = nx, normalY = ny, normalZ = nz, upX = ux, upY = uy, upZ = uz,
                width = width, height = height, channelMinLength = min, channelMaxLength = max,
                supportsTraversable = traversable, supportsMechanical = mechanical,
                sharePower = sharePower, shareFuel = shareFuel, shareCargo = shareCargo
            };

        private static CraftDesign Host(CraftPartInterfaceDef? port = null)
        {
            var d = new CraftDesign { designId = "host-design", kind = CraftKind.Station, name = "主站" };
            d.hull = new CraftHullSpec
            {
                instanceId = ShipGeometry.HullPartId, bounds = new Vector3(6, 4, 6),
                hasMap = true, mapWidth = 20, mapHeight = 20
            };
            d.hull.interfaces.Add(port ?? Dock("port", 3, 0, 0, 1, 0, 0, 0, 0, 1));
            return d;
        }

        private static CraftDesign VisitorAtWest(CraftPartInterfaceDef? port = null)
        {
            var d = new CraftDesign { designId = "visitor-design", kind = CraftKind.Ship, name = "来船" };
            d.hull = new CraftHullSpec
            {
                instanceId = ShipGeometry.HullPartId, bounds = new Vector3(4, 4, 4),
                hasMap = true, mapWidth = 10, mapHeight = 10
            };
            d.hull.interfaces.Add(port ?? Dock("port", -2, 0, 0, -1, 0, 0, 0, 0, 1));
            return d;
        }

        private static CraftPartShapeLookup EmptyLookup
            => (string defName, out CraftPartShape shape) => { shape = default; return false; };

        private static DockRequest Traversable(float gapStep = 0.25f, float maxGapSteps = 8f, float maxApproach = 8f)
            => new()
            {
                mode = DockMode.Traversable, gapStep = gapStep, maxGapSteps = maxGapSteps,
                maxApproachDistance = maxApproach, tryFoldedConfigurations = true
            };

        private static DockCandidate SearchBest(CraftDesign host, CraftDesign visitor, DockRequest request,
            CraftPartShapeLookup? lookup = null)
        {
            DockSearchResult result = DockPlanner.Search(host, "host", visitor, "visitor", request, lookup ?? EmptyLookup);
            Assert.NotNull(result.Best);
            return result.Best!;
        }

        // ── 1. 可通行：接口/姿态/通道/格网对齐 ──

        [Fact]
        public void TraversableDockFindsAlignedCandidateWithChannel()
        {
            DockSearchResult result = DockPlanner.Search(Host(), "host", VisitorAtWest(), "visitor",
                Traversable(), EmptyLookup);

            Assert.NotEmpty(result.candidates);
            DockCandidate best = result.Best!;
            Assert.True(best.traversable);
            Assert.True(best.mapAligned);
            Assert.Equal(0, best.yawSteps);
            Assert.Equal(6, best.offsetX);
            Assert.Equal(0, best.offsetZ);
            Assert.Equal(1f, best.channelLength, 3);
            Assert.Equal(2f, best.channelWidth, 3); // 通道截面 = 两口宽高较小值（这里两口都 2m）
            Assert.Equal(2f, best.channelHeight, 3);
            Assert.False(result.usedMechanicalFallback);
            // 主船接口在 (3,0,0) 朝 +X；通道格落在主船原点框内 (3,0)->(4,0)。
            List<DockCell> channel = DockMapPlanner.ChannelCells(best, 0, 0);
            Assert.Contains(new DockCell(3, 0), channel);
            Assert.Contains(new DockCell(4, 0), channel);
            // 物理碰撞通过：两船船体在 gap=1 时分离（主船 x<=3，来船 x>=4）。
            // 注：Search 会给机械模式里未对齐的滚转记录 GridMisaligned 作为“可通行失败原因”，这不是候选失败。
            Assert.DoesNotContain(result.failures, f => f.code == DockFailureCode.HostCollision);
            Assert.DoesNotContain(result.failures, f => f.code == DockFailureCode.ChannelCollision);
            Assert.DoesNotContain(result.failures, f => f.code == DockFailureCode.MechanicalOnlyAvailable);
        }

        [Fact]
        public void TraversableDockSupportsRotatedYawAlignments()
        {
            // 来船接口在南/东/北面时，可通行候选分别落到 yawSteps=1/2/3（顺时针 90° 整数倍）。
            var cases = new (float x, float z, float nx, float nz, int expectedYaw)[]
            {
                (0, -2, 0, -1, 1),
                (2, 0, 1, 0, 2),
                (0, 2, 0, 1, 3),
            };
            foreach (var c in cases)
            {
                var visitor = new CraftDesign { designId = "v", kind = CraftKind.Ship };
                visitor.hull = new CraftHullSpec { bounds = new Vector3(4, 4, 4), hasMap = true };
                visitor.hull.interfaces.Add(Dock("port", c.x, 0, c.z, c.nx, 0, c.nz, 0, 0, 1));
                DockCandidate best = SearchBest(Host(), visitor, Traversable());
                Assert.Equal(c.expectedYaw, best.yawSteps);
                Assert.True(best.mapAligned);
                Assert.Equal(6, best.offsetX);
                Assert.Equal(0, best.offsetZ);
                Assert.Equal(1f, best.channelLength, 3);
            }
        }

        // ── 2. 可通行 vs 机械，不可静默降级 ──

        [Fact]
        public void TraversableRequestDoesNotSilentlyFallBackToMechanical()
        {
            // 接口位置 3.2（非整格落点）：可通行需要的格网对齐无法满足，但机械对接可行。
            var host = new CraftDesign { designId = "h", kind = CraftKind.Station };
            host.hull = new CraftHullSpec { bounds = new Vector3(6, 4, 6), hasMap = true };
            host.hull.interfaces.Add(Dock("port", 3.2f, 0, 0, 1, 0, 0, 0, 0, 1));
            DockRequest request = Traversable();
            DockSearchResult result = DockPlanner.Search(host, "host", VisitorAtWest(), "visitor", request, EmptyLookup);

            Assert.Empty(result.candidates);
            Assert.False(result.usedMechanicalFallback);
            Assert.True(result.mechanicalAlternativeAvailable);
            Assert.Contains(result.failures, f => f.code == DockFailureCode.GridMisaligned);
            Assert.Contains(result.failures, f => f.code == DockFailureCode.MechanicalOnlyAvailable);
        }

        [Fact]
        public void ExplicitMechanicalFallbackIsRecorded()
        {
            var host = new CraftDesign { designId = "h", kind = CraftKind.Station };
            host.hull = new CraftHullSpec { bounds = new Vector3(6, 4, 6), hasMap = true };
            host.hull.interfaces.Add(Dock("port", 3.2f, 0, 0, 1, 0, 0, 0, 0, 1));
            DockRequest request = Traversable();
            request.allowMechanicalFallback = true;
            DockSearchResult result = DockPlanner.Search(host, "host", VisitorAtWest(), "visitor", request, EmptyLookup);

            Assert.NotEmpty(result.candidates);
            Assert.True(result.usedMechanicalFallback);
            Assert.All(result.candidates, c => Assert.False(c.traversable));
        }

        [Fact]
        public void MechanicalRequestNeverReturnsTraversableCandidates()
        {
            var request = new DockRequest { mode = DockMode.Mechanical, gapStep = 0.25f, maxGapSteps = 8f, maxApproachDistance = 8f };
            DockSearchResult result = DockPlanner.Search(Host(), "host", VisitorAtWest(), "visitor", request, EmptyLookup);

            Assert.NotEmpty(result.candidates);
            Assert.All(result.candidates, c => Assert.False(c.traversable));
            Assert.False(result.usedMechanicalFallback);
        }

        // ── 3. 最终姿态/通道/接近路径的真实 3D 碰撞 ──

        [Fact]
        public void FinalPoseCollisionIsReportedWithPartIds()
        {
            var host = Host();
            AddPart(host, "blocker", new Vector3(4.5f, 0, 0), new Vector3(2, 2, 2));
            DockSearchResult result = DockPlanner.Search(host, "host", VisitorAtWest(), "visitor",
                Traversable(), Lookup(("blocker", Shape("blocker", new Vector3(2, 2, 2)))));

            Assert.Empty(result.candidates);
            Assert.Contains(result.failures, f => f.code == DockFailureCode.HostCollision && f.otherPartId.Contains("blocker"));
        }

        [Fact]
        public void ApproachPathCollisionIsReported()
        {
            var host = Host();
            // 放在最终停靠位置之外、来船后退接近路径上：最终姿态不碰，但接近时扫到。
            AddPart(host, "mast", new Vector3(10, 0, 0), new Vector3(2, 2, 2));
            DockSearchResult result = DockPlanner.Search(host, "host", VisitorAtWest(), "visitor",
                Traversable(), Lookup(("mast", Shape("mast", new Vector3(2, 2, 2)))));

            Assert.Empty(result.candidates);
            Assert.Contains(result.failures, f => f.code == DockFailureCode.ApproachBlocked && f.otherPartId.Contains("mast"));
        }

        [Fact]
        public void ChannelCollisionWithHostPartIsReported()
        {
            var host = Host();
            // 主船接口旁边、通道格正上方放一个外挂件：最终姿态不碰，但通道穿过它。
            AddPart(host, "grill", new Vector3(3.5f, 0, 1.0f), new Vector3(0.6f, 2, 0.6f));
            DockSearchResult result = DockPlanner.Search(host, "host", VisitorAtWest(), "visitor",
                Traversable(), Lookup(("grill", Shape("grill", new Vector3(0.6f, 2, 0.6f)))));

            Assert.Empty(result.candidates);
            Assert.Contains(result.failures, f => f.code == DockFailureCode.ChannelCollision && f.otherPartId.Contains("grill"));
        }

        // ── 4. 折叠配置：收拢可装、展开受阻 ──

        [Fact]
        public void FoldedConfigurationIsTriedAndReported()
        {
            var visitor = VisitorAtWest();
            // 折叠件挂在来船左舷上方（避开通道截面 y/z∈[-1,1]）：展开时靠近主船会撞，收拢后可进到 gap=1。
            AddPart(visitor, "flap", new Vector3(-2.6f, 2.5f, 2.5f), new Vector3(2, 2, 2), folds: true,
                foldedBounds: new Vector3(0.5f, 0.5f, 0.5f));
            CraftPartShapeLookup lookup = Lookup(("flap", Shape("flap", new Vector3(2, 2, 2), folds: true,
                foldedBounds: new Vector3(0.5f, 0.5f, 0.5f))));

            DockRequest request = Traversable();
            DockSearchResult withFolded = DockPlanner.Search(Host(), "host", visitor, "visitor", request, lookup);
            DockCandidate folded = withFolded.candidates.FirstOrDefault(c =>
                c.visitorFoldStates.TryGetValue("flap", out CraftFoldState s) && s == CraftFoldState.Folded)!;
            Assert.NotNull(folded);
            Assert.Equal(1f, folded.channelLength, 3); // 只有收拢后 gap=1 才通过（展开会撞主船）
            Assert.Equal(CraftFoldState.Folded, folded.visitorFoldStates["flap"]);

            request.tryFoldedConfigurations = false;
            DockSearchResult withoutFolded = DockPlanner.Search(Host(), "host", visitor, "visitor", request, lookup);
            Assert.NotEmpty(withoutFolded.candidates);
            Assert.All(withoutFolded.candidates, c => Assert.Empty(c.visitorFoldStates));
            Assert.True(withoutFolded.Best!.channelLength > 1f); // 不折叠时必须让出净空，退到更远的 gap
        }

        // ── 5. 共享地图：站图放不下 / 阻塞定位 / 通道 / 联合图尺寸 ──

        private static string[] EmptyTerrain() => Array.Empty<string>();

        [Fact]
        public void PlanIntoExistingMapPlacesVisitorDeckAndChannel()
        {
            DockCandidate candidate = SearchBest(Host(), VisitorAtWest(), Traversable());
            var hostCells = Block(9, 8, 13, 12);          // 主站甲板（含接口格 (13,10)）
            var visitorLocal = Block(-2, -2, 1, 1);        // 来船 16 格甲板（局部）
            DockMapPlan plan = DockMapPlanner.PlanIntoExistingMap(candidate, 20, 20, 10, 10,
                hostCells, visitorLocal, channelBlockedCells: Enumerable.Empty<DockCell>());

            Assert.True(plan.success, plan.failure?.message);
            Assert.Equal(16, plan.visitorOriginX);
            Assert.Equal(10, plan.visitorOriginZ);
            Assert.Equal(0, plan.yawSteps);
            Assert.Equal(16, plan.visitorTargetCells.Count);
            Assert.All(plan.visitorTargetCells, c => Assert.InRange(c.x, 14, 17));
            Assert.All(plan.visitorTargetCells, c => Assert.InRange(c.z, 8, 11));
            Assert.Equal(new[] { new DockCell(13, 10), new DockCell(14, 10) },
                plan.channelCells.OrderBy(c => c.x).ToArray());
            Assert.True(CraftMigrationCore.AreChannelCellsConnected(hostCells, plan.visitorTargetCells, plan.channelCells));
        }

        [Fact]
        public void StationMapTooSmallIsReportedAsOutOfBounds()
        {
            DockCandidate candidate = SearchBest(Host(), VisitorAtWest(), Traversable());
            // 主图 15x20、站原点 (8,10)：来船原点 (14,10)，甲板最右到 x=15 → 越界（0..14）。
            DockMapPlan plan = DockMapPlanner.PlanIntoExistingMap(candidate, 15, 20, 8, 10,
                Block(7, 8, 11, 12), Block(-2, -2, 1, 1), Enumerable.Empty<DockCell>());

            Assert.False(plan.success);
            Assert.NotNull(plan.failure);
            Assert.Equal(DockFailureCode.HostMapOutOfBounds, plan.failure!.code);
            Assert.Equal(15, (int)plan.failure.position.X);
        }

        [Fact]
        public void BlockedTargetCellIsReportedAtExactLocation()
        {
            DockCandidate candidate = SearchBest(Host(), VisitorAtWest(), Traversable());
            var blocked = Block(9, 8, 13, 12).ToList();
            blocked.Add(new DockCell(15, 9)); // 站体/他船/建筑占用（示例）
            DockMapPlan plan = DockMapPlanner.PlanIntoExistingMap(candidate, 20, 20, 10, 10,
                blocked, Block(-2, -2, 1, 1), Enumerable.Empty<DockCell>());

            Assert.False(plan.success);
            Assert.Equal(DockFailureCode.HostMapCellBlocked, plan.failure!.code);
            Assert.Equal(15, (int)plan.failure.position.X);
            Assert.Equal(9, (int)plan.failure.position.Z);
        }

        [Fact]
        public void BlockedChannelCellIsReportedSeparatelyFromDeckCells()
        {
            DockCandidate candidate = SearchBest(Host(), VisitorAtWest(), Traversable());
            var hostCells = Block(9, 8, 12, 12); // 注意不含接口格 (13,10)，通道格 (13,10) 落在空处
            var channelBlocked = new List<DockCell> { new(13, 10) };
            DockMapPlan plan = DockMapPlanner.PlanIntoExistingMap(candidate, 20, 20, 10, 10,
                hostCells, Block(-2, -2, 1, 1), channelBlocked);

            Assert.False(plan.success);
            Assert.Equal(DockFailureCode.ChannelBlocked, plan.failure!.code);
            Assert.Equal(13, (int)plan.failure.position.X);
            Assert.Equal(10, (int)plan.failure.position.Z);
        }

        [Fact]
        public void ChannelMayOverlapVisitorLandingCells()
        {
            DockCandidate candidate = SearchBest(Host(), VisitorAtWest(), Traversable());
            var hostCells = Block(9, 8, 13, 12);
            // 通道格 (14,10) 同时是来船落位格：允许，不应报 ChannelBlocked。
            var channelBlocked = new List<DockCell> { new(14, 10) };
            DockMapPlan plan = DockMapPlanner.PlanIntoExistingMap(candidate, 20, 20, 10, 10,
                hostCells, Block(-2, -2, 1, 1), channelBlocked);

            Assert.True(plan.success, plan.failure?.message);
            Assert.Contains(new DockCell(14, 10), plan.visitorTargetCells);
        }

        [Fact]
        public void PlanIntoExistingMapAppliesVisitorYawToCellsAndChannel()
        {
            var visitor = new CraftDesign { designId = "v", kind = CraftKind.Ship };
            visitor.hull = new CraftHullSpec { bounds = new Vector3(4, 4, 4), hasMap = true };
            visitor.hull.interfaces.Add(Dock("port", 0, 0, -2, 0, 0, -1, 0, 0, 1));
            DockCandidate candidate = SearchBest(Host(), visitor, Traversable());
            Assert.Equal(1, candidate.yawSteps);

            // 主站甲板 x 9..13 / z 8..12，接口格 (13,10) 归主站；来船局部 4x4 甲板。
            var hostCells = Block(9, 8, 13, 12);
            var visitorLocal = Block(-2, -2, 1, 1);
            DockMapPlan plan = DockMapPlanner.PlanIntoExistingMap(candidate, 20, 20, 10, 10,
                hostCells, visitorLocal, Enumerable.Empty<DockCell>());

            Assert.True(plan.success, plan.failure?.message);
            Assert.Equal(1, plan.yawSteps);
            Assert.Equal(16, plan.visitorOriginX);
            Assert.Equal(10, plan.visitorOriginZ);
            // yaw=1：局部 (x,z) → 目标 (originX+z, originZ-x)。
            var expected = new HashSet<DockCell>();
            foreach (DockCell rel in visitorLocal)
                expected.Add(new DockCell(16 + rel.z, 10 - rel.x));
            Assert.True(expected.SetEquals(plan.visitorTargetCells));
            // 通道从主站接口 (13,10) 到来船落位 (14,10)：来船接口格 = 局部 (0,-2) → (16-2,10-0)=(14,10)。
            Assert.Contains(new DockCell(14, 10), plan.visitorTargetCells);
            Assert.Contains(new DockCell(13, 10), plan.channelCells);
            Assert.Contains(new DockCell(14, 10), plan.channelCells);
            Assert.True(CraftMigrationCore.AreChannelCellsConnected(hostCells, plan.visitorTargetCells, plan.channelCells));
        }

        [Fact]
        public void PlanJointMapSizesByActualDecksAndChannelOnly()
        {
            // 用 yaw=1 的候选，验证联合图按“主船实际甲板 + 来船实际甲板 + 通道”最小外接框 + margin。
            var visitor = new CraftDesign { designId = "v", kind = CraftKind.Ship };
            visitor.hull = new CraftHullSpec { bounds = new Vector3(4, 4, 4), hasMap = true };
            visitor.hull.interfaces.Add(Dock("port", 0, 0, -2, 0, 0, -1, 0, 0, 1));
            DockCandidate candidate = SearchBest(Host(), visitor, Traversable()); // yaw=1, offset=(6,0)

            // 主船局部甲板三格：(-1,0),(0,0),(1,0)；来船局部甲板四格：(-1,-2),(0,-2),(-1,-1),(0,-1)。
            var hostLocal = new List<DockCell> { new(-1, 0), new(0, 0), new(1, 0), new(2, 0), new(3, 0) };
            var visitorLocal = new List<DockCell> { new(-1, -2), new(0, -2), new(-1, -1), new(0, -1) };
            const int margin = 2;
            DockMapPlan plan = DockMapPlanner.PlanJointMap(candidate, hostLocal, visitorLocal, margin);

            Assert.True(plan.success, plan.failure?.message);
            // 主机局部：x -1..3, z 0..0（甲板通到接口格 (3,0)）；来船映射到主机局部：offset(6,0)+R(1)(x,z)=(6+z,-x)：
            //   (-1,-2)->(4,1), (0,-2)->(4,0), (-1,-1)->(5,1), (0,-1)->(5,0) → x 4..5, z 0..1。
            // 通道格（主站接口 (3,0,0) 朝 +X，长度 1）：(3,0) 主船甲板、(4,0) 来船落位。
            // 总范围 x -1..5, z 0..1 → 宽 7、高 2；+2*margin → 11 x 6。
            Assert.Equal(11, plan.jointWidth);
            Assert.Equal(6, plan.jointHeight);
            Assert.Equal(margin + 1, plan.hostOriginX);  // margin - minX = 2 - (-1)
            Assert.Equal(margin, plan.hostOriginZ);      // margin - minZ = 2 - 0
            Assert.Equal(plan.hostOriginX + 6, plan.visitorJointOriginX);
            Assert.Equal(plan.hostOriginZ, plan.visitorJointOriginZ);
            Assert.Equal(1, plan.yawSteps);
            Assert.Equal(4, plan.visitorTargetCells.Count);
            // 普通船合图不预留大块空白：联合图尺寸只比实际范围大 2*margin。
            Assert.True(plan.jointWidth <= 7 + margin * 2);
            Assert.True(plan.jointHeight <= 2 + margin * 2);

            // 主机格与来船格都落在联合图内，且通道连通。
            var hostMap = hostLocal.Select(c => new DockCell(c.x + plan.hostOriginX, c.z + plan.hostOriginZ)).ToList();
            Assert.All(hostMap, c => Assert.InRange(c.x, 0, plan.jointWidth - 1));
            Assert.All(hostMap, c => Assert.InRange(c.z, 0, plan.jointHeight - 1));
            Assert.All(plan.visitorTargetCells, c => Assert.InRange(c.x, 0, plan.jointWidth - 1));
            Assert.All(plan.visitorTargetCells, c => Assert.InRange(c.z, 0, plan.jointHeight - 1));
            Assert.True(CraftMigrationCore.AreChannelCellsConnected(hostMap, plan.visitorTargetCells, plan.channelCells));
        }

        [Fact]
        public void JointMapGrowsOnlyWithDecksAndMargin()
        {
            DockCandidate candidate = SearchBest(Host(), VisitorAtWest(), Traversable()); // yaw=0, offset=(6,0)
            var hostLocal = Block(0, 0, 4, 4);
            var visitorLocal = Block(0, 0, 4, 4);
            DockMapPlan tight = DockMapPlanner.PlanJointMap(candidate, hostLocal, visitorLocal, 0);
            DockMapPlan padded = DockMapPlanner.PlanJointMap(candidate, hostLocal, visitorLocal, 3);
            Assert.True(tight.success && padded.success);
            // 主机 x 0..4、来船 x 6..10、通道 (3,0),(4,0) → 宽 11、高 5（margin=0）。
            Assert.Equal(11, tight.jointWidth);
            Assert.Equal(5, tight.jointHeight);
            Assert.Equal(tight.jointWidth + 6, padded.jointWidth);
            Assert.Equal(tight.jointHeight + 6, padded.jointHeight);
        }

        // ── 6. 网格对齐/坐标换算 ──

        [Fact]
        public void RotateCellFourStepsAreBijectiveAndCompose()
        {
            for (int yaw = 0; yaw < 4; yaw++)
            {
                foreach (var (x, z) in new[] { (0, 0), (1, 0), (0, 1), (-3, 2), (5, -7) })
                {
                    (int rx, int rz) = CraftMigrationCore.RotateCell(x, z, yaw);
                    (int bx, int bz) = CraftMigrationCore.InverseRotateCell(rx, rz, yaw);
                    Assert.Equal((x, z), (bx, bz));
                    // 与 DockMapPlanner.RotateCell 同一约定。
                    DockCell d = DockMapPlanner.RotateCell(new DockCell(x, z), yaw);
                    Assert.Equal((rx, rz), (d.x, d.z));
                    // 四次旋转回到原点。
                    int ax = x, az = z;
                    for (int i = 0; i < 4; i++) (ax, az) = CraftMigrationCore.RotateCell(ax, az, 1);
                    Assert.Equal((x, z), (ax, az));
                }
            }
            Assert.Equal(2, CraftMigrationCore.RotateRotation(1, 1));
            Assert.Equal(0, CraftMigrationCore.RotateRotation(3, 1));
            Assert.Equal(3, CraftMigrationCore.UnrotateRotation(0, 1));
        }

        [Fact]
        public void ToMapFrameMatchesDirectRotationByHostYaw()
        {
            // 主船地图相对其局部系转了 90°：候选、落位、通道格都要一起转；直接搬原候选会错位。
            DockCandidate candidate = SearchBest(Host(), VisitorAtWest(), Traversable()); // yaw 0, offset (6,0)
            DockCandidate mapFrame = CraftDockingFrame.ToMapFrame(candidate, 1);
            Assert.Equal(1, mapFrame.yawSteps);
            Assert.Equal(0, mapFrame.offsetX);
            Assert.Equal(-6, mapFrame.offsetZ);
            List<DockCell> channel = DockMapPlanner.ChannelCells(mapFrame, 10, 10);
            Assert.Equal(new[] { new DockCell(10, 6), new DockCell(10, 7) }.OrderBy(c => c.z).ToArray(),
                channel.OrderBy(c => c.z).ToArray());

            // 取主站局部甲板块与来船局部甲板块：MapFrame 规划 = 原候选在局部系规划后再整体转 90°。
            var hostLocalCells = Block(-2, -2, 3, 2); // 含接口格 (3,0)
            var hostMapCells = new HashSet<DockCell>();
            foreach (DockCell local in hostLocalCells)
            {
                (int rx, int rz) = CraftMigrationCore.RotateCell(local.x, local.z, 1);
                hostMapCells.Add(new DockCell(10 + rx, 10 + rz));
            }
            var visitorLocal = Block(-2, -2, 1, 1);
            DockMapPlan localPlan = DockMapPlanner.PlanIntoExistingMap(candidate, 30, 30, 10, 10,
                hostLocalCells, visitorLocal, Enumerable.Empty<DockCell>());
            Assert.True(localPlan.success, localPlan.failure?.message);
            DockMapPlan mappedPlan = DockMapPlanner.PlanIntoExistingMap(mapFrame, 20, 20, 10, 10,
                hostMapCells, visitorLocal, Enumerable.Empty<DockCell>());
            Assert.True(mappedPlan.success, mappedPlan.failure?.message);
            Assert.Equal(1, mappedPlan.yawSteps);

            var expectedTargets = new HashSet<DockCell>();
            foreach (DockCell c in localPlan.visitorTargetCells)
            {
                // 局部规划（主船 yaw=0、原点 (10,10)）整体绕主船原点转 90° 得到主船 yaw=1 的地图落位。
                (int rx, int rz) = CraftMigrationCore.RotateCell(c.x - 10, c.z - 10, 1);
                expectedTargets.Add(new DockCell(10 + rx, 10 + rz));
            }
            Assert.True(expectedTargets.SetEquals(mappedPlan.visitorTargetCells));
            Assert.Equal(1, mappedPlan.yawSteps);
            Assert.Equal(10 + (localPlan.visitorOriginZ - 10), mappedPlan.visitorOriginX);
            Assert.Equal(10 - (localPlan.visitorOriginX - 10), mappedPlan.visitorOriginZ);
        }

        [Fact]
        public void MirroredCandidateSwapsHostAndVisitorFrames()
        {
            var visitor = new CraftDesign { designId = "v", kind = CraftKind.Ship };
            visitor.hull = new CraftHullSpec { bounds = new Vector3(4, 4, 4), hasMap = true };
            visitor.hull.interfaces.Add(Dock("port", 0, 0, -2, 0, 0, -1, 0, 0, 1));
            DockCandidate original = SearchBest(Host(), visitor, Traversable()); // yaw=1, offset=(6,0)

            DockCandidate mirrored = CraftDockingFrame.Mirror(original);
            Assert.Equal(3, mirrored.yawSteps); // -1 mod 4
            Assert.Equal(0, mirrored.offsetX);
            Assert.Equal(-6, mirrored.offsetZ);

            // 镜像后：原主船接口格在来船局部系里应紧邻原来船接口格（原 (3,0) 在来船系 = (0,-3)）。
            DockCell hostInterfaceInVisitor = new CraftGridTransform(mirrored.offsetX, mirrored.offsetZ, mirrored.yawSteps)
                .LocalToMap(3, 0);
            Assert.Equal(new DockCell(0, -3), hostInterfaceInVisitor);
            DockCell visitorInterface = new DockCell(visitor.hull.interfaces[0].x == 0 ? 0 : 0, -2);
            Assert.Equal(1, Math.Abs(hostInterfaceInVisitor.x - visitorInterface.x) + Math.Abs(hostInterfaceInVisitor.z - visitorInterface.z));

            // 用镜像候选在来船图（来船原点 (10,10)、yaw=0）里落位：主船局部格 → 来船图 = 镜像变换。
            DockMapPlan plan = DockMapPlanner.PlanIntoExistingMap(mirrored, 20, 20, 10, 10,
                Block(9, 8, 13, 12), Block(-2, -2, 1, 1), Enumerable.Empty<DockCell>());
            Assert.True(plan.success, plan.failure?.message);
            Assert.Equal(3, plan.yawSteps);
            Assert.Equal(new DockCell(10, 4), new DockCell(plan.visitorOriginX, plan.visitorOriginZ));
            // 二次镜像恢复原姿态（偏移/偏航；位置是相对量，恢复一致）。
            DockCandidate back = CraftDockingFrame.Mirror(mirrored);
            Assert.Equal(original.yawSteps, back.yawSteps);
            Assert.Equal(original.offsetX, back.offsetX);
            Assert.Equal(original.offsetZ, back.offsetZ);
            Assert.Equal(original.visitorPosition.X, back.visitorPosition.X, 3);
            Assert.Equal(original.visitorPosition.Z, back.visitorPosition.Z, 3);
        }

        // ── 夹具辅助 ──

        private static List<DockCell> Block(int minX, int minZ, int maxX, int maxZ)
        {
            var cells = new List<DockCell>();
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                    cells.Add(new DockCell(x, z));
            return cells;
        }

        private static void AddPart(CraftDesign design, string instanceId, Vector3 localPosition, Vector3 bounds,
            bool folds = false, Vector3? foldedBounds = null)
        {
            design.parts.Add(new PartPlacement
            {
                instanceId = instanceId, defName = instanceId,
                parentPartId = "", parentInterfaceId = "",
                localPosition = localPosition, localRotation = Quaternion.Identity,
                foldState = CraftFoldState.Deployed
            });
        }

        private static CraftPartShape Shape(string defName, Vector3 bounds, bool folds = false, Vector3? foldedBounds = null)
            => new()
            {
                defName = defName, bounds = bounds, folds = folds,
                foldedBounds = foldedBounds ?? bounds,
                surfaceMountable = false, interfaces = Array.Empty<CraftPartInterfaceDef>()
            };

        private static CraftPartShapeLookup Lookup(params (string defName, CraftPartShape shape)[] shapes)
        {
            var map = shapes.ToDictionary(s => s.defName, s => s.shape, StringComparer.Ordinal);
            return (string defName, out CraftPartShape shape) =>
            {
                if (map.TryGetValue(defName, out CraftPartShape found)) { shape = found; return true; }
                shape = default;
                return false;
            };
        }
    }
}
