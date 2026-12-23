// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：1379b77
using System;
using System.Collections.Generic;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 纯几何度量（P-3 起带 tag）：
    /// <list type="bullet">
    /// <item><see cref="AverageTileSize(PlanetLayerState)"/> = **默认 tag** 的 avg（= 层字段 averageTileSize 的语义）；
    /// 旧层全默认 tag 时与旧算法逐位相同（同遍历顺序、同 float 中心、同 float 距离、同 double 累加、每对按有向邻居计两次）。</item>
    /// <item>按 tag 的 avg：只统计**两端 tag 相同且都等于该 tag** 的邻居对；跨 tag 邻居对不计入任何 tag；
    /// 某 tag 有瓦片但没有同 tag 邻居对 → 该 tag 1f；没有默认 tag 瓦片（或空层/无邻居对）→ 默认 tag 1f。</item>
    /// </list>
    /// </summary>
    public static class PlanetTileGeometry
    {
        /// <summary>默认 tag 的 avg（旧签名语义；= <see cref="AverageTileSize(PlanetLayerState, string)"/> 传默认 tag）。</summary>
        public static float AverageTileSize(PlanetLayerState state)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            return AverageTileSize(state, PlanetTileTags.Default);
        }

        /// <summary>
        /// 指定 tag 的 avg：仅两端 tag 都等于 <paramref name="tag"/> 的邻居对计入（每对按有向邻居计两次）。
        /// <paramref name="tag"/> 必须合法（非 null、长度/字符规则见 <see cref="PlanetTileTags"/>）；非法抛 <see cref="ArgumentException"/>。
        /// 旧状态（Cells 缺该项/为空）按默认 tag 处理。
        /// </summary>
        public static float AverageTileSize(PlanetLayerState state, string tag)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            if (!PlanetTileTags.IsValid(tag))
            {
                throw new ArgumentException("非法 tag：" + PlanetTileTags.Describe(tag), nameof(tag));
            }
            IReadOnlyList<int> neighborOffsetsList = state.NeighborOffsets ?? Array.Empty<int>();
            if (neighborOffsetsList.Count == 0)
            {
                return 1f;
            }
            IReadOnlyList<TileCellState> cells = state.Cells ?? Array.Empty<TileCellState>();
            string[] tagArray = BuildTagArray(cells, neighborOffsetsList.Count);
            return AverageTileSizeCore(state.Vertices ?? Array.Empty<TileVec3>(), state.VertexOffsets ?? Array.Empty<int>(),
                neighborOffsetsList, state.Neighbors ?? Array.Empty<PlanetTileRef>(), tagArray, tag);
        }

        /// <summary>旧算法（无 tag）：所有邻居对都计入（等价于全部格都是默认 tag 时的默认 tag avg）。保持逐位兼容。</summary>
        public static float AverageTileSize(IReadOnlyList<TileVec3>? vertices, IReadOnlyList<int>? vertexOffsets,
            IReadOnlyList<int>? neighborOffsets, IReadOnlyList<PlanetTileRef>? neighbors)
        {
            return AverageTileSizeCore(vertices ?? Array.Empty<TileVec3>(), vertexOffsets ?? Array.Empty<int>(),
                neighborOffsets ?? Array.Empty<int>(), neighbors ?? Array.Empty<PlanetTileRef>(), null, null);
        }

        /// <summary>
        /// P-3 逐格 tag 版（数组形态）：只统计两端 tag 相同且等于 <paramref name="tag"/> 的邻居对；
        /// <paramref name="cellTags"/> 为 null 或对应项为 null 时按默认 tag 处理。
        /// </summary>
        public static float AverageTileSize(IReadOnlyList<TileVec3>? vertices, IReadOnlyList<int>? vertexOffsets,
            IReadOnlyList<int>? neighborOffsets, IReadOnlyList<PlanetTileRef>? neighbors,
            IReadOnlyList<string>? cellTags, string tag)
        {
            if (!PlanetTileTags.IsValid(tag))
            {
                throw new ArgumentException("非法 tag：" + PlanetTileTags.Describe(tag), nameof(tag));
            }
            return AverageTileSizeCore(vertices ?? Array.Empty<TileVec3>(), vertexOffsets ?? Array.Empty<int>(),
                neighborOffsets ?? Array.Empty<int>(), neighbors ?? Array.Empty<PlanetTileRef>(), cellTags, tag);
        }

        /// <summary>
        /// 全部出现过的 tag（含默认 tag）→ 各自 avg 的只读字典（Ordinal 比较；每次调用新字典，调用方改了不影响别处）。
        /// 一次遍历同时累加各 tag，口径同 <see cref="AverageTileSize(PlanetLayerState, string)"/>：
        /// 两端同 tag 的邻居对才计入该 tag；某 tag 有瓦片但无同 tag 邻居对 → 1f；空层 → 空字典。
        /// </summary>
        public static IReadOnlyDictionary<string, float> AverageTileSizeByTag(PlanetLayerState state)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            Dictionary<string, float> result = new Dictionary<string, float>(StringComparer.Ordinal);
            IReadOnlyList<int> neighborOffsetsList = state.NeighborOffsets ?? Array.Empty<int>();
            IReadOnlyList<TileCellState> cells = state.Cells ?? Array.Empty<TileCellState>();
            int cellCount = neighborOffsetsList.Count;
            if (cellCount == 0)
            {
                return result;
            }
            string[] tagArray = BuildTagArray(cells, cellCount);
            Dictionary<string, SumCount> sums = new Dictionary<string, SumCount>(StringComparer.Ordinal);
            for (int i = 0; i < cellCount; i++)
            {
                string t = tagArray[i];
                if (!sums.ContainsKey(t))
                {
                    sums[t] = default(SumCount);
                }
            }
            IReadOnlyList<TileVec3> vertexList = state.Vertices ?? Array.Empty<TileVec3>();
            IReadOnlyList<int> vertexOffsetsList = state.VertexOffsets ?? Array.Empty<int>();
            if (vertexOffsetsList.Count != cellCount)
            {
                throw new ArgumentException("vertexOffsets 与 neighborOffsets 长度必须相等（都等于格数）", nameof(state));
            }
            IReadOnlyList<PlanetTileRef> neighborList = state.Neighbors ?? Array.Empty<PlanetTileRef>();
            for (int i = 0; i < cellCount; i++)
            {
                TileVec3 center = Center(vertexList, vertexOffsetsList, i);
                int start = neighborOffsetsList[i];
                int end = i + 1 < cellCount ? neighborOffsetsList[i + 1] : neighborList.Count;
                string ti = tagArray[i];
                for (int j = start; j < end; j++)
                {
                    int tileId = neighborList[j].TileId;
                    if (tileId < 0 || tileId >= cellCount)
                    {
                        throw new InvalidOperationException("邻居 tileId 越界：" + tileId + "（格数 " + cellCount + "）");
                    }
                    if (!string.Equals(tagArray[tileId], ti, StringComparison.Ordinal))
                    {
                        continue; // 跨 tag 邻居对不计入任何 tag
                    }
                    TileVec3 center2 = Center(vertexList, vertexOffsetsList, tileId);
                    SumCount current = sums[ti];
                    current.Sum += (double)Distance(center, center2);
                    current.Count++;
                    sums[ti] = current;
                }
            }
            foreach (KeyValuePair<string, SumCount> pair in sums)
            {
                float avg = pair.Value.Count == 0 ? 1f : (float)(pair.Value.Sum / (double)pair.Value.Count);
                result[pair.Key] = avg;
            }
            return result;
        }

        private struct SumCount
        {
            public double Sum;
            public int Count;
        }

        private static string[] BuildTagArray(IReadOnlyList<TileCellState> cells, int cellCount)
        {
            string[] tags = new string[cellCount];
            int usable = cells != null ? cells.Count : 0;
            for (int i = 0; i < cellCount; i++)
            {
                if (i < usable && cells![i] != null)
                {
                    tags[i] = PlanetTileTags.OrDefault(cells[i].Tag);
                }
                else
                {
                    tags[i] = PlanetTileTags.Default;
                }
            }
            return tags;
        }

        private static float AverageTileSizeCore(IReadOnlyList<TileVec3> vertexList, IReadOnlyList<int> vertexOffsetsList,
            IReadOnlyList<int> neighborOffsetsList, IReadOnlyList<PlanetTileRef> neighborList,
            IReadOnlyList<string>? cellTags, string? filterTag)
        {
            if (neighborOffsetsList.Count == 0)
            {
                return 1f;
            }
            if (vertexOffsetsList.Count != neighborOffsetsList.Count)
            {
                throw new ArgumentException("vertexOffsets 与 neighborOffsets 长度必须相等（都等于格数）", "vertexOffsets");
            }
            int cellCount = neighborOffsetsList.Count;
            double sum = 0.0;
            int count = 0;
            for (int i = 0; i < cellCount; i++)
            {
                TileVec3 center = Center(vertexList, vertexOffsetsList, i);
                int start = neighborOffsetsList[i];
                int end = i + 1 < cellCount ? neighborOffsetsList[i + 1] : neighborList.Count;
                string? tagI = null;
                if (filterTag != null)
                {
                    tagI = CellTag(cellTags, i);
                    if (!string.Equals(tagI, filterTag, StringComparison.Ordinal))
                    {
                        continue;
                    }
                }
                for (int j = start; j < end; j++)
                {
                    int tileId = neighborList[j].TileId;
                    if (tileId < 0 || tileId >= cellCount)
                    {
                        throw new InvalidOperationException("邻居 tileId 越界：" + tileId + "（格数 " + cellCount + "）");
                    }
                    if (filterTag != null && !string.Equals(CellTag(cellTags, tileId), filterTag, StringComparison.Ordinal))
                    {
                        continue; // 跨 tag（或非本 tag）邻居对不计入
                    }
                    TileVec3 center2 = Center(vertexList, vertexOffsetsList, tileId);
                    sum += (double)Distance(center, center2);
                    count++;
                }
            }
            if (count == 0)
            {
                return 1f;
            }
            return (float)(sum / (double)count);
        }

        private static string CellTag(IReadOnlyList<string>? cellTags, int index)
        {
            if (cellTags == null || index < 0 || index >= cellTags.Count || cellTags[index] == null)
            {
                return PlanetTileTags.Default;
            }
            return cellTags[index];
        }

        private static TileVec3 Center(IReadOnlyList<TileVec3> vertices, IReadOnlyList<int> vertexOffsets, int tileId)
        {
            int start = vertexOffsets[tileId];
            int end = tileId + 1 < vertexOffsets.Count ? vertexOffsets[tileId + 1] : vertices.Count;
            float x = 0f;
            float y = 0f;
            float z = 0f;
            int n = 0;
            for (int i = start; i < end; i++)
            {
                TileVec3 point = vertices[i];
                x += point.X;
                y += point.Y;
                z += point.Z;
                n++;
            }
            return new TileVec3(x / n, y / n, z / n);
        }

        private static float Distance(TileVec3 a, TileVec3 b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }
}
