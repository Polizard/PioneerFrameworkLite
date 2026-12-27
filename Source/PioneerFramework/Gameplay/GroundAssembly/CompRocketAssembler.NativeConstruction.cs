using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PioneerFramework.GroundAssembly;

public partial class CompRocketAssembler
{
    private bool nativeConstructionOrder;
    private Thing? nativeConstructionSite;
    private List<ThingDefCountClass>? nativeMaterialQuote;

    /// <summary>Whether this order owns a RimWorld construction site or completed rocket.</summary>
    public bool UsesNativeConstruction => nativeConstructionOrder;

    /// <summary>The spawned blueprint, frame or completed rocket currently linked to this pad.</summary>
    public Thing? ConstructionSite => nativeConstructionSite is { Spawned: true } ? nativeConstructionSite : null;

    private Frame? ActiveNativeFrame => nativeConstructionSite is Frame { Spawned: true } frame ? frame : null;
    internal ThingOwner? AssemblyMaterialStock => UsesNativeConstruction ? ActiveNativeFrame?.resourceContainer : receivedMaterials;
    internal bool CanBuildAtNativeSite(Pawn pawn)
        => !UsesNativeConstruction || ActiveNativeFrame is { } frame && !frame.IsForbidden(pawn);

    private IntVec3 NativeSiteCell => parent.OccupiedRect().CenterCell;

    private bool CanPlaceAssemblyBlueprint(out string reason)
    {
        ThingDef product = RocketAssemblyDefOf.PF_FinishedAssemblyRocket;
        if (product?.blueprintDef == null || product.frameDef == null)
        {
            reason = "PF_AssemblyBlueprintPlacementFailed".Translate();
            return false;
        }
        AcceptanceReport placement = GenConstruct.CanPlaceBlueprintAt(product, NativeSiteCell, parent.Rotation, parent.Map,
            thingToIgnore: parent);
        reason = placement.Accepted ? string.Empty : placement.Reason;
        return placement.Accepted;
    }

    private bool TryPlaceAssemblyBlueprint(out string reason)
    {
        ThingDef product = RocketAssemblyDefOf.PF_FinishedAssemblyRocket;
        var blueprint = (Blueprint_AssemblyRocket)ThingMaker.MakeThing(product.blueprintDef);
        blueprint.SetFactionDirect(parent.Faction);
        nativeConstructionOrder = true;
        nativeConstructionSite = blueprint;
        try
        {
            GenSpawn.Spawn(blueprint, NativeSiteCell, parent.Map, parent.Rotation, WipeMode.Vanish);
            if (blueprint.Spawned)
            {
                reason = string.Empty;
                return true;
            }
        }
        catch (Exception exception)
        {
            Log.Error($"[PFL] Cannot spawn rocket assembly blueprint at {parent}: {exception}");
        }
        RemoveNativeSite(DestroyMode.Cancel);
        reason = "PF_AssemblyBlueprintPlacementFailed".Translate();
        return false;
    }

    /// <summary>Finds the assembly pad that owns the supplied blueprint, frame or completed rocket.</summary>
    public static CompRocketAssembler? ForConstructionSite(Thing site)
    {
        if (!site.Spawned) return null;
        foreach (Thing thing in site.Position.GetThingList(site.Map))
        {
            if (thing is Building building && building.TryGetComp<CompRocketAssembler>() is { } assembler
                && assembler.ConstructionSite == site)
                return assembler;
        }
        return null;
    }

    internal List<ThingDefCountClass> NativeMaterialQuote()
    {
        if (nativeMaterialQuote != null) return nativeMaterialQuote;
        nativeMaterialQuote = new List<ThingDefCountClass>(materialRequirements?.Count ?? 0);
        if (materialRequirements == null) return nativeMaterialQuote;
        foreach (MaterialRequirement requirement in materialRequirements)
        {
            ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(requirement.DefName);
            if (def != null) nativeMaterialQuote.Add(new ThingDefCountClass(def, requirement.Count));
        }
        return nativeMaterialQuote;
    }

    internal void TrackAssemblyFrame(Frame frame)
    {
        nativeConstructionSite = frame;
        InvalidateMaterialReadiness();
    }

    private bool TryFinishAssembly(Pawn worker)
    {
        if (UsesNativeConstruction)
        {
            if (ActiveNativeFrame is not { } frame) return false;
            Map map = frame.Map;
            IntVec3 cell = frame.Position;
            frame.workDone = frame.WorkToBuild;
            // All workers credit one order on the game thread. The native call consumes the frame's stock and replaces it.
            frame.CompleteConstruction(worker);
            nativeConstructionSite = cell.GetFirstThing(map, RocketAssemblyDefOf.PF_FinishedAssemblyRocket);
            if (nativeConstructionSite == null)
            {
                Log.Error($"[PFL] Rocket frame completed without spawning its product at {parent}");
                return false;
            }
        }
        FinishBuild();
        return true;
    }

    private void RemoveNativeSite(DestroyMode mode)
    {
        Thing? site = nativeConstructionSite;
        nativeConstructionSite = null;
        nativeConstructionOrder = false;
        nativeMaterialQuote = null;
        if (site is { Spawned: true }) site.Destroy(mode);
    }

    private void ReconcileNativeSite()
    {
        if (!UsesNativeConstruction || !parent.Spawned || nativeConstructionSite is { Spawned: true }) return;
        // Architects can cancel the native blueprint or frame directly. RimWorld already handled the refund.
        RemoveNativeSite(DestroyMode.Vanish);
        AdvanceOrder();
        ResetCancelledAssembly();
        launchTicksLeft = 0;
        Design.fuelAmount = 0;
    }

    private void InterruptNativeDeliveries()
    {
        if (nativeConstructionSite is not { Spawned: true } site) return;
        foreach (Pawn pawn in site.Map.mapPawns.AllPawnsSpawned)
        {
            Job? job = pawn.CurJob;
            if (job?.def != JobDefOf.HaulToContainer) continue;
            if (job.targetB.Thing == site)
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
                continue;
            }
            job.targetQueueB?.RemoveAll(target => target.Thing == site);
            if (job.targetC.Thing == site) job.SetTarget(TargetIndex.C, LocalTargetInfo.Invalid);
        }
    }

    private void ExposeNativeConstruction()
    {
        Scribe_Values.Look(ref nativeConstructionOrder, "assemblerUsesBlueprint", false);
        Scribe_References.Look(ref nativeConstructionSite, "assemblerConstructionSite");
    }

    public override void PostDraw()
    {
        base.PostDraw();
        if (UsesNativeConstruction || state is not (AssemblerState.Complete or AssemblerState.Launching)) return;
        if (!RocketPadModel.Draw(parent))
        {
            var fallback = RocketAssemblyDefOf.PF_FinishedAssemblyRocket;
            Vector3 center = parent.DrawPos;
            center.y = fallback.Altitude;
            fallback.graphicData.Graphic.Draw(center, parent.Rotation, null);
        }
    }
}
