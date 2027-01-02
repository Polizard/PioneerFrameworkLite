using System;
using System.Linq;
using System.Collections.Generic;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Research;
using NFexp.Testing;
using NFexp.Payload;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;
using static NFexp.UI.FlightDesk;

namespace NFexp.UI;

public sealed partial class Window_NFexpLaunch
{
    static readonly float[] FuelAmounts = { 100f, 1000f, 5000f, 20000f };

    void FuelChoice()
    {
        Choices((T("AutoAfterBuild"),()=>page.manualFuel=false,!page.manualFuel),
            (T("ManualAfterBuild"),()=>page.manualFuel=true,page.manualFuel));
    }

    void DrawPayload(CompLaunchPad pad, GroundOrderRecord order)
    {
        if (order.intent == GroundOrderIntent.TransportCraft)
        {
            DrawBoundCore(pad, order);
            return;
        }
        var manifest = pad.Manifest;
        var task = FlightTask.For(order.missionKind);
        if (manifest == null || task == null) return;
        var cargo = manifest.Items;
        var required = task.RequiredPayload;
        bool missing = required != null && !manifest.HasDef(required);
        int free = manifest.Props.maxItems - manifest.Count;
        int version = order.service.cargoVersion;
        var center = CompPayloadManifest.PadSearchCenter(pad.parent);
        const float radius = PayloadSearchRules.DefaultPadSearchRadius;
        bool StillCurrent() => Valid(pad.parent) && pad.CurrentOrder == order &&
            order.CanTransfer && order.service.cargoVersion == version;
        if (order.CargoRequested)
        {
            bool remove = order.service.unloading;
            var requested = remove ? cargo.FirstOrDefault(t => order.service.unloadThingId < 0 ||
                t.thingIDNumber == order.service.unloadThingId) : order.service.cargo;
            var crew = GroundCrew.Worker(pad.parent);
            bool assigned = crew?.Task is GroundTask.Install or GroundTask.Unload;
            bool moved = !remove && (requested?.Spawned != true || requested.Map != map ||
                requested.IsForbidden(Faction.OfPlayer) || (requested.Position-center).LengthHorizontal > radius+0.001f);
            string status = !pad.Powered ? T("OffPad") : assigned ? crew!.pawn.LabelShort :
                T(moved ? "CargoMoved" : "WaitHauler");
            Row(T(remove ? "CrewUnload" : "CrewInstall")+" · "+(requested?.LabelCap.ToString() ?? T("Cargo")),
                status, T("Cancel"), () => { if (StillCurrent()) order.StopCargo(); });
            if (assigned && crew!.Working) Progress(crew.Progress);
            return;
        }

        if (manifest.Props.maxItems > 1)
            Section($"{T("Cargo")}   {cargo.Count} / {manifest.Props.maxItems}");
        foreach (var loaded in cargo)
            Row(loaded.LabelCap,T("Loaded")+" · "+T("UnloadAt"),T("Unload"),() =>
            {
                if (!StillCurrent() || !order.RequestUnload(pad,loaded)) Reject(T("Changed"));
            },Accent);
        if (!task.CanServe(manifest))
        {
            Line(T("NoCompatibleCargo"),Warn);
            return;
        }
        if (free <= 0 || manifest.Status is not (PayloadManifestStatus.Empty or PayloadManifestStatus.Loaded)) return;

        var defs = manifest.AllowedDefNames.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal)
            .Where(n => task.Accepts(n,free,!missing))
            .Select(n => DefDatabase<ThingDef>.GetNamedSilentFail(n)).OfType<ThingDef>().ToList();

        var items = defs.SelectMany(d => map.listerThings.ThingsOfDef(d))
            .Where(t => t.Spawned && t.stackCount == 1 && manifest.CanInstall(t,out _))
            .OrderBy(t => t.IsForbidden(Faction.OfPlayer))
            .ThenBy(t => (t.Position-center).LengthHorizontalSquared).ThenBy(t => t.thingIDNumber).ToList();
        float DistanceTo(Thing t) => (t.Position-center).LengthHorizontal;
        bool InRange(Thing t) => !t.IsForbidden(Faction.OfPlayer) && DistanceTo(t) <= radius+0.001f;
        string DistanceText(Thing t) => $"{Math.Ceiling(DistanceTo(t)):0} / {radius:0} {T("Cells")}";
        void Install(Thing t)
        {
            if (!StillCurrent() || !order.RequestCargo(pad,t)) Reject(T("Changed"));
            else page.selectingCargo = false;
        }

        var choices = items.Where(InRange).OrderByDescending(t=>missing && t.def.defName == required).ToList();
        var first = missing ? items.FirstOrDefault(t => t.def.defName == required) : items.FirstOrDefault();
        if (missing && first == null)
            DrawCargoSource(defs.First(d => d.defName == required));
        else if (first != null && !InRange(first))
            Row(first.LabelCap, T(first.IsForbidden(Faction.OfPlayer) ? "Forbidden" : "MoveCloser")+" · "+DistanceText(first),
                T("Locate"),()=>Jump(first),Warn);
        if (choices.Count == 0)
        {
            if (!missing && cargo.Count == 0 && first == null)
                Row(T("Cargo"),T("OptionalCargo"));
            return;
        }
        void Offer(Thing t, bool duplicate)
        {
            var detail = $"{t.GetStatValue(StatDefOf.Mass):0.#} kg  ·  {DistanceText(t)}";
            if (duplicate) detail += $"  ({t.Position.x}, {t.Position.z})";
            if (missing && t.def.defName == required) detail = T("Required")+" · "+detail;
            else if (task.RequiredPayload == null && choices.Count == 1) detail = T("OptionalCargo")+" · "+detail;
            Row(t.LabelCap,detail,T("Load"),()=>Install(t),secondary:T("Locate"),onSecondary:()=>Jump(t));
        }
        if (choices.Count == 1)
        {
            Offer(choices[0],false);
            return;
        }
        string title = T("Cargo");
        string requirement = missing ? F("RequiresItem",PayloadLabel(required!)) :
            cargo.Count == 0 ? T("OptionalCargo") : T("AdditionalCargo");
        Row(title,requirement,T(page.selectingCargo ? "Hide" : "PickCargo"),
            ()=>page.selectingCargo=!page.selectingCargo);
        if (page.selectingCargo)
        {
            var counts = choices.GroupBy(t=>t.def).ToDictionary(g=>g.Key,g=>g.Count());
            foreach (var t in choices) Offer(t,counts[t.def]>1);
        }
    }

    // 只在必需品缺货时查配方。工作台由配方声明和建筑提供的配方共同决定。
    void DrawCargoSource(ThingDef item)
    {
        var recipes = DefDatabase<RecipeDef>.AllDefsListForReading
            .Where(r => r.products?.Any(p => p.thingDef == item) == true).ToList();
        var available = recipes.Where(r => r.AvailableNow).ToList();
        string need = F("RequiresItem",item.LabelCap.ToString());
        if (available.Count == 0)
        {
            var research = recipes.SelectMany(r => new[] { r.researchPrerequisite }
                .Concat(r.researchPrerequisites ?? Enumerable.Empty<ResearchProjectDef>())).FirstOrDefault(p => p != null && !p.IsFinished);
            if (research != null)
                Row(need,research.LabelCap,T("Research"),()=>ResearchDetailWindow.FocusProject(research),Warn);
            else Line(need,Warn);
            return;
        }
        var stations = available.SelectMany(r => r.AllRecipeUsers).Distinct().ToList();
        var table = map.listerBuildings.allBuildingsColonist.FirstOrDefault(t => stations.Contains(t.def) && !t.IsForbidden(Faction.OfPlayer));
        var workstation = table?.def ?? stations.FirstOrDefault();
        Row(need,workstation == null ? "" : F("CraftAt",workstation.LabelCap.ToString()),
            table != null ? T("Locate") : "",table != null ? ()=>Jump(table) : null,Warn);
    }

    void DrawFuel(AerospaceGroundService service,CompLaunchPad pad,GroundOrderRecord order)
    {
        var kg=FuelingBridge.FuelKgOf(order);
        var capacity=FuelingBridge.CapacityKgOf(order);
        var stores=pad.IsSimple ? new List<CompPropellantStore>() : FuelingBridge.StoresForPad(map,pad.parent.Position);
        float stock=FuelingBridge.TotalStoreKg(stores);
        float free=stores.Sum(t=>t.FreeKg);
        if (pad.IsSimple)
        {
            FuelingBridge.CountNearbyChemfuel(map,pad.parent.Position,FuelingBridge.SimpleFuelRadius,out var units,out _);
            stock=(float)NfFuelingCore.UnitsToKg(units);
            free=kg;
        }
        bool busy=order.FuelRequested;
        var crew=GroundCrew.Worker(pad.parent);
        bool assigned=crew?.Task is GroundTask.Connect or GroundTask.FillPad or GroundTask.DrainPad;
        float goal=order.autoFuel ? capacity : order.service.targetKg;
        string state=order.service.Reeling ? T("Reel") : !busy ? T("PumpOff") : !pad.Powered ? T("OffPad") :
            assigned ? crew!.pawn.LabelShort+" · "+T(crew.Task==GroundTask.Connect ? "LayHose" :
                order.service.draining ? "Draining" : "HaulingFuel") :
            order.service.flowing ? T(order.service.draining ? "Draining" : "Pumping") :
            !pad.IsSimple && stores.Count==0 ? T("NoTank") :
            order.service.draining && free<=0 ? T("NoSpace") :
            !order.service.draining && stock<=0 ? T("WaitFuel") :
            pad.IsSimple ? T("WaitHauler") : T("WaitHose");
        if (busy) state+="   →   "+Fuel(goal);
        int version=order.service.fuelVersion;
        Row($"{T("Fuel")}    {Fuel(kg)} / {Fuel(capacity)}",state,
            busy ? T("StopPump") : "",busy ? ()=>
            {
                if (pad.CurrentOrder==order && order.CanTransfer && version==order.service.fuelVersion) order.StopFuel();
            } : null);
        if (capacity>0) Progress(kg/capacity);
        float need=capacity-kg-stock;
        string source=pad.IsSimple ? $"{T("FuelRoute")} · {FuelingBridge.SimpleFuelRadius:0} {T("Cells")}" : T("Storage")+" · "+T("HoseRoute");
        Line($"{source}   {Units(stock)}"+(need>0.01f ? $"    ·    {T("Short")}  {Units(need)}" : ""));
        if (!pad.IsSimple && stores.Count==0) Line(T("NoTank"),Warn);
        foreach(var store in stores)
            Row(Name(store.parent),store.CompInspectStringExtra(),T("Supply"),()=>Show(store.parent));
        if (capacity<=0 || busy) return;
        void Move(float amount,bool drain)
        {
            if (!Valid(pad.parent) || pad.CurrentOrder!=order || !order.CanTransfer || order.FuelRequested ||
                order.service.fuelVersion!=version || FuelingBridge.FuelKgOf(order)!=kg ||
                !order.RequestFuel(kg,capacity,amount,drain,pad.IsSimple)) Reject(T("Changed"));
        }
        float limit=pad.IsSimple ? GroundCrew.UnitKg : 0.001f;
        float fill=capacity-kg;
        float back=Math.Min(free,kg);
        if (pad.IsSimple)
        {
            fill=GroundCrew.Units(fill)*GroundCrew.UnitKg;
            back=GroundCrew.Units(back)*GroundCrew.UnitKg;
        }
        void ChooseAmount(bool drain)
        {
            float max=drain ? back : fill;
            var options=new List<FloatMenuOption>();
            foreach (var n in FuelAmounts.Where(n=>n<max))
                options.Add(new FloatMenuOption(Fuel(n)+"  ·  "+Units(n),()=>Move(n,drain)));
            options.Add(new FloatMenuOption(T(drain ? "All" : "MaxFill")+"  "+Fuel(max),()=>Move(max,drain)));
            Find.WindowStack.Add(new FloatMenu(options));
        }
        Choices((T("Fill"),fill>=limit ? ()=>Move(fill,false) : null,false),
            (T("SetAmount"),fill>=limit ? ()=>ChooseAmount(false) : null,false),
            (T("Drain"),back>=limit ? ()=>ChooseAmount(true) : null,false));
    }
}
