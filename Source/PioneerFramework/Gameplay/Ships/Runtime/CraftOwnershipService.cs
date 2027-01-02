using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>原版普通甲板/专用船用地板的判据（只用于太空站/航天器地图；殖民地地图不走本系统）。</summary>
    public static class ShipDeckRule
    {
        private static readonly HashSet<string> DeckDefNames = new(StringComparer.Ordinal)
        {
            "Concrete", "PavedTile", "SterileTile", "MetalTile", "TileGranite", "TileLimestone",
            "TileMarble", "TileSlate", "TileSandstone", "PFL_ShipFloor", "PFL_ShipDeck", "Substructure"
        };

        public static bool IsDeck(TerrainDef? terrain)
        {
            if (terrain == null) return false;
            if (terrain.natural || terrain.IsWater) return false;
            if (string.Equals(terrain.defName, "Space", StringComparison.Ordinal)) return false;
            if (terrain.passability == Traversability.Impassable) return false;
            if (terrain.IsFloor || terrain.isFoundation) return true;
            return DeckDefNames.Contains(terrain.defName);
        }
    }

    public static class CraftMapRules
    {
        public static bool IsTrackedSpaceMap(Map? map)
        {
            if (map == null) return false;
            if (map.Parent is SpacecraftMapParent || map.Parent is SpaceStationMapParent) return true;
            string gen = map.generatorDef?.defName ?? "";
            return gen == "PF_SpacePocket" || gen.StartsWith("PF_Spacecraft", StringComparison.Ordinal) ||
                   gen.StartsWith("PF_RocketCabin", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// 自动归属运行时入口：由原版地形/蓝图/框架事件驱动，不提供玩家手动划区。
    /// 事件只改受影响格/受影响订单；读档初始化才做一次地图扫描。
    /// </summary>
    public static class CraftOwnershipService
    {
        private static readonly ConditionalWeakTable<Blueprint, object> convertingBlueprints = new();
        private static readonly ConditionalWeakTable<Frame, object> completingFrames = new();
        private static readonly object Marker = new();

        public static MapComponent_CraftOwnership? GetOrAdd(Map? map)
        {
            if (map == null || !CraftMapRules.IsTrackedSpaceMap(map) || Current.Game == null) return null;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp != null) { comp.EnsureInitialized(); return comp; }
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return null;
            registry.EnsureBaseCraft(map);
            comp = new MapComponent_CraftOwnership(map);
            map.components.Add(comp);
            comp.InitializeMapOwnership(true);
            return comp;
        }

        public static void InitializeLoadedMap(MapComponent_CraftOwnership comp)
        {
            if (comp == null || Current.Game == null) return;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return;
            comp.InitializeMapOwnership(true);
        }

        public static void ReconcileLoadedMaps()
        {
            if (Current.Game == null || Find.Maps == null) return;
            for (int i = 0; i < Find.Maps.Count; i++)
            {
                Map map = Find.Maps[i];
                if (!CraftMapRules.IsTrackedSpaceMap(map)) continue;
                GetOrAdd(map);
            }
        }

        public static int GetOwnerCraftId(Map map, IntVec3 cell)
        {
            MapComponent_CraftOwnership? comp = GetOrAdd(map);
            return comp != null ? comp.GetOwnerCraftId(cell) : -1;
        }

        public static IntVec3[] GetCells(Map map, int craftId)
        {
            MapComponent_CraftOwnership? comp = GetOrAdd(map);
            return comp != null ? comp.GetCells(craftId) : Array.Empty<IntVec3>();
        }

        public static CraftRecord? GetCraftAt(Map map, IntVec3 cell)
        {
            int craftId = GetOwnerCraftId(map, cell);
            return craftId > 0 ? CraftRegistry.Instance?.Get(craftId) : null;
        }

        public static void RemoveCraftCells(Map map, int craftId)
        {
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            comp?.RemoveCraftCells(craftId);
        }

        // ── 受控事务写口（阶段二 2026-12-27：永久并入/主动分离）──────────────
        // 玩家主动下达的并入/分离不是自动归属事件：必须显式校验归属后再整批写入，失败时不留下部分转移。

        private static MapComponent_CraftOwnership? GetWritableComponent(Map? map, out string error)
        {
            error = "";
            if (map == null) { error = "地图未加载。"; return null; }
            if (Current.Game == null) { error = "不在游戏内。"; return null; }
            if (!CraftMapRules.IsTrackedSpaceMap(map))
            {
                error = $"地图 {map.uniqueID} 不是受管的航天器/空间站地图。";
                return null;
            }
            MapComponent_CraftOwnership? comp = GetOrAdd(map);
            if (comp == null) error = $"地图 {map.uniqueID} 无法取得归属组件。";
            return comp;
        }

        /// <summary>只读读取本图待完工甲板订单快照（副本，不暴露内部对象）。</summary>
        public static List<PendingDeckOrder> GetPendingOrders(Map? map)
        {
            var result = new List<PendingDeckOrder>();
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null) return result;
            foreach (PendingDeckOrder pending in comp.PendingOrders)
            {
                if (pending == null) continue;
                result.Add(new PendingDeckOrder
                {
                    cell = pending.cell,
                    blueprintThingId = pending.blueprintThingId,
                    craftId = pending.craftId,
                    shipyardId = pending.shipyardId
                });
            }
            return result;
        }

        /// <summary>
        /// 给 craftId 明确指派若干格归属（新图/受控事务用）：全部格须在图内且未被其他船占用，否则整批拒绝。
        /// 返回实际落在图内并归属 craftId 的格数。
        /// </summary>
        public static bool TryAssignCells(Map? map, int craftId, IEnumerable<IntVec3>? cells, out int assigned, out string error)
        {
            assigned = 0;
            error = "";
            if (craftId <= 0) { error = "目标船籍无效。"; return false; }
            MapComponent_CraftOwnership? comp = GetWritableComponent(map, out error);
            if (comp == null) return false;
            var list = new List<IntVec3>();
            var seen = new HashSet<IntVec3>();
            if (cells != null) foreach (IntVec3 c in cells) if (seen.Add(c)) list.Add(c);
            if (list.Count == 0) { error = "没有要指派归属的格。"; return false; }
            foreach (IntVec3 c in list)
            {
                if (c.x < 0 || c.z < 0 || c.x >= map!.Size.x || c.z >= map.Size.z)
                {
                    error = $"格 ({c.x},{c.z}) 越出地图 {map.uniqueID} 边界 {map.Size.x}x{map.Size.z}。";
                    return false;
                }
                int owner = comp.GetOwnerCraftId(c);
                if (owner > 0 && owner != craftId)
                {
                    error = $"格 ({c.x},{c.z}) 已归属航天器 #{owner}，不覆盖他人归属。";
                    return false;
                }
            }
            assigned = comp.AssignCells(craftId, list);
            return true;
        }

        /// <summary>清除若干格的归属（只允许清除 craftId 自己或无人认领的格）；返回实际清除格数。</summary>
        public static bool TryRemoveCraftCells(Map? map, int craftId, IEnumerable<IntVec3>? cells, out int removed, out string error)
        {
            removed = 0;
            error = "";
            if (craftId <= 0) { error = "船籍无效。"; return false; }
            MapComponent_CraftOwnership? comp = GetWritableComponent(map, out error);
            if (comp == null) return false;
            var list = new List<IntVec3>();
            var seen = new HashSet<IntVec3>();
            if (cells != null) foreach (IntVec3 c in cells) if (seen.Add(c)) list.Add(c);
            foreach (IntVec3 c in list)
            {
                int owner = comp.GetOwnerCraftId(c);
                if (owner > 0 && owner != craftId)
                {
                    error = $"格 ({c.x},{c.z}) 归属航天器 #{owner}，不是 #{craftId}；拒绝移除他人归属。";
                    return false;
                }
            }
            removed = comp.RemoveCells(list);
            return true;
        }

        /// <summary>
        /// 把原归 fromCraftId 的指定格转归 toCraftId：先逐格核对当前归属，任一不符即整批拒绝（不做部分转移）。
        /// </summary>
        public static bool TryReassignCraftCells(Map? map, int fromCraftId, int toCraftId, IEnumerable<IntVec3>? cells, out string error)
        {
            error = "";
            if (fromCraftId <= 0 || toCraftId <= 0 || fromCraftId == toCraftId)
            {
                error = "来源/目标船籍无效或相同。";
                return false;
            }
            MapComponent_CraftOwnership? comp = GetWritableComponent(map, out error);
            if (comp == null) return false;
            var list = new List<IntVec3>();
            var seen = new HashSet<IntVec3>();
            if (cells != null) foreach (IntVec3 c in cells) if (seen.Add(c)) list.Add(c);
            if (list.Count == 0) { error = "没有要重归属的甲板格。"; return false; }
            foreach (IntVec3 c in list)
            {
                if (c.x < 0 || c.z < 0 || c.x >= map!.Size.x || c.z >= map.Size.z)
                {
                    error = $"甲板格 ({c.x},{c.z}) 越出地图 {map.uniqueID} 边界。";
                    return false;
                }
                int owner = comp.GetOwnerCraftId(c);
                if (owner != fromCraftId)
                {
                    error = $"甲板格 ({c.x},{c.z}) 当前归属航天器 #{owner}（期望来源 #{fromCraftId}）；归属数据不一致，已中止且未做部分转移。";
                    return false;
                }
            }
            int moved = comp.ReassignCraftCells(fromCraftId, toCraftId, list);
            if (moved != list.Count)
            {
                error = $"甲板归属转移数量不一致（期望 {list.Count}，实际 {moved}）。";
                return false;
            }
            return true;
        }

        /// <summary>DockCell 便捷重载（合并/分离纯核规划产出直接可用）。</summary>
        public static bool TryReassignCraftCells(Map? map, int fromCraftId, int toCraftId, IReadOnlyList<DockCell>? cells, out string error)
        {
            var converted = new List<IntVec3>();
            if (cells != null) foreach (DockCell c in cells) converted.Add(new IntVec3(c.x, 0, c.z));
            return TryReassignCraftCells(map, fromCraftId, toCraftId, converted, out error);
        }

        /// <summary>把 fromCraftId 的待完工甲板订单转给 toCraftId（蓝图/框架留在原格原图）。</summary>
        public static bool TryReassignPendingOrders(Map? map, int fromCraftId, int toCraftId, out int moved, out string error)
        {
            moved = 0;
            error = "";
            if (fromCraftId <= 0 || toCraftId <= 0 || fromCraftId == toCraftId)
            {
                error = "来源/目标船籍无效或相同。";
                return false;
            }
            MapComponent_CraftOwnership? comp = GetWritableComponent(map, out error);
            if (comp == null) return false;
            moved = comp.ReassignPendingOrders(fromCraftId, toCraftId);
            return true;
        }

        // ── 自动归属事件 ────────────────────────────────────────────────

        public static void OnTerrainChanged(Map map, IntVec3 cell, TerrainDef? oldTerrain, TerrainDef? newTerrain)
        {
            if (map == null || !CraftMapRules.IsTrackedSpaceMap(map)) return;
            if (cell.x < 0 || cell.z < 0 || cell.x >= map.Size.x || cell.z >= map.Size.z) return;
            bool oldDeck = ShipDeckRule.IsDeck(oldTerrain);
            bool newDeck = ShipDeckRule.IsDeck(newTerrain);
            // 纯真空/非甲板互换且尚无归属组件时不得创建组件或扫图（地图生成铺 Space 的高频路径）。
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null)
            {
                if (!oldDeck && !newDeck) return;
                comp = GetOrAdd(map);
            }
            else
            {
                comp.EnsureInitialized();
            }
            CraftRegistry? registry = CraftRegistry.Instance;
            if (comp == null || registry == null) return;
            int owner = comp.GetOwnerCraftId(cell);
            PendingDeckOrder? pending = comp.GetPendingAt(cell);
            CraftRecord? ownerRecord = owner > 0 ? registry.Get(owner) : null;
            OwnershipTarget current = ownerRecord == null ? OwnershipTarget.None
                : CraftCapabilityService.Has(ownerRecord, CraftCapabilities.PrimaryMapKeeper)
                    ? OwnershipTarget.Station : OwnershipTarget.Craft;
            var query = new OwnershipQuery
            {
                situation = OwnershipSituation.TerrainChanged,
                isSpaceMap = true,
                isDeck = newDeck,
                wasDeck = oldDeck,
                current = current,
                pendingShipOrder = pending != null,
                shipyardStarted = pending != null,
                inShipyardBuildRegion = pending != null
            };
            OwnershipDecision decision = CraftOwnershipRules.Decide(query);
            if (newDeck)
            {
                comp.ClearPendingConstruction(cell);
                if (decision.changed)
                {
                    if (decision.target == OwnershipTarget.Station)
                    {
                        CraftRecord station = registry.EnsureBaseCraft(map);
                        comp.AssignCell(station.craftId, cell);
                        comp.ClearPendingAt(cell);
                    }
                    else if (decision.target == OwnershipTarget.Craft && pending != null)
                    {
                        CraftRecord? target = registry.Get(pending.craftId);
                        if (target != null)
                        {
                            comp.AssignCell(target.craftId, cell);
                            comp.ClearPendingAt(cell);
                            target.state = target.state == CraftState.Designing ? CraftState.UnderConstruction : target.state;
                        }
                        else
                        {
                            // 目标船籍缺失：不保留指向已删船籍的待完工记录；按规则归站（与旧行为一致）。
                            comp.ClearPendingAt(cell);
                            CraftRecord station = registry.EnsureBaseCraft(map);
                            comp.AssignCell(station.craftId, cell);
                        }
                    }
                }
                else if (decision.clearPending)
                {
                    // 既有甲板延续原属；陈旧待建记录只清记录，不产生幽灵格也不改属。
                    comp.ClearPendingAt(cell);
                }
                StationDeckExpansionService.OnDeckCompleted(map, cell);
                return;
            }
            // 非甲板：只有原先有归属的格才移除；拆除清格 + 清理待建；取消蓝图/订单不清已归属甲板。
            if (owner > 0)
                comp.RemoveCell(cell);
            if (pending != null)
                comp.ClearPendingAt(cell);
            if (oldDeck || comp.HasPendingConstruction(cell))
                StationDeckExpansionService.OnDeckRemoved(map, cell);
        }

        public static void OnBlueprintPlaced(Blueprint_Build blueprint)
        {
            if (blueprint == null || blueprint.Map == null) return;
            Map map = blueprint.Map;
            if (!CraftMapRules.IsTrackedSpaceMap(map)) return;
            BuildableDef buildable = blueprint.def?.entityDefToBuild;
            if (buildable is not TerrainDef terrain) return;
            // T7：站用甲板蓝图先过邻接裁决；被吸收（排队/拒绝）则不再记录归属。
            if (StationDeckExpansionService.TryHandleBlueprintPlaced(blueprint, terrain)) return;
            if (!ShipDeckRule.IsDeck(terrain)) return;
            MapComponent_CraftOwnership? comp = GetOrAdd(map);
            CraftRegistry? registry = CraftRegistry.Instance;
            if (comp == null || registry == null) return;
            IntVec3 cell = blueprint.Position;
            if (comp.GetOwnerCraftId(cell) > 0) return;
            if (comp.GetPendingAt(cell) != null) return;
            bool found = ShipyardDirectory.TryFindActiveShipyardAt(map, cell, out int shipyardId, out int craftId);
            var query = new OwnershipQuery
            {
                situation = OwnershipSituation.BlueprintPlaced,
                isSpaceMap = true,
                isDeck = true,
                current = OwnershipTarget.None,
                blueprintTargetsDeck = true,
                shipyardStarted = found,
                inShipyardBuildRegion = found
            };
            OwnershipDecision decision = CraftOwnershipRules.Decide(query);
            if (decision.target != OwnershipTarget.Craft) return;
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null) return;
            comp.TryRecordPending(cell, craftId, blueprint.thingIDNumber, shipyardId);
            if (craft.state == CraftState.Designing || craft.state == CraftState.Ready)
                craft.state = CraftState.UnderConstruction;
        }

        public static void OnBlueprintDespawning(Blueprint blueprint)
        {
            if (blueprint == null) return;
            if (convertingBlueprints.TryGetValue(blueprint, out _)) return;
            Map? map = blueprint.Map;
            if (map == null) return;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            comp?.ClearPendingAt(blueprint.Position);
            if (!StationDeckExpansionService.IsAbsorbingBlueprint)
                StationDeckExpansionService.OnDeckBlueprintOrFrameRemoved(map, blueprint.Position, blueprint.def?.entityDefToBuild as TerrainDef);
        }

        public static void OnFrameDespawning(Frame frame)
        {
            if (frame == null) return;
            if (completingFrames.TryGetValue(frame, out _)) return;
            Map? map = frame.Map;
            if (map == null) return;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            comp?.ClearPendingAt(frame.Position);
            if (!StationDeckExpansionService.IsAbsorbingBlueprint)
                StationDeckExpansionService.OnDeckBlueprintOrFrameRemoved(map, frame.Position, frame.def?.entityDefToBuild as TerrainDef);
        }

        /// <summary>
        /// T7：按船坞/目标船清除待完工甲板订单与待施工甲板格（船坞订单取消/关闭时由子模组调用；只清待建，不改既有归属）。
        /// 同时清理排队时带同一 shipyardId/craftId 的待施工格，防止取消订单后仍按站板释放。
        /// shipyardId/craftId 传 -1 表示不按该维度过滤；返回清除条数。
        /// </summary>
        public static int ClearPendingOrders(Map? map, int shipyardId = -1, int craftId = -1)
        {
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null) return 0;
            var stale = new List<IntVec3>();
            foreach (PendingDeckOrder pending in comp.PendingOrders)
            {
                if (pending == null) continue;
                if (shipyardId >= 0 && pending.shipyardId != shipyardId) continue;
                if (craftId >= 0 && pending.craftId != craftId) continue;
                stale.Add(pending.cell);
            }
            int cleared = 0;
            foreach (IntVec3 cell in stale)
                if (comp.ClearPendingAt(cell)) cleared++;
            var staleConstruction = new List<IntVec3>();
            foreach (PendingDeckConstruction pending in comp.PendingConstructions)
            {
                if (pending == null) continue;
                if (shipyardId >= 0 && pending.shipyardId != shipyardId) continue;
                if (craftId >= 0 && pending.craftId != craftId) continue;
                staleConstruction.Add(pending.cell);
            }
            foreach (IntVec3 cell in staleConstruction)
                if (comp.ClearPendingConstruction(cell)) cleared++;
            return cleared;
        }

        public static void MarkBlueprintConverting(Blueprint blueprint)
        {
            if (blueprint != null) convertingBlueprints.AddOrUpdate(blueprint, Marker);
        }

        public static void ClearBlueprintConverting(Blueprint blueprint)
        {
            if (blueprint != null) convertingBlueprints.Remove(blueprint);
        }

        public static void MarkFrameCompleting(Frame frame)
        {
            if (frame != null) completingFrames.AddOrUpdate(frame, Marker);
        }

        public static void ClearFrameCompleting(Frame frame)
        {
            if (frame != null) completingFrames.Remove(frame);
        }

        /// <summary>船坞设施/施工通道建筑落成或读档恢复时调用：占格强制归空间站。</summary>
        public static void ClaimStationCells(Thing thing)
        {
            if (thing == null || thing.Map == null || thing.Destroyed) return;
            Map map = thing.Map;
            if (!CraftMapRules.IsTrackedSpaceMap(map)) return;
            MapComponent_CraftOwnership? comp = GetOrAdd(map);
            CraftRegistry? registry = CraftRegistry.Instance;
            if (comp == null || registry == null) return;
            CraftRecord station = registry.EnsureBaseCraft(map);
            foreach (IntVec3 cell in thing.OccupiedRect().Cells)
            {
                if (cell.x < 0 || cell.z < 0 || cell.x >= map.Size.x || cell.z >= map.Size.z) continue;
                comp.ClearPendingAt(cell);
                comp.AssignCell(station.craftId, cell);
            }
        }

        public static void ClaimStationCells(Map map, IEnumerable<IntVec3> cells)
        {
            if (map == null || cells == null || !CraftMapRules.IsTrackedSpaceMap(map)) return;
            MapComponent_CraftOwnership? comp = GetOrAdd(map);
            CraftRegistry? registry = CraftRegistry.Instance;
            if (comp == null || registry == null) return;
            CraftRecord station = registry.EnsureBaseCraft(map);
            foreach (IntVec3 cell in cells)
            {
                if (cell.x < 0 || cell.z < 0 || cell.x >= map.Size.x || cell.z >= map.Size.z) continue;
                comp.ClearPendingAt(cell);
                comp.AssignCell(station.craftId, cell);
            }
        }
    }
}
