using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NFexp.Content;
using NFexp.Ground;
using NFexp.HarmonyPatches;
using NFexp.Payload;
using NFexp.UI;
using PioneerFramework.Ships;
using Xunit;

namespace NFexp.Tests;

public sealed class FlightInterfaceTests
{
    const string Extra = "Test_Spectrometer";

    [Theory]
    [InlineData(FirstFlightPreset.MissionReentry)]
    [InlineData(FirstFlightPreset.MissionSounding)]
    [InlineData(FirstFlightPreset.MissionOrbital)]
    public void TestsReserveSpaceForTheActualRequiredItem(string mission)
    {
        var task = Assert.IsType<FlightTask>(FlightTask.For(mission));
        Assert.Equal(PayloadCatalog.ScienceDefName,task.RequiredPayload);
        Assert.False(task.Satisfied(Array.Empty<string>()));
        Assert.False(task.Satisfied(new[]{PayloadCatalog.CommsNavDefName,PayloadCatalog.RemoteSensingDefName,Extra}));
        Assert.True(task.Satisfied(new[]{Extra,PayloadCatalog.ScienceDefName}));
        Assert.True(task.Accepts(Extra,2,false));
        Assert.False(task.Accepts(Extra,1,false));
        Assert.True(task.Accepts(PayloadCatalog.ScienceDefName,1,false));
        Assert.True(task.Accepts(Extra,1,true));
        Assert.False(task.Accepts(Extra,0,true));
    }

    [Fact]
    public void RecoveryTextRequiresOriginalItemAndHomeContactEvenIfResearchSucceeds()
    {
        var record = new LaunchRecord
        {
            safeReturn = true, homeTileId = 8, contactTileId = 9,
            payloadThingIds = new() { 41,42 }, payloadTransferOk = true, orbitSuccess = true
        };
        record.RecordRecovered(42);
        Assert.Empty(record.recoveredThingIds);
        record.contactTileId = 8;
        Assert.False(record.PayloadRecovered(1));
        record.RecordRecovered(39);
        record.RecordRecovered(42);
        record.RecordRecovered(42);
        Assert.Equal(42,Assert.Single(record.recoveredThingIds));
        Assert.False(record.PayloadRecovered(0));
        Assert.True(record.PayloadRecovered(1));
        Assert.False(record.PayloadRecovered(2));
        record.orbitSuccess = false;
        Assert.True(record.PayloadRecovered(1));
        record.missedHome = true;
        Assert.False(record.PayloadRecovered(1));
    }

    [Fact]
    public void ARequiredItemMustFitBeAllowedAndExist()
    {
        var task = FlightTask.Orbital;
        Assert.False(task.CanServe(1,new[]{Extra},_=>true));
        Assert.False(task.CanServe(1,PayloadCatalog.AllDefNames,_=>false));
        Assert.False(task.CanServe(0,PayloadCatalog.AllDefNames,_=>true));
        Assert.True(task.CanServe(1,PayloadCatalog.AllDefNames,_=>true));
        Assert.True(FlightTask.Shuttle.CanServe(0,Array.Empty<string>(),_=>false));
    }

    [Fact]
    public void OptionalCargoUsesThePadsConfiguredList()
    {
        var task = FlightTask.For(FirstFlightPreset.MissionShuttle)!;
        Assert.True(task.Satisfied(Array.Empty<string>()));
        foreach (var name in PayloadCatalog.AllDefNames.Append(Extra))
        {
            Assert.True(task.Accepts(name,1,false));
            Assert.True(task.Satisfied(new[]{name}));
        }
        var allowed = PayloadCatalog.AllDefNames.Append(Extra).ToArray();
        Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.Empty,0,1,Extra,null,out _));
        Assert.True(PayloadRules.CanLoad(PayloadManifestStatus.Loaded,1,2,Extra,allowed,out _));
        Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.Loaded,2,2,Extra,allowed,out _));
        Assert.False(PayloadRules.CanLoad(PayloadManifestStatus.InFlight,0,2,Extra,allowed,out _));
        Assert.Null(FlightTask.For("Unknown"));
    }

    [Fact]
    public void PreviewAndLaunchAgreeForEachProgram()
    {
        Assert.Same(FlightTask.Sounding,FlightTask.ForDesign(FirstFlightPreset.BuildSounding()));
        Assert.Same(FlightTask.Reentry,FlightTask.ForDesign(FirstFlightPreset.BuildReentry()));
        Assert.Same(FlightTask.Shuttle,FlightTask.ForDesign(FirstFlightPreset.BuildShuttle()));
        var docking = FirstFlightPreset.BuildDockingTester();
        Assert.Same(FlightTask.Orbital,FlightTask.ForDesign(docking));
        Assert.True(FlightPreset.HasDock(docking));
        Assert.False(FlightPreset.HasDock(FirstFlightPreset.BuildFirstFlight()));
        foreach (var preset in FlightPreset.Entries)
            Assert.Same(preset,FlightPreset.Find(preset.Build()));
        Assert.False(FlightPreset.Register(FlightPreset.Starter));
    }

    [Fact]
    public void CustomPortsStillRequireFuelSharingOnBothSides()
    {
        var a = new CraftRecord { craftId=24, groupId=102 };
        var b = new CraftRecord { craftId=25, groupId=103 };
        foreach (var ship in new[]{a,b})
            CraftDockingService.AddDockingInterface(ship,"addon-"+ship.craftId,System.Numerics.Vector3.Zero,
                System.Numerics.Vector3.UnitZ,System.Numerics.Vector3.UnitY,shareFuel:ship==a);
        Assert.True(OrbitalServiceJob.PortsReady(a,b,false));
        Assert.False(OrbitalServiceJob.PortsReady(a,b,true));
        b.dockingInterfaces[0].shareFuel=true;
        Assert.True(OrbitalServiceJob.PortsReady(a,b,true));
        a.dockingInterfaces[0].supportsMechanical=false;
        Assert.False(OrbitalServiceJob.PortsReady(a,b,false));
        Assert.False(OrbitalServiceJob.PortsReady(a,b,true));
    }

    [Fact]
    public void NodesAreSortedByOrderAndUniqueResearchRatherThanFixedCount()
    {
        var nodes=Enumerable.Range(1,13).Reverse().Select(i=>new AerospaceNodeDef { research="r"+i, order=i }).ToList();
        nodes.Add(new AerospaceNodeDef { research="r2", order=20 });
        nodes.Add(new AerospaceNodeDef { research="added", order=2 });
        nodes.Add(new AerospaceNodeDef());
        var names=ResearchDetailWindow.NodeNames(nodes);
        Assert.Equal(14,names.Length);
        Assert.Equal(new[]{"r1","added","r2"},names.Take(3));
        Assert.Equal("r13",names.Last());
    }

    [Theory]
    [InlineData("payload-bay",5)]
    [InlineData("reactor",6)]
    [InlineData("cabin",6)]
    [InlineData("weapon",7)]
    [InlineData("misc",8)]
    [InlineData("third-party",8)]
    [InlineData(null,8)]
    public void UnrecognizedPartsRemainVisible(string? category,int expected) =>
        Assert.Equal(expected,AssemblyCatalog.Shelf(category));

    [Fact]
    public void LocalizationsExposeTheSameArgumentsAndAllDeclaredGuidance()
    {
        static Dictionary<string,string> Load(string lang) => XDocument.Load(Path.Combine(
            AppContext.BaseDirectory,"Languages",lang,"Keyed","NFexp_UI.xml")).Root!.Elements()
            .ToDictionary(e=>e.Name.LocalName,e=>e.Value);
        var zh=Load("ChineseSimplified");
        var en=Load("English");
        Assert.Equal(zh.Keys.Order(),en.Keys.Order());
        static string[] Arguments(string value) => Regex.Matches(value,@"\{\d+\}").Select(m=>m.Value).Order().ToArray();
        foreach (string key in zh.Keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(zh[key]) || string.IsNullOrWhiteSpace(en[key]),key);
            Assert.Equal(Arguments(zh[key]),Arguments(en[key]));
        }
        foreach (var key in new[]{"InOrbitItem","RecoveredItem","RequiresItem","WrongItem","FlightCargo"})
            Assert.Contains("{0}",zh["NFexp_UI_"+key]);
        foreach (var preset in FlightPreset.Entries) Assert.Contains(preset.LabelKey,zh.Keys);
        var activities=XDocument.Load(Path.Combine(AppContext.BaseDirectory,"Defs","AerospaceActivityDefs","Activities.xml"));
        foreach (var guidance in activities.Descendants("guidanceKey"))
            Assert.Contains(guidance.Value,zh.Keys);
    }
}
