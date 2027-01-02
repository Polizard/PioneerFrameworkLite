using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>VoxelPart：质量/质心/惯量，以及**增量 == 全量**的对拍。</summary>
    public class VoxelPartTests
    {
        private static VoxelGrid Slab(int nx, int ny, int nz, bool skipOne = false)
        {
            var cells = new bool[nx * ny * nz];
            for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        if (skipOne && x == 0 && y == 0 && z == 0) continue;
                        cells[(z * ny + y) * nx + x] = true;
                    }
            return VoxelGrid.Build(cells, nx, ny, nz);
        }

        [Fact]
        public void MassAndComOfSlab()
        {
            var p = VoxelPart.FromGrid(Slab(8, 8, 3));
            Assert.Equal(8 * 8 * 3, p.Mass, 9);
            var c = p.CenterOfMass;
            Assert.Equal(4.0, c.x, 9);
            Assert.Equal(4.0, c.y, 9);
            Assert.Equal(1.5, c.z, 9);
        }

        [Fact]
        public void InertiaOfSlabMatchesBoxFormula()
        {
            var p = VoxelPart.FromGrid(Slab(8, 8, 3));
            var i = p.InertiaAboutCom();
            // Ixx = m(D²+H²)/12、Iyy 同、Izz = m(W²+D²)/12
            Assert.Equal(192 * (64 + 9) / 12.0, i[0], 6);
            Assert.Equal(192 * (64 + 9) / 12.0, i[4], 6);
            Assert.Equal(192 * (64 + 64) / 12.0, i[8], 6);
            Assert.Equal(0.0, i[1], 9);
            Assert.Equal(0.0, i[2], 9);
            Assert.Equal(0.0, i[5], 9);
        }

        [Fact]
        public void IncrementalEqualsFull()
        {
            // 增量：整板扣一格
            var inc = VoxelPart.FromGrid(Slab(8, 8, 3));
            inc.RemoveCell(0, 0, 0);

            // 全量：直接从缺那格的网格重建
            var full = VoxelPart.FromGrid(Slab(8, 8, 3, skipOne: true));

            Assert.Equal(full.Mass, inc.Mass, 9);
            var a = inc.CenterOfMass;
            var b = full.CenterOfMass;
            Assert.Equal(b.x, a.x, 9);
            Assert.Equal(b.y, a.y, 9);
            Assert.Equal(b.z, a.z, 9);

            var ia = inc.InertiaAboutCom();
            var ib = full.InertiaAboutCom();
            for (int k = 0; k < 9; k++) Assert.Equal(ib[k], ia[k], 9);
        }

        [Fact]
        public void AddThenRemoveRestoresOriginal()
        {
            var p = VoxelPart.FromGrid(Slab(8, 8, 3));
            double m0 = p.Mass;
            var c0 = p.CenterOfMass;
            var i0 = p.InertiaAboutCom();

            p.RemoveCell(3, 4, 1);
            p.AddCell(3, 4, 1, VoxelGrid.TagWall);

            Assert.Equal(m0, p.Mass, 9);
            var c1 = p.CenterOfMass;
            Assert.Equal(c0.x, c1.x, 9);
            Assert.Equal(c0.y, c1.y, 9);
            Assert.Equal(c0.z, c1.z, 9);
            var i1 = p.InertiaAboutCom();
            for (int k = 0; k < 9; k++) Assert.Equal(i0[k], i1[k], 9);
        }

        [Fact]
        public void PrincipalMomentsOfSlabHaveTwoEqual()
        {
            var p = VoxelPart.FromGrid(Slab(8, 8, 3));
            p.Principal(out double p1, out double p2, out double p3, out _);
            Assert.Equal(p1, p2, 6);            // 对称板：两个相等
            Assert.True(p3 > p2);
        }

        [Fact]
        public void NonCubicHasThreeDistinctMoments()
        {
            var p = VoxelPart.FromGrid(Slab(8, 5, 3));
            p.Principal(out double p1, out double p2, out double p3, out _);
            Assert.True(p1 < p2 - 1e-6);
            Assert.True(p2 < p3 - 1e-6);
        }

        [Fact]
        public void RemoveMissingCellIsNoOp()
        {
            var p = VoxelPart.FromGrid(Slab(4, 4, 2));
            double m0 = p.Mass;
            p.RemoveCell(0, 0, 0);
            p.RemoveCell(0, 0, 0);   // 第二次应无效
            Assert.Equal(m0 - 1, p.Mass, 9);
        }

        [Fact]
        public void BytesRoundTripRestoresMassProperties()
        {
            var p = VoxelPart.FromGrid(Slab(8, 8, 3), density: 2.5f, weldGroup: 7);
            p.RemoveCell(1, 1, 1);

            var bytes = p.ToBytes();
            Assert.NotNull(bytes);

            var q = VoxelPart.FromBytes(bytes, out bool ok);
            Assert.True(ok);
            Assert.NotNull(q);
            Assert.Equal(7, q.WeldGroup);
            Assert.Equal(2.5f, q.Density);
            Assert.Equal(p.Mass, q.Mass, 9);

            var a = p.CenterOfMass; var b = q.CenterOfMass;
            Assert.Equal(a.x, b.x, 9); Assert.Equal(a.y, b.y, 9); Assert.Equal(a.z, b.z, 9);

            var ia = p.InertiaAboutCom(); var ib = q.InertiaAboutCom();
            for (int k = 0; k < 9; k++) Assert.Equal(ia[k], ib[k], 9);
        }

        [Fact]
        public void CorruptBytesFailHash()
        {
            var p = VoxelPart.FromGrid(Slab(4, 4, 2));
            var bytes = p.ToBytes();
            bytes[bytes.Length - 1] ^= 0xFF;
            VoxelPart.FromBytes(bytes, out bool ok);
            Assert.False(ok);
        }

        [Fact]
        public void ContributionComposesToSameTensor()
        {
            var p = VoxelPart.FromGrid(Slab(8, 8, 3));
            p.Principal(out double q1, out double q2, out double q3, out _);

            var r = InertiaTensor.Compose(new[] { p.ToContribution(DVector3.zero) });
            Assert.True(r.HasData);
            Assert.Equal(p.Mass, r.mass, 9);
            Assert.Equal(p.CenterOfMass.x, r.comX, 9);
            Assert.Equal(p.CenterOfMass.y, r.comY, 9);
            Assert.Equal(p.CenterOfMass.z, r.comZ, 9);

            // Compose 给降序 p1≥p2≥p3；我们给升序
            Assert.Equal(q3, r.p1, 6);
            Assert.Equal(q2, r.p2, 6);
            Assert.Equal(q1, r.p3, 6);
        }

        [Fact]
        public void TwoPartsComposeWithParallelAxis()
        {
            var a = VoxelPart.FromGrid(Slab(4, 4, 2));
            var b = VoxelPart.FromGrid(Slab(4, 4, 2));
            var r = InertiaTensor.Compose(new[]
            {
                a.ToContribution(new DVector3(0, 0, 0)),
                b.ToContribution(new DVector3(10, 0, 0)),
            });
            Assert.True(r.HasData);
            Assert.Equal(64.0, r.mass, 9);                 // 32 + 32
            Assert.Equal(7.0, r.comX, 9);                  // (2 + 12) / 2
            // 两件分开后，绕 z 的主惯量应显著大于单件
            Assert.True(r.p1 > 100);
        }
    }
}
