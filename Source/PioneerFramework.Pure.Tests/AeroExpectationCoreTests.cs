using PioneerFramework;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// ECC 气动 E_model 纯内核（2026-12-24）：表/几何版本/大气热力学/质量/音速/Mach 表界任一项失败
    /// ⇒ `ModelInvalid`；`Ecc.Resolve` 按 `Hold` 映射为 Exit（已持有手动/SAS 目标）或 Reject（入场/一次性）。
    /// </summary>
    public class AeroExpectationCoreTests
    {
        private static AeroModelInput Valid() => new(true, true, true, 1800.0, 340.3, 0.5, 0.0, 5.0);

        private static AeroModelInput Invalid(string kind) => kind switch
        {
            "TableMissing" => new AeroModelInput(false, true, true, 1800.0, 340.3, 0.5, 0.0, 5.0),
            "TableStale" => new AeroModelInput(true, false, true, 1800.0, 340.3, 0.5, 0.0, 5.0),
            "NoThermo" => new AeroModelInput(true, true, false, 1800.0, 340.3, 0.5, 0.0, 5.0),
            "MassZero" => new AeroModelInput(true, true, true, 0.0, 340.3, 0.5, 0.0, 5.0),
            "MassNaN" => new AeroModelInput(true, true, true, double.NaN, 340.3, 0.5, 0.0, 5.0),
            "SoundZero" => new AeroModelInput(true, true, true, 1800.0, 0.0, 0.5, 0.0, 5.0),
            "MachBelow" => new AeroModelInput(true, true, true, 1800.0, 340.3, -0.01, 0.0, 5.0),
            "MachAbove" => new AeroModelInput(true, true, true, 1800.0, 340.3, 5.01, 0.0, 5.0),
            "MachNaN" => new AeroModelInput(true, true, true, 1800.0, 340.3, double.NaN, 0.0, 5.0),
            _ => throw new System.ArgumentOutOfRangeException(nameof(kind)),
        };

        private static EccCoverage<double, double> Resolve(in AeroModelInput input, bool hold)
        {
            var ctx = new EccContext(10.0, 1.0 / 30.0, hold);
            return Ecc.Resolve<AeroModelKernel, AeroModelInput, double, double, double>(in input, in ctx);
        }

        [Fact]
        public void ValidInput_Full_WithWitnessOneAndNoResidual()
        {
            var input = Valid();
            var coverage = Resolve(in input, hold: false);
            Assert.Equal(EccOutcome.Full, coverage.Outcome);
            Assert.Equal(EccReason.WithinCapability, coverage.Reason);
            Assert.Equal(1.0, coverage.Witness);
            Assert.Equal(0.0, coverage.Residual);
        }

        [Fact]
        public void ValidInput_AtMachBoundaries_IsFull()
        {
            var atZero = new AeroModelInput(true, true, true, 1800.0, 340.3, 0.0, 0.0, 5.0);
            var atMax = new AeroModelInput(true, true, true, 1800.0, 340.3, 5.0, 0.0, 5.0);
            Assert.Equal(EccOutcome.Full, Resolve(in atZero, hold: false).Outcome);
            Assert.Equal(EccOutcome.Full, Resolve(in atMax, hold: false).Outcome);
        }

        [Theory]
        [InlineData("TableMissing")]
        [InlineData("TableStale")]
        [InlineData("NoThermo")]
        [InlineData("MassZero")]
        [InlineData("MassNaN")]
        [InlineData("SoundZero")]
        [InlineData("MachBelow")]
        [InlineData("MachAbove")]
        [InlineData("MachNaN")]
        public void InvalidInput_RejectsOnEntry_AndExitsWhenHeld(string kind)
        {
            var input = Invalid(kind);
            var entry = Resolve(in input, hold: false);
            Assert.Equal(EccOutcome.Reject, entry.Outcome);
            Assert.Equal(EccReason.ModelInvalid, entry.Reason);
            Assert.Equal(0.0, entry.Witness);
            Assert.Equal(0.0, entry.Residual);

            var held = Resolve(in input, hold: true);
            Assert.Equal(EccOutcome.Exit, held.Outcome);
            Assert.Equal(EccReason.ModelInvalid, held.Reason);
        }
    }
}
