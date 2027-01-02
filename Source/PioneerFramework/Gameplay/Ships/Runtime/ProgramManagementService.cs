using System;
using System.Collections.Generic;
using System.Globalization;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>ProgramManagementEvent 的 Scribe 适配（字段在 Core/ProgramManagementCore.cs）。</summary>
    public sealed partial class ProgramManagementEvent : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref sequence, "sequence", 0);
            Scribe_Values.Look(ref tick, "tick", -1);
            Scribe_Values.Look(ref kind, "kind", "");
            Scribe_Values.Look(ref sectionId, "sectionId", "");
            Scribe_Values.Look(ref source, "source", "");
            Scribe_Values.Look(ref anomaly, "anomaly", false);
            Scribe_Values.Look(ref resolved, "resolved", false);
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref itemId, "itemId", "");
            Scribe_Values.Look(ref message, "message", "");
            Scribe_Values.Look(ref detail, "detail", "");
            kind ??= "";
            sectionId ??= "";
            source ??= "";
            itemId ??= "";
            message ??= "";
            detail ??= "";
        }
    }

    /// <summary>贡献者收集快照时的只读上下文。</summary>
    public sealed class ProgramManagementContext
    {
        public int tick = -1;
        public ProgramManagementService? service;
        public IReadOnlyList<CraftRecord> crafts = Array.Empty<CraftRecord>();
        public IReadOnlyList<CraftDesign> designs = Array.Empty<CraftDesign>();
    }

    /// <summary>
    /// 统一管理贡献者扩展点（阶段二 §4）：其它模块/子模组可注册，向同一快照贡献
    /// 章节（section）、全局指标（metrics）、指令（commands）、事件（events）与独立内容（content）。
    /// 服务隔离异常并记为异常；贡献者可以只为现有对象增加指标/指令/事件，也可以提供独立管理内容。
    /// </summary>
    public interface IProgramManagementContributor
    {
        string Id { get; }
        string Label { get; }
        /// <summary>收集本次快照内容；抛异常会被服务隔离并记异常，不影响其它贡献者。</summary>
        ProgramManagementContribution Contribute(ProgramManagementContext context);
        /// <summary>执行本贡献者贡献的指令；默认不处理（返回失败，不伪报成功）。</summary>
        ProgramManagementCommandResult Execute(ProgramManagementCommand command)
            => ProgramManagementCommandResult.Fail(command?.id ?? "", command?.targetId ?? "", "not-handled", "贡献者未处理该指令。");
    }

    /// <summary>统一管理贡献者静态注册表（子模组/测试用）。统一 Register*/Unregister*/Clear*。</summary>
    public static class ProgramManagementContributorRegistry
    {
        private static readonly List<IProgramManagementContributor> contributors = new();

        public static IReadOnlyList<IProgramManagementContributor> Contributors => contributors;

        public static bool Register(IProgramManagementContributor contributor)
        {
            if (contributor == null) return false;
            if (contributors.Contains(contributor)) return false;
            string id = SafeId(contributor);
            if (!string.IsNullOrWhiteSpace(id) && Find(id) != null) return false;
            contributors.Add(contributor);
            return true;
        }

        public static bool Unregister(IProgramManagementContributor contributor)
            => contributor != null && contributors.Remove(contributor);

        public static bool Unregister(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            for (int i = 0; i < contributors.Count; i++)
            {
                if (string.Equals(SafeId(contributors[i]), id, StringComparison.Ordinal))
                {
                    contributors.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public static IProgramManagementContributor? Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            for (int i = 0; i < contributors.Count; i++)
                if (string.Equals(SafeId(contributors[i]), id, StringComparison.Ordinal)) return contributors[i];
            return null;
        }

        /// <summary>清空全部贡献者（仅测试/重载/子模组卸载用）。</summary>
        public static void Clear() => contributors.Clear();

        internal static string SafeId(IProgramManagementContributor contributor)
        {
            if (contributor == null) return "";
            try { return contributor.Id ?? ""; }
            catch { return "contributor:" + contributor.GetType().Name; }
        }
    }

    /// <summary>
    /// 统一管理运行时入口（阶段二 §4「航天计划管理与子模组扩展」；验收 S07/S08 的管理查询）。
    /// · 统一快照/查询：航天器资产、设计方案、设施、生产、发射、任务、维修回收、异常、历史；
    ///   内置采集只用现有数据（CraftRegistry/CraftDesignStore/CraftCapabilityService/CraftControlService/
    ///   CraftPresenceService/GroundCraftService/ShipyardManager），不硬依赖未完成模块；任务/回收等由贡献者补充。
    /// · 追溯：ProgramManagementTrace 从航天器出发列出关联条目（任务/订单/设施/发射…）、受阻原因、异常与历史。
    /// · 指令：内置指令直接调用 CraftControlService/CraftPresenceService（用同一能力检查与操作，不复制规则）；
    ///   贡献者指令交由贡献者 Execute（异常隔离并记异常）。指令不可用必须给出可读原因；执行前重建快照复核。
    /// · 贡献者注册/注销/只读列表见 ProgramManagementContributorRegistry；贡献者异常隔离并持久化记为异常。
    /// · 事件（异常/历史）持久化（Scribe，有界）；只定职责，不规定界面布局（UI 见 UI/Window_ProgramManagement.cs）。
    /// </summary>
    public sealed class ProgramManagementService : GameComponent
    {
        public const int MaxEvents = 512;
        public const string BuiltInContributor = "builtin";

        private List<ProgramManagementEvent> events = new();
        private int nextSequence = 1;
        // 贡献者失败签名（不持久化）：相同失败不重复写入异常事件，避免每次构建快照都刷屏。
        private readonly Dictionary<string, string> contributorFailureSignatures = new(StringComparer.Ordinal);

        public ProgramManagementService(Game game) { }

        public static ProgramManagementService? Instance => Current.Game?.GetComponent<ProgramManagementService>();

        public static ProgramManagementService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("ProgramManagementService requires Current.Game.");
            ProgramManagementService? service = game.GetComponent<ProgramManagementService>();
            if (service == null)
            {
                service = new ProgramManagementService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<ProgramManagementEvent> PersistedEvents => events;

        // ── 持久化 ───────────────────────────────────────────────────────

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref events, "programManagementEvents", LookMode.Deep);
            Scribe_Values.Look(ref nextSequence, "programManagementNextSequence", 1);
            events ??= new List<ProgramManagementEvent>();
            events.RemoveAll(e => e == null);
            int max = 0;
            for (int i = 0; i < events.Count; i++)
                if (events[i].sequence > max) max = events[i].sequence;
            nextSequence = Math.Max(1, Math.Max(nextSequence, max + 1));
            contributorFailureSignatures.Clear();
        }

        public override void StartedNewGame()
        {
            events.Clear();
            nextSequence = 1;
            contributorFailureSignatures.Clear();
        }

        // ── 事件/异常记录（公开给其它模块；持久化）────────────────────────

        /// <summary>记录一条事件（历史或异常）；返回持久化的事件对象。异常不等于失败，但会进入异常章节与追溯。</summary>
        public ProgramManagementEvent RecordEvent(string kind, string message, bool anomaly, int craftId = -1,
            string detail = "", string source = BuiltInContributor)
        {
            var e = new ProgramManagementEvent
            {
                sequence = nextSequence++,
                tick = CurrentTick(),
                kind = kind ?? "",
                sectionId = anomaly ? ProgramManagementSections.Anomalies : ProgramManagementSections.History,
                source = string.IsNullOrWhiteSpace(source) ? BuiltInContributor : source!,
                anomaly = anomaly,
                craftId = craftId,
                message = message ?? "",
                detail = detail ?? ""
            };
            events.Add(e);
            while (events.Count > MaxEvents) events.RemoveAt(0);
            return e;
        }

        public ProgramManagementEvent RecordAnomaly(string kind, string message, int craftId = -1, string detail = "", string source = BuiltInContributor)
            => RecordEvent(kind, message, true, craftId, detail, source);

        public ProgramManagementEvent RecordHistory(string kind, string message, int craftId = -1, string detail = "", string source = BuiltInContributor)
            => RecordEvent(kind, message, false, craftId, detail, source);

        // ── 快照/查询/追溯 ───────────────────────────────────────────────

        /// <summary>构建当前统一管理快照（只读；贡献者异常隔离并记异常）。</summary>
        public ProgramManagementSnapshot BuildSnapshot()
        {
            var snapshot = new ProgramManagementSnapshot { tick = CurrentTick() };
            List<string> notes = snapshot.notes;
            var sections = new Dictionary<string, ProgramManagementSection>(StringComparer.Ordinal);
            for (int i = 0; i < ProgramManagementSections.BuiltInOrder.Length; i++)
            {
                string id = ProgramManagementSections.BuiltInOrder[i];
                var section = new ProgramManagementSection
                {
                    id = id,
                    title = ProgramManagementSections.TitleOf(id),
                    source = BuiltInContributor
                };
                snapshot.sections.Add(section);
                sections[id] = section;
            }

            CraftRegistry? registry = CraftRegistry.Instance;
            CraftDesignStore? designStore = CraftDesignStore.Instance;
            CraftControlService? control = CraftControlService.Instance;
            CraftPresenceService? presence = CraftPresenceService.Instance;

            CollectCraftSection(snapshot, sections[ProgramManagementSections.Craft], registry, control, presence, notes);
            CollectDesignSection(designStore, sections[ProgramManagementSections.Designs], notes);
            CollectGroundAndShipyardSections(snapshot, sections, notes);

            // 其它服务已记录的历史（控制联系状态/存在状态变更）转为事件，供历史章节与追溯使用。
            int externalOffset = 0;
            try
            {
                if (control != null)
                {
                    IReadOnlyList<CraftControlEvent> history = control.History;
                    for (int i = 0; i < history.Count; i++)
                    {
                        CraftControlEvent h = history[i];
                        if (h == null) continue;
                        snapshot.events.Add(new ProgramManagementEvent
                        {
                            sequence = 1000000 + externalOffset++,
                            tick = h.tick,
                            kind = "control:" + (h.kind ?? ""),
                            sectionId = ProgramManagementSections.History,
                            source = "control",
                            anomaly = false,
                            craftId = h.craftId,
                            message = h.message ?? ""
                        });
                    }
                }
                if (presence != null)
                {
                    IReadOnlyList<CraftPresenceEvent> history = presence.History;
                    for (int i = 0; i < history.Count; i++)
                    {
                        CraftPresenceEvent h = history[i];
                        if (h == null) continue;
                        bool anomaly = string.Equals(h.action, "cleanup-failed", StringComparison.Ordinal);
                        snapshot.events.Add(new ProgramManagementEvent
                        {
                            sequence = 2000000 + externalOffset++,
                            tick = h.tick,
                            kind = "presence:" + (h.action ?? ""),
                            sectionId = anomaly ? ProgramManagementSections.Anomalies : ProgramManagementSections.History,
                            source = "presence",
                            anomaly = anomaly,
                            craftId = h.craftId,
                            message = h.message ?? "",
                            detail = h.trigger ?? ""
                        });
                    }
                }
            }
            catch (Exception e)
            {
                notes.Add("读取控制/存在历史失败，已隔离：" + e.Message);
            }

            snapshot.events.AddRange(events);

            // 贡献者：章节/指标/指令/事件/内容。
            var contributorMetrics = new List<ProgramMetric>();
            var contributorEventOffset = 0;
            IReadOnlyList<IProgramManagementContributor> contributors = ProgramManagementContributorRegistry.Contributors;
            for (int c = 0; c < contributors.Count; c++)
            {
                IProgramManagementContributor contributor = contributors[c];
                string contributorId = ProgramManagementContributorRegistry.SafeId(contributor);
                if (string.IsNullOrWhiteSpace(contributorId)) contributorId = "contributor:" + contributor.GetType().Name;
                snapshot.contributorIds.Add(contributorId);
                ProgramManagementContribution? contribution;
                try
                {
                    contribution = contributor.Contribute(new ProgramManagementContext
                    {
                        tick = snapshot.tick,
                        service = this,
                        crafts = registry?.Crafts ?? Array.Empty<CraftRecord>(),
                        designs = designStore?.AllDesigns ?? Array.Empty<CraftDesign>()
                    });
                }
                catch (Exception e)
                {
                    snapshot.failedContributorIds.Add(contributorId);
                    string failureMessage = $"贡献者 `{contributorId}` 异常，已隔离：{e.Message}";
                    notes.Add(failureMessage);
                    string signature = e.GetType().Name + "|" + e.Message;
                    if (!contributorFailureSignatures.TryGetValue(contributorId, out string? last) || last != signature)
                    {
                        contributorFailureSignatures[contributorId] = signature;
                        snapshot.events.Add(RecordEvent("contributor-failure", failureMessage, true, -1, e.GetType().Name, contributorId));
                    }
                    // 同签名失败已持久化过：已有异常事件随 snapshot.events 进入本快照，不重复写入。
                    continue;
                }
                if (contributorFailureSignatures.Remove(contributorId))
                {
                    snapshot.events.Add(RecordEvent("contributor-recovered", $"贡献者 `{contributorId}` 已恢复正常。", false, -1, "", contributorId));
                }
                if (contribution == null)
                {
                    notes.Add($"贡献者 `{contributorId}` 未返回内容（已跳过）。");
                    continue;
                }
                MergeContribution(contribution, contributorId, snapshot, sections, contributorMetrics,
                    ref contributorEventOffset, notes);
            }

            // 异常/历史章节条目（与 events 同源）。
            ProgramManagementSection anomaliesSection = sections[ProgramManagementSections.Anomalies];
            ProgramManagementSection historySection = sections[ProgramManagementSections.History];
            for (int i = 0; i < snapshot.events.Count; i++)
            {
                ProgramManagementEvent e = snapshot.events[i];
                if (e == null) continue;
                if (e.anomaly) anomaliesSection.items.Add(ProgramManagementRules.EventToItem(e, true));
                historySection.items.Add(ProgramManagementRules.EventToItem(e, false));
            }

            // 贡献者指令挂到目标条目（内置指令在采集时已挂好）。
            for (int i = 0; i < snapshot.commands.Count; i++)
            {
                ProgramManagementCommand command = snapshot.commands[i];
                if (command == null || string.IsNullOrEmpty(command.contributorId) || command.contributorId == BuiltInContributor) continue;
                ProgramManagementItem? target = null;
                if (!string.IsNullOrEmpty(command.targetId)) target = snapshot.FindItem(command.targetId);
                if (target == null && command.craftId >= 0) target = snapshot.FindItem("craft:" + command.craftId);
                if (target != null && !target.commands.Contains(command)) target.commands.Add(command);
            }

            if (sections[ProgramManagementSections.Missions].items.Count == 0)
                notes.Add("任务章节暂无条目：由任务模块/子模组注册 IProgramManagementContributor 贡献（本服务不硬依赖未完成任务模块）。");
            if (sections[ProgramManagementSections.Recovery].items.Count == 0)
                notes.Add("维修回收章节暂无内置条目：由回收/复用模块或子模组通过 IProgramManagementContributor 贡献。");

            // 指标：内置概览 + 贡献者指标（冲突时按贡献者命名空间改名，仍冲突则跳过并说明）。
            snapshot.metrics.AddRange(BuildMetrics(snapshot));
            for (int i = 0; i < contributorMetrics.Count; i++)
            {
                ProgramMetric metric = contributorMetrics[i];
                if (metric == null) continue;
                if (string.IsNullOrWhiteSpace(metric.key)) metric.key = "contributor." + metric.source + "." + i;
                string key = metric.key;
                if (FindMetric(snapshot.metrics, key) != null)
                    key = (string.IsNullOrEmpty(metric.source) ? "contributor" : metric.source) + "." + key;
                if (FindMetric(snapshot.metrics, key) != null)
                {
                    notes.Add($"贡献者指标 `{metric.key}` 与已有指标重复，已跳过。");
                    continue;
                }
                metric.key = key;
                snapshot.metrics.Add(metric);
            }

            ProgramManagementRules.SortSnapshot(snapshot);
            return snapshot;
        }

        /// <summary>按查询条件返回条目（内部构建最新快照；不改状态）。</summary>
        public List<ProgramManagementItem> Query(ProgramManagementQuery? query = null)
            => BuildSnapshot().Query(query);

        /// <summary>从航天器追溯关联条目/设施/受阻原因/异常/历史（内部构建最新快照）。</summary>
        public ProgramManagementTrace Trace(int craftId) => BuildSnapshot().Trace(craftId);

        /// <summary>兼容别名：取当前快照。</summary>
        public ProgramManagementSnapshot GetSnapshot() => BuildSnapshot();

        /// <summary>列出当前全部可执行指令（快照中内置 + 贡献者；可用性与原因随快照刷新）。</summary>
        public List<ProgramManagementCommand> ListCommands()
        {
            ProgramManagementSnapshot snapshot = BuildSnapshot();
            return new List<ProgramManagementCommand>(snapshot.commands);
        }

        // ── 指令执行 ─────────────────────────────────────────────────────

        /// <summary>
        /// 执行指令：执行前重建快照并复核可用性；不可用/未找到返回失败与原因（不伪报成功）。
        /// 内置指令走 CraftControlService/CraftPresenceService（同一能力检查与操作）；贡献者指令交给贡献者 Execute（异常隔离并记异常）。
        /// 执行结果写入历史（失败写入失败历史；贡献者异常写异常）。
        /// </summary>
        public ProgramManagementCommandResult ExecuteCommand(string commandId, string targetId = "", int craftId = -1)
        {
            if (string.IsNullOrWhiteSpace(commandId))
                return ProgramManagementCommandResult.Fail("", targetId ?? "", "bad-command", "指令 id 不能为空。");
            ProgramManagementSnapshot snapshot = BuildSnapshot();
            ProgramManagementCommand? command = FindCommand(snapshot, commandId, targetId, craftId);
            if (command == null)
            {
                ProgramManagementCommandResult missing = ProgramManagementCommandResult.Fail(commandId, targetId ?? "", "command-not-found",
                    $"未找到指令 `{commandId}`" + (string.IsNullOrEmpty(targetId) ? "。" : $"（目标 `{targetId}`）。"));
                RecordHistory("command-failed", $"指令 `{commandId}` 未找到：{missing.message}", craftId, targetId ?? "");
                return missing;
            }
            if (!command.available)
            {
                ProgramManagementCommandResult denied = ProgramManagementCommandResult.Fail(command.id, command.targetId, "command-unavailable",
                    $"指令 `{command.id}` 当前不可用：{command.reason}");
                RecordHistory("command-failed", denied.message, command.craftId, command.targetId);
                return denied;
            }

            ProgramManagementCommandResult result;
            bool contributorException = false;
            if (!string.IsNullOrEmpty(command.contributorId) && command.contributorId != BuiltInContributor)
            {
                IProgramManagementContributor? contributor = ProgramManagementContributorRegistry.Find(command.contributorId);
                if (contributor == null)
                {
                    result = ProgramManagementCommandResult.Fail(command.id, command.targetId, "contributor-missing",
                        $"贡献者 `{command.contributorId}` 未注册，无法执行指令 `{command.id}`。");
                }
                else
                {
                    try
                    {
                        result = contributor.Execute(command) ?? ProgramManagementCommandResult.Fail(command.id, command.targetId, "no-result", "贡献者未返回执行结果。");
                    }
                    catch (Exception e)
                    {
                        contributorException = true;
                        result = ProgramManagementCommandResult.Fail(command.id, command.targetId, "contributor-exception",
                            $"贡献者 `{command.contributorId}` 执行异常，已隔离：{e.Message}");
                    }
                }
            }
            else
            {
                result = ExecuteBuiltInCommand(command);
            }
            if (string.IsNullOrEmpty(result.commandId)) result.commandId = command.id;
            if (string.IsNullOrEmpty(result.targetId)) result.targetId = command.targetId;

            if (contributorException)
            {
                RecordAnomaly("contributor-command-failure", $"指令 `{command.id}` 执行异常（贡献者 `{command.contributorId}`，已隔离）：{result.message}",
                    command.craftId, command.targetId, command.contributorId);
            }
            else if (result.success)
            {
                RecordHistory("command", $"指令 `{command.id}` 执行成功：{result.message}", command.craftId, command.targetId, command.contributorId);
            }
            else
            {
                RecordHistory("command-failed", $"指令 `{command.id}` 执行失败（{result.code}）：{result.message}", command.craftId, command.targetId, command.contributorId);
            }
            return result;
        }

        private ProgramManagementCommand? FindCommand(ProgramManagementSnapshot snapshot, string commandId, string targetId, int craftId)
        {
            ProgramManagementCommand? fallback = null;
            for (int i = 0; i < snapshot.commands.Count; i++)
            {
                ProgramManagementCommand c = snapshot.commands[i];
                if (c == null || !string.Equals(c.id, commandId, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(targetId) && !string.Equals(c.targetId, targetId, StringComparison.Ordinal)) continue;
                if (craftId >= 0 && c.craftId != craftId) continue;
                if (!string.IsNullOrEmpty(targetId) || craftId >= 0) return c;
                if (fallback == null) fallback = c;
            }
            return fallback;
        }

        private ProgramManagementCommandResult ExecuteBuiltInCommand(ProgramManagementCommand command)
        {
            string id = command.id;
            int craftId = command.craftId;
            CraftControlService? control = CraftControlService.Instance;
            CraftPresenceService? presence = CraftPresenceService.Instance;
            switch (id)
            {
                case ProgramManagementCommands.SetInContact:
                {
                    control ??= CraftControlService.Require();
                    CraftControlResult r = control.SetContactState(craftId, CraftContactState.InContact, "由统一管理指令设置");
                    return r.success
                        ? ProgramManagementCommandResult.Ok(id, command.targetId, r.message, r.code)
                        : ProgramManagementCommandResult.Fail(id, command.targetId, r.code, r.message);
                }
                case ProgramManagementCommands.SetLost:
                {
                    control ??= CraftControlService.Require();
                    CraftControlResult r = control.SetContactState(craftId, CraftContactState.Lost, "由统一管理指令设置");
                    return r.success
                        ? ProgramManagementCommandResult.Ok(id, command.targetId, r.message, r.code)
                        : ProgramManagementCommandResult.Fail(id, command.targetId, r.code, r.message);
                }
                case ProgramManagementCommands.CheckRemote:
                {
                    control ??= CraftControlService.Require();
                    CraftControlDecision decision = control.GetAuthority(craftId).remoteCommand;
                    return decision.allowed
                        ? ProgramManagementCommandResult.Ok(id, command.targetId, "远程指令权限检查通过：" + decision.summary, "remote-allowed")
                        : ProgramManagementCommandResult.Fail(id, command.targetId, "remote-denied", "远程指令权限检查未通过：" + decision.summary);
                }
                case ProgramManagementCommands.SetManagedOff:
                case ProgramManagementCommands.SetManagedOn:
                {
                    presence ??= CraftPresenceService.Require();
                    bool managed = id == ProgramManagementCommands.SetManagedOn;
                    CraftPresenceResult r = presence.SetManaged(craftId, managed);
                    return r.success
                        ? ProgramManagementCommandResult.Ok(id, command.targetId, r.message, r.code)
                        : ProgramManagementCommandResult.Fail(id, command.targetId, r.code, r.message);
                }
                case ProgramManagementCommands.ApplyPresenceSimplify:
                case ProgramManagementCommands.ApplyPresenceCleanup:
                case ProgramManagementCommands.ApplyPresenceAll:
                {
                    presence ??= CraftPresenceService.Require();
                    CraftPresenceApplyOptions options = id == ProgramManagementCommands.ApplyPresenceSimplify
                        ? CraftPresenceApplyOptions.Simplify
                        : id == ProgramManagementCommands.ApplyPresenceCleanup
                            ? CraftPresenceApplyOptions.Cleanup
                            : CraftPresenceApplyOptions.All;
                    CraftPresenceApplyReport report = presence.ApplyPolicies(options, "统一管理指令");
                    string message = report.Describe();
                    if (report.failed > 0)
                    {
                        var failed = new List<string>();
                        for (int i = 0; i < report.entries.Count; i++)
                        {
                            CraftPresenceApplyEntry entry = report.entries[i];
                            if (entry != null && !entry.success) failed.Add($"#{entry.craftId}：{entry.reason}");
                        }
                        return ProgramManagementCommandResult.Fail(id, command.targetId, "presence-failed",
                            message + " 失败明细：" + string.Join("；", failed));
                    }
                    return ProgramManagementCommandResult.Ok(id, command.targetId, message, "presence-applied");
                }
                default:
                    return ProgramManagementCommandResult.Fail(id, command.targetId, "unsupported-builtin",
                        $"未知内置指令 `{id}`（没有对应实现，未执行任何操作）。");
            }
        }

        // ── 内置采集 ─────────────────────────────────────────────────────

        private static void CollectCraftSection(ProgramManagementSnapshot snapshot, ProgramManagementSection section,
            CraftRegistry? registry, CraftControlService? control, CraftPresenceService? presence, List<string> notes)
        {
            if (registry == null)
            {
                notes.Add("CraftRegistry 不可用：航天器资产章节为空。");
                return;
            }
            IReadOnlyList<CraftRecord> crafts = registry.Crafts;
            for (int i = 0; i < crafts.Count; i++)
            {
                CraftRecord craft = crafts[i];
                if (craft == null) continue;
                try
                {
                    CraftCapabilityReport report = CraftCapabilityService.Evaluate(craft);
                    CraftContactState contact = control?.GetContactState(craft.craftId) ?? CraftContactState.Unknown;
                    CraftPresenceRecord? record = presence?.GetRecord(craft.craftId);
                    CraftPresencePlan? plan = presence != null ? presence.Evaluate(craft.craftId) : null;
                    CraftPresenceState presenceState = record?.state ?? CraftPresenceState.Present;
                    bool managed = record?.managed ?? true;
                    bool preserved = plan?.preserved ?? (record?.preserved ?? false);
                    bool recoverable = plan?.recoverable ?? (record?.recoverable ?? false);
                    bool trackable = plan?.trackable ?? true;
                    string category = record?.category ?? "";
                    bool contactLost = contact == CraftContactState.Lost;

                    var craftRef = new ProgramManagementCraftRef
                    {
                        craftId = craft.craftId,
                        name = craft.name ?? "",
                        kind = craft.kind,
                        state = craft.state,
                        mapId = craft.mapId,
                        designId = craft.designId ?? "",
                        isBaseCraft = craft.isBaseCraft,
                        factionId = craft.factionId,
                        capabilities = report.capabilities,
                        capabilityDescription = report.Describe(),
                        contact = contact,
                        presenceState = presenceState,
                        category = category,
                        managed = managed,
                        preserved = preserved,
                        recoverable = recoverable,
                        trackable = trackable,
                        installedPartCount = craft.installedParts?.Count ?? 0,
                        shipyardId = craft.shipyardId >= 0 ? craft.shipyardId.ToString(CultureInfo.InvariantCulture) : ""
                    };
                    snapshot.crafts.Add(craftRef);

                    string itemId = "craft:" + craft.craftId;
                    var item = new ProgramManagementItem
                    {
                        id = itemId,
                        sectionId = ProgramManagementSections.Craft,
                        kind = "craft",
                        label = craft.name ?? "",
                        status = craft.state.ToString(),
                        summary = $"{KindLabel(craft.kind)} · {craft.state} · 图{craft.mapId} · 联系{ContactShort(contact)} · 存在{PresenceShort(presenceState)} · {(managed ? "日常管理" : "停止管理")}",
                        craftId = craft.craftId,
                        mapId = craft.mapId,
                        designId = craft.designId ?? "",
                        problem = contactLost || presenceState == CraftPresenceState.Simplified,
                        source = BuiltInContributor
                    };
                    item.SetField("kind", KindLabel(craft.kind));
                    item.SetField("state", craft.state.ToString());
                    item.SetField("mapId", craft.mapId.ToString(CultureInfo.InvariantCulture));
                    item.SetField("designId", craft.designId ?? "");
                    item.SetField("isBaseCraft", craft.isBaseCraft ? "是" : "否");
                    item.SetField("factionId", craft.factionId.ToString(CultureInfo.InvariantCulture));
                    item.SetField("contact", CraftControlRules.DescribeContact(contact));
                    item.SetField("managed", managed ? "是" : "否");
                    item.SetField("presence", CraftPresenceRules.DescribeState(presenceState));
                    item.SetField("preserved", preserved ? "是" : "否");
                    item.SetField("recoverable", recoverable ? "是" : "否");
                    item.SetField("trackable", trackable ? "是" : "否");
                    item.SetField("category", CraftPresenceCategories.Describe(category));
                    item.SetField("capabilities", report.Describe());
                    item.SetField("installedParts", craftRef.installedPartCount.ToString(CultureInfo.InvariantCulture));
                    item.SetField("shipyardId", craftRef.shipyardId);
                    if (!string.IsNullOrEmpty(category)) item.tags.Add(category!);
                    if (contactLost) item.tags.Add("失联"); else if (contact == CraftContactState.InContact) item.tags.Add("在联");
                    if (!managed) item.tags.Add("停止管理");
                    if (preserved) item.tags.Add("保留");
                    if (recoverable) item.tags.Add("可回收");
                    if (presenceState == CraftPresenceState.Simplified) item.tags.Add("简化");
                    if (presenceState == CraftPresenceState.Cleaned) item.tags.Add("已清理");
                    item.metrics.Add(ProgramMetric.Of("capabilities", "能力数", CountFlags(report.capabilities)));
                    item.metrics.Add(ProgramMetric.Of("installedParts", "已装部件", craftRef.installedPartCount));

                    CraftControlAuthority? authority = null;
                    if (control != null)
                    {
                        try { authority = control.GetAuthority(craft, CraftControlPhase.General); }
                        catch (Exception e) { notes.Add($"航天器 #{craft.craftId} 控制判权失败，已隔离：{e.Message}"); }
                    }

                    // 内置指令：直接调用 CraftControlService/CraftPresenceService（同一能力检查，不复制规则）。
                    ProgramManagementCommand setInContact = MakeBuiltInCommand(ProgramManagementCommands.SetInContact,
                        "标记为在联", "将联系状态设为 InContact（只改联系状态，不改变归属/管理/存在）。", itemId, craft.craftId,
                        contact != CraftContactState.InContact, contact == CraftContactState.InContact ? "当前已是在联状态（InContact）。" : "");
                    ProgramManagementCommand setLost = MakeBuiltInCommand(ProgramManagementCommands.SetLost,
                        "标记为失联", "将联系状态设为 Lost（只改联系状态，不删除/不停用航天器，本地操作不受影响）。", itemId, craft.craftId,
                        contact != CraftContactState.Lost, contact == CraftContactState.Lost ? "当前已是失联状态（Lost）。" : "");
                    ProgramManagementCommand checkRemote = authority != null
                        ? MakeBuiltInCommand(ProgramManagementCommands.CheckRemote, "检查远程指令权限",
                            "用 CraftControlService 同一判权检查远程指令（不实际下发指令）。", itemId, craft.craftId,
                            authority.remoteCommand.allowed, authority.remoteCommand.summary)
                        : MakeBuiltInCommand(ProgramManagementCommands.CheckRemote, "检查远程指令权限",
                            "用 CraftControlService 同一判权检查远程指令（不实际下发指令）。", itemId, craft.craftId, false, "CraftControlService 未初始化。");
                    ProgramManagementCommand managedOff = MakeBuiltInCommand(ProgramManagementCommands.SetManagedOff,
                        "停止日常管理", "仅停止日常管理：不简化、不清理、不销毁实体。", itemId, craft.craftId,
                        managed, managed ? "" : "当前已停止日常管理。");
                    ProgramManagementCommand managedOn = MakeBuiltInCommand(ProgramManagementCommands.SetManagedOn,
                        "恢复日常管理", "恢复日常管理（不改变简化/清理状态）。", itemId, craft.craftId,
                        !managed, managed ? "当前已在日常管理。" : "");
                    item.commands.Add(setInContact);
                    item.commands.Add(setLost);
                    item.commands.Add(checkRemote);
                    item.commands.Add(managedOff);
                    item.commands.Add(managedOn);
                    snapshot.commands.Add(setInContact);
                    snapshot.commands.Add(setLost);
                    snapshot.commands.Add(checkRemote);
                    snapshot.commands.Add(managedOff);
                    snapshot.commands.Add(managedOn);
                    section.items.Add(item);
                }
                catch (Exception e)
                {
                    notes.Add($"采集航天器 #{craft.craftId} 失败，已隔离：{e.Message}");
                }
            }

            // 全局存在策略指令（不针对单个航天器）。
            ProgramManagementCommand applySimplify = MakeBuiltInCommand(ProgramManagementCommands.ApplyPresenceSimplify,
                "应用存在策略：仅简化", "按已注册存在策略简化模拟（实体保留，不清理）。", "", -1, true, "");
            ProgramManagementCommand applyCleanup = MakeBuiltInCommand(ProgramManagementCommands.ApplyPresenceCleanup,
                "应用存在策略：仅清理", "仅清理“明确 eligible + 策略许可 + 非保留/可回收/主图保护”的实体。", "", -1, true, "");
            ProgramManagementCommand applyAll = MakeBuiltInCommand(ProgramManagementCommands.ApplyPresenceAll,
                "应用存在策略：简化+清理", "先按策略处理可清理对象，再简化其余策略建议简化的对象。", "", -1, true, "");
            snapshot.commands.Add(applySimplify);
            snapshot.commands.Add(applyCleanup);
            snapshot.commands.Add(applyAll);
        }

        private static void CollectDesignSection(CraftDesignStore? designStore, ProgramManagementSection section, List<string> notes)
        {
            if (designStore == null)
            {
                notes.Add("CraftDesignStore 不可用：设计方案章节为空。");
                return;
            }
            IReadOnlyList<CraftDesign> designs = designStore.AllDesigns;
            for (int i = 0; i < designs.Count; i++)
            {
                CraftDesign design = designs[i];
                if (design == null) continue;
                try
                {
                    int parts = 0;
                    if (design.parts != null)
                        for (int p = 0; p < design.parts.Count; p++)
                            if (design.parts[p] != null && !design.parts[p].cancelled) parts++;
                    bool hasMap = design.hull?.hasMap == true;
                    var item = new ProgramManagementItem
                    {
                        id = "design:" + (design.designId ?? ""),
                        sectionId = ProgramManagementSections.Designs,
                        kind = "design",
                        label = design.name ?? "",
                        status = design.isCommitted ? "已提交" : "草稿",
                        summary = $"{KindLabel(design.kind)} · 修订{design.revision} · 部件{parts} · 带图{(hasMap ? "是" : "否")} · {(design.isCommitted ? "已提交" : "草稿")}",
                        designId = design.designId ?? "",
                        source = BuiltInContributor
                    };
                    item.SetField("kind", KindLabel(design.kind));
                    item.SetField("revision", design.revision.ToString(CultureInfo.InvariantCulture));
                    item.SetField("parts", parts.ToString(CultureInfo.InvariantCulture));
                    item.SetField("hasMap", hasMap ? "是" : "否");
                    item.SetField("mapWidth", (design.hull?.mapWidth ?? 0).ToString(CultureInfo.InvariantCulture));
                    item.SetField("mapHeight", (design.hull?.mapHeight ?? 0).ToString(CultureInfo.InvariantCulture));
                    item.metrics.Add(ProgramMetric.Of("parts", "部件数", parts));
                    section.items.Add(item);
                }
                catch (Exception e)
                {
                    notes.Add($"采集设计 `{design.designId}` 失败，已隔离：{e.Message}");
                }
            }
        }

        private static void CollectGroundAndShipyardSections(ProgramManagementSnapshot snapshot,
            Dictionary<string, ProgramManagementSection> sections, List<string> notes)
        {
            ProgramManagementSection facilitySection = sections[ProgramManagementSections.Facilities];
            ProgramManagementSection productionSection = sections[ProgramManagementSections.Production];
            ProgramManagementSection launchSection = sections[ProgramManagementSections.Launch];

            List<Map> maps = SafeMaps(notes);

            // ── 地表装配设施/订单/发射结果（现有阶段一数据；无服务时静默跳过）──
            GroundCraftService? ground = GroundCraftService.Instance;
            if (ground != null)
            {
                try
                {
                    for (int m = 0; m < maps.Count; m++)
                    {
                        Map map = maps[m];
                        try
                        {
                            List<CompGroundCraftFacility> comps = ground.GetFacilitiesOnMap(map);
                            for (int f = 0; f < comps.Count; f++)
                            {
                                CompGroundCraftFacility comp = comps[f];
                                if (comp == null) continue;
                                GroundFacilityInfo info = comp.DescribeFacility();
                                facilitySection.items.Add(BuildFacilityItem(info, comp.Label));
                            }
                        }
                        catch (Exception e)
                        {
                            notes.Add($"采集地图 {map?.uniqueID} 地表设施失败，已隔离：{e.Message}");
                        }
                    }
                }
                catch (Exception e)
                {
                    notes.Add("采集地表设施失败，已隔离：" + e.Message);
                }

                try
                {
                    IReadOnlyList<GroundCraftOrder> orders = ground.Orders;
                    for (int i = 0; i < orders.Count; i++)
                    {
                        GroundCraftOrder order = orders[i];
                        if (order == null) continue;
                        productionSection.items.Add(BuildGroundOrderItem(order));
                    }
                }
                catch (Exception e)
                {
                    notes.Add("采集地表订单失败，已隔离：" + e.Message);
                }

                try
                {
                    List<GroundLaunchResult> results = ground.State?.launchResults;
                    if (results != null)
                    {
                        for (int i = 0; i < results.Count; i++)
                        {
                            GroundLaunchResult result = results[i];
                            if (result == null) continue;
                            launchSection.items.Add(BuildLaunchItem(result));
                        }
                    }
                }
                catch (Exception e)
                {
                    notes.Add("采集发射结果失败，已隔离：" + e.Message);
                }
            }

            // ── 船坞/订单（现有阶段一数据；无服务时静默跳过）──
            ShipyardManager? shipyards = ShipyardManager.Instance;
            if (shipyards != null)
            {
                for (int m = 0; m < maps.Count; m++)
                {
                    Map map = maps[m];
                    try
                    {
                        List<ShipyardRuntime> runtimes = shipyards.GetOnMap(map);
                        for (int s = 0; s < runtimes.Count; s++)
                        {
                            ShipyardRuntime rt = runtimes[s];
                            if (rt == null) continue;
                            facilitySection.items.Add(BuildShipyardItem(rt));
                            if (rt.order != null) productionSection.items.Add(BuildShipyardOrderItem(rt));
                        }
                    }
                    catch (Exception e)
                    {
                        notes.Add($"采集地图 {map?.uniqueID} 船坞失败，已隔离：{e.Message}");
                    }
                }
            }
        }

        private static ProgramManagementItem BuildFacilityItem(GroundFacilityInfo info, string label)
        {
            int facilityId = info?.facilityId ?? -1;
            var item = new ProgramManagementItem
            {
                id = "facility:" + facilityId,
                sectionId = ProgramManagementSections.Facilities,
                kind = "facility",
                label = string.IsNullOrWhiteSpace(label) ? $"地表设施 #{facilityId}" : label,
                status = info == null ? "未知" : (info.operational ? "运行中" : "停用"),
                summary = info == null ? "" : $"{RoleLabel(info.role)} · 地图{info.mapId} · ({info.cellX},{info.cellZ}) · {(info.operational ? "运行中" : "停用")}",
                facilityId = facilityId,
                mapId = info?.mapId ?? -1,
                problem = info != null && !info.operational,
                source = BuiltInContributor
            };
            if (info != null)
            {
                item.SetField("role", RoleLabel(info.role));
                item.SetField("operational", info.operational ? "是" : "否");
                item.SetField("workPerSecond", info.workPerSecond.ToString("0.##", CultureInfo.InvariantCulture));
                item.SetField("ticksPerCell", info.ticksPerCell.ToString(CultureInfo.InvariantCulture));
                item.SetField("autoAssemble", info.autoAssemble ? "是" : "否");
                item.metrics.Add(ProgramMetric.Of("workPerSecond", "制造速率", info.workPerSecond, "/秒"));
                item.tags.Add(RoleLabel(info.role));
            }
            item.AddRelated("facility:" + facilityId);
            return item;
        }

        private static ProgramManagementItem BuildGroundOrderItem(GroundCraftOrder order)
        {
            int facilityId = order.launchPadFacilityId >= 0 ? order.launchPadFacilityId
                : order.assemblyFacilityId >= 0 ? order.assemblyFacilityId : order.foundryFacilityId;
            string blockedReason = "";
            if (!string.IsNullOrWhiteSpace(order.failureReason)) blockedReason = order.failureReason;
            else if (!string.IsNullOrWhiteSpace(order.waitingReason)) blockedReason = order.waitingReason;
            bool blocked = !string.IsNullOrEmpty(blockedReason);
            var item = new ProgramManagementItem
            {
                id = "order:ground:" + order.orderId,
                sectionId = ProgramManagementSections.Production,
                kind = "order",
                label = string.IsNullOrWhiteSpace(order.designName) ? $"地表订单 #{order.orderId}" : order.designName,
                status = order.stage.ToString() + (order.paused ? " · 已暂停" : ""),
                summary = $"{RoleLabel(order.role)} · {order.stage} · 工时 {order.workDone.ToString("0", CultureInfo.InvariantCulture)}/{order.workRequired.ToString("0", CultureInfo.InvariantCulture)}" + (order.paused ? " · 已暂停" : ""),
                blocked = blocked,
                blockedReason = blockedReason,
                problem = blocked || order.stage == GroundOrderStage.Failed,
                designId = order.designId ?? "",
                facilityId = facilityId,
                source = BuiltInContributor
            };
            item.SetField("role", RoleLabel(order.role));
            item.SetField("stage", order.stage.ToString());
            item.SetField("paused", order.paused ? "是" : "否");
            item.SetField("standalone", order.standalone ? "是" : "否");
            item.SetField("failureTarget", order.failureTarget ?? "");
            item.SetField("waitingReason", order.waitingReason ?? "");
            item.SetField("kitId", order.kitId.ToString(CultureInfo.InvariantCulture));
            item.SetField("launchResultId", order.launchResultId.ToString(CultureInfo.InvariantCulture));
            if (order.foundryFacilityId >= 0) item.relatedFacilityIds.Add(order.foundryFacilityId);
            if (order.assemblyFacilityId >= 0) item.relatedFacilityIds.Add(order.assemblyFacilityId);
            if (order.launchPadFacilityId >= 0) item.relatedFacilityIds.Add(order.launchPadFacilityId);
            if (!string.IsNullOrEmpty(order.designId)) item.AddRelated("design:" + order.designId);
            if (order.launchResultId >= 0) item.AddRelated("launch:" + order.launchResultId);
            item.metrics.Add(ProgramMetric.Of("progress", "完成度", order.WorkProgress01 * 100.0, "%"));
            return item;
        }

        private static ProgramManagementItem BuildLaunchItem(GroundLaunchResult result)
        {
            string blockedReason = "";
            if (result.trigger == GroundLaunchTriggerState.Rejected) blockedReason = string.IsNullOrWhiteSpace(result.triggerReason) ? "发射触发被拒。" : result.triggerReason;
            else if (result.orbit == GroundOrbitState.Failed) blockedReason = string.IsNullOrWhiteSpace(result.orbitEvidence) ? "入轨失败。" : result.orbitEvidence;
            bool blocked = !string.IsNullOrEmpty(blockedReason);
            var item = new ProgramManagementItem
            {
                id = "launch:" + result.resultId,
                sectionId = ProgramManagementSections.Launch,
                kind = "launch",
                label = $"发射结果 #{result.resultId}（订单 #{result.orderId}）",
                status = $"触发:{result.trigger} · 入轨:{result.orbit} · 载荷:{result.payloadOperating}",
                summary = $"订单 #{result.orderId} · 触发 {result.trigger} · 入轨 {result.orbit} · 载荷 {result.payloadOperating}" + (result.designHasMap && !result.mapCarriedToOrbit ? " · 带图但未携图入轨" : ""),
                blocked = blocked,
                blockedReason = blockedReason,
                problem = blocked || result.orbit == GroundOrbitState.Pending || result.payloadOperating == GroundPayloadOperatingState.Unknown,
                facilityId = result.launchPadFacilityId,
                source = BuiltInContributor
            };
            item.SetField("trigger", result.trigger.ToString());
            item.SetField("triggerReason", result.triggerReason ?? "");
            item.SetField("orbit", result.orbit.ToString());
            item.SetField("orbitEvidence", result.orbitEvidence ?? "");
            item.SetField("payloadOperating", result.payloadOperating.ToString());
            item.SetField("payloadEvidence", result.payloadEvidence ?? "");
            item.SetField("designHasMap", result.designHasMap ? "是" : "否");
            item.SetField("mapCarriedToOrbit", result.mapCarriedToOrbit ? "是" : "否");
            item.SetField("mapNote", result.mapNote ?? "");
            item.SetField("notes", result.notes ?? "");
            item.SetField("groupId", result.groupId.ToString(CultureInfo.InvariantCulture));
            item.SetField("entityId", result.entityId.ToString(CultureInfo.InvariantCulture));
            if (result.orderId >= 0) item.AddRelated("order:ground:" + result.orderId);
            if (result.groupId >= 0) item.AddRelated("group:" + result.groupId);
            return item;
        }

        private static ProgramManagementItem BuildShipyardItem(ShipyardRuntime rt)
        {
            ShipyardLayoutData? layout = rt.layout;
            bool started = layout?.isStarted ?? false;
            bool paused = layout?.isPaused ?? false;
            string label = layout != null && !string.IsNullOrWhiteSpace(layout.label) ? layout.label : $"船坞 #{rt.shipyardId}";
            var item = new ProgramManagementItem
            {
                id = "shipyard:" + rt.shipyardId,
                sectionId = ProgramManagementSections.Facilities,
                kind = "shipyard",
                label = label,
                status = started ? (paused ? "已暂停" : "进行中") : "空闲",
                summary = $"地图{rt.mapId} · 设计 {(rt.designId ?? "")} · {(started ? (paused ? "已暂停" : "进行中") : "空闲")}" + (layout != null && layout.craftId >= 0 ? $" · 目标船 #{layout.craftId}" : ""),
                mapId = rt.mapId,
                designId = rt.designId ?? "",
                craftId = layout?.craftId ?? -1,
                problem = started && paused,
                source = BuiltInContributor
            };
            item.SetField("shipyardId", rt.shipyardId.ToString(CultureInfo.InvariantCulture));
            item.SetField("started", started ? "是" : "否");
            item.SetField("paused", paused ? "是" : "否");
            item.SetField("label", label);
            item.AddRelated("shipyard:" + rt.shipyardId);
            if (layout != null && layout.craftId >= 0) item.AddRelated("craft:" + layout.craftId);
            return item;
        }

        private static ProgramManagementItem BuildShipyardOrderItem(ShipyardRuntime rt)
        {
            ShipyardOrder order = rt.order!;
            var hard = new List<string>();
            var soft = new List<string>();
            if (order.failures != null)
            {
                for (int i = 0; i < order.failures.Count; i++)
                {
                    ShipyardFailure failure = order.failures[i];
                    if (failure == null) continue;
                    if (failure.soft) soft.Add(failure.message ?? "");
                    else hard.Add(failure.message ?? "");
                }
            }
            string blockedReason = hard.Count > 0 ? string.Join("；", hard) : (soft.Count > 0 ? string.Join("；", soft) : "");
            bool blocked = !string.IsNullOrEmpty(blockedReason);
            string orderKey = !string.IsNullOrWhiteSpace(order.orderId) ? order.orderId : (rt.shipyardId.ToString(CultureInfo.InvariantCulture) + ":" + order.designId);
            var item = new ProgramManagementItem
            {
                id = "order:shipyard:" + orderKey,
                sectionId = ProgramManagementSections.Production,
                kind = "order",
                label = string.IsNullOrWhiteSpace(order.craftName) ? (string.IsNullOrWhiteSpace(order.designId) ? $"船坞订单 {orderKey}" : order.designId) : order.craftName,
                status = order.status + (order.paused ? " · 已暂停" : "") + (order.started ? "" : " · 未开工"),
                summary = $"船坞 #{rt.shipyardId} · {order.status} · 进度 {order.Progress01 * 100.0:0}%" + (order.paused ? " · 已暂停" : ""),
                blocked = blocked,
                blockedReason = blockedReason,
                problem = blocked || order.status == ShipyardOrderStatus.Blocked,
                craftId = order.craftId,
                mapId = rt.mapId,
                designId = order.designId ?? "",
                source = BuiltInContributor
            };
            item.SetField("orderId", order.orderId ?? "");
            item.SetField("shipyardId", rt.shipyardId.ToString(CultureInfo.InvariantCulture));
            item.SetField("status", order.status.ToString());
            item.SetField("started", order.started ? "是" : "否");
            item.SetField("paused", order.paused ? "是" : "否");
            item.SetField("designRevision", order.designRevision.ToString(CultureInfo.InvariantCulture));
            item.AddRelated("shipyard:" + rt.shipyardId);
            if (order.craftId >= 0)
            {
                if (!item.relatedCraftIds.Contains(order.craftId)) item.relatedCraftIds.Add(order.craftId);
                item.AddRelated("craft:" + order.craftId);
            }
            if (!string.IsNullOrEmpty(order.designId)) item.AddRelated("design:" + order.designId);
            item.metrics.Add(ProgramMetric.Of("progress", "完成度", order.Progress01 * 100.0, "%"));
            return item;
        }

        private static List<ProgramMetric> BuildMetrics(ProgramManagementSnapshot snapshot)
        {
            var metrics = new List<ProgramMetric>();
            int crafts = 0, designs = 0, facilities = 0, production = 0, launches = 0, missions = 0, recoveries = 0;
            int blocked = 0, blockedProduction = 0, problems = 0;
            foreach (ProgramManagementItem item in snapshot.AllItems())
            {
                if (item == null) continue;
                switch (item.sectionId)
                {
                    case ProgramManagementSections.Craft: crafts++; break;
                    case ProgramManagementSections.Designs: designs++; break;
                    case ProgramManagementSections.Facilities: facilities++; break;
                    case ProgramManagementSections.Production: production++; break;
                    case ProgramManagementSections.Launch: launches++; break;
                    case ProgramManagementSections.Missions: missions++; break;
                    case ProgramManagementSections.Recovery: recoveries++; break;
                }
                bool eventItem = item.sectionId == ProgramManagementSections.Anomalies || item.sectionId == ProgramManagementSections.History;
                if (eventItem) continue;
                if (item.blocked) { blocked++; if (item.sectionId == ProgramManagementSections.Production) blockedProduction++; }
                if (item.problem) problems++;
            }
            int anomalies = 0;
            for (int i = 0; i < snapshot.events.Count; i++)
                if (snapshot.events[i] != null && snapshot.events[i].anomaly) anomalies++;
            int lost = 0, cleaned = 0, simplified = 0, unmanaged = 0, preserved = 0, recoverable = 0, trackable = 0;
            for (int i = 0; i < snapshot.crafts.Count; i++)
            {
                ProgramManagementCraftRef c = snapshot.crafts[i];
                if (c == null) continue;
                if (c.contact == CraftContactState.Lost) lost++;
                if (c.presenceState == CraftPresenceState.Cleaned) cleaned++;
                if (c.presenceState == CraftPresenceState.Simplified) simplified++;
                if (!c.managed) unmanaged++;
                if (c.preserved) preserved++;
                if (c.recoverable) recoverable++;
                if (c.trackable) trackable++;
            }
            metrics.Add(ProgramMetric.Of("crafts", "航天器", crafts));
            metrics.Add(ProgramMetric.Of("designs", "设计方案", designs));
            metrics.Add(ProgramMetric.Of("facilities", "设施", facilities));
            metrics.Add(ProgramMetric.Of("production", "生产条目", production));
            metrics.Add(ProgramMetric.Of("launch", "发射记录", launches));
            metrics.Add(ProgramMetric.Of("missions", "任务", missions));
            metrics.Add(ProgramMetric.Of("recovery", "维修回收", recoveries));
            metrics.Add(ProgramMetric.Of("blocked", "受阻条目", blocked));
            metrics.Add(ProgramMetric.Of("blockedProduction", "生产受阻", blockedProduction));
            metrics.Add(ProgramMetric.Of("problems", "需关注条目", problems));
            metrics.Add(ProgramMetric.Of("anomalies", "异常", anomalies));
            metrics.Add(ProgramMetric.Of("contactLost", "失联航天器", lost));
            metrics.Add(ProgramMetric.Of("cleaned", "已清理", cleaned));
            metrics.Add(ProgramMetric.Of("simplified", "简化模拟", simplified));
            metrics.Add(ProgramMetric.Of("unmanaged", "停止日常管理", unmanaged));
            metrics.Add(ProgramMetric.Of("preserved", "保留对象", preserved));
            metrics.Add(ProgramMetric.Of("recoverable", "有回收价值", recoverable));
            metrics.Add(ProgramMetric.Of("trackable", "可追踪航天器", trackable));
            return metrics;
        }

        private static void MergeContribution(ProgramManagementContribution contribution, string contributorId,
            ProgramManagementSnapshot snapshot, Dictionary<string, ProgramManagementSection> sections,
            List<ProgramMetric> contributorMetrics, ref int eventOffset, List<string> notes)
        {
            // 1) 章节/条目：内置章节按 id 合并；自定义章节追加。
            if (contribution.sections != null)
            {
                for (int s = 0; s < contribution.sections.Count; s++)
                {
                    ProgramManagementSection? incoming = contribution.sections[s];
                    if (incoming == null) continue;
                    string sectionId = string.IsNullOrWhiteSpace(incoming.id) ? ProgramManagementSections.Custom : incoming.id!;
                    if (!sections.TryGetValue(sectionId, out ProgramManagementSection? target))
                    {
                        target = new ProgramManagementSection
                        {
                            id = sectionId,
                            title = string.IsNullOrWhiteSpace(incoming.title) ? ProgramManagementSections.TitleOf(sectionId) : incoming.title,
                            description = incoming.description ?? "",
                            source = contributorId
                        };
                        snapshot.sections.Add(target);
                        sections[sectionId] = target;
                    }
                    else if (string.IsNullOrWhiteSpace(target.description) && !string.IsNullOrWhiteSpace(incoming.description))
                    {
                        target.description = incoming.description;
                    }
                    if (incoming.items == null) continue;
                    for (int i = 0; i < incoming.items.Count; i++)
                    {
                        ProgramManagementItem? item = incoming.items[i];
                        if (item == null) continue;
                        if (string.IsNullOrWhiteSpace(item.id))
                            item.id = $"contrib:{contributorId}:{sectionId}:{i}";
                        if (snapshot.FindItem(item.id) != null)
                        {
                            notes.Add($"贡献者 `{contributorId}` 的条目 id `{item.id}` 重复，已跳过（保留先到者）。");
                            continue;
                        }
                        item.sectionId = sectionId;
                        if (string.IsNullOrWhiteSpace(item.source)) item.source = contributorId;
                        if (item.craftId >= 0 && !item.relatedIds.Contains("craft:" + item.craftId))
                            item.relatedIds.Add("craft:" + item.craftId);
                        target.items.Add(item);
                    }
                }
            }

            // 2) 指标（先收集，内置指标算完后再合并，冲突按贡献者命名空间改名）。
            if (contribution.metrics != null)
            {
                for (int i = 0; i < contribution.metrics.Count; i++)
                {
                    ProgramMetric? metric = contribution.metrics[i];
                    if (metric == null) continue;
                    var copy = new ProgramMetric
                    {
                        key = metric.key ?? "",
                        label = metric.label ?? "",
                        value = metric.value,
                        unit = metric.unit ?? "",
                        display = metric.display ?? "",
                        source = contributorId
                    };
                    if (string.IsNullOrEmpty(copy.display))
                        copy.display = copy.value.ToString("0.##", CultureInfo.InvariantCulture) + copy.unit;
                    contributorMetrics.Add(copy);
                }
            }

            // 3) 指令：贡献者指令克隆后带 contributorId 加入；可挂到目标条目。
            if (contribution.commands != null)
            {
                for (int i = 0; i < contribution.commands.Count; i++)
                {
                    ProgramManagementCommand? incoming = contribution.commands[i];
                    if (incoming == null) continue;
                    if (string.IsNullOrWhiteSpace(incoming.id))
                    {
                        notes.Add($"贡献者 `{contributorId}` 的指令缺少 id，已跳过。");
                        continue;
                    }
                    ProgramManagementCommand command = incoming.Clone();
                    command.contributorId = contributorId;
                    if (!command.available && string.IsNullOrWhiteSpace(command.reason))
                        command.reason = "贡献者标记为不可用（未给出原因）。";
                    snapshot.commands.Add(command);
                }
            }

            // 4) 事件。
            if (contribution.events != null)
            {
                for (int i = 0; i < contribution.events.Count; i++)
                {
                    ProgramManagementEvent? incoming = contribution.events[i];
                    if (incoming == null) continue;
                    var copy = new ProgramManagementEvent
                    {
                        sequence = 3000000 + eventOffset++,
                        tick = incoming.tick < 0 ? snapshot.tick : incoming.tick,
                        kind = incoming.kind ?? "",
                        sectionId = string.IsNullOrEmpty(incoming.sectionId)
                            ? (incoming.anomaly ? ProgramManagementSections.Anomalies : ProgramManagementSections.History)
                            : incoming.sectionId,
                        source = string.IsNullOrWhiteSpace(incoming.source) ? contributorId : incoming.source,
                        anomaly = incoming.anomaly,
                        resolved = incoming.resolved,
                        craftId = incoming.craftId,
                        itemId = incoming.itemId ?? "",
                        message = incoming.message ?? "",
                        detail = incoming.detail ?? ""
                    };
                    snapshot.events.Add(copy);
                }
            }

            // 5) 独立内容。
            if (contribution.content != null)
            {
                for (int i = 0; i < contribution.content.Count; i++)
                {
                    ProgramManagementContent? incoming = contribution.content[i];
                    if (incoming == null) continue;
                    string id = string.IsNullOrWhiteSpace(incoming.id) ? $"content:{contributorId}:{i}" : incoming.id!;
                    var copy = new ProgramManagementContent
                    {
                        id = id,
                        sectionId = incoming.sectionId ?? "",
                        title = incoming.title ?? "",
                        body = incoming.body ?? "",
                        craftId = incoming.craftId,
                        source = contributorId
                    };
                    if (incoming.tags != null) copy.tags.AddRange(incoming.tags);
                    if (incoming.fields != null)
                        foreach (KeyValuePair<string, string> pair in incoming.fields) copy.fields[pair.Key] = pair.Value;
                    snapshot.content.Add(copy);
                }
            }
        }

        // ── 小工具 ───────────────────────────────────────────────────────

        private static ProgramManagementCommand MakeBuiltInCommand(string id, string label, string description,
            string targetId, int craftId, bool available, string reason)
            => new()
            {
                id = id, label = label, description = description, targetId = targetId ?? "", craftId = craftId,
                available = available, reason = reason ?? "", contributorId = BuiltInContributor
            };

        private static List<Map> SafeMaps(List<string> notes)
        {
            var maps = new List<Map>();
            try
            {
                if (Find.Maps != null)
                    for (int i = 0; i < Find.Maps.Count; i++)
                        if (Find.Maps[i] != null) maps.Add(Find.Maps[i]);
            }
            catch (Exception e)
            {
                notes.Add("枚举地图失败（部分设施/订单可能缺失，已隔离）：" + e.Message);
            }
            return maps;
        }

        private static ProgramMetric? FindMetric(List<ProgramMetric> metrics, string key)
        {
            for (int i = 0; i < metrics.Count; i++)
                if (metrics[i] != null && string.Equals(metrics[i].key, key, StringComparison.Ordinal)) return metrics[i];
            return null;
        }

        private static int CountFlags(CraftCapabilities capabilities)
        {
            int count = 0;
            for (int i = 0; i < CraftCapabilityRules.AllFlags.Length; i++)
                if ((capabilities & CraftCapabilityRules.AllFlags[i]) == CraftCapabilityRules.AllFlags[i]) count++;
            return count;
        }

        private static string KindLabel(CraftKind kind) => kind switch
        {
            CraftKind.Station => "空间站",
            CraftKind.LaunchVehicle => "运载器",
            CraftKind.Payload => "载荷",
            CraftKind.RocketStack => "整箭",
            _ => "飞船"
        };

        private static string RoleLabel(GroundCraftRole role) => role switch
        {
            GroundCraftRole.Ship => "飞船",
            GroundCraftRole.LaunchVehicle => "运载器",
            GroundCraftRole.Payload => "载荷",
            GroundCraftRole.RocketStack => "整箭",
            _ => role.ToString()
        };

        private static string RoleLabel(GroundFacilityRole role) => role switch
        {
            GroundFacilityRole.Foundry => "制造设施",
            GroundFacilityRole.FinalAssembly => "总装设施",
            GroundFacilityRole.LaunchPad => "发射台",
            _ => role.ToString()
        };

        private static string ContactShort(CraftContactState state) => state switch
        {
            CraftContactState.InContact => "在联",
            CraftContactState.Lost => "失联",
            _ => "未知"
        };

        private static string PresenceShort(CraftPresenceState state) => state switch
        {
            CraftPresenceState.Simplified => "简化",
            CraftPresenceState.Cleaned => "已清理",
            _ => "存在"
        };

        private static int CurrentTick()
        {
            try { return Find.TickManager?.TicksGame ?? -1; }
            catch { return -1; }
        }
    }
}
