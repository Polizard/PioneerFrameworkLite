using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridPlacementPlannerTests
    {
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
            Assert.True(t.Validate(out string? reason), reason);
            return t;
        }

        /// <summary>平面组：位置取组偏移，尺寸覆盖所有格子的包围盒。</summary>
        [Fact]
        public void PlanarGroupPlansAtOffsetWithBoundingSize()
        {
            GridTopology t = Flat(3, 2);
            var src = new PlanarFrameSource { CellSize = 1.0 };
            GridGroup g = t.Group(0)!;
            g.Offset = new DVector3(10, 0, 5);

            Assert.True(GridPlacementPlanner.TryPlan(t, g, src, 1.0, out List<GridPlacementPlan>? plan, out string? error), error);
            Assert.Single(plan!);
            Assert.Equal(10.0, plan![0].Position.x);
            Assert.Equal(5.0, plan[0]!.Position.z);
            Assert.Equal(6, plan[0]!.CellCount);
            // 3×2 格、格边 1：横向跨度 3（半径 1.5），纵向 2（半径 1）→ 直径取 2×1.5 = 3
            Assert.Equal(3.0, plan![0].SizeMeters);
        }

        /// <summary>组缩放必须同时放大尺寸（渲染端按 SizeMeters 统一缩放，格边才会跟着变大）。</summary>
        [Fact]
        public void GroupScaleEnlargesPlannedSize()
        {
            GridTopology t = Flat(2, 1);
            var src = new PlanarFrameSource { CellSize = 1.0 };
            GridGroup g = t.Group(0)!;
            g.Scale = 3.0;

            Assert.True(GridPlacementPlanner.TryPlan(t, g, src, 1.0, out List<GridPlacementPlan>? plan, out string? error), error);
            // 2 格宽，缩放 3：跨度 = 3，半径 = 1.5+0.5=2，直径 4；再乘缩放？位置已含缩放，尺寸按包围算。
            Assert.True(plan![0].SizeMeters >= 4.0);
        }

        /// <summary>圆柱组：组的旋转/偏移被保留，首格朝向进入规划结果。</summary>
        [Fact]
        public void CylinderGroupKeepsFirstCellRotation()
        {
            GridTopology t = Flat(4, 1);
            var src = new CylindricalFrameSource { Radius = 50.0, CellSize = 1.0, ArcStepDeg = 2.0 };
            GridGroup g = t.Group(0)!;

            Assert.True(GridPlacementPlanner.TryPlan(t, g, src, 1.0, out List<GridPlacementPlan>? plan, out string? error), error);
            Assert.Equal(4, plan![0]!.CellCount);
            // 首列在 0°，四元数应接近单位（w≈1）
            Assert.True(plan[0]!.Rotation.W > 0.9);
        }

        /// <summary>空组：返回稳定错误码，不产出空方案。</summary>
        [Fact]
        public void EmptyGroupIsRejected()
        {
            GridTopology t = Flat(1, 1);
            var g = new GridGroup { Id = 9 };
            var src = new PlanarFrameSource { CellSize = 1.0 };

            Assert.False(GridPlacementPlanner.TryPlan(t, g, src, 1.0, out _, out string? error));
            Assert.Equal("NoLeftCells", error);
        }

        /// <summary>缺帧：错误码透传，不产出半成品方案。</summary>
        [Fact]
        public void MissingFrameIsRejected()
        {
            GridTopology t = Flat(2, 1);
            var src = new ExplicitFrameSource();
            GridGroup g = t.Group(0)!;

            Assert.False(GridPlacementPlanner.TryPlan(t, g, src, 1.0, out List<GridPlacementPlan>? plan, out string? error));
            Assert.Equal("NoFrame:0,0", error);
            Assert.Null(plan);
        }

        /// <summary>同样的输入必须得到同样的方案（确定性）。</summary>
        [Fact]
        public void PlanIsDeterministic()
        {
            GridTopology t = Flat(4, 4);
            var src = new CylindricalFrameSource { Radius = 80.0, CellSize = 1.0, ArcStepDeg = 1.0 };
            GridGroup g = t.Group(0)!;

            Assert.True(GridPlacementPlanner.TryPlan(t, g, src, 1.0, out List<GridPlacementPlan>? a, out _));
            Assert.True(GridPlacementPlanner.TryPlan(t, g, src, 1.0, out List<GridPlacementPlan>? b, out _));

            Assert.Equal(a!.Count, b!.Count);
            Assert.Equal(a[0]!.SizeMeters, b[0]!.SizeMeters);
            Assert.Equal(a[0]!.Position.x, b[0]!.Position.x);
            Assert.Equal(a[0]!.Rotation.W, b[0]!.Rotation.W);
        }
    }
}
