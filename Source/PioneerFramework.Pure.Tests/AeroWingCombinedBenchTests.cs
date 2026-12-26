using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 2026-12-25 台架（仅测试）：有翼/操纵面组合角——当前解耦表 vs 精确逐翼求和；
    /// 并测精确逐翼热路径成本（给「2D 表 vs 逐翼解析」选型）。
    /// </summary>
    public class AeroWingCombinedBenchTests
    {
        private readonly ITestOutputHelper _output;
        private static double sink;

        public AeroWingCombinedBenchTests(ITestOutputHelper output) => _output = output;

        private static AeroAirfoilTable Airfoil()
        {
            var slices = new List<AeroAirfoilSlice>();
            foreach (double mach in new[] { 0.0, 0.5, 1.0, 2.0, 5.0 })
            {
                var alphas = new double[37];
                var cls = new double[37];
                var cds = new double[37];
                for (int i = 0; i < 37; i++)
                {
                    alphas[i] = -180.0 + i * 10.0;
                    cls[i] = 0.1 * alphas[i];
                    cds[i] = 0.02;
                }
                slices.Add(new AeroAirfoilSlice(mach, 4.0, alphas, cls, cds, 0.5));
            }
            Assert.True(AeroAirfoilTable.TryBuild(slices, out var table));
            return table!;
        }

        private static (AeroBoxElement[] boxes, List<AeroWingElement> wings) Geometry(int wingCount)
        {
            var airfoil = Airfoil();
            var boxes = new[]
            {
                new AeroBoxElement(DVector3.zero, DVector3.right, DVector3.up, DVector3.forward,
                    0.35 * 2 * 2, 0.35 * 2 * 6, 0.35 * 2 * 2),
            };
            var wings = new List<AeroWingElement>
            {
                new(new DVector3(0, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up,
                    16.0, 12.0, airfoil),
            };
            for (int i = 1; i < wingCount; i++)
            {
                // 附加小翼面（不同位置/朝向，覆盖组合角）
                double x = (i % 2 == 0 ? 1 : -1) * (3.0 + i);
                var span = DVector3.Rotate(DVector3.right, DQuaternion.AngleAxis(0.25 * i, DVector3.forward));
                wings.Add(new AeroWingElement(new DVector3(x, 0.4 + 0.1 * i, -1.0 * i),
                    span, DVector3.forward, DVector3.up, 2.0, 3.0, airfoil));
            }
            return (boxes, wings);
        }

        private static DVector3 UnitDir(double alphaDeg, double betaDeg)
        {
            double a = alphaDeg * (Math.PI / 180.0);
            double b = betaDeg * (Math.PI / 180.0);
            double ca = Math.Cos(a), sa = Math.Sin(a);
            double cb = Math.Cos(b), sb = Math.Sin(b);
            return new DVector3(sb * ca, sa, cb * ca);
        }

        private static double Eval2D(double[] f, double[] g, int count, DVector3 u, double mach,
            out DVector3 fq, out DVector3 mq)
        {
            double alpha = AeroMath.Atan2Approx(u.y, Math.Sqrt(u.x * u.x + u.z * u.z));
            double beta = AeroMath.Atan2Approx(u.x, u.z);
            double alphaDeg = Math.Clamp(alpha * AeroMath.Rad2Deg, GroupAeroTable.AlphaDeg[0],
                GroupAeroTable.AlphaDeg[^1]);
            double betaDeg = Math.Clamp(beta * AeroMath.Rad2Deg, GroupAeroTable.BetaDeg[0],
                GroupAeroTable.BetaDeg[^1]);
            if (!TrySeg(GroupAeroTable.AlphaDeg, alphaDeg, out int ai, out double af)) { fq = mq = DVector3.zero; return double.NaN; }
            if (!TrySeg(GroupAeroTable.BetaDeg, betaDeg, out int bi, out double bf)) { fq = mq = DVector3.zero; return double.NaN; }
            if (!TrySeg(GroupAeroTable.MachGrid, mach, out int mi, out double mf)) { fq = mq = DVector3.zero; return double.NaN; }
            DVector3 ff = DVector3.zero, mm = DVector3.zero;
            for (int c = 0; c < count; c++)
            {
                double v = Tri(f, g, c, ai, bi, mi, af, bf, mf);
                if (c < 3) ff = Set(ff, c, v); else mm = Set(mm, c - 3, v);
            }
            fq = ff; mq = mm;
            return 0.0;
        }

        private static DVector3 Set(DVector3 v, int idx, double val)
            => idx == 0 ? new DVector3(val, v.y, v.z) : idx == 1 ? new DVector3(v.x, val, v.z)
                : new DVector3(v.x, v.y, val);

        private static double Tri(double[] t, double[] dummy, int comp, int ai, int bi, int mi,
            double af, double bf, double mf)
        {
            const int A = GroupAeroTable.AlphaCount, B = GroupAeroTable.BetaCount, M = GroupAeroTable.MachCount;
            int stride = A * B * M;
            int baseI = comp * stride;
            int i000 = baseI + ((ai * B + bi) * M + mi);
            int i001 = i000 + 1;
            int i010 = i000 + M;
            int i011 = i010 + 1;
            int i100 = i000 + B * M;
            int i101 = i100 + 1;
            int i110 = i100 + M;
            int i111 = i110 + 1;
            double a0 = t[i000] + (t[i001] - t[i000]) * mf;
            double a1 = t[i010] + (t[i011] - t[i010]) * mf;
            double a2 = t[i100] + (t[i101] - t[i100]) * mf;
            double a3 = t[i110] + (t[i111] - t[i110]) * mf;
            double b0 = a0 + (a1 - a0) * bf;
            double b1 = a2 + (a3 - a2) * bf;
            return b0 + (b1 - b0) * af;
        }

        private static bool TrySeg(double[] grid, double value, out int index, out double frac)
        {
            index = 0; frac = 0;
            int last = grid.Length - 1;
            if (!(value >= grid[0] && value <= grid[last])) return false;
            int i = 0;
            while (i < last - 1 && value > grid[i + 1]) i++;
            if (value >= grid[last]) i = last - 1;
            double span = grid[i + 1] - grid[i];
            if (!(span > 0)) return false;
            index = i;
            frac = (value - grid[i]) / span;
            return true;
        }

        private static double Measure2D(double[] t, DVector3 u, double mach, int warmup, int iters, int reps)
        {
            for (int i = 0; i < warmup; i++)
            {
                Eval2D(t, null!, 6, u, mach, out var f, out var m);
                sink += f.x + m.x;
            }
            double best = double.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < iters; i++)
                {
                    Eval2D(t, null!, 6, u, mach, out var f, out var m);
                    sink += f.x + m.x;
                }
                long t1 = Stopwatch.GetTimestamp();
                double ns = (t1 - t0) * 1e9 / Stopwatch.Frequency / iters;
                if (ns < best) best = ns;
            }
            return best;
        }

        [Fact]
        public void WingTableVsExact_CombinedAngle_Error()
        {
            var (boxes, wings) = Geometry(5);
            Assert.True(GroupAeroTable.TryBuild(boxes, wings, 1, out var table));
            const double speed = 100.0, rho = 1.225, sound = 340.0, mass = 1800.0;
            const double mach = speed / sound;
            double maxRelForce = 0.0, maxRelTorque = 0.0;
            double maxAtA = 0, maxAtB = 0;
            int samples = 0;
            for (int ai = -30; ai <= 30; ai += 5)
            for (int bi = -30; bi <= 30; bi += 5)
            {
                var u = UnitDir(ai, bi);
                double q = 0.5 * rho * speed * speed;
                DVector3 fqExact = DVector3.zero, mqExact = DVector3.zero;
                for (int i = 0; i < boxes.Length; i++)
                {
                    var fb = boxes[i].ForcePerQ(u);
                    fqExact += fb;
                    mqExact += AeroMath.Cross(boxes[i].center, fb);
                }
                for (int i = 0; i < wings.Count; i++)
                {
                    Assert.True(wings[i].TryForcePerQ(u, mach, out var fw, out var mw));
                    fqExact += fw;
                    mqExact += mw;
                }
                DVector3 exactForce = fqExact * q;
                DVector3 exactTorque = mqExact * q;
                Assert.True(table!.TryEvaluate(u * speed, DQuaternion.identity, rho, sound, mass, 0.0,
                    DVector3.zero, out var accel, out var torque));
                DVector3 tableForce = accel * mass;
                double relF = (tableForce - exactForce).magnitude / exactForce.magnitude;
                double relT = exactTorque.magnitude > 1e-9
                    ? (torque - exactTorque).magnitude / exactTorque.magnitude
                    : (torque.magnitude > 1e-9 ? 1.0 : 0.0);
                if (relF > maxRelForce) { maxRelForce = relF; maxAtA = ai; maxAtB = bi; }
                if (relT > maxRelTorque) maxRelTorque = relT;
                samples++;
            }
            _output.WriteLine(
                $"Wing/box table vs exact (5 wings, |a|<=30,|b|<=30): samples={samples} " +
                $"maxRelForce={maxRelForce:P2} at({maxAtA},{maxAtB}) maxRelTorque={maxRelTorque:P2}");
            Assert.True(maxRelForce < 1e-9, $"maxRelForce={maxRelForce:E3}");
            Assert.True(maxRelTorque < 1e-9, $"maxRelTorque={maxRelTorque:E3}");
        }

        [Fact]
        public void WingControl_CombinedAngle_ExactMatchesPerWingSum()
        {
            var (boxes, wings) = Geometry(5);
            // 给前 3 个翼面挂 Pitch/Roll/Yaw 控制（同翼型/轴，验证翼组控制权重/一阶矩）。
            var airfoil = wings[0].airfoil;
            wings[1] = new AeroWingElement(wings[1].position, wings[1].axisSpan, wings[1].axisChord,
                wings[1].axisNormal, wings[1].area, wings[1].span, airfoil,
                AeroWingElement.ChannelPitch, 25.0 * Math.PI / 180.0, 2.4);
            wings[2] = new AeroWingElement(wings[2].position, wings[2].axisSpan, wings[2].axisChord,
                wings[2].axisNormal, wings[2].area, wings[2].span, airfoil,
                AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 4.0, 1.0);
            wings[3] = new AeroWingElement(wings[3].position, wings[3].axisSpan, wings[3].axisChord,
                wings[3].axisNormal, wings[3].area, wings[3].span, airfoil,
                AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 4.0, -1.0);
            Assert.True(GroupAeroTable.TryBuild(boxes, wings, 1, out var table));
            const double speed = 100.0, rho = 1.225, sound = 340.0, mass = 1800.0;
            double mach = speed / sound;
            var control = new DVector3(0.4, -0.3, 0.25);
            var com = new DVector3(0.2, -0.1, 0.3);
            foreach (var (ai, bi) in new[] { (25, 30), (-30, -30), (5, -15) })
            {
                var u = UnitDir(ai, bi);
                double q = 0.5 * rho * speed * speed;
                DVector3 fqExact = DVector3.zero, mqExact = DVector3.zero;
                for (int i = 0; i < boxes.Length; i++)
                {
                    var fb = boxes[i].ForcePerQ(u);
                    fqExact += fb;
                    mqExact += AeroMath.Cross(boxes[i].center, fb);
                }
                for (int i = 0; i < wings.Count; i++)
                {
                    if (!wings[i].TryForcePerQ(u, mach, out var fw, out var mw)) throw new Exception();
                    fqExact += fw; mqExact += mw;
                }
                for (int ch = 0; ch < 3; ch++)
                {
                    double s = ch == 0 ? control.x : ch == 1 ? control.y : control.z;
                    if (s == 0.0) continue;
                    double absS = s < 0 ? -s : s;
                    for (int i = 0; i < wings.Count; i++)
                    {
                        if (!wings[i].TryControlForcePerQ(u, mach, ch + 1, out var fw, out var mw))
                            throw new Exception();
                        if (!wings[i].TryControlDragForcePerQ(u, mach, ch + 1, out var dfw, out var dmw))
                            throw new Exception();
                        fqExact += fw * s + dfw * absS;
                        mqExact += mw * s + dmw * absS;
                    }
                }
                DVector3 exactForce = fqExact * q;
                DVector3 exactTorque = mqExact * q - DVector3.Cross(com, exactForce);
                Assert.True(table!.TryEvaluate(u * speed, DQuaternion.identity, rho, sound, mass, 0.0,
                    com, control, out var accel, out var torque));
                DVector3 tableForce = accel * mass;
                double relF = (tableForce - exactForce).magnitude / exactForce.magnitude;
                double relT = (torque - exactTorque).magnitude / exactTorque.magnitude;
                Assert.True(relF < 1e-9, $"relF={relF:E3} at({ai},{bi})");
                Assert.True(relT < 1e-9, $"relT={relT:E3} at({ai},{bi})");
            }
        }

        private static DVector3 EvalWingsExact(List<AeroWingElement> wings, DVector3 u, double mach)
        {
            DVector3 fq = DVector3.zero;
            for (int i = 0; i < wings.Count; i++)
            {
                if (!wings[i].TryForcePerQ(u, mach, out var fw, out _)) return DVector3.zero;
                fq += fw;
            }
            return fq;
        }

        private static double MeasureWingExact(List<AeroWingElement> wings, DVector3 u, double mach,
            int warmup, int iters, int reps)
        {
            for (int i = 0; i < warmup; i++) sink += EvalWingsExact(wings, u, mach).x;
            double best = double.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < iters; i++) sink += EvalWingsExact(wings, u, mach).x;
                long t1 = Stopwatch.GetTimestamp();
                double ns = (t1 - t0) * 1e9 / Stopwatch.Frequency / iters;
                if (ns < best) best = ns;
            }
            return best;
        }

        [Fact]
        public void Prototype2D_ErrorAndCost()
        {
            var (boxes, wings) = Geometry(5);
            int A = GroupAeroTable.AlphaCount, B = GroupAeroTable.BetaCount, M = GroupAeroTable.MachCount;
            var data = new double[6 * A * B * M];
            for (int ai = 0; ai < A; ai++)
            for (int bi = 0; bi < B; bi++)
            {
                var u = UnitDir(GroupAeroTable.AlphaDeg[ai], GroupAeroTable.BetaDeg[bi]);
                for (int mi = 0; mi < M; mi++)
                {
                    double mach = GroupAeroTable.MachGrid[mi];
                    DVector3 fq = DVector3.zero, mq = DVector3.zero;
                    for (int i = 0; i < boxes.Length; i++)
                    {
                        var fb = boxes[i].ForcePerQ(u);
                        fq += fb;
                        mq += AeroMath.Cross(boxes[i].center, fb);
                    }
                    for (int i = 0; i < wings.Count; i++)
                    {
                        Assert.True(wings[i].TryForcePerQ(u, mach, out var fw, out var mw));
                        fq += fw;
                        mq += mw;
                    }
                    int idx = (ai * B + bi) * M + mi;
                    data[0 * A * B * M + idx] = fq.x;
                    data[1 * A * B * M + idx] = fq.y;
                    data[2 * A * B * M + idx] = fq.z;
                    data[3 * A * B * M + idx] = mq.x;
                    data[4 * A * B * M + idx] = mq.y;
                    data[5 * A * B * M + idx] = mq.z;
                }
            }
            const double speed = 100.0, rho = 1.225, sound = 340.0;
            double machSample = speed / sound;
            double maxRelF = 0, maxRelT = 0;
            for (int ai = -30; ai <= 30; ai += 5)
            for (int bi = -30; bi <= 30; bi += 5)
            {
                var u = UnitDir(ai, bi);
                DVector3 fqExact = DVector3.zero, mqExact = DVector3.zero;
                for (int i = 0; i < boxes.Length; i++)
                {
                    var fb = boxes[i].ForcePerQ(u);
                    fqExact += fb;
                    mqExact += AeroMath.Cross(boxes[i].center, fb);
                }
                for (int i = 0; i < wings.Count; i++)
                {
                    Assert.True(wings[i].TryForcePerQ(u, machSample, out var fw, out var mw));
                    fqExact += fw;
                    mqExact += mw;
                }
                Eval2D(data, null!, 6, u, machSample, out var fq2, out var mq2);
                double relF = (fq2 - fqExact).magnitude / fqExact.magnitude;
                double relT = mqExact.magnitude > 1e-9
                    ? (mq2 - mqExact).magnitude / mqExact.magnitude
                    : (mq2.magnitude > 1e-9 ? 1.0 : 0.0);
                if (relF > maxRelF) maxRelF = relF;
                if (relT > maxRelT) maxRelT = relT;
            }
            double ns = Measure2D(data, UnitDir(25.0, 30.0), machSample, 5000, 200_000, 5);
            _output.WriteLine(
                $"Prototype2D (13x7x8, 6 comps, 5 wings+box): maxRelForce={maxRelF:P2} maxRelTorque={maxRelT:P2} " +
                $"interpCost={ns:F1} ns/call, memory~{data.Length * 8 / 1024.0:F1} KB");
        }

        private static bool Seg(double[] grid, double value, out int index, out double frac)
        {
            index = 0; frac = 0;
            int last = grid.Length - 1;
            if (!(value >= grid[0] && value <= grid[last])) return false;
            int i = 0;
            while (i < last - 1 && value > grid[i + 1]) i++;
            if (value >= grid[last]) i = last - 1;
            double span = grid[i + 1] - grid[i];
            if (!(span > 0)) return false;
            index = i;
            frac = (value - grid[i]) / span;
            return true;
        }

        private static DVector3[] ExactAt(DVector3 u, double mach, AeroBoxElement[] boxes,
            List<AeroWingElement> wings, out DVector3 mq)
        {
            DVector3 fq = DVector3.zero, m = DVector3.zero;
            for (int i = 0; i < boxes.Length; i++)
            {
                var fb = boxes[i].ForcePerQ(u);
                fq += fb;
                m += AeroMath.Cross(boxes[i].center, fb);
            }
            for (int i = 0; i < wings.Count; i++)
            {
                Assert.True(wings[i].TryForcePerQ(u, mach, out var fw, out var mw));
                fq += fw;
                m += mw;
            }
            mq = m;
            return new[] { fq };
        }

        private static (double errF, double errT, int bytes) GridSweepOne(double[] alphaGrid, double[] betaGrid)
        {
            var (boxes, wings) = Geometry(5);
            int na = alphaGrid.Length, nb = betaGrid.Length, nm = GroupAeroTable.MachCount;
            var data = new double[6 * na * nb * nm];
            for (int ai = 0; ai < na; ai++)
            for (int bi = 0; bi < nb; bi++)
            {
                var u = UnitDir(alphaGrid[ai], betaGrid[bi]);
                for (int mi = 0; mi < nm; mi++)
                {
                    double mach = GroupAeroTable.MachGrid[mi];
                    DVector3 fq = DVector3.zero, mq = DVector3.zero;
                    for (int i = 0; i < boxes.Length; i++)
                    {
                        var fb = boxes[i].ForcePerQ(u);
                        fq += fb;
                        mq += AeroMath.Cross(boxes[i].center, fb);
                    }
                    for (int i = 0; i < wings.Count; i++)
                    {
                        Assert.True(wings[i].TryForcePerQ(u, mach, out var fw, out var mw));
                        fq += fw;
                        mq += mw;
                    }
                    int idx = (ai * nb + bi) * nm + mi;
                    data[0 * na * nb * nm + idx] = fq.x;
                    data[1 * na * nb * nm + idx] = fq.y;
                    data[2 * na * nb * nm + idx] = fq.z;
                    data[3 * na * nb * nm + idx] = mq.x;
                    data[4 * na * nb * nm + idx] = mq.y;
                    data[5 * na * nb * nm + idx] = mq.z;
                }
            }
            const double speed = 100.0, machSample = speed / 340.0;
            double maxF = 0, maxT = 0;
            for (int ai = -30; ai <= 30; ai += 2)
            for (int bi = -30; bi <= 30; bi += 2)
            {
                var u = UnitDir(ai, bi);
                DVector3 fqExact = DVector3.zero, mqExact = DVector3.zero;
                for (int i = 0; i < boxes.Length; i++)
                {
                    var fb = boxes[i].ForcePerQ(u);
                    fqExact += fb;
                    mqExact += AeroMath.Cross(boxes[i].center, fb);
                }
                for (int i = 0; i < wings.Count; i++)
                {
                    Assert.True(wings[i].TryForcePerQ(u, machSample, out var fw, out var mw));
                    fqExact += fw;
                    mqExact += mw;
                }
                double alpha = AeroMath.Atan2Approx(u.y, Math.Sqrt(u.x * u.x + u.z * u.z)) * AeroMath.Rad2Deg;
                double beta = AeroMath.Atan2Approx(u.x, u.z) * AeroMath.Rad2Deg;
                if (!Seg(alphaGrid, alpha, out int ia, out double af)) continue;
                if (!Seg(betaGrid, beta, out int ib, out double bf)) continue;
                if (!Seg(GroupAeroTable.MachGrid, machSample, out int im, out double mf)) continue;
                double[] vals = new double[6];
                for (int comp = 0; comp < 6; comp++)
                {
                    int stride = na * nb * nm;
                    int b0 = comp * stride;
                    int i000 = b0 + ((ia * nb + ib) * nm + im);
                    int i001 = i000 + 1;
                    int i010 = i000 + nm;
                    int i011 = i010 + 1;
                    int i100 = i000 + nb * nm;
                    int i101 = i100 + 1;
                    int i110 = i100 + nm;
                    int i111 = i110 + 1;
                    double a0 = data[i000] + (data[i001] - data[i000]) * mf;
                    double a1 = data[i010] + (data[i011] - data[i010]) * mf;
                    double a2 = data[i100] + (data[i101] - data[i100]) * mf;
                    double a3 = data[i110] + (data[i111] - data[i110]) * mf;
                    double c0 = a0 + (a1 - a0) * bf;
                    double c1 = a2 + (a3 - a2) * bf;
                    vals[comp] = c0 + (c1 - c0) * af;
                }
                var fq2 = new DVector3(vals[0], vals[1], vals[2]);
                var mq2 = new DVector3(vals[3], vals[4], vals[5]);
                double relF = (fq2 - fqExact).magnitude / fqExact.magnitude;
                double relT = mqExact.magnitude > 1e-9
                    ? (mq2 - mqExact).magnitude / mqExact.magnitude : (mq2.magnitude > 1e-9 ? 1.0 : 0.0);
                if (relF > maxF) maxF = relF;
                if (relT > maxT) maxT = relT;
            }
            return (maxF, maxT, data.Length * 8);
        }

        [Fact]
        public void Prototype2D_GridSweep()
        {
            double[] alpha = { -90, -60, -40, -30, -20, -10, 0, 10, 20, 30, 40, 60, 90 };
            double[] alphaFine = new double[37];
            for (int i = 0; i < 37; i++) alphaFine[i] = -90 + i * 5;
            var betaCur = new[] { -180.0, -90, -30, 0, 30, 90, 180 };
            var beta15 = new double[25];
            for (int i = 0; i < 25; i++) beta15[i] = -180 + i * 15;
            var beta10 = new double[37];
            for (int i = 0; i < 37; i++) beta10[i] = -180 + i * 10;
            var betaNon = new[] { -180.0, -90, -60, -45, -30, -15, 0, 15, 30, 45, 60, 90, 180 };
            var betaNon2 = new[] { -180.0, -90, -60, -45, -30, -20, -10, 0, 10, 20, 30, 45, 60, 90, 180 };
            foreach (var (name, a, b) in new (string, double[], double[])[]
            {
                ("a13/b7", alpha, betaCur),
                ("a13/b15full", alpha, beta15),
                ("a13/b13non", alpha, betaNon),
                ("a13/b15non", alpha, betaNon2),
                ("a13/b37(10deg)", alpha, beta10),
                ("a37/b15full", alphaFine, beta15),
            })
            {
                var r = GridSweepOne(a, b);
                _output.WriteLine(
                    $"{name}: maxRelF={r.errF:P2} maxRelT={r.errT:P2} baseMem={r.bytes / 1024.0:F1} KB");
            }
        }

        [Fact]
        public void WingCostBreakdown()
        {
            var airfoil = Airfoil();
            const double mach = 100.0 / 340.0;
            static double M(Func<double> f, int warmup, int iters, int reps)
            {
                for (int i = 0; i < warmup; i++) sink += f();
                double best = double.MaxValue;
                for (int r = 0; r < reps; r++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < iters; i++) sink += f();
                    long t1 = Stopwatch.GetTimestamp();
                    double ns = (t1 - t0) * 1e9 / Stopwatch.Frequency / iters;
                    if (ns < best) best = ns;
                }
                return best;
            }
            double nsCl = M(() => { airfoil.TryClCd(mach, 25.0, out var cl, out var cd); return cl + cd; },
                2000, 100_000, 5);
            double nsDef = M(() => { airfoil.TryClDeflect(mach, out var d); return d; }, 2000, 100_000, 5);
            double nsCdD = M(() => { airfoil.TryCdDeflect(mach, out var d); return d; }, 2000, 100_000, 5);
            var (_, wings) = Geometry(1);
            var u = UnitDir(25.0, 30.0);
            double nsWing = M(() => { wings[0].TryForcePerQ(u, mach, out var f, out _); return f.x; },
                2000, 100_000, 5);
            _output.WriteLine(
                $"WingCost: TryClCd={nsCl:F1} ns, TryClDeflect={nsDef:F1} ns, TryCdDeflect={nsCdD:F1} ns, " +
                $"TryForcePerQ(1 wing)={nsWing:F1} ns");
        }

        [Fact]
        public void ExactWingEvaluation_Cost()
        {
            const double mach = 100.0 / 340.0;
            var u = UnitDir(25.0, 30.0);
            foreach (int w in new[] { 1, 5, 16 })
            {
                var (_, wings) = Geometry(w);
                double ns = MeasureWingExact(wings, u, mach, 2000, w <= 5 ? 100_000 : 20_000, 5);
                _output.WriteLine($"ExactWings count={w}: {ns:F1} ns/call ({ns / w:F1} ns/wing)");
            }
        }
    }
}
