using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PioneerFramework.Landing;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Xunit;
namespace PioneerFramework.Tests;
public class LandingPersistenceTests
{
    private static bool SkipTextureLoad() => false;
    /// <summary>WorldObject / MapParent 的静态构造会去 ContentFinder 取命令贴图；headless 宿主里先把它短路。</summary>
    private static void BootstrapWorldObjects()
    {
        var bootstrap = new Harmony("PFL.Landing.WorldObjectBootstrap");
        bootstrap.Patch(AccessTools.Method(typeof(ContentFinder<Texture2D>), "Get"),
            prefix: new HarmonyMethod(typeof(LandingPersistenceTests), nameof(SkipTextureLoad)));
        try
        {
            RuntimeHelpers.RunClassConstructor(typeof(WorldObject).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(MapParent).TypeHandle);
        }
        finally { bootstrap.UnpatchAll(bootstrap.Id); }
    }
    private static bool ThrowScribeError(string text) => throw new InvalidOperationException(text);
    private static bool ResolveModType(string typeName, ref Type __result)
    {
        Type found = typeof(LandingTaskData).Assembly.GetType(typeName);
        if (found == null) return true;
        __result = found; return false;
    }
    [Theory]
    [InlineData(LandingTransitStatus.InFlight)] [InlineData(LandingTransitStatus.AwaitingPlacement)]
    [InlineData(LandingTransitStatus.Completing)] [InlineData(LandingTransitStatus.Blocked)]
    [InlineData(LandingTransitStatus.PreparingDestination)] [InlineData(LandingTransitStatus.Transferring)]
    [InlineData(LandingTransitStatus.FailedRecoverable)]
    [InlineData((LandingTransitStatus)8)]
    public void TaskScribeRoundTripRetainsStableOperationAndFuel(LandingTransitStatus status)
    {
        var data = new LandingTaskData { TaskId = "saved", GroupId = 42, Status = status, DurationTicks = 180,
            Touchdown = new SurfaceTouchdownData { PhysicsTick = 1234.5, GroundSpeed = 60,
                PositionBody = new DVector3(1, 2, 3), VelocityBody = new DVector3(4, 5, 6), LatitudeRad = 0.25, LongitudeRad = -1.5 } };
        data.SourceMaps.Add(new LandingSourceMapData { SourceKey = "map-key", MapId = 84, Status = LandingMapStatus.Transferred });
        data.FuelReceipt.Committed = true; data.FuelReceipt.ConsumedKg = 12.5;
        string path = Path.Combine(Path.GetTempPath(), "pfl-landing-" + Guid.NewGuid() + ".xml");
        var prefs = AccessTools.Field(typeof(Prefs), "data"); object previous = prefs.GetValue(null);
        prefs.SetValue(null, RuntimeHelpers.GetUninitializedObject(prefs.FieldType));
        var diagnostic = new Harmony("PFL.Landing.ScribeDiagnostic");
        diagnostic.Patch(AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) }), prefix: new HarmonyMethod(typeof(LandingPersistenceTests), nameof(ThrowScribeError)));
        // The game registers active mod assemblies. Bootstrap that lookup in the standalone host.
        diagnostic.Patch(AccessTools.Method(typeof(GenTypes), nameof(GenTypes.GetTypeInAnyAssembly), new[] { typeof(string), typeof(string) }), prefix: new HarmonyMethod(typeof(LandingPersistenceTests), nameof(ResolveModType)));
        try
        {
            Scribe.saver.InitSaving(path, "landing-test"); Scribe_Deep.Look(ref data, "task"); Scribe.saver.FinalizeSaving();
            LandingTaskData restored = null; Scribe.loader.InitLoading(path);
            Scribe_Deep.Look(ref restored, "task"); Scribe.loader.FinalizeLoading();
            Assert.Equal(status, restored.Status); Assert.True(restored.FuelReceipt.Committed);
            Assert.Equal(12.5, restored.FuelReceipt.ConsumedKg); Assert.Equal("landing:saved:map-key", restored.SourceMaps[0].OperationId(restored.TaskId));
            Assert.Equal(LandingMapStatus.Transferred, restored.SourceMaps[0].Status);
            Assert.Equal(1234.5, restored.Touchdown.PhysicsTick);
            Assert.Equal(60, restored.Touchdown.GroundSpeed);
            Assert.Equal(3, restored.Touchdown.PositionBody.z);
            Assert.Equal(6, restored.Touchdown.VelocityBody.z);
            Assert.Equal(0.25, restored.Touchdown.LatitudeRad);
            Assert.Equal(-1.5, restored.Touchdown.LongitudeRad);
        }
        finally { diagnostic.UnpatchAll(diagnostic.Id); Scribe.ForceStop(); prefs.SetValue(null, previous); if (File.Exists(path)) File.Delete(path); }
    }
    // P0-2b：「放不下」后强制重新找空地/生成新图；老档缺字段必须回 false。
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ForceNewDestinationScribeRoundTrip(bool flag)
    {
        var original = new LandingTaskData { TaskId = "force-new", Status = LandingTransitStatus.AwaitingPlacement, ForceNewDestination = flag };
        LandingTaskData restored = RoundTrip(original);
        Assert.Equal(flag, restored.ForceNewDestination);
        Assert.Equal(LandingTransitStatus.AwaitingPlacement, restored.Status);
    }
    // P0-2b：只有玩家按过「放不下」的临时图才显示「删除此图」；标记必须过存档往返。
    [Fact]
    public void LandedShipMapParentScribePreservesAbandonedAndEverGenerated()
    {
        BootstrapWorldObjects();
        var def = new WorldObjectDef { defName = "PFL_LandedShipProbe" };
        WorldObjectDef[] previous = DefDatabase<WorldObjectDef>.AllDefsListForReading.ToArray();
        DefDatabase<WorldObjectDef>.Add(def);
        try
        {
            var original = new LandedShipMapParent { def = def, ID = 7001, EverGenerated = true, Abandoned = true };
            LandedShipMapParent restored = RoundTrip(original);
            Assert.True(restored.Abandoned);
            Assert.True(restored.EverGenerated);
            Assert.Equal(7001, restored.ID);
            Assert.Same(def, restored.def);
            // 老档缺 "abandoned"/"everGenerated" 节点 ⇒ 默认 false，不得凭空显示删除 Gizmo。
            LandedShipMapParent legacy = RoundTrip(new LandedShipMapParent { def = def, ID = 7002 });
            Assert.False(legacy.Abandoned);
            Assert.False(legacy.EverGenerated);
        }
        finally
        {
            DefDatabase<WorldObjectDef>.Clear();
            foreach (WorldObjectDef definition in previous) DefDatabase<WorldObjectDef>.Add(definition);
        }
    }
    [Fact]
    public void RecoveryPayloadScribePreservesEntityAndDeliveryState()
    {
        var original = new LandingRecoveryEntry
        {
            EntryId = "entry-11", EntityId = 11, TransferredFromSpace = true, State = LandingHandoffState.HandingOff, ReceiverCaravanId = 17,
            Payload = new LandingEntityPayload { EntryId = "entry-11", EntityId = 11, Entity = new SpaceEntity(11), DryMass = 100, FuelMass = 20 }
        };
        var restored = RoundTrip(original);
        Assert.Equal(17, restored.ReceiverCaravanId); Assert.Equal(LandingHandoffState.HandingOff, restored.State);
        Assert.Equal(11, restored.Payload.Entity.EntityId); Assert.Equal(120, restored.Payload.Mass);
        restored.HandOff(_ => true, _ => throw new InvalidOperationException("Duplicate delivery"));
        var delivered = RoundTrip(restored);
        Assert.Equal(LandingHandoffState.Delivered, delivered.State); Assert.Null(delivered.Payload);
    }
    [Fact]
    public void DestinationSnapshotScribeRetainsActualTileAndQuote()
    {
        var original = new LandingDestinationSnapshot
        {
            Tile = new PlanetTile(8), HasQuote = true, DeltaV = 1201.3, SurfaceDistance = 12.5,
            MaxSurfaceDistance = 525000, LatitudeRad = 0.1, LongitudeRad = -0.2, Spot = "北纬 5.7° 西经 11.5°"
        };
        var restored = RoundTrip(original);
        Assert.Equal(8, restored.Tile.tileId);
        Assert.True(restored.HasQuote);
        Assert.Equal(1201.3, restored.DeltaV, 3);
        Assert.Equal(12.5, restored.SurfaceDistance, 3);
        Assert.Equal(525000, restored.MaxSurfaceDistance, 3);
        Assert.Equal(0.1, restored.LatitudeRad, 6);
        Assert.Equal(-0.2, restored.LongitudeRad, 6);
        Assert.Equal("北纬 5.7° 西经 11.5°", restored.Spot);
    }

    [Fact]
    public void TaskScribeRetainsDestinationResolvedAndDepartureState()
    {
        var original = new LandingTaskData
        {
            TaskId = "p1-2", DestinationResolved = true, StartPhysicsTick = 42,
            ShipCraftId = 77,
            StartVelocity = (SystemVec3)new DVector3(1, 2, 3), DepartureVelocity = (SystemVec3)new DVector3(4, 5, 6),
            Destination = new LandingDestinationSnapshot { HasQuote = true, DeltaV = 99, Spot = "spot" }
        };
        var restored = RoundTrip(original);
        Assert.True(restored.DestinationResolved);
        Assert.Equal(77, restored.ShipCraftId);
        Assert.Equal(42, restored.StartPhysicsTick, 6);
        Assert.Equal(2, restored.StartVelocity.y, 6);
        Assert.Equal(6, restored.DepartureVelocity.z, 6);
        Assert.True(restored.Destination.HasQuote);
        Assert.Equal(99, restored.Destination.DeltaV, 6);
        Assert.Equal("spot", restored.Destination.Spot);
    }

    [Fact]
    public void VesselRecordScribeRetainsCraftIdAndHullMass()
    {
        var original = new LandingVesselRecord
        {
            CraftId = 9, HullMassKg = 1234.5, Origin = new IntVec3(1, 0, 2),
            OriginalTerrain = new List<LandingCellTerrainSnapshot>
            {
                new LandingCellTerrainSnapshot
                {
                    Cell = new IntVec3(3, 0, 4),
                    FoundationDefName = "PFL_ShipFloor",
                    TerrainDefName = "PFL_ShipFloor",
                    RoofDefName = "RoofConstructed"
                }
            },
            VirtualPropulsion = new LandingVirtualPropulsionData
            {
                HasVirtualPropulsion = true, Ve = 3000f, MassFlow = 2f, FuelMass = 100f
            }
        };
        LandingVesselRecord restored = RoundTrip(original);
        Assert.Equal(9, restored.CraftId);
        Assert.Equal(1234.5, restored.HullMassKg, 6);
        Assert.True(restored.VirtualPropulsion.HasVirtualPropulsion);
        Assert.Equal(100f, restored.VirtualPropulsion.FuelMass, 3);
        Assert.Single(restored.OriginalTerrain);
        Assert.Equal(new IntVec3(3, 0, 4), restored.OriginalTerrain[0].Cell);
        Assert.Equal("PFL_ShipFloor", restored.OriginalTerrain[0].FoundationDefName);
        Assert.Equal("PFL_ShipFloor", restored.OriginalTerrain[0].TerrainDefName);
        Assert.Equal("RoofConstructed", restored.OriginalTerrain[0].RoofDefName);
    }

    private static T RoundTrip<T>(T data) where T : IExposable
    {
        string path = Path.Combine(Path.GetTempPath(), "pfl-payload-" + Guid.NewGuid() + ".xml");
        var prefs = AccessTools.Field(typeof(Prefs), "data"); object previous = prefs.GetValue(null);
        prefs.SetValue(null, RuntimeHelpers.GetUninitializedObject(prefs.FieldType));
        var bootstrap = new Harmony("PFL.Landing.PayloadScribe");
        bootstrap.Patch(AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) }), prefix: new HarmonyMethod(typeof(LandingPersistenceTests), nameof(ThrowScribeError)));
        bootstrap.Patch(AccessTools.Method(typeof(GenTypes), nameof(GenTypes.GetTypeInAnyAssembly), new[] { typeof(string), typeof(string) }), prefix: new HarmonyMethod(typeof(LandingPersistenceTests), nameof(ResolveModType)));
        try
        {
            Scribe.saver.InitSaving(path, "payload-test"); Scribe_Deep.Look(ref data, "data"); Scribe.saver.FinalizeSaving();
            T restored = default; Scribe.loader.InitLoading(path); Scribe_Deep.Look(ref restored, "data"); Scribe.loader.FinalizeLoading(); return restored;
        }
        finally { bootstrap.UnpatchAll(bootstrap.Id); Scribe.ForceStop(); prefs.SetValue(null, previous); if (File.Exists(path)) File.Delete(path); }
    }
}
