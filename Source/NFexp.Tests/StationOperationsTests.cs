using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using NFexp.Ground;
using NFexp.UI;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace NFexp.Tests;

/// <summary>
/// T9 日常运行（站点界面数据）：剩余口位、待补给量（按单船罐实例，不抽同组第三艘的油）、
/// 人员轮换摘要、受阻订单与返航候选。只读辅助逻辑，不新建工人调度；真实 UI/地图另列 UNCHECKED。
/// </summary>
public sealed class StationOperationsTests
{
    private sealed class World : IDisposable
    {
        private readonly Game? previous;
        public readonly Game Game;
        public readonly CraftRegistry Registry;
        public readonly SpaceGameComp Space;
        public readonly CraftDockingLedger Ledger;
        public readonly CraftCrewContainmentService Containment;

        public World()
        {
            previous = Current.Game;
            Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            Game.components = new List<GameComponent>();
            Game.uniqueIDsManager = new UniqueIDsManager();
            typeof(Game).GetField("maps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(Game, new List<Map>());
            Current.Game = Game;
            Registry = CraftRegistry.Require();
            Space = new SpaceGameComp(Game);
            Game.components.Add(Space);
            Ledger = new CraftDockingLedger(Game);
            Game.components.Add(Ledger);
            Containment = CraftCrewContainmentService.Require();
        }

        public void Dispose() => Current.Game = previous;

        public (CraftRecord craft, SpaceEntity entity) CraftInGroup(string name, int groupId, int entityId, double fuelKg, double capacityKg, CraftKind kind = CraftKind.Ship)
        {
            CraftRecord craft = Registry.CreateCraft(null, kind, name, factionId: 0, isBaseCraft: kind == CraftKind.Station);
            craft.hullBounds = new System.Numerics.Vector3(6f, 4f, 6f);
            craft.capabilities = kind == CraftKind.Station ? CraftCapabilities.DockHost : CraftCapabilities.Mobility | CraftCapabilities.Autonomous | CraftCapabilities.Recovery;
            if (kind != CraftKind.Station) craft.state = CraftState.Ready;
            var group = Space.GetGroupById(groupId);
            if (group == null)
            {
                group = new SpaceEntityGroup(groupId, 0)
                {
                    IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 0,
                    CurrentOrbit = new OrbitState
                    {
                        positionSystem = (SystemVec3)new DVector3(7_000_000, 0, 0),
                        velocitySystem = (SystemVec3)new DVector3(0, 0, 7500), rotation = DQuaternion.identity
                    }
                };
                Space.RegisterGroup(group);
            }
            var part = new SpacePart { partId = entityId, defName = "test-tank", positionShip = DVector3.zero, boundsSizeShip = new DVector3(1, 1, 1) };
            part.AddComponent(new PropellantTankComponentData { propellantDefName = "PF_Propellant_Chemical", capacityKg = capacityKg, massKg = fuelKg });
            var entity = new SpaceEntity(entityId, 0)
            {
                GroupId = groupId, HasMap = false, IsMovable = true, IsAffectedByGravity = true,
                CanInteract = false, IsSelectable = true
            };
            entity.SetParts(new List<SpacePart> { part });
            Space.RegisterEntity(entity);
            group.AddEntity(entityId);
            craft.entityId = entityId;
            craft.groupId = groupId;
            return (craft, entity);
        }

    }

    private static CraftPartInterfaceDef Port(string id) => new()
    {
        id = id, kind = CraftMountKind.Docking, x = 3, y = 0, z = 0, normalX = 1, normalY = 0, normalZ = 0,
        upX = 0, upY = 0, upZ = 1, width = 2f, height = 2f, channelMinLength = 1f, channelMaxLength = 2f,
        supportsTraversable = true, supportsMechanical = true, sharePower = true, shareFuel = true, shareCargo = true
    };

    private static Pawn FakePawn(string name, int id) => new()
    {
        def = new ThingDef { defName = name, label = name, category = ThingCategory.Pawn, stackLimit = 1, thingClass = typeof(Pawn) },
        stackCount = 1, thingIDNumber = id
    };

    [Fact]
    public void SupplyLine_UsesPerCraftTanks_NotWholeGroup_AndRespectsReserve()
    {
        using var w = new World();
        (CraftRecord donor, _) = w.CraftInGroup("补给船", 700, 7001, 80_000, 100_000);
        w.CraftInGroup("同组第三艘", 700, 7002, 90_000, 100_000);
        (CraftRecord receiver, _) = w.CraftInGroup("受油船", 701, 7011, 0, 100_000);

        // 供体只按自己船的罐汇总：80 t / 100 t（同组第三艘的 90 t 绝不计入）。保留 20% → 最多 60 t；请求 5 t → 5 t。
        StationSupplyLine line = StationOperations.SupplyLine(w.Space, donor, receiver);
        Assert.Equal(donor.craftId, line.donorCraftId);
        Assert.Equal(receiver.craftId, line.receiverCraftId);
        Assert.Equal(80_000, line.donorFuelKg, 6);
        Assert.Equal(100_000, line.donorCapacityKg, 6);
        Assert.Equal(0, line.receiverFuelKg, 6);
        Assert.Equal(100_000, line.receiverCapacityKg, 6);
        Assert.Equal(DockingSupplyService.DefaultTransferKg, line.amountKg, 6);
        Assert.Contains("补给船", line.title);
        Assert.Contains("受油船", line.title);

        // 供体只剩 21 t（保留 20 t）→ 最多 1 t。
        (CraftRecord low, _) = w.CraftInGroup("低油船", 702, 7012, 21_000, 100_000);
        Assert.Equal(1000.0, StationOperations.SupplyLine(w.Space, low, receiver).amountKg, 6);
        // 受体满载（保留 5% 余量）→ 0，不产生可执行补给。
        (CraftRecord full, _) = w.CraftInGroup("满油船", 703, 7013, 97_000, 100_000);
        Assert.Equal(0.0, StationOperations.SupplyLine(w.Space, donor, full).amountKg, 6);
        // 无实体/空参数：明确 0，不退回整组求和。
        CraftRecord ghost = w.Registry.CreateCraft(null, CraftKind.Ship, "无实体", factionId: 0);
        Assert.Equal(0.0, StationOperations.SupplyLine(w.Space, ghost, receiver).amountKg, 6);
        Assert.Equal(0.0, StationOperations.SupplyLine(null, donor, receiver).amountKg, 6);
    }

    [Fact]
    public void FreePorts_DropByOnePerSingleShipDock_AndStayStableForOtherPorts()
    {
        using var w = new World();
        (CraftRecord station, _) = w.CraftInGroup("首站", 800, 8001, 0, 0, CraftKind.Station);
        CraftDockingService.AddDockingInterface(station, "port-a", new System.Numerics.Vector3(3f, 0f, 0f), System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, shareFuel: true);
        CraftDockingService.AddDockingInterface(station, "port-b", new System.Numerics.Vector3(-3f, 0f, 0f), -System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, shareFuel: true);
        (CraftRecord shipA, _) = w.CraftInGroup("来船A", 801, 8011, 5000, 10000);
        shipA.dockingInterfaces.Add(Port("port"));
        (CraftRecord shipB, _) = w.CraftInGroup("来船B", 802, 8021, 5000, 10000);
        shipB.dockingInterfaces.Add(Port("port"));
        Assert.Equal(2, StationOperations.FreePortCount(station));
        Assert.Equal(2, StationOperations.PortLines(station).Count);

        CraftDockResult first = CraftDockingService.Dock(station.craftId, shipA.craftId, new DockRequest
        {
            mode = DockMode.Mechanical,
            hostPort = new PortRef(station.craftId, "port-a"),
            visitorPort = new PortRef(shipA.craftId, "port")
        });
        Assert.True(first.success, first.message);
        Assert.Equal(1, StationOperations.FreePortCount(station));
        string[] lines = StationOperations.PortLines(station).ToArray();
        Assert.Contains(lines, l => l.Contains("port-a") && l.Contains("来船A"));
        Assert.Contains(lines, l => l.Contains("port-b"));

        CraftDockResult second = CraftDockingService.Dock(station.craftId, shipB.craftId, new DockRequest
        {
            mode = DockMode.Mechanical,
            hostPort = new PortRef(station.craftId, "port-b"),
            visitorPort = new PortRef(shipB.craftId, "port")
        });
        Assert.True(second.success, second.message);
        Assert.Equal(0, StationOperations.FreePortCount(station));

        // 单船离站只释放这一条关系：A 离站后 B 仍占用 port-b，空出 1 口。
        CraftDockRelation relA = w.Ledger.FindAll(station.craftId).Single(r => r.visitorCraftId == shipA.craftId);
        CraftDockResult undock = CraftDockingService.UndockRelation(relA.relationId, shipA.craftId);
        Assert.True(undock.success, undock.message);
        Assert.Equal(1, StationOperations.FreePortCount(station));
        Assert.NotNull(w.Ledger.FindAll(station.craftId).SingleOrDefault(r => r.visitorCraftId == shipB.craftId));
        Assert.Equal(-1, StationOperations.FreePortCount(null));
    }

    [Fact]
    public void BlockedOrders_SurfaceOnlyRealBlockedNonTerminalOrders()
    {
        var orders = new List<GroundOrderRecord>
        {
            new() { orderId = 1, designName = "核心舱", phase = GroundOrderPhase.Building, lastReason = "成品已登记，等待合法待装位：请腾空工位附近空地（工位暂被占用）。" },
            new() { orderId = 2, designName = "运载器", phase = GroundOrderPhase.Building, lastReason = "施工中" },
            new() { orderId = 3, designName = "运载器", phase = GroundOrderPhase.Built, lastReason = "就绪" },
            new() { orderId = 4, designName = "旧箭", phase = GroundOrderPhase.Launched, lastReason = "已离台，自动程序接管" },
            new() { orderId = 5, designName = "核心舱", phase = GroundOrderPhase.Building, lastReason = "缺少待装位：请腾空工位附近空地。" },
            new() { orderId = 6, designName = "运输", phase = GroundOrderPhase.Building, lastReason = "运载器施工中；核心舱已预留待装位" },
            new() { orderId = 7, designName = "失败单", phase = GroundOrderPhase.Failed, lastReason = "工位施工已被取消" },
            new() { orderId = 8, designName = "倒计时", phase = GroundOrderPhase.Countdown, lastReason = "倒计时中，等待操作员到岗" },
            new() { orderId = 9, designName = "空原因", phase = GroundOrderPhase.Built, lastReason = "" }
        };
        List<StationOrderLine> blocked = StationOperations.BlockedOrders(orders);
        Assert.Equal(new[] { 1, 5, 8 }, blocked.Select(b => b.orderId).OrderBy(x => x).ToArray());
        Assert.All(blocked, b => Assert.False(string.IsNullOrWhiteSpace(b.reason)));
        Assert.Contains(blocked, b => b.orderId == 1 && b.title.Contains("核心舱"));
        Assert.False(StationOperations.IsBlockedOrder(null));
        Assert.Empty(StationOperations.BlockedOrders((IEnumerable<GroundOrderRecord?>?)null));
    }

    [Fact]
    public void Rotation_ReportsRealShipCrewSeatsAndStationSideAvailability()
    {
        using var w = new World();
        (CraftRecord station, _) = w.CraftInGroup("首站", 810, 8101, 0, 0, CraftKind.Station);
        (CraftRecord ship, _) = w.CraftInGroup("小型载人", 811, 8111, 5000, 40000);
        CraftCrewHold hold = w.Containment.EnsureHold(ship.craftId, 2);
        Assert.True(hold.contents.TryAdd(FakePawn("T9殖民者", 601), false));

        StationRotationLine line = StationOperations.Rotation(station, ship, "rel-1");
        Assert.Equal("rel-1", line.relationId);
        Assert.Equal(1, line.shipCrew);
        Assert.Equal(2, line.shipSeats);
        Assert.False(line.stationKnown); // 站图未加载时不猜站内人数
        Assert.Equal(0, line.stationCrew);
        Assert.Contains("小型载人", line.title);

        // 无容纳舱的船：0 人 0 座（不虚构座位）。
        (CraftRecord empty, _) = w.CraftInGroup("货船", 812, 8121, 5000, 40000);
        StationRotationLine none = StationOperations.Rotation(station, empty, "rel-2");
        Assert.Equal(0, none.shipCrew);
        Assert.Equal(0, none.shipSeats);
    }

    [Fact]
    public void ReturnCandidates_ListOwnedOrbitalMaplessShips_IncludingDocked_ButNotStations()
    {
        using var w = new World();
        (CraftRecord station, SpaceEntity stationEntity) = w.CraftInGroup("首站", 820, 8201, 0, 0, CraftKind.Station);
        station.mapId = 77; // 有独立站图 → 不是返航候选
        (CraftRecord shipA, _) = w.CraftInGroup("运输船A", 821, 8211, 20000, 40000);
        shipA.dockingInterfaces.Add(Port("port"));
        (CraftRecord shipB, _) = w.CraftInGroup("运输船B", 822, 8221, 20000, 40000);
        (CraftRecord undefined, _) = w.CraftInGroup("建造中", 823, 8231, 0, 0);
        undefined.state = CraftState.UnderConstruction;
        // 把 shipA 停靠到首站：仍应在返航候选里，以便分离前显示原因。
        CraftDockingService.AddDockingInterface(station, "port-a", new System.Numerics.Vector3(3f, 0f, 0f), System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, shareFuel: true);
        CraftDockResult dock = CraftDockingService.Dock(station.craftId, shipA.craftId, new DockRequest
        {
            mode = DockMode.Mechanical,
            hostPort = new PortRef(station.craftId, "port-a"),
            visitorPort = new PortRef(shipA.craftId, "port")
        });
        Assert.True(dock.success, dock.message);

        List<CraftRecord> candidates = StationOperations.ReturnCandidates(0);
        Assert.Equal(new[] { shipA.craftId, shipB.craftId }, candidates.Select(c => c.craftId).OrderBy(x => x).ToArray());
        Assert.DoesNotContain(station.craftId, candidates.Select(c => c.craftId));
        Assert.DoesNotContain(undefined.craftId, candidates.Select(c => c.craftId));
        Assert.NotNull(stationEntity);
    }

    [Fact]
    public void StationPanelAction_IsRegistered_AndShowsOnlyForDeployedStationGroup()
    {
        using var w = new World();
        (CraftRecord station, _) = w.CraftInGroup("首站", 830, 8301, 0, 0, CraftKind.Station);
        station.mapId = 77; // 已部署站图
        StationOperationsRules.EnsureRegistered();
        Assert.NotNull(SpaceGroupPanelActionRegistry.Find(StationOperationsPanelAction.ActionId));
        var action = new StationOperationsPanelAction();
        var context = new SpaceGroupPanelActionContext { groupId = 830, mapIds = new[] { 77 } };
        Assert.True(action.TryGetButton(context, out string label, out string tooltip));
        Assert.False(string.IsNullOrWhiteSpace(label));
        Assert.False(string.IsNullOrWhiteSpace(tooltip));
        Assert.Equal(station.craftId, StationOperationsPanelAction.FindStation(context));
        // 非站体编组（或空上下文）不显示站点运行入口。
        Assert.False(action.TryGetButton(new SpaceGroupPanelActionContext { groupId = 999 }, out _, out _));
        Assert.Equal(-1, StationOperationsPanelAction.FindStation(null));
    }
}
