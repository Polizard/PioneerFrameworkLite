using System;
using System.Runtime.CompilerServices;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// **ECC-2 解析悬浮纯内核测试**（2026-12-21）：
    /// · Valid 与 CanHover 的许可判据/原因优先级同源；
    /// · Demand = m·g·dt/ve（质量）与 m·g/ve（速率）；
    /// · Full / Partial / Exit / Reject 与见证/残差；
    /// · 持有中无效与零需求不被伪装成成功。
    /// </summary>
    public class HoverExpectationCoreTests
    {
        private static AnalyticHoverInput Input(
            bool hasBody = true, bool aboveSurface = true, bool transfer = false, bool combat = false,
            float ve = 3000f, double mass = 1200.0, double g = 8.0, double capability = 0.0)
            => new AnalyticHoverInput(hasBody, aboveSurface, transfer, combat, ve, mass, g, capability);

        [Theory]
        [InlineData(true, true, false, false, 3000f, true, (int)EccReason.None)]
        [InlineData(false, true, false, false, 3000f, false, (int)EccReason.NotApplicable)]
        [InlineData(true, false, false, false, 3000f, false, (int)EccReason.Invalidated)]
        [InlineData(true, true, true, false, 3000f, false, (int)EccReason.Conflict)]
        [InlineData(true, true, false, true, 3000f, false, (int)EccReason.NotAdmissible)]
        [InlineData(true, true, false, false, 0f, false, (int)EccReason.NoCapability)]
        // 优先级与 CanHover 原顺序一致：无天体 > 地表以下 > 搬运中 > 交战 > 无 ve。
        [InlineData(false, false, true, true, 0f, false, (int)EccReason.NotApplicable)]
        [InlineData(true, false, true, true, 0f, false, (int)EccReason.Invalidated)]
        [InlineData(true, true, true, true, 0f, false, (int)EccReason.Conflict)]
        [InlineData(true, true, false, true, 0f, false, (int)EccReason.NotAdmissible)]
        public void Validate_Analytic_MatchesCanHoverTruthTableAndPriority(
            bool hasBody, bool aboveSurface, bool transfer, bool combat, float ve,
            bool expected, int reasonValue)
        {
            var input = Input(hasBody, aboveSurface, transfer, combat, ve);
            bool ok = HoverExpectation.Validate(in input, analytic: true, out EccReason why);

            Assert.Equal(expected, ok);
            Assert.Equal((EccReason)reasonValue, why);
        }

        [Fact]
        public void Validate_Physical_AllowsNoFullVectorWithWarning_AndCombatDoesNotBlock()
        {
            var noVector = Input(ve: 0f, combat: true);
            Assert.True(HoverExpectation.Validate(in noVector, analytic: false, out EccReason why));
            Assert.Equal(EccReason.NoCapability, why);

            var combat = Input(combat: true, ve: 3000f);
            Assert.True(HoverExpectation.Validate(in combat, analytic: false, out why));
            Assert.Equal(EccReason.None, why);

            var transfer = Input(transfer: true);
            Assert.False(HoverExpectation.Validate(in transfer, analytic: false, out why));
            Assert.Equal(EccReason.Conflict, why);
        }

        [Fact]
        public void PermissionValid_UsesOnlyPermissionSubset()
        {
            var noVector = Input(ve: 0f);
            Assert.True(HoverExpectation.PermissionValid(in noVector, out EccReason why));
            Assert.Equal(EccReason.None, why);

            var combat = Input(combat: true, ve: 0f);
            Assert.False(HoverExpectation.PermissionValid(in combat, out why));
            Assert.Equal(EccReason.NotAdmissible, why);
        }

        [Fact]
        public void Demand_IsMassTimesGravityDtOverVe()
        {
            var input = Input(mass: 1200.0, g: 8.0, ve: 3000f);
            var ctx = new EccContext(0.0, 2.0, true);
            AnalyticHoverDemand demand = AnalyticHoverKernel.Demand(in input, in ctx);

            double dv = 8.0 * 2.0;
            Assert.Equal(1200.0 * dv / 3000.0, demand.PropellantMassKg, 12);
            Assert.Equal(1200.0 * 8.0 / 3000.0, demand.PropellantRateKgPerSec, 12);
        }

        [Fact]
        public void Resolve_Full_WhenPaidEnough_ReturnsWitnessAndZeroResidual()
        {
            var input = Input(capability: 6.4);
            var ctx = new EccContext(0.0, 2.0, true);

            EccCoverage<AnalyticHoverWitness, double> result =
                Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                    AnalyticHoverWitness, double>(in input, in ctx);

            Assert.Equal(EccOutcome.Full, result.Outcome);
            Assert.Equal(EccReason.WithinCapability, result.Reason);
            Assert.Equal(6.4, result.Witness.PropellantMassKg, 12);
            Assert.Equal(3.2, result.Witness.PropellantRateKgPerSec, 12);
            Assert.Equal(0.0, result.Residual, 12);
        }

        [Fact]
        public void Resolve_Partial_WhenUnderpaid_CarriesWitnessAndResidual()
        {
            var input = Input(capability: 3.2);
            var ctx = new EccContext(0.0, 2.0, true);

            EccCoverage<AnalyticHoverWitness, double> result =
                Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                    AnalyticHoverWitness, double>(in input, in ctx);

            Assert.Equal(EccOutcome.Partial, result.Outcome);
            Assert.Equal(EccReason.PartialCapability, result.Reason);
            Assert.Equal(3.2, result.Witness.PropellantMassKg, 12);
            Assert.Equal(3.2, result.Residual, 12);
        }

        [Fact]
        public void Resolve_NoPaid_IsExitWhenHeld_RejectWhenEntry()
        {
            var input = Input(capability: 0.0);
            var held = new EccContext(0.0, 2.0, true);
            var entry = new EccContext(0.0, 2.0, false);

            var a = Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                AnalyticHoverWitness, double>(in input, in held);
            var b = Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                AnalyticHoverWitness, double>(in input, in entry);

            Assert.Equal(EccOutcome.Exit, a.Outcome);
            Assert.Equal(EccReason.NoCapability, a.Reason);
            Assert.Equal(6.4, a.Residual, 12);
            Assert.Equal(EccOutcome.Reject, b.Outcome);
            Assert.Equal(EccReason.NoCapability, b.Reason);
        }

        [Fact]
        public void Resolve_InvalidPermission_IsExitWhenHeld()
        {
            var input = Input(combat: true, capability: 6.4);
            var ctx = new EccContext(0.0, 2.0, true);

            var result = Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                AnalyticHoverWitness, double>(in input, in ctx);

            Assert.Equal(EccOutcome.Exit, result.Outcome);
            Assert.Equal(EccReason.NotAdmissible, result.Reason);
            Assert.Equal(0.0, result.Witness.PropellantMassKg);
        }

        [Fact]
        public void Resolve_ZeroDemand_IsModelInvalid_NotFreeSuccess()
        {
            var input = Input(g: 0.0, capability: 1.0);
            var held = new EccContext(0.0, 2.0, true);
            var entry = new EccContext(0.0, 2.0, false);

            var a = Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                AnalyticHoverWitness, double>(in input, in held);
            var b = Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                AnalyticHoverWitness, double>(in input, in entry);

            Assert.Equal(EccOutcome.Exit, a.Outcome);
            Assert.Equal(EccReason.ModelInvalid, a.Reason);
            Assert.Equal(EccOutcome.Reject, b.Outcome);
            Assert.Equal(EccReason.ModelInvalid, b.Reason);
        }

        [Fact]
        public void Resolve_SubToleranceShortfall_IsFull_NotPartial()
        {
            var input = Input(capability: 6.4 - 1e-9);
            var ctx = new EccContext(0.0, 2.0, true);

            var result = Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                AnalyticHoverWitness, double>(in input, in ctx);

            Assert.Equal(EccOutcome.Full, result.Outcome);
        }

        private static long s_sink;

        [Fact]
        public void Resolve_DoesNotAllocateOnManagedHeap()
        {
            var input = Input(capability: 6.4);
            var ctx = new EccContext(0.0, 2.0, true);
            _ = MeasureAllocations(in input, in ctx, 20_000);
            Assert.Equal(0L, MeasureAllocations(in input, in ctx, 100_000));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long MeasureAllocations(in AnalyticHoverInput input, in EccContext ctx, int iterations)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            double checksum = 0.0;
            for (int i = 0; i < iterations; i++)
            {
                var result = Ecc.Resolve<AnalyticHoverKernel, AnalyticHoverInput, AnalyticHoverDemand,
                    AnalyticHoverWitness, double>(in input, in ctx);
                checksum += result.Witness.PropellantMassKg + result.Residual
                    + (int)result.Outcome + (int)result.Reason;
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            s_sink = (long)checksum;
            return after - before;
        }
    }
}
