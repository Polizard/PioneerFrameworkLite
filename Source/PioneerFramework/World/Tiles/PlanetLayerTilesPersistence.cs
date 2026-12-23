// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：52d4137
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Tiles
{
    /// <summary>一层在当前世界里的编辑日志（内存态；随 <c>pflLayerTiles</c> 存盘，读档重放成功后重建）。</summary>
    internal sealed class PlanetLayerTilesRecord
    {
        public int BaseCount;
        public int FinalCount;
        public string GeometryHash = string.Empty;
        public string StateHash = string.Empty;
        public int AverageTileSizeBits;
        public List<PlanetTileEditStep> Steps = new List<PlanetTileEditStep>();
    }

    /// <summary>
    /// 瓦片编辑的持久化（P4b）：保存时对**已编辑**的层在层节点末尾追加一个字符串字段 <c>pflLayerTiles</c>
    /// （内容 = 相对原版基线几何的编辑日志 + 两枚指纹，schema 见 <see cref="PlanetTileEditLogCodec"/>）；
    /// 未编辑的层一个字段都不写（原版 XML 保持原样）；旧档没有该字段 → 完全走原版。
    ///
    /// 读档流程（挂点见 <see cref="PlanetLayerEditHooks"/>）：
    /// <list type="number">
    /// <item><c>ExposeData</c> 前缀（LoadingVars 最先，此刻 def/layerId 尚不可用）：按名读 <c>pflLayerTiles</c> → 解析 →
    /// 以 **PlanetLayer 实例**为键挂在 pending 上；没有该字段 → 什么都不做。</item>
    /// <item>原版 <c>ExposeData</c>：读 def/layerId/radius/… → <c>InitializeLayer()</c> 建原版基线。</item>
    /// <item><c>ExposeBody</c> 前缀（原版读 tileBiome 与 SurfaceLayer 16 数组之前）：有 pending →
    /// 从层四数组读基线几何（占位逐格）→ <see cref="PlanetTileEditLog.Replay"/> 在基线上重放 → 核对
    /// baseCount/finalCount/GeometryHash/averageTileSize 位模式 → 直接装进层
    /// （<see cref="PlanetLayerWriter.InstallReplayGeometry"/>：换几何四数组+avg、按最终 TilesCount 新建 finder/pather/filler、
    /// 释放基线旧数组与旧 finder/pather；不动 tiles 列表 → 原版 RawDataToTiles 按最终 TilesCount 造 tiles）。</item>
    /// <item>原版 ExposeBody 读最终长度的逐格数组；RawDataToTiles 生成最终 tiles。</item>
    /// <item><c>ExposeData</c> 后缀（LoadingVars，tiles 已就绪）：读真实层状态（feature 取原版 tileFeature 原始字节，
    /// 因 tile.feature 要到 PostLoadInit 才由 WorldFeatures 回填）→ 重算 GeometryHash 与 StateHash 与存档值比对；
    /// 不符 → <c>Diagnostics.Error("瓦片编辑", …)</c>（红字 [PFL-ERROR]）+ 抛 DiagnosticException 拒绝该存档（不静默）；
    /// 相符 → 该层登记为"已编辑"并持有日志（读档后可继续 Apply 追加步骤、再存盘累积）。</item>
    /// </list>
    /// 之后 <c>World.FinalizeInit</c> 后置：清理旧世界残留、核对 WorldPathGrid/WorldReachability 该层数组长度 == 最终格数
    /// （不是则按最终长度重建并重算——安全网）；以及清空扩展点注册表。
    /// </summary>
    internal static class PlanetLayerTilesPersistence
    {
        internal const string FieldName = "pflLayerTiles";
        private const string LogPrefix = "[lmilk] 瓦片编辑 ";
        private const string Subsystem = PlanetLayerEditService.Subsystem;

        /// <summary>已编辑层 → 编辑日志（当前世界的层实例为键）。</summary>
        private static readonly Dictionary<PlanetLayer, PlanetLayerTilesRecord> records = new Dictionary<PlanetLayer, PlanetLayerTilesRecord>();

        /// <summary>读档中：ExposeData 前缀解析出的日志，等 ExposeBody 前缀重放。</summary>
        private static readonly Dictionary<PlanetLayer, PlanetLayerTilesLog> pending = new Dictionary<PlanetLayer, PlanetLayerTilesLog>();

        /// <summary>读档中：pflLayerTiles 解析失败的原因（等 ExposeBody 前缀响亮拒绝）。</summary>
        private static readonly Dictionary<PlanetLayer, string> pendingErrors = new Dictionary<PlanetLayer, string>();

        /// <summary>读档中：已重放安装、等 ExposeData 后缀做几何/状态指纹终检。</summary>
        private static readonly Dictionary<PlanetLayer, PlanetLayerTilesLog> replayed = new Dictionary<PlanetLayer, PlanetLayerTilesLog>();

        internal static bool IsEdited(PlanetLayer layer) => records.ContainsKey(layer);

        internal static int StepCount(PlanetLayer layer)
            => layer != null && records.TryGetValue(layer, out PlanetLayerTilesRecord? record) ? record.Steps.Count : 0;

        internal static int BaseCountOf(PlanetLayer layer)
            => layer != null && records.TryGetValue(layer, out PlanetLayerTilesRecord? record) ? record.BaseCount : -1;

        // ── 提交成功时追加日志（EditService 在 H5 通过之后、释放旧对象之前调用；抛异常 ⇒ 由调用方回滚）──

        internal static void RecordCommit(PlanetLayer layer, PlanetTileEditStep? step, int sourceCount, int finalCount,
            string geometryHash, string stateHash, float averageTileSize)
        {
            if (step == null)
            {
                return; // 纯数据改动（UpdateTile）不改几何/邻接：不记日志，原版数组自行保存逐格数据
            }
            if (!records.TryGetValue(layer, out PlanetLayerTilesRecord? record))
            {
                record = new PlanetLayerTilesRecord { BaseCount = sourceCount };
                records[layer] = record;
            }
            else if (record.FinalCount != sourceCount)
            {
                throw new InvalidOperationException("编辑日志的最终格数 " + record.FinalCount.ToString(CultureInfo.InvariantCulture)
                    + " 与本次批次的源格数 " + sourceCount.ToString(CultureInfo.InvariantCulture) + " 不一致（日志与层脱节）");
            }
            record.Steps.Add(step);
            record.FinalCount = finalCount;
            record.GeometryHash = geometryHash;
            record.StateHash = stateHash;
            record.AverageTileSizeBits = BitConverter.SingleToInt32Bits(averageTileSize);
        }

        // ── 保存：仅已编辑层 ──

        /// <summary>
        /// 生成要追加到层节点末尾的 <c>pflLayerTiles</c> 值；未编辑层返回空串（调用方不写任何字段）。
        /// 已编辑层：读当前真实层 → 核对格数/几何指纹与日志一致（不一致 → Diagnostics.Error 响亮失败、拒绝写出）→
        /// 用 <see cref="PlanetTileRoundTrip.PredictReloadedState"/> 预测读档后状态算 StateHash（抵消原版逐格量化）→ 编码。
        /// </summary>
        internal static string BuildPayloadForSaving(PlanetLayer layer)
        {
            if (layer == null || !records.TryGetValue(layer, out PlanetLayerTilesRecord? record))
            {
                return string.Empty;
            }
            PlanetLayerState live = PlanetLayerSnapshot.ReadState(layer);
            if (live.CellCount != record.FinalCount)
            {
                Diagnostics.Error(Subsystem, "SaveCountMismatch", new[]
                {
                    "保存 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture) + "：层当前格数=" + live.CellCount.ToString(CultureInfo.InvariantCulture)
                    + " 与编辑日志最终格数=" + record.FinalCount.ToString(CultureInfo.InvariantCulture) + " 不一致（层被外部改过？）→ 拒绝写出 " + FieldName,
                });
            }
            string geometryHash = live.GeometryHash();
            if (geometryHash != record.GeometryHash)
            {
                Diagnostics.Error(Subsystem, "SaveStateDrift", new[]
                {
                    "保存 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture) + "：层当前几何指纹=" + geometryHash
                    + " ≠ 编辑日志记录的 " + record.GeometryHash + " → 拒绝写出 " + FieldName,
                });
            }
            PlanetLayerState predicted = PlanetTileRoundTrip.PredictReloadedState(live);
            PlanetLayerTilesLog log = new PlanetLayerTilesLog
            {
                Version = PlanetLayerTilesLog.CurrentVersion,
                BaseCount = record.BaseCount,
                FinalCount = live.CellCount,
                GeometryHash = geometryHash,
                StateHash = predicted.StateHash(),
                AverageTileSizeBits = BitConverter.SingleToInt32Bits(live.AverageTileSize),
                Steps = record.Steps,
            };
            string payload = PlanetTileEditLogCodec.Encode(log);
            Log.Message(LogPrefix + "保存 layer=#" + layer.LayerID.ToString(CultureInfo.InvariantCulture)
                + " 步数=" + record.Steps.Count.ToString(CultureInfo.InvariantCulture)
                + " 格数=" + record.BaseCount.ToString(CultureInfo.InvariantCulture) + "→" + live.CellCount.ToString(CultureInfo.InvariantCulture)
                + " geom=" + geometryHash + " state=" + log.StateHash
                + " 长度=" + payload.Length.ToString(CultureInfo.InvariantCulture));
            return payload;
        }

        // ── 读档：ExposeData 前缀（LoadingVars 最先）──

        internal static void OnExposeDataPrefix(PlanetLayer layer, string payload)
        {
            pending.Remove(layer);
            pendingErrors.Remove(layer);
            replayed.Remove(layer);
            // P-3：读档（LoadingVars）先清掉该层可能残留的 tag 侧表（换世界/同对象重载）；
            // 有 pflLayerTiles → ExposeBody 前缀重放后由 InstallReplayGeometry 重新写入；无 → 该层全部默认 tag、零字段。
            PlanetLayerTagStore.Remove(layer);
            if (string.IsNullOrEmpty(payload))
            {
                return; // 旧档 / 未编辑层：什么都不做
            }
            if (PlanetTileEditLogCodec.TryDecode(payload, out PlanetLayerTilesLog? log, out List<string> errors) && log != null)
            {
                pending[layer] = log;
            }
            else
            {
                pendingErrors[layer] = string.Join(" | ", errors);
            }
        }

        // ── 读档：ExposeBody 前缀（基线已建、逐格数组尚未读）──

        internal static void OnExposeBodyPrefix(PlanetLayer layer)
        {
            if (pendingErrors.TryGetValue(layer, out string? parseError))
            {
                pendingErrors.Remove(layer);
                pending.Remove(layer);
                PlanetLayerTagStore.Remove(layer);
                Reject(layer, "CorruptLog", new List<string>
                {
                    "layer=#" + SafeLayerId(layer) + " 的 " + FieldName + " 解析失败：" + parseError,
                });
            }
            if (!pending.TryGetValue(layer, out PlanetLayerTilesLog? log))
            {
                return;
            }
            pending.Remove(layer);
            if (!(layer is SurfaceLayer))
            {
                PlanetLayerTagStore.Remove(layer);
                Reject(layer, "CorruptLog", new List<string>
                {
                    "layer=#" + SafeLayerId(layer) + " 类型 " + layer.GetType().FullName + " 不支持瓦片编辑日志（只支持 SurfaceLayer 及其子类）",
                });
            }
            PlanetLayerState baseline;
            try
            {
                baseline = PlanetLayerSnapshot.ReadGeometryState(layer);
            }
            catch (Exception ex)
            {
                PlanetLayerTagStore.Remove(layer);
                Reject(layer, "ReplayFailed", new List<string> { "layer=#" + SafeLayerId(layer) + " 读基线几何失败：" + Describe(ex) });
                return;
            }
            if (baseline.CellCount != log.BaseCount)
            {
                PlanetLayerTagStore.Remove(layer);
                Reject(layer, "HashMismatch", new List<string>
                {
                    "layer=#" + SafeLayerId(layer) + " 原版重建的基线格数=" + baseline.CellCount.ToString(CultureInfo.InvariantCulture)
                    + " ≠ 日志 baseCount=" + log.BaseCount.ToString(CultureInfo.InvariantCulture)
                    + "（基线几何变了：游戏版本/生成参数/存档被改）",
                });
                return;
            }
            PlanetLayerState? final;
            string replayError;
            try
            {
                final = PlanetTileEditLog.Replay(baseline, log.Steps, out replayError);
            }
            catch (Exception ex)
            {
                PlanetLayerTagStore.Remove(layer);
                Reject(layer, "ReplayFailed", new List<string> { "layer=#" + SafeLayerId(layer) + " 重放抛异常：" + Describe(ex) });
                return;
            }
            if (final == null)
            {
                PlanetLayerTagStore.Remove(layer);
                Reject(layer, "ReplayFailed", new List<string>
                {
                    "layer=#" + SafeLayerId(layer) + " 编辑日志重放失败（步数=" + log.Steps.Count.ToString(CultureInfo.InvariantCulture) + "）：" + replayError,
                });
                return;
            }
            List<string> issues = new List<string>();
            if (final.CellCount != log.FinalCount)
            {
                issues.Add("重放后格数=" + final.CellCount.ToString(CultureInfo.InvariantCulture) + " ≠ 日志 finalCount=" + log.FinalCount.ToString(CultureInfo.InvariantCulture));
            }
            string geometryHash = final.GeometryHash();
            if (geometryHash != log.GeometryHash)
            {
                issues.Add("GeometryHash 不符：重放重算=" + geometryHash + " 存档=" + log.GeometryHash);
            }
            int avgBits = BitConverter.SingleToInt32Bits(final.AverageTileSize);
            if (avgBits != log.AverageTileSizeBits)
            {
                issues.Add("averageTileSize 位模式不符：重放重算=" + avgBits.ToString("X8", CultureInfo.InvariantCulture)
                    + "（" + final.AverageTileSize.ToString("R", CultureInfo.InvariantCulture) + "）存档="
                    + log.AverageTileSizeBits.ToString("X8", CultureInfo.InvariantCulture));
            }
            if (issues.Count > 0)
            {
                PlanetLayerTagStore.Remove(layer);
                issues.Insert(0, "layer=#" + SafeLayerId(layer) + " 基线重放核对失败（baseCount=" + log.BaseCount.ToString(CultureInfo.InvariantCulture)
                    + " finalCount=" + log.FinalCount.ToString(CultureInfo.InvariantCulture) + " 步数=" + log.Steps.Count.ToString(CultureInfo.InvariantCulture) + "）");
                Reject(layer, "HashMismatch", issues);
                return;
            }
            try
            {
                PlanetLayerWriter.InstallReplayGeometry(layer, final);
            }
            catch (Exception ex)
            {
                PlanetLayerTagStore.Remove(layer);
                Reject(layer, "ReplayFailed", new List<string> { "layer=#" + SafeLayerId(layer) + " 安装重放几何失败：" + Describe(ex) });
                return;
            }
            replayed[layer] = log;
        }

        // ── 读档：ExposeData 后缀（LoadingVars；tiles 已由原版 RawDataToTiles 按最终格数造好）──

        internal static void OnExposeDataPostfix(PlanetLayer layer)
        {
            if (!replayed.TryGetValue(layer, out PlanetLayerTilesLog? log))
            {
                return;
            }
            replayed.Remove(layer);
            PlanetLayerState state;
            List<Tile> tiles;
            try
            {
                state = PlanetLayerSnapshot.ReadStateWithRawFeatures(layer);
                tiles = PlanetLayerSnapshot.ReadTileList(layer);
            }
            catch (Exception ex)
            {
                Reject(layer, "ReplayFailed", new List<string> { "layer=#" + SafeLayerId(layer) + " 读档后读回状态失败：" + Describe(ex) });
                return;
            }
            List<string> issues = new List<string>();
            if (tiles.Count != log.FinalCount || state.CellCount != log.FinalCount)
            {
                issues.Add("读档后格数不符：tiles=" + tiles.Count.ToString(CultureInfo.InvariantCulture) + " state=" + state.CellCount.ToString(CultureInfo.InvariantCulture)
                    + " 日志 finalCount=" + log.FinalCount.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                for (int i = 0; i < tiles.Count; i++)
                {
                    Tile? tile = tiles[i];
                    if (tile == null || tile.tile.tileId != i)
                    {
                        issues.Add("tiles[" + i.ToString(CultureInfo.InvariantCulture) + "] 身份不符（tile.tile.tileId=" + (tile != null ? tile.tile.tileId.ToString(CultureInfo.InvariantCulture) : "null") + "）");
                        break;
                    }
                }
            }
            string geometryHash = issues.Count == 0 ? state.GeometryHash() : "unchecked";
            if (issues.Count == 0 && geometryHash != log.GeometryHash)
            {
                issues.Add("GeometryHash 不符：读回重算=" + geometryHash + " 存档=" + log.GeometryHash);
            }
            string stateHash = issues.Count == 0 ? state.StateHash() : "unchecked";
            if (issues.Count == 0 && stateHash != log.StateHash)
            {
                issues.Add("StateHash 不符：读回重算=" + stateHash + " 存档=" + log.StateHash
                    + "（逐格数据/身份被改，或版本差异；不静默迁移）");
            }
            if (issues.Count > 0)
            {
                issues.Insert(0, "layer=#" + SafeLayerId(layer) + " 读档终检失败（格数=" + (issues.Count > 0 ? log.FinalCount.ToString(CultureInfo.InvariantCulture) : "?")
                    + " 步数=" + log.Steps.Count.ToString(CultureInfo.InvariantCulture) + "）——拒绝该存档");
                Reject(layer, "HashMismatch", issues);
                return;
            }
            records[layer] = new PlanetLayerTilesRecord
            {
                BaseCount = log.BaseCount,
                FinalCount = log.FinalCount,
                GeometryHash = geometryHash,
                StateHash = stateHash,
                AverageTileSizeBits = log.AverageTileSizeBits,
                Steps = log.Steps,
            };
            Log.Message(LogPrefix + "读档重放 layer=#" + SafeLayerId(layer)
                + " 步数=" + log.Steps.Count.ToString(CultureInfo.InvariantCulture)
                + " 格数=" + log.BaseCount.ToString(CultureInfo.InvariantCulture) + "→" + log.FinalCount.ToString(CultureInfo.InvariantCulture)
                + " geom=" + geometryHash + " state=" + stateHash + " 结果=OK");
        }

        // ── World.FinalizeInit 后置：清理 + 外部数组长度安全网 ──

        internal static void OnWorldFinalizeInit()
        {
            pending.Clear();
            pendingErrors.Clear();
            replayed.Clear();
            WorldGrid? grid = Find.WorldGrid;
            List<PlanetLayer>? stale = null;
            foreach (PlanetLayer layer in records.Keys)
            {
                if (grid == null || !grid.PlanetLayers.TryGetValue(layer.LayerID, out PlanetLayer? current) || !ReferenceEquals(current, layer))
                {
                    (stale ?? (stale = new List<PlanetLayer>())).Add(layer);
                }
            }
            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    records.Remove(stale[i]);
                }
            }
            if (grid == null || Find.World == null)
            {
                PlanetLayerTagStore.Prune(Array.Empty<PlanetLayer>());
                return;
            }
            PlanetLayerTagStore.Prune(new List<PlanetLayer>(grid.PlanetLayers.Values));
            foreach (KeyValuePair<PlanetLayer, PlanetLayerTilesRecord> pair in records)
            {
                EnsureExternalLayerArrays(pair.Key, pair.Value.FinalCount);
            }
        }

        /// <summary>
        /// 安全网：读档后 WorldPathGrid.layerMovementDifficulty / WorldReachability.layerFields 该层数组长度必须 == 最终格数；
        /// 若不是则按最终长度重建（pathGrid 重建后调 RecalculateLayerPerceivedPathCosts；reachability 重建后 ClearCache）。
        /// </summary>
        private static void EnsureExternalLayerArrays(PlanetLayer layer, int finalCount)
        {
            World? world = Find.World;
            if (world == null)
            {
                return;
            }
            if (layer.TilesCount != finalCount)
            {
                Diagnostics.Error(Subsystem, "LoadTilesCountMismatch", new[]
                {
                    "layer=#" + SafeLayerId(layer) + " FinalizeInit 时层格数=" + layer.TilesCount.ToString(CultureInfo.InvariantCulture)
                    + " ≠ 日志 finalCount=" + finalCount.ToString(CultureInfo.InvariantCulture),
                });
            }
            WorldPathGrid? pathGrid = world.pathGrid;
            if (pathGrid != null)
            {
                if (!pathGrid.layerMovementDifficulty.TryGetValue(layer, out float[]? difficulty) || difficulty == null || difficulty.Length != finalCount)
                {
                    pathGrid.layerMovementDifficulty[layer] = new float[finalCount];
                    pathGrid.RecalculateLayerPerceivedPathCosts(layer);
                    Log.Message(LogPrefix + "读档后修复 layer=#" + SafeLayerId(layer) + " WorldPathGrid 数组长度=" + finalCount.ToString(CultureInfo.InvariantCulture) + "（原先不是最终长度）");
                }
            }
            WorldReachability? reachability = world.reachability;
            if (reachability != null)
            {
                Dictionary<PlanetLayer, int[]>? fields = PlanetLayerReflection.ReachabilityFieldsField.GetValue(reachability) as Dictionary<PlanetLayer, int[]>;
                if (fields != null)
                {
                    if (!fields.TryGetValue(layer, out int[]? field) || field == null || field.Length != finalCount)
                    {
                        fields[layer] = new int[finalCount];
                        reachability.ClearCache();
                        Log.Message(LogPrefix + "读档后修复 layer=#" + SafeLayerId(layer) + " WorldReachability 数组长度=" + finalCount.ToString(CultureInfo.InvariantCulture) + "（原先不是最终长度）");
                    }
                }
            }
        }

        // ── 拒绝读档（Diagnostics.Error：红字 [PFL-ERROR] + 抛 DiagnosticException；调用方不要吞）──

        private static void Reject(PlanetLayer layer, string code, List<string> issues)
        {
            pending.Remove(layer);
            pendingErrors.Remove(layer);
            replayed.Remove(layer);
            records.Remove(layer);
            PlanetLayerTagStore.Remove(layer);
            Diagnostics.Error(Subsystem, code, issues);
        }

        private static string SafeLayerId(PlanetLayer layer)
        {
            try
            {
                return layer.LayerID.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private static string Describe(Exception ex)
            => ex.GetType().Name + ": " + ex.Message + (ex.InnerException != null ? " ← " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message : string.Empty);
    }
}
