using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Landing
{
    public static class LandingPlacementTargeter
    {
        public static void Begin(string taskId)
        {
            var task = Current.Game.GetComponent<LandingTransitManager>().FindTask(taskId);
            if (task == null || task.Status != LandingTransitStatus.AwaitingPlacement) return;
            var reconciliation = LandingMapTransferService.Reconcile(task);
            if (!reconciliation.Success) { LandingTransitService.Fail(task, reconciliation, task.Status, true); return; }
            var target = LandingSourceMapService.FindMap(task.DestinationMapId);
            var entry = task.SourceMaps.FirstOrDefault(s => s.Status == LandingMapStatus.Pending);
            if (entry == null) { task.Status = LandingTransitStatus.Completing; LandingWorkflow.Arrive(task); return; }
            if (target == null) return;
            var source = LandingSourceMapService.FindMap(entry.MapId); if (source == null) return;
            if (!LandingFootprintService.TryCollect(source, out var footprint, out var initial))
            { LandingTransitService.Fail(task, initial, LandingTransitStatus.AwaitingPlacement); return; }
            entry.SourceCells = footprint!.SourceCells.ToList();
            if (task.Touchdown != null) Find.MainTabsRoot.SetCurrentTab(null);
            CameraJumper.TryJump(target.Center, target); Find.TickManager.Pause();
            foreach (var old in Find.WindowStack.Windows.OfType<Window_LandingPlacement>().ToList()) old.Close();
            var window = new Window_LandingPlacement(task); Find.WindowStack.Add(window);
            var parameters = new TargetingParameters { canTargetLocations = true, canTargetBuildings = false, canTargetPawns = false,
                validator = t => t.Cell.InBounds(target) && Find.CurrentMap == target && !Mouse.IsOver(window.windowRect) };
            Find.Targeter.BeginTargeting(parameters, location =>
            {
                if (Find.CurrentMap != target) return;
                if (LandingMapTransferService.TryPlace(task, entry.SourceKey, location.Cell, out var report))
                {
                    window.Close();
                    if (task.Status == LandingTransitStatus.AwaitingPlacement) QueueNext(taskId);
                    else LandingWorkflow.Arrive(task);
                }
                else
                {
                    window.Reason = report.Text;
                    if (task.Status == LandingTransitStatus.AwaitingPlacement) QueueNext(taskId);
                }
            }, highlightAction: _ =>
            {
                if (Find.CurrentMap != target) return;
                var cell = UI.MouseCell();
                var report = LandingFootprintService.Validate(source, target, footprint, cell, System.Array.Empty<IntVec3>());
                window.Reason = report.Success ? "PFL_LandingClickToPlace".Translate() : report.Text;
                GenDraw.DrawFieldEdges(footprint.TargetCells(cell).Where(c => c.InBounds(target)).ToList(), report.Success ? Color.green : Color.red);
            }, targetValidator: _ => Find.CurrentMap == target && !Mouse.IsOver(window.windowRect));
        }
        /// <summary>
        /// P0-2b「放不下」：只在所有源图仍 Pending 且处于 AwaitingPlacement 时允许。
        /// 放弃当前落点 → 外扩找新空地 → 生成新图 → 继续点选落位。
        /// </summary>
        public static void AbandonAndExpand(string taskId)
        {
            var task = Current.Game.GetComponent<LandingTransitManager>().FindTask(taskId);
            if (task == null) return;
            var statuses = task.SourceMaps.Select(s => s.Status).ToList();
            if (!LandingDestinationPolicy.CanAbandon(task.Status, statuses))
            {
                Messages.Message("PFL_LandingCannotPlaceNow".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }

            Find.Targeter.StopTargeting();
            foreach (var old in Find.WindowStack.Windows.OfType<Window_LandingPlacement>().ToList()) old.Close();

            if (!task.TryTransition(LandingTransitStatus.PreparingDestination, out var reason))
            {
                Messages.Message(reason.Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }

            MarkAbandoned(task);
            task.ForceNewDestination = true;
            task.DestinationResolved = false;
            task.Destination = new LandingDestinationSnapshot { Tile = task.TargetTile };
            task.DestinationMapId = -1;
            task.DestinationParentId = -1;
            LandingWorkflow.Arrive(task);
        }

        private static void MarkAbandoned(LandingTaskData task)
        {
            var map = LandingSourceMapService.FindMap(task.DestinationMapId);
            if (map?.Parent is LandedShipMapParent parent) parent.Abandoned = true;
        }

        private static void QueueNext(string taskId) => LongEventHandler.QueueLongEvent(() => Begin(taskId), "PFL_LandingPreparing", false, null);
    }
}
