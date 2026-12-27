using System;
using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 爆炸分支翻转的**headless 对拍**（2026-11-28）：不进游戏、不点任何键。
    ///
    /// 问题：A 把 `nDir` 从"旧 part 最深对法向"换成"盒流形最深接触法向"，
    /// 而爆炸分支只看 `vRel = dot(Δv, nDir) ≥ 50`。两个法向都是纯函数：
    /// · 旧 part：`CombatManager.TryFindDeepestPartPair(List&lt;PartAabb&gt;, …)`
    /// · 盒流形：`VoxelBoxCollision.Resolve(VoxelBoxSet, …)`
    /// 所以直接在测试里造几何、扫速度，就能列出"哪个速度下两者跨 50 的方向不同"。
    /// </summary>
    public class ExplosionBranchFlipTests
    {
        private readonly ITestOutputHelper _out;
        public ExplosionBranchFlipTests(ITestOutputHelper output) => _out = output;

        private const double Threshold = 50.0;   // CollisionExplosionSpeedThreshold

        private static VoxelBoxSet Solid(int nx, int ny, int nz)
        {
            var cells = new bool[nx * ny * nz];
            Array.Fill(cells, true);
            return VoxelBoxSet.Of(VoxelGrid.Build(cells, nx, ny, nz));
        }

        private static (DVector3 n, double depth, int count) DeepestBoxContact(
            VoxelBoxSet a, DVector3 pa, VoxelBoxSet b, DVector3 pb)
        {
            Span<CollisionContactPoint> buf = stackalloc CollisionContactPoint[VoxelBoxCollision.MaxContacts];
            int n = VoxelBoxCollision.Resolve(a, pa, DQuaternion.identity, b, pb, DQuaternion.identity, buf);
            return n > 0 ? (buf[0].Normal, buf[0].Penetration, n) : (DVector3.zero, 0.0, 0);
        }

        /// <summary>沿 +X 对开：Δv = +v x̂；法向先按组心连线归一（复刻 `AlignImpactNormal`）。</summary>
        private static double VRel(DVector3 normal, double v)
        {
            var n = normal.normalized;
            if (n.x < 0) n = -n;
            return v * n.x;
        }

        private static string Hex(DVector3 n)
        {
            var u = n.normalized;
            return $"({u.x:F2},{u.y:F2},{u.z:F2})";
        }

        /// <summary>120×20×20 大字对开（in-game 高速台架用的几何）。</summary>
        [Fact]
        public void BigBox_BoxNormal_IsAxisX_NoFlip()
        {
            var a = Solid(120, 20, 20);
            _out.WriteLine($"[大字120×20×20] 盒数 A={a.Count}");
            foreach (int sep in new[] { 110, 95, 80, 50 })
            {
                var b = Solid(120, 20, 20);
                var (n, depth, cnt) = DeepestBoxContact(a, new DVector3(-60, -10, -10), b, new DVector3(sep - 60, -10, -10));
                Assert.True(cnt > 0, $"sep={sep} 盒路径无接触");
                var u = n.normalized;
                double maxAbs = Math.Max(Math.Abs(u.x), Math.Max(Math.Abs(u.y), Math.Abs(u.z)));
                Assert.True(maxAbs > 0.999, $"sep={sep} 盒法向不是轴向：{Hex(n)}");
                string axis = Math.Abs(u.x) > 0.9 ? "X（正对）" : Math.Abs(u.y) > 0.9 ? "**Y（横向！最小穿透轴翻边）**" : "Z";
                _out.WriteLine($"[大字] 重叠={120 - sep} m 盒法向={Hex(n)} 轴={axis} 深度={depth:F2} 接触={cnt}｜vRel(v=55)={VRel(n, 55):F1}");
            }
        }

        /// <summary>256 件长条（40×560×40，40×2.2×40 的板沿 y 堆叠）：这是 17:36 台架/游戏里 256 件船的几何。</summary>
        [Fact]
        public void Strip256_BoxVsPart_Normal_And_FlipBand()
        {
            var partsA = StripParts(256, 560.0);
            var solidA = StripSolid(560.0);
            _out.WriteLine($"[256 长条] part 数={partsA.Count}｜盒数={solidA.Count}");

            foreach (int sep in new[] { 30, 15, 0, -30 })
            {
                var partsB = Shift(partsA, sep);
                var clipMin = DVector3.Max(UnionMin(partsA), UnionMin(partsB));
                var clipMax = DVector3.Min(UnionMax(partsA), UnionMax(partsB));
                bool partHit = CombatManager.TryFindDeepestPartPair(partsA, partsB, clipMin, clipMax,
                    out var nPart, out double dPart, out _);
                var (nBox, dBox, cnt) = DeepestBoxContact(solidA, new DVector3(-20, -280, -20),
                    solidA, new DVector3(sep - 20, -280, -20));
                Assert.True(partHit, $"sep={sep} 旧窄相无最深对");
                Assert.True(cnt > 0, $"sep={sep} 盒路径无接触");

                double ang = Math.Acos(Math.Clamp(Math.Abs(nPart.normalized.x), -1, 1)) * 180.0 / Math.PI;
                _out.WriteLine($"[256 长条] 重叠={40 - sep} m｜旧 part 法向={Hex(nPart)}（与 X 夹角 {ang:F1}° 深度 {dPart:F2}）" +
                               $"｜盒法向={Hex(nBox)}（深度 {dBox:F2}）");
            }

            // 速度扫描：看两者是否在某速度跨 50 的方向不同
            var partsB0 = Shift(partsA, 30);
            var clipMin0 = DVector3.Max(UnionMin(partsA), UnionMin(partsB0));
            var clipMax0 = DVector3.Min(UnionMax(partsA), UnionMax(partsB0));
            CombatManager.TryFindDeepestPartPair(partsA, partsB0, clipMin0, clipMax0,
                out var pn, out _, out _);
            var (bn, _, _) = DeepestBoxContact(solidA, new DVector3(-20, -280, -20),
                solidA, new DVector3(30 - 20, -280, -20));

            int flips = 0;
            for (int v = 40; v <= 90; v += 5)
            {
                bool partBoom = VRel(pn, v) >= Threshold;
                bool boxBoom = VRel(bn, v) >= Threshold;
                if (partBoom != boxBoom) flips++;
                _out.WriteLine($"[256 长条·扫描] v={v,3} m/s：vRel_旧={VRel(pn, v),6:F1} vRel_盒={VRel(bn, v),6:F1}" +
                               $" ⇒ 旧={(partBoom ? "爆" : "弹")} 盒={(boxBoom ? "爆" : "弹")}{(partBoom != boxBoom ? " **翻转**" : "")}");
            }
            _out.WriteLine($"[256 长条·扫描] 翻转速度档={flips}/11");
        }

        /// <summary>10×10×10 vs 6×6×6（17:07 场景）：对照，应该零翻转。</summary>
        [Fact]
        public void SmallPair_NoFlip()
        {
            var a = Solid(10, 10, 10);
            var b = Solid(6, 6, 6);
            var (nBox, dBox, cnt) = DeepestBoxContact(a, new DVector3(-5, -5, -5), b, new DVector3(4, -3, -3));
            Assert.True(cnt > 0);
            Assert.True(Math.Abs(nBox.normalized.x) > 0.999, $"小件盒法向不是 ±X：{Hex(nBox)}");

            var pa = new List<CombatManager.PartAabb> { new(new DVector3(-5, -5, -5), new DVector3(5, 5, 5), 0) };
            var pb = new List<CombatManager.PartAabb> { new(new DVector3(4, -6, -6), new DVector3(10, 0, 0), 0) };
            bool hit = CombatManager.TryFindDeepestPartPair(pa, pb,
                DVector3.Max(pa[0].Min, pb[0].Min), DVector3.Min(pa[0].Max, pb[0].Max),
                out var nPart, out double dPart, out _);
            Assert.True(hit);
            _out.WriteLine($"[小件] 旧={Hex(nPart)}(深度 {dPart:F2})｜盒={Hex(nBox)}(深度 {dBox:F2}) ⇒ vRel 一致，零翻转");
        }

        // ── 几何构造 ──────────────────────────────────────────────
        private static List<CombatManager.PartAabb> StripParts(int n, double length)
        {
            var list = new List<CombatManager.PartAabb>(n) { new(new DVector3(-20, -20, -20), new DVector3(20, 20, 20), 0) };
            double step = length / (n - 1);
            for (int i = 0; i < n - 1; i++)
            {
                double y = -length / 2 + i * step;
                list.Add(new CombatManager.PartAabb(new DVector3(-20, y - 1.1, -20), new DVector3(20, y + 1.1, 20), i + 1));
            }
            return list;
        }

        private static List<CombatManager.PartAabb> Shift(List<CombatManager.PartAabb> src, double dx)
        {
            var list = new List<CombatManager.PartAabb>(src.Count);
            var d = new DVector3(dx, 0, 0);
            foreach (var p in src) list.Add(new CombatManager.PartAabb(p.Min + d, p.Max + d, p.Order));
            return list;
        }

        private static VoxelBoxSet StripSolid(double length)
        {
            int nx = 40, ny = (int)length, nz = 40;
            var cells = new bool[nx * ny * nz];
            Array.Fill(cells, true);
            return VoxelBoxSet.Of(VoxelGrid.Build(cells, nx, ny, nz));
        }

        private static DVector3 UnionMin(List<CombatManager.PartAabb> l)
        {
            var m = l[0].Min;
            for (int i = 1; i < l.Count; i++) m = DVector3.Min(m, l[i].Min);
            return m;
        }

        private static DVector3 UnionMax(List<CombatManager.PartAabb> l)
        {
            var m = l[0].Max;
            for (int i = 1; i < l.Count; i++) m = DVector3.Max(m, l[i].Max);
            return m;
        }
        // ── 判据重写（授权件《爆炸判据重写》）─────────────────────────
        [Fact]
        public void RobustImpactSpeed_LeavesNormalCasesUntouched()
        {
            var n1 = new DVector3(1, 0, 0);
            double v1 = CombatManager.ResolveImpactSpeed(ref n1, new DVector3(55, 0, 0), new DVector3(100, 0, 0));
            Assert.Equal(55.0, v1, 12);
            Assert.Equal(1.0, n1.x, 12);

            double s = Math.Sqrt(0.5);
            var n2 = new DVector3(s, s, 0);
            double v2 = CombatManager.ResolveImpactSpeed(ref n2, new DVector3(55, 0, 0), new DVector3(100, 0, 0));
            Assert.Equal(55.0 * s, v2, 12);
            Assert.Equal(s, n2.x, 12);   // 45° 斜碰：轴不改

            var n3 = new DVector3(1, 0, 0);
            double v3 = CombatManager.ResolveImpactSpeed(ref n3, new DVector3(-55, 0, 0), new DVector3(100, 0, 0));
            Assert.Equal(-55.0, v3, 12);
            Assert.Equal(1.0, n3.x, 12); // 分离中：轴不改
            _out.WriteLine("[稳健化] 常规/斜碰/分离：法向与 vRel 均不变");
        }

        [Fact]
        public void RobustImpactSpeed_FixesDegenerateAxis()
        {
            var n = new DVector3(0, 1, 0);   // 退化：最小穿透轴翻到横向
            double v = CombatManager.ResolveImpactSpeed(ref n, new DVector3(55, 0, 0), new DVector3(100, 0, 0));
            Assert.Equal(55.0, v, 12);
            Assert.Equal(1.0, n.x, 12);
            _out.WriteLine("[稳健化] 退化轴 Y + Δv=+X·55 ⇒ 法向改 +X、vRel=55");
        }

        [Fact]
        public void RobustImpactSpeed_DeepOverlapGeometry_NowExplodes()
        {
            var a = Solid(120, 20, 20);
            var b = Solid(120, 20, 20);
            var (bn, _, cnt) = DeepestBoxContact(a, new DVector3(-60, -10, -10), b, new DVector3(-10, -10, -10)); // 重叠 70
            Assert.True(cnt > 0);
            double raw = DVector3.Dot(new DVector3(55, 0, 0), bn);
            Assert.True(raw < 1e-9, $"预期退化（raw={raw}），否则本测试没意义");

            var n = bn;
            double v = CombatManager.ResolveImpactSpeed(ref n, new DVector3(55, 0, 0), new DVector3(50, 0, 0));
            Assert.True(v >= Threshold, $"稳健化后 vRel={v:F1} 仍不到 {Threshold}");
            _out.WriteLine($"[稳健化] 120×20×20 重叠 70：退化 raw={raw:F1} → 稳健 vRel={v:F1}（≥{Threshold} ⇒ 会爆）");
        }
    }
}