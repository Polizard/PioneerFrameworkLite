using HarmonyLib;
using PioneerFramework;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// ECC-4 行星际导航作用域定向测试：父退出级联清理只动导航自己的子期望，
    /// Manual/Guidance 节点不动；取消额外停烧/清挂起圆化；完成清火炬投影。
    /// </summary>
    public class NavigationExpectationEccTests
    {
        private static bool SkipMessages() => false;

        private static SpaceEntityGroup.PlannedManeuver Node(PlanOwner owner, int tick) =>
            new() { active = true, executeTick = tick, owner = owner, ladderEpoch = 0 };

        private static TorchExecutionPlan TorchPlan() => new()
        {
            DepartureDv = new DVector3(1, 2, 3),
            DepartureSeconds = 11.0,
            DepartureStartSeconds = 12.0,
            CaptureDv = new DVector3(4, 5, 6),
            CaptureSeconds = 13.0,
            CaptureStartSeconds = 14.0,
            EntrySeconds = 15.0,
            EntryRadius = 16.0,
            RelativeSpeed = 17.0,
        };

        [Fact]
        public void Verify_TerminalCaptured_ClearsNavigationChildren_AndKeepsManualAndGuidance()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var group = host.AddShip();
            group.interplanetaryPhase = SpaceGameComp.InterplanetaryPhaseCaptured;
            group.interplanetaryTargetBodyId = 0;
            group.interplanetaryCaptureRetried = true;
            group.torchPlan = TorchPlan();
            group.torchPhase = 2;
            group.torchTargetBodyId = 0;
            group.torchTargetDistance = 123.0;
            group.torchSoi = 456.0;
            group.abFreezeDirection = true;
            group.HasPendingCircularize = true;
            group.pendingCircularizeBodyId = 0;
            group.plannedManeuvers.Add(Node(PlanOwner.Manual, 100));
            group.plannedManeuvers.Add(Node(PlanOwner.Guidance, 200));
            group.plannedManeuvers.Add(Node(PlanOwner.Navigation, 300));

            host.Space.VerifyInterplanetaryTransfers(100.0);

            Assert.Equal(SpaceGameComp.InterplanetaryPhaseNone, group.interplanetaryPhase);
            Assert.Equal(SpaceGameComp.InterplanetaryOutcomeCompleted, group.interplanetaryEndOutcome);
            Assert.Equal(-1, group.interplanetaryTargetBodyId);
            Assert.False(group.interplanetaryCaptureRetried);
            Assert.False(group.abFreezeDirection);
            Assert.Equal(0, group.torchPhase);
            Assert.Equal(0, group.torchTargetBodyId);
            Assert.Equal(0.0, group.torchTargetDistance);
            Assert.Equal(0.0, group.torchSoi);
            Assert.Equal(0.0, group.torchPlan.DepartureSeconds);
            Assert.Equal(0.0, group.torchPlan.CaptureSeconds);
            Assert.Equal(2, group.plannedManeuvers.Count);
            Assert.Equal(PlanOwner.Manual, group.plannedManeuvers[0].owner);
            Assert.Equal(PlanOwner.Guidance, group.plannedManeuvers[1].owner);
            // 完成不撤销后续圆化子期望（取消才清）。
            Assert.True(group.HasPendingCircularize);
            Assert.Equal(0, group.pendingCircularizeBodyId);
        }

        [Fact]
        public void Cancel_StopsBurn_ClearsNavigationChildren_AndKeepsManualAndGuidance()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var group = host.AddShip();
            group.interplanetaryPhase = SpaceGameComp.InterplanetaryPhaseOutbound;
            group.interplanetaryTargetBodyId = 0;
            group.interplanetaryCaptureRetried = true;
            group.torchPlan = TorchPlan();
            group.torchPhase = 1;
            group.torchTargetBodyId = 0;
            group.torchTargetDistance = 321.0;
            group.torchSoi = 654.0;
            group.abFreezeDirection = true;
            group.HasPendingCircularize = true;
            group.pendingCircularizeBodyId = 0;
            group.HasActiveBurn = true;
            group.plannedManeuvers.Add(Node(PlanOwner.Manual, 100));
            group.plannedManeuvers.Add(Node(PlanOwner.Guidance, 200));
            group.plannedManeuvers.Add(Node(PlanOwner.Navigation, 300));

            var messages = new Harmony("PFL.NavigationExpectationEccTests.Messages");
            messages.Patch(AccessTools.Method(typeof(Messages), nameof(Messages.Message),
                    new[] { typeof(string), typeof(MessageTypeDef), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(NavigationExpectationEccTests), nameof(SkipMessages)));
            bool cancelled;
            string reason;
            try
            {
                cancelled = host.Space.TryCancelInterplanetaryTransfer(group, out reason);
            }
            finally
            {
                messages.UnpatchAll(messages.Id);
            }

            Assert.True(cancelled);
            Assert.Equal(string.Empty, reason);
            Assert.Equal(SpaceGameComp.InterplanetaryPhaseNone, group.interplanetaryPhase);
            Assert.Equal(SpaceGameComp.InterplanetaryOutcomeCancelled, group.interplanetaryEndOutcome);
            Assert.False(group.HasActiveBurn);
            Assert.Equal(-1, group.interplanetaryTargetBodyId);
            Assert.False(group.interplanetaryCaptureRetried);
            Assert.False(group.abFreezeDirection);
            Assert.Equal(0, group.torchPhase);
            Assert.Equal(0, group.torchTargetBodyId);
            Assert.Equal(0.0, group.torchTargetDistance);
            Assert.Equal(0.0, group.torchSoi);
            Assert.Equal(0.0, group.torchPlan.DepartureSeconds);
            Assert.False(group.HasPendingCircularize);
            Assert.Equal(-1, group.pendingCircularizeBodyId);
            Assert.Equal(2, group.plannedManeuvers.Count);
            Assert.Equal(PlanOwner.Manual, group.plannedManeuvers[0].owner);
            Assert.Equal(PlanOwner.Guidance, group.plannedManeuvers[1].owner);
        }

        [Fact]
        public void Cancel_TerminalPhase_RejectsWithoutTouchingChildren()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var group = host.AddShip();
            group.interplanetaryPhase = SpaceGameComp.InterplanetaryPhaseCaptured;
            group.plannedManeuvers.Add(Node(PlanOwner.Navigation, 300));

            Assert.False(host.Space.TryCancelInterplanetaryTransfer(group, out string reason));
            Assert.Contains("导航已结束", reason);
            Assert.Equal(SpaceGameComp.InterplanetaryPhaseCaptured, group.interplanetaryPhase);
            Assert.Single(group.plannedManeuvers);
            Assert.Equal(PlanOwner.Navigation, group.plannedManeuvers[0].owner);
        }
    }
}
