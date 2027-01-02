using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Testing
{
    /// <summary>搬运工（Hauling）：把当前项目/倍率还缺的化合燃料、钢铁、工业零部件送到试车台容器。</summary>
    public sealed class WorkGiver_DeliverEngineTestMaterials : WorkGiver_Scanner
    {
        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForDef(EngineStandDefOf.DMSNF_EngineTestStand);
        public override PathEndMode PathEndMode => PathEndMode.Touch;

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
            => TryFindSource(pawn, t, forced, out _, out _);

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (!TryFindSource(pawn, t, forced, out CompEngineStand? comp, out Thing? source)) return null!;
            Job job = JobMaker.MakeJob(EngineStandDefOf.NFexp_DeliverEngineTestMaterials, t, source);
            job.count = comp!.OrderVersion;
            return job;
        }

        private static bool TryFindSource(Pawn pawn, Thing standThing, bool forced, out CompEngineStand? comp, out Thing? source)
        {
            comp = standThing.TryGetComp<CompEngineStand>();
            source = null;
            if (comp == null || comp.parent == null || !comp.parent.Spawned || comp.parent.Map != pawn.Map) return false;
            if (comp.Phase != EngineStandPhase.Preparing) return false;
            if (comp.parent.Faction != Faction.OfPlayer || comp.parent.IsForbidden(pawn))
            {
                if (forced) JobFailReason.Is("NFexp_EngineTest_Block_StandForbidden".Translate());
                return false;
            }
            if (!EngineStandJobUtility.CanWorkAt(pawn, standThing, WorkTypeDefOf.Hauling))
            {
                if (forced) JobFailReason.Is("NFexp_EngineTest_Block_WorkerUnavailable".Translate());
                return false;
            }
            if (!pawn.CanReserve(standThing, 1, -1, null, forced))
            {
                if (forced) JobFailReason.Is("NFexp_EngineTest_Block_StandReserved".Translate());
                return false;
            }
            Danger danger = forced ? Danger.Deadly : pawn.NormalMaxDanger();
            if (!pawn.CanReach(standThing, EngineStandJobUtility.StandReachMode, danger))
            {
                if (forced) JobFailReason.Is("NFexp_EngineTest_Block_Path".Translate());
                return false;
            }
            foreach (EngineStandMaterialRow row in comp.MaterialRows())
            {
                if (row.def == null || row.Missing == 0 || pawn.carryTracker.MaxStackSpaceEver(row.def) <= 0) continue;
                source = GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForDef(row.def),
                    PathEndMode.ClosestTouch, TraverseParms.For(pawn, danger), 9999f,
                    thing => EngineStandJobUtility.CanTakeMaterial(pawn, thing));
                if (source != null) return true;
            }
            if (forced) JobFailReason.Is("NFexp_EngineTest_NoMaterialsToHaul".Translate());
            return false;
        }
    }
}
