using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PFL.ArtificialSurfaceSample;
using PioneerFramework.Landing;
using PioneerFramework.Megastructures;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

/// <summary>
/// P0-2b 的「外扩找格」适配层：真实 WorldGrid / RectangularLayer 邻居拓扑 + 真实 WorldObjectsHolder。
/// 纯核（BFS 环序 / 去重 / 最大圈）已由 PioneerFramework.Pure.Tests 的 LandingSiteFinderTests 覆盖；
/// 这里只钉游戏侧翻译：PlanetTile 往返、默认可降谓词（WorldObject / biome / hilliness）、
/// Find.WorldGrid 邻居取法、以及「本任务自己的 LandingTransitWorldObject 不挡自己」。
/// </summary>
public sealed class LandingSiteQueryTests
{
    private const int LayerId = 19;
    private const int ForeignLayerId = 20;
    private static readonly string[] BadNeighbourFreeProbes = { "4,19", "1,19", "7,19" };

    [Fact]
    public void StartFreeReturnsInPlaceAtZeroRingsAndRoundTripsPlanetTile()
    {
        using var fixture = new Fixture();
        var start = new PlanetTile(12, fixture.Layer);

        Assert.True(LandingSiteQuery.TryFind(start, LandingSiteQuery.DefaultMaxRings, null, out PlanetTile found, out LandingSiteResult result));

        Assert.True(result.Found);
        Assert.Equal(LandingSiteFailure.None, result.Failure);
        Assert.Equal(0, result.Rings);
        Assert.False(result.HitMaxRings);
        LandingTile tile = result.Tile.Value;
        Assert.Equal(LayerId, tile.Layer);
        Assert.Equal(12, tile.TileId);
        Assert.Equal(LayerId, found.Layer.LayerID);
        Assert.Equal(12, found.tileId);
        Assert.Same(fixture.Layer, found.Layer);
        Assert.Equal(start, found);
        Assert.Equal(start, LandingSiteQuery.ToPlanetTile(tile));
    }

    [Fact]
    public void OccupiedStartExpandsOneRingAndPicksSmallestTileId()
    {
        using var fixture = new Fixture();
        fixture.AddWorldObject(12);

        Assert.True(LandingSiteQuery.TryFind(new PlanetTile(12, fixture.Layer), LandingSiteQuery.DefaultMaxRings,
            null, out PlanetTile found, out LandingSiteResult result));

        // 5x5 中心 12 的一圈邻居 = {7, 11, 13, 17}；环内按 tileId 升序，7 最小。
        Assert.Equal(1, result.Rings);
        Assert.Equal(7, found.tileId);
        Assert.Same(fixture.Layer, found.Layer);
    }

    [Fact]
    public void RingOneWinsOverRingTwoEvenWhenTheOuterTileIdIsSmaller()
    {
        using var fixture = new Fixture();
        fixture.AddWorldObject(12);
        // 一圈里只留 17 可降；二圈的 2 也可降（2 < 17）。环序必须让 17 先命中。
        fixture.SetImpassable(7);
        fixture.SetImpassable(11);
        fixture.SetImpassable(13);

        Assert.True(LandingSiteQuery.TryFind(new PlanetTile(12, fixture.Layer), LandingSiteQuery.DefaultMaxRings,
            null, out PlanetTile found, out LandingSiteResult result));

        Assert.Equal(17, found.tileId);
        Assert.Equal(1, result.Rings);
    }

    [Fact]
    public void ImpassableBiomeBlocksATile()
    {
        using var fixture = new Fixture();
        fixture.AddWorldObject(12);
        fixture.Layer.Tiles[7].PrimaryBiome = new BiomeDef { defName = "PF_LandingQueryImpassable", impassable = true };

        Assert.True(LandingSiteQuery.TryFind(new PlanetTile(12, fixture.Layer), LandingSiteQuery.DefaultMaxRings,
            null, out PlanetTile found, out LandingSiteResult result));

        // 7 被 impassable biome 挡下，一圈里最小可降变成 11。
        Assert.Equal(11, found.tileId);
        Assert.Equal(1, result.Rings);
    }

    [Fact]
    public void OutOfRangeAndForeignLayerNeighboursAreSkippedBeforeThePredicate()
    {
        using var fixture = new Fixture(3, 3);
        RectangularLayer layer = fixture.Layer;
        // 注入两条坏邻居：层内越界（99 >= TilesCount）与错层（20 层的 0）。
        // 3x3 的 tile 4 原有邻居 [3, 5, 1, 7]；替换前两条后只剩 1、7 是合法邻居。
        int offset = layer.UnsafeTileIDToNeighbors_offsets[4];
        var values = layer.UnsafeTileIDToNeighbors_values;
        values[offset] = new PlanetTile(99, layer);
        values[offset + 1] = new PlanetTile(0, fixture.ForeignLayer);

        var probed = new List<string>();
        LandingSiteResult result = LandingSiteQuery.Search(new PlanetTile(4, layer), 3, null, tile =>
        {
            probed.Add(tile.ToString());
            return tile.tileId == 7;
        });

        Assert.True(result.Found);
        Assert.Equal(7, result.Tile.Value.TileId);
        Assert.Equal(1, result.Rings);
        Assert.Equal(BadNeighbourFreeProbes, probed);
    }

    [Fact]
    public void OwnTransitMarkerDoesNotBlockButAnotherTasksMarkerDoes()
    {
        using var fixture = new Fixture(3, 3);
        var owner = new LandingTaskData { TaskId = "owner-task" };
        fixture.AddMarker(4, owner);

        Assert.True(LandingSiteQuery.TryFind(new PlanetTile(4, fixture.Layer), 3, owner,
            out PlanetTile own, out LandingSiteResult ownResult));
        Assert.Equal(4, own.tileId);
        Assert.Equal(0, ownResult.Rings);

        // 另一个任务的落点标记（同一格）不被排除 ⇒ 起点不可降，外扩一圈取最小邻居 1。
        fixture.AddMarker(4, new LandingTaskData { TaskId = "other-task" });

        Assert.True(LandingSiteQuery.TryFind(new PlanetTile(4, fixture.Layer), 3, owner,
            out PlanetTile expanded, out LandingSiteResult expandedResult));
        Assert.Equal(1, expanded.tileId);
        Assert.Equal(1, expandedResult.Rings);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(9)]
    public void InvalidStartIsRejectedBeforeAnyRingSearch(int tileId)
    {
        using var fixture = new Fixture(3, 3);

        Assert.False(LandingSiteQuery.TryFind(new PlanetTile(tileId, fixture.Layer), 3, null,
            out PlanetTile found, out LandingSiteResult result));

        Assert.False(result.Found);
        Assert.Equal(LandingSiteFailure.InvalidStart, result.Failure);
        Assert.Equal(0, result.Rings);
        Assert.Equal(PlanetTile.Invalid, found);
    }

    [Fact]
    public void StartOnUnregisteredLayerIsRejectedInsteadOfThrowing()
    {
        using var fixture = new Fixture(3, 3);

        Assert.False(LandingSiteQuery.TryFind(new PlanetTile(0, ForeignLayerId + 999), 3, null,
            out PlanetTile found, out LandingSiteResult result));

        Assert.Equal(LandingSiteFailure.InvalidStart, result.Failure);
        Assert.Equal(PlanetTile.Invalid, found);
    }

    [Fact]
    public void FullyBlockedReachableAreaReportsExhaustedNoSite()
    {
        using var fixture = new Fixture(5, 5);
        for (int cell = 0; cell < fixture.Layer.TilesCount; cell++) fixture.SetImpassable(cell);

        Assert.False(LandingSiteQuery.TryFind(new PlanetTile(12, fixture.Layer), LandingSiteQuery.DefaultMaxRings,
            null, out PlanetTile found, out LandingSiteResult result));

        Assert.False(result.Found);
        Assert.Equal(LandingSiteFailure.NoSite, result.Failure);
        // 5x5 从中心到角格最远 4 圈；第 5 圈 frontier 为空 = 搜索空间穷尽，不是被 maxRings 截断。
        Assert.Equal(4, result.Rings);
        Assert.False(result.HitMaxRings);
        Assert.Equal(PlanetTile.Invalid, found);
    }

    [Fact]
    public void MaxRingsTruncationIsReportedDistinctlyFromExhaustion()
    {
        using var fixture = new Fixture(5, 5);
        for (int cell = 0; cell < fixture.Layer.TilesCount; cell++) fixture.SetImpassable(cell);

        Assert.False(LandingSiteQuery.TryFind(new PlanetTile(12, fixture.Layer), 1,
            null, out PlanetTile found, out LandingSiteResult result));

        Assert.Equal(LandingSiteFailure.NoSite, result.Failure);
        Assert.Equal(1, result.Rings);
        Assert.True(result.HitMaxRings);
        Assert.Equal(PlanetTile.Invalid, found);
    }

    [Fact]
    public void NullWorldIsRejectedInsteadOfThrowing()
    {
        Game previous = Current.Game;
        try
        {
            Current.Game = null;
            Assert.False(LandingSiteQuery.TryFind(new PlanetTile(0, 0), 1, null,
                out PlanetTile found, out LandingSiteResult result));
            Assert.False(result.Found);
            Assert.Equal(LandingSiteFailure.InvalidStart, result.Failure);
            Assert.Equal(PlanetTile.Invalid, found);
        }
        finally { Current.Game = previous; }
    }

    private static bool SkipTextureLoad() => false;

    /// <summary>WorldObject 的静态构造会去 ContentFinder 取命令贴图；headless 宿主里先把它短路。</summary>
    private static void BootstrapWorldObject()
    {
        var bootstrap = new Harmony("pfl.tests.landing-site-query.worldobject");
        bootstrap.Patch(AccessTools.Method(typeof(ContentFinder<Texture2D>), "Get"),
            prefix: new HarmonyMethod(typeof(LandingSiteQueryTests), nameof(SkipTextureLoad)));
        try { RuntimeHelpers.RunClassConstructor(typeof(WorldObject).TypeHandle); }
        finally { bootstrap.UnpatchAll(bootstrap.Id); }
    }

    private static RectangularLayer CreateLayer(int layerId, int columns, int rows)
    {
        var def = new PlanetLayerDef { defName = "PF_LandingQuery" + layerId, tileType = typeof(SurfaceTile) };
        var layer = new RectangularLayer(layerId, def, 20, Vector3.zero, Vector3.forward, 180, 0, 0, 0, 0);
        layer.Configure("landing-query/" + layerId, 0, columns, rows);
        PlanetLayerGridBridge.Initialize(layer, layer.Surface.Geometry);
        return layer;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly CelestialNativeWorldTestScope scope;
        public RectangularLayer Layer { get; }
        public RectangularLayer ForeignLayer { get; }
        private BiomeDef Biome { get; } = new BiomeDef { defName = "PF_LandingQueryBiome" };

        public Fixture(int columns = 5, int rows = 5)
        {
            BootstrapWorldObject();
            scope = new CelestialNativeWorldTestScope();
            Layer = CreateLayer(LayerId, columns, rows);
            ForeignLayer = CreateLayer(ForeignLayerId, 2, 2);
            var layers = (Dictionary<int, PlanetLayer>)scope.Grid.PlanetLayers;
            layers.Add(LayerId, Layer);
            layers.Add(ForeignLayerId, ForeignLayer);
            for (int cell = 0; cell < Layer.TilesCount; cell++)
                Layer.Tiles.Add(new SurfaceTile(new PlanetTile(cell, Layer))
                {
                    PrimaryBiome = Biome,
                    hilliness = Hilliness.Flat
                });
        }

        public void SetImpassable(int cell) => Layer.Tiles[cell].hilliness = Hilliness.Impassable;

        public WorldObject AddWorldObject(int cell)
        {
            var worldObject = new WorldObject();
            SetTile(worldObject, cell);
            Find.WorldObjects.AllWorldObjects.Add(worldObject);
            return worldObject;
        }

        public LandingTransitWorldObject AddMarker(int cell, LandingTaskData task)
        {
            var marker = new LandingTransitWorldObject { Task = task };
            SetTile(marker, cell);
            Find.WorldObjects.AllWorldObjects.Add(marker);
            return marker;
        }

        private void SetTile(WorldObject worldObject, int cell) =>
            AccessTools.Field(typeof(WorldObject), "tile").SetValue(worldObject, new PlanetTile(cell, Layer));

        public void Dispose() => scope.Dispose();
    }
}
