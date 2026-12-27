using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimWorld;
using Verse;
using NVec3 = System.Numerics.Vector3;
using UVec3 = UnityEngine.Vector3;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 船坞核心/一体式预制船坞配置。两类共用同一套能力与订单管理（ShipyardManager），只由 isPrefab 区分来源：
    /// · isPrefab = true：一体式预制船坞，自身即提供 HullBuild/InstallPart/MaterialDelivery 等能力；
    /// · isPrefab = false：模块化船坞核心，通常只给 HullBuild + MaterialDelivery，安装能力由 CompShipyardFacility（机械臂等）补充。
    /// regionWidth/Height/Gap/Offset 只决定“新落成时的默认施工范围”，之后以存档里的 region 为准（UI 可改）。
    /// </summary>
    public class CompProperties_ShipyardCore : CompProperties
    {
        public bool isPrefab;
        /// <summary>留空时用建筑自身 label。</summary>
        public string shipyardLabel = "";

        public bool capHullBuild = true;
        public bool capInstallPart;
        public bool capMaterialDelivery = true;
        public bool capHeavyLift;
        public bool capAutomation;
        public bool capDock;

        /// <summary>设备施工范围半径（米）；仅当提供 InstallPart 时有意义，≤0 表示不能施工定位。</summary>
        public float workRange = 12f;
        /// <summary>每秒推进工时（默认策略的额定速率）。</summary>
        public float workPerSecond = 1f;
        /// <summary>自动化程度 0..1；仅当带 capAutomation 时默认策略按 1+automation 放大产率。</summary>
        public float automation;
        /// <summary>交付范围（米）：DeliveryRange 模式下在该台设备交付位半径内的实物堆叠才可扣用。</summary>
        public float deliveryRange = 16f;

        /// <summary>默认施工范围宽度（格）；放在建筑右侧（regionGap 格之后）。</summary>
        public int regionWidth = 10;
        public int regionHeight = 10;
        /// <summary>默认施工范围与建筑右缘之间的间隔（格）。</summary>
        public int regionGap = 1;
        public int regionOffsetX;
        public int regionOffsetZ;

        /// <summary>操作位/交付位相对建筑中心的偏移；与安装目标分开记录（T07）。</summary>
        public bool useOperatorPosition;
        public float operatorOffsetX;
        public float operatorOffsetY;
        public float operatorOffsetZ;
        public bool useDeliveryPosition;
        public float deliveryOffsetX;
        public float deliveryOffsetY;
        public float deliveryOffsetZ;

        public CompProperties_ShipyardCore()
        {
            compClass = typeof(CompShipyardCore);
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
    /// 船坞核心建筑 Comp（模块核心 / 一体式预制船坞）。
    /// 生命周期：PostSpawnSetup/读档 → 向 ShipyardManager 注册（分配/恢复 shipyardId）并把自身/设施占格强制归空间站；
    /// 区域、设施能力、订单的真实状态在 ShipyardManager 的 ShipyardRuntime 里，本 Comp 只是建筑侧门面 + Gizmo。
    /// 拆毁/移除核心时由 Manager 取消在建订单并移除船坞运行时；目标舰船身份与既有甲板归属不做改写。
    /// </summary>
    public class CompShipyardCore : ThingComp
    {
        /// <summary>船坞稳定编号（存档持久化；-1 = 尚未注册）。</summary>
        public int shipyardId = -1;

        public CompProperties_ShipyardCore Props => (CompProperties_ShipyardCore)props;

        public ShipyardManager? Manager => ShipyardManager.Instance;

        public ShipyardRuntime? Runtime => Manager?.Get(shipyardId);

        public bool IsPrefab => Props.isPrefab;

        public bool IsAlive => parent != null && !parent.Destroyed && parent.Map != null;

        /// <summary>作为 ShipyardFacilityData 的稳定 id：绑定建筑 thingIDNumber，读档后不变。</summary>
        public string FacilityId => "f" + parent.thingIDNumber;

        public string ShipyardLabel => !string.IsNullOrEmpty(Props.shipyardLabel) ? Props.shipyardLabel : (parent?.LabelShort ?? "");

        public NVec3 Position => CompShipyardGeometry.WorldPosition(parent);

        public ShipyardRegion? Region => Runtime?.layout.region;

        // ── 生命周期 ─────────────────────────────────────────────────────

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            // 船坞自身结构归空间站：先声明占格，再做注册/重建（避免新落成或读档时被当成船体格）。
            CraftOwnershipService.ClaimStationCells(parent);
            if (Current.Game == null) return;
            ShipyardManager manager = ShipyardManager.Instance ?? ShipyardManager.Require();
            manager.RegisterCore(this, respawningAfterLoad);
            ShipyardDirectory.Lookup = manager;
        }

        public override void PostDeSpawn(Map map, DestroyMode mode)
        {
            base.PostDeSpawn(map, mode);
            if (Current.Game == null) return;
            ShipyardManager.Instance?.UnregisterCore(this);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref shipyardId, "shipyardId", -1);
        }

        // ── 数据构建 ─────────────────────────────────────────────────────

        public ShipyardFacilityData BuildFacilityData()
        {
            var data = new ShipyardFacilityData
            {
                facilityId = FacilityId,
                label = ShipyardLabel,
                definitionId = parent?.def?.defName ?? "",
                kind = Props.isPrefab ? ShipyardFacilityKind.Prefab : ShipyardFacilityKind.Core,
                capabilities = Props.Capabilities,
                position = Position,
                workRange = Props.workRange,
                workPerSecond = Props.workPerSecond,
                automation = Props.automation,
                isOperational = IsAlive,
                disabledReason = IsAlive ? "" : "PF_Shipyard_Facility_Unavailable".Translate()
            };
            if (Props.useOperatorPosition)
            {
                data.hasOperatorPosition = true;
                data.operatorPosition = CompShipyardGeometry.Offset(Position, Props.operatorOffsetX, Props.operatorOffsetY, Props.operatorOffsetZ);
            }
            if (Props.useDeliveryPosition)
            {
                data.hasDeliveryPosition = true;
                data.deliveryPosition = CompShipyardGeometry.Offset(Position, Props.deliveryOffsetX, Props.deliveryOffsetY, Props.deliveryOffsetZ);
            }
            return data;
        }

        /// <summary>
        /// 新落成时的默认施工范围：放在建筑右侧（间隔 regionGap 格），纵向按建筑中心对齐。
        /// 不覆盖建筑自身占格，否则船体甲板没地方铺；玩家可在 Window_Shipyard 里改。
        /// </summary>
        public ShipyardRegion CreateDefaultRegion()
        {
            if (parent == null) return new ShipyardRegion();
            int width = Math.Max(0, Props.regionWidth);
            int height = Math.Max(0, Props.regionHeight);
            int sizeX = parent.def?.size.x ?? 1;
            int sizeZ = parent.def?.size.z ?? 1;
            int minX = parent.Position.x + sizeX + Props.regionGap + Props.regionOffsetX;
            int minZ = parent.Position.z + sizeZ / 2 - height / 2 + Props.regionOffsetZ;
            return ShipyardRegion.FromRect(minX, minZ, width, height);
        }

        // ── 门面 API（供子模组/其他工作项调用，实际都落到 Manager）─────────

        public bool TryStartOrSubmit(out string reason)
        {
            ShipyardManager? manager = Manager;
            if (manager != null) return manager.TrySubmitOrder(shipyardId, out reason);
            reason = "PF_Shipyard_NoManager".Translate();
            return false;
        }

        public bool SetRegion(ShipyardRegion region, out string reason)
        {
            ShipyardManager? manager = Manager;
            if (manager != null) return manager.SetRegion(shipyardId, region, out reason);
            reason = "PF_Shipyard_NoManager".Translate();
            return false;
        }

        public bool ResetRegionToDefault(out string reason)
        {
            ShipyardManager? manager = Manager;
            if (manager != null) return manager.ResetRegionToDefault(shipyardId, out reason);
            reason = "PF_Shipyard_NoManager".Translate();
            return false;
        }

        // ── 显示/Gizmo ──────────────────────────────────────────────────

        public override string CompInspectStringExtra()
        {
            ShipyardRuntime? rt = Runtime;
            if (rt == null) return "";
            string kind = ShipyardText.FacilityKind(rt.layout.isPrefab ? ShipyardFacilityKind.Prefab : ShipyardFacilityKind.Core);
            ShipyardOrder? order = rt.order;
            if (order == null || (!order.started && !order.IsTerminal))
                return "PF_Shipyard_Inspect_Idle".Translate(kind);
            if (order.status == ShipyardOrderStatus.Cancelled)
                return "PF_Shipyard_Inspect_Cancelled".Translate(kind);
            if (order.status == ShipyardOrderStatus.Completed)
                return "PF_Shipyard_Inspect_Done".Translate(kind, order.craftName, order.craftId);
            string status = ShipyardText.OrderStatus(order.status);
            string progress = order.Progress01.ToString("P0", CultureInfo.InvariantCulture);
            return "PF_Shipyard_Inspect_Building".Translate(kind, status, progress, order.craftName, order.craftId);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            // 调试直生的建筑可能没有派系；只在明确非玩家派系时隐藏（与既有船内建筑 Gizmo 惯例一致）。
            if (parent.Faction != null && parent.Faction != Faction.OfPlayer) yield break;
            ShipyardManager? manager = Manager;
            if (manager == null) yield break;

            yield return new Command_Action
            {
                defaultLabel = "PF_Shipyard_Gizmo_Open".Translate(),
                defaultDesc = "PF_Shipyard_Gizmo_OpenDesc".Translate(),
                icon = TexCommand.Install,
                action = () => ShipyardWindowLauncher.Open(manager, shipyardId)
            };

            ShipyardRuntime? rt = manager.Get(shipyardId);
            if (rt != null && rt.IsBuilding)
            {
                yield return new Command_Toggle
                {
                    defaultLabel = (rt.order!.paused ? "PF_Shipyard_Resume" : "PF_Shipyard_Pause").Translate(),
                    defaultDesc = "PF_Shipyard_Gizmo_PauseDesc".Translate(),
                    icon = rt.order.paused ? TexCommand.FireAtWill : TexCommand.ClearPrioritizedWork,
                    isActive = () => rt.order != null && rt.order.paused,
                    toggleAction = () =>
                    {
                        if (rt.order == null) return;
                        if (rt.order.paused) manager.ResumeOrder(shipyardId, out _);
                        else manager.PauseOrder(shipyardId);
                    }
                };
            }
        }
    }

    /// <summary>船坞本地化的公共出口：Comp、Manager、Window 共用，避免同一枚举/能力出现多套文案。</summary>
    public static class ShipyardText
    {
        private static readonly ShipyardCapabilities[] CapabilityOrder =
        {
            ShipyardCapabilities.HullBuild, ShipyardCapabilities.InstallPart, ShipyardCapabilities.MaterialDelivery,
            ShipyardCapabilities.HeavyLift, ShipyardCapabilities.Automation, ShipyardCapabilities.Dock
        };

        public static string Capabilities(ShipyardCapabilities caps)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < CapabilityOrder.Length; i++)
            {
                ShipyardCapabilities cap = CapabilityOrder[i];
                if ((caps & cap) != cap) continue;
                if (sb.Length > 0) sb.Append(" / ");
                sb.Append(("PF_Shipyard_Cap_" + cap).Translate());
            }
            if (sb.Length == 0) return "PF_Shipyard_Cap_None".Translate();
            return sb.ToString();
        }

        public static string FacilityKind(ShipyardFacilityKind kind) => ("PF_Shipyard_FacilityKind_" + kind).Translate();

        public static string OrderStatus(ShipyardOrderStatus status) => ("PF_Shipyard_OrderStatus_" + status).Translate();

        public static string ItemStatus(ShipyardItemStatus status) => ("PF_Shipyard_ItemStatus_" + status).Translate();

        public static string CraftState(CraftState state) => ("PF_Shipyard_CraftState_" + state).Translate();

        /// <summary>失败原因：本地化失败码 + 共享核心给的细节文本（核心 message 目前仅中文，细节以它为准）。</summary>
        public static string Failure(ShipyardFailure? failure)
        {
            if (failure == null) return "";
            string code = ("PF_Shipyard_Failure_" + failure.code).Translate();
            return string.IsNullOrEmpty(failure.message) ? code : code + ": " + failure.message;
        }

        public static string FormatVector(NVec3 v)
            => string.Format(CultureInfo.InvariantCulture, "({0:0.#},{1:0.#},{2:0.#})", v.X, v.Y, v.Z);

        public static string FormatNumber(float value, string format = "0.##")
            => value.ToString(format, CultureInfo.InvariantCulture);
    }
}

namespace PioneerFramework.Ships
{
    /// <summary>Unity 世界坐标 → 纯核 System.Numerics 世界坐标的唯一换算口（X/Z 为地面，Y 为高度）。</summary>
    internal static class CompShipyardGeometry
    {
        public static NVec3 WorldPosition(Thing? thing)
        {
            if (thing == null) return default;
            UVec3 c = thing.TrueCenter();
            return new NVec3(c.x, c.y, c.z);
        }

        public static NVec3 Offset(NVec3 center, float x, float y, float z)
            => new(center.X + x, center.Y + y, center.Z + z);
    }
}
