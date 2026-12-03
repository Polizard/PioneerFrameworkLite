using System;
using System.Collections.Generic;

namespace PioneerFramework
{
    /// <summary>体素块合并出来的轴对齐盒（单位：格；盒子占据 [X,X+SX) × [Y,Y+SY) × [Z,Z+SZ)）。</summary>
    public struct VoxelBox
    {
        public int X, Y, Z, SX, SY, SZ;

        public double MinX => X;
        public double MinY => Y;
        public double MinZ => Z;
        public double MaxX => X + SX;
        public double MaxY => Y + SY;
        public double MaxZ => Z + SZ;
        public double Cx => X + SX * 0.5;
        public double Cy => Y + SY * 0.5;
        public double Cz => Z + SZ * 0.5;
        public double Hx => SX * 0.5;
        public double Hy => SY * 0.5;
        public double Hz => SZ * 0.5;
        public int CellCount => SX * SY * SZ;
    }

    /// <summary>
    /// 把 1 m 体素网格**贪心合并**成轴对齐盒（精确覆盖：盒子并集 == 实心格集合）。
    ///
    /// 顺序：先沿 x 拉满连续格 → 再沿 y 把整排拉满 → 再沿 z 把整片拉满。
    /// 一整块地板/屋顶/直墙都会塌缩成 1 个盒子，整船通常从十万级格子降到几百个盒子。
    /// </summary>
    public sealed class VoxelBoxSet
    {
        public VoxelBox[] Boxes = Array.Empty<VoxelBox>();
        public int Count => Boxes.Length;

        /// <summary>质量基准：上次全量重建的盒数。增量修复超过它的 <see cref="ThresholdFactor"/> 倍就重建。</summary>
        public int Baseline;

        /// <summary>质量闸门倍数：越小盒数越接近最优、全量重建越频繁。默认 2.0（实测偏差仍 ~0.2%）。</summary>
        public static double ThresholdFactor = 2.0;

        /// <summary>逐层分解是否两种扫描序都跑（实测单序盒数几乎相同，关掉省一半构建时间）。默认关。</summary>
        public static bool DualOrder = false;

        // ── 空间索引（本地坐标系，随盒集缓存；盒集建好后不可变）──
        internal const double IndexCell = 8.0;
        internal const double LargeSpan = 32.0;      // 任一轴超过此长度 ⇒ 进大盒表
        internal int Ix, Iy, Iz;
        internal int[] CellStart = Array.Empty<int>();
        internal int[] CellItems = Array.Empty<int>();
        internal int[] LargeBoxes = Array.Empty<int>();
        internal bool Indexed;
        private double _minX, _minY, _minZ;

        /// <summary>构建（或复用）空间索引。</summary>
        public void EnsureIndex()
        {
            if (Indexed) return;
            Indexed = true;
            int n = Boxes.Length;
            if (n == 0) return;

            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                var b = Boxes[i];
                if (b.MinX < minX) minX = b.MinX;
                if (b.MinY < minY) minY = b.MinY;
                if (b.MinZ < minZ) minZ = b.MinZ;
                if (b.MaxX > maxX) maxX = b.MaxX;
                if (b.MaxY > maxY) maxY = b.MaxY;
                if (b.MaxZ > maxZ) maxZ = b.MaxZ;
            }
            _minX = minX; _minY = minY; _minZ = minZ;

            Ix = Math.Max(1, (int)((maxX - minX) / IndexCell) + 1);
            Iy = Math.Max(1, (int)((maxY - minY) / IndexCell) + 1);
            Iz = Math.Max(1, (int)((maxZ - minZ) / IndexCell) + 1);

            var large = new System.Collections.Generic.List<int>();
            CellStart = new int[Ix * Iy * Iz + 1];

            // 先数每格盒数
            for (int i = 0; i < n; i++)
            {
                var b = Boxes[i];
                if (b.SX > LargeSpan || b.SY > LargeSpan || b.SZ > LargeSpan) { large.Add(i); continue; }
                GetRange(b, out int cx0, out int cx1, out int cy0, out int cy1, out int cz0, out int cz1);
                for (int z = cz0; z <= cz1; z++)
                    for (int y = cy0; y <= cy1; y++)
                        for (int x = cx0; x <= cx1; x++)
                            CellStart[CellIndex(x, y, z) + 1]++;
            }
            for (int i = 0; i < CellStart.Length - 1; i++) CellStart[i + 1] += CellStart[i];

            CellItems = new int[CellStart[CellStart.Length - 1]];
            var cursor = new int[CellStart.Length];
            Array.Copy(CellStart, cursor, CellStart.Length);

            for (int i = 0; i < n; i++)
            {
                var b = Boxes[i];
                if (b.SX > LargeSpan || b.SY > LargeSpan || b.SZ > LargeSpan) continue;
                GetRange(b, out int cx0, out int cx1, out int cy0, out int cy1, out int cz0, out int cz1);
                for (int z = cz0; z <= cz1; z++)
                    for (int y = cy0; y <= cy1; y++)
                        for (int x = cx0; x <= cx1; x++)
                            CellItems[cursor[CellIndex(x, y, z)]++] = i;
            }

            LargeBoxes = large.ToArray();
        }

        internal int CellIndex(int x, int y, int z) => (z * Iy + y) * Ix + x;

        /// <summary>把盒的本地范围换成格范围（含端点）。</summary>
        internal void GetRange(VoxelBox b, out int cx0, out int cx1, out int cy0, out int cy1, out int cz0, out int cz1)
        {
            cx0 = Clamp((int)Math.Floor((b.MinX - _minX) / IndexCell), Ix);
            cx1 = Clamp((int)Math.Floor((b.MaxX - _minX) / IndexCell), Ix);
            cy0 = Clamp((int)Math.Floor((b.MinY - _minY) / IndexCell), Iy);
            cy1 = Clamp((int)Math.Floor((b.MaxY - _minY) / IndexCell), Iy);
            cz0 = Clamp((int)Math.Floor((b.MinZ - _minZ) / IndexCell), Iz);
            cz1 = Clamp((int)Math.Floor((b.MaxZ - _minZ) / IndexCell), Iz);
        }

        /// <summary>按世界坐标（本地系）范围求格范围。</summary>
        internal void GetRange(double minX, double minY, double minZ, double maxX, double maxY, double maxZ,
                               out int cx0, out int cx1, out int cy0, out int cy1, out int cz0, out int cz1)
        {
            cx0 = Clamp((int)Math.Floor((minX - _minX) / IndexCell), Ix);
            cx1 = Clamp((int)Math.Floor((maxX - _minX) / IndexCell), Ix);
            cy0 = Clamp((int)Math.Floor((minY - _minY) / IndexCell), Iy);
            cy1 = Clamp((int)Math.Floor((maxY - _minY) / IndexCell), Iy);
            cz0 = Clamp((int)Math.Floor((minZ - _minZ) / IndexCell), Iz);
            cz1 = Clamp((int)Math.Floor((maxZ - _minZ) / IndexCell), Iz);
        }

        private static int Clamp(int v, int n) => v < 0 ? 0 : (v >= n ? n - 1 : v);

        /// <summary>
        /// 取网格对应的盒集：命中缓存直接返回，否则重算并挂回网格。
        /// 网格任何一格变化都会让 <see cref="VoxelGrid.Version"/> +1，从而自动失效。
        /// </summary>
        public static VoxelBoxSet Of(VoxelGrid g)
        {
            if (g == null) return new VoxelBoxSet();
            if (g.CachedBoxes != null && g.CachedBoxVersion == g.Version) return g.CachedBoxes;

            var set = ApplyDirty(g);
            return set;
        }

        /// <summary>
        /// 把一个物理步内攒下的脏格一次性修进缓存盒集。
        ///
        /// 逐格 **切/合**（O(1)，与盒大小无关）：
        ///   置空 → 把所在盒按坐标切成 ≤6 块
        ///   置实 → 加 1×1×1，再与邻域盒尝试合并
        /// 质量闸门：盒数 &gt; 基准 × 1.2 就退回**逐层全量重建**，基准随之更新。
        /// </summary>
        public static VoxelBoxSet ApplyDirty(VoxelGrid g)
        {
            if (g == null) return new VoxelBoxSet();

            if (g.CachedBoxes == null)
            {
                var fresh = BuildLayered(g);
                fresh.Baseline = fresh.Count;
                g.CachedBoxes = fresh;
                g.CachedBoxVersion = g.Version;
                g.ConsumeDirty();
                return fresh;
            }

            var dirty = g.DirtyCells;
            if (dirty.Length == 0) return g.CachedBoxes;

            int nx = g.Nx, ny = g.Ny;
            var list = new List<VoxelBox>(g.CachedBoxes.Boxes);

            for (int k = 0; k < dirty.Length; k++)
            {
                int idx = dirty[k];
                int z = idx / (nx * ny), r = idx % (nx * ny), y = r / nx, x = r % nx;
                if (g.IsSolid(x, y, z)) AddCell(list, x, y, z);
                else RemoveCell(list, x, y, z);
            }

            VoxelBoxSet result;
            int baseline = g.CachedBoxes.Baseline > 0 ? g.CachedBoxes.Baseline : g.CachedBoxes.Count;
            if (list.Count > baseline * ThresholdFactor)
            {
                result = BuildLayered(g);
                result.Baseline = result.Count;
            }
            else
            {
                list.Sort(CompareBox);
                result = new VoxelBoxSet { Boxes = list.ToArray(), Baseline = baseline };
            }

            g.CachedBoxes = result;
            g.CachedBoxVersion = g.Version;
            g.ConsumeDirty();
            return result;
        }

        /// <summary>加一格：1×1×1，然后与邻域盒尝试合并。</summary>
        private static void AddCell(List<VoxelBox> list, int x, int y, int z)
        {
            for (int i = 0; i < list.Count; i++)
                if (Contains(list[i], x, y, z)) return;     // 已覆盖（幂等）

            list.Add(new VoxelBox { X = x, Y = y, Z = z, SX = 1, SY = 1, SZ = 1 });
            LocalMerge(list, x, y, z);
        }

        /// <summary>删一格：把所在盒按坐标切成 ≤6 块，然后局部合并。</summary>
        private static void RemoveCell(List<VoxelBox> list, int x, int y, int z)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (!Contains(list[i], x, y, z)) continue;
                SplitBox(list, i, x, y, z);
                LocalMerge(list, x, y, z);
                return;
            }
        }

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
                        if (TryMerge(list[near[a]], list[near[b]], out var m))
                        {
                            list[near[a]] = m;
                            list.RemoveAt(near[b]);
                            changed = true;
                            break;
                        }
            }
        }

        private static bool Intersects(in VoxelBox b, int x0, int y0, int z0, int x1, int y1, int z1)
            => b.X < x1 && x0 < b.X + b.SX && b.Y < y1 && y0 < b.Y + b.SY && b.Z < z1 && z0 < b.Z + b.SZ;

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

        /// <summary>Nz &gt; 63 时的退化实现（逐矩形 z 列表），保证不会因位移溢出而出错。</summary>
        private static VoxelBoxSet BuildLayeredByList(VoxelGrid g)
        {
            var byRect = new Dictionary<(int x, int y, int sx, int sy), List<int>>();
            for (int z = 0; z < g.Nz; z++)
            {
                var best = Layer2D(g, z, true);
                if (DualOrder)
                {
                    var b = Layer2D(g, z, false);
                    if (b.Count < best.Count) best = b;
                }
                for (int i = 0; i < best.Count; i++)
                {
                    var r = best[i];
                    if (!byRect.TryGetValue(r, out var zs)) { zs = new List<int>(); byRect[r] = zs; }
                    zs.Add(z);
                }
            }

            var boxes = new List<VoxelBox>(byRect.Count);
            foreach (var kv in byRect)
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
            boxes.Sort(CompareBox);
            return new VoxelBoxSet { Boxes = boxes.ToArray() };
        }

        /// <summary>
        /// 逐层 2D 分解（每层取两种扫描序里较优的）+ 同尺寸矩形跨层合并。
        /// 竖墙会自动合成一个大盒（层截面相同 ⇒ 矩形相同 ⇒ 合并）。
        /// </summary>
        public static VoxelBoxSet BuildLayered(VoxelGrid g)
        {
            if (g == null) return new VoxelBoxSet();

            // Nz ≤ 64 可用 z 位掩码（零分配）；超过就退回逐矩形列表
            if (g.Nz > 63) return BuildLayeredByList(g);

            var byRect = new Dictionary<(int x, int y, int sx, int sy), long>();   // rect → z 位掩码
            for (int z = 0; z < g.Nz; z++)
            {
                var a = Layer2D(g, z, true);
                var best = a;
                if (DualOrder)
                {
                    var b = Layer2D(g, z, false);   // 另一块缓冲
                    if (b.Count < a.Count) best = b;
                }
                for (int i = 0; i < best.Count; i++)
                {
                    var r = best[i];
                    byRect.TryGetValue(r, out long mask);
                    byRect[r] = mask | (1L << z);
                }
            }

            var boxes = new List<VoxelBox>(byRect.Count);
            foreach (var kv in byRect)
            {
                // 用 z 位掩码求连续段（避免每矩形一个 List）
                long mask = kv.Value;
                int z = 0;
                while (z < g.Nz)
                {
                    if ((mask & (1L << z)) == 0) { z++; continue; }
                    int start = z;
                    while (z + 1 < g.Nz && (mask & (1L << (z + 1))) != 0) z++;
                    boxes.Add(new VoxelBox { X = kv.Key.x, Y = kv.Key.y, Z = start, SX = kv.Key.sx, SY = kv.Key.sy, SZ = z - start + 1 });
                    z++;
                }
            }

            // 输出顺序由坐标唯一决定（字典迭代顺序是实现细节，不能依赖）
            boxes.Sort(CompareBox);
            return new VoxelBoxSet { Boxes = boxes.ToArray() };
        }

        /// <summary>盒的规范排序：Z → X → Y → 尺寸。用于确定性。</summary>
        public static int CompareBox(VoxelBox a, VoxelBox b)
        {
            int c = a.Z.CompareTo(b.Z); if (c != 0) return c;
            c = a.X.CompareTo(b.X); if (c != 0) return c;
            c = a.Y.CompareTo(b.Y); if (c != 0) return c;
            c = a.SX.CompareTo(b.SX); if (c != 0) return c;
            c = a.SY.CompareTo(b.SY); if (c != 0) return c;
            return a.SZ.CompareTo(b.SZ);
        }

        // Layer2D 的复用缓冲（避免每次重建分配 62 KB × 层数 × 2）
        private static bool[] _layerUsed = new bool[1 << 12];
        private static List<(int x, int y, int sx, int sy)> _layerBufA = new List<(int, int, int, int)>(256);
        private static List<(int x, int y, int sx, int sy)> _layerBufB = new List<(int, int, int, int)>(256);

        private static List<(int x, int y, int sx, int sy)> Layer2D(VoxelGrid g, int z, bool xFirst)
        {
            int nx = g.Nx, ny = g.Ny;
            int need = nx * ny;
            if (_layerUsed.Length < need) _layerUsed = new bool[need];
            else Array.Clear(_layerUsed, 0, need);

            var list = xFirst ? _layerBufA : _layerBufB;
            list.Clear();
            var used = _layerUsed;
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

        public static VoxelBoxSet Build(VoxelGrid g)        {
            if (g == null) return new VoxelBoxSet();
            int nx = g.Nx, ny = g.Ny, nz = g.Nz;
            int total = nx * ny * nz;
            var used = new bool[total];
            var list = new System.Collections.Generic.List<VoxelBox>(1024);

            for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        int i0 = (z * ny + y) * nx + x;
                        if (used[i0] || !g.IsSolid(x, y, z)) continue;

                        // 1) 沿 x 拉
                        int sx = 0;
                        while (x + sx < nx && g.IsSolid(x + sx, y, z) && !used[(z * ny + y) * nx + x + sx]) sx++;

                        // 2) 沿 y 拉（整排都要可用）
                        int sy = 1;
                        while (y + sy < ny && RowUsable(g, used, x, y + sy, z, sx)) sy++;

                        // 3) 沿 z 拉（整片都要可用）
                        int sz = 1;
                        while (z + sz < nz && SlabUsable(g, used, x, y, z + sz, sx, sy)) sz++;

                        for (int dz = 0; dz < sz; dz++)
                            for (int dy = 0; dy < sy; dy++)
                                for (int dx = 0; dx < sx; dx++)
                                    used[((z + dz) * ny + (y + dy)) * nx + (x + dx)] = true;

                        list.Add(new VoxelBox { X = x, Y = y, Z = z, SX = sx, SY = sy, SZ = sz });
                    }

            return new VoxelBoxSet { Boxes = list.ToArray() };
        }

        private static bool RowUsable(VoxelGrid g, bool[] used, int x, int y, int z, int sx)
        {
            for (int dx = 0; dx < sx; dx++)
            {
                if (!g.IsSolid(x + dx, y, z)) return false;
                if (used[(z * g.Ny + y) * g.Nx + x + dx]) return false;
            }
            return true;
        }

        private static bool SlabUsable(VoxelGrid g, bool[] used, int x, int y, int z, int sx, int sy)
        {
            for (int dy = 0; dy < sy; dy++)
                if (!RowUsable(g, used, x, y + dy, z, sx)) return false;
            return true;
        }
    }
}
