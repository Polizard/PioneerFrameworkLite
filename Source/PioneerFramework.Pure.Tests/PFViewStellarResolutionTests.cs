using Xunit;

namespace PioneerFramework.Pure.Tests;

public class PFViewStellarResolutionTests
{
    [Theory]
    [InlineData(1057, 1.2f, .25f, .2f)]
    [InlineData(1057, 2.35f, 1f / 3f, .2f)]
    [InlineData(1057, 3.8f, .5f, 1f / 3f)]
    [InlineData(1057, 5.8f, 2f / 3f, .5f)]
    [InlineData(1057, 8f, 1f, 1f)]
    [InlineData(661, 2.35f, .5f, 1f / 3f)]
    public void ResolutionFollowsProjectedSize(int height, float distance, float automatic, float extreme)
    {
        float radius = height * .5f / System.MathF.Tan(System.MathF.PI / 8f) / distance;
        Assert.Equal(automatic, PFViewStellarResolutionCore.Scale(default, radius));
        Assert.Equal(extreme, PFViewStellarResolutionCore.Scale(PFViewStellarResolution.Extreme, radius));
        Assert.Equal(1f, PFViewStellarResolutionCore.Scale(PFViewStellarResolution.Full, radius, .2f));
    }

    [Fact]
    public void CrossingAThresholdDoesNotReallocateOnEverySmallOscillation()
    {
        Assert.Equal(.5f, PFViewStellarResolutionCore.Scale(default, 479f));
        float closer = PFViewStellarResolutionCore.Scale(default, 480f, .5f);
        Assert.Equal(1f / 3f, closer);
        Assert.Equal(closer, PFViewStellarResolutionCore.Scale(default, 479f, closer));
        Assert.Equal(.5f, PFViewStellarResolutionCore.Scale(default, 450f, closer));
        Assert.Equal(1f, PFViewStellarResolutionCore.Scale(default, float.NaN, closer));
        Assert.Equal(1f, PFViewStellarResolutionCore.Scale(default, float.PositiveInfinity, closer));
        Assert.Equal(PFViewStellarResolution.Auto, PFViewStellarResolutionCore.Sanitize(-1));
        Assert.Equal(PFViewStellarResolution.Auto, PFViewStellarResolutionCore.Sanitize(3));
        foreach (var mode in System.Enum.GetValues<PFViewStellarResolution>())
            Assert.Equal(mode, PFViewStellarResolutionCore.Sanitize((int)mode));
    }
}
