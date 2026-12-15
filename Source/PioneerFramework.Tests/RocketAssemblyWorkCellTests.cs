using System.Linq;
using PioneerFramework.GroundAssembly;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

public sealed class RocketAssemblyWorkCellTests
{
    [Fact]
    public void EveryCardinalEdgeCellCanServeAsAnIndependentStation()
    {
        var comp = new CompRocketAssembler
        {
            parent = new ThingWithComps
            {
                def = new ThingDef { size = new IntVec2(9, 9) },
                Position = new IntVec3(20, 0, 25),
                Rotation = Rot4.North,
            },
        };

        var cells = comp.AssemblyWorkCells;
        Assert.Equal(36, cells.Distinct().Count());
        Assert.All(cells, cell => Assert.True(comp.IsAssemblyWorkCell(cell)));
        Assert.False(comp.IsAssemblyWorkCell(comp.parent.Position));
        Assert.False(comp.IsAssemblyWorkCell(new IntVec3(15, 0, 20)));
        Assert.Same(cells, comp.AssemblyWorkCells);
    }

    [Fact]
    public void CachedGeometryFollowsThePadWhenItMoves()
    {
        var comp = new CompRocketAssembler
        {
            parent = new ThingWithComps
            {
                def = new ThingDef { size = new IntVec2(3, 5) },
                Position = new IntVec3(20, 0, 25),
                Rotation = Rot4.North,
            },
        };

        var original = comp.AssemblyWorkCells;
        Assert.Equal(16, original.Count);
        comp.parent.Position = new IntVec3(30, 0, 25);
        Assert.Empty(comp.AssemblyWorkCells.Intersect(original));
        Assert.All(original, cell => Assert.False(comp.IsAssemblyWorkCell(cell)));
        Assert.All(comp.AssemblyWorkCells, cell => Assert.True(comp.IsAssemblyWorkCell(cell)));
    }
}
