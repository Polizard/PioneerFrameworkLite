using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **R3：以「角度」为基本单元——旋转桶 → SAT 轴集表**（2026-12-11，探索轨）。
    ///
    /// 问题：15 轴 SAT 的最小轴只依赖相对旋转；若按 5°/立方体对称分桶（VoxelRotationBucket，27,648 桶），
    /// 每桶的「可能最小轴集合」通常只有几根。窄相只测候选集，能否 3–5×？
    ///
    /// 本台架：
    ///   1. 随机 3D 旋转 → 桶；每桶采样平移 → 跑生产 `ObbObbSat` → 反查最小轴；
    ///   2. 统计每桶候选轴数（平均/最大）；
    ///   3. 取一个代表位姿，用「候选轴子集 SAT」vs「全 15 轴 SAT」量 ns/op；
    ///   4. 对拍布尔/深度。
    ///
    /// 口径：只测**穿透**位姿的窄相（分离位姿有早退，候选集收益不同）；生产零改动。
    /// </summary>
    public class R3AxisSetBench
    {
        private readonly ITestOutputHelper _out;
        public R3AxisSetBench(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;

        private static double[,] Mat(DQuaternion q)
        {
            double x = q.x, y = q.y, z = q.z, w = q.w;
            return new double[3, 3]
            {
                { 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) },
                { 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) },
                { 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) },
            };
        }

        private static void Axes15(DQuaternion rotB, DVector3[] axes, out int n)
        {
            PartGeometry.Axes(DQuaternion.identity, out DVector3 ax, out DVector3 ay, out DVector3 az);
            PartGeometry.Axes(rotB, out DVector3 bx, out DVector3 by, out DVector3 bz);
            axes[0] = ax; axes[1] = ay; axes[2] = az;
            axes[3] = bx; axes[4] = by; axes[5] = bz;
            int count = 6;
            void Add(DVector3 u, DVector3 v)
            {
                DVector3 c = DVector3.Cross(u, v);
                if (c.sqrMagnitude > 1e-18) axes[count++] = c.normalized;
            }
            Add(ax, bx); Add(ax, by); Add(ax, bz);
            Add(ay, bx); Add(ay, by); Add(ay, bz);
            Add(az, bx); Add(az, by); Add(az, bz);
            n = count;
        }

        private static int AxisIndex(DQuaternion rotB, DVector3 normal)
        {
            var axes = new DVector3[15];
            Axes15(rotB, axes, out int n);
            int best = 0;
            double bestAbs = -1;
            for (int i = 0; i < n; i++)
            {
                double d = Math.Abs(DVector3.Dot(normal, axes[i]));
                if (d > bestAbs) { bestAbs = d; best = i; }
            }
            return best;
        }

        /// <summary>自定义 SAT：只测给定轴子集；返回是否重叠与最小深度。</summary>
        private static bool SatSubset(DQuaternion rotB, DVector3 t, int[] axisIdx, int count, out double depth)
        {
            var axes = new DVector3[15];
            Axes15(rotB, axes, out int n);
            var h = new DVector3(Half, Half, Half);
            DVector3 delta = t;
            double best = double.MaxValue;
            for (int k = 0; k < count; k++)
            {
                int ai = axisIdx[k];
                if (ai < 0 || ai >= n) continue;
                DVector3 axis = axes[ai];
                // A 是单位姿态，投影 = |axis| 分量和；B 的投影用 axis 与 B 轴点积
                double ra = Math.Abs(axis.x) * h.x + Math.Abs(axis.y) * h.y + Math.Abs(axis.z) * h.z;
                double rb = Math.Abs(DVector3.Dot(axis, axes[3])) * h.x
                          + Math.Abs(DVector3.Dot(axis, axes[4])) * h.y
                          + Math.Abs(DVector3.Dot(axis, axes[5])) * h.z;
                double d = DVector3.Dot(delta, axis);
                double overlap = ra + rb - Math.Abs(d);
                if (overlap <= 0.0) { depth = 0; return false; }
                if (overlap < best) best = overlap;
            }
            depth = best;
            return true;
        }

        [Fact]
        public void RotationBucket_AxisSet_And_Speedup()
        {
            var rnd = new Random(20261211);
            var bucketAxes = new Dictionary<int, HashSet<int>>();
            var bucketHits = new Dictionary<int, int>();
            var representative = new Dictionary<int, (DQuaternion q, DVector3 t)>();

            const int rotations = 6000;
            for (int i = 0; i < rotations; i++)
            {
                double z = rnd.NextDouble() * 2 - 1;
                double phi = rnd.NextDouble() * Math.PI * 2;
                double s = Math.Sqrt(Math.Max(0, 1 - z * z));
                var axis = new DVector3(s * Math.Cos(phi), s * Math.Sin(phi), z);
                var q = DQuaternion.AngleAxis(rnd.NextDouble() * Math.PI, axis);
                int bucket = VoxelRotationBucket.BucketOf(Mat(q), out _);

                for (int j = 0; j < 6; j++)
                {
                    var t = new DVector3(
                        (rnd.NextDouble() * 2 - 1) * 30,
                        (rnd.NextDouble() * 2 - 1) * 30,
                        (rnd.NextDouble() * 2 - 1) * 30);
                    if (!PartGeometry.ObbObbSat(DVector3.zero, new DVector3(Half, Half, Half),
                            DQuaternion.identity, t, new DVector3(Half, Half, Half), q,
                            out DVector3 normal, out _, out _))
                        continue;

                    if (!bucketAxes.TryGetValue(bucket, out var set))
                    {
                        set = new HashSet<int>();
                        bucketAxes[bucket] = set;
                        bucketHits[bucket] = 0;
                        representative[bucket] = (q, t);
                    }
                    set.Add(AxisIndex(q, normal));
                    bucketHits[bucket]++;
                }
            }

            int nBuckets = 0, sum = 0, max = 0;
            foreach (var kv in bucketAxes)
            {
                if (bucketHits[kv.Key] < 3) continue;
                nBuckets++;
                sum += kv.Value.Count;
                if (kv.Value.Count > max) max = kv.Value.Count;
            }
            double avg = nBuckets > 0 ? (double)sum / nBuckets : 0;
            long tableBytes = (long)VoxelRotationBucket.BucketCount * 2; // 15 bit 用 ushort

            int repBucket = -1;
            foreach (var kv in bucketHits)
                if (kv.Value >= 3 && bucketAxes[kv.Key].Count > 0) { repBucket = kv.Key; break; }

            double subsetNs = 0, fullNs = 0, subsetDepth = 0, fullDepth = 0;
            bool subsetHit = false, fullHit = false;
            if (repBucket >= 0)
            {
                var (q, t) = representative[repBucket];
                int[] cand = new int[bucketAxes[repBucket].Count];
                bucketAxes[repBucket].CopyTo(cand);
                int[] all = new int[15];
                for (int i = 0; i < 15; i++) all[i] = i;

                fullHit = SatSubset(q, t, all, 15, out fullDepth);
                subsetHit = SatSubset(q, t, cand, cand.Length, out subsetDepth);

                const int iters = 200000;
                for (int i = 0; i < 500; i++) { SatSubset(q, t, all, 15, out _); SatSubset(q, t, cand, cand.Length, out _); }
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < iters; i++) SatSubset(q, t, all, 15, out _);
                sw.Stop();
                fullNs = sw.Elapsed.TotalMilliseconds * 1_000_000.0 / iters;
                sw.Restart();
                for (int i = 0; i < iters; i++) SatSubset(q, t, cand, cand.Length, out _);
                sw.Stop();
                subsetNs = sw.Elapsed.TotalMilliseconds * 1_000_000.0 / iters;
            }

            _out.WriteLine($"[R3] 采样 {rotations} 个随机旋转；有 ≥3 次穿透命中的桶 {nBuckets} 个");
            _out.WriteLine($"[R3] 每桶候选轴：平均 {avg:F1} 根，最大 {max} 根（15 根全集）");
            _out.WriteLine($"[R3] 轴集表：{VoxelRotationBucket.BucketCount} 桶 × 2 B = {tableBytes / 1024.0:F1} KB");
            _out.WriteLine($"[R3] 代表位姿：候选 {bucketAxes[repBucket].Count} 根 → 子集 SAT {subsetNs:F1} ns vs 全 15 轴 {fullNs:F1} ns，加速 {fullNs / Math.Max(1e-9, subsetNs):F2}×");
            _out.WriteLine($"[R3] 对拍：fullHit={fullHit}/{fullDepth:F4} subsetHit={subsetHit}/{subsetDepth:F4}");

            Assert.True(nBuckets > 0, "R3 台架失效：没有采样到任何桶");
            Assert.True(avg > 0 && avg <= 15);
            Assert.True(fullHit == subsetHit, "R3：子集 SAT 与全 SAT 布尔不一致（候选集漏了分离轴）");
            Assert.True(Math.Abs(fullDepth - subsetDepth) <= 1e-9, "R3：子集 SAT 深度与全 SAT 不一致（候选集漏了最小轴）");
        }
    }
}
