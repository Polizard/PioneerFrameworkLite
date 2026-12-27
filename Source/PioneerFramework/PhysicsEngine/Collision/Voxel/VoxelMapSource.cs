using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 地图 → **7 层 × 1 m 体素块**的烘焙（2026-11-30，授权件 `后端变更授权-20261130-Map体素映射-第一刀.md`）。
    ///
    /// ## 口径（与 `计划-MapPart体素映射与命中-20261130.md` §1 一致）
    /// - 地图系 = 件局部；平面 **x–z**、**+y 向上**、**地图平面 y=0 = 地板顶面**、1 体素 = 1 m。
    /// - 层号（1-based）→ 件局部 y = 层号 − 2；→ **网格 y 索引 = 层号 − 1**（网格原点 y = −1）。
    /// - 层表：
    ///   1 地板（`TerrainDef`，是地板就算，`TagFloor`）｜2–4 普通建筑缺省（`TagEquipment`）｜
    ///   2–6 墙（`def.building.isWall`，`TagWall`）｜7 屋顶（`RoofGrid ≠ null`，`TagRoof`）。
    /// - 排除：蓝图（不是 `Building`）、**在建 `Frame`**（是 `Building`，必须排除）。
    ///
    /// ## 边界
    /// - 只做占用 + tag，不含 HP/质量（体素是派生碰撞代理）。
    /// - 地图格 `(cx,cz)` ↔ 网格 `(cx, 层号−1, cz)`（因为网格原点 x/z = 地图中心）。
    /// - 纯核心 `BuildCells` / `ApplySpan` 不碰 `Map`，供 headless 判据。
    /// </summary>
    public static class VoxelMapSource
    {
        /// <summary>体素带层数（7 层 × 1 m = 7 m）。</summary>
        public const int LayerCount = 7;

        /// <summary>地板层（1-based）。</summary>
        public const int FloorLayer = 1;
        public const int BuildingMinLayer = 2;
        public const int BuildingMaxLayer = 4;
        public const int WallMinLayer = 2;
        public const int WallMaxLayer = 6;
        public const int RoofLayer = 7;

        /// <summary>体素带在件局部的 y 下界（网格原点）：层 1 地板覆盖 [−1, 0)。</summary>
        public const double BandOriginY = -1.0;

        /// <summary>网格原点在件局部的位置：y = BandOriginY（层 1 覆盖 [−1,0)），x/z = −地图中心。</summary>
        public static DVector3 LocalOffsetFor(Map map) => new(-map.Center.x, BandOriginY, -map.Center.z);

        /// <summary>层号（1-based）→ 件局部 y。</summary>
        public static int PartYOf(int layer) => layer - 2;

        /// <summary>层号（1-based）→ 网格 y 索引（网格原点 y = −1）。</summary>
        public static int GridYOf(int layer) => layer - 1;

        /// <summary>地图格 → 网格 (x,z)（网格原点 = 地图中心）。</summary>
        public static int GridXOf(int mapCellX) => mapCellX;
        public static int GridZOf(int mapCellZ) => mapCellZ;

        /// <summary>建筑 → 层区间 + tag（缺省：普通建筑 2–4；墙 2–6）。</summary>
        public static void RangeFor(ThingDef? def, out int minLayer, out int maxLayer, out byte tag)
        {
            if (def?.building?.isWall == true)
            {
                minLayer = WallMinLayer;
                maxLayer = WallMaxLayer;
                tag = VoxelGrid.TagWall;
                return;
            }
            minLayer = BuildingMinLayer;
            maxLayer = BuildingMaxLayer;
            tag = VoxelGrid.TagEquipment;
        }

        /// <summary>能否进体素：`Building`、未毁、已生成、**不是在建 Frame**。蓝图不是 Building，天然排除。</summary>
        public static bool IsEligibleBuilding(Thing? thing)
            => thing is Building b && !b.Destroyed && b.Spawned && thing is not Frame;

        /// <summary>按地图实际状态全量建块。失败（无地图/超限/退化）⇒ null。</summary>
        public static VoxelGrid? TryBuild(Map? map, out DVector3 localOffset, out int solidCount)
        {
            localOffset = DVector3.zero;
            solidCount = 0;
            if (map == null) return null;

            int nx = map.Size.x, nz = map.Size.z;
            if (nx <= 0 || nz <= 0) return null;

            var floor = new bool[nx * nz];
            var roof = new bool[nx * nz];
            for (int z = 0; z < nz; z++)
            {
                for (int x = 0; x < nx; x++)
                {
                    var cell = new IntVec3(x, 0, z);
                    floor[z * nx + x] = map.terrainGrid.TerrainAt(cell) != null;
                    roof[z * nx + x] = map.roofGrid.RoofAt(cell) != null;
                }
            }

            var spans = new List<BuildingSpan>();
            var things = map.listerThings?.AllThings;
            if (things != null)
            {
                for (int i = 0; i < things.Count; i++)
                {
                    var thing = things[i];
                    if (!IsEligibleBuilding(thing)) continue;
                    RangeFor(thing.def, out int minLayer, out int maxLayer, out byte tag);
                    spans.Add(new BuildingSpan(thing.OccupiedRect(), minLayer, maxLayer, tag));
                }
            }

            if (!BuildCells(nx, nz, floor, spans, roof, out bool[] cells, out byte[] tags, out solidCount))
                return null;

            localOffset = LocalOffsetFor(map);
            return VoxelGrid.Build(cells, nx, LayerCount, nz, tags);
        }

        /// <summary>纯核心：地板/建筑/屋顶 → 占用位图 + tag。`floor`/`roof` 按 `[z*width+x]` 索引。</summary>
        public static bool BuildCells(int width, int depth, bool[] floor, IReadOnlyList<BuildingSpan> buildings,
            bool[] roof, out bool[] cells, out byte[] tags, out int solidCount)
        {
            cells = Array.Empty<bool>();
            tags = Array.Empty<byte>();
            solidCount = 0;
            if (width <= 0 || depth <= 0 || floor == null || floor.Length != width * depth) return false;
            if (roof != null && roof.Length != width * depth) return false;

            int count = width * depth * LayerCount;
            cells = new bool[count];
            tags = new byte[count];
            int solid = 0;

            // 层 1：地板（整张地图的每一格，如果有地形）
            for (int z = 0; z < depth; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!floor[z * width + x]) continue;
                    int idx = Index(width, x, GridYOf(FloorLayer), z);
                    cells[idx] = true;
                    tags[idx] = VoxelGrid.TagFloor;
                    solid++;
                }
            }

            // 层 2–6：建筑/墙（同一格多层）
            if (buildings != null)
            {
                for (int i = 0; i < buildings.Count; i++)
                {
                    var span = buildings[i];
                    for (int z = span.Rect.minZ; z <= span.Rect.maxZ; z++)
                    {
                        if (z < 0 || z >= depth) continue;
                        for (int x = span.Rect.minX; x <= span.Rect.maxX; x++)
                        {
                            if (x < 0 || x >= width) continue;
                            for (int layer = span.MinLayer; layer <= span.MaxLayer; layer++)
                            {
                                int idx = Index(width, x, GridYOf(layer), z);
                                if (!cells[idx]) solid++;
                                cells[idx] = true;
                                tags[idx] = span.Tag;
                            }
                        }
                    }
                }
            }

            // 层 7：屋顶
            if (roof != null)
            {
                for (int z = 0; z < depth; z++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if (!roof[z * width + x]) continue;
                        int idx = Index(width, x, GridYOf(RoofLayer), z);
                        if (!cells[idx]) solid++;
                        cells[idx] = true;
                        tags[idx] = VoxelGrid.TagRoof;
                    }
                }
            }

            solidCount = solid;
            return solid > 0;
        }

        /// <summary>增量：把一段"格矩形 × 层区间"置入/清除（只碰层 2–6 的网格，不碰地板/屋顶）。</summary>
        public static void ApplySpan(VoxelGrid? grid, int mapWidth, int mapDepth, CellRect rect, int minLayer, int maxLayer,
            byte tag, bool add)
        {
            if (grid == null) return;
            for (int z = rect.minZ; z <= rect.maxZ; z++)
            {
                if (z < 0 || z >= mapDepth) continue;
                for (int x = rect.minX; x <= rect.maxX; x++)
                {
                    if (x < 0 || x >= mapWidth) continue;
                    for (int layer = minLayer; layer <= maxLayer; layer++)
                        grid.SetCell(GridXOf(x), GridYOf(layer), GridZOf(z), add, tag);
                }
            }
        }

        /// <summary>增量：一格地形变化 → 层 1（"是地板就算"，地形为 null 时清空）。</summary>
        public static void ApplyTerrain(Map map, VoxelGrid? grid, IntVec3 cell)
        {
            if (grid == null || map == null || !cell.InBounds(map)) return;
            bool has = map.terrainGrid.TerrainAt(cell) != null;
            grid.SetCell(GridXOf(cell.x), GridYOf(FloorLayer), GridZOf(cell.z), has, VoxelGrid.TagFloor);
        }

        /// <summary>增量：一格屋顶变化 → 层 7。</summary>
        public static void ApplyRoof(Map map, VoxelGrid? grid, IntVec3 cell)
        {
            if (grid == null || map == null || !cell.InBounds(map)) return;
            bool has = map.roofGrid.RoofAt(cell) != null;
            grid.SetCell(GridXOf(cell.x), GridYOf(RoofLayer), GridZOf(cell.z), has, VoxelGrid.TagRoof);
        }

        /// <summary>
        /// **有壳**判定：地图最外圈每一格都有墙或门。
        /// 壳 = 生成器补的边界墙（`GenStep_RoomShell` / `GenStep_SpacePocketShell`）；无壳的图不启用精确体素。
        /// </summary>
        public static bool HasShell(Map? map)
        {
            if (map == null || !map.IsPocketMap) return false;
            return HasShell(map.Size.x, map.Size.z, cell => HasWallOrDoorAt(map, cell));
        }

        /// <summary>纯核心（headless 判据用）：最外圈每一格都满足 <paramref name="wallAt"/>。</summary>
        public static bool HasShell(int width, int depth, Func<IntVec3, bool> wallAt)
        {
            if (width <= 0 || depth <= 0 || wallAt == null) return false;
            for (int x = 0; x < width; x++)
            {
                if (!wallAt(new IntVec3(x, 0, 0))) return false;
                if (!wallAt(new IntVec3(x, 0, depth - 1))) return false;
            }
            for (int z = 1; z < depth - 1; z++)
            {
                if (!wallAt(new IntVec3(0, 0, z))) return false;
                if (!wallAt(new IntVec3(width - 1, 0, z))) return false;
            }
            return true;
        }

        private static bool HasWallOrDoorAt(Map map, IntVec3 cell)
        {
            if (!cell.InBounds(map)) return false;
            var things = map.thingGrid.ThingsListAt(cell);
            for (int i = 0; i < things.Count; i++)
            {
                var thing = things[i];
                if (thing is not Building b || b.Destroyed || !b.Spawned) continue;
                if (b.def?.building?.isWall == true || b is Building_Door) return true;
            }
            return false;
        }

        private static int Index(int width, int x, int y, int z) => (z * LayerCount + y) * width + x;

        /// <summary>一段建筑占用：格矩形 × 层区间 × tag。</summary>
        public readonly struct BuildingSpan
        {
            public readonly CellRect Rect;
            public readonly int MinLayer;
            public readonly int MaxLayer;
            public readonly byte Tag;

            public BuildingSpan(CellRect rect, int minLayer, int maxLayer, byte tag)
            {
                Rect = rect;
                MinLayer = minLayer;
                MaxLayer = maxLayer;
                Tag = tag;
            }
        }
    }
}
