using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 飞船设计与装配的调试夹具/验收入口（仅 DevMode 调试菜单调用；不属于生产玩法）。
    /// 负责在现有游戏里准备一个可操作的最小场景：空间站站板 + 预制船坞 + 施工范围 + 样例新船设计 + 殖民者/材料，
    /// 并提供“按原版蓝图/框架流程铺新船甲板”的自动动作，用来验证 T01/T02 的自动归属与 T04 的设计器入口。
    /// </summary>
    public static class CraftFrameworkDebugActions
    {
        private const int EarthBodyId = 1;

        public static void CreateShipyardTestStation()
        {
            if (Current.Game == null) return;
            SpaceGameComp? sg = Current.Game.GetComponent<SpaceGameComp>();
            if (sg == null) { Messages.Message("SpaceGameComp 缺失。", MessageTypeDefOf.RejectInput, false); return; }

            CraftRegistry.Require();
            double r = SpaceConstants.PlanetRadiusMeters + 500_000.0;
            var pos = new DVector3(r, 0.0, 0.0);
            StationCreationResult created = StationCreationService.CreateStation(new StationCreationRequest
            {
                name = "T01 船坞测试站", width = 60, height = 60, position = pos, hasPosition = true,
                factionId = Faction.OfPlayer.loadID, initializeOwnership = false
            });
            if (!created.success) { Messages.Message("测试站创建失败：" + created.message, MessageTypeDefOf.RejectInput, false); return; }
            SpaceEntityGroup? group = sg.GetGroupById(created.groupId);
            group?.EnterCircularOrbit(Find.TickManager.TicksGame, EarthBodyId);
            Map? map = CraftRegistry.FindMap(created.mapId);
            if (map == null) { Messages.Message("测试站地图生成失败。", MessageTypeDefOf.RejectInput, false); return; }

            int cx = map.Center.x, cz = map.Center.z;
            // 站板：中央 24×24 普通甲板（自动归站；后面船坞区会覆盖右侧一部分，用来验证“原有站板保持原属”）。
            for (int x = cx - 12; x <= cx + 11; x++)
                for (int z = cz - 12; z <= cz + 11; z++)
                    map.terrainGrid.SetTerrain(new IntVec3(x, 0, z), TerrainDefOf.Concrete);

            CraftRegistry registry = CraftRegistry.Require();
            CraftRecord station = registry.EnsureBaseCraft(map);
            station.hullBounds = new Vector3(24f, 4f, 24f);
            station.dockingInterfaces.Add(new CraftPartInterfaceDef
            {
                // 放在站体西侧（-X），与右侧新船建造区错开；来船可落在站图左侧空域。
                id = "station-dock-x-", kind = CraftMountKind.Docking, x = -12f, y = 0f, z = 0f,
                normalX = -1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f,
                width = 2f, height = 2f, channelMinLength = 0.5f, channelMaxLength = 6f,
                supportsTraversable = true, supportsMechanical = true,
                sharePower = true, shareFuel = true
            });

            ThingDef? prefabDef = DefDatabase<ThingDef>.GetNamedSilentFail("PF_Shipyard_Prefab");
            if (prefabDef == null) { Messages.Message("缺少 PF_Shipyard_Prefab（船坞 Def 未加载）。", MessageTypeDefOf.RejectInput, false); return; }
            IntVec3 prefabCell = new IntVec3(cx - 4, 0, cz - 3);
            Thing prefab = ThingMaker.MakeThing(prefabDef);
            prefab.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(prefab, prefabCell, map, Rot4.North);

            ShipyardManager manager = ShipyardManager.Require();
            ShipyardRuntime? rt = manager.GetOnMap(map).FirstOrDefault();
            if (rt == null)
            {
                Messages.Message("预制船坞未注册到 ShipyardManager。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            // 施工范围从站板右侧延伸到图中空域；覆盖部分原有站板（不改写归站），其余为空域用于铺新船甲板。
            ShipyardRegion region = ShipyardRegion.FromRect(cx + 8, cz - 6, 14, 12);
            if (!manager.SetRegion(rt.shipyardId, region, out string regionReason))
                Log.Warning("[CraftDebug] SetRegion failed: " + regionReason);

            // 样例新船设计：6×6m 甲板、带 +X 对接端口；先只建船体，用于自动归属验收。
            CraftDesignStore store = CraftDesignStore.Require();
            CraftDesign design = store.CreateDraft(CraftKind.Ship, "T01 示范新船", 6, 6, hasMap: true);
            design.hull.defName = "";
            design.hull.bounds = new Vector3(6f, 4f, 6f);
            design.hull.interfaces.Add(new CraftPartInterfaceDef
            {
                id = "bow-dock", kind = CraftMountKind.Docking, x = 3f, y = 0f, z = 0f,
                normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f,
                width = 2f, height = 2f, channelMinLength = 0.5f, channelMaxLength = 4f,
                supportsTraversable = true, supportsMechanical = true,
                sharePower = true, shareFuel = true
            });
            for (int x = -3; x < 3; x++)
                for (int z = -3; z < 3; z++)
                    design.hullCells.Add(new CraftHullCell(x, z));
            CraftDesign saved = store.SaveDraft(design);

            bool started = manager.TryStartShipyard(rt.shipyardId, saved.designId, out string startReason);
            if (!started && !string.IsNullOrEmpty(startReason)) Log.Warning("[CraftDebug] StartShipyard: " + startReason);

            // 给船坞窗口/配给一点实物材料；殖民者用于快速走完蓝图→框架→完工流程。
            SpawnStock(map, ThingDefOf.Steel, 1500, new IntVec3(cx - 10, 0, cz - 10));
            ThingDef? comp = DefDatabase<ThingDef>.GetNamedSilentFail("ComponentIndustrial");
            if (comp != null) SpawnStock(map, comp, 200, new IntVec3(cx - 8, 0, cz - 10));
            if (!map.mapPawns.FreeColonistsSpawned.Any())
            {
                Pawn pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                GenSpawn.Spawn(pawn, new IntVec3(cx - 6, 0, cz - 6), map, Rot4.North);
            }

            SpaceMapGenerator.EnterPocketMap(map);
            Messages.Message("已创建船坞测试站：站板归站、预制船坞已放好并开工。用「铺新船甲板(蓝图→完工)」或手动铺甲板查看自动归属；船坞窗口可检查订单。", MessageTypeDefOf.TaskCompletion, false);
            Log.Message($"[CraftDebug] station craft={station.craftId} map={map.uniqueID} shipyard={rt.shipyardId} region={region.minX},{region.minZ} {region.width}x{region.height} design={saved.designId}");
        }

        private static void SpawnStock(Map map, ThingDef def, int count, IntVec3 cell)
        {
            if (def == null || count <= 0) return;
            Thing thing = ThingMaker.MakeThing(def);
            thing.stackCount = count;
            if (def.CanHaveFaction) thing.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(thing, cell, map);
        }

        /// <summary>在当前图的船坞施工范围内，选一块空域按原版蓝图/框架流程完成 6×6 新船甲板。</summary>
        public static void BuildSampleShipDeck()
        {
            Map? map = Find.CurrentMap;
            ShipyardManager? manager = ShipyardManager.Instance;
            if (map == null || manager == null) { Messages.Message("先创建船坞测试站。", MessageTypeDefOf.RejectInput, false); return; }
            ShipyardRuntime? rt = manager.GetOnMap(map).FirstOrDefault();
            if (rt == null || rt.layout.region == null) { Messages.Message("当前地图没有船坞。", MessageTypeDefOf.RejectInput, false); return; }
            CraftRecord? craft = rt.layout.craftId >= 0 ? CraftRegistry.Instance?.Get(rt.layout.craftId) : null;
            if (craft == null) { Messages.Message("船坞没有目标舰船，请先开工。", MessageTypeDefOf.RejectInput, false); return; }

            MapComponent_CraftOwnership? ownership = CraftOwnershipService.GetOrAdd(map);
            if (ownership == null) { Messages.Message("该地图不是可跟踪的太空地图。", MessageTypeDefOf.RejectInput, false); return; }
            Pawn? worker = map.mapPawns.FreeColonistsSpawned.FirstOrDefault();
            if (worker == null)
            {
                worker = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                IntVec3 spawn = FindStandableDeckCell(map) ?? map.Center;
                GenSpawn.Spawn(worker, spawn, map, Rot4.North);
            }

            // 在 region 内找一块 6×6：全部未归属、非甲板、无 Thing；优先靠近目标船原点。
            ShipyardRegion region = rt.layout.region;
            int bestX = int.MinValue, bestZ = int.MinValue;
            double bestScore = double.MaxValue;
            for (int x = region.minX; x <= region.minX + region.width - 6; x++)
            {
                for (int z = region.minZ; z <= region.minZ + region.height - 6; z++)
                {
                    bool ok = true;
                    for (int dx = 0; dx < 6 && ok; dx++)
                    {
                        for (int dz = 0; dz < 6; dz++)
                        {
                            var c = new IntVec3(x + dx, 0, z + dz);
                            if (c.x < 0 || c.z < 0 || c.x >= map.Size.x || c.z >= map.Size.z) { ok = false; break; }
                            if (!region.Contains(c) || ownership.GetOwnerCraftId(c) > 0 || ShipDeckRule.IsDeck(map.terrainGrid.TerrainAt(c)) ||
                                c.GetThingList(map).Count > 0) { ok = false; break; }
                        }
                    }
                    if (!ok) continue;
                    double score = Math.Pow(x + 2.5 - craft.originX, 2) + Math.Pow(z + 2.5 - craft.originZ, 2);
                    if (score < bestScore) { bestScore = score; bestX = x; bestZ = z; }
                }
            }
            if (bestX == int.MinValue)
            {
                Messages.Message("船坞施工范围内找不到 6×6 空域；请调整区域或清空占位。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            int built = 0, failed = 0;
            for (int dx = 0; dx < 6; dx++)
            {
                for (int dz = 0; dz < 6; dz++)
                {
                    var cell = new IntVec3(bestX + dx, 0, bestZ + dz);
                    Blueprint_Build? bp = GenConstruct.PlaceBlueprintForBuild(TerrainDefOf.Concrete, cell, map, Rot4.North, Faction.OfPlayer, null);
                    if (bp == null) { failed++; continue; }
                    if (bp.TryReplaceWithSolidThing(worker, out Thing created, out _) && created is Frame frame)
                    {
                        frame.CompleteConstruction(worker);
                        if (ShipDeckRule.IsDeck(map.terrainGrid.TerrainAt(cell))) built++;
                        else failed++;
                    }
                    else
                    {
                        failed++;
                    }
                }
            }
            int shipCells = ownership.GetCells(craft.craftId).Length;
            CraftRecord station = CraftRegistry.Require().EnsureBaseCraft(map);
            int stationCells = ownership.GetCells(station.craftId).Length;
            Messages.Message($"新船甲板流程完成：成功 {built} 格、失败 {failed} 格；目标船归属 {shipCells} 格、站体保留 {stationCells} 格。", MessageTypeDefOf.TaskCompletion, false);
            Log.Message($"[CraftDebug] BuildSampleShipDeck built={built} failed={failed} ship={craft.craftId}:{shipCells} station={station.craftId}:{stationCells} block=({bestX},{bestZ})");
        }

        private static IntVec3? FindStandableDeckCell(Map map)
        {
            foreach (IntVec3 c in map.AllCells)
                if (ShipDeckRule.IsDeck(map.terrainGrid.TerrainAt(c)) && c.Standable(map) && c.GetThingList(map).Count == 0)
                    return c;
            return null;
        }

        public static void InspectOwnership()
        {
            Map? map = Find.CurrentMap;
            if (map == null || Current.Game == null) return;
            MapComponent_CraftOwnership? ownership = map.GetComponent<MapComponent_CraftOwnership>();
            CraftRegistry? registry = CraftRegistry.Instance;
            Log.Message($"[CraftDebug] map={map.uniqueID} tracked={CraftMapRules.IsTrackedSpaceMap(map)} ownership={(ownership != null)} crafts={registry?.GetOnMap(map).Count ?? -1}");
            if (registry != null)
            {
                foreach (CraftRecord craft in registry.GetOnMap(map))
                {
                    int cells = ownership?.GetCells(craft.craftId).Length ?? 0;
                    Log.Message($"[CraftDebug] craft #{craft.craftId} {craft.name} kind={craft.kind} state={craft.state} base={craft.isBaseCraft} cells={cells} origin=({craft.originX},{craft.originZ}) yaw={craft.yawSteps} shipyard={craft.shipyardId} design={craft.designId}");
                }
            }
            ShipyardManager? manager = ShipyardManager.Instance;
            if (manager != null)
            {
                foreach (ShipyardRuntime rt in manager.GetOnMap(map))
                    Log.Message($"[CraftDebug] shipyard #{rt.shipyardId} started={rt.layout.isStarted} paused={rt.layout.isPaused} region={rt.layout.region.minX},{rt.layout.region.minZ} {rt.layout.region.width}x{rt.layout.region.height} order={rt.order?.status} craft={rt.layout.craftId}");
            }
        }

        public static void OpenShipDesignerSample()
        {
            if (Current.Game == null) return;
            ShipDesignerLauncher.ShowDebugSample("T04 调试装配样例");
        }

        public static void OpenCurrentShipyard()
        {
            Map? map = Find.CurrentMap;
            ShipyardManager? manager = ShipyardManager.Instance;
            ShipyardRuntime? rt = map == null || manager == null ? null : manager.GetOnMap(map).FirstOrDefault();
            if (rt == null) { Messages.Message("当前地图没有船坞。", MessageTypeDefOf.RejectInput, false); return; }
            ShipyardWindowLauncher.Open(manager!, rt.shipyardId);
        }

        public static void OpenPerformancePanel()
        {
            Map? map = Find.CurrentMap;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (map == null || registry == null) return;
            CraftRecord? craft = registry.GetOnMap(map)
                .OrderByDescending(c => c.kind != CraftKind.Station)
                .ThenByDescending(c => c.craftId)
                .FirstOrDefault();
            if (craft == null) { Messages.Message("当前图没有船籍；先创建船坞测试站。", MessageTypeDefOf.RejectInput, false); return; }
            CraftPerformanceWindowLauncher.Open(craft.craftId);
        }

        public static void OpenDockingPanel() => CraftDockingLauncher.Show();

        public static void UndockSampleShip()
        {
            Map? map = Find.CurrentMap;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (map == null || registry == null) return;
            CraftRecord? craft = registry.GetOnMap(map)
                .Where(c => !c.isBaseCraft && c.kind == CraftKind.Ship && c.mapId == map.uniqueID)
                .OrderByDescending(c => c.craftId).FirstOrDefault();
            if (craft == null) { Messages.Message("当前图没有可离坞的新船（先铺新船甲板）。", MessageTypeDefOf.RejectInput, false); return; }
            CraftDockResult result = CraftDockingService.Undock(craft.craftId);
            Log.Message($"[CraftDebug] Undock craft #{craft.craftId}: success={result.success} status={result.status} mapMode={result.mapMode} createdMap={result.createdMapId} msg={result.message}");
            if (result.success && result.createdMapId >= 0)
            {
                Map? newMap = CraftRegistry.FindMap(result.createdMapId);
                if (newMap != null) SpaceMapGenerator.EnterPocketMap(newMap);
            }
        }

        public static void DockSampleShipToStation()
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return;
            CraftRecord? station = null, visitor = null;
            foreach (CraftRecord c in registry.Crafts)
            {
                if (c.kind == CraftKind.Station && station == null) station = c;
            }
            if (station == null) { Messages.Message("没有空间站船籍。", MessageTypeDefOf.RejectInput, false); return; }
            foreach (CraftRecord c in registry.Crafts)
            {
                if (c.kind != CraftKind.Ship || c.isBaseCraft || c.mapId == station.mapId) continue;
                visitor = c;
                break;
            }
            if (visitor == null) { Messages.Message("没有已离坞的独立飞船可对接（先「离坞示范新船」）。", MessageTypeDefOf.RejectInput, false); return; }
            var request = new DockRequest { mode = DockMode.Traversable, allowMechanicalFallback = false };
            CraftDockResult result = CraftDockingService.Dock(station.craftId, visitor.craftId, request);
            Log.Message($"[CraftDebug] Dock host #{station.craftId} <- visitor #{visitor.craftId}: success={result.success} status={result.status} mode={result.mode} mapMode={result.mapMode} msg={result.message}");
            if (result.success)
            {
                Map? hostMap = CraftRegistry.FindMap(station.mapId);
                if (hostMap != null) SpaceMapGenerator.EnterPocketMap(hostMap);
            }
        }

        public static void OpenGroundCraftPanel()
        {
            Map? map = Find.CurrentMap;
            GroundCraftService? service = GroundCraftService.Instance;
            CompGroundCraftFacility? facility = service?.GetFacilitiesOnMap(map).FirstOrDefault();
            if (facility == null) { Messages.Message("当前图没有地表总装设施（建造 PF_GroundCraft_Foundry / FinalAssembly / LaunchPad 后再打开）。", MessageTypeDefOf.RejectInput, false); return; }
            GroundCraftWindowLauncher.Open(facility);
        }

        public static void EvaluateStationExpansion()
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? station = registry?.Crafts.FirstOrDefault(c => c.kind == CraftKind.Station);
            if (station == null) { Messages.Message("没有空间站船籍。", MessageTypeDefOf.RejectInput, false); return; }
            StationExpansionPreview preview = StationExpansionService.PreviewExpansion(station.craftId, 80, 80);
            Log.Message($"[CraftDebug] StationExpansion craft #{station.craftId} available={preview.available} status={preview.status} reason={preview.reason} current={preview.currentWidth}x{preview.currentHeight} requested={preview.requestedWidth}x{preview.requestedHeight} required={preview.requiredAssessments.Count}项");
            Messages.Message("主动扩图评估：" + (preview.available ? "可用" : "不可用") + " — " + preview.reason, MessageTypeDefOf.NeutralEvent, false);
        }

        public static void FocusFirstShipView()
        {
            Map? map = Find.CurrentMap;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (map == null || registry == null) return;
            CraftRecord? craft = registry.GetOnMap(map).OrderByDescending(c => c.kind != CraftKind.Station).FirstOrDefault();
            if (craft == null) { Messages.Message("当前图没有船籍。", MessageTypeDefOf.RejectInput, false); return; }
            ShipMapViewService.FocusCraft(craft.craftId);
        }
    }
}
