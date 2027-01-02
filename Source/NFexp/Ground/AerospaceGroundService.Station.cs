using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Launch;
using NFexp.Research;
using NFexp.UI;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using static NFexp.UI.FlightDesk;

namespace NFexp.Ground;

/// <summary>
/// T1 首站制造与运送：在既有装配中心/工位订单体系上增加两种意图。
/// · BuildCraft：PFL 独立成品施工（同一套报价/蓝图/完工回调）；完工后唯一成品 + 待装物 + 释放工位；
/// · TransportCraft：选择已完成核心舱与 L 设计，预留核心舱并在同一工位制造 L；发射/挂载/分离由 T2 接管。
/// </summary>
public sealed partial class AerospaceGroundService
{
    public const string ProductHolderPrefix = "nf-order:";

    public static string ProductHolder(GroundOrderRecord order) => ProductHolderPrefix + (order?.orderId ?? -1);

    public GroundCraftProductRecord? BoundProductOf(GroundOrderRecord? order)
        => order == null || order.payloadCraftId < 0 ? null : GroundCraftProductService.Instance?.FindByCraftId(order.payloadCraftId);

    /// <summary>可选成品（未消耗/未丢失；含已预留项），供装配中心 UI 与子模组查询。</summary>
    public List<GroundCraftProductRecord> GetAvailableProducts()
        => GroundCraftProductService.Instance?.GetAvailableProducts() ?? new List<GroundCraftProductRecord>();

    public List<GroundOrderRecord> StationOrdersForCenter(int mapId, int centerThingId, GroundOrderIntent intent)
    {
        var list = new List<GroundOrderRecord>();
        for (int i = 0; i < orders.Count; i++)
        {
            GroundOrderRecord o = orders[i];
            if (o == null || o.intent != intent || o.mapId != mapId || o.centerThingId != centerThingId) continue;
            list.Add(o);
        }
        return list;
    }

    /// <summary>在装配中心开一张“制造独立航天器”单：在选定工位制造固定核心舱，不提前造 C 船籍。</summary>
    public GroundOrderRecord? PlaceProductBuildOrder(Map? map, CompLaunchPad? pad, int centerThingId,
        string moduleDefName, string productName, RocketDesignSpec? design, string designId, out string reason)
    {
        reason = "";
        if (map == null || pad?.parent == null || pad.parent.Map != map) { reason = "地图或发射工位无效。"; return null; }
        if (pad.IsSimple) { reason = "首站核心舱必须使用运载火箭发射工位（普通轨道工位）制造；简易台只用于探空。"; return null; }
        if (design?.parts == null || design.parts.Count == 0) { reason = "首站固定模板为空；请检查 NFexp 内容 Def。"; return null; }
        CompRocketAssembler? assembler = pad.Assembler;
        if (assembler == null) { reason = "工位缺少 PFL 组装器组件。"; return null; }
        if (FindActiveOrderByPad(map.uniqueID, pad.parent.thingIDNumber) != null) { reason = "本工位已有进行中的订单；一台工位同时只接一单。"; return null; }
        if (pad.AwaitingFlight) { reason = T("AwaitFlight"); return null; }
        if (!assembler.CanEditDesign || assembler.HasAssemblyMaterials) { reason = "工位当前不能开始新订单（施工中/已完工/有待处理材料）。"; return null; }
        if (assembler.State == AssemblerState.Complete || assembler.State == AssemblerState.Launching) { reason = "工位上还有成品或正在倒计时；请先腾空工位。"; return null; }
        AerospaceProgram? program = AerospaceProgram.Instance;
        if (program == null) { reason = "缺少航天账本组件（AerospaceProgram）。"; return null; }
        if (!program.IsResearchOpen(AerospaceConstants.ResearchLogisticsHabitation))
        {
            ResearchProjectDef? rdef = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(AerospaceConstants.ResearchLogisticsHabitation);
            reason = T("ResearchLocked") + " · " + (rdef?.LabelCap.ToString() ?? T("Research"));
            return null;
        }
        CraftModuleDef? moduleDef = DefDatabase<CraftModuleDef>.GetNamedSilentFail(moduleDefName ?? "");
        if (moduleDef == null) { reason = $"缺少独立成品模块 Def：{moduleDefName}。"; return null; }
        if (moduleDef.category == CraftModuleCategory.Core)
        {
            if (!StationPreset.ModuleDefValid(out string moduleWhy)) { reason = moduleWhy; return null; }
            if (!StationPreset.MatchesCore(design)) { reason = "首站核心舱必须使用固定核心舱模板，不能套用其他试验箭设计。"; return null; }
            if (moduleDef.crewCapacity > 0.01f)
            {
                reason = "首站核心舱无图阶段禁止载客：核心模块 crewCapacity 必须为 0（站内床位在部署后的真实建筑提供）。";
                return null;
            }
        }
        ModuleDeploymentDecision layoutDecision = ModuleDeploymentRules.ValidateLayout(moduleDef.ToSpec().layout);
        if (!layoutDecision.allowed) { reason = "核心舱布局无效：" + layoutDecision.message; return null; }
        if (FlightDesignCheck.Issue(design, false, requirePayloadBay: false) is { } issue)
        {
            reason = T(issue);
            return null;
        }
        string name = string.IsNullOrWhiteSpace(productName)
            ? moduleDef.label + " #" + nextOrderId
            : productName.Trim();
        var request = new GroundCraftProductRequest
        {
            moduleDefName = moduleDefName,
            name = name,
            designId = string.IsNullOrWhiteSpace(designId) ? StationPreset.CoreDesignId : designId,
            designName = name,
            category = moduleDef.category,
            resultKind = CraftKind.Payload,
            factionId = Faction.OfPlayer?.loadID ?? -1,
            layoutVersion = 1,
            bindModule = true,
            preserveCraftBounds = true
        };
        CompRocketAssembler? previousSite = AuthorizedSite;
        bool started;
        try
        {
            AuthorizedSite = assembler;
            started = assembler.TryStartProductBuild(request, design, out string buildReason);
            if (!started) { reason = buildReason; return null; }
        }
        finally { AuthorizedSite = previousSite; }
        int orderId = nextOrderId++;
        var order = new GroundOrderRecord
        {
            orderId = orderId, mapId = map.uniqueID, padThingId = pad.parent.thingIDNumber, centerThingId = centerThingId,
            designId = request.designId, designName = name, missionKind = StationPreset.MissionBuildCore,
            phase = GroundOrderPhase.Building, autoFuel = false, createdTick = CurrentTick, lastReason = "施工中",
            intent = GroundOrderIntent.BuildCraft, productModuleDefName = moduleDefName,
            productBuildKey = assembler.ProductBuildKey
        };
        orders.Add(order);
        pad.SetOrderId(orderId);
        reason = $"订单 #{orderId} 已开工：制造独立航天器「{name}」。施工与材料只由本工位结算一次。";
        return order;
    }

    /// <summary>
    /// 在装配中心开一张“运送已有成品”单：预留已完成的核心舱 C，并在选定工位制造 L（设计来自既有 3D 设计/预设）。
    /// T1 只负责绑定与制造 L；T2 再执行挂载、发射与分离。
    /// </summary>
    public GroundOrderRecord? PlaceTransportOrder(Map? map, CompLaunchPad? pad, int centerThingId,
        RocketDesignSpec? launchVehicleDesign, string designId, string designName, int payloadCraftId, out string reason,
        bool autoDeploy = false, int mapWidth = 60, int mapHeight = 60, string deployName = "")
    {
        reason = "";
        if (map == null || pad?.parent == null || pad.parent.Map != map) { reason = "地图或发射工位无效。"; return null; }
        if (pad.IsSimple) { reason = "运送已成品的运载器必须使用运载火箭发射工位；简易台只用于探空。"; return null; }
        if (launchVehicleDesign?.parts == null || launchVehicleDesign.parts.Count == 0) { reason = "运载器设计为空；请先在装配中心选择或编辑 L 的设计。"; return null; }
        CompRocketAssembler? assembler = pad.Assembler;
        if (assembler == null) { reason = "工位缺少 PFL 组装器组件。"; return null; }
        if (FindActiveOrderByPad(map.uniqueID, pad.parent.thingIDNumber) != null) { reason = "本工位已有进行中的订单；一台工位同时只接一单。"; return null; }
        if (pad.AwaitingFlight) { reason = T("AwaitFlight"); return null; }
        if (!assembler.CanEditDesign || assembler.HasAssemblyMaterials) { reason = "工位当前不能开始新订单（施工中/已完工/有待处理材料）。"; return null; }
        if (assembler.State == AssemblerState.Complete || assembler.State == AssemblerState.Launching) { reason = "工位上还有成品或正在倒计时；请先腾空工位。"; return null; }
        if (FlightDesignCheck.Issue(launchVehicleDesign, false, requirePayloadBay: false) is { } designIssue)
        {
            reason = T(designIssue);
            return null;
        }
        AerospaceProgram? program = AerospaceProgram.Instance;
        if (program == null) { reason = "缺少航天账本组件（AerospaceProgram）。"; return null; }
        string requiredResearch = RequiredResearch(launchVehicleDesign);
        if (!program.IsResearchOpen(requiredResearch))
        {
            ResearchProjectDef? rdef = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(requiredResearch);
            reason = T("ResearchLocked") + " · " + (rdef?.LabelCap.ToString() ?? T("Research"));
            return null;
        }
        GroundCraftProductService? products = GroundCraftProductService.Instance;
        if (products == null) { reason = "缺少独立成品服务（GroundCraftProductService），无法绑定已完成航天器。"; return null; }
        CraftRecord? payloadCraft = CraftRegistry.Instance?.Get(payloadCraftId);
        if (payloadCraft == null) { reason = $"找不到待运送的成品 #{payloadCraftId}；请先在工位完成核心舱制造。"; return null; }
        if (payloadCraft.state != CraftState.Ready) { reason = $"待运送成品 #{payloadCraftId} 当前状态不可用（{payloadCraft.state}）。"; return null; }
        if (!StationPreset.IsCoreProduct(payloadCraft)) { reason = "所选成品不是可运送的首站核心舱（需已完工、未部署、绑定核心模块）。"; return null; }
        if (!StationCarrier.CheckDesign(map, launchVehicleDesign, payloadCraft, out reason)) return null;
        GroundCraftProductRecord? product = products.FindByCraftId(payloadCraftId);
        if (product == null) { reason = $"成品 #{payloadCraftId} 缺少成品记录，无法预留/绑定。"; return null; }
        if (product.state != GroundCraftProductState.Parked) { reason = "待运送成品尚未放到合法待装位；请先腾空工位附近空地并等待摆位。"; return null; }
        string holder = ProductHolderPrefix + nextOrderId;
        if (!products.TryReserve(payloadCraftId, holder, out string reserveWhy)) { reason = reserveWhy; return null; }
        RocketDesignSpec original = assembler.Design.Clone();
        CompRocketAssembler? previousSite = AuthorizedSite;
        bool started = false;
        try
        {
            FirstFlightPreset.ApplyInto(assembler.Design, launchVehicleDesign);
            AuthorizedSite = assembler;
            started = assembler.StartBuild(out string buildReason);
            if (!started) { reason = buildReason; return null; }
        }
        finally
        {
            AuthorizedSite = previousSite;
            if (!started)
            {
                FirstFlightPreset.ApplyInto(assembler.Design, original);
                products.Release(payloadCraftId, holder, out _);
            }
        }
        int orderId = nextOrderId++;
        var order = new GroundOrderRecord
        {
            orderId = orderId, mapId = map.uniqueID, padThingId = pad.parent.thingIDNumber, centerThingId = centerThingId,
            designId = designId ?? "", designName = string.IsNullOrWhiteSpace(designName) ? "运载器" : designName,
            missionKind = StationPreset.MissionTransportCore, phase = GroundOrderPhase.Building, autoFuel = true,
            createdTick = CurrentTick, lastReason = "运载器施工中；核心舱已预留待装位",
            intent = GroundOrderIntent.TransportCraft, payloadCraftId = payloadCraftId,
            autoDeploy = autoDeploy, deployMapWidth = mapWidth, deployMapHeight = mapHeight, deployName = deployName ?? ""
        };
        orders.Add(order);
        pad.SetOrderId(orderId);
        pad.Manifest?.TryResetForNextFlight(out _);
        reason = $"订单 #{orderId} 已开工：运送核心舱 #{payloadCraftId}（L 施工中；完成前不发射）。";
        return order;
    }

    /// <summary>BuildCraft 完工对账：以工位 ProductBuildKey 幂等查成品；交付后把订单收口为 ProductReady 并释放工位绑定。</summary>
    private bool SyncBuildOrder(GroundOrderRecord order, CompRocketAssembler assembler, CompLaunchPad pad, out string reason)
    {
        reason = "";
        GroundCraftProductService? products = GroundCraftProductService.Instance;
        GroundCraftProductRecord? product = products?.FindByBuildKey(order.productBuildKey);
        if (product == null && !string.IsNullOrEmpty(assembler.ProductBuildKey))
            product = products?.FindByBuildKey(assembler.ProductBuildKey);
        if (product != null)
        {
            order.productCraftId = product.craftId;
            if (product.state == GroundCraftProductState.Parked)
            {
                order.phase = GroundOrderPhase.ProductReady;
                order.lastReason = $"已完工并交付到待装位：{product.name} #{product.craftId}";
                if (pad.OrderId == order.orderId) pad.SetOrderId(-1);
                reason = order.lastReason;
                return true;
            }
            if (product.IsConsumed)
            {
                order.phase = GroundOrderPhase.Failed;
                order.lastReason = "独立成品已丢失或被消费，订单终止。";
                if (pad.OrderId == order.orderId) pad.SetOrderId(-1);
                reason = order.lastReason;
                return false;
            }
            order.phase = GroundOrderPhase.Building;
            order.lastReason = "成品已登记，等待合法待装位：请腾空工位附近空地（工位暂被占用）。";
            reason = order.lastReason;
            return false;
        }
        if (assembler.State == AssemblerState.Building)
        {
            order.phase = GroundOrderPhase.Building;
            order.lastReason = "施工中";
            reason = order.lastReason;
            return false;
        }
        if (assembler.State == AssemblerState.Idle || assembler.State == AssemblerState.Designing)
        {
            order.phase = GroundOrderPhase.Cancelled;
            order.lastReason = "工位施工已被取消（原版取消蓝图/框架，材料按原版退回）";
            if (pad.OrderId == order.orderId) pad.SetOrderId(-1);
            reason = order.lastReason;
            return false;
        }
        order.phase = GroundOrderPhase.Building;
        order.lastReason = "独立成品已完工，正在等待登记/待装位；若长时间不交付请检查日志提示。";
        reason = order.lastReason;
        return false;
    }

    /// <summary>取消/换箭：释放成品预留与工位，不销毁原成品。已完工的运载器实物不能借此取消。</summary>
    private bool CancelStationOrder(GroundOrderRecord order, out string reason)
    {
        reason = "";
        if (order.intent == GroundOrderIntent.BuildCraft)
        {
            if (order.phase == GroundOrderPhase.ProductReady) { reason = "独立成品已交付；不能再取消。"; return false; }
            if (order.phase is not (GroundOrderPhase.Ordered or GroundOrderPhase.Building)) { reason = "订单已结束，不能取消。"; return false; }
            GroundCraftProductRecord? product = GroundCraftProductService.Instance?.FindByBuildKey(order.productBuildKey);
            if (product != null)
            {
                reason = "独立成品已完工（等待合法待装位），不能取消；请清理工位附近空地让成品离开工位。";
                return false;
            }
            CompLaunchPad? pad = PadOf(order);
            CompRocketAssembler? assembler = pad?.Assembler;
            if (assembler?.IsProductBuild == true)
            {
                if (!assembler.CancelProductBuild(out string cancelWhy)) { reason = cancelWhy; return false; }
            }
            else if (assembler?.State == AssemblerState.Building)
            {
                assembler.CancelBuild();
            }
            order.StopCargo();
            order.StopFuel();
            order.service.Disconnect();
            order.phase = GroundOrderPhase.Cancelled;
            order.lastReason = "独立成品施工已取消（未耗材料按原版规则退回）";
            if (pad != null && pad.OrderId == order.orderId) pad.SetOrderId(-1);
            reason = order.lastReason;
            return true;
        }
        if (order.intent == GroundOrderIntent.TransportCraft)
        {
            if (order.phase == GroundOrderPhase.Countdown)
            {
                LaunchCoordinator.CancelCountdown(order.orderId, "取消运送订单");
                order.phase = GroundOrderPhase.Built;
                order.lastReason = "倒计时已取消；成品预留与运载器保留";
                reason = order.lastReason;
                return true;
            }
            if (order.phase is not (GroundOrderPhase.Ordered or GroundOrderPhase.Building))
            {
                reason = order.phase == GroundOrderPhase.Built
                    ? "运载器已完工；请等待装配/发射，不能取消已完工实物。"
                    : "订单已结束，不能取消。";
                return false;
            }
            CompLaunchPad? pad = PadOf(order);
            CompRocketAssembler? assembler = pad?.Assembler;
            if (assembler?.State == AssemblerState.Complete)
            {
                reason = "运载器已完工；请等待装配/发射，不能取消已完工实物。";
                return false;
            }
            if (assembler?.State == AssemblerState.Building) assembler.CancelBuild();
            order.StopCargo();
            order.StopFuel();
            order.service.Disconnect();
            order.phase = GroundOrderPhase.Cancelled;
            order.lastReason = "运送任务已取消（未耗材料按原版规则退回；核心舱保留待装位，可再次选择）";
            if (pad != null && pad.OrderId == order.orderId) pad.SetOrderId(-1);
            ReleaseStationReservation(order);
            reason = order.lastReason;
            return true;
        }
        reason = "非站点订单不能走站点取消入口。";
        return false;
    }

    /// <summary>释放运送订单对核心舱的预留；只改成品预留字段，不动船籍、不毁原物。</summary>
    private static void ReleaseStationReservation(GroundOrderRecord? order)
    {
        if (order == null || order.payloadCraftId < 0) return;
        GroundCraftProductService? products = GroundCraftProductService.Instance;
        if (products == null) return;
        if (!products.Release(order.payloadCraftId, ProductHolder(order), out string why) && Prefs.DevMode)
            Log.Warning("[NFexp·站点] 释放成品预留失败：" + why);
    }
}
