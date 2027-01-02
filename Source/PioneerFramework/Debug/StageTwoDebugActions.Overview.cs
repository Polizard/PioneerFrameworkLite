using System.Collections.Generic;
using System.Linq;
using System.Text;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>阶段二通用调试入口：查看统一能力判定与各模块状态（只读，不修改船籍/地图）。</summary>
    public static class StageTwoDebugActionsOverview
    {
        public static void InspectCapabilities()
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null)
            {
                Messages.Message("当前不在游戏内或缺少船籍表。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            var sb = new StringBuilder();
            sb.AppendLine("=== 阶段二能力判定（显式+旧版回退+已装 Part+建筑/设备+提供者） ===");
            List<CraftRecord> crafts = registry.Crafts.Where(c => c != null).OrderBy(c => c.craftId).ToList();
            if (crafts.Count == 0) sb.AppendLine("（没有船籍）");
            foreach (CraftRecord craft in crafts)
            {
                CraftCapabilityReport report = CraftCapabilityService.Evaluate(craft);
                sb.AppendLine($"#{craft.craftId} {craft.name} kind={craft.kind} state={craft.state} map={craft.mapId} base={craft.isBaseCraft} 并入→{craft.mergedIntoCraftId} 来源={craft.separatedFromCraftId}");
                sb.AppendLine($"  能力：{report.Describe()}{(report.legacyFallbackUsed ? "（含旧版回退）" : "")}");
                foreach (CraftCapabilityGrant grant in report.grants)
                    sb.AppendLine($"    - [{grant.source}] {CraftCapabilityRules.Describe(grant.capabilities)}：{grant.detail}");
                foreach (string note in report.notes) sb.AppendLine($"    ! {note}");
            }
            foreach (InOrbitEngineeringRecord rec in InOrbitEngineeringService.Instance?.History ?? new List<InOrbitEngineeringRecord>())
                sb.AppendLine($"  [工程历史] seq={rec.sequence} {rec.operationId} exec=#{rec.executorCraftId} target=#{rec.targetCraftId} success={rec.success} {rec.message}");
            Log.Message("[PFL Stage2]\n" + sb);
            Messages.Message($"已输出 {crafts.Count} 艘航天器的能力判定/工程历史到日志（Log）。当前在轨工程操作 {InOrbitEngineeringRegistry.Operations.Count} 个。", MessageTypeDefOf.TaskCompletion, false);
        }
    }
}
