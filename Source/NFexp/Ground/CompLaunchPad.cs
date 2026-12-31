using static NFexp.UI.FlightDesk;
using System.Collections.Generic;
using System.Text;
using NFexp.Launch;
using NFexp.Payload;
using NFexp.Research;
using NFexp.UI;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;

namespace NFexp.Ground
{
    public class CompProperties_LaunchPad : CompProperties
    {
        /// <summary>工位类型：Orbital（运载火箭发射工位）/ Simple（简易火箭组装发射台，探空专用）。</summary>
        public string padKind = "Orbital";
        /// <summary>倒计时长度（游戏秒，60 tick/秒；暂停即停，与物理倍率无关）。</summary>
        public float launchDelayGameSeconds = 10f;
        /// <summary>操作员到岗判定半径（格，到操作位）。</summary>
        public float operatorRange = 3f;
        /// <summary>自动加注速率（kg/游戏秒）。</summary>
        public float fuelPumpKgPerSecond = 5000f;

        public CompProperties_LaunchPad()
        {
            compClass = typeof(CompLaunchPad);
        }
    }

    /// <summary>
    /// 发射工位（NFexp 建筑上的 Comp）：复用 PFL CompRocketAssembler 的设计/施工/完工实物，
    /// 但发射只能走 NF 的 LaunchCoordinator（值守/倒计时/检查/交接），不能走 PFL 自带的一键直发。
    /// 简易台（padKind=Simple）同时使用自身操作位，只服务探空任务。
    /// </summary>
    public class CompLaunchPad : ThingComp, IAssemblyCommandHost
    {
        private int orderId = -1;

        public int OrderId => orderId;
        public CompProperties_LaunchPad Props => (CompProperties_LaunchPad)props;
        public bool IsSimple => string.Equals(Props.padKind, FirstFlightPreset.MissionSounding, System.StringComparison.OrdinalIgnoreCase)
            || string.Equals(Props.padKind, "Simple", System.StringComparison.OrdinalIgnoreCase);
        public string MissionKind => IsSimple ? FirstFlightPreset.MissionSounding : FirstFlightPreset.MissionOrbital;

        public void SetOrderId(int id) { orderId = id; }

        public CompRocketAssembler? Assembler => parent?.TryGetComp<CompRocketAssembler>();
        public CompPayloadManifest? Manifest => parent?.TryGetComp<CompPayloadManifest>();
        public CompPowerTrader? Power => parent?.TryGetComp<CompPowerTrader>();

        public bool AvailableForOrder => CurrentOrder == null && Assembler?.CanEditDesign == true && Manifest?.Status != PayloadManifestStatus.InFlight;
        public bool Powered => Power == null || Power.PowerOn;

        public IntVec3 OperatorStation => parent == null ? IntVec3.Invalid : parent.InteractionCell;

        public GroundOrderRecord? CurrentOrder
        {
            get
            {
                AerospaceGroundService? service = AerospaceGroundService.Instance;
                if (service == null) return null;
                if (orderId >= 0)
                {
                    GroundOrderRecord? o = service.GetOrder(orderId);
                    if (o != null && !o.IsTerminal && o.padThingId == parent?.thingIDNumber && o.mapId == parent.Map?.uniqueID) return o;
                }
                return parent == null || parent.Map == null ? null : service.FindActiveOrderByPad(parent.Map.uniqueID, parent.thingIDNumber);
            }
        }

        public override string CompInspectStringExtra() => Summary(this);

        public override IEnumerable<Gizmo> CompGetGizmosExtra() => Commands(parent, IsSimple ? "Sounding" : "Project");

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            Ring(parent, PayloadSearchRules.DefaultPadSearchRadius);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref orderId, "nfLaunchPadOrderId", -1);
        }
    }
}