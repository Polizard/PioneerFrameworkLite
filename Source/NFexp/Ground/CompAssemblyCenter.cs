using static NFexp.UI.FlightDesk;
using System.Collections.Generic;
using NFexp.Research;
using NFexp.Launch;
using NFexp.UI;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;
using System;
using PioneerFramework;
using PioneerFramework.Ships;

namespace NFexp.Ground
{
    public class CompProperties_AssemblyCenter : CompProperties
    {
        /// <summary>可选工位搜索半径（格；仅用于就近提示，不影响工位实际发射条件）。</summary>
        public float padSearchRadius = 120f;

        public CompProperties_AssemblyCenter()
        {
            compClass = typeof(CompAssemblyCenter);
        }
    }

    /// <summary>
    /// 航天器装配中心（NFexp）：只负责整箭设计（通过本建筑上的 PFL CompRocketAssembler 三维设计器）、
    /// 载入首飞预设、选择关联发射工位并下单。施工与实物在工位上发生；中心被拆除不丢已开工的工位订单。
    /// </summary>
    public class CompAssemblyCenter : ThingComp, IAssemblyCommandHost
    {
        public CompProperties_AssemblyCenter Props => (CompProperties_AssemblyCenter)props;
        public CompRocketAssembler? Assembler => parent?.TryGetComp<CompRocketAssembler>();

        public List<CompLaunchPad> CandidatePads(out string note)
        {
            note = "";
            var list = new List<CompLaunchPad>();
            if (parent?.Map == null) { note = "不在任何地图上"; return list; }
            float radius = Props.padSearchRadius;
            foreach (CompLaunchPad pad in MapCompCache.PadsOnMap(parent.Map))
            {
                if (pad.IsSimple) continue;
                float dist = (pad.parent.Position - parent.Position).LengthHorizontal;
                if (radius > 0f && dist > radius) continue;
                list.Add(pad);
            }
            list.Sort((a, b) =>
            {
                float da = (a.parent.Position - parent.Position).LengthHorizontal;
                float db = (b.parent.Position - parent.Position).LengthHorizontal;
                return da != db ? da.CompareTo(db) : a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber);
            });
            if (list.Count == 0) note = $"附近 {radius:0} 格内没有运载火箭发射工位（DMSNF_LaunchPad）";
            return list;
        }

        public override string CompInspectStringExtra() => T("Available") + "  " + CandidatePads(out _).FindAll(p => p.AvailableForOrder).Count;

        public override IEnumerable<Gizmo> CompGetGizmosExtra() => Commands(parent, "Design");

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            Ring(parent, Props.padSearchRadius);
        }

    }
}
