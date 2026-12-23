using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// **ECC-0 纯核心契约测试（2026-12-21）**。
    ///
    /// 只验证契约本身，不接生产调用点：
    /// · dummy struct Kernel 的四类结果 `Full/Partial/Reject/Exit`；
    /// · 非法输入的 `Hold` 映射（入场/一次性 ⇒ `Reject`，已持有复查 ⇒ `Exit`）及
    ///   `Demand/Cover` 零调用；
    /// · 原因、见证、残差透传，`EccContext` 逐字段转发；
    /// · 同一组数据类型下两个闭合 Kernel 的静态泛型分派互不串线；
    /// · 预热后 `Ecc.Resolve` 反复调用零托管堆分配；
    /// · 泛型调用相对同契约静态直接调用的 bench（交接 §4.3 要求确认泛型内联）。
    /// </summary>
    public class ExpectationCapabilityCoreTests
    {
        private readonly ITestOutputHelper _output;
        private static long s_sink;

        public ExpectationCapabilityCoreTests(ITestOutputHelper output)
        {
            _output = output;
        }

        // ── 测试用领域值类型（无生产语义，只做契约探针）────────────────────

        private readonly struct ProbeInput
        {
            public readonly bool Valid;
            public readonly EccOutcome Outcome;
            public readonly EccReason Reason;
            public readonly int Witness;
            public readonly int Residual;
            public readonly int DemandUnits;

            public ProbeInput(bool valid, EccOutcome outcome, EccReason reason,
                int witness, int residual, int demandUnits)
            {
                Valid = valid;
                Outcome = outcome;
                Reason = reason;
                Witness = witness;
                Residual = residual;
                DemandUnits = demandUnits;
            }
        }

        private readonly struct ProbeDemand
        {
            public readonly int Units;
            public readonly double TickSeconds;
            public readonly double DtSeconds;
            public readonly bool Hold;

            public ProbeDemand(int units, double tickSeconds, double dtSeconds, bool hold)
            {
                Units = units;
                TickSeconds = tickSeconds;
                DtSeconds = dtSeconds;
                Hold = hold;
            }
        }

        private readonly struct ProbeWitness
        {
            public readonly int Value;
            public readonly int Units;
            public readonly double TickSeconds;
            public readonly double DtSeconds;
            public readonly bool Hold;

            public ProbeWitness(int value, int units, double tickSeconds, double dtSeconds, bool hold)
            {
                Value = value;
                Units = units;
                TickSeconds = tickSeconds;
                DtSeconds = dtSeconds;
                Hold = hold;
            }
        }

        private readonly struct ProbeResidual
        {
            public readonly int Value;

            public ProbeResidual(int value)
            {
                Value = value;
            }
        }

        /// <summary>
        /// 契约探针 Kernel：Valid 直接给出合法性/原因；Demand/Cover 在非法输入上调用即抛，
        /// 用来证明非法路径不会偷偷执行需求换算或覆盖判定。
        /// </summary>
        private struct ProbeKernel : IEccKernel<ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>
        {
            public static bool Valid(in ProbeInput input, in EccContext ctx, out EccReason why)
            {
                why = input.Reason;
                return input.Valid;
            }

            public static ProbeDemand Demand(in ProbeInput input, in EccContext ctx)
            {
                if (!input.Valid)
                    throw new InvalidOperationException("Demand 不得在非法输入上调用");
                return new ProbeDemand(input.DemandUnits, ctx.TickSeconds, ctx.DtSeconds, ctx.Hold);
            }

            public static EccCoverage<ProbeWitness, ProbeResidual> Cover(
                in ProbeInput input, in ProbeDemand demand, in EccContext ctx)
            {
                if (!input.Valid)
                    throw new InvalidOperationException("Cover 不得在非法输入上调用");
                if (demand.TickSeconds != ctx.TickSeconds
                    || demand.DtSeconds != ctx.DtSeconds
                    || demand.Hold != ctx.Hold)
                    throw new InvalidOperationException("Demand 与 Cover 收到的 EccContext 不一致");

                if (input.Outcome == EccOutcome.Reject || input.Outcome == EccOutcome.Exit)
                    return new EccCoverage<ProbeWitness, ProbeResidual>(input.Outcome, input.Reason, default, default);

                return new EccCoverage<ProbeWitness, ProbeResidual>(
                    input.Outcome,
                    input.Reason,
                    new ProbeWitness(input.Witness + demand.Units, demand.Units,
                        demand.TickSeconds, demand.DtSeconds, demand.Hold),
                    new ProbeResidual(input.Residual));
            }
        }

        /// <summary>同一组类型参数下的第二个闭合 Kernel：用来确认静态泛型分派没有串线。</summary>
        private struct AlternateKernel : IEccKernel<ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>
        {
            public static bool Valid(in ProbeInput input, in EccContext ctx, out EccReason why)
            {
                why = EccReason.None;
                return input.Valid;
            }

            public static ProbeDemand Demand(in ProbeInput input, in EccContext ctx)
            {
                if (!input.Valid)
                    throw new InvalidOperationException("Demand 不得在非法输入上调用");
                return new ProbeDemand(input.DemandUnits + 100, ctx.TickSeconds, ctx.DtSeconds, ctx.Hold);
            }

            public static EccCoverage<ProbeWitness, ProbeResidual> Cover(
                in ProbeInput input, in ProbeDemand demand, in EccContext ctx)
            {
                if (!input.Valid)
                    throw new InvalidOperationException("Cover 不得在非法输入上调用");
                return new EccCoverage<ProbeWitness, ProbeResidual>(
                    EccOutcome.Partial,
                    EccReason.PartialCapability,
                    new ProbeWitness(input.Witness + demand.Units, demand.Units,
                        demand.TickSeconds, demand.DtSeconds, demand.Hold),
                    new ProbeResidual(input.Residual + 7));
            }
        }

        /// <summary>计数 Kernel：证明合法路径各调用一次 Demand/Cover，且上下文原样转发。</summary>
        private struct CountingKernel : IEccKernel<ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>
        {
            private static int s_demandCalls;
            private static int s_coverCalls;

            public static int DemandCalls => s_demandCalls;
            public static int CoverCalls => s_coverCalls;

            public static void ResetCounters()
            {
                s_demandCalls = 0;
                s_coverCalls = 0;
            }

            public static bool Valid(in ProbeInput input, in EccContext ctx, out EccReason why)
                => ProbeKernel.Valid(in input, in ctx, out why);

            public static ProbeDemand Demand(in ProbeInput input, in EccContext ctx)
            {
                s_demandCalls++;
                return ProbeKernel.Demand(in input, in ctx);
            }

            public static EccCoverage<ProbeWitness, ProbeResidual> Cover(
                in ProbeInput input, in ProbeDemand demand, in EccContext ctx)
            {
                s_coverCalls++;
                return ProbeKernel.Cover(in input, in demand, in ctx);
            }
        }

        // ── 四类合法结果与透传 ───────────────────────────────────────────

        [Fact]
        public void Resolve_ValidFull_ReturnsCoverVerbatim()
        {
            var input = new ProbeInput(true, EccOutcome.Full, EccReason.WithinCapability, 11, 0, 3);
            var ctx = new EccContext(10.0, 0.5, false);

            EccCoverage<ProbeWitness, ProbeResidual> result =
                Ecc.Resolve<ProbeKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);

            Assert.Equal(EccOutcome.Full, result.Outcome);
            Assert.Equal(EccReason.WithinCapability, result.Reason);
            Assert.Equal(14, result.Witness.Value);
            Assert.Equal(3, result.Witness.Units);
            Assert.Equal(10.0, result.Witness.TickSeconds);
            Assert.Equal(0.5, result.Witness.DtSeconds);
            Assert.False(result.Witness.Hold);
            Assert.Equal(0, result.Residual.Value);
        }

        [Fact]
        public void Resolve_ValidPartial_PreservesWitnessAndResidual()
        {
            var input = new ProbeInput(true, EccOutcome.Partial, EccReason.PartialCapability, 20, 7, 4);
            var ctx = new EccContext(12.25, 2.0, true);

            EccCoverage<ProbeWitness, ProbeResidual> result =
                Ecc.Resolve<ProbeKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);

            Assert.Equal(EccOutcome.Partial, result.Outcome);
            Assert.Equal(EccReason.PartialCapability, result.Reason);
            Assert.Equal(24, result.Witness.Value);
            Assert.Equal(4, result.Witness.Units);
            Assert.Equal(12.25, result.Witness.TickSeconds);
            Assert.Equal(2.0, result.Witness.DtSeconds);
            Assert.True(result.Witness.Hold);
            Assert.Equal(7, result.Residual.Value);
        }

        [Fact]
        public void Resolve_ValidReject_IsExplicitRejectWithEmptyPayload()
        {
            var input = new ProbeInput(true, EccOutcome.Reject, EccReason.NoCapability, 99, 99, 3);
            var ctx = new EccContext(1.0, 1.0, false);

            EccCoverage<ProbeWitness, ProbeResidual> result =
                Ecc.Resolve<ProbeKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);

            Assert.Equal(EccOutcome.Reject, result.Outcome);
            Assert.Equal(EccReason.NoCapability, result.Reason);
            Assert.Equal(0, result.Witness.Value);
            Assert.Equal(0, result.Residual.Value);
        }

        [Fact]
        public void Resolve_ValidExit_IsExplicitExitWithEmptyPayload()
        {
            var input = new ProbeInput(true, EccOutcome.Exit, EccReason.Invalidated, 99, 99, 3);
            var ctx = new EccContext(1.0, 1.0, true);

            EccCoverage<ProbeWitness, ProbeResidual> result =
                Ecc.Resolve<ProbeKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);

            Assert.Equal(EccOutcome.Exit, result.Outcome);
            Assert.Equal(EccReason.Invalidated, result.Reason);
            Assert.Equal(0, result.Witness.Value);
            Assert.Equal(0, result.Residual.Value);
        }

        // ── 非法输入：Hold 映射 / 原因透传 / 不执行 Demand/Cover ─────────

        [Theory]
        [InlineData(false, (int)EccReason.NotAdmissible, (int)EccOutcome.Reject)]
        [InlineData(true, (int)EccReason.Invalidated, (int)EccOutcome.Exit)]
        [InlineData(false, (int)EccReason.ModelInvalid, (int)EccOutcome.Reject)]
        [InlineData(true, (int)EccReason.Cancelled, (int)EccOutcome.Exit)]
        public void Resolve_Invalid_MapsByHold_AndNeverCallsDemandOrCover(
            bool hold, int reasonValue, int expectedValue)
        {
            EccReason reason = (EccReason)reasonValue;
            EccOutcome expected = (EccOutcome)expectedValue;
            var input = new ProbeInput(false, EccOutcome.Full, reason, 99, 99, 3);
            var ctx = new EccContext(3.0, 0.5, hold);

            EccCoverage<ProbeWitness, ProbeResidual> result =
                Ecc.Resolve<ProbeKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);

            Assert.Equal(expected, result.Outcome);
            Assert.Equal(reason, result.Reason);
            Assert.Equal(0, result.Witness.Value);
            Assert.Equal(0, result.Residual.Value);
        }

        [Fact]
        public void Resolve_InvalidEntry_DoesNotCallDemandOrCover()
        {
            // ProbeKernel 的 Demand/Cover 在非法输入上会抛异常；本用例能返回即证明二者都没被调用。
            var input = new ProbeInput(false, EccOutcome.Full, EccReason.NotApplicable, 1, 2, 3);
            var ctx = new EccContext(0.0, 0.5, false);

            EccCoverage<ProbeWitness, ProbeResidual> result =
                Ecc.Resolve<ProbeKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);

            Assert.Equal(EccOutcome.Reject, result.Outcome);
            Assert.Equal(EccReason.NotApplicable, result.Reason);
        }

        // ── 合法路径：一次 Demand / 一次 Cover / 上下文转发 ──────────────

        [Fact]
        public void Resolve_Valid_CallsDemandAndCoverOnce_AndForwardsContext()
        {
            CountingKernel.ResetCounters();
            var input = new ProbeInput(true, EccOutcome.Partial, EccReason.PartialCapability, 5, 2, 9);
            var ctx = new EccContext(123.5, 0.25, true);

            EccCoverage<ProbeWitness, ProbeResidual> result =
                Ecc.Resolve<CountingKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);

            Assert.Equal(1, CountingKernel.DemandCalls);
            Assert.Equal(1, CountingKernel.CoverCalls);
            Assert.Equal(EccOutcome.Partial, result.Outcome);
            Assert.Equal(14, result.Witness.Value);
            Assert.Equal(9, result.Witness.Units);
            Assert.Equal(123.5, result.Witness.TickSeconds);
            Assert.Equal(0.25, result.Witness.DtSeconds);
            Assert.True(result.Witness.Hold);
            Assert.Equal(2, result.Residual.Value);
        }

        [Fact]
        public void Context_ConstructorStoresFieldsVerbatim()
        {
            var ctx = new EccContext(7.25, 0.125, true);

            Assert.Equal(7.25, ctx.TickSeconds);
            Assert.Equal(0.125, ctx.DtSeconds);
            Assert.True(ctx.Hold);
        }

        // ── 静态泛型特化：两个闭合 Kernel 同类型参数不串线 ───────────────

        [Fact]
        public void Resolve_StaticGenericKernel_SpecializesPerClosedKernel()
        {
            var input = new ProbeInput(true, EccOutcome.Full, EccReason.WithinCapability, 10, 1, 4);
            var ctx = new EccContext(5.0, 2.0, false);

            EccCoverage<ProbeWitness, ProbeResidual> first = ResolveWith<ProbeKernel>(in input, in ctx);
            EccCoverage<ProbeWitness, ProbeResidual> second = ResolveWith<AlternateKernel>(in input, in ctx);

            Assert.Equal(EccOutcome.Full, first.Outcome);
            Assert.Equal(EccReason.WithinCapability, first.Reason);
            Assert.Equal(14, first.Witness.Value);
            Assert.Equal(1, first.Residual.Value);

            Assert.Equal(EccOutcome.Partial, second.Outcome);
            Assert.Equal(EccReason.PartialCapability, second.Reason);
            Assert.Equal(114, second.Witness.Value);
            Assert.Equal(8, second.Residual.Value);
        }

        private static EccCoverage<ProbeWitness, ProbeResidual> ResolveWith<TKernel>(
            in ProbeInput input, in EccContext ctx)
            where TKernel : struct, IEccKernel<ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>
        {
            return Ecc.Resolve<TKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);
        }

        // ── 零托管堆分配（预热后）────────────────────────────────────────

        [Fact]
        public void Resolve_ValidAndInvalidPaths_DoNotAllocateOnManagedHeap()
        {
            var valid = new ProbeInput(true, EccOutcome.Partial, EccReason.PartialCapability, 5, 2, 3);
            var invalid = new ProbeInput(false, EccOutcome.Full, EccReason.NotAdmissible, 0, 0, 0);
            var ctx = new EccContext(1.0, 0.5, true);

            // 预热：触发 JIT、静态初始化与分级优化，不计入测量。
            _ = MeasureAllocatedBytes(in valid, in ctx, 50_000);
            _ = MeasureAllocatedBytes(in invalid, in ctx, 50_000);

            long validBytes = MeasureAllocatedBytes(in valid, in ctx, 100_000);
            long invalidBytes = MeasureAllocatedBytes(in invalid, in ctx, 100_000);

            Assert.Equal(0L, validBytes);
            Assert.Equal(0L, invalidBytes);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long MeasureAllocatedBytes(in ProbeInput input, in EccContext ctx, int iterations)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long checksum = 0;

            for (int i = 0; i < iterations; i++)
            {
                EccCoverage<ProbeWitness, ProbeResidual> result =
                    Ecc.Resolve<ProbeKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in input, in ctx);
                checksum += result.Witness.Value + result.Residual.Value
                    + (int)result.Outcome + (int)result.Reason;
            }

            long after = GC.GetAllocatedBytesForCurrentThread();
            s_sink = checksum;
            return after - before;
        }

        // ── bench：泛型 Resolve 对比同契约静态直接调用 ──────────────────

        [Fact]
        public void Resolve_GenericDispatch_StaysWithinDirectCallBudget()
        {
            var input = new ProbeInput(true, EccOutcome.Partial, EccReason.PartialCapability, 5, 2, 3);
            var ctx = new EccContext(1.5, 0.5, true);

            const int WarmupIterations = 500_000;
            const int MeasureIterations = 4_000_000;

            s_sink = MeasureDirect(in input, in ctx, WarmupIterations);
            s_sink = MeasureGeneric(in input, in ctx, WarmupIterations);

            long bestDirect = long.MaxValue;
            long bestGeneric = long.MaxValue;
            for (int trial = 0; trial < 5; trial++)
            {
                long directTicks;
                long genericTicks;
                if ((trial & 1) == 0)
                {
                    directTicks = TimeDirect(in input, in ctx, MeasureIterations);
                    genericTicks = TimeGeneric(in input, in ctx, MeasureIterations);
                }
                else
                {
                    genericTicks = TimeGeneric(in input, in ctx, MeasureIterations);
                    directTicks = TimeDirect(in input, in ctx, MeasureIterations);
                }

                if (directTicks < bestDirect) bestDirect = directTicks;
                if (genericTicks < bestGeneric) bestGeneric = genericTicks;
            }

            double directMs = bestDirect * 1000.0 / Stopwatch.Frequency;
            double genericMs = bestGeneric * 1000.0 / Stopwatch.Frequency;
            double ratio = (double)bestGeneric / bestDirect;
            _output.WriteLine(
                $"ECC-0 bench（{MeasureIterations} 次/轮，5 轮取优）：直接调用 {directMs:F2} ms，" +
                $"泛型 Resolve {genericMs:F2} ms，比值 {ratio:F3}");

            // 契约要求：静态泛型走特化路径，不引入数量级开销。允许 2 倍 + 2 ms 的机器噪声余量。
            long budget = bestDirect * 2 + Stopwatch.Frequency / 500;
            Assert.True(bestGeneric <= budget,
                $"泛型 Resolve 的耗时超出同契约静态直调预算：直接 {directMs:F2} ms，" +
                $"泛型 {genericMs:F2} ms，比值 {ratio:F3}（若持续超标，按交接改用同契约静态直调）");
            Assert.True(s_sink != long.MinValue);   // 防止 bench 结果被 JIT 当作无用计算消除
        }

        private static long TimeGeneric(in ProbeInput input, in EccContext ctx, int iterations)
        {
            long start = Stopwatch.GetTimestamp();
            long checksum = MeasureGeneric(in input, in ctx, iterations);
            long elapsed = Stopwatch.GetTimestamp() - start;
            s_sink ^= checksum;
            return elapsed;
        }

        private static long TimeDirect(in ProbeInput input, in EccContext ctx, int iterations)
        {
            long start = Stopwatch.GetTimestamp();
            long checksum = MeasureDirect(in input, in ctx, iterations);
            long elapsed = Stopwatch.GetTimestamp() - start;
            s_sink ^= checksum;
            return elapsed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long MeasureGeneric(in ProbeInput input, in EccContext ctx, int iterations)
        {
            long checksum = 0;
            for (int i = 0; i < iterations; i++)
            {
                // 每轮改变需求值，避免 JIT 把不变量计算整体提到循环外。
                var current = new ProbeInput(input.Valid, input.Outcome, input.Reason,
                    input.Witness, input.Residual, (input.DemandUnits + i) & 1023);
                EccCoverage<ProbeWitness, ProbeResidual> result =
                    Ecc.Resolve<ProbeKernel, ProbeInput, ProbeDemand, ProbeWitness, ProbeResidual>(in current, in ctx);
                checksum += result.Witness.Value + result.Residual.Value
                    + (int)result.Outcome + (int)result.Reason;
            }
            return checksum;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long MeasureDirect(in ProbeInput input, in EccContext ctx, int iterations)
        {
            long checksum = 0;
            for (int i = 0; i < iterations; i++)
            {
                var current = new ProbeInput(input.Valid, input.Outcome, input.Reason,
                    input.Witness, input.Residual, (input.DemandUnits + i) & 1023);
                EccCoverage<ProbeWitness, ProbeResidual> result = ResolveDirect(in current, in ctx);
                checksum += result.Witness.Value + result.Residual.Value
                    + (int)result.Outcome + (int)result.Reason;
            }
            return checksum;
        }

        /// <summary>与 Ecc.Resolve 同契约的静态直接调用（bench 对照，不是生产实现）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static EccCoverage<ProbeWitness, ProbeResidual> ResolveDirect(in ProbeInput input, in EccContext ctx)
        {
            if (!ProbeKernel.Valid(in input, in ctx, out EccReason why))
                return new EccCoverage<ProbeWitness, ProbeResidual>(
                    ctx.Hold ? EccOutcome.Exit : EccOutcome.Reject, why, default, default);

            ProbeDemand demand = ProbeKernel.Demand(in input, in ctx);
            return ProbeKernel.Cover(in input, in demand, in ctx);
        }
    }
}
