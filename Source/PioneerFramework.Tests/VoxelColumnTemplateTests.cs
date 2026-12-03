using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>Map→体素列模板（§8.4）：高度、tag、空列、整图构建。</summary>
    public class VoxelColumnTemplateTests
    {
        [Fact]
        public void HeightsAreFixedByTemplate()
        {
            Assert.Equal(6, VoxelColumnTemplate.TotalHeight);
            Assert.Equal(1, VoxelColumnTemplate.WallStart);
            Assert.Equal(5, VoxelColumnTemplate.RoofZ);
        }

        [Fact]
        public void FullColumnFillsFloorWallRoof()
        {
            var g = VoxelGrid.Build(new bool[1 * 1 * 6], 1, 1, 6);
            VoxelColumnTemplate.Fill(g, 0, 0, new VoxelColumnTemplate.Column(true, true, true));

            Assert.True(g.IsSolid(0, 0, 0));
            Assert.Equal(VoxelGrid.TagFloor, g.TagAt(0, 0, 0));

            for (int z = 1; z <= 4; z++)
            {
                Assert.True(g.IsSolid(0, 0, z));
                Assert.Equal(VoxelGrid.TagWall, g.TagAt(0, 0, z));
            }

            Assert.True(g.IsSolid(0, 0, 5));
            Assert.Equal(VoxelGrid.TagRoof, g.TagAt(0, 0, 5));
        }

        [Fact]
        public void EmptyColumnFillsNothing()
        {
            var g = VoxelGrid.Build(new bool[1 * 1 * 6], 1, 1, 6);
            VoxelColumnTemplate.Fill(g, 0, 0, new VoxelColumnTemplate.Column(false, false, false));
            Assert.Equal(0, g.SurfaceCount);
        }

        [Fact]
        public void WallWithoutRoofIsOpenTop()
        {
            var g = VoxelGrid.Build(new bool[1 * 1 * 6], 1, 1, 6);
            VoxelColumnTemplate.Fill(g, 0, 0, new VoxelColumnTemplate.Column(true, true, false));
            Assert.True(g.IsSolid(0, 0, 4));
            Assert.False(g.IsSolid(0, 0, 5));
        }

        [Fact]
        public void BuildFillsWholeGrid()
        {
            var cols = new VoxelColumnTemplate.Column[4 * 4];
            for (int i = 0; i < cols.Length; i++) cols[i] = new VoxelColumnTemplate.Column(true, i % 2 == 0, false);
            var g = VoxelColumnTemplate.Build(4, 4, cols);
            Assert.NotNull(g);
            Assert.Equal(4, g.Nx);
            Assert.Equal(6, g.Nz);
            Assert.True(g.IsSolid(0, 0, 1));    // i=0 是墙
            Assert.False(g.IsSolid(1, 0, 1));   // i=1 不是墙
        }
    }
}
