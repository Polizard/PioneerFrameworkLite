using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PioneerFramework.GroundAssembly;

public sealed class PlaceWorker_AssemblyRocket : PlaceWorker
{
    public override bool IsBuildDesignatorVisible(BuildableDef def) => false;

    public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map,
        Thing? thingToIgnore = null, Thing? thing = null)
    {
        // The workbench supplies its own pad. Vanilla auto-rebuild and copied designators have no assembly order.
        if (thingToIgnore?.TryGetComp<CompRocketAssembler>() != null && loc == thingToIgnore.OccupiedRect().CenterCell)
            return AcceptanceReport.WasAccepted;
        return "PF_AssemblyBlueprintPlacementFailed".Translate();
    }
}

public sealed class Blueprint_AssemblyRocket : Blueprint_Build
{
    public override List<ThingDefCountClass> TotalMaterialCost()
        => CompRocketAssembler.ForConstructionSite(this)?.NativeMaterialQuote() ?? base.TotalMaterialCost();

    protected override Thing MakeSolidThing(out bool shouldSelect)
    {
        var assembler = CompRocketAssembler.ForConstructionSite(this);
        var frame = (Frame)base.MakeSolidThing(out shouldSelect);
        assembler?.TrackAssemblyFrame(frame);
        return frame;
    }
}

public sealed class Building_AssemblyRocket : Building
{
    protected override void DrawAt(Vector3 drawLoc, bool flip = false)
    {
        if (!RocketPadModel.Draw(this)) base.DrawAt(drawLoc, flip);
    }
}

// Frame uses the buildable Def directly for these prices. The quote belongs to the individual assembly order.
[HarmonyPatch(typeof(Frame), nameof(Frame.TotalMaterialCost))]
internal static class AssemblyFrameMaterialCostPatch
{
    private static bool Prefix(Frame __instance, ref List<ThingDefCountClass> __result)
    {
        if (!RocketAssemblyNativeConstruction.IsSite(__instance)) return true;
        if (CompRocketAssembler.ForConstructionSite(__instance) is not { } assembler) return true;
        __result = assembler.NativeMaterialQuote();
        return false;
    }
}

[HarmonyPatch(typeof(Frame), nameof(Frame.WorkToBuild), MethodType.Getter)]
internal static class AssemblyFrameWorkToBuildPatch
{
    private static bool Prefix(Frame __instance, ref float __result)
    {
        if (!RocketAssemblyNativeConstruction.IsSite(__instance)) return true;
        if (CompRocketAssembler.ForConstructionSite(__instance) is not { } assembler) return true;
        __result = assembler.WorkRequired * 60f;
        return false;
    }
}

[HarmonyPatch(typeof(Frame), nameof(Frame.GetInspectString))]
internal static class AssemblyFrameInspectPatch
{
    private static void Postfix(Frame __instance, ref string __result)
    {
        if (!RocketAssemblyNativeConstruction.IsSite(__instance)
            || CompRocketAssembler.ForConstructionSite(__instance) is not { } assembler) return;
        string header = "ContainedResources".Translate() + ":";
        int index = __result.LastIndexOf(header, StringComparison.Ordinal);
        if (index < 0) return;

        var rows = new StringBuilder();
        foreach (AssemblyMaterialRow row in assembler.MaterialRows())
            rows.Append('\n').Append(row.Label).Append(": ").Append(row.Delivered).Append(" / ").Append(row.Required);
        __result = __result.Insert(index + header.Length, rows.ToString());
    }
}

[HarmonyPatch(typeof(WorkGiver_ConstructFinishFrames), nameof(WorkGiver_ConstructFinishFrames.JobOnThing))]
internal static class AssemblyFrameFinishJobPatch
{
    private static bool Prefix(Pawn pawn, Thing t, bool forced, ref Job? __result)
    {
        if (!RocketAssemblyNativeConstruction.IsSite(t)) return true;
        __result = CompRocketAssembler.ForConstructionSite(t) is { } assembler
            ? WorkGiver_AssembleRocket.CreateAssemblyJob(pawn, assembler, forced) : null;
        return false;
    }
}

[HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.CanConstruct),
    typeof(Thing), typeof(Pawn), typeof(bool), typeof(bool), typeof(JobDef))]
internal static class AssemblyConstructionPermissionPatch
{
    private static bool Prefix(Thing t, ref bool __result)
    {
        if (!RocketAssemblyNativeConstruction.IsSite(t)) return true;
        if (CompRocketAssembler.ForConstructionSite(t) is { } assembler && assembler.IsOpenBuildOrder(assembler.BuildOrderVersion))
            return true;
        __result = false;
        return false;
    }
}

internal static class RocketAssemblyNativeConstruction
{
    internal static bool IsSite(Thing thing)
        => thing.def.entityDefToBuild is ThingDef product && product == RocketAssemblyDefOf.PF_FinishedAssemblyRocket;
}
