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

public sealed partial class Window_NFexpLaunch
{
    public static bool WithinDockRange(double distanceKm) => double.IsFinite(distanceKm) &&
        distanceKm >= 0 && distanceKm <= FollowUpMissions.DockingMaxRendezvousKm;

    static bool DockingOpen() => AerospaceProgram.Instance?.IsResearchOpen(AerospaceConstants.ResearchSatellitePlatform)==true;

    static List<CraftRecord> DockCandidates()
    {
        var list = new List<CraftRecord>();
        var service = AerospaceGroundService.Instance;
        var registry = CraftRegistry.Instance;
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        if (service == null || registry == null || space == null || !DockingOpen()) return list;
        foreach (var order in service.Orders)
        {
            if (order == null || order.designId != FirstFlightPreset.DockingDesignId || order.craftId < 0) continue;
            var craft = registry.Get(order.craftId);
            if (craft == null || craft.state is CraftState.Destroyed or CraftState.Merged ||
                craft.dockedWithCraftId >= 0 || craft.dockingInterfaces?.Count is not > 0 || craft.groupId < 0) continue;
            var group = space.GetGroupById(craft.groupId);
            if (group is { IsActive:true, IsCircularOrbit:true } && !list.Contains(craft)) list.Add(craft);
        }
        return list;
    }

    static double Separation(CraftRecord host, CraftRecord visitor) =>
        host.groupId != visitor.groupId &&
        PhysicsQueries.TryGetRendezvousProbe(host.groupId,visitor.groupId,out double km,out _,out _) &&
        double.IsFinite(km) && km >= 0 ? km : double.NaN;

    static string CraftTitle(CraftRecord c) => T("DockTest") + " " + c.craftId;

    void DrawSupply(CraftRecord first, CraftRecord second, SpaceGameComp space)
    {
        DockingSupplyService.TankTotals(space,first.groupId,out double from,out double capacity);
        DockingSupplyService.TankTotals(space,second.groupId,out double to,out double size);
        string label=CraftTitle(first)+"  →  "+CraftTitle(second);
        string levels=$"{from/1000:0.##}/{capacity/1000:0.##} t   →   {to/1000:0.##}/{size/1000:0.##} t";
        double amount=DockingSupplyService.PlanTransferKg(from,capacity,to,size,DockingSupplyService.DefaultTransferKg);
        bool near=WithinDockRange(Separation(first,second));
        string action=!near ? T("TooFar") : amount>1 ? T("TransferFuel")+$" {amount:0.#} kg" : T("NoSpare");
        Row(label,levels,action,near && amount>1 ? ()=>Confirm(label+"\n"+levels+"\n"+action,()=>
        {
            if (!Valid(page.target) || !DockingOpen() || !WithinDockRange(Separation(first,second))) { Reject(T("PairChanged")); return; }
            if (DockingSupplyService.TryDeliver(first.craftId,second.craftId,amount,out var msg,donorFirst:true))
                Messages.Message(label+$"  ·  {amount:0.#} kg",MessageTypeDefOf.TaskCompletion,false);
            else Reject(msg);
        }) : null);
    }

    bool DrawDockedPairs()
    {
        var ledger=CraftDockingLedger.Instance;
        var registry=CraftRegistry.Instance;
        var service=AerospaceGroundService.Instance;
        var space=Current.Game?.GetComponent<SpaceGameComp>();
        if (ledger==null || registry==null || service==null || space==null) return false;
        var ids=service.Orders.Where(o=>o!=null && o.craftId>=0 && o.designId==FirstFlightPreset.DockingDesignId)
            .Select(o=>o.craftId).ToHashSet();
        bool found=false;
        foreach (var pair in ledger.Relations)
        {
            if (pair==null || !ids.Contains(pair.hostCraftId) || !ids.Contains(pair.visitorCraftId)) continue;
            var a=registry.Get(pair.hostCraftId);
            var b=registry.Get(pair.visitorCraftId);
            if (a==null || b==null || a.groupId<0 || b.groupId<0 || a.groupId==b.groupId) continue;
            if (!found) Section(T("OrbitalSupply"));
            found=true;
            string source="dockpair:"+Math.Min(a.craftId,b.craftId)+":"+Math.Max(a.craftId,b.craftId);
            var receipt=AerospaceProgram.Instance?.AllFormalReceipts.FirstOrDefault(r=>r.sourceInstanceId==source
                && r.occurrenceId=="supply" && r.activityDefName==AerospaceConstants.ActivityRoutineSpaceOperation);
            if (receipt!=null)
            {
                Row(CraftTitle(a)+" ↔ "+CraftTitle(b),T("Delivered")+$" · {T("Data")} +{receipt.dataGain:0.##}",color:Accent);
                continue;
            }
            DrawSupply(a,b,space);
            DrawSupply(b,a,space);
        }
        return found;
    }

    void DrawDocking()
    {
        if (!Valid(page.target) || !DockingOpen()) { Line(T("Gone"),Warn); return; }
        bool hasPair = DrawDockedPairs();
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
                Row(CraftTitle(c),c.name,T("Select"),()=>{page.hostId=c.craftId; page.scroll=Vector2.zero;});
            return;
        }
        Row(T("Host")+" · "+CraftTitle(host),host.name,T("ChangeHost"),()=>page.hostId=-1,Accent);
        Section(T("Visitor")+"   ≤ "+FollowUpMissions.DockingMaxRendezvousKm+" km");
        foreach (var other in list)
        {
            if (other==host) continue;
            double km=Separation(host,other);
            string distance=double.IsNaN(km) ? T("NoRange") : $"{km:0.###} km";
            bool available=WithinDockRange(km);
            Row(CraftTitle(other),other.name+" · "+distance,available ? T("DockNow") : T("TooFar"),
                available ? ()=>Confirm(T("Docking")+"\n"+CraftTitle(host)+"  ←  "+CraftTitle(other)+"\n"+distance,
                    ()=>Dock(host,other)) : null);
        }
    }

    void Dock(CraftRecord host, CraftRecord other)
    {
        var live=DockCandidates();
        if (!Valid(page.target) || !live.Contains(host) || !live.Contains(other) || !WithinDockRange(Separation(host,other)))
        { Reject(T("PairChanged")); return; }
        var result=CraftDockingService.DockMechanical(host.craftId,other.craftId);
        if (!result.success) { Reject(result.message); return; }
        FollowUpMissions.ObserveDocking();
        page.hostId=-1;
        page.scroll=Vector2.zero;
    }
}
