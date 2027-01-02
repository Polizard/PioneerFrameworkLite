using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Testing
{
    /// <summary>
    /// 研究员在测控控制台工作：预约控制台 + 试车台 + 操作位；每 tick 推进工作（未点火则先点火扣料），
    /// 成功/事故/研究关闭/取消时结束。离岗时只清未使用强制结果，已点火的试车进度保留，可回来继续（不重复扣料）。
    /// </summary>
    public sealed class JobDriver_EngineTest : JobDriver
    {
        private const TargetIndex Console = TargetIndex.A;
        private const TargetIndex Stand = TargetIndex.B;
        private const int WorkTicksBeforeReschedule = 5000;

        private CompEngineTestConsole? ConsoleComp => job.targetA.Thing?.TryGetComp<CompEngineTestConsole>();
        private CompEngineStand? StandComp => job.targetB.Thing?.TryGetComp<CompEngineStand>();
        internal bool IsWorking => CurToilIndex == 1;

        public override bool? IsSameJobAs(Job other)
            => job.count == other.count && job.targetA == other.targetA && job.targetB == other.targetB;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            CompEngineTestConsole? console = ConsoleComp;
            CompEngineStand? stand = StandComp;
            Thing? consoleThing = job.targetA.Thing;
            Thing? standThing = job.targetB.Thing;
            if (console == null || stand == null || consoleThing == null || standThing == null) return false;
            if (!stand.Core.IsOpenOrder(job.count)) return false;
            if (!console.IsUsableNow(pawn, forced: false, out _)) return false;
            if (!stand.CanWorkNow(pawn, forced: false, out _)) return false;

            if (!pawn.Reserve(consoleThing, job, 1, -1, null, errorOnFailed)) return false;
            if (!pawn.Reserve(standThing, job, 1, -1, null, errorOnFailed))
            {
                pawn.Map.reservationManager.Release(job.targetA, pawn, job);
                return false;
            }
            if (consoleThing.def.hasInteractionCell && !pawn.ReserveSittableOrSpot(consoleThing.InteractionCell, job, errorOnFailed))
            {
                pawn.Map.reservationManager.Release(job.targetB, pawn, job);
                pawn.Map.reservationManager.Release(job.targetA, pawn, job);
                return false;
            }
            console.BindStandTo(stand);
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(Console);
            this.FailOnDespawnedNullOrForbidden(Stand);
            this.FailOn(() =>
            {
                CompEngineTestConsole? console = ConsoleComp;
                CompEngineStand? stand = StandComp;
                return console == null || stand == null || !stand.Core.IsOpenOrder(job.count)
                       || !console.IsUsableNow(pawn, forced: false, out _);
            });
            this.AddEndCondition(() =>
            {
                if (IsWorking) return JobCondition.Ongoing;
                CompEngineTestConsole? console = ConsoleComp;
                CompEngineStand? stand = StandComp;
                if (console == null || stand == null || !stand.Core.IsOpenOrder(job.count)) return JobCondition.Incompletable;
                if (!console.IsUsableNow(pawn, forced: false, out _)) return JobCondition.Incompletable;
                if (!stand.IsWorkStateValid(pawn, out _)) return JobCondition.Incompletable;
                return JobCondition.Ongoing;
            });

            yield return Toils_Goto.GotoThing(Console, PathEndMode.InteractionCell);

            Toil work = ToilMaker.MakeToil("EngineTestWork");
            work.defaultCompleteMode = ToilCompleteMode.Delay;
            work.defaultDuration = WorkTicksBeforeReschedule;
            work.activeSkill = () => SkillDefOf.Intellectual;
            work.handlingFacing = true;
            work.tickAction = () =>
            {
                pawn.rotationTracker.FaceTarget(job.targetA);
                CompEngineTestConsole? console = ConsoleComp;
                CompEngineStand? stand = StandComp;
                if (console == null || stand == null)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                switch (stand.ApplyTestWork(pawn, console, job, 1))
                {
                    case EngineStandWorkStatus.InProgress:
                        pawn.skills?.Learn(SkillDefOf.Intellectual, 0.1f);
                        break;
                    case EngineStandWorkStatus.Success:
                    case EngineStandWorkStatus.Accident:
                    case EngineStandWorkStatus.CompletionRejected:
                        EndJobWith(JobCondition.Succeeded);
                        break;
                    default:
                        EndJobWith(JobCondition.Incompletable);
                        break;
                }
            };
            yield return work;

            this.AddFinishAction((JobCondition condition) =>
            {
                // 离岗/作业中止（未结算）时清除尚未使用的“强制下一次结果”开关；已结算时已在纯核清除。
                StandComp?.NotifyJobEnded();
            });
        }
    }
}
