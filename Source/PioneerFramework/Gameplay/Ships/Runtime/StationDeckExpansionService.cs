using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// T7 站用甲板放置限制：只允许在受管的太空站/航天器地图上建造。
    /// 承重/桥面机制在 TerrainDef：terrainAffordanceNeeded=Bridgeable 才能铺在 Odyssey Space 上。
    /// </summary>
    public sealed class PlaceWorker_StationDeck : PlaceWorker
    {
        public override bool IsBuildDesignatorVisible(BuildableDef def)
            => CraftMapRules.IsTrackedSpaceMap(Find.CurrentMap);

        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map,
            Thing thingToIgnore = null, Thing thing = null)
        {
            if (!CraftMapRules.IsTrackedSpaceMap(map))
                return new AcceptanceReport("站用承重甲板只能建造在太空站/航天器地图内。");
            return AcceptanceReport.WasAccepted;
        }
    }

    /// <summary>
    /// T7 站用甲板首格/整片邻接施工与待施工清单（公开面给子模组调用）。
    ///
    /// 规则：
    /// · 四邻共边才算连通，斜角不算；只能从"已完工且可站、已归属"的甲板延伸。
    /// · 整片拖出时按 4 邻接洪泛：前缘立即走原版蓝图；其余连通格进入持久化待施工清单，
    ///   待相邻甲板完工时按共边顺序释放；不连通孤岛拒绝并提示"需要从现有甲板或通道延伸"。
    /// · 取消/拆除只对受影响格及邻接链做增量剪枝；读档后一次性补释放；不逐帧遍历全图。
    /// · 归属仍由 CraftOwnershipService 事件维护，本服务不改写已有归属。
    /// </summary>
    public static class StationDeckExpansionService
    {
        public const string StationDeckTag = StationDeckExpansionCore.StationDeckTag;
        public const string NoWorkCellReason = StationDeckExpansionCore.NoWorkCellReason;

        private static bool absorbingBlueprint;
        private static bool releasingPending;
        private static BatchState? activeBatch;

        private sealed class BatchState
        {
            public Designator_Build designator = null!;
            public int mapId;
            public string defName = "";
            public HashSet<IntVec3> releaseNow = new();
            public HashSet<IntVec3> queue = new();
            public HashSet<IntVec3> alreadyPending = new();
            public HashSet<IntVec3> rejected = new();
            public bool rejectionMessageShown;
        }

        private sealed class ExpansionContext
        {
            public Map map = null!;
            public MapComponent_CraftOwnership comp = null!;
            public HashSet<(int x, int z)> anchors = new();
            public HashSet<(int x, int z)> pending = new();
            public HashSet<(int x, int z)> inProgress = new();
        }

        // ── 公开查询/操作（子模组可用）──────────────────────────────────────

        public static bool IsStationDeckTerrain(TerrainDef? terrain)
            => terrain != null && terrain.HasTag(StationDeckTag);

        public static bool IsActiveMap(Map? map)
            => map != null && Current.Game != null && CraftMapRules.IsTrackedSpaceMap(map);

        /// <summary>当前地图待施工甲板清单（按 z,x 稳定排序的副本）。</summary>
        public static List<IntVec3> GetPendingCells(Map? map)
        {
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            return comp != null ? comp.GetPendingConstructionCells() : new List<IntVec3>();
        }

        public static bool IsPending(Map? map, IntVec3 cell)
        {
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            return comp != null && comp.HasPendingConstruction(cell);
        }

        /// <summary>取消一格待施工计划（只清待建记录，不产生/不删除任何蓝图或归属）。</summary>
        public static bool CancelPending(Map? map, IntVec3 cell)
        {
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || !comp.HasPendingConstruction(cell)) return false;
            return comp.ClearPendingConstruction(cell);
        }

        public static int CancelPending(Map? map, IEnumerable<IntVec3>? cells)
        {
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || cells == null) return 0;
            return comp.ClearPendingConstructions(cells);
        }

        /// <summary>该格是否可从现有甲板/已排队链延伸（true = 可放蓝图或排队；false = 明确原因）。</summary>
        public static bool CanExtendFrom(Map? map, IntVec3 cell, out string reason)
        {
            reason = "";
            if (!IsActiveMap(map) || map == null)
            {
                reason = "地图不是受管的太空站/航天器地图。";
                return false;
            }
            ExpansionContext? ctx = BuildContext(map);
            if (ctx == null)
            {
                reason = NoWorkCellReason;
                return false;
            }
            StationDeckPlacementAction action = StationDeckExpansionCore.DecideSingle(
                ToCoord(cell), ctx.anchors, ctx.pending, ctx.inProgress);
            if (action == StationDeckPlacementAction.Reject)
            {
                reason = NoWorkCellReason;
                return false;
            }
            return true;
        }

        /// <summary>待施工清单里此刻与已完工甲板共边、可释放蓝图的格（只读；不生成任何 Thing）。</summary>
        public static List<IntVec3> GetReleasablePendingCells(Map? map)
        {
            var result = new List<IntVec3>();
            if (!IsActiveMap(map) || map == null) return result;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || comp.PendingConstructionCount == 0) return result;
            ExpansionContext? ctx = BuildContext(map);
            if (ctx == null) return result;
            foreach ((int x, int z) coord in StationDeckExpansionCore.FindReleasable(ctx.pending, ctx.anchors))
                result.Add(new IntVec3(coord.x, 0, coord.z));
            return result;
        }

        /// <summary>剪掉失去连通性的待建格（斜角/拆断后不隔真空留孤岛）；返回清除数量。</summary>
        public static int PrunePendingConstruction(Map? map, IntVec3? excludeThingCell = null)
        {
            if (!IsActiveMap(map) || map == null) return 0;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || comp.PendingConstructionCount == 0) return 0;
            ExpansionContext? ctx = BuildContext(map, excludeThingCell);
            if (ctx == null) return 0;
            List<(int x, int z)> pruned = StationDeckExpansionCore.PruneDisconnected(ctx.pending, ctx.anchors, ctx.inProgress);
            int removed = 0;
            for (int i = 0; i < pruned.Count; i++)
                if (comp.ClearPendingConstruction(new IntVec3(pruned[i].x, 0, pruned[i].z))) removed++;
            return removed;
        }

        /// <summary>
        /// 释放待施工清单里所有已与完工甲板共边的格：用原版 GenConstruct.PlaceBlueprintForBuild 生成蓝图，
        /// 仍由 CraftOwnershipService 记录归属/待完工目标。返回成功释放数量。
        /// </summary>
        public static int ReleaseEligiblePending(Map? map)
        {
            if (!IsActiveMap(map) || map == null || releasingPending) return 0;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || comp.PendingConstructionCount == 0) return 0;
            ExpansionContext? ctx = BuildContext(map);
            if (ctx == null || ctx.pending.Count == 0) return 0;
            List<(int x, int z)> releasable = StationDeckExpansionCore.FindReleasable(ctx.pending, ctx.anchors);
            int released = 0;
            for (int i = 0; i < releasable.Count; i++)
            {
                var cell = new IntVec3(releasable[i].x, 0, releasable[i].z);
                PendingDeckConstruction? record = comp.GetPendingConstruction(cell);
                if (record == null) { comp.ClearPendingConstruction(cell); continue; }
                TerrainDef? terrain = DefDatabase<TerrainDef>.GetNamedSilentFail(record.defName);
                if (terrain == null)
                {
                    Log.Warning("[PFL T7] 待施工甲板格 (" + cell.x + "," + cell.z + ") 的地形 Def 缺失：" + record.defName + "；保留待建记录。");
                    continue;
                }
                if (!IsStationDeckTerrain(terrain))
                {
                    Log.Warning("[PFL T7] 待施工甲板格 (" + cell.x + "," + cell.z + ") 的地形未标记 StationDeckTag，不清退：" + record.defName + "；清除待建记录。");
                    comp.ClearPendingConstruction(cell);
                    continue;
                }
                AcceptanceReport check = GenConstruct.CanPlaceBlueprintAt(terrain, cell, Rot4.North, map, false, null, null, null, false, false, false);
                if (!check.Accepted)
                {
                    Log.Warning("[PFL T7] 待施工甲板格 (" + cell.x + "," + cell.z + ") 无法释放蓝图：" + check.Reason + "；清除待建记录。");
                    comp.ClearPendingConstruction(cell);
                    continue;
                }
                Faction? faction = Faction.OfPlayer;
                if (faction == null)
                {
                    Log.Error("[PFL T7] 无玩家阵营，无法释放待施工甲板蓝图；保留待建记录。");
                    continue;
                }
                releasingPending = true;
                try
                {
                    Blueprint_Build? blueprint = GenConstruct.PlaceBlueprintForBuild(terrain, cell, map, Rot4.North, faction, null, null, null, true);
                    if (blueprint == null)
                    {
                        Log.Warning("[PFL T7] 原版未为待施工格 (" + cell.x + "," + cell.z + ") 生成蓝图；保留待建记录。");
                        comp.TryRecordPendingConstruction(cell, record.defName, record.shipyardId, record.craftId);
                        continue;
                    }
                    comp.ClearPendingConstruction(cell);
                    released++;
                }
                catch (Exception e)
                {
                    Log.Warning("[PFL T7] 释放待施工蓝图异常（保留待建记录）：" + e.Message);
                    comp.TryRecordPendingConstruction(cell, record.defName, record.shipyardId, record.craftId);
                }
                finally
                {
                    releasingPending = false;
                }
            }
            return released;
        }

        /// <summary>读档后一次性补释放与剪枝（MapComponentTick 触发一次，不逐帧扫图）。</summary>
        internal static void ReconcileOnLoad(Map map)
        {
            if (!IsActiveMap(map)) return;
            PrunePendingConstruction(map);
            ReleaseEligiblePending(map);
        }

        // ── 设计器/蓝图事件入口（ShipsHarmony → CraftOwnershipService）────────

        internal static void BeginDesignationBatch(Designator_Build designator, IEnumerable<IntVec3> cells)
        {
            activeBatch = null;
            if (designator == null || cells == null) return;
            TerrainDef? terrain = designator.PlacingDef as TerrainDef;
            if (!IsStationDeckTerrain(terrain)) return;
            Map? map = designator.Map;
            if (!IsActiveMap(map) || map == null) return;
            var list = new List<IntVec3>();
            foreach (IntVec3 c in cells) list.Add(c);
            if (list.Count == 0) return;
            ExpansionContext? ctx = BuildContext(map);
            if (ctx == null) return;
            var coords = new List<(int x, int z)>(list.Count);
            for (int i = 0; i < list.Count; i++) coords.Add(ToCoord(list[i]));
            StationDeckBatchPlan plan = StationDeckExpansionCore.PlanBatch(coords, ctx.anchors, ctx.pending, ctx.inProgress);
            var state = new BatchState { designator = designator, mapId = map.uniqueID, defName = terrain!.defName ?? "" };
            for (int i = 0; i < plan.releaseNow.Count; i++) state.releaseNow.Add(new IntVec3(plan.releaseNow[i].x, 0, plan.releaseNow[i].z));
            for (int i = 0; i < plan.queue.Count; i++) state.queue.Add(new IntVec3(plan.queue[i].x, 0, plan.queue[i].z));
            for (int i = 0; i < plan.alreadyPending.Count; i++) state.alreadyPending.Add(new IntVec3(plan.alreadyPending[i].x, 0, plan.alreadyPending[i].z));
            for (int i = 0; i < plan.rejected.Count; i++) state.rejected.Add(new IntVec3(plan.rejected[i].x, 0, plan.rejected[i].z));
            activeBatch = state;
        }

        internal static void EndDesignationBatch(Designator_Build? designator)
        {
            if (activeBatch == null) return;
            if (designator == null || ReferenceEquals(activeBatch.designator, designator)) activeBatch = null;
        }

        /// <summary>Designator_Build.DesignateSingleCell 前缀：true = 走原版；false = 已排队/拒绝并跳过。</summary>
        internal static bool AllowDesignateSingleCell(Designator_Build designator, IntVec3 cell)
        {
            if (designator == null) return true;
            TerrainDef? terrain = designator.PlacingDef as TerrainDef;
            if (!IsStationDeckTerrain(terrain)) return true;
            Map? map = designator.Map;
            if (!IsActiveMap(map) || map == null) return true;

            BatchState? batch = activeBatch;
            if (batch != null && batch.mapId == map.uniqueID && ReferenceEquals(batch.designator, designator) &&
                (batch.releaseNow.Contains(cell) || batch.queue.Contains(cell) ||
                 batch.alreadyPending.Contains(cell) || batch.rejected.Contains(cell)))
            {
                if (batch.releaseNow.Contains(cell))
                {
                    map.GetComponent<MapComponent_CraftOwnership>()?.ClearPendingConstruction(cell);
                    return true;
                }
                if (batch.queue.Contains(cell))
                {
                    RecordPending(map, cell, batch.defName);
                    return false;
                }
                if (batch.alreadyPending.Contains(cell))
                {
                    RecordPending(map, cell, batch.defName);
                    return false;
                }
                if (!batch.rejectionMessageShown)
                {
                    batch.rejectionMessageShown = true;
                    ShowNoWorkCell();
                }
                return false;
            }

            ExpansionContext? ctx = BuildContext(map);
            if (ctx == null)
            {
                ShowNoWorkCell();
                return false;
            }
            StationDeckPlacementAction action = StationDeckExpansionCore.DecideSingle(
                ToCoord(cell), ctx.anchors, ctx.pending, ctx.inProgress);
            switch (action)
            {
                case StationDeckPlacementAction.ReleaseNow:
                    ctx.comp.ClearPendingConstruction(cell);
                    return true;
                case StationDeckPlacementAction.QueuePending:
                    RecordPending(map, cell, terrain!.defName ?? "");
                    return false;
                case StationDeckPlacementAction.AlreadyPending:
                    return false;
                default:
                    ShowNoWorkCell();
                    return false;
            }
        }

        /// <summary>
        /// 原版蓝图已生成后的邻接裁决（CraftOwnershipService.OnBlueprintPlaced 调用）：
        /// 返回 true = 该蓝图已被吸收（排队/拒绝并销毁），调用方不得再记录归属；
        /// 返回 false = 立即释放，继续原有归属/船坞待完工记录。
        /// </summary>
        internal static bool TryHandleBlueprintPlaced(Blueprint_Build blueprint, TerrainDef terrain)
        {
            if (blueprint == null || terrain == null || !IsStationDeckTerrain(terrain)) return false;
            if (absorbingBlueprint || releasingPending) return false;
            Map? map = blueprint.Map;
            if (!IsActiveMap(map) || map == null) return false;
            IntVec3 cell = blueprint.Position;

            BatchState? batch = activeBatch;
            if (batch != null && batch.mapId == map.uniqueID && batch.releaseNow.Contains(cell))
            {
                map.GetComponent<MapComponent_CraftOwnership>()?.ClearPendingConstruction(cell);
                return false;
            }

            ExpansionContext? ctx = BuildContext(map);
            if (ctx == null)
            {
                AbsorbBlueprint(blueprint);
                ShowNoWorkCell();
                return true;
            }
            StationDeckPlacementAction action = StationDeckExpansionCore.DecideSingle(
                ToCoord(cell), ctx.anchors, ctx.pending, ctx.inProgress);
            switch (action)
            {
                case StationDeckPlacementAction.ReleaseNow:
                    ctx.comp.ClearPendingConstruction(cell);
                    return false;
                case StationDeckPlacementAction.QueuePending:
                case StationDeckPlacementAction.AlreadyPending:
                    RecordPending(map, cell, terrain.defName ?? "");
                    AbsorbBlueprint(blueprint);
                    return true;
                default:
                    AbsorbBlueprint(blueprint);
                    ShowNoWorkCell();
                    return true;
            }
        }

        internal static void OnDeckCompleted(Map map, IntVec3 cell)
        {
            if (!IsActiveMap(map)) return;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || comp.PendingConstructionCount == 0) return;
            ReleaseEligiblePending(map);
        }

        internal static void OnDeckRemoved(Map map, IntVec3 cell)
        {
            if (!IsActiveMap(map)) return;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || comp.PendingConstructionCount == 0) return;
            comp.ClearPendingConstruction(cell);
            PrunePendingConstruction(map);
        }

        internal static bool IsAbsorbingBlueprint => absorbingBlueprint || releasingPending;

        internal static void OnDeckBlueprintOrFrameRemoved(Map map, IntVec3 cell, TerrainDef? removedTerrain)
        {
            if (absorbingBlueprint || releasingPending) return;
            if (!IsActiveMap(map)) return;
            if (!IsStationDeckTerrain(removedTerrain)) return;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || comp.PendingConstructionCount == 0) return;
            PrunePendingConstruction(map, cell);
        }

        // ── 内部辅助 ───────────────────────────────────────────────────────

        private static void RecordPending(Map map, IntVec3 cell, string defName)
        {
            if (string.IsNullOrEmpty(defName)) return;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null) comp = CraftOwnershipService.GetOrAdd(map);
            if (comp == null) return;
            bool inShipyard = ShipyardDirectory.TryFindActiveShipyardAt(map, cell, out int shipyardId, out int craftId);
            comp.TryRecordPendingConstruction(cell, defName, inShipyard ? shipyardId : -1, inShipyard ? craftId : -1);
        }

        private static void AbsorbBlueprint(Blueprint_Build blueprint)
        {
            absorbingBlueprint = true;
            try
            {
                blueprint.Destroy(DestroyMode.Vanish);
            }
            finally
            {
                absorbingBlueprint = false;
            }
        }

        private static void ShowNoWorkCell()
        {
            if (Current.Game == null) return;
            Messages.Message(StationDeckExpansionCore.NoWorkCellReason, MessageTypeDefOf.RejectInput, false);
        }

        private static (int x, int z) ToCoord(IntVec3 c) => (c.x, c.z);

        /// <summary>已完工可站甲板：甲板地形 + 可通行 + 无不可通行建筑（蓝图/框架不算阻断）。</summary>
        public static bool IsCompletedWorkDeck(Map map, IntVec3 cell)
        {
            if (map == null || map.terrainGrid == null) return false;
            TerrainDef? terrain = map.terrainGrid.TerrainAt(cell);
            if (terrain == null || !ShipDeckRule.IsDeck(terrain) || terrain.passability == Traversability.Impassable) return false;
            if (map.thingGrid != null)
            {
                List<Thing> things = map.thingGrid.ThingsListAt(cell);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null || t.Destroyed || t is Blueprint || t is Frame) continue;
                    if (t.def.passability == Traversability.Impassable) return false;
                }
            }
            return true;
        }

        private static ExpansionContext? BuildContext(Map map, IntVec3? excludeThingCell = null)
        {
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null) comp = CraftOwnershipService.GetOrAdd(map);
            if (comp == null) return null;
            var ctx = new ExpansionContext { map = map, comp = comp };
            foreach (IntVec3 c in comp.AllOwnedCells)
                if (IsCompletedWorkDeck(map, c)) ctx.anchors.Add(ToCoord(c));
            foreach (IntVec3 c in comp.GetPendingConstructionCells()) ctx.pending.Add(ToCoord(c));
            if (map.listerThings != null)
            {
                List<Thing> all = map.listerThings.AllThings;
                for (int i = 0; i < all.Count; i++)
                {
                    Thing t = all[i];
                    if (t == null || t.Destroyed) continue;
                    if (excludeThingCell.HasValue && t.Position == excludeThingCell.Value) continue;
                    if (t is Blueprint_Build bb)
                    {
                        if (bb.def?.entityDefToBuild is TerrainDef td && IsStationDeckTerrain(td))
                            ctx.inProgress.Add(ToCoord(bb.Position));
                    }
                    else if (t is Frame f)
                    {
                        if (f.def?.entityDefToBuild is TerrainDef ft && IsStationDeckTerrain(ft))
                            ctx.inProgress.Add(ToCoord(f.Position));
                    }
                }
            }
            return ctx;
        }
    }
}
