// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：6db2e16
using System;
using System.Collections.Generic;
using System.Globalization;

namespace PioneerFramework.Tiles
{
    /// <summary>一条校验错误（稳定错误码 + 可读细节）。校验器一次列全，不逐条抛。</summary>
    public readonly record struct PlanetTileError(string Code, string Detail)
    {
        public override string ToString() => Code + ": " + Detail;
    }

    /// <summary>
    /// <see cref="PlanetLayerState"/> 的校验器（计划 §二/§四）：**一次列全所有问题**，返回列表，不抛。
    ///
    /// 判据：
    /// <list type="bullet">
    /// <item>身份：LayerId ≥ 0、DefName 非空、Radius 有限且 &gt; 0、ViewAngle / Origin / ViewCenter 有限、
    /// averageTileSize 有限且 ≥ 0 且不是 NaN；</item>
    /// <item>结构：VertexOffsets / NeighborOffsets 长度 = 格数、首项 0、非递减、不越界；</item>
    /// <item>逐格：TileId = 下标、LayerId = 层 LayerId、各 float 有限、shortHash 在 ushort 范围内；</item>
    /// <item>顶点：每格 ≥ 3 个有限顶点；首点扇形三角化 (v0, vj, vj+1) 叉积不得为零向量（退化检测）；</item>
    /// <item>邻居：同层、范围 [0, 格数)、无自邻、无重复、双向对称；**邻居数 ≤ 该格顶点数（边数）**；
    /// 每个邻居必须与该格共享至少一条几何边（点 key 位模式精确相等，-0 与 +0 同点）；
    /// 每条被两格共用的边，两格必须互为邻居；同一条边不得被三格及以上共用；</item>
    /// <item>链接：道路/河流链接的邻居 id 在范围内、def shortHash 在 ushort 范围内。</item>
    /// </list>
    ///
    /// ★ **边界边（开口）是合法的**（2026-12-21 P2 沙盒实测修正）：原版 <see cref="RimWorld.Planet.PlanetLayer"/>
    /// 按 <c>viewAngle</c> 只保留可见球冠（地球 root 层 subdivisions=10 / viewAngle=54° / 119904 格），
    /// 球冠边缘的瓦片天然有"没有邻格的边"（1132 格邻居数 3–5 &lt; 顶点数 6，且邻居表对称、无其它错误）。
    /// 因此这里的规则是"邻居数 ≤ 边数 + 每个邻居共享边 + 每条共用边双向在册"，**不是**"邻居数 = 边数"
    /// （计划初稿的等式只在闭合网格上成立）。异形多边形（任意 ≥3 边）合法。
    /// </summary>
    public static class PlanetTileRules
    {
        public const string StateNull = "StateNull";
        public const string LayerIdInvalid = "LayerIdInvalid";
        public const string LayerDefNameMissing = "LayerDefNameMissing";
        public const string LayerRadiusInvalid = "LayerRadiusInvalid";
        public const string LayerViewAngleNotFinite = "LayerViewAngleNotFinite";
        public const string LayerPointNotFinite = "LayerPointNotFinite";
        public const string AverageTileSizeInvalid = "AverageTileSizeInvalid";
        public const string GeometryListMissing = "GeometryListMissing";
        public const string CellNull = "CellNull";
        public const string VertexOffsetsCountMismatch = "VertexOffsetsCountMismatch";
        public const string NeighborOffsetsCountMismatch = "NeighborOffsetsCountMismatch";
        public const string VertexOffsetsInvalid = "VertexOffsetsInvalid";
        public const string NeighborOffsetsInvalid = "NeighborOffsetsInvalid";
        public const string CellIdOutOfOrder = "CellIdOutOfOrder";
        public const string CellLayerMismatch = "CellLayerMismatch";
        public const string TileVerticesTooFew = "TileVerticesTooFew";
        public const string TileVertexNotFinite = "TileVertexNotFinite";
        public const string TileValueNotFinite = "TileValueNotFinite";
        public const string TileFanDegenerate = "TileFanDegenerate";
        public const string TileEdgeDegenerate = "TileEdgeDegenerate";
        public const string NeighborOutOfRange = "NeighborOutOfRange";
        public const string NeighborLayerMismatch = "NeighborLayerMismatch";
        public const string NeighborSelf = "NeighborSelf";
        public const string NeighborDuplicate = "NeighborDuplicate";
        /// <summary>邻居数 &gt; 该格顶点数（边数）：多了。</summary>
        public const string NeighborCountExceedsEdgeCount = "NeighborCountExceedsEdgeCount";
        /// <summary>列出的邻居与该格不共享任何一条几何边。</summary>
        public const string NeighborNotSharingEdge = "NeighborNotSharingEdge";
        /// <summary>两格共享一条几何边，但邻居表里没有互为邻居（邻接不完整）。</summary>
        public const string NeighborMissingAcrossSharedEdge = "NeighborMissingAcrossSharedEdge";
        /// <summary>同一条几何边被三格及以上共用（歧义）。</summary>
        public const string EdgeSharedByMoreThanTwoCells = "EdgeSharedByMoreThanTwoCells";
        public const string NeighborNotSymmetric = "NeighborNotSymmetric";
        public const string ShortHashOutOfRange = "ShortHashOutOfRange";
        public const string FeatureUniqueIdOutOfRange = "FeatureUniqueIdOutOfRange";
        public const string HillinessOutOfRange = "HillinessOutOfRange";
        public const string RoadNeighborOutOfRange = "RoadNeighborOutOfRange";
        public const string RiverNeighborOutOfRange = "RiverNeighborOutOfRange";
        /// <summary>P-3：逐格 Tag 非法（null / 超长 / 含控制字符）。</summary>
        public const string TileTagInvalid = "TileTagInvalid";

        private readonly record struct EdgeKey(TilePointKey A, TilePointKey B);

        /// <summary>校验是否零错误。</summary>
        public static bool IsValid(PlanetLayerState? state) => Validate(state).Count == 0;

        /// <summary>一次列全所有问题（身份 → 结构 → 逐格 → 顶点/扇形 → 几何边表 → 邻居 → 链接）。</summary>
        public static IReadOnlyList<PlanetTileError> Validate(PlanetLayerState? state)
        {
            List<PlanetTileError> errors = new List<PlanetTileError>();
            if (state == null)
            {
                errors.Add(new PlanetTileError(StateNull, "state=null"));
                return errors;
            }

            // ── 身份 ──
            if (state.LayerId < 0)
            {
                errors.Add(new PlanetTileError(LayerIdInvalid, "LayerId=" + state.LayerId.ToString(CultureInfo.InvariantCulture)));
            }
            string defName = state.DefName ?? string.Empty;
            if (defName.Length == 0)
            {
                errors.Add(new PlanetTileError(LayerDefNameMissing, "DefName 为空"));
            }
            if (!(state.Radius > 0f) || !float.IsFinite(state.Radius))
            {
                errors.Add(new PlanetTileError(LayerRadiusInvalid, "Radius=" + FormatFloat(state.Radius)));
            }
            if (!float.IsFinite(state.ViewAngle))
            {
                errors.Add(new PlanetTileError(LayerViewAngleNotFinite, "ViewAngle=" + FormatFloat(state.ViewAngle)));
            }
            if (!state.Origin.IsFinite)
            {
                errors.Add(new PlanetTileError(LayerPointNotFinite, "Origin=" + FormatPoint(state.Origin)));
            }
            if (!state.ViewCenter.IsFinite)
            {
                errors.Add(new PlanetTileError(LayerPointNotFinite, "ViewCenter=" + FormatPoint(state.ViewCenter)));
            }
            if (!float.IsFinite(state.AverageTileSize) || state.AverageTileSize < 0f)
            {
                errors.Add(new PlanetTileError(AverageTileSizeInvalid, "AverageTileSize=" + FormatFloat(state.AverageTileSize)));
            }

            // ── 列表存在性 ──
            if (state.Cells == null)
            {
                errors.Add(new PlanetTileError(GeometryListMissing, "Cells=null"));
                return errors;
            }
            IReadOnlyList<TileVec3> vertices = state.Vertices ?? Array.Empty<TileVec3>();
            IReadOnlyList<int> vertexOffsets = state.VertexOffsets ?? Array.Empty<int>();
            IReadOnlyList<int> neighborOffsets = state.NeighborOffsets ?? Array.Empty<int>();
            IReadOnlyList<PlanetTileRef> neighbors = state.Neighbors ?? Array.Empty<PlanetTileRef>();
            IReadOnlyList<TileCellState> cells = state.Cells;
            if (state.Vertices == null)
            {
                errors.Add(new PlanetTileError(GeometryListMissing, "Vertices=null"));
            }
            if (state.VertexOffsets == null)
            {
                errors.Add(new PlanetTileError(GeometryListMissing, "VertexOffsets=null"));
            }
            if (state.NeighborOffsets == null)
            {
                errors.Add(new PlanetTileError(GeometryListMissing, "NeighborOffsets=null"));
            }
            if (state.Neighbors == null)
            {
                errors.Add(new PlanetTileError(GeometryListMissing, "Neighbors=null"));
            }

            // ── 结构：offsets ──
            int cellCount = cells.Count;
            bool vertexOffsetsOk = ValidateOffsets("VertexOffsets", vertexOffsets, vertices.Count, cellCount, errors,
                VertexOffsetsCountMismatch, VertexOffsetsInvalid);
            bool neighborOffsetsOk = ValidateOffsets("NeighborOffsets", neighborOffsets, neighbors.Count, cellCount, errors,
                NeighborOffsetsCountMismatch, NeighborOffsetsInvalid);

            // ── 逐格：数据 + 顶点/扇形；同时准备几何边表 ──
            bool[] geometryUsable = new bool[cellCount];
            Dictionary<EdgeKey, List<int>>? edgeOwners = vertexOffsetsOk ? new Dictionary<EdgeKey, List<int>>() : null;
            for (int i = 0; i < cellCount; i++)
            {
                TileCellState? cell = cells[i];
                if (cell == null)
                {
                    errors.Add(new PlanetTileError(CellNull, "cells[" + i.ToString(CultureInfo.InvariantCulture) + "]=null"));
                    continue;
                }
                string tile = "tile=" + i.ToString(CultureInfo.InvariantCulture);
                if (cell.TileId != i)
                {
                    errors.Add(new PlanetTileError(CellIdOutOfOrder, tile + " TileId=" + cell.TileId.ToString(CultureInfo.InvariantCulture)));
                }
                if (cell.LayerId != state.LayerId)
                {
                    errors.Add(new PlanetTileError(CellLayerMismatch, tile + " 格 LayerId=" + cell.LayerId.ToString(CultureInfo.InvariantCulture)
                        + " 层 LayerId=" + state.LayerId.ToString(CultureInfo.InvariantCulture)));
                }
                CheckFinite(errors, tile, "Elevation", cell.Elevation);
                CheckFinite(errors, tile, "Temperature", cell.Temperature);
                CheckFinite(errors, tile, "Rainfall", cell.Rainfall);
                CheckFinite(errors, tile, "Swampiness", cell.Swampiness);
                CheckFinite(errors, tile, "Pollution", cell.Pollution);
                string tagReason;
                if (!PlanetTileTags.TryValidate(cell.Tag, out tagReason))
                {
                    errors.Add(new PlanetTileError(TileTagInvalid, tile + " Tag " + PlanetTileTags.Describe(cell.Tag) + "：" + tagReason));
                }
                if (cell.Hilliness < 0 || cell.Hilliness > 255)
                {
                    errors.Add(new PlanetTileError(HillinessOutOfRange, tile + " Hilliness=" + cell.Hilliness.ToString(CultureInfo.InvariantCulture)));
                }
                if (cell.BiomeShortHash < 0 || cell.BiomeShortHash > 65535)
                {
                    errors.Add(new PlanetTileError(ShortHashOutOfRange, tile + " BiomeShortHash=" + cell.BiomeShortHash.ToString(CultureInfo.InvariantCulture)));
                }
                if (cell.FeatureUniqueId < -1)
                {
                    errors.Add(new PlanetTileError(FeatureUniqueIdOutOfRange, tile + " FeatureUniqueId=" + cell.FeatureUniqueId.ToString(CultureInfo.InvariantCulture)));
                }
                IReadOnlyList<int> mutators = cell.Mutators ?? Array.Empty<int>();
                for (int m = 0; m < mutators.Count; m++)
                {
                    if (mutators[m] < 0 || mutators[m] > 65535)
                    {
                        errors.Add(new PlanetTileError(ShortHashOutOfRange, tile + " Mutators[" + m.ToString(CultureInfo.InvariantCulture) + "]=" + mutators[m].ToString(CultureInfo.InvariantCulture)));
                    }
                }
                CheckLinks(errors, tile, cell.PotentialRoads, cellCount, RoadNeighborOutOfRange);
                CheckLinks(errors, tile, cell.PotentialRivers, cellCount, RiverNeighborOutOfRange);

                if (!vertexOffsetsOk)
                {
                    continue;
                }
                int vertexStart = vertexOffsets[i];
                int vertexEnd = i + 1 < vertexOffsets.Count ? vertexOffsets[i + 1] : vertices.Count;
                int vertexCount = vertexEnd - vertexStart;
                if (vertexCount < 3)
                {
                    errors.Add(new PlanetTileError(TileVerticesTooFew, tile + " 顶点数=" + vertexCount.ToString(CultureInfo.InvariantCulture)));
                    continue;
                }
                bool allFinite = true;
                for (int k = vertexStart; k < vertexEnd; k++)
                {
                    TileVec3 point = vertices[k];
                    if (!point.IsFinite)
                    {
                        allFinite = false;
                        errors.Add(new PlanetTileError(TileVertexNotFinite, tile + " 顶点#" + (k - vertexStart).ToString(CultureInfo.InvariantCulture)
                            + "=" + FormatPoint(point)));
                    }
                }
                if (!allFinite)
                {
                    continue;
                }
                CheckFan(errors, tile, vertices, vertexStart, vertexCount);
                // 几何边表：点 key 位模式精确相等（-0 与 +0 同点）；零长度边 → 退化，该格不参与边匹配
                TilePointKey[] keys = new TilePointKey[vertexCount];
                for (int k = 0; k < vertexCount; k++)
                {
                    keys[k] = TilePointKey.Of(vertices[vertexStart + k]);
                }
                bool edgesOk = true;
                for (int k = 0; k < vertexCount; k++)
                {
                    TilePointKey a = keys[k];
                    TilePointKey b = keys[(k + 1) % vertexCount];
                    if (a.CompareTo(b) == 0)
                    {
                        edgesOk = false;
                        continue;
                    }
                    EdgeKey edge = a.CompareTo(b) < 0 ? new EdgeKey(a, b) : new EdgeKey(b, a);
                    if (!edgeOwners!.TryGetValue(edge, out List<int>? owners))
                    {
                        owners = new List<int>(2);
                        edgeOwners[edge] = owners;
                    }
                    owners.Add(i);
                }
                geometryUsable[i] = edgesOk;
            }

            // ── 几何边表 → 每格的"共享边伙伴"集合 + 歧义/缺口错误 ──
            HashSet<int>[]? partners = edgeOwners != null ? new HashSet<int>[cellCount] : null;
            if (partners != null)
            {
                for (int i = 0; i < cellCount; i++)
                {
                    partners[i] = new HashSet<int>();
                }
                foreach (KeyValuePair<EdgeKey, List<int>> pair in edgeOwners!)
                {
                    List<int> owners = pair.Value;
                    if (owners.Count == 1)
                    {
                        continue; // 边界边（开口）：没有邻格，合法
                    }
                    if (owners.Count != 2)
                    {
                        errors.Add(new PlanetTileError(EdgeSharedByMoreThanTwoCells, "一条几何边被 " + owners.Count.ToString(CultureInfo.InvariantCulture)
                            + " 格共用：" + JoinInts(owners)));
                        continue;
                    }
                    int first = owners[0];
                    int second = owners[1];
                    if (first == second)
                    {
                        errors.Add(new PlanetTileError(EdgeSharedByMoreThanTwoCells, "同一格的两条边重合：tile=" + first.ToString(CultureInfo.InvariantCulture)));
                        continue;
                    }
                    if (geometryUsable[first] && geometryUsable[second])
                    {
                        partners[first].Add(second);
                        partners[second].Add(first);
                    }
                }
            }

            // ── 邻居 ──
            if (neighborOffsetsOk)
            {
                for (int i = 0; i < cellCount; i++)
                {
                    TileCellState? cell = cells[i];
                    if (cell == null)
                    {
                        continue;
                    }
                    HashSet<int>? partnersOfCell = partners != null && vertexOffsetsOk && geometryUsable[i] ? partners[i] : null;
                    string tile = "tile=" + i.ToString(CultureInfo.InvariantCulture);
                    int neighborStart = neighborOffsets[i];
                    int neighborEnd = i + 1 < neighborOffsets.Count ? neighborOffsets[i + 1] : neighbors.Count;
                    int neighborCount = neighborEnd - neighborStart;
                    int vertexCount = vertexOffsetsOk
                        ? (i + 1 < vertexOffsets.Count ? vertexOffsets[i + 1] : vertices.Count) - vertexOffsets[i]
                        : -1;
                    if (vertexOffsetsOk && neighborCount > vertexCount)
                    {
                        errors.Add(new PlanetTileError(NeighborCountExceedsEdgeCount, tile + " 邻居数=" + neighborCount.ToString(CultureInfo.InvariantCulture)
                            + " 顶点数(边数)=" + vertexCount.ToString(CultureInfo.InvariantCulture)));
                    }
                    HashSet<int> seen = new HashSet<int>();
                    for (int k = neighborStart; k < neighborEnd; k++)
                    {
                        PlanetTileRef neighbor = neighbors[k];
                        if (neighbor.LayerId != state.LayerId)
                        {
                            errors.Add(new PlanetTileError(NeighborLayerMismatch, tile + " 邻居#" + (k - neighborStart).ToString(CultureInfo.InvariantCulture)
                                + " layerId=" + neighbor.LayerId.ToString(CultureInfo.InvariantCulture) + " 层 LayerId=" + state.LayerId.ToString(CultureInfo.InvariantCulture)));
                        }
                        if (neighbor.TileId < 0 || neighbor.TileId >= cellCount)
                        {
                            errors.Add(new PlanetTileError(NeighborOutOfRange, tile + " 邻居#" + (k - neighborStart).ToString(CultureInfo.InvariantCulture)
                                + " tileId=" + neighbor.TileId.ToString(CultureInfo.InvariantCulture) + " 格数=" + cellCount.ToString(CultureInfo.InvariantCulture)));
                            continue;
                        }
                        if (neighbor.TileId == i)
                        {
                            errors.Add(new PlanetTileError(NeighborSelf, tile + " 邻居表里出现自身"));
                            continue;
                        }
                        if (!seen.Add(neighbor.TileId))
                        {
                            errors.Add(new PlanetTileError(NeighborDuplicate, tile + " 邻居表里重复出现 tileId=" + neighbor.TileId.ToString(CultureInfo.InvariantCulture)));
                        }
                        if (neighbor.LayerId == state.LayerId && !HasNeighbor(neighbors, neighborOffsets, neighbor.TileId, i))
                        {
                            errors.Add(new PlanetTileError(NeighborNotSymmetric, tile + " → " + neighbor.TileId.ToString(CultureInfo.InvariantCulture)
                                + " 但 " + neighbor.TileId.ToString(CultureInfo.InvariantCulture) + " 的邻居表里没有 " + i.ToString(CultureInfo.InvariantCulture)));
                        }
                        if (partnersOfCell != null && geometryUsable[neighbor.TileId] && !partnersOfCell.Contains(neighbor.TileId))
                        {
                            errors.Add(new PlanetTileError(NeighborNotSharingEdge, tile + " 的邻居 " + neighbor.TileId.ToString(CultureInfo.InvariantCulture)
                                + " 与该格不共享任何几何边"));
                        }
                    }
                    if (partnersOfCell != null)
                    {
                        foreach (int partner in partnersOfCell)
                        {
                            if (!seen.Contains(partner))
                            {
                                errors.Add(new PlanetTileError(NeighborMissingAcrossSharedEdge, tile + " 与 " + partner.ToString(CultureInfo.InvariantCulture)
                                    + " 共享几何边，但邻居表里没有 " + partner.ToString(CultureInfo.InvariantCulture)));
                            }
                        }
                    }
                }
            }
            return errors;
        }

        private static bool ValidateOffsets(string name, IReadOnlyList<int> offsets, int valueCount, int cellCount,
            List<PlanetTileError> errors, string countCode, string invalidCode)
        {
            if (offsets.Count != cellCount)
            {
                errors.Add(new PlanetTileError(countCode, name + " 长度=" + offsets.Count.ToString(CultureInfo.InvariantCulture)
                    + " 格数=" + cellCount.ToString(CultureInfo.InvariantCulture)));
                return false;
            }
            if (cellCount == 0)
            {
                return true;
            }
            bool ok = true;
            if (offsets[0] != 0)
            {
                errors.Add(new PlanetTileError(invalidCode, name + "[0]=" + offsets[0].ToString(CultureInfo.InvariantCulture) + "（必须为 0）"));
                ok = false;
            }
            int previous = 0;
            for (int i = 0; i < cellCount; i++)
            {
                int value = offsets[i];
                if (value < previous)
                {
                    errors.Add(new PlanetTileError(invalidCode, name + "[" + i.ToString(CultureInfo.InvariantCulture) + "]=" + value.ToString(CultureInfo.InvariantCulture)
                        + " 小于前一项 " + previous.ToString(CultureInfo.InvariantCulture) + "（必须非递减）"));
                    ok = false;
                }
                if (value < 0 || value > valueCount)
                {
                    errors.Add(new PlanetTileError(invalidCode, name + "[" + i.ToString(CultureInfo.InvariantCulture) + "]=" + value.ToString(CultureInfo.InvariantCulture)
                        + " 越界（值总数 " + valueCount.ToString(CultureInfo.InvariantCulture) + "）"));
                    ok = false;
                }
                previous = value;
            }
            return ok;
        }

        private static void CheckFinite(List<PlanetTileError> errors, string tile, string field, float value)
        {
            if (!float.IsFinite(value))
            {
                errors.Add(new PlanetTileError(TileValueNotFinite, tile + " " + field + "=" + FormatFloat(value)));
            }
        }

        private static void CheckLinks(List<PlanetTileError> errors, string tile, IReadOnlyList<TileLink>? links, int cellCount, string neighborCode)
        {
            IReadOnlyList<TileLink> list = links ?? Array.Empty<TileLink>();
            for (int i = 0; i < list.Count; i++)
            {
                TileLink link = list[i];
                if (link.NeighborId < 0 || link.NeighborId >= cellCount)
                {
                    errors.Add(new PlanetTileError(neighborCode, tile + " 链接[" + i.ToString(CultureInfo.InvariantCulture) + "] 邻居="
                        + link.NeighborId.ToString(CultureInfo.InvariantCulture) + " 格数=" + cellCount.ToString(CultureInfo.InvariantCulture)));
                }
                if (link.DefShortHash < 0 || link.DefShortHash > 65535)
                {
                    errors.Add(new PlanetTileError(ShortHashOutOfRange, tile + " 链接[" + i.ToString(CultureInfo.InvariantCulture) + "] defShortHash="
                        + link.DefShortHash.ToString(CultureInfo.InvariantCulture)));
                }
            }
        }

        /// <summary>首点扇形三角化 (v0, vj, vj+1) 的叉积；为零向量即退化。</summary>
        private static void CheckFan(List<PlanetTileError> errors, string tile, IReadOnlyList<TileVec3> vertices, int start, int count)
        {
            TileVec3 origin = vertices[start];
            for (int j = 1; j + 1 < count; j++)
            {
                TileVec3 a = vertices[start + j];
                TileVec3 b = vertices[start + j + 1];
                double ax = (double)a.X - origin.X;
                double ay = (double)a.Y - origin.Y;
                double az = (double)a.Z - origin.Z;
                double bx = (double)b.X - origin.X;
                double by = (double)b.Y - origin.Y;
                double bz = (double)b.Z - origin.Z;
                double cx = ay * bz - az * by;
                double cy = az * bx - ax * bz;
                double cz = ax * by - ay * bx;
                if (cx == 0.0 && cy == 0.0 && cz == 0.0)
                {
                    errors.Add(new PlanetTileError(TileFanDegenerate, tile + " 扇形(顶点0, 顶点" + j.ToString(CultureInfo.InvariantCulture)
                        + ", 顶点" + (j + 1).ToString(CultureInfo.InvariantCulture) + ") 叉积为零向量"));
                }
            }
        }

        private static bool HasNeighbor(IReadOnlyList<PlanetTileRef> neighbors, IReadOnlyList<int> offsets, int tileId, int target)
        {
            int start = offsets[tileId];
            int end = tileId + 1 < offsets.Count ? offsets[tileId + 1] : neighbors.Count;
            for (int k = start; k < end; k++)
            {
                if (neighbors[k].TileId == target)
                {
                    return true;
                }
            }
            return false;
        }

        private static string JoinInts(List<int> values)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }
                builder.Append(values[i].ToString(CultureInfo.InvariantCulture));
            }
            return builder.ToString();
        }

        private static string FormatFloat(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static string FormatPoint(TileVec3 point)
            => "(" + FormatFloat(point.X) + "," + FormatFloat(point.Y) + "," + FormatFloat(point.Z) + ")";
    }
}
