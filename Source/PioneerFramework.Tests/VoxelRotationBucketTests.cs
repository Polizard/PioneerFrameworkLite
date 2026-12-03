using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>旋转桶规范化（P3.3 前置）：对称不变性、近单位、桶数上限、确定性。</summary>
    public class VoxelRotationBucketTests
    {
        private static double[,] Mul(int[] s, double[,] r)
        {
            var d = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    d[i, j] = s[i * 3] * r[0, j] + s[i * 3 + 1] * r[1, j] + s[i * 3 + 2] * r[2, j];
            return d;
        }

        private static double[,] Mul(double[,] a, int[] s)
        {
            var d = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    d[i, j] = a[i, 0] * s[0 * 3 + j] + a[i, 1] * s[1 * 3 + j] + a[i, 2] * s[2 * 3 + j];
            return d;
        }

        private static double[,] FromAxisAngle(double ax, double ay, double az, double ang)
        {
            double len = Math.Sqrt(ax * ax + ay * ay + az * az);
            ax /= len; ay /= len; az /= len;
            double c = Math.Cos(ang), s = Math.Sin(ang), t = 1 - c;
            return new double[,]
            {
                { t * ax * ax + c,     t * ax * ay - s * az, t * ax * az + s * ay },
                { t * ax * ay + s * az, t * ay * ay + c,     t * ay * az - s * ax },
                { t * ax * az - s * ay, t * ay * az + s * ax, t * az * az + c },
            };
        }

        [Fact]
        public void IdentityIsBucketZero()
        {
            var id = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            Assert.Equal(0, VoxelRotationBucket.BucketOf(id, out _));
        }

        [Fact]
        public void SymmetryInvariant()
        {
            var rnd = new Random(11);
            for (int v = 0; v < 200; v++)
            {
                var r = FromAxisAngle(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5,
                                      rnd.NextDouble() - 0.5, rnd.NextDouble() * Math.PI);
                int b0 = VoxelRotationBucket.BucketOf(r, out var c0);

                int sl = rnd.Next(VoxelRotationBucket.Sym.Length);
                int sr = rnd.Next(VoxelRotationBucket.Sym.Length);
                var r2 = Mul(VoxelRotationBucket.Sym[sl], r);
                r2 = Mul(r2, VoxelRotationBucket.Sym[sr]);

                int b2 = VoxelRotationBucket.BucketOf(r2, out var c2);
                Assert.Equal(b0, b2);
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        Assert.Equal(c0[i, j], c2[i, j], 9);
            }
        }

        [Fact]
        public void BucketCountWithinRange()
        {
            var rnd = new Random(5);
            var seen = new System.Collections.Generic.HashSet<int>();
            for (int v = 0; v < 2000; v++)
            {
                var r = FromAxisAngle(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5,
                                      rnd.NextDouble() - 0.5, rnd.NextDouble() * Math.PI);
                int b = VoxelRotationBucket.BucketOf(r, out _);
                Assert.InRange(b, 0, VoxelRotationBucket.BucketCount - 1);
                seen.Add(b);
            }
            Assert.True(seen.Count > 10, $"只见到 {seen.Count} 个桶，量化过粗");
        }

        [Fact]
        public void Deterministic()
        {
            var r = FromAxisAngle(0.3, 0.5, 0.8, 1.1);
            int a = VoxelRotationBucket.BucketOf(r, out _);
            int b = VoxelRotationBucket.BucketOf(r, out _);
            Assert.Equal(a, b);
        }
    }
}
