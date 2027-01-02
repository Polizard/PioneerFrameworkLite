using System;
using System.Collections.Generic;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// 任务纯核测试（阶段二 S06）：注册表、模板/实例数据独立性、绑定状态规则、
    /// 编排状态机（能力/触发/动作检查/失败/受阻/长时动作）、暂停/继续/取消/保留/替换执行对象、协同占位。
    /// 批量创建与 Scribe 持久化在 PioneerFramework.Tests/MissionRuntimeTests.cs 覆盖。
    /// </summary>
    public sealed class MissionCoreTests : IDisposable
    {
        private readonly List<string> trackedActionIds = new();
        private readonly List<string> trackedTriggerIds = new();
        private readonly List<string> trackedPresetIds = new();
        private readonly List<string> trackedCoordinationIds = new();

        public void Dispose()
        {
            for (int i = 0; i < trackedActionIds.Count; i++) MissionActionRegistry.Unregister(trackedActionIds[i]);
            for (int i = 0; i < trackedTriggerIds.Count; i++) MissionTriggerRegistry.Unregister(trackedTriggerIds[i]);
            for (int i = 0; i < trackedPresetIds.Count; i++) MissionPresetRegistry.Unregister(trackedPresetIds[i]);
            for (int i = 0; i < trackedCoordinationIds.Count; i++) MissionCoordinationRegistry.Unregister(trackedCoordinationIds[i]);
            MissionActionRegistry.Clear();
            MissionPresetRegistry.Clear();
            MissionCoordinationRegistry.Clear();
            MissionTriggerRegistry.ResetToDefaults();
        }

        // ── 测试夹具 ───────────────────────────────────────────────────────

        private sealed class TestAction : IMissionAction
        {
            public string id = "";
            public string label = "";
            public string description = "测试动作";
            public CraftCapabilities RequiredCapabilities { get; set; } = CraftCapabilities.None;
            public Func<MissionActionContext, MissionCheckResult>? check;
            public Func<MissionActionContext, MissionActionResult>? execute;
            public readonly List<string> calls = new();

            public string Id => id;
            public string Label => label;
            public string Description => description;

            public MissionCheckResult Check(MissionActionContext context)
                => check != null ? check(context) : MissionCheckResult.Ok();

            public MissionActionResult Execute(MissionActionContext context)
            {
                calls.Add(context.craft.craftId + ":" + context.actionId + "@" + context.tick);
                return execute != null ? execute(context) : MissionActionResult.Success("ok");
            }
        }

        private sealed class ToggleTrigger : IMissionTrigger
        {
            public string id = "test.wait";
            public bool ready;
            public string reason = "等待测试条件";
            public int evaluations;

            public string Id => id;
            public string Label => "测试触发条件";
            public string Description => "由测试切换 ready 的触发条件";

            public MissionTriggerResult Evaluate(MissionTriggerContext context)
            {
                evaluations++;
                return ready ? MissionTriggerResult.Ready() : MissionTriggerResult.Blocked(reason);
            }
        }

        private sealed class FailForCraftExecutor : IMissionExecutor
        {
            public int failCraftId = -1;
            public int calls;

            public MissionActionResult Execute(MissionActionContext context, IMissionAction action)
            {
                calls++;
                if (context.craft.craftId == failCraftId)
                    return MissionActionResult.Failed("injected", "注入失败（craft #" + failCraftId + "）");
                return action.Execute(context);
            }
        }

        private TestAction AddAction(TestAction action)
        {
            Assert.True(MissionActionRegistry.Register(action, out string error), error);
            trackedActionIds.Add(action.id);
            return action;
        }

        private ToggleTrigger AddTrigger(ToggleTrigger trigger)
        {
            Assert.True(MissionTriggerRegistry.Register(trigger, out string error), error);
            trackedTriggerIds.Add(trigger.id);
            return trigger;
        }

        private MissionPreset AddPreset(MissionPreset preset)
        {
            Assert.True(MissionPresetRegistry.Register(preset, out string error), error);
            trackedPresetIds.Add(preset.id);
            return preset;
        }

        private static MissionCraftSnapshot Craft(int id, CraftCapabilities caps, CraftState state = CraftState.Ready, string name = "测试船")
            => new() { craftId = id, exists = true, name = name, state = state, capabilities = caps };

        private static Func<int, MissionCraftSnapshot> Probe(params MissionCraftSnapshot[] snapshots)
        {
            var map = new Dictionary<int, MissionCraftSnapshot>();
            for (int i = 0; i < snapshots.Length; i++) map[snapshots[i].craftId] = snapshots[i];
            return id => map.TryGetValue(id, out MissionCraftSnapshot? snap) ? snap : new MissionCraftSnapshot { craftId = id, exists = false };
        }

        private static MissionTemplate Template(params string[] actionIds)
        {
            var template = new MissionTemplate { id = "test-template", name = "测试模板", description = "纯核测试模板", source = "test" };
            for (int i = 0; i < actionIds.Length; i++) template.actionIds.Add(actionIds[i]);
            return template;
        }

        private static MissionRecord MakeRecord(string missionId, MissionTemplate template, int craftId, string craftName = "测试船")
        {
            var record = new MissionRecord
            {
                missionId = missionId,
                templateId = template.id,
                templateName = template.name,
                templateRevision = template.revision,
                templateDescription = template.description,
                requiredCapabilities = template.requiredCapabilities,
                designId = template.designId,
                flightProgramId = template.flightProgramId,
                notes = template.notes,
                craftId = craftId,
                craftName = craftName,
                status = MissionStatus.Pending,
                statusBeforePause = MissionStatus.Pending,
                totalActions = template.actionIds.Count
            };
            for (int i = 0; i < template.actionIds.Count; i++) record.actionIds.Add(template.actionIds[i]);
            for (int i = 0; i < template.triggerIds.Count; i++) record.triggerIds.Add(template.triggerIds[i]);
            for (int i = 0; i < template.exceptionActionIds.Count; i++) record.exceptionActionIds.Add(template.exceptionActionIds[i]);
            for (int i = 0; i < template.initialResources.Count; i++) record.resources.Add(template.initialResources[i].Clone());
            for (int i = 0; i < template.data.Count; i++) record.data.Add(template.data[i].Clone());
            record.AddHistory(MissionHistoryKind.Created, 0, "测试创建");
            return record;
        }

        private static MissionAdvanceResult Advance(MissionRecord record, Func<int, MissionCraftSnapshot> probe, int tick = 1, int maxActions = MissionOrchestrator.DefaultMaxActionsPerAdvance, IMissionExecutor? executor = null)
            => MissionOrchestrator.Advance(record, executor ?? RegisteredMissionActionExecutor.Instance, probe, tick, maxActions);

        private static int HistoryCount(MissionRecord record, MissionHistoryKind kind)
        {
            int n = 0;
            for (int i = 0; i < record.history.Count; i++) if (record.history[i] != null && record.history[i].kind == kind) n++;
            return n;
        }

        // ── 注册表 ─────────────────────────────────────────────────────────

        [Fact]
        public void RegistriesRegisterUnregisterListAndRejectDuplicatesAndInvalidContent()
        {
            var action = new TestAction { id = "test.reg", label = "注册测试" };
            Assert.True(MissionActionRegistry.Register(action, out string actionError), actionError);
            trackedActionIds.Add(action.id);
            Assert.Contains(MissionActionRegistry.Actions, a => a.Id == "test.reg");
            Assert.False(MissionActionRegistry.Register(new TestAction { id = "test.reg", label = "重复" }, out string duplicateError));
            Assert.Contains("已注册", duplicateError);
            Assert.False(MissionActionRegistry.Register(new TestAction { id = "   ", label = "空 id" }, out string emptyError));
            Assert.Contains("Id", emptyError);
            Assert.True(MissionActionRegistry.Unregister("test.reg"));
            Assert.Null(MissionActionRegistry.Find("test.reg"));

            // 触发条件：默认含内置 manual；注册/重复/清理语义。
            Assert.NotNull(MissionTriggerRegistry.Find(ManualMissionTrigger.TriggerId));
            Assert.True(MissionTriggerRegistry.Find(ManualMissionTrigger.TriggerId)!.Evaluate(new MissionTriggerContext()).ready);
            var trigger = AddTrigger(new ToggleTrigger { id = "test.reg.trigger" });
            Assert.Contains(MissionTriggerRegistry.Triggers, t => t.Id == "test.reg.trigger");
            Assert.False(MissionTriggerRegistry.Register(new ToggleTrigger { id = "test.reg.trigger" }, out string triggerDup));
            Assert.Contains("已注册", triggerDup);

            // 预设：结构校验 + 规范化 + 副本读取；空动作序列/空名称拒绝。
            Assert.False(MissionPresetRegistry.Register(new MissionPreset { id = "test.bad", name = "坏预设", template = new MissionTemplate { name = "坏模板" } }, out string badError));
            Assert.Contains("动作序列", badError);
            var preset = new MissionPreset { id = "test.preset", name = "测试预设", source = "unit-test", template = Template("test.reg") };
            AddPreset(preset);
            MissionPreset? stored = MissionPresetRegistry.Find("test.preset");
            Assert.NotNull(stored);
            Assert.True(stored!.template.isPreset);
            Assert.Equal("test.preset", stored.template.id);
            Assert.Equal("unit-test", stored.template.source);
            Assert.False(MissionPresetRegistry.Register(new MissionPreset { id = "test.preset", name = "重复", template = Template("test.reg") }, out string presetDup));
            Assert.Contains("已注册", presetDup);
            Assert.True(MissionPresetRegistry.TryGetTemplate("test.preset", out MissionTemplate? presetTemplate, out _));
            Assert.NotNull(presetTemplate);
            presetTemplate!.actionIds.Add("mutated");
            Assert.Single(MissionPresetRegistry.Find("test.preset")!.template.actionIds); // 返回副本，不污染注册表

            // 协同占位注册表：默认可注册/注销，但框架不提供调度；不可用原因明确。
            Assert.False(MissionCoordinationRules.Unavailable().available);
            Assert.Contains("留待另议", MissionCoordinationRules.Unavailable().reason);
            var coordination = new TestCoordination { id = "test.coordination" };
            Assert.True(MissionCoordinationRegistry.Register(coordination, out string coordError), coordError);
            trackedCoordinationIds.Add(coordination.id);
            Assert.Contains(MissionCoordinationRegistry.Providers, p => p.Id == "test.coordination");
            Assert.False(MissionCoordinationRegistry.Register(new TestCoordination { id = "test.coordination" }, out string coordDup));
            Assert.Contains("已注册", coordDup);
        }

        private sealed class TestCoordination : IMissionCoordination
        {
            public string id = "";
            public string Id => id;
            public string Label => "测试协同占位";
            public string Description => "只占用类型，不实现调度";
            public MissionCheckResult CheckAvailability(MissionCoordinationContext context) => MissionCoordinationRules.Unavailable();
        }

        // ── 绑定状态规则（S06：未完工拒绝）────────────────────────────────

        [Fact]
        public void CraftBindingRulesAcceptOnlyManufacturedReadyStatesWithExplicitReasons()
        {
            CraftState[] rejected = { CraftState.Designing, CraftState.UnderConstruction, CraftState.Destroyed, CraftState.Merged };
            foreach (CraftState state in rejected)
            {
                Assert.False(MissionCraftRules.IsReadyState(state));
                MissionCheckResult check = MissionCraftRules.CheckBindable(Craft(7, CraftCapabilities.Mobility, state, "未完工船"));
                Assert.False(check.available);
                Assert.Contains("#7", check.reason);
                Assert.Contains(state.ToString(), check.reason);
            }
            Assert.Contains("设计", MissionCraftRules.DescribeNotReady(CraftState.Designing, "测试船", 3));
            Assert.Contains("不会延后自动创建", MissionCraftRules.DescribeNotReady(CraftState.Designing, "测试船", 3));
            Assert.Contains("尚未完工", MissionCraftRules.DescribeNotReady(CraftState.UnderConstruction, "测试船", 3));
            Assert.Contains("已销毁", MissionCraftRules.DescribeNotReady(CraftState.Destroyed, "测试船", 3));
            Assert.Contains("Merged", MissionCraftRules.DescribeNotReady(CraftState.Merged, "测试船", 3));

            CraftState[] accepted = { CraftState.Ready, CraftState.Docked, CraftState.InTransit, CraftState.Landed };
            foreach (CraftState state in accepted)
            {
                Assert.True(MissionCraftRules.IsReadyState(state));
                MissionCheckResult check = MissionCraftRules.CheckBindable(Craft(8, CraftCapabilities.Mobility, state));
                Assert.True(check.available, check.reason);
            }

            MissionCheckResult missing = MissionCraftRules.CheckBindable(new MissionCraftSnapshot { craftId = 99, exists = false });
            Assert.False(missing.available);
            Assert.Contains("不存在", missing.reason);
            Assert.False(MissionCraftRules.CheckBindable(null).available);
        }

        // ── 模板克隆/校验 ─────────────────────────────────────────────────

        [Fact]
        public void TemplateCloneIsDeepAndKeepsPreSavedReferencesAndValidationIsExplicit()
        {
            var template = new MissionTemplate
            {
                id = "tpl-1", name = "模板", description = "描述", designId = "ship-design-9", flightProgramId = "flight-program-3",
                requiredCapabilities = CraftCapabilities.Mobility | CraftCapabilities.Communication, source = "test", revision = 4
            };
            template.actionIds.Add("a");
            template.triggerIds.Add("manual");
            template.exceptionActionIds.Add("a");
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 10 });
            template.data.Add(new MissionDataEntry("k", "v"));

            MissionTemplate clone = template.Clone();
            Assert.Equal("ship-design-9", clone.designId);
            Assert.Equal("flight-program-3", clone.flightProgramId);
            Assert.Equal(template.requiredCapabilities, clone.requiredCapabilities);
            Assert.Equal(4, clone.revision);
            clone.actionIds.Add("b");
            clone.triggerIds.Clear();
            clone.exceptionActionIds.Clear();
            clone.initialResources[0].amount = 1;
            clone.data[0].value = "changed";
            clone.name = "changed";
            Assert.Equal(new[] { "a" }, template.actionIds);
            Assert.Single(template.triggerIds);
            Assert.Single(template.exceptionActionIds);
            Assert.Equal(10, template.initialResources[0].amount);
            Assert.Equal("v", template.data[0].value);
            Assert.Equal("模板", template.name);

            // 提前保存的模板可只依赖 designId/flightProgramId 字符串（不要求实际航天器/模块已存在）。
            Assert.Empty(MissionTemplateRules.StructuralProblems(template));

            var broken = new MissionTemplate { name = "", actionIds = { "", "a" }, initialResources = { new MissionResource { key = "fuel" }, new MissionResource { key = "fuel" } } };
            List<string> problems = MissionTemplateRules.StructuralProblems(broken);
            Assert.Contains(problems, p => p.Contains("名称为空"));
            Assert.Contains(problems, p => p.Contains("动作 id 为空"));
            Assert.Contains(problems, p => p.Contains("重复"));
            Assert.Contains("没有动作序列", string.Join("|", MissionTemplateRules.StructuralProblems(new MissionTemplate { name = "空" })));

            Assert.Single(MissionTemplateRules.MissingActions(template));
            Assert.Contains("a", MissionTemplateRules.MissingActions(template));
            Assert.Empty(MissionTemplateRules.MissingTriggers(template));
            AddAction(new TestAction { id = "a", label = "动作 A" });
            Assert.Empty(MissionTemplateRules.MissingActions(template));
            Assert.Contains("动作 A[a]", MissionTemplateRules.DescribeActionSequence(template));
        }

        // ── 状态机主流程 ──────────────────────────────────────────────────

        [Fact]
        public void AdvanceRunsActionsInOrderAndTracksProgressResourcesAndHistory()
        {
            var first = AddAction(new TestAction
            {
                id = "test.consume", label = "消耗", execute = ctx => MissionActionResult.Success("已消耗").WithResource(MissionResourceChange.Consume("fuel", 3, "燃料", "u"))
            });
            var second = AddAction(new TestAction
            {
                id = "test.produce", label = "产出", execute = ctx => MissionActionResult.Success("已产出").WithResource(MissionResourceChange.Produce("data", 1, "数据", "份"))
            });
            MissionTemplate template = Template("test.consume", "test.produce");
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 10 });
            MissionRecord record = MakeRecord("m-order", template, 1);
            var craft = Craft(1, CraftCapabilities.Mobility);
            Assert.Equal(10, record.FindResource("fuel")!.amount);
            Assert.Equal("test.consume", record.CurrentActionId);

            MissionAdvanceResult r = Advance(record, Probe(craft), tick: 10);
            Assert.True(r.completed, r.message);
            Assert.Equal(MissionStatus.Completed, record.status);
            Assert.True(record.success);
            Assert.Equal("completed", record.resultCode);
            Assert.Equal(2, record.completedActionCount);
            Assert.Equal(2, record.currentActionIndex);
            Assert.Equal(2, record.totalActions);
            Assert.Equal(1.0, record.ProgressFraction);
            Assert.Equal(10, record.lastAdvanceTick);
            Assert.Equal(1, record.advanceCount);
            Assert.Equal("1:test.consume@10", first.calls[0]);
            Assert.Equal("1:test.produce@10", second.calls[0]);
            Assert.Equal("", record.blockedReason);
            Assert.Equal(10 - 3, record.FindResource("fuel")!.amount);
            Assert.Equal(3, record.FindResource("fuel")!.consumed);
            Assert.Equal(1, record.FindResource("data")!.amount);
            Assert.Equal(1, record.FindResource("data")!.produced);
            Assert.Equal(1, HistoryCount(record, MissionHistoryKind.Started));
            Assert.Equal(2, HistoryCount(record, MissionHistoryKind.ActionCompleted));
            Assert.Equal(1, HistoryCount(record, MissionHistoryKind.Completed));
            Assert.Equal(5, record.history.Count); // Created + Started + 2×ActionCompleted + Completed
            Assert.True(record.history[0].sequence < record.history[1].sequence && record.history[1].sequence < record.history[4].sequence);

            // 已结束实例不再推进、不再追加历史。
            int historyBefore = record.history.Count;
            MissionAdvanceResult again = Advance(record, Probe(craft), tick: 11);
            Assert.False(again.advanced);
            Assert.Contains("已结束", again.message);
            Assert.Equal(historyBefore, record.history.Count);
            Assert.Single(first.calls);
        }

        [Fact]
        public void MissingCapabilitiesBlockOnlyBlockedInstanceAndRecoverAfterGrant()
        {
            AddAction(new TestAction { id = "test.noop", label = "空动作" });
            MissionTemplate template = Template("test.noop");
            template.requiredCapabilities = CraftCapabilities.Mobility | CraftCapabilities.Communication;
            var craftA = Craft(1, CraftCapabilities.Mobility | CraftCapabilities.Communication, name: "齐全船");
            var craftB = Craft(2, CraftCapabilities.Mobility, name: "缺通信船");
            MissionRecord a = MakeRecord("m-cap-a", template, 1, craftA.name);
            MissionRecord b = MakeRecord("m-cap-b", template, 2, craftB.name);
            Func<int, MissionCraftSnapshot> probe = Probe(craftA, craftB);

            MissionAdvanceResult ra = Advance(a, probe, tick: 5);
            MissionAdvanceResult rb = Advance(b, probe, tick: 5);
            Assert.True(ra.completed, ra.message);
            Assert.Equal(MissionStatus.Blocked, b.status);
            Assert.True(rb.blocked);
            Assert.False(rb.failed);
            Assert.Contains("缺少", b.blockedReason);
            Assert.Contains("通信", b.blockedReason);
            Assert.Contains("当前能力：机动", b.blockedReason);
            Assert.Equal(1, b.blockedCount);
            Assert.Equal("template-capability", b.lastBlockedCode);
            Assert.Equal(0, b.currentActionIndex);
            Assert.Equal(0, b.completedActionCount);
            Assert.Equal(1, HistoryCount(b, MissionHistoryKind.ActionBlocked));
            Assert.Equal(0, HistoryCount(b, MissionHistoryKind.ActionCompleted));
            // 另一实例完全不受影响：没有受阻记录。
            Assert.Equal(0, HistoryCount(a, MissionHistoryKind.ActionBlocked));
            Assert.Equal(MissionStatus.Completed, a.status);

            // 条件恢复（能力补齐）后再次显式推进：解除阻塞并完成；受阻只记一次。
            craftB.capabilities |= CraftCapabilities.Communication;
            MissionAdvanceResult retry = Advance(b, probe, tick: 6);
            Assert.True(retry.completed, retry.message);
            Assert.Equal(MissionStatus.Completed, b.status);
            Assert.Equal("", b.blockedReason);
            Assert.Equal(1, b.blockedCount);
            Assert.Equal(1, HistoryCount(b, MissionHistoryKind.Unblocked));
            Assert.Equal(1, HistoryCount(b, MissionHistoryKind.ActionBlocked));
            Assert.Equal(1, HistoryCount(b, MissionHistoryKind.Completed));

            // 动作级所需能力同样只阻塞该实例，并指出动作与缺失能力。
            var launch = AddAction(new TestAction { id = "test.launch", label = "发射动作", RequiredCapabilities = CraftCapabilities.Launch });
            MissionTemplate launchTemplate = Template("test.launch");
            var craftC = Craft(3, CraftCapabilities.Communication, name: "缺发射船");
            MissionRecord c = MakeRecord("m-cap-c", launchTemplate, 3, craftC.name);
            MissionAdvanceResult rc = Advance(c, Probe(craftC), tick: 7);
            Assert.Equal(MissionStatus.Blocked, c.status);
            Assert.Contains("test.launch", c.blockedReason);
            Assert.Contains("缺少", c.blockedReason);
            Assert.Contains("发射", c.blockedReason);
            Assert.Equal("action-capability", c.lastBlockedCode);
            Assert.Empty(launch.calls);
            craftC.capabilities |= CraftCapabilities.Launch;
            Assert.True(Advance(c, Probe(craftC), tick: 8).completed);
            Assert.Single(launch.calls);
        }

        [Fact]
        public void TriggerAndActionCheckAndUnregisteredReferencesBlockWithExplicitReasons()
        {
            AddAction(new TestAction { id = "test.noop", label = "空动作" });
            var trigger = AddTrigger(new ToggleTrigger { id = "test.wait", ready = false, reason = "等待窗口开启" });
            MissionTemplate gated = Template("test.noop");
            gated.triggerIds.Add("test.wait");
            var craft = Craft(1, CraftCapabilities.Mobility);
            MissionRecord record = MakeRecord("m-trigger", gated, 1);

            MissionAdvanceResult r1 = Advance(record, Probe(craft), tick: 1);
            Assert.True(r1.blocked);
            Assert.Equal(MissionStatus.Blocked, record.status);
            Assert.Contains("test.wait", record.blockedReason);
            Assert.Contains("等待窗口开启", record.blockedReason);
            Assert.Equal("trigger-unmet", record.lastBlockedCode);
            Assert.Equal(1, trigger.evaluations);

            trigger.ready = true;
            MissionAdvanceResult r2 = Advance(record, Probe(craft), tick: 2);
            Assert.True(r2.completed, r2.message);
            Assert.Equal(2, trigger.evaluations);
            Assert.Equal(1, HistoryCount(record, MissionHistoryKind.Unblocked));
            Assert.Equal("", record.blockedReason);

            // 动作 Check 不可用：给出动作自己的原因；恢复后继续。
            var gatedAction = AddAction(new TestAction { id = "test.needs-device", label = "需要设备" });
            gatedAction.check = ctx => MissionCheckResult.No("缺少设备 X（测试）");
            MissionRecord deviceRecord = MakeRecord("m-device", Template("test.needs-device"), 2);
            var craft2 = Craft(2, CraftCapabilities.Mobility);
            MissionAdvanceResult r3 = Advance(deviceRecord, Probe(craft2), tick: 3);
            Assert.Equal(MissionStatus.Blocked, deviceRecord.status);
            Assert.Equal("缺少设备 X（测试）", deviceRecord.blockedReason);
            Assert.Equal("action-check", deviceRecord.lastBlockedCode);
            Assert.Empty(gatedAction.calls);
            gatedAction.check = null;
            Assert.True(Advance(deviceRecord, Probe(craft2), tick: 4).completed);
            Assert.Single(gatedAction.calls);

            // 未注册动作/触发条件：明确阻塞原因，不抛异常。
            MissionRecord missingAction = MakeRecord("m-missing-action", Template("test.not-registered"), 3);
            Advance(missingAction, Probe(Craft(3, CraftCapabilities.Mobility)), tick: 5);
            Assert.Equal(MissionStatus.Blocked, missingAction.status);
            Assert.Contains("test.not-registered", missingAction.blockedReason);
            Assert.Contains("未注册", missingAction.blockedReason);
            Assert.Equal("action-unregistered", missingAction.lastBlockedCode);

            MissionTemplate missingTriggerTemplate = Template("test.noop");
            missingTriggerTemplate.triggerIds.Add("test.not-registered-trigger");
            MissionRecord missingTrigger = MakeRecord("m-missing-trigger", missingTriggerTemplate, 4);
            Advance(missingTrigger, Probe(Craft(4, CraftCapabilities.Mobility)), tick: 6);
            Assert.Equal(MissionStatus.Blocked, missingTrigger.status);
            Assert.Contains("test.not-registered-trigger", missingTrigger.blockedReason);
            Assert.Contains("未注册", missingTrigger.blockedReason);
            Assert.Equal("trigger-unregistered", missingTrigger.lastBlockedCode);
        }

        [Fact]
        public void ActionFailureAndExceptionsAreIsolatedAndRecorded()
        {
            AddAction(new TestAction { id = "test.noop", label = "空动作" });
            AddAction(new TestAction { id = "test.exception", label = "异常动作", execute = ctx => throw new InvalidOperationException("boom-execute") });
            AddAction(new TestAction { id = "test.check-exception", label = "检查异常动作", check = ctx => throw new InvalidOperationException("boom-check") });
            var craftA = Craft(1, CraftCapabilities.Mobility, name: "正常船");
            var craftB = Craft(2, CraftCapabilities.Mobility, name: "故障船");
            Func<int, MissionCraftSnapshot> probe = Probe(craftA, craftB);

            MissionTemplate template = Template("test.noop");
            template.exceptionActionIds.Add("test.exception");
            MissionRecord a = MakeRecord("m-fail-a", template, 1);
            MissionRecord b = MakeRecord("m-fail-b", template, 2);

            var executor = new FailForCraftExecutor { failCraftId = 2 };
            MissionAdvanceResult ra = Advance(a, probe, tick: 1, executor: executor);
            MissionAdvanceResult rb = Advance(b, probe, tick: 1, executor: executor);
            Assert.True(ra.completed, ra.message);
            Assert.Equal(MissionStatus.Completed, a.status);
            Assert.True(rb.failed);
            Assert.Equal(MissionStatus.Failed, b.status);
            Assert.False(b.success);
            Assert.Equal("injected", b.resultCode);
            Assert.Contains("注入失败", b.resultMessage);
            Assert.Equal("", b.blockedReason);
            Assert.Equal(1, HistoryCount(b, MissionHistoryKind.ActionFailed));
            Assert.Equal(1, HistoryCount(b, MissionHistoryKind.Failed));
            Assert.Equal(1, HistoryCount(b, MissionHistoryKind.ExceptionDeclared)); // 模板声明的异常处理动作只登记，不自动执行
            Assert.Contains("不自动执行", b.history[b.history.Count - 1].message);
            Assert.Equal(0, HistoryCount(a, MissionHistoryKind.Failed));
            Assert.Equal(MissionStatus.Completed, a.status);
            int bHistory = b.history.Count;
            MissionAdvanceResult bAgain = Advance(b, probe, tick: 2, executor: executor);
            Assert.False(bAgain.advanced);
            Assert.Contains("已结束", bAgain.message);
            Assert.Equal(bHistory, b.history.Count);

            // 异常动作：执行异常被边界捕获为 Failed，不抛出；其它任务不受影响。
            MissionRecord throwing = MakeRecord("m-throw", Template("test.exception"), 3);
            MissionAdvanceResult rt = Advance(throwing, Probe(Craft(3, CraftCapabilities.Mobility)), tick: 3);
            Assert.True(rt.failed);
            Assert.Equal(MissionStatus.Failed, throwing.status);
            Assert.Equal("action-exception", throwing.resultCode);
            Assert.Contains("boom-execute", throwing.resultMessage);
            Assert.Contains("已安全退出", throwing.resultMessage);

            // 检查异常同样是失败结果而非抛出。
            MissionRecord checkThrowing = MakeRecord("m-check-throw", Template("test.check-exception"), 4);
            MissionAdvanceResult rct = Advance(checkThrowing, Probe(Craft(4, CraftCapabilities.Mobility)), tick: 4);
            Assert.True(rct.failed);
            Assert.Equal("action-check-exception", checkThrowing.resultCode);
            Assert.Contains("boom-check", checkThrowing.resultMessage);
        }

        [Fact]
        public void BlockedOutcomeAndInProgressActionRetryOnLaterAdvance()
        {
            int blockedCalls = 0;
            AddAction(new TestAction
            {
                id = "test.busy", label = "忙动作",
                execute = ctx => ++blockedCalls == 1 ? MissionActionResult.Blocked("设备忙（测试）", "busy") : MissionActionResult.Success("设备空闲后完成")
            });
            var craft = Craft(1, CraftCapabilities.Communication);
            MissionRecord record = MakeRecord("m-busy", Template("test.busy"), 1);
            MissionAdvanceResult r1 = Advance(record, Probe(craft), tick: 1);
            Assert.True(r1.blocked);
            Assert.Equal(MissionStatus.Blocked, record.status);
            Assert.Equal("设备忙（测试）", record.blockedReason);
            Assert.Equal("busy", record.lastBlockedCode);
            Assert.Equal(0, record.currentActionIndex);
            MissionAdvanceResult r2 = Advance(record, Probe(craft), tick: 2);
            Assert.True(r2.completed, r2.message);
            Assert.Equal(2, blockedCalls);
            Assert.Equal(1, HistoryCount(record, MissionHistoryKind.Unblocked));

            // InProgress：长时动作保持 Running，进度/消息可见；下次 Advance 继续同一动作。
            int progressCalls = 0;
            AddAction(new TestAction
            {
                id = "test.long", label = "长时动作",
                execute = ctx =>
                {
                    progressCalls++;
                    return progressCalls <= 2
                        ? MissionActionResult.InProgress("预热中", 0.5)
                        : MissionActionResult.Success("预热完成");
                }
            });
            MissionRecord longRecord = MakeRecord("m-long", Template("test.long"), 2);
            MissionAdvanceResult lr1 = Advance(longRecord, Probe(Craft(2, CraftCapabilities.Mobility)), tick: 10);
            Assert.Equal(MissionStatus.Running, longRecord.status);
            Assert.Equal(0, longRecord.currentActionIndex);
            Assert.Equal(0.5, longRecord.currentActionProgress);
            Assert.Equal("预热中", longRecord.currentActionMessage);
            Assert.Equal(1, lr1.actionsExecuted);
            Assert.True(lr1.advanced);
            Assert.Equal(1, progressCalls);
            Assert.Equal(1, HistoryCount(longRecord, MissionHistoryKind.ActionInProgress));
            Assert.Equal(1, longRecord.advanceCount);
            MissionAdvanceResult lr2 = Advance(longRecord, Probe(Craft(2, CraftCapabilities.Mobility)), tick: 11);
            Assert.Equal(MissionStatus.Running, longRecord.status);
            Assert.Equal(0, longRecord.currentActionIndex);
            Assert.Equal(2, progressCalls);
            Assert.Equal(2, longRecord.advanceCount);
            MissionAdvanceResult lr3 = Advance(longRecord, Probe(Craft(2, CraftCapabilities.Mobility)), tick: 12);
            Assert.True(lr3.completed, lr3.message);
            Assert.Equal(MissionStatus.Completed, longRecord.status);
            Assert.Equal(3, progressCalls);
            Assert.Equal("", longRecord.currentActionMessage);
            Assert.Equal(1.0, longRecord.currentActionProgress);
            Assert.Equal(1.0, longRecord.ProgressFraction);
        }

        [Fact]
        public void MaxActionsPerAdvanceLimitsWorkAndResumesFromCurrentIndex()
        {
            AddAction(new TestAction { id = "test.step", label = "步骤" });
            MissionTemplate template = Template("test.step", "test.step", "test.step");
            var craft = Craft(1, CraftCapabilities.Mobility);
            MissionRecord record = MakeRecord("m-steps", template, 1);
            MissionAdvanceResult r1 = Advance(record, Probe(craft), tick: 1, maxActions: 1);
            Assert.Equal(MissionStatus.Running, record.status);
            Assert.Equal(1, record.currentActionIndex);
            Assert.Equal(1, record.completedActionCount);
            Assert.Equal(1, r1.actionsExecuted);
            Assert.Contains("2/3", r1.message);
            MissionAdvanceResult r2 = Advance(record, Probe(craft), tick: 2, maxActions: 1);
            Assert.Equal(2, record.currentActionIndex);
            Assert.False(r2.completed);
            MissionAdvanceResult r3 = Advance(record, Probe(craft), tick: 3, maxActions: 1);
            Assert.True(r3.completed, r3.message);
            Assert.Equal(MissionStatus.Completed, record.status);
            Assert.Equal(3, record.completedActionCount);
        }

        // ── 暂停/继续/取消/保留/替换执行对象 ─────────────────────────────

        [Fact]
        public void PauseResumeCancelAndRetainKeepProgressResourcesAndHistory()
        {
            AddAction(new TestAction
            {
                id = "test.step", label = "步骤",
                execute = ctx => MissionActionResult.Success("步骤完成").WithResource(MissionResourceChange.Consume("fuel", 1, "燃料", "u"))
            });
            MissionTemplate template = Template("test.step", "test.step");
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 5 });
            var craft = Craft(1, CraftCapabilities.Mobility);
            Func<int, MissionCraftSnapshot> probe = Probe(craft, Craft(2, CraftCapabilities.Mobility));
            MissionRecord record = MakeRecord("m-pause", template, 1);
            Advance(record, probe, tick: 1, maxActions: 1);
            Assert.Equal(MissionStatus.Running, record.status);
            Assert.Equal(1, record.currentActionIndex);
            Assert.Equal(4, record.FindResource("fuel")!.amount);

            MissionOperationResult paused = MissionOrchestrator.Pause(record, tick: 2);
            Assert.True(paused.success, paused.message);
            Assert.Equal(MissionStatus.Paused, record.status);
            Assert.Equal(MissionStatus.Running, record.statusBeforePause);
            Assert.Equal(1, HistoryCount(record, MissionHistoryKind.Paused));
            Assert.False(MissionOrchestrator.Pause(record, tick: 3).success); // 不可重复暂停

            MissionAdvanceResult whilePaused = Advance(record, probe, tick: 4);
            Assert.False(whilePaused.advanced);
            Assert.Contains("已暂停", whilePaused.message);
            Assert.Equal(MissionStatus.Paused, record.status);
            Assert.Equal(1, record.currentActionIndex);

            MissionOperationResult resumed = MissionOrchestrator.Resume(record, tick: 5);
            Assert.True(resumed.success, resumed.message);
            Assert.Equal(MissionStatus.Running, record.status);
            Assert.Equal(1, HistoryCount(record, MissionHistoryKind.Resumed));
            Assert.False(MissionOrchestrator.Resume(record, tick: 6).success); // 未暂停不可继续

            MissionAdvanceResult finish = Advance(record, probe, tick: 7);
            Assert.True(finish.completed, finish.message);
            Assert.Equal(MissionStatus.Completed, record.status);
            Assert.Equal(3, record.FindResource("fuel")!.amount); // 两次动作各自消耗 1
            Assert.Equal(2, record.FindResource("fuel")!.consumed);

            // 保留：已完成任务仍可标记保留（长期任务保留语义；框架不自动清理）。
            int beforeRetain = record.history.Count;
            MissionOperationResult retained = MissionOrchestrator.SetRetained(record, true, tick: 8);
            Assert.True(retained.success);
            Assert.True(record.retained);
            Assert.Equal(beforeRetain + 1, record.history.Count);
            MissionOperationResult retainedAgain = MissionOrchestrator.SetRetained(record, true, tick: 9);
            Assert.True(retainedAgain.success);
            Assert.Equal(beforeRetain + 1, record.history.Count); // 幂等，不重复记历史
            Assert.True(MissionOrchestrator.SetRetained(record, false, tick: 10).success);
            Assert.False(record.retained);
            Assert.Equal(beforeRetain + 2, record.history.Count);

            // 取消：终止执行，保留进度/资源/历史；已完成不可取消。
            MissionRecord toCancel = MakeRecord("m-cancel", template, 2);
            Advance(toCancel, probe, tick: 11, maxActions: 1);
            MissionOperationResult cancelled = MissionOrchestrator.Cancel(toCancel, tick: 12, "测试取消");
            Assert.True(cancelled.success);
            Assert.Equal(MissionStatus.Cancelled, toCancel.status);
            Assert.False(toCancel.success);
            Assert.Equal("cancelled", toCancel.resultCode);
            Assert.Equal("测试取消", toCancel.resultMessage);
            Assert.Equal(12, toCancel.finishedTick);
            Assert.Equal(1, toCancel.currentActionIndex);
            Assert.Equal(4, toCancel.FindResource("fuel")!.amount);
            Assert.Equal(1, HistoryCount(toCancel, MissionHistoryKind.Cancelled));
            MissionAdvanceResult afterCancel = Advance(toCancel, probe, tick: 13);
            Assert.False(afterCancel.advanced);
            Assert.Contains("已结束", afterCancel.message);
            Assert.False(MissionOrchestrator.Cancel(toCancel, tick: 14).success);
            Assert.False(MissionOrchestrator.Cancel(record, tick: 14).success); // 已完成任务不能取消

            // 受阻时暂停 → 继续恢复为受阻（不丢原因），条件恢复后继续。
            MissionTemplate needsComms = Template("test.step");
            needsComms.requiredCapabilities = CraftCapabilities.Communication;
            var lacking = Craft(3, CraftCapabilities.Mobility);
            MissionRecord blocked = MakeRecord("m-pause-blocked", needsComms, 3);
            Advance(blocked, Probe(lacking), tick: 20);
            Assert.Equal(MissionStatus.Blocked, blocked.status);
            Assert.True(MissionOrchestrator.Pause(blocked, tick: 21).success);
            Assert.Equal(MissionStatus.Paused, blocked.status);
            Assert.True(MissionOrchestrator.Resume(blocked, tick: 22).success);
            Assert.Equal(MissionStatus.Blocked, blocked.status);
            Assert.NotEqual("", blocked.blockedReason);
            lacking.capabilities |= CraftCapabilities.Communication;
            Assert.True(Advance(blocked, Probe(lacking), tick: 23).completed);
        }

        [Fact]
        public void ReplaceExecutorKeepsProgressAndHistoryAndRejectsUnfinishedOrSameOrTerminal()
        {
            AddAction(new TestAction
            {
                id = "test.step", label = "步骤",
                execute = ctx => MissionActionResult.Success("步骤完成").WithResource(MissionResourceChange.Consume("fuel", 1, "燃料", "u"))
            });
            MissionTemplate template = Template("test.step", "test.step");
            template.requiredCapabilities = CraftCapabilities.Mobility | CraftCapabilities.Communication;
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 5 });

            var oldCraft = Craft(1, CraftCapabilities.Mobility, name: "旧船");
            var newCraft = Craft(2, CraftCapabilities.Mobility | CraftCapabilities.Communication, name: "新船");
            var designingCraft = Craft(3, CraftCapabilities.Mobility | CraftCapabilities.Communication, CraftState.Designing, "未完工船");
            Func<int, MissionCraftSnapshot> probe = Probe(oldCraft, newCraft, designingCraft);

            MissionRecord record = MakeRecord("m-replace", template, 1, oldCraft.name);
            Advance(record, probe, tick: 1);
            Assert.Equal(MissionStatus.Blocked, record.status);
            Assert.Contains("通信", record.blockedReason);
            int historyBefore = record.history.Count;

            // 未完工船被拒绝，且原因明确；原执行对象不变。
            MissionOperationResult bad = MissionOrchestrator.ReplaceExecutor(record, designingCraft, tick: 2);
            Assert.False(bad.success);
            Assert.Contains("设计中", bad.message);
            Assert.Equal(1, record.craftId);

            // 相同船无需替换。
            MissionOperationResult same = MissionOrchestrator.ReplaceExecutor(record, oldCraft, tick: 2);
            Assert.False(same.success);
            Assert.Contains("相同", same.message);

            // 替换到成品且能力满足的新船：进度/资源/历史保留；旧受阻原因清除。
            MissionOperationResult ok = MissionOrchestrator.ReplaceExecutor(record, newCraft, tick: 3);
            Assert.True(ok.success, ok.message);
            Assert.Equal(2, record.craftId);
            Assert.Equal("新船", record.craftName);
            Assert.Equal(MissionStatus.Running, record.status);
            Assert.Equal("", record.blockedReason);
            Assert.Equal(0, record.currentActionIndex);
            Assert.Equal(5, record.FindResource("fuel")!.amount);
            Assert.Equal(historyBefore + 1, record.history.Count);
            Assert.Equal(MissionHistoryKind.ExecutorReplaced, record.history[record.history.Count - 1].kind);
            Assert.Contains("旧船", record.history[record.history.Count - 1].message);
            Assert.Contains("新船", record.history[record.history.Count - 1].message);

            MissionAdvanceResult done = Advance(record, probe, tick: 4);
            Assert.True(done.completed, done.message);
            Assert.Equal(3, record.FindResource("fuel")!.amount); // 初始 5 - 两个动作各 1

            // 已结束任务不能替换执行对象。
            Assert.False(MissionOrchestrator.ReplaceExecutor(record, oldCraft, tick: 5).success);

            // 进度在替换时保留：先推进一个动作再换船，从下一动作继续。
            MissionRecord partial = MakeRecord("m-replace-partial", template, 1, oldCraft.name);
            newCraft.capabilities |= CraftCapabilities.Communication;
            // 旧船此时缺通信：先给旧船补通信使其可推进。
            oldCraft.capabilities |= CraftCapabilities.Communication;
            Advance(partial, probe, tick: 10, maxActions: 1);
            Assert.Equal(1, partial.currentActionIndex);
            Assert.Equal(4, partial.FindResource("fuel")!.amount);
            var replacement = Craft(4, CraftCapabilities.Mobility | CraftCapabilities.Communication, name: "替换船");
            MissionOperationResult replaced = MissionOrchestrator.ReplaceExecutor(partial, replacement, tick: 11);
            Assert.True(replaced.success, replaced.message);
            Assert.Equal(1, partial.currentActionIndex);
            Assert.Equal(1, partial.completedActionCount);
            Assert.Equal(4, partial.FindResource("fuel")!.amount);
            Assert.Equal(1, HistoryCount(partial, MissionHistoryKind.ActionCompleted));
            Assert.Equal(1, HistoryCount(partial, MissionHistoryKind.ExecutorReplaced));
            MissionAdvanceResult rest = Advance(partial, Probe(replacement), tick: 12);
            Assert.True(rest.completed, rest.message);
            Assert.Equal(2, partial.completedActionCount);
            Assert.Equal(3, partial.FindResource("fuel")!.amount);
        }

        [Fact]
        public void RecordsFromSameTemplateDoNotShareMutableState()
        {
            AddAction(new TestAction
            {
                id = "test.step", label = "步骤",
                execute = ctx => MissionActionResult.Success("ok").WithResource(MissionResourceChange.Consume("fuel", 2, "燃料", "u"))
            });
            MissionTemplate template = Template("test.step");
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 10 });
            template.data.Add(new MissionDataEntry("shared", "v"));
            var craftA = Craft(1, CraftCapabilities.Mobility);
            var craftB = Craft(2, CraftCapabilities.Mobility);
            MissionRecord a = MakeRecord("m-ind-a", template, 1);
            MissionRecord b = MakeRecord("m-ind-b", template, 2);

            Assert.NotSame(a.actionIds, b.actionIds);
            Assert.NotSame(a.resources, b.resources);
            Assert.NotSame(a.resources[0], b.resources[0]);
            Assert.NotSame(a.data, b.data);
            Assert.NotSame(a.data[0], b.data[0]);
            Assert.NotSame(a.history, b.history);

            // 先推进 A（完成，燃料 8）；B 不推进，其资源/进度/历史保持初始。
            Assert.True(Advance(a, Probe(craftA), tick: 1).completed);
            Assert.Equal(8, a.FindResource("fuel")!.amount);
            Assert.Equal(10, b.FindResource("fuel")!.amount);
            Assert.Equal(0, b.completedActionCount);
            Assert.Equal(MissionStatus.Pending, b.status);
            Assert.Equal(4, a.history.Count); // Created + Started + ActionCompleted + Completed
            Assert.Single(b.history);

            // 修改 A 的模板快照/资源不影响 B，也不影响原模板。
            a.actionIds.Add("mutated");
            a.FindResource("fuel")!.amount = 0;
            Assert.Single(b.actionIds);
            Assert.Equal(10, b.FindResource("fuel")!.amount);
            Assert.Single(template.actionIds);
            Assert.Equal(10, template.initialResources[0].amount);

            // B 独立推进并完成时自己的资源台账单独记账。
            Assert.True(Advance(b, Probe(craftB), tick: 2).completed);
            Assert.Equal(8, b.FindResource("fuel")!.amount);
            Assert.Equal(2, b.FindResource("fuel")!.consumed);
            Assert.Equal(2, a.FindResource("fuel")!.consumed);
        }
    }
}
