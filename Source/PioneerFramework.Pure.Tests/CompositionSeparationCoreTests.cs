using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 阶段二 S02 纯核：4 邻域连通分量/多种子并集、整船拒绝、新图尺寸与居中映射、Thing 跨边界/不可迁移拒绝、
    /// 根锚点判定的 Part/接口拆分与新船局部系换算。真实 Map 迁移/寻路/读档由游戏内人工验收。
    /// </summary>
    public sealed class CompositionSeparationCoreTests
    {
        private static HashSet<DockCell> Set(params (int x, int z)[] cells)
        {
            var set = new HashSet<DockCell>();
            foreach ((int x, int z) in cells) set.Add(new DockCell(x, z));
            return set;
        }

        [Fact]
        public void ConnectedComponents_SplitsFourNeighbourComponentsDeterministically()
        {
            var cells = Set((0, 0), (1, 0), (0, 1), (5, 5), (6, 5), (10, 10), (10, 11), (11, 11), (11, 10));
            List<List<DockCell>> components = CraftSeparationCore.ConnectedComponents(cells);

            Assert.Equal(3, components.Count);
            // 排序按每分量最小 (z,x)：A(0,0) → B(5,5) → C(10,10)。
            Assert.Equal(new[] { new DockCell(0, 0), new DockCell(1, 0), new DockCell(0, 1) }, components[0].ToArray());
            Assert.Equal(new[] { new DockCell(5, 5), new DockCell(6, 5) }, components[1].ToArray());
            Assert.Equal(4, components[2].Count);
            // 斜对角不算 4 邻接。
            List<List<DockCell>> diagonal = CraftSeparationCore.ConnectedComponents(Set((0, 0), (1, 1)));
            Assert.Equal(2, diagonal.Count);
            Assert.Empty(CraftSeparationCore.ConnectedComponents(null));
        }

        [Fact]
        public void FindConnectedScope_RejectsEmptyNonOwnedAndWholeShip()
        {
            // 空归属。
            List<DockCell> empty = CraftSeparationCore.FindConnectedScope(Array.Empty<DockCell>(), new[] { new DockCell(0, 0) }, out List<CraftSeparationFailure> emptyFailures);
            Assert.Empty(empty);
            Assert.Equal(CraftSeparationFailureCode.EmptyOwnership, emptyFailures[0].code);

            // 空种子。
            List<DockCell> noSeeds = CraftSeparationCore.FindConnectedScope(new[] { new DockCell(0, 0) }, Array.Empty<DockCell>(), out List<CraftSeparationFailure> seedFailures);
            Assert.Empty(noSeeds);
            Assert.Equal(CraftSeparationFailureCode.EmptySeeds, seedFailures[0].code);

            // 种子非本船（其他船/空地）。
            List<DockCell> foreign = CraftSeparationCore.FindConnectedScope(new[] { new DockCell(0, 0), new DockCell(1, 0) }, new[] { new DockCell(9, 9) }, out List<CraftSeparationFailure> foreignFailures);
            Assert.Empty(foreign);
            Assert.Equal(CraftSeparationFailureCode.SeedNotOwned, foreignFailures[0].code);
            Assert.Contains("不是本船的归属甲板格", foreignFailures[0].message);
            Assert.True(foreignFailures[0].hasCell);

            // 连通整船：选择任一格都覆盖整船 → 明确拒绝并提示先断开连接甲板。
            List<DockCell> whole = CraftSeparationCore.FindConnectedScope(new[] { new DockCell(0, 0), new DockCell(1, 0), new DockCell(1, 1) }, new[] { new DockCell(0, 0) }, out List<CraftSeparationFailure> wholeFailures);
            Assert.Empty(whole);
            Assert.Equal(CraftSeparationFailureCode.WholeShipScope, wholeFailures[0].code);
            Assert.Contains("分离范围覆盖整船", wholeFailures[0].message);
            Assert.Contains("请先断开连接甲板或选择已断开结构", wholeFailures[0].message);
        }

        [Fact]
        public void FindConnectedScope_UnionsMultipleSeedsAndRejectsWholeWhenAllComponentsSelected()
        {
            var owned = new[]
            {
                new DockCell(0, 0), new DockCell(1, 0),
                new DockCell(5, 5), new DockCell(6, 5),
                new DockCell(20, 20), new DockCell(21, 20)
            };
            // 单种子只取所在分量。
            List<DockCell> onlyB = CraftSeparationCore.FindConnectedScope(owned, new[] { new DockCell(6, 5) }, out List<CraftSeparationFailure> failures);
            Assert.Empty(failures);
            Assert.Equal(new[] { new DockCell(5, 5), new DockCell(6, 5) }, onlyB.ToArray());

            // 多种子取并集（A ∪ B），未选的 C 不动。
            List<DockCell> union = CraftSeparationCore.FindConnectedScope(owned, new[] { new DockCell(0, 0), new DockCell(5, 5), new DockCell(0, 0) }, out List<CraftSeparationFailure> unionFailures);
            Assert.Empty(unionFailures);
            Assert.Equal(4, union.Count);
            Assert.Contains(new DockCell(0, 0), union);
            Assert.Contains(new DockCell(1, 0), union);
            Assert.Contains(new DockCell(5, 5), union);
            Assert.Contains(new DockCell(6, 5), union);
            Assert.DoesNotContain(new DockCell(20, 20), union);

            // 选中全部断开的连通块 = 整船，同样拒绝。
            List<DockCell> all = CraftSeparationCore.FindConnectedScope(owned,
                new[] { new DockCell(0, 0), new DockCell(5, 5), new DockCell(20, 20) }, out List<CraftSeparationFailure> allFailures);
            Assert.Empty(all);
            Assert.Equal(CraftSeparationFailureCode.WholeShipScope, allFailures[0].code);
        }

        [Fact]
        public void Plan_CentersContentInIndependentMapWithYawZero()
        {
            var owned = new List<DockCell> { new DockCell(20, 20), new DockCell(21, 20), new DockCell(20, 21), new DockCell(30, 30) };
            var source = new CraftGridTransform(25, 25, 1); // 来源 yaw 不影响新图平移映射
            var request = new CraftSeparationRequest
            {
                craftId = 5, mapId = 3, mapWidth = 60, mapHeight = 60,
                source = source, ownedCells = owned, seedCells = { new DockCell(20, 20) },
                sourceHullHeight = 4f
            };
            CraftSeparationPlan plan = CraftSeparationCore.Plan(request);

            Assert.True(plan.Success, string.Join("；", plan.failures.Select(f => f.message)));
            Assert.Equal(3, plan.scopeCells.Count);
            Assert.Equal(20, plan.minX);
            Assert.Equal(20, plan.minZ);
            Assert.Equal(2, plan.contentWidth);
            Assert.Equal(2, plan.contentHeight);
            // 2x2 内容 + 两侧 4 格余量 = 10 < 最小 12 ⇒ 12x12，内容居中 offset=5。
            Assert.Equal(12, plan.newMapWidth);
            Assert.Equal(12, plan.newMapHeight);
            Assert.Equal(5, plan.contentOffsetX);
            Assert.Equal(5, plan.contentOffsetZ);
            Assert.Equal(15, plan.mapOffsetX);
            Assert.Equal(15, plan.mapOffsetZ);
            // 新船 yaw 0、原点=新图中心。
            Assert.Equal(6, plan.target.originX);
            Assert.Equal(6, plan.target.originZ);
            Assert.Equal(0, plan.target.yawSteps);
            Assert.Equal(new[] { new DockCell(5, 5), new DockCell(6, 5), new DockCell(5, 6) },
                plan.cells.Select(c => c.target).OrderBy(c => c.z).ThenBy(c => c.x).ToArray());
            Assert.Equal(new Vector3(2f, 4f, 2f), plan.newCraftHullBounds);
        }

        [Fact]
        public void Plan_LargeScopeComputesMapSizeOffsetAndHull()
        {
            var owned = new List<DockCell>();
            for (int x = 30; x < 50; x++)
                for (int z = 30; z < 40; z++)
                    owned.Add(new DockCell(x, z));
            owned.Add(new DockCell(5, 5)); // 另一块，保证不是整船
            var request = new CraftSeparationRequest
            {
                craftId = 5, mapId = 3, mapWidth = 80, mapHeight = 80,
                source = new CraftGridTransform(40, 35, 2), ownedCells = owned,
                seedCells = { new DockCell(30, 30) }
            };
            CraftSeparationPlan plan = CraftSeparationCore.Plan(request);

            Assert.True(plan.Success, string.Join("；", plan.failures.Select(f => f.message)));
            Assert.Equal(200, plan.scopeCells.Count);
            Assert.Equal(20, plan.contentWidth);
            Assert.Equal(10, plan.contentHeight);
            Assert.Equal(28, plan.newMapWidth);
            Assert.Equal(18, plan.newMapHeight);
            Assert.Equal(4, plan.contentOffsetX);
            Assert.Equal(4, plan.contentOffsetZ);
            Assert.Equal(26, plan.mapOffsetX);
            Assert.Equal(26, plan.mapOffsetZ);
            Assert.Equal(14, plan.target.originX);
            Assert.Equal(9, plan.target.originZ);
            Assert.Equal(0, plan.target.yawSteps);
            Assert.Equal(new Vector3(20f, 4f, 10f), plan.newCraftHullBounds);
            int minTx = plan.cells.Min(c => c.target.x);
            int maxTx = plan.cells.Max(c => c.target.x);
            int minTz = plan.cells.Min(c => c.target.z);
            int maxTz = plan.cells.Max(c => c.target.z);
            Assert.Equal(4, minTx);
            Assert.Equal(23, maxTx);
            Assert.Equal(4, minTz);
            Assert.Equal(13, maxTz);
            Assert.True(minTx >= 0 && maxTx < plan.newMapWidth && minTz >= 0 && maxTz < plan.newMapHeight);
        }

        [Fact]
        public void Plan_RejectsTooLargeScopeWithoutResizing()
        {
            var owned = new List<DockCell>();
            for (int x = 0; x < 244; x++) owned.Add(new DockCell(x, 0));
            owned.Add(new DockCell(0, 5));
            var request = new CraftSeparationRequest
            {
                craftId = 5, mapId = 3, mapWidth = 500, mapHeight = 20,
                source = new CraftGridTransform(100, 5, 0), ownedCells = owned,
                seedCells = { new DockCell(0, 0) }
            };
            CraftSeparationPlan plan = CraftSeparationCore.Plan(request);

            Assert.False(plan.Success);
            Assert.Equal(CraftSeparationFailureCode.MapTooLarge, plan.failures[0].code);
            Assert.Contains("超过上限 250", plan.failures[0].message);
            Assert.Contains("不自动拆分/缩放", plan.failures[0].message);
        }

        [Fact]
        public void Plan_MapsThingsByTranslationAndRejectsCrossBoundaryOrUnsupported()
        {
            var owned = new List<DockCell>
            {
                new DockCell(2, 2), new DockCell(3, 2), new DockCell(2, 3), new DockCell(3, 3),
                new DockCell(10, 10)
            };
            CraftSeparationRequest BaseRequest() => new()
            {
                craftId = 5, mapId = 3, mapWidth = 40, mapHeight = 40,
                source = new CraftGridTransform(2, 2, 1), ownedCells = owned,
                seedCells = { new DockCell(2, 2) }
            };
            CraftMigrationThingInput Thing(string id, int x, int z, int rot, params (int x, int z)[] fp) => new()
            {
                thingId = id, position = new DockCell(x, z), rotation = rot,
                footprint = fp.Select(c => new DockCell(c.x, c.z)).ToList()
            };

            CraftSeparationRequest req = BaseRequest();
            req.things.Add(Thing("inside", 2, 2, 1, (2, 2), (3, 2)));
            req.things.Add(Thing("outside", 10, 10, 2, (10, 10)));
            CraftSeparationPlan plan = CraftSeparationCore.Plan(req);
            Assert.True(plan.Success, string.Join("；", plan.failures.Select(f => f.message)));
            CraftMigrationThing mapped = Assert.Single(plan.things);
            Assert.Equal("inside", mapped.thingId);
            // 内容 2x2 → 新图 12x12，offset 5 → 平移 +3；范围外 Thing 原样留在原船。
            Assert.Equal(new DockCell(5, 5), mapped.targetPosition);
            Assert.Equal(new DockCell(2, 2), mapped.sourcePosition);
            Assert.Equal(1, mapped.targetRotation); // 纯平移：建筑/物体朝向不变
            Assert.Equal(new[] { new DockCell(5, 5), new DockCell(6, 5) }, mapped.targetFootprint.ToArray());

            // 跨边界（占地一部分在范围外）→ 拒绝，绝不裁剪。
            CraftSeparationRequest crossing = BaseRequest();
            crossing.things.Add(Thing("wall", 3, 2, 0, (3, 2), (4, 2)));
            CraftSeparationPlan crossPlan = CraftSeparationCore.Plan(crossing);
            Assert.False(crossPlan.Success);
            Assert.Equal(CraftSeparationFailureCode.CrossBoundaryThing, crossPlan.failures[0].code);
            Assert.Equal("wall", crossPlan.failures[0].thingId);
            Assert.Contains("跨出分离范围", crossPlan.failures[0].message);

            // 子模组校验器拒绝 → 明确原因。
            CraftSeparationRequest vetoed = BaseRequest();
            CraftMigrationThingInput bad = Thing("comp", 2, 3, 0, (2, 3));
            bad.migratable = false;
            bad.rejectReason = "第三方组件仍指向旧图";
            vetoed.things.Add(bad);
            CraftSeparationPlan vetoPlan = CraftSeparationCore.Plan(vetoed);
            Assert.False(vetoPlan.Success);
            Assert.Equal(CraftSeparationFailureCode.UnsupportedThing, vetoPlan.failures[0].code);
            Assert.Contains("第三方组件仍指向旧图", vetoPlan.failures[0].message);

            // 运行时预检（不支持区划）原样并入失败列表。
            CraftSeparationRequest preflight = BaseRequest();
            preflight.preflightFailures.Add(new CraftMigrationFailure
            {
                code = CraftMigrationFailureCode.UnsupportedZone, message = "分离范围含不支持的区划类型 Zone_SomeMod"
            });
            CraftSeparationPlan preflightPlan = CraftSeparationCore.Plan(preflight);
            Assert.False(preflightPlan.Success);
            Assert.Contains("Zone_SomeMod", preflightPlan.failures[0].message);
        }

        [Fact]
        public void SplitParts_FollowsRootAnchor_ConvertsToNewCraftFrame_AndKeepsUnattributed()
        {
            var scope = new[] { new DockCell(10, 9) };
            var owned = Set((10, 9), (10, 12));
            var source = new CraftGridTransform(10, 10, 1);
            var target = new CraftGridTransform(6, 6, 0);
            int mapOffsetX = 5, mapOffsetZ = 4;

            var parts = new List<PartPlacement>
            {
                new() { instanceId = "R1", defName = "R", localPosition = new Vector3(1f, 0f, 0f) },
                new() { instanceId = "C1", defName = "C", parentPartId = "R1", localPosition = new Vector3(0f, 0f, 1f) },
                new() { instanceId = "R2", defName = "R", localPosition = new Vector3(-2f, 0f, 0f) },
                new() { instanceId = "R3", defName = "R", localPosition = new Vector3(30f, 0f, 30f) },
                new() { instanceId = "A", defName = "X", parentPartId = "B" },
                new() { instanceId = "B", defName = "X", parentPartId = "A" }
            };
            var interfaces = new List<CraftPartInterfaceDef>
            {
                new() { id = "I1", x = 1f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f },
                new() { id = "I2", x = -2f, y = 0f, z = 0f, normalX = -1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f },
                new() { id = "I3", x = 50f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f }
            };

            CraftSeparationPartSelection selection = CraftSeparationCore.SplitParts(parts, interfaces, scope, source, target,
                mapOffsetX, mapOffsetZ, owned);

            // 根锚点：R1 → map (10,9) 在范围内；R2 → (10,12) 不在；R3 → map (40,-20) 不在归属内。
            Assert.Equal(new[] { "R1" }, selection.movedRootIds.ToArray());
            Assert.Equal(1, selection.movedRootCount);
            Assert.Equal(new[] { "R1", "C1" }, selection.movedParts.Select(p => p.instanceId).ToArray());
            Assert.Equal(new[] { "R2", "R3", "A", "B" }, selection.stayingParts.Select(p => p.instanceId).ToArray());
            Assert.Contains("R3", selection.unattributedPartIds);
            Assert.Contains("A", selection.unattributedPartIds);
            Assert.Contains("B", selection.unattributedPartIds);

            // R1：map (10,9) → 新图 (5,5) → 新船局部 (5-6, 5-6) = (-1,-1)；旋转 R(1) 作用到原局部旋转。
            PartPlacement movedRoot = selection.movedParts.Single(p => p.instanceId == "R1");
            Assert.Equal(-1f, movedRoot.localPosition.X, 3);
            Assert.Equal(0f, movedRoot.localPosition.Y, 3);
            Assert.Equal(-1f, movedRoot.localPosition.Z, 3);
            AssertQuat(CraftDockingFrame.YawQuat(1), movedRoot.localRotation);
            // 子件保持相对父件的局部变换与 parentPartId（同一根链整体走）。
            PartPlacement movedChild = selection.movedParts.Single(p => p.instanceId == "C1");
            Assert.Equal("R1", movedChild.parentPartId);
            Assert.Equal(new Vector3(0f, 0f, 1f), movedChild.localPosition);
            AssertQuat(Quaternion.Identity, movedChild.localRotation);
            // 不动的根件坐标不变。
            PartPlacement stayingRoot = selection.stayingParts.Single(p => p.instanceId == "R2");
            Assert.Equal(new Vector3(-2f, 0f, 0f), stayingRoot.localPosition);
            // 接口：I1 随行并换算（位置 (-1,-1)，法线 +X→-Z，上方向 +Z→+X）；I2 留原船；I3 无法归属并说明。
            CraftPartInterfaceDef i1 = selection.movedInterfaces.Single(i => i.id == "I1");
            Assert.Equal(-1f, i1.x, 3);
            Assert.Equal(-1f, i1.z, 3);
            Assert.Equal(0f, i1.normalX, 3);
            Assert.Equal(-1f, i1.normalZ, 3);
            Assert.Equal(1f, i1.upX, 3);
            Assert.Equal(0f, i1.upZ, 3);
            Assert.Equal(new[] { "I2", "I3" }, selection.stayingInterfaces.Select(i => i.id).OrderBy(id => id).ToArray());
            Assert.Contains("I3", selection.unattributedInterfaceIds);
            Assert.Contains(selection.notes, n => n.Contains("根锚点") && n.Contains("随原船保留"));
            Assert.Contains(selection.notes, n => n.Contains("成环"));
            // 输入不被修改。
            Assert.Equal(new Vector3(1f, 0f, 0f), parts[0].localPosition);
            Assert.Equal("", parts[0].parentPartId);
        }

        [Fact]
        public void TryResolvePartSeed_ResolvesRootAnchorAndReportsMissingOrCycle()
        {
            var source = new CraftGridTransform(10, 10, 1);
            var parts = new List<PartPlacement>
            {
                new() { instanceId = "R1", defName = "R", localPosition = new Vector3(1f, 0f, 0f) },
                new() { instanceId = "C1", defName = "C", parentPartId = "R1" },
                new() { instanceId = "A", defName = "X", parentPartId = "B" },
                new() { instanceId = "B", defName = "X", parentPartId = "A" }
            };
            Assert.True(CraftSeparationCore.TryResolvePartSeed(parts, "C1", source, out DockCell seed, out string rootId, out string reason), reason);
            Assert.Equal("R1", rootId);
            Assert.Equal(new DockCell(10, 9), seed);

            Assert.False(CraftSeparationCore.TryResolvePartSeed(parts, "missing", source, out _, out _, out string missingReason));
            Assert.Contains("不在当前航天器", missingReason);

            Assert.False(CraftSeparationCore.TryResolvePartSeed(parts, "A", source, out _, out _, out string cycleReason));
            Assert.Contains("成环", cycleReason);
        }

        [Fact]
        public void Plan_MultipleSeedsSeparateMultipleStructures()
        {
            var owned = new List<DockCell>
            {
                new DockCell(0, 0), new DockCell(1, 0),
                new DockCell(5, 5), new DockCell(6, 5),
                new DockCell(20, 20), new DockCell(21, 20)
            };
            var request = new CraftSeparationRequest
            {
                craftId = 5, mapId = 3, mapWidth = 40, mapHeight = 40,
                source = new CraftGridTransform(20, 20, 0), ownedCells = owned,
                seedCells = { new DockCell(0, 0), new DockCell(5, 5) }
            };
            CraftSeparationPlan plan = CraftSeparationCore.Plan(request);

            Assert.True(plan.Success, string.Join("；", plan.failures.Select(f => f.message)));
            Assert.Equal(4, plan.scopeCells.Count);
            Assert.DoesNotContain(new DockCell(20, 20), plan.scopeCells);
            Assert.DoesNotContain(new DockCell(21, 20), plan.scopeCells);
            // 并集包围盒 x 0..6 (7) / z 0..5 (6) → 新图 15x14；offset (4,4)；新船 yaw 0、原点 (7,7)。
            Assert.Equal(7, plan.contentWidth);
            Assert.Equal(6, plan.contentHeight);
            Assert.Equal(15, plan.newMapWidth);
            Assert.Equal(14, plan.newMapHeight);
            Assert.Equal(4, plan.contentOffsetX);
            Assert.Equal(4, plan.contentOffsetZ);
            Assert.Equal(-4, plan.mapOffsetX);
            Assert.Equal(-4, plan.mapOffsetZ);
            Assert.Equal(7, plan.target.originX);
            Assert.Equal(7, plan.target.originZ);
            Assert.Equal(new[] { new DockCell(4, 4), new DockCell(5, 4), new DockCell(9, 9), new DockCell(10, 9) },
                plan.cells.Select(c => c.target).OrderBy(c => c.z).ThenBy(c => c.x).ToArray());
        }

        private static void AssertQuat(Quaternion expected, Quaternion actual)
        {
            float dot = expected.X * actual.X + expected.Y * actual.Y + expected.Z * actual.Z + expected.W * actual.W;
            Assert.True(MathF.Abs(MathF.Abs(dot) - 1f) < 1e-4f, $"四元数不一致：dot={dot} expected={expected} actual={actual}");
        }
    }
}
