using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 阶段二统一管理运行时（FakeGame）：统一快照/查询/追溯、贡献者章节/指标/指令/事件/内容、
    /// 贡献者异常隔离并记异常、内置指令复用 CraftControlService/CraftPresenceService 的判权与操作、事件持久化。
    /// 真实地图/PFView/真实任务模块联动与存读档整体验收为游戏内 UNCHECKED。
    /// </summary>
    public sealed class ProgramManagementTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftControlService Control;
            public readonly CraftPresenceService Presence;
            public readonly CraftDesignStore Designs;
            public readonly ProgramManagementService Management;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Control = new CraftControlService(Game);
                Presence = new CraftPresenceService(Game);
                Designs = new CraftDesignStore(Game);
                Management = new ProgramManagementService(Game);
                Game.components = new List<GameComponent> { Registry, Control, Presence, Designs, Management };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class GoodContributor : IProgramManagementContributor
        {
            public string Id { get; set; } = "test.missions";
            public string Label => "测试任务贡献者";
            public int craftId = -1;
            public int executeCalls;
            public bool throwOnExecute;
            public int contributeCalls;

            public ProgramManagementContribution Contribute(ProgramManagementContext context)
            {
                contributeCalls++;
                var contribution = new ProgramManagementContribution();
                var missions = new ProgramManagementSection { id = ProgramManagementSections.Missions, title = "任务" };
                var mission = new ProgramManagementItem
                {
                    id = "mission:m1", kind = "mission", label = "补给任务", summary = "等待补给", status = "受阻",
                    craftId = craftId, facilityId = 77, blocked = true, blockedReason = "缺少燃料", problem = true
                };
                mission.relatedIds.Add("facility:77");
                mission.metrics.Add(ProgramMetric.Of("fuel", "需求燃料", 100, "kg"));
                missions.items.Add(mission);
                contribution.sections.Add(missions);

                var facilitySection = new ProgramManagementSection { id = ProgramManagementSections.Facilities };
                facilitySection.items.Add(new ProgramManagementItem
                {
                    id = "facility:77", kind = "facility", label = "测试发射台", status = "运行中", facilityId = 77
                });
                contribution.sections.Add(facilitySection);

                var research = new ProgramManagementSection { id = "research", title = "研究", description = "子模组独立内容" };
                research.items.Add(new ProgramManagementItem { id = "research:1", kind = "research", label = "研究项目", summary = "独立管理内容" });
                contribution.sections.Add(research);

                contribution.metrics.Add(ProgramMetric.Of("missions", "贡献任务数", 1));
                contribution.metrics.Add(ProgramMetric.Of("researchPoints", "研究点", 42, "点"));

                contribution.commands.Add(new ProgramManagementCommand
                {
                    id = "mission.launch", label = "下达任务", description = "测试贡献者指令",
                    targetId = "mission:m1", craftId = craftId, available = true
                });

                contribution.events.Add(ProgramManagementEvent.History("mission-updated", "任务进度更新", craftId, "测试事件"));
                contribution.content.Add(new ProgramManagementContent { id = "research-note", title = "研究说明", body = "子模组独立管理内容。" });
                return contribution;
            }

            public ProgramManagementCommandResult Execute(ProgramManagementCommand command)
            {
                executeCalls++;
                if (throwOnExecute) throw new InvalidOperationException("contributor execute boom");
                return ProgramManagementCommandResult.Ok(command.id, command.targetId, "贡献者执行成功：" + command.id);
            }
        }

        private sealed class BadContributor : IProgramManagementContributor
        {
            public string Id => "test.bad";
            public string Label => "故障贡献者";
            public bool throwError = true;
            public int calls;
            public ProgramManagementContribution Contribute(ProgramManagementContext context)
            {
                calls++;
                if (throwError) throw new InvalidOperationException("contributor boom");
                return new ProgramManagementContribution();
            }
        }

        private sealed class NullContributor : IProgramManagementContributor
        {
            public string Id => "test.null";
            public string Label => "空贡献者";
            public ProgramManagementContribution Contribute(ProgramManagementContext context) => null!;
        }

        private sealed class EmptyContributor : IProgramManagementContributor
        {
            public string Id => "test.empty";
            public string Label => "空内容贡献者";
            public ProgramManagementContribution Contribute(ProgramManagementContext context) => new();
        }

        private sealed class MergeContributor : IProgramManagementContributor
        {
            public string Id => "test.merge";
            public string Label => "合并/重复测试";
            public int craftId;
            public ProgramManagementContribution Contribute(ProgramManagementContext context)
            {
                var contribution = new ProgramManagementContribution();
                var craftSection = new ProgramManagementSection { id = ProgramManagementSections.Craft, description = "贡献者合并到内置章节" };
                craftSection.items.Add(new ProgramManagementItem { id = "craft:" + craftId, kind = "craft", label = "重复 id" });
                craftSection.items.Add(new ProgramManagementItem { id = "", kind = "custom", label = "自动补 id" });
                craftSection.items.Add(null!);
                contribution.sections.Add(craftSection);
                contribution.metrics.Add(ProgramMetric.Of("x", "指标X", 1));
                contribution.metrics.Add(ProgramMetric.Of("x", "指标X2", 2));
                contribution.metrics.Add(ProgramMetric.Of("", "无名指标", 3));
                return contribution;
            }
        }

        private static CraftRecord MakeCraft(FakeGame world, string name, CraftCapabilities caps, int mapId = -1)
        {
            CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.Ship, name, factionId: 0);
            craft.capabilities = caps;
            craft.state = CraftState.Ready;
            craft.mapId = mapId;
            return craft;
        }

        private static void Cleanup()
        {
            ProgramManagementContributorRegistry.Clear();
            CraftControlPolicyRegistry.Clear();
            CraftPresencePolicyRegistry.Clear();
            CraftCapabilityService.ClearProviders();
        }

        [Fact]
        public void SnapshotIncludesBuiltInSectionsCraftRefsCapabilitiesContactPresenceAndCommands()
        {
            Cleanup();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "管理测试船",
                CraftCapabilities.Mobility | CraftCapabilities.Crew | CraftCapabilities.Communication | CraftCapabilities.RemoteControl);
            world.Control.MarkLost(ship.craftId, "管理测试失联");
            world.Presence.SetCategory(ship.craftId, CraftPresenceCategories.AbandonedSatellite, new[] { "managed-test" });
            world.Presence.SetManaged(ship.craftId, false);
            world.Presence.SetRecoverable(ship.craftId, true, "有回收价值");
            CraftDesign design = world.Designs.CreateDraft(CraftKind.Ship, "管理测试设计", 10, 12, true);
            design.parts.Add(new PartPlacement { instanceId = "p1", defName = "PF_TestPart" });
            world.Designs.SaveDraft(design);

            ProgramManagementSnapshot snapshot = world.Management.BuildSnapshot();
            foreach (string sectionId in ProgramManagementSections.BuiltInOrder)
                Assert.NotNull(snapshot.FindSection(sectionId));
            Assert.Contains(snapshot.notes, n => n.Contains("任务章节"));
            Assert.Contains(snapshot.notes, n => n.Contains("维修回收章节"));

            ProgramManagementCraftRef craftRef = Assert.Single(snapshot.crafts);
            Assert.Equal(ship.craftId, craftRef.craftId);
            Assert.Equal("管理测试船", craftRef.name);
            Assert.Equal(CraftContactState.Lost, craftRef.contact);
            Assert.False(craftRef.managed);
            Assert.True(craftRef.recoverable);
            Assert.True(craftRef.trackable);
            Assert.Equal(CraftPresenceCategories.AbandonedSatellite, craftRef.category);
            Assert.True((craftRef.capabilities & CraftCapabilities.Mobility) != 0);
            Assert.Contains("机动", craftRef.capabilityDescription);

            ProgramManagementItem? item = snapshot.FindItem("craft:" + ship.craftId);
            Assert.NotNull(item);
            Assert.Equal("craft", item!.kind);
            Assert.True(item.problem); // 失联需要关注
            Assert.False(item.blocked);
            Assert.Contains("失联", item.Field("contact"));
            Assert.Equal("否", item.Field("managed"));
            Assert.Equal("是", item.Field("recoverable"));
            Assert.Equal("是", item.Field("preserved")); // 可回收 → 保留
            Assert.Contains("失联", item.tags);
            Assert.Contains("可回收", item.tags);
            Assert.Contains(item.commands, c => c.id == ProgramManagementCommands.SetInContact && c.available);
            Assert.Contains(item.commands, c => c.id == ProgramManagementCommands.SetLost && !c.available && c.reason.Contains("失联"));
            Assert.Contains(item.commands, c => c.id == ProgramManagementCommands.SetManagedOn && c.available);
            Assert.Contains(item.commands, c => c.id == ProgramManagementCommands.SetManagedOff && !c.available);
            ProgramManagementCommand checkRemote = item.commands.First(c => c.id == ProgramManagementCommands.CheckRemote);
            Assert.False(checkRemote.available);
            Assert.Contains("失联", checkRemote.reason);
            Assert.Equal("builtin", checkRemote.contributorId);

            ProgramManagementItem? designItem = snapshot.FindItem("design:" + design.designId);
            Assert.NotNull(designItem);
            Assert.Equal("design", designItem!.kind);
            Assert.Equal("是", designItem.Field("hasMap"));
            Assert.Equal("1", designItem.Field("parts"));

            Assert.Equal(1.0, snapshot.FindMetric("crafts")!.value);
            Assert.Equal(1.0, snapshot.FindMetric("designs")!.value);
            Assert.Equal(1.0, snapshot.FindMetric("contactLost")!.value);
            Assert.Equal(1.0, snapshot.FindMetric("unmanaged")!.value);
            Assert.Equal(1.0, snapshot.FindMetric("trackable")!.value);
            Assert.Contains(snapshot.History, e => e.source == "control" && e.message.Contains("联系状态"));
            Assert.Contains(snapshot.History, e => e.source == "presence");
            Assert.Empty(snapshot.Anomalies);

            Assert.Single(snapshot.Query(new ProgramManagementQuery { sectionId = ProgramManagementSections.Craft }));
            Assert.Contains(snapshot.Query(new ProgramManagementQuery { text = "废弃卫星" }), i => i.id == "craft:" + ship.craftId);
            Assert.Contains(snapshot.Query(new ProgramManagementQuery { text = "管理测试设计" }), i => i.kind == "design");
            Assert.Contains(snapshot.Query(new ProgramManagementQuery { craftId = ship.craftId }), i => i.id == "craft:" + ship.craftId);
        }

        [Fact]
        public void BuiltInCommandsReuseControlAndPresenceServices_WithConsistentAvailability()
        {
            Cleanup();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "指令测试船", CraftCapabilities.Communication | CraftCapabilities.RemoteControl);
            string craftItemId = "craft:" + ship.craftId;

            // 初始 Unknown：远程权限检查不可用，原因来自 CraftControlService 的同一判权。
            ProgramManagementCommand check = world.Management.ListCommands().First(c => c.id == ProgramManagementCommands.CheckRemote && c.craftId == ship.craftId);
            Assert.False(check.available);
            Assert.Contains("未知", check.reason);
            Assert.False(world.Control.CanIssueRemote(ship.craftId, out string controlReason));
            Assert.Equal(controlReason, check.reason);
            ProgramManagementCommandResult denied = world.Management.ExecuteCommand(check.id, check.targetId, ship.craftId);
            Assert.False(denied.success);
            Assert.Equal("command-unavailable", denied.code);
            Assert.Contains("当前不可用", denied.message);

            // 设置 InContact：内置指令走 CraftControlService；之后检查可用且执行成功。
            ProgramManagementCommandResult setInContact = world.Management.ExecuteCommand(ProgramManagementCommands.SetInContact, craftItemId, ship.craftId);
            Assert.True(setInContact.success, setInContact.message);
            Assert.Equal(CraftContactState.InContact, world.Control.GetContactState(ship.craftId));
            Assert.True(world.Control.CanIssueRemote(ship.craftId));
            check = world.Management.ListCommands().First(c => c.id == ProgramManagementCommands.CheckRemote && c.craftId == ship.craftId);
            Assert.True(check.available);
            ProgramManagementCommandResult allowed = world.Management.ExecuteCommand(check.id, check.targetId, ship.craftId);
            Assert.True(allowed.success, allowed.message);
            Assert.Equal("remote-allowed", allowed.code);

            // 子模组限制遥控：控制服务判权与指令可用性同时变化（不复制规则）。
            var restrict = new RestrictRemotePolicy();
            CraftControlPolicyRegistry.Register(restrict);
            try
            {
                Assert.False(world.Control.CanIssueRemote(ship.craftId, out string restrictedReason));
                check = world.Management.ListCommands().First(c => c.id == ProgramManagementCommands.CheckRemote && c.craftId == ship.craftId);
                Assert.False(check.available);
                Assert.Contains("子模组限制远程遥控", check.reason);
                Assert.Equal(restrictedReason, check.reason);
                ProgramManagementCommandResult rejected = world.Management.ExecuteCommand(check.id, check.targetId, ship.craftId);
                Assert.False(rejected.success);
                Assert.Equal("command-unavailable", rejected.code);
                Assert.Contains("子模组限制远程遥控", rejected.message);
            }
            finally
            {
                CraftControlPolicyRegistry.Clear();
            }

            // 停止日常管理：只改 managed，不清理；恢复同理。
            ProgramManagementCommandResult off = world.Management.ExecuteCommand(ProgramManagementCommands.SetManagedOff, craftItemId, ship.craftId);
            Assert.True(off.success, off.message);
            Assert.False(world.Presence.GetRecord(ship.craftId)!.managed);
            Assert.NotNull(world.Registry.Get(ship.craftId));
            Assert.Equal(CraftPresenceState.Present, world.Presence.GetRecord(ship.craftId)!.state);
            ProgramManagementCommandResult offAgain = world.Management.ExecuteCommand(ProgramManagementCommands.SetManagedOff, craftItemId, ship.craftId);
            Assert.False(offAgain.success);
            Assert.Equal("command-unavailable", offAgain.code);
            ProgramManagementCommandResult on = world.Management.ExecuteCommand(ProgramManagementCommands.SetManagedOn, craftItemId, ship.craftId);
            Assert.True(on.success, on.message);
            Assert.True(world.Presence.GetRecord(ship.craftId)!.managed);

            // 存在策略：明确 eligible + 策略许可 → 统一管理指令清理；无策略不清理。
            CraftRecord fairing = MakeCraft(world, "指令整流罩", CraftCapabilities.None);
            world.Presence.SetCategory(fairing.craftId, CraftPresenceCategories.Fairing);
            world.Presence.SetCleanupEligible(fairing.craftId, true, "统一管理测试");
            ProgramManagementCommandResult noPolicy = world.Management.ExecuteCommand(ProgramManagementCommands.ApplyPresenceAll);
            Assert.True(noPolicy.success, noPolicy.message);
            Assert.NotNull(world.Registry.Get(fairing.craftId)); // 无策略：不清理

            CraftPresenceCategoryPolicy fairingPolicy = CraftPresenceSamplePolicies.Fairing();
            CraftPresencePolicyRegistry.Register(fairingPolicy);
            try
            {
                ProgramManagementCommandResult applied = world.Management.ExecuteCommand(ProgramManagementCommands.ApplyPresenceCleanup);
                Assert.True(applied.success, applied.message);
                Assert.Contains("清理 1", applied.message);
                Assert.Null(world.Registry.Get(fairing.craftId));
                Assert.Equal(CraftPresenceState.Cleaned, world.Presence.GetRecord(fairing.craftId)!.state);
                Assert.NotNull(world.Registry.Get(ship.craftId)); // 普通船未受影响
            }
            finally
            {
                CraftPresencePolicyRegistry.Clear();
            }

            // 未知指令/未知目标：失败且可读，不伪报成功。
            ProgramManagementCommandResult unknown = world.Management.ExecuteCommand("does.not.exist", craftItemId, ship.craftId);
            Assert.False(unknown.success);
            Assert.Equal("command-not-found", unknown.code);
            ProgramManagementCommandResult noTarget = world.Management.ExecuteCommand(ProgramManagementCommands.CheckRemote, "craft:9999", 9999);
            Assert.False(noTarget.success);
            Assert.Equal("command-not-found", noTarget.code);
            Assert.Contains(world.Management.PersistedEvents, e => e.kind == "command" && e.craftId == ship.craftId);
            Assert.Contains(world.Management.PersistedEvents, e => e.kind == "command-failed");
        }

        private sealed class RestrictRemotePolicy : ICraftControlPolicy
        {
            public string Id => "test.restrict-remote";
            public string Label => "测试限制遥控";
            public CraftControlPolicyDecision Evaluate(CraftControlRequest request)
                => request != null && request.aspect == CraftControlAspects.RemoteCommand
                    ? CraftControlPolicyDecision.Deny("restricted", "子模组限制远程遥控（统一管理测试）。")
                    : CraftControlPolicyDecision.Allow();
        }

        [Fact]
        public void ContributorsAddSectionsMetricsCommandsEventsContent_AndTraceFindsMissionFacilityBlockedReason()
        {
            Cleanup();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "任务关联船", CraftCapabilities.Communication | CraftCapabilities.RemoteControl);
            world.Control.MarkInContact(ship.craftId);
            var good = new GoodContributor { craftId = ship.craftId };
            Assert.True(ProgramManagementContributorRegistry.Register(good));
            try
            {
                ProgramManagementSnapshot snapshot = world.Management.BuildSnapshot();
                Assert.Contains("test.missions", snapshot.contributorIds);
                Assert.Empty(snapshot.failedContributorIds);

                ProgramManagementItem? mission = snapshot.FindItem("mission:m1");
                Assert.NotNull(mission);
                Assert.Equal(ProgramManagementSections.Missions, mission!.sectionId);
                Assert.Equal("test.missions", mission.source);
                Assert.Equal(ship.craftId, mission.craftId);
                Assert.Equal(77, mission.facilityId);
                Assert.True(mission.blocked);
                Assert.Equal("缺少燃料", mission.blockedReason);

                // 设施：贡献者条目与内置设施章节合并（同一 section id）。
                Assert.Contains(snapshot.FindSection(ProgramManagementSections.Facilities)!.items, i => i.id == "facility:77");
                ProgramManagementSection research = snapshot.FindSection("research")!;
                Assert.Equal("子模组独立内容", research.description);
                Assert.Contains(research.items, i => i.id == "research:1");
                Assert.Contains(snapshot.content, c => c.title == "研究说明" && c.source == "test.missions");

                // 指标：内置优先；贡献者同名指标按贡献者命名空间改名；无冲突指标保留。
                Assert.Equal(1.0, snapshot.FindMetric("missions")!.value);
                Assert.Equal(1.0, snapshot.FindMetric("test.missions.missions")!.value);
                Assert.Equal(42.0, snapshot.FindMetric("researchPoints")!.value);
                Assert.Equal("test.missions", snapshot.FindMetric("researchPoints")!.source);

                // 指令：贡献者指令带 contributorId、挂到目标条目、可执行并记历史。
                ProgramManagementCommand? command = snapshot.commands.FirstOrDefault(c => c.id == "mission.launch");
                Assert.NotNull(command);
                Assert.Equal("test.missions", command!.contributorId);
                Assert.True(command.available);
                Assert.Equal("mission:m1", command.targetId);
                Assert.Contains(mission.commands, c => c.id == "mission.launch");

                // 追溯：任务 → 航天器/设施/受阻原因；事件进入历史。
                ProgramManagementTrace trace = snapshot.Trace(ship.craftId);
                Assert.True(trace.craftExists);
                Assert.Contains(trace.relatedItems, i => i.id == "craft:" + ship.craftId);
                Assert.Contains(trace.relatedItems, i => i.id == "mission:m1");
                Assert.Contains(trace.relatedItems, i => i.id == "facility:77");
                Assert.Contains(77, trace.relatedFacilityIds);
                Assert.Contains(trace.blockedReasons, r => r.Contains("mission:m1") && r.Contains("缺少燃料"));
                Assert.True(trace.history.Any(e => e.kind == "mission-updated" && e.source == "test.missions"),
                    "history sources: " + string.Join("|", trace.history.Select(e => e.kind + ":" + e.source)));
                Assert.Contains(trace.commands, c => c.id == "mission.launch");
                Assert.Contains("受阻", trace.Describe());
                Assert.Contains(snapshot.History, e => e.kind == "mission-updated" && e.craftId == ship.craftId);

                // 查询：按种类/关键词/受阻/来源/航天器。
                Assert.Single(world.Management.Query(new ProgramManagementQuery { kind = "mission" }));
                Assert.Single(world.Management.Query(new ProgramManagementQuery { text = "缺少燃料" }));
                Assert.Contains(world.Management.Query(new ProgramManagementQuery { onlyBlocked = true }), i => i.id == "mission:m1");
                Assert.Single(world.Management.Query(new ProgramManagementQuery { source = "test.missions" }).Where(i => i.id == "mission:m1"));
                Assert.Contains(world.Management.Query(new ProgramManagementQuery { craftId = ship.craftId }), i => i.id == "mission:m1");
                Assert.Contains(world.Management.Query(new ProgramManagementQuery { facilityId = 77 }), i => i.id == "mission:m1");

                // 执行贡献者指令：成功并写入历史。
                ProgramManagementCommandResult result = world.Management.ExecuteCommand("mission.launch", "mission:m1", ship.craftId);
                Assert.True(result.success, result.message);
                Assert.Equal(1, good.executeCalls);
                Assert.Equal("mission.launch", result.commandId);
                Assert.Equal("mission:m1", result.targetId);
                Assert.Contains(world.Management.PersistedEvents, e => e.kind == "command" && e.message.Contains("mission.launch"));

                // 贡献者执行异常：隔离 + 记异常 + 返回失败。
                good.throwOnExecute = true;
                ProgramManagementCommandResult boom = world.Management.ExecuteCommand("mission.launch", "mission:m1", ship.craftId);
                Assert.False(boom.success);
                Assert.Equal("contributor-exception", boom.code);
                Assert.Contains("contributor execute boom", boom.message);
                ProgramManagementEvent? anomaly = world.Management.PersistedEvents.LastOrDefault(e => e.kind == "contributor-command-failure");
                Assert.NotNull(anomaly);
                Assert.True(anomaly!.anomaly);
                Assert.Equal("test.missions", anomaly.source);
                Assert.Equal(ship.craftId, anomaly.craftId);
                good.throwOnExecute = false;

                // 注销贡献者后：其指令/章节消失，指令不可用。
                Assert.True(ProgramManagementContributorRegistry.Unregister("test.missions"));
                ProgramManagementSnapshot after = world.Management.BuildSnapshot();
                Assert.DoesNotContain("test.missions", after.contributorIds);
                Assert.Null(after.FindItem("mission:m1"));
                Assert.DoesNotContain(after.commands, c => c.id == "mission.launch");
                ProgramManagementCommandResult gone = world.Management.ExecuteCommand("mission.launch", "mission:m1", ship.craftId);
                Assert.False(gone.success);
                Assert.Equal("command-not-found", gone.code);
            }
            finally
            {
                Cleanup();
            }
        }

        [Fact]
        public void ContributorFaultIsIsolatedAndRecordedAsAnomaly_RepeatedBuildsDoNotSpam()
        {
            Cleanup();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "故障隔离测试船", CraftCapabilities.Communication);
            var good = new GoodContributor { craftId = ship.craftId };
            var bad = new BadContributor();
            var empty = new EmptyContributor();
            var nullContributor = new NullContributor();
            Assert.True(ProgramManagementContributorRegistry.Register(good));
            Assert.True(ProgramManagementContributorRegistry.Register(bad));
            Assert.True(ProgramManagementContributorRegistry.Register(empty));
            Assert.True(ProgramManagementContributorRegistry.Register(nullContributor));
            Assert.False(ProgramManagementContributorRegistry.Register(bad)); // 重复实例/同 id
            Assert.False(ProgramManagementContributorRegistry.Register(new BadContributor())); // 同 id 不可重复
            Assert.Same(bad, ProgramManagementContributorRegistry.Find("test.bad"));
            try
            {
                ProgramManagementSnapshot first = world.Management.BuildSnapshot();
                Assert.Contains("test.bad", first.failedContributorIds);
                Assert.DoesNotContain("test.missions", first.failedContributorIds);
                Assert.Contains(first.notes, n => n.Contains("contributor boom") && n.Contains("test.bad"));
                Assert.Contains(first.notes, n => n.Contains("test.null") && n.Contains("未返回内容"));
                // 故障贡献者不影响正常贡献者。
                Assert.Contains("test.missions", first.contributorIds);
                Assert.NotNull(first.FindItem("mission:m1"));
                Assert.Contains("test.empty", first.contributorIds);
                ProgramManagementEvent? anomaly = first.Anomalies.FirstOrDefault(e => e.kind == "contributor-failure" && e.source == "test.bad");
                Assert.NotNull(anomaly);
                Assert.True(anomaly!.anomaly);
                Assert.Contains("已隔离", anomaly.message);
                Assert.Contains(first.History, e => e.kind == "contributor-failure");
                int failureEvents = world.Management.PersistedEvents.Count(e => e.kind == "contributor-failure");
                Assert.Equal(1, failureEvents);

                // 重复构建：失败仍隔离，但不重复写异常事件；已持久化的异常仍在快照中。
                ProgramManagementSnapshot second = world.Management.BuildSnapshot();
                Assert.Contains("test.bad", second.failedContributorIds);
                Assert.Contains(second.Anomalies, e => e.kind == "contributor-failure" && e.source == "test.bad");
                Assert.Equal(1, world.Management.PersistedEvents.Count(e => e.kind == "contributor-failure"));
                Assert.Contains(world.Management.PersistedEvents, e => e.kind == "contributor-failure");

                // 故障恢复（不再抛异常）：记录一次恢复历史，不再列失败；后续构建不重复记恢复。
                bad.throwError = false;
                ProgramManagementSnapshot third = world.Management.BuildSnapshot();
                Assert.Empty(third.failedContributorIds);
                Assert.DoesNotContain(third.notes, n => n.Contains("contributor boom"));
                Assert.Contains(world.Management.PersistedEvents, e => e.kind == "contributor-recovered" && e.source == "test.bad");
                Assert.Single(world.Management.PersistedEvents.Where(e => e.kind == "contributor-recovered"));
                world.Management.BuildSnapshot();
                Assert.Single(world.Management.PersistedEvents.Where(e => e.kind == "contributor-recovered"));

                // 注册表注销同样生效（按 id 与按实例）。
                Assert.True(ProgramManagementContributorRegistry.Unregister(bad));
                Assert.Null(ProgramManagementContributorRegistry.Find("test.bad"));
                Assert.True(ProgramManagementContributorRegistry.Unregister(empty));
                Assert.True(ProgramManagementContributorRegistry.Unregister(nullContributor));
            }
            finally
            {
                Cleanup();
            }
            Assert.Empty(ProgramManagementContributorRegistry.Contributors);
        }

        [Fact]
        public void ContributorSectionsMergeItemsDedupeAndMetricsNamespaceSafely()
        {
            Cleanup();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "合并测试船", CraftCapabilities.Communication);
            var merge = new MergeContributor { craftId = ship.craftId };
            Assert.True(ProgramManagementContributorRegistry.Register(merge));
            try
            {
                ProgramManagementSnapshot snapshot = world.Management.BuildSnapshot();
                ProgramManagementSection craftSection = snapshot.FindSection(ProgramManagementSections.Craft)!;
                // 内置条目保留，重复 id 的贡献条目被跳过并说明；空 id 自动补齐。
                Assert.Single(craftSection.items.Where(i => i.id == "craft:" + ship.craftId));
                Assert.Contains(snapshot.notes, n => n.Contains("重复") && n.Contains("craft:" + ship.craftId));
                Assert.Contains(craftSection.items, i => i.label == "自动补 id" && i.id.StartsWith("contrib:test.merge:"));
                Assert.Equal("贡献者合并到内置章节", craftSection.description);
                // 指标冲突改名：两个同名 x（第一个占用 x，第二个改名 test.merge.x）；无 key 的自动命名。
                Assert.Equal(1.0, snapshot.FindMetric("x")!.value);
                Assert.Equal(2.0, snapshot.FindMetric("test.merge.x")!.value);
                Assert.NotNull(snapshot.FindMetric("contributor.test.merge.2"));
                Assert.Contains(snapshot.metrics, m => m.label == "无名指标" && m.source == "test.merge");
                // 自定义章节排在内置章节之后。
                int historyIndex = snapshot.sections.FindIndex(s => s.id == ProgramManagementSections.History);
                Assert.All(snapshot.sections.Skip(historyIndex + 1), s => Assert.False(ProgramManagementSections.IsBuiltIn(s.id)));
            }
            finally
            {
                Cleanup();
            }
        }

        [Fact]
        public void EventsAndAnomaliesPersistAcrossScribeRoundTrip_AndTraceUsesLoadedEvents()
        {
            Cleanup();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "持久化船", CraftCapabilities.Communication);
            world.Management.RecordHistory("note", "历史记录", ship.craftId, "历史细节");
            ProgramManagementEvent anomaly = world.Management.RecordAnomaly("fault", "异常记录", ship.craftId, "异常细节", "test-source");
            Assert.True(anomaly.sequence >= 2);
            int count = world.Management.PersistedEvents.Count;
            int maxSequence = world.Management.PersistedEvents.Max(e => e.sequence);

            string path = Path.Combine(Path.GetTempPath(), "pfl-management-" + Guid.NewGuid().ToString("N") + ".rws");
            try
            {
                Scribe.saver.InitSaving(path, "programManagement");
                world.Management.ExposeData();
                Scribe.saver.FinalizeSaving();
                Assert.True(File.Exists(path));

                var loaded = new ProgramManagementService(world.Game);
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.Equal(count, loaded.PersistedEvents.Count);
                ProgramManagementEvent? loadedAnomaly = loaded.PersistedEvents.FirstOrDefault(e => e.kind == "fault");
                Assert.NotNull(loadedAnomaly);
                Assert.True(loadedAnomaly!.anomaly);
                Assert.Equal("异常记录", loadedAnomaly.message);
                Assert.Equal("异常细节", loadedAnomaly.detail);
                Assert.Equal("test-source", loadedAnomaly.source);
                Assert.Equal(ship.craftId, loadedAnomaly.craftId);
                Assert.NotNull(loaded.PersistedEvents.FirstOrDefault(e => e.kind == "note" && !e.anomaly));

                // 读档后新事件序号继续递增（不回绕/不撞号）。
                ProgramManagementEvent next = loaded.RecordHistory("after-load", "读档后事件", ship.craftId);
                Assert.True(next.sequence > maxSequence);

                // 快照追溯使用读档事件。
                ProgramManagementTrace trace = loaded.BuildSnapshot().Trace(ship.craftId);
                Assert.Contains(trace.anomalies, e => e.kind == "fault");
                Assert.Contains(trace.history, e => e.kind == "note");
                Assert.Contains(trace.history, e => e.kind == "after-load");
                Assert.Contains("异常 1", trace.Describe());
            }
            finally
            {
                Scribe.ForceStop();
                if (File.Exists(path)) File.Delete(path);
                Cleanup();
            }
        }
    }
}