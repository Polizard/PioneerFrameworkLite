using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridOccupancyTests
    {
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
            for (int i = 0; i < t.Cells.Count; i++)
            {
                t.Groups[0].Cells.Add(i);
            }
            return t;
        }

        private static GridBuilding Building(string id, int x, int y, int w, int h, int rot = 0)
        {
            return new GridBuilding
            {
                Id = id,
                Group = 0,
                AnchorX = x,
                AnchorY = y,
                Footprint = new GridFootprint { Width = w, Height = h, RotationQuarters = rot }
            };
        }

        [Fact]
        public void SingleCell_IsValid()
        {
            var t = Flat(3, 3);
            var list = new List<GridBuilding> { Building("a", 1, 1, 1, 1) };
            Assert.True(GridOccupancy.Validate(t, list, out string? e), e);
        }

        [Fact]
        public void TwoByOne_CoversTwoCells()
        {
            var cells = new List<GridCell>();
            Assert.True(GridOccupancy.TryGetCells(Building("a", 0, 0, 2, 1), cells, out _));
            Assert.Equal(2, cells.Count);
            Assert.Contains(cells, c => c.X == 0 && c.Y == 0);
            Assert.Contains(cells, c => c.X == 1 && c.Y == 0);
        }

        [Fact]
        public void RotationQuarters_SwapWidthAndHeight()
        {
            var fp = new GridFootprint { Width = 3, Height = 2, RotationQuarters = 1 };
            Assert.Equal(2, fp.EffectiveWidth);
            Assert.Equal(3, fp.EffectiveHeight);
            fp.RotationQuarters = 2;
            Assert.Equal(3, fp.EffectiveWidth);
            Assert.Equal(2, fp.EffectiveHeight);
        }

        [Fact]
        public void Overlap_IsRejected()
        {
            var t = Flat(4, 4);
            var list = new List<GridBuilding>
            {
                Building("a", 0, 0, 2, 2),
                Building("b", 1, 1, 2, 2)
            };
            Assert.False(GridOccupancy.Validate(t, list, out string? e));
            Assert.StartsWith("Overlap:", e);
        }

        [Fact]
        public void OutOfGroup_IsRejected()
        {
            var t = Flat(2, 2);
            var list = new List<GridBuilding> { Building("a", 1, 1, 2, 2) };
            Assert.False(GridOccupancy.Validate(t, list, out string? e));
            Assert.StartsWith("MissingCell:", e);
        }

        [Fact]
        public void ZeroFootprint_IsRejected()
        {
            var cells = new List<GridCell>();
            Assert.False(GridOccupancy.TryGetCells(Building("a", 0, 0, 0, 1), cells, out string? e));
            Assert.Equal("InvalidFootprint", e);
        }

        [Fact]
        public void DuplicateId_IsRejected()
        {
            var t = Flat(3, 3);
            var list = new List<GridBuilding>
            {
                Building("a", 0, 0, 1, 1),
                Building("a", 1, 1, 1, 1)
            };
            Assert.False(GridOccupancy.Validate(t, list, out string? e));
            Assert.Equal("DuplicateId:a", e);
        }

        [Fact]
        public void UnknownGroup_IsRejected()
        {
            var t = Flat(2, 2);
            var b = Building("a", 0, 0, 1, 1);
            b.Group = 7;
            Assert.False(GridOccupancy.Validate(t, new List<GridBuilding> { b }, out string? e));
            Assert.StartsWith("UnknownGroup:", e);
        }

        [Fact]
        public void AdjacentBuildings_DoNotOverlap()
        {
            var t = Flat(4, 4);
            var list = new List<GridBuilding>
            {
                Building("a", 0, 0, 2, 2),
                Building("b", 2, 0, 2, 2)
            };
            Assert.True(GridOccupancy.Validate(t, list, out string? e), e);
        }
    }
}
