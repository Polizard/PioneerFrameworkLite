using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Xunit;

namespace PioneerFramework.Pure.Tests;

public class PFViewStellarNoiseCoreTests
{
    [Theory]
    [InlineData(-1, 144)]
    [InlineData(0, 144)]
    [InlineData(2048, 72)]
    [InlineData(4096, 72)]
    [InlineData(4097, 144)]
    [InlineData(8192, 144)]
    public void AutoPrefersLargeExceptOnLowMemoryDevices(int memory, int expected)
    {
        Assert.Equal(expected, PFViewStellarNoiseCore.ResolveSize(default, memory));
        Assert.Equal(144, PFViewStellarNoiseCore.ResolveSize(PFViewStellarNoiseMode.Large, memory));
        Assert.Equal(72, PFViewStellarNoiseCore.ResolveSize(PFViewStellarNoiseMode.Small, memory));
        Assert.Equal(0, PFViewStellarNoiseCore.ResolveSize(PFViewStellarNoiseMode.Disabled, memory));
    }

    [Fact]
    public void FallbackTerminatesAndUnverifiedRaysKeepS3A()
    {
        Assert.Equal(PFViewStellarNoiseMode.Auto, PFViewStellarNoiseCore.Sanitize(-1));
        Assert.Equal(PFViewStellarNoiseMode.Auto, PFViewStellarNoiseCore.Sanitize(4));
        Assert.Equal(PFViewStellarNoiseMode.Small, PFViewStellarNoiseCore.Sanitize(2));
        Assert.Equal(72, PFViewStellarNoiseCore.FallbackSize(144));
        Assert.Equal(0, PFViewStellarNoiseCore.FallbackSize(72));
        Assert.Equal(0, PFViewStellarNoiseCore.FallbackSize(0));
        Assert.True(PFViewStellarNoiseCore.SupportsRay(64, 4096f));
        Assert.False(PFViewStellarNoiseCore.SupportsRay(64, float.NaN));
        Assert.False(PFViewStellarNoiseCore.SupportsRay(64, MathF.BitIncrement(4096f)));
        Assert.False(PFViewStellarNoiseCore.SupportsRay(32, 5f));
        Assert.Throws<OperationCanceledException>(() =>
            PFViewStellarNoiseCore.Bake(144, PFViewStellarNoiseArithmetic.Nvidia, new CancellationToken(true)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PFViewStellarNoiseCore.Bake(0, PFViewStellarNoiseArithmetic.Intel));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PFViewStellarNoiseCore.Bake(72, PFViewStellarNoiseCore.ArithmeticFor(0)));
    }

    // 两种 GPU 各两份 Vulkan 离屏验证通过的数值表，锁定每个角点的顺序和浮点舍入。
    [Theory]
    [InlineData(0x10de, 72, "8360D25D2935A2F0860A1FF3AB559782051D04FA2EF40E46C722187D91B4E168")]
    [InlineData(0x10de, 144, "D00DFA969C529B68D98ACA513DE39225611DD19A6F71145EE647C61A1D84AFA4")]
    [InlineData(0x8086, 72, "3A7C483571E06D1C750AA77E21D12D752734CBBBABFF065B34DEFDBE17748B20")]
    [InlineData(0x8086, 144, "0BB09D7168EFAE34DD97785F16A6B4AE746729759D1EC040227578C8D4EF8E11")]
    public void FullTableMatchesValidatedVolume(int vendorId, int n, string expected)
    {
        var table = PFViewStellarNoiseCore.Bake(n, PFViewStellarNoiseCore.ArithmeticFor(vendorId));
        Assert.Equal(n * n * n * 8, table.Length);
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(table.AsSpan()))));
    }

    [Fact]
    public void ConservativeHaloCullHasSufficientOpticalDepth()
    {
        double previous = 0, depth = 0;
        for (int j = 9; j > 0; --j)
        {
            double t = j * .05;
            double r = Math.Sqrt(.9801 * .9801 + t * t);
            double density = 32 * Math.Exp((1 - .0307 - r) * 43);
            depth += (density - previous) * (2 * t - .053);
            previous = density;
        }
        Assert.True(depth > 5.64 && depth > -Math.Log(1 - .995));
    }
}
