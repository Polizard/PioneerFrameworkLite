using NFexp.Ground;
using NFexp.Launch;
using System.Linq;
using System.IO;
using System.Xml.Linq;
using Xunit;

namespace NFexp.Tests;

public class PlayerControlTests
{
    [Fact]
    public void AssemblyCenterDoesNotPatchItsOwnGizmosWithAlternateLaunchCommands()
    {
        var extra = typeof(CompAssemblyCenter).Assembly.GetType("NFexp.HarmonyPatches.CompAssemblyCenterExtrasPatch");
        Assert.Null(extra);
    }

    [Fact]
    public void DockingPresetDoesNotMislabelAChangedEngineLayout()
    {
        var craft = FirstFlightPreset.BuildDockingTester();
        Assert.True(FirstFlightPreset.MatchesDockingTester(craft));
        craft.parts[^1].quantity = 2;
        Assert.False(FirstFlightPreset.MatchesDockingTester(craft));
        craft = FirstFlightPreset.BuildDockingTester();
        craft.parts[0].stageId = 3;
        Assert.False(FirstFlightPreset.MatchesDockingTester(craft));
    }

    [Fact]
    public void ShuttleCannotClaimAnotherFlightsCargo()
    {
        var flight = new LaunchRecord { missionKind = FirstFlightPreset.MissionShuttle };
        Assert.False(flight.OwnsManifest);
        flight.payloadThingIds.Add(52);
        Assert.False(flight.OwnsManifest);
        flight.payloadTransferOk = true;
        Assert.True(flight.OwnsManifest);
        Assert.False(flight.MatchesManifest(new[] { 53 }));
        Assert.True(flight.MatchesManifest(new[] { 52 }));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void ReentryNeedsOrbitAndAtmosphericExit(bool orbit, bool exited, bool expected)
    {
        var state = new ReentryFlightState { orbitAchieved=orbit, hasExitedAtmosphere=exited };
        Assert.Equal(expected, state.CompletedOrbitalLeg);
    }

    [Fact]
    public void AFlightWithNoFinalOrbitEvidenceCannotLeaveAnOrderWaitingForever()
    {
        Assert.False(FlightObserver.ObservationExpired(100, 100));
        Assert.False(FlightObserver.ObservationExpired(100, 699));
        Assert.True(FlightObserver.ObservationExpired(100, 700));
        Assert.False(FlightObserver.ObservationExpired(-1, 1200));
    }

    [Fact]
    public void RecheckingAnOldLaunchDoesNotDestroyTheCraftOrReadItsFormerMap()
    {
        var service = new AerospaceGroundService(null!);
        var order = new GroundOrderRecord { phase=GroundOrderPhase.Launched, lastReason="launched" };
        Assert.False(service.TrySyncOrder(order,out var why));
        Assert.Equal("launched",why);
        Assert.Equal(GroundOrderPhase.Launched,order.phase);
    }

    [Fact]
    public void SupplyCannotTransferCorruptOrOverfullBalances()
    {
        Assert.Equal(0, DockingSupplyService.PlanTransferKg(double.PositiveInfinity,100,0,100,5));
        Assert.Equal(0, DockingSupplyService.PlanTransferKg(80,100,-1,100,5));
        Assert.Equal(0, DockingSupplyService.PlanTransferKg(80,100,0,100,double.NaN));
        Assert.Equal(0, DockingSupplyService.PlanTransferKg(101,100,0,100,5));
    }

    [Fact]
    public void DockingRangeRejectsStaleOrInvalidMeasurements()
    {
        Assert.True(UI.Window_NFexpLaunch.WithinDockRange(FollowUpMissions.DockingMaxRendezvousKm));
        Assert.False(UI.Window_NFexpLaunch.WithinDockRange(FollowUpMissions.DockingMaxRendezvousKm+0.001));
        Assert.False(UI.Window_NFexpLaunch.WithinDockRange(double.NaN));
        Assert.False(UI.Window_NFexpLaunch.WithinDockRange(double.PositiveInfinity));
        Assert.False(UI.Window_NFexpLaunch.WithinDockRange(-1));
    }

    [Fact]
    public void LaunchResearchFollowsActualEquipment()
    {
        Assert.Equal(Research.AerospaceConstants.ResearchSatellitePlatform,
            AerospaceGroundService.RequiredResearch(FirstFlightPreset.BuildDockingTester()));
        Assert.Equal(Research.AerospaceConstants.ResearchOrbitalLaunch,
            AerospaceGroundService.RequiredResearch(FirstFlightPreset.BuildReentry()));
        Assert.Equal(Research.AerospaceConstants.ResearchOrbitalLaunch,
            AerospaceGroundService.RequiredResearch(FirstFlightPreset.BuildShuttle()));
        Assert.Equal(Research.AerospaceConstants.ResearchSuborbitalSounding,
            AerospaceGroundService.RequiredResearch(FirstFlightPreset.BuildSounding()));
        var custom = FirstFlightPreset.BuildFirstFlight();
        custom.parts.Add(FirstFlightPreset.BuildDockingTester().parts[0]);
        Assert.Equal(Research.AerospaceConstants.ResearchSatellitePlatform,
            AerospaceGroundService.RequiredResearch(custom));
    }

    [Fact]
    public void NewStoreCollectsInRangeByDefault_AndPlayerCanStopIntake()
    {
        // 设计 §2.2：“储罐范围内自动供应，无管道操作” ⇒ 新造储罐默认收货；玩家可手动停收，禁用物品不被收。
        var tank = new CompPropellantStore();
        Assert.True(tank.CanCollect(false));
        Assert.False(tank.CanCollect(true));
        tank.intakeEnabled = false;
        Assert.False(tank.CanCollect(false));
        tank.intakeEnabled = true;
        Assert.True(tank.CanCollect(false));
    }

    [Fact]
    public void ConsolePreviewCannotBindFirstFreeConsole()
    {
        var free = new CompLaunchConsole();
        var bound = new CompLaunchConsole();
        bound.SetLinkedPad(87);
        Assert.Same(bound, LaunchCoordinator.LinkedConsole(new[] { free, bound }, 87));
        Assert.Null(LaunchCoordinator.LinkedConsole(new[] { free, bound }, 88));
        Assert.Equal(-1, free.LinkedPadThingId);
        Assert.Equal(87, bound.LinkedPadThingId);
    }

    [Fact]
    public void FacilitiesShareOneDedicatedConstructionCategory()
    {
        var root=Path.Combine(System.AppContext.BaseDirectory,"Defs");
        var defs=Directory.EnumerateFiles(root,"*.xml",SearchOption.AllDirectories)
            .SelectMany(path=>XDocument.Load(path).Root!.Elements()).ToList();
        var facilities=defs.Where(e=>e.Name=="ThingDef" && e.Element("designationCategory")!=null
            && ((string?)e.Element("defName"))?.StartsWith("DMSNF_")==true).ToArray();
        // T3 新增首站反应堆电源/居住支持设备；T5 把通用对接口建筑设为可建正式设施（uiOrder 312）；
        // T9 新增站上轨道科学实验舱（uiOrder 313），同用 DMSNF_Spaceflight 分类。
        // 数量随正式设施增加：11 座（不是放宽断言，是新增正式设施后的精确数量）。
        Assert.Equal(11,facilities.Length);
        var category=Assert.Single(facilities.Select(x=>(string?)x.Element("designationCategory")).Distinct());
        Assert.NotEqual("Misc",category);
        Assert.Contains(defs,e=>e.Name=="DesignationCategoryDef" && (string?)e.Element("defName")==category);
        Assert.Equal(11,facilities.Select(x=>(int?)x.Element("uiOrder")).Distinct().Count());
    }

    [Fact]
    public void AssignedOperatorIsUnavailableToOtherCountdownsOnly()
    {
        var first = new GroundOrderRecord{orderId=12, phase=GroundOrderPhase.Countdown, operatorPawnId=7};
        Assert.False(first.Reserves(7,12));
        Assert.True(first.Reserves(7,13));
        Assert.False(first.Reserves(8,13));
        first.phase=GroundOrderPhase.Built;
        Assert.False(first.Reserves(7,13));
    }

    [Fact]
    public void ManualTransfersOnlyWhileWaitingForLaunch()
    {
        foreach (var phase in System.Enum.GetValues<GroundOrderPhase>())
        {
            var order = new GroundOrderRecord { phase = phase };
            Assert.Equal(phase == GroundOrderPhase.Built, order.CanTransfer);
        }
    }

    [Fact]
    public void BoundedHistoryEvictsOnlyTheOldestSettledEntry()
    {
        var service = new AerospaceGroundService(null!);
        for (int i=1; i<=257; ++i)
            service.AddLaunch(new LaunchRecord { launchId=i, orderId=i, settled=i!=1 });
        Assert.Equal(256, service.Launches.Count);
        Assert.NotNull(service.GetLaunch(1));
        Assert.Null(service.GetLaunch(2));
        Assert.NotNull(service.GetLaunch(3));
        Assert.NotNull(service.GetLaunch(256));
        service.AddLaunch(new LaunchRecord { launchId=257, orderId=264, settled=true });
        Assert.Equal(257,service.GetLaunch(257)!.orderId);
        Assert.NotNull(service.GetLaunch(3));
    }

    [Fact]
    public void ModifiedDesignDoesNotKeepFactoryName()
    {
        var d=FirstFlightPreset.BuildFirstFlight();
        Assert.True(FirstFlightPreset.MatchesFirstFlight(FirstFlightPreset.Clone(d)));
        d.parts[0].category = "different";
        Assert.False(FirstFlightPreset.MatchesFirstFlight(d));
        var twin=FirstFlightPreset.BuildFirstFlight();
        twin.parts[^1].parallelCount = 1;
        Assert.False(FirstFlightPreset.MatchesFirstFlight(twin));
    }

    [Fact]
    public void ReusedPadKeepsPriorFlightAndFiltersOtherMaps()
    {
        var orders = new[] {
            new GroundOrderRecord { orderId=3, mapId=2, padThingId=7, phase=GroundOrderPhase.Launched, launchId=12 },
            new GroundOrderRecord { orderId=4, mapId=2, padThingId=7, phase=GroundOrderPhase.Building },
            new GroundOrderRecord { orderId=5, mapId=3, padThingId=7, phase=GroundOrderPhase.Launched, launchId=14 }
        };
        Assert.Equal(12, AerospaceGroundService.LastFlight(orders, 2, 7));
        Assert.Equal(-1, AerospaceGroundService.LastFlight(orders, 2, 9));
    }
}
