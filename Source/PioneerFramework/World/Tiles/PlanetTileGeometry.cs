using System;
using System.Collections.Generic;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 几何派生量的确定性算法（纯逻辑，零引擎依赖）。
    ///
    /// 目前只有"平均格大小"一项：与原版 <c>PlanetLayer.CalculateAverageTileSize</c> **逐算式同构**：
    /// <list type="bullet">
    /// <item>格中心 = 该格顶点的 float 累加平均（同原版 <c>IntGetTileCenter</c> 的累加顺序）；</item>
    /// <item>距离 = 原版 <c>Vector3.Distance</c> 同式：float 差 → float 平方和 → (float)Math.Sqrt；</item>
    /// <item>对所有格 i 的每个邻居 j 求和（每对相邻格计两次），double 累加，最后 (float)(sum / count)。</item>
    /// </list>
    /// 空层（格数 0）返回 1f（原版 <c>tileIDToNeighbors_offsets.Length == 0</c> 的早退）。
    /// **没有任何邻居对**（例如只剩 1 个孤立格：每格都是边界边）时也返回 1f —— 这是本系统对退化合法态
    /// 的确定约定：原版此处是 <c>0.0 / 0</c> → NaN（NaN 会让整层无法存档/无法通过校验），
    /// 而 1f 与空层同值、是"没有可测格距"的中性值。邻居 tileId 越界等**真错误**仍抛（不兜底）。
    ///
    /// 为什么要它：<see cref="PlanetTileDraft"/> 的产物必须自带与新几何一致的平均格大小
    /// （否则 <c>approximateDistanceInTiles / GetTileSize</c> 等仍按旧数走，且几何指纹会失真）。
    /// 用同一套 float 算式 ⇒ 对未改动几何的层，重算结果与原版存下的值逐位一致（同态重写 hash 不变）。
    /// </summary>
    public static class PlanetTileGeometry
    {
        /// <summary>从层状态算平均格大小（取 <see cref="PlanetLayerState"/> 的几何四数组）。</summary>
        public static float AverageTileSize(PlanetLayerState state)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            return AverageTileSize(state.Vertices, state.VertexOffsets, state.NeighborOffsets, state.Neighbors);
        }

        /// <summary>从几何四数组算平均格大小（原版 <c>CalculateAverageTileSize</c> 同式）。</summary>
        public static float AverageTileSize(IReadOnlyList<TileVec3>? vertices, IReadOnlyList<int>? vertexOffsets,
            IReadOnlyList<int>? neighborOffsets, IReadOnlyList<PlanetTileRef>? neighbors)
        {
            IReadOnlyList<int> neighborOffsetsList = neighborOffsets ?? Array.Empty<int>();
            if (neighborOffsetsList.Count == 0)
            {
                return 1f;
            }
            IReadOnlyList<int> vertexOffsetsList = vertexOffsets ?? Array.Empty<int>();
            if (vertexOffsetsList.Count != neighborOffsetsList.Count)
            {
                throw new ArgumentException("vertexOffsets 与 neighborOffsets 长度必须相等（都等于格数）", nameof(vertexOffsets));
            }
            IReadOnlyList<TileVec3> vertexList = vertices ?? Array.Empty<TileVec3>();
            IReadOnlyList<PlanetTileRef> neighborList = neighbors ?? Array.Empty<PlanetTileRef>();
            int cellCount = neighborOffsetsList.Count;
            double sum = 0.0;
            int count = 0;
            for (int i = 0; i < cellCount; i++)
            {
                TileVec3 center = Center(vertexList, vertexOffsetsList, i);
                int start = neighborOffsetsList[i];
                int end = i + 1 < cellCount ? neighborOffsetsList[i + 1] : neighborList.Count;
                for (int j = start; j < end; j++)
                {
                    int tileId = neighborList[j].TileId;
                    if (tileId < 0 || tileId >= cellCount)
                    {
                        throw new InvalidOperationException("邻居 tileId 越界：" + tileId + "（格数 " + cellCount + "）");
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

        /// <summary>格中心：顶点 float 累加平均（与原版 <c>IntGetTileCenter</c> 同序、同 float 运算）。</summary>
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

        /// <summary>两点距离：与原版 <c>Vector3.Distance</c>（(a-b).magnitude）同式。</summary>
        private static float Distance(TileVec3 a, TileVec3 b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }
}
