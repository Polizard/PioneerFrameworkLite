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
            Home(flight, manager) is not { } map || manager.GetBodyById(flight.targetBodyId) is not { } body) return false;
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
        var home = GetSurfaceState.TileToEci(map.Tile, manager, flight.targetBodyId, tick);
        var x = GetSurfaceState.CoRotationVelocity(manager, flight.targetBodyId, DVector3.right, tick);
        var y = GetSurfaceState.CoRotationVelocity(manager, flight.targetBodyId, DVector3.up, tick);
        var spin = new DVector3(y.z, -x.z, x.y);
        // 试验箭箱体横向翻滚时的平均有效阻力面积，仅用于预报。实际受力由 PFL 按实时姿态计算。
        planner = new ReturnPlanner(body.radius, space.GetBodyGM(flight.targetBodyId), body.Atmosphere,
            spin, home, flight.missionKind == FirstFlightPreset.MissionSounding ? 10.0 : 40.0, mass, exhaust);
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
        var home = GetSurfaceState.TileToEci(map.Tile, manager, group.CelestialBodyId, TimeScaleManager.GetPhysicsTickSafe());
        return flight.homeExtentSquared > 0 &&
            (group.positionBody.normalized - home.normalized).sqrMagnitude <= flight.homeExtentSquared;
    }

    public static int Subpoint(LaunchRecord flight, SpaceEntityGroup group, bool approach = false)
    {
        var manager = Current.Game?.GetComponent<CelestialBodyManager>();
        if (group.GroupId != flight.groupId || group.CelestialBodyId != flight.targetBodyId ||
            manager == null || Home(flight, manager) is not { } map) return -1;
        bool near = WithinHomeExtent(flight, group, manager, map);
        if (!near && approach) return -1;
        int tile = GetSurfaceState.EciToTile(group.positionBody, manager, group.CelestialBodyId,
            TimeScaleManager.GetPhysicsTickSafe());
        if (tile < 0 || tile == flight.homeTileId) return near ? tile : -1;
        if (approach) return -1;
        var remote = new PlanetTile(tile, map.Tile.Layer);
        var center = GetSurfaceState.TileToEci(remote, manager, group.CelestialBodyId, TimeScaleManager.GetPhysicsTickSafe());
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
