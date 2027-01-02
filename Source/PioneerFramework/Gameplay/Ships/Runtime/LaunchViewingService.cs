using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 观看相机/PFView 适配点（阶段二 §3「观看与时间」）：把纯状态机 LaunchViewingSessionCore 的阶段变化
    /// 接到真实相机/PFView；测试可替换为假适配器，不启动新的 3D 场景、不另开时钟。
    /// </summary>
    public interface ILaunchViewingCameraAdapter
    {
        bool BeginGroundFollow(int missionId, int groundMapId, int cellX, int cellZ, out string note);
        bool OpenPfViewAndFollow(int missionId, int groupId, bool openTab, out string note);
        bool FollowGroup(int missionId, int groupId, out string note);
        bool ExitViewing(int missionId, bool restorePreviousTab, out string note);
        string DescribeCapabilities();
    }

    /// <summary>
    /// 默认相机适配器（真实接入现有入口）：
    /// · 地表段：CameraJumper.TryJump 到发射点（Skyfaller/升空逐帧跟随未实现 → UNCHECKED）；
    /// · 过渡/跟随：打开既有 PF_View 页签（MainTabWindow_PFView）并调用其内部 FocusGroup（其自带 BeginTransition 片段内过渡）；
    /// · 退出：仅恢复观看前页签（若本次观看自动打开了 PFView），不改任务/飞行控制权；
    /// · 地图→PFView 的跨场景淡入/混合未实现（不新增 3D 场景），标记 UNCHECKED。
    /// </summary>
    public sealed class PfViewLaunchViewingCameraAdapter : ILaunchViewingCameraAdapter
    {
        private const string PfViewTabDefName = "PF_View";
        private readonly Dictionary<int, MainButtonDef?> previousTabs = new();
        private readonly HashSet<int> openedByViewing = new();

        public bool BeginGroundFollow(int missionId, int groundMapId, int cellX, int cellZ, out string note)
        {
            note = "";
            Map? map = groundMapId >= 0 ? CraftRegistry.FindMap(groundMapId) : null;
            if (map == null)
            {
                note = $"地表地图 #{groundMapId} 不存在：跳过地表镜头跟随（不报错）。";
                return false;
            }
            try
            {
                CameraJumper.TryJump(new IntVec3(cellX, 0, cellZ), map);
                note = "已用 CameraJumper.TryJump 把地图镜头移到发射点；升空段逐帧跟随/尾焰镜头未接管（UNCHECKED）。";
                return true;
            }
            catch (Exception e)
            {
                note = "地表镜头跳转异常：" + e.Message;
                return false;
            }
        }

        public bool OpenPfViewAndFollow(int missionId, int groupId, bool openTab, out string note)
        {
            note = "";
            MainButtonDef? def = DefDatabase<MainButtonDef>.GetNamedSilentFail(PfViewTabDefName);
            if (def == null)
            {
                note = "缺少 PF_View 页签定义（MainButtonDef），无法打开 PFView。";
                return false;
            }
            try
            {
                if (openTab || Find.WindowStack?.WindowOfType<MainTabWindow_PFView>() == null)
                {
                    if (!openedByViewing.Contains(missionId) && Find.MainTabsRoot != null)
                    {
                        previousTabs[missionId] = Find.MainTabsRoot.OpenTab;
                        if (Find.MainTabsRoot.OpenTab != def)
                        {
                            Find.MainTabsRoot.SetCurrentTab(def);
                            openedByViewing.Add(missionId);
                        }
                    }
                }
                if (def.TabWindow is not MainTabWindow_PFView view)
                {
                    note = "PF_View 页签窗口不是 MainTabWindow_PFView，无法调用其跟随入口。";
                    return false;
                }
                if (groupId < 0)
                {
                    note = "尚未得到任务主体编队：已打开 PFView，等待编队可聚焦。";
                    return true;
                }
                bool exists = PhysicsApi.TryGetSpacecraft(groupId, out _);
                view.FocusGroup(groupId);
                note = exists
                    ? $"已打开 PFView 并调用 FocusGroup(G{groupId})（PFView 内部 BeginTransition 做片段内平滑过渡；地图→PFView 跨场景淡入未实现，UNCHECKED）。"
                    : $"已打开 PFView，但编队 G{groupId} 当前不可聚焦（FocusGroup 会给出提示）。";
                return exists;
            }
            catch (Exception e)
            {
                note = "PFView 打开/聚焦异常：" + e.Message;
                return false;
            }
        }

        public bool FollowGroup(int missionId, int groupId, out string note)
        {
            note = "";
            if (groupId < 0) { note = "没有可跟随的主体编队。"; return false; }
            if (Find.WindowStack?.WindowOfType<MainTabWindow_PFView>() == null)
                return OpenPfViewAndFollow(missionId, groupId, openTab: true, out note);
            MainButtonDef? def = DefDatabase<MainButtonDef>.GetNamedSilentFail(PfViewTabDefName);
            if (def?.TabWindow is not MainTabWindow_PFView view)
            {
                note = "PF_View 页签窗口不是 MainTabWindow_PFView，无法跟随。";
                return false;
            }
            try
            {
                bool exists = PhysicsApi.TryGetSpacecraft(groupId, out _);
                if (exists) view.FocusGroup(groupId);
                note = exists ? $"PFView 继续跟随 G{groupId}（FocusGroup 内部过渡）。" : $"编队 G{groupId} 当前不可聚焦。";
                return exists;
            }
            catch (Exception e)
            {
                note = "PFView 跟随异常：" + e.Message;
                return false;
            }
        }

        public bool ExitViewing(int missionId, bool restorePreviousTab, out string note)
        {
            note = "已退出观看（未改页签；任务与飞行控制权未改动）。";
            try
            {
                if (restorePreviousTab && openedByViewing.Contains(missionId))
                {
                    MainButtonDef? def = DefDatabase<MainButtonDef>.GetNamedSilentFail(PfViewTabDefName);
                    if (Find.MainTabsRoot != null && def != null && Find.MainTabsRoot.OpenTab == def)
                    {
                        previousTabs.TryGetValue(missionId, out MainButtonDef? previous);
                        Find.MainTabsRoot.SetCurrentTab(previous);
                        note = previous != null
                            ? $"已恢复观看前页签「{previous.label}」；任务与飞行控制权未改动。"
                            : "已关闭 PFView 页签并回到默认页签；任务与飞行控制权未改动。";
                    }
                }
            }
            catch (Exception e)
            {
                note = "退出观看恢复页签异常（已忽略）：" + e.Message;
            }
            openedByViewing.Remove(missionId);
            previousTabs.Remove(missionId);
            return true;
        }

        public string DescribeCapabilities()
        {
            return "已接：CameraJumper 地表镜头跳转、PF_View 页签打开、MainTabWindow_PFView.FocusGroup 跟随（含其内部 BeginTransition）、退出恢复页签；"
                + "UNCHECKED：升空 Skyfaller 逐帧跟随、地表镜头→PFView 跨场景平滑淡入/混合、相机实时视觉过渡。";
        }
    }

    /// <summary>
    /// 观看运行时服务（阶段二 §3 / S05）：管理可选观看会话与 PFView/相机适配。
    /// · 不启动新 3D 场景；不另开模拟时钟：只用任务物理时间（runner.missionTimeSeconds）与任务最近状态；
    /// · 退出观看只改观看会话与（可选）恢复页签，绝不中止任务、绝不切换任务/飞行控制权；
    /// · 任务结束时由 LaunchMissionService 物理步推进同步观看状态；也保留 GameComponentTick 兜底。
    /// </summary>
    public sealed class LaunchViewingService : GameComponent
    {
        private readonly List<LaunchViewingSessionCore> sessions = new();

        /// <summary>相机适配器（默认真实接入 PFView；测试可替换为 fake）。</summary>
        public ILaunchViewingCameraAdapter CameraAdapter { get; set; } = new PfViewLaunchViewingCameraAdapter();

        /// <summary>观看阶段/跟随变化事件（UI/调试/子模组可订阅）。</summary>
        public event Action<int, LaunchViewingChange>? StageChanged;

        public LaunchViewingService(Game game) { }

        public static LaunchViewingService? Instance => Current.Game?.GetComponent<LaunchViewingService>();

        public static LaunchViewingService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("LaunchViewingService requires Current.Game.");
            LaunchViewingService? service = game.GetComponent<LaunchViewingService>();
            if (service == null)
            {
                service = new LaunchViewingService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<LaunchViewingSessionCore> Sessions => sessions;

        public LaunchViewingSessionCore? GetSession(int missionId)
        {
            for (int i = 0; i < sessions.Count; i++)
                if (sessions[i] != null && sessions[i].missionId == missionId) return sessions[i];
            return null;
        }

        public bool IsViewing(int missionId)
        {
            LaunchViewingSessionCore? session = GetSession(missionId);
            return session != null && session.IsViewing;
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            UpdateAll(LaunchMissionService.CurrentPhysicsTick());
        }

        /// <summary>开始观看（可选；只读任务状态，不改变任务/控制权）。</summary>
        public bool StartViewing(int missionId, LaunchViewingSettings? settings, out string reason)
        {
            reason = "";
            LaunchMissionService? missionService = LaunchMissionService.Instance;
            LaunchMission? mission = missionService?.GetMission(missionId);
            if (mission == null) { reason = $"任务 M{missionId} 不存在，无法观看。"; return false; }
            if (mission.status == LaunchMissionStatus.Planned) { reason = "任务尚未启动，无法观看（请先启动发射任务）。"; return false; }
            if (mission.status == LaunchMissionStatus.Completed || mission.status == LaunchMissionStatus.Failed || mission.status == LaunchMissionStatus.Cancelled)
            {
                reason = $"任务 M{missionId} 已结束（{mission.status}），无需观看。";
                return false;
            }
            LaunchViewingSessionCore? existing = GetSession(missionId);
            if (existing != null && existing.IsViewing) { reason = $"任务 M{missionId} 已在观看中。"; return true; }
            LaunchViewingSettings effective = settings?.Clone() ?? new LaunchViewingSettings();
            if (mission.runner != null && mission.runner.results.StatusOf(FlightOutcomeKind.ActualOrbit) == FlightOutcomeStatus.Succeeded)
            {
                reason = $"任务 M{missionId} 已实际入轨，没有可观看的发射过程。";
                return false;
            }
            bool hasGroundSite = mission.groundMapId >= 0 && effective.groundFollow;
            var session = new LaunchViewingSessionCore();
            List<LaunchViewingChange> changes = session.Start(missionId, hasGroundSite, mission.mainGroupId, effective);
            sessions.RemoveAll(s => s != null && s.missionId == missionId);
            sessions.Add(session);
            for (int i = 0; i < changes.Count; i++) ApplyChange(session, changes[i]);
            reason = session.Describe();
            Log.Message($"[PFL·观看] 任务 M{missionId} 开始观看：{session.Describe()}");
            return true;
        }

        /// <summary>退出观看（任意时刻）：不中止任务、不切换飞行控制权；可选恢复观看前页签。</summary>
        public bool ExitViewing(int missionId, string? reason = null)
        {
            LaunchViewingSessionCore? session = GetSession(missionId);
            if (session == null) return false;
            LaunchViewingChange? change = session.Exit(LaunchViewingExitReason.PlayerExited);
            if (change == null) return false;
            ApplyChange(session, change);
            Log.Message($"[PFL·观看] 任务 M{missionId} 退出观看：{change.message}" + (string.IsNullOrEmpty(reason) ? "" : $"（{reason}）"));
            return true;
        }

        /// <summary>推进全部观看会话（由任务物理步或 GameComponentTick 调用；只用任务物理时间）。</summary>
        public void UpdateAll(double physicsTick)
        {
            if (sessions.Count == 0) return;
            LaunchMissionService? missionService = LaunchMissionService.Instance;
            for (int i = 0; i < sessions.Count; i++)
            {
                LaunchViewingSessionCore? session = sessions[i];
                if (session == null || session.IsFinished) continue;
                LaunchMission? mission = missionService?.GetMission(session.missionId);
                if (mission == null)
                {
                    LaunchViewingChange? gone = session.Exit(LaunchViewingExitReason.MissionEnded);
                    if (gone != null) ApplyChange(session, gone);
                    continue;
                }
                LaunchViewingInput input = BuildInput(mission, session, physicsTick);
                List<LaunchViewingChange> changes = session.Advance(input);
                for (int c = 0; c < changes.Count; c++) ApplyChange(session, changes[c]);
            }
        }

        private static LaunchViewingInput BuildInput(LaunchMission mission, LaunchViewingSessionCore session, double physicsTick)
        {
            FlightProgramRunner? runner = mission.runner;
            var input = new LaunchViewingInput
            {
                missionActive = true,
                groundStarted = mission.startedPhysicsTick >= 0,
                missionTimeSeconds = runner?.missionTimeSeconds ?? 0.0,
                hasOrbit = false,
                missionEnded = false,
                missionSucceeded = false,
                mainBodyAlive = true,
                mainGroupId = mission.mainGroupId,
                stagingOccurred = runner != null && runner.stageSeparationCount > 0
            };
            FlightProgramContext? main = mission.lastMainContext;
            if (main != null)
            {
                input.hasOrbit = main.hasOrbit;
                input.altitudeMeters = main.altitudeMeters;
                input.mainBodyAlive = main.groupExists && main.groupActive;
            }
            if (runner != null)
            {
                bool orbitSucceeded = runner.results.StatusOf(FlightOutcomeKind.ActualOrbit) == FlightOutcomeStatus.Succeeded;
                input.hasOrbit = input.hasOrbit || orbitSucceeded;
                if (mission.status == LaunchMissionStatus.Completed)
                {
                    // 入轨完成：让状态机给出 OrbitReached；非入轨目标的任务完成则按任务结束处理。
                    if (orbitSucceeded) { input.missionActive = true; input.hasOrbit = true; }
                    else { input.missionActive = false; input.missionEnded = true; input.missionSucceeded = true; }
                }
                else if (mission.status == LaunchMissionStatus.Failed || mission.status == LaunchMissionStatus.Cancelled)
                {
                    input.missionActive = false;
                    input.missionEnded = true;
                    input.mainBodyAlive = false;
                }
            }
            return input;
        }

        private void ApplyChange(LaunchViewingSessionCore session, LaunchViewingChange change)
        {
            if (change == null) return;
            string note = "";
            bool ok = true;
            try
            {
                if (change.beginGroundFollow)
                {
                    LaunchMission? mission = LaunchMissionService.Instance?.GetMission(session.missionId);
                    ok = CameraAdapter != null && CameraAdapter.BeginGroundFollow(session.missionId,
                        mission?.groundMapId ?? -1, mission?.launchCellX ?? 0, mission?.launchCellZ ?? 0, out note);
                }
                else if (change.shouldOpenPfView)
                {
                    session.pfViewOpenedByViewing = session.settings.autoOpenPfView;
                    ok = CameraAdapter != null && CameraAdapter.OpenPfViewAndFollow(session.missionId, change.followedGroupId,
                        session.settings.autoOpenPfView, out note);
                }
                else if (change.shouldFocusGroup)
                {
                    ok = CameraAdapter != null && CameraAdapter.FollowGroup(session.missionId, change.followedGroupId, out note);
                }
                else if (change.newStage == LaunchViewingStage.Exited)
                {
                    ok = CameraAdapter == null || CameraAdapter.ExitViewing(session.missionId, change.restorePreviousTab, out note);
                }
            }
            catch (Exception e)
            {
                ok = false;
                note = "相机适配器异常：" + e.Message;
            }
            if (!string.IsNullOrEmpty(note))
                session.statusMessage = (session.statusMessage ?? "") + " " + note;
            if (!ok && !string.IsNullOrEmpty(note)) Log.Warning($"[PFL·观看] M{session.missionId} 相机适配：{note}");
            StageChanged?.Invoke(session.missionId, change);
        }

        public string Describe()
        {
            if (sessions.Count == 0) return "无观看会话。";
            return string.Join("；", sessions.Select(s => s?.Describe() ?? ""));
        }
    }
}

