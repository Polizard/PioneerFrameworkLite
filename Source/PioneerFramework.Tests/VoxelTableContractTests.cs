using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 表契约的三条不变量（2026-11-27）：
    ///   ① 域 ≥ 2×盒   ② 置位率 ∈ [5%,50%]   ③ FN = 0（对照 15 轴 OBB SAT）
    /// 这三条一旦红，说明"表被换成了别的对象"或"域取错了"。
    /// </summary>
    public class VoxelTableContractTests
    {
        private const int N = 16, Delta = 250;
        private const double Box = 1.0, Half = 0.5;

        [Fact]
        public void DomainMustBeFourTimesTheBox()
        {
            Assert.True(VoxelTableContract.ValidateGeometry(N, N, Delta, Box, out _));       // 域 4 m = 4×1 m
            Assert.False(VoxelTableContract.ValidateGeometry(8, 8, Delta, Box, out string err)); // 域 2 m = 2×1 m → 全 1
            Assert.Contains("domain", err);

            // 当初的错误：4 m 单元 + 域 8 m（=2×盒）→ 置位率 100%
            Assert.False(VoxelTableContract.ValidateGeometry(32, 32, Delta, 4.0, out _));
        }

        [Fact]
        public void OnesRatioWindow()
        {
            var ok = new bool[4096];
            int set = (int)(4096 * 0.26);
            for (int i = 0; i < set; i++) ok[i] = true;
            Assert.True(VoxelTableContract.OnesRatioInRange(VoxelTableContract.OnesRatio(ok)));

            var bad = new bool[4096];
            for (int i = 0; i < 4000; i++) bad[i] = true;
            Assert.False(VoxelTableContract.OnesRatioInRange(VoxelTableContract.OnesRatio(bad)));
        }

        [Fact]
        public void AssetRejectsDegenerateGeometry()
        {
            // nx=4 → 域 1 m，小于 2×盒 → 必须拒绝
            var data = BuildAsset(nx: 4, nz: 4, buckets: 2);
            Assert.Null(VoxelTableAsset.TryLoad(data, out string err));
            Assert.Contains("domain", err);
        }

        [Fact]
        public void BuiltTableKeepsInvariants()
        {
            // 5° 桶：建一张表，检查置位率与 FN
            double yaw = 5.0 * Math.PI / 180.0;
            double eps = Math.Sqrt(3) * (Half * Math.Sin(yaw) + Delta * 0.5 / 1000.0);
            var table = BuildTable(yaw, eps);

            double ratio = VoxelTableContract.OnesRatio(table);
            Assert.True(VoxelTableContract.OnesRatioInRange(ratio), $"置位率 {ratio:P1} 越界");

            var rnd = new Random(41);
            int fn = 0, tested = 0;
            for (int i = 0; i < 2000; i++)
            {
                double ang = rnd.NextDouble() * yaw;
                var m = Rot(ang);
                double[] t =
                {
                    (rnd.NextDouble() * 2 - 1) * 1.6,
                    (rnd.NextDouble() * 2 - 1) * 1.6,
                    (rnd.NextDouble() * 2 - 1) * 1.6,
                };
                int ix = (int)((t[0] + 2.0) / 0.25), iy = (int)((t[1] + 2.0) / 0.25), iz = (int)((t[2] + 2.0) / 0.25);
                if ((uint)ix >= N || (uint)iy >= N || (uint)iz >= N) continue;
                bool exact = Overlap(m, t);
                bool q = table[(iz * N + iy) * N + ix];
                tested++;
                if (exact && !q) fn++;
            }
            Assert.Equal(0, fn);
            Assert.True(tested > 500);
        }

        // ── 测试内自带的建表与 SAT（对照物 = 15 轴 OBB SAT）──

        private static double[,] Rot(double ang)
        {
            double c = Math.Cos(ang), s = Math.Sin(ang);
            return new double[,] { { c, -s, 0 }, { s, c, 0 }, { 0, 0, 1 } };
        }

        private static bool Overlap(double[,] m, double[] t)
        {
            double b0x = m[0, 0], b0y = m[1, 0], b1x = m[0, 1], b1y = m[1, 1], b2x = m[0, 2], b2y = m[1, 2];
            bool Test(double ax, double ay, double az)
            {
                double ra = Half * (Math.Abs(ax) + Math.Abs(ay) + Math.Abs(az));
                double rb = Half * (Math.Abs(b0x * ax + b0y * ay) + Math.Abs(b1x * ax + b1y * ay) + Math.Abs(b2x * ax + b2y * ay));
                return Math.Abs(t[0] * ax + t[1] * ay + t[2] * az) <= ra + rb;
            }
            if (!Test(1, 0, 0) || !Test(0, 1, 0) || !Test(0, 0, 1)) return false;
            if (!Test(b0x, b0y, 0) || !Test(b1x, b1y, 0)) return false;
            double cx = b0y, cy = -b0x;
            double len = Math.Sqrt(cx * cx + cy * cy);
            if (len > 1e-9 && !Test(cx / len, cy / len, 0)) return false;
            return true;
        }

        private static bool[] BuildTable(double yaw, double eps)
        {
            var tab = new bool[N * N * N];
            double c = Math.Cos(yaw), s = Math.Sin(yaw);
            double h = Half + eps;
            double ex = h * Math.Abs(c) + h * Math.Abs(s);
            double ey = h * Math.Abs(s) + h * Math.Abs(c);
            for (int iz = 0; iz < N; iz++)
                for (int iy = 0; iy < N; iy++)
                    for (int ix = 0; ix < N; ix++)
                    {
                        double tx = (ix + 0.5) * 0.25 - 2.0;
                        double ty = (iy + 0.5) * 0.25 - 2.0;
                        double tz = (iz + 0.5) * 0.25 - 2.0;
                        tab[(iz * N + iy) * N + ix] = Math.Abs(tx) <= Half + ex
                                                   && Math.Abs(ty) <= Half + ey
                                                   && Math.Abs(tz) <= Half + h;
                    }
            return tab;
        }

        private static byte[] BuildAsset(int nx, int nz, int buckets)
        {
            int bucketBytes = (nx * nx * nz + 7) / 8;
            int dirOff = VoxelTableAsset.HeaderSize;
            int bodyStart = dirOff + buckets * 4;
            var data = new byte[bodyStart + buckets * bucketBytes];
            data[0] = (byte)'C'; data[1] = (byte)'X'; data[2] = (byte)'T'; data[3] = (byte)'1';
            data[4] = VoxelTableAsset.FormatVersion;
            data[6] = (byte)(buckets & 0xFF); data[7] = (byte)(buckets >> 8);
            data[8] = (byte)nx; data[9] = (byte)nx; data[10] = (byte)nz;
            data[12] = (byte)(Delta & 0xFF); data[13] = (byte)(Delta >> 8);
            for (int b = 0; b < buckets; b++)
                BitConverter.GetBytes((uint)(b * bucketBytes)).CopyTo(data, dirOff + b * 4);
            ulong h = Fnv(data, VoxelTableAsset.HeaderSize, data.Length - VoxelTableAsset.HeaderSize);
            BitConverter.GetBytes(h).CopyTo(data, 16);
            return data;
        }

        private static ulong Fnv(byte[] d, int start, int len)
        {
            ulong h = 1469598103934665603UL;
            for (int i = start; i < start + len; i++) { h ^= d[i]; h *= 1099511628211UL; }
            return h;
        }
    }
}
