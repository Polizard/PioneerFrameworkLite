using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Ground;

/// <summary>T6 到站自动卸载预设（按船籍开启；只在对接成功后执行一次）。</summary>
public sealed class AutoUnloadSetting : IExposable
{
    public int craftId = -1;
    public bool enabled;

    public void ExposeData()
    {
        Scribe_Values.Look(ref craftId, "nfAutoUnloadCraftId", -1);
        Scribe_Values.Look(ref enabled, "nfAutoUnloadEnabled", false);
    }
}

/// <summary>一次到站自动卸载的结果记录（只记结论；不另存物品清单）。</summary>
public sealed class AutoUnloadRecord : IExposable
{
    public string relationId = "";
    public int shipCraftId = -1;
    public int stationCraftId = -1;
    public int tick = -1;
    public bool success;
    public bool partial;
    public string message = "";

    public void ExposeData()
    {
        Scribe_Values.Look(ref relationId, "nfAutoUnloadRelationId", "");
        Scribe_Values.Look(ref shipCraftId, "nfAutoUnloadShipCraftId", -1);
        Scribe_Values.Look(ref stationCraftId, "nfAutoUnloadStationCraftId", -1);
        Scribe_Values.Look(ref tick, "nfAutoUnloadTick", -1);
        Scribe_Values.Look(ref success, "nfAutoUnloadSuccess", false);
        Scribe_Values.Look(ref partial, "nfAutoUnloadPartial", false);
        Scribe_Values.Look(ref message, "nfAutoUnloadMessage", "");
    }
}

/// <summary>
/// T6 船站转运规划：把 T5 的精确口关系映射到站内接收格、真实持有者列表和 T5/PFL 转运请求；
/// 只读规划，不复制物品；所有真实转移由 PioneerFramework.Ships.CraftTransferService 执行。
/// </summary>
public static class DockTransferPlanner
{
    /// <summary>站→船/船→站：找出站（有独立图的一侧）与船（无图一侧）；两船都映射同一张图时走共享地图、不启用容器交接。</summary>
    public static bool TryFindStationAndShip(CraftDockRelation? relation, out CraftRecord? station, out CraftRecord? ship, out string error)
    {
        station = null;
        ship = null;
        error = "";
        CraftRegistry? registry = CraftRegistry.Instance;
        if (relation == null || registry == null) { error = "缺少对接关系或船籍表。"; return false; }
        CraftRecord? host = registry.Get(relation.hostCraftId);
        CraftRecord? visitor = registry.Get(relation.visitorCraftId);
        if (host == null || visitor == null) { error = "对接关系引用了不存在的船籍。"; return false; }
        bool hostMap = host.mapId >= 0;
        bool visitorMap = visitor.mapId >= 0;
        if (hostMap && visitorMap)
        {
            error = host.mapId == visitor.mapId
                ? "对接双方共享同一张地图：人员与物品直接在共享图上移动/堆放，不走容器转运。"
                : "对接双方各有独立地图：未共享图，无法容器跨图转运。";
            return false;
        }
        if (!hostMap && !visitorMap)
        {
            error = "双方都没有独立地图（无图船）：没有可安全接收人员与物品的站图/容器。";
            return false;
        }
        if (hostMap) { station = host; ship = visitor; }
        else { station = visitor; ship = host; }
        return true;
    }

    /// <summary>
    /// 把站侧端口的站内位置解析为接收点：以该口对应的通用对接口建筑为源，在真实站图上找
    /// 同属该站、密闭、可行走/可站立、温度适宜且未暴露真空的舱内格（不回退到随机格/真空）。
    /// </summary>
    public static bool TryResolveStationCell(CraftRecord? station, string? stationPortId, out IntVec3 cell, out string error)
    {
        cell = IntVec3.Invalid;
        error = "";
        if (station == null || station.mapId < 0) { error = "需要已部署的站图。"; return false; }
        Map? map = CraftRegistry.FindMap(station.mapId);
        if (map == null) { error = $"站 #{station.craftId} 的地图 #{station.mapId} 未加载/已封存。"; return false; }
        MapComponent_CraftOwnership? ownership = map.GetComponent<MapComponent_CraftOwnership>();
        if (ownership == null) { error = "站图缺少甲板归属组件，无法确认接收点归属。"; return false; }
        List<Thing> ports = map.listerThings.AllThings
            .Where(t => t != null && !t.Destroyed && t.Spawned && t.def != null && string.Equals(t.def.defName, StationPreset.DockingPortDefName, StringComparison.Ordinal))
            .OrderBy(t => t.Position.x).ThenBy(t => t.Position.z).ToList();
        if (ports.Count == 0) { error = "站图上没有通用对接口建筑（被拆除/摧毁）；不能定位接收点。"; return false; }
        string portId = stationPortId ?? "";
        int slash = portId.LastIndexOf('/');
        string iface = slash >= 0 ? portId.Substring(slash + 1) : portId;
        Thing? port = null;
        // 1) 优先用 T5 真实端口绑定（建筑 ThingID → 稳定 portId；覆盖首站 port-a/port-b 与玩家新建口 GeneratedPortPrefix+N）。
        CraftDockPortBinding? binding = CraftDockingLedger.Instance?.PortBindings.FirstOrDefault(b =>
            b != null && b.active && b.craftId == station.craftId && b.mapId == map.uniqueID
            && string.Equals(b.portId, portId, StringComparison.Ordinal));
        if (binding != null) port = ports.FirstOrDefault(t => t.thingIDNumber == binding.thingId);
        // 2) 绑定缺失（旧档）时才按首站两口的外法线顺序/建筑 ThingID 解析。
        if (port == null)
        {
            if (string.Equals(iface, "port-a", StringComparison.Ordinal)) port = ports[0];
            else if (string.Equals(iface, "port-b", StringComparison.Ordinal)) port = ports.Count > 1 ? ports[1] : null;
            else if (int.TryParse(portId, out int thingId)) port = ports.FirstOrDefault(t => t.thingIDNumber == thingId);
        }
        if (port == null) { error = $"无法把端口「{portId}」对应到站内通用对接口建筑（口损坏/已拆除/ID 不匹配）。"; return false; }
        for (int radius = 1; radius <= 8; radius++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                for (int dz = -radius; dz <= radius; dz++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dz) != radius) continue;
                    IntVec3 c = new(port.Position.x + dx, 0, port.Position.z + dz);
                    if (!c.InBounds(map)) continue;
                    if (ownership.GetOwnerCraftId(c) != station.craftId) continue;
                    if (!c.Walkable(map)) continue;
                    Room? room = c.GetRoom(map);
                    if (room == null || room.IsDoorway || room.TouchesMapEdge || room.OpenRoofCount > 0) continue;
                    if (IsVacuumUnsafe(map, c)) continue;
                    float temperature = c.GetTemperature(map);
                    if (!(temperature >= -10f) || temperature > 45f) continue;
                    if (!c.Standable(map)) continue;
                    cell = c;
                    error = "";
                    return true;
                }
            }
        }
        error = $"端口「{portId}」附近的站内没有可安全接收人员/物品的密闭空格（未增压、门受阻或被占用）。";
        return false;
    }

    private static bool IsVacuumUnsafe(Map map, IntVec3 c)
    {
        if (!ModsConfig.OdysseyActive) return false;
        if (map.Biome == null || !map.Biome.inVacuum) return false;
        return c.GetVacuum(map) >= VacuumUtility.MinVacuumForDamage;
    }

    /// <summary>构建 T5/PFL 转运请求（方向 sourceCraftId→targetCraftId；目标有图时解析站内接收格）。</summary>
    public static bool TryBuildRequest(CraftDockRelation? relation, int sourceCraftId, int targetCraftId,
        out CraftTransferRequest? request, out string error)
    {
        request = null;
        error = "";
        if (relation == null) { error = "缺少对接关系。"; return false; }
        CraftRegistry? registry = CraftRegistry.Instance;
        if (registry == null) { error = "缺少船籍表。"; return false; }
        CraftRecord? target = registry.Get(targetCraftId);
        if (target == null) { error = $"找不到目标船籍 #{targetCraftId}。"; return false; }
        var req = new CraftTransferRequest
        {
            hostCraftId = relation.hostCraftId,
            visitorCraftId = relation.visitorCraftId,
            hostPortId = relation.hostPortId ?? "",
            visitorPortId = relation.visitorPortId ?? "",
            sourceCraftId = sourceCraftId,
            targetCraftId = targetCraftId,
            requesterFactionId = -1
        };
        if (target.mapId >= 0)
        {
            string stationPortId = relation.PortOf(targetCraftId);
            if (!TryResolveStationCell(target, stationPortId, out IntVec3 cell, out error)) return false;
            req.cell = cell;
        }
        request = req;
        return true;
    }

    /// <summary>站内真实对象（站图上的玩家人员 + 可搬运物品）；只返回真实生成对象，不复制清单。</summary>
    public static List<Thing> ListStationObjects(CraftRecord? station, out string error)
    {
        error = "";
        var list = new List<Thing>();
        if (station == null || station.mapId < 0) { error = "需要已部署的站图。"; return list; }
        Map? map = CraftRegistry.FindMap(station.mapId);
        if (map == null) { error = $"站 #{station.craftId} 的地图 #{station.mapId} 未加载/已封存。"; return list; }
        Faction? player = Faction.OfPlayerSilentFail;
        foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
        {
            if (pawn == null || pawn.Dead) continue;
            if (pawn.Faction != null && player != null && pawn.Faction != player) continue;
            list.Add(pawn);
        }
        foreach (Thing thing in map.listerThings.AllThings)
        {
            if (thing == null || thing.Destroyed || !thing.Spawned) continue;
            if (thing.def == null || thing.def.category != ThingCategory.Item) continue;
            list.Add(thing);
        }
        return list;
    }

    /// <summary>船内真实对象（无图船的容纳舱持有者）。</summary>
    public static List<Thing> ListShipObjects(int shipCraftId)
        => CraftCrewContainmentService.Instance?.GetContents(shipCraftId) ?? new List<Thing>();

    /// <summary>站内/船内对象的一行展示文本（名称 + 数量/质量；只读）。</summary>
    public static string DescribeThing(Thing? thing)
    {
        if (thing == null) return "";
        string label;
        try { label = thing.LabelShort; } catch { label = ""; }
        if (string.IsNullOrEmpty(label)) label = thing.def?.label ?? thing.def?.defName ?? thing.GetType().Name;
        if (thing is Pawn) return label;
        string mass = "";
        if (CraftCrewContainmentService.TryGetCargoMassKg(thing, thing.stackCount, out float kg, out _)) mass = $" · {kg:0.#} kg";
        return $"{label} ×{thing.stackCount}{mass}";
    }
}

/// <summary>
/// T6 船站自动转运协调器：保存“到站自动卸载”预设与一次性执行记录；
/// 每 60 tick 检查真实对接关系，对开启预设的无图船在对接成功后执行一次船→站全部卸载（失败不重复弹人弹货）。
/// 手动转运由 UI 直接调用 CraftTransferService；本组件不复制物品清单。
/// </summary>
public sealed class DockTransferService : GameComponent
{
    private List<AutoUnloadSetting> settings = new();
    private List<AutoUnloadRecord> records = new();
    private List<string> executedRelationIds = new();
    private int lastScanTick = -1;

    public DockTransferService(Game game) { }

    public static DockTransferService? Instance => Current.Game?.GetComponent<DockTransferService>();

    public static DockTransferService Require()
    {
        Game? game = Current.Game;
        if (game == null) throw new InvalidOperationException("DockTransferService requires Current.Game.");
        DockTransferService? service = game.GetComponent<DockTransferService>();
        if (service == null)
        {
            service = new DockTransferService(game);
            game.components.Add(service);
        }
        return service;
    }

    public IReadOnlyList<AutoUnloadRecord> Records => records;

    public bool IsAutoUnloadEnabled(int craftId)
    {
        for (int i = 0; i < settings.Count; i++)
            if (settings[i] != null && settings[i].craftId == craftId) return settings[i].enabled;
        return false;
    }

    public void SetAutoUnload(int craftId, bool enabled)
    {
        if (craftId < 0) return;
        for (int i = 0; i < settings.Count; i++)
        {
            if (settings[i] != null && settings[i].craftId == craftId) { settings[i].enabled = enabled; return; }
        }
        settings.Add(new AutoUnloadSetting { craftId = craftId, enabled = enabled });
    }

    public AutoUnloadRecord? LastAutoUnload(string relationId)
    {
        for (int i = records.Count - 1; i >= 0; i--)
            if (records[i] != null && string.Equals(records[i].relationId, relationId, StringComparison.Ordinal)) return records[i];
        return null;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref settings, "nfAutoUnloadSettings", LookMode.Deep);
        Scribe_Collections.Look(ref records, "nfAutoUnloadRecords", LookMode.Deep);
        Scribe_Collections.Look(ref executedRelationIds, "nfAutoUnloadExecuted", LookMode.Value);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            settings ??= new List<AutoUnloadSetting>();
            settings.RemoveAll(s => s == null);
            records ??= new List<AutoUnloadRecord>();
            records.RemoveAll(r => r == null);
            executedRelationIds ??= new List<string>();
        }
    }

    public override void StartedNewGame()
    {
        settings.Clear();
        records.Clear();
        executedRelationIds.Clear();
        lastScanTick = -1;
    }

    public override void GameComponentTick()
    {
        int now = Find.TickManager?.TicksGame ?? -1;
        if (now < 0) return;
        if (lastScanTick >= 0 && now - lastScanTick < 60) return;
        lastScanTick = now;
        ProcessAutoUnload(now);
    }

    /// <summary>对“已开启预设且尚未执行过”的真实对接关系执行一次自动卸载；也供 UI/调试直接调用。</summary>
    public int ProcessAutoUnload(int now)
    {
        CraftDockingLedger? ledger = CraftDockingLedger.Instance;
        if (ledger == null) return 0;
        int executed = 0;
        foreach (CraftDockRelation relation in ledger.Relations.ToList())
        {
            if (relation == null) continue;
            string rid = relation.relationId ?? "";
            if (string.IsNullOrEmpty(rid) || executedRelationIds.Contains(rid)) continue;
            if (!CraftDockingService.ValidateDockedRelation(relation, out _)) continue;
            if (!DockTransferPlanner.TryFindStationAndShip(relation, out CraftRecord? station, out CraftRecord? ship, out _)) continue;
            if (station == null || ship == null) continue;
            if (!IsAutoUnloadEnabled(ship.craftId)) continue;
            executedRelationIds.Add(rid);
            executed++;
            AutoUnloadRecord record = ExecuteAutoUnload(relation, station, ship, now);
            records.Add(record);
            while (records.Count > 64) records.RemoveAt(0);
            while (executedRelationIds.Count > 256) executedRelationIds.RemoveAt(0);
        }
        return executed;
    }

    private static AutoUnloadRecord ExecuteAutoUnload(CraftDockRelation relation, CraftRecord station, CraftRecord ship, int now)
    {
        var record = new AutoUnloadRecord
        {
            relationId = relation.relationId ?? "",
            shipCraftId = ship.craftId,
            stationCraftId = station.craftId,
            tick = now
        };
        if (!DockTransferPlanner.TryBuildRequest(relation, ship.craftId, station.craftId, out CraftTransferRequest? request, out string buildError))
        {
            record.success = false;
            record.message = "到站自动卸载未执行：" + buildError;
            return record;
        }
        List<Thing> contents = DockTransferPlanner.ListShipObjects(ship.craftId);
        if (contents.Count == 0)
        {
            record.success = true;
            record.message = "船内没有需要卸下的乘员或物品。";
            return record;
        }
        var lines = new List<CraftTransferLine>();
        foreach (Thing t in contents) lines.Add(new CraftTransferLine { thing = t, count = -1 });
        CraftTransferResult result = CraftTransferService.TryTransfer(request!, lines);
        record.success = result.success;
        record.partial = result.partial;
        record.message = result.message;
        if (!result.success && result.preview != null && result.preview.reasons.Count > 0)
            record.message += " " + string.Join("；", result.preview.reasons.Take(3));
        return record;
    }
}
