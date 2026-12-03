using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// SAP 宽相台架（2026-11-28）：按 AABB 最小 x 排序 + **双边事件扫描**。
    /// 零件在船体系静止 ⇒ 排序只做一次；每步只扫描，代价 O(n log n 建 + n + 命中)。
    /// 判据：输出必须**等于**暴力真对（SAP 是精确 AABB 宽相，不允许漏也不允许多报）。
    /// </summary>
    public class SapIndexBench
    {
        private readonly ITestOutputHelper _out;
        public SapIndexBench(ITestOutputHelper output) => _out = output;

        private static SpacePart Plate(int id, DVector3 pos, DQuaternion rot, double sx, double sy, double sz)
            => new SpacePart
            {
                partId = id,
                defName = "PF_ShipPart_Cube",
                positionShip = pos,
                boundsSizeShip = new DVector3(sx, sy, sz),
                rotationShip = rot,
                hp = 100f,
            };

        private static List<SpacePart> CylinderShell(int n, double radius, double length)
        {
            var parts = new List<SpacePart>(n);
            int perRing = Math.Max(1, n / 4);
            for (int ring = 0; ring < 4; ring++)
            {
                double z = -length / 2 + (ring + 0.5) * (length / 4);
                for (int i = 0; i < perRing; i++)
                {
                    double ang = 2.0 * Math.PI * i / perRing;
                    parts.Add(Plate(parts.Count + 1,
                        new DVector3(Math.Cos(ang) * radius, Math.Sin(ang) * radius, z),
                        DQuaternion.AngleAxis(ang, new DVector3(0, 0, 1)), 40.0, 6.0, 40.0));
                }
            }
            return parts;
        }

        private static List<SpacePart> Truss(int n, double len, double width)
        {
            var parts = new List<SpacePart>(n);
            var rnd = new Random(7);
            for (int i = 0; i < n; i++)
                parts.Add(Plate(i + 1,
                    new DVector3((rnd.NextDouble() - 0.5) * len, (rnd.NextDouble() - 0.5) * width, (rnd.NextDouble() - 0.5) * width),
                    DQuaternion.AngleAxis(rnd.NextDouble() * Math.PI, new DVector3(0, 0, 1)), 20.0, 2.0, 2.0));
            return parts;
        }

        private static List<SpacePart> DenseCluster(int n, double size)
        {
            var parts = new List<SpacePart>(n);
            var rnd = new Random(11);
            for (int i = 0; i < n; i++)
                parts.Add(Plate(i + 1, new DVector3((rnd.NextDouble() - 0.5) * size,
                    (rnd.NextDouble() - 0.5) * size, (rnd.NextDouble() - 0.5) * size),
                    DQuaternion.identity, 2.0, 2.0, 2.0));
            return parts;
        }

        private static (DVector3 lo, DVector3 hi)[] Precompute(List<SpacePart> parts)
        {
            var arr = new (DVector3, DVector3)[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                VoxelShipSource.PartAabbLocal(parts[i], out var lo, out var hi);
                arr[i] = (lo, hi);
            }
            return arr;
        }

        private static int[] SortByMinX((DVector3 lo, DVector3 hi)[] boxes)
        {
            var idx = new int[boxes.Length];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;
            var keys = new double[boxes.Length];
            for (int i = 0; i < boxes.Length; i++) keys[i] = boxes[i].lo.x;
            Array.Sort(keys, idx);
            return idx;
        }

        private static bool Overlap(DVector3 aLo, DVector3 aHi, DVector3 bLo, DVector3 bHi)
            => aLo.x < bHi.x && bLo.x < aHi.x
            && aLo.y < bHi.y && bLo.y < aHi.y
            && aLo.z < bHi.z && bLo.z < aHi.z;

        /// <summary>双边事件扫描：A 起时配活动 B，B 起时配活动 A（两侧都覆盖，避免只在一侧配对漏件）。</summary>
        private static long Sweep((DVector3 lo, DVector3 hi)[] a, DVector3 pa,
                                  (DVector3 lo, DVector3 hi)[] b, DVector3 pb)
        {
            var ev = new List<(double x, int type, int id)>(a.Length + b.Length);
            for (int i = 0; i < a.Length; i++)
            {
                ev.Add((a[i].lo.x + pa.x, 0, i));
                ev.Add((a[i].hi.x + pa.x, 1, i));
            }
            for (int i = 0; i < b.Length; i++)
            {
                ev.Add((b[i].lo.x + pb.x, 2, i));
                ev.Add((b[i].hi.x + pb.x, 3, i));
            }
            ev.Sort((p, q) => p.x != q.x ? p.x.CompareTo(q.x) : p.type.CompareTo(q.type));

            long pairs = 0;
            var activeA = new List<int>(64);
            var activeB = new List<int>(64);

            for (int e = 0; e < ev.Count; e++)
            {
                var (x, type, id) = ev[e];
                if (type == 0)
                {
                    var alo = a[id].lo + pa; var ahi = a[id].hi + pa;
                    for (int t = 0; t < activeB.Count; t++)
                    {
                        int k = activeB[t];
                        if (Overlap(alo, ahi, b[k].lo + pb, b[k].hi + pb)) pairs++;
                    }
                    activeA.Add(id);
                }
                else if (type == 1)
                {
                    activeA.Remove(id);
                }
                else if (type == 2)
                {
                    var blo = b[id].lo + pb; var bhi = b[id].hi + pb;
                    for (int t = 0; t < activeA.Count; t++)
                    {
                        int k = activeA[t];
                        if (Overlap(a[k].lo + pa, a[k].hi + pa, blo, bhi)) pairs++;
                    }
                    activeB.Add(id);
                }
                else
                {
                    activeB.Remove(id);
                }
            }
            return pairs;
        }

        private static List<long> Truth((DVector3 lo, DVector3 hi)[] a, DVector3 pa, (DVector3 lo, DVector3 hi)[] b, DVector3 pb)
        {
            var truth = new List<long>();
            for (int i = 0; i < a.Length; i++)
            {
                var alo = a[i].lo + pa; var ahi = a[i].hi + pa;
                for (int j = 0; j < b.Length; j++)
                {
                    var blo = b[j].lo + pb; var bhi = b[j].hi + pb;
                    if (Overlap(alo, ahi, blo, bhi)) truth.Add(((long)i << 32) | (uint)j);
                }
            }
            return truth;
        }

        private static void ShipAabb((DVector3 lo, DVector3 hi)[] boxes, DVector3 pos, out DVector3 lo, out DVector3 hi)
        {
            lo = new DVector3(double.MaxValue, double.MaxValue, double.MaxValue);
            hi = new DVector3(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < boxes.Length; i++)
            {
                var l = boxes[i].lo + pos; var h = boxes[i].hi + pos;
                if (l.x < lo.x) lo.x = l.x; if (l.y < lo.y) lo.y = l.y; if (l.z < lo.z) lo.z = l.z;
                if (h.x > hi.x) hi.x = h.x; if (h.y > hi.y) hi.y = h.y; if (h.z > hi.z) hi.z = h.z;
            }
        }

        private static double Median(int runs, Action body)
        {
            for (int i = 0; i < 3; i++) body();
            var s = new double[runs];
            var sw = new Stopwatch();
            for (int i = 0; i < runs; i++)
            {
                sw.Restart(); body(); sw.Stop();
                s[i] = sw.Elapsed.TotalMilliseconds * 1000.0;
            }
            Array.Sort(s);
            return s[runs / 2];
        }

        private void Case(string name, List<SpacePart> a, List<SpacePart> b, DVector3 off, bool full)
        {
            var ba = Precompute(a);
            var bb = Precompute(b);
            double buildUs = Median(9, () => { SortByMinX(ba); SortByMinX(bb); });

            ShipAabb(ba, DVector3.zero, out var aLo, out var aHi);
            ShipAabb(bb, off, out var bLo, out var bHi);
            if (!Overlap(aLo, aHi, bLo, bHi)) { _out.WriteLine($"[SAP·{name}] 不相交"); return; }

            var truth = Truth(ba, DVector3.zero, bb, off);
            long pairs = 0;
            double queryUs = Median(9, () => { pairs = Sweep(ba, DVector3.zero, bb, off); });

            _out.WriteLine($"[SAP·{name}·{off.x:F0}·{(full ? "全重叠" : "擦边")}] 件 {a.Count}+{b.Count}" +
                           $"｜构建(排序) {buildUs:F0} µs｜对 {pairs}｜暴力真对 {truth.Count}" +
                           $"｜{(pairs == truth.Count ? "一致" : "★不一致★")}｜查询中位 {queryUs:F1} µs");
        }

        [Fact]
        public void Sap_Cases()
        {
            var cylinder = CylinderShell(2000, 500.0, 1000.0);
            var truss = Truss(2000, 1000.0, 400.0);
            var dense = DenseCluster(300, 40.0);
            var tooth = new List<SpacePart>
            {
                Plate(1, DVector3.zero, DQuaternion.identity, 1000, 1000, 1000),
                Plate(2, new DVector3(0, 0, 520), DQuaternion.identity, 0.5, 0.5, 600),
            };

            Case("圆筒壳", cylinder, cylinder, new DVector3(980, 0, 0), false);
            Case("圆筒壳·角碰", cylinder, cylinder, new DVector3(0, 0, 780), false);
            Case("圆筒壳", cylinder, cylinder, new DVector3(5, 3, 0), true);
            Case("桁架", truss, truss, new DVector3(980, 0, 0), false);
            Case("密集舱", dense, dense, new DVector3(20, 0, 0), false);
            Case("牙签", tooth, tooth, new DVector3(0, 0, 1000), false);
        }

        [Fact]
        public void Sap_Scaling_Corner()
        {
            foreach (int n in new[] { 500, 1000, 2000, 4000 })
                Case($"角碰{n}", CylinderShell(n, 500.0, 1000.0), CylinderShell(n, 500.0, 1000.0), new DVector3(0, 0, 780), false);
        }
    }
}
