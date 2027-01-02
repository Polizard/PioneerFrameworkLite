using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NFexp.Launch;
using PioneerFramework;
using PioneerFramework.Celestial;
using PioneerFramework.Launch;
using Xunit;
using Xunit.Abstractions;

namespace NFexp.Tests
{
    /// <summary>逐步回放地球单件探空。采用 PFL 三阶积分和径向箭体，验证离散控制，未启动 Unity。</summary>
    public sealed class LandingGuidanceTests(ITestOutputHelper output)
    {
        private const double Radius = 5_000_000, Mu = 2e14, Omega = 2 * Math.PI / 60000;
        private static readonly AeroShape Shape = AeroShape.FromBox(new DVector3(3, 3, 8));
        private static XElement Earth => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Defs",
            "CelestialBodies", "CelestialBodies_SolarSystem.xml")).Root!.Elements()
            .Single(d => (string?)d.Element("defName") == "Earth");

        private static CompProperties_Atmosphere ReadAir()
        {
            var air = Earth.Element("comps")!.Elements().Single(c => (string?)c.Element("key") == "air");
            Assert.Null(air.Element("rho0"));
            Assert.Null(air.Element("scaleHeight"));
            return new CompProperties_Atmosphere
            {
                key = "air",
                pressurePascals = new() { value = (double)air.Element("pressurePascals")!.Element("value")! },
                temperatureKelvin = new() { value = (double)air.Element("temperatureKelvin")!.Element("value")! },
                topAltitude = new() { value = (double)air.Element("topAltitude")!.Element("value")! },
                composition = air.Element("composition")!.Elements().Select(c => new CelestialGasFractionXml
                {
                    gas = (string)c.Element("gas")!, moleFraction = (double)c.Element("moleFraction")!
                }).ToList()
            };
        }

        internal static AtmosphereResolvedProperties ReadPressureProfile()
        {
            var definition = ReadAir();
            return new AtmosphereResolvedProperties("air", definition.pressurePascals!.value!.Value,
                definition.temperatureKelvin!.value!.Value, definition.topAltitude.value!.Value, Mu / (Radius * Radius),
                definition.composition.Select(c => new CelestialGasFraction(c.gas, c.moleFraction)).ToArray());
        }

        [Fact]
        public void LegacyFlightProfile_OnlyMatchesDeclaredV1AndLeavesSavedPropertiesIntact()
        {
            var node = Earth.Element("modExtensions")!.Elements().Single(e =>
                (string?)e.Attribute("Class") == typeof(LegacyAtmosphereExtension).FullName);
            var rule = new LegacyAtmosphereExtension
            {
                rho0 = (double)node.Element("rho0")!, scaleHeight = (double)node.Element("scaleHeight")!,
                topAltitude = (double)node.Element("topAltitude")!, radiusMeters = (double)node.Element("radiusMeters")!,
                gravitationalParameter = (double)node.Element("gravitationalParameter")!
            };
            var old = new AtmosphereResolvedProperties("air", 1.2, 8000, 100000);
            var current = ReadPressureProfile();
            var defs = new[] { ReadAir() };
            Assert.True(rule.TryBuildFlightProfile(old, defs, Radius, Mu, out var upgraded));
            Assert.True(upgraded.HasThermodynamics);
            Assert.Equal(current.SoundSpeedMetersPerSecond, upgraded.soundSpeedMps);
            Assert.Equal(current.BuildProfile().Sample(10000).density, upgraded.Sample(10000).density);
            Assert.False(old.BuildProfile().HasThermodynamics);
            Assert.False(rule.TryBuildFlightProfile(current, defs, Radius, Mu, out _));
            Assert.False(rule.TryBuildFlightProfile(old, defs, Radius + 1, Mu, out _));
            Assert.False(rule.TryBuildFlightProfile(new("air", 1.21, 8000, 100000), defs, Radius, Mu, out _));
        }

        [Fact]
        public void FinishedAssemblyHasOneVisualDepartureAndNoVanillaLaunchCommand()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "global.json"))) root = root.Parent;
            Assert.NotNull(root);
            var dir = Path.Combine(root!.FullName, "1.7", "Defs", "Things", "GroundAssembly");
            var rocket = XDocument.Load(Path.Combine(dir, "PF_FinishedAssemblyRocket.xml")).Root!.Element("ThingDef")!;
            var fx = rocket.Element("modExtensions")!.Elements().Single(e =>
                (string?)e.Attribute("Class") == typeof(RocketDepartureExtension).FullName);
            Assert.DoesNotContain("CompProperties_Launchable", rocket.ToString());
            var defs = XDocument.Load(Path.Combine(dir, "PF_Skyfallers_Basic.xml")).Root!.Elements().ToArray();
            var leaving = defs.Single(e => (string?)e.Element("defName") == (string?)fx.Element("skyfallerLeaving"));
            Assert.Equal("PF_RocketLeavingBase", (string?)leaving.Attribute("ParentName"));
            Assert.Contains(defs, e => (string?)e.Element("defName") == (string?)fx.Element("activeTransporterDef")
                && (string?)e.Attribute("ParentName") == "ActiveDropPod");
            var about = XDocument.Load(Path.Combine(root.FullName, "NFexp", "About", "About.xml")).Root!;
            var packages = Assert.Single(about.Elements("modDependencies")).Elements().Select(l => (string?)l.Element("packageId"));
            Assert.Contains("brrainz.harmony", packages);
            Assert.Contains("NewFrontierTeam.PioneerFrameworkLite", packages);
        }

        [Fact]
        public void LegacyControl_EquatorialReplayAndNewControlUnderIdenticalConditions()
        {
            var old = Fly(10000, 0, 2, default, true);
            Assert.InRange(old.cutAltitude, 28400, 28600);
            Assert.Equal(4400, old.cutFuel, 3);
            Assert.InRange(old.impact, 320, 326);
            Assert.False(SpaceConstants.IsSafeLandingSpeed(old.impact));
            var repaired = Fly(10000, 0, 2, default, false);
            Assert.Equal(old.cutAltitude, repaired.cutAltitude);
            Assert.True(repaired.fuel > 0);
            Assert.True(SpaceConstants.IsSafeLandingSpeed(repaired.impact));
            Assert.InRange(repaired.impact, 0.1, 40);
        }

        [Theory]
        [InlineData(-4.4, 323.3)]
        [InlineData(27.0, 281.2)]
        public void LoggedCrashLatitudes_HaveSameFailureMode(double latitude, double loggedImpact)
        {
            // 日志只给出接地位置。地球单体模型用接地纬度近似发射纬度，不反推未记录的初态。
            var old = Fly(10000, latitude, 2, default, true);
            var repaired = Fly(10000, latitude, 2, default, false);
            Assert.Equal(4400, old.cutFuel, 3);
            Assert.InRange(old.cutAltitude, 28400, 28600);
            Assert.True(old.impact > 2 * SpaceConstants.MaxSafeLandingSpeedMps);
            Assert.False(SpaceConstants.IsSafeLandingSpeed(loggedImpact));
            Assert.Equal(old.peak, repaired.peak);
            Assert.InRange(repaired.impact, 0.1, 40);
            Assert.True(repaired.fuel > 0);
        }

        [Theory]
        [InlineData(10000, 27.0, 0)]
        [InlineData(10000, -4.4, 2)]
        [InlineData(10000, -4.4, 0)]
        [InlineData(6500, 0, 2)]
        [InlineData(6500, 75, 0)]
        [InlineData(8000, 65, 1)]
        [InlineData(10000, 90, 1.0 / 30)]
        public void PressureAtmosphere_ExitsAndReturns(double fuel, double latitude, double dt)
        {
            var air = ReadPressureProfile().BuildProfile();
            Assert.True(air.HasThermodynamics);
            var result = Fly(fuel, latitude, dt, air, false);
            Assert.True(result.peak >= air.topAltitude + 1000);
            Assert.True(result.fuel > 0);
            Assert.True(SpaceConstants.IsSafeLandingSpeed(result.impact));
            Assert.InRange(result.impact, 0.1, 50);
        }

        [Fact]
        public void ThrusterBudgetAndGroundRelativeLateralDrift()
        {
            DVector3 Plan(double a) => LandingGuidance.PlanImpulse(400, DVector3.up,
                new DVector3(170, -100, 0), 8, a, 2, 60, 12);
            Assert.Equal(0, Plan(0).magnitude);
            var limited = Plan(80);
            Assert.True(limited.x < 0 && limited.y > 0);
            Assert.InRange(limited.magnitude, 159.999, 160.000001);
            Assert.Equal(0, LandingGuidance.PlanImpulse(200000, DVector3.up, -DVector3.up * 200,
                8, 95, 2, 60, 12).magnitude);
        }

        private (double peak, double impact, double fuel, double cutAltitude, double cutFuel)
            Fly(double fuel, double latitude, double interval, AtmosphereProfile air, bool legacy)
        {
            var initial = SurfaceFrame.SurfaceState(Radius, latitude * Math.PI / 180, 0, Omega, 0);
            var (pos, vel) = SurfaceFrame.SurfaceStateAbove(initial, SoundingFlightService.SpawnAltitudeMeters);
            double peak = 0, cutAltitude = -1, cutFuel = -1;
            const double dry = 1900, thrust = 600000, flow = 200;
            DVector3 pending = DVector3.zero;
            for (int i = 0; i < 40000; i++)
            {
                double radius = pos.magnitude, alt = radius - Radius;
                double dt = interval > 0 ? interval : (i == 0 || alt >= air.topAltitude ? 2 : 1.0 / 30);
                var up = pos / radius;
                vel += pending;
                pending = DVector3.zero;
                peak = Math.Max(peak, alt);
                double g = Mu / (radius * radius), full = thrust / (dry + fuel);
                double radial = DVector3.Dot(vel, up);
                var relative = SurfaceFrame.GroundRelativeVelocity(pos, vel, Omega);
                var command = DVector3.zero;
                if (cutAltitude < 0 && SoundingFlightService.ApoapsisRadius(pos, vel, Mu)
                    >= Radius + 100000 + SoundingFlightService.ApogeeMarginMeters)
                    (cutAltitude, cutFuel) = (alt, fuel);
                if (cutAltitude < 0)
                    command = up * (full * dt);
                else if (radial < -1)
                {
                    const double target = SoundingFlightService.TouchdownVerticalSpeedMps;
                    const double design = SoundingFlightService.BrakeDesignNetAccelMps2;
                    if (legacy)
                    {
                        double a = Math.Min((full - g) * 0.8, design);
                        double safe = SoundingFlightService.SafeDescentSpeed(alt, a, target);
                        if (-radial > safe)
                            command = up * (SoundingFlightService.BrakeAccel(radial, safe, full - g, a, dt) * dt);
                    }
                    else
                        command = LandingGuidance.PlanImpulse(alt, up, relative, g, full, dt, design, target);
                }

                if (command.sqrMagnitude > 1e-12)
                {
                    var burn = BurnStep.Compute(command.magnitude / dt, full, flow, dt, command.magnitude);
                    Assert.True(burn.Propellant <= fuel, "Fuel exhausted before touchdown");
                    fuel -= burn.Propellant;
                    pending = command.normalized * burn.Dv;
                }

                // 模拟一步内的重力与迎风投影阻力。新指令保留到下步，接地判定在此之前。
                NBodyIntegrator.ComputeBodyAccelJerk(pos, vel, DVector3.zero, DVector3.zero, Mu, out var gravity, out var jerk);
                var drag = Drag(pos, vel, air, dry + fuel);
                NBodyIntegrator.ThirdOrderTaylorStep(pos, vel, gravity + drag, jerk, dt, out pos, out vel);
                if (pos.magnitude <= Radius + 8)
                {
                    double impact = SurfaceFrame.GroundRelativeVelocity(pos, vel, Omega).magnitude;
                    output.WriteLine($"legacy={legacy}, dt={interval}, cutoff={cutAltitude:F1}m, " +
                        $"cutFuel={cutFuel:F1}kg, peak={peak:F1}m, impact={impact:F2}m/s, fuel={fuel:F1}kg");
                    return (peak, impact, fuel, cutAltitude, cutFuel);
                }
            }
            throw new InvalidOperationException("No touchdown before step limit");
        }

        private static DVector3 Drag(DVector3 pos, DVector3 vel, AtmosphereProfile air, double mass)
        {
            var radial = pos.normalized;
            var side = DVector3.Cross(radial, DVector3.up);
            side = side.sqrMagnitude > 1e-12 ? side.normalized : DVector3.right;
            var sample = air.Sample(pos.magnitude - Radius);
            var vAir = SurfaceFrame.GroundRelativeVelocity(pos, vel, Omega);
            return AeroDrag.Accel(sample.density, vAir, Shape, radial, side,
                DVector3.Cross(radial, side), mass);
        }
    }
}
