using System;
using System.Collections.Generic;
using NFexp.Ground;
using PioneerFramework;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace NFexp.Tests;

/// <summary>T6：船站转运规划的纯逻辑（不建真实 Map）；真实站图接收格/真空与自动卸载全链路需游戏内验收。</summary>
public sealed class DockTransferPlannerTests
{
    private sealed class World : IDisposable
    {
        private readonly Game? previous;
        public readonly Game Game;
        public readonly CraftRegistry Registry;
        public readonly DockTransferService Transfers;

        public World()
        {
            previous = Current.Game;
            Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
            Game.components = new List<GameComponent>();
            Current.Game = Game;
            Registry = CraftRegistry.Require();
            Transfers = DockTransferService.Require();
        }

        public void Dispose() => Current.Game = previous;
    }

    private static CraftDockRelation Relation(CraftRecord host, CraftRecord visitor) => new()
    {
        relationId = "rel-1", operationId = "op-1",
        hostCraftId = host.craftId, visitorCraftId = visitor.craftId,
        hostPortId = "port-a", visitorPortId = "port-a",
        mode = DockMode.Mechanical, capabilities = DockTransferCapabilities.Cargo | DockTransferCapabilities.Boarding
    };

    [Fact]
    public void StationShipResolution_RequiresExactlyOneMappedSide()
    {
        using var world = new World();
        CraftRecord station = world.Registry.CreateCraft(null, CraftKind.Station, "站", factionId: 0, isBaseCraft: true);
        CraftRecord ship = world.Registry.CreateCraft(null, CraftKind.Ship, "船", factionId: 0);
        station.mapId = 77; // 只需要“有图”这一事实；不加载真实 Map
        Assert.True(DockTransferPlanner.TryFindStationAndShip(Relation(station, ship), out CraftRecord? foundStation, out CraftRecord? foundShip, out string error), error);
        Assert.Same(station, foundStation);
        Assert.Same(ship, foundShip);

        // 反向：站是 visitor 也能识别。
        Assert.True(DockTransferPlanner.TryFindStationAndShip(Relation(ship, station), out CraftRecord? station2, out CraftRecord? ship2, out string error2), error2);
        Assert.Same(station, station2);
        Assert.Same(ship, ship2);

        CraftRecord maplessA = world.Registry.CreateCraft(null, CraftKind.Ship, "无图甲", factionId: 0);
        CraftRecord maplessB = world.Registry.CreateCraft(null, CraftKind.Ship, "无图乙", factionId: 0);
        Assert.False(DockTransferPlanner.TryFindStationAndShip(Relation(maplessA, maplessB), out _, out _, out string noMap));
        Assert.Contains("都没有独立地图", noMap);

        CraftRecord station2Craft = world.Registry.CreateCraft(null, CraftKind.Station, "站2", factionId: 0, isBaseCraft: true);
        station2Craft.mapId = 77;
        Assert.False(DockTransferPlanner.TryFindStationAndShip(Relation(station, station2Craft), out _, out _, out string shared));
        Assert.Contains("共享同一张地图", shared);

        station2Craft.mapId = 88;
        Assert.False(DockTransferPlanner.TryFindStationAndShip(Relation(station, station2Craft), out _, out _, out string separate));
        Assert.Contains("各有独立地图", separate);
    }

    [Fact]
    public void BuildRequest_ForMaplessTarget_NeedsNoReceiveCell_AndMappedTargetRequiresLoadedMap()
    {
        using var world = new World();
        CraftRecord station = world.Registry.CreateCraft(null, CraftKind.Station, "站", factionId: 0, isBaseCraft: true);
        CraftRecord ship = world.Registry.CreateCraft(null, CraftKind.Ship, "船", factionId: 0);
        CraftDockRelation relation = Relation(station, ship);

        Assert.True(DockTransferPlanner.TryBuildRequest(relation, station.craftId, ship.craftId, out CraftTransferRequest? request, out string error), error);
        Assert.NotNull(request);
        Assert.Equal(station.craftId, request!.hostCraftId);
        Assert.Equal(ship.craftId, request.visitorCraftId);
        Assert.Equal("port-a", request.hostPortId);
        Assert.Equal("port-a", request.visitorPortId);
        Assert.Equal(station.craftId, request.sourceCraftId);
        Assert.Equal(ship.craftId, request.targetCraftId);
        Assert.Equal(IntVec3.Invalid, request.cell);

        // 目标有图但地图未加载：必须明确失败（不猜随机接收格）。
        station.mapId = 77;
        Assert.False(DockTransferPlanner.TryBuildRequest(relation, ship.craftId, station.craftId, out CraftTransferRequest? mapped, out string mappedError));
        Assert.Null(mapped);
        Assert.Contains("未加载", mappedError);

        // 站内接收格：无地图/无对接口建筑时明确失败。
        Assert.False(DockTransferPlanner.TryResolveStationCell(station, "port-a", out IntVec3 cell, out string cellError));
        Assert.Equal(IntVec3.Invalid, cell);
        Assert.Contains("未加载", cellError);
    }

    [Fact]
    public void AutoUnloadPreference_IsPerCraft_AndLastRecordIsReadable()
    {
        using var world = new World();
        Assert.False(world.Transfers.IsAutoUnloadEnabled(101));
        world.Transfers.SetAutoUnload(101, true);
        world.Transfers.SetAutoUnload(202, false);
        Assert.True(world.Transfers.IsAutoUnloadEnabled(101));
        Assert.False(world.Transfers.IsAutoUnloadEnabled(202));
        world.Transfers.SetAutoUnload(101, false);
        Assert.False(world.Transfers.IsAutoUnloadEnabled(101));
        Assert.Null(world.Transfers.LastAutoUnload("none"));
    }
}
