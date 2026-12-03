using PioneerFramework.Combat;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// P1-1 headless 分派测试（2026-11-28）：不依赖游戏/Unity，只喂布尔与盒，
    /// 钉死 `CheckShipCollisions` 的三条路：双方网格→体素；宿主未就绪→本步跳过；永久无网格→组盒回退。
    /// 旧窄相已删除，这三条就是生产全集。
    /// </summary>
    public class NoGridCollisionDispatchTests
    {
        [Fact]
        public void BothGrids_IsVoxel()
        {
            Assert.Equal(CombatManager.ShipCollisionPath.Voxel,
                CombatManager.ClassifyShipCollisionPath(true, true, false, false));
        }

        [Fact]
        public void BothGrids_WinsOverPending()
        {
            // 生产顺序：网格判定在前；宿主已挂但本 tick 指纹未同步时仍走体素，不吃 pending。
            Assert.Equal(CombatManager.ShipCollisionPath.Voxel,
                CombatManager.ClassifyShipCollisionPath(true, true, true, true));
        }

        [Fact]
        public void PermanentNoGrid_IsGroupFallback()
        {
            Assert.Equal(CombatManager.ShipCollisionPath.NoGridGroupFallback,
                CombatManager.ClassifyShipCollisionPath(false, false, false, false));
        }

        [Fact]
        public void MixedGridAndNoGrid_IsVoxelBox()
        {
            // 2026-11-29：单侧有网格、另一侧永久无网格 ⇒ 体素×单盒（不再直接组盒）。
            Assert.Equal(CombatManager.ShipCollisionPath.VoxelBox,
                CombatManager.ClassifyShipCollisionPath(true, false, false, false));
            Assert.Equal(CombatManager.ShipCollisionPath.VoxelBox,
                CombatManager.ClassifyShipCollisionPath(false, true, false, false));
            // 无网格侧 pending 不影响：它没有宿主，但 part 列表是现成的。
            Assert.Equal(CombatManager.ShipCollisionPath.VoxelBox,
                CombatManager.ClassifyShipCollisionPath(true, false, false, true));
            Assert.Equal(CombatManager.ShipCollisionPath.VoxelBox,
                CombatManager.ClassifyShipCollisionPath(false, true, true, false));
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void PendingHost_IsSkipped(bool pendingA, bool pendingB)
        {
            Assert.Equal(CombatManager.ShipCollisionPath.PendingHost,
                CombatManager.ClassifyShipCollisionPath(false, false, pendingA, pendingB));
        }

        [Fact]
        public void GroupFallback_XAxis_ContactMatchesAabbOverlap()
        {
            // A=[-5,5]^3，B=[3,13]×[-5,5]×[-5,5]：X 重叠 2m，Y/Z 10m ⇒ 法线 +X、深度 2、点 (4,0,0)。
            bool hit = CombatManager.TryBuildGroupFallbackContact(
                new DVector3(-5, -5, -5), new DVector3(5, 5, 5),
                new DVector3(3, -5, -5), new DVector3(13, 5, 5),
                new DVector3(0, 0, 0), new DVector3(8, 0, 0),
                out DVector3 n, out DVector3 p, out double depth);
            Assert.True(hit);
            Assert.Equal(1.0, n.x, 12);
            Assert.Equal(0.0, n.y, 12);
            Assert.Equal(0.0, n.z, 12);
            Assert.Equal(2.0, depth, 12);
            Assert.Equal(4.0, p.x, 12);
            Assert.Equal(0.0, p.y, 12);
            Assert.Equal(0.0, p.z, 12);
        }

        [Fact]
        public void GroupFallback_YAxis_ContactMatchesAabbOverlap()
        {
            bool hit = CombatManager.TryBuildGroupFallbackContact(
                new DVector3(-5, -5, -5), new DVector3(5, 5, 5),
                new DVector3(-5, 3, -5), new DVector3(5, 13, 5),
                new DVector3(0, 0, 0), new DVector3(0, 8, 0),
                out DVector3 n, out DVector3 p, out double depth);
            Assert.True(hit);
            Assert.Equal(0.0, n.x, 12);
            Assert.Equal(1.0, n.y, 12);
            Assert.Equal(2.0, depth, 12);
            Assert.Equal(0.0, p.x, 12);
            Assert.Equal(4.0, p.y, 12);
        }

        [Fact]
        public void GroupFallback_Separated_ReturnsFalse()
        {
            bool hit = CombatManager.TryBuildGroupFallbackContact(
                new DVector3(-5, -5, -5), new DVector3(5, 5, 5),
                new DVector3(6, -5, -5), new DVector3(16, 5, 5),
                new DVector3(0, 0, 0), new DVector3(11, 0, 0),
                out _, out _, out _);
            Assert.False(hit);
        }
    }
}
