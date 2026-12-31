using System;
using System.Linq;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Ground;

public sealed class OrbitalServiceJob : IExposable
{
    public int first;
    public int second;
    public int groupA;
    public int groupB;
    public double requested;
    public double transferred;
    public int ticks;
    public int lastTick;
    public string connection = "";
    public const int CaptureTicks = 180;
    public const int PrimeTicks = 90;
    public const double KgPerSecond = 1000;
    public bool Docking => requested == 0;
    public bool Has(int id) => id == first || id == second;
    public double NextKg => ticks <= PrimeTicks || requested <= transferred ? 0 :
        Math.Max(0,Math.Min(requested - transferred, KgPerSecond * (ticks - PrimeTicks) / 60 - transferred));
    public float Progress => Docking ? ticks / (float)CaptureTicks : (float)(transferred / requested);
    // PFL's low-thrust rendezvous guidance stops once both tolerances are met.
    // Apply the tighter arrival envelope of the two vehicles plus the NF encounter limit.
    public static bool Contact(double distanceKm, double speed, double toleranceMeters, double toleranceMps) =>
        double.IsFinite(distanceKm) && double.IsFinite(speed) &&
        double.IsFinite(toleranceMeters) && double.IsFinite(toleranceMps) &&
        toleranceMeters > 0 && toleranceMps > 0 && distanceKm >= 0 && speed >= 0 &&
        distanceKm <= Launch.FollowUpMissions.DockingMaxRendezvousKm &&
        distanceKm * 1000 <= toleranceMeters && speed <= toleranceMps;

    public static bool HasPort(CraftRecord ship, bool fuel = false) =>
        ship.state is not (CraftState.Destroyed or CraftState.Merged) && ship.groupId >= 0 &&
        ship.dockingInterfaces?.Any(port => port != null && port.supportsMechanical &&
            !string.IsNullOrEmpty(port.id) && (!fuel || port.shareFuel)) == true;

    public static bool PortsReady(CraftRecord a, CraftRecord b, bool fuel)
    {
        return a.craftId != b.craftId && a.groupId != b.groupId && HasPort(a,fuel) && HasPort(b,fuel);
    }

    public static bool InContact(CraftRecord a, CraftRecord b, bool fuel)
    {
        if (!PortsReady(a,b,fuel)) return false;
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        var x = space?.GetGroupById(a.groupId);
        var y = space?.GetGroupById(b.groupId);
        return x is { IsActive:true, IsCircularOrbit:true } && y is { IsActive:true, IsCircularOrbit:true } &&
            (x.circularCentralBodyId >= 0 ? x.circularCentralBodyId : x.CelestialBodyId) ==
            (y.circularCentralBodyId >= 0 ? y.circularCentralBodyId : y.CelestialBodyId) &&
            PhysicsQueries.TryGetRendezvousProbe(a.groupId,b.groupId,out var km,out var speed,out _) &&
            Contact(km,speed,Math.Min(x.rendezvousArriveDist,y.rendezvousArriveDist),
                Math.Min(x.rendezvousArriveRelVel,y.rendezvousArriveRelVel));
    }

    public static bool Queue(CraftRecord a, CraftRecord b, double amount = 0, string connection = "")
    {
        var jobs = AerospaceGroundService.Instance?.orbitalJobs;
        if (jobs == null || jobs.Any(job => job.Has(a.craftId) || job.Has(b.craftId)) ||
            !double.IsFinite(amount) || amount < 0 || !InContact(a,b,amount > 0) ||
            (amount == 0 && (a.dockedWithCraftId >= 0 || b.dockedWithCraftId >= 0)) ||
            AerospaceProgram.Instance?.IsResearchOpen(AerospaceConstants.ResearchSatellitePlatform) != true) return false;
        jobs.Add(new OrbitalServiceJob { first=a.craftId, second=b.craftId, groupA=a.groupId, groupB=b.groupId,
            requested=amount, connection=connection, lastTick=AerospaceGroundService.CurrentTick });
        return true;
    }

    public bool Continue(int now)
    {
        var a = CraftRegistry.Instance?.Get(first);
        var b = CraftRegistry.Instance?.Get(second);
        if (a == null || b == null || a.groupId != groupA || b.groupId != groupB ||
            !InContact(a,b,!Docking)) return Interrupt();
        ticks += Math.Clamp(now - lastTick,0,30);
        lastTick = now;
        if (Docking)
        {
            if (a.dockedWithCraftId >= 0 || b.dockedWithCraftId >= 0) return Interrupt();
            if (ticks < CaptureTicks) return true;
            var result = CraftDockingService.DockMechanical(first,second);
            if (!result.success) return Interrupt();
            return false;
        }
        if (!DockingSupplyService.Advance(this)) return Interrupt();
        if (transferred + 1e-7 < requested) return true;
        Messages.Message(UI.FlightDesk.T("Delivered") + $"  ·  {transferred:0.#} kg",MessageTypeDefOf.TaskCompletion,false);
        return false;
    }

    public bool Interrupt()
    {
        Messages.Message(UI.FlightDesk.T("PairChanged") + (transferred > 0 ? $"  ·  {transferred:0.#} kg" : ""),
            MessageTypeDefOf.RejectInput,false);
        return false;
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref first,"first");
        Scribe_Values.Look(ref second,"second");
        Scribe_Values.Look(ref groupA,"groupA");
        Scribe_Values.Look(ref groupB,"groupB");
        Scribe_Values.Look(ref requested,"requested");
        Scribe_Values.Look(ref transferred,"transferred");
        Scribe_Values.Look(ref ticks,"elapsed");
        Scribe_Values.Look(ref lastTick,"lastTick");
        Scribe_Values.Look(ref connection,"connection","");
    }
}
