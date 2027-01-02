using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 阶段二调试入口（仅 DevMode 调试菜单显式调用；不是生产玩法）：
    /// 核心舱部署、扩建舱段在轨组装、无图载人容纳、加注演示（含子模组加注规则注册示例）。
    /// 真实地图生成/建筑落位/Pawn 登舰/读档仍需游戏内人工验收；本夹具用于逐步观察与日志。
    /// </summary>
    public static class StageTwoDebugActionsDeployment
    {
        private static int lastCorePayloadCraftId = -1;
        private static int lastExpansionPayloadCraftId = -1;
        private static int lastCrewCraftId = -1;
        private static int lastFuelCraftId = -1;

        private static CraftLayoutSnapshot MinimalLayout()
        {
            var layout = new CraftLayoutSnapshot
            {
                width = 1,
                height = 1,
                hull = new CraftHullSpec { bounds = new Vector3(1f, 4f, 1f) }
            };
            layout.cells.Add(new CraftLayoutCell(0, 0, "Concrete", "RoofConstructed"));
            return layout;
        }

        private static int? ResolveCorePayload()
        {
            CraftDeploymentService? svc = CraftDeploymentService.Instance;
            if (svc == null) return null;
            CraftModulePayload? p = svc.FindPayload(lastCorePayloadCraftId);
            if (p != null && !p.deployed) return p.craftId;
            p = svc.Payloads.Where(x => x != null && !x.deployed && x.category == CraftModuleCategory.Core).OrderBy(x => x.craftId).FirstOrDefault();
            return p?.craftId;
        }

        private static int? ResolveExpansionPayload()
        {
            CraftDeploymentService? svc = CraftDeploymentService.Instance;
            if (svc == null) return null;
            CraftModulePayload? p = svc.FindPayload(lastExpansionPayloadCraftId);
            if (p != null && !p.deployed) return p.craftId;
            p = svc.Payloads.Where(x => x != null && !x.deployed && x.category == CraftModuleCategory.Expansion).OrderBy(x => x.craftId).FirstOrDefault();
            return p?.craftId;
        }

        private static CraftRecord? ResolveCoreHost()
        {
            CraftDeploymentService? svc = CraftDeploymentService.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (svc == null || registry == null) return null;
            foreach (CraftModulePayload p in svc.Payloads.Where(x => x != null && x.deployed && x.category == CraftModuleCategory.Core).OrderBy(x => x.craftId))
            {
                CraftRecord? c = registry.Get(p.craftId);
                if (c != null && c.mapId >= 0) return c;
            }
            return null;
        }

        /// <summary>创建无 Map 核心舱载荷（不生成地图）；默认用 PF_CraftModule_Core_Habitat，缺 Def 时回退最小布局。</summary>
        public static void CreateCorePayloadDemo()
        {
            CraftDeploymentService svc;
            try { svc = CraftDeploymentService.Require(); }
            catch (Exception e) { Messages.Message("无法取得部署服务：" + e.Message, MessageTypeDefOf.RejectInput, false); return; }
            CraftModuleDef? def = DefDatabase<CraftModuleDef>.GetNamedSilentFail("PF_CraftModule_Core_Habitat");
            var request = new CraftModulePayloadRequest
            {
                moduleDefName = def != null ? def.defName : "",
                name = "调试核心舱载荷",
                factionId = Faction.OfPlayer?.loadID ?? -1
            };
            if (def == null)
            {
                request.layout = MinimalLayout();
                request.crewCapacity = 4f;
            }
            CraftPayloadResult r = svc.CreatePayload(request);
            if (r.success) lastCorePayloadCraftId = r.craftId;
            Messages.Message(r.message, r.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            Log.Message($"[PFL Stage2][Deployment] CreateCorePayload success={r.success} craft={r.craftId} def={r.moduleDefName} map={r.mapId} crew={r.crewCapacity}");
        }

        /// <summary>把未部署核心舱载荷部署为独立地图首站（同一 craftId；更新 mapId/origin）。</summary>
        public static void DeployCoreDemo()
        {
            CraftDeploymentService? svc = CraftDeploymentService.Instance;
            if (svc == null) { Messages.Message("先创建核心舱载荷（或加载游戏）。", MessageTypeDefOf.RejectInput, false); return; }
            int? craftId = ResolveCorePayload();
            if (!craftId.HasValue) { Messages.Message("没有未部署的核心舱载荷；请先创建。", MessageTypeDefOf.RejectInput, false); return; }
            ModuleDeploymentResult r = svc.DeployCore(craftId.Value);
            if (r.success)
            {
                lastCorePayloadCraftId = r.craftId;
                Map? map = CraftRegistry.FindMap(r.mapId);
                CraftRecord? craft = CraftRegistry.Instance?.Get(r.craftId);
                string capabilityText = craft != null ? CraftCapabilityService.Evaluate(craft).Describe() : "(无船籍)";
                Log.Message($"[PFL Stage2][Deployment] DeployCore {r.message} 能力={capabilityText}");
                Messages.Message(r.message + " 能力：" + capabilityText, MessageTypeDefOf.TaskCompletion, false);
                if (map != null) SpaceMapGenerator.EnterPocketMap(map);
            }
            else
            {
                Log.Warning("[PFL Stage2][Deployment] DeployCore failed: " + r.message);
                Messages.Message("核心舱部署失败：" + r.message, MessageTypeDefOf.RejectInput, false);
            }
        }

        /// <summary>创建无 Map 扩建舱段载荷（默认 PF_CraftModule_Expansion_Bunk；缺 Def 用最小布局）。</summary>
        public static void CreateExpansionPayloadDemo()
        {
            CraftDeploymentService svc;
            try { svc = CraftDeploymentService.Require(); }
            catch (Exception e) { Messages.Message("无法取得部署服务：" + e.Message, MessageTypeDefOf.RejectInput, false); return; }
            CraftModuleDef? def = DefDatabase<CraftModuleDef>.GetNamedSilentFail("PF_CraftModule_Expansion_Bunk");
            var request = new CraftModulePayloadRequest
            {
                moduleDefName = def != null ? def.defName : "",
                name = "调试扩建舱段载荷",
                category = CraftModuleCategory.Expansion,
                factionId = Faction.OfPlayer?.loadID ?? -1
            };
            CraftRecord? host = ResolveCoreHost();
            if (host != null) request.hostCraftId = host.craftId;
            if (def == null) request.layout = MinimalLayout();
            CraftPayloadResult r = svc.CreatePayload(request);
            if (r.success) lastExpansionPayloadCraftId = r.craftId;
            Messages.Message(r.message, r.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>把未部署扩建舱段在宿主核心站图上组装（要求宿主具备 Expansion 能力与实际扩建对接架）。</summary>
        public static void DeployExpansionDemo()
        {
            CraftDeploymentService? svc = CraftDeploymentService.Instance;
            if (svc == null) { Messages.Message("先创建扩建舱段载荷。", MessageTypeDefOf.RejectInput, false); return; }
            int? payloadId = ResolveExpansionPayload();
            CraftRecord? host = ResolveCoreHost();
            if (!payloadId.HasValue) { Messages.Message("没有未部署的扩建舱段载荷；请先创建。", MessageTypeDefOf.RejectInput, false); return; }
            if (host == null) { Messages.Message("找不到已部署的核心舱宿主；请先部署核心舱。", MessageTypeDefOf.RejectInput, false); return; }
            ModuleDeploymentResult r = svc.DeployExpansion(payloadId.Value, host.craftId);
            if (r.success) lastExpansionPayloadCraftId = r.craftId;
            Log.Message($"[PFL Stage2][Deployment] DeployExpansion success={r.success} code={r.code} host={host.craftId} map={r.mapId} origin=({r.originX},{r.originZ}) msg={r.message}");
            Messages.Message(r.success ? r.message : "扩建舱段部署失败：" + r.message,
                r.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        private static CraftRecord? EnsureDemoCraft(ref int slot, string name, float crewCapacity, float fuelCapacityKg, out string error)
        {
            error = "";
            CraftDeploymentService? svc = CraftDeploymentService.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (svc == null || registry == null) { error = "部署服务/船籍表不可用。"; return null; }
            CraftRecord? existing = slot >= 0 ? registry.Get(slot) : null;
            if (existing != null) return existing;
            CraftPayloadResult r = svc.CreatePayload(new CraftModulePayloadRequest
            {
                name = name,
                category = CraftModuleCategory.Core,
                layout = MinimalLayout(),
                crewCapacity = crewCapacity,
                fuelCapacityKg = fuelCapacityKg,
                propellantDefName = "PF_Propellant_Chemical",
                factionId = Faction.OfPlayer?.loadID ?? -1
            });
            if (!r.success) { error = r.message; return null; }
            slot = r.craftId;
            return registry.Get(r.craftId);
        }

        /// <summary>无图载人容纳演示：创建/复用一个无 Map 载人载荷，并把当前地图的一名殖民者真实装入 ThingOwner。</summary>
        public static void CrewBoardDemo()
        {
            CraftRecord? craft = EnsureDemoCraft(ref lastCrewCraftId, "调试无图载人载荷", 4f, 0f, out string error);
            if (craft == null) { Messages.Message("创建无图载人载荷失败：" + error, MessageTypeDefOf.RejectInput, false); return; }
            Map? map = Find.CurrentMap;
            if (map == null) { Messages.Message("请先进入一张地图（殖民地/站图）以取一名殖民者做登舰演示。", MessageTypeDefOf.RejectInput, false); return; }
            Pawn? pawn = map.mapPawns.FreeColonistsSpawned.FirstOrDefault();
            if (pawn == null)
            {
                pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                GenSpawn.Spawn(pawn, map.Center, map, Rot4.South);
            }
            CraftCrewContainmentService svc = CraftCrewContainmentService.Require();
            CrewContainmentResult r = svc.Board(craft.craftId, pawn);
            CrewContainmentStatus status = svc.GetStatus(craft.craftId);
            Log.Message($"[PFL Stage2][Crew] Board success={r.success} code={r.code} msg={r.message} status={status.summary}");
            Messages.Message(r.message + " " + status.summary, r.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>无图容纳卸载演示：把容器里的真实 Pawn/物品放到当前地图中心附近。</summary>
        public static void CrewUnloadDemo()
        {
            CraftCrewContainmentService? svc = CraftCrewContainmentService.Instance;
            Map? map = Find.CurrentMap;
            if (svc == null) { Messages.Message("没有无图容纳记录。", MessageTypeDefOf.RejectInput, false); return; }
            int craftId = lastCrewCraftId;
            if (craftId < 0) craftId = svc.Holds.Where(h => h != null && h.contents != null && h.contents.Count > 0).Select(h => h.craftId).FirstOrDefault();
            if (craftId < 0 || svc.CountHeldObjects(craftId) == 0) { Messages.Message("容纳舱是空的；先做登舰演示。", MessageTypeDefOf.RejectInput, false); return; }
            if (map == null) { Messages.Message("请先进入一张地图再卸载。", MessageTypeDefOf.RejectInput, false); return; }
            CrewContainmentResult r = svc.Unload(craftId, map, map.Center);
            Messages.Message(r.message, r.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            Log.Message($"[PFL Stage2][Crew] Unload success={r.success} code={r.code} removed={r.removedCount} msg={r.message}");
        }

        /// <summary>加注演示：创建/复用一个载荷级储罐（800 kg 化学推进剂），调整为 60% 目标并加注；打印实际/目标/推荐值。</summary>
        public static void FuelDemo()
        {
            CraftRecord? craft = EnsureDemoCraft(ref lastFuelCraftId, "调试加注载荷", 0f, 800f, out string error);
            if (craft == null) { Messages.Message("创建加注演示载荷失败：" + error, MessageTypeDefOf.RejectInput, false); return; }
            CraftFuelingService svc = CraftFuelingService.Require();
            svc.RefreshTanks(craft.craftId);
            FuelingResult target = svc.SetPayloadTarget(craft.craftId, 480f);
            FuelingResult fill = svc.FillToTargets(craft.craftId, FuelingCore.AllStages, "payload");
            FuelSummary summary = svc.GetActualFuel(craft.craftId);
            FuelRecommendation? recommendation = svc.GetRecommendedFuel(craft.craftId);
            string rec = recommendation == null ? "无（未注册推荐提供者；基础玩法不自动规划）" : $"[{recommendation.providerId}] {recommendation.totalKg:0.#} kg：{recommendation.reason}";
            string msg = $"加注演示 #{craft.craftId}：{target.message} {fill.message} 实际 {summary.totalActualKg:0.#} / 容量 {summary.totalCapacityKg:0.#} kg，目标 {summary.totalTargetKg:0.#} kg；推荐：{rec}（仅建议，不自动应用）。";
            Log.Message("[PFL Stage2][Fuel] " + msg);
            Messages.Message(msg, fill.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        private sealed class DemoFuelingRule : ICraftFuelingRule
        {
            public string Id => "debug.refuel-rule";
            public FuelingRuleDecision Evaluate(FuelingRuleContext context)
            {
                // 示例子模组规则：有图航天器需要实际 Refuel 能力；无图载荷不受此限（由制造/发射流程负责）。
                if (context.hasMap && (context.craftCapabilities & CraftCapabilities.Refuel) == CraftCapabilities.None)
                    return FuelingRuleDecision.Reject(FuelingCodes.RuleRejected, $"有图航天器 #{context.craftId} 缺少 Refuel 能力（需实际加注设备）。");
                return FuelingRuleDecision.Allow("调试规则：条件满足。");
            }
        }

        /// <summary>注册一条演示用加注规则（需要子模组提供设施/能力时用；演示后可注销）。</summary>
        public static void RegisterDemoFuelRule()
        {
            bool ok = CraftFuelingRegistry.RegisterRule(new DemoFuelingRule(), out string error);
            Messages.Message(ok ? "已注册演示加注规则（有图船只要求 Refuel 能力）。" : "注册演示加注规则失败：" + error,
                ok ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        public static void UnregisterDemoFuelRule()
        {
            bool ok = CraftFuelingRegistry.UnregisterRule("debug.refuel-rule");
            Messages.Message(ok ? "已注销演示加注规则。" : "演示加注规则未注册。", MessageTypeDefOf.TaskCompletion, false);
        }

        /// <summary>只读检查：模块载荷/无图容纳/燃料账本/注册规则一览（输出到日志）。</summary>
        public static void InspectDeploymentState()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== 阶段二 · 预制模块部署 / 无图容纳 / 加注 ===");
            CraftDeploymentService? dep = CraftDeploymentService.Instance;
            if (dep != null)
            {
                sb.AppendLine($"模块载荷：{dep.Payloads.Count} 条；部署规则：{ModuleDeploymentRegistry.Rules.Count} 条");
                foreach (CraftModulePayload p in dep.Payloads.OrderBy(p => p.craftId))
                    sb.AppendLine($"  #{p.craftId} {p.category} def={p.moduleDefName} deployed={p.deployed} map={p.deployedMapId} host={p.hostCraftId} crew={p.crewCapacity} fuel={p.fuelCapacityKg} layout={(p.Layout.cells?.Count ?? 0)}格");
            }
            CraftCrewContainmentService? crew = CraftCrewContainmentService.Instance;
            if (crew != null)
            {
                sb.AppendLine($"无图容纳舱：{crew.Holds.Count} 个");
                foreach (CraftCrewHold h in crew.Holds.OrderBy(h => h.craftId))
                    sb.AppendLine("  " + crew.GetStatus(h.craftId).summary);
            }
            CraftFuelingService? fuel = CraftFuelingService.Instance;
            if (fuel != null)
            {
                sb.AppendLine($"加注规则：{CraftFuelingRegistry.Rules.Count} 条；推荐提供者：{CraftFuelingRegistry.RecommendedFuelProviders.Count} 个");
                if (CraftRegistry.Instance != null)
                    foreach (CraftRecord c in CraftRegistry.Instance.Crafts.OrderBy(c => c.craftId))
                    {
                        FuelSummary s = fuel.GetActualFuel(c.craftId);
                        if (s.tanks.Count > 0) sb.AppendLine($"  #{c.craftId}「{c.name}」燃料 {s.totalActualKg:0.#}/{s.totalCapacityKg:0.#} kg，目标 {s.totalTargetKg:0.#} kg，{s.tanks.Count} 罐");
                    }
            }
            Log.Message("[PFL Stage2][Deployment]\n" + sb);
            Messages.Message("已输出预制模块/无图容纳/加注状态到日志（Log）。", MessageTypeDefOf.TaskCompletion, false);
        }
    }
}
