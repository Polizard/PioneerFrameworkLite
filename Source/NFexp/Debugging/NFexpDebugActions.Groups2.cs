using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NFexp.Ground;
using NFexp.HarmonyPatches;
using NFexp.Launch;
using NFexp.Payload;
using NFexp.Research;
using NFexp.Testing;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Debugging
{
    public static partial class NFexpDebugActions
    {
        // ══════════════════════════ 50 发射控制 追加 ══════════════════════════

        private static List<Pawn> FreeColonists(Map map) => map.mapPawns.FreeColonistsSpawned.ToList();

        private static void SaveResearchPriority(NFexpDebugDirector d, Pawn pawn)
        {
            if (d == null || pawn == null || pawn.workSettings == null) return;
            if (d.savedWorkPriorities.Any(x => x != null && x.pawnId == pawn.thingIDNumber)) return;
            if (pawn.WorkTypeIsDisabled(WorkTypeDefOf.Research)) return;
            d.savedWorkPriorities.Add(new NFexpSavedWorkPriority { pawnId = pawn.thingIDNumber, priority = pawn.workSettings.GetPriority(WorkTypeDefOf.Research) });
        }

        public static void DisableOperators() => Guard("50 模拟无人（关闭全部研究工作）", () =>
        {
            if (!RequireMap(out Map map)) return;
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            int n = 0;
            foreach (Pawn p in FreeColonists(map))
            {
                if (p == null || p.Dead || p.Downed || p.workSettings == null) continue;
                if (p.WorkTypeIsDisabled(WorkTypeDefOf.Research)) continue;
                SaveResearchPriority(d, p);
                if (p.workSettings.WorkIsActive(WorkTypeDefOf.Research))
                {
                    p.workSettings.SetPriority(WorkTypeDefOf.Research, 0);
                    n++;
                }
            }
            d.workPrioritiesSaved = true;
            int eligible = FreeColonists(map).Count(TestScene.IsTestOperatorCandidate);
            string check = "";
            if (PickOrder(out _, out _, out GroundOrderRecord order))
            {
                LaunchCheckResult c = LaunchCoordinator.Validate(AerospaceGroundService.Require(), order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
                check = "订单 #" + order.orderId + " 检查：" + (c.ok ? "仍通过（异常）" : c.Summary);
            }
            Info("已模拟无人值守：关闭 " + n + " 名殖民者的研究工作；当前可值守候选=" + eligible + " 名（应为 0）。" + check + " 恢复用「恢复值守」。");
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "disable-operators", after = "eligible=" + eligible, debug = true, note = "模拟无人：研究工作关闭" });
        });

        public static void RestoreOperators() => Guard("50 恢复值守（恢复研究工作）", () =>
        {
            if (!RequireMap(out Map map)) return;
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            int n = 0;
            foreach (NFexpSavedWorkPriority saved in d.savedWorkPriorities.ToList())
            {
                if (saved == null) continue;
                Pawn? p = MapCompCache.FindThingById(map, saved.pawnId) as Pawn;
                if (p?.workSettings == null || p.WorkTypeIsDisabled(WorkTypeDefOf.Research)) continue;
                p.workSettings.SetPriority(WorkTypeDefOf.Research, Math.Max(1, saved.priority));
                n++;
            }
            d.savedWorkPriorities.Clear();
            d.workPrioritiesSaved = false;
            int eligible = FreeColonists(map).Count(TestScene.IsTestOperatorCandidate);
            Info("已恢复 " + n + " 名殖民者的研究工作优先级；当前可值守候选=" + eligible + " 名。");
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "restore-operators", after = "restored=" + n + ";eligible=" + eligible, debug = true });
        });

        public static void OperatorLeave() => Guard("50 操作员离岗", () =>
        {
            if (!RequireMap(out Map map)) return;
            if (!PickOrder(out _, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单/倒计时可测试离岗。"); return; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            Pawn? op = order.operatorPawnId >= 0 ? MapCompCache.FindThingById(map, order.operatorPawnId) as Pawn : null;
            if (op == null)
            {
                LaunchCheckResult check = LaunchCoordinator.Validate(AerospaceGroundService.Require(), order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
                op = check.operatorPawn ?? FreeColonists(map).FirstOrDefault(TestScene.IsTestOperatorCandidate);
            }
            if (op == null) { Say("没有可离岗的操作员候选（本图没有可用殖民者）。"); return; }
            SaveResearchPriority(d, op);
            if (op.jobs?.curJob != null && op.jobs.curJob.def == NfLaunchDefOf.DMSNF_LaunchControl)
                op.jobs.EndCurrentJob(JobCondition.InterruptForced);
            if (op.workSettings != null && !op.WorkTypeIsDisabled(WorkTypeDefOf.Research))
                op.workSettings.SetPriority(WorkTypeDefOf.Research, 0);
            d.workPrioritiesSaved = true;
            LaunchCheckResult after = LaunchCoordinator.Validate(AerospaceGroundService.Require(), order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
            Info("操作员 #" + op.thingIDNumber + " 已离岗（结束值守作业 + 关闭研究工作）；订单 #" + order.orderId + " 检查：" + (after.ok ? "仍通过（异常）" : after.Summary) + "。倒计时中会在下一 tick 自动中断并保留原箭。恢复用「恢复值守」。");
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "operator-leave", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, after = "operatorGone", firstFailure = after.ok ? "" : after.Summary, note = "操作员离岗（停用研究工作）" });
        });

        private static void TickPower(Map map)
        {
            for (int i = 0; i < 2; i++)
            {
                map.powerNetManager.UpdatePowerNetsAndConnections_First();
                map.powerNetManager.PowerNetsTick();
            }
        }

        public static void CutPower() => Guard("50 断电（flick）", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            CompLaunchConsole? console = pad.IsSimple ? null : LaunchCoordinator.FindConsoleForPad(pad);
            Thing? gen = TestScene.SceneThings(map, TestSceneDefs.Generator).FirstOrDefault();
            CompFlickable? flick = pad.parent.TryGetComp<CompFlickable>();
            string which = "发射工位";
            if (flick == null && console?.parent != null) { flick = console.parent.TryGetComp<CompFlickable>(); which = "发射控制台"; }
            if (flick == null && gen != null) { flick = gen.TryGetComp<CompFlickable>(); which = "发电机"; }
            if (flick == null) { Say("找不到可 flick 的供电组件（工位/控制台/发电机都没有 CompFlickable）；可用「拆除供电」场景：拆发电机后只补缺项。"); return; }
            flick.SwitchIsOn = false;
            TickPower(map);
            LaunchCheckResult after = LaunchCoordinator.Validate(AerospaceGroundService.Require(), order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
            Info("已关闭" + which + "供电 flick（SwitchIsOn=false）；工位供电=" + (pad.Powered ? "正常" : "断电") + "；控制台供电=" + (console == null ? "无" : (console.Powered ? "正常" : "断电")) + "；订单 #" + order.orderId + " 检查：" + (after.ok ? "仍通过（异常，可能尚未到供电 tick）" : after.Summary));
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "cut-power", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, after = "padPowered=" + pad.Powered + ";consolePowered=" + (console?.Powered ?? false), debug = true, note = "断电 flick：" + which });
        });

        public static void RestorePower() => Guard("50 恢复供电", () =>
        {
            if (!RequireMap(out Map map)) return;
            int n = 0;
            foreach (NFexpTestSceneRecord rec in NFexpDebugDirector.Require().sceneRecords.ToList())
            {
                if (rec == null || rec.kind != "facility") continue;
                Thing? t = TestScene.ThingOf(map, rec);
                CompFlickable? flick = t?.TryGetComp<CompFlickable>();
                if (flick != null && !flick.SwitchIsOn) { flick.SwitchIsOn = true; n++; }
            }
            Thing? gen = TestScene.SceneThings(map, TestSceneDefs.Generator).FirstOrDefault();
            gen?.TryGetComp<CompRefuelable>()?.Refuel(99999f);
            TickPower(map);
            int on = 0, total = 0;
            foreach (NFexpTestSceneRecord rec in NFexpDebugDirector.Require().sceneRecords.ToList())
            {
                if (rec == null || rec.kind != "facility") continue;
                CompPower? power = TestScene.ThingOf(map, rec)?.TryGetComp<CompPower>();
                if (power == null) continue;
                total++;
                if (power.PowerNet != null) on++;
            }
            Info("已恢复供电：恢复 flick " + n + " 个；已接电网 " + on + "/" + total + " 个需电设施；发电机已补燃料。");
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "restore-power", after = "flickRestored=" + n + ";connected=" + on + "/" + total, debug = true });
        });

        private static CompFlickable? FindFlickable(Thing? t) => t?.TryGetComp<CompFlickable>();

        public static void BlockStation() => Guard("50 场地受阻（挡住操作位）", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            LaunchCheckResult check = LaunchCoordinator.Validate(AerospaceGroundService.Require(), order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
            if (!check.stationCell.IsValid) { Say("没有可用的操作位（先检查工位/控制台是否齐全）。" + (check.issues.Count > 0 ? check.Summary : "")); return; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            int placed = 0;
            var cells = new List<IntVec3> { check.stationCell };
            cells.Add(check.stationCell + IntVec3.North);
            cells.Add(check.stationCell + IntVec3.South);
            cells.Add(check.stationCell + IntVec3.East);
            cells.Add(check.stationCell + IntVec3.West);
            foreach (IntVec3 c in cells)
            {
                if (!c.InBounds(map) || map.thingGrid.ThingsListAt(c).Count > 0) continue;
                Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel);
                wall.SetFaction(Faction.OfPlayer);
                Thing spawned = GenSpawn.Spawn(wall, c, map, Rot4.North);
                if (spawned == null) continue;
                d.obstacleThingIds.Add(spawned.thingIDNumber);
                d.sceneRecords.Add(new NFexpTestSceneRecord { kind = "obstacle", defName = spawned.def.defName, thingId = spawned.thingIDNumber, mapId = map.uniqueID, x = c.x, z = c.z, note = "block-station" });
                placed++;
            }
            LaunchCheckResult after = LaunchCoordinator.Validate(AerospaceGroundService.Require(), order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
            Info("已用 " + placed + " 段墙挡住操作位 " + check.stationCell + "（记录为本场障碍，可用「清除操作位障碍」移除）；订单 #" + order.orderId + " 检查：" + (after.ok ? "仍通过（异常：可能操作位未真正受阻）" : after.Summary));
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "block-station", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, after = "walls=" + placed + ";station=" + check.stationCell, firstFailure = after.ok ? "" : after.Summary, debug = true, note = "场地受阻：墙挡操作位" });
        });

        public static void ClearObstacles() => Guard("50 清除操作位障碍", () =>
        {
            if (!RequireMap(out Map map)) return;
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            int removed = 0;
            var ids = d.obstacleThingIds.ToList();
            foreach (int id in ids)
            {
                Thing? t = MapCompCache.FindThingById(map, id);
                if (t != null && !t.Destroyed && !(t is Pawn)) { t.Destroy(DestroyMode.Vanish); removed++; }
            }
            foreach (NFexpTestSceneRecord rec in d.sceneRecords.Where(r => r != null && r.kind == "obstacle").ToList())
            {
                Thing? t = TestScene.ThingOf(map, rec);
                if (t != null && !t.Destroyed && !(t is Pawn)) { t.Destroy(DestroyMode.Vanish); removed++; }
                d.sceneRecords.Remove(rec);
            }
            d.obstacleThingIds.Clear();
            Info("已清除本场操作位障碍 " + removed + " 段（仅清单记录；不动其它墙）。");
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "clear-obstacles", after = "removed=" + removed, debug = true });
        });

        public static void LastTickCancel() => Guard("50 倒计时最后一拍取消", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            AerospaceGroundService service = AerospaceGroundService.Require();
            int launchesBefore = service.Launches.Count;
            bool wasCountdown = order.phase == GroundOrderPhase.Countdown;
            if (!wasCountdown)
            {
                if (!LaunchCoordinator.TryBeginCountdown(order.orderId, out string beginReason)) { Say("无法开始倒计时：" + beginReason); return; }
            }
            if (order.phase != GroundOrderPhase.Countdown) { Say("订单当前不是倒计时（" + order.phase + "），无法做最后一拍取消。"); return; }
            // 直接把倒计时推进到最后一拍（1 tick），随即取消：不调用 TryLaunch，不产生发射记录
            order.countdownTicksLeft = 1;
            float fuelBefore = FuelingBridge.FuelKgOf(order);
            int payloadBefore = pad.Manifest?.Count ?? 0;
            LaunchCoordinator.CancelCountdown(order.orderId, "调试：倒计时最后一拍取消");
            int launchesAfter = service.Launches.Count;
            bool kept = order.phase == GroundOrderPhase.Built && Math.Abs(FuelingBridge.FuelKgOf(order) - fuelBefore) < 0.05f && (pad.Manifest?.Count ?? 0) == payloadBefore;
            Info("最后一拍取消（" + (wasCountdown ? "原先倒计时中" : "刚入倒计时") + "）：订单 #" + order.orderId + " phase=" + order.phase + "；燃料 " + fuelBefore.ToString("0.#") + " → " + FuelingBridge.FuelKgOf(order).ToString("0.#") + " kg；载荷 " + payloadBefore + " → " + (pad.Manifest?.Count ?? 0) + " 件；发射记录 " + launchesBefore + " → " + launchesAfter + "；判定=" + (kept && launchesBefore == launchesAfter ? "PASS：原箭/载荷/燃料保留，未发射" : "注意：状态异常"));
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "last-tick-cancel", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, before = "countdownLeft=1", after = order.phase + ";launches=" + launchesAfter, firstFailure = (kept && launchesBefore == launchesAfter) ? "" : "取消后状态异常", note = "倒计时最后一拍取消" });
        });

        public static void DoubleClickLaunch() => Guard("50 快速双击发射（TryBeginCountdown 两次）", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            AerospaceGroundService service = AerospaceGroundService.Require();
            int launchesBefore = service.Launches.Count;
            bool first = LaunchCoordinator.TryBeginCountdown(order.orderId, out string r1);
            OrderPhaseSnapshot snap = new OrderPhaseSnapshot(order);
            bool second = LaunchCoordinator.TryBeginCountdown(order.orderId, out string r2);
            int launchesAfter = service.Launches.Count;
            var sb = new StringBuilder();
            sb.AppendLine("订单 #" + order.orderId + " 快速双击 TryBeginCountdown：");
            sb.AppendLine("第 1 次：ok=" + first + "；reason=" + r1 + "；phase=" + snap.phaseAfterFirst);
            sb.AppendLine("第 2 次：ok=" + second + "；reason=" + r2 + "；phase=" + order.phase);
            sb.AppendLine("发射记录 " + launchesBefore + " → " + launchesAfter + "；判定：" + ((first && !second && (second ? false : true) && launchesAfter == launchesBefore) ? "PASS：第二次被拒绝（倒计时已在进行/重复发射被拒），未产生额外发射" : (!first ? "第一次未通过检查（见 reason）" : "注意：第二次未被拒或产生了发射，请检查")));
            Show("快速双击发射", sb.ToString());
            Info("双击测试：第一次=" + first + "，第二次=" + second + "（第二次应被拒绝）。");
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "double-click", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, after = "first=" + first + ";second=" + second + ";launches=" + launchesAfter, firstFailure = first && second ? "双击造成第二次接受" : "", note = "TryBeginCountdown ×2" });
        });

        private sealed class OrderPhaseSnapshot
        {
            public GroundOrderPhase phaseAfterFirst;
            public OrderPhaseSnapshot(GroundOrderRecord o) { phaseAfterFirst = o.phase; }
        }

        public static void ForcedRejectBeforeHandoff() => Guard("50 交接前强制拒绝", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            if (order.phase == GroundOrderPhase.Launched || order.phase == GroundOrderPhase.Failed || order.phase == GroundOrderPhase.Cancelled) { Say("订单已终止（" + order.phase + "），无法测试交接前拒绝。"); return; }
            AerospaceGroundService service = AerospaceGroundService.Require();
            service.forcedLaunchRejectReason = "调试：交接前强制拒绝（一次性；不使用则读档/取消清除）";
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            d.pendingKind = NFexpPendingKind.ForcedRejectHandoff;
            d.pendingOrderId = order.orderId;
            d.pendingSinceTick = Find.TickManager?.TicksGame ?? 0;
            d.pendingAttempts = 0;
            if (order.phase == GroundOrderPhase.Built)
            {
                if (!LaunchCoordinator.TryBeginCountdown(order.orderId, out string beginReason))
                {
                    service.forcedLaunchRejectReason = "";
                    d.ClearPending("");
                    Say("无法开始倒计时：" + beginReason);
                    return;
                }
            }
            else if (order.phase == GroundOrderPhase.Building || order.phase == GroundOrderPhase.Ordered)
            {
                service.forcedLaunchRejectReason = "";
                d.ClearPending("");
                Say("订单尚在施工（" + order.phase + "）：先完成施工/装载/加注，再执行本动作。");
                return;
            }
            if (order.phase == GroundOrderPhase.Countdown && order.countdownTicksLeft > 2) order.countdownTicksLeft = 2;
            Info("已设 forcedLaunchRejectReason 并开始倒计时：操作员到岗后自动执行 ForceFinishCountdown → 被强制拒绝 → 原箭/载荷/燃料保留、无飞行实体；结果会写入日志/追踪。");
            FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "forced-reject-set", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, after = "armed", debug = true, note = "交接前强制拒绝（一次性）" });
        });

        public static void FinishCountdownWhenReady() => Guard("50 推进倒计时并交接", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            if (order.phase == GroundOrderPhase.Launched) { Info("订单 #" + order.orderId + " 已离台（L" + order.launchId + "）。"); return; }
            if (order.phase != GroundOrderPhase.Built && order.phase != GroundOrderPhase.Countdown) { Say("订单当前为 " + order.phase + "；需要「已完工待命」或「倒计时中」。"); return; }
            if (order.phase == GroundOrderPhase.Built && !LaunchCoordinator.TryBeginCountdown(order.orderId, out string beginReason)) { Say("无法开始倒计时：" + beginReason); return; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            d.pendingKind = NFexpPendingKind.LaunchFinish;
            d.pendingOrderId = order.orderId;
            d.pendingSinceTick = Find.TickManager?.TicksGame ?? 0;
            d.pendingAttempts = 0;
            if (order.countdownTicksLeft > 2) order.countdownTicksLeft = 2;
            Info("已安排：操作员到岗后立刻执行 ForceFinishCountdown 完成倒计时并交接（真实 TryLaunch；发射成功只产生一组对应飞行实体）。当前倒计时=" + order.countdownTicksLeft + " tick；操作员=" + (order.operatorPawnId >= 0 ? "#" + order.operatorPawnId : "待指派") + "。");
        });

        // ══════════════════════════ 60 飞行与观察 追加 ══════════════════════════

        public static void StartViewing() => Guard("60 跟随观看", () =>
        {
            if (!LatestLaunch(out _, out LaunchRecord? rec, out LaunchMission? mission) || rec == null || mission == null) { Say("尚无发射任务可观看；先完成一次真实发射。"); return; }
            LaunchViewingService? service = LaunchViewingService.Instance;
            if (service == null) { Say("缺少 LaunchViewingService（PFL 阶段二未加载）。"); return; }
            bool ok = service.StartViewing(mission.missionId, null, out string reason);
            Info((ok ? "已开始跟随观看：" : "跟随观看未开始：") + reason + "（只读任务状态，不中止任务、不改变控制权）。");
            FlightTrace.Record(new FlightTraceEntry { source = "viewing", occurrence = "start-viewing", launchId = rec.launchId, missionId = rec.missionId, groupId = rec.groupId, after = "viewing=" + ok, note = reason });
        });

        public static void ExitViewing() => Guard("60 退出观看", () =>
        {
            if (!LatestLaunch(out _, out LaunchRecord? rec, out LaunchMission? mission) || rec == null || mission == null) { Say("尚无发射任务可退出观看。"); return; }
            LaunchViewingService? service = LaunchViewingService.Instance;
            if (service == null) { Say("缺少 LaunchViewingService。"); return; }
            bool was = service.IsViewing(mission.missionId);
            bool ok = service.ExitViewing(mission.missionId, "NFexp 调试退出观看");
            Info((ok ? "已退出观看" : "当前没有可退出的观看会话") + "（之前 viewing=" + was + "）；任务状态=" + mission.status + "（未中止、未切换控制权）。");
            FlightTrace.Record(new FlightTraceEntry { source = "viewing", occurrence = "exit-viewing", launchId = rec.launchId, missionId = rec.missionId, groupId = rec.groupId, after = "viewing=" + service.IsViewing(mission.missionId) + ";mission=" + mission.status, note = "退出观看不中止任务" });
        });

        public static void PauseGame() => Guard("60 暂停游戏（飞行中检查）", () =>
        {
            Find.TickManager?.Pause();
            Info("游戏已暂停；可用「飞行只读查询」检查任务/遥测/轨道判据。");
        });

        public static void BreakpointAltitude() => Guard("60 阶段断点：高度达目标 90%", () =>
        {
            if (!LatestLaunch(out _, out LaunchRecord? rec, out LaunchMission? mission) || rec == null) { Say("尚无发射记录；先完成一次真实发射。"); return; }
            if (rec.settled) { Say("发射 L" + rec.launchId + " 已结算（" + rec.status + "），无需再设飞行断点。"); return; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            d.pendingKind = NFexpPendingKind.FlightBreakpointAltitude;
            d.pendingOrderId = rec.orderId;
            d.pendingLaunchId = rec.launchId;
            d.pendingSinceTick = Find.TickManager?.TicksGame ?? 0;
            d.pendingAttempts = 0;
            Info("已设飞行断点：L" + rec.launchId + " 高度达到目标 90% 且尚未圆化时暂停（已圆化/任务终止也会暂停并报告）；越界/已结算会报告原因。");
        });

        public static void BreakpointTerminal() => Guard("60 阶段断点：任务终止/结算", () =>
        {
            if (!LatestLaunch(out _, out LaunchRecord? rec, out LaunchMission? mission) || rec == null) { Say("尚无发射记录；先完成一次真实发射。"); return; }
            if (rec.settled) { Say("发射 L" + rec.launchId + " 已结算（" + rec.status + "），无需再设飞行断点。"); return; }
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            d.pendingKind = NFexpPendingKind.FlightBreakpointTerminal;
            d.pendingOrderId = rec.orderId;
            d.pendingLaunchId = rec.launchId;
            d.pendingSinceTick = Find.TickManager?.TicksGame ?? 0;
            d.pendingAttempts = 0;
            Info("已设飞行断点：L" + rec.launchId + " 任务终止/结算/编队丢失时暂停并报告。");
        });

        public static void ClearFlightBreakpoint() => Guard("60 清除飞行断点", () =>
        {
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            if (d == null) return;
            if (d.pendingKind == NFexpPendingKind.FlightBreakpointAltitude || d.pendingKind == NFexpPendingKind.FlightBreakpointTerminal)
            {
                d.ClearPending("清除飞行断点");
                Info("已清除飞行断点。");
            }
            else Info("当前没有飞行断点（挂起=" + d.pendingKind + "）。");
        });

        private static void InjectFlightFailure(string why)
        {
            Guard("60 注入飞行失败", () =>
            {
                AerospaceGroundService service = AerospaceGroundService.Require();
                service.forcedFlightFailure = true;
                service.forcedFlightFailureReason = why;
                Info("已注入下一次飞行失败：" + why + "（一次性；读档清除；只影响下一次观察结算，不改 PFL 物理；不发奖）。");
                FlightTrace.Record(new FlightTraceEntry { source = "inject", occurrence = "forced-flight-failure", after = why, debug = true, note = "一次性强制飞行失败注入（service.forcedFlightFailure）" });
            });
        }

        public static void InjectCircularizationFailure() => InjectFlightFailure("调试注入：圆化失败（一次性，仅影响下一次观察结算）");
        public static void InjectEntityLost() => InjectFlightFailure("调试注入：失去实体（一次性，仅影响下一次观察结算）");

        public static void OrbitCriteriaReport() => Guard("60 轨道判据与奖励条件", () =>
        {
            Show("轨道判据与奖励条件（只读）", BuildFlightReport());
            Info("轨道判据已生成（只读）。");
        });

        // ══════════════════════════ 70 返航、对接和业务 追加 ══════════════════════════

        public static void PrepareReentry() => Guard("70 准备再入前测试场景（诊断）", () =>
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            var sb = new StringBuilder();
            sb.AppendLine("【真实再入前测试场景（诊断）】");
            sb.AppendLine("A5 活动：开放研究=" + (program?.IsActivityOpen(AerospaceConstants.ActivityReentryThermalProtectionTest) == true ? "是" : "否") + "；记录=" + (program?.HasRecord(AerospaceConstants.ActivityReentryThermalProtectionTest) == true ? "有" : "无") + "；成功次数=" + (program?.SuccessCount(AerospaceConstants.ActivityReentryThermalProtectionTest) ?? 0));
            sb.AppendLine("PFL 缺口：无无图再入穿过大气并成功回收的结果接口（FollowUpMissions.SourceDiagnostics 明确 A5 缺少事件来源）；LandingTransitService 拒绝无源地图编队。");
            sb.AppendLine("因此无法由调试菜单准备真实再入前场景；不拿探空/入轨冒充 A5。可观察：真实入轨后的 L 记录（" + string.Join("、", AerospaceGroundService.Require().Launches.Select(l => "L" + l.launchId + ":" + l.missionKind + ":" + l.status)) + "）；入轨结果见菜单 60。");
            sb.AppendLine("A5 合格来源：无（真实返回接口就绪前）；隔离演示：菜单 10 模拟 A5（只进模拟账，不触发正式奖励）。");
            Show("准备再入前测试场景（PFL 缺口诊断）", sb.ToString());
            Info("再入前场景诊断已生成：PFL 缺无图再入/回收结果接口。");
        });

        public static void PrepareDocking() => Guard("70 准备双器接近前测试场景（诊断）", () =>
        {
            var sb = new StringBuilder();
            sb.AppendLine("【双器接近/对接前测试场景（诊断）】");
            CraftRegistry? registry = CraftRegistry.Instance;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            sb.AppendLine("CraftRegistry=" + (registry != null ? registry.Crafts.Count + " 艘船籍" : "缺失") + "；CraftDockingLedger=" + (ledger != null ? ledger.Relations.Count + " 条关系" : "缺失"));
            if (registry != null && sg != null)
            {
                int orbits = 0;
                foreach (CraftRecord c in registry.Crafts)
                {
                    if (c == null) continue;
                    SpaceEntityGroup? g = c.groupId >= 0 ? sg.GetGroupById(c.groupId) : null;
                    if (g != null && g.IsCircularOrbit) orbits++;
                }
                sb.AppendLine("在轨圆轨船籍：" + orbits + " 艘（A6 要求两艘不同船籍都在轨 + 真实对接关系 + 距离 ≤ " + FollowUpMissions.DockingMaxRendezvousKm.ToString("0") + " km）");
            }
            sb.AppendLine("PFL 提供 CraftDockingService（Dock/Undock/Search/PlanDock）与 CraftDockingLedger；NF 当前没有「无图双器接近」场景创建入口，也不能改 PFL 物理来伪造接近。");
            sb.AppendLine("可做：真实两艘在轨船完成交会对接后，FollowUpMissions.ObserveDocking 自动核实并提交 A6；用「A6 对接只读扫描」查看 Relations/在轨/交会探针距离与是否结算。A6 当前记录=" + (AerospaceProgram.Instance?.HasRecord(AerospaceConstants.ActivityRendezvousDocking) == true ? "有" : "无") + "。");
            Show("准备双器接近前测试场景（诊断）", sb.ToString());
            Info("双器接近场景诊断已生成。");
        });

        public static void InjectRecoveryFailure() => InjectFlightFailure("调试注入：回收/返回失败（一次性，仅影响下一次观察结算；A5 无来源）");

        private static void PreviewUnsuccessfulNoSource(string label, string eventType, string missionKind, string sourceKind, string note)
        {
            Guard(label, () =>
            {
                AerospaceProgram program = AerospaceProgram.Require();
                var evt = new AerospaceEvent
                {
                    sourceKind = sourceKind, sourceInstanceId = "debug:" + sourceKind + ":" + eventType, occurrenceId = "debug-occurrence",
                    eventType = eventType, missionKind = missionKind, success = false, debug = true,
                    payloadDefNames = new List<string> { AerospaceConstants.SciencePayloadDefName }, note = note
                };
                ActivitySettlement p = program.Preview(evt);
                var sb = new StringBuilder();
                sb.AppendLine(label + "（合成 debug 事件，仅 Preview，不写任何账）");
                sb.AppendLine("事件：source=" + evt.sourceInstanceId + " occurrence=" + evt.occurrenceId + " event=" + evt.eventType + " mission=" + evt.missionKind + " success=" + evt.success + " debug=" + evt.debug);
                sb.AppendLine("预览结果：accepted=" + p.accepted + " duplicate=" + p.duplicate + " reject=" + p.rejectReason);
                sb.AppendLine("判定：" + (p.accepted ? "异常：失败事件不应被接受" : "PASS：失败/未交付/未返航事件被拒（不占次数、不给数据、不生成记录）"));
                sb.AppendLine("来源诊断：" + (FollowUpMissions.SourceDiagnostics().FirstOrDefault(x => x.Contains(eventType)) ?? "（无）"));
                sb.AppendLine("说明：无权威来源的活动只能进隔离模拟账（菜单 10 的 Simulate/debug=true）；正式账绝不由调试菜单写入。" + note);
                Show(label, sb.ToString());
                Info(label + "：失败事件预览被拒（" + p.rejectReason + "）；仅只读预览。");
                FlightTrace.Record(new FlightTraceEntry { source = "inject", occurrence = "preview-rejected", activity = eventType, after = "accepted=" + p.accepted + ";reject=" + p.rejectReason, debug = true, note = label + "（只读预览，不写账）" });
            });
        }

        public static void InjectInterfaceReject() => PreviewUnsuccessfulNoSource("注入：接口拒绝（A6 对接失败/被拒）", AerospaceConstants.EventRendezvousDockingComplete, AerospaceConstants.MissionDocking, "debug-interface-reject", "无真实对接关系/接口不兼容时 A6 不合格。");
        public static void InjectApproachOnly() => Guard("注入：仅靠近（A6 不结算说明）", () =>
        {
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            var sb = new StringBuilder();
            sb.AppendLine("【仅靠近（A6 不结算）】FollowUpMissions.ObserveDocking 只在：CraftDockingLedger 存在真实对接关系 + 两艘不同船籍都在轨 + TryGetRendezvousProbe 距离 ≤ " + FollowUpMissions.DockingMaxRendezvousKm.ToString("0") + " km 时提交 A6；没有对接关系的“仅靠近”不会写账。");
            sb.AppendLine("当前对接关系数=" + (ledger?.Relations.Count ?? 0) + "；真实接近可在「A6 对接只读扫描」看距离/相位/是否结算。");
            sb.AppendLine("合成 debug 事件（success=true、debug=true，仅 Preview）：");
            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program != null)
            {
                var evt = new AerospaceEvent { sourceKind = "debug-approach-only", sourceInstanceId = "debug:approach-only", occurrenceId = "approach-only", eventType = AerospaceConstants.EventRendezvousDockingComplete, missionKind = AerospaceConstants.MissionDocking, success = true, debug = true, note = "仅靠近（无对接关系）" };
                ActivitySettlement p = program.Preview(evt);
                sb.AppendLine("  preview accepted=" + p.accepted + " duplicate=" + p.duplicate + " reject=" + p.rejectReason + "（仅供说明：真正 A6 来源必须有对接关系；不要用此事件提交正式账）");
            }
            Show("注入：仅靠近（A6 说明）", sb.ToString());
            Info("仅靠近说明已生成：A6 需真实对接关系；仅靠近不结算。");
        });
        public static void InjectSupplyNotDelivered() => PreviewUnsuccessfulNoSource("注入：补给未交付（A8 业务）", AerospaceConstants.EventRoutineSpaceOperation, AerospaceConstants.MissionRoutine, "debug-supply", "PFL 无补给交付业务任务来源（A8 未接通）。");
        public static void InjectShuttleNotReturned() => PreviewUnsuccessfulNoSource("注入：穿梭未返航（A9）", AerospaceConstants.EventShuttleFlight, AerospaceConstants.MissionShuttle, "debug-shuttle", "PFL 无地表↔轨道穿梭任务来源（A9 未接通）。");

        public static void EvidenceReport() => Guard("70 证据与 A2/A5/A6/A8/A9 合格性", () =>
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            var sb = new StringBuilder();
            sb.AppendLine("【后续活动证据与合格性（A2/A5/A6/A8/A9）】");
            (string label, string def, string mission)[] items =
            {
                ("A2 探空", AerospaceConstants.ActivitySoundingRocketLaunch, AerospaceConstants.MissionSounding),
                ("A5 再入", AerospaceConstants.ActivityReentryThermalProtectionTest, AerospaceConstants.MissionReentry),
                ("A6 对接", AerospaceConstants.ActivityRendezvousDocking, AerospaceConstants.MissionDocking),
                ("A8 业务", AerospaceConstants.ActivityRoutineSpaceOperation, AerospaceConstants.MissionRoutine),
                ("A9 穿梭", AerospaceConstants.ActivityShuttleFlight, AerospaceConstants.MissionShuttle)
            };
            List<string> diag = FollowUpMissions.SourceDiagnostics();
            foreach (var it in items)
            {
                IReadOnlyList<ActivityReceipt> receipts = program?.AllFormalReceipts.Where(r => r != null && r.activityDefName == it.def).ToList() ?? new List<ActivityReceipt>();
                IReadOnlyList<ActivityReceipt> debugReceipts = program?.AllDebugReceipts.Where(r => r != null && r.activityDefName == it.def).ToList() ?? new List<ActivityReceipt>();
                string source = diag.FirstOrDefault(x => x.StartsWith(it.def + "：", StringComparison.Ordinal)) ?? "（无来源诊断）";
                sb.AppendLine("· " + it.label + "（" + it.def + "）：正式记录=" + (program?.HasRecord(it.def) == true ? "有" : "无") + "；正式成功次数=" + (program?.SuccessCount(it.def) ?? 0) + "；正式收据=" + receipts.Count + "；模拟收据=" + debugReceipts.Count);
                sb.AppendLine("    是否合格=" + (receipts.Count > 0 ? "有正式证据" : "无正式证据（仅模拟账不算）") + "；来源：" + source);
                if (receipts.Count > 0)
                {
                    ActivityReceipt last = receipts[receipts.Count - 1];
                    sb.AppendLine("    最近正式证据：source=" + last.sourceInstanceId + " occurrence=" + last.occurrenceId + " dataGain=" + last.dataGain.ToString("0.###") + " tick=" + last.gameTick.ToString("0") + " related=" + last.relatedId);
                }
            }
            // 大气层历史/返回/回收/对接双方/交付往返
            sb.AppendLine("出大气层历史：PFL 当前不提供无图弹道出大气层历史/再入穿越记录（A2/A5 未接通）；入轨真实记录见菜单 60。");
            sb.AppendLine("返回与回收结果：PFL 无无图返回/回收结果接口；LaunchRecord 中 Sounding/Reentry 任务状态=" + string.Join("、", AerospaceGroundService.Require().Launches.Where(l => l != null && l.missionKind != FirstFlightPreset.MissionOrbital).Select(l => "L" + l.launchId + ":" + l.missionKind + ":" + l.status)) + "（空=尚无）。");
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            sb.AppendLine("对接双方：" + (ledger == null || ledger.Relations.Count == 0 ? "无真实对接关系（CraftDockingLedger.Relations 为空）" : string.Join("、", ledger.Relations.Where(r => r != null).Select(r => "host#" + r.hostCraftId + "+visitor#" + r.visitorCraftId + "(" + (r.operationId ?? "") + ")"))));
            sb.AppendLine("交付/往返完成证据：A8/A9 无真实任务来源（PFL 无补给交付/穿梭任务），故无交付与往返证据；不得由调试事件写入正式账。");
            Show("后续活动证据与合格性", sb.ToString());
            Info("证据与合格性报告已生成。");
        });

        // ══════════════════════════ 80 结算与读档 追加 ══════════════════════════

        private static AerospaceEvent? EventFromReceipt(ActivityReceipt r)
        {
            if (r == null) return null;
            ActivityRule? rule = AerospaceProgram.RuleFor(r.activityDefName);
            return new AerospaceEvent
            {
                sourceKind = r.sourceKind, sourceInstanceId = r.sourceInstanceId, occurrenceId = r.occurrenceId,
                eventType = r.eventType, missionKind = r.missionKind, testKind = rule?.testKind ?? "",
                success = true, payloadDefNames = rule?.requiresSciencePayload == true ? new List<string> { AerospaceConstants.SciencePayloadDefName } : new List<string>(),
                multiplier = r.multiplier, debug = false, relatedId = r.relatedId, note = "preview rebuilt from formal receipt"
            };
        }

        public static void PreviewDuplicateFormal() => Guard("80 预览重复正式事件（不提交）", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            IReadOnlyList<ActivityReceipt> recent = program.RecentFormalReceipts(1);
            ActivityReceipt? last = recent.Count > 0 ? recent[recent.Count - 1] : null;
            if (last == null) { Say("尚无正式收据：先完成一次真实活动，或先用模拟账（菜单 10）演示。"); return; }
            AerospaceEvent? evt = EventFromReceipt(last);
            if (evt == null) { Say("无法重建事件。"); return; }
            ActivitySettlement p = program.Preview(evt);
            var sb = new StringBuilder();
            sb.AppendLine("正式事件重复预览（仅 Preview，未 Submit）：");
            sb.AppendLine("来源键=" + evt.sourceInstanceId + "；发生项=" + evt.occurrenceId + "；事件=" + evt.eventType + "/" + evt.missionKind + "；活动=" + last.activityDefName);
            sb.AppendLine("预览：accepted=" + p.accepted + " duplicate=" + p.duplicate + " reject=" + p.rejectReason + "；summary=" + p.summary);
            sb.AppendLine("命中条件：" + DescribeSettlement(p));
            sb.AppendLine("说明：同一 source/occurrence 已在正式账（收据与 consumedKeys）；重复 Submit 只会 duplicate 并拒绝，不发奖。此处只读预览，未写账；正式收据仍=" + program.ReceiptCount + "。");
            Show("预览重复正式事件", sb.ToString());
            Info("重复正式事件预览：duplicate=" + p.duplicate + "（未提交）。");
        });

        public static void ReplayFormalPreview() => Guard("80 重放已结算 L 记录（只预览不提交）", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            LaunchRecord? settled = null;
            foreach (LaunchRecord l in AerospaceGroundService.Require().Launches)
                if (l != null && l.settled && l.orbitSuccess) settled = l;
            var sb = new StringBuilder();
            if (settled != null)
            {
                var evt = new AerospaceEvent
                {
                    sourceKind = "launch", sourceInstanceId = "launch:" + settled.launchId, occurrenceId = "orbit-insertion",
                    eventType = AerospaceConstants.EventOrbitInsertion, missionKind = AerospaceConstants.MissionOrbital,
                    success = true, payloadDefNames = new List<string>(settled.payloadDefNames ?? new List<string>()), debug = false,
                    relatedId = "mission:" + settled.missionId + ";entity:" + settled.entityId + ";group:" + settled.groupId,
                    note = "preview duplicate submit of settled launch (not submitted)"
                };
                ActivitySettlement p = program.Preview(evt);
                sb.AppendLine("重放已结算 L" + settled.launchId + "（source=launch:" + settled.launchId + "; occurrence=orbit-insertion; debug=false）——仅 Preview，未 Submit：");
                sb.AppendLine("accepted=" + p.accepted + " duplicate=" + p.duplicate + " reject=" + p.rejectReason + "；" + DescribeSettlement(p));
                sb.AppendLine("判定：" + (p.duplicate ? "PASS：同一 launchId 重放被去重（不发奖）；正式收据=" + program.ReceiptCount + " 未变" : "注意：预览未显示 duplicate（可能该 L 未成功结算或账本异常）"));
                Show("重放已结算 L 记录（只预览）", sb.ToString());
                Info("已结算 L 记录重复预览：duplicate=" + p.duplicate + "（未提交）。");
            }
            else
            {
                IReadOnlyList<ActivityReceipt> recent = program.RecentFormalReceipts(1);
                ActivityReceipt? last = recent.Count > 0 ? recent[recent.Count - 1] : null;
                if (last == null) { Say("尚无已结算正式记录可重放预览。"); return; }
                AerospaceEvent? evt = EventFromReceipt(last);
                ActivitySettlement p = program.Preview(evt!);
                sb.AppendLine("尚无已结算 L 记录，改用最近正式收据（" + last.activityDefName + "）预览重复：accepted=" + p.accepted + " duplicate=" + p.duplicate + " reject=" + p.rejectReason);
                Show("重放正式收据（只预览）", sb.ToString());
                Info("已用正式收据预览重复：duplicate=" + p.duplicate);
            }
        });

        public static void PreviewA3WithoutA4() => Guard("80 模拟已写 A3 未写 A4（隔离纯核演示）", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            IReadOnlyList<ActivityRule> all = AerospaceProgram.LoadRules();
            List<ActivityRule> withoutA4 = all.Where(r => r.defName != AerospaceConstants.ActivityOrbitalPayloadCalibration).ToList();
            if (!oneHas(all, AerospaceConstants.ActivityOrbitalInsertionDeployment) || !oneHas(all, AerospaceConstants.ActivityOrbitalPayloadCalibration)) { Say("缺少 A3/A4 活动规则。"); return; }
            Func<string, bool> openAlways = _ => true; // 纯演示用：不依赖当前研究进度，也不写真实账本
            var state = new LedgerState();
            var evt = new AerospaceEvent
            {
                sourceKind = "demo-a3-only", sourceInstanceId = "demo:orbit:1", occurrenceId = "orbit-insertion",
                eventType = AerospaceConstants.EventOrbitInsertion, missionKind = AerospaceConstants.MissionOrbital,
                success = true, payloadDefNames = new List<string> { AerospaceConstants.SciencePayloadDefName }, debug = true,
                relatedId = "demo-only", note = "pure local LedgerState demo (not persisted)"
            };
            ActivitySettlement first = ActivityLedgerCore.Settle(state, withoutA4, openAlways, evt);
            ActivitySettlement second = ActivityLedgerCore.Settle(state, all, openAlways, evt);
            var sb = new StringBuilder();
            sb.AppendLine("【已写 A3 未写 A4 → 补写说明】（纯本地 LedgerState，临时状态，不写真实正式/模拟账）");
            sb.AppendLine("第 1 次（规则集故意去掉 A4）：" + (first.accepted ? "接受" : "拒绝:" + first.rejectReason) + "；" + DescribeSettlement(first));
            sb.AppendLine("第 2 次（同一 source/occurrence，全规则集）：accepted=" + second.accepted + " duplicate=" + second.duplicate + " reject=" + second.rejectReason + "；" + DescribeSettlement(second));
            bool a4Added = second.grants.Any(g => g.activityDefName == AerospaceConstants.ActivityOrbitalPayloadCalibration && g.recordCreated);
            bool a3Dup = second.duplicate || second.rejectReason.Contains("重复");
            sb.AppendLine("判定：" + (a4Added ? "PASS：同一事件重放时只补缺的 A4 记录（A3 已消费不重复发）；" : "注意：A4 未补写（请检查规则/输入）；") + (second.accepted ? "accepted=true" : "accepted=false（重复整体被拒；若实现按“只补缺项”则 accepted 可能为 false 但 grants 含 A4）"));
            sb.AppendLine("说明：A3/A4 共用同一 OrbitInsertion 事件；正式链路由 FlightObserver.Submit 一次命中多规则，逐活动去重、只补缺项。真实账本当前：A3=" + (program.HasRecord(AerospaceConstants.ActivityOrbitalInsertionDeployment) ? "有" : "无") + "，A4=" + (program.HasRecord(AerospaceConstants.ActivityOrbitalPayloadCalibration) ? "有" : "无") + "（正式收据 " + program.ReceiptCount + " 条；未受本演示影响）。");
            Show("已写 A3 未写 A4 的补写说明（隔离纯核）", sb.ToString());
            Info("A3 未写 A4 补写演示完成（纯本地状态，不写账）。");
        });

        private static bool oneHas(IReadOnlyList<ActivityRule> rules, string defName) => rules.Any(r => r.defName == defName);

        public static void DockRoleSwap() => Guard("80 调换双方上报顺序（去重说明）", () =>
        {
            IReadOnlyList<ActivityRule> all = AerospaceProgram.LoadRules();
            List<ActivityRule> dockRules = all.Where(r => r.defName == AerospaceConstants.ActivityRendezvousDocking).ToList();
            if (dockRules.Count == 0) { Say("缺少 A6 活动规则。"); return; }
            Func<string, bool> openAlways = _ => true;
            var state = new LedgerState();
            string opA = "dock-mech:alpha", opB = "dock-mech:beta";
            string normA = FollowUpMissions.NormalizeDockOccurrence(opA), normB = FollowUpMissions.NormalizeDockOccurrence(opB);
            int lo = Math.Min(7, 9), hi = Math.Max(7, 9);
            string sourceId = "dockpair:" + lo + ":" + hi;
            var evt1 = new AerospaceEvent { sourceKind = "docking", sourceInstanceId = sourceId, occurrenceId = normA, eventType = AerospaceConstants.EventRendezvousDockingComplete, missionKind = AerospaceConstants.MissionDocking, success = true, debug = true, note = "host=7 visitor=9" };
            var evt2 = new AerospaceEvent { sourceKind = "docking", sourceInstanceId = sourceId, occurrenceId = normB, eventType = AerospaceConstants.EventRendezvousDockingComplete, missionKind = AerospaceConstants.MissionDocking, success = true, debug = true, note = "host=9 visitor=7 (roles swapped)" };
            ActivitySettlement s1 = ActivityLedgerCore.Settle(state, dockRules, openAlways, evt1);
            ActivitySettlement s2 = ActivityLedgerCore.Settle(state, dockRules, openAlways, evt2);
            var sb = new StringBuilder();
            sb.AppendLine("【A6 调换双方上报顺序/角色颠倒去重】（纯本地 LedgerState 演示，不写真实账）");
            sb.AppendLine("NormalizeDockOccurrence：'" + opA + "' → '" + normA + "'；'" + opB + "' → '" + normB + "'（均归一为 dock-mech）");
            sb.AppendLine("来源键按排序后的 craftId 对：dockpair:" + lo + ":" + hi + "（host/visitor 互换仍是同一来源键）");
            sb.AppendLine("第 1 次 host=7 visitor=9：" + (s1.accepted ? "接受" : "拒绝:" + s1.rejectReason) + "；" + DescribeSettlement(s1));
            sb.AppendLine("第 2 次 host=9 visitor=7（角色颠倒）：accepted=" + s2.accepted + " duplicate=" + s2.duplicate + " reject=" + s2.rejectReason + "；" + DescribeSettlement(s2));
            sb.AppendLine("判定：" + (s1.accepted && !s2.accepted && s2.duplicate ? "PASS：调换双方上报顺序/角色颠倒只算一次（去重）" : "注意：未按预期去重（请检查 A6 来源键/发生项归一）"));
            sb.AppendLine("另有操作键归一：" + FollowUpMissions.NormalizeDockOccurrence("dock-mech:any-other") + "（同一 A6 活动键）");
            Show("A6 双方上报顺序/角色颠倒去重说明", sb.ToString());
            Info("A6 角色颠倒去重演示完成（纯本地状态）。");
        });

        public static void NoAuthorityCheck() => Guard("80 无权威来源事件只能进调试账", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            var evt = new AerospaceEvent
            {
                sourceKind = "debug-manual", sourceInstanceId = "debug-manual:launch-success:1", occurrenceId = "launch-success",
                eventType = AerospaceConstants.EventLaunchSuccess, missionKind = AerospaceConstants.MissionSounding,
                success = true, payloadDefNames = new List<string> { AerospaceConstants.SciencePayloadDefName }, debug = false,
                note = "no authoritative source"
            };
            ActivitySettlement formalPreview = program.Preview(evt);
            ActivitySettlement debugPreview = program.Preview(new AerospaceEvent
            {
                sourceKind = evt.sourceKind, sourceInstanceId = evt.sourceInstanceId, occurrenceId = evt.occurrenceId, eventType = evt.eventType,
                missionKind = evt.missionKind, success = true, payloadDefNames = new List<string>(evt.payloadDefNames), debug = true, note = "debug ledger only"
            });
            var sb = new StringBuilder();
            sb.AppendLine("【无权威来源的事件只能进调试账】以 A2 探空（LaunchSuccess/Sounding）为例：FollowUpMissions 明确 A2 缺少事件来源（PFL 无无图弹道/探空返回接口），调试菜单不会正式 Submit 这种事件。");
            sb.AppendLine("同一事件（debug=false）Preview：accepted=" + formalPreview.accepted + " duplicate=" + formalPreview.duplicate + " reject=" + formalPreview.rejectReason + "；" + DescribeSettlement(formalPreview));
            sb.AppendLine("同一事件（debug=true）Preview：accepted=" + debugPreview.accepted + " duplicate=" + debugPreview.duplicate + " reject=" + debugPreview.rejectReason + "；" + DescribeSettlement(debugPreview));
            sb.AppendLine("当前正式账：数据=" + program.Data.ToString("0.###") + "，收据=" + program.ReceiptCount + "，A2 记录=" + (program.HasRecord(AerospaceConstants.ActivitySoundingRocketLaunch) ? "有" : "无") + "；模拟账收据=" + program.DebugReceiptCount + "。");
            sb.AppendLine("纪律：真实来源（FollowUpMissions.SourceDiagnostics）未接通的 A2/A5/A8/A9 只能进隔离模拟账（菜单 10 的 Simulate/debug=true）；正式账只由 LaunchCoordinator→FlightObserver/FollowUpMissions 等权威入口写入。此动作未提交任何事件。");
            sb.AppendLine("A2 来源：" + (FollowUpMissions.SourceDiagnostics().FirstOrDefault(x => x.Contains(AerospaceConstants.ActivitySoundingRocketLaunch)) ?? ""));
            Show("无权威来源 → 只能进调试账（只读说明）", sb.ToString());
            Info("无权威来源事件说明已生成（未写正式账）。");
        });

        public static void SaveLoadBaseline() => Guard("80 存档前后差异基线", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            AerospaceGroundService service = AerospaceGroundService.Require();
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            var sb = new StringBuilder();
            sb.AppendLine("【存档前后差异基线】（存读档需玩家操作；存前/读后各执行本动作，数字应一致。权威结算防重以 AerospaceProgram 收据为准）");
            sb.AppendLine("tick=" + (Find.TickManager?.TicksGame ?? 0) + " · testMarker=" + (program.testMarker ? "true" : "false"));
            sb.AppendLine("账本：" + program.Describe());
            sb.AppendLine("正式收据=" + program.ReceiptCount + "；正式重放键数见 Describe 的“重放键”；模拟收据=" + program.DebugReceiptCount + "；记录=" + program.RecordCount + "；数据=" + program.Data.ToString("0.###") + "（收据 " + program.FormalDataFromReceipts.ToString("0.###") + " + 调整 " + program.DebugDataAdjustment.ToString("0.###") + "）");
            sb.AppendLine("订单：" + service.Orders.Count + " 条（" + string.Join(",", service.Orders.Where(o => o != null).Select(o => "#" + o.orderId + ":" + o.phase + ":craft" + o.craftId + ":L" + o.launchId)) + "）");
            sb.AppendLine("发射记录：" + service.Launches.Count + " 条（" + string.Join(",", service.Launches.Where(l => l != null).Select(l => "L" + l.launchId + ":" + l.status + ":settled=" + l.settled)) + "）");
            sb.AppendLine("下一个订单/发射序号（预览）：订单服务 nextLaunch=" + service.NextLaunchSerialPreview + "；批次/发射号由账本持久化递增（不在此调用分配）。");
            sb.AppendLine("强制开关（存读档应清除/不使用）：forcedLaunchRejectReason='" + service.forcedLaunchRejectReason + "' forcedFlightFailure=" + service.forcedFlightFailure + " ｜ 读档后这些应为空/false（服务自身 PostLoadInit 清除）。");
            sb.AppendLine("测试场清单=" + (d?.sceneRecords.Count ?? 0) + " 条；断点=" + (d?.pendingKind.ToString() ?? "无") + "（读档后挂起断点应清空）；追踪 run=" + FlightTrace.RunId + "（非持久诊断，不参与结算）。");
            sb.AppendLine("读档后复核要点：数据/记录/收据/重放键数、订单相位与 craft/launch ID、发射状态、testMarker 不变；同一事件重放应 duplicate（用 80 的预览/重放动作验证）。");
            string text = sb.ToString();
            string fileName = "";
            try { DebugReportExporter.Export("NFexp_SaveLoadBaseline", text, out fileName); } catch (Exception e) { Log.Warning("[NFexp·基线] 导出失败：" + e.Message); }
            Show("存档前后差异基线", text + (fileName.Length > 0 ? "\n（已导出 " + fileName + "）" : ""));
            Info("存档基线已生成" + (fileName.Length > 0 ? "并导出 " + fileName : "") + "。");
        });

        public static void ReceiptsReport() => Guard("80 收据/拒绝/去重报告", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            var sb = new StringBuilder();
            sb.AppendLine("【收据：来源键/活动键/命中条件/旧值/增量/新值/记录】正式 " + program.ReceiptCount + " 条；模拟 " + program.DebugReceiptCount + " 条");
            void Append(string title, IEnumerable<ActivityReceipt> receipts)
            {
                sb.AppendLine("── " + title + "（最近 16）──");
                foreach (ActivityReceipt r in receipts.Skip(Math.Max(0, receipts.Count() - 16)))
                {
                    if (r == null) continue;
                    double oldData = r.dataTotalAfter - r.dataGain;
                    sb.AppendLine("· key=" + r.key + " | 来源键=" + r.sourceInstanceId + " | 发生项/活动键=" + r.occurrenceId + " | 活动=" + r.activityDefName + " | 事件=" + r.eventType + "/" + r.missionKind + " | " + (r.debug ? "[模拟]" : "[正式]"));
                    sb.AppendLine("    旧值=" + oldData.ToString("0.###") + " → 增量=+" + r.dataGain.ToString("0.###") + " → 新值=" + r.dataTotalAfter.ToString("0.###") + "；priorCount=" + r.priorCount + "；decay=" + r.decayFactor.ToString("0.####") + "；multiplier=" + r.multiplier.ToString("0.###") + "；recordCreated=" + r.recordCreated + "；tick=" + r.gameTick.ToString("0") + "；related=" + r.relatedId + (string.IsNullOrEmpty(r.note) ? "" : "；note=" + r.note));
                }
                if (receipts.Count() == 0) sb.AppendLine("（无收据）");
            }
            Append("正式收据", program.AllFormalReceipts);
            Append("模拟收据", program.AllDebugReceipts);
            sb.AppendLine();
            sb.AppendLine("── 事件受理/拒绝/去重（追踪链中最近 20 条 event-submit）──");
            List<FlightTraceEntry> submits = FlightTrace.Snapshot().Where(e => e != null && e.occurrence == "event-submit").ToList();
            if (submits.Count == 0) sb.AppendLine("（尚无；进行一次真实活动或模拟后可在此看到受理/拒绝/去重原因）");
            foreach (FlightTraceEntry e in submits.Skip(Math.Max(0, submits.Count - 20)))
                sb.AppendLine(FlightTraceFormat.FormatEntry(e));
            sb.AppendLine("说明：拒绝/去重原因来自 Submit 返回值（accepted/duplicate/rejectReason）；正式账只在权威来源（LaunchCoordinator/FlightObserver/FollowUpMissions/试车台）通过 Submit 写入；模拟账只由 Simulate/debug=true 写入。");
            Show("收据与受理/拒绝/去重报告", sb.ToString());
            Info("收据报告已生成。");
        });

        // ══════════════════════════ 90 追加 ══════════════════════════

        public static void ListUncleared() => Guard("90 列出未清项", () =>
        {
            Show("测试场未清项", TestScene.UnclearedText());
            Info("未清项已列出（只读）。");
        });

        public static void ExportTrace() => Guard("90 导出追踪链", () =>
        {
            string text = FlightTrace.RecentText(256);
            Log.Message("[NFexp·追踪链] " + text);
            DebugReportExporter.Export("NFexp_FlightTrace", text, out string fileName);
            Info("追踪链已导出：" + fileName + "（有界缓冲最近记录；不含用户路径/殖民者姓名；结算防重不在追踪链内，以账本收据为准）。");
            Show("FlightTrace 最近记录", text);
        });

        // ══════════════════════════ DEV 检查 追加 ══════════════════════════

        public static void InspectFacilityMenu() => Guard("DEV 检查：选择本图 NF 设施", () =>
        {
            if (!RequireMap(out Map map)) return;
            var things = new List<Thing>();
            var seen = new HashSet<int>();
            void AddThing(Thing? t)
            {
                if (t == null || t.Destroyed || !NFexpDiagnostics.IsNfInspectable(t)) return;
                if (seen.Add(t.thingIDNumber)) things.Add(t);
            }
            foreach (NFexpTestSceneRecord rec in NFexpDebugDirector.Require().sceneRecords.ToList()) AddThing(TestScene.ThingOf(map, rec));
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                if (b == null) continue;
                string d = b.def?.defName ?? "";
                if (d.StartsWith("DMSNF_", StringComparison.Ordinal) || d == FirstFlightPreset.FinishedRocketDef) AddThing(b);
            }
            foreach (Thing t in map.listerThings.ThingsOfDef(DefDatabase<ThingDef>.GetNamedSilentFail(FirstFlightPreset.FinishedRocketDef) ?? ThingDefOf.Steel)) AddThing(t);
            if (things.Count == 0) { Say("本图没有可检查的 NFexp 对象（先建场）。"); return; }
            var options = new List<FloatMenuOption>();
            foreach (Thing t in things.OrderBy(t => t.def.defName).ThenBy(t => t.thingIDNumber))
            {
                Thing captured = t;
                options.Add(new FloatMenuOption(NFexpDiagnostics.SafeLabel(t) + " @ " + t.Position, () =>
                {
                    Guard("DEV 检查设施", () => Window_NFexpDiagnostics.OpenFor(captured));
                }));
            }
            if (Find.WindowStack != null) Find.WindowStack.Add(new FloatMenu(options));
        });

        public static void OpenTraceWindow() => Guard("DEV 检查：追踪链窗口", () =>
        {
            Show("NFexp 追踪链（最近 256 条，有界缓冲）", FlightTrace.RecentText(256));
            Info("追踪链窗口已打开（run=" + FlightTrace.RunId + "）。");
        });

        public static void HarmonyStatus() => Guard("DEV 检查：Harmony 与补丁状态", () =>
        {
            var sb = new StringBuilder();
            sb.AppendLine("【NFexp 补丁/Harmony 状态】");
            sb.AppendLine(NFexpPatchInstaller.StatusReport());
            sb.AppendLine("R11 可选前置：ResolveReferences postfix 观察=" + (OptionalPrerequisites.ResolveReferencesPostfixObserved ? "已触发" : "未触发") + "；" + OptionalPrerequisites.OptionalDependencyReport());
            sb.AppendLine("DebugTabMenuDef：" + (DefDatabase<DebugTabMenuDef>.GetNamedSilentFail("NF_DebugTab") != null ? "NF_DebugTab 已加载" : "NF_DebugTab 缺失") + "；菜单类型=" + typeof(DebugTabMenu_NFexp).FullName + "；Gizmo 补丁=" + (NFexpPatchInstaller.Patched ? "已安装" : "未完全安装"));
            sb.AppendLine("调试隔离：DevMode=" + Prefs.DevMode + "；testMarker=" + (AerospaceProgram.Instance?.testMarker == true ? "true" : "false") + "；强制开关（服务）：forcedLaunchRejectReason='" + (AerospaceGroundService.Instance?.forcedLaunchRejectReason ?? "") + "' forcedFlightFailure=" + (AerospaceGroundService.Instance?.forcedFlightFailure ?? false) + "；挂起断点=" + (NFexpDebugDirector.Instance?.pendingKind.ToString() ?? "无"));
            Show("Harmony 与调试隔离状态", sb.ToString());
            Info("Harmony/补丁状态已生成。");
        });
    }
}
