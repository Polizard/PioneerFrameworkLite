using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// C 升级版台架（2026-12-24，仅测试，不改后端）：
    ///   - 不再走 `VoxelGrid.Surface` 的 tile 索引（原版 EnsureIndex 全格扫 + 大量分配）；
    ///   - 部件重建：自建位图占用 + 扫描实心格直接累 24 桶（整数面积/半米矩）+ 表行烘焙；
    ///   - 地图改格：增量 24 桶（只更新变化格 6 个面的暴露状态）+ 只重烘表行；
    ///   - 自适应格距 1 m / 2 m / 4 m 对照；
    ///   - 正确性：增量桶 == 全量重建桶（整数逐位）。
    /// 仅相对读数，不设跨机硬阈值。
    /// </summary>
    public class AeroAggregationOptimizedBenchTests
    {
        private readonly ITestOutputHelper _output;
        private static double sink;
        private const double Cd = 0.35;

        public AeroAggregationOptimizedBenchTests(ITestOutputHelper output) => _output = output;

        private readonly struct PartBox
        {
            public readonly DVector3 Center;
            public readonly DVector3 Size;
            public readonly bool Body;
            public PartBox(DVector3 center, DVector3 size, bool body)
            { Center = center; Size = size; Body = body; }
        }

        private static (double bestUs, long bytes) Measure(Action one, int warmup, int iters, int reps)
        {
            for (int i = 0; i < warmup; i++) one();
            double best = double.MaxValue;
            long minBytes = long.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < iters; i++) one();
                long t1 = Stopwatch.GetTimestamp();
                long a1 = GC.GetAllocatedBytesForCurrentThread();
                double us = (t1 - t0) * 1e6 / Stopwatch.Frequency / iters;
                if (us < best) best = us;
                long bytes = (a1 - a0) / iters;
                if (bytes < minBytes) minBytes = bytes;
            }
            return (best, minBytes);
        }

        private static readonly int[] DirX = { 1, -1, 0, 0, 0, 0 };
        private static readonly int[] DirY = { 0, 0, 1, -1, 0, 0 };
        private static readonly int[] DirZ = { 0, 0, 0, 0, 1, -1 };
        private static readonly int[] Opp = { 1, 0, 3, 2, 5, 4 };
        private static readonly DVector3[] FaceNormals =
        {
            new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1),
        };

        private sealed class IntBuckets
        {
            public readonly int[] Area = new int[24];
            public readonly long[] Hx = new long[24];
            public readonly long[] Hy = new long[24];
            public readonly long[] Hz = new long[24];

            public void CopyFrom(IntBuckets o)
            {
                Array.Copy(o.Area, Area, 24);
                Array.Copy(o.Hx, Hx, 24);
                Array.Copy(o.Hy, Hy, 24);
                Array.Copy(o.Hz, Hz, 24);
            }
        }

        private static void AddFace(IntBuckets b, int tagIndex, int normal, long hx, long hy, long hz, int delta)
        {
            int bi = tagIndex * 6 + normal;
            b.Area[bi] += delta;
            b.Hx[bi] += delta * hx;
            b.Hy[bi] += delta * hy;
            b.Hz[bi] += delta * hz;
        }

        private static void FaceCenterHalf(int x, int y, int z, int dir,
            out long hx, out long hy, out long hz)
        {
            switch (dir)
            {
                case 0: hx = 2L * x + 2; hy = 2L * y + 1; hz = 2L * z + 1; break; // +X 面
                case 1: hx = 2L * x; hy = 2L * y + 1; hz = 2L * z + 1; break;     // -X 面
                case 2: hx = 2L * x + 1; hy = 2L * y + 2; hz = 2L * z + 1; break; // +Y 面
                case 3: hx = 2L * x + 1; hy = 2L * y; hz = 2L * z + 1; break;     // -Y 面
                case 4: hx = 2L * x + 1; hy = 2L * y + 1; hz = 2L * z + 2; break; // +Z 面
                default: hx = 2L * x + 1; hy = 2L * y + 1; hz = 2L * z; break;    // -Z 面
            }
        }

        // ── 部件重建：位图占用 + 直接扫描暴露面（不走 VoxelGrid/Surface） ──────

        private static bool Bit(ulong[] bits, int nx, int ny, int nz, int x, int y, int z)
        {
            if ((uint)x >= (uint)nx || (uint)y >= (uint)ny || (uint)z >= (uint)nz) return false;
            int idx = (z * ny + y) * nx + x;
            return ((bits[idx >> 6] >> (idx & 63)) & 1UL) != 0;
        }

        private static void SetBit(ulong[] bits, int nx, int ny, int x, int y, int z)
        {
            int idx = (z * ny + y) * nx + x;
            bits[idx >> 6] |= 1UL << (idx & 63);
        }

        private static bool BodyVoxelFast(PartBox[] parts, double cellSize,
            out ulong[] bits, out int nx, out int ny, out int nz, out DVector3 origin)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            bool any = false;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].Body) continue;
                var c = parts[i].Center; var h = parts[i].Size * 0.5;
                minX = Math.Min(minX, c.x - h.x); maxX = Math.Max(maxX, c.x + h.x);
                minY = Math.Min(minY, c.y - h.y); maxY = Math.Max(maxY, c.y + h.y);
                minZ = Math.Min(minZ, c.z - h.z); maxZ = Math.Max(maxZ, c.z + h.z);
                any = true;
            }
            bits = Array.Empty<ulong>(); nx = ny = nz = 0; origin = DVector3.zero;
            if (!any) return false;
            int x0 = (int)Math.Floor(minX / cellSize);
            int y0 = (int)Math.Floor(minY / cellSize);
            int z0 = (int)Math.Floor(minZ / cellSize);
            nx = Math.Max(1, (int)Math.Ceiling(maxX / cellSize) - x0);
            ny = Math.Max(1, (int)Math.Ceiling(maxY / cellSize) - y0);
            nz = Math.Max(1, (int)Math.Ceiling(maxZ / cellSize) - z0);
            origin = new DVector3(x0 * cellSize, y0 * cellSize, z0 * cellSize);
            bits = new ulong[(nx * ny * nz + 63) / 64];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].Body) continue;
                var c = parts[i].Center; var h = parts[i].Size * 0.5;
                int i0 = Math.Max(0, (int)Math.Floor((c.x - h.x) / cellSize) - x0);
                int i1 = Math.Min(nx - 1, (int)Math.Ceiling((c.x + h.x) / cellSize) - x0 - 1);
                int j0 = Math.Max(0, (int)Math.Floor((c.y - h.y) / cellSize) - y0);
                int j1 = Math.Min(ny - 1, (int)Math.Ceiling((c.y + h.y) / cellSize) - y0 - 1);
                int k0 = Math.Max(0, (int)Math.Floor((c.z - h.z) / cellSize) - z0);
                int k1 = Math.Min(nz - 1, (int)Math.Ceiling((c.z + h.z) / cellSize) - z0 - 1);
                for (int k = k0; k <= k1; k++)
                    for (int j = j0; j <= j1; j++)
                        for (int ii = i0; ii <= i1; ii++)
                            SetBit(bits, nx, ny, ii, j, k);
            }
            return true;
        }

        private static void ExtractPartBuckets(ulong[] bits, int nx, int ny, int nz, IntBuckets b)
        {
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                if (!Bit(bits, nx, ny, nz, x, y, z)) continue;
                for (int d = 0; d < 6; d++)
                {
                    int nxx = x + DirX[d], nyy = y + DirY[d], nzz = z + DirZ[d];
                    if (Bit(bits, nx, ny, nz, nxx, nyy, nzz)) continue;
                    FaceCenterHalf(x, y, z, d, out long hx, out long hy, out long hz);
                    AddFace(b, 0, d, hx, hy, hz, +1);
                }
            }
        }

        private static double BakeIntBuckets(in IntBuckets b, double cellSize, in DVector3 origin)
        {
            // 与生产表同尺寸的基表（5 纵向 13×8 + 5 侧向 7×8；升力/侧力填 0）。
            int lenA = GroupAeroTable.AlphaCount * GroupAeroTable.MachCount;
            int lenB = GroupAeroTable.BetaCount * GroupAeroTable.MachCount;
            var dragA = new double[lenA];
            var liftA = new double[lenA];
            var mxA = new double[lenA];
            var myA = new double[lenA];
            var mzA = new double[lenA];
            var dragB = new double[lenB];
            var sideB = new double[lenB];
            var mxB = new double[lenB];
            var myB = new double[lenB];
            var mzB = new double[lenB];

            double areaCell = cellSize * cellSize;
            double halfCell = cellSize * 0.5;
            double checksum = 0.0;

            // 预换算 24 桶的米制面积/一阶矩（每桶一次）
            Span<double> areaM = stackalloc double[24];
            Span<double> momX = stackalloc double[24];
            Span<double> momY = stackalloc double[24];
            Span<double> momZ = stackalloc double[24];
            for (int i = 0; i < 24; i++)
            {
                int cnt = b.Area[i];
                if (cnt == 0) continue;
                double a = areaCell * cnt;
                areaM[i] = a;
                momX[i] = areaCell * (origin.x * cnt + halfCell * b.Hx[i]);
                momY[i] = areaCell * (origin.y * cnt + halfCell * b.Hy[i]);
                momZ[i] = areaCell * (origin.z * cnt + halfCell * b.Hz[i]);
            }

            for (int a = 0; a < GroupAeroTable.AlphaCount; a++)
            {
                double ar = GroupAeroTable.AlphaDeg[a] * AeroMath.Deg2Rad;
                DVector3 u = new(0, Math.Sin(ar), Math.Cos(ar));
                for (int m = 0; m < GroupAeroTable.MachCount; m++)
                {
                    double aeff = 0, mx = 0, my = 0, mz = 0;
                    for (int tagI = 0; tagI < 4; tagI++)
                    for (int nI = 0; nI < 6; nI++)
                    {
                        int bi = tagI * 6 + nI;
                        double areaVal = areaM[bi];
                        if (!(areaVal > 0.0)) continue;
                        double proj = DVector3.Dot(u, FaceNormals[nI]);
                        if (!(proj > 0.0)) continue;
                        aeff += proj * areaVal * Cd;
                        DVector3 v = -u * (proj * Cd);
                        double px = momX[bi], py = momY[bi], pz = momZ[bi];
                        mx += py * v.z - pz * v.y;
                        my += pz * v.x - px * v.z;
                        mz += px * v.y - py * v.x;
                    }
                    int k = a * GroupAeroTable.MachCount + m;
                    dragA[k] = aeff; mxA[k] = mx; myA[k] = my; mzA[k] = mz;
                    checksum += aeff + mx + my + mz;
                }
            }
            for (int bb = 0; bb < GroupAeroTable.BetaCount; bb++)
            {
                double br = GroupAeroTable.BetaDeg[bb] * AeroMath.Deg2Rad;
                DVector3 u = new(Math.Sin(br), 0, Math.Cos(br));
                for (int m = 0; m < GroupAeroTable.MachCount; m++)
                {
                    double aeff = 0, mx = 0, my = 0, mz = 0;
                    for (int tagI = 0; tagI < 4; tagI++)
                    for (int nI = 0; nI < 6; nI++)
                    {
                        int bi = tagI * 6 + nI;
                        double areaVal = areaM[bi];
                        if (!(areaVal > 0.0)) continue;
                        double proj = DVector3.Dot(u, FaceNormals[nI]);
                        if (!(proj > 0.0)) continue;
                        aeff += proj * areaVal * Cd;
                        DVector3 v = -u * (proj * Cd);
                        double px = momX[bi], py = momY[bi], pz = momZ[bi];
                        mx += py * v.z - pz * v.y;
                        my += pz * v.x - px * v.z;
                        mz += px * v.y - py * v.x;
                    }
                    int k = bb * GroupAeroTable.MachCount + m;
                    dragB[k] = aeff; mxB[k] = mx; myB[k] = my; mzB[k] = mz;
                    checksum += aeff + mx + my + mz;
                }
            }
            checksum += liftA[0] + sideB[0] + dragA[0] + dragB[0];
            return checksum;
        }

        private static double BuildCFastBody(PartBox[] parts, double cellSize,
            out int cells, out int faces)
        {
            cells = 0; faces = 0;
            if (!BodyVoxelFast(parts, cellSize, out var bits, out int nx, out int ny, out int nz, out var origin))
                return 0.0;
            cells = nx * ny * nz;
            var buckets = new IntBuckets();
            ExtractPartBuckets(bits, nx, ny, nz, buckets);
            for (int i = 0; i < 24; i++) faces += buckets.Area[i];
            return BakeIntBuckets(in buckets, cellSize, in origin);
        }

        // ── 地图（VoxelGrid）：全量扫描（不用 Surface）/ 增量更新 ─────────────

        private static void FullBucketsFromGrid(VoxelGrid grid, IntBuckets b)
        {
            int nx = grid.Nx, ny = grid.Ny, nz = grid.Nz;
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                if (!grid.IsSolid(x, y, z)) continue;
                byte tag = grid.TagAt(x, y, z);
                if (tag == 0) tag = VoxelGrid.TagFloor;
                int tagI = tag - 1;
                for (int d = 0; d < 6; d++)
                {
                    int nxx = x + DirX[d], nyy = y + DirY[d], nzz = z + DirZ[d];
                    if (grid.IsSolid(nxx, nyy, nzz)) continue;
                    FaceCenterHalf(x, y, z, d, out long hx, out long hy, out long hz);
                    AddFace(b, tagI, d, hx, hy, hz, +1);
                }
            }
        }

        private static void ToggleCellIncremental(VoxelGrid grid, IntBuckets b,
            int x, int y, int z, bool newSolid, byte newTag)
        {
            bool oldSolid = grid.IsSolid(x, y, z);
            byte oldTag = grid.TagAt(x, y, z);
            if (oldSolid == newSolid && (!newSolid || oldTag == newTag)) return;
            for (int d = 0; d < 6; d++)
            {
                int nxx = x + DirX[d], nyy = y + DirY[d], nzz = z + DirZ[d];
                bool nSolid = grid.IsSolid(nxx, nyy, nzz);
                byte nTag = nSolid ? grid.TagAt(nxx, nyy, nzz) : (byte)0;
                bool oldFace = oldSolid != nSolid;
                bool newFace = newSolid != nSolid;
                if (oldFace == newFace && (!oldFace || (oldSolid && newSolid && oldTag == newTag)))
                    continue;
                FaceCenterHalf(x, y, z, d, out long hx, out long hy, out long hz);
                if (oldFace)
                {
                    if (oldSolid) AddFace(b, oldTag - 1, d, hx, hy, hz, -1);
                    else AddFace(b, nTag - 1, Opp[d], hx, hy, hz, -1);
                }
                if (newFace)
                {
                    if (newSolid) AddFace(b, newTag - 1, d, hx, hy, hz, +1);
                    else AddFace(b, nTag - 1, Opp[d], hx, hy, hz, +1);
                }
            }
            grid.SetCell(x, y, z, newSolid, newTag);
            grid.ConsumeDirty();
        }

        private static void AssertBucketsEqual(IntBuckets expect, IntBuckets actual)
        {
            for (int i = 0; i < 24; i++)
            {
                Assert.Equal(expect.Area[i], actual.Area[i]);
                Assert.Equal(expect.Hx[i], actual.Hx[i]);
                Assert.Equal(expect.Hy[i], actual.Hy[i]);
                Assert.Equal(expect.Hz[i], actual.Hz[i]);
            }
        }

        private static PartBox[] LStationParts()
        {
            var list = new List<PartBox>();
            for (int i = -2; i <= 2; i++)
                list.Add(new PartBox(new DVector3(i * 4.0, 0, 0), new DVector3(4, 4, 4), body: true));
            foreach (double z in new[] { 4.0, 8.0, 12.0, 16.0 })
                list.Add(new PartBox(new DVector3(8, 0, z), new DVector3(4, 4, 4), body: true));
            return list.ToArray();
        }

        private static PartBox[] LargeShip256Parts()
        {
            var list = new List<PartBox>(256);
            const double sx = 2.5, sy = 1.75, sz = 137.5;
            for (int ix = 0; ix < 16; ix++)
            for (int iy = 0; iy < 4; iy++)
            for (int iz = 0; iz < 4; iz++)
            {
                var center = new DVector3(
                    -20.0 + sx * 0.5 + ix * sx,
                    -3.5 + sy * 0.5 + iy * sy,
                    -275.0 + sz * 0.5 + iz * sz);
                list.Add(new PartBox(center, new DVector3(sx, sy, sz), body: true));
            }
            return list.ToArray();
        }

        private static DVector3[] DirSamples()
            => new[] { new DVector3(1, 0, 1).normalized, new DVector3(0, 1, 0) };

        private static double DragAeff(in IntBuckets b, double cellSize, in DVector3 origin, in DVector3 u)
        {
            double areaCell = cellSize * cellSize;
            double aeff = 0.0;
            for (int tagI = 0; tagI < 4; tagI++)
            for (int nI = 0; nI < 6; nI++)
            {
                int bi = tagI * 6 + nI;
                if (b.Area[bi] == 0) continue;
                double proj = DVector3.Dot(u, FaceNormals[nI]);
                if (proj > 0.0) aeff += proj * (areaCell * b.Area[bi]) * Cd;
            }
            return aeff;
        }

        private static VoxelGrid BuildMapGrid(int nx, int nz, out DVector3 origin)
        {
            const int ny = 7;
            var cells = new bool[nx * ny * nz];
            var tags = new byte[nx * ny * nz];
            void Set(int x, int y, int z, byte tag)
            { int idx = (z * ny + y) * nx + x; cells[idx] = true; tags[idx] = tag; }
            for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                Set(x, 0, z, VoxelGrid.TagFloor);
                Set(x, ny - 1, z, VoxelGrid.TagRoof);
            }
            for (int y = 1; y < ny - 1; y++)
            for (int x = 0; x < nx; x++)
            {
                Set(x, y, 0, VoxelGrid.TagWall);
                Set(x, y, nz - 1, VoxelGrid.TagWall);
            }
            for (int y = 1; y < ny - 1; y++)
            for (int z = 0; z < nz; z++)
            {
                Set(0, y, z, VoxelGrid.TagWall);
                Set(nx - 1, y, z, VoxelGrid.TagWall);
            }
            origin = new DVector3(-nx * 0.5, -1.0, -nz * 0.5);
            return VoxelGrid.Build(cells, nx, ny, nz, tags)!;
        }

        [Fact]
        public void C_Optimized_BakeAndIncremental_Readout()
        {
            _output.WriteLine("=== C 升级版台架（Release 为准）：直接扫格/增量 24 桶/自适应格距 ===");

            // LStation：C 快速全量 vs A
            var lParts = LStationParts();
            var lFast = Measure(() =>
            {
                sink += BuildCFastBody(lParts, 1.0, out _, out _);
            }, warmup: 10, iters: 200, reps: 5);
            _output.WriteLine($"LStation(9 part,L形)  C-fast(1m)={lFast.bestUs:F1} µs,{lFast.bytes} B | (原版 C 75.6 µs / A 1.5 µs)");

            // LargeShip256：1m / 2m / 4m
            var big = LargeShip256Parts();
            foreach (double cs in new[] { 1.0, 2.0, 4.0 })
            {
                int cells = 0, faces = 0;
                var m = Measure(() =>
                {
                    sink += BuildCFastBody(big, cs, out cells, out faces);
                }, warmup: 5, iters: 10, reps: 3);
                double aeffDiag = SampleAeff(big, cs, new DVector3(1, 0, 1).normalized);
                _output.WriteLine($"LargeShip256 C-fast({cs:F0}m)={m.bestUs:F1} µs,{m.bytes} B | cells={cells} faces={faces} | 45° A_eff={aeffDiag:F1}");
            }

            // 地图 250×7×250：全量扫描（无 Surface） vs 增量单格改 + 表行
            var mapGrid = BuildMapGrid(250, 250, out var mapOrigin);
            var fullMapBuckets = new IntBuckets();
            var mFull = Measure(() =>
            {
                var b = new IntBuckets();
                FullBucketsFromGrid(mapGrid, b);
                sink += BakeIntBuckets(in b, 1.0, in mapOrigin);
            }, warmup: 2, iters: 2, reps: 3);

            var incBuckets = new IntBuckets();
            FullBucketsFromGrid(mapGrid, incBuckets);
            bool toggle = false;
            double incChecksum = 0.0;
            var mInc = Measure(() =>
            {
                toggle = !toggle;
                ToggleCellIncremental(mapGrid, incBuckets, 2, 2, 2, toggle,
                    toggle ? VoxelGrid.TagEquipment : VoxelGrid.TagFloor);
                incChecksum += BakeIntBuckets(in incBuckets, 1.0, in mapOrigin);
            }, warmup: 10, iters: 200, reps: 5);
            // 收尾：把状态恢复到 toggle=false，验证增量桶 == 全量重建桶（整数逐位）
            if (toggle)
            {
                ToggleCellIncremental(mapGrid, incBuckets, 2, 2, 2, false, VoxelGrid.TagFloor);
            }
            var fresh = new IntBuckets();
            FullBucketsFromGrid(mapGrid, fresh);
            AssertBucketsEqual(fresh, incBuckets);

            _output.WriteLine($"Map250×7×250 C-fast 全量(无 Surface)={mFull.bestUs:F1} µs,{mFull.bytes} B | " +
                $"增量单格改+表行={mInc.bestUs:F1} µs,{mInc.bytes} B | 增量桶==全量桶 逐位一致");
            sink += incChecksum;

            // 小尺寸图 100 次随机改格验证增量桶正确性（确定性 RNG）
            var small = BuildMapGrid(24, 32, out _);
            var sb = new IntBuckets();
            FullBucketsFromGrid(small, sb);
            var rng = new Random(12345);
            for (int i = 0; i < 100; i++)
            {
                int x = rng.Next(1, small.Nx - 1);
                int z = rng.Next(1, small.Nz - 1);
                int y = rng.Next(0, small.Ny);
                bool solid = !small.IsSolid(x, y, z);
                byte tag = (byte)(1 + rng.Next(4));
                ToggleCellIncremental(small, sb, x, y, z, solid, tag);
            }
            var sbFresh = new IntBuckets();
            FullBucketsFromGrid(small, sbFresh);
            AssertBucketsEqual(sbFresh, sb);
            Assert.True(double.IsFinite(sink));
        }

        private static double SampleAeff(PartBox[] parts, double cellSize, in DVector3 u)
        {
            if (!BodyVoxelFast(parts, cellSize, out var bits, out int nx, out int ny, out int nz, out var origin))
                return 0.0;
            var b = new IntBuckets();
            ExtractPartBuckets(bits, nx, ny, nz, b);
            return DragAeff(in b, cellSize, in origin, in u);
        }
    }
}
