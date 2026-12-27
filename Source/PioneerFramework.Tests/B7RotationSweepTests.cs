using System;
using System.Diagnostics;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **B7b：旋转扫掠 CCD 原型**（2026-12-11，tests-only）。
    ///
    /// 现状：`TryComputeTunneledStopWithNormal` 只吃平移 AABB，长件旋转时会晚停 3.4 m（B7）。
    /// 本原型：按 t 采样 A 的**旋转 OBB**，找第一个命中，再二分细化；量停点误差与成本。
    ///
    /// 场景同 B7：A = 20×400×20 长盒绕 Z 0→90°，B = 2×2×2 小盒从 (-100,0,0) 到 (100,0,0)。
    /// 只测布尔首触，不生成接触流形；生产零改动。
    /// </summary>
    public class B7RotationSweepTests
    {
        private readonly ITestOutputHelper _out;
        public B7RotationSweepTests(ITestOutputHelper output) => _out = output;

        private static readonly DVector3 AHalf = new(10, 200, 10);
        private static readonly DVector3 BHalf = new(1, 1, 1);
        private static readonly DVector3 Prev = new(-100, 0, 0);
        private static readonly DVector3 Cur = new(100, 0, 0);

        private static bool Hit(double t)
        {
            double angle = Math.PI / 2.0 * t;
            var rot = DQuaternion.AngleAxis(angle, new DVector3(0, 0, 1));
            var b = Prev + (Cur - Prev) * t;
            return PartGeometry.ObbObbSat(DVector3.zero, AHalf, rot,
                b, BHalf, DQuaternion.identity, out _, out _, out _);
        }

        private static double TruthFirstHit()
        {
            const int n = 200000;
            double prevT = 0;
            for (int i = 1; i <= n; i++)
            {
                double t = i / (double)n;
                if (!Hit(t)) { prevT = t; continue; }
                double lo = prevT, hi = t;
                for (int k = 0; k < 40; k++)
                {
                    double mid = (lo + hi) * 0.5;
                    if (Hit(mid)) hi = mid; else lo = mid;
                }
                return hi;
            }
            return double.NaN;
        }

        private static double SweptFirstHit(int samples)
        {
            double prevT = 0;
            for (int i = 1; i <= samples; i++)
            {
                double t = i / (double)samples;
                if (!Hit(t)) { prevT = t; continue; }
                double lo = prevT, hi = t;
                for (int k = 0; k < 40; k++)
                {
                    double mid = (lo + hi) * 0.5;
                    if (Hit(mid)) hi = mid; else lo = mid;
                }
                return hi;
            }
            return double.NaN;
        }

        [Fact]
        public void RotationSweep_StopError_And_Cost()
        {
            var aMin = new DVector3(-10, -200, -10);
            var aMax = new DVector3(10, 200, 10);
            bool currentHit = CombatManager.TryComputeTunneledStopWithNormal(
                Prev, Cur, new DVector3(-1, -1, -1), new DVector3(1, 1, 1),
                aMin, aMax, out DVector3 currentStop, out _);

            double truthT = TruthFirstHit();
            double truthX = Prev.x + (Cur.x - Prev.x) * truthT;
            double currentX = currentHit ? currentStop.x : double.NaN;
            double currentErr = currentX - truthX;

            double sweptT = SweptFirstHit(64);
            double sweptX = Prev.x + (Cur.x - Prev.x) * sweptT;
            double sweptErr = sweptX - truthX;

            const int iters = 10000;
            for (int i = 0; i < 200; i++) SweptFirstHit(64);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iters; i++) SweptFirstHit(64);
            sw.Stop();
            double sweptUs = sw.Elapsed.TotalMilliseconds * 1000.0 / iters;

            _out.WriteLine($"[B7b] 真值首触 t={truthT:F6} x={truthX:F3}");
            _out.WriteLine($"[B7b] 现状（平移 AABB）hit={currentHit} x={currentX:F3} 误差={currentErr:F3} m");
            _out.WriteLine($"[B7b] 旋转扫掠 64 采样 x={sweptX:F3} 误差={sweptErr:F3} m");
            _out.WriteLine($"[B7b] 旋转扫掠成本：{sweptUs:F1} µs/对（64 采样 + 40 次二分；OBB SAT）");

            Assert.True(currentHit);
            Assert.True(truthT >= 0 && double.IsFinite(truthT));
            Assert.True(Math.Abs(sweptErr) <= 0.001,
                $"B7b：旋转扫掠误差 {sweptErr:F3} m（>1 mm）");
        }
    }
}
