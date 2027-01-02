using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NFexp.Ground;
using PioneerFramework.Ships;
using NFexp.Payload;
using Verse.AI;
using Verse;
using Xunit;

namespace NFexp.Tests;

public sealed class GroundCrewTests
{
    [Fact]
    public void RequestsSetTargetsWithoutMovingInventory()
    {
        var order = new GroundOrderRecord { phase = GroundOrderPhase.Built, autoFuel = false };
        Assert.False(order.RequestFuel(500, 1000, float.NaN, false, false));
        Assert.False(order.RequestFuel(500, 1000, 99, false, true));
        Assert.True(order.RequestFuel(500, 1000, 345, false, true));
        Assert.Equal(800, order.service.targetKg);
        Assert.Equal(300, order.Demand(500, 1000));
        Assert.Equal(0, order.Demand(850, 1000));
        Assert.True(order.RequestFuel(500, 1000, 3000, true, true));
        Assert.Equal(-500, order.Demand(500, 1000));
        Assert.Equal(0, order.Demand(0, 1000));
        Assert.False(order.autoFuel);
        order.StopFuel();
        Assert.Equal(0, order.Demand(500, 1000));
        order.phase = GroundOrderPhase.Countdown;
        Assert.False(order.RequestFuel(500, 1000, 200, false, false));
        Assert.Equal(0, order.Demand(500, 1000));
    }

    [Fact]
    public void DrainNeverTurnsIntoRefillAndCancellationInvalidatesCrew()
    {
        var order = new GroundOrderRecord { phase = GroundOrderPhase.Built };
        Assert.Equal(300, order.Demand(200, 500));
        Assert.True(order.RequestFuel(200, 500, 100, true, false));
        Assert.Equal(-100, order.Demand(200, 500));
        Assert.Equal(0, order.Demand(90, 500));
        int generation = order.service.fuelVersion;
        order.service.hoseStoreId = 9;
        order.service.route.Add(new IntVec3(2,0,5));
        order.StopFuel();
        Assert.NotEqual(generation, order.service.fuelVersion);
        Assert.Empty(order.service.route);
        Assert.Equal(-1, order.service.hoseStoreId);
        Assert.False(order.ServicePending);
    }

    [Fact]
    public void HoseFollowsOnlyContinuousWalkedCellsAndTrimsLoops()
    {
        var path = new System.Collections.Generic.List<IntVec3>();
        Assert.True(GroundServicePlan.Step(path,new IntVec3(1,0,1)));
        Assert.True(GroundServicePlan.Step(path,new IntVec3(1,0,2)));
        Assert.True(GroundServicePlan.Step(path,new IntVec3(2,0,2)));
        Assert.True(GroundServicePlan.Step(path,new IntVec3(1,0,2)));
        Assert.Equal(2,path.Count);
        Assert.False(GroundServicePlan.Step(path,new IntVec3(1,0,6)));
        Assert.Equal(2,path.Count);
    }

    [Fact]
    public void WorkIsRegisteredWithHaulingAndTimedDriver()
    {
        XElement Read(string dir,string name) => XDocument.Load(Path.Combine(AppContext.BaseDirectory,"Defs",dir,name+".xml")).Root!;
        var giver = Read("WorkGiverDefs","Aerospace").Elements().Single(e=>(string?)e.Element("giverClass")==typeof(WorkGiver_GroundCrew).FullName);
        Assert.Equal("Hauling",(string?)giver.Element("workType"));
        var jobs=Read("JobDefs","Aerospace").Elements().Where(e=>(string?)e.Element("driverClass")==typeof(JobDriver_GroundCrew).FullName);
        Assert.Equal(Enum.GetNames<GroundTask>().OrderBy(n=>n),jobs.Select(e=>((string)e.Element("defName")!).Replace("NFexp_Crew_","")).OrderBy(n=>n));
    }
    [Fact]
    public void GameplayCannotInvokeDevelopmentShortcuts()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while(dir != null && !File.Exists(Path.Combine(dir.FullName,"Source","NFexp","NFexp.csproj"))) dir=dir.Parent;
        Assert.NotNull(dir);
        string root = Path.Combine(dir!.FullName,"Source","NFexp");
        var gameplay = Directory.GetFiles(root,"*.cs",SearchOption.AllDirectories)
            .Where(path => new[]{"UI","Launch"}.Contains(new FileInfo(path).Directory!.Name));
        string source = string.Join("\n",gameplay.Select(File.ReadAllText));
        Assert.Contains("RequestFuel(",source);
        Assert.Contains("RequestCargo(",source);
        foreach (var shortcut in new[]{".TryLoad(", ".TryAutoLoad", ".TryUnloadToCell(", ".TryRecoverToMap(",
                    ".TryLoadFromNearby", ".PumpNow(", ".DrainNow(", ".DockMechanical(", ".AddToStock("})
            Assert.DoesNotContain(shortcut,source);
        string service = File.ReadAllText(Path.Combine(root,"Ground","AerospaceGroundService.cs"));
        string tick = service[service.IndexOf("private void SlowTick(",StringComparison.Ordinal)..
            service.IndexOf("public float PumpNow(",StringComparison.Ordinal)];
        Assert.Contains("ServiceTick(pad, seconds)",tick);
        Assert.DoesNotContain("CollectStores(",tick);
        Assert.DoesNotContain("PumpNearbyFuel(",tick);
    }

    [Fact]
    public void StopCargoAndFuelDoNotCancelEachOther()
    {
        var order = new GroundOrderRecord { phase=GroundOrderPhase.Built };
        var item = new Thing { thingIDNumber=17, def=new ThingDef { defName=PayloadCatalog.ScienceDefName } };
        order.service.cargo=item;
        order.StopFuel();
        Assert.True(order.ServicePending);
        Assert.Same(item,order.service.cargo);
        Assert.True(order.RequestFuel(0,10000,500,false,true));
        int version=order.service.cargoVersion;
        order.StopCargo();
        Assert.NotEqual(version,order.service.cargoVersion);
        Assert.False(order.CargoRequested);
        Assert.True(order.FuelRequested);
        Assert.Equal(500,order.service.targetKg);
        order.StopFuel();
        Assert.False(order.ServicePending);
        Assert.False(item.Destroyed);
    }

    [Fact]
    public void ContactRequiresDistanceSpeedAndTwoFuelCapablePorts()
    {
        Assert.True(OrbitalServiceJob.Contact(2,10,2000,10));
        Assert.False(OrbitalServiceJob.Contact(2.001,1,2000,10));
        Assert.False(OrbitalServiceJob.Contact(1.99,10.001,2000,10));
        Assert.False(OrbitalServiceJob.Contact(10.001,0,20000,10));
        Assert.False(OrbitalServiceJob.Contact(0,double.NaN,2000,10));
        Assert.False(OrbitalServiceJob.Contact(0,0,double.PositiveInfinity,10));
        var a=new CraftRecord { craftId=1,groupId=101 };
        var b=new CraftRecord { craftId=2,groupId=102 };
        Assert.False(OrbitalServiceJob.PortsReady(a,b,true));
        foreach (var ship in new[]{a,b})
            CraftDockingService.AddDockingInterface(ship,"nf-dock",System.Numerics.Vector3.Zero,
                System.Numerics.Vector3.UnitZ,System.Numerics.Vector3.UnitY,shareFuel:ship==a);
        Assert.True(OrbitalServiceJob.PortsReady(a,b,false));
        Assert.False(OrbitalServiceJob.PortsReady(a,b,true));
        b.dockingInterfaces[0].shareFuel=true;
        Assert.True(OrbitalServiceJob.PortsReady(a,b,true));
        b.groupId=a.groupId;
        Assert.False(OrbitalServiceJob.PortsReady(a,b,true));
    }

    [Fact]
    public void OrbitalPumpMustPrimeThenTransfersBoundedBatches()
    {
        var job = new OrbitalServiceJob { requested=2333.5 };
        for (int t=0;t<=OrbitalServiceJob.PrimeTicks;t+=30)
        {
            job.ticks=t;
            Assert.Equal(0,job.NextKg);
        }
        job.ticks+=30;
        Assert.Equal(500,job.NextKg);
        job.transferred+=job.NextKg;
        Assert.Equal(0,job.NextKg);
        Assert.Equal(500,job.transferred);
        for (int n=0;n<6;n++)
        {
            job.ticks+=30;
            Assert.InRange(job.NextKg,0,500);
            job.transferred+=job.NextKg;
        }
        Assert.Equal(job.requested,job.transferred);
        Assert.Equal(0,job.NextKg);
        Assert.Equal(1f,job.Progress);
    }

    [Fact]
    public void CrewJobsRequireTravelThenTimedWorkBeforeCommit()
    {
        foreach (var task in Enum.GetValues<GroundTask>())
        {
            var driver = new JobDriver_GroundCrew
            {
                job = new Job { def = new JobDef { defName = "NFexp_Crew_" + task } }
            };
            var make = typeof(JobDriver_GroundCrew).GetMethod("MakeNewToils",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var steps = ((System.Collections.Generic.IEnumerable<Toil>)make.Invoke(driver,null)!).ToArray();
            Assert.Equal(ToilCompleteMode.PatherArrival,steps[0].defaultCompleteMode);
            Assert.Equal(ToilCompleteMode.PatherArrival,steps[^3].defaultCompleteMode);
            Assert.Equal(ToilCompleteMode.Delay,steps[^2].defaultCompleteMode);
            Assert.True(steps[^2].defaultDuration>0);
            Assert.Equal(ToilCompleteMode.Instant,steps[^1].defaultCompleteMode);
            Assert.Equal(task==GroundTask.Connect ? 6 : driver.Hauling ? 5 : 3,steps.Length);
        }
    }
}
