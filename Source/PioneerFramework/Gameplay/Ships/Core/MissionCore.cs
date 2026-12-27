using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 任务实例状态（阶段二 §4「任务编排与运行」，验收 S06）。
    /// · 设计图、飞行程序、任务模板可以提前保存；实际任务实例只能在执行航天器制造完成后创建
    ///   （CraftState 必须为 Ready/Docked/InTransit/Landed；Designing/UnderConstruction/Destroyed/Merged 明确拒绝，
    ///   不把「绑定未完工」写成可延后自动创建）。
    /// · 并行、排队、中断优先级、多船协同（跨船同步/相互等待/联合编排）与自动调度均属「留待另议」：
    ///   本模块不设全局限制、也不做调度；多船协同只保留占位接口（IMissionCoordination）。
    /// 纯核（只依赖 System + Ships/Core 里的纯类型），可被 Pure.Tests 直接链接；Verse/Unity 适配在 Runtime/MissionManager.cs。
    /// </summary>
    public enum MissionStatus
    {
        /// <summary>已创建并绑定实物，尚未开始推进。</summary>
        Pending = 0,
        /// <summary>推进中。</summary>
        Running = 1,
        /// <summary>受阻：能力/触发条件/动作检查/动作报告受阻。只阻塞该实例，条件恢复后再次 Advance 可继续。</summary>
        Blocked = 2,
        /// <summary>玩家/系统暂停；保留暂停前状态与进度，继续后恢复。长期任务可同时标记 retained。</summary>
        Paused = 3,
        /// <summary>全部动作成功完成。</summary>
        Completed = 4,
        /// <summary>动作失败/异常，任务终止（结果与失败原因保留供追溯）。</summary>
        Failed = 5,
        /// <summary>玩家/系统取消，任务终止。</summary>
        Cancelled = 6
    }

    /// <summary>单个动作一次执行的结果类别。</summary>
    public enum MissionActionOutcome
    {
        /// <summary>动作完成，推进到下一个动作。</summary>
        Success = 0,
        /// <summary>动作失败，任务终止（其余任务/实例不受影响）。</summary>
        Failed = 1,
        /// <summary>动作暂时受阻（条件不满足），只阻塞该实例；可再次 Advance 重试。</summary>
        Blocked = 2,
        /// <summary>动作进行中（长时作业/飞行程序/在轨工程等扩展点）；下次 Advance 继续同一动作。</summary>
        InProgress = 3
    }

    /// <summary>任务历史事件类型（供界面/管理/追溯；具体消息在 message 中）。</summary>
    public enum MissionHistoryKind
    {
        Created = 0,
        Started = 1,
        ActionCompleted = 2,
        ActionFailed = 3,
        ActionBlocked = 4,
        ActionInProgress = 5,
        Unblocked = 6,
        Paused = 7,
        Resumed = 8,
        Retained = 9,
        Unretained = 10,
        Cancelled = 11,
        ExecutorReplaced = 12,
        Completed = 13,
        Failed = 14,
        ExceptionDeclared = 15,
        BatchCreated = 16
    }

    /// <summary>模板/实例上的可扩展键值数据（子模组/预设自定义；框架不解释）。</summary>
    public sealed partial class MissionDataEntry
    {
        public string key = "";
        public string value = "";

        public MissionDataEntry() { }
        public MissionDataEntry(string key, string value)
        {
            this.key = key ?? "";
            this.value = value ?? "";
        }

        public MissionDataEntry Clone() => new(key, value);
    }

    /// <summary>
    /// 任务资源台账条目：每艘船的任务实例各自持有独立列表（批量创建时深拷贝，不共享可变状态）。
    /// amount = 当前余额；consumed/produced 为累计消耗/产出（由动作结果中的资源变动记账）。
    /// </summary>
    public sealed partial class MissionResource
    {
        public string key = "";
        public string label = "";
        public string unit = "";
        public double amount;
        public double consumed;
        public double produced;

        public MissionResource Clone() => new()
        {
            key = key ?? "", label = label ?? "", unit = unit ?? "",
            amount = amount, consumed = consumed, produced = produced
        };
    }

    /// <summary>动作返回的资源变动（纯核；由编排器记入该实例自己的资源台账）。</summary>
    public sealed class MissionResourceChange
    {
        public string key = "";
        public string label = "";
        public string unit = "";
        /// <summary>正数 = 产出/补充；负数 = 消耗。</summary>
        public double delta;

        public MissionResourceChange() { }
        public MissionResourceChange(string key, double delta, string label = "", string unit = "")
        {
            this.key = key ?? "";
            this.delta = delta;
            this.label = label ?? "";
            this.unit = unit ?? "";
        }

        public static MissionResourceChange Consume(string key, double amount, string label = "", string unit = "")
            => new(key, -Math.Abs(amount), label, unit);

        public static MissionResourceChange Produce(string key, double amount, string label = "", string unit = "")
            => new(key, Math.Abs(amount), label, unit);
    }

    /// <summary>任务历史条目（带 tick 与动作定位；追加在实例自己的 history 里，批量实例互不共享）。</summary>
    public sealed partial class MissionHistoryEntry
    {
        public int sequence;
        public int tick = -1;
        public MissionHistoryKind kind;
        public string message = "";
        public string actionId = "";
        public int actionIndex = -1;
        public string code = "";
    }

    /// <summary>
    /// 任务模板（可提前保存、导出、分享、由子模组预设提供；普通玩家可用预设，专家可编辑/自编）。
    /// 模板本身不绑定实际航天器；实际任务只能由成品舰创建（见 MissionManager/CreateMission）。
    /// </summary>
    public sealed partial class MissionTemplate
    {
        public string id = "";
        public string name = "";
        public string description = "";

        /// <summary>按顺序执行的动作 id（来自 MissionActionRegistry；可重复）。</summary>
        public List<string> actionIds = new();

        /// <summary>触发条件 id（来自 MissionTriggerRegistry，全部满足才推进；空 = 无额外触发条件）。</summary>
        public List<string> triggerIds = new();

        /// <summary>模板级所需能力（用 CraftCapabilityService 的实际评估结果检查；缺失只阻塞该实例）。</summary>
        public CraftCapabilities requiredCapabilities = CraftCapabilities.None;

        /// <summary>
        /// 模板声明的异常处理动作（预设可含异常处理动作）。框架只保存/展示/在历史中登记，不自动执行；
        /// 统一应急行为边界留待另议，由预设、子模组或玩家决定是否/何时执行。
        /// </summary>
        public List<string> exceptionActionIds = new();

        /// <summary>true = 来自子模组预设在注册表中的只读模板（玩家编辑实际是另存副本）。</summary>
        public bool isPreset;

        /// <summary>来源标识（子模组 id / "player" / "debug" 等，仅展示与追溯）。</summary>
        public string source = "";

        public int revision = 1;

        /// <summary>可选：提前保存的关联设计图 id（可先于实际航天器存在；框架不硬依赖设计模块）。</summary>
        public string designId = "";

        /// <summary>可选：提前保存的关联飞行程序 id（与飞行/在轨工程衔接的扩展点；框架不硬依赖未完成模块）。</summary>
        public string flightProgramId = "";

        public string notes = "";

        /// <summary>可选：任务初始资源（每个实例创建时深拷贝；动作再用资源变动记账）。</summary>
        public List<MissionResource> initialResources = new();

        /// <summary>子模组/预设自定义扩展数据（key/value；框架不解释）。</summary>
        public List<MissionDataEntry> data = new();

        public MissionTemplate Clone()
        {
            var copy = new MissionTemplate
            {
                id = id ?? "",
                name = name ?? "",
                description = description ?? "",
                requiredCapabilities = requiredCapabilities,
                isPreset = isPreset,
                source = source ?? "",
                revision = revision,
                designId = designId ?? "",
                flightProgramId = flightProgramId ?? "",
                notes = notes ?? ""
            };
            if (actionIds != null) for (int i = 0; i < actionIds.Count; i++) if (actionIds[i] != null) copy.actionIds.Add(actionIds[i]);
            if (triggerIds != null) for (int i = 0; i < triggerIds.Count; i++) if (triggerIds[i] != null) copy.triggerIds.Add(triggerIds[i]);
            if (exceptionActionIds != null) for (int i = 0; i < exceptionActionIds.Count; i++) if (exceptionActionIds[i] != null) copy.exceptionActionIds.Add(exceptionActionIds[i]);
            if (initialResources != null) for (int i = 0; i < initialResources.Count; i++) if (initialResources[i] != null) copy.initialResources.Add(initialResources[i].Clone());
            if (data != null) for (int i = 0; i < data.Count; i++) if (data[i] != null) copy.data.Add(data[i].Clone());
            return copy;
        }
    }

    /// <summary>
    /// 实际任务实例（绑定到具体成品航天器；批量下达时每艘船一个独立实例）。
    /// 实例持有模板快照（动作序列/触发条件/能力要求/异常动作/资源均已深拷贝），
    /// 因此模板或其它实例后续修改不会改到这里；进度、资源、结果、历史、暂停/保留均为实例自己的状态。
    /// </summary>
    public sealed partial class MissionRecord
    {
        public const int MaxHistory = 512;

        public string missionId = "";

        // ── 模板快照（创建时拷贝）──────────────────────────────────────────
        public string templateId = "";
        public string templateName = "";
        public int templateRevision;
        public string templateDescription = "";
        public List<string> actionIds = new();
        public List<string> triggerIds = new();
        public CraftCapabilities requiredCapabilities = CraftCapabilities.None;
        public List<string> exceptionActionIds = new();
        public string designId = "";
        public string flightProgramId = "";
        public string notes = "";
        public List<MissionDataEntry> data = new();

        // ── 执行对象（可替换；进度/资源/历史保留）──────────────────────────
        public int craftId = -1;
        public string craftName = "";

        // ── 状态与进度 ────────────────────────────────────────────────────
        public MissionStatus status = MissionStatus.Pending;
        /// <summary>暂停前状态（Resume 时恢复；Blocked 暂停后恢复仍为 Blocked，下次 Advance 重新判定）。</summary>
        public MissionStatus statusBeforePause = MissionStatus.Pending;
        /// <summary>下一个待执行动作下标（= 已完成动作数；InProgress 时保持当前动作）。</summary>
        public int currentActionIndex;
        public int completedActionCount;
        public int totalActions;
        /// <summary>当前动作进行中的进度（0..1；仅 InProgress 有效）。</summary>
        public double currentActionProgress;
        public string currentActionMessage = "";

        // ── 结果与受阻原因 ────────────────────────────────────────────────
        public string blockedReason = "";
        public int blockedCount;
        public int lastBlockedTick = -1;
        public string lastBlockedCode = "";
        public string resultCode = "";
        public string resultMessage = "";
        public bool success;

        // ── 暂停/保留 ────────────────────────────────────────────────────
        public bool retained;

        // ── 追溯 ──────────────────────────────────────────────────────────
        public int createdTick = -1;
        public int startedTick = -1;
        public int finishedTick = -1;
        public int lastAdvanceTick = -1;
        public int advanceCount;
        public List<MissionResource> resources = new();
        public List<MissionHistoryEntry> history = new();
        public int nextHistorySequence = 1;
        public int historyDropped;

        /// <summary>批量追溯标识；同一批次的实例只共享这个 id 字符串（用于查询/展示），不共享任何可变状态。</summary>
        public string batchId = "";
        public bool fromBatch;

        public bool IsTerminal => status == MissionStatus.Completed || status == MissionStatus.Failed || status == MissionStatus.Cancelled;
        public bool IsPaused => status == MissionStatus.Paused;
        public bool IsActive => !IsTerminal;
        public int ProgressDone => Math.Min(Math.Max(0, completedActionCount), Math.Max(0, totalActions));
        public string CurrentActionId => actionIds != null && currentActionIndex >= 0 && currentActionIndex < actionIds.Count ? actionIds[currentActionIndex] ?? "" : "";
        public double ProgressFraction => totalActions <= 0 ? 0.0 : Math.Max(0.0, Math.Min(1.0, (double)ProgressDone / totalActions));

        public MissionResource? FindResource(string key)
        {
            if (resources == null) return null;
            for (int i = 0; i < resources.Count; i++)
                if (resources[i] != null && resources[i].key == key) return resources[i];
            return null;
        }

        public MissionResource EnsureResource(string key, string label = "", string unit = "")
        {
            resources ??= new List<MissionResource>();
            string k = key ?? "";
            MissionResource? existing = FindResource(k);
            if (existing != null)
            {
                if (string.IsNullOrEmpty(existing.label) && !string.IsNullOrEmpty(label)) existing.label = label;
                if (string.IsNullOrEmpty(existing.unit) && !string.IsNullOrEmpty(unit)) existing.unit = unit;
                return existing;
            }
            var created = new MissionResource { key = k, label = label ?? "", unit = unit ?? "" };
            resources.Add(created);
            return created;
        }

        /// <summary>资源记账：正数记 produced，负数记 consumed；只改本实例自己的台账。</summary>
        public MissionResource? ApplyResourceChange(MissionResourceChange? change)
        {
            if (change == null || string.IsNullOrWhiteSpace(change.key)) return null;
            MissionResource resource = EnsureResource(change.key, change.label ?? "", change.unit ?? "");
            resource.amount += change.delta;
            if (change.delta < 0) resource.consumed += -change.delta;
            else if (change.delta > 0) resource.produced += change.delta;
            return resource;
        }

        /// <summary>追加历史条目（序号单调递增；超过 MaxHistory 丢弃最旧条目并记 historyDropped）。</summary>
        public MissionHistoryEntry AddHistory(MissionHistoryKind kind, int tick, string message, string actionId = "", int actionIndex = -1, string code = "")
        {
            history ??= new List<MissionHistoryEntry>();
            if (nextHistorySequence < 1) nextHistorySequence = 1;
            var entry = new MissionHistoryEntry
            {
                sequence = nextHistorySequence++,
                tick = tick,
                kind = kind,
                message = message ?? "",
                actionId = actionId ?? "",
                actionIndex = actionIndex,
                code = code ?? ""
            };
            history.Add(entry);
            if (history.Count > MaxHistory)
            {
                int drop = history.Count - MaxHistory;
                history.RemoveRange(0, drop);
                historyDropped += drop;
            }
            return entry;
        }

        public List<MissionHistoryEntry> RecentHistory(int count)
        {
            var result = new List<MissionHistoryEntry>();
            if (history == null || count <= 0) return result;
            int start = Math.Max(0, history.Count - count);
            for (int i = start; i < history.Count; i++) if (history[i] != null) result.Add(history[i]);
            return result;
        }
    }

    /// <summary>
    /// 执行航天器的只读快照（运行时由 CraftRegistry + CraftCapabilityService 填充；纯核测试直接构造）。
    /// 纯核不做 Verse 调用，因此能力判定基于快照里的 capabilities（运行时必须来自 CraftCapabilityService）。
    /// </summary>
    public sealed class MissionCraftSnapshot
    {
        public int craftId = -1;
        public bool exists;
        public string name = "";
        public CraftKind kind = CraftKind.Ship;
        public CraftState state = CraftState.Designing;
        public CraftCapabilities capabilities = CraftCapabilities.None;
        public int mapId = -1;
        public string designId = "";
        public List<string> notes = new();

        public bool IsOperational => exists && MissionCraftRules.IsReadyState(state);
    }

    /// <summary>绑定/执行对象状态规则（纯核）：哪些 CraftState 算「成品/就绪」，以及明确拒绝原因。</summary>
    public static class MissionCraftRules
    {
        /// <summary>
        /// 成品/就绪状态：Ready（完工就绪）、Docked（已停靠）、InTransit（在途）、Landed（已着陆）都已是制造完成的实物；
        /// Designing / UnderConstruction / Destroyed / Merged 一律不是可执行对象。
        /// </summary>
        public static bool IsReadyState(CraftState state)
        {
            switch (state)
            {
                case CraftState.Ready:
                case CraftState.Docked:
                case CraftState.InTransit:
                case CraftState.Landed:
                    return true;
                default:
                    return false;
            }
        }

        public static string DescribeNotReady(CraftState state, string? name, int craftId)
        {
            string label = string.IsNullOrWhiteSpace(name) ? "未命名航天器" : name!;
            switch (state)
            {
                case CraftState.Designing:
                    return $"航天器「{label}」#{craftId} 仍在设计中（Designing），尚未制造；实际任务只能在执行航天器制造完成后创建，不会延后自动创建。";
                case CraftState.UnderConstruction:
                    return $"航天器「{label}」#{craftId} 尚未完工（UnderConstruction）；实际任务只能在执行航天器制造完成后创建，不会延后自动创建。";
                case CraftState.Destroyed:
                    return $"航天器「{label}」#{craftId} 已销毁（Destroyed），不能作为执行对象。";
                case CraftState.Merged:
                    return $"航天器「{label}」#{craftId} 已永久并入其他航天器（Merged），不再独立存在，不能作为执行对象。";
                default:
                    return $"航天器「{label}」#{craftId} 当前状态为 {state}，不是已完工/就绪的成品，不能作为执行对象。";
            }
        }

        /// <summary>绑定/替换执行对象前的校验：必须真实存在且为成品/就绪状态。</summary>
        public static MissionCheckResult CheckBindable(MissionCraftSnapshot? snapshot)
        {
            if (snapshot == null) return MissionCheckResult.No("缺少航天器信息，无法绑定任务。");
            if (!snapshot.exists) return MissionCheckResult.No($"执行航天器 #{snapshot.craftId} 不存在；实际任务必须绑定真实存在的成品航天器。");
            if (!IsReadyState(snapshot.state)) return MissionCheckResult.No(DescribeNotReady(snapshot.state, snapshot.name, snapshot.craftId));
            return MissionCheckResult.Ok();
        }
    }

    /// <summary>通用“可用/不可用 + 具体原因”结果（触发条件、动作检查、绑定校验共用）。</summary>
    public sealed class MissionCheckResult
    {
        public bool available;
        public string reason = "";

        public static MissionCheckResult Ok(string reason = "") => new() { available = true, reason = reason ?? "" };

        public static MissionCheckResult No(string reason) => new()
        {
            available = false,
            reason = string.IsNullOrWhiteSpace(reason) ? "当前条件不满足。" : reason.Trim()
        };
    }

    /// <summary>
    /// 动作执行结果：成功/失败/受阻/进行中 + 可读消息 + 可选资源变动与备注。
    /// 失败必须给出原因（不会被吞）；受阻只阻塞所属实例，条件恢复后可重试。
    /// </summary>
    public sealed class MissionActionResult
    {
        public MissionActionOutcome outcome = MissionActionOutcome.Success;
        public string code = "";
        public string message = "";
        /// <summary>仅 InProgress 使用：0..1 进度提示（用于界面显示，不决定状态机推进）。</summary>
        public double progress;
        public List<MissionResourceChange> resourceChanges = new();
        public List<string> notes = new();

        public static MissionActionResult Success(string message = "", string code = "ok")
            => new() { outcome = MissionActionOutcome.Success, code = code ?? "ok", message = message ?? "" };

        public static MissionActionResult Failed(string code, string message)
            => new() { outcome = MissionActionOutcome.Failed, code = string.IsNullOrEmpty(code) ? "failed" : code, message = message ?? "" };

        public static MissionActionResult Blocked(string reason, string code = "blocked")
            => new()
            {
                outcome = MissionActionOutcome.Blocked,
                code = string.IsNullOrEmpty(code) ? "blocked" : code,
                message = string.IsNullOrWhiteSpace(reason) ? "动作报告受阻。" : reason.Trim()
            };

        public static MissionActionResult InProgress(string message = "", double progress = 0, string code = "in-progress")
            => new()
            {
                outcome = MissionActionOutcome.InProgress,
                code = string.IsNullOrEmpty(code) ? "in-progress" : code,
                message = message ?? "",
                progress = progress
            };

        public MissionActionResult WithResource(MissionResourceChange change)
        {
            if (change != null) resourceChanges.Add(change);
            return this;
        }

        public MissionActionResult WithResources(IEnumerable<MissionResourceChange>? changes)
        {
            if (changes != null) foreach (MissionResourceChange c in changes) if (c != null) resourceChanges.Add(c);
            return this;
        }

        public MissionActionResult WithNote(string note)
        {
            if (!string.IsNullOrWhiteSpace(note)) notes.Add(note);
            return this;
        }
    }

    /// <summary>触发条件评估结果。</summary>
    public sealed class MissionTriggerResult
    {
        public bool ready;
        public string reason = "";

        public static MissionTriggerResult Ready(string reason = "") => new() { ready = true, reason = reason ?? "" };

        public static MissionTriggerResult Blocked(string reason) => new()
        {
            ready = false,
            reason = string.IsNullOrWhiteSpace(reason) ? "触发条件未满足。" : reason.Trim()
        };
    }

    /// <summary>触发条件评估上下文（只读快照；子模组实现可在这里用实际设备/世界状态做判定）。</summary>
    public sealed class MissionTriggerContext
    {
        public MissionRecord mission = new();
        public MissionCraftSnapshot craft = new();
        public string triggerId = "";
        public int actionIndex;
        public int tick;
    }

    /// <summary>
    /// 动作执行上下文：提供实例、执行航天器快照（能力来自 CraftCapabilityService）、动作位置与 tick。
    /// 动作实现应只读写所属实例（context.mission）并通过返回值报告结果；不要跨实例共享状态。
    /// 与飞行/在轨工程衔接：可读 mission.designId / mission.flightProgramId / mission.data，或直接调用已注册的运行时服务。
    /// </summary>
    public sealed class MissionActionContext
    {
        public MissionRecord mission = new();
        public MissionCraftSnapshot craft = new();
        public string actionId = "";
        public int actionIndex;
        public int tick;
        /// <summary>模板级 + 动作级合并后的所需能力（用于说明/复核）。</summary>
        public CraftCapabilities requiredCapabilities = CraftCapabilities.None;
    }

    /// <summary>
    /// 任务动作扩展点（子模组实现并注册到 MissionActionRegistry）。
    /// 动作声明所需设备/控制能力（RequiredCapabilities，框架用 CraftCapabilityService 的实际结果检查），
    /// 并在 Check 里做设备/目标/无权限等附加判断；缺失/受阻必须给出可读原因。
    /// </summary>
    public interface IMissionAction
    {
        string Id { get; }
        string Label { get; }
        string Description { get; }

        /// <summary>执行该动作所需的航天器能力（框架按 CraftCapabilityService 评估结果检查；None = 不额外要求）。</summary>
        CraftCapabilities RequiredCapabilities { get; }

        /// <summary>执行前可用性检查（设备/目标/权限/前置条件）；不可用返回具体原因。</summary>
        MissionCheckResult Check(MissionActionContext context);

        /// <summary>执行动作。失败返回 Failed 与原因、受阻返回 Blocked 与原因、长时作业可返回 InProgress；不要抛异常（框架也会隔离）。</summary>
        MissionActionResult Execute(MissionActionContext context);
    }

    /// <summary>任务触发条件扩展点（子模组实现并注册到 MissionTriggerRegistry）。</summary>
    public interface IMissionTrigger
    {
        string Id { get; }
        string Label { get; }
        string Description { get; }

        MissionTriggerResult Evaluate(MissionTriggerContext context);
    }

    /// <summary>
    /// 动作执行器抽象（可注入替换：测试用 fake 执行器、子模组自定义执行/适配飞行或在轨工程）。
    /// 默认实现 RegisteredMissionActionExecutor 直接调用注册的 IMissionAction.Execute。
    /// </summary>
    public interface IMissionExecutor
    {
        MissionActionResult Execute(MissionActionContext context, IMissionAction action);
    }

    /// <summary>默认执行器：调用注册动作的 Execute，并在边界把异常转成失败结果（不让异常冒到 UI/游戏循环）。</summary>
    public sealed class RegisteredMissionActionExecutor : IMissionExecutor
    {
        public static readonly RegisteredMissionActionExecutor Instance = new();

        public MissionActionResult Execute(MissionActionContext context, IMissionAction action)
        {
            if (action == null) return MissionActionResult.Failed("action-missing", "未注册的动作不能执行。");
            try
            {
                return action.Execute(context) ?? MissionActionResult.Failed("action-no-result", $"动作 `{action.Id}` 未返回结果。");
            }
            catch (Exception e)
            {
                return MissionActionResult.Failed("action-exception", $"动作 `{action.Id}` 执行异常，已安全退出：{e.Message}");
            }
        }
    }

    /// <summary>框架内置触发条件 `manual`：始终满足；任务只在玩家/调试/系统显式调用 Advance 时推进（不自动调度）。</summary>
    public sealed class ManualMissionTrigger : IMissionTrigger
    {
        public const string TriggerId = "manual";
        public string Id => TriggerId;
        public string Label => "手动推进";
        public string Description => "框架内置触发条件：始终满足。任务仅在玩家、调试或系统显式调用 Advance 时推进，框架不自动调度。";
        public MissionTriggerResult Evaluate(MissionTriggerContext context) => MissionTriggerResult.Ready("手动推进");
    }

    /// <summary>
    /// 动作注册表（静态；子模组在启动时注册，测试/重载后 Unregister/Clear）。
    /// 没有注册动作时不会凭空出现动作能力；引用未注册动作会在创建/推进时给出明确原因。
    /// </summary>
    public static class MissionActionRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, IMissionAction> actions = new(StringComparer.Ordinal);

        public static IReadOnlyList<IMissionAction> Actions
        {
            get
            {
                lock (sync)
                {
                    var list = new List<IMissionAction>(actions.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                    return list;
                }
            }
        }

        public static bool Register(IMissionAction action) => Register(action, out _);

        public static bool Register(IMissionAction action, out string error)
        {
            error = "";
            if (action == null) { error = "动作不能为空。"; return false; }
            string id = action.Id ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "动作必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (actions.ContainsKey(id)) { error = $"动作 Id `{id}` 已注册。"; return false; }
                actions[id] = action;
            }
            return true;
        }

        public static bool Unregister(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return actions.Remove(id!);
        }

        /// <summary>清空全部注册动作（测试/重载用；调用方负责恢复自己注册的内容）。</summary>
        public static void Clear()
        {
            lock (sync) actions.Clear();
        }

        public static IMissionAction? Find(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (sync) return actions.TryGetValue(id!, out IMissionAction? action) ? action : null;
        }

        public static bool Contains(string? id) => Find(id) != null;
    }

    /// <summary>
    /// 触发条件注册表（静态）。默认只含框架内置 `manual`；子模组可注册自己的触发条件。
    /// 测试清理用 ResetToDefaults() 恢复内置项；Clear() 会连内置项一起清空。
    /// </summary>
    public static class MissionTriggerRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, IMissionTrigger> triggers = new(StringComparer.Ordinal);

        static MissionTriggerRegistry()
        {
            triggers[ManualMissionTrigger.TriggerId] = new ManualMissionTrigger();
        }

        public static IReadOnlyList<IMissionTrigger> Triggers
        {
            get
            {
                lock (sync)
                {
                    var list = new List<IMissionTrigger>(triggers.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                    return list;
                }
            }
        }

        public static bool Register(IMissionTrigger trigger) => Register(trigger, out _);

        public static bool Register(IMissionTrigger trigger, out string error)
        {
            error = "";
            if (trigger == null) { error = "触发条件不能为空。"; return false; }
            string id = trigger.Id ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "触发条件必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (triggers.ContainsKey(id)) { error = $"触发条件 Id `{id}` 已注册。"; return false; }
                triggers[id] = trigger;
            }
            return true;
        }

        public static bool Unregister(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return triggers.Remove(id!);
        }

        public static void Clear()
        {
            lock (sync) triggers.Clear();
        }

        /// <summary>恢复默认：清空后重新注册框架内置触发条件 `manual`（测试 finally 用）。</summary>
        public static void ResetToDefaults()
        {
            lock (sync)
            {
                triggers.Clear();
                triggers[ManualMissionTrigger.TriggerId] = new ManualMissionTrigger();
            }
        }

        public static IMissionTrigger? Find(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (sync) return triggers.TryGetValue(id!, out IMissionTrigger? trigger) ? trigger : null;
        }

        public static bool Contains(string? id) => Find(id) != null;
    }

    /// <summary>
    /// 子模组提供的可复用任务预设（只读注册；玩家使用预设或另存为自建模板后编辑）。
    /// preset.template 为实际模板定义；注册时统一规范化 isPreset/source/id，并做结构校验。
    /// </summary>
    public sealed partial class MissionPreset
    {
        public string id = "";
        public string name = "";
        public string description = "";
        public string source = "";
        public MissionTemplate template = new();

        public MissionPreset Clone()
        {
            var copy = new MissionPreset
            {
                id = id ?? "",
                name = name ?? "",
                description = description ?? "",
                source = source ?? "",
                template = template?.Clone() ?? new MissionTemplate()
            };
            return copy;
        }
    }

    /// <summary>预设注册表（静态；子模组/调试示例注册，玩家模板库在 MissionManager 中持久化）。</summary>
    public static class MissionPresetRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, MissionPreset> presets = new(StringComparer.Ordinal);

        public static IReadOnlyList<MissionPreset> Presets
        {
            get
            {
                lock (sync)
                {
                    var list = new List<MissionPreset>(presets.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
                    return list;
                }
            }
        }

        public static bool Register(MissionPreset preset) => Register(preset, out _);

        public static bool Register(MissionPreset preset, out string error)
        {
            error = "";
            if (preset == null) { error = "预设不能为空。"; return false; }
            string id = (preset.id ?? "").Trim();
            if (id.Length == 0) { error = "预设必须提供稳定 id。"; return false; }
            if (preset.template == null) { error = $"预设 `{id}` 缺少任务模板定义。"; return false; }

            MissionPreset copy = preset.Clone();
            copy.id = id;
            if (string.IsNullOrWhiteSpace(copy.name)) copy.name = copy.template.name ?? "";
            if (string.IsNullOrWhiteSpace(copy.template.name)) copy.template.name = copy.name;
            if (string.IsNullOrWhiteSpace(copy.description)) copy.description = copy.template.description ?? "";
            if (string.IsNullOrWhiteSpace(copy.template.description)) copy.template.description = copy.description;
            if (string.IsNullOrWhiteSpace(copy.source)) copy.source = copy.template.source ?? "";
            copy.template.isPreset = true;
            copy.template.id = id;
            copy.template.source = copy.source;

            List<string> problems = MissionTemplateRules.StructuralProblems(copy.template);
            if (problems.Count > 0)
            {
                error = $"预设 `{id}` 模板无效：" + string.Join("；", problems);
                return false;
            }
            if (copy.template.revision <= 0) copy.template.revision = 1;

            lock (sync)
            {
                if (presets.ContainsKey(id)) { error = $"预设 id `{id}` 已注册。"; return false; }
                presets[id] = copy;
            }
            return true;
        }

        public static bool Unregister(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return presets.Remove(id!);
        }

        public static void Clear()
        {
            lock (sync) presets.Clear();
        }

        public static MissionPreset? Find(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (sync) return presets.TryGetValue(id!, out MissionPreset? preset) ? preset : null;
        }

        public static bool TryGetTemplate(string? presetId, out MissionTemplate? template, out string error)
        {
            template = null;
            MissionPreset? preset = Find(presetId);
            if (preset?.template == null)
            {
                error = $"未找到预设 `{presetId}`。";
                return false;
            }
            error = "";
            template = preset.template.Clone();
            return true;
        }
    }

    /// <summary>模板结构校验、未注册引用检查与说明文本（纯核；创建/保存/注册/UI 共用）。</summary>
    public static class MissionTemplateRules
    {
        public static List<string> StructuralProblems(MissionTemplate? template)
        {
            var problems = new List<string>();
            if (template == null) { problems.Add("模板为空。"); return problems; }
            if (string.IsNullOrWhiteSpace(template.name)) problems.Add("模板名称为空。");
            if (template.actionIds == null || template.actionIds.Count == 0) problems.Add("模板没有动作序列。");
            else
            {
                for (int i = 0; i < template.actionIds.Count; i++)
                    if (string.IsNullOrWhiteSpace(template.actionIds[i])) problems.Add($"第 {i + 1} 个动作 id 为空。");
            }
            if (template.triggerIds != null)
            {
                for (int i = 0; i < template.triggerIds.Count; i++)
                    if (string.IsNullOrWhiteSpace(template.triggerIds[i])) problems.Add($"第 {i + 1} 个触发条件 id 为空。");
            }
            if (template.exceptionActionIds != null)
            {
                for (int i = 0; i < template.exceptionActionIds.Count; i++)
                    if (string.IsNullOrWhiteSpace(template.exceptionActionIds[i])) problems.Add($"第 {i + 1} 个异常处理动作 id 为空。");
            }
            if (template.initialResources != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < template.initialResources.Count; i++)
                {
                    MissionResource? r = template.initialResources[i];
                    if (r == null || string.IsNullOrWhiteSpace(r.key)) { problems.Add($"第 {i + 1} 个初始资源缺少 key。"); continue; }
                    if (!seen.Add(r.key)) problems.Add($"初始资源 key `{r.key}` 重复。");
                }
            }
            if (template.data != null)
            {
                for (int i = 0; i < template.data.Count; i++)
                    if (template.data[i] == null || string.IsNullOrWhiteSpace(template.data[i].key)) problems.Add($"第 {i + 1} 个扩展数据缺少 key。");
            }
            return problems;
        }

        public static List<string> MissingActions(MissionTemplate? template)
        {
            var missing = new List<string>();
            if (template?.actionIds == null) return missing;
            for (int i = 0; i < template.actionIds.Count; i++)
            {
                string id = template.actionIds[i] ?? "";
                if (string.IsNullOrWhiteSpace(id) || MissionActionRegistry.Find(id) != null || missing.Contains(id)) continue;
                missing.Add(id);
            }
            return missing;
        }

        public static List<string> MissingTriggers(MissionTemplate? template)
        {
            var missing = new List<string>();
            if (template?.triggerIds == null) return missing;
            for (int i = 0; i < template.triggerIds.Count; i++)
            {
                string id = template.triggerIds[i] ?? "";
                if (string.IsNullOrWhiteSpace(id) || MissionTriggerRegistry.Find(id) != null || missing.Contains(id)) continue;
                missing.Add(id);
            }
            return missing;
        }

        /// <summary>动作序列的可读描述（已注册动作显示 Label，未注册显示 id(未注册)）。</summary>
        public static string DescribeActionSequence(MissionTemplate? template)
        {
            if (template?.actionIds == null || template.actionIds.Count == 0) return "（无动作）";
            var parts = new List<string>();
            for (int i = 0; i < template.actionIds.Count; i++)
            {
                string id = template.actionIds[i] ?? "";
                IMissionAction? action = MissionActionRegistry.Find(id);
                parts.Add(action == null ? id + "(未注册)" : action.Label + "[" + id + "]");
            }
            return string.Join(" → ", parts);
        }

        public static string DescribeCapabilities(CraftCapabilities capabilities)
            => capabilities == CraftCapabilities.None ? "无" : CraftCapabilityRules.Describe(capabilities);
    }

    /// <summary>任务控制类操作结果（暂停/继续/取消/保留/替换执行对象）。</summary>
    public sealed class MissionOperationResult
    {
        public bool success;
        public string message = "";

        public static MissionOperationResult Ok(string message = "") => new() { success = true, message = message ?? "" };

        public static MissionOperationResult Fail(string message) => new()
        {
            success = false,
            message = string.IsNullOrWhiteSpace(message) ? "操作失败。" : message.Trim()
        };
    }

    /// <summary>单个任务创建结果（失败时 reason 给出具体原因；不抛给玩家）。</summary>
    public sealed class MissionCreateResult
    {
        public bool success;
        public string templateId = "";
        public int craftId = -1;
        public MissionRecord? mission;
        public string reason = "";
        public string message = "";

        public static MissionCreateResult Fail(string templateId, int craftId, string reason)
        {
            string r = string.IsNullOrWhiteSpace(reason) ? "创建任务失败。" : reason.Trim();
            return new MissionCreateResult { success = false, templateId = templateId ?? "", craftId = craftId, reason = r, message = r };
        }
    }

    /// <summary>
    /// 批量创建结果：逐项给出成功/拒绝原因；输入中若有未完工船，只拒绝该船、不加入，不拖累其它船。
    /// 批量不共享可变状态，也不做跨船同步/等待/联合编排。
    /// </summary>
    public sealed class MissionBatchResult
    {
        public bool success;
        public string batchId = "";
        public string templateId = "";
        public string message = "";
        public List<MissionCreateResult> items = new();

        public int CreatedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < items.Count; i++) if (items[i] != null && items[i].success) n++;
                return n;
            }
        }

        public int RejectedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < items.Count; i++) if (items[i] != null && !items[i].success) n++;
                return n;
            }
        }

        public List<MissionCreateResult> Created
        {
            get
            {
                var list = new List<MissionCreateResult>();
                for (int i = 0; i < items.Count; i++) if (items[i] != null && items[i].success) list.Add(items[i]);
                return list;
            }
        }

        public List<MissionCreateResult> Rejected
        {
            get
            {
                var list = new List<MissionCreateResult>();
                for (int i = 0; i < items.Count; i++) if (items[i] != null && !items[i].success) list.Add(items[i]);
                return list;
            }
        }
    }

    /// <summary>单次 Advance 的结果摘要（真实状态仍以 MissionRecord 字段为准）。</summary>
    public sealed class MissionAdvanceResult
    {
        public string missionId = "";
        public bool advanced;
        public bool completed;
        public bool failed;
        public bool blocked;
        public MissionStatus status = MissionStatus.Pending;
        public int actionsExecuted;
        public int currentActionIndex;
        public string message = "";
    }

    /// <summary>
    /// 任务编排纯核状态机（阶段二 §4；验收 S06）。
    /// · 显式推进：只有调用 Advance 才会执行动作（玩家/调试/系统统一入口；不自动调度）。
    /// · 能力/触发/动作检查/动作报告受阻 → 只记录到该实例并置 Blocked；条件恢复后再次 Advance 自动解除阻塞继续。
    /// · 动作失败/异常 → 仅该实例 Failed；批量中其它实例不受影响。
    /// · 长时动作可返回 InProgress（飞行程序/在轨工程扩展点），下次 Advance 继续同一动作。
    /// · 控制操作（暂停/继续/取消/保留/替换执行对象）也在此实现，运行时 MissionManager 只做持久化与快照装配。
    /// </summary>
    public static class MissionOrchestrator
    {
        public const int DefaultMaxActionsPerAdvance = 8;

        public static MissionAdvanceResult Advance(
            MissionRecord? mission,
            IMissionExecutor? executor,
            Func<int, MissionCraftSnapshot>? probe,
            int tick,
            int maxActions = DefaultMaxActionsPerAdvance)
        {
            var result = new MissionAdvanceResult();
            if (mission == null) { result.message = "任务不存在。"; return result; }
            result.missionId = mission.missionId ?? "";
            result.status = mission.status;
            result.currentActionIndex = mission.currentActionIndex;

            if (mission.IsTerminal)
            {
                result.message = $"任务 `{mission.missionId}` 已结束（{mission.status}），不再推进。";
                return result;
            }
            if (mission.status == MissionStatus.Paused)
            {
                result.message = $"任务 `{mission.missionId}` 已暂停；继续后再推进。";
                return result;
            }
            if (probe == null) { result.message = "缺少航天器状态来源，无法推进任务。"; return result; }
            if (executor == null) { result.message = "缺少动作执行器，无法推进任务。"; return result; }
            if (mission.actionIds == null || mission.actionIds.Count == 0)
            {
                FailMission(mission, tick, "no-actions", "任务没有动作序列，无法执行。", "", -1, result);
                return result;
            }

            int limit = maxActions <= 0 ? DefaultMaxActionsPerAdvance : maxActions;
            int guard = 0;
            while (mission.currentActionIndex < mission.actionIds.Count && result.actionsExecuted < limit)
            {
                guard++;
                if (guard > mission.actionIds.Count + limit + 8) break; // 防呆：状态机内部死循环保护

                string actionId = mission.actionIds[mission.currentActionIndex] ?? "";
                int actionIndex = mission.currentActionIndex;

                if (mission.craftId < 0)
                {
                    EnterBlocked(mission, "未绑定执行航天器。", "craft-unbound", "", actionIndex, tick, result);
                    break;
                }

                MissionCraftSnapshot snapshot = probe(mission.craftId) ?? new MissionCraftSnapshot { craftId = mission.craftId, exists = false };
                MissionCheckResult bindCheck = MissionCraftRules.CheckBindable(snapshot);
                if (!bindCheck.available)
                {
                    EnterBlocked(mission, bindCheck.reason, snapshot.exists ? "craft-not-ready" : "craft-missing", "", actionIndex, tick, result);
                    break;
                }

                if (mission.status == MissionStatus.Pending)
                {
                    mission.status = MissionStatus.Running;
                    mission.startedTick = tick;
                    mission.AddHistory(MissionHistoryKind.Started, tick, $"开始推进任务（执行航天器「{snapshot.name}」#{snapshot.craftId}）。");
                    result.advanced = true;
                }

                // 1) 模板级所需能力：快照能力由运行时用 CraftCapabilityService 评估（纯核只比较位）。
                CraftCapabilities missingTemplate = CraftCapabilityRules.Missing(snapshot.capabilities, mission.requiredCapabilities);
                if (missingTemplate != CraftCapabilities.None)
                {
                    string reason = $"任务「{mission.templateName}」所需能力不足：缺少 {CraftCapabilityRules.Describe(missingTemplate)}；当前能力：{CraftCapabilityRules.Describe(snapshot.capabilities)}。";
                    EnterBlocked(mission, reason, "template-capability", actionId, actionIndex, tick, result);
                    break;
                }

                // 2) 触发条件：全部满足才推进；未注册/评估异常都明确阻塞该实例。
                bool triggerBlocked = false;
                for (int i = 0; i < mission.triggerIds.Count; i++)
                {
                    string triggerId = mission.triggerIds[i] ?? "";
                    IMissionTrigger? trigger = MissionTriggerRegistry.Find(triggerId);
                    if (trigger == null)
                    {
                        EnterBlocked(mission, $"触发条件 `{triggerId}` 未注册（需要对应子模组提供）。", "trigger-unregistered", actionId, actionIndex, tick, result);
                        triggerBlocked = true;
                        break;
                    }
                    MissionTriggerResult triggerResult;
                    try
                    {
                        triggerResult = trigger.Evaluate(new MissionTriggerContext
                        {
                            mission = mission, craft = snapshot, triggerId = triggerId, actionIndex = actionIndex, tick = tick
                        }) ?? MissionTriggerResult.Blocked($"触发条件 `{triggerId}` 未返回结果。");
                    }
                    catch (Exception e)
                    {
                        EnterBlocked(mission, $"触发条件 `{triggerId}` 评估异常，已安全退出：{e.Message}", "trigger-exception", actionId, actionIndex, tick, result);
                        triggerBlocked = true;
                        break;
                    }
                    if (!triggerResult.ready)
                    {
                        EnterBlocked(mission, $"触发条件 `{triggerId}` 未满足：{triggerResult.reason}", "trigger-unmet", actionId, actionIndex, tick, result);
                        triggerBlocked = true;
                        break;
                    }
                }
                if (triggerBlocked) break;

                // 3) 动作注册与动作级能力。
                IMissionAction? action = MissionActionRegistry.Find(actionId);
                if (action == null)
                {
                    EnterBlocked(mission, $"动作 `{actionId}` 未注册（需要对应子模组提供）。", "action-unregistered", actionId, actionIndex, tick, result);
                    break;
                }
                CraftCapabilities combined = mission.requiredCapabilities | action.RequiredCapabilities;
                CraftCapabilities missingAction = CraftCapabilityRules.Missing(snapshot.capabilities, combined);
                if (missingAction != CraftCapabilities.None)
                {
                    string reason = $"动作 `{actionId}`（{action.Label}）所需能力不足：缺少 {CraftCapabilityRules.Describe(missingAction)}；当前能力：{CraftCapabilityRules.Describe(snapshot.capabilities)}。";
                    EnterBlocked(mission, reason, "action-capability", actionId, actionIndex, tick, result);
                    break;
                }

                // 4) 动作自带可用性检查（设备/目标/无权限等）。
                var context = new MissionActionContext
                {
                    mission = mission,
                    craft = snapshot,
                    actionId = actionId,
                    actionIndex = actionIndex,
                    tick = tick,
                    requiredCapabilities = combined
                };
                MissionCheckResult check;
                try
                {
                    check = action.Check(context) ?? MissionCheckResult.No($"动作 `{actionId}` 的可用性检查未返回结果。");
                }
                catch (Exception e)
                {
                    FailMission(mission, tick, "action-check-exception", $"动作 `{actionId}` 可用性检查异常，已安全退出：{e.Message}", actionId, actionIndex, result);
                    break;
                }
                if (!check.available)
                {
                    EnterBlocked(mission, check.reason, "action-check", actionId, actionIndex, tick, result);
                    break;
                }

                // 5) 执行动作（执行器可注入；异常在边界转成失败结果）。
                MissionActionResult actionResult;
                try
                {
                    actionResult = executor.Execute(context, action) ?? MissionActionResult.Failed("action-no-result", $"动作 `{actionId}` 未返回结果。");
                }
                catch (Exception e)
                {
                    actionResult = MissionActionResult.Failed("action-exception", $"动作 `{actionId}` 执行异常，已安全退出：{e.Message}");
                }

                // 动作已有结论（成功/进行中/失败）说明此前的阻塞已解除；若动作仍报告受阻，则保持阻塞且不误记解除。
                if (mission.status == MissionStatus.Blocked && actionResult.outcome != MissionActionOutcome.Blocked)
                {
                    mission.status = MissionStatus.Running;
                    mission.blockedReason = "";
                    mission.AddHistory(MissionHistoryKind.Unblocked, tick, $"阻塞已解除，动作 `{actionId}` 已有结论。", actionId, actionIndex, "unblocked");
                    result.advanced = true;
                }

                ApplyResourceChanges(mission, actionResult.resourceChanges);
                mission.lastAdvanceTick = tick;
                result.advanced = true;
                result.actionsExecuted++;

                switch (actionResult.outcome)
                {
                    case MissionActionOutcome.Success:
                    {
                        mission.currentActionIndex++;
                        mission.completedActionCount++;
                        mission.currentActionProgress = 0;
                        mission.currentActionMessage = "";
                        result.currentActionIndex = mission.currentActionIndex;
                        string msg = string.IsNullOrWhiteSpace(actionResult.message) ? "完成" : actionResult.message;
                        mission.AddHistory(MissionHistoryKind.ActionCompleted, tick, $"动作 `{actionId}` 完成：{msg}", actionId, actionIndex,
                            string.IsNullOrEmpty(actionResult.code) ? "ok" : actionResult.code);
                        if (mission.currentActionIndex >= mission.actionIds.Count)
                            CompleteMission(mission, tick, $"全部 {mission.actionIds.Count} 个动作完成。", result);
                        break;
                    }
                    case MissionActionOutcome.InProgress:
                    {
                        mission.currentActionProgress = Math.Max(0.0, Math.Min(1.0, actionResult.progress));
                        mission.currentActionMessage = actionResult.message ?? "";
                        mission.status = MissionStatus.Running;
                        mission.blockedReason = "";
                        result.currentActionIndex = mission.currentActionIndex;
                        mission.AddHistory(MissionHistoryKind.ActionInProgress, tick,
                            $"动作 `{actionId}` 进行中（{mission.currentActionProgress:P0}）：{mission.currentActionMessage}", actionId, actionIndex,
                            string.IsNullOrEmpty(actionResult.code) ? "in-progress" : actionResult.code);
                        result.message = $"动作 `{actionId}` 进行中（{mission.currentActionProgress:P0}）；可再次推进。";
                        break;
                    }
                    case MissionActionOutcome.Blocked:
                    {
                        string reason = string.IsNullOrWhiteSpace(actionResult.message) ? "动作报告受阻，但未给出原因。" : actionResult.message;
                        EnterBlocked(mission, reason, string.IsNullOrEmpty(actionResult.code) ? "action-blocked" : actionResult.code, actionId, actionIndex, tick, result);
                        break;
                    }
                    default:
                    {
                        FailMission(mission, tick, string.IsNullOrEmpty(actionResult.code) ? "action-failed" : actionResult.code,
                            string.IsNullOrWhiteSpace(actionResult.message) ? $"动作 `{actionId}` 失败。" : actionResult.message, actionId, actionIndex, result);
                        break;
                    }
                }

                if (mission.IsTerminal) break;
                if (actionResult.outcome == MissionActionOutcome.InProgress || actionResult.outcome == MissionActionOutcome.Blocked) break;
            }

            result.status = mission.status;
            result.currentActionIndex = mission.currentActionIndex;
            result.completed = mission.status == MissionStatus.Completed;
            result.failed = mission.status == MissionStatus.Failed;
            result.blocked = mission.status == MissionStatus.Blocked;
            // 推进次数按显式 Advance 调用次数计（本次真正执行了至少一个动作才算一次）。
            if (result.actionsExecuted > 0) mission.advanceCount++;
            if (string.IsNullOrEmpty(result.message))
            {
                if (mission.status == MissionStatus.Completed) result.message = mission.resultMessage;
                else if (mission.status == MissionStatus.Blocked) result.message = "受阻：" + mission.blockedReason;
                else if (mission.status == MissionStatus.Running)
                    result.message = mission.currentActionIndex < mission.actionIds.Count
                        ? $"已推进至动作 {mission.currentActionIndex + 1}/{mission.actionIds.Count}（本次执行 {result.actionsExecuted} 个动作）。"
                        : "已推进。";
            }
            return result;
        }

        /// <summary>暂停任务：保留暂停前状态、进度、资源、历史；暂停期间 Advance 不推进。</summary>
        public static MissionOperationResult Pause(MissionRecord? mission, int tick)
        {
            if (mission == null) return MissionOperationResult.Fail("任务不存在。");
            if (mission.IsTerminal) return MissionOperationResult.Fail($"任务 `{mission.missionId}` 已结束（{mission.status}），不能暂停。");
            if (mission.status == MissionStatus.Paused) return MissionOperationResult.Fail($"任务 `{mission.missionId}` 已处于暂停状态。");
            MissionStatus previous = mission.status;
            mission.statusBeforePause = previous;
            mission.status = MissionStatus.Paused;
            mission.AddHistory(MissionHistoryKind.Paused, tick, $"暂停任务（暂停前状态：{previous}；保留进度 {mission.ProgressDone}/{mission.totalActions}）。");
            return MissionOperationResult.Ok($"已暂停任务 `{mission.missionId}`（暂停前状态：{previous}）。");
        }

        /// <summary>继续任务：恢复暂停前状态（若暂停前受阻，恢复为 Blocked，下次 Advance 重新判定并解除阻塞）。</summary>
        public static MissionOperationResult Resume(MissionRecord? mission, int tick)
        {
            if (mission == null) return MissionOperationResult.Fail("任务不存在。");
            if (mission.status != MissionStatus.Paused) return MissionOperationResult.Fail($"任务 `{mission.missionId}` 未处于暂停状态，无需继续。");
            MissionStatus restore = mission.statusBeforePause;
            if (restore == MissionStatus.Paused || restore == MissionStatus.Completed || restore == MissionStatus.Failed || restore == MissionStatus.Cancelled)
                restore = mission.startedTick >= 0 ? MissionStatus.Running : MissionStatus.Pending;
            mission.status = restore;
            mission.AddHistory(MissionHistoryKind.Resumed, tick, $"继续任务（恢复为 {restore}；进度 {mission.ProgressDone}/{mission.totalActions}）。");
            return MissionOperationResult.Ok($"已继续任务 `{mission.missionId}`（当前状态：{restore}）。");
        }

        /// <summary>取消任务：终止执行；进度/资源/历史保留供追溯。已完成/失败/已取消的任务不能取消。</summary>
        public static MissionOperationResult Cancel(MissionRecord? mission, int tick, string reason = "")
        {
            if (mission == null) return MissionOperationResult.Fail("任务不存在。");
            if (mission.IsTerminal) return MissionOperationResult.Fail($"任务 `{mission.missionId}` 已结束（{mission.status}），不能取消。");
            string msg = string.IsNullOrWhiteSpace(reason) ? "玩家/系统取消任务。" : reason.Trim();
            mission.status = MissionStatus.Cancelled;
            mission.success = false;
            mission.resultCode = "cancelled";
            mission.resultMessage = msg;
            mission.blockedReason = "";
            mission.currentActionMessage = "";
            mission.finishedTick = tick;
            mission.AddHistory(MissionHistoryKind.Cancelled, tick, $"取消任务：{msg}");
            return MissionOperationResult.Ok($"已取消任务 `{mission.missionId}`。");
        }

        /// <summary>设置/取消保留标记（长期任务可暂停并保留；允许对已完成任务设置，便于追溯）。框架当前不自动清理任何任务。</summary>
        public static MissionOperationResult SetRetained(MissionRecord? mission, bool retained, int tick)
        {
            if (mission == null) return MissionOperationResult.Fail("任务不存在。");
            if (mission.retained == retained)
                return MissionOperationResult.Ok(retained ? $"任务 `{mission.missionId}` 已处于保留状态。" : $"任务 `{mission.missionId}` 未设置保留。");
            mission.retained = retained;
            mission.AddHistory(retained ? MissionHistoryKind.Retained : MissionHistoryKind.Unretained, tick,
                retained ? "标记为保留（长期任务持续保留；框架当前没有自动清理逻辑）。" : "取消保留标记。");
            return MissionOperationResult.Ok(retained ? $"任务 `{mission.missionId}` 已标记为保留。" : $"任务 `{mission.missionId}` 已取消保留。");
        }

        /// <summary>
        /// 替换执行对象：仅允许绑定真实存在且成品/就绪的新航天器；保留进度、资源、历史与批次追溯。
        /// 替换前受阻的实例会清除旧受阻原因并回到 Running/Pending，下次 Advance 按新航天器重新校验。
        /// </summary>
        public static MissionOperationResult ReplaceExecutor(MissionRecord? mission, MissionCraftSnapshot? newCraft, int tick)
        {
            if (mission == null) return MissionOperationResult.Fail("任务不存在。");
            if (mission.IsTerminal) return MissionOperationResult.Fail($"任务 `{mission.missionId}` 已结束（{mission.status}），不能替换执行对象。");
            if (newCraft == null) return MissionOperationResult.Fail("缺少新的执行航天器信息。");
            MissionCheckResult check = MissionCraftRules.CheckBindable(newCraft);
            if (!check.available) return MissionOperationResult.Fail(check.reason);
            if (newCraft.craftId == mission.craftId)
                return MissionOperationResult.Fail($"新执行对象「{newCraft.name}」#{newCraft.craftId} 与当前执行航天器相同，无需替换。");

            int oldCraftId = mission.craftId;
            string oldName = mission.craftName ?? "";
            string newName = newCraft.name ?? "";
            mission.craftId = newCraft.craftId;
            mission.craftName = newName;
            mission.currentActionMessage = "";
            bool wasBlocked = mission.status == MissionStatus.Blocked;
            if (wasBlocked)
            {
                mission.status = mission.startedTick >= 0 ? MissionStatus.Running : MissionStatus.Pending;
                mission.blockedReason = "";
            }
            string progress = $"{mission.ProgressDone}/{mission.totalActions}";
            mission.AddHistory(MissionHistoryKind.ExecutorReplaced, tick,
                $"执行对象由「{oldName}」#{oldCraftId} 替换为「{newName}」#{newCraft.craftId}；保留进度 {progress}、资源与历史，下次推进按新航天器能力重新校验。");
            string extra = wasBlocked ? "（旧受阻原因已清除，待重新校验）" : "";
            return MissionOperationResult.Ok($"执行对象已替换为「{newName}」#{newCraft.craftId}；进度 {progress} 与历史保留{extra}。");
        }

        private static void EnterBlocked(MissionRecord mission, string reason, string code, string actionId, int actionIndex, int tick, MissionAdvanceResult result)
        {
            string normalized = string.IsNullOrWhiteSpace(reason) ? "当前条件不满足，任务受阻。" : reason.Trim();
            bool sameBlockedState = mission.status == MissionStatus.Blocked && string.Equals(mission.blockedReason, normalized, StringComparison.Ordinal);
            mission.status = MissionStatus.Blocked;
            mission.blockedReason = normalized;
            if (!sameBlockedState)
            {
                mission.blockedCount++;
                mission.lastBlockedTick = tick;
                mission.lastBlockedCode = code ?? "";
                string prefix = string.IsNullOrEmpty(actionId) ? "任务受阻：" : $"动作 `{actionId}` 受阻：";
                mission.AddHistory(MissionHistoryKind.ActionBlocked, tick, prefix + normalized, actionId ?? "", actionIndex, code ?? "");
                result.advanced = true;
            }
            result.blocked = true;
            result.failed = false;
            result.completed = false;
            result.status = MissionStatus.Blocked;
            result.message = "受阻：" + normalized;
        }

        private static void FailMission(MissionRecord mission, int tick, string code, string message, string actionId, int actionIndex, MissionAdvanceResult result)
        {
            string msg = string.IsNullOrWhiteSpace(message) ? "任务失败。" : message.Trim();
            mission.status = MissionStatus.Failed;
            mission.success = false;
            mission.resultCode = string.IsNullOrEmpty(code) ? "failed" : code;
            mission.resultMessage = msg;
            mission.blockedReason = "";
            mission.currentActionMessage = "";
            mission.finishedTick = tick;
            if (mission.currentActionIndex > mission.actionIds.Count) mission.currentActionIndex = mission.actionIds.Count;
            if (!string.IsNullOrEmpty(actionId))
                mission.AddHistory(MissionHistoryKind.ActionFailed, tick, $"动作 `{actionId}` 失败：{msg}", actionId, actionIndex, mission.resultCode);
            mission.AddHistory(MissionHistoryKind.Failed, tick, $"任务失败（{mission.resultCode}）：{msg}", actionId ?? "", actionIndex, mission.resultCode);
            AppendExceptionNote(mission, tick);
            result.failed = true;
            result.blocked = false;
            result.completed = false;
            result.status = MissionStatus.Failed;
            result.advanced = true;
            result.message = "失败：" + msg;
        }

        private static void CompleteMission(MissionRecord mission, int tick, string message, MissionAdvanceResult result)
        {
            mission.status = MissionStatus.Completed;
            mission.success = true;
            mission.resultCode = "completed";
            mission.resultMessage = string.IsNullOrWhiteSpace(message) ? "任务完成。" : message;
            mission.blockedReason = "";
            mission.currentActionIndex = mission.actionIds.Count;
            mission.completedActionCount = Math.Max(mission.completedActionCount, mission.actionIds.Count);
            mission.currentActionProgress = 1;
            mission.currentActionMessage = "";
            mission.finishedTick = tick;
            mission.AddHistory(MissionHistoryKind.Completed, tick, mission.resultMessage, "", -1, "completed");
            result.completed = true;
            result.failed = false;
            result.blocked = false;
            result.status = MissionStatus.Completed;
            result.advanced = true;
            result.message = "完成：" + mission.resultMessage;
        }

        private static void AppendExceptionNote(MissionRecord mission, int tick)
        {
            if (mission.exceptionActionIds == null || mission.exceptionActionIds.Count == 0) return;
            mission.AddHistory(MissionHistoryKind.ExceptionDeclared, tick,
                $"模板声明了异常处理动作：{string.Join("、", mission.exceptionActionIds)}；框架不自动执行统一应急行为，是否/何时执行由预设、子模组或玩家决定。",
                code: "exception-actions-declared");
        }

        private static void ApplyResourceChanges(MissionRecord mission, List<MissionResourceChange>? changes)
        {
            if (changes == null) return;
            for (int i = 0; i < changes.Count; i++)
            {
                MissionResourceChange? change = changes[i];
                if (change == null || string.IsNullOrWhiteSpace(change.key)) continue;
                mission.ApplyResourceChange(change);
            }
        }
    }

    /// <summary>
    /// 多航天器协同占位接口（阶段二「留待另议」：跨船同步、相互等待、联合编排、自动调度）。
    /// 框架只保留类型与注册表，不实现任何调度算法/自动调度，也不强制全局并行/排队/中断优先级规则。
    /// 子模组若声明协同能力，必须自行说明可用性（当前框架侧一律不自动调用）。
    /// </summary>
    public interface IMissionCoordination
    {
        string Id { get; }
        string Label { get; }
        string Description { get; }
        MissionCheckResult CheckAvailability(MissionCoordinationContext context);
    }

    /// <summary>协同占位上下文（只读任务列表快照 + tick）。</summary>
    public sealed class MissionCoordinationContext
    {
        public List<MissionRecord> missions = new();
        public int tick;
    }

    /// <summary>多船协同占位注册表：只保存子模组声明，不做调度。默认空。</summary>
    public static class MissionCoordinationRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, IMissionCoordination> providers = new(StringComparer.Ordinal);

        public static IReadOnlyList<IMissionCoordination> Providers
        {
            get
            {
                lock (sync)
                {
                    var list = new List<IMissionCoordination>(providers.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                    return list;
                }
            }
        }

        public static bool Register(IMissionCoordination provider) => Register(provider, out _);

        public static bool Register(IMissionCoordination provider, out string error)
        {
            error = "";
            if (provider == null) { error = "协同占位提供者不能为空。"; return false; }
            string id = provider.Id ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "协同占位提供者必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (providers.ContainsKey(id)) { error = $"协同占位 Id `{id}` 已注册。"; return false; }
                providers[id] = provider;
            }
            return true;
        }

        public static bool Unregister(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return providers.Remove(id!);
        }

        public static void Clear()
        {
            lock (sync) providers.Clear();
        }

        public static IMissionCoordination? Find(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (sync) return providers.TryGetValue(id!, out IMissionCoordination? provider) ? provider : null;
        }
    }

    /// <summary>协同/调度不可用的明确说明（不把「留待另议」写成已实现或全局限制）。</summary>
    public static class MissionCoordinationRules
    {
        public const string UnavailableReason = "多航天器协同（跨船同步、相互等待、联合编排）与自动调度属于留待另议项；框架未实现调度算法，也不自动调度；批量任务逐实例独立运行，互不等待。";

        public static MissionCheckResult Unavailable() => MissionCheckResult.No(UnavailableReason);
    }
}
