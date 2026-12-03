using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>单网格体素体（§8.2）：表面提取、tag、增量、往返、hash。</summary>
    public class VoxelGridTests
    {
        private static bool[] Slab(int nx, int ny, int nz)
        {
            var a = new bool[nx * ny * nz];
            for (int i = 0; i < a.Length; i++) a[i] = true;
            return a;
        }

        [Fact]
        public void RejectsBadSizes()
        {
            Assert.Null(VoxelGrid.Build(null, 4, 4, 4));
            Assert.Null(VoxelGrid.Build(new bool[10], 4, 4, 4));
            Assert.Null(VoxelGrid.Build(new bool[64], 0, 4, 4));
        }

        [Fact]
        public void SurfaceOfSolidSlab()
        {
            // 8×8×3 实心：内部 = x,y ∈ [1,6]、z=1 → 36 格
            var g = VoxelGrid.Build(Slab(8, 8, 3), 8, 8, 3);
            Assert.NotNull(g);
            Assert.Equal(8 * 8 * 3, g.CellCount);
            Assert.Equal(8 * 8 * 3 - 36, g.SurfaceCount);
        }

        [Fact]
        public void TagsArePerCell()
        {
            int n = 4 * 4 * 4;
            var cells = Slab(4, 4, 4);
            var tags = new byte[n];
            for (int i = 0; i < n; i++) tags[i] = (byte)(i % 2 == 0 ? VoxelGrid.TagWall : VoxelGrid.TagFloor);
            var g = VoxelGrid.Build(cells, 4, 4, 4, tags);
            Assert.Equal(VoxelGrid.TagWall, g.TagAt(0, 0, 0));
            Assert.Equal(VoxelGrid.TagFloor, g.TagAt(1, 0, 0));
        }

        [Fact]
        public void IncrementalSetCellUpdatesSurface()
        {
            var g = VoxelGrid.Build(Slab(8, 8, 3), 8, 8, 3);
            Assert.False(g.IsSurface(3, 3, 1));   // 内部格
            g.SetCell(3, 3, 0, false);            // 打掉它下面的表面格
            Assert.False(g.IsSolid(3, 3, 0));
            Assert.Equal(VoxelGrid.TagEmpty, g.TagAt(3, 3, 0));
            Assert.True(g.IsSurface(3, 3, 1));    // 邻居暴露成新表面
        }

        [Fact]
        public void RoundTripPreservesGridAndHash()
        {
            var g = VoxelGrid.Build(Slab(8, 8, 3), 8, 8, 3);
            g.SetCell(1, 1, 1, false);
            var bytes = g.Write();
            var h = VoxelGrid.Read(bytes, out bool hashOk);
            Assert.True(hashOk);
            Assert.NotNull(h);
            Assert.Equal(g.Nx, h.Nx);
            Assert.Equal(g.SurfaceCount, h.SurfaceCount);
            for (int z = 0; z < g.Nz; z++)
                for (int y = 0; y < g.Ny; y++)
                    for (int x = 0; x < g.Nx; x++)
                    {
                        Assert.Equal(g.IsSolid(x, y, z), h.IsSolid(x, y, z));
                        Assert.Equal(g.TagAt(x, y, z), h.TagAt(x, y, z));
                    }
        }

        [Fact]
        public void CorruptByteFailsHash()
        {
            var bytes = VoxelGrid.Build(Slab(4, 4, 4), 4, 4, 4).Write();
            bytes[bytes.Length - 1] ^= 0xFF;
            VoxelGrid.Read(bytes, out bool hashOk);
            Assert.False(hashOk);
        }

        private static byte BruteMask(VoxelGrid g, int x, int y, int z)
        {
            int m = 0;
            for (int dz = -1; dz <= 0; dz++)
                for (int dy = -1; dy <= 0; dy++)
                    for (int dx = -1; dx <= 0; dx++)
                        if (g.IsSolid(x + dx, y + dy, z + dz))
                            m |= 1 << ((dx + 1) | ((dy + 1) << 1) | ((dz + 1) << 2));
            return (byte)m;
        }

        [Fact]
        public void NeighborhoodMaskMatchesBruteForce()
        {
            // 球形填充（非均匀，边界多）
            int n = 8;
            var cells = new bool[n * n * n];
            double c = (n - 1) / 2.0;
            for (int z = 0; z < n; z++)
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        double dx = x - c, dy = y - c, dz = z - c;
                        cells[(z * n + y) * n + x] = dx * dx + dy * dy + dz * dz <= 9.0;
                    }
            var g = VoxelGrid.Build(cells, n, n, n);
            Assert.NotNull(g);
            for (int z = 0; z < n; z++)
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                        Assert.Equal(BruteMask(g, x, y, z), g.NeighborhoodMask(x, y, z));
        }

        [Fact]
        public void IncrementalMaskEqualsFull()
        {
            var g = VoxelGrid.Build(Slab(8, 8, 3), 8, 8, 3);
            Assert.Equal(0, g.NeighborhoodMask(0, 0, 0) & 0);       // 触发首次构建

            g.SetCell(2, 2, 0, false);
            g.SetCell(5, 5, 2, false);
            g.SetCell(3, 3, 1, false);

            // 全量参照：同最终占用的一次性构建
            var cells = Slab(8, 8, 3);
            cells[(0 * 8 + 2) * 8 + 2] = false;
            cells[(2 * 8 + 5) * 8 + 5] = false;
            cells[(1 * 8 + 3) * 8 + 3] = false;
            var full = VoxelGrid.Build(cells, 8, 8, 3);

            for (int z = 0; z < 3; z++)
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                        Assert.Equal(full.NeighborhoodMask(x, y, z), g.NeighborhoodMask(x, y, z));
        }
    }
}
