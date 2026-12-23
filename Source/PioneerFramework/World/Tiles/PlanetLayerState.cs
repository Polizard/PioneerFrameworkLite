// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：6db2e16
using System;
using System.Collections.Generic;

namespace PioneerFramework.Tiles
{
    /// <summary>瓦片引用（原版 <c>PlanetTile</c> 的纯数据镜像：tileId + layerId，不持有 PlanetLayer 引用）。</summary>
    public readonly record struct PlanetTileRef(int TileId, int LayerId);

    /// <summary>
    /// 一格的道路/河流链接（原版 <c>SurfaceTile.RoadLink</c>/<c>RiverLink</c> 的纯数据镜像）：
    /// 邻居格 id + 定义（RoadDef / RiverDef）的 shortHash。链接恒在同一层内。
    /// </summary>
    public readonly record struct TileLink(int NeighborId, int DefShortHash);

    /// <summary>
    /// 一格瓦片的纯数据状态（原版 <c>Tile</c> + <c>SurfaceTile</c> 的字段镜像）。
    /// 全部按值/短哈希保存，不引用任何 Def / WorldFeature / PlanetLayer。
    /// <list type="bullet">
    /// <item><see cref="FeatureUniqueId"/>：原版 <c>Tile.feature.uniqueID</c>；-1 = 无 feature。</item>
    /// <item><see cref="Mutators"/>：原版 <c>Tile.mutatorsNullable</c> 各 <c>TileMutatorDef.shortHash</c>，按列表顺序。</item>
    /// <item><see cref="RiverDist"/>/<see cref="PotentialRoads"/>/<see cref="PotentialRivers"/>：原版 <c>SurfaceTile</c> 附加字段。</item>
    /// </list>
    /// </summary>
    public sealed class TileCellState
    {
        public int TileId { get; init; }
        public int LayerId { get; init; }
        public int BiomeShortHash { get; init; }
        public float Elevation { get; init; }
        public int Hilliness { get; init; }
        public float Temperature { get; init; }
        public float Rainfall { get; init; }
        public float Swampiness { get; init; }
        public float Pollution { get; init; }
        public int FeatureUniqueId { get; init; } = -1;
        public IReadOnlyList<int> Mutators { get; init; } = Array.Empty<int>();
        public int RiverDist { get; init; }
        public IReadOnlyList<TileLink> PotentialRoads { get; init; } = Array.Empty<TileLink>();
        public IReadOnlyList<TileLink> PotentialRivers { get; init; } = Array.Empty<TileLink>();
        /// <summary>
        /// P-3 逐格 tag：度量分组标签；默认 <see cref="PlanetTileTags.Default"/>（空串）= 旧数据/未指定。
        /// 运行时引擎层（原版 Tile）没有这个字段，由 PFL 的 per-layer 侧表合并进快照/写回（见 PlanetLayerTagStore）。
        /// </summary>
        public string Tag { get; init; } = PlanetTileTags.Default;
    }

    /// <summary>
    /// 一张 <c>PlanetLayer</c> 的完整纯数据表示（零引擎引用，可哈希、可单测）：
    /// 身份（LayerID / def 名 / radius / origin / viewCenter / viewAngle）+ 几何
    /// （verts / tileIDToVerts_offsets / tileIDToNeighbors_offsets / tileIDToNeighbors_values / averageTileSize）
    /// + 逐格数据（<see cref="TileCellState"/> 列表，下标即 tileId）。
    ///
    /// 约定：
    /// <list type="bullet">
    /// <item><see cref="Vertices"/> 是世界单位（原版 <c>verts</c> 的 float 位模式）；每格的顶点切片为
    /// <c>[VertexOffsets[i], i+1 &lt; CellCount ? VertexOffsets[i+1] : Vertices.Count)</c>。</item>
    /// <item>邻居值 <see cref="Neighbors"/> 每格切片同法用 <see cref="NeighborOffsets"/>。</item>
    /// <item>本类型只装数据；合法性（offsets 自洽、邻居对称、扇形不退化…）一律由 <see cref="PlanetTileRules"/> 判。</item>
    /// </list>
    /// </summary>
    public sealed class PlanetLayerState
    {
        public int LayerId { get; init; }
        public string DefName { get; init; } = string.Empty;
        public float Radius { get; init; }
        public TileVec3 Origin { get; init; }
        public TileVec3 ViewCenter { get; init; }
        public float ViewAngle { get; init; }
        public float AverageTileSize { get; init; }
        /// <summary>层字段 averageTileSize 的语义 = **默认 tag** 的 avg（P-3；旧层全默认 tag 时与旧算法逐位相同）。</summary>
        public float AverageTileSizeForTag(string tag) => PlanetTileGeometry.AverageTileSize(this, tag);
        /// <summary>全部出现过的 tag（含默认 tag）各自的 avg（只读副本；无同 tag 邻居对的 tag = 1f）。</summary>
        public IReadOnlyDictionary<string, float> AverageTileSizeByTag() => PlanetTileGeometry.AverageTileSizeByTag(this);

        public IReadOnlyList<TileVec3> Vertices { get; init; } = Array.Empty<TileVec3>();
        public IReadOnlyList<int> VertexOffsets { get; init; } = Array.Empty<int>();
        public IReadOnlyList<int> NeighborOffsets { get; init; } = Array.Empty<int>();
        public IReadOnlyList<PlanetTileRef> Neighbors { get; init; } = Array.Empty<PlanetTileRef>();
        public IReadOnlyList<TileCellState> Cells { get; init; } = Array.Empty<TileCellState>();

        /// <summary>格数（= <c>tileIDToNeighbors_offsets.Length</c>，原版 TilesCount 的纯数据口径）。</summary>
        public int CellCount => (Cells ?? Array.Empty<TileCellState>()).Count;

        /// <summary>几何指纹（vertices + 三组 offsets/邻居值 + averageTileSize）。</summary>
        public string GeometryHash() => PlanetLayerHash.GeometryHash(this);

        /// <summary>状态指纹（几何 + 身份字段 + 逐格数据）。</summary>
        public string StateHash() => PlanetLayerHash.StateHash(this);

        /// <summary>取第 tileId 格的顶点切片副本（越界/offsets 不合法直接抛：本方法假定 state 已通过校验）。</summary>
        public TileVec3[] CellVertices(int tileId)
        {
            IReadOnlyList<TileVec3> vertices = Vertices ?? Array.Empty<TileVec3>();
            IReadOnlyList<int> offsets = VertexOffsets ?? Array.Empty<int>();
            if (tileId < 0 || tileId >= offsets.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(tileId), "tileId 不在 VertexOffsets 范围内");
            }
            int start = offsets[tileId];
            int end = tileId + 1 < offsets.Count ? offsets[tileId + 1] : vertices.Count;
            if (start < 0 || end < start || end > vertices.Count)
            {
                throw new InvalidOperationException("VertexOffsets 不合法：无法切出第 " + tileId + " 格顶点");
            }
            TileVec3[] slice = new TileVec3[end - start];
            for (int i = 0; i < slice.Length; i++)
            {
                slice[i] = vertices[start + i];
            }
            return slice;
        }

        /// <summary>取第 tileId 格的邻居切片副本（越界/offsets 不合法直接抛）。</summary>
        public PlanetTileRef[] CellNeighbors(int tileId)
        {
            IReadOnlyList<PlanetTileRef> neighbors = Neighbors ?? Array.Empty<PlanetTileRef>();
            IReadOnlyList<int> offsets = NeighborOffsets ?? Array.Empty<int>();
            if (tileId < 0 || tileId >= offsets.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(tileId), "tileId 不在 NeighborOffsets 范围内");
            }
            int start = offsets[tileId];
            int end = tileId + 1 < offsets.Count ? offsets[tileId + 1] : neighbors.Count;
            if (start < 0 || end < start || end > neighbors.Count)
            {
                throw new InvalidOperationException("NeighborOffsets 不合法：无法切出第 " + tileId + " 格邻居");
            }
            PlanetTileRef[] slice = new PlanetTileRef[end - start];
            for (int i = 0; i < slice.Length; i++)
            {
                slice[i] = neighbors[start + i];
            }
            return slice;
        }
    }
}
