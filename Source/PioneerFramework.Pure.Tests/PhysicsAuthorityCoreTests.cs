using PioneerFramework;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// ECC-3 状态所有权纯核心：解析档权威的优先级必须与 ComputeGroupPhysics 的分支顺序一致。
    /// </summary>
    public class PhysicsAuthorityCoreTests
    {
        [Theory]
        [InlineData(false, false, false, false, false, (int)PhysicsAuthority.Physics)]
        [InlineData(true, false, false, false, false, (int)PhysicsAuthority.Landed)]
        [InlineData(false, true, false, false, false, (int)PhysicsAuthority.AnalyticTransfer)]
        [InlineData(false, false, true, true, false, (int)PhysicsAuthority.AnalyticHover)]
        [InlineData(false, false, false, false, true, (int)PhysicsAuthority.CircularOrbit)]
        [InlineData(false, false, true, false, true, (int)PhysicsAuthority.CircularOrbit)]
        [InlineData(true, true, true, true, true, (int)PhysicsAuthority.Landed)]
        [InlineData(false, true, true, true, true, (int)PhysicsAuthority.AnalyticTransfer)]
        [InlineData(false, false, true, true, true, (int)PhysicsAuthority.AnalyticHover)]
        public void Resolve_OwnershipPriority_MatchesComputeGroupPhysicsOrder(
            bool landed, bool transfer, bool hoverActive, bool hoverAnalytic, bool circular,
            int expectedValue)
        {
            var expected = (PhysicsAuthority)expectedValue;
            Assert.Equal(expected, PhysicsAuthorityCore.Resolve(landed, transfer, hoverActive, hoverAnalytic, circular));
        }

        [Fact]
        public void Resolve_PhysicalHoverIsNotAnalytic_PhysicsOwnsState()
        {
            Assert.Equal(PhysicsAuthority.Physics,
                PhysicsAuthorityCore.Resolve(false, false, hoverActive: true, hoverAnalytic: false, isCircularOrbit: false));
        }
    }
}
