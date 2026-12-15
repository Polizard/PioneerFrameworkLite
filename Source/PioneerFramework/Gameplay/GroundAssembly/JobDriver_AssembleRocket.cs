using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace PioneerFramework.GroundAssembly;

public sealed class JobDriver_AssembleRocket : JobDriver
{
    private const TargetIndex Pad = TargetIndex.A;
    private const TargetIndex WorkCell = TargetIndex.B;
    private const int WorkTicksBeforeReschedule = 5000;
    private CompRocketAssembler? Assembler => job.targetA.Thing?.TryGetComp<CompRocketAssembler>();
    internal bool IsAssembling => CurToilIndex == 1;

    public override bool? IsSameJobAs(Job other)
        => job.count == other.count && job.targetA == other.targetA && job.targetB.IsValid && other.targetB.IsValid;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
        => Assembler is { } comp && comp.CanUseAssemblyWorkCell(pawn, job)
            && pawn.CanReserve(job.targetB) && pawn.Reserve(job.targetB, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(Pad);
        this.AddEndCondition(() =>
        {
            CompRocketAssembler? comp = Assembler;
            if (comp?.State == AssemblerState.Complete) return JobCondition.Succeeded;
            if (IsAssembling) return JobCondition.Ongoing;
            return comp?.CanUseAssemblyWorkCell(pawn, job) == true
                && RocketAssemblyJobUtility.HoldsWorkCell(pawn, job, job.targetB.Cell)
                ? JobCondition.Ongoing : JobCondition.Incompletable;
        });

        yield return Toils_Goto.GotoCell(WorkCell, PathEndMode.OnCell);

        Toil work = ToilMaker.MakeToil("AssembleRocket");
        work.defaultCompleteMode = ToilCompleteMode.Delay;
        work.defaultDuration = WorkTicksBeforeReschedule;
        work.activeSkill = () => SkillDefOf.Construction;
        work.handlingFacing = true;
        work.tickAction = () =>
        {
            pawn.rotationTracker.FaceTarget(job.targetA);
            switch (Assembler?.TryApplyAssemblyWork(pawn, job, 1))
            {
                case AssemblyWorkResult.InProgress: break;
                case AssemblyWorkResult.Completed: EndJobWith(JobCondition.Succeeded); break;
                default: EndJobWith(JobCondition.Incompletable); break;
            }
        };
        yield return work;
    }
}
