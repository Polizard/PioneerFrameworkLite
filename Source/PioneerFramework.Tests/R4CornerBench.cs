using System;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **R4a：角点/特征对窄相 vs SAT**（2026-12-11，探索轨）。
    ///
    /// 布尔相交的角点版：V-in-Box（双向）+ Edge-Face（双向）+ Edge-Edge。
    /// 关键：**分位姿量**——穿透（顶点早退）、分离（走全特征）、交叉杆（无顶点在内，必须 E-F/E-E）。
    /// 只测布尔与成本，不测接触点/深度；角点版要生成流形还需 V-F/E-F 的深度与裁剪。
    /// </summary>
    public class R4CornerBench
    {
        private readonly ITestOutputHelper _out;
        public R4CornerBench(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;
        private static readonly int[,] EdgeIdx =
        {
            {0,1},{0,2},{0,4},{1,3},{1,5},{2,3},{2,6},{3,7},
            {4,5},{4,6},{5,7},{6,7},
        };

        private static double Comp(in DVector3 v, int axis)
            => axis == 0 ? v.x : axis == 1 ? v.y : v.z;

        private static DVector3 Corner(in DVector3 c, in DVector3 h, in DQuaternion rot, int i)
        {
            double x = (i & 1) == 0 ? -h.x : h.x;
            double y = (i & 2) == 0 ? -h.y : h.y;
            double z = (i & 4) == 0 ? -h.z : h.z;
            return c + DVector3.Rotate(new DVector3(x, y, z), rot);
        }

        private static bool PointInBox(in DVector3 p, in DVector3 c, in DVector3 h, in DQuaternion rot)
        {
            DVector3 l = DVector3.Rotate(p - c, DQuaternion.Inverse(rot));
            return Math.Abs(l.x) <= h.x + 1e-9
                && Math.Abs(l.y) <= h.y + 1e-9
                && Math.Abs(l.z) <= h.z + 1e-9;
        }

        private static bool SegFace(in DVector3 p0, in DVector3 p1,
            in DVector3 c, in DVector3 h, in DQuaternion rot, int axis, int sign)
        {
            DQuaternion inv = DQuaternion.Inverse(rot);
            DVector3 a = DVector3.Rotate(p0 - c, inv);
            DVector3 b = DVector3.Rotate(p1 - c, inv);
            double ha = Comp(h, axis);
            double d0 = Comp(a, axis) - sign * ha;
            double d1 = Comp(b, axis) - sign * ha;
            if (d0 * d1 > 0.0) return false;
            double den = d0 - d1;
            if (Math.Abs(den) < 1e-15) return false;
            double t = d0 / den;
            if (t < 0.0 || t > 1.0) return false;
            DVector3 q = a + (b - a) * t;
            for (int k = 0; k < 3; k++)
            {
                if (k == axis) continue;
                if (Math.Abs(Comp(q, k)) > Comp(h, k) + 1e-9) return false;
            }
            return true;
        }

        private static double SegSegDistance(in DVector3 p1, in DVector3 p2, in DVector3 q1, in DVector3 q2)
        {
            DVector3 d1 = p2 - p1, d2 = q2 - q1, r = p1 - q1;
            double a = DVector3.Dot(d1, d1), e = DVector3.Dot(d2, d2), f = DVector3.Dot(d2, r);
            double s, t;
            const double eps = 1e-15;
            if (a <= eps && e <= eps) return r.magnitude;
            if (a <= eps) { s = 0; t = Math.Clamp(f / e, 0, 1); }
            else
            {
                double c = DVector3.Dot(d1, r);
                if (e <= eps) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
                else
                {
                    double b = DVector3.Dot(d1, d2);
                    double den = a * e - b * b;
                    s = den > eps ? Math.Clamp((b * f - c * e) / den, 0, 1) : 0;
                    t = (b * s + f) / e;
                    if (t < 0) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
                    else if (t > 1) { t = 1; s = Math.Clamp((b - c) / a, 0, 1); }
                }
            }
            DVector3 cp = p1 + d1 * s, cq = q1 + d2 * t;
            return (cp - cq).magnitude;
        }

        private static bool CornerOverlap(in DVector3 ca, in DVector3 ha, in DQuaternion ra,
            in DVector3 cb, in DVector3 hb, in DQuaternion rb)
        {
            // 1) V-in-Box（双向）
            for (int i = 0; i < 8; i++)
            {
                if (PointInBox(Corner(ca, ha, ra, i), cb, hb, rb)) return true;
                if (PointInBox(Corner(cb, hb, rb, i), ca, ha, ra)) return true;
            }

            // 2) Edge-Face（双向）
            for (int e = 0; e < 12; e++)
            {
                DVector3 a0 = Corner(ca, ha, ra, EdgeIdx[e, 0]);
                DVector3 a1 = Corner(ca, ha, ra, EdgeIdx[e, 1]);
                DVector3 b0 = Corner(cb, hb, rb, EdgeIdx[e, 0]);
                DVector3 b1 = Corner(cb, hb, rb, EdgeIdx[e, 1]);
                for (int axis = 0; axis < 3; axis++)
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        if (SegFace(a0, a1, cb, hb, rb, axis, sign)) return true;
                        if (SegFace(b0, b1, ca, ha, ra, axis, sign)) return true;
                    }
            }

            // 3) Edge-Edge
            for (int i = 0; i < 12; i++)
            {
                DVector3 a0 = Corner(ca, ha, ra, EdgeIdx[i, 0]);
                DVector3 a1 = Corner(ca, ha, ra, EdgeIdx[i, 1]);
                for (int j = 0; j < 12; j++)
                {
                    DVector3 b0 = Corner(cb, hb, rb, EdgeIdx[j, 0]);
                    DVector3 b1 = Corner(cb, hb, rb, EdgeIdx[j, 1]);
                    if (SegSegDistance(a0, a1, b0, b1) <= 1e-9) return true;
                }
            }
            return false;
        }

        private static DQuaternion RandomRot(Random rnd)
        {
            double z = rnd.NextDouble() * 2 - 1;
            double phi = rnd.NextDouble() * Math.PI * 2;
            double s = Math.Sqrt(Math.Max(0, 1 - z * z));
            return DQuaternion.AngleAxis(rnd.NextDouble() * Math.PI,
                new DVector3(s * Math.Cos(phi), s * Math.Sin(phi), z));
        }

        private static double TimeCorner(in DVector3 ca, in DVector3 ha, in DQuaternion ra,
            in DVector3 cb, in DVector3 hb, in DQuaternion rb, int iters)
        {
            for (int i = 0; i < 1000; i++) CornerOverlap(ca, ha, ra, cb, hb, rb);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iters; i++) CornerOverlap(ca, ha, ra, cb, hb, rb);
            sw.Stop();
            return sw.Elapsed.TotalMilliseconds * 1_000_000.0 / iters;
        }

        private static double TimeSat(in DVector3 ca, in DVector3 ha, in DQuaternion ra,
            in DVector3 cb, in DVector3 hb, in DQuaternion rb, int iters)
        {
            for (int i = 0; i < 1000; i++)
                PartGeometry.ObbObbSat(ca, ha, ra, cb, hb, rb, out _, out _, out _);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iters; i++)
                PartGeometry.ObbObbSat(ca, ha, ra, cb, hb, rb, out _, out _, out _);
            sw.Stop();
            return sw.Elapsed.TotalMilliseconds * 1_000_000.0 / iters;
        }

        [Fact]
        public void CornerVsSat_Boolean_And_Cost()
        {
            var rnd = new Random(20261211);
            var h = new DVector3(Half, Half, Half);
            const int poses = 20000;
            int mismatch = 0, satHits = 0;
            string first = "";
            for (int i = 0; i < poses; i++)
            {
                var q = RandomRot(rnd);
                var t = new DVector3(
                    (rnd.NextDouble() * 2 - 1) * 55,
                    (rnd.NextDouble() * 2 - 1) * 55,
                    (rnd.NextDouble() * 2 - 1) * 55);
                bool sat = PartGeometry.ObbObbSat(DVector3.zero, h, DQuaternion.identity,
                    t, h, q, out _, out _, out _);
                bool corner = CornerOverlap(DVector3.zero, h, DQuaternion.identity, t, h, q);
                if (sat) satHits++;
                if (sat != corner)
                {
                    mismatch++;
                    if (first.Length == 0)
                        first = $"q=({q.x:F5},{q.y:F5},{q.z:F5},{q.w:F5}) t=({t.x:F3},{t.y:F3},{t.z:F3}) sat={sat} corner={corner}";
                }
            }

            // 三种位姿：穿透（顶点早退）/ 分离（全特征）/ 交叉杆（无顶点在内）
            var qp = DQuaternion.AngleAxis(0.3, new DVector3(1, 1, 0).normalized);
            var tp = new DVector3(30, 5, 2);
            var ts = new DVector3(60, 0, 0);
            var hRodA = new DVector3(100, 1, 1);
            var hRodB = new DVector3(1, 100, 1);

            bool hitP = PartGeometry.ObbObbSat(DVector3.zero, h, DQuaternion.identity, tp, h, qp, out _, out _, out _);
            bool hitS = PartGeometry.ObbObbSat(DVector3.zero, h, DQuaternion.identity, ts, h, qp, out _, out _, out _);
            bool hitRod = PartGeometry.ObbObbSat(DVector3.zero, hRodA, DQuaternion.identity,
                DVector3.zero, hRodB, DQuaternion.identity, out _, out _, out _);

            const int iters = 100000;
            double cP = TimeCorner(DVector3.zero, h, DQuaternion.identity, tp, h, qp, iters);
            double sP = TimeSat(DVector3.zero, h, DQuaternion.identity, tp, h, qp, iters);
            double cS = TimeCorner(DVector3.zero, h, DQuaternion.identity, ts, h, qp, iters);
            double sS = TimeSat(DVector3.zero, h, DQuaternion.identity, ts, h, qp, iters);
            double cR = TimeCorner(DVector3.zero, hRodA, DQuaternion.identity,
                DVector3.zero, hRodB, DQuaternion.identity, iters);
            double sR = TimeSat(DVector3.zero, hRodA, DQuaternion.identity,
                DVector3.zero, hRodB, DQuaternion.identity, iters);

            _out.WriteLine($"[R4a] {poses} 随机位姿：SAT 命中 {satHits}，不一致 {mismatch}");
            if (first.Length > 0) _out.WriteLine("[R4a] 首个不一致：" + first);
            _out.WriteLine($"[R4a] 穿透位姿（sat={hitP}）：角点 {cP:F0} ns vs SAT {sP:F0} ns，比值 {cP / sP:F2}×");
            _out.WriteLine($"[R4a] 分离位姿（sat={hitS}）：角点 {cS:F0} ns vs SAT {sS:F0} ns，比值 {cS / sS:F2}×");
            _out.WriteLine($"[R4a] 交叉杆（sat={hitRod}，无顶点在内）：角点 {cR:F0} ns vs SAT {sR:F0} ns，比值 {cR / sR:F2}×");

            Assert.True(satHits > 1000, "R4a 台架失效：随机位姿穿透样本太少");
            Assert.True(mismatch <= poses / 1000, $"R4a：布尔不一致 {mismatch}/{poses}（>0.1%）");
            Assert.Equal(hitP, CornerOverlap(DVector3.zero, h, DQuaternion.identity, tp, h, qp));
            Assert.Equal(hitS, CornerOverlap(DVector3.zero, h, DQuaternion.identity, ts, h, qp));
            Assert.Equal(hitRod, CornerOverlap(DVector3.zero, hRodA, DQuaternion.identity,
                DVector3.zero, hRodB, DQuaternion.identity));
        }
    }
}
