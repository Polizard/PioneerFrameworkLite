using System;
using LudeonTK;
using RimWorld;
using Verse;

namespace NFexp.Debugging
{
    /// <summary>
    /// 「NFexp 测试」开发者页签（Def：NF_DebugTab / displayOrder 1235）：由 DebugTabMenuDef.menuClass 实例化（官方扩展点，无需补丁）。
    /// 节点按交接稿 §4.2 编号分组 00–90 + DEV 检查；每个节点只做参数/状态检查并调用 NFexpDebugActions（异常在动作层捕获并报原因）。
    /// 仅开发者模式可用（Dialog_Debug 本身只在 DevMode 下打开；动作层再次检查 Prefs.DevMode）。
    /// </summary>
    public class DebugTabMenu_NFexp : DebugTabMenu
    {
        public const string TabLabelKey = "NFexp_Debug_TabLabel";

        public DebugTabMenu_NFexp(DebugTabMenuDef def, Dialog_Debug dialog, DebugActionNode root)
            : base(def, dialog, root)
        {
        }

        public override DebugActionNode InitActions(DebugActionNode absRoot)
        {
            myRoot = new DebugActionNode(TabLabelKey.Translate(), DebugActionType.Action, null, null);
            absRoot.AddChild(myRoot);
            AddAction("NFexp_Debug_Act_CheckEnvironment", "NFexp_Debug_Cat_00", 100, NFexpDebugActions.CheckEnvironment);
            AddAction("NFexp_Debug_Act_PreviewScene", "NFexp_Debug_Cat_00", 99, NFexpDebugActions.PreviewScene);
            AddAction("NFexp_Debug_Act_BuildScene", "NFexp_Debug_Cat_00", 98, NFexpDebugActions.BuildScene);
            AddAction("NFexp_Debug_Act_BuildBeforeHotFire", "NFexp_Debug_Cat_00", 97, NFexpDebugActions.BuildBeforeHotFire);
            AddAction("NFexp_Debug_Act_BuildBeforeSounding", "NFexp_Debug_Cat_00", 96, NFexpDebugActions.BuildBeforeSounding);
            AddAction("NFexp_Debug_Act_BuildHalfTank", "NFexp_Debug_Cat_00", 95, NFexpDebugActions.BuildHalfTank);
            AddAction("NFexp_Debug_Act_BuildBeforeCountdown", "NFexp_Debug_Cat_00", 94, NFexpDebugActions.BuildBeforeCountdown);
            AddAction("NFexp_Debug_Act_BuildBeforeCircularization", "NFexp_Debug_Cat_00", 93, NFexpDebugActions.BuildBeforeCircularization);
            AddAction("NFexp_Debug_Act_AdvanceBeforeCountdown", "NFexp_Debug_Cat_00", 92, NFexpDebugActions.AdvanceBeforeCountdown);
            AddAction("NFexp_Debug_Act_AdvanceBeforeCircularization", "NFexp_Debug_Cat_00", 91, NFexpDebugActions.AdvanceBeforeCircularization);
            AddAction("NFexp_Debug_Act_FillMissing", "NFexp_Debug_Cat_00", 90, NFexpDebugActions.FillMissing);
            AddAction("NFexp_Debug_Act_ListCreated", "NFexp_Debug_Cat_00", 89, NFexpDebugActions.ListCreated);
            AddAction("NFexp_Debug_Act_EnsureTestPersonnel", "NFexp_Debug_Cat_00", 88, NFexpDebugActions.EnsureTestPersonnel);
            AddAction("NFexp_Debug_Act_OpenResearchDetail", "NFexp_Debug_Cat_10", 100, NFexpDebugActions.OpenResearchDetail);
            AddAction("NFexp_Debug_Act_ResearchNodesReport", "NFexp_Debug_Cat_10", 99, NFexpDebugActions.ResearchNodesReport);
            AddAction("NFexp_Debug_Act_SetData59", "NFexp_Debug_Cat_10", 98, NFexpDebugActions.SetData59);
            AddAction("NFexp_Debug_Act_SetData60", "NFexp_Debug_Cat_10", 97, NFexpDebugActions.SetData60);
            AddAction("NFexp_Debug_Act_Verify60NoA1", "NFexp_Debug_Cat_10", 96, NFexpDebugActions.Verify60NoA1);
            AddAction("NFexp_Debug_Act_ActivityReport", "NFexp_Debug_Cat_10", 95, NFexpDebugActions.ActivityReport);
            AddAction("NFexp_Debug_Act_CombatPrereq", "NFexp_Debug_Cat_10", 94, NFexpDebugActions.CombatPrereq);
            AddAction("NFexp_Debug_Act_RemoveRecordMenu", "NFexp_Debug_Cat_10", 93, NFexpDebugActions.RemoveRecordMenu);
            AddAction("NFexp_Debug_Act_AddRecordMenu", "NFexp_Debug_Cat_10", 92, NFexpDebugActions.AddRecordMenu);
            AddAction("NFexp_Debug_Act_ResetAdjustments", "NFexp_Debug_Cat_10", 91, NFexpDebugActions.ResetAdjustments);
            AddAction("NFexp_Debug_Act_Simulate1", "NFexp_Debug_Cat_10", 90, NFexpDebugActions.Simulate1);
            AddAction("NFexp_Debug_Act_Simulate2", "NFexp_Debug_Cat_10", 89, NFexpDebugActions.Simulate2);
            AddAction("NFexp_Debug_Act_Simulate10", "NFexp_Debug_Cat_10", 88, NFexpDebugActions.Simulate10);
            AddAction("NFexp_Debug_Act_SimulateAllOnce", "NFexp_Debug_Cat_10", 87, NFexpDebugActions.SimulateAllOnce);
            AddAction("NFexp_Debug_Act_ClearSimulation", "NFexp_Debug_Cat_10", 86, NFexpDebugActions.ClearSimulation);
            AddAction("NFexp_Debug_Act_StandPreview", "NFexp_Debug_Cat_20", 100, NFexpDebugActions.StandPreview);
            AddAction("NFexp_Debug_Act_StandAddMissing", "NFexp_Debug_Cat_20", 99, NFexpDebugActions.StandAddMissing);
            AddAction("NFexp_Debug_Act_StandRemoveOne", "NFexp_Debug_Cat_20", 98, NFexpDebugActions.StandRemoveOne);
            AddAction("NFexp_Debug_Act_StandCycleMultiplier", "NFexp_Debug_Cat_20", 97, NFexpDebugActions.StandCycleMultiplier);
            AddAction("NFexp_Debug_Act_StandCycleProject", "NFexp_Debug_Cat_20", 96, NFexpDebugActions.StandCycleProject);
            AddAction("NFexp_Debug_Act_StandAdvanceToPreIgnition", "NFexp_Debug_Cat_20", 95, NFexpDebugActions.StandAdvanceToPreIgnition);
            AddAction("NFexp_Debug_Act_StandAdvanceToLastTick", "NFexp_Debug_Cat_20", 94, NFexpDebugActions.StandAdvanceToLastTick);
            AddAction("NFexp_Debug_Act_StandForceSuccess", "NFexp_Debug_Cat_20", 93, NFexpDebugActions.StandForceSuccess);
            AddAction("NFexp_Debug_Act_StandForceFire", "NFexp_Debug_Cat_20", 92, NFexpDebugActions.StandForceFire);
            AddAction("NFexp_Debug_Act_StandForceExplosion", "NFexp_Debug_Cat_20", 91, NFexpDebugActions.StandForceExplosion);
            AddAction("NFexp_Debug_Act_StandForceDetach", "NFexp_Debug_Cat_20", 90, NFexpDebugActions.StandForceDetach);
            AddAction("NFexp_Debug_Act_StandClearForce", "NFexp_Debug_Cat_20", 89, NFexpDebugActions.StandClearForce);
            AddAction("NFexp_Debug_Act_StandCancel", "NFexp_Debug_Cat_20", 88, NFexpDebugActions.StandCancel);
            AddAction("NFexp_Debug_Act_StandAccidentCheck", "NFexp_Debug_Cat_20", 87, NFexpDebugActions.StandAccidentCheck);
            AddAction("NFexp_Debug_Act_DesignReport", "NFexp_Debug_Cat_30", 100, NFexpDebugActions.DesignReport);
            AddAction("NFexp_Debug_Act_LoadCenterPreset", "NFexp_Debug_Cat_30", 99, NFexpDebugActions.LoadCenterPreset);
            AddAction("NFexp_Debug_Act_LoadPadPreset", "NFexp_Debug_Cat_30", 98, NFexpDebugActions.LoadPadPreset);
            AddAction("NFexp_Debug_Act_PlaceTwoOrders", "NFexp_Debug_Cat_30", 97, NFexpDebugActions.PlaceTwoOrders);
            AddAction("NFexp_Debug_Act_SingleEngine", "NFexp_Debug_Cat_30", 96, NFexpDebugActions.SingleEngine);
            AddAction("NFexp_Debug_Act_NoCore", "NFexp_Debug_Cat_30", 95, NFexpDebugActions.NoCore);
            AddAction("NFexp_Debug_Act_WrongInstall", "NFexp_Debug_Cat_30", 94, NFexpDebugActions.WrongInstall);
            AddAction("NFexp_Debug_Act_MissingPart", "NFexp_Debug_Cat_30", 93, NFexpDebugActions.MissingPart);
            AddAction("NFexp_Debug_Act_PauseBuild", "NFexp_Debug_Cat_30", 92, NFexpDebugActions.PauseBuild);
            AddAction("NFexp_Debug_Act_ResumeBuild", "NFexp_Debug_Cat_30", 91, NFexpDebugActions.ResumeBuild);
            AddAction("NFexp_Debug_Act_CancelOrderPad1", "NFexp_Debug_Cat_30", 90, NFexpDebugActions.CancelOrderPad1);
            AddAction("NFexp_Debug_Act_CancelOrderPad2", "NFexp_Debug_Cat_30", 89, NFexpDebugActions.CancelOrderPad2);
            AddAction("NFexp_Debug_Act_CheckIndependence", "NFexp_Debug_Cat_30", 88, NFexpDebugActions.CheckIndependence);
            AddAction("NFexp_Debug_Act_RemoveCenterCheckOrders", "NFexp_Debug_Cat_30", 87, NFexpDebugActions.RemoveCenterCheckOrders);
            AddAction("NFexp_Debug_Act_OrderReport", "NFexp_Debug_Cat_30", 86, NFexpDebugActions.OrderReport);
            AddAction("NFexp_Debug_Act_FuelingReport", "NFexp_Debug_Cat_40", 100, NFexpDebugActions.FuelingReport);
            AddAction("NFexp_Debug_Act_PayloadState", "NFexp_Debug_Cat_40", 99, NFexpDebugActions.PayloadState);
            AddAction("NFexp_Debug_Act_LoadScience", "NFexp_Debug_Cat_40", 98, NFexpDebugActions.LoadScience);
            AddAction("NFexp_Debug_Act_LoadComms", "NFexp_Debug_Cat_40", 97, NFexpDebugActions.LoadComms);
            AddAction("NFexp_Debug_Act_LoadRemote", "NFexp_Debug_Cat_40", 96, NFexpDebugActions.LoadRemote);
            AddAction("NFexp_Debug_Act_UnloadPayload", "NFexp_Debug_Cat_40", 95, NFexpDebugActions.UnloadPayload);
            AddAction("NFexp_Debug_Act_SetStore0", "NFexp_Debug_Cat_40", 94, NFexpDebugActions.SetStore0);
            AddAction("NFexp_Debug_Act_SetStore500", "NFexp_Debug_Cat_40", 93, NFexpDebugActions.SetStore500);
            AddAction("NFexp_Debug_Act_SetStore1000", "NFexp_Debug_Cat_40", 92, NFexpDebugActions.SetStore1000);
            AddAction("NFexp_Debug_Act_TogglePump", "NFexp_Debug_Cat_40", 91, NFexpDebugActions.TogglePump);
            AddAction("NFexp_Debug_Act_PumpNow", "NFexp_Debug_Cat_40", 90, NFexpDebugActions.PumpNow);
            AddAction("NFexp_Debug_Act_DrainNow", "NFexp_Debug_Cat_40", 89, NFexpDebugActions.DrainNow);
            AddAction("NFexp_Debug_Act_MoveStoreOut", "NFexp_Debug_Cat_40", 88, NFexpDebugActions.MoveStoreOutOfRange);
            AddAction("NFexp_Debug_Act_MoveStoreBack", "NFexp_Debug_Cat_40", 87, NFexpDebugActions.MoveStoreBack);
            AddAction("NFexp_Debug_Act_ContendLastFuel", "NFexp_Debug_Cat_40", 86, NFexpDebugActions.ContendLastFuel);
            AddAction("NFexp_Debug_Act_LaunchStatus", "NFexp_Debug_Cat_50", 100, NFexpDebugActions.LaunchStatus);
            AddAction("NFexp_Debug_Act_PrepareAndLaunch", "NFexp_Debug_Cat_50", 99, NFexpDebugActions.PrepareAndLaunch);
            AddAction("NFexp_Debug_Act_DisableOperators", "NFexp_Debug_Cat_50", 98, NFexpDebugActions.DisableOperators);
            AddAction("NFexp_Debug_Act_RestoreOperators", "NFexp_Debug_Cat_50", 97, NFexpDebugActions.RestoreOperators);
            AddAction("NFexp_Debug_Act_OperatorLeave", "NFexp_Debug_Cat_50", 96, NFexpDebugActions.OperatorLeave);
            AddAction("NFexp_Debug_Act_CutPower", "NFexp_Debug_Cat_50", 95, NFexpDebugActions.CutPower);
            AddAction("NFexp_Debug_Act_RestorePower", "NFexp_Debug_Cat_50", 94, NFexpDebugActions.RestorePower);
            AddAction("NFexp_Debug_Act_BlockStation", "NFexp_Debug_Cat_50", 93, NFexpDebugActions.BlockStation);
            AddAction("NFexp_Debug_Act_ClearObstacles", "NFexp_Debug_Cat_50", 92, NFexpDebugActions.ClearObstacles);
            AddAction("NFexp_Debug_Act_LastTickCancel", "NFexp_Debug_Cat_50", 91, NFexpDebugActions.LastTickCancel);
            AddAction("NFexp_Debug_Act_DoubleClickLaunch", "NFexp_Debug_Cat_50", 90, NFexpDebugActions.DoubleClickLaunch);
            AddAction("NFexp_Debug_Act_ForcedRejectBeforeHandoff", "NFexp_Debug_Cat_50", 89, NFexpDebugActions.ForcedRejectBeforeHandoff);
            AddAction("NFexp_Debug_Act_FinishCountdownWhenReady", "NFexp_Debug_Cat_50", 88, NFexpDebugActions.FinishCountdownWhenReady);
            AddAction("NFexp_Debug_Act_FlightObserve", "NFexp_Debug_Cat_60", 100, NFexpDebugActions.FlightObserve);
            AddAction("NFexp_Debug_Act_OrbitCriteriaReport", "NFexp_Debug_Cat_60", 99, NFexpDebugActions.OrbitCriteriaReport);
            AddAction("NFexp_Debug_Act_StartViewing", "NFexp_Debug_Cat_60", 98, NFexpDebugActions.StartViewing);
            AddAction("NFexp_Debug_Act_ExitViewing", "NFexp_Debug_Cat_60", 97, NFexpDebugActions.ExitViewing);
            AddAction("NFexp_Debug_Act_PauseGame", "NFexp_Debug_Cat_60", 96, NFexpDebugActions.PauseGame);
            AddAction("NFexp_Debug_Act_BreakpointAltitude", "NFexp_Debug_Cat_60", 95, NFexpDebugActions.BreakpointAltitude);
            AddAction("NFexp_Debug_Act_BreakpointTerminal", "NFexp_Debug_Cat_60", 94, NFexpDebugActions.BreakpointTerminal);
            AddAction("NFexp_Debug_Act_ClearFlightBreakpoint", "NFexp_Debug_Cat_60", 93, NFexpDebugActions.ClearFlightBreakpoint);
            AddAction("NFexp_Debug_Act_InjectFuelExhaustion", "NFexp_Debug_Cat_60", 92, NFexpDebugActions.InjectFuelExhaustion);
            AddAction("NFexp_Debug_Act_InjectCircularizationFailure", "NFexp_Debug_Cat_60", 91, NFexpDebugActions.InjectCircularizationFailure);
            AddAction("NFexp_Debug_Act_InjectEntityLost", "NFexp_Debug_Cat_60", 90, NFexpDebugActions.InjectEntityLost);
            AddAction("NFexp_Debug_Act_SourceDiagnostics", "NFexp_Debug_Cat_70", 100, NFexpDebugActions.SourceDiagnostics);
            AddAction("NFexp_Debug_Act_DockingScan", "NFexp_Debug_Cat_70", 99, NFexpDebugActions.DockingScan);
            AddAction("NFexp_Debug_Act_EvidenceReport", "NFexp_Debug_Cat_70", 98, NFexpDebugActions.EvidenceReport);
            AddAction("NFexp_Debug_Act_PrepareReentry", "NFexp_Debug_Cat_70", 97, NFexpDebugActions.PrepareReentry);
            AddAction("NFexp_Debug_Act_PrepareDocking", "NFexp_Debug_Cat_70", 96, NFexpDebugActions.PrepareDocking);
            AddAction("NFexp_Debug_Act_InjectRecoveryFailure", "NFexp_Debug_Cat_70", 95, NFexpDebugActions.InjectRecoveryFailure);
            AddAction("NFexp_Debug_Act_InjectInterfaceReject", "NFexp_Debug_Cat_70", 94, NFexpDebugActions.InjectInterfaceReject);
            AddAction("NFexp_Debug_Act_InjectApproachOnly", "NFexp_Debug_Cat_70", 93, NFexpDebugActions.InjectApproachOnly);
            AddAction("NFexp_Debug_Act_InjectSupplyNotDelivered", "NFexp_Debug_Cat_70", 92, NFexpDebugActions.InjectSupplyNotDelivered);
            AddAction("NFexp_Debug_Act_InjectShuttleNotReturned", "NFexp_Debug_Cat_70", 91, NFexpDebugActions.InjectShuttleNotReturned);
            AddAction("NFexp_Debug_Act_PreviewRecent", "NFexp_Debug_Cat_80", 100, NFexpDebugActions.PreviewRecent);
            AddAction("NFexp_Debug_Act_ReceiptsReport", "NFexp_Debug_Cat_80", 99, NFexpDebugActions.ReceiptsReport);
            AddAction("NFexp_Debug_Act_ReplaySimTwice", "NFexp_Debug_Cat_80", 98, NFexpDebugActions.ReplaySimTwice);
            AddAction("NFexp_Debug_Act_PreviewDuplicateFormal", "NFexp_Debug_Cat_80", 97, NFexpDebugActions.PreviewDuplicateFormal);
            AddAction("NFexp_Debug_Act_ReplayFormalPreview", "NFexp_Debug_Cat_80", 96, NFexpDebugActions.ReplayFormalPreview);
            AddAction("NFexp_Debug_Act_PreviewA3WithoutA4", "NFexp_Debug_Cat_80", 95, NFexpDebugActions.PreviewA3WithoutA4);
            AddAction("NFexp_Debug_Act_DockRoleSwap", "NFexp_Debug_Cat_80", 94, NFexpDebugActions.DockRoleSwap);
            AddAction("NFexp_Debug_Act_NoAuthorityCheck", "NFexp_Debug_Cat_80", 93, NFexpDebugActions.NoAuthorityCheck);
            AddAction("NFexp_Debug_Act_SaveLoadBaseline", "NFexp_Debug_Cat_80", 92, NFexpDebugActions.SaveLoadBaseline);
            AddAction("NFexp_Debug_Act_CopyDiagnostics", "NFexp_Debug_Cat_90", 100, NFexpDebugActions.CopyDiagnostics);
            AddAction("NFexp_Debug_Act_ExportLaunchReport", "NFexp_Debug_Cat_90", 99, NFexpDebugActions.ExportLaunchReport);
            AddAction("NFexp_Debug_Act_CancelInjections", "NFexp_Debug_Cat_90", 98, NFexpDebugActions.CancelInjections);
            AddAction("NFexp_Debug_Act_ListOrphanOrders", "NFexp_Debug_Cat_90", 97, NFexpDebugActions.ListOrphanOrders);
            AddAction("NFexp_Debug_Act_PreviewCleanup", "NFexp_Debug_Cat_90", 96, NFexpDebugActions.PreviewCleanup);
            AddAction("NFexp_Debug_Act_ExecuteCleanup", "NFexp_Debug_Cat_90", 95, NFexpDebugActions.ExecuteCleanup);
            AddAction("NFexp_Debug_Act_ListUncleared", "NFexp_Debug_Cat_90", 94, NFexpDebugActions.ListUncleared);
            AddAction("NFexp_Debug_Act_ExportTrace", "NFexp_Debug_Cat_90", 93, NFexpDebugActions.ExportTrace);
            AddAction("NFexp_Debug_Act_InspectSelected", "NFexp_Debug_Cat_DEV", 100, NFexpDebugActions.InspectSelected);
            AddAction("NFexp_Debug_Act_InspectFacilityMenu", "NFexp_Debug_Cat_DEV", 99, NFexpDebugActions.InspectFacilityMenu);
            AddAction("NFexp_Debug_Act_OpenTraceWindow", "NFexp_Debug_Cat_DEV", 98, NFexpDebugActions.OpenTraceWindow);
            AddAction("NFexp_Debug_Act_HarmonyStatus", "NFexp_Debug_Cat_DEV", 97, NFexpDebugActions.HarmonyStatus);
            return myRoot;
        }

        private DebugActionNode AddAction(string labelKey, string categoryKey, int priority, Action action)
        {
            string op = labelKey.Substring("NFexp_Debug_Act_".Length);
            bool preview = op.StartsWith("Preview",StringComparison.Ordinal) || op.EndsWith("Report",StringComparison.Ordinal)
                || op is "CheckEnvironment" or "StandPreview" or "ListCreated" or "InspectSelected" or "OpenResearchDetail"
                    or "OpenTraceWindow" or "ListOrphanOrders" or "ListUncleared" or "InspectFacilityMenu" or "LaunchStatus"
                    or "PayloadState" or "SourceDiagnostics" or "HarmonyStatus";
            bool injected = op.StartsWith("Inject",StringComparison.Ordinal) || op.StartsWith("Simulate",StringComparison.Ordinal)
                || op.StartsWith("StandForce",StringComparison.Ordinal) || op.StartsWith("SetData",StringComparison.Ordinal)
                || op is "ReplaySimTwice" or "AddRecordMenu" or "ForcedRejectBeforeHandoff";
            string kind = NFexp.UI.FlightDesk.T(preview ? "Inspect" : injected ? "Sim" : "Edit");
            string label = labelKey.Translate();
            void Run()
            {
                if (!Prefs.DevMode) return;
                var map = Find.CurrentMap;
                bool scene = op.StartsWith("Build",StringComparison.Ordinal) || op is "FillMissing" or "EnsureTestPersonnel";
                bool dangerous = scene || op is "ExecuteCleanup" or "RemoveCenterCheckOrders" or "ResetAdjustments" or "ClearSimulation"
                    or "PrepareAndLaunch" or "PlaceTwoOrders" or "SimulateAllOnce" or "DisableOperators";
                if (!dangerous) { action(); return; }
                string prompt = label + "  ·  " + (map?.Parent?.LabelCap.ToString() ?? "-");
                if (scene) prompt += "\n"+ NFexp.UI.FlightDesk.T("SceneChange");
                if (op=="ExecuteCleanup") prompt+="\n"+TestScene.CleanupPreviewText();
                var selection=Find.Selector?.SingleSelectedThing;
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(prompt,()=>
                {
                    if (Prefs.DevMode && Find.CurrentMap==map && selection==Find.Selector?.SingleSelectedThing) action();
                    else NFexp.UI.FlightDesk.Reject(NFexp.UI.FlightDesk.T("Changed"));
                },true));
            }
            var node = new DebugActionNode("["+kind+"] "+label, DebugActionType.Action, Run, null);
            node.category = categoryKey.Translate();
            node.displayPriority = priority;
            myRoot.AddChild(node);
            return node;
        }
    }
}
