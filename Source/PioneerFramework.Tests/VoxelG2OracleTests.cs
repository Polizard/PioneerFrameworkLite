using System;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// G2 对拍（2026-11-28）：同一对网格、同一位姿，**逐格 oracle**（`VoxelGridCollision`）vs
    /// **盒路径**（`VoxelBoxCollision`）。
    ///
    /// ⚠ 法向口径（本文件 2026-11-28 实测确认，两者**故意相反**）：
    ///   · 盒路径：`sgn = sign(axis·(B中心−A中心))` ⇒ **A→B**，与 `CollisionContactPoint` 契约、
    ///     旧 `CollectPartContacts`（"法线 A→B"）一致 ⇒ **可直接喂求解器**；
    ///   · 逐格路径：`n = A格心 − B格心` ⇒ **B→A**。它只作 oracle；若将来当回退接进求解器，
    ///     必须先取反（登记为潜在坑，本轮不改代码）。
    ///
    /// 判据分两层（旋转位姿的两条路径**语义本就不同**，不能拿同一个数硬比）：
    ///   ① 基准位姿（0°，面对面）：深度/法向/接触点必须与求解器契约逐项一致 —— 硬判据；
    ///   ② 旋转位姿：只硬判"是否接触"一致；深度（盒=全局 OBB 最小平移 vs 逐格=单格穿透 ≤1 m）、
    ///      法向（楔形接触的最小分离轴可能换轴）只打读数 + &gt;5% 告警，不判死。
    /// 游戏内 `VoxelAcceptanceRunner.CaseG2` 用同一套几何/判据。
    /// </summary>
    public class VoxelG2OracleTests
    {
        private const int TableN = 16, TableDelta = 250, Poses = 8;
        private const double WarnFrac = 0.05;
        private readonly ITestOutputHelper _out;

        public VoxelG2OracleTests(ITestOutputHelper output) => _out = output;

        private static VoxelGrid Slab(int nx, int ny, int nz)
        {
            var cells = new bool[nx * ny * nz];
            for (int i = 0; i < cells.Length; i++) cells[i] = true;
            return VoxelGrid.Build(cells, nx, ny, nz);
        }

        [Fact]
        public void AxisAlignedPose_MatchesSolverContract()
        {
            var a = Slab(24, 24, 3);
            var b = Slab(24, 24, 3);
            var ba = VoxelBoxSet.Build(a);
            var bb = VoxelBoxSet.Build(b);
            var table = BuildTableFor(0.0, out bool tableOk);
            Assert.True(tableOk);

            var gbuf = new CollisionContactPoint[8];
            var bbuf = new CollisionContactPoint[8];
            var pos = new DVector3(23.5, 0.5, 0.0);   // A=[0,24]×[0,24]，B 局部原点 23.5 ⇒ x 向重叠 0.5 m

            int ng = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                b, pos, DQuaternion.identity, table, gbuf);
            int nb = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                               bb, pos, DQuaternion.identity, bbuf);
            Assert.InRange(ng, 1, 8);
            Assert.InRange(nb, 1, 8);

            var gc = Deepest(gbuf, ng);
            var bc = Deepest(bbuf, nb);

            // 深度：0.5 m（x 向重叠量），两条路径同值
            Assert.True(Math.Abs(gc.Penetration - 0.5) < 1e-9, $"逐格深度 {gc.Penetration:F6}");
            Assert.True(Math.Abs(bc.Penetration - 0.5) < 1e-9, $"盒深度 {bc.Penetration:F6}");

            // 法向：盒 = +X（A→B，可喂求解器）；逐格 = −X（B→A，oracle 口径）
            Assert.Equal(1.0, bc.Normal.x); Assert.Equal(0.0, bc.Normal.y); Assert.Equal(0.0, bc.Normal.z);
            Assert.Equal(-1.0, gc.Normal.x); Assert.Equal(0.0, gc.Normal.y); Assert.Equal(0.0, gc.Normal.z);

            // 接触点：都落在 x≈24 的界面上（±一格）
            Assert.InRange(bc.Point.x, 23.0, 25.0);
            Assert.InRange(gc.Point.x, 23.0, 25.0);

            // 确定性：同输入两次，接触数与逐点深度必须相同
            var b2 = new CollisionContactPoint[8];
            int nb2 = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                                bb, pos, DQuaternion.identity, b2);
            Assert.Equal(nb, nb2);
            for (int i = 0; i < nb; i++)
                Assert.Equal(bbuf[i].Penetration, b2[i].Penetration);

            _out.WriteLine($"[G2·基准] 接触 {ng}/{nb}｜深度 {gc.Penetration:F3}/{bc.Penetration:F3}" +
                           $"｜点 x={gc.Point.x:F2}/{bc.Point.x:F2}");
        }

        [Fact]
        public void ContactPresence_AgreesWithOracle_OnRotatedPoses()
        {
            var a = Slab(24, 24, 3);
            var b = Slab(24, 24, 3);
            var ba = VoxelBoxSet.Build(a);
            var bb = VoxelBoxSet.Build(b);
            var gbuf = new CollisionContactPoint[8];
            var bbuf = new CollisionContactPoint[8];
            var pos = new DVector3(23.5, 0.5, 0.0);

            int both = 0, presenceBad = 0, depthWarn = 0;
            double maxDepthRel = 0, sumDepthRel = 0, maxPointDist = 0;

            for (int i = 0; i < Poses; i++)
            {
                double deg = i * (2.0 / (Poses - 1));
                var rot = i == 0 ? DQuaternion.identity
                                 : DQuaternion.AngleAxis(deg * Math.PI / 180.0, new DVector3(0, 0, 1));
                var table = BuildTableFor(deg, out bool tableOk);
                Assert.True(tableOk, $"位姿 {deg:F1}° 建表失败");

                int ng = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                    b, pos, rot, table, gbuf);
                int nb = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                                   bb, pos, rot, bbuf);

                bool gHit = ng > 0, bHit = nb > 0;
                if (gHit != bHit) presenceBad++;
                if (!gHit || !bHit) continue;   // 只有双方都接触才比深度/点（否则会拿 default 点污染统计）
                both++;

                var gc = Deepest(gbuf, ng);
                var bc = Deepest(bbuf, nb);
                double dn = Math.Max(1e-12, Math.Max(gc.Penetration, bc.Penetration));
                double rel = Math.Abs(bc.Penetration - gc.Penetration) / dn;
                sumDepthRel += rel;
                if (rel > maxDepthRel) maxDepthRel = rel;
                if (rel > WarnFrac) depthWarn++;

                double pd = (bc.Point - gc.Point).magnitude;
                if (pd > maxPointDist) maxPointDist = pd;

                // 盒法向恒为 ±1 主轴（求解器前提）；逐格同
                Assert.Equal(1.0, Math.Abs(bc.Normal.x) + Math.Abs(bc.Normal.y) + Math.Abs(bc.Normal.z), 9);

                _out.WriteLine($"[G2] {deg,4:F1}° 接触 {ng}/{nb}｜深度 {gc.Penetration:F3}/{bc.Penetration:F3}" +
                               $"(Δ{rel:P1})｜盒法向=({bc.Normal.x:F0},{bc.Normal.y:F0},{bc.Normal.z:F0})｜点距={pd:F2}m");
            }

            // 远处：两条路径都必须 0 接触
            var farTable = BuildTableFor(0.0, out _);
            int farG = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                  b, new DVector3(300, 0, 0), DQuaternion.identity, farTable, gbuf);
            int farB = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                                 bb, new DVector3(300, 0, 0), DQuaternion.identity, bbuf);

            _out.WriteLine($"[G2] 合计：{both}/{Poses} 位姿双接触｜存在性不符={presenceBad}" +
                           $"｜深度>5%={depthWarn}/{both}｜深度相对差 均={(both > 0 ? sumDepthRel / both : 0):P1}" +
                           $" 最大={maxDepthRel:P1}｜点距最大={maxPointDist:F2}m｜远处 {farG}/{farB}");

            Assert.Equal(0, presenceBad);
            Assert.Equal(Poses, both);
            Assert.Equal(0, farG);
            Assert.Equal(0, farB);
        }

        private static CollisionContactPoint Deepest(CollisionContactPoint[] buf, int n)
        {
            var best = buf[0];
            for (int i = 1; i < n; i++) if (buf[i].Penetration > best.Penetration) best = buf[i];
            return best;
        }

        /// <summary>为给定位姿现场建一张单桶表（16³/0.25 m，膨胀覆盖旋转残差 + 平移量化）。</summary>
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

            var t = VoxelTableAsset.TryLoad(data, out _);
            ok = t != null;
            return t;
        }

        /// <summary>两个 1 m 格（B 绕 z 转 yaw）的 15 轴 SAT。</summary>
        private static bool OverlapSat(double yaw, double tx, double ty, double tz, double ha, double hb)
        {
            double c = Math.Cos(yaw), s = Math.Sin(yaw);
            double b0x = c, b0y = s, b1x = -s, b1y = c;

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
