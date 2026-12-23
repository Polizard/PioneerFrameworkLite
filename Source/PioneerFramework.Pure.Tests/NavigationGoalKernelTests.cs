using PioneerFramework;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// ECC-6 统一内核化试点：导航目标 G 经 Ecc.Resolve 返回完整的
    /// Outcome/Reason/Witness/Residual，且 GoalSatisfied 与 Full 判定逐位同义。
    /// </summary>
    public class NavigationGoalKernelTests
    {
        [Fact]
        public void ResolveGoal_TargetFrameBound_IsFullWithNoResidual()
        {
            var coverage = NavigationExpectationCore.ResolveGoal(inTargetFrame: true, bound: true);

            Assert.Equal(EccOutcome.Full, coverage.Outcome);
            Assert.Equal(EccReason.TargetMet, coverage.Reason);
            Assert.True(coverage.Witness);
            Assert.Equal(0.0, coverage.Residual);
        }

        [Fact]
        public void ResolveGoal_TargetFrameUnbound_IsPartialWithExplicitResidual()
        {
            var coverage = NavigationExpectationCore.ResolveGoal(inTargetFrame: true, bound: false);

            Assert.Equal(EccOutcome.Partial, coverage.Outcome);
            Assert.Equal(EccReason.PartialCapability, coverage.Reason);
            Assert.False(coverage.Witness);
            Assert.Equal(1.0, coverage.Residual);
        }

        [Fact]
        public void ResolveGoal_OutsideTargetFrame_IsRejectNotApplicableWithEmptyPayload()
        {
            var coverage = NavigationExpectationCore.ResolveGoal(inTargetFrame: false, bound: true);

            Assert.Equal(EccOutcome.Reject, coverage.Outcome);
            Assert.Equal(EccReason.NotApplicable, coverage.Reason);
            Assert.False(coverage.Witness);
            Assert.Equal(0.0, coverage.Residual);
        }

        [Fact]
        public void EccResolve_NotTargetFrame_WithHoldMapsToExit()
        {
            var input = new NavigationGoalInput(inTargetFrame: false, bound: true);
            var ctx = new EccContext(0.0, 0.1, hold: true);
            var coverage = Ecc.Resolve<NavigationGoalKernel, NavigationGoalInput, double, bool, double>(
                in input, in ctx);

            Assert.Equal(EccOutcome.Exit, coverage.Outcome);
            Assert.Equal(EccReason.NotApplicable, coverage.Reason);
            Assert.False(coverage.Witness);
            Assert.Equal(0.0, coverage.Residual);
        }

        [Theory]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, true)]
        public void GoalSatisfied_IsExactlyFullOutcome(bool inTargetFrame, bool bound, bool expected)
        {
            var coverage = NavigationExpectationCore.ResolveGoal(inTargetFrame, bound);
            Assert.Equal(expected, NavigationExpectationCore.GoalSatisfied(inTargetFrame, bound));
            Assert.Equal(expected, coverage.Outcome == EccOutcome.Full);
        }

        [Fact]
        public void CaptureFeedback_ActiveBurn_IsAwaitBurn()
        {
            var goal = NavigationExpectationCore.ResolveGoal(true, false);
            Assert.Equal(NavigationCaptureAction.AwaitBurn,
                NavigationExpectationCore.CaptureFeedback(true, in goal, alreadyRetried: false, canAttemptBurn: true));
        }

        [Fact]
        public void CaptureFeedback_GoalFull_IsCaptured()
        {
            var goal = NavigationExpectationCore.ResolveGoal(true, true);
            Assert.Equal(NavigationCaptureAction.Captured,
                NavigationExpectationCore.CaptureFeedback(false, in goal, alreadyRetried: true, canAttemptBurn: false));
        }

        [Fact]
        public void CaptureFeedback_ResidualWithCapabilityAndNoRetry_IsBurnCapture()
        {
            var goal = NavigationExpectationCore.ResolveGoal(true, false);
            Assert.Equal(NavigationCaptureAction.BurnCapture,
                NavigationExpectationCore.CaptureFeedback(false, in goal, alreadyRetried: false, canAttemptBurn: true));
        }

        [Theory]
        [InlineData(true, true)]   // already retried
        [InlineData(false, false)] // no capability
        public void CaptureFeedback_PartialWithoutRetryBudgetOrCapability_IsFlyby(
            bool alreadyRetried, bool canAttemptBurn)
        {
            var goal = NavigationExpectationCore.ResolveGoal(true, false);
            Assert.Equal(NavigationCaptureAction.Flyby,
                NavigationExpectationCore.CaptureFeedback(false, in goal, alreadyRetried, canAttemptBurn));
        }

        [Fact]
        public void CaptureFeedback_NonPartialOrZeroResidual_IsFlyby()
        {
            var rejected = NavigationExpectationCore.ResolveGoal(false, true);
            Assert.Equal(NavigationCaptureAction.Flyby,
                NavigationExpectationCore.CaptureFeedback(false, in rejected, alreadyRetried: false, canAttemptBurn: true));

            var noResidual = new EccCoverage<bool, double>(
                EccOutcome.Partial, EccReason.PartialCapability, false, 0.0);
            Assert.Equal(NavigationCaptureAction.Flyby,
                NavigationExpectationCore.CaptureFeedback(false, in noResidual, alreadyRetried: false, canAttemptBurn: true));
        }
    }
}
