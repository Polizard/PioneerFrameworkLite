using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 多 part 气动聚合 A vs C 台架（2026-12-24，设计裁定稿的性能依据；仅测试，不改后端）：
    ///   A = 整船包络盒 + 显式翼面（生产 `GroupAeroTable.TryBuild`）
    ///   C = 1 m 占用体素暴露面 → 固定 24 桶 → 表（原型：VoxelGrid + Surface + 24 桶 + 网格行烘焙）
    ///       + 同一套显式翼面/操纵面表（`TryBuild(空盒, wings)`）。
    /// 报告每次烘焙的耗时/分配字节数（**只在几何/版本变化时发生**）、表尺寸、以及 A/C 在样本方向上的
    /// 有效阻力面积差（写实度信号）。运行时 `TryEvaluate` 对 A/C 是同一张固定表（见 `AeroTableBenchTests`）。
    /// 仅相对读数，不设跨机硬阈值。
    /// </summary>
    public class AeroAggregationBenchTests
    {
        private readonly ITestOutputHelper _output;
        private static double sink;

        public AeroAggregationBenchTests(ITestOutputHelper output) => _output = output;

        private const double Cd = 0.35;

        private readonly struct PartBox
        {
            public readonly DVector3 Center;
            public readonly DVector3 Size;
            public readonly bool Body;     // false = 带 aeroDef 的翼面 part（C 的机体体素排除它）
            public PartBox(DVector3 center, DVector3 size, bool body)
            {
                Center = center; Size = size; Body = body;
            }
        }

        private static (double bestUs, long bytes) Measure(Action one, int warmup, int iters, int reps)
        {
            for (int i = 0; i < warmup; i++) one();
            double bestUs = double.MaxValue;
            long minBytes = long.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < iters; i++) one();
                long t1 = Stopwatch.GetTimestamp();
                long a1 = GC.GetAllocatedBytesForCurrentThread();
                double us = (t1 - t0) * 1e6 / Stopwatch.Frequency / iters;
                if (us < bestUs) bestUs = us;
                long bytes = (a1 - a0) / iters;
                if (bytes < minBytes) minBytes = bytes;
            }
            return (bestUs, minBytes);
        }

        private static AeroAirfoilTable Airfoil(double clDeflect, double cdDeflect)
        {
            var slices = new List<AeroAirfoilSlice>();
            foreach (double mach in new[] { 0.0, 0.5, 1.0, 2.0, 5.0 })
            {
                var alphas = new double[37];
                var cls = new double[37];
                var cds = new double[37];
                for (int i = 0; i < 37; i++)
                {
                    alphas[i] = -180.0 + i * 10.0;
                    cls[i] = 0.1 * alphas[i];
                    cds[i] = 0.02;
                }
                slices.Add(new AeroAirfoilSlice(mach, clDeflect, alphas, cls, cds, cdDeflect));
            }
            Assert.True(AeroAirfoilTable.TryBuild(slices, out var table));
            return table!;
        }

        private static AeroWingElement[] SmallAircraftWings()
        {
            var airfoil = Airfoil(4.0, 0.5);
            return new[]
            {
                new AeroWingElement(new DVector3(0, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up,
                    16.0, 12.0, airfoil),
                new AeroWingElement(new DVector3(0, 0.6, -3.5), DVector3.right, DVector3.forward, DVector3.up,
                    3.0, 5.0, airfoil, AeroWingElement.ChannelPitch, 25.0 * Math.PI / 180.0, 60.0 / 25.0),
                new AeroWingElement(new DVector3(5, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up,
                    1.5, 2.0, airfoil, AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 80.0 / 20.0, 1.0),
                new AeroWingElement(new DVector3(-5, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up,
                    1.5, 2.0, airfoil, AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 80.0 / 20.0, -1.0),
                new AeroWingElement(new DVector3(0, 1.6, -3.5), DVector3.up, DVector3.forward, DVector3.left,
                    1.5, 2.0, airfoil, AeroWingElement.ChannelYaw, 25.0 * Math.PI / 180.0, 60.0 / 25.0),
            };
        }

        private static PartBox[] SmallAircraftParts()
        {
            return new[]
            {
                new PartBox(DVector3.zero, new DVector3(4, 2, 6), body: true),
                new PartBox(new DVector3(0, 0.6, 0), new DVector3(12, 0.2, 2), body: false),
            };
        }

        private static PartBox[] LStationParts()
        {
            // 真 L 形（XZ 平面）：一条沿 X 的臂 x∈[-10,10] + 一条从 x=8 处向 +Z 伸出的臂 z∈[-2,18]。
            // 整船包络 = 20×4×20（空当大）；体素并集 = L 形（写实度差异在 45° 方向可见）。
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
            const double sx = 2.5, sy = 1.75, sz = 137.5;   // 16×4×4 ⇒ 40×7×550 m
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

        private static bool EnvelopeBox(PartBox[] parts, bool bodyOnly, out AeroBoxElement box)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            bool any = false;
            for (int i = 0; i < parts.Length; i++)
            {
                if (bodyOnly && !parts[i].Body) continue;
                var c = parts[i].Center;
                var h = parts[i].Size * 0.5;
                minX = Math.Min(minX, c.x - h.x); maxX = Math.Max(maxX, c.x + h.x);
                minY = Math.Min(minY, c.y - h.y); maxY = Math.Max(maxY, c.y + h.y);
                minZ = Math.Min(minZ, c.z - h.z); maxZ = Math.Max(maxZ, c.z + h.z);
                any = true;
            }
            if (!any) { box = default; return false; }
            var size = new DVector3(maxX - minX, maxY - minY, maxZ - minZ);
            var center = new DVector3((maxX + minX) * 0.5, (maxY + minY) * 0.5, (maxZ + minZ) * 0.5);
            box = new AeroBoxElement(center, DVector3.right, DVector3.up, DVector3.forward,
                Cd * size.y * size.z, Cd * size.x * size.z, Cd * size.x * size.y);
            return true;
        }

        private static double BuildA(PartBox[] parts, AeroWingElement[]? wings)
        {
            Assert.True(EnvelopeBox(parts, bodyOnly: false, out var box));
            var w = wings ?? Array.Empty<AeroWingElement>();
            Assert.True(GroupAeroTable.TryBuild(new[] { box }, w, 1, out var table));
            return table!.DragAlphaValue(6, 0) + table.LongMomentXValue(6, 0);
        }

        // ── C 原型：占用体素 → 暴露面 → 24 桶 → 表行 ─────────────────────────

        private readonly struct FaceBuckets
        {
            public readonly double[] Area;
            public readonly double[] MomX, MomY, MomZ;
            public FaceBuckets(double[] area, double[] mx, double[] my, double[] mz)
            { Area = area; MomX = mx; MomY = my; MomZ = mz; }
        }

        private static (int nx, int ny, int nz, int x0, int y0, int z0) VoxelDims(PartBox[] parts)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            bool any = false;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].Body) continue;
                var c = parts[i].Center;
                var h = parts[i].Size * 0.5;
                minX = Math.Min(minX, c.x - h.x); maxX = Math.Max(maxX, c.x + h.x);
                minY = Math.Min(minY, c.y - h.y); maxY = Math.Max(maxY, c.y + h.y);
                minZ = Math.Min(minZ, c.z - h.z); maxZ = Math.Max(maxZ, c.z + h.z);
                any = true;
            }
            if (!any) return (0, 0, 0, 0, 0, 0);
            int x0 = (int)Math.Floor(minX), y0 = (int)Math.Floor(minY), z0 = (int)Math.Floor(minZ);
            int nx = Math.Max(1, (int)Math.Ceiling(maxX) - x0);
            int ny = Math.Max(1, (int)Math.Ceiling(maxY) - y0);
            int nz = Math.Max(1, (int)Math.Ceiling(maxZ) - z0);
            return (nx, ny, nz, x0, y0, z0);
        }

        private static VoxelGrid? BuildBodyVoxel(PartBox[] parts, out DVector3 origin)
        {
            var (nx, ny, nz, x0, y0, z0) = VoxelDims(parts);
            origin = new DVector3(x0, y0, z0);
            if (nx == 0) return null;
            var cells = new bool[nx * ny * nz];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].Body) continue;
                var c = parts[i].Center;
                var h = parts[i].Size * 0.5;
                int i0 = Math.Max(0, (int)Math.Floor(c.x - h.x) - x0);
                int i1 = Math.Min(nx - 1, (int)Math.Ceiling(c.x + h.x) - x0 - 1);
                int j0 = Math.Max(0, (int)Math.Floor(c.y - h.y) - y0);
                int j1 = Math.Min(ny - 1, (int)Math.Ceiling(c.y + h.y) - y0 - 1);
                int k0 = Math.Max(0, (int)Math.Floor(c.z - h.z) - z0);
                int k1 = Math.Min(nz - 1, (int)Math.Ceiling(c.z + h.z) - z0 - 1);
                for (int k = k0; k <= k1; k++)
                {
                    int rowBase = (k * ny + j0) * nx;
                    for (int j = j0; j <= j1; j++, rowBase += nx)
                        for (int ii = i0; ii <= i1; ii++) cells[rowBase + ii] = true;
                }
            }
            return VoxelGrid.Build(cells, nx, ny, nz);
        }

        private static FaceBuckets ExtractFaceBuckets(VoxelGrid grid, in DVector3 origin, out int surfaceCount)
        {
            var area = new double[24];
            var mx = new double[24];
            var my = new double[24];
            var mz = new double[24];
            int nx = grid.Nx, ny = grid.Ny, nz = grid.Nz;
            var surface = grid.Surface;
            surfaceCount = surface.Length;
            for (int si = 0; si < surface.Length; si++)
            {
                int idx = surface[si];
                int z = idx / (nx * ny);
                int rem = idx - z * nx * ny;
                int y = rem / nx;
                int x = rem - y * nx;
                double px = origin.x + x + 0.5;
                double py = origin.y + y + 0.5;
                double pz = origin.z + z + 0.5;
                byte tag = grid.TagAt(x, y, z);
                if (tag == 0) tag = VoxelGrid.TagFloor;
                int tBase = (tag - 1) * 6;
                // 24 桶 = tag(4) × normal(6)：桶号 = tagIndex*6 + normalIndex。
                if (!grid.IsSolid(x + 1, y, z)) Add(area, mx, my, mz, tBase + 0, px, py, pz);   // +X
                if (!grid.IsSolid(x - 1, y, z)) Add(area, mx, my, mz, tBase + 1, px, py, pz);   // -X
                if (!grid.IsSolid(x, y + 1, z)) Add(area, mx, my, mz, tBase + 2, px, py, pz);   // +Y
                if (!grid.IsSolid(x, y - 1, z)) Add(area, mx, my, mz, tBase + 3, px, py, pz);   // -Y
                if (!grid.IsSolid(x, y, z + 1)) Add(area, mx, my, mz, tBase + 4, px, py, pz);   // +Z
                if (!grid.IsSolid(x, y, z - 1)) Add(area, mx, my, mz, tBase + 5, px, py, pz);   // -Z
            }
            return new FaceBuckets(area, mx, my, mz);
        }

        private static void Add(double[] area, double[] mx, double[] my, double[] mz, int bucket,
            double px, double py, double pz)
        {
            area[bucket] += 1.0;
            mx[bucket] += px; my[bucket] += py; mz[bucket] += pz;
        }

        private static readonly DVector3[] FaceNormals =
        {
            new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1),
        };

        private static double BakeFaceTable(in FaceBuckets b)
        {
            // 与生产表同尺寸的基表：纵向 5 数组(13×8) + 侧向 5 数组(7×8)（翼面/升力/侧力为 0，仍占表）。
            var dragA = new double[GroupAeroTable.AlphaCount * GroupAeroTable.MachCount];
            var liftA = new double[dragA.Length];
            var mxA = new double[dragA.Length];
            var myA = new double[dragA.Length];
            var mzA = new double[dragA.Length];
            var dragB = new double[GroupAeroTable.BetaCount * GroupAeroTable.MachCount];
            var sideB = new double[dragB.Length];
            var mxB = new double[dragB.Length];
            var myB = new double[dragB.Length];
            var mzB = new double[dragB.Length];
            double checksum = 0.0;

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
                        double ar_ = b.Area[bi];
                        if (!(ar_ > 0.0)) continue;
                        double proj = DVector3.Dot(u, FaceNormals[nI]);
                        if (!(proj > 0.0)) continue;
                        double w = proj * ar_ * Cd;
                        aeff += w;
                        DVector3 v = -u * (proj * Cd);
                        DVector3 mom = new(b.MomX[bi], b.MomY[bi], b.MomZ[bi]);
                        mx += mom.y * v.z - mom.z * v.y;
                        my += mom.z * v.x - mom.x * v.z;
                        mz += mom.x * v.y - mom.y * v.x;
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
                        double ar_ = b.Area[bi];
                        if (!(ar_ > 0.0)) continue;
                        double proj = DVector3.Dot(u, FaceNormals[nI]);
                        if (!(proj > 0.0)) continue;
                        aeff += proj * ar_ * Cd;
                        DVector3 v = -u * (proj * Cd);
                        DVector3 mom = new(b.MomX[bi], b.MomY[bi], b.MomZ[bi]);
                        mx += mom.y * v.z - mom.z * v.y;
                        my += mom.z * v.x - mom.x * v.z;
                        mz += mom.x * v.y - mom.y * v.x;
                    }
                    int kb = bb * GroupAeroTable.MachCount + m;
                    dragB[kb] = aeff; mxB[kb] = mx; myB[kb] = my; mzB[kb] = mz;
                    checksum += aeff + mx + my + mz;
                }
            }
            checksum += liftA[0] + sideB[0];
            return checksum;
        }

        private static double BuildC(PartBox[] parts, AeroWingElement[]? wings,
            out int cellCount, out int surfaceCount, out int faceCount)
        {
            cellCount = 0; surfaceCount = 0; faceCount = 0;
            double checksum = 0.0;
            var grid = BuildBodyVoxel(parts, out var origin);
            if (grid != null)
            {
                cellCount = grid.CellCount;
                var buckets = ExtractFaceBuckets(grid, in origin, out surfaceCount);
                for (int i = 0; i < 24; i++) if (buckets.Area[i] > 0.0) faceCount += (int)buckets.Area[i];
                checksum += BakeFaceTable(in buckets);
            }
            if (wings != null && wings.Length > 0)
            {
                Assert.True(GroupAeroTable.TryBuild(Array.Empty<AeroBoxElement>(), wings, 1, out var wt));
                checksum += wt!.DragAlphaValue(6, 0) + wt.LongMomentXValue(6, 0);
            }
            return checksum;
        }

        private static double BodyDragAeff(in FaceBuckets b, in DVector3 u)
        {
            double aeff = 0.0;
            for (int tagI = 0; tagI < 4; tagI++)
            for (int nI = 0; nI < 6; nI++)
            {
                int bi = tagI * 6 + nI;
                double proj = DVector3.Dot(u, FaceNormals[nI]);
                if (proj > 0.0) aeff += proj * b.Area[bi] * Cd;
            }
            return aeff;
        }

        [Fact]
        public void A_vs_C_BakeCost_AndFidelityReadout()
        {
            _output.WriteLine("=== 多 part 聚合 A(包络盒) vs C(1m 体素暴露面+24桶) 台架（Release 为准） ===");

            // 1) 小飞机（2 part：机身盒 + 带 aeroDef 翼面 part；C 机体体素只含机身盒）
            var smallParts = SmallAircraftParts();
            var smallWings = SmallAircraftWings();
            var aSmall = Measure(() => { sink += BuildA(smallParts, smallWings); }, warmup: 30, iters: 100, reps: 5);
            int cellS = 0, surfS = 0, faceS = 0;
            var cSmall = Measure(() => { sink += BuildC(smallParts, smallWings, out cellS, out surfS, out faceS); },
                warmup: 30, iters: 100, reps: 5);
            _output.WriteLine($"SmallAircraft(2 part,5 翼/控)  A={aSmall.bestUs:F1} µs,{aSmall.bytes} B | " +
                $"C body={cellS}格/{surfS}表面/{faceS}面 C={cSmall.bestUs:F1} µs,{cSmall.bytes} B | C/A={cSmall.bestUs / aSmall.bestUs:F2}x");

            // 2) L 形站体（9 part，非凸）
            var lParts = LStationParts();
            var aL = Measure(() => { sink += BuildA(lParts, null); }, warmup: 5, iters: 100, reps: 5);
            int cellL = 0, surfL = 0, faceL = 0;
            var cL = Measure(() => { sink += BuildC(lParts, null, out cellL, out surfL, out faceL); },
                warmup: 5, iters: 100, reps: 5);
            var gridL = BuildBodyVoxel(lParts, out var originL)!;
            var bucketsL = ExtractFaceBuckets(gridL, in originL, out _);
            DVector3 diag = new DVector3(1, 0, 1).normalized;
            DVector3 top = new DVector3(0, 1, 0);
            double aEffL = BodyDragAeff(in bucketsL, in diag);
            double aEffLTop = BodyDragAeff(in bucketsL, in top);
            Assert.True(EnvelopeBox(lParts, bodyOnly: false, out var boxL));
            double boxEffL = -DVector3.Dot(boxL.ForcePerQ(diag), diag);
            double boxEffLTop = -DVector3.Dot(boxL.ForcePerQ(top), top);
            _output.WriteLine($"LStation(9 part)            A={aL.bestUs:F1} µs,{aL.bytes} B | " +
                $"C body={cellL}格/{surfL}表面/{faceL}面 C={cL.bestUs:F1} µs,{cL.bytes} B | C/A={cL.bestUs / aL.bestUs:F2}x | " +
                $"45° A_eff A={boxEffL:F1} C={aEffL:F1} ({aEffL / boxEffL:F2})｜+Y 顶视 A={boxEffLTop:F1} C={aEffLTop:F1} ({aEffLTop / boxEffLTop:F2})");

            // 3) 256 part 大船（40×7×550 m，约 176k 格）
            var bigParts = LargeShip256Parts();
            var aBig = Measure(() => { sink += BuildA(bigParts, null); }, warmup: 5, iters: 10, reps: 3);
            int cellB = 0, surfB = 0, faceB = 0;
            var cBig = Measure(() => { sink += BuildC(bigParts, null, out cellB, out surfB, out faceB); },
                warmup: 5, iters: 5, reps: 3);
            var gridB = BuildBodyVoxel(bigParts, out var originB)!;
            var bucketsB = ExtractFaceBuckets(gridB, in originB, out _);
            double aEffB = BodyDragAeff(in bucketsB, in diag);
            Assert.True(EnvelopeBox(bigParts, bodyOnly: false, out var boxB));
            double boxEffB = -DVector3.Dot(boxB.ForcePerQ(diag), diag);
            _output.WriteLine($"LargeShip(256 part,40×8×550格) A={aBig.bestUs:F1} µs,{aBig.bytes} B | " +
                $"C body={cellB}格/{surfB}表面/{faceB}面 C={cBig.bestUs:F1} µs,{cBig.bytes} B | C/A={cBig.bestUs / aBig.bestUs:F2}x | " +
                $"45° A_eff: A={boxEffB:F1} C={aEffB:F1} (C/A={aEffB / boxEffB:F2})");

            // 4) 单独 Mappart 体素站（250×250×7，预建 VoxelGrid 共享；每次模拟版本变更后重烘）
            const int mnx = 250, mny = 7, mnz = 250;
            var mapCells = new bool[mnx * mny * mnz];
            var mapTags = new byte[mnx * mny * mnz];
            void SetMap(int x, int y, int z, byte tag)
            {
                int idx = (z * mny + y) * mnx + x;
                mapCells[idx] = true; mapTags[idx] = tag;
            }
            for (int z = 0; z < mnz; z++)
            for (int x = 0; x < mnx; x++)
            {
                SetMap(x, 0, z, VoxelGrid.TagFloor);
                SetMap(x, mny - 1, z, VoxelGrid.TagRoof);
            }
            for (int y = 1; y < mny - 1; y++)
            for (int x = 0; x < mnx; x++)
            {
                SetMap(x, y, 0, VoxelGrid.TagWall);
                SetMap(x, y, mnz - 1, VoxelGrid.TagWall);
            }
            for (int y = 1; y < mny - 1; y++)
            for (int z = 0; z < mnz; z++)
            {
                SetMap(0, y, z, VoxelGrid.TagWall);
                SetMap(mnx - 1, y, z, VoxelGrid.TagWall);
            }
            var mapGrid = VoxelGrid.Build(mapCells, mnx, mny, mnz, mapTags)!;
            var mapOrigin = new DVector3(-mnx * 0.5, -1.0, -mnz * 0.5);
            double checksumMapC = 0;
            int mapSurf = 0, mapFaces = 0;
            var cMap = Measure(() =>
            {
                // 模拟一次内容变化（置/清同一格）使 Surface 索引重建（生产由 MappartVoxel.Version 触发）。
                mapGrid.SetCell(2, 2, 2, true, VoxelGrid.TagEquipment);
                mapGrid.SetCell(2, 2, 2, false);
                var buckets = ExtractFaceBuckets(mapGrid, in mapOrigin, out mapSurf);
                mapFaces = 0;
                for (int i = 0; i < 24; i++) if (buckets.Area[i] > 0.0) mapFaces += (int)buckets.Area[i];
                checksumMapC += BakeFaceTable(in buckets);
            }, warmup: 2, iters: 1, reps: 3);
            _ = mapGrid.Surface;   // 预热 Surface 缓存
            var cMapWarm = Measure(() =>
            {
                var buckets = ExtractFaceBuckets(mapGrid, in mapOrigin, out _);
                checksumMapC += BakeFaceTable(in buckets);
            }, warmup: 2, iters: 1, reps: 3);
            var preMapBuckets = ExtractFaceBuckets(mapGrid, in mapOrigin, out _);
            var cMapBakeOnly = Measure(() => { checksumMapC += BakeFaceTable(in preMapBuckets); },
                warmup: 10, iters: 20, reps: 5);
            var mapBox = new AeroBoxElement(new DVector3(0, 2.5, 0), DVector3.right, DVector3.up, DVector3.forward,
                Cd * 7 * 250, Cd * 250 * 250, Cd * 250 * 7);
            var aMap = Measure(() =>
            {
                Assert.True(GroupAeroTable.TryBuild(new[] { mapBox }, Array.Empty<AeroWingElement>(), 1, out var t));
                sink += t!.DragAlphaValue(6, 0) + t.LongMomentXValue(6, 0);
            }, warmup: 1, iters: 3, reps: 3);
            _output.WriteLine($"MapStation(250×7×250,预建格) A={aMap.bestUs:F1} µs,{aMap.bytes} B | " +
                $"C surface={mapSurf} faces={mapFaces} C(版本变化全扫)={cMap.bestUs:F1} µs,{cMap.bytes} B | C/A={cMap.bestUs / aMap.bestUs:F2}x | " +
                $"C(Surface 已缓存)={cMapWarm.bestUs:F1} µs,{cMapWarm.bytes} B | 表行烘焙(24桶→表)={cMapBakeOnly.bestUs:F1} µs,{cMapBakeOnly.bytes} B");
            sink += checksumMapC;
            Assert.True(double.IsFinite(sink));
        }
    }
}
