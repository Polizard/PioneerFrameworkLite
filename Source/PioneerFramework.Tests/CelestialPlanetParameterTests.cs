using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PioneerFramework.Celestial;
using Xunit;

namespace PioneerFramework.Tests;

public class CelestialPlanetParameterTests
{
    internal static T Set<T>(T target, string field, object value)
    {
        var member = target!.GetType().GetField(field);
        Assert.NotNull(member);
        member.SetValue(target, value);
        return target;
    }
    internal static object New(string name) => Activator.CreateInstance(typeof(CelestialBodyTemplate).Assembly.GetType("PioneerFramework.Celestial." + name, true)!)!;
    internal static CelestialBodyTemplate Template(params CelestialCompProperties[] properties)
    {
        var result = CelestialBodyTemplate.Create("probe", "probe", "OpenCategory", Array.Empty<string>(), properties.Select(p => p.ToDefinition()));
        Assert.True(result.Success, string.Join(",", result.Errors.Select(e => e.Code)));
        return result.Value;
    }
    internal static CompProperties_SphericalBody Shape(double radius = 6371000) => new() { key = "shape", radiusMeters = new() { value = radius } };
    internal static CompProperties_ExternalPhysicsBinding Motion(double density = 5514)
        => Set(new CompProperties_ExternalPhysicsBinding { key = "motion", providerId = "external", modeId = "opaque", initializationPayload = "AQID" },
            "meanDensityKilogramsPerCubicMeter", new CelestialDoubleParameterXml { value = density });
    [Fact]
    public void RadiusAndMeanDensityDeriveGmWithStableIndependentResolutions()
    {
        var shape = Shape(); shape.radiusMeters = new() { min = 6e6, max = 7e6 };
        var motion = Motion(); var template = Template(motion, shape);
        var context = new CelestialGenerationContext(77, "planet");
        var a = template.Resolve(context).Value; var b = template.Resolve(context).Value;
        double radius = ((ICelestialGeometryProperties)a.Single(c => c.Descriptor.Key == "shape").Properties).RadiusMeters;
        double gm = ((ICelestialPhysicsBindingProperties)a.Single(c => c.Descriptor.Key == "motion").Properties).GravitationalParameter!.Value;
        Assert.Equal(6.67430e-11 * (4.0 / 3.0) * Math.PI * radius * radius * radius * 5514, gm);
        Assert.Equal(a.Select(c => c.Properties.Serialize().ToArray()), b.Select(c => c.Properties.Serialize().ToArray()));
        shape.radiusMeters = new() { value = 3e6 };
        var c = template.Resolve(context).Value;
        Assert.NotEqual(gm, ((ICelestialPhysicsBindingProperties)c.Single(c => c.Descriptor.Key == "motion").Properties).GravitationalParameter);
        Assert.Equal(radius, ((ICelestialGeometryProperties)a.Single(c => c.Descriptor.Key == "shape").Properties).RadiusMeters);
    }
    [Fact]
    public void DirectGmConflictsWithDensityAndUnusedOverridesRejectOnEveryResolution()
    {
        var motion = Motion(); motion.gravitationalParameter = new() { value = 10 };
        Assert.False(Template(Shape(), motion).Resolve(new(1, "p")).Success);
        var clean = Template(Shape(), Motion());
        var context = new CelestialGenerationContext(1, "p", parameterOverrides: new[] { new CelestialParameterOverride("motion", "misspelled", Value: 4) });
        Assert.False(clean.Resolve(context).Success); Assert.False(clean.Resolve(context).Success);
    }
    [Fact]
    public void LegacyDensityAndOpaquePhysicsBytesRoundTripWithoutChanges()
    {
        var atmosphere = new AtmosphereResolvedProperties("air", 1.2, 8500, 100000);
        Assert.Equal("{\"Rho0\":1.2,\"ScaleHeight\":8500,\"TopAltitude\":100000}", System.Text.Encoding.UTF8.GetString(atmosphere.Serialize().Span));
        Assert.Equal(atmosphere.Serialize().ToArray(), AtmosphereResolvedProperties.Deserialize("air", 1, atmosphere.Serialize()).Value.Serialize().ToArray());
        var physics = new ExternalPhysicsResolvedProperties("motion", 42, new("third.party", "opaque", 9, new byte[] { 1, 2, 3 }));
        Assert.Equal(physics.Serialize().ToArray(), ExternalPhysicsResolvedProperties.Deserialize("motion", 1, physics.Serialize()).Value.Serialize().ToArray());
    }
    [Fact]
    public void MergedXmlSamplerKeepsPlanetAndEnvironmentSamplingEquivalentForKey()
    {
        var context = new CelestialGenerationContext(11, "sampler", "biomes");
        CelestialEnvironmentParameterXml Parameter() => new() { key = "meanTemperatureCelsius", value = new() { min = 0, max = 20 } };
        var planet = new CelestialParameterSamplerXml(new List<CelestialEnvironmentParameterXml> { Parameter() }, context, "same.");
        double planetValue = planet.Get("meanTemperatureCelsius", 15, -273.15, 10000);
        planet.Complete();
        var environment = new CelestialParameterSamplerXml(new List<CelestialEnvironmentParameterXml> { Parameter() }, context, "same.", CelestialParameterScope.Environment);
        double environmentValue = environment.Get("meanTemperatureCelsius", 15);
        environment.Complete();
        Assert.Equal(planetValue, environmentValue);
        Assert.Equal(planet.Interval("meanTemperatureCelsius").Minimum, environment.Interval("meanTemperatureCelsius").Minimum);
        Assert.Equal(planet.Interval("meanTemperatureCelsius").Maximum, environment.Interval("meanTemperatureCelsius").Maximum);
    }
    [Fact]
    public void EnvironmentDomainTableKeepsLegacyBoundsAndHiddenDefault()
    {
        Assert.Equal(-273.15, CelestialPlanetDomains.For("meanTemperatureCelsius").Minimum);
        Assert.Equal(10000, CelestialPlanetDomains.For("meanTemperatureCelsius").Maximum);
        Assert.Equal(-1, CelestialPlanetDomains.For("lapseCelsiusPerMeter").Minimum);
        Assert.Equal(1, CelestialPlanetDomains.For("lapseCelsiusPerMeter").Maximum);
        Assert.Equal(1, CelestialPlanetDomains.For("humidity").Maximum);
        Assert.Equal(1e6, CelestialPlanetDomains.For("windSpeed").Maximum);
        Assert.Equal(1000000 / 1.5, CelestialPlanetDomains.For("rainfallMillimeters").Maximum);
        Assert.Equal(1e20, CelestialPlanetDomains.For("yearLengthTicks").Maximum);
        Assert.True(CelestialPlanetDomains.For("yearLengthTicks").StrictlyPositive);
        Assert.Equal(1e12, CelestialPlanetDomains.For("maximumPressurePascals").Maximum);
        Assert.True(CelestialPlanetDomains.For("maximumPressurePascals").StrictlyPositive);
        Assert.True(CelestialPlanetDomains.For("minimumOxygenPascals").StrictlyPositive);
        Assert.True(CelestialPlanetDomains.For("carbonDioxideThresholdPascals").StrictlyPositive);
        Assert.False(CelestialPlanetDomains.For("minimumPressurePascals").StrictlyPositive);
        Assert.False(CelestialPlanetDomains.For("unknownEnvironmentKey").StrictlyPositive);
        Assert.Equal(CelestialPlanetDomains.Default.Minimum, CelestialPlanetDomains.For("unknownEnvironmentKey").Minimum);
        Assert.Equal(CelestialPlanetDomains.Default.Maximum, CelestialPlanetDomains.For("unknownEnvironmentKey").Maximum);
    }
    [Fact]
    public void MergedSamplerKeepsScopeSpecificCompletionChecksAndMessages()
    {
        List<CelestialEnvironmentParameterXml> Pairs() => new() {
            new() { key = "minimumRoughness", value = new() { min = 0, max = 1 } },
            new() { key = "maximumRoughness", value = new() { min = .5, max = 1 } } };
        // environment 不执行 planet 的成对区间检查（否则会误用 planet 消息）。
        var environment = new CelestialParameterSamplerXml(Pairs(), null, "climate.", CelestialParameterScope.Environment);
        environment.Get("minimumRoughness", 0); environment.Get("maximumRoughness", 1);
        environment.Complete();
        // planet 的成对检查只在 lower.Maximum > upper.Minimum 时拒绝。
        var planet = new CelestialParameterSamplerXml(Pairs(), null, "terrain.");
        planet.Get("minimumRoughness", 0, 0, 1); planet.Get("maximumRoughness", 1, 0, 1);
        Assert.Contains("Planet rule intervals must remain ordered for every sample: terrain.minimumRoughness",
            Assert.Throws<ArgumentException>(planet.Complete).Message);
        // environment 的 pressure 严格序（>=）不能软化；planet 作用域不会套用该检查。
        List<CelestialEnvironmentParameterXml> Pressure() => new() {
            new() { key = "minimumPressurePascals", value = new() { min = 100, max = 200 } },
            new() { key = "maximumPressurePascals", value = new() { min = 200, max = 300 } } };
        var exposure = new CelestialParameterSamplerXml(Pressure(), null, "exposure.", CelestialParameterScope.Environment);
        exposure.Get("minimumPressurePascals", 100); exposure.Get("maximumPressurePascals", 300);
        Assert.Contains("Pressure ranges must remain strictly ordered for all samples.",
            Assert.Throws<ArgumentException>(exposure.Complete).Message);
        var planetPressure = new CelestialParameterSamplerXml(Pressure(), null, "terrain.");
        planetPressure.Get("minimumPressurePascals", 0, 0, 1e12); planetPressure.Get("maximumPressurePascals", 0, 0, 1e12);
        planetPressure.Complete();
        // 未知 key 与非法列表消息继续按作用域区分。
        var unknown = new List<CelestialEnvironmentParameterXml> { new() { key = "typo", value = new() { value = 1 } } };
        Assert.Contains("Unknown planet parameter: terrain.typo",
            Assert.Throws<ArgumentException>(new CelestialParameterSamplerXml(unknown, null, "terrain.").Complete).Message);
        Assert.Contains("Unknown environment parameter: typo",
            Assert.Throws<ArgumentException>(new CelestialParameterSamplerXml(unknown, null, "climate.", CelestialParameterScope.Environment).Complete).Message);
        var invalid = new List<CelestialEnvironmentParameterXml> { new() { key = " ", value = new() { value = 1 } } };
        Assert.Contains("Invalid planet parameter keys.",
            Assert.Throws<ArgumentException>(() => new CelestialParameterSamplerXml(invalid, null, "terrain.")).Message);
        Assert.Contains("Invalid environment parameters.",
            Assert.Throws<ArgumentException>(() => new CelestialParameterSamplerXml(invalid, null, "climate.", CelestialParameterScope.Environment)).Message);
    }
}

public class CelestialPlanetAtmosphereTests
{
    [Fact]
    public void ExplicitGasRegistrationResolvesCustomCompositionAndFreezesMolarMassForRestore()
    {
        var type = typeof(AtmosphereResolvedProperties).Assembly.GetType("PioneerFramework.Celestial.CelestialAtmosphereGasRegistry"); Assert.NotNull(type);
        object registry = type.GetProperty("Global")!.GetValue(null)!;
        var register = type.GetMethod("Register")!;
        CelestialResult<bool> Add(string id, double mass, double gamma) => (CelestialResult<bool>)register.Invoke(registry, new object[] { id, mass, gamma })!;
        Assert.True(Add("test.Task1.CustomGas", .050, 1.4).Success);
        Assert.False(Add("test.Task1.CustomGas", .051, 1.4).Success);
        Assert.False(Add("invalid gas", .050, 1.4).Success);
        Assert.False(Add("invalidMass", 0, 1.4).Success); Assert.False(Add("invalidMass", double.NaN, 1.4).Success);
        Assert.False(Add("invalidGamma", .050, 1.0).Success); Assert.False(Add("invalidGamma", .050, double.NaN).Success);
        var definition = Air(); definition.composition = new() { new() { gas = "test.Task1.CustomGas", moleFraction = 1 } };
        var resolved = Resolve(definition);
        Assert.Equal(101325 * .050 / (8.31446261815324 * 288.15), resolved.Rho0);
        var restored = AtmosphereResolvedProperties.Deserialize("air", 2, resolved.Serialize()); Assert.True(restored.Success);
        Assert.Equal(resolved.Serialize().ToArray(), restored.Value.Serialize().ToArray());
        Assert.Equal(resolved.Sample(125), restored.Value.Sample(125));
        string frozenJson = System.Text.Encoding.UTF8.GetString(resolved.Serialize().Span).Replace("test.Task1.CustomGas", "test.Task1.FrozenUnregistered", StringComparison.Ordinal);
        var frozen = AtmosphereResolvedProperties.Deserialize("air", 2, System.Text.Encoding.UTF8.GetBytes(frozenJson));
        Assert.True(frozen.Success); Assert.Equal(resolved.Sample(125), frozen.Value.Sample(125));
        definition.composition[0].gas = "test.Task1.Unregistered";
        Assert.NotEmpty(definition.ConfigErrors());
    }
    [Fact]
    public void UnknownGasCompositionXmlFieldRejectsRatherThanDefaulting()
    {
        var gas = new CelestialGasFractionXml();
        var method = gas.GetType().GetMethod("LoadDataFromXmlCustom"); Assert.NotNull(method);
        var doc = new System.Xml.XmlDocument(); doc.LoadXml("<li><gas>Nitrogen</gas><moleFraction>1</moleFraction><misspelled>2</misspelled></li>");
        method.Invoke(gas, new object[] { doc.DocumentElement });
        var air = Air(); air.composition = new() { gas };
        Assert.NotEmpty(air.ConfigErrors());
    }
    [Fact]
    public void LegacyDensityConfigurationDoesNotAdvertiseCompositionCapability()
    {
        var legacy = new CompProperties_Atmosphere { key = "air", rho0 = new() { value = 1.2 }, scaleHeight = new() { value = 8500 } };
        Assert.False(legacy.CreateComp() is ICelestialAtmosphereCompositionCapability);
        Assert.DoesNotContain("atmosphere.composition", legacy.Descriptor.Provides);
        Assert.IsAssignableFrom<ICelestialAtmosphereCompositionCapability>(Air().CreateComp());
    }
    internal static CompProperties_Atmosphere Air(double pressure = 101325, double temperature = 288.15)
    {
        var air = new CompProperties_Atmosphere { key = "air", topAltitude = new() { value = 100000 } };
        CelestialPlanetParameterTests.Set(air, "pressurePascals", new CelestialDoubleParameterXml { value = pressure });
        CelestialPlanetParameterTests.Set(air, "temperatureKelvin", new CelestialDoubleParameterXml { value = temperature });
        var listType = air.GetType().GetField("composition")!.FieldType;
        var list = (System.Collections.IList)Activator.CreateInstance(listType)!;
        foreach (var pair in new[] { ("Nitrogen", .79), ("Oxygen", .21) })
        {
            object item = Activator.CreateInstance(listType.GetGenericArguments()[0])!;
            CelestialPlanetParameterTests.Set(item, "gas", pair.Item1); CelestialPlanetParameterTests.Set(item, "moleFraction", pair.Item2); list.Add(item);
        }
        CelestialPlanetParameterTests.Set(air, "composition", list);
        return air;
    }
    internal static AtmosphereResolvedProperties Resolve(CompProperties_Atmosphere air, double gm = 3.986004418e14)
    {
        var motion = new CompProperties_ExternalPhysicsBinding { key = "motion", providerId = "external", modeId = "opaque", gravitationalParameter = new() { value = gm } };
        var result = CelestialPlanetParameterTests.Template(air, motion, CelestialPlanetParameterTests.Shape()).Resolve(new(4, "p"));
        Assert.True(result.Success, string.Join(",", result.Errors.Select(e => e.Code + ":" + e.Detail)));
        return (AtmosphereResolvedProperties)result.Value.Single(c => c.Descriptor.Key == "air").Properties;
    }
    internal static object Sample(AtmosphereResolvedProperties air, double height) => air.GetType().GetMethod("Sample")!.Invoke(air, new object[] { height })!;
    internal static double Read(object sample, string name) => (double)sample.GetType().GetProperty(name)!.GetValue(sample)!;
    [Fact]
    public void CompositionDerivesIdealGasDensityAndScaleHeightFromResolvedGeometryAndGm()
    {
        var air = Resolve(Air()); Assert.Equal(2, air.Version);
        var sample = Sample(air, 0);
        Assert.InRange(Read(sample, "DensityKilogramsPerCubicMeter"), 1.21, 1.23);
        Assert.Equal(101325 * .21, Read(sample, "OxygenPartialPressurePascals"));
        Assert.Equal(0, Read(sample, "CarbonDioxidePartialPressurePascals"));
        double molarMass = .79 * .0280134 + .21 * .0319988;
        Assert.Equal(8.31446261815324 * 288.15 / (molarMass * (3.986004418e14 / (6371000.0 * 6371000))), air.ScaleHeight);
        Assert.True(Read(Sample(air, 1000), "PressurePascals") < 101325);
        Assert.Equal(0, Read(Sample(air, 100000), "PressurePascals"));
        var restored = AtmosphereResolvedProperties.Deserialize("air", 2, air.Serialize()); Assert.True(restored.Success);
        Assert.Equal(air.Serialize().ToArray(), restored.Value.Serialize().ToArray());
        var component = Air().Create(air);
        var record = CelestialCompStateCodec.Encode(component, air);
        Assert.True(CelestialCompStateCodec.Decode(record, CelestialBuiltinCompRegistry.Create()).Value.IsReady);
    }
    [Fact]
    public void PressureAtmosphereDerivesGammaAndSoundSpeed()
    {
        var air = Resolve(Air());
        double molarMass = .79 * .0280134 + .21 * .0319988;
        double expectedSoundSpeed = Math.Sqrt(1.4 * 8.31446261815324 * 288.15 / molarMass);
        Assert.Equal(1.4, air.IsentropicIndex, 9);
        Assert.Equal(expectedSoundSpeed, air.SoundSpeedMetersPerSecond, 9);

        var profile = air.BuildProfile();
        Assert.True(profile.HasThermodynamics);
        var surface = profile.Sample(0);
        Assert.True(surface.hasMedium);
        Assert.True(surface.hasThermodynamics);
        Assert.Equal(air.Rho0, surface.density, 12);
        Assert.Equal(101325.0, surface.pressure, 6);
        Assert.Equal(288.15, surface.temperature, 6);
        Assert.Equal(air.SoundSpeedMetersPerSecond, surface.soundSpeed, 6);
        var at1km = profile.Sample(1000);
        double expPressure = Read(Sample(air, 1000), "PressurePascals");
        Assert.InRange(at1km.pressure, expPressure * 0.99, expPressure * 1.01);   // 64 点线性 vs exp（≤1%）
    }
    [Fact]
    public void EarthComposition_DerivesStandardSeaLevelSoundSpeed()
    {
        var composition = new[] {
            new CelestialGasFraction("Nitrogen", 0.7808), new CelestialGasFraction("Oxygen", 0.2095),
            new CelestialGasFraction("Argon", 0.0093), new CelestialGasFraction("CarbonDioxide", 0.0004) };
        var air = new AtmosphereResolvedProperties("air", 101325, 288.15, 100000, 9.80665, composition);
        Assert.InRange(air.IsentropicIndex, 1.39, 1.41);
        Assert.InRange(air.SoundSpeedMetersPerSecond, 339.0, 342.0);
        Assert.InRange(air.Rho0, 1.22, 1.23);
    }

    [Theory]
    [InlineData("Nitrogen", -.1)] [InlineData("Nitrogen", .8)] [InlineData("Unobtainium", .79)]
    public void InvalidCompositionRejects(string gas, double fraction)
    {
        var air = Air(); var list = (System.Collections.IList)air.GetType().GetField("composition")!.GetValue(air)!;
        CelestialPlanetParameterTests.Set(list[0]!, "gas", gas); CelestialPlanetParameterTests.Set(list[0]!, "moleFraction", fraction);
        Assert.NotEmpty(air.ConfigErrors());
    }
    [Theory]
    [InlineData(0)] [InlineData(-10)] [InlineData(double.NaN)]
    public void InvalidTemperaturesReject(double temperature) => Assert.NotEmpty(Air(temperature: temperature).ConfigErrors());
    [Fact]
    public void MixedLegacyAndPressureFormsAndZeroGravityDerivedScaleHeightReject()
    {
        var mixed = Air(); mixed.rho0 = new() { value = 1 };
        Assert.NotEmpty(mixed.ConfigErrors());
        var air = Air();
        var motion = new CompProperties_ExternalPhysicsBinding { key = "motion", providerId = "x", modeId = "x", gravitationalParameter = new() { value = 0 } };
        Assert.False(CelestialPlanetParameterTests.Template(air, motion, CelestialPlanetParameterTests.Shape()).Resolve(new(1, "p")).Success);
    }
    [Fact]
    public void PressureConfigurationFreezesCompositionAndRejectsCorruptVersionTwoPayloads()
    {
        var definition = Air(); var resolved = Resolve(definition);
        definition.composition[0].moleFraction = .5;
        Assert.Equal(.79, resolved.Composition[0].MoleFraction);
        Assert.Throws<NotSupportedException>(() => ((IList<CelestialGasFraction>)resolved.Composition)[0] = new("Helium", 1));
        string json = System.Text.Encoding.UTF8.GetString(resolved.Serialize().Span);
        foreach (string invalid in new[] { json.Replace("\"TemperatureKelvin\":288.15", "\"TemperatureKelvin\":0", StringComparison.Ordinal),
            json.Replace("\"PressurePascals\":101325", "\"PressurePascals\":101325,\"unknown\":0", StringComparison.Ordinal),
            json.Replace("\"MolarMassKilogramsPerMole\":0.0280134", "\"MolarMassKilogramsPerMole\":-1", StringComparison.Ordinal),
            json.Replace(",\"IsentropicIndex\":1.4", "", StringComparison.Ordinal),
            json.Replace("\"IsentropicIndex\":1.4", "\"IsentropicIndex\":1.0", StringComparison.Ordinal) })
            Assert.False(AtmosphereResolvedProperties.Deserialize("air", 2, System.Text.Encoding.UTF8.GetBytes(invalid)).Success);
        Assert.Throws<ArgumentOutOfRangeException>(() => resolved.Sample(double.NaN));
    }
}
