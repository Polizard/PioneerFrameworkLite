using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using PioneerFramework.Landing;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// P3a 一键验收：在当前地图上临时建船 Area + 锚 + 控制核心 + LandingVesselRecord，
    /// 跑 <see cref="ShipTakeoffService.Evaluate"/>，断言硬门槛通过，然后清场。
    /// **不实际起飞**（P3b）；不会碰玩家已有船。
    /// </summary>
    public static class TakeoffAcceptanceRunner
    {
        private const string Category = "00 验收";

        public static void Run()
        {
            PflTestKit.Begin("P3a/P3b 起飞（Area/锚/控制核心/记录/实际起飞）", Category);
            Map? map = Find.CurrentMap;
            if (map == null) { PflTestKit.Unchecked("前置", "当前没有地图"); return; }

            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null) { PflTestKit.Unchecked("前置", "GameComponent_ShipRegistry 未注册"); return; }

            ShipRecord? record = null;
            Area_Ship? area = null;
            Building_ShipAnchor? anchor = null;
            Building_ShipControlCore? core = null;
            LandingMapRecords? records = null;
            LandingVesselRecord? vessel = null;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            int launchedGroupId = -1;
            Zone_Stockpile? stockpile = null;
            Area_Allowed? allowed = null;
            ShipRecord? secondShip = null;
            Area_Ship? secondArea = null;
            IntVec3 cellD = IntVec3.Invalid;
            IntVec3 cellE = IntVec3.Invalid;
            try
            {
                IntVec3 cellA = FindFreeCell(map);
                IntVec3 cellB = FindFreeCell(map, cellA);
                IntVec3 cellC = FindFreeCell(map, cellA, cellB);
                if (cellA == IntVec3.Invalid || cellB == IntVec3.Invalid || cellC == IntVec3.Invalid)
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, false, "前置：找到三个空地板格", "none");
                    return;
                }

                record = registry.CreateShip(map, Faction.OfPlayer.loadID, "P3a 验收船", Color.white);
                area = registry.GetArea(record);
                if (area == null) { PflTestKit.Check(PflTestKit.Kind.Value, false, "Area_Ship 已建", "null"); return; }
                area.ApplyCellFromRegistry(cellA, true);
                area.ApplyCellFromRegistry(cellB, true);
                area.ApplyCellFromRegistry(cellC, true);
                registry.MarkDirty(map);

                stockpile = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager);
                map.zoneManager.RegisterZone(stockpile);
                stockpile.AddCell(cellC);

                if (map.areaManager.TryMakeNewAllowed(out Area_Allowed createdAllowed))
                {
                    allowed = createdAllowed;
                    allowed.SetLabel("P3b-2c 验收活动区");
                    allowed[cellC] = true;
                }
                else
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, false, "前置：活动区可建", "TryMakeNewAllowed=false");
                }

                cellD = FindFreeCell(map, cellA, cellB, cellC);
                if (cellD == IntVec3.Invalid)
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, false, "前置：找到第二艘船的空格", "none");
                    return;
                }
                TerrainDef shipFloor = DefDatabase<TerrainDef>.GetNamed("PFL_ShipFloor");
                if (shipFloor == null)
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, false, "前置：PFL_ShipFloor 存在", "null");
                    return;
                }
                var originalTerrain = new List<LandingCellTerrainSnapshot>
                {
                    Snapshot(map, cellA), Snapshot(map, cellB), Snapshot(map, cellC)
                };
                map.terrainGrid.SetTerrain(cellA, shipFloor);
                map.terrainGrid.SetTerrain(cellB, shipFloor);
                map.terrainGrid.SetTerrain(cellC, shipFloor);
                map.terrainGrid.SetTerrain(cellD, shipFloor);
                cellE = FindFreeCell(map, cellA, cellB, cellC, cellD);
                if (cellE == IntVec3.Invalid)
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, false, "前置：找到跨边界 zone 的外格", "none");
                    return;
                }
                stockpile.AddCell(cellE);   // 跨 Area 边界：裁切后只剩这一格
                secondShip = registry.CreateShip(map, Faction.OfPlayer.loadID, "P3b-2c 第二艘", Color.white);
                secondArea = registry.GetArea(secondShip);
                if (secondArea == null)
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, false, "前置：第二艘 Area_Ship 已建", "null");
                    return;
                }
                secondArea.ApplyCellFromRegistry(cellD, true);
                registry.MarkDirty(map);

                ThingDef anchorDef = DefDatabase<ThingDef>.GetNamed("PFL_ShipAnchor");
                ThingDef coreDef = DefDatabase<ThingDef>.GetNamed("PFL_ShipControlCore");
                if (anchorDef == null || coreDef == null)
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, false, "锚/控制核心 Def 存在", "PFL_ShipAnchor/PFL_ShipControlCore");
                    return;
                }

                anchor = (Building_ShipAnchor)ThingMaker.MakeThing(anchorDef);
                anchor.SetFaction(Faction.OfPlayer);
                anchor.CraftId = record.CraftId;
                GenSpawn.Spawn(anchor, cellA, map);
                core = SpawnCore(coreDef, cellB, map);

                records = map.GetComponent<LandingMapRecords>();
                if (records == null) { records = new LandingMapRecords(map); map.components.Add(records); }
                vessel = new LandingVesselRecord
                {
                    CraftId = record.CraftId,
                    HullMassKg = 1000.0,
                    OriginalTerrain = originalTerrain,
                    VirtualPropulsion = new LandingVirtualPropulsionData
                    {
                        HasVirtualPropulsion = true,
                        Ve = 3000f,
                        MassFlow = 10f,
                        FuelMass = 100f,
                        FuelCapacity = 100f,
                        PropellantDefName = "PF_Propellant_Hydrogen"
                    }
                };
                records.Record(vessel);

                TakeoffReport report = ShipTakeoffService.Evaluate(map, record);
                PflTestKit.Check(PflTestKit.Kind.Invariant, report.CanLaunch,
                    "硬门槛全部通过（锚/控制核心/记录/质量/燃料/推力/TWR）",
                    report.CanLaunch ? "CanLaunch=true" : string.Join("｜", report.HardBlocks));

                core.Destroy();
                TakeoffReport noCore = ShipTakeoffService.Evaluate(map, record);
                PflTestKit.Check(PflTestKit.Kind.Invariant, !noCore.CanLaunch && HasBlock(noCore, "控制核心"),
                    "去掉控制核心 ⇒ 硬拒", Join(noCore));
                core = SpawnCore(coreDef, cellB, map);

                vessel.VirtualPropulsion.FuelMass = 0f;
                TakeoffReport noFuel = ShipTakeoffService.Evaluate(map, record);
                PflTestKit.Check(PflTestKit.Kind.Invariant, !noFuel.CanLaunch && HasBlock(noFuel, "燃料"),
                    "燃料归零 ⇒ 硬拒", Join(noFuel));
                vessel.VirtualPropulsion.FuelMass = 100f;

                vessel.VirtualPropulsion.Ve = 100f;
                TakeoffReport weak = ShipTakeoffService.Evaluate(map, record);
                PflTestKit.Check(PflTestKit.Kind.Invariant, !weak.CanLaunch && HasBlock(weak, "推重比"),
                    "推重比 < 1 ⇒ 硬拒", Join(weak));
                vessel.VirtualPropulsion.Ve = 3000f;

                anchor.CraftId = -1;
                TakeoffReport noAnchor = ShipTakeoffService.Evaluate(map, record);
                PflTestKit.Check(PflTestKit.Kind.Invariant, !noAnchor.CanLaunch && HasBlock(noAnchor, "锚"),
                    "锚未绑定本船 ⇒ 硬拒", Join(noAnchor));
                anchor.CraftId = record.CraftId;

                if (sg == null)
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, false, "实际起飞", "SpaceGameComp 未加载");
                }
                else
                {
                    bool launched = ShipTakeoffService.TryLaunch(map, record, out TakeoffReport launch);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, launched, "实际起飞成功", Join(launch));
                    launchedGroupId = launch.LaunchedGroupId;
                    SpaceEntityGroup? group = launchedGroupId >= 0 ? sg.GetGroupById(launchedGroupId) : null;
                    PflTestKit.Check(PflTestKit.Kind.Invariant, group != null, "起飞 group 存在", "groupId=" + launchedGroupId);
                    if (group != null)
                    {
                        var ids = group.GetEntityIds();
                        SpaceEntity? entity = ids.Count == 1 ? sg.GetEntityById(ids.First()) : null;
                        bool singlePart = entity != null && entity.Parts.Count == 1;
                        PflTestKit.Check(PflTestKit.Kind.Invariant, singlePart, "单 entity × 单 part",
                            entity == null ? "entity=null" : "parts=" + entity.Parts.Count);
                        if (singlePart)
                        {
                            SpacePart part = entity!.Parts[0];
                            var hull = part.GetComponent<HullMassComponent>();
                            PflTestKit.Check(PflTestKit.Kind.Invariant,
                                hull != null && Math.Abs(hull.mass - 1000f) < 0.1f,
                                "HullMass 已挂", hull == null ? "null" : hull.mass + " kg");
                            PflTestKit.Check(PflTestKit.Kind.Invariant, entity.propulsion.Count > 0,
                                "虚拟推进已挂", "networks=" + entity.propulsion.Count);
                        }

                        double altitude = AltitudeOf(map, sg, group);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            !double.IsNaN(altitude) && Math.Abs(altitude - ShipTakeoffService.LaunchAltitudeMeters) < 1.0,
                            "出生高度 = 地表上方 100 m", double.IsNaN(altitude) ? "无法算" : altitude.ToString("F2") + " m");
                    }

                    if (launchedGroupId >= 0 && sg.GetGroupById(launchedGroupId) != null)
                    {
                        TakeoffAscentMonitor.Cancel(launchedGroupId);
                        sg.DestroyGroup(launchedGroupId, "takeoff-acceptance-unmap");
                        launchedGroupId = -1;
                    }

                    IntVec3 sourceMin = area.ActiveCells.OrderBy(c => c.z).ThenBy(c => c.x).First();
                    TerrainDef sourceTerrain = map.terrainGrid.TerrainAt(sourceMin);
                    LandingCellTerrainSnapshot minSnapshot = originalTerrain.First(s => s.Cell == sourceMin);
                    TerrainDef originalSourceTerrain = DefDatabase<TerrainDef>.GetNamed(minSnapshot.TerrainDefName);
                    var anchorTarget = new IntVec3(cellA.x - sourceMin.x, 0, cellA.z - sourceMin.z);
                    var coreTarget = new IntVec3(cellB.x - sourceMin.x, 0, cellB.z - sourceMin.z);

                    bool pocketLaunched = ShipTakeoffService.TryLaunchToPocket(map, record, out TakeoffReport pocketReport);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, pocketLaunched, "新口袋图起飞成功", Join(pocketReport));
                    launchedGroupId = pocketReport.LaunchedGroupId;
                    Map? pocket = pocketReport.PocketMapId >= 0
                        ? Find.Maps.FirstOrDefault(m => m.uniqueID == pocketReport.PocketMapId) : null;
                    PflTestKit.Check(PflTestKit.Kind.Invariant,
                        pocket != null && pocket.IsPocketMap && pocket.uniqueID != map.uniqueID,
                        "新口袋图已建且不是殖民地地图",
                        pocket == null ? "pocket=null" : "map=" + pocket.uniqueID + " pocket=" + pocket.IsPocketMap);
                    if (pocket != null)
                    {
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocket.terrainGrid.TerrainAt(IntVec3.Zero) == sourceTerrain,
                            "地形已搬到新图",
                            pocket.terrainGrid.TerrainAt(IntVec3.Zero) + " vs " + sourceTerrain);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocket.terrainGrid.FoundationAt(IntVec3.Zero) == shipFloor,
                            "新图船格 foundation = PFL_ShipFloor",
                            pocket.terrainGrid.FoundationAt(IntVec3.Zero)?.defName ?? "null");
                        TerrainDef? space = DefDatabase<TerrainDef>.GetNamed("Space");
                        var far = new IntVec3(pocket.Size.x - 1, 0, pocket.Size.z - 1);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            space != null && pocket.terrainGrid.TerrainAt(far) == space,
                            "新图非船格 = Space 真空",
                            pocket.terrainGrid.TerrainAt(far)?.defName ?? "null");
                        Building? movedAnchor = anchorTarget.GetFirstBuilding(pocket);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            movedAnchor is Building_ShipAnchor movedShipAnchor && movedShipAnchor.CraftId == record.CraftId,
                            "锚已搬进新图",
                            movedAnchor == null ? "null" : movedAnchor.def.defName);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            coreTarget.GetFirstBuilding(pocket) is Building_ShipControlCore,
                            "控制核心已搬进新图", coreTarget.GetFirstBuilding(pocket)?.def.defName ?? "null");
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            cellA.GetFirstBuilding(map) == null && cellB.GetFirstBuilding(map) == null,
                            "源图锚/控制核心已清",
                            "anchor=" + (cellA.GetFirstBuilding(map)?.def.defName ?? "null"));
                        ShipRecord? movedRecord = registry.GetRecord(record.CraftId);
                        Area_Ship? movedArea = movedRecord != null ? registry.GetArea(movedRecord) : null;
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            ReferenceEquals(movedRecord, record)
                                && movedRecord!.MapId == pocket.uniqueID
                                && movedArea != null && movedArea.Map == pocket
                                && area != null && !map.areaManager.AllAreas.Contains(area)
                                && registry.GetShipAt(map, cellA) == null,
                            "船记录/Area 已迁到新口袋图（源图已清）",
                            movedRecord == null ? "record=null"
                                : $"mapId={movedRecord.MapId}/{pocket.uniqueID} areaMap={(movedArea?.Map?.uniqueID.ToString() ?? "null")}/{pocket.uniqueID} " +
                                  $"oldAreaOnSource={area != null && map.areaManager.AllAreas.Contains(area)} sourceShipAtCellA={registry.GetShipAt(map, cellA)?.CraftId.ToString() ?? "null"}");
                        var zoneTarget = new IntVec3(cellC.x - sourceMin.x, 0, cellC.z - sourceMin.z);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocket.zoneManager.AllZones.Any(z => z is Zone_Stockpile && z.Cells.Contains(zoneTarget)),
                            "存储区已复制到新图", zoneTarget.ToString());
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            !map.zoneManager.AllZones.Any(z => z is Zone_Stockpile && z.Cells.Contains(cellC)),
                            "源图存储区已清", cellC.ToString());
                        Zone_Stockpile? sourceStockpile = map.zoneManager.AllZones
                            .OfType<Zone_Stockpile>().FirstOrDefault(z => z.Cells.Contains(cellE));
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            sourceStockpile != null && !sourceStockpile.Cells.Contains(cellC),
                            "跨边界 zone 裁切", sourceStockpile == null ? "zone lost" : "outside kept");
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            map.terrainGrid.TerrainAt(sourceMin) == originalSourceTerrain,
                            "源图地形已恢复", map.terrainGrid.TerrainAt(sourceMin) + " vs " + originalSourceTerrain);
                        if (allowed != null)
                        {
                            PflTestKit.Check(PflTestKit.Kind.Invariant, !allowed[cellC],
                                "源活动区格已清", cellC.ToString());
                            var allowedTarget = new IntVec3(cellC.x - sourceMin.x, 0, cellC.z - sourceMin.z);
                            PflTestKit.Check(PflTestKit.Kind.Invariant,
                                pocket.areaManager.AllAreas.OfType<Area_Allowed>().Any(a => a[allowedTarget]),
                                "活动区已复制到新图", allowedTarget.ToString());
                        }
                        if (secondShip != null && secondArea != null)
                        {
                            PflTestKit.Check(PflTestKit.Kind.Invariant,
                                registry.GetRecord(secondShip.CraftId) != null && secondArea[cellD],
                                "多船：第二艘未受影响",
                                "craftId=" + secondShip.CraftId + " cell=" + cellD);
                        }
                    }
                    SpaceEntityGroup? pocketGroup = launchedGroupId >= 0 ? sg.GetGroupById(launchedGroupId) : null;
                    PflTestKit.Check(PflTestKit.Kind.Invariant, pocketGroup != null, "新图起飞 group 存在", "groupId=" + launchedGroupId);
                    if (pocketGroup != null && pocket != null)
                    {
                        var pocketIds = pocketGroup.GetEntityIds();
                        SpaceEntity? pocketEntity = pocketIds.Count == 1 ? sg.GetEntityById(pocketIds.First()) : null;
                        SpacePart? pocketPart = pocketEntity != null && pocketEntity.Parts.Count == 1 ? pocketEntity.Parts[0] : null;
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocketPart != null && pocketPart.linkedMapId == pocket.uniqueID,
                            "part.linkedMapId = 新口袋图",
                            pocketPart == null ? "part=null" : "linked=" + pocketPart.linkedMapId);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            VoxelShipSource.TryGetMapHullPart(pocketGroup, sg, out _, out SpacePart pocketHull) && pocketHull == pocketPart,
                            "VoxelShipSource 识别新图 Mappart", "TryGetMapHullPart");
                        SpaceMapComp? pocketComp = pocket.GetComponent<SpaceMapComp>();
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocketComp != null && pocketEntity != null && pocketPart != null
                                && pocketComp.ownerEntityId == pocketEntity.EntityId
                                && pocketComp.ownerPartId == pocketPart.partId,
                            "Map→Entity/Part 反向绑定（ownerEntityId/ownerPartId）",
                            pocketComp == null || pocketEntity == null || pocketPart == null
                                ? "mapComp/entity/part=null"
                                : $"ownerEntityId={pocketComp.ownerEntityId}/{pocketEntity.EntityId} ownerPartId={pocketComp.ownerPartId}/{pocketPart.partId}");
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocketComp != null && pocketComp.OwnerPart == pocketPart,
                            "Map owner 反查 part（OwnerPart）",
                            pocketComp == null ? "mapComp=null"
                                : pocketComp.OwnerPart == null ? "OwnerPart=null" : "part=" + pocketComp.OwnerPart.partId);
                        HullMassComponent? pocketHullMass = pocketPart?.GetComponent<HullMassComponent>();
                        double expectedHullMass = pocketComp != null ? Math.Max(pocketComp.StructureMassKg, 1.0) : double.NaN;
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocketComp != null && pocketHullMass != null
                                && Math.Abs(pocketHullMass.mass - expectedHullMass) <= Math.Max(1.0, expectedHullMass) * 1e-6,
                            "结构质量写回挂图 part",
                            pocketComp == null || pocketHullMass == null ? "mapComp/hull=null"
                                : $"hull={pocketHullMass.mass:F3} structure={pocketComp.StructureMassKg:F3}");
                        int ownerGroupId = pocketComp != null ? sg.GetEntityById(pocketComp.ownerEntityId)?.GroupId ?? -1 : -1;
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            ownerGroupId == pocketGroup.GroupId,
                            "操舵台入口解析 group（ownerEntityId → Entity.GroupId）",
                            $"ownerGroup={ownerGroupId} group={pocketGroup.GroupId}");
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocketComp != null && pocketComp.Networks.Count > 0,
                            "新图虚拟推进已注册", pocketComp == null ? "mapComp=null" : "networks=" + pocketComp.Networks.Count);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            pocketComp != null && pocketComp.PropulsionEnabled && pocketComp.TotalPropellantMass > 0.0,
                            "新图推进/燃料可读",
                            pocketComp == null ? "mapComp=null"
                                : $"enabled={pocketComp.PropulsionEnabled} fuel={pocketComp.TotalPropellantMass:F1} networks={pocketComp.Networks.Count}");
                        IPropulsionSource? groupSource = sg.GetGroupPropulsionSource(pocketGroup);
                        PflTestKit.Check(PflTestKit.Kind.Invariant,
                            groupSource != null && groupSource.Networks.Count > 0 && groupSource.TotalPropellantMass > 0.0,
                            "group 推进源已解析",
                            groupSource == null ? "null"
                                : $"networks={groupSource.Networks.Count} fuel={groupSource.TotalPropellantMass:F1}");
                        int bodyId = BodyIdOf(map);
                        string reason = "";
                        bool canLand = bodyId >= 0 && sg.TryQuoteLanding(pocketGroup, bodyId, map.Tile,
                            out _, out _, out _, out _, out reason);
                        PflTestKit.Check(PflTestKit.Kind.Invariant, canLand,
                            "起飞后可再入报价", canLand ? "quote ok" : "bodyId=" + bodyId + " reason=" + reason);
                    }
                }
            }
            catch (Exception e)
            {
                PflTestKit.Check(PflTestKit.Kind.Value, false, "P3a 自检未抛异常", e.GetType().Name + "：" + e.Message);
            }
            finally
            {
                // 先删船记录/Area 再销毁口袋图：记录此时可能已迁入口袋图，反过来会打“Area not found”红字。
                if (record != null && registry.GetRecord(record.CraftId) != null) registry.DeleteShip(record);
                if (launchedGroupId >= 0 && sg != null && sg.GetGroupById(launchedGroupId) != null)
                {
                    TakeoffAscentMonitor.Cancel(launchedGroupId);
                    sg.DestroyGroup(launchedGroupId, "takeoff-acceptance");
                }
                // 逐格 RemoveCell 才会 ClearZoneGridCell；直接 DeregisterZone 会留下 stale zoneGrid，
                // 之后在这里生成建筑会触发 “Removing haul destination that isn't registered” 红字。
                if (stockpile != null && map.zoneManager.AllZones.Contains(stockpile))
                    stockpile.Delete(false);
                allowed?.Delete();
                if (secondShip != null && registry.GetRecord(secondShip.CraftId) != null)
                    registry.DeleteShip(secondShip);
                if (records != null && vessel != null) records.Records.Remove(vessel);
                if (anchor != null && !anchor.Destroyed) anchor.Destroy();
                if (core != null && !core.Destroyed) core.Destroy();

                if (record != null)
                {
                    bool cleaned = registry.GetRecord(record.CraftId) == null
                        && (records == null || vessel == null || !records.Records.Contains(vessel))
                        && (anchor == null || anchor.Destroyed)
                        && (core == null || core.Destroyed)
                        && (launchedGroupId < 0 || sg == null || sg.GetGroupById(launchedGroupId) == null);
                    PflTestKit.Check(PflTestKit.Kind.Invariant, cleaned, "清场：船/Area/锚/控制核心/记录/起飞 group",
                        cleaned ? "clean" : "leftover");
                }
                PflTestKit.Check(PflTestKit.Kind.Invariant, Find.Maps.Contains(map),
                    "验收后殖民地地图仍存在", Find.Maps.Contains(map) ? "map alive" : "map deleted");
                PflTestKit.End();
            }
        }

        private static Building_ShipControlCore SpawnCore(ThingDef def, IntVec3 cell, Map map)
        {
            var core = (Building_ShipControlCore)ThingMaker.MakeThing(def);
            core.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(core, cell, map);
            return core;
        }

        private static LandingCellTerrainSnapshot Snapshot(Map map, IntVec3 cell) => new LandingCellTerrainSnapshot
        {
            Cell = cell,
            FoundationDefName = map.terrainGrid.FoundationAt(cell)?.defName ?? "",
            TerrainDefName = map.terrainGrid.TerrainAt(cell)?.defName ?? "",
            RoofDefName = map.roofGrid.RoofAt(cell)?.defName ?? ""
        };

        private static bool HasBlock(TakeoffReport report, string key)
            => report.HardBlocks.Exists(s => s.Contains(key));

        private static double AltitudeOf(Map map, SpaceGameComp sg, SpaceEntityGroup group)
        {
            int bodyId = BodyIdOf(map);
            if (bodyId < 0) return double.NaN;
            CelestialBodyManager? mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            var body = mgr?.GetBodyById(bodyId);
            if (mgr == null || body == null) return double.NaN;
            double tick = TimeScaleManager.GetPhysicsTickSafe();
            DVector3 offset = sg.GetBodyOffsetSystem(bodyId, tick).v;
            DVector3 local = group.CurrentOrbit.positionSystem.v - offset;
            return local.magnitude - body.radius;
        }

        private static int BodyIdOf(Map map)
        {
            if (map.Tile.Layer is not CelestialSurfaceLayer layer || layer.Header == null) return -1;
            CelestialBodyManager? mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (mgr == null || !mgr.TryGetCelestialRuntime(out CelestialRuntime? runtime) || runtime == null) return -1;
            CelestialResult<CelestialBodySnapshot> query = runtime.Query(layer.Header.OwnerId);
            return query.Success ? query.Value.Description.Handle : -1;
        }

        private static string Join(TakeoffReport report)
            => report.HardBlocks.Count == 0 ? "无硬拒" : string.Join("｜", report.HardBlocks);

        private static IntVec3 FindFreeCell(Map map, params IntVec3[] avoid)
        {
            IntVec3 center = map.Center;
            for (int r = 0; r < 20; r++)
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                        IntVec3 c = new IntVec3(center.x + dx, 0, center.z + dz);
                        if (!c.InBounds(map) || !c.Standable(map)) continue;
                        if (avoid.Contains(c)) continue;
                        if (c.GetFirstBuilding(map) != null) continue;
                        if (c.GetFirstItem(map) != null) continue;
                        if (c.GetFirstPawn(map) != null) continue;
                        if (map.terrainGrid.UnderTerrainAt(c) != null) continue;   // foundation 不能铺在有 under terrain 的格子上
                        if (map.zoneManager.AllZones.Any(z => z.Cells.Contains(c))) continue;
                        if (map.haulDestinationManager.SlotGroupAt(c) != null) continue;
                        return c;
                    }
            return IntVec3.Invalid;
        }
    }
}
