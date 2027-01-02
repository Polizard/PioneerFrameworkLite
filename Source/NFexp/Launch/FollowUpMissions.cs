using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Ground;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Launch
{
    /// <summary>
    /// 后续真实活动（A2 探空 / A5 再入 / A6 对接 / A8 业务 / A9 穿梭）的观察与来源诊断。
    /// · A2：SoundingFlightService 真实探空（PFL 物理出大气层→弹道返回→单件安全落地 + 载荷回收）后提交 LaunchSuccess/Sounding；
    /// · A5/A8/A9：PFL 当前没有无图再入返回回收 / 补给交付业务 / 地表-轨道穿梭任务来源 → 保留“缺少事件来源”诊断，不冒充。
    /// · A6：扫描 PFL CraftDockingLedger 的真实对接关系；两艘不同船籍都在轨 + 对接关系存在 +
    ///   交会相对距离在阈值内（PhysicsQueries.TryGetRendezvousProbe）→ 提交 RendezvousDockingComplete；
    ///   角色颠倒/重复关系只算一次（来源键按排序后的 craftId 对）。
    /// </summary>
    public static class FollowUpMissions
    {
        /// <summary>交会接近阈值（km）：对接关系成立时要求相对距离不超过该值（调试/平衡可调）。</summary>
        public const double DockingMaxRendezvousKm = 10.0;
        private const string DockingDefaultOperationPrefix = "dock-mech:";
        private static readonly HashSet<string> reportedDockingDiagnostics = new(StringComparer.Ordinal);

        public static string NormalizeDockOccurrence(string? operationId)
        {
            if (string.IsNullOrEmpty(operationId)) return "docking";
            if (operationId.StartsWith(DockingDefaultOperationPrefix, StringComparison.Ordinal)) return "dock-mech";
            return operationId;
        }

        /// <summary>每慢 tick 调用：观察真实对接关系并提交 A6（幂等；重复关系/角色颠倒只结算一次）。</summary>
        public static void ObserveDocking()
        {
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            AerospaceProgram? program = AerospaceProgram.Instance;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (ledger == null || registry == null || program == null || sg == null) return;
            int tick = Find.TickManager?.TicksGame ?? 0;
            foreach (CraftDockRelation rel in ledger.Relations)
            {
                if (rel == null) continue;
                int host = rel.hostCraftId;
                int visitor = rel.visitorCraftId;
                if (host < 0 || visitor < 0 || host == visitor) continue;
                CraftRecord? h = registry.Get(host);
                CraftRecord? v = registry.Get(visitor);
                if (h == null || v == null) continue;
                if (h.state == CraftState.Destroyed || v.state == CraftState.Destroyed || h.state == CraftState.Merged || v.state == CraftState.Merged) continue;
                SpaceEntityGroup? hg = h.groupId >= 0 ? sg.GetGroupById(h.groupId) : null;
                SpaceEntityGroup? vg = v.groupId >= 0 ? sg.GetGroupById(v.groupId) : null;
                if (h.groupId == v.groupId || hg == null || vg == null || !hg.IsActive || !vg.IsActive || !hg.IsCircularOrbit || !vg.IsCircularOrbit) continue;

                int lo = Math.Min(host, visitor);
                int hi = Math.Max(host, visitor);
                string sourceId = "dockpair:" + lo + ":" + hi;
                string occurrence = NormalizeDockOccurrence(rel.operationId);
                string diagKey = sourceId + "|" + occurrence;
                // 先做只读预览，判断是否已结算/被拒，避免反复刷日志。
                var evt = new AerospaceEvent
                {
                    sourceKind = "docking",
                    sourceInstanceId = sourceId,
                    occurrenceId = occurrence,
                    eventType = AerospaceConstants.EventRendezvousDockingComplete,
                    missionKind = AerospaceConstants.MissionDocking,
                    success = true,
                    relatedId = "craft:" + lo + "+" + hi + ";group:" + h.groupId + "+" + v.groupId,
                    gameTick = tick,
                    note = "real docking relation in CraftDockingLedger; both crafts in orbit"
                };
                ActivitySettlement preview = program.Preview(evt);
                if (!preview.accepted) continue;   // 已结算/研究未开放/去重
                // 交会接近确认（读取真实相对状态；取不到就暂不结算并给诊断）
                bool probeOk = PhysicsQueries.TryGetRendezvousProbe(h.groupId, v.groupId, out double distanceKm, out double relVelMps, out _);
                if (!probeOk)
                {
                    ReportOnce(diagKey + "|probe", "[NFexp·后续] 对接关系 " + sourceId + " 已存在，但无法读取交会相对状态（TryGetRendezvousProbe 失败）；A6 暂不结算。");
                    continue;
                }
                if (!double.IsFinite(distanceKm) || distanceKm < 0 || distanceKm > DockingMaxRendezvousKm)
                {
                    ReportOnce(diagKey + "|dist", $"[NFexp·后续] 对接关系 {sourceId} 已存在，但两船相距 {distanceKm:0.0} km > {DockingMaxRendezvousKm:0} km；未确认交会/保持，A6 暂不结算。");
                    continue;
                }
                ActivitySettlement s = program.Submit(evt);
                if (s.accepted)
                {
                    reportedDockingDiagnostics.Remove(diagKey + "|probe");
                    reportedDockingDiagnostics.Remove(diagKey + "|dist");
                    Messages.Message(UI.FlightDesk.T("Docked")+" · "+UI.FlightDesk.T("Data")+$" +{s.TotalGain:0.##}",
                        MessageTypeDefOf.TaskCompletion,false);
                    Log.Message($"[NFexp·后续] A6 对接结算：{s.summary}；craft #{lo} + #{hi}，dist={distanceKm:0.00} km");
                }
            }
        }

        private static void ReportOnce(string key, string message)
        {
            if (reportedDockingDiagnostics.Add(key)) Log.Warning(message);
        }

        /// <summary>
        /// 各活动“真实来源”可用性诊断（调试菜单 00/70 与交付报告用；不伪造结算）。
        /// 返回 9 项活动逐条：开放研究 / 真实来源状态 / 缺少什么。
        /// </summary>
        public static List<string> SourceDiagnostics()
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            var list = new List<string>();
            foreach (ActivityRule rule in AerospaceProgram.LoadRules())
            {
                bool open = program != null && program.IsResearchOpen(rule.opensResearch);
                string source;
                switch (rule.eventId)
                {
                    case AerospaceConstants.EventEngineTestComplete:
                        source = "试车台真实批次（EngineStand → AerospaceProgram.Submit）";
                        break;
                    case AerospaceConstants.EventOrbitInsertion:
                        source = "真实入轨由 FlightObserver 核实 ActualOrbit+IsCircularOrbit+目标+实装科学载荷后提交（LaunchCoordinator 首飞）";
                        break;
                    case AerospaceConstants.EventLaunchSuccess:
                        source = "SoundingFlightService 真实探空：NFexp 单件探空试验段由 PFL 物理积分出大气层→弹道返回→PFL LandGroup(landed=true) 安全落地 + 载荷实物回收地图后提交（LaunchSuccess/Sounding；无图多 part 不可用）";
                        break;
                    case AerospaceConstants.EventReentrySuccess:
                        source = "ReentryFlightService：R3 单件再入载具经 PFL 入轨→离轨→再入→PFL 安全接地（GroupSafelyLanded/LandGroup）+ 科学件回收后提交 ReentrySuccess/Reentry（A5；不从 A2 推断）";
                        break;
                    case AerospaceConstants.EventRendezvousDockingComplete:
                        source = "PFL CraftDockingLedger 真实对接关系 + 双方在轨 + 交会距离 ≤ " + DockingMaxRendezvousKm.ToString("0") + " km（FollowUpMissions.ObserveDocking）";
                        break;
                    case AerospaceConstants.EventRoutineSpaceOperation:
                        source = "DockingSupplyService：已通过 PFL CraftDockingService.DockMechanical 对接的 NF 试验箭之间真实转移 5 t 推进剂（CraftDockingLedger 关系 + 逐罐质量守恒 + InvalidateStats），提交 RoutineSpaceOperation/Routine";
                        break;
                    case AerospaceConstants.EventShuttleFlight:
                        source = "ReentryFlightService（missionKind=Shuttle）：单件 DMSNF_ShuttleVehicle 真实入轨→离轨→再入→PFL 安全接地/回收后提交 ShuttleFlight/Shuttle";
                        break;
                    case AerospaceConstants.EventOrbitalExperiment:
                        source = "T9 轨道科研 A：已部署站体上通电的 DMSNF_OrbitalExperiment 完成一次普通工作，OrbitalScienceCore 以稳定工作实例 ID 提交 OrbitalExperiment/OrbitalExperiment（断电/地面/不在轨不结算）";
                        break;
                    default:
                        source = "未知事件来源";
                        break;
                }
                list.Add($"{rule.defName}：开放研究={rule.opensResearch}（{(open ? "已完成" : "未完成")}）；来源：{source}");
            }
            return list;
        }
    }
}
