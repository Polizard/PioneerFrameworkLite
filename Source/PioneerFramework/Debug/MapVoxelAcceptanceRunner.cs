using System;
using System.Collections.Generic;
using PioneerFramework.Combat;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **Map 体素 / 体素渲染 / 2b 的一键验收**（2026-11-30，用户「全都写一键测试，尽可能完全」）。
    ///
    /// 覆盖（全部同步、可一键跑完）：
    ///   ① 层表（地板 1 / 建筑 2–4 / 墙 2–6 / 屋顶 7；网格 y = 层−1）；
    ///   ② DDA（命中格 + t / 空层不命中 / 起点在内 / 零长）；
    ///   ③ 表面网格（只画外露面 + 贪心合并 + 水密 + 地板矩形）；
    ///   ④ 真图建块（`PF_RoomPocket` 24×24：地板/屋顶/边界墙 + HasShell）；
    ///   ⑤ 墙伤害 → 拆墙清格 → 再射击穿透（打一堵墙就停）；
    ///   ⑥ 无壳图回退（不建块、Ensure=null）；
    ///   ⑦ 命中链（体素命中 / 空层不命中且不回退外 box / 无块回退 OBB）；
    ///   ⑧ 渲染数据（每 tag 面数、地板矩形覆盖）；
    ///   ⑨ 旧批次可同步判的部分（PartWorld 合成 / GetLocalBounds）。
    ///
    /// 明确登记为 UNCHECKED（**不是通过**）：真实爆炸落点、行星撞击、静置复位、P6 跳帮、2b 实船对撞、PFView 实际绘制。
    /// </summary>
    public static class MapVoxelAcceptanceRunner
    {
        private const int TestSize = 24;
        private const int Mid = TestSize / 2;

        /// <summary>调试页签入口：重置 + 跑全部 + 打结论。</summary>
        public static void RunStandalone()
        {
            PflTestKit.Reset();
            RunCases();
            PflTestKit.PrintVerdict("[体素映射] Map 体素 + 2b + 渲染（一键）");
        }

        /// <summary>供「一键测试（全覆盖）」复用：不重置、不打结论。</summary>
        public static void RunCases()
        {
            CaseLayerTable();
            CaseDdaSynthetic();
            CaseMeshSynthetic();
            CaseMapBlockAndShell();
            CaseWallDamageAndPenetration();
            CaseNoShellFallback();
            CaseTraceVoxel();
            CaseRenderData();
            CasePartWorldMath();
            CaseUnchecked();
        }

        // ── ① 层表 ──────────────────────────────────────────────
        private static void CaseLayerTable()
        {
            PflTestKit.Begin("层表（地板1 / 建筑2–4 / 墙2–6 / 屋顶7）", "体素");
            try
            {
                VoxelMapSource.RangeFor(ThingDefOf.Wall, out int wMin, out int wMax, out byte wTag);
                PflTestKit.Check(PflTestKit.Kind.Invariant, wMin == 2 && wMax == 6 && wTag == VoxelGrid.TagWall,
                    "墙 → 2–6 / TagWall", $"min={wMin} max={wMax} tag={wTag}");

                var bench = DefDatabase<ThingDef>.GetNamedSilentFail("Table2x2c")
                            ?? DefDatabase<ThingDef>.GetNamedSilentFail("Shelf");
                if (bench?.building == null)
                {
                    PflTestKit.CheckUnchecked("普通建筑 → 2–4", "找不到非墙 BuildingDef（Table2x2c/Shelf 缺失）");
                }
                else
                {
                    VoxelMapSource.RangeFor(bench, out int bMin, out int bMax, out byte bTag);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, bMin == 2 && bMax == 4 && bTag == VoxelGrid.TagEquipment,
                        "普通建筑 → 2–4 / TagEquipment", $"{bench.defName}: min={bMin} max={bMax} tag={bTag}");
                }

                PflTestKit.Check(PflTestKit.Kind.Invariant,
                    VoxelMapSource.GridYOf(1) == 0 && VoxelMapSource.GridYOf(7) == 6
                    && VoxelMapSource.PartYOf(1) == -1 && VoxelMapSource.PartYOf(7) == 5,
                    "层号换算（网格 y = 层−1；件局部 y = 层−2）",
                    $"grid(1)={VoxelMapSource.GridYOf(1)} grid(7)={VoxelMapSource.GridYOf(7)} part(1)={VoxelMapSource.PartYOf(1)}");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "层表异常", e.Message);
            }
            PflTestKit.End();
        }

        // ── ② DDA（合成网格）────────────────────────────────────
        private static void CaseDdaSynthetic()
        {
            PflTestKit.Begin("DDA（命中格 + t / 空层 / 起点在内 / 零长）", "体素");
            try
            {
                var grid = SyntheticGrid(5, 7, 5, (2, 2, 2, VoxelGrid.TagWall));
                bool hit = VoxelRaycast.TryFirstSolid(grid, new DVector3(0.5, 2.5, 2.5), new DVector3(4.5, 2.5, 2.5),
                    out int x, out int y, out int z, out double t);
                PflTestKit.Check(PflTestKit.Kind.Invariant, hit && x == 2 && y == 2 && z == 2,
                    "正穿墙命中格 (2,2,2)", $"hit={hit} cell=({x},{y},{z})");
                PflTestKit.Check(PflTestKit.Kind.Value, hit && Math.Abs(t - 0.375) < 1e-9,
                    "t = (2−0.5)/4 = 0.375", $"t={t:F6}");

                bool miss = VoxelRaycast.TryFirstSolid(grid, new DVector3(0.5, 6.5, 2.5), new DVector3(4.5, 6.5, 2.5),
                    out _, out _, out _, out _);
                PflTestKit.Check(PflTestKit.Kind.Invariant, !miss, "同 x/z、空层（y=6.5）不命中", "空层必须无命中");

                bool inside = VoxelRaycast.TryFirstSolid(grid, new DVector3(2.5, 2.5, 2.5), new DVector3(4.5, 2.5, 2.5),
                    out _, out _, out _, out double t0);
                PflTestKit.Check(PflTestKit.Kind.Invariant, inside && t0 == 0.0, "起点在实心格 → t=0", $"hit={inside} t={t0}");

                bool zero = VoxelRaycast.TryFirstSolid(grid, new DVector3(0.5, 0.5, 0.5), new DVector3(0.5, 0.5, 0.5),
                    out _, out _, out _, out _);
                PflTestKit.Check(PflTestKit.Kind.Invariant, !zero, "零长线段 → false", "不应命中");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "DDA 异常", e.Message);
            }
            PflTestKit.End();
        }

        // ── ③ 表面网格（合成）──────────────────────────────────
        private static void CaseMeshSynthetic()
        {
            PflTestKit.Begin("表面网格（外露面 / 贪心 / 水密 / 地板矩形）", "体素");
            try
            {
                var one = SyntheticGrid(3, 3, 3, (1, 1, 1, VoxelGrid.TagWall));
                var setOne = VoxelSurfaceMesh.Build(one, DVector3.zero);
                PflTestKit.Check(PflTestKit.Kind.Invariant, setOne.ByTag[VoxelGrid.TagWall].QuadCount == 6,
                    "单格 → 6 个面", "quad=" + setOne.ByTag[VoxelGrid.TagWall].QuadCount);

                var floor = SyntheticGrid(4, 3, 4,
                    (1, 0, 1, VoxelGrid.TagFloor), (2, 0, 1, VoxelGrid.TagFloor),
                    (1, 0, 2, VoxelGrid.TagFloor), (2, 0, 2, VoxelGrid.TagFloor));
                var setFloor = VoxelSurfaceMesh.Build(floor, DVector3.zero);
                PflTestKit.Check(PflTestKit.Kind.Invariant, setFloor.ByTag[VoxelGrid.TagFloor].QuadCount == 6,
                    "2×2 地板 → 合并成 6 个面", "quad=" + setFloor.ByTag[VoxelGrid.TagFloor].QuadCount);

                // 水密：每个面的两侧必须一实一空（顶点不含块偏移，可直接按格采样）
                var wall = SyntheticGrid(3, 3, 3, (1, 1, 1, VoxelGrid.TagWall));
                var setW = VoxelSurfaceMesh.Build(wall, DVector3.zero);
                bool watertight = true;
                for (int tag = 1; tag <= VoxelSurfaceMesh.MaxTag && watertight; tag++)
                {
                    var data = setW.ByTag[tag];
                    for (int q = 0; q < data.QuadCount; q++)
                    {
                        int i = q * 4;
                        var a = data.Vertices[i];
                        var b = data.Vertices[i + 1];
                        var c = data.Vertices[i + 2];
                        var d = data.Vertices[i + 3];
                        var n = data.Normals[i];
                        var center = (a + b + c + d) * 0.25f;
                        if (Sample(wall, center + n * 0.4f) == Sample(wall, center - n * 0.4f))
                        {
                            watertight = false;
                            break;
                        }
                    }
                }
                PflTestKit.Check(PflTestKit.Kind.Invariant, watertight, "每个面两侧一实一空（法线外向/绕序正确）", "单格 6 面");

                var rectSet = VoxelSurfaceMesh.Build(floor, DVector3.zero);
                int area = 0;
                foreach (var r in rectSet.FloorRects)
                    area += (r.X1 - r.X0 + 1) * (r.Z1 - r.Z0 + 1);
                PflTestKit.Check(PflTestKit.Kind.Invariant, area == 4 && rectSet.FloorRects.Count == 1,
                    "地板矩形覆盖 4 格、合并成 1 块", $"area={area} rects={rectSet.FloorRects.Count}");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "网格异常", e.Message);
            }
            PflTestKit.End();
        }

        // ── ④ 真图建块 + 壳 ────────────────────────────────────
        private static void CaseMapBlockAndShell()
        {
            PflTestKit.Begin("真图建块 + 壳（PF_RoomPocket 24×24）", "体素");
            Map? map = null;
            try
            {
                map = CreateTestMap("PF_RoomPocket", "PFMapVoxel_Block");
                if (map == null)
                {
                    PflTestKit.CheckUnchecked("生成测试图", "无 CurrentMap/锚点图，或口袋图生成失败");
                }
                else
                {
                    PflTestKit.Check(PflTestKit.Kind.Invariant, VoxelMapSource.HasShell(map), "边界墙成环 ⇒ HasShell", "四边全墙/门");
                    var voxel = MappartVoxelRegistry.Ensure(map);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, voxel != null, "Ensure 建块非空", "null = 没壳/空图");
                    if (voxel != null)
                    {
                        var g = voxel.Grid;
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            g.Nx == TestSize && g.Ny == VoxelMapSource.LayerCount && g.Nz == TestSize,
                            "尺寸 = 24×7×24", $"{g.Nx}×{g.Ny}×{g.Nz}");
                        PflTestKit.Check(PflTestKit.Kind.Invariant, g.IsSolid(Mid, 0, Mid) && g.TagAt(Mid, 0, Mid) == VoxelGrid.TagFloor,
                            "地板层（y=0）整图实心", "TagFloor");
                        PflTestKit.Check(PflTestKit.Kind.Invariant, g.IsSolid(Mid, 6, Mid) && g.TagAt(Mid, 6, Mid) == VoxelGrid.TagRoof,
                            "屋顶层（y=6）整图实心", "TagRoof（补屋顶生效）");
                        PflTestKit.Check(PflTestKit.Kind.Invariant, g.IsSolid(0, 3, Mid) && g.TagAt(0, 3, Mid) == VoxelGrid.TagWall,
                            "边界墙（x=0, y=3）实心", "TagWall");
                        PflTestKit.Check(PflTestKit.Kind.Invariant, !g.IsSolid(Mid, 3, Mid),
                            "舱内中心（x=12,y=3）为空", "未被壳/场景件占用");
                    }
                }
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "建块异常", e.Message);
            }
            finally { DestroyTestMap(map); }
            PflTestKit.End();
        }

        // ── ⑤ 墙伤害 → 拆墙清格 → 穿透 ────────────────────────
        private static void CaseWallDamageAndPenetration()
        {
            PflTestKit.Begin("墙伤害 / 拆墙清格 / 再射击穿透（打一堵墙就停）", "体素");
            Map? map = null;
            try
            {
                map = CreateTestMap("PF_RoomPocket", "PFMapVoxel_Wall");
                var voxel = map != null ? MappartVoxelRegistry.Ensure(map) : null;
                if (map == null || voxel == null)
                {
                    PflTestKit.CheckUnchecked("测试图/块", "生成失败或无壳");
                }
                else
                {
                    var grid = voxel.Grid;
                    var wallA = SpawnWall(map, Mid, Mid);
                    var wallB = SpawnWall(map, Mid + 4, Mid);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, wallA != null && wallB != null, "两堵测试墙已生成", "中心 + 右 4 格");
                    PflTestKit.Check(PflTestKit.Kind.Invariant, grid.IsSolid(Mid, 3, Mid) && grid.TagAt(Mid, 3, Mid) == VoxelGrid.TagWall,
                        "生成墙 ⇒ 体素层 2–6 实时置实心", "ThingSpawned → SetCell");

                    var segStart = new DVector3(3.5, 3.5, Mid + 0.5);
                    var segEnd = new DVector3(TestSize - 0.5, 3.5, Mid + 0.5);
                    bool first = VoxelRaycast.TryFirstSolid(grid, segStart, segEnd, out int x, out _, out _, out _);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, first && x == Mid,
                        "两堵墙在前 ⇒ 先命中第一堵（打一堵墙就停）", $"x={x} expect={Mid}");

                    if (wallA != null)
                    {
                        float hp = wallA.HitPoints;
                        wallA.TakeDamage(new DamageInfo(DamageDefOf.Bullet, 20f));
                        PflTestKit.Check(PflTestKit.Kind.Value, wallA.HitPoints < hp,
                            "子弹伤害 → 建筑掉血", $"{hp:F0}→{wallA.HitPoints:F0}");

                        wallA.TakeDamage(new DamageInfo(DamageDefOf.Bullet, 100000f));
                        PflTestKit.Check(PflTestKit.Kind.Invariant, wallA.Destroyed || !wallA.Spawned,
                            "大额伤害 → 建筑被摧毁", "Destroyed/despawn");
                        PflTestKit.Check(PflTestKit.Kind.Invariant, !grid.IsSolid(Mid, 3, Mid),
                            "拆墙事件 → 该格体素清空", "ThingDespawned → SetCell(false)");
                    }

                    bool second = VoxelRaycast.TryFirstSolid(grid, segStart, segEnd, out int x2, out _, out _, out _);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, second && x2 == Mid + 4,
                        "第一堵没了 ⇒ 第二发命中第二堵（穿透了缺口）", $"x={x2} expect={Mid + 4}");

                    if (wallB != null)
                    {
                        wallB.TakeDamage(new DamageInfo(DamageDefOf.Bullet, 100000f));
                        bool third = VoxelRaycast.TryFirstSolid(grid, segStart, segEnd, out int x3, out _, out _, out _);
                        PflTestKit.Check(PflTestKit.Kind.Invariant, !third || x3 > Mid + 4,
                            "两堵都拆 ⇒ 射线越过缺口（直到边界墙）", $"x={x3}");
                    }
                }
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "墙伤害异常", e.Message);
            }
            finally { DestroyTestMap(map); }
            PflTestKit.End();
        }

        // ── ⑥ 无壳回退 ─────────────────────────────────────────
        private static void CaseNoShellFallback()
        {
            PflTestKit.Begin("无壳图回退（不建块）", "体素");
            Map? map = null;
            try
            {
                map = CreateTestMap("PF_RoomPocket", "PFMapVoxel_NoShell");
                if (map == null)
                {
                    PflTestKit.CheckUnchecked("生成测试图", "生成失败");
                }
                else
                {
                    // 先拆掉边界墙（壳），再 Ensure ⇒ 应拒绝建块。
                    int removed = 0;
                    foreach (var cell in CellRect.WholeMap(map).EdgeCells)
                    {
                        var things = map.thingGrid.ThingsListAt(cell);
                        for (int i = 0; i < things.Count; i++)
                        {
                            if (things[i] is Building b && b.def?.building?.isWall == true)
                            {
                                b.Destroy();
                                removed++;
                            }
                        }
                    }
                    PflTestKit.Check(PflTestKit.Kind.Invariant, !VoxelMapSource.HasShell(map),
                        "拆掉边界墙 ⇒ HasShell=false", $"拆除 {removed} 段");
                    PflTestKit.Check(PflTestKit.Kind.Invariant, MappartVoxelRegistry.Ensure(map) == null,
                        "无壳 ⇒ Ensure 不建块（回退外 box）", "旧图行为保持");
                }
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "无壳回退异常", e.Message);
            }
            finally { DestroyTestMap(map); }
            PflTestKit.End();
        }

        // ── ⑦ 命中链（体素 / 空层 / 无块回退）──────────────────
        private static void CaseTraceVoxel()
        {
            PflTestKit.Begin("命中链（体素命中 / 空层不命中 / 无块回退 OBB）", "体素");
            const int voxelMapId = 990001;
            const int noBlockMapId = 990002;
            try
            {
                MappartVoxelRegistry.SetForTest(new MappartVoxel
                {
                    MapId = voxelMapId,
                    Grid = SyntheticGrid(5, 7, 5, (2, 2, 0, VoxelGrid.TagWall)),
                    LocalOffset = DVector3.zero,
                });

                var entity = MappartEntity(1, voxelMapId);
                var start = new DVector3(0.5, 2.5, 0.5);
                var end = new DVector3(4.5, 2.5, 0.5);
                bool hit = CombatManager.TryFindNearestPart(entity, start, end, true, out var nearest);
                PflTestKit.Check(PflTestKit.Kind.Invariant, hit && nearest.IsVoxel && nearest.VoxelX == 2 && nearest.VoxelY == 2,
                    "有块 Mappart → 体素命中 (2,2,0)", $"hit={hit} voxel={nearest.IsVoxel} cell=({nearest.VoxelX},{nearest.VoxelY},{nearest.VoxelZ})");

                bool miss = CombatManager.TryFindNearestPart(entity,
                    new DVector3(0.5, 4.5, 0.5), new DVector3(4.5, 4.5, 0.5), true, out _);
                PflTestKit.Check(PflTestKit.Kind.Invariant, !miss,
                    "穿过 part OBB、体素为空 ⇒ 不命中（没有回退外 box）", "这是 2a 的关键反例");

                var noBlock = MappartEntity(2, noBlockMapId);
                bool obb = CombatManager.TryFindNearestPart(noBlock,
                    new DVector3(0.5, 4.5, 0.5), new DVector3(4.5, 4.5, 0.5), true, out var obbHit);
                PflTestKit.Check(PflTestKit.Kind.Invariant, obb && !obbHit.IsVoxel,
                    "无块 Mappart → 回退 OBB（旧行为）", $"hit={obb} voxel={obbHit.IsVoxel}");

                var list = new List<CombatManager.PartRayHit>();
                CombatManager.TraceEntityParts(entity, start, end, list, false);
                PflTestKit.Check(PflTestKit.Kind.Invariant, list.Count == 1 && list[0].IsVoxel,
                    "TraceEntityParts → 单条体素命中", $"count={list.Count}");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "命中链异常", e.Message);
            }
            finally
            {
                MappartVoxelRegistry.Drop(voxelMapId);
                MappartVoxelRegistry.Drop(noBlockMapId);
            }
            PflTestKit.End();
        }

        // ── ⑧ 渲染数据 ─────────────────────────────────────────
        private static void CaseRenderData()
        {
            PflTestKit.Begin("渲染数据（每 tag 面数 / 地板矩形 / 块偏移）", "体素");
            Map? map = null;
            try
            {
                map = CreateTestMap("PF_RoomPocket", "PFMapVoxel_Mesh");
                var voxel = map != null ? MappartVoxelRegistry.Ensure(map) : null;
                if (map == null || voxel == null)
                {
                    PflTestKit.CheckUnchecked("测试图/块", "生成失败或无壳");
                }
                else
                {
                    var set = VoxelSurfaceMesh.Build(voxel.Grid, DVector3.zero);
                    int floorQ = set.ByTag[VoxelGrid.TagFloor].QuadCount;
                    int wallQ = set.ByTag[VoxelGrid.TagWall].QuadCount;
                    int roofQ = set.ByTag[VoxelGrid.TagRoof].QuadCount;
                    PflTestKit.Check(PflTestKit.Kind.Invariant, floorQ > 0 && wallQ > 0 && roofQ > 0,
                        "地板/墙/屋顶都有面", $"地={floorQ} 墙={wallQ} 顶={roofQ}");

                    int area = 0;
                    foreach (var r in set.FloorRects)
                        area += (r.X1 - r.X0 + 1) * (r.Z1 - r.Z0 + 1);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, area == TestSize * TestSize,
                        "地板矩形覆盖整图（给建筑表现贴地）", $"area={area} expect={TestSize * TestSize}");

                    var shifted = VoxelSurfaceMesh.Build(voxel.Grid, voxel.LocalOffset);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, shifted.ByTag[VoxelGrid.TagFloor].QuadCount == floorQ,
                        "块偏移只平移、不改面数", "同 quad 数");

                    Log.Message($"[体素映射验收] 渲染网格：地板 {floorQ} 面 / 墙 {wallQ} 面 / 屋顶 {roofQ} 面，"
                        + $"地板矩形 {set.FloorRects.Count} 块（{area} 格），LocalOffset=({voxel.LocalOffset.x:F1},{voxel.LocalOffset.y:F1},{voxel.LocalOffset.z:F1})");
                }
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "渲染数据异常", e.Message);
            }
            finally { DestroyTestMap(map); }
            PflTestKit.End();
        }

        // ── ⑨ 旧批次可同步判的部分 ─────────────────────────────
        private static void CasePartWorldMath()
        {
            PflTestKit.Begin("旧批次同步判据（PartWorld 合成 / GetLocalBounds）", "体素");
            try
            {
                var entity = new SpaceEntity(77, 0);
                entity.SetPositionVelocity(new DVector3(3, 4, 5), DVector3.zero);
                entity.SetRotation(DQuaternion.identity);
                var part = new SpacePart { partId = 1, positionShip = new DVector3(10, 0, 0), boundsSizeShip = new DVector3(2, 2, 2) };
                entity.SetParts(new List<SpacePart> { part });

                var world = PartWorld.PartWorldPos(DVector3.zero, DQuaternion.identity, entity, part);
                var expect = new DVector3(13, 4, 5);
                PflTestKit.Check(PflTestKit.Kind.Invariant, (world - expect).magnitude < 1e-9,
                    "PartWorld：组原点 + 实体偏移 + 件偏移", $"({world.x:F1},{world.y:F1},{world.z:F1})");

                entity.GetLocalBounds(out var min, out var max);
                // 件中心 x=10、半宽 1 ⇒ 局部包围盒 x∈[9,11]（包含件偏移；不是实体中心的 ±半宽）
                PflTestKit.Check(PflTestKit.Kind.Invariant,
                    Math.Abs(min.x - 9.0) < 1e-6 && Math.Abs(max.x - 11.0) < 1e-6,
                    "GetLocalBounds 含件偏移（x∈[9,11]）", $"x∈[{min.x:F1},{max.x:F1}]");

                var back = PartWorld.WorldToEntityLocal(world, DVector3.zero, DQuaternion.identity, entity);
                PflTestKit.Check(PflTestKit.Kind.Invariant, (back - part.positionShip).magnitude < 1e-9,
                    "世界 → 实体局部往返", $"back=({back.x:F1},{back.y:F1},{back.z:F1})");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "PartWorld 异常", e.Message);
            }
            PflTestKit.End();
        }

        // ── ⑩ 明确未覆盖 ───────────────────────────────────────
        private static void CaseUnchecked()
        {
            PflTestKit.Begin("未覆盖项登记（真实场景/人眼）", "体素");
            PflTestKit.CheckUnchecked("爆炸落点（P5b）", "需要真实交战/弹头命中帧；同步段只验了坐标合成");
            PflTestKit.CheckUnchecked("行星撞击（P3）", "需要着陆/坠毁物理过程跑完；按行星着陆场景手测");
            PflTestKit.CheckUnchecked("静置凭证复位（P4）", "`restingPairs` 是内部状态，无公开入口；由单测钉住");
            PflTestKit.CheckUnchecked("P6 跳帮落点", "产品口径未裁；未动代码");
            PflTestKit.CheckUnchecked("2b 实船对撞（单件站 × 船）", "需注册测试编队并跑物理步；单测已验宿主选择，实撞按冒烟手测");
            PflTestKit.CheckUnchecked("PFView 实际绘制/外观", "需要渲染帧与人眼；本验收只验网格数据");
            PflTestKit.Check(PflTestKit.Kind.Coverage, true, "登记完成");
            PflTestKit.End();
        }

        // ── 工具 ───────────────────────────────────────────────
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

        private static SpaceEntity MappartEntity(int id, int mapId)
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
            var thing = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel);
            return GenSpawn.Spawn(thing, cell, map) as Building;
        }

        private static bool Sample(VoxelGrid grid, UnityEngine.Vector3 p)
        {
            int x = UnityEngine.Mathf.FloorToInt(p.x);
            int y = UnityEngine.Mathf.FloorToInt(p.y);
            int z = UnityEngine.Mathf.FloorToInt(p.z);
            return grid.InRange(x, y, z) && grid.IsSolid(x, y, z);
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
            try
            {
                if (Current.Game != null) Current.Game.DeinitAndRemoveMap(map, false);
            }
            catch (Exception e)
            {
                Log.Warning("[体素映射验收] 测试图清理失败（Deinit）: " + e.Message);
            }
            try { parent?.Destroy(); }
            catch (Exception e) { Log.Warning("[体素映射验收] 测试图清理失败（Parent）: " + e.Message); }
        }
    }
}
