using PioneerFramework;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// ECC-4 导航动态期望纯核心：G 验收、生成器 π 路由、父作用域退出掩码。
    /// </summary>
    public class NavigationExpectationCoreTests
    {
        [Theory]
        [InlineData(1, 0, false, 1)]   // Outbound ballistic -> DepartureNode
        [InlineData(2, 0, false, 4)]   // Capture ballistic  -> CaptureBallistic
        [InlineData(1, 1, false, 2)]   // Torch departure pending
        [InlineData(1, 1, true, 3)]    // Torch departure burning
        [InlineData(1, 2, false, 5)]   // Torch capture pending
        [InlineData(1, 2, true, 6)]    // Torch capture burning
        [InlineData(1, 3, false, 7)]   // Torch circularize
        [InlineData(3, 0, false, 8)]   // Captured -> GoalMet
        [InlineData(4, 0, false, 9)]   // Flyby -> GoalFailed
        [InlineData(4, 1, true, 9)]    // terminal phase wins over stale torch stage
        public void ChildFor_MapsPhaseAndTorchStageToCurrentChild(
            int phaseValue, int torchPhase, bool burning, int expectedChildValue)
        {
            var phase = (NavigationPhase)phaseValue;
            var expected = (NavigationChild)expectedChildValue;
            Assert.Equal(expected, NavigationExpectationCore.ChildFor(phase, torchPhase, burning));
        }

        [Fact]
        public void GoalSatisfied_DoesNotAcceptBoundOrbitOutsideTargetFrame()
        {
            Assert.False(NavigationExpectationCore.GoalSatisfied(inTargetFrame: false, bound: true));
            Assert.False(NavigationExpectationCore.GoalSatisfied(inTargetFrame: true, bound: false));
            Assert.True(NavigationExpectationCore.GoalSatisfied(inTargetFrame: true, bound: true));
        }

        [Fact]
        public void OutcomeForGoal_DistinguishesSuccessFromFlybyWarning()
        {
            Assert.Equal(NavigationOutcome.Completed, NavigationExpectationCore.OutcomeForGoal(true));
            Assert.Equal(NavigationOutcome.CompletedWithWarning, NavigationExpectationCore.OutcomeForGoal(false));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(2, 0)]
        [InlineData(3, 1)]  // Captured -> Completed
        [InlineData(4, 2)]  // Flyby -> CompletedWithWarning
        public void TerminalOutcome_MapsCapturedAndFlybyOnly(int phaseValue, int expectedOutcomeValue)
        {
            var phase = (NavigationPhase)phaseValue;
            Assert.Equal((NavigationOutcome)expectedOutcomeValue,
                NavigationExpectationCore.TerminalOutcome(phase));
        }

        [Fact]
        public void ExitMask_CompletedClearsOwnedPlansButLeavesPendingChildExpectationsForCancelOnly()
        {
            var completed = NavigationExpectationCore.ExitMask(NavigationOutcome.Completed);
            Assert.True(completed.HasFlag(NavigationCleanup.NavigationManeuvers));
            Assert.True(completed.HasFlag(NavigationCleanup.TorchPlan));
            Assert.True(completed.HasFlag(NavigationCleanup.Tracking));
            Assert.True(completed.HasFlag(NavigationCleanup.Target));
            Assert.True(completed.HasFlag(NavigationCleanup.FrozenDirection));
            Assert.False(completed.HasFlag(NavigationCleanup.PendingBurn));
            Assert.False(completed.HasFlag(NavigationCleanup.PendingCircularize));
        }

        [Fact]
        public void ExitMask_CancelledAlsoStopsBurnAndClearsPendingCircularize()
        {
            var cancelled = NavigationExpectationCore.ExitMask(NavigationOutcome.Cancelled);
            Assert.True(cancelled.HasFlag(NavigationCleanup.NavigationManeuvers));
            Assert.True(cancelled.HasFlag(NavigationCleanup.PendingBurn));
            Assert.True(cancelled.HasFlag(NavigationCleanup.PendingCircularize));
            Assert.True(cancelled.HasFlag(NavigationCleanup.TorchPlan));

            Assert.Equal(NavigationCleanup.None, NavigationExpectationCore.ExitMask(NavigationOutcome.None));
        }

        [Fact]
        public void IsTorchChild_OnlyRoutesActiveTorchStages()
        {
            Assert.True(NavigationExpectationCore.IsTorchChild(NavigationChild.TorchDeparture));
            Assert.True(NavigationExpectationCore.IsTorchChild(NavigationChild.TorchDepartureBurn));
            Assert.True(NavigationExpectationCore.IsTorchChild(NavigationChild.TorchCapture));
            Assert.True(NavigationExpectationCore.IsTorchChild(NavigationChild.TorchCaptureBurn));
            Assert.False(NavigationExpectationCore.IsTorchChild(NavigationChild.DepartureNode));
            Assert.False(NavigationExpectationCore.IsTorchChild(NavigationChild.CaptureBallistic));
            Assert.False(NavigationExpectationCore.IsTorchChild(NavigationChild.TorchCircularize));
            Assert.False(NavigationExpectationCore.IsTorchChild(NavigationChild.GoalMet));
        }
    }
}
