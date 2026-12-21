using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Tiles
{
    /// <summary>一次瓦片编辑的结果（成功或"失败并已回滚"）。</summary>
    public sealed class PlanetTileEditResult
    {
        internal PlanetTileEditResult(bool success, string finalStep, string h0, string h1, string h5,
            string message, IReadOnlyList<string> issues, IReadOnlyList<string> trace)
        {
            Success = success;
            FinalStep = finalStep;
            H0 = h0;
            H1 = h1;
            H5 = h5;
            Message = message;
            Issues = issues;
            Trace = trace;
        }

        /// <summary>true = 全部检查点通过、改动生效；false = 失败（S0/S1 零改动，S2 及以后已回滚到 H0）。</summary>
        public bool Success { get; }

        /// <summary>成功时为 "S5"；失败时为失败发生的步骤（"S0".."S5"）。</summary>
        public string FinalStep { get; }

        /// <summary>编辑前层的状态指纹 H0（捕获时）。</summary>
        public string H0 { get; }

        /// <summary>草稿指纹 H1（S1 之后才知道；S0/S1 失败时为空串）。</summary>
        public string H1 { get; }

        /// <summary>成功后的最终指纹 H5（失败时为空串）。</summary>
        public string H5 { get; }

        /// <summary>人类可读的一行结论（如"已回滚到 H0"）。</summary>
        public string Message { get; }

        /// <summary>失败时的问题全集（一次列全）；成功时为空。</summary>
        public IReadOnlyList<string> Issues { get; }

        /// <summary>步骤轨迹（step=… 结果=… hash=…）。</summary>
        public IReadOnlyList<string> Trace { get; }
    }

    /// <summary>
    /// 同层瓦片编辑的门面（计划 §二/§五/§六）：<see cref="Preview"/> 干跑（纯逻辑，零写入）；
    /// <see cref="Apply"/> 原子提交：S0 快照 → S1 草稿 → S2 新对象 → S3 覆写 → S4 刷新 → S5 收尾，
    /// 任一步失败 → 回滚 R1/R2/R3 并校验回到 H0。
    ///
    /// 检查点与日志（固定格式，见计划 §5.2）：
    /// <code>[lmilk] 瓦片编辑 step=S0 layer=#2 结果=OK hash=&lt;H0&gt;</code>
    /// S0 = 捕获完（层现读 hash == 快照 hash）；S1 = 草稿校验 0 错；S2 = 新 NativeArray 从新数组读回 hash == H1；
    /// S3 = 覆写层后从真实层读回 hash == H1 且 <c>GetTileNeighbors</c> 逐格与草稿一致；
    /// S4 = 外部状态刷新后层读回 hash == H1 且六处外部状态的长度/值/置脏全部核对通过；
    /// S5 = 收尾（H5 == H1）后释放旧对象。
    /// 失败：若已动层 → 回滚（R1 换回旧对象并校验 hash==H0；R2 外部影子复原并核对；R3 最终 hash==H0），
    /// 回滚成功后经 <c>Diagnostics.Error("瓦片编辑", …)</c> 一次列全（红字、标 Faulted；其抛出的
    /// <see cref="DiagnosticException"/> 在此转为失败结果返回，层已可用）；**回滚失败**才
    /// <c>Diagnostics.Fatal</c> 并抛 <see cref="InvalidOperationException"/>。
    ///
    /// 本阶段（P2）不做：删除/引用迁移、持久化/读档重放（P4）。<see cref="PlanetTileEditResult"/> 与
    /// <see cref="PlanetTileFaultInjection"/> 是验收要点名用到的公共入口。
    /// </summary>
    public static class PlanetLayerEditService
    {
        /// <summary>诊断子系统名（<c>Diagnostics.Error/Fatal</c> 用）。</summary>
        public const string Subsystem = "瓦片编辑";

        private const string LogPrefix = "[lmilk] 瓦片编辑 ";

        /// <summary>干跑：只跑草稿（纯逻辑、零写入），返回新状态 + remap 或错误全集。</summary>
        public static PlanetTileDraftResult Preview(PlanetTileBatch batch)
        {
            if (batch == null)
            {
                throw new ArgumentNullException(nameof(batch));
            }
            return PlanetTileDraft.Apply(batch);
        }

        /// <summary>原子提交批操作到 <paramref name="layer"/>（同一层对象、同一 LayerID；不删层不重建层）。</summary>
        public static PlanetTileEditResult Apply(PlanetLayer layer, PlanetTileBatch batch)
        {
            if (layer == null)
            {
                throw new ArgumentNullException(nameof(layer));
            }
            if (batch == null)
            {
                throw new ArgumentNullException(nameof(batch));
            }
            List<string> trace = new List<string>();
            List<string> issues = new List<string>();

            // ── 前置（任一不满足：零改动失败）──
            issues.AddRange(CheckPreconditions(layer));
            if (issues.Count > 0)
            {
                return FailWithoutRollback("S0", layer, string.Empty, string.Empty, issues, trace, "EditS0");
            }

            // ── S0：快照 + H0 ──
            PlanetLayerSnapshot snapshot;
            try
            {
                snapshot = PlanetLayerSnapshot.Capture(layer);
            }
            catch (Exception ex)
            {
                issues.Add("S0 快照失败：" + Describe(ex));
                return FailWithoutRollback("S0", layer, string.Empty, string.Empty, issues, trace, "EditS0");
            }
            string h0 = snapshot.StateHash;
            issues.AddRange(CheckLayerAgainstSnapshot(layer, snapshot));
            if (issues.Count > 0)
            {
                return FailWithoutRollback("S0", layer, h0, string.Empty, issues, trace, "EditS0");
            }
            if (batch.Source.StateHash() != h0)
            {
                issues.Add("批次源状态与层当前状态不一致：batch.Source=" + batch.Source.StateHash() + " 层现在=" + h0);
                return FailWithoutRollback("S0", layer, h0, string.Empty, issues, trace, "EditS0");
            }
            trace.Add(Step("S0", layer, true, h0, "捕获 格数=" + snapshot.CellCount.ToString(CultureInfo.InvariantCulture)));

            // ── S1：草稿（纯逻辑）──
            PlanetTileDraftResult draft;
            try
            {
                draft = PlanetTileDraft.Apply(batch);
            }
            catch (Exception ex)
            {
                issues.Add("S1 草稿抛异常：" + Describe(ex));
                return FailWithoutRollback("S1", layer, h0, string.Empty, issues, trace, "EditS1");
            }
            if (!draft.Success || draft.State == null || draft.Remap == null)
            {
                for (int i = 0; i < draft.Errors.Count; i++)
                {
                    issues.Add("S1 草稿校验：" + draft.Errors[i]);
                }
                return FailWithoutRollback("S1", layer, h0, string.Empty, issues, trace, "EditS1");
            }
            string h1 = draft.State.StateHash();
            trace.Add(Step("S1", layer, true, h1, "草稿 格数=" + draft.State.CellCount.ToString(CultureInfo.InvariantCulture)));

            // ── S2..S5（任一步失败 → 回滚）──
            string step = "S2";
            PlanetLayerPrepared? prepared = null;
            List<string>? externalAfter = null;
            try
            {
                // S2：新对象 + 从新数组读回 H2 == H1
                prepared = PlanetLayerWriter.Prepare(layer, draft.State);
                PlanetTileFaultInjection.Fire(PlanetTileFaultPoint.S2Prepare);
                if (prepared.StateHash != h1)
                {
                    throw new InvalidOperationException("S2：新数组读回 hash=" + prepared.StateHash + " ≠ H1=" + h1);
                }
                trace.Add(Step("S2", layer, true, prepared.StateHash, "新对象 顶点=" + prepared.Verts.Length.ToString(CultureInfo.InvariantCulture)
                    + " 邻居值=" + prepared.NeighborValues.Length.ToString(CultureInfo.InvariantCulture)));

                // S3：覆写层 → 从真实层读回 H3 == H1 + GetTileNeighbors 对拍
                step = "S3";
                PlanetLayerWriter.Write(layer, prepared);
                PlanetTileFaultInjection.Fire(PlanetTileFaultPoint.S3Write);
                issues.AddRange(CheckValuePointers(layer, prepared));
                PlanetLayerState afterWrite = PlanetLayerSnapshot.ReadState(layer);
                string h3 = afterWrite.StateHash();
                if (h3 != h1)
                {
                    issues.Add("S3：层读回 H3=" + h3 + " ≠ H1=" + h1);
                }
                issues.AddRange(CompareLayerNeighbors(layer, draft.State, 20));
                if (issues.Count > 0)
                {
                    trace.Add(Step("S3", layer, false, h3, issues[0]));
                    return FailAndRollback(layer, snapshot, prepared, "S3", h0, h1, issues, trace);
                }
                trace.Add(Step("S3", layer, true, h3, "覆写+邻居对拍"));

                // S4：外部刷新 + 读回 H4 == H1 + 外部核对
                step = "S4";
                externalAfter = PlanetLayerRefresher.Refresh(layer, draft.State.CellCount);
                PlanetTileFaultInjection.Fire(PlanetTileFaultPoint.S4Refresh);
                issues.AddRange(externalAfter);
                PlanetLayerState afterRefresh = PlanetLayerSnapshot.ReadState(layer);
                string h4 = afterRefresh.StateHash();
                if (h4 != h1)
                {
                    issues.Add("S4：层读回 H4=" + h4 + " ≠ H1=" + h1);
                }
                if (issues.Count > 0)
                {
                    trace.Add(Step("S4", layer, false, h4, issues[0]));
                    return FailAndRollback(layer, snapshot, prepared, "S4", h0, h1, issues, trace);
                }
                trace.Add(Step("S4", layer, true, h4, "外部刷新: 路径格数组长度=" + draft.State.CellCount.ToString(CultureInfo.InvariantCulture)));

                // S5：收尾校验（H5 == H1）后才释放旧对象
                step = "S5";
                PlanetTileFaultInjection.Fire(PlanetTileFaultPoint.S5Finalize);
                string h5 = PlanetLayerSnapshot.ReadState(layer).StateHash();
                if (h5 != h1)
                {
                    issues.Add("S5：最终读回 H5=" + h5 + " ≠ H1=" + h1);
                    trace.Add(Step("S5", layer, false, h5, issues[0]));
                    return FailAndRollback(layer, snapshot, prepared, "S5", h0, h1, issues, trace);
                }
                PlanetLayerWriter.ReleaseOld(snapshot);
                trace.Add(Step("S5", layer, true, h5, "收尾 旧对象已释放"));
                return new PlanetTileEditResult(true, "S5", h0, h1, h5, "已提交（H0→H1 一致）", Array.Empty<string>(), trace);
            }
            catch (Exception ex)
            {
                issues.Add(step + " 抛异常：" + Describe(ex));
                trace.Add(Step(step, layer, false, CurrentHash(layer), issues[issues.Count - 1]));
                return FailAndRollback(layer, snapshot, prepared, step, h0, h1, issues, trace);
            }
        }

        // ── 前置 / 读回核对 ──

        private static List<string> CheckPreconditions(PlanetLayer layer)
        {
            List<string> issues = new List<string>();
            if (Scribe.mode != LoadSaveMode.Inactive)
            {
                issues.Add("Scribe.mode=" + Scribe.mode + "（必须 Inactive）");
            }
            if (Current.ProgramState != ProgramState.Playing)
            {
                issues.Add("ProgramState=" + Current.ProgramState + "（必须 Playing）");
            }
            if (Find.World == null)
            {
                issues.Add("Find.World 为空");
            }
            if (Find.WorldGrid == null)
            {
                issues.Add("Find.WorldGrid 为空");
            }
            SurfaceLayer? surface = layer as SurfaceLayer;
            if (surface == null)
            {
                issues.Add("层类型=" + layer.GetType().FullName + "（瓦片编辑只支持 SurfaceLayer 及其子类）");
                return issues;
            }
            if (layer.Def == null)
            {
                issues.Add("层 Def 为 null");
            }
            else if (layer.Def.tileType == null || !typeof(SurfaceTile).IsAssignableFrom(layer.Def.tileType))
            {
                issues.Add("tileType=" + (layer.Def.tileType != null ? layer.Def.tileType.FullName : "null") + "（必须是 SurfaceTile 或子类）");
            }
            if (Find.World != null)
            {
                if (Find.World.pathGrid == null)
                {
                    issues.Add("World.pathGrid 为空");
                }
                if (Find.World.reachability == null)
                {
                    issues.Add("World.reachability 为空");
                }
                if (Find.World.tilesInRandomOrder == null)
                {
                    issues.Add("World.tilesInRandomOrder 为空");
                }
                if (Find.World.tileTemperatures == null)
                {
                    issues.Add("World.tileTemperatures 为空");
                }
                if (Find.WorldGrid != null && (!Find.WorldGrid.PlanetLayers.TryGetValue(layer.LayerID, out PlanetLayer? registered) || !ReferenceEquals(registered, layer)))
                {
                    issues.Add("层不在 WorldGrid.PlanetLayers 里（或不是同一个对象）：layerId=" + layer.LayerID);
                }
            }
            return issues;
        }

        /// <summary>S0 自检：快照扣住的旧对象必须就是层当前的对象（不是别人的/过期的）。</summary>
        private static List<string> CheckLayerAgainstSnapshot(PlanetLayer layer, PlanetLayerSnapshot snapshot)
        {
            List<string> issues = new List<string>();
            if (!ReferenceEquals(Find.WorldGrid.PlanetLayers.TryGetValue(layer.LayerID, out PlanetLayer? registered) ? registered : null, layer))
            {
                issues.Add("S0：层不在 WorldGrid.PlanetLayers 里");
            }
            List<Tile> tiles = PlanetLayerSnapshot.ReadTileList(layer);
            if (tiles.Count != snapshot.OldTileOrder.Length)
            {
                issues.Add("S0：tiles 列表长度 " + tiles.Count + " ≠ 快照 " + snapshot.OldTileOrder.Length);
            }
            return issues;
        }

        /// <summary>S3 核对：层的 finder/pather/filler 引用必须已是本次的新对象（不是旧的，也没被别的东西换掉）。</summary>
        private static List<string> CheckValuePointers(PlanetLayer layer, PlanetLayerPrepared prepared)
        {
            List<string> issues = new List<string>();
            if (!ReferenceEquals(PlanetLayerReflection.FinderField.GetValue(layer), prepared.Finder))
            {
                issues.Add("S3：finder 不是本次新建的对象");
            }
            if (!ReferenceEquals(PlanetLayerReflection.PatherField.GetValue(layer), prepared.Pather))
            {
                issues.Add("S3：pather 不是本次新建的对象");
            }
            if (!ReferenceEquals(PlanetLayerReflection.FillerField.GetValue(layer), prepared.Filler))
            {
                issues.Add("S3：filler 不是本次新建的对象");
            }
            return issues;
        }

        /// <summary>S3：逐格用原版 <c>PlanetLayer.GetTileNeighbors</c> 对拍草稿邻居表（顺序也算）。</summary>
        private static List<string> CompareLayerNeighbors(PlanetLayer layer, PlanetLayerState expected, int maxDetails)
        {
            List<string> issues = new List<string>();
            int count = expected.CellCount;
            if (layer.TilesCount != count)
            {
                issues.Add("S3：layer.TilesCount=" + layer.TilesCount + " ≠ 草稿格数 " + count);
            }
            List<PlanetTile> buffer = new List<PlanetTile>();
            int mismatches = 0;
            for (int i = 0; i < count; i++)
            {
                buffer.Clear();
                layer.GetTileNeighbors(new PlanetTile(i, layer), buffer);
                int start = expected.NeighborOffsets[i];
                int end = i + 1 < count ? expected.NeighborOffsets[i + 1] : expected.Neighbors.Count;
                int length = end - start;
                bool same = buffer.Count == length;
                if (same)
                {
                    for (int k = 0; k < length; k++)
                    {
                        if (buffer[k].tileId != expected.Neighbors[start + k].TileId)
                        {
                            same = false;
                            break;
                        }
                    }
                }
                if (!same)
                {
                    mismatches++;
                    if (mismatches <= maxDetails)
                    {
                        issues.Add("S3：GetTileNeighbors(" + i + ") 与草稿不一致（层=" + buffer.Count + " 项，草稿=" + length + " 项）");
                    }
                }
            }
            if (mismatches > maxDetails)
            {
                issues.Add("S3：GetTileNeighbors 对拍不一致共 " + mismatches + " 格（只列前 " + maxDetails + " 格）");
            }
            return issues;
        }

        // ── 失败路径 ──

        /// <summary>S0/S1 失败：层一点没动 → 直接 Diagnostics.Error（转失败结果）。</summary>
        private static PlanetTileEditResult FailWithoutRollback(string step, PlanetLayer layer, string h0, string h1,
            List<string> issues, List<string> trace, string code)
        {
            trace.Add(Step(step, layer, false, CurrentHash(layer), issues.Count > 0 ? issues[0] : "失败"));
            ReportError(code, issues);
            return new PlanetTileEditResult(false, step, h0, h1, string.Empty, step + " 失败（层未改动）", issues.ToArray(), trace.ToArray());
        }

        /// <summary>已动层后的失败：回滚 R1→R2→R3 并校验回到 H0；回滚成功 → Diagnostics.Error（转失败结果）；回滚失败 → FATAL + 抛。</summary>
        private static PlanetTileEditResult FailAndRollback(PlanetLayer layer, PlanetLayerSnapshot snapshot, PlanetLayerPrepared? prepared,
            string step, string h0, string h1, List<string> issues, List<string> trace)
        {
            List<string> rollbackIssues = new List<string>();
            bool rollbackOk = false;
            string r1Hash = string.Empty;
            string r3Hash = string.Empty;
            try
            {
                // R1：换回旧对象（旧 NativeArray / 旧 tiles 顺序 / 旧 averageTileSize / 旧 finder/pather/filler）→ 校验 hash == H0
                PlanetLayerWriter.RestoreLayer(layer, snapshot);
                PlanetTileFaultInjection.Fire(PlanetTileFaultPoint.RollbackR1);
                r1Hash = PlanetLayerSnapshot.ReadState(layer).StateHash();
                if (r1Hash != h0)
                {
                    rollbackIssues.Add("R1：层读回 hash=" + r1Hash + " ≠ H0=" + h0);
                }
                trace.Add(Step("R1", layer, r1Hash == h0, r1Hash, "换回旧对象"));

                // R2：写回外部影子 + 清缓存 + TilesToRawData + SetAllLayersDirty → 核对外部影子
                PlanetLayerRefresher.RestoreExternal(layer, snapshot);
                List<string> externalIssues = PlanetLayerRefresher.VerifyExternalRestored(layer, snapshot, Find.World);
                rollbackIssues.AddRange(externalIssues);
                trace.Add(Step("R2", layer, externalIssues.Count == 0, "外部", externalIssues.Count == 0 ? "外部影子已复原" : externalIssues[0]));

                // R3：最终校验 hash == H0 且几何指纹 == 旧几何指纹
                PlanetLayerState afterRollback = PlanetLayerSnapshot.ReadState(layer);
                r3Hash = afterRollback.StateHash();
                if (r3Hash != h0)
                {
                    rollbackIssues.Add("R3：最终 hash=" + r3Hash + " ≠ H0=" + h0);
                }
                if (afterRollback.GeometryHash() != snapshot.GeometryHash)
                {
                    rollbackIssues.Add("R3：几何指纹 ≠ 旧几何指纹（" + afterRollback.GeometryHash() + " vs " + snapshot.GeometryHash + "）");
                }
                trace.Add(Step("R3", layer, rollbackIssues.Count == 0, r3Hash, "回滚终检"));
                rollbackOk = rollbackIssues.Count == 0;
            }
            catch (Exception ex)
            {
                rollbackIssues.Add("回滚过程抛异常：" + Describe(ex));
                rollbackOk = false;
            }
            finally
            {
                // 释放本次新建的对象（层已换回旧对象，新对象不再被引用）。释放异常也算回滚失败。
                if (prepared != null)
                {
                    try
                    {
                        prepared.DisposeArrays();
                        prepared.DisposeHelpers();
                    }
                    catch (Exception ex)
                    {
                        rollbackIssues.Add("释放新对象抛异常：" + Describe(ex));
                        rollbackOk = false;
                    }
                }
            }

            if (rollbackOk)
            {
                issues.Add("已回滚并校验：R1/R2/R3 通过，Hash==H0（" + h0 + "）");
                ReportError("Edit" + step, issues);
                return new PlanetTileEditResult(false, step, h0, h1, string.Empty, "失败并已回滚到 H0", issues.ToArray(), trace.ToArray());
            }

            List<string> fatalIssues = new List<string>(issues);
            fatalIssues.AddRange(rollbackIssues);
            Diagnostics.Fatal(Subsystem, "RollbackFailed", fatalIssues);
            throw new InvalidOperationException("瓦片编辑回滚失败（" + step + "；子系统已 FATAL）：" + string.Join(" | ", rollbackIssues));
        }

        /// <summary>
        /// 经 Diagnostics.Error 一次列全（红字 + 标 Faulted）。Diagnostics.Error 按契约会抛 DiagnosticException；
        /// 这里把它转成失败结果返回（层已回滚/未动），调用方/测试可继续。
        /// </summary>
        private static void ReportError(string code, List<string> issues)
        {
            if (issues.Count == 0)
            {
                issues.Add("失败（无细节）");
            }
            try
            {
                Diagnostics.Error(Subsystem, code, issues);
            }
            catch (DiagnosticException)
            {
                // 已记录（红字 + Faulted）；失败以返回值表达。
            }
        }

        private static string Step(string step, PlanetLayer layer, bool ok, string hash, string reason)
        {
            StringBuilder builder = new StringBuilder(LogPrefix);
            builder.Append("step=").Append(step)
                .Append(" layer=#").Append(layer.LayerID.ToString(CultureInfo.InvariantCulture))
                .Append(" 结果=").Append(ok ? "OK" : "FAIL")
                .Append(" hash=").Append(hash);
            if (!string.IsNullOrEmpty(reason))
            {
                builder.Append(" 原因=").Append(reason);
            }
            string line = builder.ToString();
            Log.Message(line);
            return line;
        }

        private static string CurrentHash(PlanetLayer layer)
        {
            try
            {
                return PlanetLayerSnapshot.ReadState(layer).StateHash();
            }
            catch (Exception)
            {
                return "unreadable";
            }
        }

        private static string Describe(Exception ex)
            => ex.GetType().Name + ": " + ex.Message + (ex.InnerException != null ? " ← " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message : string.Empty);
    }
}
