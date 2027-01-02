using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NFexp.Research
{
    /// <summary>活动的可结算规则（由 AerospaceActivityDef 转换；纯数据，便于纯测试）。</summary>
    public sealed class ActivityRule
    {
        public string defName = "";
        public string eventId = "";
        public string missionKind = "";
        public string testKind = "";
        public bool requiresSciencePayload;
        public double baseData;
        public bool grantsRecord;
        public string opensResearch = "";
        public int order;
    }

    /// <summary>
    /// 一次归一化航天事件（NF 事件）。重放键 = sourceInstanceId + occurrenceId + 活动 defName；
    /// 禁止用 tick/随机数/界面次数/可变编队号充当这些编号。
    /// </summary>
    public sealed class AerospaceEvent
    {
        /// <summary>来源种类（试车台 / 探空箭 / 首飞箭 / 再入试验 / 对接 / 业务 / 穿梭）。</summary>
        public string sourceKind = "";
        /// <summary>稳定来源实例 ID（例：试车批次号、launchId、对接对号、交付号）。</summary>
        public string sourceInstanceId = "";
        /// <summary>同一次来源内的发生项 ID（例：orbit-insertion / reentry / docking / delivery）。</summary>
        public string occurrenceId = "";
        /// <summary>归一化事件名（见 AerospaceConstants.Event*）。</summary>
        public string eventType = "";
        /// <summary>任务种类（见 AerospaceConstants.Mission*）。</summary>
        public string missionKind = "";
        /// <summary>试车子类 Chemical / Electric（仅 EngineTestComplete 使用）。</summary>
        public string testKind = "";
        /// <summary>成功证据是否成立（事故/失败/取消/被拒=false，不占次数、不给数据）。</summary>
        public bool success;
        /// <summary>本次事件真实携带的载荷清单（实物 defName；空 = 未载荷/无载荷）。</summary>
        public List<string> payloadDefNames = new();
        /// <summary>试车装药倍率（仅 EngineTestComplete 生效；其它事件忽略）。</summary>
        public double multiplier = 1.0;
        /// <summary>true = 调试/模拟事件：只进隔离的模拟账，永不触发正式奖励。</summary>
        public bool debug;
        /// <summary>相关稳定 ID（launchId / missionId / entityId 等，仅追溯用，绝不作为重放键）。</summary>
        public string relatedId = "";
        public string note = "";
        public double gameTick;
    }

    /// <summary>一条已结算收据（正式奖励与调试模拟账都用同一结构；debug 区分）。</summary>
    public sealed partial class ActivityReceipt
    {
        public string key = "";
        public string activityDefName = "";
        public string eventType = "";
        public string missionKind = "";
        public string sourceKind = "";
        public string sourceInstanceId = "";
        public string occurrenceId = "";
        public string relatedId = "";
        public double multiplier = 1.0;
        public double decayFactor = 1.0;
        public int priorCount;
        public double dataGain;
        public double dataTotalAfter;
        public bool recordCreated;
        public bool debug;
        public double gameTick;
        public string note = "";
    }

    /// <summary>账本状态：收据列表是唯一持久来源；其余索引由 Rebuild 从收据重建（同一处写入存档）。</summary>
    public sealed class LedgerState
    {
        public List<ActivityReceipt> receipts = new();
        public double data;
        public readonly Dictionary<string, double> activityData = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> successCounts = new(StringComparer.Ordinal);
        public readonly HashSet<string> records = new(StringComparer.Ordinal);
        public readonly HashSet<string> consumedKeys = new(StringComparer.Ordinal);

        public void Clear()
        {
            receipts.Clear();
            data = 0.0;
            activityData.Clear();
            successCounts.Clear();
            records.Clear();
            consumedKeys.Clear();
        }

        public double ActivityData(string activityDefName)
            => activityData.TryGetValue(activityDefName ?? "", out double v) ? v : 0.0;

        public int SuccessCount(string activityDefName)
            => successCounts.TryGetValue(activityDefName ?? "", out int v) ? v : 0;

        public bool HasRecord(string activityDefName)
            => records.Contains(activityDefName ?? "");
    }

    /// <summary>一条待发放（或已发放）的收益明细。</summary>
    public sealed class ActivityGrant
    {
        public string activityDefName = "";
        public string eventType = "";
        public string missionKind = "";
        public string opensResearch = "";
        public string key = "";
        public double baseData;
        public double multiplier = 1.0;
        public double decayFactor = 1.0;
        public int priorCount;
        public double dataGain;
        public double dataAfter;
        public bool recordCreated;
    }

    /// <summary>一条拒绝原因（用于详情/调试/日志）。</summary>
    public sealed class ActivityRejection
    {
        public string code = "";
        public string activityDefName = "";
        public string message = "";
        public string guidance = "";
    }

    /// <summary>一次事件的预览/结算结果（不修改状态直到 Commit）。</summary>
    public sealed class ActivitySettlement
    {
        public bool accepted;
        public bool duplicate;
        public bool debug;
        public string sourceInstanceId = "";
        public string occurrenceId = "";
        public string eventType = "";
        public string missionKind = "";
        public double dataBefore;
        public double dataAfter;
        public double multiplier = 1.0;
        public List<ActivityGrant> grants = new();
        public List<ActivityRejection> rejections = new();
        public string rejectReason = "";
        public string summary = "";

        public double TotalGain => grants.Sum(g => g.dataGain);
        public int RecordCount => grants.Count(g => g.recordCreated);
    }

    /// <summary>
    /// 航天活动结算纯核：匹配规则、去重、衰减、记录、数据。
    /// 关键纪律（对应交接稿 §3.2）：
    /// · 只在成功且证据成立时结算；失败/取消/事故/被拒/空回调不占次数、不给数据；
    /// · 研究开放（活动所属研究已完成）在任务开始与成功时各核对一次（本核只负责成功时；开始时的核对由调用方用 IsActivityOpen）；
    /// · 重放键 = 来源实例 ID + 发生项 ID + 活动 defName，缺一即拒（不拿 tick/随机数/编队号兜底）；
    /// · 第 n 次基础收益 = base × 0.65^(n−1)，试车再乘当次装药倍率；记录只在首次成功生成；
    /// · 同一事件可命中多条活动（A3/A4），逐活动去重、只补缺项；
    /// · 调试事件走独立状态对象，核心用 debug 标记收据，绝不混入正式账。
    /// </summary>
    public static class ActivityLedgerCore
    {
        public static readonly double[] DecayPowers = BuildDecayTable();

        private static double[] BuildDecayTable()
        {
            // 64 级足够覆盖试玩；超出后用 Math.Pow 继续按同一公式（不设最低 1 点、不截断）。
            var table = new double[64];
            for (int i = 0; i < table.Length; i++) table[i] = Math.Pow(AerospaceConstants.DecayFactor, i);
            return table;
        }

        public static double DecayFor(int priorCount)
        {
            if (priorCount < 0) return double.NaN;
            if (priorCount < DecayPowers.Length) return DecayPowers[priorCount];
            return Math.Pow(AerospaceConstants.DecayFactor, priorCount);
        }

        public static bool IsEngineTestEvent(string eventType)
            => string.Equals(eventType, AerospaceConstants.EventEngineTestComplete, StringComparison.Ordinal);

        /// <summary>规则是否匹配事件（事件名 + 任务种类 + 试车子类；载荷要求另在结算时核）。</summary>
        public static bool Matches(ActivityRule rule, AerospaceEvent evt)
        {
            if (rule == null || evt == null) return false;
            if (!string.Equals(rule.eventId, evt.eventType, StringComparison.Ordinal)) return false;
            if (!string.IsNullOrEmpty(rule.missionKind)
                && !string.Equals(rule.missionKind, evt.missionKind, StringComparison.Ordinal)) return false;
            if (!string.IsNullOrEmpty(rule.testKind)
                && !string.Equals(rule.testKind, evt.testKind, StringComparison.Ordinal)) return false;
            return true;
        }

        public static string KeyOf(ActivityRule rule, AerospaceEvent evt)
            => (evt?.sourceInstanceId ?? "") + "|" + (evt?.occurrenceId ?? "") + "|" + (rule?.defName ?? "");

        private static bool HasSciencePayload(AerospaceEvent evt)
        {
            if (evt?.payloadDefNames == null) return false;
            for (int i = 0; i < evt.payloadDefNames.Count; i++)
                if (string.Equals(evt.payloadDefNames[i], AerospaceConstants.SciencePayloadDefName, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>纯查询：不修改 state，返回本次事件将会产生的收益/拒绝原因。</summary>
        public static ActivitySettlement Evaluate(LedgerState state, IReadOnlyList<ActivityRule> rules,
            Func<string, bool> researchOpen, AerospaceEvent evt)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            var result = new ActivitySettlement();
            if (evt == null)
            {
                result.rejectReason = "事件为空，未结算。";
                result.summary = result.rejectReason;
                return result;
            }
            result.debug = evt.debug;
            result.sourceInstanceId = evt.sourceInstanceId ?? "";
            result.occurrenceId = evt.occurrenceId ?? "";
            result.eventType = evt.eventType ?? "";
            result.missionKind = evt.missionKind ?? "";
            result.multiplier = evt.multiplier;
            result.dataBefore = state.data;
            result.dataAfter = state.data;

            if (string.IsNullOrWhiteSpace(evt.sourceInstanceId))
            {
                result.rejections.Add(new ActivityRejection { code = "missing-source-id", message = "缺少稳定来源实例 ID；拒绝结算（不允许用 tick/随机数/界面次数代替）。" });
                result.rejectReason = result.rejections[0].message;
                result.summary = result.rejectReason;
                return result;
            }
            if (string.IsNullOrWhiteSpace(evt.occurrenceId))
            {
                result.rejections.Add(new ActivityRejection { code = "missing-occurrence-id", message = "缺少发生项 ID；拒绝结算。", guidance = "同一次飞行/试车/对接的每个发生项必须有稳定编号。" });
                result.rejectReason = result.rejections[0].message;
                result.summary = result.rejectReason;
                return result;
            }
            if (!evt.success)
            {
                result.rejections.Add(new ActivityRejection { code = "unsuccessful", message = "事件未成功（失败/取消/事故/被拒不计次数、不给数据）。" });
                result.rejectReason = result.rejections[0].message;
                result.summary = result.rejectReason;
                return result;
            }
            if (IsEngineTestEvent(evt.eventType))
            {
                if (double.IsNaN(evt.multiplier) || double.IsInfinity(evt.multiplier) || evt.multiplier <= 0.0)
                {
                    result.rejections.Add(new ActivityRejection { code = "invalid-multiplier", message = "试车装药倍率无效（必须为有限正数）。" });
                    result.rejectReason = result.rejections[0].message;
                    result.summary = result.rejectReason;
                    return result;
                }
            }

            var matched = new List<ActivityRule>();
            if (rules != null)
                for (int i = 0; i < rules.Count; i++)
                    if (Matches(rules[i], evt)) matched.Add(rules[i]);
            if (matched.Count == 0)
            {
                result.rejections.Add(new ActivityRejection
                {
                    code = "no-rule", message = $"没有匹配的活动规则（事件={evt.eventType}，任务种类={evt.missionKind}，试车子类={evt.testKind}）。"
                });
                result.rejectReason = result.rejections[0].message;
                result.summary = result.rejectReason;
                return result;
            }

            bool anyDuplicate = false;
            bool anyRejected = false;
            bool hasScience = HasSciencePayload(evt);
            double plannedGain = 0.0;
            foreach (ActivityRule rule in matched)
            {
                if (rule.requiresSciencePayload && !hasScience)
                {
                    anyRejected = true;
                    result.rejections.Add(new ActivityRejection
                    {
                        code = "payload-mismatch", activityDefName = rule.defName,
                        message = $"「{rule.defName}」要求本次事件携带科学实验载荷 {AerospaceConstants.SciencePayloadDefName}（错载荷/无载荷不计入）。",
                        guidance = "在载荷舱装入自制的 DMSNF_ScienceExperimentPayload 实物后再执行任务。"
                    });
                    continue;
                }
                if (!string.IsNullOrEmpty(rule.opensResearch) && (researchOpen == null || !researchOpen(rule.opensResearch)))
                {
                    anyRejected = true;
                    result.rejections.Add(new ActivityRejection
                    {
                        code = "research-locked", activityDefName = rule.defName,
                        message = $"「{rule.defName}」尚未开放：所需研究 {rule.opensResearch} 未完成。",
                        guidance = $"先完成研究 {rule.opensResearch} 再执行该活动。"
                    });
                    continue;
                }
                string key = KeyOf(rule, evt);
                if (state.consumedKeys.Contains(key))
                {
                    anyDuplicate = true;
                    result.rejections.Add(new ActivityRejection
                    {
                        code = "duplicate", activityDefName = rule.defName,
                        message = $"「{rule.defName}」已结算（重放键 {key}），不重复计数/给数据。",
                        guidance = "同一次来源与发生项只结算一次；新任务请使用新的稳定来源编号。"
                    });
                    continue;
                }

                double mul = IsEngineTestEvent(evt.eventType) ? evt.multiplier : 1.0;
                int prior = state.SuccessCount(rule.defName);
                double decay = DecayFor(prior);
                double gain = rule.baseData * decay * mul;
                bool recordCreated = rule.grantsRecord && !state.records.Contains(rule.defName);
                var grant = new ActivityGrant
                {
                    activityDefName = rule.defName,
                    eventType = evt.eventType,
                    missionKind = evt.missionKind,
                    opensResearch = rule.opensResearch,
                    key = key,
                    baseData = rule.baseData,
                    multiplier = mul,
                    decayFactor = decay,
                    priorCount = prior,
                    dataGain = gain,
                    dataAfter = state.data + plannedGain + gain,
                    recordCreated = recordCreated
                };
                plannedGain += gain;
                result.grants.Add(grant);
            }

            result.accepted = result.grants.Count > 0;
            result.duplicate = anyDuplicate && !result.accepted;
            result.dataAfter = state.data + plannedGain;
            if (!result.accepted)
            {
                result.rejectReason = result.duplicate
                    ? "重复事件：本次全部命中活动均已结算，未改变数据/次数/记录。"
                    : string.Join("；", result.rejections.Select(r => r.message));
            }
            else
            {
                var sb = new StringBuilder();
                sb.Append($"{result.eventType}/{result.missionKind} → ");
                for (int i = 0; i < result.grants.Count; i++)
                {
                    ActivityGrant g = result.grants[i];
                    if (i > 0) sb.Append("，");
                    sb.Append(g.activityDefName).Append(" +").Append(g.dataGain.ToString("0.###")).Append(" 数据");
                    if (g.recordCreated) sb.Append("（新记录）");
                }
                sb.Append($"；数据 {result.dataBefore:0.###} → {result.dataAfter:0.###}");
                result.summary = sb.ToString();
            }
            return result;
        }

        /// <summary>把已 Evaluate 且 accepted 的结果写入状态（收据 + 索引；收据是持久唯一来源）。</summary>
        public static void Commit(LedgerState state, ActivitySettlement settlement, AerospaceEvent evt)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (settlement == null || !settlement.accepted) return;
            foreach (ActivityGrant grant in settlement.grants)
            {
                if (state.consumedKeys.Contains(grant.key)) continue;  // 防御：同一计划重复 Commit
                state.consumedKeys.Add(grant.key);
                state.data += grant.dataGain;
                grant.dataAfter = state.data;
                state.activityData.TryGetValue(grant.activityDefName, out double prevData);
                state.activityData[grant.activityDefName] = prevData + grant.dataGain;
                int prior = state.SuccessCount(grant.activityDefName);
                state.successCounts[grant.activityDefName] = prior + 1;
                bool recordCreated = grant.recordCreated && !state.records.Contains(grant.activityDefName);
                if (recordCreated) state.records.Add(grant.activityDefName);
                grant.recordCreated = recordCreated;
                state.receipts.Add(new ActivityReceipt
                {
                    key = grant.key,
                    activityDefName = grant.activityDefName,
                    eventType = grant.eventType,
                    missionKind = grant.missionKind,
                    sourceKind = evt?.sourceKind ?? "",
                    sourceInstanceId = settlement.sourceInstanceId,
                    occurrenceId = settlement.occurrenceId,
                    relatedId = evt?.relatedId ?? "",
                    multiplier = grant.multiplier,
                    decayFactor = grant.decayFactor,
                    priorCount = grant.priorCount,
                    dataGain = grant.dataGain,
                    dataTotalAfter = state.data,
                    recordCreated = recordCreated,
                    debug = evt?.debug ?? settlement.debug,
                    gameTick = evt?.gameTick ?? 0.0,
                    note = evt?.note ?? ""
                });
            }
            settlement.dataAfter = state.data;
        }

        /// <summary>Evaluate + Commit（正式/模拟由调用方选 state；核心不判断）。</summary>
        public static ActivitySettlement Settle(LedgerState state, IReadOnlyList<ActivityRule> rules,
            Func<string, bool> researchOpen, AerospaceEvent evt)
        {
            ActivitySettlement settlement = Evaluate(state, rules, researchOpen, evt);
            if (settlement.accepted) Commit(state, settlement, evt);
            settlement.dataAfter = state.data;
            return settlement;
        }

        /// <summary>从收据完整重建索引（读档后调用；收据是唯一权威）。</summary>
        public static void Rebuild(LedgerState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            state.data = 0.0;
            state.activityData.Clear();
            state.successCounts.Clear();
            state.records.Clear();
            state.consumedKeys.Clear();
            if (state.receipts == null) state.receipts = new List<ActivityReceipt>();
            foreach (ActivityReceipt r in state.receipts)
            {
                if (r == null || string.IsNullOrEmpty(r.key) || string.IsNullOrEmpty(r.activityDefName)) continue;
                if (!state.consumedKeys.Add(r.key)) continue;  // 坏档/重复收据：只认第一次
                state.data += r.dataGain;
                state.activityData.TryGetValue(r.activityDefName, out double prev);
                state.activityData[r.activityDefName] = prev + r.dataGain;
                int prior = state.SuccessCount(r.activityDefName);
                state.successCounts[r.activityDefName] = prior + 1;
                if (r.recordCreated) state.records.Add(r.activityDefName);
            }
        }
    }
}
