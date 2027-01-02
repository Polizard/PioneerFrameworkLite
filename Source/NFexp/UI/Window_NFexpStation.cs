using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;
using static NFexp.UI.FlightDesk;

namespace NFexp.UI;

/// <summary>T9 站点补给规划行（按单船罐实例汇总，不退回整组求和）。</summary>
public sealed class StationSupplyLine
{
    public int donorCraftId = -1;
    public int receiverCraftId = -1;
    public string donorName = "";
    public string receiverName = "";
    public string title = "";
    public string levels = "";
    public double donorFuelKg;
    public double donorCapacityKg;
    public double receiverFuelKg;
    public double receiverCapacityKg;
    public double amountKg;
}

/// <summary>T9 站点受阻订单行（只展示，不建立第二套工作调度）。</summary>
public sealed class StationOrderLine
{
    public int orderId = -1;
    public string title = "";
    public string phase = "";
    public string reason = "";
}

/// <summary>T9 人员轮换摘要行（船内真实容纳舱 vs 站内真实对象）。</summary>
public sealed class StationRotationLine
{
    public string relationId = "";
    public string title = "";
    public int shipCrew;
    public int shipSeats;
    public int stationCrew;
    public bool stationKnown;
}

/// <summary>
/// T9 日常运行只读辅助：剩余口位、待补给量、人员轮换摘要、受阻订单与返航候选。
/// 执行仍走现有系统（CraftDockingService / DockingSupplyService / CraftTransferService），
/// 不新建工人调度，不改 T6 船站交接。
/// </summary>
public static class StationOperations
{
    public static int FreePortCount(CraftRecord? station)
    {
        if (station == null) return -1;
        List<CraftDockPortState> ports = CraftDockingService.GetPortStates(station);
        int free = 0;
        for (int i = 0; i < ports.Count; i++) if (ports[i] != null && ports[i].available) free++;
        return free;
    }

    /// <summary>逐口状态行：口 ID + 空闲 / 被哪艘船占用 / 预留中（剩余口位由真实端口占用计算）。</summary>
    public static List<string> PortLines(CraftRecord? station)
    {
        var lines = new List<string>();
        if (station == null) return lines;
        List<CraftDockPortState> ports = CraftDockingService.GetPortStates(station);
        for (int i = 0; i < ports.Count; i++)
        {
            CraftDockPortState p = ports[i];
            if (p == null || p.port == null) continue;
            string state;
            if (p.available) state = T("StationPortFree");
            else if (p.occupiedByCraftId >= 0)
            {
                CraftRecord? occupied = CraftRegistry.Instance?.Get(p.occupiedByCraftId);
                state = T("StationPortOccupied") + (occupied != null && !string.IsNullOrWhiteSpace(occupied.name) ? " " + occupied.name : " #" + p.occupiedByCraftId);
            }
            else if (!string.IsNullOrEmpty(p.reservedOperationId)) state = T("StationPortReserved");
            else state = T("StationPortReserved");
            lines.Add((p.port.portId ?? "") + " · " + state);
        }
        return lines;
    }

    /// <summary>
    /// 待补给量：按供体/受体各自的真实罐实例（T5 TankTotalsForCraft）与 PlanTransferKg 计算本次可转 kg。
    /// 同组第三艘船的油不计入；缺实体/参数为 0（不退回整组求和）。
    /// </summary>
    public static StationSupplyLine SupplyLine(SpaceGameComp? space, CraftRecord? donor, CraftRecord? receiver)
    {
        var line = new StationSupplyLine();
        if (donor != null) { line.donorCraftId = donor.craftId; line.donorName = string.IsNullOrWhiteSpace(donor.name) ? "#" + donor.craftId : donor.name; }
        if (receiver != null) { line.receiverCraftId = receiver.craftId; line.receiverName = string.IsNullOrWhiteSpace(receiver.name) ? "#" + receiver.craftId : receiver.name; }
        line.title = line.donorName + " → " + line.receiverName;
        if (space == null || donor == null || receiver == null || donor.craftId == receiver.craftId) return line;
        DockingSupplyService.TankTotalsForCraft(space, donor, out double donorFuel, out double donorCap);
        DockingSupplyService.TankTotalsForCraft(space, receiver, out double receiverFuel, out double receiverCap);
        line.donorFuelKg = donorFuel;
        line.donorCapacityKg = donorCap;
        line.receiverFuelKg = receiverFuel;
        line.receiverCapacityKg = receiverCap;
        line.amountKg = DockingSupplyService.PlanTransferKg(donorFuel, donorCap, receiverFuel, receiverCap, DockingSupplyService.DefaultTransferKg);
        line.levels = $"{donorFuel / 1000.0:0.##}/{donorCap / 1000.0:0.##} t → {receiverFuel / 1000.0:0.##}/{receiverCap / 1000.0:0.##} t";
        return line;
    }

    /// <summary>
    /// 受阻订单判定（仅展示分组，不参与任何调度）：非终结、原因非正常进度词且含等待/缺料/阻塞等标记。
    /// </summary>
    public static bool IsBlockedOrder(GroundOrderRecord? order)
    {
        if (order == null || order.IsTerminal) return false;
        if (order.phase is GroundOrderPhase.Failed or GroundOrderPhase.Cancelled) return false;
        string reason = order.lastReason ?? "";
        if (string.IsNullOrWhiteSpace(reason)) return false;
        if (reason == "施工中" || reason == "就绪" || reason == "运载器施工中；核心舱已预留待装位") return false;
        if (reason.StartsWith("已完工：等待装载", StringComparison.Ordinal) || reason.StartsWith("已离台", StringComparison.Ordinal)) return false;
        string[] markers = { "等待", "阻塞", "受阻", "缺", "无法", "不能", "不可用", "未", "失败", "暂停", "异常", "请" };
        for (int i = 0; i < markers.Length; i++)
            if (reason.IndexOf(markers[i], StringComparison.Ordinal) >= 0) return true;
        return false;
    }

    public static List<StationOrderLine> BlockedOrders(IEnumerable<GroundOrderRecord?>? orders)
    {
        var list = new List<StationOrderLine>();
        if (orders == null) return list;
        foreach (GroundOrderRecord? order in orders)
        {
            if (!IsBlockedOrder(order)) continue;
            list.Add(new StationOrderLine
            {
                orderId = order!.orderId,
                title = "#" + order.orderId + " · " + (string.IsNullOrWhiteSpace(order.designName) ? T("Vehicle") : order.designName),
                phase = Stage(order),
                reason = order.lastReason ?? ""
            });
        }
        list.Sort((a, b) => a.orderId.CompareTo(b.orderId));
        return list;
    }

    /// <summary>人员轮换摘要：船内真实容纳舱 Pawn 数/座位数；站内对象仅在站图已加载时读取（否则显式未知）。</summary>
    public static StationRotationLine Rotation(CraftRecord? station, CraftRecord? ship, string relationId)
    {
        var line = new StationRotationLine
        {
            relationId = relationId ?? "",
            title = (ship == null ? T("Gone") : (string.IsNullOrWhiteSpace(ship.name) ? T("Vehicle") + " #" + ship.craftId : ship.name)) + " ↔ " + (station == null ? T("Gone") : (string.IsNullOrWhiteSpace(station.name) ? T("Vehicle") + " #" + station.craftId : station.name))
        };
        CraftCrewContainmentService? containment = CraftCrewContainmentService.Instance;
        if (containment != null && ship != null && containment.FindHold(ship.craftId) != null)
        {
            CrewContainmentStatus status = containment.GetStatus(ship.craftId); // 同步真实座位容量后的只读快照
            line.shipCrew = status.occupantPawns;
            line.shipSeats = Math.Max(0, status.capacity);
        }
        if (station != null && station.mapId >= 0)
        {
            List<Thing> objects = DockTransferPlanner.ListStationObjects(station, out string error);
            if (string.IsNullOrEmpty(error))
            {
                line.stationKnown = true;
                for (int i = 0; i < objects.Count; i++) if (objects[i] is Pawn) line.stationCrew++;
            }
        }
        return line;
    }

    public static List<Pawn> ShipPawns(int craftId)
    {
        var list = new List<Pawn>();
        CraftCrewHold? hold = CraftCrewContainmentService.Instance?.FindHold(craftId);
        if (hold?.contents == null) return list;
        foreach (Thing t in hold.contents) if (t is Pawn pawn) list.Add(pawn);
        return list;
    }

    public static List<Pawn> StationPawns(CraftRecord? station, out string error)
    {
        var list = new List<Pawn>();
        error = "";
        if (station == null) { error = T("Gone"); return list; }
        List<Thing> objects = DockTransferPlanner.ListStationObjects(station, out error);
        if (!string.IsNullOrEmpty(error)) return list;
        for (int i = 0; i < objects.Count; i++) if (objects[i] is Pawn pawn) list.Add(pawn);
        return list;
    }

    /// <summary>人员轮换执行：沿用 T6 CraftTransferService（不新建交接逻辑）；只转同一名真实 Pawn。失败返回原因，不改对象。</summary>
    public static bool RotatePawn(CraftDockRelation? relation, CraftRecord? source, CraftRecord? target, Pawn? pawn, out string error)
    {
        error = "";
        if (relation == null || source == null || target == null || pawn == null) { error = "人员轮换参数不完整。"; return false; }
        if (!CraftDockingService.ValidateDockedRelation(relation, out string validWhy)) { error = "停靠关系无效：" + validWhy; return false; }
        if (!DockTransferPlanner.TryBuildRequest(relation, source.craftId, target.craftId, out CraftTransferRequest? request, out string reqError) || request == null)
        {
            error = "人员轮换请求无法建立：" + reqError;
            return false;
        }
        CraftTransferResult result = CraftTransferService.TryTransfer(request, new List<CraftTransferLine> { new() { thing = pawn, count = 1 } });
        if (!result.success) { error = string.IsNullOrEmpty(result.message) ? T("TransferBlocked") : result.message; return false; }
        return true;
    }

    /// <summary>补给执行：沿用 T5 关系化补给（旧试验关系保留旧去重键；正式关系按本次 operationId 只结算一次）。</summary>
    public static bool DeliverSupply(CraftDockRelation? relation, CraftRecord? from, CraftRecord? to, double amountKg, string operationId, out string error)
    {
        error = "";
        if (relation == null || from == null || to == null || !(amountKg > 1.0) || string.IsNullOrWhiteSpace(operationId))
        {
            error = "补给的船/数量/操作号无效。";
            return false;
        }
        if (!DockingSupplyService.InContactForRelation(from, to, relation)) { error = T("TooFar"); return false; }
        if (DockingSupplyService.IsLegacyExperimentRelation(relation))
            return DockingSupplyService.TryDeliver(from.craftId, to.craftId, amountKg, out error, true);
        return DockingSupplyService.TryDeliverOnRelation(relation.relationId, from.craftId, to.craftId, amountKg, true, operationId, out error);
    }

    /// <summary>返航候选：玩家所属、无独立地图、真实在轨且编队活跃的船（含已停靠，便于分离前展示原因）；站体/在建不在列。</summary>
    public static List<CraftRecord> ReturnCandidates(int playerFactionId)
    {
        var list = new List<CraftRecord>();
        CraftRegistry? registry = CraftRegistry.Instance;
        SpaceGameComp? space = Current.Game?.GetComponent<SpaceGameComp>();
        if (registry == null || space == null || playerFactionId < 0) return list;
        foreach (CraftRecord craft in registry.Crafts)
        {
            if (craft == null || craft.craftId < 0 || craft.mapId >= 0) continue;
            if (craft.kind == CraftKind.Station || craft.isBaseCraft) continue;
            if (craft.state is CraftState.Destroyed or CraftState.Merged or CraftState.Designing or CraftState.UnderConstruction or CraftState.Landed) continue;
            if (craft.factionId != playerFactionId) continue;
            if (craft.groupId < 0 || craft.entityId < 0) continue;
            if (space.GetGroupById(craft.groupId) is not { IsActive: true }) continue;
            SpaceEntity? entity = space.GetEntityById(craft.entityId);
            if (entity == null || entity.GroupId != craft.groupId) continue;
            list.Add(craft);
        }
        list.Sort((a, b) => a.craftId.CompareTo(b.craftId));
        return list;
    }

    /// <summary>当前地图的基准站体（仅 UI 入口用；严格按 SpaceMapComp 归属实体或基准船籍解析）。</summary>
    public static CraftRecord? StationCraftForMap(Map? map)
    {
        if (map == null) return null;
        CraftRegistry? registry = CraftRegistry.Instance;
        if (registry == null) return null;
        SpaceMapComp? mapComp = map.GetComponent<SpaceMapComp>();
        int owner = mapComp != null ? mapComp.ownerEntityId : -1;
        CraftRecord? baseCraft = null;
        for (int i = 0; i < registry.Crafts.Count; i++)
        {
            CraftRecord c = registry.Crafts[i];
            if (c == null || c.mapId != map.uniqueID) continue;
            if (owner >= 0 && c.entityId == owner) return c;
            if (c.isBaseCraft && baseCraft == null) baseCraft = c;
        }
        return baseCraft;
    }
}

/// <summary>T9 世界地图编队面板入口：已部署站体提供“站点运行”窗口（剩余口位/补给/轮换/返航/受阻订单）。</summary>
public sealed class StationOperationsPanelAction : ISpaceGroupPanelAction
{
    public const string ActionId = "nfexp.station-operations";
    public string Id => ActionId;
    public int Order => 95;

    public bool TryGetButton(SpaceGroupPanelActionContext context, out string label, out string tooltip)
    {
        label = "";
        tooltip = "";
        if (FindStation(context) < 0) return false;
        label = T("StationOps");
        tooltip = T("StationOpsTip");
        return true;
    }

    public SpaceGroupPanelActionResult Execute(SpaceGroupPanelActionContext context)
    {
        int craftId = FindStation(context);
        if (craftId < 0) return SpaceGroupPanelActionResult.Fail(T("StationGone"));
        Find.WindowStack.Add(new Window_NFexpStation(craftId));
        return SpaceGroupPanelActionResult.Ok("");
    }

    public static int FindStation(SpaceGroupPanelActionContext? context)
    {
        if (context == null || context.groupId < 0) return -1;
        CraftRegistry? registry = CraftRegistry.Instance;
        if (registry == null) return -1;
        for (int i = 0; i < registry.Crafts.Count; i++)
        {
            CraftRecord c = registry.Crafts[i];
            if (c == null || c.craftId < 0 || c.mapId < 0 || c.groupId != context.groupId) continue;
            if (c.kind == CraftKind.Station || c.isBaseCraft) return c.craftId;
        }
        return -1;
    }
}

public static class StationOperationsRules
{
    public static void EnsureRegistered()
    {
        if (SpaceGroupPanelActionRegistry.Find(StationOperationsPanelAction.ActionId) != null) return;
        if (!SpaceGroupPanelActionRegistry.Register(new StationOperationsPanelAction(), out string error))
            Log.ErrorOnce("[NFexp] 站点运行入口注册失败：" + error, 0x4E465439);
    }
}

/// <summary>
/// T9 站点运行窗口（不新建独立工人调度）：把人员轮换、待补给量、剩余口位、受阻订单与安全返航放回站点界面。
/// 所有执行都调用现有公开服务（CraftDockingService / DockingSupplyService / CraftTransferService / TransportReturnService）。
/// </summary>
public sealed class Window_NFexpStation : Window
{
    private readonly int stationCraftId;
    private Vector2 scroll;
    private string rotationRelationId = "";
    private int supplySeq;
    private string note = "";
    private static readonly Color Accent = new(0.49f, 0.86f, 0.84f);
    private static readonly Color Warn = new(1f, 0.77f, 0.44f);
    private static readonly Color Muted = new(0.78f, 0.82f, 0.86f);

    public override Vector2 InitialSize => new(Mathf.Min(760f, Verse.UI.screenWidth - 30f), Mathf.Min(680f, Verse.UI.screenHeight - 34f));

    public Window_NFexpStation(int stationCraftId)
    {
        this.stationCraftId = stationCraftId;
        closeOnAccept = false;
        closeOnCancel = true;
        doCloseX = true;
        forcePause = false;
        draggable = true;
        absorbInputAroundWindow = true;
    }

    private static void Label(ref float y, float width, string text, Color color, float height = 24f)
    {
        var oldColor = GUI.color;
        var oldAnchor = Text.Anchor;
        Text.Anchor = TextAnchor.UpperLeft;
        GUI.color = color;
        float h = Mathf.Max(height, Text.CalcHeight(text, width - 16f) + 2f);
        Widgets.Label(new Rect(8f, y, width - 16f, h), text);
        GUI.color = oldColor;
        Text.Anchor = oldAnchor;
        y += h + 2f;
    }

    private static bool Button(ref float y, float width, string text, bool enabled = true)
    {
        const float h = 28f;
        bool clicked = Widgets.ButtonText(new Rect(8f, y, Mathf.Min(width - 16f, 260f), h), text, true, true, enabled);
        y += h + 4f;
        return clicked && enabled;
    }

    private void Confirm(string prompt, Action yes, bool destructive = false)
    {
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(prompt, yes, destructive));
    }

    public override void DoWindowContents(Rect r)
    {
        CraftRecord? station = CraftRegistry.Instance?.Get(stationCraftId);
        var font = Text.Font;
        var anchor = Text.Anchor;
        bool wrap = Text.WordWrap;
        var color = GUI.color;
        try
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.WordWrap = true;
            float width = r.width - 22f;
            Widgets.Label(new Rect(8f, 4f, r.width - 120f, 34f), (station == null ? T("StationGone") : (string.IsNullOrWhiteSpace(station.name) ? T("StationOps") : station.name)) + " · " + T("StationOps"));
            if (Widgets.ButtonText(new Rect(r.width - 110f, 4f, 100f, 30f), T("Close"))) { Close(); return; }
            var outer = new Rect(0f, 42f, r.width, r.height - 48f);
            float contentHeight = 1600f;
            Widgets.BeginScrollView(outer, ref scroll, new Rect(0f, 0f, width, contentHeight));
            try
            {
                float y = 0f;
                if (station == null)
                {
                    Label(ref y, width, T("StationGone"), Warn);
                }
                else
                {
                    var service = AerospaceGroundService.Instance;
                    SpaceGameComp? space = Current.Game?.GetComponent<SpaceGameComp>();
                    DrawPorts(ref y, width, station);
                    DrawDocked(ref y, width, station, space);
                    DrawReturns(ref y, width);
                    DrawBlockedOrders(ref y, width, service);
                    if (!string.IsNullOrEmpty(note)) Label(ref y, width, note, Warn);
                }
            }
            finally { Widgets.EndScrollView(); }
        }
        finally
        {
            Text.Font = font;
            Text.Anchor = anchor;
            Text.WordWrap = wrap;
            GUI.color = color;
        }
    }

    private void DrawPorts(ref float y, float width, CraftRecord station)
    {
        Label(ref y, width, "── " + T("StationFreePorts") + "：" + StationOperations.FreePortCount(station) + " ──", Accent, 26f);
        List<string> ports = StationOperations.PortLines(station);
        if (ports.Count == 0) Label(ref y, width, T("NoDockingPort"), Warn);
        foreach (string p in ports) Label(ref y, width, "  · " + p, Muted);
        y += 6f;
    }

    private void DrawDocked(ref float y, float width, CraftRecord station, SpaceGameComp? space)
    {
        List<DockedRelationEntry> entries = Window_NFexpLaunch.DockedRelationEntries()
            .Where(e => e.host.craftId == station.craftId || e.visitor.craftId == station.craftId).ToList();
        Label(ref y, width, "── " + T("StationDocked") + " ──", Accent, 26f);
        if (entries.Count == 0)
        {
            Label(ref y, width, T("StationNoDocked"), Muted);
            y += 6f;
            return;
        }
        foreach (DockedRelationEntry entry in entries)
        {
            CraftRecord host = entry.host;
            CraftRecord visitor = entry.visitor;
            CraftDockRelation rel = entry.relation;
            CraftRecord other = host.craftId == station.craftId ? visitor : host;
            Label(ref y, width, (string.IsNullOrWhiteSpace(host.name) ? "#" + host.craftId : host.name) + " [" + rel.hostPortId + "] ↔ " + (string.IsNullOrWhiteSpace(visitor.name) ? "#" + visitor.craftId : visitor.name) + " [" + rel.visitorPortId + "]", Color.white);
            Label(ref y, width, "  " + (rel.mode == DockMode.Traversable ? T("TraversableDock") : T("MechanicalDock")) + " · " + rel.relationId + " · " + T("StationStandby"), Muted);

            // 待补给量（双向，按真实单船罐实例；不抽同组其它船）。
            if (space != null && (CraftDockingService.GetRelationCapabilities(rel) & DockTransferCapabilities.Fuel) != 0)
            {
                DrawSupplyDirection(ref y, width, space, rel, host, other);
                DrawSupplyDirection(ref y, width, space, rel, other, host);
            }
            else Label(ref y, width, "  " + T("NoFuelPort"), Muted);

            // 人员轮换摘要 + 入口。
            StationRotationLine line = StationOperations.Rotation(station, other, rel.relationId);
            string stationPart = line.stationKnown ? line.stationCrew.ToString() : T("Unknown");
            Label(ref y, width, "  " + T("StationTransferCrew") + "：" + T("StationShipCrew") + " " + line.shipCrew + "/" + line.shipSeats + " · " + T("StationStationCrew") + " " + stationPart, Muted);
            bool selected = string.Equals(rotationRelationId, rel.relationId, StringComparison.Ordinal);
            if (Button(ref y, width, selected ? T("Hide") : T("StationTransferCrew"), true))
                rotationRelationId = selected ? "" : rel.relationId;
            if (selected) DrawRotation(ref y, width, station, other, rel);

            // 单船离站（只解除这一条关系；T6 交接仍由系统执行）。
            if (Button(ref y, width, T("StationUndock"), true))
            {
                string title = host.name + " ↔ " + visitor.name;
                Confirm(T("StationUndockConfirm") + "\n" + title, () =>
                {
                    CraftDockResult sep = CraftDockingService.UndockRelation(rel.relationId, visitor.craftId);
                    if (!sep.success) note = string.IsNullOrEmpty(sep.message) ? T("PairChanged") : sep.message;
                    else { note = ""; rotationRelationId = ""; }
                }, true);
            }
            y += 8f;
        }
    }

    private void DrawSupplyDirection(ref float y, float width, SpaceGameComp space, CraftDockRelation rel, CraftRecord from, CraftRecord to)
    {
        StationSupplyLine line = StationOperations.SupplyLine(space, from, to);
        bool near = DockingSupplyService.InContactForRelation(from, to, rel);
        string text = "  " + T("StationSupply") + " " + line.title + "：" + line.levels + " → " + line.amountKg.ToString("0.#") + " kg" + (near ? "" : "（" + T("TooFar") + "）");
        Label(ref y, width, text, near ? Muted : Warn);
        if (near && line.amountKg > 1.0 && Button(ref y, width, F("StationSupplyBtn", line.amountKg.ToString("0.#")), true))
        {
            double amount = line.amountKg;
            string op = "stationops:" + rel.relationId + ":" + (Find.TickManager?.TicksGame ?? 0) + ":" + (++supplySeq);
            if (!StationOperations.DeliverSupply(rel, from, to, amount, op, out string why))
                note = string.IsNullOrEmpty(why) ? T("PairChanged") : why;
            else note = "";
        }
    }

    private void DrawRotation(ref float y, float width, CraftRecord station, CraftRecord ship, CraftDockRelation rel)
    {
        List<Pawn> shipPawns = StationOperations.ShipPawns(ship.craftId);
        Label(ref y, width, "  " + T("StationShipCrew") + "：" + (shipPawns.Count == 0 ? "—" : string.Join(" · ", shipPawns.Select(p => p.LabelShort))), Muted);
        foreach (Pawn pawn in shipPawns)
        {
            Pawn captured = pawn;
            if (Button(ref y, width, T("StationRotateOff") + "：" + pawn.LabelShort, true))
            {
                if (!StationOperations.RotatePawn(rel, ship, station, captured, out string why)) note = why;
                else note = "";
            }
        }
        List<Pawn> stationPawns = StationOperations.StationPawns(station, out string error);
        if (!string.IsNullOrEmpty(error))
        {
            Label(ref y, width, "  " + T("StationStationNoMap") + "：" + error, Warn);
            return;
        }
        Label(ref y, width, "  " + T("StationStationCrew") + "：" + (stationPawns.Count == 0 ? "—" : string.Join(" · ", stationPawns.Select(p => p.LabelShort))), Muted);
        foreach (Pawn pawn in stationPawns)
        {
            Pawn captured = pawn;
            if (Button(ref y, width, T("StationRotateOn") + "：" + pawn.LabelShort, true))
            {
                if (!StationOperations.RotatePawn(rel, station, ship, captured, out string why)) note = why;
                else note = "";
            }
        }
    }

    private void DrawReturns(ref float y, float width)
    {
        TransportReturnService? returns = Current.Game?.GetComponent<TransportReturnService>();
        Label(ref y, width, "── " + T("StationReturn") + " ──", Accent, 26f);
        if (returns == null) returns = TransportReturnService.Require();
        int playerFaction = TransportReturnService.PlayerFactionId();
        List<CraftRecord> candidates = StationOperations.ReturnCandidates(playerFaction);
        if (candidates.Count == 0) Label(ref y, width, T("StationReturnNone"), Muted);
        foreach (CraftRecord craft in candidates)
        {
            List<Map> targets = returns.FindTargetMaps(craft.craftId);
            string name = string.IsNullOrWhiteSpace(craft.name) ? "#" + craft.craftId : craft.name;
            Label(ref y, width, name + "：#" + craft.craftId, Color.white);
            if (targets.Count == 0)
            {
                Label(ref y, width, "  " + T("StationReturnNoTarget"), Warn);
                continue;
            }
            foreach (Map target in targets)
            {
                Map capturedTarget = target;
                ReturnReadiness pre = returns.PreSeparationReadiness(craft.craftId, target.uniqueID);
                ReturnReadiness execute = returns.Evaluate(craft.craftId, target.uniqueID, true);
                Label(ref y, width, "  → " + T("StationReturnTarget") + "：" + target.Parent?.LabelCap + "（" + (int)target.Tile + "）", Muted);
                if (pre.ok) Label(ref y, width, "    " + T("StationReturnReady"), Accent);
                else Label(ref y, width, "    " + T("StationReturnBlocked") + pre.Summary, Warn);
                if (execute.Has("still-docked")) Label(ref y, width, "    " + T("StationReturnDocked"), Warn);
                if (Button(ref y, width, T("StationReturnStart") + " · " + name, execute.ok))
                {
                    string prompt = T("StationReturnConfirm") + "\n" + name + " → " + capturedTarget.Parent?.LabelCap;
                    Confirm(prompt, () =>
                    {
                        if (!returns.TryBegin(craft.craftId, capturedTarget.uniqueID, out _, out string why)) note = why;
                        else note = "";
                    });
                }
            }
        }
        foreach (TransportReturnState state in returns.Returns)
        {
            if (state == null || state.phase >= TransportReturnService.PhaseFinished) continue;
            CraftRecord? craft = CraftRegistry.Instance?.Get(state.craftId);
            string name = craft != null && !string.IsNullOrWhiteSpace(craft.name) ? craft.name : "#" + state.craftId;
            string phase = state.phase switch
            {
                TransportReturnService.PhaseWaitOrbit => T("StationReturnWait"),
                TransportReturnService.PhaseDeorbitBurn => T("StationReturnDeorbit"),
                TransportReturnService.PhaseCoast => T("StationReturnCoast"),
                TransportReturnService.PhaseLandingBrake => T("StationReturnLanding"),
                _ => T("StationReturnHandoff")
            };
            Label(ref y, width, "  " + T("StationReturnActive") + "：" + name + " · " + phase + $" · {state.lastAltitudeMeters / 1000.0:0.#} km · {state.lastFuelKg:0.#} kg", Accent);
            if (!string.IsNullOrEmpty(state.failureReason)) Label(ref y, width, "    " + state.failureReason, Warn);
        }
        foreach (TransportReturnState state in returns.Returns.Reverse())
        {
            if (state == null || state.phase < TransportReturnService.PhaseFinished) continue;
            CraftRecord? craft = CraftRegistry.Instance?.Get(state.craftId);
            string name = craft != null && !string.IsNullOrWhiteSpace(craft.name) ? craft.name : "#" + state.craftId;
            if (state.handoffConfirmed)
                Label(ref y, width, "  " + name + "：" + F("StationReturnHanded", state.handedPawns.ToString(), state.handedItems.ToString()), Accent);
            else if (!string.IsNullOrEmpty(state.failureReason))
                Label(ref y, width, "  " + name + "：" + F("StationReturnFailed", state.failureReason), Warn);
            if (state.handoffConfirmed) break; // 只显示最近一条成功交接，避免刷屏
        }
        y += 6f;
    }

    private void DrawBlockedOrders(ref float y, float width, AerospaceGroundService? service)
    {
        Label(ref y, width, "── " + T("StationBlockedOrders") + " ──", Accent, 26f);
        List<StationOrderLine> blocked = StationOperations.BlockedOrders(service?.Orders);
        if (blocked.Count == 0) { Label(ref y, width, T("StationNoBlocked"), Muted); return; }
        foreach (StationOrderLine line in blocked)
            Label(ref y, width, "  · " + line.title + " · " + line.phase + " · " + line.reason, Warn);
    }
}
