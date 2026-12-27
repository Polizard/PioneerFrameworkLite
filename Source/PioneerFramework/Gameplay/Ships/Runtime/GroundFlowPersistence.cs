using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    // 地表流程状态的存档适配层（纯核 GroundFlowCore.cs 不引用 Verse）。
    // 设计快照用 Scribe_Deep（CraftDesign 已实现 IExposable）；kit/订单/转运/结果逐字段持久化。
    // 读档后只做结构与 id 修复；不重建 kit、不重复生成运输单元（阶段机靠持久化状态续跑）。

    public sealed partial class GroundCraftKit : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref kitId, "kitId", 0);
            Scribe_Values.Look(ref orderId, "orderId", -1);
            Scribe_Values.Look(ref groupId, "groupId", -1);
            Scribe_Values.Look(ref role, "role", GroundCraftRole.Ship);
            Scribe_Values.Look(ref kind, "kind", CraftKind.Ship);
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref designName, "designName", "");
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Values.Look(ref hasMap, "hasMap", false);
            Scribe_Values.Look(ref mapWidth, "mapWidth", 0);
            Scribe_Values.Look(ref mapHeight, "mapHeight", 0);
            Scribe_Values.Look(ref partCount, "partCount", 0);
            Scribe_Values.Look(ref state, "state", GroundKitState.Pending);
            Scribe_Values.Look(ref lastFacilityId, "lastFacilityId", -1);
            Scribe_Values.Look(ref lastCellX, "lastCellX", 0);
            Scribe_Values.Look(ref lastCellZ, "lastCellZ", 0);
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref sourceOrderId, "sourceOrderId", -1);
            Scribe_Values.Look(ref consumedByStackOrderId, "consumedByStackOrderId", -1);
            Scribe_Values.Look(ref recoveredStageId, "recoveredStageId", -1);
            Scribe_Values.Look(ref reuseApplied, "reuseApplied", false);
            Scribe_Values.Look(ref reuseWorkSaved, "reuseWorkSaved", 0f);
            Scribe_Values.Look(ref reuseReusedPartCount, "reuseReusedPartCount", 0);
            Scribe_Values.Look(ref reuseMissingPartCount, "reuseMissingPartCount", 0);
            Scribe_Values.Look(ref reuseSummary, "reuseSummary", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) reuseSummary ??= "";
        }
    }

    public sealed partial class GroundCraftOrder : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref orderId, "orderId", 0);
            Scribe_Values.Look(ref groupId, "groupId", -1);
            Scribe_Values.Look(ref role, "role", GroundCraftRole.Ship);
            Scribe_Values.Look(ref designKind, "designKind", CraftKind.Ship);
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref designName, "designName", "");
            bool hasPrimary = Scribe.mode == LoadSaveMode.Saving ? design != null : false;
            if (Scribe.mode == LoadSaveMode.Saving) Scribe_Values.Look(ref hasPrimary, "hasPrimaryDesign", false);
            else if (Scribe.mode == LoadSaveMode.LoadingVars) Scribe_Values.Look(ref hasPrimary, "hasPrimaryDesign", false);
            if (hasPrimary && Scribe.mode != LoadSaveMode.PostLoadInit) Scribe_Deep.Look(ref design, "design");
            if (Scribe.mode == LoadSaveMode.LoadingVars && !hasPrimary) design = null;

            bool hasLauncher = Scribe.mode == LoadSaveMode.Saving ? launcherDesign != null : false;
            if (Scribe.mode == LoadSaveMode.Saving) Scribe_Values.Look(ref hasLauncher, "hasLauncherDesign", false);
            else if (Scribe.mode == LoadSaveMode.LoadingVars) Scribe_Values.Look(ref hasLauncher, "hasLauncherDesign", false);
            if (hasLauncher && Scribe.mode != LoadSaveMode.PostLoadInit) Scribe_Deep.Look(ref launcherDesign, "launcherDesign");
            if (Scribe.mode == LoadSaveMode.LoadingVars && !hasLauncher) launcherDesign = null;

            Scribe_Values.Look(ref designRevision, "designRevision", 0);
            Scribe_Values.Look(ref stage, "stage", GroundOrderStage.Design);
            Scribe_Values.Look(ref paused, "paused", false);
            Scribe_Values.Look(ref standalone, "standalone", false);
            Scribe_Values.Look(ref failureReason, "failureReason", "");
            Scribe_Values.Look(ref failureTarget, "failureTarget", "");
            Scribe_Values.Look(ref waitingReason, "waitingReason", "");
            Scribe_Values.Look(ref foundryFacilityId, "foundryFacilityId", -1);
            Scribe_Values.Look(ref assemblyFacilityId, "assemblyFacilityId", -1);
            Scribe_Values.Look(ref launchPadFacilityId, "launchPadFacilityId", -1);
            Scribe_Values.Look(ref kitId, "kitId", -1);
            Scribe_Values.Look(ref workDone, "workDone", 0f);
            Scribe_Values.Look(ref workRequired, "workRequired", 0f);
            Scribe_Values.Look(ref createdTick, "createdTick", 0);
            Scribe_Values.Look(ref stageChangedTick, "stageChangedTick", 0);
            Scribe_Values.Look(ref assemblyRequested, "assemblyRequested", false);
            Scribe_Values.Look(ref stackOrderId, "stackOrderId", -1);
            Scribe_Collections.Look(ref sourceOrderIds, "sourceOrderIds", LookMode.Value);
            Scribe_Values.Look(ref transportId, "transportId", -1);
            Scribe_Values.Look(ref parkedTransportId, "parkedTransportId", -1);
            Scribe_Values.Look(ref launchResultId, "launchResultId", -1);
            Scribe_Values.Look(ref requiredCapabilities, "requiredCapabilities", CraftCapabilities.None);
            Scribe_Values.Look(ref designCrewCapacity, "designCrewCapacity", 0f);
            Scribe_Values.Look(ref workRequiredFixed, "workRequiredFixed", false);
            Scribe_Values.Look(ref recoveredStageId, "recoveredStageId", -1);
            Scribe_Values.Look(ref reuseApplied, "reuseApplied", false);
            Scribe_Values.Look(ref reuseWorkSaved, "reuseWorkSaved", 0f);
            Scribe_Values.Look(ref reuseReusedPartCount, "reuseReusedPartCount", 0);
            Scribe_Values.Look(ref reuseMissingPartCount, "reuseMissingPartCount", 0);
            Scribe_Values.Look(ref reuseSummary, "reuseSummary", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                sourceOrderIds ??= new List<int>();
                designName ??= "";
                designId ??= "";
                failureReason ??= "";
                failureTarget ??= "";
                waitingReason ??= "";
                reuseSummary ??= "";
                designRevision = Math.Max(0, designRevision);
            }
        }
    }

    public sealed partial class GroundTransportPlan : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref index, "index", 0);
            Scribe_Values.Look(ref tickAccumulator, "tickAccumulator", 0);
            Scribe_Values.Look(ref ticksPerCell, "ticksPerCell", 15);
            Scribe_Values.Look(ref pathFound, "pathFound", true);
            Scribe_Values.Look(ref failureReason, "failureReason", "");
            List<int> xs = new();
            List<int> zs = new();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                for (int i = 0; i < cells.Count; i++)
                {
                    xs.Add(cells[i].x);
                    zs.Add(cells[i].z);
                }
            }
            Scribe_Collections.Look(ref xs, "cellX", LookMode.Value);
            Scribe_Collections.Look(ref zs, "cellZ", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                cells = new List<GroundCell>();
                int n = Math.Min(xs?.Count ?? 0, zs?.Count ?? 0);
                for (int i = 0; i < n; i++) cells.Add(new GroundCell(xs![i], zs![i]));
            }
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                cells ??= new List<GroundCell>();
                ticksPerCell = Math.Max(1, ticksPerCell);
                index = Math.Max(0, index);
                tickAccumulator = Math.Max(0, tickAccumulator);
                failureReason ??= "";
            }
        }
    }

    public sealed partial class GroundTransportState : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref transportId, "transportId", 0);
            Scribe_Values.Look(ref orderId, "orderId", -1);
            Scribe_Values.Look(ref kitId, "kitId", -1);
            Scribe_Values.Look(ref groupId, "groupId", -1);
            Scribe_Values.Look(ref role, "role", GroundCraftRole.Ship);
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref fromFacilityId, "fromFacilityId", -1);
            Scribe_Values.Look(ref toFacilityId, "toFacilityId", -1);
            Scribe_Values.Look(ref destination, "destination", GroundTransportDestination.FinalAssembly);
            Scribe_Deep.Look(ref plan, "plan");
            Scribe_Values.Look(ref parked, "parked", false);
            Scribe_Values.Look(ref active, "active", true);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                plan ??= new GroundTransportPlan();
                label ??= "";
            }
        }
    }

    public sealed partial class GroundLaunchResult : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref resultId, "resultId", 0);
            Scribe_Values.Look(ref orderId, "orderId", -1);
            Scribe_Values.Look(ref entityId, "entityId", -1);
            Scribe_Values.Look(ref groupId, "groupId", -1);
            Scribe_Values.Look(ref launchTick, "launchTick", 0);
            Scribe_Values.Look(ref launchPadFacilityId, "launchPadFacilityId", -1);
            Scribe_Values.Look(ref trigger, "trigger", GroundLaunchTriggerState.NotTriggered);
            Scribe_Values.Look(ref triggerReason, "triggerReason", "");
            Scribe_Values.Look(ref orbit, "orbit", GroundOrbitState.Unknown);
            Scribe_Values.Look(ref orbitEvidence, "orbitEvidence", "");
            Scribe_Values.Look(ref orbitCheckTick, "orbitCheckTick", -1);
            Scribe_Values.Look(ref payloadOperating, "payloadOperating", GroundPayloadOperatingState.Unknown);
            Scribe_Values.Look(ref payloadEvidence, "payloadEvidence", "");
            Scribe_Values.Look(ref designHasMap, "designHasMap", false);
            Scribe_Values.Look(ref mapCarriedToOrbit, "mapCarriedToOrbit", false);
            Scribe_Values.Look(ref cabinBoxSpawned, "cabinBoxSpawned", false);
            Scribe_Values.Look(ref mapNote, "mapNote", "");
            Scribe_Values.Look(ref notes, "notes", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                triggerReason ??= "";
                orbitEvidence ??= "";
                payloadEvidence ??= "";
                mapNote ??= "";
                notes ??= "";
            }
        }
    }

    public sealed partial class GroundFlowState : IExposable
    {
        public void ExposeData()
        {
            Scribe_Collections.Look(ref orders, "orders", LookMode.Deep);
            Scribe_Collections.Look(ref kits, "kits", LookMode.Deep);
            Scribe_Collections.Look(ref transports, "transports", LookMode.Deep);
            Scribe_Collections.Look(ref launchResults, "launchResults", LookMode.Deep);
            Scribe_Values.Look(ref nextOrderId, "nextOrderId", 1);
            Scribe_Values.Look(ref nextKitId, "nextKitId", 1);
            Scribe_Values.Look(ref nextTransportId, "nextTransportId", 1);
            Scribe_Values.Look(ref nextGroupId, "nextGroupId", 1);
            Scribe_Values.Look(ref nextResultId, "nextResultId", 1);
            Scribe_Values.Look(ref currentTick, "currentTick", 0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                orders ??= new List<GroundCraftOrder>();
                kits ??= new List<GroundCraftKit>();
                transports ??= new List<GroundTransportState>();
                launchResults ??= new List<GroundLaunchResult>();
                orders.RemoveAll(x => x == null);
                kits.RemoveAll(x => x == null);
                transports.RemoveAll(x => x == null);
                launchResults.RemoveAll(x => x == null);
                RepairIds();
            }
        }

        private void RepairIds()
        {
            int maxOrder = 0, maxKit = 0, maxTransport = 0, maxResult = 0;
            for (int i = 0; i < orders.Count; i++) if (orders[i].orderId > maxOrder) maxOrder = orders[i].orderId;
            for (int i = 0; i < kits.Count; i++) if (kits[i].kitId > maxKit) maxKit = kits[i].kitId;
            for (int i = 0; i < transports.Count; i++) if (transports[i].transportId > maxTransport) maxTransport = transports[i].transportId;
            for (int i = 0; i < launchResults.Count; i++) if (launchResults[i].resultId > maxResult) maxResult = launchResults[i].resultId;
            nextOrderId = Math.Max(nextOrderId, maxOrder + 1);
            nextKitId = Math.Max(nextKitId, maxKit + 1);
            nextTransportId = Math.Max(nextTransportId, maxTransport + 1);
            nextResultId = Math.Max(nextResultId, maxResult + 1);
            // 去掉指向不存在订单的孤儿运输状态（对应 Thing 由运行时 reconcile 清理）。
            transports.RemoveAll(t => t == null || FindOrder(t.orderId) == null);
            currentTick = Math.Max(0, currentTick);
        }
    }
}
