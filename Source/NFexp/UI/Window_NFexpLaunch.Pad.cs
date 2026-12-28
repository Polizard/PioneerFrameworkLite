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
    public static bool SoundingAvailable => SoundingFlightService.Instance != null &&
        DefDatabase<ShipPartDef>.GetNamedSilentFail(FirstFlightPreset.PartSoundingVehicle) != null;

    void DrawConsole(CompLaunchConsole c)
    {
        var current=c.LinkedPad;
        var candidates=c.NearbyPads();
        bool locked=current?.CurrentOrder?.phase==GroundOrderPhase.Countdown;
        Row(Power(c.Powered),current==null ? T(c.LinkedPadThingId>=0 ? "LinkLost" : "Unlinked") : Name(current.parent)+" · "+Stage(current.CurrentOrder),
            T("Locate"),()=>Jump(c.parent));
        if (current!=null) Main(T("Project"),()=>Show(current.parent),Name(current.parent));
        if (locked) return;
        if (current==null && c.LinkedPadThingId>=0)
            Row(T("NotInRange"), "", T("Unbind"), ()=>c.SetLinkedPad(-1), Warn);
        Section(T("Bind")+"   ·   "+c.Props.linkRadius+" "+T("Cells"));
        if (candidates.Count==0) Line(T("NoPads"),Warn);
        foreach (var pad in candidates)
        {
            bool selected=pad==current;
            var linked=LaunchCoordinator.FindConsoleForPad(pad);
            bool taken=linked!=null && linked!=c;
            var info=Range(c.parent,pad.parent)+" · "+Summary(pad);
            if (selected)
            {
                Row(Name(pad.parent),info,T("Unbind"),()=>
                {
                    if (c.LinkedPad==pad && pad.CurrentOrder?.phase!=GroundOrderPhase.Countdown) c.SetLinkedPad(-1);
                },Accent);
                continue;
            }
            if (taken && linked!=null)
            {
                Row(Name(pad.parent),info+" · "+Name(linked.parent),T("Open"),()=>Show(linked.parent));
                continue;
            }
            bool can=pad.CurrentOrder?.phase!=GroundOrderPhase.Countdown;
            void Bind()
            {
                if (!Valid(pad.parent) || c.LinkedPad!=current || !c.NearbyPads().Contains(pad)
                    || current?.CurrentOrder?.phase==GroundOrderPhase.Countdown || pad.CurrentOrder?.phase==GroundOrderPhase.Countdown
                    || LaunchCoordinator.FindConsoleForPad(pad)!=null) { Reject(T("Changed")); return; }
                c.SetLinkedPad(pad.parent.thingIDNumber);
            }
            Row(Name(pad.parent),info,can ? T("Bind") : T("Occupied"),can ? ()=>
            {
                if (current==null) Bind();
                else Confirm(Name(current.parent)+"  →  "+Name(pad.parent),Bind);
            } : null);
        }
    }

    void DrawTank(CompPropellantStore tank)
    {
        Row(tank.CompInspectStringExtra(),Units(tank.StoredKg),T("Locate"),()=>Jump(tank.parent));
        Progress(tank.StoredKg/tank.CapacityKg);
        float radius=tank.Props.serviceRadius;
        int available=map.listerThings.ThingsOfDef(ThingDefOf.Chemfuel)
            .Where(t=>t.Spawned && tank.InRange(t.Position) && !t.IsForbidden(Faction.OfPlayer)).Sum(t=>t.stackCount);
        Line($"{T("Pickup")}   {radius:0} {T("Cells")}   ·   {ThingDefOf.Chemfuel.LabelCap} × {available}");
        Section(T("SupplyTo"));
        foreach (var pad in MapCompCache.PadsOnMap(map).Where(p=>!p.IsSimple && tank.InRange(p.parent.Position)))
            Row(Name(pad.parent),Stage(pad.CurrentOrder)+" · "+T(pad.CurrentOrder is { CanTransfer:true, autoFuel:true } ? "PumpOn" : "PumpOff"),T("Project"),()=>Show(pad.parent));
        Main(T(tank.intakeEnabled ? "StopIn" : "StartIn"),
            ()=>tank.intakeEnabled=!tank.intakeEnabled,T("PickupNote"));
    }

    void DrawPad(CompLaunchPad pad)
    {
        var service=AerospaceGroundService.Instance;
        var a=pad.Assembler;
        if (service==null || a==null) return;
        var order=pad.CurrentOrder;
        var prev=page.order>=0 ? service.GetOrder(page.order) : null;
        if (prev!=null && prev.phase==GroundOrderPhase.Launched)
        {
            page.flight=prev.launchId;
            page.view=View.Flight;
            page.scroll=Vector2.zero;
            DrawFlight();
            return;
        }
        if (order!=null) page.order=order.orderId;
        var console=pad.IsSimple ? null : LaunchCoordinator.FindConsoleForPad(pad);
        var recent=AerospaceGroundService.LastFlight(service.Orders,map.uniqueID,pad.parent.thingIDNumber);
        void History()
        {
            if (recent>=0 && service.GetLaunch(recent) is { } record)
                Row(T("Recent"),FlightStatus(record),T("Flight"),()=>OpenFlight(recent));
        }
        if (order==null)
        {
            Row(Summary(pad),"",T("Locate"),()=>Jump(pad.parent));
            if (pad.Manifest?.Status == PayloadManifestStatus.InFlight)
            {
                Line(T("AwaitFlight"), Warn);
                History();
                return;
            }
            if (pad.IsSimple)
            {
                if (!SoundingAvailable)
                {
                    Line(T("NoSounding"),Warn);
                    History();
                    return;
                }
                Section(T("Sounding"));
                Line(T("ReturnGoal"));
                var plan=FirstFlightPreset.BuildSounding();
                if (FlightDesignCheck.Issue(plan,true) is { } issue)
                {
                    Line(T(issue),Warn);
                    History();
                    return;
                }
                var part=DefDatabase<ShipPartDef>.GetNamedSilentFail(FirstFlightPreset.PartSoundingVehicle);
                if (part?.assemblyCost!=null)
                    Line(string.Join("    ",part.assemblyCost.Select(c=>$"{c.thingDef.LabelCap} × {c.count}")));
                FuelChoice();
                Main(T("Build"),()=>
                {
                    if (pad.CurrentOrder!=null || !Valid(pad.parent) || !SoundingAvailable) return;
                    var made=service.PlaceOrder(map,pad,-1,plan,FirstFlightPreset.SoundingDesignId,FirstFlightPreset.SoundingDesignName,FirstFlightPreset.MissionSounding,out var reason);
                    if (made==null) Reject(reason);
                    else { made.autoFuel=!page.manualFuel; page.order=made.orderId; }
                },T("Sounding"));
            }
            else
            {
                var centers=Buildings<CompAssemblyCenter>().Where(c=>c.CandidatePads(out _).Contains(pad)).ToList();
                if (centers.Count==0)
                    Row(T("NeedCenter"),"",T("Research"),()=>ResearchDetailWindow.Focus(AerospaceConstants.ResearchOrbitalLaunch),Warn);
                foreach (var c in centers)
                    Row(Name(c.parent),Range(pad.parent,c.parent),T("Design"),()=>{Show(c.parent);page.selected=pad.parent;});
            }
            History();
            return;
        }
        Row(Title(order),Stage(order),T("Locate"),()=>Jump(a.ConstructionSite ?? pad.parent),Accent);
        if (order.phase is GroundOrderPhase.Ordered or GroundOrderPhase.Building)
        {
            Progress(a.Progress01);
            Section($"{T("Building")}   {a.Progress01:P0}");
            foreach (var row in a.MaterialRows())
                Line($"{row.Label}     {row.Delivered} / {row.Required}",row.Missing>0 ? Warn : Accent);
            if (!a.UsesNativeConstruction)
                Row(T(a.IsBuildPaused ? "Paused" : "Building"),"",T(a.IsBuildPaused ? "Resume" : "Pause"),
                    ()=>{ if (a.IsBuildPaused) a.ResumeBuild(); else a.PauseBuild(); });
            Row(T("CancelBuild"),"",T("Cancel"),()=>Confirm(
                T("RefundBuild"),()=>
                {
                    if (pad.CurrentOrder!=order || order.phase is not (GroundOrderPhase.Building or GroundOrderPhase.Ordered)) return;
                    if (!service.CancelOrder(order.orderId,out var why)) Reject(why);
                },true),Warn);
            History();
            return;
        }
        if (order.phase==GroundOrderPhase.Countdown)
        {
            var person=MapCompCache.FindThingById(map,order.operatorPawnId) as Pawn;
            if (order.waitingForOperatorTicks>0 || order.countdownTicksTotal==order.countdownTicksLeft)
                Line(T("Waiting"),Warn);
            else
            {
                Section($"{T("Countdown")}   {order.countdownTicksLeft/60f:0.0} s");
                Progress(1f-order.countdownTicksLeft/(float)Math.Max(1,order.countdownTicksTotal));
            }
            if (person!=null) Row(person.LabelShort,"",T("Locate"),()=>Jump(person));
            Main(T("Abort"),()=>LaunchCoordinator.CancelCountdown(order.orderId,T("Cancelled")),
                T("Keep"));
            return;
        }
        if (!order.CanTransfer) return;
        var check=LaunchCoordinator.Validate(service,order,true,false);
        if (!pad.IsSimple)
        {
            if (console==null)
            {
                var free=MapCompCache.ConsolesOnMap(map).Where(c=>c.NearbyPads().Contains(pad)).ToList();
                if (free.Count==0) Line(T("NeedControl"),Warn);
                foreach (var c in free) Row(Name(c.parent),Range(c.parent,pad.parent),T("Bind"),()=>Show(c.parent),Warn);
            }
            else Row(Name(console.parent),Power(console.Powered),T("Open"),()=>Show(console.parent));
        }
        DrawPayload(pad,order);
        DrawFuel(service,pad,order);
        foreach (string problem in check.issues
            .Where(i=>i.code is not ("no-payload" or "no-console" or "empty-tank" or "no-operator" or "operator-gone"))
            .Select(Problem).Distinct())
            Line(problem,Warn);
        if (check.stationCell.IsValid)
        {
            void PickOperator()
            {
                void Assign(Pawn? who)
                {
                    if (!order.CanTransfer || pad.CurrentOrder!=order || (who!=null &&
                        !LaunchCoordinator.CanAssign(who,map,check.stationCell,order.orderId))) { Reject(T("Changed")); return; }
                    order.assignedPawnId=who?.thingIDNumber ?? -1;
                }
                var options=new List<FloatMenuOption>{new(T("FreeChoice"),()=>Assign(null))};
                foreach (var pawn in map.mapPawns.FreeColonistsSpawned)
                    if (LaunchCoordinator.CanAssign(pawn,map,check.stationCell,order.orderId))
                        options.Add(new FloatMenuOption(pawn.LabelShort,()=>Assign(pawn)));
                Find.WindowStack.Add(new FloatMenu(options));
            }
            string choice = order.assignedPawnId<0 ? T("FreeChoice") : T("Operator");
            Row(choice,check.operatorPawn?.LabelShort ?? T(order.assignedPawnId>=0 ? "UnavailableCrew" : "Crew"),
                T("Change"),PickOperator,check.operatorPawn==null ? Warn : null);
        }
        Details(()=>
        {
            Line($"TWR  {check.twr:0.00}     ·     {T("Mass")}  {check.dryMassKg/1000:0.##} t     ·     {T("Cargo")}  {check.payloadMassKg:0.#} kg");
            var fuel=FuelingBridge.FuelSummaryOf(order);
            if (fuel!=null) foreach (var tank in fuel.tanks) Line($"{Fuel(tank.actualKg)} / {Fuel(tank.capacityKg)}");
            if (check.idealDeltaV>0) Line($"Δv   {check.idealDeltaV:0} m/s");
            if (Prefs.DevMode && !check.ok) Line(check.Summary);
        });
        History();
        var op=check.operatorPawn;
        bool partial=!pad.IsSimple && check.capacityKg>0 && check.fuelKg<check.capacityKg;
        string fuelNote=partial ? T("Partial") : T("Go");
        Main(T("Launch"),check.ok ? ()=>
        {
            string cargo=pad.Manifest?.Count>0 ? string.Join(" · ", pad.Manifest.Items.Select(t=>t.LabelCap.ToString())) : T("NoCargo");
            string goal=T(order.missionKind switch
            {
                FirstFlightPreset.MissionSounding => "ReturnGoal",
                FirstFlightPreset.MissionReentry => "ReentryGoal",
                FirstFlightPreset.MissionShuttle => "ShuttleGoal",
                _ => "Goal"
            });
            string plan=Name(pad.parent)+"  ·  "+Title(order)+"\n"+goal+"\n"+cargo+"\n"+
                (op?.LabelShort ?? "")+"   ·   "+Fuel(check.fuelKg)+" / "+Fuel(check.capacityKg)+
                (partial ? "\n"+T("Partial") : "")+"\n\n"+T("Confirm");
            Confirm(plan,()=>
            {
                if (pad.CurrentOrder!=order || !order.CanTransfer) return;
                var latest=LaunchCoordinator.Validate(service,order,true,false);
                if (!latest.ok || latest.payloadMassKg!=check.payloadMassKg || op!=latest.operatorPawn || latest.consoleThingId!=check.consoleThingId || latest.fuelKg!=check.fuelKg)
                { Reject(T("Changed")); return; }
                if (!LaunchCoordinator.TryBeginCountdown(order.orderId,out var why)) Reject(why);
                else page.scroll=Vector2.zero;
            });
        } : null,check.ok ? fuelNote : Problem(check.issues.FirstOrDefault()));
    }

    static string Problem(LaunchCheckIssue? issue) => T(issue?.code switch
    {
        "no-payload" or "payload-mismatch" => "NeedCargo",
        "no-console" => "LinkOff",
        "no-station" => "MissingStation",
        "console-changed" => "LinkLost",
        "empty-tank" or "sounding-dv" => "MoreFuel",
        "low-twr" or "no-thrust" => "Thrust",
        "no-operator" => "Crew",
        "operator-gone" => "UnavailableCrew",
        "console-power" => "OffConsole",
        "pad-power" => "OffPad",
        "research-locked" => "ResearchLocked",
        "sounding-atmosphere" => "NoAir",
        "sounding-design" => "SoundingOnly",
        "no-tanks" or "no-fuel" => "NoTanks",
        "no-craft" or "craft-state" or "no-rocket" or "not-complete" => "NeedCraft",
        _ => "Review"
    });
}
