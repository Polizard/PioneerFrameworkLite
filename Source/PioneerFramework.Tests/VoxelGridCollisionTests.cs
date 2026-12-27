using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>单网格窄相：接线、上限、确定性与退化输入。</summary>
    public class VoxelGridCollisionTests
    {
        private const int N = 8, TN = 16, Buckets = 1, Delta = 250;

        private static VoxelGrid Slab()
        {
            var cells = new bool[N * N * 3];
            for (int i = 0; i < cells.Length; i++) cells[i] = true;
            return VoxelGrid.Build(cells, N, N, 3);
        }

        private static VoxelTableAsset IdentityTable()
        {
            int bucketBytes = TN * TN * TN / 8;
            int dirOff = VoxelTableAsset.HeaderSize;
            int bodyStart = dirOff + Buckets * 4;
            var data = new byte[bodyStart + Buckets * bucketBytes];

            data[0] = (byte)'C'; data[1] = (byte)'X'; data[2] = (byte)'T'; data[3] = (byte)'1';
            data[4] = VoxelTableAsset.FormatVersion;
            data[6] = (byte)(Buckets & 0xFF); data[7] = (byte)(Buckets >> 8);
            data[8] = TN; data[9] = TN; data[10] = TN;
            data[12] = (byte)Delta;
            for (int b = 0; b < Buckets; b++)
                BitConverter.GetBytes((uint)(b * bucketBytes)).CopyTo(data, dirOff + b * 4);

            for (int iz = 0; iz < TN; iz++)
                for (int iy = 0; iy < TN; iy++)
                    for (int ix = 0; ix < TN; ix++)
                    {
                        double tx = (ix + 0.5) * 0.25 - 2.0;
                        double ty = (iy + 0.5) * 0.25 - 2.0;
                        double tz = (iz + 0.5) * 0.25 - 2.0;
                        if (Math.Abs(tx) > 1.0 || Math.Abs(ty) > 1.0 || Math.Abs(tz) > 1.0) continue;
                        int bit = (iz * TN + iy) * TN + ix;
                        data[bodyStart + (bit >> 3)] |= (byte)(1 << (bit & 7));
                    }

            ulong h = Fnv(data, VoxelTableAsset.HeaderSize, data.Length - VoxelTableAsset.HeaderSize);
            BitConverter.GetBytes(h).CopyTo(data, 16);
            return VoxelTableAsset.TryLoad(data, out _);
        }

        private static ulong Fnv(byte[] d, int start, int len)
        {
            ulong h = 1469598103934665603UL;
            for (int i = start; i < start + len; i++) { h ^= d[i]; h *= 1099511628211UL; }
            return h;
        }

        [Fact]
        public void OverlappingSlabsProduceContacts()
        {
            var a = Slab();
            var b = Slab();
            var table = IdentityTable();
            Assert.NotNull(a); Assert.NotNull(b); Assert.NotNull(table);

            var outp = new CollisionContactPoint[8];
            int n = VoxelGridCollision.Resolve(a, new DVector3(0, 0, 0), DQuaternion.identity,
                                               b, new DVector3(0.5, 0, 0), DQuaternion.identity,
                                               table, outp);
            Assert.InRange(n, 1, 8);
            for (int i = 0; i < n; i++) Assert.True(outp[i].Penetration > 0);
        }

        [Fact]
        public void FarSlabsProduceNone()
        {
            var a = Slab();
            var b = Slab();
            var table = IdentityTable();
            var outp = new CollisionContactPoint[8];
            int n = VoxelGridCollision.Resolve(a, new DVector3(0, 0, 0), DQuaternion.identity,
                                               b, new DVector3(100, 0, 0), DQuaternion.identity,
                                               table, outp);
            Assert.Equal(0, n);
        }

        [Fact]
        public void Deterministic()
        {
            var a = Slab();
            var b = Slab();
            var table = IdentityTable();
            var p = new CollisionContactPoint[8];
            var q = new CollisionContactPoint[8];
            int n1 = VoxelGridCollision.Resolve(a, new DVector3(0, 0, 0), DQuaternion.identity,
                                                b, new DVector3(0.5, 0.5, 0), DQuaternion.identity, table, p);
            int n2 = VoxelGridCollision.Resolve(a, new DVector3(0, 0, 0), DQuaternion.identity,
                                                b, new DVector3(0.5, 0.5, 0), DQuaternion.identity, table, q);
            Assert.Equal(n1, n2);
            for (int i = 0; i < n1; i++) Assert.Equal(p[i].Penetration, q[i].Penetration, 12);
        }

        [Fact]
        public void RotatedSlabsStillProduceContacts()
        {
            // 回归：旋转情形下聚类键的尺寸算错时，接触会被静默丢弃（0 接触）
            var a = Slab();
            var b = Slab();
            var table = IdentityTable();
            Assert.NotNull(a); Assert.NotNull(b); Assert.NotNull(table);

            var rot = DQuaternion.AngleAxis(12.0 * Math.PI / 180.0, new DVector3(0, 0, 1));
            var outp = new CollisionContactPoint[8];
            int n = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                               b, new DVector3(7.5, 0.5, 0), rot,
                                               table, outp);
            Assert.InRange(n, 1, 8);
            for (int i = 0; i < n; i++) Assert.True(outp[i].Penetration > 0);
        }

        [Fact]
        public void PrunedNeighborSearchMatchesBruteForce()
        {
            // 剪枝（f > ε 时禁掉 −1 邻格）必须与"枚举全部 8 邻格"得到相同的最深接触
            var a = Slab();
            var b = Slab();
            var table = IdentityTable();
            Assert.NotNull(a); Assert.NotNull(b); Assert.NotNull(table);

            var pos = new DVector3(7.7, 0.3, 0.0);   // 分数偏移 0.7/0.3 → 触发 x 轴剪枝
            var outp = new CollisionContactPoint[8];
            int n = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                               b, pos, DQuaternion.identity, table, outp);
            Assert.InRange(n, 1, 8);

            // 暴力参照：对每个 A 表面格，**遍历 B 的每一个格**（不依赖任何候选规则）
            double best = 0;
            for (int z = 0; z < 3; z++)
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        if (!a.IsSolid(x, y, z) || !a.IsSurface(x, y, z)) continue;
                        double ax = x + 0.5, ay = y + 0.5, az = z + 0.5;

                        for (int cz = 0; cz < 3; cz++)
                            for (int cy = 0; cy < 8; cy++)
                                for (int cx = 0; cx < 8; cx++)
                                {
                                    if (!b.IsSolid(cx, cy, cz)) continue;

                                    double tx = ax - (cx + 0.5 + pos.x);
                                    double ty = ay - (cy + 0.5 + pos.y);
                                    double tz = az - (cz + 0.5 + pos.z);
                                    if (!table.TryLookupMeters(0, tx, ty, tz, out bool hit) || !hit) continue;

                                    double depth = 1.0 - Math.Max(Math.Abs(tx),
                                                   Math.Max(Math.Abs(ty), Math.Abs(tz)));
                                    if (depth > best) best = depth;
                                }
                    }

            Assert.True(best > 0);
            Assert.Equal(best, outp[0].Penetration, 9);
        }

        [Fact]
        public void NullInputsReturnZero()
        {
            var a = Slab();
            var table = IdentityTable();
            var outp = new CollisionContactPoint[8];
            Assert.Equal(0, VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                       null, DVector3.zero, DQuaternion.identity, table, outp));
            Assert.Equal(0, VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                       a, DVector3.zero, DQuaternion.identity, null, outp));
        }
    }
}
