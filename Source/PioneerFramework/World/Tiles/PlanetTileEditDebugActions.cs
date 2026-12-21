using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// P2 沙盒验收用的调试动作（开发者模式 → PFL 菜单；只走 <see cref="PlanetLayerEditService"/> 公共入口）。
    /// **不含任何内容名/星球名**：目标层按"类型 + 格数"选（最大 / 最小且 ≥128 格的 SurfaceLayer）。
    /// 动作只改内存里的层，不存档、不持久化；重启/读档后层回到存档里的状态。
    /// </summary>
    internal static class PlanetTileEditDebugActions
    {
        private const string Tag = "[lmilk] 瓦片 P2·";
        private const int MinCellsForSmallLayer = 128;

        // ── 目标层选择（只看类型与格数，不认名字）──

        private static PlanetLayer? LargestSurfaceLayer()
        {
            if (Find.WorldGrid == null)
            {
                return null;
            }
            PlanetLayer? best = null;
            int bestCount = -1;
            foreach (KeyValuePair<int, PlanetLayer> pair in Find.WorldGrid.PlanetLayers)
            {
                PlanetLayer layer = pair.Value;
                if (!(layer is SurfaceLayer))
                {
                    continue;
                }
                int count = layer.TilesCount;
                if (count > bestCount)
                {
                    bestCount = count;
                    best = layer;
                }
            }
            return best;
        }

        private static PlanetLayer? SmallestSurfaceLayer()
        {
            if (Find.WorldGrid == null)
            {
                return null;
            }
            PlanetLayer? best = null;
            int bestCount = int.MaxValue;
            foreach (KeyValuePair<int, PlanetLayer> pair in Find.WorldGrid.PlanetLayers)
            {
                PlanetLayer layer = pair.Value;
                if (!(layer is SurfaceLayer))
                {
                    continue;
                }
                int count = layer.TilesCount;
                if (count < MinCellsForSmallLayer || count >= bestCount)
                {
                    continue;
                }
                bestCount = count;
                best = layer;
            }
            return best;
        }

        // ── 同态重写（零操作批次）──

        [LudeonTK.DebugAction("PFL", "瓦片 P2·同态重写·选中层", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void HomomorphicOnSelected()
        {
            PlanetLayer? layer = PlanetLayer.Selected;
            if (layer == null)
            {
                Log.Warning(Tag + "同态重写·选中层：当前没有选中的层");
                return;
            }
            Homomorphic(layer, "同态重写·选中层");
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P2·同态重写·最大层", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void HomomorphicOnLargest()
            => Homomorphic(LargestSurfaceLayer(), "同态重写·最大层");

        [LudeonTK.DebugAction("PFL", "瓦片 P2·同态重写·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void HomomorphicOnSmallest()
            => Homomorphic(SmallestSurfaceLayer(), "同态重写·最小SurfaceLayer");

        private static void Homomorphic(PlanetLayer? layer, string label)
        {
            if (layer == null)
            {
                Log.Warning(Tag + label + "：找不到目标 SurfaceLayer");
                return;
            }
            PlanetTileEditResult result;
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                PlanetLayerState state = PlanetLayerSnapshot.ReadState(layer);
                PlanetTileBatch batch = new PlanetTileBatch(state, 1.0);
                result = PlanetLayerEditService.Apply(layer, batch);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + label + " 抛异常：" + ex);
                return;
            }
            watch.Stop();
            LogResult(label, layer, result, watch.Elapsed.TotalMilliseconds);
        }

        // ── 追加 1 格（拆 1 添 2 + 邻格改形 = 净 +1；闭合流形上不可能纯加 1 格）──

        [LudeonTK.DebugAction("PFL", "瓦片 P2·追加1格·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void AddOneTile()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "追加1格：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerState state;
            try
            {
                state = PlanetLayerSnapshot.ReadState(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "追加1格 读层失败：" + ex);
                return;
            }
            int cellCount = state.CellCount;
            // 边界边合法（原版层就是开口球冠）⇒ 追加 1 格的闭合做法：
            // 选顶点数最多的格 T（六边形最优；至少 3 顶点、≥2 条有邻格的边）删掉它腾出边界，
            // 再在它邻居的两条"刚腾空"的边上各贴一块四边形（只共享那一条边，其余边是边界边）。净变化：-1 + 2 = +1。
            int tile = -1;
            int bestVerts = 0;
            for (int i = 0; i < cellCount; i++)
            {
                int vc = state.CellVertices(i).Length;
                if (vc > bestVerts)
                {
                    bestVerts = vc;
                    tile = i;
                }
            }
            if (tile < 0 || bestVerts < 3)
            {
                Log.Warning(Tag + "追加1格：该层没有 ≥3 顶点的格");
                return;
            }
            TileVec3[] target = state.CellVertices(tile);
            PlanetTileRef[] targetNeighbors = state.CellNeighbors(tile);
            if (targetNeighbors.Length < 2)
            {
                Log.Warning(Tag + "追加1格：目标格 #" + tile + " 可共享的边不足 2 条（邻居数=" + targetNeighbors.Length + "）");
                return;
            }
            TileVec3 center = CenterOf(target);
            TileCellState source = state.Cells[tile];
            PlanetTileBatch batch = new PlanetTileBatch(state, 1.0);
            batch.RemoveTile(batch.HandleFor(tile));
            List<TileHandle> added = new List<TileHandle>();
            List<int> attachedNeighbors = new List<int>();
            for (int j = 0; j < 2; j++)
            {
                int neighborId = targetNeighbors[j].TileId;
                TileVec3 a = target[j];                                    // 目标格边 j = (v_j → v_{j+1})
                TileVec3 b = target[(j + 1) % target.Length];
                TileVec3[] neighborVerts = state.CellVertices(neighborId);
                int edgeIndex = -1;
                for (int i = 0; i < neighborVerts.Length; i++)
                {
                    TileVec3 p = neighborVerts[i];
                    TileVec3 q = neighborVerts[(i + 1) % neighborVerts.Length];
                    bool forward = SamePoint(p, a) && SamePoint(q, b);
                    bool backward = SamePoint(p, b) && SamePoint(q, a);
                    if (forward || backward)
                    {
                        edgeIndex = i;
                        break;
                    }
                }
                if (edgeIndex < 0)
                {
                    Log.Warning(Tag + "追加1格：邻格 #" + neighborId + " 的顶点里找不到与目标格共享的边");
                    return;
                }
                TileVec3 p0 = neighborVerts[edgeIndex];
                TileVec3 q0 = neighborVerts[(edgeIndex + 1) % neighborVerts.Length];
                // t：从公共边中点指向被删格中心的一小段（朝腾空的一侧；与公共边不平行 ⇒ 四边形首点扇形不退化）
                TileVec3 mid = Midpoint(a, b);
                TileVec3 t = new TileVec3((center.X - mid.X) * 0.6f, (center.Y - mid.Y) * 0.6f, (center.Z - mid.Z) * 0.6f);
                TileVec3 c1 = new TileVec3(q0.X + t.X, q0.Y + t.Y, q0.Z + t.Z);
                TileVec3 d1 = new TileVec3(p0.X + t.X, p0.Y + t.Y, p0.Z + t.Z);
                // 四边形 (p0, q0, c1, d1)：边 (p0,q0) 与邻格共享（p0→q0 即邻格的边 j），其余三条是边界边
                added.Add(batch.AddTile(new TileShape(new[] { p0, q0, c1, d1 }), CopyInit(source)));
                attachedNeighbors.Add(neighborId);
            }

            PlanetTileEditResult result;
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                result = PlanetLayerEditService.Apply(layer, batch);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "追加1格 抛异常：" + ex);
                return;
            }
            watch.Stop();
            LogResult("追加1格·最小SurfaceLayer", layer, result, watch.Elapsed.TotalMilliseconds);
            if (!result.Success)
            {
                return;
            }
            // 新句柄 → 新 id：服务结果不带 remap，这里按草稿重算一次取 remap（纯逻辑、确定性、零写入）
            PlanetTileDraftResult draft = PlanetTileDraft.Apply(batch);
            LogAddOutcome(layer, tile, attachedNeighbors, draft, added, watch.Elapsed.TotalMilliseconds);
        }

        private static void LogAddOutcome(PlanetLayer layer, int removedTile, List<int> attachedNeighbors, PlanetTileDraftResult draft, List<TileHandle> added, double elapsedMs)
        {
            if (!draft.Success || draft.Remap == null || draft.State == null)
            {
                Log.Warning(Tag + "追加1格：草稿复算失败（" + (draft.Errors.Count > 0 ? draft.Errors[0].ToString() : "?") + "）");
                return;
            }
            StringBuilder builder = new StringBuilder(Tag + "追加1格·验收 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                + " 拆格=" + removedTile.ToString(CultureInfo.InvariantCulture));
            List<PlanetTile> buffer = new List<PlanetTile>();
            for (int k = 0; k < added.Count; k++)
            {
                if (!draft.Remap.TryMapAdded(added[k], out int id))
                {
                    builder.Append(" 新句柄#").Append(k.ToString(CultureInfo.InvariantCulture)).Append("=未映射");
                    continue;
                }
                buffer.Clear();
                layer.GetTileNeighbors(new PlanetTile(id, layer), buffer);
                builder.Append(" 新增#").Append(k.ToString(CultureInfo.InvariantCulture)).Append('=').Append(id.ToString(CultureInfo.InvariantCulture))
                    .Append(" 邻居=[").Append(JoinNeighbors(buffer)).Append(']');
            }
            for (int k = 0; k < attachedNeighbors.Count; k++)
            {
                int newId = draft.Remap.MapOld(attachedNeighbors[k]);
                buffer.Clear();
                layer.GetTileNeighbors(new PlanetTile(newId, layer), buffer);
                builder.Append(" 贴边邻格#").Append(newId.ToString(CultureInfo.InvariantCulture))
                    .Append(" 邻居=[").Append(JoinNeighbors(buffer)).Append(']');
            }
            builder.Append(" 耗时ms=").Append(elapsedMs.ToString("F1", CultureInfo.InvariantCulture));
            Log.Message(builder.ToString());
            Log.Message(Tag + "追加1格·层状 " + DescribeLayer(layer));
        }

        private static TileVec3 CenterOf(TileVec3[] vertices)
        {
            float x = 0f;
            float y = 0f;
            float z = 0f;
            for (int i = 0; i < vertices.Length; i++)
            {
                x += vertices[i].X;
                y += vertices[i].Y;
                z += vertices[i].Z;
            }
            return new TileVec3(x / vertices.Length, y / vertices.Length, z / vertices.Length);
        }

        private static TileVec3 Midpoint(TileVec3 a, TileVec3 b)
            => new TileVec3((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f, (a.Z + b.Z) * 0.5f);

        private static TileInit CopyInit(TileCellState source)
        {
            return new TileInit
            {
                BiomeShortHash = source.BiomeShortHash,
                Elevation = source.Elevation,
                Hilliness = source.Hilliness,
                Temperature = source.Temperature,
                Rainfall = source.Rainfall,
                Swampiness = source.Swampiness,
                Pollution = source.Pollution,
                FeatureUniqueId = -1,
                Mutators = source.Mutators,
                RiverDist = 0,
                PotentialRoads = Array.Empty<TileLink>(),
                PotentialRivers = Array.Empty<TileLink>(),
            };
        }

        // ── 改形 1 格（闭合约束下：单格改形保持边集不变 = 反向绕序）──

        [LudeonTK.DebugAction("PFL", "瓦片 P2·改形1格·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void ReshapeOneTile()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "改形1格：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerState state;
            try
            {
                state = PlanetLayerSnapshot.ReadState(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "改形1格 读层失败：" + ex);
                return;
            }
            if (state.CellCount == 0)
            {
                Log.Warning(Tag + "改形1格：层没有格");
                return;
            }
            TileVec3[] before = state.CellVertices(0);
            TileVec3[] reversed = new TileVec3[before.Length];
            reversed[0] = before[0];
            for (int i = 1; i < before.Length; i++)
            {
                reversed[i] = before[before.Length - i];
            }
            PlanetTileBatch batch = new PlanetTileBatch(state, 1.0);
            batch.ReshapeTile(batch.HandleFor(0), new TileShape(reversed));
            PlanetTileEditResult result;
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                result = PlanetLayerEditService.Apply(layer, batch);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "改形1格 抛异常：" + ex);
                return;
            }
            watch.Stop();
            LogResult("改形1格·最小SurfaceLayer", layer, result, watch.Elapsed.TotalMilliseconds);
            if (!result.Success)
            {
                return;
            }
            string geometryAfter = PlanetLayerSnapshot.ReadState(layer).GeometryHash();
            Log.Message(Tag + "改形1格·验收 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                + " 格数=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                + " 拓扑不变(同顶点集、同边集、反向绕序) 几何hash=" + geometryAfter
                + " 与H0不同=" + (geometryAfter != result.H0) + " 层状 " + DescribeLayer(layer));
        }

        // ── 故障注入（S2/S3/S4/S5/回滚 R1 各一次）──

        [LudeonTK.DebugAction("PFL", "瓦片 P2·故障注入·S2", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FaultS2() => FaultInjection(PlanetTileFaultPoint.S2Prepare);

        [LudeonTK.DebugAction("PFL", "瓦片 P2·故障注入·S3", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FaultS3() => FaultInjection(PlanetTileFaultPoint.S3Write);

        [LudeonTK.DebugAction("PFL", "瓦片 P2·故障注入·S4", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FaultS4() => FaultInjection(PlanetTileFaultPoint.S4Refresh);

        [LudeonTK.DebugAction("PFL", "瓦片 P2·故障注入·S5", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FaultS5() => FaultInjection(PlanetTileFaultPoint.S5Finalize);

        [LudeonTK.DebugAction("PFL", "瓦片 P2·故障注入·回滚R1", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FaultRollback() => FaultInjection(PlanetTileFaultPoint.S3WriteAndRollbackR1);

        private static void FaultInjection(PlanetTileFaultPoint point)
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "故障注入·" + point + "：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerState state;
            try
            {
                state = PlanetLayerSnapshot.ReadState(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "故障注入·" + point + " 读层失败：" + ex);
                return;
            }
            string beforeHash = state.StateHash();
            PlanetTileBatch batch = new PlanetTileBatch(state, 1.0);
            PlanetTileFaultInjection.Arm(point);
            PlanetTileEditResult result;
            try
            {
                result = PlanetLayerEditService.Apply(layer, batch);
            }
            catch (Exception ex)
            {
                PlanetTileFaultInjection.Clear();
                Log.Message(Tag + "故障注入·" + point + " 抛出：" + ex.GetType().Name + ": " + ex.Message + "（回滚失败路径 = FATAL）");
                return;
            }
            PlanetTileFaultInjection.Clear();
            string afterHash = "unreadable";
            try
            {
                afterHash = PlanetLayerSnapshot.ReadState(layer).StateHash();
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "故障注入·" + point + " 之后读层失败：" + ex);
            }
            Log.Message(Tag + "故障注入·" + point + " → 结果=" + (result.Success ? "成功(意外！)" : "失败(预期)")
                + " step=" + result.FinalStep + " H0=" + result.H0 + " H1=" + result.H1
                + " 回滚后hash=" + afterHash + " 回到H0=" + (afterHash == beforeHash)
                + " msg=" + result.Message + " 问题数=" + result.Issues.Count.ToString(CultureInfo.InvariantCulture));
            Log.Message(Tag + "故障注入·" + point + " 回滚后层状 " + DescribeLayer(layer));
        }

        // ── 耗时（快照 / 哈希 / 校验；最大层与最小层各一行）──

        [LudeonTK.DebugAction("PFL", "瓦片 P2·快照耗时·最大层", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void TimeLargest() => TimeSnapshot(LargestSurfaceLayer(), "最大层");

        [LudeonTK.DebugAction("PFL", "瓦片 P2·快照耗时·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void TimeSmallest() => TimeSnapshot(SmallestSurfaceLayer(), "最小SurfaceLayer");

        private static void TimeSnapshot(PlanetLayer? layer, string label)
        {
            if (layer == null)
            {
                Log.Warning(Tag + "快照耗时·" + label + "：找不到目标 SurfaceLayer");
                return;
            }
            try
            {
                Stopwatch watch = Stopwatch.StartNew();
                PlanetLayerSnapshot snapshot = PlanetLayerSnapshot.Capture(layer);
                watch.Stop();
                double captureMs = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                string hash = snapshot.State.StateHash();
                watch.Stop();
                double hashMs = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                IReadOnlyList<PlanetTileError> errors = PlanetTileRules.Validate(snapshot.State);
                watch.Stop();
                double validateMs = watch.Elapsed.TotalMilliseconds;
                Log.Message(Tag + "快照耗时·" + label + " layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                    + " TilesCount=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                    + " verts=" + snapshot.State.Vertices.Count.ToString(CultureInfo.InvariantCulture)
                    + " 快照(含读层+校验+哈希)ms=" + captureMs.ToString("F1", CultureInfo.InvariantCulture)
                    + " 仅StateHash ms=" + hashMs.ToString("F1", CultureInfo.InvariantCulture)
                    + " 仅校验 ms=" + validateMs.ToString("F1", CultureInfo.InvariantCulture)
                    + " 校验错误=" + errors.Count.ToString(CultureInfo.InvariantCulture)
                    + " hash=" + hash);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "快照耗时·" + label + " 抛异常：" + ex);
            }
        }

        // ── 公共日志 / 描述 ──

        private static void LogResult(string label, PlanetLayer layer, PlanetTileEditResult result, double elapsedMs)
        {
            Log.Message(Tag + label + " layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                + " 结果=" + (result.Success ? "成功" : "失败")
                + " step=" + result.FinalStep + " H0=" + result.H0 + " H1=" + result.H1 + " H5=" + result.H5
                + " msg=" + result.Message + " 耗时ms=" + elapsedMs.ToString("F1", CultureInfo.InvariantCulture));
            if (result.Success)
            {
                Log.Message(Tag + label + " 层状 " + DescribeLayer(layer));
            }
            else
            {
                Log.Message(Tag + label + " 问题(" + result.Issues.Count.ToString(CultureInfo.InvariantCulture) + ")：" + string.Join(" | ", result.Issues));
            }
        }

        /// <summary>只读核对：格数 / tiles / 邻居对称与范围 / 邻居数=边数 / pathGrid 长 / reachability 长 / 温度缓存 / 随机表 / 绘制层脏。</summary>
        private static string DescribeLayer(PlanetLayer layer)
        {
            StringBuilder builder = new StringBuilder();
            int count = layer.TilesCount;
            List<Tile> tiles = PlanetLayerSnapshot.ReadTileList(layer);
            builder.Append("TilesCount=").Append(count.ToString(CultureInfo.InvariantCulture))
                .Append(" tiles=").Append(tiles.Count.ToString(CultureInfo.InvariantCulture));
            int asymmetric = 0;
            int boundary = 0;
            int excess = 0;
            List<PlanetTile> buffer = new List<PlanetTile>();
            List<PlanetTile> back = new List<PlanetTile>();
            for (int i = 0; i < count; i++)
            {
                buffer.Clear();
                layer.GetTileNeighbors(new PlanetTile(i, layer), buffer);
                int vertexCount = layer.GetMaxTileNeighborCountEver(new PlanetTile(i, layer));
                if (buffer.Count < vertexCount)
                {
                    boundary++;
                }
                else if (buffer.Count > vertexCount)
                {
                    excess++;
                }
                for (int k = 0; k < buffer.Count; k++)
                {
                    int j = buffer[k].tileId;
                    if (j < 0 || j >= count || j == i)
                    {
                        asymmetric++;
                        continue;
                    }
                    back.Clear();
                    layer.GetTileNeighbors(new PlanetTile(j, layer), back);
                    bool found = false;
                    for (int m = 0; m < back.Count; m++)
                    {
                        if (back[m].tileId == i)
                        {
                            found = true;
                            break;
                        }
                    }
                    if (!found)
                    {
                        asymmetric++;
                    }
                }
            }
            builder.Append(" 邻居不对称或越界=").Append(asymmetric.ToString(CultureInfo.InvariantCulture))
                .Append(" 边界格(邻居数<边数)=").Append(boundary.ToString(CultureInfo.InvariantCulture))
                .Append(" 邻居超边=").Append(excess.ToString(CultureInfo.InvariantCulture));
            World world = Find.World;
            float[]? difficulty = null;
            int pathLen = world.pathGrid.layerMovementDifficulty.TryGetValue(layer, out difficulty) ? difficulty.Length : -1;
            builder.Append(" pathGridLen=").Append(pathLen.ToString(CultureInfo.InvariantCulture));
            Dictionary<PlanetLayer, int[]> fields = (Dictionary<PlanetLayer, int[]>)PlanetLayerReflection.ReachabilityFieldsField.GetValue(world.reachability);
            int reachLen = fields.TryGetValue(layer, out int[]? reach) ? reach.Length : -1;
            builder.Append(" reachLen=").Append(reachLen.ToString(CultureInfo.InvariantCulture));
            builder.Append(" tempCache=").Append(world.tileTemperatures != null ? PlanetLayerReflection.TemperatureCacheCount(world.tileTemperatures).ToString(CultureInfo.InvariantCulture) : "?");
            builder.Append(" randomizedTiles=").Append(PlanetLayerReflection.RandomizedTilesField.GetValue(world.tilesInRandomOrder) == null ? "null" : "non-null");
            int dirty = 0;
            foreach (WorldDrawLayer drawLayer in layer.WorldDrawLayers)
            {
                if (drawLayer.Dirty)
                {
                    dirty++;
                }
            }
            builder.Append(" dirtyDrawLayers=").Append(dirty.ToString(CultureInfo.InvariantCulture)).Append("/").Append(layer.WorldDrawLayers.Count.ToString(CultureInfo.InvariantCulture));
            builder.Append(" averageTileSize=").Append(((float)PlanetLayerReflection.AverageTileSizeField.GetValue(layer)).ToString("R", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        private static bool SamePoint(TileVec3 a, TileVec3 b)
        {
            TileVec3 na = a.Normalized();
            TileVec3 nb = b.Normalized();
            return BitConverter.SingleToInt32Bits(na.X) == BitConverter.SingleToInt32Bits(nb.X)
                && BitConverter.SingleToInt32Bits(na.Y) == BitConverter.SingleToInt32Bits(nb.Y)
                && BitConverter.SingleToInt32Bits(na.Z) == BitConverter.SingleToInt32Bits(nb.Z);
        }

        private static string JoinNeighbors(List<PlanetTile> neighbors)
        {
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < neighbors.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }
                builder.Append(neighbors[i].tileId.ToString(CultureInfo.InvariantCulture));
            }
            return builder.ToString();
        }
    }
}
