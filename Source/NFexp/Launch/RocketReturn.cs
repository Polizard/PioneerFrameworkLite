using System;
using System.Collections.Generic;
using NFexp.Ground;
using NFexp.UI;
using PioneerFramework;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace NFexp.Launch;

/// <summary>飞行判定归 PFL。这里只把原工位、飞行编号与返场箭体关联，不持有第二份载荷。</summary>
public static class RocketReturn
{
    public const string RocketDef = "DMSNF_ReturningRocket";
    public const int SettleTicks = 90;

    public static Map? Home(LaunchRecord flight, CelestialBodyManager? manager)
    {
        var map = CraftRegistry.FindMap(flight.mapId);
        if (map == null || manager == null || !map.Tile.Valid ||
            GetSurfaceState.GetLayerForBody(manager, flight.targetBodyId) != map.Tile.Layer) return null;
        if (flight.homeTileId < 0) flight.homeTileId = map.Tile;
        return flight.homeTileId == (int)map.Tile ? map : null;
    }

    public static bool PlanFor(SpaceGameComp space, SpaceEntityGroup group, LaunchRecord flight,
        CelestialBodyManager? manager, IPropulsionSource? source, double tick, out ReturnPlanner planner, out double budget)
    {
        planner = default;
        budget = 0;
        if (source == null || manager == null || group.CelestialBodyId != flight.targetBodyId ||
            Home(flight, manager) is not { } map) return false;
        // 试验任务沿用原阻力面积口径（探空 10 m²，其余 40 m²）。
        return PlanFor(space, group, flight.targetBodyId, flight.homeTileId,
            flight.missionKind == FirstFlightPreset.MissionSounding ? 10.0 : 40.0,
            manager, source, tick, out planner, out budget);
    }

    /// <summary>
    /// T9 通用返场预报：真实来船（craftId）不依赖 LaunchRecord，只按目标天体/目标地块/实际质量与推进源预报。
    /// 只读计算；运动、耗料、碰撞仍由 PFL 执行。目标地块按天体图层解析，不要求目标地图当时已加载。
    /// </summary>
    public static bool PlanFor(SpaceGameComp space, SpaceEntityGroup group, int targetBodyId, int homeTileId, double area,
        CelestialBodyManager? manager, IPropulsionSource? source, double tick, out ReturnPlanner planner, out double budget)
    {
        planner = default;
        budget = 0;
        if (source == null || manager == null || group.CelestialBodyId != targetBodyId || homeTileId < 0) return false;
        if (manager.GetBodyById(targetBodyId) is not { } body) return false;
        PlanetLayer? layer = GetSurfaceState.GetLayerForBody(manager, targetBodyId);
        if (layer == null || homeTileId >= layer.TilesCount) return false;
        var tile = new PlanetTile(homeTileId, layer);
        double dry = 0, flow = 0, thrust = 0;
        foreach (int id in group.GetEntityIds()) dry += space.GetEntityById(id)?.TotalMass ?? 0;
        for (int i = 0; i < source.Networks.Count; i++)
        {
            flow += source.Networks[i].MassFlow;
            thrust += source.Networks[i].Thrust;
        }
        double mass = dry + source.TotalPropellantMass;
        if (!(flow > 0 && thrust > 0 && dry > 0 && mass > dry)) return false;
        double exhaust = thrust / flow;
        budget = exhaust * Math.Log(mass / dry);
        var home = GetSurfaceState.TileToEci(tile, manager, targetBodyId, tick);
        var x = GetSurfaceState.CoRotationVelocity(manager, targetBodyId, DVector3.right, tick);
        var y = GetSurfaceState.CoRotationVelocity(manager, targetBodyId, DVector3.up, tick);
        var spin = new DVector3(y.z, -x.z, x.y);
        // 面积仅用于预报（试验箭按箱体横向翻滚的平均有效阻力面积；真实来船用实际/约定面积）。实际受力由 PFL 按实时姿态计算。
        planner = new ReturnPlanner(body.radius, space.GetBodyGM(targetBodyId), body.Atmosphere,
            spin, home, area, mass, exhaust);
        return true;
    }

    // 部分世界只生成一片地表。即使远在未生成区域，最近地块仍可能是边境殖民地。
    // 先用地块的实际顶点限定范围，再由 PFL 查询星下点。远处飞过时无需每帧扫描全图。
    public static double TileExtentSquared(PlanetTile tile)
    {
        var vertices = new List<UnityEngine.Vector3>(6);
        tile.Layer.GetTileVertices(tile, vertices);
        var center = GetSurfaceState.TileToFixedPosition(tile.Layer, tile, 1);
        double extent = 0;
        foreach (var vertex in vertices)
        {
            var edge = new DVector3(vertex.x, vertex.y, vertex.z).normalized;
            extent = Math.Max(extent, (center - edge).sqrMagnitude);
        }
        return extent;
    }

    public static bool WithinHomeExtent(LaunchRecord flight, SpaceEntityGroup group, CelestialBodyManager manager, Map map)
    {
        if (flight.homeExtentSquared <= 0) flight.homeExtentSquared = TileExtentSquared(map.Tile);
        return WithinHomeExtent(group, manager, map, group.CelestialBodyId, flight.homeExtentSquared);
    }

    /// <summary>真实来船/试验段共用：按目标图与给定地块范围判断是否在目标殖民地范围内。</summary>
    public static bool WithinHomeExtent(SpaceEntityGroup group, CelestialBodyManager manager, Map map, int targetBodyId, double homeExtentSquared)
    {
        double extent = homeExtentSquared > 0 ? homeExtentSquared : TileExtentSquared(map.Tile);
        var home = GetSurfaceState.TileToEci(map.Tile, manager, targetBodyId, TimeScaleManager.GetPhysicsTickSafe());
        return extent > 0 && (group.positionBody.normalized - home.normalized).sqrMagnitude <= extent;
    }

    public static int Subpoint(LaunchRecord flight, SpaceEntityGroup group, bool approach = false)
    {
        var manager = Current.Game?.GetComponent<CelestialBodyManager>();
        if (group.GroupId != flight.groupId || group.CelestialBodyId != flight.targetBodyId ||
            manager == null || Home(flight, manager) is not { } map) return -1;
        if (flight.homeExtentSquared <= 0) flight.homeExtentSquared = TileExtentSquared(map.Tile);
        return Subpoint(flight.groupId, flight.targetBodyId, flight.homeTileId, flight.homeExtentSquared, map, group, approach);
    }

    /// <summary>真实来船落点判定：按返回状态的目标地块与目标图（已加载）解析星下点地块；不写 PFL 物理状态。</summary>
    public static int Subpoint(int groupId, int targetBodyId, int homeTileId, double homeExtentSquared, Map homeMap,
        SpaceEntityGroup group, bool approach = false)
    {
        var manager = Current.Game?.GetComponent<CelestialBodyManager>();
        if (group.GroupId != groupId || group.CelestialBodyId != targetBodyId || manager == null || homeMap == null) return -1;
        if (GetSurfaceState.GetLayerForBody(manager, targetBodyId) != homeMap.Tile.Layer || (int)homeMap.Tile != homeTileId) return -1;
        bool near = WithinHomeExtent(group, manager, homeMap, targetBodyId, homeExtentSquared);
        if (!near && approach) return -1;
        int tile = GetSurfaceState.EciToTile(group.positionBody, manager, targetBodyId,
            TimeScaleManager.GetPhysicsTickSafe());
        if (tile < 0 || tile == homeTileId) return near ? tile : -1;
        if (approach) return -1;
        var remote = new PlanetTile(tile, homeMap.Tile.Layer);
        var center = GetSurfaceState.TileToEci(remote, manager, targetBodyId, TimeScaleManager.GetPhysicsTickSafe());
        return (group.positionBody.normalized - center.normalized).sqrMagnitude <= TileExtentSquared(remote) ? tile : -1;
    }

    public static bool CheckContact(LaunchRecord flight, SpaceEntityGroup group)
    {
        if (!group.landed || flight.settled || flight.missedHome || group.GroupId != flight.groupId) return false;
        if (flight.HomeConfirmed) return true;
        flight.contactTileId = Subpoint(flight, group);
        flight.missedHome = flight.contactTileId < 0 || flight.contactTileId != flight.homeTileId;
        Log.Message($"[NFexp·接地] L{flight.launchId} 目标地块={flight.homeTileId} 实际地块={flight.contactTileId}。");
        if (!flight.missedHome) return true;
        // 异地安全着陆时也要清除上一拍的末段反推，保留真实落点的编队。
        group.pendingImpulse = DVector3.zero;
        flight.safeReturn = false;
        return false;
    }

    /// <summary>
    /// 真实来船接地判定（与试验段同口径）：只在本次返航的编队真正 landed 时确认落点；
    /// 落点非目标殖民地时清掉残余反推、保留真实编队（不判定为已带回）。
    /// </summary>
    public static bool CheckContact(TransportReturnState state, SpaceEntityGroup group, Map homeMap)
    {
        if (state == null || homeMap == null || !group.landed || state.missedHome || group.GroupId != state.groupId) return false;
        // 已确认落点后再次进入（例如交接受阻重试）：与试验段同口径直接返回已确认，不再重复判为未命中。
        if (state.contactConfirmed) return true;
        state.contactTileId = Subpoint(state.groupId, state.bodyId, state.homeTileId, state.homeExtentSquared, homeMap, group);
        state.missedHome = state.contactTileId < 0 || state.contactTileId != state.homeTileId || (int)homeMap.Tile != state.homeTileId;
        Log.Message($"[NFexp·返航] 航天器 #{state.craftId} 目标地块={state.homeTileId} 实际地块={state.contactTileId}。");
        if (!state.missedHome) { state.contactConfirmed = true; return true; }
        // 异地安全着陆时也要清除上一拍的末段反推，保留真实落点的编队。
        group.pendingImpulse = DVector3.zero;
        state.safeReturn = false;
        return false;
    }

    public static bool Approaching(double altitude, double radialSpeed) =>
        altitude > 0 && radialSpeed < -1 && altitude <= Math.Clamp(-radialSpeed * 18, 1600, 15000);

    public static float ScreenHeight(double altitude)
    {
        // 将末段高度压缩到地图可见范围。接地前保留少量间隙，只有落地事件能令支脚触地。
        double h = Math.Max(0, altitude - 8);
        return (float)(0.08 + 0.027 * h / (1 + h / 2100));
    }

    public static ReturningRocket? At(Thing? site, int launchId)
    {
        if (launchId < 0 || site?.Spawned != true) return null;
        foreach (Thing t in site.Position.GetThingList(site.Map))
            if (t is ReturningRocket body && body.launchId == launchId && body.padId == site.thingIDNumber)
                return body;
        return null;
    }

    public static void Track(AerospaceGroundService service, LaunchRecord flight, double altitude,
        double radialSpeed, bool thrust, SpaceEntityGroup group)
    {
        if (flight.safeReturn || flight.settled) return;
        if (!flight.approachNotified && !Approaching(altitude, radialSpeed)) return;
        int now = AerospaceGroundService.CurrentTick;
        if (now >= flight.nextApproachCheck)
        {
            int tile = Subpoint(flight, group, approach: true);
            flight.nextApproachCheck = now + 60;
            if (tile < 0 || tile != flight.homeTileId)
            {
                var prior = flight.returnVehicle ?? At(service.GetOrder(flight.orderId) is { } old ? service.PadOf(old)?.parent : null, flight.launchId);
                if (prior is { Spawned:true }) prior.Destroy(DestroyMode.Vanish);
                flight.returnVehicle = null;
                return;
            }
        }
        else if (flight.returnVehicle is not { Spawned:true }) return;
        if (flight.returnVehicle is not { Spawned:true })
        {
            var order = service.GetOrder(flight.orderId);
            var pad = order == null ? null : service.PadOf(order);
            if (pad == null || pad.parent.Map.uniqueID != flight.mapId || pad.CurrentOrder != null) return;
            if (!flight.approachNotified)
            {
                flight.approachNotified = true;
                FlightDesk.NotifyPad(pad, FlightDesk.T("Approaching"), MessageTypeDefOf.NeutralEvent);
            }
            flight.returnVehicle = EnsureVehicle(pad.parent, flight);
        }
        flight.returnVehicle?.Descend(altitude, thrust);
    }

    public static ReturningRocket EnsureVehicle(Thing site, LaunchRecord flight)
    {
        var existing = At(site, flight.launchId);
        if (existing != null) return existing;
        var def = DefDatabase<ThingDef>.GetNamed(RocketDef);
        var body = (ReturningRocket)ThingMaker.MakeThing(def);
        body.launchId = flight.launchId;
        body.padId = site.thingIDNumber;
        return (ReturningRocket)GenSpawn.Spawn(body, site.Position, site.Map);
    }

    // PFL 在真实接地时停机，但上一拍已扣燃料的反推仍可能排在下一物理步。
    // 只在本次托管飞行首次安全接地时由地面吸收残余冲量，避免再次离地。
    public static void AcceptTouchdown(LaunchRecord flight, SpaceEntityGroup group)
    {
        if (!group.landed || flight.safeReturn || flight.settled || flight.missedHome ||
            flight.homeTileId < 0 || flight.contactTileId != flight.homeTileId) return;
        group.pendingImpulse = DVector3.zero;
        flight.safeReturn = true;
    }

    /// <summary>真实来船首次安全接地：由地面吸收残余冲量，避免再次离地（复用试验段的着陆证据口径）。</summary>
    public static void AcceptTouchdown(TransportReturnState state, SpaceEntityGroup group)
    {
        if (state == null || !group.landed || state.safeReturn || state.missedHome ||
            state.homeTileId < 0 || state.contactTileId != state.homeTileId) return;
        group.pendingImpulse = DVector3.zero;
        state.safeReturn = true;
    }

    public static void TouchDown(CompLaunchPad pad, LaunchRecord flight)
    {
        if (!flight.HomeConfirmed || flight.settled || pad.parent.Map.uniqueID != flight.mapId ||
            (int)pad.parent.Map.Tile != flight.homeTileId) return;
        if (flight.returnVehicle is not { Spawned:true })
            flight.returnVehicle = EnsureVehicle(pad.parent, flight);
        if (flight.returnVehicle.Landed) return;
        // 旧存档可能已经在等地勤，沿用当时的接地时刻，不补播碰撞效果。
        var manifest = pad.Manifest;
        bool resuming = manifest?.Recovering == true && manifest.recoveryLaunchId == flight.launchId;
        flight.returnVehicle.Land(resuming ? manifest!.recoveryStarted : AerospaceGroundService.CurrentTick, !resuming);
    }
}
