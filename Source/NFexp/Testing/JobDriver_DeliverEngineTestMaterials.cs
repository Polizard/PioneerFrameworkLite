using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;
using UnityEngine;

namespace NFexp.Testing
{
    /// <summary>搬运工把一种缺料送进试车台容器（一次一件堆叠，余量由后续搬运补齐）。</summary>
    public sealed class JobDriver_DeliverEngineTestMaterials : JobDriver
    {
        private const TargetIndex Stand = TargetIndex.A;
        private const TargetIndex Source = TargetIndex.B;

        private CompEngineStand? StandComp => job.targetA.Thing?.TryGetComp<CompEngineStand>();
        public const int UnpackTicks = 75;
        internal bool IsDelivering => OnLastToil && pawn.CanReachImmediate(job.targetA, EngineStandJobUtility.StandReachMode);

        public override bool ModifyCarriedThingDrawPos(ref Vector3 drawPos, ref bool flip)
        {
            if (CurToilIndex != 3 || job.targetA.Thing is not { Spawned:true } stand) return false;
            float t = Mathf.SmoothStep(0, 1, 1f - ticksLeftThisToil / (float)UnpackTicks);
            drawPos = Vector3.Lerp(pawn.DrawPos, stand.DrawPos, t);
            drawPos.y = AltitudeLayer.MoteOverhead.AltitudeFor();
            drawPos.z += 0.4f * Mathf.Sin(Mathf.PI * t);
            flip = false;
            return true;
        }

        public override bool? IsSameJobAs(Job other) => job.count != other.count ? false : null;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Thing? source = job.targetB.Thing;
            CompEngineStand? comp = StandComp;
            if (comp == null || source == null || !source.Spawned || comp.Phase != EngineStandPhase.Preparing
                || comp.MissingForDef(source.def) == 0 || job.count != comp.OrderVersion
                || !EngineStandJobUtility.CanTakeMaterial(pawn, source)
                || !EngineStandJobUtility.CanWorkAt(pawn, job.targetA.Thing, WorkTypeDefOf.Hauling)
                || !pawn.CanReserve(job.targetA) || !pawn.CanReserve(source)) return false;
            if (!pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed)) return false;
            if (pawn.Reserve(source, job, errorOnFailed: errorOnFailed)) return true;
            pawn.Map.reservationManager.Release(job.targetA, pawn, job);
            return false;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(Stand);
            this.FailOn(() =>
            {
                CompEngineStand? comp = StandComp;
                return comp == null || comp.Phase != EngineStandPhase.Preparing || comp.OrderVersion != job.count
                       || !EngineStandJobUtility.CanWorkAt(pawn, job.targetA.Thing, WorkTypeDefOf.Hauling)
                       || !EngineStandJobUtility.HoldsThing(pawn, job, job.targetA.Thing);
            });

            yield return Toils_Goto.GotoThing(Source, PathEndMode.ClosestTouch).FailOnDespawnedNullOrForbidden(Source);
            yield return Toils_General.Do(PickUpMaterials);
            yield return Toils_Goto.GotoThing(Stand, EngineStandJobUtility.StandReachMode);
            yield return Toils_General.Wait(UnpackTicks,Stand).WithProgressBarToilDelay(Stand)
                .FailOn(() => pawn.carryTracker.CarriedThing != job.targetB.Thing ||
                    !pawn.CanReachImmediate(job.targetA,EngineStandJobUtility.StandReachMode));
            yield return Toils_General.Do(() =>
            {
                CompEngineStand? comp = StandComp;
                if (comp == null || comp.TryReceiveMaterials(pawn, job) == 0)
                    EndJobWith(JobCondition.Incompletable);
            });
        }

        private void PickUpMaterials()
        {
            Thing? source = job.targetB.Thing;
            CompEngineStand? comp = StandComp;
            if (source == null || comp == null || !EngineStandJobUtility.CanTakeMaterial(pawn, source)
                || !pawn.CanReachImmediate(source, PathEndMode.ClosestTouch)
                || !pawn.Map.reservationManager.ReservedBy(source, pawn, job)
                || pawn.carryTracker.CarriedThing != null)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }
            int wanted = comp.MissingForDef(source.def);
            int count = Math.Min(wanted, source.stackCount);
            count = Math.Min(count, pawn.carryTracker.AvailableStackSpace(source.def));
            if (count <= 0 || pawn.carryTracker.TryStartCarry(source, count, reserve: false) <= 0)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }
            job.SetTarget(Source, pawn.carryTracker.CarriedThing);
        }
    }
}
