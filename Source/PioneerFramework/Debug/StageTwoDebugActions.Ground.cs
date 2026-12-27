using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// S01 / S04 调试夹具（仅由开发者菜单显式调用；不自动注册任何能力/回收级）：
    /// · 回收一级登记/刷出 inert 回收件/整级复用报价/复用下单；
    /// · 普通制造车间尝试下单带图载人飞船（应被 S01 船坞门槛拒绝并说明缺少 Shipyard），带船坞能力的设施则应通过；
    /// · 真实地图/寻路/存档/发射回收实体仍由游戏内人验。
    /// </summary>
    public static class StageTwoDebugActionsGround
    {
        private static CraftDesign? FirstDesign(CraftKind kind, Func<CraftDesign, bool>? filter = null)
        {
            CraftDesignStore? store = CraftDesignStore.Instance;
            if (store == null) return null;
            for (int i = 0; i < store.AllDesigns.Count; i++)
            {
                CraftDesign d = store.AllDesigns[i];
                if (d == null || d.kind != kind) continue;
                if (filter != null && !filter(d)) continue;
                return d;
            }
            return null;
        }

        private static RecoveredStageRecord? FirstAvailableStage()
        {
            RecoveredStageService? service = RecoveredStageService.Instance;
            if (service == null) return null;
            for (int i = 0; i < service.Stages.Count; i++)
            {
                RecoveredStageRecord s = service.Stages[i];
                if (s != null && s.IsAvailable) return s;
            }
            return null;
        }

        private static CompGroundCraftFacility? FirstFoundry(Map? map, bool requireShipyard)
        {
            GroundCraftService? service = GroundCraftService.Instance;
            if (service == null || map == null) return null;
            List<CompGroundCraftFacility> list = service.GetFacilitiesOnMap(map, GroundFacilityRole.Foundry);
            for (int i = 0; i < list.Count; i++)
            {
                CompGroundCraftFacility comp = list[i];
                if (comp == null) continue;
                bool has = comp.HasCapability(CraftCapabilities.Shipyard);
                if (has == requireShipyard) return comp;
            }
            return null;
        }

        /// <summary>把设计库里第一个运载器设计显式登记为一件回收一级（带示例剩余燃料/材料；调试用）。</summary>
        public static void RegisterRecoveredFromStore()
        {
            CraftDesign? launcher = FirstDesign(CraftKind.LaunchVehicle);
            if (launcher == null)
            {
                Messages.Message("设计库里没有运载器（LaunchVehicle）设计；先创建/保存一个再登记回收一级。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            RecoveredStageService service = RecoveredStageService.Require();
            var resources = new List<RecoveredStageResourceEntry>
            {
                new("Steel", 120f, "钢"),
                new("ComponentIndustrial", 2f, "工业部件", "件")
            };
            RecoveredStageRecord record = service.RegisterFromDesign(launcher, launcher.name + " 回收一级", -1,
                sourceRocketDefName: GroundRocketAdapterOptions.DefaultRocketDefName,
                sourceRecoveryDefName: "PF_RocketRecovery_Basic",
                returnedThingDefName: "PF_Building_Booster_Returned_Basic",
                remainingFuelKg: 1200f, resources: resources);
            Messages.Message("已登记回收一级 #" + record.stageId + "（调试）：" + RecoveredStageCore.Describe(record), MessageTypeDefOf.TaskCompletion, false);
        }

        /// <summary>在玩家主地图刷出一枚 inert 回收一级（PF_Building_Booster_Returned_Basic），走 CompReturnedBooster 自动登记。</summary>
        public static void SpawnReturnedBoosterNearHome()
        {
            Map? map = Find.AnyPlayerHomeMap;
            if (map == null)
            {
                Messages.Message("当前没有玩家主地图；进入殖民地地图后再试。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail("PF_Building_Booster_Returned_Basic");
            if (def == null)
            {
                Messages.Message("缺少 ThingDef PF_Building_Booster_Returned_Basic。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            IntVec3 cell = CellFinder.RandomCell(map);
            if (!cell.InBounds(map) || !cell.Standable(map)) cell = map.Center;
            Thing thing = ThingMaker.MakeThing(def);
            if (Faction.OfPlayer != null) thing.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(thing, cell, map, Rot4.North);
            RecoveredStageRecord? record = RecoveredStageService.Instance?.GetStageForThing(thing);
            Messages.Message(record == null
                ? "已刷出回收一级，但尚未登记（缺少回收 Def/服务）。"
                : "已刷出并登记回收一级 #" + record.stageId + "：" + RecoveredStageCore.Describe(record),
                record == null ? MessageTypeDefOf.RejectInput : MessageTypeDefOf.TaskCompletion, false);
        }

        /// <summary>对设计库第一个运载器设计 + 第一件可用回收一级出整级复用报价（含不兼容原因与退化工时）。</summary>
        public static void QuoteReuseDebug()
        {
            RecoveredStageService? service = RecoveredStageService.Instance;
            CraftDesign? launcher = FirstDesign(CraftKind.LaunchVehicle);
            RecoveredStageRecord? stage = FirstAvailableStage();
            if (service == null || stage == null || launcher == null)
            {
                Messages.Message("报价需要：已登记且可用的回收一级 + 设计库里的运载器设计。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            RecoveredStageQuote quote = service.QuoteReuse(stage.stageId, launcher);
            string detail = quote.compatible
                ? quote.summary + "｜复用：[ " + quote.ReusedSummary() + " ]｜缺失：[ " + quote.MissingSummary() + " ]"
                : quote.summary + "｜原因：" + quote.reason;
            Messages.Message("回收一级 #" + stage.stageId + " → 运载器「" + launcher.name + "」：" + detail,
                quote.compatible ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>整级复用下单（第一个制造设施 + 第一个兼容的可用回收一级 + 第一个运载器设计）。</summary>
        public static void PlaceReuseDebug()
        {
            Map? map = Find.AnyPlayerHomeMap;
            GroundCraftService? ground = GroundCraftService.Instance;
            RecoveredStageService? service = RecoveredStageService.Instance;
            CraftDesign? launcher = FirstDesign(CraftKind.LaunchVehicle);
            CompGroundCraftFacility? foundry = FirstFoundry(map, requireShipyard: false);
            if (ground == null || service == null || launcher == null || foundry == null)
            {
                Messages.Message("复用下单需要：玩家地图上有制造车间 + 设计库里的运载器设计 + 已登记回收一级。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            RecoveredStageRecord? chosen = null;
            string lastReason = "";
            for (int i = 0; i < service.Stages.Count; i++)
            {
                RecoveredStageRecord s = service.Stages[i];
                if (s == null || !s.IsAvailable) continue;
                RecoveredStageQuote q = ground.QuoteReuse(s.stageId, launcher);
                if (q.compatible && q.usable) { chosen = s; break; }
                if (string.IsNullOrEmpty(lastReason)) lastReason = q.reason;
            }
            if (chosen == null)
            {
                Messages.Message("没有与「" + launcher.name + "」兼容的可用回收一级：" + lastReason, MessageTypeDefOf.RejectInput, false);
                return;
            }
            GroundCraftOrder? order = ground.PlaceReuseOrder(launcher, foundry, chosen.stageId, standalone: false, out string error);
            Messages.Message(order == null ? error
                : $"已下整级复用订单 #{order.orderId}：回收一级 #{chosen.stageId}，复用 {order.reuseReusedPartCount} 件、缺 {order.reuseMissingPartCount} 件，工时 {order.workRequired:0.#}（免 {order.reuseWorkSaved:0.#}）。",
                order == null ? MessageTypeDefOf.RejectInput : MessageTypeDefOf.TaskCompletion, false);
        }

        /// <summary>S01：用普通制造车间尝试下单带图飞船（应被拒并说明缺少 Shipyard）；再找带船坞能力设施尝试（应通过）。</summary>
        public static void TestShipyardGateDebug()
        {
            Map? map = Find.AnyPlayerHomeMap;
            GroundCraftService? ground = GroundCraftService.Instance;
            CraftDesign? ship = FirstDesign(CraftKind.Ship, d => d.hull != null && d.hull.hasMap);
            if (ground == null || ship == null || map == null)
            {
                Messages.Message("S01 验证需要：玩家地图 + 设计库里一个带图飞船设计。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            CompGroundCraftFacility? plain = FirstFoundry(map, requireShipyard: false);
            CompGroundCraftFacility? yard = FirstFoundry(map, requireShipyard: true);
            string plainText = plain == null ? "（地图上没有普通制造车间）"
                : (ground.PlaceOrder(ship, plain, standalone: false, out string plainErr) == null
                    ? "普通车间被拒（符合 S01）：" + plainErr
                    : "普通车间竟然接受了带图飞船 —— 请检查设施能力配置！");
            string yardText = yard == null ? "（地图上没有带船坞能力的地表船坞）"
                : (ground.PlaceOrder(ship, yard, standalone: false, out string yardErr) != null
                    ? "带船坞能力的设施接受下单（符合 S01）。"
                    : "带船坞能力的设施被拒（请检查 capabilityTags）：" + yardErr);
            Messages.Message("S01 船坞门槛：" + plainText + " ｜ " + yardText,
                yard == null || plain == null ? MessageTypeDefOf.NeutralEvent : MessageTypeDefOf.TaskCompletion, false);
        }

        public static void RefreshRecoveredFromWorld()
        {
            RecoveredStageService service = RecoveredStageService.Require();
            int n = service.RefreshFromWorld();
            Messages.Message("世界扫描完成：新登记 " + n + " 件回收一级，当前共 " + service.Stages.Count + " 件。", MessageTypeDefOf.TaskCompletion, false);
        }

        public static string DebugSummary()
        {
            RecoveredStageService? service = RecoveredStageService.Instance;
            int total = service?.Stages.Count ?? 0;
            int avail = 0, reserved = 0, consumed = 0;
            if (service != null)
            {
                for (int i = 0; i < service.Stages.Count; i++)
                {
                    RecoveredStageRecord s = service.Stages[i];
                    if (s == null) continue;
                    if (s.status == RecoveredStageStatus.Available) avail++;
                    else if (s.status == RecoveredStageStatus.Reserved) reserved++;
                    else if (s.status == RecoveredStageStatus.Consumed) consumed++;
                }
            }
            return $"回收一级：共 {total}（可复用 {avail} / 预留 {reserved} / 已消耗 {consumed}）；待配对发射 {service?.State.pendingLaunches.Count ?? 0}";
        }
    }
}
