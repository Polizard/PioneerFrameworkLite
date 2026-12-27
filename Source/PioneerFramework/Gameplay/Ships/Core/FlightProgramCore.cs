using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PioneerFramework.Ships
{
    // ══════════════════════════════════════════════════════════════════════
    //  飞行程序纯核（阶段二 §3「任务规划、飞行与回收」/ §5 验收 S05）
    //
    //  本文件只依赖 System 与 Ships/Core 的其他纯类型（CraftDesign / CraftStructureStage /
    //  CraftCapabilities / MissionCraftRules），不引用 Verse/Unity；主工程经通配编译同一份源码，
    //  PioneerFramework.Pure.Tests 经 Ships/Core/*.cs 链接直接测试。
    //
    //  分层：
    //   · 数据：FlightProgram（动作 + 触发条件）、LaunchMissionSpec（本次目标/时间/载荷/执行计划/实物）、
    //     FlightStagePlan（结构分级构成与分离边界，随设计/任务保存）。
    //   · 扩展点：IFlightProgramAction / IFlightTriggerCondition / IFlightProgramComposer /
    //     ISeparatedBodyProgram / IFlightRecoveryHandler 及各自静态注册表（Register/Unregister）。
    //   · 规则：内建触发条件求值、默认程序自动编排（可按优先级替换）、可行性规划（与执行分开）。
    //   · 执行：FlightProgramRunner 状态机（自动/手动/交还/完成/失败/取消 + 分离体子程序），
    //     动作与真实游戏的对接由运行时注册的 IFlightProgramAction 或测试替身完成。
    //
    //  框架只提供“编排 + 执行 + 分开记录结果”的骨架；具体动作、触发条件、默认规则与回收处置
    //  由子模组定义或替换，不在这里写死全局玩法限制。
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>框架内建动作 id（数据驱动；子模组可用任意自定义 id 走自己的 IFlightProgramAction）。</summary>
    public static class FlightProgramActionIds
    {
        public const string Ignition = "ignition";
        public const string StageSeparation = "stage-separation";
        public const string PayloadDeploy = "payload-deploy";
        public const string AutoStage = "auto-stage";
        public const string Recovery = "recovery";
        public const string EquipmentOperation = "equipment-operation";
        public const string Rendezvous = "rendezvous";
        public const string Docking = "docking";

        /// <summary>框架文档中列出的动作 id（不代表都已注册执行器；是否有执行器看 FlightProgramActionRegistry）。</summary>
        public static readonly string[] Known =
        {
            Ignition, StageSeparation, PayloadDeploy, AutoStage, Recovery,
            EquipmentOperation, Rendezvous, Docking
        };
    }

    /// <summary>框架内建触发条件 id。子模组可注册自定义条件。</summary>
    public static class FlightTriggerConditionIds
    {
        /// <summary>任务已过物理秒数（阈值比较）。</summary>
        public const string Time = "time";
        /// <summary>相对中心天体的高度（米，阈值比较）。</summary>
        public const string Altitude = "altitude";
        /// <summary>已实际入轨（圆轨解析档已建立）。</summary>
        public const string Orbit = "orbit";
        /// <summary>当前活动级号 ≤ stageId（stageId ≥ 0）；stageId &lt; 0 时按已发生分级次数 ≥ value。</summary>
        public const string Stage = "stage";
        /// <summary>当前活动级燃料比（0..1，阈值比较）。</summary>
        public const string Fuel = "fuel";
    }

    /// <summary>执行结果分项（设计 §3：发射、实际入轨、交会、对接、载荷部署、设备运行及回收分别报告）。</summary>
    public enum FlightOutcomeKind
    {
        None = -1,
        Launch = 0,
        ActualOrbit = 1,
        Rendezvous = 2,
        Docking = 3,
        PayloadDeployment = 4,
        EquipmentOperation = 5,
        Recovery = 6
    }

    /// <summary>单个分项的状态；各项独立，一级回收失败不会抹去入轨/载荷成功。</summary>
    public enum FlightOutcomeStatus
    {
        Pending = 0,
        Succeeded = 1,
        Failed = 2,
        Skipped = 3,
        Unknown = 4
    }

    /// <summary>程序动作在任务实例内的推进状态。</summary>
    public enum FlightActionState
    {
        Pending = 0,
        Succeeded = 1,
        Failed = 2,
        Skipped = 3
    }

    /// <summary>任务控制权状态（§3「玩家指挥，系统执行」）：自动推进、手动接管、交还、完成、失败、取消。</summary>
    public enum FlightMissionControlState
    {
        Autopilot = 0,
        Manual = 1,
        /// <summary>玩家已交还控制权；下一次自动推进后回到 Autopilot（不重置到计划起点）。</summary>
        Returned = 2,
        Completed = 3,
        Failed = 4,
        Cancelled = 5
    }

    /// <summary>本次发射任务的目标类型。</summary>
    public enum FlightMissionTargetKind
    {
        Orbit = 0,
        Spacecraft = 1,
        Point = 2
    }

    /// <summary>阈值比较方向（内建 time/altitude/fuel 条件使用）。</summary>
    public enum FlightComparison
    {
        GreaterOrEqual = 0,
        Greater = 1,
        LessOrEqual = 2,
        Less = 3,
        Equal = 4
    }

    /// <summary>分项/控制状态的可读文本。</summary>
    public static class FlightOutcomeRules
    {
        public static string Describe(FlightOutcomeKind kind) => kind switch
        {
            FlightOutcomeKind.Launch => "发射",
            FlightOutcomeKind.ActualOrbit => "实际入轨",
            FlightOutcomeKind.Rendezvous => "交会",
            FlightOutcomeKind.Docking => "对接",
            FlightOutcomeKind.PayloadDeployment => "载荷部署",
            FlightOutcomeKind.EquipmentOperation => "设备运行",
            FlightOutcomeKind.Recovery => "回收",
            _ => "未命名分项"
        };

        public static string Describe(FlightOutcomeStatus status) => status switch
        {
            FlightOutcomeStatus.Pending => "未完成",
            FlightOutcomeStatus.Succeeded => "成功",
            FlightOutcomeStatus.Failed => "失败",
            FlightOutcomeStatus.Skipped => "跳过",
            _ => "未知"
        };

        public static string Describe(FlightMissionControlState state) => state switch
        {
            FlightMissionControlState.Autopilot => "自动执行",
            FlightMissionControlState.Manual => "手动接管",
            FlightMissionControlState.Returned => "已交还（等待自动推进）",
            FlightMissionControlState.Completed => "已完成",
            FlightMissionControlState.Failed => "失败",
            FlightMissionControlState.Cancelled => "已取消",
            _ => state.ToString()
        };

        public static bool IsTerminal(FlightOutcomeStatus status)
            => status == FlightOutcomeStatus.Succeeded || status == FlightOutcomeStatus.Failed || status == FlightOutcomeStatus.Skipped;
    }

    // ──────────────────────────────────────────────────────────────────────
    //  数据模型
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>本次任务的载荷条目（载荷设计/舱段标识；部署条件与设备由子模组决定）。</summary>
    public sealed partial class FlightPayloadSpec
    {
        public string payloadId = "";
        public string defName = "";
        public string designId = "";
        public string description = "";
        /// <summary>执行航天器上的载荷舱部件 id（&lt;0 = 运行时自动取第一个可用载荷舱）。</summary>
        public int payloadBayPartId = -1;
        public int quantity = 1;

        public FlightPayloadSpec Clone() => new()
        {
            payloadId = payloadId ?? "", defName = defName ?? "", designId = designId ?? "",
            description = description ?? "", payloadBayPartId = payloadBayPartId, quantity = quantity
        };
    }

    /// <summary>本次任务目标：目标轨道 / 目标航天器 / 目标点。</summary>
    public sealed partial class LaunchMissionTarget
    {
        public FlightMissionTargetKind kind = FlightMissionTargetKind.Orbit;
        /// <summary>目标中心天体 id（轨道/目标点）。</summary>
        public int bodyId = -1;
        /// <summary>目标轨道高度（米，相对天体表面）；radiusMeters &gt; 0 时优先使用 radiusMeters。</summary>
        public double altitudeMeters = 200000.0;
        public double radiusMeters;
        /// <summary>预留：目标倾角（度）；框架不强制，交会/规划子模组解释。</summary>
        public double inclinationDegrees;
        /// <summary>目标航天器（kind == Spacecraft）。</summary>
        public int targetCraftId = -1;
        /// <summary>目标编队（可选；交会/对接/接近动作可直接引用）。</summary>
        public int targetGroupId = -1;
        /// <summary>目标点（kind == Point），经纬度与高度由子模组解释。</summary>
        public double latitudeDegrees;
        public double longitudeDegrees;
        public double pointAltitudeMeters;
        public string description = "";

        public double EffectiveRadiusMeters(double bodySurfaceRadiusMeters)
            => radiusMeters > 0.0 ? radiusMeters : bodySurfaceRadiusMeters + Math.Max(0.0, altitudeMeters);

        public string Describe()
        {
            if (!string.IsNullOrWhiteSpace(description)) return description;
            return kind switch
            {
                FlightMissionTargetKind.Orbit => $"天体 #{bodyId} 轨道 ({(radiusMeters > 0 ? $"R={radiusMeters / 1000.0:F0}km" : $"h={altitudeMeters / 1000.0:F0}km")})",
                FlightMissionTargetKind.Spacecraft => $"目标航天器 #{targetCraftId}",
                FlightMissionTargetKind.Point => $"天体 #{bodyId} 目标点 ({latitudeDegrees:F1}°, {longitudeDegrees:F1}°)",
                _ => "未指定目标"
            };
        }

        public LaunchMissionTarget Clone() => new()
        {
            kind = kind, bodyId = bodyId, altitudeMeters = altitudeMeters, radiusMeters = radiusMeters,
            inclinationDegrees = inclinationDegrees, targetCraftId = targetCraftId, targetGroupId = targetGroupId,
            latitudeDegrees = latitudeDegrees, longitudeDegrees = longitudeDegrees,
            pointAltitudeMeters = pointAltitudeMeters, description = description ?? ""
        };
    }

    /// <summary>
    /// 触发条件条目（数据）：conditionId 指向内建条件（time/altitude/orbit/stage/fuel）或子模组注册条件。
    /// 逻辑：动作内全部条件 AND（matchAny = true 时任一满足即可）。
    /// </summary>
    public sealed partial class FlightTriggerCondition
    {
        public string conditionId = FlightTriggerConditionIds.Time;
        /// <summary>阈值（秒/米/燃料比/分离次数等，含义由 conditionId 决定）。</summary>
        public double value;
        /// <summary>stage 条件的目标级号（&gt;=0）；&lt;0 时按 value = 已发生分级次数。</summary>
        public int stageId = -1;
        public FlightComparison compare = FlightComparison.GreaterOrEqual;
        /// <summary>子模组条件的键/参数（原样传回 IFlightTriggerCondition）。</summary>
        public string detail = "";

        public static FlightTriggerCondition TimeAtLeast(double seconds) => new()
        {
            conditionId = FlightTriggerConditionIds.Time, value = Math.Max(0.0, seconds),
            compare = FlightComparison.GreaterOrEqual
        };

        public static FlightTriggerCondition AltitudeAtLeast(double meters) => new()
        {
            conditionId = FlightTriggerConditionIds.Altitude, value = meters, compare = FlightComparison.GreaterOrEqual
        };

        public static FlightTriggerCondition OrbitReached() => new()
        {
            conditionId = FlightTriggerConditionIds.Orbit
        };

        public static FlightTriggerCondition StageAtMost(int stageId) => new()
        {
            conditionId = FlightTriggerConditionIds.Stage, stageId = stageId
        };

        public static FlightTriggerCondition FuelAtMost(double fraction) => new()
        {
            conditionId = FlightTriggerConditionIds.Fuel, value = fraction, compare = FlightComparison.LessOrEqual
        };

        public static FlightTriggerCondition Custom(string conditionId, string detail = "", double value = 0.0) => new()
        {
            conditionId = conditionId ?? "", detail = detail ?? "", value = value
        };

        public FlightTriggerCondition Clone() => new()
        {
            conditionId = conditionId ?? "", value = value, stageId = stageId, compare = compare, detail = detail ?? ""
        };
    }

    /// <summary>
    /// 飞行程序动作（数据）：动作类型 actionId（执行器由子模组/运行时注册）+ 触发条件 + 目标级/参数。
    /// 顺序 = 程序顺序（非 parallel 动作按列表顺序推进）；parallel 动作条件满足即触发、与顺序无关。
    /// </summary>
    public sealed partial class FlightProgramAction
    {
        /// <summary>程序内唯一实例 id（编辑/存档/状态跟踪用；为空时自动编号）。</summary>
        public string id = "";
        public string actionId = "";
        public string label = "";
        /// <summary>作用的目标级号（分离/点火等）；&lt;0 = 当前活动级 / 任务主体。</summary>
        public int stageId = -1;
        /// <summary>动作参数（载荷舱部件 id、目标编队 id、子模组自有键值）；含义由动作执行器解释。</summary>
        public string target = "";
        public string parameters = "";
        public bool enabled = true;
        /// <summary>可选动作：失败不阻塞后续顺序动作。</summary>
        public bool optional;
        /// <summary>并行动作：不占顺序游标，条件满足即可触发（如独立回收/设备运行）。</summary>
        public bool parallel;
        /// <summary>true = 任一触发条件满足即可；false（默认）= 全部满足。空列表 = 立即满足。</summary>
        public bool matchAny;
        /// <summary>该动作要记到哪个分项结果（None = 按 actionId 推断）。</summary>
        public FlightOutcomeKind outcomeKind = FlightOutcomeKind.None;
        /// <summary>声明执行该动作所需能力（None = 不额外声明）；规划查询与执行器可据此拒绝。</summary>
        public CraftCapabilities requiredCapabilities = CraftCapabilities.None;
        public List<FlightTriggerCondition> triggers = new();

        public FlightProgramAction Clone() => new()
        {
            id = id ?? "", actionId = actionId ?? "", label = label ?? "", stageId = stageId,
            target = target ?? "", parameters = parameters ?? "", enabled = enabled, optional = optional,
            parallel = parallel, matchAny = matchAny, outcomeKind = outcomeKind,
            requiredCapabilities = requiredCapabilities,
            triggers = (triggers ?? new List<FlightTriggerCondition>()).Where(t => t != null).Select(t => t.Clone()).ToList()
        };
    }

    /// <summary>飞行程序（可随设计/任务保存，也可作为模板；任务运行状态不写在这里）。</summary>
    public sealed partial class FlightProgram
    {
        public string programId = "";
        public string name = "";
        public string designId = "";
        public string notes = "";
        public int revision;
        public List<FlightProgramAction> actions = new();

        public FlightProgramAction? FindAction(string actionId)
        {
            if (string.IsNullOrEmpty(actionId)) return null;
            for (int i = 0; i < actions.Count; i++)
                if (actions[i] != null && (actions[i].id == actionId || actions[i].actionId == actionId)) return actions[i];
            return null;
        }

        public FlightProgram Clone() => new()
        {
            programId = programId ?? "", name = name ?? "", designId = designId ?? "",
            notes = notes ?? "", revision = revision,
            actions = (actions ?? new List<FlightProgramAction>()).Where(a => a != null).Select(a => a.Clone()).ToList()
        };
    }

    /// <summary>一个分离块（同一 stageId 下按 blockId 分组；blockId = -1 表示整级单块）。</summary>
    public sealed partial class FlightStageBlock
    {
        public int blockId = -1;
        public List<string> partIds = new();
        public FlightStageBlock Clone() => new() { blockId = blockId, partIds = new List<string>(partIds ?? new List<string>()) };
    }

    /// <summary>一个结构分级：级号 + 标签 + 成员与块划分（分离边界）。</summary>
    public sealed partial class FlightStageEntry
    {
        public int stageId;
        public string label = "";
        public List<string> partIds = new();
        public List<FlightStageBlock> blocks = new();

        public FlightStageEntry Clone() => new()
        {
            stageId = stageId, label = label ?? "", partIds = new List<string>(partIds ?? new List<string>()),
            blocks = (blocks ?? new List<FlightStageBlock>()).Where(b => b != null).Select(b => b.Clone()).ToList()
        };
    }

    /// <summary>
    /// 结构分级构成与分离边界的可保存导出形式（阶段二 §3「结构分级」）。
    /// 复用 CraftLayoutCore 的 CraftStructureStage 与 PartPlacement.stageId/blockId、CraftDesign.parts：
    /// FromDesign/FromLayout 导出；ToStructureStages 转回 CraftStructureStage；ApplyToDesign 恢复。
    /// </summary>
    public sealed partial class FlightStagePlan
    {
        public string designId = "";
        public string designName = "";
        public int designRevision;
        public int maxStageId;
        public List<FlightStageEntry> stages = new();
        public List<string> notes = new();

        public bool IsEmpty => stages == null || stages.Count == 0;

        public FlightStageEntry? FindStage(int stageId)
        {
            if (stages == null) return null;
            for (int i = 0; i < stages.Count; i++)
                if (stages[i] != null && stages[i].stageId == stageId) return stages[i];
            return null;
        }

        public FlightStagePlan Clone() => new()
        {
            designId = designId ?? "", designName = designName ?? "", designRevision = designRevision,
            maxStageId = maxStageId,
            stages = (stages ?? new List<FlightStageEntry>()).Where(s => s != null).Select(s => s.Clone()).ToList(),
            notes = new List<string>(notes ?? new List<string>())
        };
    }

    /// <summary>
    /// 发射任务规格：本次目标、时间、载荷、执行计划、执行对象（craftId）与随任务保存的分级构成。
    /// 不同任务可复用同一设计；实际任务必须绑定真实存在的成品航天器（创建时校验，不延后自动创建）。
    /// </summary>
    public sealed partial class LaunchMissionSpec
    {
        public string missionName = "";
        public LaunchMissionTarget target = new();
        /// <summary>计划开始物理 tick；&lt;0 = 尽快。</summary>
        public double plannedStartPhysicsTick = -1;
        public List<FlightPayloadSpec> payloads = new();
        /// <summary>执行计划（飞行程序）；为空时由默认程序自动编排。</summary>
        public FlightProgram? program;
        /// <summary>随任务保存的分级构成与分离边界（来自设计；可为空表示单级/未导出）。</summary>
        public FlightStagePlan stagePlan = new();
        /// <summary>绑定的实际航天器。</summary>
        public int craftId = -1;
        /// <summary>来源设计 id（可复用同一设计创建多个任务）。</summary>
        public string designId = "";
        /// <summary>任务声明所需能力（None = 不额外声明；具体设备/阶段要求由子模组通过动作与条件表达）。</summary>
        public CraftCapabilities requiredCapabilities = CraftCapabilities.None;
        public string notes = "";

        public LaunchMissionSpec Clone() => new()
        {
            missionName = missionName ?? "", target = target?.Clone() ?? new LaunchMissionTarget(),
            plannedStartPhysicsTick = plannedStartPhysicsTick,
            payloads = (payloads ?? new List<FlightPayloadSpec>()).Where(p => p != null).Select(p => p.Clone()).ToList(),
            program = program?.Clone(), stagePlan = stagePlan?.Clone() ?? new FlightStagePlan(),
            craftId = craftId, designId = designId ?? "", requiredCapabilities = requiredCapabilities,
            notes = notes ?? ""
        };
    }

    /// <summary>单个分项结果记录：状态 + 证据 + 发生时间（各项记录相互独立，不互相覆盖）。</summary>
    public sealed partial class FlightOutcomeRecord
    {
        public FlightOutcomeKind kind = FlightOutcomeKind.Launch;
        public FlightOutcomeStatus status = FlightOutcomeStatus.Pending;
        public string message = "";
        public List<string> evidence = new();
        public double missionTimeSeconds = -1;
        public double physicsTick = -1;
        public int groupId = -1;
        /// <summary>记录来源（动作 id / 分离体 id / 子模组上报者），可追溯。</summary>
        public string owner = "";

        public FlightOutcomeRecord Clone() => new()
        {
            kind = kind, status = status, message = message ?? "",
            evidence = new List<string>(evidence ?? new List<string>()),
            missionTimeSeconds = missionTimeSeconds, physicsTick = physicsTick, groupId = groupId,
            owner = owner ?? ""
        };
    }

    /// <summary>任务分项结果集合：Launch/ActualOrbit/Rendezvous/Docking/PayloadDeployment/EquipmentOperation/Recovery 分开记录。</summary>
    public sealed partial class FlightMissionResults
    {
        public List<FlightOutcomeRecord> records = new();

        public FlightOutcomeRecord? LatestOf(FlightOutcomeKind kind)
        {
            if (records == null) return null;
            for (int i = records.Count - 1; i >= 0; i--)
                if (records[i] != null && records[i].kind == kind) return records[i];
            return null;
        }

        public List<FlightOutcomeRecord> AllOf(FlightOutcomeKind kind)
        {
            var list = new List<FlightOutcomeRecord>();
            if (records == null) return list;
            for (int i = 0; i < records.Count; i++)
                if (records[i] != null && records[i].kind == kind) list.Add(records[i]);
            return list;
        }

        /// <summary>聚合状态：无记录=Pending；任一次失败=Failed；有未决=Pending；任一次成功=Succeeded；否则 Skipped。</summary>
        public FlightOutcomeStatus StatusOf(FlightOutcomeKind kind)
        {
            if (records == null) return FlightOutcomeStatus.Pending;
            bool any = false, pending = false, failed = false, succeeded = false;
            for (int i = 0; i < records.Count; i++)
            {
                FlightOutcomeRecord r = records[i];
                if (r == null || r.kind != kind) continue;
                any = true;
                if (r.status == FlightOutcomeStatus.Failed) failed = true;
                else if (r.status == FlightOutcomeStatus.Pending) pending = true;
                else if (r.status == FlightOutcomeStatus.Succeeded) succeeded = true;
            }
            if (!any) return FlightOutcomeStatus.Pending;
            if (failed) return FlightOutcomeStatus.Failed;
            if (pending) return FlightOutcomeStatus.Pending;
            if (succeeded) return FlightOutcomeStatus.Succeeded;
            return FlightOutcomeStatus.Skipped;
        }

        public bool HasTerminal(FlightOutcomeKind kind) => FlightOutcomeRules.IsTerminal(StatusOf(kind));
        public bool HasSucceeded(FlightOutcomeKind kind) => StatusOf(kind) == FlightOutcomeStatus.Succeeded;

        /// <summary>追加一条分项记录（不修改其他分项；返回新记录）。</summary>
        public FlightOutcomeRecord Record(FlightOutcomeKind kind, FlightOutcomeStatus status, string message,
            double missionTimeSeconds = -1, double physicsTick = -1, int groupId = -1, string evidence = "", string owner = "")
        {
            records ??= new List<FlightOutcomeRecord>();
            var rec = new FlightOutcomeRecord
            {
                kind = kind, status = status, message = message ?? "",
                missionTimeSeconds = missionTimeSeconds, physicsTick = physicsTick, groupId = groupId,
                owner = owner ?? ""
            };
            if (!string.IsNullOrWhiteSpace(evidence)) rec.evidence.Add(evidence);
            records.Add(rec);
            return rec;
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            foreach (FlightOutcomeKind kind in new[]
                     {
                         FlightOutcomeKind.Launch, FlightOutcomeKind.ActualOrbit, FlightOutcomeKind.Rendezvous,
                         FlightOutcomeKind.Docking, FlightOutcomeKind.PayloadDeployment,
                         FlightOutcomeKind.EquipmentOperation, FlightOutcomeKind.Recovery
                     })
            {
                if (sb.Length > 0) sb.Append("；");
                sb.Append(FlightOutcomeRules.Describe(kind)).Append('=').Append(FlightOutcomeRules.Describe(StatusOf(kind)));
            }
            return sb.ToString();
        }
    }

    /// <summary>动作在任务实例内的推进记录（按动作实例 id 定位，玩家改程序顺序也不丢已完成状态）。</summary>
    public sealed partial class FlightActionStateRecord
    {
        public string actionId = "";
        public string typeId = "";
        public FlightActionState state = FlightActionState.Pending;
        public string code = "";
        public string message = "";
        public double completedAtSeconds = -1;
        public List<string> evidence = new();

        public FlightActionStateRecord Clone() => new()
        {
            actionId = actionId ?? "", typeId = typeId ?? "", state = state, code = code ?? "",
            message = message ?? "", completedAtSeconds = completedAtSeconds,
            evidence = new List<string>(evidence ?? new List<string>())
        };
    }

    /// <summary>动作执行器产出的、可独立执行子程序的分离体描述（纯数据）。</summary>
    public sealed class FlightSeparatedBody
    {
        /// <summary>分离体编队 id（运行时为 SpaceEntityGroup.GroupId；测试可用任意 id）。</summary>
        public int bodyId = -1;
        public int stageId = -1;
        public string label = "";
        /// <summary>按实际控制能力评估出的能力集合（运行时来自 CraftCapabilityService 等）。</summary>
        public CraftCapabilities capabilities;
        public string capabilityNote = "";
    }

    /// <summary>分离体子程序的结束摘要（供 ISeparatedBodyProgram.OnProgramFinished 回调）。</summary>
    public sealed class FlightSeparatedBodyOutcome
    {
        public int bodyId = -1;
        public int stageId = -1;
        public string programId = "";
        public bool success;
        public string message = "";
    }

    /// <summary>分离体运行态：实际能力、选中的子模组程序、其动作推进状态。</summary>
    public sealed partial class FlightSeparatedBodyState
    {
        public int bodyId = -1;
        public int sourceGroupId = -1;
        public int stageId = -1;
        public string label = "";
        public CraftCapabilities capabilities;
        public string capabilityNote = "";
        public double separatedAtSeconds = -1;
        public string programId = "";
        public string programName = "";
        public bool programSelected;
        public bool noOpProgram;
        public FlightProgram? program;
        public List<FlightActionStateRecord> actionStates = new();
        public bool programFinished;
        public int actionsExecuted;
        public string statusMessage = "";

        public FlightSeparatedBodyState Clone() => new()
        {
            bodyId = bodyId, sourceGroupId = sourceGroupId, stageId = stageId, label = label ?? "",
            capabilities = capabilities, capabilityNote = capabilityNote ?? "",
            separatedAtSeconds = separatedAtSeconds, programId = programId ?? "",
            programName = programName ?? "", programSelected = programSelected, noOpProgram = noOpProgram,
            program = program?.Clone(),
            actionStates = (actionStates ?? new List<FlightActionStateRecord>()).Where(s => s != null).Select(s => s.Clone()).ToList(),
            programFinished = programFinished, actionsExecuted = actionsExecuted, statusMessage = statusMessage ?? ""
        };
    }

    /// <summary>从真实飞行状态（或测试替身）填给程序的只读上下文快照。</summary>
    public sealed class FlightProgramContext
    {
        public int groupId = -1;
        public double physicsTick;
        public double missionTimeSeconds;
        public double altitudeMeters = double.NaN;
        public double radiusMeters = double.NaN;
        public double speedMetersPerSecond = double.NaN;
        public double targetRadiusMeters = double.NaN;
        public bool hasOrbit;
        public int currentStageId;
        public int stageSeparationCount;
        public double fuelFraction = double.NaN;
        public double fuelKg = double.NaN;
        public bool groupExists = true;
        public bool groupActive = true;
        public string notes = "";

        public FlightProgramContext Clone() => (FlightProgramContext)MemberwiseClone();
    }

    // ──────────────────────────────────────────────────────────────────────
    //  执行结果 / 扩展接口 / 注册表
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>动作执行结果：成功/失败/跳过 + 可读原因 + 证据 + 产出的分离体。</summary>
    public sealed class FlightActionExecutionResult
    {
        public bool success;
        public bool skipped;
        public string code = "";
        public string message = "";
        public List<string> evidence = new();
        public List<FlightSeparatedBody> separatedBodies = new();

        public static FlightActionExecutionResult Ok(string message = "", params string[] evidence)
        {
            var r = new FlightActionExecutionResult { success = true, message = message ?? "", code = "ok" };
            if (evidence != null) foreach (string e in evidence) if (!string.IsNullOrWhiteSpace(e)) r.evidence.Add(e);
            return r;
        }

        public static FlightActionExecutionResult Fail(string code, string message, params string[] evidence)
        {
            var r = new FlightActionExecutionResult
            {
                success = false, code = string.IsNullOrEmpty(code) ? "failed" : code, message = message ?? ""
            };
            if (evidence != null) foreach (string e in evidence) if (!string.IsNullOrWhiteSpace(e)) r.evidence.Add(e);
            return r;
        }

        public static FlightActionExecutionResult Skip(string code, string message)
            => new() { skipped = true, code = string.IsNullOrEmpty(code) ? "skipped" : code, message = message ?? "" };
    }

    /// <summary>动作执行器看到的上下文（纯数据 + 运行时可从 Current.Game 取真实状态）。</summary>
    public sealed class FlightProgramExecutionContext
    {
        public LaunchMissionSpec? mission;
        public FlightProgram? program;
        public FlightProgramAction action = new();
        public FlightProgramContext flight = new();
        public double physicsTick;
        /// <summary>动作作用的目标编队（主任务编队或分离体编队）。</summary>
        public int groupId = -1;
        public int stageId = -1;
        public bool isSeparatedBody;
        public int bodyId = -1;
        public int sourceGroupId = -1;
        public CraftCapabilities bodyCapabilities;
        public string programId = "";
    }

    /// <summary>动作执行器扩展接口：按 actionId 注册；执行前自行复核，失败不抛异常。</summary>
    public interface IFlightProgramAction
    {
        string ActionId { get; }
        string DisplayName { get; }
        FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action);
    }

    /// <summary>触发条件扩展接口：子模组按 conditionId 注册（处理自定义条件）。</summary>
    public interface IFlightTriggerCondition
    {
        string ConditionId { get; }
        string DisplayName { get; }
        bool Evaluate(FlightProgramContext context, FlightTriggerCondition condition, out string reason);
    }

    /// <summary>动作执行器注册表（纯核；运行时与测试各自注册，测试在 finally 中 Unregister）。</summary>
    public static class FlightProgramActionRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, IFlightProgramAction> actions = new(StringComparer.Ordinal);

        public static IReadOnlyList<IFlightProgramAction> Actions
        {
            get
            {
                lock (sync)
                {
                    var list = new List<IFlightProgramAction>(actions.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.ActionId, b.ActionId));
                    return list;
                }
            }
        }

        public static bool Register(IFlightProgramAction action, out string error)
        {
            error = "";
            if (action == null) { error = "动作执行器不能为空。"; return false; }
            string id = action.ActionId ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "动作执行器必须提供稳定 ActionId。"; return false; }
            lock (sync)
            {
                if (actions.ContainsKey(id)) { error = $"动作 `{id}` 已注册执行器。"; return false; }
                actions[id] = action;
            }
            return true;
        }

        public static bool Unregister(string? actionId)
        {
            if (string.IsNullOrWhiteSpace(actionId)) return false;
            lock (sync) return actions.Remove(actionId!);
        }

        public static void Clear()
        {
            lock (sync) actions.Clear();
        }

        public static IFlightProgramAction? Find(string? actionId)
        {
            if (string.IsNullOrWhiteSpace(actionId)) return null;
            lock (sync) return actions.TryGetValue(actionId!, out IFlightProgramAction? action) ? action : null;
        }

        public static bool Contains(string? actionId) => Find(actionId) != null;
    }

    /// <summary>子模组触发条件注册表（内建 time/altitude/orbit/stage/fuel 不在这里）。</summary>
    public static class FlightProgramTriggerRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, IFlightTriggerCondition> conditions = new(StringComparer.Ordinal);

        public static IReadOnlyList<IFlightTriggerCondition> Conditions
        {
            get
            {
                lock (sync)
                {
                    var list = new List<IFlightTriggerCondition>(conditions.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.ConditionId, b.ConditionId));
                    return list;
                }
            }
        }

        public static bool Register(IFlightTriggerCondition condition, out string error)
        {
            error = "";
            if (condition == null) { error = "触发条件不能为空。"; return false; }
            string id = condition.ConditionId ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "触发条件必须提供稳定 ConditionId。"; return false; }
            if (IsBuiltIn(id)) { error = $"触发条件 `{id}` 是内建 id，不能覆盖；请使用自定义 id。"; return false; }
            lock (sync)
            {
                if (conditions.ContainsKey(id)) { error = $"触发条件 `{id}` 已注册。"; return false; }
                conditions[id] = condition;
            }
            return true;
        }

        public static bool Unregister(string? conditionId)
        {
            if (string.IsNullOrWhiteSpace(conditionId)) return false;
            lock (sync) return conditions.Remove(conditionId!);
        }

        public static void Clear()
        {
            lock (sync) conditions.Clear();
        }

        public static IFlightTriggerCondition? Find(string? conditionId)
        {
            if (string.IsNullOrWhiteSpace(conditionId)) return null;
            lock (sync) return conditions.TryGetValue(conditionId!, out IFlightTriggerCondition? c) ? c : null;
        }

        public static bool Contains(string? conditionId) => Find(conditionId) != null;

        public static bool IsBuiltIn(string? conditionId) => conditionId switch
        {
            FlightTriggerConditionIds.Time => true,
            FlightTriggerConditionIds.Altitude => true,
            FlightTriggerConditionIds.Orbit => true,
            FlightTriggerConditionIds.Stage => true,
            FlightTriggerConditionIds.Fuel => true,
            _ => false
        };
    }

    /// <summary>回收处置处理器扩展接口：由子模组注册回收设备/程序，框架 recovery 动作转交并报告结果。</summary>
    public interface IFlightRecoveryHandler
    {
        string Id { get; }
        string DisplayName { get; }
        /// <summary>能否处置此目标（按实际设备/能力/条件）；不可行给具体原因。</summary>
        bool CanHandle(FlightProgramExecutionContext context, FlightProgramAction action, out string reason);
        FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action);
    }

    /// <summary>回收处置处理器注册表（默认空：未安装回收子模组时 recovery 动作会明确拒绝）。</summary>
    public static class FlightRecoveryHandlerRegistry
    {
        private static readonly object sync = new();
        private static readonly List<IFlightRecoveryHandler> handlers = new();

        public static IReadOnlyList<IFlightRecoveryHandler> Handlers
        {
            get { lock (sync) return new List<IFlightRecoveryHandler>(handlers); }
        }

        public static bool Register(IFlightRecoveryHandler handler, out string error)
        {
            error = "";
            if (handler == null) { error = "回收处理器不能为空。"; return false; }
            if (string.IsNullOrWhiteSpace(handler.Id)) { error = "回收处理器必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                for (int i = 0; i < handlers.Count; i++)
                    if (handlers[i] != null && handlers[i].Id == handler.Id) { error = $"回收处理器 `{handler.Id}` 已注册。"; return false; }
                handlers.Add(handler);
            }
            return true;
        }

        public static bool Unregister(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return handlers.RemoveAll(h => h != null && h.Id == id) > 0;
        }

        public static void Clear()
        {
            lock (sync) handlers.Clear();
        }
    }

    /// <summary>
    /// 分离体可选子程序扩展点（阶段二 §3：分级后各分离体按实际控制能力独立执行可选子程序；
    /// 子模组决定处置/回收程序，不要求玩家逐级编程）。默认注册表只有 no-op（无操作）。
    /// </summary>
    public interface ISeparatedBodyProgram
    {
        string ProgramId { get; }
        string DisplayName { get; }
        /// <summary>选择优先级（大者先试）；框架默认无操作程序优先级最低。</summary>
        int Priority { get; }
        /// <summary>该分离体能否按本程序处置（按实际控制能力与子模组规则判断）；不可行必须给具体原因。</summary>
        bool CanHandle(FlightSeparatedBodyState body, out string reason);
        /// <summary>为该分离体生成可选子程序（动作/触发条件由子模组定义）；null 或空动作 = 无操作。</summary>
        FlightProgram? ComposeProgram(FlightSeparatedBodyState body);
        /// <summary>子程序结束（成功/失败/空程序）时的可选回调；默认无操作。</summary>
        void OnProgramFinished(FlightSeparatedBodyState body, FlightSeparatedBodyOutcome outcome);
    }

    /// <summary>
    /// 分离体子程序基类：把“实际控制能力”门控做在前头。
    /// 子模组按需覆盖 Priority / RequiredCapabilities / AnyOfCapabilities / CheckSpecific / ComposeProgram。
    /// </summary>
    public abstract class SeparatedBodyProgramBase : ISeparatedBodyProgram
    {
        public abstract string ProgramId { get; }
        public abstract string DisplayName { get; }
        public virtual int Priority => 0;
        /// <summary>必须全部具备的能力（None = 不要求）。</summary>
        public virtual CraftCapabilities RequiredCapabilities => CraftCapabilities.None;
        /// <summary>至少具备其中一项的能力（None = 不要求）。例如 Autonomous | RemoteControl | Communication。</summary>
        public virtual CraftCapabilities AnyOfCapabilities => CraftCapabilities.None;

        public bool CanHandle(FlightSeparatedBodyState body, out string reason)
        {
            reason = "";
            CraftCapabilities have = body?.capabilities ?? CraftCapabilities.None;
            if (RequiredCapabilities != CraftCapabilities.None && (have & RequiredCapabilities) != RequiredCapabilities)
            {
                reason = "缺少所需能力：" + CraftCapabilityRules.Describe(RequiredCapabilities & ~have);
                return false;
            }
            if (AnyOfCapabilities != CraftCapabilities.None && (have & AnyOfCapabilities) == CraftCapabilities.None)
            {
                reason = "缺少控制能力（需要以下任一：" + CraftCapabilityRules.Describe(AnyOfCapabilities)
                    + "）；当前：" + CraftCapabilityRules.Describe(have);
                return false;
            }
            return CheckSpecific(body, out reason);
        }

        protected virtual bool CheckSpecific(FlightSeparatedBodyState body, out string reason)
        {
            reason = "";
            return true;
        }

        public abstract FlightProgram? ComposeProgram(FlightSeparatedBodyState body);
        public virtual void OnProgramFinished(FlightSeparatedBodyState body, FlightSeparatedBodyOutcome outcome) { }
    }

    /// <summary>默认无操作程序：任何分离体都可回退到它（不执行任何处置/回收）。</summary>
    public sealed class NoOpSeparatedBodyProgram : ISeparatedBodyProgram
    {
        public const string Id = "framework.no-op";
        public string ProgramId => Id;
        public string DisplayName => "默认无操作";
        public int Priority => int.MinValue;
        public bool CanHandle(FlightSeparatedBodyState body, out string reason)
        {
            reason = "默认无操作：不执行回收/处置；子模组可注册 ISeparatedBodyProgram 接管。";
            return true;
        }
        public FlightProgram? ComposeProgram(FlightSeparatedBodyState body) => null;
        public void OnProgramFinished(FlightSeparatedBodyState body, FlightSeparatedBodyOutcome outcome) { }
    }

    /// <summary>分离体子程序注册表（默认含 no-op；Clear 只清子模组注册项，保留无操作回退）。</summary>
    public static class SeparatedBodyProgramRegistry
    {
        private static readonly object sync = new();
        private static readonly List<ISeparatedBodyProgram> programs = new();

        static SeparatedBodyProgramRegistry()
        {
            programs.Add(new NoOpSeparatedBodyProgram());
        }

        public static IReadOnlyList<ISeparatedBodyProgram> Programs
        {
            get
            {
                lock (sync)
                {
                    var list = new List<ISeparatedBodyProgram>(programs);
                    list.Sort((a, b) =>
                    {
                        int p = b.Priority.CompareTo(a.Priority);
                        return p != 0 ? p : string.CompareOrdinal(a.ProgramId, b.ProgramId);
                    });
                    return list;
                }
            }
        }

        public static bool Register(ISeparatedBodyProgram program, out string error)
        {
            error = "";
            if (program == null) { error = "分离体子程序不能为空。"; return false; }
            string id = program.ProgramId ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "分离体子程序必须提供稳定 ProgramId。"; return false; }
            if (id == NoOpSeparatedBodyProgram.Id) { error = "默认无操作程序由框架保留，不能重复注册。"; return false; }
            lock (sync)
            {
                for (int i = 0; i < programs.Count; i++)
                    if (programs[i] != null && programs[i].ProgramId == id) { error = $"分离体子程序 `{id}` 已注册。"; return false; }
                programs.Add(program);
            }
            return true;
        }

        public static bool Unregister(string? programId)
        {
            if (string.IsNullOrWhiteSpace(programId) || programId == NoOpSeparatedBodyProgram.Id) return false;
            lock (sync) return programs.RemoveAll(p => p != null && p.ProgramId == programId) > 0;
        }

        /// <summary>清空全部子模组程序（保留框架 no-op 回退）；测试清理用。</summary>
        public static void Clear()
        {
            lock (sync)
            {
                programs.Clear();
                programs.Add(new NoOpSeparatedBodyProgram());
            }
        }

        public static ISeparatedBodyProgram? Find(string? programId)
        {
            if (string.IsNullOrWhiteSpace(programId)) return null;
            lock (sync)
            {
                for (int i = 0; i < programs.Count; i++)
                    if (programs[i] != null && programs[i].ProgramId == programId) return programs[i];
            }
            return null;
        }

        /// <summary>按实际能力选第一个 CanHandle 的注册程序；都不行则回退 no-op。</summary>
        public static bool TrySelect(FlightSeparatedBodyState body, out ISeparatedBodyProgram? selected, out string reason)
        {
            selected = null;
            var denied = new List<string>();
            IReadOnlyList<ISeparatedBodyProgram> ordered = Programs;
            for (int i = 0; i < ordered.Count; i++)
            {
                ISeparatedBodyProgram p = ordered[i];
                if (p == null || p is NoOpSeparatedBodyProgram) continue;
                bool ok;
                string why = "";
                try { ok = p.CanHandle(body, out why); }
                catch (Exception e) { ok = false; why = "程序判定异常：" + e.Message; }
                if (ok)
                {
                    selected = p;
                    reason = $"按实际能力选择子程序 `{p.ProgramId}`（{p.DisplayName}）。";
                    return true;
                }
                if (!string.IsNullOrWhiteSpace(why)) denied.Add($"{p.ProgramId}：{why}");
            }
            selected = Find(NoOpSeparatedBodyProgram.Id) ?? new NoOpSeparatedBodyProgram();
            reason = denied.Count > 0
                ? "未找到可处置该分离体的子模组程序，回退默认无操作（" + string.Join("；", denied) + "）。"
                : "未注册子模组分离体程序，默认无操作。";
            return false;
        }
    }


    // ──────────────────────────────────────────────────────────────────────
    //  触发条件求值（内建 + 子模组注册）
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>触发条件求值入口：内建 time/altitude/orbit/stage/fuel 走固定口径，其余查子模组注册表。</summary>
    public static class FlightTriggerEvaluator
    {
        public static bool IsKnown(string? conditionId)
        {
            if (string.IsNullOrWhiteSpace(conditionId)) return false;
            return FlightProgramTriggerRegistry.IsBuiltIn(conditionId) || FlightProgramTriggerRegistry.Contains(conditionId);
        }

        public static bool Evaluate(FlightTriggerCondition? condition, FlightProgramContext? context, out string reason)
        {
            reason = "";
            if (condition == null) { reason = "触发条件为空。"; return false; }
            context ??= new FlightProgramContext();
            string id = condition.conditionId ?? "";
            switch (id)
            {
                case FlightTriggerConditionIds.Time:
                    return EvaluateThreshold(context.missionTimeSeconds, "任务时间", "秒", condition, out reason);
                case FlightTriggerConditionIds.Altitude:
                    return EvaluateThreshold(context.altitudeMeters, "高度", "米", condition, out reason);
                case FlightTriggerConditionIds.Fuel:
                    return EvaluateThreshold(context.fuelFraction, "活动级燃料比", "", condition, out reason, "F3");
                case FlightTriggerConditionIds.Orbit:
                    if (context.hasOrbit) return true;
                    reason = "尚未实际入轨（未检测到圆轨解析档）";
                    return false;
                case FlightTriggerConditionIds.Stage:
                    if (condition.stageId >= 0)
                    {
                        if (context.currentStageId <= condition.stageId) return true;
                        reason = $"当前活动级 {context.currentStageId} 尚未降到 {condition.stageId} 级及以下";
                        return false;
                    }
                    else
                    {
                        double need = Math.Max(0.0, condition.value);
                        if (context.stageSeparationCount >= need) return true;
                        reason = $"已发生分级 {context.stageSeparationCount} 次 < 需要 {need:F0} 次";
                        return false;
                    }
            }
            IFlightTriggerCondition? custom = FlightProgramTriggerRegistry.Find(id);
            if (custom == null)
            {
                reason = $"触发条件 `{id}` 未注册（需要子模组注册 IFlightTriggerCondition；内建条件：time/altitude/orbit/stage/fuel）。";
                return false;
            }
            try
            {
                bool ok = custom.Evaluate(context, condition, out string customReason);
                reason = customReason ?? "";
                if (!ok && string.IsNullOrEmpty(reason)) reason = $"子模组条件 `{id}` 未满足。";
                return ok;
            }
            catch (Exception e)
            {
                reason = $"子模组条件 `{id}` 求值异常：{e.Message}";
                return false;
            }
        }

        private static bool EvaluateThreshold(double actual, string label, string unit, FlightTriggerCondition condition,
            out string reason, string format = "F1")
        {
            reason = "";
            string u = unit ?? "";
            if (double.IsNaN(actual))
            {
                reason = $"{label}未知（NaN），无法与阈值 {condition.value.ToString(format)} {u} 比较";
                return false;
            }
            double threshold = condition.value;
            bool ok = condition.compare switch
            {
                FlightComparison.GreaterOrEqual => actual >= threshold,
                FlightComparison.Greater => actual > threshold,
                FlightComparison.LessOrEqual => actual <= threshold,
                FlightComparison.Less => actual < threshold,
                FlightComparison.Equal => Math.Abs(actual - threshold) <= 1e-9,
                _ => false
            };
            if (ok) return true;
            reason = $"{label}={actual.ToString(format)}{u} 未满足 {Symbol(condition.compare)} {threshold.ToString(format)}{u}";
            return false;
        }

        private static string Symbol(FlightComparison comparison) => comparison switch
        {
            FlightComparison.GreaterOrEqual => ">=",
            FlightComparison.Greater => ">",
            FlightComparison.LessOrEqual => "<=",
            FlightComparison.Less => "<",
            FlightComparison.Equal => "==",
            _ => "?"
        };
    }

    // ──────────────────────────────────────────────────────────────────────
    //  结构分级构成与分离边界（复用 CraftStructureStage / PartPlacement.stageId/blockId）
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>从 CraftDesign.parts / CraftLayoutSnapshot / CraftStructureStage 导出与恢复结构分级。</summary>
    public static class FlightStagePlanRules
    {
        /// <summary>从设计导出：stageId 降序（发射先抛大号级），级内 blockId 升序（-1 单块最先）。</summary>
        public static FlightStagePlan FromDesign(CraftDesign? design)
        {
            if (design == null) return new FlightStagePlan();
            return FromParts(design.parts, design.designId, design.name, design.revision);
        }

        public static FlightStagePlan FromLayout(CraftLayoutSnapshot? layout)
        {
            if (layout == null) return new FlightStagePlan();
            return FromParts(layout.parts, layout.sourceDesignId, layout.sourceName, layout.sourceRevision);
        }

        /// <summary>从 PartPlacement 列表导出分级构成与分离边界（只计未取消的已安装件）。</summary>
        public static FlightStagePlan FromParts(IEnumerable<PartPlacement>? parts, string designId = "",
            string designName = "", int designRevision = 0, IEnumerable<CraftStructureStage>? structureStages = null)
        {
            var plan = new FlightStagePlan
            {
                designId = designId ?? "", designName = designName ?? "", designRevision = designRevision
            };
            var labels = new Dictionary<int, string>();
            if (structureStages != null)
            {
                foreach (CraftStructureStage s in structureStages)
                    if (s != null && !string.IsNullOrEmpty(s.label)) labels[s.stageId] = s.label;
            }
            var byStage = new SortedDictionary<int, SortedDictionary<int, List<string>>>();
            if (parts != null)
            {
                foreach (PartPlacement p in parts)
                {
                    if (p == null || p.cancelled || string.IsNullOrEmpty(p.instanceId)) continue;
                    int stageId = Math.Max(0, p.stageId);
                    int blockId = p.blockId;
                    if (!byStage.TryGetValue(stageId, out SortedDictionary<int, List<string>>? blocks))
                    {
                        blocks = new SortedDictionary<int, List<string>>();
                        byStage[stageId] = blocks;
                    }
                    if (!blocks.TryGetValue(blockId, out List<string>? ids))
                    {
                        ids = new List<string>();
                        blocks[blockId] = ids;
                    }
                    ids.Add(p.instanceId);
                }
            }
            foreach (KeyValuePair<int, SortedDictionary<int, List<string>>> stage in byStage.Reverse())
            {
                var entry = new FlightStageEntry { stageId = stage.Key };
                if (labels.TryGetValue(stage.Key, out string? label)) entry.label = label;
                foreach (KeyValuePair<int, List<string>> block in stage.Value)
                {
                    entry.blocks.Add(new FlightStageBlock { blockId = block.Key, partIds = new List<string>(block.Value) });
                    entry.partIds.AddRange(block.Value);
                }
                plan.stages.Add(entry);
                if (stage.Key > plan.maxStageId) plan.maxStageId = stage.Key;
            }
            return plan;
        }

        /// <summary>转回 CraftLayoutCore 的 CraftStructureStage 列表（按级号降序；partIds 为该级全部成员）。</summary>
        public static List<CraftStructureStage> ToStructureStages(FlightStagePlan? plan)
        {
            var result = new List<CraftStructureStage>();
            if (plan?.stages == null) return result;
            foreach (FlightStageEntry entry in plan.stages)
            {
                if (entry == null) continue;
                var stage = new CraftStructureStage { stageId = entry.stageId, label = entry.label ?? "" };
                if (entry.partIds != null && entry.partIds.Count > 0) stage.partIds.AddRange(entry.partIds);
                else if (entry.blocks != null)
                    foreach (FlightStageBlock b in entry.blocks)
                        if (b?.partIds != null) stage.partIds.AddRange(b.partIds);
                result.Add(stage);
            }
            return result;
        }

        /// <summary>把分级构成/分离边界写回设计（按实例 id 恢复 stageId/blockId）；返回恢复的件数。</summary>
        public static int ApplyToDesign(CraftDesign? design, FlightStagePlan? plan)
        {
            if (design?.parts == null || plan?.stages == null) return 0;
            var map = new Dictionary<string, (int stageId, int blockId)>(StringComparer.Ordinal);
            foreach (FlightStageEntry entry in plan.stages)
            {
                if (entry == null) continue;
                if (entry.blocks != null && entry.blocks.Count > 0)
                {
                    foreach (FlightStageBlock b in entry.blocks)
                    {
                        if (b?.partIds == null) continue;
                        int blockId = b.partIds.Count > 0 ? b.blockId : -1;
                        foreach (string id in b.partIds) if (!string.IsNullOrEmpty(id)) map[id] = (entry.stageId, blockId);
                    }
                }
                else if (entry.partIds != null)
                {
                    foreach (string id in entry.partIds) if (!string.IsNullOrEmpty(id)) map[id] = (entry.stageId, -1);
                }
            }
            int applied = 0;
            foreach (PartPlacement p in design.parts)
            {
                if (p == null || string.IsNullOrEmpty(p.instanceId)) continue;
                if (!map.TryGetValue(p.instanceId, out (int stageId, int blockId) value)) continue;
                p.stageId = value.stageId;
                p.blockId = value.blockId;
                applied++;
            }
            return applied;
        }

        /// <summary>校验分级构成：级号非负、级号不重复、成员不重复/不落空。</summary>
        public static List<string> Validate(FlightStagePlan? plan)
        {
            var errors = new List<string>();
            if (plan == null || plan.stages == null || plan.stages.Count == 0) return errors;
            var stageIds = new HashSet<int>();
            var partIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlightStageEntry entry in plan.stages)
            {
                if (entry == null) { errors.Add("分级条目为空。"); continue; }
                if (entry.stageId < 0) errors.Add($"分级号 {entry.stageId} 无效（必须 >= 0）。");
                if (!stageIds.Add(entry.stageId)) errors.Add($"分级号 {entry.stageId} 重复。");
                if (entry.blocks != null && entry.blocks.Count > 0)
                {
                    var blockIds = new HashSet<int>();
                    foreach (FlightStageBlock block in entry.blocks)
                    {
                        if (block == null) { errors.Add($"分级 {entry.stageId} 含空块。"); continue; }
                        if (!blockIds.Add(block.blockId)) errors.Add($"分级 {entry.stageId} 的块号 {block.blockId} 重复。");
                        if (block.partIds == null || block.partIds.Count == 0) errors.Add($"分级 {entry.stageId} 的块 {block.blockId} 没有成员 Part。");
                        else
                            foreach (string id in block.partIds)
                            {
                                if (string.IsNullOrEmpty(id)) continue;
                                if (!partIds.Add(id)) errors.Add($"Part `{id}` 同时出现在多个分级/块中（分离边界不唯一）。");
                            }
                    }
                }
                else if (entry.partIds == null || entry.partIds.Count == 0) errors.Add($"分级 {entry.stageId} 没有成员 Part。");
            }
            return errors;
        }

        public static string Describe(FlightStagePlan? plan)
        {
            if (plan == null || plan.stages == null || plan.stages.Count == 0) return "无分级构成（单级或未导出）。";
            var sb = new StringBuilder();
            foreach (FlightStageEntry entry in plan.stages)
            {
                if (entry == null) continue;
                if (sb.Length > 0) sb.Append("；");
                int blocks = entry.blocks?.Count ?? 0;
                sb.Append($"级 {entry.stageId}").Append(string.IsNullOrEmpty(entry.label) ? "" : "(" + entry.label + ")")
                    .Append($"：{entry.partIds?.Count ?? 0} 件").Append(blocks > 1 ? $"/{blocks} 块" : "");
            }
            return sb.ToString();
        }
    }

    // ──────────────────────────────────────────────────────────────────────
    //  飞行程序规则（校验/归一化/动作→分项映射）
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>程序校验结果：blockers 会阻止可行；warnings 只提示。</summary>
    public sealed class FlightProgramValidation
    {
        public List<string> blockers = new();
        public List<string> warnings = new();
        public bool ok => blockers.Count == 0;
    }

    /// <summary>飞行程序纯规则：动作实例 id 归一化、校验、动作→分项映射。</summary>
    public static class FlightProgramRules
    {
        /// <summary>动作状态键：优先 action.id，空则按位置（归一化后应为唯一 id）。</summary>
        public static string ActionKey(FlightProgramAction? action, int index)
        {
            if (action != null && !string.IsNullOrEmpty(action.id)) return action.id;
            return "#" + index;
        }

        /// <summary>为空 id 的动作分配稳定实例 id（act-1, act-2...；避免与已有 id 冲突）。</summary>
        public static void NormalizeActionIds(FlightProgram? program)
        {
            if (program?.actions == null) return;
            program.actions.RemoveAll(a => a == null);
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < program.actions.Count; i++)
            {
                FlightProgramAction a = program.actions[i];
                a.triggers ??= new List<FlightTriggerCondition>();
                if (!string.IsNullOrEmpty(a.id) && used.Add(a.id)) continue;
                int n = i + 1;
                string id = "act-" + n;
                while (!used.Add(id)) id = "act-" + (++n);
                a.id = id;
            }
        }

        public static FlightProgram CreateEmpty(string name = "", string programId = "") => new()
        {
            programId = programId ?? "", name = name ?? ""
        };

        /// <summary>校验程序：动作/条件是否已注册、实例 id 是否唯一、分级/载荷声明是否自洽。</summary>
        public static FlightProgramValidation Validate(FlightProgram? program, Func<string, bool>? actionKnown = null,
            Func<string, bool>? conditionKnown = null, FlightStagePlan? stagePlan = null)
        {
            var v = new FlightProgramValidation();
            actionKnown ??= FlightProgramActionRegistry.Contains;
            conditionKnown ??= FlightTriggerEvaluator.IsKnown;
            if (program == null) { v.blockers.Add("飞行程序为空。"); return v; }
            if (program.actions == null || program.actions.Count == 0)
            {
                v.blockers.Add("飞行程序没有动作；请自动编排默认程序或手动添加动作。");
                return v;
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            int active = 0;
            for (int i = 0; i < program.actions.Count; i++)
            {
                FlightProgramAction? a = program.actions[i];
                if (a == null) { v.blockers.Add($"第 {i + 1} 个动作为空。"); continue; }
                string key = ActionKey(a, i);
                if (!ids.Add(key)) v.blockers.Add($"动作实例 id `{key}` 重复。");
                if (string.IsNullOrWhiteSpace(a.actionId)) { v.blockers.Add($"动作 `{key}` 缺少 actionId。"); continue; }
                if (!actionKnown(a.actionId))
                {
                    string known = string.Join("/", FlightProgramActionRegistry.Actions.Select(x => x.ActionId));
                    v.blockers.Add($"动作 `{a.actionId}` 未注册执行器（需要子模组注册 IFlightProgramAction；当前已注册：{(string.IsNullOrEmpty(known) ? "无" : known)}）。");
                }
                if (a.enabled) active++;
                if (a.triggers != null)
                {
                    for (int t = 0; t < a.triggers.Count; t++)
                    {
                        FlightTriggerCondition? c = a.triggers[t];
                        if (c == null) { v.blockers.Add($"动作 `{key}` 的第 {t + 1} 个触发条件为空。"); continue; }
                        if (!conditionKnown(c.conditionId))
                        {
                            v.blockers.Add($"动作 `{key}` 的触发条件 `{c.conditionId}` 未注册（需要子模组注册 IFlightTriggerCondition；"
                                + "内建：time/altitude/orbit/stage/fuel）。");
                        }
                    }
                }
                if (a.actionId == FlightProgramActionIds.StageSeparation)
                {
                    if (a.stageId <= 0) v.blockers.Add($"分级分离动作 `{key}` 必须指定 stageId > 0。");
                    else if (stagePlan != null && !stagePlan.IsEmpty && stagePlan.FindStage(a.stageId) == null)
                        v.blockers.Add($"分级分离动作 `{key}` 的目标级 {a.stageId} 不存在于分级构成（{FlightStagePlanRules.Describe(stagePlan)}）。");
                }
                if (a.actionId == FlightProgramActionIds.PayloadDeploy && a.requiredCapabilities == CraftCapabilities.None)
                    v.warnings.Add($"载荷部署动作 `{key}` 未声明所需能力（由执行器/子模组自行复核载荷舱）。");
            }
            if (active == 0) v.blockers.Add("飞行程序没有启用的动作。");
            return v;
        }

        public static string Describe(FlightProgram? program)
        {
            if (program == null) return "无飞行程序";
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(program.name)) sb.Append(program.name).Append("：");
            sb.Append(program.actions?.Count ?? 0).Append(" 个动作");
            if (program.actions != null && program.actions.Count > 0)
            {
                sb.Append(" [");
                for (int i = 0; i < program.actions.Count; i++)
                {
                    if (i > 0) sb.Append("，");
                    FlightProgramAction? a = program.actions[i];
                    if (a == null) continue;
                    sb.Append(string.IsNullOrEmpty(a.label) ? a.actionId : a.label);
                    if (!a.enabled) sb.Append("(禁用)");
                    if (a.parallel) sb.Append("(并行)");
                }
                sb.Append(']');
            }
            return sb.ToString();
        }
    }

    // ──────────────────────────────────────────────────────────────────────
    //  默认程序自动编排（子模组可注册更高优先级编排器替换默认规则）
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>默认程序编排选项（默认规则参数；玩家可改程序，子模组可替换编排器）。</summary>
    public sealed class FlightProgramCompositionOptions
    {
        public bool includeIgnition = true;
        public bool includeStageSeparation = true;
        public bool includePayloadDeployment = true;
        /// <summary>默认抛级触发：活动级燃料比 ≤ 该阈值（与后端油尽抛级同口径）。</summary>
        public double stageFuelFractionThreshold = 0.02;

        public FlightProgramCompositionOptions Clone() => (FlightProgramCompositionOptions)MemberwiseClone();
    }

    /// <summary>默认程序编排输入上下文（纯数据；设计/分级/载荷信息）。</summary>
    public sealed class FlightProgramCompositionContext
    {
        public LaunchMissionSpec? spec;
        public CraftDesign? design;
        public FlightStagePlan? stagePlan;
        public CraftCapabilities craftCapabilities;
        /// <summary>≥0 时覆盖从 stagePlan 推导的最大级。</summary>
        public int maxStageId = -1;
        public bool hasPayload;
        public List<FlightPayloadSpec> payloads = new();
        public FlightProgramCompositionOptions options = new();
    }

    /// <summary>默认程序编排器扩展接口：按优先级依次尝试，首个成功者产出默认程序。</summary>
    public interface IFlightProgramComposer
    {
        string ComposerId { get; }
        int Priority { get; }
        /// <summary>把自动编排的动作写入 program（调用方保证 program 为空）；返回 false 表示交给下一个编排器。</summary>
        bool TryCompose(FlightProgramCompositionContext context, FlightProgram program, out string reason);
    }

    /// <summary>默认程序编排器注册表（默认含框架分级编排器；Clear 保留框架默认）。</summary>
    public static class FlightProgramComposerRegistry
    {
        private static readonly object sync = new();
        private static readonly List<IFlightProgramComposer> composers = new();

        static FlightProgramComposerRegistry()
        {
            composers.Add(new StagedFlightProgramComposer());
        }

        public static IReadOnlyList<IFlightProgramComposer> Composers
        {
            get
            {
                lock (sync)
                {
                    var list = new List<IFlightProgramComposer>(composers);
                    list.Sort((a, b) =>
                    {
                        int p = b.Priority.CompareTo(a.Priority);
                        return p != 0 ? p : string.CompareOrdinal(a.ComposerId, b.ComposerId);
                    });
                    return list;
                }
            }
        }

        public static bool Register(IFlightProgramComposer composer, out string error)
        {
            error = "";
            if (composer == null) { error = "编排器不能为空。"; return false; }
            if (string.IsNullOrWhiteSpace(composer.ComposerId)) { error = "编排器必须提供稳定 ComposerId。"; return false; }
            lock (sync)
            {
                for (int i = 0; i < composers.Count; i++)
                    if (composers[i] != null && composers[i].ComposerId == composer.ComposerId)
                    { error = $"编排器 `{composer.ComposerId}` 已注册。"; return false; }
                composers.Add(composer);
            }
            return true;
        }

        public static bool Unregister(string? composerId)
        {
            if (string.IsNullOrWhiteSpace(composerId) || composerId == StagedFlightProgramComposer.Id) return false;
            lock (sync) return composers.RemoveAll(c => c != null && c.ComposerId == composerId) > 0;
        }

        /// <summary>清空子模组编排器（保留框架默认）；测试清理用。</summary>
        public static void Clear()
        {
            lock (sync)
            {
                composers.Clear();
                composers.Add(new StagedFlightProgramComposer());
            }
        }

        /// <summary>按优先级尝试全部编排器，直到一个成功产出非空程序。</summary>
        public static bool TryCompose(FlightProgramCompositionContext? context, out FlightProgram program, out string reason)
        {
            program = new FlightProgram();
            reason = "";
            if (context == null) { reason = "缺少默认程序编排上下文。"; return false; }
            var failures = new List<string>();
            IReadOnlyList<IFlightProgramComposer> ordered = Composers;
            for (int i = 0; i < ordered.Count; i++)
            {
                IFlightProgramComposer composer = ordered[i];
                if (composer == null) continue;
                var candidate = new FlightProgram();
                try
                {
                    if (composer.TryCompose(context, candidate, out string why) && candidate.actions.Count > 0)
                    {
                        FlightProgramRules.NormalizeActionIds(candidate);
                        program = candidate;
                        reason = why ?? "";
                        return true;
                    }
                    if (!string.IsNullOrWhiteSpace(why)) failures.Add($"{composer.ComposerId}：{why}");
                }
                catch (Exception e)
                {
                    failures.Add($"{composer.ComposerId} 异常：{e.Message}");
                }
            }
            reason = "没有可用的默认程序编排器" + (failures.Count > 0 ? "（" + string.Join("；", failures) + "）。" : "。");
            return false;
        }
    }

    /// <summary>
    /// 框架默认编排：点火 → 按 stageId 降序逐级油尽分离 → 入轨后按载荷条目逐个部署载荷。
    /// 只使用分级构成（FlightStagePlan）、载荷条目与燃料阈值；不含全局玩法限制，
    /// 子模组可注册更高优先级 IFlightProgramComposer 或直接覆盖动作/触发条件。
    /// </summary>
    public sealed class StagedFlightProgramComposer : IFlightProgramComposer
    {
        public const string Id = "framework.staged-default";
        public string ComposerId => Id;
        public int Priority => 0;

        public bool TryCompose(FlightProgramCompositionContext context, FlightProgram program, out string reason)
        {
            reason = "";
            if (context == null || program == null) { reason = "参数为空。"; return false; }
            FlightProgramCompositionOptions options = context.options ?? new FlightProgramCompositionOptions();
            FlightStagePlan plan = context.stagePlan ?? FlightStagePlanRules.FromDesign(context.design) ?? new FlightStagePlan();
            int maxStageId = Math.Max(0, Math.Max(context.maxStageId, plan.maxStageId));
            int minStageId = 0;
            var stageIds = new List<int>();
            if (plan.stages != null)
            {
                foreach (FlightStageEntry entry in plan.stages)
                {
                    if (entry == null || entry.stageId <= 0) continue;
                    if (!stageIds.Contains(entry.stageId)) stageIds.Add(entry.stageId);
                }
                if (plan.stages.Count > 0)
                {
                    minStageId = int.MaxValue;
                    foreach (FlightStageEntry entry in plan.stages)
                        if (entry != null && entry.stageId < minStageId) minStageId = entry.stageId;
                    if (minStageId == int.MaxValue) minStageId = 0;
                }
            }
            stageIds.Sort((a, b) => b.CompareTo(a));
            if (context.maxStageId >= 0 && stageIds.Count == 0 && maxStageId > 0)
            {
                for (int s = maxStageId; s >= 1; s--) stageIds.Add(s);
            }
            int n = 1;
            if (options.includeIgnition)
            {
                var ignition = new FlightProgramAction
                {
                    id = "act-" + n++, actionId = FlightProgramActionIds.Ignition, label = "点火",
                    triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.TimeAtLeast(0.0) }
                };
                program.actions.Add(ignition);
            }
            if (options.includeStageSeparation && stageIds.Count > 0)
            {
                foreach (int stageId in stageIds)
                {
                    var triggers = new List<FlightTriggerCondition>
                    {
                        FlightTriggerCondition.StageAtMost(stageId),
                        FlightTriggerCondition.FuelAtMost(options.stageFuelFractionThreshold)
                    };
                    program.actions.Add(new FlightProgramAction
                    {
                        id = "act-" + n++, actionId = FlightProgramActionIds.StageSeparation,
                        label = $"分离 {stageId} 级", stageId = stageId, triggers = triggers
                    });
                }
            }
            if (options.includePayloadDeployment && context.hasPayload)
            {
                List<FlightPayloadSpec> payloads = context.payloads ?? new List<FlightPayloadSpec>();
                if (payloads.Count == 0) payloads.Add(new FlightPayloadSpec());
                for (int i = 0; i < payloads.Count; i++)
                {
                    FlightPayloadSpec payload = payloads[i] ?? new FlightPayloadSpec();
                    var triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.OrbitReached() };
                    if (maxStageId > 0) triggers.Add(FlightTriggerCondition.StageAtMost(minStageId));
                    program.actions.Add(new FlightProgramAction
                    {
                        id = "act-" + n++, actionId = FlightProgramActionIds.PayloadDeploy,
                        label = string.IsNullOrEmpty(payload.description) ? "载荷部署" : "载荷部署：" + payload.description,
                        target = payload.payloadBayPartId > 0 ? payload.payloadBayPartId.ToString() : "",
                        outcomeKind = FlightOutcomeKind.PayloadDeployment, triggers = triggers
                    });
                }
            }
            if (program.actions.Count == 0)
            {
                reason = "默认编排未生成任何动作（未启用点火/分级/载荷，且没有可编排的定义）。";
                return false;
            }
            if (string.IsNullOrEmpty(program.programId)) program.programId = FlightProgramDefaults.DefaultProgramId;
            if (string.IsNullOrEmpty(program.name)) program.name = FlightProgramDefaults.DefaultProgramName;
            if (context.spec != null && string.IsNullOrEmpty(program.designId)) program.designId = context.spec.designId ?? "";
            reason = $"默认程序：点火 + {stageIds.Count} 个分级分离 + {(context.hasPayload ? (context.payloads?.Count ?? 1) : 0)} 个载荷部署（分级：{FlightStagePlanRules.Describe(plan)}）。";
            return true;
        }
    }

    /// <summary>默认程序/动作映射的便捷入口（运行时与纯测试共用）。</summary>
    public static class FlightProgramDefaults
    {
        public const string DefaultProgramId = "flight-program";
        public const string DefaultProgramName = "默认飞行程序";

        /// <summary>用默认编排器为任务编排程序（spec.stagePlan 为空时从 design 导出并回填到 spec.stagePlan）。</summary>
        public static FlightProgram Compose(LaunchMissionSpec? spec, CraftDesign? design, CraftCapabilities craftCapabilities,
            out string reason, FlightProgramCompositionOptions? options = null)
        {
            var context = new FlightProgramCompositionContext
            {
                spec = spec, design = design, craftCapabilities = craftCapabilities, options = options ?? new FlightProgramCompositionOptions()
            };
            if (design != null)
            {
                if (spec != null && (spec.stagePlan == null || spec.stagePlan.IsEmpty))
                    spec.stagePlan = FlightStagePlanRules.FromDesign(design);
                context.stagePlan = spec?.stagePlan ?? FlightStagePlanRules.FromDesign(design);
            }
            else context.stagePlan = spec?.stagePlan;
            if (spec?.payloads != null)
            {
                context.hasPayload = spec.payloads.Count > 0;
                context.payloads = new List<FlightPayloadSpec>(spec.payloads);
            }
            if (!FlightProgramComposerRegistry.TryCompose(context, out FlightProgram program, out reason)) return new FlightProgram();
            return program;
        }

        public static FlightProgram Compose(FlightProgramCompositionContext context, out string reason)
        {
            if (!FlightProgramComposerRegistry.TryCompose(context, out FlightProgram program, out reason)) return new FlightProgram();
            return program;
        }

        /// <summary>动作 id → 分项结果的默认映射（动作上显式 outcomeKind 优先）。</summary>
        public static FlightOutcomeKind OutcomeOfAction(string? actionId) => actionId switch
        {
            FlightProgramActionIds.PayloadDeploy => FlightOutcomeKind.PayloadDeployment,
            FlightProgramActionIds.Recovery => FlightOutcomeKind.Recovery,
            FlightProgramActionIds.EquipmentOperation => FlightOutcomeKind.EquipmentOperation,
            FlightProgramActionIds.Rendezvous => FlightOutcomeKind.Rendezvous,
            FlightProgramActionIds.Docking => FlightOutcomeKind.Docking,
            _ => FlightOutcomeKind.None
        };
    }

    // ──────────────────────────────────────────────────────────────────────
    //  计划/可行性查询（与执行分开；不可行时给出可理解原因与改进方向）
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>可行性查询的输入快照（运行时从 CraftRegistry/CraftCapabilityService/设计/站点填充；纯测试直接构造）。</summary>
    public sealed class FlightPlanInput
    {
        public LaunchMissionSpec? spec;
        /// <summary>执行航天器快照（复用 MissionCraftRules：必须真实存在且为成品/就绪状态）。</summary>
        public MissionCraftSnapshot craft = new();
        /// <summary>待检查程序；为空时取 spec.program。</summary>
        public FlightProgram? program;
        public CraftDesign? design;
        public FlightStagePlan? stagePlan;
        public bool targetValid = true;
        public string targetReason = "";
        public bool launchGuidanceAvailable = true;
        public string launchGuidanceReason = "";
        public bool propulsionAvailable = true;
        public string propulsionReason = "";
        public bool payloadBayAvailable = true;
        public string payloadBayReason = "";
        public double availableDeltaV = double.NaN;
        public double requiredDeltaV = double.NaN;
        public double thrustWeightRatio = double.NaN;
        public List<string> notes = new();
    }

    /// <summary>可行性结果：feasible + 逐条原因 + 改进方向 + 提示。</summary>
    public sealed class FlightProgramFeasibility
    {
        public bool feasible;
        public List<string> blockers = new();
        public List<string> suggestions = new();
        public List<string> warnings = new();
        public string summary = "";

        public void AddBlocker(string message, string suggestion = "")
        {
            string m = string.IsNullOrWhiteSpace(message) ? "不可行（未给出原因）。" : message.Trim();
            if (!blockers.Contains(m)) blockers.Add(m);
            if (!string.IsNullOrWhiteSpace(suggestion) && !suggestions.Contains(suggestion)) suggestions.Add(suggestion.Trim());
        }

        public void AddWarning(string message)
        {
            if (!string.IsNullOrWhiteSpace(message) && !warnings.Contains(message.Trim())) warnings.Add(message.Trim());
        }

        public void Finish()
        {
            feasible = blockers.Count == 0;
            summary = feasible
                ? "可行：执行航天器与飞行程序检查通过" + (warnings.Count > 0 ? $"（{warnings.Count} 条提示）" : "") + "。"
                : "不可行：" + string.Join("；", blockers);
        }
    }

    /// <summary>可行性规划器（纯核）：检查成品航天器、目标、程序/动作/条件注册、制导/推进/TWR/ΔV 等，给出改进方向。</summary>
    public static class FlightProgramPlanner
    {
        public static FlightProgramFeasibility Evaluate(FlightPlanInput? input)
        {
            var f = new FlightProgramFeasibility();
            if (input == null)
            {
                f.AddBlocker("缺少规划输入。", "重新构造任务规格并查询可行性。");
                f.Finish();
                return f;
            }
            LaunchMissionSpec? spec = input.spec;
            // 1) 执行航天器：必须存在且为成品/就绪状态（沿用 MissionCraftRules，与任务创建规则一致）。
            MissionCheckResult bind = MissionCraftRules.CheckBindable(input.craft);
            if (!bind.available)
            {
                f.AddBlocker(bind.reason, "先制造/总装并绑定一艘成品航天器；设计图与飞行程序可提前保存。");
            }
            CraftCapabilities required = spec?.requiredCapabilities ?? CraftCapabilities.None;
            if (required != CraftCapabilities.None && input.craft != null)
            {
                CraftCapabilities missing = CraftCapabilityRules.Missing(input.craft.capabilities, required);
                if (missing != CraftCapabilities.None)
                    f.AddBlocker("执行航天器缺少任务声明所需能力：" + CraftCapabilityRules.Describe(missing) + "。",
                        "安装提供该能力的设备/部件，或由子模组通过 CraftCapabilityService 授予能力后再下达任务。");
            }
            // 2) 目标基本合法性（更细的站点/天体存在性由运行时传入 targetValid/targetReason）。
            if (spec?.target != null)
            {
                LaunchMissionTarget t = spec.target;
                if (t.kind == FlightMissionTargetKind.Orbit)
                {
                    if (t.bodyId < 0) f.AddBlocker("目标轨道未指定中心天体。", "在任务目标里选择中心天体与目标高度。");
                    if (t.radiusMeters <= 0.0 && t.altitudeMeters <= 0.0) f.AddBlocker("目标轨道高度/半径必须大于 0。", "提高目标轨道高度或直接给出目标半径。");
                }
                else if (t.kind == FlightMissionTargetKind.Spacecraft)
                {
                    if (t.targetCraftId < 0) f.AddBlocker("目标航天器未指定。", "选择一艘真实存在的目标航天器，或改为目标轨道。");
                    if (spec.craftId >= 0 && t.targetCraftId == spec.craftId) f.AddBlocker("目标航天器不能是执行航天器自身。", "改选另一艘目标航天器。");
                }
                else if (t.kind == FlightMissionTargetKind.Point)
                {
                    if (t.bodyId < 0) f.AddBlocker("目标点未指定中心天体。", "选择目标点所在天体。");
                    if (t.latitudeDegrees < -90.0 || t.latitudeDegrees > 90.0) f.AddBlocker($"目标点纬度 {t.latitudeDegrees:F1}° 超出 [-90, 90]。", "修正目标点纬度。");
                    if (t.longitudeDegrees < -180.0 || t.longitudeDegrees > 180.0) f.AddBlocker($"目标点经度 {t.longitudeDegrees:F1}° 超出 [-180, 180]。", "修正目标点经度。");
                }
            }
            if (!input.targetValid)
                f.AddBlocker(string.IsNullOrWhiteSpace(input.targetReason) ? "任务目标无效或目标不存在。" : input.targetReason,
                    "检查目标天体/目标航天器是否仍在当前星系且可解析，然后重新规划。");
            // 3) 飞行程序校验（动作/条件注册、实例 id、分级自洽）。
            FlightProgram? program = input.program ?? spec?.program;
            if (program == null || program.actions == null || program.actions.Count == 0)
            {
                f.AddBlocker("飞行程序为空。", "先调用默认程序自动编排（flight program compose）或手动添加动作。");
            }
            else
            {
                FlightStagePlan? plan = input.stagePlan ?? spec?.stagePlan;
                if (plan != null && !plan.IsEmpty)
                    foreach (string error in FlightStagePlanRules.Validate(plan))
                        f.AddBlocker("分级构成无效：" + error, "修正设计/分级构成并重新导出（stageId/blockId 与 Part 成员需一致）。");
                FlightProgramValidation validation = FlightProgramRules.Validate(program, stagePlan: plan);
                foreach (string b in validation.blockers)
                    f.AddBlocker(b, "修正飞行程序动作/触发条件；缺失的动作或条件需由子模组注册（IFlightProgramAction / IFlightTriggerCondition）。");
                foreach (string w in validation.warnings) f.AddWarning(w);
                // 声明式能力要求（动作级）。
                if (input.craft != null)
                {
                    foreach (FlightProgramAction action in program.actions)
                    {
                        if (action == null || !action.enabled || action.requiredCapabilities == CraftCapabilities.None) continue;
                        CraftCapabilities missing = CraftCapabilityRules.Missing(input.craft.capabilities, action.requiredCapabilities);
                        if (missing != CraftCapabilities.None)
                            f.AddBlocker($"动作 `{(string.IsNullOrEmpty(action.label) ? action.actionId : action.label)}` 声明的所需能力缺失：{CraftCapabilityRules.Describe(missing)}。",
                                "为执行航天器安装对应设备或由子模组授予该能力；也可调整程序去掉该动作。");
                    }
                }
                // 载荷部署声明自洽。
                bool usesPayload = false;
                foreach (FlightProgramAction action in program.actions)
                    if (action != null && action.enabled && action.actionId == FlightProgramActionIds.PayloadDeploy) usesPayload = true;
                if (usesPayload && !input.payloadBayAvailable)
                    f.AddBlocker(string.IsNullOrWhiteSpace(input.payloadBayReason) ? "程序包含载荷部署，但未找到载荷舱或载荷设计。" : input.payloadBayReason,
                        "在航天器上安装并绑定载荷舱/载荷设计，或在飞行程序中移除载荷部署动作。");
            }
            // 4) 发射/爬升制导、推进、推重比与 ΔV（运行时提供数值；缺失则只按现场状态判断）。
            if (!input.launchGuidanceAvailable)
                f.AddBlocker(string.IsNullOrWhiteSpace(input.launchGuidanceReason) ? "发射/爬升制导不可用。" : "发射/爬升制导不可用：" + input.launchGuidanceReason,
                    "选择可解析发射站点且有爬升制导（RocketLaunchController）的地图/天体；或由子模组接入自己的发射流程。");
            if (!input.propulsionAvailable)
                f.AddBlocker(string.IsNullOrWhiteSpace(input.propulsionReason) ? "执行航天器没有可用推进或工质。" : input.propulsionReason,
                    "安装推进器/工质罐并加注工质，或更换为具备推进的执行航天器。");
            if (double.IsFinite(input.thrustWeightRatio) && input.thrustWeightRatio <= 1.0)
                f.AddBlocker($"推重比 {input.thrustWeightRatio:F2} ≤ 1，无法离地。", "增加推力、减少结构质量/加注量，或换用更大推力发动机。");
            if (double.IsFinite(input.availableDeltaV) && double.IsFinite(input.requiredDeltaV) && input.requiredDeltaV > 0.0
                && input.availableDeltaV + 1e-6 < input.requiredDeltaV)
                f.AddBlocker($"ΔV 不足：可用 {input.availableDeltaV:F0} m/s，需求 {input.requiredDeltaV:F0} m/s。",
                    "加注更多工质、减轻载荷、改用更高比冲/更大推力的推进，或降低目标轨道。");
            foreach (string note in input.notes ?? new List<string>()) f.AddWarning(note);
            f.Finish();
            return f;
        }
    }

    // ──────────────────────────────────────────────────────────────────────
    //  执行状态机（纯核：自动推进 / 手动接管 / 交还 / 完成 / 失败 / 分离体子程序）
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>一次 Tick 的输入：物理 tick、任务规格、真实飞行上下文快照与失败标志。</summary>
    public sealed class FlightProgramTickInput
    {
        public double physicsTick;
        public LaunchMissionSpec? mission;
        public FlightProgramContext main = new();
        /// <summary>分离体编队 id → 该编队的真实上下文快照。</summary>
        public Dictionary<int, FlightProgramContext> bodyContexts = new();
        public bool mainGroupLost;
        public string mainGroupLostReason = "";
        public bool orbitFailed;
        public string orbitFailedReason = "";
    }

    /// <summary>一次动作执行产生的事件（供日志/状态显示）。</summary>
    public sealed class FlightActionEvent
    {
        public string owner = "main";
        public string actionId = "";
        public string typeId = "";
        public bool success;
        public bool skipped;
        public string code = "";
        public string message = "";
    }

    /// <summary>Tick 输出：本次动作事件、新分离体、入轨是否记录、状态变化与当前说明。</summary>
    public sealed class FlightProgramTickResult
    {
        public List<FlightActionEvent> events = new();
        public List<int> newBodyIds = new();
        public bool orbitRecorded;
        public bool controlStateChanged;
        public string statusMessage = "";
        public string waitingReason = "";
    }

    /// <summary>
    /// 飞行程序任务实例状态机（纯核，可序列化；运行时 LaunchMissionService 持久化）。
    /// · 任务时钟直接用物理 tick 差（missionTimeSeconds = 当前 tick − 启动 tick），不另开模拟时钟。
    /// · 动作状态按实例 id 保存，手动接管/交还/改序都不会把已完成动作或任务时间清零。
    /// · 分项结果分开记录；一级回收失败只写 Recovery，不覆盖 ActualOrbit / PayloadDeployment 等。
    /// · 分级后为每个分离体按实际能力选择 ISeparatedBodyProgram；默认无操作，不要求玩家逐级编程。
    /// </summary>
    public sealed partial class FlightProgramRunner
    {
        public const int MaxEventLog = 128;

        public FlightMissionControlState controlState = FlightMissionControlState.Autopilot;
        public bool started;
        public double startedPhysicsTick = -1;
        public double lastPhysicsTick = -1;
        public double missionTimeSeconds;
        public int mainGroupId = -1;
        public List<FlightActionStateRecord> actionStates = new();
        public List<FlightSeparatedBodyState> bodies = new();
        public FlightMissionResults results = new();
        public int takeOverCount;
        public int returnCount;
        public int stageSeparationCount;
        public string lastStatus = "";
        public List<string> eventLog = new();

        public bool IsTerminal => controlState == FlightMissionControlState.Completed
            || controlState == FlightMissionControlState.Failed || controlState == FlightMissionControlState.Cancelled;
        public bool IsRunning => started && !IsTerminal;
        public bool IsManual => controlState == FlightMissionControlState.Manual;

        /// <summary>启动任务（初始化计时基准与全部状态；可重复调用会重置本次任务实例的运行态）。</summary>
        public void Start(int mainGroupId, double physicsTick)
        {
            started = true;
            this.mainGroupId = mainGroupId;
            startedPhysicsTick = physicsTick;
            lastPhysicsTick = physicsTick;
            missionTimeSeconds = 0.0;
            controlState = FlightMissionControlState.Autopilot;
            actionStates = new List<FlightActionStateRecord>();
            bodies = new List<FlightSeparatedBodyState>();
            results = new FlightMissionResults();
            takeOverCount = 0;
            returnCount = 0;
            stageSeparationCount = 0;
            eventLog = new List<string>();
            lastStatus = "自动程序已启动。";
            AddEvent($"任务启动：主体编队 G{mainGroupId}，物理 tick={physicsTick:F1}。");
        }

        public void AddEvent(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            eventLog ??= new List<string>();
            eventLog.Add($"[t={missionTimeSeconds:F1}s] {message}");
            while (eventLog.Count > MaxEventLog) eventLog.RemoveAt(0);
        }

        /// <summary>手动接管（可在任意运行时刻）：主机自动程序暂停，保留全部进度与任务时间。</summary>
        public bool TakeOver(out string reason)
        {
            if (IsTerminal)
            {
                reason = "任务已结束（" + FlightOutcomeRules.Describe(controlState) + "），不能再接管。";
                return false;
            }
            if (!started) { reason = "任务尚未启动，不能接管。"; return false; }
            if (controlState == FlightMissionControlState.Manual)
            {
                reason = "已处于手动接管状态。";
                return true;
            }
            controlState = FlightMissionControlState.Manual;
            takeOverCount++;
            reason = "已手动接管：主机自动程序暂停；分离体子程序仍按各自实际能力独立运行。";
            AddEvent(reason);
            lastStatus = reason;
            return true;
        }

        /// <summary>交还控制权：下一次 Tick 按当前真实飞行状态继续，不重置到计划起点。</summary>
        public bool ReturnControl(out string reason)
        {
            if (IsTerminal)
            {
                reason = "任务已结束（" + FlightOutcomeRules.Describe(controlState) + "），无需交还。";
                return false;
            }
            if (!started) { reason = "任务尚未启动，不能交还。"; return false; }
            if (controlState != FlightMissionControlState.Manual)
            {
                reason = "当前未处于手动接管状态（" + FlightOutcomeRules.Describe(controlState) + "）。";
                return false;
            }
            controlState = FlightMissionControlState.Returned;
            returnCount++;
            reason = "已交还控制权：按真实当前状态继续自动推进（不重置动作进度与任务时间）。";
            AddEvent(reason);
            lastStatus = reason;
            return true;
        }

        /// <summary>取消任务（保留已记录的分项结果；不再自动推进）。</summary>
        public void Cancel(string reason)
        {
            if (IsTerminal) return;
            controlState = FlightMissionControlState.Cancelled;
            lastStatus = "任务已取消：" + (string.IsNullOrWhiteSpace(reason) ? "未给出原因。" : reason);
            AddEvent(lastStatus);
        }

        public FlightSeparatedBodyState? FindBody(int bodyId)
        {
            if (bodies == null) return null;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i] != null && bodies[i].bodyId == bodyId) return bodies[i];
            return null;
        }

        public FlightActionStateRecord? FindState(string actionId)
        {
            if (actionStates == null || string.IsNullOrEmpty(actionId)) return null;
            for (int i = 0; i < actionStates.Count; i++)
                if (actionStates[i] != null && actionStates[i].actionId == actionId) return actionStates[i];
            return null;
        }

        /// <summary>按动作实例 id 取主机动作状态（未触发过 = Pending）。</summary>
        public FlightActionState StateOf(string actionInstanceId)
            => FindState(actionInstanceId)?.state ?? FlightActionState.Pending;

        /// <summary>按分离体编队 id + 动作实例 id 取子程序动作状态。</summary>
        public FlightActionState StateOfBody(int bodyId, string actionInstanceId)
        {
            FlightSeparatedBodyState? body = FindBody(bodyId);
            if (body?.actionStates == null) return FlightActionState.Pending;
            for (int i = 0; i < body.actionStates.Count; i++)
                if (body.actionStates[i] != null && body.actionStates[i].actionId == actionInstanceId) return body.actionStates[i].state;
            return FlightActionState.Pending;
        }

        /// <summary>推进一物理步：记录实际入轨里程碑、执行满足触发条件的动作、推进分离体子程序并判定完成/失败。</summary>
        public FlightProgramTickResult Tick(FlightProgram? program, FlightProgramTickInput? input)
        {
            var output = new FlightProgramTickResult();
            if (input == null)
            {
                output.statusMessage = "缺少飞行上下文。";
                return output;
            }
            input.main ??= new FlightProgramContext();
            if (!started)
            {
                started = true;
                startedPhysicsTick = input.physicsTick;
                lastPhysicsTick = input.physicsTick;
                missionTimeSeconds = 0.0;
                if (mainGroupId < 0) mainGroupId = input.main.groupId;
                AddEvent($"任务开始推进：主体编队 G{mainGroupId} 物理 tick={input.physicsTick:F1}。");
            }
            lastPhysicsTick = input.physicsTick;
            missionTimeSeconds = startedPhysicsTick < 0 ? 0.0 : Math.Max(0.0, input.physicsTick - startedPhysicsTick);
            input.main.missionTimeSeconds = missionTimeSeconds;
            if (mainGroupId >= 0 && input.main.groupId < 0) input.main.groupId = mainGroupId;
            if (program == null)
            {
                lastStatus = "无飞行程序：不推进任何动作。";
                output.statusMessage = lastStatus;
                return output;
            }
            if (IsTerminal)
            {
                output.statusMessage = lastStatus;
                return output;
            }

            // ── 1) 里程碑：实际入轨 / 入轨失败 / 主体丢失（分项独立记录）──
            if (input.main.hasOrbit && !results.HasTerminal(FlightOutcomeKind.ActualOrbit))
            {
                results.Record(FlightOutcomeKind.ActualOrbit, FlightOutcomeStatus.Succeeded,
                    "已实际入轨（圆轨解析档已建立）。", missionTimeSeconds, input.physicsTick, mainGroupId,
                    $"物理 tick={input.physicsTick:F1}；{DescribeOrbit(input.main)}", "main");
                output.orbitRecorded = true;
                AddEvent("分项记录：实际入轨=成功（" + DescribeOrbit(input.main) + "）");
            }
            if (input.orbitFailed && !results.HasTerminal(FlightOutcomeKind.ActualOrbit))
            {
                string reason = string.IsNullOrWhiteSpace(input.orbitFailedReason) ? "入轨失败（未给出原因）。" : input.orbitFailedReason;
                results.Record(FlightOutcomeKind.ActualOrbit, FlightOutcomeStatus.Failed, reason, missionTimeSeconds,
                    input.physicsTick, mainGroupId, $"物理 tick={input.physicsTick:F1}", "main");
                output.orbitRecorded = true;
                AddEvent("分项记录：实际入轨=失败（" + reason + "）");
            }
            if (input.mainGroupLost)
            {
                string reason = string.IsNullOrWhiteSpace(input.mainGroupLostReason) ? "任务主体编队已不存在。" : input.mainGroupLostReason;
                if (!results.HasTerminal(FlightOutcomeKind.ActualOrbit))
                    results.Record(FlightOutcomeKind.ActualOrbit, FlightOutcomeStatus.Failed, "任务主体丢失，未实际入轨：" + reason,
                        missionTimeSeconds, input.physicsTick, mainGroupId, $"物理 tick={input.physicsTick:F1}", "main");
                SkipPending(program, actionStates, "任务主体丢失，未执行");
                controlState = FlightMissionControlState.Failed;
                output.controlStateChanged = true;
                lastStatus = "任务失败：" + reason;
                output.statusMessage = lastStatus;
                AddEvent(lastStatus);
                return output;
            }
            if (input.orbitFailed)
                SkipPending(program, actionStates, "入轨失败，未执行");

            // 本步新产生的分离体不参与本步子程序推进（其上下文从下一物理步开始读取，避免误判“编队不存在”）。
            int bodiesToTick = bodies.Count;

            // ── 2) 主机程序（Manual 时暂停；Returned 时本步恢复并且不重置任何进度）──
            bool autoMain = controlState == FlightMissionControlState.Autopilot || controlState == FlightMissionControlState.Returned;
            if (controlState == FlightMissionControlState.Returned)
            {
                controlState = FlightMissionControlState.Autopilot;
                output.controlStateChanged = true;
            }
            if (autoMain) ExecuteProgram(program, actionStates, input.main, input, false, null, "main", output);

            // ── 3) 分离体独立子程序（主机手动接管时仍按自身实际能力独立运行）──
            for (int i = 0; i < bodiesToTick; i++)
            {
                FlightSeparatedBodyState? body = bodies[i];
                if (body == null || body.programFinished) continue;
                if (body.program == null || body.program.actions == null || body.program.actions.Count == 0)
                {
                    body.programFinished = true;
                    continue;
                }
                if (!input.bodyContexts.TryGetValue(body.bodyId, out FlightProgramContext? ctx) || ctx == null)
                    ctx = new FlightProgramContext { groupId = body.bodyId, groupExists = false, groupActive = false };
                ctx.groupId = body.bodyId;
                ctx.physicsTick = input.physicsTick;
                ctx.missionTimeSeconds = missionTimeSeconds;
                if (!ctx.groupExists)
                {
                    body.programFinished = true;
                    body.statusMessage = (string.IsNullOrEmpty(body.statusMessage) ? "" : body.statusMessage + " ") + "分离体编队已不存在，子程序结束。";
                    AddEvent($"分离体 G{body.bodyId} 编队已不存在：子程序结束。");
                    continue;
                }
                ExecuteProgram(body.program, body.actionStates, ctx, input, true, body, "body:" + body.bodyId, output);
                if (IsProgramFinished(body.program, body.actionStates)) FinishBodyProgram(body);
            }

            // ── 4) 完成 / 失败判定（只看分项与程序是否终态；各项结果互不覆盖）──
            bool mainDone = IsProgramFinished(program, actionStates);
            bool bodiesDone = true;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i] != null && !bodies[i].programFinished) { bodiesDone = false; break; }
            bool orbitRequired = IsOrbitRequired(program, input.mission);
            bool mainFailed = HasNonOptionalFailure(program, actionStates);
            FlightOutcomeStatus orbitStatus = results.StatusOf(FlightOutcomeKind.ActualOrbit);
            if (mainDone && mainFailed && orbitRequired && !results.HasTerminal(FlightOutcomeKind.ActualOrbit))
            {
                results.Record(FlightOutcomeKind.ActualOrbit, FlightOutcomeStatus.Failed,
                    "主程序因动作失败而无法继续，且未检测到实际入轨。", missionTimeSeconds, input.physicsTick,
                    mainGroupId, "", "main");
                orbitStatus = FlightOutcomeStatus.Failed;
                output.orbitRecorded = true;
            }
            bool orbitSettled = !orbitRequired || results.HasTerminal(FlightOutcomeKind.ActualOrbit);
            bool completedNow = false;
            if (mainDone && bodiesDone && orbitSettled)
            {
                bool failed = (orbitRequired && orbitStatus == FlightOutcomeStatus.Failed)
                    || (mainFailed && orbitStatus != FlightOutcomeStatus.Succeeded);
                controlState = failed ? FlightMissionControlState.Failed : FlightMissionControlState.Completed;
                output.controlStateChanged = true;
                completedNow = true;
                lastStatus = failed ? "任务结束：主要目标未达成（详见分项结果）。" : "任务完成（详见分项结果）。";
                AddEvent("任务状态 → " + FlightOutcomeRules.Describe(controlState) + "；" + results.Describe());
            }
            else if (!completedNow)
            {
                if (controlState == FlightMissionControlState.Manual)
                    lastStatus = "手动接管中：主机程序暂停，分离体子程序按实际能力独立运行。";
                else if (output.events.Count > 0 && output.events[output.events.Count - 1].owner == "main")
                    lastStatus = "自动程序推进：" + output.events[output.events.Count - 1].message;
                else if (!string.IsNullOrEmpty(output.waitingReason))
                    lastStatus = output.waitingReason;
            }
            output.statusMessage = lastStatus;
            return output;
        }

        // ── 内部：程序求值 ──

        private void ExecuteProgram(FlightProgram program, List<FlightActionStateRecord> states, FlightProgramContext context,
            FlightProgramTickInput input, bool isSeparatedBody, FlightSeparatedBodyState? body, string owner, FlightProgramTickResult output)
        {
            // 顺序语义：等待中的前置动作只让后面的顺序动作“等待”（保持 Pending，不误标跳过）；
            // 只有非可选前置动作失败时，后面的顺序动作才标记 Skipped（前置失败未执行）。
            bool waitingForEarlier = false;
            bool failedBefore = false;
            for (int i = 0; i < program.actions.Count; i++)
            {
                FlightProgramAction? action = program.actions[i];
                if (action == null) continue;
                string key = FlightProgramRules.ActionKey(action, i);
                FlightActionStateRecord rec = EnsureState(states, key, action);
                if (rec.state != FlightActionState.Pending)
                {
                    if (!action.parallel && rec.state == FlightActionState.Failed && !action.optional) failedBefore = true;
                    continue;
                }
                if (!action.enabled)
                {
                    rec.state = FlightActionState.Skipped;
                    rec.code = "disabled";
                    rec.message = "动作已禁用，不执行。";
                    rec.completedAtSeconds = missionTimeSeconds;
                    output.events.Add(MakeEvent(owner, action, rec));
                    continue; // 禁用动作不阻塞后续顺序动作
                }
                if (!action.parallel && failedBefore)
                {
                    rec.state = FlightActionState.Skipped;
                    rec.code = "previous-failed";
                    rec.message = "前置顺序动作失败，未执行。";
                    rec.completedAtSeconds = missionTimeSeconds;
                    output.events.Add(MakeEvent(owner, action, rec));
                    continue;
                }
                if (!action.parallel && waitingForEarlier) continue; // 前置顺序动作尚未触发/未完成：保持 Pending
                bool triggered = EvaluateTriggers(action, context, out string triggerReason);
                if (!triggered)
                {
                    if (string.IsNullOrEmpty(output.waitingReason))
                        output.waitingReason = $"等待动作「{(string.IsNullOrEmpty(action.label) ? action.actionId : action.label)}」触发：{triggerReason}";
                    if (!action.parallel) waitingForEarlier = true;
                    continue;
                }
                if (isSeparatedBody && action.requiredCapabilities != CraftCapabilities.None)
                {
                    CraftCapabilities have = body?.capabilities ?? CraftCapabilities.None;
                    CraftCapabilities missing = CraftCapabilityRules.Missing(have, action.requiredCapabilities);
                    if (missing != CraftCapabilities.None)
                    {
                        FlightActionExecutionResult denied = FlightActionExecutionResult.Fail("capability-missing",
                            $"分离体 G{body?.bodyId} 缺少动作所需能力：{CraftCapabilityRules.Describe(missing)}（实际：{CraftCapabilityRules.Describe(have)}）。");
                        ApplyActionOutcome(rec, action, input, isSeparatedBody, body, owner, denied, output);
                        if (!action.optional) failedBefore = true;
                        continue;
                    }
                }
                var execCtx = new FlightProgramExecutionContext
                {
                    mission = input.mission, program = program, action = action, flight = context,
                    physicsTick = input.physicsTick,
                    groupId = isSeparatedBody ? (body?.bodyId ?? -1) : (mainGroupId >= 0 ? mainGroupId : context.groupId),
                    stageId = context.currentStageId,
                    isSeparatedBody = isSeparatedBody,
                    bodyId = body?.bodyId ?? -1,
                    sourceGroupId = body?.sourceGroupId ?? -1,
                    bodyCapabilities = body?.capabilities ?? CraftCapabilities.None,
                    programId = program.programId ?? ""
                };
                FlightActionExecutionResult result;
                IFlightProgramAction? handler = FlightProgramActionRegistry.Find(action.actionId);
                if (handler == null)
                {
                    result = FlightActionExecutionResult.Fail("action-not-registered",
                        $"动作 `{action.actionId}` 未注册执行器；请由子模组注册 IFlightProgramAction。");
                }
                else
                {
                    try
                    {
                        result = handler.Execute(execCtx, action)
                            ?? FlightActionExecutionResult.Fail("null-result", "动作执行器返回空结果。");
                    }
                    catch (Exception e)
                    {
                        result = FlightActionExecutionResult.Fail("exception", $"动作 `{action.actionId}` 执行异常：{e.Message}");
                    }
                }
                ApplyActionOutcome(rec, action, input, isSeparatedBody, body, owner, result, output);
                if (isSeparatedBody && body != null) body.actionsExecuted++;
                if (rec.state == FlightActionState.Failed && !action.optional) failedBefore = true;
            }
        }

        private static bool EvaluateTriggers(FlightProgramAction action, FlightProgramContext context, out string reason)
        {
            reason = "";
            if (action.triggers == null || action.triggers.Count == 0) return true;
            if (action.matchAny)
            {
                var reasons = new List<string>();
                for (int i = 0; i < action.triggers.Count; i++)
                {
                    if (FlightTriggerEvaluator.Evaluate(action.triggers[i], context, out string r)) return true;
                    if (!string.IsNullOrEmpty(r)) reasons.Add(r);
                }
                reason = reasons.Count > 0 ? string.Join("；", reasons) : "任一条件未满足。";
                return false;
            }
            for (int i = 0; i < action.triggers.Count; i++)
            {
                if (!FlightTriggerEvaluator.Evaluate(action.triggers[i], context, out string r))
                {
                    reason = r;
                    return false;
                }
            }
            return true;
        }

        private static FlightActionStateRecord EnsureState(List<FlightActionStateRecord> states, string key, FlightProgramAction action)
        {
            states ??= new List<FlightActionStateRecord>();
            for (int i = 0; i < states.Count; i++)
            {
                if (states[i] == null || states[i].actionId != key) continue;
                if (string.IsNullOrEmpty(states[i].typeId)) states[i].typeId = action.actionId ?? "";
                return states[i];
            }
            var rec = new FlightActionStateRecord { actionId = key, typeId = action.actionId ?? "" };
            states.Add(rec);
            return rec;
        }

        private void ApplyActionOutcome(FlightActionStateRecord rec, FlightProgramAction action, FlightProgramTickInput input,
            bool isSeparatedBody, FlightSeparatedBodyState? body, string owner, FlightActionExecutionResult result, FlightProgramTickResult output)
        {
            rec.completedAtSeconds = missionTimeSeconds;
            rec.evidence = new List<string>(result.evidence ?? new List<string>());
            if (result.success)
            {
                rec.state = FlightActionState.Succeeded;
                rec.code = string.IsNullOrEmpty(result.code) ? "ok" : result.code;
                rec.message = result.message ?? "";
            }
            else if (result.skipped)
            {
                rec.state = FlightActionState.Skipped;
                rec.code = string.IsNullOrEmpty(result.code) ? "skipped" : result.code;
                rec.message = result.message ?? "";
            }
            else
            {
                rec.state = FlightActionState.Failed;
                rec.code = string.IsNullOrEmpty(result.code) ? "failed" : result.code;
                rec.message = result.message ?? "";
            }
            output.events.Add(MakeEvent(owner, action, rec));
            string verdict = rec.state == FlightActionState.Succeeded ? "成功" : rec.state == FlightActionState.Skipped ? "跳过" : "失败";
            AddEvent($"[{owner}] 动作 `{action.actionId}`（{(string.IsNullOrEmpty(action.label) ? action.id : action.label)}）{verdict}：{rec.message}");
            // 分项结果：动作声明/推断的分项，独立记录（不覆盖其他分项）。
            FlightOutcomeKind kind = action.outcomeKind != FlightOutcomeKind.None ? action.outcomeKind : FlightProgramDefaults.OutcomeOfAction(action.actionId);
            if (kind != FlightOutcomeKind.None)
            {
                FlightOutcomeStatus status = rec.state == FlightActionState.Succeeded ? FlightOutcomeStatus.Succeeded
                    : rec.state == FlightActionState.Skipped ? FlightOutcomeStatus.Skipped : FlightOutcomeStatus.Failed;
                var evidence = new List<string>();
                if (isSeparatedBody && body != null) evidence.Add($"分离体 G{body.bodyId}（级 {body.stageId}）");
                evidence.AddRange(rec.evidence);
                results.Record(kind, status, rec.message, missionTimeSeconds, input.physicsTick,
                    isSeparatedBody ? (body?.bodyId ?? -1) : mainGroupId, string.Join("；", evidence), owner);
            }
            // 任何动作执行器产出的分离体都登记（不仅限内建 stage-separation）；内建分级动作额外计入分级次数。
            if (result.separatedBodies != null && result.separatedBodies.Count > 0)
            {
                if (action.actionId == FlightProgramActionIds.StageSeparation) stageSeparationCount++;
                RegisterSeparatedBodies(result.separatedBodies, output);
            }
        }

        private static FlightActionEvent MakeEvent(string owner, FlightProgramAction action, FlightActionStateRecord rec) => new()
        {
            owner = owner, actionId = rec.actionId, typeId = action.actionId ?? "",
            success = rec.state == FlightActionState.Succeeded, skipped = rec.state == FlightActionState.Skipped,
            code = rec.code ?? "", message = rec.message ?? ""
        };

        private void RegisterSeparatedBodies(List<FlightSeparatedBody>? list, FlightProgramTickResult output)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                FlightSeparatedBody? sb = list[i];
                if (sb == null || sb.bodyId < 0) continue;
                if (FindBody(sb.bodyId) != null) continue;
                var state = new FlightSeparatedBodyState
                {
                    bodyId = sb.bodyId, sourceGroupId = mainGroupId, stageId = sb.stageId, label = sb.label ?? "",
                    capabilities = sb.capabilities, capabilityNote = sb.capabilityNote ?? "",
                    separatedAtSeconds = missionTimeSeconds, statusMessage = sb.capabilityNote ?? ""
                };
                SelectBodyProgram(state);
                bodies.Add(state);
                output.newBodyIds.Add(sb.bodyId);
                AddEvent($"分级分离体 G{sb.bodyId}（级 {sb.stageId}）：实际能力={CraftCapabilityRules.Describe(sb.capabilities)}；"
                    + $"子程序={state.programId}（{(state.noOpProgram ? "无操作" : state.programName)}）");
            }
        }

        private void SelectBodyProgram(FlightSeparatedBodyState state)
        {
            bool selected = SeparatedBodyProgramRegistry.TrySelect(state, out ISeparatedBodyProgram? program, out string reason);
            state.programSelected = selected;
            state.statusMessage = reason ?? "";
            if (program == null || program is NoOpSeparatedBodyProgram)
            {
                state.programId = NoOpSeparatedBodyProgram.Id;
                state.programName = "默认无操作";
                state.noOpProgram = true;
                state.programFinished = true;
                return;
            }
            state.programId = program.ProgramId;
            state.programName = program.DisplayName ?? program.ProgramId;
            state.noOpProgram = false;
            try
            {
                state.program = program.ComposeProgram(state);
            }
            catch (Exception e)
            {
                state.program = null;
                state.statusMessage = (state.statusMessage + " 子模组 ComposeProgram 异常：" + e.Message).Trim();
                state.programFinished = true;
                return;
            }
            if (state.program == null || state.program.actions == null || state.program.actions.Count == 0)
            {
                state.noOpProgram = true;
                state.programFinished = true;
                state.statusMessage = (state.statusMessage + " 子程序为空（无操作）。").Trim();
                return;
            }
            FlightProgramRules.NormalizeActionIds(state.program);
            if (string.IsNullOrEmpty(state.program.programId)) state.program.programId = state.programId;
        }

        private void FinishBodyProgram(FlightSeparatedBodyState body)
        {
            if (body.programFinished) return;
            body.programFinished = true;
            bool failed = body.program != null && HasNonOptionalFailure(body.program, body.actionStates);
            ISeparatedBodyProgram? sp = SeparatedBodyProgramRegistry.Find(body.programId);
            if (sp != null)
            {
                try
                {
                    sp.OnProgramFinished(body, new FlightSeparatedBodyOutcome
                    {
                        bodyId = body.bodyId, stageId = body.stageId, programId = body.programId,
                        success = !failed, message = failed ? "子程序含失败动作，详见分项结果。" : "子程序完成。"
                    });
                }
                catch (Exception e)
                {
                    AddEvent($"分离体 G{body.bodyId} 子程序结束回调异常：{e.Message}");
                }
            }
            AddEvent($"分离体 G{body.bodyId} 子程序 `{body.programId}` 结束（{(failed ? "含失败动作" : "完成")}）。");
        }

        private void SkipPending(FlightProgram program, List<FlightActionStateRecord> states, string message)
        {
            if (program?.actions == null) return;
            for (int i = 0; i < program.actions.Count; i++)
            {
                FlightProgramAction? action = program.actions[i];
                if (action == null || !action.enabled) continue;
                FlightActionStateRecord rec = EnsureState(states, FlightProgramRules.ActionKey(action, i), action);
                if (rec.state != FlightActionState.Pending) continue;
                rec.state = FlightActionState.Skipped;
                rec.code = "skipped";
                rec.message = message ?? "未执行";
                rec.completedAtSeconds = missionTimeSeconds;
            }
        }

        private static bool IsProgramFinished(FlightProgram? program, List<FlightActionStateRecord>? states)
        {
            if (program?.actions == null) return true;
            for (int i = 0; i < program.actions.Count; i++)
            {
                FlightProgramAction? action = program.actions[i];
                if (action == null || !action.enabled) continue;
                string key = FlightProgramRules.ActionKey(action, i);
                FlightActionStateRecord? rec = null;
                if (states != null)
                    for (int s = 0; s < states.Count; s++)
                        if (states[s] != null && states[s].actionId == key) { rec = states[s]; break; }
                if (rec == null || rec.state == FlightActionState.Pending) return false;
            }
            return true;
        }

        private static bool HasNonOptionalFailure(FlightProgram? program, List<FlightActionStateRecord>? states)
        {
            if (program?.actions == null || states == null) return false;
            for (int i = 0; i < program.actions.Count; i++)
            {
                FlightProgramAction? action = program.actions[i];
                if (action == null || !action.enabled || action.optional) continue;
                string key = FlightProgramRules.ActionKey(action, i);
                for (int s = 0; s < states.Count; s++)
                    if (states[s] != null && states[s].actionId == key && states[s].state == FlightActionState.Failed) return true;
            }
            return false;
        }

        private static bool IsOrbitRequired(FlightProgram? program, LaunchMissionSpec? mission)
        {
            if (mission?.target?.kind == FlightMissionTargetKind.Orbit) return true;
            if (program?.actions != null)
            {
                for (int i = 0; i < program.actions.Count; i++)
                {
                    FlightProgramAction? a = program.actions[i];
                    if (a == null || !a.enabled || a.triggers == null) continue;
                    for (int t = 0; t < a.triggers.Count; t++)
                        if (a.triggers[t] != null && a.triggers[t].conditionId == FlightTriggerConditionIds.Orbit) return true;
                }
            }
            return false;
        }

        private static string DescribeOrbit(FlightProgramContext ctx)
        {
            var parts = new List<string>();
            if (!double.IsNaN(ctx.radiusMeters)) parts.Add($"r={ctx.radiusMeters / 1000.0:F1}km");
            if (!double.IsNaN(ctx.altitudeMeters)) parts.Add($"h={ctx.altitudeMeters / 1000.0:F1}km");
            if (!double.IsNaN(ctx.speedMetersPerSecond)) parts.Add($"v={ctx.speedMetersPerSecond:F1}m/s");
            if (!double.IsNaN(ctx.fuelFraction)) parts.Add($"油比={ctx.fuelFraction:F3}");
            return parts.Count > 0 ? string.Join("，", parts) : "无轨道读数";
        }
    }
}
