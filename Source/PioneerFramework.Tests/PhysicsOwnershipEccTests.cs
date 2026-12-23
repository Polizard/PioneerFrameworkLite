using System;
using PioneerFramework.Celestial;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// ECC-3 状态所有权/RequirePhysics 定向测试：
    /// 解析档退出必须在调用方给的同一 tick 物化；只物化权威模式，旧投影不得复活。
    /// </summary>
    public class PhysicsOwnershipEccTests
    {
        private static SpaceEntityGroup Ship(CelestialSurfaceConsumerTests.Fixture f, double altitude = 200_000.0)
        {
            var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + altitude, 0.2, 0.7, 0, 0).pos;
            var local = DVector3.Rotate(fixedPoint, f.Orientation);
            var offset = f.Manager.BodyFrameOffset(f.Handle, 0.6);
            return new SpaceEntityGroup(f.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = f.Handle,
                IsActive = true,
                IsMovable = true,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)(offset.Position + local),
                    velocitySystem = (SystemVec3)offset.Velocity,
                },
            };
        }

        [Fact]
        public void RequirePhysics_Circular_MaterializesAtTick_AndPreserveFlagIsHonored()
        {
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            const double t = 0.6;

            var a = Ship(f);
            a.EnterCircularOrbit(0, 0.6, f.Handle);
            Assert.True(a.IsCircularOrbit);
            DVector3 expectedPos = a.GetCircularPositionAtTick(t);
            DVector3 expectedVel = a.GetCircularVelocityAtTick(t);
            a.CurrentOrbit.positionSystem = (SystemVec3)new DVector3(-1, -2, -3);
            a.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-4, -5, -6);
            Assert.True(a.RequirePhysics(t, "test circular"));
            Assert.False(a.IsCircularOrbit);
            Assert.Equal(expectedPos.x, a.CurrentOrbit.positionSystem.v.x, 8);
            Assert.Equal(expectedPos.y, a.CurrentOrbit.positionSystem.v.y, 8);
            Assert.Equal(expectedPos.z, a.CurrentOrbit.positionSystem.v.z, 8);
            Assert.Equal(expectedVel.x, a.CurrentOrbit.velocitySystem.v.x, 8);
            Assert.Equal(expectedVel.y, a.CurrentOrbit.velocitySystem.v.y, 8);
            Assert.Equal(expectedVel.z, a.CurrentOrbit.velocitySystem.v.z, 8);
            Assert.False(a.HasOrbitKeeping);

            var b = Ship(f);
            b.EnterCircularOrbit(0, 0.6, f.Handle);
            Assert.True(b.HasOrbitKeeping);
            Assert.True(b.RequirePhysics(t, "test maneuver", preserveOrbitKeeping: true));
            Assert.False(b.IsCircularOrbit);
            Assert.True(b.HasOrbitKeeping);
            Assert.Contains(f.Handle, b.orbitKeepingWhitelist);
        }

        [Fact]
        public void RequirePhysics_TransferWinsOverStaleCircular_AndClearsAllProjections()
        {
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            var g = Ship(f);
            g.EnterCircularOrbit(0, 0.6, f.Handle);

            DVector3 from = new(1.0e7, 2.0e6, 3.0e6);
            DVector3 to = new(1.2e7, 2.5e6, 4.0e6);
            g.transferFromPos = from;
            g.transferFromVel = DVector3.zero;
            g.transferToPos = to;
            g.transferToVel = DVector3.zero;
            g.transferStartTick = 0.6;
            g.transferDuration = 10.0;
            g.transferActive = true;

            const double t = 3.6;
            const double u = 0.3;
            DVector3 expectedPos = AnalyticTransferCore.PositionAt(from, to, u);
            DVector3 expectedVel = AnalyticTransferCore.VelocityAt(from, to, u, 10.0);
            Assert.True(g.RequirePhysics(t, "test transfer"));
            Assert.False(g.transferActive);
            Assert.False(g.IsCircularOrbit);
            Assert.False(g.HasOrbitKeeping);
            Assert.Equal(expectedPos.x, g.CurrentOrbit.positionSystem.v.x, 8);
            Assert.Equal(expectedPos.y, g.CurrentOrbit.positionSystem.v.y, 8);
            Assert.Equal(expectedPos.z, g.CurrentOrbit.positionSystem.v.z, 8);
            Assert.Equal(expectedVel.x, g.CurrentOrbit.velocitySystem.v.x, 8);
            Assert.Equal(expectedVel.y, g.CurrentOrbit.velocitySystem.v.y, 8);
            Assert.Equal(expectedVel.z, g.CurrentOrbit.velocitySystem.v.z, 8);
        }

        [Fact]
        public void RequirePhysics_AnalyticHover_MaterializesAtTick_AndDowngradesToPhysicalTier()
        {
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            var g = Ship(f);
            const double lat = 0.2, lon = 0.7, alt = 100.0, t = 0.6;
            g.hoverActive = true;
            g.hoverAnalytic = true;
            g.hoverLatRad = lat;
            g.hoverLonRad0 = lon;
            g.hoverAltitudeMeters = alt;
            var body = f.Manager.GetBodyById(f.Handle);
            var expected = Launch.GetSurfaceState.HoverState(f.Manager, f.Handle, body.radius, lat, lon, alt, t);
            g.CurrentOrbit.positionSystem = (SystemVec3)new DVector3(-1, -2, -3);
            g.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-4, -5, -6);

            Assert.True(g.RequirePhysics(t, "test hover"));
            Assert.True(g.hoverActive);
            Assert.False(g.hoverAnalytic);
            Assert.Equal(expected.Position.x, g.CurrentOrbit.positionSystem.v.x, 8);
            Assert.Equal(expected.Position.y, g.CurrentOrbit.positionSystem.v.y, 8);
            Assert.Equal(expected.Position.z, g.CurrentOrbit.positionSystem.v.z, 8);
            Assert.Equal(expected.Velocity.x, g.CurrentOrbit.velocitySystem.v.x, 8);
            Assert.Equal(expected.Velocity.y, g.CurrentOrbit.velocitySystem.v.y, 8);
            Assert.Equal(expected.Velocity.z, g.CurrentOrbit.velocitySystem.v.z, 8);
        }

        [Fact]
        public void RequirePhysics_Landed_MaterializesAtTick_AndClearsLandedProjection()
        {
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            var g = Ship(f, altitude: 0.0);
            double omega = Launch.GetSurfaceState.RotationOmega(f.Manager, f.Handle);
            DVector3 fixedPos = SurfaceFrame.EciToFixed(g.CurrentOrbit.positionSystem.v, omega, 0.6);
            g.landed = true;
            g.landedFixedX = fixedPos.x;
            g.landedFixedY = fixedPos.y;
            g.landedFixedZ = fixedPos.z;
            g.exemptPlanetCollision = true;

            const double t = 0.6;
            DVector3 expectedPos = SurfaceFrame.FixedToEci(fixedPos, omega, t);
            DVector3 expectedVel = SurfaceFrame.SurfaceVelocity(expectedPos, omega);
            g.CurrentOrbit.positionSystem = (SystemVec3)new DVector3(-1, -2, -3);
            g.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-4, -5, -6);
            Assert.True(g.RequirePhysics(t, "test landed"));
            Assert.False(g.landed);
            Assert.False(g.exemptPlanetCollision);
            Assert.Equal(0.0, g.landedFixedX);
            Assert.Equal(0.0, g.landedFixedY);
            Assert.Equal(0.0, g.landedFixedZ);
            Assert.Equal(expectedPos.x, g.CurrentOrbit.positionSystem.v.x, 8);
            Assert.Equal(expectedPos.y, g.CurrentOrbit.positionSystem.v.y, 8);
            Assert.Equal(expectedPos.z, g.CurrentOrbit.positionSystem.v.z, 8);
            Assert.Equal(expectedVel.x, g.CurrentOrbit.velocitySystem.v.x, 8);
            Assert.Equal(expectedVel.y, g.CurrentOrbit.velocitySystem.v.y, 8);
            Assert.Equal(expectedVel.z, g.CurrentOrbit.velocitySystem.v.z, 8);
        }

        [Fact]
        public void SetHover_FromCircularOrbit_RequiresPhysicsAndClearsCircular()
        {
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            var g = Ship(f);
            g.EnterCircularOrbit(0, 0.6, f.Handle);
            Assert.True(g.IsCircularOrbit);
            try
            {
                Assert.True(f.Space.SetHover(g, true, analytic: false));
                Assert.True(g.hoverActive);
                Assert.False(g.IsCircularOrbit);
            }
            finally
            {
                f.Space.SetHover(g, false);
            }
        }
    }
}
