using System;

namespace PioneerFramework
{
    /// <summary>ECC-4 导航阶段纯投影（数值与 <see cref="SpaceGameComp"/> 的 InterplanetaryPhase* 常量一致）。</summary>
    internal enum NavigationPhase : byte
    {
        None = 0,
        Outbound = 1,
        Capture = 2,
        Captured = 3,
        Flyby = 4
    }

    /// <summary>ECC-4 导航结束结果（数值与 InterplanetaryOutcome* 常量一致）。</summary>
    internal enum NavigationOutcome : byte
    {
        None = 0,
        Completed = 1,
        CompletedWithWarning = 2,
        Cancelled = 3
    }

    /// <summary>ECC-4 生成器 π 当前产出的子期望。</summary>
    internal enum NavigationChild : byte
    {
        None = 0,
        DepartureNode = 1,
        TorchDeparture = 2,
        TorchDepartureBurn = 3,
        CaptureBallistic = 4,
        TorchCapture = 5,
        TorchCaptureBurn = 6,
        TorchCircularize = 7,
        GoalMet = 8,
        GoalFailed = 9
    }

    /// <summary>ECC-8 导航捕获残差反馈动作。</summary>
    internal enum NavigationCaptureAction : byte
    {
        AwaitBurn = 0,
        Captured = 1,
        BurnCapture = 2,
        Flyby = 3
    }

    /// <summary>ECC-4 父作用域退出时需要级联清理的子期望/投影。</summary>
    [Flags]
    internal enum NavigationCleanup : byte
    {
        None = 0,
        NavigationManeuvers = 1 << 0,
        PendingBurn = 1 << 1,
        PendingCircularize = 1 << 2,
        TorchPlan = 1 << 3,
        Tracking = 1 << 4,
        Target = 1 << 5,
        FrozenDirection = 1 << 6
    }

    /// <summary>ECC-6 导航目标 G 的统一 ECC 内核输入：是否已在目标帧、轨道是否束缚。</summary>
    internal readonly struct NavigationGoalInput
    {
        public readonly bool InTargetFrame;
        public readonly bool Bound;

        public NavigationGoalInput(bool inTargetFrame, bool bound)
        {
            InTargetFrame = inTargetFrame;
            Bound = bound;
        }
    }

    /// <summary>
    /// **ECC-6 导航目标 G 的统一 ECC 内核**（2026-12-22）：
    /// 非目标帧 ⇒ Valid=false（`Reject/NotApplicable`，`Hold=true` 时 Exit）；
    /// 目标帧且束缚 ⇒ `Full/TargetMet`（见证 true、残差 0）；
    /// 目标帧但未束缚 ⇒ `Partial/PartialCapability`（见证 false、残差 1）。
    /// 只做验收，不改变捕获重试/捕获燃烧/控制律。
    /// </summary>
    internal readonly struct NavigationGoalKernel
        : IEccKernel<NavigationGoalInput, double, bool, double>
    {
        public static bool Valid(in NavigationGoalInput input, in EccContext ctx, out EccReason why)
        {
            if (!input.InTargetFrame)
            {
                why = EccReason.NotApplicable;
                return false;
            }
            why = EccReason.None;
            return true;
        }

        public static double Demand(in NavigationGoalInput input, in EccContext ctx) => 1.0;

        public static EccCoverage<bool, double> Cover(
            in NavigationGoalInput input, in double demand, in EccContext ctx)
        {
            if (input.Bound)
                return new EccCoverage<bool, double>(EccOutcome.Full, EccReason.TargetMet, true, 0.0);
            return new EccCoverage<bool, double>(
                EccOutcome.Partial, EccReason.PartialCapability, false, demand);
        }
    }

    /// <summary>
    /// **ECC-4 导航动态期望纯核心**（2026-12-21；ECC-6 将 G 验收接入统一 Ecc.Resolve）。
    ///
    /// · G = 进入目标帧且成为束缚轨道；`GoalSatisfied(inTargetFrame, bound)` 是唯一验收口，
    ///   内部走 `Ecc.Resolve<NavigationGoalKernel,...>`，可读取 Outcome/Reason/Witness/Residual。
    /// · π = 由阶段/火炬阶段/是否在烧生成当前子期望；只做路由，不每步重规划。
    /// · 父作用域退出时用 `ExitMask` 一次性给出子期望清理清单；Manual/Guidance 节点不属于此掩码。
    /// 本文件只 using System，链接入 Pure.Tests。
    /// </summary>
    internal static class NavigationExpectationCore
    {
        internal static bool IsTerminal(NavigationPhase phase)
            => phase == NavigationPhase.Captured || phase == NavigationPhase.Flyby;

        internal static NavigationOutcome TerminalOutcome(NavigationPhase phase)
        {
            if (phase == NavigationPhase.Captured) return NavigationOutcome.Completed;
            if (phase == NavigationPhase.Flyby) return NavigationOutcome.CompletedWithWarning;
            return NavigationOutcome.None;
        }

        /// <summary>
        /// G 的统一 ECC 验收覆盖：Full = 目标帧内束缚（TargetMet）；Partial = 目标帧内未束缚
        /// （残差 1）；Reject/NotApplicable = 不在目标帧（Hold=true 时映射 Exit，由统一契约决定）。
        /// </summary>
        internal static EccCoverage<bool, double> ResolveGoal(bool inTargetFrame, bool bound)
        {
            var input = new NavigationGoalInput(inTargetFrame, bound);
            var ctx = new EccContext(0.0, 0.0, hold: false);
            return Ecc.Resolve<NavigationGoalKernel, NavigationGoalInput, double, bool, double>(
                in input, in ctx);
        }

        /// <summary>G：必须在目标帧内，并且轨道是束缚的；缺一不算达成。</summary>
        internal static bool GoalSatisfied(bool inTargetFrame, bool bound)
            => ResolveGoal(inTargetFrame, bound).Outcome == EccOutcome.Full;

        /// <summary>
        /// 导航捕获残差反馈（ECC-8）：把 G 的 Partial/残差交给捕获动作策略。
        /// · 在烧 ⇒ AwaitBurn；G Full ⇒ Captured；
        /// · Partial 且残差 &gt; 0、未补烧、能力允许 ⇒ BurnCapture（初捕或唯一一次补烧）；
        /// · 已补烧/无能力/非 Partial（非目标帧或无效）⇒ Flyby。
        /// 不改变捕获 Δv/燃料数值；只把“何时补烧/飞掠”从散落 bool 收口。
        /// </summary>
        internal static NavigationCaptureAction CaptureFeedback(
            bool hasActiveBurn, in EccCoverage<bool, double> goal, bool alreadyRetried, bool canAttemptBurn)
        {
            if (hasActiveBurn) return NavigationCaptureAction.AwaitBurn;
            if (goal.Outcome == EccOutcome.Full) return NavigationCaptureAction.Captured;
            if (goal.Outcome != EccOutcome.Partial || !(goal.Residual > 0.0))
                return NavigationCaptureAction.Flyby;
            if (alreadyRetried) return NavigationCaptureAction.Flyby;
            return canAttemptBurn ? NavigationCaptureAction.BurnCapture : NavigationCaptureAction.Flyby;
        }

        internal static NavigationOutcome OutcomeForGoal(bool goalSatisfied)
            => goalSatisfied ? NavigationOutcome.Completed : NavigationOutcome.CompletedWithWarning;

        internal static NavigationChild ChildFor(NavigationPhase phase, int torchPhase, bool hasActiveBurn)
        {
            if (phase == NavigationPhase.None) return NavigationChild.None;
            if (phase == NavigationPhase.Captured) return NavigationChild.GoalMet;
            if (phase == NavigationPhase.Flyby) return NavigationChild.GoalFailed;

            if (torchPhase == 1) return hasActiveBurn ? NavigationChild.TorchDepartureBurn : NavigationChild.TorchDeparture;
            if (torchPhase == 2) return hasActiveBurn ? NavigationChild.TorchCaptureBurn : NavigationChild.TorchCapture;
            if (torchPhase >= 3) return NavigationChild.TorchCircularize;

            return phase == NavigationPhase.Outbound
                ? NavigationChild.DepartureNode
                : NavigationChild.CaptureBallistic;
        }

        internal static bool IsTorchChild(NavigationChild child)
            => child == NavigationChild.TorchDeparture
            || child == NavigationChild.TorchDepartureBurn
            || child == NavigationChild.TorchCapture
            || child == NavigationChild.TorchCaptureBurn;

        internal static NavigationCleanup ExitMask(NavigationOutcome outcome)
        {
            if (outcome == NavigationOutcome.None) return NavigationCleanup.None;

            // 所有结束都清导航自己拥有的计划/投影；玩家 Manual/引导 Guidance 不在其中。
            NavigationCleanup mask = NavigationCleanup.NavigationManeuvers
                | NavigationCleanup.TorchPlan
                | NavigationCleanup.Tracking
                | NavigationCleanup.Target
                | NavigationCleanup.FrozenDirection;

            // 只有取消才停当前燃烧/撤销挂起圆化：完成判据（G）达成时，后续圆化子期望不归父完成杀。
            if (outcome == NavigationOutcome.Cancelled)
                mask |= NavigationCleanup.PendingBurn | NavigationCleanup.PendingCircularize;

            return mask;
        }
    }
}
