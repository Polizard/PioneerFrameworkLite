using System.Collections.Generic;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public sealed class RecoveredStageMaintenanceCoreTests
    {
        private sealed class Policy : IRecoveredStageMaintenancePolicy
        {
            public string Id { get; set; } = "test.policy";
            public string Label => "测试维护策略";
            public RecoveredStageMaintenanceCheck check = new();
            public bool throwError;
            public RecoveredStageMaintenanceCheck Evaluate(RecoveredStageRecord stage, int tick)
            {
                if (throwError) throw new System.InvalidOperationException("policy boom");
                return check;
            }
        }

        private static RecoveredStageRecord Stage() => new() { stageId = 7, label = "回收一级", sourceRocketDefName = "R" };

        [Fact]
        public void NoPolicies_DoesNotInventMaintenanceRequirements()
        {
            RecoveredStageMaintenanceReport report = RecoveredStageMaintenanceRules.Evaluate(Stage(), 100, new List<IRecoveredStageMaintenancePolicy>());
            Assert.False(report.needsInspection);
            Assert.False(report.needsRefurbish);
            Assert.Equal(0, report.inspectionIntervalTicks);
            Assert.Contains(report.notes, n => n.Contains("不凭空要求"));
            Assert.Equal(7, report.stageId);
        }

        [Fact]
        public void PoliciesAggregateNeedsIntervalsReasons_AndFaultIsIsolated()
        {
            var a = new Policy { Id = "a", check = new RecoveredStageMaintenanceCheck { needsInspection = true, inspectionIntervalTicks = 600, reason = "到期检查" } };
            var b = new Policy { Id = "b", check = new RecoveredStageMaintenanceCheck { needsRefurbish = true, inspectionIntervalTicks = 300, reason = "建议翻新" } };
            var bad = new Policy { Id = "bad", throwError = true };
            RecoveredStageMaintenanceReport report = RecoveredStageMaintenanceRules.Evaluate(Stage(), 100, new[] { a, b, bad });
            Assert.True(report.needsInspection);
            Assert.True(report.needsRefurbish);
            Assert.Equal(300, report.inspectionIntervalTicks);
            Assert.Contains(report.reasons, s => s.Contains("到期检查"));
            Assert.Contains(report.reasons, s => s.Contains("建议翻新"));
            Assert.Contains(report.notes, n => n.Contains("policy boom"));
            Assert.Contains("需检查", report.summary);
            Assert.Contains("建议翻新", report.summary);
        }

        [Fact]
        public void MissingStage_ReportsReason()
        {
            RecoveredStageMaintenanceReport report = RecoveredStageMaintenanceRules.Evaluate(null, 0, null);
            Assert.Contains("回收级不存在", report.summary);
        }
    }
}
