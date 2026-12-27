using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 层级瓦片索引台架 v3（2026-11-28）：×4 步长、自动增层、跨界件留祖先。
    /// v3 相对 v2 的修正：AABB 预计算（构建从 50 ms 降下来）、区域助手单测、访问节点计数、
    /// 以及 n=500/1000/2000/4000 的伸缩曲线（验 O(n log n)）。
    /// 判据：漏报必须 0；报构建/查询/访问节点/条目。
    /// </summary>
    public class HierarchyIndexBench
    {
        private readonly ITestOutputHelper _out;
        public HierarchyIndexBench(ITestOutputHelper output) => _out = output;

        private const double LeafSize = 1.0;
        private const int SubdivideThreshold = 8;

        private static SpacePart Plate(int id, DVector3 pos, DQuaternion rot, double sx, double sy, double sz)
            => new SpacePart
            {
                partId = id,
                defName = "PF_ShipPart_Cube",
                positionShip = pos,
                boundsSizeShip = new DVector3(sx, sy, sz),
                rotationShip = rot,
                hp = 100f,
            };

        private static List<SpacePart> CylinderShell(int n, double radius, double length)
        {
            var parts = new List<SpacePart>(n);
            int perRing = Math.Max(1, n / 4);
            for (int ring = 0; ring < 4; ring++)
            {
                double z = -length / 2 + (ring + 0.5) * (length / 4);
                for (int i = 0; i < perRing; i++)
                {
                    double ang = 2.0 * Math.PI * i / perRing;
                    parts.Add(Plate(parts.Count + 1,
                        new DVector3(Math.Cos(ang) * radius, Math.Sin(ang) * radius, z),
                        DQuaternion.AngleAxis(ang, new DVector3(0, 0, 1)), 40.0, 6.0, 40.0));
                }
            }
            return parts;
        }

        private static List<SpacePart> Truss(int n, double len, double width)
        {
            var parts = new List<SpacePart>(n);
            var rnd = new Random(7);
            for (int i = 0; i < n; i++)
                parts.Add(Plate(i + 1,
                    new DVector3((rnd.NextDouble() - 0.5) * len, (rnd.NextDouble() - 0.5) * width, (rnd.NextDouble() - 0.5) * width),
                    DQuaternion.AngleAxis(rnd.NextDouble() * Math.PI, new DVector3(0, 0, 1)), 20.0, 2.0, 2.0));
            return parts;
        }

        private static (DVector3 lo, DVector3 hi)[] Precompute(List<SpacePart> parts)
        {
            var arr = new (DVector3, DVector3)[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                VoxelShipSource.PartAabbLocal(parts[i], out var lo, out var hi);
                arr[i] = (lo, hi);
            }
            return arr;
        }

        private sealed class HNode
        {
            public double Size;
            public DVector3 Min;
            public List<int> Straddle = new(2);
            public HNode[]? Kids;
        }

        private sealed class HTree
        {
            public HNode Root = null!;
            public int Nodes, Entries;
            public double RootSize;
        }

        private static HTree BuildTree((DVector3 lo, DVector3 hi)[] boxes)
        {
            double ext = 1.0;
            for (int i = 0; i < boxes.Length; i++)
            {
                var (lo, hi) = boxes[i];
                ext = Math.Max(ext, Math.Max(Math.Abs(lo.x), Math.Abs(hi.x)));
                ext = Math.Max(ext, Math.Max(Math.Abs(lo.y), Math.Abs(hi.y)));
                ext = Math.Max(ext, Math.Max(Math.Abs(lo.z), Math.Abs(hi.z)));
            }
            double rootSize = LeafSize;
            while (rootSize < ext * 2.0) rootSize *= 4.0;

            var tree = new HTree { RootSize = rootSize };
            tree.Root = new HNode { Size = rootSize, Min = new DVector3(-rootSize / 2, -rootSize / 2, -rootSize / 2) };
            tree.Nodes = 1;
            var all = new List<int>(boxes.Length);
            for (int i = 0; i < boxes.Length; i++) all.Add(i);
            Fill(tree, tree.Root, boxes, all);
            Count(tree.Root, ref tree.Entries);
            return tree;
        }

        /// <summary>批量构建：一次性把件分桶到 64 个子格，放不下的留本层（无重分配）。</summary>
        private static void Fill(HTree tree, HNode n, (DVector3 lo, DVector3 hi)[] boxes, List<int> idxs)
        {
            if (idxs.Count == 0) return;
            if (n.Size <= LeafSize) { n.Straddle.AddRange(idxs); return; }

            double child = n.Size / 4.0;
            var buckets = new List<int>[64];
            for (int k = 0; k < idxs.Count; k++)
            {
                int id = idxs[k];
                var (lo, hi) = boxes[id];
                int x0 = Cell(lo.x, n.Min.x, child), x1 = Cell(hi.x, n.Min.x, child);
                int y0 = Cell(lo.y, n.Min.y, child), y1 = Cell(hi.y, n.Min.y, child);
                int z0 = Cell(lo.z, n.Min.z, child), z1 = Cell(hi.z, n.Min.z, child);
                if (x0 == x1 && y0 == y1 && z0 == z1)
                {
                    int ci = (x0 * 4 + y0) * 4 + z0;
                    (buckets[ci] ??= new List<int>()).Add(id);
                }
                else n.Straddle.Add(id);
            }

            for (int c = 0; c < 64; c++)
            {
                if (buckets[c] == null) continue;
                n.Kids ??= new HNode[64];
                int x = c / 16, y = (c / 4) % 4, z = c % 4;
                n.Kids[c] = new HNode
                {
                    Size = child,
                    Min = new DVector3(n.Min.x + x * child, n.Min.y + y * child, n.Min.z + z * child),
                };
                tree.Nodes++;
                Fill(tree, n.Kids[c], boxes, buckets[c]);
            }
        }

        private static bool NodeIntersects(HNode n, DVector3 off, DVector3 lo, DVector3 hi)
        {
            double x0 = n.Min.x + off.x, y0 = n.Min.y + off.y, z0 = n.Min.z + off.z;
            return x0 < hi.x && x0 + n.Size > lo.x
                && y0 < hi.y && y0 + n.Size > lo.y
                && z0 < hi.z && z0 + n.Size > lo.z;
        }

        /// <summary>双树配对：只在两节点都落在重叠区域内时，按节点件表相乘；沿有子节点的一侧下潜。</summary>
        private static long DualPairs(HNode a, DVector3 aOff, HNode b, DVector3 bOff, DVector3 lo, DVector3 hi)
        {
            if (!NodeIntersects(a, aOff, lo, hi) || !NodeIntersects(b, bOff, lo, hi)) return 0;
            Visits++;
            long pairs = (long)a.Straddle.Count * b.Straddle.Count;

            if (a.Kids != null && b.Kids != null)
            {
                for (int i = 0; i < 64; i++)
                {
                    if (a.Kids[i] == null) continue;
                    for (int j = 0; j < 64; j++)
                        if (b.Kids[j] != null) pairs += DualPairs(a.Kids[i], aOff, b.Kids[j], bOff, lo, hi);
                }
            }
            else if (a.Kids != null)
            {
                for (int i = 0; i < 64; i++)
                    if (a.Kids[i] != null) pairs += DualPairs(a.Kids[i], aOff, b, bOff, lo, hi);
            }
            else if (b.Kids != null)
            {
                for (int j = 0; j < 64; j++)
                    if (b.Kids[j] != null) pairs += DualPairs(a, aOff, b.Kids[j], bOff, lo, hi);
            }
            return pairs;
        }

        private static void Insert(HTree tree, HNode n, (DVector3 lo, DVector3 hi)[] boxes, int idx)
        {
            if (n.Size <= LeafSize) { n.Straddle.Add(idx); return; }

            var (lo, hi) = boxes[idx];
            double child = n.Size / 4.0;
            int x0 = Cell(lo.x, n.Min.x, child), x1 = Cell(hi.x, n.Min.x, child);
            int y0 = Cell(lo.y, n.Min.y, child), y1 = Cell(hi.y, n.Min.y, child);
            int z0 = Cell(lo.z, n.Min.z, child), z1 = Cell(hi.z, n.Min.z, child);

            if (x0 == x1 && y0 == y1 && z0 == z1)
            {
                n.Kids ??= new HNode[64];
                int ci = (x0 * 4 + y0) * 4 + z0;
                if (n.Kids[ci] == null)
                {
                    n.Kids[ci] = new HNode
                    {
                        Size = child,
                        Min = new DVector3(n.Min.x + x0 * child, n.Min.y + y0 * child, n.Min.z + z0 * child),
                    };
                    tree.Nodes++;
                }
                Insert(tree, n.Kids[ci], boxes, idx);
                return;
            }

            n.Straddle.Add(idx);
            if (n.Straddle.Count > SubdivideThreshold && n.Size > LeafSize)
            {
                var keep = new List<int>(n.Straddle.Count);
                for (int k = 0; k < n.Straddle.Count; k++)
                {
                    int id = n.Straddle[k];
                    var (plo, phi) = boxes[id];
                    int px0 = Cell(plo.x, n.Min.x, child), px1 = Cell(phi.x, n.Min.x, child);
                    int py0 = Cell(plo.y, n.Min.y, child), py1 = Cell(phi.y, n.Min.y, child);
                    int pz0 = Cell(plo.z, n.Min.z, child), pz1 = Cell(phi.z, n.Min.z, child);
                    if (px0 == px1 && py0 == py1 && pz0 == pz1)
                    {
                        n.Kids ??= new HNode[64];
                        int ci = (px0 * 4 + py0) * 4 + pz0;
                        if (n.Kids[ci] == null)
                        {
                            n.Kids[ci] = new HNode
                            {
                                Size = child,
                                Min = new DVector3(n.Min.x + px0 * child, n.Min.y + py0 * child, n.Min.z + pz0 * child),
                            };
                            tree.Nodes++;
                        }
                        Insert(tree, n.Kids[ci], boxes, id);
                    }
                    else keep.Add(id);
                }
                n.Straddle = keep;
            }
        }

        private static int Cell(double v, double min, double size)
        {
            int c = (int)Math.Floor((v - min) / size);
            return c < 0 ? 0 : (c > 3 ? 3 : c);
        }

        private static void Count(HNode n, ref int entries)
        {
            entries += n.Straddle.Count;
            if (n.Kids == null) return;
            for (int i = 0; i < 64; i++) if (n.Kids[i] != null) Count(n.Kids[i], ref entries);
        }

        private static int Visits;

        private static void Collect(HNode n, DVector3 lo, DVector3 hi, List<int> into)
        {
            if (n.Min.x >= hi.x || n.Min.x + n.Size <= lo.x) return;
            if (n.Min.y >= hi.y || n.Min.y + n.Size <= lo.y) return;
            if (n.Min.z >= hi.z || n.Min.z + n.Size <= lo.z) return;
            Visits++;
            for (int i = 0; i < n.Straddle.Count; i++) into.Add(n.Straddle[i]);
            if (n.Kids == null) return;
            for (int i = 0; i < 64; i++) if (n.Kids[i] != null) Collect(n.Kids[i], lo, hi, into);
        }

        // ── 区域助手（自证）──────────────────────────────────
        private static void ShipAabb(List<SpacePart> parts, (DVector3 lo, DVector3 hi)[] boxes, DVector3 pos,
                                     out DVector3 lo, out DVector3 hi)
        {
            lo = new DVector3(double.MaxValue, double.MaxValue, double.MaxValue);
            hi = new DVector3(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < boxes.Length; i++)
            {
                var l = boxes[i].lo + pos;
                var h = boxes[i].hi + pos;
                if (l.x < lo.x) lo.x = l.x; if (l.y < lo.y) lo.y = l.y; if (l.z < lo.z) lo.z = l.z;
                if (h.x > hi.x) hi.x = h.x; if (h.y > hi.y) hi.y = h.y; if (h.z > hi.z) hi.z = h.z;
            }
        }

        private static bool Intersect(DVector3 aLo, DVector3 aHi, DVector3 bLo, DVector3 bHi,
                                      out DVector3 lo, out DVector3 hi)
        {
            lo = new DVector3(Math.Max(aLo.x, bLo.x), Math.Max(aLo.y, bLo.y), Math.Max(aLo.z, bLo.z));
            hi = new DVector3(Math.Min(aHi.x, bHi.x), Math.Min(aHi.y, bHi.y), Math.Min(aHi.z, bHi.z));
            return lo.x < hi.x && lo.y < hi.y && lo.z < hi.z;
        }

        [Fact]
        public void Region_Helper_IsCorrect()
        {
            var a = Precompute(new List<SpacePart> { Plate(1, DVector3.zero, DQuaternion.identity, 10, 10, 10) });
            var b = Precompute(new List<SpacePart> { Plate(2, new DVector3(6, 6, 6), DQuaternion.identity, 10, 10, 10) });
            ShipAabb(null!, a, DVector3.zero, out var aLo, out var aHi);
            ShipAabb(null!, b, DVector3.zero, out var bLo, out var bHi);
            Assert.True(Intersect(aLo, aHi, bLo, bHi, out var lo, out var hi));
            Assert.Equal(1.0, lo.x, 3); Assert.Equal(5.0, hi.x, 3);
            Assert.Equal(1.0, lo.y, 3); Assert.Equal(5.0, hi.y, 3);
            Assert.Equal(1.0, lo.z, 3); Assert.Equal(5.0, hi.z, 3);
        }

        private static List<long> Truth((DVector3 lo, DVector3 hi)[] a, DVector3 pa,
                                        (DVector3 lo, DVector3 hi)[] b, DVector3 pb)
        {
            var truth = new List<long>();
            for (int i = 0; i < a.Length; i++)
            {
                var alo = a[i].lo + pa; var ahi = a[i].hi + pa;
                for (int j = 0; j < b.Length; j++)
                {
                    var blo = b[j].lo + pb; var bhi = b[j].hi + pb;
                    if (alo.x < bhi.x && blo.x < ahi.x && alo.y < bhi.y && blo.y < ahi.y && alo.z < bhi.z && blo.z < ahi.z)
                        truth.Add(((long)i << 32) | (uint)j);
                }
            }
            return truth;
        }

        private static double Median(int runs, Action body)
        {
            for (int i = 0; i < 3; i++) body();
            var s = new double[runs];
            var sw = new Stopwatch();
            for (int i = 0; i < runs; i++)
            {
                sw.Restart();
                body();
                sw.Stop();
                s[i] = sw.Elapsed.TotalMilliseconds * 1000.0;
            }
            Array.Sort(s);
            return s[runs / 2];
        }

        private void Case(string name, List<SpacePart> a, List<SpacePart> b, DVector3 off, bool full)
        {
            var ba = Precompute(a);
            var bb = Precompute(b);

            double buildUs = Median(9, () => { BuildTree(ba); BuildTree(bb); });
            var ta = BuildTree(ba);
            var tbb = BuildTree(bb);

            ShipAabb(a, ba, DVector3.zero, out var aLo, out var aHi);
            ShipAabb(b, bb, off, out var bLo, out var bHi);
            var truth = Truth(ba, DVector3.zero, bb, off);
            if (!Intersect(aLo, aHi, bLo, bHi, out var lo, out var hi))
            {
                _out.WriteLine($"[层级·{name}·{off.x:F0}] 不相交");
                return;
            }

            var ca = new List<int>();
            var cb = new List<int>();
            var bLoLocal = new DVector3(lo.x - off.x, lo.y - off.y, lo.z - off.z);
            var bHiLocal = new DVector3(hi.x - off.x, hi.y - off.y, hi.z - off.z);
            double queryUs = Median(9, () =>
            {
                ca.Clear(); cb.Clear(); Visits = 0;
                Collect(ta.Root, lo, hi, ca);
                Collect(tbb.Root, bLoLocal, bHiLocal, cb);
            });

            long dual = 0;
            double dualUs = Median(9, () => { Visits = 0; dual = DualPairs(ta.Root, DVector3.zero, tbb.Root, off, lo, hi); });

            // 每个件只存一个节点 ⇒ 收集结果天然去重，用 bool 标记做漏报检查
            var seenA = new bool[a.Count];
            var seenB = new bool[b.Count];
            for (int i = 0; i < ca.Count; i++) seenA[ca[i]] = true;
            for (int i = 0; i < cb.Count; i++) seenB[cb[i]] = true;

            int fn = 0;
            for (int k = 0; k < truth.Count; k++)
            {
                int i = (int)(truth[k] >> 32);
                int j = (int)(truth[k] & 0xFFFFFFFF);
                if (!seenA[i] || !seenB[j]) fn++;
            }

            _out.WriteLine($"[层级·{name}·{off.x:F0}·{(full ? "全重叠" : "擦边")}] 件 {a.Count}+{b.Count}" +
                           $"｜节点 {ta.Nodes}+{tbb.Nodes}｜条目 {ta.Entries}+{tbb.Entries}" +
                           $"｜构建中位 {buildUs:F0} µs｜访问节点 {Visits}｜候选 {ca.Count}×{cb.Count}" +
                           $"｜真 {truth.Count}｜漏报 {fn}｜查询中位 {queryUs:F1} µs" +
                           $"｜双树配对 {dual}（访问 {Visits}）{dualUs:F1} µs");
        }

        [Fact]
        public void Hierarchy_Cases()
        {
            var cylinder = CylinderShell(2000, 500.0, 1000.0);
            var truss = Truss(2000, 1000.0, 400.0);
            Case("圆筒壳", cylinder, cylinder, new DVector3(980, 0, 0), false);
            Case("圆筒壳", cylinder, cylinder, new DVector3(5, 3, 0), true);
            Case("桁架", truss, truss, new DVector3(980, 0, 0), false);
        }

        [Fact]
        public void Toothpick_Case()
        {
            // 小行星（1 km 块）+ 一根牙签（0.5×0.5×600 m）：只应有两层被填（1000 m 块 / 1 m 层）
            var ship = new List<SpacePart>
            {
                Plate(1, DVector3.zero, DQuaternion.identity, 1000, 1000, 1000),
                Plate(2, new DVector3(0, 0, 520), DQuaternion.identity, 0.5, 0.5, 600),
            };
            Case("牙签", ship, ship, new DVector3(0, 0, 1000), false);
        }

        [Fact]
        public void Hierarchy_Scaling()
        {
            foreach (int n in new[] { 500, 1000, 2000, 4000 })
            {
                var shell = CylinderShell(n, 500.0, 1000.0);
                Case($"伸缩{n}", shell, shell, new DVector3(980, 0, 0), false);
            }
        }

        // ── 正确性：结构不变量 + 随机位姿对拍 ──────────────────

        private static IEnumerable<HNode> Walk(HNode n)
        {
            yield return n;
            if (n.Kids == null) yield break;
            for (int i = 0; i < 64; i++)
                if (n.Kids[i] != null)
                    foreach (var c in Walk(n.Kids[i])) yield return c;
        }

        private static bool BoxInside(DVector3 lo, DVector3 hi, HNode n)
            => lo.x >= n.Min.x - 1e-9 && hi.x <= n.Min.x + n.Size + 1e-9
            && lo.y >= n.Min.y - 1e-9 && hi.y <= n.Min.y + n.Size + 1e-9
            && lo.z >= n.Min.z - 1e-9 && hi.z <= n.Min.z + n.Size + 1e-9;

        private static void ShipAabbBoxes((DVector3 lo, DVector3 hi)[] boxes, DVector3 pos,
                                          out DVector3 lo, out DVector3 hi)
        {
            lo = new DVector3(double.MaxValue, double.MaxValue, double.MaxValue);
            hi = new DVector3(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < boxes.Length; i++)
            {
                var l = boxes[i].lo + pos; var h = boxes[i].hi + pos;
                if (l.x < lo.x) lo.x = l.x; if (l.y < lo.y) lo.y = l.y; if (l.z < lo.z) lo.z = l.z;
                if (h.x > hi.x) hi.x = h.x; if (h.y > hi.y) hi.y = h.y; if (h.z > hi.z) hi.z = h.z;
            }
        }

        private static string Signature(HNode n)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append('(').Append(n.Size).Append('|').Append(n.Straddle.Count).Append(')');
            if (n.Kids != null)
                for (int i = 0; i < 64; i++)
                    if (n.Kids[i] != null) sb.Append(i).Append(Signature(n.Kids[i]));
            return sb.ToString();
        }

        /// <summary>①每件恰好存一次 ②件不超出所在瓦片 ③叶层件 ≤ 叶尺寸 ④子瓦片 ⊆ 父瓦片 ⑤无空节点。</summary>
        [Fact]
        public void Tile_Structure_Invariants()
        {
            var parts = CylinderShell(2000, 500.0, 1000.0);
            var boxes = Precompute(parts);
            var tree = BuildTree(boxes);

            var count = new int[boxes.Length];
            int entries = 0;
            foreach (var n in Walk(tree.Root))
            {
                Assert.True(n.Straddle.Count > 0 || n.Kids != null, "出现空节点");

                for (int k = 0; k < n.Straddle.Count; k++)
                {
                    int id = n.Straddle[k];
                    count[id]++;
                    entries++;
                    Assert.True(BoxInside(boxes[id].lo, boxes[id].hi, n), $"件 {id} 超出所在瓦片边界");
                    if (n.Size <= LeafSize)
                    {
                        var sz = boxes[id].hi - boxes[id].lo;
                        Assert.True(sz.x <= LeafSize + 1e-6 && sz.y <= LeafSize + 1e-6 && sz.z <= LeafSize + 1e-6,
                            $"叶层件尺寸 {sz.x:F2}×{sz.y:F2}×{sz.z:F2} 超过叶 {LeafSize} m");
                    }
                }

                if (n.Kids != null)
                    for (int i = 0; i < 64; i++)
                        if (n.Kids[i] != null)
                        {
                            var k = n.Kids[i];
                            Assert.Equal(n.Size / 4.0, k.Size, 9);
                            Assert.True(k.Min.x >= n.Min.x - 1e-9 && k.Min.x + k.Size <= n.Min.x + n.Size + 1e-9, "子瓦片越界");
                            Assert.True(k.Min.y >= n.Min.y - 1e-9 && k.Min.y + k.Size <= n.Min.y + n.Size + 1e-9, "子瓦片越界");
                            Assert.True(k.Min.z >= n.Min.z - 1e-9 && k.Min.z + k.Size <= n.Min.z + n.Size + 1e-9, "子瓦片越界");
                        }
            }

            for (int i = 0; i < boxes.Length; i++) Assert.Equal(1, count[i]);
            Assert.Equal(boxes.Length, entries);
        }

        /// <summary>同输入两次构建，结构与条目必须一致（确定性）。</summary>
        [Fact]
        public void Tile_Build_Is_Deterministic()
        {
            var boxes = Precompute(Truss(1000, 1000.0, 400.0));
            var t1 = BuildTree(boxes);
            var t2 = BuildTree(boxes);
            Assert.Equal(t1.Nodes, t2.Nodes);
            Assert.Equal(t1.Entries, t2.Entries);
            Assert.Equal(Signature(t1.Root), Signature(t2.Root));
        }

        /// <summary>随机平移位姿：候选不漏、不重复（真对必须都进候选）。</summary>
        [Fact]
        public void Tile_Query_RandomPoses_NoLeak()
        {
            var parts = CylinderShell(400, 500.0, 1000.0);
            var boxes = Precompute(parts);
            var tree = BuildTree(boxes);
            var rnd = new Random(1234);
            int checkedPoses = 0, checkedPairs = 0;

            for (int t = 0; t < 80; t++)
            {
                var off = new DVector3((rnd.NextDouble() - 0.5) * 3000,
                                       (rnd.NextDouble() - 0.5) * 3000,
                                       (rnd.NextDouble() - 0.5) * 3000);
                ShipAabbBoxes(boxes, DVector3.zero, out var aLo, out var aHi);
                ShipAabbBoxes(boxes, off, out var bLo, out var bHi);
                if (!Intersect(aLo, aHi, bLo, bHi, out var lo, out var hi)) continue;

                var truth = Truth(boxes, DVector3.zero, boxes, off);
                var cand = new List<int>();
                Visits = 0;
                Collect(tree.Root, lo, hi, cand);

                var seen = new bool[boxes.Length];
                for (int i = 0; i < cand.Count; i++)
                {
                    Assert.False(seen[cand[i]], $"件 {cand[i]} 被重复收集");
                    seen[cand[i]] = true;
                }
                for (int k = 0; k < truth.Count; k++)
                {
                    int i = (int)(truth[k] >> 32);
                    Assert.True(seen[i], $"位姿 {t}：真对里的件 {i} 漏了");
                }
                checkedPoses++;
                checkedPairs += truth.Count;
            }

            Assert.True(checkedPoses >= 20, $"有效位姿只有 {checkedPoses} 个");
            _out.WriteLine($"[瓦片正确性] 随机位姿 {checkedPoses} 个、真对 {checkedPairs} 条：零漏、零重复");
        }

        // ── 旋转位姿：查询框要按保守 AABB 变换 ───────────────

        private static DVector3 Rot(DQuaternion q, DVector3 v)
        {
            var u = new DVector3(q.x, q.y, q.z);
            var t = DVector3.Cross(u, v) * 2.0;
            return v + t * q.w + DVector3.Cross(u, t);
        }

        private static DVector3 RotInv(DQuaternion q, DVector3 v)
            => Rot(new DQuaternion(-q.x, -q.y, -q.z, q.w), v);

        /// <summary>盒子旋转 + 平移后的世界 AABB（8 角变换，保守）。</summary>
        private static void RotAabb((DVector3 lo, DVector3 hi) box, DQuaternion q, DVector3 pos,
                                    out DVector3 lo, out DVector3 hi)
        {
            lo = new DVector3(double.MaxValue, double.MaxValue, double.MaxValue);
            hi = new DVector3(double.MinValue, double.MinValue, double.MinValue);
            for (int c = 0; c < 8; c++)
            {
                var p = new DVector3(
                    (c & 1) == 0 ? box.lo.x : box.hi.x,
                    (c & 2) == 0 ? box.lo.y : box.hi.y,
                    (c & 4) == 0 ? box.lo.z : box.hi.z);
                var w = Rot(q, p) + pos;
                if (w.x < lo.x) lo.x = w.x; if (w.y < lo.y) lo.y = w.y; if (w.z < lo.z) lo.z = w.z;
                if (w.x > hi.x) hi.x = w.x; if (w.y > hi.y) hi.y = w.y; if (w.z > hi.z) hi.z = w.z;
            }
        }

        /// <summary>世界区域 → 船体系（旋转 AABB 的保守逆变换）。</summary>
        private static void RegionToLocal(DVector3 lo, DVector3 hi, DQuaternion q, DVector3 pos,
                                          out DVector3 llo, out DVector3 lhi)
        {
            llo = new DVector3(double.MaxValue, double.MaxValue, double.MaxValue);
            lhi = new DVector3(double.MinValue, double.MinValue, double.MinValue);
            for (int c = 0; c < 8; c++)
            {
                var p = new DVector3(
                    (c & 1) == 0 ? lo.x : hi.x,
                    (c & 2) == 0 ? lo.y : hi.y,
                    (c & 4) == 0 ? lo.z : hi.z);
                var l = RotInv(q, p - pos);
                if (l.x < llo.x) llo.x = l.x; if (l.y < llo.y) llo.y = l.y; if (l.z < llo.z) llo.z = l.z;
                if (l.x > lhi.x) lhi.x = l.x; if (l.y > lhi.y) lhi.y = l.y; if (l.z > lhi.z) lhi.z = l.z;
            }
        }

        /// <summary>随机旋转 + 平移位姿：两船 AABB 变换后查询，候选零漏。</summary>
        [Fact]
        public void Tile_Query_Rotated_NoLeak()
        {
            var boxes = Precompute(CylinderShell(400, 500.0, 1000.0));
            var tree = BuildTree(boxes);
            var rnd = new Random(4321);
            int poses = 0, pairsChecked = 0;

            for (int t = 0; t < 60; t++)
            {
                double ang = rnd.NextDouble() * Math.PI * 2.0;
                var axis = new DVector3(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5);
                if (axis.sqrMagnitude < 1e-9) continue;
                var q = DQuaternion.AngleAxis(ang, axis.normalized);
                var off = new DVector3((rnd.NextDouble() - 0.5) * 2000,
                                       (rnd.NextDouble() - 0.5) * 2000,
                                       (rnd.NextDouble() - 0.5) * 2000);

                // 两船世界 AABB
                DVector3 aLo = new(double.MaxValue, double.MaxValue, double.MaxValue), aHi = new(double.MinValue, double.MinValue, double.MinValue);
                foreach (var b in boxes)
                {
                    RotAabb(b, DQuaternion.identity, DVector3.zero, out var l, out var h);
                    if (l.x < aLo.x) aLo.x = l.x; if (l.y < aLo.y) aLo.y = l.y; if (l.z < aLo.z) aLo.z = l.z;
                    if (h.x > aHi.x) aHi.x = h.x; if (h.y > aHi.y) aHi.y = h.y; if (h.z > aHi.z) aHi.z = h.z;
                }
                DVector3 bLo = new(double.MaxValue, double.MaxValue, double.MaxValue), bHi = new(double.MinValue, double.MinValue, double.MinValue);
                foreach (var b in boxes)
                {
                    RotAabb(b, q, off, out var l, out var h);
                    if (l.x < bLo.x) bLo.x = l.x; if (l.y < bLo.y) bLo.y = l.y; if (l.z < bLo.z) bLo.z = l.z;
                    if (h.x > bHi.x) bHi.x = h.x; if (h.y > bHi.y) bHi.y = h.y; if (h.z > bHi.z) bHi.z = h.z;
                }
                if (!Intersect(aLo, aHi, bLo, bHi, out var rLo, out var rHi)) continue;

                // 真值：世界 AABB 判交
                var truth = new List<long>();
                var aw = new (DVector3 lo, DVector3 hi)[boxes.Length];
                for (int i = 0; i < boxes.Length; i++) RotAabb(boxes[i], DQuaternion.identity, DVector3.zero, out aw[i].lo, out aw[i].hi);
                var bw = new (DVector3 lo, DVector3 hi)[boxes.Length];
                for (int i = 0; i < boxes.Length; i++) RotAabb(boxes[i], q, off, out bw[i].lo, out bw[i].hi);
                for (int i = 0; i < boxes.Length; i++)
                    for (int j = 0; j < boxes.Length; j++)
                        if (aw[i].lo.x < bw[j].hi.x && bw[j].lo.x < aw[i].hi.x
                         && aw[i].lo.y < bw[j].hi.y && bw[j].lo.y < aw[i].hi.y
                         && aw[i].lo.z < bw[j].hi.z && bw[j].lo.z < aw[i].hi.z)
                            truth.Add(((long)i << 32) | (uint)j);

                var ca = new List<int>();
                Collect(tree.Root, rLo, rHi, ca);
                RegionToLocal(rLo, rHi, q, off, out var rlLo, out var rlHi);
                var cb = new List<int>();
                Collect(tree.Root, rlLo, rlHi, cb);

                var seenA = new bool[boxes.Length];
                var seenB = new bool[boxes.Length];
                foreach (var i in ca) seenA[i] = true;
                foreach (var j in cb) seenB[j] = true;
                for (int k = 0; k < truth.Count; k++)
                {
                    int i = (int)(truth[k] >> 32);
                    int j = (int)(truth[k] & 0xFFFFFFFF);
                    Assert.True(seenA[i], $"位姿 {t}：A 件 {i} 漏");
                    Assert.True(seenB[j], $"位姿 {t}：B 件 {j} 漏");
                }
                poses++;
                pairsChecked += truth.Count;
            }

            Assert.True(poses >= 10, $"有效旋转位姿只有 {poses} 个");
            _out.WriteLine($"[瓦片正确性·旋转] 位姿 {poses} 个、真对 {pairsChecked} 条：零漏");
        }
    }
}
