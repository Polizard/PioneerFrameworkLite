using PioneerFramework.Landing;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

public class LandingFieldServiceTests
{
    [Fact]
    public void ClearRectIsCenteredAndCoversFootprintWithMargin()
    {
        CellRect rect = LandingFieldService.PlanClearRect(new IntVec2(250, 250), new IntVec2(100, 60), new IntVec3(125, 0, 125));
        Assert.Equal(108, rect.Width);
        Assert.Equal(68, rect.Height);
        Assert.Equal(71, rect.minX);
        Assert.Equal(91, rect.minZ);
    }

    [Fact]
    public void ClearRectClampsToMapBounds()
    {
        CellRect rect = LandingFieldService.PlanClearRect(new IntVec2(250, 250), new IntVec2(300, 300), new IntVec3(0, 0, 0));
        Assert.Equal(0, rect.minX);
        Assert.Equal(0, rect.minZ);
        Assert.Equal(250, rect.Width);
        Assert.Equal(250, rect.Height);
    }

    [Fact]
    public void ClearRectNeverExceedsMap()
    {
        CellRect rect = LandingFieldService.PlanClearRect(new IntVec2(80, 60), new IntVec2(100, 100), new IntVec3(40, 0, 30));
        Assert.Equal(80, rect.Width);
        Assert.Equal(60, rect.Height);
        Assert.Equal(0, rect.minX);
        Assert.Equal(0, rect.minZ);
    }
}
