// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：81cd76b
using System;
using System.Collections.Generic;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 原版存档往返对"逐格数据"的量化镜像（纯逻辑）：把内存里的 <see cref="PlanetLayerState"/> 预测成
    /// **存盘一次再读回后**的样子，用于计算"读档时应得的 StateHash"。
    ///
    /// 为什么需要：原版 <c>SurfaceLayer.TilesToRawData()</c> 把逐格数据量化进 byte/ushort 数组，读档
    /// <c>RawDataToTiles()</c> 再还原 —— 内存里的原始 float（例如刚生成时的海拔/温度）存盘再读回会变。
    /// 若保存时直接存"内存态 StateHash"，读档重算必然对不上（误报）；所以保存时存**预测的读档后状态**指纹，
    /// 读档重算的真实 StateHash 与它逐字比对。几何（顶点/offsets/邻居/averageTileSize）与身份字段
    /// （LayerId/DefName/Radius/Origin/ViewCenter/ViewAngle，Scribe 用 "G9" 精确往返）原样保留，不做改动。
    ///
    /// 镜像的表（与 RimWorld 1.7 的 <c>SurfaceLayer.TilesToRawData/RawDataToTiles/Serialize*/Deserialize*</c> 一一对应：
    /// 只针对 <c>SurfaceTile</c>，因为本系统只编辑 <c>SurfaceTile</c> 的层）：
    /// <list type="bullet">
    /// <item>biome shortHash → ushort → 同值；</item>
    /// <item>elevation：<c>Clamp(RoundToInt((WaterCovered(≤0) ? e : Max(e,1)) + 8192),0,65535)</c>，读回 <c>q - 8192</c>（整数值 float）；</item>
    /// <item>hilliness：<c>(byte)h</c> → 读回同值；</item>
    /// <item>temperature：<c>Clamp(RoundToInt((t+300)*10),0,65535)</c> → 读回 <c>q/10f - 300f</c>；</item>
    /// <item>rainfall：<c>Clamp(RoundToInt(r),0,65535)</c> → 读回 <c>(float)q</c>；</item>
    /// <item>swampiness：<c>(byte)Clamp(RoundToInt(s*255),0,255)</c> → 读回 <c>b/255f</c>；</item>
    /// <item>pollution：<c>Clamp(RoundToInt(p*65535),0,65535)</c> → 读回 <c>q/65535f</c>；</item>
    /// <item>riverDist：<c>(byte)d</c> → 读回同值；feature：<c>(ushort)id</c>，65535=无 → 读回 -1；mutators 原序同值；</item>
    /// <item>potentialRoads/potentialRivers：原版只序列化 <c>neighbor.tileId &gt;= 本格 id</c> 且邻居在邻接表里的链接，
    /// 读回时按条目顺序把链接**同时加到两端**（起点 + 邻居，各自追加到列表尾）。</item>
    /// </list>
    /// 往返稳定：对"已读回的层"再做一次预测得到同一状态（可在沙盒对任意层自检）。
    /// </summary>
    public static class PlanetTileRoundTrip
    {
        /// <summary>预测"存盘再读回后"的状态（新对象；不改 <paramref name="live"/>）。</summary>
        public static PlanetLayerState PredictReloadedState(PlanetLayerState live)
        {
            if (live == null)
            {
                throw new ArgumentNullException(nameof(live));
            }
            IReadOnlyList<TileCellState> source = live.Cells ?? Array.Empty<TileCellState>();
            int count = source.Count;
            TileCellState[] cells = new TileCellState[count];
            for (int i = 0; i < count; i++)
            {
                TileCellState c = source[i];
                int hilliness = (byte)c.Hilliness;
                float elevation = QuantizeElevation(c.Elevation);
                float temperature = QuantizeTemperature(c.Temperature);
                float rainfall = QuantizeRainfall(c.Rainfall);
                float swampiness = QuantizeSwampiness(c.Swampiness);
                float pollution = QuantizePollution(c.Pollution);
                int riverDist = (byte)c.RiverDist;
                int feature = QuantizeFeature(c.FeatureUniqueId);
                cells[i] = new TileCellState
                {
                    TileId = c.TileId,
                    LayerId = c.LayerId,
                    BiomeShortHash = c.BiomeShortHash,
                    Elevation = elevation,
                    Hilliness = hilliness,
                    Temperature = temperature,
                    Rainfall = rainfall,
                    Swampiness = swampiness,
                    Pollution = pollution,
                    FeatureUniqueId = feature,
                    Mutators = c.Mutators ?? Array.Empty<int>(),
                    RiverDist = riverDist,
                    PotentialRoads = Array.Empty<TileLink>(),
                    PotentialRivers = Array.Empty<TileLink>(),
                    Tag = c.Tag ?? PlanetTileTags.Default,
                };
            }
            // 道路/河流：原版序列化→反序列化的对称展开（需要邻居表判断"邻居是否在邻接表里"）。
            Dictionary<int, List<TileLink>> roads = MirrorLinks(live, source, roads: true);
            Dictionary<int, List<TileLink>> rivers = MirrorLinks(live, source, roads: false);
            TileCellState[] finalCells = new TileCellState[count];
            for (int i = 0; i < count; i++)
            {
                TileCellState c = cells[i];
                finalCells[i] = new TileCellState
                {
                    TileId = c.TileId,
                    LayerId = c.LayerId,
                    BiomeShortHash = c.BiomeShortHash,
                    Elevation = c.Elevation,
                    Hilliness = c.Hilliness,
                    Temperature = c.Temperature,
                    Rainfall = c.Rainfall,
                    Swampiness = c.Swampiness,
                    Pollution = c.Pollution,
                    FeatureUniqueId = c.FeatureUniqueId,
                    Mutators = c.Mutators,
                    RiverDist = c.RiverDist,
                    PotentialRoads = roads.TryGetValue(i, out List<TileLink>? r) ? r.ToArray() : Array.Empty<TileLink>(),
                    PotentialRivers = rivers.TryGetValue(i, out List<TileLink>? v) ? v.ToArray() : Array.Empty<TileLink>(),
                    Tag = c.Tag,
                };
            }
            return new PlanetLayerState
            {
                LayerId = live.LayerId,
                DefName = live.DefName,
                Radius = live.Radius,
                Origin = live.Origin,
                ViewCenter = live.ViewCenter,
                ViewAngle = live.ViewAngle,
                AverageTileSize = live.AverageTileSize,
                Vertices = live.Vertices,
                VertexOffsets = live.VertexOffsets,
                NeighborOffsets = live.NeighborOffsets,
                Neighbors = live.Neighbors,
                Cells = finalCells,
            };
        }

        private static Dictionary<int, List<TileLink>> MirrorLinks(PlanetLayerState live, IReadOnlyList<TileCellState> cells, bool roads)
        {
            Dictionary<int, List<TileLink>> lists = new Dictionary<int, List<TileLink>>();
            int count = cells.Count;
            for (int i = 0; i < count; i++)
            {
                IReadOnlyList<TileLink>? links = roads ? cells[i].PotentialRoads : cells[i].PotentialRivers;
                if (links == null || links.Count == 0)
                {
                    continue;
                }
                for (int k = 0; k < links.Count; k++)
                {
                    TileLink link = links[k];
                    int neighbor = link.NeighborId;
                    // 原版 SerializeRoads/Rivers：if (riverLink.neighbor.tileId >= i) { GetNeighborId(i, neighbor.tileId) ... }
                    if (neighbor < i || neighbor >= count || neighbor == i)
                    {
                        continue;
                    }
                    if (!IsAdjacent(live, i, neighbor))
                    {
                        continue; // GetNeighborId < 0：原版报错并跳过
                    }
                    Add(lists, i, new TileLink(neighbor, link.DefShortHash));
                    Add(lists, neighbor, new TileLink(i, link.DefShortHash));
                }
            }
            return lists;
        }

        private static void Add(Dictionary<int, List<TileLink>> lists, int tile, TileLink link)
        {
            if (!lists.TryGetValue(tile, out List<TileLink>? list))
            {
                list = new List<TileLink>();
                lists[tile] = list;
            }
            list.Add(link);
        }

        private static bool IsAdjacent(PlanetLayerState state, int tile, int neighbor)
        {
            IReadOnlyList<PlanetTileRef> neighbors = state.Neighbors ?? Array.Empty<PlanetTileRef>();
            IReadOnlyList<int> offsets = state.NeighborOffsets ?? Array.Empty<int>();
            if (tile < 0 || tile >= offsets.Count)
            {
                return false;
            }
            int start = offsets[tile];
            int end = tile + 1 < offsets.Count ? offsets[tile + 1] : neighbors.Count;
            for (int k = start; k < end && k < neighbors.Count; k++)
            {
                if (neighbors[k].TileId == neighbor)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Unity <c>Mathf.RoundToInt(float)</c>：<c>(int)Math.Round((double)value)</c>（银行家舍入）。</summary>
        private static int RoundToInt(float value) => (int)Math.Round((double)value, MidpointRounding.ToEven);

        private static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);

        public static float QuantizeElevation(float elevation)
        {
            // SurfaceTile.WaterCovered => elevation <= 0f；原版：RoundToInt((WaterCovered ? elevation : Mathf.Max(elevation, 1f)) + 8192f) 夹到 ushort
            float v = elevation <= 0f ? elevation : (elevation > 1f ? elevation : 1f);
            int q = Clamp(RoundToInt(v + 8192f), 0, 65535);
            return q - 8192;
        }

        public static float QuantizeTemperature(float temperature)
        {
            int q = Clamp(RoundToInt((temperature + 300f) * 10f), 0, 65535);
            return (float)q / 10f - 300f;
        }

        public static float QuantizeRainfall(float rainfall)
        {
            int q = Clamp(RoundToInt(rainfall), 0, 65535);
            return q;
        }

        public static float QuantizeSwampiness(float swampiness)
        {
            int q = Clamp(RoundToInt(swampiness * 255f), 0, 255);
            return (float)q / 255f;
        }

        public static float QuantizePollution(float pollution)
        {
            int q = Clamp(RoundToInt(pollution * 65535f), 0, 65535);
            return (float)q / 65535f;
        }

        public static int QuantizeFeature(int uniqueId)
        {
            int saved = uniqueId < 0 ? 65535 : (int)(ushort)uniqueId;
            return saved == 65535 ? -1 : saved;
        }

        public static int QuantizeHilliness(int hilliness) => (byte)hilliness;
    }
}
