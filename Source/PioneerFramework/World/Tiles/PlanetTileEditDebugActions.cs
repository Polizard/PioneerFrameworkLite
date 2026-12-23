// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：e92a378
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

        // ════════════════ P4a：删除 / 引用预检与迁移（沙盒用；只在内存改，不存档）════════════════

        private static int PickCleanCellId(PlanetLayerSnapshot snapshot, PlanetLayer layer, int startHint)
        {
            int oldCount = snapshot.State.CellCount;
            if (oldCount == 0)
            {
                return -1;
            }
            HashSet<int> taken = new HashSet<int>();
            List<WorldObject> objects = Find.WorldObjects.AllWorldObjectsOnLayer(layer);
            for (int i = 0; i < objects.Count; i++)
            {
                WorldObject obj = objects[i];
                if (obj != null && obj.Tile.tileId >= 0)
                {
                    taken.Add(obj.Tile.tileId);
                }
            }
            WorldLandmarks? landmarks = Find.World != null ? Find.World.landmarks : null;
            if (landmarks != null && landmarks.landmarks != null)
            {
                foreach (KeyValuePair<PlanetTile, Landmark> pair in landmarks.landmarks)
                {
                    if (pair.Key.tileId >= 0 && ReferenceEquals(pair.Key.Layer, layer))
                    {
                        taken.Add(pair.Key.tileId);
                    }
                }
            }
            for (int step = 0; step < oldCount; step++)
            {
                int id = (((startHint % oldCount) + oldCount) + step) % oldCount;
                Tile? tile = snapshot.OldTileOrder[id];
                if (tile != null && tile.feature != null)
                {
                    continue;
                }
                if (taken.Contains(id))
                {
                    continue;
                }
                return id;
            }
            return -1;
        }

        private static WorldObjectDef? PickTestObjectDef()
        {
            foreach (WorldObjectDef def in DefDatabase<WorldObjectDef>.AllDefs)
            {
                Type? type = def.worldObjectClass;
                if (type == null)
                {
                    continue;
                }
                if (type.BaseType != typeof(WorldObject))
                {
                    continue; // 只选"直接继承 WorldObject"的轻量类型（无地图/商队/派系语义）
                }
                if (typeof(IThingHolder).IsAssignableFrom(type) || typeof(Caravan).IsAssignableFrom(type) || typeof(MapParent).IsAssignableFrom(type))
                {
                    continue; // 带物品栏/商队/地图父件的类型：构造重、有地图副作用，不能当哑对象
                }
                return def;
            }
            return null;
        }

        private static WorldObject? PlaceTestObject(PlanetLayer layer, int tileId, out string error)
        {
            error = string.Empty;
            WorldObjectDef? def = PickTestObjectDef();
            if (def == null)
            {
                error = "找不到轻量 WorldObjectDef（直接继承 WorldObject 的世界对象类型）";
                return null;
            }
            try
            {
                WorldObject obj = WorldObjectMaker.MakeWorldObject(def);
                obj.Tile = new PlanetTile(tileId, layer);
                Find.WorldObjects.Add(obj);
                return obj;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        private static void RemoveTestObject(WorldObject? obj)
        {
            if (obj == null)
            {
                return;
            }
            try
            {
                if (Find.WorldObjects.Contains(obj))
                {
                    Find.WorldObjects.Remove(obj);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(Tag + "清理测试对象失败：" + ex.Message);
            }
        }

        private static string NeighborList(PlanetLayer layer, int tileId)
        {
            List<PlanetTile> buffer = new List<PlanetTile>();
            layer.GetTileNeighbors(new PlanetTile(tileId, layer), buffer);
            return JoinNeighbors(buffer);
        }

        private static int CountUnchanged(TileIdRemap remap, int oldCount)
        {
            int unchanged = 0;
            for (int old = 0; old < oldCount; old++)
            {
                if (remap.MapOld(old) == old)
                {
                    unchanged++;
                }
            }
            return unchanged;
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·删除1格·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DeleteOneTile()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "删除1格：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerSnapshot snapshot;
            try
            {
                snapshot = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "删除1格 捕获失败：" + ex);
                return;
            }
            int oldCount = snapshot.CellCount;
            if (oldCount < 2)
            {
                Log.Warning(Tag + "删除1格：层太小（" + oldCount + " 格）");
                return;
            }
            int target = PickCleanCellId(snapshot, layer, oldCount / 3);
            if (target == oldCount - 1)
            {
                target = PickCleanCellId(snapshot, layer, oldCount / 3 + 1);
            }
            if (target < 0 || target == oldCount - 1)
            {
                Log.Warning(Tag + "删除1格：找不到非末格的干净格（无对象/地标/feature）");
                return;
            }
            int lastId = oldCount - 1;
            PlanetTileBatch batch = new PlanetTileBatch(snapshot.State, 1.0);
            batch.RemoveTile(batch.HandleFor(target));
            PlanetTileEditResult result;
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                result = PlanetLayerEditService.Apply(layer, batch);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "删除1格 抛异常：" + ex);
                return;
            }
            watch.Stop();
            LogResult("删除1格·最小SurfaceLayer", layer, result, watch.Elapsed.TotalMilliseconds);
            if (!result.Success || result.Remap == null)
            {
                return;
            }
            TileIdRemap remap = result.Remap;
            int movedNew = remap.MapOld(lastId);
            Log.Message(Tag + "删除1格·remap 旧格数=" + oldCount.ToString(CultureInfo.InvariantCulture)
                + " 新格数=" + remap.NewCount.ToString(CultureInfo.InvariantCulture)
                + " 删=" + target.ToString(CultureInfo.InvariantCulture)
                + " 末格" + lastId.ToString(CultureInfo.InvariantCulture) + "→" + movedNew.ToString(CultureInfo.InvariantCulture)
                + " 未动=" + CountUnchanged(remap, oldCount).ToString(CultureInfo.InvariantCulture));
            List<Tile> tiles = PlanetLayerSnapshot.ReadTileList(layer);
            string movedTile = movedNew >= 0 && movedNew < tiles.Count
                ? (tiles[movedNew].tile.tileId.ToString(CultureInfo.InvariantCulture) + " 指向本层=" + ReferenceEquals(tiles[movedNew].tile.Layer, layer))
                : "?";
            Log.Message(Tag + "删除1格·验收 TilesCount=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                + " tiles=" + tiles.Count.ToString(CultureInfo.InvariantCulture)
                + " 搬入格#" + movedNew.ToString(CultureInfo.InvariantCulture) + ".tile.tileId=" + movedTile
                + " 搬入格邻居=[" + NeighborList(layer, movedNew) + "]"
                + " 层状 " + DescribeLayer(layer));
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·删格带对象·拒绝", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DeleteWithObjectRefused()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "删格带对象·拒绝：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerSnapshot snapshot;
            try
            {
                snapshot = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "删格带对象·拒绝 捕获失败：" + ex);
                return;
            }
            int oldCount = snapshot.CellCount;
            int target = PickCleanCellId(snapshot, layer, oldCount / 2);
            if (target < 0)
            {
                Log.Warning(Tag + "删格带对象·拒绝：找不到干净格");
                return;
            }
            string error;
            WorldObject? obj = PlaceTestObject(layer, target, out error);
            if (obj == null)
            {
                Log.Warning(Tag + "删格带对象·拒绝：放测试对象失败：" + error);
                return;
            }
            try
            {
                PlanetTileBatch batch = new PlanetTileBatch(snapshot.State, 1.0);
                batch.RemoveTile(batch.HandleFor(target));
                PlanetTileEditResult result = PlanetLayerEditService.Apply(layer, batch);
                string afterHash = PlanetLayerSnapshot.ReadState(layer).StateHash();
                bool objSame = obj.Tile.tileId == target && ReferenceEquals(obj.Tile.Layer, layer);
                Log.Message(Tag + "删格带对象·拒绝 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                    + " 测试对象=" + obj.GetType().Name + "#" + obj.ID.ToString(CultureInfo.InvariantCulture) + " 于格#" + target.ToString(CultureInfo.InvariantCulture)
                    + " → 结果=" + (result.Success ? "成功(意外！)" : "失败(预期)") + " step=" + result.FinalStep
                    + " 层hash未变=" + (afterHash == snapshot.StateHash) + " TilesCount=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                    + " 对象Tile未变=" + objSame + " 问题数=" + result.Issues.Count.ToString(CultureInfo.InvariantCulture)
                    + " 问题=" + string.Join(" | ", result.Issues));
            }
            finally
            {
                RemoveTestObject(obj);
            }
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·删格带对象并MoveTo·成功", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DeleteWithObjectMoved()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "MoveTo 用例：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerSnapshot snapshot;
            try
            {
                snapshot = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "MoveTo 用例 捕获失败：" + ex);
                return;
            }
            int oldCount = snapshot.CellCount;
            int donor = PickCleanCellId(snapshot, layer, oldCount / 3);
            if (donor == oldCount - 1)
            {
                donor = PickCleanCellId(snapshot, layer, oldCount / 3 + 1);
            }
            int destination = PickCleanCellId(snapshot, layer, donor + 37);
            if (donor < 0 || donor == oldCount - 1 || destination < 0 || destination == donor)
            {
                Log.Warning(Tag + "MoveTo 用例：找不到两个干净格（donor=" + donor + " destination=" + destination + "）");
                return;
            }
            string error;
            WorldObject? obj = PlaceTestObject(layer, donor, out error);
            if (obj == null)
            {
                Log.Warning(Tag + "MoveTo 用例：放测试对象失败：" + error);
                return;
            }
            try
            {
                PlanetTileBatch batch = new PlanetTileBatch(snapshot.State, 1.0);
                batch.RemoveTile(batch.HandleFor(donor), new TileRemovalDisposition { MoveObjectsTo = batch.HandleFor(destination) });
                PlanetTileEditResult result = PlanetLayerEditService.Apply(layer, batch);
                if (!result.Success || result.Remap == null)
                {
                    LogResult("删格带对象并MoveTo", layer, result, 0.0);
                    return;
                }
                int expectedNew = result.Remap.MapOld(destination);
                bool movedOk = obj.Tile.tileId == expectedNew && ReferenceEquals(obj.Tile.Layer, layer);
                Log.Message(Tag + "MoveTo 用例 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                    + " 对象原在#" + donor.ToString(CultureInfo.InvariantCulture) + " 目标格#" + destination.ToString(CultureInfo.InvariantCulture)
                    + "(新#" + expectedNew.ToString(CultureInfo.InvariantCulture) + ")"
                    + " → 对象现Tile=" + obj.Tile.tileId.ToString(CultureInfo.InvariantCulture) + " 一致=" + movedOk
                    + " H0=" + result.H0 + " H1=" + result.H1 + " H5=" + result.H5
                    + " TilesCount=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                    + " 层状 " + DescribeLayer(layer));
            }
            finally
            {
                RemoveTestObject(obj);
            }
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·末格对象随搬·成功", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void LastCellObjectFollows()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "末格对象随搬：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerSnapshot snapshot;
            try
            {
                snapshot = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "末格对象随搬 捕获失败：" + ex);
                return;
            }
            int oldCount = snapshot.CellCount;
            int lastId = oldCount - 1;
            int donor = PickCleanCellId(snapshot, layer, oldCount / 3);
            if (donor == lastId)
            {
                donor = PickCleanCellId(snapshot, layer, oldCount / 3 + 1);
            }
            if (oldCount < 3 || donor < 0 || donor == lastId)
            {
                Log.Warning(Tag + "末格对象随搬：找不到合适的被删格");
                return;
            }
            string error;
            WorldObject? obj = PlaceTestObject(layer, lastId, out error);
            if (obj == null)
            {
                Log.Warning(Tag + "末格对象随搬：放测试对象失败：" + error);
                return;
            }
            try
            {
                PlanetTileBatch batch = new PlanetTileBatch(snapshot.State, 1.0);
                batch.RemoveTile(batch.HandleFor(donor));
                PlanetTileEditResult result = PlanetLayerEditService.Apply(layer, batch);
                if (!result.Success || result.Remap == null)
                {
                    LogResult("末格对象随搬", layer, result, 0.0);
                    return;
                }
                int expectedNew = result.Remap.MapOld(lastId);
                bool movedOk = obj.Tile.tileId == expectedNew && ReferenceEquals(obj.Tile.Layer, layer);
                Log.Message(Tag + "末格对象随搬 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                    + " 删#" + donor.ToString(CultureInfo.InvariantCulture) + " 末格#" + lastId.ToString(CultureInfo.InvariantCulture)
                    + "→新#" + expectedNew.ToString(CultureInfo.InvariantCulture)
                    + " → 对象现Tile=" + obj.Tile.tileId.ToString(CultureInfo.InvariantCulture) + " 一致=" + movedOk
                    + " H0=" + result.H0 + " H1=" + result.H1 + " H5=" + result.H5
                    + " TilesCount=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                    + " 层状 " + DescribeLayer(layer));
            }
            finally
            {
                RemoveTestObject(obj);
            }
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·故障注入·S4+末格对象", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FaultS4WithLastCellObject()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "S4+末格对象：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerSnapshot snapshot;
            try
            {
                snapshot = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "S4+末格对象 捕获失败：" + ex);
                return;
            }
            int oldCount = snapshot.CellCount;
            int lastId = oldCount - 1;
            int donor = PickCleanCellId(snapshot, layer, oldCount / 3);
            if (donor == lastId)
            {
                donor = PickCleanCellId(snapshot, layer, oldCount / 3 + 1);
            }
            if (oldCount < 3 || donor < 0 || donor == lastId)
            {
                Log.Warning(Tag + "S4+末格对象：找不到合适的被删格");
                return;
            }
            string error;
            WorldObject? obj = PlaceTestObject(layer, lastId, out error);
            if (obj == null)
            {
                Log.Warning(Tag + "S4+末格对象：放测试对象失败：" + error);
                return;
            }
            string beforeHash = snapshot.StateHash;
            try
            {
                PlanetTileBatch batch = new PlanetTileBatch(snapshot.State, 1.0);
                batch.RemoveTile(batch.HandleFor(donor));
                PlanetTileFaultInjection.Arm(PlanetTileFaultPoint.S4Refresh);
                PlanetTileEditResult result;
                try
                {
                    result = PlanetLayerEditService.Apply(layer, batch);
                }
                catch (Exception ex)
                {
                    PlanetTileFaultInjection.Clear();
                    Log.Error(Tag + "S4+末格对象 抛异常：" + ex);
                    return;
                }
                PlanetTileFaultInjection.Clear();
                string afterHash = PlanetLayerSnapshot.ReadState(layer).StateHash();
                bool objBack = obj.Tile.tileId == lastId && ReferenceEquals(obj.Tile.Layer, layer);
                Log.Message(Tag + "S4+末格对象 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                    + " 删#" + donor.ToString(CultureInfo.InvariantCulture) + " 对象在末格#" + lastId.ToString(CultureInfo.InvariantCulture)
                    + " → 结果=" + (result.Success ? "成功(意外！)" : "失败(预期)") + " step=" + result.FinalStep
                    + " 回滚后对象Tile回旧id=" + objBack + "(现" + obj.Tile.tileId.ToString(CultureInfo.InvariantCulture) + ")"
                    + " 层hash==H0=" + (afterHash == beforeHash) + " TilesCount=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                    + " 层状 " + DescribeLayer(layer));
            }
            finally
            {
                RemoveTestObject(obj);
            }
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·删1添1·批量原子", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DeleteOneAddOne()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "删1添1：找不到目标 SurfaceLayer");
                return;
            }
            PlanetLayerState state;
            try
            {
                state = PlanetLayerSnapshot.ReadState(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "删1添1 读层失败：" + ex);
                return;
            }
            int oldCount = state.CellCount;
            int donor = oldCount / 3;
            if (donor < 0 || donor >= oldCount - 1)
            {
                Log.Warning(Tag + "删1添1：层太小（" + oldCount + " 格）");
                return;
            }
            TileVec3[] target = state.CellVertices(donor);
            PlanetTileRef[] targetNeighbors = state.CellNeighbors(donor);
            if (target.Length < 3 || targetNeighbors.Length < 1)
            {
                Log.Warning(Tag + "删1添1：被删格 #" + donor + " 没有可用共享边");
                return;
            }
            int neighborId = targetNeighbors[0].TileId;
            TileVec3 a = target[0];
            TileVec3 b = target[1];
            TileVec3[] neighborVerts = state.CellVertices(neighborId);
            int edgeIndex = -1;
            for (int i = 0; i < neighborVerts.Length; i++)
            {
                TileVec3 p = neighborVerts[i];
                TileVec3 q = neighborVerts[(i + 1) % neighborVerts.Length];
                if ((SamePoint(p, a) && SamePoint(q, b)) || (SamePoint(p, b) && SamePoint(q, a)))
                {
                    edgeIndex = i;
                    break;
                }
            }
            if (edgeIndex < 0)
            {
                Log.Warning(Tag + "删1添1：邻格 #" + neighborId + " 里找不到与 #" + donor + " 共享的边");
                return;
            }
            TileVec3 p0 = neighborVerts[edgeIndex];
            TileVec3 q0 = neighborVerts[(edgeIndex + 1) % neighborVerts.Length];
            TileVec3 center = CenterOf(target);
            TileVec3 mid = Midpoint(a, b);
            TileVec3 t = new TileVec3((center.X - mid.X) * 0.6f, (center.Y - mid.Y) * 0.6f, (center.Z - mid.Z) * 0.6f);
            TileVec3 c1 = new TileVec3(q0.X + t.X, q0.Y + t.Y, q0.Z + t.Z);
            TileVec3 d1 = new TileVec3(p0.X + t.X, p0.Y + t.Y, p0.Z + t.Z);
            PlanetTileBatch batch = new PlanetTileBatch(state, 1.0);
            batch.RemoveTile(batch.HandleFor(donor));
            TileHandle added = batch.AddTile(new TileShape(new[] { p0, q0, c1, d1 }), CopyInit(state.Cells[donor]));
            PlanetTileEditResult result;
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                result = PlanetLayerEditService.Apply(layer, batch);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "删1添1 抛异常：" + ex);
                return;
            }
            watch.Stop();
            LogResult("删1添1·批量原子", layer, result, watch.Elapsed.TotalMilliseconds);
            if (!result.Success || result.Remap == null)
            {
                return;
            }
            int addedNew = -1;
            result.Remap.TryMapAdded(added, out addedNew);
            int neighborNew = result.Remap.MapOld(neighborId);
            Log.Message(Tag + "删1添1·验收 旧=" + oldCount.ToString(CultureInfo.InvariantCulture)
                + " 新=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                + " 删=" + donor.ToString(CultureInfo.InvariantCulture) + "(→" + result.Remap.MapOld(donor).ToString(CultureInfo.InvariantCulture) + ")"
                + " 末格→" + result.Remap.MapOld(oldCount - 1).ToString(CultureInfo.InvariantCulture)
                + " 新增#" + addedNew.ToString(CultureInfo.InvariantCulture) + " 邻居=[" + NeighborList(layer, addedNew) + "]"
                + " 贴边邻格#" + neighborNew.ToString(CultureInfo.InvariantCulture) + " 邻居=[" + NeighborList(layer, neighborNew) + "]"
                + " 层状 " + DescribeLayer(layer));
        }

        // ── 假迁移器 / 假参与者（证明扩展点链路；测试专用，注册在 finally 里撤销）──

        private sealed class FakeMigrator : ITileReferenceMigrator
        {
            public static bool RaiseIssue;
            public int Validated;
            public int Migrated;
            public int RolledBack;
            public int Undone;
            public string Id => "test.fake-migrator";

            public void ValidateReferences(PlanetTileEditReferenceContext context, List<string> issues)
            {
                Validated++;
                if (RaiseIssue)
                {
                    issues.Add("假迁移器：测试用预检拒绝（" + context.OldCount + "→" + context.NewCount + "）");
                }
            }

            public void MigrateReferences(PlanetTileEditReferenceContext context, TileReferenceChangeLog log)
            {
                Migrated++;
                for (int old = 0; old < context.OldCount; old++)
                {
                    if (context.IsDeleted(old))
                    {
                        log.Add(Id, "假迁移：旧格#" + old + " 已删", () => { Undone++; });
                    }
                }
            }

            public void RollbackReferences(PlanetTileEditReferenceContext context, TileReferenceChangeLog log)
            {
                RolledBack++;
            }

            /// <summary>跑一次"删除 1 格（干净格）"的编辑来验证扩展点链路；注册与清理都在这里做。</summary>
            public static void Run(bool expectCommit, bool faultS4, bool raiseIssue = false)
            {
                PlanetTileEditExtensions.Reset();
                RaiseIssue = raiseIssue;
                FakeMigrator migrator = new FakeMigrator();
                FakeParticipant participant = new FakeParticipant();
                PlanetTileEditExtensions.Register(migrator);
                PlanetTileEditExtensions.Register(participant);
                try
                {
                    PlanetLayer? layer = SmallestSurfaceLayer();
                    if (layer == null)
                    {
                        Log.Warning(Tag + "假迁移器：找不到目标 SurfaceLayer");
                        return;
                    }
                    PlanetLayerSnapshot snapshot = PlanetLayerSnapshot.Capture(layer);
                    int oldCount = snapshot.CellCount;
                    int lastId = oldCount - 1;
                    int donor = PickCleanCellId(snapshot, layer, oldCount / 3);
                    if (donor == lastId)
                    {
                        donor = PickCleanCellId(snapshot, layer, oldCount / 3 + 1);
                    }
                    if (oldCount < 3 || donor < 0 || donor == lastId)
                    {
                        Log.Warning(Tag + "假迁移器：找不到合适的被删格");
                        return;
                    }
                    PlanetTileBatch batch = new PlanetTileBatch(snapshot.State, 1.0);
                    batch.RemoveTile(batch.HandleFor(donor));
                    if (faultS4)
                    {
                        PlanetTileFaultInjection.Arm(PlanetTileFaultPoint.S4Refresh);
                    }
                    PlanetTileEditResult result;
                    try
                    {
                        result = PlanetLayerEditService.Apply(layer, batch);
                    }
                    catch (Exception ex)
                    {
                        PlanetTileFaultInjection.Clear();
                        Log.Error(Tag + "假迁移器 抛异常：" + ex);
                        return;
                    }
                    PlanetTileFaultInjection.Clear();
                    string afterHash = PlanetLayerSnapshot.ReadState(layer).StateHash();
                    string label = raiseIssue ? "预检拒绝" : (expectCommit ? "删除成功" : "S4故障回滚");
                    Log.Message(Tag + "假迁移器·" + label + " layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                        + " 删#" + donor.ToString(CultureInfo.InvariantCulture)
                        + " → 结果=" + (result.Success ? "成功" : "失败") + " step=" + result.FinalStep
                        + " validate=" + migrator.Validated.ToString(CultureInfo.InvariantCulture)
                        + " migrate=" + migrator.Migrated.ToString(CultureInfo.InvariantCulture)
                        + " undone=" + migrator.Undone.ToString(CultureInfo.InvariantCulture)
                        + " migratorRollback=" + migrator.RolledBack.ToString(CultureInfo.InvariantCulture)
                        + " participantCommit=" + participant.Committed.ToString(CultureInfo.InvariantCulture)
                        + " participantRollback=" + participant.RolledBack.ToString(CultureInfo.InvariantCulture)
                        + " H0=" + result.H0 + " H1=" + result.H1 + " H5=" + result.H5
                        + " 层hash=" + afterHash + " ==H0:" + (afterHash == snapshot.StateHash)
                        + " TilesCount=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                        + " 问题数=" + result.Issues.Count.ToString(CultureInfo.InvariantCulture));
                }
                finally
                {
                    RaiseIssue = false;
                    PlanetTileEditExtensions.Reset();
                }
            }
        }

        private sealed class FakeParticipant : IPlanetTileEditParticipant
        {
            public int Committed;
            public int RolledBack;

            public void OnAfterCommit(PlanetTileEditReferenceContext context) => Committed++;

            public void OnAfterRollback(PlanetTileEditReferenceContext context) => RolledBack++;
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·假迁移器+参与者·删除成功", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FakeMigratorCommit()
        {
            FakeMigrator.Run(true, false);
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·假迁移器·S4故障回滚", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FakeMigratorRollback()
        {
            FakeMigrator.Run(false, true);
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4a·假迁移器·预检拒绝", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void FakeMigratorPrecheckRefuse()
        {
            FakeMigrator.Run(false, false, raiseIssue: true);
        }

        // ════════════════ P4b：持久化 / 读档重放 / 读档后再编辑（沙盒用）════════════════

        private static string NeighborDigest(PlanetLayer layer)
        {
            ulong hash = 14695981039346656037UL;
            List<PlanetTile> buffer = new List<PlanetTile>();
            int count = layer.TilesCount;
            for (int i = 0; i < count; i++)
            {
                buffer.Clear();
                layer.GetTileNeighbors(new PlanetTile(i, layer), buffer);
                DigestInt(ref hash, i);
                DigestInt(ref hash, buffer.Count);
                for (int k = 0; k < buffer.Count; k++)
                {
                    DigestInt(ref hash, buffer[k].tileId);
                }
            }
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }

        private static void DigestInt(ref ulong hash, int value)
        {
            uint u = unchecked((uint)value);
            for (int b = 0; b < 4; b++)
            {
                hash ^= (byte)(u >> (8 * b));
                hash *= 1099511628211UL;
            }
        }

        private static void LogP4bDigest(string label, PlanetLayer layer)
        {
            StringBuilder sb = new StringBuilder(Tag + label + " layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture) + " ");
            try
            {
                PlanetLayerState state = PlanetLayerSnapshot.ReadState(layer);
                float avg = (float)PlanetLayerReflection.AverageTileSizeField.GetValue(layer);
                sb.Append("StateHash=").Append(state.StateHash())
                  .Append(" GeometryHash=").Append(state.GeometryHash())
                  .Append(" avgBits=").Append(BitConverter.SingleToInt32Bits(avg).ToString("X8", CultureInfo.InvariantCulture))
                  .Append(" 邻居摘要=").Append(NeighborDigest(layer))
                  .Append(" 已编辑=").Append(PlanetLayerTilesPersistence.IsEdited(layer) ? "是" : "否")
                  .Append(" 日志步数=").Append(PlanetLayerTilesPersistence.StepCount(layer).ToString(CultureInfo.InvariantCulture))
                  .Append(" 基线格数=").Append(PlanetLayerTilesPersistence.BaseCountOf(layer).ToString(CultureInfo.InvariantCulture))
                  .Append(' ');
            }
            catch (Exception ex)
            {
                sb.Append("读状态失败=").Append(ex.GetType().Name).Append(':').Append(ex.Message).Append(' ');
            }
            sb.Append(DescribeLayer(layer));
            int n = layer.TilesCount;
            sb.Append(" 样本#0=[").Append(n > 0 ? NeighborList(layer, 0) : string.Empty)
              .Append("] #1=[").Append(n > 1 ? NeighborList(layer, 1) : string.Empty)
              .Append("] #").Append((n - 1).ToString(CultureInfo.InvariantCulture)).Append("=[").Append(n > 0 ? NeighborList(layer, n - 1) : string.Empty).Append(']');
            List<WorldObject> objects = Find.WorldObjects.AllWorldObjectsOnLayer(layer);
            sb.Append(" 本层对象=").Append(objects.Count.ToString(CultureInfo.InvariantCulture)).Append('[');
            for (int i = 0; i < objects.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }
                WorldObject obj = objects[i];
                if (obj == null)
                {
                    sb.Append("null");
                    continue;
                }
                sb.Append(obj.GetType().Name).Append('#').Append(obj.ID.ToString(CultureInfo.InvariantCulture)).Append('@').Append(obj.Tile.tileId.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(']');
            Log.Message(sb.ToString());
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4b·核对层·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void P4bCheckLayer()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "P4b·核对：找不到目标 SurfaceLayer");
                return;
            }
            LogP4bDigest("P4b·核对", layer);
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4b·核对全部SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void P4bCheckAllLayers()
        {
            if (Find.WorldGrid == null)
            {
                return;
            }
            foreach (KeyValuePair<int, PlanetLayer> pair in Find.WorldGrid.PlanetLayers)
            {
                PlanetLayer layer = pair.Value;
                if (layer is SurfaceLayer && layer.Tiles.Count > 0)
                {
                    LogP4bDigest("P4b·核对", layer);
                }
            }
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4b·跨多次Apply编辑·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void P4bEditSequence()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "P4b·编辑序列：找不到目标 SurfaceLayer");
                return;
            }
            LogP4bDigest("P4b·初始", layer);
            ReshapeOneTile();  // E1 改形（反向绕序；格数不变）
            AddOneTile();      // E2 追加 1 格（删 1 格 + 贴 2 块四边形；净 +1）
            DeleteOneTile();   // E3 删除 1 个干净格（交换删除；-1）
            // E4 末格带测试对象：删另一个干净格 → 对象随末格搬到新 id（-1）；对象保留供存读档核对
            PlanetLayerSnapshot snap;
            try
            {
                snap = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "P4b·E4 捕获失败：" + ex);
                LogP4bDigest("P4b·编辑后", layer);
                return;
            }
            int oldCount = snap.CellCount;
            int lastId = oldCount - 1;
            int donor = PickCleanCellId(snap, layer, oldCount / 3);
            if (donor == lastId)
            {
                donor = PickCleanCellId(snap, layer, oldCount / 3 + 1);
            }
            if (oldCount < 3 || donor < 0 || donor == lastId)
            {
                Log.Warning(Tag + "P4b·E4：找不到合适的被删格（干净且非末格）");
                LogP4bDigest("P4b·编辑后", layer);
                return;
            }
            string error;
            WorldObject? obj = PlaceTestObject(layer, lastId, out error);
            if (obj == null)
            {
                Log.Warning(Tag + "P4b·E4：放测试对象失败：" + error);
                LogP4bDigest("P4b·编辑后", layer);
                return;
            }
            PlanetTileBatch batch = new PlanetTileBatch(snap.State, 1.0);
            batch.RemoveTile(batch.HandleFor(donor));
            PlanetTileEditResult result;
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                result = PlanetLayerEditService.Apply(layer, batch);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "P4b·E4 抛异常：" + ex);
                RemoveTestObject(obj);
                LogP4bDigest("P4b·编辑后", layer);
                return;
            }
            watch.Stop();
            LogResult("P4b·E4末格对象随搬", layer, result, watch.Elapsed.TotalMilliseconds);
            if (!result.Success || result.Remap == null)
            {
                RemoveTestObject(obj);
                LogP4bDigest("P4b·编辑后", layer);
                return;
            }
            int expectedNew = result.Remap.MapOld(lastId);
            Log.Message(Tag + "P4b·E4验收 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                + " 删#" + donor.ToString(CultureInfo.InvariantCulture) + " 末格#" + lastId.ToString(CultureInfo.InvariantCulture)
                + "→新#" + expectedNew.ToString(CultureInfo.InvariantCulture)
                + " 对象=" + obj.GetType().Name + "#" + obj.ID.ToString(CultureInfo.InvariantCulture)
                + " 现Tile=" + obj.Tile.tileId.ToString(CultureInfo.InvariantCulture)
                + " 一致=" + (obj.Tile.tileId == expectedNew) + "（对象保留，供存读档核对）");
            LogP4bDigest("P4b·编辑后", layer);
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4b·再编辑一次·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void P4bEditAgain()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "P4b·再编辑：找不到目标 SurfaceLayer");
                return;
            }
            LogP4bDigest("P4b·再编辑前", layer);
            DeleteOneTile();
            LogP4bDigest("P4b·再编辑后", layer);
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4b·失败不计入日志·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void P4bFailedEditDoesNotLog()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                Log.Warning(Tag + "P4b·失败不计入日志：找不到目标 SurfaceLayer");
                return;
            }
            int stepsBefore = PlanetLayerTilesPersistence.StepCount(layer);
            string hashBefore = PlanetLayerSnapshot.ReadState(layer).StateHash();
            // ① PRE 拒绝：被删格上放测试对象
            PlanetLayerSnapshot snap;
            try
            {
                snap = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "P4b·失败用例 捕获失败：" + ex);
                return;
            }
            int target = PickCleanCellId(snap, layer, snap.CellCount / 2);
            string error = string.Empty;
            WorldObject? obj = target >= 0 ? PlaceTestObject(layer, target, out error) : null;
            if (obj != null)
            {
                try
                {
                    PlanetTileBatch batch = new PlanetTileBatch(snap.State, 1.0);
                    batch.RemoveTile(batch.HandleFor(target));
                    PlanetTileEditResult r = PlanetLayerEditService.Apply(layer, batch);
                    Log.Message(Tag + "P4b·PRE拒绝后 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                        + " 结果=" + (r.Success ? "成功(意外！)" : "失败(预期)") + " step=" + r.FinalStep
                        + " 日志步数=" + PlanetLayerTilesPersistence.StepCount(layer).ToString(CultureInfo.InvariantCulture)
                        + "(前=" + stepsBefore.ToString(CultureInfo.InvariantCulture) + ")"
                        + " 层hash==前=" + (PlanetLayerSnapshot.ReadState(layer).StateHash() == hashBefore));
                }
                finally
                {
                    RemoveTestObject(obj);
                }
            }
            else
            {
                Log.Warning(Tag + "P4b·失败用例：放测试对象失败：" + error);
            }
            // ② 故障注入 S4：已迁移后失败 → 回滚，日志不追加
            PlanetLayerSnapshot snap2;
            try
            {
                snap2 = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                Log.Error(Tag + "P4b·故障用例 捕获失败：" + ex);
                return;
            }
            int target2 = PickCleanCellId(snap2, layer, snap2.CellCount / 3);
            if (target2 >= 0)
            {
                PlanetTileBatch batch2 = new PlanetTileBatch(snap2.State, 1.0);
                batch2.RemoveTile(batch2.HandleFor(target2));
                PlanetTileFaultInjection.Arm(PlanetTileFaultPoint.S4Refresh);
                PlanetTileEditResult r2;
                try
                {
                    r2 = PlanetLayerEditService.Apply(layer, batch2);
                }
                catch (Exception ex)
                {
                    PlanetTileFaultInjection.Clear();
                    Log.Error(Tag + "P4b·故障用例 抛异常：" + ex);
                    return;
                }
                PlanetTileFaultInjection.Clear();
                Log.Message(Tag + "P4b·S4故障回滚后 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                    + " 结果=" + (r2.Success ? "成功(意外！)" : "失败(预期)") + " step=" + r2.FinalStep
                    + " 日志步数=" + PlanetLayerTilesPersistence.StepCount(layer).ToString(CultureInfo.InvariantCulture)
                    + "(前=" + stepsBefore.ToString(CultureInfo.InvariantCulture) + ")"
                    + " 层hash==前=" + (PlanetLayerSnapshot.ReadState(layer).StateHash() == hashBefore)
                    + " " + DescribeLayer(layer));
            }
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4b·清理测试对象·最小SurfaceLayer", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void P4bRemoveTestObjects()
        {
            PlanetLayer? layer = SmallestSurfaceLayer();
            if (layer == null)
            {
                return;
            }
            WorldObjectDef? def = PickTestObjectDef();
            if (def == null)
            {
                return;
            }
            List<WorldObject> objects = Find.WorldObjects.AllWorldObjectsOnLayer(layer);
            List<WorldObject> toRemove = new List<WorldObject>();
            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i] != null && ReferenceEquals(objects[i].def, def))
                {
                    toRemove.Add(objects[i]);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                RemoveTestObject(toRemove[i]);
            }
            Log.Message(Tag + "P4b·清理测试对象 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture) + " 移除=" + toRemove.Count.ToString(CultureInfo.InvariantCulture));
        }

        [LudeonTK.DebugAction("PFL", "瓦片 P4b·往返镜像自检·全部层", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void P4bRoundTripMirrorSelfCheck()
        {
            if (Find.WorldGrid == null)
            {
                return;
            }
            foreach (KeyValuePair<int, PlanetLayer> pair in Find.WorldGrid.PlanetLayers)
            {
                PlanetLayer layer = pair.Value;
                if (!(layer is SurfaceLayer) || layer.Tiles.Count == 0)
                {
                    continue;
                }
                try
                {
                    PlanetLayerState live = PlanetLayerSnapshot.ReadState(layer);
                    PlanetLayerState predicted = PlanetTileRoundTrip.PredictReloadedState(live);
                    PlanetLayerState predicted2 = PlanetTileRoundTrip.PredictReloadedState(predicted);
                    Log.Message(Tag + "P4b·往返镜像 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                        + " type=" + layer.GetType().Name + " TilesCount=" + live.CellCount.ToString(CultureInfo.InvariantCulture)
                        + " actualState=" + live.StateHash() + " predictedState=" + predicted.StateHash()
                        + " 一致=" + (live.StateHash() == predicted.StateHash())
                        + " geom一致=" + (live.GeometryHash() == predicted.GeometryHash())
                        + " predicted不动点=" + (predicted.StateHash() == predicted2.StateHash())
                        + " 已编辑=" + (PlanetLayerTilesPersistence.IsEdited(layer) ? "是" : "否"));
                }
                catch (Exception ex)
                {
                    Log.Warning(Tag + "P4b·往返镜像 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture) + " 失败：" + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
    }
}
