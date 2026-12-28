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
    void DrawList()
    {
        Choices((T("Live"),()=>Filter(0),page.filter==0),(T("Facilities"),()=>Filter(1),page.filter==1),
            (T("History"),()=>Filter(2),page.filter==2));
        void Filter(int index) { page.filter=index; page.scroll=Vector2.zero; }
        var service=AerospaceGroundService.Instance;
        if (service == null) return;
        var stands=Buildings<CompEngineStand>().ToList();
        var pads=MapCompCache.PadsOnMap(map);
        if (page.filter==1)
        {
            void Facility(Thing t,string info) => Row(Name(t),info,T("Open"),()=>Show(t));
            foreach (var c in Buildings<CompEngineTestConsole>()) Facility(c.parent,Power(c.PowerOn));
            foreach (var st in stands) Facility(st.parent,StandState(st));
            foreach (var c in Buildings<CompAssemblyCenter>()) Facility(c.parent,c.CompInspectStringExtra());
            foreach (var p in pads) Facility(p.parent,Summary(p));
            foreach (var tank in MapCompCache.StoresOnMap(map)) Facility(tank.parent,tank.CompInspectStringExtra());
            foreach (var c in MapCompCache.ConsolesOnMap(map)) Facility(c.parent,c.CompInspectStringExtra());
            return;
        }
        bool history=page.filter==2;
        int count=0;
        foreach (var st in stands.Where(st=>history ? st.LastOutcome!=EngineTestOutcome.None : st.HasProject))
        {
            Row(Name(st.parent), history ? EngineStandText.OutcomeLabel(st.LastOutcome) : StandState(st),T("Project"),()=>Show(st.parent));
            count++;
        }
        if (!history)
        {
            foreach (var p in pads)
            {
                var o=p.CurrentOrder;
                if (o==null) continue;
                Row(Name(p.parent),Title(o)+" · "+Stage(o),T("Project"),()=>Show(p.parent));
                count++;
            }
        }
        foreach (var flight in service.Launches.Reverse().Where(f=>f.mapId==map.uniqueID && f.settled==history))
        {
            var order=service.GetOrder(flight.orderId);
            Row((order==null ? T("Flight") : Title(order))+" · "+GenDate.ToStringTicksToPeriod(Math.Max(0,AerospaceGroundService.CurrentTick-(int)flight.launchedTick)),
                FlightStatus(flight),T("Open"),()=>OpenFlight(flight.launchId));
            count++;
        }
        if (count==0) Line(T(history ? "NoHistory" : "Empty"));
        if (!history)
        {
            foreach (var center in Buildings<CompAssemblyCenter>())
                Row(Name(center.parent),center.CompInspectStringExtra(),T("Design"),()=>Show(center.parent));
            foreach (var st in stands.Where(st=>!st.HasProject))
                Row(Name(st.parent),"",T("PlanTest"),()=>Show(st.parent));
        }
        Main(T("Research"),()=>ResearchDetailWindow.Open());
    }

    static string Title(GroundOrderRecord order) =>
        order.designId == FirstFlightPreset.ShuttleDesignId ? T("Shuttle") :
        order.designId == FirstFlightPreset.ReentryDesignId ? T("Reentry") :
        order.designId == FirstFlightPreset.DockingDesignId ? T("DockTest") :
        order.designId == FirstFlightPreset.DesignId ? T("Twin") :
        order.designId == FirstFlightPreset.SoundingDesignId ? T("Sounding") :
        order.designId.StartsWith("NF_Custom",StringComparison.Ordinal) ? T("Custom") : order.designName;

    void OpenFlight(int id) => Push(new Page{view=View.Flight,target=page.target,flight=id});
    public static string FlightStatus(LaunchRecord r)
    {
        if (!r.settled) return T("Flying");
        if (!r.orbitSuccess) return T(r.safeReturn ? "ReturnedNoData" : "Failed");
        return T("Recorded") + (r.dataGain > 0 ? $" · {T("Data")} +{r.dataGain:0.##}" : "");
    }
    void DrawFlight()
    {
        var service=AerospaceGroundService.Instance;
        var rec=service?.GetLaunch(page.flight);
        if (rec==null) { Line(T("NoHistory")); return; }
        var order=service!.GetOrder(rec.orderId);
        var pad=order==null ? null : service.PadOf(order);
        Row(order == null ? T("Flight") : Title(order), FlightStatus(rec),pad!=null ? T("Locate") : "",pad!=null ? ()=>Jump(pad.parent) : null);
        void Step(bool ok,string text) => Line((ok ? "✓  " : rec.settled ? "–  " : "…  ")+T(text),ok ? Accent : rec.settled ? Warn : Muted);
        Step(true,"Launched");
        if (rec.missionKind is FirstFlightPreset.MissionReentry or FirstFlightPreset.MissionShuttle)
        {
            var state = ReentryFlightService.Instance?.FindByLaunch(rec.launchId);
            Step(rec.orbitConfirmed || rec.orbitSuccess, "Orbit");
            if (state != null && !rec.settled)
                Line(T(state.phase switch { 0 => "Ascend", 1 => "Deorbit", 2 => "Return", _ => "Landing" }) +
                    $"   {state.lastAltitudeMeters / 1000:0.#} km");
            Step(rec.safeReturn || rec.orbitSuccess, "SafeReturn");
            Step(rec.orbitSuccess, "Recorded");
            if (rec.settled && !rec.orbitSuccess && !rec.safeReturn) Line(T("FlightFailed"),Warn);
        }
        else if (!rec.IsOrbital)
        {
            var f=SoundingFlightService.Instance?.FindByLaunch(rec.launchId);
            if (f!=null && !rec.settled)
            {
                Line(T(f.phase switch { 0 => "Ascend",1 => "Coast",2 => "Return",_ => "Landing" }));
                Line($"{T("Altitude")}   {f.lastAltitudeMeters/1000:0.#} km");
            }
            Step(f?.ceilingReached==true || rec.ceilingConfirmed || rec.orbitSuccess,"Ceiling");
            Step(rec.safeReturn || rec.orbitSuccess,"SafeReturn");
            Step(rec.orbitSuccess,"Recorded");
            if (rec.settled && !rec.orbitSuccess && !rec.safeReturn) Line(T("FlightFailed"),Warn);
        }
        else
        {
        Step(rec.orbitConfirmed || rec.orbitSuccess,"Orbit");
        Step(rec.cargoConfirmed || rec.orbitSuccess,"Onboard");
        Step(rec.orbitSuccess,"Recorded");
        if (rec.settled && !rec.orbitSuccess)
            Line(T(!rec.payloadTransferOk ? "CargoLost" : rec.cargoConfirmed ? "NoReward" :
                rec.orbitConfirmed ? "NoProof" : "OrbitLost"),Warn);
        }
        Details(()=>
        {
            Line($"{T("Fuel")}  {Fuel(rec.fuelKgAtLiftoff)}    ·    {T("Target")}  {rec.targetAltitudeMeters/1000:0.#} km");
            if (Prefs.DevMode && rec.failureReason.Length>0) Line(rec.failureReason);
        });
        if (rec.groupId>=0 && Current.Game?.GetComponent<SpaceGameComp>()?.GetGroupById(rec.groupId) is { IsActive: true })
            Main(T("ViewFlight"),()=>
            {
                var definition=DefDatabase<MainButtonDef>.GetNamedSilentFail("PF_View");
                if (definition?.TabWindow is not MainTabWindow_PFView view) { Reject(T("Gone")); return; }
                Close();
                Find.MainTabsRoot.SetCurrentTab(definition);
                view.FocusGroup(rec.groupId);
            });
        else if (!rec.settled) Line(T("NoFlight"),Muted);
        else Main(T("Research"),()=>ResearchDetailWindow.Open());
    }

    void DrawCenter(CompAssemblyCenter center)
    {
        var a=center.Assembler;
        if (a == null) return;
        bool empty=a.Design.parts.Count==0;
        bool canDock = AerospaceProgram.Instance?.IsResearchOpen(AerospaceConstants.ResearchSatellitePlatform)==true;
        string model = empty || FirstFlightPreset.MatchesFirstFlight(a.Design) ? "Twin"
            : FirstFlightPreset.MatchesShuttle(a.Design) ? "Shuttle"
            : FirstFlightPreset.MatchesReentry(a.Design) ? "Reentry"
            : FirstFlightPreset.MatchesDockingTester(a.Design) ? "DockTest" : "Custom";
        void Preset(string key, Func<RocketDesignSpec> build)
        {
            void Replace()
            {
                if (!Valid(center.parent) || !a.CanEditDesign) return;
                if (a.Design.parts.Count>0) page.backup=FirstFlightPreset.Clone(a.Design);
                FirstFlightPreset.ApplyInto(a.Design,build());
                page.selected=null;
            }
            if (empty) Replace();
            else Confirm(T("Swap")+"\n"+T(model)+"  →  "+T(key),Replace,true);
        }
        void SelectPreset()
        {
            var options=new List<FloatMenuOption>
            {
                new(T("Twin"),()=>Preset("Twin",FirstFlightPreset.BuildFirstFlight))
            };
            if (DefDatabase<ShipPartDef>.GetNamedSilentFail(FirstFlightPreset.PartReentryVehicle)!=null)
                options.Add(new FloatMenuOption(T("Reentry"),()=>Preset("Reentry",FirstFlightPreset.BuildReentry)));
            if (DefDatabase<ShipPartDef>.GetNamedSilentFail(FirstFlightPreset.PartShuttleVehicle)!=null)
                options.Add(new FloatMenuOption(T("Shuttle"),()=>Preset("Shuttle",FirstFlightPreset.BuildShuttle)));
            if (canDock && DefDatabase<ShipPartDef>.GetNamedSilentFail(FirstFlightPreset.PartDockingModule)!=null)
                options.Add(new FloatMenuOption(T("DockTest"),()=>Preset("DockTest",FirstFlightPreset.BuildDockingTester)));
            Find.WindowStack.Add(new FloatMenu(options));
        }
        void Edit() => Find.WindowStack.Add(new Window_RocketAssemblerC(a,T("PickPad"),()=>page.scroll=Vector2.zero));
        Row(T(model), T(model switch
        {
            "Shuttle" => "ShuttleGoal",
            "Reentry" => "ReentryGoal",
            "DockTest" => "DockGoal",
            _ => "Goal"
        }),T("Presets"),SelectPreset);
        if (page.backup is { } previous)
            Row(T("KeepPreset"),"",T("Restore"),()=>Confirm(T("RestoreDraft"),()=>
            {
                if (!Valid(center.parent) || !a.CanEditDesign || page.backup!=previous) return;
                page.backup=FirstFlightPreset.Clone(a.Design);
                FirstFlightPreset.ApplyInto(a.Design, previous);
                page.selected=null;
            },true));
        if (canDock)
            Row(T("Docking"),"",T("Open"),()=>Push(new Page{target=center.parent,view=View.Dock}));
        var preview = a;
        if (empty)
        {
            preview = new CompRocketAssembler();
            FirstFlightPreset.ApplyInto(preview.Design,FirstFlightPreset.BuildFirstFlight());
        }
        var issue = FlightDesignCheck.Issue(preview.Design,false);
        bool quoted=preview.TryQuoteAssemblyMaterials(out var materials,out var why);
        string cost=quoted ? string.Join("    ",materials.Select(x=>$"{x.thingDef.LabelCap} × {x.count}")) : "";
        Row(T(empty ? "Materials" : "Draft"),cost,T("Editor"),Edit);
        if (issue!=null) Line(T(issue),Warn);
        else if (!quoted) Line(why,Warn);
        if (empty)
        {
            Main(T("Use"),issue==null && quoted ? ()=>Preset("Twin",FirstFlightPreset.BuildFirstFlight) : null,
                issue!=null ? T(issue) : T("Twin"));
            return;
        }
        FuelChoice();
        Section(T("PickPad"));
        var pads=center.CandidatePads(out _);
        var chosen=pads.FirstOrDefault(p=>p.parent==page.selected);
        if (pads.Count==0) Line($"{T("NoPads")} · {center.Props.padSearchRadius:0} {T("Cells")}",Warn);
        foreach (var pad in pads)
        {
            bool free=pad.AvailableForOrder;
            bool selected=pad==chosen;
            var text=Range(center.parent,pad.parent)+" · "+Summary(pad);
            if (LaunchConsoleMissing(pad)) text+=" · "+T("LinkOff");
            if (FuelingBridge.StoresForPad(map,pad.parent.Position).Count==0) text+=" · "+T("NoTank");
            Row(Name(pad.parent),text,!free ? T("Project") : selected ? T("Locate") : T("Select"),()=>
            {
                if (!free) Show(pad.parent);
                else if (selected) Jump(pad.parent);
                else { page.selected=pad.parent; CameraJumper.TryJump(pad.parent); }
            },selected ? Accent : null);
        }
        static bool LaunchConsoleMissing(CompLaunchPad pad) => LaunchCoordinator.FindConsoleForPad(pad)==null;
        bool ready=chosen!=null && chosen.AvailableForOrder && quoted && issue==null;
        Main(T("Build"),ready ? ()=>
        {
            if (!Valid(chosen!.parent) || !center.CandidatePads(out _).Contains(chosen)) { Reject(T("Gone")); return; }
            bool standard=FirstFlightPreset.MatchesFirstFlight(a.Design);
            var service=AerospaceGroundService.Require();
            var order=service.PlaceOrder(map,chosen,center.parent.thingIDNumber,a.Design,
                standard ? FirstFlightPreset.DesignId : "NF_Custom_"+center.parent.thingIDNumber+"_"+AerospaceGroundService.CurrentTick,
                standard ? FirstFlightPreset.DesignName : T("Custom"),FirstFlightPreset.MissionOrbital,out string reason);
            if (order==null) Reject(reason);
            else { order.autoFuel=!page.manualFuel; page.selected=null; Show(chosen.parent); }
        } : null,ready ? Name(chosen!.parent) : T(issue ?? (!quoted ? "Review" : pads.Count==0 ? "NoPads" : "PickPad")));
    }
}
