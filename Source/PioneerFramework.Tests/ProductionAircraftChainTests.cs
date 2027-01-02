using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// P0-3 批 B9：**生产飞机无界面生产链验收**。
    ///
    /// 走真实生产链：目录 ShipPartDef(aeroRef+presets) → CompRocketAssembler 设计门 / DesignPartAssembler
    /// → LaunchService.LaunchWingedAircraftCore（群/实体/质心/推进/发射条件，无垂直 TWR 门与火箭制导）
    /// → 真实 `UpdateAllMovements(step)`（ApplySteering→物理→CompleteMovementStep 碰撞/着陆）。
    /// 覆盖：装配出翼面/引擎/罐/控制核心、发射启动、手动俯仰/前进油门、SAS、配平、引擎/气动、
    /// 安全触地（LandGroup）与超速坠毁（DestroyGroup）。不依赖 UI/当前场景/游戏时间档。
    /// </summary>
    public class ProductionAircraftChainTests
    {
        static ProductionAircraftChainTests() => ComponentRegistry.RegisterBuiltIns();

        private const double PlanetRadius = 5_000_000.0;
        private const double PlanetMu = 2.0e14;
        private const double FlightAltitude = 5000.0;
        private static readonly PropellantDef Chemical = new() { defName = "PF_Propellant_Chemical" };
        private static PropellantDef? Propellant(string name) => name == Chemical.defName ? Chemical : null;

        // ── 目录 / 气动 Def（与 pf_Aircraft 生产数据同形） ──────────────

        private static AirfoilDef AircraftAirfoil()
        {
            var airfoil = new AirfoilDef { defName = "PF_Airfoil_ChainTest", label = "test" };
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
                defName = "PF_AeroPart_ChainTest", label = "test",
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

        private static ShipPartDef ProductionDef(AeroPartDef? aero, bool withTankPreset = true)
        {
            var presets = new List<PartComponentPreset>
            {
                new() { typeId = "ControlCoreComponentData" },
            };
            if (withTankPreset)
            {
                var tank = new PartComponentPreset { typeId = "PropellantTankComponentData" };
                tank.parameters.Add(new PartComponentPresetParam { key = "capacityKg", value = "600" });
                tank.parameters.Add(new PartComponentPresetParam { key = "propellant", value = "PF_Propellant_Chemical" });
                tank.parameters.Add(new PartComponentPresetParam { key = "massKg", value = "600" });
                presets.Insert(0, tank);
            }
            return new ShipPartDef
            {
                defName = "PF_ShipPart_AircraftChainTest",
                label = "单part小飞机（生产链测试）",
                category = "thruster",
                massKg = 1200f,
                boundsX = 2f, boundsY = 2f, boundsZ = 6f,
                exhaustVelocity = 1500f,
                massFlowRate = 5f,
                propellantDefName = "PF_Propellant_Chemical",
                tankCapacityKg = withTankPreset ? 600f : 0f,
                tankInitialKg = withTankPreset ? 600f : 0f,
                aeroRef = aero,
                presets = presets,
                // 生产链 StartBuild 需要真实物料报价；测试环境没有完整物品库，给测试件显式物料（不改变生产 XML/默认报价）。
                assemblyCost = new List<ThingDefCountClass>
                {
                    new(new ThingDef { defName = "Steel", label = "Steel", category = ThingCategory.Item, stackLimit = 75 }, 60),
                    new(new ThingDef { defName = "ComponentIndustrial", label = "ComponentIndustrial", category = ThingCategory.Item, stackLimit = 50 }, 2)
                },
            };
        }

        private static RocketDesignSpec Spec(ShipPartDef def)
        {
            return new RocketDesignSpec
            {
                CabinType = RocketCabinType.None,
                frameSize = 3,
                mapWidth = 50,
                mapHeight = 50,
                fuelAmount = 600f,
                parts = new List<DesignPartSpec>
                {
                    new()
                    {
                        defName = def.defName, category = def.category,
                        quantity = 1, parallelCount = 1, stageId = 0, installPosition = "engine",
                    },
                },
            };
        }

        // ── 夹具：真实 UpdateAllMovements(step) + 输入补丁 ──────────────

        private static readonly MethodInfo UpdateAllMovementsMi =
            typeof(SpaceGameComp).GetMethod("UpdateAllMovements",
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(TimeScaleManager), typeof(PhysicsStep?) }, null)!;

        private static bool SkipMessage() => false;

        private static bool AlwaysCanRead(ref bool __result)
        {
            __result = true;
            return false;
        }

        private sealed class Fixture : IDisposable
        {
            private readonly Harmony patch = new("PFL.Tests.ProductionAircraftChain");
            private readonly PioneerFrameworkLiteSettings? previousSettings;
            public readonly SpaceAiRuntimeTestHost Host;
            public readonly RocketLaunchController LaunchController;

            public Fixture(double mu)
            {
                previousSettings = PioneerFrameworkLiteMod.Settings;
                PioneerFrameworkLiteMod.Settings = new PioneerFrameworkLiteSettings();
                Host = new SpaceAiRuntimeTestHost();
                SetBody(Host, mu);
                LaunchController = new RocketLaunchController(Host.Game);
                Host.Game.components.Add(LaunchController);
                foreach (var method in typeof(Messages).GetMethods().Where(m => m.Name == nameof(Messages.Message)))
                    patch.Patch(method, prefix: new HarmonyMethod(typeof(ProductionAircraftChainTests), nameof(SkipMessage)));
                var canRead = AccessTools.Method(typeof(SteeringInputHost), "CanReadKeyboard");
                Assert.NotNull(canRead);
                patch.Patch(canRead, prefix: new HarmonyMethod(typeof(ProductionAircraftChainTests), nameof(AlwaysCanRead)));
            }

            public void Dispose()
            {
                SteeringController.Close();
                patch.UnpatchAll(patch.Id);
                Host.Dispose();
                PioneerFrameworkLiteMod.Settings = previousSettings;
            }
        }

        private static void SetBody(SpaceAiRuntimeTestHost host, double mu)
        {
            var mgr = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools.Field(typeof(CelestialBodyManager), "bodiesById")!.GetValue(mgr)!;
            table[0] = table[0] with
            {
                radius = PlanetRadius,
                gravitationalParameter = mu,
                dayLengthTicks = 1e18,   // 共转≈0：空速与体轴速度同口径
                hasSurface = true,
                atmosphereThickness = 100_000,
                atmosphereRho0 = 1.225,
                atmosphereScaleHeight = 10_339,
                atmospherePressurePascals = 101_325,
                atmosphereTemperatureKelvin = 288.15,
                atmosphereSoundSpeedMps = 340.3,
            };
            _ = table[0].Atmosphere;   // 测试宿主 initialised=true 绕过生产预暖；显式建一次（同 B8）
        }

        /// <summary>生产物理步（UpdateAllMovements 全量；不含 TimeScaleManager 批次提交/渲染）。
        /// 2026-12-24：T2 大气组生产步长 = 时间尺度精度限制强制的 Combat 1/60× ⇒ dt=1/30 s。</summary>
        private const double CombatDt = 1.0 / 30.0;

        private static void ProductionStep(Fixture f, double dt, double tick)
        {
            var level = dt <= CombatDt + 1e-12 ? TimeScaleLevel.Combat : TimeScaleLevel.Normal;
            var step = new PhysicsStep(100, 102, tick, tick + dt, level);
            UpdateAllMovementsMi.Invoke(f.Host.Space, new object[] { null, (PhysicsStep?)step });
        }

        private static DQuaternion LevelRotation() => DQuaternion.AngleAxis(-Math.PI * 0.5, DVector3.forward);

        private static SpaceEntity SpawnAircraft(Fixture f, RocketDesignSpec spec, ShipPartDef def,
            DVector3 pos, DVector3 vel, DQuaternion rot, out SpaceEntityGroup group)
        {
            SpaceEntity? entity = LaunchService.LaunchWingedAircraftCore(spec, 9, 0, pos, vel, rot, debug: true,
                out SpaceEntityGroup? launched, out string? failure,
                catalogLookup: name => name == def.defName ? def : null, propellantLookup: Propellant);
            Assert.Null(failure);
            Assert.NotNull(entity);
            Assert.NotNull(launched);
            group = launched!;
            return entity!;
        }

        // ── 判据 ─────────────────────────────────────────────────────

        [Fact]
        public void CatalogAircraft_AssemblyGatesAndWings_AreProductionWired()
        {
            var aero = AircraftAeroDef();
            var def = ProductionDef(aero);
            Func<string, ShipPartDef?> lookup = name => name == def.defName ? def : null;
            var spec = Spec(def);

            // 单 part 多角色（thruster + presets 罐/控制核心）必须被设计门认可。
            Assert.True(spec.IsValid(out string fail, lookup), fail);
            var comp = new CompRocketAssembler();
            Assert.True(comp.AddPart(def));
            Assert.Equal(1, comp.ControlCountWith(lookup));
            Assert.Equal(1, comp.TankCountInStage(0, lookup));
            Assert.True(comp.ActiveStageReadyWith(lookup));
            Assert.True(comp.StartBuild(out string why, lookup), why);

            // 装配出的 part 必须带翼面/操纵面、引擎、600kg 罐、控制核心。
            var parts = DesignPartAssembler.BuildParts(spec, 50, 50, out _, lookup,
                includeUnknownDefs: false, includeCabin: false);
            var part = Assert.Single(parts);
            Assert.Same(aero, part.aeroDef);
            Assert.True(part.aeroDefResolved);
            Assert.Equal(def.defName, part.defName);
            Assert.NotNull(part.GetComponent<EngineComponentData>());
            var tank = part.GetComponent<PropellantTankComponentData>();
            Assert.NotNull(tank);
            Assert.Equal(600.0, tank!.capacityKg, 3);
            Assert.Equal(600.0, tank.massKg, 3);
            Assert.NotNull(part.GetComponent<ControlCoreComponentData>());
        }

        [Fact]
        public void WingedAircraftDesign_DetectedByCatalogTraits()
        {
            var def = ProductionDef(AircraftAeroDef());
            Func<string, ShipPartDef?> lookup = name => name == def.defName ? def : null;
            Assert.True(LaunchService.IsWingedAircraftSpec(Spec(def), lookup));

            var noAero = ProductionDef(null);
            Func<string, ShipPartDef?> lookup2 = name => name == noAero.defName ? noAero : null;
            Assert.False(LaunchService.IsWingedAircraftSpec(Spec(noAero), lookup2));
        }

        [Fact]
        public void LaunchWingedAircraftCore_SpawnsWingedAircraftWithoutVerticalGuidance()
        {
            using var f = new Fixture(PlanetMu);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            var pos = new DVector3(PlanetRadius + FlightAltitude, 0, 0);
            var vel = new DVector3(0, 0, 50);
            var rot = LevelRotation();

            var entity = SpawnAircraft(f, spec, def, pos, vel, rot, out var group);

            Assert.Equal(0, group.CelestialBodyId);
            Assert.True(group.IsActive && group.IsMovable && group.IsCollidable);
            Assert.False(group.exemptPlanetCollision);   // 真实碰撞/着陆
            Assert.False(group.landed);
            Assert.False(entity.HasMap);
            Assert.True(entity.HasPropulsionData);
            Assert.Equal(600.0, entity.TotalPropellantMass, 3);
            Assert.NotNull(entity.Parts[0].aeroDef);
            Assert.Empty(f.LaunchController.ActiveLaunches);   // 不进火箭垂直爬升制导

            // T2 表/飞行控制接通（aeroRef → part.aeroDef → 自动 T2）。
            group.aeroInMediumThisStep = true;   // 2026-12-25 惰性气动：直调 Prepare 需显式在大气内
            AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables")!.Invoke(f.Host.Space, null);
            Assert.True(group.useAeroTable);
            Assert.NotNull(group.aeroTable);
            Assert.True(group.aeroTable!.hasControlSurfaces);
            Assert.True(group.useFlightControl);
        }

        [Fact]
        public void LaunchWingedAircraftCore_RejectsWinglessOrFuelEmptyDesign_AndCleansUp()
        {
            using var f = new Fixture(PlanetMu);
            int before = f.Host.Space.GetAllGroups().Count();

            // 无翼面设计
            var noAero = ProductionDef(null);
            Func<string, ShipPartDef?> lookupNoAero = name => name == noAero.defName ? noAero : null;
            Assert.Null(LaunchService.LaunchWingedAircraftCore(Spec(noAero), 9, 0,
                new DVector3(PlanetRadius + FlightAltitude, 0, 0), new DVector3(0, 0, 50), LevelRotation(),
                debug: true, out _, out string? reason1, lookupNoAero, Propellant));
            Assert.Contains("翼面", reason1);
            Assert.Equal(before, f.Host.Space.GetAllGroups().Count());

            // 有翼面但无罐（燃料 0）：发射条件必须拒绝并清理群
            var noTank = ProductionDef(AircraftAeroDef(), withTankPreset: false);
            Func<string, ShipPartDef?> lookupNoTank = name => name == noTank.defName ? noTank : null;
            Assert.Null(LaunchService.LaunchWingedAircraftCore(Spec(noTank), 9, 0,
                new DVector3(PlanetRadius + FlightAltitude, 0, 0), new DVector3(0, 0, 50), LevelRotation(),
                debug: true, out _, out string? reason2, lookupNoTank, Propellant));
            Assert.Contains("燃料不足", reason2);
            Assert.Equal(before, f.Host.Space.GetAllGroups().Count());
        }

        [Fact]
        public void ProductionAircraft_ManualPitchAndThrottle_ConsumesFuelAndFlies()
        {
            using var f = new Fixture(PlanetMu);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            DQuaternion rot = LevelRotation();
            var entity = SpawnAircraft(f, spec, def, new DVector3(PlanetRadius + FlightAltitude, 0, 0),
                new DVector3(0, 0, 50), rot, out var group);

            SteeringController.Open(group.GroupId);
            SteeringController.KeyForward = true;
            SteeringController.KeyPitchU = true;

            double fuel0 = entity.TotalPropellantMass;
            double speed0 = group.CurrentOrbit.velocitySystem.v.magnitude;
            double vx0 = group.CurrentOrbit.velocitySystem.v.x;
            for (int i = 0; i < 20; i++)
                ProductionStep(f, 0.05, 100.0 + i * 0.05);
            SteeringController.ClearHeldInput();

            double fuel = entity.TotalPropellantMass;
            double speed = group.CurrentOrbit.velocitySystem.v.magnitude;
            double vx = group.CurrentOrbit.velocitySystem.v.x;
            // 前进键=前向油门：扣料（5 kg/s × 1 s ≈ 5 kg）+ 前向推进。
            Assert.InRange(fuel0 - fuel, 3.0, 6.5);
            Assert.True(speed > speed0 + 0.3, $"引擎应净加速（扣除阻力）：{speed0:F3} → {speed:F3}");
            // 手动 Pitch 通道写飞行控制命令（pitchUp ⇒ −X），并有实际偏转/姿态响应。
            Assert.True(group.flightControlCommand.x < -0.5,
                $"PitchUp 应写负 pitch 命令，实际 {group.flightControlCommand}");
            Assert.True(group.flightControlActual.x < -0.05,
                $"操纵面实际偏转应为负，实际 {group.flightControlActual.x:F4}");
            Assert.True(group.angularVelocity.sqrMagnitude > 1e-8, "应有角速度响应");
            // 有翼：即使在重力下也不应按纯自由落体掉落（1 s 自由落体 Δvx = −8 m/s）。
            double radialAccel = (vx - vx0);
            Assert.True(radialAccel > -5.0,
                $"升力/姿态应明显抵消重力：Δvx={radialAccel:F3} m/s（自由落体 −8）");
        }

        [Fact]
        public void ProductionAircraft_SasPrograde_AlignsMainAxisToVelocity()
        {
            using var f = new Fixture(1e-100);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            // 初始：速度 +Z；机头（+Z 体轴）偏航 0.5 rad 偏离速度方向。
            DQuaternion rot = DQuaternion.AngleAxis(0.5, DVector3.up) * LevelRotation();
            var entity = SpawnAircraft(f, spec, def, new DVector3(PlanetRadius + FlightAltitude, 0, 0),
                new DVector3(0, 0, 50), rot, out var group);

            SteeringController.Open(group.GroupId);
            SteeringController.SasKind = SasTargetKind.Prograde;
            double Angle() => Math.Acos(Math.Clamp(
                DVector3.Dot(DVector3.Rotate(DVector3.forward, group.CurrentOrbit.rotation),
                    group.CurrentOrbit.velocitySystem.v.normalized), -1.0, 1.0));
            double before = Angle();
            for (int i = 0; i < 40; i++)
                ProductionStep(f, 0.05, 100.0 + i * 0.05);
            double after = Angle();
            SteeringController.ClearHeldInput();

            Assert.True(before > 0.3, $"初始应对准误差明显，实际 {before:F4} rad");
            Assert.True(after < before * 0.5,
                $"SAS Prograde 应把主轴转向速度方向：{before:F4} → {after:F4} rad");
            Assert.Equal(0.0, group.flightControlCommand.magnitude, 9);   // SAS 优先于手动操纵面命令
        }

        [Fact]
        public void ProductionAircraft_TrimCommand_AppliedWithoutManualInput()
        {
            using var f = new Fixture(PlanetMu);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            SpawnAircraft(f, spec, def, new DVector3(PlanetRadius + FlightAltitude, 0, 0),
                new DVector3(0, 0, 50), LevelRotation(), out var group);

            SteeringController.Open(group.GroupId);
            group.flightTrimCommand = new DVector3(0.2, -0.1, 0.05);
            ProductionStep(f, 0.05, 100.0);

            Assert.Equal(0.2, group.flightControlCommand.x, 9);
            Assert.Equal(-0.1, group.flightControlCommand.y, 9);
            Assert.Equal(0.05, group.flightControlCommand.z, 9);
            Assert.False(group.controlTargetValid);
            Assert.True(group.flightControlActual.x > 0.0, "配平应驱动操纵面实际偏转");
        }

        [Fact]
        public void ProductionAircraft_SafeTouchdown_EntersLanded()
        {
            using var f = new Fixture(PlanetMu);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            SpawnAircraft(f, spec, def, new DVector3(PlanetRadius + 1.05, 0, 0),
                new DVector3(-2.0, 0, 0), LevelRotation(), out var group);

            ProductionStep(f, 0.05, 100.0);

            Assert.True(group.landed, "安全触地（≤100 m/s）应进入 Landed 解析档");
            Assert.True(group.exemptPlanetCollision);
            Assert.NotNull(f.Host.Space.GetGroupById(group.GroupId));
        }

        [Fact]
        public void ProductionAircraft_UnsafeImpact_DestroysGroup()
        {
            using var f = new Fixture(PlanetMu);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            SpawnAircraft(f, spec, def, new DVector3(PlanetRadius + 1.05, 0, 0),
                new DVector3(-200.0, 0, 0), LevelRotation(), out var group);
            int groupId = group.GroupId;

            ProductionStep(f, 0.05, 100.0);

            Assert.Null(f.Host.Space.GetGroupById(groupId));
        }

        // ── B6b-2 补充：B9 生产飞机链在**生产 dt=2 s**（Normal 档）下的 headless 覆盖 ──
        // 既有 9 例都用 dt=0.05 s（稳定区）；本组验证子步修复后生产飞机链在真实步长下同样可控。

        [Fact]
        public void ProductionDt_ManualPitchAndThrottle_StaysBoundedAndFlies()
        {
            using var f = new Fixture(PlanetMu);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            var entity = SpawnAircraft(f, spec, def, new DVector3(PlanetRadius + FlightAltitude, 0, 0),
                new DVector3(0, 0, 50), LevelRotation(), out var group);

            SteeringController.Open(group.GroupId);
            SteeringController.KeyForward = true;
            SteeringController.KeyPitchU = true;
            double fuel0 = entity.TotalPropellantMass;
            double speed0 = group.CurrentOrbit.velocitySystem.v.magnitude;
            double vx0 = group.CurrentOrbit.velocitySystem.v.x;
            int steps = (int)Math.Round(10.0 / CombatDt);
            for (int i = 0; i < steps; i++)
                ProductionStep(f, CombatDt, 100.0 + i * CombatDt);
            SteeringController.ClearHeldInput();

            Assert.True(group.IsActive, "生产 dt 下应保持存活");
            Assert.InRange(fuel0 - entity.TotalPropellantMass, 35.0, 60.0);
            double vx = group.CurrentOrbit.velocitySystem.v.x;
            Assert.True(group.CurrentOrbit.velocitySystem.v.magnitude > 5.0,
                $"10 s 后速度应非零有界：{speed0:F3} → {group.CurrentOrbit.velocitySystem.v.magnitude:F3}");
            // 径向自由落体 10 s 约 −80 m/s（重力 −8）；抬头/升力/推力应显著抵消。
            Assert.True(vx > -75.0, $"升力/姿态应明显抵消重力：vx={vx:F3} m/s（自由落体约 −80）");
            Assert.True(group.flightControlCommand.x < -0.5,
                $"PitchUp 应写负 pitch 命令，实际 {group.flightControlCommand}");
            Assert.True(group.flightControlActual.x < -0.05,
                $"操纵面实际偏转应为负，实际 {group.flightControlActual.x:F4}");
            Assert.True(group.angularVelocity.magnitude < 30.0,
                $"生产 dt=2 s 下姿态应有界，实际 |ω|={group.angularVelocity.magnitude:F3}");
            Assert.True(double.IsFinite(vx0) && double.IsFinite(group.CurrentOrbit.positionSystem.v.x));
        }

        [Fact]
        public void ProductionDt_SasPrograde_AlignsMainAxisAndStaysBounded()
        {
            using var f = new Fixture(1e-100);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            DQuaternion rot = DQuaternion.AngleAxis(0.5, DVector3.up) * LevelRotation();
            SpawnAircraft(f, spec, def, new DVector3(PlanetRadius + FlightAltitude, 0, 0),
                new DVector3(0, 0, 50), rot, out var group);

            SteeringController.Open(group.GroupId);
            SteeringController.SasKind = SasTargetKind.Prograde;
            double Angle() => Math.Acos(Math.Clamp(
                DVector3.Dot(DVector3.Rotate(DVector3.forward, group.CurrentOrbit.rotation),
                    group.CurrentOrbit.velocitySystem.v.normalized), -1.0, 1.0));
            double before = Angle();
            int steps = (int)Math.Round(10.0 / CombatDt);
            for (int i = 0; i < steps; i++)
                ProductionStep(f, CombatDt, 100.0 + i * CombatDt);
            SteeringController.ClearHeldInput();
            double after = Angle();

            Assert.True(before > 0.3, $"初始应对准误差明显，实际 {before:F4} rad");
            Assert.True(after < before * 0.5,
                $"SAS Prograde 应把主轴转向速度方向（生产 dt）：{before:F4} → {after:F4} rad");
            Assert.True(group.angularVelocity.magnitude < 5.0,
                $"生产 dt=2 s 下 SAS 姿态应有界，实际 |ω|={group.angularVelocity.magnitude:F3}");
            Assert.Equal(0.0, group.flightControlCommand.magnitude, 9);
        }

        [Fact]
        public void ProductionDt_SafeTouchdown_EntersLanded()
        {
            using var f = new Fixture(PlanetMu);
            var def = ProductionDef(AircraftAeroDef());
            var spec = Spec(def);
            SpawnAircraft(f, spec, def, new DVector3(PlanetRadius + 1.05, 0, 0),
                new DVector3(-2.0, 0, 0), LevelRotation(), out var group);

            for (int i = 0; i < 300 && !group.landed && group.IsActive; i++)
                ProductionStep(f, CombatDt, 100.0 + i * CombatDt);

            Assert.True(group.landed, "生产 dt 下安全触地应进入 Landed 解析档");
            Assert.NotNull(f.Host.Space.GetGroupById(group.GroupId));
        }
    }
}
