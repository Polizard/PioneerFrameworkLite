using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridPayloadBuildingsTests
    {
        private static GridTopology Flat(int w, int h)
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

        [Fact]
        public void Buildings_RoundTrip()
        {
            GridTopology t = Flat(4, 4);
            var list = new List<GridBuilding>
            {
                new GridBuilding
                {
                    Id = "b1", DefName = "PF_Test", Group = 0, AnchorX = 1, AnchorY = 1,
                    Footprint = new GridFootprint { Width = 2, Height = 2, RotationQuarters = 1 }
                }
            };
            string json = GridPayloadCodec.Encode(t, list);
            Assert.True(GridPayloadCodec.TryDecode(json, out GridTopology? back,
                out List<GridBuilding>? buildings, out string? error), error);
            Assert.NotNull(back);
            Assert.Single(buildings!);
            GridBuilding b = buildings![0];
            Assert.Equal("b1", b.Id);
            Assert.Equal("PF_Test", b.DefName);
            Assert.Equal(1, b.AnchorX);
            Assert.Equal(1, b.AnchorY);
            Assert.Equal(2, b.Footprint.Width);
            Assert.Equal(2, b.Footprint.Height);
            Assert.Equal(1, b.Footprint.RotationQuarters);
        }

        [Fact]
        public void OldPayloadWithoutBuildings_DecodesAsEmpty()
        {
            GridTopology t = Flat(2, 2);
            string json = GridPayloadCodec.Encode(t);
            Assert.True(GridPayloadCodec.TryDecode(json, out GridTopology? back,
                out List<GridBuilding>? buildings, out string? error), error);
            Assert.NotNull(back);
            Assert.NotNull(buildings);
            Assert.Empty(buildings!);
        }

        [Fact]
        public void OverlappingBuildingsInPayload_AreRejected()
        {
            GridTopology t = Flat(4, 4);
            var list = new List<GridBuilding>
            {
                new GridBuilding { Id = "a", Group = 0, AnchorX = 0, AnchorY = 0,
                    Footprint = new GridFootprint { Width = 2, Height = 2 } },
                new GridBuilding { Id = "b", Group = 0, AnchorX = 1, AnchorY = 1,
                    Footprint = new GridFootprint { Width = 2, Height = 2 } }
            };
            string json = GridPayloadCodec.Encode(t, list);
            Assert.False(GridPayloadCodec.TryDecode(json, out _, out _, out string? error));
            Assert.StartsWith("Overlap:", error);
        }

        [Fact]
        public void BuildingOutsideGroup_IsRejected()
        {
            GridTopology t = Flat(2, 2);
            var list = new List<GridBuilding>
            {
                new GridBuilding { Id = "a", Group = 0, AnchorX = 1, AnchorY = 1,
                    Footprint = new GridFootprint { Width = 3, Height = 3 } }
            };
            string json = GridPayloadCodec.Encode(t, list);
            Assert.False(GridPayloadCodec.TryDecode(json, out _, out _, out string? error));
            Assert.StartsWith("MissingCell:", error);
        }
    }
}
