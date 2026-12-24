using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridPayloadTests
    {
        private static GridTopology Sample()
        {
            var t = new GridTopology();
            t.Groups.Add(new GridGroup
            {
                Id = 0,
                Offset = new DVector3(1.5, -2.5, 5.0),
                Rotation = new RotationData(0, 0.70710678, 0, 0.70710678),
                Scale = 2.0,
                UiX = 12.0,
                UiY = -3.0,
                UiRotationDeg = 90.0,
                UiScale = 0.5
            });
            for (int y = 0; y < 3; y++)
            {
                t.Cells.Add(new GridCell { X = 0, Y = y, Group = 0, ArcDeg = 15.0 * y, Radius = 120.0 + y });
            }
            // 孤立格：自成一组
            t.Cells.Add(new GridCell { X = 4, Y = 0, Group = 1 });
            t.Groups.Add(new GridGroup { Id = 1 });
            return t;
        }

        [Fact]
        public void RoundTripPreservesCellsAndGroups()
        {
            GridTopology source = Sample();
            string json = GridPayloadCodec.Encode(source);

            Assert.True(GridPayloadCodec.TryDecode(json, out GridTopology? back, out string? error), error);
            Assert.NotNull(back);
            Assert.Equal(source.Cells.Count, back.Cells.Count);
            Assert.Equal(source.Groups.Count, back.Groups.Count);
            Assert.Equal(3, back!.Group(0)!.Cells.Count);
            Assert.Single(back.Group(1)!.Cells);
        }

        [Fact]
        public void GroupTransformsRoundTrip()
        {
            GridTopology source = Sample();
            string json = GridPayloadCodec.Encode(source);

            Assert.True(GridPayloadCodec.TryDecode(json, out GridTopology? back, out string? error), error);
            Assert.NotNull(back);
            Assert.NotNull(back);
            GridGroup? g = back!.Group(0);
            Assert.NotNull(g);
            Assert.Equal(-2.5, g!.Offset.y);
            Assert.Equal(5.0, g.Offset.z);
            Assert.Equal(0.70710678, g.Rotation.Y);
            Assert.Equal(2.0, g.Scale);
            Assert.Equal(12.0, g.UiX);
            Assert.Equal(90.0, g.UiRotationDeg);
            Assert.Equal(0.5, g.UiScale);
        }

        [Fact]
        public void DecodeRejectsDuplicateCells()
        {
            var payload = new GridPayload();
            payload.Groups.Add(new GridGroupDto { Id = 0 });
            payload.Cells.Add(new GridCellDto { X = 0, Y = 0, Group = 0 });
            payload.Cells.Add(new GridCellDto { X = 0, Y = 0, Group = 0 });
            string json = MegastructureCodec.Encode(payload);

            Assert.False(GridPayloadCodec.TryDecode(json, out _, out string? error));
            Assert.Equal("DuplicateCell:0,0", error);
        }

        [Fact]
        public void DecodeRejectsAdjacentCellsSplitAcrossGroups()
        {
            var payload = new GridPayload();
            payload.Groups.Add(new GridGroupDto { Id = 0 });
            payload.Groups.Add(new GridGroupDto { Id = 1 });
            payload.Cells.Add(new GridCellDto { X = 0, Y = 0, Group = 0 });
            payload.Cells.Add(new GridCellDto { X = 1, Y = 0, Group = 1 });
            string json = MegastructureCodec.Encode(payload);

            Assert.False(GridPayloadCodec.TryDecode(json, out _, out string? error));
            Assert.Equal("AdjacentSplit:0,0/1,0", error);
        }

        [Fact]
        public void DecodeRejectsUnsupportedVersion()
        {
            var payload = new GridPayload { Version = 99 };
            payload.Groups.Add(new GridGroupDto { Id = 0 });
            payload.Cells.Add(new GridCellDto { X = 0, Y = 0, Group = 0 });
            string json = MegastructureCodec.Encode(payload);

            Assert.False(GridPayloadCodec.TryDecode(json, out _, out string? error));
            Assert.Equal("UnsupportedPayloadVersion:99", error);
        }

        [Fact]
        public void DecodeRejectsCellPointingAtUnknownGroup()
        {
            var payload = new GridPayload();
            payload.Groups.Add(new GridGroupDto { Id = 0 });
            payload.Cells.Add(new GridCellDto { X = 0, Y = 0, Group = 5 });
            string json = MegastructureCodec.Encode(payload);

            Assert.False(GridPayloadCodec.TryDecode(json, out _, out string? error));
            Assert.Equal("CellGroupOutOfRange:0,0->5", error);
        }

        [Fact]
        public void DecodeRejectsEmptyPayload()
        {
            Assert.False(GridPayloadCodec.TryDecode("", out _, out string? error));
            Assert.Equal("EmptyPayload", error);
        }

        [Fact]
        public void DecodeRejectsMalformedJson()
        {
            Assert.False(GridPayloadCodec.TryDecode("{not json", out _, out string? error));
            Assert.Equal("MalformedPayload", error);
        }
    }
}
