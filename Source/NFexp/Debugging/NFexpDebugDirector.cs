using System;
using System.Collections.Generic;
using NFexp.Ground;
using RimWorld;
using Verse;

namespace NFexp.Debugging
{
    /// <summary>待办调试断点/自动推进（见 NFexpDebugDirector.TickPending）。</summary>
    public enum NFexpPendingKind
    {
        None = 0,
        BeforeCountdown = 1,
        BeforeCircularization = 2,
        LaunchFinish = 3,
        ForcedRejectHandoff = 4,
        FlightBreakpointAltitude = 5,
        FlightBreakpointTerminal = 6
    }

    /// <summary>测试场创建物清单的一条（持久化；只含本场创建的对象，清理只处理清单内对象）。</summary>
    public sealed class NFexpTestSceneRecord : IExposable
    {
        public string kind = "";
        public string defName = "";
        public int thingId = -1;
        public int mapId = -1;
        public int x;
        public int z;
        public string note = "";

        public void ExposeData()
        {
            Scribe_Values.Look(ref kind, "nfKind", "");
            Scribe_Values.Look(ref defName, "nfDefName", "");
            Scribe_Values.Look(ref thingId, "nfThingId", -1);
            Scribe_Values.Look(ref mapId, "nfMapId", -1);
            Scribe_Values.Look(ref x, "nfX", 0);
            Scribe_Values.Look(ref z, "nfZ", 0);
            Scribe_Values.Look(ref note, "nfNote", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                kind ??= "";
                defName ??= "";
                note ??= "";
            }
        }
    }

    public sealed class NFexpSavedWorkPriority : IExposable
    {
        public int pawnId = -1;
        public int priority;

        public void ExposeData()
        {
            Scribe_Values.Look(ref pawnId, "nfPawnId", -1);
            Scribe_Values.Look(ref priority, "nfPriority", 0);
        }
    }

    /// <summary>
    /// NFexp 调试导演（GameComponent，随存档持久化）：
    /// · 保存测试场创建物清单、锚点、障碍物与暂存的工作优先级（供 90 清理/恢复；不存权威结算）；
    /// · 每 tick 处理一次性调试断点（倒计时前/圆化前/交接/飞行断点）与事故登记对照；
    /// · 关闭 DevMode 时停止注入并清除挂起断点；读档清除未使用的挂起断点（强制开关清理由各服务/台体自己负责）。
    /// </summary>
    public sealed partial class NFexpDebugDirector : GameComponent
    {
        public List<NFexpTestSceneRecord> sceneRecords = new();
        public int sceneBuildCount;
        public int sceneAnchorX = -1;
        public int sceneAnchorZ = -1;
        public int sceneRunId;

        public NFexpPendingKind pendingKind = NFexpPendingKind.None;
        public int pendingOrderId = -1;
        public int pendingLaunchId = -1;
        public int pendingSinceTick = -1;
        public int pendingAttempts;

        public List<int> obstacleThingIds = new();
        public List<NFexpSavedWorkPriority> savedWorkPriorities = new();
        public bool workPrioritiesSaved;
        public bool generatorFlickedOff;

        public bool accidentWatchActive;
        public int accidentWatchStandId = -1;
        public int accidentWatchSeenWorkTick = -1;
        public int accidentWatchSeenOutcome;
        public string accidentWatchActivity = "";
        public double accidentBaseSuccess;
        public double accidentBaseData;
        public int accidentBaseRecords;
        public int accidentBaseReceipts;
        public double accidentBaseDebugSuccess;
        public double accidentBaseDebugData;
        public string accidentCheckResult = "";
        public string lastStopReport = "";
        private bool lastDevMode = true;
        private int lastPollTick = -1;
        private readonly Dictionary<int, string> orderSignatures = new();
        private readonly Dictionary<int, string> launchSignatures = new();
        private readonly Dictionary<int, string> standSignatures = new();

        public NFexpDebugDirector(Game game) { }

        public static NFexpDebugDirector? Instance => Current.Game?.GetComponent<NFexpDebugDirector>();

        public static NFexpDebugDirector Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("NFexpDebugDirector requires Current.Game.");
            NFexpDebugDirector? d = game.GetComponent<NFexpDebugDirector>();
            if (d == null) throw new InvalidOperationException("NFexpDebugDirector is not registered on Current.Game (Game.FillComponents should instantiate it).");
            return d;
        }

        /// <summary>清除挂起断点（不触碰测试场清单/障碍物）。</summary>
        public void ClearPending(string why = "")
        {
            if (pendingKind != NFexpPendingKind.None && !string.IsNullOrEmpty(why))
                lastStopReport = "断点已取消：" + why;
            pendingKind = NFexpPendingKind.None;
            pendingOrderId = -1;
            pendingLaunchId = -1;
            pendingSinceTick = -1;
            pendingAttempts = 0;
        }

        public void ClearSceneRecords()
        {
            sceneRecords.Clear();
            obstacleThingIds.Clear();
            sceneAnchorX = -1;
            sceneAnchorZ = -1;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref sceneRecords, "nfDebugSceneRecords", LookMode.Deep);
            Scribe_Values.Look(ref sceneBuildCount, "nfDebugSceneBuildCount", 0);
            Scribe_Values.Look(ref sceneAnchorX, "nfDebugSceneAnchorX", -1);
            Scribe_Values.Look(ref sceneAnchorZ, "nfDebugSceneAnchorZ", -1);
            Scribe_Values.Look(ref sceneRunId, "nfDebugSceneRunId", 0);
            Scribe_Collections.Look(ref obstacleThingIds, "nfDebugObstacleIds", LookMode.Value);
            Scribe_Collections.Look(ref savedWorkPriorities, "nfDebugSavedWorkPriorities", LookMode.Deep);
            Scribe_Values.Look(ref workPrioritiesSaved, "nfDebugWorkPrioritiesSaved", false);
            Scribe_Values.Look(ref generatorFlickedOff, "nfDebugGeneratorFlickedOff", false);
            Scribe_Values.Look(ref accidentWatchActive, "nfDebugAccidentWatchActive", false);
            Scribe_Values.Look(ref accidentWatchStandId, "nfDebugAccidentStandId", -1);
            Scribe_Values.Look(ref accidentWatchSeenWorkTick, "nfDebugAccidentSeenWorkTick", -1);
            Scribe_Values.Look(ref accidentWatchSeenOutcome, "nfDebugAccidentSeenOutcome", 0);
            Scribe_Values.Look(ref accidentWatchActivity, "nfDebugAccidentActivity", "");
            Scribe_Values.Look(ref accidentBaseSuccess, "nfDebugAccidentBaseSuccess", 0.0);
            Scribe_Values.Look(ref accidentBaseData, "nfDebugAccidentBaseData", 0.0);
            Scribe_Values.Look(ref accidentBaseRecords, "nfDebugAccidentBaseRecords", 0);
            Scribe_Values.Look(ref accidentBaseReceipts, "nfDebugAccidentBaseReceipts", 0);
            Scribe_Values.Look(ref accidentBaseDebugSuccess, "nfDebugAccidentBaseDebugSuccess", 0.0);
            Scribe_Values.Look(ref accidentBaseDebugData, "nfDebugAccidentBaseDebugData", 0.0);
            Scribe_Values.Look(ref accidentCheckResult, "nfDebugAccidentCheckResult", "");
            Scribe_Values.Look(ref lastStopReport, "nfDebugLastStopReport", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                sceneRecords ??= new List<NFexpTestSceneRecord>();
                sceneRecords.RemoveAll(r => r == null);
                obstacleThingIds ??= new List<int>();
                savedWorkPriorities ??= new List<NFexpSavedWorkPriority>();
                savedWorkPriorities.RemoveAll(r => r == null);
                accidentWatchActivity ??= "";
                accidentCheckResult ??= "";
                lastStopReport ??= "";
                // 读档清除未使用的一次性挂起断点（强制结果开关由各服务/台体自清）。
                pendingKind = NFexpPendingKind.None;
                pendingOrderId = -1;
                pendingLaunchId = -1;
                pendingSinceTick = -1;
                pendingAttempts = 0;
                orderSignatures.Clear();
                launchSignatures.Clear();
                standSignatures.Clear();
                lastPollTick = -1;
            }
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            sceneRecords = new List<NFexpTestSceneRecord>();
            obstacleThingIds = new List<int>();
            savedWorkPriorities = new List<NFexpSavedWorkPriority>();
            workPrioritiesSaved = false;
            generatorFlickedOff = false;
            accidentWatchActive = false;
            accidentCheckResult = "";
            lastStopReport = "";
            sceneBuildCount = 0;
            sceneAnchorX = -1;
            sceneAnchorZ = -1;
            sceneRunId = 0;
            pendingKind = NFexpPendingKind.None;
            pendingOrderId = -1;
            pendingLaunchId = -1;
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (Current.Game == null) return;
            try
            {
                TickDevMode();
                if (!Prefs.DevMode) return;
                int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                TickPending(tick);
                TickAccidentWatch(tick);
                TickTracePoll(tick);
            }
            catch (Exception e)
            {
                Log.Warning("[NFexp·调试导演] tick 异常（已忽略）：" + e.Message);
            }
        }
    }
}
