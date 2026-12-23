// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：e92a378
using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Unity.Collections;
using UnityEngine;
using Verse;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 全面层拷贝（计划 §三）：把一张 <see cref="PlanetLayer"/> 当前状态拍成纯数据 <see cref="State"/>
    /// （= H0 的输入），并**扣住旧对象**（旧 NativeArray×4、旧 tiles 顺序、旧 averageTileSize、
    /// 旧 finder/pather/filler 引用）与**外部影子**（WorldPathGrid 该层 float[]、日标记、
    /// WorldReachability 该层 int[]、WorldTilesInRandomOrder.randomizedTiles 的旧表引用）。
    /// 旧对象一律不销毁、不修改；回滚时直接换回。只在编辑全部成功后才由 EditService 释放旧对象。
    ///
    /// 温度缓存不拷贝（ClearCaches 后按恢复的 tiles 惰性重算）。
    /// 只支持 <see cref="SurfaceLayer"/> 及其子类（tileType 必须为 SurfaceTile 或子类；本系统走原版层路径，不碰人工表面前缀）。
    /// </summary>
    public sealed class PlanetLayerSnapshot
    {
        private PlanetLayerSnapshot(PlanetLayer layer, PlanetLayerState state, string stateHash, string geometryHash)
        {
            Layer = layer;
            State = state;
            StateHash = stateHash;
            GeometryHash = geometryHash;
        }

        /// <summary>被拍的层（同一对象；本系统从不替换层对象）。</summary>
        public PlanetLayer Layer { get; }

        /// <summary>层的完整纯数据（H0 的输入；逐格数据是值的拷贝，WorldFeature 只留 uniqueID）。</summary>
        public PlanetLayerState State { get; }

        /// <summary>捕获时算出的状态指纹 H0。</summary>
        public string StateHash { get; }

        /// <summary>捕获时算出的几何指纹。</summary>
        public string GeometryHash { get; }

        public int CellCount => State.CellCount;

        // ── 扣住的旧对象（内部；只有 Writer / Refresher / EditService 用）──
        internal NativeArray<Vector3> OldVerts;
        internal NativeArray<int> OldVertexOffsets;
        internal NativeArray<int> OldNeighborOffsets;
        internal NativeArray<PlanetTile> OldNeighborValues;
        internal float OldAverageTileSize;
        internal Tile[] OldTileOrder = Array.Empty<Tile>();
        internal FastTileFinder OldFinder = null!;
        internal WorldPathing OldPather = null!;
        internal WorldFloodFiller OldFiller = null!;

        // ── 外部影子 ──
        internal WorldPathGrid PathGrid = null!;
        internal float[] OldPathDifficulty = Array.Empty<float>();
        internal int OldPathDay;
        internal WorldReachability Reachability = null!;
        internal int[] OldReachField = Array.Empty<int>();
        internal WorldTilesInRandomOrder RandomOrder = null!;
        internal List<int>? OldRandomizedTiles;

        /// <summary>
        /// 全面层拷贝：读层（含几何四数组、averageTileSize、逐格完整字段）+ 读外部影子 + 校验 + 算 H0。
        /// 自检失败（字段缺失/层未注册/状态不合法/哈希重算不一致）一律抛 <see cref="InvalidOperationException"/>，
        /// 此时尚未改任何东西。
        /// </summary>
        public static PlanetLayerSnapshot Capture(PlanetLayer layer)
        {
            if (layer == null)
            {
                throw new ArgumentNullException(nameof(layer));
            }
            if (!(layer is SurfaceLayer))
            {
                throw new InvalidOperationException("瓦片编辑只支持 SurfaceLayer 及其子类；当前层类型=" + layer.GetType().FullName);
            }
            if (Find.World == null || Find.WorldGrid == null)
            {
                throw new InvalidOperationException("World / WorldGrid 尚未就绪，不能拍快照");
            }
            if (!Find.WorldGrid.PlanetLayers.TryGetValue(layer.LayerID, out PlanetLayer? registered) || !ReferenceEquals(registered, layer))
            {
                throw new InvalidOperationException("层不在 WorldGrid.PlanetLayers 里（或不是同一个对象）：layerId=" + layer.LayerID);
            }

            PlanetLayerState state = ReadState(layer);
            List<string> issues = new List<string>();
            IReadOnlyList<PlanetTileError> validation = PlanetTileRules.Validate(state);
            for (int i = 0; i < validation.Count; i++)
            {
                issues.Add(validation[i].ToString());
            }
            string stateHash = state.StateHash();
            string geometryHash = state.GeometryHash();
            if (state.StateHash() != stateHash || state.GeometryHash() != geometryHash)
            {
                issues.Add("指纹重算不稳定：同一状态两次算出不同值");
            }
            if (issues.Count > 0)
            {
                throw new InvalidOperationException("快照自检失败（" + issues.Count + " 项）：" + string.Join(" | ", issues));
            }

            World world = Find.World;
            WorldPathGrid pathGrid = world.pathGrid ?? throw new InvalidOperationException("World.pathGrid 为空");
            if (!pathGrid.layerMovementDifficulty.TryGetValue(layer, out float[]? difficulty) || difficulty == null)
            {
                throw new InvalidOperationException("WorldPathGrid.layerMovementDifficulty 没有该层的数组：layerId=" + layer.LayerID);
            }
            Dictionary<PlanetLayer, int> days = (Dictionary<PlanetLayer, int>)(PlanetLayerReflection.PathGridDayField.GetValue(pathGrid)
                ?? throw new InvalidOperationException("WorldPathGrid.layerAllPathCostsRecalculatedDayOfYear 为 null"));
            if (!days.TryGetValue(layer, out int day))
            {
                throw new InvalidOperationException("WorldPathGrid 日标记字典没有该层：layerId=" + layer.LayerID);
            }
            WorldReachability reachability = world.reachability ?? throw new InvalidOperationException("World.reachability 为空");
            Dictionary<PlanetLayer, int[]> reachFields = (Dictionary<PlanetLayer, int[]>)(PlanetLayerReflection.ReachabilityFieldsField.GetValue(reachability)
                ?? throw new InvalidOperationException("WorldReachability.layerFields 为 null"));
            if (!reachFields.TryGetValue(layer, out int[]? reachField) || reachField == null)
            {
                throw new InvalidOperationException("WorldReachability.layerFields 没有该层的数组：layerId=" + layer.LayerID);
            }
            WorldTilesInRandomOrder randomOrder = world.tilesInRandomOrder ?? throw new InvalidOperationException("World.tilesInRandomOrder 为空");
            List<int>? randomizedTiles = (List<int>?)PlanetLayerReflection.RandomizedTilesField.GetValue(randomOrder);

            PlanetLayerSnapshot snapshot = new PlanetLayerSnapshot(layer, state, stateHash, geometryHash)
            {
                OldVerts = (NativeArray<Vector3>)(PlanetLayerReflection.VertsField.GetValue(layer) ?? throw new InvalidOperationException("PlanetLayer.verts 读取为 null")),
                OldVertexOffsets = (NativeArray<int>)(PlanetLayerReflection.VertexOffsetsField.GetValue(layer) ?? throw new InvalidOperationException("PlanetLayer.tileIDToVerts_offsets 读取为 null")),
                OldNeighborOffsets = (NativeArray<int>)(PlanetLayerReflection.NeighborOffsetsField.GetValue(layer) ?? throw new InvalidOperationException("PlanetLayer.tileIDToNeighbors_offsets 读取为 null")),
                OldNeighborValues = (NativeArray<PlanetTile>)(PlanetLayerReflection.NeighborValuesField.GetValue(layer) ?? throw new InvalidOperationException("PlanetLayer.tileIDToNeighbors_values 读取为 null")),
                OldAverageTileSize = state.AverageTileSize,
                OldTileOrder = ReadTileList(layer).ToArray(),
                OldFinder = (FastTileFinder)(PlanetLayerReflection.FinderField.GetValue(layer) ?? throw new InvalidOperationException("PlanetLayer.finder 为 null")),
                OldPather = (WorldPathing)(PlanetLayerReflection.PatherField.GetValue(layer) ?? throw new InvalidOperationException("PlanetLayer.pather 为 null")),
                OldFiller = (WorldFloodFiller)(PlanetLayerReflection.FillerField.GetValue(layer) ?? throw new InvalidOperationException("PlanetLayer.filler 为 null")),
                PathGrid = pathGrid,
                OldPathDifficulty = (float[])difficulty.Clone(),
                OldPathDay = day,
                Reachability = reachability,
                OldReachField = (int[])reachField.Clone(),
                RandomOrder = randomOrder,
                OldRandomizedTiles = randomizedTiles,
            };
            if (snapshot.OldTileOrder.Length != state.CellCount)
            {
                throw new InvalidOperationException("快照自检失败：tiles 列表长度 " + snapshot.OldTileOrder.Length + " ≠ 状态格数 " + state.CellCount);
            }
            return snapshot;
        }

        internal static List<Tile> ReadTileList(PlanetLayer layer)
            => (List<Tile>)(PlanetLayerReflection.TilesField.GetValue(layer) ?? throw new InvalidOperationException("PlanetLayer.tiles 为 null"));

        /// <summary>
        /// 从真实层现读一个 <see cref="PlanetLayerState"/>（只读、无副作用）。
        /// 用于 H0（Capture 内）与 S3/S4/S5 的读回比对、以及回滚后的 R1/R3 校验。
        /// </summary>
        internal static PlanetLayerState ReadState(PlanetLayer layer)
        {
            int layerId = layer.LayerID;
            PlanetLayerDef? def = layer.Def ?? throw new InvalidOperationException("PlanetLayer.Def 为 null：layerId=" + layerId);
            NativeArray<Vector3> verts = (NativeArray<Vector3>)(PlanetLayerReflection.VertsField.GetValue(layer) ?? throw new InvalidOperationException("verts 为 null"));
            NativeArray<int> vertexOffsets = (NativeArray<int>)(PlanetLayerReflection.VertexOffsetsField.GetValue(layer) ?? throw new InvalidOperationException("tileIDToVerts_offsets 为 null"));
            NativeArray<int> neighborOffsets = (NativeArray<int>)(PlanetLayerReflection.NeighborOffsetsField.GetValue(layer) ?? throw new InvalidOperationException("tileIDToNeighbors_offsets 为 null"));
            NativeArray<PlanetTile> neighborValues = (NativeArray<PlanetTile>)(PlanetLayerReflection.NeighborValuesField.GetValue(layer) ?? throw new InvalidOperationException("tileIDToNeighbors_values 为 null"));

            TileVec3[] vertices = new TileVec3[verts.IsCreated ? verts.Length : 0];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 point = verts[i];
                vertices[i] = new TileVec3(point.x, point.y, point.z);
            }
            int[] vertexOffsetsOut = new int[vertexOffsets.IsCreated ? vertexOffsets.Length : 0];
            for (int i = 0; i < vertexOffsetsOut.Length; i++)
            {
                vertexOffsetsOut[i] = vertexOffsets[i];
            }
            int[] neighborOffsetsOut = new int[neighborOffsets.IsCreated ? neighborOffsets.Length : 0];
            for (int i = 0; i < neighborOffsetsOut.Length; i++)
            {
                neighborOffsetsOut[i] = neighborOffsets[i];
            }
            PlanetTileRef[] neighbors = new PlanetTileRef[neighborValues.IsCreated ? neighborValues.Length : 0];
            for (int i = 0; i < neighbors.Length; i++)
            {
                neighbors[i] = new PlanetTileRef(neighborValues[i].tileId, layerId);
            }
            float averageTileSize = (float)(PlanetLayerReflection.AverageTileSizeField.GetValue(layer) ?? throw new InvalidOperationException("averageTileSize 为 null"));
            List<Tile> tiles = ReadTileList(layer);
            string[] tags = PlanetLayerTagStore.TagsFor(layer, tiles.Count);
            TileCellState[] cells = new TileCellState[tiles.Count];
            for (int i = 0; i < tiles.Count; i++)
            {
                cells[i] = ReadCell(tiles[i], layerId, i, tags[i]);
            }
            Vector3 origin = layer.Origin;
            Vector3 viewCenter = layer.ViewCenter;
            return new PlanetLayerState
            {
                LayerId = layerId,
                DefName = def.defName,
                Radius = layer.Radius,
                Origin = new TileVec3(origin.x, origin.y, origin.z),
                ViewCenter = new TileVec3(viewCenter.x, viewCenter.y, viewCenter.z),
                ViewAngle = layer.ViewAngle,
                AverageTileSize = averageTileSize,
                Vertices = vertices,
                VertexOffsets = vertexOffsetsOut,
                NeighborOffsets = neighborOffsetsOut,
                Neighbors = neighbors,
                Cells = cells,
            };
        }

        /// <summary>
        /// 读档重放用（P4b）：读"刚由原版 InitializeLayer 重建、还没读 tiles"的**基线几何状态**——
        /// 四数组 + averageTileSize + 身份字段；逐格用占位数据（BiomeShortHash=0 / FeatureUniqueId=-1 / 其余 0 / 空链接）。
        /// 草稿的几何与邻接推导只依赖顶点/邻居表，不依赖逐格数据；重放结果只取其几何与 id 顺序。
        /// </summary>
        internal static PlanetLayerState ReadGeometryState(PlanetLayer layer)
        {
            int layerId = layer.LayerID;
            PlanetLayerDef? def = layer.Def ?? throw new InvalidOperationException("PlanetLayer.Def 为 null：layerId=" + layerId);
            NativeArray<Vector3> verts = (NativeArray<Vector3>)(PlanetLayerReflection.VertsField.GetValue(layer) ?? throw new InvalidOperationException("verts 为 null"));
            NativeArray<int> vertexOffsets = (NativeArray<int>)(PlanetLayerReflection.VertexOffsetsField.GetValue(layer) ?? throw new InvalidOperationException("tileIDToVerts_offsets 为 null"));
            NativeArray<int> neighborOffsets = (NativeArray<int>)(PlanetLayerReflection.NeighborOffsetsField.GetValue(layer) ?? throw new InvalidOperationException("tileIDToNeighbors_offsets 为 null"));
            NativeArray<PlanetTile> neighborValues = (NativeArray<PlanetTile>)(PlanetLayerReflection.NeighborValuesField.GetValue(layer) ?? throw new InvalidOperationException("tileIDToNeighbors_values 为 null"));
            if (!verts.IsCreated || !vertexOffsets.IsCreated || !neighborOffsets.IsCreated || !neighborValues.IsCreated)
            {
                throw new InvalidOperationException("基线几何数组未创建（InitializeLayer 未执行？）layerId=" + layerId);
            }
            TileVec3[] vertices = new TileVec3[verts.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 point = verts[i];
                vertices[i] = new TileVec3(point.x, point.y, point.z);
            }
            int[] vertexOffsetsOut = new int[vertexOffsets.Length];
            for (int i = 0; i < vertexOffsetsOut.Length; i++)
            {
                vertexOffsetsOut[i] = vertexOffsets[i];
            }
            int[] neighborOffsetsOut = new int[neighborOffsets.Length];
            for (int i = 0; i < neighborOffsetsOut.Length; i++)
            {
                neighborOffsetsOut[i] = neighborOffsets[i];
            }
            PlanetTileRef[] neighbors = new PlanetTileRef[neighborValues.Length];
            for (int i = 0; i < neighbors.Length; i++)
            {
                neighbors[i] = new PlanetTileRef(neighborValues[i].tileId, layerId);
            }
            float averageTileSize = (float)(PlanetLayerReflection.AverageTileSizeField.GetValue(layer) ?? throw new InvalidOperationException("averageTileSize 为 null"));
            int count = neighborOffsetsOut.Length;
            TileCellState[] cells = new TileCellState[count];
            for (int i = 0; i < count; i++)
            {
                cells[i] = new TileCellState
                {
                    TileId = i,
                    LayerId = layerId,
                    BiomeShortHash = 0,
                    FeatureUniqueId = -1,
                    Mutators = Array.Empty<int>(),
                    PotentialRoads = Array.Empty<TileLink>(),
                    PotentialRivers = Array.Empty<TileLink>(),
                };
            }
            Vector3 origin = layer.Origin;
            Vector3 viewCenter = layer.ViewCenter;
            return new PlanetLayerState
            {
                LayerId = layerId,
                DefName = def.defName,
                Radius = layer.Radius,
                Origin = new TileVec3(origin.x, origin.y, origin.z),
                ViewCenter = new TileVec3(viewCenter.x, viewCenter.y, viewCenter.z),
                ViewAngle = layer.ViewAngle,
                AverageTileSize = averageTileSize,
                Vertices = vertices,
                VertexOffsets = vertexOffsetsOut,
                NeighborOffsets = neighborOffsetsOut,
                Neighbors = neighbors,
                Cells = cells,
            };
        }

        /// <summary>
        /// 读档终检用（P4b）：读当前层状态，但逐格 <c>FeatureUniqueId</c> 取自原版 <c>SurfaceLayer.tileFeature</c> 原始字节
        /// （读档 LoadingVars 阶段 <c>tile.feature</c> 尚未被 WorldFeatures 在 PostLoadInit 回填；原始字节才是存档里的事实）。
        /// 其它字段与 <see cref="ReadState"/> 相同。
        /// </summary>
        internal static PlanetLayerState ReadStateWithRawFeatures(PlanetLayer layer)
        {
            PlanetLayerState state = ReadState(layer);
            if (!(layer is SurfaceLayer surface))
            {
                return state;
            }
            byte[]? raw = surface.tileFeature;
            int count = state.CellCount;
            if (raw == null || raw.Length == 0 || count == 0)
            {
                return state;
            }
            int[] featureIds = new int[count];
            DataSerializeUtility.LoadUshort(raw, count, (int index, ushort data) => featureIds[index] = data == ushort.MaxValue ? -1 : data);
            TileCellState[] cells = new TileCellState[count];
            for (int i = 0; i < count; i++)
            {
                TileCellState c = state.Cells[i];
                cells[i] = new TileCellState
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
                    FeatureUniqueId = featureIds[i],
                    Mutators = c.Mutators,
                    RiverDist = c.RiverDist,
                    PotentialRoads = c.PotentialRoads,
                    PotentialRivers = c.PotentialRivers,
                    Tag = c.Tag ?? PlanetTileTags.Default,
                };
            }
            return new PlanetLayerState
            {
                LayerId = state.LayerId,
                DefName = state.DefName,
                Radius = state.Radius,
                Origin = state.Origin,
                ViewCenter = state.ViewCenter,
                ViewAngle = state.ViewAngle,
                AverageTileSize = state.AverageTileSize,
                Vertices = state.Vertices,
                VertexOffsets = state.VertexOffsets,
                NeighborOffsets = state.NeighborOffsets,
                Neighbors = state.Neighbors,
                Cells = cells,
            };
        }

        private static TileCellState ReadCell(Tile? tile, int layerId, int index, string tag)
        {
            if (tile == null)
            {
                throw new InvalidOperationException("tiles[" + index + "] 为 null");
            }
            BiomeDef biome = tile.PrimaryBiome ?? throw new InvalidOperationException("tiles[" + index + "].PrimaryBiome 为 null");
            List<int> mutators = new List<int>();
            List<TileMutatorDef>? mutatorDefs = tile.mutatorsNullable;
            if (mutatorDefs != null)
            {
                for (int i = 0; i < mutatorDefs.Count; i++)
                {
                    TileMutatorDef mutator = mutatorDefs[i] ?? throw new InvalidOperationException("tiles[" + index + "].mutatorsNullable[" + i + "] 为 null");
                    mutators.Add(mutator.shortHash);
                }
            }
            List<TileLink> roads = new List<TileLink>();
            List<TileLink> rivers = new List<TileLink>();
            int riverDist = 0;
            if (tile is SurfaceTile surface)
            {
                riverDist = surface.riverDist;
                if (surface.potentialRoads != null)
                {
                    for (int i = 0; i < surface.potentialRoads.Count; i++)
                    {
                        SurfaceTile.RoadLink link = surface.potentialRoads[i];
                        RoadDef road = link.road ?? throw new InvalidOperationException("tiles[" + index + "].potentialRoads[" + i + "].road 为 null");
                        roads.Add(new TileLink(link.neighbor.tileId, road.shortHash));
                    }
                }
                if (surface.potentialRivers != null)
                {
                    for (int i = 0; i < surface.potentialRivers.Count; i++)
                    {
                        SurfaceTile.RiverLink link = surface.potentialRivers[i];
                        RiverDef river = link.river ?? throw new InvalidOperationException("tiles[" + index + "].potentialRivers[" + i + "].river 为 null");
                        rivers.Add(new TileLink(link.neighbor.tileId, river.shortHash));
                    }
                }
            }
            return new TileCellState
            {
                TileId = tile.tile.tileId,
                LayerId = layerId,
                BiomeShortHash = biome.shortHash,
                Elevation = tile.elevation,
                Hilliness = (int)tile.hilliness,
                Temperature = tile.temperature,
                Rainfall = tile.rainfall,
                Swampiness = tile.swampiness,
                Pollution = tile.pollution,
                FeatureUniqueId = tile.feature != null ? tile.feature.uniqueID : -1,
                Mutators = mutators.ToArray(),
                RiverDist = riverDist,
                PotentialRoads = roads.ToArray(),
                PotentialRivers = rivers.ToArray(),
                Tag = tag ?? PlanetTileTags.Default,
            };
        }
    }

    /// <summary>
    /// P-3 运行时 per-layer tag 侧表：原版引擎层（<c>Tile</c>/<c>PlanetLayer</c>）没有 tag 字段，
    /// PFL 在内存里以 <see cref="PlanetLayer"/> 为键保存"每格 tag 数组"（长度 = 该层当前 TilesCount；空串=默认）。
    /// <list type="bullet">
    /// <item>Captured/Snapshot：<see cref="PlanetLayerSnapshot.ReadState"/> 合并本表 → <c>TileCellState.Tag</c>；</item>
    /// <item>Apply 成功（S3 <c>PlanetLayerWriter.Write</c>）：写入新 tag 数组；回滚 R1（<c>RestoreLayer</c>）：换回快照里的 tag；</item>
    /// <item>读档重放（<c>InstallReplayGeometry</c>）：写入重放得到的 tag 数组；未编辑层/无 <c>pflLayerTiles</c>：<c>OnExposeDataPrefix</c> 清掉该层条目；</item>
    /// <item>换世界/删层清理：<c>World.FinalizeInit</c> 后置按当前 <c>WorldGrid.PlanetLayers</c> 剪枝；拒绝读档时移除该层条目；</item>
    /// <item>表不持有 <see cref="Tile"/> / 世界对象，只持有 <see cref="PlanetLayer"/> 键与 string[]；世界替换后经后置剪枝不再保留旧层引用。</item>
    /// </list>
    /// 表的读写只在主线程（Snapshot/Writer/Persistence 钩子）进行，不加锁。
    /// </summary>
    internal static class PlanetLayerTagStore
    {
        private static readonly Dictionary<PlanetLayer, string[]> tables = new Dictionary<PlanetLayer, string[]>();

        /// <summary>返回该层当前每格 tag（长度 = <paramref name="count"/>；无表/长度不匹配 ⇒ 全默认 tag）。返回新数组副本。</summary>
        internal static string[] TagsFor(PlanetLayer layer, int count)
        {
            string[] result = new string[count];
            string[]? stored;
            if (layer != null && tables.TryGetValue(layer, out stored) && stored.Length == count)
            {
                Array.Copy(stored, result, count);
            }
            for (int i = 0; i < count; i++)
            {
                if (result[i] == null)
                {
                    result[i] = PlanetTileTags.Default;
                }
            }
            return result;
        }

        /// <summary>写入该层每格 tag（自动拷贝；全默认 tag 时不保留条目以省内存）。</summary>
        internal static void SetTags(PlanetLayer layer, string[]? tags)
        {
            if (layer == null)
            {
                return;
            }
            if (tags == null || tags.Length == 0)
            {
                tables.Remove(layer);
                return;
            }
            bool any = false;
            string[] copy = new string[tags.Length];
            for (int i = 0; i < tags.Length; i++)
            {
                string value = tags[i] ?? PlanetTileTags.Default;
                copy[i] = value;
                if (!PlanetTileTags.IsDefault(value))
                {
                    any = true;
                }
            }
            if (any)
            {
                tables[layer] = copy;
            }
            else
            {
                tables.Remove(layer);
            }
        }

        internal static void SetTagsFromCells(PlanetLayer layer, IReadOnlyList<TileCellState>? cells)
        {
            if (layer == null)
            {
                return;
            }
            if (cells == null || cells.Count == 0)
            {
                tables.Remove(layer);
                return;
            }
            string[] tags = new string[cells.Count];
            for (int i = 0; i < tags.Length; i++)
            {
                tags[i] = cells[i] != null ? (cells[i]!.Tag ?? PlanetTileTags.Default) : PlanetTileTags.Default;
            }
            SetTags(layer, tags);
        }

        internal static void Remove(PlanetLayer layer)
        {
            if (layer != null)
            {
                tables.Remove(layer);
            }
        }

        internal static int TrackedLayers => tables.Count;

        internal static int StoredCount(PlanetLayer layer)
        {
            string[]? stored;
            return layer != null && tables.TryGetValue(layer, out stored) ? stored.Length : 0;
        }

        /// <summary>后置剪枝：只保留仍在当前世界层表里的层（旧世界/已删层的 tag 侧表条目一并丢弃，不泄漏旧层对象）。</summary>
        internal static void Prune(ICollection<PlanetLayer> validLayers)
        {
            if (tables.Count == 0)
            {
                return;
            }
            List<PlanetLayer>? stale = null;
            foreach (PlanetLayer layer in tables.Keys)
            {
                if (validLayers == null || !validLayers.Contains(layer))
                {
                    (stale ?? (stale = new List<PlanetLayer>())).Add(layer);
                }
            }
            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    tables.Remove(stale[i]);
                }
            }
        }
    }
}
