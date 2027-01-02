using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using NFexp.Content;
using NFexp.Research;
using Verse;
using Xunit;

namespace NFexp.Tests;

/// <summary>
/// T9 轨道科研 A：站上可建的基础实验设备 + 一项普通工作；开工和结算时都核对设备所属船/当前图/供电/实际在轨。
/// 完成一次以稳定工作实例 ID 向 AerospaceProgram.Submit 交一次事件，复用 ActivityLedgerCore 防重与衰减；
/// 重复回调/保存重载后重放不重复得分，下一次真实工作（新实例 ID）可再次结算。不启动游戏。
/// </summary>
public sealed class OrbitalScienceTests
{
    private const string Activity = "DMSNF_Activity_OrbitalExperiment";
    private const string ExperimentDef = "DMSNF_OrbitalExperiment";
    private const string Research = "DMSNF_ASP_OrbitalLogisticsHabitation";

    private sealed class DefScope : IDisposable
    {
        private readonly AerospaceActivityDef[] previous;
        public DefScope()
        {
            previous = DefDatabase<AerospaceActivityDef>.AllDefsListForReading.ToArray();
            DefDatabase<AerospaceActivityDef>.Clear();
            foreach (TestDefs.ActivityInfo a in TestDefs.Activities())
            {
                DefDatabase<AerospaceActivityDef>.Add(new AerospaceActivityDef
                {
                    defName = a.DefName, label = a.DefName, description = "", eventId = a.EventId,
                    missionKind = a.MissionKind, testKind = a.TestKind, requiresSciencePayload = a.RequiresScience,
                    baseData = (float)a.BaseData, grantsRecord = a.GrantsRecord, opensResearch = a.OpensResearch, order = a.Order
                });
            }
        }
        public void Dispose()
        {
            DefDatabase<AerospaceActivityDef>.Clear();
            DefDatabase<AerospaceActivityDef>.Add(previous);
        }
    }

    private sealed class World : IDisposable
    {
        private readonly Game? previousGame;
        private readonly DefScope defs;
        public readonly Game Game;
        public readonly AerospaceProgram Program;
        public readonly HashSet<string> Open = new(StringComparer.Ordinal);

        public World(params string[] openResearch)
        {
            defs = new DefScope();
            previousGame = Current.Game;
            Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            Game.components = new List<GameComponent>();
            Current.Game = Game;
            Program = new AerospaceProgram(Game);
            Game.components.Add(Program);
            foreach (string r in openResearch) Open.Add(r);
            Program.researchOpenOverride = r => Open.Contains(r);
        }

        public void Dispose()
        {
            Current.Game = previousGame;
            defs.Dispose();
        }

        /// <summary>模拟保存重载：只有持久化收据保留，重建索引。返回新的 AerospaceProgram（同一假 Game）。</summary>
        public AerospaceProgram ReloadProgram()
        {
            var reloaded = new AerospaceProgram(Game);
            typeof(AerospaceProgram).GetField("receipts", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(reloaded, new List<ActivityReceipt>(Program.AllFormalReceipts));
            reloaded.researchOpenOverride = r => Open.Contains(r);
            reloaded.FinalizeInit();
            return reloaded;
        }
    }

    private static OrbitalScienceContext ValidContext() => new()
    {
        craftId = 21, entityId = 421, mapId = 77, bodyId = 2,
        devicePresent = true, mapLoaded = true, mapIsSpaceStationMap = true,
        craftExists = true, craftOwnedByPlayer = true, craftHasMap = true,
        entityExists = true, groupExists = true, groupActive = true, groupLanded = false, hasOrbit = true,
        altitudeMeters = 400000, surfaceRadius = 6_000_000,
        powered = true, researchOpen = true, gameTick = 12345
    };

    [Fact]
    public void ActivityContent_IsPinned_AndExperimentalDeviceDoesNotGateShipyard()
    {
        TestDefs.ActivityInfo a = TestDefs.Activity(Activity);
        Assert.Equal(AerospaceConstants.EventOrbitalExperiment, a.EventId);
        Assert.Equal(AerospaceConstants.MissionOrbitalExperiment, a.MissionKind);
        Assert.Equal("", a.TestKind);
        Assert.False(a.RequiresScience);
        Assert.Equal(40.0, a.BaseData, 6);
        Assert.False(a.GrantsRecord); // 复用现成账本，不要求新的专项记录
        Assert.Equal(Research, a.OpensResearch);
        Assert.Equal(10, a.Order);
        Assert.Equal(AerospaceConstants.ActivityOrbitalExperiment, Activity);
        Assert.Equal("OrbitalExperiment", AerospaceConstants.EventOrbitalExperiment);
        Assert.Equal("OrbitalExperiment", AerospaceConstants.MissionOrbitalExperiment);

        // 内容在 NFexp/1.7/Defs/Things/NFexp_OrbitalScience.xml：可建实验设备 + 普通工作（Job/WorkGiver，沿用原版 Research 工作类型）。
        string path = TestDefs.DefPath("Things", "NFexp_OrbitalScience.xml");
        Assert.True(File.Exists(path), "缺少 " + path);
        XDocument doc = XDocument.Load(path);
        XElement thing = doc.Root!.Elements("ThingDef").Single(e => (string?)e.Element("defName") == ExperimentDef);
        Assert.Equal("Building", (string?)thing.Element("thingClass"));
        Assert.Equal("DMSNF_Spaceflight", (string?)thing.Element("designationCategory"));
        Assert.NotEmpty(thing.Element("costList")!.Elements());
        Assert.True((int?)thing.Element("uiOrder") > 0);
        var comps = thing.Element("comps")!.Elements("li").ToList();
        Assert.Contains(comps, c => (string?)c.Attribute("Class") == "CompProperties_Power" && (string?)c.Element("compClass") == "CompPowerTrader");
        XElement experimentComp = comps.Single(c => (string?)c.Attribute("Class") == "NFexp.Research.CompProperties_OrbitalExperiment");
        Assert.True(float.Parse((string)experimentComp.Element("workRequired")!, System.Globalization.CultureInfo.InvariantCulture) > 0f);
        Assert.Equal(Research, thing.Element("researchPrerequisites")!.Elements("li").Single().Value.Trim());
        // 没有该实验也能完成 T8：实验设备不是任何研究的前置，船坞研究也不依赖实验活动/设备。
        Assert.All(TestDefs.Research(), r => Assert.DoesNotContain(ExperimentDef, r.Prereqs.Concat(r.HiddenPrereqs)));
        XElement shipyard = XDocument.Load(TestDefs.DefPath("ResearchProjectDefs", "Shipyard.xml")).Root!
            .Elements("ResearchProjectDef").Single(e => (string?)e.Element("defName") == "DMSNF_ShipyardEngineering");
        var shipyardPrereqs = shipyard.Element("prerequisites")?.Elements("li").Select(x => x.Value.Trim()).ToList() ?? new List<string>();
        Assert.DoesNotContain(Activity, shipyardPrereqs);
        Assert.DoesNotContain(ExperimentDef, shipyardPrereqs);

        XElement job = doc.Root!.Elements("JobDef").Single(e => (string?)e.Element("defName") == "NFexp_OrbitalExperiment");
        Assert.Equal("NFexp.Research.JobDriver_OrbitalExperiment", (string?)job.Element("driverClass"));
        XElement wg = doc.Root!.Elements("WorkGiverDef").Single(e => (string?)e.Element("defName") == "NFexp_OrbitalExperiment");
        Assert.Equal("NFexp.Research.WorkGiver_OrbitalExperiment", (string?)wg.Element("giverClass"));
        Assert.Equal("Research", (string?)wg.Element("workType")); // 沿用原版工作类型，不新建工人调度

        // 类型真实存在于 NFexp 程序集（编译契约）。
        Assembly nf = Assembly.Load("NFexp");
        foreach (string type in new[]
        {
            "NFexp.Research.CompOrbitalExperiment", "NFexp.Research.CompProperties_OrbitalExperiment",
            "NFexp.Research.JobDriver_OrbitalExperiment", "NFexp.Research.WorkGiver_OrbitalExperiment",
            "NFexp.Research.OrbitalScienceCore", "NFexp.Research.OrbitalScienceRules"
        })
            Assert.True(nf.GetType(type, throwOnError: false) != null, "NFexp 缺少类型：" + type);
    }

    [Fact]
    public void Conditions_RequirePoweredStationOwnedMapAndRealOrbit()
    {
        Assert.True(OrbitalScienceRules.Evaluate(ValidContext()).ok);

        void Blocked(Action<OrbitalScienceContext> mutate, string code)
        {
            OrbitalScienceContext c = ValidContext();
            mutate(c);
            OrbitalScienceReadiness r = OrbitalScienceRules.Evaluate(c);
            Assert.False(r.ok, code + " 应阻止轨道实验");
            Assert.True(r.Has(code), $"缺少阻断码 {code}；实际：{r.Summary}");
        }

        Blocked(c => c.powered = false, "no-power");
        Blocked(c => c.mapIsSpaceStationMap = false, "not-orbital-map"); // 在地面（非站体图）
        Blocked(c => c.mapLoaded = false, "map-unloaded");
        Blocked(c => c.devicePresent = false, "no-device");
        Blocked(c => c.craftExists = false, "no-craft");
        Blocked(c => c.craftOwnedByPlayer = false, "not-owned");
        Blocked(c => c.craftHasMap = false, "wrong-map");
        Blocked(c => c.entityExists = false, "no-entity");
        Blocked(c => c.groupActive = false, "no-orbit");
        Blocked(c => c.groupLanded = true, "no-orbit");
        Blocked(c => c.hasOrbit = false, "no-orbit");
        Blocked(c => c.researchOpen = false, "research-locked");

        // 高度未离开表面：不是有效在轨状态。
        OrbitalScienceContext low = ValidContext();
        low.altitudeMeters = 500;
        Assert.True(OrbitalScienceRules.Evaluate(low).Has("no-orbit"));
        // 错误图（设备不属于该船地图）也要拦截。
        OrbitalScienceContext wrongMap = ValidContext();
        wrongMap.craftHasMap = false;
        Assert.True(OrbitalScienceRules.Evaluate(wrongMap).Has("wrong-map"));
    }

    [Fact]
    public void Work_SettlesOnce_ReplayAfterReloadDoesNotDoubleCount_NextRealWorkSettlesAgain()
    {
        using var world = new World(Research);
        var state = new OrbitalScienceState();
        OrbitalScienceContext ctx = ValidContext();

        Assert.True(OrbitalScienceCore.BeginWork(state, ctx, out string workId, out string beginWhy), beginWhy);
        Assert.Equal(OrbitalScienceRules.WorkInstanceId(ctx.craftId, ctx.entityId, 1), workId);
        Assert.Equal("orbital-science:C21:E421:W1", workId);
        Assert.True(state.HasActiveWork);

        // 工作未完成：不提交、不加数据。
        OrbitalScienceOutcome early = OrbitalScienceCore.CompleteWork(state, ctx, e => world.Program.Submit(e));
        Assert.True(early.blocked);
        Assert.False(early.settled);
        Assert.Equal(0.0, world.Program.Data, 9);
        Assert.Equal(0, world.Program.ReceiptCount);

        Assert.True(OrbitalScienceCore.ApplyWork(state, 1000f));
        Assert.False(state.WorkReady);
        Assert.True(OrbitalScienceCore.ApplyWork(state, 5000f)); // 封顶到 workRequired
        Assert.Equal(OrbitalScienceRules.WorkRequired, state.workDone, 3);
        Assert.True(state.WorkReady);

        // 第一次完成：一次事件 → 40 数据、1 次成功、1 张收据、无专项记录。
        OrbitalScienceOutcome first = OrbitalScienceCore.CompleteWork(state, ctx, e => world.Program.Submit(e));
        Assert.True(first.settled, first.reason);
        Assert.False(first.blocked);
        Assert.Equal(40.0, first.dataGain, 9);
        Assert.Equal(40.0, world.Program.Data, 9);
        Assert.Equal(1, world.Program.SuccessCount(Activity));
        Assert.Equal(1, world.Program.ReceiptCount);
        Assert.False(world.Program.HasRecord(Activity));
        Assert.Equal(1, state.completedCount);
        Assert.Equal(workId, state.lastCompletedWorkId);
        Assert.False(state.HasActiveWork);
        Assert.Equal(2, state.nextWorkSerial); // serial 1 已分配，下一号是 2
        Assert.Equal(workId, world.Program.AllFormalReceipts[0].sourceInstanceId);
        Assert.Equal("experiment-complete", world.Program.AllFormalReceipts[0].occurrenceId);
        Assert.Equal(AerospaceConstants.EventOrbitalExperiment, world.Program.AllFormalReceipts[0].eventType);
        Assert.Equal(AerospaceConstants.MissionOrbitalExperiment, world.Program.AllFormalReceipts[0].missionKind);
        Assert.False(world.Program.AllFormalReceipts[0].debug);

        // 重复完成回调（同一工作实例）：duplicate，不重复得分/收据，数据仍 40。
        OrbitalScienceOutcome replaySame = OrbitalScienceCore.CompleteWork(state, ctx, e => world.Program.Submit(e), workId);
        Assert.True(replaySame.duplicate);
        Assert.False(replaySame.settled);
        Assert.Equal(40.0, world.Program.Data, 9);
        Assert.Equal(1, world.Program.ReceiptCount);

        // 保存重载：收据为唯一持久来源，重建后仍是 40；重放完成通知（旧工作实例 ID）仍只算一次。
        AerospaceProgram reloaded = world.ReloadProgram();
        Assert.Equal(40.0, reloaded.Data, 9);
        Assert.Equal(1, reloaded.SuccessCount(Activity));
        Assert.Equal(1, reloaded.ReceiptCount);
        OrbitalScienceOutcome replayReload = OrbitalScienceCore.CompleteWork(state, ctx, e => reloaded.Submit(e), workId);
        Assert.True(replayReload.duplicate);
        Assert.False(replayReload.settled);
        Assert.Equal(40.0, reloaded.Data, 9);
        Assert.Equal(1, reloaded.ReceiptCount);
        Assert.Equal(1, reloaded.SuccessCount(Activity));

        // 下一次真实工作：新工作实例 ID → 正常结算并按 0.65 衰减（40 × 0.65 = 26）。
        Assert.True(OrbitalScienceCore.BeginWork(state, ctx, out string workId2, out string beginWhy2), beginWhy2);
        Assert.NotEqual(workId, workId2);
        Assert.Equal("orbital-science:C21:E421:W2", workId2);
        Assert.True(OrbitalScienceCore.ApplyWork(state, OrbitalScienceRules.WorkRequired));
        OrbitalScienceOutcome second = OrbitalScienceCore.CompleteWork(state, ctx, e => reloaded.Submit(e));
        Assert.True(second.settled, second.reason);
        Assert.Equal(40.0 * 0.65, second.dataGain, 9);
        Assert.Equal(40.0 + 26.0, reloaded.Data, 9);
        Assert.Equal(2, reloaded.SuccessCount(Activity));
        Assert.Equal(2, reloaded.ReceiptCount);
        Assert.Equal(2, state.completedCount);
    }

    [Fact]
    public void PowerLossOrGroundOrResearchClose_BlocksCompletionAndKeepsWorkForRetry()
    {
        using var world = new World(Research);
        var state = new OrbitalScienceState();
        OrbitalScienceContext ctx = ValidContext();

        // 断电时不能开工：不分配工作实例号。
        OrbitalScienceContext dark = ValidContext();
        dark.powered = false;
        Assert.False(OrbitalScienceCore.BeginWork(state, dark, out string darkId, out string darkWhy));
        Assert.Equal("", darkId);
        Assert.Contains("供电", darkWhy);
        Assert.Equal(1, state.nextWorkSerial);
        Assert.False(state.HasActiveWork);

        // 在地面（非站体图）也不能开工。
        OrbitalScienceContext ground = ValidContext();
        ground.mapIsSpaceStationMap = false;
        Assert.False(OrbitalScienceCore.BeginWork(state, ground, out _, out string groundWhy));
        Assert.False(string.IsNullOrWhiteSpace(groundWhy));
        Assert.False(state.HasActiveWork);

        Assert.True(OrbitalScienceCore.BeginWork(state, ctx, out string workId, out string why), why);
        Assert.True(OrbitalScienceCore.ApplyWork(state, OrbitalScienceRules.WorkRequired));
        Assert.True(state.WorkReady);

        // 完工时断电：结算前核对失败，不提交、不加数据；工作保留在同一实例，可恢复后完成一次。
        ctx.powered = false;
        OrbitalScienceOutcome darkComplete = OrbitalScienceCore.CompleteWork(state, ctx, e => world.Program.Submit(e));
        Assert.True(darkComplete.blocked);
        Assert.False(darkComplete.settled);
        Assert.Equal(0.0, world.Program.Data, 9);
        Assert.Equal(0, world.Program.ReceiptCount);
        Assert.True(state.HasActiveWork);
        Assert.Equal(workId, state.activeWorkId);

        // 完工时在地面（图不再是站体图）：同样不结算。
        ctx.powered = true;
        ctx.mapIsSpaceStationMap = false;
        OrbitalScienceOutcome groundComplete = OrbitalScienceCore.CompleteWork(state, ctx, e => world.Program.Submit(e));
        Assert.True(groundComplete.blocked);
        Assert.Equal(0.0, world.Program.Data, 9);
        Assert.True(state.HasActiveWork);

        // 研究在结算时关闭：结算前核对失败，不提交（账本本身也会拒绝 research-locked）。
        ctx.mapIsSpaceStationMap = true;
        ctx.researchOpen = false;
        OrbitalScienceOutcome closed = OrbitalScienceCore.CompleteWork(state, ctx, e => world.Program.Submit(e));
        Assert.True(closed.blocked);
        Assert.Equal(0.0, world.Program.Data, 9);
        Assert.True(state.HasActiveWork);

        // 供电/在轨/研究恢复后：同一工作实例只结算一次。
        ctx.researchOpen = true;
        OrbitalScienceOutcome ok = OrbitalScienceCore.CompleteWork(state, ctx, e => world.Program.Submit(e));
        Assert.True(ok.settled, ok.reason);
        Assert.Equal(40.0, world.Program.Data, 9);
        Assert.Equal(workId, ok.workId);
        Assert.Equal(1, world.Program.ReceiptCount);
        Assert.False(state.HasActiveWork);

        // 完成通知带空/未知工作实例 ID：不提交（不允许用 tick/随机数兜底）。
        OrbitalScienceOutcome empty = OrbitalScienceCore.CompleteWork(state, ctx, e => world.Program.Submit(e), "");
        Assert.True(empty.blocked);
        Assert.Equal(40.0, world.Program.Data, 9);
    }
}
