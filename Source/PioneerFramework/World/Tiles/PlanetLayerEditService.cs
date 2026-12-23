// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：e92a378
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Tiles
{
    /// <summary>一次瓦片编辑的结果（成功或"失败并已回滚 / 零改动拒绝"）。</summary>
    public sealed class PlanetTileEditResult
    {
        internal PlanetTileEditResult(bool success, string finalStep, string h0, string h1, string h5,
            string message, IReadOnlyList<string> issues, IReadOnlyList<string> trace, TileIdRemap? remap)
        {
            Success = success;
            FinalStep = finalStep;
            H0 = h0;
            H1 = h1;
            H5 = h5;
            Message = message;
            Issues = issues;
            Trace = trace;
            Remap = remap;
        }

        /// <summary>true = 全部检查点通过、改动生效；false = 失败（S0/S1/PRE 零改动；S2 及以后已回滚到 H0）。</summary>
        public bool Success { get; }

        /// <summary>成功时为 "S5"；失败时为失败发生的步骤（"S0"/"S1"/"PRE"/"S2".."S5"）。</summary>
        public string FinalStep { get; }

        /// <summary>编辑前层的状态指纹 H0（捕获时）。</summary>
        public string H0 { get; }

        /// <summary>草稿指纹 H1（S1 之后才知道；S0/S1 失败时为空串）。</summary>
        public string H1 { get; }

        /// <summary>成功后的最终指纹 H5（失败时为空串）。</summary>
        public string H5 { get; }

        /// <summary>人类可读的一行结论（如"失败并已回滚到 H0"）。</summary>
        public string Message { get; }

        /// <summary>失败时的问题全集（一次列全）；成功时为空。</summary>
        public IReadOnlyList<string> Issues { get; }

        /// <summary>步骤轨迹（step=… 结果=… hash=…）。</summary>
        public IReadOnlyList<string> Trace { get; }

        /// <summary>成功时的 id 映射（旧 id → 新 id / -1 已删；新句柄 → 新 id）；失败时为 null（改动未生效）。</summary>
        public TileIdRemap? Remap { get; }
    }

    /// <summary>
    /// 同层瓦片编辑的静态门面（P3 定稿；接口版见 <see cref="IPlanetTileEditor"/> / <see cref="PlanetTileEditor"/>）。
    /// <see cref="Preview"/> 干跑（纯逻辑，零写入）；<see cref="Apply"/> 原子提交：
    /// 前置 → S0 快照 → S1 草稿 → **PRE 引用预检**（有删除/搬动时）→ S2 新对象 → S3 覆写(+邻居对拍) →
    /// **S3b 引用迁移** → S4 外部刷新 → S5 收尾（参与者 OnAfterCommit、H5、释放旧对象）。
    /// 任一步失败 → 回滚 R1（换回旧对象、hash==H0）→ **R1b 逆迁移引用** → R2 外部影子复原 → R3 终检；
    /// 回滚成功 → <c>Diagnostics.Error("瓦片编辑", …)</c> 一次列全（红字+标 Faulted；抛出的 DiagnosticException
    /// 转为失败结果返回，层已可用）；**回滚失败** → <c>Diagnostics.Fatal</c> + 抛。
    ///
    /// 引用预检/迁移覆盖（仅在 <see cref="PlanetTileEditReferenceContext.HasStructuralChanges"/> 时进行）：
    /// <list type="number">
    /// <item>本层 WorldObject（<c>WorldObjectsHolder.AllWorldObjectsOnLayer</c>）：被删格上的对象 → 默认拒绝；
    /// <see cref="TileRemovalDisposition.MoveObjectsTo"/> 显式给目标格则迁到该格；被搬动的末格上的对象 → 随格迁移
    /// （<c>WorldObject.Tile</c> setter 自带 DirtyTile/渲染通知）。</item>
    /// <item><c>World.landmarks.landmarks</c>：被删格上的地标 → 默认拒绝，<see cref="TileRemovalDisposition.AllowDropLandmarks"/>
    /// 则移除键（可回滚复原）；被搬格的键迁到新键；目标键已占 → 拒绝。</item>
    /// <item><c>Tile.feature</c>：被删格上有 feature → 默认拒绝，<see cref="TileRemovalDisposition.AllowDropFeatures"/> 则丢弃该引用。</item>
    /// <item>注册的 <see cref="ITileReferenceMigrator"/>：预检（只读）/ 迁移（登记 undo）/ 回滚收尾。</item>
    /// <item>当前选中格（<c>WorldSelector.SelectedTile</c> 的私有字段）：被搬 → 映到新 id；被删 → 置 Invalid（直接写字段，不触发 SelectedLayer 切换）。</item>
    /// </list>
    /// 回滚顺序：先 R1 换回旧对象（旧数组/旧 finder 已就位 ⇒ 之后 <c>WorldObject.Tile</c> setter 的 DirtyTile 落在旧尺寸上，安全），
    /// 再 R1b 逆迁移引用，再 R2 外部影子。`Tile.potentialRoads/potentialRivers` 的邻居 id 改写/丢弃在纯草稿（<see cref="PlanetTileDraft"/>）里完成。
    ///
    /// 本阶段（P4a）不做：持久化/读档重放（P4b）；不提供 Destroy 口径（要删对象请调用方先自行销毁）；原版任务/商队路径等
    /// 不可枚举的私有 <c>PlanetTile</c> 引用不保证自动迁移（删这类格前请自行确认无引用，见 §19）。
    /// </summary>
    public static class PlanetLayerEditService
    {
        /// <summary>诊断子系统名（<c>Diagnostics.Error/Fatal</c> 用）。</summary>
        public const string Subsystem = "瓦片编辑";

        private const string LogPrefix = "[lmilk] 瓦片编辑 ";

        /// <summary>全面层拷贝（委托 <see cref="PlanetLayerSnapshot.Capture"/>；只读）。</summary>
        public static PlanetLayerSnapshot Capture(PlanetLayer layer) => PlanetLayerSnapshot.Capture(layer);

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
            TileIdRemap remap = draft.Remap;
            trace.Add(Step("S1", layer, true, h1, "草稿 格数=" + draft.State.CellCount.ToString(CultureInfo.InvariantCulture)));

            // ── PRE：引用预检（改层之前；只认有删除/搬动时）──
            ITileReferenceMigrator[] migrators = PlanetTileEditExtensions.SnapshotMigrators();
            IPlanetTileEditParticipant[] participants = PlanetTileEditExtensions.SnapshotParticipants();
            PlanetTileEditReferenceContext precheckContext = new PlanetTileEditReferenceContext(layer, remap, isPrecheck: true);
            bool structural = precheckContext.HasStructuralChanges;
            ReferencePlan? plan = null;
            if (structural)
            {
                plan = BuildReferencePlan(layer, snapshot, remap, batch, issues);
                for (int i = 0; i < migrators.Length; i++)
                {
                    try
                    {
                        migrators[i].ValidateReferences(precheckContext, issues);
                    }
                    catch (Exception ex)
                    {
                        issues.Add("迁移器 " + migrators[i].Id + " 的 ValidateReferences 抛异常：" + Describe(ex));
                    }
                }
                if (issues.Count > 0)
                {
                    trace.Add(Step("PRE", layer, false, h0, issues[0]));
                    return FailWithoutRollback("PRE", layer, h0, h1, issues, trace, "EditPrecheck");
                }
                trace.Add(Step("PRE", layer, true, h0, "引用预检 0 问题：" + plan.Describe()));
            }

            // 持久化（P4b + P-3）：把本批次的几何操作与 tag 变更（Add 的 Tag / UpdateTile 改 tag）录成编辑日志的一步（纯逻辑、不碰层）。
            // 失败（如句柄映射异常）⇒ 层尚未动，零改动拒绝。只有成功走到 S5 收尾才追加进该层的日志。
            PlanetTileEditStep? stepRecord = null;
            try
            {
                stepRecord = PlanetTileEditLog.RecordStep(batch, snapshot.State, remap, draft.State);
            }
            catch (Exception ex)
            {
                issues.Add("S1 记录编辑日志失败：" + Describe(ex));
                return FailWithoutRollback("S1", layer, h0, h1, issues, trace, "EditS1");
            }

            // ── S2..S5（任一步失败 → 回滚）──
            string step = "S2";
            PlanetLayerPrepared? prepared = null;
            TileReferenceChangeLog? referenceLog = null;
            bool referencesMigrated = false;
            PlanetTileEditReferenceContext context = new PlanetTileEditReferenceContext(layer, remap, isPrecheck: false);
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
                    return FailAndRollback(layer, snapshot, prepared, "S3", h0, h1, issues, trace,
                        plan, null, migrators, participants, context);
                }
                trace.Add(Step("S3", layer, true, h3, "覆写+邻居对拍"));

                // S3b：引用迁移（内置对象/地标/选中格 + 注册迁移器；全部登记 undo）
                if (structural && plan != null)
                {
                    step = "S3b";
                    referenceLog = new TileReferenceChangeLog();
                    ApplyBuiltInReferences(layer, plan);
                    referencesMigrated = true;
                    for (int i = 0; i < migrators.Length; i++)
                    {
                        try
                        {
                            migrators[i].MigrateReferences(context, referenceLog);
                        }
                        catch (Exception ex)
                        {
                            throw new InvalidOperationException("迁移器 " + migrators[i].Id + " 的 MigrateReferences 抛异常：" + Describe(ex), ex);
                        }
                    }
                    trace.Add(Step("S3b", layer, true, h3, "引用迁移：" + plan.Describe()
                        + " 迁移器=" + migrators.Length.ToString(CultureInfo.InvariantCulture)
                        + " 登记=" + referenceLog.Count.ToString(CultureInfo.InvariantCulture)));
                }
                step = "S4";

                // S4：外部刷新 + 读回 H4 == H1 + 外部核对
                issues.AddRange(PlanetLayerRefresher.Refresh(layer, draft.State.CellCount));
                PlanetTileFaultInjection.Fire(PlanetTileFaultPoint.S4Refresh);
                PlanetLayerState afterRefresh = PlanetLayerSnapshot.ReadState(layer);
                string h4 = afterRefresh.StateHash();
                if (h4 != h1)
                {
                    issues.Add("S4：层读回 H4=" + h4 + " ≠ H1=" + h1);
                }
                if (issues.Count > 0)
                {
                    trace.Add(Step("S4", layer, false, h4, issues[0]));
                    return FailAndRollback(layer, snapshot, prepared, "S4", h0, h1, issues, trace,
                        plan, referenceLog, migrators, participants, context);
                }
                trace.Add(Step("S4", layer, true, h4, "外部刷新: 路径格数组长度=" + draft.State.CellCount.ToString(CultureInfo.InvariantCulture)));

                // S5：参与者回调 + 收尾校验（H5 == H1）后才释放旧对象
                step = "S5";
                PlanetTileFaultInjection.Fire(PlanetTileFaultPoint.S5Finalize);
                for (int i = 0; i < participants.Length; i++)
                {
                    try
                    {
                        participants[i].OnAfterCommit(context);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException("参与者 OnAfterCommit 抛异常：" + Describe(ex), ex);
                    }
                }
                string h5 = PlanetLayerSnapshot.ReadState(layer).StateHash();
                if (h5 != h1)
                {
                    issues.Add("S5：最终读回 H5=" + h5 + " ≠ H1=" + h1);
                    trace.Add(Step("S5", layer, false, h5, issues[0]));
                    return FailAndRollback(layer, snapshot, prepared, "S5", h0, h1, issues, trace,
                        plan, referenceLog, migrators, participants, context);
                }
                // 持久化（P4b）：把本步追加进该层的编辑日志（此时旧对象仍扣在快照里 ⇒ 抛异常还能回滚）。
                // 只改非 tag 逐格数据的批次（stepRecord==null，原版数组自行保存）不追加步骤；改 tag 的 UpdateTile 已录成 UpdateTag 步。
                // 回滚/失败路径不会走到这里。
                PlanetLayerTilesPersistence.RecordCommit(layer, stepRecord, remap.OldCount, draft.State.CellCount,
                    draft.State.GeometryHash(), h5, draft.State.AverageTileSize);
                PlanetLayerWriter.ReleaseOld(snapshot);
                trace.Add(Step("S5", layer, true, h5, "收尾 旧对象已释放" + (structural ? "；引用已迁移" : string.Empty)));
                return new PlanetTileEditResult(true, "S5", h0, h1, h5, "已提交（H0→H1 一致）", Array.Empty<string>(), trace, remap);
            }
            catch (Exception ex)
            {
                issues.Add(step + " 抛异常：" + Describe(ex));
                trace.Add(Step(step, layer, false, CurrentHash(layer), issues[issues.Count - 1]));
                return FailAndRollback(layer, snapshot, prepared, step, h0, h1, issues, trace,
                    plan, referenceLog, migrators, participants, context);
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

        // ── 引用预检/迁移（内置：本层 WorldObject / 地标 / feature / 选中格）──

        private sealed class ObjectMove
        {
            public WorldObject Object = null!;
            public PlanetTile OldTile;
            public int NewId;
            public string Why = string.Empty;
        }

        private sealed class LandmarkMove
        {
            public PlanetTile OldKey;
            public PlanetTile NewKey;
            public Landmark? Landmark;
            public bool Dropped;
        }

        private sealed class ReferencePlan
        {
            public List<ObjectMove> Objects = new List<ObjectMove>();
            public List<LandmarkMove> Landmarks = new List<LandmarkMove>();
            public List<int> FeatureDrops = new List<int>();
            public bool SelectedTileChanged;
            public PlanetTile OldSelectedTile;
            public PlanetTile NewSelectedTile;

            public string Describe()
                => "对象=" + Objects.Count.ToString(CultureInfo.InvariantCulture)
                 + " 地标=" + Landmarks.Count.ToString(CultureInfo.InvariantCulture)
                 + " 丢feature=" + FeatureDrops.Count.ToString(CultureInfo.InvariantCulture)
                 + " 选中格变=" + (SelectedTileChanged ? "是" : "否");
        }

        /// <summary>
        /// 预检（只读）：枚举本层 WorldObject / 地标 / 被删格 feature / 选中格，按 remap 与批次里的显式处置判断哪些"未处置引用"。
        /// 同时把"需要迁移的动作"算出来（<see cref="ReferencePlan"/>）；**不修改任何东西**。返回问题列表（空 = 通过）。
        /// </summary>
        private static ReferencePlan BuildReferencePlan(PlanetLayer layer, PlanetLayerSnapshot snapshot, TileIdRemap remap, PlanetTileBatch batch,
            List<string> issues)
        {
            int oldCount = snapshot.State.CellCount;
            Dictionary<int, TileRemovalDisposition> dispositions = CollectDispositions(batch, oldCount);
            ReferencePlan plan = new ReferencePlan();

            // 处置目标有效性：MoveObjectsTo 必须指向最终仍存活的格（不能是被删格自己 / 已被删）
            foreach (KeyValuePair<int, TileRemovalDisposition> pair in dispositions)
            {
                TileRemovalDisposition? disposition = pair.Value;
                if (disposition != null && disposition.MoveObjectsTo is TileHandle target)
                {
                    if (!TryResolveHandle(remap, target, out _))
                    {
                        issues.Add("被删格 #" + pair.Key.ToString(CultureInfo.InvariantCulture) + " 的 MoveObjectsTo 目标 "
                            + target + " 在最终层里不存在（不能指向被删格自己/已被删的格）");
                    }
                }
            }

            // ① 本层 WorldObject
            List<WorldObject> objects = Find.WorldObjects.AllWorldObjectsOnLayer(layer);
            for (int i = 0; i < objects.Count; i++)
            {
                WorldObject obj = objects[i];
                if (obj == null)
                {
                    continue;
                }
                PlanetTile tile = obj.Tile;
                if (tile.tileId < 0 || tile.tileId >= oldCount)
                {
                    continue;
                }
                int oldId = tile.tileId;
                int newId = remap.MapOld(oldId);
                if (newId < 0)
                {
                    TileRemovalDisposition? disposition = dispositions.TryGetValue(oldId, out TileRemovalDisposition? d) ? d : null;
                    if (disposition != null && disposition.MoveObjectsTo is TileHandle target && TryResolveHandle(remap, target, out int targetNewId))
                    {
                        plan.Objects.Add(new ObjectMove { Object = obj, OldTile = tile, NewId = targetNewId, Why = "被删格#" + oldId + "→" + targetNewId });
                    }
                    else if (disposition == null || disposition.MoveObjectsTo == null)
                    {
                        issues.Add("被删格 #" + oldId.ToString(CultureInfo.InvariantCulture) + " 上有 WorldObject：" + DescribeObject(obj)
                            + "（未给处置；可 RemoveTile(tile, new TileRemovalDisposition { MoveObjectsTo = <目标格句柄> })）");
                    }
                }
                else if (newId != oldId)
                {
                    plan.Objects.Add(new ObjectMove { Object = obj, OldTile = tile, NewId = newId, Why = "末格#" + oldId + "→" + newId });
                }
            }

            // ② 地标（Odyssey；字典键 = PlanetTile）
            WorldLandmarks? landmarks = Find.World != null ? Find.World.landmarks : null;
            if (landmarks != null && landmarks.landmarks != null)
            {
                List<PlanetTile> keys = new List<PlanetTile>(landmarks.landmarks.Keys);
                for (int i = 0; i < keys.Count; i++)
                {
                    PlanetTile key = keys[i];
                    if (key.tileId < 0 || key.tileId >= oldCount)
                    {
                        continue;
                    }
                    if (!ReferenceEquals(key.Layer, layer))
                    {
                        continue;
                    }
                    int oldId = key.tileId;
                    int newId = remap.MapOld(oldId);
                    if (newId < 0)
                    {
                        TileRemovalDisposition? disposition = dispositions.TryGetValue(oldId, out TileRemovalDisposition? d) ? d : null;
                        if (disposition != null && disposition.AllowDropLandmarks)
                        {
                            plan.Landmarks.Add(new LandmarkMove { OldKey = key, NewKey = PlanetTile.Invalid, Landmark = landmarks.landmarks[key], Dropped = true });
                        }
                        else
                        {
                            issues.Add("被删格 #" + oldId.ToString(CultureInfo.InvariantCulture) + " 上有地标（Landmark）：默认拒绝；可显式 AllowDropLandmarks");
                        }
                    }
                    else if (newId != oldId)
                    {
                        PlanetTile newKey = new PlanetTile(newId, layer);
                        if (landmarks.landmarks.ContainsKey(newKey))
                        {
                            issues.Add("地标迁移冲突：旧键 " + key + " 要迁到 " + newKey + "，但目标键已有地标");
                        }
                        else
                        {
                            plan.Landmarks.Add(new LandmarkMove { OldKey = key, NewKey = newKey, Landmark = landmarks.landmarks[key], Dropped = false });
                        }
                    }
                }
            }

            // ③ 被删格上的 feature（WorldFeature 引用）
            for (int oldId = 0; oldId < oldCount; oldId++)
            {
                if (remap.MapOld(oldId) >= 0)
                {
                    continue;
                }
                Tile? oldTile = snapshot.OldTileOrder[oldId];
                if (oldTile == null || oldTile.feature == null)
                {
                    continue;
                }
                TileRemovalDisposition? disposition = dispositions.TryGetValue(oldId, out TileRemovalDisposition? d) ? d : null;
                if (disposition != null && disposition.AllowDropFeatures)
                {
                    plan.FeatureDrops.Add(oldId);
                }
                else
                {
                    issues.Add("被删格 #" + oldId.ToString(CultureInfo.InvariantCulture) + " 上有 feature（WorldFeature uniqueID="
                        + oldTile.feature.uniqueID.ToString(CultureInfo.InvariantCulture) + "）：默认拒绝；可显式 AllowDropFeatures");
                }
            }

            // ④ 当前选中格：被搬 → 映到新 id；被删 → Invalid（直接写私有字段，不触 SelectedLayer 切换）
            WorldSelector? selector = Find.WorldSelector;
            if (selector != null)
            {
                PlanetTile selected = selector.SelectedTile;
                if (selected.Valid && selected.tileId >= 0 && selected.tileId < oldCount)
                {
                    if (ReferenceEquals(selected.Layer, layer))
                    {
                        int newId = remap.MapOld(selected.tileId);
                        if (newId != selected.tileId)
                        {
                            plan.SelectedTileChanged = true;
                            plan.OldSelectedTile = selected;
                            plan.NewSelectedTile = newId >= 0 ? new PlanetTile(newId, layer) : PlanetTile.Invalid;
                        }
                    }
                }
            }

            return plan;
        }

        private static Dictionary<int, TileRemovalDisposition> CollectDispositions(PlanetTileBatch batch, int oldCount)
        {
            Dictionary<int, TileRemovalDisposition> dispositions = new Dictionary<int, TileRemovalDisposition>();
            IReadOnlyList<PlanetTileOp> operations = batch.Operations;
            for (int i = 0; i < operations.Count; i++)
            {
                PlanetTileOp op = operations[i];
                if (op.Kind != PlanetTileOpKind.Remove)
                {
                    continue;
                }
                if (op.Disposition == null)
                {
                    continue;
                }
                if (op.Handle.IsExisting)
                {
                    int oldId = op.Handle.Value;
                    if (oldId >= 0 && oldId < oldCount)
                    {
                        dispositions[oldId] = op.Disposition;
                    }
                }
            }
            return dispositions;
        }

        private static bool TryResolveHandle(TileIdRemap remap, TileHandle handle, out int newId)
        {
            if (handle.IsExisting)
            {
                return remap.TryMapOld(handle.Value, out newId);
            }
            return remap.TryMapAdded(handle, out newId);
        }

        /// <summary>
        /// 把 WorldObject 的 Tile 改成 <paramref name="newTile"/>。
        /// 一般走原版 <c>WorldObject.Tile</c> setter（自带 DirtyTile / 渲染通知 / PositionChanged）。
        /// 但 setter 里有 <c>previous.Tile.Layer.FastTileFinder.DirtyTile(previous)</c>：当 previous 的旧格在**覆写后的层**里
        /// 已不存在（被搬的末格 = 旧末 id；或末尾被删格 ≥ 新格数）时 <c>layer[previous]</c> 返回 null ⇒ 原版 setter 会 NRE。
        /// 这种情形改为：直接写私有 <c>tile</c> 字段 → Spawned 时通知静态对象位置已变 → 反射调 <c>PositionChanged(previous, current)</c>
        /// （新层的 finder 是新建且 cacheDirty=true，两次 DirtyTile 本就是空操作）。
        /// </summary>
        private static void MoveWorldObject(WorldObject obj, PlanetTile newTile)
        {
            PlanetTile previous = obj.Tile;
            if (previous == newTile)
            {
                return;
            }
            int newCount = newTile.Layer.TilesCount;
            if (previous.tileId < 0 || previous.tileId < newCount)
            {
                obj.Tile = newTile;
                return;
            }
            PlanetLayerReflection.WorldObjectTileField.SetValue(obj, newTile);
            if (obj.Spawned)
            {
                Find.World.renderer.Notify_StaticWorldObjectPosChanged();
            }
            PlanetLayerReflection.InvokeWorldObjectPositionChanged(obj, previous, newTile);
        }

        private static void ApplyBuiltInReferences(PlanetLayer layer, ReferencePlan plan)
        {
            WorldLandmarks? landmarks = Find.World != null ? Find.World.landmarks : null;
            for (int i = 0; i < plan.Objects.Count; i++)
            {
                ObjectMove move = plan.Objects[i];
                MoveWorldObject(move.Object, new PlanetTile(move.NewId, layer));
            }
            if (landmarks != null && landmarks.landmarks != null)
            {
                for (int i = 0; i < plan.Landmarks.Count; i++)
                {
                    LandmarkMove move = plan.Landmarks[i];
                    if (move.Dropped)
                    {
                        landmarks.landmarks.Remove(move.OldKey);
                    }
                    else
                    {
                        Landmark? landmark = move.Landmark;
                        landmarks.landmarks.Remove(move.OldKey);
                        if (landmark != null)
                        {
                            landmarks.landmarks[move.NewKey] = landmark;
                        }
                    }
                }
            }
            if (plan.SelectedTileChanged)
            {
                PlanetLayerReflection.SelectedTileField.SetValue(Find.WorldSelector, plan.NewSelectedTile);
            }
        }

        /// <summary>R1b：逆迁移内置引用（仅当本次确实迁移过）。逆序：选中格 → 地标 → 对象（对象最后，用旧尺寸的 finder）。</summary>
        private static List<string> UndoBuiltInReferences(PlanetLayer layer, ReferencePlan plan)
        {
            List<string> issues = new List<string>();
            WorldLandmarks? landmarks = Find.World != null ? Find.World.landmarks : null;
            if (plan.SelectedTileChanged)
            {
                PlanetLayerReflection.SelectedTileField.SetValue(Find.WorldSelector, plan.OldSelectedTile);
            }
            if (landmarks != null && landmarks.landmarks != null)
            {
                for (int i = plan.Landmarks.Count - 1; i >= 0; i--)
                {
                    LandmarkMove move = plan.Landmarks[i];
                    if (move.Dropped)
                    {
                        if (move.Landmark != null)
                        {
                            landmarks.landmarks[move.OldKey] = move.Landmark;
                        }
                    }
                    else
                    {
                        if (move.Landmark != null)
                        {
                            landmarks.landmarks.Remove(move.NewKey);
                            landmarks.landmarks[move.OldKey] = move.Landmark;
                        }
                    }
                }
            }
            for (int i = plan.Objects.Count - 1; i >= 0; i--)
            {
                ObjectMove move = plan.Objects[i];
                MoveWorldObject(move.Object, move.OldTile);
            }
            return issues;
        }

        /// <summary>R1b 核对：内置引用必须逐项回到旧值。</summary>
        private static List<string> VerifyBuiltInRestored(PlanetLayer layer, ReferencePlan plan)
        {
            List<string> issues = new List<string>();
            WorldLandmarks? landmarks = Find.World != null ? Find.World.landmarks : null;
            for (int i = 0; i < plan.Objects.Count; i++)
            {
                ObjectMove move = plan.Objects[i];
                PlanetTile now = move.Object.Tile;
                if (now.tileId != move.OldTile.tileId || !ReferenceEquals(now.Layer, layer))
                {
                    issues.Add("R1b：WorldObject " + DescribeObject(move.Object) + " 的 Tile 未回到旧值（现 " + now + "，旧 " + move.OldTile + "）");
                }
            }
            if (landmarks != null && landmarks.landmarks != null)
            {
                for (int i = 0; i < plan.Landmarks.Count; i++)
                {
                    LandmarkMove move = plan.Landmarks[i];
                    if (move.Dropped)
                    {
                        if (!landmarks.landmarks.ContainsKey(move.OldKey))
                        {
                            issues.Add("R1b：被移除的地标键 " + move.OldKey + " 未恢复");
                        }
                    }
                    else
                    {
                        if (!landmarks.landmarks.ContainsKey(move.OldKey))
                        {
                            issues.Add("R1b：地标旧键 " + move.OldKey + " 未恢复");
                        }
                        if (landmarks.landmarks.ContainsKey(move.NewKey))
                        {
                            issues.Add("R1b：地标新键 " + move.NewKey + " 未清除");
                        }
                    }
                }
            }
            if (plan.SelectedTileChanged)
            {
                PlanetTile selected = Find.WorldSelector != null ? Find.WorldSelector.SelectedTile : PlanetTile.Invalid;
                if (!(selected == plan.OldSelectedTile))
                {
                    issues.Add("R1b：选中格未恢复（现 " + selected + "，旧 " + plan.OldSelectedTile + "）");
                }
            }
            return issues;
        }

        /// <summary>
        /// R1b：逆迁移引用 —— 先内置（对象/地标/选中格），再统一执行 log 里登记的 undo（逆序），
        /// 最后按登记逆序调用各迁移器的 <see cref="ITileReferenceMigrator.RollbackReferences"/>，并核对内置引用回到旧值。
        /// </summary>
        private static List<string> UndoReferences(PlanetLayer layer, ReferencePlan? plan, TileReferenceChangeLog? log,
            ITileReferenceMigrator[] migrators, PlanetTileEditReferenceContext context)
        {
            List<string> issues = new List<string>();
            if (plan != null)
            {
                try
                {
                    issues.AddRange(UndoBuiltInReferences(layer, plan));
                }
                catch (Exception ex)
                {
                    issues.Add("内置引用逆迁移抛异常：" + Describe(ex));
                }
            }
            if (log != null)
            {
                try
                {
                    log.UndoAll();
                }
                catch (Exception ex)
                {
                    issues.Add("ReferenceChangeLog.UndoAll 抛异常：" + Describe(ex));
                }
            }
            for (int i = migrators.Length - 1; i >= 0; i--)
            {
                try
                {
                    migrators[i].RollbackReferences(context, log ?? new TileReferenceChangeLog());
                }
                catch (Exception ex)
                {
                    issues.Add("迁移器 " + migrators[i].Id + " 的 RollbackReferences 抛异常：" + Describe(ex));
                }
            }
            if (log != null && log.Count != 0)
            {
                issues.Add("ReferenceChangeLog 仍有 " + log.Count.ToString(CultureInfo.InvariantCulture) + " 条未撤销");
            }
            if (plan != null)
            {
                issues.AddRange(VerifyBuiltInRestored(layer, plan));
            }
            return issues;
        }

        private static string DescribeObject(WorldObject obj)
            => obj.GetType().Name + " #" + obj.ID.ToString(CultureInfo.InvariantCulture) + "「" + obj.Label + "」";

        private static string DescribeObjectSafe(WorldObject obj)
        {
            try
            {
                return DescribeObject(obj);
            }
            catch (Exception)
            {
                return obj.GetType().Name + " #" + obj.ID.ToString(CultureInfo.InvariantCulture);
            }
        }

        // ── 失败路径 ──

        /// <summary>S0/S1/PRE 失败：层一点没动 → 直接 Diagnostics.Error（转失败结果）。</summary>
        private static PlanetTileEditResult FailWithoutRollback(string step, PlanetLayer layer, string h0, string h1,
            List<string> issues, List<string> trace, string code)
        {
            trace.Add(Step(step, layer, false, CurrentHash(layer), issues.Count > 0 ? issues[0] : "失败"));
            ReportError(code, issues);
            return new PlanetTileEditResult(false, step, h0, h1, string.Empty, step + " 失败（层未改动）", issues.ToArray(), trace.ToArray(), null);
        }

        /// <summary>
        /// 已动层后的失败：回滚 —— R1 换回旧对象（校验 hash==H0）→ R1b 逆迁移引用 → R2 外部影子 → R3 终检；
        /// 回滚成功 → 参与者 OnAfterRollback → Diagnostics.Error（转失败结果）；回滚失败 → Diagnostics.Fatal + 抛。
        /// </summary>
        private static PlanetTileEditResult FailAndRollback(PlanetLayer layer, PlanetLayerSnapshot snapshot, PlanetLayerPrepared? prepared,
            string step, string h0, string h1, List<string> issues, List<string> trace,
            ReferencePlan? plan, TileReferenceChangeLog? referenceLog, ITileReferenceMigrator[] migrators,
            IPlanetTileEditParticipant[] participants, PlanetTileEditReferenceContext context)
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

                // R1b：逆迁移引用（层已恢复旧尺寸/旧 finder ⇒ WorldObject.Tile setter 的 DirtyTile 安全）
                if (plan != null || referenceLog != null || migrators.Length > 0)
                {
                    List<string> refIssues = UndoReferences(layer, plan, referenceLog, migrators, context);
                    rollbackIssues.AddRange(refIssues);
                    trace.Add(Step("R1b", layer, refIssues.Count == 0, "引用", refIssues.Count == 0 ? "逆迁移引用" : refIssues[0]));
                }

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

            // 参与者：回滚完成后通知（抛异常 = 回滚失败）
            if (rollbackOk)
            {
                for (int i = 0; i < participants.Length; i++)
                {
                    try
                    {
                        participants[i].OnAfterRollback(context);
                    }
                    catch (Exception ex)
                    {
                        rollbackIssues.Add("参与者 OnAfterRollback 抛异常：" + Describe(ex));
                        rollbackOk = false;
                    }
                }
            }

            if (rollbackOk)
            {
                issues.Add("已回滚并校验：R1/R1b/R2/R3 通过，Hash==H0（" + h0 + "）");
                ReportError("Edit" + step, issues);
                return new PlanetTileEditResult(false, step, h0, h1, string.Empty, "失败并已回滚到 H0", issues.ToArray(), trace.ToArray(), null);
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
