using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 2026-11-29：精确 part 窄相恢复（BVH + 15 轴 SAT）的核心 headless 判据。
    /// 只测 `PartAabb` → BVH → 接触；Group/体素/Warmup 由生产集成测试覆盖。
    /// </summary>
    public class ExactNarrowphaseTests
    {
        private static List<CombatManager.PartAabb> Boxes(params (DVector3 min, DVector3 max)[] boxes)
        {
            var list = new List<CombatManager.PartAabb>(boxes.Length);
            for (int i = 0; i < boxes.Length; i++)
                list.Add(new CombatManager.PartAabb(boxes[i].min, boxes[i].max, i));
            return list;
        }

        [Fact]
        public void AabbOverlap_ProducesXContact()
        {
            var a = Boxes((new DVector3(-5, -5, -5), new DVector3(5, 5, 5)));
            var b = Boxes((new DVector3(3, -5, -5), new DVector3(13, 5, 5)));
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectExactContactsForTest(a, b,
                new DVector3(-5, -5, -5), new DVector3(13, 5, 5), sink);

            Assert.NotEmpty(sink);
            var c = sink[0];
            for (int i = 1; i < sink.Count; i++) if (sink[i].Penetration > c.Penetration) c = sink[i];
            Assert.Equal(1.0, c.Normal.x, 12);
            Assert.Equal(2.0, c.Penetration, 12);
            Assert.Equal(4.0, c.Point.x, 12);
        }

        [Fact]
        public void ObbPath_45Degrees_StillProducesPositiveContact()
        {
            var a = new List<CombatManager.PartAabb>
            {
                new(new DVector3(0, 0, 0), new DVector3(2, 2, 2),
                    DQuaternion.AngleAxis(0.7853981633974483, new DVector3(0, 0, 1)),
                    new DVector3(2, 2, 2), 0),
            };
            var b = new List<CombatManager.PartAabb>
            {
                new(new DVector3(2.5, 0, 0), new DVector3(2, 2, 2),
                    DQuaternion.identity, new DVector3(2, 2, 2), 1),
            };
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectExactContactsForTest(a, b,
                new DVector3(-3, -3, -3), new DVector3(5, 3, 3), sink);

            Assert.NotEmpty(sink);
            for (int i = 0; i < sink.Count; i++)
            {
                Assert.True(sink[i].Penetration > 0);
                double len = sink[i].Normal.magnitude;
                Assert.InRange(len, 0.999, 1.001);
            }
        }

        [Fact]
        public void LocalRelative_SphereVsBox_UsesAnalyticContact()
        {
            var a = new List<CombatManager.PartLocal>
            {
                new(new DVector3(1.5, 0, 0), new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                    DQuaternion.identity, false, InertiaTensor.Shape.Sphere, 0),
            };
            var b = new List<CombatManager.PartLocal>
            {
                new(DVector3.zero, new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 1),
            };
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectLocalExactForTest(a, b,
                DQuaternion.identity, DVector3.zero,
                DVector3.zero, DQuaternion.identity, sink);

            Assert.NotEmpty(sink);
            var c = sink[0];
            Assert.Equal(-1.0, c.Normal.x, 12);
            Assert.Equal(0.5, c.Penetration, 12);
            Assert.Equal(1.0, c.Point.x, 12);
        }

        [Fact]
        public void LocalRelative_CylinderVsBox_UsesAnalyticContact()
        {
            var a = new List<CombatManager.PartLocal>
            {
                new(new DVector3(0, 0, 2.5), new DVector3(1, 1, 2), new DVector3(1, 1, 2),
                    DQuaternion.identity, false, InertiaTensor.Shape.Cylinder, 0),
            };
            var b = new List<CombatManager.PartLocal>
            {
                new(DVector3.zero, new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 1),
            };
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectLocalExactForTest(a, b,
                DQuaternion.identity, DVector3.zero,
                DVector3.zero, DQuaternion.identity, sink);

            Assert.NotEmpty(sink);
            var c = sink[0];
            Assert.Equal(-1.0, c.Normal.z, 12);
            Assert.Equal(0.5, c.Penetration, 12);
            Assert.Equal(1.0, c.Point.z, 12);
        }

        [Fact]
        public void LocalRelative_SphereVsCylinder_UsesAnalyticContact()
        {
            var a = new List<CombatManager.PartLocal>
            {
                new(new DVector3(0, 0, 2.5), new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                    DQuaternion.identity, false, InertiaTensor.Shape.Sphere, 0),
            };
            var b = new List<CombatManager.PartLocal>
            {
                new(DVector3.zero, new DVector3(1, 1, 2), new DVector3(1, 1, 2),
                    DQuaternion.identity, false, InertiaTensor.Shape.Cylinder, 1),
            };
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectLocalExactForTest(a, b,
                DQuaternion.identity, DVector3.zero,
                DVector3.zero, DQuaternion.identity, sink);

            Assert.NotEmpty(sink);
            var c = sink[0];
            Assert.Equal(0.0, c.Normal.x, 12);
            Assert.Equal(0.0, c.Normal.y, 12);
            Assert.Equal(-1.0, c.Normal.z, 12);
            Assert.Equal(0.5, c.Penetration, 12);
            Assert.Equal(1.5, c.Point.z, 12);
        }

        [Fact]
        public void LocalRelative_CylinderVsCylinder_UsesAnalyticContact()
        {
            var a = new List<CombatManager.PartLocal>
            {
                new(DVector3.zero, new DVector3(1, 1, 2), new DVector3(1, 1, 2),
                    DQuaternion.identity, false, InertiaTensor.Shape.Cylinder, 0),
            };
            var b = new List<CombatManager.PartLocal>
            {
                new(new DVector3(1.5, 0, 0), new DVector3(1, 1, 2), new DVector3(1, 1, 2),
                    DQuaternion.identity, false, InertiaTensor.Shape.Cylinder, 1),
            };
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectLocalExactForTest(a, b,
                DQuaternion.identity, DVector3.zero,
                DVector3.zero, DQuaternion.identity, sink);

            Assert.NotEmpty(sink);
            var c = sink[0];
            Assert.Equal(1.0, c.Normal.x, 12);
            Assert.Equal(0.5, c.Penetration, 12);
            Assert.Equal(1.0, c.Point.x, 12);
            Assert.Equal(0.0, c.Point.z, 12);
        }

        [Fact]
        public void Separated_NoContacts()
        {
            var a = Boxes((new DVector3(-5, -5, -5), new DVector3(5, 5, 5)));
            var b = Boxes((new DVector3(100, -5, -5), new DVector3(110, 5, 5)));
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectExactContactsForTest(a, b,
                new DVector3(-5, -5, -5), new DVector3(110, 5, 5), sink);
            Assert.Empty(sink);
        }

        [Fact]
        public void LocalRelative_AabbTransformProducesWorldContact()
        {
            var a = new List<CombatManager.PartLocal>
            {
                new(new DVector3(0, 0, 0), new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
            };
            var b = new List<CombatManager.PartLocal>
            {
                new(new DVector3(3, 0, 0), new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
            };
            var sink = new List<CollisionContactPoint>(8);
            // B 局部 → A 局部：平移 -2.5 ⇒ B 中心 0.5，A/B 在 X 上重叠 1.5；世界 pa=0/rotA=identity。
            CombatManager.CollectLocalExactForTest(a, b,
                DQuaternion.identity, new DVector3(-2.5, 0, 0),
                DVector3.zero, DQuaternion.identity, sink);

            Assert.NotEmpty(sink);
            var c = sink[0];
            for (int i = 1; i < sink.Count; i++) if (sink[i].Penetration > c.Penetration) c = sink[i];
            Assert.Equal(1.0, c.Normal.x, 12);
            Assert.Equal(1.5, c.Penetration, 12);
            Assert.Equal(0.25, c.Point.x, 12);
        }

        [Fact]
        public void LocalRelative_Rotated_NoNaN()
        {
            var a = new List<CombatManager.PartLocal>
            {
                new(DVector3.zero, new DVector3(2, 2, 2), new DVector3(2, 2, 2),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
            };
            var b = new List<CombatManager.PartLocal>
            {
                new(new DVector3(3, 0, 0), new DVector3(2, 2, 2), new DVector3(2, 2, 2),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
            };
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectLocalExactForTest(a, b,
                DQuaternion.AngleAxis(0.6, new DVector3(0, 0, 1)),
                new DVector3(-2.8, 0, 0), DVector3.zero, DQuaternion.identity, sink);

            Assert.NotEmpty(sink);
            for (int i = 0; i < sink.Count; i++)
            {
                Assert.True(sink[i].Penetration > 0);
                Assert.InRange(sink[i].Normal.magnitude, 0.999, 1.001);
            }
        }
    }
}
