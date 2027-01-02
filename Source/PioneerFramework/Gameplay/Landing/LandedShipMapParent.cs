using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Landing
{
    public sealed class LandedShipMapParent : MapParent
    {
        public bool EverGenerated;
        /// <summary>P0-2b：玩家按过「放不下」后留下的临时图；只有这种图显示「删除此图」。</summary>
        public bool Abandoned;

        public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject) { alsoRemoveWorldObject = false; return false; }
        public override void PostMapGenerate() { base.PostMapGenerate(); EverGenerated = true; }
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref EverGenerated, "everGenerated");
            Scribe_Values.Look(ref Abandoned, "abandoned");
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var gizmo in base.GetGizmos()) yield return gizmo;
            if (!Abandoned || !HasMap) yield break;
            yield return new Command_Action
            {
                defaultLabel = "PFL_LandingDeleteAbandonedMap".Translate(),
                defaultDesc = "PFL_LandingDeleteAbandonedMapDesc".Translate(),
                action = () =>
                {
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                        "PFL_LandingDeleteAbandonedMapConfirm".Translate(), DeleteAbandonedMap, true));
                }
            };
        }

        private void DeleteAbandonedMap()
        {
            Map map = Map;
            if (map == null) return;
            Current.Game.DeinitAndRemoveMap(map, false);
            if (!Destroyed) Destroy();
        }
    }
}
