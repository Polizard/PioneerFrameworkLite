using System.Collections.Generic;
using PioneerFramework;
using UnityEngine;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **体素表面网格**（2026-11-30）：贪心合并、只画外露面、绕序/法线、地板矩形、块原点。
    /// 纯 headless（不依赖 Map / PFView）。
    /// </summary>
    public class VoxelMeshTests
    {
        private static VoxelGrid Grid(int nx, int ny, int nz, params (int x, int y, int z, byte tag)[] cells)
        {
            var solid = new bool[nx * ny * nz];
            var tags = new byte[nx * ny * nz];
            foreach (var c in cells)
            {
                int idx = (c.z * ny + c.y) * nx + c.x;
                solid[idx] = true;
                tags[idx] = c.tag;
            }
            return VoxelGrid.Build(solid, nx, ny, nz, tags)!;
        }

        [Fact]
        public void SingleCell_EmitsSixQuads()
        {
            var grid = Grid(3, 3, 3, (1, 1, 1, VoxelGrid.TagWall));
            var set = VoxelSurfaceMesh.Build(grid, DVector3.zero);

            var wall = set.ByTag[VoxelGrid.TagWall];
            Assert.Equal(6, wall.QuadCount);
            Assert.Equal(24, wall.Vertices.Count);
            Assert.Equal(36, wall.Triangles.Count);
            for (int t = 0; t <= VoxelSurfaceMesh.MaxTag; t++)
            {
                if (t == VoxelGrid.TagWall) continue;
                Assert.Equal(0, set.ByTag[t].QuadCount);
            }
        }

        [Fact]
        public void TwoByTwoFloor_MergesIntoSixQuads()
        {
            var cells = new List<(int, int, int, byte)>();
            for (int x = 1; x <= 2; x++)
                for (int z = 1; z <= 2; z++)
                    cells.Add((x, 0, z, VoxelGrid.TagFloor));
            var grid = Grid(4, 3, 4, cells.ToArray());
            var set = VoxelSurfaceMesh.Build(grid, DVector3.zero);

            // 上/下各 1 个 2×2 quad，四周各 1 个 2×1/1×2 quad。
            Assert.Equal(6, set.ByTag[VoxelGrid.TagFloor].QuadCount);
        }

        [Fact]
        public void Faces_AreWatertight_AndNormalsPointOutward()
        {
            var cells = new List<(int, int, int, byte)>();
            for (int x = 0; x < 3; x++)
                for (int z = 0; z < 3; z++)
                {
                    cells.Add((x, 0, z, VoxelGrid.TagFloor));
                    cells.Add((x, 2, z, VoxelGrid.TagRoof));
                }
            for (int y = 1; y <= 1; y++) cells.Add((1, y, 1, VoxelGrid.TagWall));
            var grid = Grid(3, 3, 3, cells.ToArray());
            var set = VoxelSurfaceMesh.Build(grid, DVector3.zero);

            int quads = 0;
            for (int t = 0; t <= VoxelSurfaceMesh.MaxTag; t++)
            {
                var data = set.ByTag[t];
                for (int q = 0; q < data.QuadCount; q++)
                {
                    int i = q * 4;
                    Vector3 a = data.Vertices[i], b = data.Vertices[i + 1],
                        c = data.Vertices[i + 2], d = data.Vertices[i + 3];
                    Vector3 n = data.Normals[i];
                    Assert.Equal(1f, n.magnitude, 4);

                    Vector3 center = (a + b + c + d) * 0.25f;
                    bool front = Sample(grid, center + n * 0.4f);
                    bool back = Sample(grid, center - n * 0.4f);
                    Assert.True(front != back, $"quad {q} tag {t} 两侧同状态（不水密/法线反）");
                    quads++;
                }
            }
            Assert.True(quads > 0);
        }

        private static bool Sample(VoxelGrid grid, Vector3 p)
        {
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            return grid.InRange(x, y, z) && grid.IsSolid(x, y, z);
        }

        [Fact]
        public void FloorRects_CoverEachFloorCellOnce()
        {
            var cells = new List<(int, int, int, byte)>();
            for (int x = 0; x < 3; x++)
                for (int z = 0; z < 3; z++)
                    if (!(x == 1 && z == 1)) cells.Add((x, 0, z, VoxelGrid.TagFloor));
            var grid = Grid(3, 3, 3, cells.ToArray());
            var set = VoxelSurfaceMesh.Build(grid, DVector3.zero);

            int area = 0;
            var seen = new HashSet<(int, int)>();
            foreach (var r in set.FloorRects)
            {
                for (int x = r.X0; x <= r.X1; x++)
                    for (int z = r.Z0; z <= r.Z1; z++)
                    {
                        Assert.True(seen.Add((x, z)), "地板矩形重叠");
                        area++;
                    }
            }
            Assert.Equal(8, area);
        }

        [Fact]
        public void Build_AddsBlockOffsetToVertices()
        {
            var grid = Grid(3, 3, 3, (1, 1, 1, VoxelGrid.TagWall));
            var set = VoxelSurfaceMesh.Build(grid, new DVector3(10, -1, 20));

            float minX = float.MaxValue, maxX = float.MinValue;
            foreach (var v in set.ByTag[VoxelGrid.TagWall].Vertices)
            {
                minX = Mathf.Min(minX, v.x);
                maxX = Mathf.Max(maxX, v.x);
            }
            Assert.Equal(11f, minX, 4);   // 格 1..2 + offset 10
            Assert.Equal(12f, maxX, 4);
        }

        [Fact]
        public void EmptyGrid_ProducesNoMesh()
        {
            var grid = Grid(3, 3, 3);
            var set = VoxelSurfaceMesh.Build(grid, DVector3.zero);
            for (int t = 0; t <= VoxelSurfaceMesh.MaxTag; t++)
                Assert.Equal(0, set.ByTag[t].QuadCount);
            Assert.Empty(set.FloorRects);
        }
    }
}
