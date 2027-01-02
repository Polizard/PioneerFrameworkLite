using RimWorld;
using Verse;
using Verse.AI;

namespace PioneerFramework.GroundAssembly;

public sealed class WorkGiver_AssembleRocket : WorkGiver_Scanner
{
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForDef(RocketAssemblyDefOf.PF_Building_RocketAssembler);
    public override PathEndMode PathEndMode => RocketAssemblyJobUtility.PadReachMode;

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        => t.TryGetComp<CompRocketAssembler>() is { } comp && (forced || !comp.UsesNativeConstruction)
            && TryFindWorkCell(pawn, t, comp, forced, out _);

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        var comp = t.TryGetComp<CompRocketAssembler>();
        return comp != null && (forced || !comp.UsesNativeConstruction) ? CreateAssemblyJob(pawn, comp, forced)! : null!;
    }

    internal static Job? CreateAssemblyJob(Pawn pawn, CompRocketAssembler comp, bool forced)
    {
        if (!TryFindWorkCell(pawn, comp.parent, comp, forced, out IntVec3 cell)) return null;
        Job job = JobMaker.MakeJob(RocketAssemblyDefOf.PF_AssembleRocket, comp.parent, cell);
        job.count = comp.BuildOrderVersion;
        return job;
    }

    private static bool TryFindWorkCell(Pawn pawn, Thing pad, CompRocketAssembler comp, bool forced, out IntVec3 best)
    {
        best = IntVec3.Invalid;
        if (!comp.HasAssemblyMaterials || !comp.CanBuildAtNativeSite(pawn)
            || !RocketAssemblyJobUtility.CanAssign(pawn, pad, comp, WorkTypeDefOf.Construction, forced, reservePad: false))
            return false;

        Map map = pawn.Map;
        Danger danger = forced ? Danger.Deadly : pawn.NormalMaxDanger();
        int bestDistance = int.MaxValue;
        foreach (IntVec3 cell in comp.AssemblyWorkCells)
        {
            int distance = (cell - pawn.Position).LengthHorizontalSquared;
            if (distance >= bestDistance || !RocketAssemblyJobUtility.CanUseWorkCell(pawn, cell, map)) continue;
            Pawn? occupant = cell.GetFirstPawn(map);
            if ((occupant != null && occupant != pawn) || !pawn.CanReserve(cell)
                || !pawn.CanReach(cell, PathEndMode.OnCell, danger)) continue;

            best = cell;
            bestDistance = distance;
            if (distance == 0) break;
        }
        if (best.IsValid) return true;
        if (forced) JobFailReason.Is("PF_AssemblyNoWorkCell".Translate());
        return false;
    }
}
