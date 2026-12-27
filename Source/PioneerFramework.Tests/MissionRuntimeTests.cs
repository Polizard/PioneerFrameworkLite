using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using PioneerFramework;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 任务系统运行时测试（阶段二 S06）：用未初始化 Game + 最小 components（CraftRegistry / MissionManager）验证
    /// 模板提前保存、未完工船拒绝、批量三艘成品其中一艘受阻/失败而另两艘继续完成、独立进度/资源/结果、
    /// 暂停/继续/保留/取消/替换执行对象、所需能力缺失（经 CraftCapabilityService）阻塞、注入执行器、历史/追溯、
    /// GameComponent Scribe 往返与调试示例预设。
    /// 不启动游戏、不创建真实 Map；游戏内 UI/布局/鼠标交互仍未人工验收（见报告）。
    /// </summary>
    public sealed class MissionRuntimeTests : IDisposable
    {
        private readonly List<string> trackedActionIds = new();
        private readonly List<string> trackedTriggerIds = new();
        private readonly List<string> trackedPresetIds = new();

        public void Dispose()
        {
            for (int i = 0; i < trackedActionIds.Count; i++) MissionActionRegistry.Unregister(trackedActionIds[i]);
            for (int i = 0; i < trackedTriggerIds.Count; i++) MissionTriggerRegistry.Unregister(trackedTriggerIds[i]);
            for (int i = 0; i < trackedPresetIds.Count; i++) MissionPresetRegistry.Unregister(trackedPresetIds[i]);
            MissionTriggerRegistry.ResetToDefaults();
        }

        // ── FakeGame / 夹具 ────────────────────────────────────────────────

        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly MissionManager Manager;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Manager = new MissionManager(Game);
                Game.components = new List<GameComponent> { Registry, Manager };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestAction : IMissionAction
        {
            public string id = "";
            public string label = "";
            public CraftCapabilities RequiredCapabilities { get; set; } = CraftCapabilities.None;
            public Func<MissionActionContext, MissionCheckResult>? check;
            public Func<MissionActionContext, MissionActionResult>? execute;
            public readonly List<int> calledCraftIds = new();

            public string Id => id;
            public string Label => label;
            public string Description => "运行时测试动作";

            public MissionCheckResult Check(MissionActionContext context)
                => check != null ? check(context) : MissionCheckResult.Ok();

            public MissionActionResult Execute(MissionActionContext context)
            {
                calledCraftIds.Add(context.craft.craftId);
                return execute != null ? execute(context) : MissionActionResult.Success("ok");
            }
        }

        private sealed class TestCapabilityProvider : ICraftCapabilityProvider
        {
            public readonly Dictionary<int, CraftCapabilities> grants = new();
            public IEnumerable<CraftCapabilityGrant> GetGrants(CraftRecord craft)
            {
                if (craft != null && grants.TryGetValue(craft.craftId, out CraftCapabilities caps) && caps != CraftCapabilities.None)
                    yield return new CraftCapabilityGrant(CraftCapabilitySource.Submodule, caps, "运行时测试能力提供者");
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

        private TestAction AddAction(string id, CraftCapabilities required = CraftCapabilities.None,
            Func<MissionActionContext, MissionActionResult>? execute = null,
            Func<MissionActionContext, MissionCheckResult>? check = null, string label = "")
        {
            var action = new TestAction { id = id, label = string.IsNullOrEmpty(label) ? id : label, RequiredCapabilities = required, execute = execute, check = check };
            Assert.True(MissionActionRegistry.Register(action, out string error), error);
            trackedActionIds.Add(id);
            return action;
        }

        private MissionPreset AddPreset(string id, string name, params string[] actionIds)
        {
            var template = new MissionTemplate { id = id, name = name, description = "运行时测试预设", source = "rt-test" };
            for (int i = 0; i < actionIds.Length; i++) template.actionIds.Add(actionIds[i]);
            var preset = new MissionPreset { id = id, name = name, description = "运行时测试预设", source = "rt-test", template = template };
            Assert.True(MissionPresetRegistry.Register(preset, out string error), error);
            trackedPresetIds.Add(id);
            return preset;
        }

        private static CraftRecord NewCraft(FakeGame world, string name, CraftCapabilities caps, CraftState state = CraftState.Ready)
        {
            CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.Ship, name, factionId: 0);
            craft.state = state;
            craft.capabilities = caps;
            return craft;
        }

        private static MissionTemplate BuildTemplate(string id, string name, params string[] actionIds)
        {
            var template = new MissionTemplate { id = id, name = name, description = "运行时测试模板", source = "rt-test" };
            for (int i = 0; i < actionIds.Length; i++) template.actionIds.Add(actionIds[i]);
            return template;
        }

        private static MissionTemplate Save(MissionManager manager, MissionTemplate template)
        {
            MissionTemplate? saved = manager.SaveTemplate(template, out string error);
            Assert.True(saved != null, error);
            return saved!;
        }

        private static int HistoryCount(MissionRecord record, MissionHistoryKind kind)
        {
            int n = 0;
            for (int i = 0; i < record.history.Count; i++) if (record.history[i] != null && record.history[i].kind == kind) n++;
            return n;
        }

        // ── S06：未完工船拒绝 ──────────────────────────────────────────────

        [Fact]
        public void S06_TemplateSavedBeforeCraft_UnfinishedCraftRejectedWithReason_ReadyCraftCreatesMission()
        {
            using var world = new FakeGame();
            AddAction("rt.s06.noop", label: "示例空动作");
            MissionTemplate template = BuildTemplate("rt.tpl.early", "提前保存的模板", "rt.s06.noop");
            template.designId = "ship-design-early";
            template.flightProgramId = "flight-program-early";
            template.requiredCapabilities = CraftCapabilities.Mobility;
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 10 });

            // 设计图/飞行程序/任务模板可以先于任何航天器保存；不要求实物存在。
            Assert.Empty(world.Registry.Crafts);
            MissionTemplate saved = Save(world.Manager, template);
            Assert.False(string.IsNullOrEmpty(saved.id));
            Assert.Equal(1, saved.revision);
            Assert.Equal("ship-design-early", saved.designId);
            Assert.Equal("flight-program-early", saved.flightProgramId);
            Assert.Equal("rt.tpl.early", saved.id); // 显式 id 保留

            CraftRecord craft = NewCraft(world, "未完工船", CraftCapabilities.Mobility, CraftState.Designing);
            CraftState[] rejectedStates = { CraftState.Designing, CraftState.UnderConstruction, CraftState.Destroyed, CraftState.Merged };
            foreach (CraftState state in rejectedStates)
            {
                craft.state = state;
                MissionCreateResult denied = world.Manager.CreateMission(saved.id, craft.craftId);
                Assert.False(denied.success);
                Assert.Null(denied.mission);
                Assert.Contains("#" + craft.craftId, denied.reason);
                Assert.Contains(state.ToString(), denied.reason);
                if (state == CraftState.Designing)
                {
                    Assert.Contains("仍在设计中", denied.reason);
                    Assert.Contains("不会延后自动创建", denied.reason);
                }
                Assert.Empty(world.Manager.Missions); // 未创建任何实际任务，也没有「延后自动创建」的记录
                Assert.Equal(state, craft.state); // 拒绝不改变船籍状态
            }
            craft.state = CraftState.Destroyed;
            Assert.Contains("已销毁", world.Manager.CreateMission(saved.id, craft.craftId).reason);

            // 不存在的实际对象同样明确拒绝。
            MissionCreateResult ghost = world.Manager.CreateMission(saved.id, 987654);
            Assert.False(ghost.success);
            Assert.Contains("不存在", ghost.reason);
            Assert.Empty(world.Manager.Missions);

            // 制造完成（Ready）后才允许创建实际任务。
            craft.state = CraftState.Ready;
            CraftCapabilityService.Grant(craft, CraftCapabilities.Communication);
            MissionCreateResult created = world.Manager.CreateMission(saved.id, craft.craftId);
            Assert.True(created.success, created.reason);
            Assert.NotNull(created.mission);
            MissionRecord mission = created.mission!;
            Assert.Single(world.Manager.Missions);
            Assert.Equal(saved.id, mission.templateId);
            Assert.Equal("提前保存的模板", mission.templateName);
            Assert.Equal(1, mission.templateRevision);
            Assert.Equal("ship-design-early", mission.designId);
            Assert.Equal("flight-program-early", mission.flightProgramId);
            Assert.Equal(craft.craftId, mission.craftId);
            Assert.Equal("未完工船", mission.craftName);
            Assert.Equal(MissionStatus.Pending, mission.status);
            Assert.Equal(1, mission.totalActions);
            Assert.Equal(10, mission.FindResource("fuel")!.amount);
            Assert.Contains(mission.history, h => h.kind == MissionHistoryKind.Created && h.message.Contains("提前保存的模板"));
            MissionCraftSnapshot snapshot = world.Manager.CaptureCraft(craft.craftId);
            Assert.True(snapshot.exists);
            Assert.Equal(CraftState.Ready, snapshot.state);
            Assert.True((snapshot.capabilities & (CraftCapabilities.Mobility | CraftCapabilities.Communication)) == (CraftCapabilities.Mobility | CraftCapabilities.Communication));
        }

        // ── S06：批量三艘成品，一艘受阻 ──────────────────────────────────

        [Fact]
        public void S06_BatchOfThreeReadyShips_OneBlockedByMissingCapability_OtherTwoCompleteIndependently()
        {
            using var world = new FakeGame();
            AddAction("rt.s06.prepare", label: "准备");
            AddAction("rt.s06.execute", CraftCapabilities.Mobility, ctx => MissionActionResult.Success("执行完成").WithResource(MissionResourceChange.Consume("fuel", 2, "燃料", "u")), label: "执行");
            AddAction("rt.s06.report", CraftCapabilities.Communication, label: "通信回报");
            AddAction("rt.s06.abort", label: "异常处理");

            MissionTemplate template = BuildTemplate("rt.tpl.s06", "S06 示例任务", "rt.s06.prepare", "rt.s06.execute", "rt.s06.report");
            template.requiredCapabilities = CraftCapabilities.Mobility | CraftCapabilities.Communication;
            template.triggerIds.Add(ManualMissionTrigger.TriggerId);
            template.exceptionActionIds.Add("rt.s06.abort");
            template.designId = "ship-design-s06";
            template.flightProgramId = "flight-program-s06";
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 10 });
            MissionTemplate saved = Save(world.Manager, template);

            CraftRecord shipA = NewCraft(world, "成品船 A", CraftCapabilities.Mobility | CraftCapabilities.Communication, CraftState.Ready);
            CraftRecord shipB = NewCraft(world, "成品船 B", CraftCapabilities.Mobility | CraftCapabilities.Communication, CraftState.Docked);
            CraftRecord shipC = NewCraft(world, "成品船 C（缺通信）", CraftCapabilities.Mobility, CraftState.Landed);

            MissionBatchResult batch = world.Manager.CreateBatch(saved.id, new[] { shipA.craftId, shipB.craftId, shipC.craftId });
            Assert.True(batch.success, batch.message);
            Assert.Equal("rt.tpl.s06", batch.templateId);
            Assert.StartsWith("mission-batch-", batch.batchId);
            Assert.Equal(3, batch.CreatedCount);
            Assert.Equal(0, batch.RejectedCount);
            Assert.Equal(3, batch.items.Count);
            Assert.Equal(3, world.Manager.Missions.Count);

            MissionRecord mA = batch.items[0].mission!;
            MissionRecord mB = batch.items[1].mission!;
            MissionRecord mC = batch.items[2].mission!;
            Assert.NotSame(mA, mB);
            Assert.NotSame(mB, mC);
            Assert.NotEqual(mA.missionId, mB.missionId);
            Assert.NotEqual(mB.missionId, mC.missionId);
            Assert.Equal(batch.batchId, mA.batchId);
            Assert.Equal(batch.batchId, mB.batchId);
            Assert.Equal(batch.batchId, mC.batchId);
            Assert.True(mA.fromBatch && mB.fromBatch && mC.fromBatch);
            Assert.Equal(shipA.craftId, mA.craftId);
            Assert.Equal(shipC.craftId, mC.craftId);
            // 批量实例不共享任何可变状态。
            Assert.NotSame(mA.actionIds, mB.actionIds);
            Assert.NotSame(mA.resources, mB.resources);
            Assert.NotSame(mA.resources[0], mB.resources[0]);
            Assert.NotSame(mA.history, mB.history);
            Assert.Equal(1, HistoryCount(mA, MissionHistoryKind.BatchCreated));
            Assert.Equal(1, HistoryCount(mC, MissionHistoryKind.ExceptionDeclared));
            Assert.Equal(3, mA.actionIds.Count);

            // 模板后续编辑不会改动已有实例的快照。
            template.actionIds.Clear();
            template.actionIds.Add("rt.s06.prepare");
            Save(world.Manager, template);
            Assert.Equal(3, mA.actionIds.Count);
            Assert.Equal(3, mC.actionIds.Count);

            List<MissionAdvanceResult> firstRound = world.Manager.AdvanceBatch(batch.batchId, tick: 100);
            Assert.Equal(3, firstRound.Count);
            Assert.True(mA.status == MissionStatus.Completed, "A 应完成：" + mA.resultMessage);
            Assert.True(mB.status == MissionStatus.Completed, "B 应完成：" + mB.resultMessage);
            Assert.Equal(MissionStatus.Blocked, mC.status); // 缺通信只阻塞 C
            Assert.True(mA.success && mB.success);
            Assert.False(mC.success);
            Assert.Equal("completed", mA.resultCode);
            Assert.Contains("缺少", mC.blockedReason);
            Assert.Contains("通信", mC.blockedReason);
            Assert.Equal("template-capability", mC.lastBlockedCode);
            Assert.Equal(0, mC.currentActionIndex);
            Assert.Equal(0, mC.completedActionCount);
            Assert.Equal(1, mC.blockedCount);
            Assert.Equal(1, HistoryCount(mC, MissionHistoryKind.ActionBlocked));
            Assert.Equal(0, HistoryCount(mA, MissionHistoryKind.ActionBlocked));
            Assert.Equal(0, HistoryCount(mB, MissionHistoryKind.ActionBlocked));
            Assert.Equal(3, mA.completedActionCount);
            Assert.Equal(3, mB.completedActionCount);
            Assert.Equal(3, HistoryCount(mA, MissionHistoryKind.ActionCompleted));
            Assert.Equal(1, HistoryCount(mA, MissionHistoryKind.Completed));
            Assert.Equal(1, HistoryCount(mB, MissionHistoryKind.Completed));
            // 独立资源：A/B 各消耗 2 燃料；C 未执行仍为 10。
            Assert.Equal(8, mA.FindResource("fuel")!.amount);
            Assert.Equal(2, mA.FindResource("fuel")!.consumed);
            Assert.Equal(8, mB.FindResource("fuel")!.amount);
            Assert.Equal(10, mC.FindResource("fuel")!.amount);
            Assert.Equal(0, mC.FindResource("fuel")!.consumed);

            // 条件恢复后再次显式推进 C：自行完成，不依赖/不等待 A/B。
            CraftCapabilityService.Grant(shipC, CraftCapabilities.Communication);
            MissionAdvanceResult retryC = world.Manager.Advance(mC.missionId, tick: 101);
            Assert.True(retryC.completed, retryC.message);
            Assert.Equal(MissionStatus.Completed, mC.status);
            Assert.Equal("", mC.blockedReason);
            Assert.Equal(1, mC.blockedCount);
            Assert.Equal(1, HistoryCount(mC, MissionHistoryKind.Unblocked));
            Assert.Equal(1, HistoryCount(mC, MissionHistoryKind.Completed));
            Assert.Equal(8, mC.FindResource("fuel")!.amount);
            Assert.Equal(3, HistoryCount(mC, MissionHistoryKind.ActionCompleted));

            // 历史/追溯：按动作顺序、带 tick 与序号；批次可回溯到三艘船。
            Assert.Contains(mC.history, h => h.kind == MissionHistoryKind.Unblocked && h.message.Contains("rt.s06.prepare"));
            List<MissionRecord> byBatch = world.Manager.GetByBatch(batch.batchId);
            Assert.Equal(3, byBatch.Count);
            Assert.Single(world.Manager.GetByCraft(shipB.craftId));
            List<MissionHistoryEntry> completedEntries = mA.history.Where(h => h.kind == MissionHistoryKind.ActionCompleted).ToList();
            Assert.Equal(new[] { "rt.s06.prepare", "rt.s06.execute", "rt.s06.report" }, completedEntries.Select(h => h.actionId).ToArray());
            Assert.True(completedEntries[0].sequence < completedEntries[1].sequence && completedEntries[1].sequence < completedEntries[2].sequence);
            Assert.Equal(100, completedEntries[0].tick);
            // 模板声明的异常处理动作只登记、不自动执行；实例历史可追溯。
            Assert.Contains(mA.history, h => h.kind == MissionHistoryKind.ExceptionDeclared && h.message.Contains("不自动执行"));
        }

        // ── S06：批量混入未完工船只拒绝该船 ──────────────────────────────

        [Fact]
        public void S06_BatchWithUnfinishedShipsRejectsOnlyThoseShips_OthersStillRun()
        {
            using var world = new FakeGame();
            AddAction("rt.batch.noop", label: "批量空动作");
            MissionTemplate template = BuildTemplate("rt.tpl.batch", "批量拒绝测试", "rt.batch.noop");
            MissionTemplate saved = Save(world.Manager, template);

            CraftRecord ready1 = NewCraft(world, "成品1", CraftCapabilities.Mobility, CraftState.Ready);
            CraftRecord designing = NewCraft(world, "未完工1", CraftCapabilities.Mobility, CraftState.Designing);
            CraftRecord ready2 = NewCraft(world, "成品2", CraftCapabilities.Mobility, CraftState.Ready);
            CraftRecord building = NewCraft(world, "未完工2", CraftCapabilities.Mobility, CraftState.UnderConstruction);
            CraftRecord ready3 = NewCraft(world, "成品3", CraftCapabilities.Mobility, CraftState.Docked);
            int[] input = { ready1.craftId, designing.craftId, ready2.craftId, building.craftId, ready3.craftId };

            MissionBatchResult batch = world.Manager.CreateBatch(saved.id, input);
            Assert.True(batch.success, batch.message);
            Assert.Equal(5, batch.items.Count);
            Assert.Equal(3, batch.CreatedCount);
            Assert.Equal(2, batch.RejectedCount);
            Assert.Equal(3, world.Manager.Missions.Count);
            Assert.DoesNotContain(world.Manager.Missions, m => m.craftId == designing.craftId);
            Assert.DoesNotContain(world.Manager.Missions, m => m.craftId == building.craftId);
            Assert.Empty(world.Manager.GetByCraft(designing.craftId));
            MissionCreateResult rejectedDesigning = batch.items[1];
            Assert.False(rejectedDesigning.success);
            Assert.Equal(designing.craftId, rejectedDesigning.craftId);
            Assert.Contains("设计中", rejectedDesigning.reason);
            Assert.Contains("不会延后自动创建", rejectedDesigning.reason);
            MissionCreateResult rejectedBuilding = batch.items[3];
            Assert.False(rejectedBuilding.success);
            Assert.Contains("尚未完工", rejectedBuilding.reason);
            Assert.Equal(CraftState.Designing, designing.state); // 拒绝不改变船籍
            Assert.Equal(CraftState.UnderConstruction, building.state);
            Assert.Contains("拒绝 2 项", batch.message);
            Assert.Contains("设计中", batch.message);

            // 三艘成品船各自推进完成；被拒绝的船没有任务，也不会阻塞其它船。
            List<MissionAdvanceResult> advances = world.Manager.AdvanceAll(tick: 50);
            Assert.Equal(3, advances.Count);
            Assert.All(advances, r => Assert.True(r.completed, r.message));
            Assert.All(world.Manager.Missions, m => Assert.Equal(MissionStatus.Completed, m.status));
            Assert.Equal(3, world.Manager.GetByBatch(batch.batchId).Count);

            // 全部输入都未完工：批量不创建任务、返回明确拒绝原因，不抛异常。
            MissionBatchResult allRejected = world.Manager.CreateBatch(saved.id, new[] { designing.craftId, building.craftId });
            Assert.False(allRejected.success);
            Assert.Equal(0, allRejected.CreatedCount);
            Assert.Equal(2, allRejected.RejectedCount);
            Assert.Equal(3, world.Manager.Missions.Count);
            Assert.Contains("拒绝 2 项", allRejected.message);

            // 模板引用未注册动作：单体/批量都明确拒绝，不创建实例。
            MissionTemplate broken = BuildTemplate("rt.tpl.broken", "引用缺失动作", "rt.not-registered-action");
            MissionTemplate savedBroken = Save(world.Manager, broken);
            MissionCreateResult brokenSingle = world.Manager.CreateMission(savedBroken.id, ready1.craftId);
            Assert.False(brokenSingle.success);
            Assert.Contains("rt.not-registered-action", brokenSingle.reason);
            Assert.Contains("未注册的动作", brokenSingle.reason);
            MissionBatchResult brokenBatch = world.Manager.CreateBatch(savedBroken.id, new[] { ready1.craftId, ready2.craftId });
            Assert.False(brokenBatch.success);
            Assert.Equal(0, brokenBatch.CreatedCount);
            Assert.Equal(2, brokenBatch.RejectedCount);
            Assert.Contains("未注册的动作", brokenBatch.items[0].reason);
            Assert.Equal(3, world.Manager.Missions.Count);
        }

        // ── 批量中一艘动作失败，另两艘继续完成；资源/进度独立 ─────────────

        [Fact]
        public void Batch_OneActionFails_OtherTwoContinueAndComplete_WithIndependentProgressResourcesAndResults()
        {
            using var world = new FakeGame();
            AddAction("rt.iso.consume", label: "消耗", execute: ctx => MissionActionResult.Success("消耗完成").WithResource(MissionResourceChange.Consume("fuel", 10, "燃料", "u")));
            AddAction("rt.iso.finish", label: "收尾", execute: ctx => MissionActionResult.Success("收尾完成").WithResource(MissionResourceChange.Consume("fuel", 5, "燃料", "u")));

            MissionTemplate template = BuildTemplate("rt.tpl.iso", "隔离测试", "rt.iso.consume", "rt.iso.finish");
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 100 });
            MissionTemplate saved = Save(world.Manager, template);

            CraftRecord shipA = NewCraft(world, "A", CraftCapabilities.Mobility);
            CraftRecord shipB = NewCraft(world, "B", CraftCapabilities.Mobility);
            CraftRecord shipC = NewCraft(world, "C", CraftCapabilities.Mobility);
            // 让 B 的收尾动作失败（消耗 30 后失败）——通过动作读取 craftId 实现，不依赖共享可变状态。
            var finish = (TestAction)MissionActionRegistry.Find("rt.iso.finish")!;
            finish.execute = ctx =>
            {
                if (ctx.craft.craftId == shipB.craftId)
                    return MissionActionResult.Failed("craft-specific-failure", "B 船收尾故障（测试）").WithResource(MissionResourceChange.Consume("fuel", 30, "燃料", "u"));
                return MissionActionResult.Success("收尾完成").WithResource(MissionResourceChange.Consume("fuel", 5, "燃料", "u"));
            };

            MissionBatchResult batch = world.Manager.CreateBatch(saved.id, new[] { shipA.craftId, shipB.craftId, shipC.craftId });
            Assert.True(batch.success, batch.message);
            MissionRecord mA = batch.items[0].mission!;
            MissionRecord mB = batch.items[1].mission!;
            MissionRecord mC = batch.items[2].mission!;

            // 第一轮：每个实例只推进 1 个动作（进度独立、各自记账 10 燃料）。
            List<MissionAdvanceResult> round1 = world.Manager.AdvanceAll(tick: 10, maxActions: 1);
            Assert.Equal(3, round1.Count);
            foreach (MissionRecord m in new[] { mA, mB, mC })
            {
                Assert.Equal(MissionStatus.Running, m.status);
                Assert.Equal(1, m.currentActionIndex);
                Assert.Equal(1, m.completedActionCount);
                Assert.Equal(90, m.FindResource("fuel")!.amount);
                Assert.Equal(10, m.FindResource("fuel")!.consumed);
                Assert.Equal(1, m.advanceCount);
            }

            // 第二轮：A 完成，B 失败，C 在 B 之后仍继续完成（单艘失败不卡住其它）。
            List<MissionAdvanceResult> round2 = world.Manager.AdvanceAll(tick: 11);
            Assert.Equal(3, round2.Count);
            Assert.Equal(MissionStatus.Completed, mA.status);
            Assert.Equal(MissionStatus.Failed, mB.status);
            Assert.Equal(MissionStatus.Completed, mC.status);
            Assert.True(mA.success);
            Assert.False(mB.success);
            Assert.True(mC.success);
            Assert.Equal("completed", mA.resultCode);
            Assert.Equal("craft-specific-failure", mB.resultCode);
            Assert.Contains("B 船收尾故障", mB.resultMessage);
            Assert.Equal("completed", mC.resultCode);
            Assert.Equal(2, mA.completedActionCount);
            Assert.Equal(1, mB.completedActionCount); // B 停在失败的第 2 个动作
            Assert.Equal(1, mB.currentActionIndex);
            Assert.Equal(2, mC.completedActionCount);
            // 独立资源与结果：A/C 消耗 10+5=15；B 消耗 10+30=40。
            Assert.Equal(85, mA.FindResource("fuel")!.amount);
            Assert.Equal(15, mA.FindResource("fuel")!.consumed);
            Assert.Equal(60, mB.FindResource("fuel")!.amount);
            Assert.Equal(40, mB.FindResource("fuel")!.consumed);
            Assert.Equal(85, mC.FindResource("fuel")!.amount);
            Assert.Equal(15, mC.FindResource("fuel")!.consumed);
            // 历史各自独立；B 有失败记录，A/C 没有。
            Assert.Equal(1, HistoryCount(mB, MissionHistoryKind.ActionFailed));
            Assert.Equal(1, HistoryCount(mB, MissionHistoryKind.Failed));
            Assert.Equal(0, HistoryCount(mA, MissionHistoryKind.ActionFailed));
            Assert.Equal(0, HistoryCount(mC, MissionHistoryKind.ActionFailed));
            Assert.Equal(1, HistoryCount(mA, MissionHistoryKind.Completed));
            Assert.Equal(1, HistoryCount(mC, MissionHistoryKind.Completed));
            Assert.NotSame(mA.history, mC.history);
            // 批量中所有实例都按各自节奏推进，不存在共享进度对象（B 第二轮虽失败也计入一次显式 Advance）。
            Assert.Equal(2, mA.completedActionCount);
            Assert.Equal(2, mA.advanceCount);
            Assert.Equal(2, mB.advanceCount);
            Assert.Equal(2, mC.advanceCount);
            // 修改 A 的结果/资源不影响其它实例。
            mA.resultMessage = "mutated";
            mA.FindResource("fuel")!.amount = -1;
            Assert.Contains("收尾", mB.resultMessage);
            Assert.Equal(60, mB.FindResource("fuel")!.amount);
            Assert.Equal(85, mC.FindResource("fuel")!.amount);
            Assert.NotEqual("mutated", mC.resultMessage);
        }

        // ── 注入 fake 执行器 ──────────────────────────────────────────────

        [Fact]
        public void InjectedExecutorCanForceFailureForOneInstance_WithoutChangingRegistryOrOtherInstances()
        {
            using var world = new FakeGame();
            TestAction action = AddAction("rt.exec.noop", label: "空动作");
            MissionTemplate saved = Save(world.Manager, BuildTemplate("rt.tpl.exec", "执行器注入测试", "rt.exec.noop"));
            CraftRecord shipA = NewCraft(world, "A", CraftCapabilities.Mobility);
            CraftRecord shipB = NewCraft(world, "B", CraftCapabilities.Mobility);
            CraftRecord shipC = NewCraft(world, "C", CraftCapabilities.Mobility);
            MissionBatchResult batch = world.Manager.CreateBatch(saved.id, new[] { shipA.craftId, shipB.craftId, shipC.craftId });
            Assert.True(batch.success, batch.message);

            var executor = new FailForCraftExecutor { failCraftId = shipB.craftId };
            world.Manager.Executor = executor;
            try
            {
                List<MissionAdvanceResult> results = world.Manager.AdvanceBatch(batch.batchId, tick: 1);
                Assert.Equal(3, results.Count);
                Assert.Equal(3, executor.calls);
                MissionRecord mA = batch.items[0].mission!;
                MissionRecord mB = batch.items[1].mission!;
                MissionRecord mC = batch.items[2].mission!;
                Assert.Equal(MissionStatus.Completed, mA.status);
                Assert.Equal(MissionStatus.Failed, mB.status);
                Assert.Equal("injected", mB.resultCode);
                Assert.Contains("注入失败", mB.resultMessage);
                Assert.Equal(MissionStatus.Completed, mC.status);
                Assert.Equal(2, action.calledCraftIds.Count); // 只有 A/C 实际调用注册动作；B 被注入执行器拦下
                Assert.Contains(shipA.craftId, action.calledCraftIds);
                Assert.Contains(shipC.craftId, action.calledCraftIds);
                Assert.DoesNotContain(shipB.craftId, action.calledCraftIds);
            }
            finally
            {
                world.Manager.Executor = RegisteredMissionActionExecutor.Instance;
            }
            // 恢复默认执行器后，新任务正常走注册动作。
            MissionCreateResult fresh = world.Manager.CreateMission(saved.id, shipB.craftId);
            Assert.True(fresh.success, fresh.reason);
            MissionAdvanceResult done = world.Manager.Advance(fresh.mission!.missionId, tick: 2);
            Assert.True(done.completed, done.message);
            Assert.Equal(3, action.calledCraftIds.Count);
        }

        // ── 能力判定经 CraftCapabilityService（提供者/缺设备）──────────────

        [Fact]
        public void CapabilityIsCheckedThroughCraftCapabilityService_AndUnblocksAfterProviderGrant()
        {
            using var world = new FakeGame();
            AddAction("rt.cap.noop", label: "能力测试动作");
            MissionTemplate template = BuildTemplate("rt.tpl.cap", "能力检查测试", "rt.cap.noop");
            template.requiredCapabilities = CraftCapabilities.Construction;
            MissionTemplate saved = Save(world.Manager, template);
            CraftRecord craftA = NewCraft(world, "有施工能力", CraftCapabilities.None, CraftState.Ready);
            CraftRecord craftB = NewCraft(world, "无施工能力", CraftCapabilities.None, CraftState.Ready);
            var provider = new TestCapabilityProvider();
            provider.grants[craftA.craftId] = CraftCapabilities.Construction;
            CraftCapabilityService.RegisterProvider(provider);
            try
            {
                MissionCreateResult a = world.Manager.CreateMission(saved.id, craftA.craftId);
                MissionCreateResult b = world.Manager.CreateMission(saved.id, craftB.craftId);
                // 能力缺失不阻止创建实例；推进时按 CraftCapabilityService 的实际结果受阻并只阻塞该实例。
                Assert.True(a.success, a.reason);
                Assert.True(b.success, b.reason);
                MissionAdvanceResult ra = world.Manager.Advance(a.mission!.missionId, tick: 1);
                MissionAdvanceResult rb = world.Manager.Advance(b.mission!.missionId, tick: 1);
                Assert.True(ra.completed, ra.message);
                Assert.Equal(MissionStatus.Completed, a.mission.status);
                Assert.Equal(MissionStatus.Blocked, b.mission.status);
                Assert.Contains("缺少", b.mission.blockedReason);
                Assert.Contains("施工", b.mission.blockedReason);
                Assert.Equal("template-capability", b.mission.lastBlockedCode);
                Assert.Equal(CraftCapabilities.None, world.Manager.CaptureCraft(craftB.craftId).capabilities);

                // 提供者追加能力（等价于安装设备/设施）后，同一实例再次推进即完成。
                provider.grants[craftB.craftId] = CraftCapabilities.Construction;
                MissionAdvanceResult retry = world.Manager.Advance(b.mission.missionId, tick: 2);
                Assert.True(retry.completed, retry.message);
                Assert.Equal(MissionStatus.Completed, b.mission.status);
                Assert.Equal(1, HistoryCount(b.mission, MissionHistoryKind.Unblocked));
                Assert.Equal(1, b.mission.blockedCount);
                Assert.Equal(1, HistoryCount(a.mission, MissionHistoryKind.Completed));
            }
            finally
            {
                CraftCapabilityService.UnregisterProvider(provider);
            }
            // 移除提供者后能力消失：新实例再次受阻，不伪报能力。
            CraftRecord craftC = NewCraft(world, "无能力新船", CraftCapabilities.None, CraftState.Ready);
            MissionCreateResult c = world.Manager.CreateMission(saved.id, craftC.craftId);
            Assert.True(c.success, c.reason);
            world.Manager.Advance(c.mission!.missionId, tick: 3);
            Assert.Equal(MissionStatus.Blocked, c.mission.status);
        }

        // ── 暂停/继续/保留/取消/替换执行对象 ──────────────────────────────

        [Fact]
        public void PauseResumeRetainCancelAndReplaceExecutor_ThroughManager()
        {
            using var world = new FakeGame();
            AddAction("rt.ctrl.step", label: "步骤", execute: ctx => MissionActionResult.Success("步骤完成").WithResource(MissionResourceChange.Consume("fuel", 1, "燃料", "u")));
            MissionTemplate template = BuildTemplate("rt.tpl.ctrl", "控制操作测试", "rt.ctrl.step", "rt.ctrl.step");
            template.requiredCapabilities = CraftCapabilities.Mobility;
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 5 });
            MissionTemplate saved = Save(world.Manager, template);
            CraftRecord shipA = NewCraft(world, "船A", CraftCapabilities.Mobility);
            CraftRecord shipB = NewCraft(world, "船B", CraftCapabilities.Mobility | CraftCapabilities.Communication);
            CraftRecord shipC = NewCraft(world, "未完工C", CraftCapabilities.Mobility | CraftCapabilities.Communication, CraftState.Designing);

            MissionCreateResult created = world.Manager.CreateMission(saved.id, shipA.craftId);
            Assert.True(created.success, created.reason);
            MissionRecord m = created.mission!;
            Assert.True(world.Manager.Advance(m.missionId, tick: 1, maxActions: 1).advanced);
            Assert.Equal(MissionStatus.Running, m.status);
            Assert.Equal(1, m.completedActionCount);

            MissionOperationResult paused = world.Manager.Pause(m.missionId, tick: 2);
            Assert.True(paused.success, paused.message);
            Assert.Equal(MissionStatus.Paused, m.status);
            Assert.Equal(MissionStatus.Running, m.statusBeforePause);
            Assert.False(world.Manager.Advance(m.missionId, tick: 3).advanced);
            Assert.Equal(1, m.completedActionCount);
            // AdvanceAll 跳过已暂停/已结束实例。
            List<MissionAdvanceResult> skipped = world.Manager.AdvanceAll(tick: 4);
            Assert.DoesNotContain(skipped, r => r.missionId == m.missionId);
            Assert.Equal(MissionStatus.Paused, m.status);
            // 暂停期间可标记保留（长期任务暂停并保留）。
            Assert.True(world.Manager.SetRetained(m.missionId, true, tick: 4).success);
            Assert.True(m.retained);
            MissionOperationResult resumed = world.Manager.Resume(m.missionId, tick: 5);
            Assert.True(resumed.success, resumed.message);
            Assert.Equal(MissionStatus.Running, m.status);
            MissionAdvanceResult done = world.Manager.Advance(m.missionId, tick: 6);
            Assert.True(done.completed, done.message);
            Assert.Equal(MissionStatus.Completed, m.status);
            Assert.True(m.retained); // 保留标记跨完成保留
            Assert.Equal(3, m.FindResource("fuel")!.amount); // 5 - 两个步骤各 1
            Assert.False(world.Manager.Cancel(m.missionId, tick: 7).success); // 已完成不可取消
            Assert.False(world.Manager.ReplaceExecutor(m.missionId, shipA.craftId, tick: 7).success); // 已完成不可替换

            // 取消：保留进度/资源/历史；取消后不再推进。
            MissionCreateResult toCancel = world.Manager.CreateMission(saved.id, shipA.craftId);
            Assert.True(toCancel.success, toCancel.reason);
            MissionRecord cancelRecord = toCancel.mission!;
            Assert.True(world.Manager.Advance(cancelRecord.missionId, tick: 10, maxActions: 1).advanced);
            MissionOperationResult cancelled = world.Manager.Cancel(cancelRecord.missionId, tick: 11, "测试取消任务");
            Assert.True(cancelled.success, cancelled.message);
            Assert.Equal(MissionStatus.Cancelled, cancelRecord.status);
            Assert.Equal("cancelled", cancelRecord.resultCode);
            Assert.Equal("测试取消任务", cancelRecord.resultMessage);
            Assert.Equal(1, cancelRecord.completedActionCount);
            Assert.Equal(4, cancelRecord.FindResource("fuel")!.amount);
            Assert.Equal(1, HistoryCount(cancelRecord, MissionHistoryKind.Cancelled));
            Assert.False(world.Manager.Advance(cancelRecord.missionId, tick: 12).advanced);
            Assert.False(world.Manager.Cancel(cancelRecord.missionId, tick: 12).success);

            // 替换执行对象：A 缺通信而受阻 → 换成 B 后继续并完成；进度/资源/历史保留。
            MissionTemplate commsTemplate = BuildTemplate("rt.tpl.ctrl.comms", "需要通信", "rt.ctrl.step", "rt.ctrl.step");
            commsTemplate.requiredCapabilities = CraftCapabilities.Mobility | CraftCapabilities.Communication;
            commsTemplate.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 10 });
            MissionTemplate savedComms = Save(world.Manager, commsTemplate);
            MissionCreateResult replaceMission = world.Manager.CreateMission(savedComms.id, shipA.craftId);
            Assert.True(replaceMission.success, replaceMission.reason);
            MissionRecord rm = replaceMission.mission!;
            Assert.True(world.Manager.Advance(rm.missionId, tick: 20).blocked);
            Assert.Equal(MissionStatus.Blocked, rm.status);
            Assert.Contains("通信", rm.blockedReason);
            int historyBeforeReplace = rm.history.Count;

            MissionOperationResult unfinished = world.Manager.ReplaceExecutor(rm.missionId, shipC.craftId, tick: 21);
            Assert.False(unfinished.success);
            Assert.Contains("设计中", unfinished.message);
            Assert.Equal(shipA.craftId, rm.craftId);

            MissionOperationResult same = world.Manager.ReplaceExecutor(rm.missionId, shipA.craftId, tick: 21);
            Assert.False(same.success);
            Assert.Contains("相同", same.message);

            MissionOperationResult replaced = world.Manager.ReplaceExecutor(rm.missionId, shipB.craftId, tick: 22);
            Assert.True(replaced.success, replaced.message);
            Assert.Equal(shipB.craftId, rm.craftId);
            Assert.Equal("船B", rm.craftName);
            Assert.Equal(MissionStatus.Running, rm.status); // 旧受阻原因清除，待按新船重新校验
            Assert.Equal("", rm.blockedReason);
            Assert.Equal(0, rm.currentActionIndex);
            Assert.Equal(10, rm.FindResource("fuel")!.amount);
            Assert.Equal(historyBeforeReplace + 1, rm.history.Count);
            Assert.Equal(MissionHistoryKind.ExecutorReplaced, rm.history[rm.history.Count - 1].kind);
            MissionAdvanceResult afterReplace = world.Manager.Advance(rm.missionId, tick: 23);
            Assert.True(afterReplace.completed, afterReplace.message);
            Assert.Equal(MissionStatus.Completed, rm.status);
            Assert.Equal(8, rm.FindResource("fuel")!.amount);

            // 受阻时暂停 → 继续恢复为受阻；补能力后完成。
            CraftRecord shipD = NewCraft(world, "缺通信D", CraftCapabilities.Mobility);
            MissionCreateResult blocked = world.Manager.CreateMission(savedComms.id, shipD.craftId);
            Assert.True(blocked.success, blocked.reason);
            MissionRecord bm = blocked.mission!;
            world.Manager.Advance(bm.missionId, tick: 30);
            Assert.Equal(MissionStatus.Blocked, bm.status);
            Assert.True(world.Manager.Pause(bm.missionId, tick: 31).success);
            Assert.Equal(MissionStatus.Paused, bm.status);
            Assert.True(world.Manager.Resume(bm.missionId, tick: 32).success);
            Assert.Equal(MissionStatus.Blocked, bm.status);
            Assert.Contains("通信", bm.blockedReason);
            CraftCapabilityService.Grant(shipD, CraftCapabilities.Communication);
            Assert.True(world.Manager.Advance(bm.missionId, tick: 33).completed);
            Assert.Equal(1, bm.blockedCount);
        }

        // ── 模板库：提前保存/编辑/另存副本/删除/预设解析 ───────────────────

        [Fact]
        public void TemplateLibrary_SaveEditDuplicatePresetIsReadOnlyAndDeleteOnlyLibrary()
        {
            using var world = new FakeGame();
            AddAction("rt.lib.noop", label: "库动作");
            AddPreset("rt.preset.survey", "预设勘测", "rt.lib.noop");

            // 预设通过模板解析可见且返回副本。
            Assert.NotNull(world.Manager.ResolveTemplate("rt.preset.survey"));
            MissionTemplate fromPreset = world.Manager.ResolveTemplate("rt.preset.survey")!;
            Assert.True(fromPreset.isPreset);
            Assert.Equal("预设勘测", fromPreset.name);
            fromPreset.actionIds.Add("mutated");
            Assert.Single(world.Manager.ResolveTemplate("rt.preset.survey")!.actionIds);

            // 新建/保存：空 id 自动分配，先于任何航天器保存，保留关联引用与初始资源/扩展数据。
            MissionTemplate draft = BuildTemplate("", "自建模板", "rt.lib.noop");
            draft.designId = "ship-design-lib";
            draft.flightProgramId = "flight-lib";
            draft.requiredCapabilities = CraftCapabilities.Mobility;
            draft.source = ""; // 玩家自建默认来源应为 player
            draft.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 7 });
            draft.data.Add(new MissionDataEntry("k", "v"));
            MissionTemplate saved = Save(world.Manager, draft);
            Assert.StartsWith("mission-template-", saved.id);
            Assert.False(saved.isPreset);
            Assert.Equal("player", saved.source);
            Assert.Equal(1, saved.revision);
            Assert.Equal("ship-design-lib", saved.designId);
            Assert.Equal("flight-lib", saved.flightProgramId);
            Assert.Equal(7, saved.initialResources[0].amount);
            Assert.Equal("v", saved.data[0].value);
            Assert.Single(world.Manager.LibraryTemplates);
            Assert.Equal(2, world.Manager.AllTemplates().Count); // 自建 + 预设

            // 同 id 再保存：修订号 +1，不新增条目。
            MissionTemplate edit = saved.Clone();
            edit.description = "已编辑";
            MissionTemplate saved2 = Save(world.Manager, edit);
            Assert.Equal(2, saved2.revision);
            Assert.Equal("已编辑", saved2.description);
            Assert.Single(world.Manager.LibraryTemplates);

            // 不能覆盖预设 id。
            MissionTemplate collide = BuildTemplate("rt.preset.survey", "冲突模板", "rt.lib.noop");
            Assert.Null(world.Manager.SaveTemplate(collide, out string collideError));
            Assert.Contains("预设", collideError);
            Assert.Single(world.Manager.LibraryTemplates);

            // 从预设另存副本：新 id、可编辑、动作复制。
            MissionTemplate? copy = world.Manager.DuplicateTemplate("rt.preset.survey", out string copyError);
            Assert.True(copy != null, copyError);
            Assert.NotEqual("rt.preset.survey", copy!.id);
            Assert.False(copy.isPreset);
            Assert.Contains("副本", copy.name);
            Assert.Single(copy.actionIds);
            Assert.Equal(2, world.Manager.LibraryTemplates.Count);
            MissionTemplate? copySaved = world.Manager.SaveTemplate(copy, out string copySaveError);
            Assert.True(copySaved != null, copySaveError);

            // 预设不可删除；自建可删除；不存在的给它原因。
            Assert.False(world.Manager.DeleteTemplate("rt.preset.survey", out string presetDeleteError));
            Assert.Contains("预设", presetDeleteError);
            Assert.True(world.Manager.DeleteTemplate(saved.id, out string deleteError), deleteError);
            Assert.Null(world.Manager.ResolveTemplate(saved.id));
            Assert.False(world.Manager.DeleteTemplate("no-such-template", out string missingError));
            Assert.Contains("不存在", missingError);
            // 模板结构问题在保存时明确拒绝。
            MissionTemplate bad = new MissionTemplate { name = "", actionIds = { "" } };
            Assert.Null(world.Manager.SaveTemplate(bad, out string badError));
            Assert.Contains("模板无效", badError);

            // 未注册动作的模板允许提前保存（作者/子模组加载顺序），但创建任务时明确拒绝。
            MissionTemplate pending = BuildTemplate("rt.lib.pending", "引用未加载动作", "rt.not-loaded");
            Assert.NotNull(world.Manager.SaveTemplate(pending, out string pendingError));
            CraftRecord ready = NewCraft(world, "成品", CraftCapabilities.Mobility);
            MissionCreateResult denied = world.Manager.CreateMission("rt.lib.pending", ready.craftId);
            Assert.False(denied.success);
            Assert.Contains("rt.not-loaded", denied.reason);
            Assert.Contains("未注册的动作", denied.reason);
        }

        // ── Scribe 持久化往返 ──────────────────────────────────────────────

        [Fact]
        public void Persistence_ScribeRoundTrip_PreservesTemplatesMissionsProgressResourcesBlockedHistoryRetainedAndReplacedExecutor()
        {
            using var world = new FakeGame();
            AddAction("rt.persist.consume", label: "持久化消耗", execute: ctx => MissionActionResult.Success("消耗完成").WithResource(MissionResourceChange.Consume("fuel", 3, "燃料", "u")));
            AddAction("rt.persist.finish", label: "持久化收尾", execute: ctx => MissionActionResult.Success("收尾完成").WithResource(MissionResourceChange.Consume("fuel", 2, "燃料", "u")));
            MissionTemplate template = BuildTemplate("rt.tpl.persist", "持久化模板", "rt.persist.consume", "rt.persist.finish");
            template.description = "持久化测试描述";
            template.requiredCapabilities = CraftCapabilities.Mobility | CraftCapabilities.Communication;
            template.triggerIds.Add(ManualMissionTrigger.TriggerId);
            template.exceptionActionIds.Add("rt.persist.finish");
            template.designId = "ship-design-persist";
            template.flightProgramId = "flight-program-persist";
            template.notes = "持久化备注";
            template.initialResources.Add(new MissionResource { key = "fuel", label = "燃料", unit = "u", amount = 50 });
            template.data.Add(new MissionDataEntry("persist-key", "persist-value"));
            MissionTemplate saved = Save(world.Manager, template);

            CraftRecord shipA = NewCraft(world, "船A", CraftCapabilities.Mobility | CraftCapabilities.Communication);
            CraftRecord shipB = NewCraft(world, "船B", CraftCapabilities.Mobility | CraftCapabilities.Communication, CraftState.Docked);
            CraftRecord shipC = NewCraft(world, "船C缺通信", CraftCapabilities.Mobility, CraftState.Landed);
            CraftRecord shipD = NewCraft(world, "船D缺通信", CraftCapabilities.Mobility);
            CraftRecord shipE = NewCraft(world, "船E", CraftCapabilities.Mobility | CraftCapabilities.Communication);
            CraftRecord shipF = NewCraft(world, "船F", CraftCapabilities.Mobility | CraftCapabilities.Communication);

            MissionBatchResult batch = world.Manager.CreateBatch(saved.id, new[] { shipA.craftId, shipB.craftId, shipC.craftId });
            Assert.True(batch.success, batch.message);
            world.Manager.AdvanceBatch(batch.batchId, tick: 10);
            MissionRecord mA = batch.items[0].mission!;
            MissionRecord mB = batch.items[1].mission!;
            MissionRecord mC = batch.items[2].mission!;
            Assert.Equal(MissionStatus.Completed, mA.status);
            Assert.Equal(MissionStatus.Completed, mB.status);
            Assert.Equal(MissionStatus.Blocked, mC.status);
            Assert.Equal(45, mA.FindResource("fuel")!.amount);
            Assert.Equal(50, mC.FindResource("fuel")!.amount);

            // 暂停受阻的 C 并保留；替换 D 的执行对象到 E。
            Assert.True(world.Manager.Pause(mC.missionId, tick: 11).success);
            Assert.True(world.Manager.SetRetained(mC.missionId, true, tick: 12).success);
            MissionCreateResult replaceMission = world.Manager.CreateMission(saved.id, shipD.craftId);
            Assert.True(replaceMission.success, replaceMission.reason);
            MissionRecord mD = replaceMission.mission!;
            world.Manager.Advance(mD.missionId, tick: 13);
            Assert.Equal(MissionStatus.Blocked, mD.status);
            Assert.True(world.Manager.ReplaceExecutor(mD.missionId, shipE.craftId, tick: 14).success);
            Assert.True(world.Manager.Advance(mD.missionId, tick: 15).completed);
            Assert.Equal(45, mD.FindResource("fuel")!.amount);

            int historyA = mA.history.Count;
            int historyC = mC.history.Count;
            int historyD = mD.history.Count;
            int nextSeqD = mD.nextHistorySequence;
            Assert.Equal(4, world.Manager.Missions.Count);
            Assert.Equal(historyA, mA.history[historyA - 1].sequence); // 历史序号从 1 起连续递增
            Assert.Equal(1, mA.history[0].sequence);

            string path = Path.Combine(Path.GetTempPath(), "pfl-missions-" + Guid.NewGuid().ToString("N") + ".rws");
            try
            {
                Scribe.saver.InitSaving(path, "missionManager");
                world.Manager.ExposeData();
                Scribe.saver.FinalizeSaving();
                Assert.True(File.Exists(path));

                var loaded = new MissionManager(world.Game);
                // 与 ShipDesignerControllerTests/GroundCraftRuntimeTests 同款收尾：托管测试里用 ExitNode + mode=Inactive 结束根节点。
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.Single(loaded.LibraryTemplates);
                Assert.Equal(4, loaded.Missions.Count);
                MissionTemplate loadedTemplate = loaded.LibraryTemplates[0];
                Assert.Equal(saved.id, loadedTemplate.id);
                Assert.Equal("持久化模板", loadedTemplate.name);
                Assert.Equal("持久化测试描述", loadedTemplate.description);
                Assert.Equal(CraftCapabilities.Mobility | CraftCapabilities.Communication, loadedTemplate.requiredCapabilities);
                Assert.Equal(new[] { "rt.persist.consume", "rt.persist.finish" }, loadedTemplate.actionIds.ToArray());
                Assert.Equal(new[] { ManualMissionTrigger.TriggerId }, loadedTemplate.triggerIds.ToArray());
                Assert.Equal(new[] { "rt.persist.finish" }, loadedTemplate.exceptionActionIds.ToArray());
                Assert.Equal("ship-design-persist", loadedTemplate.designId);
                Assert.Equal("flight-program-persist", loadedTemplate.flightProgramId);
                Assert.Equal("持久化备注", loadedTemplate.notes);
                Assert.False(loadedTemplate.isPreset);
                Assert.Equal("rt-test", loadedTemplate.source);
                Assert.Single(loadedTemplate.initialResources);
                Assert.Equal("fuel", loadedTemplate.initialResources[0].key);
                Assert.Equal(50, loadedTemplate.initialResources[0].amount);
                Assert.Single(loadedTemplate.data);
                Assert.Equal("persist-key", loadedTemplate.data[0].key);
                Assert.Equal("persist-value", loadedTemplate.data[0].value);
                Assert.NotNull(loaded.ResolveTemplate(saved.id));

                MissionRecord lA = loaded.Get(mA.missionId)!;
                MissionRecord lB = loaded.Get(mB.missionId)!;
                MissionRecord lC = loaded.Get(mC.missionId)!;
                MissionRecord lD = loaded.Get(mD.missionId)!;
                Assert.NotNull(lA);
                Assert.NotNull(lB);
                Assert.NotNull(lC);
                Assert.NotNull(lD);
                Assert.Equal(MissionStatus.Completed, lA.status);
                Assert.True(lA.success);
                Assert.Equal("completed", lA.resultCode);
                Assert.Equal(2, lA.completedActionCount);
                Assert.Equal(2, lA.currentActionIndex);
                Assert.Equal(2, lA.totalActions);
                Assert.Equal(1.0, lA.ProgressFraction);
                Assert.Equal(shipA.craftId, lA.craftId);
                Assert.Equal("船A", lA.craftName);
                Assert.Equal(saved.id, lA.templateId);
                Assert.Equal("持久化模板", lA.templateName);
                Assert.Equal(1, lA.templateRevision);
                Assert.Equal("ship-design-persist", lA.designId);
                Assert.Equal("flight-program-persist", lA.flightProgramId);
                Assert.Equal(batch.batchId, lA.batchId);
                Assert.True(lA.fromBatch);
                Assert.Equal(2, lA.actionIds.Count);
                Assert.Single(lA.triggerIds);
                Assert.Single(lA.exceptionActionIds);
                Assert.Equal(CraftCapabilities.Mobility | CraftCapabilities.Communication, lA.requiredCapabilities);
                Assert.Equal(45, lA.FindResource("fuel")!.amount);
                Assert.Equal(5, lA.FindResource("fuel")!.consumed);
                Assert.Equal(0, lA.FindResource("fuel")!.produced);
                Assert.Equal(historyA, lA.history.Count);
                Assert.Equal(10, lA.lastAdvanceTick);
                Assert.Equal(1, lA.advanceCount);
                Assert.Equal(1, HistoryCount(lA, MissionHistoryKind.Created));
                Assert.Equal(1, HistoryCount(lA, MissionHistoryKind.BatchCreated));
                Assert.Equal(2, HistoryCount(lA, MissionHistoryKind.ActionCompleted));
                Assert.Equal(1, HistoryCount(lA, MissionHistoryKind.Completed));
                Assert.Contains(lA.history, h => h.kind == MissionHistoryKind.ExceptionDeclared && h.message.Contains("不自动执行"));
                Assert.Equal(1, lA.history[0].sequence);

                Assert.Equal(MissionStatus.Completed, lB.status);
                Assert.Equal(shipB.craftId, lB.craftId);
                Assert.Equal(batch.batchId, lB.batchId);

                // C：暂停、保留、受阻原因、进度、资源与历史完整保留。
                Assert.Equal(MissionStatus.Paused, lC.status);
                Assert.Equal(MissionStatus.Blocked, lC.statusBeforePause);
                Assert.True(lC.retained);
                Assert.Equal(1, lC.blockedCount);
                Assert.Contains("缺少", lC.blockedReason);
                Assert.Contains("通信", lC.blockedReason);
                Assert.Equal("template-capability", lC.lastBlockedCode);
                Assert.Contains("通信", lC.blockedReason);
                Assert.Equal(0, lC.currentActionIndex);
                Assert.Equal(0, lC.completedActionCount);
                Assert.Equal(50, lC.FindResource("fuel")!.amount);
                Assert.Equal(0, lC.FindResource("fuel")!.consumed);
                Assert.Equal(historyC, lC.history.Count);
                Assert.Equal(1, HistoryCount(lC, MissionHistoryKind.ActionBlocked));
                Assert.Equal(1, HistoryCount(lC, MissionHistoryKind.Paused));
                Assert.Equal(1, HistoryCount(lC, MissionHistoryKind.Retained));
                Assert.Equal(batch.batchId, lC.batchId);

                // D/E：替换执行对象后的新船、保留进度与历史（ExecutorReplaced）。
                Assert.Equal(shipE.craftId, lD.craftId);
                Assert.Equal("船E", lD.craftName);
                Assert.Equal(MissionStatus.Completed, lD.status);
                Assert.False(lD.fromBatch);
                Assert.Equal("", lD.batchId);
                Assert.Equal(45, lD.FindResource("fuel")!.amount);
                Assert.Equal(historyD, lD.history.Count);
                Assert.Equal(nextSeqD, lD.nextHistorySequence);
                Assert.Equal(1, HistoryCount(lD, MissionHistoryKind.ExecutorReplaced));
                Assert.Equal(0, HistoryCount(lD, MissionHistoryKind.Unblocked)); // 替换执行对象时已清除阻塞，未走 Unblocked 路径
                Assert.Equal(2, HistoryCount(lD, MissionHistoryKind.ActionCompleted));

                // 读档后继续操作：C 继续 → 补通信 → 推进完成；计数器不撞已有 id。
                Assert.True(loaded.Resume(lC.missionId, tick: 20).success);
                Assert.Equal(MissionStatus.Blocked, lC.status);
                CraftCapabilityService.Grant(shipC, CraftCapabilities.Communication);
                MissionAdvanceResult retry = loaded.Advance(lC.missionId, tick: 21);
                Assert.True(retry.completed, retry.message);
                Assert.Equal(45, lC.FindResource("fuel")!.amount);
                Assert.True(lC.retained);
                Assert.True(lC.history[^1].sequence > historyC);

                MissionCreateResult nextMission = loaded.CreateMission(saved.id, shipF.craftId);
                Assert.True(nextMission.success, nextMission.reason);
                Assert.Single(loaded.Missions, m => m.missionId == nextMission.mission!.missionId);
                string expectedNewId = "mission-" + (5).ToString(); // 原有 4 个实例（mission-1..4），续号不冲突
                Assert.Equal(expectedNewId, nextMission.mission!.missionId);
                MissionBatchResult nextBatch = loaded.CreateBatch(saved.id, new[] { shipF.craftId });
                Assert.True(nextBatch.success, nextBatch.message);
                Assert.Equal("mission-batch-2", nextBatch.batchId);
                MissionTemplate newTemplate = Save(loaded, BuildTemplate("", "读档后新模板", "rt.persist.consume"));
                Assert.StartsWith("mission-template-", newTemplate.id);
                Assert.NotEqual(saved.id, newTemplate.id);
            }
            finally
            {
                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // ── 调试示例预设（StageTwoDebugActionsMissions，lead 接入 DebugTabMenu_PFL）──

        [Fact]
        public void DebugExamplePreset_RegistersIdempotentlyAndDemonstratesS06BatchSemantics()
        {
            using var world = new FakeGame();
            try
            {
                Assert.True(StageTwoDebugActionsMissions.RegisterExampleContent(out string message), message);
                Assert.Contains(StageTwoDebugActionsMissions.ExamplePresetId, message);
                Assert.True(StageTwoDebugActionsMissions.RegisterExampleContent(out string secondMessage), secondMessage); // 幂等
                Assert.NotNull(MissionActionRegistry.Find(StageTwoDebugActionsMissions.ActionPrepareId));
                Assert.NotNull(MissionActionRegistry.Find(StageTwoDebugActionsMissions.ActionExecuteId));
                Assert.NotNull(MissionActionRegistry.Find(StageTwoDebugActionsMissions.ActionReportId));
                Assert.NotNull(MissionActionRegistry.Find(StageTwoDebugActionsMissions.ActionAbortId));
                MissionPreset? preset = MissionPresetRegistry.Find(StageTwoDebugActionsMissions.ExamplePresetId);
                Assert.NotNull(preset);
                Assert.True(preset!.template.isPreset);
                Assert.Equal(3, preset.template.actionIds.Count);
                Assert.Equal(CraftCapabilities.Mobility | CraftCapabilities.Communication, preset.template.requiredCapabilities);
                Assert.Single(preset.template.exceptionActionIds);
                Assert.Single(preset.template.initialResources);
                trackedPresetIds.Add(StageTwoDebugActionsMissions.ExamplePresetId);

                CraftRecord shipA = NewCraft(world, "示例A", CraftCapabilities.Mobility | CraftCapabilities.Communication);
                CraftRecord shipB = NewCraft(world, "示例B", CraftCapabilities.Mobility | CraftCapabilities.Communication);
                CraftRecord shipC = NewCraft(world, "示例C缺通信", CraftCapabilities.Mobility);
                MissionBatchResult batch = world.Manager.CreateBatch(StageTwoDebugActionsMissions.ExamplePresetId, new[] { shipA.craftId, shipB.craftId, shipC.craftId });
                Assert.True(batch.success, batch.message);
                Assert.Equal(3, batch.CreatedCount);
                world.Manager.AdvanceBatch(batch.batchId, tick: 50);
                MissionRecord mA = batch.items[0].mission!;
                MissionRecord mB = batch.items[1].mission!;
                MissionRecord mC = batch.items[2].mission!;
                Assert.Equal(MissionStatus.Completed, mA.status);
                Assert.Equal(MissionStatus.Completed, mB.status);
                Assert.Equal(MissionStatus.Blocked, mC.status);
                Assert.Contains("通信", mC.blockedReason);
                Assert.Equal(8, mA.FindResource("fuel")!.amount); // 执行动作消耗 2 示例燃料
                Assert.Equal(8, mB.FindResource("fuel")!.amount);
                Assert.Equal(10, mC.FindResource("fuel")!.amount);
                CraftCapabilityService.Grant(shipC, CraftCapabilities.Communication);
                Assert.True(world.Manager.Advance(mC.missionId, tick: 51).completed);
                Assert.Equal(8, mC.FindResource("fuel")!.amount);
            }
            finally
            {
                StageTwoDebugActionsMissions.UnregisterExampleContent();
            }
            // 注销后示例动作/预设消失（不残留为全局玩法内容）。
            Assert.Null(MissionPresetRegistry.Find(StageTwoDebugActionsMissions.ExamplePresetId));
            Assert.Null(MissionActionRegistry.Find(StageTwoDebugActionsMissions.ActionPrepareId));
            Assert.NotNull(MissionTriggerRegistry.Find("manual")); // 内置 manual 不随示例内容注销（Dispose 还会 ResetToDefaults）
        }

        // ── 显式推进与协同占位（不自创全局限制/不自动调度）────────────────

        [Fact]
        public void ExplicitAdvancePolicy_NoAutoSchedulingAndCoordinationIsExplicitlyUnavailable()
        {
            using var world = new FakeGame();
            AddAction("rt.policy.noop", label: "策略测试动作");
            MissionTemplate saved = Save(world.Manager, BuildTemplate("rt.tpl.policy", "策略测试", "rt.policy.noop"));
            CraftRecord craft = NewCraft(world, "策略船", CraftCapabilities.Mobility);
            MissionCreateResult created = world.Manager.CreateMission(saved.id, craft.craftId);
            Assert.True(created.success, created.reason);
            MissionRecord mission = created.mission!;

            // 只创建不推进：实例保持 Pending（框架不自动调度/不自动推进）。
            Assert.Equal(MissionStatus.Pending, mission.status);
            Assert.Equal(0, mission.completedActionCount);
            Assert.False(MissionManager.BatchCoordinationAvailable);
            Assert.Contains("留待另议", MissionManager.DescribeCoordinationUnavailable());
            Assert.Contains("不自动调度", MissionManager.DescribeCoordinationUnavailable());
            Assert.Contains("互不等待", MissionManager.DescribeCoordinationUnavailable());

            // 显式推进一次才推进；最大动作数可限制。
            MissionAdvanceResult r = world.Manager.Advance(mission.missionId, tick: 1, maxActions: 1);
            Assert.True(r.completed, r.message);
            Assert.Equal(MissionStatus.Completed, mission.status);

            // 多个任务绑定同一艘船不会被框架发明成“全局排队/互斥”限制（并行/排队/中断优先级留待另议）。
            MissionCreateResult second = world.Manager.CreateMission(saved.id, craft.craftId);
            Assert.True(second.success, second.reason);
            Assert.Equal(2, world.Manager.GetByCraft(craft.craftId).Count);
            Assert.False(world.Manager.Advance(second.mission!.missionId, tick: 2).failed);
            // 未知任务 id 给出明确原因而非抛异常。
            MissionAdvanceResult unknown = world.Manager.Advance("mission-does-not-exist", tick: 3);
            Assert.False(unknown.advanced);
            Assert.Contains("未找到任务", unknown.message);
            Assert.False(world.Manager.Pause("mission-does-not-exist").success);
            Assert.False(world.Manager.ReplaceExecutor("mission-does-not-exist", craft.craftId).success);
        }
    }
}
