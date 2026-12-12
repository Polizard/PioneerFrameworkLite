using System;
using System.Collections.Generic;
using PioneerFramework.Landing;
using Xunit;

namespace PioneerFramework.Pure.Tests;

public class LandingSiteFinderTests
{
    private const int Layer = 0;
    private const int Count = 1000;

    private static LandingTile T(int id) => new(Layer, id);

    private static IReadOnlyList<LandingTile> Line(LandingTile t)
    {
        var list = new List<LandingTile>(2);
        if (t.TileId > 0) list.Add(T(t.TileId - 1));
        if (t.TileId + 1 < Count) list.Add(T(t.TileId + 1));
        return list;
    }

    private static IReadOnlyList<LandingTile> Right(LandingTile t) =>
        t.TileId + 1 < Count ? new[] { T(t.TileId + 1) } : Array.Empty<LandingTile>();

    private static IReadOnlyList<LandingTile> Graph(LandingTile t, Dictionary<int, LandingTile[]> edges) =>
        edges.TryGetValue(t.TileId, out var list) ? list : Array.Empty<LandingTile>();

    private static LandingSiteResult Find(
        int start, int maxRings, Func<LandingTile, bool> predicate,
        Func<LandingTile, IReadOnlyList<LandingTile>>? neighbours = null,
        int layer = Layer, int count = Count)
        => LandingSiteFinder.Find(T(start), layer, count, maxRings, neighbours ?? Line, predicate);

    private static void AssertTile(LandingSiteResult result, int tileId, int rings)
    {
        Assert.True(result.Found);
        Assert.True(result.Tile.HasValue);
        LandingTile tile = result.Tile.GetValueOrDefault();
        Assert.Equal(Layer, tile.Layer);
        Assert.Equal(tileId, tile.TileId);
        Assert.Equal(rings, result.Rings);
        Assert.Equal(LandingSiteFailure.None, result.Failure);
    }

    private static void AssertNoSite(LandingSiteResult result, int rings, bool hitMaxRings)
    {
        Assert.False(result.Found);
        Assert.False(result.Tile.HasValue);
        Assert.Equal(LandingSiteFailure.NoSite, result.Failure);
        Assert.Equal(rings, result.Rings);
        Assert.Equal(hitMaxRings, result.HitMaxRings);
    }

    [Fact]
    public void StartFreeReturnsInPlaceAtZeroRings()
    {
        LandingSiteResult result = Find(10, 3, _ => true);
        AssertTile(result, 10, 0);
        Assert.False(result.HitMaxRings);
    }

    [Fact]
    public void StartOccupiedExpandsOneRingAndPicksSmallestTileId()
    {
        LandingSiteResult result = Find(10, 3, t => t.TileId != 10);
        AssertTile(result, 9, 1);
    }

    [Fact]
    public void OccupiedCorridorExpandsNRings()
    {
        LandingSiteResult result = Find(0, 10, t => t.TileId >= 5, Right);
        AssertTile(result, 5, 5);
    }

    [Fact]
    public void EntireReachableGraphOccupiedFailsWithoutTile()
    {
        var edges = new Dictionary<int, LandingTile[]>
        {
            [0] = new[] { T(1) },
            [1] = new[] { T(0), T(2) },
            [2] = new[] { T(1) },
        };
        LandingSiteResult result = LandingSiteFinder.Find(T(1), Layer, Count, 10, t => Graph(t, edges), _ => false);
        AssertNoSite(result, 1, false);
    }

    [Fact]
    public void MaxRingsStopsExpansion()
    {
        LandingSiteResult truncated = Find(0, 1, t => t.TileId == 2, Right);
        AssertNoSite(truncated, 1, true);

        LandingSiteResult reached = Find(0, 2, t => t.TileId == 2, Right);
        AssertTile(reached, 2, 2);
    }

    [Fact]
    public void RingOrderWinsOverSmallerTileIdInOuterRing()
    {
        var edges = new Dictionary<int, LandingTile[]>
        {
            [100] = new[] { T(50), T(60) },
            [50] = new[] { T(1) },
            [60] = new[] { T(2) },
        };
        var calls = new List<int>();
        LandingSiteResult result = LandingSiteFinder.Find(T(100), Layer, Count, 3, t => Graph(t, edges), t =>
        {
            calls.Add(t.TileId);
            return t.TileId == 60 || t.TileId == 1 || t.TileId == 2;
        });
        AssertTile(result, 60, 1);
        Assert.Equal(new[] { 100, 50, 60 }, calls);
    }

    [Fact]
    public void RingInternalOrderIsAscending()
    {
        var edges = new Dictionary<int, LandingTile[]>
        {
            [100] = new[] { T(70), T(50), T(60) },
            [50] = new[] { T(1) },
            [60] = new[] { T(2) },
            [70] = new[] { T(3) },
        };
        var calls = new List<int>();
        LandingSiteResult result = LandingSiteFinder.Find(T(100), Layer, Count, 3, t => Graph(t, edges), t =>
        {
            calls.Add(t.TileId);
            return t.TileId == 3;
        });
        AssertTile(result, 3, 2);
        Assert.Equal(new[] { 100, 50, 60, 70, 1, 2, 3 }, calls);
    }

    [Fact]
    public void AllRingOneProbesPrecedeRingTwo()
    {
        var edges = new Dictionary<int, LandingTile[]>
        {
            [100] = new[] { T(60), T(50) },
            [50] = new[] { T(1) },
            [60] = new[] { T(2) },
        };
        var calls = new List<int>();
        LandingSiteResult result = LandingSiteFinder.Find(T(100), Layer, Count, 3, t => Graph(t, edges), t =>
        {
            calls.Add(t.TileId);
            return t.TileId == 1 || t.TileId == 2;
        });
        AssertTile(result, 1, 2);
        Assert.Equal(new[] { 100, 50, 60, 1 }, calls);
    }

    [Fact]
    public void DuplicateNeighboursAreDeduped()
    {
        var edges = new Dictionary<int, LandingTile[]> { [100] = new[] { T(9), T(9), T(11), T(11) } };
        var calls = new List<int>();
        LandingSiteResult result = LandingSiteFinder.Find(T(100), Layer, Count, 3, t => Graph(t, edges), t =>
        {
            calls.Add(t.TileId);
            return t.TileId != 100;
        });
        AssertTile(result, 9, 1);
        Assert.Equal(new[] { 100, 9 }, calls);
    }

    [Fact]
    public void WrongLayerAndOutOfRangeNeighboursAreIgnored()
    {
        var edges = new Dictionary<int, LandingTile[]>
        {
            [10] = new[] { new LandingTile(1, 5), new LandingTile(0, -1), new LandingTile(0, Count), T(11) },
        };
        var calls = new List<int>();
        LandingSiteResult result = LandingSiteFinder.Find(T(10), Layer, Count, 3, t => Graph(t, edges), t =>
        {
            calls.Add(t.TileId);
            return t.TileId == 11;
        });
        AssertTile(result, 11, 1);
        Assert.Equal(new[] { 10, 11 }, calls);
    }

    [Fact]
    public void SameInputTenRunsReturnsSameResult()
    {
        var edges = new Dictionary<int, LandingTile[]>
        {
            [100] = new[] { T(60), T(50), T(70) },
            [50] = new[] { T(1), T(2) },
            [60] = new[] { T(3), T(4) },
            [70] = new[] { T(5), T(6) },
        };
        string? first = null;
        LandingSiteResult last = default;
        for (int i = 0; i < 10; i++)
        {
            var calls = new List<int>();
            last = LandingSiteFinder.Find(T(100), Layer, Count, 3, t => Graph(t, edges), t =>
            {
                calls.Add(t.TileId);
                return t.TileId == 5 || t.TileId == 6;
            });
            string signature = (last.Tile.HasValue ? last.Tile.Value.ToString() : "null") + "|" +
                               last.Rings + "|" + last.Failure + "|" + string.Join(",", calls);
            if (first == null) first = signature;
            else Assert.Equal(first, signature);
        }
        AssertTile(last, 5, 2);

        var reversed = new Dictionary<int, LandingTile[]>
        {
            [100] = new[] { T(70), T(60), T(50) },
            [50] = new[] { T(2), T(1) },
            [60] = new[] { T(4), T(3) },
            [70] = new[] { T(6), T(5) },
        };
        LandingSiteResult reversedResult = LandingSiteFinder.Find(T(100), Layer, Count, 3,
            t => Graph(t, reversed), t => t.TileId == 5 || t.TileId == 6);
        AssertTile(reversedResult, 5, 2);
    }

    [Theory]
    [InlineData(0, -1, 1000, 0)]
    [InlineData(0, 1000, 1000, 0)]
    [InlineData(1, 10, 1000, 0)]
    [InlineData(-1, 10, 1000, -1)]
    [InlineData(0, 0, 0, 0)]
    public void InvalidStartIsRejected(int startLayer, int startTile, int count, int layer)
    {
        LandingSiteResult result = LandingSiteFinder.Find(new LandingTile(startLayer, startTile),
            layer, count, 3, Line, _ => true);
        Assert.False(result.Found);
        Assert.False(result.Tile.HasValue);
        Assert.Equal(LandingSiteFailure.InvalidStart, result.Failure);
        Assert.Equal(0, result.Rings);
        Assert.False(result.HitMaxRings);
    }

    [Fact]
    public void PredicateIsConjunctionOfNoWorldObjectAndLandable()
    {
        var occupied = new HashSet<int> { 10 };
        var landable = new HashSet<int> { 10, 9 };
        LandingSiteResult accepted = Find(10, 1,
            t => !occupied.Contains(t.TileId) && landable.Contains(t.TileId));
        AssertTile(accepted, 9, 1);

        occupied = new HashSet<int> { 10, 11 };
        landable = new HashSet<int> { 10, 11 };
        LandingSiteResult rejected = Find(10, 1,
            t => !occupied.Contains(t.TileId) && landable.Contains(t.TileId));
        AssertNoSite(rejected, 1, true);
    }

    [Fact]
    public void MaxRingsZeroOnlyChecksStart()
    {
        AssertTile(Find(10, 0, _ => true), 10, 0);
        AssertNoSite(Find(10, 0, t => t.TileId != 10), 0, false);
    }
}
