using System;
using System.Collections.Generic;
using NFexp.Testing;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace NFexp.Ground;

public sealed class JobDriver_GroundCrew : JobDriver
{
    public Thing Site => job.targetA.Thing;
    public Thing? Source => job.targetB.Thing;
    public CompLaunchPad? Pad => Site.TryGetComp<CompLaunchPad>();
    public GroundOrderRecord? Order => Pad?.CurrentOrder;
    public CompPropellantStore? Store => Site.TryGetComp<CompPropellantStore>();
    public GroundTask Task => task ??= Enum.Parse<GroundTask>(job.def.defName.Substring("NFexp_Crew_".Length));
    GroundTask? task;
    int version;
    int duration = 120;
    public List<IntVec3> path = new();

    public bool Hauling => Task is GroundTask.Install or GroundTask.FillPad or GroundTask.FillStore;
    public bool Laying => Task == GroundTask.Connect && CurToilIndex == 3;
    public bool Working => CurToilIndex == (Task == GroundTask.Connect ? 4 : Hauling ? 3 : 1);
    public float Progress => Working ? Mathf.Clamp01(1f - ticksLeftThisToil / (float)duration) : 0f;
    public int Version => Task switch
    {
        GroundTask.Install or GroundTask.Unload => Order?.service.cargoVersion ?? -1,
        GroundTask.FillStore or GroundTask.ClearStand or GroundTask.Recover => job.count,
        _ => Order?.service.fuelVersion ?? -1
    };

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref version,"nfWorkVersion");
        Scribe_Values.Look(ref duration,"nfWorkTicks",120);
        Scribe_Collections.Look(ref path,"nfWalkedHose",LookMode.Value);
        path ??= new();
    }

    public override bool? IsSameJobAs(Job other) => job.count != other.count ? false : null;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (!EngineStandJobUtility.CanWorkAt(pawn,Site,WorkTypeDefOf.Hauling) ||
            !GroundCrew.Wants(Site,Task,Source,job.count) || !pawn.CanReserve(Site)) return false;
        if (Hauling && (Source == null || !GroundCrew.Takeable(pawn,Site,Source,Task))) return false;
        if (Source != null && !pawn.CanReserve(Source)) return false;
        version = Version;
        duration = Task switch
        {
            GroundTask.Install => 240,
            GroundTask.Unload => 180,
            GroundTask.Recover => 240,
            GroundTask.Connect => 90,
            GroundTask.ClearStand => 90,
            GroundTask.DrainPad => TransferTicks(ThingDefOf.Chemfuel.stackLimit),
            _ => 120
        };
        if (!pawn.Reserve(Site,job,errorOnFailed:errorOnFailed)) return false;
        if (Source == null || pawn.Reserve(Source,job,errorOnFailed:errorOnFailed)) return true;
        pawn.Map.reservationManager.Release(Site,pawn,job);
        return false;
    }

    public int TransferTicks(int units)
    {
        float rate = Store?.Props.intakeKgPerSecond ?? Pad?.Props.fuelPumpKgPerSecond ?? 0;
        return Math.Max(90,(int)Math.Ceiling(60 * units * GroundCrew.UnitKg / Math.Max(rate,1)));
    }

    public bool ValidWork()
    {
        if (!EngineStandJobUtility.CanWorkAt(pawn,Site,WorkTypeDefOf.Hauling) ||
            !EngineStandJobUtility.HoldsThing(pawn,job,Site) || version != Version ||
            !GroundCrew.Wants(Site,Task,Source,job.count)) return false;
        if (Task == GroundTask.Connect && (Source == null || Source.IsForbidden(pawn) ||
            !EngineStandJobUtility.HoldsThing(pawn,job,Source))) return false;
        if (Hauling && CurToilIndex >= 2 && (Source == null || Source.Destroyed ||
            Source != pawn.carryTracker.CarriedThing)) return false;
        return !Working || pawn.CanReachImmediate(Site,PathEndMode.Touch);
    }

    // Only the final instant toil may settle a transfer, including after a save/load.
    public bool CanCommit(Thing site, GroundTask kind) =>
        OnLastToil && Task == kind && site == Site && pawn.CurJob == job && ValidWork() &&
        pawn.CanReachImmediate(Site,PathEndMode.Touch);

    public bool Servicing(GroundOrderRecord? order, GroundTask kind) =>
        order != null && order == Order && CanCommit(Site,kind);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => !ValidWork());
        if (Hauling || Task == GroundTask.Connect)
        {
            yield return Toils_Goto.GotoThing(TargetIndex.B,PathEndMode.ClosestTouch)
                .FailOnDespawnedNullOrForbidden(TargetIndex.B);
            if (Hauling) yield return Toils_General.Do(Pickup);
            else
            {
                yield return Toils_General.Wait(75,TargetIndex.B).WithProgressBarToilDelay(TargetIndex.B)
                    .FailOn(() => !pawn.CanReachImmediate(Source,PathEndMode.Touch));
                yield return Toils_General.Do(() =>
                {
                    if (!pawn.CanReachImmediate(Source,PathEndMode.Touch)) EndJobWith(JobCondition.Incompletable);
                    else path.Add(pawn.Position);
                });
            }
        }
        var go = Toils_Goto.GotoThing(TargetIndex.A,PathEndMode.Touch);
        if (Task == GroundTask.Connect)
            go.AddPreTickAction(() =>
            {
                if (!GroundServicePlan.Step(path,pawn.Position)) EndJobWith(JobCondition.Incompletable);
            });
        yield return go;
        var work = Toils_General.Wait(duration,TargetIndex.A);
        work.AddPreInitAction(() =>
        {
            if (Task == GroundTask.Connect && !GroundServicePlan.Step(path,pawn.Position))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }
            if (Task is GroundTask.FillPad or GroundTask.FillStore && Source != null)
                duration = TransferTicks(Source.stackCount);
            work.defaultDuration = ticksLeftThisToil = duration;
        });
        yield return work.WithProgressBarToilDelay(TargetIndex.A);
        yield return Toils_General.Do(() =>
        {
            if (!CanCommit(Site,Task) || !FinishWork()) EndJobWith(JobCondition.Incompletable);
        });
    }

    public void Pickup()
    {
        var item = Source;
        if (item == null || !GroundCrew.Takeable(pawn,Site,item,Task) ||
            !pawn.CanReachImmediate(item,PathEndMode.ClosestTouch) ||
            !EngineStandJobUtility.HoldsThing(pawn,job,item) || pawn.carryTracker.CarriedThing != null)
        {
            EndJobWith(JobCondition.Incompletable);
            return;
        }
        int count = Task == GroundTask.Install ? 1 : GroundCrew.Units(Store?.FreeKg ?? Order!.CurrentDemand());
        count = Math.Min(count,Math.Min(item.stackCount,pawn.carryTracker.AvailableStackSpace(item.def)));
        if (count <= 0 || pawn.carryTracker.TryStartCarry(item,count,reserve:false) <= 0)
        {
            EndJobWith(JobCondition.Incompletable);
            return;
        }
        job.SetTarget(TargetIndex.B,pawn.carryTracker.CarriedThing);
    }

    public bool FinishWork()
    {
        if (!CanCommit(Site,Task)) return false;
        if (Task == GroundTask.Recover)
            return Pad!.Manifest!.TryRecoverToMap(pawn.Map,pawn.Position,out _,pawn);
        if (Task == GroundTask.ClearStand)
            return Site.TryGetComp<CompEngineStand>().TryDropStockOnMap(pawn.Map,pawn.Position);
        if (Task == GroundTask.FillStore)
        {
            if (Source?.def != ThingDefOf.Chemfuel || Store == null) return false;
            int count = Math.Min(Source.stackCount,GroundCrew.Units(Store.FreeKg));
            if (count <= 0) return false;
            float accepted = Store.AddKg(count * GroundCrew.UnitKg);
            if (accepted != count * GroundCrew.UnitKg) { Store.TakeKg(accepted); return false; }
            Source.SplitOff(count).Destroy(DestroyMode.Vanish);
            return true;
        }
        var order = Order!;
        var plan = order.service;
        if (Task == GroundTask.Connect)
        {
            plan.outlet = Source;
            plan.hoseStoreId = Source!.thingIDNumber;
            plan.route = new List<IntVec3>(path);
            if (order.HoseReady(pawn.Map,Site.Position,Source.TryGetComp<CompPropellantStore>())) return true;
            plan.Disconnect();
            return false;
        }
        if (Task is GroundTask.Install or GroundTask.Unload)
        {
            var manifest = Pad!.Manifest!;
            bool done = Task == GroundTask.Install ? manifest.InstallFrom(pawn,Source!) :
                manifest.TryUnloadToCell(pawn.Position,pawn.Map,out _,pawn);
            if (done) order.StopCargo();
            return done;
        }
        float demand = order.CurrentDemand();
        float moved = Task == GroundTask.FillPad ?
            FuelingBridge.PumpNearbyFuel(pawn.Map,order,Site.Position,demand,out _,pawn) :
            FuelingBridge.DrainToNearby(pawn.Map,order,Site.Position,
                Math.Min(-demand,ThingDefOf.Chemfuel.stackLimit * GroundCrew.UnitKg),out _,pawn);
        if (moved <= 0 || moved >= Math.Abs(demand) - 0.001f) order.StopFuel();
        return moved > 0;
    }

    public override bool ModifyCarriedThingDrawPos(ref Vector3 drawPos, ref bool flip)
    {
        if (!Working || Task != GroundTask.Install) return false;
        drawPos = GroundCrewDrawing.Hoist(this);
        flip = false;
        return true;
    }
}
