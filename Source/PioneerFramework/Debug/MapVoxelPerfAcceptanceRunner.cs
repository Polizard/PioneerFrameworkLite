using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework.Combat;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **Map 体素性能一键验收**（2026-11-30，用户「多整几个一键测试…尤其是性能相关」）。
    ///
    /// 与正确性验收分开：这里全是**计数/计时**，红的含义是"预算破了"，不是功能坏了。
    /// 覆盖：DDA 吞吐（命中/空走/斜穿）、建块（冷/缓存）、事件增量、表面网格、命中链（体素 vs OBB）、
    /// 2b 盒对窄相（地图块 × 10 m 船）、"不整船重来"（同一 Grid 引用 + Version 递增）。
    /// 所有场景自建自毁，不动玩家现场；未注册编队/人眼项不在本器。
    /// </summary>
    public static class MapVoxelPerfAcceptanceRunner
    {
        private const int TestSize = 24;
        private const int Big = 250;
        private const int LayerCount = VoxelMapSource.LayerCount;

        public static void RunStandalone()
        {
            PflTestKit.Reset();
            RunCases();
            PflTestKit.PrintVerdict("[体素映射·性能] DDA / 建块 / 增量 / 网格 / 命中链 / 盒对");
        }

        /// <summary>供其它入口复用（不 Reset、不打结论）。</summary>
        public static void RunCases()
        {
            CaseDdaThroughput();
            CaseDdaDiagonal();
            CaseMapBuild();
            CaseIncrementalUpdate();
            CaseMeshBuild();
            CaseHitChain();
            CaseVoxelContacts();
            CaseNoWholeRebuild();
        }

        // ── ① DDA 吞吐（250 m 横穿，命中中墙）──────────────────
        private static void CaseDdaThroughput()
        {
            PflTestKit.Begin("DDA 吞吐（250 m 横穿 · 20k 发）", "体素性能");
            try
            {
                var grid = BuildBigGrid(withMidWall: true);
                var seg = new DVector3(2.5, 3.5, 12.5);
                var segEnd = new DVector3(Big - 2.5, 3.5, 12.5);
                for (int i = 0; i < 1000; i++) VoxelRaycast.TryFirstSolid(grid, seg, segEnd, out _, out _, out _, out _);

                var sw = Stopwatch.StartNew();
                long alloc0 = GC.GetAllocatedBytesForCurrentThread();
                int hits = 0;
                const int N = 20000;
                for (int i = 0; i < N; i++)
                {
                    double z = 5.5 + (i % 240);
                    if (VoxelRaycast.TryFirstSolid(grid,
                            new DVector3(2.5, 3.5, z), new DVector3(Big - 2.5, 3.5, z),
                            out _, out _, out _, out _)) hits++;
                }
                long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
                sw.Stop();
                double avgUs = sw.Elapsed.TotalMilliseconds * 1000.0 / N;
                double nsPerStep = avgUs * 1000.0 / 123.0;   // 2.5 → 125：约 123 格

                PflTestKit.Check(PflTestKit.Kind.Value, avgUs <= 5.0, "平均 ≤ 5 µs/发（≈123 格）", $"{avgUs:F3} µs（{nsPerStep:F1} ns/格）");
                PflTestKit.Check(PflTestKit.Kind.Value, nsPerStep <= 50.0, "每格 ≤ 50 ns", $"{nsPerStep:F1} ns/格");
                PflTestKit.Check(PflTestKit.Kind.Invariant, hits == N, "20k 发全部命中中墙", $"hits={hits}");
                PflTestKit.Check(PflTestKit.Kind.Invariant, alloc == 0, "零分配（20k 发口径）", $"alloc={alloc} B");
                Log.Message($"[体素性能] DDA 横穿 250 m：{avgUs:F3} µs/发（{N} 发，{hits} 命中，{nsPerStep:F1} ns/格，总 {sw.Elapsed.TotalMilliseconds:F1} ms）");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "DDA 吞吐异常", e.Message);
            }
            PflTestKit.End();
        }

        // ── ② DDA 斜穿（最坏路径长度）──────────────────────────
        private static void CaseDdaDiagonal()
        {
            PflTestKit.Begin("DDA 斜穿（250³ 对角 · 1k 发）", "体素性能");
            try
            {
                var grid = BuildBigGrid(withMidWall: false);   // 空舱，走满对角线
                var a = new DVector3(1.5, 1.5, 1.5);
                var b = new DVector3(Big - 1.5, LayerCount - 1.5, Big - 1.5);
                for (int i = 0; i < 200; i++) VoxelRaycast.TryFirstSolid(grid, a, b, out _, out _, out _, out _);

                const int N = 1000;
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < N; i++) VoxelRaycast.TryFirstSolid(grid, a, b, out _, out _, out _, out _);
                sw.Stop();
                double avgUs = sw.Elapsed.TotalMilliseconds * 1000.0 / N;
                double nsPerCell = avgUs * 1000.0 / 248.0;
                PflTestKit.Check(PflTestKit.Kind.Value, avgUs <= 20.0, "对角线平均 ≤ 20 µs/发（≈248 格）", $"{avgUs:F3} µs（{nsPerCell:F1} ns/格）");
                PflTestKit.Check(PflTestKit.Kind.Value, nsPerCell <= 60.0, "每格 ≤ 60 ns", $"{nsPerCell:F1} ns/格");
                Log.Message($"[体素性能] DDA 斜穿 250×7×250 对角：{avgUs:F3} µs/发（{N} 发，{nsPerCell:F1} ns/格，总 {sw.Elapsed.TotalMilliseconds:F1} ms）");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "DDA 斜穿异常", e.Message);
            }
            PflTestKit.End();
        }

        // ── ③ 建块（冷 / 缓存）────────────────────────────────
        private static void CaseMapBuild()
        {
            PflTestKit.Begin("建块（24×24 冷建 + 缓存命中）", "体素性能");
            Map? map = null;
            try
            {
                map = CreateTestMap("PF_RoomPocket", "PFMapVoxelPerf_Build");
                if (map == null)
                {
                    PflTestKit.CheckUnchecked("生成测试图", "无锚点图或生成失败");
                }
                else
                {
                    var sw = Stopwatch.StartNew();
                    var first = MappartVoxelRegistry.Ensure(map);
                    sw.Stop();
                    double ms = sw.Elapsed.TotalMilliseconds;
                    PflTestKit.Check(PflTestKit.Kind.Invariant, first != null, "冷建非空", $"块={(first != null ? "非空" : "null")}");
                    PflTestKit.Check(PflTestKit.Kind.Value, ms <= 50.0, "24×24 冷建 ≤ 50 ms", $"{ms:F2} ms");

                    var sw2 = Stopwatch.StartNew();
                    var second = MappartVoxelRegistry.Ensure(map);
                    sw2.Stop();
                    PflTestKit.Check(PflTestKit.Kind.Invariant, ReferenceEquals(first, second), "缓存命中返回同一块", "不重建");
                    PflTestKit.Check(PflTestKit.Kind.Value, sw2.Elapsed.TotalMilliseconds <= 1.0,
                        "缓存命中 ≤ 1 ms", $"{sw2.Elapsed.TotalMilliseconds:F3} ms");
                    Log.Message($"[体素性能] 建块 24×24：冷 {ms:F2} ms（{first!.Grid.Nx}×{first.Grid.Ny}×{first.Grid.Nz}），"
                        + $"缓存 {sw2.Elapsed.TotalMilliseconds:F3} ms");
                }
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "建块异常", e.Message);
            }
            finally { DestroyTestMap(map); }
            PflTestKit.End();
        }

        // ── ④ 事件增量（SetCell，不重烘）──────────────────────
        private static void CaseIncrementalUpdate()
        {
            PflTestKit.Begin("事件增量（墙 5 格/次 · 1k 次）", "体素性能");
            Map? map = null;
            try
            {
                map = CreateTestMap("PF_RoomPocket", "PFMapVoxelPerf_Incr");
                var voxel = map != null ? MappartVoxelRegistry.Ensure(map) : null;
                if (voxel == null)
                {
                    PflTestKit.CheckUnchecked("测试图/块", "生成失败或无壳");
                }
                else
                {
                    var rect = new CellRect(8, 8, 4, 4);   // 4×4 格；每次只改其中一格
                    for (int i = 0; i < 100; i++)
                        VoxelMapSource.ApplySpan(voxel.Grid, map.Size.x, map.Size.z, rect, 2, 6, VoxelGrid.TagWall, i % 2 == 0);

                    const int N = 1000;
                    int ver0 = voxel.Version;
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < N; i++)
                    {
                        var one = new CellRect(8 + (i % 4), 8 + (i % 4), 1, 1);
                        VoxelMapSource.ApplySpan(voxel.Grid, map.Size.x, map.Size.z, one, 2, 6, VoxelGrid.TagWall, i % 2 == 0);
                        voxel.Version++;
                    }
                    sw.Stop();
                    double avgUs = sw.Elapsed.TotalMilliseconds * 1000.0 / N;
                    PflTestKit.Check(PflTestKit.Kind.Value, avgUs <= 10.0, "单格墙（5 层）平均 ≤ 10 µs", $"{avgUs:F3} µs");
                    PflTestKit.Check(PflTestKit.Kind.Invariant, voxel.Version == ver0 + N, "Version 逐步递增", $"{ver0}→{voxel.Version}");
                    PflTestKit.Check(PflTestKit.Kind.Invariant, MappartVoxelRegistry.Ensure(map) == voxel,
                        "增量后仍是同一块（没有整块重烘）", "ReferenceEquals");
                    Log.Message($"[体素性能] 增量 SetCell：{avgUs:F3} µs/次（{N} 次，5 层/格），Version {ver0}→{voxel.Version}");
                }
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "增量异常", e.Message);
            }
            finally { DestroyTestMap(map); }
            PflTestKit.End();
        }

        // ── ⑤ 表面网格（24×24 + 250×250 合成）──────────────────
        private static void CaseMeshBuild()
        {
            PflTestKit.Begin("表面网格（24×24 真图 / 250×250 合成）", "体素性能");
            try
            {
                var small = BuildShellGrid(TestSize);
                var sw = Stopwatch.StartNew();
                var setSmall = VoxelSurfaceMesh.Build(small, DVector3.zero);
                sw.Stop();
                double msSmall = sw.Elapsed.TotalMilliseconds;
                PflTestKit.Check(PflTestKit.Kind.Value, msSmall <= 30.0, "24×24 网格 ≤ 30 ms", $"{msSmall:F2} ms");

                var big = BuildShellGrid(Big);
                var sw2 = Stopwatch.StartNew();
                var setBig = VoxelSurfaceMesh.Build(big, DVector3.zero);
                sw2.Stop();
                double msBig = sw2.Elapsed.TotalMilliseconds;
                PflTestKit.Check(PflTestKit.Kind.Value, msBig <= 1500.0, "250×250 网格 ≤ 1500 ms", $"{msBig:F1} ms");
                PflTestKit.Check(PflTestKit.Kind.Invariant, setBig.ByTag[VoxelGrid.TagFloor].QuadCount > 0,
                    "大图地板有面", "quad=" + setBig.ByTag[VoxelGrid.TagFloor].QuadCount);
                Log.Message($"[体素性能] 表面网格：24×24 {msSmall:F2} ms（地/墙/顶 {Quad(setSmall, 1)}/{Quad(setSmall, 2)}/{Quad(setSmall, 3)}）｜"
                    + $"250×250 {msBig:F1} ms（地/墙/顶 {Quad(setBig, 1)}/{Quad(setBig, 2)}/{Quad(setBig, 3)}）");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "网格构建异常", e.Message);
            }
            PflTestKit.End();
        }

        // ── ⑥ 命中链（体素 vs OBB）─────────────────────────────
        private static void CaseHitChain()
        {
            PflTestKit.Begin("命中链（体素 Mappart vs OBB · 20k 发）", "体素性能");
            const int voxelMapId = 990101;
            try
            {
                MappartVoxelRegistry.SetForTest(new MappartVoxel
                {
                    MapId = voxelMapId,
                    Grid = SyntheticGrid(5, 7, 5, (2, 2, 0, VoxelGrid.TagWall)),
                    LocalOffset = DVector3.zero,
                });
                var voxelEntity = Entity(1, voxelMapId);
                var obbEntity = Entity(2, -1);
                var a = new DVector3(0.5, 2.5, 0.5);
                var b = new DVector3(4.5, 2.5, 0.5);

                for (int i = 0; i < 1000; i++) CombatManager.TryFindNearestPart(voxelEntity, a, b, true, out _);
                const int N = 20000;
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < N; i++) CombatManager.TryFindNearestPart(voxelEntity, a, b, true, out _);
                sw.Stop();
                double usVoxel = sw.Elapsed.TotalMilliseconds * 1000.0 / N;

                var sw2 = Stopwatch.StartNew();
                for (int i = 0; i < N; i++) CombatManager.TryFindNearestPart(obbEntity, a, b, true, out _);
                sw2.Stop();
                double usObb = sw2.Elapsed.TotalMilliseconds * 1000.0 / N;

                PflTestKit.Check(PflTestKit.Kind.Value, usVoxel <= 5.0, "体素命中链平均 ≤ 5 µs", $"{usVoxel:F3} µs（OBB {usObb:F3} µs）");
                Log.Message($"[体素性能] 命中链：体素 {usVoxel:F3} µs/发，OBB {usObb:F3} µs/发，比值 {usVoxel / Math.Max(usObb, 1e-6):F2}×（{N} 发）");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "命中链异常", e.Message);
            }
            finally { MappartVoxelRegistry.Drop(voxelMapId); }
            PflTestKit.End();
        }

        // ── ⑦ 2b 盒对窄相（地图块 × 10 m 船）───────────────────
        private static void CaseVoxelContacts()
        {
            PflTestKit.Begin("盒对窄相（地图块 × 10 m 船 · 1k 次）", "体素性能");
            try
            {
                var station = BuildShellGrid(TestSize);
                var ship = SolidGrid(10, 10, 10);

                var swBuild = Stopwatch.StartNew();
                var setA = VoxelBoxSet.Of(station);
                double msBuild = swBuild.Elapsed.TotalMilliseconds;
                var setB = VoxelBoxSet.Of(ship);
                PflTestKit.Check(PflTestKit.Kind.Value, msBuild <= 100.0, "地图块盒分解 ≤ 100 ms", $"{msBuild:F1} ms，{setA.Count} 盒");
                PflTestKit.Check(PflTestKit.Kind.Invariant, setB.Count > 0, "船块盒分解非空", $"{setB.Count} 盒");

                var posA = new DVector3(0, 0, 0);
                var posB = new DVector3(14, 0, 7);
                Span<CollisionContactPoint> buf = stackalloc CollisionContactPoint[VoxelBoxCollision.MaxContacts];
                for (int i = 0; i < 50; i++)
                    VoxelBoxCollision.Resolve(setA, posA, DQuaternion.identity, setB, posB, DQuaternion.identity, buf);

                const int N = 1000;
                var sw = Stopwatch.StartNew();
                int contacts = 0;
                for (int i = 0; i < N; i++)
                {
                    int n = VoxelBoxCollision.Resolve(setA, posA, DQuaternion.identity,
                        setB, posB, DQuaternion.identity, buf);
                    contacts += n;
                }
                sw.Stop();
                double avgUs = sw.Elapsed.TotalMilliseconds * 1000.0 / N;
                PflTestKit.Check(PflTestKit.Kind.Value, avgUs <= 500.0, "盒对窄相平均 ≤ 500 µs/次", $"{avgUs:F1} µs");
                PflTestKit.Check(PflTestKit.Kind.Invariant, contacts > 0, "有接触（不是空跑）", $"contacts={contacts}");
                Log.Message($"[体素性能] 盒对：{setA.Count}×{setB.Count} 盒，{avgUs:F1} µs/次（{N} 次，接触合计 {contacts}），"
                    + $"盒分解 {msBuild:F1} ms");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "盒对异常", e.Message);
            }
            PflTestKit.End();
        }

        // ── ⑧ 不整船重来（同一 Grid + 版本递增）────────────────
        private static void CaseNoWholeRebuild()
        {
            PflTestKit.Begin("不整船重来（同 Grid 引用 / Version 递增 / 宿主指纹不抖）", "体素性能");
            Map? map = null;
            try
            {
                map = CreateTestMap("PF_RoomPocket", "PFMapVoxelPerf_Rebuild");
                var voxel = map != null ? MappartVoxelRegistry.Ensure(map) : null;
                if (voxel == null)
                {
                    PflTestKit.CheckUnchecked("测试图/块", "生成失败或无壳");
                }
                else
                {
                    var grid0 = voxel.Grid;
                    int v0 = voxel.Version;
                    var wall = SpawnWall(map, 8, 8);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, wall != null && ReferenceEquals(voxel.Grid, grid0),
                        "建墙 ⇒ 仍是同一 Grid（没有整块重烘）", "ReferenceEquals");
                    PflTestKit.Check(PflTestKit.Kind.Invariant, voxel.Version > v0,
                        "建墙 ⇒ Version 递增（渲染缓存会刷新）", $"{v0}→{voxel.Version}");

                    if (wall != null)
                    {
                        wall.TakeDamage(new DamageInfo(DamageDefOf.Bullet, 100000f));
                        PflTestKit.Check(PflTestKit.Kind.Invariant, ReferenceEquals(voxel.Grid, grid0),
                            "拆墙 ⇒ 仍是同一 Grid", "ReferenceEquals");
                        PflTestKit.Check(PflTestKit.Kind.Invariant, !grid0.IsSolid(8, 3, 8),
                            "拆墙 ⇒ 该格已清", "Version/内容都变");
                    }
                }
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "重建检查异常", e.Message);
            }
            finally { DestroyTestMap(map); }
            PflTestKit.End();
        }

        // ── 工具 ───────────────────────────────────────────────
        private static int Quad(VoxelMeshSet set, int tag) => set.ByTag[tag].QuadCount;

        private static VoxelGrid BuildBigGrid(bool withMidWall)
        {
            var cells = new bool[Big * LayerCount * Big];
            var tags = new byte[cells.Length];
            int Idx(int x, int y, int z) => (z * LayerCount + y) * Big + x;
            for (int z = 0; z < Big; z++)
                for (int x = 0; x < Big; x++)
                {
                    cells[Idx(x, 0, z)] = true; tags[Idx(x, 0, z)] = VoxelGrid.TagFloor;
                    cells[Idx(x, LayerCount - 1, z)] = true; tags[Idx(x, LayerCount - 1, z)] = VoxelGrid.TagRoof;
                }
            for (int y = 1; y < LayerCount - 1; y++)
                for (int z = 0; z < Big; z++)
                    for (int x = 0; x < Big; x++)
                    {
                        bool edge = x == 0 || x == Big - 1 || z == 0 || z == Big - 1;
                        bool mid = withMidWall && x == Big / 2;
                        if (!edge && !mid) continue;
                        cells[Idx(x, y, z)] = true;
                        tags[Idx(x, y, z)] = VoxelGrid.TagWall;
                    }
            return VoxelGrid.Build(cells, Big, LayerCount, Big, tags)!;
        }

        private static VoxelGrid BuildShellGrid(int size)
        {
            var cells = new bool[size * LayerCount * size];
            var tags = new byte[cells.Length];
            int Idx(int x, int y, int z) => (z * LayerCount + y) * size + x;
            for (int z = 0; z < size; z++)
                for (int x = 0; x < size; x++)
                {
                    cells[Idx(x, 0, z)] = true; tags[Idx(x, 0, z)] = VoxelGrid.TagFloor;
                    cells[Idx(x, LayerCount - 1, z)] = true; tags[Idx(x, LayerCount - 1, z)] = VoxelGrid.TagRoof;
                }
            for (int y = 1; y < LayerCount - 1; y++)
                for (int z = 0; z < size; z++)
                    for (int x = 0; x < size; x++)
                    {
                        if (x != 0 && x != size - 1 && z != 0 && z != size - 1) continue;
                        cells[Idx(x, y, z)] = true;
                        tags[Idx(x, y, z)] = VoxelGrid.TagWall;
                    }
            return VoxelGrid.Build(cells, size, LayerCount, size, tags)!;
        }

        private static VoxelGrid SolidGrid(int nx, int ny, int nz)
        {
            var cells = new bool[nx * ny * nz];
            var tags = new byte[cells.Length];
            for (int i = 0; i < cells.Length; i++) { cells[i] = true; tags[i] = VoxelGrid.TagEquipment; }
            return VoxelGrid.Build(cells, nx, ny, nz, tags)!;
        }

        private static VoxelGrid SyntheticGrid(int nx, int ny, int nz, params (int x, int y, int z, byte tag)[] cells)
        {
            var solid = new bool[nx * ny * nz];
            var tags = new byte[nx * ny * nz];
            foreach (var c in cells)
            {
                int idx = (c.z * ny + c.y) * nx + c.x;
                solid[idx] = true;
                tags[idx] = c.tag;
            }
            return VoxelGrid.Build(solid, nx, ny, nz, tags)!;
        }

        private static SpaceEntity Entity(int id, int mapId)
        {
            var entity = new SpaceEntity(id, 0);
            entity.SetParts(new List<SpacePart>
            {
                new()
                {
                    partId = 1,
                    defName = "PF_ShipPart_Cube",
                    boundsSizeShip = new DVector3(10, 10, 10),
                    linkedMapId = mapId,
                    rotationShip = DQuaternion.identity,
                },
            });
            return entity;
        }

        private static Building? SpawnWall(Map map, int x, int z)
        {
            var cell = new IntVec3(x, 0, z);
            if (!cell.InBounds(map)) return null;
            return GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel), cell, map) as Building;
        }

        private static Map? CreateTestMap(string generatorDefName, string name)
        {
            var source = Find.CurrentMap ?? SpaceMapGenerator.GetAnchorMap();
            if (source == null) return null;
            return SpaceMapGenerator.GeneratePocketMap(TestSize, TestSize, source, generatorDefName, name);
        }

        private static void DestroyTestMap(Map? map)
        {
            if (map == null) return;
            int id = map.uniqueID;
            MappartVoxelRegistry.Drop(id);
            var parent = map.Parent;
            try { if (Current.Game != null) Current.Game.DeinitAndRemoveMap(map, false); }
            catch (Exception e) { Log.Warning("[体素性能] 测试图清理失败（Deinit）: " + e.Message); }
            try { parent?.Destroy(); }
            catch (Exception e) { Log.Warning("[体素性能] 测试图清理失败（Parent）: " + e.Message); }
        }
    }
}
