using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 盒分解策略台架。
    ///
    /// 编辑模式（更接近真实建造/拆除）：
    ///   - 随机删掉一个**已有格子**
    ///   - 随机在**已有格子的面邻居**上加一格
    ///
    /// 策略：
    ///   A 全量重建（基准质量与最坏耗时）
    ///   B 固定格子分块（S=8/16，块内重分解）
    ///   C 事件驱动区域重分解（受影响盒的并集包围盒内重贪心）
    ///   D 逐层 2D 分解 + 跨层合并（E 为质量参照，每次都全量）
    ///
    /// 判据：①每次编辑耗时 ②末态盒数 vs 各自的全量重建 ③反复"挖-补"后的漂移
    /// </summary>
    public class VoxelBoxStrategyBench
    {
        private readonly ITestOutputHelper _out;
        public VoxelBoxStrategyBench(ITestOutputHelper output) => _out = output;

        private const int NX = 24, NY = 24, NZ = 6;

        private static VoxelGrid MakeShip()
        {
            var cells = new bool[NX * NY * NZ];
            void Set(int x, int y, int z) { if (x >= 0 && x < NX && y >= 0 && y < NY && z >= 0 && z < NZ) cells[(z * NY + y) * NX + x] = true; }

            for (int y = 0; y < NY; y++)
                for (int x = 0; x < NX; x++) { Set(x, y, 0); Set(x, y, 5); }
            for (int y = 0; y < NY; y++)
                for (int z = 0; z <= 5; z++) { Set(0, y, z); Set(NX - 1, y, z); }
            for (int x = 0; x < NX; x++)
                for (int z = 0; z <= 5; z++) { Set(x, 0, z); Set(x, NY - 1, z); }
            for (int z = 1; z <= 4; z++) { Set(8, 10, z); Set(16, 14, z); }

            return VoxelGrid.Build(cells, NX, NY, NZ);
        }

        // ── 编辑序列：删已有格 / 在已有格旁加一格 ──
        private static List<(int x, int y, int z, bool solid)> MakeEdits(int seed, int count)
        {
            var rnd = new Random(seed);
            var g = MakeShip();
            var edits = new List<(int, int, int, bool)>(count);

            int[] dxs = { 1, -1, 0, 0, 0, 0 };
            int[] dys = { 0, 0, 1, -1, 0, 0 };
            int[] dzs = { 0, 0, 0, 0, 1, -1 };

            for (int i = 0; i < count; i++)
            {
                // 找全部实心格（场景小，直接扫）
                var solid = new List<int>();
                for (int z = 0; z < NZ; z++)
                    for (int y = 0; y < NY; y++)
                        for (int x = 0; x < NX; x++)
                            if (g.IsSolid(x, y, z)) solid.Add((z * NY + y) * NX + x);
                if (solid.Count == 0) break;

                bool doDelete = rnd.Next(2) == 0;
                if (doDelete)
                {
                    int idx = solid[rnd.Next(solid.Count)];
                    int z = idx / (NX * NY), r = idx % (NX * NY), y = r / NX, x = r % NX;
                    g.SetCell(x, y, z, false);
                    edits.Add((x, y, z, false));
                }
                else
                {
                    // 从某个实心格出发找一个空的面邻居
                    int idx = solid[rnd.Next(solid.Count)];
                    int z = idx / (NX * NY), r = idx % (NX * NY), y = r / NX, x = r % NX;
                    int dir = rnd.Next(6);
                    int nx2 = x + dxs[dir], ny2 = y + dys[dir], nz2 = z + dzs[dir];
                    if (nx2 < 0 || nx2 >= NX || ny2 < 0 || ny2 >= NY || nz2 < 0 || nz2 >= NZ || g.IsSolid(nx2, ny2, nz2))
                    {
                        // 退化成一个合法的删除
                        g.SetCell(x, y, z, false);
                        edits.Add((x, y, z, false));
                    }
                    else
                    {
                        g.SetCell(nx2, ny2, nz2, true);
                        edits.Add((nx2, ny2, nz2, true));
                    }
                }
            }
            return edits;
        }

        // ── 区域贪心（owner<0 且实心才算可用）──
        private static List<VoxelBox> GreedyRegion(VoxelGrid g, int[] owner,
            int x0, int y0, int z0, int x1, int y1, int z1)
        {
            var list = new List<VoxelBox>();
            int nx = g.Nx, ny = g.Ny;
            bool Free(int x, int y, int z) => g.IsSolid(x, y, z) && owner[(z * ny + y) * nx + x] < 0;

            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        if (!Free(x, y, z)) continue;
                        int sx = 1;
                        while (x + sx <= x1 && Free(x + sx, y, z)) sx++;
                        int sy = 1;
                        while (y + sy <= y1)
                        {
                            bool ok = true;
                            for (int dx = 0; dx < sx; dx++) if (!Free(x + dx, y + sy, z)) { ok = false; break; }
                            if (!ok) break;
                            sy++;
                        }
                        int sz = 1;
                        while (z + sz <= z1)
                        {
                            bool ok = true;
                            for (int dy = 0; dy < sy && ok; dy++)
                                for (int dx = 0; dx < sx; dx++) if (!Free(x + dx, y + dy, z + sz)) { ok = false; break; }
                            if (!ok) break;
                            sz++;
                        }
                        int id = owner[(z * ny + y) * nx + x];
                        for (int dz = 0; dz < sz; dz++)
                            for (int dy = 0; dy < sy; dy++)
                                for (int dx = 0; dx < sx; dx++)
                                    owner[((z + dz) * ny + (y + dy)) * nx + (x + dx)] = id < 0 ? 0 : id;

                        list.Add(new VoxelBox { X = x, Y = y, Z = z, SX = sx, SY = sy, SZ = sz });
                    }
            return list;
        }

        private static int[] BuildOwner(VoxelGrid g, List<VoxelBox> boxes)
        {
            var owner = new int[g.Nx * g.Ny * g.Nz];
            for (int i = 0; i < owner.Length; i++) owner[i] = -1;
            int nx = g.Nx, ny = g.Ny;
            for (int b = 0; b < boxes.Count; b++)
            {
                var box = boxes[b];
                for (int z = box.Z; z < box.Z + box.SZ; z++)
                    for (int y = box.Y; y < box.Y + box.SY; y++)
                        for (int x = box.X; x < box.X + box.SX; x++)
                            owner[(z * ny + y) * nx + x] = b;
            }
            return owner;
        }

        private static bool Intersects(in VoxelBox b, int x0, int y0, int z0, int x1, int y1, int z1)
            => b.X < x1 && x0 < b.X + b.SX && b.Y < y1 && y0 < b.Y + b.SY && b.Z < z1 && z0 < b.Z + b.SZ;

        // ── 策略 D：逐层 2D 分解（两种扫描序取较优）+ 跨层合并 ──
        private static List<VoxelBox> BuildLayered(VoxelGrid g)
        {
            var merged = new Dictionary<(int x, int y, int sx, int sy), List<int>>();   // 矩形 → 出现的 z 列表

            for (int z = 0; z < g.Nz; z++)
            {
                var a = Layer2D(g, z, xFirst: true);
                var b = Layer2D(g, z, xFirst: false);
                var best = a.Count <= b.Count ? a : b;
                foreach (var r in best)
                {
                    var key = (r.x, r.y, r.sx, r.sy);
                    if (!merged.TryGetValue(key, out var zs)) { zs = new List<int>(); merged[key] = zs; }
                    zs.Add(z);
                }
            }

            var boxes = new List<VoxelBox>();
            foreach (var kv in merged)
            {
                var zs = kv.Value;
                zs.Sort();
                int start = zs[0], prev = zs[0];
                for (int i = 1; i <= zs.Count; i++)
                {
                    if (i == zs.Count || zs[i] != prev + 1)
                    {
                        boxes.Add(new VoxelBox { X = kv.Key.x, Y = kv.Key.y, Z = start, SX = kv.Key.sx, SY = kv.Key.sy, SZ = prev - start + 1 });
                        if (i < zs.Count) { start = zs[i]; prev = zs[i]; }
                    }
                    else prev = zs[i];
                }
            }
            return boxes;
        }

        private static List<(int x, int y, int sx, int sy)> Layer2D(VoxelGrid g, int z, bool xFirst)
        {
            int nx = g.Nx, ny = g.Ny;
            var used = new bool[nx * ny];
            var list = new List<(int, int, int, int)>();
            bool Free(int x, int y) => g.IsSolid(x, y, z) && !used[y * nx + x];

            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    if (!Free(x, y)) continue;
                    int sx = 1, sy = 1;
                    if (xFirst)
                    {
                        while (x + sx < nx && Free(x + sx, y)) sx++;
                        while (y + sy < ny)
                        {
                            bool ok = true;
                            for (int dx = 0; dx < sx; dx++) if (!Free(x + dx, y + sy)) { ok = false; break; }
                            if (!ok) break;
                            sy++;
                        }
                    }
                    else
                    {
                        while (y + sy < ny && Free(x, y + sy)) sy++;
                        while (x + sx < nx)
                        {
                            bool ok = true;
                            for (int dy = 0; dy < sy; dy++) if (!Free(x + sx, y + dy)) { ok = false; break; }
                            if (!ok) break;
                            sx++;
                        }
                    }
                    for (int dy = 0; dy < sy; dy++)
                        for (int dx = 0; dx < sx; dx++) used[(y + dy) * nx + (x + dx)] = true;
                    list.Add((x, y, sx, sy));
                }
            return list;
        }

        // ── 策略 E：切/合 + 阈值重建 ──
        private static bool Contains(in VoxelBox b, int x, int y, int z)
            => b.X <= x && x < b.X + b.SX && b.Y <= y && y < b.Y + b.SY && b.Z <= z && z < b.Z + b.SZ;

        /// <summary>两盒并集仍是一个盒（体积守恒且不相交）。</summary>
        private static bool TryMerge(in VoxelBox a, in VoxelBox b, out VoxelBox merged)
        {
            int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X + a.SX, b.X + b.SX);
            int y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y + a.SY, b.Y + b.SY);
            int z0 = Math.Min(a.Z, b.Z), z1 = Math.Max(a.Z + a.SZ, b.Z + b.SZ);
            long box = (long)(x1 - x0) * (y1 - y0) * (z1 - z0);
            long sum = (long)a.CellCount + b.CellCount;
            merged = new VoxelBox { X = x0, Y = y0, Z = z0, SX = x1 - x0, SY = y1 - y0, SZ = z1 - z0 };
            return box == sum;
        }

        /// <summary>把格子邻域内的盒反复两两合并，直到合不动。</summary>
        private static void LocalMerge(List<VoxelBox> list, int cx, int cy, int cz)
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                var near = new List<int>();
                for (int i = 0; i < list.Count; i++)
                    if (Intersects(list[i], cx - 1, cy - 1, cz - 1, cx + 2, cy + 2, cz + 2)) near.Add(i);

                for (int a = 0; a < near.Count && !changed; a++)
                    for (int b = a + 1; b < near.Count; b++)
                    {
                        if (TryMerge(list[near[a]], list[near[b]], out var m))
                        {
                            list[near[a]] = m;
                            list.RemoveAt(near[b]);
                            changed = true;
                            break;
                        }
                    }
            }
        }

        /// <summary>把盒去掉一格后切成 ≤6 块。</summary>
        private static void SplitBox(List<VoxelBox> list, int idx, int cx, int cy, int cz)
        {
            var b = list[idx];
            list.RemoveAt(idx);
            void Add(int x0, int y0, int z0, int x1, int y1, int z1)
            {
                if (x1 > x0 && y1 > y0 && z1 > z0)
                    list.Add(new VoxelBox { X = x0, Y = y0, Z = z0, SX = x1 - x0, SY = y1 - y0, SZ = z1 - z0 });
            }
            Add(b.X, b.Y, b.Z, cx, b.Y + b.SY, b.Z + b.SZ);
            Add(cx + 1, b.Y, b.Z, b.X + b.SX, b.Y + b.SY, b.Z + b.SZ);
            Add(cx, b.Y, b.Z, cx + 1, cy, b.Z + b.SZ);
            Add(cx, cy + 1, b.Z, cx + 1, b.Y + b.SY, b.Z + b.SZ);
            Add(cx, cy, b.Z, cx + 1, cy + 1, cz);
            Add(cx, cy, cz + 1, cx + 1, cy + 1, b.Z + b.SZ);
        }

        [Fact]
        public void CompareStrategies()
        {
            const int EDITS = 400;
            var edits = MakeEdits(20261128, EDITS);
            int deletes = 0, adds = 0;
            foreach (var e in edits) if (e.solid) adds++; else deletes++;

            var lines = new List<string> { $"场景 {NX}×{NY}×{NZ}，编辑 {edits.Count} 次（删 {deletes} / 加 {adds}）" };

            // 质量参照：全量 3D 贪心 vs 全量逐层
            {
                var g0 = MakeShip();
                foreach (var e in edits) g0.SetCell(e.x, e.y, e.z, e.solid);
                var a = VoxelBoxSet.Build(g0);
                var d = BuildLayered(g0);
                int tall2 = 0, tall4 = 0, tallMax = 0;
                foreach (var b in d) { if (b.SZ >= 2) tall2++; if (b.SZ >= 4) tall4++; if (b.SZ > tallMax) tallMax = b.SZ; }
                lines.Add($"质量（末态全量）：A 3D贪心 {a.Count} 盒 ｜ D 逐层+合并 {d.Count} 盒");
                lines.Add($"D 的竖向合并：SZ≥2 的 {tall2} 个，其中 SZ≥4 的 {tall4} 个，最高 {tallMax} 层");

                // 初始船体（未编辑）单独看一次：外墙应合成 SZ=4 的竖盒
                var gRaw = MakeShip();
                var dRaw = BuildLayered(gRaw);
                var aRaw = VoxelBoxSet.Build(gRaw);
                var tall = new List<string>();
                foreach (var b in dRaw)
                    if (b.SZ >= 2) tall.Add($"[{b.X},{b.Y},{b.Z}] {b.SX}×{b.SY}×{b.SZ}");
                lines.Add($"初始船体：A {aRaw.Count} 盒 ｜ D {dRaw.Count} 盒；D 中 SZ≥2 的盒：{string.Join("  ", tall)}");
            }

            // A 全量重建
            {
                var g = MakeShip(); var sw = new Stopwatch();
                double total = 0, max = 0; var samples = new List<double>();
                foreach (var e in edits)
                {
                    g.SetCell(e.x, e.y, e.z, e.solid);
                    sw.Restart(); var s = VoxelBoxSet.Build(g); sw.Stop();
                    double us = sw.Elapsed.TotalMilliseconds * 1000.0;
                    total += us; max = Math.Max(max, us); samples.Add(us);
                }
                samples.Sort();
                lines.Add($"A 全量重建 ：平均 {total / edits.Count,7:F1} µs  p95 {samples[(int)(samples.Count * 0.95)],7:F1}  max {max,8:F1}  末态 {VoxelBoxSet.Build(g).Count} 盒");
            }

            // B 格子分块
            foreach (int S in new[] { 8, 16 })
            {
                var g = MakeShip();
                var list = new List<VoxelBox>(VoxelBoxSet.Build(g).Boxes);
                var sw = new Stopwatch(); double total = 0, max = 0; var samples = new List<double>();
                foreach (var e in edits)
                {
                    sw.Restart();
                    g.SetCell(e.x, e.y, e.z, e.solid);
                    int bx = e.x / S * S, by = e.y / S * S, bz = e.z / S * S;
                    int ex = Math.Min(bx + S, NX), ey = Math.Min(by + S, NY), ez = Math.Min(bz + S, NZ);
                    var keep = new List<VoxelBox>();
                    foreach (var b in list) if (!Intersects(b, bx, by, bz, ex, ey, ez)) keep.Add(b);
                    var owner = BuildOwner(g, keep);
                    keep.AddRange(GreedyRegion(g, owner, bx, by, bz, ex - 1, ey - 1, ez - 1));
                    list = keep;
                    sw.Stop();
                    double us = sw.Elapsed.TotalMilliseconds * 1000.0;
                    total += us; max = Math.Max(max, us); samples.Add(us);
                }
                samples.Sort();
                lines.Add($"B 分块 S={S,2}  ：平均 {total / edits.Count,7:F1} µs  p95 {samples[(int)(samples.Count * 0.95)],7:F1}  max {max,8:F1}  末态 {list.Count} 盒");
            }

            // C 事件驱动区域
            {
                var g = MakeShip();
                var list = new List<VoxelBox>(VoxelBoxSet.Build(g).Boxes);
                var sw = new Stopwatch(); double total = 0, max = 0; var samples = new List<double>();
                foreach (var e in edits)
                {
                    sw.Restart();
                    g.SetCell(e.x, e.y, e.z, e.solid);
                    int x0 = e.x - 1, y0 = e.y - 1, z0 = e.z - 1, x1 = e.x + 2, y1 = e.y + 2, z1 = e.z + 2;
                    int rx0 = e.x, ry0 = e.y, rz0 = e.z, rx1 = e.x + 1, ry1 = e.y + 1, rz1 = e.z + 1;
                    var keep = new List<VoxelBox>();
                    foreach (var b in list)
                    {
                        if (Intersects(b, x0, y0, z0, x1, y1, z1))
                        {
                            rx0 = Math.Min(rx0, b.X); ry0 = Math.Min(ry0, b.Y); rz0 = Math.Min(rz0, b.Z);
                            rx1 = Math.Max(rx1, b.X + b.SX); ry1 = Math.Max(ry1, b.Y + b.SY); rz1 = Math.Max(rz1, b.Z + b.SZ);
                        }
                        else keep.Add(b);
                    }
                    var owner = BuildOwner(g, keep);
                    keep.AddRange(GreedyRegion(g, owner, rx0, ry0, rz0,
                        Math.Min(rx1 - 1, NX - 1), Math.Min(ry1 - 1, NY - 1), Math.Min(rz1 - 1, NZ - 1)));
                    list = keep;
                    sw.Stop();
                    double us = sw.Elapsed.TotalMilliseconds * 1000.0;
                    total += us; max = Math.Max(max, us); samples.Add(us);
                }
                samples.Sort();
                lines.Add($"C 事件区域 ：平均 {total / edits.Count,7:F1} µs  p95 {samples[(int)(samples.Count * 0.95)],7:F1}  max {max,8:F1}  末态 {list.Count} 盒");
            }

            // 漂移：同一格反复"挖-补" 1000 次（策略 C）
            {
                var g = MakeShip();
                var list = new List<VoxelBox>(VoxelBoxSet.Build(g).Boxes);
                int start = list.Count;
                int cell = (1 * NY + 12) * NX + 12;   // 地板中央
                int cz = cell / (NX * NY), cr = cell % (NX * NY), cy = cr / NX, cx = cr % NX;

                for (int it = 0; it < 1000; it++)
                {
                    bool solid = it % 2 == 0 ? false : true;
                    g.SetCell(cx, cy, cz, solid);

                    int x0 = cx - 1, y0 = cy - 1, z0 = cz - 1, x1 = cx + 2, y1 = cy + 2, z1 = cz + 2;
                    int rx0 = cx, ry0 = cy, rz0 = cz, rx1 = cx + 1, ry1 = cy + 1, rz1 = cz + 1;
                    var keep = new List<VoxelBox>();
                    foreach (var b in list)
                    {
                        if (Intersects(b, x0, y0, z0, x1, y1, z1))
                        {
                            rx0 = Math.Min(rx0, b.X); ry0 = Math.Min(ry0, b.Y); rz0 = Math.Min(rz0, b.Z);
                            rx1 = Math.Max(rx1, b.X + b.SX); ry1 = Math.Max(ry1, b.Y + b.SY); rz1 = Math.Max(rz1, b.Z + b.SZ);
                        }
                        else keep.Add(b);
                    }
                    var owner = BuildOwner(g, keep);
                    keep.AddRange(GreedyRegion(g, owner, rx0, ry0, rz0,
                        Math.Min(rx1 - 1, NX - 1), Math.Min(ry1 - 1, NY - 1), Math.Min(rz1 - 1, NZ - 1)));
                    list = keep;
                }
                var fresh = VoxelBoxSet.Build(g);
                lines.Add($"漂移（1000 次挖-补）：起始 {start} 盒 → C 末态 {list.Count} 盒，全量重建 {fresh.Count} 盒");
            }

            // 攒批对比：每 tick 8 次编辑
            {
                const int K = 8;
                var g = MakeShip();
                var list = new List<VoxelBox>(VoxelBoxSet.Build(g).Boxes);
                var sw = new Stopwatch();
                double perEditTotal = 0, batchTotal = 0;
                int ticks = 0;

                for (int i = 0; i < edits.Count; i += K)
                {
                    ticks++;
                    // ① 逐次修复（不攒）
                    var g1 = g;   // 同一状态起点
                    var list1 = new List<VoxelBox>(list);
                    sw.Restart();
                    for (int k = i; k < Math.Min(i + K, edits.Count); k++)
                    {
                        g1.SetCell(edits[k].x, edits[k].y, edits[k].z, edits[k].solid);
                        int x0 = edits[k].x - 1, y0 = edits[k].y - 1, z0 = edits[k].z - 1;
                        int x1 = edits[k].x + 2, y1 = edits[k].y + 2, z1 = edits[k].z + 2;
                        int rx0 = edits[k].x, ry0 = edits[k].y, rz0 = edits[k].z;
                        int rx1 = edits[k].x + 1, ry1 = edits[k].y + 1, rz1 = edits[k].z + 1;
                        var keep = new List<VoxelBox>();
                        foreach (var b in list1)
                        {
                            if (Intersects(b, x0, y0, z0, x1, y1, z1))
                            {
                                rx0 = Math.Min(rx0, b.X); ry0 = Math.Min(ry0, b.Y); rz0 = Math.Min(rz0, b.Z);
                                rx1 = Math.Max(rx1, b.X + b.SX); ry1 = Math.Max(ry1, b.Y + b.SY); rz1 = Math.Max(rz1, b.Z + b.SZ);
                            }
                            else keep.Add(b);
                        }
                        var own = BuildOwner(g1, keep);
                        keep.AddRange(GreedyRegion(g1, own, rx0, ry0, rz0,
                            Math.Min(rx1 - 1, NX - 1), Math.Min(ry1 - 1, NY - 1), Math.Min(rz1 - 1, NZ - 1)));
                        list1 = keep;
                    }
                    sw.Stop();
                    perEditTotal += sw.Elapsed.TotalMilliseconds * 1000.0;

                    // ② 攒批修复
                    sw.Restart();
                    int ux0 = NX, uy0 = NY, uz0 = NZ, ux1 = 0, uy1 = 0, uz1 = 0;
                    for (int k = i; k < Math.Min(i + K, edits.Count); k++)
                    {
                        g.SetCell(edits[k].x, edits[k].y, edits[k].z, edits[k].solid);
                        ux0 = Math.Min(ux0, edits[k].x); uy0 = Math.Min(uy0, edits[k].y); uz0 = Math.Min(uz0, edits[k].z);
                        ux1 = Math.Max(ux1, edits[k].x + 1); uy1 = Math.Max(uy1, edits[k].y + 1); uz1 = Math.Max(uz1, edits[k].z + 1);
                    }
                    {
                        var keep = new List<VoxelBox>();
                        int rx0 = ux0, ry0 = uy0, rz0 = uz0, rx1 = ux1, ry1 = uy1, rz1 = uz1;
                        foreach (var b in list)
                        {
                            if (Intersects(b, ux0 - 1, uy0 - 1, uz0 - 1, ux1 + 1, uy1 + 1, uz1 + 1))
                            {
                                rx0 = Math.Min(rx0, b.X); ry0 = Math.Min(ry0, b.Y); rz0 = Math.Min(rz0, b.Z);
                                rx1 = Math.Max(rx1, b.X + b.SX); ry1 = Math.Max(ry1, b.Y + b.SY); rz1 = Math.Max(rz1, b.Z + b.SZ);
                            }
                            else keep.Add(b);
                        }
                        var own = BuildOwner(g, keep);
                        keep.AddRange(GreedyRegion(g, own, rx0, ry0, rz0,
                            Math.Min(rx1 - 1, NX - 1), Math.Min(ry1 - 1, NY - 1), Math.Min(rz1 - 1, NZ - 1)));
                        list = keep;
                    }
                    sw.Stop();
                    batchTotal += sw.Elapsed.TotalMilliseconds * 1000.0;
                }

                lines.Add($"攒批（每 tick {K} 次编辑，{ticks} tick）：逐次修复 {perEditTotal / ticks,7:F1} µs/tick ｜ 攒批修复 {batchTotal / ticks,7:F1} µs/tick");
                lines.Add($"  单次编辑摊薄：逐次 {perEditTotal / edits.Count,6:F1} µs ｜ 攒批 {batchTotal / edits.Count,6:F1} µs");
            }

            // E 切/合 + 阈值重建
            {
                var g = MakeShip();
                var list = new List<VoxelBox>(VoxelBoxSet.BuildLayered(g).Boxes);
                int baseline = list.Count;
                int rebuilds = 0;
                var sw = new Stopwatch();
                double total = 0, max = 0;
                var samples = new List<double>();

                foreach (var e in edits)
                {
                    sw.Restart();
                    g.SetCell(e.x, e.y, e.z, e.solid);

                    if (!e.solid)
                    {
                        int idx = list.FindIndex(b => Contains(b, e.x, e.y, e.z));
                        if (idx >= 0) SplitBox(list, idx, e.x, e.y, e.z);
                    }
                    else
                    {
                        list.Add(new VoxelBox { X = e.x, Y = e.y, Z = e.z, SX = 1, SY = 1, SZ = 1 });
                    }

                    LocalMerge(list, e.x, e.y, e.z);

                    if (list.Count > baseline * 1.2)
                    {
                        list = new List<VoxelBox>(VoxelBoxSet.BuildLayered(g).Boxes);
                        baseline = list.Count;
                        rebuilds++;
                    }

                    sw.Stop();
                    double us = sw.Elapsed.TotalMilliseconds * 1000.0;
                    total += us; max = Math.Max(max, us); samples.Add(us);
                }
                samples.Sort();
                var fresh = VoxelBoxSet.BuildLayered(g);
                lines.Add($"E 切/合+阈值：平均 {total / edits.Count,7:F1} µs  p95 {samples[(int)(samples.Count * 0.95)],7:F1}  max {max,8:F1}  末态 {list.Count} 盒（全量 {fresh.Count}） 触发重建 {rebuilds} 次");
            }

            _out.WriteLine(string.Join("\n", lines));
            Assert.True(true);
        }
    }
}
