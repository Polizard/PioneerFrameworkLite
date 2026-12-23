// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：6921614
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 一条"壳面 → 瓦片条"的记录：面号 + 瓦片 id + 该面的邻接（升序、已去重）。
    ///
    /// 面号是模型/几何侧的稳定 id（壳是 0..31，其中 0/1 是空心框、2..31 是面板）；
    /// 瓦片 id 就是拾取后要定位的那条瓦片实例的稳定名字。框架不假设面数，也不假设 id 形态：
    /// 数据没给 id 时默认 <see cref="ShellFaceTileMap.DefaultTileId"/>（`face-&lt;n&gt;`）。
    /// </summary>
    public readonly struct ShellFaceTile
    {
        /// <summary>面号（调用方给的稳定 id）。</summary>
        public int FaceId { get; }

        /// <summary>瓦片条 id（非空；缺省时为 `face-&lt;n&gt;`）。</summary>
        public string TileId { get; }

        /// <summary>邻接面号（升序、去重；可能为空表）。</summary>
        public IReadOnlyList<int> Neighbors { get; }

        /// <summary>邻接面数（诊断日志直接用它，避免调用方再数一遍）。</summary>
        public int NeighborCount => Neighbors == null ? 0 : Neighbors.Count;

        public ShellFaceTile(int faceId, string? tileId, IEnumerable<int>? neighbors)
        {
            FaceId = faceId;
            TileId = string.IsNullOrWhiteSpace(tileId) ? ShellFaceTileMap.DefaultTileId(faceId) : tileId!.Trim();
            Neighbors = NormalizeNeighbors(neighbors);
        }

        private static IReadOnlyList<int> NormalizeNeighbors(IEnumerable<int>? neighbors)
        {
            if (neighbors == null)
            {
                return Empty;
            }
            var set = new SortedSet<int>();
            foreach (int neighbor in neighbors)
            {
                set.Add(neighbor);
            }
            if (set.Count == 0)
            {
                return Empty;
            }
            var array = new int[set.Count];
            set.CopyTo(array);
            return new ReadOnlyCollection<int>(array);
        }

        private static readonly ReadOnlyCollection<int> Empty = new ReadOnlyCollection<int>(Array.Empty<int>());
    }

    /// <summary>
    /// **纯映射**（2026-11-27，壳面拾取）：`faceId ↔ 瓦片条 id`，零引擎引用、零 32 硬编码。
    ///
    /// 用法（当前唯一用途：点中壳的一个面 → 打 `face → tile` 日志）：
    /// <code>
    /// ShellFaceTileMap map = ShellFaceTileMap.Get();
    /// if (map != null &amp;&amp; map.TryGetFace(face, out ShellFaceTile tile)) { ... tile.TileId ... }
    /// </code>
    ///
    /// 来源：壳节点 `test1` 的 `ResolvedPayload`（`{"count":32,"seed":1,"faces":[…]}`）。
    /// 面表每条可以只给 `{"id":0,"neighbors":[1,2]}`（瓦片 id 默认 `face-0`），
    /// 也可以多给一个 `"tile":"…"` 覆盖默认 id。解析与校验都在本文件里，**只在装配时调用一次**。
    ///
    /// 静态缓存（<see cref="Set"/> / <see cref="Get"/> / <see cref="Clear"/>）保存"当前活壳"的一份只读映射；
    /// 拾取路径只读缓存，**不解析 JSON**。
    /// </summary>
    public sealed class ShellFaceTileMap
    {
        /// <summary>数据没给瓦片 id 时的前缀；最终 id = 前缀 + 面号（不变文化，跨平台稳定）。</summary>
        public const string DefaultTilePrefix = "face-";

        /// <summary>默认瓦片 id：`face-&lt;n&gt;`。</summary>
        public static string DefaultTileId(int faceId)
            => DefaultTilePrefix + faceId.ToString(CultureInfo.InvariantCulture);

        private readonly List<ShellFaceTile> faces;
        private readonly Dictionary<int, int> indexOfFace;
        private readonly Dictionary<string, int> faceOfTile;

        /// <summary>
        /// 从面表建映射：面按 FaceId 升序保存；瓦片 id 缺省补 `face-&lt;n&gt;`，重复面号直接拒绝
        /// （同一面出现两次是数据错误，无法决定保留哪条）。
        /// </summary>
        public ShellFaceTileMap(IEnumerable<ShellFaceTile> entries)
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }
            var list = new List<ShellFaceTile>();
            var seen = new HashSet<int>();
            foreach (ShellFaceTile entry in entries)
            {
                if (!seen.Add(entry.FaceId))
                {
                    throw new ArgumentException("面号重复：" + entry.FaceId.ToString(CultureInfo.InvariantCulture),
                                                nameof(entries));
                }
                list.Add(entry);
            }
            list.Sort((a, b) => a.FaceId.CompareTo(b.FaceId));

            faces = list;
            indexOfFace = new Dictionary<int, int>(list.Count);
            faceOfTile = new Dictionary<string, int>(list.Count, StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                indexOfFace.Add(list[i].FaceId, i);
                // 瓦片 id 重复不在这里拒绝：Validate 会报出来，装载端据此 WARN；
                // 反查保留首次出现的面，避免"有映射却查不到"。
                if (!faceOfTile.ContainsKey(list[i].TileId))
                {
                    faceOfTile.Add(list[i].TileId, list[i].FaceId);
                }
            }
        }

        /// <summary>面数（从表里读，不写死）。</summary>
        public int Count => faces.Count;

        /// <summary>按面号升序的全部记录（调试打印用）。</summary>
        public IReadOnlyList<ShellFaceTile> Faces => faces;

        /// <summary>面号 → 瓦片 id；越界/未登记返回 false。</summary>
        public bool TryTileForFace(int faceId, out string? tileId)
        {
            int index;
            if (indexOfFace.TryGetValue(faceId, out index))
            {
                tileId = faces[index].TileId;
                return true;
            }
            tileId = null;
            return false;
        }

        /// <summary>瓦片 id → 面号；未知/空 id 返回 false。</summary>
        public bool TryFaceForTile(string? tileId, out int faceId)
        {
            faceId = -1;
            if (string.IsNullOrWhiteSpace(tileId))
            {
                return false;
            }
            return faceOfTile.TryGetValue(tileId!, out faceId);
        }

        /// <summary>面号 → 整条记录（含邻接）；越界/未登记返回 false。</summary>
        public bool TryGetFace(int faceId, out ShellFaceTile face)
        {
            int index;
            if (indexOfFace.TryGetValue(faceId, out index))
            {
                face = faces[index];
                return true;
            }
            face = default;
            return false;
        }

        /// <summary>
        /// 自检：面数 = <paramref name="expectedFaces"/>、面号覆盖 `0..expectedFaces-1`、
        /// 瓦片 id 非空且唯一、邻接在本表内、不含自身且双向对称。
        /// 失败时 <paramref name="error"/> 指到第一处问题（中文、可直接进日志）。
        /// </summary>
        public bool Validate(int expectedFaces, out string error)
        {
            if (expectedFaces < 0)
            {
                error = "预期面数不能为负：" + expectedFaces.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (Count != expectedFaces)
            {
                error = "面数=" + Count.ToString(CultureInfo.InvariantCulture)
                        + "，预期=" + expectedFaces.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            for (int id = 0; id < expectedFaces; id++)
            {
                if (!indexOfFace.ContainsKey(id))
                {
                    error = "缺少面号 " + id.ToString(CultureInfo.InvariantCulture)
                            + "（面号必须覆盖 0.." + (expectedFaces - 1).ToString(CultureInfo.InvariantCulture) + "）";
                    return false;
                }
            }

            var tiles = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < faces.Count; i++)
            {
                ShellFaceTile face = faces[i];
                if (string.IsNullOrWhiteSpace(face.TileId))
                {
                    error = "面 " + face.FaceId.ToString(CultureInfo.InvariantCulture) + " 的瓦片 id 为空";
                    return false;
                }
                if (!tiles.Add(face.TileId))
                {
                    error = "瓦片 id 重复：" + face.TileId + "（面 " + face.FaceId.ToString(CultureInfo.InvariantCulture) + "）";
                    return false;
                }
            }

            for (int i = 0; i < faces.Count; i++)
            {
                ShellFaceTile face = faces[i];
                IReadOnlyList<int> neighbors = face.Neighbors ?? Array.Empty<int>();
                for (int k = 0; k < neighbors.Count; k++)
                {
                    int neighbor = neighbors[k];
                    if (neighbor < 0 || neighbor >= expectedFaces)
                    {
                        error = "面 " + face.FaceId.ToString(CultureInfo.InvariantCulture) + " 的邻接越界："
                                + neighbor.ToString(CultureInfo.InvariantCulture);
                        return false;
                    }
                    if (neighbor == face.FaceId)
                    {
                        error = "面 " + face.FaceId.ToString(CultureInfo.InvariantCulture) + " 的邻接含自身";
                        return false;
                    }
                    ShellFaceTile other;
                    if (!TryGetFace(neighbor, out other) || !Contains(other.Neighbors, face.FaceId))
                    {
                        error = "邻接不对称：面 " + face.FaceId.ToString(CultureInfo.InvariantCulture)
                                + " 含 " + neighbor.ToString(CultureInfo.InvariantCulture)
                                + "，但反过来不含";
                        return false;
                    }
                }
            }

            error = "";
            return true;
        }

        private static bool Contains(IReadOnlyList<int>? list, int value)
        {
            if (list == null)
            {
                return false;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == value)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 解析壳瓦片 payload（`{"count":N,"seed":S,"faces":[{"id":0,"neighbors":[…],"tile":"…"}]}`）。
        /// `count` 可选，但给了就必须等于 faces 条数；`seed` 与未知键忽略；`tile` 可选。
        /// 任何结构问题都返回 false + 可读 error，不抛异常（调用端只 WARN）。
        /// </summary>
        public static bool TryParsePayload(string? payload, out ShellFaceTileMap? map, out string error)
        {
            map = null;
            error = "";
            if (string.IsNullOrWhiteSpace(payload))
            {
                error = "payload 为空";
                return false;
            }
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(payload!);
            }
            catch (JsonException e)
            {
                error = "payload 不是合法 JSON：" + e.Message;
                return false;
            }
            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    error = "payload 不是 JSON 对象";
                    return false;
                }
                if (!TryGetProperty(root, "faces", out JsonElement facesElement)
                    || facesElement.ValueKind != JsonValueKind.Array)
                {
                    error = "payload 没有 faces 数组";
                    return false;
                }
                var entries = new List<ShellFaceTile>();
                var seen = new HashSet<int>();
                int index = 0;
                foreach (JsonElement item in facesElement.EnumerateArray())
                {
                    int at = index++;
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        error = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "] 不是对象";
                        return false;
                    }
                    if (!TryGetProperty(item, "id", out JsonElement idElement)
                        || idElement.ValueKind != JsonValueKind.Number
                        || !idElement.TryGetInt32(out int faceId))
                    {
                        error = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].id 不是整数";
                        return false;
                    }
                    if (faceId < 0)
                    {
                        error = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].id="
                                + faceId.ToString(CultureInfo.InvariantCulture) + " 为负";
                        return false;
                    }
                    if (!seen.Add(faceId))
                    {
                        error = "面号重复：" + faceId.ToString(CultureInfo.InvariantCulture)
                                + "（faces[" + at.ToString(CultureInfo.InvariantCulture) + "]）";
                        return false;
                    }
                    if (!TryGetProperty(item, "neighbors", out JsonElement neighborsElement)
                        || neighborsElement.ValueKind != JsonValueKind.Array)
                    {
                        error = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].neighbors 不是数组";
                        return false;
                    }
                    var neighbors = new List<int>();
                    int neighborAt = 0;
                    foreach (JsonElement neighborElement in neighborsElement.EnumerateArray())
                    {
                        int n = neighborAt++;
                        if (neighborElement.ValueKind != JsonValueKind.Number
                            || !neighborElement.TryGetInt32(out int neighbor))
                        {
                            error = "faces[" + at.ToString(CultureInfo.InvariantCulture) + "].neighbors["
                                    + n.ToString(CultureInfo.InvariantCulture) + "] 不是整数";
                            return false;
                        }
                        neighbors.Add(neighbor);
                    }
                    string? tileId = null;
                    JsonElement tileElement;
                    if ((TryGetProperty(item, "tile", out tileElement)
                         || TryGetProperty(item, "tileId", out tileElement))
                        && tileElement.ValueKind == JsonValueKind.String)
                    {
                        tileId = tileElement.GetString();
                    }
                    entries.Add(new ShellFaceTile(faceId, tileId, neighbors));
                }

                if (TryGetProperty(root, "count", out JsonElement countElement)
                    && countElement.ValueKind == JsonValueKind.Number
                    && countElement.TryGetInt32(out int count)
                    && count != entries.Count)
                {
                    error = "count=" + count.ToString(CultureInfo.InvariantCulture)
                            + " 与 faces 条数=" + entries.Count.ToString(CultureInfo.InvariantCulture) + " 不一致";
                    return false;
                }

                map = new ShellFaceTileMap(entries);
                return true;
            }
        }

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

        // ── 静态只读缓存：装配时 Set 一次，拾取路径只 Get ──────────────────
        private static ShellFaceTileMap? current;

        /// <summary>当前活壳的映射；未装载时为 null（拾取端据此打"无对应瓦片"的 WARN）。</summary>
        public static ShellFaceTileMap? Current => current;

        /// <summary>取当前映射（与 <see cref="Current"/> 同义，给老式调用写法用）。</summary>
        public static ShellFaceTileMap? Get() => current;

        /// <summary>装配时装入；传 null 等价于 <see cref="Clear"/>。</summary>
        public static void Set(ShellFaceTileMap? map) => current = map;

        /// <summary>清空（换行星/拆壳/测试隔离用）。</summary>
        public static void Clear() => current = null;
    }
}
