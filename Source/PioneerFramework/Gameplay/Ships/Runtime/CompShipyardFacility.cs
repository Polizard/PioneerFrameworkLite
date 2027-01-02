using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using Verse;
using NVec3 = System.Numerics.Vector3;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 模块化船坞设施配置（机械臂/自动化模块/供料台等）。能力、施工范围、工时、自动化、操作位/交付位都由这里声明；
    /// 与 CompShipyardCore 的预制船坞共用同一套能力判断：Manager 把所有挂在同图最近核心上的设施汇总进 ShipyardLayoutData。
    /// </summary>
    public class CompProperties_ShipyardFacility : CompProperties
    {
        public bool capHullBuild;
        public bool capInstallPart = true;
        public bool capMaterialDelivery;
        public bool capHeavyLift;
        public bool capAutomation;
        public bool capDock;

        /// <summary>设备施工范围半径（米）；仅 InstallPart 用；≤0 表示不能施工定位。</summary>
        public float workRange = 12f;
        /// <summary>每秒推进工时（默认策略的额定速率）。</summary>
        public float workPerSecond = 1f;
        /// <summary>自动化程度 0..1；仅当带 capAutomation 时默认策略按 1+automation 放大产率。</summary>
        public float automation;
        /// <summary>交付范围（米）：DeliveryRange 模式下在该台设备交付位半径内的实物堆叠才可扣用。</summary>
        public float deliveryRange = 16f;
        /// <summary>留空时用建筑自身 label。</summary>
        public string facilityLabel = "";

        /// <summary>操作位/交付位相对建筑中心的偏移（与安装目标分开记录，见 T07）。</summary>
        public bool useOperatorPosition;
        public float operatorOffsetX;
        public float operatorOffsetY;
        public float operatorOffsetZ;
        public bool useDeliveryPosition;
        public float deliveryOffsetX;
        public float deliveryOffsetY;
        public float deliveryOffsetZ;

        /// <summary>新落成时是否启用；停用后可随时在 Gizmo/船坞窗口重新启用，能力变化会触发 Refresh。</summary>
        public bool startsEnabled = true;

        public CompProperties_ShipyardFacility()
        {
            compClass = typeof(CompShipyardFacility);
        }

        public ShipyardCapabilities Capabilities
        {
            get
            {
                ShipyardCapabilities caps = ShipyardCapabilities.None;
                if (capHullBuild) caps |= ShipyardCapabilities.HullBuild;
                if (capInstallPart) caps |= ShipyardCapabilities.InstallPart;
                if (capMaterialDelivery) caps |= ShipyardCapabilities.MaterialDelivery;
                if (capHeavyLift) caps |= ShipyardCapabilities.HeavyLift;
                if (capAutomation) caps |= ShipyardCapabilities.Automation;
                if (capDock) caps |= ShipyardCapabilities.Dock;
                return caps;
            }
        }
    }

    /// <summary>
    /// 模块化船坞设施 Comp。启用/停用是运行时状态（存档持久化），停用后该设施不再向船坞贡献任何能力。
    /// 设施归属哪个船坞：按同图最近的核心建筑判定（Manager.RebuildLayout），避免再维护一份容易读档错位的父子引用。
    /// 落成/读档后同样把自身占格强制归空间站（施工通道上的模块不能把站体格算成船体）。
    /// </summary>
    public class CompShipyardFacility : ThingComp
    {
        public bool enabled = true;

        public CompProperties_ShipyardFacility Props => (CompProperties_ShipyardFacility)props;

        public string FacilityId => "f" + parent.thingIDNumber;

        public bool IsOperational => enabled && parent != null && !parent.Destroyed;

        public bool IsAlive => parent != null && !parent.Destroyed && parent.Map != null;

        public NVec3 Position => CompShipyardGeometry.WorldPosition(parent);

        public NVec3 OperatorPosition
            => CompShipyardGeometry.Offset(Position, Props.operatorOffsetX, Props.operatorOffsetY, Props.operatorOffsetZ);

        public NVec3 DeliveryPosition
            => CompShipyardGeometry.Offset(Position, Props.deliveryOffsetX, Props.deliveryOffsetY, Props.deliveryOffsetZ);

        public string Label => !string.IsNullOrEmpty(Props.facilityLabel) ? Props.facilityLabel : (parent?.LabelShort ?? parent?.def?.defName ?? "");

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (!respawningAfterLoad) enabled = Props.startsEnabled;
            CraftOwnershipService.ClaimStationCells(parent);
            if (Current.Game == null) return;
            ShipyardManager manager = ShipyardManager.Instance ?? ShipyardManager.Require();
            manager.RegisterFacility(this);
            manager.NotifyFacilityChanged();
            ShipyardDirectory.Lookup = manager;
        }

        public override void PostDeSpawn(Map map, DestroyMode mode)
        {
            base.PostDeSpawn(map, mode);
            if (Current.Game == null) return;
            ShipyardManager.Instance?.UnregisterFacility(this);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref enabled, "enabled", true);
        }

        public ShipyardFacilityData BuildFacilityData()
        {
            var data = new ShipyardFacilityData
            {
                facilityId = FacilityId,
                label = Label,
                definitionId = parent?.def?.defName ?? "",
                kind = ShipyardFacilityKind.Module,
                capabilities = Props.Capabilities,
                position = Position,
                workRange = Props.workRange,
                workPerSecond = Props.workPerSecond,
                automation = Props.automation,
                isOperational = IsOperational,
                disabledReason = IsOperational ? "" : (enabled ? "PF_Shipyard_Facility_Unavailable".Translate() : "PF_Shipyard_Facility_DisabledReason".Translate())
            };
            if (Props.useOperatorPosition)
            {
                data.hasOperatorPosition = true;
                data.operatorPosition = OperatorPosition;
            }
            if (Props.useDeliveryPosition)
            {
                data.hasDeliveryPosition = true;
                data.deliveryPosition = DeliveryPosition;
            }
            return data;
        }

        /// <summary>启用/停用设施；能力变化立刻触发船坞 Refresh，失败原因随能力变化（T07）。幂等。</summary>
        public void SetEnabled(bool value)
        {
            if (enabled == value) return;
            enabled = value;
            ShipyardManager.Instance?.NotifyFacilityChanged();
        }

        public override string CompInspectStringExtra()
        {
            string caps = ShipyardText.Capabilities(Props.Capabilities);
            string range = Props.workRange.ToString("0.#", CultureInfo.InvariantCulture);
            string rate = Props.workPerSecond.ToString("0.##", CultureInfo.InvariantCulture);
            string text = "PF_Shipyard_Facility_Inspect".Translate(caps, range, rate);
            if (!enabled) text += "\n" + "PF_Shipyard_Facility_OffInspect".Translate();
            return text;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent.Faction != null && parent.Faction != Faction.OfPlayer) yield break;

            yield return new Command_Toggle
            {
                defaultLabel = (enabled ? "PF_Shipyard_Facility_Disable" : "PF_Shipyard_Facility_Enable").Translate(),
                defaultDesc = "PF_Shipyard_Facility_ToggleDesc".Translate(ShipyardText.Capabilities(Props.Capabilities)),
                icon = TexCommand.DesirePower,
                isActive = () => enabled,
                toggleAction = () => SetEnabled(!enabled)
            };
        }
    }
}
