using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>可见转运物属性（贴图/大小由 ThingDef 定；这里只声明 comp）。</summary>
    public class CompProperties_CraftTransportUnit : CompProperties
    {
        public CompProperties_CraftTransportUnit()
        {
            compClass = typeof(CompCraftTransportUnit);
        }
    }

    /// <summary>
    /// 可见转运物 Comp：承载 kit/rocket 的真实 Thing（不创建空 Map）。
    /// 由 GroundCraftService 按订单的 GroundTransportState 用 GenSpawn/DeSpawn 同步位置；
    /// 自身只持久化绑定信息（transportId/orderId/kitId），读档后由 service 按 transportId 重新关联。
    /// </summary>
    public class CompCraftTransportUnit : ThingComp
    {
        public int transportId = -1;
        public int orderId = -1;
        public int kitId = -1;
        public GroundCraftRole role = GroundCraftRole.Ship;
        public string cargoLabel = "";
        /// <summary>独立成品船籍（&gt;=0 时这份可见物就是该成品，不再是普通拆件 kit）。</summary>
        public int craftId = -1;
        /// <summary>独立成品记录 ID（GroundCraftProductService.ProductId）。</summary>
        public int productId = -1;

        public CompProperties_CraftTransportUnit Props => (CompProperties_CraftTransportUnit)props;

        public void Bind(GroundTransportState state)
        {
            if (state == null) return;
            transportId = state.transportId;
            orderId = state.orderId;
            kitId = state.kitId;
            role = state.role;
            cargoLabel = state.label ?? "";
        }

        public void BindProduct(int craftId, int productId, string label)
        {
            this.craftId = craftId;
            this.productId = productId;
            cargoLabel = label ?? "";
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref transportId, "groundTransportId", -1);
            Scribe_Values.Look(ref orderId, "groundTransportOrderId", -1);
            Scribe_Values.Look(ref kitId, "groundTransportKitId", -1);
            Scribe_Values.Look(ref role, "groundTransportRole", GroundCraftRole.Ship);
            Scribe_Values.Look(ref cargoLabel, "groundTransportLabel", "");
            Scribe_Values.Look(ref craftId, "groundTransportCraftId", -1);
            Scribe_Values.Look(ref productId, "groundTransportProductId", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) cargoLabel ??= "";
        }

        public override string CompInspectStringExtra()
        {
            GroundCraftService? service = GroundCraftService.Instance;
            GroundCraftOrder? order = service?.State.FindOrder(orderId);
            GroundCraftKit? kit = service?.State.FindKit(kitId);
            var sb = new System.Text.StringBuilder();
            if (craftId >= 0)
            {
                CraftRecord? record = CraftRegistry.Instance?.Get(craftId);
                sb.Append("独立成品：").Append(record?.name ?? ("#" + craftId));
                if (record != null) sb.Append($"（{CraftCapabilityRules.Describe(CraftCapabilityService.Evaluate(record).capabilities)}）");
                GroundCraftProductRecord? product = GroundCraftProductService.Instance?.FindByCraftId(craftId);
                if (product != null)
                {
                    sb.Append("\n待装位：").Append(product.DescribeState());
                    if (product.mapId == -1) sb.Append("｜等待腾出合法待装位（工位暂被占用）");
                    else sb.Append($"（{product.cellX},{product.cellZ}）");
                }
                return sb.ToString();
            }
            sb.Append($"转运物：{GroundCraftWork.RoleText(role)}");
            if (!string.IsNullOrEmpty(cargoLabel)) sb.Append($"「{cargoLabel}」");
            if (order != null)
            {
                sb.Append($"\n订单 #{order.orderId}：{GroundCraftWork.StageText(order.stage)}");
                GroundTransportState? tr = service!.State.FindTransport(transportId);
                if (tr != null && tr.plan != null)
                {
                    sb.Append($"\n进度 {tr.plan.Progress01:P0}（{tr.plan.Current} → {tr.plan.Goal}）");
                    if (tr.parked)
                    {
                        // S04 可见实物：停放实体（等待转运 / 总装完成待运 / 发射台待发射）在 inspect 中说明状态与等待原因。
                        if (order.stage == GroundOrderStage.AtLaunchPad) sb.Append("｜已停靠发射台，待发射");
                        else if (order.stage == GroundOrderStage.Cancelled || order.stage == GroundOrderStage.Failed)
                            sb.Append(order.stage == GroundOrderStage.Cancelled ? "｜停放（订单已取消，成品 kit 保留原位）" : "｜停放（订单失败，成品 kit 保留原位）");
                        else
                        {
                            sb.Append("｜停放等待转运");
                            if (!string.IsNullOrEmpty(order.waitingReason)) sb.Append($"（{order.waitingReason}）");
                        }
                    }
                    else sb.Append(tr.destination == GroundTransportDestination.FinalAssembly ? " → 总装设施" : " → 发射台");
                }
                if (order.paused) sb.Append("（已暂停）");
            }
            else if (kit != null)
            {
                sb.Append($"\nkit #{kit.kitId}：{kit.state}");
            }
            if (kit != null && kit.reuseApplied)
            {
                sb.Append($"\n整级复用：回收一级 #{kit.recoveredStageId}（复用 {kit.reuseReusedPartCount} 件，免工时 {kit.reuseWorkSaved:0.#}，缺 {kit.reuseMissingPartCount} 件）");
                if (!string.IsNullOrEmpty(kit.reuseSummary)) sb.Append($"\n{kit.reuseSummary}");
            }
            else if (!string.IsNullOrEmpty(kit?.reuseSummary))
            {
                sb.Append($"\n{kit!.reuseSummary}");
            }
            return sb.ToString();
        }
    }
}
