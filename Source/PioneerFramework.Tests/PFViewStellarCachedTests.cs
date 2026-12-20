using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Waylith.Rendering;
using Xunit;

namespace PioneerFramework.Tests;

public class PFViewStellarCachedTests
{
    private const string FileName = "PF_StellarVolumeCached.frag.glsl";

    [Fact]
    public void ResolvePreservesUniformsAndDecodesTheUnfilteredDepthBeforeCompositing()
    {
        const string resolveName = "PF_StellarResolve.frag.glsl";
        string folder = Path.Combine(AppContext.BaseDirectory, "Shaders");
        string volume = File.ReadAllText(Path.Combine(folder, FileName));
        string resolve = File.ReadAllText(Path.Combine(folder, resolveName));
        var layout = ShaderMetadataParser.ExtractMaterialLayout(resolve, resolveName);
        var original = ShaderMetadataParser.ExtractMaterialLayout(volume, FileName);
        Assert.False(layout.HasErrors);
        Assert.Equal(original.UniformSlots.Select(slot => (slot.PropertyName, slot.Offset, slot.Type)),
            layout.UniformSlots.Select(slot => (slot.PropertyName, slot.Offset, slot.Type)));
        Assert.Equal(new[] { "_StellarHeatCache", "_StellarStarTex" }, layout.TextureSlots.Select(slot => slot.PropertyName));
        Assert.Equal(new[] { 1, 2 }, layout.TextureSlots.Select(slot => (int)slot.Binding));
        Assert.Contains("bool unified = uMaterial._StellarParams.y < -.5;", volume);
        Assert.Contains("texelFetch(_StellarStarTex", resolve);
        Assert.DoesNotContain("texture(_StellarStarTex", resolve);
        Assert.Contains("bool opaque = bytes.a >= 128.0;", resolve);
        Assert.Contains("if (impact >= 1.10) code += 64.0;", volume);
        Assert.Contains("bytes.a < 192.0 ? .019 : .041", resolve);
        Assert.Contains("mod(bytes.a, 64.0) + .5", resolve);
        Assert.Contains("4.0 * alpha + float(depth >> 3u)", volume);
        Assert.Contains("mod(bytes.a, 4.0) * 8.0", resolve);
        Assert.Contains("if (haloPass == opaque) discard;", resolve);
        Assert.Contains("gl_FragDepth = clamp(clip.z / clip.w, 0.0, 1.0);", resolve);
        Assert.Contains("gl_FragCoord.xy * uMaterial._StellarDrift.xy", resolve);
        Assert.Contains("cachedSurfaceHeat(q)", resolve);
    }

    [Fact]
    public void EveryRgba8CoronaDepthRoundTripsWithoutUsingTheOpaqueBit()
    {
        for (int alpha = 1; alpha <= 31; ++alpha)
        for (int depth = 0; depth < 32; ++depth)
        {
            int a = 4 * alpha + (depth >> 3);
            int r = 254 + (depth & 1);
            int g = 128 + ((depth >> 1) & 1);
            int b = (depth >> 2) & 1;
            Assert.InRange(a, 4, 127);
            Assert.Equal(alpha, a / 4);
            Assert.Equal(depth, a % 4 * 8 + r % 2 + 2 * (g % 2) + 4 * (b % 2));
        }
    }

    [Fact]
    public void OnlyThePfViewWindowSchedulesAndOwnsTheScaledTarget()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var owner = typeof(MainTabWindow_PFView);
        var queue = owner.GetMethod("TryQueueStellarResolve", flags);
        Assert.Contains(PFViewUiIntegrationTests.ReferencedMembers(owner.GetMethod("PrepareStellarVisual", flags)), m => m == queue);
        var calls = PFViewUiIntegrationTests.ReferencedMembers(queue).ToArray();
        Assert.Contains(calls, m => m.Name == "UsesCachedShader");
        Assert.Contains(calls, m => m.DeclaringType == typeof(PFViewStellarResolutionCore) && m.Name == "Scale");
        Assert.Contains(calls, m => m.Name == "EnsureStellarResolve");
        Assert.Contains(PFViewUiIntegrationTests.ReferencedMembers(owner.GetMethod("DestroyStellarVisualResources", flags)),
            m => m.Name == "DestroyStellarResolve");
        Assert.DoesNotContain(PFViewUiIntegrationTests.ReferencedMembers(typeof(WorldCelestialNavigation)
            .GetMethod("DrawStellarVisual", flags | BindingFlags.Static)), m => m == queue);
    }

    [Fact]
    public void BothPassesShareTheVolumeAndPreserveHeatAndFrameBindings()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "Shaders");
        var defs = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Defs", "ShaderDefs", "PFViewStellar.xml"));
        foreach (string pass in new[] { "Surface", "Halo" })
        {
            var def = defs.Root.Elements("ShaderDef").Single(d => (string)d.Element("defName") == $"PF_Stellar{pass}Cached");
            var program = def.Element("shaderProgram");
            Assert.Equal(FileName, (string)program.Element("fragmentShaderFileName"));
            Assert.Equal("PF_StellarVolume.vert.glsl", (string)program.Element("vertexShaderFileName"));
        }

        var source = File.ReadAllText(Path.Combine(folder, FileName));
        var layout = ShaderMetadataParser.ExtractMaterialLayout(source, FileName);
        var original = ShaderMetadataParser.ExtractMaterialLayout(
            File.ReadAllText(Path.Combine(folder, "PF_StellarVolumeS3A.frag.glsl")), "PF_StellarVolumeS3A.frag.glsl");
        Assert.False(layout.HasErrors);
        Assert.Equal(96, layout.UniformSize);
        Assert.Equal(original.UniformSlots.Select(slot => (slot.PropertyName, slot.Offset, slot.Type)),
            layout.UniformSlots.Select(slot => (slot.PropertyName, slot.Offset, slot.Type)));
        Assert.Equal(new[] { "_StellarHeatCache", "_StellarNoise" }, layout.TextureSlots.Select(slot => slot.PropertyName));
        Assert.Equal(new[] { 1, 2 }, layout.TextureSlots.Select(slot => (int)slot.Binding));
        Assert.All(layout.TextureSlots, slot => Assert.Equal(MaterialTextureKind.Combined, slot.Kind));
        Assert.Contains("uniform sampler3D _StellarNoise", source);
        Assert.Contains("texelFetchOffset(_StellarNoise", source);
        Assert.Contains("textureSize(_StellarNoise, 0).y == 144", source);
        Assert.Contains("all(lessThan(abs(p), vec3(72.0)))", source);
        Assert.Contains("stellarArches = archMask(eye, ray, phase)", source);
        Assert.Contains("b < -.46 && impact < .98 && uMaterial._StellarParams.x == 64.0", source);
        Assert.Contains("dot(eye, eye) <= 4096.0", source);
        Assert.Contains("if (haloPass == opaque) discard;", source);
        Assert.Contains("gl_FragDepth = clamp(clip.z / clip.w, 0.0, 1.0);", source);
        Assert.Contains("float sampleT = opaque ? opaqueT : depthT;", source);
        Assert.Contains("bool opaque = opacity >= .995;", source);
        Assert.Contains("max(impact < 1.10 ? .019 : .041, span / budget)", source);
    }

    [Fact]
    public void OuterDetailFadeKeepsTheInnerFieldAndTheSamplingGrid()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shaders", FileName));
        Assert.Contains("1.0 - smoothstep(1.37, 1.41, r)", source);
        Assert.Contains("float low = v + .105;", source);
        Assert.Equal(.105, (.14 + .07) * .5, 14);
        Assert.Contains("return detail >= 1.0 ? full : mix(low, full, detail);", source);
        Assert.Contains("float limb = altitude - .15 * filament;", source);
        Assert.Contains("if (limb > .1705)", source);
        Assert.Contains("smoothstep(.15, .1705, limb)", source);
        Assert.Contains("1.0 - smoothstep(.25, .2717, limb)", source);
        Assert.True(32 * Math.Exp(-43 * (.1705 - .0305)) < .078);
        int sample = source.IndexOf("StellarSample sampleStellar(", StringComparison.Ordinal);
        int step = source.IndexOf("float stellarStep(", StringComparison.Ordinal);
        Assert.True(sample >= 0 && step > sample);
        Assert.DoesNotContain("haloPass", source.Substring(sample, step - sample));
        Assert.Contains("float tm = t0 + len * (float(j) + .5) / 3.0;", source);
        Assert.Contains("for (int side = 0; side < 2; ++side)", source);
        Assert.Contains("for (int i = 0; i < 64; ++i)", source);
        Assert.Contains("float tm = t + step * .5;", source);
        Assert.Contains("if (t > end || opacity > .997) break;", source);
        Assert.Contains("if (depthT < 0.0 && opacity >= .01) depthT = tm;", source);
        Assert.Contains("if (opaqueT < 0.0 && opacity >= .5) opaqueT = tm;", source);
    }

    [Fact]
    public void TransparentExitOnlyRejectsOutwardSurfaceRays()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shaders", FileName));
        Assert.Contains("const float SHELL = 1.65;", source);
        Assert.Contains("const float OUTER = 1.42;", source);
        Assert.Contains("const float SURFACE_CULL_IMPACT = 1.22;", source);
        Assert.Contains("int hits = bitCount(stellarArches);", source);
        Assert.Contains("hits == 0 ? 1.213 : (hits == 1 ? 1.335 : (hits == 2 ? 1.38 : 1.42))", source);
        int outward = source.IndexOf("if (impact <= OUTER && (b + t) > 0.0)", StringComparison.Ordinal);
        int dense = source.IndexOf("if (!haloPass && opacity < .88 && exitR > stopRadius) discard;", StringComparison.Ordinal);
        int outer = source.IndexOf("if (exitR > OUTER)", StringComparison.Ordinal);
        int coarse = source.IndexOf("if (!haloPass && opacity < .994) discard;", StringComparison.Ordinal);
        Assert.True(outward >= 0 && outward < dense && dense < outer && outer < coarse);
        Assert.Contains("r > .98 && r < 1.42", source);
        Assert.Contains("float photoDensity = 32.0 * exp(clamp((1.0 - r + height) * 43.0, -22.0, 5.0));", source);
    }

    [Theory]
    [InlineData(0, 1.213)]
    [InlineData(1, 1.335)]
    [InlineData(2, 1.38)]
    public void OutwardOpticalDepthCannotReachOpaquePartition(int arches, double stopRadius)
    {
        // Physical bounds for 64 steps, eye <= 64R and both intensity multipliers at 2.
        // Allow .001R for coordinate/step rounding, and use a full surplus step.
        const double maxStep = .053;
        Assert.True(Math.Max(.041, 2 * 1.65 / 64) < maxStep);
        double r = stopRadius - .001;
        // Outward displacement u increases radius by >= u^2 / (r(u)+r).
        // With r(u)+r <= 3.4, integrate the Gaussian envelope to infinity.
        static double Dense(double k) => .053 + .5 * Math.Sqrt(Math.PI * 3.4 / k);
        double photo = 32 * Math.Exp(43 * (1.181 - r)) * Dense(43) + 32 * Math.Exp(-22) * 1.66;
        double corona = 1.72 * Math.Exp(10.5 * (1 - r)) * Dense(10.5);

        // The longest path through a radial band is at the greatest allowed impact.
        static double Axial(double radius) => Math.Sqrt(radius * radius - 1.221 * 1.221);
        double loops = arches == 0 ? 0 : 10.01 * arches * (Axial(1.421) - Axial(r) + maxStep);
        double outer = 1.66 * (32 * Math.Exp(43 * (1.181 - 1.419)) + 1.72 * Math.Exp(10.5 * (1 - 1.419)));
        Assert.True(photo + corona + loops + outer < 2.85);
        Assert.True(1 - (1 - .88) * Math.Exp(-2.85) < .994);
        // With three or more candidates only the outgoing tail beyond 1.42R is skipped.
        Assert.True(outer < .038);
        Assert.True(1 - (1 - .994) * Math.Exp(-outer) < .9943);
    }

    [Fact]
    public void BothViewsBindBeforeSubmissionAndReleaseTheirOwner()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        var pf = typeof(MainTabWindow_PFView);
        var world = typeof(WorldCelestialNavigation);
        var apply = pf.GetMethod("ApplyStellarVisual", flags);
        Assert.Contains(PFViewUiIntegrationTests.ReferencedMembers(apply),
            m => m.DeclaringType == typeof(PFViewStellarNoiseBinding) && m.Name == "Apply");
        foreach (var (owner, setup, draw, cleanup) in new[]
        {
            (pf, "EnsureStellarShaders", "PrepareStellarVisual", "DestroyStellarVisualResources"),
            (world, "DrawStellarVisual", "DrawStellarVisual", "DisposeVisuals")
        })
        {
            Assert.Contains(PFViewUiIntegrationTests.ReferencedMembers(owner.GetMethod(setup, flags)),
                m => m.DeclaringType == typeof(PFViewStellarNoiseBinding) && m.Name == ".ctor");
            Assert.Contains(PFViewUiIntegrationTests.ReferencedMembers(owner.GetMethod(draw, flags)), m => m == apply);
            Assert.Contains(PFViewUiIntegrationTests.ReferencedMembers(owner.GetMethod(cleanup, flags)),
                m => m.DeclaringType == typeof(PFViewStellarNoiseBinding) && m.Name == "Dispose");
        }
    }
}
