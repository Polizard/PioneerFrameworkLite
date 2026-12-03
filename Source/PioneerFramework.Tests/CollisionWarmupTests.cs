using PioneerFramework.Combat;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 加载期碰撞预热闸门（2026-11-28 P4）：只断言不抛异常。
    /// 从 `CollisionPlanValidationBench` 迁出，保证旧 bench 归档后仍有这条闸门。
    /// </summary>
    public class CollisionWarmupTests
    {
        [Fact]
        public void WarmupCollisionPaths_Voxel_DoesNotThrow()
        {
            CombatManager.WarmupCollisionPaths();
        }
    }
}
