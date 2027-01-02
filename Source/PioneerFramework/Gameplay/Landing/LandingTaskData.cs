using System;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Landing
{
    public enum LandingTransitStatus { InFlight, PreparingDestination, AwaitingPlacement, Transferring, Completing, Completed, FailedRecoverable, Blocked, AwaitingMapRequest }
    public enum LandingMapStatus { Pending, Transferred, Cleaned }

    /// <summary>接地时刻的天体相对快照；等待访问期间不随轨道时钟重算。</summary>
    public sealed class SurfaceTouchdownData : IExposable
    {
        public double PhysicsTick, GroundSpeed, LatitudeRad, LongitudeRad;
        public DVector3 PositionBody, VelocityBody;
        public void ExposeData()
        {
            Scribe_Values.Look(ref PhysicsTick, "physicsTick"); Scribe_Values.Look(ref GroundSpeed, "groundSpeed");
            Scribe_Values.Look(ref LatitudeRad, "latitude"); Scribe_Values.Look(ref LongitudeRad, "longitude");
            DVector3.Scribe("positionBody", ref PositionBody); DVector3.Scribe("velocityBody", ref VelocityBody);
        }
    }

    public sealed class LandingReport
    {
        public bool Success { get; }
        public string ReasonKey { get; }
        public object[] Arguments { get; }
        public LandingReport(bool success, string reasonKey = "", params object[] arguments)
        { Success = success; ReasonKey = reasonKey; Arguments = arguments; }
        public string Text => string.IsNullOrEmpty(ReasonKey) ? "" : ReasonKey.Translate(Arguments).ToString();
        public static LandingReport Ok() => new LandingReport(true);
        public static LandingReport Reject(string key, params object[] args) => new LandingReport(false, key, args);
    }

    public sealed class LandingSourceMapData : IExposable
    {
        public string SourceKey = Guid.NewGuid().ToString("N");
        public List<int> EntityIds = new List<int>();
        public int MapId = -1;
        public List<IntVec3> SourceCells = new List<IntVec3>();
        public IntVec3 TargetOrigin;
        public LandingMapStatus Status;
        public string OperationId(string taskId) => $"landing:{taskId}:{SourceKey}";
        public void ExposeData()
        {
            Scribe_Values.Look(ref SourceKey, "sourceKey"); Scribe_Values.Look(ref MapId, "mapId", -1);
            Scribe_Collections.Look(ref EntityIds, "entityIds", LookMode.Value);
            Scribe_Collections.Look(ref SourceCells, "sourceCells", LookMode.Value);
            Scribe_Values.Look(ref TargetOrigin, "targetOrigin"); Scribe_Values.Look(ref Status, "status");
        }
    }

    public sealed class LandingSuspensionData : IExposable
    {
        public bool IsActive, IsMovable, IsCollidable;
        [Unsaved] internal object? StartupManeuverTracker;
        public void ExposeData()
        { Scribe_Values.Look(ref IsActive, "active"); Scribe_Values.Look(ref IsMovable, "movable"); Scribe_Values.Look(ref IsCollidable, "collidable"); }
    }

    public sealed class LandingFuelDebit : IExposable
    {
        public int EntityId = -1, MapId = -1, EntryIndex = -1;
        public string PropellantDefName = "";
        public double Before, After;
        public List<string> TankIds = new List<string>();
        public List<float> TankMasses = new List<float>();
        public void ExposeData()
        {
            Scribe_Values.Look(ref EntityId, "entityId", -1); Scribe_Values.Look(ref MapId, "mapId", -1);
            Scribe_Values.Look(ref EntryIndex, "entryIndex", -1); Scribe_Values.Look(ref PropellantDefName, "propellant");
            Scribe_Values.Look(ref Before, "before"); Scribe_Values.Look(ref After, "after");
            Scribe_Collections.Look(ref TankIds, "tankIds", LookMode.Value); Scribe_Collections.Look(ref TankMasses, "tankMasses", LookMode.Value);
        }
    }
    public sealed class LandingFuelReceipt : IExposable
    {
        public bool Committed;
        public double QuotedDeltaV, ConsumedKg;
        public List<LandingFuelDebit> Debits = new List<LandingFuelDebit>();
        public void ExposeData()
        {
            Scribe_Values.Look(ref Committed, "committed"); Scribe_Values.Look(ref QuotedDeltaV, "deltaV");
            Scribe_Values.Look(ref ConsumedKg, "consumedKg"); Scribe_Collections.Look(ref Debits, "debits", LookMode.Deep);
        }
    }
    public sealed class LandingCleanupProgress : IExposable
    {
        public bool Notified, SpaceRemoved;
        public void ExposeData() { Scribe_Values.Look(ref Notified, "notified"); Scribe_Values.Look(ref SpaceRemoved, "spaceRemoved"); }
    }
    public sealed class LandingVirtualPropulsionData : IExposable
    {
        public bool HasVirtualPropulsion;
        public string PropellantDefName = "";
        public float Ve, MassFlow, FuelCapacity;
        public double FuelMass;
        public void ExposeData()
        {
            Scribe_Values.Look(ref HasVirtualPropulsion, "hasVirtual"); Scribe_Values.Look(ref PropellantDefName, "propellant");
            Scribe_Values.Look(ref Ve, "ve"); Scribe_Values.Look(ref MassFlow, "massFlow");
            Scribe_Values.Look(ref FuelMass, "fuelMass"); Scribe_Values.Look(ref FuelCapacity, "capacity");
        }
    }

    /// <summary>P1-2：实得落点快照。报价/经纬度/距离必须对应 TargetTile，不能拿玩家原选格冒充。</summary>
    public sealed class LandingDestinationSnapshot : IExposable
    {
        public PlanetTile Tile = PlanetTile.Invalid;
        public bool HasQuote;
        public double DeltaV, SurfaceDistance, MaxSurfaceDistance, LatitudeRad, LongitudeRad;
        public string Spot = "";
        public void ExposeData()
        {
            Scribe_Values.Look(ref Tile, "tile");
            Scribe_Values.Look(ref HasQuote, "hasQuote");
            Scribe_Values.Look(ref DeltaV, "deltaV");
            Scribe_Values.Look(ref SurfaceDistance, "surfaceDistance");
            Scribe_Values.Look(ref MaxSurfaceDistance, "maxDistance");
            Scribe_Values.Look(ref LatitudeRad, "latitude");
            Scribe_Values.Look(ref LongitudeRad, "longitude");
            Scribe_Values.Look(ref Spot, "spot");
        }
    }

    public sealed class LandingTaskData : IExposable, ILoadReferenceable
    {
        public string TaskId = Guid.NewGuid().ToString("N");
        public int GroupId, TargetBodyId, StartTick, DurationTicks = 180;
        public int DestinationParentId = -1, DestinationMapId = -1, RecoverySiteId = -1;
        /// <summary>P2-3b：本任务落地后对应的 ShipRecord.CraftId；多源转移复用同一条船。</summary>
        public int ShipCraftId = -1;
        /// <summary>P0-2b：「放不下」后强制重新找空地/生成新图，不复用当前 destination map。</summary>
        public bool ForceNewDestination;
        /// <summary>P1-2：初始落点是否已在报价/扣料前解析（已有图或 BFS 实得格）。</summary>
        public bool DestinationResolved;
        public List<int> EntityIds = new List<int>(), MaplessEntityIds = new List<int>();
        public PlanetTile TargetTile = PlanetTile.Invalid;
        public SystemVec3 DepartureCenter, StartPosition;
        /// <summary>P1-2：出发时刻的船速度/天体速度/物理 tick，用于外扩后重算实得格报价。</summary>
        public SystemVec3 StartVelocity, DepartureVelocity;
        public double StartPhysicsTick;
        public LandingDestinationSnapshot Destination = new();
        public LandingTransitStatus Status, ResumeStage;
        // 旧档缺少快照时仍表示主动降落。
        public SurfaceTouchdownData? Touchdown;
        public LandingFuelReceipt FuelReceipt = new LandingFuelReceipt();
        public LandingSuspensionData Suspension = new LandingSuspensionData();
        public List<LandingSourceMapData> SourceMaps = new List<LandingSourceMapData>();
        public LandingCleanupProgress Cleanup = new LandingCleanupProgress();
        public string FailureReason = "";
        public string GetUniqueLoadID() => "PFL_Landing_" + TaskId;
        public bool TryTransition(LandingTransitStatus next, out string reasonKey)
        {
            reasonKey = "";
            if (Status == LandingTransitStatus.Completed || Status == LandingTransitStatus.Blocked)
            { reasonKey = "PFL_LandingInvalidState"; return false; }
            bool allowed = next == LandingTransitStatus.FailedRecoverable || next == LandingTransitStatus.Blocked ||
                (Status == LandingTransitStatus.InFlight && (next == LandingTransitStatus.PreparingDestination || next == LandingTransitStatus.Completing)) ||
                (Status == LandingTransitStatus.PreparingDestination && next == LandingTransitStatus.AwaitingPlacement) ||
                (Status == LandingTransitStatus.AwaitingPlacement && next == LandingTransitStatus.Transferring) ||
                (Status == LandingTransitStatus.AwaitingPlacement && next == LandingTransitStatus.PreparingDestination) ||
                (Status == LandingTransitStatus.Transferring && (next == LandingTransitStatus.AwaitingPlacement || next == LandingTransitStatus.Completing)) ||
                (Status == LandingTransitStatus.Completing && next == LandingTransitStatus.Completed) ||
                (Status == LandingTransitStatus.AwaitingMapRequest && next == LandingTransitStatus.PreparingDestination) ||
                (Status == LandingTransitStatus.FailedRecoverable && next == ResumeStage);
            if (!allowed) { reasonKey = "PFL_LandingInvalidState"; return false; }
            Status = next; return true;
        }
        public void ExposeData()
        {
            Scribe_Values.Look(ref TaskId, "taskId"); Scribe_Values.Look(ref GroupId, "groupId");
            Scribe_Values.Look(ref TargetBodyId, "bodyId"); Scribe_Values.Look(ref TargetTile, "targetTile");
            Scribe_Values.Look(ref DestinationResolved, "destinationResolved");
            Scribe_Deep.Look(ref Destination, "destination");
            Scribe_Values.Look(ref StartTick, "startTick"); Scribe_Values.Look(ref DurationTicks, "duration", 180);
            Scribe_Values.Look(ref DestinationParentId, "destinationParent", -1); Scribe_Values.Look(ref DestinationMapId, "destinationMap", -1);
            Scribe_Values.Look(ref ShipCraftId, "shipCraftId", -1);
            Scribe_Values.Look(ref ForceNewDestination, "forceNewDestination");
            Scribe_Values.Look(ref RecoverySiteId, "recoverySite", -1);
            Scribe_Collections.Look(ref EntityIds, "entities", LookMode.Value); Scribe_Collections.Look(ref MaplessEntityIds, "maplessEntities", LookMode.Value);
            SystemVec3.Scribe("departureCenter", ref DepartureCenter); SystemVec3.Scribe("startPosition", ref StartPosition);
            SystemVec3.Scribe("startVelocity", ref StartVelocity); SystemVec3.Scribe("departureVelocity", ref DepartureVelocity);
            Scribe_Values.Look(ref StartPhysicsTick, "startPhysicsTick");
            Scribe_Values.Look(ref Status, "status"); Scribe_Values.Look(ref ResumeStage, "resumeStage");
            Scribe_Deep.Look(ref Touchdown, "touchdown");
            Scribe_Deep.Look(ref FuelReceipt, "fuelReceipt"); Scribe_Deep.Look(ref Suspension, "suspension");
            Scribe_Collections.Look(ref SourceMaps, "sourceMaps", LookMode.Deep); Scribe_Deep.Look(ref Cleanup, "cleanup");
            Scribe_Values.Look(ref FailureReason, "failure");
        }
    }
}
