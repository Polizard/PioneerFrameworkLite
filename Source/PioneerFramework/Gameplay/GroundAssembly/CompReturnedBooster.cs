using System.Collections.Generic;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework.GroundAssembly
{
    /// <summary>
    /// 2026-11-21：旧的重建线已退役，但**类型必须保留**：`1.6` 冻结树的 Def XML 仍引用
    /// `CompProperties_ReturnedBooster`（`1.6/Defs/Things/GroundAssembly/PF_Buildings_Basic.xml`），
    /// 其 XML/DLL 已冻结、不许改动；`tools/validate_config.py` 会拿它对照当前 `Source/` 找类型。
    ///
    /// 2026-12-27（阶段二 S04）：inert 的回收一级重新接入为**可复用成品**：
    /// · PostSpawnSetup / 读档 PostLoadInit 时向 RecoveredStageService 登记/重关联（不再有旧“重建”动作）；
    /// · 保留成品身份、来源设计、剩余资源、接口兼容信息（由 RecoveredStageService 持久化）；
    /// · 只做登记/查看/整级复用来源，不实现捕获/拖带/重建收费；不生成第二套表面视觉（仍是这个原版 Building）。
    /// </summary>
    public class CompProperties_ReturnedBooster : CompProperties
    {
        public CompProperties_ReturnedBooster()
        {
            compClass = typeof(CompReturnedBooster);
        }
    }

    /// <summary>已回收一级助推器 Comp：关联 RecoveredStageService 的回收级记录（惰性回收件 → 可复用成品）。</summary>
    public class CompReturnedBooster : ThingComp
    {
        /// <summary>关联的回收一级记录 id（-1 = 尚未登记/未关联；由 service 写入并随存档持久化）。</summary>
        public int recoveredStageId = -1;
        /// <summary>true = 本服务已因整级复用消耗该回收件而移除它；PostDeSpawn 不再标记 Lost。</summary>
        public bool consumed;

        private static RecoveredStageService? Service(bool create)
            => Current.Game == null ? null : (RecoveredStageService.Instance ?? (create ? RecoveredStageService.Require() : null));

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (Current.Game == null || parent == null || parent.def == null) return;
            if (!LaunchPadUtility.IsReturnedBooster(parent.def)) return;
            // 读档（respawningAfterLoad）时不新建服务组件，避免加载顺序造成的重复组件/空白登记表；只重关联已有记录。
            RecoveredStageService? service = Service(create: !respawningAfterLoad);
            if (service == null) return;
            if (respawningAfterLoad)
            {
                // 读档后按 stageId/thingIDNumber 重新关联；service 里没有记录时在首次 tick 的 RefreshFromWorld 补登记。
                service.RelinkReturnedBooster(this);
                if (recoveredStageId < 0 && !consumed) service.TryRegisterReturnedBooster(parent, out _, out _);
            }
            else
            {
                service.TryRegisterReturnedBooster(parent, out _, out _);
            }
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            if (consumed) return;
            RecoveredStageService? service = Current.Game == null ? null : RecoveredStageService.Instance;
            service?.OnReturnedBoosterRemoved(this);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref recoveredStageId, "recoveredStageId", -1);
            Scribe_Values.Look(ref consumed, "recoveredStageConsumed", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                RecoveredStageService? service = Service(create: false);
                service?.RelinkReturnedBooster(this);
            }
        }

        public override string CompInspectStringExtra()
        {
            RecoveredStageService? service = Service(create: false);
            if (service == null)
                return "已回收一级助推器（尚无可复用成品登记表）。";
            string text = service.DescribeThing(parent);
            RecoveredStageRecord? record = service.GetStageForThing(parent);
            if (record != null && record.HasCompatibilityInfo)
                text += "\n可用回收级窗口/调试菜单对兼容型号整级复用（按缺失件制造，不重复收费）。";
            return text;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra()) yield return g;
            if (parent?.Faction != Faction.OfPlayer) yield break;
            if (Current.Game == null || parent.def == null || !LaunchPadUtility.IsReturnedBooster(parent.def)) yield break;
            yield return new Command_Action
            {
                defaultLabel = "登记回收一级",
                defaultDesc = "把该 inert 回收一级登记为可复用成品（保留成品身份、来源、剩余资源与接口信息；不实现捕获/拖带）。",
                icon = TexCommand.DesirePower,
                action = () =>
                {
                    RecoveredStageService service = RecoveredStageService.Require();
                    if (service.TryRegisterReturnedBooster(parent, out RecoveredStageRecord? record, out string error) && record != null)
                    {
                        Messages.Message($"回收一级 #{record.stageId}「{record.label}」已登记为可复用成品。", MessageTypeDefOf.TaskCompletion, false);
                    }
                    else
                    {
                        Messages.Message("登记回收一级失败：" + error, MessageTypeDefOf.RejectInput, false);
                    }
                }
            };
        }
    }
}
