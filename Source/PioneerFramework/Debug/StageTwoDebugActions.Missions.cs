using System;
using System.Collections.Generic;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 阶段二 S06 任务演示的调试夹具（由 lead 接入「PFL 测试」菜单；不自动注册为全局玩法内容）：
    /// · 示例动作 example.prepare / example.execute / example.report / example.abort；
    /// · 示例预设 mission-example-s06「S06 轨道勘测」（动作序列 + 触发条件 manual + 所需能力 机动|通信 + 异常处理动作 + 初始燃料资源）；
    /// · 菜单入口：打开任务窗口、注册示例预设、S06 批量演示（3 艘成品船，其中 1 艘缺通信受阻，另 2 艘各自完成）、
    ///   给演示船补授通信能力后重试、显式推进全部任务。
    /// 示例内容只在调用注册方法/菜单后存在，不写成全局玩法限制；普通玩家/子模组可用自己的动作/触发/预设。
    /// 调试夹具只创建船籍记录（无地图/无实体），用于验证任务系统语义；真实成品航天器应由制造流程产出。
    /// </summary>
    public static class StageTwoDebugActionsMissions
    {
        public const string ExamplePresetId = "mission-example-s06";
        public const string ActionPrepareId = "example.prepare";
        public const string ActionExecuteId = "example.execute";
        public const string ActionReportId = "example.report";
        public const string ActionAbortId = "example.abort";

        /// <summary>最近一次 S06 演示的批次/船号（供“补授通信后重试”菜单使用）。</summary>
        public static string LastBatchId { get; private set; } = "";
        public static IReadOnlyList<int> LastDemoCraftIds => lastDemoCraftIds;

        private static readonly List<int> lastDemoCraftIds = new();
        private static int demoSequence = 1;

        // ── 示例动作 ───────────────────────────────────────────────────────

        private sealed class ExamplePrepareAction : IMissionAction
        {
            public string Id => ActionPrepareId;
            public string Label => "示例：任务准备";
            public string Description => "调试/验收示例动作：确认执行航天器真实存在后完成准备。";
            public CraftCapabilities RequiredCapabilities => CraftCapabilities.None;
            public MissionCheckResult Check(MissionActionContext context)
                => context.craft.exists ? MissionCheckResult.Ok() : MissionCheckResult.No("执行航天器不存在，无法准备。");
            public MissionActionResult Execute(MissionActionContext context)
                => MissionActionResult.Success("示例准备完成（执行航天器 #" + context.craft.craftId + "）。", "example-prepared");
        }

        private sealed class ExampleExecuteAction : IMissionAction
        {
            public string Id => ActionExecuteId;
            public string Label => "示例：执行任务";
            public string Description => "调试/验收示例动作：需要机动能力，消耗 2 示例燃料。";
            public CraftCapabilities RequiredCapabilities => CraftCapabilities.Mobility;
            public MissionCheckResult Check(MissionActionContext context)
                => context.craft.exists ? MissionCheckResult.Ok() : MissionCheckResult.No("执行航天器不存在。");
            public MissionActionResult Execute(MissionActionContext context)
            {
                MissionActionResult result = MissionActionResult.Success("示例执行完成（执行航天器 #" + context.craft.craftId + "）。", "example-executed");
                result.WithResource(MissionResourceChange.Consume("fuel", 2.0, "示例燃料", "u"));
                return result;
            }
        }

        private sealed class ExampleReportAction : IMissionAction
        {
            public string Id => ActionReportId;
            public string Label => "示例：回报结果";
            public string Description => "调试/验收示例动作：需要通信能力，回报任务结果。";
            public CraftCapabilities RequiredCapabilities => CraftCapabilities.Communication;
            public MissionCheckResult Check(MissionActionContext context)
                => context.craft.exists ? MissionCheckResult.Ok() : MissionCheckResult.No("执行航天器不存在。");
            public MissionActionResult Execute(MissionActionContext context)
                => MissionActionResult.Success("示例结果已回报（执行航天器 #" + context.craft.craftId + "）。", "example-reported");
        }

        private sealed class ExampleAbortAction : IMissionAction
        {
            public string Id => ActionAbortId;
            public string Label => "示例：异常处理（不自动执行）";
            public string Description => "调试/验收示例：由预设声明为异常处理动作；框架不自动执行，是否/何时执行由预设、子模组或玩家决定。";
            public CraftCapabilities RequiredCapabilities => CraftCapabilities.None;
            public MissionCheckResult Check(MissionActionContext context) => MissionCheckResult.Ok();
            public MissionActionResult Execute(MissionActionContext context)
                => MissionActionResult.Success("示例异常处理动作已执行（需由预设/子模组/玩家显式调用）。", "example-abort");
        }

        // ── 示例预设 ───────────────────────────────────────────────────────

        public static MissionPreset BuildExamplePreset()
        {
            var template = new MissionTemplate
            {
                id = ExamplePresetId,
                name = "示例：S06 轨道勘测",
                description = "调试/验收示例预设：准备 → 执行（机动，耗 2 燃料）→ 回报（通信）。模板要求 机动 + 通信；缺少通信的船会在推进时受阻，只阻塞该实例。",
                requiredCapabilities = CraftCapabilities.Mobility | CraftCapabilities.Communication,
                isPreset = true,
                source = "PFL StageTwoDebug（示例，不自动注册）",
                designId = "",
                flightProgramId = "",
                notes = "示例预设，不是全局玩法限制；玩家可另存为自建模板后修改动作/能力/异常处理动作。",
                initialResources = { new MissionResource { key = "fuel", label = "示例燃料", unit = "u", amount = 10.0 } }
            };
            template.actionIds.Add(ActionPrepareId);
            template.actionIds.Add(ActionExecuteId);
            template.actionIds.Add(ActionReportId);
            template.triggerIds.Add(ManualMissionTrigger.TriggerId);
            template.exceptionActionIds.Add(ActionAbortId);
            return new MissionPreset
            {
                id = ExamplePresetId,
                name = "示例：S06 轨道勘测",
                description = "S06 调试示例：三艘成品船批量下达，其中缺少通信能力的船受阻，其余两艘各自完成。",
                source = "PFL StageTwoDebug（示例，不自动注册）",
                template = template
            };
        }

        // ── 注册/注销示例内容 ──────────────────────────────────────────────

        /// <summary>注册示例动作 + 示例预设（幂等；manual 触发条件缺失时补注册）。返回是否全部就绪与可读说明。</summary>
        public static bool RegisterExampleContent(out string message)
        {
            var notes = new List<string>();
            bool ok = true;
            RegisterAction(new ExamplePrepareAction(), notes, ref ok);
            RegisterAction(new ExampleExecuteAction(), notes, ref ok);
            RegisterAction(new ExampleReportAction(), notes, ref ok);
            RegisterAction(new ExampleAbortAction(), notes, ref ok);

            if (MissionTriggerRegistry.Find(ManualMissionTrigger.TriggerId) == null)
            {
                if (MissionTriggerRegistry.Register(new ManualMissionTrigger(), out string triggerError))
                    notes.Add("已注册内置触发条件 [manual]");
                else { ok = false; notes.Add("注册触发条件 [manual] 失败：" + triggerError); }
            }

            if (MissionPresetRegistry.Find(ExamplePresetId) == null)
            {
                if (MissionPresetRegistry.Register(BuildExamplePreset(), out string presetError))
                    notes.Add("已注册示例预设 [" + ExamplePresetId + "]");
                else { ok = false; notes.Add("注册示例预设失败：" + presetError); }
            }
            else notes.Add("示例预设 [" + ExamplePresetId + "] 已存在");
            message = string.Join("；", notes);
            return ok;
        }

        /// <summary>注销示例动作/预设（测试清理/重载用；不注销框架内置 manual 触发条件）。</summary>
        public static void UnregisterExampleContent()
        {
            MissionPresetRegistry.Unregister(ExamplePresetId);
            MissionActionRegistry.Unregister(ActionPrepareId);
            MissionActionRegistry.Unregister(ActionExecuteId);
            MissionActionRegistry.Unregister(ActionReportId);
            MissionActionRegistry.Unregister(ActionAbortId);
            lastDemoCraftIds.Clear();
            LastBatchId = "";
        }

        private static void RegisterAction(IMissionAction action, List<string> notes, ref bool ok)
        {
            if (MissionActionRegistry.Find(action.Id) != null)
            {
                notes.Add("动作 [" + action.Id + "] 已存在");
                return;
            }
            if (MissionActionRegistry.Register(action, out string error)) notes.Add("已注册示例动作 [" + action.Id + "]");
            else { ok = false; notes.Add("注册示例动作 [" + action.Id + "] 失败：" + error); }
        }

        // ── S06 调试演示（核心报告，可被测试直接调用）──────────────────────

        /// <summary>
        /// S06 演示：确保示例预设已注册，创建 3 艘成品船籍（A/B 具备 机动+通信，C 只有机动），
        /// 批量下达示例任务并显式推进一轮：A/B 各自完成，C 因缺通信受阻（只阻塞 C）。
        /// 返回可读摘要（不抛异常；失败时返回原因）。
        /// </summary>
        public static string BuildS06BatchDemoReport()
        {
            if (Current.Game == null) return "当前没有进行中的游戏，无法运行 S06 演示。";
            RegisterExampleContent(out _);
            CraftRegistry registry = CraftRegistry.Require();
            MissionManager manager = MissionManager.Require();
            int seq = demoSequence++;
            var craftIds = new List<int>();
            string[] names = { "S06 演示船 A", "S06 演示船 B", "S06 演示船 C（缺通信）" };
            for (int i = 0; i < 3; i++)
            {
                CraftRecord craft = registry.CreateCraft(null, CraftKind.Ship, names[i] + " #" + seq, factionId: 0);
                craft.state = CraftState.Ready;
                craft.capabilities = i < 2
                    ? CraftCapabilities.Mobility | CraftCapabilities.Communication
                    : CraftCapabilities.Mobility;
                craftIds.Add(craft.craftId);
            }

            MissionBatchResult batch = manager.CreateBatch(ExamplePresetId, craftIds);
            if (!batch.success && batch.CreatedCount == 0)
                return "S06 演示：批量创建失败：" + batch.message;

            manager.AdvanceBatch(batch.batchId);
            lastDemoCraftIds.Clear();
            lastDemoCraftIds.AddRange(craftIds);
            LastBatchId = batch.batchId;

            var parts = new List<string>();
            List<MissionRecord> created = manager.GetByBatch(batch.batchId);
            for (int i = 0; i < created.Count; i++)
            {
                MissionRecord m = created[i];
                if (m == null) continue;
                parts.Add("「" + m.craftName + "」" + m.missionId + "=" + m.status
                    + (m.status == MissionStatus.Blocked ? "（" + m.blockedReason + "）" : ""));
            }
            return "S06 演示：批量 " + batch.batchId + " 创建 " + batch.CreatedCount + "/" + batch.items.Count + "；" + string.Join("；", parts);
        }

        // ── 菜单入口（由 lead 接入 DebugTabMenu_PFL「91 航天计划（阶段二）」）──

        /// <summary>[菜单] 打开任务窗口（模板库/下达任务/任务列表）。</summary>
        public static void OpenMissionWindow() => MissionWindowLauncher.Show();

        /// <summary>[菜单] 注册示例动作与示例预设（S06；幂等；不写成全局玩法限制）。</summary>
        public static void RegisterExamplePreset()
        {
            bool ok = RegisterExampleContent(out string message);
            Messages.Message((ok ? "任务示例内容已就绪：" : "任务示例内容注册异常：") + message, ok ? MessageTypeDefOf.PositiveEvent : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>[菜单] S06 批量演示：3 艘成品船，1 艘缺通信受阻，另 2 艘各自完成。</summary>
        public static void DemoS06Batch()
        {
            string report = BuildS06BatchDemoReport();
            Messages.Message(report, MessageTypeDefOf.TaskCompletion, false);
            Log.Message("[PFL S06] " + report);
        }

        /// <summary>[菜单] 给 S06 演示船补授通信能力并重试（受阻实例解除阻塞并完成，不等待其它实例）。</summary>
        public static void RetryS06BatchAfterGrant()
        {
            if (Current.Game == null) return;
            if (lastDemoCraftIds.Count == 0 || string.IsNullOrEmpty(LastBatchId))
            {
                Messages.Message("还没有可重试的 S06 演示批次；请先运行“S06 演示：批量下达”。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            CraftRegistry registry = CraftRegistry.Require();
            MissionManager manager = MissionManager.Require();
            int granted = 0;
            for (int i = 0; i < lastDemoCraftIds.Count; i++)
            {
                CraftRecord? craft = registry.Get(lastDemoCraftIds[i]);
                if (craft == null) continue;
                CraftCapabilityService.Grant(craft, CraftCapabilities.Communication);
                granted++;
            }
            List<MissionAdvanceResult> results = manager.AdvanceBatch(LastBatchId);
            int completed = 0, blocked = 0, failed = 0;
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].completed) completed++;
                else if (results[i].blocked) blocked++;
                else if (results[i].failed) failed++;
            }
            Messages.Message("S06 演示重试：已为 " + granted + " 艘演示船补授通信能力；推进 " + results.Count + " 个实例：完成 " + completed + "，受阻 " + blocked + "，失败 " + failed + "。",
                blocked > 0 || failed > 0 ? MessageTypeDefOf.RejectInput : MessageTypeDefOf.TaskCompletion, false);
        }

        /// <summary>[菜单] 显式推进全部未暂停/未结束任务（逐个独立；不是跨船同步或自动调度）。</summary>
        public static void AdvanceAllMissions()
        {
            if (Current.Game == null) return;
            MissionManager manager = MissionManager.Require();
            List<MissionAdvanceResult> results = manager.AdvanceAll();
            int completed = 0, blocked = 0, failed = 0, other = 0;
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].completed) completed++;
                else if (results[i].blocked) blocked++;
                else if (results[i].failed) failed++;
                else other++;
            }
            Messages.Message("任务推进全部：共 " + results.Count + " 个可推进实例；完成 " + completed + "，受阻 " + blocked + "，失败 " + failed + "，其它 " + other + "。各实例独立，互不等待。",
                failed > 0 ? MessageTypeDefOf.RejectInput : MessageTypeDefOf.NeutralEvent, false);
        }
    }
}
