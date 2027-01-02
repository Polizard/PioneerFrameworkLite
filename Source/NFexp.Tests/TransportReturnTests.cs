using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using NFexp.Ground;
using NFexp.Launch;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace NFexp.Tests;

/// <summary>
/// T9 安全返场（P1）：真实来船返航的可得性判定（控制/目标/余油/再入回收设备/脱离状态）、
/// 余油预算、着陆交接凭据（同一 Pawn 与同一批物资，确认接收后才允许清理飞行对象）、
/// 失败结算（真实损毁、不复制幸存者、不填报科研奖励）与运行期未脱离拦截。
/// 不启动游戏；真实地图/再入物理/落地交接链列为 UNCHECKED。
/// </summary>
public sealed class TransportReturnTests
{
    private static Pawn FakePawn(string name, int id) => new()
    {
        def = new ThingDef { defName = name, label = name, category = ThingCategory.Pawn, stackLimit = 1, thingClass = typeof(Pawn) },
        stackCount = 1, thingIDNumber = id
    };

    private static ThingWithComps FakeCargo(string name, int id, int count) => new()
    {
        def = new ThingDef { defName = name, label = name, category = ThingCategory.Item, stackLimit = 99, thingClass = typeof(ThingWithComps) },
        stackCount = count, thingIDNumber = id
    };

    private static CraftCrewHold Hold(out Pawn pawn, out ThingWithComps cargo)
    {
        var hold = new CraftCrewHold(7, 2);
        pawn = FakePawn("T9乘员", 501);
        cargo = FakeCargo("T9物资", 502, 4);
        Assert.True(hold.contents.TryAdd(pawn, false));
        Assert.True(hold.contents.TryAdd(cargo, false));
        return hold;
    }

    private static ReturnCandidateFacts ValidFacts() => new()
    {
        craftId = 7, targetMapId = 55, craftExists = true, ownedByPlayer = true, craftReady = true,
        mapless = true, detached = true, entityPresent = true, groupActive = true, landed = false, hasOrbit = true,
        bodyId = 2, targetBodyId = 2, targetValid = true, targetRecoverySite = true, hasControl = true,
        hasReentryEquipment = true, hasMobility = true, availableDeltaV = 4000.0, requiredDeltaV = 1400.0
    };

    [Fact]
    public void Readiness_RequiresEveryRealCondition_AndReportsEachMissingOne()
    {
        Assert.True(ReturnContract.Evaluate(ValidFacts(), requireDetached: true).ok);

        void Blocked(Action<ReturnCandidateFacts> mutate, string code, bool requireDetached = true)
        {
            ReturnCandidateFacts f = ValidFacts();
            mutate(f);
            ReturnReadiness r = ReturnContract.Evaluate(f, requireDetached);
            Assert.False(r.ok, code + " 应阻止返航");
            Assert.True(r.Has(code), $"缺少阻断码 {code}；实际：{r.Summary}");
        }

        Blocked(f => f.craftExists = false, "missing-craft");
        Blocked(f => f.ownedByPlayer = false, "not-owned");
        Blocked(f => f.craftReady = false, "not-ready");
        Blocked(f => f.mapless = false, "on-map");
        Blocked(f => f.detached = false, "still-docked");
        Blocked(f => f.entityPresent = false, "no-entity");
        Blocked(f => f.groupActive = false, "no-orbit");
        Blocked(f => f.landed = true, "no-orbit");
        Blocked(f => f.hasOrbit = false, "no-orbit");
        Blocked(f => f.hasControl = false, "no-control");
        Blocked(f => f.hasMobility = false, "no-mobility");
        Blocked(f => f.hasReentryEquipment = false, "no-reentry-equipment");
        Blocked(f => f.targetValid = false, "no-target");
        Blocked(f => f.targetBodyId = 3, "no-target");
        Blocked(f => f.targetRecoverySite = false, "no-recovery-site");
        Blocked(f => f.availableDeltaV = 100.0, "low-fuel");
        Blocked(f => f.requiredDeltaV = 0.0, "low-fuel");
        // 校验顺序：缺船时不应再报目标/余油等后续检查（首个真实失败即停止）。
        ReturnCandidateFacts missing = ValidFacts();
        missing.craftExists = false; missing.targetValid = false; missing.availableDeltaV = 0;
        ReturnReadiness first = ReturnContract.Evaluate(missing, true);
        Assert.True(first.Has("missing-craft"));
        Assert.False(first.Has("no-target"));
    }

    [Fact]
    public void PreSeparationShowsWhyReturnIsBlocked_BeforeUndocking()
    {
        // 仍停靠：真正执行时拦截 still-docked；但分离前展示的原因不应只报“还在停靠”，
        // 还要把缺返场设备/无控制等真实不可返航原因提前摆出来。
        ReturnCandidateFacts docked = ValidFacts();
        docked.detached = false;
        docked.hasReentryEquipment = false;
        ReturnReadiness executing = ReturnContract.Evaluate(docked, requireDetached: true);
        Assert.True(executing.Has("still-docked"));
        Assert.True(executing.Has("no-reentry-equipment"));

        ReturnReadiness pre = ReturnContract.Evaluate(docked, requireDetached: false);
        Assert.False(pre.Has("still-docked"));
        Assert.True(pre.Has("no-reentry-equipment"));

        // 仅停靠本身没有其它问题时：分离前无不可返航原因。
        ReturnCandidateFacts healthyDocked = ValidFacts();
        healthyDocked.detached = false;
        Assert.True(ReturnContract.Evaluate(healthyDocked, requireDetached: false).ok);
        Assert.True(ReturnContract.Evaluate(healthyDocked, requireDetached: true).Has("still-docked"));
    }

    [Fact]
    public void FuelBudget_UsesActualMassAndLandingNeeds()
    {
        // 小型载人运输船（6200 干重 + 40000 满罐，ve 3000）：Δv = ve·ln(m/dry)。
        double available = ReturnContract.AvailableDeltaV(6200, 40000, 3000);
        Assert.Equal(3000 * Math.Log(46200.0 / 6200.0), available, 9);
        Assert.True(available > 5900 && available < 6100, available.ToString("0.0"));
        // 真实推重：660 kN / 46200 kg = 14.29 m/s²；重力 8 m/s²。
        double fullAccel = 660000.0 / 46200.0;
        double landing = ReturnContract.LandingBudget(8.0, fullAccel);
        Assert.True(double.IsFinite(landing) && landing > 0);
        double required = ReturnContract.RequiredDeltaV(8.0, fullAccel);
        Assert.Equal(ReturnContract.DeorbitDvMps + ReturnContract.TrimReserveMps + landing, required, 9);
        Assert.True(available > required, $"可返航余油 {available:0} 应大于需求 {required:0}");

        // 余油不足：只剩 800 kg 时 Δv 远不够。
        double starved = ReturnContract.AvailableDeltaV(6200, 800, 3000);
        Assert.True(starved < required);
        ReturnCandidateFacts low = ValidFacts();
        low.availableDeltaV = starved; low.requiredDeltaV = required;
        Assert.True(ReturnContract.Evaluate(low, true).Has("low-fuel"));

        // 着陆预算随重力升高、随可用加速度升高而下降；推重比不足（a ≤ g）不能软着陆。
        Assert.True(ReturnContract.LandingBudget(9.8, fullAccel) > ReturnContract.LandingBudget(1.6, fullAccel));
        Assert.True(ReturnContract.LandingBudget(8.0, 20.0) < ReturnContract.LandingBudget(8.0, 13.0));
        Assert.True(double.IsPositiveInfinity(ReturnContract.LandingBudget(8.0, 8.0)));
        Assert.True(double.IsPositiveInfinity(ReturnContract.LandingBudget(8.0, 4.0)));
        Assert.True(double.IsPositiveInfinity(ReturnContract.RequiredDeltaV(8.0, 8.0)));
    }

    [Fact]
    public void LandingHandoff_KeepsSameCrewAndCargo_AndOnlyCleansUpAfterReceiptIsConfirmed()
    {
        using var w = new World();
        CraftCrewHold hold = Hold(out Pawn pawn, out ThingWithComps cargo);
        IntVec3 cell = new(12, 0, 18);
        Assert.True(ReturnHandoffPlanner.TryPlan(hold, 7, 55, cell, out ReturnHandoffPlan plan, out string error), error);
        Assert.Equal(7, plan.craftId);
        Assert.Equal(55, plan.targetMapId);
        Assert.Equal(cell, plan.cell);
        Assert.Equal(new[] { 501, 502 }, plan.thingIds.OrderBy(x => x).ToArray());
        Assert.Equal(1, plan.crewCount);
        Assert.Equal(1, plan.itemCount);
        Assert.Equal(5, plan.totalStackCount);

        // 同一名乘员、同一批物资全部落在地图（原 Thing 实例、原 thingIDNumber）→ 确认接收，允许清理。
        ReturnHandoffReceipt ok = ReturnHandoffPlanner.Verify(plan, new[] { 501, 502 }, Array.Empty<int>());
        Assert.True(ok.confirmed, ok.reason);
        Assert.Equal(1, ok.deliveredPawns);
        Assert.Equal(1, ok.deliveredItems);
        Assert.Empty(ok.missingIds);
        Assert.Empty(ok.stillOnShip);
        Assert.True(ReturnHandoffPlanner.CanCleanup(ok));
        Assert.Same(pawn, hold.contents.OfType<Pawn>().Single());
        Assert.Same(cargo, hold.contents.OfType<ThingWithComps>().Single(t => !(t is Pawn)));

        // 少一件（物资丢失）：不确认，不清理。
        ReturnHandoffReceipt missing = ReturnHandoffPlanner.Verify(plan, new[] { 501 }, Array.Empty<int>());
        Assert.False(missing.confirmed);
        Assert.Contains(502, missing.missingIds);
        Assert.False(ReturnHandoffPlanner.CanCleanup(missing));

        // 乘员仍在船里（未真正交接）：不确认，不清理。
        ReturnHandoffReceipt stillAboard = ReturnHandoffPlanner.Verify(plan, new[] { 502 }, new[] { 501 });
        Assert.False(stillAboard.confirmed);
        Assert.Contains(501, stillAboard.missingIds);
        Assert.Contains(501, stillAboard.stillOnShip);
        Assert.False(ReturnHandoffPlanner.CanCleanup(stillAboard));

        // 同一 ID 在地图上出现两次（复制）或地图+船里同时出现：不确认。
        ReturnHandoffReceipt duplicated = ReturnHandoffPlanner.Verify(plan, new[] { 501, 501, 502 }, Array.Empty<int>());
        Assert.False(duplicated.confirmed);
        Assert.Contains(501, duplicated.duplicatedIds);
        ReturnHandoffReceipt both = ReturnHandoffPlanner.Verify(plan, new[] { 501, 502 }, new[] { 502 });
        Assert.False(both.confirmed);
        Assert.Contains(502, both.stillOnShip);
        Assert.False(ReturnHandoffPlanner.CanCleanup(both));

        // 空船返航（无容纳舱/空舱）：合法，空清单确认，不要求任何凭空对象。
        Assert.True(ReturnHandoffPlanner.TryPlan(null, 8, 55, cell, out ReturnHandoffPlan empty, out string emptyError), emptyError);
        Assert.Empty(empty.thingIds);
        Assert.True(ReturnHandoffPlanner.Verify(empty, Array.Empty<int>(), Array.Empty<int>()).confirmed);

        // 目标格/目标图非法：显式失败，不生成计划。
        Assert.False(ReturnHandoffPlanner.TryPlan(hold, 7, -1, cell, out _, out string mapError));
        Assert.False(string.IsNullOrWhiteSpace(mapError));
        Assert.False(ReturnHandoffPlanner.TryPlan(hold, 7, 55, IntVec3.Invalid, out _, out string cellError));
        Assert.False(string.IsNullOrWhiteSpace(cellError));
    }

    [Fact]
    public void FailureSettlesRealLoss_WithoutHandoffOrScienceRewardAndNeverCopiesSurvivors()
    {
        using var w = new World();
        CraftCrewHold hold = Hold(out _, out _);
        // 撞击坠毁：真实损毁 —— 舱内乘员/物资随船损失，不做交接，不填科研数据。
        ReturnFailureSettlement crash = ReturnFailureRules.Settle(ReturnFailureCause.Crashed, hold, "impact 5116.7 m/s");
        Assert.False(crash.handoffAllowed);
        Assert.True(crash.destroyHoldContents);
        Assert.True(crash.destroyGroup);
        Assert.True(crash.craftLost);
        Assert.Equal(1, crash.lostPawns);
        Assert.Equal(1, crash.lostItems);
        Assert.Equal(0.0, crash.dataGain, 9);
        Assert.Contains("5116.7", crash.reason);

        // 失联/编队消失：同样按损毁收束（不假设有人幸存）。
        ReturnFailureSettlement lost = ReturnFailureRules.Settle(ReturnFailureCause.Lost, hold, "group gone");
        Assert.False(lost.handoffAllowed);
        Assert.True(lost.destroyHoldContents);
        Assert.Equal(1, lost.lostPawns);
        Assert.Equal(0.0, lost.dataGain, 9);

        // 未落在目标殖民地（异地安全着陆）：失败、不交接、不复制，但人/物仍留在真实容器中不清空。
        ReturnFailureSettlement missed = ReturnFailureRules.Settle(ReturnFailureCause.MissedHome, hold, "landed elsewhere");
        Assert.False(missed.handoffAllowed);
        Assert.False(missed.destroyHoldContents);
        Assert.False(missed.destroyGroup);
        Assert.False(missed.craftLost);
        Assert.Equal(0, missed.lostPawns);
        Assert.Equal(0, missed.lostItems);
        Assert.Equal(0.0, missed.dataGain, 9);
        Assert.Equal(2, hold.contents.Count);

        // 取消（尚未离轨）：不损毁、不交接、无数据。
        ReturnFailureSettlement cancelled = ReturnFailureRules.Settle(ReturnFailureCause.Cancelled, hold, "cancelled");
        Assert.False(cancelled.handoffAllowed);
        Assert.False(cancelled.destroyHoldContents);
        Assert.False(cancelled.destroyGroup);
        Assert.Equal(0, cancelled.lostPawns);
        Assert.Equal(0.0, cancelled.dataGain, 9);
    }

    private sealed class World : IDisposable
    {
        private readonly Game? previous;
        public readonly Game Game;
        public readonly CraftRegistry Registry;
        public readonly SpaceGameComp Space;
        public readonly CraftDockingLedger Ledger;
        public readonly TransportReturnService Returns;
        public readonly CraftCrewContainmentService Containment;

        public World()
        {
            previous = Current.Game;
            Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            Game.components = new List<GameComponent>();
            Game.uniqueIDsManager = new UniqueIDsManager();
            typeof(Game).GetField("maps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(Game, new List<Map>());
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var ticks = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager));
            typeof(TickManager).GetField("ticksGameInt", flags)!.SetValue(ticks, 0);
            typeof(Game).GetField("tickManager", flags)!.SetValue(Game, ticks);
            Current.Game = Game;
            Registry = CraftRegistry.Require();
            Space = new SpaceGameComp(Game);
            Game.components.Add(Space);
            Ledger = new CraftDockingLedger(Game);
            Game.components.Add(Ledger);
            Containment = CraftCrewContainmentService.Require();
            Returns = new TransportReturnService(Game);
            Game.components.Add(Returns);
        }

        public void Dispose() => Current.Game = previous;

        public CraftRecord ShipInOrbit(string name, int entityId, int groupId)
        {
            CraftRecord craft = Registry.CreateCraft(null, CraftKind.Ship, name, factionId: 0);
            craft.hullBounds = new System.Numerics.Vector3(6f, 4f, 6f);
            craft.state = CraftState.Ready;
            craft.capabilities = CraftCapabilities.Mobility | CraftCapabilities.Autonomous | CraftCapabilities.RemoteControl
                | CraftCapabilities.Communication | CraftCapabilities.Recovery;
            craft.dockingInterfaces.Add(Port("port"));
            var group = new SpaceEntityGroup(groupId, 0)
            {
                IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 0,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)new DVector3(7_000_000, 0, 0),
                    velocitySystem = (SystemVec3)new DVector3(0, 0, 7500), rotation = DQuaternion.identity
                }
            };
            Space.RegisterGroup(group);
            var part = new SpacePart { partId = entityId, defName = "test-hull", positionShip = DVector3.zero, boundsSizeShip = new DVector3(2, 2, 2) };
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
            return craft;
        }

        public CraftRecord StationWithPort(string name)
        {
            CraftRecord station = Registry.CreateCraft(null, CraftKind.Station, name, factionId: 0, isBaseCraft: true);
            station.hullBounds = new System.Numerics.Vector3(6f, 4f, 6f);
            station.capabilities = CraftCapabilities.DockHost;
            station.dockingInterfaces.Add(Port("port-a"));
            const int entityId = 8001, groupId = 800;
            var group = new SpaceEntityGroup(groupId, 0)
            {
                IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 0,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)new DVector3(7_000_000, 0, 0),
                    velocitySystem = (SystemVec3)new DVector3(0, 0, 7500), rotation = DQuaternion.identity
                }
            };
            Space.RegisterGroup(group);
            var part = new SpacePart { partId = entityId, defName = "test-hull", positionShip = DVector3.zero, boundsSizeShip = new DVector3(2, 2, 2) };
            var entity = new SpaceEntity(entityId, 0)
            {
                GroupId = groupId, HasMap = false, IsMovable = true, IsAffectedByGravity = true,
                CanInteract = false, IsSelectable = true
            };
            entity.SetParts(new List<SpacePart> { part });
            Space.RegisterEntity(entity);
            group.AddEntity(entityId);
            station.entityId = entityId;
            station.groupId = groupId;
            return station;
        }

        private static CraftPartInterfaceDef Port(string id) => new()
        {
            id = id, kind = CraftMountKind.Docking, x = 3, y = 0, z = 0, normalX = 1, normalY = 0, normalZ = 0,
            upX = 0, upY = 0, upZ = 1, width = 2f, height = 2f, channelMinLength = 1f, channelMaxLength = 2f,
            supportsTraversable = true, supportsMechanical = true, sharePower = true, shareFuel = true, shareCargo = true
        };
    }

    [Fact]
    public void RuntimeReadiness_RequiresDetachedRealShip_AndReportsPreSeparationReasons()
    {
        using var w = new World();
        CraftRecord station = w.StationWithPort("首站");
        CraftRecord ship = w.ShipInOrbit("运输船", 9001, 900);

        // 停靠在站：真正执行被 still-docked 拦住；分离前展示仍给出其它不可返航原因（此处缺目标地图）。
        CraftDockResult docked = CraftDockingService.Dock(station.craftId, ship.craftId, new DockRequest
        {
            mode = DockMode.Mechanical,
            hostPort = new PortRef(station.craftId, "port-a"),
            visitorPort = new PortRef(ship.craftId, "port")
        });
        Assert.True(docked.success, docked.message);
        CraftDockRelation rel = w.Ledger.FindAll(station.craftId).Single(r => r.visitorCraftId == ship.craftId);

        ReturnReadiness executing = w.Returns.Evaluate(ship.craftId, -1, requireDetached: true, playerFactionId: 0);
        Assert.True(executing.Has("still-docked"), executing.Summary);
        Assert.True(executing.Has("no-target"), executing.Summary);
        ReturnReadiness pre = w.Returns.Evaluate(ship.craftId, -1, requireDetached: false, playerFactionId: 0);
        Assert.False(pre.Has("still-docked"), pre.Summary);
        Assert.True(pre.Has("no-target"), pre.Summary);
        // 已具备控制/再入回收设备/真实在轨与脱离以外的条件，不应误报这些原因。
        Assert.False(pre.Has("no-control"), pre.Summary);
        Assert.False(pre.Has("no-reentry-equipment"), pre.Summary);
        Assert.False(pre.Has("no-orbit"), pre.Summary);

        // 未脱离不能启动返航；失败不留下活跃返航状态。
        Assert.False(w.Returns.TryBegin(ship.craftId, -1, 0, out TransportReturnState? blocked, out string blockedWhy));
        Assert.Null(blocked);
        Assert.False(string.IsNullOrWhiteSpace(blockedWhy));
        Assert.Null(w.Returns.FindActive(ship.craftId));

        // 单船离站后：不再有 still-docked（其它真实缺项仍在）。
        CraftDockResult undock = CraftDockingService.UndockRelation(rel.relationId, ship.craftId);
        Assert.True(undock.success, undock.message);
        Assert.True(w.Ledger.FindAll(ship.craftId).Count == 0);
        ReturnReadiness detachedEval = w.Returns.Evaluate(ship.craftId, -1, requireDetached: true, playerFactionId: 0);
        Assert.False(detachedEval.Has("still-docked"), detachedEval.Summary);
        Assert.True(detachedEval.Has("no-target"), detachedEval.Summary);

        // 缺返场/回收设备（去掉 Recovery）→ 分离前后都能提前看到原因。
        ship.capabilities &= ~CraftCapabilities.Recovery;
        Assert.True(w.Returns.Evaluate(ship.craftId, -1, requireDetached: false, playerFactionId: 0).Has("no-reentry-equipment"));
        // 缺控制（只剩推进与回收）→ no-control。
        ship.capabilities = CraftCapabilities.Mobility | CraftCapabilities.Recovery;
        Assert.True(w.Returns.Evaluate(ship.craftId, -1, requireDetached: false, playerFactionId: 0).Has("no-control"));
        // 不存在的船：明确失败，不创建状态。
        Assert.False(w.Returns.TryBegin(424242, -1, 0, out _, out string missingWhy));
        Assert.False(string.IsNullOrWhiteSpace(missingWhy));
    }
}
