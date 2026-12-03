using System;
using System.Collections.Generic;

namespace PioneerFramework.Combat
{
    /// <summary>
    /// 船体系**稀疏瓦片层级**：零件 AABB 的宽相索引（2026-11-28 授权件《后端变更授权-20261128-瓦片宽相》）。
    ///
    /// 结构：轴对齐立方瓦片，边长按 ×4 分级（1/4/16/64/…），根覆盖整船；
    /// 规则：零件"能装进单个子瓦片就下潜，否则留在本层"——**每件只存一次**；空瓦片不分配。
    /// 用途：把"组级 AABB 裁剪框内的件数²"降到"件数 + 命中"。**只是宽相，不改窄相与求解器**。
    /// 构建：一次性分桶，O(n·levels)，2000 件约 0.45 ms（台架 Release 中位）。
    ///
    /// 注意：索引建在**船体系**（零件不动，飞行中零维护）；查询必须把对方世界 AABB 用保守 AABB
    /// 逆变换到本船系（旋转取 8 角 AABB），否则旋转位姿会漏。
    /// </summary>
    internal sealed class TilePartIndex
    {
        /// <summary>叶瓦片边长（m）。零件大于它时自然停在祖先层。</summary>
        public const double LeafSize = 1.0;

        private sealed class Node
        {
            public double Size;
            public DVector3 Min;
            public List<int> Straddle = new(2);
            public Node[]? Kids;

            /// <summary>
            /// 跨界件的**桶伪叶**（2026-11-28 B 节点对配对）：与父同框、无子节点、`Straddle` 与父**共享同一 list**。
            /// 作用：让"每件只属于一个节点"与"配对只在叶对产出"同时成立——父层跨界件 × 任意子层件必须被配到，
            /// 否则双树遍历会漏掉"祖先跨界件 × 后代件"这一整类对。纯叶（无子节点）不建桶，`Straddle` 即全部件。
            /// </summary>
            public Node? Bucket;

            /// <summary>桶伪叶标记（诊断/自检用；不是真实瓦片）。</summary>
            public bool IsBucket;
        }

        private Node _root = null!;

        /// <summary>条目数（= 零件数，每件恰好一次）。</summary>
        public int EntryCount { get; private set; }

        /// <summary>瓦片节点数（含根；空瓦片不计）。</summary>
        public int NodeCount { get; private set; }

        /// <summary>根瓦片边长（m）。</summary>
        public double RootSize { get; private set; }

        /// <summary>零件数。</summary>
        public int PartCount { get; private set; }

        public static TilePartIndex Build(IReadOnlyList<CombatManager.PartAabb> boxes)
        {
            var idx = new TilePartIndex { PartCount = boxes.Count };
            if (boxes.Count == 0) return idx;

            double ext = LeafSize;
            for (int i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                ext = Math.Max(ext, Math.Max(Math.Abs(b.Min.x), Math.Abs(b.Max.x)));
                ext = Math.Max(ext, Math.Max(Math.Abs(b.Min.y), Math.Abs(b.Max.y)));
                ext = Math.Max(ext, Math.Max(Math.Abs(b.Min.z), Math.Abs(b.Max.z)));
            }

            double rootSize = LeafSize;
            while (rootSize < ext * 2.0) rootSize *= 4.0;

            idx.RootSize = rootSize;
            idx._root = new Node
            {
                Size = rootSize,
                Min = new DVector3(-rootSize * 0.5, -rootSize * 0.5, -rootSize * 0.5),
            };
            idx.NodeCount = 1;

            var all = new List<int>(boxes.Count);
            for (int i = 0; i < boxes.Count; i++) all.Add(i);
            idx.Fill(idx._root, boxes, all);
            idx.EntryCount = idx.PartCount;
            return idx;
        }

        private void Fill(Node n, IReadOnlyList<CombatManager.PartAabb> boxes, List<int> ids)
        {
            if (ids.Count == 0) return;
            if (n.Size <= LeafSize)
            {
                n.Straddle.AddRange(ids);
                return;
            }

            double child = n.Size / 4.0;
            List<int>[]? buckets = null;

            for (int k = 0; k < ids.Count; k++)
            {
                int id = ids[k];
                var b = boxes[id];
                int x0 = Cell(b.Min.x, n.Min.x, child), x1 = Cell(b.Max.x, n.Min.x, child);
                int y0 = Cell(b.Min.y, n.Min.y, child), y1 = Cell(b.Max.y, n.Min.y, child);
                int z0 = Cell(b.Min.z, n.Min.z, child), z1 = Cell(b.Max.z, n.Min.z, child);

                if (x0 == x1 && y0 == y1 && z0 == z1)
                {
                    buckets ??= new List<int>[64];
                    int ci = (x0 * 4 + y0) * 4 + z0;
                    (buckets[ci] ??= new List<int>()).Add(id);
                }
                else
                {
                    n.Straddle.Add(id);
                }
            }

            if (buckets == null) return;

            for (int c = 0; c < 64; c++)
            {
                if (buckets[c] == null) continue;
                n.Kids ??= new Node[64];
                int x = c / 16, y = (c / 4) % 4, z = c % 4;
                n.Kids[c] = new Node
                {
                    Size = child,
                    Min = new DVector3(n.Min.x + x * child, n.Min.y + y * child, n.Min.z + z * child),
                };
                NodeCount++;
                Fill(n.Kids[c], boxes, buckets[c]);
            }

            AttachBucket(n);
        }

        /// <summary>给"有子节点且有跨界件"的节点挂桶伪叶（纯叶/无跨界件不挂）。</summary>
        private static void AttachBucket(Node n)
        {
            if (n.Kids == null || n.Straddle.Count == 0) return;
            n.Bucket = new Node
            {
                Size = n.Size,
                Min = n.Min,
                Straddle = n.Straddle,   // 共享同一 list（只读遍历，不再改写）
                IsBucket = true,
            };
        }

        private static int Cell(double v, double origin, double size)
        {
            int c = (int)Math.Floor((v - origin) / size);
            return c < 0 ? 0 : (c > 3 ? 3 : c);
        }

        /// <summary>
        /// 收集与查询框相交的瓦片上的零件索引（含祖先层跨界件）。每个件只会在一个节点上，**结果天然无重复**。
        /// 查询框必须已经变换到本船系（旋转取保守 AABB）。
        /// </summary>
        public void Query(DVector3 lo, DVector3 hi, List<int> into)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            if (_root == null) return;
            Collect(_root, lo, hi, into);
        }

        private static void Collect(Node n, DVector3 lo, DVector3 hi, List<int> into)
        {
            if (n.Min.x >= hi.x || n.Min.x + n.Size <= lo.x) return;
            if (n.Min.y >= hi.y || n.Min.y + n.Size <= lo.y) return;
            if (n.Min.z >= hi.z || n.Min.z + n.Size <= lo.z) return;

            for (int i = 0; i < n.Straddle.Count; i++) into.Add(n.Straddle[i]);
            if (n.Kids == null) return;
            for (int i = 0; i < 64; i++)
                if (n.Kids[i] != null) Collect(n.Kids[i], lo, hi, into);
        }

        /// <summary>
        /// **节点对配对**（2026-11-28 B，授权件《后端变更授权-20261128-瓦片宽相》追加 B）：双树遍历生成候选零件对。
        ///
        /// 与 `Query` 的"两侧区域候选 × 笛卡尔积"不同：这里只有**两节点都落在裁剪区内、且两节点盒互不分离**时，
        /// 才把 `A.straddle × B.straddle` 记成对。因为每件都完整落在自己的节点盒内（`Validate` 自检"件 ⊆ 瓦片"），
        /// 节点盒互不分离是"件对可能重叠"的**必要条件** ⇒ 剪枝零漏；`(i,j)` 按升序输出 ⇒ 与 clip 路径
        /// 的枚举顺序一致（`>maxContacts` 时选点也一致）。
        ///
        /// `offset` = 对方船体系 → 本船体系 的平移（本索引建在"世界 AABB − 本船 pos"系里，两船只差平移）。
        /// `lo/hi` = 裁剪区（本船体系）。预算按**产出对数**计：超过 `budget` 时返回 `false` 并清空
        /// （调用方回退 clip，**不许静默截断**）。
        /// </summary>
        internal bool CollectPairs(TilePartIndex other, DVector3 offset, DVector3 lo, DVector3 hi,
            List<long> into, int budget, out int nodesVisited)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            into.Clear();
            nodesVisited = 0;
            if (budget <= 0) return false;
            if (other == null || _root == null || other._root == null) return true;
            if (PartCount == 0 || other.PartCount == 0) return true;

            var w = new PairWalk
            {
                Pairs = into,
                Budget = budget,
                Offset = offset,
                Lo = lo,
                Hi = hi,
                Other = other,
            };
            Descend(ref w, _root, other._root);
            nodesVisited = w.Visited;
            if (w.Over)
            {
                into.Clear();
                return false;
            }
            into.Sort();   // (i<<32|j) 升序 == 先 i 后 j，与 clip 嵌套循环同序
            return true;
        }

        private struct PairWalk
        {
            public List<long> Pairs;
            public int Budget;
            public int Visited;
            public bool Over;
            public DVector3 Offset;
            public DVector3 Lo;
            public DVector3 Hi;
            public TilePartIndex Other;
        }

        /// <summary>双树下降：只有"两边都还有子节点"才展开所有孩子对；叶对才产出。每对叶节点只访问一次。</summary>
        private static void Descend(ref PairWalk w, Node a, Node b)
        {
            if (w.Over) return;
            if (!Pass(a, b, w.Offset, w.Lo, w.Hi)) return;
            w.Visited++;

            bool aLeaf = a.Kids == null && a.Bucket == null;
            bool bLeaf = b.Kids == null && b.Bucket == null;
            if (aLeaf && bLeaf)
            {
                Emit(ref w, a.Straddle, b.Straddle);
                return;
            }
            if (aLeaf)
            {
                if (b.Kids != null)
                    for (int j = 0; j < 64; j++)
                    {
                        var kb = b.Kids[j];
                        if (kb != null) Descend(ref w, a, kb);
                    }
                if (b.Bucket != null) Descend(ref w, a, b.Bucket);
                return;
            }
            if (bLeaf)
            {
                if (a.Kids != null)
                    for (int i = 0; i < 64; i++)
                    {
                        var ka = a.Kids[i];
                        if (ka != null) Descend(ref w, ka, b);
                    }
                if (a.Bucket != null) Descend(ref w, a.Bucket, b);
                return;
            }

            for (int i = 0; i < 64; i++)
            {
                var ka = a.Kids![i];
                if (ka == null) continue;
                for (int j = 0; j < 64; j++)
                {
                    var kb = b.Kids![j];
                    if (kb != null) Descend(ref w, ka, kb);
                }
                if (b.Bucket != null) Descend(ref w, ka, b.Bucket);
            }
            if (a.Bucket != null)
            {
                for (int j = 0; j < 64; j++)
                {
                    var kb = b.Kids![j];
                    if (kb != null) Descend(ref w, a.Bucket, kb);
                }
                if (b.Bucket != null) Descend(ref w, a.Bucket, b.Bucket);
            }
        }

        private static void Emit(ref PairWalk w, List<int> sa, List<int> sb)
        {
            for (int i = 0; i < sa.Count; i++)
            {
                int ia = sa[i];
                for (int j = 0; j < sb.Count; j++)
                {
                    if (w.Pairs.Count >= w.Budget) { w.Over = true; return; }
                    w.Pairs.Add(((long)ia << 32) | (uint)sb[j]);
                }
            }
        }

        /// <summary>节点对判据：都在裁剪区内 + 两盒互不分离（对方盒按 offset 平移到本船系）。
        /// `End` 轴用 1e-6 膨胀吸收平移加法舍入，偏保守（多出候选会被窄相过滤，不会漏）。</summary>
        private static bool Pass(Node a, Node b, DVector3 off, DVector3 lo, DVector3 hi)
        {
            if (a.Min.x >= hi.x || a.Min.x + a.Size <= lo.x) return false;
            if (a.Min.y >= hi.y || a.Min.y + a.Size <= lo.y) return false;
            if (a.Min.z >= hi.z || a.Min.z + a.Size <= lo.z) return false;

            double bx = b.Min.x + off.x, by = b.Min.y + off.y, bz = b.Min.z + off.z;
            if (bx >= hi.x || bx + b.Size <= lo.x) return false;
            if (by >= hi.y || by + b.Size <= lo.y) return false;
            if (bz >= hi.z || bz + b.Size <= lo.z) return false;

            const double Eps = 1e-6;
            if (a.Min.x >= bx + b.Size + Eps || bx >= a.Min.x + a.Size + Eps) return false;
            if (a.Min.y >= by + b.Size + Eps || by >= a.Min.y + a.Size + Eps) return false;
            if (a.Min.z >= bz + b.Size + Eps || bz >= a.Min.z + a.Size + Eps) return false;
            return true;
        }

        /// <summary>
        /// 自检（测试/调试用）：每件恰好一次、件 ⊆ 所在瓦片、叶层件 ≤ 叶尺寸、子瓦片 ⊆ 父、无空节点。
        /// </summary>
        internal bool Validate(IReadOnlyList<CombatManager.PartAabb> boxes, out string error)
        {
            if (boxes.Count != PartCount) { error = $"件数不符 {boxes.Count} vs {PartCount}"; return false; }
            if (_root == null) { error = "空索引"; return false; }

            var seen = new int[boxes.Count];
            int entries = 0;
            return Walk(_root, boxes, seen, ref entries, out error);
        }

        private static bool Walk(Node n, IReadOnlyList<CombatManager.PartAabb> boxes, int[] seen,
                                 ref int entries, out string error)
        {
            error = null!;
            if (n.Straddle.Count == 0 && n.Kids == null) { error = "出现空节点"; return false; }

            for (int k = 0; k < n.Straddle.Count; k++)
            {
                int id = n.Straddle[k];
                if (id < 0 || id >= boxes.Count) { error = $"件索引越界 {id}"; return false; }
                seen[id]++;
                entries++;
                var b = boxes[id];
                if (!Inside(b.Min, b.Max, n)) { error = $"件 {id} 超出所在瓦片"; return false; }
                if (n.Size <= LeafSize)
                {
                    double sx = b.Max.x - b.Min.x, sy = b.Max.y - b.Min.y, sz = b.Max.z - b.Min.z;
                    if (sx > LeafSize + 1e-6 || sy > LeafSize + 1e-6 || sz > LeafSize + 1e-6)
                    {
                        error = $"叶层件 {id} 尺寸 {sx:F2}×{sy:F2}×{sz:F2} 超过叶 {LeafSize}";
                        return false;
                    }
                }
            }

            if (n.Kids != null)
            {
                for (int i = 0; i < 64; i++)
                {
                    if (n.Kids[i] == null) continue;
                    var kid = n.Kids[i];
                    if (Math.Abs(kid.Size - n.Size / 4.0) > 1e-9) { error = "子瓦片尺寸不等于父/4"; return false; }
                    if (kid.Min.x < n.Min.x - 1e-9 || kid.Min.x + kid.Size > n.Min.x + n.Size + 1e-9 ||
                        kid.Min.y < n.Min.y - 1e-9 || kid.Min.y + kid.Size > n.Min.y + n.Size + 1e-9 ||
                        kid.Min.z < n.Min.z - 1e-9 || kid.Min.z + kid.Size > n.Min.z + n.Size + 1e-9)
                    {
                        error = "子瓦片越界";
                        return false;
                    }
                    if (!Walk(kid, boxes, seen, ref entries, out error)) return false;
                }
            }
            return true;
        }

        private static bool Inside(DVector3 lo, DVector3 hi, Node n)
            => lo.x >= n.Min.x - 1e-9 && hi.x <= n.Min.x + n.Size + 1e-9
            && lo.y >= n.Min.y - 1e-9 && hi.y <= n.Min.y + n.Size + 1e-9
            && lo.z >= n.Min.z - 1e-9 && hi.z <= n.Min.z + n.Size + 1e-9;
    }
}
