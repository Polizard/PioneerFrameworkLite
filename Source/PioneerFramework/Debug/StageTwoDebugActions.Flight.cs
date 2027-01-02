using System;
using System.Linq;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 阶段二 S05 调试夹具：默认程序发射（可选观看）、手动接管/交还、退出观看、分项结果查看。
    /// 仅由开发者调试菜单显式调用（菜单注册由 lead 接入 DebugTabMenu_PFL.cs；本文件不改共享菜单文件）。
    /// 默认程序、发射与观看都走公开服务（LaunchMissionService / LaunchViewingService / FlightProgramService）；
    /// 这里的“演示运载器”船籍仅为调试夹具（真实流程应由船坞/总装产出成品航天器）。
    /// </summary>
    public static class StageTwoDebugActionsFlight
    {
        private static int demoCraftId = -1;
        private static int lastMissionId = -1;

        private static CraftRecord? EnsureDemoCraft()
        {
            CraftRegistry registry = CraftRegistry.Require();
            CraftRecord? existing = demoCraftId >= 0 ? registry.Get(demoCraftId) : null;
            if (existing != null && existing.state != CraftState.Destroyed && existing.state != CraftState.Merged) return existing;
            CraftRecord? any = registry.Crafts.FirstOrDefault(c => c != null && (c.state == CraftState.Ready || c.state == CraftState.Landed || c.state == CraftState.Docked)
                && (c.capabilities & CraftCapabilities.Launch) != 0);
            if (any != null) { demoCraftId = any.craftId; return any; }
            // 调试夹具：真实生产应由船坞/总装产出成品；此处仅造一个“已完工”的演示运载器船籍用于走通任务绑定。
            CraftRecord created = registry.CreateCraft(null, CraftKind.LaunchVehicle, "S05 演示运载器", Faction.OfPlayer?.loadID ?? -1);
            created.state = CraftState.Ready;
            created.capabilities = CraftCapabilities.Launch | CraftCapabilities.Autonomous | CraftCapabilities.RemoteControl | CraftCapabilities.Communication;
            demoCraftId = created.craftId;
            return created;
        }

        private static LaunchMission? LatestMission(LaunchMissionService service, bool runningOnly)
        {
            if (service.Missions.Count == 0) return null;
            if (lastMissionId >= 0)
            {
                LaunchMission? m = service.GetMission(lastMissionId);
                if (m != null && (!runningOnly || m.status == LaunchMissionStatus.Running)) return m;
            }
            for (int i = service.Missions.Count - 1; i >= 0; i--)
            {
                LaunchMission m = service.Missions[i];
                if (m == null) continue;
                if (runningOnly && m.status != LaunchMissionStatus.Running) continue;
                return m;
            }
            return null;
        }

        /// <summary>用默认程序发起一次发射任务并启动（可选观看），演示“普通玩家使用默认程序发射”。</summary>
        public static void LaunchDefaultProgram(bool withViewing = true)
        {
            if (Current.Game == null) return;
            Map? map = Find.AnyPlayerHomeMap ?? Find.CurrentMap;
            if (map == null) { Messages.Message("当前没有可用的地面地图；先进入殖民地地图。", MessageTypeDefOf.RejectInput, false); return; }
            LaunchMissionService missions = LaunchMissionService.Require();
            LaunchViewingService viewing = LaunchViewingService.Require();
            CraftRecord? craft = EnsureDemoCraft();
            if (craft == null) { Messages.Message("未能准备演示运载器船籍。", MessageTypeDefOf.RejectInput, false); return; }
            RocketDesignSpec rocket = LaunchService.CreateDebugDesign(recoverable: true);
            var spec = new LaunchMissionSpec
            {
                missionName = "S05 默认程序发射演示",
                target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Orbit, bodyId = 1, altitudeMeters = 200000.0 },
                craftId = craft.craftId,
                payloads = new System.Collections.Generic.List<FlightPayloadSpec>
                {
                    new FlightPayloadSpec { payloadId = "PF_Payload_Debug", description = "调试载荷（演示）" }
                }
                // program 留空 → 创建时由默认编排器生成（点火 + 分级油尽分离 + 入轨后载荷部署）
            };
            FlightProgramFeasibility feasibility = missions.PlanMission(spec, rocket);
            Log.Message("[PFL·S05] 可行性：" + feasibility.summary);
            LaunchMissionCreateResult created = missions.CreateMission(spec);
            if (!created.success)
            {
                Messages.Message("创建任务失败：" + created.reason, MessageTypeDefOf.RejectInput, false);
                return;
            }
            lastMissionId = created.mission.missionId;
            var request = new LaunchMissionStartRequest
            {
                groundMap = map,
                launchCell = map.Center,
                rocketSpec = rocket,
                debug = true,
                viewing = withViewing ? new LaunchViewingSettings() : null
            };
            bool started = missions.StartMission(lastMissionId, request, out string reason);
            Messages.Message(started
                ? $"任务 M{lastMissionId} 已按默认程序发射" + (withViewing ? "，观看已开启。" : "。")
                : $"任务 M{lastMissionId} 启动失败：{reason}", started ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            Log.Message("[PFL·S05] " + LaunchMissionService.Describe(missions.GetMission(lastMissionId)));
        }

        /// <summary>手动接管最新运行中任务（可在任意时刻；分离体子程序仍独立运行）。</summary>
        public static void TakeOverCurrentMission()
        {
            LaunchMissionService? service = LaunchMissionService.Instance;
            LaunchMission? mission = service == null ? null : LatestMission(service, runningOnly: true);
            if (service == null || mission == null) { Messages.Message("当前没有运行中的发射任务。", MessageTypeDefOf.RejectInput, false); return; }
            bool ok = service.TakeOver(mission.missionId, out string reason);
            Messages.Message((ok ? "已接管：" : "接管失败：") + reason, ok ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            Log.Message("[PFL·S05] " + LaunchMissionService.Describe(mission));
        }

        /// <summary>交还控制权：按真实当前状态继续自动推进（不重置进度）。</summary>
        public static void ReturnControlCurrentMission()
        {
            LaunchMissionService? service = LaunchMissionService.Instance;
            LaunchMission? mission = service == null ? null : LatestMission(service, runningOnly: true);
            if (service == null || mission == null) { Messages.Message("当前没有运行中的发射任务。", MessageTypeDefOf.RejectInput, false); return; }
            bool ok = service.ReturnControl(mission.missionId, out string reason);
            Messages.Message((ok ? "已交还：" : "交还失败：") + reason, ok ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            Log.Message("[PFL·S05] " + LaunchMissionService.Describe(mission));
        }

        /// <summary>退出观看：不中止任务、不切换飞行控制权。</summary>
        public static void ExitViewingCurrentMission()
        {
            LaunchViewingService? viewing = LaunchViewingService.Instance;
            LaunchViewingSessionCore? session = viewing?.Sessions.LastOrDefault(s => s != null && s.IsViewing);
            if (viewing == null || session == null) { Messages.Message("当前没有正在进行的观看。", MessageTypeDefOf.RejectInput, false); return; }
            bool ok = viewing.ExitViewing(session.missionId, "调试按钮");
            Messages.Message(ok ? $"已退出任务 M{session.missionId} 的观看（任务与控制权未改变）。" : "退出观看失败。", ok ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>为最新运行中任务重新打开观看（演示可由玩家随时选择观看）。</summary>
        public static void StartViewingCurrentMission()
        {
            LaunchMissionService? service = LaunchMissionService.Instance;
            LaunchMission? mission = service == null ? null : LatestMission(service, runningOnly: true);
            if (service == null || mission == null) { Messages.Message("当前没有运行中的发射任务。", MessageTypeDefOf.RejectInput, false); return; }
            LaunchViewingService viewing = LaunchViewingService.Require();
            bool ok = viewing.StartViewing(mission.missionId, new LaunchViewingSettings(), out string reason);
            Messages.Message((ok ? "开始观看：" : "无法观看：") + reason, ok ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>查看任务/分项结果/分离体子程序/观看状态（调试读数）。</summary>
        public static void InspectMissions()
        {
            LaunchMissionService? service = LaunchMissionService.Instance;
            if (service == null) { Messages.Message("尚无发射任务服务（先启动一次演示发射）。", MessageTypeDefOf.RejectInput, false); return; }
            Log.Message("[PFL·S05] 任务数=" + service.Missions.Count);
            foreach (LaunchMission m in service.Missions)
            {
                Log.Message("[PFL·S05] " + LaunchMissionService.Describe(m));
                Log.Message("[PFL·S05]   状态：" + m.statusMessage);
                if (m.runner.eventLog.Count > 0)
                    Log.Message("[PFL·S05]   最近事件：" + m.runner.eventLog[m.runner.eventLog.Count - 1]);
            }
            LaunchViewingService? viewing = LaunchViewingService.Instance;
            Log.Message("[PFL·S05] 观看：" + (viewing?.Describe() ?? "无观看服务") + "；适配器=" + (viewing?.CameraAdapter?.DescribeCapabilities() ?? "-"));
            Messages.Message("任务状态已写入日志（开发日志可见）。", MessageTypeDefOf.TaskCompletion, false);
        }

        /// <summary>演示“分项独立记录”：只写 Recovery 一项，不覆盖入轨/载荷结果（真实回收应由子模组上报）。</summary>
        public static void ReportDemoRecoveryOutcome(bool success)
        {
            LaunchMissionService? service = LaunchMissionService.Instance;
            LaunchMission? mission = service == null ? null : LatestMission(service, runningOnly: false);
            if (service == null || mission == null) { Messages.Message("当前没有发射任务。", MessageTypeDefOf.RejectInput, false); return; }
            bool ok = service.RecordOutcome(mission.missionId, FlightOutcomeKind.Recovery, success ? FlightOutcomeStatus.Succeeded : FlightOutcomeStatus.Failed,
                success ? "调试用例：演示回收成功（仅写 Recovery 分项）。" : "调试用例：演示一级回收失败（不应抹去入轨/载荷成功）。",
                "debug", "debug.recovery");
            Messages.Message(ok ? "已记录回收分项（其余分项保持不变）。" : "记录失败：任务不存在。", ok ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            Log.Message("[PFL·S05] " + LaunchMissionService.Describe(mission));
        }
    }
}

