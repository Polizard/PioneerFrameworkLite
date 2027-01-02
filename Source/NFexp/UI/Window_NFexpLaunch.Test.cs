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
    IEnumerable<TComp> Buildings<TComp>() where TComp : ThingComp =>
        map.listerBuildings.allBuildingsColonist.Select(b => b.TryGetComp<TComp>()).OfType<TComp>();

    void DrawTestConsole(CompEngineTestConsole console)
    {
        var stands = console.FindStandCandidates().Where(s => Valid(s.parent)).ToList();
        var bound = console.ResolveBoundStand();
        Row(Power(console.PowerOn), console.BoundStandThingId < 0 ? T("Auto") : bound == null ? T("LinkLost") : Name(bound.parent),
            T("Locate"), () => Jump(console.parent));
        if (stands.Count == 0)
        {
            Line(T("NeedStand"), Warn);
            if (console.BoundStandThingId>=0) Row(T("Auto"),"",T("Restore"),console.ClearBinding);
            return;
        }
        Section(T("Test"));
        foreach (var s in stands)
        {
            bool active = bound == s;
            Row(Name(s.parent), Range(console.parent,s.parent) + " · " + StandState(s),
                active ? T("Project") : T("Select"),
                () =>
                {
                    if (!Valid(s.parent) || !console.FindStandCandidates().Contains(s)) return;
                    if (!active)
                    {
                        var previous=console.ResolveBoundStand();
                        if (previous!=null && previous.HasProject)
                        {
                            Confirm(Name(previous.parent)+"  →  "+Name(s.parent),()=>
                            {
                                if (!Valid(console.parent) || !Valid(s.parent) || console.ResolveBoundStand()!=previous ||
                                    !console.FindStandCandidates().Contains(s)) { Reject(T("Changed")); return; }
                                console.BindStandTo(s);
                                Show(s.parent);
                            });
                            return;
                        }
                        console.BindStandTo(s);
                    }
                    Show(s.parent);
                }, active ? Accent : null);
        }
        if (console.BoundStandThingId >= 0)
            Row(T("Auto"),"",T("Restore"), console.ClearBinding);
        if (bound == null && console.BoundStandThingId < 0 && stands.Count == 1)
            Main(T("PlanTest"),()=> Show(stands[0].parent), Name(stands[0].parent));
    }

    void DrawStand(CompEngineStand stand)
    {
        var console = Buildings<CompEngineTestConsole>()
            .Where(c => (c.BoundStandThingId < 0 || c.ResolveBoundStand() == stand) && c.FindStandCandidates().Contains(stand))
            .OrderByDescending(c=>c.PowerOn).ThenByDescending(c=>c.ResolveBoundStand()==stand)
            .ThenBy(c=>Distance(c.parent,stand.parent)).FirstOrDefault();
        if (console != null)
            Row(Name(console.parent), Range(console.parent,stand.parent)+" · "+Power(console.PowerOn),T("Console"),()=>Show(console.parent));
        else Line(T("NeedConsole"), Warn);
        var kind = stand.HasProject || !page.selectedRecipe ? stand.ProjectKind : page.recipe;
        var multiplier = stand.HasProject || !page.selectedRecipe ? stand.Multiplier : page.multiplier;
        var preview = EngineStandDebug.Preview(stand,kind,multiplier);
        var chem = EngineTestProjectKind.Chemical;
        var electric = EngineTestProjectKind.Electric;
        if (!stand.HasProject)
        {
            if (stand.LastOutcome != EngineTestOutcome.None)
            {
                var resultActivity = EngineStandRules.ActivityDefName(stand.ProjectKind);
                var related = ResearchGate.AllNodes().OrderBy(n=>n.order).FirstOrDefault(n=>n.requiredRecord==resultActivity);
                Row(T("Previous")+" · "+EngineStandText.OutcomeLabel(stand.LastOutcome),
                    stand.LastSettlementAccepted && stand.LastOutcome == EngineTestOutcome.Success ? $"+{stand.LastDataGain:0.#} "+T("Data") : T("NoReward"),
                    related == null ? "" : T("Research"), related == null ? null : ()=>ResearchDetailWindow.Focus(related.research));
            }
            void Pick(EngineTestProjectKind next,double amount) { page.recipe=next; page.multiplier=amount; page.selectedRecipe=true; }
            Choices((T("Chemical"),()=>Pick(chem,multiplier),kind==chem),(T("Electric"),()=>Pick(electric,multiplier),kind==electric));
            Section(T("Charge"));
            Choices(stand.Config.allowedMultipliers.Select<float,(string,Action?,bool)>(m=>($"×{m:0.##}",()=>Pick(kind,m),Math.Abs(m-multiplier)<0.001)).ToArray());
        }
        else
        {
            Section(T(kind==chem ? "Chemical" : "Electric")+$"   ×{stand.Multiplier:0.##} · "+ StandState(stand));
            if (stand.IsBurning) Progress(stand.Progress01);
        }
        var stock = string.Join("     ",new[]{
            $"{ThingDefOf.Chemfuel.LabelCap}   {preview.fuelHave}/{preview.fuelRequired}",
            $"{ThingDefOf.Steel.LabelCap}   {preview.steelHave}/{preview.steelRequired}",
            $"{ThingDefOf.ComponentIndustrial.LabelCap}   {preview.componentsHave}/{preview.componentsRequired}" });
        if (!stand.IsBurning) Row(T("Materials"),stock);
        Row($"{T("Gain")}   +{preview.expectedData:0.#}     ·     {T("Risk")}  {preview.totalAccidentChance:P1}",
            $"{T("Danger")}  {Math.Max(stand.Props.explosionEffectRadius, stand.Props.fireEffectRadius):0.#} {T("Cells")}",
            T("Locate"),()=>Jump(stand.parent));
        if (stand.HasProject)
        {
            if (!stand.IsBurning && preview.fuelMissing+preview.steelMissing+preview.componentsMissing == 0)
                Line(console?.PowerOn == true ? T("WaitScientist") : T("NoPower"),Warn);
            if (!stand.Core.oneShot)
                Row(T("Repeat"),"",T("FinishOnce"),()=>stand.Core.oneShot=true);
            int version=stand.OrderVersion;
            Main(T("CancelTest"),()=>Confirm(stand.IsBurning ?
                T("Spent") :
                T("Refund")+"\n"+stock,()=>
            {
                if (!Valid(stand.parent) || stand.OrderVersion!=version) return;
                stand.CancelTest(out _, out string why);
                if (why.Length>0) RejectReason("Changed",why);
            },true),T(stand.Core.oneShot ? "Once" : "Repeat"));
            return;
        }
        if (stand.HasStock)
        {
            var crew=GroundCrew.Worker(stand.parent);
            Main(T("Unpack"),null,crew?.pawn.LabelShort ?? T("WaitHauler"));
            return;
        }
        Choices((T("Once"),()=>page.repeat=false,!page.repeat),(T("Repeat"),()=>page.repeat=true,page.repeat));
        bool can=preview.activityOpen && preview.allowedMultiplier && console?.PowerOn == true;
        if (!preview.activityOpen)
        {
            var research = AerospaceProgram.RuleFor(preview.activityDefName)?.opensResearch;
            var project = string.IsNullOrEmpty(research) ? null : DefDatabase<ResearchProjectDef>.GetNamedSilentFail(research);
            if (project != null) Row(project.LabelCap,"",T("Research"),()=>ResearchDetailWindow.FocusProject(project),Warn);
            else Line(T("MissingActivity"),Warn);
        }
        void Start()
        {
            if (stand.HasProject || !Valid(stand.parent) || console?.PowerOn != true || !console.FindStandCandidates().Contains(stand)
                || (console.BoundStandThingId >= 0 && console.ResolveBoundStand() != stand)
                || AerospaceProgram.Instance?.IsActivityOpen(preview.activityDefName) != true) { Reject(T("Changed")); return; }
            if (!stand.SetMultiplier(multiplier,out var issue) || !stand.SelectProject(kind,out issue))
            { Reject(T(issue == EngineStandBlocker.ResearchLocked ? "ResearchLocked" : "Changed")); return; }
            stand.Core.oneShot=!page.repeat;
            page.repeat=false;
        }
        Main(T(page.repeat ? "RunLoop" : "RunOne"),
            can ? ()=> { if (page.repeat) Confirm(T("RepeatAsk"),Start); else Start(); } : null,
            !preview.activityOpen ? T("ResearchLocked") : can ? T("Ignition") : T("NeedConsole"));
    }
}
