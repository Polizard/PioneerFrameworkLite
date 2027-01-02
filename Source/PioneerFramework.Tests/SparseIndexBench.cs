using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 稀疏桶索引台架 v2（2026-11-28）：给"公里级稀疏空间站"的宽相选型。
    ///
    /// 修正 v1 的两个问题：
    ///   · 查询计时只算**候选生成**（v1 把暴力真值算进去了，ms 级全是 oracle 成本）；
    ///   · 配对改成**逐瓦片**（A 瓦片世界范围 → B 局部格范围 → 该格零件两两配对），
    ///     不是"整船 AABB 笛卡尔积"（v1 假阳性 84×）。
    ///
    /// 被测结构（船体系，旋转只用于生成 AABB）：
    ///   · 圆筒壳：r=500 m、长 1000 m、2000 块 40×6×40 m 板
    ///   · 桁架：1000×400×400 m，2000 根 20×2×2 m 梁
    ///   · 密集舱：40 m 立方里 300 件 2 m 件
    ///
    /// 判据：**漏报必须 0**；另外报候选对数、真对数、假阳性、瓦片/条目/内存、构建与查询 µs。
    /// </summary>
    public class SparseIndexBench
    {
        private readonly ITestOutputHelper _out;
        public SparseIndexBench(ITestOutputHelper output) => _out = output;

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
            int perRing = n / 4;
            for (int ring = 0; ring < 4; ring++)
            {
                double z = -length / 2 + (ring + 0.5) * (length / 4);
                for (int i = 0; i < perRing; i++)
                {
                    double ang = 2.0 * Math.PI * i / perRing;
                    var pos = new DVector3(Math.Cos(ang) * radius, Math.Sin(ang) * radius, z);
                    parts.Add(Plate(parts.Count + 1, pos,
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
            {
                double x = (rnd.NextDouble() - 0.5) * len;
                double y = (rnd.NextDouble() - 0.5) * width;
                double z = (rnd.NextDouble() - 0.5) * width;
                parts.Add(Plate(i + 1, new DVector3(x, y, z),
                    DQuaternion.AngleAxis(rnd.NextDouble() * Math.PI, new DVector3(0, 0, 1)), 20.0, 2.0, 2.0));
            }
            return parts;
        }

        private static List<SpacePart> DenseCluster(int n, double size)
        {
            var parts = new List<SpacePart>(n);
            var rnd = new Random(11);
            for (int i = 0; i < n; i++)
            {
                var pos = new DVector3((rnd.NextDouble() - 0.5) * size,
                                       (rnd.NextDouble() - 0.5) * size,
                                       (rnd.NextDouble() - 0.5) * size);
                parts.Add(Plate(i + 1, pos, DQuaternion.identity, 2.0, 2.0, 2.0));
            }
            return parts;
        }

        private sealed class SparseIndex
        {
            public readonly Dictionary<long, List<int>> Tiles = new();
            public int Entries;
            public double Cell;

            public static long Key(int x, int y, int z)
                => ((long)(x + 8192) << 42) | ((long)(y + 8192) << 21) | (long)(z + 8192);
        }

        private static SparseIndex BuildIndex(List<SpacePart> parts, double cell)
        {
            var idx = new SparseIndex { Cell = cell };
            for (int i = 0; i < parts.Count; i++)
            {
                VoxelShipSource.PartAabbLocal(parts[i], out var lo, out var hi);
                int x0 = (int)Math.Floor(lo.x / cell), x1 = (int)Math.Floor(hi.x / cell);
                int y0 = (int)Math.Floor(lo.y / cell), y1 = (int)Math.Floor(hi.y / cell);
                int z0 = (int)Math.Floor(lo.z / cell), z1 = (int)Math.Floor(hi.z / cell);
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                        for (int z = z0; z <= z1; z++)
                        {
                            long k = SparseIndex.Key(x, y, z);
                            if (!idx.Tiles.TryGetValue(k, out var list))
                            {
                                list = new List<int>(2);
                                idx.Tiles[k] = list;
                            }
                            list.Add(i);
                            idx.Entries++;
                        }
            }
            return idx;
        }

        private static void AabbLocal(List<SpacePart> parts, int i, out DVector3 lo, out DVector3 hi)
            => VoxelShipSource.PartAabbLocal(parts[i], out lo, out hi);

        private static bool Overlap(DVector3 aLo, DVector3 aHi, DVector3 bLo, DVector3 bHi)
            => aLo.x < bHi.x && bLo.x < aHi.x
            && aLo.y < bHi.y && bLo.y < aHi.y
            && aLo.z < bHi.z && bLo.z < aHi.z;

        private static void OccupiedAabb(List<SpacePart> parts, DVector3 pos, out DVector3 lo, out DVector3 hi)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue;
            double x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            for (int i = 0; i < parts.Count; i++)
            {
                AabbLocal(parts, i, out var l, out var h);
                double wx0 = l.x + pos.x, wy0 = l.y + pos.y, wz0 = l.z + pos.z;
                double wx1 = h.x + pos.x, wy1 = h.y + pos.y, wz1 = h.z + pos.z;
                if (wx0 < x0) x0 = wx0; if (wy0 < y0) y0 = wy0; if (wz0 < z0) z0 = wz0;
                if (wx1 > x1) x1 = wx1; if (wy1 > y1) y1 = wy1; if (wz1 > z1) z1 = wz1;
            }
            lo = new DVector3(x0, y0, z0);
            hi = new DVector3(x1, y1, z1);
        }

        /// <summary>逐瓦片候选生成：返回 (a&lt;&lt;32|b) 集合。</summary>
        private static HashSet<long> Query(SparseIndex ia, List<SpacePart> a, DVector3 posA,
                                           SparseIndex ib, List<SpacePart> b, DVector3 posB)
        {
            bool aDrives = ia.Tiles.Count <= ib.Tiles.Count;
            var driver = aDrives ? ia : ib;
            var other = aDrives ? ib : ia;
            DVector3 driverPos = aDrives ? posA : posB;
            DVector3 otherPos = aDrives ? posB : posA;
            OccupiedAabb(aDrives ? b : a, otherPos, out var otherLo, out var otherHi);

            double c = driver.Cell;
            var pairs = new HashSet<long>();

            foreach (var kv in driver.Tiles)
            {
                int x = (int)(kv.Key >> 42) - 8192;
                int y = (int)((kv.Key >> 21) & 0x1FFFFF) - 8192;
                int z = (int)(kv.Key & 0x1FFFFF) - 8192;

                double wx0 = x * c + driverPos.x, wx1 = wx0 + c;
                double wy0 = y * c + driverPos.y, wy1 = wy0 + c;
                double wz0 = z * c + driverPos.z, wz1 = wz0 + c;
                if (wx1 <= otherLo.x || wx0 >= otherHi.x) continue;
                if (wy1 <= otherLo.y || wy0 >= otherHi.y) continue;
                if (wz1 <= otherLo.z || wz0 >= otherHi.z) continue;

                int bx0 = (int)Math.Floor((wx0 - otherPos.x) / c), bx1 = (int)Math.Floor((wx1 - otherPos.x) / c);
                int by0 = (int)Math.Floor((wy0 - otherPos.y) / c), by1 = (int)Math.Floor((wy1 - otherPos.y) / c);
                int bz0 = (int)Math.Floor((wz0 - otherPos.z) / c), bz1 = (int)Math.Floor((wz1 - otherPos.z) / c);

                for (int bx = bx0; bx <= bx1; bx++)
                    for (int by = by0; by <= by1; by++)
                        for (int bz = bz0; bz <= bz1; bz++)
                        {
                            if (!other.Tiles.TryGetValue(SparseIndex.Key(bx, by, bz), out var otherList)) continue;
                            var driverList = kv.Value;
                            if (aDrives)
                            {
                                for (int i = 0; i < driverList.Count; i++)
                                    for (int j = 0; j < otherList.Count; j++)
                                        pairs.Add(((long)driverList[i] << 32) | (uint)otherList[j]);
                            }
                            else
                            {
                                for (int i = 0; i < otherList.Count; i++)
                                    for (int j = 0; j < driverList.Count; j++)
                                        pairs.Add(((long)otherList[i] << 32) | (uint)driverList[j]);
                            }
                        }
            }
            return pairs;
        }

        /// <summary>暴力真值（不计时）：AABB 相交的 (i,j)。</summary>
        private static List<long> Truth(List<SpacePart> a, DVector3 posA, List<SpacePart> b, DVector3 posB)
        {
            var truth = new List<long>();
            for (int i = 0; i < a.Count; i++)
            {
                AabbLocal(a, i, out var alo, out var ahi);
                alo += posA; ahi += posA;
                for (int j = 0; j < b.Count; j++)
                {
                    AabbLocal(b, j, out var blo, out var bhi);
                    blo += posB; bhi += posB;
                    if (Overlap(alo, ahi, blo, bhi)) truth.Add(((long)i << 32) | (uint)j);
                }
            }
            return truth;
        }

        private void Run(string name, List<SpacePart> a, List<SpacePart> b, DVector3 offGrazing, DVector3 offFull)
        {
            foreach (double cell in new[] { 8.0, 16.0, 32.0 })
            {
                var sb = Stopwatch.StartNew();
                var ia = BuildIndex(a, cell);
                var ib = BuildIndex(b, cell);
                sb.Stop();

                // 预热 2 次 + 5 次取最小（单次计时含 JIT/哈希扩容，不可信）
                for (int w = 0; w < 2; w++) { Query(ia, a, DVector3.zero, ib, b, offGrazing); Query(ia, a, DVector3.zero, ib, b, offFull); }
                double bestG = double.MaxValue, bestF = double.MaxValue;
                HashSet<long> setG = null!, setF = null!;
                for (int r = 0; r < 5; r++)
                {
                    var g = Stopwatch.StartNew();
                    var sg = Query(ia, a, DVector3.zero, ib, b, offGrazing);
                    g.Stop();
                    if (g.Elapsed.TotalMilliseconds * 1000 < bestG) { bestG = g.Elapsed.TotalMilliseconds * 1000; setG = sg; }

                    var f = Stopwatch.StartNew();
                    var sf = Query(ia, a, DVector3.zero, ib, b, offFull);
                    f.Stop();
                    if (f.Elapsed.TotalMilliseconds * 1000 < bestF) { bestF = f.Elapsed.TotalMilliseconds * 1000; setF = sf; }
                }
                int candG = setG.Count, candF = setF.Count;

                var truthG = Truth(a, DVector3.zero, b, offGrazing);
                var truthF = Truth(a, DVector3.zero, b, offFull);
                int fnG = 0, fnF = 0;
                for (int k = 0; k < truthG.Count; k++) if (!setG.Contains(truthG[k])) fnG++;
                for (int k = 0; k < truthF.Count; k++) if (!setF.Contains(truthF[k])) fnF++;

                double memKB = (ia.Tiles.Count + ib.Tiles.Count) * 64.0 / 1024.0
                             + (ia.Entries + ib.Entries) * 4.0 / 1024.0;

                _out.WriteLine($"[稀疏索引·{name}·{cell:F0}m] 件 {a.Count}+{b.Count}｜瓦片 {ia.Tiles.Count}+{ib.Tiles.Count}" +
                               $"｜条目 {ia.Entries}+{ib.Entries}｜估内存 {memKB:F0} KB｜构建 {sb.Elapsed.TotalMilliseconds * 1000:F0} µs");
                _out.WriteLine($"[稀疏索引·{name}·{cell:F0}m] 擦边：候选 {candG}｜真 {truthG.Count}｜假阳 {candG - truthG.Count + fnG}" +
                               $"｜**漏报 {fnG}**｜查询 {bestG:F0} µs" +
                               $"｜全重叠：候选 {candF}｜真 {truthF.Count}｜假阳 {candF - truthF.Count + fnF}｜**漏报 {fnF}**｜查询 {bestF:F0} µs");
            }
        }

        [Fact]
        public void SparseBuckets_OnBigStructures()
        {
            var cylinder = CylinderShell(2000, 500.0, 1000.0);
            var truss = Truss(2000, 1000.0, 400.0);
            var dense = DenseCluster(300, 40.0);

            Run("圆筒壳", cylinder, cylinder, new DVector3(2 * 500.0 - 20.0, 0, 0), new DVector3(5, 3, 0));
            Run("桁架", truss, truss, new DVector3(1000.0 - 20.0, 0, 0), new DVector3(5, 3, 0));
            Run("密集舱", dense, dense, new DVector3(40.0 - 20.0, 0, 0), new DVector3(5, 3, 0));
        }
    }
}
