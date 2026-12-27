using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>存档中每艘船在本图的格集合（稀疏；运行时另建紧凑 ushort[] 索引）。</summary>
    public sealed class CraftCellSet : IExposable
    {
        public int craftId;
        public List<IntVec3> cells = new();

        public void ExposeData()
        {
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Collections.Look(ref cells, "cells", LookMode.Value);
            if (cells == null) cells = new List<IntVec3>();
        }
    }

    /// <summary>已下达但尚未完工的新船甲板订单（按格记录目标舰船；取消/完工/读档时清理）。</summary>
    public sealed class PendingDeckOrder : IExposable
    {
        public int blueprintThingId = -1;
        public IntVec3 cell;
        public int craftId = -1;
        public int shipyardId = -1;

        public void ExposeData()
        {
            Scribe_Values.Look(ref blueprintThingId, "blueprintThingId", -1);
            Scribe_Values.Look(ref cell, "cell");
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref shipyardId, "shipyardId", -1);
        }
    }

    /// <summary>
    /// 单张地图的甲板归属事实源。持久化每船格集合；运行时维护 compact ushort[] 索引，
    /// 单格增删 O(1)，结构变化才重建（不逐 Tick 扫图、不为每格建对象）。
    /// </summary>
    public sealed class MapComponent_CraftOwnership : MapComponent
    {
        private readonly Dictionary<int, HashSet<IntVec3>> cellsByCraft = new();
        private readonly Dictionary<IntVec3, PendingDeckOrder> pendingByCell = new();
        private List<CraftCellSet> savedSets = new();
        private List<PendingDeckOrder> savedPending = new();

        private ushort[]? grid;
        private readonly List<int> slotCraftIds = new();
        private readonly Dictionary<int, ushort> slotByCraft = new();
        private bool initialized;
        private bool loaded;

        public MapComponent_CraftOwnership(Map map) : base(map) { }

        public int MapId => map.uniqueID;

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                SyncSaved();
            }
            Scribe_Collections.Look(ref savedSets, "craftCellSets", LookMode.Deep);
            Scribe_Collections.Look(ref savedPending, "pendingDeckOrders", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                savedSets ??= new List<CraftCellSet>();
                savedPending ??= new List<PendingDeckOrder>();
                cellsByCraft.Clear();
                pendingByCell.Clear();
                foreach (CraftCellSet set in savedSets)
                {
                    if (set == null || set.craftId <= 0) continue;
                    if (!cellsByCraft.TryGetValue(set.craftId, out HashSet<IntVec3>? cells))
                    {
                        cells = new HashSet<IntVec3>();
                        cellsByCraft[set.craftId] = cells;
                    }
                    foreach (IntVec3 c in set.cells)
                        if (InBounds(c)) cells.Add(c);
                }
                foreach (PendingDeckOrder pending in savedPending)
                {
                    if (pending == null || !InBounds(pending.cell)) continue;
                    pendingByCell[pending.cell] = pending;
                }
                loaded = true;
                RebuildCache();
            }
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            CraftOwnershipService.InitializeLoadedMap(this);
        }

        private bool InBounds(IntVec3 c)
            => c.x >= 0 && c.z >= 0 && c.x < map.Size.x && c.z < map.Size.z;

        public void EnsureInitialized()
        {
            if (initialized) return;
            CraftOwnershipService.InitializeLoadedMap(this);
        }

        internal void InitializeMapOwnership(bool assignExistingDecks)
        {
            if (initialized) return;
            if (Current.Game != null)
            {
                CraftRegistry? registry = CraftRegistry.Instance;
                if (registry != null)
                {
                    CraftRecord baseCraft = registry.EnsureBaseCraft(map);
                    if (assignExistingDecks)
                    {
                        for (int z = 0; z < map.Size.z; z++)
                        {
                            for (int x = 0; x < map.Size.x; x++)
                            {
                                var cell = new IntVec3(x, 0, z);
                                if (GetOwnerCraftId(cell) > 0) continue;
                                if (!ShipDeckRule.IsDeck(map.terrainGrid.TerrainAt(cell))) continue;
                                AssignCell(baseCraft.craftId, cell);
                            }
                        }
                    }
                }
            }
            CleanStalePending();
            initialized = true;
        }

        private void CleanStalePending()
        {
            if (pendingByCell.Count == 0) return;
            var liveCells = new HashSet<IntVec3>();
            try
            {
                var things = map.listerThings;
                if (things != null)
                {
                    foreach (Thing t in things.AllThings)
                    {
                        if (t == null || t.Destroyed) continue;
                        if (t is Blueprint || t is Frame) liveCells.Add(t.Position);
                    }
                }
            }
            catch { /* 读档早期 ListerThings 可能未就绪；保留待完工记录由事件清理 */ return; }
            var stale = new List<IntVec3>();
            foreach (KeyValuePair<IntVec3, PendingDeckOrder> kv in pendingByCell)
                if (!liveCells.Contains(kv.Key)) stale.Add(kv.Key);
            foreach (IntVec3 c in stale) pendingByCell.Remove(c);
        }

        public int GetOwnerCraftId(IntVec3 cell)
        {
            if (!InBounds(cell)) return -1;
            if (grid == null || grid.Length != map.Size.x * map.Size.z) RebuildCache();
            int slot = grid![cell.z * map.Size.x + cell.x];
            if (slot == 0 || slot > slotCraftIds.Count) return -1;
            return slotCraftIds[slot - 1];
        }

        public IntVec3[] GetCells(int craftId)
        {
            if (!cellsByCraft.TryGetValue(craftId, out HashSet<IntVec3>? set) || set.Count == 0)
                return Array.Empty<IntVec3>();
            var result = new IntVec3[set.Count];
            set.CopyTo(result);
            return result;
        }

        public bool HasCraft(int craftId) => cellsByCraft.TryGetValue(craftId, out HashSet<IntVec3>? set) && set.Count > 0;

        public int CountOf(int craftId) => cellsByCraft.TryGetValue(craftId, out HashSet<IntVec3>? set) ? set.Count : 0;

        internal bool AssignCell(int craftId, IntVec3 cell)
        {
            if (craftId <= 0 || !InBounds(cell)) return false;
            if (!cellsByCraft.TryGetValue(craftId, out HashSet<IntVec3>? set))
            {
                set = new HashSet<IntVec3>();
                cellsByCraft[craftId] = set;
            }
            int owner = GetOwnerCraftId(cell);
            if (owner == craftId) return false;
            if (owner > 0)
            {
                if (cellsByCraft.TryGetValue(owner, out HashSet<IntVec3>? oldSet)) oldSet.Remove(cell);
            }
            set.Add(cell);
            EnsureGrid();
            ushort slot = SlotOf(craftId);
            grid![cell.z * map.Size.x + cell.x] = slot;
            return true;
        }

        internal bool RemoveCell(IntVec3 cell)
        {
            if (!InBounds(cell)) return false;
            int owner = GetOwnerCraftId(cell);
            if (owner <= 0) return false;
            if (cellsByCraft.TryGetValue(owner, out HashSet<IntVec3>? set)) set.Remove(cell);
            if (grid != null) grid[cell.z * map.Size.x + cell.x] = 0;
            return true;
        }

        internal bool RemoveCraftCells(int craftId)
        {
            if (!cellsByCraft.Remove(craftId)) return false;
            // 该船所有格清空后重建紧凑索引，保持其余船槽位稳定。
            RebuildCache();
            return true;
        }

        // ── 阶段二（2026-12-27）：永久并入/主动分离用的受控归属写口 ─────────────
        // 为什么单独公开：合并要整批把来源格转给目标，分离要把范围格从原船转给新船；
        // 这些是玩家主动下达的工程操作，不是自动归属事件，不能伪装成地形回调来驱动。

        /// <summary>把若干格明确归属到 craftId（已在其他船名下的格会被改归；调用方须先预检）。返回落在图内的格数。</summary>
        public int AssignCells(int craftId, IEnumerable<IntVec3> cells)
        {
            if (craftId <= 0 || cells == null) return 0;
            int count = 0;
            foreach (IntVec3 c in cells)
            {
                if (!InBounds(c)) continue;
                AssignCell(craftId, c);
                count++;
            }
            return count;
        }

        /// <summary>清除若干格的归属（不删除任何船籍）；返回实际清除的格数。</summary>
        public int RemoveCells(IEnumerable<IntVec3> cells)
        {
            if (cells == null) return 0;
            int count = 0;
            foreach (IntVec3 c in cells)
                if (RemoveCell(c)) count++;
            return count;
        }

        /// <summary>把当前归 fromCraftId 的指定格转归 toCraftId；不属于来源的格跳过。返回实际转移格数。</summary>
        public int ReassignCraftCells(int fromCraftId, int toCraftId, IEnumerable<IntVec3> cells)
        {
            if (fromCraftId <= 0 || toCraftId <= 0 || fromCraftId == toCraftId || cells == null) return 0;
            int moved = 0;
            foreach (IntVec3 c in cells)
            {
                if (GetOwnerCraftId(c) != fromCraftId) continue;
                if (AssignCell(toCraftId, c)) moved++;
            }
            return moved;
        }

        /// <summary>把 fromCraftId 的待完工甲板订单转给 toCraftId；返回转移条数（蓝图/框架留在原格原图）。</summary>
        public int ReassignPendingOrders(int fromCraftId, int toCraftId)
        {
            if (fromCraftId <= 0 || toCraftId <= 0 || fromCraftId == toCraftId || pendingByCell.Count == 0) return 0;
            int moved = 0;
            foreach (PendingDeckOrder pending in pendingByCell.Values)
            {
                if (pending == null || pending.craftId != fromCraftId) continue;
                pending.craftId = toCraftId;
                moved++;
            }
            return moved;
        }

        /// <summary>按格与蓝图 ID 更新一条待完工订单的目标船（合并转移用）；返回是否命中。</summary>
        public bool TrySetPendingCraft(IntVec3 cell, int blueprintThingId, int craftId)
        {
            if (craftId <= 0 || !InBounds(cell)) return false;
            if (!pendingByCell.TryGetValue(cell, out PendingDeckOrder? pending) || pending == null) return false;
            if (blueprintThingId >= 0 && pending.blueprintThingId != blueprintThingId) return false;
            pending.craftId = craftId;
            return true;
        }

        public bool TryRecordPending(IntVec3 cell, int craftId, int blueprintThingId, int shipyardId)
        {
            if (!InBounds(cell) || craftId <= 0) return false;
            if (GetOwnerCraftId(cell) > 0) return false;
            pendingByCell[cell] = new PendingDeckOrder
            {
                cell = cell,
                craftId = craftId,
                blueprintThingId = blueprintThingId,
                shipyardId = shipyardId
            };
            return true;
        }

        public PendingDeckOrder? GetPendingAt(IntVec3 cell)
            => pendingByCell.TryGetValue(cell, out PendingDeckOrder? pending) ? pending : null;

        public bool ClearPendingAt(IntVec3 cell) => pendingByCell.Remove(cell);

        public void ClearPendingByBlueprint(int thingId)
        {
            if (thingId <= 0 || pendingByCell.Count == 0) return;
            var stale = new List<IntVec3>();
            foreach (KeyValuePair<IntVec3, PendingDeckOrder> kv in pendingByCell)
                if (kv.Value.blueprintThingId == thingId) stale.Add(kv.Key);
            foreach (IntVec3 c in stale) pendingByCell.Remove(c);
        }

        public IEnumerable<PendingDeckOrder> PendingOrders => pendingByCell.Values;

        private void EnsureGrid()
        {
            int n = map.Size.x * map.Size.z;
            if (grid == null || grid.Length != n) RebuildCache();
        }

        private ushort SlotOf(int craftId)
        {
            if (slotByCraft.TryGetValue(craftId, out ushort slot)) return slot;
            if (slotCraftIds.Count >= ushort.MaxValue - 1)
                throw new InvalidOperationException($"地图 {map.uniqueID} 船数超过紧凑索引上限。");
            slot = (ushort)(slotCraftIds.Count + 1);
            slotCraftIds.Add(craftId);
            slotByCraft[craftId] = slot;
            return slot;
        }

        /// <summary>从每船格集合重建紧凑索引。只在读档/结构变化（删船/整批迁移）时调用。</summary>
        public void RebuildCache()
        {
            int n = map.Size.x * map.Size.z;
            grid = new ushort[n];
            slotCraftIds.Clear();
            slotByCraft.Clear();
            var ids = new List<int>(cellsByCraft.Keys);
            ids.Sort();
            foreach (int craftId in ids)
            {
                HashSet<IntVec3> set = cellsByCraft[craftId];
                set.RemoveWhere(c => !InBounds(c));
                if (set.Count == 0) continue;
                ushort slot = SlotOf(craftId);
                foreach (IntVec3 c in set)
                    grid[c.z * map.Size.x + c.x] = slot;
            }
        }

        private void SyncSaved()
        {
            savedSets = new List<CraftCellSet>();
            var ids = new List<int>(cellsByCraft.Keys);
            ids.Sort();
            foreach (int craftId in ids)
            {
                HashSet<IntVec3> set = cellsByCraft[craftId];
                if (set.Count == 0) continue;
                var cells = new List<IntVec3>(set);
                cells.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
                savedSets.Add(new CraftCellSet { craftId = craftId, cells = cells });
            }
            savedPending = new List<PendingDeckOrder>(pendingByCell.Values);
        }
    }
}
