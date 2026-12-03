using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>体素×Box（单网格版）：命中、空腔、远处、确定性。</summary>
    public class VoxelGridBoxQueryTests
    {
        private const int N = 8, NZ = 3;

        private static VoxelGrid Slab()
        {
            var cells = new bool[N * N * NZ];
            for (int i = 0; i < cells.Length; i++) cells[i] = true;
            return VoxelGrid.Build(cells, N, N, NZ);
        }

        private static readonly DVector3 Half = new(1, 1, 1);

        [Fact]
        public void BoxOnTopProducesContacts()
        {
            var g = Slab();
            var outp = new CollisionContactPoint[8];
            // 板顶面 z=3，Box 中心 z=3.5 → 压进 0.5 m
            int n = VoxelGridBoxQuery.Resolve(g, DVector3.zero, DQuaternion.identity,
                                              new DVector3(4, 4, 3.5), DQuaternion.identity, Half, outp);
            Assert.InRange(n, 1, 8);
            for (int i = 0; i < n; i++)
            {
                Assert.True(outp[i].Penetration > 0);
                var nr = outp[i].Normal;
                double len = Math.Sqrt(nr.x * nr.x + nr.y * nr.y + nr.z * nr.z);
                Assert.InRange(len, 0.999, 1.001);
            }
        }

        [Fact]
        public void BoxFarMisses()
        {
            var g = Slab();
            var outp = new CollisionContactPoint[8];
            int n = VoxelGridBoxQuery.Resolve(g, DVector3.zero, DQuaternion.identity,
                                              new DVector3(100, 100, 3.5), DQuaternion.identity, Half, outp);
            Assert.Equal(0, n);
        }

        [Fact]
        public void BoxAboveMisses()
        {
            var g = Slab();
            var outp = new CollisionContactPoint[8];
            // 板顶 z=3，Box 中心 z=5 → 底 z=4，无接触
            int n = VoxelGridBoxQuery.Resolve(g, DVector3.zero, DQuaternion.identity,
                                              new DVector3(4, 4, 5), DQuaternion.identity, Half, outp);
            Assert.Equal(0, n);
        }

        [Fact]
        public void Deterministic()
        {
            var g = Slab();
            var a = new CollisionContactPoint[8];
            var b = new CollisionContactPoint[8];
            int na = VoxelGridBoxQuery.Resolve(g, DVector3.zero, DQuaternion.identity,
                                               new DVector3(4, 4, 3.2), DQuaternion.identity, Half, a);
            int nb = VoxelGridBoxQuery.Resolve(g, DVector3.zero, DQuaternion.identity,
                                               new DVector3(4, 4, 3.2), DQuaternion.identity, Half, b);
            Assert.Equal(na, nb);
            for (int i = 0; i < na; i++) Assert.Equal(a[i].Penetration, b[i].Penetration, 12);
        }
    }
}
