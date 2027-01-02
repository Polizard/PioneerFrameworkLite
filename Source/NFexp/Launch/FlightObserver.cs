using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NFexp.Ground;
using NFexp.Payload;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Launch
{
    /// <summary>
    /// 飞行观察器（独立于窗口/动作列表）：持续跟踪本次发射的实体与真实状态，只有权威证据齐全才提交结算。
    /// · 入轨成功证据：PFL 分项 ActualOrbit=Succeeded + group.IsCircularOrbit + 目标天体/半径匹配 +
    ///   本次实体仍在编队且关键件完整 + 载荷舱件未毁 + 起飞时真实载荷清单含科学件；
    ///   「到达高度 / 开始圆化 / 动作列表跑完」都不算入轨，缺证据不发奖。
    /// · 失败/失联：只记录失败结果，不提交活动；实体消失/编队销毁时把载荷标为丢失。
    /// · 无受支持来源（探空 A2 / 再入 A5 / 业务 A8 / 穿梭 A9）保留明确诊断，不拿普通升空冒充。
    /// </summary>
    public static class FlightObserver
    {
        public static void Observe(AerospaceGroundService? service)
        {
            if (service == null || Current.Game == null) return;
            for (int i = 0; i < service.Launches.Count; i++)
            {
                LaunchRecord? rec = service.Launches[i];
                if (rec == null || rec.settled) continue;
                if (!string.Equals(rec.status, "in-flight", StringComparison.Ordinal)) continue;
                if (rec.IsOrbital) ObserveOrbital(service, rec);
                else if (string.Equals(rec.missionKind, StationPreset.MissionTransportCore, StringComparison.Ordinal)) ObserveTransport(service, rec);
                else if (string.Equals(rec.missionKind, FirstFlightPreset.MissionSounding, StringComparison.Ordinal)) continue; // 探空由 SoundingFlightService 单独观察/结算
                else if (string.Equals(rec.missionKind, FirstFlightPreset.MissionReentry, StringComparison.Ordinal)) continue; // R3 再入由 ReentryFlightService 观察/结算（A5）
                else if (string.Equals(rec.missionKind, FirstFlightPreset.MissionShuttle, StringComparison.Ordinal)) continue; // A9 穿梭由 ReentryFlightService 观察/结算
                else ObserveUnsupported(service, rec);
            }
        }

        // 只在 PFL 已经返回最终结果后计时。仍在爬升、暂停或等待点火的任务不限时。
        public static bool ObservationExpired(double firstFinalTick, double tick)
            => firstFinalTick >= 0 && tick - firstFinalTick >= 600d;

        public static bool TargetRadiusMatches(double actual, double target)
        {
            if (!double.IsFinite(actual) || !double.IsFinite(target) || actual <= 0.0 || target <= 0.0) return false;
            return Math.Abs(actual - target) <= Math.Max(100000.0, target * 0.05);
        }

        private static string GetEntityList(SpaceEntityGroup group, int entityId)
        {
            try
            {
                foreach (int id in group.GetEntityIds())
                    if (id == entityId) return "";
            }
            catch (Exception e) { return "读取编队实体列表异常：" + e.Message; }
            return "本次实体 #" + entityId + " 不在编队 G" + group.GroupId + " 中";
        }

        private static void ObserveOrbital(AerospaceGroundService service, LaunchRecord rec)
        {
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            LaunchMissionService? missions = LaunchMissionService.Instance;
            LaunchMission? mission = missions?.GetMission(rec.missionId);
            SpaceEntityGroup? group = sg?.GetGroupById(rec.groupId);
            SpaceEntity? entity = sg?.GetEntityById(rec.entityId);
            double tick = Find.TickManager?.TicksGame ?? 0.0;

            if (mission == null)
            {
                MarkFailed(service, rec, "找不到发射任务 M" + rec.missionId + "（任务记录缺失）。", tick);
                return;
            }

            // 调试/测试：一次性强制飞行失败（不改变 PFL 世界；只影响本次结算）。
            if (service.forcedFlightFailure)
            {
                string why = string.IsNullOrEmpty(service.forcedFlightFailureReason) ? "调试注入：飞行失败" : service.forcedFlightFailureReason;
                service.forcedFlightFailure = false;
                service.forcedFlightFailureReason = "";
                MarkFailed(service, rec, why, tick);
                return;
            }

            FlightOutcomeStatus orbitStatus = mission.Results?.StatusOf(FlightOutcomeKind.ActualOrbit) ?? FlightOutcomeStatus.Pending;
            bool orbitRecorded = orbitStatus == FlightOutcomeStatus.Succeeded;
            bool orbitFailedRecorded = orbitStatus == FlightOutcomeStatus.Failed;
            bool groupInOrbit = group != null && group.IsActive && group.IsCircularOrbit;
            bool finished = mission.status == LaunchMissionStatus.Completed;
            if (mission.status is LaunchMissionStatus.Failed or LaunchMissionStatus.Cancelled)
            {
                MarkFailed(service, rec, mission.statusMessage ?? "发射任务已终止", tick);
                return;
            }
            if ((finished || orbitRecorded) && rec.finalCheckStarted < 0) rec.finalCheckStarted = tick;
            bool expired = ObservationExpired(rec.finalCheckStarted, tick);

            if (orbitRecorded && groupInOrbit)
            {
                // 目标天体 / 半径 / 实体 / 载荷证据逐项核对；缺一项都不发奖。
                var missing = new List<string>();
                if (group!.circularCentralBodyId != rec.targetBodyId)
                    missing.Add($"目标天体不符（任务要求 #{rec.targetBodyId}，实际 #{group.circularCentralBodyId}）");
                if (!TargetRadiusMatches(group.circularRadius, rec.targetRadiusMeters))
                    missing.Add($"轨道半径不符（任务要求 {rec.targetRadiusMeters / 1000.0:0.#} km，实际 {group.circularRadius / 1000.0:0.#} km）");
                string entityIssue = GetEntityList(group, rec.entityId);
                if (entityIssue.Length > 0) missing.Add(entityIssue);
                if (missing.Count == 0 && entity != null) rec.orbitConfirmed = true;
                if (entity == null) missing.Add("本次实体不存在（E" + rec.entityId + "）");
                else
                {
                    bool bayIntact = false;
                    if (entity.Parts != null)
                    {
                        foreach (SpacePart part in entity.Parts)
                        {
                            if (part == null || part.isDestroyed) continue;
                            if (part.GetComponent<PayloadBayComponentData>() != null) { bayIntact = true; break; }
                        }
                    }
                    if (!bayIntact) missing.Add("载荷舱件已毁或不存在（不能证明载荷随箭在轨）");
                }
                bool sciencePayload = rec.payloadDefNames != null && rec.payloadDefNames.Contains(AerospaceConstants.SciencePayloadDefName);
                if (!rec.payloadTransferOk) missing.Add("起飞时载荷实物转移未成功（清单未随箭）");
                if (!sciencePayload) missing.Add("本次起飞载荷清单不含科学实验载荷 " + AerospaceConstants.SciencePayloadDefName);

                if (missing.Count == 0)
                {
                    rec.cargoConfirmed = true;
                    AerospaceProgram? program = AerospaceProgram.Instance;
                    if (program == null)
                    {
                        MarkFailed(service, rec, "缺少航天账本组件（AerospaceProgram），无法结算。", tick);
                        return;
                    }
                    var evt = new AerospaceEvent
                    {
                        sourceKind = "launch",
                        sourceInstanceId = "launch:" + rec.launchId,
                        occurrenceId = "orbit-insertion",
                        eventType = AerospaceConstants.EventOrbitInsertion,
                        missionKind = AerospaceConstants.MissionOrbital,
                        success = true,
                        payloadDefNames = new List<string>(rec.payloadDefNames ?? new()),
                        relatedId = "mission:" + rec.missionId + ";entity:" + rec.entityId + ";group:" + rec.groupId,
                        gameTick = tick,
                        note = "real circular orbit confirmed (ActualOrbit=Succeeded + IsCircularOrbit + target match + payload bay intact)"
                    };
                    ActivitySettlement s = program.Submit(evt);
                    rec.settled = true;
                    rec.endedTick = tick;
                    rec.dataGain = s.accepted ? s.TotalGain : 0d;
                    rec.orbitSuccess = s.accepted;
                    rec.status = s.accepted ? "succeeded" : "failed";
                    rec.settleSummary = s.summary;
                    rec.failureReason = s.accepted ? "" : "入轨结算被拒：" + s.rejectReason;
                    // 本次飞行已终结：把工位载荷清单归档复位为 Empty，允许同一工位下一枚箭重新装载
                    // （不销毁实物；载荷身份/结果由 LaunchRecord 保留）。
                    ResetManifestAfterFlight(service, rec, s.accepted ? "入轨成功" : "入轨结算被拒");
                    if (s.accepted)
                    {
                        UI.FlightDesk.NotifyResult(service, rec);
                        Log.Message($"[NFexp·观察] L{rec.launchId} 入轨成功：" + s.summary);
                    }
                    else
                    {
                        UI.FlightDesk.NotifyResult(service, rec);
                        Log.Warning($"[NFexp·观察] L{rec.launchId} 入轨成功但结算被拒：" + s.rejectReason);
                    }
                    return;
                }

                // PFL 认为已入轨但证据不齐：不发奖；若实体/编队已丢则判失败，否则保留等待（避免把“目标还没对上”的一帧误判）。
                if (expired || entity == null || group == null || !group.IsActive)
                {
                    MarkFailed(service, rec, "未能确认本次入轨和载荷：" + string.Join("；", missing), tick);
                    return;
                }
                if (!rec.sourceNote.Contains("证据暂缺", StringComparison.Ordinal))
                {
                    rec.sourceNote += " 证据暂缺：" + string.Join("；", missing);
                    Log.Warning($"[NFexp·观察] L{rec.launchId} 入轨证据暂缺：" + string.Join("；", missing));
                }
                return;
            }

            // 失败/失联检测
            bool groupGone = group == null || !group.IsActive;
            bool entityGone = entity == null;
            if (orbitFailedRecorded || groupGone || entityGone || expired)
            {
                string reason;
                if (orbitFailedRecorded) reason = "PFL 判定实际入轨失败（ActualOrbit=Failed）";
                else if (groupGone) reason = "编队 G" + rec.groupId + " 已丢失/销毁";
                else if (entityGone) reason = "本次实体 E" + rec.entityId + " 已不存在";
                else reason = "任务结束后未能同时确认目标轨道与飞行记录。";
                MarkFailed(service, rec, reason, tick);
            }
        }

        public static bool ShouldAutoSeparate(GroundOrderRecord? order, LaunchRecord rec, bool orbitVerifiedNow)
            => order is { intent: GroundOrderIntent.TransportCraft, autoDeploy: true }
                && order.orderId == rec.orderId && order.launchId == rec.launchId
                && rec.missionKind == StationPreset.MissionTransportCore && rec.orbitConfirmed && orbitVerifiedNow
                && !rec.settled && !rec.coreSeparated && !rec.autoSeparationAttempted;

        /// <summary>
        /// T2 运送任务独立观察：只认真实入轨证据 + 挂载关系 + 分离后的 C 新编队/实体；
        /// 不按点火发奖、不提交科学账本、不清空乘员/货物；入轨与分离分项记录。
        /// </summary>
        private static void ObserveTransport(AerospaceGroundService service, LaunchRecord rec)
        {
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            LaunchMissionService? missions = LaunchMissionService.Instance;
            LaunchMission? mission = missions?.GetMission(rec.missionId);
            SpaceEntityGroup? group = sg?.GetGroupById(rec.groupId);
            SpaceEntity? entity = sg?.GetEntityById(rec.entityId);
            double tick = Find.TickManager?.TicksGame ?? 0.0;
            if (mission == null) { MarkTransportFailed(service, rec, "找不到发射任务 M" + rec.missionId + "（任务记录缺失）。", tick); return; }
            if (service.forcedFlightFailure)
            {
                string why = string.IsNullOrEmpty(service.forcedFlightFailureReason) ? "调试注入：运送失败" : service.forcedFlightFailureReason;
                service.forcedFlightFailure = false;
                service.forcedFlightFailureReason = "";
                MarkTransportFailed(service, rec, why, tick);
                return;
            }
            if (mission.status is LaunchMissionStatus.Failed or LaunchMissionStatus.Cancelled)
            {
                MarkTransportFailed(service, rec, mission.statusMessage ?? "发射任务已终止", tick);
                return;
            }
            FlightOutcomeStatus orbitStatus = mission.Results?.StatusOf(FlightOutcomeKind.ActualOrbit) ?? FlightOutcomeStatus.Pending;
            bool orbitRecorded = orbitStatus == FlightOutcomeStatus.Succeeded;
            bool orbitFailed = orbitStatus == FlightOutcomeStatus.Failed;
            bool groupInOrbit = group != null && group.IsActive && group.IsCircularOrbit;
            bool orbitVerifiedNow = false;
            if (orbitRecorded && groupInOrbit)
            {
                var missing = new List<string>();
                if (group!.circularCentralBodyId != rec.targetBodyId)
                    missing.Add($"目标天体不符（任务要求 #{rec.targetBodyId}，实际 #{group.circularCentralBodyId}）");
                if (!TargetRadiusMatches(group.circularRadius, rec.targetRadiusMeters))
                    missing.Add($"轨道半径不符（任务要求 {rec.targetRadiusMeters / 1000.0:0.#} km，实际 {group.circularRadius / 1000.0:0.#} km）");
                string entityIssue = GetEntityList(group, rec.entityId);
                if (entityIssue.Length > 0) missing.Add(entityIssue);
                if (entity == null) missing.Add("本次组合体实体不存在（E" + rec.entityId + "）");
                if (missing.Count == 0) rec.orbitConfirmed = orbitVerifiedNow = true;
                else if (!rec.sourceNote.Contains("证据暂缺", StringComparison.Ordinal))
                    rec.sourceNote += " 证据暂缺：" + string.Join("；", missing);
            }

            CraftMountService? mounts = CraftMountService.Instance;
            CraftMountRecord? mount = rec.mountId >= 0 ? mounts?.Get(rec.mountId) : mounts?.FindByLaunchId(rec.launchId);
            if (mount == null)
            {
                MarkTransportFailed(service, rec, "找不到运送任务的挂载关系（mount 缺失）。", tick);
                return;
            }
            GroundOrderRecord? deployOrder = service.GetOrder(rec.orderId);
            if (mount.state == CraftMountState.InFlight && ShouldAutoSeparate(deployOrder, rec, orbitVerifiedNow))
            {
                // 先记录尝试，再调用与玩家相同的分离入口。失败不丢失已确认的轨道，保留手动重试。
                rec.autoSeparationAttempted = true;
                if (!LaunchCoordinator.TrySeparateTransportCore(rec.orderId, out string why))
                {
                    rec.deployStatus = "separation-failed";
                    rec.deployReason = UI.FlightDesk.F("AutoSeparateFailed", why);
                    deployOrder!.lastReason = rec.deployReason;
                    Log.Warning($"[NFexp·分离] L{rec.launchId} {rec.deployReason}");
                    Messages.Message(rec.deployReason, MessageTypeDefOf.RejectInput, false);
                    return;
                }
            }
            if (mount.state == CraftMountState.Separated)
            {
                if (!rec.orbitConfirmed)
                {
                    if (orbitFailed || group == null || !group.IsActive || entity == null)
                        MarkTransportFailed(service, rec, "核心舱已分离，但组合体入轨证据未确认。", tick);
                    return;
                }
                SpaceEntityGroup? childGroup = sg?.GetGroupById(mount.childGroupId);
                SpaceEntity? childEntity = sg?.GetEntityById(mount.childEntityId);
                CraftRecord? childCraft = CraftRegistry.Instance?.Get(mount.childCraftId);
                if (childGroup == null || !childGroup.IsActive || childEntity == null || childCraft == null
                    || childCraft.groupId != childGroup.GroupId || childCraft.entityId != childEntity.EntityId)
                {
                    MarkTransportFailed(service, rec, "分离后的核心舱编队/实体/船籍指向不一致，不能确认运送成功。", tick);
                    return;
                }
                rec.coreSeparated = true;
                rec.separatedGroupId = childGroup.GroupId;
                rec.separatedEntityId = childEntity.EntityId;
                if (deployOrder != null && deployOrder.autoDeploy && !rec.autoDeployAttempted)
                {
                    var deployment = StationDeploymentService.DeployForRecord(service, rec, deployOrder.deployMapWidth,
                        deployOrder.deployMapHeight, deployOrder.deployName, true);
                    if (!deployment.success) Messages.Message(rec.deployReason, MessageTypeDefOf.RejectInput, false);
                }
                rec.orbitSuccess = true;
                rec.cargoConfirmed = true;
                rec.settled = true;
                rec.endedTick = tick;
                rec.status = "succeeded";
                rec.dataGain = 0.0;
                rec.failureReason = "";
                rec.settleSummary = "运送成功：组合体已入轨，核心舱已按挂载关系分离；不计科学数据。";
                UI.FlightDesk.NotifyResult(service, rec);
                Log.Message($"[NFexp·观察] L{rec.launchId} 运送成功：C#{mount.childCraftId} → G{childGroup.GroupId}/E{childEntity.EntityId}（无科学数据）。");
                return;
            }
            if (orbitFailed || group == null || !group.IsActive || entity == null)
            {
                string reason = orbitFailed ? "PFL 判定实际入轨失败（ActualOrbit=Failed）"
                    : group == null || !group.IsActive ? "组合体编队 G" + rec.groupId + " 已丢失/销毁"
                    : "组合体实体 E" + rec.entityId + " 已不存在";
                MarkTransportFailed(service, rec, reason, tick);
                return;
            }
            if (rec.orbitConfirmed && !rec.sourceNote.Contains("组合体已入轨", StringComparison.Ordinal))
                rec.sourceNote += " 组合体已入轨，等待核心舱按挂载关系分离。";
        }

        private static void MarkTransportFailed(AerospaceGroundService service, LaunchRecord rec, string reason, double tick)
        {
            rec.settled = true;
            rec.endedTick = tick;
            rec.orbitSuccess = false;
            rec.status = "failed";
            rec.failureReason = reason;
            rec.settleSummary = "运送失败：" + reason;
            CraftMountRecord? mount = rec.mountId >= 0 ? CraftMountService.Instance?.Get(rec.mountId) : null;
            if (mount != null && mount.IsActive) mount.state = CraftMountState.Failed;
            if (mount != null)
            {
                CraftRecord? child = CraftRegistry.Instance?.Get(mount.childCraftId);
                if (child != null && child.state == CraftState.InTransit) child.state = CraftState.Destroyed;
            }
            UI.FlightDesk.NotifyResult(service, rec);
            Log.Warning($"[NFexp·观察] L{rec.launchId} 运送失败：{reason}");
        }

        private static void MarkFailed(AerospaceGroundService service, LaunchRecord rec, string reason, double tick)
        {
            rec.settled = true;
            rec.endedTick = tick;
            rec.orbitSuccess = false;
            rec.status = "failed";
            rec.failureReason = reason;
            rec.settleSummary = "未达成真实入轨/活动未结算：" + reason;
            // 实体或编队丢失时，把起飞载荷标为丢失（唯一归属；不复制、不结算）。
            if (Current.Game != null && service.GetOrder(rec.orderId) is { } order)
            {
                var manifest = service.PadOf(order)?.Manifest;
                var group = Current.Game.GetComponent<SpaceGameComp>()?.GetGroupById(rec.groupId);
                if ((group == null || !group.IsActive) && rec.MatchesManifest(manifest)) manifest!.TryMarkLost();
            }
            ResetManifestAfterFlight(service, rec, "入轨之前/途中失败");
            UI.FlightDesk.NotifyResult(service, rec);
            Log.Warning($"[NFexp·观察] L{rec.launchId} 失败：" + reason);
        }

        /// <summary>
        /// 飞行终结后复位工位载荷清单，使同一工位可进行下一次装载/发射：
        /// InFlight → ArchiveAfterFlightSettled；Recovered/Lost → TryResetForNextFlight；Loaded 不动（保护未飞行载荷）。
        /// </summary>
        private static void ResetManifestAfterFlight(AerospaceGroundService service, LaunchRecord rec, string why)
        {
            try
            {
                GroundOrderRecord? order = service.GetOrder(rec.orderId);
                CompLaunchPad? pad = order != null ? service.PadOf(order) : null;
                CompPayloadManifest? manifest = pad?.Manifest;
                if (manifest == null || !rec.OwnsManifest) return;
                if (manifest.Status == PayloadManifestStatus.InFlight && !rec.MatchesManifest(manifest)) return;
                string resetReason;
                switch (manifest.Status)
                {
                    case PayloadManifestStatus.InFlight:
                        if (manifest.ArchiveAfterFlightSettled(out resetReason))
                            Log.Message($"[NFexp·观察] L{rec.launchId} 载荷清单归档（{why}）：{resetReason}");
                        break;
                    case PayloadManifestStatus.Recovered:
                    case PayloadManifestStatus.Lost:
                    case PayloadManifestStatus.Empty:
                        if (manifest.Status != PayloadManifestStatus.Empty && manifest.TryResetForNextFlight(out resetReason))
                            Log.Message($"[NFexp·观察] L{rec.launchId} 载荷清单复位（{why}）：{resetReason}");
                        break;
                }
            }
            catch (Exception e)
            {
                Log.Warning($"[NFexp·观察] L{rec.launchId} 飞行终结复位载荷清单异常：" + e.Message);
            }
        }

        private static void ObserveUnsupported(AerospaceGroundService service, LaunchRecord rec)
        {
            rec.settled = true;
            rec.endedTick = Find.TickManager?.TicksGame ?? 0.0;
            rec.orbitSuccess = false;
            rec.status = "blocked-no-source";
            string kind = rec.missionKind;
            string why;
            if (kind == FirstFlightPreset.MissionSounding)
                why = "缺少事件来源：PFL 没有无图弹道发射/出大气层/返回回收结果接口；A2 探空不能由普通入轨点火代替。";
            else if (kind == AerospaceConstants.MissionReentry)
                why = "缺少事件来源：PFL 没有无图再入穿过大气并成功回收的结果接口；A5 不能由 A2/入轨推断。";
            else
                why = "缺少事件来源：当前没有可用的 " + kind + " 真实任务来源；不拿普通升空冒充。";
            rec.failureReason = why;
            rec.settleSummary = why;
            Log.Warning($"[NFexp·观察] L{rec.launchId} 未结算：" + why);
        }

        /// <summary>调试/报告用：一行描述本次发射的观察状态。</summary>
        public static string Describe(LaunchRecord? rec)
        {
            if (rec == null) return "无发射记录";
            var sb = new StringBuilder();
            sb.Append($"L{rec.launchId} 订单#{rec.orderId} 任务M{rec.missionId} 编队G{rec.groupId} 实体E{rec.entityId} ");
            sb.Append($"任务={rec.missionKind} 状态={rec.status} 已结算={rec.settled} 入轨={rec.orbitSuccess}");
            sb.Append($" 起飞燃料={rec.fuelKgAtLiftoff:0.#}kg 载荷={string.Join(",", rec.payloadDefNames ?? new List<string>())}");
            if (rec.failureReason.Length > 0) sb.Append(" 失败原因=").Append(rec.failureReason);
            if (rec.settleSummary.Length > 0) sb.Append(" 结算=").Append(rec.settleSummary);
            return sb.ToString();
        }
    }
}
