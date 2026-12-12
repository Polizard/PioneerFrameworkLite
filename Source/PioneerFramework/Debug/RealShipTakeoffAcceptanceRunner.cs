using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Celestial;
using PioneerFramework.Landing;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// P3d 真实船验收：3×3 船格 + PFL 地板/foundation + 四周墙 + 屋顶 + pawn + 锚/控制核心，
    /// 跑一次完整起飞，断言内容/屋顶/pawn 到达新图、源图恢复自然地形，且不碰殖民地地图。
    /// </summary>
    public static class RealShipTakeoffAcceptanceRunner
    {
        private const string Category = "00 验收";

        public static void Run()
        {
            PflTestKit.Begin("P3d 真实船起飞（3×3/墙/屋顶/pawn/foundation）", Category);
            Map? map = Find.CurrentMap;
            if (map == null) { PflTestKit.Unchecked("前置", "当前没有地图"); return; }

            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            TerrainDef? shipFloor = DefDatabase<TerrainDef>.GetNamed("PFL_ShipFloor");
            if (registry == null || sg == null || shipFloor == null)
            {
                PflTestKit.Unchecked("前置", "registry/SpaceGameComp/PFL_ShipFloor 缺失");
                return;
            }

            CellRect rect = FindClearRect(map, 3, 3, registry);
            if (rect.IsEmpty) { PflTestKit.Check(PflTestKit.Kind.Value, false, "前置：3×3 空地", "none"); return; }

            ShipRecord? record = null;
            Area_Ship? area = null;
            Building_ShipAnchor? anchor = null;
            Building_ShipControlCore? core = null;
            LandingVesselRecord? vessel = null;
            LandingMapRecords? records = null;
            Pawn? pawn = null;
            var walls = new List<Building>();
            int groupId = -1;
            try
            {
                TerrainDef originalTerrain = map.terrainGrid.TerrainAt(rect.CenterCell);
                var snapshots = new List<LandingCellTerrainSnapshot>();
                foreach (IntVec3 c in rect.Cells)
                {
                    snapshots.Add(Snapshot(map, c));
                    map.terrainGrid.SetTerrain(c, shipFloor);
                    map.terrainGrid.SetFoundation(c, shipFloor);
                }
                foreach (IntVec3 c in rect.EdgeCells) map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
                map.roofGrid.SetRoof(rect.CenterCell, RoofDefOf.RoofConstructed);

                record = registry.CreateShip(map, Faction.OfPlayer.loadID, "P3d 真实船", Color.white);
                area = registry.GetArea(record);
                if (area == null) { PflTestKit.Check(PflTestKit.Kind.Value, false, "Area_Ship 已建", "null"); return; }
                foreach (IntVec3 c in rect.Cells) area.ApplyCellFromRegistry(c, true);
                registry.MarkDirty(map);

                anchor = (Building_ShipAnchor)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("PFL_ShipAnchor"));
                anchor.SetFaction(Faction.OfPlayer);
                anchor.CraftId = record.CraftId;
                GenSpawn.Spawn(anchor, rect.Min, map);
                core = (Building_ShipControlCore)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("PFL_ShipControlCore"));
                core.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(core, new IntVec3(rect.maxX, 0, rect.maxZ), map);

                foreach (IntVec3 c in rect.EdgeCells)
                {
                    if (c == rect.Min || c == new IntVec3(rect.maxX, 0, rect.maxZ)) continue;
                    var wall = (Building)ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
                    wall.SetFaction(Faction.OfPlayer);
                    GenSpawn.Spawn(wall, c, map);
                    walls.Add(wall);
                }
                pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                GenSpawn.Spawn(pawn, rect.CenterCell, map);

                records = map.GetComponent<LandingMapRecords>();
                if (records == null) { records = new LandingMapRecords(map); map.components.Add(records); }
                vessel = new LandingVesselRecord
                {
                    CraftId = record.CraftId,
                    HullMassKg = 1000.0,
                    OriginalTerrain = snapshots,
                    VirtualPropulsion = new LandingVirtualPropulsionData
                    {
                        HasVirtualPropulsion = true, Ve = 3000f, MassFlow = 10f,
                        FuelMass = 100f, FuelCapacity = 100f, PropellantDefName = "PF_Propellant_Hydrogen"
                    }
                };
                records.Record(vessel);

                bool launched = ShipTakeoffService.TryLaunchToPocket(map, record, out TakeoffReport report);
                PflTestKit.Check(PflTestKit.Kind.Invariant, launched, "真实船起飞成功", report.Describe());
                groupId = report.LaunchedGroupId;
                Map? pocket = report.PocketMapId >= 0 ? Find.Maps.FirstOrDefault(m => m.uniqueID == report.PocketMapId) : null;
                PflTestKit.Check(PflTestKit.Kind.Invariant, pocket != null, "新口袋图存在", "pocket=" + (pocket?.uniqueID ?? -1));
                if (pocket != null)
                {
                    IntVec3 origin = rect.Min;
                    IntVec3 center = new IntVec3(rect.CenterCell.x - origin.x, 0, rect.CenterCell.z - origin.z);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, pocket.mapPawns.AllPawnsSpawned.Contains(pawn),
                        "pawn 已到新图", pawn == null ? "null" : pawn.Spawned ? "spawned" : "despawned");
                    int wallsArrived = walls.Count(w => w.Spawned && w.Map == pocket);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, wallsArrived == walls.Count,
                        "墙已到新图", wallsArrived + "/" + walls.Count);
                    PflTestKit.Check(PflTestKit.Kind.Invariant,
                        pocket.roofGrid.RoofAt(center) == RoofDefOf.RoofConstructed,
                        "屋顶已到新图", pocket.roofGrid.RoofAt(center)?.defName ?? "null");
                    PflTestKit.Check(PflTestKit.Kind.Invariant,
                        pocket.terrainGrid.FoundationAt(center) == shipFloor,
                        "新图 foundation = PFL_ShipFloor", pocket.terrainGrid.FoundationAt(center)?.defName ?? "null");
                }
                PflTestKit.Check(PflTestKit.Kind.Invariant,
                    map.terrainGrid.TerrainAt(rect.CenterCell) == originalTerrain,
                    "源图自然地形已恢复", map.terrainGrid.TerrainAt(rect.CenterCell) + " vs " + originalTerrain);
                PflTestKit.Check(PflTestKit.Kind.Invariant, Find.Maps.Contains(map), "殖民地地图仍存在", "map alive");
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Value, false, "P3d 未抛异常", e.GetType().Name + "：" + e.Message);
            }
            finally
            {
                if (groupId >= 0 && sg.GetGroupById(groupId) != null) sg.DestroyGroup(groupId, "p3d-acceptance");
                if (pawn != null && pawn.Spawned && pawn.Map == map) pawn.Destroy();
                foreach (Building wall in walls) if (wall.Spawned && wall.Map == map) wall.Destroy();
                if (records != null && vessel != null) records.Records.Remove(vessel);
                if (record != null && registry.GetRecord(record.CraftId) != null) registry.DeleteShip(record);
                PflTestKit.End();
            }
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
                                registry.GetShipAt(map, c) != null) { ok = false; break; }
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
