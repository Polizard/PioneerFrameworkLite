using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>回收级维护策略注册表与运行时评估入口（阶段二 §3 回收/复用）。</summary>
    public static class RecoveredStageMaintenanceRegistry
    {
        private static readonly List<IRecoveredStageMaintenancePolicy> policies = new();

        public static IReadOnlyList<IRecoveredStageMaintenancePolicy> Policies => policies;

        public static bool Register(IRecoveredStageMaintenancePolicy? policy)
        {
            if (policy == null) return false;
            string id = SafeId(policy);
            if (string.IsNullOrWhiteSpace(id)) return false;
            for (int i = 0; i < policies.Count; i++)
                if (string.Equals(SafeId(policies[i]), id, StringComparison.Ordinal)) return false;
            policies.Add(policy);
            return true;
        }

        public static bool Unregister(IRecoveredStageMaintenancePolicy? policy) => policy != null && policies.Remove(policy);

        public static bool Unregister(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            for (int i = 0; i < policies.Count; i++)
                if (string.Equals(SafeId(policies[i]), id, StringComparison.Ordinal)) { policies.RemoveAt(i); return true; }
            return false;
        }

        public static void Clear() => policies.Clear();

        /// <summary>评估一艘回收级的维护需求；不存在/服务不可用时给出明确原因（不抛给玩家）。</summary>
        public static RecoveredStageMaintenanceReport Evaluate(int stageId, int tick = -1)
        {
            RecoveredStageRecord? stage = RecoveredStageService.Instance?.GetStage(stageId);
            if (stage == null)
            {
                return new RecoveredStageMaintenanceReport
                {
                    stageId = stageId, notes = { "回收级服务不可用或回收级不存在。" },
                    summary = "回收级服务不可用或回收级不存在，无法评估维护需求。"
                };
            }
            return RecoveredStageMaintenanceRules.Evaluate(stage, tick >= 0 ? tick : (Find.TickManager?.TicksGame ?? 0), policies);
        }

        private static string SafeId(IRecoveredStageMaintenancePolicy? policy)
        {
            if (policy == null) return "";
            try { return policy.Id ?? ""; } catch { return ""; }
        }
    }
}
