using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Ground;

/// <summary>T3：NFexp 首站核心舱的额外部署条件（PFL 默认部署规则之外，只处理本包核心模块）。</summary>
public sealed class NFexpCoreDeploymentRule : ICraftModuleDeploymentRule
{
    public const string RuleId = "nfexp.core-station-deployment";

    public string Id => RuleId;

    public ModuleDeploymentDecision Evaluate(ModuleDeploymentContext context)
    {
        if (context == null || context.category != CraftModuleCategory.Core
            || !string.Equals(context.moduleDefName, StationPreset.CoreModuleDefName, StringComparison.Ordinal))
            return new ModuleDeploymentDecision { allowed = true, code = ModuleDeploymentCodes.Ok, message = "非首站核心舱，交由其他规则。" };
        CraftRegistry? registry = CraftRegistry.Instance;
        CraftRecord? craft = registry?.Get(context.craftId);
        if (craft == null) return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.CraftMissing, $"找不到首站核心舱船籍 #{context.craftId}。");
        SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
        if (sg == null) return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.WorldUnavailable, "缺少 SpaceGameComp，无法核对真实在轨状态。");
        CraftMountRecord? mount = CraftMountService.Instance?.FindActiveForChild(craft.craftId);
        if (mount != null)
            return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.ConditionNotMet, $"核心舱仍挂在母船 #{mount.hostCraftId} 上（{mount.state}）；请先完成在轨分离再部署。");
        if (craft.entityId < 0 || craft.groupId < 0)
            return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.ConditionNotMet, "核心舱尚未分离为独立真实实体/编队；不能从地面或无实体对象直接部署。");
        SpaceEntity? entity = sg.GetEntityById(craft.entityId);
        SpaceEntityGroup? group = sg.GetGroupById(craft.groupId);
        if (entity == null || group == null || !group.IsActive || entity.GroupId != group.GroupId)
            return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.ConditionNotMet, "核心舱的真实实体/活跃编队对应关系缺失或失活。");
        if (context.playerFactionId < 0 || group.FactionId != context.playerFactionId || craft.factionId != context.playerFactionId)
            return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.ConditionNotMet, "首站核心舱不归玩家控制，不能部署。");
        if (craft.state != CraftState.Ready)
            return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.ConditionNotMet, $"核心舱船籍状态为 {craft.state}，需要独立在轨就绪才能部署。");
        DVector3 pos = group.CurrentOrbit.positionSystem.v;
        DVector3 vel = group.CurrentOrbit.velocitySystem.v;
        if (!(pos.magnitude > 1.0) || !(vel.magnitude > 1.0) || group.CelestialBodyId < 0)
            return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.ConditionNotMet, "核心舱没有可核实的真实轨道状态（位置/速度/参考天体缺失）。");
        double surface = sg.GetBodySurfaceRadius(group.CelestialBodyId);
        if (!(surface > 0.0) || pos.magnitude <= surface + 1000.0)
            return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.ConditionNotMet, "核心舱高度未离开天体表面（不是有效在轨状态）。");
        if (context.payloadOccupantCount > 0)
            return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.PayloadHasOccupants, "核心舱无图阶段仍有隐藏乘员/物品；请先安全卸出到站图或清空容器。");
        return new ModuleDeploymentDecision { allowed = true, code = ModuleDeploymentCodes.Ok, message = "首站核心舱在轨部署条件满足。" };
    }
}



/// <summary>T3 保图策略：已部署首站核心舱的挂图结构件损毁时，有替代件就原子换挂，否则保留原图并登记待修。</summary>
public sealed class NFexpMapRetentionPolicy : ICraftMapRetentionPolicy
{
    public const string PolicyId = "nfexp.core-map-retention";

    public string Id => PolicyId;

    public CraftMapRetentionDecision Evaluate(SpaceEntity entity, SpacePart part, int mapId, out string note)
    {
        note = "";
        if (entity == null || part == null || mapId < 0) return CraftMapRetentionDecision.Default;
        CraftRegistry? registry = CraftRegistry.Instance;
        CraftDeploymentService? deployment = CraftDeploymentService.Instance;
        if (registry == null || deployment == null) return CraftMapRetentionDecision.Default;
        CraftRecord? craft = null;
        for (int i = 0; i < registry.Crafts.Count; i++)
        {
            CraftRecord c = registry.Crafts[i];
            if (c != null && c.entityId == entity.EntityId) { craft = c; break; }
        }
        if (craft == null) return CraftMapRetentionDecision.Default;
        CraftModulePayload? payload = deployment.FindPayload(craft.craftId);
        if (payload == null || !payload.deployed || payload.deployedMapId != mapId || payload.category != CraftModuleCategory.Core
            || !string.Equals(payload.moduleDefName, StationPreset.CoreModuleDefName, StringComparison.Ordinal))
            return CraftMapRetentionDecision.Default;
        SpacePart? replacement = null;
        IReadOnlyList<SpacePart> parts = entity.Parts;
        for (int i = 0; i < parts.Count; i++)
        {
            SpacePart p = parts[i];
            if (p == null || p.partId == part.partId || p.isDestroyed || p.linkedMapId >= 0) continue;
            if (replacement == null || string.Equals(p.defName, part.defName, StringComparison.Ordinal)) replacement = p;
            if (string.Equals(p.defName, part.defName, StringComparison.Ordinal)) break;
        }
        if (replacement != null)
        {
            Map? map = CraftRegistry.FindMap(mapId);
            part.linkedMapId = -1;
            if (map != null) SpaceMapGenerator.LinkEntityToMap(entity, map, replacement.partId);
            payload.mapPartFailurePending = false;
            payload.failedMapPartId = -1;
            note = $"已把地图 #{mapId} 从失效结构件 P{part.partId} 换挂到 P{replacement.partId}，原图与站内人员保留。";
            return CraftMapRetentionDecision.Retain;
        }
        payload.mapPartFailurePending = true;
        payload.failedMapPartId = part.partId;
        note = $"已部署站图 #{mapId} 的挂图结构件 P{part.partId} 失效且无可用替代件：保留原图、船籍与人员，登记待修复；修复/换件前不能安全机动。";
        return CraftMapRetentionDecision.Retain;
    }
}


/// <summary>T3：世界地图选中已分离的核心舱时提供“部署空间站”入口；执行前按当前真实在轨状态重新校验。</summary>
public sealed class NFexpDeployStationPanelAction : ISpaceGroupPanelAction
{
    public const string ActionId = "nfexp.deploy-station";

    public string Id => ActionId;

    public int Order => 100;

    public bool TryGetButton(SpaceGroupPanelActionContext context, out string label, out string tooltip)
    {
        label = "";
        tooltip = "";
        if (FindPendingRecord(context) == null) return false;
        label = "NFexp_UI_DeployStation".Translate();
        tooltip = "NFexp_UI_DeployStationWorldTip".Translate();
        return true;
    }

    public SpaceGroupPanelActionResult Execute(SpaceGroupPanelActionContext context)
    {
        LaunchRecord? rec = FindPendingRecord(context);
        if (rec == null) return SpaceGroupPanelActionResult.Fail("NFexp_UI_DeployFailed".Translate());
        AerospaceGroundService? service = Current.Game?.GetComponent<AerospaceGroundService>();
        if (service == null) return SpaceGroupPanelActionResult.Fail("NFexp_UI_DeployFailed".Translate());
        ModuleDeploymentResult result = StationDeploymentService.DeployForRecord(service, rec, 60, 60, "", false);
        if (result.success) return SpaceGroupPanelActionResult.Ok(result.message);
        return SpaceGroupPanelActionResult.Fail("NFexp_UI_DeployFailed".Translate() + "：" + (rec.deployReason ?? ""));
    }

    /// <summary>仅当编组里确有本模组已分离、未部署的首站核心舱（真实实体/船籍对应）时返回该飞行记录。</summary>
    private static LaunchRecord? FindPendingRecord(SpaceGroupPanelActionContext context)
    {
        if (context == null || context.groupId < 0) return null;
        AerospaceGroundService? service = Current.Game?.GetComponent<AerospaceGroundService>();
        CraftRegistry? registry = CraftRegistry.Instance;
        CraftDeploymentService? deployment = CraftDeploymentService.Instance;
        if (service == null || registry == null || deployment == null) return null;
        for (int i = service.Launches.Count - 1; i >= 0; i--)
        {
            LaunchRecord rec = service.Launches[i];
            if (rec == null || rec.separatedGroupId != context.groupId) continue;
            GroundOrderRecord? order = service.GetOrder(rec.orderId);
            int craftId = rec.payloadCraftId >= 0 ? rec.payloadCraftId : (order?.payloadCraftId ?? -1);
            if (craftId < 0) continue;
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null || craft.entityId < 0 || craft.groupId != context.groupId) continue;
            CraftModulePayload? payload = deployment.FindPayload(craftId);
            if (payload != null && payload.deployed) continue;
            if (!StationPreset.IsCoreProduct(craft) && payload == null) continue;
            return rec;
        }
        return null;
    }
}


/// <summary>T3：已部署站图的挂图结构件失效后，若船上有可用替换件，在世界地图编队面板提供“重绑站图”。</summary>
public sealed class NFexpRebindRetainedStationPanelAction : ISpaceGroupPanelAction
{
    public const string ActionId = "nfexp.rebind-retained-station";

    public string Id => ActionId;

    public int Order => 90;

    public bool TryGetButton(SpaceGroupPanelActionContext context, out string label, out string tooltip)
    {
        label = "";
        tooltip = "";
        if (FindRetainedCraft(context) < 0) return false;
        label = "NFexp_UI_RebindStation".Translate();
        tooltip = "NFexp_UI_RebindStationTip".Translate();
        return true;
    }

    public SpaceGroupPanelActionResult Execute(SpaceGroupPanelActionContext context)
    {
        int craftId = FindRetainedCraft(context);
        if (craftId < 0) return SpaceGroupPanelActionResult.Fail("NFexp_UI_DeployFailed".Translate());
        CraftDeploymentService? deployment = CraftDeploymentService.Instance;
        if (deployment == null) return SpaceGroupPanelActionResult.Fail("NFexp_UI_DeployFailed".Translate());
        if (deployment.TryRebindRetainedMap(craftId, out string message)) return SpaceGroupPanelActionResult.Ok(message);
        return SpaceGroupPanelActionResult.Fail(message);
    }

    private static int FindRetainedCraft(SpaceGroupPanelActionContext context)
    {
        if (context == null || context.groupId < 0) return -1;
        CraftRegistry? registry = CraftRegistry.Instance;
        CraftDeploymentService? deployment = CraftDeploymentService.Instance;
        if (registry == null || deployment == null) return -1;
        for (int i = 0; i < registry.Crafts.Count; i++)
        {
            CraftRecord craft = registry.Crafts[i];
            if (craft == null || craft.groupId != context.groupId || craft.entityId < 0) continue;
            CraftModulePayload? payload = deployment.FindPayload(craft.craftId);
            if (payload == null || !payload.deployed || payload.deployedMapId < 0 || !payload.mapPartFailurePending) continue;
            return craft.craftId;
        }
        return -1;
    }
}

public static class StationDeploymentRules
{
    private static bool retentionRegistered;

    public static void EnsureRegistered()
    {
        if (ModuleDeploymentRegistry.Find(NFexpCoreDeploymentRule.RuleId) != null) return;
        if (!ModuleDeploymentRegistry.Register(new NFexpCoreDeploymentRule(), out string error))
            Log.ErrorOnce("[NFexp] 首站部署规则注册失败：" + error, 0x4E465433);
        if (!retentionRegistered)
        {
            retentionRegistered = CraftMapRetentionRegistry.Register(new NFexpMapRetentionPolicy(), out string retainError);
            if (!retentionRegistered) Log.ErrorOnce("[NFexp] 保图策略注册失败：" + retainError, 0x4E465435);
        }
        if (SpaceGroupPanelActionRegistry.Find(NFexpDeployStationPanelAction.ActionId) == null
            && !SpaceGroupPanelActionRegistry.Register(new NFexpDeployStationPanelAction(), out string panelError))
            Log.ErrorOnce("[NFexp] 世界地图部署入口注册失败：" + panelError, 0x4E465437);
        if (SpaceGroupPanelActionRegistry.Find(NFexpRebindRetainedStationPanelAction.ActionId) == null
            && !SpaceGroupPanelActionRegistry.Register(new NFexpRebindRetainedStationPanelAction(), out string rebindError))
            Log.ErrorOnce("[NFexp] 世界地图重绑入口注册失败：" + rebindError, 0x4E465439);
    }
}

/// <summary>T3 首站部署入口：NFexp 选条件/名称/尺寸，PFL 执行实际地图生成、布局、严格挂图与回滚。</summary>
public static class StationDeploymentService
{
    public static ModuleDeploymentResult DeployCore(int craftId, int mapWidth, int mapHeight, string name, out string error)
    {
        error = "";
        CraftRegistry? registry = CraftRegistry.Instance;
        CraftRecord? craft = registry?.Get(craftId);
        if (craft == null) { error = $"找不到核心舱船籍 #{craftId}。"; return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.CraftMissing, error); }
        CraftDeploymentService? service = CraftDeploymentService.Instance;
        if (service == null) { error = "缺少 CraftDeploymentService。"; return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.WorldUnavailable, error); }
        if (!StationPreset.IsCoreProduct(craft) && craft.mapId < 0)
        {
            CraftModulePayload? payload = service.FindPayload(craftId);
            if (payload == null || payload.category != CraftModuleCategory.Core
                || !string.Equals(payload.moduleDefName, StationPreset.CoreModuleDefName, StringComparison.Ordinal))
            {
                error = "所选成品不是首站固定核心舱模块。";
                return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.ConditionNotMet, error);
            }
        }
        string oldName = craft.name ?? "";
        bool rename = !string.IsNullOrWhiteSpace(name);
        if (rename) craft.name = name.Trim();
        int w = mapWidth > 0 ? mapWidth : 60;
        int h = mapHeight > 0 ? mapHeight : 60;
        var request = new ModuleDeploymentRequest
        {
            craftId = craftId,
            category = CraftModuleCategory.Core,
            moduleDefName = StationPreset.CoreModuleDefName,
            mapWidth = w,
            mapHeight = h,
            bindEntity = true
        };
        ModuleDeploymentResult result = service.DeployCore(craftId, request);
        if (!result.success)
        {
            if (rename) craft.name = oldName;
            error = result.message;
            return result;
        }
        error = "";
        return result;
    }

    /// <summary>从 LaunchRecord 部署（自动一次或玩家手动重试）；结果独立写入 deploy* 分项，不覆盖入轨/分离。</summary>
    public static ModuleDeploymentResult DeployForRecord(AerospaceGroundService service, LaunchRecord rec,
        int mapWidth, int mapHeight, string name, bool auto)
    {
        if (service == null || rec == null) return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.InvalidRequest, "缺少地面服务或飞行记录。");
        GroundOrderRecord? order = service.GetOrder(rec.orderId);
        int craftId = rec.payloadCraftId >= 0 ? rec.payloadCraftId : (order?.payloadCraftId ?? -1);
        if (craftId < 0) return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.CraftMissing, "飞行记录没有绑定可部署的核心舱 craftId。");
        if (auto) rec.autoDeployAttempted = true;
        ModuleDeploymentResult result = DeployCore(craftId, mapWidth, mapHeight, string.IsNullOrWhiteSpace(name) ? (order?.deployName ?? "") : name, out string error);
        rec.deployMapId = result.success ? result.mapId : -1;
        rec.deployStatus = result.success ? "deployed" : "failed";
        rec.deployReason = result.success ? result.message : error;
        if (order != null) order.lastReason = result.success ? result.message : ("部署失败：" + error);
        if (!result.success) Log.Warning($"[NFexp·部署] 订单 #{rec.orderId} 核心舱 #{craftId} 部署失败：{error}");
        return result;
    }
}
