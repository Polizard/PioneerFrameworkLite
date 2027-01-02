using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using PioneerFramework.Launch;
using Verse;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// B6b-1（2026-12-23）：**G4 自由飞行配置矩阵的 headless 复现**（只加测试，不改生产）。
    ///
    /// 来源：`Debug/AircraftFreeFlightProbeRunner` 的 A/B/C/D 四组配置与
    /// `G4真实飞行高速撞地-复核-20261223.md` 的事实：
    ///   · 地球（Rimata）5 km、东向 50 m/s、1200 kg 干 + 600 kg 化学燃料、调试单 part 翼面飞机；
    ///   · A：引力掩码 + 碰撞豁免 + 姿态保持（B2b2 基线）
    ///   · B：真实重力 + 姿态保持 + 碰撞开启
    ///   · C：引力掩码 + 无姿态保持 + 碰撞开启
    ///   · D：真实重力 + 无姿态保持 + 碰撞开启（G4 现状）
    ///   · G4 实机入口额外一组：真实重力 + 碰撞开启 + **操舵台开着且不按键**
    ///     （`AircraftFlightDemoRunner` 打开 SteeringController；`SpaceGameComp.ApplySteeringCore`
    ///      在无 Map 且无手动/配平/SAS 时每步 `SetControlTargetOmega(0)` ⇒ 实际带 P0-1 姿态保持）。
    ///
    /// 夹具按生产地球数据（半径 5e6 / GM 2e14 / 自转 60000 s / 标准大气 p0=101325 Pa、T0=288.15 K、
    /// N₂/O₂/Ar/CO₂ 标准成分）计算 rho0/H/音速，并按 `1.7/Defs/Aero/*.xml` 实值镜像翼型/翼面。
    /// 用真实 `UpdateAllMovements(PhysicsStep)`（生产物理步序，含碰撞/着陆）推进，不用调试 runner。
    /// </summary>
    public class AircraftFreeFlightReproTests
    {
        static AircraftFreeFlightReproTests() => ComponentRegistry.RegisterBuiltIns();

        private readonly ITestOutputHelper _output;
        public AircraftFreeFlightReproTests(ITestOutputHelper output) => _output = output;

        private const double PlanetRadius = 5_000_000.0;
        private const double PlanetMu = 2.0e14;
        private const double EarthDayTicks = 60000.0;
        private const double EarthTopAltitude = 100_000.0;
        private const double StartAltitude = 5000.0;
        private const double StartAirspeed = 50.0;
        private const double CombatDt = 1.0 / 30.0;    // Combat 1/60×：UPDATE_INTERVAL_TICKS=2 ⇒ dt=1/30 s
        private const double PhysicsDt = CombatDt;     // T2 大气组生产步长（TimeScaleManager 气动精度限制）

        private static readonly MethodInfo UpdateAllMovementsMi =
            typeof(SpaceGameComp).GetMethod("UpdateAllMovements",
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(TimeScaleManager), typeof(PhysicsStep?) }, null)!;

        private static readonly List<string> errorSink = new();

        private static bool SkipMessage() => false;
        private static bool AlwaysCanRead(ref bool __result) { __result = true; return false; }
        private static bool CaptureError(string text) { errorSink.Add(text); return false; }
        private static bool SuppressPerfMismatch() => false;

        // ── 生产地球参数（与 NFexp Earth 定义一致；Rho0/H/音速按 P0-3 公式导出） ──
        private static readonly double EarthMolarMass =
            0.7808 * 0.0280134 + 0.2095 * 0.0319988 + 0.0093 * 0.039948 + 0.0004 * 0.0440095;
        private const double Rgas = 8.31446261815324;
        private const double EarthTemperatureK = 288.15;
        private const double EarthPressurePa = 101325.0;
        private static readonly double EarthGravity = PlanetMu / (PlanetRadius * PlanetRadius);
        private static readonly double EarthRho0 =
            EarthPressurePa * EarthMolarMass / (Rgas * EarthTemperatureK);
        private static readonly double EarthScaleHeight =
            Rgas * EarthTemperatureK / (EarthMolarMass * EarthGravity);
        private static readonly double EarthGamma = ComputeEarthGamma();
        private static readonly double EarthSoundSpeed =
            Math.Sqrt(EarthGamma * Rgas * EarthTemperatureK / EarthMolarMass);
        private static readonly double EarthOmega = 2.0 * Math.PI / EarthDayTicks;

        private static double ComputeEarthGamma()
        {
            double cv = 0.7808 * Rgas / (1.4 - 1.0)
                + 0.2095 * Rgas / (1.4 - 1.0)
                + 0.0093 * Rgas / (1.667 - 1.0)
                + 0.0004 * Rgas / (1.3 - 1.0);
            return 1.0 + Rgas / cv;
        }

        private sealed class Fixture : IDisposable
        {
            private readonly Harmony patch = new("PFL.Tests.AircraftFreeFlightRepro");
            private readonly PioneerFrameworkLiteSettings? previousSettings;
            public readonly SpaceAiRuntimeTestHost Host;
            public readonly RocketLaunchController LaunchController;
            public readonly CelestialBodyInfo Earth;

            public Fixture()
            {
                errorSink.Clear();
                previousSettings = PioneerFrameworkLiteMod.Settings;
                PioneerFrameworkLiteMod.Settings = new PioneerFrameworkLiteSettings();
                Host = new SpaceAiRuntimeTestHost();
                Earth = SetBody(Host);
                LaunchController = new RocketLaunchController(Host.Game);
                Host.Game.components.Add(LaunchController);

                foreach (var method in typeof(Messages).GetMethods().Where(m => m.Name == nameof(Messages.Message)))
                    patch.Patch(method, prefix: new HarmonyMethod(typeof(AircraftFreeFlightReproTests), nameof(SkipMessage)));
                foreach (var method in typeof(Log).GetMethods(BindingFlags.Public | BindingFlags.Static)
                             .Where(m => m.Name == nameof(Log.Error) && m.GetParameters().Length == 1 &&
                                         m.GetParameters()[0].ParameterType == typeof(string)))
                    patch.Patch(method, prefix: new HarmonyMethod(typeof(AircraftFreeFlightReproTests), nameof(CaptureError)));
                var canRead = AccessTools.Method(typeof(SteeringInputHost), "CanReadKeyboard");
                Assert.NotNull(canRead);
                patch.Patch(canRead, prefix: new HarmonyMethod(typeof(AircraftFreeFlightReproTests), nameof(AlwaysCanRead)));
            }

            public void Dispose()
            {
                SteeringController.Close();
                patch.UnpatchAll(patch.Id);
                Host.Dispose();
                PioneerFrameworkLiteMod.Settings = previousSettings;
            }
        }

        private static CelestialBodyInfo SetBody(SpaceAiRuntimeTestHost host)
        {
            var mgr = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools.Field(typeof(CelestialBodyManager), "bodiesById")!
                .GetValue(mgr)!;
            table[0] = table[0] with
            {
                radius = PlanetRadius,
                gravitationalParameter = PlanetMu,
                dayLengthTicks = EarthDayTicks,
                hasSurface = true,
                atmosphereThickness = EarthTopAltitude,
                atmosphereRho0 = EarthRho0,
                atmosphereScaleHeight = EarthScaleHeight,
                atmospherePressurePascals = EarthPressurePa,
                atmosphereTemperatureKelvin = EarthTemperatureK,
                atmosphereSoundSpeedMps = EarthSoundSpeed,
            };
            // 测试宿主把 initialized 直接置 true，跳过生产 EnsureInitialized 的预暖；显式建一次剖面。
            _ = table[0].Atmosphere;
            return table[0];
        }

        // ── 气动数据：与 1.7/Defs/Aero/Airfoil_Debug.xml + AeroPart_Debug.xml 同值 ──

        private static AirfoilDef AircraftAirfoil()
        {
            var airfoil = new AirfoilDef { defName = "PF_Airfoil_AircraftRepro", label = "repro" };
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

        private static AeroPartDef AircraftAeroDef()
        {
            var airfoil = AircraftAirfoil();
            return new AeroPartDef
            {
                defName = "PF_AeroPart_AircraftRepro",
                label = "repro",
                surfaces = new List<AeroSurfaceDef>
                {
                    new()
                    {
                        kind = AeroSurfaceKind.Wing, channel = AeroControlChannel.None,
                        positionX = 0f, positionY = 0.6f, positionZ = 0f,
                        spanMeters = 12f, areaSquareMeters = 16f, airfoil = airfoil,
                    },
                    new()
                    {
                        kind = AeroSurfaceKind.ControlSurface, channel = AeroControlChannel.Pitch,
                        positionX = 0f, positionY = 0.6f, positionZ = -3.5f,
                        spanMeters = 5f, areaSquareMeters = 3f, airfoil = airfoil,
                        maxDeflectionDeg = 25f, deflectionRateDegPerSec = 60f, actuatorTorqueNm = 5000f,
                    },
                    new()
                    {
                        kind = AeroSurfaceKind.ControlSurface, channel = AeroControlChannel.Roll,
                        positionX = 5f, positionY = 0.6f, positionZ = 0f,
                        spanMeters = 2f, areaSquareMeters = 1.5f, airfoil = airfoil,
                        maxDeflectionDeg = 20f, deflectionRateDegPerSec = 80f, actuatorTorqueNm = 3000f,
                        controlSign = 1f,
                    },
                    new()
                    {
                        kind = AeroSurfaceKind.ControlSurface, channel = AeroControlChannel.Roll,
                        positionX = -5f, positionY = 0.6f, positionZ = 0f,
                        spanMeters = 2f, areaSquareMeters = 1.5f, airfoil = airfoil,
                        maxDeflectionDeg = 20f, deflectionRateDegPerSec = 80f, actuatorTorqueNm = 3000f,
                        controlSign = -1f,
                    },
                    new()
                    {
                        kind = AeroSurfaceKind.ControlSurface, channel = AeroControlChannel.Yaw,
                        positionX = 0f, positionY = 1.6f, positionZ = -3.5f, rollDeg = 90f,
                        spanMeters = 2f, areaSquareMeters = 1.5f, airfoil = airfoil,
                        maxDeflectionDeg = 25f, deflectionRateDegPerSec = 60f, actuatorTorqueNm = 3000f,
                    },
                },
            };
        }

        // ── G4 配置矩阵（与 AircraftFreeFlightProbeRunner 的 A/B/C/D 对齐） ──

        private sealed class G4Config
        {
            public string Name = "";
            public bool GravityMask;
            public bool CollisionExempt;
            public bool HoldTarget;
            public bool SteeringOpen;

            public static readonly G4Config A = new()
            { Name = "A 掩码+豁免+保持", GravityMask = true, CollisionExempt = true, HoldTarget = true };
            public static readonly G4Config B = new()
            { Name = "B 真实重力+保持+碰撞", GravityMask = false, CollisionExempt = false, HoldTarget = true };
            public static readonly G4Config C = new()
            { Name = "C 掩码+无保持+碰撞", GravityMask = true, CollisionExempt = false, HoldTarget = false };
            public static readonly G4Config D = new()
            { Name = "D 真实重力+无保持+碰撞(G4)", GravityMask = false, CollisionExempt = false, HoldTarget = false };
            public static readonly G4Config G4Entry = new()
            { Name = "G4 实机入口(真实重力+碰撞+操舵台开)", GravityMask = false, CollisionExempt = false, HoldTarget = false, SteeringOpen = true };
        }

        private readonly struct Sample
        {
            public readonly double T, Alt, VSys, VBody, VAir, Rho, Mach, Mass, Omega, CmdX, ActX;
            public readonly double AlphaDeg, BetaDeg, I1, I2, I3;
            public readonly bool TargetValid, Landed, Alive, UseAero, UseFc;

            public Sample(double t, double alt, double vSys, double vBody, double vAir, double rho, double mach,
                double mass, double omega, double cmdX, double actX, double alphaDeg, double betaDeg,
                double i1, double i2, double i3, bool targetValid, bool landed, bool alive, bool useAero, bool useFc)
            {
                T = t; Alt = alt; VSys = vSys; VBody = vBody; VAir = vAir; Rho = rho; Mach = mach;
                Mass = mass; Omega = omega; CmdX = cmdX; ActX = actX;
                AlphaDeg = alphaDeg; BetaDeg = betaDeg; I1 = i1; I2 = i2; I3 = i3;
                TargetValid = targetValid; Landed = landed; Alive = alive; UseAero = useAero; UseFc = useFc;
            }
        }

        private sealed class FlightRun
        {
            public G4Config Config = null!;
            public SpaceEntityGroup Group = null!;
            public SpaceEntity Entity = null!;
            public SpacePart Part = null!;
            public int GroupId;
            public double MaxAlt = double.NegativeInfinity;
            public double MinAlt = double.PositiveInfinity;
            public double MaxVAir;
            public double MaxVSys;
            public double MaxVBody;
            public double MaxOmega;
            public double DestroyedAt = -1.0;
            public double LandedAt = -1.0;
            public bool Alive = true;
            public Sample Last;
            public readonly List<Sample> Samples = new();
        }

        private static FlightRun Spawn(Fixture f, G4Config cfg)
        {
            double tick = 0.0;
            var (pos, velSurf) = SurfaceFrame.SurfaceState(PlanetRadius + StartAltitude, 0.0, 0.0, EarthOmega, tick);
            DVector3 up = pos.normalized;
            DVector3 east = SurfaceFrame.SurfaceVelocity(pos, EarthOmega).normalized;
            DVector3 velocity = velSurf + east * StartAirspeed;
            DQuaternion rotation = (DQuaternion)UnityEngine.Quaternion.LookRotation(
                (UnityEngine.Vector3)east, (UnityEngine.Vector3)up);

            var group = new SpaceEntityGroup(f.Host.Space.AllocGroupId(), 9)
            {
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
                CelestialBodyId = 0,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)pos,
                velocitySystem = (SystemVec3)velocity,
                rotation = rotation,
            };
            f.Host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(f.Host.Space.AllocEntityId(), 9)
            {
                GroupId = group.GroupId,
                HasMap = false,
                IsMapArchived = false,
                IsCollidable = true,
                IsMovable = true,
                CanInteract = false,
                IsSelectable = true,
                IsAffectedByGravity = true,
            };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetRotation((UnityEngine.Quaternion)rotation);

            var propellant = new PropellantDef { defName = "PF_Propellant_Chemical" };
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Aircraft_Debug",
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 6),
                hp = 100f,
                aeroDef = AircraftAeroDef(),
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
                massKg = 600.0,
            });
            part.AddComponent(new ControlCoreComponentData());
            entity.SetParts(new List<SpacePart> { part });
            // ⚠ 测试宿主没有 PropellantDef 的 DefDatabase：BuildForMapless 必须带注入的 lookup，
            // 且之后不能再调用 entity.InvalidateStats()（会触发 RebuildMapless 走默认 DefDatabase，
            // 把刚建好的推进/燃料清空 ⇒ 气动质量会变成 1200 而不是生产的 1800）。
            Assert.True(PartPropulsionBuilder.BuildForMapless(entity,
                name => name == propellant.defName ? propellant : null));
            Assert.Equal(600.0, entity.TotalPropellantMass, 6);
            f.Host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);

            // B6g：生成即置位，HUD/首帧手动输入在首步建表前可用（生产 SpawnAircraftDebug 同口径）。
            group.useFlightControl = true;
            group.exemptPlanetCollision = cfg.CollisionExempt;
            if (cfg.GravityMask)
                Assert.True(group.SetGravityMask(new List<int> { 0 }), "引力掩码应设置成功");
            if (cfg.SteeringOpen)
            {
                SteeringController.Close();
                SteeringController.Open(group.GroupId, true);
            }
            return new FlightRun
            {
                Config = cfg, Group = group, Entity = entity, Part = part, GroupId = group.GroupId,
            };
        }

        private static void ProductionStep(Fixture f, FlightRun run, double tStart, double dt)
        {
            if (run.Config.HoldTarget)
            {
                var g = f.Host.Space.GetGroupById(run.GroupId);
                if (g != null && g.IsActive) g.SetControlTargetOmega(DVector3.zero);
            }
            var step = new PhysicsStep(100, 102, tStart, tStart + dt, TimeScaleLevel.Normal);
            UpdateAllMovementsMi.Invoke(f.Host.Space, new object?[] { null, (PhysicsStep?)step });
        }

        private static Sample ReadSample(Fixture f, FlightRun run, double t)
        {
            var g = run.Group;
            DVector3 pos = g.CurrentOrbit.positionSystem.v;
            DVector3 vel = g.CurrentOrbit.velocitySystem.v;
            double alt = pos.magnitude - PlanetRadius;
            DVector3 co = SurfaceFrame.SurfaceVelocity(pos, EarthOmega);
            DVector3 vAir = vel - co;
            double rho = alt < EarthTopAltitude ? f.Earth.Atmosphere.Sample(alt).density : 0.0;
            double mach = vAir.magnitude / EarthSoundSpeed;
            double mass = run.Entity.TotalMass + run.Entity.TotalPropellantMass;
            DVector3 body = vAir.magnitude > 0.0
                ? DVector3.Rotate(vAir, DQuaternion.Inverse(g.CurrentOrbit.rotation)) / vAir.magnitude
                : DVector3.zero;
            double alphaDeg = Math.Atan2(body.y, Math.Sqrt(body.x * body.x + body.z * body.z)) * 180.0 / Math.PI;
            double betaDeg = Math.Atan2(body.x, body.z) * 180.0 / Math.PI;
            var inertia = g.InertiaResult;
            return new Sample(t, alt, vel.magnitude, g.velocityBody.magnitude, vAir.magnitude, rho, mach, mass,
                g.angularVelocity.magnitude, g.flightControlCommand.x, g.flightControlActual.x,
                alphaDeg, betaDeg, inertia.p1, inertia.p2, inertia.p3,
                g.controlTargetValid, g.landed, g.IsActive, g.useAeroTable, g.useFlightControl);
        }

        private static void Record(Fixture f, FlightRun run, double t)
        {
            Sample s = ReadSample(f, run, t);
            run.Last = s;
            run.Samples.Add(s);
            if (s.Alt > run.MaxAlt) run.MaxAlt = s.Alt;
            if (s.Alt < run.MinAlt) run.MinAlt = s.Alt;
            if (s.VAir > run.MaxVAir) run.MaxVAir = s.VAir;
            if (s.VSys > run.MaxVSys) run.MaxVSys = s.VSys;
            if (s.VBody > run.MaxVBody) run.MaxVBody = s.VBody;
            if (s.Omega > run.MaxOmega) run.MaxOmega = s.Omega;
        }

        private static FlightRun Run(Fixture f, G4Config cfg, double totalSeconds,
            Action<FlightRun>? configure = null)
            => RunWithDt(f, cfg, totalSeconds, PhysicsDt, configure);

        private static FlightRun RunWithDt(Fixture f, G4Config cfg, double totalSeconds, double dt,
            Action<FlightRun>? configure = null)
        {
            var run = Spawn(f, cfg);
            configure?.Invoke(run);
            Record(f, run, 0.0);
            double t = 0.0;
            while (t < totalSeconds)
            {
                var before = f.Host.Space.GetGroupById(run.GroupId);
                if (before == null || !before.IsActive)
                {
                    run.Alive = false;
                    run.DestroyedAt = t;
                    break;
                }
                if (before.landed)
                {
                    run.LandedAt = t;
                    break;
                }
                ProductionStep(f, run, t, dt);
                t += dt;
                var after = f.Host.Space.GetGroupById(run.GroupId);
                if (after == null || !after.IsActive)
                {
                    run.Alive = false;
                    run.DestroyedAt = t;
                    Record(f, run, t);
                    break;
                }
                Record(f, run, t);
                if (after.landed)
                {
                    run.LandedAt = t;
                    break;
                }
            }
            return run;
        }

        private static string Describe(FlightRun r)
        {
            string s = $"[{r.Config.Name}] alive={r.Alive} destroyedAt={r.DestroyedAt:F1}s landedAt={r.LandedAt:F1}s " +
               $"alt=[{r.MinAlt:F1},{r.MaxAlt:F1}] lastAlt={r.Last.Alt:F1} max|vSys|={r.MaxVSys:F1} " +
               $"max|vBody|={r.MaxVBody:F1} max|vAir|={r.MaxVAir:F1} max|ω|={r.MaxOmega:F4} " +
               $"last|vAir|={r.Last.VAir:F1} lastMach={r.Last.Mach:F4} lastRho={r.Last.Rho:F5} " +
               $"lastCmd=({r.Last.CmdX:F3}) lastAct=({r.Last.ActX:F3}) lastTargetValid={r.Last.TargetValid} " +
               $"errors={errorSink.Count}";
            int n = r.Samples.Count;
            int stride = Math.Max(1, n / 16);
            for (int i = 0; i < n; i += stride)
            {
                var p = r.Samples[i];
                s += $"\n  t={p.T:F1} alt={p.Alt:F1} vSys={p.VSys:F1} vAir={p.VAir:F1} M={p.Mach:F3} " +
                     $"α={p.AlphaDeg:F1} β={p.BetaDeg:F1} ω={p.Omega:F3} cmd={p.CmdX:F3} act={p.ActX:F3} " +
                     $"m={p.Mass:F0} I=({p.I1:F0},{p.I2:F0},{p.I3:F0}) aero={p.UseAero} fc={p.UseFc} " +
                     $"tv={p.TargetValid} alive={p.Alive}";
            }
            return s;
        }

        [Fact]
        public void Fixture_EarthDerivedParameters_AndSpawnState_MatchG4()
        {
            using var f = new Fixture();
            // 生产 Earth 导出值（P0-3）：rho0≈1.2252、H≈10338 m、γ≈1.4015、a≈340.46 m/s。
            Assert.InRange(EarthRho0, 1.22, 1.23);
            Assert.InRange(EarthScaleHeight, 10300.0, 10350.0);
            Assert.InRange(EarthGamma, 1.39, 1.42);
            Assert.InRange(EarthSoundSpeed, 339.0, 342.0);
            Assert.InRange(f.Earth.Atmosphere.Sample(StartAltitude).density, 0.74, 0.78);

            var run = Spawn(f, G4Config.D);
            // 无 Map 单 part 飞行控制/自动 T2 的前置：下一物理步建表前 useFlightControl 已置位。
            Assert.True(run.Group.useFlightControl);
            Assert.False(run.Group.exemptPlanetCollision);
            Assert.False(run.Group.IsGravityIgnored(0));
            // 初始：共转 + 东向 50 m/s，空速 = 50 m/s。
            Assert.InRange(run.Group.CurrentOrbit.velocitySystem.magnitude, 560.0, 590.0);
            DVector3 vAir = run.Group.CurrentOrbit.velocitySystem.v
                - SurfaceFrame.SurfaceVelocity(run.Group.CurrentOrbit.positionSystem.v, EarthOmega);
            Assert.InRange(vAir.magnitude, 49.0, 51.0);
            Assert.InRange(run.Group.CurrentOrbit.positionSystem.v.magnitude - PlanetRadius, 4999.0, 5001.0);
        }

        [Fact]
        public void ConfigA_GravityMaskExemptHold_StaysAtAltitudeWithBoundedSpeed()
        {
            using var f = new Fixture();
            var run = Run(f, G4Config.A, totalSeconds: 60.0);
            Assert.True(run.Alive, Describe(run));
            Assert.True(run.DestroyedAt < 0.0, Describe(run));
            Assert.True(run.Group.useAeroTable && run.Group.aeroTable != null, Describe(run));
            Assert.True(run.Group.aeroTable!.hasControlSurfaces && run.Group.useFlightControl, Describe(run));
            // 引力被掩码忽略 + 仅阻力 → 高度基本不动、空速从 50 m/s 衰减（60 s 后约 23 m/s）。
            Assert.True(run.MaxAlt - run.MinAlt < 50.0, Describe(run));
            Assert.True(run.MaxVAir < 60.0, Describe(run));
            Assert.True(run.Last.VAir < 40.0, Describe(run));
            Assert.True(run.MaxOmega < 0.01, Describe(run));
            Assert.True(run.Group.IsGravityIgnored(0), Describe(run));
        }

        [Fact]
        public void ConfigB_RealGravityHoldCollision_ImpactsPlausibly()
        {
            using var f = new Fixture();
            var run = Run(f, G4Config.B, totalSeconds: 90.0);
            // 真实重力 + 无推进：物理上应保持有界（小步长下是带 P0-1 姿态保持的滑翔/缓降，
            // 90 s 内仍可存活；dt=2 s 下当前实现在 40 s 出现 11.6 km/s / 1851 rad/s 的积分发散）。
            Assert.True(run.MaxVAir < 1000.0, Describe(run));
            Assert.True(run.MaxVSys < 2000.0, Describe(run));
            Assert.True(run.MaxVBody < 2000.0, Describe(run));
            Assert.True(run.MaxOmega < 20.0, Describe(run));
            Assert.True(run.Last.Alt > 3000.0, Describe(run));   // 小步长/修复后：带姿态保持的缓降滑翔
            Assert.True(run.Last.VAir < 200.0, Describe(run));
            Assert.True(double.IsFinite(run.Last.VAir) && double.IsFinite(run.Last.Alt), Describe(run));
        }

        [Theory]
        [InlineData(0.05)]
        [InlineData(1.0 / 30.0)]
        public void ConfigB_RealGravityHoldCollision_DtDependence(double dt)
        {
            using var f = new Fixture();
            var run = RunWithDt(f, G4Config.B, totalSeconds: 90.0, dt: dt);
            Assert.True(run.MaxVAir < 1000.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.MaxVSys < 2000.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.MaxOmega < 20.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(double.IsFinite(run.Last.VAir) && double.IsFinite(run.Last.Alt),
                $"[dt={dt:F2}] {Describe(run)}");
        }

        [Fact]
        public void ConfigC_GravityMaskNoHoldCollision_StaysAliveWithBoundedMotion()
        {
            using var f = new Fixture();
            var run = Run(f, G4Config.C, totalSeconds: 60.0);
            // 无保持配置：气动力矩会把飞机转起来（诊断组，只判有界，不要求稳定）。
            Assert.True(run.Alive, Describe(run));
            Assert.True(run.Group.useAeroTable && run.Group.aeroTable != null, Describe(run));
            Assert.True(run.MaxAlt - run.MinAlt < 1000.0, Describe(run));
            Assert.True(run.MaxVAir < 200.0, Describe(run));
            Assert.True(run.MaxVSys < 700.0, Describe(run));
            Assert.True(run.MaxOmega < 20.0, Describe(run));
        }

        [Fact]
        public void ConfigD_RealGravityNoHoldCollision_ImpactsPlausibly()
        {
            using var f = new Fixture();
            var run = Run(f, G4Config.D, totalSeconds: 90.0);
            Assert.True(run.MaxVAir < 1000.0, Describe(run));
            Assert.True(run.MaxVSys < 2000.0, Describe(run));
            Assert.True(run.MaxVBody < 2000.0, Describe(run));
            Assert.True(run.MaxOmega < 20.0, Describe(run));
        }

        // 2026-12-24：子步移除后 T2 大气组的精度由时间尺度限制保证（生产步长 = Combat dt=1/30 s）；
        // 保留小步长对照（0.5/0.25/0.05 为原先已知稳定区），不再要求 dt≥1 单步稳定。
        [Theory]
        [InlineData(0.5)]
        [InlineData(0.25)]
        [InlineData(0.05)]
        [InlineData(1.0 / 30.0)]
        public void DtDependence_ConfigD_FreeFall(double dt)
        {
            using var f = new Fixture();
            _ = dt;
            var run = RunWithDt(f, G4Config.D, totalSeconds: 40.0, dt: dt);
            Assert.True(run.MaxVAir < 1000.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.MaxOmega < 20.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.MaxVSys < 2000.0, $"[dt={dt:F2}] {Describe(run)}");
        }

        [Theory]
        [InlineData(0.05)]
        [InlineData(1.0 / 30.0)]
        public void FullFlight_ManualPitchAndThrottle_ProductionStepBounded(double dt)
        {
            using var f = new Fixture();
            var run = RunWithDt(f, G4Config.G4Entry, totalSeconds: 10.0, dt: dt, configure: r =>
            {
                SteeringController.KeyForward = true;
                SteeringController.KeyPitchU = true;
            });
            Assert.True(run.Alive, $"[dt={dt:F2}] {Describe(run)}");
            double fuelUsed = 600.0 - run.Entity.TotalPropellantMass;
            Assert.InRange(fuelUsed, 35.0, 60.0);
            Assert.True(run.Last.VAir < 400.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.MaxOmega < 30.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.Last.CmdX < -0.5, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.Last.ActX < -0.05, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(double.IsFinite(run.Last.Alt) && double.IsFinite(run.Last.VSys),
                $"[dt={dt:F2}] {Describe(run)}");
        }

        [Theory]
        [InlineData(0.05)]
        [InlineData(1.0 / 30.0)]
        public void FullFlight_TrimAndThrottle_ThirtySecondsBounded(double dt)
        {
            using var f = new Fixture();
            var run = RunWithDt(f, G4Config.G4Entry, totalSeconds: 30.0, dt: dt, configure: r =>
            {
                r.Group.flightTrimCommand = new DVector3(-0.15, 0.0, 0.0);   // 抬头配平
                SteeringController.KeyForward = true;
            });
            Assert.True(run.Alive, $"[dt={dt:F2}] {Describe(run)}");
            double fuelUsed = 600.0 - run.Entity.TotalPropellantMass;
            Assert.InRange(fuelUsed, 120.0, 180.0);   // 5 kg/s × 30 s ≈ 150 kg
            Assert.True(run.Last.VAir < 400.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.MaxOmega < 30.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.Last.Alt > 4000.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(double.IsFinite(run.Last.Alt) && double.IsFinite(run.Last.VSys),
                $"[dt={dt:F2}] {Describe(run)}");
        }

        [Fact]
        public void ManualAndSasGoals_ReleaseOnSteeringCloseOrSwitch()
        {
            using var f = new Fixture();
            var runA = Spawn(f, G4Config.G4Entry);
            // 手动接管：写操纵面命令、清 P0-1 目标；本步 StepFlightControl 已按速率开始偏转。
            SteeringController.KeyPitchU = true;
            ProductionStep(f, runA, 0.0, CombatDt);
            Assert.True(runA.Group.flightControlCommand.x < -0.5, "手动抬头命令应写入");
            Assert.False(runA.Group.flightControlCommandFromAllocation);
            Assert.False(runA.Group.controlTargetValid);
            Assert.True(runA.Group.flightControlActual.x < 0.0, "操纵面应已开始偏转");
            SteeringController.ClearHeldInput();

            // 关台：旧组手动命令/目标释放，实际偏转由 StepFlightControl 按速率回中（不瞬跳）。
            double actBeforeClose = runA.Group.flightControlActual.x;
            SteeringController.Close();
            ProductionStep(f, runA, CombatDt, CombatDt);
            Assert.Equal(0.0, runA.Group.flightControlCommand.magnitude, 9);
            Assert.False(runA.Group.controlTargetValid);
            Assert.False(runA.Group.flightControlCommandFromAllocation);
            Assert.True(Math.Abs(runA.Group.flightControlActual.x) <= Math.Abs(actBeforeClose) + 1e-12);

            // 切组：重新打开 A 给手动命令，再切到 B；A 的旧命令/目标应被释放。
            SteeringController.Open(runA.Group.GroupId, true);
            SteeringController.KeyPitchU = true;
            ProductionStep(f, runA, 2 * CombatDt, CombatDt);
            Assert.True(runA.Group.flightControlCommand.x < -0.5);
            SteeringController.ClearHeldInput();
            var runB = Spawn(f, G4Config.G4Entry);
            ProductionStep(f, runB, 0.0, CombatDt);
            Assert.Equal(0.0, runA.Group.flightControlCommand.magnitude, 9);
            Assert.False(runA.Group.controlTargetValid);
        }

        [Fact]
        public void AeroPrecision_AtmosphericT2GroupRequestsCombat()
        {
            using var f = new Fixture();
            var run = Spawn(f, G4Config.A);
            // 新组 useFlightControl 且尚未评估 ⇒ 首步先降档保护。
            Assert.False(run.Group.aeroPrecisionEvaluated);
            Assert.True(f.Host.Space.RequiresAeroPrecision);
            ProductionStep(f, run, 0.0, CombatDt);
            Assert.True(run.Group.aeroPrecisionContextThisStep);
            Assert.True(run.Group.aeroPrecisionNeeded);
            Assert.True(f.Host.Space.RequiresAeroPrecision);
            // 脱离大气/落地后不再要求气动精度（用 landed 早退模拟；下一步 PrepareAeroPrecisionPlan 清标记）。
            run.Group.landed = true;
            ProductionStep(f, run, CombatDt, CombatDt);
            Assert.False(run.Group.aeroPrecisionNeeded);
            Assert.False(f.Host.Space.RequiresAeroPrecision);
        }

        [Fact]
        public void G4RealFlightEntry_SteeringOpenNoKeys_DoesNotBlowUp()
        {
            using var f = new Fixture();
            var run = Run(f, G4Config.G4Entry, totalSeconds: 90.0);
            // G4 实机入口 = AircraftFlightDemoRunner：打开 SteeringController 且不按键。
            // ApplySteeringCore 无 Map 分支在无手动/配平/SAS 时每步设 P0-1 目标 0（姿态保持）。
            // 小步长下为滑翔/缓降；dt=2 s 下当前实现 1204 rad/s 角速度 + 2.6 km/s 逃逸（B6b-2 待修）。
            Assert.True(run.MaxVAir < 1000.0, Describe(run));
            Assert.True(run.MaxVSys < 2000.0, Describe(run));
            Assert.True(run.MaxVBody < 2000.0, Describe(run));
            Assert.True(run.MaxOmega < 20.0, Describe(run));
            Assert.True(run.Last.Alt > 3000.0, Describe(run));   // 小步长/修复后：带姿态保持的缓降滑翔
            Assert.True(run.Last.VAir < 200.0, Describe(run));
            Assert.True(double.IsFinite(run.Last.VAir) && double.IsFinite(run.Last.Alt), Describe(run));
        }

        [Theory]
        [InlineData(0.05)]
        [InlineData(1.0 / 30.0)]
        public void G4RealFlightEntry_SteeringOpenNoKeys_DtDependence(double dt)
        {
            using var f = new Fixture();
            var run = RunWithDt(f, G4Config.G4Entry, totalSeconds: 90.0, dt: dt);
            Assert.True(run.MaxVAir < 1000.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.MaxVSys < 2000.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(run.MaxOmega < 20.0, $"[dt={dt:F2}] {Describe(run)}");
            Assert.True(double.IsFinite(run.Last.VAir) && double.IsFinite(run.Last.Alt),
                $"[dt={dt:F2}] {Describe(run)}");
        }

        // ── 2026-12-24 ECC E_model + 手动/SAS 目标级 Exit / 残差账本 ─────────────

        private static void WithPerfProbe(System.Action body)
        {
            var patch = new Harmony("PFL.Tests.AeroModelEcc.PerfProbe");
            patch.Patch(AccessTools.Method(typeof(PerfProbe), nameof(PerfProbe.Mismatch)),
                prefix: new HarmonyMethod(typeof(AircraftFreeFlightReproTests), nameof(SuppressPerfMismatch)));
            bool previous = PerfProbe.Enabled;
            try
            {
                PerfProbe.Enabled = true;
                body();
            }
            finally
            {
                PerfProbe.Enabled = previous;
                patch.UnpatchAll(patch.Id);
            }
        }

        [Fact]
        public void AeroModel_MachOutOfDomain_ExitsHeldManualCommand_RecoversWhenValid()
        {
            using var f = new Fixture();
            var cfg = new G4Config { Name = "E_model", GravityMask = true, CollisionExempt = true };
            var run = Spawn(f, cfg);
            var v0 = run.Group.CurrentOrbit.velocitySystem.v;
            long exitsBefore = f.Host.Space.EccLedger.ExitCount;

            WithPerfProbe(() =>
            {
                run.Group.CurrentOrbit.velocitySystem = (SystemVec3)(v0.normalized * 4000.0);
                run.Group.SetFlightControlCommand(new DVector3(0.5, 0.0, 0.0));
                ProductionStep(f, run, 0.0, CombatDt);

                Assert.Equal(AeroModelFailure.MachOutOfRange, run.Group.aeroModelFailure);
                Assert.True(run.Group.aeroModelInvalidReported);
                Assert.Equal(0.0, run.Group.flightControlCommand.magnitude, 12);
                Assert.Equal(exitsBefore + 1, f.Host.Space.EccLedger.ExitCount);
                Assert.Contains(errorSink, e => e.Contains("[气动·T2·ECC]") && e.Contains("MachOutOfRange")
                    && e.Contains("Exit/ModelInvalid"));

                // 恢复合法 Mach：模型有效清 reported 标志，手动命令不再被 Exit 清除。
                run.Group.CurrentOrbit.velocitySystem = (SystemVec3)v0;
                run.Group.SetFlightControlCommand(new DVector3(0.5, 0.0, 0.0));
                ProductionStep(f, run, CombatDt, CombatDt);

                Assert.Equal(AeroModelFailure.None, run.Group.aeroModelFailure);
                Assert.False(run.Group.aeroModelInvalidReported);
                Assert.True(run.Group.flightControlCommand.x > 0.4,
                    $"恢复合法后命令应保留：{run.Group.flightControlCommand.x:F3}");
                Assert.Equal(exitsBefore + 1, f.Host.Space.EccLedger.ExitCount);
            });
        }

        [Fact]
        public void AeroModel_BoxOnlyReentryMach17_DoesNotRejectOrZeroAero()
        {
            using var f = new Fixture();
            var cfg = new G4Config { Name = "E_model_box_high_mach", GravityMask = true, CollisionExempt = true };
            var run = Spawn(f, cfg);
            // 事故构型：R3 再入试验箭 DMSNF_ReentryVehicle 是单件纯盒（无 aeroRef/翼型）。
            // 首步建表前清空 aeroDef ⇒ BuildSinglePartAeroTable 走纯盒轻表（exactWings == null）。
            run.Part.aeroDef = null;
            run.Part.aeroDefResolved = true;
            var v0 = run.Group.CurrentOrbit.velocitySystem.v;
            const double speed0 = 5811.166;
            run.Group.CurrentOrbit.velocitySystem = (SystemVec3)(v0.normalized * speed0);
            run.Group.SetFlightControlCommand(new DVector3(0.5, 0.0, 0.0));

            WithPerfProbe(() =>
            {
                ProductionStep(f, run, 0.0, CombatDt);

                Assert.Equal(AeroModelFailure.None, run.Group.aeroModelFailure);
                Assert.False(run.Group.aeroModelInvalidReported);
                Assert.True(run.Group.flightControlCommand.x > 0.4,
                    $"纯盒高 Mach 不应触发 ECC Exit 清命令：{run.Group.flightControlCommand.x:F3}");
                Assert.DoesNotContain(errorSink, e => e.Contains("[气动·T2·ECC]"));
                var group = f.Host.Space.GetGroupById(run.GroupId);
                Assert.NotNull(group);
                double speed1 = group!.CurrentOrbit.velocitySystem.v.magnitude;
                Assert.True(speed1 < speed0 - 1.0,
                    $"Mach 17 纯盒必须产生气动减速（不能静默零气动）：speed0={speed0:F3} speed1={speed1:F3}");
            });
        }

        [Fact]
        public void AeroModel_TableMissing_ExitsHeldManualCommand()
        {
            using var f = new Fixture();
            var cfg = new G4Config { Name = "E_model_table", GravityMask = true, CollisionExempt = true };
            var run = Spawn(f, cfg);
            // 空的 AeroPartDef ⇒ BuildSinglePartAeroTable 失败（表缺失，不退回 T1）。
            run.Part.aeroDef = new AeroPartDef { defName = "PF_Aero_Empty_Test", label = "empty" };
            run.Part.aeroDefResolved = true;
            run.Group.SetFlightControlCommand(new DVector3(0.0, 1.0, 0.0));

            ProductionStep(f, run, 0.0, CombatDt);

            Assert.Equal(AeroModelFailure.TableMissing, run.Group.aeroModelFailure);
            Assert.True(run.Group.aeroModelInvalidReported);
            Assert.Equal(0.0, run.Group.flightControlCommand.magnitude, 12);
            Assert.Contains(errorSink, e => e.Contains("[气动·T2·ECC]") && e.Contains("TableMissing"));
        }

        [Fact]
        public void AttitudeClosure_SaturatedSasGoal_RecordsDemandDeliveredResidual()
        {
            using var f = new Fixture();
            var cfg = new G4Config { Name = "E_model_sas", GravityMask = true, CollisionExempt = true };
            var run = Spawn(f, cfg);

            WithPerfProbe(() =>
            {
                run.Group.SetControlTargetOmega(new DVector3(1000.0, 0.0, 0.0));   // 远超额定/实际能力 ⇒ 饱和且残差 >0
                ProductionStep(f, run, 0.0, CombatDt);

                Assert.True(run.Group.attitudeEccEvaluated);
                Assert.Equal(EccOutcome.Partial, run.Group.attitudeEccOutcome);
                Assert.True(run.Group.attitudeEccDemand > run.Group.attitudeEccDelivered,
                    $"demand={run.Group.attitudeEccDemand} delivered={run.Group.attitudeEccDelivered} residual={run.Group.attitudeEccResidual} outcome={run.Group.attitudeEccOutcome} fastPathCheck={run.Group.attitudeEccReason}");
                Assert.True(run.Group.attitudeEccResidual > 0.0);
                Assert.True(f.Host.Space.EccLedger.PartialCount >= 1);
                Assert.True(f.Host.Space.EccLedger.ResidualMax > 0.0);
                Assert.True(f.Host.Space.EccLedger.DemandTotal > 0.0);
            });
        }
    }
}
