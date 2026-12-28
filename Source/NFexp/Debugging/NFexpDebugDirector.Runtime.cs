using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Research;
using NFexp.Testing;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Debugging
{
    public sealed partial class NFexpDebugDirector
    {
        private static readonly TimeSpan none = TimeSpan.Zero;

        /// <summary>开发者模式切换：关闭时停止注入（清除挂起断点与本模组一次性强制开关）。</summary>
        private void TickDevMode()
        {
            bool dev = Prefs.DevMode;
            if (dev == lastDevMode) return;
            lastDevMode = dev;
            if (dev) return;
            ClearPending("关闭开发者模式：停止注入");
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service != null)
            {
                service.forcedLaunchRejectReason = "";
                service.forcedFlightFailure = false;
                service.forcedFlightFailureReason = "";
            }
            try
            {
                if (Find.Maps != null)
                {
                    foreach (Map map in Find.Maps)
                    {
                        if (map == null) continue;
                        foreach (Thing t in map.listerThings.ThingsOfDef(EngineStandDefOf.DMSNF_EngineTestStand))
                            t?.TryGetComp<CompEngineStand>()?.ClearForcedOutcome();
                    }
                }
            }
            catch (Exception e) { Log.Warning("[NFexp·调试导演] 关闭 DevMode 清理强制开关异常：" + e.Message); }
            Log.Message("[NFexp·调试导演] 开发者模式已关闭：挂起断点与一次性注入已清除，调试菜单/Gizmo 不再显示。");
        }

        private void TickPending(int tick)
        {
            if (pendingKind == NFexpPendingKind.None) return;
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service == null) { ClearPending("缺少地面服务"); return; }
            if (tick - pendingSinceTick > 180000 && pendingKind != NFexpPendingKind.BeforeCircularization && pendingKind != NFexpPendingKind.FlightBreakpointAltitude && pendingKind != NFexpPendingKind.FlightBreakpointTerminal)
            {
                ClearPending("断点超时（180000 tick 未到达）");
                return;
            }
            switch (pendingKind)
            {
                case NFexpPendingKind.BeforeCountdown:
                    TickBeforeCountdown(service, tick);
                    break;
                case NFexpPendingKind.BeforeCircularization:
                    TickBeforeCircularization(service, tick);
                    break;
                case NFexpPendingKind.LaunchFinish:
                case NFexpPendingKind.ForcedRejectHandoff:
                    TickCountdownFinish(service, tick, pendingKind == NFexpPendingKind.ForcedRejectHandoff);
                    break;
                case NFexpPendingKind.FlightBreakpointAltitude:
                case NFexpPendingKind.FlightBreakpointTerminal:
                    TickFlightBreakpoint(service, tick, pendingKind == NFexpPendingKind.FlightBreakpointTerminal);
                    break;
            }
        }

        private void TickBeforeCountdown(AerospaceGroundService service, int tick)
        {
            GroundOrderRecord? order = service.GetOrder(pendingOrderId);
            if (order == null) { ClearPending("订单 #" + pendingOrderId + " 不存在"); return; }
            if (order.phase == GroundOrderPhase.Launched || order.phase == GroundOrderPhase.Failed || order.phase == GroundOrderPhase.Cancelled || order.phase == GroundOrderPhase.Countdown)
            {
                ClearPending("订单状态已变为 " + order.phase + "，倒计时前断点结束");
                return;
            }
            if (order.phase != GroundOrderPhase.Built) return;
            if (tick - pendingSinceTick > 180000) { ClearPending("等待完工超时"); return; }
            if (TestScene.PrepareForCountdown(order, out string prep))
            {
                if (Find.TickManager != null) Find.TickManager.Pause();
                lastStopReport = "已停在倒计时前（断点）：" + prep;
                FlightTrace.Record(new FlightTraceEntry { source = "breakpoint", occurrence = "before-countdown", facility = "launch", orderId = order.orderId, after = "paused", note = prep });
                Messages.Message("已停在倒计时前：检查全部通过，游戏已暂停。", MessageTypeDefOf.TaskCompletion, false);
                ClearPending("");
            }
            else
            {
                pendingAttempts++;
                lastStopReport = "倒计时前准备未通过（尝试 " + pendingAttempts + "）：" + prep;
                if (pendingAttempts >= 20)
                {
                    ClearPending("倒计时前准备持续失败：" + prep);
                    Messages.Message("未能停在倒计时前：" + prep, MessageTypeDefOf.RejectInput, false);
                }
            }
        }

        private void TickBeforeCircularization(AerospaceGroundService service, int tick)
        {
            GroundOrderRecord? order = service.GetOrder(pendingOrderId);
            if (order == null)
            {
                if (pendingLaunchId >= 0) { TickCircularizationFlight(service, tick); return; }
                ClearPending("订单 #" + pendingOrderId + " 不存在");
                return;
            }
            Map? map = service.MapOf(order);
            if (map == null) { ClearPending("订单地图不存在"); return; }
            switch (order.phase)
            {
                case GroundOrderPhase.Ordered:
                case GroundOrderPhase.Building:
                    if (tick - pendingSinceTick > 180000) ClearPending("等待施工完工超时");
                    return;
                case GroundOrderPhase.Built:
                {
                    if (!TestScene.PrepareForCountdown(order, out string prep))
                    {
                        pendingAttempts++;
                        lastStopReport = "圆化前准备未通过（尝试 " + pendingAttempts + "）：" + prep;
                        if (pendingAttempts >= 20) { ClearPending("圆化前准备持续失败：" + prep); Messages.Message("无法推进到圆化前：" + prep, MessageTypeDefOf.RejectInput, false); }
                        return;
                    }
                    if (!LaunchCoordinator.TryBeginCountdown(order.orderId, out string beginReason))
                    {
                        pendingAttempts++;
                        lastStopReport = "开始倒计时失败：" + beginReason;
                        if (pendingAttempts >= 10) { ClearPending("开始倒计时持续失败：" + beginReason); Messages.Message("无法开始倒计时：" + beginReason, MessageTypeDefOf.RejectInput, false); }
                        return;
                    }
                    pendingAttempts = 0;
                    if (Find.TickManager != null && Find.TickManager.CurTimeSpeed == TimeSpeed.Paused) Find.TickManager.TogglePaused();
                    return;
                }
                case GroundOrderPhase.Countdown:
                {
                    if (order.countdownTicksLeft > 2) order.countdownTicksLeft = 2; // 等操作员到岗即可交接，不让普通倒计时抢跑
                    LaunchCheckResult check = LaunchCoordinator.Validate(service, order, forCountdown: false, requireOperatorOnStation: false);
                    CompLaunchPad? pad = service.PadOf(order);
                    Pawn? op = order.operatorPawnId >= 0 ? MapCompCache.FindThingById(map, order.operatorPawnId) as Pawn : check.operatorPawn;
                    bool atStation = pad != null && LaunchCoordinator.IsAtStation(op, check.stationCell, pad.Props.operatorRange);
                    if (!atStation)
                    {
                        pendingAttempts++;
                        if (pendingAttempts > 1800)
                        {
                            if (order.phase == GroundOrderPhase.Countdown) LaunchCoordinator.CancelCountdown(order.orderId, "调试断点：操作员超时未到岗");
                            ClearPending("操作员超时未到岗（90 秒）");
                        }
                        return;
                    }
                    if (!LaunchCoordinator.ForceFinishCountdown(order.orderId, out string finishReason))
                    {
                        if (order.phase == GroundOrderPhase.Built)
                        {
                            if (pendingAttempts++ > 10) { ClearPending("加注/交接持续失败：" + finishReason); Messages.Message("圆化前断点终止：" + finishReason, MessageTypeDefOf.RejectInput, false); }
                        }
                        return;
                    }
                    pendingLaunchId = order.launchId;
                    pendingAttempts = 0;
                    lastStopReport = "已真实离台（L" + pendingLaunchId + "），等待到达圆化前断点…";
                    FlightTrace.Record(new FlightTraceEntry { source = "breakpoint", occurrence = "before-circularization-launched", facility = "launch", orderId = order.orderId, launchId = order.launchId, after = "launched", note = "真实起飞；等待圆化前暂停" });
                    return;
                }
                case GroundOrderPhase.Launched:
                    if (pendingLaunchId < 0) pendingLaunchId = order.launchId;
                    TickCircularizationFlight(service, tick);
                    return;
                default:
                    ClearPending("订单状态 " + order.phase + "，无法继续圆化前断点");
                    return;
            }
        }

        private void TickCircularizationFlight(AerospaceGroundService service, int tick)
        {
            LaunchRecord? rec = service.GetLaunch(pendingLaunchId);
            if (rec == null) { ClearPending("发射记录 L" + pendingLaunchId + " 不存在"); return; }
            LaunchMissionService? missions = LaunchMissionService.Instance;
            LaunchMission? mission = missions?.GetMission(rec.missionId);
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceEntityGroup? group = sg?.GetGroupById(rec.groupId);
            if (rec.settled)
            {
                if (Find.TickManager != null) Find.TickManager.Pause();
                lastStopReport = "发射 L" + rec.launchId + " 已结算：" + rec.status + "；" + (string.IsNullOrEmpty(rec.failureReason) ? rec.settleSummary : rec.failureReason);
                Messages.Message("圆化前断点：发射已结算（" + rec.status + "），游戏已暂停。", MessageTypeDefOf.NeutralEvent, false);
                ClearPending("");
                return;
            }
            if (mission == null) { ClearPending("找不到任务 M" + rec.missionId); return; }
            if (mission.status == LaunchMissionStatus.Failed || mission.status == LaunchMissionStatus.Cancelled)
            {
                if (Find.TickManager != null) Find.TickManager.Pause();
                lastStopReport = "任务 M" + mission.missionId + " 已终止（" + mission.status + "）：" + mission.statusMessage;
                Messages.Message("圆化前断点：任务已终止（" + mission.status + "），游戏已暂停。", MessageTypeDefOf.NeutralEvent, false);
                ClearPending("");
                return;
            }
            FlightProgramContext? ctx = mission.lastMainContext;
            if (ctx == null)
            {
                if (tick - pendingSinceTick > 360000) { ClearPending("等待飞行上下文超时"); }
                return;
            }
            if (ctx.hasOrbit || (group != null && group.IsCircularOrbit))
            {
                if (Find.TickManager != null) Find.TickManager.Pause();
                lastStopReport = "已圆化（断点晚于/恰于圆化）：高度 " + ctx.altitudeMeters.ToString("0") + " m；奖励仅由 FlightObserver 按真实证据结算。";
                Messages.Message("圆化前断点：已圆化（断点晚于/恰于圆化），游戏已暂停。", MessageTypeDefOf.NeutralEvent, false);
                ClearPending("");
                return;
            }
            double target = rec.targetAltitudeMeters > 0 ? rec.targetAltitudeMeters : AerospaceConstants.FirstFlightTargetAltitudeMeters;
            if (ctx.altitudeMeters >= target * 0.9)
            {
                if (Find.TickManager != null) Find.TickManager.Pause();
                lastStopReport = "已停在圆化前：高度 " + ctx.altitudeMeters.ToString("0") + " m（目标 " + target.ToString("0") + " m 的 90%），hasOrbit=false；未圆化不发奖（奖励=0）。";
                Messages.Message("已停在圆化前：高度约达目标 90% 且尚未圆化，游戏已暂停。", MessageTypeDefOf.TaskCompletion, false);
                FlightTrace.Record(new FlightTraceEntry { source = "breakpoint", occurrence = "before-circularization-paused", facility = "flight", orderId = rec.orderId, launchId = rec.launchId, missionId = rec.missionId, groupId = rec.groupId, entityId = rec.entityId, before = "altitude=" + ctx.altitudeMeters.ToString("0") + ";hasOrbit=false", after = "paused", note = lastStopReport });
                ClearPending("");
            }
        }

        private void TickCountdownFinish(AerospaceGroundService service, int tick, bool forcedReject)
        {
            GroundOrderRecord? order = service.GetOrder(pendingOrderId);
            if (order == null) { ClearPending("订单 #" + pendingOrderId + " 不存在"); return; }
            if (order.phase != GroundOrderPhase.Countdown)
            {
                string why = order.phase == GroundOrderPhase.Launched ? "已发射（launchId=L" + order.launchId + "）" : "订单状态 " + order.phase + "：" + order.lastReason;
                lastStopReport = (forcedReject ? "交接前强制拒绝：" : "推进倒计时：") + why;
                Messages.Message(lastStopReport, MessageTypeDefOf.NeutralEvent, false);
                FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = forcedReject ? "forced-reject-result" : "finish-countdown-result", orderId = order.orderId, after = order.phase.ToString(), note = why });
                ClearPending("");
                return;
            }
            Map? map = service.MapOf(order);
            if (map == null) { ClearPending("订单地图不存在"); return; }
            CompLaunchPad? pad = service.PadOf(order);
            if (pad == null) { ClearPending("发射工位不存在"); return; }
            if (order.countdownTicksLeft > 2) order.countdownTicksLeft = 2;
            LaunchCheckResult check = LaunchCoordinator.Validate(service, order, forCountdown: false, requireOperatorOnStation: false);
            Pawn? op = order.operatorPawnId >= 0 ? MapCompCache.FindThingById(map, order.operatorPawnId) as Pawn : check.operatorPawn;
            bool atStation = LaunchCoordinator.IsAtStation(op, check.stationCell, pad.Props.operatorRange);
            if (!atStation)
            {
                pendingAttempts++;
                if (op != null && op.jobs != null && op.jobs.curJob?.def != NfLaunchDefOf.DMSNF_LaunchControl && check.stationCell.IsValid)
                {
                    try { op.jobs.StartJob(JobMaker.MakeJob(NfLaunchDefOf.DMSNF_LaunchControl, check.stationCell), JobCondition.InterruptForced); }
                    catch (Exception e) { Log.Warning("[NFexp·调试导演] 指派值守作业失败：" + e.Message); }
                }
                if (pendingAttempts > 1800)
                {
                    LaunchCoordinator.CancelCountdown(order.orderId, "调试断点：操作员超时未到岗");
                    lastStopReport = "操作员超时未到岗；倒计时已取消，原箭保留。";
                    Messages.Message(lastStopReport, MessageTypeDefOf.RejectInput, false);
                    ClearPending("");
                }
                return;
            }
            bool ok = LaunchCoordinator.ForceFinishCountdown(order.orderId, out string reason);
            if (ok)
            {
                lastStopReport = (forcedReject ? "意外：强制拒绝未生效，已离台 L" : "已真实离台：L") + order.launchId + "；原箭已交接自动程序。";
                Messages.Message(lastStopReport, MessageTypeDefOf.TaskCompletion, false);
                FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "finish-countdown-launched", orderId = order.orderId, launchId = order.launchId, after = "launched", note = lastStopReport });
                ReleaseForcedRejectFlag(service);
                ClearPending("");
                return;
            }
            if (forcedReject)
            {
                // ForceFinishCountdown 在 TryLaunch 处被强制拒绝：原箭、载荷、燃料保留；显式取消倒计时（与 TickCountdown 正常路径一致）。
                if (order.phase == GroundOrderPhase.Countdown) LaunchCoordinator.CancelCountdown(order.orderId, "调试：强制拒绝后保留原箭");
                if (service.forcedLaunchRejectReason.Length > 0) service.forcedLaunchRejectReason = "";
                lastStopReport = "交接前强制拒绝：" + reason + "；原箭/载荷/燃料保留，未产生飞行实体。";
                Messages.Message(lastStopReport, MessageTypeDefOf.RejectInput, false);
                FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "forced-reject", orderId = order.orderId, after = "Built", firstFailure = reason, note = lastStopReport });
                ClearPending("");
                return;
            }
            if (reason.Contains("操作员") || reason.Contains("到岗"))
            {
                pendingAttempts++;
                if (pendingAttempts > 1800) { ClearPending("交接前检查持续失败：" + reason); Messages.Message("推进倒计时失败：" + reason, MessageTypeDefOf.RejectInput, false); }
                return;
            }
            lastStopReport = "交接被拒：" + reason + "；原箭保留。";
            Messages.Message(lastStopReport, MessageTypeDefOf.RejectInput, false);
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "finish-countdown-rejected", orderId = order.orderId, firstFailure = reason, after = "Built", note = lastStopReport });
            ClearPending("");
        }

        private static void ReleaseForcedRejectFlag(AerospaceGroundService service)
        {
            if (service != null && service.forcedLaunchRejectReason.Length > 0) service.forcedLaunchRejectReason = "";
        }

        private void TickFlightBreakpoint(AerospaceGroundService service, int tick, bool terminalOnly)
        {
            LaunchRecord? rec = service.GetLaunch(pendingLaunchId);
            if (rec == null) { ClearPending("发射记录 L" + pendingLaunchId + " 不存在"); return; }
            LaunchMission? mission = LaunchMissionService.Instance?.GetMission(rec.missionId);
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceEntityGroup? group = sg?.GetGroupById(rec.groupId);
            FlightProgramContext? ctx = mission?.lastMainContext;
            bool terminal = rec.settled || mission == null || mission.status == LaunchMissionStatus.Failed || mission.status == LaunchMissionStatus.Cancelled || mission.status == LaunchMissionStatus.Completed || group == null || !group.IsActive;
            if (terminal)
            {
                if (Find.TickManager != null) Find.TickManager.Pause();
                lastStopReport = "飞行断点（终止）：L" + rec.launchId + " 状态=" + rec.status + "；" + (string.IsNullOrEmpty(rec.failureReason) ? rec.settleSummary : rec.failureReason);
                Messages.Message("飞行断点：任务已终止/结算，游戏已暂停。", MessageTypeDefOf.NeutralEvent, false);
                FlightTrace.Record(new FlightTraceEntry { source = "breakpoint", occurrence = "flight-terminal", launchId = rec.launchId, after = rec.status, note = lastStopReport });
                ClearPending("");
                return;
            }
            if (terminalOnly) return;
            if (ctx == null) return;
            double target = rec.targetAltitudeMeters > 0 ? rec.targetAltitudeMeters : AerospaceConstants.FirstFlightTargetAltitudeMeters;
            if (ctx.hasOrbit || (group != null && group.IsCircularOrbit))
            {
                if (Find.TickManager != null) Find.TickManager.Pause();
                lastStopReport = "飞行断点（高度）：已圆化，高度 " + ctx.altitudeMeters.ToString("0") + " m；未触发圆化前暂停。";
                Messages.Message(lastStopReport + " 游戏已暂停。", MessageTypeDefOf.NeutralEvent, false);
                ClearPending("");
                return;
            }
            if (ctx.altitudeMeters >= target * 0.9)
            {
                if (Find.TickManager != null) Find.TickManager.Pause();
                lastStopReport = "飞行断点（高度）：高度 " + ctx.altitudeMeters.ToString("0") + " m ≥ 目标 90%（" + target.ToString("0") + " m），尚未圆化（hasOrbit=false）；高度达标未圆化 → 奖励 0。";
                Messages.Message("飞行断点：高度达标但未圆化，游戏已暂停。", MessageTypeDefOf.TaskCompletion, false);
                ClearPending("");
            }
        }

        private void TickAccidentWatch(int tick)
        {
            if (!accidentWatchActive || accidentWatchStandId < 0) return;
            Map? map = Find.CurrentMap ?? Find.AnyPlayerHomeMap;
            if (map == null) return;
            Thing? thing = MapCompCache.FindThingById(map, accidentWatchStandId);
            CompEngineStand? stand = thing?.TryGetComp<CompEngineStand>();
            if (stand == null) { accidentWatchActive = false; accidentCheckResult = "事故对照：试车台 #" + accidentWatchStandId + " 已不存在。"; return; }
            EngineTestOutcome outcome = stand.LastOutcome;
            if (outcome == EngineTestOutcome.None) return;
            if (stand.LastWorkTick == accidentWatchSeenWorkTick && (int)outcome == accidentWatchSeenOutcome) return;
            AerospaceProgram? program = AerospaceProgram.Instance;
            double afterSuccess = program?.SuccessCount(accidentWatchActivity) ?? 0;
            double afterData = program?.Data ?? 0;
            int afterRecords = program?.RecordCount ?? 0;
            int afterReceipts = program?.ReceiptCount ?? 0;
            double afterDebugSuccess = program?.DebugSuccessCount(accidentWatchActivity) ?? 0;
            double afterDebugData = program?.DebugData ?? 0;
            bool accident = outcome == EngineTestOutcome.Fire || outcome == EngineTestOutcome.Explosion || outcome == EngineTestOutcome.Detach;
            bool unchanged = Math.Abs(afterSuccess - accidentBaseSuccess) < 1e-9 && Math.Abs(afterData - accidentBaseData) < 1e-9
                && afterRecords == accidentBaseRecords && afterReceipts == accidentBaseReceipts
                && Math.Abs(afterDebugSuccess - accidentBaseDebugSuccess) < 1e-9 && Math.Abs(afterDebugData - accidentBaseDebugData) < 1e-9;
            accidentCheckResult = "事故登记对照（" + DateTime.Now.ToString("HH:mm:ss") + "）：结果=" + EngineStandText.OutcomeLabel(outcome)
                + "；活动=" + accidentWatchActivity
                + "；正式成功次数 " + accidentBaseSuccess.ToString("0.###") + " → " + afterSuccess.ToString("0.###")
                + "；数据 " + accidentBaseData.ToString("0.###") + " → " + afterData.ToString("0.###")
                + "；记录 " + accidentBaseRecords + " → " + afterRecords
                + "；收据 " + accidentBaseReceipts + " → " + afterReceipts
                + "；模拟账成功 " + accidentBaseDebugSuccess.ToString("0.###") + " → " + afterDebugSuccess.ToString("0.###")
                + "；模拟数据 " + accidentBaseDebugData.ToString("0.###") + " → " + afterDebugData.ToString("0.###")
                + "；结算接受=" + stand.LastSettlementAccepted
                + "；判定=" + (accident ? (unchanged ? "PASS：事故未登记、未增加衰减次数/数据" : "FAIL：事故竟改变了正式/模拟计数或数据") : (unchanged ? "（非事故结果；计数未变）" : "（非事故结果）"));
            accidentWatchSeenWorkTick = stand.LastWorkTick;
            accidentWatchSeenOutcome = (int)outcome;
            accidentWatchActive = false;
            FlightTrace.Record(new FlightTraceEntry
            {
                source = "engine-test", occurrence = "accident-check", facility = "stand#" + stand.parent.thingIDNumber, activity = accidentWatchActivity,
                before = "success=" + accidentBaseSuccess.ToString("0.###") + ";data=" + accidentBaseData.ToString("0.###") + ";records=" + accidentBaseRecords,
                after = "success=" + afterSuccess.ToString("0.###") + ";data=" + afterData.ToString("0.###") + ";records=" + afterRecords + ";outcome=" + outcome,
                firstFailure = accident && !unchanged ? "事故竟被登记" : "", note = accidentCheckResult
            });
            Messages.Message(accidentCheckResult, accident && unchanged ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.NeutralEvent, false);
        }

        private static string OrderSignature(GroundOrderRecord o)
            => (int)o.phase + "|" + o.craftId + "|" + o.launchId + "|" + (o.autoFuel ? 1 : 0);

        private static string LaunchSignature(LaunchRecord l)
            => l.status + "|" + (l.settled ? 1 : 0) + "|" + (l.orbitSuccess ? 1 : 0) + "|" + l.failureReason;

        private static string StandSignature(CompEngineStand s)
            => (int)s.Phase + "|" + (int)s.LastOutcome + "|" + (s.LastSettlementAccepted ? 1 : 0) + "|" + s.LastBatchSerial + "|" + (int)s.ForcedOutcome;

        /// <summary>轮询状态变化写追踪（限频、仅变化时写；不写权威结算）。</summary>
        private void TickTracePoll(int tick)
        {
            if (lastPollTick >= 0 && tick - lastPollTick < 15) return;
            lastPollTick = tick;
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service != null)
            {
                foreach (GroundOrderRecord o in service.Orders)
                {
                    if (o == null || o.orderId < 0) continue;
                    string sig = OrderSignature(o);
                    if (!orderSignatures.TryGetValue(o.orderId, out string? old))
                    {
                        orderSignatures[o.orderId] = sig;
                        continue;
                    }
                    if (old == sig) continue;
                    orderSignatures[o.orderId] = sig;
                    FlightTrace.Record(new FlightTraceEntry
                    {
                        source = "ground-service", occurrence = "order-state", facility = "order#" + o.orderId, orderId = o.orderId, craftId = o.craftId, launchId = o.launchId,
                        after = o.phase + " / " + o.lastReason, note = "订单状态自动追踪（轮询）"
                    });
                }
                foreach (LaunchRecord l in service.Launches)
                {
                    if (l == null || l.launchId < 0) continue;
                    string sig = LaunchSignature(l);
                    if (!launchSignatures.TryGetValue(l.launchId, out string? old))
                    {
                        launchSignatures[l.launchId] = sig;
                        continue;
                    }
                    if (old == sig) continue;
                    launchSignatures[l.launchId] = sig;
                    FlightTrace.Record(new FlightTraceEntry
                    {
                        source = "flight-observer", occurrence = "launch-state", facility = "launch", orderId = l.orderId, craftId = l.craftId, missionId = l.missionId, launchId = l.launchId, groupId = l.groupId, entityId = l.entityId,
                        after = l.status + " settled=" + l.settled + " orbit=" + l.orbitSuccess,
                        firstFailure = l.status == "failed" ? (string.IsNullOrEmpty(l.failureReason) ? l.settleSummary : l.failureReason) : "",
                        note = l.settleSummary
                    });
                }
            }
            Map? map = Find.CurrentMap ?? Find.AnyPlayerHomeMap;
            if (map != null && map.listerThings != null)
            {
                foreach (Thing t in map.listerThings.ThingsOfDef(EngineStandDefOf.DMSNF_EngineTestStand))
                {
                    CompEngineStand? stand = t?.TryGetComp<CompEngineStand>();
                    if (stand == null) continue;
                    int id = stand.parent.thingIDNumber;
                    string sig = StandSignature(stand);
                    if (!standSignatures.TryGetValue(id, out string? old))
                    {
                        standSignatures[id] = sig;
                        continue;
                    }
                    if (old == sig) continue;
                    standSignatures[id] = sig;
                    FlightTrace.Record(new FlightTraceEntry
                    {
                        source = "engine-stand", occurrence = "stand-state", facility = "stand#" + id, activity = EngineStandRules.ActivityDefName(stand.ProjectKind),
                        after = "phase=" + stand.Phase + ";outcome=" + stand.LastOutcome + ";batch=" + stand.LastBatchSerial + ";accepted=" + stand.LastSettlementAccepted + ";forced=" + stand.ForcedOutcome,
                        firstFailure = stand.LastSettlementAccepted ? "" : (string.IsNullOrEmpty(stand.LastSettlementSummary) ? "" : stand.LastSettlementSummary),
                        note = "试车台状态自动追踪（轮询）"
                    });
                }
            }
        }
    }
}
