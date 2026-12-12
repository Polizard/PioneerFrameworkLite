using System.Linq;
using UnityEngine;
using Verse;
namespace PioneerFramework.Landing
{
    public sealed class Window_LandingPlacement : Window
    {
        private readonly LandingTaskData task;
        public string Reason = "";
        public Window_LandingPlacement(LandingTaskData task)
        {
            this.task = task; forcePause = true; absorbInputAroundWindow = false; preventCameraMotion = false;
            closeOnClickedOutside = false; closeOnCancel = true; doCloseX = true; draggable = true;
        }
        public override Vector2 InitialSize => new Vector2(System.Math.Min(360, UI.screenWidth - 24), 300);
        protected override void SetInitialSizeAndPosition() { base.SetInitialSizeAndPosition(); windowRect.x = UI.screenWidth - windowRect.width - 14; windowRect.y = 80; }
        public override void DoWindowContents(Rect inRect)
        {
            Widgets.Label(new Rect(0, 0, inRect.width - 25, 30), "PFL_LandingPlacementTitle".Translate(task.SourceMaps.Count(s => s.Status != LandingMapStatus.Pending) + 1, task.SourceMaps.Count));
            string site = task.Destination.HasQuote
                ? "PFL_LandingActualSite".Translate(task.Destination.Tile.tileId, task.Destination.Spot,
                    task.Destination.DeltaV.ToString("F0"), (task.Destination.SurfaceDistance / 1000.0).ToString("F1"))
                : "PFL_LandingActualSiteNoQuote".Translate(task.Destination.Tile.tileId);
            Widgets.Label(new Rect(0, 34, inRect.width, 70), site);
            Widgets.Label(new Rect(0, 104, inRect.width, 120), Reason);
            bool canAbandon = LandingDestinationPolicy.CanAbandon(task.Status, task.SourceMaps.Select(s => s.Status).ToList());
            var button = new Rect(0, inRect.height - 32, inRect.width, 30);
            if (Widgets.ButtonText(button, "PFL_LandingCannotPlace".Translate(), true, true, canAbandon))
                LandingPlacementTargeter.AbandonAndExpand(task.TaskId);
        }
        public override void PreClose() { Find.Targeter.StopTargeting(); base.PreClose(); }
    }
}
