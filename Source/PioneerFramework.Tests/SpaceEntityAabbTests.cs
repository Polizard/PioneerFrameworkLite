using System.Collections.Generic;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 2026-11-28：SpaceEntity 局部 AABB 复用（identity 快路径）必须与逐 part
    /// `PartGeometry.WorldAabb` 参考值逐位一致；part 移动/旋转/自身旋转都要正确失效。
    /// </summary>
    public class SpaceEntityAabbTests
    {
        private static SpacePart Part(int id, DVector3 pos, DVector3 size, DQuaternion? rot = null)
        {
            var p = new SpacePart
            {
                partId = id,
                positionShip = pos,
                boundsSizeShip = size,
            };
            if (rot.HasValue) p.rotationShip = rot.Value;
            return p;
        }

        private static SpaceEntity Entity(params SpacePart[] parts)
        {
            var e = new SpaceEntity(1, 0);
            e.SetParts(new List<SpacePart>(parts));
            return e;
        }

        private static void Reference(SpaceEntity e, out DVector3 min, out DVector3 max)
        {
            min = new DVector3(double.MaxValue, double.MaxValue, double.MaxValue);
            max = new DVector3(double.MinValue, double.MinValue, double.MinValue);
            foreach (var part in e.Parts)
            {
                PartGeometry.WorldAabb(part.positionShip, part.boundsCenterShip, part.boundsSizeShip,
                    e.Rotation, part.rotationShip, out DVector3 pMin, out DVector3 pMax);
                min = DVector3.Min(min, pMin);
                max = DVector3.Max(max, pMax);
            }
        }

        private static void AssertMatch(SpaceEntity e)
        {
            e.GetAabbSystem(out DVector3 min, out DVector3 max);
            Reference(e, out DVector3 rMin, out DVector3 rMax);
            Assert.Equal(rMin.x, min.x, 12);
            Assert.Equal(rMin.y, min.y, 12);
            Assert.Equal(rMin.z, min.z, 12);
            Assert.Equal(rMax.x, max.x, 12);
            Assert.Equal(rMax.y, max.y, 12);
            Assert.Equal(rMax.z, max.z, 12);
        }

        [Fact]
        public void CenterOffsetPart_MatchesPartLoop_AndFitsVoxelBand()
        {
            // 2026-12-20：地图件包络中心 +2.5 ⇒ 实体局部 AABB y∈[-1,6)，不是旧 50 m 的 [-25,25)。
            var p = Part(1, new DVector3(0, 0, 0), new DVector3(60, 7, 40));
            p.boundsCenterShip = new DVector3(0, 2.5, 0);
            var e = Entity(p);
            AssertMatch(e);
            Assert.True(e.TryGetLocalBounds(out DVector3 min, out DVector3 max));
            Assert.Equal(-1.0, min.y, 12);
            Assert.Equal(6.0, max.y, 12);
        }

        [Fact]
        public void IdentityParts_MatchesPartLoop()
        {
            var e = Entity(
                Part(1, new DVector3(0, 0, 0), new DVector3(10, 10, 10)),
                Part(2, new DVector3(20, 0, 0), new DVector3(2, 4, 6)));
            AssertMatch(e);
        }

        [Fact]
        public void MovePart_UpdatesLocalAabb()
        {
            var e = Entity(
                Part(1, new DVector3(0, 0, 0), new DVector3(10, 10, 10)),
                Part(2, new DVector3(20, 0, 0), new DVector3(2, 4, 6)));
            Assert.True(e.MovePart(2, new DVector3(30, 5, -2)));
            AssertMatch(e);
        }

        [Fact]
        public void RotatedEntity_FallsBackAndMatches()
        {
            var e = Entity(
                Part(1, new DVector3(0, 0, 0), new DVector3(10, 10, 10)),
                Part(2, new DVector3(20, 0, 0), new DVector3(2, 4, 6)));
            e.SetRotation(DQuaternion.AngleAxis(0.7, new DVector3(0.2, 0.5, 0.84).normalized));
            AssertMatch(e);
        }

        [Fact]
        public void PartRotation_FallsBackAndMatches()
        {
            var e = Entity(
                Part(1, new DVector3(0, 0, 0), new DVector3(10, 10, 10)),
                Part(2, new DVector3(20, 0, 0), new DVector3(2, 4, 6),
                    DQuaternion.AngleAxis(1.1, new DVector3(0.7, 0.2, 0.68).normalized)));
            AssertMatch(e);
        }

        [Fact]
        public void DestroyedPart_StillIncluded()
        {
            var a = Part(1, new DVector3(0, 0, 0), new DVector3(10, 10, 10));
            var b = Part(2, new DVector3(20, 0, 0), new DVector3(2, 4, 6));
            b.isDestroyed = true;   // B5：残骸仍参与包围盒
            var e = Entity(a, b);
            AssertMatch(e);
        }

        private static void AssertBroadphaseContainsTight(SpaceEntity e)
        {
            e.GetAabbSystem(out DVector3 tMin, out DVector3 tMax);
            e.GetBroadphaseAabb(out DVector3 bMin, out DVector3 bMax);
            const double eps = 1e-9;
            Assert.True(bMin.x <= tMin.x + eps && bMin.y <= tMin.y + eps && bMin.z <= tMin.z + eps,
                $"broadphase min 应 ≤ tight min：b=({bMin.x:F3},{bMin.y:F3},{bMin.z:F3}) t=({tMin.x:F3},{tMin.y:F3},{tMin.z:F3})");
            Assert.True(bMax.x >= tMax.x - eps && bMax.y >= tMax.y - eps && bMax.z >= tMax.z - eps,
                $"broadphase max 应 ≥ tight max：b=({bMax.x:F3},{bMax.y:F3},{bMax.z:F3}) t=({tMax.x:F3},{tMax.y:F3},{tMax.z:F3})");
        }

        [Fact]
        public void Broadphase_ContainsTight_IdentityAndRotated()
        {
            var e = Entity(
                Part(1, new DVector3(0, 0, 0), new DVector3(10, 10, 10)),
                Part(2, new DVector3(20, 0, 0), new DVector3(2, 4, 6)));
            AssertBroadphaseContainsTight(e);

            e.SetRotation(DQuaternion.AngleAxis(0.7, new DVector3(0.2, 0.5, 0.84).normalized));
            AssertBroadphaseContainsTight(e);

            e.SetRotation(DQuaternion.AngleAxis(1.9, new DVector3(0.6, 0.1, 0.79).normalized));
            AssertBroadphaseContainsTight(e);
        }

        [Fact]
        public void Broadphase_ContainsTight_WithPartRotationAndMove()
        {
            var e = Entity(
                Part(1, new DVector3(0, 0, 0), new DVector3(10, 10, 10)),
                Part(2, new DVector3(20, 0, 0), new DVector3(2, 4, 6),
                    DQuaternion.AngleAxis(1.1, new DVector3(0.7, 0.2, 0.68).normalized)));
            e.SetRotation(DQuaternion.AngleAxis(0.7, new DVector3(0.2, 0.5, 0.84).normalized));
            AssertBroadphaseContainsTight(e);

            Assert.True(e.MovePart(2, new DVector3(30, 5, -2)));
            AssertBroadphaseContainsTight(e);
        }
    }
}
