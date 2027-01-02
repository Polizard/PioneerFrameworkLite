using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Payload;
using RimWorld;
using Verse;

namespace NFexp.Ground;

public sealed class GroundServicePlan : IExposable
{
    public float targetKg = -1;
    public bool draining;
    public int fuelVersion;
    public int cargoVersion;
    public Thing? cargo;
    public bool unloading;
    public int unloadThingId = -1;
    public int hoseStoreId = -1;
    public List<IntVec3> route = new();
    public bool flowing;
    public Thing? outlet;
    public const int ReelTicks = 90;
    public int retractTick = -1;
    public bool Reeling => retractTick >= 0 && route.Count > 0 &&
        AerospaceGroundService.CurrentTick - retractTick < ReelTicks;
    public float ExtendedFraction => retractTick < 0 ? 1f :
        Math.Clamp(1f - (AerospaceGroundService.CurrentTick - retractTick) / (float)ReelTicks,0f,1f);

    public void Retract()
    {
        if (hoseStoreId >= 0 && outlet is { Spawned:true } && route.Count > 0)
        {
            flowing = false;
            retractTick = AerospaceGroundService.CurrentTick;
            return;
        }
        Disconnect();
    }

    public void Disconnect()
    {
        hoseStoreId = -1;
        outlet = null;
        retractTick = -1;
        route.Clear();
        flowing = false;
    }

    public static bool Step(List<IntVec3> path, IntVec3 cell)
    {
        if (!cell.IsValid) return false;
        if (path.Count > 0)
        {
            if (path[^1] == cell) return true;
            if ((path[^1] - cell).LengthHorizontalSquared > 2) return false;
            int at = path.IndexOf(cell);
            if (at >= 0)
            {
                path.RemoveRange(at + 1, path.Count - at - 1);
                return true;
            }
        }
        path.Add(cell);
        return true;
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref targetKg, "targetKg", -1f);
        Scribe_Values.Look(ref draining, "draining");
        Scribe_Values.Look(ref fuelVersion, "fuelVersion");
        Scribe_Values.Look(ref cargoVersion, "cargoVersion");
        Scribe_References.Look(ref cargo, "cargo");
        Scribe_Values.Look(ref unloading, "unloading");
        Scribe_Values.Look(ref unloadThingId, "unloadThingId", -1);
        Scribe_References.Look(ref outlet, "hoseOutlet");
        Scribe_Values.Look(ref retractTick, "retractTick", -1);
        Scribe_Values.Look(ref hoseStoreId, "hoseStore", -1);
        Scribe_Collections.Look(ref route, "hosePath", LookMode.Value);
        route ??= new();
    }
}

public sealed partial class GroundOrderRecord
{
    public GroundServicePlan service = new();
    public bool FuelRequested => autoFuel || service.targetKg >= 0;
    public bool CargoRequested => service.cargo != null || service.unloading;
    public bool ServicePending => CanTransfer && (CargoRequested || FuelRequested || service.Reeling);

    public void StopCargo()
    {
        service.cargo = null;
        service.unloading = false;
        service.unloadThingId = -1;
        service.cargoVersion++;
    }

    public bool RequestUnload(CompLaunchPad pad, Thing item)
    {
        if (pad.Manifest?.Items.Contains(item) != true || !RequestCargo(pad, null)) return false;
        service.unloadThingId = item.thingIDNumber;
        return true;
    }

    public bool RequestCargo(CompLaunchPad pad, Thing? item)
    {
        if (!CanTransfer || CargoRequested || pad.CurrentOrder != this || pad.Manifest is not { } manifest) return false;
        if (item == null)
        {
            if (manifest.Status != PayloadManifestStatus.Loaded || manifest.Count == 0) return false;
        }
        else if (!item.Spawned || item.Map != pad.parent.Map || item.stackCount != 1 ||
                 item.IsForbidden(Faction.OfPlayer) || !manifest.CanInstall(item, out _) ||
                 FlightTask.For(missionKind)?.Accepts(manifest, item.def.defName) != true ||
                 (item.Position - CompPayloadManifest.PadSearchCenter(pad.parent)).LengthHorizontal >
                 PayloadSearchRules.DefaultPadSearchRadius + 0.001f) return false;
        service.cargoVersion++;
        service.unloading = item == null;
        service.unloadThingId = -1;
        service.cargo = item;
        return true;
    }

    public void StopFuel()
    {
        autoFuel = false;
        service.targetKg = -1;
        service.draining = false;
        service.fuelVersion++;
        service.Retract();
    }

    public bool RequestFuel(float current, float capacity, float amount, bool drain, bool wholeUnits)
    {
        if (!CanTransfer || !float.IsFinite(current) || !float.IsFinite(capacity) || !float.IsFinite(amount)
            || current < 0 || current > capacity || amount <= 0) return false;
        amount = Math.Min(amount, drain ? current : capacity - current);
        if (wholeUnits) amount = GroundCrew.Units(amount) * GroundCrew.UnitKg;
        if (amount <= 0.001f) return false;
        StopFuel();
        service.targetKg = drain ? current - amount : current + amount;
        service.draining = drain;
        return true;
    }

    public float Demand(float current, float capacity)
    {
        if (!CanTransfer || !FuelRequested || !float.IsFinite(current) || !float.IsFinite(capacity)) return 0;
        float difference = (autoFuel ? capacity : service.targetKg) - current;
        return service.draining ? Math.Min(0, difference) : Math.Max(0, Math.Min(capacity - current, difference));
    }

    public float CurrentDemand()
    {
        var fuel = FuelingBridge.FuelSummaryOf(this);
        return fuel == null ? 0 : Demand(fuel.totalActualKg, fuel.totalCapacityKg);
    }

    public bool HoseReady(Map map, IntVec3 pos, CompPropellantStore tank)
    {
        if (!CanTransfer || !FuelRequested || service.retractTick >= 0 || service.outlet != tank.parent || map.uniqueID != mapId || tank.parent.Map != map ||
            tank.parent.thingIDNumber != service.hoseStoreId || !tank.InRange(pos) ||
            tank.parent.Faction != Faction.OfPlayer || tank.parent.IsForbidden(Faction.OfPlayer)) return false;
        var pad = AerospaceGroundService.Instance?.PadOf(this);
        if (pad == null || pad.IsSimple || !pad.Powered || !pad.HasRocket || pad.CurrentOrder != this || pad.parent.Position != pos ||
            pad.parent.Faction != Faction.OfPlayer || pad.parent.IsForbidden(Faction.OfPlayer)) return false;
        var path = service.route;
        if (path.Count == 0 || !tank.parent.OccupiedRect().ExpandedBy(1).Contains(path[0]) ||
            !pad.parent.OccupiedRect().ExpandedBy(1).Contains(path[^1])) return false;
        for (int i = 0; i < path.Count; i++)
        {
            var p = path[i];
            if (!p.InBounds(map) || !p.Walkable(map)) return false;
            if (i == 0) continue;
            var prev = path[i-1];
            if ((p - prev).LengthHorizontalSquared > 2) return false;
            if (p.x != prev.x && p.z != prev.z &&
                !new IntVec3(p.x,0,prev.z).Walkable(map) && !new IntVec3(prev.x,0,p.z).Walkable(map)) return false;
        }
        return true;
    }

    public void ServiceTick(CompLaunchPad pad, float seconds)
    {
        if (service.cargo?.Destroyed == true) StopCargo();
        service.flowing = false;
        if (service.retractTick >= 0)
        {
            if (service.Reeling) return;
            service.Disconnect();
        }
        if (!CanTransfer || !FuelRequested) return;
        var fuel = FuelingBridge.FuelSummaryOf(this);
        if (fuel == null || fuel.tanks.Count == 0) return;
        float demand = Demand(fuel.totalActualKg, fuel.totalCapacityKg);
        if (Math.Abs(demand) <= 0.001f || (pad.IsSimple && GroundCrew.Units(Math.Abs(demand)) == 0))
        {
            StopFuel();
            return;
        }
        if (pad.IsSimple || service.hoseStoreId < 0 || !pad.Powered) return;
        Map map = pad.parent.Map;
        var pos = pad.parent.Position;
        var tanks = FuelingBridge.StoresForPad(map, pos);
        var tank = tanks.FirstOrDefault(t => t.parent.thingIDNumber == service.hoseStoreId);
        if (tank == null || !HoseReady(map, pos, tank))
        {
            service.Disconnect();
            return;
        }
        if (!GroundCrew.CanSupply(tank, demand))
        {
            if (tanks.Any(t => GroundCrew.CanSupply(t, demand))) service.Retract();
            return;
        }
        float budget = Math.Min(Math.Abs(demand), pad.Props.fuelPumpKgPerSecond * seconds);
        float moved = demand > 0 ? FuelingBridge.PumpFuel(map, this, pos, budget, tank)
            : FuelingBridge.DrainToStores(map, this, pos, budget, tank);
        service.flowing = moved > 0;
        if (moved >= Math.Abs(demand) - 0.001f) StopFuel();
    }
}
