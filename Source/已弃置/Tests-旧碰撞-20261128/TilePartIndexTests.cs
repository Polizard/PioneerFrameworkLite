using System;
using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 生产版 `TilePartIndex` 的判据（2026-11-28，授权件《后端变更授权-20261128-瓦片宽相》）：
    /// ①结构自检 ②查询是"相交件"的超集（不漏）且无重复 ③构建确定性。
    /// </summary>
    public class TilePartIndexTests
    {
        private readonly ITestOutputHelper _out;
        public TilePartIndexTests(ITestOutputHelper output) => _out = output;

        private static List<CombatManager.PartAabb> RandomBoxes(int n, double extent, int seed)
        {
            var rnd = new Random(seed);
            var list = new List<CombatManager.PartAabb>(n);
            for (int i = 0; i < n; i++)
            {
                var c = new DVector3((rnd.NextDouble() - 0.5) * extent,
                                     (rnd.NextDouble() - 0.5) * extent,
                                     (rnd.NextDouble() - 0.5) * extent);
                double sx = 0.5 + rnd.NextDouble() * 30.0;
                double sy = 0.5 + rnd.NextDouble() * 30.0;
                double sz = 0.5 + rnd.NextDouble() * 30.0;
                var h = new DVector3(sx * 0.5, sy * 0.5, sz * 0.5);
                list.Add(new CombatManager.PartAabb(c - h, c + h, i));
            }
            return list;
        }

        [Fact]
        public void Switch_Defaults_Match_Ruling()
        {
            Assert.False(CombatManager.TileIndexEnabled);
            Assert.Equal(64, CombatManager.TileIndexMinParts);
            Assert.Equal(2000, CombatManager.TileIndexBudget);
            Assert.Equal(0, CombatManager.TileIndexQueries);
            Assert.Equal(0, CombatManager.TileIndexFallbacks);
            // 宽相性能收口（2026-11-28）：B 的开关默认关；A 已于 17:4x 由用户裁定"旧兜底该去掉"⇒ 默认 true
            // （但 `VoxelCollisionEnabled` 仍默认 false ⇒ 生产今天行为不变，只有体素总闸打开且有宿主时才生效）。
            Assert.False(CombatManager.TileIndexNodePairs);
            Assert.True(CombatManager.VoxelSkipLegacyNarrow);
            Assert.False(CombatManager.VoxelSkipLegacyShadow);
            Assert.False(CombatManager.VoxelCollisionEnabled);
        }

        [Fact]
        public void EndToEnd_256Parts_TileEqualsClip()
        {
            // 两艘 256 件船（8×8×4 个 2 m 件，间距 4 m），B 错开使边缘重叠
            static List<CombatManager.PartAabb> Ship(DVector3 pos, int seed)
            {
                var list = new List<CombatManager.PartAabb>(256);
                int id = 0;
                for (int z = 0; z < 4; z++)
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++)
                        {
                            var c = pos + new DVector3(x * 4.0, y * 4.0, z * 4.0);
                            var h = new DVector3(1.0, 1.0, 1.0);
                            list.Add(new CombatManager.PartAabb(c - h, c + h, id++));
                        }
                return list;
            }

            var a = Ship(DVector3.zero, 1);
            var b = Ship(new DVector3(20.0, 0, 0), 2);   // x 向重叠约 8 m

            var lo = new DVector3(0, 0, 0);
            var hi = new DVector3(28, 28, 12);
            var fa = new List<CombatManager.PartAabb>();
            var fb = new List<CombatManager.PartAabb>();
            var viaClip = new List<CollisionContactPoint>();
            CombatManager.CollectPartContacts(a, b, lo, hi, viaClip, 8, fa, fb);
            int clipCand = fa.Count * fb.Count;

            var idx = TilePartIndex.Build(a);
            var idxB = TilePartIndex.Build(b);
            Assert.True(idx.Validate(a, out var e1), e1);
            Assert.True(idxB.Validate(b, out var e2), e2);

            var ca = new List<int>();
            var cb = new List<int>();
            var qlo = lo - DVector3.zero;
            var qhi = hi - DVector3.zero;
            idx.Query(qlo, qhi, ca);
            idxB.Query(lo - new DVector3(20, 0, 0), hi - new DVector3(20, 0, 0), cb);
            ca.Sort();
            cb.Sort();

            var viaTile = new List<CollisionContactPoint>();
            CombatManager.CollectPartContactsByIndex(a, ca, b, cb, viaTile, 8);

            Assert.Equal(viaClip.Count, viaTile.Count);
            for (int k = 0; k < viaClip.Count; k++)
            {
                Assert.Equal(viaClip[k].Normal, viaTile[k].Normal);
                Assert.Equal(viaClip[k].Penetration, viaTile[k].Penetration, 12);
                Assert.Equal(viaClip[k].Point, viaTile[k].Point);
            }

            _out.WriteLine($"[端到端] 256+256 件：clip 候选 {clipCand}、瓦片候选 {ca.Count}×{cb.Count}={ca.Count * cb.Count}" +
                           $"｜接触 {viaClip.Count} 个逐项一致");
        }

        [Fact]
        public void SubsetCollection_Matches_ClipPath()
        {
            // 全索引子集 == clip 路径（大裁剪框）：接触集逐项一致
            var a = RandomBoxes(120, 400.0, 31);
            var b = RandomBoxes(120, 400.0, 32);
            var huge = 1e9;
            var lo = new DVector3(-huge, -huge, -huge);
            var hi = new DVector3(huge, huge, huge);

            var viaClip = new List<CollisionContactPoint>();
            CombatManager.CollectPartContacts(a, b, lo, hi, viaClip, 8);

            var idxA = new List<int>(a.Count);
            var idxB = new List<int>(b.Count);
            for (int i = 0; i < a.Count; i++) idxA.Add(i);
            for (int j = 0; j < b.Count; j++) idxB.Add(j);
            var viaIndex = new List<CollisionContactPoint>();
            CombatManager.CollectPartContactsByIndex(a, idxA, b, idxB, viaIndex, 8);

            Assert.Equal(viaClip.Count, viaIndex.Count);
            for (int k = 0; k < viaClip.Count; k++)
            {
                Assert.Equal(viaClip[k].Normal, viaIndex[k].Normal);
                Assert.Equal(viaClip[k].Penetration, viaIndex[k].Penetration, 12);
                Assert.Equal(viaClip[k].Point, viaIndex[k].Point);
            }
            _out.WriteLine($"[瓦片索引] 子集收集 == clip 路径：{viaClip.Count} 个接触逐项一致");
        }

        [Fact]
        public void Build_Validates()
        {
            var boxes = RandomBoxes(2000, 2000.0, 7);
            var idx = TilePartIndex.Build(boxes);
            Assert.True(idx.Validate(boxes, out var err), err);
            Assert.Equal(boxes.Count, idx.EntryCount);
            Assert.True(idx.NodeCount >= 1);
            _out.WriteLine($"[瓦片索引] 件 {boxes.Count}｜节点 {idx.NodeCount}｜条目 {idx.EntryCount}｜根 {idx.RootSize:F0} m");
        }

        [Fact]
        public void Query_Is_Superset_Of_Overlaps_NoDuplicates()
        {
            var boxes = RandomBoxes(1500, 1500.0, 11);
            var idx = TilePartIndex.Build(boxes);
            var rnd = new Random(99);
            int probes = 0, overlaps = 0;

            for (int t = 0; t < 200; t++)
            {
                var c = new DVector3((rnd.NextDouble() - 0.5) * 1200,
                                     (rnd.NextDouble() - 0.5) * 1200,
                                     (rnd.NextDouble() - 0.5) * 1200);
                double s = 20.0 + rnd.NextDouble() * 300.0;
                var lo = c - new DVector3(s, s, s) * 0.5;
                var hi = c + new DVector3(s, s, s) * 0.5;

                var cand = new List<int>();
                idx.Query(lo, hi, cand);

                var seen = new bool[boxes.Count];
                for (int i = 0; i < cand.Count; i++)
                {
                    Assert.False(seen[cand[i]], $"件 {cand[i]} 被重复收集");
                    seen[cand[i]] = true;
                }

                for (int i = 0; i < boxes.Count; i++)
                {
                    var b = boxes[i];
                    bool hit = b.Min.x < hi.x && b.Max.x > lo.x
                            && b.Min.y < hi.y && b.Max.y > lo.y
                            && b.Min.z < hi.z && b.Max.z > lo.z;
                    if (!hit) continue;
                    overlaps++;
                    Assert.True(seen[i], $"位姿 {t}：与查询框相交的件 {i} 漏了");
                }
                probes++;
            }

            _out.WriteLine($"[瓦片索引] 查询 {probes} 次、相交件 {overlaps} 个：零漏、零重复");
        }

        [Fact]
        public void Build_Is_Deterministic()
        {
            var boxes = RandomBoxes(1000, 1000.0, 23);
            var a = TilePartIndex.Build(boxes);
            var b = TilePartIndex.Build(boxes);
            Assert.Equal(a.NodeCount, b.NodeCount);
            Assert.Equal(a.EntryCount, b.EntryCount);
            Assert.Equal(a.RootSize, b.RootSize);

            var qa = new List<int>();
            var qb = new List<int>();
            var lo = new DVector3(-50, -50, -50);
            var hi = new DVector3(50, 50, 50);
            a.Query(lo, hi, qa);
            b.Query(lo, hi, qb);
            Assert.Equal(qa, qb);
        }

        // ───────────── B：节点对配对（2026-11-28，授权件追加 B） ─────────────

        /// <summary>把 B 的件平移到"世界 − posB"后建索引，按生产口径跑 `CollectPairs`。
        /// 返回的 `(i,j)` 里 i/j 是**原始列表**下标（与 `CollectPartContactsByPairs` 同一口径）。</summary>
        private static List<long> NodePairs(List<CombatManager.PartAabb> a, List<CombatManager.PartAabb> b,
            DVector3 posB, DVector3 lo, DVector3 hi, int budget, out int visited, out bool ok)
        {
            var idxA = TilePartIndex.Build(a);
            var localB = new List<CombatManager.PartAabb>(b.Count);
            for (int i = 0; i < b.Count; i++)
                localB.Add(new CombatManager.PartAabb(b[i].Min - posB, b[i].Max - posB, b[i].Order));
            var idxB = TilePartIndex.Build(localB);
            var pairs = new List<long>();
            ok = idxA.CollectPairs(idxB, posB, lo, hi, pairs, budget, out visited);
            return pairs;
        }

        private static (DVector3 lo, DVector3 hi) ClipOf(List<CombatManager.PartAabb> a,
            List<CombatManager.PartAabb> b)
        {
            static (DVector3 lo, DVector3 hi) Union(List<CombatManager.PartAabb> list)
            {
                var lo = list[0].Min;
                var hi = list[0].Max;
                for (int i = 1; i < list.Count; i++)
                {
                    lo = DVector3.Min(lo, list[i].Min);
                    hi = DVector3.Max(hi, list[i].Max);
                }
                return (lo, hi);
            }
            var ua = Union(a);
            var ub = Union(b);
            return (DVector3.Max(ua.lo, ub.lo), DVector3.Min(ua.hi, ub.hi));
        }

        private static bool Overlaps(in CombatManager.PartAabb x, in CombatManager.PartAabb y)
            => x.Max.x > y.Min.x && x.Min.x < y.Max.x
            && x.Max.y > y.Min.y && x.Min.y < y.Max.y
            && x.Max.z > y.Min.z && x.Min.z < y.Max.z;

        [Fact]
        public void NodePairs_Superset_Of_TruePairs_NoDuplicates()
        {
            var rnd = new Random(4242);
            int poses = 0, truePairs = 0, candPairs = 0, extra = 0;

            for (int t = 0; t < 40; t++)
            {
                var a = RandomBoxes(90, 500.0, 100 + t);
                var b = RandomBoxes(90, 500.0, 900 + t);
                // 让 B 靠近 A：平移量按区间抽样（含"擦边"与"深重叠"两种）
                var posB = new DVector3((rnd.NextDouble() - 0.3) * 400.0,
                                        (rnd.NextDouble() - 0.5) * 200.0,
                                        (rnd.NextDouble() - 0.5) * 200.0);
                for (int i = 0; i < b.Count; i++)
                    b[i] = new CombatManager.PartAabb(b[i].Min + posB, b[i].Max + posB, b[i].Order);
                // 上面的写法让 b 的"世界"盒已是真实位置；索引侧再减 posB ⇒ 等价于两船体系。

                var clip = ClipOf(a, b);
                if (clip.lo.x >= clip.hi.x || clip.lo.y >= clip.hi.y || clip.lo.z >= clip.hi.z) continue;

                var pairs = NodePairs(a, b, posB, clip.lo, clip.hi, int.MaxValue,
                    out _, out bool ok);
                Assert.True(ok);

                var seen = new HashSet<long>();
                candPairs += pairs.Count;
                for (int k = 0; k < pairs.Count; k++)
                {
                    Assert.True(seen.Add(pairs[k]), $"候选重复 ({pairs[k] >> 32},{pairs[k] & 0xFFFFFFFF})");
                    if (k > 0) Assert.True(pairs[k - 1] < pairs[k], "候选未按 (i,j) 升序");
                }

                var cand = new bool[a.Count, b.Count];
                for (int k = 0; k < pairs.Count; k++)
                    cand[(int)(pairs[k] >> 32), (int)(pairs[k] & 0xFFFFFFFF)] = true;

                for (int i = 0; i < a.Count; i++)
                    for (int j = 0; j < b.Count; j++)
                    {
                        if (!Overlaps(a[i], b[j])) continue;
                        truePairs++;
                        Assert.True(cand[i, j], $"位姿 {t}：真对 ({i},{j}) 漏了");
                    }
                for (int i = 0; i < a.Count; i++)
                    for (int j = 0; j < b.Count; j++)
                        if (cand[i, j] && !Overlaps(a[i], b[j])) extra++;
                poses++;
            }

            _out.WriteLine($"[节点对] 位姿 {poses} 个：真对 {truePairs}、候选 {candPairs}（多出 {extra} 条被窄相过滤）" +
                           $"｜零漏、零重复、升序");
            Assert.True(poses >= 20, $"有效位姿太少（{poses}），抽样口径没覆盖到");
        }

        [Fact]
        public void NodePairs_Contacts_Match_Clip_ItemByItem()
        {
            static List<CombatManager.PartAabb> Ship(DVector3 pos, int seed)
            {
                var list = new List<CombatManager.PartAabb>(256);
                int id = 0;
                for (int z = 0; z < 4; z++)
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++)
                        {
                            var c = pos + new DVector3(x * 4.0, y * 4.0, z * 4.0);
                            var h = new DVector3(1.0, 1.0, 1.0);
                            list.Add(new CombatManager.PartAabb(c - h, c + h, id++));
                        }
                return list;
            }

            foreach (var posB in new[]
                     {
                         new DVector3(20.0, 0, 0),    // 边缘重叠（x 向约 8 m）
                         new DVector3(5.0, 3.0, 2.0), // 深重叠
                     })
            {
                var a = Ship(DVector3.zero, 1);
                var bRaw = Ship(DVector3.zero, 2);
                var b = new List<CombatManager.PartAabb>(bRaw.Count);
                for (int i = 0; i < bRaw.Count; i++)
                    b.Add(new CombatManager.PartAabb(bRaw[i].Min + posB, bRaw[i].Max + posB, bRaw[i].Order));

                var clip = ClipOf(a, b);
                var pairs = NodePairs(a, b, posB, clip.lo, clip.hi, int.MaxValue,
                    out int visited, out bool ok);
                Assert.True(ok);

                var viaClip = new List<CollisionContactPoint>();
                CombatManager.CollectPartContacts(a, b, clip.lo, clip.hi, viaClip, 8);

                var viaPairs = new List<CollisionContactPoint>();
                CombatManager.CollectPartContactsByPairs(a, b, pairs, viaPairs, 8);

                Assert.Equal(viaClip.Count, viaPairs.Count);
                for (int k = 0; k < viaClip.Count; k++)
                {
                    Assert.Equal(viaClip[k].Normal, viaPairs[k].Normal);
                    Assert.Equal(viaClip[k].Penetration, viaPairs[k].Penetration, 12);
                    Assert.Equal(viaClip[k].Point, viaPairs[k].Point);
                }
                _out.WriteLine($"[节点对] 256+256 posB=({posB.x:F0},{posB.y:F0},{posB.z:F0})：" +
                               $"候选 {pairs.Count}、访问节点 {visited}、接触 {viaClip.Count} 个逐项一致");
            }
        }

        [Fact]
        public void NodePairs_OverBudget_FallsBack_NoTruncation()
        {
            var a = RandomBoxes(120, 200.0, 5);
            var b = RandomBoxes(120, 200.0, 6);
            var clip = ClipOf(a, b);
            var full = NodePairs(a, b, DVector3.zero, clip.lo, clip.hi, int.MaxValue, out _, out bool okFull);
            Assert.True(okFull);
            Assert.True(full.Count > 10, "样本没有足够候选，判不了预算");

            int budget = full.Count - 1;
            var cut = NodePairs(a, b, DVector3.zero, clip.lo, clip.hi, budget, out _, out bool okCut);
            Assert.False(okCut, "超预算必须返回 false");
            Assert.Empty(cut);   // 不许静默截断：整批清空由调用方回退 clip

            var exact = NodePairs(a, b, DVector3.zero, clip.lo, clip.hi, full.Count, out _, out bool okExact);
            Assert.True(okExact, "恰好等于预算必须成功");
            Assert.Equal(full.Count, exact.Count);
            _out.WriteLine($"[节点对] 预算护栏：全部 {full.Count}、预算 {budget} ⇒ 回退；预算 {full.Count} ⇒ 成功");
        }

        [Fact]
        public void NodePairs_Are_Deterministic()
        {
            var a = RandomBoxes(200, 300.0, 77);
            var b = RandomBoxes(200, 300.0, 78);
            var clip = ClipOf(a, b);
            var pa = NodePairs(a, b, DVector3.zero, clip.lo, clip.hi, int.MaxValue, out int v1, out bool ok1);
            var pb = NodePairs(a, b, DVector3.zero, clip.lo, clip.hi, int.MaxValue, out int v2, out bool ok2);
            Assert.True(ok1 && ok2);
            Assert.Equal(pa, pb);
            Assert.Equal(v1, v2);
            _out.WriteLine($"[节点对] 确定性：两次配对序列逐项相同（{pa.Count} 对、访问 {v1}）");
        }

        /// <summary>研究件里的"圆筒壳 2000 擦边"：报候选量/访问节点/µs，并与任务书目标（≤4000 对、≤1000 节点）对照。
        /// **判据只卡正确性**（零漏/等价）；候选量目标是读数项，不达标时这里只如实打印，不许折算成通过。</summary>
        [Fact]
        public void NodePairs_Shell2000_EdgeTouch_Measures_Candidates()
        {
            static List<CombatManager.PartAabb> CylinderShell(int n, double radius, double length)
            {
                var parts = new List<SpacePart>(n);
                int perRing = Math.Max(1, n / 4);
                for (int ring = 0; ring < 4; ring++)
                {
                    double z = -length / 2 + (ring + 0.5) * (length / 4);
                    for (int i = 0; i < perRing; i++)
                    {
                        double ang = 2.0 * Math.PI * i / perRing;
                        parts.Add(new SpacePart
                        {
                            partId = parts.Count + 1,
                            defName = "PF_ShipPart_Cube",
                            positionShip = new DVector3(Math.Cos(ang) * radius, Math.Sin(ang) * radius, z),
                            boundsSizeShip = new DVector3(40.0, 6.0, 40.0),
                            rotationShip = DQuaternion.AngleAxis(ang, new DVector3(0, 0, 1)),
                            hp = 100f,
                        });
                    }
                }
                var boxes = new List<CombatManager.PartAabb>(parts.Count);
                for (int i = 0; i < parts.Count; i++)
                {
                    VoxelShipSource.PartAabbLocal(parts[i], out var lo, out var hi);
                    boxes.Add(new CombatManager.PartAabb(lo, hi, i));
                }
                return boxes;
            }

            var a = CylinderShell(2000, 500.0, 1000.0);
            var b = CylinderShell(2000, 500.0, 1000.0);
            var posB = new DVector3(980.0, 0, 0);   // 擦边：两壳仅 x∈[460,520] 的带重叠
            for (int i = 0; i < b.Count; i++)
                b[i] = new CombatManager.PartAabb(b[i].Min + posB, b[i].Max + posB, b[i].Order);

            var idxA = TilePartIndex.Build(a);
            Assert.True(idxA.Validate(a, out var err), err);
            var localB = new List<CombatManager.PartAabb>(b.Count);
            for (int i = 0; i < b.Count; i++)
                localB.Add(new CombatManager.PartAabb(b[i].Min - posB, b[i].Max - posB, b[i].Order));
            var idxB = TilePartIndex.Build(localB);
            Assert.True(idxB.Validate(localB, out var errB), errB);

            var clip = ClipOf(a, b);
            var pairs = new List<long>();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            idxA.CollectPairs(idxB, posB, clip.lo, clip.hi, pairs, int.MaxValue, out int visited);
            double us = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1e6
                        / System.Diagnostics.Stopwatch.Frequency;

            // 与旧"区域候选 × 笛卡尔积"对比（同一裁剪区）
            var qa = new List<int>();
            var qb = new List<int>();
            idxA.Query(clip.lo, clip.hi, qa);
            idxB.Query(clip.lo - posB, clip.hi - posB, qb);

            // 真对（暴力）
            int truth = 0;
            for (int i = 0; i < a.Count; i++)
                for (int j = 0; j < b.Count; j++)
                {
                    if (!Overlaps(a[i], b[j])) continue;
                    truth++;
                }

            var cand = new HashSet<long>(pairs);
            for (int i = 0; i < a.Count; i++)
                for (int j = 0; j < b.Count; j++)
                    if (Overlaps(a[i], b[j]))
                        Assert.True(cand.Contains(((long)i << 32) | (uint)j), $"真对 ({i},{j}) 漏了");

            var viaClip = new List<CollisionContactPoint>();
            CombatManager.CollectPartContacts(a, b, clip.lo, clip.hi, viaClip, 8);
            var viaPairs = new List<CollisionContactPoint>();
            CombatManager.CollectPartContactsByPairs(a, b, pairs, viaPairs, 8);
            Assert.Equal(viaClip.Count, viaPairs.Count);
            for (int k = 0; k < viaClip.Count; k++)
            {
                Assert.Equal(viaClip[k].Normal, viaPairs[k].Normal);
                Assert.Equal(viaClip[k].Penetration, viaPairs[k].Penetration, 12);
                Assert.Equal(viaClip[k].Point, viaPairs[k].Point);
            }

            _out.WriteLine($"[壳 2000 擦边] 节点 {idxA.NodeCount}｜裁剪区 {clip.hi.x - clip.lo.x:F0}×" +
                           $"{clip.hi.y - clip.lo.y:F0}×{clip.hi.z - clip.lo.z:F0} m" +
                           $"｜旧笛卡尔积 {qa.Count}×{qb.Count}={(long)qa.Count * qb.Count}" +
                           $"｜节点对 {pairs.Count}（访问节点 {visited}，{us:F0} µs）｜真对 {truth}" +
                           $"｜接触 {viaClip.Count} 个逐项一致");
            _out.WriteLine($"[壳 2000 擦边] 任务书目标：候选 ≤4000 对、访问节点 ≤1000 ⇒ " +
                           (pairs.Count <= 4000 && visited <= 1000
                               ? "达标"
                               : $"未达标（候选 {pairs.Count} / 访问 {visited}）——根因：零件 40 m 卡在 64 m 层，"
                                 + $"节点对粒度 = 零件尺寸（研究 §5），剪枝下限就是 (件/节点)²"));
        }
    }
}
