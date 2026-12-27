using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>MissionDataEntry 的 Scribe 适配（纯核类型本身不引用 Verse）。</summary>
    public sealed partial class MissionDataEntry : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref key, "key", "");
            Scribe_Values.Look(ref value, "value", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                key ??= "";
                value ??= "";
            }
        }
    }

    /// <summary>MissionResource 的 Scribe 适配。</summary>
    public sealed partial class MissionResource : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref key, "key", "");
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Values.Look(ref unit, "unit", "");
            Scribe_Values.Look(ref amount, "amount", 0.0);
            Scribe_Values.Look(ref consumed, "consumed", 0.0);
            Scribe_Values.Look(ref produced, "produced", 0.0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                key ??= "";
                label ??= "";
                unit ??= "";
            }
        }
    }

    /// <summary>MissionHistoryEntry 的 Scribe 适配。</summary>
    public sealed partial class MissionHistoryEntry : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref sequence, "sequence", 0);
            Scribe_Values.Look(ref tick, "tick", -1);
            Scribe_Values.Look(ref kind, "kind", MissionHistoryKind.Created);
            Scribe_Values.Look(ref message, "message", "");
            Scribe_Values.Look(ref actionId, "actionId", "");
            Scribe_Values.Look(ref actionIndex, "actionIndex", -1);
            Scribe_Values.Look(ref code, "code", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                message ??= "";
                actionId ??= "";
                code ??= "";
            }
        }
    }

    /// <summary>MissionTemplate 的 Scribe 适配（玩家模板库持久化；预设由子模组注册表提供，不写入存档）。</summary>
    public sealed partial class MissionTemplate : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id", "");
            Scribe_Values.Look(ref name, "name", "");
            Scribe_Values.Look(ref description, "description", "");
            Scribe_Collections.Look(ref actionIds, "actionIds", LookMode.Value);
            Scribe_Collections.Look(ref triggerIds, "triggerIds", LookMode.Value);
            Scribe_Values.Look(ref requiredCapabilities, "requiredCapabilities", CraftCapabilities.None);
            Scribe_Collections.Look(ref exceptionActionIds, "exceptionActionIds", LookMode.Value);
            Scribe_Values.Look(ref isPreset, "isPreset", false);
            Scribe_Values.Look(ref source, "source", "");
            Scribe_Values.Look(ref revision, "revision", 1);
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref flightProgramId, "flightProgramId", "");
            Scribe_Values.Look(ref notes, "notes", "");
            Scribe_Collections.Look(ref initialResources, "initialResources", LookMode.Deep);
            Scribe_Collections.Look(ref data, "data", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) NormalizeAfterLoad();
        }

        private void NormalizeAfterLoad()
        {
            id ??= "";
            name ??= "";
            description ??= "";
            source ??= "";
            designId ??= "";
            flightProgramId ??= "";
            notes ??= "";
            actionIds ??= new List<string>();
            actionIds.RemoveAll(a => a == null);
            triggerIds ??= new List<string>();
            triggerIds.RemoveAll(a => a == null);
            exceptionActionIds ??= new List<string>();
            exceptionActionIds.RemoveAll(a => a == null);
            initialResources ??= new List<MissionResource>();
            initialResources.RemoveAll(r => r == null);
            data ??= new List<MissionDataEntry>();
            data.RemoveAll(d => d == null);
            if (revision < 1) revision = 1;
        }
    }

    /// <summary>MissionRecord 的 Scribe 适配：完整保留模板快照、执行对象、进度、资源、结果、受阻原因、历史、暂停/保留与批次追溯。</summary>
    public sealed partial class MissionRecord : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref missionId, "missionId", "");
            Scribe_Values.Look(ref templateId, "templateId", "");
            Scribe_Values.Look(ref templateName, "templateName", "");
            Scribe_Values.Look(ref templateRevision, "templateRevision", 0);
            Scribe_Values.Look(ref templateDescription, "templateDescription", "");
            Scribe_Collections.Look(ref actionIds, "actionIds", LookMode.Value);
            Scribe_Collections.Look(ref triggerIds, "triggerIds", LookMode.Value);
            Scribe_Values.Look(ref requiredCapabilities, "requiredCapabilities", CraftCapabilities.None);
            Scribe_Collections.Look(ref exceptionActionIds, "exceptionActionIds", LookMode.Value);
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref flightProgramId, "flightProgramId", "");
            Scribe_Values.Look(ref notes, "notes", "");
            Scribe_Collections.Look(ref data, "data", LookMode.Deep);

            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref craftName, "craftName", "");

            Scribe_Values.Look(ref status, "status", MissionStatus.Pending);
            Scribe_Values.Look(ref statusBeforePause, "statusBeforePause", MissionStatus.Pending);
            Scribe_Values.Look(ref currentActionIndex, "currentActionIndex", 0);
            Scribe_Values.Look(ref completedActionCount, "completedActionCount", 0);
            Scribe_Values.Look(ref totalActions, "totalActions", 0);
            Scribe_Values.Look(ref currentActionProgress, "currentActionProgress", 0.0);
            Scribe_Values.Look(ref currentActionMessage, "currentActionMessage", "");

            Scribe_Values.Look(ref blockedReason, "blockedReason", "");
            Scribe_Values.Look(ref blockedCount, "blockedCount", 0);
            Scribe_Values.Look(ref lastBlockedTick, "lastBlockedTick", -1);
            Scribe_Values.Look(ref lastBlockedCode, "lastBlockedCode", "");
            Scribe_Values.Look(ref resultCode, "resultCode", "");
            Scribe_Values.Look(ref resultMessage, "resultMessage", "");
            Scribe_Values.Look(ref success, "success", false);

            Scribe_Values.Look(ref retained, "retained", false);

            Scribe_Values.Look(ref createdTick, "createdTick", -1);
            Scribe_Values.Look(ref startedTick, "startedTick", -1);
            Scribe_Values.Look(ref finishedTick, "finishedTick", -1);
            Scribe_Values.Look(ref lastAdvanceTick, "lastAdvanceTick", -1);
            Scribe_Values.Look(ref advanceCount, "advanceCount", 0);
            Scribe_Collections.Look(ref resources, "resources", LookMode.Deep);
            Scribe_Collections.Look(ref history, "history", LookMode.Deep);
            Scribe_Values.Look(ref nextHistorySequence, "nextHistorySequence", 1);
            Scribe_Values.Look(ref historyDropped, "historyDropped", 0);

            Scribe_Values.Look(ref batchId, "batchId", "");
            Scribe_Values.Look(ref fromBatch, "fromBatch", false);

            if (Scribe.mode == LoadSaveMode.PostLoadInit) NormalizeAfterLoad();
        }

        private void NormalizeAfterLoad()
        {
            missionId ??= "";
            templateId ??= "";
            templateName ??= "";
            templateDescription ??= "";
            designId ??= "";
            flightProgramId ??= "";
            notes ??= "";
            craftName ??= "";
            currentActionMessage ??= "";
            blockedReason ??= "";
            lastBlockedCode ??= "";
            resultCode ??= "";
            resultMessage ??= "";
            batchId ??= "";
            actionIds ??= new List<string>();
            actionIds.RemoveAll(a => a == null);
            triggerIds ??= new List<string>();
            triggerIds.RemoveAll(a => a == null);
            exceptionActionIds ??= new List<string>();
            exceptionActionIds.RemoveAll(a => a == null);
            data ??= new List<MissionDataEntry>();
            data.RemoveAll(d => d == null);
            resources ??= new List<MissionResource>();
            resources.RemoveAll(r => r == null);
            history ??= new List<MissionHistoryEntry>();
            history.RemoveAll(h => h == null);

            totalActions = actionIds.Count;
            if (currentActionIndex < 0) currentActionIndex = 0;
            if (currentActionIndex > totalActions) currentActionIndex = totalActions;
            if (completedActionCount < 0) completedActionCount = 0;
            if (completedActionCount > totalActions) completedActionCount = totalActions;
            if (currentActionProgress < 0.0) currentActionProgress = 0.0;
            if (currentActionProgress > 1.0) currentActionProgress = 1.0;
            if (blockedCount < 0) blockedCount = 0;
            if (historyDropped < 0) historyDropped = 0;
            int maxSequence = 0;
            for (int i = 0; i < history.Count; i++)
                if (history[i].sequence > maxSequence) maxSequence = history[i].sequence;
            if (nextHistorySequence < maxSequence + 1) nextHistorySequence = maxSequence + 1;
            if (nextHistorySequence < 1) nextHistorySequence = 1;
            if (createdTick < -1) createdTick = -1;
            if (startedTick < -1) startedTick = -1;
            if (finishedTick < -1) finishedTick = -1;
            if (lastAdvanceTick < -1) lastAdvanceTick = -1;
            if (lastBlockedTick < -1) lastBlockedTick = -1;
            if (advanceCount < 0) advanceCount = 0;
        }
    }

    /// <summary>
    /// 任务管理器（GameComponent，随存档持久化；阶段二 §4「任务编排与运行」，验收 S06）。
    /// 职责：模板库（提前保存/编辑/删除/从预设另存副本）、绑定成品航天器创建单体/批量任务、
    /// 显式推进（玩家/调试/系统调用 Advance/AdvanceAll/AdvanceBatch）、暂停/继续/取消/保留/替换执行对象、
    /// 以及 Scribe 存取。动作/触发条件/预设来自静态注册表，由子模组提供。
    /// 明确不做：自动调度、跨船同步/相互等待/联合编排（只留 IMissionCoordination 占位）；不设置全局并行/排队/中断优先级限制。
    /// 说明：任务创建时用 CraftRegistry + CraftCapabilityService 生成快照；未完工（Designing/UnderConstruction/
    /// Destroyed/Merged）或船籍不存在会被明确拒绝，不会延后自动创建。批量中某艘船被拒绝或被阻塞/失败都不影响其它船。
    /// </summary>
    public sealed class MissionManager : GameComponent
    {
        private List<MissionTemplate> templates = new();
        private List<MissionRecord> missions = new();
        private int nextMissionNumber = 1;
        private int nextTemplateNumber = 1;
        private int nextBatchNumber = 1;

        /// <summary>动作执行器（可注入 fake 执行器便于测试；子模组也可替换为自定义适配器）。默认执行注册表里的 IMissionAction.Execute。</summary>
        public IMissionExecutor Executor { get; set; } = RegisteredMissionActionExecutor.Instance;

        public MissionManager(Game game) { }

        public static MissionManager? Instance => Current.Game?.GetComponent<MissionManager>();

        public static MissionManager Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("MissionManager requires Current.Game.");
            MissionManager? manager = game.GetComponent<MissionManager>();
            if (manager == null)
            {
                manager = new MissionManager(game);
                game.components.Add(manager);
            }
            return manager;
        }

        /// <summary>多船协同/自动调度当前明确不可用（占位，不做调度）。</summary>
        public static bool BatchCoordinationAvailable => false;

        public static string DescribeCoordinationUnavailable() => MissionCoordinationRules.UnavailableReason;

        /// <summary>玩家/本地模板库（只读；修改走 SaveTemplate/DuplicateTemplate/DeleteTemplate）。</summary>
        public IReadOnlyList<MissionTemplate> LibraryTemplates => templates;

        /// <summary>全部任务实例（只读；按创建顺序）。</summary>
        public IReadOnlyList<MissionRecord> Missions => missions;

        public MissionRecord? Get(string missionId)
        {
            if (string.IsNullOrWhiteSpace(missionId)) return null;
            for (int i = 0; i < missions.Count; i++)
                if (missions[i] != null && missions[i].missionId == missionId) return missions[i];
            return null;
        }

        public List<MissionRecord> GetByCraft(int craftId)
        {
            var result = new List<MissionRecord>();
            for (int i = 0; i < missions.Count; i++)
                if (missions[i] != null && missions[i].craftId == craftId) result.Add(missions[i]);
            return result;
        }

        public List<MissionRecord> GetByBatch(string batchId)
        {
            var result = new List<MissionRecord>();
            if (string.IsNullOrWhiteSpace(batchId)) return result;
            for (int i = 0; i < missions.Count; i++)
                if (missions[i] != null && missions[i].batchId == batchId) result.Add(missions[i]);
            return result;
        }

        // ── 模板库 ─────────────────────────────────────────────────────────

        /// <summary>全部可用模板（玩家模板库 + 子模组预设），返回副本列表，供界面/规划读取。</summary>
        public List<MissionTemplate> AllTemplates()
        {
            var list = new List<MissionTemplate>();
            for (int i = 0; i < templates.Count; i++) if (templates[i] != null) list.Add(templates[i].Clone());
            IReadOnlyList<MissionPreset> presets = MissionPresetRegistry.Presets;
            for (int i = 0; i < presets.Count; i++)
                if (presets[i]?.template != null) list.Add(presets[i].template.Clone());
            return list;
        }

        /// <summary>解析模板：先查玩家模板库，再查预设注册表；返回副本（改模板请走 SaveTemplate）。</summary>
        public MissionTemplate? ResolveTemplate(string templateId)
        {
            if (string.IsNullOrWhiteSpace(templateId)) return null;
            for (int i = 0; i < templates.Count; i++)
                if (templates[i] != null && templates[i].id == templateId) return templates[i].Clone();
            MissionPreset? preset = MissionPresetRegistry.Find(templateId);
            return preset?.template?.Clone();
        }

        /// <summary>
        /// 保存玩家模板（提前保存/编辑；模板可以先于任何航天器存在，designId/flightProgramId 只是可选引用）。
        /// 空 id 自动分配；同 id 覆盖并修订号 +1；禁止覆盖预设 id（请另存副本）；只做结构校验，
        /// 未注册动作/触发条件在创建任务或推进时给出明确原因。
        /// </summary>
        public MissionTemplate? SaveTemplate(MissionTemplate template, out string error)
        {
            error = "";
            if (template == null) { error = "模板不能为空。"; return null; }
            List<string> problems = MissionTemplateRules.StructuralProblems(template);
            if (problems.Count > 0) { error = "模板无效：" + string.Join("；", problems); return null; }
            MissionTemplate copy = template.Clone();
            copy.isPreset = false;
            if (string.IsNullOrWhiteSpace(copy.source)) copy.source = "player";
            if (string.IsNullOrWhiteSpace(copy.id)) copy.id = NextTemplateId();
            if (MissionPresetRegistry.Find(copy.id) != null)
            {
                error = $"模板 id `{copy.id}` 与预设冲突；不能覆盖子模组预设，请另存为副本（换新 id）。";
                return null;
            }
            int index = templates.FindIndex(t => t != null && t.id == copy.id);
            if (index >= 0)
            {
                int oldRevision = Math.Max(1, templates[index].revision);
                copy.revision = Math.Max(oldRevision, copy.revision) + 1;
                templates[index] = copy;
            }
            else
            {
                copy.revision = Math.Max(1, copy.revision);
                templates.Add(copy);
            }
            return copy.Clone();
        }

        /// <summary>从已有模板（玩家库或预设）另存可编辑副本（预设/专家编辑的标准路径）。</summary>
        public MissionTemplate? DuplicateTemplate(string sourceId, out string error)
        {
            error = "";
            MissionTemplate? source = ResolveTemplate(sourceId);
            if (source == null) { error = $"未找到模板 `{sourceId}`（模板库与预设注册表均无）。"; return null; }
            MissionTemplate copy = source.Clone();
            copy.id = NextTemplateId();
            copy.name = string.IsNullOrWhiteSpace(copy.name) ? "未命名任务模板" : copy.name + " 副本";
            copy.isPreset = false;
            copy.source = "player";
            copy.revision = 1;
            templates.Add(copy);
            return copy.Clone();
        }

        /// <summary>删除玩家模板库中的模板；预设不可删除（由子模组注册表管理）。</summary>
        public bool DeleteTemplate(string id, out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(id)) { error = "模板 id 为空。"; return false; }
            int index = templates.FindIndex(t => t != null && t.id == id);
            if (index >= 0)
            {
                templates.RemoveAt(index);
                return true;
            }
            if (MissionPresetRegistry.Find(id) != null)
            {
                error = $"模板 `{id}` 是子模组预设，不能从玩家模板库删除。";
                return false;
            }
            error = $"模板库中不存在 `{id}`。";
            return false;
        }

        // ── 创建任务 ───────────────────────────────────────────────────────

        /// <summary>按模板 id 创建单体任务；绑定未完工/不存在航天器会被明确拒绝（不延后自动创建）。</summary>
        public MissionCreateResult CreateMission(string templateId, int craftId)
        {
            MissionTemplate? template = ResolveTemplate(templateId);
            if (template == null)
                return MissionCreateResult.Fail(templateId ?? "", craftId, $"未找到任务模板 `{templateId}`（模板库与预设注册表均无）；未创建任务。");
            return CreateMissionInternal(template, craftId, "", false);
        }

        /// <summary>用一份模板定义（例如专家自编/预设读取的副本）直接创建单体任务，不写入模板库。</summary>
        public MissionCreateResult CreateMissionFromTemplate(MissionTemplate template, int craftId)
            => CreateMissionInternal(template, craftId, "", false);

        /// <summary>
        /// 批量创建：每艘成品船独立实例、独立进度/资源/结果；某艘船未完工会被明确拒绝且不加入，
        /// 不拖累其它船；单艘阻塞/失败不影响其它实例。没有跨船同步或相互等待。
        /// </summary>
        public MissionBatchResult CreateBatch(string templateId, IEnumerable<int> craftIds)
        {
            MissionTemplate? template = ResolveTemplate(templateId);
            if (template == null)
                return new MissionBatchResult { success = false, templateId = templateId ?? "", message = $"未找到任务模板 `{templateId}`（模板库与预设注册表均无）；未创建任何任务。" };
            return CreateBatchInternal(template, craftIds);
        }

        /// <summary>用模板定义直接批量创建（不写入模板库）。语义同 CreateBatch。</summary>
        public MissionBatchResult CreateBatchFromTemplate(MissionTemplate template, IEnumerable<int> craftIds)
            => CreateBatchInternal(template, craftIds);

        private MissionBatchResult CreateBatchInternal(MissionTemplate? template, IEnumerable<int>? craftIds)
        {
            var result = new MissionBatchResult { templateId = template?.id ?? "" };
            if (template == null) { result.message = "任务模板为空；未创建任何任务。"; return result; }
            var ids = new List<int>();
            if (craftIds != null) foreach (int craftId in craftIds) ids.Add(craftId);
            if (ids.Count == 0) { result.message = "未选择任何航天器；未创建任务。"; return result; }

            string batchId = NextBatchId();
            result.batchId = batchId;
            for (int i = 0; i < ids.Count; i++)
            {
                MissionCreateResult item = CreateMissionInternal(template, ids[i], batchId, true);
                if (item.success && item.mission != null)
                {
                    item.mission.AddHistory(MissionHistoryKind.BatchCreated, item.mission.createdTick,
                        $"由批量 `{batchId}` 创建（第 {i + 1} 项，共 {ids.Count} 项）；本实例独立记录进度/资源/结果，不跨船共享状态、不相互等待。");
                }
                result.items.Add(item);
            }

            int created = result.CreatedCount;
            int rejected = result.RejectedCount;
            result.success = created > 0;
            var parts = new List<string>
            {
                $"批量 `{batchId}`：模板「{template.name}」共 {ids.Count} 项，创建 {created} 个任务，拒绝 {rejected} 项。"
            };
            for (int i = 0; i < result.items.Count; i++)
            {
                MissionCreateResult item = result.items[i];
                if (item == null) continue;
                if (item.success && item.mission != null) parts.Add($"#{item.craftId} → {item.mission.missionId}（已创建）");
                else parts.Add($"#{item.craftId} 拒绝：{item.reason}");
            }
            result.message = string.Join(" ", parts);
            return result;
        }

        private MissionCreateResult CreateMissionInternal(MissionTemplate? template, int craftId, string batchId, bool fromBatch)
        {
            string templateId = template?.id ?? "";
            if (template == null) return MissionCreateResult.Fail(templateId, craftId, "任务模板为空。");

            // 1) 先校验执行对象：必须真实存在且为成品/就绪状态（Designing/UnderConstruction/Destroyed/Merged 明确拒绝）。
            MissionCraftSnapshot craft = CaptureCraft(craftId);
            MissionCheckResult bindCheck = MissionCraftRules.CheckBindable(craft);
            if (!bindCheck.available) return MissionCreateResult.Fail(templateId, craftId, bindCheck.reason);

            // 2) 模板结构与注册引用：缺失时给出具体到动作/触发条件的原因，不创建实例。
            List<string> problems = MissionTemplateRules.StructuralProblems(template);
            if (problems.Count > 0) return MissionCreateResult.Fail(templateId, craftId, "模板无效：" + string.Join("；", problems));
            List<string> missingActions = MissionTemplateRules.MissingActions(template);
            if (missingActions.Count > 0)
                return MissionCreateResult.Fail(templateId, craftId,
                    $"模板 `{templateId}` 引用了未注册的动作：{string.Join("、", missingActions)}（需要对应子模组提供）；未创建实际任务。");
            List<string> missingTriggers = MissionTemplateRules.MissingTriggers(template);
            if (missingTriggers.Count > 0)
                return MissionCreateResult.Fail(templateId, craftId,
                    $"模板 `{templateId}` 引用了未注册的触发条件：{string.Join("、", missingTriggers)}（需要对应子模组提供）；未创建实际任务。");

            // 3) 深拷贝模板快照与初始资源：实例与模板/同批其它实例不共享任何可变对象。
            MissionTemplate snapshot = template.Clone();
            snapshot.isPreset = false;
            var record = new MissionRecord
            {
                missionId = NextMissionId(),
                templateId = snapshot.id,
                templateName = snapshot.name,
                templateRevision = snapshot.revision,
                templateDescription = snapshot.description,
                requiredCapabilities = snapshot.requiredCapabilities,
                designId = snapshot.designId,
                flightProgramId = snapshot.flightProgramId,
                notes = snapshot.notes,
                craftId = craft.craftId,
                craftName = craft.name,
                status = MissionStatus.Pending,
                statusBeforePause = MissionStatus.Pending,
                totalActions = snapshot.actionIds.Count,
                batchId = batchId ?? "",
                fromBatch = fromBatch,
                createdTick = SafeCurrentTick()
            };
            for (int i = 0; i < snapshot.actionIds.Count; i++) record.actionIds.Add(snapshot.actionIds[i]);
            for (int i = 0; i < snapshot.triggerIds.Count; i++) record.triggerIds.Add(snapshot.triggerIds[i]);
            for (int i = 0; i < snapshot.exceptionActionIds.Count; i++) record.exceptionActionIds.Add(snapshot.exceptionActionIds[i]);
            for (int i = 0; i < snapshot.initialResources.Count; i++) record.resources.Add(snapshot.initialResources[i].Clone());
            for (int i = 0; i < snapshot.data.Count; i++) record.data.Add(snapshot.data[i].Clone());

            string createdMessage = $"创建任务：模板「{record.templateName}」{record.templateId} v{record.templateRevision}；执行航天器「{record.craftName}」#{record.craftId}（{craft.state}）；动作 {record.actionIds.Count} 个"
                + (record.fromBatch ? $"；批量 `{record.batchId}`" : "") + "。";
            record.AddHistory(MissionHistoryKind.Created, record.createdTick, createdMessage);
            if (record.exceptionActionIds.Count > 0)
            {
                record.AddHistory(MissionHistoryKind.ExceptionDeclared, record.createdTick,
                    $"模板声明了异常处理动作：{string.Join("、", record.exceptionActionIds)}；框架不自动执行统一应急行为，是否/何时执行由预设、子模组或玩家决定。",
                    code: "exception-actions-declared");
            }
            missions.Add(record);

            return new MissionCreateResult
            {
                success = true,
                templateId = record.templateId,
                craftId = craftId,
                mission = record,
                message = $"已创建任务 `{record.missionId}`：模板「{record.templateName}」，执行航天器「{record.craftName}」#{craftId}，动作 {record.actionIds.Count} 个。"
            };
        }

        // ── 推进（显式；不自动调度）──────────────────────────────────────

        /// <summary>推进单个任务（玩家/调试/系统显式调用）。异常在边界隔离；返回本次结果摘要。</summary>
        public MissionAdvanceResult Advance(string missionId, int tick = -1, int maxActions = MissionOrchestrator.DefaultMaxActionsPerAdvance)
        {
            MissionRecord? mission = Get(missionId);
            if (mission == null) return new MissionAdvanceResult { missionId = missionId ?? "", message = $"未找到任务 `{missionId}`。" };
            return AdvanceInternal(mission, ResolveTick(tick), maxActions);
        }

        /// <summary>
        /// 显式推进全部未结束、未暂停的任务：逐个实例独立推进（不是跨船同步/等待）；某个失败或受阻不影响后续实例。
        /// 返回每个被推进实例的结果（跳过已结束/已暂停的实例）。
        /// </summary>
        public List<MissionAdvanceResult> AdvanceAll(int tick = -1, int maxActions = MissionOrchestrator.DefaultMaxActionsPerAdvance)
        {
            var results = new List<MissionAdvanceResult>();
            int now = ResolveTick(tick);
            var snapshot = new List<MissionRecord>(missions);
            for (int i = 0; i < snapshot.Count; i++)
            {
                MissionRecord? mission = snapshot[i];
                if (mission == null || mission.IsTerminal || mission.status == MissionStatus.Paused) continue;
                results.Add(AdvanceInternal(mission, now, maxActions));
            }
            return results;
        }

        /// <summary>显式推进某一批次的全部实例（逐个独立推进，不做跨船同步/等待）；语义同 AdvanceAll。</summary>
        public List<MissionAdvanceResult> AdvanceBatch(string batchId, int tick = -1, int maxActions = MissionOrchestrator.DefaultMaxActionsPerAdvance)
        {
            var results = new List<MissionAdvanceResult>();
            if (string.IsNullOrWhiteSpace(batchId)) return results;
            int now = ResolveTick(tick);
            var snapshot = new List<MissionRecord>(missions);
            for (int i = 0; i < snapshot.Count; i++)
            {
                MissionRecord? mission = snapshot[i];
                if (mission == null || mission.batchId != batchId || mission.IsTerminal || mission.status == MissionStatus.Paused) continue;
                results.Add(AdvanceInternal(mission, now, maxActions));
            }
            return results;
        }

        private MissionAdvanceResult AdvanceInternal(MissionRecord mission, int tick, int maxActions)
        {
            try
            {
                return MissionOrchestrator.Advance(mission, Executor ?? RegisteredMissionActionExecutor.Instance, CaptureCraft, tick, maxActions);
            }
            catch (Exception e)
            {
                // 最后一道边界：异常不得冒到 UI/游戏循环；该实例记为失败并留痕，其它实例不受影响。
                string msg = "任务推进异常，已安全退出：" + e.Message;
                mission.status = MissionStatus.Failed;
                mission.success = false;
                mission.resultCode = "orchestrator-exception";
                mission.resultMessage = msg;
                mission.blockedReason = "";
                mission.currentActionMessage = "";
                mission.finishedTick = tick;
                mission.AddHistory(MissionHistoryKind.Failed, tick, $"任务失败（orchestrator-exception）：{msg}", code: "orchestrator-exception");
                return new MissionAdvanceResult
                {
                    missionId = mission.missionId, advanced = true, failed = true, status = mission.status,
                    currentActionIndex = mission.currentActionIndex, message = msg
                };
            }
        }

        // ── 控制操作 ───────────────────────────────────────────────────────

        public MissionOperationResult Pause(string missionId, int tick = -1)
        {
            MissionRecord? mission = Get(missionId);
            if (mission == null) return MissionOperationResult.Fail($"未找到任务 `{missionId}`。");
            return MissionOrchestrator.Pause(mission, ResolveTick(tick));
        }

        public MissionOperationResult Resume(string missionId, int tick = -1)
        {
            MissionRecord? mission = Get(missionId);
            if (mission == null) return MissionOperationResult.Fail($"未找到任务 `{missionId}`。");
            return MissionOrchestrator.Resume(mission, ResolveTick(tick));
        }

        public MissionOperationResult Cancel(string missionId, int tick = -1, string reason = "")
        {
            MissionRecord? mission = Get(missionId);
            if (mission == null) return MissionOperationResult.Fail($"未找到任务 `{missionId}`。");
            return MissionOrchestrator.Cancel(mission, ResolveTick(tick), reason);
        }

        public MissionOperationResult SetRetained(string missionId, bool retained, int tick = -1)
        {
            MissionRecord? mission = Get(missionId);
            if (mission == null) return MissionOperationResult.Fail($"未找到任务 `{missionId}`。");
            return MissionOrchestrator.SetRetained(mission, retained, ResolveTick(tick));
        }

        /// <summary>替换执行对象：新航天器必须真实存在且成品/就绪；保留进度/资源/历史；未完工/已销毁/已并入明确拒绝。</summary>
        public MissionOperationResult ReplaceExecutor(string missionId, int newCraftId, int tick = -1)
        {
            MissionRecord? mission = Get(missionId);
            if (mission == null) return MissionOperationResult.Fail($"未找到任务 `{missionId}`。");
            MissionCraftSnapshot snapshot = CaptureCraft(newCraftId);
            return MissionOrchestrator.ReplaceExecutor(mission, snapshot, ResolveTick(tick));
        }

        // ── 航天器快照 ─────────────────────────────────────────────────────

        /// <summary>从 CraftRegistry + CraftCapabilityService 生成执行航天器快照（纯核判定用；能力缺失/异常不伪报）。</summary>
        public MissionCraftSnapshot CaptureCraft(int craftId)
        {
            var snapshot = new MissionCraftSnapshot { craftId = craftId };
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null)
            {
                snapshot.notes.Add("CraftRegistry 不可用。");
                return snapshot;
            }
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null)
            {
                snapshot.exists = false;
                snapshot.notes.Add($"未找到航天器 #{craftId}。");
                return snapshot;
            }
            snapshot.exists = true;
            snapshot.name = craft.name ?? "";
            snapshot.kind = craft.kind;
            snapshot.state = craft.state;
            snapshot.mapId = craft.mapId;
            snapshot.designId = craft.designId ?? "";
            try
            {
                snapshot.capabilities = CraftCapabilityService.Get(craft);
            }
            catch (Exception e)
            {
                // 能力评估异常按「无能力」处理（保守、不伪报可用），并把原因写入快照备注。
                snapshot.capabilities = CraftCapabilities.None;
                snapshot.notes.Add("能力评估失败（按无能力处理，不伪报）：" + e.Message);
            }
            return snapshot;
        }

        // ── 持久化 ─────────────────────────────────────────────────────────

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref templates, "missionTemplates", LookMode.Deep);
            Scribe_Collections.Look(ref missions, "missionRecords", LookMode.Deep);
            Scribe_Values.Look(ref nextMissionNumber, "missionNextMissionNumber", 1);
            Scribe_Values.Look(ref nextTemplateNumber, "missionNextTemplateNumber", 1);
            Scribe_Values.Look(ref nextBatchNumber, "missionNextBatchNumber", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                templates ??= new List<MissionTemplate>();
                templates.RemoveAll(t => t == null);
                missions ??= new List<MissionRecord>();
                missions.RemoveAll(m => m == null);

                int maxMission = 0;
                int maxTemplate = 0;
                int maxBatch = 0;
                for (int i = 0; i < templates.Count; i++)
                {
                    MissionTemplate t = templates[i];
                    if (string.IsNullOrWhiteSpace(t.id)) t.id = "mission-template-" + (nextTemplateNumber++);
                    maxTemplate = Math.Max(maxTemplate, MaxNumericSuffix("mission-template-", t.id));
                }
                for (int i = 0; i < missions.Count; i++)
                {
                    MissionRecord m = missions[i];
                    if (string.IsNullOrWhiteSpace(m.missionId)) m.missionId = "mission-" + (nextMissionNumber++);
                    maxMission = Math.Max(maxMission, MaxNumericSuffix("mission-", m.missionId));
                    maxBatch = Math.Max(maxBatch, MaxNumericSuffix("mission-batch-", m.batchId));
                }
                nextMissionNumber = Math.Max(1, Math.Max(nextMissionNumber, maxMission + 1));
                nextTemplateNumber = Math.Max(1, Math.Max(nextTemplateNumber, maxTemplate + 1));
                nextBatchNumber = Math.Max(1, Math.Max(nextBatchNumber, maxBatch + 1));
            }
        }

        public override void StartedNewGame()
        {
            templates.Clear();
            missions.Clear();
            nextMissionNumber = 1;
            nextTemplateNumber = 1;
            nextBatchNumber = 1;
        }

        // ── 内部工具 ───────────────────────────────────────────────────────

        private string NextMissionId()
        {
            while (true)
            {
                string id = "mission-" + nextMissionNumber++;
                bool used = false;
                for (int i = 0; i < missions.Count; i++)
                    if (missions[i] != null && missions[i].missionId == id) { used = true; break; }
                if (!used) return id;
            }
        }

        private string NextTemplateId()
        {
            while (true)
            {
                string id = "mission-template-" + nextTemplateNumber++;
                bool used = MissionPresetRegistry.Find(id) != null;
                if (!used)
                    for (int i = 0; i < templates.Count; i++)
                        if (templates[i] != null && templates[i].id == id) { used = true; break; }
                if (!used) return id;
            }
        }

        private string NextBatchId()
        {
            while (true)
            {
                string id = "mission-batch-" + nextBatchNumber++;
                bool used = false;
                for (int i = 0; i < missions.Count; i++)
                    if (missions[i] != null && missions[i].batchId == id) { used = true; break; }
                if (!used) return id;
            }
        }

        private static int MaxNumericSuffix(string prefix, string? id)
        {
            if (string.IsNullOrEmpty(id) || !id!.StartsWith(prefix, StringComparison.Ordinal)) return 0;
            string tail = id.Substring(prefix.Length);
            return int.TryParse(tail, out int value) ? value : 0;
        }

        private static int SafeCurrentTick()
        {
            try { return Find.TickManager?.TicksGame ?? 0; }
            catch { return 0; }
        }

        private static int ResolveTick(int tick) => tick >= 0 ? tick : SafeCurrentTick();
    }
}
