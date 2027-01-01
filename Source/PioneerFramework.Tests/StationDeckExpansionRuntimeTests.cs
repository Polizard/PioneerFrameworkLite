using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using HarmonyLib;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// T7 失败回归（集成，不启动游戏）：站用甲板 Def 的太空限定/承重/桥面机制；
    /// 基座地形完工/拆除必须触发归属（TerrainGrid.SetFoundation/RemoveFoundation 原未接）；
    /// 待完工订单 / 既有甲板 / 设施通道 / 取消 / 拆除的归属边界；
    /// 待施工清单的 4 邻接释放、剪枝与 Scribe 持久化。
    /// </summary>
    public sealed class StationDeckExpansionRuntimeTests
    {
        private static readonly object HarmonyLock = new();
        private static bool shipsHarmonyReady;

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "global.json")) && Directory.Exists(Path.Combine(dir, "NFexp"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            }
            throw new DirectoryNotFoundException("找不到 PFL 仓库根：" + AppContext.BaseDirectory);
        }

        private static void EnsureShipsHarmony()
        {
            lock (HarmonyLock)
            {
                if (shipsHarmonyReady) return;
                RuntimeHelpers.RunClassConstructor(typeof(ShipsHarmony).TypeHandle);
                shipsHarmonyReady = true;
            }
        }

        private sealed class World : IDisposable
        {
            private readonly Game previous;
            private readonly Harmony terrainEffects;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly Map Map;
            public readonly TerrainDef Space;
            public readonly TerrainDef Deck;

            public World(int size = 12)
            {
                previous = Current.Game;
                Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.uniqueIDsManager = new UniqueIDsManager();
                Game.components = new List<GameComponent>();
                Current.Game = Game;
                Registry = new CraftRegistry(Game);
                Game.components.Add(Registry);

                Space = new TerrainDef
                {
                    defName = "Space", natural = true, passability = Traversability.Impassable,
                    tags = new List<string> { "Space" }, changeable = true
                };
                Deck = new TerrainDef
                {
                    defName = "DMSNF_StationDeck", isFoundation = true, layerable = true,
                    passability = Traversability.Standable, natural = false,
                    tags = new List<string> { "Floor", StationDeckExpansionCore.StationDeckTag },
                    affordances = new List<TerrainAffordanceDef>()
                };

                Map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
                Map.uniqueID = 77;
                Map.info = new MapInfo { Size = new IntVec3(size, 1, size) };
                Map.generatorDef = new MapGeneratorDef { defName = "PF_SpacecraftT7Test" };
                Map.cellIndices = new CellIndices(Map);
                Map.terrainGrid = new TerrainGrid(Map);
                Array.Fill(Map.terrainGrid.topGrid, Space);
                Map.components = new List<MapComponent>();

                terrainEffects = new Harmony("PFL.Tests.T7TerrainEffects");
                terrainEffects.Patch(
                    AccessTools.Method(typeof(TerrainGrid), "DoTerrainChangedEffects"),
                    prefix: new HarmonyMethod(typeof(World), nameof(SkipTerrainEffects)));
            }

            private static bool SkipTerrainEffects() => false;

            public CraftRecord CreateStation() => Registry.CreateCraft(Map, CraftKind.Station, "T7测试站", factionId: 1, isBaseCraft: true);

            public CraftRecord CreateShip() => Registry.CreateCraft(Map, CraftKind.Ship, "T7在建船", factionId: 1, isBaseCraft: false);

            public MapComponent_CraftOwnership Ownership() => CraftOwnershipService.GetOrAdd(Map)!;

            public void CompleteDeck(IntVec3 cell) => Map.terrainGrid.SetFoundation(cell, Deck);

            public void RemoveDeck(IntVec3 cell) => Map.terrainGrid.RemoveFoundation(cell, false);

            public void Dispose()
            {
                terrainEffects.UnpatchAll(terrainEffects.Id);
                Current.Game = previous;
            }
        }

        [Fact]
        public void StationDeckDef_IsSpaceOnlyFoundation_WithBridgeableAffordanceAndHeavySupport()
        {
            string path = Path.Combine(FindRepoRoot(), "NFexp", "1.7", "Defs", "TerrainDefs", "NFexp_StationDeck.xml");
            Assert.True(File.Exists(path), "缺少站用承重甲板 Def：" + path);
            XDocument doc = XDocument.Load(path);
            XElement def = Assert.Single(doc.Root!.Elements("TerrainDef"));
            Assert.Equal("DMSNF_StationDeck", (string?)def.Element("defName"));
            // 桥面机制：Space 只有 Bridgeable affordance；新甲板用桥面所需 affordance 才能铺在真空上。
            Assert.Equal("Bridgeable", (string?)def.Element("terrainAffordanceNeeded"));
            Assert.Equal("true", ((string?)def.Element("isFoundation"))?.Trim().ToLowerInvariant());
            Assert.Equal("true", ((string?)def.Element("layerable"))?.Trim().ToLowerInvariant());
            List<string> affordances = def.Element("affordances")!.Elements("li").Select(x => x.Value.Trim()).ToList();
            Assert.Contains("Light", affordances);
            Assert.Contains("Medium", affordances);
            Assert.Contains("Heavy", affordances);
            Assert.Contains("Walkable", affordances);
            List<string> tags = def.Element("tags")!.Elements("li").Select(x => x.Value.Trim()).ToList();
            Assert.Contains("Floor", tags);
            Assert.Contains(StationDeckExpansionCore.StationDeckTag, tags);
            Assert.Contains(typeof(PlaceWorker_StationDeck).FullName!, def.Element("placeWorkers")!.Elements("li").Select(x => x.Value.Trim()));
            Assert.Equal("DMSNF_Spaceflight", (string?)def.Element("designationCategory"));
            Assert.Equal("DMSNF_ASP_OrbitalLogisticsHabitation", def.Element("researchPrerequisites")?.Elements("li").SingleOrDefault()?.Value.Trim());
            // 不全局改真空：既有 PFL_ShipFloor 仍是 Walkable 需求，新甲板独立定义。
            XDocument shipFloor = XDocument.Load(Path.Combine(FindRepoRoot(), "1.7", "Defs", "TerrainDefs", "Terrain_ShipFloor.xml"));
            Assert.Equal("Walkable", (string?)shipFloor.Root!.Elements("TerrainDef").Single().Element("terrainAffordanceNeeded"));
        }

        [Fact]
        public void PlaceWorker_StationDeck_AllowsOnlyTrackedSpaceMaps()
        {
            using var w = new World();
            var worker = new PlaceWorker_StationDeck();
            var cell = new IntVec3(3, 0, 3);
            AcceptanceReport allowed = worker.AllowsPlacing(w.Deck, cell, Rot4.North, w.Map);
            Assert.True(allowed.Accepted, allowed.Reason);

            w.Map.generatorDef = new MapGeneratorDef { defName = "Base_Player" };
            AcceptanceReport ground = worker.AllowsPlacing(w.Deck, cell, Rot4.North, w.Map);
            Assert.False(ground.Accepted);
            Assert.Contains("太空", ground.Reason);
        }

        [Fact]
        public void FoundationDeckCompletionAndRemoval_UpdateOwnershipThroughHarmony_AndRestoreSpace()
        {
            using var w = new World();
            EnsureShipsHarmony();
            CraftRecord station = w.CreateStation();
            MapComponent_CraftOwnership comp = w.Ownership();
            Assert.NotNull(comp);
            var cell = new IntVec3(5, 0, 5);
            Assert.Equal(-1, comp.GetOwnerCraftId(cell));

            w.CompleteDeck(cell);
            Assert.Same(w.Deck, w.Map.terrainGrid.TerrainAt(cell));
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(cell));

            w.RemoveDeck(cell);
            Assert.Same(w.Space, w.Map.terrainGrid.TerrainAt(cell));
            Assert.Equal(-1, comp.GetOwnerCraftId(cell));
        }

        [Fact]
        public void PendingShipOrderGoesToTargetCraft_ExistingDeckKeepsOwner_AndFacilityClaimsStation()
        {
            using var w = new World();
            EnsureShipsHarmony();
            CraftRecord station = w.CreateStation();
            CraftRecord ship = w.CreateShip();
            MapComponent_CraftOwnership comp = w.Ownership();

            var existing = new IntVec3(2, 0, 2);
            w.CompleteDeck(existing);
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(existing));

            // 活动船坞订单内的新船甲板：先待完工，完工归目标船，并清待完工记录。
            var shipCell = new IntVec3(5, 0, 5);
            Assert.True(comp.TryRecordPending(shipCell, ship.craftId, 1001, 7));
            w.CompleteDeck(shipCell);
            Assert.Equal(ship.craftId, comp.GetOwnerCraftId(shipCell));
            Assert.Null(comp.GetPendingAt(shipCell));

            // 既有归属的甲板不因新船待完工订单改属：陈旧待建只清记录，归属保持站。
            var staleOwned = new IntVec3(7, 0, 7);
            Assert.True(comp.TryRecordPending(staleOwned, ship.craftId, 1002, 7));
            comp.AssignCells(station.craftId, new[] { staleOwned });
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(staleOwned));
            w.CompleteDeck(staleOwned);
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(staleOwned));
            Assert.Null(comp.GetPendingAt(staleOwned));
            w.CompleteDeck(existing);
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(existing));

            // 船坞设施/通道占格始终归站，并清待建。
            var facilityCell = new IntVec3(6, 0, 6);
            Assert.True(comp.TryRecordPending(facilityCell, ship.craftId, 1003, 7));
            CraftOwnershipService.ClaimStationCells(w.Map, new[] { facilityCell });
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(facilityCell));
            Assert.Null(comp.GetPendingAt(facilityCell));
            CraftOwnershipService.ClaimStationCells(w.Map, new[] { existing });
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(existing));

            // 拆除才清格；船坞所有格清空不删除船籍。
            w.RemoveDeck(shipCell);
            Assert.Equal(-1, comp.GetOwnerCraftId(shipCell));
            Assert.Null(comp.GetPendingAt(shipCell));
            Assert.NotNull(w.Registry.Get(ship.craftId));
        }

        [Fact]
        public void PendingConstruction_ReleasesOnlyEdgeAdjacent_PrunesOnCut_AndSurvivesScribe()
        {
            using var w = new World();
            EnsureShipsHarmony();
            CraftRecord station = w.CreateStation();
            CraftRecord ship = w.CreateShip();
            MapComponent_CraftOwnership comp = w.Ownership();
            var anchor = new IntVec3(2, 0, 2);
            w.CompleteDeck(anchor);

            var adj1 = new IntVec3(3, 0, 2);
            var adj2 = new IntVec3(2, 0, 3);
            var diag = new IntVec3(3, 0, 3);
            var gap = new IntVec3(4, 0, 2);
            var far = new IntVec3(10, 0, 10);
            foreach (IntVec3 c in new[] { adj1, adj2, diag, gap, far })
                Assert.True(comp.TryRecordPendingConstruction(c, w.Deck.defName));

            Assert.Equal(new HashSet<IntVec3> { adj1, adj2 }, StationDeckExpansionService.GetReleasablePendingCells(w.Map).ToHashSet());
            // 斜角/隔一格不释放；孤立待建格被剪枝；连通链上的待建格保留。
            Assert.Equal(1, StationDeckExpansionService.PrunePendingConstruction(w.Map));
            Assert.False(StationDeckExpansionService.IsPending(w.Map, far));
            Assert.True(StationDeckExpansionService.IsPending(w.Map, diag));
            Assert.True(StationDeckExpansionService.IsPending(w.Map, gap));

            // 拆掉唯一锚点：其余待建格全部失去连通性，增量剪枝清空（不隔真空跳铺孤岛）。
            w.RemoveDeck(anchor);
            Assert.Empty(StationDeckExpansionService.GetPendingCells(w.Map));

            // 取消指定待建格只清该格。
            Assert.True(comp.TryRecordPendingConstruction(adj1, w.Deck.defName));
            Assert.True(comp.TryRecordPendingConstruction(adj2, w.Deck.defName, 7, ship.craftId));
            Assert.True(StationDeckExpansionService.CancelPending(w.Map, adj1));
            Assert.False(StationDeckExpansionService.IsPending(w.Map, adj1));
            Assert.True(StationDeckExpansionService.IsPending(w.Map, adj2));

            // Scribe 持久化：待建清单 + 已有归属 + 待完工订单往返保留（读档不丢、不造幽灵）。
            comp.AssignCells(station.craftId, new[] { new IntVec3(1, 0, 1) });
            Assert.True(comp.TryRecordPending(new IntVec3(1, 0, 2), ship.craftId, 555, 7));
            string path = Path.Combine(Path.GetTempPath(), "pfl-t7-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                Scribe.saver.InitSaving(path, "ownership");
                comp.ExposeData();
                Scribe.saver.FinalizeSaving();

                var map2 = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
                map2.uniqueID = 78;
                map2.info = new MapInfo { Size = new IntVec3(12, 1, 12) };
                map2.components = new List<MapComponent>();
                var loaded = new MapComponent_CraftOwnership(map2);
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.PostLoadInit;
                loaded.ExposeData();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.Equal(1, loaded.PendingConstructionCount);
                PendingDeckConstruction? restored = loaded.GetPendingConstruction(adj2);
                Assert.NotNull(restored);
                Assert.Equal(w.Deck.defName, restored!.defName);
                Assert.Equal(7, restored.shipyardId);
                Assert.Equal(ship.craftId, restored.craftId);
                Assert.Null(loaded.GetPendingConstruction(adj1));
                Assert.Equal(station.craftId, loaded.GetOwnerCraftId(new IntVec3(1, 0, 1)));
                PendingDeckOrder? restoredOrder = loaded.GetPendingAt(new IntVec3(1, 0, 2));
                Assert.NotNull(restoredOrder);
                Assert.Equal(ship.craftId, restoredOrder!.craftId);
                Assert.Equal(7, restoredOrder.shipyardId);
            }
            finally
            {
                Scribe.ForceStop();
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void StationDeckOwnership_DoesNotChangeOnPauseContactOrRegionEvents_AndFacilityCellStaysStation()
        {
            using var w = new World();
            EnsureShipsHarmony();
            CraftRecord station = w.CreateStation();
            CraftRecord ship = w.CreateShip();
            MapComponent_CraftOwnership comp = w.Ownership();
            var cell = new IntVec3(3, 0, 3);
            w.CompleteDeck(cell);
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(cell));

            // 暂停/接触/连通事件不是自动归属入口；没有任何公开写口能凭船坞区改属既有甲板。
            CraftOwnershipService.OnTerrainChanged(w.Map, cell, w.Deck, w.Deck);
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(cell));

            // 既有站板上的陈旧待完工订单不能把它改给船；只清待建记录。
            var stale = new IntVec3(5, 0, 5);
            comp.TryRecordPending(stale, ship.craftId, 2001, 9);
            comp.AssignCells(station.craftId, new[] { stale });
            CraftOwnershipService.OnTerrainChanged(w.Map, stale, w.Deck, w.Deck);
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(stale));
            Assert.Null(comp.GetPendingAt(stale));

            // 船坞设施/通道占格归站（即使原位待完工订单指向船）。
            var facility = new IntVec3(4, 0, 4);
            comp.TryRecordPending(facility, ship.craftId, 2002, 9);
            CraftOwnershipService.ClaimStationCells(w.Map, new[] { facility });
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(facility));
            Assert.Null(comp.GetPendingAt(facility));
        }

        [Fact]
        public void ShipsHarmony_Installs_T7FoundationAndDesignatorPatches()
        {
            EnsureShipsHarmony();
            Assert.NotNull(Harmony.GetPatchInfo(AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetFoundation))));
            Assert.NotNull(Harmony.GetPatchInfo(AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.RemoveFoundation))));
            Assert.NotNull(Harmony.GetPatchInfo(AccessTools.Method(typeof(Designator), nameof(Designator.DesignateMultiCell))));
            Assert.NotNull(Harmony.GetPatchInfo(AccessTools.Method(typeof(Designator_Build), nameof(Designator_Build.DesignateSingleCell))));
        }

        [Fact]
        public void ClearPendingOrders_ByShipyardOrCraft_ClearsOnlyPendingRecords_NotOwnership()
        {
            using var w = new World();
            EnsureShipsHarmony();
            CraftRecord station = w.CreateStation();
            CraftRecord ship = w.CreateShip();
            MapComponent_CraftOwnership comp = w.Ownership();
            var a = new IntVec3(3, 0, 3);
            var b = new IntVec3(4, 0, 4);
            var c = new IntVec3(5, 0, 5);
            Assert.True(comp.TryRecordPending(a, ship.craftId, 7001, 7));
            Assert.True(comp.TryRecordPending(b, ship.craftId, 7002, 8));
            Assert.True(comp.TryRecordPending(c, ship.craftId, 7003, 8));
            comp.AssignCells(station.craftId, new[] { c }); // 既有站属 + 陈旧待建记录

            // 待施工甲板格同样记录排队时的船坞/目标船，取消订单时一并清掉。
            var pa = new IntVec3(6, 0, 6);
            var pb = new IntVec3(7, 0, 7);
            var pc = new IntVec3(8, 0, 8);
            Assert.True(comp.TryRecordPendingConstruction(pa, w.Deck.defName, 7, ship.craftId));
            Assert.True(comp.TryRecordPendingConstruction(pb, w.Deck.defName, 8, ship.craftId));
            Assert.True(comp.TryRecordPendingConstruction(pc, w.Deck.defName));

            Assert.Equal(2, CraftOwnershipService.ClearPendingOrders(w.Map, shipyardId: 7));
            Assert.Null(comp.GetPendingAt(a));
            Assert.NotNull(comp.GetPendingAt(b));
            Assert.False(StationDeckExpansionService.IsPending(w.Map, pa));
            Assert.True(StationDeckExpansionService.IsPending(w.Map, pb));
            Assert.True(StationDeckExpansionService.IsPending(w.Map, pc));

            Assert.Equal(3, CraftOwnershipService.ClearPendingOrders(w.Map, craftId: ship.craftId));
            Assert.Null(comp.GetPendingAt(b));
            Assert.Null(comp.GetPendingAt(c));
            Assert.False(StationDeckExpansionService.IsPending(w.Map, pb));
            Assert.True(StationDeckExpansionService.IsPending(w.Map, pc)); // 非船坞排队的待建格不被误清
            Assert.Equal(station.craftId, comp.GetOwnerCraftId(c)); // 只清待建记录，不改既有归属

            Assert.Equal(1, CraftOwnershipService.ClearPendingOrders(w.Map));
            Assert.False(StationDeckExpansionService.IsPending(w.Map, pc));
        }
    }
}
