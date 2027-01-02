using System;
using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 2026-11-29：体素×单盒（无网格船 part box）生产入口。
    /// 验证 网格局部系 → 世界系 的 Point/Normal 变换、A→B 法线翻转、LocalOffset 口径。
    /// </summary>
    public class VoxelBoxMixedTests
    {
        private const int VoxelGroupId = -990201, BoxGroupId = -990202, EntityId = 990203;

        private static VoxelGrid Slab(int nx, int ny, int nz)
        {
            var cells = new bool[nx * ny * nz];
            for (int i = 0; i < cells.Length; i++) cells[i] = true;
            return VoxelGrid.Build(cells, nx, ny, nz);
        }

        private static SpaceEntityGroup Group(int id)
        {
            var g = new SpaceEntityGroup(id, 0);
            g.CurrentOrbit.rotation = DQuaternion.identity;
            return g;
        }

        private static SpaceGameComp SpaceWithBox(double z)
        {
            var sg = new SpaceGameComp(null);
            var part = new SpacePart
            {
                partId = 1,
                positionShip = new DVector3(0, 0, z),
                boundsSizeShip = new DVector3(2, 2, 2),
                hp = 100f,
            };
            var entity = new SpaceEntity(EntityId);
            entity.SetParts(new List<SpacePart> { part }, false);
            entity.SetRotation(DQuaternion.identity);
            var dict = (Dictionary<int, SpaceEntity>)AccessTools
                .Field(typeof(SpaceGameComp), "entities").GetValue(sg);
            dict[EntityId] = entity;
            return sg;
        }

        private static void Run(bool voxelIsA, out bool handled, out List<CollisionContactPoint> sink)
        {
            var voxelGroup = Group(voxelIsA ? VoxelGroupId : BoxGroupId);
            var boxGroup = Group(voxelIsA ? BoxGroupId : VoxelGroupId);
            boxGroup.GetEntityIds().Add(EntityId);
            var sg = SpaceWithBox(1.5);
            var grid = Slab(10, 10, 2);
            sink = new List<CollisionContactPoint>(8);
            try
            {
                VoxelPartRegistry.Attach(voxelGroup.GroupId,
                    new VoxelPart { Grid = grid, LocalOffset = new DVector3(-5, -5, -1) });

                handled = voxelIsA
                    ? CombatManager.TryCollectVoxelBoxContactsForAcceptance(voxelGroup, boxGroup,
                        DVector3.zero, DVector3.zero, sg, sink)
                    : CombatManager.TryCollectVoxelBoxContactsForAcceptance(boxGroup, voxelGroup,
                        DVector3.zero, DVector3.zero, sg, sink);
            }
            finally
            {
                VoxelPartRegistry.Detach(voxelGroup.GroupId);
            }
        }

        [Fact]
        public void VoxelIsA_NormalIsAPlusZ()
        {
            Run(voxelIsA: true, out bool handled, out var sink);
            Assert.True(handled);
            Assert.NotEmpty(sink);
            var c = sink[0];
            for (int i = 1; i < sink.Count; i++) if (sink[i].Penetration > c.Penetration) c = sink[i];
            Assert.True(c.Normal.z > 0.99, $"法线应为 A→B=+Z，实际 ({c.Normal.x:F3},{c.Normal.y:F3},{c.Normal.z:F3})");
            Assert.Equal(0.5, c.Penetration, 6);
            Assert.InRange(c.Point.z, 0.5, 1.5);
        }

        [Fact]
        public void VoxelIsB_NormalFlipsBackToAtoB()
        {
            Run(voxelIsA: false, out bool handled, out var sink);
            Assert.True(handled);
            Assert.NotEmpty(sink);
            var c = sink[0];
            for (int i = 1; i < sink.Count; i++) if (sink[i].Penetration > c.Penetration) c = sink[i];
            // 体素是 B；查询原始法线 B→A=+Z，生产必须翻成 A→B=−Z。
            Assert.True(c.Normal.z < -0.99, $"法线应为 A→B=−Z，实际 ({c.Normal.x:F3},{c.Normal.y:F3},{c.Normal.z:F3})");
            Assert.Equal(0.5, c.Penetration, 6);
        }

        [Fact]
        public void FarBox_HandledButNoContact()
        {
            var voxelGroup = Group(VoxelGroupId);
            var boxGroup = Group(BoxGroupId);
            boxGroup.GetEntityIds().Add(EntityId);
            var sg = SpaceWithBox(100.0);
            var grid = Slab(10, 10, 2);
            var sink = new List<CollisionContactPoint>(8);
            try
            {
                VoxelPartRegistry.Attach(VoxelGroupId,
                    new VoxelPart { Grid = grid, LocalOffset = new DVector3(-5, -5, -1) });
                bool handled = CombatManager.TryCollectVoxelBoxContactsForAcceptance(
                    voxelGroup, boxGroup, DVector3.zero, DVector3.zero, sg, sink);
                Assert.True(handled);       // 接管；零接触 ⇒ 调用方 continue
                Assert.Empty(sink);
            }
            finally
            {
                VoxelPartRegistry.Detach(VoxelGroupId);
            }
        }
    }
}
