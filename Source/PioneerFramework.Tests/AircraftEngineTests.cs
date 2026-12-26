using System;
using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 无 Map 小飞机的手动主推路径：引擎消耗工质、沿机身 +Z 产生前向冲量、无工质时不加速。
    /// 2026-12-24：吸气式/包线依赖引擎接统一大气采样（ρ/ρ0/Mach + 进气限流/扣空气）。
    /// 纯物理测试（不依赖游戏时间档、当前场景或调试菜单）。
    /// </summary>
    public class AircraftEngineTests
    {
        private const double PlanetRadius = 5_000_000.0;
        private const double SeaLevelRho = 1.225;
        private const double ScaleHeight = 10_339.0;
        private const double SeaLevelPressure = 101_325.0;
        private const double SeaLevelTemperature = 288.15;
        private const double SeaLevelSoundSpeed = 340.3;

        private static (SpaceEntityGroup group, SpaceEntity entity) Aircraft(
            SpaceAiRuntimeTestHost host, double fuelKg)
        {
            var propellant = new PropellantDef { defName = "PF_Propellant_AircraftTest" };
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0,
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(0, 0, 0),
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId,
                IsMovable = true,
                IsAffectedByGravity = true,
            };
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Aircraft_Test",
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 6),
                hp = 100f,
            };
            part.AddComponent(new HullMassComponent { mass = 1200f });
            part.AddComponent(new EngineComponentData
            {
                exhaustVelocity = 1500f,
                massFlowRate = 5f,
                thrustAxis = ThrustAxis.Back,
                propellantDefName = propellant.defName,
            });
            part.AddComponent(new PropellantTankComponentData
            {
                propellantDefName = propellant.defName,
                capacityKg = 600.0,
                massKg = fuelKg,
            });
            entity.SetParts(new List<SpacePart> { part });
            Assert.True(PartPropulsionBuilder.BuildForMapless(
                entity, name => name == propellant.defName ? propellant : null));
            host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);
            return (group, entity);
        }

        /// <summary>测试宿主的地球：标准 v2 大气（与 AircraftFlightTests 同形），共转≈0。</summary>
        private static void SetAtmosphereBody(SpaceAiRuntimeTestHost host)
        {
            var mgr = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools.Field(
                typeof(CelestialBodyManager), "bodiesById")!.GetValue(mgr)!;
            table[0] = table[0] with
            {
                radius = PlanetRadius,
                gravitationalParameter = 2.0e14,
                dayLengthTicks = 1e18,
                hasSurface = true,
                atmosphereThickness = 100_000,
                atmosphereRho0 = SeaLevelRho,
                atmosphereScaleHeight = ScaleHeight,
                atmospherePressurePascals = SeaLevelPressure,
                atmosphereTemperatureKelvin = SeaLevelTemperature,
                atmosphereSoundSpeedMps = SeaLevelSoundSpeed,
            };
            _ = table[0].Atmosphere;   // 预热大气剖面（生产由 EnsureInitialized 做）
        }

        private static (SpaceEntityGroup group, SpaceEntity entity, PropellantDef fuel, PropellantDef air)
            AirBreathingAircraft(SpaceAiRuntimeTestHost host, double fuelKg, double airKg,
                double altitude, double speed, float densityExponent = 1f, List<MachPoint>? machCurve = null)
        {
            var fuel = new PropellantDef { defName = "PF_Propellant_AircraftBreathFuel" };
            var air = new PropellantDef { defName = "PF_Propellant_AircraftBreathAir" };
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0,
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(PlanetRadius + altitude, 0.0, 0.0),
                velocitySystem = (SystemVec3)new DVector3(0.0, 0.0, speed),
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId,
                IsMovable = true,
                IsAffectedByGravity = true,
            };
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_AirBreathing_Test",
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 6),
                hp = 100f,
            };
            part.AddComponent(new HullMassComponent { mass = 1200f });
            part.AddComponent(new EngineComponentData
            {
                exhaustVelocity = StandardPropulsion.AirBreathingVe,
                massFlowRate = StandardPropulsion.StandardMassFlow,
                thrustAxis = ThrustAxis.Back,
                propellantDefName = fuel.defName,
            });
            part.AddComponent(new PropellantTankComponentData
            {
                propellantDefName = fuel.defName,
                capacityKg = 600.0,
                massKg = fuelKg,
            });
            entity.SetParts(new List<SpacePart> { part });
            Assert.True(PartPropulsionBuilder.BuildForMapless(entity,
                name => name == fuel.defName ? fuel : null));
            var engine = entity.propulsion[0];
            engine.densityExponent = densityExponent;
            engine.machCurve = machCurve;
            engine.gasIntakes = new List<GasIntake>
            {
                new() { propellant = air, perUnitRatio = StandardPropulsion.AirBreathingAirPerFuel },
            };
            entity.AddPropulsion(StandardPropulsion.AirTank(air, 5000.0, airKg));
            host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);
            return (group, entity, fuel, air);
        }

        private static void ApplyThrust(SpaceAiRuntimeTestHost host, SpaceEntityGroup group, double dt,
            double tick = 0.0)
        {
            var thrust = AccessTools.Method(typeof(SpaceGameComp), "ApplyNoMapManualThrust",
                new[] { typeof(SpaceEntityGroup), typeof(double), typeof(CelestialBodyManager), typeof(double) });
            Assert.NotNull(thrust);
            var mgr = host.Game.GetComponent<CelestialBodyManager>();
            thrust!.Invoke(host.Space, new object?[] { group, dt, mgr, tick });
        }

        private static void ApplyPending(SpaceAiRuntimeTestHost host)
        {
            var apply = AccessTools.Method(typeof(SpaceGameComp), "ApplyPendingImpulses");
            Assert.NotNull(apply);
            apply!.Invoke(host.Space, new object[] { 0.0 });
        }

        private static double DensityPhi(SpaceAiRuntimeTestHost host, double altitude, float densityExponent)
        {
            var body = host.Game.GetComponent<CelestialBodyManager>().GetBodyById(0)!;
            var atmo = body.Atmosphere;
            double rho = atmo.Sample(altitude).density;
            return Math.Pow(rho / atmo.rho0, densityExponent);
        }

        [Fact]
        public void ManualThrust_ConsumesFuelAndAddsForwardImpulse()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity) = Aircraft(host, 600.0);

            ApplyThrust(host, group, 2.0);

            Assert.Equal(590.0, entity.TotalPropellantMass, 6);
            // 1500 m/s × (5 kg/s × 2 s) / (1200 kg 干质量 + 600 kg 燃料)
            Assert.Equal(1500.0 * 10.0 / 1800.0, group.pendingImpulse.z, 6);
            Assert.Equal(0.0, group.pendingImpulse.x, 9);
            Assert.Equal(0.0, group.pendingImpulse.y, 9);
        }

        [Fact]
        public void ManualThrust_WithNoFuel_DoesNotAccelerate()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity) = Aircraft(host, 0.0);

            ApplyThrust(host, group, 2.0);

            Assert.Equal(0.0, entity.TotalPropellantMass, 9);
            Assert.Equal(0.0, group.pendingImpulse.magnitude, 9);
        }

        [Fact]
        public void ManualThrust_FourTwoSecondSteps_ConsumesFortyKgAndClearsPending()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity) = Aircraft(host, 600.0);

            for (int i = 0; i < 4; i++)
            {
                ApplyThrust(host, group, 2.0);
                ApplyPending(host);
            }

            Assert.Equal(560.0, entity.TotalPropellantMass, 6);
            Assert.Equal(0.0, group.pendingImpulse.magnitude, 9);
            Assert.InRange(group.CurrentOrbit.velocitySystem.magnitude, 30.0, 40.0);
            Assert.True(group.CurrentOrbit.velocitySystem.z > 0.0);
        }

        // ── 2026-12-24：吸气式/包线依赖引擎接统一大气采样 ──────────────────

        [Fact]
        public void ManualThrust_AirBreathing_EnvelopeScalesWithDensity_AndConsumesAir()
        {
            using var host = new SpaceAiRuntimeTestHost();
            SetAtmosphereBody(host);
            var (group, entity, fuel, air) = AirBreathingAircraft(host,
                fuelKg: 600.0, airKg: 500.0, altitude: 5000.0, speed: 70.0);

            ApplyThrust(host, group, 2.0);

            double phi = DensityPhi(host, 5000.0, 1f);
            Assert.True(phi > 0.4 && phi < 0.9, $"5 km 密度包线因子应在 (0.4,0.9)：{phi:F4}");
            Assert.Equal(590.0, entity.GetPropellantMass(fuel), 6);
            Assert.Equal(350.0, entity.GetPropellantMass(air), 6);     // 10 kg 主工质 × 15
            // 30000 m/s × 5 kg/s × φ × 2 s / (1200 干重 + 600 燃料 + 500 空气)
            Assert.Equal(30000.0 * 5.0 * phi * 2.0 / 2300.0, group.pendingImpulse.z, 6);
            Assert.Equal(0.0, group.pendingImpulse.x, 9);
            Assert.Equal(0.0, group.pendingImpulse.y, 9);
        }

        [Fact]
        public void ManualThrust_AirBreathing_MachCurveScalesThrust()
        {
            using var host = new SpaceAiRuntimeTestHost();
            SetAtmosphereBody(host);
            var curve = new List<MachPoint>
            {
                new(0.0, 1.0), new(1.0, 0.25), new(5.0, 0.25),
            };
            var (group, entity, fuel, air) = AirBreathingAircraft(host,
                fuelKg: 600.0, airKg: 500.0, altitude: 5000.0, speed: SeaLevelSoundSpeed,
                densityExponent: 0f, machCurve: curve);

            ApplyThrust(host, group, 2.0);

            Assert.Equal(590.0, entity.GetPropellantMass(fuel), 6);
            Assert.Equal(350.0, entity.GetPropellantMass(air), 6);
            // Mach≈1 ⇒ 折线 0.25；a=0 ⇒ 不随密度变。
            double expected = 30000.0 * 5.0 * 0.25 * 2.0 / 2300.0;
            Assert.InRange(group.pendingImpulse.z, expected - 1e-3, expected + 1e-3);
        }

        [Fact]
        public void ManualThrust_AirBreathing_InsufficientAir_ScalesDownAndNeverOverdraws()
        {
            using var host = new SpaceAiRuntimeTestHost();
            SetAtmosphereBody(host);
            var (group, entity, fuel, air) = AirBreathingAircraft(host,
                fuelKg: 600.0, airKg: 75.0, altitude: 5000.0, speed: 70.0);

            ApplyThrust(host, group, 2.0);

            // 全流量一步需空气 15×5×2=150 kg；只有 75 ⇒ cap=0.5 ⇒ 主工质 5 kg、空气 75 kg。
            double phi = DensityPhi(host, 5000.0, 1f);
            Assert.Equal(595.0, entity.GetPropellantMass(fuel), 6);
            Assert.Equal(0.0, entity.GetPropellantMass(air), 6);
            Assert.Equal(30000.0 * (5.0 / 2.0) * phi * 2.0 / 1875.0, group.pendingImpulse.z, 6);
        }

        [Fact]
        public void ManualThrust_AirBreathing_ZeroAir_FlameoutNoThrustNoFuelBurn()
        {
            using var host = new SpaceAiRuntimeTestHost();
            SetAtmosphereBody(host);
            var (group, entity, fuel, air) = AirBreathingAircraft(host,
                fuelKg: 600.0, airKg: 0.0, altitude: 5000.0, speed: 70.0);

            ApplyThrust(host, group, 2.0);

            Assert.Equal(600.0, entity.GetPropellantMass(fuel), 6);
            Assert.Equal(0.0, entity.GetPropellantMass(air), 6);
            Assert.Equal(0.0, group.pendingImpulse.magnitude, 9);
        }

        [Fact]
        public void ManualThrust_AirBreathing_Vacuum_NoThrustNoFuelBurn()
        {
            using var host = new SpaceAiRuntimeTestHost();   // 无大气天体（默认 body0）
            var (group, entity, fuel, air) = AirBreathingAircraft(host,
                fuelKg: 600.0, airKg: 500.0, altitude: 5000.0, speed: 70.0);

            ApplyThrust(host, group, 2.0);

            Assert.Equal(600.0, entity.GetPropellantMass(fuel), 6);
            Assert.Equal(500.0, entity.GetPropellantMass(air), 6);
            Assert.Equal(0.0, group.pendingImpulse.magnitude, 9);
        }
    }
}
