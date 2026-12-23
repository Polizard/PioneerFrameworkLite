// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：81cd76b
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 编辑日志里的句柄引用：已有格 = 该步**源状态**的旧 tileId；新增格 = 该步里第几个 AddTile（0 起）。
    /// 纯数据（文本形如 <c>e12</c> / <c>a0</c>）。
    /// </summary>
    public readonly struct PlanetTileHandleRef : IEquatable<PlanetTileHandleRef>
    {
        public bool IsAdded { get; }
        public int Value { get; }

        private PlanetTileHandleRef(bool isAdded, int value)
        {
            IsAdded = isAdded;
            Value = value;
        }

        public static PlanetTileHandleRef Existing(int sourceTileId) => new PlanetTileHandleRef(false, sourceTileId);

        public static PlanetTileHandleRef Added(int addIndex) => new PlanetTileHandleRef(true, addIndex);

        public bool Equals(PlanetTileHandleRef other) => IsAdded == other.IsAdded && Value == other.Value;

        public override bool Equals(object? obj) => obj is PlanetTileHandleRef other && Equals(other);

        public override int GetHashCode() => (IsAdded ? 397 : 17) ^ Value;

        public override string ToString()
            => (IsAdded ? "a" : "e") + Value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 编辑日志里记录的操作种类：几何/邻接/句柄映射；P-3 起还记 **UpdateTag**（UpdateTile 改 tag 时）与 Add 的 Tag。
    /// UpdateTile 只改其它逐格数据（biome/海拔/…）仍不记（原版数组保存）。
    /// </summary>
    public enum PlanetTileRecordedOpKind
    {
        /// <summary>AddTile(shape)（新增格的逐格数据由原版数组按最终下标保存/读回，不进日志）。</summary>
        Add,
        /// <summary>RemoveTile(handle)（交换删除：末格填洞）。</summary>
        Remove,
        /// <summary>ReshapeTile(handle, shape)。</summary>
        Reshape,
        /// <summary>SetNeighbors(handle, list)（<c>Neighbors == null</c> 表示恢复自动推导）。</summary>
        SetNeighbors,
        /// <summary>P-3：UpdateTile 改 tag（<c>Tag</c> = 新 tag；只记 tag 实际变化）。</summary>
        UpdateTag,
    }

    /// <summary>
    /// 一条被记录的几何操作。顶点是**世界单位**的位精确 float（TileShape 在米制下构造后按 batch.UnitsPerMeter 换算过的结果），
    /// 重放时用 UnitsPerMeter = 1.0 构造 TileShape（×1.0 位不变）。
    /// </summary>
    public sealed class PlanetTileOpRecord
    {
        public PlanetTileRecordedOpKind Kind { get; init; }
        public PlanetTileHandleRef Handle { get; init; }
        /// <summary>Add / Reshape：世界单位顶点（其它操作为 null）。</summary>
        public IReadOnlyList<TileVec3>? Vertices { get; init; }
        /// <summary>SetNeighbors：显式邻居句柄列表；null = 自动（其它操作为 null）。</summary>
        public IReadOnlyList<PlanetTileHandleRef>? Neighbors { get; init; }
        /// <summary>P-3：Add = 新格 tag；UpdateTag = 改后的 tag；其它操作 null（= 默认/不适用）。</summary>
        public string? Tag { get; init; }
    }

    /// <summary>一次成功 Apply 的几何操作序列（一步 = 一批 = 一个事务）。</summary>
    public sealed class PlanetTileEditStep
    {
        public List<PlanetTileOpRecord> Ops { get; } = new List<PlanetTileOpRecord>();
    }

    /// <summary>
    /// 一层的持久化记录（`pflLayerTiles` 的内容；相对**原版基线几何**的编辑日志）：
    /// 基线 = 原版 <c>InitializeLayer()</c> 用存档里的 radius/subdivisions/viewAngle/viewCenter 重新生成的几何；
    /// <see cref="Steps"/> 按提交顺序累积（每次成功 Apply 追加一步；回滚/失败不改日志；未编辑层没有记录）。
    /// 重放 = 在基线状态上按序对每步建 <see cref="PlanetTileBatch"/>（UnitsPerMeter=1.0）并跑 <see cref="PlanetTileDraft.Apply"/>。
    /// 逐格数据（biome/海拔/…/道路河流）不重复存：原版 SurfaceLayer 的 16 个数组按最终下标保存/读回。
    /// </summary>
    public sealed class PlanetLayerTilesLog
    {
        /// <summary>v2（P-3）：Add 末尾追加 tag 字段；新增 UpdateTag 操作（"T"）。v1 仍可读（无 tag = 全部默认 tag）。保存一律写 v2。</summary>
        public const int CurrentVersion = 2;

        /// <summary>日志版本（追加式演化；未知版本 → 拒绝读入，不猜）。</summary>
        public int Version { get; init; } = CurrentVersion;

        /// <summary>原版基线几何的格数。</summary>
        public int BaseCount { get; init; }

        /// <summary>日志重放后的最终格数。</summary>
        public int FinalCount { get; init; }

        /// <summary>最终几何指纹（几何数组 + averageTileSize）。</summary>
        public string GeometryHash { get; init; } = string.Empty;

        /// <summary>最终状态指纹（几何 + 身份 + 逐格数据；**按原版存档往返量化后的形态**计算，见 <see cref="PlanetTileRoundTrip"/>）。</summary>
        public string StateHash { get; init; } = string.Empty;

        /// <summary>最终 averageTileSize 的 float 位模式（与重放结果逐位比对）。</summary>
        public int AverageTileSizeBits { get; init; }

        public List<PlanetTileEditStep> Steps { get; init; } = new List<PlanetTileEditStep>();
    }

    /// <summary>编辑日志的记录与重放（纯逻辑）。</summary>
    public static class PlanetTileEditLog
    {
        /// <summary>
        /// 旧入口：从批次里录 Add/Remove/Reshape/SetNeighbors（Add 带上 Tag；UpdateTile 看不到结果 ⇒ 不记改 tag）。
        /// 没有任何可记录操作 ⇒ 返回 null。
        /// </summary>
        public static PlanetTileEditStep? RecordStep(PlanetTileBatch batch)
            => RecordStep(batch, null, null, null);

        /// <summary>
        /// P-3 入口（EditService 用）：除几何操作外，对每个 UpdateTile 操作经 <paramref name="remap"/> 找到最终格，
        /// 比较改前 tag（已有格取 <paramref name="sourceState"/>；本批新增格取此前记录的最新 tag）与
        /// <paramref name="resultState"/> 里的最终 tag；不同则记一条 <see cref="PlanetTileRecordedOpKind.UpdateTag"/>。
        /// 只改非 tag 数据的 UpdateTile 仍不记（返回 null）。<paramref name="remap"/>/<paramref name="resultState"/> 为 null 时退化为旧语义。
        /// </summary>
        public static PlanetTileEditStep? RecordStep(PlanetTileBatch batch, PlanetLayerState? sourceState, TileIdRemap? remap, PlanetLayerState? resultState)
        {
            if (batch == null)
            {
                throw new ArgumentNullException(nameof(batch));
            }
            double units = batch.UnitsPerMeter;
            PlanetTileEditStep step = new PlanetTileEditStep();
            Dictionary<int, int> addIndexBySequence = new Dictionary<int, int>();
            Dictionary<int, string> addedTags = new Dictionary<int, string>();
            int addCount = 0;
            IReadOnlyList<PlanetTileOp> operations = batch.Operations;
            for (int i = 0; i < operations.Count; i++)
            {
                PlanetTileOp op = operations[i];
                switch (op.Kind)
                {
                    case PlanetTileOpKind.Add:
                    {
                        int addIndex = addCount++;
                        if (op.Handle.IsAdded)
                        {
                            addIndexBySequence[op.Handle.AddedSequence] = addIndex;
                        }
                        string tag = op.Init != null && op.Init.Tag != null ? op.Init.Tag : PlanetTileTags.Default;
                        if (op.Handle.IsAdded)
                        {
                            addedTags[op.Handle.AddedSequence] = tag;
                        }
                        TileVec3[] world = op.Shape!.ToWorldVertices(units);
                        step.Ops.Add(new PlanetTileOpRecord
                        {
                            Kind = PlanetTileRecordedOpKind.Add,
                            Handle = PlanetTileHandleRef.Added(addIndex),
                            Vertices = world,
                            Tag = tag,
                        });
                        break;
                    }
                    case PlanetTileOpKind.Remove:
                        step.Ops.Add(new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.Remove, Handle = MapHandle(op.Handle, addIndexBySequence) });
                        break;
                    case PlanetTileOpKind.Reshape:
                        step.Ops.Add(new PlanetTileOpRecord
                        {
                            Kind = PlanetTileRecordedOpKind.Reshape,
                            Handle = MapHandle(op.Handle, addIndexBySequence),
                            Vertices = op.Shape!.ToWorldVertices(units),
                        });
                        break;
                    case PlanetTileOpKind.SetNeighbors:
                    {
                        PlanetTileHandleRef[]? neighbors = null;
                        if (op.Neighbors != null)
                        {
                            neighbors = new PlanetTileHandleRef[op.Neighbors.Length];
                            for (int k = 0; k < neighbors.Length; k++)
                            {
                                neighbors[k] = MapHandle(op.Neighbors[k], addIndexBySequence);
                            }
                        }
                        step.Ops.Add(new PlanetTileOpRecord
                        {
                            Kind = PlanetTileRecordedOpKind.SetNeighbors,
                            Handle = MapHandle(op.Handle, addIndexBySequence),
                            Neighbors = neighbors,
                        });
                        break;
                    }
                    case PlanetTileOpKind.Update:
                    {
                        if (remap == null || resultState == null)
                        {
                            break; // 旧入口：看不到 UpdateTile 的结果，只改逐格数据不记
                        }
                        int newId;
                        bool mapped;
                        string oldTag;
                        if (op.Handle.IsExisting)
                        {
                            mapped = remap.TryMapOld(op.Handle.Value, out newId);
                            oldTag = sourceState != null && op.Handle.Value >= 0 && op.Handle.Value < sourceState.Cells.Count
                                     && sourceState.Cells[op.Handle.Value] != null
                                ? (sourceState.Cells[op.Handle.Value].Tag ?? PlanetTileTags.Default)
                                : PlanetTileTags.Default;
                        }
                        else
                        {
                            mapped = remap.TryMapAdded(op.Handle, out newId);
                            oldTag = addedTags.TryGetValue(op.Handle.AddedSequence, out string? known) ? known : PlanetTileTags.Default;
                        }
                        if (!mapped || newId < 0 || newId >= resultState.Cells.Count || resultState.Cells[newId] == null)
                        {
                            break;
                        }
                        string newTag = resultState.Cells[newId].Tag ?? PlanetTileTags.Default;
                        if (!string.Equals(oldTag, newTag, StringComparison.Ordinal))
                        {
                            step.Ops.Add(new PlanetTileOpRecord
                            {
                                Kind = PlanetTileRecordedOpKind.UpdateTag,
                                Handle = MapHandle(op.Handle, addIndexBySequence),
                                Tag = newTag,
                            });
                            if (op.Handle.IsAdded)
                            {
                                addedTags[op.Handle.AddedSequence] = newTag;
                            }
                        }
                        break;
                    }
                    default:
                        throw new InvalidOperationException("未知的 PlanetTileOpKind：" + op.Kind);
                }
            }
            return step.Ops.Count == 0 ? null : step;
        }

        private static PlanetTileHandleRef MapHandle(TileHandle handle, Dictionary<int, int> addIndexBySequence)
        {
            if (handle.IsExisting)
            {
                return PlanetTileHandleRef.Existing(handle.Value);
            }
            if (!addIndexBySequence.TryGetValue(handle.AddedSequence, out int index))
            {
                throw new InvalidOperationException("批次句柄 " + handle + " 不是本步的 AddTile 产生的（无法记录）");
            }
            return PlanetTileHandleRef.Added(index);
        }

        /// <summary>
        /// 在 <paramref name="baseline"/> 上按序重放各步（每步一个 UnitsPerMeter=1.0 的批次，走同一套 <see cref="PlanetTileDraft.Apply"/>）。
        /// 成功返回最终状态；失败返回 null 并把原因写进 <paramref name="error"/>（不抛）。
        /// </summary>
        public static PlanetLayerState? Replay(PlanetLayerState baseline, IReadOnlyList<PlanetTileEditStep> steps, out string error)
        {
            error = string.Empty;
            if (baseline == null)
            {
                throw new ArgumentNullException(nameof(baseline));
            }
            if (steps == null)
            {
                throw new ArgumentNullException(nameof(steps));
            }
            PlanetLayerState current = baseline;
            for (int s = 0; s < steps.Count; s++)
            {
                PlanetTileEditStep step = steps[s];
                PlanetTileBatch batch = new PlanetTileBatch(current, 1.0);
                Dictionary<int, TileHandle> added = new Dictionary<int, TileHandle>();
                try
                {
                    for (int o = 0; o < step.Ops.Count; o++)
                    {
                        PlanetTileOpRecord record = step.Ops[o];
                        switch (record.Kind)
                        {
                            case PlanetTileRecordedOpKind.Add:
                            {
                                TileInit init = new TileInit { Tag = record.Tag ?? PlanetTileTags.Default };
                                TileHandle handle = batch.AddTile(new TileShape(record.Vertices ?? Array.Empty<TileVec3>()), init);
                                added[record.Handle.Value] = handle;
                                break;
                            }
                            case PlanetTileRecordedOpKind.UpdateTag:
                            {
                                TileHandle handle = ResolveHandle(record.Handle, batch, added);
                                string tag = record.Tag ?? PlanetTileTags.Default;
                                batch.UpdateTile(handle, edited => edited.Tag = tag);
                                break;
                            }
                            case PlanetTileRecordedOpKind.Remove:
                                batch.RemoveTile(ResolveHandle(record.Handle, batch, added));
                                break;
                            case PlanetTileRecordedOpKind.Reshape:
                                batch.ReshapeTile(ResolveHandle(record.Handle, batch, added), new TileShape(record.Vertices ?? Array.Empty<TileVec3>()));
                                break;
                            case PlanetTileRecordedOpKind.SetNeighbors:
                            {
                                TileHandle handle = ResolveHandle(record.Handle, batch, added);
                                if (record.Neighbors == null)
                                {
                                    batch.SetNeighbors(handle, null);
                                }
                                else
                                {
                                    TileHandle[] list = new TileHandle[record.Neighbors.Count];
                                    for (int k = 0; k < list.Length; k++)
                                    {
                                        list[k] = ResolveHandle(record.Neighbors[k], batch, added);
                                    }
                                    batch.SetNeighbors(handle, list);
                                }
                                break;
                            }
                            default:
                                error = "第 " + s.ToString(CultureInfo.InvariantCulture) + " 步第 " + o.ToString(CultureInfo.InvariantCulture) + " 条操作种类未知";
                                return null;
                        }
                    }
                }
                catch (Exception ex)
                {
                    error = "第 " + s.ToString(CultureInfo.InvariantCulture) + " 步记录无法解释：" + ex.GetType().Name + ": " + ex.Message;
                    return null;
                }
                PlanetTileDraftResult draft = PlanetTileDraft.Apply(batch);
                if (!draft.Success || draft.State == null)
                {
                    StringBuilder sb = new StringBuilder("第 " + s.ToString(CultureInfo.InvariantCulture) + " 步重放失败（" + draft.Errors.Count + " 项）：");
                    for (int e = 0; e < draft.Errors.Count && e < 8; e++)
                    {
                        if (e > 0)
                        {
                            sb.Append(" | ");
                        }
                        sb.Append(draft.Errors[e].ToString());
                    }
                    error = sb.ToString();
                    return null;
                }
                current = draft.State;
            }
            return current;
        }

        private static TileHandle ResolveHandle(PlanetTileHandleRef handleRef, PlanetTileBatch batch, Dictionary<int, TileHandle> added)
        {
            if (handleRef.IsAdded)
            {
                if (!added.TryGetValue(handleRef.Value, out TileHandle handle))
                {
                    throw new InvalidOperationException("引用了本步尚不存在的 Add#" + handleRef.Value);
                }
                return handle;
            }
            return batch.HandleFor(handleRef.Value);
        }
    }

    /// <summary>
    /// `pflLayerTiles` 字段的文本编解码（版本化；纯 ASCII；float 用 8 位十六进制位模式 → 存读逐位不丢）。
    ///
    /// schema（v1，字段以 <c>|</c> 分隔，只允许在末尾追加新字段）：
    /// <code>
    /// payload   = version "|" baseCount "|" finalCount "|" geometryHash "|" stateHash "|" avgBitsHex "|" stepCount "|" stepsJoined
    /// stepsJoined = step ("#" step)*            （stepCount=0 时为空）
    /// step      = op (";" op)*
    /// op        = "A," addedRef "," n "," x0 "," y0 "," z0 "," x1 ",...   （n 个顶点，每个 3 个 8 位十六进制 float 位模式）
    ///           | "S," handleRef "," n "," x0 ",..."
    ///           | "R," handleRef
    ///           | "N," handleRef ",auto"
    ///           | "N," handleRef ",list," count ("," handleRef)*
    /// handleRef = "e" sourceTileId | "a" addIndex
    /// avgBitsHex = BitConverter.SingleToInt32Bits(averageTileSize).ToString("X8")
    /// </code>
    /// </summary>
    public static class PlanetTileEditLogCodec
    {
        private const char FieldSep = '|';
        private const char StepSep = '#';
        private const char OpSep = ';';
        private const char ValueSep = ',';

        public static string Encode(PlanetLayerTilesLog log)
        {
            if (log == null)
            {
                throw new ArgumentNullException(nameof(log));
            }
            StringBuilder sb = new StringBuilder();
            sb.Append(log.Version.ToString(CultureInfo.InvariantCulture)).Append(FieldSep);
            sb.Append(log.BaseCount.ToString(CultureInfo.InvariantCulture)).Append(FieldSep);
            sb.Append(log.FinalCount.ToString(CultureInfo.InvariantCulture)).Append(FieldSep);
            sb.Append(log.GeometryHash).Append(FieldSep);
            sb.Append(log.StateHash).Append(FieldSep);
            sb.Append(log.AverageTileSizeBits.ToString("X8", CultureInfo.InvariantCulture)).Append(FieldSep);
            sb.Append(log.Steps.Count.ToString(CultureInfo.InvariantCulture)).Append(FieldSep);
            for (int s = 0; s < log.Steps.Count; s++)
            {
                if (s > 0)
                {
                    sb.Append(StepSep);
                }
                PlanetTileEditStep step = log.Steps[s];
                for (int o = 0; o < step.Ops.Count; o++)
                {
                    if (o > 0)
                    {
                        sb.Append(OpSep);
                    }
                    AppendOp(sb, step.Ops[o], log.Version);
                }
            }
            return sb.ToString();
        }

        private static void AppendOp(StringBuilder sb, PlanetTileOpRecord op, int version)
        {
            switch (op.Kind)
            {
                case PlanetTileRecordedOpKind.Add:
                    sb.Append('A').Append(ValueSep).Append(op.Handle.ToString()).Append(ValueSep).Append(op.Vertices!.Count.ToString(CultureInfo.InvariantCulture));
                    AppendVertices(sb, op.Vertices!);
                    if (version >= 2)
                    {
                        sb.Append(ValueSep).Append(EncodeTag(op.Tag ?? PlanetTileTags.Default));
                    }
                    break;
                case PlanetTileRecordedOpKind.Reshape:
                    sb.Append('S').Append(ValueSep).Append(op.Handle.ToString()).Append(ValueSep).Append(op.Vertices!.Count.ToString(CultureInfo.InvariantCulture));
                    AppendVertices(sb, op.Vertices!);
                    break;
                case PlanetTileRecordedOpKind.Remove:
                    sb.Append('R').Append(ValueSep).Append(op.Handle.ToString());
                    break;
                case PlanetTileRecordedOpKind.SetNeighbors:
                    sb.Append('N').Append(ValueSep).Append(op.Handle.ToString());
                    if (op.Neighbors == null)
                    {
                        sb.Append(ValueSep).Append("auto");
                    }
                    else
                    {
                        sb.Append(ValueSep).Append("list").Append(ValueSep).Append(op.Neighbors.Count.ToString(CultureInfo.InvariantCulture));
                        for (int k = 0; k < op.Neighbors.Count; k++)
                        {
                            sb.Append(ValueSep).Append(op.Neighbors[k].ToString());
                        }
                    }
                    break;
                case PlanetTileRecordedOpKind.UpdateTag:
                    if (version < 2)
                    {
                        throw new InvalidOperationException("v1 日志不能编码 UpdateTag 操作（需要 v2）");
                    }
                    sb.Append('T').Append(ValueSep).Append(op.Handle.ToString()).Append(ValueSep).Append(EncodeTag(op.Tag ?? PlanetTileTags.Default));
                    break;
                default:
                    throw new InvalidOperationException("未知的记录操作：" + op.Kind);
            }
        }

        private static void AppendVertices(StringBuilder sb, IReadOnlyList<TileVec3> vertices)
        {
            for (int v = 0; v < vertices.Count; v++)
            {
                TileVec3 p = vertices[v];
                sb.Append(ValueSep).Append(FloatBitsHex(p.X)).Append(ValueSep).Append(FloatBitsHex(p.Y)).Append(ValueSep).Append(FloatBitsHex(p.Z));
            }
        }

        private static string FloatBitsHex(float value) => BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture);

        private static string EncodeTag(string tag) => Convert.ToBase64String(Encoding.UTF8.GetBytes(tag ?? PlanetTileTags.Default));

        private static bool DecodeTag(string text, out string tag, out string error)
        {
            tag = PlanetTileTags.Default;
            error = string.Empty;
            if (text.Length == 0)
            {
                return true;
            }
            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(text);
            }
            catch (FormatException)
            {
                error = "tag 不是合法 Base64：" + text;
                return false;
            }
            try
            {
                tag = new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (ArgumentException)
            {
                error = "tag 不是合法 UTF-8";
                return false;
            }
            string reason;
            if (!PlanetTileTags.TryValidate(tag, out reason))
            {
                error = "tag 非法：" + reason;
                tag = PlanetTileTags.Default;
                return false;
            }
            return true;
        }

        /// <summary>解码；失败返回 false 并一次列全错误（不抛）。</summary>
        public static bool TryDecode(string payload, out PlanetLayerTilesLog? log, out List<string> errors)
        {
            log = null;
            errors = new List<string>();
            if (string.IsNullOrEmpty(payload))
            {
                errors.Add("payload 为空");
                return false;
            }
            string[] parts = payload.Split(FieldSep);
            if (parts.Length < 8)
            {
                errors.Add("字段数不足：需要 8 个，实际 " + parts.Length.ToString(CultureInfo.InvariantCulture));
                return false;
            }
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int version))
            {
                errors.Add("version 不是整数：" + parts[0]);
                return false;
            }
            if (version < 1 || version > PlanetLayerTilesLog.CurrentVersion)
            {
                errors.Add("不支持的日志版本 " + version.ToString(CultureInfo.InvariantCulture) + "（本程序只认 1.." + PlanetLayerTilesLog.CurrentVersion.ToString(CultureInfo.InvariantCulture) + "；v1=无 tag 旧日志按默认 tag 读，v2=带 tag）");
                return false;
            }
            if (!TryInt(parts[1], "baseCount", out int baseCount) || baseCount < 0)
            {
                errors.Add("baseCount 非法：" + parts[1]);
            }
            if (!TryInt(parts[2], "finalCount", out int finalCount) || finalCount < 0)
            {
                errors.Add("finalCount 非法：" + parts[2]);
            }
            string geometryHash = parts[3];
            string stateHash = parts[4];
            if (!IsHash(geometryHash))
            {
                errors.Add("geometryHash 格式非法：" + geometryHash);
            }
            if (!IsHash(stateHash))
            {
                errors.Add("stateHash 格式非法：" + stateHash);
            }
            if (!int.TryParse(parts[5], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int avgBits))
            {
                errors.Add("avgBits 非法：" + parts[5]);
            }
            if (!TryInt(parts[6], "stepCount", out int stepCount) || stepCount < 0)
            {
                errors.Add("stepCount 非法：" + parts[6]);
            }
            if (errors.Count > 0)
            {
                return false;
            }
            List<PlanetTileEditStep> steps = new List<PlanetTileEditStep>();
            string stepsJoined = parts[7];
            if (stepCount == 0)
            {
                if (stepsJoined.Length != 0)
                {
                    errors.Add("stepCount=0 但 steps 非空");
                }
            }
            else
            {
                string[] stepTexts = stepsJoined.Split(StepSep);
                if (stepTexts.Length != stepCount)
                {
                    errors.Add("stepCount=" + stepCount.ToString(CultureInfo.InvariantCulture) + " 但实际步骤数=" + stepTexts.Length.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    for (int s = 0; s < stepTexts.Length; s++)
                    {
                        PlanetTileEditStep step = new PlanetTileEditStep();
                        string text = stepTexts[s];
                        if (text.Length == 0)
                        {
                            errors.Add("第 " + s.ToString(CultureInfo.InvariantCulture) + " 步为空");
                            continue;
                        }
                        string[] opTexts = text.Split(OpSep);
                        for (int o = 0; o < opTexts.Length; o++)
                        {
                            PlanetTileOpRecord? record = DecodeOp(opTexts[o], version, out string opError);
                            if (record == null)
                            {
                                errors.Add("第 " + s.ToString(CultureInfo.InvariantCulture) + " 步第 " + o.ToString(CultureInfo.InvariantCulture) + " 条操作非法：" + opError);
                            }
                            else
                            {
                                step.Ops.Add(record);
                            }
                        }
                        steps.Add(step);
                    }
                }
            }
            if (errors.Count > 0)
            {
                return false;
            }
            log = new PlanetLayerTilesLog
            {
                Version = version,
                BaseCount = baseCount,
                FinalCount = finalCount,
                GeometryHash = geometryHash,
                StateHash = stateHash,
                AverageTileSizeBits = avgBits,
                Steps = steps,
            };
            return true;
        }

        private static PlanetTileOpRecord? DecodeOp(string text, int version, out string error)
        {
            error = string.Empty;
            string[] f = text.Split(ValueSep);
            if (f.Length == 0)
            {
                error = "空";
                return null;
            }
            switch (f[0])
            {
                case "A":
                case "S":
                {
                    if (f.Length < 4)
                    {
                        error = "字段不足";
                        return null;
                    }
                    if (!TryHandleRef(f[1], out PlanetTileHandleRef handle))
                    {
                        error = "handleRef 非法：" + f[1];
                        return null;
                    }
                    if (!TryInt(f[2], "vertexCount", out int n) || n < 0)
                    {
                        error = "vertexCount 非法：" + f[2];
                        return null;
                    }
                    bool isAdd = f[0] == "A";
                    int expected = 3 + n * 3 + (isAdd && version >= 2 ? 1 : 0);
                    if (f.Length != expected)
                    {
                        error = "字段数不符：期望 " + expected.ToString(CultureInfo.InvariantCulture) + "，实际 " + f.Length.ToString(CultureInfo.InvariantCulture)
                                + (isAdd && version >= 2 ? "（v2 Add 末尾必须带 tag 字段，空串=默认 tag）" : string.Empty);
                        return null;
                    }
                    TileVec3[] vertices = new TileVec3[n];
                    for (int v = 0; v < n; v++)
                    {
                        if (!TryFloatBits(f[3 + v * 3], out float x) || !TryFloatBits(f[4 + v * 3], out float y) || !TryFloatBits(f[5 + v * 3], out float z))
                        {
                            error = "顶点 " + v.ToString(CultureInfo.InvariantCulture) + " 的位模式非法";
                            return null;
                        }
                        vertices[v] = new TileVec3(x, y, z);
                    }
                    string tag = PlanetTileTags.Default;
                    if (isAdd && version >= 2)
                    {
                        if (!DecodeTag(f[3 + n * 3], out tag, out error))
                        {
                            return null;
                        }
                    }
                    return new PlanetTileOpRecord
                    {
                        Kind = isAdd ? PlanetTileRecordedOpKind.Add : PlanetTileRecordedOpKind.Reshape,
                        Handle = handle,
                        Vertices = vertices,
                        Tag = isAdd && version >= 2 ? tag : null,
                    };
                }
                case "T":
                {
                    if (version < 2)
                    {
                        error = "v1 日志不允许 UpdateTag 操作（T）";
                        return null;
                    }
                    if (f.Length != 3 || !TryHandleRef(f[1], out PlanetTileHandleRef handle))
                    {
                        error = "UpdateTag 字段非法（需要 T,handleRef,tag）";
                        return null;
                    }
                    if (!DecodeTag(f[2], out string tag, out error))
                    {
                        return null;
                    }
                    return new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.UpdateTag, Handle = handle, Tag = tag };
                }
                case "R":
                {
                    if (f.Length != 2 || !TryHandleRef(f[1], out PlanetTileHandleRef handle))
                    {
                        error = "Remove 字段非法";
                        return null;
                    }
                    return new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.Remove, Handle = handle };
                }
                case "N":
                {
                    if (f.Length < 3 || !TryHandleRef(f[1], out PlanetTileHandleRef handle))
                    {
                        error = "SetNeighbors 字段非法";
                        return null;
                    }
                    if (f[2] == "auto")
                    {
                        if (f.Length != 3)
                        {
                            error = "auto 之后不应再有字段";
                            return null;
                        }
                        return new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.SetNeighbors, Handle = handle, Neighbors = null };
                    }
                    if (f[2] != "list" || f.Length < 4)
                    {
                        error = "SetNeighbors 需要 auto 或 list";
                        return null;
                    }
                    if (!TryInt(f[3], "neighborCount", out int n) || n < 0 || f.Length != 4 + n)
                    {
                        error = "SetNeighbors 邻居数不符";
                        return null;
                    }
                    PlanetTileHandleRef[] neighbors = new PlanetTileHandleRef[n];
                    for (int k = 0; k < n; k++)
                    {
                        if (!TryHandleRef(f[4 + k], out neighbors[k]))
                        {
                            error = "邻居句柄非法：" + f[4 + k];
                            return null;
                        }
                    }
                    return new PlanetTileOpRecord { Kind = PlanetTileRecordedOpKind.SetNeighbors, Handle = handle, Neighbors = neighbors };
                }
                default:
                    error = "未知操作码：" + f[0];
                    return null;
            }
        }

        private static bool TryInt(string text, string name, out int value)
            => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

        private static bool TryFloatBits(string text, out float value)
        {
            value = 0f;
            if (text.Length != 8)
            {
                return false;
            }
            if (!int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int bits))
            {
                return false;
            }
            value = BitConverter.Int32BitsToSingle(bits);
            return true;
        }

        private static bool TryHandleRef(string text, out PlanetTileHandleRef handle)
        {
            handle = default;
            if (string.IsNullOrEmpty(text) || text.Length < 2)
            {
                return false;
            }
            if (!int.TryParse(text.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int value))
            {
                return false;
            }
            switch (text[0])
            {
                case 'e':
                    handle = PlanetTileHandleRef.Existing(value);
                    return true;
                case 'a':
                    handle = PlanetTileHandleRef.Added(value);
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsHash(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length != 16)
            {
                return false;
            }
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!hex)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
