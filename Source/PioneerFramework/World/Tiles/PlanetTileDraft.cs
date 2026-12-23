// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：3056e7f
using System;
using System.Collections.Generic;
using System.Globalization;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// <see cref="PlanetTileDraft.Apply"/> 的结果。
    /// 成功：<see cref="State"/> = 新状态、<see cref="Remap"/> = 旧 id 去向 + 新句柄分配；
    /// 失败：<see cref="State"/> / <see cref="Remap"/> 为 null，<see cref="Errors"/> 一次列全（源状态与草稿都未被改）。
    /// </summary>
    public sealed class PlanetTileDraftResult
    {
        private PlanetTileDraftResult(bool success, PlanetLayerState? state, TileIdRemap? remap, IReadOnlyList<PlanetTileError> errors)
        {
            Success = success;
            State = state;
            Remap = remap;
            Errors = errors;
        }

        public bool Success { get; }
        public PlanetLayerState? State { get; }
        public TileIdRemap? Remap { get; }
        public IReadOnlyList<PlanetTileError> Errors { get; }

        internal static PlanetTileDraftResult Ok(PlanetLayerState state, TileIdRemap remap)
            => new PlanetTileDraftResult(true, state, remap, Array.Empty<PlanetTileError>());

        internal static PlanetTileDraftResult Failed(IReadOnlyList<PlanetTileError> errors)
            => new PlanetTileDraftResult(false, null, null, errors);
    }

    /// <summary>
    /// 草稿：把 <see cref="PlanetTileBatch"/> 的整批操作应用到源 <see cref="PlanetLayerState"/> 的副本上，
    /// 产出**新状态**（源状态与批次对象都不被修改）。**原子**：任何一处不合法都不产出（State/Remap 为 null，
    /// 错误一次列全）。纯逻辑，零引擎依赖。
    ///
    /// 步骤（计划 §四/§五 S1）：
    /// <list type="number">
    /// <item>先校验源状态；源不合法 ⇒ 原样返回源校验错误，零产出。</item>
    /// <item>依序执行操作：AddTile（米 × UnitsPerMeter → 世界单位 append）/ RemoveTile（**交换删除**：末格填洞）/
    /// ReshapeTile / UpdateTile / SetNeighbors；句柄不在当前草稿里 ⇒ <see cref="UnknownTileHandle"/>。</item>
    /// <item>从几何（共享边，点 key 位模式精确相等、-0 与 +0 同点）推导每格邻居（按边序：边 k = 顶点 k → 顶点 k+1，
    /// 与原版 <c>CalculateTileNeighbors</c> 的邻居顺序同构）。**边界边（只被一格用到）合法**——不产生邻居
    /// （原版层按 viewAngle 只保留球冠，边缘天然开口；见 <see cref="PlanetTileRules"/> 的说明）；
    /// 被 &gt; 2 格共用 ⇒ <see cref="EdgeSharedByMoreThanTwoCells"/>。</item>
    /// <item>显式 <see cref="PlanetTileBatch.SetNeighbors"/> 必须与推导集合一致，按显式顺序写入；否则
    /// <see cref="ExplicitNeighborsDisagreeWithGeometry"/> 或 <see cref="UnknownTileHandle"/>。</item>
    /// <item>缺省推导的格：若它是已有格、且"原邻格（按旧 id）映射后的集合"与新推导集合相同，则保留原顺序
    /// （只改属性时几何邻居顺序不变 ⇒ 几何指纹不变）；否则用边序。</item>
    /// <item>拼新状态 → <see cref="PlanetTileRules.Validate"/> 再校验一遍（顶点过少、扇形退化、float 非有限等）。</item>
    /// <item><see cref="PlanetLayerState.AverageTileSize"/> 按新几何重算
    /// （<see cref="PlanetTileGeometry.AverageTileSize"/>，与原版 <c>CalculateAverageTileSize</c> 同式）；
    /// 未改几何的层重算值与原值逐位一致。旧的"原样带过"已废止（P2 要求重算并纳入几何指纹）。</item>
    /// <item>生成 <see cref="TileIdRemap"/>：旧 id → 新 id（-1 = 已删）；新句柄 → 新 id。</item>
    /// </list>
    /// </summary>
    public static class PlanetTileDraft
    {
        /// <summary>操作引用的句柄不在当前草稿里（已删、越界、或从未存在）。</summary>
        public const string UnknownTileHandle = "UnknownTileHandle";

        /// <summary>某格相邻的两个顶点按位相等 ⇒ 零长度边，无法判邻接。</summary>
        public const string TileEdgeDegenerate = "TileEdgeDegenerate";

        /// <summary>同一条共享边被三格及以上共用（歧义邻接）。</summary>
        public const string EdgeSharedByMoreThanTwoCells = "EdgeSharedByMoreThanTwoCells";

        /// <summary>显式邻居列表与共享边推导出来的集合不一致。</summary>
        public const string ExplicitNeighborsDisagreeWithGeometry = "ExplicitNeighborsDisagreeWithGeometry";

        /// <summary>批量原子应用：成功返回新状态 + id 映射；失败返回全部错误（无产出）。不修改 <paramref name="batch"/> 与源状态。</summary>
        public static PlanetTileDraftResult Apply(PlanetTileBatch batch)
        {
            if (batch == null)
            {
                throw new ArgumentNullException(nameof(batch));
            }
            PlanetLayerState source = batch.Source;
            IReadOnlyList<PlanetTileError> sourceErrors = PlanetTileRules.Validate(source);
            if (sourceErrors.Count > 0)
            {
                return PlanetTileDraftResult.Failed(Distinct(sourceErrors));
            }

            int sourceCount = source.CellCount;
            List<WorkingCell> cells = new List<WorkingCell>(sourceCount);
            PlanetTileRef[][] sourceNeighbors = new PlanetTileRef[sourceCount][];
            for (int i = 0; i < sourceCount; i++)
            {
                cells.Add(new WorkingCell
                {
                    Handle = TileHandle.Existing(i),
                    Vertices = source.CellVertices(i),
                    Data = TileInit.FromCell(source.Cells[i]),
                });
                sourceNeighbors[i] = source.CellNeighbors(i);
            }

            List<PlanetTileError> errors = new List<PlanetTileError>();
            List<PlanetTileError> stepErrors = new List<PlanetTileError>();

            // ── ① 依序执行操作（句柄层错误收集完再停）──
            IReadOnlyList<PlanetTileOp> operations = batch.Operations;
            for (int o = 0; o < operations.Count; o++)
            {
                PlanetTileOp op = operations[o];
                switch (op.Kind)
                {
                    case PlanetTileOpKind.Add:
                        cells.Add(new WorkingCell
                        {
                            Handle = op.Handle,
                            Vertices = op.Shape!.ToWorldVertices(batch.UnitsPerMeter),
                            Data = op.Init == null ? new TileInit() : new TileInit(op.Init),
                        });
                        break;
                    case PlanetTileOpKind.Remove:
                    {
                        int index = IndexOf(cells, op.Handle);
                        if (index < 0)
                        {
                            errors.Add(new PlanetTileError(UnknownTileHandle, "RemoveTile(" + op.Handle + ") 不在当前草稿里"));
                            break;
                        }
                        RemoveSwapLast(cells, index);
                        break;
                    }
                    case PlanetTileOpKind.Reshape:
                    {
                        int index = IndexOf(cells, op.Handle);
                        if (index < 0)
                        {
                            errors.Add(new PlanetTileError(UnknownTileHandle, "ReshapeTile(" + op.Handle + ") 不在当前草稿里"));
                            break;
                        }
                        cells[index].Vertices = op.Shape!.ToWorldVertices(batch.UnitsPerMeter);
                        break;
                    }
                    case PlanetTileOpKind.Update:
                    {
                        int index = IndexOf(cells, op.Handle);
                        if (index < 0)
                        {
                            errors.Add(new PlanetTileError(UnknownTileHandle, "UpdateTile(" + op.Handle + ") 不在当前草稿里"));
                            break;
                        }
                        TileInit edited = new TileInit(cells[index].Data);
                        op.Edit!(edited);
                        cells[index].Data = edited;
                        break;
                    }
                    case PlanetTileOpKind.SetNeighbors:
                    {
                        int index = IndexOf(cells, op.Handle);
                        if (index < 0)
                        {
                            errors.Add(new PlanetTileError(UnknownTileHandle, "SetNeighbors(" + op.Handle + ") 不在当前草稿里"));
                            break;
                        }
                        cells[index].ExplicitNeighbors = op.Neighbors;
                        break;
                    }
                    default:
                        throw new InvalidOperationException("未知的 PlanetTileOpKind：" + op.Kind);
                }
            }
            if (errors.Count > 0)
            {
                return PlanetTileDraftResult.Failed(Distinct(errors));
            }

            int count = cells.Count;

            // ── ② 共享边推导（每格按边序：边 k = 顶点 k → 顶点 k+1）──
            int[][] inferred = new int[count][];
            bool[] inferredUsable = new bool[count];
            Dictionary<EdgeKey, List<EdgeRef>> edgeMap = new Dictionary<EdgeKey, List<EdgeRef>>();
            for (int i = 0; i < count; i++)
            {
                WorkingCell cell = cells[i];
                int vertexCount = cell.Vertices.Length;
                inferred[i] = new int[vertexCount];
                for (int k = 0; k < vertexCount; k++)
                {
                    inferred[i][k] = -1;
                }
                if (vertexCount < 3)
                {
                    // 顶点过少由校验器报 TileVerticesTooFew；这里不推导、也不额外报
                    continue;
                }
                TilePointKey[] keys = new TilePointKey[vertexCount];
                bool allFinite = true;
                for (int k = 0; k < vertexCount; k++)
                {
                    TileVec3 point = cell.Vertices[k];
                    if (!point.IsFinite)
                    {
                        allFinite = false;
                        break;
                    }
                    keys[k] = TilePointKey.Of(point);
                }
                if (!allFinite)
                {
                    continue;
                }
                bool edgesOk = true;
                for (int k = 0; k < vertexCount; k++)
                {
                    TilePointKey a = keys[k];
                    TilePointKey b = keys[(k + 1) % vertexCount];
                    if (a.CompareTo(b) == 0)
                    {
                        stepErrors.Add(new PlanetTileError(TileEdgeDegenerate, cell.Handle + " 边#" + k.ToString(CultureInfo.InvariantCulture)
                            + " 的两端点按位相等（零长度边）"));
                        edgesOk = false;
                        continue;
                    }
                    EdgeKey key = a.CompareTo(b) < 0 ? new EdgeKey(a, b) : new EdgeKey(b, a);
                    if (!edgeMap.TryGetValue(key, out List<EdgeRef>? owners))
                    {
                        owners = new List<EdgeRef>(2);
                        edgeMap[key] = owners;
                    }
                    owners.Add(new EdgeRef(i, k));
                }
                inferredUsable[i] = edgesOk;
            }
            foreach (KeyValuePair<EdgeKey, List<EdgeRef>> pair in edgeMap)
            {
                List<EdgeRef> owners = pair.Value;
                if (owners.Count == 1)
                {
                    // 边界边（开口）：没有邻格共用 —— 合法（原版层按 viewAngle 只保留球冠，边缘天然开口）
                    continue;
                }
                if (owners.Count != 2 || owners[0].Cell == owners[1].Cell)
                {
                    stepErrors.Add(new PlanetTileError(EdgeSharedByMoreThanTwoCells, "共享边被 " + owners.Count.ToString(CultureInfo.InvariantCulture)
                        + " 处共用：" + DescribeOwners(owners)));
                    continue;
                }
                EdgeRef first = owners[0];
                EdgeRef second = owners[1];
                inferred[first.Cell][first.Edge] = second.Cell;
                inferred[second.Cell][second.Edge] = first.Cell;
            }

            // ── ③ 定邻居表（边界边不产生邻居；邻居顺序 = 边序里"有邻格"的边）──
            // 句柄 → 当前下标：一次建成字典，避免每格每个邻居都线性扫（大层 O(N·E) 会到 90 秒量级）
            Dictionary<TileHandle, int> indexByHandle = new Dictionary<TileHandle, int>(count);
            for (int i = 0; i < count; i++)
            {
                indexByHandle[cells[i].Handle] = i;
            }
            int[][] finalNeighbors = new int[count][];
            for (int i = 0; i < count; i++)
            {
                WorkingCell cell = cells[i];
                finalNeighbors[i] = Array.Empty<int>(); // 顶点有问题时下面会 continue，保持非 null（校验器会报 TileVerticesTooFew 等，不在此 NRE）
                int[] geometryNeighbors = inferredUsable[i] ? InferredList(inferred[i]) : Array.Empty<int>();
                if (cell.ExplicitNeighbors != null)
                {
                    TileHandle[] explicitHandles = cell.ExplicitNeighbors;
                    int[] explicitIds = new int[explicitHandles.Length];
                    bool handlesOk = true;
                    for (int k = 0; k < explicitHandles.Length; k++)
                    {
                        if (!indexByHandle.TryGetValue(explicitHandles[k], out int index))
                        {
                            stepErrors.Add(new PlanetTileError(UnknownTileHandle, "SetNeighbors(" + cell.Handle + ") 的第 "
                                + k.ToString(CultureInfo.InvariantCulture) + " 个邻居 " + explicitHandles[k] + " 不在当前草稿里"));
                            handlesOk = false;
                            explicitIds[k] = -1;
                        }
                        else
                        {
                            explicitIds[k] = index;
                        }
                    }
                    if (!handlesOk)
                    {
                        continue;
                    }
                    if (!SameSet(explicitIds, geometryNeighbors))
                    {
                        stepErrors.Add(new PlanetTileError(ExplicitNeighborsDisagreeWithGeometry, cell.Handle + " 显式邻居[" + JoinIds(explicitIds)
                            + "] 与共享边推导[" + JoinIds(geometryNeighbors) + "] 不一致"));
                        continue;
                    }
                    finalNeighbors[i] = explicitIds;
                    continue;
                }

                if (!inferredUsable[i])
                {
                    // 顶点有问题（过少/非有限/退化边）：校验器或上面已经报过，这里不再重复报
                    continue;
                }
                int[]? preserved = PreserveOriginalOrder(cell, sourceNeighbors, geometryNeighbors, indexByHandle);
                finalNeighbors[i] = preserved ?? geometryNeighbors;
            }
            errors.AddRange(stepErrors);
            if (errors.Count > 0)
            {
                return PlanetTileDraftResult.Failed(Distinct(errors));
            }

            // ── ③b id 映射（交换删除 + 新句柄分配）——必须在拼逐格数据**之前**算好：
            //        道路/河流链接的邻居 id 是源旧 id，要按 oldToNew 改写（指向已删格的链接丢弃）。──
            int[] oldToNew = new int[sourceCount];
            for (int i = 0; i < oldToNew.Length; i++)
            {
                oldToNew[i] = -1;
            }
            Dictionary<int, int> addedBySequence = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                TileHandle handle = cells[i].Handle;
                if (handle.IsExisting)
                {
                    oldToNew[handle.Value] = i;
                }
                else
                {
                    addedBySequence[handle.AddedSequence] = i;
                }
            }

            // ── ④ 拼新状态并按同一套校验器复核 ──
            List<TileVec3> vertices = new List<TileVec3>();
            int[] vertexOffsets = new int[count];
            int[] neighborOffsets = new int[count];
            List<PlanetTileRef> neighbors = new List<PlanetTileRef>();
            List<TileCellState> outCells = new List<TileCellState>(count);
            for (int i = 0; i < count; i++)
            {
                WorkingCell cell = cells[i];
                vertexOffsets[i] = vertices.Count;
                for (int k = 0; k < cell.Vertices.Length; k++)
                {
                    vertices.Add(cell.Vertices[k]);
                }
                neighborOffsets[i] = neighbors.Count;
                int[] list = finalNeighbors[i];
                for (int k = 0; k < list.Length; k++)
                {
                    neighbors.Add(new PlanetTileRef(list[k], source.LayerId));
                }
                outCells.Add(cell.Data.ToCellState(i, source.LayerId, oldToNew));
            }
            // 平均格大小：格数/形状变了必须重算（原版 CalculateAverageTileSize 同式的纯函数）；
            // 对未改动几何的层重算值与原版存下的值逐位一致，故同态重写不改变几何指纹。
            TileVec3[] nextVertices = vertices.ToArray();
            PlanetTileRef[] nextNeighbors = neighbors.ToArray();
            TileCellState[] nextCells = outCells.ToArray();
            // P-3：层字段 averageTileSize = **默认 tag** 的 avg（只统计两端都是默认 tag 的邻居对）；
            // 全默认 tag 时与旧算法逐位相同（同遍历序/同 float 中心与距离/同 double 累加）。
            PlanetLayerState unscored = new PlanetLayerState
            {
                LayerId = source.LayerId,
                DefName = source.DefName,
                Radius = source.Radius,
                Origin = source.Origin,
                ViewCenter = source.ViewCenter,
                ViewAngle = source.ViewAngle,
                AverageTileSize = 0f,
                Vertices = nextVertices,
                VertexOffsets = vertexOffsets,
                NeighborOffsets = neighborOffsets,
                Neighbors = nextNeighbors,
                Cells = nextCells,
            };
            float averageTileSize = PlanetTileGeometry.AverageTileSize(unscored, PlanetTileTags.Default);
            PlanetLayerState next = new PlanetLayerState
            {
                LayerId = source.LayerId,
                DefName = source.DefName,
                Radius = source.Radius,
                Origin = source.Origin,
                ViewCenter = source.ViewCenter,
                ViewAngle = source.ViewAngle,
                AverageTileSize = averageTileSize,
                Vertices = nextVertices,
                VertexOffsets = vertexOffsets,
                NeighborOffsets = neighborOffsets,
                Neighbors = nextNeighbors,
                Cells = nextCells,
            };
            IReadOnlyList<PlanetTileError> nextErrors = PlanetTileRules.Validate(next);
            if (nextErrors.Count > 0)
            {
                return PlanetTileDraftResult.Failed(Distinct(nextErrors));
            }

            // ── ⑤ remap 已在 ③b 算好 ──
            TileIdRemap remap = new TileIdRemap(sourceCount, count, oldToNew, addedBySequence);
            return PlanetTileDraftResult.Ok(next, remap);
        }

        private sealed class WorkingCell
        {
            public TileHandle Handle;
            public TileVec3[] Vertices = Array.Empty<TileVec3>();
            public TileInit Data = new TileInit();
            public TileHandle[]? ExplicitNeighbors;
        }

        private readonly record struct EdgeKey(TilePointKey A, TilePointKey B);

        private readonly record struct EdgeRef(int Cell, int Edge);

        /// <summary>按句柄在当前草稿里找格下标；找不到返回 -1。</summary>
        private static int IndexOf(List<WorkingCell> cells, TileHandle handle)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i].Handle == handle)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>交换删除：把最后一格搬到 index，再缩一格（O(1)）。</summary>
        private static void RemoveSwapLast(List<WorkingCell> cells, int index)
        {
            int last = cells.Count - 1;
            if (index != last)
            {
                cells[index] = cells[last];
            }
            cells.RemoveAt(last);
        }

        /// <summary>
        /// 已有格且"原邻居（旧 id）映射到当前下标后的集合"与新推导集合完全相同 ⇒ 返回该顺序（保留原顺序）；
        /// 否则返回 null（用边序）。
        /// </summary>
        private static int[]? PreserveOriginalOrder(WorkingCell cell, PlanetTileRef[][] sourceNeighbors, int[] inferred,
            Dictionary<TileHandle, int> indexByHandle)
        {
            if (!cell.Handle.IsExisting)
            {
                return null;
            }
            int oldId = cell.Handle.Value;
            if (oldId < 0 || oldId >= sourceNeighbors.Length)
            {
                return null;
            }
            PlanetTileRef[] original = sourceNeighbors[oldId];
            if (original.Length != inferred.Length)
            {
                return null;
            }
            int[] mapped = new int[original.Length];
            for (int k = 0; k < original.Length; k++)
            {
                if (!indexByHandle.TryGetValue(TileHandle.Existing(original[k].TileId), out int index))
                {
                    return null;
                }
                mapped[k] = index;
            }
            return SameSet(mapped, inferred) ? mapped : null;
        }

        /// <summary>把"按边序、-1 表示边界"的推导结果压成邻居 id 列表（跳过边界边，顺序保持）。</summary>
        private static int[] InferredList(int[] inferredByEdge)
        {
            int kept = 0;
            for (int k = 0; k < inferredByEdge.Length; k++)
            {
                if (inferredByEdge[k] >= 0)
                {
                    kept++;
                }
            }
            int[] result = new int[kept];
            int index = 0;
            for (int k = 0; k < inferredByEdge.Length; k++)
            {
                if (inferredByEdge[k] >= 0)
                {
                    result[index] = inferredByEdge[k];
                    index++;
                }
            }
            return result;
        }

        /// <summary>两个邻居集合（多重集）是否相同：长度相等且排序后逐项相等。</summary>
        private static bool SameSet(int[] left, int[] right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }
            int[] a = (int[])left.Clone();
            int[] b = (int[])right.Clone();
            Array.Sort(a);
            Array.Sort(b);
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static List<PlanetTileError> Distinct(IReadOnlyList<PlanetTileError> errors)
        {
            HashSet<PlanetTileError> seen = new HashSet<PlanetTileError>();
            List<PlanetTileError> result = new List<PlanetTileError>();
            for (int i = 0; i < errors.Count; i++)
            {
                if (seen.Add(errors[i]))
                {
                    result.Add(errors[i]);
                }
            }
            return result;
        }

        private static string JoinIds(int[] ids)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            for (int i = 0; i < ids.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }
                builder.Append(ids[i].ToString(CultureInfo.InvariantCulture));
            }
            return builder.ToString();
        }

        private static string DescribeOwners(List<EdgeRef> owners)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            for (int i = 0; i < owners.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(' ');
                }
                builder.Append("槽#").Append(owners[i].Cell.ToString(CultureInfo.InvariantCulture))
                    .Append(".边#").Append(owners[i].Edge.ToString(CultureInfo.InvariantCulture));
            }
            return builder.ToString();
        }
    }
}
