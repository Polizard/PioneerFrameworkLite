using System;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// 游戏侧适配器：把 PlanetTile / WorldObjects / 地表可降翻译成 LandingSiteFinder 的输入。
    /// **P0-2a 只提供查找，零调用者**；接线在 P0-2b。
    ///
    /// 世界格判定（D8）：同层 + 该格没有任何 WorldObject（本任务自己的落点标记除外）
    /// + PrimaryBiome 非 null 且非 impassable + hilliness != Impassable。
    /// 世界格没有 TerrainDef；「可通行 / 有 Heavy」是**地图格**判据，由
    /// `LandingFootprintService.Validate` 在落位时做，本适配器不重复。
    /// </summary>
    public static class LandingSiteQuery
    {
        /// <summary>P0-2b 可裁；P0-2a 只做默认值。</summary>
        public const int DefaultMaxRings = 12;

        /// <summary>找格；返回 PlanetTile（失败时 Invalid）。</summary>
        public static bool TryFind(PlanetTile start, int maxRings, LandingTaskData? owner,
            out PlanetTile tile, out LandingSiteResult result)
        {
            result = Search(start, maxRings, owner);
            if (result.Tile.HasValue)
            {
                LandingTile found = result.Tile.Value;
                tile = new PlanetTile(found.TileId, found.Layer);
                return true;
            }
            tile = PlanetTile.Invalid;
            return false;
        }

        public static LandingSiteResult Search(PlanetTile start, int maxRings, LandingTaskData? owner = null)
            => Search(start, maxRings, owner, null);

        /// <summary>测试缝：isLandable 为 null 时走游戏侧默认谓词。</summary>
        internal static LandingSiteResult Search(PlanetTile start, int maxRings, LandingTaskData? owner,
            Func<PlanetTile, bool>? isLandable)
        {
            if (!start.Valid || Find.World == null || Find.WorldObjects == null || Find.WorldGrid == null)
                return LandingSiteResult.InvalidStart();

            PlanetLayer layer;
            try { layer = start.Layer; }
            catch (Exception) { return LandingSiteResult.InvalidStart(); }
            if (layer == null || layer.TilesCount <= 0 || start.tileId >= layer.TilesCount)
                return LandingSiteResult.InvalidStart();

            Func<LandingTile, bool> predicate = isLandable == null
                ? tile => IsLandable(ToPlanetTile(tile), owner)
                : tile => isLandable(ToPlanetTile(tile));

            return LandingSiteFinder.Find(
                new LandingTile(layer.LayerID, start.tileId),
                layer.LayerID,
                layer.TilesCount,
                maxRings,
                Neighbours,
                predicate);
        }

        public static PlanetTile ToPlanetTile(LandingTile tile) => new PlanetTile(tile.TileId, tile.Layer);

        private static IReadOnlyList<LandingTile> Neighbours(LandingTile tile)
        {
            if (Find.WorldGrid == null || !Find.WorldGrid.PlanetLayers.TryGetValue(tile.Layer, out var layer) || layer == null)
                return Array.Empty<LandingTile>();

            var buffer = new List<PlanetTile>(6);
            layer.GetTileNeighbors(new PlanetTile(tile.TileId, layer), buffer);
            if (buffer.Count == 0) return Array.Empty<LandingTile>();

            var result = new LandingTile[buffer.Count];
            for (int i = 0; i < buffer.Count; i++)
                result[i] = new LandingTile(buffer[i].Layer.LayerID, buffer[i].tileId);
            return result;
        }

        /// <summary>
        /// 世界格可降：无 WorldObject（排除本任务自己的落点标记）+ 非 impassable biome + 非 impassable hilliness。
        /// 这是 D8 的「没有任何 WorldObject 且可降」；地图格的可通行/Heavy 不在这一层。
        /// </summary>
        private static bool IsLandable(PlanetTile tile, LandingTaskData? owner)
        {
            if (!tile.Valid) return false;
            foreach (WorldObject obj in Find.WorldObjects.ObjectsAt(tile))
            {
                if (owner != null && obj is LandingTransitWorldObject marker && ReferenceEquals(marker.Task, owner))
                    continue;
                return false;
            }

            Tile surface = tile.Tile;
            return surface != null && surface.PrimaryBiome != null && !surface.PrimaryBiome.impassable &&
                   surface.hilliness != Hilliness.Impassable;
        }
    }
}
