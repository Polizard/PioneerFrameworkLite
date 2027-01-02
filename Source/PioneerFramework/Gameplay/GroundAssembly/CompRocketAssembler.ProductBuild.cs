using System;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework.GroundAssembly;

/// <summary>
/// 独立成品完工去向（T1）：同一套 CompRocketAssembler 的报价、原版蓝图/框架和完工回调，
/// 但完工后不留在工位等待发射，而是交付一条可选择的真实 CraftRecord + 可见待装物，并释放工位。
/// 完工键 = 工位 ThingID + 开工时的 buildOrderVersion；同一回调重放/读档重试只会命中同一成品。
/// </summary>
public partial class CompRocketAssembler
{
    private GroundCraftProductRequest? productRequest;
    private int productBuildVersion;
    private bool productDeliveryWarned;

    /// <summary>当前工位的独立成品请求；null = 普通整箭/试验订单。</summary>
    public GroundCraftProductRequest? ProductRequest => productRequest;

    public bool IsProductBuild => productRequest != null;

    /// <summary>是否已完工但成品仍在等待合法待装位（工位因此仍被占用）。</summary>
    public bool IsAwaitingProductPlacement => productRequest != null && state == AssemblerState.Complete;

    /// <summary>稳定完工键（同一次开工在重放/读档后保持一致）。</summary>
    public string ProductBuildKey => $"pad:{parent?.thingIDNumber ?? -1}:order:{productBuildVersion}";

    /// <summary>
    /// 以指定外部件设计开工制造独立成品。只在实际完工时登记船籍；失败恢复原设计并清除请求。
    /// NFexp 等子模组在调用前需按自身建筑规则授权（如 AuthorizedSite）。
    /// </summary>
    public bool TryStartProductBuild(GroundCraftProductRequest? request, RocketDesignSpec? productDesign, out string reason)
    {
        reason = "";
        if (request == null) { reason = "缺少独立成品请求。"; return false; }
        if (productDesign?.parts == null || productDesign.parts.Count == 0) { reason = "独立成品设计为空。"; return false; }
        if (state == AssemblerState.Building) { reason = "工位已在施工中。"; return false; }
        if (state == AssemblerState.Complete) { reason = "工位上已有完工成品；请先交付并腾空工位。"; return false; }
        if (state == AssemblerState.Launching) { reason = "工位正在倒计时，不能开工。"; return false; }
        if (!CanEditDesign || HasHeldMaterials) { reason = "PF_AssemblyOrderUnavailable".Translate(); return false; }

        RocketDesignSpec previous = Design;
        GroundCraftProductRequest? previousRequest = productRequest;
        int previousVersion = productBuildVersion;
        design = productDesign.Clone();
        productRequest = request.Clone();
        productBuildVersion = 0;
        productDeliveryWarned = false;
        bool started = false;
        try
        {
            started = StartBuild(out reason);
            if (started)
            {
                productBuildVersion = buildOrderVersion;
                return true;
            }
        }
        finally
        {
            if (!started)
            {
                design = previous;
                productRequest = previousRequest;
                productBuildVersion = previousVersion;
                productDeliveryWarned = false;
            }
        }
        return false;
    }

    /// <summary>取消尚未完工的独立成品订单（原版蓝图/框架与材料按原规则退回）。已完工成品不可取消。</summary>
    public bool CancelProductBuild(out string reason)
    {
        reason = "";
        if (productRequest == null) { reason = "当前不是独立成品订单。"; return false; }
        if (state == AssemblerState.Complete)
        {
            reason = "独立成品已完工，不能取消；请清理待装位让成品离开工位。";
            return false;
        }
        if (state != AssemblerState.Building)
        {
            reason = "当前状态没有可取消的施工。";
            return false;
        }
        CancelBuild();
        ClearProductRequest();
        reason = "独立成品施工已取消（未耗材料按原版规则退回）。";
        return true;
    }

    private void ClearProductRequest()
    {
        productRequest = null;
        productBuildVersion = 0;
        productDeliveryWarned = false;
    }

    private void ExposeProductBuild()
    {
        Scribe_Deep.Look(ref productRequest, "assemblerProductRequest");
        Scribe_Values.Look(ref productBuildVersion, "assemblerProductBuildVersion", 0);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            productDeliveryWarned = false;
            if (productRequest == null) productBuildVersion = 0;
        }
    }

    /// <summary>
    /// 完工分支：登记/重放唯一成品并尝试摆到待装位。
    /// 摆位失败时保留工位上的完成品与请求，等玩家腾空后由 CompTick 重试；绝不重复造第二艘。
    /// </summary>
    private bool TryFinalizeProductBuild()
    {
        if (productRequest == null) return false;
        GroundCraftProductService? service = GroundCraftProductService.Instance;
        if (service == null)
        {
            if (!productDeliveryWarned && parent?.Spawned == true)
            {
                productDeliveryWarned = true;
                Messages.Message($"{parent.LabelShort}：缺少 GroundCraftProductService，无法交付独立成品。", MessageTypeDefOf.RejectInput, false);
            }
            return false;
        }
        CraftProductResult result = service.CompleteBuild(productRequest, Design, ProductBuildKey);
        if (!result.success)
        {
            reasonFailure(result.message);
            return false;
        }
        GroundCraftProductRecord? product = result.product ?? service.FindByBuildKey(ProductBuildKey);
        if (product == null)
        {
            reasonFailure("成品登记返回成功但找不到成品记录。");
            return false;
        }
        Map? map = parent?.Spawned == true ? parent.Map : null;
        IntVec3 origin = parent?.Spawned == true ? parent.OccupiedRect().CenterCell : IntVec3.Invalid;
        if (!service.TryDeliverProduct(product.productId, map, origin, out string deliverReason))
        {
            reasonFailure(deliverReason);
            return false;
        }
        // 成品已由可见待装物承载：销毁工位上的完工火箭外观，释放工位与请求。
        RemoveNativeSite(DestroyMode.Vanish);
        ClearProductRequest();
        state = AssemblerState.Idle;
        workDone = 0;
        workRequired = 0;
        ResetMaterialOrder();
        if (parent?.Spawned == true)
        {
            Messages.Message($"{parent.LabelShort}：独立成品「{product.name}」已交付到待装位（成品 #{product.craftId}），工位已腾空。", MessageTypeDefOf.TaskCompletion, false);
        }
        return true;

        void reasonFailure(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) message = "成品交付失败。";
            if (!productDeliveryWarned && parent?.Spawned == true)
            {
                productDeliveryWarned = true;
                Messages.Message($"{parent.LabelShort}：独立成品已完工，但{message}", MessageTypeDefOf.NeutralEvent, false);
            }
        }
    }
}
