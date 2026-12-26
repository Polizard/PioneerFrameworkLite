using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 气动 T2 表热路径台架（2026-12-24，候选 4 性能台架）：
    /// `GroupAeroTable.TryEvaluate` / `TryControlTorqueColumns` / `TryBuild` 的读数 + 零分配守卫；
    /// 含控制面 CD 导数（cdDeflectPerRadian）开/关对照。仅相对读数，不设跨机硬阈值。
    /// 热路径 = 每群每步（Combat 1/60×）一次 TryEvaluate + 有目标时一次 TorqueColumns。
    /// </summary>
    public class AeroTableBenchTests
    {
        private readonly ITestOutputHelper _output;
        private static double sink;

        public AeroTableBenchTests(ITestOutputHelper output) => _output = output;

        private static double MeasureNs(Action body, int iters, int reps = 7)
        {
            var sw = Stopwatch.StartNew();
            do { body(); } while (sw.ElapsedMilliseconds < 150);
            double best = double.MaxValue;
            long minAlloc = long.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < iters; i++) body();
                long t1 = Stopwatch.GetTimestamp();
                long a1 = GC.GetAllocatedBytesForCurrentThread();
                double ns = (t1 - t0) * 1e9 / Stopwatch.Frequency / iters;
                if (ns < best) best = ns;
                long alloc = a1 - a0;
                if (alloc < minAlloc) minAlloc = alloc;
            }
            Assert.Equal(0, minAlloc);
            return best;
        }

        private static AeroAirfoilTable Airfoil(double clDeflect, double cdDeflect)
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
                slices.Add(new AeroAirfoilSlice(mach, clDeflect, alphas, cls, cds, cdDeflect));
            }
            Assert.True(AeroAirfoilTable.TryBuild(slices, out var table));
            return table!;
        }

        /// <summary>与调试小飞机同形的表：机身盒 + 主翼 + 4 操纵面（Pitch/Roll×2/Yaw）。</summary>
        private static GroupAeroTable BuildTable(double cdDeflect)
        {
            var airfoil = Airfoil(4.0, cdDeflect);
            var boxes = new[]
            {
                new AeroBoxElement(DVector3.zero, DVector3.right, DVector3.up, DVector3.forward,
                    0.35 * 2 * 2, 0.35 * 2 * 6, 0.35 * 2 * 2),
            };
            var wings = new List<AeroWingElement>
            {
                new(new DVector3(0, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up,
                    16.0, 12.0, airfoil),
                new(new DVector3(0, 0.6, -3.5), DVector3.right, DVector3.forward, DVector3.up,
                    3.0, 5.0, airfoil, AeroWingElement.ChannelPitch, 25.0 * Math.PI / 180.0, 60.0 / 25.0),
                new(new DVector3(5, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up,
                    1.5, 2.0, airfoil, AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 80.0 / 20.0, 1.0),
                new(new DVector3(-5, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up,
                    1.5, 2.0, airfoil, AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 80.0 / 20.0, -1.0),
                // Yaw 方向舵：rollDeg=90 把展向转到 +Y、法向转到 -X（同 BuildSinglePartAeroTable 的旋转口径）。
                new(new DVector3(0, 1.6, -3.5), DVector3.up, DVector3.forward, DVector3.left,
                    1.5, 2.0, airfoil, AeroWingElement.ChannelYaw, 25.0 * Math.PI / 180.0, 60.0 / 25.0),
            };
            Assert.True(GroupAeroTable.TryBuild(boxes, wings, 1, out var table));
            return table!;
        }

        [Fact]
        public void TryEvaluate_ControlDeflected_CdOffVsOn_ReportsCostAndZeroAlloc()
        {
            var tableCd0 = BuildTable(0.0);
            var tableCd = BuildTable(0.5);
            var vAir = new DVector3(0.0, 12.0, 80.0);
            var control = new DVector3(0.5, -0.5, 0.5);
            var zero = DVector3.zero;
            const double rho = 1.2, sound = 340.0, mass = 1800.0, dt = 1.0 / 30.0;
            const int iters = 300_000;

            double nsIdle = MeasureNs(() =>
            {
                tableCd.TryEvaluate(vAir, DQuaternion.identity, rho, sound, mass, dt, DVector3.zero,
                    zero, out var a, out var t);
                sink += a.x + t.x;
            }, iters);
            double nsCd0 = MeasureNs(() =>
            {
                tableCd0.TryEvaluate(vAir, DQuaternion.identity, rho, sound, mass, dt, DVector3.zero,
                    control, out var a, out var t);
                sink += a.x + t.x;
            }, iters);
            double nsCd = MeasureNs(() =>
            {
                tableCd.TryEvaluate(vAir, DQuaternion.identity, rho, sound, mass, dt, DVector3.zero,
                    control, out var a, out var t);
                sink += a.x + t.x;
            }, iters);

            _output.WriteLine($"TryEvaluate (T2 表，含翼面+4 操纵面): idle={nsIdle:F1} ns/call, " +
                $"control(cd=0)={nsCd0:F1} ns/call, control(cd=0.5)={nsCd:F1} ns/call " +
                $"(cd 增量 {(nsCd - nsCd0) / nsCd0 * 100.0:+0.0;-0.0}%, 零分配)");
            Assert.True(nsIdle > 0.0 && nsCd0 > 0.0 && nsCd > 0.0);
            Assert.True(double.IsFinite(sink));
        }

        [Fact]
        public void TryControlTorqueColumns_CdOffVsOn_ReportsCostAndZeroAlloc()
        {
            var tableCd0 = BuildTable(0.0);
            var tableCd = BuildTable(0.5);
            var vAir = new DVector3(0.0, 12.0, 80.0);
            const double rho = 1.2, sound = 340.0, mass = 1800.0;
            const int iters = 300_000;

            double nsCd0 = MeasureNs(() =>
            {
                tableCd0.TryControlTorqueColumns(vAir, DQuaternion.identity, rho, sound, mass,
                    DVector3.zero, out var p, out var r, out var y);
                sink += p.x + r.y + y.z;
            }, iters);
            double nsCd = MeasureNs(() =>
            {
                tableCd.TryControlTorqueColumns(vAir, DQuaternion.identity, rho, sound, mass,
                    DVector3.zero, out var p, out var r, out var y);
                sink += p.x + r.y + y.z;
            }, iters);

            _output.WriteLine($"TryControlTorqueColumns (3 通道，含 CD 项): cd=0 {nsCd0:F1} ns/call, " +
                $"cd=0.5 {nsCd:F1} ns/call (cd 增量 {(nsCd - nsCd0) / nsCd0 * 100.0:+0.0;-0.0}%, 零分配)");
            Assert.True(nsCd0 > 0.0 && nsCd > 0.0);
            Assert.True(double.IsFinite(sink));
        }

        [Fact]
        public void TryBuild_TableBake_ReportsMicroseconds()
        {
            var airfoil = Airfoil(4.0, 0.5);
            var boxes = new[]
            {
                new AeroBoxElement(DVector3.zero, DVector3.right, DVector3.up, DVector3.forward,
                    0.35 * 2 * 2, 0.35 * 2 * 6, 0.35 * 2 * 2),
            };
            var wings = new List<AeroWingElement>
            {
                new(new DVector3(0, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up, 16.0, 12.0, airfoil),
                new(new DVector3(0, 0.6, -3.5), DVector3.right, DVector3.forward, DVector3.up, 3.0, 5.0,
                    airfoil, AeroWingElement.ChannelPitch, 25.0 * Math.PI / 180.0, 60.0 / 25.0),
                new(new DVector3(5, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up, 1.5, 2.0,
                    airfoil, AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 80.0 / 20.0, 1.0),
                new(new DVector3(-5, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up, 1.5, 2.0,
                    airfoil, AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 80.0 / 20.0, -1.0),
                new(new DVector3(0, 1.6, -3.5), DVector3.up, DVector3.forward, DVector3.left, 1.5, 2.0,
                    airfoil, AeroWingElement.ChannelYaw, 25.0 * Math.PI / 180.0, 60.0 / 25.0),
            };

            Assert.True(GroupAeroTable.TryBuild(boxes, wings, 1, out _));
            for (int i = 0; i < 20; i++)
                GroupAeroTable.TryBuild(boxes, wings, 1, out _);
            const int iters = 200;
            double bestUs = double.MaxValue;
            for (int r = 0; r < 5; r++)
            {
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < iters; i++)
                    GroupAeroTable.TryBuild(boxes, wings, 1, out _);
                sw.Stop();
                double us = sw.Elapsed.TotalMilliseconds * 1000.0 / iters;
                if (us < bestUs) bestUs = us;
            }
            _output.WriteLine($"GroupAeroTable.TryBuild (1 盒 + 1 翼 + 4 操纵面，13×8/7×8 网格): {bestUs:F1} µs/bake");
            Assert.True(bestUs > 0.0);
        }
    }
}
