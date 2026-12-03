using System;
using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 生产入口 + `LocalOffset` 的端到端对拍（2026-11-28）：走 `CombatManager.TryCollectVoxelContacts`
    /// 的真实分派（不是 `VoxelBoxCollision` 直调），验证注册表 → 偏移换算 → SAT → 接触点。
    /// 与游戏内「宿主接线」验收用例同一套几何/判据。
    /// </summary>
    public class VoxelHostPathTests
    {
        private const int GaId = -990101, GbId = -990102;

        private static VoxelGrid Slab(int n)
        {
            var cells = new bool[n * n * n];
            for (int i = 0; i < cells.Length; i++) cells[i] = true;
            return VoxelGrid.Build(cells, n, n, n);
        }

        private static SpaceEntityGroup Group(int id)
        {
            var g = new SpaceEntityGroup(id, 0);
            g.CurrentOrbit.rotation = DQuaternion.identity;
            return g;
        }

        [Fact]
        public void ProductionEntry_ResolvesContact_ThroughRegistryAndOffset()
        {
            var a = Slab(10);
            var b = Slab(10);
            var ga = Group(GaId);
            var gb = Group(GbId);
            var sink = new List<CollisionContactPoint>(8);

            try
            {
                // 两块 10 m 板：偏移 −5 ⇒ 世界 [−5,5]；B 原点 9.5 ⇒ [4.5,14.5] ⇒ x 向重叠 0.5
                VoxelPartRegistry.Attach(GaId, new VoxelPart { Grid = a, LocalOffset = new DVector3(-5, -5, -5) });
                VoxelPartRegistry.Attach(GbId, new VoxelPart { Grid = b, LocalOffset = new DVector3(-5, -5, -5) });

                bool hit = CombatManager.TryCollectVoxelContactsForAcceptance(ga, gb, DVector3.zero, new DVector3(9.5, 0, 0), sink);
                Assert.True(hit);
                Assert.NotEmpty(sink);

                var c = sink[0];
                for (int i = 1; i < sink.Count; i++) if (sink[i].Penetration > c.Penetration) c = sink[i];
                Assert.True(c.Normal.x > 0.99, $"法向应为 A→B=+X，实际 ({c.Normal.x:F3},{c.Normal.y:F3},{c.Normal.z:F3})");
                Assert.Equal(0.5, c.Penetration, 6);
                Assert.InRange(c.Point.x, 4.0, 5.5);

                // LocalOffset 不变性：偏移 +100 / 位置 −100 ⇒ 世界几何不变 ⇒ 接触点逐位相同
                VoxelPartRegistry.Attach(GaId, new VoxelPart { Grid = a, LocalOffset = new DVector3(95, -5, -5) });
                VoxelPartRegistry.Attach(GbId, new VoxelPart { Grid = b, LocalOffset = new DVector3(95, -5, -5) });
                var sink2 = new List<CollisionContactPoint>(8);
                bool hit2 = CombatManager.TryCollectVoxelContactsForAcceptance(ga, gb,
                    new DVector3(-100, 0, 0), new DVector3(9.5 - 100, 0, 0), sink2);

                Assert.True(hit2);
                Assert.Equal(sink.Count, sink2.Count);
                var c2 = sink2[0];
                for (int i = 1; i < sink2.Count; i++) if (sink2[i].Penetration > c2.Penetration) c2 = sink2[i];
                Assert.Equal(c.Penetration, c2.Penetration, 12);
                Assert.Equal(c.Point.x, c2.Point.x, 9);

                // 远处：仍接管（true），但 0 接触
                bool far = CombatManager.TryCollectVoxelContactsForAcceptance(ga, gb, DVector3.zero, new DVector3(300, 0, 0), sink);
                Assert.True(far);
                Assert.Empty(sink);
            }
            finally
            {
                VoxelPartRegistry.Detach(GaId);
                VoxelPartRegistry.Detach(GbId);
            }
        }
    }
}
