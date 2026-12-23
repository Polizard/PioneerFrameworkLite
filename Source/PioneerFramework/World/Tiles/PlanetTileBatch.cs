// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：3056e7f
using System;
using System.Collections.Generic;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 逐格可变初值（<see cref="PlanetTileBatch.AddTile"/> 的初值 / <see cref="PlanetTileBatch.UpdateTile"/> 的编辑对象）。
    /// 字段与 <see cref="TileCellState"/> 一一对应，但**不含** TileId / LayerId（id 由草稿分配）。
    /// 列表进批次时做快照拷贝；<see cref="FeatureUniqueId"/> = -1 表示无 feature；数值默认 0（不认任何内容默认值）。
    /// </summary>
    public sealed class TileInit
    {
        public int BiomeShortHash { get; set; }
        public float Elevation { get; set; }
        public int Hilliness { get; set; }
        public float Temperature { get; set; }
        public float Rainfall { get; set; }
        public float Swampiness { get; set; }
        public float Pollution { get; set; }
        public int FeatureUniqueId { get; set; } = -1;
        public IReadOnlyList<int> Mutators { get; set; } = Array.Empty<int>();
        public int RiverDist { get; set; }
        public IReadOnlyList<TileLink> PotentialRoads { get; set; } = Array.Empty<TileLink>();
        public IReadOnlyList<TileLink> PotentialRivers { get; set; } = Array.Empty<TileLink>();
        /// <summary>P-3 逐格 tag（默认 <see cref="PlanetTileTags.Default"/> = 空串）。随 AddTile/UpdateTile/ToCellState/FromCell/深拷贝保留。</summary>
        public string Tag { get; set; } = PlanetTileTags.Default;

        public TileInit()
        {
        }

        /// <summary>深拷贝构造（列表复制成新数组，之后改源不影响副本）。</summary>
        internal TileInit(TileInit source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }
            BiomeShortHash = source.BiomeShortHash;
            Elevation = source.Elevation;
            Hilliness = source.Hilliness;
            Temperature = source.Temperature;
            Rainfall = source.Rainfall;
            Swampiness = source.Swampiness;
            Pollution = source.Pollution;
            FeatureUniqueId = source.FeatureUniqueId;
            Mutators = CopyInts(source.Mutators);
            RiverDist = source.RiverDist;
            PotentialRoads = CopyLinks(source.PotentialRoads);
            PotentialRivers = CopyLinks(source.PotentialRivers);
            Tag = source.Tag;
        }

        internal static TileInit FromCell(TileCellState cell)
        {
            TileInit init = new TileInit();
            init.BiomeShortHash = cell.BiomeShortHash;
            init.Elevation = cell.Elevation;
            init.Hilliness = cell.Hilliness;
            init.Temperature = cell.Temperature;
            init.Rainfall = cell.Rainfall;
            init.Swampiness = cell.Swampiness;
            init.Pollution = cell.Pollution;
            init.FeatureUniqueId = cell.FeatureUniqueId;
            init.Mutators = CopyInts(cell.Mutators);
            init.RiverDist = cell.RiverDist;
            init.PotentialRoads = CopyLinks(cell.PotentialRoads);
            init.PotentialRivers = CopyLinks(cell.PotentialRivers);
            init.Tag = cell.Tag ?? PlanetTileTags.Default;
            return init;
        }

        /// <summary>
        /// 转成逐格状态（列表再快照一次；TileId / LayerId 由草稿填）。
        /// <paramref name="oldToNew"/> 非 null 时（草稿的交换删除后）：道路/河流链接里的邻居 id 视为**源状态旧 id**，
        /// 按 remap 改写成新 id；指向已删格（或越界）的链接**丢弃**（不静默指向错格）。
        /// 为 null 时链接按原值写出（测试/无 remap 场景）。
        /// </summary>
        internal TileCellState ToCellState(int tileId, int layerId, int[]? oldToNew = null)
        {
            return new TileCellState
            {
                TileId = tileId,
                LayerId = layerId,
                BiomeShortHash = BiomeShortHash,
                Elevation = Elevation,
                Hilliness = Hilliness,
                Temperature = Temperature,
                Rainfall = Rainfall,
                Swampiness = Swampiness,
                Pollution = Pollution,
                FeatureUniqueId = FeatureUniqueId,
                Mutators = CopyInts(Mutators),
                RiverDist = RiverDist,
                PotentialRoads = RemapLinks(PotentialRoads, oldToNew),
                PotentialRivers = RemapLinks(PotentialRivers, oldToNew),
                Tag = Tag ?? PlanetTileTags.Default,
            };
        }

        /// <summary>把链接的邻居 id 从"源旧 id"改写成新 id；目标已删/越界 → 丢弃该链接。</summary>
        private static TileLink[] RemapLinks(IReadOnlyList<TileLink>? source, int[]? oldToNew)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<TileLink>();
            }
            if (oldToNew == null)
            {
                return CopyLinks(source);
            }
            List<TileLink> kept = new List<TileLink>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                TileLink link = source[i];
                if (link.NeighborId < 0 || link.NeighborId >= oldToNew.Length)
                {
                    continue; // 越界旧 id：丢弃（不能让链接悄悄指向另一个格）
                }
                int mapped = oldToNew[link.NeighborId];
                if (mapped < 0)
                {
                    continue; // 目标格已被删除：丢弃该链接（不静默坏）
                }
                kept.Add(new TileLink(mapped, link.DefShortHash));
            }
            return kept.ToArray();
        }

        private static int[] CopyInts(IReadOnlyList<int>? source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<int>();
            }
            int[] copy = new int[source.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = source[i];
            }
            return copy;
        }

        private static TileLink[] CopyLinks(IReadOnlyList<TileLink>? source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<TileLink>();
            }
            TileLink[] copy = new TileLink[source.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = source[i];
            }
            return copy;
        }
    }

    /// <summary>批量（宏）里的一条操作（内部记录；由 <see cref="PlanetTileDraft"/> 解释）。</summary>
    internal enum PlanetTileOpKind
    {
        Add,
        Remove,
        Reshape,
        Update,
        SetNeighbors,
    }

    internal sealed class PlanetTileOp
    {
        public PlanetTileOpKind Kind;
        public TileHandle Handle;
        public TileShape? Shape;
        public TileInit? Init;
        public Action<TileInit>? Edit;
        public TileHandle[]? Neighbors;
        /// <summary>仅 Remove：被删格上引用的显式处置（null = 默认全部 Refuse）。纯草稿不读它，由 EditService 在引用预检/迁移里用。</summary>
        public TileRemovalDisposition? Disposition;
    }

    /// <summary>
    /// 被删格上引用的**显式处置**（计划 §八：默认全部拒绝；调用方在批次里显式给出处置才继续）。
    /// 只作用于"被删除的格"上的引用；被**搬动**的末格上的引用（对象/地标）自动随格迁移、无需处置。
    /// <list type="bullet">
    /// <item><see cref="MoveObjectsTo"/>：把被删格上的全部 WorldObject 迁到该句柄所指的格（必须存活且同层；不能是被删格自己）；</item>
    /// <item><see cref="AllowDropFeatures"/>：允许丢弃被删格上的 <c>Tile.feature</c> 引用（WorldFeature 对象本身不动）；</item>
    /// <item><see cref="AllowDropLandmarks"/>：允许移除被删格上的地标字典键（Landmark 对象不销毁；可回滚复原）。</item>
    /// </list>
    /// 不提供 Destroy 口径（MapParent 会连带销毁地图/殖民地，首版不做；要删对象请调用方自行先 Destroy 再来）。
    /// </summary>
    public sealed class TileRemovalDisposition
    {
        public TileHandle? MoveObjectsTo { get; init; }
        public bool AllowDropFeatures { get; init; }
        public bool AllowDropLandmarks { get; init; }
    }

    /// <summary>
    /// 一批瓦片编辑操作 = 一个事务（计划 §四的"宏"；纯逻辑，零引擎依赖）。
    /// 它只**记录**操作；真正产出新状态与 id 映射的是 <see cref="PlanetTileDraft.Apply"/>（原子：要么全成功要么不产出）。
    ///
    /// 用法：<c>var batch = new PlanetTileBatch(sourceState, unitsPerMeter);</c>
    /// 然后 <see cref="AddTile"/>（返回新句柄）/ <see cref="RemoveTile"/> / <see cref="ReshapeTile"/> /
    /// <see cref="UpdateTile"/> / <see cref="SetNeighbors"/>；最后 <c>PlanetTileDraft.Apply(batch)</c>。
    ///
    /// 语义要点：
    /// <list type="bullet">
    /// <item>已有格句柄用 <see cref="HandleFor"/>(旧 tileId) 取；新句柄只在本批内有效。</item>
    /// <item>删除 = **交换删除**：删 id k 时把当前最后一个活格搬到 k，格数减一（见 <see cref="TileIdRemap"/>）。</item>
    /// <item>邻接缺省从几何（共享边）推导；<see cref="SetNeighbors"/> 显式给了列表就必须与共享边推导一致，否则整批拒绝。</item>
    /// <item>坐标：<see cref="TileShape"/> 是米；<see cref="UnitsPerMeter"/> 换算到<see cref="PlanetLayerState"/> 的世界单位。</item>
    /// </list>
    /// </summary>
    public sealed class PlanetTileBatch
    {
        private readonly List<PlanetTileOp> operations = new List<PlanetTileOp>();
        private int nextAddedHandle;

        /// <summary>本批基于的源状态（只读；<see cref="PlanetTileDraft.Apply"/> 不会改它）。</summary>
        public PlanetLayerState Source { get; }

        /// <summary>米 → 世界单位的换算系数（必须有限且 &gt; 0；写层时传 <c>SpaceConstants.UnitsPerMeter</c>）。</summary>
        public double UnitsPerMeter { get; }

        public PlanetTileBatch(PlanetLayerState source, double unitsPerMeter)
        {
            Source = source ?? throw new ArgumentNullException(nameof(source));
            if (!(unitsPerMeter > 0.0) || double.IsNaN(unitsPerMeter) || double.IsInfinity(unitsPerMeter))
            {
                throw new ArgumentOutOfRangeException(nameof(unitsPerMeter), "unitsPerMeter 必须是有限正数");
            }
            UnitsPerMeter = unitsPerMeter;
        }

        /// <summary>已有格（旧 tileId）的句柄；tileId 必须落在 [0, Source.CellCount)。</summary>
        public TileHandle HandleFor(int oldTileId)
        {
            int cellCount = Source.CellCount;
            if (oldTileId < 0 || oldTileId >= cellCount)
            {
                throw new ArgumentOutOfRangeException(nameof(oldTileId), "旧 tileId 越界：" + oldTileId);
            }
            return TileHandle.Existing(oldTileId);
        }

        /// <summary>追加一格（异形多边形，米）；返回本批新增句柄（供后续 SetNeighbors/Remove/Update 引用）。</summary>
        public TileHandle AddTile(TileShape shape, TileInit? init = null)
        {
            if (shape == null)
            {
                throw new ArgumentNullException(nameof(shape));
            }
            TileHandle handle = TileHandle.Added(nextAddedHandle);
            nextAddedHandle++;
            operations.Add(new PlanetTileOp
            {
                Kind = PlanetTileOpKind.Add,
                Handle = handle,
                Shape = shape,
                Init = init == null ? null : new TileInit(init),
            });
            return handle;
        }

        /// <summary>
        /// 删除一格（交换删除：末格填洞；批量里可删已有格或本批新增格）。
        /// <paramref name="disposition"/>：仅对"被删格上的引用"生效的显式处置；null = 默认全部拒绝（存在任何未处置引用 → 整批拒绝）。
        /// </summary>
        public void RemoveTile(TileHandle tile, TileRemovalDisposition? disposition = null)
        {
            operations.Add(new PlanetTileOp { Kind = PlanetTileOpKind.Remove, Handle = tile, Disposition = disposition });
        }

        /// <summary>改一格的多边形（位置/形状）；邻接缺省按新几何重新从共享边推导。</summary>
        public void ReshapeTile(TileHandle tile, TileShape shape)
        {
            if (shape == null)
            {
                throw new ArgumentNullException(nameof(shape));
            }
            operations.Add(new PlanetTileOp { Kind = PlanetTileOpKind.Reshape, Handle = tile, Shape = shape });
        }

        /// <summary>改一格的逐格属性（biome/elevation/…/链接）。edit 在 Apply 时作用于该格数据的副本。</summary>
        public void UpdateTile(TileHandle tile, Action<TileInit> edit)
        {
            if (edit == null)
            {
                throw new ArgumentNullException(nameof(edit));
            }
            operations.Add(new PlanetTileOp { Kind = PlanetTileOpKind.Update, Handle = tile, Edit = edit });
        }

        /// <summary>
        /// 显式指定邻居（按给定顺序写入；必须与共享边推导出的集合一致，否则整批拒绝）。
        /// 传 null = 撤销显式指定，回到缺省"从共享边推导"。
        /// </summary>
        public void SetNeighbors(TileHandle tile, IReadOnlyList<TileHandle>? neighbors)
        {
            if (neighbors == null)
            {
                operations.Add(new PlanetTileOp { Kind = PlanetTileOpKind.SetNeighbors, Handle = tile, Neighbors = null });
                return;
            }
            TileHandle[] copy = new TileHandle[neighbors.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = neighbors[i];
            }
            operations.Add(new PlanetTileOp { Kind = PlanetTileOpKind.SetNeighbors, Handle = tile, Neighbors = copy });
        }

        internal IReadOnlyList<PlanetTileOp> Operations => operations;
    }
}
