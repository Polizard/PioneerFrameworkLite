using static NFexp.UI.FlightDesk;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NFexp.Ground;
using NFexp.UI;
using RimWorld;
using Verse;

namespace NFexp.Launch
{
    public class CompProperties_LaunchConsole : CompProperties
    {
        /// <summary>同图关联发射工位的最大距离（格）；0 = 不限。</summary>
        public float linkRadius = 40f;
        /// <summary>倒计时长度（游戏秒）。</summary>
        public float launchDelayGameSeconds = 10f;
        /// <summary>操作员到岗判定半径（格，到控制台互动格）。</summary>
        public float operatorRange = 3f;

        public CompProperties_LaunchConsole()
        {
            compClass = typeof(CompLaunchConsole);
        }
    }

    /// <summary>
    /// 发射控制台（NFexp 建筑上的 Comp）：同图手动/就近关联一座运载火箭发射工位；
    /// 一名操作员一次指挥一枚；倒计时/检查/交接全部走 LaunchCoordinator，不直接调用 PFL 发射。
    /// </summary>
    public class CompLaunchConsole : ThingComp
    {
        private int linkedPadThingId = -1;

        public int LinkedPadThingId => linkedPadThingId;
        public CompProperties_LaunchConsole Props => (CompProperties_LaunchConsole)props;
        public CompPowerTrader? Power => parent?.TryGetComp<CompPowerTrader>();
        public bool Powered => Power == null || Power.PowerOn;

        public void SetLinkedPad(int padThingId) { linkedPadThingId = padThingId; }

        public CompLaunchPad? LinkedPad
        {
            get
            {
                if (parent?.Map == null || linkedPadThingId < 0) return null;
                var pad = MapCompCache.FindThingById(parent.Map, linkedPadThingId)?.TryGetComp<CompLaunchPad>();
                if (pad == null || pad.IsSimple || pad.parent.Faction != Faction.OfPlayer) return null;
                return Props.linkRadius <= 0 || (pad.parent.Position-parent.Position).LengthHorizontal <= Props.linkRadius+0.001f
                    ? pad : null;
            }
        }

        public List<CompLaunchPad> NearbyPads()
        {
            var list = new List<CompLaunchPad>();
            if (parent?.Map == null) return list;
            foreach (CompLaunchPad pad in MapCompCache.PadsOnMap(parent.Map))
            {
                if (pad == null || pad.IsSimple) continue;
                float dist = (pad.parent.Position - parent.Position).LengthHorizontal;
                if (Props.linkRadius > 0f && dist > Props.linkRadius + 0.001f) continue;
                list.Add(pad);
            }
            list.Sort((a, b) =>
            {
                float da = (a.parent.Position - parent.Position).LengthHorizontal;
                float db = (b.parent.Position - parent.Position).LengthHorizontal;
                return da != db ? da.CompareTo(db) : a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber);
            });
            return list;
        }

        public override string CompInspectStringExtra() => Power(Powered) + " · " + (LinkedPad is { } linked ? Name(linked.parent) + " · " + Stage(linked.CurrentOrder) : T(LinkedPadThingId >= 0 ? "LinkLost" : "Unlinked"));

        public override IEnumerable<Gizmo> CompGetGizmosExtra() => Commands(parent, LinkedPad == null ? "Bind" : "Ready");

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            Ring(parent, Props.linkRadius);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref linkedPadThingId, "nfConsoleLinkedPadThingId", -1);
        }
    }
}
