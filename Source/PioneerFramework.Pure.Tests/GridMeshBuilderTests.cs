using System;
using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridMeshBuilderTests
    {
        private static void Near(double expected, double actual, double eps)
        {
            Assert.True(Math.Abs(expected - actual) <= eps,
                $"期望 {expected}，实际 {actual}（差 {Math.Abs(expected - actual)}）");
        }

        private static double Len(DVector3 v) => Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

        private static GridTopology Flat(int w, int h)
        {
            var t = new GridTopology();
            t.Groups.Add(new GridGroup { Id = 0 });
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    t.Cells.Add(new GridCell { X = x, Y = y, Group = 0 });
                }
            }
            // 建组：GridGroup.Cells 由 RebuildGroups 填充；不建组就直接渲染会得到 0 个格子
            Assert.True(t.Validate(out string? reason), reason);
            return t;
        }

        /// <summary>每个格子 4 顶点 / 6 索引 / 4 UV；n 格 = 4n 顶点。</summary>
        [Fact]
        public void QuadCountsMatchCellCount()
        {
            GridTopology t = Flat(3, 2);
            var src = new PlanarFrameSource { CellSize = 1.0 };

            Assert.True(GridMeshBuilder.TryBuild(t, t.Group(0)!, src, 1.0, 0.0,
                                                 out GridMeshData? mesh, out string? error), error);
            Assert.Equal(6 * 4, mesh!.Vertices.Count);
            Assert.Equal(6 * 6, mesh.Indices.Count);
            Assert.Equal(6 * 4, mesh.Uvs.Count);
            Assert.Equal(6 * 2, mesh.TriangleCount);
        }

        /// <summary>平面：所有顶点必须在同一平面（dot(n, v) 恒定）。</summary>
        [Fact]
        public void PlanarVerticesStayOnPlane()
        {
            GridTopology t = Flat(4, 4);
            var src = new PlanarFrameSource { CellSize = 2.0 };

            Assert.True(GridMeshBuilder.TryBuild(t, t.Group(0)!, src, 2.0, 0.0,
                                                 out GridMeshData? mesh, out string? error), error);
            foreach (DVector3 v in mesh!.Vertices)
            {
                Near(0.0, v.z, 1e-9);
            }
        }

        /// <summary>
        /// 圆柱：每个格子的“中心”落在半径 R 上；四角是弦偏移（沿切向直线），
        /// 所以角点半径略大，上界为 sqrt(R² + 半边²)。这是曲面离散化的预期行为。
        /// </summary>
        [Fact]
        public void CylinderCellCentersStayOnRadius()
        {
            GridTopology t = Flat(6, 2);
            var src = new CylindricalFrameSource { Radius = 90.0, CellSize = 1.0, ArcStepDeg = 2.0 };

            Assert.True(GridMeshBuilder.TryBuild(t, t.Group(0)!, src, 1.0, 0.0,
                                                 out GridMeshData? mesh, out string? error), error);

            double maxCorner = Math.Sqrt(90.0 * 90.0 + 0.5 * 0.5) + 1e-6;
            for (int q = 0; q < mesh!.Vertices.Count / 4; q++)
            {
                double cx = 0, cz = 0;
                for (int k = 0; k < 4; k++)
                {
                    cx += mesh.Vertices[q * 4 + k].x;
                    cz += mesh.Vertices[q * 4 + k].z;
                }
                Near(90.0, Math.Sqrt((cx / 4) * (cx / 4) + (cz / 4) * (cz / 4)), 1e-6);
            }
            foreach (DVector3 v in mesh.Vertices)
            {
                double r = Math.Sqrt(v.x * v.x + v.z * v.z);
                Assert.True(r <= maxCorner, "角点半径超出弦偏移上界：" + r);
            }
        }

        /// <summary>组缩放必须同时作用于格子中心与格边（整体放大，不发生变形）。</summary>
        [Fact]
        public void GroupScaleScalesCellSizeToo()
        {
            GridTopology t = Flat(1, 1);
            var src = new PlanarFrameSource { CellSize = 1.0 };
            GridGroup g = t.Group(0)!;
            g.Scale = 2.0;

            Assert.True(GridMeshBuilder.TryBuild(t, g, src, 1.0, 0.0,
                                                 out GridMeshData? mesh, out string? error), error);
            // 单格：顶点构成边长 = 2（格边 1 × 组缩放 2）的正方形
            DVector3 a = mesh!.Vertices[0];
            DVector3 b = mesh.Vertices[1];
            Near(2.0, Math.Sqrt(Math.Pow(a.x - b.x, 2) + Math.Pow(a.y - b.y, 2) + Math.Pow(a.z - b.z, 2)), 1e-9);
        }

        /// <summary>inset 收缩：格子变小但仍居中（centroid 不变）。</summary>
        [Fact]
        public void InsetShrinksAroundCenter()
        {
            GridTopology t = Flat(1, 1);
            var src = new PlanarFrameSource { CellSize = 1.0 };
            GridGroup g = t.Group(0)!;

            Assert.True(GridMeshBuilder.TryBuild(t, g, src, 1.0, 0.0, out GridMeshData? full, out _));
            Assert.True(GridMeshBuilder.TryBuild(t, g, src, 1.0, 0.2, out GridMeshData? shrunk, out _));

            DVector3 cFull = Centroid(full!);
            DVector3 cShrunk = Centroid(shrunk!);
            Near(cFull.x, cShrunk.x, 1e-9);
            Near(cFull.y, cShrunk.y, 1e-9);

            DVector3 aFull = full!.Vertices[0];
            DVector3 aShrunk = shrunk!.Vertices[0];
            double dFull = Len(aFull);
            double dShrunk = Len(aShrunk);
            Assert.True(dShrunk < dFull);
            Near(dFull * 0.8, dShrunk, 1e-9);
        }

        /// <summary>同样的输入必须产出逐字节相同的结果（确定性）。</summary>
        [Fact]
        public void BuildIsDeterministic()
        {
            GridTopology t = Flat(5, 5);
            var src = new CylindricalFrameSource { Radius = 70.0, CellSize = 1.0, ArcStepDeg = 1.0 };

            Assert.True(GridMeshBuilder.TryBuild(t, t.Group(0)!, src, 1.0, 0.0, out GridMeshData? a, out _));
            Assert.True(GridMeshBuilder.TryBuild(t, t.Group(0)!, src, 1.0, 0.0, out GridMeshData? b, out _));

            Assert.Equal(a!.Vertices.Count, b!.Vertices.Count);
            for (int i = 0; i < a.Vertices.Count; i++)
            {
                Assert.Equal(a.Vertices[i].x, b.Vertices[i].x);
                Assert.Equal(a.Vertices[i].y, b.Vertices[i].y);
                Assert.Equal(a.Vertices[i].z, b.Vertices[i].z);
            }
        }

        /// <summary>缺帧：返回稳定错误码，不产出半成品网格。</summary>
        [Fact]
        public void MissingFrameFailsWithoutPartialMesh()
        {
            GridTopology t = Flat(2, 1);
            var src = new ExplicitFrameSource();
            src.Set(0, 0, new DVector3(0, 0, 0), RotationData.Identity);

            Assert.False(GridMeshBuilder.TryBuild(t, t.Group(0)!, src, 1.0, 0.0,
                                                  out GridMeshData? mesh, out string? error));
            Assert.Equal("NoFrame:1,0", error);
            Assert.Null(mesh);
        }

        private static DVector3 Centroid(GridMeshData m)
        {
            double x = 0, y = 0, z = 0;
            foreach (DVector3 v in m.Vertices)
            {
                x += v.x;
                y += v.y;
                z += v.z;
            }
            int n = Math.Max(1, m.Vertices.Count);
            return new DVector3(x / n, y / n, z / n);
        }
    }
}
