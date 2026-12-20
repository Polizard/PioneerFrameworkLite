using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P3b-2c：起飞反向搬运时，把源 Area 里的**活动区/存储区/种植区**复制到新口袋图。
    /// 不复制 <see cref="Area_Ship"/>（它是船格归属，不随船进新图）；不碰 Thing/Pawn（那部分由 ShipSurfaceTransfer 搬）。
    /// </summary>
    public sealed class TakeoffMapStateTransfer : IShipSurfaceTransferParticipant
    {
        private readonly Map source, target;
        private readonly ShipSurfaceTransferLayout layout;
        private readonly List<(Area area, List<IntVec3> cells)> sourceAreas = new();
        private readonly List<(Zone zone, List<IntVec3> cells)> sourceZones = new();
        private readonly List<Area> createdAreas = new();
        private readonly List<Zone> createdZones = new();
        private readonly List<(Area area, IntVec3 cell, bool before)> modifiedAreas = new();

        public TakeoffMapStateTransfer(Map source, Map target, ShipSurfaceTransferLayout layout)
        {
            this.source = source;
            this.target = target;
            this.layout = layout;
        }

        public void Capture()
        {
            var selected = layout.SourceCells.ToHashSet();
            foreach (Area area in source.areaManager.AllAreas)
            {
                if (area is Area_Ship) continue;
                var cells = area.ActiveCells.Where(selected.Contains).ToList();
                if (cells.Count > 0) sourceAreas.Add((area, cells));
            }
            foreach (Zone zone in source.zoneManager.AllZones)
            {
                var cells = zone.Cells.Where(selected.Contains).ToList();
                if (cells.Count == 0) continue;
                if (zone is not Zone_Stockpile && zone is not Zone_Growing)
                    throw new InvalidOperationException("Unsupported takeoff zone: " + zone.GetType().FullName);
                sourceZones.Add((zone, cells));
            }
        }

        public void Apply()
        {
            foreach (var entry in sourceAreas)
            {
                Area destination;
                if (entry.area is Area_Allowed allowed)
                {
                    if (!target.areaManager.TryMakeNewAllowed(out var copy))
                        throw new InvalidOperationException("Target allowed-area limit reached.");
                    copy.SetLabel(allowed.Label);
                    copy.SetColor(allowed.Color);
                    createdAreas.Add(copy);
                    destination = copy;
                }
                else
                {
                    destination = target.areaManager.AllAreas.FirstOrDefault(a => a.GetType() == entry.area.GetType())
                        ?? throw new InvalidOperationException("Missing target area: " + entry.area.GetType().Name);
                }
                foreach (IntVec3 cell in entry.cells)
                {
                    IntVec3 to = layout.MapCell(cell);
                    modifiedAreas.Add((destination, to, destination[to]));
                    destination[to] = true;
                }
            }

            foreach (var entry in sourceZones)
            {
                Zone copy;
                if (entry.zone is Zone_Stockpile stock)
                {
                    var created = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, target.zoneManager);
                    created.settings.CopyFrom(stock.settings);
                    copy = created;
                }
                else
                {
                    var created = new Zone_Growing(target.zoneManager);
                    created.SetPlantDefToGrow(((Zone_Growing)entry.zone).GetPlantDefToGrow());
                    copy = created;
                }
                copy.RenamableLabel = entry.zone.label;
                createdZones.Add(copy);
                target.zoneManager.RegisterZone(copy);
                foreach (IntVec3 cell in entry.cells) copy.AddCell(layout.MapCell(cell));
            }
        }

        public void Verify()
        {
            foreach (var entry in sourceZones)
                if (entry.cells.Any(c => !target.zoneManager.AllZones.Any(z => z.Cells.Contains(layout.MapCell(c)))))
                    throw new InvalidOperationException("Takeoff zone did not arrive.");
        }

        public void Rollback()
        {
            foreach (var entry in modifiedAreas) entry.area[entry.cell] = entry.before;
            foreach (Zone zone in createdZones)
                if (target.zoneManager.AllZones.Contains(zone)) zone.Delete(false);
            foreach (Area area in createdAreas) area.Delete();
        }
    }
}
