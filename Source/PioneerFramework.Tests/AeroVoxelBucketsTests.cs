using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 2026-12-24 Phase2（Map/Mappart 气动）：`AeroVoxelBuckets` 暴露面 24 桶与 `VoxelGrid.CellChanged`
    /// 单格增量更新的正确性判据（整数桶逐位 == 全量重建）。
    /// </summary>
    public class AeroVoxelBucketsTests
    {
        private static VoxelGrid BuildGrid(int nx, int ny, int nz, Func<int, int, int, bool> solid)
        {
            var cells = new bool[nx * ny * nz];
            var tags = new byte[nx * ny * nz];
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                if (!solid(x, y, z)) continue;
                int idx = (z * ny + y) * nx + x;
                cells[idx] = true;
                tags[idx] = VoxelGrid.TagFloor;
            }
            return VoxelGrid.Build(cells, nx, ny, nz, tags)!;
        }

        private static void AssertBucketsEqual(AeroVoxelBuckets expect, AeroVoxelBuckets actual)
        {
            for (int i = 0; i < AeroVoxelBuckets.BucketCount; i++)
            {
                Assert.Equal(expect.Area[i], actual.Area[i]);
                Assert.Equal(expect.Hx[i], actual.Hx[i]);
                Assert.Equal(expect.Hy[i], actual.Hy[i]);
                Assert.Equal(expect.Hz[i], actual.Hz[i]);
            }
        }

        [Fact]
        public void Rebuild_SolidSlab_MatchesProjectedDrag_AndFaceCount()
        {
            const int nx = 4, ny = 7, nz = 4;
            var grid = BuildGrid(nx, ny, nz, (x, y, z) => x < 4 && y < 2 && z < 4);
            var buckets = new AeroVoxelBuckets();
            buckets.Rebuild(grid);
            // 4×2×4 实心盒：2·(x·y + x·z + y·z) = 2·(8+16+8) = 64 面。
            Assert.Equal(64, buckets.TotalFaces);

            Assert.True(GroupAeroTable.TryBuildFromFaces(null, buckets.Area, buckets.Hx, buckets.Hy, buckets.Hz,
                1.0, DVector3.zero, 1, out var table));
            Assert.Equal(0.35 * 4 * 2, table!.DragAlphaValue(6, 0), 9);    // 前向 x·y
            Assert.Equal(0.35 * 4 * 4, table.DragAlphaValue(12, 0), 9);    // 顶向 x·z
            Assert.Equal(0.35 * 2 * 4, table.DragBetaValue(5, 0), 9);      // 侧向 y·z
        }

        [Fact]
        public void CellChanged_IncrementalBuckets_MatchFullRebuild_AfterRandomToggles()
        {
            const int nx = 4, ny = 7, nz = 4;
            var grid = BuildGrid(nx, ny, nz, (x, y, z) => x < 4 && y < 2 && z < 4);
            var buckets = new AeroVoxelBuckets();
            buckets.Rebuild(grid);
            grid.CellChanged = (g, x, y, z, oldSolid, oldTag, newSolid, newTag) =>
                buckets.ApplyCellChange(g, x, y, z, oldSolid, oldTag, newSolid, newTag);

            var rng = new Random(20261224);
            byte[] tags = { VoxelGrid.TagFloor, VoxelGrid.TagWall, VoxelGrid.TagRoof, VoxelGrid.TagEquipment };
            for (int i = 0; i < 200; i++)
            {
                int x = rng.Next(0, nx);
                int y = rng.Next(0, ny);
                int z = rng.Next(0, nz);
                bool solid;
                byte tag;
                if (grid.IsSolid(x, y, z) && rng.Next(2) == 0)
                {
                    solid = true;   // 同格改 tag
                    tag = tags[rng.Next(tags.Length)];
                    if (tag == grid.TagAt(x, y, z)) tag = VoxelGrid.TagWall;
                }
                else
                {
                    solid = !grid.IsSolid(x, y, z);
                    tag = tags[rng.Next(tags.Length)];
                }
                grid.SetCell(x, y, z, solid, tag);
                if ((i & 7) == 7)
                {
                    var fresh = new AeroVoxelBuckets();
                    fresh.Rebuild(grid);
                    AssertBucketsEqual(fresh, buckets);
                }
            }
            var finalFresh = new AeroVoxelBuckets();
            finalFresh.Rebuild(grid);
            AssertBucketsEqual(finalFresh, buckets);
        }

        [Fact]
        public void CellChanged_TagChange_UpdatesBucketTag()
        {
            const int nx = 2, ny = 7, nz = 2;
            var grid = BuildGrid(nx, ny, nz, (x, y, z) => y == 0);
            var buckets = new AeroVoxelBuckets();
            buckets.Rebuild(grid);   // 全 TagFloor
            grid.CellChanged = (g, x, y, z, oldSolid, oldTag, newSolid, newTag) =>
                buckets.ApplyCellChange(g, x, y, z, oldSolid, oldTag, newSolid, newTag);
            int floorBuckets = 0, wallBuckets = 0;
            for (int i = 0; i < 24; i++) floorBuckets += buckets.Area[i];

            grid.SetCell(0, 0, 0, true, VoxelGrid.TagWall);   // 同格改 tag
            var fresh = new AeroVoxelBuckets();
            fresh.Rebuild(grid);
            AssertBucketsEqual(fresh, buckets);
            // 改动格 4 个侧/底暴露面从 tag0 桶迁到 tag1 桶（顶面相邻格仍实心不暴露，+/- 侧各 1、底 1 = 3 面? 2×2 地板单层：
            // (0,0,0) 顶邻(0,1,0)空⇒顶也暴露；4 邻：x1 实心不暴露、x- 外空暴露、z1 实心不暴露、z- 外空暴露、y- 外空暴露、y+ 空暴露 ⇒ 4 面。
            int wallArea = 0;
            for (int i = 6; i < 12; i++) wallArea += buckets.Area[i];
            Assert.Equal(4, wallArea);
            Assert.True(floorBuckets > 0);
        }
    }
}
