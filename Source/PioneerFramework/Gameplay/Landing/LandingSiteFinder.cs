using System;
using System.Collections.Generic;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// 一层里的一个 tile（层 + 层内 id）。纯数据，不引用 Verse/RimWorld。
    /// </summary>
    public readonly struct LandingTile : IEquatable<LandingTile>, IComparable<LandingTile>
    {
        public readonly int Layer;
        public readonly int TileId;

        public LandingTile(int layer, int tileId)
        {
            Layer = layer;
            TileId = tileId;
        }

        public bool Equals(LandingTile other) => Layer == other.Layer && TileId == other.TileId;

        public override bool Equals(object? obj) => obj is LandingTile other && Equals(other);

        public override int GetHashCode() => unchecked((Layer * 397) ^ TileId);

        public int CompareTo(LandingTile other)
        {
            int byLayer = Layer.CompareTo(other.Layer);
            return byLayer != 0 ? byLayer : TileId.CompareTo(other.TileId);
        }

        public override string ToString() => "(" + Layer + "," + TileId + ")";
    }

    public enum LandingSiteFailure
    {
        None = 0,
        InvalidStart = 1,
        NoSite = 2,
    }

    /// <summary>
    /// 找格结果。失败时 <see cref="Tile"/> 为 null；<see cref="Rings"/> = 实际搜到的最大圈数；
    /// <see cref="HitMaxRings"/> = 是否因为 maxRings 截断（后面可能还有格，本会话不扩）。
    /// </summary>
    public readonly struct LandingSiteResult
    {
        public readonly LandingTile? Tile;
        public readonly int Rings;
        public readonly LandingSiteFailure Failure;
        public readonly bool HitMaxRings;

        private LandingSiteResult(LandingTile? tile, int rings, LandingSiteFailure failure, bool hitMaxRings)
        {
            Tile = tile;
            Rings = rings;
            Failure = failure;
            HitMaxRings = hitMaxRings;
        }

        public bool Found => Tile.HasValue;

        internal static LandingSiteResult Ok(LandingTile tile, int rings) =>
            new(tile, rings, LandingSiteFailure.None, false);

        internal static LandingSiteResult InvalidStart() =>
            new(null, 0, LandingSiteFailure.InvalidStart, false);

        internal static LandingSiteResult NoSite(int rings, bool hitMaxRings) =>
            new(null, rings, LandingSiteFailure.NoSite, hitMaxRings);
    }

    /// <summary>
    /// P0-1 找落点纯核：从起点开始按 BFS 一圈一圈外扩；环内按 tileId 升序；
    /// 第一个满足谓词的格即结果。不引用 Verse/RimWorld，headless 可测。
    ///
    /// 契约：
    /// - <paramref name="neighbours"/> 返回同一层的相邻格；顺序不限、可重复；纯核会去重并按 tileId 排序。
    /// - <paramref name="isLandable"/> = 「该格没有任何 WorldObject，且可降」的合取；
    ///   游戏侧适配器负责把同层 / 非 impassable / 可通行 / 有 Heavy 翻译成这个布尔。
    /// - 起点必须满足 start.Layer == layer、0 &lt;= start.TileId &lt; layerTilesCount；否则 InvalidStart。
    /// - 失败不返回格（Tile = null）；全占/超出最大圈都返回 NoSite，用 Rings/HitMaxRings 区分。
    /// </summary>
    public static class LandingSiteFinder
    {
        public static LandingSiteResult Find(
            LandingTile start,
            int layer,
            int layerTilesCount,
            int maxRings,
            Func<LandingTile, IReadOnlyList<LandingTile>> neighbours,
            Func<LandingTile, bool> isLandable)
        {
            if (neighbours == null) throw new ArgumentNullException(nameof(neighbours));
            if (isLandable == null) throw new ArgumentNullException(nameof(isLandable));
            if (maxRings < 0) throw new ArgumentOutOfRangeException(nameof(maxRings));
            if (layerTilesCount < 0) throw new ArgumentOutOfRangeException(nameof(layerTilesCount));

            if (start.Layer != layer || layer < 0 || start.TileId < 0 || start.TileId >= layerTilesCount)
                return LandingSiteResult.InvalidStart();

            // 起点空 ⇒ 原地、0 圈。
            if (isLandable(start)) return LandingSiteResult.Ok(start, 0);
            if (maxRings == 0) return LandingSiteResult.NoSite(0, false);

            var visited = new HashSet<LandingTile> { start };
            var frontier = new List<LandingTile> { start };
            int lastRing = 0;

            for (int ring = 1; ring <= maxRings; ring++)
            {
                var next = new List<LandingTile>();
                for (int i = 0; i < frontier.Count; i++)
                {
                    IReadOnlyList<LandingTile>? adjacent = neighbours(frontier[i]);
                    if (adjacent == null) continue;
                    for (int j = 0; j < adjacent.Count; j++)
                    {
                        LandingTile tile = adjacent[j];
                        // 错层/越界：适配器契约之外，防御性跳过（不猜另一层的 id 含义）。
                        if (tile.Layer != layer || tile.TileId < 0 || tile.TileId >= layerTilesCount) continue;
                        if (!visited.Add(tile)) continue;
                        next.Add(tile);
                    }
                }

                if (next.Count == 0) return LandingSiteResult.NoSite(lastRing, false);

                next.Sort(); // 环内 tileId 升序；层已一致。
                for (int i = 0; i < next.Count; i++)
                    if (isLandable(next[i])) return LandingSiteResult.Ok(next[i], ring);

                frontier = next;
                lastRing = ring;
            }

            // 还有未展开的 frontier ⇒ 被 maxRings 截断；否则是搜索空间本身穷尽。
            return LandingSiteResult.NoSite(lastRing, true);
        }
    }
}
