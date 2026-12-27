using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Landing;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 一键生成可手动试飞的 3×3 测试船：PFL 地板/foundation、锚、控制核心、6 面墙、屋顶、1 个 colonist。
    /// 不自动起飞、不清场，留给玩家点锚的「起飞（P3b）」。
    /// </summary>
    public static class TakeoffTestShipSpawner
    {
        public static void Spawn()
        {
            Map? map = Find.CurrentMap;
            if (map == null) { Messages.Message("当前没有地图。", MessageTypeDefOf.RejectInput, false); return; }
            var registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            TerrainDef? shipFloor = DefDatabase<TerrainDef>.GetNamed("PFL_ShipFloor");
            if (registry == null || shipFloor == null)
            {
                Messages.Message("registry 或 PFL_ShipFloor 缺失。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            CellRect rect = FindClearRect(map, 3, 3, registry);
            if (rect.IsEmpty)
            {
                Messages.Message("找不到 3×3 空地。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            var snapshots = new List<LandingCellTerrainSnapshot>();
            foreach (IntVec3 c in rect.Cells)
            {
                snapshots.Add(Snapshot(map, c));
                map.terrainGrid.SetTerrain(c, shipFloor);
                map.terrainGrid.SetFoundation(c, shipFloor);
            }
            foreach (IntVec3 c in rect.Cells) map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);

            ShipRecord record = registry.CreateShip(map, Faction.OfPlayer.loadID, "测试船", Color.white);
            Area_Ship? area = registry.GetArea(record);
            if (area == null)
            {
                Messages.Message("测试船 Area 创建失败。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            foreach (IntVec3 c in rect.Cells) area.ApplyCellFromRegistry(c, true);
            registry.MarkDirty(map);

            IntVec3 anchorCell = rect.Min;
            IntVec3 coreCell = new IntVec3(rect.maxX, 0, rect.maxZ);
            var anchor = (Building_ShipAnchor)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("PFL_ShipAnchor"));
            anchor.SetFaction(Faction.OfPlayer);
            anchor.CraftId = record.CraftId;
            GenSpawn.Spawn(anchor, anchorCell, map);
            var core = (Building_ShipControlCore)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("PFL_ShipControlCore"));
            core.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(core, coreCell, map);

            foreach (IntVec3 c in rect.EdgeCells)
            {
                if (c == anchorCell || c == coreCell) continue;
                var wall = (Building)ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                wall.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(wall, c, map);
            }
            Pawn pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
            GenSpawn.Spawn(pawn, rect.CenterCell, map);

            var records = map.GetComponent<LandingMapRecords>();
            if (records == null) { records = new LandingMapRecords(map); map.components.Add(records); }
            records.Record(new LandingVesselRecord
            {
                CraftId = record.CraftId,
                HullMassKg = 1000.0,
                OriginalTerrain = snapshots,
                VirtualPropulsion = new LandingVirtualPropulsionData
                {
                    HasVirtualPropulsion = true, Ve = 3000f, MassFlow = 10f,
                    FuelMass = 100f, FuelCapacity = 100f, PropellantDefName = "PF_Propellant_Hydrogen"
                }
            });

            Messages.Message($"测试船已生成：craft #{record.CraftId}，锚在 {anchorCell}。点锚的「起飞（P3b）」试飞。",
                MessageTypeDefOf.TaskCompletion, false);
            Log.Message($"[PFL TestShip] craft={record.CraftId} area={area.ID} anchor={anchorCell} core={coreCell} rect={rect}");
        }

        private static CellRect FindClearRect(Map map, int w, int h, GameComponent_ShipRegistry registry)
        {
            for (int r = 0; r < 30; r++)
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                        var rect = new CellRect(map.Center.x + dx, map.Center.z + dz, w, h);
                        bool ok = true;
                        foreach (IntVec3 c in rect.Cells)
                        {
                            if (!c.InBounds(map) || !c.Standable(map) || c.GetFirstBuilding(map) != null ||
                                c.GetFirstItem(map) != null || c.GetFirstPawn(map) != null ||
                                map.terrainGrid.UnderTerrainAt(c) != null ||
                                registry.GetShipAt(map, c) != null ||
                                map.zoneManager.AllZones.Any(z => z.Cells.Contains(c)) ||
                                map.haulDestinationManager.SlotGroupAt(c) != null) { ok = false; break; }
                        }
                        if (ok) return rect;
                    }
            return CellRect.Empty;
        }

        private static LandingCellTerrainSnapshot Snapshot(Map map, IntVec3 cell) => new LandingCellTerrainSnapshot
        {
            Cell = cell,
            FoundationDefName = map.terrainGrid.FoundationAt(cell)?.defName ?? "",
            TerrainDefName = map.terrainGrid.TerrainAt(cell)?.defName ?? "",
            RoofDefName = map.roofGrid.RoofAt(cell)?.defName ?? ""
        };
    }
}
