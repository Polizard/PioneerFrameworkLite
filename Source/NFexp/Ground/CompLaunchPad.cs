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

        // 不指定贴图的外部工位保留原有外观。
        public string serviceTowerTexPath = "";
        public UnityEngine.Vector2 serviceTowerDrawSize = new(3f,7.6f);
        public float serviceTowerTravel = 1.5f;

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

        // 空载穿梭机没有随箭清单，仍需给返场箭体保留原工位。
        public LaunchRecord? ReturningFlight
        {
            get
            {
                if (parent?.Map == null || AerospaceGroundService.Instance is not { } service) return null;
                int id = AerospaceGroundService.LastFlight(service.Orders, parent.Map.uniqueID, parent.thingIDNumber);
                return service.GetLaunch(id) is { ReservesReturnPad:true } flight ? flight : null;
            }
        }
        public bool AwaitingFlight => Manifest?.Status == PayloadManifestStatus.InFlight ||
            Manifest?.recoveryLaunchId >= 0 || ReturningFlight != null;
        public bool AvailableForOrder => CurrentOrder == null && Assembler?.CanEditDesign == true && !AwaitingFlight;
        public bool HasRocket => Assembler is { State: AssemblerState.Complete, ConstructionSite: { Spawned:true } rocket } &&
            rocket.Map == parent.Map && rocket.def.defName == FirstFlightPreset.FinishedRocketDef;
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

        float towerPosition = -1f;
        Graphic? towerGraphic;
        bool towerLoaded;

        public float TowerPosition => towerPosition < 0f ? ServiceTower.Target(CurrentOrder) : towerPosition;

        public override void CompTick()
        {
            base.CompTick();
            if (string.IsNullOrEmpty(Props.serviceTowerTexPath)) return;
            if (orderId < 0 && towerPosition == 1f) return;
            towerPosition = ServiceTower.Advance(towerPosition,ServiceTower.Target(CurrentOrder));
        }

        public override void PostDraw()
        {
            base.PostDraw();
            if (!towerLoaded)
            {
                towerGraphic = ServiceTower.Load(Props);
                towerLoaded = true;
            }
            if (towerGraphic != null)
            {
                var foot = parent.OccupiedRect().CenterCell.ToVector3Shifted();
                ServiceTower.DrawRail(foot,Props.serviceTowerDrawSize,Props.serviceTowerTravel);
                var center = ServiceTower.Center(foot,Props.serviceTowerDrawSize,Props.serviceTowerTravel,TowerPosition);
                towerGraphic.Draw(center,Rot4.North,parent);
            }
            GroundCrewDrawing.Draw(parent, CurrentOrder?.service);
        }

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            Ring(parent, PayloadSearchRules.DefaultPadSearchRadius);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref orderId, "nfLaunchPadOrderId", -1);
            Scribe_Values.Look(ref towerPosition, "nfTowerPosition", -1f);
        }
    }
}