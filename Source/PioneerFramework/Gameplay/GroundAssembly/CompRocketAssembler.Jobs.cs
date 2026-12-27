using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace PioneerFramework.GroundAssembly;

internal enum AssemblyWorkResult { Rejected, InProgress, Completed }

public partial class CompRocketAssembler
{
    private IntVec3[]? assemblyWorkCells;
    private IntVec3 workCellOrigin;
    private Rot4 workCellRotation;
    private int lastAssemblyWorkTick = -1;
    private Effecter? assemblyEffect;
    private Effecter? assemblyProgress;

    internal IReadOnlyList<IntVec3> AssemblyWorkCells
    {
        get
        {
            if (assemblyWorkCells == null || workCellOrigin != parent.Position || workCellRotation != parent.Rotation)
            {
                workCellOrigin = parent.Position;
                workCellRotation = parent.Rotation;
                assemblyWorkCells = GenAdj.CellsAdjacentCardinal(parent).ToArray();
            }
            return assemblyWorkCells;
        }
    }

    internal bool IsAssemblyWorkCell(IntVec3 cell)
    {
        if (!cell.IsValid || parent == null) return false;
        CellRect rect = parent.OccupiedRect();
        if (cell.x >= rect.minX && cell.x <= rect.maxX)
            return cell.z == rect.minZ - 1 || cell.z == rect.maxZ + 1;
        return cell.z >= rect.minZ && cell.z <= rect.maxZ && (cell.x == rect.minX - 1 || cell.x == rect.maxX + 1);
    }

    internal string AssemblyStatusText
    {
        get
        {
            if (refundPending) return "PF_AssemblyRefunding".Translate();
            if (buildPaused) return "PF_AssemblyPaused".Translate();
            string? error = MaterialOrderError;
            if (error != null) return error;

            if (!HasAssemblyMaterials) return "PF_AssemblyWaitMaterials".Translate();
            int tick = Find.TickManager?.TicksGame ?? -1;
            return (lastAssemblyWorkTick >= 0 && tick - lastAssemblyWorkTick <= 1
                ? "PF_AssemblyInProgress" : "PF_AssemblyWaitWorker").Translate();
        }
    }

    private bool IsAtAssignedPad(Pawn pawn, Job job, WorkTypeDef workType)
        => parent != null && pawn.CurJob == job && job.targetA.Thing == parent && IsOpenBuildOrder(job.count)
            && RocketAssemblyJobUtility.CanWorkAt(pawn, parent, workType)
            && RocketAssemblyJobUtility.HoldsPad(pawn, job, parent)
            && pawn.CanReachImmediate(parent, RocketAssemblyJobUtility.PadReachMode);

    internal bool CanUseAssemblyWorkCell(Pawn pawn, Job job)
        => parent != null && job.targetA.Thing == parent && job.targetB.IsValid && !job.targetB.HasThing
            && IsOpenBuildOrder(job.count) && HasAssemblyMaterials && CanBuildAtNativeSite(pawn)
            && RocketAssemblyJobUtility.CanWorkAt(pawn, parent, WorkTypeDefOf.Construction)
            && IsAssemblyWorkCell(job.targetB.Cell)
            && RocketAssemblyJobUtility.CanUseWorkCell(pawn, job.targetB.Cell, pawn.Map);

    internal int TryReceiveAssemblyMaterials(Pawn pawn, Job job)
    {
        if (UsesNativeConstruction || pawn.jobs.curDriver is not JobDriver_DeliverRocketMaterials { IsDelivering: true }
            || !IsAtAssignedPad(pawn, job, WorkTypeDefOf.Hauling)) return 0;
        Thing? item = pawn.carryTracker.CarriedThing;
        if (item == null || item != job.targetB.Thing) return 0;
        int count = Math.Min(item.stackCount, MissingMaterial(item.def));
        if (count <= 0) return 0;
        // In 1.7 a fully merged incoming stack can report zero transferred after it is absorbed.
        int delivered = pawn.carryTracker.GetDirectlyHeldThings().TryTransferToContainer(item, GetDirectlyHeldThings(), count,
            canMergeWithExistingStacks: false);
        InvalidateMaterialReadiness();
        return delivered;
    }

    internal AssemblyWorkResult TryApplyAssemblyWork(Pawn pawn, Job job, int elapsedTicks)
    {
        if (pawn.CurJob != job || pawn.jobs.curDriver is not JobDriver_AssembleRocket { IsAssembling: true }
            || pawn.Position != job.targetB.Cell || !CanUseAssemblyWorkCell(pawn, job)
            || !RocketAssemblyJobUtility.HoldsWorkCell(pawn, job, job.targetB.Cell))
            return AssemblyWorkResult.Rejected;

        double delta = AssemblyWorkForTicks(elapsedTicks, Props.workPerSecond, pawn.GetStatValue(StatDefOf.ConstructionSpeed));
        if (delta <= 0) return AssemblyWorkResult.Rejected;
        double next = Math.Min(workRequired, workDone + delta);
        if (workRequired - next <= 1e-9 && !RecheckAssemblyMaterials()) return AssemblyWorkResult.Rejected;
        workDone = next;
        if (ActiveNativeFrame is { } frame) frame.workDone = (float)(workDone * 60d);
        if (workRequired - workDone > 1e-9)
        {
            int tick = Find.TickManager.TicksGame;
            if (lastAssemblyWorkTick != tick) UpdateAssemblyVisuals(pawn);
            lastAssemblyWorkTick = tick;
            return AssemblyWorkResult.InProgress;
        }
        return TryFinishAssembly(pawn) ? AssemblyWorkResult.Completed : AssemblyWorkResult.Rejected;
    }

    internal static double AssemblyWorkForTicks(int ticks, float baseRate, float constructionSpeed)
    {
        double work = ticks * Math.Max(0.1, (double)baseRate) * constructionSpeed / 60d;
        return ticks > 0 && double.IsFinite(work) && work > 0 ? work : 0;
    }

    // The rocket has one map progress bar and one construction effect, regardless of crew size.
    private void UpdateAssemblyVisuals(Pawn pawn)
    {
        if (parent.Map != Find.CurrentMap) return;
        TargetInfo target = parent;
        if (assemblyEffect == null)
        {
            assemblyEffect = EffecterDefOf.ConstructMetal.Spawn();
            assemblyEffect.Trigger(pawn, target);
        }
        else
        {
            assemblyEffect.EffectTick(pawn, target);
        }

        assemblyProgress ??= EffecterDefOf.ProgressBar.Spawn();
        if (assemblyProgress.children.Count > 0 && assemblyProgress.children[0] is SubEffecter_ProgressBar { mote.Destroyed: true } expired)
            expired.mote = null;
        assemblyProgress.EffectTick(target, TargetInfo.Invalid);
        if (assemblyProgress.children.Count > 0 && assemblyProgress.children[0] is SubEffecter_ProgressBar { mote: { } mote })
        {
            mote.progress = Progress01;
            mote.offsetZ = -0.5f;
        }
    }

    private void ClearAssemblyVisuals()
    {
        assemblyEffect?.Cleanup();
        assemblyEffect = null;
        assemblyProgress?.Cleanup();
        assemblyProgress = null;
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        ClearAssemblyVisuals();
        base.PostDeSpawn(map, mode);
    }
}
