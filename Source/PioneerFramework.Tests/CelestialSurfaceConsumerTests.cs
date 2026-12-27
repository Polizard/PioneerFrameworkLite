using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using HarmonyLib;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using PioneerFramework.TestSupport.Celestial;
using PioneerFramework.Landing;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

public class CelestialSurfaceConsumerTests
{
    private static double currentSeconds;
    private static double? capturedImpact;
    private static bool destroyed;
    private static Faction Player;
    private static bool ReadSeconds(ref double __result) { __result = currentSeconds; return false; }
    private static bool SupplyPlayer(ref Faction __result) { __result = Player; return false; }
    private static bool CaptureTouchdown(double groundSpeed, ref bool __result)
    { capturedImpact = groundSpeed; __result = true; return false; }
    private static bool RejectDestruction() { destroyed = true; return false; }
    private static bool SkipNotice() => false;

    [Fact]
    public void RotationReadInPreparedWorkerDoesNotAcquireThePublicationLock()
    {
        var f = new CelestialViewAdapterTests.Fixture();
        var manager = new CelestialBodyManager(null);
        manager.AttachCelestialRuntime(f.Runtime);
        int handle = f.Runtime.Query(CelestialViewAdapterTests.Fixture.One).Value.Description.Handle;
        var prepared = f.Runtime.Coordinator.Prepare(new(f.Runtime.WorldSessionId, 1, 0, 1)).Value;
        using var scope = manager.UseCelestialInterval(prepared.Sampler);
        Task<double> worker = null;
        try
        {
            f.Runtime.WithPublication(() => {
                SpaceGameComp.ParallelPhysicsInProgress = true;
                try
                {
                    worker = Task.Run(() => Launch.GetSurfaceState.RotationOmega(manager, handle));
                    Assert.True(worker.Wait(TimeSpan.FromSeconds(2)), "Rotation read waited for the host publication lock.");
                    Assert.Equal(-2, worker.Result);
                }
                finally { SpaceGameComp.ParallelPhysicsInProgress = false; }
                return true;
            });
        }
        finally
        {
            worker?.Wait(TimeSpan.FromSeconds(3));
            f.Runtime.Coordinator.Abort(prepared);
        }
    }

    [Fact]
    public void ActualLandingQuoteUsesFractionalCommittedTimeAndFullSurfacePose()
    {
        using var f = new Fixture();
        var fixedPoint = Launch.GetSurfaceState.TileToFixedPosition(f.Layer, 0, f.Radius);
        var local = DVector3.Rotate(fixedPoint, f.Orientation);
        var offset = f.Manager.BodyFrameOffset(f.Handle, currentSeconds);
        var ship = new SpaceEntityGroup(910) { CelestialBodyId = f.Handle, IsActive = true, IsMovable = true,
            CurrentOrbit = new() { positionSystem = (SystemVec3)(offset.Position + local * 1.01),
                velocitySystem = (SystemVec3)(offset.Velocity + DVector3.Cross(f.AngularVelocity, local)) } };
        f.Space.TryQuoteLanding(ship, f.Handle, new PlanetTile(0, f.Layer), out var quote, out _, out _, out _, out _);
        Assert.True(quote.ok, quote.reason);
        Assert.Equal(offset.Position + local, quote.tilePos);
        Assert.Equal(offset.Velocity + DVector3.Cross(f.AngularVelocity, local), quote.tileVel);
        Assert.Equal(0, quote.deltaV);
        Assert.Equal(0, Launch.GetSurfaceState.EciToTile(local, f.Manager, f.Handle, currentSeconds));
        Assert.Equal(0.6, f.Runtime.CurrentStamp.PhysicalSeconds);
    }

    [Fact]
    public void ActualCollisionAndAirContextUseFullAngularVelocity()
    {
        using var f = new Fixture();
        var local = DVector3.Rotate(new DVector3(0, 0, 1 - f.Radius), f.Orientation);
        var velocity = DVector3.Cross(f.AngularVelocity, local);
        var offset = f.Manager.BodyFrameOffset(f.Handle, currentSeconds);
        var ship = new SpaceEntityGroup(911) { CelestialBodyId = f.Handle, IsActive = true, IsMovable = true,
            CurrentOrbit = new() { positionSystem = (SystemVec3)(offset.Position + local),
                velocitySystem = (SystemVec3)(offset.Velocity + velocity) } };
        var patch = new Harmony("pfl.tests.celestial.surface-collision");
        patch.Patch(AccessTools.Method(typeof(SurfaceTouchdownService), nameof(SurfaceTouchdownService.TryHandle)),
            prefix: new HarmonyMethod(typeof(CelestialSurfaceConsumerTests), nameof(CaptureTouchdown)));
        patch.Patch(AccessTools.Method(typeof(SpaceGameComp), nameof(SpaceGameComp.DestroyGroup)),
            prefix: new HarmonyMethod(typeof(CelestialSurfaceConsumerTests), nameof(RejectDestruction)));
        patch.Patch(AccessTools.Method(typeof(Messages), nameof(Messages.Message), new[] { typeof(string), typeof(MessageTypeDef), typeof(bool) }),
            prefix: new HarmonyMethod(typeof(CelestialSurfaceConsumerTests), nameof(SkipNotice)));
        capturedImpact = null; destroyed = false;
        try
        {
            AccessTools.Method(typeof(SpaceGameComp), "CheckPlanetCollision").Invoke(f.Space, new object[] { ship, currentSeconds });
            Assert.False(destroyed);
            Assert.True(capturedImpact.HasValue);
            Assert.Equal(0, capturedImpact.Value, 8);
            object[] arguments = { ship, f.Manager, offset.Position + local * 1.001,
                offset.Velocity + DVector3.Cross(f.AngularVelocity, local * 1.001), 0d, DVector3.zero, currentSeconds };
            Assert.True((bool)AccessTools.Method(typeof(SpaceGameComp), "TryGetAeroContext").Invoke(f.Space, arguments));
            Assert.True((double)arguments[4] > 0);
            Assert.True(((DVector3)arguments[5]).magnitude < 1e-8);
        }
        finally { patch.UnpatchAll(patch.Id); }
    }

    [Fact]
    public void ActualHoverLockUsesProviderFixedCoordinates()
    {
        using var f = new Fixture();
        var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + 100, 0.2, 0.7, 0, 0).pos;
        var local = DVector3.Rotate(fixedPoint, f.Orientation);
        var offset = f.Manager.BodyFrameOffset(f.Handle, currentSeconds);
        var ship = new SpaceEntityGroup(912) { CelestialBodyId = f.Handle, IsActive = true, IsMovable = true,
            CurrentOrbit = new() { positionSystem = (SystemVec3)(offset.Position + local),
                velocitySystem = (SystemVec3)(offset.Velocity + DVector3.Cross(f.AngularVelocity, local)) } };
        try
        {
            Assert.True((bool)AccessTools.Method(typeof(SpaceGameComp), "SetHoverCore").Invoke(f.Space, new object[] { ship, true }));
            Assert.Equal(0.2, ship.hoverLatRad, 12);
            Assert.Equal(0.7, ship.hoverLonRad0, 12);
            Assert.Equal(100, ship.hoverAltitudeMeters, 8);
        }
        finally { AccessTools.Method(typeof(SpaceGameComp), "SetHoverCore").Invoke(f.Space, new object[] { ship, false }); }
    }

    [Fact]
    public void AnalyticHoverAndTransferWindowFollowTheSameProviderPose()
    {
        using var f = new Fixture();
        var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + 100, 0.2, 0.7, 0, 0).pos;
        var local = DVector3.Rotate(fixedPoint, f.Orientation);
        var offset = f.Manager.BodyFrameOffset(f.Handle, currentSeconds);
        var ship = new SpaceEntityGroup(913) { CelestialBodyId = f.Handle, IsActive = true, IsMovable = true,
            hoverActive = true, hoverAnalytic = true, hoverLatRad = 0.2, hoverLonRad0 = 0.7, hoverAltitudeMeters = 100,
            CurrentOrbit = new() { positionSystem = (SystemVec3)(offset.Position + local),
                velocitySystem = (SystemVec3)(offset.Velocity + DVector3.Cross(f.AngularVelocity, local)) } };
        AccessTools.Method(typeof(SpaceGameComp), "EnsureGravityScratchCapacity").Invoke(f.Space, new object[] { 1 });
        var scratch = AccessTools.Method(typeof(SpaceGameComp), "GetGravityScratch").Invoke(f.Space, new object[] { 0 });
        var result = AccessTools.Method(typeof(SpaceGameComp), "ComputeGroupPhysics").Invoke(f.Space,
            new object[] { ship, 0.1, currentSeconds, f.Manager, scratch, 1, currentSeconds });
        Assert.True((bool)AccessTools.Field(result.GetType(), "NeedsUpdate").GetValue(result));
        Assert.True(((DVector3)AccessTools.Field(result.GetType(), "NewPosition").GetValue(result) - (offset.Position + local)).magnitude < 1e-8);
        Assert.True(((DVector3)AccessTools.Field(result.GetType(), "NewVelocity").GetValue(result) -
            (offset.Velocity + DVector3.Cross(f.AngularVelocity, local))).magnitude < 1e-8);

        var window = (Window_Transfer)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Window_Transfer));
        // 批 5e §4.3b：窗口几何刷新改吃快照（与生产同一个取数口）；这里按船的当前态构造一份。
        var craft = new SpacecraftSnapshot
        {
            GroupId = ship.GroupId,
            CelestialBodyId = ship.CelestialBodyId,
            PositionSystem = ship.CurrentOrbit.positionSystem.v,
            VelocitySystem = ship.CurrentOrbit.velocitySystem.v,
        };
        AccessTools.Method(typeof(Window_Transfer), "RefreshGeometry").Invoke(window, new object[] { craft, f.Manager, null, currentSeconds });
        Assert.Equal(0.2 * 180 / Math.PI, (float)AccessTools.Field(typeof(Window_Transfer), "shipLatDeg").GetValue(window), 4);
        Assert.Equal(0.7 * 180 / Math.PI, (float)AccessTools.Field(typeof(Window_Transfer), "shipLonDeg").GetValue(window), 4);
        Assert.True((float)AccessTools.Field(typeof(Window_Transfer), "shipGroundSpeed").GetValue(window) < 1e-8);
        var rotation = (DQuaternion)PFViewBodyRotation.FixedToEciRotation(f.Handle);
        Assert.True((DVector3.Rotate(new DVector3(0, 0, -1), rotation) - DVector3.Rotate(new DVector3(0, 0, -1), f.Orientation)).magnitude < 1e-6);
    }

    private static AeroPartDef WingAeroDefForTest(bool controlSurface = false)
    {
        var airfoil = new AirfoilDef
        {
            defName = "PF_B2a_FixtureAirfoil", label = "test", slices = new List<AirfoilMachSlice>(),
        };
        foreach (double mach in new[] { 0.0, 0.5, 1.0, 2.0, 5.0 })
        {
            var points = new List<AirfoilPoint>();
            for (int a = -180; a <= 180; a += 10)
                points.Add(new AirfoilPoint { alphaDeg = a, cl = 0.1f * a, cd = 0.02f });
            airfoil.slices.Add(new AirfoilMachSlice
            {
                mach = (float)mach, clDeflectPerRadian = controlSurface ? 4f : 0f, points = points,
            });
        }
        return new AeroPartDef
        {
            defName = "PF_B2a_FixtureAeroPart", label = "test",
            surfaces = new List<AeroSurfaceDef>
            {
                new()
                {
                    kind = controlSurface ? AeroSurfaceKind.ControlSurface : AeroSurfaceKind.Wing,
                    channel = controlSurface ? AeroControlChannel.Pitch : AeroControlChannel.None,
                    positionY = 1f, positionZ = controlSurface ? 2f : 0f,
                    spanMeters = controlSurface ? 2f : 10f,
                    areaSquareMeters = controlSurface ? 2f : 10f,
                    maxDeflectionDeg = controlSurface ? 25f : 0f,
                    deflectionRateDegPerSec = controlSurface ? 60f : 0f,
                    actuatorTorqueNm = controlSurface ? 5000f : 0f,
                    airfoil = airfoil,
                },
            },
        };
    }

    [Fact]
    public void B2b1_ControlSurface_AutoT2_RealAeroContextDeflects()
    {
        using var f = new Fixture();
        var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + 100, 0.2, 0.7, 0, 0).pos;
        var local = DVector3.Rotate(fixedPoint, f.Orientation);
        var offset = f.Manager.BodyFrameOffset(f.Handle, currentSeconds);
        DVector3 relBody = new(0, 0, 50);   // 体轴 α=0：控制面偏转才产生升力
        DVector3 velLocal = DVector3.Cross(f.AngularVelocity, local) + DVector3.Rotate(relBody, f.Orientation);
        var group = new SpaceEntityGroup(f.Space.AllocGroupId(), 2)
        {
            CelestialBodyId = f.Handle, IsActive = true, IsMovable = true, aeroInMediumThisStep = true,
            CurrentOrbit = new()
            {
                positionSystem = (SystemVec3)(offset.Position + local),
                velocitySystem = (SystemVec3)(offset.Velocity + velLocal),
                rotation = f.Orientation,
            },
        };
        f.Space.RegisterGroup(group);
        var entity = new SpaceEntity(f.Space.AllocEntityId(), 2)
        {
            GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
        };
        var part = new SpacePart
        {
            partId = 1, defName = "PF_B2b1_Fixture", positionShip = DVector3.zero,
            boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
            aeroDef = WingAeroDefForTest(controlSurface: true),
        };
        part.AddComponent(new HullMassComponent { mass = 1000f });
        entity.SetParts(new List<SpacePart> { part });
        f.Space.RegisterEntity(entity);

        AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables")!.Invoke(f.Space, null);
        Assert.True(group.useAeroTable);
        Assert.True(group.useFlightControl);
        Assert.NotNull(group.aeroTable);
        group.flightControlActual = new DVector3(1, 0, 0);   // pitch 满偏转
        var method = AccessTools.Method(typeof(SpaceGameComp), "ComputeGroupAeroAccel");
        object?[] args =
        {
            group, f.Manager, group.CurrentOrbit.positionSystem.v, group.CurrentOrbit.velocitySystem.v,
            currentSeconds, 0.1, null,
        };
        var accel = (DVector3)method!.Invoke(f.Space, args)!;
        var torque = (DVector3)args[6]!;
        DVector3 bodyUp = DVector3.Rotate(DVector3.up, f.Orientation);
        Assert.True(DVector3.Dot(accel, bodyUp) > 0.01, "deflected control surface should produce lift");

        double rho = group.aeroSample.density;
        double sound = group.aeroSample.soundSpeed;
        var massMethod = AccessTools.Method(typeof(SpaceGameComp), "GetGroupMass");
        var sourceMethod = AccessTools.Method(typeof(SpaceGameComp), "GetGroupPropulsionSource");
        object? source = sourceMethod!.Invoke(f.Space, new object[] { group });
        double mass = (double)massMethod!.Invoke(f.Space, new object[] { group, source });
        var inertia = group.InertiaResult;
        DVector3 com = new(inertia.comX, inertia.comY, inertia.comZ);
        Assert.True(group.aeroTable.TryEvaluate(group.aeroSampleAirVelocity, group.CurrentOrbit.rotation,
            rho, sound, mass, 0.1, com, group.flightControlActual, out var expectedAccel, out var expectedTorque));
        Assert.Equal(expectedAccel.x, accel.x, 12);
        Assert.Equal(expectedAccel.y, accel.y, 12);
        Assert.Equal(expectedAccel.z, accel.z, 12);
        Assert.Equal(expectedTorque.x, torque.x, 9);
        Assert.Equal(expectedTorque.y, torque.y, 9);
        Assert.Equal(expectedTorque.z, torque.z, 9);
    }

    [Fact]
    public void B2a_WingAeroDef_AutoT2_RealAeroContextProducesLift()
    {
        using var f = new Fixture();
        var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + 100, 0.2, 0.7, 0, 0).pos;
        var local = DVector3.Rotate(fixedPoint, f.Orientation);
        var offset = f.Manager.BodyFrameOffset(f.Handle, currentSeconds);
        double aRad = -10.0 * Math.PI / 180.0;
        DVector3 relBody = new(0, 50 * Math.Sin(aRad), 50 * Math.Cos(aRad));
        DVector3 velLocal = DVector3.Cross(f.AngularVelocity, local) + DVector3.Rotate(relBody, f.Orientation);
        var group = new SpaceEntityGroup(f.Space.AllocGroupId(), 2)
        {
            CelestialBodyId = f.Handle, IsActive = true, IsMovable = true, aeroInMediumThisStep = true,
            CurrentOrbit = new()
            {
                positionSystem = (SystemVec3)(offset.Position + local),
                velocitySystem = (SystemVec3)(offset.Velocity + velLocal),
                rotation = f.Orientation,
            },
        };
        f.Space.RegisterGroup(group);
        var entity = new SpaceEntity(f.Space.AllocEntityId(), 2)
        {
            GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
        };
        var part = new SpacePart
        {
            partId = 1, defName = "PF_B2a_Fixture", positionShip = DVector3.zero,
            boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
            aeroDef = WingAeroDefForTest(),
        };
        part.AddComponent(new HullMassComponent { mass = 1000f });
        entity.SetParts(new List<SpacePart> { part });
        f.Space.RegisterEntity(entity);

        AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables")!.Invoke(f.Space, null);
        Assert.True(group.useAeroTable);
        Assert.NotNull(group.aeroTable);
        Assert.Equal(10.0, group.aeroTable!.LiftAlphaValue(5, 0), 9);

        var method = AccessTools.Method(typeof(SpaceGameComp), "ComputeGroupAeroAccel");
        Assert.NotNull(method);
        object?[] args =
        {
            group, f.Manager, group.CurrentOrbit.positionSystem.v, group.CurrentOrbit.velocitySystem.v,
            currentSeconds, 0.1, null,
        };
        var accel = (DVector3)method!.Invoke(f.Space, args)!;
        var torque = (DVector3)args[6]!;
        DVector3 bodyUp = DVector3.Rotate(DVector3.up, f.Orientation);
        Assert.True(DVector3.Dot(accel, bodyUp) > 0.01, "wing should produce upward lift in real aero context");
        Assert.True(torque.magnitude > 0.01, "off-center wing should produce aero torque");

        // 同一真实采样/质量/质心与纯表逐项对照（翼面已进 T2 表）。
        double rho = group.aeroSample.density;
        double sound = group.aeroSample.soundSpeed;
        var massMethod = AccessTools.Method(typeof(SpaceGameComp), "GetGroupMass");
        var sourceMethod = AccessTools.Method(typeof(SpaceGameComp), "GetGroupPropulsionSource");
        object? source = sourceMethod!.Invoke(f.Space, new object[] { group });
        double mass = (double)massMethod!.Invoke(f.Space, new object[] { group, source });
        var inertia = group.InertiaResult;
        DVector3 com = new(inertia.comX, inertia.comY, inertia.comZ);
        Assert.True(group.aeroTable.TryEvaluate(group.aeroSampleAirVelocity, group.CurrentOrbit.rotation,
            rho, sound, mass, 0.1, com, out var expectedAccel, out var expectedTorque));
        Assert.Equal(expectedAccel.x, accel.x, 12);
        Assert.Equal(expectedAccel.y, accel.y, 12);
        Assert.Equal(expectedAccel.z, accel.z, 12);
        Assert.Equal(expectedTorque.x, torque.x, 9);
        Assert.Equal(expectedTorque.y, torque.y, 9);
        Assert.Equal(expectedTorque.z, torque.z, 9);
    }

    [Fact]
    public void B1_T2_FlaggedSinglePart_UsesTableInRealAeroContext()
    {
        using var f = new Fixture();
        var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + 100, 0.2, 0.7, 0, 0).pos;
        var local = DVector3.Rotate(fixedPoint, f.Orientation);
        var offset = f.Manager.BodyFrameOffset(f.Handle, currentSeconds);
        DVector3 relWorld = DVector3.Rotate(new DVector3(0, 0, 50), f.Orientation);
        DVector3 velLocal = DVector3.Cross(f.AngularVelocity, local) + relWorld;
        var group = new SpaceEntityGroup(f.Space.AllocGroupId(), 2)
        {
            CelestialBodyId = f.Handle, IsActive = true, IsMovable = true, useAeroTable = true,
            aeroInMediumThisStep = true,
            CurrentOrbit = new()
            {
                positionSystem = (SystemVec3)(offset.Position + local),
                velocitySystem = (SystemVec3)(offset.Velocity + velLocal),
                rotation = f.Orientation,
            },
        };
        f.Space.RegisterGroup(group);
        var entity = new SpaceEntity(f.Space.AllocEntityId(), 2)
        {
            GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
        };
        var part = new SpacePart
        {
            partId = 1, defName = "PF_B1_T2_Test", positionShip = DVector3.zero,
            boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
        };
        part.AddComponent(new HullMassComponent { mass = 1000f });
        entity.SetParts(new List<SpacePart> { part });
        f.Space.RegisterEntity(entity);

        AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables")!.Invoke(f.Space, null);
        Assert.NotNull(group.aeroTable);
        Assert.Equal(0.35 * 4.0, group.aeroTable!.DragAlphaValue(6, 0), 12);

        var method = AccessTools.Method(typeof(SpaceGameComp), "ComputeGroupAeroAccel");
        Assert.NotNull(method);
        object?[] args =
        {
            group, f.Manager, group.CurrentOrbit.positionSystem.v, group.CurrentOrbit.velocitySystem.v,
            currentSeconds, 0.1, null,
        };
        var accel = (DVector3)method!.Invoke(f.Space, args)!;
        var torque = (DVector3)args[6]!;
        Assert.True(accel.magnitude > 0.01, $"T2 acceleration too small: {accel.magnitude}");
        Assert.True(DVector3.Dot(accel, DVector3.Rotate(DVector3.forward, f.Orientation)) < 0.0,
            "T2 drag should oppose body-forward motion");
        Assert.Equal(0.0, torque.magnitude, 9);

        // 与纯表在同一个大气采样/质量/质心下逐项对照：证明确实走了 T2 表，不是旧 T1。
        double rho = group.aeroSample.density;
        double sound = group.aeroSample.soundSpeed;
        var massMethod = AccessTools.Method(typeof(SpaceGameComp), "GetGroupMass");
        var sourceMethod = AccessTools.Method(typeof(SpaceGameComp), "GetGroupPropulsionSource");
        object? source = sourceMethod!.Invoke(f.Space, new object[] { group });
        double mass = (double)massMethod!.Invoke(f.Space, new object[] { group, source });
        var inertia = group.InertiaResult;
        DVector3 com = new(inertia.comX, inertia.comY, inertia.comZ);
        Assert.True(group.aeroTable.TryEvaluate(group.aeroSampleAirVelocity, group.CurrentOrbit.rotation,
            rho, sound, mass, 0.1, com, out var expectedAccel, out var expectedTorque));
        Assert.Equal(expectedAccel.x, accel.x, 12);
        Assert.Equal(expectedAccel.y, accel.y, 12);
        Assert.Equal(expectedAccel.z, accel.z, 12);
        Assert.Equal(expectedTorque.x, torque.x, 9);
        Assert.Equal(expectedTorque.y, torque.y, 9);
        Assert.Equal(expectedTorque.z, torque.z, 9);
    }

    internal sealed class Fixture : IDisposable
    {
        private readonly CelestialWorldBootstrapTests.Fixture world = new();
        private readonly Harmony clock = new("pfl.tests.celestial.surface-clock");
        public CelestialWorldBootstrapScope Scope { get; }
        public CelestialRuntime Runtime => Scope.Runtime;
        public CelestialBodyManager Manager => world.Native.Game.GetComponent<CelestialBodyManager>();
        public SpaceGameComp Space { get; }
        public CelestialSurfaceLayer Layer { get; }
        public int Handle => Runtime.Query(Layer.Header.OwnerId).Value.Description.Handle;
        public double Radius => Layer.Header.PhysicalRadiusMeters;
        public DQuaternion Orientation { get; } = new(Math.Sqrt(0.5), 0, 0, Math.Sqrt(0.5));
        public DVector3 AngularVelocity { get; } = new(0.01, 0, 0);
        public Fixture()
        {
            currentSeconds = 0.6;
            Player = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
            Player.loadID = 9;
            clock.Patch(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer)),
                prefix: new HarmonyMethod(typeof(CelestialSurfaceConsumerTests), nameof(SupplyPlayer)));
            clock.Patch(AccessTools.Method(typeof(TimeScaleManager), nameof(TimeScaleManager.GetPhysicsTickSafe)),
                prefix: new HarmonyMethod(typeof(CelestialSurfaceConsumerTests), nameof(ReadSeconds)));
            // P0-3：物理气动上下文要求 pressure mode（v1 密度-only 已无 p/T/音速，不能再拿 340 补）。
            var atmosphere = new CompProperties_Atmosphere { key = "air", topAltitude = new() { value = 100000 },
                pressurePascals = new() { value = 101325 }, temperatureKelvin = new() { value = 288.15 },
                composition = new() {
                    new() { gas = "Nitrogen", moleFraction = 0.7808 },
                    new() { gas = "Oxygen", moleFraction = 0.2095 },
                    new() { gas = "Argon", moleFraction = 0.0093 },
                    new() { gas = "CarbonDioxide", moleFraction = 0.0004 },
                } }.ToDefinition();
            var entries = world.System.Entries.Select(entry =>
            {
                // P0-3：pressure mode 需要显式 GM 才导得出 ScaleHeight；只在本 fixture 的副本上补 GM，
                // 不改共享的 CelestialWorldBootstrapTests.Fixture。
                var components = entry.Body.Components.Select(component => component.Descriptor.Key == "motion"
                    ? new CompProperties_ExternalPhysicsBinding
                    {
                        key = "motion",
                        providerId = DeterministicTestPhysicsBridge.Id,
                        modeId = "replay",
                        gravitationalParameter = new CelestialDoubleParameterXml { value = 3.986004418e14 },
                    }.ToDefinition()
                    : component).Append(atmosphere);
                return new CelestialSystemEntry(entry.Key,
                    CelestialBodyTemplate.Create(entry.Body.DefinitionId, entry.Body.Label, entry.Body.Category, entry.Body.Tags,
                        components).Value, entry.Count, initializationReferences:
                    new Dictionary<string, CelestialSpawnReference> { ["frameOrigin"] = new("optional", 0) });
            }).ToArray();
            var system = new CelestialSystemTemplate(world.System.DefinitionId, "chosen", entries);
            Scope = CelestialWorldBootstrap.Begin(system, 17, request => {
                var bridge = new DeterministicTestPhysicsBridge(request.WorldSessionId, request.InitialSeconds);
                var states = request.Manifest.Items.ToDictionary(item => item.Id, item => new CelestialMotionState(1,
                    item.EntryKey == "chosen" ? new DVector3(100, 200, 300) : DVector3.zero,
                    item.EntryKey == "chosen" ? new DVector3(1, 2, 3) : DVector3.zero, Orientation, AngularVelocity));
                bridge.SetFrame(0, states); bridge.SetFrame(currentSeconds, states); bridge.SetFrame(1, states);
                return CelestialResult.Ok(new CelestialPhysicsConnection(bridge, bridge.CommittedStamp));
            }).Value;
            world.Native.Grid.GenerateFreshWorld();
            Layer = (CelestialSurfaceLayer)world.Native.Grid.Surface;
            WorldGenerator.GeneratePlanetLayer(Layer, "surface-consumers", 1);
            Assert.True(Scope.Complete().Success);
            Assert.True(Runtime.Advance(new(Runtime.WorldSessionId, Runtime.CurrentStamp.TopologyRevision, 0, currentSeconds)).Success);
            Space = new SpaceGameComp(world.Native.Game);
            world.Native.Game.components.Add(Space);
        }
        public void Dispose() { clock.UnpatchAll(clock.Id); Player = null; Scope.Dispose(); world.Dispose(); }
    }
}
