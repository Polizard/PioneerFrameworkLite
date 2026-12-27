using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// S02 调试夹具：永久并入（预览/执行）与主动工程分离（预览/执行），仅由 DevMode 调试菜单显式调用。
    /// 自动挑选当前图上的一对可用航天器 / 一个可分离结构；真实地图生成、寻路与读档表现仍需游戏内人工验收。
    /// </summary>
    public static class StageTwoDebugActionsComposition
    {
        private static int Tick => Find.TickManager?.TicksGame ?? 0;

        private static bool IsOperational(CraftRecord? craft)
            => craft != null && craft.state != CraftState.Destroyed && craft.state != CraftState.Merged
               && craft.state != CraftState.Designing && craft.mapId >= 0;

        /// <summary>只读：列出船籍、基准船、归属/Part/接口/能力摘要、停靠关系与合并/分离审计。</summary>
        public static void InspectComposition()
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) { Messages.Message("当前不在游戏内或缺少船籍表。", MessageTypeDefOf.RejectInput, false); return; }
            var sb = new StringBuilder();
            sb.AppendLine("=== 合并/分离状态（阶段二 S02） ===");
            foreach (CraftRecord craft in registry.Crafts.Where(c => c != null).OrderBy(c => c.craftId))
            {
                string baseText = craft.isBaseCraft ? " [基准]" : "";
                sb.AppendLine($"#{craft.craftId} {craft.name} kind={craft.kind} state={craft.state}{baseText} map={craft.mapId} " +
                              $"origin=({craft.originX},{craft.originZ}) yaw={craft.yawSteps} merged→{craft.mergedIntoCraftId} sepFrom={craft.separatedFromCraftId} " +
                              $"parts={craft.installedParts.Count} ports={craft.dockingInterfaces.Count}");
                Map? map = craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
                if (map != null)
                {
                    IntVec3[] cells = CraftOwnershipService.GetCells(map, craft.craftId);
                    sb.AppendLine($"    甲板格 {cells.Length}；hull=({craft.hullBounds.X:0.#},{craft.hullBounds.Y:0.#},{craft.hullBounds.Z:0.#})；能力：{CraftCapabilityService.Evaluate(craft).Describe()}");
                }
            }
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (ledger != null)
            {
                sb.AppendLine($"--- 停靠关系 {ledger.Relations.Count} 条 ---");
                foreach (CraftDockRelation rel in ledger.Relations)
                    if (rel != null)
                        sb.AppendLine($"  [{rel.operationId}] host=#{rel.hostCraftId} visitor=#{rel.visitorCraftId} keeper=#{rel.keeperCraftId} mode={rel.mode} map={rel.mapId} channel={rel.createdChannelCells.Count}");
            }
            CraftCompositionLedger? comp = CraftCompositionLedger.Instance;
            if (comp != null)
            {
                sb.AppendLine($"--- 合并/分离历史 {comp.History.Count} 条 ---");
                foreach (CraftCompositionRecord rec in comp.History)
                    sb.AppendLine($"  #{rec.sequence} {rec.kind} op={rec.operationId} success={rec.success} code={rec.code} " +
                                  $"target=#{rec.targetCraftId} source=#{rec.sourceCraftId} new=#{rec.newCraftId} newMap={rec.newMapId} cells={rec.transferredCells} parts={rec.movedParts} things={rec.movedThings} {rec.message}");
            }
            Log.Message("[PFL Stage2 Composition]\n" + sb);
            Messages.Message("已输出合并/分离状态与历史到日志（Log）。", MessageTypeDefOf.TaskCompletion, false);
        }

        private static (CraftRecord target, CraftRecord source)? FindMergePair()
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return null;
            foreach (IGrouping<int, CraftRecord> group in registry.Crafts
                         .Where(IsOperational)
                         .GroupBy(c => c.mapId)
                         .OrderBy(g => g.Key))
            {
                Map? map = CraftRegistry.FindMap(group.Key);
                if (map == null || !CraftMapRules.IsTrackedSpaceMap(map)) continue;
                List<CraftRecord> list = group.OrderBy(c => c.craftId).ToList();
                if (list.Count < 2) continue;
                CraftRecord target = list.FirstOrDefault(c => c.isBaseCraft) ?? list[0];
                CraftRecord? source = list.FirstOrDefault(c => c.craftId != target.craftId &&
                                                               CraftOwnershipService.GetCells(map, c.craftId).Length > 0);
                if (source != null) return (target, source);
            }
            return null;
        }

        /// <summary>预览并入当前图上的首对可用航天器（只读，不占操作 ID）。</summary>
        public static void PreviewMergePair()
        {
            (CraftRecord target, CraftRecord source)? pair = FindMergePair();
            if (pair == null) { Messages.Message("当前没有同图的两艘可用航天器；请先对接/建站并铺好来源船甲板。", MessageTypeDefOf.RejectInput, false); return; }
            CraftMergePreview preview = CraftCompositionService.PreviewMerge(pair.Value.target.craftId, pair.Value.source.craftId);
            string text = $"并入预览：{(preview.available ? "可执行" : "不可执行")}｜目标 #{preview.targetCraftId} 来源 #{preview.sourceCraftId}\n{preview.message}";
            if (preview.plan != null && preview.available)
            {
                text += $"\n重命名 Part {preview.plan.renamedPartIds.Count} / 接口 {preview.plan.renamedInterfaceIds.Count}；待转移订单 {preview.pendingOrdersToTransfer.Count}；" +
                        $"合并后 hull=({preview.plan.mergedHullBounds.X:0.#},{preview.plan.mergedHullBounds.Y:0.#},{preview.plan.mergedHullBounds.Z:0.#})；能力：{CraftCapabilityRules.Describe(preview.plan.mergedCapabilities)}";
            }
            Messages.Message(text, preview.available ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>执行并入当前图上的首对可用航天器（operationId 带 tick，便于反复手动验收）。</summary>
        public static void ExecuteMergePair()
        {
            (CraftRecord target, CraftRecord source)? pair = FindMergePair();
            if (pair == null) { Messages.Message("当前没有同图的两艘可用航天器；请先对接/建站并铺好来源船甲板。", MessageTypeDefOf.RejectInput, false); return; }
            string op = $"debug-merge:{pair.Value.target.craftId}>{pair.Value.source.craftId}:{Tick}";
            CraftMergeResult result = CraftCompositionService.PermanentMerge(pair.Value.target.craftId, pair.Value.source.craftId, op);
            Messages.Message((result.success ? "永久并入成功：" : "永久并入被拒绝/失败：") + result.message,
                result.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            if (result.notes.Count > 0) Log.Message("[PFL Stage2 Merge] " + string.Join("；", result.notes));
        }

        private static (CraftRecord craft, List<DockCell> seeds, bool disconnected)? FindSeparationCandidate()
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return null;
            foreach (CraftRecord craft in registry.Crafts.Where(IsOperational).OrderBy(c => c.craftId))
            {
                Map? map = CraftRegistry.FindMap(craft.mapId);
                if (map == null || !CraftMapRules.IsTrackedSpaceMap(map)) continue;
                IntVec3[] cells = CraftOwnershipService.GetCells(map, craft.craftId);
                if (cells.Length == 0) continue;
                var dockCells = cells.Select(c => new DockCell(c.x, c.z)).ToList();
                List<List<DockCell>> components = CraftSeparationCore.ConnectedComponents(dockCells);
                if (components.Count >= 2)
                {
                    List<DockCell> smallest = components.OrderBy(c => c.Count).ThenBy(c => c[0].z).ThenBy(c => c[0].x).First();
                    return (craft, new List<DockCell> { smallest[0] }, true);
                }
                return (craft, new List<DockCell> { dockCells.OrderBy(c => c.z).ThenBy(c => c.x).First() }, false);
            }
            return null;
        }

        /// <summary>预览分离：优先挑选不连通结构的一小块；没有则用首艘船的种子演示“整船拒绝”。</summary>
        public static void PreviewSeparationStructure()
        {
            (CraftRecord craft, List<DockCell> seeds, bool disconnected)? candidate = FindSeparationCandidate();
            if (candidate == null) { Messages.Message("当前没有带归属甲板的可用航天器。", MessageTypeDefOf.RejectInput, false); return; }
            CraftSeparationPreview preview = CraftSeparationService.Preview(candidate.Value.craft.craftId, candidate.Value.seeds);
            var sb = new StringBuilder();
            sb.AppendLine($"分离预览：{(preview.available ? "可执行" : "不可执行")}｜船 #{preview.craftId} {candidate.Value.craft.name}（{(candidate.Value.disconnected ? "已选最小断开结构" : "仅有连通整船，用于演示整船拒绝")}）");
            sb.AppendLine(preview.message);
            if (preview.available)
            {
                sb.AppendLine($"范围 {preview.scopeCount} 格；新图 {preview.newMapWidth}x{preview.newMapHeight}；Thing {preview.thingCount}（Pawn {preview.pawnCount}/动物 {preview.animalCount}/物品 {preview.itemCount}/建筑 {preview.buildingCount}）；Part 根锚点 {preview.movedRootCount}（共 {preview.movedPartCount}）/接口 {preview.movedInterfaceCount}；无法归属 {preview.unattributedParts.Count}");
                foreach (CraftSeparationThingInfo thing in preview.things)
                    sb.AppendLine($"  - {thing.category}: {thing.label}（{thing.thingId}）@({thing.position.x},{thing.position.z})");
            }
            Messages.Message(sb.ToString(), preview.available ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>执行分离：使用与预览相同的候选与种子（operationId 带 tick）。</summary>
        public static void ExecuteSeparationStructure()
        {
            (CraftRecord craft, List<DockCell> seeds, bool disconnected)? candidate = FindSeparationCandidate();
            if (candidate == null) { Messages.Message("当前没有带归属甲板的可用航天器。", MessageTypeDefOf.RejectInput, false); return; }
            string op = $"debug-sep:{candidate.Value.craft.craftId}:{candidate.Value.seeds[0].x},{candidate.Value.seeds[0].z}:{Tick}";
            CraftSeparationResult result = CraftSeparationService.Separate(candidate.Value.craft.craftId, candidate.Value.seeds, op);
            Messages.Message((result.success ? "主动分离成功：" : "主动分离被拒绝/失败：") + result.message,
                result.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            if (result.notes.Count > 0) Log.Message("[PFL Stage2 Separation] " + string.Join("；", result.notes));
        }
    }
}
