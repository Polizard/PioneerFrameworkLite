using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using NFexp.Payload;
using RimWorld;
using Verse;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// 三类载荷与配方验收：XML 参数（100 kg / 钢铁 50 / 工业零部件 5 / 工作量 3000 / TableMachining / 研究 R2/R6/R7 / 1 件产物），
    /// 以及清单状态机（装入/拒绝/重复/卸下/起飞/丢失/回收/不复制）。
    /// </summary>
    public sealed class PayloadTests
    {
        private static XDocument LoadDef(string sub, string file)
        {
            string path = Path.Combine(TestDefs.Root, "Defs", sub, file);
            Assert.True(File.Exists(path), "缺少载荷 Def XML：" + path);
            return XDocument.Load(path);
        }

        [Fact]
        public void PayloadItems_MassAndStackAndTextureRun()
        {
            XDocument doc = LoadDef("ThingDefs", "Payloads.xml");
            var things = doc.Root!.Elements("ThingDef").ToList();
            Assert.Equal(3, things.Count);
            foreach (var t in things)
            {
                string defName = (string)t.Element("defName")!;
                Assert.Equal("100", ((string)t.Element("statBases")!.Element("Mass")!).Trim());
                Assert.Equal("1", ((string)t.Element("stackLimit")!).Trim());
                Assert.Equal("NFexp/Aerospace/" + defName["DMSNF_".Length..], ((string)t.Element("graphicData")!.Element("texPath")!).Trim());
                Assert.Equal("(1,1)", (string?)t.Element("graphicData")?.Element("drawSize"));
                Assert.Null(t.Element("graphicData")?.Element("color"));
                Assert.Equal("Graphic_Single", ((string)t.Element("graphicData")!.Element("graphicClass")!).Trim());
                Assert.False(string.IsNullOrEmpty((string?)t.Element("label")));
                Assert.False(string.IsNullOrEmpty((string?)t.Element("description")));
                Assert.True(defName.StartsWith("DMSNF_", System.StringComparison.Ordinal));
            }
            Assert.Equal(new[] { PayloadCatalog.ScienceDefName, PayloadCatalog.CommsNavDefName, PayloadCatalog.RemoteSensingDefName },
                things.Select(t => (string)t.Element("defName")!).OrderBy(x => x == PayloadCatalog.ScienceDefName ? 0 : x == PayloadCatalog.CommsNavDefName ? 1 : 2).ToArray());
        }

        [Fact]
        public void PayloadRecipes_MatchHandoffSpec()
        {
            XDocument doc = LoadDef("RecipeDefs", "Payloads.xml");
            var recipes = doc.Root!.Elements("RecipeDef").ToList();
            Assert.Equal(3, recipes.Count);
            var expected = new Dictionary<string, (string product, string research)>
            {
                ["DMSNF_Make_ScienceExperimentPayload"] = (PayloadCatalog.ScienceDefName, "DMSNF_ASP_SuborbitalSounding"),
                ["DMSNF_Make_CommsNavPayload"] = (PayloadCatalog.CommsNavDefName, "DMSNF_ASP_OrbitalCommsNavigation"),
                ["DMSNF_Make_RemoteSensingPayload"] = (PayloadCatalog.RemoteSensingDefName, "DMSNF_ASP_OrbitalSensingScience"),
            };
            foreach (var r in recipes)
            {
                string defName = (string)r.Element("defName")!;
                Assert.True(expected.TryGetValue(defName, out var exp), "未知配方：" + defName);
                Assert.Equal("3000", ((string)r.Element("workAmount")!).Trim());
                Assert.Equal("TableMachining", ((string)r.Element("recipeUsers")!.Element("li")!).Trim());
                Assert.Equal(exp.research, ((string)r.Element("researchPrerequisite")!).Trim());
                Assert.Equal("Crafting", ((string)r.Element("workSkill")!).Trim());
                Assert.Equal("1", ((string)r.Element("products")!.Element(exp.product)!).Trim());
                var ings = r.Element("ingredients")!.Elements("li").ToList();
                Assert.Equal(2, ings.Count);
                Assert.Equal("Steel", ((string)ings[0].Element("filter")!.Element("thingDefs")!.Element("li")!).Trim());
                Assert.Equal("50", ((string)ings[0].Element("count")!).Trim());
                Assert.Equal("ComponentIndustrial", ((string)ings[1].Element("filter")!.Element("thingDefs")!.Element("li")!).Trim());
                Assert.Equal("5", ((string)ings[1].Element("count")!).Trim());
                // 无额外洁净要求
                Assert.Null(r.Element("workTableEfficiencyStat"));
                Assert.Null(r.Element("cleanliness"));
            }
        }

        [Fact]
        public void Catalog_AllowsExactlyThreeTaskPayloads()
        {
            Assert.True(PayloadCatalog.IsAllowed(PayloadCatalog.ScienceDefName));
            Assert.True(PayloadCatalog.IsAllowed(PayloadCatalog.CommsNavDefName));
            Assert.True(PayloadCatalog.IsAllowed(PayloadCatalog.RemoteSensingDefName));
            Assert.False(PayloadCatalog.IsAllowed("PF_Payload_Debug"));
            Assert.False(PayloadCatalog.IsAllowed(""));
            Assert.False(PayloadCatalog.IsAllowed(null));
            Assert.Equal(3, PayloadCatalog.AllDefNames.Count);
            Assert.Equal(100f, PayloadCatalog.TrialMassKg);
        }

        [Fact]
        public void Rules_Load_RejectDuplicateWrongAndFull()
        {
            var allowed = PayloadCatalog.AllDefNames;
            Assert.True(PayloadRules.CanLoad(PayloadManifestStatus.Empty, 0, 1, PayloadCatalog.ScienceDefName, allowed, out _));
            // 错件拒绝
            Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.Empty, 0, 1, "PF_Payload_Debug", allowed, out string wrong));
            Assert.Contains("不在允许清单", wrong);
            // 已满拒绝（一舱一件；同件不能装两次）
            Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.Loaded, 1, 1, PayloadCatalog.ScienceDefName, allowed, out string full));
            Assert.Contains("已满", full);
            // 飞行/丢失/回收禁止再装
            Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.InFlight, 1, 1, PayloadCatalog.ScienceDefName, allowed, out _));
            Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.Lost, 0, 1, PayloadCatalog.ScienceDefName, allowed, out _));
            Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.Recovered, 0, 1, PayloadCatalog.ScienceDefName, allowed, out _));
            // 自定义允许清单
            Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.Empty, 0, 1, PayloadCatalog.ScienceDefName, new[] { PayloadCatalog.CommsNavDefName }, out _));
        }

        [Fact]
        public void Rules_StateMachine_UnloadTakeLostRecover()
        {
            Assert.True(PayloadRules.CanUnload(PayloadManifestStatus.Loaded, 1, out _));
            Assert.False(PayloadRules.CanUnload(PayloadManifestStatus.Empty, 0, out _));
            Assert.False(PayloadRules.CanUnload(PayloadManifestStatus.InFlight, 1, out _));
            Assert.False(PayloadRules.CanTakeForLaunch(PayloadManifestStatus.Empty, 0, out string noPayload));
            Assert.Contains("无载荷", noPayload);
            Assert.True(PayloadRules.CanTakeForLaunch(PayloadManifestStatus.Loaded, 1, out _));
            Assert.False(PayloadRules.CanTakeForLaunch(PayloadManifestStatus.InFlight, 1, out _));
            Assert.True(PayloadRules.CanMarkLost(PayloadManifestStatus.InFlight, 1, out _));
            Assert.False(PayloadRules.CanMarkLost(PayloadManifestStatus.Loaded, 1, out _));   // 地面载荷不能因失败事件被清掉
            Assert.False(PayloadRules.CanMarkLost(PayloadManifestStatus.Lost, 0, out _));
            Assert.True(PayloadRules.CanRecover(PayloadManifestStatus.InFlight, 1, out _));
            Assert.False(PayloadRules.CanRecover(PayloadManifestStatus.Lost, 0, out _));
            Assert.False(PayloadRules.CanRecover(PayloadManifestStatus.Loaded, 1, out _));
        }

        [Fact]
        public void Rules_ResetForNextFlight_AndArchiveAfterFlightSettled()
        {
            // 下一次飞行前复位：Empty 幂等、Recovered/Lost 可复位；Loaded/InFlight 拒绝。
            Assert.True(PayloadRules.CanResetForNextFlight(PayloadManifestStatus.Empty, out _));
            Assert.True(PayloadRules.CanResetForNextFlight(PayloadManifestStatus.Recovered, out _));
            Assert.True(PayloadRules.CanResetForNextFlight(PayloadManifestStatus.Lost, out _));
            Assert.False(PayloadRules.CanResetForNextFlight(PayloadManifestStatus.Loaded, out string loaded));
            Assert.Contains("不得", loaded);
            Assert.False(PayloadRules.CanResetForNextFlight(PayloadManifestStatus.InFlight, out string inFlight));
            Assert.Contains("ArchiveAfterFlightSettled", inFlight);

            // 飞行终结归档：InFlight/Empty 允许；Loaded/Recovered/Lost 拒绝（后两者指路 TryResetForNextFlight）。
            Assert.True(PayloadRules.CanArchiveAfterFlightSettled(PayloadManifestStatus.InFlight, out _));
            Assert.True(PayloadRules.CanArchiveAfterFlightSettled(PayloadManifestStatus.Empty, out _));
            Assert.False(PayloadRules.CanArchiveAfterFlightSettled(PayloadManifestStatus.Loaded, out string archiveLoaded));
            Assert.Contains("不得", archiveLoaded);
            Assert.False(PayloadRules.CanArchiveAfterFlightSettled(PayloadManifestStatus.Recovered, out string archiveRecovered));
            Assert.Contains("TryResetForNextFlight", archiveRecovered);
            Assert.False(PayloadRules.CanArchiveAfterFlightSettled(PayloadManifestStatus.Lost, out _));
        }

        // ── 附近载荷筛选纯核（不依赖 Verse 运行时）────────────────────────

        private static PayloadSearchCandidate Cand(int id, int x, int z,
            string def = PayloadCatalog.ScienceDefName, bool spawned = true, bool destroyed = false,
            bool forbidden = false, bool held = false, int stack = 1)
            => new PayloadSearchCandidate(id, x, z, def, spawned, destroyed, forbidden, held, stack);

        private static PayloadSearchQuery Query(int cx, int cz, float radius = 30f,
            string def = PayloadCatalog.ScienceDefName, bool respectForbidden = false)
            => new PayloadSearchQuery { CenterX = cx, CenterZ = cz, Radius = radius, DefName = def, RespectForbidden = respectForbidden };

        [Fact]
        public void Search_PicksNearestWithinRadius_IgnoresOtherTypes_StableTieByThingId()
        {
            var candidates = new List<PayloadSearchCandidate>
            {
                Cand(1, 13, 10),                                     // 距离 3
                Cand(2, 10, 14, PayloadCatalog.CommsNavDefName),      // 错误类型
                Cand(3, 12, 10),                                      // 距离 2 → 最近
                Cand(4, 41, 10),                                      // 超出半径 30
                Cand(5, 10, 10, "Steel"),                              // 普通物资
            };
            PayloadSearchResult r = PayloadSearchRules.SelectNearest(candidates, Query(10, 10));
            Assert.True(r.Found);
            Assert.Equal(3, r.Selected.ThingId);
            Assert.Equal(2, r.MatchingInRadius);
            Assert.Equal(2, r.EligibleInRadius);
            Assert.Equal(1, r.OtherPayloadInRadius);
            Assert.Equal("", r.FailureReason);

            // 输入顺序不同，同距仍按 ThingId 升序稳定选择（距离 5 的 10/3/7 三件 → id=3）
            var tie = new List<PayloadSearchCandidate> { Cand(10, 3, 4), Cand(3, 4, 3), Cand(7, 0, 5) };
            var tieRev = new List<PayloadSearchCandidate> { tie[2], tie[1], tie[0] };
            Assert.Equal(3, PayloadSearchRules.SelectNearest(tie, Query(0, 0)).Selected.ThingId);
            Assert.Equal(3, PayloadSearchRules.SelectNearest(tieRev, Query(0, 0)).Selected.ThingId);
        }

        [Fact]
        public void Search_RadiusBoundary_IsInclusive_AndValidatesInput()
        {
            Assert.True(PayloadSearchRules.SelectNearest(new[] { Cand(1, 30, 0) }, Query(0, 0)).Found);    // 恰好 30 格
            Assert.False(PayloadSearchRules.SelectNearest(new[] { Cand(1, 31, 0) }, Query(0, 0)).Found);
            Assert.True(PayloadSearchRules.SelectNearest(new[] { Cand(1, 21, 21) }, Query(0, 0)).Found);   // √882 ≈ 29.7
            Assert.False(PayloadSearchRules.SelectNearest(new[] { Cand(1, 22, 22) }, Query(0, 0)).Found); // √968 ≈ 31.1
            Assert.True(PayloadSearchRules.SelectNearest(new[] { Cand(1, 5, 5) }, Query(5, 5, 0f)).Found);
            Assert.False(PayloadSearchRules.SelectNearest(new[] { Cand(1, 6, 5) }, Query(5, 5, 0f)).Found);

            PayloadSearchResult badRadius = PayloadSearchRules.SelectNearest(new[] { Cand(1, 0, 0) }, Query(0, 0, -1f));
            Assert.False(badRadius.Found);
            Assert.Contains("半径无效", badRadius.FailureReason);
            Assert.False(PayloadSearchRules.SelectNearest(new[] { Cand(1, 0, 0) }, Query(0, 0, float.NaN)).Found);
            PayloadSearchResult noDef = PayloadSearchRules.SelectNearest(new[] { Cand(1, 0, 0) }, Query(0, 0, 30f, ""));
            Assert.False(noDef.Found);
            Assert.Contains("defName", noDef.FailureReason);
            Assert.False(PayloadSearchRules.SelectNearest(new[] { Cand(1, 0, 0) }, null).Found);
            Assert.False(PayloadSearchRules.SelectNearest(null, Query(0, 0)).Found);
        }

        [Fact]
        public void Search_IgnoresForbiddenByDefault_AndRespectForbiddenSkipsThem()
        {
            var nearForbidden = Cand(1, 10, 11, forbidden: true); // 距离 1
            var farAllowed = Cand(2, 10, 15);                      // 距离 5
            PayloadSearchResult ignored = PayloadSearchRules.SelectNearest(new[] { nearForbidden, farAllowed }, Query(10, 10));
            Assert.True(ignored.Found);
            Assert.Equal(1, ignored.Selected.ThingId);             // 默认忽略 IsForbidden：最近件即使被禁用也能装
            Assert.Equal(1, ignored.ForbiddenInRadius);
            Assert.Equal(2, ignored.EligibleInRadius);

            PayloadSearchResult respected = PayloadSearchRules.SelectNearest(new[] { nearForbidden, farAllowed },
                Query(10, 10, 30f, PayloadCatalog.ScienceDefName, respectForbidden: true));
            Assert.True(respected.Found);
            Assert.Equal(2, respected.Selected.ThingId);
            Assert.Equal(1, respected.EligibleInRadius);
            Assert.Equal(1, respected.ForbiddenInRadius);

            PayloadSearchResult allForbidden = PayloadSearchRules.SelectNearest(new[] { nearForbidden },
                Query(10, 10, 30f, PayloadCatalog.ScienceDefName, respectForbidden: true));
            Assert.False(allForbidden.Found);
            Assert.Contains("半径 30 格内找到 1 件", allForbidden.FailureReason);
            Assert.Contains("禁用", allForbidden.FailureReason);
        }

        [Fact]
        public void Search_SkipsHeldItems_AndExplainsOtherContainerOrForbidden()
        {
            var heldOnly = new[] { Cand(1, 2, 0, held: true), Cand(2, 0, 3, held: true) };
            PayloadSearchResult r = PayloadSearchRules.SelectNearest(heldOnly, Query(0, 0));
            Assert.False(r.Found);
            Assert.Equal(2, r.MatchingInRadius);
            Assert.Equal(2, r.HeldInRadius);
            Assert.Equal(0, r.EligibleInRadius);
            Assert.Contains("半径 30 格内找到 2 件", r.FailureReason);
            Assert.Contains("均在其它容器中", r.FailureReason);
            Assert.Contains("holdingOwner", r.FailureReason);

            var mixed = new[] { Cand(1, 2, 0, held: true), Cand(2, 0, 3, forbidden: true) };
            PayloadSearchResult r2 = PayloadSearchRules.SelectNearest(mixed,
                Query(0, 0, 30f, PayloadCatalog.ScienceDefName, respectForbidden: true));
            Assert.False(r2.Found);
            Assert.Equal(2, r2.MatchingInRadius);
            Assert.Equal(1, r2.HeldInRadius);
            Assert.Equal(1, r2.ForbiddenInRadius);
            Assert.Contains("均在其它容器/已被禁用", r2.FailureReason);
            Assert.Contains("在其它容器中 1 件", r2.FailureReason);
            Assert.Contains("被玩家禁用 1 件", r2.FailureReason);
        }

        [Fact]
        public void Search_NeverSelectsWrongType_AndReportsOtherPayloadsNearby()
        {
            var wrongOnly = new[]
            {
                Cand(1, 1, 0, PayloadCatalog.CommsNavDefName),
                Cand(2, 2, 0, PayloadCatalog.RemoteSensingDefName),
                Cand(3, 0, 1, "Steel"),
            };
            PayloadSearchResult r = PayloadSearchRules.SelectNearest(wrongOnly, Query(0, 0));
            Assert.False(r.Found);
            Assert.Equal(0, r.MatchingInRadius);
            Assert.Equal(0, r.EligibleInRadius);
            Assert.Equal(2, r.OtherPayloadInRadius);
            Assert.Contains("未找到", r.FailureReason);
            Assert.Contains(PayloadCatalog.ScienceDefName, r.FailureReason);
            Assert.Contains("其它类型载荷 2 件", r.FailureReason);

            // 错误类型更近也不选；正确类型更远仍被选中。
            var mixed = new[] { Cand(1, 1, 0, PayloadCatalog.CommsNavDefName), Cand(2, 5, 0) };
            PayloadSearchResult r2 = PayloadSearchRules.SelectNearest(mixed, Query(0, 0));
            Assert.True(r2.Found);
            Assert.Equal(2, r2.Selected.ThingId);
            Assert.Equal(1, r2.OtherPayloadInRadius);
        }

        [Fact]
        public void Search_SkipsUnspawnedDestroyedAndEmptyStacks()
        {
            var candidates = new[]
            {
                Cand(1, 1, 0, spawned: false),
                Cand(2, 1, 0, destroyed: true),
                Cand(3, 1, 0, stack: 0),
                Cand(4, 3, 0, held: true),
                Cand(5, 4, 0),
            };
            PayloadSearchResult r = PayloadSearchRules.SelectNearest(candidates, Query(0, 0));
            Assert.True(r.Found);
            Assert.Equal(5, r.Selected.ThingId);
            Assert.Equal(2, r.MatchingInRadius);
            Assert.Equal(1, r.HeldInRadius);
            Assert.Equal(1, r.EligibleInRadius);
        }

        // ── CompPayloadManifest 托管实测（真实 ThingOwner；地图生成/搜索成功路径需实机）──

        private sealed class FakeGameScope : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;

            public FakeGameScope()
            {
                previous = Current.Game;
                Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.components = new List<GameComponent>();
                Game.uniqueIDsManager = new UniqueIDsManager();
                typeof(Game).GetField("maps", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(Game, new List<Map>());
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        [Fact]
        public void RecoveryRequiresWorkerEvenForACompleteManifest()
        {
            using var game = new FakeGameScope();
            var pad = new ThingWithComps { def = FakeDef("DMSNF_SimpleLaunchPad") };
            var manifest = NewManifest(pad);
            var science = FakeThing(FakeDef(PayloadCatalog.ScienceDefName),55);
            Assert.True(manifest.TryLoad(science,out var why), why);
            Assert.True(manifest.TryTakeForLaunch(out _,out _));
            Assert.False(manifest.TryRecoverToMap(null,IntVec3.Invalid,out _));
            Assert.Same(science,Assert.Single(manifest.Items));
            Assert.Equal(PayloadManifestStatus.InFlight,manifest.Status);
        }

        private static ThingDef FakeDef(string defName, int stackLimit = 1)
            => new ThingDef
            {
                defName = defName,
                label = PayloadCatalog.DisplayName(defName),
                category = ThingCategory.Item,
                stackLimit = stackLimit,
                thingClass = typeof(Thing),
            };

        private static Thing FakeThing(ThingDef def, int id, int stackCount = 1)
            => new Thing { def = def, stackCount = stackCount, thingIDNumber = id };

        private static CompPayloadManifest NewManifest(ThingWithComps pad)
            => new CompPayloadManifest { parent = pad, props = new CompProperties_PayloadManifest() };

        [Fact]
        public void PadSearchCenter_UsesOccupiedRectCenter_AndInteractionCellFlag()
        {
            // RimWorld 的 Thing.Position 对奇数尺寸建筑恰好等于占用矩形中心（5x5/7x7 工位），
            // 偶数尺寸（如 4x4）则中心在 Position 偏移一格；PadSearchCenter 统一取 OccupiedRect().CenterCell。
            var pad4 = new ThingWithComps
            {
                def = new ThingDef { defName = "DMSNF_TestPad4", size = new IntVec2(4, 4) },
                Position = new IntVec3(10, 0, 20),
            };
            Assert.Equal(new IntVec3(11, 0, 21), CompPayloadManifest.PadSearchCenter(pad4));
            var pad5 = new ThingWithComps
            {
                def = new ThingDef { defName = "DMSNF_SimpleLaunchPad", size = new IntVec2(5, 5) },
                Position = new IntVec3(10, 0, 20),
            };
            Assert.Equal(new IntVec3(10, 0, 20), CompPayloadManifest.PadSearchCenter(pad5));
            Assert.Equal(IntVec3.Invalid, CompPayloadManifest.PadSearchCenter(null));
        }

        [Fact]
        public void OnlyTheCurrentMapCanOwnALoosePayload()
        {
            using var scope = new FakeGameScope();
            var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
            var other = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
            scope.Game.Maps.Add(map);
            Thing item = FakeThing(FakeDef(PayloadCatalog.ScienceDefName), 101);
            item.holdingOwner = new ThingOwner<Thing>(map);
            Assert.True(CompPayloadManifest.HeldElsewhere(item));
            typeof(Thing).GetField("mapIndexOrState", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(item, (sbyte)0);
            Assert.True(item.Spawned);
            Assert.False(CompPayloadManifest.HeldElsewhere(item));
            item.holdingOwner = new ThingOwner<Thing>(other);
            Assert.True(CompPayloadManifest.HeldElsewhere(item));
        }

        [Fact]
        public void Manifest_Load_RealThingOwner_UniqueOwnership_AndRejections()
        {
            using var game = new FakeGameScope();
            var pad = new ThingWithComps
            {
                def = new ThingDef { defName = "DMSNF_SimpleLaunchPad", size = new IntVec2(5, 5) },
                Position = new IntVec3(10, 0, 10),
            };
            CompPayloadManifest comp = NewManifest(pad);
            ThingDef scienceDef = FakeDef(PayloadCatalog.ScienceDefName);
            ThingDef steelDef = FakeDef("Steel", 75);
            Thing steel = FakeThing(steelDef, 102);
            Assert.False(comp.TryLoad(steel, out string wrongType));
            Assert.Contains("不在允许清单", wrongType);
            Assert.Equal(0, comp.Count);
            Assert.Equal(PayloadManifestStatus.Empty, comp.Status);

            Thing science = FakeThing(scienceDef, 101);
            Assert.True(comp.TryLoad(science, out string loadReason), loadReason);
            Assert.Equal(PayloadManifestStatus.Loaded, comp.Status);
            Assert.Equal(1, comp.Count);
            Assert.Same(science, Assert.Single(comp.Items));
            Assert.Same(comp.Contents, science.holdingOwner);

            // 同一物品不能装两次：另一清单看到 holdingOwner 非空即拒绝。
            CompPayloadManifest other = NewManifest(pad);
            Assert.False(other.TryLoad(science, out string dupReason));
            Assert.Contains("holdingOwner", dupReason);
            Assert.Equal(0, other.Count);
            Assert.Equal(PayloadManifestStatus.Empty, other.Status);
            // 已满拒绝第二件。
            Assert.False(comp.TryLoad(FakeThing(scienceDef, 103), out string fullReason));
            Assert.Contains("已满", fullReason);
            Assert.Equal(1, comp.Count);
            Assert.Same(science, Assert.Single(comp.Items));
        }

        [Fact]
        public void AutoLoad_DoesNotReplaceWrongPayload_AndFailsClearlyWhenPadNotOnMap()
        {
            using var game = new FakeGameScope();
            var pad = new ThingWithComps
            {
                def = new ThingDef { defName = "DMSNF_SimpleLaunchPad", size = new IntVec2(5, 5) },
                Position = new IntVec3(10, 0, 10),
            };
            CompPayloadManifest comp = NewManifest(pad);
            Thing comms = FakeThing(FakeDef(PayloadCatalog.CommsNavDefName), 201);
            Assert.True(comp.TryLoad(comms, out string loadReason), loadReason);
            Assert.False(comp.TryAutoLoadScienceForLaunch(out string wrongReason));
            Assert.Contains("不会自动替换", wrongReason);
            Assert.Equal(PayloadManifestStatus.Loaded, comp.Status);
            Assert.Same(comms, Assert.Single(comp.Items));

            CompPayloadManifest empty = NewManifest(pad);
            Assert.False(empty.TryAutoLoadScienceForLaunch(out string noMapReason));
            Assert.Contains("不在地图上", noMapReason);
            Assert.Equal(PayloadManifestStatus.Empty, empty.Status);
            Assert.Equal(0, empty.Count);

            Assert.False(empty.TryLoadFromNearby(null, new IntVec3(0, 0, 0), 30f, PayloadCatalog.ScienceDefName, out string nullMapReason));
            Assert.Contains("缺少地图", nullMapReason);
        }

        private static void ForceStatus(CompPayloadManifest comp, PayloadManifestStatus status)
            => typeof(CompPayloadManifest).GetField("status", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(comp, status);

        [Fact]
        public void ResetAndArchive_ProtectLoadedPayload_AndFreePadForNextFlight()
        {
            using var game = new FakeGameScope();
            var pad = new ThingWithComps
            {
                def = new ThingDef { defName = "DMSNF_SimpleLaunchPad", size = new IntVec2(5, 5) },
                Position = new IntVec3(10, 0, 10),
            };
            ThingDef scienceDef = FakeDef(PayloadCatalog.ScienceDefName);
            CompPayloadManifest comp = NewManifest(pad);
            Thing science = FakeThing(scienceDef, 301);
            Assert.True(comp.TryLoad(science, out string loadReason), loadReason);

            // Loaded：不得复位/归档清除已装载荷。
            Assert.False(comp.TryResetForNextFlight(out string loadedReset));
            Assert.Contains("不得", loadedReset);
            Assert.Equal(PayloadManifestStatus.Loaded, comp.Status);
            Assert.Same(science, Assert.Single(comp.Items));
            Assert.False(comp.ArchiveAfterFlightSettled(out string loadedArchive));
            Assert.Contains("不得", loadedArchive);
            Assert.Same(science, Assert.Single(comp.Items));

            // InFlight：TryReset 拒绝（需先确认飞行终结）；Archive 清空但不销毁实物 → Empty。
            Assert.True(comp.TryTakeForLaunch(out List<Thing> inFlight, out string takeReason), takeReason);
            Assert.Single(inFlight);
            Assert.Same(science, inFlight[0]);
            Assert.Equal(PayloadManifestStatus.InFlight, comp.Status);
            Assert.False(comp.TryResetForNextFlight(out string inFlightReset));
            Assert.Contains("ArchiveAfterFlightSettled", inFlightReset);
            Assert.Equal(PayloadManifestStatus.InFlight, comp.Status);
            Assert.True(comp.ArchiveAfterFlightSettled(out string archiveReason), archiveReason);
            Assert.Contains("不销毁实物", archiveReason);
            Assert.Equal(PayloadManifestStatus.Empty, comp.Status);
            Assert.Equal(0, comp.Count);
            Assert.Empty(comp.Items);
            Assert.False(science.Destroyed);
            Assert.True(comp.ArchiveAfterFlightSettled(out _)); // Empty 幂等

            // Lost：TryMarkLost → Lost；TryResetForNextFlight → Empty；之后可再次装载。
            CompPayloadManifest lost = NewManifest(pad);
            Thing lostSci = FakeThing(scienceDef, 302);
            Assert.True(lost.TryLoad(lostSci, out string l1), l1);
            Assert.True(lost.TryTakeForLaunch(out _, out string l2), l2);
            Assert.True(lost.TryMarkLost());
            Assert.Equal(PayloadManifestStatus.Lost, lost.Status);
            Assert.False(lost.TryAutoLoadScienceForLaunch(out string lostAuto));
            Assert.Contains("Lost", lostAuto);
            Assert.True(lost.TryResetForNextFlight(out string lostReset), lostReset);
            Assert.Equal(PayloadManifestStatus.Empty, lost.Status);
            Assert.Equal(0, lost.Count);
            Assert.True(lost.TryResetForNextFlight(out _)); // Empty 幂等

            // Recovered：复位为空（托管环境无真实 Map 无法走 TryRecoverToMap；置状态单测分支，回收成功路径由实机验收）。
            CompPayloadManifest recovered = NewManifest(pad);
            Assert.True(recovered.TryLoad(FakeThing(scienceDef, 303), out string r1), r1);
            ForceStatus(recovered, PayloadManifestStatus.Recovered);
            Assert.False(recovered.TryAutoLoadScienceForLaunch(out string recAuto));
            Assert.Contains("Recovered", recAuto);
            Assert.False(recovered.ArchiveAfterFlightSettled(out string recArchive));
            Assert.Contains("TryResetForNextFlight", recArchive);
            Assert.True(recovered.TryResetForNextFlight(out string recReset), recReset);
            Assert.Equal(PayloadManifestStatus.Empty, recovered.Status);
            Assert.Equal(0, recovered.Count);
            Assert.Empty(recovered.Items);
        }
    }
}
