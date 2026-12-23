// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：e92a378
using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Unity.Collections;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 一次编辑的"新对象"包（S2 产物）：新 NativeArray×4 + 新 Tile 克隆列表 + 新 finder/pather/filler。
    /// 旧对象从不被它修改；失败时由 <see cref="DisposeArrays"/> / <see cref="DisposeHelpers"/> 释放新对象。
    /// </summary>
    internal sealed class PlanetLayerPrepared
    {
        internal NativeArray<Vector3> Verts;
        internal NativeArray<int> VertexOffsets;
        internal NativeArray<int> NeighborOffsets;
        internal NativeArray<PlanetTile> NeighborValues;
        internal float AverageTileSize;
        /// <summary>P-3：新状态的逐格 tag（与 Tiles 同下标；S3 Write 时写入运行时侧表）。</summary>
        internal string[] Tags = Array.Empty<string>();
        internal List<Tile> Tiles = new List<Tile>();
        internal FastTileFinder? Finder;
        internal WorldPathing? Pather;
        internal WorldFloodFiller? Filler;
        internal string StateHash = string.Empty;
        internal int CellCount;

        internal void DisposeArrays()
        {
            DisposeIfCreated(ref Verts);
            DisposeIfCreated(ref VertexOffsets);
            DisposeIfCreated(ref NeighborOffsets);
            DisposeIfCreated(ref NeighborValues);
        }

        internal void DisposeHelpers()
        {
            if (Finder != null)
            {
                Finder.Dispose();
                Finder = null;
            }
            if (Pather != null)
            {
                Pather.Dispose();
                Pather = null;
            }
            Filler = null;
        }

        private static void DisposeIfCreated<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated)
            {
                array.Dispose();
            }
            array = default;
        }
    }

    /// <summary>
    /// 把草稿状态变成新的层对象并覆写回**同一个** <see cref="PlanetLayer"/>（计划 §六 第 3、4 步）。
    ///
    /// - 产物（<see cref="Prepare"/>，S2）：新 NativeArray ×4（<c>verts</c> 为世界单位 float；邻居值 <c>new PlanetTile(id, layer)</c>）、
    ///   新 <see cref="Tile"/> 克隆（从逐格纯数据重建；**不改旧 Tile 对象**，旧列表原样扣在快照里）、
    ///   averageTileSize（草稿按新几何重算的值）。若新数组读回的状态指纹 ≠ 草稿指纹（H2≠H1）直接抛（不写层）。
    /// - 覆写（<see cref="Write"/>，S3）：反射写 <c>verts</c> / <c>tileIDToVerts_offsets</c> / <c>tileIDToNeighbors_offsets</c> /
    ///   <c>tileIDToNeighbors_values</c> / <c>averageTileSize</c>；**同一个 List 对象** <c>Clear()</c> 后灌入新 Tile 克隆；
    ///   然后才构造并装上新的 <c>FastTileFinder</c> / <c>WorldPathing</c> / <c>WorldFloodFiller</c>
    ///   （三者构造时按 <c>layer.TilesCount</c> 定容 ⇒ 必须在数组已换成新长度之后才 new；旧对象不 Dispose）。
    /// - 不调用 <c>PlanetLayer.InitializeLayer()</c> / <c>Dispose()</c> / <c>RemovePlanetLayer</c>（层对象与 LayerID 不变）。
    /// - 回滚（<see cref="RestoreLayer"/>）：把快照扣住的旧 NativeArray 原对象、旧 tiles 顺序、旧 averageTileSize、
    ///   旧 finder/pather/filler 引用逐项换回。
    /// </summary>
    internal static class PlanetLayerWriter
    {
        /// <summary>
        /// S2：按草稿状态造新对象并自检（H2 = 从新数组读回的状态指纹，必须等于草稿指纹 <paramref name="next"/>.StateHash()）。
        /// 失败时新数组已释放、层未动。不在此构造 finder/pather/filler（它们按 TilesCount 定容，见 <see cref="Write"/>）。
        /// </summary>
        internal static PlanetLayerPrepared Prepare(PlanetLayer layer, PlanetLayerState next)
        {
            if (layer == null)
            {
                throw new ArgumentNullException(nameof(layer));
            }
            if (next == null)
            {
                throw new ArgumentNullException(nameof(next));
            }
            if (layer.Def == null)
            {
                throw new InvalidOperationException("PlanetLayer.Def 为 null");
            }
            int count = next.CellCount;
            PlanetLayerPrepared prepared = new PlanetLayerPrepared { CellCount = count };
            try
            {
                prepared.Verts = new NativeArray<Vector3>(next.Vertices.Count, Allocator.Persistent);
                for (int i = 0; i < next.Vertices.Count; i++)
                {
                    TileVec3 point = next.Vertices[i];
                    prepared.Verts[i] = new Vector3(point.X, point.Y, point.Z);
                }
                prepared.VertexOffsets = new NativeArray<int>(count, Allocator.Persistent);
                for (int i = 0; i < count; i++)
                {
                    prepared.VertexOffsets[i] = next.VertexOffsets[i];
                }
                prepared.NeighborOffsets = new NativeArray<int>(count, Allocator.Persistent);
                for (int i = 0; i < count; i++)
                {
                    prepared.NeighborOffsets[i] = next.NeighborOffsets[i];
                }
                prepared.NeighborValues = new NativeArray<PlanetTile>(next.Neighbors.Count, Allocator.Persistent);
                for (int i = 0; i < next.Neighbors.Count; i++)
                {
                    prepared.NeighborValues[i] = new PlanetTile(next.Neighbors[i].TileId, layer);
                }
                prepared.AverageTileSize = next.AverageTileSize;
                string[] preparedTags = new string[count];
                for (int i = 0; i < count; i++)
                {
                    preparedTags[i] = next.Cells[i] != null && next.Cells[i].Tag != null ? next.Cells[i].Tag : PlanetTileTags.Default;
                }
                prepared.Tags = preparedTags;
                prepared.Tiles = BuildTileClones(layer, next);

                // H2：从新数组读回拼一个状态再算指纹，必须与草稿指纹 H1 一致。
                PlanetLayerState readBack = ReadBackFromArrays(layer, next, prepared);
                string h2 = readBack.StateHash();
                if (h2 != next.StateHash())
                {
                    throw new InvalidOperationException("S2 自检失败：新数组读回 hash=" + h2 + " ≠ 草稿 H1=" + next.StateHash());
                }
                prepared.StateHash = h2;
                return prepared;
            }
            catch
            {
                prepared.DisposeArrays();
                throw;
            }
        }

        /// <summary>
        /// S3：把新对象覆写进层（反射写字段；同一个 tiles List 对象 Clear/AddRange；最后构造并装上新的 finder/pather/filler）。
        /// 不 Dispose 任何旧对象。
        /// </summary>
        internal static void Write(PlanetLayer layer, PlanetLayerPrepared prepared)
        {
            if (layer == null)
            {
                throw new ArgumentNullException(nameof(layer));
            }
            if (prepared == null)
            {
                throw new ArgumentNullException(nameof(prepared));
            }
            PlanetLayerReflection.VertsField.SetValue(layer, prepared.Verts);
            PlanetLayerReflection.VertexOffsetsField.SetValue(layer, prepared.VertexOffsets);
            PlanetLayerReflection.NeighborOffsetsField.SetValue(layer, prepared.NeighborOffsets);
            PlanetLayerReflection.NeighborValuesField.SetValue(layer, prepared.NeighborValues);
            PlanetLayerReflection.AverageTileSizeField.SetValue(layer, prepared.AverageTileSize);
            List<Tile> tileList = PlanetLayerSnapshot.ReadTileList(layer);
            tileList.Clear();
            tileList.AddRange(prepared.Tiles);
            PlanetLayerTagStore.SetTags(layer, prepared.Tags);
            // 新的 finder/pather/filler 按 layer.TilesCount（= 新 neighborOffsets 长度）定容，必须在数组换好之后构造。
            FastTileFinder finder = new FastTileFinder(layer);
            WorldPathing pather = new WorldPathing(layer);
            WorldFloodFiller filler = new WorldFloodFiller(layer);
            prepared.Finder = finder;
            prepared.Pather = pather;
            prepared.Filler = filler;
            finder.DirtyCache();
            PlanetLayerReflection.FinderField.SetValue(layer, finder);
            PlanetLayerReflection.PatherField.SetValue(layer, pather);
            PlanetLayerReflection.FillerField.SetValue(layer, filler);
        }

        /// <summary>
        /// 读档重放安装（P4b，在 <c>ExposeBody</c> 前缀里调用——此时原版 <c>InitializeLayer()</c> 刚把**基线**几何建好、
        /// <c>tiles</c> 列表还是空的）：把重放得到的最终几何**直接装进层**（反射写 5 个字段），
        /// 随后按最终 <c>TilesCount</c> 新建并装上 <c>FastTileFinder</c> / <c>WorldPathing</c> / <c>WorldFloodFiller</c>；
        /// **不碰 tiles 列表**（接下来的原版 <c>RawDataToTiles</c> 会按最终 TilesCount 造 tiles）。
        /// 释放基线旧 NativeArray ×4 与基线旧 finder/pather。WorldDrawLayers 保持 InitializeLayer 建的那批（只置脏）。
        /// 数组全部分配成功后才写字段；分配失败先释放新建的局部数组再抛。
        /// </summary>
        internal static void InstallReplayGeometry(PlanetLayer layer, PlanetLayerState finalState)
        {
            if (layer == null)
            {
                throw new ArgumentNullException(nameof(layer));
            }
            if (finalState == null)
            {
                throw new ArgumentNullException(nameof(finalState));
            }
            int count = finalState.CellCount;
            NativeArray<Vector3> oldVerts = (NativeArray<Vector3>)(PlanetLayerReflection.VertsField.GetValue(layer) ?? default(NativeArray<Vector3>));
            NativeArray<int> oldVertexOffsets = (NativeArray<int>)(PlanetLayerReflection.VertexOffsetsField.GetValue(layer) ?? default(NativeArray<int>));
            NativeArray<int> oldNeighborOffsets = (NativeArray<int>)(PlanetLayerReflection.NeighborOffsetsField.GetValue(layer) ?? default(NativeArray<int>));
            NativeArray<PlanetTile> oldNeighborValues = (NativeArray<PlanetTile>)(PlanetLayerReflection.NeighborValuesField.GetValue(layer) ?? default(NativeArray<PlanetTile>));
            FastTileFinder? oldFinder = PlanetLayerReflection.FinderField.GetValue(layer) as FastTileFinder;
            WorldPathing? oldPather = PlanetLayerReflection.PatherField.GetValue(layer) as WorldPathing;

            NativeArray<Vector3> verts = default;
            NativeArray<int> vertexOffsets = default;
            NativeArray<int> neighborOffsets = default;
            NativeArray<PlanetTile> neighborValues = default;
            FastTileFinder? finder = null;
            WorldPathing? pather = null;
            try
            {
                verts = new NativeArray<Vector3>(finalState.Vertices.Count, Allocator.Persistent);
                for (int i = 0; i < finalState.Vertices.Count; i++)
                {
                    TileVec3 point = finalState.Vertices[i];
                    verts[i] = new Vector3(point.X, point.Y, point.Z);
                }
                vertexOffsets = new NativeArray<int>(count, Allocator.Persistent);
                neighborOffsets = new NativeArray<int>(count, Allocator.Persistent);
                for (int i = 0; i < count; i++)
                {
                    vertexOffsets[i] = finalState.VertexOffsets[i];
                    neighborOffsets[i] = finalState.NeighborOffsets[i];
                }
                neighborValues = new NativeArray<PlanetTile>(finalState.Neighbors.Count, Allocator.Persistent);
                for (int i = 0; i < finalState.Neighbors.Count; i++)
                {
                    neighborValues[i] = new PlanetTile(finalState.Neighbors[i].TileId, layer);
                }
                PlanetLayerReflection.VertsField.SetValue(layer, verts);
                PlanetLayerReflection.VertexOffsetsField.SetValue(layer, vertexOffsets);
                PlanetLayerReflection.NeighborOffsetsField.SetValue(layer, neighborOffsets);
                PlanetLayerReflection.NeighborValuesField.SetValue(layer, neighborValues);
                PlanetLayerReflection.AverageTileSizeField.SetValue(layer, finalState.AverageTileSize);
                PlanetLayerTagStore.SetTagsFromCells(layer, finalState.Cells);
                verts = default;
                vertexOffsets = default;
                neighborOffsets = default;
                neighborValues = default;
                // 新 finder/pather/filler 按 layer.TilesCount（= 最终 neighborOffsets 长度）定容，必须在数组换好之后构造。
                finder = new FastTileFinder(layer);
                finder.DirtyCache();
                pather = new WorldPathing(layer);
                WorldFloodFiller filler = new WorldFloodFiller(layer);
                PlanetLayerReflection.FinderField.SetValue(layer, finder);
                PlanetLayerReflection.PatherField.SetValue(layer, pather);
                PlanetLayerReflection.FillerField.SetValue(layer, filler);
                finder = null;
                pather = null;
            }
            finally
            {
                if (verts.IsCreated)
                {
                    verts.Dispose();
                }
                if (vertexOffsets.IsCreated)
                {
                    vertexOffsets.Dispose();
                }
                if (neighborOffsets.IsCreated)
                {
                    neighborOffsets.Dispose();
                }
                if (neighborValues.IsCreated)
                {
                    neighborValues.Dispose();
                }
                if (finder != null)
                {
                    finder.Dispose();
                }
                if (pather != null)
                {
                    pather.Dispose();
                }
            }
            // 释放基线旧 NativeArray 与基线旧 finder/pather（新对象已装上）。
            if (oldVerts.IsCreated)
            {
                oldVerts.Dispose();
            }
            if (oldVertexOffsets.IsCreated)
            {
                oldVertexOffsets.Dispose();
            }
            if (oldNeighborOffsets.IsCreated)
            {
                oldNeighborOffsets.Dispose();
            }
            if (oldNeighborValues.IsCreated)
            {
                oldNeighborValues.Dispose();
            }
            oldFinder?.Dispose();
            oldPather?.Dispose();
            layer.SetAllLayersDirty();
        }

        /// <summary>回滚 R1：把快照扣住的旧对象原样换回层（旧 NativeArray 原对象、旧 tiles 顺序、旧 averageTileSize、旧 finder/pather/filler）。</summary>
        internal static void RestoreLayer(PlanetLayer layer, PlanetLayerSnapshot snapshot)
        {
            if (layer == null)
            {
                throw new ArgumentNullException(nameof(layer));
            }
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }
            PlanetLayerReflection.VertsField.SetValue(layer, snapshot.OldVerts);
            PlanetLayerReflection.VertexOffsetsField.SetValue(layer, snapshot.OldVertexOffsets);
            PlanetLayerReflection.NeighborOffsetsField.SetValue(layer, snapshot.OldNeighborOffsets);
            PlanetLayerReflection.NeighborValuesField.SetValue(layer, snapshot.OldNeighborValues);
            PlanetLayerReflection.AverageTileSizeField.SetValue(layer, snapshot.OldAverageTileSize);
            PlanetLayerTagStore.SetTagsFromCells(layer, snapshot.State.Cells);
            List<Tile> tileList = PlanetLayerSnapshot.ReadTileList(layer);
            tileList.Clear();
            tileList.AddRange(snapshot.OldTileOrder);
            PlanetLayerReflection.FinderField.SetValue(layer, snapshot.OldFinder);
            PlanetLayerReflection.PatherField.SetValue(layer, snapshot.OldPather);
            PlanetLayerReflection.FillerField.SetValue(layer, snapshot.OldFiller);
        }

        /// <summary>成功收尾后释放旧对象（旧 NativeArray×4 + 旧 finder/pather；旧 filler 无 Dispose）。此时层已全部用新对象。</summary>
        internal static void ReleaseOld(PlanetLayerSnapshot snapshot)
        {
            if (snapshot.OldVerts.IsCreated)
            {
                snapshot.OldVerts.Dispose();
            }
            if (snapshot.OldVertexOffsets.IsCreated)
            {
                snapshot.OldVertexOffsets.Dispose();
            }
            if (snapshot.OldNeighborOffsets.IsCreated)
            {
                snapshot.OldNeighborOffsets.Dispose();
            }
            if (snapshot.OldNeighborValues.IsCreated)
            {
                snapshot.OldNeighborValues.Dispose();
            }
            snapshot.OldFinder.Dispose();
            snapshot.OldPather.Dispose();
        }

        /// <summary>
        /// 从新数组 + 草稿逐格数据读回拼一个状态（H2 的输入）。与 <see cref="PlanetLayerSnapshot.ReadState"/> 同构，
        /// 但不碰层：直接读 prepared 的 NativeArray 与克隆后的 Tile（克隆是否正确也要被它照出来）。
        /// </summary>
        private static PlanetLayerState ReadBackFromArrays(PlanetLayer layer, PlanetLayerState next, PlanetLayerPrepared prepared)
        {
            TileVec3[] vertices = new TileVec3[prepared.Verts.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 point = prepared.Verts[i];
                vertices[i] = new TileVec3(point.x, point.y, point.z);
            }
            int[] vertexOffsets = new int[prepared.VertexOffsets.Length];
            for (int i = 0; i < vertexOffsets.Length; i++)
            {
                vertexOffsets[i] = prepared.VertexOffsets[i];
            }
            int[] neighborOffsets = new int[prepared.NeighborOffsets.Length];
            for (int i = 0; i < neighborOffsets.Length; i++)
            {
                neighborOffsets[i] = prepared.NeighborOffsets[i];
            }
            int[] neighborIds = new int[prepared.NeighborValues.Length];
            for (int i = 0; i < neighborIds.Length; i++)
            {
                PlanetTile neighbor = prepared.NeighborValues[i];
                if (!ReferenceEquals(neighbor.Layer, layer))
                {
                    throw new InvalidOperationException("S2 自检失败：新邻居值第 " + i + " 项不指向本层");
                }
                neighborIds[i] = neighbor.tileId;
            }
            // 克隆的逐格数据回读：把克隆的 Tile 按与 ReadCell 相同的口径转回纯数据，再与草稿逐格比。
            TileCellState[] cells = new TileCellState[prepared.Tiles.Count];
            for (int i = 0; i < prepared.Tiles.Count; i++)
            {
                string tag = i < prepared.Tags.Length ? prepared.Tags[i] : PlanetTileTags.Default;
                cells[i] = ReadCellFromClone(prepared.Tiles[i], layer.LayerID, i, tag);
            }
            return new PlanetLayerState
            {
                LayerId = layer.LayerID,
                DefName = layer.Def != null ? layer.Def.defName : string.Empty,
                Radius = layer.Radius,
                Origin = next.Origin,
                ViewCenter = next.ViewCenter,
                ViewAngle = next.ViewAngle,
                AverageTileSize = prepared.AverageTileSize,
                Vertices = vertices,
                VertexOffsets = vertexOffsets,
                NeighborOffsets = neighborOffsets,
                Neighbors = ToRefs(neighborIds, layer.LayerID),
                Cells = cells,
            };
        }

        private static PlanetTileRef[] ToRefs(int[] ids, int layerId)
        {
            PlanetTileRef[] refs = new PlanetTileRef[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                refs[i] = new PlanetTileRef(ids[i], layerId);
            }
            return refs;
        }

        /// <summary>按草稿逐格数据造新 Tile 克隆（不碰任何旧 Tile 对象）。Def 引用按 shortHash 重新解析；找不到就抛（不兜底）。</summary>
        private static List<Tile> BuildTileClones(PlanetLayer layer, PlanetLayerState next)
        {
            Type tileType = layer.Def?.tileType ?? throw new InvalidOperationException("PlanetLayerDef.tileType 为 null");
            List<Tile> clones = new List<Tile>(next.CellCount);
            for (int i = 0; i < next.CellCount; i++)
            {
                TileCellState cell = next.Cells[i];
                if (cell == null)
                {
                    throw new InvalidOperationException("草稿逐格数据第 " + i + " 项为 null");
                }
                if (cell.TileId != i)
                {
                    throw new InvalidOperationException("草稿逐格数据第 " + i + " 项的 TileId=" + cell.TileId + "（必须等于下标）");
                }
                PlanetTile planetTile = new PlanetTile(cell.TileId, layer);
                Tile tile = CreateTile(tileType, planetTile, i);
                BiomeDef biome = DefDatabase<BiomeDef>.GetByShortHash((ushort)cell.BiomeShortHash)
                    ?? throw new InvalidOperationException("第 " + i + " 格：找不到 BiomeDef shortHash=" + cell.BiomeShortHash);
                tile.PrimaryBiome = biome;
                tile.elevation = cell.Elevation;
                tile.hilliness = (Hilliness)cell.Hilliness;
                tile.temperature = cell.Temperature;
                tile.rainfall = cell.Rainfall;
                tile.swampiness = cell.Swampiness;
                tile.pollution = cell.Pollution;
                tile.tile = planetTile;
                if (cell.FeatureUniqueId >= 0)
                {
                    WorldFeatures? features = Find.World != null ? Find.World.features : null;
                    WorldFeature? feature = features?.GetFeatureWithID(cell.FeatureUniqueId);
                    if (feature == null)
                    {
                        throw new InvalidOperationException("第 " + i + " 格：找不到 WorldFeature uniqueID=" + cell.FeatureUniqueId);
                    }
                    tile.feature = feature;
                }
                else
                {
                    tile.feature = null;
                }
                if (cell.Mutators.Count > 0)
                {
                    List<TileMutatorDef> mutators = new List<TileMutatorDef>(cell.Mutators.Count);
                    for (int m = 0; m < cell.Mutators.Count; m++)
                    {
                        TileMutatorDef mutator = DefDatabase<TileMutatorDef>.GetByShortHash((ushort)cell.Mutators[m])
                            ?? throw new InvalidOperationException("第 " + i + " 格：找不到 TileMutatorDef shortHash=" + cell.Mutators[m]);
                        mutators.Add(mutator);
                    }
                    tile.mutatorsNullable = mutators;
                }
                else
                {
                    tile.mutatorsNullable = null;
                }
                if (tile is SurfaceTile surface)
                {
                    surface.riverDist = cell.RiverDist;
                    surface.potentialRoads = BuildRoadLinks(layer, cell, i);
                    surface.potentialRivers = BuildRiverLinks(layer, cell, i);
                }
                else if (cell.RiverDist != 0 || cell.PotentialRoads.Count > 0 || cell.PotentialRivers.Count > 0)
                {
                    throw new InvalidOperationException("第 " + i + " 格带有 SurfaceTile 字段（riverDist/道路/河流），但 tileType=" + tileType.FullName + " 不是 SurfaceTile");
                }
                clones.Add(tile);
            }
            return clones;
        }

        private static Tile CreateTile(Type tileType, PlanetTile planetTile, int index)
        {
            object? created;
            try
            {
                created = Activator.CreateInstance(tileType, new object[] { planetTile });
            }
            catch (MissingMethodException missing)
            {
                throw new InvalidOperationException("第 " + index + " 格：tileType " + tileType.FullName
                    + " 没有 (PlanetTile) 构造器（PlanetLayer.RawDataToTiles 也要求它）", missing);
            }
            return created as Tile ?? throw new InvalidOperationException("tileType " + tileType.FullName + " 不是 Tile 子类");
        }

        private static List<SurfaceTile.RoadLink>? BuildRoadLinks(PlanetLayer layer, TileCellState cell, int index)
        {
            if (cell.PotentialRoads.Count == 0)
            {
                return null;
            }
            List<SurfaceTile.RoadLink> links = new List<SurfaceTile.RoadLink>(cell.PotentialRoads.Count);
            for (int i = 0; i < cell.PotentialRoads.Count; i++)
            {
                TileLink link = cell.PotentialRoads[i];
                RoadDef road = DefDatabase<RoadDef>.GetByShortHash((ushort)link.DefShortHash)
                    ?? throw new InvalidOperationException("第 " + index + " 格：找不到 RoadDef shortHash=" + link.DefShortHash);
                links.Add(new SurfaceTile.RoadLink { neighbor = new PlanetTile(link.NeighborId, layer), road = road });
            }
            return links;
        }

        private static List<SurfaceTile.RiverLink>? BuildRiverLinks(PlanetLayer layer, TileCellState cell, int index)
        {
            if (cell.PotentialRivers.Count == 0)
            {
                return null;
            }
            List<SurfaceTile.RiverLink> links = new List<SurfaceTile.RiverLink>(cell.PotentialRivers.Count);
            for (int i = 0; i < cell.PotentialRivers.Count; i++)
            {
                TileLink link = cell.PotentialRivers[i];
                RiverDef river = DefDatabase<RiverDef>.GetByShortHash((ushort)link.DefShortHash)
                    ?? throw new InvalidOperationException("第 " + index + " 格：找不到 RiverDef shortHash=" + link.DefShortHash);
                links.Add(new SurfaceTile.RiverLink { neighbor = new PlanetTile(link.NeighborId, layer), river = river });
            }
            return links;
        }

        /// <summary>把克隆的 Tile 按 <see cref="PlanetLayerSnapshot"/> 同口径转回逐格纯数据（H2 回读用）。</summary>
        private static TileCellState ReadCellFromClone(Tile? tile, int layerId, int index, string tag)
        {
            if (tile == null)
            {
                throw new InvalidOperationException("新 Tile 克隆第 " + index + " 项为 null");
            }
            BiomeDef biome = tile.PrimaryBiome ?? throw new InvalidOperationException("新 Tile 克隆第 " + index + " 项 PrimaryBiome 为 null");
            List<int> mutators = new List<int>();
            if (tile.mutatorsNullable != null)
            {
                for (int i = 0; i < tile.mutatorsNullable.Count; i++)
                {
                    mutators.Add(tile.mutatorsNullable[i].shortHash);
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
                        roads.Add(new TileLink(link.neighbor.tileId, link.road.shortHash));
                    }
                }
                if (surface.potentialRivers != null)
                {
                    for (int i = 0; i < surface.potentialRivers.Count; i++)
                    {
                        SurfaceTile.RiverLink link = surface.potentialRivers[i];
                        rivers.Add(new TileLink(link.neighbor.tileId, link.river.shortHash));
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
}
