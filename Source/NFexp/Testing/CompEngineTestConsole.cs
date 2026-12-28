using static NFexp.UI.FlightDesk;
using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Testing
{
    public class CompProperties_EngineTestConsole : CompProperties
    {
        /// <summary>控制台在同图内搜索试车台的最大距离（格）。</summary>
        public float standSearchRadius = 30f;

        public CompProperties_EngineTestConsole()
        {
            compClass = typeof(CompEngineTestConsole);
        }
    }

    /// <summary>
    /// 试车测控控制台：研究员的工作位置（hasInteractionCell），负责同图配对/范围查找试车台、预约与调用台体逻辑。
    /// 控制台需要通电；配对优先用已绑定的台体，否则取范围内最近的可用台体。工作由 JobDriver_EngineTest 推进。
    /// </summary>
    public sealed class CompEngineTestConsole : ThingComp
    {
        private int boundStandThingId = -1;

        public CompProperties_EngineTestConsole Props => (CompProperties_EngineTestConsole)(props ?? new CompProperties_EngineTestConsole());
        public int BoundStandThingId => boundStandThingId;

        /// <summary>通电判定：控制台必须带 CompPowerTrader 且 PowerOn（无电源组件视为不可用，不静默放行）。</summary>
        public bool PowerOn => parent != null && parent.Spawned && parent.TryGetComp<CompPowerTrader>() is { PowerOn: true };

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref boundStandThingId, "nfEngineTestBoundStandThingId", -1);
        }

        public static int DistSq(Thing thing, IntVec3 pos)
        {
            int dx = thing.Position.x - pos.x;
            int dz = thing.Position.z - pos.z;
            return dx * dx + dz * dz;
        }

        /// <summary>控制台此刻是否可工作（自由研究员、研究工作启用、操纵能力、通电、有工作位、可达）。</summary>
        public bool IsUsableNow(Pawn pawn, bool forced, out string reason)
        {
            reason = "";
            if (parent == null || !parent.Spawned || parent.Map == null || parent.Faction != Faction.OfPlayer)
            {
                reason = "NFexp_EngineTest_Block_NotWorking".Translate().ToString();
                return false;
            }
            if (pawn == null || !EngineStandJobUtility.CanWorkAt(pawn, parent, WorkTypeDefOf.Research))
            {
                reason = "NFexp_EngineTest_Block_WorkerUnavailable".Translate().ToString();
                return false;
            }
            if (!PowerOn)
            {
                reason = "NFexp_EngineTest_Block_NoPower".Translate().ToString();
                return false;
            }
            if (!parent.def.hasInteractionCell)
            {
                reason = "NFexp_EngineTest_Block_NoInteractionCell".Translate().ToString();
                return false;
            }
            Danger danger = forced ? Danger.Deadly : pawn.NormalMaxDanger();
            if (!pawn.CanReach(parent, PathEndMode.InteractionCell, danger))
            {
                reason = "NFexp_EngineTest_Block_Path".Translate().ToString();
                return false;
            }
            return true;
        }

        /// <summary>同图、范围内、已生成的试车台（按距离由近到远）。</summary>
        public List<CompEngineStand> FindStandCandidates()
        {
            var list = new List<CompEngineStand>();
            Map? map = parent?.Map;
            if (parent == null || !parent.Spawned || map == null) return list;
            float radius = Math.Max(0f, Props.standSearchRadius);
            int r2 = (int)Math.Ceiling(radius * radius);
            List<Thing> things = map.listerThings.ThingsOfDef(EngineStandDefOf.DMSNF_EngineTestStand);
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (thing == null || !thing.Spawned || thing.Map != map || thing.Faction != parent.Faction) continue;
                if (DistSq(thing, parent.Position) > r2) continue;
                CompEngineStand? stand = thing.TryGetComp<CompEngineStand>();
                if (stand != null) list.Add(stand);
            }
            list.Sort((a, b) => DistSq(a.parent, parent.Position).CompareTo(DistSq(b.parent, parent.Position)));
            return list;
        }

        private bool IsInRange(Thing standThing)
        {
            if (parent == null || !parent.Spawned || standThing == null) return false;
            float radius = Math.Max(0f, Props.standSearchRadius);
            return DistSq(standThing, parent.Position) <= (int)Math.Ceiling(radius * radius);
        }

        /// <summary>当前绑定且仍有效的试车台；无效则返回 null（不隐式改绑）。</summary>
        public CompEngineStand? ResolveBoundStand()
        {
            if (boundStandThingId < 0 || parent?.Map == null || !parent.Spawned) return null;
            List<Thing> things = parent.Map.listerThings.ThingsOfDef(EngineStandDefOf.DMSNF_EngineTestStand);
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (thing == null || thing.thingIDNumber != boundStandThingId) continue;
                if (!thing.Spawned || thing.Map != parent.Map || thing.Faction != parent.Faction || !IsInRange(thing)) return null;
                return thing.TryGetComp<CompEngineStand>();
            }
            return null;
        }

        public void BindStandTo(CompEngineStand? stand)
        {
            boundStandThingId = stand?.parent != null ? stand.parent.thingIDNumber : -1;
        }

        public void ClearBinding() => boundStandThingId = -1;

        /// <summary>界面/调试用：已绑定的有效台体，否则范围内最近的台体。</summary>
        public CompEngineStand? FindPairedStandForDisplay()
        {
            CompEngineStand? bound = ResolveBoundStand();
            if (boundStandThingId >= 0) return bound;
            List<CompEngineStand> candidates = FindStandCandidates();
            return candidates.Count > 0 ? candidates[0] : null;
        }

        /// <summary>
        /// 查找可工作的试车台：先控制台/研究员可用性与预约；再优先已绑定台体，仅自动模式按距离选可用台体。
        /// </summary>
        public CompEngineStand? FindStandForWork(Pawn pawn, bool forced, out string reason)
        {
            reason = "";
            if (!IsUsableNow(pawn, forced, out reason)) return null;
            if (!pawn.CanReserve(parent, 1, -1, null, forced)
                || (parent.def.hasInteractionCell && !pawn.CanReserveSittableOrSpot(parent.InteractionCell, forced)))
            {
                reason = "NFexp_EngineTest_Block_ConsoleReserved".Translate().ToString();
                return null;
            }

            List<CompEngineStand> candidates = FindStandCandidates();
            if (candidates.Count == 0)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return null;
            }

            CompEngineStand? bound = ResolveBoundStand();
            string fallback = "";
            if (boundStandThingId >= 0 && (bound == null || !candidates.Contains(bound)))
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate();
                return null;
            }
            if (bound != null)
            {
                if (bound.CanWorkNow(pawn, forced, out string boundReason)) return bound;
                reason = boundReason;
                return null;
            }
            for (int i = 0; i < candidates.Count; i++)
            {
                CompEngineStand stand = candidates[i];
                if (stand == bound) continue;
                if (stand.CanWorkNow(pawn, forced, out string standReason)) return stand;
                if (string.IsNullOrEmpty(fallback) && !string.IsNullOrEmpty(standReason)) fallback = standReason;
            }
            reason = string.IsNullOrEmpty(fallback) ? "NFexp_EngineTest_Block_StandNotAvailable".Translate().ToString() : fallback;
            return null;
        }

        public bool TryGetJobTarget(Pawn pawn, bool forced, out CompEngineStand? stand, out string reason)
        {
            stand = FindStandForWork(pawn, forced, out reason);
            return stand != null;
        }

        public bool TryCycleBoundStand(out string reason)
        {
            reason = "";
            List<CompEngineStand> candidates = FindStandCandidates();
            if (candidates.Count == 0)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            CompEngineStand? current = ResolveBoundStand();
            int index = current != null ? candidates.IndexOf(current) : -1;
            BindStandTo(candidates[(index + 1) % candidates.Count]);
            return true;
        }

        // ── 玩家操作（Gizmo 与调试共用）────────────────────────────────

        public bool TrySwitchProject(CompEngineStand stand, out string reason)
        {
            reason = "";
            if (stand == null) { reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString(); return false; }
            EngineTestProjectKind next = stand.ProjectKind == EngineTestProjectKind.Chemical
                ? EngineTestProjectKind.Electric
                : EngineTestProjectKind.Chemical;
            if (!stand.SelectProject(next, out EngineStandBlocker blocker))
            {
                reason = DescribeStandBlocker(stand, blocker);
                return false;
            }
            return true;
        }

        public bool TryCycleMultiplier(CompEngineStand stand, out string reason)
        {
            reason = "";
            if (stand == null) { reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString(); return false; }
            string configError = EngineStandRules.ConfigError(stand.Config);
            if (!string.IsNullOrEmpty(configError))
            {
                reason = EngineStandText.BlockerText(EngineStandBlocker.InvalidConfig, configError);
                return false;
            }
            List<float> allowed = stand.Config.allowedMultipliers;
            int current = -1;
            for (int i = 0; i < allowed.Count; i++)
            {
                if (Math.Abs(allowed[i] - stand.Multiplier) <= 1e-6) { current = i; break; }
            }
            float next = allowed[(current + 1 + allowed.Count) % allowed.Count];
            if (!stand.SetMultiplier(next, out EngineStandBlocker blocker))
            {
                reason = DescribeStandBlocker(stand, blocker);
                return false;
            }
            return true;
        }

        public static string DescribeStandBlocker(CompEngineStand stand, EngineStandBlocker blocker)
        {
            if (stand != null && blocker == EngineStandBlocker.InvalidConfig)
                return EngineStandText.BlockerText(blocker, EngineStandRules.ConfigError(stand.Config));
            if (stand != null && blocker == EngineStandBlocker.ResearchLocked)
                return EngineStandText.BlockerText(blocker, EngineStandRules.OpensResearch(stand.ProjectKind));
            return EngineStandText.BlockerText(blocker);
        }

        // ── 界面 ─────────────────────────────────────────────────────

        public override string CompInspectStringExtra() => Power(PowerOn) + " · " + (BoundStandThingId < 0 ? T("Auto") : ResolveBoundStand() is { } bound ? Name(bound.parent) : T("LinkLost"));

        public override IEnumerable<Gizmo> CompGetGizmosExtra() => Commands(parent, "PlanTest");

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            Ring(parent, Props.standSearchRadius);
        }

    }
}
