using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 阶段二内置管理贡献者：把任务编排（MissionManager）、发射/飞行任务（LaunchMissionService）、
    /// 回收级（RecoveredStageService）接入统一管理快照与航天器追溯；
    /// 不复制规则——状态/受阻原因直接读各服务，指令直接调用各服务公开操作。
    /// 这些贡献者只在游戏启动时自动注册；纯核/运行时测试可清空注册表后手动注册自己的贡献者。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class ProgramManagementStageTwoContributors
    {
        private static readonly MissionManagementContributor missions = new();
        private static readonly FlightManagementContributor flights = new();
        private static readonly RecoveryManagementContributor recovery = new();

        static ProgramManagementStageTwoContributors()
        {
            RegisterBuiltIns();
        }

        /// <summary>注册内置任务/飞行/回收贡献者（幂等；子模组若已占用同 id 则跳过）。</summary>
        public static void RegisterBuiltIns()
        {
            ProgramManagementContributorRegistry.Register(missions);
            ProgramManagementContributorRegistry.Register(flights);
            ProgramManagementContributorRegistry.Register(recovery);
        }

        public static void UnregisterBuiltIns()
        {
            ProgramManagementContributorRegistry.Unregister(missions);
            ProgramManagementContributorRegistry.Unregister(flights);
            ProgramManagementContributorRegistry.Unregister(recovery);
        }

        private sealed class MissionManagementContributor : IProgramManagementContributor
        {
            public string Id => "stage2.missions";
            public string Label => "任务编排（内置接入）";

            public ProgramManagementContribution Contribute(ProgramManagementContext context)
            {
                var contribution = new ProgramManagementContribution();
                var section = new ProgramManagementSection
                {
                    id = ProgramManagementSections.Missions, title = ProgramManagementSections.TitleOf(ProgramManagementSections.Missions),
                    description = "任务实例与受阻原因（来自 MissionManager；批量实例各自独立）",
                    source = Id
                };
                MissionManager? manager = MissionManager.Instance;
                if (manager != null)
                {
                    foreach (MissionRecord m in manager.Missions)
                    {
                        if (m == null) continue;
                        string missionId = m.missionId ?? "";
                        var item = new ProgramManagementItem
                        {
                            id = "mission:" + missionId,
                            sectionId = ProgramManagementSections.Missions,
                            kind = "mission",
                            label = $"{m.templateName} · {m.craftName} #{m.craftId}",
                            summary = $"{MissionStatusText(m.status)} {m.ProgressDone}/{m.totalActions}" +
                                      (string.IsNullOrEmpty(m.blockedReason) ? "" : "；受阻：" + m.blockedReason) +
                                      (string.IsNullOrEmpty(m.resultMessage) ? "" : "；结果：" + m.resultMessage),
                            status = m.status.ToString(),
                            blocked = !string.IsNullOrEmpty(m.blockedReason),
                            blockedReason = m.blockedReason ?? "",
                            problem = !string.IsNullOrEmpty(m.blockedReason) || m.status == MissionStatus.Failed,
                            craftId = m.craftId,
                            missionId = missionId,
                            source = Id
                        };
                        item.AddRelated("craft:" + m.craftId);
                        if (!string.IsNullOrEmpty(m.batchId)) item.AddRelated("batch:" + m.batchId);
                        if (!string.IsNullOrEmpty(m.designId)) item.AddRelated("design:" + m.designId);
                        if (!string.IsNullOrEmpty(m.flightProgramId)) item.AddRelated("flightprogram:" + m.flightProgramId);
                        item.SetField("templateId", m.templateId ?? "");
                        item.SetField("batchId", m.batchId ?? "");
                        item.SetField("designId", m.designId ?? "");
                        item.SetField("flightProgramId", m.flightProgramId ?? "");
                        item.SetField("blockedCount", m.blockedCount.ToString());
                        item.SetField("retained", m.retained ? "true" : "false");
                        item.metrics.Add(ProgramMetric.Of("progress", "进度", m.ProgressFraction, "", $"{m.ProgressDone}/{m.totalActions}"));
                        if (m.resources != null)
                            foreach (MissionResource res in m.resources)
                                if (res != null) item.metrics.Add(ProgramMetric.Of("resource." + res.key, res.label.Length > 0 ? res.label : res.key, res.amount, res.unit ?? ""));
                        AddCommand(item, "mission.pause", "暂停任务", m.status != MissionStatus.Paused && m.IsActive,
                            m.status == MissionStatus.Paused ? "任务已暂停。" : (m.IsActive ? "" : "任务已结束，不能暂停。"));
                        AddCommand(item, "mission.resume", "继续任务", m.status == MissionStatus.Paused,
                            m.status == MissionStatus.Paused ? "" : "只有已暂停的任务可以继续。");
                        AddCommand(item, "mission.cancel", "取消任务", m.IsActive,
                            m.IsActive ? "" : "任务已结束，不能取消。");
                        contribution.commands.AddRange(item.commands); // 同时进入快照指令表（ListCommands/ExecuteCommand 用）。
                        section.items.Add(item);
                    }
                }
                contribution.sections.Add(section);
                if (manager != null)
                    contribution.metrics.Add(ProgramMetric.Of("missions.total", "任务实例", manager.Missions.Count, "", manager.Missions.Count.ToString()));
                return contribution;
            }

            private void AddCommand(ProgramManagementItem item, string id, string label, bool available, string reason)
            {
                item.commands.Add(new ProgramManagementCommand
                {
                    id = id, label = label, targetId = item.missionId, craftId = item.craftId,
                    available = available, reason = available ? "" : reason, contributorId = Id,
                    description = label + "（直接调用 MissionManager）"
                });
            }

            public ProgramManagementCommandResult Execute(ProgramManagementCommand command)
            {
                MissionManager? manager = MissionManager.Instance;
                if (manager == null) return ProgramManagementCommandResult.Fail(command?.id ?? "", command?.targetId ?? "", "service-missing", "MissionManager 不可用。");
                string missionId = command?.targetId ?? "";
                MissionOperationResult r;
                switch (command?.id)
                {
                    case "mission.pause": r = manager.Pause(missionId); break;
                    case "mission.resume": r = manager.Resume(missionId); break;
                    case "mission.cancel": r = manager.Cancel(missionId, reason: "统一管理指令"); break;
                    default: return ProgramManagementCommandResult.Fail(command?.id ?? "", missionId, "not-handled", $"任务贡献者不处理指令 `{command?.id}`。");
                }
                return r.success
                    ? ProgramManagementCommandResult.Ok(command!.id, missionId, r.message)
                    : ProgramManagementCommandResult.Fail(command!.id, missionId, "mission-failed", r.message);
            }
        }

        private static string MissionStatusText(MissionStatus status) => status switch
        {
            MissionStatus.Pending => "待开始",
            MissionStatus.Running => "运行中",
            MissionStatus.Blocked => "受阻",
            MissionStatus.Paused => "已暂停",
            MissionStatus.Completed => "已完成",
            MissionStatus.Failed => "失败",
            MissionStatus.Cancelled => "已取消",
            _ => status.ToString()
        };

        private sealed class FlightManagementContributor : IProgramManagementContributor
        {
            public string Id => "stage2.flight";
            public string Label => "发射/飞行任务（内置接入）";

            public ProgramManagementContribution Contribute(ProgramManagementContext context)
            {
                var contribution = new ProgramManagementContribution();
                var section = new ProgramManagementSection
                {
                    id = ProgramManagementSections.Launch, title = ProgramManagementSections.TitleOf(ProgramManagementSections.Launch),
                    description = "发射任务、控制权与分项结果（来自 LaunchMissionService；分项结果相互独立）",
                    source = Id
                };
                LaunchMissionService? service = LaunchMissionService.Instance;
                if (service != null)
                {
                    foreach (LaunchMission m in service.Missions)
                    {
                        if (m == null) continue;
                        string id = m.missionId.ToString();
                        int craftId = m.spec?.craftId ?? -1;
                        string failedOutcome = "";
                        try
                        {
                            FlightMissionResults results = m.Results;
                            foreach (FlightOutcomeRecord rec in results.records)
                                if (rec != null && rec.status == FlightOutcomeStatus.Failed)
                                    failedOutcome += (failedOutcome.Length > 0 ? "；" : "") + "" + rec.kind + " 失败：" + rec.message;
                        }
                        catch { }
                        var item = new ProgramManagementItem
                        {
                            id = "launchmission:" + id,
                            sectionId = ProgramManagementSections.Launch,
                            kind = "flight-launch",
                            label = string.IsNullOrEmpty(m.spec?.missionName) ? "发射任务 M" + id : m.spec!.missionName + " M" + id,
                            summary = $"{m.status} · 控制权 {m.ControlState}" + (failedOutcome.Length > 0 ? "；" + failedOutcome : ""),
                            status = m.status.ToString(),
                            blocked = m.status == LaunchMissionStatus.Failed,
                            blockedReason = m.status == LaunchMissionStatus.Failed ? (failedOutcome.Length > 0 ? failedOutcome : m.statusMessage ?? "") : "",
                            problem = m.status == LaunchMissionStatus.Failed || failedOutcome.Length > 0,
                            craftId = craftId,
                            missionId = id,
                            source = Id
                        };
                        if (craftId >= 0) item.AddRelated("craft:" + craftId);
                        item.SetField("controlState", m.ControlState.ToString());
                        item.SetField("targetKind", m.spec?.target?.kind.ToString() ?? "");
                        item.SetField("programId", m.Program?.programId ?? "");
                        item.SetField("statusMessage", m.statusMessage ?? "");
                        item.SetField("physicsTick", m.lastUpdatePhysicsTick.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
                        item.commands.Add(new ProgramManagementCommand
                        {
                            id = "flight.cancel", label = "取消发射任务", targetId = id, craftId = craftId,
                            available = m.IsActive, reason = m.IsActive ? "" : "任务已结束，不能取消。", contributorId = Id,
                            description = "取消发射任务（不删除历史/分项结果；直接调用 LaunchMissionService）。"
                        });
                        contribution.commands.AddRange(item.commands);
                        section.items.Add(item);
                    }
                }
                contribution.sections.Add(section);
                return contribution;
            }

            public ProgramManagementCommandResult Execute(ProgramManagementCommand command)
            {
                LaunchMissionService? service = LaunchMissionService.Instance;
                if (service == null) return ProgramManagementCommandResult.Fail(command?.id ?? "", command?.targetId ?? "", "service-missing", "LaunchMissionService 不可用。");
                if (command?.id != "flight.cancel") return ProgramManagementCommandResult.Fail(command?.id ?? "", command?.targetId ?? "", "not-handled", $"飞行贡献者不处理指令 `{command?.id}`。");
                if (!int.TryParse(command.targetId, out int missionId))
                    return ProgramManagementCommandResult.Fail(command.id, command.targetId, "invalid-target", "发射任务目标 id 无效。");
                bool ok = service.CancelMission(missionId, "统一管理指令");
                return ok
                    ? ProgramManagementCommandResult.Ok(command.id, command.targetId, "发射任务已取消（历史/分项结果保留）。")
                    : ProgramManagementCommandResult.Fail(command.id, command.targetId, "mission-failed", "发射任务不存在或已结束。");
            }
        }

        private sealed class RecoveryManagementContributor : IProgramManagementContributor
        {
            public string Id => "stage2.recovery";
            public string Label => "回收级与复用（内置接入）";

            public ProgramManagementContribution Contribute(ProgramManagementContext context)
            {
                var contribution = new ProgramManagementContribution();
                var section = new ProgramManagementSection
                {
                    id = ProgramManagementSections.Recovery, title = ProgramManagementSections.TitleOf(ProgramManagementSections.Recovery),
                    description = "已回收火箭级：成品身份、装配状态、剩余资源与接口兼容信息（来自 RecoveredStageService）",
                    source = Id
                };
                RecoveredStageService? service = RecoveredStageService.Instance;
                if (service != null)
                {
                    foreach (RecoveredStageRecord s in service.Stages)
                    {
                        if (s == null) continue;
                        var item = new ProgramManagementItem
                        {
                            id = "recovered:" + s.stageId,
                            sectionId = ProgramManagementSections.Recovery,
                            kind = "recovered-stage",
                            label = string.IsNullOrEmpty(s.label) ? "回收级 #" + s.stageId : s.label + " #" + s.stageId,
                            summary = $"{s.status}｜来源 {s.sourceRocketDefName}｜剩余燃料 {s.remainingFuelKg:0.#} kg｜Part {s.partDefNames?.Count ?? 0} 种",
                            status = s.status.ToString(),
                            blocked = !s.IsAvailable && s.status != RecoveredStageStatus.Consumed,
                            blockedReason = !s.IsAvailable && s.status != RecoveredStageStatus.Consumed ? $"回收级当前不可用：{s.status}" : "",
                            problem = s.status == RecoveredStageStatus.Lost,
                            mapId = s.mapId,
                            source = Id
                        };
                        item.SetField("sourceRocketDefName", s.sourceRocketDefName ?? "");
                        item.SetField("sourceDesignId", s.sourceDesignId ?? "");
                        item.SetField("sourceStageId", s.sourceStageId.ToString());
                        item.SetField("structuralStage", s.structuralStage.ToString());
                        item.SetField("reservedByOrderId", s.reservedByOrderId.ToString());
                        item.SetField("consumedByOrderId", s.consumedByOrderId.ToString());
                        item.metrics.Add(ProgramMetric.Of("remainingFuelKg", "剩余燃料", s.remainingFuelKg, "kg"));
                        item.metrics.Add(ProgramMetric.Of("partKinds", "Part 种类", s.partDefNames?.Count ?? 0, "", (s.partDefNames?.Count ?? 0).ToString()));
                        section.items.Add(item);
                    }
                }
                contribution.sections.Add(section);
                return contribution;
            }

            public ProgramManagementCommandResult Execute(ProgramManagementCommand command)
                => ProgramManagementCommandResult.Fail(command?.id ?? "", command?.targetId ?? "", "not-handled", "回收贡献者当前不提供管理指令。");
        }
    }
}
