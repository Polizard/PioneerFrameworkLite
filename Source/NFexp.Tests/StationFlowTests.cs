using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NFexp.Ground;
using NFexp.Research;
using PioneerFramework.GroundAssembly;
using Xunit;

namespace NFexp.Tests;

/// <summary>T1：首站固定核心舱内容与运送任务语义（不启动游戏；真实工位/摆位/发射由游戏内验收）。</summary>
public sealed class StationFlowTests
{
    private static IEnumerable<XElement> Defs(string folder)
    {
        string dir = TestDefs.DefPath(folder);
        if (!Directory.Exists(dir)) yield break;
        foreach (string path in Directory.GetFiles(dir, "*.xml", SearchOption.AllDirectories))
            foreach (XElement e in XDocument.Load(path).Root!.Elements()) yield return e;
    }

    private static XElement Def(string folder, string localName, string defName)
        => Defs(folder).Single(e => e.Name.LocalName == localName && (string?)e.Element("defName") == defName);

    [Fact]
    public void CoreModuleDef_IsFixedSevenBySeven_WithoutCrewBedsOrExpansionRack_AndHasTwoPorts()
    {
        XElement module = Def("Ships", "CraftModuleDef", StationPreset.CoreModuleDefName);
        Assert.Equal("Core", (string?)module.Element("category"));
        Assert.Equal("independent_map", (string?)module.Element("deploymentMethod"));
        Assert.Equal("Station", (string?)module.Element("resultKind"));
        Assert.Equal(0f, float.Parse((string?)module.Element("crewCapacity") ?? "0", System.Globalization.CultureInfo.InvariantCulture));
        XElement layout = module.Element("layout")!;
        Assert.Equal(7, (int)layout.Element("width")!);
        Assert.Equal(7, (int)layout.Element("height")!);
        Assert.Equal(49, layout.Element("cells")!.Elements("li").Count());

        var buildings = layout.Element("buildings")!.Elements("li")
            .Select(b => (string)b.Element("defName")!).ToList();
        Assert.Contains("Wall", buildings);
        Assert.Contains("Door", buildings);
        foreach (string banned in new[] { "Bed", "Table2x2c", "DiningChair", "StandingLamp", "PF_CraftModule_ExpansionDock" })
            Assert.DoesNotContain(banned, buildings);
        var ports = layout.Element("buildings")!.Elements("li")
            .Where(b => (string?)b.Element("defName") == "DMSNF_UniversalDockingPort")
            .Select(b => ((int)b.Element("x")!, (int)b.Element("z")!)).ToList();
        Assert.Equal(2, ports.Count);
        Assert.NotEqual(ports[0], ports[1]);
        // 两个口必须真实可建造且可拆，不是只写一个名字。
        XElement portDef = Def("Ships", "ThingDef", "DMSNF_UniversalDockingPort");
        Assert.False((bool?)portDef.Element("building")?.Element("deconstructible") == false);
    }

    [Fact]
    public void CoreExternalPart_HasRealPropulsionTankControlAndTwoDockingInterfaces()
    {
        XElement part = Def("ShipParts", "ShipPartDef", StationPreset.CorePartDefName);
        Assert.Equal("thruster", (string?)part.Element("category"));
        Assert.True((float?)part.Element("massKg") > 0f);
        Assert.NotEmpty(part.Element("assemblyCost")!.Elements());
        Assert.True((float?)part.Element("exhaustVelocity") > 0f);
        Assert.True((float?)part.Element("massFlowRate") > 0f);
        Assert.True((float?)part.Element("tankCapacityKg") > 0f);
        var presets = part.Element("presets")!.Elements("li").Select(p => (string?)p.Element("typeId")).ToList();
        Assert.Contains("ControlCoreComponentData", presets);
        Assert.Contains("PropellantTankComponentData", presets);
        var interfaces = part.Element("interfaces")?.Elements("li").ToList() ?? new List<XElement>();
        Assert.Equal(2, interfaces.Count(i => (string?)i.Element("kind") == "Docking"));
        Assert.Contains(interfaces, i => (string?)i.Element("id") == "port-a" && (string?)i.Element("kind") == "Docking");
        Assert.Contains(interfaces, i => (string?)i.Element("id") == "port-b" && (string?)i.Element("kind") == "Docking");
        var caps = part.Element("capabilityTags")?.Elements("li").Select(x => x.Value).ToList() ?? new List<string>();
        Assert.Contains("Mobility", caps);
        Assert.DoesNotContain("PrimaryMapKeeper", caps);
        Assert.DoesNotContain("DockHost", caps);
    }

    [Fact]
    public void TransportCoreTask_IsDistinct_AndDoesNotConsumeSciencePayloadOrOptionalCargo()
    {
        FlightTask? task = FlightTask.For(StationPreset.MissionTransportCore);
        Assert.NotNull(task);
        Assert.Same(FlightTask.TransportCore, task);
        Assert.Equal("CoreTransport", task!.Event);
        Assert.Null(task.RequiredPayload);
        Assert.True(task.Satisfied(Array.Empty<string>()));
        Assert.False(task.Accepts("DMSNF_ScienceExperimentPayload", 1, false));
        Assert.False(task.Accepts("Steel", 1, false));
        Assert.NotSame(FlightTask.Orbital, task);
        Assert.Equal(StationPreset.MissionTransportCore, FlightTask.TransportCore.Mission);
        // 旧路径：未匹配设计仍回落科学入轨，不改变原有四类试验任务。
        Assert.Same(FlightTask.Orbital, FlightTask.ForDesign(StationPreset.BuildCore()));
    }

    [Fact]
    public void CorePreset_IsFixedTemplate_AndHabitationResearchStaysIndependentOfShipyard()
    {
        RocketDesignSpec core = StationPreset.BuildCore();
        Assert.True(StationPreset.MatchesCore(core));
        Assert.Single(core.parts);
        Assert.Equal(StationPreset.CorePartDefName, core.parts[0].defName);
        Assert.False(FirstFlightPreset.MatchesFirstFlight(core));
        Assert.False(FirstFlightPreset.MatchesSoundingDesign(core));
        Assert.False(FlightPreset.HasDock(core));

        var research = TestDefs.Research();
        var byName = research.ToDictionary(r => r.DefName, StringComparer.Ordinal);
        TestDefs.ResearchInfo habitation = byName[AerospaceConstants.ResearchLogisticsHabitation];
        Assert.Contains(AerospaceConstants.ResearchSatellitePlatform, habitation.Prereqs);
        Assert.DoesNotContain("DMSNF_ShipyardEngineering", habitation.Prereqs);
        Assert.DoesNotContain("DMSNF_ShipyardEngineering", habitation.HiddenPrereqs);
        Assert.DoesNotContain(AerospaceConstants.ResearchLogisticsHabitation, byName[AerospaceConstants.ResearchSatellitePlatform].Prereqs);
        List<string?> partNames = Defs("ShipParts").Where(e => e.Name.LocalName == "ShipPartDef")
            .Select(e => (string?)e.Element("defName")).ToList();
        Assert.Contains("DMSNF_DockingModule", partNames);
        TestDefs.NodeInfo habitationNode = TestDefs.Nodes().Single(n => n.Research == AerospaceConstants.ResearchLogisticsHabitation);
        Assert.Equal(120, habitationNode.RequiredData, 3);
        Assert.Equal("DMSNF_Activity_RendezvousDocking", habitationNode.RequiredRecord);
    }
}
