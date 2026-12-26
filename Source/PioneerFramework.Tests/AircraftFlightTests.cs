using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// P0-1：完整飞行的 headless 物理夹具（2026-12-21）。
    ///
    /// 不用 B6i 式调试 runner、不依赖 UI/当前场景/游戏时间档：用固定 dt 按生产步序驱动
    /// `PrepareGroupAeroTables → StepFlightControl → ComputeGroupPhysics → ApplyPendingImpulses →
    /// ApplyActualControlAllocations`，覆盖 重力 + 气动升力/阻力 + 引擎 + 操纵面 的组合。
    /// 升力/力矩全部来自生产 T2 表（`AeroPartDef` + `AirfoilDef`），不手填气动系数。
    /// </summary>
    public class AircraftFlightTests
    {
        private const double PlanetRadius = 5_000_000.0;
        private const double PlanetMu = 2.0e14;          // g = 8 m/s² @ 地表（与默认地球数据同量级）
        private const double HoverAltitude = 2_000.0;    // 2 km（稠密大气）
        private const double Speed = 70.0;
        private const double AlphaDeg = 10.0;

        private static readonly MethodInfo ApplyThrustMi = AccessTools.Method(typeof(SpaceGameComp),
            "ApplyNoMapManualThrust",
            new[] { typeof(SpaceEntityGroup), typeof(double), typeof(CelestialBodyManager), typeof(double) })!;
        private static readonly MethodInfo ApplyPendingMi = AccessTools.Method(typeof(SpaceGameComp), "ApplyPendingImpulses")!;
        private static readonly MethodInfo PrepareCapMi = AccessTools.Method(typeof(SpaceGameComp), "PrepareActualActuatorCapacities")!;
        private static readonly MethodInfo PrepareAeroMi = AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables")!;
        private static readonly MethodInfo StepFcMi = AccessTools.Method(typeof(SpaceGameComp), "StepFlightControl")!;
        private static readonly MethodInfo ComputeMi = AccessTools.Method(typeof(SpaceGameComp), "ComputeGroupPhysics")!;
        private static readonly MethodInfo ApplyAllocMi = AccessTools.Method(typeof(SpaceGameComp), "ApplyActualControlAllocations")!;
        private static readonly Type ScratchType = typeof(SpaceGameComp).GetNestedType("GravityScratch", BindingFlags.NonPublic)!;

        // ── 夹具：天体 / 气动 Def / 小飞机 ────────────────────────────────

        private static void SetBody(SpaceAiRuntimeTestHost host, double mu)
        {
            var mgr = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools.Field(typeof(CelestialBodyManager), "bodiesById")!.GetValue(mgr)!;
            // dayLengthTicks 取极大 ⇒ 地表共转速度≈0，空速与体轴速度同口径（否则赤道共转 ~500 m/s 会淹没 70 m/s 试飞）。
            table[0] = table[0] with
            {
                radius = PlanetRadius,
                gravitationalParameter = mu,
                dayLengthTicks = 1e18,
                hasSurface = true,
                atmosphereThickness = 100_000,
                atmosphereRho0 = 1.225,
                atmosphereScaleHeight = 10_339,
                atmospherePressurePascals = 101_325,
                atmosphereTemperatureKelvin = 288.15,
                atmosphereSoundSpeedMps = 340.3,
            };
            // 测试宿主把 initialized 直接置 true，跳过了生产 EnsureInitialized 的“预暖大气剖面”；
            // 这里显式建一次（生产由 EnsureInitialized 对每个天体调用），否则 AnyAtmosphereActive=false 整条气动缺席。
            _ = table[0].Atmosphere;
        }

        private static AirfoilDef AircraftAirfoil()
        {
            var airfoil = new AirfoilDef { defName = "PF_Airfoil_AircraftTest", label = "test" };
            float[] machs = { 0f, 0.5f, 1f, 2f, 5f };
            foreach (float mach in machs)
            {
                var slice = new AirfoilMachSlice { mach = mach, clDeflectPerRadian = 4f };
                for (int a = -180; a <= 180; a += 5)
                {
                    double ad = Math.Abs(a);
                    double sign = a < 0 ? -1.0 : 1.0;
                    double cl = ad <= 20.0 ? 0.04 * a
                        : ad <= 90.0 ? sign * (0.8 + 0.02 * (ad - 20.0))
                        : sign * 1.5;
                    double cd = ad <= 5.0 ? 0.02 : ad <= 20.0 ? 0.02 + 0.006 * (ad - 5.0)
                        : ad <= 90.0 ? 0.11 + 0.01 * (ad - 20.0) : 1.2;
                    slice.points.Add(new AirfoilPoint { alphaDeg = a, cl = (float)cl, cd = (float)cd });
                }
                airfoil.slices.Add(slice);
            }
            return airfoil;
        }

        private static AeroPartDef AircraftAeroDef(bool wingOnly)
        {
            var airfoil = AircraftAirfoil();
            var surfaces = new List<AeroSurfaceDef>
            {
                new()
                {
                    kind = AeroSurfaceKind.Wing, channel = AeroControlChannel.None,
                    positionX = 0f, positionY = 0.6f, positionZ = 0f,
                    spanMeters = 12f, areaSquareMeters = 16f, airfoil = airfoil,
                },
            };
            if (!wingOnly)
            {
                surfaces.Add(new AeroSurfaceDef
                {
                    kind = AeroSurfaceKind.ControlSurface, channel = AeroControlChannel.Pitch,
                    positionX = 0f, positionY = 0.6f, positionZ = -3.5f,
                    spanMeters = 5f, areaSquareMeters = 3f, airfoil = airfoil,
                    maxDeflectionDeg = 25f, deflectionRateDegPerSec = 60f, actuatorTorqueNm = 5000f,
                });
                surfaces.Add(new AeroSurfaceDef
                {
                    kind = AeroSurfaceKind.ControlSurface, channel = AeroControlChannel.Roll,
                    positionX = 5f, positionY = 0.6f, positionZ = 0f,
                    spanMeters = 2f, areaSquareMeters = 1.5f, airfoil = airfoil,
                    maxDeflectionDeg = 20f, deflectionRateDegPerSec = 80f, actuatorTorqueNm = 3000f,
                    controlSign = 1f,
                });
                surfaces.Add(new AeroSurfaceDef
                {
                    kind = AeroSurfaceKind.ControlSurface, channel = AeroControlChannel.Roll,
                    positionX = -5f, positionY = 0.6f, positionZ = 0f,
                    spanMeters = 2f, areaSquareMeters = 1.5f, airfoil = airfoil,
                    maxDeflectionDeg = 20f, deflectionRateDegPerSec = 80f, actuatorTorqueNm = 3000f,
                    controlSign = -1f,
                });
                surfaces.Add(new AeroSurfaceDef
                {
                    kind = AeroSurfaceKind.ControlSurface, channel = AeroControlChannel.Yaw,
                    positionX = 0f, positionY = 1.6f, positionZ = -3.5f, rollDeg = 90f,
                    spanMeters = 2f, areaSquareMeters = 1.5f, airfoil = airfoil,
                    maxDeflectionDeg = 25f, deflectionRateDegPerSec = 60f, actuatorTorqueNm = 3000f,
                });
            }
            return new AeroPartDef { defName = "PF_AeroPart_AircraftTest", label = "test", surfaces = surfaces };
        }

        private sealed class Craft : IDisposable
        {
            public readonly SpaceAiRuntimeTestHost Host;
            public readonly SpaceEntityGroup Group;
            public readonly SpaceEntity Entity;
            public readonly SpacePart Part;

            public Craft(double mu, bool wingOnly, bool withEngine, double fuelKg = 600.0)
            {
                Host = new SpaceAiRuntimeTestHost();
                SetBody(Host, mu);
                var propellant = new PropellantDef { defName = "PF_Propellant_AircraftFlightTest" };
                var group = new SpaceEntityGroup(Host.Space.AllocGroupId(), 2)
                {
                    CelestialBodyId = 0,
                    IsActive = true,
                    IsMovable = true,
                    IsCollidable = false,
                    aeroInMediumThisStep = true,
                };
                // 车体 +Y = 世界 +X（本地铅垂）、机头 +Z = 世界 +Z；再让机头相对速度上仰 AlphaDeg
                // （本体系 α=−10° ⇒ 翼型局部 +10° ⇒ CL>0 ⇒ 升力沿世界 +X）。
                DQuaternion level = DQuaternion.AngleAxis(-Math.PI * 0.5, DVector3.forward);
                DQuaternion noseUp = DQuaternion.AngleAxis(-AlphaDeg * Math.PI / 180.0, DVector3.right);
                DQuaternion rotation = level * noseUp;
                group.CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)new DVector3(PlanetRadius + HoverAltitude, 0.0, 0.0),
                    velocitySystem = (SystemVec3)new DVector3(0.0, 0.0, Speed),
                    rotation = rotation,
                };
                Host.Space.RegisterGroup(group);

                var entity = new SpaceEntity(Host.Space.AllocEntityId(), 2)
                {
                    GroupId = group.GroupId,
                    IsMovable = true,
                    IsAffectedByGravity = true,
                };
                var part = new SpacePart
                {
                    partId = 1,
                    defName = "PF_ShipPart_AircraftFlightTest",
                    positionShip = DVector3.zero,
                    boundsSizeShip = new DVector3(2, 2, 6),
                    hp = 100f,
                    aeroDef = AircraftAeroDef(wingOnly),
                };
                part.AddComponent(new HullMassComponent { mass = 1200f });
                if (withEngine)
                {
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
                }
                entity.SetParts(new List<SpacePart> { part });
                if (withEngine)
                    Assert.True(PartPropulsionBuilder.BuildForMapless(entity,
                        name => name == propellant.defName ? propellant : null));
                Host.Space.RegisterEntity(entity);
                group.AddEntity(entity.EntityId);

                Group = group;
                Entity = entity;
                Part = part;
            }

            public void Dispose() => Host.Dispose();
        }

        /// <summary>按生产步序推进一个固定 dt（不读游戏时间档/UI/当前场景）。</summary>
        private static void Step(Craft craft, double dt, double tick, bool thrust)
        {
            var host = craft.Host;
            var mgr = Current.Game.GetComponent<CelestialBodyManager>();
            if (thrust)
                ApplyThrustMi.Invoke(host.Space, new object[] { craft.Group, dt, mgr, tick });
            ApplyPendingMi.Invoke(host.Space, new object[] { tick });
            host.Space.StepAllGroupsWheel((float)dt);
            PrepareCapMi.Invoke(host.Space, new object[] { dt });
            PrepareAeroMi.Invoke(host.Space, null);
            StepFcMi.Invoke(host.Space, new object[] { dt });

            object scratch = Activator.CreateInstance(ScratchType, true)!;
            object result = ComputeMi.Invoke(host.Space,
                new object[] { craft.Group, dt, tick, mgr, scratch, 1, (double?)null })!;
            Type rt = result.GetType();
            if ((bool)rt.GetField("HasAngularVelocityChange")!.GetValue(result)!)
                craft.Group.angularVelocity = (DVector3)rt.GetField("NewAngularVelocity")!.GetValue(result)!;
            if ((bool)rt.GetField("NeedsUpdate")!.GetValue(result)!)
            {
                bool hasRotation = (bool)rt.GetField("HasRotationChange")!.GetValue(result)!;
                var orbit = new OrbitState
                {
                    positionSystem = (SystemVec3)(DVector3)rt.GetField("NewPosition")!.GetValue(result)!,
                    velocitySystem = (SystemVec3)(DVector3)rt.GetField("NewVelocity")!.GetValue(result)!,
                    rotation = hasRotation ? (DQuaternion)rt.GetField("NewRotation")!.GetValue(result)!
                        : craft.Group.CurrentOrbit.rotation,
                };
                host.Space.UpdateGroupOrbit(craft.Group.GroupId, orbit);
            }
            ApplyAllocMi.Invoke(host.Space, null);
        }

        private static void Run(Craft craft, int steps, double dt, bool thrust = false)
        {
            for (int i = 0; i < steps; i++)
                Step(craft, dt, 100.0 + i * dt, thrust);
        }

        private static DVector3 BodyOmega(Craft craft)
            => DVector3.Rotate(craft.Group.angularVelocity,
                DQuaternion.Inverse(craft.Group.CurrentOrbit.rotation));

        // ── 判据 ─────────────────────────────────────────────────────────

        [Fact]
        public void WingedAircraft_AtAngleOfAttack_ProducesLiftAndDrag()
        {
            using var winged = new Craft(mu: 1e-100, wingOnly: true, withEngine: false);
            Craft craft = winged;
            double vx0 = craft.Group.CurrentOrbit.velocitySystem.v.x;
            double vz0 = craft.Group.CurrentOrbit.velocitySystem.v.z;

            Run(craft, steps: 10, dt: 0.05);
            Assert.True(craft.Group.useAeroTable, "aeroDef 应自动选 T2");
            Assert.NotNull(craft.Group.aeroTable);

            double vx = craft.Group.CurrentOrbit.velocitySystem.v.x;
            double vz = craft.Group.CurrentOrbit.velocitySystem.v.z;
            // 升力沿本地铅垂 +X：即便初始速度向下（−X），径向速度也应被抬起来。
            Assert.True(vx > vx0 + 0.5,
                $"带翼飞机应产生 +X 升力：vx {vx0:F3} → {vx:F3}");
            // 阻力反向于相对气流（前向为 +Z）：前向速度应下降。
            Assert.True(vz < vz0 - 0.2,
                $"气动阻力应减速：vz {vz0:F3} → {vz:F3}");
        }

        [Fact]
        public void BoxOnlyAircraft_AtSameAngleOfAttack_ProducesNoLift()
        {
            using var box = new Craft(mu: 1e-100, wingOnly: false, withEngine: false);
            // 去掉 aeroDef 的翼面影响：仅保留机体盒（aeroDef = null + 不自动选 T2 → 旧 T1 盒模型也会给阻力；
            // 这里直接构造无 aeroDef 的盒表 T2：用空翼面 AeroPartDef 不合法，所以走显式 useAeroTable 单盒）。
            box.Part.aeroDef = null;
            box.Part.aeroDefResolved = true;
            box.Part.aeroDefInvalid = false;
            box.Group.useAeroTable = true;
            box.Group.aeroDefCheckVersion = box.Group.GeometryVersion;
            box.Group.aeroInMediumThisStep = true;
            AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables")!
                .Invoke(box.Host.Space, null);
            Assert.NotNull(box.Group.aeroTable);
            Assert.False(box.Group.aeroTable!.hasControlSurfaces);
            double vx0 = box.Group.CurrentOrbit.velocitySystem.v.x;

            Run(box, steps: 10, dt: 0.05);

            double vx = box.Group.CurrentOrbit.velocitySystem.v.x;
            // 盒体升力为 0：气流在 +Y 分量只会带来向下的阻力分量，径向速度不能增加。
            Assert.True(vx <= vx0 + 1e-6,
                $"仅盒体不应产生升力：vx {vx0:F3} → {vx:F3}");
        }

        [Fact]
        public void CombinedFlight_GravityWingEngineAndDrag()
        {
            using var craft = new Craft(mu: PlanetMu, wingOnly: true, withEngine: true, fuelKg: 600.0);
            double fuel0 = craft.Entity.TotalPropellantMass;
            double vx0 = craft.Group.CurrentOrbit.velocitySystem.v.x;
            double vz0 = craft.Group.CurrentOrbit.velocitySystem.v.z;
            Assert.True(craft.Group.InertiaResult.HasData, "单 part 应有惯量数据");

            Run(craft, steps: 20, dt: 0.05, thrust: true);   // 1 s

            double fuel = craft.Entity.TotalPropellantMass;
            double vx = craft.Group.CurrentOrbit.velocitySystem.v.x;
            double vz = craft.Group.CurrentOrbit.velocitySystem.v.z;
            // 引擎扣工质：5 kg/s × 1 s（步长有限，允许一点边界差）。
            Assert.InRange(fuel0 - fuel, 4.0, 6.0);
            // 引擎推前（扣除阻力后仍为正）⇒ 前向速度净增。
            Assert.True(vz > vz0 + 0.1, $"引擎应加速前向：vz {vz0:F3} → {vz:F3}");
            // 重力 −8 m/s²；升力 + 引擎沿升力方向分量把径向加速度抬到正值（纯自由落体为 −8）。
            double radialAccel = (vx - vx0) / 1.0;
            Assert.True(radialAccel > 0.5,
                $"升力应抵消重力并转为爬升：径向加速度 {radialAccel:F3} m/s²（重力 −8）");
        }

        [Fact]
        public void PitchControl_SignedAngularResponse_AndRateLimit()
        {
            using var craft = new Craft(mu: 1e-100, wingOnly: false, withEngine: false);
            craft.Group.SetFlightControlCommand(new DVector3(1.0, 0.0, 0.0));   // Pitch 通道 +1
            Step(craft, 0.05, 100.0, thrust: false);
            Assert.True(craft.Group.useAeroTable, "aeroDef 应自动选 T2");
            Assert.NotNull(craft.Group.aeroTable);
            Assert.True(craft.Group.useFlightControl, "带 Pitch 操纵面的 T2 表应启用飞行控制");
            // 速率限幅：60°/s ÷ 25° = 2.4/s ⇒ 0.05 s 只到 0.12（不是一步跳到 1）。
            Assert.InRange(craft.Group.flightControlActual.x, 0.11, 0.13);

            using var baseline = new Craft(mu: 1e-100, wingOnly: false, withEngine: false);
            Run(craft, steps: 10, dt: 0.02);
            Run(baseline, steps: 10, dt: 0.02);
            DVector3 pitchOmegaBody = BodyOmega(craft);
            DVector3 baseOmegaBody = BodyOmega(baseline);
            // 俯仰轴 = 本体系 +X（机头 +Z、上 +Y）；抬头命令应使 +X 角速度大于无指令基线。
            Assert.True(pitchOmegaBody.x > baseOmegaBody.x + 0.05,
                $"Pitch 指令应产生 +X 俯仰角速度：{baseOmegaBody.x:F4} → {pitchOmegaBody.x:F4}");
        }

        [Fact]
        public void RollControl_SignedAngularResponse()
        {
            using var craft = new Craft(mu: 1e-100, wingOnly: false, withEngine: false);
            craft.Group.SetFlightControlCommand(new DVector3(0.0, 1.0, 0.0));   // 右滚
            Run(craft, steps: 10, dt: 0.02);

            using var baseline = new Craft(mu: 1e-100, wingOnly: false, withEngine: false);
            Run(baseline, steps: 10, dt: 0.02);

            DVector3 rollOmegaBody = BodyOmega(craft);
            DVector3 baseOmegaBody = BodyOmega(baseline);
            // 滚转轴 = 本体系 +Z；成对副翼（+1/−1）使 +Z 角速度大于基线。
            Assert.True(rollOmegaBody.z > baseOmegaBody.z + 0.05,
                $"Roll 指令应产生 +Z 滚转角速度：{baseOmegaBody.z:F4} → {rollOmegaBody.z:F4}");
        }
    }
}
