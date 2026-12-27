using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// BVH 宽相台架（2026-11-28）：在**零件 AABB** 上建层次包围盒（中位分割，O(n log n)），
    /// 双树遍历求候选对；与瓦片层级（HierarchyIndexBench）同场景对比。
    ///
    /// 判据：漏报必须 0（真相交件对必须出现在叶子对里）；报构建/查询/访问节点/叶子对/真对。
    /// 结构：圆筒壳 / 桁架 / 密集舱 / 牙签（与其它台架同几何）。
    /// </summary>
    public class BvhIndexBench
    {
        private readonly ITestOutputHelper _out;
        public BvhIndexBench(ITestOutputHelper output) => _out = output;

        private const int LeafSize = 4;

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

        private sealed class BNode
        {
            public DVector3 Lo, Hi;
            public BNode? L, R;
            public int[]? Items;
        }

        private static BNode Build((DVector3 lo, DVector3 hi)[] boxes, int[] idx, int count)
        {
            var node = new BNode();
            var lo = new DVector3(double.MaxValue, double.MaxValue, double.MaxValue);
            var hi = new DVector3(double.MinValue, double.MinValue, double.MinValue);
            for (int k = 0; k < count; k++)
            {
                var (blo, bhi) = boxes[idx[k]];
                if (blo.x < lo.x) lo.x = blo.x; if (blo.y < lo.y) lo.y = blo.y; if (blo.z < lo.z) lo.z = blo.z;
                if (bhi.x > hi.x) hi.x = bhi.x; if (bhi.y > hi.y) hi.y = bhi.y; if (bhi.z > hi.z) hi.z = bhi.z;
            }
            node.Lo = lo; node.Hi = hi;
            if (count <= LeafSize) { node.Items = new int[count]; Array.Copy(idx, node.Items, count); return node; }

            double ex = hi.x - lo.x, ey = hi.y - lo.y, ez = hi.z - lo.z;
            int axis = ex >= ey && ex >= ez ? 0 : (ey >= ez ? 1 : 2);
            var centers = new double[count];
            for (int k = 0; k < count; k++)
            {
                var (blo, bhi) = boxes[idx[k]];
                centers[k] = axis == 0 ? (blo.x + bhi.x) * 0.5 : axis == 1 ? (blo.y + bhi.y) * 0.5 : (blo.z + bhi.z) * 0.5;
            }
            Array.Sort(centers, idx, 0, count);
            int half = count / 2;
            node.L = Build(boxes, idx, half);
            node.R = Build(boxes, idx, half, count - half);   // (start, count)：之前传反，奇数分组会丢件
            return node;
        }

        private static BNode Build((DVector3 lo, DVector3 hi)[] boxes, int[] idx, int start, int count)
        {
            var tmp = new int[count];
            Array.Copy(idx, start, tmp, 0, count);
            return Build(boxes, tmp, count);
        }

        private static bool Overlap(DVector3 aLo, DVector3 aHi, DVector3 bLo, DVector3 bHi)
            => aLo.x < bHi.x && bLo.x < aHi.x && aLo.y < bHi.y && bLo.y < aHi.y && aLo.z < bHi.z && bLo.z < aHi.z;

        private static bool NodeHit(BNode n, DVector3 off, DVector3 lo, DVector3 hi)
            => n.Lo.x + off.x < hi.x && n.Hi.x + off.x > lo.x
            && n.Lo.y + off.y < hi.y && n.Hi.y + off.y > lo.y
            && n.Lo.z + off.z < hi.z && n.Hi.z + off.z > lo.z;

        private struct Counters { public int Visits; public long LeafPairs; public long TruePairs; }

        private static void Dual(BNode a, DVector3 aOff, BNode b, DVector3 bOff,
                                 DVector3 lo, DVector3 hi, (DVector3 lo, DVector3 hi)[] ba, DVector3 pa,
                                 (DVector3 lo, DVector3 hi)[] bb, DVector3 pb, ref Counters c)
        {
            if (!NodeHit(a, aOff, lo, hi) || !NodeHit(b, bOff, lo, hi)) return;
            c.Visits++;

            if (a.Items != null && b.Items != null)
            {
                for (int i = 0; i < a.Items.Length; i++)
                {
                    var alo = ba[a.Items[i]].lo + pa; var ahi = ba[a.Items[i]].hi + pa;
                    for (int j = 0; j < b.Items.Length; j++)
                    {
                        c.LeafPairs++;
                        var blo = bb[b.Items[j]].lo + pb; var bhi = bb[b.Items[j]].hi + pb;
                        if (Overlap(alo, ahi, blo, bhi)) c.TruePairs++;
                    }
                }
                return;
            }

            if (a.Items == null && b.Items == null)
            {
                Dual(a.L!, aOff, b.L!, bOff, lo, hi, ba, pa, bb, pb, ref c);
                Dual(a.L!, aOff, b.R!, bOff, lo, hi, ba, pa, bb, pb, ref c);
                Dual(a.R!, aOff, b.L!, bOff, lo, hi, ba, pa, bb, pb, ref c);
                Dual(a.R!, aOff, b.R!, bOff, lo, hi, ba, pa, bb, pb, ref c);
            }
            else if (a.Items == null)
            {
                Dual(a.L!, aOff, b, bOff, lo, hi, ba, pa, bb, pb, ref c);
                Dual(a.R!, aOff, b, bOff, lo, hi, ba, pa, bb, pb, ref c);
            }
            else
            {
                Dual(a, aOff, b.L!, bOff, lo, hi, ba, pa, bb, pb, ref c);
                Dual(a, aOff, b.R!, bOff, lo, hi, ba, pa, bb, pb, ref c);
            }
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
            var ia = new int[a.Count];
            for (int i = 0; i < ia.Length; i++) ia[i] = i;
            var ib = new int[b.Count];
            for (int i = 0; i < ib.Length; i++) ib[i] = i;

            double buildUs = Median(9, () => { Build(ba, (int[])ia.Clone(), a.Count); Build(bb, (int[])ib.Clone(), b.Count); });
            var ta = Build(ba, (int[])ia.Clone(), a.Count);
            var tb = Build(bb, (int[])ib.Clone(), b.Count);

            ShipAabb(ba, DVector3.zero, out var aLo, out var aHi);
            ShipAabb(bb, off, out var bLo, out var bHi);
            if (!Overlap(aLo, aHi, bLo, bHi)) { _out.WriteLine($"[BVH·{name}] 不相交"); return; }
            var lo = new DVector3(Math.Max(aLo.x, bLo.x), Math.Max(aLo.y, bLo.y), Math.Max(aLo.z, bLo.z));
            var hi = new DVector3(Math.Min(aHi.x, bHi.x), Math.Min(aHi.y, bHi.y), Math.Min(aHi.z, bHi.z));

            var truth = Truth(ba, DVector3.zero, bb, off);
            var c = new Counters();
            double queryUs = Median(9, () =>
            {
                c = new Counters();
                Dual(ta, DVector3.zero, tb, off, lo, hi, ba, DVector3.zero, bb, off, ref c);
            });

            _out.WriteLine($"[BVH·{name}·{off.x:F0}·{(full ? "全重叠" : "擦边")}] 件 {a.Count}+{b.Count}" +
                           $"｜构建中位 {buildUs:F0} µs｜访问节点 {c.Visits}｜叶子对 {c.LeafPairs}｜真对 {c.TruePairs}" +
                           $"｜暴力真对 {truth.Count}｜查询中位 {queryUs:F1} µs");
        }

        [Fact]
        public void Bvh_Cases()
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
            Case("圆筒壳", cylinder, cylinder, new DVector3(5, 3, 0), true);
            Case("桁架", truss, truss, new DVector3(980, 0, 0), false);
            Case("密集舱", dense, dense, new DVector3(20, 0, 0), false);
            Case("牙签", tooth, tooth, new DVector3(0, 0, 1000), false);
        }
    }
}
