using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P2-2：把地块涂进选中船的 <see cref="Area_Ship"/>。D15 地板 + D13/D14 抢占判据由
    /// <see cref="GameComponent_ShipRegistry.CanAssignCell"/> 决定；玩家→玩家船格走一次确认框。
    /// </summary>
    public sealed class Designator_ShipPaint : Designator_Cells
    {
        public static Area_Ship? SelectedShip;

        public Designator_ShipPaint()
        {
            defaultLabel = "PFL_ShipPaint".Translate();
            defaultDesc = "PFL_ShipPaintDesc".Translate();
            icon = ContentFinder<Texture2D>.Get("UI/Designators/AreaAllowedExpand");
            soundDragSustain = SoundDefOf.Designate_DragAreaAdd;
            soundDragChanged = SoundDefOf.Designate_DragZone_Changed;
            soundSucceeded = SoundDefOf.Designate_ZoneAdd_AllowedArea;
            useMouseIcon = true;
        }

        public override DrawStyleCategoryDef DrawStyleCategory => DrawStyleCategoryDefOf.Areas;

        /// <summary>
        /// 活动区同款：选中设计器时把选中船 Area 标为可见。
        /// `Map.MapUpdate` 每帧调 `AreaManager.AreaManagerUpdate → Area.AreaUpdate`，只有 `MarkForDraw` 过的 Area 才画。
        /// </summary>
        public override void SelectedUpdate()
        {
            GenUI.RenderMouseoverBracket();
            Area_Ship? ship = SelectedShip;
            Map? map = Map;
            if (ship != null && map != null && ship.Map == map && Find.WindowStack.FloatMenu == null)
                ship.MarkForDraw();
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c)
        {
            if (SelectedShip == null) return new AcceptanceReport("PFL_ShipNoSelection".Translate());
            Map? map = Map;
            if (map == null) return new AcceptanceReport("PFL_ShipNoMap".Translate());
            if (SelectedShip.Map != map) return new AcceptanceReport("PFL_ShipWrongMap".Translate());
            if (!c.InBounds(map)) return false;

            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null) return new AcceptanceReport("PFL_ShipRegistryMissing".Translate());
            TerrainDef terrain = map.terrainGrid.TerrainAt(c);
            if (!ShipFloorRule.IsShipFloor(terrain)) return new AcceptanceReport("PFL_ShipInvalidFloor".Translate());

            ShipCellResult result = registry.CanAssignCell(SelectedShip, c, true, terrain, out string reason);
            return result switch
            {
                ShipCellResult.Assigned => true,
                ShipCellResult.NoChange => true,
                ShipCellResult.NeedsConfirmation => true,
                _ => new AcceptanceReport(reason)
            };
        }

        public override void DesignateSingleCell(IntVec3 c) => DesignateMultiCell(new[] { c });

        public override void DesignateMultiCell(IEnumerable<IntVec3> cells)
        {
            if (SelectedShip == null)
            {
                Messages.Message("PFL_ShipNoSelection".Translate(), MessageTypeDefOf.RejectInput, false);
                Finalize(false);
                return;
            }
            Area_Ship target = SelectedShip;

            var assign = new List<IntVec3>();
            var steal = new List<IntVec3>();
            int rejected = 0;
            foreach (IntVec3 c in cells)
            {
                if (!CanDesignateCell(c).Accepted)
                {
                    rejected++;
                    continue;
                }
                GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
                if (registry == null) { rejected++; continue; }
                ShipCellResult result = registry.CanAssignCell(target, c, true, Map.terrainGrid.TerrainAt(c), out _);
                if (result == ShipCellResult.NeedsConfirmation) steal.Add(c);
                else assign.Add(c);
            }

            if (assign.Count == 0 && steal.Count == 0)
            {
                Messages.Message(rejected > 0 ? "PFL_ShipPaintRejected".Translate(rejected) : "PFL_ShipNoCells".Translate(),
                    MessageTypeDefOf.RejectInput, false);
                Finalize(false);
                return;
            }

            if (steal.Count > 0)
            {
                string text = "PFL_ShipStealConfirm".Translate(steal.Count, target.Label);
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text,
                    () => ApplyCells(target, assign, steal),
                    title: "PFL_ShipPaint".Translate()));
                return;
            }

            ApplyCells(target, assign, steal);
        }

        private void ApplyCells(Area_Ship ship, List<IntVec3> assign, List<IntVec3> steal)
        {
            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null)
            {
                Finalize(false);
                return;
            }

            int applied = 0;
            int stolen = 0;
            int rejected = 0;
            Map map = ship.Map;
            for (int i = 0; i < assign.Count; i++)
            {
                IntVec3 c = assign[i];
                ShipCellResult result = registry.TryAssignCell(ship, c, true, map.terrainGrid.TerrainAt(c), out _);
                if (result == ShipCellResult.Assigned) applied++;
                else if (result != ShipCellResult.NoChange) rejected++;
            }
            for (int i = 0; i < steal.Count; i++)
            {
                IntVec3 c = steal[i];
                if (registry.TryTransferCell(ship, c, map.terrainGrid.TerrainAt(c), out _)) stolen++;
                else rejected++;
            }

            if (applied > 0 || stolen > 0)
                Messages.Message("PFL_ShipPaintApplied".Translate(applied, stolen), MessageTypeDefOf.PositiveEvent, false);
            if (rejected > 0)
                Messages.Message("PFL_ShipPaintRejected".Translate(rejected), MessageTypeDefOf.RejectInput, false);
            Finalize(applied > 0 || stolen > 0);
        }
    }

    /// <summary>P2-2：从选中船擦除船格。</summary>
    public sealed class Designator_ShipErase : Designator_Cells
    {
        public Designator_ShipErase()
        {
            defaultLabel = "PFL_ShipErase".Translate();
            defaultDesc = "PFL_ShipEraseDesc".Translate();
            icon = ContentFinder<Texture2D>.Get("UI/Designators/AreaAllowedClear");
            soundDragSustain = SoundDefOf.Designate_DragAreaDelete;
            soundDragChanged = null;
            soundSucceeded = SoundDefOf.Designate_ZoneDelete;
            useMouseIcon = true;
        }

        public override DrawStyleCategoryDef DrawStyleCategory => DrawStyleCategoryDefOf.Areas;

        public override void SelectedUpdate()
        {
            GenUI.RenderMouseoverBracket();
            Area_Ship? ship = Designator_ShipPaint.SelectedShip;
            Map? map = Map;
            if (ship != null && map != null && ship.Map == map && Find.WindowStack.FloatMenu == null)
                ship.MarkForDraw();
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c)
        {
            Area_Ship? ship = Designator_ShipPaint.SelectedShip;
            if (ship == null) return new AcceptanceReport("PFL_ShipNoSelection".Translate());
            Map? map = Map;
            if (map == null) return new AcceptanceReport("PFL_ShipNoMap".Translate());
            if (ship.Map != map) return new AcceptanceReport("PFL_ShipWrongMap".Translate());
            if (!c.InBounds(map)) return false;
            return ship.InnerGrid[c] ? true : new AcceptanceReport("PFL_ShipEraseNotOwned".Translate());
        }

        public override void DesignateSingleCell(IntVec3 c) => DesignateMultiCell(new[] { c });

        public override void DesignateMultiCell(IEnumerable<IntVec3> cells)
        {
            Area_Ship? ship = Designator_ShipPaint.SelectedShip;
            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (ship == null || registry == null)
            {
                Messages.Message("PFL_ShipNoSelection".Translate(), MessageTypeDefOf.RejectInput, false);
                Finalize(false);
                return;
            }

            int erased = 0;
            int rejected = 0;
            foreach (IntVec3 c in cells)
            {
                if (!CanDesignateCell(c).Accepted) { rejected++; continue; }
                ShipCellResult result = registry.TryAssignCell(ship, c, false, null, out _);
                if (result == ShipCellResult.Cleared || result == ShipCellResult.NoChange) erased++;
                else rejected++;
            }

            if (erased > 0) Messages.Message("PFL_ShipErased".Translate(erased), MessageTypeDefOf.PositiveEvent, false);
            if (rejected > 0) Messages.Message("PFL_ShipEraseRejected".Translate(rejected), MessageTypeDefOf.RejectInput, false);
            Finalize(erased > 0);
        }
    }
}
