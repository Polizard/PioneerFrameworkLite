using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>阶段二统一管理纯核：查询过滤、快照排序、航天器追溯、事件→条目。</summary>
    public sealed class ProgramManagementCoreTests
    {
        private static ProgramManagementItem Item(string id, string section, string kind, int craftId = -1,
            string label = "", string summary = "", bool blocked = false, string blockedReason = "",
            bool problem = false, int facilityId = -1, string source = "builtin")
        {
            return new ProgramManagementItem
            {
                id = id, sectionId = section, kind = kind, label = label, summary = summary, status = "",
                blocked = blocked, blockedReason = blockedReason, problem = problem, craftId = craftId,
                facilityId = facilityId, source = source
            };
        }

        private static ProgramManagementSnapshot MakeSnapshot()
        {
            var snapshot = new ProgramManagementSnapshot { tick = 100 };
            snapshot.crafts.Add(new ProgramManagementCraftRef
            {
                craftId = 5, name = "载人船", kind = CraftKind.Ship, state = CraftState.Ready, mapId = 7,
                designId = "d1", capabilities = CraftCapabilities.Crew | CraftCapabilities.Communication,
                capabilityDescription = "载人、通信", contact = CraftContactState.Lost, trackable = true
            });
            snapshot.crafts.Add(new ProgramManagementCraftRef
            {
                craftId = 6, name = "无人卫星", kind = CraftKind.Ship, state = CraftState.Ready, mapId = -1,
                contact = CraftContactState.Lost, trackable = true
            });

            var craftSection = new ProgramManagementSection { id = ProgramManagementSections.Craft, title = "航天器资产" };
            ProgramManagementItem ship = Item("craft:5", ProgramManagementSections.Craft, "craft", 5, "载人船", "失联 · 本地可控");
            ProgramManagementItem sat = Item("craft:6", ProgramManagementSections.Craft, "craft", 6, "无人卫星", "失联");
            sat.tags.Add("loss-prone");
            sat.SetField("contact", "Lost");
            craftSection.items.Add(ship);
            craftSection.items.Add(sat);

            var designSection = new ProgramManagementSection { id = ProgramManagementSections.Designs, title = "设计方案" };
            designSection.items.Add(Item("design:d1", ProgramManagementSections.Designs, "design", -1, "设计1"));

            var missionSection = new ProgramManagementSection { id = ProgramManagementSections.Missions, title = "任务" };
            ProgramManagementItem mission1 = Item("mission:1", ProgramManagementSections.Missions, "mission", 5,
                "补给任务", "等待燃料", blocked: true, blockedReason: "缺少燃料", problem: true, facilityId: 42, source: "missions");
            mission1.relatedFacilityIds.Add(42);
            mission1.AddRelated("facility:42");
            ProgramManagementItem mission2 = Item("mission:2", ProgramManagementSections.Missions, "mission", 6,
                "巡检任务", "正常", source: "missions");
            missionSection.items.Add(mission1);
            missionSection.items.Add(mission2);

            var facilitySection = new ProgramManagementSection { id = ProgramManagementSections.Facilities, title = "设施" };
            facilitySection.items.Add(Item("facility:42", ProgramManagementSections.Facilities, "facility", -1, "发射台", "运行中", facilityId: 42));

            var anomaliesSection = new ProgramManagementSection { id = ProgramManagementSections.Anomalies, title = "异常" };
            anomaliesSection.items.Add(Item("anomaly:2", ProgramManagementSections.Anomalies, "anomaly", 5,
                "异常：推进器故障", "", blocked: true, blockedReason: "推进器故障", problem: true));
            var historySection = new ProgramManagementSection { id = ProgramManagementSections.History, title = "历史" };
            historySection.items.Add(Item("history:1", ProgramManagementSections.History, "mission-created", 5, "任务创建"));

            snapshot.sections.AddRange(new[] { craftSection, designSection, missionSection, facilitySection, anomaliesSection, historySection });
            snapshot.events.Add(ProgramManagementEvent.History("mission-created", "任务创建", 5));
            snapshot.events[0].sequence = 1;
            snapshot.events.Add(ProgramManagementEvent.Anomaly("thruster-fault", "推进器故障", 5));
            snapshot.events[1].sequence = 2;
            snapshot.events.Add(ProgramManagementEvent.History("mission-created", "卫星任务创建", 6));
            snapshot.events[2].sequence = 3;
            snapshot.commands.Add(new ProgramManagementCommand { id = ProgramManagementCommands.CheckRemote, targetId = "craft:5", craftId = 5, contributorId = "builtin" });
            snapshot.commands.Add(new ProgramManagementCommand { id = ProgramManagementCommands.CheckRemote, targetId = "craft:6", craftId = 6, contributorId = "builtin" });
            snapshot.metrics.Add(ProgramMetric.Of("crafts", "航天器", 2));
            return snapshot;
        }

        [Fact]
        public void QueryCoversAllFiltersComprehensively()
        {
            ProgramManagementSnapshot snapshot = MakeSnapshot();

            // 章节过滤
            List<ProgramManagementItem> missions = snapshot.Query(new ProgramManagementQuery { sectionId = ProgramManagementSections.Missions });
            Assert.Equal(2, missions.Count);
            Assert.All(missions, i => Assert.Equal("mission", i.kind));

            // 种类过滤
            List<ProgramManagementItem> byKind = snapshot.Query(new ProgramManagementQuery { kind = "craft" });
            Assert.Equal(2, byKind.Count);

            // 航天器关联（直接关联）
            List<ProgramManagementItem> byCraft = snapshot.Query(new ProgramManagementQuery { craftId = 5 });
            Assert.Equal(4, byCraft.Count); // craft:5 + mission:1 + anomaly:2 + history:1
            Assert.Contains(byCraft, i => i.id == "craft:5");
            Assert.Contains(byCraft, i => i.id == "mission:1");
            Assert.Contains(byCraft, i => i.id == "history:1");
            Assert.DoesNotContain(byCraft, i => i.id == "mission:2");

            // 设施关联
            List<ProgramManagementItem> byFacility = snapshot.Query(new ProgramManagementQuery { facilityId = 42 });
            Assert.Equal(2, byFacility.Count);
            Assert.Contains(byFacility, i => i.id == "facility:42");
            Assert.Contains(byFacility, i => i.id == "mission:1");

            // 仅受阻 / 仅问题（异常条目默认参与，可关掉）
            List<ProgramManagementItem> blocked = snapshot.Query(new ProgramManagementQuery { onlyBlocked = true });
            Assert.Contains(blocked, i => i.id == "mission:1");
            Assert.Contains(blocked, i => i.id == "anomaly:2");
            List<ProgramManagementItem> blockedNoAnomalies = snapshot.Query(new ProgramManagementQuery { onlyBlocked = true, includeAnomalies = false });
            Assert.Equal(new[] { "mission:1" }, blockedNoAnomalies.Select(i => i.id).ToArray());

            List<ProgramManagementItem> problems = snapshot.Query(new ProgramManagementQuery { onlyProblems = true, includeAnomalies = false });
            Assert.Equal(new[] { "mission:1" }, problems.Select(i => i.id).ToArray());

            // 关键词：受阻原因 / 字段 / 标记
            Assert.Equal(new[] { "mission:1" }, snapshot.Query(new ProgramManagementQuery { text = "缺少燃料" }).Select(i => i.id).ToArray());
            Assert.Contains(snapshot.Query(new ProgramManagementQuery { text = "loss-prone" }), i => i.id == "craft:6");
            Assert.Contains(snapshot.Query(new ProgramManagementQuery { text = "loss" }), i => i.id == "craft:6");
            Assert.Contains(snapshot.Query(new ProgramManagementQuery { text = "lost" }), i => i.id == "craft:6");

            // 来源过滤
            Assert.Equal(2, snapshot.Query(new ProgramManagementQuery { source = "missions" }).Count);
            Assert.Contains(snapshot.Query(new ProgramManagementQuery { sectionId = ProgramManagementSections.Craft, source = "builtin" }), i => i.id == "craft:5");

            // 异常/历史开关：空章节过滤时生效；显式指定 sectionId 时按章节返回
            List<ProgramManagementItem> noHistory = snapshot.Query(new ProgramManagementQuery { includeHistory = false, includeAnomalies = false });
            Assert.DoesNotContain(noHistory, i => i.id == "history:1");
            Assert.DoesNotContain(noHistory, i => i.id == "anomaly:2");
            Assert.Single(snapshot.Query(new ProgramManagementQuery { sectionId = ProgramManagementSections.Anomalies, includeAnomalies = false }));

            Assert.Empty(snapshot.Query(new ProgramManagementQuery { text = "不存在的关键词xyz" }));
        }

        [Fact]
        public void TraceCoversLinkedItemsFacilitiesBlockedReasonsEventsAndCommands()
        {
            ProgramManagementSnapshot snapshot = MakeSnapshot();
            ProgramManagementTrace trace = snapshot.Trace(5);

            Assert.True(trace.craftExists);
            Assert.NotNull(trace.craft);
            Assert.Equal("载人船", trace.craft!.name);
            Assert.Contains(trace.relatedItems, i => i.id == "craft:5");
            Assert.Contains(trace.relatedItems, i => i.id == "mission:1");
            Assert.Contains(trace.relatedItems, i => i.id == "facility:42"); // 由任务引用的设施闭环纳入
            Assert.DoesNotContain(trace.relatedItems, i => i.id == "mission:2");
            Assert.DoesNotContain(trace.relatedItems, i => i.id == "craft:6");
            Assert.Equal(new[] { 42 }, trace.relatedFacilityIds.ToArray());
            Assert.Contains(trace.blockedReasons, r => r.Contains("mission:1") && r.Contains("缺少燃料"));
            Assert.Single(trace.anomalies);
            Assert.Equal(2, trace.anomalies[0].sequence);
            Assert.Equal(new[] { 2, 1 }, trace.history.Select(e => e.sequence).ToArray());
            Assert.Contains(trace.commands, c => c.craftId == 5);
            Assert.DoesNotContain(trace.commands, c => c.craftId == 6);
            Assert.Contains("追溯航天器 #5", trace.Describe());
            Assert.Contains("受阻", trace.Describe());

            // 另一艘船：只看自己的条目/事件。
            ProgramManagementTrace trace6 = snapshot.Trace(6);
            Assert.True(trace6.craftExists);
            Assert.Contains(trace6.relatedItems, i => i.id == "craft:6");
            Assert.Contains(trace6.relatedItems, i => i.id == "mission:2");
            Assert.DoesNotContain(trace6.relatedItems, i => i.id == "mission:1");
            Assert.Empty(trace6.blockedReasons);
            Assert.Empty(trace6.anomalies);
            Assert.Single(trace6.history);
            Assert.Equal(3, trace6.history[0].sequence);
        }

        [Fact]
        public void TraceMissingCraftStillListsReferencingItemsAndExplains()
        {
            ProgramManagementSnapshot snapshot = MakeSnapshot();
            ProgramManagementItem orphan = Item("mission:9", ProgramManagementSections.Missions, "mission", -1, "孤立任务", blocked: true, blockedReason: "航天器不存在");
            orphan.relatedCraftIds.Add(99);
            snapshot.FindSection(ProgramManagementSections.Missions)!.items.Add(orphan);

            ProgramManagementTrace trace = snapshot.Trace(99);
            Assert.False(trace.craftExists);
            Assert.Null(trace.craft);
            Assert.Contains(trace.relatedItems, i => i.id == "mission:9");
            Assert.Contains(trace.blockedReasons, r => r.Contains("航天器不存在"));
            Assert.Contains(trace.notes, n => n.Contains("不在当前快照"));
        }

        [Fact]
        public void EventToItemFlagsUnresolvedAnomaliesAndLinksCraft()
        {
            ProgramManagementEvent anomaly = ProgramManagementEvent.Anomaly("thruster-fault", "推进器故障", 5, "细节");
            anomaly.sequence = 7;
            anomaly.tick = 123;
            ProgramManagementItem item = ProgramManagementRules.EventToItem(anomaly, true);
            Assert.Equal("anomaly:7", item.id);
            Assert.Equal(ProgramManagementSections.Anomalies, item.sectionId);
            Assert.Equal("anomaly", item.kind);
            Assert.True(item.problem);
            Assert.True(item.blocked);
            Assert.Equal("推进器故障", item.blockedReason);
            Assert.Contains("推进器故障", item.label);
            Assert.Contains("craft:5", item.relatedIds);
            Assert.Equal("123", item.Field("tick"));

            anomaly.resolved = true;
            ProgramManagementItem resolved = ProgramManagementRules.EventToItem(anomaly, true);
            Assert.False(resolved.problem);
            Assert.False(resolved.blocked);
            Assert.Equal("已处理", resolved.status);

            ProgramManagementEvent history = ProgramManagementEvent.History("mission-created", "任务创建", 5);
            history.sequence = 8;
            ProgramManagementItem h = ProgramManagementRules.EventToItem(history, false);
            Assert.Equal("history:8", h.id);
            Assert.Equal("mission-created", h.kind);
            Assert.False(h.problem);
            Assert.False(h.blocked);
            Assert.Equal("任务创建", h.label);
        }

        [Fact]
        public void SortSnapshotOrdersSectionsItemsCraftsEventsAndCommands()
        {
            var snapshot = new ProgramManagementSnapshot();
            snapshot.sections.Add(new ProgramManagementSection { id = "zeta", items = { Item("z2", "zeta", "custom"), Item("z1", "zeta", "custom") } });
            snapshot.sections.Add(new ProgramManagementSection { id = ProgramManagementSections.History });
            snapshot.sections.Add(new ProgramManagementSection { id = ProgramManagementSections.Craft, items = { Item("craft:9", ProgramManagementSections.Craft, "craft", 9), Item("craft:2", ProgramManagementSections.Craft, "craft", 2) } });
            snapshot.sections.Add(new ProgramManagementSection { id = "alpha" });
            snapshot.crafts.Add(new ProgramManagementCraftRef { craftId = 9 });
            snapshot.crafts.Add(new ProgramManagementCraftRef { craftId = 2 });
            snapshot.events.Add(new ProgramManagementEvent { sequence = 3 });
            snapshot.events.Add(new ProgramManagementEvent { sequence = 1 });
            snapshot.events.Add(new ProgramManagementEvent { sequence = 2 });
            snapshot.commands.Add(new ProgramManagementCommand { id = "b", targetId = "" });
            snapshot.commands.Add(new ProgramManagementCommand { id = "a", targetId = "x" });
            snapshot.commands.Add(new ProgramManagementCommand { id = "a", targetId = "" });

            ProgramManagementRules.SortSnapshot(snapshot);

            Assert.Equal(new[] { ProgramManagementSections.Craft, ProgramManagementSections.History, "alpha", "zeta" },
                snapshot.sections.Select(s => s.id).ToArray());
            ProgramManagementSection craft = snapshot.FindSection(ProgramManagementSections.Craft)!;
            Assert.Equal(new[] { "craft:2", "craft:9" }, craft.items.Select(i => i.id).ToArray());
            Assert.Equal(new[] { "z1", "z2" }, snapshot.FindSection("zeta")!.items.Select(i => i.id).ToArray());
            Assert.Equal(new[] { 2, 9 }, snapshot.crafts.Select(c => c.craftId).ToArray());
            Assert.Equal(new[] { 1, 2, 3 }, snapshot.events.Select(e => e.sequence).ToArray());
            Assert.Equal(new[] { "a", "a", "b" }, snapshot.commands.Select(c => c.id).ToArray());
            Assert.Equal(new[] { "", "x" }, snapshot.commands.Where(c => c.id == "a").Select(c => c.targetId).ToArray());
        }

        [Fact]
        public void SnapshotHelpersExposeEventsMetricsAndDescriptions()
        {
            ProgramManagementSnapshot snapshot = MakeSnapshot();
            Assert.Equal(new[] { 2 }, snapshot.Anomalies.Select(e => e.sequence).ToArray());
            Assert.Equal(new[] { 3, 2, 1 }, snapshot.History.Select(e => e.sequence).ToArray());
            Assert.Equal("载人船", snapshot.FindItem("craft:5")!.label);
            Assert.Null(snapshot.FindItem("nope"));
            Assert.NotNull(snapshot.FindSection(ProgramManagementSections.Missions));
            Assert.Equal(2.0, snapshot.FindMetric("crafts")!.value);
            Assert.Null(snapshot.FindMetric("nope"));
            Assert.Contains("管理快照", snapshot.Describe());

            Assert.Equal("航天器资产", ProgramManagementSections.TitleOf(ProgramManagementSections.Craft));
            Assert.Equal("维修回收", ProgramManagementSections.TitleOf(ProgramManagementSections.Recovery));
            Assert.True(ProgramManagementSections.IsBuiltIn(ProgramManagementSections.History));
            Assert.False(ProgramManagementSections.IsBuiltIn("custom"));
            Assert.True(ProgramManagementSections.OrderOf("custom") > ProgramManagementSections.OrderOf(ProgramManagementSections.History));
            Assert.Contains("航天器", ProgramMetric.Of("crafts", "航天器", 3).Describe());
            Assert.Equal("50%", ProgramMetric.Of("p", "进度", 50, "%").display);
        }
    }
}