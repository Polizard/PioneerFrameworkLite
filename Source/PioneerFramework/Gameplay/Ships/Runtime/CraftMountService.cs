using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships;

public enum CraftMountState
{
    Mounted = 0,
    InFlight = 1,
    Separated = 2,
    Unmounted = 3,
    Failed = 4
}

public static class CraftMountCodes
{
    public const string Ok = "ok";
    public const string Invalid = "invalid";
    public const string CraftMissing = "craft-missing";
    public const string NotMapless = "not-mapless";
    public const string CraftNotReady = "craft-not-ready";
    public const string AlreadyMounted = "already-mounted";
    public const string HostBusy = "host-busy";
    public const string UnsupportedPort = "unsupported-port";
    public const string MissingDesign = "missing-design";
    public const string MissingParts = "missing-parts";
    public const string InFlight = "in-flight";
    public const string NotMounted = "not-mounted";
    public const string NoProduct = "no-product";
    public const string SeparationFailed = "separation-failed";
    public const string AlreadySeparated = "already-separated";
}

/// <summary>挂载时冻结的子船实际部件状态（HP/维护/损毁）；发射时按实例回放到真实 SpacePart。</summary>
public sealed class CraftMountPartSnapshot : IExposable
{
    public string instanceId = "";
    public string defName = "";
    public int stageId;
    public int blockId = -1;
    public float hp = SpacePart.MaxHp;
    public float condition = 1f;
    public bool isDestroyed;

    public void ExposeData()
    {
        Scribe_Values.Look(ref instanceId, "instanceId", "");
        Scribe_Values.Look(ref defName, "defName", "");
        Scribe_Values.Look(ref stageId, "stageId", 0);
        Scribe_Values.Look(ref blockId, "blockId", -1);
        Scribe_Values.Look(ref hp, "hp", SpacePart.MaxHp);
        Scribe_Values.Look(ref condition, "condition", 1f);
        Scribe_Values.Look(ref isDestroyed, "isDestroyed", false);
        if (Scribe.mode == LoadSaveMode.PostLoadInit) { instanceId ??= ""; defName ??= ""; condition = Math.Clamp(condition, 0f, 1f); hp = Math.Clamp(hp, 0f, SpacePart.MaxHp); }
    }
}

public sealed class CraftMountTankSnapshot : IExposable
{
    public string partId = "";
    public string partDefName = "";
    public string propellantDefName = "";
    public int stageId;
    public float capacityKg;
    public float actualKg;
    public bool isPayload;

    public void ExposeData()
    {
        Scribe_Values.Look(ref partId, "partId", "");
        Scribe_Values.Look(ref partDefName, "partDefName", "");
        Scribe_Values.Look(ref propellantDefName, "propellantDefName", "");
        Scribe_Values.Look(ref stageId, "stageId", 0);
        Scribe_Values.Look(ref capacityKg, "capacityKg", 0f);
        Scribe_Values.Look(ref actualKg, "actualKg", 0f);
        Scribe_Values.Look(ref isPayload, "isPayload", false);
        if (Scribe.mode == LoadSaveMode.PostLoadInit) { partId ??= ""; partDefName ??= ""; propellantDefName ??= ""; capacityKg = Math.Max(0f, capacityKg); actualKg = Math.Clamp(actualKg, 0f, capacityKg); }
    }
}

public sealed class CraftMountRecord : IExposable
{
    public int mountId = -1;
    public string operationId = "";
    public int hostCraftId = -1;
    public int childCraftId = -1;
    public string hostPortId = "top";
    public string childPortId = "base";
    public CraftMountState state = CraftMountState.Mounted;
    public int launchId = -1;
    public int parentGroupId = -1;
    public int parentEntityId = -1;
    public int childGroupId = -1;
    public int childEntityId = -1;
    public RocketDesignSpec? childDesign;
    public List<CraftMountPartSnapshot> childParts = new();
    public List<CraftMountTankSnapshot> childTanks = new();
    public List<int> childPartIds = new();
    public double childDryMassKg;
    public string notes = "";

    public bool IsActive => state == CraftMountState.Mounted || state == CraftMountState.InFlight;

    public void ExposeData()
    {
        Scribe_Values.Look(ref mountId, "mountId", -1);
        Scribe_Values.Look(ref operationId, "operationId", "");
        Scribe_Values.Look(ref hostCraftId, "hostCraftId", -1);
        Scribe_Values.Look(ref childCraftId, "childCraftId", -1);
        Scribe_Values.Look(ref hostPortId, "hostPortId", "top");
        Scribe_Values.Look(ref childPortId, "childPortId", "base");
        Scribe_Values.Look(ref state, "state", CraftMountState.Mounted);
        Scribe_Values.Look(ref launchId, "launchId", -1);
        Scribe_Values.Look(ref parentGroupId, "parentGroupId", -1);
        Scribe_Values.Look(ref parentEntityId, "parentEntityId", -1);
        Scribe_Values.Look(ref childGroupId, "childGroupId", -1);
        Scribe_Values.Look(ref childEntityId, "childEntityId", -1);
        Scribe_Deep.Look(ref childDesign, "childDesign");
        Scribe_Collections.Look(ref childParts, "childParts", LookMode.Deep);
        Scribe_Collections.Look(ref childTanks, "childTanks", LookMode.Deep);
        Scribe_Collections.Look(ref childPartIds, "childPartIds", LookMode.Value);
        Scribe_Values.Look(ref childDryMassKg, "childDryMassKg", 0.0);
        Scribe_Values.Look(ref notes, "notes", "");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            operationId ??= ""; hostPortId ??= "top"; childPortId ??= "base"; notes ??= "";
            childParts ??= new List<CraftMountPartSnapshot>(); childParts.RemoveAll(p => p == null);
            childTanks ??= new List<CraftMountTankSnapshot>(); childTanks.RemoveAll(t => t == null);
            childPartIds ??= new List<int>();
        }
    }
}

public sealed class CraftMountPreview
{
    public bool allowed;
    public string code = "";
    public string message = "";
    public int hostCraftId = -1;
    public int childCraftId = -1;
    public int hostPartCount;
    public int childPartCount;
    public double hostDryMassKg;
    public double childDryMassKg;
    public double childFuelKg;
    public float gapMeters;

    public static CraftMountPreview Reject(string code, string message, int host, int child)
        => new() { allowed = false, code = string.IsNullOrEmpty(code) ? CraftMountCodes.Invalid : code, message = message ?? "", hostCraftId = host, childCraftId = child };
}

public sealed class CraftMountResult
{
    public bool success;
    public string code = "";
    public string message = "";
    public int mountId = -1;
    public bool alreadyMounted;

    public static CraftMountResult Fail(string code, string message) => new() { success = false, code = string.IsNullOrEmpty(code) ? CraftMountCodes.Invalid : code, message = message ?? "" };
}

public sealed class CraftMountChildMapping
{
    public string instanceId = "";
    public string defName = "";
    public int originalStageId;
    public int flightStageId;
}

public sealed class CraftMountFlightAssembly
{
    public RocketDesignSpec design = new();
    public GroundLaunchLoad load = new();
    public List<CraftMountChildMapping> childMappings = new();
    public int hostPartCount;
    public int childPartCount;
    public double hostDryMassKg;
    public double childDryMassKg;
    public double hostFuelKg;
    public double childFuelKg;
    public float gapMeters;
    public double TotalMassKg => hostDryMassKg + childDryMassKg + hostFuelKg + childFuelKg;

    public static CraftMountFlightAssembly? Fail(string reason, List<string>? notes = null)
    {
        notes?.Add(reason);
        return null;
    }
}

public sealed class CraftMountSeparationResult
{
    public bool success;
    public string code = "";
    public string message = "";
    public int mountId = -1;
    public int hostCraftId = -1;
    public int childCraftId = -1;
    public int parentGroupId = -1;
    public int childGroupId = -1;
    public int childEntityId = -1;
}

/// <summary>
/// 整船挂载服务（T2）：把一台**已完成的无图成品 C** 挂到运载器 L 上。
/// · TryMount 冻结 C 的真实设计/部件 HP/油量/实例映射，发射时由 BuildFlightAssembly 合并成一套部件；
/// · C 在组合体里用负级号标记（不进入 L 的活动级，不被母箭点火/供油）；
/// · TrySeparate 只按挂载记录的子件 ID 拆分（不把最高级当 C），并回写 C 的实体/编组/HP/油量；
/// · 预留/释放仍由 GroundCraftProductService 与 NFexp 订单持有；本服务不改原物归属，只做挂载关系。
/// </summary>
public sealed class CraftMountService : GameComponent
{
    private const float MountGapMeters = 0.5f;
    private List<CraftMountRecord> mounts = new();
    private int nextMountId = 1;

    public CraftMountService(Game game) { }

    public static CraftMountService? Instance => Current.Game?.GetComponent<CraftMountService>();

    public static CraftMountService Require()
    {
        Game? game = Current.Game;
        if (game == null) throw new InvalidOperationException("CraftMountService requires Current.Game.");
        CraftMountService? service = game.GetComponent<CraftMountService>();
        if (service == null)
        {
            service = new CraftMountService(game);
            game.components.Add(service);
        }
        return service;
    }

    public IReadOnlyList<CraftMountRecord> Mounts => mounts;

    public CraftMountRecord? Get(int mountId)
    {
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null && mounts[i].mountId == mountId) return mounts[i];
        return null;
    }

    public CraftMountRecord? FindActiveForHost(int hostCraftId)
    {
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null && mounts[i].hostCraftId == hostCraftId && mounts[i].IsActive) return mounts[i];
        return null;
    }

    public CraftMountRecord? FindActiveForChild(int childCraftId)
    {
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null && mounts[i].childCraftId == childCraftId && mounts[i].IsActive) return mounts[i];
        return null;
    }

    public CraftMountRecord? FindByLaunchId(int launchId)
    {
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null && mounts[i].launchId == launchId && launchId >= 0) return mounts[i];
        return null;
    }

    public CraftMountPreview PreviewMount(int hostCraftId, int childCraftId, string? hostPortId = null)
    {
        CraftRegistry? registry = CraftRegistry.Instance;
        CraftRecord? host = registry?.Get(hostCraftId);
        CraftRecord? child = registry?.Get(childCraftId);
        if (host == null) return CraftMountPreview.Reject(CraftMountCodes.CraftMissing, $"找不到运载器船籍 #{hostCraftId}。", hostCraftId, childCraftId);
        if (child == null) return CraftMountPreview.Reject(CraftMountCodes.CraftMissing, $"找不到待挂载成品船籍 #{childCraftId}。", hostCraftId, childCraftId);
        if (hostCraftId == childCraftId) return CraftMountPreview.Reject(CraftMountCodes.Invalid, "不能把一艘船挂到自己身上。", hostCraftId, childCraftId);
        if (host.mapId >= 0) return CraftMountPreview.Reject(CraftMountCodes.NotMapless, "母船当前已有地图；整船挂载只用于无图组装与发射。", hostCraftId, childCraftId);
        if (child.mapId >= 0) return CraftMountPreview.Reject(CraftMountCodes.NotMapless, "待挂载成品当前已有地图；整船挂载只接受无图成品。", hostCraftId, childCraftId);
        if (host.state is CraftState.Destroyed or CraftState.Merged or CraftState.Designing or CraftState.UnderConstruction)
            return CraftMountPreview.Reject(CraftMountCodes.CraftNotReady, $"母船 #{hostCraftId} 当前状态 {host.state} 不可挂载。", hostCraftId, childCraftId);
        if (child.state is CraftState.Destroyed or CraftState.Merged or CraftState.Designing or CraftState.UnderConstruction)
            return CraftMountPreview.Reject(CraftMountCodes.CraftNotReady, $"成品 #{childCraftId} 当前状态 {child.state} 不可挂载。", hostCraftId, childCraftId);
        string port = string.IsNullOrWhiteSpace(hostPortId) ? "top" : hostPortId.Trim();
        if (!string.Equals(port, "top", StringComparison.Ordinal))
            return CraftMountPreview.Reject(CraftMountCodes.UnsupportedPort, $"不支持的挂点 `{port}`；当前整船挂点只有 top。", hostCraftId, childCraftId);
        CraftMountRecord? existing = FindActiveForChild(childCraftId);
        if (existing != null && existing.hostCraftId == hostCraftId) return new CraftMountPreview { allowed = true, code = CraftMountCodes.Ok, message = "已挂载（幂等）", hostCraftId = hostCraftId, childCraftId = childCraftId };
        if (existing != null) return CraftMountPreview.Reject(CraftMountCodes.AlreadyMounted, $"成品 #{childCraftId} 已挂在母船 #{existing.hostCraftId} 上。", hostCraftId, childCraftId);
        CraftMountRecord? hostExisting = FindActiveForHost(hostCraftId);
        if (hostExisting != null) return CraftMountPreview.Reject(CraftMountCodes.HostBusy, $"母船 #{hostCraftId} 已挂载成品 #{hostExisting.childCraftId}；一艘母船同时只挂一件。", hostCraftId, childCraftId);
        CraftDeploymentService? deployment = CraftDeploymentService.Instance;
        if (deployment == null || deployment.FindPayload(childCraftId) == null)
            return CraftMountPreview.Reject(CraftMountCodes.NoProduct, $"成品 #{childCraftId} 没有模块载荷记录；不能把普通火箭当首站核心舱挂载。", hostCraftId, childCraftId);
        GroundCraftProductRecord? product = GroundCraftProductService.Instance?.FindByCraftId(childCraftId);
        if (GroundCraftProductService.Instance != null)
        {
            if (product == null) return CraftMountPreview.Reject(CraftMountCodes.NoProduct, $"成品 #{childCraftId} 缺少成品记录。", hostCraftId, childCraftId);
            if (product.state == GroundCraftProductState.AwaitingPlacement) return CraftMountPreview.Reject(CraftMountCodes.CraftNotReady, "成品尚未放到合法待装位，不能挂载。", hostCraftId, childCraftId);
            if (product.state is GroundCraftProductState.Consumed or GroundCraftProductState.Lost) return CraftMountPreview.Reject(CraftMountCodes.CraftNotReady, "成品已装配/发射或已丢失，不能再次挂载。", hostCraftId, childCraftId);
        }
        if (host.assemblyDesign?.parts == null || host.assemblyDesign.parts.Count == 0)
            return CraftMountPreview.Reject(CraftMountCodes.MissingDesign, $"母船 #{hostCraftId} 缺少可挂载的真实外部件设计。", hostCraftId, childCraftId);
        if (child.assemblyDesign?.parts == null || child.assemblyDesign.parts.Count == 0)
            return CraftMountPreview.Reject(CraftMountCodes.MissingDesign, $"成品 #{childCraftId} 缺少真实外部件设计。", hostCraftId, childCraftId);
        if (child.installedParts == null || child.installedParts.Count == 0)
            return CraftMountPreview.Reject(CraftMountCodes.MissingParts, $"成品 #{childCraftId} 没有实际已装件；不能凭空挂载。", hostCraftId, childCraftId);
        List<SpacePart> hostParts = TryBuildHostParts(host.assemblyDesign, out string hostWhy);
        if (hostParts.Count == 0) return CraftMountPreview.Reject(CraftMountCodes.MissingParts, "母船部件无法装配：" + hostWhy, hostCraftId, childCraftId);
        RocketSchematic hostSchematic = RocketSchematicBuilder.Build(host.assemblyDesign, null, RocketDesignRules.StageGapMeters);
        RocketSchematic childSchematic = RocketSchematicBuilder.Build(child.assemblyDesign, null, RocketDesignRules.StageGapMeters);
        float gap = MountGapMeters;
        double childFuel = GroundCraftProductService.Instance != null ? SumTankActual(CraftFuelingService.Instance?.GetActualFuel(childCraftId)) : SumTankActual(CraftFuelingService.Instance?.GetActualFuel(childCraftId));
        return new CraftMountPreview
        {
            allowed = true, code = CraftMountCodes.Ok, message = "可挂载：无图成品、未占用、接口/净空校验通过。",
            hostCraftId = hostCraftId, childCraftId = childCraftId,
            hostPartCount = hostParts.Count, childPartCount = child.installedParts.Count,
            hostDryMassKg = hostSchematic.dryMassKg, childDryMassKg = childSchematic.dryMassKg,
            childFuelKg = childFuel, gapMeters = gap
        };
    }

    public CraftMountResult TryMount(int hostCraftId, int childCraftId, string? hostPortId = null, string? operationId = null)
    {
        CraftMountPreview preview = PreviewMount(hostCraftId, childCraftId, hostPortId);
        if (!preview.allowed) return CraftMountResult.Fail(preview.code, preview.message);
        CraftMountRecord? existing = FindActiveForChild(childCraftId);
        if (existing != null && existing.hostCraftId == hostCraftId)
            return new CraftMountResult { success = true, code = CraftMountCodes.Ok, message = "已挂载（幂等）", mountId = existing.mountId, alreadyMounted = true };
        CraftRegistry? registry = CraftRegistry.Instance;
        CraftRecord? child = registry?.Get(childCraftId);
        if (child?.assemblyDesign == null) return CraftMountResult.Fail(CraftMountCodes.MissingDesign, "产成品缺少真实设计快照。");
        try
        {
            var record = new CraftMountRecord
            {
                mountId = nextMountId++,
                operationId = operationId ?? ("mount:" + hostCraftId + ":" + childCraftId + ":" + Find.TickManager?.TicksGame),
                hostCraftId = hostCraftId,
                childCraftId = childCraftId,
                hostPortId = string.IsNullOrWhiteSpace(hostPortId) ? "top" : hostPortId.Trim(),
                childPortId = "base",
                state = CraftMountState.Mounted,
                childDesign = child.assemblyDesign.Clone(),
                childDryMassKg = preview.childDryMassKg
            };
            foreach (PartPlacement part in child.installedParts)
            {
                if (part == null || part.cancelled) continue;
                record.childParts.Add(new CraftMountPartSnapshot
                {
                    instanceId = part.instanceId ?? "", defName = part.defName ?? "", stageId = part.stageId,
                    blockId = part.blockId, hp = part.hp, condition = part.condition, isDestroyed = part.isDestroyed
                });
            }
            FuelSummary? fuel = CraftFuelingService.Instance?.GetActualFuel(childCraftId);
            if (fuel != null)
            {
                foreach (FuelTankRecord tank in fuel.tanks)
                {
                    if (tank == null) continue;
                    record.childTanks.Add(new CraftMountTankSnapshot
                    {
                        partId = tank.partId ?? "", partDefName = tank.partDefName ?? "", propellantDefName = tank.propellantDefName ?? "",
                        stageId = tank.stageId, capacityKg = tank.capacityKg, actualKg = tank.actualKg, isPayload = tank.isPayload
                    });
                }
            }
            mounts.Add(record);
            child.state = CraftState.InTransit;
            return new CraftMountResult { success = true, code = CraftMountCodes.Ok, message = $"已挂载：C#{childCraftId} → L#{hostCraftId}（mount #{record.mountId}）。", mountId = record.mountId };
        }
        catch (Exception e)
        {
            return CraftMountResult.Fail(CraftMountCodes.Invalid, "挂载失败，未建立关系：" + e.Message);
        }
    }

    public bool TryUnmount(int mountId, out string reason)
    {
        reason = "";
        CraftMountRecord? record = Get(mountId);
        if (record == null) { reason = $"找不到挂载关系 #{mountId}。"; return false; }
        if (record.state == CraftMountState.Unmounted) return true;
        if (record.state != CraftMountState.Mounted || record.launchId >= 0)
        {
            reason = "已发射/已分离的挂载关系不能解挂；解挂只允许在发射前。";
            return false;
        }
        record.state = CraftMountState.Unmounted;
        CraftRecord? child = CraftRegistry.Instance?.Get(record.childCraftId);
        if (child != null && child.state == CraftState.InTransit) child.state = CraftState.Ready;
        reason = $"已解挂 mount #{mountId}；成品 C#{record.childCraftId} 保持原成品记录，可重新选择。";
        return true;
    }

    /// <summary>
    /// 把已挂载关系编译成一次发射的组合设计与实际燃料。
    /// C 的部件以负级号并入（L 级号不变），C 的油量只计质量、不供 L 点火；两者各自空重/油量各计一次。
    /// </summary>
    public CraftMountFlightAssembly? BuildFlightAssembly(int mountId, RocketDesignSpec? hostDesign, out string reason)
    {
        reason = "";
        CraftMountRecord? record = Get(mountId);
        if (record == null) { reason = $"找不到挂载关系 #{mountId}。"; return null; }
        if (record.state != CraftMountState.Mounted) { reason = "只有已挂载、未发射的成品才能编入发射组合。"; return null; }
        if (hostDesign?.parts == null || hostDesign.parts.Count == 0) { reason = "母箭设计为空。"; return null; }
        CraftRecord? host = CraftRegistry.Instance?.Get(record.hostCraftId);
        CraftRecord? child = CraftRegistry.Instance?.Get(record.childCraftId);
        if (host == null || child == null) { reason = "母船或成品船籍缺失。"; return null; }
        if (record.childParts.Count == 0) { reason = "成品没有冻结的实际部件快照。"; return null; }

        RocketSchematic hostSchematic = RocketSchematicBuilder.Build(hostDesign, null, RocketDesignRules.StageGapMeters);
        RocketSchematic childSchematic = RocketSchematicBuilder.Build(record.childDesign, null, RocketDesignRules.StageGapMeters);
        var hostRows = new List<DesignPartSpec>();
        var childRows = new List<DesignPartSpec>();
        var mappings = new List<CraftMountChildMapping>();
        ExpandRows(hostDesign, hostSchematic, isChild: false, zOffset: 0f, record, mappings, hostRows, out reason);
        if (reason.Length > 0) return null;
        float zOffset = -childSchematic.minZM + hostSchematic.maxZM + MountGapMeters;
        ExpandRows(record.childDesign!, childSchematic, isChild: true, zOffset: zOffset, record, mappings, childRows, out reason);
        if (reason.Length > 0) return null;
        if (childRows.Count != record.childParts.Count)
        {
            reason = $"成品部件数不一致：快照 {record.childParts.Count}，展开 {childRows.Count}。";
            return null;
        }

        var combined = new RocketDesignSpec
        {
            rocketDefName = hostDesign.rocketDefName,
            CabinType = RocketCabinType.None,
            frameSize = hostDesign.frameSize,
            mapWidth = hostDesign.mapWidth,
            mapHeight = hostDesign.mapHeight,
            fuelAmount = 0f,
            parts = new List<DesignPartSpec>(hostRows.Count + childRows.Count),
            payloads = new List<RocketPayloadSpec>(),
            keepStageIds = new List<int>(hostDesign.keepStageIds ?? new List<int>()),
            recoverableStageIds = new List<int>(hostDesign.recoverableStageIds ?? new List<int>()),
            parallelIgnitionStageIds = new List<int>(hostDesign.parallelIgnitionStageIds ?? new List<int>()),
            dockingPorts = new List<string>()
        };
        combined.parts.AddRange(hostRows);
        combined.parts.AddRange(childRows);

        // 先按真实装配器试装配：确认部件/罐件顺序和数量，再生成燃料账（失败不发射）。
        List<SpacePart> trialParts = DesignPartAssembler.BuildParts(combined, hostDesign.mapWidth, hostDesign.mapHeight,
            out _, includeUnknownDefs: false, includeCabin: false, stageGapMeters: RocketDesignRules.StageGapMeters);
        if (trialParts.Count != hostRows.Count + childRows.Count)
        {
            reason = $"组合装配部件数不符：设计 {hostRows.Count + childRows.Count}，试装配 {trialParts.Count}。";
            return null;
        }

        FuelSummary hostFuel = CraftFuelingService.Require().GetActualFuel(record.hostCraftId);
        var load = new GroundLaunchLoad { PayloadKg = 0f };
        foreach (FuelTankRecord tank in hostFuel.tanks)
        {
            if (tank == null) continue;
            load.Tanks.Add(new GroundLaunchLoad.Tank(tank.stageId, tank.propellantDefName, tank.capacityKg, tank.actualKg));
        }
        foreach (CraftMountTankSnapshot tank in record.childTanks)
        {
            if (tank == null) continue;
            int flightStage = -1 - Math.Max(0, tank.stageId);
            load.Tanks.Add(new GroundLaunchLoad.Tank(flightStage, tank.propellantDefName, tank.capacityKg, tank.actualKg));
        }
        if (!load.TryApply(trialParts, out string loadError))
        {
            reason = "组合燃料/罐件账不一致：" + loadError;
            return null;
        }
        double totalFuel = load.Tanks.Sum(t => t.MassKg);
        combined.fuelAmount = (float)totalFuel;
        return new CraftMountFlightAssembly
        {
            design = combined, load = load, childMappings = mappings,
            hostPartCount = hostRows.Count, childPartCount = childRows.Count,
            hostDryMassKg = hostSchematic.dryMassKg, childDryMassKg = childSchematic.dryMassKg,
            hostFuelKg = hostFuel.totalActualKg, childFuelKg = record.childTanks.Sum(t => (double)t.actualKg),
            gapMeters = MountGapMeters
        };
    }

    private static void ExpandRows(RocketDesignSpec design, RocketSchematic schematic, bool isChild, float zOffset,
        CraftMountRecord record, List<CraftMountChildMapping> mappings, List<DesignPartSpec> output, out string reason)
    {
        reason = "";
        int childIndex = 0;
        foreach (SchematicPiece piece in schematic.pieces)
        {
            DesignPartSpec? source = piece.designRow >= 0 && piece.designRow < design.parts.Count ? design.parts[piece.designRow] : null;
            int parallel = Math.Max(1, piece.count);
            for (int c = 0; c < parallel; c++)
            {
                float ox = piece.offsetX != null && c < piece.offsetX.Length ? piece.offsetX[c] : 0f;
                float oy = piece.offsetY != null && c < piece.offsetY.Length ? piece.offsetY[c] : 0f;
                var row = new DesignPartSpec
                {
                    defName = piece.defName ?? "", category = piece.category ?? "misc", quantity = 1, parallelCount = 1,
                    installPosition = "", blockId = source?.blockId ?? 0, useExplicitPose = true,
                    localPosition = new DVector3(piece.centerXM + ox, piece.centerYM + oy, piece.centerZM + zOffset),
                    localRotation = source is { useExplicitPose: true } ? source.localRotation : DQuaternion.identity,
                    parentIndex = -1, stageId = piece.stageId
                };
                if (isChild)
                {
                    if (childIndex >= record.childParts.Count) { reason = "成品快照部件数不足。"; return; }
                    CraftMountPartSnapshot snap = record.childParts[childIndex++];
                    if (!string.Equals(snap.defName, row.defName, StringComparison.Ordinal))
                    {
                        reason = $"成品部件顺序不一致：第 {childIndex} 件快照 {snap.defName}，展开 {row.defName}。";
                        return;
                    }
                    row.stageId = -1 - Math.Max(0, snap.stageId);
                    row.blockId = snap.blockId;
                    mappings.Add(new CraftMountChildMapping
                    {
                        instanceId = snap.instanceId, defName = snap.defName,
                        originalStageId = snap.stageId, flightStageId = row.stageId
                    });
                }
                else
                {
                    row.stageId = source?.stageId ?? piece.stageId;
                }
                output.Add(row);
            }
        }
        if (isChild && childIndex != record.childParts.Count)
        {
            reason = $"成品快照部件未被全部展开：使用 {childIndex} / {record.childParts.Count}。";
            return;
        }
    }

    private static List<SpacePart> TryBuildHostParts(RocketDesignSpec design, out string why)
    {
        why = "";
        List<SpacePart> parts = DesignPartAssembler.BuildParts(design, 1, 1, out _,
            includeUnknownDefs: false, includeCabin: false, stageGapMeters: RocketDesignRules.StageGapMeters);
        if (parts.Count == 0) why = "母船设计未装配出任何部件。";
        return parts;
    }

    private static double SumTankActual(FuelSummary? summary)
    {
        if (summary == null) return 0.0;
        double sum = 0.0;
        foreach (FuelTankRecord tank in summary.tanks) if (tank != null) sum += tank.actualKg;
        return sum;
    }

    /// <summary>发射成功后把子件实例 ID 固定到挂载关系，并回放冻结的 HP/维护/损毁。</summary>
    public bool BindAfterLaunch(int mountId, int launchId, int parentGroupId, int parentEntityId, out string reason)
    {
        reason = "";
        CraftMountRecord? record = Get(mountId);
        if (record == null) { reason = $"找不到挂载关系 #{mountId}。"; return false; }
        if (record.state != CraftMountState.Mounted) { reason = "挂载关系状态不是已挂载，不能绑定发射。"; return false; }
        SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
        SpaceEntity? entity = sg?.GetEntityById(parentEntityId);
        if (entity == null) { reason = $"发射后找不到母实体 E{parentEntityId}。"; return false; }
        var childParts = new List<SpacePart>();
        foreach (SpacePart part in entity.PartsList) if (part != null && part.stageId < 0) childParts.Add(part);
        childParts.Sort((a, b) => a.partId.CompareTo(b.partId));
        if (childParts.Count != record.childParts.Count)
        {
            reason = $"发射后子件数不符：挂载快照 {record.childParts.Count}，组合体负级件 {childParts.Count}。";
            return false;
        }
        record.childPartIds.Clear();
        for (int i = 0; i < childParts.Count; i++)
        {
            SpacePart part = childParts[i];
            CraftMountPartSnapshot snap = record.childParts[i];
            record.childPartIds.Add(part.partId);
            part.hp = Math.Clamp(snap.hp, 0f, SpacePart.MaxHp);
            part.condition = Math.Clamp(snap.condition, 0f, 1f);
            part.isDestroyed = snap.isDestroyed;
        }
        entity.InvalidateStats();
        record.state = CraftMountState.InFlight;
        record.launchId = launchId;
        record.parentGroupId = parentGroupId;
        record.parentEntityId = parentEntityId;
        CraftRecord? child = CraftRegistry.Instance?.Get(record.childCraftId);
        if (child != null)
        {
            child.state = CraftState.InTransit;
            child.groupId = -1;
            child.entityId = -1;
        }
        return true;
    }

    /// <summary>在轨按挂载关系拆分：C 取回独立实体/编组，HP/维护/油量写回原船籍；L 留在原组。</summary>
    public CraftMountSeparationResult TrySeparate(int mountId)
    {
        var result = new CraftMountSeparationResult { mountId = mountId };
        CraftMountRecord? record = Get(mountId);
        if (record == null) { result.code = CraftMountCodes.NotMounted; result.message = $"找不到挂载关系 #{mountId}。"; return result; }
        result.hostCraftId = record.hostCraftId; result.childCraftId = record.childCraftId; result.parentGroupId = record.parentGroupId;
        if (record.state == CraftMountState.Separated)
        {
            result.success = true; result.code = CraftMountCodes.AlreadySeparated; result.childGroupId = record.childGroupId; result.childEntityId = record.childEntityId;
            result.message = "已分离（幂等）。"; return result;
        }
        if (record.state != CraftMountState.InFlight)
        {
            result.code = CraftMountCodes.NotMounted; result.message = "只有已发射、在飞的挂载关系才能分离。"; return result;
        }
        if (record.childPartIds.Count == 0 || record.childPartIds.Count != record.childParts.Count)
        {
            result.code = CraftMountCodes.MissingParts; result.message = "挂载关系缺少发射后的子件 ID 映射。"; return result;
        }
        SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
        SpaceEntityGroup? parent = sg?.GetGroupById(record.parentGroupId);
        if (sg == null || parent == null) { result.code = CraftMountCodes.NotMounted; result.message = $"母编队 G{record.parentGroupId} 不存在。"; return result; }
        var restoreStages = new Dictionary<int, int>();
        for (int i = 0; i < record.childPartIds.Count; i++) restoreStages[record.childPartIds[i]] = record.childParts[i].stageId;
        if (!sg.TrySeparateMountedCraft(parent, record.childPartIds, restoreStages, out SpaceEntityGroup? childGroup, out string why))
        {
            result.code = CraftMountCodes.SeparationFailed; result.message = why; return result;
        }
        if (childGroup == null) { result.code = CraftMountCodes.SeparationFailed; result.message = "分离未返回子编队。"; return result; }
        int childEntityId = -1;
        foreach (int eid in childGroup.GetEntityIds()) { childEntityId = eid; break; }
        SpaceEntity? childEntity = sg.GetEntityById(childEntityId);
        if (childEntity == null) { result.code = CraftMountCodes.SeparationFailed; result.message = "分离后子实体缺失。"; return result; }
        record.state = CraftMountState.Separated;
        record.childGroupId = childGroup.GroupId;
        record.childEntityId = childEntityId;
        CraftRecord? child = CraftRegistry.Instance?.Get(record.childCraftId);
        if (child == null) { result.code = CraftMountCodes.CraftMissing; result.message = $"成品船籍 #{record.childCraftId} 在分离后丢失。"; return result; }
        child.state = CraftState.Ready;
        child.mapId = -1;
        child.groupId = childGroup.GroupId;
        child.entityId = childEntityId;
        child.originX = 0; child.originZ = 0;
        UpdateChildCraftFromFlight(child, record, childEntity);
        result.success = true;
        result.code = CraftMountCodes.Ok;
        result.childGroupId = childGroup.GroupId;
        result.childEntityId = childEntityId;
        result.message = $"已按挂载关系分离：C#{record.childCraftId} → G{childGroup.GroupId}/E{childEntityId}；L#{record.hostCraftId} 留在原编队。";
        return result;
    }

    private static void UpdateChildCraftFromFlight(CraftRecord craft, CraftMountRecord record, SpaceEntity childEntity)
    {
        for (int i = 0; i < record.childPartIds.Count && i < record.childParts.Count; i++)
        {
            SpacePart? part = childEntity.GetPartById(record.childPartIds[i]);
            CraftMountPartSnapshot snap = record.childParts[i];
            if (part == null) continue;
            PartPlacement? installed = craft.FindInstalledPart(snap.instanceId);
            if (installed == null) continue;
            installed.hp = part.hp;
            installed.condition = part.condition;
            installed.isDestroyed = part.isDestroyed;
            installed.stageId = snap.stageId;
            installed.blockId = snap.blockId;
        }
        // 真正消耗后的罐内质量写回原 C 的燃料账本（按已装件/罐顺序匹配；不伪造加注）。
        CraftFuelingService? fuel = CraftFuelingService.Instance;
        if (fuel == null) return;
        FuelSummary summary = fuel.GetActualFuel(craft.craftId);
        var existing = new List<FuelTankRecord>(summary.tanks);
        int index = 0;
        for (int i = 0; i < record.childPartIds.Count; i++)
        {
            SpacePart? part = childEntity.GetPartById(record.childPartIds[i]);
            if (part == null) continue;
            PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
            if (tank == null) continue;
            if (index >= existing.Count) break;
            FuelTankRecord old = existing[index++];
            var updated = new FuelTankRecord
            {
                partId = old.partId, partDefName = old.partDefName, propellantDefName = tank.propellantDefName,
                stageId = old.stageId, isPayload = old.isPayload, isManual = old.isManual,
                capacityKg = (float)tank.capacityKg, actualKg = (float)tank.massKg,
                targetOverridden = old.targetOverridden, targetKg = old.targetKg
            };
            fuel.RegisterTank(craft.craftId, updated, markManual: old.isManual);
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref mounts, "craftMounts", LookMode.Deep);
        Scribe_Values.Look(ref nextMountId, "craftMountNextId", 1);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            mounts ??= new List<CraftMountRecord>();
            mounts.RemoveAll(m => m == null);
            int max = 0;
            for (int i = 0; i < mounts.Count; i++) if (mounts[i].mountId > max) max = mounts[i].mountId;
            nextMountId = Math.Max(nextMountId, max + 1);
        }
    }

    public override void StartedNewGame()
    {
        base.StartedNewGame();
        mounts = new List<CraftMountRecord>();
        nextMountId = 1;
    }
}
