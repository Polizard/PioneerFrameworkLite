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
    /// G-03 起飞上升段一键验收：
    ///   1) 锚入口起飞 → 固定 30 s 上升段，期间不得登记 SurfaceTouchdown；
    ///      结束时高度 ≥ AscentTargetAltitudeMeters、Δv 足额、燃料/质量/推力账一致；
    ///   2) 再起飞一艘 → 打开操舵并给一次平移输入 → 燃烧被 D10 取消（玩家接管）。
    /// Tick 挂在既有物理步钩子 `DebugShipSpawner.TickSimpleCcdDemoOneClick` 上（空闲第一行返回）。
    /// </summary>
    public static class TakeoffAscentAcceptanceRunner
    {
        private enum Phase { Idle, Ascent, TakeoverWait, TakeoverAssert }

        private static Phase phase;
        private static int groupId = -1;
        private static int waitSteps;
        private static Map? map;
        private static ShipRecord? record;
        private static LandingMapRecords? records;
        private static LandingVesselRecord? vessel;
        private static Building_ShipAnchor? anchor;
        private static Building_ShipControlCore? core;
        private static readonly List<LandingCellTerrainSnapshot> snapshots = new();
        private static double startTick, plannedDv, initialFuel, initialMass, initialThrust;
        private static TimeSpeed savedSpeed;
        private static bool savedSpeedCaptured;
        private static bool ascentPassed, takeoverPassed;
        private static string ascentDetail = "", takeoverDetail = "";

        public static void Run()
        {
            if (phase != Phase.Idle)
            {
                Messages.Message("G-03 上升段验收已在运行。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            ascentPassed = takeoverPassed = false;
            ascentDetail = takeoverDetail = "";
            if (!TryLaunchTestShip(out string error))
            {
                Log.Warning("[PFL Ascent验收] 启动失败：" + error);
                Messages.Message("G-03 上升段验收启动失败：" + error, MessageTypeDefOf.RejectInput, false);
                Cleanup();
                Finish(false, error);
                return;
            }
            savedSpeed = Find.TickManager.CurTimeSpeed;
            savedSpeedCaptured = true;
            Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
            phase = Phase.Ascent;
            Messages.Message($"G-03 上升段验收已启动：等待 {ShipTakeoffService.AscentBurnSeconds:F0} s 物理时间（1×）……",
                MessageTypeDefOf.TaskCompletion, false);
        }

        public static void Tick()
        {
            if (phase == Phase.Idle) return;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { Abort("SpaceGameComp 缺失"); return; }
            var group = groupId >= 0 ? sg.GetGroupById(groupId) : null;
            var landing = Current.Game?.GetComponent<LandingTransitManager>();
            bool touchedDown = landing != null && groupId >= 0 && landing.FindForGroup(groupId) != null;
            if (group == null || !group.IsActive || touchedDown)
            {
                string why = touchedDown ? "已登记 SurfaceTouchdown" : "group 消失/失活";
                if (phase == Phase.Ascent) { ascentPassed = false; ascentDetail = why; }
                else { takeoverPassed = false; takeoverDetail = why; }
                Cleanup();
                Finish(false, why);
                return;
            }

            switch (phase)
            {
                case Phase.Ascent:
                    if (TimeScaleManager.GetPhysicsTickSafe() - startTick < ShipTakeoffService.AscentBurnSeconds) return;
                    EvaluateAscent(group, sg);
                    Cleanup();
                    if (!TryLaunchTestShip(out string error))
                    {
                        takeoverPassed = false;
                        takeoverDetail = "接管段启动失败：" + error;
                        Cleanup();
                        Finish(false, takeoverDetail);
                        return;
                    }
                    waitSteps = 0;
                    phase = Phase.TakeoverWait;
                    return;

                case Phase.TakeoverWait:
                    waitSteps++;
                    if (waitSteps < 2) return;
                    SteeringController.Open(groupId);
                    SteeringController.KeyForward = true;
                    waitSteps = 0;
                    phase = Phase.TakeoverAssert;
                    return;

                case Phase.TakeoverAssert:
                    waitSteps++;
                    if (waitSteps < 1) return;
                    takeoverPassed = !group.HasActiveBurn && SteeringController.IsOpen
                        && SteeringController.GroupId == groupId;
                    takeoverDetail = $"burn={group.HasActiveBurn} steeringOpen={SteeringController.IsOpen} steeringGroup={SteeringController.GroupId}";
                    SteeringController.KeyForward = false;
                    if (SteeringController.IsOpen) SteeringController.Close();
                    Cleanup();
                    Finish(ascentPassed && takeoverPassed, $"{ascentDetail}｜{takeoverDetail}");
                    return;
            }
        }

        private static void EvaluateAscent(SpaceEntityGroup group, SpaceGameComp sg)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            var body = mgr?.GetBodyById(group.CelestialBodyId);
            double altitude = body != null ? group.positionBody.magnitude - body.radius : double.NaN;
            var src = sg.GetGroupPropulsionSource(group);
            double curFuel = src?.TotalPropellantMass ?? double.NaN;
            double dry = 0.0;
            foreach (int id in group.GetEntityIds())
            {
                var e = sg.GetEntityById(id);
                if (e != null) dry += e.TotalMass;
            }
            double curMass = dry + curFuel;
            double fuelUsed = initialFuel - curFuel;
            bool fuelOk = double.IsFinite(fuelUsed)
                && Math.Abs(fuelUsed - group.burnConsumedPropellant) <= Math.Max(0.1, initialFuel * 1e-4);
            bool massOk = double.IsFinite(curMass)
                && Math.Abs((initialMass - curMass) - fuelUsed) <= Math.Max(0.1, initialFuel * 1e-4);
            bool dvOk = group.appliedBurnDV >= plannedDv - Math.Max(1.0, plannedDv * 0.01);
            bool altOk = double.IsFinite(altitude) && altitude >= ShipTakeoffService.AscentTargetAltitudeMeters;
            bool burnDone = !group.HasActiveBurn;
            ascentPassed = fuelOk && massOk && dvOk && altOk && burnDone;
            ascentDetail = $"alt={altitude:F0}m/{ShipTakeoffService.AscentTargetAltitudeMeters:F0}m " +
                $"dv={group.appliedBurnDV:F1}/{plannedDv:F1} burn={group.HasActiveBurn} " +
                $"fuelUsed={fuelUsed:F2}/{group.burnConsumedPropellant:F2} massDelta={initialMass - curMass:F2} thrust={initialThrust:F0}N";
            Log.Message($"[PFL Ascent验收] 上升段 {(ascentPassed ? "PASS" : "FAIL")}：{ascentDetail}");
        }

        private static bool TryLaunchTestShip(out string error)
        {
            error = "";
            map = Find.CurrentMap;
            if (map == null) { error = "当前没有地图"; return false; }
            var registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            TerrainDef? shipFloor = DefDatabase<TerrainDef>.GetNamed("PFL_ShipFloor");
            if (registry == null || sg == null || shipFloor == null)
            {
                error = "registry/SpaceGameComp/PFL_ShipFloor 缺失";
                return false;
            }
            CellRect rect = FindClearRect(map, 3, 3, registry);
            if (rect.IsEmpty) { error = "找不到 3×3 空地"; return false; }

            snapshots.Clear();
            foreach (IntVec3 c in rect.Cells)
            {
                snapshots.Add(Snapshot(map, c));
                map.terrainGrid.SetTerrain(c, shipFloor);
                map.terrainGrid.SetFoundation(c, shipFloor);
            }
            record = registry.CreateShip(map, Faction.OfPlayer.loadID, "Ascent验收船", Color.white);
            Area_Ship? area = registry.GetArea(record);
            if (area == null) { error = "Area_Ship 缺失"; return false; }
            foreach (IntVec3 c in rect.Cells) area.ApplyCellFromRegistry(c, true);
            registry.MarkDirty(map);

            anchor = (Building_ShipAnchor)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("PFL_ShipAnchor"));
            anchor.SetFaction(Faction.OfPlayer);
            anchor.CraftId = record.CraftId;
            GenSpawn.Spawn(anchor, rect.Min, map);
            core = (Building_ShipControlCore)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("PFL_ShipControlCore"));
            core.SetFaction(Faction.OfPlayer);
            GenSpawn.Spawn(core, new IntVec3(rect.maxX, 0, rect.maxZ), map);

            records = map.GetComponent<LandingMapRecords>();
            if (records == null) { records = new LandingMapRecords(map); map.components.Add(records); }
            vessel = new LandingVesselRecord
            {
                CraftId = record.CraftId,
                HullMassKg = 1000.0,
                OriginalTerrain = new List<LandingCellTerrainSnapshot>(snapshots),
                VirtualPropulsion = new LandingVirtualPropulsionData
                {
                    HasVirtualPropulsion = true, Ve = 3000f, MassFlow = 10f,
                    FuelMass = 100f, FuelCapacity = 100f, PropellantDefName = "PF_Propellant_Hydrogen"
                }
            };
            records.Record(vessel);

            TakeoffReport? report = anchor.LaunchFromAnchor();
            if (report == null || !report.CanLaunch || report.LaunchedGroupId < 0)
            {
                error = report?.Describe() ?? "锚起飞返回 null";
                return false;
            }
            groupId = report.LaunchedGroupId;
            var group = sg.GetGroupById(groupId);
            var src = group != null ? sg.GetGroupPropulsionSource(group) : null;
            if (group == null || src == null || !group.HasActiveBurn || group.remainingBurnDV <= 0.0 || src.Networks.Count == 0)
            {
                error = "上升段点火未生效";
                return false;
            }
            double dry = 0.0;
            foreach (int id in group.GetEntityIds())
            {
                var e = sg.GetEntityById(id);
                if (e != null) dry += e.TotalMass;
            }
            plannedDv = group.remainingBurnDV;
            initialFuel = src.TotalPropellantMass;
            initialMass = dry + initialFuel;
            initialThrust = 0.0;
            for (int i = 0; i < src.Networks.Count; i++) initialThrust += src.Networks[i].Thrust;
            if (!(initialThrust > 0.0)) { error = "推力读数 ≤ 0"; return false; }
            startTick = TimeScaleManager.GetPhysicsTickSafe();
            return true;
        }

        private static void Abort(string why)
        {
            Cleanup();
            Finish(false, why);
        }

        private static void Finish(bool pass, string detail)
        {
            if (savedSpeedCaptured && Find.TickManager != null)
            {
                Find.TickManager.CurTimeSpeed = savedSpeed;
                savedSpeedCaptured = false;
            }
            phase = Phase.Idle;
            string verdict = pass ? "PASS" : "FAIL";
            Log.Message($"[PFL Ascent验收] 结算：{verdict}｜上升段={ascentPassed}（{ascentDetail}）｜手动接管={takeoverPassed}（{takeoverDetail}）｜{detail}");
            Messages.Message($"G-03 上升段验收：{verdict}（上升段={ascentPassed}，接管={takeoverPassed}；详见日志）",
                pass ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        private static void Cleanup()
        {
            var registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (groupId >= 0 && SteeringController.IsOpen && SteeringController.GroupId == groupId)
            {
                SteeringController.KeyForward = false;
                SteeringController.Close();
            }
            if (groupId >= 0) TakeoffAscentMonitor.Cancel(groupId);
            if (record != null && registry != null && registry.GetRecord(record.CraftId) != null)
                registry.DeleteShip(record);
            if (groupId >= 0 && sg != null && sg.GetGroupById(groupId) != null)
                sg.DestroyGroup(groupId, "ascent-acceptance");
            if (records != null && vessel != null) records.Records.Remove(vessel);
            if (anchor != null && !anchor.Destroyed) anchor.Destroy();
            if (core != null && !core.Destroyed) core.Destroy();
            RestoreTerrain();
            groupId = -1;
            record = null;
            records = null;
            vessel = null;
            anchor = null;
            core = null;
            snapshots.Clear();
        }

        private static void RestoreTerrain()
        {
            if (map == null || snapshots.Count == 0) return;
            foreach (LandingCellTerrainSnapshot snapshot in snapshots)
            {
                if (!snapshot.Cell.InBounds(map)) continue;
                TerrainDef terrain = string.IsNullOrEmpty(snapshot.TerrainDefName)
                    ? map.terrainGrid.BaseTerrainAt(snapshot.Cell)
                    : DefDatabase<TerrainDef>.GetNamed(snapshot.TerrainDefName);
                TerrainDef? foundation = string.IsNullOrEmpty(snapshot.FoundationDefName)
                    ? null : DefDatabase<TerrainDef>.GetNamed(snapshot.FoundationDefName);
                if (foundation != null) map.terrainGrid.SetFoundation(snapshot.Cell, foundation);
                else if (map.terrainGrid.FoundationAt(snapshot.Cell) != null)
                    map.terrainGrid.RemoveFoundation(snapshot.Cell, false);
                map.terrainGrid.SetTerrain(snapshot.Cell, terrain);
                RoofDef? roof = string.IsNullOrEmpty(snapshot.RoofDefName)
                    ? null : DefDatabase<RoofDef>.GetNamed(snapshot.RoofDefName);
                map.roofGrid.SetRoof(snapshot.Cell, roof);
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
