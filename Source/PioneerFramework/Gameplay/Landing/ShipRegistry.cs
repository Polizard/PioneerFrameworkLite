using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P2-1（D12/D20）：一条船的身份记录。**不存格子**——格子的事实源是 <see cref="Area_Ship"/>；
    /// 这里只存跨落地/起飞/读档不变的 `CraftId`、阵营、所在图与 Area.ID。
    /// </summary>
    public sealed class ShipRecord : IExposable
    {
        public int CraftId = -1;
        public int FactionId = -1;
        public int MapId = -1;
        public int AreaId = -1;

        public void ExposeData()
        {
            Scribe_Values.Look(ref CraftId, "craftId", -1);
            Scribe_Values.Look(ref FactionId, "factionId", -1);
            Scribe_Values.Look(ref MapId, "mapId", -1);
            Scribe_Values.Look(ref AreaId, "areaId", -1);
        }
    }

    /// <summary>
    /// P2-1（D12）：全局船表。`ships` 与 `CraftId` 计数器随 Game 存档；
    /// 每图 `cellShip` 是**派生缓存**：不存档，脏标记后从 <see cref="Area_Ship"/> 重建。
    ///
    /// 为什么是 GameComponent：RimWorld 用 `Game.FillComponents` 自动实例化所有 `GameComponent` 子类
    /// （ctor 参数 = `Game`），并用 `Scribe_Collections.Look(..., LookMode.Deep, this)` 存档；不需要 Def。
    /// </summary>
    public sealed class GameComponent_ShipRegistry : GameComponent
    {
        /// <summary>D18：一图 16 条船**软上限**（超限警告但允许；不是硬拒）。</summary>
        public const int MaxShipsPerMap = 16;

        private List<ShipRecord> ships = new List<ShipRecord>();
        private int nextCraftId = 1;
        private readonly Dictionary<int, GridCache> grids = new Dictionary<int, GridCache>();
        private readonly HashSet<int> dirtyMaps = new HashSet<int>();

        public IReadOnlyList<ShipRecord> Ships => ships;

        public GameComponent_ShipRegistry(Game game)
        {
            _ = game; // 只为满足 GameComponent 的 (Game) 自动实例化/deep load 形状；状态全在字段里。
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref ships, "ships", LookMode.Deep);
            Scribe_Values.Look(ref nextCraftId, "nextCraftId", 1);
            if (Scribe.mode == LoadSaveMode.LoadingVars && ships == null)
                ships = new List<ShipRecord>();   // 老档没有本组件节点 = 0 条船，不是“取不到就装一条”。
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                grids.Clear();
                dirtyMaps.Clear();
            }
        }

        public override void StartedNewGame()
        {
            ships.Clear();
            nextCraftId = 1;
            grids.Clear();
            dirtyMaps.Clear();
        }

        public override void FinalizeInit()
        {
            grids.Clear();
            dirtyMaps.Clear();
            int maxCraft = 0;
            for (int i = 0; i < ships.Count; i++)
            {
                ShipRecord rec = ships[i];
                if (rec.CraftId > maxCraft) maxCraft = rec.CraftId;
                if (rec.AreaId < 0)
                {
                    Log.Error($"[PFL ShipRegistry] ship {rec.CraftId} on map {rec.MapId} has no area id.");
                    continue;
                }
                Area_Ship? area = GetArea(rec);
                if (area == null)
                {
                    Log.Error($"[PFL ShipRegistry] ship {rec.CraftId} references missing Area {rec.AreaId} on map {rec.MapId}.");
                    continue;
                }
                if (area.CraftId != rec.CraftId)
                    Log.Error($"[PFL ShipRegistry] ship {rec.CraftId} area {rec.AreaId} has CraftId {area.CraftId}.");
            }
            if (nextCraftId <= maxCraft) nextCraftId = maxCraft + 1;
        }

        /// <summary>建一条船：Area_Ship 入 AreaManager（随图存档），记录入全局表。</summary>
        public ShipRecord CreateShip(Map map, int factionId, string? name, Color color)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (map.areaManager == null) throw new InvalidOperationException($"Map {map.uniqueID} has no AreaManager.");

            int onMap = CountShipsOnMap(map.uniqueID);
            if (onMap >= MaxShipsPerMap)
                Log.Warning($"[PFL ShipRegistry] map {map.uniqueID} already has {onMap} ships (soft cap {MaxShipsPerMap}); creating anyway.");

            int craftId = nextCraftId++;
            var area = new Area_Ship(map.areaManager, craftId, name, color);
            map.areaManager.AllAreas.Add(area);
            var record = new ShipRecord
            {
                CraftId = craftId,
                FactionId = factionId,
                MapId = map.uniqueID,
                AreaId = area.ID
            };
            ships.Add(record);
            MarkDirty(map);
            return record;
        }

        /// <summary>删一条船：Area 从 AreaManager 删除；记录从全局表删除。找不到 Area 是红，不静默丢记录。</summary>
        public void DeleteShip(ShipRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            Map? map = GetMap(record.MapId);
            Area_Ship? area = map == null ? null : FindAreaOnMap(map, record.AreaId);
            if (area == null)
                Log.Error($"[PFL ShipRegistry] deleting ship {record.CraftId}: Area {record.AreaId} not found on map {record.MapId}.");
            else
                area.Delete();
            if (!ships.Remove(record))
                throw new InvalidOperationException($"Ship {record.CraftId} is not in the registry.");
            if (map != null) MarkDirty(map);
        }

        /// <summary>
        /// 起飞后把船的身份/Area 迁到新口袋图：锚的 CraftId 仍然有效，
        /// 不会出现“图里还有锚，但 registry 里没有这条船”的幽灵状态。
        /// </summary>
        public Area_Ship MoveShipToMap(ShipRecord record, Map target, IReadOnlyList<IntVec3> cells, string? name, Color color)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (target.areaManager == null) throw new InvalidOperationException($"Map {target.uniqueID} has no AreaManager.");

            Map? oldMap = GetMap(record.MapId);
            Area_Ship? oldArea = oldMap == null ? null : FindAreaOnMap(oldMap, record.AreaId);
            var area = new Area_Ship(target.areaManager, record.CraftId, name, color);
            target.areaManager.AllAreas.Add(area);
            record.MapId = target.uniqueID;
            record.AreaId = area.ID;
            foreach (IntVec3 cell in cells) area.ApplyCellFromRegistry(cell, true);
            if (oldArea != null) oldArea.Delete();
            else Log.Warning($"[PFL ShipRegistry] takeoff move: old Area {record.AreaId} missing on map {record.MapId}.");
            MarkDirty(target);
            if (oldMap != null) MarkDirty(oldMap);
            return area;
        }

        public Area_Ship? GetArea(ShipRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            Map? map = GetMap(record.MapId);
            return map == null ? null : FindAreaOnMap(map, record.AreaId);
        }

        public ShipRecord? GetRecord(int craftId)
        {
            for (int i = 0; i < ships.Count; i++)
                if (ships[i].CraftId == craftId) return ships[i];
            return null;
        }

        private int FactionIdOf(Area_Ship area)
        {
            ShipRecord? record = GetRecord(area.CraftId);
            if (record == null)
                throw new InvalidOperationException($"Area_Ship {area.CraftId} has no ShipRecord in the registry.");
            return record.FactionId;
        }

        public ushort GetCellShip(Map map, IntVec3 c) => EnsureGrid(map).Grid.Get(c);

        public Area_Ship? GetShipAt(Map map, IntVec3 c)
        {
            GridCache cache = EnsureGrid(map);
            ushort slot = cache.Grid.Get(c);
            if (slot == 0) return null;
            if (slot > cache.Slots.Count)
                throw new InvalidOperationException($"Ship grid slot {slot} is outside {cache.Slots.Count} ship areas on map {map.uniqueID}.");
            return cache.Slots[slot - 1];
        }

        /// <summary>
        /// D13/D14：给一条船涂/擦一格。返回 <see cref="ShipCellResult.NeedsConfirmation"/> 时**不改任何状态**，
        /// 确认对话框留给 P2-2；非玩家船格直接拒绝；地板不满足直接拒绝。
        /// </summary>
        public ShipCellResult TryAssignCell(Area_Ship area, IntVec3 c, bool value, TerrainDef? terrain, out string reason)
        {
            ShipCellResult result = CanAssignCell(area, c, value, terrain, out reason);
            if (result == ShipCellResult.Assigned)
            {
                area.ApplyCellFromRegistry(c, true);
                UpdateCachedCell(area, c, true);
            }
            else if (result == ShipCellResult.Cleared)
            {
                area.ApplyCellFromRegistry(c, false);
                UpdateCachedCell(area, c, false);
            }
            return result;
        }

        /// <summary>
        /// 与 <see cref="TryAssignCell"/> 同一套判据，但**只判不改**：P2-2 确认框/预览、headless 规则测试用。
        /// </summary>
        public ShipCellResult CanAssignCell(Area_Ship area, IntVec3 c, bool value, TerrainDef? terrain, out string reason)
        {
            if (area == null) throw new ArgumentNullException(nameof(area));
            if (area.areaManager == null) throw new InvalidOperationException($"Area_Ship {area.CraftId} is not attached to an AreaManager.");
            Map map = area.Map;
            GridCache cache = EnsureGrid(map);

            if (!InBounds(map, c))
            {
                reason = $"cell {c} is outside map {map.uniqueID}.";
                return ShipCellResult.RejectedOutOfBounds;
            }

            if (!value)
            {
                if (!area.InnerGrid[c])
                {
                    reason = "";
                    return ShipCellResult.NoChange;
                }
                reason = "";
                return ShipCellResult.Cleared;
            }

            if (!ShipFloorRule.IsShipFloor(terrain))
            {
                reason = $"cell {c} is not a solid walkable artificial floor.";
                return ShipCellResult.RejectedFloor;
            }

            if (area.InnerGrid[c])
            {
                reason = "";
                return ShipCellResult.NoChange;
            }

            ushort slot = cache.Grid.Get(c);
            if (slot != 0)
            {
                if (slot > cache.Slots.Count)
                    throw new InvalidOperationException($"Ship grid slot {slot} is outside {cache.Slots.Count} ship areas on map {map.uniqueID}.");
                Area_Ship owner = cache.Slots[slot - 1];
                if (!ReferenceEquals(owner, area))
                {
                    int playerId = Faction.OfPlayer.loadID;
                    int areaFactionId = FactionIdOf(area);
                    int ownerFactionId = FactionIdOf(owner);
                    if (areaFactionId != playerId || ownerFactionId != playerId)
                    {
                        reason = $"cell {c} belongs to non-player ship {owner.CraftId}; taking it is forbidden.";
                        return ShipCellResult.RejectedNonPlayer;
                    }
                    reason = $"cell {c} belongs to player ship {owner.CraftId}; confirmation required.";
                    return ShipCellResult.NeedsConfirmation;
                }
            }

            reason = "";
            return ShipCellResult.Assigned;
        }

        /// <summary>D14：转移判据（只判不改）。<see cref="ShipCellResult.NeedsConfirmation"/> 表示需要玩家确认后才可抢格。</summary>
        public ShipCellResult CanTransferCell(Area_Ship to, IntVec3 c, TerrainDef? terrain, out string reason)
        {
            if (to == null) throw new ArgumentNullException(nameof(to));
            Map map = to.Map;
            if (!InBounds(map, c))
            {
                reason = $"cell {c} is outside map {map.uniqueID}.";
                return ShipCellResult.RejectedOutOfBounds;
            }
            if (!ShipFloorRule.IsShipFloor(terrain))
            {
                reason = $"cell {c} is not a solid walkable artificial floor.";
                return ShipCellResult.RejectedFloor;
            }
            Area_Ship? owner = GetShipAt(map, c);
            if (owner == null)
            {
                reason = "";
                return ShipCellResult.Assigned;
            }
            if (ReferenceEquals(owner, to))
            {
                reason = "";
                return ShipCellResult.NoChange;
            }
            int playerId = Faction.OfPlayer.loadID;
            int toFactionId = FactionIdOf(to);
            int ownerFactionId = FactionIdOf(owner);
            if (toFactionId != playerId || ownerFactionId != playerId)
            {
                reason = $"cell {c} belongs to non-player ship {owner.CraftId}; taking it is forbidden.";
                return ShipCellResult.RejectedNonPlayer;
            }
            reason = $"cell {c} belongs to player ship {owner.CraftId}; confirmation required.";
            return ShipCellResult.NeedsConfirmation;
        }

        /// <summary>确认后的强制转移：先清旧主，再写给新主；失败回滚旧主。</summary>
        public bool TryTransferCell(Area_Ship to, IntVec3 c, TerrainDef? terrain, out string reason)
        {
            ShipCellResult check = CanTransferCell(to, c, terrain, out reason);
            if (check == ShipCellResult.NoChange) return true;
            if (check == ShipCellResult.Assigned)
            {
                ShipCellResult assigned = TryAssignCell(to, c, true, terrain, out reason);
                return assigned == ShipCellResult.Assigned || assigned == ShipCellResult.NoChange;
            }
            if (check != ShipCellResult.NeedsConfirmation) return false;

            Map map = to.Map;
            Area_Ship? owner = GetShipAt(map, c);
            if (owner == null)
            {
                reason = $"cell {c} owner changed while confirming.";
                return false;
            }
            owner.ApplyCellFromRegistry(c, false);
            UpdateCachedCell(owner, c, false);
            ShipCellResult result = TryAssignCell(to, c, true, terrain, out reason);
            if (result == ShipCellResult.Assigned || result == ShipCellResult.NoChange) return true;
            owner.ApplyCellFromRegistry(c, true);
            UpdateCachedCell(owner, c, true);
            return false;
        }

        /// <summary>单格增量更新缓存；结构变化（建/删船、区域整片改）才走 <see cref="MarkDirty"/> 重建。</summary>
        internal void UpdateCachedCell(Area_Ship area, IntVec3 c, bool value)
        {
            Map map = area.Map;
            if (!grids.TryGetValue(map.uniqueID, out GridCache? cache) || cache == null)
            {
                MarkDirty(map);
                return;
            }
            int slot = -1;
            for (int i = 0; i < cache.Slots.Count; i++)
                if (ReferenceEquals(cache.Slots[i], area)) { slot = i + 1; break; }
            if (slot < 0)
            {
                MarkDirty(map);
                return;
            }
            cache.Grid.Set(c, value ? (ushort)slot : (ushort)0);
        }

        /// <summary>D19：锚格不能落在另一条船的 Area 里。只判不改，供 Building_ShipAnchor.SpawnSetup / 测试用。</summary>
        public bool CanPlaceAnchor(Map map, IntVec3 c, int craftId, out string reason)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (!InBounds(map, c))
            {
                reason = $"cell {c} is outside map {map.uniqueID}.";
                return false;
            }
            Area_Ship? owner = GetShipAt(map, c);
            if (owner != null && owner.CraftId != craftId)
            {
                reason = $"cell {c} belongs to ship {owner.CraftId}; an anchor there would be inside another ship's area.";
                return false;
            }
            reason = "";
            return true;
        }

        public void MarkDirty(Map map)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            dirtyMaps.Add(map.uniqueID);
        }

        public static GameComponent_ShipRegistry Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("[PFL ShipRegistry] Current.Game is null.");
            GameComponent_ShipRegistry? registry = game.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null)
                throw new InvalidOperationException("[PFL ShipRegistry] GameComponent_ShipRegistry is not registered on Current.Game.");
            return registry;
        }

        public static Map? GetMap(int mapId)
        {
            if (Find.Maps == null) throw new InvalidOperationException("[PFL ShipRegistry] Find.Maps is null.");
            for (int i = 0; i < Find.Maps.Count; i++)
                if (Find.Maps[i].uniqueID == mapId) return Find.Maps[i];
            return null;
        }

        private GridCache EnsureGrid(Map map)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            int id = map.uniqueID;
            if (!dirtyMaps.Contains(id) && grids.TryGetValue(id, out GridCache? cached) &&
                cached != null && cached.Grid.Width == map.Size.x && cached.Grid.Height == map.Size.z)
                return cached;
            GridCache built = BuildGrid(map);
            grids[id] = built;
            dirtyMaps.Remove(id);
            return built;
        }

        private GridCache BuildGrid(Map map)
        {
            if (map.areaManager == null) throw new InvalidOperationException($"Map {map.uniqueID} has no AreaManager.");

            var slots = new List<Area_Ship>();
            for (int i = 0; i < ships.Count; i++)
            {
                ShipRecord rec = ships[i];
                if (rec.MapId != map.uniqueID) continue;
                Area_Ship? area = FindAreaOnMap(map, rec.AreaId);
                if (area == null)
                    throw new InvalidOperationException($"Ship {rec.CraftId} references missing Area {rec.AreaId} on map {map.uniqueID}.");
                if (area.CraftId != rec.CraftId)
                    throw new InvalidOperationException($"Ship {rec.CraftId} Area {rec.AreaId} has CraftId {area.CraftId}.");
                slots.Add(area);
            }
            slots.Sort((a, b) => a.CraftId.CompareTo(b.CraftId));
            for (int i = 1; i < slots.Count; i++)
                if (slots[i].CraftId == slots[i - 1].CraftId)
                    throw new InvalidOperationException($"Duplicate CraftId {slots[i].CraftId} on map {map.uniqueID}.");

            var grid = new ShipGrid(map.Size.x, map.Size.z);
            for (int i = 0; i < slots.Count; i++)
            {
                if (i >= ushort.MaxValue - 1)
                    throw new InvalidOperationException($"Too many ship areas on map {map.uniqueID}: {slots.Count}.");
                ushort slot = (ushort)(i + 1);
                foreach (IntVec3 c in slots[i].ActiveCells)
                {
                    if (!InBounds(map, c))
                        throw new InvalidOperationException($"Area_Ship {slots[i].CraftId} has out-of-map cell {c} on map {map.uniqueID}.");
                    ushort existing = grid.Get(c);
                    if (existing != 0 && existing != slot)
                    {
                        Area_Ship other = slots[existing - 1];
                        throw new InvalidOperationException(
                            $"cell {c} on map {map.uniqueID} belongs to both ship {other.CraftId} and ship {slots[i].CraftId}.");
                    }
                    grid.Set(c, slot);
                }
            }
            return new GridCache(grid, slots);
        }

        private static Area_Ship? FindAreaOnMap(Map map, int areaId)
        {
            List<Area> areas = map.areaManager.AllAreas;
            for (int i = 0; i < areas.Count; i++)
                if (areas[i] is Area_Ship ship && ship.ID == areaId) return ship;
            return null;
        }

        private int CountShipsOnMap(int mapId)
        {
            int count = 0;
            for (int i = 0; i < ships.Count; i++)
                if (ships[i].MapId == mapId) count++;
            return count;
        }

        private static bool InBounds(Map map, IntVec3 c) =>
            c.x >= 0 && c.x < map.Size.x && c.z >= 0 && c.z < map.Size.z;

        private sealed class GridCache
        {
            public readonly ShipGrid Grid;
            public readonly List<Area_Ship> Slots;

            public GridCache(ShipGrid grid, List<Area_Ship> slots)
            {
                Grid = grid;
                Slots = slots;
            }
        }
    }
}
