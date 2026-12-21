using System;
using System.Collections.Generic;
using System.Globalization;
using PioneerFramework.Tiles;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// P1 测试用的纯数据工厂：四面体（4 格，闭合可邻接的最小网格）、六棱柱（2 个六边形 + 6 个四边形 = 异形 + 闭合）、
    /// 以及状态/逐格数据的拷贝变体工具。不含任何内容名/星球名。
    /// </summary>
    internal static class TileTestStates
    {
        public static readonly TileVec3 P0 = new TileVec3(0f, 0f, 0f);
        public static readonly TileVec3 P1 = new TileVec3(1f, 0f, 0f);
        public static readonly TileVec3 P2 = new TileVec3(0f, 1f, 0f);
        public static readonly TileVec3 P3 = new TileVec3(0f, 0f, 1f);

        /// <summary>四面体 4 个三角面（各面自带一份顶点；共享边靠坐标位模式精确相等）。</summary>
        public static TileVec3[][] TetraFaces() => new[]
        {
            new[] { P0, P2, P1 },
            new[] { P0, P1, P3 },
            new[] { P1, P2, P3 },
            new[] { P0, P3, P2 },
        };

        /// <summary>四面体按边序的期望邻居（边 k = 顶点 k → 顶点 k+1）。</summary>
        public static readonly int[][] TetraNeighbors =
        {
            new[] { 3, 2, 1 },
            new[] { 0, 2, 3 },
            new[] { 0, 3, 1 },
            new[] { 1, 2, 0 },
        };

        // ── 六棱柱（异形：6 边形 + 四边形）──
        private const float S86 = 0.8660254f;
        private static readonly TileVec3[] Top =
        {
            new TileVec3(1f, 0f, 1f), new TileVec3(0.5f, S86, 1f), new TileVec3(-0.5f, S86, 1f),
            new TileVec3(-1f, 0f, 1f), new TileVec3(-0.5f, -S86, 1f), new TileVec3(0.5f, -S86, 1f),
        };
        private static readonly TileVec3[] Bottom =
        {
            new TileVec3(1f, 0f, 0f), new TileVec3(0.5f, S86, 0f), new TileVec3(-0.5f, S86, 0f),
            new TileVec3(-1f, 0f, 0f), new TileVec3(-0.5f, -S86, 0f), new TileVec3(0.5f, -S86, 0f),
        };

        /// <summary>六棱柱 8 格：0=顶六边形、1=底六边形、2..7=侧面四边形（k = 0..5 的 [T_k,T_k+1,B_k+1,B_k]）。</summary>
        public static TileVec3[][] PrismFaces()
        {
            List<TileVec3[]> faces = new List<TileVec3[]>();
            faces.Add((TileVec3[])Top.Clone());
            faces.Add((TileVec3[])Bottom.Clone());
            for (int k = 0; k < 6; k++)
            {
                int next = (k + 1) % 6;
                faces.Add(new[] { Top[k], Top[next], Bottom[next], Bottom[k] });
            }
            return faces.ToArray();
        }

        /// <summary>四面体状态（L 层，LayerId=7，DefName 为中性测试名）。</summary>
        public static PlanetLayerState Tetra()
            => BuildState(TetraFaces(), TetraNeighbors, 7, "TestSurface");

        /// <summary>六棱柱状态（邻居由测试侧独立算法从共享边推导）。</summary>
        public static PlanetLayerState Prism()
        {
            TileVec3[][] faces = PrismFaces();
            return BuildState(faces, SharedEdgeNeighbors(faces), 7, "TestSurface");
        }

        /// <summary>两个互不相连的闭合四面体（8 格）：前 4 格在 x=0 附近，后 4 格整体平移到 x=10。</summary>
        public static PlanetLayerState TwoTetrahedra()
        {
            TileVec3[][] first = TetraFaces();
            TileVec3[][] second = TetraFaces();
            for (int i = 0; i < second.Length; i++)
            {
                for (int k = 0; k < second[i].Length; k++)
                {
                    TileVec3 p = second[i][k];
                    second[i][k] = new TileVec3(p.X + 10f, p.Y, p.Z);
                }
            }
            TileVec3[][] faces = new TileVec3[8][];
            Array.Copy(first, 0, faces, 0, 4);
            Array.Copy(second, 0, faces, 4, 4);
            int[][] neighbors = SharedEdgeNeighbors(faces);
            return BuildState(faces, neighbors, 7, "TestSurface");
        }

        /// <summary>测试侧独立的共享边推导（与实现分开写，用来对拍）：点 key 用规范化位模式的字符串。</summary>
        public static int[][] SharedEdgeNeighbors(TileVec3[][] cells)
        {
            int n = cells.Length;
            int[][] result = new int[n][];
            Dictionary<string, List<(int Cell, int Edge)>> map = new Dictionary<string, List<(int, int)>>();
            for (int i = 0; i < n; i++)
            {
                result[i] = new int[cells[i].Length];
                for (int k = 0; k < cells[i].Length; k++)
                {
                    result[i][k] = -1;
                }
            }
            for (int i = 0; i < n; i++)
            {
                int vc = cells[i].Length;
                for (int k = 0; k < vc; k++)
                {
                    string a = Key(cells[i][k]);
                    string b = Key(cells[i][(k + 1) % vc]);
                    string key = string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
                    if (!map.TryGetValue(key, out List<(int Cell, int Edge)>? owners))
                    {
                        owners = new List<(int, int)>();
                        map[key] = owners;
                    }
                    owners.Add((i, k));
                }
            }
            foreach (List<(int Cell, int Edge)> owners in map.Values)
            {
                if (owners.Count != 2)
                {
                    continue;
                }
                (int c1, int e1) = owners[0];
                (int c2, int e2) = owners[1];
                if (c1 == c2)
                {
                    continue;
                }
                result[c1][e1] = c2;
                result[c2][e2] = c1;
            }
            // 边界边（-1）不产生邻居：压掉，顺序保持（与原版 CalculateTileNeighbors 的"跳过无邻格的边"一致）
            int[][] filtered = new int[n][];
            for (int i = 0; i < n; i++)
            {
                List<int> list = new List<int>();
                for (int k = 0; k < result[i].Length; k++)
                {
                    if (result[i][k] >= 0)
                    {
                        list.Add(result[i][k]);
                    }
                }
                filtered[i] = list.ToArray();
            }
            return filtered;
        }

        private static string Key(TileVec3 point)
        {
            TileVec3 p = point.Normalized();
            return BitConverter.SingleToInt32Bits(p.X).ToString("X8", CultureInfo.InvariantCulture) + ":"
                 + BitConverter.SingleToInt32Bits(p.Y).ToString("X8", CultureInfo.InvariantCulture) + ":"
                 + BitConverter.SingleToInt32Bits(p.Z).ToString("X8", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 测试侧独立的"平均格大小"镜像（与生产公式分开写，用于对拍）：格中心=顶点 float 累加平均；
        /// 距离=float 差→float 平方和→double sqrt→float；对所有格×邻居 double 累加；空层返回 1f。
        /// </summary>
        public static float AverageTileSizeMirror(TileVec3[][] cells, int[][] neighbors)
        {
            if (cells.Length == 0)
            {
                return 1f;
            }
            TileVec3 Center(int tile)
            {
                float x = 0f, y = 0f, z = 0f;
                for (int k = 0; k < cells[tile].Length; k++)
                {
                    x += cells[tile][k].X;
                    y += cells[tile][k].Y;
                    z += cells[tile][k].Z;
                }
                int n = cells[tile].Length;
                return new TileVec3(x / n, y / n, z / n);
            }
            double sum = 0.0;
            int count = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                TileVec3 c1 = Center(i);
                for (int k = 0; k < neighbors[i].Length; k++)
                {
                    TileVec3 c2 = Center(neighbors[i][k]);
                    float dx = c1.X - c2.X;
                    float dy = c1.Y - c2.Y;
                    float dz = c1.Z - c2.Z;
                    float distance = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    sum += (double)distance;
                    count++;
                }
            }
            if (count == 0)
            {
                return 1f; // 没有邻居对（孤立格）：与空层同值
            }
            return (float)(sum / (double)count);
        }

        /// <summary>按给定面与邻居表拼一个 PlanetLayerState（逐格数据取确定且互不相同的默认值）。
        /// averageTileSize 不给（null）时用测试侧镜像按几何算出——与生产重算结果应逐位一致。</summary>
        public static PlanetLayerState BuildState(TileVec3[][] cells, int[][] neighbors, int layerId = 7, string defName = "TestSurface",
            float radius = 100f, TileVec3? origin = null, TileVec3? viewCenter = null, float viewAngle = 180f, float? averageTileSize = null)
        {
            List<TileVec3> vertices = new List<TileVec3>();
            int[] vertexOffsets = new int[cells.Length];
            int[] neighborOffsets = new int[cells.Length];
            List<PlanetTileRef> neighborRefs = new List<PlanetTileRef>();
            List<TileCellState> cellStates = new List<TileCellState>();
            for (int i = 0; i < cells.Length; i++)
            {
                vertexOffsets[i] = vertices.Count;
                vertices.AddRange(cells[i]);
                neighborOffsets[i] = neighborRefs.Count;
                for (int k = 0; k < neighbors[i].Length; k++)
                {
                    neighborRefs.Add(new PlanetTileRef(neighbors[i][k], layerId));
                }
                cellStates.Add(new TileCellState
                {
                    TileId = i,
                    LayerId = layerId,
                    BiomeShortHash = 100 + i,
                    Elevation = 10f + i,
                    Hilliness = i % 5,
                    Temperature = 20f + i,
                    Rainfall = 100f + i,
                    Swampiness = 0.1f * i,
                    Pollution = (float)i,
                    FeatureUniqueId = -1,
                    Mutators = Array.Empty<int>(),
                    RiverDist = i,
                    PotentialRoads = Array.Empty<TileLink>(),
                    PotentialRivers = Array.Empty<TileLink>(),
                });
            }
            float computedAverage;
            if (averageTileSize.HasValue)
            {
                computedAverage = averageTileSize.Value;
            }
            else if (NeighborsUsable(cells, neighbors))
            {
                computedAverage = AverageTileSizeMirror(cells, neighbors);
            }
            else
            {
                // 故意构造的非法邻居表（越界/自邻等负例）：平均格大小取中性占位值，避免引入无关错误码
                computedAverage = 2.5f;
            }
            return new PlanetLayerState
            {
                LayerId = layerId,
                DefName = defName,
                Radius = radius,
                Origin = origin ?? new TileVec3(0.5f, 0.25f, -0.75f),
                ViewCenter = viewCenter ?? new TileVec3(0f, 0.5f, -0.5f),
                ViewAngle = viewAngle,
                AverageTileSize = computedAverage,
                Vertices = vertices.ToArray(),
                VertexOffsets = vertexOffsets,
                NeighborOffsets = neighborOffsets,
                Neighbors = neighborRefs.ToArray(),
                Cells = cellStates.ToArray(),
            };
        }

        private static bool NeighborsUsable(TileVec3[][] cells, int[][] neighbors)
        {
            if (cells.Length == 0)
            {
                return true;
            }
            for (int i = 0; i < neighbors.Length; i++)
            {
                for (int k = 0; k < neighbors[i].Length; k++)
                {
                    if (neighbors[i][k] < 0 || neighbors[i][k] >= cells.Length)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>拷贝状态并替换指定字段（其余原样）。</summary>
        public static PlanetLayerState Copy(PlanetLayerState s,
            int? layerId = null, string? defName = null, float? radius = null, TileVec3? origin = null,
            TileVec3? viewCenter = null, float? viewAngle = null, float? averageTileSize = null,
            IReadOnlyList<TileVec3>? vertices = null, IReadOnlyList<int>? vertexOffsets = null,
            IReadOnlyList<int>? neighborOffsets = null, IReadOnlyList<PlanetTileRef>? neighbors = null,
            IReadOnlyList<TileCellState>? cells = null)
            => new PlanetLayerState
            {
                LayerId = layerId ?? s.LayerId,
                DefName = defName ?? s.DefName,
                Radius = radius ?? s.Radius,
                Origin = origin ?? s.Origin,
                ViewCenter = viewCenter ?? s.ViewCenter,
                ViewAngle = viewAngle ?? s.ViewAngle,
                AverageTileSize = averageTileSize ?? s.AverageTileSize,
                Vertices = vertices ?? s.Vertices,
                VertexOffsets = vertexOffsets ?? s.VertexOffsets,
                NeighborOffsets = neighborOffsets ?? s.NeighborOffsets,
                Neighbors = neighbors ?? s.Neighbors,
                Cells = cells ?? s.Cells,
            };

        /// <summary>拷贝逐格数据并替换指定字段。</summary>
        public static TileCellState CopyCell(TileCellState c,
            int? tileId = null, int? layerId = null, int? biome = null, float? elevation = null, int? hilliness = null,
            float? temperature = null, float? rainfall = null, float? swampiness = null, float? pollution = null,
            int? feature = null, IReadOnlyList<int>? mutators = null, int? riverDist = null,
            IReadOnlyList<TileLink>? roads = null, IReadOnlyList<TileLink>? rivers = null)
            => new TileCellState
            {
                TileId = tileId ?? c.TileId,
                LayerId = layerId ?? c.LayerId,
                BiomeShortHash = biome ?? c.BiomeShortHash,
                Elevation = elevation ?? c.Elevation,
                Hilliness = hilliness ?? c.Hilliness,
                Temperature = temperature ?? c.Temperature,
                Rainfall = rainfall ?? c.Rainfall,
                Swampiness = swampiness ?? c.Swampiness,
                Pollution = pollution ?? c.Pollution,
                FeatureUniqueId = feature ?? c.FeatureUniqueId,
                Mutators = mutators ?? c.Mutators,
                RiverDist = riverDist ?? c.RiverDist,
                PotentialRoads = roads ?? c.PotentialRoads,
                PotentialRivers = rivers ?? c.PotentialRivers,
            };

        /// <summary>替换第 index 格（其余格不变）。</summary>
        public static PlanetLayerState WithCell(PlanetLayerState s, int index, TileCellState cell)
        {
            TileCellState[] cells = new TileCellState[s.Cells.Count];
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = i == index ? cell : s.Cells[i];
            }
            return Copy(s, cells: cells);
        }

        /// <summary>替换顶点数组中第 index 个点。</summary>
        public static PlanetLayerState WithVertex(PlanetLayerState s, int index, TileVec3 point)
        {
            TileVec3[] vertices = new TileVec3[s.Vertices.Count];
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = i == index ? point : s.Vertices[i];
            }
            return Copy(s, vertices: vertices);
        }

        /// <summary>把邻居值数组第 index 项换成另一格 id（同层）。</summary>
        public static PlanetLayerState WithNeighborAt(PlanetLayerState s, int index, int tileId)
        {
            PlanetTileRef[] neighbors = new PlanetTileRef[s.Neighbors.Count];
            for (int i = 0; i < neighbors.Length; i++)
            {
                neighbors[i] = i == index ? new PlanetTileRef(tileId, s.LayerId) : s.Neighbors[i];
            }
            return Copy(s, neighbors: neighbors);
        }
    }
}
