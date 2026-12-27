using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P2-3b：玩家船落地时，把落位足迹变成真正的 <see cref="Area_Ship"/>，并把足迹内未绑定的锚绑到这条船。
    /// 落位足迹已经由 <see cref="LandingFootprintService.Validate"/> + `ShipSurfaceTransfer` 验证过；
    /// 这里不再套 D15 涂刷判据（落位是权威），但**搬东西之前**先查 D13：目标格不能属于别的船。
    /// </summary>
    public static class LandingShipAreaService
    {
        /// <summary>转移前调用：目标足迹里不能有别的船的 Area。返回 false 时不搬任何东西。</summary>
        public static bool ValidatePlacement(LandingTaskData task, Map target, IntVec3 center,
            LandingFootprint footprint, out LandingReport report)
        {
            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null)
            {
                report = LandingReport.Reject("PFL_LandingExecutionError", "Ship registry missing.");
                return false;
            }
            foreach (IntVec3 c in footprint.TargetCells(center))
            {
                Area_Ship? owner = registry.GetShipAt(target, c);
                if (owner != null && owner.CraftId != task.ShipCraftId)
                {
                    report = LandingReport.Reject("PFL_LandingPlacementBlocked",
                        $"目标格 {c} 已属于船 #{owner.CraftId}。");
                    return false;
                }
            }
            report = LandingReport.Ok();
            return true;
        }

        /// <summary>转移成功后调用：建/扩 ShipRecord + Area_Ship，并把足迹内未绑定的锚绑上。</summary>
        public static void EnsureArea(LandingTaskData task, Map target, IntVec3 center, LandingFootprint footprint)
        {
            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null)
            {
                Log.Error("[PFL LandingArea] GameComponent_ShipRegistry is missing; landed ship area was not created.");
                return;
            }

            ShipRecord? record;
            if (task.ShipCraftId >= 0)
            {
                record = registry.GetRecord(task.ShipCraftId);
                if (record == null)
                {
                    Log.Error($"[PFL LandingArea] Task {task.TaskId} references missing ship #{task.ShipCraftId}; area not created.");
                    return;
                }
            }
            else
            {
                record = registry.CreateShip(target, Faction.OfPlayer.loadID,
                    "着陆船 " + task.TaskId, Color.white);
                task.ShipCraftId = record.CraftId;
            }
            Area_Ship? area = registry.GetArea(record);
            if (area == null)
            {
                Log.Error($"[PFL LandingArea] Ship #{record.CraftId} has no Area_Ship on map {target.uniqueID}.");
                return;
            }

            foreach (IntVec3 c in footprint.TargetCells(center))
            {
                if (area.InnerGrid[c]) continue;
                area.ApplyCellFromRegistry(c, true);
            }
            registry.MarkDirty(target);

            foreach (IntVec3 c in footprint.TargetCells(center))
            {
                Building? building = c.GetFirstBuilding(target);
                if (building is Building_ShipAnchor anchor && anchor.CraftId < 0)
                    anchor.CraftId = record.CraftId;
            }
        }
    }
}
