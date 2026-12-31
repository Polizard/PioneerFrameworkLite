using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Payload;
using NFexp.Testing;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Ground;

public enum GroundTask { Install, Unload, FillStore, FillPad, DrainPad, Connect, ClearStand, Recover }

public static class GroundCrew
{
    public const float UnitKg = (float)NfFuelingCore.ChemfuelKgPerUnit;
    public static int Units(float kg) => float.IsFinite(kg) && kg > 0 ? (int)Math.Floor(kg / UnitKg + 1e-6) : 0;
    public static bool CanSupply(CompPropellantStore tank, float demand) =>
        tank.parent.Spawned && tank.parent.Faction == Faction.OfPlayer && !tank.parent.IsForbidden(Faction.OfPlayer) &&
        (demand > 0 ? tank.StoredKg : tank.FreeKg) > 0.001f;

    public static bool Wants(Thing site, GroundTask task, Thing? source, int id)
    {
        if (task == GroundTask.Recover)
            return site.TryGetComp<CompPayloadManifest>() is { ReadyForRecovery:true } manifest &&
                manifest.recoveryLaunchId == id && AerospaceGroundService.Instance?.GetLaunch(id) is
                    { settled:false, HomeConfirmed:true } flight && flight.MatchesManifest(manifest);
        if (task == GroundTask.FillStore)
            return site.TryGetComp<CompPropellantStore>() is { intakeEnabled: true } store &&
                store.intakeVersion == id && Units(store.FreeKg) > 0;
        if (task == GroundTask.ClearStand)
            return site.TryGetComp<CompEngineStand>() is { HasProject:false, HasStock:true } stand &&
                stand.OrderVersion == id;
        var pad = site.TryGetComp<CompLaunchPad>();
        if (pad?.CurrentOrder is not { CanTransfer:true } order || !pad.Powered || !pad.HasRocket || order.orderId != id) return false;
        var plan = order.service;
        return task switch
        {
            GroundTask.Install => source != null && source == plan.cargo && !source.Destroyed &&
                pad.Manifest?.CanInstall(source, out _) == true &&
                FlightTask.For(order.missionKind)?.Accepts(pad.Manifest,source.def.defName) == true,
            GroundTask.Unload => plan.unloading && pad.Manifest?.Status == PayloadManifestStatus.Loaded &&
                (plan.unloadThingId < 0 || pad.Manifest.Items.Any(t=>t.thingIDNumber==plan.unloadThingId)),
            GroundTask.Connect => !pad.IsSimple && order.FuelRequested && plan.hoseStoreId < 0 &&
                source?.TryGetComp<CompPropellantStore>() is { } tank && tank.InRange(site.Position) &&
                tank.parent.Map == site.Map && tank.parent.Faction == Faction.OfPlayer,
            GroundTask.DrainPad => pad.IsSimple && order.FuelRequested && plan.draining,
            GroundTask.FillPad => pad.IsSimple && order.FuelRequested && !plan.draining,
            _ => false
        };
    }

    public static bool Takeable(Pawn pawn, Thing site, Thing source, GroundTask task)
    {
        if (!EngineStandJobUtility.CanTakeMaterial(pawn,source) ||
            pawn.carryTracker.MaxStackSpaceEver(source.def) < 1) return false;
        if (task == GroundTask.Install)
            return (source.Position - CompPayloadManifest.PadSearchCenter(site)).LengthHorizontal <=
                PayloadSearchRules.DefaultPadSearchRadius + 0.001f;
        return source.def == ThingDefOf.Chemfuel && (task == GroundTask.FillStore
            ? site.TryGetComp<CompPropellantStore>()?.InRange(source.Position) == true
            : (source.Position - site.Position).LengthHorizontal <= FuelingBridge.SimpleFuelRadius + 0.001f);
    }

    public static JobDriver_GroundCrew? Worker(Thing site)
    {
        if (site.Map == null) return null;
        foreach (var p in site.Map.mapPawns.FreeColonistsSpawned)
            if (p.jobs.curDriver is JobDriver_GroundCrew crew && crew.Site == site) return crew;
        return null;
    }
}

public sealed class WorkGiver_GroundCrew : WorkGiver_Scanner
{
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.BuildingArtificial);
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
    {
        foreach (var b in pawn.Map.listerBuildings.allBuildingsColonist)
            if (b.TryGetComp<CompPayloadManifest>()?.Recovering == true ||
                b.TryGetComp<CompLaunchPad>()?.CurrentOrder?.ServicePending == true ||
                b.TryGetComp<CompPropellantStore>() is { intakeEnabled:true } ||
                b.TryGetComp<CompEngineStand>() is { HasProject:false, HasStock:true })
                yield return b;
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false) =>
        TryPlan(pawn,t,forced,out _,out _,out _);

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (!TryPlan(pawn,t,forced,out var task,out var source,out int id)) return null!;
        var def = DefDatabase<JobDef>.GetNamed("NFexp_Crew_" + task);
        var job = source == null ? JobMaker.MakeJob(def,t) : JobMaker.MakeJob(def,t,source);
        job.count = id;
        return job;
    }

    public static bool TryPlan(Pawn pawn, Thing site, bool forced, out GroundTask task, out Thing? source, out int id)
    {
        task = default;
        source = null;
        id = -1;
        var pad = site.TryGetComp<CompLaunchPad>();
        var store = site.TryGetComp<CompPropellantStore>();
        var stand = site.TryGetComp<CompEngineStand>();
        var order = pad?.CurrentOrder;
        bool recover = pad?.Manifest?.Recovering == true;
        if (!recover && order?.ServicePending != true && store?.intakeEnabled != true &&
            stand is not { HasProject:false, HasStock:true }) return false;
        var danger = forced ? Danger.Deadly : pawn.NormalMaxDanger();
        if (!EngineStandJobUtility.CanWorkAt(pawn,site,WorkTypeDefOf.Hauling) ||
            !pawn.CanReserveAndReach(site,PathEndMode.Touch,danger)) return false;
        bool Available(Thing t) => pawn.CanReserveAndReach(t,PathEndMode.ClosestTouch,danger);
        if (recover)
        {
            id = pad!.Manifest!.recoveryLaunchId;
            task = GroundTask.Recover;
            return GroundCrew.Wants(site,task,null,id);
        }
        if (stand != null)
        {
            id = stand.OrderVersion;
            task = GroundTask.ClearStand;
            return true;
        }
        if (store != null)
        {
            if (GroundCrew.Units(store.FreeKg) < 1) return false;
            id = store.intakeVersion;
            task = GroundTask.FillStore;
        }
        else
        {
            if (pad == null || !pad.Powered || !pad.HasRocket || order == null || order.craftId < 0) return false;
            id = order.orderId;
            if (order.service.unloading)
            {
                task = GroundTask.Unload;
                return GroundCrew.Wants(site,task,null,id);
            }
            if (order.service.cargo is { Spawned:true } cargo && GroundCrew.Wants(site,GroundTask.Install,cargo,id)
                && GroundCrew.Takeable(pawn,site,cargo,GroundTask.Install) && Available(cargo))
            {
                task = GroundTask.Install;
                source = cargo;
                return true;
            }
            if (!order.FuelRequested || order.service.hoseStoreId >= 0) return false;
            float demand = order.CurrentDemand();
            if (Math.Abs(demand) <= 0.001f) return false;
            if (!pad.IsSimple)
            {
                task = GroundTask.Connect;
                source = FuelingBridge.StoresForPad(pawn.Map,site.Position)
                    .FirstOrDefault(s => GroundCrew.CanSupply(s,demand) && !s.parent.IsForbidden(pawn) && Available(s.parent))?.parent;
                return source != null;
            }
            if (GroundCrew.Units(Math.Abs(demand)) < 1) return false;
            if (demand < 0) { task = GroundTask.DrainPad; return true; }
            task = GroundTask.FillPad;
        }
        GroundTask haul = task;
        source = GenClosest.ClosestThingReachable(pawn.Position,pawn.Map,ThingRequest.ForDef(ThingDefOf.Chemfuel),
            PathEndMode.ClosestTouch,TraverseParms.For(pawn,danger),9999f,
            item => GroundCrew.Takeable(pawn,site,item,haul) && pawn.CanReserve(item));
        return source != null;
    }
}
