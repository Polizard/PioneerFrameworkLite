using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework.Combat;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 体素碰撞的**游戏内验收器**（2026-11-27）：不接生产分派，直接调用新路径。
    ///
    /// 覆盖：
    ///   1. `VoxelGridCollision.Resolve` 在两条程序生成船上跑通：接触数 1..8、深度 >0、确定性、单次耗时
    ///   2. `MapVoxelSource.Build(map)` 把当前 Map 变成体素：格数/表面数/高度、构建耗时
    ///
    /// 口径：
    ///   · 表是**运行时本地构建的 identity 桶**（4 桶），不是 13.61 MB 的资产 —— 资产加载未接
    ///   · 只验算法在真实帧里跑得通、真实耗时；**不验**与求解器/CCD 的联动
    ///
    /// 判据失败 → `PflTestKit` 的 FAIL；没有当前地图 → UNCHECKED（不是 PASS）。
    /// </summary>
    public static class VoxelAcceptanceRunner
    {
        private const int TableN = 16, TableDelta = 250;

        public static void Run()
        {
            PflTestKit.Reset();
            // 生产接线状态（2026-11-28）：开关 + 宿主数 + 累计接管数。
            // 宿主=0 ⇒ 生产分派**一对都没接管**（`VoxelPartRegistry.Attach` 尚未由装配线调用），
            // 此时开/关只做"不崩"冒烟；G2 的生产对拍必须等宿主接上才算数。
            Log.Message($"[体素验收] 生产分派：体素路径常开（2026-11-28 P5 总闸已删）" +
                        $"｜累计接管={CombatManager.VoxelHandledCount}｜{VoxelHostBinding.DebugLine()}");
            if (VoxelPartRegistry.Count == 0)
            {
                Log.Message("[体素验收] 生产 G2（旧 SAT vs 盒路径）：UNCHECKED —— 体素宿主=0" +
                            "（开关关，或船还没挂上）；开/关行为应完全一致（只验不崩）。");
            }
            else
            {
                Log.Message($"[体素验收] 生产 G2（旧 SAT vs 盒路径）：宿主 {VoxelPartRegistry.Count} 艘已挂；" +
                            "开/关接触集逐项对拍仍需在交战帧手工记录（本验收未自动做）。");
            }
            CaseCollision();
            CaseG2();
            CaseMapVoxelize();
            CasePrepareStep();
            CaseHostWiring();
        }

        // ── 1. 两条程序生成船的窄相 ──────────────────────────────
        private static void CaseCollision()
        {
            PflTestKit.Begin("体素窄相（程序船）", "体素");

            var table = BuildTableFor(0.0, out bool tableOk);
            PflTestKit.Check(PflTestKit.Kind.Invariant, tableOk, "本地表构建并加载", "单桶 512 B（按位姿现场建）");

            // 大板 128×128×6：越界裁剪的效果要在大面积上才看得出来
            var a = MakeSlab(128, 128, 6);
            var b = MakeSlab(128, 128, 6);
            PflTestKit.Check(PflTestKit.Kind.Invariant, a != null && b != null, "网格构建", "128×128×6");
            if (a == null || b == null || table == null) { PflTestKit.End(); return; }

            var buf = new CollisionContactPoint[8];

            // 近距：B 偏移 0.5 m → 应有接触
            int n = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                               b, new DVector3(0.5, 0, 0), DQuaternion.identity,
                                               table, buf);
            PflTestKit.Check(PflTestKit.Kind.Value, n >= 1 && n <= 8, "接触数 1..8", "n=" + n);

            bool depthOk = true, normalOk = true;
            for (int i = 0; i < n; i++)
            {
                if (!(buf[i].Penetration > 0)) depthOk = false;
                var nr = buf[i].Normal;
                double len = Math.Sqrt(nr.x * nr.x + nr.y * nr.y + nr.z * nr.z);
                if (len < 0.999 || len > 1.001) normalOk = false;
            }
            PflTestKit.Check(PflTestKit.Kind.Invariant, depthOk, "深度 > 0");
            PflTestKit.Check(PflTestKit.Kind.Invariant, normalOk, "法向单位长");

            // 远距：300 m 外 → 0
            int far = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                 b, new DVector3(300, 0, 0), DQuaternion.identity,
                                                 table, buf);
            PflTestKit.Check(PflTestKit.Kind.Invariant, far == 0, "远处无接触", "n=" + far);

            // 确定性
            var p = new CollisionContactPoint[8];
            var q = new CollisionContactPoint[8];
            int n1 = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                b, new DVector3(0.5, 0.5, 0), DQuaternion.identity, table, p);
            int n2 = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                b, new DVector3(0.5, 0.5, 0), DQuaternion.identity, table, q);
            bool same = n1 == n2;
            for (int i = 0; same && i < n1; i++) same = Math.Abs(p[i].Penetration - q[i].Penetration) < 1e-12;
            PflTestKit.Check(PflTestKit.Kind.Invariant, same, "确定性");

            // 预热（JIT 不进样本）：逐格路径先跑 2 次再计时
            for (int w = 0; w < 2; w++)
                VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                           b, new DVector3(0.5, 0.5, 0), DQuaternion.identity, table, buf);

            // 连续碰撞 20 次：位置固定、旋转 0°→12°（保证每次都接触）
            VoxelGridCollision.ResetProbe();
            var sw = new Stopwatch();
            double totalUs = 0, maxUs = 0;
            int totalContacts = 0;
            for (int i = 0; i < 20; i++)
            {
                double deg = i * (12.0 / 19.0);
                var rot = i == 0 ? DQuaternion.identity
                                 : DQuaternion.AngleAxis(deg * Math.PI / 180.0, new DVector3(0, 0, 1));
                var pos = new DVector3(127.5, 0.5, 0);

                // 每个位姿用**自己那张表**（建表不计时）
                var ti = BuildTableFor(deg, out bool tbOk);
                if (!tbOk) { Log.Warning("[体素验收] 位姿表构建失败"); continue; }

                sw.Restart();
                int got = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                     b, pos, rot, ti, buf);
                sw.Stop();
                double us = sw.Elapsed.TotalMilliseconds * 1000.0;
                totalUs += us;
                if (us > maxUs) maxUs = us;
                totalContacts += got;
            }

            double avgUs = totalUs / 20.0;
            Log.Message($"[体素验收] 连续 20 次：平均 {avgUs:F1} µs/次，最慢 {maxUs:F1} µs，接触合计 {totalContacts}");
            Log.Message($"[体素验收] 对齐（相对旋转 ≤2°）：{VoxelGridCollision.ProbeAligned}/{VoxelGridCollision.ProbeCalls}");

            // ── 盒分解路径（贪心合并 → 盒对盒 SAT）──
            var swb = new Stopwatch();
            swb.Restart();
            var ba = VoxelBoxSet.Build(a);
            var bb = VoxelBoxSet.Build(b);
            swb.Stop();

            // 预热（JIT 不进样本）：盒路径先跑 3 次再计时
            for (int w = 0; w < 3; w++)
                VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                          bb, new DVector3(127.5, 0.5, 0), DQuaternion.identity, buf);

            double totalBoxUs = 0, maxBoxUs = 0;
            int boxContacts = 0;
            int boxCallsWithContact = 0;
            double boxDepthSum = 0;
            for (int i = 0; i < 20; i++)
            {
                double deg = i * (12.0 / 19.0);
                var brot = i == 0 ? DQuaternion.identity
                                  : DQuaternion.AngleAxis(deg * Math.PI / 180.0, new DVector3(0, 0, 1));
                var bpos = new DVector3(127.5, 0.5, 0);

                sw.Restart();
                int got = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                                    bb, bpos, brot, buf);
                sw.Stop();
                double us = sw.Elapsed.TotalMilliseconds * 1000.0;
                totalBoxUs += us;
                if (us > maxBoxUs) maxBoxUs = us;
                boxContacts += got;
                if (got > 0) { boxDepthSum += buf[0].Penetration; boxCallsWithContact++; }
            }

            Log.Message($"[体素验收] 盒分解：{ba.Count}+{bb.Count} 个盒子（128×128×6 实心板），构建 {swb.Elapsed.TotalMilliseconds:F1} ms");
            Log.Message($"[体素验收] 盒对盒 连续 20 次：平均 {totalBoxUs / 20.0:F1} µs/次，最慢 {maxBoxUs:F1} µs，接触合计 {boxContacts}，最深平均 {boxDepthSum / Math.Max(1, boxCallsWithContact):F3} m/次");

            PflTestKit.Check(PflTestKit.Kind.Value, ba.Count >= 1 && bb.Count >= 1, "盒分解非空", $"{ba.Count}+{bb.Count}");
            PflTestKit.Check(PflTestKit.Kind.Value, boxContacts >= 20, "盒路径每次都有接触", $"合计 {boxContacts}");

            // 判据拆分（2026-11-28）：
            //   · 逐格路径**只作 oracle**（handoff §1 基线 694 µs），它不是生产闸门 ⇒ 用 3× 基线做回归闸门；
            //   · 生产闸门看盒路径（实测热态 ~1 µs/次，留 50× 余量吸收慢机/GC）。
            double boxAvgUs = totalBoxUs / 20.0;
            PflTestKit.Check(PflTestKit.Kind.Value, avgUs < 2000.0,
                "逐格 oracle 回归 < 2000 µs（基线 694×3；非生产闸门）", $"{avgUs:F1} µs");
            PflTestKit.Check(PflTestKit.Kind.Value, totalContacts >= 20, "每次都有接触", $"合计 {totalContacts}");
            PflTestKit.Check(PflTestKit.Kind.Value, boxAvgUs < 50.0, "盒路径 平均 < 50 µs/次（生产）", $"{boxAvgUs:F2} µs");

            PflTestKit.End();
        }

        // ── 2. 当前 Map → 体素 ──────────────────────────────────
        private static void CaseMapVoxelize()
        {
            PflTestKit.Begin("Map 体素化", "体素");

            var map = Find.CurrentMap;
            if (map == null)
            {
                PflTestKit.Unchecked("Map 体素化", "没有当前地图");
                return;
            }

            var sw = new Stopwatch();
            sw.Restart();
            var grid = MapVoxelSource.Build(map);
            sw.Stop();

            if (grid == null)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "Map 构建体素", "返回 null");
                PflTestKit.End();
                return;
            }

            PflTestKit.Check(PflTestKit.Kind.Invariant, grid.Nx == map.Size.x && grid.Ny == map.Size.z,
                "尺寸与 Map 一致", $"{grid.Nx}×{grid.Ny}");
            PflTestKit.Check(PflTestKit.Kind.Invariant, grid.Nz == VoxelColumnTemplate.TotalHeight,
                "高度 = 模板 6 m", "Nz=" + grid.Nz);
            PflTestKit.Check(PflTestKit.Kind.Value, grid.SurfaceCount > 0, "有表面格", "surface=" + grid.SurfaceCount);

            Log.Message($"[体素验收] Map {map.Size.x}×{map.Size.z} → 网格 {grid.Nx}×{grid.Ny}×{grid.Nz}，" +
                        $"表面 {grid.SurfaceCount} 格，构建 {sw.Elapsed.TotalMilliseconds:F1} ms");

            // 厚度直方图：3×3×3 窗口里的实体格数，决定 stride 采样能覆盖多少表面
            //   ≤4  细结构（栏杆/天线/1 m 板边）
            //   5–9  1 m 厚地板/屋顶
            //   10–18  2 m 级
            //   19–27  厚体（4 m 舱壁、实心块）
            var surf = grid.Surface;
            int b4 = 0, b9 = 0, b18 = 0, b27 = 0;
            for (int i = 0; i < surf.Length; i++)
            {
                int idx = surf[i];
                int z = idx / (grid.Nx * grid.Ny);
                int r = idx % (grid.Nx * grid.Ny);
                int y = r / grid.Nx, x = r % grid.Nx;

                int cnt = 0;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            if (grid.IsSolid(x + dx, y + dy, z + dz)) cnt++;

                if (cnt <= 4) b4++;
                else if (cnt <= 9) b9++;
                else if (cnt <= 18) b18++;
                else b27++;
            }

            int total = Math.Max(1, surf.Length);
            double p4 = 100.0 * b4 / total, p9 = 100.0 * b9 / total;
            double p18 = 100.0 * b18 / total, p27 = 100.0 * b27 / total;
            Log.Message($"[体素验收] 表面厚度分布（3×3×3 实体数）：≤4={p4:F1}% 5–9={p9:F1}% 10–18={p18:F1}% 19–27={p27:F1}%");
            Log.Message($"[体素验收] ⇒ stride 4 可采样（厚度≥4 m）约占 {p27:F1}%；stride 2 可采样（厚度≥2 m）约占 {p18 + p27:F1}%");

            // 真实 Map 船的盒分解：格子数 → 盒子数，这决定生产环境的成本
            var swBox = new Stopwatch();
            swBox.Restart();
            var boxSet = VoxelBoxSet.Build(grid);
            swBox.Stop();
            double greedyMs = swBox.Elapsed.TotalMilliseconds;

            swBox.Restart();
            var layered = VoxelBoxSet.BuildLayered(grid);
            swBox.Stop();
            double layeredMs = swBox.Elapsed.TotalMilliseconds;

            Log.Message($"[体素验收] Map 盒分解：{grid.SurfaceCount} 表面格 → 3D贪心 {boxSet.Count} 盒（{greedyMs:F1} ms）｜逐层+合并 {layered.Count} 盒（{layeredMs:F1} ms）");
            PflTestKit.Check(PflTestKit.Kind.Value, boxSet.Count > 0 && layered.Count > 0, "Map 盒分解非空", $"{boxSet.Count}/{layered.Count}");
            PflTestKit.Check(PflTestKit.Kind.Value, layered.Count <= boxSet.Count,
                "逐层不劣于 3D 贪心", $"{layered.Count} ≤ {boxSet.Count}");

            // 攒批修复：改 8 格 → 一步修完（两种配置对比）
            {
                var rndSeed = 20261128;
                (double us, int inc, int full, int rebuilds) RunCfg(bool dual, double th)
                {
                    var g2 = MapVoxelSource.Build(map);
                    if (g2 == null) return (0, 0, 0, 0);
                    bool oldDual = VoxelBoxSet.DualOrder;
                    double oldTh = VoxelBoxSet.ThresholdFactor;
                    VoxelBoxSet.DualOrder = dual;
                    VoxelBoxSet.ThresholdFactor = th;
                    try
                    {
                        var st = VoxelBoxSet.Of(g2);
                        int baseline = st.Count;
                        int rebuilds = 0;
                        var rnd2 = new Random(rndSeed);
                        double total = 0;
                        int rounds2 = 20, lastCount = st.Count, lastFull = st.Count;
                        for (int r = 0; r < rounds2; r++)
                        {
                            for (int k = 0; k < 8; k++)
                            {
                                int x = rnd2.Next(1, g2.Nx - 1), y = rnd2.Next(1, g2.Ny - 1), z = rnd2.Next(0, g2.Nz);
                                g2.SetCell(x, y, z, !g2.IsSolid(x, y, z));
                            }
                            var before = g2.CachedBoxes;
                            sw.Restart();
                            var rep = VoxelBoxSet.ApplyDirty(g2);
                            sw.Stop();
                            total += sw.Elapsed.TotalMilliseconds * 1000.0;
                            if (!ReferenceEquals(before, rep) && rep.Baseline != baseline) { rebuilds++; baseline = rep.Baseline; }
                            lastCount = rep.Count;
                            lastFull = VoxelBoxSet.BuildLayered(g2).Count;
                            _ = lastCount;
                        }
                        return (total / rounds2, lastCount, lastFull, rebuilds);
                    }
                    finally
                    {
                        VoxelBoxSet.DualOrder = oldDual;
                        VoxelBoxSet.ThresholdFactor = oldTh;
                    }
                }

                var c1 = RunCfg(true, 1.35);
                Log.Message($"[体素验收] 攒批修复 A（双序+1.35）：平均 {c1.us:F1} µs/步，增量 {c1.inc} 盒 ｜ 全量 {c1.full} 盒（偏差 {(c1.inc - c1.full) * 100.0 / Math.Max(1, c1.full):F1}%），重建 {c1.rebuilds} 次");

                var c2 = RunCfg(false, 2.0);
                Log.Message($"[体素验收] 攒批修复 B（单序+2.0） ：平均 {c2.us:F1} µs/步，增量 {c2.inc} 盒 ｜ 全量 {c2.full} 盒（偏差 {(c2.inc - c2.full) * 100.0 / Math.Max(1, c2.full):F1}%），重建 {c2.rebuilds} 次");

                PflTestKit.Check(PflTestKit.Kind.Value, c1.us < 500.0, "攒批修复 < 500 µs/步", $"{c1.us:F1} µs");
            }

            // 真实规模：同一艘船的两份盒集互相碰撞（宽相 + SAT + 流形）
            var mapBuf = new CollisionContactPoint[8];
            double totalMapUs = 0, maxMapUs = 0;
            int mapContacts = 0;
            for (int i = 0; i < 10; i++)
            {
                var mp = new DVector3(grid.Nx * 0.5 + 0.5 + i * 0.1, 12.0, 0.0);
                sw.Restart();
                int got = VoxelBoxCollision.Resolve(layered, DVector3.zero, DQuaternion.identity,
                                                    layered, mp, DQuaternion.identity, mapBuf);
                sw.Stop();
                double us = sw.Elapsed.TotalMilliseconds * 1000.0;
                totalMapUs += us;
                if (us > maxMapUs) maxMapUs = us;
                mapContacts += got;
            }
            Log.Message($"[体素验收] Map 规模盒对（{layered.Count}×{layered.Count} 盒）连续 10 次：平均 {totalMapUs / 10.0:F1} µs/次，最慢 {maxMapUs:F1} µs，接触合计 {mapContacts}");

            PflTestKit.End();
        }

        // ── 3. G2 对拍：同一帧，逐格 oracle vs 盒路径 ─────────────
        private static void CaseG2()
        {
            PflTestKit.Begin("G2 对拍（逐格 oracle vs 盒路径）", "体素");

            var a = MakeSlab(24, 24, 3);
            var b = MakeSlab(24, 24, 3);
            if (a == null || b == null)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "网格构建", "null");
                PflTestKit.End();
                return;
            }
            var ba = VoxelBoxSet.Build(a);
            var bb = VoxelBoxSet.Build(b);
            var gbuf = new CollisionContactPoint[8];
            var bbuf = new CollisionContactPoint[8];
            var pos = new DVector3(23.5, 0.5, 0.0);   // A=[0,24]²，B 原点 23.5 ⇒ x 向重叠 0.5 m

            // ── 基准位姿（0°）：求解器契约逐项对 ──
            var t0 = BuildTableFor(0.0, out bool t0ok);
            int ng0 = t0ok ? VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity, b, pos, DQuaternion.identity, t0, gbuf) : 0;
            int nb0 = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity, bb, pos, DQuaternion.identity, bbuf);
            var gc0 = DeepestContact(gbuf, ng0);
            var bc0 = DeepestContact(bbuf, nb0);

            bool depthOk = Math.Abs(gc0.Penetration - 0.5) <= 0.025 && Math.Abs(bc0.Penetration - 0.5) <= 0.025;
            bool boxNormalOk = bc0.Normal.x > 0.99 && Math.Abs(bc0.Normal.y) < 1e-12 && Math.Abs(bc0.Normal.z) < 1e-12;
            bool gridNormalOk = gc0.Normal.x < -0.99 && Math.Abs(gc0.Normal.y) < 1e-12 && Math.Abs(gc0.Normal.z) < 1e-12;
            bool pointsOk = bc0.Point.x > 23.0 && bc0.Point.x < 25.0 && gc0.Point.x > 23.0 && gc0.Point.x < 25.0;

            Log.Message($"[体素验收] G2 基准 0°：接触 {ng0}/{nb0}｜深度 {gc0.Penetration:F3}/{bc0.Penetration:F3}" +
                        $"｜法向 grid=({gc0.Normal.x:F0},{gc0.Normal.y:F0},{gc0.Normal.z:F0}) box=({bc0.Normal.x:F0},{bc0.Normal.y:F0},{bc0.Normal.z:F0})" +
                        $"｜点 x={gc0.Point.x:F2}/{bc0.Point.x:F2}");
            PflTestKit.Check(PflTestKit.Kind.Invariant, ng0 >= 1 && nb0 >= 1, "基准位姿有接触", $"{ng0}/{nb0}");
            PflTestKit.Check(PflTestKit.Kind.Invariant, depthOk, "基准深度=0.500（±5%）", $"{gc0.Penetration:F3}/{bc0.Penetration:F3}");
            PflTestKit.Check(PflTestKit.Kind.Invariant, boxNormalOk, "盒法向=+X（A→B，求解器契约）",
                $"({bc0.Normal.x:F0},{bc0.Normal.y:F0},{bc0.Normal.z:F0})");
            PflTestKit.Check(PflTestKit.Kind.Invariant, gridNormalOk, "逐格法向=−X（B→A，oracle 口径，接求解器前须取反）",
                $"({gc0.Normal.x:F0},{gc0.Normal.y:F0},{gc0.Normal.z:F0})");
            PflTestKit.Check(PflTestKit.Kind.Invariant, pointsOk, "基准接触点落在界面 x≈24", $"{gc0.Point.x:F2}/{bc0.Point.x:F2}");

            // ── 旋转位姿：只硬判「是否接触」；深度/法向只打读数 ──
            const int poses = 8;
            int both = 0, presenceBad = 0, depthWarn = 0;
            double maxRel = 0, sumRel = 0, maxPointDist = 0;
            for (int i = 0; i < poses; i++)
            {
                double deg = i * (2.0 / (poses - 1));
                var rot = i == 0 ? DQuaternion.identity
                                 : DQuaternion.AngleAxis(deg * Math.PI / 180.0, new DVector3(0, 0, 1));
                var table = BuildTableFor(deg, out bool tableOk);
                if (!tableOk) { presenceBad++; continue; }

                int ng = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity, b, pos, rot, table, gbuf);
                int nb = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity, bb, pos, rot, bbuf);
                bool gHit = ng > 0, bHit = nb > 0;
                if (gHit != bHit) presenceBad++;
                if (!gHit || !bHit) continue;   // 只有双方都接触才比深度/点（否则会拿 default 点污染统计）
                both++;

                var gc = DeepestContact(gbuf, ng);
                var bc = DeepestContact(bbuf, nb);
                double dn = Math.Max(1e-12, Math.Max(gc.Penetration, bc.Penetration));
                double rel = Math.Abs(bc.Penetration - gc.Penetration) / dn;
                sumRel += rel;
                if (rel > maxRel) maxRel = rel;
                if (rel > 0.05) depthWarn++;

                double pd = (bc.Point - gc.Point).magnitude;
                if (pd > maxPointDist) maxPointDist = pd;

                Log.Message($"[体素验收] G2 {deg,4:F1}°：接触 {ng}/{nb}｜深度 {gc.Penetration:F3}/{bc.Penetration:F3}" +
                            $"（Δ{rel:P0}）｜盒法向=({bc.Normal.x:F0},{bc.Normal.y:F0},{bc.Normal.z:F0})｜点距={pd:F2}m");
            }

            // 远处：两条路径都必须 0 接触
            var farTable = BuildTableFor(0.0, out _);
            int farG = farTable != null
                ? VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity, b, new DVector3(300, 0, 0), DQuaternion.identity, farTable, gbuf)
                : -1;
            int farB = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity, bb, new DVector3(300, 0, 0), DQuaternion.identity, bbuf);

            Log.Message($"[体素验收] G2 合计：{both}/{poses} 位姿双接触｜存在性不符={presenceBad}｜深度>5%={depthWarn}/{both}" +
                        $"｜深度相对差 均={(both > 0 ? sumRel / both : 0):P0} 最大={maxRel:P0}｜点距最大={maxPointDist:F2}m｜远处 {farG}/{farB}");
            // 深度口径不同（盒=全局 OBB 最小平移，逐格=单格穿透 ≤1 m）⇒ 只告警不判死（handoff §4.2）
            if (depthWarn > 0)
            {
                Log.Warning($"[体素验收] G2 深度差 >5% 的位姿 {depthWarn}/{both}（最大 {maxRel:P0}）——" +
                            "口径不同所致：盒=OBB 最小平移，逐格=单格穿透；求解器接受度待动态验证。");
            }

            PflTestKit.Check(PflTestKit.Kind.Invariant, presenceBad == 0, "8 位姿接触存在性一致", $"不符={presenceBad}");
            PflTestKit.Check(PflTestKit.Kind.Invariant, both >= poses - 1, "双接触位姿数", $"{both}/{poses}");
            PflTestKit.Check(PflTestKit.Kind.Invariant, farG == 0 && farB == 0, "远处 300 m 双方均 0 接触", $"{farG}/{farB}");
            PflTestKit.End();
        }

        // ── 4. G4：PrepareStep 步末攒批（8 次编辑/步 × 40 步）────────
        private static void CasePrepareStep()
        {
            PflTestKit.Begin("G4 PrepareStep（步末攒批）", "体素");

            var map = Find.CurrentMap;
            var grid = map != null ? MapVoxelSource.Build(map) : MakeSlab(64, 64, 6);
            if (grid == null)
            {
                PflTestKit.Unchecked("G4 PrepareStep", "没有地图且网格构建失败");
                return;
            }

            const int fakeGroup = -990001;
            var part = new VoxelPart { Grid = grid };
            VoxelPartRegistry.Attach(fakeGroup, part);
            try
            {
                VoxelBoxSet.Of(grid);   // 基线：先建一次（不计时）
                var sw = new Stopwatch();
                var rnd = new Random(20261128);
                const int warmup = 5, rounds = 40, editsPerRound = 8;

                void Edit()
                {
                    for (int k = 0; k < editsPerRound; k++)
                    {
                        int x = rnd.Next(1, grid.Nx - 1);
                        int y = rnd.Next(1, grid.Ny - 1);
                        int z = rnd.Next(0, grid.Nz);
                        grid.SetCell(x, y, z, !grid.IsSolid(x, y, z));
                    }
                }

                // 采样前强制回收：前面 Map 用例刚做了 4 次全图烘焙 + 盒分解，垃圾会以 GC 暂停形式
                // 落进稳态样本（2026-11-28 实测：同一份代码 3 秒内 p95 42.9 ↔ 80.6，样本里抓到 1.16 ms 尖峰）。
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                // 预热：JIT / 首次分配不进样本
                for (int r = 0; r < warmup; r++) { Edit(); VoxelPartRegistry.PrepareStep(); }

                var steady = new List<double>(rounds);
                var rebuildUs = new List<double>();
                int repairedOk = 0;
                int baseline = grid.CachedBoxes?.Baseline ?? -1;
                for (int r = 0; r < rounds; r++)
                {
                    Edit();
                    sw.Restart();
                    int repaired = VoxelPartRegistry.PrepareStep();
                    sw.Stop();
                    double us = sw.Elapsed.TotalMilliseconds * 1000.0;

                    if (repaired >= 1) repairedOk++;
                    // 阈值闸门触发全量重建 ⇒ Baseline 变（与 CaseMapVoxelize 的 RunCfg 同口径）。
                    // 重建是**合法但独立**的事件：单列统计，不混进稳态 p95
                    // （2026-11-28 实测：混在一起时 p95 被重建拉到 185–849 µs，稳态其实几十 µs）。
                    int afterBaseline = grid.CachedBoxes?.Baseline ?? -1;
                    if (afterBaseline != baseline)
                    {
                        rebuildUs.Add(us);
                        baseline = afterBaseline;
                    }
                    else
                    {
                        steady.Add(us);
                    }
                }

                steady.Sort();
                int p95i = steady.Count > 0
                    ? Math.Clamp((int)Math.Ceiling(0.95 * steady.Count) - 1, 0, steady.Count - 1)
                    : 0;
                double p95 = steady.Count > 0 ? steady[p95i] : double.NaN;
                double steadyMax = steady.Count > 0 ? steady[steady.Count - 1] : 0;
                double steadyAvg = 0;
                for (int i = 0; i < steady.Count; i++) steadyAvg += steady[i];
                if (steady.Count > 0) steadyAvg /= steady.Count;

                double rebuildMax = 0, rebuildTotal = 0;
                for (int i = 0; i < rebuildUs.Count; i++)
                {
                    rebuildTotal += rebuildUs[i];
                    if (rebuildUs[i] > rebuildMax) rebuildMax = rebuildUs[i];
                }

                Log.Message($"[体素验收] G4 PrepareStep：稳态 p95 {p95:F1} µs/步（n={steady.Count}，平均 {steadyAvg:F1}，最慢 {steadyMax:F1}）" +
                            $"｜重建 {rebuildUs.Count} 次（合计 {rebuildTotal / 1000.0:F2} ms，最慢 {rebuildMax:F1} µs）" +
                            $"｜{rounds} 轮 × {editsPerRound} 编辑，预热 {warmup} 轮 + 采样前 GC｜网格 {grid.Nx}×{grid.Ny}×{grid.Nz}，宿主 {VoxelPartRegistry.Count}");
                PflTestKit.Check(PflTestKit.Kind.Value, repairedOk == rounds, "每步都修到脏网格", $"{repairedOk}/{rounds}");
                PflTestKit.Check(PflTestKit.Kind.Value, steady.Count >= rounds / 2, "稳态样本 ≥ 一半（重建另计）", $"{steady.Count}/{rounds}");
                // 2026-11-28 用户裁定：门 50 → 80 µs（实测热态 p95 50.3 @ 520 盒；不做盒数放缩）。
                // 80 µs 仍是绝对值，船再大一倍还会红 —— 那时按盒数归一，别再往上调常数。
                PflTestKit.Check(PflTestKit.Kind.Value, p95 < 80.0, "稳态 p95 < 80 µs/步（G4）", $"{p95:F1} µs（n={steady.Count}）");
            }
            finally
            {
                VoxelPartRegistry.Detach(fakeGroup);
            }
            PflTestKit.End();
        }

        // ── 5. 宿主接线：LocalOffset + 生产入口（2026-11-28）──
        private static void CaseHostWiring()
        {
            PflTestKit.Begin("宿主接线（LocalOffset + 生产入口）", "体素");

            var sg = SpaceGameComp.GetCached();
            int live = 0;
            if (sg != null)
                foreach (var g in sg.GetAllGroups())
                    if (g != null && g.IsActive && g.IsCollidable) live++;

            Log.Message($"[体素验收] 宿主接线：体素路径常开" +
                        $"｜{VoxelHostBinding.DebugLine()}｜活跃组={live}" +
                        $"｜待挂={Math.Max(0, live - VoxelPartRegistry.Count)}");

            var a = MakeSlab(10, 10, 10);
            var b = MakeSlab(10, 10, 10);
            if (a == null || b == null)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "网格构建", "null");
                PflTestKit.End();
                return;
            }

            const int gaId = -990101, gbId = -990102;
            var ga = new SpaceEntityGroup(gaId, 0);
            var gb = new SpaceEntityGroup(gbId, 0);
            ga.CurrentOrbit.rotation = DQuaternion.identity;
            gb.CurrentOrbit.rotation = DQuaternion.identity;

            var sink = new List<CollisionContactPoint>(8);
            var sink2 = new List<CollisionContactPoint>(8);
            try
            {
                // 两块 10 m 实心板：偏移 −5 ⇒ 世界 [−5,5]；B 原点 9.5 ⇒ [4.5,14.5] ⇒ x 向重叠 0.5
                VoxelPartRegistry.Attach(gaId, new VoxelPart { Grid = a, LocalOffset = new DVector3(-5, -5, -5) });
                VoxelPartRegistry.Attach(gbId, new VoxelPart { Grid = b, LocalOffset = new DVector3(-5, -5, -5) });

                bool hit = CombatManager.TryCollectVoxelContactsForAcceptance(ga, gb, DVector3.zero,
                    new DVector3(9.5, 0, 0), sink);
                var c = DeepestContact(sink);
                Log.Message($"[体素验收] 宿主入口：接管={hit}｜接触={sink.Count}" +
                            $"｜法向=({c.Normal.x:F2},{c.Normal.y:F2},{c.Normal.z:F2})｜深度={c.Penetration:F3}" +
                            $"｜点=({c.Point.x:F2},{c.Point.y:F2},{c.Point.z:F2})");

                PflTestKit.Check(PflTestKit.Kind.Invariant, hit && sink.Count > 0,
                    "生产入口接管且有接触", $"接管={hit} n={sink.Count}");
                PflTestKit.Check(PflTestKit.Kind.Invariant, c.Normal.x > 0.99,
                    "法向 A→B=+X（求解器契约）", $"n.x={c.Normal.x:F3}");
                PflTestKit.Check(PflTestKit.Kind.Value, Math.Abs(c.Penetration - 0.5) < 0.02,
                    "深度=0.500", $"{c.Penetration:F3}");
                PflTestKit.Check(PflTestKit.Kind.Value, Math.Abs(c.Point.x - 4.75) < 0.6,
                    "接触点在重叠区 x≈4.75", $"{c.Point.x:F2}");

                // LocalOffset 不变性：偏移 +100 / 位置 −100 ⇒ 世界几何不变 ⇒ 接触点必须逐位相同
                VoxelPartRegistry.Attach(gaId, new VoxelPart { Grid = a, LocalOffset = new DVector3(95, -5, -5) });
                VoxelPartRegistry.Attach(gbId, new VoxelPart { Grid = b, LocalOffset = new DVector3(95, -5, -5) });
                bool hit2 = CombatManager.TryCollectVoxelContactsForAcceptance(ga, gb,
                    new DVector3(-100, 0, 0), new DVector3(9.5 - 100, 0, 0), sink2);
                var c2 = DeepestContact(sink2);
                bool same = hit2 && sink2.Count == sink.Count
                            && Math.Abs(c2.Point.x - c.Point.x) < 1e-9
                            && Math.Abs(c2.Penetration - c.Penetration) < 1e-12;
                PflTestKit.Check(PflTestKit.Kind.Invariant, same, "LocalOffset 换算正确（整体平移等量）",
                    $"点 {c.Point.x:F6} → {c2.Point.x:F6}");

                bool far = CombatManager.TryCollectVoxelContactsForAcceptance(ga, gb, DVector3.zero,
                    new DVector3(300, 0, 0), sink);
                PflTestKit.Check(PflTestKit.Kind.Invariant, far && sink.Count == 0,
                    "远处仍接管但 0 接触", $"接管={far} n={sink.Count}");
            }
            finally
            {
                VoxelPartRegistry.Detach(gaId);
                VoxelPartRegistry.Detach(gbId);
            }
            PflTestKit.End();
        }

        // ── 工具 ───────────────────────────────────────────────

        /// <summary>取穿透最深的接触点（n=0 时返回 default）。</summary>
        private static CollisionContactPoint DeepestContact(CollisionContactPoint[] buf, int n)
        {
            if (n <= 0) return default;
            var best = buf[0];
            for (int i = 1; i < n; i++) if (buf[i].Penetration > best.Penetration) best = buf[i];
            return best;
        }

        /// <summary>取穿透最深的接触点（List 版；空表返回 default）。</summary>
        private static CollisionContactPoint DeepestContact(List<CollisionContactPoint> buf)
        {
            if (buf == null || buf.Count == 0) return default;
            var best = buf[0];
            for (int i = 1; i < buf.Count; i++) if (buf[i].Penetration > best.Penetration) best = buf[i];
            return best;
        }

        /// <summary>实心板网格（x×y×z 全 1）。</summary>
        private static VoxelGrid MakeSlab(int nx, int ny, int nz)
        {
            var cells = new bool[nx * ny * nz];
            for (int i = 0; i < cells.Length; i++) cells[i] = true;
            return VoxelGrid.Build(cells, nx, ny, nz);
        }

        /// <summary>
        /// 现场构建一张**针对给定位姿**的表（单桶模式，512 B）：
        /// 用 15 轴 SAT 对 16³ 采样，膨胀覆盖旋转残差 + 平移量化。
        /// 这样旋转情形的查表在物理上是对的，而不是拿 identity 硬套。
        /// </summary>
        private static VoxelTableAsset BuildTableFor(double yawDeg, out bool ok)
        {
            ok = false;
            int n = TableN, bucketBytes = n * n * n / 8;
            const int buckets = 1;
            int dirOff = VoxelTableAsset.HeaderSize;
            int bodyStart = dirOff + buckets * 4;
            var data = new byte[bodyStart + buckets * bucketBytes];

            data[0] = (byte)'C'; data[1] = (byte)'X'; data[2] = (byte)'T'; data[3] = (byte)'1';
            data[4] = VoxelTableAsset.FormatVersion;
            data[6] = (byte)buckets; data[7] = 0;
            data[8] = (byte)n; data[9] = (byte)n; data[10] = (byte)n;
            data[12] = (byte)TableDelta;
            BitConverter.GetBytes(0u).CopyTo(data, dirOff);

            double yaw = yawDeg * Math.PI / 180.0;
            double eps = Math.Sqrt(3) * (0.5 * Math.Sin(yaw) + 0.000125);

            for (int iz = 0; iz < n; iz++)
            {
                double tz = (iz + 0.5) * 0.25 - 2.0;
                for (int iy = 0; iy < n; iy++)
                {
                    double ty = (iy + 0.5) * 0.25 - 2.0;
                    for (int ix = 0; ix < n; ix++)
                    {
                        double tx = (ix + 0.5) * 0.25 - 2.0;
                        if (!OverlapSat(yaw, tx, ty, tz, 0.5, 0.5 + eps)) continue;
                        int bit = (iz * n + iy) * n + ix;
                        data[bodyStart + (bit >> 3)] |= (byte)(1 << (bit & 7));
                    }
                }
            }

            ulong h = 1469598103934665603UL;
            for (int i = VoxelTableAsset.HeaderSize; i < data.Length; i++) { h ^= data[i]; h *= 1099511628211UL; }
            BitConverter.GetBytes(h).CopyTo(data, 16);

            var t = VoxelTableAsset.TryLoad(data, out string err);
            if (t == null) Log.Warning("[体素验收] 建表失败: " + err);
            ok = t != null;
            return t;
        }

        /// <summary>两个 1 m 格（B 绕 z 转 yaw）的 15 轴 SAT。</summary>
        private static bool OverlapSat(double yaw, double tx, double ty, double tz, double ha, double hb)
        {
            double c = Math.Cos(yaw), s = Math.Sin(yaw);
            double b0x = c, b0y = s, b1x = -s, b1y = c;   // B 的两列（z 轴不变）

            bool Test(double ax, double ay, double az)
            {
                double ra = ha * (Math.Abs(ax) + Math.Abs(ay) + Math.Abs(az));
                double rb = hb * (Math.Abs(b0x * ax + b0y * ay) + Math.Abs(b1x * ax + b1y * ay));
                return Math.Abs(tx * ax + ty * ay + tz * az) <= ra + rb;
            }
            if (!Test(1, 0, 0) || !Test(0, 1, 0) || !Test(0, 0, 1)) return false;
            if (!Test(b0x, b0y, 0) || !Test(b1x, b1y, 0)) return false;
            double cx = b0y, cy = -b0x, len = Math.Sqrt(cx * cx + cy * cy);
            return len <= 1e-9 || Test(cx / len, cy / len, 0);
        }
    }
}
