// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：1784f9e
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// **纯逻辑**瓦片域（2026-11-27 剥离实验）：证明"瓦片链路"可以脱离 ringworld 复用。
    ///
    /// 实验边界（范围受控）：
    /// - 不创建 PlanetLayer / 地图 / 网格 / 任何引擎对象——只在内存里登记"实例存在 + 解析后的绝对值"；
    /// - 因此本文件与 Core 其余部分一样**零引擎引用**（无 Verse/UnityEngine/RimWorld），可直接进 Pure.Tests；
    /// - payload 认三个键（值可以是字面量，也可以是框架通用的表达式
    ///   `{"ref":"node.distance"}` / `{"op":"mul","args":[...]}`，由 <see cref="TileValues"/> 按
    ///   <see cref="TileEvalContext"/> 求值成**绝对数**）：
    ///     `count`（瓦片数，必填）
    ///     `seed`（默认 0）
    ///     `faces`（可选；面表 `{"id":0,"neighbors":[1,31]}`。给了就必须与 count 等长、
    ///              id 覆盖 0..count-1 且唯一、邻接双向对称；缺省 = 只按 count 做计数校验，
    ///              不校验邻接，兼容旧载荷）
    ///
    /// 与 ringworld 的关系：环域只作为范例；这里不复用它的任何相机/贴图/建层代码，
    /// 只复用框架契约（<see cref="ITileGenerator"/> / <see cref="ITileInstanceComparer"/> / 收据）。
    ///
    /// 放弃实验的删法：删本文件 + 注册处那一行 + 壳节点上的 tiles 声明即可（见
    /// `文档/巨构_瓦片逻辑剥离_方案.txt`）。
    /// </summary>
    public static class TestTileDomain
    {
        /// <summary>与 Def XML 里 `<generatorId>` 对齐的稳定 id。</summary>
        public const string GeneratorId = "pfl.tilegen.test";

        /// <summary>payload 缺少必填键（count）。</summary>
        public const string PayloadMissing = "TestTilePayloadMissing";

        /// <summary>payload 不是合法 JSON 对象。</summary>
        public const string PayloadInvalid = "TestTilePayloadInvalid";

        /// <summary>payload 里的值求值不成有限整数。</summary>
        public const string PayloadNotNumber = "TestTilePayloadNotNumber";

        /// <summary>
        /// 面表不合法（条数 ≠ count / id 重复或越界 / 邻接不对称 / 结构不对）。
        /// Detail 里写明是哪条 faces[i]。
        /// </summary>
        public const string FacesInvalid = "TestTileFacesInvalid";

        /// <summary>实例 id → 解析后的绝对值（这就是全部"实例"：一条内存记录）。</summary>
        private static readonly Dictionary<string, Values> Instances =
            new Dictionary<string, Values>(StringComparer.Ordinal);

        /// <summary>
        /// 解析后的绝对值。Canonical 是**规范化文本**：faces 按 id 升序、neighbors 升序，
        /// 收据/内存/Compare 都以它为准，所以同样的数据换个书写顺序判定结果不变。
        /// </summary>
        private readonly record struct Values(int Count, int Seed, string Canonical)
        {
            public string Encode() => Canonical;
        }

        /// <summary>一张面：id + 去重并升序的邻居（规范化后的形态）。</summary>
        private readonly struct Face
        {
            public readonly int Id;
            public readonly int[] Neighbors;

            public Face(int id, int[] neighbors)
            {
                Id = id;
                Neighbors = neighbors;
            }
        }

        /// <summary>当前登记在内存里的实例数（供诊断/测试；游戏里随时可重建）。</summary>
        public static int Count => Instances.Count;

        /// <summary>清空内存记录（测试隔离用；游戏里不需要调用）。</summary>
        public static void Reset() => Instances.Clear();

        /// <summary>
        /// 把声明 payload 解析成绝对值。表达式（ref/op）在这里按上下文求值——
        /// 写回数据体的 <see cref="TileGeneratorReceipt.ResolvedPayload"/> 必须是这个结果，不是模板。
        ///
        /// 兼容入口：只取 count/seed；面表错误同样以稳定错误码报出。
        /// </summary>
        public static bool TryResolve(string? payload, NodeTileDeclaration? declaration, NodeTileContext context,
                                      out int count, out int seed, out string error)
        {
            bool resolved = TryResolveInternal(payload, declaration, context,
                                               out Values values, out string code, out string detail);
            count = values.Count;
            seed = values.Seed;
            error = resolved ? "" : Join(code, detail);
            return resolved;
        }

        /// <summary>
        /// 解析 + 校验 + 规范化的唯一入口（Validate / Create / Compare 都走这里）。
        /// 失败时 <paramref name="code"/> 是稳定错误码，<paramref name="detail"/> 指出哪条。
        /// </summary>
        private static bool TryResolveInternal(string? payload, NodeTileDeclaration? declaration,
                                               NodeTileContext context, out Values values,
                                               out string code, out string detail)
        {
            values = default;
            code = "";
            detail = "";
            if (string.IsNullOrWhiteSpace(payload))
            {
                code = PayloadMissing;
                return false;
            }
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(payload!);
            }
            catch (JsonException)
            {
                code = PayloadInvalid;
                return false;
            }
            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    code = PayloadInvalid;
                    return false;
                }
                // 表达式上下文：只给测试域认识的键。新增键时同时改这里与本文件头注释。
                var eval = new TileEvalContext()
                    .Set("node.distance", declaration?.Distance ?? 0)
                    .Set("parent.bodyId", context.ParentBodyId);
                if (!TryReadNumber(root, "count", required: true, eval, out int count, out code, out detail))
                {
                    return false;
                }
                if (!TryReadNumber(root, "seed", required: false, eval, out int seed, out code, out detail))
                {
                    return false;
                }
                Face[]? faces = null;
                if (TryGetProperty(root, "faces", out JsonElement facesElement)
                    && !TryReadFaces(facesElement, count, out faces, out code, out detail))
                {
                    return false;
                }
                values = new Values(count, seed, Encode(count, seed, faces));
                return true;
            }
        }

        /// <summary>绝对值的规范形态（与 <see cref="TryResolve"/> 的输出一致，供对照日志用）。</summary>
        public static string AbsolutePayload(int count, int seed)
            => "{\"count\":" + count.ToString(CultureInfo.InvariantCulture)
               + ",\"seed\":" + seed.ToString(CultureInfo.InvariantCulture) + "}";

        private static bool TryReadNumber(JsonElement root, string key, bool required, TileEvalContext eval,
                                          out int value, out string code, out string detail)
        {
            value = 0;
            code = "";
            detail = "";
            if (!TryGetProperty(root, key, out JsonElement element))
            {
                if (!required)
                {
                    return true;
                }
                code = PayloadMissing;
                detail = key;
                return false;
            }
            TileValue? tileValue = ReadTileValue(element);
            if (tileValue == null)
            {
                code = PayloadInvalid;
                detail = key;
                return false;
            }
            if (!TileValues.TryEvaluateNumber(tileValue, eval, out double number, out string evalCode))
            {
                code = PayloadNotNumber;
                detail = key + ":" + evalCode;
                return false;
            }
            if (!double.IsFinite(number) || number < int.MinValue || number > int.MaxValue)
            {
                code = PayloadNotNumber;
                detail = key;
                return false;
            }
            value = (int)Math.Round(number, MidpointRounding.AwayFromZero);
            return true;
        }

        /// <summary>
        /// 解析并校验面表，产出按 id 升序、邻居升序去重的规范化数组。
        /// 任何一项不合法都返回 <see cref="FacesInvalid"/> + 具体条目（faces[i]）。
        /// </summary>
        private static bool TryReadFaces(JsonElement element, int count, out Face[]? faces,
                                         out string code, out string detail)
        {
            faces = null;
            code = "";
            detail = "";
            if (element.ValueKind != JsonValueKind.Array)
            {
                code = FacesInvalid;
                detail = "faces 不是数组";
                return false;
            }
            int length = element.GetArrayLength();
            if (length != count)
            {
                code = FacesInvalid;
                detail = "count=" + count.ToString(CultureInfo.InvariantCulture)
                         + " 但 faces 条数=" + length.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (count < 0)
            {
                // 负数 count 不可能等于任何数组长度；上面已拒，这里只是把防御写明白。
                code = FacesInvalid;
                detail = "count 为负";
                return false;
            }
            var byId = new Face[count];
            var entryOfId = new int[count];
            for (int i = 0; i < count; i++)
            {
                entryOfId[i] = -1;
            }
            int entry = 0;
            foreach (JsonElement item in element.EnumerateArray())
            {
                int at = entry++;
                if (item.ValueKind != JsonValueKind.Object)
                {
                    code = FacesInvalid;
                    detail = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "] 不是对象";
                    return false;
                }
                if (!TryGetProperty(item, "id", out JsonElement idElement) || !TryReadInt(idElement, out int id))
                {
                    code = FacesInvalid;
                    detail = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].id 不是整数";
                    return false;
                }
                if (id < 0 || id >= count)
                {
                    code = FacesInvalid;
                    detail = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].id="
                             + id.ToString(CultureInfo.InvariantCulture) + " 越界（合法范围 0.."
                             + (count - 1).ToString(CultureInfo.InvariantCulture) + "）";
                    return false;
                }
                if (entryOfId[id] >= 0)
                {
                    code = FacesInvalid;
                    detail = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].id="
                             + id.ToString(CultureInfo.InvariantCulture) + " 重复（faces["
                             + entryOfId[id].ToString(CultureInfo.InvariantCulture) + "] 已用过）";
                    return false;
                }
                entryOfId[id] = at;
                if (!TryGetProperty(item, "neighbors", out JsonElement neighborsElement)
                    || neighborsElement.ValueKind != JsonValueKind.Array)
                {
                    code = FacesInvalid;
                    detail = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].neighbors 不是数组";
                    return false;
                }
                // SortedSet = 去重 + 升序：规范化在这里一次完成。
                var neighbors = new SortedSet<int>();
                int neighborAt = 0;
                foreach (JsonElement neighborElement in neighborsElement.EnumerateArray())
                {
                    int n = neighborAt++;
                    if (!TryReadInt(neighborElement, out int neighbor))
                    {
                        code = FacesInvalid;
                        detail = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].neighbors["
                                 + n.ToString(CultureInfo.InvariantCulture) + "] 不是整数";
                        return false;
                    }
                    if (neighbor < 0 || neighbor >= count)
                    {
                        code = FacesInvalid;
                        detail = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].neighbors["
                                 + n.ToString(CultureInfo.InvariantCulture) + "]="
                                 + neighbor.ToString(CultureInfo.InvariantCulture) + " 越界（合法范围 0.."
                                 + (count - 1).ToString(CultureInfo.InvariantCulture) + "）";
                        return false;
                    }
                    if (neighbor == id)
                    {
                        code = FacesInvalid;
                        detail = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].neighbors 含自身 id="
                                 + id.ToString(CultureInfo.InvariantCulture);
                        return false;
                    }
                    neighbors.Add(neighbor);
                }
                var normalized = new int[neighbors.Count];
                neighbors.CopyTo(normalized);
                byId[id] = new Face(id, normalized);
            }
            // id 覆盖 0..count-1：条数相等 + 唯一 ⇒ 必然覆盖；这里仍显式检查，避免以后放宽唯一性时漏掉。
            for (int id = 0; id < count; id++)
            {
                if (entryOfId[id] < 0)
                {
                    code = FacesInvalid;
                    detail = "缺少 id=" + id.ToString(CultureInfo.InvariantCulture)
                             + "（id 必须覆盖 0.." + (count - 1).ToString(CultureInfo.InvariantCulture) + "）";
                    return false;
                }
            }
            // 邻接对称：A 的邻居含 B ⇒ B 的邻居含 A。
            for (int a = 0; a < count; a++)
            {
                int[] neighbors = byId[a].Neighbors;
                for (int k = 0; k < neighbors.Length; k++)
                {
                    int b = neighbors[k];
                    if (Array.BinarySearch(byId[b].Neighbors, a) >= 0)
                    {
                        continue;
                    }
                    code = FacesInvalid;
                    detail = "邻接不对称：faces[" + entryOfId[a].ToString(CultureInfo.InvariantCulture)
                             + "].id=" + a.ToString(CultureInfo.InvariantCulture) + " 的邻居含 "
                             + b.ToString(CultureInfo.InvariantCulture) + "，但 faces["
                             + entryOfId[b].ToString(CultureInfo.InvariantCulture) + "].id="
                             + b.ToString(CultureInfo.InvariantCulture) + " 的邻居不含 "
                             + a.ToString(CultureInfo.InvariantCulture);
                    return false;
                }
            }
            faces = byId;
            return true;
        }

        private static bool TryReadInt(JsonElement element, out int value)
        {
            value = 0;
            return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
        }

        /// <summary>
        /// 规范化文本：faces 按 id 升序、neighbors 升序（面表在解析时已排好），紧凑 JSON。
        /// 缺 faces 时退化成旧的 `{"count":N,"seed":S}`，老数据体逐字不变。
        /// </summary>
        private static string Encode(int count, int seed, Face[]? faces)
        {
            if (faces == null)
            {
                return AbsolutePayload(count, seed);
            }
            var builder = new StringBuilder();
            builder.Append("{\"count\":").Append(count.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"seed\":").Append(seed.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"faces\":[");
            for (int i = 0; i < faces.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }
                builder.Append("{\"id\":").Append(faces[i].Id.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"neighbors\":[");
                for (int k = 0; k < faces[i].Neighbors.Length; k++)
                {
                    if (k > 0)
                    {
                        builder.Append(',');
                    }
                    builder.Append(faces[i].Neighbors[k].ToString(CultureInfo.InvariantCulture));
                }
                builder.Append("]}");
            }
            builder.Append("]}");
            return builder.ToString();
        }

        private static string Join(string code, string detail)
            => string.IsNullOrEmpty(detail) ? code : code + ":" + detail;

        /// <summary>JSON 对象按键名取子项（不区分大小写：XML 手写常是 camelCase）。</summary>
        private static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
        {
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
            value = default;
            return false;
        }

        /// <summary>JSON 值 → <see cref="TileValue"/>（字面量或表达式）；不认识的结构返回 null。</summary>
        private static TileValue? ReadTileValue(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Number:
                    return TileValue.FromNumber(element.GetDouble());
                case JsonValueKind.String:
                    return TileValue.FromText(element.GetString() ?? "");
                case JsonValueKind.Object:
                    var value = new TileValue();
                    foreach (JsonProperty property in element.EnumerateObject())
                    {
                        switch (property.Name.ToLowerInvariant())
                        {
                            case "number":
                                if (property.Value.ValueKind == JsonValueKind.Number)
                                {
                                    value.Number = property.Value.GetDouble();
                                }
                                break;
                            case "text":
                                if (property.Value.ValueKind == JsonValueKind.String)
                                {
                                    value.Text = property.Value.GetString();
                                }
                                break;
                            case "ref":
                                if (property.Value.ValueKind == JsonValueKind.String)
                                {
                                    value.Ref = property.Value.GetString();
                                }
                                break;
                            case "def":
                                if (property.Value.ValueKind == JsonValueKind.String)
                                {
                                    value.Def = property.Value.GetString();
                                }
                                break;
                            case "op":
                                if (property.Value.ValueKind == JsonValueKind.String)
                                {
                                    value.Op = property.Value.GetString();
                                }
                                break;
                            case "args":
                                if (property.Value.ValueKind == JsonValueKind.Array)
                                {
                                    var args = new List<TileValue>();
                                    foreach (JsonElement argument in property.Value.EnumerateArray())
                                    {
                                        TileValue? child = ReadTileValue(argument);
                                        if (child == null)
                                        {
                                            return null;
                                        }
                                        args.Add(child);
                                    }
                                    value.Args = args;
                                }
                                break;
                        }
                    }
                    return value;
                default:
                    return null;
            }
        }

        /// <summary>比较两份规范化文本，给一个短差异描述（不把整份 32 面表塞进警告）。</summary>
        private static string DescribeDifference(Values expected, Values actual)
        {
            string text = "数据体 count=" + expected.Count.ToString(CultureInfo.InvariantCulture)
                          + " seed=" + expected.Seed.ToString(CultureInfo.InvariantCulture)
                          + "，内存 count=" + actual.Count.ToString(CultureInfo.InvariantCulture)
                          + " seed=" + actual.Seed.ToString(CultureInfo.InvariantCulture);
            int at = FirstDifference(expected.Canonical, actual.Canonical);
            return at < 0 ? text : text + "（规范化文本不同，首处差异在第 "
                                 + (at + 1).ToString(CultureInfo.InvariantCulture) + " 个字符）";
        }

        private static int FirstDifference(string a, string b)
        {
            int length = Math.Min(a.Length, b.Length);
            for (int i = 0; i < length; i++)
            {
                if (a[i] != b[i])
                {
                    return i;
                }
            }
            return a.Length == b.Length ? -1 : length;
        }

        /// <summary>
        /// 实验用生成器：造"实例"= 往内存表写一条记录；销毁 = 删一条（幂等）。
        /// 只做剥离实验的假生成器：形状与真实声明式生成器相同，但不碰任何引擎/相机/贴图/建层代码。
        /// </summary>
        public sealed class TestTileGenerator : ITileGenerator, ITileInstanceComparer
        {
            public string Id => GeneratorId;

            /// <summary>自校验：payload 必须能解析出 count，面表（若有）必须自洽。</summary>
            public FrameworkResult Validate(NodeTileDeclaration declaration)
            {
                if (declaration == null)
                {
                    return FrameworkResult.Reject(PayloadMissing, "declaration");
                }
                var context = new NodeTileContext(new NodeAddress("", ""), "", 0, -1);
                return TryResolveInternal(declaration.Payload, declaration, context,
                                          out _, out string code, out string detail)
                    ? FrameworkResult.Ok(declaration.Id)
                    : FrameworkResult.Reject(code, detail);
            }

            public FrameworkResult Create(NodeTileDeclaration declaration, NodeTileContext context,
                                          out TileGeneratorReceipt receipt)
            {
                receipt = default;
                if (declaration == null)
                {
                    return FrameworkResult.Reject(PayloadMissing, context.TileInstanceId);
                }
                if (!TryResolveInternal(declaration.Payload, declaration, context,
                                        out Values values, out string code, out string detail))
                {
                    return FrameworkResult.Reject(code, detail);
                }
                // 唯一副作用：登记/覆盖一条内存记录。不建层、不建地图、不建网格。
                Instances[context.TileInstanceId] = values;
                receipt = new TileGeneratorReceipt(context.TileInstanceId, values.Count, values.Encode());
                return FrameworkResult.Ok(context.TileInstanceId);
            }

            /// <summary>幂等：删两次结果一样。</summary>
            public FrameworkResult Destroy(string instanceId, string operationId)
            {
                Instances.Remove(instanceId ?? "");
                return FrameworkResult.Ok(instanceId ?? "");
            }

            public bool IsAvailable(string instanceId)
                => !string.IsNullOrEmpty(instanceId) && Instances.ContainsKey(instanceId!);

            /// <summary>
            /// 只读核对：数据体（优先 <see cref="NodeTileDeclaration.ResolvedPayload"/>，老数据退回模板）
            /// 解析出的绝对值 vs 内存记录。**比较规范化后的文本**，所以面表书写顺序不同不算差异。
            /// 不一致给 <see cref="NodeTileReconciler.InstanceMismatch"/> + 差异。
            /// </summary>
            public FrameworkResult Compare(NodeTileDeclaration declaration, NodeTileContext context)
            {
                if (declaration == null || !Instances.TryGetValue(context.TileInstanceId, out Values actual))
                {
                    return FrameworkResult.Reject(NodeTileReconciler.InstanceMissing, context.TileInstanceId);
                }
                string source = string.IsNullOrWhiteSpace(declaration.ResolvedPayload)
                    ? declaration.Payload
                    : declaration.ResolvedPayload;
                if (!TryResolveInternal(source, declaration, context,
                                        out Values expected, out string code, out string detail))
                {
                    return FrameworkResult.Reject(NodeTileReconciler.InstanceMismatch,
                                                  "payload:" + Join(code, detail));
                }
                if (string.Equals(expected.Canonical, actual.Canonical, StringComparison.Ordinal))
                {
                    return FrameworkResult.Ok();
                }
                return FrameworkResult.Reject(NodeTileReconciler.InstanceMismatch,
                                              DescribeDifference(expected, actual));
            }
        }
    }
}
