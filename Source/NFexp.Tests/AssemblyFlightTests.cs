using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NFexp.Ground;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using Xunit;

namespace NFexp.Tests;

public sealed class AssemblyFlightTests
{
    public static Dictionary<string,ShipPartDef> ReadCatalog()
    {
        var catalog = new Dictionary<string,ShipPartDef>(StringComparer.Ordinal);
        foreach (var root in new[]{"Defs", "PFLDefs"})
        foreach (var path in Directory.EnumerateFiles(Path.Combine(TestDefs.Root,root,"ShipParts"),"*.xml"))
        foreach (var xml in XDocument.Load(path).Root!.Elements())
        {
            if (xml.Element("defName") is not { } name) continue;
            var def = new ShipPartDef
            {
                defName = name.Value, category = (string?)xml.Element("category") ?? "",
                massKg = (float?)xml.Element("massKg") ?? 0,
                exhaustVelocity = (float?)xml.Element("exhaustVelocity") ?? 0,
                massFlowRate = (float?)xml.Element("massFlowRate") ?? 0,
                tankCapacityKg = (float?)xml.Element("tankCapacityKg") ?? 0,
                propellantDefName = (string?)xml.Element("propellantDefName") ?? ""
            };
            foreach (var preset in xml.Elements("presets").Elements("li"))
                def.presets.Add(new PartComponentPreset
                {
                    typeId = preset.Element("typeId")!.Value,
                    parameters = preset.Elements("parameters").Elements("li").Select(p =>
                        new PartComponentPresetParam { key=p.Element("key")!.Value, value=p.Element("value")!.Value }).ToList()
                });
            catalog[def.defName] = def;
        }
        return catalog;
    }

    [Theory]
    [InlineData("first", 5, 2, 100000, 100)]
    [InlineData("sound", 1, 1, 10000, 100)]
    [InlineData("dock", 6, 2, 100000, 100)]
    [InlineData("return", 1, 1, 100000, 100)]
    [InlineData("shuttle", 1, 1, 100000, 0)]
    public void BuiltInDesignProducesRealComponentsAndAcceptsActualPartialLoad(string variant, int pieces, int engines, int capacity, int cargo)
    {
        var catalog = ReadCatalog();
        var d = variant switch
        {
            "sound" => FirstFlightPreset.BuildSounding(),
            "dock" => FirstFlightPreset.BuildDockingTester(),
            "return" => FirstFlightPreset.BuildReentry(),
            "shuttle" => FirstFlightPreset.BuildShuttle(),
            _ => FirstFlightPreset.BuildFirstFlight()
        };
        ShipPartDef? Lookup(string name) => catalog.GetValueOrDefault(name);
        Assert.Null(FlightDesignCheck.Issue(d,variant=="sound",Lookup));
        Assert.True(d.IsValid(out var reason,Lookup),reason);
        Assert.Empty(RocketDesignRules.EnginePlacementError(d));
        Assert.Empty(RocketDesignRules.StageContiguityError(d));
        ComponentRegistry.RegisterBuiltIns();
        var parts = DesignPartAssembler.BuildParts(d,50,50,out _,Lookup,includeUnknownDefs:false,includeCabin:false);
        Assert.Equal(pieces,parts.Count);
        Assert.Equal(engines,parts.Count(p=>p.GetComponent<EngineComponentData>()!=null));
        Assert.Single(parts.Where(p=>p.GetComponent<ControlCoreComponentData>()!=null));
        var bay = Assert.Single(parts.Where(p=>p.GetComponent<PayloadBayComponentData>()!=null));
        float mass = bay.GetComponent<HullMassComponent>()!.mass;
        var tank = Assert.Single(parts.Select(e=>e.GetComponent<PropellantTankComponentData>()).OfType<PropellantTankComponentData>());
        Assert.Equal(capacity, tank.capacityKg);
        var load = new GroundLaunchLoad { PayloadKg = cargo };
        foreach (var item in d.parts)
        {
            var def = catalog[item.defName];
            float kg = FuelingBridge.ChemicalTankCapacityKgOf(def);
            if (kg > 0) load.Tanks.Add(new(item.stageId,def.propellantDefName,kg,kg/2));
        }
        Assert.True(load.TryApply(parts,out reason),reason);
        Assert.Equal(capacity/2d,tank.massKg);
        Assert.Equal(mass+cargo,bay.GetComponent<HullMassComponent>()!.mass);
    }

    [Fact]
    public void IncompatibleDesignsAreDetectedBeforeMaterialsAreOrdered()
    {
        var catalog = ReadCatalog();
        ShipPartDef? Lookup(string name) => catalog.GetValueOrDefault(name);
        var d = FirstFlightPreset.BuildFirstFlight();
        d.parts.RemoveAt(0);
        Assert.Equal("NeedBay",FlightDesignCheck.Issue(d,false,Lookup));
        d = FirstFlightPreset.BuildFirstFlight();
        d.parts.RemoveAt(1);
        Assert.Equal("NeedCore",FlightDesignCheck.Issue(d,false,Lookup));
        d = FirstFlightPreset.BuildFirstFlight();
        catalog[FirstFlightPreset.PartTankMedium].propellantDefName="unsupported";
        Assert.Equal("ChemicalOnly",FlightDesignCheck.Issue(d,false,Lookup));
        Assert.Equal("WrongPad",FlightDesignCheck.Issue(FirstFlightPreset.BuildSounding(),false,Lookup));
        Assert.Equal("SoundingOnly",FlightDesignCheck.Issue(FirstFlightPreset.BuildShuttle(),true,Lookup));
        catalog.Remove(FirstFlightPreset.PartTankMedium);
        Assert.Equal("PartMissing",FlightDesignCheck.Issue(d,false,Lookup));
    }

    [Fact]
    public void CoreFlightLabelsAreAvailableInBothLanguagesWithoutDuplicates()
    {
        string[]? previous = null;
        foreach (var lang in new[]{"ChineseSimplified","English"})
        {
            string path=Path.Combine(TestDefs.Root,"Languages",lang,"Keyed","NFexp_UI.xml");
            var text=XDocument.Load(path).Root!.Elements().ToDictionary(e=>e.Name.LocalName,e=>e.Value);
            var keys=text.Keys.OrderBy(k=>k,StringComparer.Ordinal).ToArray();
            if(previous!=null) Assert.Equal(previous,keys);
            previous=keys;
            foreach (string key in new[]{"Project","Presets","Build","RunOne","Launch","Operator","FreeChoice","Reentry","Shuttle","TransferFuel","SafeReturn"})
                Assert.False(string.IsNullOrWhiteSpace(text["NFexp_UI_"+key]));
        }
    }
}
