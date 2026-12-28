using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Testing
{
    /// <summary>NFexp 试车设施/作业的 DefOf（defName 与 NFexp/1.7/Defs 严格一致）。</summary>
    [DefOf]
    public static class EngineStandDefOf
    {
        public static ThingDef DMSNF_EngineTestStand = null!;
        public static ThingDef DMSNF_EngineTestConsole = null!;
        public static JobDef NFexp_EngineTest = null!;
        public static JobDef NFexp_DeliverEngineTestMaterials = null!;

        static EngineStandDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(EngineStandDefOf));
    }

    /// <summary>试车相关作业的共用判定（与 PFL 地面总装作业同口径：自由殖民者、对应工作启用、操纵能力、可达、未禁止）。</summary>
    public static class EngineStandJobUtility
    {
        public const PathEndMode ConsoleReachMode = PathEndMode.InteractionCell;
        public const PathEndMode StandReachMode = PathEndMode.Touch;

        public static bool CanWorkAt(Pawn pawn, Thing console, WorkTypeDef workType)
            => pawn != null && console != null && pawn.Spawned && console.Spawned && pawn.Map == console.Map
               && console.Faction == Faction.OfPlayer
               && pawn.IsFreeColonist && !pawn.Downed && !pawn.Drafted && !pawn.Dead
               && pawn.workSettings?.WorkIsActive(workType) == true
               && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)
               && !console.IsForbidden(pawn);

        public static bool CanTakeMaterial(Pawn pawn, Thing item)
            => pawn != null && item != null && item.Spawned && item.Map == pawn.Map && item.stackCount > 0
               && !item.IsForbidden(pawn)
               && HaulAIUtility.PawnCanAutomaticallyHaulFast_NewTemp(pawn, item, forced: false, checkReachability: false);

        public static bool HoldsThing(Pawn pawn, Job job, Thing thing)
            => pawn != null && job != null && thing != null
               && thing.Spawned && pawn.Map != null && thing.Map == pawn.Map
               && pawn.Map.reservationManager.ReservedBy(thing, pawn, job);
    }
}
