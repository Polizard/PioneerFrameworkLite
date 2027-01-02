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

    static string Title(GroundOrderRecord order)
    {
        var preset = FlightPreset.Entries.FirstOrDefault(p => p.Id == order.designId);
        if (preset != null) return preset.Label;
        if (order.designId == FirstFlightPreset.SoundingDesignId) return T("Sounding");
        return string.IsNullOrWhiteSpace(order.designName) || order.designId.StartsWith("NF_Custom",StringComparison.Ordinal)
            ? T("Custom") : order.designName;
    }

    void OpenFlight(int id) => Push(new Page{view=View.Flight,target=page.target,flight=id});
    public static string FlightStatus(LaunchRecord r)
    {
        if (r.missionKind == StationPreset.MissionTransportCore)
        {
            if (!r.settled) return T(r.coreSeparated ? "TransportSeparated" : r.orbitConfirmed ? "TransportOrbit" : "Flying");
            return T(r.orbitSuccess ? "TransportSucceeded" : "Failed");
        }
        if (!r.settled) return T(r.safeReturn ? r.payloadThingIds.Count > 0 ? "Recover" : "Landing" : "Flying");
        if (r.missedHome) return T("MissedHome");
        if (!r.orbitSuccess) return T(r.safeReturn ? "ReturnedNoData" : "Failed");
        return T(r.safeReturn ? "SafeReturn" : r.orbitConfirmed ? "Orbit" : "Done") + (r.dataGain > 0 ? $" · {T("Data")} +{r.dataGain:0.##}" : "");
    }
    void DrawFlight()
    {
        var service=AerospaceGroundService.Instance;
        var rec=service?.GetLaunch(page.flight);
        if (rec==null) { Line(T("NoHistory")); return; }
        var order=service!.GetOrder(rec.orderId);
        var pad=order==null ? null : service.PadOf(order);
        Action? locate = null;
        if (RemoteContact(rec) is { } contact) locate = () => { Close(); CameraJumper.TryJump(contact); };
        else if (!rec.missedHome && pad != null) locate = () => Jump(pad.parent);
        Row(order == null ? T("Flight") : Title(order), FlightStatus(rec), locate != null ? T("Locate") : "", locate);
        string StateOfItem(int i) => rec.PayloadRecovered(i) ? "RecoveredItem" :
            rec.cargoConfirmed && rec.IsOrbital ? "InOrbitItem" : "FlightCargo";
        foreach (var group in Enumerable.Range(0,rec.payloadDefNames.Count).GroupBy(StateOfItem))
            Line(F(group.Key,string.Join(" · ",group.Select(i=>PayloadLabel(rec.payloadDefNames[i])))));
        if (rec.payloadDefNames.Count == 0 && rec.payloadThingIds.Count == 0 && rec.payloadTransferOk &&
            FlightTask.For(rec.missionKind) is { RequiredPayload:null })
            Line(T("NoCargo"));
        if (!rec.settled && rec.safeReturn && pad?.Manifest?.Recovering==true)
        {
            var worker=GroundCrew.Worker(pad.parent);
            Line(!pad.Manifest.ReadyForRecovery ? T("Landing") : worker?.pawn.LabelShort ?? T("WaitHauler"));
            if (worker?.Working==true) Progress(worker.Progress);
        }
        void Step(bool ok,string text) => Line((ok ? "✓  " : rec.settled ? "–  " : "…  ")+T(text),ok ? Accent : rec.settled ? Warn : Muted);
        Step(true,"Launched");
        if (rec.missionKind is FirstFlightPreset.MissionReentry or FirstFlightPreset.MissionShuttle)
        {
            var state = ReentryFlightService.Instance?.FindByLaunch(rec.launchId);
            Step(rec.orbitConfirmed || rec.orbitSuccess, "Orbit");
            if (state != null && !rec.settled && !rec.safeReturn)
                Line(T(state.phase switch { 0 when state.orbitAchieved => "WaitReturn", 0 => "Ascend", 1 => "Deorbit", 2 => "Return", _ => "Landing" }) +
                    $"   {state.lastAltitudeMeters / 1000:0.#} km");
            Step(rec.safeReturn || rec.orbitSuccess, "SafeReturn");
            if (rec.settled && !rec.orbitSuccess && !rec.safeReturn && !rec.missedHome) Line(T(rec.LandedTooFast ? "LandingTooFast" : "FlightFailed"),Warn);
        }
        else if (rec.missionKind == FirstFlightPreset.MissionSounding)
        {
            var f=SoundingFlightService.Instance?.FindByLaunch(rec.launchId);
            if (f!=null && !rec.settled && !rec.safeReturn)
            {
                Line(T(f.phase switch { 0 => "Ascend",1 => "Coast",2 => "Return",_ => "Landing" }));
                Line($"{T("Altitude")}   {f.lastAltitudeMeters/1000:0.#} km");
            }
            Step(f?.ceilingReached==true || rec.ceilingConfirmed || rec.orbitSuccess,"Ceiling");
            Step(rec.safeReturn || rec.orbitSuccess,"SafeReturn");
            if (rec.settled && !rec.orbitSuccess && !rec.safeReturn && !rec.missedHome) Line(T(rec.LandedTooFast ? "LandingTooFast" : "FlightFailed"),Warn);
        }
        else if (rec.IsOrbital)
        {
            Step(rec.orbitConfirmed || rec.orbitSuccess,"Orbit");
            if (!rec.cargoConfirmed) Step(false,"Onboard");
            if (rec.settled && !rec.orbitSuccess)
                Line(T(!rec.payloadTransferOk ? "CargoLost" : rec.cargoConfirmed ? "NoReward" :
                    rec.orbitConfirmed ? "NoProof" : "OrbitLost"),Warn);
        }
        else if (rec.missionKind == StationPreset.MissionTransportCore)
        {
            Step(rec.orbitConfirmed || rec.orbitSuccess, "Orbit");
            Step(rec.coreSeparated, "TransportSeparated");
            if (rec.deployStatus is "failed" or "separation-failed") Line(rec.deployReason, Warn);
            if (rec.settled && !rec.orbitSuccess) Line(T("FlightFailed"), Warn);
            else if (rec.settled) Line(T("TransportSucceeded"), Accent);
        }
        if (rec.settled && rec.orbitSuccess && AerospaceProgram.Instance is { } program)
        {
            var records = program.AllFormalReceipts.Where(r => r.recordCreated && !r.debug &&
                r.sourceInstanceId == "launch:"+rec.launchId)
                .Select(r => DefDatabase<Content.AerospaceActivityDef>.GetNamedSilentFail(r.activityDefName)?.label)
                .Where(label => !string.IsNullOrWhiteSpace(label)).Distinct().ToList();
            if (records.Count > 0) Line(F("NewRecords", string.Join(" · ",records)),Accent);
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
        if (rec.missionKind == StationPreset.MissionTransportCore && !rec.coreSeparated)
        {
            CraftMountRecord? mount = rec.mountId >= 0 ? CraftMountService.Instance?.Get(rec.mountId) : null;
            if (mount != null && mount.state == CraftMountState.InFlight && rec.orbitConfirmed && !rec.settled)
            {
                Row(T("SeparateCore"), T(rec.orbitConfirmed ? "TransportOrbit" : "TransportInFlight"), T("SeparateCore"), () =>
                {
                    if (!LaunchCoordinator.TrySeparateTransportCore(rec.orderId, out string why)) RejectReason("Changed", why);
                    else page.scroll = Vector2.zero;
                });
            }
        }
        if (rec.missionKind == StationPreset.MissionTransportCore && rec.coreSeparated)
        {
            CraftRecord? coreCraft = rec.payloadCraftId >= 0 ? CraftRegistry.Instance?.Get(rec.payloadCraftId) : null;
            if (coreCraft != null && coreCraft.mapId < 0)
            {
                Row(T("DeployStation"), rec.deployStatus == "failed" ? rec.deployReason : T("TransportSeparated"), T("DeployStation"), () =>
                {
                    ModuleDeploymentResult deployed = StationDeploymentService.DeployForRecord(service, rec,
                        order?.deployMapWidth ?? 60, order?.deployMapHeight ?? 60, order?.deployName ?? "", false);
                    if (!deployed.success) Reject(T("DeployFailed"));
                    else page.scroll = Vector2.zero;
                });
            }
            else if (coreCraft != null && coreCraft.mapId >= 0)
            {
                Row(T("EnterStation"), T("Deployed") + " · " + coreCraft.name, T("EnterStation"), () =>
                {
                    SpaceEntity? station = Current.Game?.GetComponent<SpaceGameComp>()?.GetEntityById(coreCraft.entityId);
                    if (station == null || !SpaceMapGenerator.EnterStation(station)) Reject(T("Gone"));
                });
            }
        }
    }

    bool ResearchReady(RocketDesignSpec design)
    {
        var program = AerospaceProgram.Instance;
        if (program == null) { Line(T("ProgramUnavailable"),Warn); return false; }
        string name = AerospaceGroundService.RequiredResearch(design);
        if (program.IsResearchOpen(name)) return true;
        var project = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(name);
        if (project == null) Line(T("MissingNode"),Warn);
        else Row(project.LabelCap,T("ResearchLocked"),T("Research"),()=>ResearchDetailWindow.FocusProject(project),Warn);
        return false;
    }

    void DrawCenter(CompAssemblyCenter center)
    {
        var a=center.Assembler;
        if (a == null) return;
        Choices((T("LaunchTask"),()=>page.centerIntent=0,page.centerIntent==0),
            (T("BuildCraft"),()=>page.centerIntent=1,page.centerIntent==1),
            (T("TransportCraft"),()=>page.centerIntent=2,page.centerIntent==2));
        if (page.centerIntent == 1) { DrawCoreBuildCenter(center, a); return; }
        if (page.centerIntent == 2) { DrawTransportCenter(center, a); return; }
        bool empty=a.Design.parts.Count==0;
        bool canDock = DockingOpen();
        var currentPreset = empty ? FlightPreset.Starter : FlightPreset.Find(a.Design);
        var model = currentPreset?.Label ?? T("Custom");
        void Preset(FlightPreset next)
        {
            void Replace()
            {
                if (!Valid(center.parent) || !a.CanEditDesign || !next.Available()) return;
                if (a.Design.parts.Count>0) page.backup=FirstFlightPreset.Clone(a.Design);
                FirstFlightPreset.ApplyInto(a.Design,next.Build());
                page.selected=null;
            }
            if (empty) Replace();
            else Confirm(T("Swap")+"\n"+model+"  →  "+next.Label,Replace,true);
        }
        void SelectPreset()
        {
            var options=FlightPreset.Entries.Where(p=>p.Available())
                .Select(p=>new FloatMenuOption(p.Label,()=>Preset(p))).ToList();
            Find.WindowStack.Add(new FloatMenu(options));
        }
        void Edit() => Find.WindowStack.Add(new Window_RocketAssemblerC(a,T("PickPad"),()=>page.scroll=Vector2.zero));
        var task = empty ? FlightTask.Orbital : FlightTask.ForDesign(a.Design);
        Row(model,Goal(task,!empty && FlightPreset.HasDock(a.Design)),T("Presets"),SelectPreset);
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
        else if (!quoted) Line(Prefs.DevMode ? why : T("QuoteFailed"),Warn);
        if (empty)
        {
            Main(T("Use"),issue==null && quoted ? ()=>Preset(FlightPreset.Starter) : null,
                issue!=null ? T(issue) : T("Twin"));
            return;
        }
        bool unlocked=ResearchReady(a.Design);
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
        bool ready=unlocked && chosen!=null && chosen.AvailableForOrder && quoted && issue==null;
        Main(T("Build"),ready ? ()=>
        {
            if (!Valid(chosen!.parent) || !center.CandidatePads(out _).Contains(chosen)) { Reject(T("Gone")); return; }
            var chosenDesign=FlightPreset.Find(a.Design);
            var service=AerospaceGroundService.Require();
            var order=service.PlaceOrder(map,chosen,center.parent.thingIDNumber,a.Design,
                chosenDesign?.Id ?? "NF_Custom_"+center.parent.thingIDNumber+"_"+AerospaceGroundService.CurrentTick,
                chosenDesign?.Label ?? T("Custom"),FirstFlightPreset.MissionOrbital,out var reason);
            if (order==null) RejectReason("BuildBlocked",reason);
            else { order.autoFuel=!page.manualFuel; page.selected=null; Show(chosen.parent); }
        } : null,ready ? Name(chosen!.parent) : T(issue ?? (!quoted ? "QuoteFailed" : !unlocked ? "ResearchLocked" : pads.Count==0 ? "NoPads" : "PickPad")));
    }
}
