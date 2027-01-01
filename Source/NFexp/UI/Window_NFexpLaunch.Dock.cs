using System;
using System.Linq;
using System.Collections.Generic;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Research;
using NFexp.Testing;
using NFexp.Payload;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;
using static NFexp.UI.FlightDesk;

namespace NFexp.UI;

/// <summary>T5/T6 对接列表条目：一条真实关系 + 两端船籍（T6 只读关系做双向转运/选船）。</summary>
public sealed class DockedRelationEntry
{
    public CraftDockRelation relation = null!;
    public CraftRecord host = null!;
    public CraftRecord visitor = null!;
}

public sealed partial class Window_NFexpLaunch
{
    int dockSupplySeq;

    public static bool WithinDockRange(double distanceKm) => double.IsFinite(distanceKm) &&
        distanceKm >= 0 && distanceKm <= FollowUpMissions.DockingMaxRendezvousKm;

    static bool DockingOpen() => FlightPreset.DockingOpen();

    /// <summary>
    /// T5 候选：当前本方可控船籍 + 活跃轨道编组 + 至少一个真实空闲端口；不要求来自 NF 历史订单
    /// （非 NF 历史订单创建的合法站也可作为目标）。多口主船即使已有来访，只要还有空闲口仍在列表。
    /// </summary>
    public static List<CraftRecord> DockCandidates()
    {
        var list = new List<CraftRecord>();
        var service = AerospaceGroundService.Instance;
        var registry = CraftRegistry.Instance;
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        if (service == null || registry == null || space == null || !DockingOpen()) return list;
        var orderCrafts = new HashSet<int>(service.Orders.Where(o => o != null && o.craftId >= 0).Select(o => o.craftId));
        int playerFaction = Faction.OfPlayer?.loadID ?? -1;
        foreach (var craft in registry.Crafts)
        {
            if (craft == null || craft.craftId < 0) continue;
            if (craft.state is CraftState.Destroyed or CraftState.Merged) continue;
            if (craft.groupId < 0) continue;
            var group = space.GetGroupById(craft.groupId);
            if (group is not { IsActive: true }) continue;
            bool ours = orderCrafts.Contains(craft.craftId) ||
                        (playerFaction >= 0 ? craft.factionId == playerFaction : craft.factionId == 0);
            if (!ours) continue;
            if (!CraftDockingService.GetPortStates(craft).Any(s => s != null && s.available)) continue;
            if (!list.Contains(craft)) list.Add(craft);
        }
        return list;
    }

    /// <summary>T5/T6 已停靠关系列表（只读；T6 可复用选船/选口，不必解析 UI）。</summary>
    public static List<DockedRelationEntry> DockedRelationEntries()
    {
        var list = new List<DockedRelationEntry>();
        var ledger = CraftDockingLedger.Instance;
        var registry = CraftRegistry.Instance;
        if (ledger == null || registry == null) return list;
        foreach (var rel in ledger.Relations)
        {
            if (rel == null || rel.needsRepair) continue;
            var host = registry.Get(rel.hostCraftId);
            var visitor = registry.Get(rel.visitorCraftId);
            if (host == null || visitor == null) continue;
            if (host.state is CraftState.Destroyed or CraftState.Merged ||
                visitor.state is CraftState.Destroyed or CraftState.Merged) continue;
            list.Add(new DockedRelationEntry { relation = rel, host = host, visitor = visitor });
        }
        return list;
    }

    static double Separation(CraftRecord host, CraftRecord visitor) =>
        host.groupId != visitor.groupId &&
        PhysicsQueries.TryGetRendezvousProbe(host.groupId,visitor.groupId,out double km,out _,out _) &&
        double.IsFinite(km) && km >= 0 ? km : double.NaN;

    static string CraftTitle(CraftRecord c) =>
        string.IsNullOrWhiteSpace(c.name) ? T("Vehicle")+" "+c.craftId : c.name;
    static string CraftTitle(int id) => CraftRegistry.Instance?.Get(id) is { } c ? CraftTitle(c) : T("Gone");

    static string ModeLabel(DockMode mode) => mode == DockMode.Traversable ? T("TraversableDock") : T("MechanicalDock");

    void DrawSupply(CraftRecord first, CraftRecord second, SpaceGameComp space, CraftDockRelation relation)
    {
        DockingSupplyService.TankTotalsForCraft(space, first, out double from, out double capacity);
        DockingSupplyService.TankTotalsForCraft(space, second, out double to, out double size);
        string label = CraftTitle(first) + " [" + (relation.hostCraftId == first.craftId ? relation.hostPortId : relation.visitorPortId) + "]  →  " +
                       CraftTitle(second) + " [" + (relation.hostCraftId == second.craftId ? relation.hostPortId : relation.visitorPortId) + "]";
        string levels = $"{from/1000:0.##}/{capacity/1000:0.##} t   →   {to/1000:0.##}/{size/1000:0.##} t";
        double amount = DockingSupplyService.PlanTransferKg(from,capacity,to,size,DockingSupplyService.DefaultTransferKg);
        bool near = DockingSupplyService.InContactForRelation(first,second,relation);
        string action = !near ? T("TooFar") : amount>1 ? T("TransferFuel")+$" {amount:0.#} kg" : T("NoSpare");
        Row(label,levels,action,near && amount>1 ? ()=>Confirm(label+"\n"+levels+"\n"+action,()=>
        {
            CraftDockRelation? live = CraftDockingLedger.Instance?.FindByRelationId(relation.relationId);
            if (!Valid(page.target) || !DockingOpen() || live == null || !DockingSupplyService.InContactForRelation(first,second,live)) { Reject(T("PairChanged")); return; }
            if (DockingSupplyService.IsLegacyExperimentRelation(live))
            {
                // 原 R5 对接试验箭：保留 dockpair:lo:hi + supply 的旧奖励去重键与单次结算。
                if (!DockingSupplyService.TryDeliver(first.craftId, second.craftId, amount, out string legacyWhy, true))
                    Reject(string.IsNullOrEmpty(legacyWhy) ? T("PairChanged") : legacyWhy);
            }
            else
            {
                string supplyOp = "supply:" + relation.relationId + ":" + (Find.TickManager?.TicksGame ?? 0) + ":" + (++dockSupplySeq);
                if (!DockingSupplyService.TryDeliverOnRelation(relation.relationId, first.craftId, second.craftId, amount, true, supplyOp, out string why))
                    Reject(string.IsNullOrEmpty(why) ? T("PairChanged") : why);
            }
        }) : null);
    }

    bool DrawDockedPairs()
    {
        var registry = CraftRegistry.Instance;
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        if (registry == null || space == null) return false;
        var entries = DockedRelationEntries();
        if (entries.Count == 0) return false;
        Section(T("OrbitalSupply"));
        foreach (var entry in entries)
        {
            var a = entry.host;
            var b = entry.visitor;
            var rel = entry.relation;
            string title = CraftTitle(a) + " [" + rel.hostPortId + "]  ↔  " + CraftTitle(b) + " [" + rel.visitorPortId + "]";
            string sub = ModeLabel(rel.mode) + "   ·   " + rel.relationId;
            Action? release = () => Confirm(T("UndockRelation") + "\n" + title, () =>
            {
                CraftDockResult sep = CraftDockingService.UndockRelation(rel.relationId, b.craftId);
                if (!sep.success) Reject(string.IsNullOrEmpty(sep.message) ? T("PairChanged") : sep.message);
            }, true);
            bool groupsActive = space.GetGroupById(a.groupId) is { IsActive: true } && space.GetGroupById(b.groupId) is { IsActive: true };
            if (groupsActive && !(AerospaceGroundService.Instance?.orbitalJobs.Any(j => j != null && (j.Has(a.craftId) || j.Has(b.craftId))) ?? true))
            {
                bool legacy = DockingSupplyService.IsLegacyExperimentRelation(rel);
                if (legacy)
                {
                    int lo = Math.Min(a.craftId, b.craftId), hi = Math.Max(a.craftId, b.craftId);
                    string source = "dockpair:" + lo + ":" + hi;
                    var receipt = AerospaceProgram.Instance?.AllFormalReceipts.FirstOrDefault(r => r.sourceInstanceId == source
                        && r.occurrenceId == "supply" && r.activityDefName == AerospaceConstants.ActivityRoutineSpaceOperation);
                    if (receipt != null)
                    {
                        Row(title, sub + " · " + T("Delivered") + $" · {T("Data")} +{receipt.dataGain:0.##}", T("UndockRelation"), release, Accent);
                        continue;
                    }
                }
                if ((CraftDockingService.GetRelationCapabilities(rel) & DockTransferCapabilities.Fuel) == 0)
                {
                    Row(title, sub, T("UndockRelation"), release);
                    Row(title, T("NoFuelPort"));
                    continue;
                }
                Row(title, sub, T("UndockRelation"), release);
                DrawSupply(a, b, space, rel);
                DrawSupply(b, a, space, rel);
            }
            else
            {
                Row(title, sub + "   ·   " + T("NoActiveGroup"), T("UndockRelation"), release);
            }
        }
        // T6 入口：已有真实对接关系时，进入双向转运（选已对接关系→逐项/全部转移人员与物品）。
        Row(T("TransferEntry"), T("TransferEntryHint"), T("Open"), () => Push(new Page { target = page.target, view = View.Transfer }));
        return true;
    }

    void DrawDocking()
    {
        if (!Valid(page.target) || !DockingOpen()) { Line(T("Gone"),Warn); return; }
        var jobs=AerospaceGroundService.Instance!.orbitalJobs;
        foreach (var work in jobs)
        {
            string title = CraftTitle(work.first) + "  →  " + CraftTitle(work.second) +
                           (string.IsNullOrEmpty(work.hostPortId) ? "" : "   [" + work.hostPortId + "]");
            string action = work.Docking
                ? (work.autoApproach && !work.approached ? T("AutoApproach") : work.approached ? T("Capturing") : T("Priming"))
                : work.ticks<=OrbitalServiceJob.PrimeTicks ?
                T("Priming") : $"{T("Pumping")}   {work.transferred:0} / {work.requested:0} kg";
            Row(title, action, T("Cancel"), () => { work.Cancel(); jobs.Remove(work); });
            Progress(work.Progress);
            Add(16,r=>
            {
                float offset=work.Docking ? (1-work.Progress)*r.width*0.28f : 0;
                float mid=r.x+r.width/2;
                Widgets.DrawBoxSolid(new Rect(mid-offset-40,r.y,36,12),Accent);
                Widgets.DrawBoxSolid(new Rect(mid+offset+4,r.y,36,12),Accent);
                Widgets.DrawBoxSolid(new Rect(mid-offset-4,r.y+4,4,4),Color.white);
                Widgets.DrawBoxSolid(new Rect(mid+offset,r.y+4,4,4),Color.white);
                if (!work.Docking && work.ticks>OrbitalServiceJob.PrimeTicks)
                    Widgets.DrawBoxSolid(new Rect(mid-24+Find.TickManager.TicksGame%44,r.y+3,5,6),Color.yellow);
            });
        }
        bool hasPair = DrawDockedPairs() || jobs.Count>0;
        var list = DockCandidates();
        if (list.Count < 2)
        {
            if (!hasPair) Line(T("NeedPair"),Warn);
            return;
        }
        var host = list.Find(c=>c.craftId==page.hostId);
        if (host==null)
        {
            Section(T("PickHost"));
            foreach (var c in list)
            {
                int free = CraftDockingService.GetPortStates(c).Count(s => s != null && s.available);
                Row(CraftTitle(c), T("FreePorts") + " " + free, T("Select"),()=>{page.hostId=c.craftId; page.scroll=Vector2.zero;});
            }
            return;
        }
        Row(T("Host")+" · "+CraftTitle(host),"",T("ChangeHost"),()=>{page.hostId=-1; page.scroll=Vector2.zero;},Accent);
        // T5 指定口：自动选择可用口或点选主船指定口（占用/预留/口径能力可见）。
        var ports = CraftDockingService.GetPortStates(host);
        if (ports.Count == 0) Line(T("NoDockingPort"), Warn);
        else
        {
            Section(T("DockingPort"));
            Row(T("AutoPort"), T("AutoPortHint"), "", null);
            foreach (var p in ports)
            {
                if (p == null) continue;
                string state = p.available
                    ? ModeLabel(p.supportsMechanical && p.supportsTraversable ? DockMode.Traversable : p.supportsTraversable ? DockMode.Traversable : DockMode.Mechanical)
                    : p.occupiedByCraftId >= 0 ? T("PortOccupied") + " #" + p.occupiedByCraftId
                    : !string.IsNullOrEmpty(p.reservedOperationId) ? T("PortReserved") : T("PortUnavailable");
                Row(T("DockingPort") + " · " + p.port.portId, state, T("Select"),
                    p.available || p.port.portId == dockHostPortId ? () => { dockHostPortId = dockHostPortId == p.port.portId ? "" : p.port.portId; } : null,
                    p.port.portId == dockHostPortId ? Accent : null);
            }
            if (!string.IsNullOrEmpty(dockHostPortId) && ports.All(p => p == null || p.port.portId != dockHostPortId || !p.available))
                dockHostPortId = "";
        }
        Section(T("Visitor")+"   ·   "+T("Contact"));
        foreach (var other in list)
        {
            if (other==host) continue;
            if (CraftDockingLedger.Instance?.FindAll(other.craftId).Count > 0) continue;
            double km=Separation(host,other);
            string distance=double.IsNaN(km) ? T("NoRange") : $"{km:0.###} km";
            bool contact = OrbitalServiceJob.InContactForDocking(host, other);
            bool available = WithinDockRange(km) && contact;
            DockMode mode = CraftDockingService.DockingModeForVisitor(other);
            if (PhysicsQueries.TryGetRendezvousProbe(host.groupId,other.groupId,out _,out double speed,out _))
                distance+=$"   ·   {speed:0.##} m/s";
            distance += "   ·   " + ModeLabel(mode);
            if (available)
            {
                Row(CraftTitle(other),distance, T("DockNow"),
                    () => Confirm(T("Docking")+"\n"+CraftTitle(host)+"  ←  "+CraftTitle(other)+"\n"+distance,
                        ()=>Dock(host,other)), mode == DockMode.Mechanical ? Warn : null);
            }
            else
            {
                // T5 自动交会：远处也可选站/选口，立即登记并接合 PFL 交会引导；接近后自动校验并停靠。
                Row(CraftTitle(other), distance, T("AutoDock"),
                    () => Confirm(T("AutoDock")+"\n"+CraftTitle(host)+"  ←  "+CraftTitle(other)+"\n"+distance,
                        ()=>QueueAutoDock(host,other)), Warn);
            }
        }
    }

    string dockHostPortId = "";

    void QueueAutoDock(CraftRecord host, CraftRecord other)
    {
        var live = DockCandidates();
        if (!Valid(page.target) || !live.Contains(host) || !live.Contains(other))
        { Reject(T("PairChanged")); return; }
        RejectOrConfirm(OrbitalServiceJob.QueueDocking(host, other, dockHostPortId, "", out string why), why, () =>
        {
            page.hostId = -1;
            dockHostPortId = "";
            page.scroll = Vector2.zero;
        });
    }

    void RejectOrConfirm(bool ok, string why, Action onSuccess)
    {
        if (!ok) { Reject(string.IsNullOrEmpty(why) ? T("PairChanged") : why); return; }
        onSuccess();
    }

    void Dock(CraftRecord host, CraftRecord other)
    {
        var live=DockCandidates();
        if (!Valid(page.target) || !live.Contains(host) || !live.Contains(other) || !WithinDockRange(Separation(host,other)))
        { Reject(T("PairChanged")); return; }
        if (!OrbitalServiceJob.QueueDocking(host, other, dockHostPortId, "", out string why))
        { Reject(string.IsNullOrEmpty(why) ? T("PairChanged") : why); return; }
        page.hostId=-1;
        dockHostPortId="";
        page.scroll=Vector2.zero;
    }
}
