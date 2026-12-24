using System;
using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridBuildingPlacementTests
    {
        private static GridTopology Flat(int w, int h, IGridFrameSource source)
        {
            var t = new GridTopology();
            t.Groups.Add(new GridGroup { Id = 0 });
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    t.Groups[0].Cells.Add(t.Cells.Count);
                    t.Cells.Add(new GridCell { X = x, Y = y, Group = 0 });
                }
            }
            return t;
        }

        private static GridBuilding Building(int x, int y, int w, int h, int rot)
        {
            return new GridBuilding
            {
                Id = "b",
                Group = 0,
                AnchorX = x,
                AnchorY = y,
                Footprint = new GridFootprint { Width = w, Height = h, RotationQuarters = rot }
            };
        }

        [Fact]
        public void TwoByTwo_ResolvesFourCells_AndAnchorPose()
        {
            var source = new PlanarFrameSource { CellSize = 2.0 };
            GridTopology t = Flat(4, 4, source);
            GridGroup g = t.Group(0)!;
            Assert.True(GridBuildingPlacement.TryResolve(t, g, source, Building(1, 1, 2, 2, 0),
                out List<GridCell> cells, out DVector3 pos, out RotationData rot, out string? error), error);
            Assert.Equal(4, cells.Count);
            Assert.Equal(2.0, pos.x, 6);
            Assert.Equal(2.0, pos.y, 6);
            Assert.Equal(0.0, pos.z, 6);
            // 未旋转：局部 X 仍指向 +X
            DVector3 ax = rot.Rotate(new DVector3(1, 0, 0));
            Assert.Equal(1.0, ax.x, 6);
            Assert.Equal(0.0, ax.y, 6);
            Assert.Equal(0.0, ax.z, 6);
        }

        [Fact]
        public void QuarterTurn_RotatesLocalXToY()
        {
            var source = new PlanarFrameSource { CellSize = 1.0 };
            GridTopology t = Flat(4, 4, source);
            GridGroup g = t.Group(0)!;
            Assert.True(GridBuildingPlacement.TryResolve(t, g, source, Building(0, 0, 1, 2, 1),
                out List<GridCell> cells, out _, out RotationData rot, out string? error), error);
            Assert.Equal(2, cells.Count);
            DVector3 ax = rot.Rotate(new DVector3(1, 0, 0));
            Assert.Equal(0.0, ax.x, 6);
            Assert.Equal(1.0, ax.y, 6);
        }

        [Fact]
        public void MissingAnchor_IsRejected()
        {
            var source = new PlanarFrameSource();
            GridTopology t = Flat(2, 2, source);
            GridGroup g = t.Group(0)!;
            Assert.False(GridBuildingPlacement.TryResolve(t, g, source, Building(9, 9, 1, 1, 0),
                out _, out _, out _, out string? error));
            Assert.StartsWith("MissingCell:", error);
        }

        [Fact]
        public void RotatedFootprint_EffectiveCellsSwap()
        {
            var source = new PlanarFrameSource();
            GridTopology t = Flat(5, 5, source);
            GridGroup g = t.Group(0)!;
            // 3 宽 1 高，旋转 90° 后占 1 宽 3 高
            Assert.True(GridBuildingPlacement.TryResolve(t, g, source, Building(0, 0, 3, 1, 1),
                out List<GridCell> cells, out _, out _, out string? error), error);
            Assert.Equal(3, cells.Count);
            Assert.Contains(cells, c => c.X == 0 && c.Y == 2);
            Assert.DoesNotContain(cells, c => c.X == 2 && c.Y == 0);
        }
    }
}
