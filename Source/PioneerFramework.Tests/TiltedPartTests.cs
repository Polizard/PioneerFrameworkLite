using System;
using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **倾斜安装件专项**（2026-12-11，tests-only）。
    ///
    /// 两个独立问题：
    ///   1. `GetLocalBounds` 用未旋转的 `positionShip ± half`，倾斜件在局部 AABB 窄轴方向被低估；
    ///      射弹/激光的 slab 粗筛可能直接 miss（`TraceEntityParts` 根本不执行）。
    ///   2. CCD 只用 AABB：倾斜长杆的 AABB 是“大方块”，目标沿杆的斜向走时会被**过早停住**（假阳性）；
    ///      旋转时则可能早/晚不定。part-level OBB sweep 才能对。
    ///
    /// 生产零改动；只测现状与原型。
    /// </summary>
    public class TiltedPartTests
    {
        private readonly ITestOutputHelper _out;
        public TiltedPartTests(ITestOutputHelper output) => _out = output;

        private const double Hx = 10, Hy = 200, Hz = 10;
        private static readonly DQuaternion Tilt = DQuaternion.AngleAxis(Math.PI / 4, new DVector3(0, 0, 1));
        private static readonly DVector3 Half = new(Hx, Hy, Hz);
        private static readonly DVector3 BHalf = new(1, 1, 1);

        private static SpaceEntity MakeShip()
        {
            var entity = new SpaceEntity(1, 2)
            {
                GroupId = 1,
                IsCollidable = true,
                IsMovable = true,
                IsAffectedByGravity = false,
                HasMap = false,
                CanInteract = false,
            };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            var part = new SpacePart
            {
                partId = 1,
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2 * Hx, 2 * Hy, 2 * Hz),
                rotationShip = Tilt,
            };
            entity.SetParts(new List<SpacePart> { part });
            return entity;
        }

        [Fact]
        public void TiltedCoarseBounds_Hits_AfterFix()
        {
            var e = MakeShip();
            e.GetLocalBounds(out DVector3 localMin, out DVector3 localMax);
            Assert.True(e.GetPartAabbSystem(0, out DVector3 partMin, out DVector3 partMax));

            var rayA = new DVector3(140, -300, 0);
            var rayB = new DVector3(140, 300, 0);

            bool localHit = CombatGrid.RaySlabIntersection(rayA, rayB, localMin, localMax,
                out _, out _, out _);
            bool partAabbHit = CombatGrid.RaySlabIntersection(rayA, rayB, partMin, partMax,
                out _, out _, out _);

            // 实际 OBB：把射线转到件局部，再对 ±half 做 slab
            DQuaternion inv = DQuaternion.Inverse(Tilt);
            DVector3 l0 = DVector3.Rotate(rayA, inv);
            DVector3 l1 = DVector3.Rotate(rayB, inv);
            bool actualHit = CombatGrid.RaySlabIntersection(l0, l1, -Half, Half,
                out _, out _, out _);

            _out.WriteLine($"[TILT] GetLocalBounds x∈[{localMin.x:F1},{localMax.x:F1}] y∈[{localMin.y:F1},{localMax.y:F1}]");
            _out.WriteLine($"[TILT] GetPartAabb  x∈[{partMin.x:F1},{partMax.x:F1}] y∈[{partMin.y:F1},{partMax.y:F1}]");
            _out.WriteLine($"[TILT] 射线 x=140 沿 Y：localHit={localHit} partAabbHit={partAabbHit} actualObbHit={actualHit}");

            // 修复前 localHit=False（漏检）；修复后必须 True。
            Assert.True(localHit, "TILT：修复后 GetLocalBounds 必须覆盖倾斜件");
            Assert.True(partAabbHit, "TILT：GetPartAabbSystem 应覆盖这条射线");
            Assert.True(actualHit, "TILT：射线实际应命中倾斜 OBB");
        }

        [Fact]
        public void TiltedAabbCcd_EarlyStop_And_PartSweep()
        {
            var aMin = new DVector3(-Hx, -Hy, -Hz);
            var aMax = new DVector3(Hx, Hy, Hz);
            PartGeometry.WorldAabb(DVector3.zero, new DVector3(2 * Hx, 2 * Hy, 2 * Hz),
                DQuaternion.identity, Tilt, out aMin, out aMax);

            // 目标沿 X 从 -300 到 +300，y=100；倾斜杆的“斜线”在 y=100 处 x≈100。
            var prev = new DVector3(-300, 100, 0);
            var cur = new DVector3(300, 100, 0);

            bool hit = CombatManager.TryComputeTunneledStopWithNormal(prev, cur,
                -BHalf, BHalf, aMin, aMax, out DVector3 stop, out _);

            bool HitAt(double t)
            {
                var b = prev + (cur - prev) * t;
                return PartGeometry.ObbObbSat(DVector3.zero, Half, Tilt, b, BHalf,
                    DQuaternion.identity, out _, out _, out _);
            }

            double prevT = 0;
            bool found = false;
            double first = 0;
            const int n = 200000;
            for (int i = 1; i <= n; i++)
            {
                double t = i / (double)n;
                if (!HitAt(t)) { prevT = t; continue; }
                first = t; found = true; break;
            }
            Assert.True(found, "TILT-B7：真值没找到首触");

            double lo = prevT, hi = first;
            for (int k = 0; k < 40; k++)
            {
                double mid = (lo + hi) * 0.5;
                if (HitAt(mid)) hi = mid; else lo = mid;
            }
            double truthT = hi;
            double truthX = prev.x + (cur.x - prev.x) * truthT;
            double stopX = stop.x;
            double err = stopX - truthX;

            int samples = 64;
            prevT = 0; first = 0; found = false;
            for (int i = 1; i <= samples; i++)
            {
                double t = i / (double)samples;
                if (!HitAt(t)) { prevT = t; continue; }
                first = t; found = true; break;
            }
            Assert.True(found, "TILT-B7：扫掠没找到首触");
            lo = prevT; hi = first;
            for (int k = 0; k < 40; k++)
            {
                double mid = (lo + hi) * 0.5;
                if (HitAt(mid)) hi = mid; else lo = mid;
            }
            double sweptX = prev.x + (cur.x - prev.x) * hi;
            double sweptErr = sweptX - truthX;

            _out.WriteLine($"[TILT-B7] 真值首触 x={truthX:F3}；现状 AABB hit={hit} stopX={stopX:F3} 误差={err:F3} m（负=早停）");
            _out.WriteLine($"[TILT-B7] part-level 64 采样 x={sweptX:F3} 误差={sweptErr:F3} m");

            Assert.True(hit);
            Assert.True(Math.Abs(err) > 1.0, "TILT-B7：现状误差应 >1 m（否则台架失效）");
            Assert.True(Math.Abs(sweptErr) <= 0.001, $"TILT-B7：part 扫掠误差 {sweptErr:F3} m（>1 mm）");
        }
    }
}
