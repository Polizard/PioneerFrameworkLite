using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Content;
using RimWorld;
using Verse;

namespace NFexp.Research
{
    /// <summary>收据的存档序列化（与纯核 ActivityLedgerCore 分离；收据结构本身无 Verse 依赖）。</summary>
    public sealed partial class ActivityReceipt : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref key, "key", "");
            Scribe_Values.Look(ref activityDefName, "activityDefName", "");
            Scribe_Values.Look(ref eventType, "eventType", "");
            Scribe_Values.Look(ref missionKind, "missionKind", "");
            Scribe_Values.Look(ref sourceKind, "sourceKind", "");
            Scribe_Values.Look(ref sourceInstanceId, "sourceInstanceId", "");
            Scribe_Values.Look(ref occurrenceId, "occurrenceId", "");
            Scribe_Values.Look(ref relatedId, "relatedId", "");
            Scribe_Values.Look(ref multiplier, "multiplier", 1.0);
            Scribe_Values.Look(ref decayFactor, "decayFactor", 1.0);
            Scribe_Values.Look(ref priorCount, "priorCount", 0);
            Scribe_Values.Look(ref dataGain, "dataGain", 0.0);
            Scribe_Values.Look(ref dataTotalAfter, "dataTotalAfter", 0.0);
            Scribe_Values.Look(ref recordCreated, "recordCreated", false);
            Scribe_Values.Look(ref debug, "debug", false);
            Scribe_Values.Look(ref gameTick, "gameTick", 0.0);
            Scribe_Values.Look(ref note, "note", "");
        }
    }

    /// <summary>
    /// 航天计划账本（唯一权威，随存档持久化）：
    /// · 研究数据累计值（不扣除）、每项活动成功次数与收益、专项记录、已消费重放键、收据历史；
    /// · 收据列表是唯一持久来源（同一 GameComponent 的同一 ExposeData 写入），读档后 Rebuild 重建索引；
    /// · 调试模拟账独立（debugReceipts），永不触发正式奖励；调试对正式账的显式调整（置数据/加删记录）单独记录，
    ///   不伪造收据、不改变活动次数与衰减；
    /// · 通知/UI/飞行监听都只调这里，不各自发奖。
    /// </summary>
    public sealed class AerospaceProgram : GameComponent
    {
        public const int MaxRecentDisplay = 128;

        private List<ActivityReceipt> receipts = new();
        private List<ActivityReceipt> debugReceipts = new();
        private LedgerState state = new();
        private LedgerState debugState = new();

        // 调试对正式账的显式调整（菜单 10：置 59/60 数据、单独移除/补记录）。不改收据与次数。
        private double debugDataAdjustment;
        private List<string> debugRecordAdditions = new();
        private List<string> debugRecordRemovals = new();

        // 稳定序号（持久化；用作调试模拟、批次等编号，不随时间轮换）。
        private int nextDebugSimSerial = 1;
        private int nextBatchSerial = 1;
        private int nextLaunchSerial = 1;

        // 测试场标记：首次调试写入时持久化，切出开发模式/重载后保留。
        public bool testMarker;

        // 最近一次调试模拟事件（菜单 80 “重放同一事件”用；持久化）。
        public string lastSimSourceInstanceId = "";
        public string lastSimOccurrenceId = "";
        public string lastSimEventType = "";
        public string lastSimMissionKind = "";
        public string lastSimTestKind = "";
        public List<string> lastSimPayloads = new();
        public double lastSimMultiplier = 1.0;
        public bool lastSimSuccess = true;
        private int lastSimSerial = -1;

        public AerospaceProgram(Game game) { }

        public static AerospaceProgram? Instance => Current.Game?.GetComponent<AerospaceProgram>();

        /// <summary>
        /// 取当前存档的账本。RimWorld 的 Game.FillComponents 会自动实例化所有 GameComponent 子类，
        /// 所以运行时它必然存在；缺失说明游戏/测试环境未把该组件加入 game.components——直接失败，不静默补建。
        /// </summary>
        public static AerospaceProgram Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("AerospaceProgram requires Current.Game.");
            AerospaceProgram? program = game.GetComponent<AerospaceProgram>();
            if (program == null)
                throw new InvalidOperationException("AerospaceProgram is not registered on Current.Game (Game.FillComponents should instantiate it).");
            return program;
        }

        /// <summary>正式账数据（收据和 + 调试显式调整）。</summary>
        public double Data => state.data + debugDataAdjustment;
        public double FormalDataFromReceipts => state.data;
        public double DebugDataAdjustment => debugDataAdjustment;
        public int ReceiptCount => state.receipts.Count;
        public int DebugReceiptCount => debugState.receipts.Count;

        /// <summary>专项记录（正式收据 + 调试显式增补 − 调试显式移除）。</summary>
        public bool HasRecord(string activityDefName)
        {
            if (string.IsNullOrEmpty(activityDefName)) return false;
            if (debugRecordAdditions.Contains(activityDefName)) return true;
            if (debugRecordRemovals.Contains(activityDefName)) return false;
            return state.records.Contains(activityDefName);
        }

        /// <summary>实际记录数（只统计 grantsRecord 的活动）。</summary>
        public int RecordCount
        {
            get
            {
                IReadOnlyList<ActivityRule> rules = LoadRules();
                int n = 0;
                for (int i = 0; i < rules.Count; i++)
                    if (rules[i].grantsRecord && HasRecord(rules[i].defName)) n++;
                return n;
            }
        }

        public int SuccessCount(string activityDefName) => state.SuccessCount(activityDefName);

        public double ActivityData(string activityDefName) => state.ActivityData(activityDefName);

        public double DebugSuccessCount(string activityDefName) => debugState.SuccessCount(activityDefName);

        public double DebugData => debugState.data;

        /// <summary>当前已加载的规范化活动规则（按 order 排序）。</summary>
        public static IReadOnlyList<ActivityRule> LoadRules()
        {
            var list = new List<ActivityRule>();
            try
            {
                foreach (AerospaceActivityDef def in DefDatabase<AerospaceActivityDef>.AllDefsListForReading)
                {
                    if (def == null) continue;
                    list.Add(new ActivityRule
                    {
                        defName = def.defName,
                        eventId = def.eventId ?? "",
                        missionKind = def.missionKind ?? "",
                        testKind = def.testKind ?? "",
                        requiresSciencePayload = def.requiresSciencePayload,
                        baseData = def.baseData,
                        grantsRecord = def.grantsRecord,
                        opensResearch = def.opensResearch ?? "",
                        order = def.order
                    });
                }
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] 读取 AerospaceActivityDef 失败：" + e.Message, 0x4E464531);
            }
            list.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : string.CompareOrdinal(a.defName, b.defName));
            return list;
        }

        public static ActivityRule? RuleFor(string activityDefName)
        {
            foreach (ActivityRule rule in LoadRules())
                if (string.Equals(rule.defName, activityDefName, StringComparison.Ordinal)) return rule;
            return null;
        }

        /// <summary>测试/调试注入：null = 用真实研究状态（Find.ResearchManager）。</summary>
        public Func<string, bool>? researchOpenOverride;

        /// <summary>研究是否完成（活动开放判据；空研究 = 开放）。</summary>
        public bool IsResearchOpen(string researchDefName)
        {
            if (string.IsNullOrEmpty(researchDefName)) return true;
            if (researchOpenOverride != null) return researchOpenOverride(researchDefName);
            if (Find.ResearchManager == null) return false;
            ResearchProjectDef? def = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(researchDefName);
            if (def == null) return false;
            return def.IsFinished;
        }

        /// <summary>活动是否已开放（其 open 研究已完成）。</summary>
        public bool IsActivityOpen(string activityDefName)
        {
            ActivityRule? rule = RuleFor(activityDefName);
            if (rule == null) return false;
            return IsResearchOpen(rule.opensResearch);
        }

        /// <summary>某类事件/任务在开始时所需的活动是否全部开放；返回未开放活动列表。</summary>
        public List<ActivityRule> GetLockedActivities(string eventType, string missionKind, string testKind = "")
        {
            var locked = new List<ActivityRule>();
            foreach (ActivityRule rule in LoadRules())
            {
                if (!string.Equals(rule.eventId, eventType, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(rule.missionKind) && !string.Equals(rule.missionKind, missionKind, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(rule.testKind) && !string.Equals(rule.testKind, testKind, StringComparison.Ordinal)) continue;
                if (!IsResearchOpen(rule.opensResearch)) locked.Add(rule);
            }
            return locked;
        }

        /// <summary>纯预览（不写账）。</summary>
        public ActivitySettlement Preview(AerospaceEvent evt)
        {
            if (evt == null) return ActivityLedgerCore.Evaluate(state, LoadRules(), IsResearchOpen, evt);
            EnsureStates();
            LedgerState target = evt.debug ? debugState : state;
            return ActivityLedgerCore.Evaluate(target, LoadRules(), IsResearchOpen, evt);
        }

        /// <summary>
        /// 唯一结算入口：成功事件 → 匹配活动 → 去重/衰减/记录 → 写账。
        /// evt.debug=true ⇒ 只进隔离模拟账；正式奖励永不来自调试事件。
        /// </summary>
        public ActivitySettlement Submit(AerospaceEvent evt)
        {
            EnsureStates();
            if (evt == null) return ActivityLedgerCore.Evaluate(state, LoadRules(), IsResearchOpen, null);
            if (evt.debug)
            {
                if (IsFormalReceiptsBoundTo(debugState)) throw new InvalidOperationException("debug ledger cannot share formal receipts");
                ActivitySettlement ds = ActivityLedgerCore.Settle(debugState, LoadRules(), IsResearchOpen, evt);
                debugReceipts = debugState.receipts;
                return ds;
            }
            ActivitySettlement fs = ActivityLedgerCore.Settle(state, LoadRules(), IsResearchOpen, evt);
            receipts = state.receipts;
            return fs;
        }

        private bool IsFormalReceiptsBoundTo(LedgerState s) => ReferenceEquals(s.receipts, receipts);

        private void EnsureStates()
        {
            if (state == null) state = new LedgerState();
            if (debugState == null) debugState = new LedgerState();
            if (!ReferenceEquals(state.receipts, receipts)) { state.receipts = receipts; ActivityLedgerCore.Rebuild(state); }
            if (!ReferenceEquals(debugState.receipts, debugReceipts)) { debugState.receipts = debugReceipts; ActivityLedgerCore.Rebuild(debugState); }
        }

        // ── 稳定编号（持久化递增）──

        public int AllocateEngineTestBatchSerial()
        {
            int id = nextBatchSerial++;
            return id;
        }

        public int AllocateLaunchSerial()
        {
            int id = nextLaunchSerial++;
            return id;
        }

        // ── 调试模拟账（隔离；永不触发正式奖励）──

        /// <summary>模拟一次或多次事件（写入隔离模拟账；可复现衰减与去重）。</summary>
        public List<ActivitySettlement> Simulate(string eventType, string missionKind, string testKind = "",
            IReadOnlyList<string>? payloadDefNames = null, double multiplier = 1.0, int times = 1, bool success = true)
        {
            EnsureStates();
            var results = new List<ActivitySettlement>();
            if (times < 0) times = 0;
            for (int i = 0; i < times; i++)
            {
                int serial = nextDebugSimSerial++;
                var evt = new AerospaceEvent
                {
                    sourceKind = "debug-sim",
                    sourceInstanceId = "debug-sim:" + eventType + ":" + missionKind + ":" + testKind + ":" + serial,
                    occurrenceId = "sim-occurrence",
                    eventType = eventType,
                    missionKind = missionKind,
                    testKind = testKind,
                    success = success,
                    payloadDefNames = payloadDefNames != null ? new List<string>(payloadDefNames) : new List<string>(),
                    multiplier = multiplier,
                    debug = true,
                    note = "debug simulation (isolated ledger)"
                };
                ActivitySettlement s = ActivityLedgerCore.Settle(debugState, LoadRules(), IsResearchOpen, evt);
                debugReceipts = debugState.receipts;
                results.Add(s);
                if (i == 0 || results.Count == 1)
                {
                    lastSimSourceInstanceId = evt.sourceInstanceId;
                    lastSimOccurrenceId = evt.occurrenceId;
                    lastSimEventType = evt.eventType;
                    lastSimMissionKind = evt.missionKind;
                    lastSimTestKind = evt.testKind;
                    lastSimPayloads = new List<string>(evt.payloadDefNames);
                    lastSimMultiplier = evt.multiplier;
                    lastSimSuccess = evt.success;
                    lastSimSerial = serial;
                }
            }
            return results;
        }

        /// <summary>重放最近一次模拟事件（同一稳定来源与发生项 ⇒ 应全部去重，不变更模拟账）。</summary>
        public ActivitySettlement ReplayLastSimulation()
        {
            EnsureStates();
            if (string.IsNullOrEmpty(lastSimSourceInstanceId))
                return new ActivitySettlement { rejectReason = "尚无最近模拟事件可重放。", summary = "尚无最近模拟事件可重放。" };
            var evt = new AerospaceEvent
            {
                sourceKind = "debug-sim-replay",
                sourceInstanceId = lastSimSourceInstanceId,
                occurrenceId = lastSimOccurrenceId,
                eventType = lastSimEventType,
                missionKind = lastSimMissionKind,
                testKind = lastSimTestKind,
                success = lastSimSuccess,
                payloadDefNames = new List<string>(lastSimPayloads ?? new List<string>()),
                multiplier = lastSimMultiplier,
                debug = true,
                note = "debug replay of last simulation"
            };
            ActivitySettlement s = ActivityLedgerCore.Settle(debugState, LoadRules(), IsResearchOpen, evt);
            debugReceipts = debugState.receipts;
            return s;
        }

        public void DebugClearSimulation()
        {
            EnsureStates();
            debugState.receipts.Clear();
            debugState.Clear();
            debugReceipts = debugState.receipts;
            lastSimSourceInstanceId = "";
            lastSimOccurrenceId = "";
            lastSimEventType = "";
            lastSimMissionKind = "";
            lastSimTestKind = "";
            lastSimPayloads = new List<string>();
            lastSimMultiplier = 1.0;
            lastSimSuccess = true;
        }

        // ── 调试对正式账的显式调整（仅菜单 10；持久化；不改收据/次数）──

        public void DebugSetData(double target)
        {
            if (double.IsNaN(target) || double.IsInfinity(target) || target < 0.0)
                throw new ArgumentOutOfRangeException(nameof(target), "调试数据目标必须为有限非负数。");
            debugDataAdjustment = target - state.data;
        }

        public void DebugAddRecord(string activityDefName)
        {
            if (string.IsNullOrEmpty(activityDefName)) return;
            debugRecordRemovals.Remove(activityDefName);
            if (!debugRecordAdditions.Contains(activityDefName)) debugRecordAdditions.Add(activityDefName);
        }

        public void DebugRemoveRecord(string activityDefName)
        {
            if (string.IsNullOrEmpty(activityDefName)) return;
            debugRecordAdditions.Remove(activityDefName);
            if (!debugRecordRemovals.Contains(activityDefName)) debugRecordRemovals.Add(activityDefName);
        }

        public void DebugResetAdjustments()
        {
            debugDataAdjustment = 0.0;
            debugRecordAdditions.Clear();
            debugRecordRemovals.Clear();
        }

        public IReadOnlyList<ActivityReceipt> RecentFormalReceipts(int max = MaxRecentDisplay)
        {
            if (max <= 0) return Array.Empty<ActivityReceipt>();
            int start = Math.Max(0, receipts.Count - max);
            return receipts.GetRange(start, receipts.Count - start);
        }

        public IReadOnlyList<ActivityReceipt> RecentDebugReceipts(int max = MaxRecentDisplay)
        {
            if (max <= 0) return Array.Empty<ActivityReceipt>();
            int start = Math.Max(0, debugReceipts.Count - max);
            return debugReceipts.GetRange(start, debugReceipts.Count - start);
        }

        public IReadOnlyList<ActivityReceipt> AllFormalReceipts => receipts;
        public IReadOnlyList<ActivityReceipt> AllDebugReceipts => debugReceipts;

        // ── 存档 ──

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref receipts, "nfActivityReceipts", LookMode.Deep);
            Scribe_Collections.Look(ref debugReceipts, "nfDebugSimReceipts", LookMode.Deep);
            Scribe_Values.Look(ref debugDataAdjustment, "nfDebugDataAdjustment", 0.0);
            Scribe_Collections.Look(ref debugRecordAdditions, "nfDebugRecordAdditions", LookMode.Value);
            Scribe_Collections.Look(ref debugRecordRemovals, "nfDebugRecordRemovals", LookMode.Value);
            Scribe_Values.Look(ref nextDebugSimSerial, "nfNextDebugSimSerial", 1);
            Scribe_Values.Look(ref nextBatchSerial, "nfNextBatchSerial", 1);
            Scribe_Values.Look(ref nextLaunchSerial, "nfNextLaunchSerial", 1);
            Scribe_Values.Look(ref testMarker, "nfTestMarker", false);
            Scribe_Values.Look(ref lastSimSourceInstanceId, "nfLastSimSource", "");
            Scribe_Values.Look(ref lastSimOccurrenceId, "nfLastSimOccurrence", "");
            Scribe_Values.Look(ref lastSimEventType, "nfLastSimEventType", "");
            Scribe_Values.Look(ref lastSimMissionKind, "nfLastSimMissionKind", "");
            Scribe_Values.Look(ref lastSimTestKind, "nfLastSimTestKind", "");
            Scribe_Collections.Look(ref lastSimPayloads, "nfLastSimPayloads", LookMode.Value);
            Scribe_Values.Look(ref lastSimMultiplier, "nfLastSimMultiplier", 1.0);
            Scribe_Values.Look(ref lastSimSuccess, "nfLastSimSuccess", true);
            Scribe_Values.Look(ref lastSimSerial, "nfLastSimSerial", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                receipts ??= new List<ActivityReceipt>();
                debugReceipts ??= new List<ActivityReceipt>();
                receipts.RemoveAll(r => r == null);
                debugReceipts.RemoveAll(r => r == null);
                debugRecordAdditions ??= new List<string>();
                debugRecordRemovals ??= new List<string>();
                lastSimPayloads ??= new List<string>();
                state = new LedgerState { receipts = receipts };
                debugState = new LedgerState { receipts = debugReceipts };
                ActivityLedgerCore.Rebuild(state);
                ActivityLedgerCore.Rebuild(debugState);
            }
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            receipts = new List<ActivityReceipt>();
            debugReceipts = new List<ActivityReceipt>();
            state = new LedgerState { receipts = receipts };
            debugState = new LedgerState { receipts = debugReceipts };
            debugDataAdjustment = 0.0;
            debugRecordAdditions = new List<string>();
            debugRecordRemovals = new List<string>();
            nextDebugSimSerial = 1;
            nextBatchSerial = 1;
            nextLaunchSerial = 1;
            testMarker = false;
            lastSimSourceInstanceId = "";
            lastSimOccurrenceId = "";
            lastSimEventType = "";
            lastSimMissionKind = "";
            lastSimTestKind = "";
            lastSimPayloads = new List<string>();
            lastSimMultiplier = 1.0;
            lastSimSuccess = true;
            lastSimSerial = -1;
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            EnsureStates();
        }

        /// <summary>调试/报告用的一行摘要（正式账；模拟账另列）。</summary>
        public string Describe()
        {
            EnsureStates();
            var next = new List<string>();
            foreach (ActivityRule rule in LoadRules())
            {
                if (!rule.grantsRecord && rule.baseData <= 0) continue;
                int count = state.SuccessCount(rule.defName);
                double nextGain = rule.baseData * ActivityLedgerCore.DecayFor(count);
                next.Add($"{rule.defName}=次数{count}/记录{(HasRecord(rule.defName) ? "有" : "无")}/下次{nextGain:0.###}");
            }
            return $"数据 {Data:0.###}（收据 {state.data:0.###} + 调整 {debugDataAdjustment:0.###}）· 记录 {RecordCount} 条 · 重放键 {state.consumedKeys.Count} 个 · 模拟收据 {debugState.receipts.Count} 条"
                + (next.Count > 0 ? " ｜ " + string.Join("；", next) : "");
        }
    }
}