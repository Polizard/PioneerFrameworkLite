using System.Collections.Generic;
using PioneerFramework;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **Map 体素第一刀**（2026-11-30）：层表、纯核心建块、增量置格、DDA、壳判定。
    /// 不依赖 Map 实例（headless）：地图绑定层由 `VoxelMapSource.TryBuild` / `MappartVoxelRegistry` 承担，
    /// 这里钉的是可纯测的判据。
    /// </summary>
    public class VoxelMapTests
    {
        // ── 1. 层表 ──

        [Fact]
        public void LayerTable_WallIs2To6_DefaultBuildingIs2To4()
        {
            var wall = new ThingDef { defName = "TestWall", building = new BuildingProperties { isWall = true } };
            VoxelMapSource.RangeFor(wall, out int wMin, out int wMax, out byte wTag);
            Assert.Equal(2, wMin);
            Assert.Equal(6, wMax);
            Assert.Equal(VoxelGrid.TagWall, wTag);

            var bench = new ThingDef { defName = "TestBench" };
            VoxelMapSource.RangeFor(bench, out int bMin, out int bMax, out byte bTag);
            Assert.Equal(2, bMin);
            Assert.Equal(4, bMax);
            Assert.Equal(VoxelGrid.TagEquipment, bTag);
        }

        [Fact]
        public void LayerMapping_PartYAndGridY()
        {
            Assert.Equal(-1, VoxelMapSource.PartYOf(1));   // 层1 = 件局部 [-1,0)
            Assert.Equal(0, VoxelMapSource.GridYOf(1));    // 网格 y=0（原点 y=-1）
            Assert.Equal(5, VoxelMapSource.PartYOf(7));
            Assert.Equal(6, VoxelMapSource.GridYOf(7));
            Assert.Equal(7, VoxelMapSource.LayerCount);
        }

        // ── 2. 纯核心建块 ──

        private static bool[] All(int n, bool value)
        {
            var a = new bool[n];
            for (int i = 0; i < n; i++) a[i] = value;
            return a;
        }

        [Fact]
        public void BuildCells_PlacesFloorBuildingAndRoofAtExpectedLayers()
        {
            const int w = 5, d = 5;
            var spans = new List<VoxelMapSource.BuildingSpan>
            {
                new(new CellRect(2, 2, 1, 1), 2, 4, VoxelGrid.TagEquipment),
            };

            Assert.True(VoxelMapSource.BuildCells(w, d, All(w * d, true), spans, All(w * d, true),
                out bool[] cells, out byte[] tags, out int solid));

            var grid = VoxelGrid.Build(cells, w, VoxelMapSource.LayerCount, d, tags);
            Assert.NotNull(grid);

            // 网格 y = 0 是层1 地板；y=1..3 是建筑层2..4；y=4 空；y=6 是层7 屋顶
            Assert.True(grid!.IsSolid(2, 0, 2));
            Assert.Equal(VoxelGrid.TagFloor, grid.TagAt(2, 0, 2));
            Assert.True(grid.IsSolid(2, 1, 2));
            Assert.True(grid.IsSolid(2, 3, 2));
            Assert.False(grid.IsSolid(2, 4, 2));
            Assert.True(grid.IsSolid(2, 6, 2));
            Assert.Equal(VoxelGrid.TagRoof, grid.TagAt(2, 6, 2));

            // 建筑只占它自己的格：旁边一格只有地板+屋顶
            Assert.True(grid.IsSolid(3, 0, 2));
            Assert.False(grid.IsSolid(3, 1, 2));
            Assert.True(grid.IsSolid(3, 6, 2));
        }

        [Fact]
        public void BuildCells_WallOccupiesFiveLayers()
        {
            const int w = 3, d = 3;
            var spans = new List<VoxelMapSource.BuildingSpan>
            {
                new(new CellRect(1, 1, 1, 1), 2, 6, VoxelGrid.TagWall),
            };
            Assert.True(VoxelMapSource.BuildCells(w, d, All(w * d, false), spans, null,
                out bool[] cells, out byte[] tags, out _));
            var grid = VoxelGrid.Build(cells, w, VoxelMapSource.LayerCount, d, tags)!;

            // 层2..6 → 网格 y=1..5
            for (int y = 1; y <= 5; y++) Assert.True(grid.IsSolid(1, y, 1));
            Assert.False(grid.IsSolid(1, 6, 1));   // 无屋顶
            Assert.False(grid.IsSolid(1, 0, 1));   // 无地板
        }

        [Fact]
        public void BuildCells_EmptyContent_IsRejected()
        {
            Assert.False(VoxelMapSource.BuildCells(3, 3, All(9, false),
                new List<VoxelMapSource.BuildingSpan>(), null, out _, out _, out int solid));
            Assert.Equal(0, solid);
        }

        [Fact]
        public void BuildCells_ClipsOutOfBoundsSpans()
        {
            const int w = 3, d = 3;
            var spans = new List<VoxelMapSource.BuildingSpan>
            {
                new(new CellRect(-2, -2, 4, 4), 2, 4, VoxelGrid.TagEquipment),
            };
            Assert.True(VoxelMapSource.BuildCells(w, d, All(w * d, true), spans, null,
                out bool[] cells, out byte[] tags, out _));
            var grid = VoxelGrid.Build(cells, w, VoxelMapSource.LayerCount, d, tags)!;
            // 越界部分被裁掉，地图内 (0,0) 有建筑层，地图外不会越界崩
            Assert.True(grid.IsSolid(0, 1, 0));
        }

        // ── 3. 增量置格 ──

        [Fact]
        public void ApplySpan_AddsAndRemovesWallLayersOnly()
        {
            const int w = 5, d = 5;
            Assert.True(VoxelMapSource.BuildCells(w, d, All(w * d, true),
                new List<VoxelMapSource.BuildingSpan>(), null,
                out bool[] cells, out byte[] tags, out _));
            var grid = VoxelGrid.Build(cells, w, VoxelMapSource.LayerCount, d, tags)!;

            VoxelMapSource.ApplySpan(grid, w, d, new CellRect(1, 1, 1, 1),
                2, 6, VoxelGrid.TagWall, true);
            for (int y = 1; y <= 5; y++) Assert.True(grid.IsSolid(1, y, 1));
            Assert.Equal(VoxelGrid.TagWall, grid.TagAt(1, 1, 1));
            Assert.True(grid.IsSolid(1, 0, 1));   // 地板不动

            VoxelMapSource.ApplySpan(grid, w, d, new CellRect(1, 1, 1, 1),
                2, 6, VoxelGrid.TagWall, false);
            for (int y = 1; y <= 5; y++) Assert.False(grid.IsSolid(1, y, 1));
            Assert.True(grid.IsSolid(1, 0, 1));   // 地板仍在
        }

        // ── 4. DDA ──

        private static VoxelGrid GridWithWallAt(int w, int h, int d, int x, int y, int z)
        {
            var cells = new bool[w * h * d];
            var tags = new byte[w * h * d];
            int idx = (z * h + y) * w + x;
            cells[idx] = true;
            tags[idx] = VoxelGrid.TagWall;
            return VoxelGrid.Build(cells, w, h, d, tags)!;
        }

        [Fact]
        public void Raycast_HitsFirstSolidCell_WithNormalizedT()
        {
            var grid = GridWithWallAt(5, 7, 5, 2, 2, 2);
            Assert.True(VoxelRaycast.TryFirstSolid(grid,
                new DVector3(0.5, 2.5, 2.5), new DVector3(4.5, 2.5, 2.5),
                out int x, out int y, out int z, out double t));
            Assert.Equal(2, x);
            Assert.Equal(2, y);
            Assert.Equal(2, z);
            Assert.Equal(0.375, t, 9);   // (2.0 − 0.5) / 4.0
        }

        [Fact]
        public void Raycast_StartInsideSolid_ReturnsZeroT()
        {
            var grid = GridWithWallAt(5, 7, 5, 2, 2, 2);
            Assert.True(VoxelRaycast.TryFirstSolid(grid,
                new DVector3(2.5, 2.5, 2.5), new DVector3(4.5, 2.5, 2.5),
                out int x, out int y, out int z, out double t));
            Assert.Equal((2, 2, 2), (x, y, z));
            Assert.Equal(0.0, t, 9);
        }

        [Fact]
        public void Raycast_EmptyLane_Misses()
        {
            var grid = GridWithWallAt(5, 7, 5, 2, 2, 2);
            Assert.False(VoxelRaycast.TryFirstSolid(grid,
                new DVector3(0.5, 6.5, 2.5), new DVector3(4.5, 6.5, 2.5),
                out _, out _, out _, out _));
        }

        [Fact]
        public void Raycast_StartsOutsideGrid_ClipsAndFindsCell()
        {
            var grid = GridWithWallAt(5, 7, 5, 2, 2, 2);
            Assert.True(VoxelRaycast.TryFirstSolid(grid,
                new DVector3(-2.0, 2.5, 2.5), new DVector3(4.5, 2.5, 2.5),
                out int x, out _, out _, out double t));
            Assert.Equal(2, x);
            Assert.Equal(4.0 / 6.5, t, 9);   // x=2.0 时 t=(2−(−2))/6.5
        }

        [Fact]
        public void Raycast_ZeroLength_ReturnsFalse()
        {
            var grid = GridWithWallAt(5, 7, 5, 2, 2, 2);
            Assert.False(VoxelRaycast.TryFirstSolid(grid,
                new DVector3(0.5, 0.5, 0.5), new DVector3(0.5, 0.5, 0.5),
                out _, out _, out _, out _));
        }

        // ── 5. 壳判定 ──

        [Fact]
        public void HasShell_AllEdgeCellsWall_IsTrue_AndOneGapIsFalse()
        {
            const int w = 4, d = 4;
            bool IsEdgeWall(IntVec3 c) => c.x == 0 || c.x == w - 1 || c.z == 0 || c.z == d - 1;
            Assert.True(VoxelMapSource.HasShell(w, d, IsEdgeWall));

            bool WithGap(IntVec3 c) => c.x == 2 && c.z == 0 ? false : IsEdgeWall(c);
            Assert.False(VoxelMapSource.HasShell(w, d, WithGap));
        }
    }
}
