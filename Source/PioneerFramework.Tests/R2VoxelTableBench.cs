using System;
using System.Diagnostics;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **R2：预计算表 vs SAT**（2026-12-11，探索轨）。
    ///
    /// 问题：用户要 20×；最可信的 20× 子问题是「用预计算表替换/前置 SAT」。
    /// 本台架测三件事：
    ///   1. 单次表查询 vs 单次 15 轴 SAT 的 ns 比；
    ///   2. 端到端：体素×体素（表过滤）vs 盒集×盒集（SAT）vs 单 OBB SAT；
    ///   3. 简单板（会合并成 1 盒）与高细节船壳（合并后仍多盒）两种形态。
    ///
    /// 口径：Release；warmup；`ArrayPool`/静态缓冲已热；表用 identity 表（512 B），
    /// 真实表 3.09 MB（6,336 桶 × 512 B）；查询成本与表内容无关，命中率影响后续 SAT 次数。
    /// </summary>
    public class R2VoxelTableBench
    {
        private readonly ITestOutputHelper _out;
        public R2VoxelTableBench(ITestOutputHelper output) => _out = output;

        private const int TN = 16, Delta = 250;

        private static VoxelGrid Slab()
        {
            const int n = 8;
            var cells = new bool[n * n * 3];
            for (int i = 0; i < cells.Length; i++) cells[i] = true;
            return VoxelGrid.Build(cells, n, n, 3);
        }

        private static VoxelGrid Ship()
        {
            const int nx = 24, ny = 24, nz = 6;
            var cells = new bool[nx * ny * nz];
            void Set(int x, int y, int z)
            {
                if (x >= 0 && x < nx && y >= 0 && y < ny && z >= 0 && z < nz)
                    cells[(z * ny + y) * nx + x] = true;
            }
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++) { Set(x, y, 0); Set(x, y, nz - 1); }
            for (int y = 0; y < ny; y++)
                for (int z = 0; z < nz; z++) { Set(0, y, z); Set(nx - 1, y, z); }
            for (int x = 0; x < nx; x++)
                for (int z = 0; z < nz; z++) { Set(x, 0, z); Set(x, ny - 1, z); }
            for (int z = 1; z <= 4; z++) { Set(8, 10, z); Set(16, 14, z); }
            return VoxelGrid.Build(cells, nx, ny, nz);
        }

        /// <summary>identity 表：只把 |t|≤1 m 的格置 1（与 VoxelGridCollisionTests 同口径）。</summary>
        private static VoxelTableAsset IdentityTable()
        {
            const int buckets = 1;
            int bucketBytes = TN * TN * TN / 8;
            int bodyStart = VoxelTableAsset.HeaderSize + buckets * 4;
            var data = new byte[bodyStart + buckets * bucketBytes];

            data[0] = (byte)'C'; data[1] = (byte)'X'; data[2] = (byte)'T'; data[3] = (byte)'1';
            data[4] = VoxelTableAsset.FormatVersion;
            data[6] = (byte)(buckets & 0xFF); data[7] = (byte)(buckets >> 8);
            data[8] = TN; data[9] = TN; data[10] = TN;
            data[12] = (byte)Delta;
            BitConverter.GetBytes((uint)0).CopyTo(data, VoxelTableAsset.HeaderSize);

            for (int iz = 0; iz < TN; iz++)
                for (int iy = 0; iy < TN; iy++)
                    for (int ix = 0; ix < TN; ix++)
                    {
                        double tx = (ix + 0.5) * 0.25 - 2.0;
                        double ty = (iy + 0.5) * 0.25 - 2.0;
                        double tz = (iz + 0.5) * 0.25 - 2.0;
                        if (Math.Abs(tx) > 1.0 || Math.Abs(ty) > 1.0 || Math.Abs(tz) > 1.0) continue;
                        int bit = (iz * TN + iy) * TN + ix;
                        data[bodyStart + (bit >> 3)] |= (byte)(1 << (bit & 7));
                    }

            ulong h = Fnv(data, VoxelTableAsset.HeaderSize, data.Length - VoxelTableAsset.HeaderSize);
            BitConverter.GetBytes(h).CopyTo(data, 16);
            var table = VoxelTableAsset.TryLoad(data, out string err);
            Assert.NotNull(table);
            return table;
        }

        private static ulong Fnv(byte[] d, int start, int len)
        {
            ulong h = 1469598103934665603UL;
            for (int i = start; i < start + len; i++) { h ^= d[i]; h *= 1099511628211UL; }
            return h;
        }

        private static double Ns(Action act, int iters)
        {
            for (int i = 0; i < 500; i++) act();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iters; i++) act();
            sw.Stop();
            return sw.Elapsed.TotalMilliseconds * 1_000_000.0 / iters;
        }

        [Fact]
        public void TableLookup_vs_Sat_Micro()
        {
            var table = IdentityTable();
            double sink = 0;
            double lookupNs = Ns(() =>
            {
                for (int i = 0; i < 16; i++)
                {
                    table.TryLookupMeters(0, (i - 8) * 0.11, (i & 7) * 0.09, 0.05, out bool hit);
                    if (hit) sink += 1;
                }
            }, 20000) / 16.0;

            var a = new DVector3(0, 0, 0);
            var b = new DVector3(39.998, 0, 0);
            var half = new DVector3(20, 20, 20);
            double satNs = Ns(() =>
            {
                if (PartGeometry.ObbObbSat(a, half, DQuaternion.identity,
                        b, half, DQuaternion.identity, out _, out _, out _))
                    sink += 1;
            }, 200000);

            _out.WriteLine($"[R2] 表查询 {lookupNs:F2} ns/次；15 轴 SAT {satNs:F1} ns/对；比值 {satNs / lookupNs:F1}×");
            _out.WriteLine("[R2] 口径：表查询是「候选过滤」，不是完整窄相；SAT 仍要做最终接触。比值只说明「前置过滤有多便宜」");
            Assert.True(lookupNs > 0 && satNs > 0 && double.IsFinite(sink));
        }

        [Fact]
        public void EndToEnd_VoxelTable_vs_BoxSet()
        {
            var table = IdentityTable();
            var slab = Slab();
            var boxSlab = VoxelBoxSet.Build(slab);
            var outp = new CollisionContactPoint[8];

            int nVoxel = 0, nBox = 0;
            double voxelNs = Ns(() =>
            {
                nVoxel = VoxelGridCollision.Resolve(slab, DVector3.zero, DQuaternion.identity,
                    slab, new DVector3(0.5, 0, 0), DQuaternion.identity, table, outp);
            }, 20000);

            double boxNs = Ns(() =>
            {
                nBox = VoxelBoxCollision.Resolve(boxSlab, DVector3.zero, DQuaternion.identity,
                    boxSlab, new DVector3(0.5, 0, 0), DQuaternion.identity, outp);
            }, 20000);

            var ship = Ship();
            var boxShip = VoxelBoxSet.Build(ship);
            int sVoxel = 0, sBox = 0;
            double sVoxelNs = Ns(() =>
            {
                sVoxel = VoxelGridCollision.Resolve(ship, DVector3.zero, DQuaternion.identity,
                    ship, new DVector3(0.5, 0.5, 0.5), DQuaternion.identity, table, outp);
            }, 2000);
            double sBoxNs = Ns(() =>
            {
                sBox = VoxelBoxCollision.Resolve(boxShip, DVector3.zero, DQuaternion.identity,
                    boxShip, new DVector3(0.5, 0.5, 0.5), DQuaternion.identity, outp);
            }, 2000);

            _out.WriteLine($"[R2] 8×8×3 实心板：体素表 {voxelNs:F0} ns/op（接触 {nVoxel}，盒 {boxSlab.Count}）；盒集 SAT {boxNs:F0} ns/op（接触 {nBox}）");
            _out.WriteLine($"[R2] 24×24×6 船壳：体素表 {sVoxelNs:F0} ns/op（接触 {sVoxel}，盒 {boxShip.Count}）；盒集 SAT {sBoxNs:F0} ns/op（接触 {sBox}）");
            _out.WriteLine($"[R2] 表大小：identity {VoxelTableAsset.HeaderSize + 4 + TN * TN * TN / 8} B；真实 6,336 桶 × 512 B ≈ 3.09 MB");

            Assert.True(nVoxel > 0 || nBox > 0, "R2 台架失效：板场景没有接触");
            Assert.True(double.IsFinite(voxelNs) && double.IsFinite(boxNs));
        }
    }
}
