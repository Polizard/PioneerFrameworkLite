using System;
using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridPlacementTests
    {
        private const double Eps = 1e-9;

        private static double Len(DVector3 v) => Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

        private static double Distance(DVector3 a, DVector3 b) => Len(new DVector3(a.x - b.x, a.y - b.y, a.z - b.z));

        private static void Near(double expected, double actual, double eps = 1e-6)
        {
            Assert.True(Math.Abs(expected - actual) <= eps,
                $"期望 {expected}，实际 {actual}（差 {Math.Abs(expected - actual)}）");
        }

        private static GridTopology Flat(int w, int h, int group = 0)
        {
            var t = new GridTopology();
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    t.Cells.Add(new GridCell { X = x, Y = y, Group = group });
                }
            }
            t.Groups.Add(new GridGroup { Id = group });
            return t;
        }

        private static DVector3 Place(GridTopology t, GridGroup g, GridCell c, IGridFrameSource src)
        {
            Assert.True(GridPlacement.TryResolve(t, g, c, src, out DVector3 p, out RotationData r, out string? error), error);
            return p;
        }

        /// <summary>平面：相邻格子距离恒等于格距（刚性、无拉伸）。</summary>
        [Fact]
        public void PlanarLatticeIsRigidAndUniform()
        {
            GridTopology t = Flat(2, 2);
            var src = new PlanarFrameSource { CellSize = 4.0 };
            GridGroup g = t.Group(0)!;

            DVector3 p00 = Place(t, g, t.Cells[0], src);
            DVector3 p10 = Place(t, g, t.Cells[1], src);
            DVector3 p01 = Place(t, g, t.Cells[2], src);

            Near(4.0, Distance(p00, p10));
            Near(4.0, Distance(p00, p01));
        }

        /// <summary>平面：组的偏移/旋转/缩放必须按“先缩放、再旋转、最后平移”叠加。</summary>
        [Fact]
        public void PlanarComposesGroupTransform()
        {
            GridTopology t = Flat(2, 1);
            var src = new PlanarFrameSource { CellSize = 1.0 };
            GridGroup g = t.Group(0)!;
            g.Offset = new DVector3(10, 0, 0);
            g.Rotation = RotationData.AxisAngle(new DVector3(0, 1, 0), Math.PI / 2); // 绕 Y 转 90°
            g.Scale = 2.0;

            DVector3 p = Place(t, g, t.Cells[1], src);   // 局部 (1,0,0) → 缩放 (2,0,0) → 旋转 (0,0,-2) → +偏移
            Near(10.0, p.x);
            Near(0.0, p.y);
            Near(-2.0, p.z);
        }

        /// <summary>圆柱面：所有格子的水平半径都等于 R，纵向偏移等于 行 × 格距。</summary>
        [Fact]
        public void CylinderCellsLieOnRadius()
        {
            GridTopology t = Flat(6, 3);
            var src = new CylindricalFrameSource { Radius = 120.0, CellSize = 2.0, ArcStepDeg = 1.5 };
            GridGroup g = t.Group(0)!;

            foreach (GridCell c in t.Cells)
            {
                DVector3 p = Place(t, g, c, src);
                Near(120.0, Math.Sqrt(p.x * p.x + p.z * p.z), 1e-6);
                Near(c.Y * 2.0, p.y);
            }
        }

        /// <summary>圆柱面：相邻两列的夹角等于角步长。</summary>
        [Fact]
        public void CylinderNeighbourAnglesMatchStep()
        {
            GridTopology t = Flat(3, 1);
            var src = new CylindricalFrameSource { Radius = 50.0, ArcStepDeg = 2.0, OriginArcDeg = 10.0 };
            GridGroup g = t.Group(0)!;

            DVector3 p0 = Place(t, g, t.Cells[0], src);
            DVector3 p1 = Place(t, g, t.Cells[1], src);
            double a0 = Math.Atan2(p0.x, p0.z) * 180.0 / Math.PI;
            double a1 = Math.Atan2(p1.x, p1.z) * 180.0 / Math.PI;

            Near(2.0, a1 - a0, 1e-6);
            Near(10.0, a0, 1e-6);
        }

        /// <summary>圆柱面：每列的“上”方向等于该点的径向外法线（曲率由朝向表达，不是靠歪格子）。</summary>
        [Fact]
        public void CylinderRotationMapsUpToRadial()
        {
            GridTopology t = Flat(5, 1);
            var src = new CylindricalFrameSource { Radius = 80.0, ArcStepDeg = 3.0 };
            GridGroup g = t.Group(0)!;

            foreach (GridCell c in t.Cells)
            {
                Assert.True(GridPlacement.TryResolve(t, g, c, src, out DVector3 p, out RotationData r, out _));
                DVector3 up = r.Rotate(new DVector3(0, 0, 1));
                DVector3 radial = new DVector3(p.x, 0, p.z);
                Near(radial.x / Len(radial), up.x, 1e-6);
                Near(radial.z / Len(radial), up.z, 1e-6);
            }
        }

        /// <summary>球面：所有格子到球心距离等于 R，“上”方向等于径向。</summary>
        [Fact]
        public void SphericalCellsLieOnRadius()
        {
            GridTopology t = Flat(4, 4);
            var src = new SphericalFrameSource
            {
                Radius = 200.0,
                LongitudeStepDeg = 1.0,
                LatitudeStepDeg = 1.0
            };
            GridGroup g = t.Group(0)!;

            foreach (GridCell c in t.Cells)
            {
                Assert.True(GridPlacement.TryResolve(t, g, c, src, out DVector3 p, out RotationData r, out _));
                Near(200.0, Len(p), 1e-6);
                DVector3 up = r.Rotate(new DVector3(0, 0, 1));
                Near(p.x / Len(p), up.x, 1e-6);
                Near(p.z / Len(p), up.z, 1e-6);
            }
        }

        /// <summary>显式表：任意曲面可以逐格给帧，解析结果必须逐位一致。</summary>
        [Fact]
        public void ExplicitSourceReturnsExactFrames()
        {
            GridTopology t = Flat(2, 1);
            var src = new ExplicitFrameSource();
            var a = new DVector3(1, 2, 3);
            var b = new DVector3(-4, 5, 6);
            src.Set(0, 0, a, RotationData.AxisAngle(new DVector3(0, 0, 1), 0.5));
            src.Set(1, 0, b, RotationData.Identity);
            GridGroup g = t.Group(0)!;

            DVector3 p0 = Place(t, g, t.Cells[0], src);
            DVector3 p1 = Place(t, g, t.Cells[1], src);
            Near(a.x, p0.x);
            Near(b.y, p1.y);
        }

        /// <summary>显式表缺帧：返回稳定错误码，不抛异常。</summary>
        [Fact]
        public void ExplicitSourceMissingFrameReturnsError()
        {
            GridTopology t = Flat(2, 1);
            var src = new ExplicitFrameSource();
            GridGroup g = t.Group(0)!;

            Assert.False(GridPlacement.TryResolve(t, g, t.Cells[1], src, out _, out _, out string? error));
            Assert.Equal("NoFrame:1,0", error);
        }

        /// <summary>组缩放必须整体作用于格子间距（不允许组内各自缩放）。</summary>
        [Fact]
        public void GroupScaleAppliesUniformly()
        {
            GridTopology t = Flat(2, 1);
            var src = new PlanarFrameSource { CellSize = 1.0 };
            GridGroup g = t.Group(0)!;
            g.Scale = 3.0;

            DVector3 p0 = Place(t, g, t.Cells[0], src);
            DVector3 p1 = Place(t, g, t.Cells[1], src);
            Near(3.0, Distance(p0, p1));
        }

        /// <summary>极端输入不产生 NaN/Inf（大半径 + 微格距 + 大角度）。</summary>
        [Fact]
        public void ExtremeInputsStayFinite()
        {
            GridTopology t = Flat(3, 2);
            var src = new SphericalFrameSource
            {
                Radius = 1e9,
                LongitudeStepDeg = 1e6,
                LatitudeStepDeg = 1e6
            };
            GridGroup g = t.Group(0)!;
            g.Scale = 1e-6;

            foreach (GridCell c in t.Cells)
            {
                Assert.True(GridPlacement.TryResolve(t, g, c, src, out DVector3 p, out RotationData r, out _));
                Assert.False(double.IsNaN(p.x) || double.IsNaN(p.y) || double.IsNaN(p.z));
                Assert.False(double.IsInfinity(p.x) || double.IsInfinity(p.y) || double.IsInfinity(p.z));
                Assert.False(double.IsNaN(r.X) || double.IsNaN(r.W));
            }
        }
    }
}
