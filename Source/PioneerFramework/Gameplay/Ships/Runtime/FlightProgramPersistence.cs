using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    // ══════════════════════════════════════════════════════════════════════
    //  飞行程序/发射任务数据的 RimWorld Scribe 适配层（阶段二 §3/§4「可提前保存」）。
    //  纯核文件（Core/FlightProgramCore.cs）不引用 Verse；这里用 partial 补 ExposeData，
    //  主工程通配编译本文件，Pure.Tests 不链接它。
    // ══════════════════════════════════════════════════════════════════════

    public sealed partial class FlightPayloadSpec : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref payloadId, "payloadId", "");
            Scribe_Values.Look(ref defName, "defName", "");
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref description, "description", "");
            Scribe_Values.Look(ref payloadBayPartId, "payloadBayPartId", -1);
            Scribe_Values.Look(ref quantity, "quantity", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                payloadId ??= ""; defName ??= ""; designId ??= ""; description ??= "";
            }
        }
    }

    public sealed partial class LaunchMissionTarget : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref kind, "kind", FlightMissionTargetKind.Orbit);
            Scribe_Values.Look(ref bodyId, "bodyId", -1);
            Scribe_Values.Look(ref altitudeMeters, "altitudeMeters", 200000.0);
            Scribe_Values.Look(ref radiusMeters, "radiusMeters", 0.0);
            Scribe_Values.Look(ref inclinationDegrees, "inclinationDegrees", 0.0);
            Scribe_Values.Look(ref targetCraftId, "targetCraftId", -1);
            Scribe_Values.Look(ref targetGroupId, "targetGroupId", -1);
            Scribe_Values.Look(ref latitudeDegrees, "latitudeDegrees", 0.0);
            Scribe_Values.Look(ref longitudeDegrees, "longitudeDegrees", 0.0);
            Scribe_Values.Look(ref pointAltitudeMeters, "pointAltitudeMeters", 0.0);
            Scribe_Values.Look(ref description, "description", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) description ??= "";
        }
    }

    public sealed partial class FlightTriggerCondition : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref conditionId, "conditionId", FlightTriggerConditionIds.Time);
            Scribe_Values.Look(ref value, "value", 0.0);
            Scribe_Values.Look(ref stageId, "stageId", -1);
            Scribe_Values.Look(ref compare, "compare", FlightComparison.GreaterOrEqual);
            Scribe_Values.Look(ref detail, "detail", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { conditionId ??= ""; detail ??= ""; }
        }
    }

    public sealed partial class FlightProgramAction : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id", "");
            Scribe_Values.Look(ref actionId, "actionId", "");
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Values.Look(ref stageId, "stageId", -1);
            Scribe_Values.Look(ref target, "target", "");
            Scribe_Values.Look(ref parameters, "parameters", "");
            Scribe_Values.Look(ref enabled, "enabled", true);
            Scribe_Values.Look(ref optional, "optional", false);
            Scribe_Values.Look(ref parallel, "parallel", false);
            Scribe_Values.Look(ref matchAny, "matchAny", false);
            Scribe_Values.Look(ref outcomeKind, "outcomeKind", FlightOutcomeKind.None);
            Scribe_Values.Look(ref requiredCapabilities, "requiredCapabilities", CraftCapabilities.None);
            Scribe_Collections.Look(ref triggers, "triggers", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                id ??= ""; actionId ??= ""; label ??= ""; target ??= ""; parameters ??= "";
                triggers ??= new List<FlightTriggerCondition>();
                triggers.RemoveAll(t => t == null);
            }
        }
    }

    public sealed partial class FlightProgram : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref programId, "programId", "");
            Scribe_Values.Look(ref name, "name", "");
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref notes, "notes", "");
            Scribe_Values.Look(ref revision, "revision", 0);
            Scribe_Collections.Look(ref actions, "actions", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                programId ??= ""; name ??= ""; designId ??= ""; notes ??= "";
                actions ??= new List<FlightProgramAction>();
                actions.RemoveAll(a => a == null);
            }
        }
    }

    public sealed partial class FlightStageBlock : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref blockId, "blockId", -1);
            Scribe_Collections.Look(ref partIds, "partIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) partIds ??= new List<string>();
        }
    }

    public sealed partial class FlightStageEntry : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref stageId, "stageId", 0);
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Collections.Look(ref partIds, "partIds", LookMode.Value);
            Scribe_Collections.Look(ref blocks, "blocks", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                label ??= "";
                partIds ??= new List<string>();
                blocks ??= new List<FlightStageBlock>();
                blocks.RemoveAll(b => b == null);
            }
        }
    }

    public sealed partial class FlightStagePlan : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref designName, "designName", "");
            Scribe_Values.Look(ref designRevision, "designRevision", 0);
            Scribe_Values.Look(ref maxStageId, "maxStageId", 0);
            Scribe_Collections.Look(ref stages, "stages", LookMode.Deep);
            Scribe_Collections.Look(ref notes, "notes", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                designId ??= ""; designName ??= ""; notes ??= new List<string>();
                stages ??= new List<FlightStageEntry>();
                stages.RemoveAll(s => s == null);
            }
        }
    }

    public sealed partial class LaunchMissionSpec : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref missionName, "missionName", "");
            Scribe_Deep.Look(ref target, "target");
            Scribe_Values.Look(ref plannedStartPhysicsTick, "plannedStartPhysicsTick", -1.0);
            Scribe_Collections.Look(ref payloads, "payloads", LookMode.Deep);
            Scribe_Deep.Look(ref program, "program");
            Scribe_Deep.Look(ref stagePlan, "stagePlan");
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref requiredCapabilities, "requiredCapabilities", CraftCapabilities.None);
            Scribe_Values.Look(ref notes, "notes", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                missionName ??= ""; designId ??= ""; notes ??= "";
                target ??= new LaunchMissionTarget();
                payloads ??= new List<FlightPayloadSpec>();
                payloads.RemoveAll(p => p == null);
                stagePlan ??= new FlightStagePlan();
                // 读档后程序可能为空：保留空程序，启动/创建路径会再按默认编排补齐。
                if (program != null)
                {
                    program.actions ??= new List<FlightProgramAction>();
                    program.actions.RemoveAll(a => a == null);
                }
            }
        }
    }

    public sealed partial class FlightOutcomeRecord : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref kind, "kind", FlightOutcomeKind.Launch);
            Scribe_Values.Look(ref status, "status", FlightOutcomeStatus.Pending);
            Scribe_Values.Look(ref message, "message", "");
            Scribe_Collections.Look(ref evidence, "evidence", LookMode.Value);
            Scribe_Values.Look(ref missionTimeSeconds, "missionTimeSeconds", -1.0);
            Scribe_Values.Look(ref physicsTick, "physicsTick", -1.0);
            Scribe_Values.Look(ref groupId, "groupId", -1);
            Scribe_Values.Look(ref owner, "owner", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                message ??= ""; owner ??= "";
                evidence ??= new List<string>();
            }
        }
    }

    public sealed partial class FlightMissionResults : IExposable
    {
        public void ExposeData()
        {
            Scribe_Collections.Look(ref records, "records", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                records ??= new List<FlightOutcomeRecord>();
                records.RemoveAll(r => r == null);
            }
        }
    }

    public sealed partial class FlightActionStateRecord : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref actionId, "actionId", "");
            Scribe_Values.Look(ref typeId, "typeId", "");
            Scribe_Values.Look(ref state, "state", FlightActionState.Pending);
            Scribe_Values.Look(ref code, "code", "");
            Scribe_Values.Look(ref message, "message", "");
            Scribe_Values.Look(ref completedAtSeconds, "completedAtSeconds", -1.0);
            Scribe_Collections.Look(ref evidence, "evidence", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                actionId ??= ""; typeId ??= ""; code ??= ""; message ??= "";
                evidence ??= new List<string>();
            }
        }
    }

    public sealed partial class FlightSeparatedBodyState : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref bodyId, "bodyId", -1);
            Scribe_Values.Look(ref sourceGroupId, "sourceGroupId", -1);
            Scribe_Values.Look(ref stageId, "stageId", -1);
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Values.Look(ref capabilities, "capabilities", CraftCapabilities.None);
            Scribe_Values.Look(ref capabilityNote, "capabilityNote", "");
            Scribe_Values.Look(ref separatedAtSeconds, "separatedAtSeconds", -1.0);
            Scribe_Values.Look(ref programId, "programId", "");
            Scribe_Values.Look(ref programName, "programName", "");
            Scribe_Values.Look(ref programSelected, "programSelected", false);
            Scribe_Values.Look(ref noOpProgram, "noOpProgram", false);
            Scribe_Deep.Look(ref program, "program");
            Scribe_Collections.Look(ref actionStates, "actionStates", LookMode.Deep);
            Scribe_Values.Look(ref programFinished, "programFinished", false);
            Scribe_Values.Look(ref actionsExecuted, "actionsExecuted", 0);
            Scribe_Values.Look(ref statusMessage, "statusMessage", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                label ??= ""; capabilityNote ??= ""; programId ??= ""; programName ??= ""; statusMessage ??= "";
                actionStates ??= new List<FlightActionStateRecord>();
                actionStates.RemoveAll(s => s == null);
                if (program != null)
                {
                    program.actions ??= new List<FlightProgramAction>();
                    program.actions.RemoveAll(a => a == null);
                }
            }
        }
    }

    public sealed partial class FlightProgramRunner : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref controlState, "controlState", FlightMissionControlState.Autopilot);
            Scribe_Values.Look(ref started, "started", false);
            Scribe_Values.Look(ref startedPhysicsTick, "startedPhysicsTick", -1.0);
            Scribe_Values.Look(ref lastPhysicsTick, "lastPhysicsTick", -1.0);
            Scribe_Values.Look(ref missionTimeSeconds, "missionTimeSeconds", 0.0);
            Scribe_Values.Look(ref mainGroupId, "mainGroupId", -1);
            Scribe_Collections.Look(ref actionStates, "actionStates", LookMode.Deep);
            Scribe_Collections.Look(ref bodies, "bodies", LookMode.Deep);
            Scribe_Deep.Look(ref results, "results");
            Scribe_Values.Look(ref takeOverCount, "takeOverCount", 0);
            Scribe_Values.Look(ref returnCount, "returnCount", 0);
            Scribe_Values.Look(ref stageSeparationCount, "stageSeparationCount", 0);
            Scribe_Values.Look(ref lastStatus, "lastStatus", "");
            Scribe_Collections.Look(ref eventLog, "eventLog", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                lastStatus ??= "";
                actionStates ??= new List<FlightActionStateRecord>();
                actionStates.RemoveAll(s => s == null);
                bodies ??= new List<FlightSeparatedBodyState>();
                bodies.RemoveAll(b => b == null);
                results ??= new FlightMissionResults();
                eventLog ??= new List<string>();
            }
        }
    }
}

