using System;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// ECC-5 期望/交付/残差记录与终端指标账本：聚合正确、目标验收/超支不掩盖、
    /// 生产热循环零分配；基准只打印，不设跨机器硬阈值。
    /// </summary>
    public class ExpectationLedgerCoreTests
    {
        private readonly ITestOutputHelper _output;

        public ExpectationLedgerCoreTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void RecordExpectation_AggregatesOutcomesDemandDeliveryResidual()
        {
            var ledger = new ExpectationLedger();
            ledger.RecordExpectation(new ExpectationSample(1.0, EccOutcome.Full,
                EccReason.WithinCapability, demand: 10.0, delivered: 10.0, residual: 0.0));
            ledger.RecordExpectation(new ExpectationSample(2.0, EccOutcome.Partial,
                EccReason.PartialCapability, demand: 4.0, delivered: 2.0, residual: 2.0));
            ledger.RecordExpectation(new ExpectationSample(3.0, EccOutcome.Reject,
                EccReason.NoCapability, demand: 3.0, delivered: 0.0, residual: 3.0));
            ledger.RecordExpectation(new ExpectationSample(4.0, EccOutcome.Exit,
                EccReason.Invalidated, demand: 0.0, delivered: 0.0, residual: 0.0));

            Assert.Equal(4, ledger.Samples);
            Assert.Equal(1, ledger.FullCount);
            Assert.Equal(1, ledger.PartialCount);
            Assert.Equal(1, ledger.RejectCount);
            Assert.Equal(1, ledger.ExitCount);
            Assert.Equal(17.0, ledger.DemandTotal);
            Assert.Equal(12.0, ledger.DeliveredTotal);
            Assert.Equal(5.0, ledger.ResidualTotal);
            Assert.Equal(3.0, ledger.ResidualMax);
        }

        [Fact]
        public void RecordTerminal_TracksGoalAcceptanceAndMaxima()
        {
            var ledger = new ExpectationLedger();
            ledger.RecordTerminal(distanceErrorMeters: 120.0, relativeSpeedMps: 0.8, met: true);
            ledger.RecordTerminal(distanceErrorMeters: 2400.0, relativeSpeedMps: 12.0, met: false);
            ledger.RecordGoal(met: true);

            Assert.Equal(2, ledger.GoalsMet);
            Assert.Equal(1, ledger.GoalsMissed);
            Assert.Equal(2400.0, ledger.TerminalErrorMax);
            Assert.Equal(12.0, ledger.TerminalRelativeSpeedMax);
        }

        [Fact]
        public void RecordDeltaV_CountsOnlyPositiveOverspend()
        {
            var ledger = new ExpectationLedger();
            ledger.RecordDeltaV(commandedDv: 100.0, deliveredDv: 105.0);
            ledger.RecordDeltaV(commandedDv: 100.0, deliveredDv: 90.0);
            ledger.RecordDeltaV(commandedDv: 50.0, deliveredDv: 60.0);

            Assert.Equal(15.0, ledger.DeltaVOverspendTotal);
            Assert.Equal(10.0, ledger.DeltaVOverspendMax);
        }

        [Fact]
        public void RecordCorrectionAndSwitch_TracksCountsAndMaxJump()
        {
            var ledger = new ExpectationLedger();
            ledger.RecordCorrection();
            ledger.RecordCorrection();
            ledger.RecordSwitch(0.0);
            ledger.RecordSwitch(2.5);
            ledger.RecordSwitch(1.0);

            Assert.Equal(2, ledger.Corrections);
            Assert.Equal(3, ledger.Switches);
            Assert.Equal(2.5, ledger.SwitchJumpMax);
        }

        [Fact]
        public void RecordExpectation_HotLoop_AllocatesZeroBytesAfterWarmup()
        {
            var ledger = new ExpectationLedger();
            var sample = new ExpectationSample(1.0, EccOutcome.Partial,
                EccReason.PartialCapability, demand: 4.0, delivered: 2.0, residual: 2.0);
            for (int i = 0; i < 1_000; i++) ledger.RecordExpectation(in sample);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1_000_000; i++) ledger.RecordExpectation(in sample);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0, allocated);
            Assert.Equal(1_001_000, ledger.Samples);
        }

        [Fact]
        public void Benchmark_RecordExpectation_ReportsPerSampleCost()
        {
            const int iterations = 1_000_000;
            var ledger = new ExpectationLedger();
            var sample = new ExpectationSample(1.0, EccOutcome.Full,
                EccReason.WithinCapability, demand: 1.0, delivered: 1.0, residual: 0.0);
            for (int i = 0; i < 10_000; i++) ledger.RecordExpectation(in sample);

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++) ledger.RecordExpectation(in sample);
            sw.Stop();

            double nsPerRecord = sw.Elapsed.TotalNanoseconds / iterations;
            _output.WriteLine($"ExpectationLedger.RecordExpectation: {nsPerRecord:F2} ns/record, " +
                              $"{iterations} records, samples={ledger.Samples}");
            Assert.Equal(1_010_000, ledger.Samples);
        }
    }
}
