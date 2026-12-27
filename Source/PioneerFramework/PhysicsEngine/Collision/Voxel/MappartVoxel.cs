using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 一张口袋地图对应的**体素块**（2026-11-30，Map 体素第一刀）。
    /// 一个 Mappart（`SpacePart.linkedMapId ≥ 0`）= 一个块；`Grid` 是 7 层 × 1 m，
    /// `LocalOffset` = 块原点在**件局部**的位置（x/z = −地图中心，y = −1）。
    /// 体素无 HP、无质量：它只是地图内容（地板/建筑/屋顶）的**派生碰撞代理**。
    /// </summary>
    public sealed class MappartVoxel
    {
        public int MapId;
        public int PartId = -1;
        public int EntityId = -1;
        public VoxelGrid Grid = null!;
        public DVector3 LocalOffset;
        /// <summary>内容版本：任何一格变化 +1（不跟 `partSetVersion` 混）。</summary>
        public int Version;
        /// <summary>2026-12-24 Phase2（aero）：暴露面 24 桶派生缓存（瞬态、不落盘；由气动首次建表时惰性建，
        /// 并挂到 `Grid.CellChanged` 做单格增量）。</summary>
        internal AeroVoxelBuckets? AeroBuckets;

        /// <summary>命中格中心 → **实体局部**（块局部 + 偏移 → 件局部 → 实体局部）。</summary>
        public DVector3 CellCenterEntityLocal(SpacePart part, int x, int y, int z)
        {
            DVector3 partLocal = LocalOffset + new DVector3(x + 0.5, y + 0.5, z + 0.5);
            return part.positionShip + DVector3.Rotate(partLocal, PartGeometry.EffectiveRotation(part.rotationShip));
        }

        /// <summary>该格上的建筑（排除蓝图/在建 Frame；一格最多一个原版建筑）。</summary>
        public bool TryGetBuildingAt(int x, int z, out Thing building)
        {
            building = null!;
            var map = SpaceMapGenerator.FindPocketMap(MapId);
            if (map == null) return false;
            var cell = new IntVec3(x, 0, z);
            if (!cell.InBounds(map)) return false;
            var things = map.thingGrid.ThingsListAt(cell);
            for (int i = 0; i < things.Count; i++)
            {
                if (VoxelMapSource.IsEligibleBuilding(things[i]))
                {
                    building = things[i];
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// **Mappart 体素块注册表**（按 mapId 缓存；按需 `Ensure`；事件增量；`Drop` 收尸）。
    /// 与 `VoxelPartRegistry`（船-船宿主，按 groupId）**分开**：本表只服务“地图内容 → 命中格”，
    /// 不参与船-船窄相，也不触发 `VoxelHostBinding`。
    /// </summary>
    public static class MappartVoxelRegistry
    {
        private static readonly Dictionary<int, MappartVoxel> entries = new();
        /// <summary>已判“无壳”的地图：不再重复做 HasShell 扫描（新图由生成器补壳，老图回退外 box）。</summary>
        private static readonly HashSet<int> rejectedNoShell = new();

        public static int Count => entries.Count;

        public static void Clear()
        {
            entries.Clear();
            rejectedNoShell.Clear();
        }

        /// <summary>测试钩子（headless）：直接放一个块，绕过 Map 绑定。</summary>
        internal static void SetForTest(MappartVoxel voxel)
        {
            if (voxel == null) return;
            rejectedNoShell.Remove(voxel.MapId);
            entries[voxel.MapId] = voxel;
        }

        public static bool TryGet(int mapId, out MappartVoxel voxel)
            => entries.TryGetValue(mapId, out voxel!);

        /// <summary>取地图的块；没有就按地图实际状态建一次。非口袋图 / 空图 ⇒ null。</summary>
        public static MappartVoxel? Ensure(Map? map)
        {
            if (map == null || !map.IsPocketMap) return null;
            if (entries.TryGetValue(map.uniqueID, out var existing)) return existing;
            if (rejectedNoShell.Contains(map.uniqueID)) return null;
            // 计划 §3：**只有有壳的图**才启用精确体素；老图（生成器补壳之前）没有边界墙 ⇒ 回退外 box。
            if (!VoxelMapSource.HasShell(map))
            {
                rejectedNoShell.Add(map.uniqueID);
                return null;
            }

            var grid = VoxelMapSource.TryBuild(map, out DVector3 offset, out int solid);
            if (grid == null || solid <= 0) return null;

            var comp = map.GetComponent<SpaceMapComp>();
            var voxel = new MappartVoxel
            {
                MapId = map.uniqueID,
                PartId = comp?.OwnerPart?.partId ?? -1,
                EntityId = comp?.ownerEntityId ?? -1,
                Grid = grid,
                LocalOffset = offset,
                Version = 1,
            };
            entries[map.uniqueID] = voxel;
            return voxel;
        }

        /// <summary>按 part 取块（`linkedMapId` → 地图 → 块）；part 无图 ⇒ false。</summary>
        public static bool TryGetForPart(SpacePart? part, out MappartVoxel voxel)
        {
            voxel = null!;
            if (part == null || part.linkedMapId < 0) return false;
            if (entries.TryGetValue(part.linkedMapId, out voxel!)) return true;
            var built = Ensure(SpaceMapGenerator.FindPocketMap(part.linkedMapId));
            if (built == null) return false;
            voxel = built;
            return true;
        }

        /// <summary>建筑生成/拆除：只改它 `OccupiedRect() × 层区间` 那几格（在建 Frame 直接忽略）。</summary>
        public static void NotifyThing(Map? map, Thing? thing, bool spawned)
        {
            if (map == null || thing == null || !map.IsPocketMap) return;
            if (!entries.TryGetValue(map.uniqueID, out var voxel)) return;   // 还没建块：首次查询会按现状建

            // 拆除事件里的 Thing 已经 Destroyed/!Spawned ⇒ 不能用 IsEligibleBuilding 过滤，否则会留残格。
            if (thing is not Building || thing is Frame) return;
            if (spawned && (thing.Destroyed || !thing.Spawned)) return;

            VoxelMapSource.RangeFor(thing.def, out int minLayer, out int maxLayer, out byte tag);
            VoxelMapSource.ApplySpan(voxel.Grid, map.Size.x, map.Size.z,
                thing.OccupiedRect(), minLayer, maxLayer, tag, spawned);
            voxel.Version++;
        }

        /// <summary>地形变化 → 层 1（“是地板就算”）。</summary>
        public static void NotifyTerrain(Map? map, IntVec3 cell)
        {
            if (map == null || !map.IsPocketMap) return;
            if (!entries.TryGetValue(map.uniqueID, out var voxel)) return;
            VoxelMapSource.ApplyTerrain(map, voxel.Grid, cell);
            voxel.Version++;
        }

        /// <summary>屋顶变化 → 层 7。</summary>
        public static void NotifyRoof(Map? map, IntVec3 cell)
        {
            if (map == null || !map.IsPocketMap) return;
            if (!entries.TryGetValue(map.uniqueID, out var voxel)) return;
            VoxelMapSource.ApplyRoof(map, voxel.Grid, cell);
            voxel.Version++;
        }

        /// <summary>地图销毁/封存时收尸。</summary>
        public static void Drop(int mapId)
        {
            entries.Remove(mapId);
            rejectedNoShell.Remove(mapId);
        }

        /// <summary>命中格中心 → 实体局部（供命中路径用；无块时返回 zero，调用方应先判断 `IsVoxel`）。</summary>
        public static DVector3 CellCenterEntityLocal(SpacePart part, int mapId, int x, int y, int z)
            => entries.TryGetValue(mapId, out var voxel) ? voxel.CellCenterEntityLocal(part, x, y, z) : DVector3.zero;

        /// <summary>命中格上的建筑（排除蓝图/在建 Frame）。</summary>
        public static bool TryGetBuildingAt(int mapId, int x, int z, out Thing building)
        {
            building = null!;
            return entries.TryGetValue(mapId, out var voxel) && voxel.TryGetBuildingAt(x, z, out building);
        }
    }
}
