using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 存在状态（阶段二 S08「通信、控制与废弃物」）：
    /// · Present = 实体存在（正常/未简化）；
    /// · Simplified = 实体仍存在，但按简化模拟处理；
    /// · Cleaned = 实体已清理（记录保留用于追溯，不再可追踪为实体）。
    /// 与 managed（是否参与日常管理）是两件事：managed=false 只是停止日常管理，不改变本状态、不销毁实体。
    /// </summary>
    public enum CraftPresenceState
    {
        Present = 0,
        Simplified = 1,
        Cleaned = 2
    }

    /// <summary>示例对象类别常量（仅示例/测试用；子模组可自由定义自己的 category 字符串，不构成全局玩法限制）。</summary>
    public static class CraftPresenceCategories
    {
        /// <summary>整流罩等低价值、可简化/可清理的部件（示例）。</summary>
        public const string Fairing = "fairing";
        /// <summary>废弃卫星等预期保留、仍可追踪的航天器（示例）。</summary>
        public const string AbandonedSatellite = "abandoned-satellite";

        public static string Describe(string? category)
        {
            if (string.IsNullOrEmpty(category)) return "未分类";
            if (string.Equals(category, Fairing, StringComparison.OrdinalIgnoreCase)) return "整流罩";
            if (string.Equals(category, AbandonedSatellite, StringComparison.OrdinalIgnoreCase)) return "废弃卫星";
            return category!;
        }
    }

    /// <summary>
    /// 航天器存在记录（按 craftId 唯一；纯核字段，Scribe 适配在 Runtime/CraftPresenceService.cs）。
    /// 三件事分离：managed（日常管理）、state（Present/Simplified/Cleaned）、preserved/recoverable（保留/可回收标记）。
    /// 记录在实体被清理后仍保留（state=Cleaned），供管理与历史追溯。
    /// </summary>
    public sealed partial class CraftPresenceRecord
    {
        public int craftId = -1;
        /// <summary>对象类别（子模组/玩家标注；例：fairing / abandoned-satellite）。空 = 未分类。</summary>
        public string category = "";
        /// <summary>对象标记（子模组/玩家标注，策略可按标记匹配）。</summary>
        public List<string> tags = new();
        /// <summary>是否参与日常管理（false = 停止日常管理，仅此而已：不简化、不清理、不删船）。</summary>
        public bool managed = true;
        public CraftPresenceState state = CraftPresenceState.Present;
        /// <summary>保留标记（由策略或显式 setter 写入）：保留对象不自动清理，仍可追踪。不会自动连带到简化/管理。</summary>
        public bool preserved;
        /// <summary>有回收价值：保留对象、不自动清理（不承诺框架能把它运回；具体回收由子模组/任务负责）。</summary>
        public bool recoverable;
        /// <summary>是否明确标记为可清理对象（清理的硬门槛；默认 false，绝不因失联/关闭管理自动变为 true）。</summary>
        public bool cleanupEligible;
        public string cleanupReason = "";
        /// <summary>最近一次策略评估的“可追踪”快照（默认 true；清理后为 false；保留对象始终可追踪）。</summary>
        public bool trackable = true;
        public int stateChangedTick = -1;
        public string note = "";

        public void AddTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return;
            if (!tags.Contains(tag)) tags.Add(tag);
        }

        public bool HasTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return false;
            for (int i = 0; i < tags.Count; i++)
                if (string.Equals(tags[i], tag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>存在策略的纯核输入快照（由 Runtime 从记录 + 船籍 + 能力 + 联系状态 + 管理状态汇总）。</summary>
    public sealed class CraftPresenceFacts
    {
        public int craftId = -1;
        public string name = "";
        public bool exists = true;
        public CraftKind kind = CraftKind.Ship;
        public CraftState craftState = CraftState.Ready;
        public int mapId = -1;
        public bool hasMap;
        public bool isBaseCraft;
        public CraftCapabilities capabilities = CraftCapabilities.None;
        public CraftContactState contact = CraftContactState.Unknown;

        public string category = "";
        public List<string> tags = new();
        public bool managed = true;
        public CraftPresenceState state = CraftPresenceState.Present;
        public bool preserved;
        public bool recoverable;
        public bool cleanupEligible;
        public string cleanupReason = "";
        public bool trackable = true;
    }

    /// <summary>
    /// 一条存在策略的判定（子模组实现 ICraftPresencePolicy 返回；返回 null/不匹配 = 不干预）。
    /// 这里只表达“建议/许可”：清理最终还必须通过框架硬门槛（对象明确 eligible、非保留/可回收、非主图保护），
    /// 简化也必须由策略明确返回 simplify；框架绝不因失联或 managed=false 自行清理。
    /// </summary>
    public sealed class CraftPresenceDecision
    {
        public bool simplify;
        public bool clean;
        public bool trackable = true;
        public bool preserved;
        public bool recoverable;
        public string reason = "";

        public static CraftPresenceDecision Keep(string reason = "", bool trackable = true)
            => new() { preserved = true, trackable = trackable, reason = reason ?? "" };

        public static CraftPresenceDecision Preserve(string reason = "")
            => new() { preserved = true, trackable = true, reason = reason ?? "" };

        public static CraftPresenceDecision Simplify(string reason = "", bool clean = false, bool trackable = true)
            => new() { simplify = true, clean = clean, trackable = trackable, reason = reason ?? "" };

        public static CraftPresenceDecision Clean(string reason = "")
            => new() { clean = true, trackable = false, reason = reason ?? "" };
    }

    /// <summary>
    /// 存在策略扩展点（子模组注册；纯核接口，Runtime 也可直接注册实现）：
    /// 根据 craft 标记/类别/接触/管理状态决定保留/简化/清理条件与是否可追踪。
    /// 示例策略（CraftPresenceSamplePolicies）默认不注册、只是按类别/标记选择的演示，不是全局玩法限制。
    /// </summary>
    public interface ICraftPresencePolicy
    {
        string Id { get; }
        string Label { get; }
        /// <summary>返回对该对象的决策；null = 本策略不匹配/不干预（默认现状保留）。</summary>
        CraftPresenceDecision? Evaluate(CraftPresenceFacts facts);
    }

    /// <summary>多条策略合并后的聚合决策（任一策略保留/可回收 ⇒ 阻止自动清理；追踪需所有匹配策略允许，保留对象始终可追踪）。</summary>
    public sealed class CraftPresenceAggregate
    {
        public bool policyMatched;
        public bool simplify;
        public bool clean;
        public bool trackable = true;
        public bool preserved;
        public bool recoverable;
        public string reason = "";
        public List<string> policyIds = new();
    }

    /// <summary>一次存在评估的计划/建议：策略聚合 + 清理硬门槛 + 可追踪性；不含任何实际副作用。</summary>
    public sealed class CraftPresencePlan
    {
        public int craftId = -1;
        public bool policyMatched;
        /// <summary>策略建议简化（实体保留）。</summary>
        public bool shouldSimplify;
        /// <summary>满足全部清理前提：策略许可 + 明确 eligible + 非保留/可回收 + 非主图保护。</summary>
        public bool canClean;
        /// <summary>策略建议清理但被清理硬门槛阻止（原因见 cleanBlockedReason）。</summary>
        public bool cleanBlocked;
        public string cleanBlockedReason = "";
        public bool preserved;
        public bool recoverable;
        public bool trackable;
        /// <summary>本对象的建议/原因汇总（供 UI/调试/报告）。</summary>
        public string actionReason = "";
        public List<string> policyIds = new();
        public List<string> notes = new();
        public CraftPresenceAggregate aggregate = new();
    }

    /// <summary>状态变更类操作的结果（SetManaged/SetCategory/SetCleanupEligible 等）。</summary>
    public sealed class CraftPresenceResult
    {
        public bool success;
        public string code = "";
        public string message = "";

        public static CraftPresenceResult Ok(string message, string code = "ok")
            => new() { success = true, code = code ?? "ok", message = message ?? "" };

        public static CraftPresenceResult Fail(string code, string message)
            => new() { success = false, code = string.IsNullOrEmpty(code) ? "failed" : code, message = message ?? "" };
    }

    /// <summary>ApplyPolicies 的选项：不传（None）= 只返回建议；Simplify=执行简化；Cleanup=执行清理（仅在 canClean 时）。</summary>
    [Flags]
    public enum CraftPresenceApplyOptions
    {
        None = 0,
        Simplify = 1,
        Cleanup = 2,
        All = Simplify | Cleanup
    }

    /// <summary>ApplyPolicies 对单个对象的建议/执行结果。</summary>
    public sealed class CraftPresenceApplyEntry
    {
        public int craftId = -1;
        public string name = "";
        public string category = "";
        /// <summary>kept（保留）/ simplified（已简化）/ cleaned（已清理）/ cleanup-failed（清理失败）/ missing（船籍不存在）。</summary>
        public string action = "kept";
        public bool success = true;
        public string reason = "";
        public CraftPresenceState stateBefore = CraftPresenceState.Present;
        public CraftPresenceState stateAfter = CraftPresenceState.Present;
        public bool managed = true;
        public bool preserved;
        public bool recoverable;
        public bool trackable;
        public bool policyMatched;
        public bool cleanupEligible;
        public bool canClean;
        public bool shouldSimplify;
        public bool cleanBlocked;
        public string cleanBlockedReason = "";
        public List<string> policyIds = new();
    }

    /// <summary>ApplyPolicies 的完整报告：建议与执行结果、计数、说明。</summary>
    public sealed class CraftPresenceApplyReport
    {
        public int tick = -1;
        public string trigger = "";
        public CraftPresenceApplyOptions options;
        public List<CraftPresenceApplyEntry> entries = new();
        public List<string> notes = new();
        public int suggestedSimplify;
        public int suggestedClean;
        public int simplified;
        public int cleaned;
        public int kept;
        public int failed;
        public int skipped;

        public CraftPresenceApplyEntry? Find(int craftId)
        {
            for (int i = 0; i < entries.Count; i++)
                if (entries[i] != null && entries[i].craftId == craftId) return entries[i];
            return null;
        }

        public string Describe()
        {
            string mode = options == CraftPresenceApplyOptions.None ? "仅建议" : options.ToString();
            return $"存在策略应用（{mode}，触发：{trigger}）：建议简化 {suggestedSimplify}、建议清理 {suggestedClean}；" +
                   $"实际简化 {simplified}、清理 {cleaned}、保留 {kept}、失败 {failed}、跳过 {skipped}。";
        }
    }

    /// <summary>
    /// 存在策略纯规则（阶段二 S08）。默认无策略 ⇒ 全部保留、不简化、不清理。
    /// 清理硬门槛（全部满足才 canClean）：
    /// 1) 策略明确返回 clean；2) 对象明确标记 cleanupEligible；
    /// 3) 非 preserved / 非 recoverable（记录或策略）；4) 非基准船、非 PrimaryMapKeeper 主图保护；5) 尚未 Cleaned。
    /// 失联（contact）与 managed=false 都不构成清理/简化/删除的依据，只作为策略可读的输入。
    /// 简化与清理互不连带：shouldSimplify 只看策略 simplify；canClean 只看清理门槛。
    /// </summary>
    public static class CraftPresenceRules
    {
        public static CraftPresencePlan Evaluate(CraftPresenceFacts? facts, IEnumerable<ICraftPresencePolicy>? policies)
        {
            var plan = new CraftPresencePlan();
            if (facts == null)
            {
                plan.trackable = false;
                plan.actionReason = "缺少存在事实，默认保留。";
                return plan;
            }
            plan.craftId = facts.craftId;
            var aggregate = new CraftPresenceAggregate();
            var notes = new List<string>();

            if (policies != null)
            {
                foreach (ICraftPresencePolicy? policy in policies)
                {
                    if (policy == null) continue;
                    string id = SafeId(policy);
                    CraftPresenceDecision? decision;
                    try
                    {
                        decision = policy.Evaluate(facts);
                    }
                    catch (Exception e)
                    {
                        // 策略异常绝不构成清理/简化许可；隔离并保留对象。
                        notes.Add($"存在策略 {id} 异常，已隔离（不构成清理/简化许可）：{e.Message}");
                        continue;
                    }
                    if (decision == null) continue;
                    aggregate.policyMatched = true;
                    if (!aggregate.policyIds.Contains(id)) aggregate.policyIds.Add(id);
                    if (decision.simplify) aggregate.simplify = true;
                    if (decision.clean) aggregate.clean = true;
                    if (!decision.trackable) aggregate.trackable = false;
                    if (decision.preserved) aggregate.preserved = true;
                    if (decision.recoverable) aggregate.recoverable = true;
                    if (!string.IsNullOrWhiteSpace(decision.reason))
                        aggregate.reason = aggregate.reason.Length == 0 ? decision.reason : aggregate.reason + "；" + decision.reason;
                }
            }

            bool cleaned = facts.state == CraftPresenceState.Cleaned;
            bool preserved = facts.preserved || aggregate.preserved || facts.recoverable || aggregate.recoverable;
            bool recoverable = facts.recoverable || aggregate.recoverable;
            bool trackable = !cleaned && (preserved || (facts.trackable && aggregate.trackable));

            var blocked = new List<string>();
            if (aggregate.clean)
            {
                if (facts.state == CraftPresenceState.Cleaned) blocked.Add("实体已清理（Cleaned），无需再次清理");
                if (!facts.exists) blocked.Add("船籍记录不存在");
                if (!facts.cleanupEligible) blocked.Add("未明确标记为可清理对象（cleanupEligible=false）");
                if (facts.preserved) blocked.Add("记录已标记为保留对象（preserved）");
                if (facts.recoverable) blocked.Add("记录标记有回收价值（recoverable）");
                if (aggregate.preserved) blocked.Add("策略要求保留（preserved）");
                if (aggregate.recoverable) blocked.Add("策略标记有回收价值（recoverable）");
                if (facts.isBaseCraft) blocked.Add("基准船/主图船不自动清理");
                if ((facts.capabilities & CraftCapabilities.PrimaryMapKeeper) == CraftCapabilities.PrimaryMapKeeper)
                    blocked.Add("主图保护航天器（PrimaryMapKeeper）不自动清理");
            }
            bool canClean = aggregate.clean && blocked.Count == 0;
            bool shouldSimplify = !cleaned && aggregate.simplify;

            plan.policyMatched = aggregate.policyMatched;
            plan.shouldSimplify = shouldSimplify;
            plan.canClean = canClean;
            plan.cleanBlocked = aggregate.clean && blocked.Count > 0;
            plan.cleanBlockedReason = plan.cleanBlocked ? string.Join("；", blocked) : "";
            plan.preserved = preserved;
            plan.recoverable = recoverable;
            plan.trackable = trackable;
            plan.aggregate = aggregate;
            plan.policyIds.AddRange(aggregate.policyIds);
            plan.notes = notes;

            if (canClean)
                plan.actionReason = aggregate.reason.Length > 0 ? aggregate.reason : "策略许可且对象明确可清理。";
            else if (plan.cleanBlocked)
                plan.actionReason = "策略建议清理，但被清理门槛阻止：" + plan.cleanBlockedReason
                    + (aggregate.reason.Length > 0 ? "（策略：" + aggregate.reason + "）" : "");
            else if (shouldSimplify)
                plan.actionReason = aggregate.reason.Length > 0 ? aggregate.reason : "策略建议简化模拟（实体保留）。";
            else if (aggregate.policyMatched)
                plan.actionReason = aggregate.reason.Length > 0 ? aggregate.reason : "策略不改变该对象（默认保留）。";
            else
                plan.actionReason = "没有匹配的存在策略：默认保留，不简化、不清理。";
            return plan;
        }

        public static string DescribeState(CraftPresenceState state) => state switch
        {
            CraftPresenceState.Simplified => "简化模拟（实体保留）",
            CraftPresenceState.Cleaned => "已清理（记录保留）",
            _ => "存在"
        };

        private static string SafeId(ICraftPresencePolicy policy)
        {
            try
            {
                string id = policy.Id;
                if (!string.IsNullOrWhiteSpace(id)) return id;
            }
            catch { }
            return "presence-policy:" + policy.GetType().Name;
        }
    }

    /// <summary>
    /// 示例存在策略：**只按对象类别/标记匹配**（不读失联/管理状态做全局规则）。
    /// 这是给子模组/测试演示用的可选策略，默认不注册，不代表全局玩法；
    /// 子模组可注册自己的策略实现任意条件（类别/标记/接触/管理状态等）。
    /// </summary>
    public sealed class CraftPresenceCategoryPolicy : ICraftPresencePolicy
    {
        public string id = "sample.category";
        public string label = "示例：按对象类别/标记选择";
        /// <summary>匹配的对象类别（大小写不敏感）。</summary>
        public List<string> categories = new();
        /// <summary>匹配的对象标记（命中任一即可）。</summary>
        public List<string> requiredTags = new();
        public bool simplify;
        public bool clean;
        public bool preserved;
        public bool recoverable;
        public bool trackable = true;
        public string reason = "";

        public string Id => string.IsNullOrWhiteSpace(id) ? "sample.category" : id;
        public string Label => string.IsNullOrWhiteSpace(label) ? Id : label;

        public bool Matches(CraftPresenceFacts? facts)
        {
            if (facts == null) return false;
            for (int i = 0; i < categories.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(categories[i]) &&
                    string.Equals(facts.category, categories[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            if (facts.tags != null && facts.tags.Count > 0)
            {
                for (int i = 0; i < requiredTags.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(requiredTags[i])) continue;
                    for (int j = 0; j < facts.tags.Count; j++)
                        if (string.Equals(facts.tags[j], requiredTags[i], StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        public CraftPresenceDecision? Evaluate(CraftPresenceFacts facts)
        {
            if (!Matches(facts)) return null;
            string why = !string.IsNullOrWhiteSpace(reason)
                ? reason
                : $"示例策略按{(categories.Count > 0 ? "类别" : "标记")}选择：{CraftPresenceCategories.Describe(facts.category)}";
            return new CraftPresenceDecision
            {
                simplify = simplify,
                clean = clean,
                trackable = trackable,
                preserved = preserved,
                recoverable = recoverable,
                reason = why
            };
        }
    }

    /// <summary>按类别/标记选择的示例策略工厂（默认不注册；测试/调试/子模组可选用）。</summary>
    public static class CraftPresenceSamplePolicies
    {
        /// <summary>示例：废弃卫星 → 保留、可追踪、不简化、不清理。</summary>
        public static CraftPresenceCategoryPolicy AbandonedSatellite(string id = "sample.abandoned-satellite")
            => new()
            {
                id = id,
                label = "示例：保留废弃卫星",
                categories = { CraftPresenceCategories.AbandonedSatellite },
                preserved = true,
                trackable = true,
                reason = "示例策略：废弃卫星保留且可追踪（不自动清理）。"
            };

        /// <summary>示例：整流罩 → 简化模拟；明确 eligible 后可清理（不自动赋予 eligible）。</summary>
        public static CraftPresenceCategoryPolicy Fairing(string id = "sample.fairing")
            => new()
            {
                id = id,
                label = "示例：简化/清理整流罩",
                categories = { CraftPresenceCategories.Fairing },
                simplify = true,
                clean = true,
                trackable = false,
                reason = "示例策略：整流罩简化模拟；明确标记可清理后允许清理。"
            };
    }
}
