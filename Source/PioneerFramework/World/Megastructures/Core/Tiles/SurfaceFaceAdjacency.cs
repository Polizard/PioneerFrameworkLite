// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：b77cbc7
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 一张参与邻接判定的面：稳定 id + 顶点键表。
    ///
    /// 键由**调用方**把几何换算成 long（例如把同一物理顶点映射成同一个键）。
    /// 本类型只比较键，不碰浮点，因此同一份几何在任何平台/任何缩放下都得到同样的邻接。
    /// </summary>
    public readonly record struct SurfaceFace(int Id, IReadOnlyList<long> VertexKeys);

    /// <summary>
    /// **纯算法**（2026-11-27，壳面真邻接）：由"面 + 顶点键"求面邻接，零引擎、零分配陷阱。
    ///
    /// 判定（唯一规则）：两个面**共享两个（或更多）顶点键** ⇒ 互为邻居。
    /// - 只共享 0 或 1 个键 = 只是擦角/擦边不存在，不算邻接；
    /// - 面内重复键先按集合去重，所以同一键写两遍不会把"1 个共享点"凑成 2；
    /// - 不产生自环；邻居升序去重；结果按 id 升序（SortedDictionary）。
    ///
    /// 为什么用"两个键"而不是"共享棱"：一条棱正好是**两个**端点；两点重合才可能是同一条棱。
    /// 几何侧负责把"同一个顶点"量化/焊接成同一个 long 键（见 RimMegaStructure 的 ShellFaceTopology）。
    ///
    /// 复杂度：O(Σ 每个键上出现的面数²)，面数 ~32、每个键至多 3 个面 ⇒ 常数级；
    /// 不用 LINQ 热路径，一次算完。纯逻辑，可直接进 Pure.Tests。
    /// </summary>
    public static class SurfaceFaceAdjacency
    {
        /// <summary>
        /// 求每个面的邻居：升序、去重、不含自身。返回覆盖**所有输入面 id**（孤立面 = 空数组）。
        /// 同一个 id 出现多条时按同一面合并顶点键（id 是唯一键）。
        /// </summary>
        public static IReadOnlyDictionary<int, int[]> Build(IEnumerable<SurfaceFace> faces)
        {
            if (faces == null)
            {
                throw new ArgumentNullException(nameof(faces));
            }

            // 1) id → 去重后的键集合（保持首次出现顺序，最终仍按 id 排序输出）。
            var keysOfFace = new Dictionary<int, HashSet<long>>();
            var ids = new List<int>();
            foreach (SurfaceFace face in faces)
            {
                HashSet<long> keys;
                if (!keysOfFace.TryGetValue(face.Id, out keys))
                {
                    keys = new HashSet<long>();
                    keysOfFace.Add(face.Id, keys);
                    ids.Add(face.Id);
                }
                IReadOnlyList<long> raw = face.VertexKeys;
                if (raw == null)
                {
                    continue;
                }
                for (int i = 0; i < raw.Count; i++)
                {
                    keys.Add(raw[i]);
                }
            }

            // 2) 键 → 含该键的面列表（一个面在一个键下最多出现一次：上面已按集合去重）。
            var facesOfKey = new Dictionary<long, List<int>>();
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                foreach (long key in keysOfFace[id])
                {
                    List<int> list;
                    if (!facesOfKey.TryGetValue(key, out list))
                    {
                        list = new List<int>(4);
                        facesOfKey.Add(key, list);
                    }
                    list.Add(id);
                }
            }

            // 3) 统计每对面共享了几个键（一次遍历所有键的面列表）。
            var shared = new Dictionary<long, int>();
            foreach (KeyValuePair<long, List<int>> entry in facesOfKey)
            {
                List<int> list = entry.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        int a = list[i];
                        int b = list[j];
                        if (a == b)
                        {
                            continue;
                        }
                        if (a > b)
                        {
                            int swap = a;
                            a = b;
                            b = swap;
                        }
                        long pair = ((long)a << 32) | (uint)b;
                        int count;
                        shared.TryGetValue(pair, out count);
                        shared[pair] = count + 1;
                    }
                }
            }

            // 4) 共享 ≥2 = 邻接；两个方向都写。
            var neighbors = new Dictionary<int, List<int>>(ids.Count);
            for (int i = 0; i < ids.Count; i++)
            {
                neighbors.Add(ids[i], new List<int>(4));
            }
            foreach (KeyValuePair<long, int> entry in shared)
            {
                if (entry.Value < 2)
                {
                    continue;
                }
                int a = (int)(entry.Key >> 32);
                int b = (int)(entry.Key & 0xFFFFFFFFL);
                neighbors[a].Add(b);
                neighbors[b].Add(a);
            }

            // 5) 升序去重 + 按 id 升序输出（孤立面保留空数组）。
            var result = new SortedDictionary<int, int[]>();
            for (int i = 0; i < ids.Count; i++)
            {
                List<int> list = neighbors[ids[i]];
                list.Sort();
                int[] array = new int[list.Count];
                list.CopyTo(array);
                result.Add(ids[i], array);
            }
            return result;
        }

        /// <summary>
        /// 面表的紧凑 JSON（**便于日志/数据**）：`[{"id":0,"neighbors":[1,2]},...]`，
        /// 面按 id 升序、邻居升序。外壳（`{"count":N,"seed":S,"faces":…}`）由调用方拼，
        /// 这样同一份输出既能贴进 XML 的 faces 字段，也能独立打日志。
        /// </summary>
        public static string ToJson(IReadOnlyList<SurfaceFace> faces)
        {
            if (faces == null)
            {
                throw new ArgumentNullException(nameof(faces));
            }
            IReadOnlyDictionary<int, int[]> adjacency = Build(faces);
            var builder = new StringBuilder();
            builder.Append('[');
            bool first = true;
            foreach (KeyValuePair<int, int[]> entry in adjacency)
            {
                if (!first)
                {
                    builder.Append(',');
                }
                first = false;
                builder.Append("{\"id\":").Append(entry.Key.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"neighbors\":[");
                int[] list = entry.Value;
                for (int i = 0; i < list.Length; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }
                    builder.Append(list[i].ToString(CultureInfo.InvariantCulture));
                }
                builder.Append("]}");
            }
            builder.Append(']');
            return builder.ToString();
        }
    }
}
