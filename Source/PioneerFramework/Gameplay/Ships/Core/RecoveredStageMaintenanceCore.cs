using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>子模组对回收一级的维护判断结果（需求/周期/翻新建议；不直接改动回收级）。</summary>
    public sealed class RecoveredStageMaintenanceCheck
    {
        public bool needsInspection;
        public bool needsRefurbish;
        /// <summary>建议的检查周期（tick；≤0 = 未指定）。</summary>
        public int inspectionIntervalTicks;
        public string reason = "";
    }

    /// <summary>
    /// 回收级维护策略扩展点（阶段二 §3「基础玩法采用简单维修；子模组决定维护需求、检查周期及翻新方式」）：
    /// 框架只汇总“是否需要检查/翻新/周期/原因”，不伪造耐久/修复量；实际翻新由子模组设备、任务或原版维修完成。
    /// 未注册任何策略时，框架不凭空要求检查或翻新。
    /// </summary>
    public interface IRecoveredStageMaintenancePolicy
    {
        string Id { get; }
        string Label { get; }
        RecoveredStageMaintenanceCheck Evaluate(RecoveredStageRecord stage, int tick);
    }

    /// <summary>回收级维护评估报告（只读快照；供管理/任务/UI 读取）。</summary>
    public sealed class RecoveredStageMaintenanceReport
    {
        public int stageId = -1;
        public bool needsInspection;
        public bool needsRefurbish;
        public int inspectionIntervalTicks;
        public List<string> reasons = new();
        public List<string> policyIds = new();
        public List<string> notes = new();
        public string summary = "";
    }

    /// <summary>维护评估纯规则：策略结果取并集；异常策略被隔离并记录，不影响其它策略。</summary>
    public static class RecoveredStageMaintenanceRules
    {
        public static RecoveredStageMaintenanceReport Evaluate(RecoveredStageRecord? stage, int tick,
            IEnumerable<IRecoveredStageMaintenancePolicy>? policies)
        {
            var report = new RecoveredStageMaintenanceReport { stageId = stage?.stageId ?? -1 };
            if (stage == null)
            {
                report.notes.Add("回收级不存在。");
                report.summary = "回收级不存在，无法评估维护需求。";
                return report;
            }
            int count = 0;
            if (policies != null)
            {
                foreach (IRecoveredStageMaintenancePolicy policy in policies)
                {
                    if (policy == null) continue;
                    count++;
                    string id = "";
                    try { id = policy.Id ?? ""; } catch { }
                    report.policyIds.Add(id);
                    try
                    {
                        RecoveredStageMaintenanceCheck? check = policy.Evaluate(stage, tick);
                        if (check == null) continue;
                        if (check.needsInspection) report.needsInspection = true;
                        if (check.needsRefurbish) report.needsRefurbish = true;
                        if (check.inspectionIntervalTicks > 0)
                            report.inspectionIntervalTicks = report.inspectionIntervalTicks <= 0
                                ? check.inspectionIntervalTicks : Math.Min(report.inspectionIntervalTicks, check.inspectionIntervalTicks);
                        if (!string.IsNullOrWhiteSpace(check.reason)) report.reasons.Add((string.IsNullOrEmpty(id) ? "策略" : id) + "：" + check.reason);
                    }
                    catch (Exception e)
                    {
                        report.notes.Add($"维护策略 `{id}` 异常，已隔离：{e.Message}");
                    }
                }
            }
            if (count == 0)
            {
                report.notes.Add("未注册回收级维护策略：不凭空要求检查/翻新；基础维修沿用原版 Thing 维修。");
                report.summary = "无维护策略（不凭空要求检查/翻新）。";
            }
            else
            {
                report.summary = (report.needsInspection ? "需检查" : "无检查需求") +
                                 (report.needsRefurbish ? "，建议翻新" : "") +
                                 (report.inspectionIntervalTicks > 0 ? $"，建议周期 {report.inspectionIntervalTicks} tick" : "") +
                                 (report.reasons.Count > 0 ? "；" + string.Join("；", report.reasons) : "");
            }
            return report;
        }
    }
}
