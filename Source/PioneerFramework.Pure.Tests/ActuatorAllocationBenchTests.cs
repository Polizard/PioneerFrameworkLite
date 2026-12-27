using System;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 执行器分配性能读数（仅相对读数，不设跨机硬阈值）：
    /// 轮分配新旧（旧沿需求方向 vs 新可行集球投影）交错测量；RCS 各向同性分配
    /// （2026-12-24 用户裁定：忽略喷口方向，按 arm·ve 效率一次分配）。零分配守卫是硬判据。
    /// </summary>
    public class ActuatorAllocationBenchTests
    {
        private readonly ITestOutputHelper _output;
        private static double sink;

        public ActuatorAllocationBenchTests(ITestOutputHelper output) => _output = output;

        private static double MeasureNs(Action body, int iters, int reps = 7)
        {
            // 预热（避免 tier0/JIT 与频率爬升）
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

        private static DVector3 WheelLegacy(in DVector3 desired, double[] cap, DVector3[] momentum,
            DVector3[] alloc, int count)
        {
            for (int i = 0; i < count; i++) alloc[i] = DVector3.zero;
            double mag = desired.magnitude;
            if (!(mag > 1e-15) || count <= 0) return DVector3.zero;
            DVector3 u = desired / mag;
            double totalHeadroom = 0.0;
            for (int i = 0; i < count; i++)
                totalHeadroom += WheelHeadroom(cap[i], momentum[i], u);
            if (!(totalHeadroom > 1e-15)) return DVector3.zero;
            double take = Math.Min(mag, totalHeadroom);
            DVector3 total = DVector3.zero;
            for (int i = 0; i < count; i++)
            {
                double alpha = WheelHeadroom(cap[i], momentum[i], u);
                if (!(alpha > 0.0)) continue;
                DVector3 ai = u * (take * (alpha / totalHeadroom));
                alloc[i] = ai;
                total += ai;
            }
            return total;
        }

        private static double WheelHeadroom(double capacity, in DVector3 momentum, in DVector3 u)
        {
            if (!(capacity > 0.0)) return 0.0;
            double h2 = momentum.sqrMagnitude;
            double c2 = capacity * capacity;
            double dot = DVector3.Dot(momentum, u);
            double disc = c2 - h2 + dot * dot;
            if (!(disc >= 0.0) || double.IsNaN(disc)) return 0.0;
            double alpha = dot + Math.Sqrt(disc);
            return alpha > 0.0 ? alpha : 0.0;
        }

        [Fact]
        public void WheelAllocation_NewVsLegacy_ReportsCostAndZeroAlloc()
        {
            double[] cap = { 100.0, 120.0, 90.0, 110.0 };
            DVector3[] momentum =
            {
                new(0, 0, 80), new(40, 0, 0), new(0, 50, 0), new(0, 0, -70),
            };
            DVector3[] alloc = new DVector3[4];
            var desired = new DVector3(260, 180, 220);
            const int iters = 1_000_000;

            double oldNs = MeasureNs(() => { sink += WheelLegacy(desired, cap, momentum, alloc, 4).x; }, iters);
            double newNs = MeasureNs(() =>
            {
                sink += ActuatorAllocationCore.AllocateWheels(desired, cap, momentum, alloc, 4).x;
            }, iters);
            _output.WriteLine($"AllocateWheels (4 wheels): legacy={oldNs:F2} ns/call, new(ball)={newNs:F2} ns/call, " +
                              $"ratio={newNs / oldNs:F2}x");
            // 零分配由 MeasureNs 内部断言；旧实现也零分配（对照合法）。
            Assert.True(newNs > 0.0 && oldNs > 0.0);
        }

        [Fact]
        public void RcsIsotropic_ReportsCostAndZeroAlloc()
        {
            const int count = 4;
            double[] arms = { 1.0, 1.5, 1.2, 2.0 };
            double[] maxForce = { 6000.0, 4500.0, 5000.0, 3000.0 };
            double[] ve = { 2500.0, 1800.0, 2200.0, 1500.0 };
            int[] group = { 0, 0, 1, 1 };
            double[] fuelAvail = { 10.0, 10.0 };
            double[] fuelUsed = new double[2];
            double[] used = new double[count];
            var desired = new DVector3(5000.0, 8000.0, 2000.0);
            const int iters = 300_000;

            double ns = MeasureNs(() =>
            {
                sink += ActuatorAllocationCore.AllocateRcsIsotropic(desired, count, arms, maxForce, ve,
                    group, fuelAvail, fuelUsed, used).x;
            }, iters);
            double residual = (desired - ActuatorAllocationCore.AllocateRcsIsotropic(desired, count, arms,
                maxForce, ve, group, fuelAvail, fuelUsed, used)).magnitude;
            _output.WriteLine($"AllocateRcsIsotropic (4 engines, arm/ve/fuel groups): {ns:F1} ns/call, residual={residual:F4}");
            Assert.True(ns > 0.0);
        }
    }
}
