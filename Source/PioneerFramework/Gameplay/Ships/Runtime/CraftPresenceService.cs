using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>存在策略静态注册表（子模组/测试用；默认空 = 全部保留）。统一 Register*/Unregister*/Clear*。</summary>
    public static class CraftPresencePolicyRegistry
    {
        private static readonly List<ICraftPresencePolicy> policies = new();

        public static IReadOnlyList<ICraftPresencePolicy> Policies => policies;

        public static bool Register(ICraftPresencePolicy policy)
        {
            if (policy == null || policies.Contains(policy)) return false;
            policies.Add(policy);
            return true;
        }

        public static bool Unregister(ICraftPresencePolicy policy)
            => policy != null && policies.Remove(policy);

        public static bool Unregister(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            for (int i = 0; i < policies.Count; i++)
            {
                ICraftPresencePolicy policy = policies[i];
                string pid = "";
                try { pid = policy?.Id ?? ""; } catch { }
                if (string.Equals(pid, id, StringComparison.Ordinal))
                {
                    policies.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public static ICraftPresencePolicy? Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            for (int i = 0; i < policies.Count; i++)
            {
                string pid = "";
                try { pid = policies[i]?.Id ?? ""; } catch { }
                if (string.Equals(pid, id, StringComparison.Ordinal)) return policies[i];
            }
            return null;
        }

        /// <summary>清空全部存在策略（仅测试/重载/子模组卸载用）。清空后默认全部保留、不清理。</summary>
        public static void Clear() => policies.Clear();
    }

    /// <summary>CraftPresenceRecord 的 Scribe 适配（纯核字段在 Core/CraftPresenceCore.cs）。</summary>
    public sealed partial class CraftPresenceRecord : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref category, "category", "");
            Scribe_Collections.Look(ref tags, "tags", LookMode.Value);
            Scribe_Values.Look(ref managed, "managed", true);
            Scribe_Values.Look(ref state, "state", CraftPresenceState.Present);
            Scribe_Values.Look(ref preserved, "preserved", false);
            Scribe_Values.Look(ref recoverable, "recoverable", false);
            Scribe_Values.Look(ref cleanupEligible, "cleanupEligible", false);
            Scribe_Values.Look(ref cleanupReason, "cleanupReason", "");
            Scribe_Values.Look(ref trackable, "trackable", true);
            Scribe_Values.Look(ref stateChangedTick, "stateChangedTick", -1);
            Scribe_Values.Look(ref note, "note", "");
            tags ??= new List<string>();
            tags.RemoveAll(t => t == null);
            category ??= "";
            cleanupReason ??= "";
            note ??= "";
        }
    }

    /// <summary>存在/管理状态变更历史（有界，随存档持久化；供管理与追溯）。</summary>
    public sealed class CraftPresenceEvent : IExposable
    {
        public int sequence;
        public int tick = -1;
        public int craftId = -1;
        public string action = "";
        public string message = "";
        public string trigger = "";
        public CraftPresenceState stateAfter = CraftPresenceState.Present;

        public void ExposeData()
        {
            Scribe_Values.Look(ref sequence, "sequence", 0);
            Scribe_Values.Look(ref tick, "tick", -1);
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref action, "action", "");
            Scribe_Values.Look(ref message, "message", "");
            Scribe_Values.Look(ref trigger, "trigger", "");
            Scribe_Values.Look(ref stateAfter, "stateAfter", CraftPresenceState.Present);
            action ??= "";
            message ??= "";
            trigger ??= "";
        }
    }

    /// <summary>
    /// 存在/废弃物策略运行时入口（阶段二 S08「通信、控制与废弃物」；验收 S08）。
    /// · 三件事严格分离：停止日常管理（SetManaged(false)）、简化模拟（state=Simplified）、清理实体（state=Cleaned + RemoveCraft）；
    ///   任一都不会自动连带另外两项。
    /// · 默认（无策略/未配置）绝不自动删除/简化任何航天器；失联（CraftControlService 联系状态）不触发清理；
    ///   SetManaged(false) 不销毁资产；清理只针对“明确 eligible（SetCleanupEligible）+ 策略明确许可 + 非保留/可回收/主图保护”的对象。
    /// · 策略经 CraftPresencePolicyRegistry 注册（ICraftPresencePolicy），可按类别/标记/接触/管理状态决定保留/简化/清理/可追踪；
    ///   策略异常隔离且不构成许可。示例策略（CraftPresenceSamplePolicies）只是按类别/标记选择的演示，默认不注册。
    /// · 清理调用 CraftRegistry.RemoveCraft（移除船籍与归属格），原记录保留 state=Cleaned 供追溯；保留对象仍可追踪。
    /// </summary>
    public sealed class CraftPresenceService : GameComponent
    {
        public const int MaxHistory = 256;

        private List<CraftPresenceRecord> records = new();
        private List<CraftPresenceEvent> history = new();
        private int nextSequence = 1;

        public CraftPresenceService(Game game) { }

        public static CraftPresenceService? Instance => Current.Game?.GetComponent<CraftPresenceService>();

        public static CraftPresenceService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftPresenceService requires Current.Game.");
            CraftPresenceService? service = game.GetComponent<CraftPresenceService>();
            if (service == null)
            {
                service = new CraftPresenceService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<CraftPresenceRecord> Records => records;
        public IReadOnlyList<CraftPresenceEvent> History => history;

        // ── 持久化 ───────────────────────────────────────────────────────

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref records, "craftPresenceRecords", LookMode.Deep);
            Scribe_Collections.Look(ref history, "craftPresenceHistory", LookMode.Deep);
            Scribe_Values.Look(ref nextSequence, "craftPresenceNextSequence", 1);
            records ??= new List<CraftPresenceRecord>();
            history ??= new List<CraftPresenceEvent>();
            records.RemoveAll(r => r == null);
            history.RemoveAll(h => h == null);
            nextSequence = Math.Max(1, nextSequence);
        }

        public override void StartedNewGame()
        {
            records.Clear();
            history.Clear();
            nextSequence = 1;
        }

        // ── 记录读取/维护 ────────────────────────────────────────────────

        public CraftPresenceRecord? GetRecord(int craftId)
        {
            for (int i = 0; i < records.Count; i++)
                if (records[i] != null && records[i].craftId == craftId) return records[i];
            return null;
        }

        /// <summary>取或建记录（仅记录；不改变船籍、不触发清理）。</summary>
        public CraftPresenceRecord EnsureRecord(int craftId)
        {
            CraftPresenceRecord? record = GetRecord(craftId);
            if (record != null) return record;
            record = new CraftPresenceRecord { craftId = craftId };
            records.Add(record);
            return record;
        }

        /// <summary>为 CraftRegistry 中尚无记录的真实航天器补齐记录（不删除已不存在船籍的记录）。返回新增数量。</summary>
        public int EnsureRecordsForRegistry()
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return 0;
            int created = 0;
            IReadOnlyList<CraftRecord> crafts = registry.Crafts;
            for (int i = 0; i < crafts.Count; i++)
            {
                CraftRecord craft = crafts[i];
                if (craft == null) continue;
                if (GetRecord(craft.craftId) != null) continue;
                records.Add(new CraftPresenceRecord { craftId = craft.craftId });
                created++;
            }
            return created;
        }

        // ── 显式状态变更（三件事互相独立）────────────────────────────────

        /// <summary>
        /// 停止/恢复日常管理（managed）。只改这个开关：不简化、不清理、不销毁实体、不改联系状态。
        /// 允许对已有记录的条目操作（即使船籍已被移除，便于复核）。
        /// </summary>
        public CraftPresenceResult SetManaged(int craftId, bool managed)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            CraftPresenceRecord? record = GetRecord(craftId);
            if (craft == null && record == null)
                return CraftPresenceResult.Fail("not-found", $"航天器 #{craftId} 不存在（船籍与存在记录都不存在），无法设置管理状态。");
            record ??= EnsureRecord(craftId);
            bool before = record.managed;
            record.managed = managed;
            if (before != managed)
            {
                AddHistory("managed", craftId,
                    managed ? "恢复日常管理（不改变简化/清理状态）。" : "停止日常管理（仅停止管理：实体保留、不简化、不清理、不销毁）。",
                    "", record.state);
            }
            return CraftPresenceResult.Ok(
                managed
                    ? $"航天器 #{craftId} 已恢复日常管理；存在状态保持 {CraftPresenceRules.DescribeState(record.state)}。"
                    : $"航天器 #{craftId} 已停止日常管理；实体仍保留（状态 {CraftPresenceRules.DescribeState(record.state)}），不会因此清理或销毁。",
                "managed-updated");
        }

        /// <summary>设置对象类别/标记（子模组/玩家标注；只影响策略匹配，不改变管理/存在状态）。</summary>
        public CraftPresenceResult SetCategory(int craftId, string category, IEnumerable<string>? tags = null)
        {
            CraftPresenceRecord? record = EnsureExistingRecord(craftId, out string error);
            if (record == null) return CraftPresenceResult.Fail("not-found", error);
            record.category = category ?? "";
            if (tags != null)
            {
                record.tags.Clear();
                foreach (string tag in tags)
                    if (!string.IsNullOrWhiteSpace(tag) && !record.tags.Contains(tag)) record.tags.Add(tag);
            }
            AddHistory("category", craftId, $"对象类别设为 {CraftPresenceCategories.Describe(record.category)}" + (record.tags.Count > 0 ? "；标记：" + string.Join(",", record.tags) : ""), trigger: "", stateAfter: record.state);
            return CraftPresenceResult.Ok($"航天器 #{craftId} 类别已设为 {CraftPresenceCategories.Describe(record.category)}。", "category-updated");
        }

        public CraftPresenceResult AddTag(int craftId, string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return CraftPresenceResult.Fail("bad-tag", "标记不能为空。");
            CraftPresenceRecord? record = EnsureExistingRecord(craftId, out string error);
            if (record == null) return CraftPresenceResult.Fail("not-found", error);
            record.AddTag(tag);
            return CraftPresenceResult.Ok($"航天器 #{craftId} 已添加标记 `{tag}`。", "tag-added");
        }

        /// <summary>标记/取消“明确可清理”资格。这是清理的硬门槛之一；本方法本身不执行清理。</summary>
        public CraftPresenceResult SetCleanupEligible(int craftId, bool eligible, string reason = "")
        {
            CraftPresenceRecord? record = EnsureExistingRecord(craftId, out string error);
            if (record == null) return CraftPresenceResult.Fail("not-found", error);
            record.cleanupEligible = eligible;
            record.cleanupReason = eligible ? (reason ?? "") : "";
            AddHistory("eligible", craftId, eligible
                ? $"标记为可清理对象{(string.IsNullOrWhiteSpace(reason) ? "" : "（" + reason + "）")}；仍需策略许可才会清理。"
                : "取消可清理标记。", trigger: "", stateAfter: record.state);
            return CraftPresenceResult.Ok(eligible
                ? $"航天器 #{craftId} 已标记为可清理对象（仍需策略许可；不会自动清理）。"
                : $"航天器 #{craftId} 已取消可清理标记。", "eligibility-updated");
        }

        /// <summary>显式保留/取消保留（保留对象不自动清理且始终可追踪）。本方法本身不执行清理。</summary>
        public CraftPresenceResult SetPreserved(int craftId, bool preserved, string reason = "")
        {
            CraftPresenceRecord? record = EnsureExistingRecord(craftId, out string error);
            if (record == null) return CraftPresenceResult.Fail("not-found", error);
            record.preserved = preserved;
            if (!string.IsNullOrWhiteSpace(reason)) record.note = reason;
            AddHistory("preserved", craftId, preserved ? "标记为保留对象（不自动清理、仍可追踪）。" : "取消保留标记。", trigger: "", stateAfter: record.state);
            return CraftPresenceResult.Ok($"航天器 #{craftId} " + (preserved ? "已标记为保留对象。" : "已取消保留标记。"), "preserved-updated");
        }

        /// <summary>显式标记/取消“有回收价值”（有回收价值 ⇒ 保留、不自动清理；不承诺框架能把它运回）。</summary>
        public CraftPresenceResult SetRecoverable(int craftId, bool recoverable, string reason = "")
        {
            CraftPresenceRecord? record = EnsureExistingRecord(craftId, out string error);
            if (record == null) return CraftPresenceResult.Fail("not-found", error);
            record.recoverable = recoverable;
            if (!string.IsNullOrWhiteSpace(reason)) record.note = reason;
            AddHistory("recoverable", craftId, recoverable ? "标记为有回收价值（保留、不自动清理）。" : "取消回收价值标记。", trigger: "", stateAfter: record.state);
            return CraftPresenceResult.Ok($"航天器 #{craftId} " + (recoverable ? "已标记为有回收价值。" : "已取消回收价值标记。"), "recoverable-updated");
        }

        public CraftPresenceResult ReportCleaned(int craftId, bool cleaned, string reason = "", string trigger = "")
        {
            CraftPresenceRecord? record = EnsureExistingRecord(craftId, out string error);
            if (record == null) return CraftPresenceResult.Fail("not-found", error);
            record.state = cleaned ? CraftPresenceState.Cleaned : CraftPresenceState.Present;
            record.stateChangedTick = CurrentTick();
            if (!string.IsNullOrWhiteSpace(reason)) record.note = reason;
            AddHistory(cleaned ? "cleaned-reported" : "present-reported", craftId,
                cleaned ? "外部报告实体已清理（记录保留）" + (string.IsNullOrWhiteSpace(reason) ? "。" : "：" + reason) : "外部报告实体存在。",
                trigger ?? "", record.state);
            return CraftPresenceResult.Ok($"航天器 #{craftId} 存在状态已设为 {CraftPresenceRules.DescribeState(record.state)}。", "state-updated");
        }

        // ── 评估与应用 ───────────────────────────────────────────────────

        /// <summary>为单个 craftId 构造纯核事实（记录 + 船籍 + 能力 + 联系状态）。只读。</summary>
        public CraftPresenceFacts BuildFacts(int craftId)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            CraftPresenceRecord? record = GetRecord(craftId);
            var facts = new CraftPresenceFacts
            {
                craftId = craftId,
                exists = craft != null,
                name = craft?.name ?? "",
                kind = craft?.kind ?? CraftKind.Ship,
                craftState = craft?.state ?? CraftState.Ready,
                mapId = craft?.mapId ?? -1,
                hasMap = craft != null && craft.mapId >= 0,
                isBaseCraft = craft != null && craft.isBaseCraft,
                capabilities = craft != null ? CraftCapabilityService.Get(craft) : CraftCapabilities.None
            };
            if (record != null)
            {
                facts.category = record.category ?? "";
                facts.tags = new List<string>(record.tags ?? new List<string>());
                facts.managed = record.managed;
                facts.state = record.state;
                facts.preserved = record.preserved;
                facts.recoverable = record.recoverable;
                facts.cleanupEligible = record.cleanupEligible;
                facts.cleanupReason = record.cleanupReason ?? "";
                facts.trackable = record.trackable;
            }
            facts.contact = CraftControlService.Instance?.GetContactState(craftId) ?? CraftContactState.Unknown;
            return facts;
        }

        /// <summary>对单个对象给出当前策略下的建议/计划（不产生任何副作用）。</summary>
        public CraftPresencePlan Evaluate(int craftId)
            => CraftPresenceRules.Evaluate(BuildFacts(craftId), CraftPresencePolicyRegistry.Policies);

        /// <summary>当前是否可追踪：清理后为 false；保留对象始终 true；失联/停止管理不影响可追踪。</summary>
        public bool IsTrackable(int craftId)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            CraftPresenceRecord? record = GetRecord(craftId);
            if (craft == null && record == null) return false;
            CraftPresencePlan plan = Evaluate(craftId);
            return plan.trackable;
        }

        /// <summary>
        /// 应用存在策略：返回每对象的建议与（按 options）执行结果。
        /// · options=None：只给建议，不修改状态（默认）；
        /// · Simplify：对策略建议简化且未清理的对象置 Simplified（保留实体，不清理）；
        /// · Cleanup：仅对 canClean（明确 eligible + 策略许可 + 非保留/可回收/主图保护）的对象调用 RemoveCraft，记录留作 Cleaned；
        /// · 无策略时全部保留；失联/停止管理自身不构成清理依据；清理失败（异常/返回 false）不伪报成功。
        /// </summary>
        public CraftPresenceApplyReport ApplyPolicies(CraftPresenceApplyOptions options = CraftPresenceApplyOptions.None,
            string trigger = "手动应用")
        {
            var report = new CraftPresenceApplyReport
            {
                tick = CurrentTick(),
                trigger = trigger ?? "",
                options = options
            };
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null)
            {
                report.notes.Add("CraftRegistry 不可用：不执行任何清理/简化，全部按保留处理。");
                return report;
            }
            EnsureRecordsForRegistry();

            var ordered = new List<CraftPresenceRecord>(records);
            ordered.Sort((a, b) => a.craftId.CompareTo(b.craftId));
            for (int i = 0; i < ordered.Count; i++)
            {
                CraftPresenceRecord record = ordered[i];
                if (record == null) continue;
                CraftRecord? craft = registry.Get(record.craftId);
                CraftPresenceFacts facts = BuildFacts(record.craftId);
                CraftPresencePlan plan = CraftPresenceRules.Evaluate(facts, CraftPresencePolicyRegistry.Policies);
                report.notes.AddRange(plan.notes);

                var entry = new CraftPresenceApplyEntry
                {
                    craftId = record.craftId,
                    name = facts.name,
                    category = record.category ?? "",
                    stateBefore = record.state,
                    managed = record.managed,
                    preserved = plan.preserved,
                    recoverable = plan.recoverable,
                    trackable = plan.trackable,
                    policyMatched = plan.policyMatched,
                    cleanupEligible = record.cleanupEligible,
                    canClean = plan.canClean,
                    shouldSimplify = plan.shouldSimplify,
                    cleanBlocked = plan.cleanBlocked,
                    cleanBlockedReason = plan.cleanBlockedReason ?? ""
                };
                entry.policyIds.AddRange(plan.policyIds);
                if (plan.shouldSimplify) report.suggestedSimplify++;
                if (plan.canClean) report.suggestedClean++;

                // 策略派生的保留/可回收标记只增不减（显式取消由 SetPreserved/SetRecoverable 完成）。
                if (plan.aggregate.preserved) record.preserved = true;
                if (plan.aggregate.recoverable) record.recoverable = true;

                bool triedClean = false;
                if (plan.canClean && (options & CraftPresenceApplyOptions.Cleanup) != 0)
                {
                    triedClean = true;
                    if (craft == null)
                    {
                        entry.action = "missing";
                        entry.success = false;
                        entry.reason = "船籍记录不存在，无法清理（记录保留）。";
                        report.failed++;
                    }
                    else
                    {
                        try
                        {
                            bool removed = registry.RemoveCraft(record.craftId);
                            if (removed)
                            {
                                record.state = CraftPresenceState.Cleaned;
                                record.stateChangedTick = CurrentTick();
                                record.trackable = false;
                                entry.action = "cleaned";
                                entry.success = true;
                                entry.reason = plan.actionReason;
                                report.cleaned++;
                                AddHistory("cleaned", record.craftId,
                                    $"按存在策略清理实体（触发：{report.trigger}）：{plan.actionReason}", report.trigger, record.state);
                            }
                            else
                            {
                                entry.action = "cleanup-failed";
                                entry.success = false;
                                entry.reason = "CraftRegistry.RemoveCraft 返回 false：实体未清理（记录保持原状态）。";
                                report.failed++;
                                AddHistory("cleanup-failed", record.craftId,
                                    $"清理失败（触发：{report.trigger}）：RemoveCraft 返回 false；实体未清理。", report.trigger, record.state);
                            }
                        }
                        catch (Exception e)
                        {
                            entry.action = "cleanup-failed";
                            entry.success = false;
                            entry.reason = "清理异常，已隔离（实体未清理）：" + e.Message;
                            report.failed++;
                            AddHistory("cleanup-failed", record.craftId,
                                $"清理异常，已隔离（触发：{report.trigger}）：{e.Message}", report.trigger, record.state);
                        }
                    }
                }
                else if (plan.shouldSimplify && (options & CraftPresenceApplyOptions.Simplify) != 0 && record.state != CraftPresenceState.Simplified)
                {
                    record.state = CraftPresenceState.Simplified;
                    record.stateChangedTick = CurrentTick();
                    entry.action = "simplified";
                    entry.success = true;
                    entry.reason = plan.actionReason;
                    report.simplified++;
                    AddHistory("simplified", record.craftId,
                        $"按存在策略简化模拟（触发：{report.trigger}）：{plan.actionReason}（实体保留，不清理）", report.trigger, record.state);
                }
                else if (record.state == CraftPresenceState.Cleaned)
                {
                    entry.action = "kept";
                    entry.success = true;
                    entry.reason = "记录已清理（实体已不存在）；记录保留供追溯，不再可追踪为实体。";
                    report.skipped++;
                }
                else if (craft == null)
                {
                    entry.action = "missing";
                    entry.success = true;
                    entry.reason = "船籍记录不存在（可能已清理或移除）；存在记录保留供追溯。";
                    report.skipped++;
                }
                else
                {
                    entry.action = "kept";
                    entry.success = true;
                    entry.reason = !triedClean && plan.canClean
                        ? "满足清理条件，但本次未启用清理（options 不含 Cleanup）：保留。"
                        : plan.actionReason;
                    report.kept++;
                }

                // 快照：清理后不可追踪；保留对象仍可追踪；其余按策略。
                if (record.state == CraftPresenceState.Cleaned)
                {
                    record.trackable = false;
                    entry.trackable = false;
                }
                else
                {
                    record.trackable = plan.trackable;
                    entry.trackable = plan.trackable;
                }
                entry.stateAfter = record.state;
                entry.preserved = record.preserved || plan.preserved;
                entry.recoverable = record.recoverable || plan.recoverable;
                report.entries.Add(entry);
            }
            return report;
        }

        private CraftPresenceRecord? EnsureExistingRecord(int craftId, out string error)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            CraftPresenceRecord? record = GetRecord(craftId);
            if (craft == null && record == null)
            {
                error = $"航天器 #{craftId} 不存在（船籍与存在记录都不存在）。";
                return null;
            }
            error = "";
            return record ?? EnsureRecord(craftId);
        }

        private static int CurrentTick()
        {
            try { return Find.TickManager?.TicksGame ?? -1; }
            catch { return -1; }
        }

        private void AddHistory(string action, int craftId, string message, string trigger, CraftPresenceState stateAfter)
        {
            history.Add(new CraftPresenceEvent
            {
                sequence = nextSequence++,
                tick = CurrentTick(),
                craftId = craftId,
                action = action ?? "",
                message = message ?? "",
                trigger = trigger ?? "",
                stateAfter = stateAfter
            });
            while (history.Count > MaxHistory) history.RemoveAt(0);
        }
    }
}
