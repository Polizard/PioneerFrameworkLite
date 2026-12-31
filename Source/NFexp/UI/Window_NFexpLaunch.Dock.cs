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

    static bool DockingOpen() => FlightPreset.DockingOpen();

    static List<CraftRecord> DockCandidates()
    {
        var list = new List<CraftRecord>();
        var service = AerospaceGroundService.Instance;
        var registry = CraftRegistry.Instance;
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        if (service == null || registry == null || space == null || !DockingOpen()) return list;
        foreach (var order in service.Orders)
        {
            if (order == null || order.craftId < 0) continue;
            var craft = registry.Get(order.craftId);
            if (craft == null || service.orbitalJobs.Any(j=>j.Has(craft.craftId)) || craft.state is CraftState.Destroyed or CraftState.Merged ||
                craft.dockedWithCraftId >= 0 || !OrbitalServiceJob.HasPort(craft)) continue;
            var group = space.GetGroupById(craft.groupId);
            if (group is { IsActive:true, IsCircularOrbit:true } && !list.Contains(craft)) list.Add(craft);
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

    void DrawSupply(CraftRecord first, CraftRecord second, SpaceGameComp space)
    {
        DockingSupplyService.TankTotals(space,first.groupId,out double from,out double capacity);
        DockingSupplyService.TankTotals(space,second.groupId,out double to,out double size);
        string label=CraftTitle(first)+"  →  "+CraftTitle(second);
        string levels=$"{from/1000:0.##}/{capacity/1000:0.##} t   →   {to/1000:0.##}/{size/1000:0.##} t";
        double amount=DockingSupplyService.PlanTransferKg(from,capacity,to,size,DockingSupplyService.DefaultTransferKg);
        bool near=OrbitalServiceJob.InContact(first,second,true);
        string action=!near ? T("TooFar") : amount>1 ? T("TransferFuel")+$" {amount:0.#} kg" : T("NoSpare");
        Row(label,levels,action,near && amount>1 ? ()=>Confirm(label+"\n"+levels+"\n"+action,()=>
        {
            if (!Valid(page.target) || !DockingOpen() || !OrbitalServiceJob.InContact(first,second,true)) { Reject(T("PairChanged")); return; }
            if (!DockingSupplyService.TryDeliver(first.craftId,second.craftId,amount,out _,donorFirst:true)) Reject(T("PairChanged"));
        }) : null);
    }

    bool DrawDockedPairs()
    {
        var ledger=CraftDockingLedger.Instance;
        var registry=CraftRegistry.Instance;
        var service=AerospaceGroundService.Instance;
        var space=Current.Game?.GetComponent<SpaceGameComp>();
        if (ledger==null || registry==null || service==null || space==null) return false;
        var ids=service.Orders.Where(o=>o!=null && o.craftId>=0 )
            .Select(o=>o.craftId).ToHashSet();
        bool found=false;
        foreach (var pair in ledger.Relations)
        {
            if (pair==null || !ids.Contains(pair.hostCraftId) || !ids.Contains(pair.visitorCraftId)) continue;
            var a=registry.Get(pair.hostCraftId);
            var b=registry.Get(pair.visitorCraftId);
            if (a==null || b==null || !OrbitalServiceJob.PortsReady(a,b,false) ||
                space.GetGroupById(a.groupId) is not { IsActive:true, IsCircularOrbit:true } ||
                space.GetGroupById(b.groupId) is not { IsActive:true, IsCircularOrbit:true }) continue;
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
            if (service.orbitalJobs.Any(j=>j.Has(a.craftId) || j.Has(b.craftId))) continue;
            if (!OrbitalServiceJob.PortsReady(a,b,true))
            {
                Row(CraftTitle(a)+" ↔ "+CraftTitle(b),T("NoFuelPort"));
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
        var jobs=AerospaceGroundService.Instance!.orbitalJobs;
        foreach (var work in jobs)
        {
            string action=work.Docking ? T("Capturing") : work.ticks<=OrbitalServiceJob.PrimeTicks ?
                T("Priming") : $"{T("Pumping")}   {work.transferred:0} / {work.requested:0} kg";
            Row($"{CraftTitle(work.first)} → {CraftTitle(work.second)}",action,T("Cancel"),()=>jobs.Remove(work));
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
                Row(CraftTitle(c),"",T("Select"),()=>{page.hostId=c.craftId; page.scroll=Vector2.zero;});
            return;
        }
        Row(T("Host")+" · "+CraftTitle(host),"",T("ChangeHost"),()=>page.hostId=-1,Accent);
        Section(T("Visitor")+"   ·   "+T("Contact"));
        foreach (var other in list)
        {
            if (other==host) continue;
            double km=Separation(host,other);
            string distance=double.IsNaN(km) ? T("NoRange") : $"{km:0.###} km";
            bool available=WithinDockRange(km) && OrbitalServiceJob.InContact(host,other,false);
            if (PhysicsQueries.TryGetRendezvousProbe(host.groupId,other.groupId,out _,out double speed,out _))
                distance+=$"   ·   {speed:0.##} m/s";
            Row(CraftTitle(other),distance,available ? T("DockNow") : T("TooFar"),
                available ? ()=>Confirm(T("Docking")+"\n"+CraftTitle(host)+"  ←  "+CraftTitle(other)+"\n"+distance,
                    ()=>Dock(host,other)) : null);
        }
    }

    void Dock(CraftRecord host, CraftRecord other)
    {
        var live=DockCandidates();
        if (!Valid(page.target) || !live.Contains(host) || !live.Contains(other) || !WithinDockRange(Separation(host,other)))
        { Reject(T("PairChanged")); return; }
        if (!OrbitalServiceJob.Queue(host,other)) { Reject(T("PairChanged")); return; }
        page.hostId=-1;
        page.scroll=Vector2.zero;
    }
}
