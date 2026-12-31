using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Testing
{
    /// <summary>研究工（Research 工作类型）：在测控控制台值守，驱动配对的试车台开始/继续试车。</summary>
    public sealed class WorkGiver_EngineTest : WorkGiver_Scanner
    {
        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForDef(EngineStandDefOf.DMSNF_EngineTestConsole);
        public override PathEndMode PathEndMode => PathEndMode.InteractionCell;

        public override bool ShouldSkip(Pawn pawn, bool forced = false) => false;

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            CompEngineTestConsole? console = t.TryGetComp<CompEngineTestConsole>();
            if (console == null) return false;
            CompEngineStand? stand = console.FindStandForWork(pawn, forced, out string reason);
            if (stand == null && forced && !string.IsNullOrEmpty(reason)) JobFailReason.Is(reason);
            return stand != null;
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            CompEngineTestConsole? console = t.TryGetComp<CompEngineTestConsole>();
            if (console == null) return null!;
            CompEngineStand? stand = console.FindStandForWork(pawn, forced, out _);
            if (stand == null) return null!;
            Job job = JobMaker.MakeJob(EngineStandDefOf.NFexp_EngineTest, t, stand.parent);
            job.count = stand.OrderVersion;
            return job;
        }
    }
}
