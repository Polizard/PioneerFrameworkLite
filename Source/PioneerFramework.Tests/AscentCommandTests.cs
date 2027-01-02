using Xunit;

namespace PioneerFramework.Tests
{
    public class AscentCommandTests
    {
        [Fact]
        public void SteeringRefreshesDirectionWithoutRestartOrDoubleImpulse()
        {
            var g = new SpaceEntityGroup(1, 0);
            g.StartBurn(new DVector3(1, 0, 0));
            g.burnStartMass = 106800;
            g.burnComponentsInit = true;
            g.burnRadial = 1;
            g.pendingImpulse = new DVector3(0.2, 0, 0);
            RocketLaunchController.SubmitAscentCommand(g, new DVector3(0, 0.5, 0), 1.0 / 30);
            Assert.True(g.HasActiveBurn);
            Assert.False(g.burnComponentsInit);
            Assert.Equal(1.0, g.burnDirectionSystem.y, 10);
            Assert.Equal(106800.0, g.burnStartMass, 8);
            Assert.Equal(15.0, g.burnCommandAccel, 8);
            Assert.Equal(0.5, g.remainingBurnDV, 8);
            Assert.Equal(0.2, g.pendingImpulse.x, 10);
        }

        [Fact]
        public void NearMachLimitThrottlesWithoutChangingDirection()
        {
            var request = new DVector3(30, 40, 0);
            var limited = RocketLaunchController.LimitAscentImpulse(request, 1660, 340);
            Assert.Equal(19.6, limited.magnitude, 8);
            Assert.Equal(0.6, limited.normalized.x, 10);
            Assert.Equal(0.8, limited.normalized.y, 10);
            Assert.True((1660 + limited.magnitude) / 340 < 5);
            Assert.Equal(50.0, RocketLaunchController.LimitAscentImpulse(request, 100, 340).magnitude, 8);
        }

        [Fact]
        public void LocalSoundSpeedControlsCoastAndReignition()
        {
            var g = new SpaceEntityGroup(2, 0);
            var dv = new DVector3(1, 0, 0);
            g.StartBurn(dv);
            var coast = RocketLaunchController.LimitAscentImpulse(dv, 1490, 300);
            RocketLaunchController.SubmitAscentCommand(g, coast, 2);
            Assert.False(g.HasActiveBurn);
            var resume = RocketLaunchController.LimitAscentImpulse(dv, 1490, 340);
            RocketLaunchController.SubmitAscentCommand(g, resume, 2);
            Assert.True(g.HasActiveBurn);
            Assert.Equal(0.5, g.burnCommandAccel, 8);
        }
    }
}
