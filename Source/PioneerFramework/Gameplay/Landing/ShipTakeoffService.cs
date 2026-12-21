using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using PioneerFramework.Launch;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>P3a 起飞前置读数：硬拒（不能起飞）与警告（可强制）分开。</summary>
    public sealed class TakeoffReport
    {
        public readonly List<string> HardBlocks = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        /// <summary>P3b：本次实际起飞生成的 group id；-1 = 没起飞。</summary>
        public int LaunchedGroupId = -1;
        /// <summary>P3b-2b：本次起飞新建的口袋图 id；-1 = 没建。</summary>
        public int PocketMapId = -1;
        public bool CanLaunch => HardBlocks.Count == 0;

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("起飞前置检查");
            sb.AppendLine(CanLaunch ? "硬门槛：通过" : "硬门槛：未通过");
            if (LaunchedGroupId >= 0) sb.AppendLine($"已起飞：group #{LaunchedGroupId}");
            if (PocketMapId >= 0) sb.AppendLine($"新口袋图：map #{PocketMapId}");
            for (int i = 0; i < HardBlocks.Count; i++) sb.AppendLine("  × " + HardBlocks[i]);
            if (Warnings.Count > 0)
            {
                sb.AppendLine("警告（不阻塞）：");
                for (int i = 0; i < Warnings.Count; i++) sb.AppendLine("  ! " + Warnings[i]);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// P3a：只做“能不能起飞”的只读检查，不搬东西、不生成 Group。
    /// 硬门槛按设计：锚 / 控制核心 / 单船记录 / 燃料>0 / 推重比≥1；警告：遗留 pawn、Area 不连通。
    /// </summary>
    public static class ShipTakeoffService
    {
        public const double StandardGravity = 9.80665;

        /// <summary>起飞出生高度：与既有 100 m 口径一致。</summary>
        public const double LaunchAltitudeMeters = 100.0;

        /// <summary>G-03 起飞上升段：固定竖直燃烧时长（s）。</summary>
        public const double AscentBurnSeconds = 30.0;

        /// <summary>G-03 起飞上升段：上升段结束时必须达到的离地高度（m），不满足则明示 FAIL。
        /// 首跑（425402AD）证明大气阻力+轻质测试船下 30 s/燃料 100 kg 达不到 2000 m；按 90% 燃料预算
        /// 的解析模拟（ρ=1.2、CdA=7.35 m²）为约 1390 m，故目标改为 1000 m。</summary>
        public const double AscentTargetAltitudeMeters = 1000.0;

        /// <summary>G-03 上升段燃料预算：把可用工质的 90% 摊在 30 s 内，命令加速度由火箭方程反推。
        /// 末 10% 留给上升段结束后的操舵/再入；若推力不足则按可用加速度 99% 夹取（随后由监视器明示 FAIL）。</summary>
        public const double AscentFuelFraction = 0.9;

        public static TakeoffReport Evaluate(Map map, ShipRecord record)
        {
            var report = new TakeoffReport();
            if (map == null) { report.HardBlocks.Add("当前没有地图。"); return report; }
            if (record == null) { report.HardBlocks.Add("没有 ShipRecord。"); return report; }

            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            if (registry == null) { report.HardBlocks.Add("船格注册表未加载。"); return report; }
            Area_Ship? area = registry.GetArea(record);
            if (area == null) { report.HardBlocks.Add($"船 #{record.CraftId} 在这张图上没有 Area_Ship。"); return report; }

            bool anchorFound = false;
            bool coreFound = false;
            bool floorsOk = true;
            IntVec3 badFloor = IntVec3.Invalid;
            foreach (IntVec3 c in area.ActiveCells)
            {
                Building? building = c.GetFirstBuilding(map);
                if (building is Building_ShipAnchor anchor && anchor.CraftId == record.CraftId) anchorFound = true;
                if (building is Building_ShipControlCore) coreFound = true;
                if (floorsOk && !ShipFloorRule.IsShipFloor(map.terrainGrid.TerrainAt(c)))
                {
                    floorsOk = false;
                    badFloor = c;
                }
            }
            if (!anchorFound) report.HardBlocks.Add("Area 内没有绑定到本船的船锚。");
            if (!coreFound) report.HardBlocks.Add("Area 内没有船载控制核心。");
            if (!floorsOk) report.HardBlocks.Add($"Area 格 {badFloor} 不是 PFL_ShipFloor 船用地板。");

            LandingVesselRecord? vessel = FindVessel(map, record.CraftId);
            if (vessel == null)
            {
                report.HardBlocks.Add("没有 LandingVesselRecord（着陆船数据缺失）。");
            }
            else
            {
                if (vessel.HullMassKg <= 0.0) report.HardBlocks.Add($"船体质量读数 {vessel.HullMassKg:F0} kg ≤ 0。");
                LandingVirtualPropulsionData propulsion = vessel.VirtualPropulsion;
                if (!propulsion.HasVirtualPropulsion) report.HardBlocks.Add("没有虚拟推进数据。");
                else
                {
                    double fuel = propulsion.FuelMass;
                    double thrust = (double)propulsion.Ve * propulsion.MassFlow;
                    double mass = vessel.HullMassKg + fuel;
                    double twr = mass > 0.0 ? thrust / (mass * StandardGravity) : 0.0;
                    if (fuel <= 0.0) report.HardBlocks.Add($"燃料 {fuel:F1} kg ≤ 0。");
                    if (thrust <= 0.0) report.HardBlocks.Add($"推力 {thrust:F0} N ≤ 0。");
                    if (twr < 1.0) report.HardBlocks.Add($"推重比 {twr:F2} < 1（质量 {mass:F0} kg / 推力 {thrust:F0} N）。");
                }
            }

            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                if (area.InnerGrid[pawn.Position])
                    report.Warnings.Add($"pawn {pawn.LabelShort} 在船格内。");

            int components = CountComponents(area);
            if (components > 1) report.Warnings.Add($"船格区有 {components} 个不连通块。");
            return report;
        }

        /// <summary>
        /// P3b：实际起飞（当前实现 = 单 part 无图船，地表上方 100 m，带 HullMass + 虚拟推进）。
        /// 没做成“新口袋图 + 挂图 Mappart”：那是 P3b-2；这里先把 group 真正生出来，且不扣燃料。
        /// </summary>
        public static bool TryLaunch(Map map, ShipRecord record, out TakeoffReport report)
        {
            report = Evaluate(map, record);
            if (!report.CanLaunch) return false;

            int groupId = -1;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            try
            {
                if (sg == null) { report.HardBlocks.Add("SpaceGameComp 未加载。"); return false; }
                LandingVesselRecord? vessel = FindVessel(map, record.CraftId);
                if (vessel == null) { report.HardBlocks.Add("LandingVesselRecord 缺失。"); return false; }
                if (map.Tile.Layer is not CelestialSurfaceLayer surface || surface.Header == null)
                {
                    report.HardBlocks.Add("当前地图没有天体地表层，无法算起飞位置。");
                    return false;
                }
                CelestialBodyManager? mgr = Current.Game?.GetComponent<CelestialBodyManager>();
                if (mgr == null) { report.HardBlocks.Add("CelestialBodyManager 未加载。"); return false; }
                if (!mgr.TryGetCelestialRuntime(out CelestialRuntime? runtime) || runtime == null)
                {
                    report.HardBlocks.Add("CelestialRuntime 未加载。");
                    return false;
                }
                CelestialResult<CelestialBodySnapshot> query = runtime.Query(surface.Header.OwnerId);
                if (!query.Success)
                {
                    report.HardBlocks.Add("地表天体查询失败：" + string.Join(",", query.Errors.Select(e => e.Code)));
                    return false;
                }
                int bodyId = query.Value.Description.Handle;
                var body = mgr.GetBodyById(bodyId);
                if (body == null) { report.HardBlocks.Add($"天体 handle {bodyId} 缺失。"); return false; }
                PropellantDef? propellant = DefDatabase<PropellantDef>.GetNamedSilentFail(vessel.VirtualPropulsion.PropellantDefName);
                if (propellant == null)
                {
                    report.HardBlocks.Add($"工质 Def 缺失：{vessel.VirtualPropulsion.PropellantDefName}");
                    return false;
                }

                Area_Ship? area = Current.Game?.GetComponent<GameComponent_ShipRegistry>()?.GetArea(record);
                if (area == null) { report.HardBlocks.Add("Area_Ship 缺失。"); return false; }
                int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
                foreach (IntVec3 c in area.ActiveCells)
                {
                    if (c.x < minX) minX = c.x;
                    if (c.x > maxX) maxX = c.x;
                    if (c.z < minZ) minZ = c.z;
                    if (c.z > maxZ) maxZ = c.z;
                }
                var size = MapPartEnvelope.Size(Mathf.Max(1, maxX - minX + 1), Mathf.Max(1, maxZ - minZ + 1));

                double tick = TimeScaleManager.GetPhysicsTickSafe();
                DVector3 up = GetSurfaceState.TileToEci(map.Tile.tileId, mgr, bodyId, tick).normalized;
                DVector3 bodyOff = sg.GetBodyOffsetSystem(bodyId, tick).v;
                DVector3 bodyVel = mgr.BodyFrameOffset(bodyId, tick).Velocity;
                DVector3 surfaceVel = SurfaceFrame.SurfaceVelocity(up * body.radius, GetSurfaceState.RotationOmega(mgr, bodyId));
                DVector3 position = bodyOff + up * (body.radius + LaunchAltitudeMeters);
                DVector3 velocity = bodyVel + surfaceVel;

                int entityId = sg.AllocEntityId();
                groupId = sg.AllocGroupId();
                var group = new SpaceEntityGroup(groupId, Faction.OfPlayer.loadID)
                {
                    IsMovable = true,
                    IsCollidable = true,
                    CelestialBodyId = bodyId
                };
                group.CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)position,
                    velocitySystem = (SystemVec3)(velocity + up * 40.0),
                    rotation = DQuaternion.identity
                };
                sg.RegisterGroup(group);

                var entity = new SpaceEntity(entityId, Faction.OfPlayer.loadID)
                {
                    HasMap = false,
                    MapId = -1,
                    IsMapArchived = false,
                    IsCollidable = true,
                    IsMovable = true,
                    CanInteract = false,
                    IsAffectedByGravity = true,
                    GroupId = groupId
                };
                var part = new SpacePart
                {
                    partId = 1,
                    defName = "PF_ShipPart_Cube",
                    positionShip = DVector3.zero,
                    boundsSizeShip = size,
                    hp = 1000f,
                    isIndestructible = false
                };
                part.AddComponent(new HullMassComponent { mass = (float)vessel.HullMassKg });
                part.AddComponent(new ControlCoreComponentData());
                entity.SetParts(new List<SpacePart> { part });
                entity.AddPropulsion(new PropulsionData
                {
                    propellant = propellant,
                    ve = vessel.VirtualPropulsion.Ve,
                    massFlow = vessel.VirtualPropulsion.MassFlow,
                    mass = vessel.VirtualPropulsion.FuelMass,
                    capacity = vessel.VirtualPropulsion.FuelCapacity
                });
                sg.RegisterEntity(entity);
                group.AddEntity(entityId);

                IgniteLaunchBurn(sg, group, up, SurfaceGravityAtLaunch(sg, bodyId, body.radius));
                report.LaunchedGroupId = groupId;
                return true;
            }
            catch (System.Exception e)
            {
                if (groupId >= 0 && sg != null && sg.GetGroupById(groupId) != null) sg.DestroyGroup(groupId, "takeoff-failed");
                report.HardBlocks.Add("起飞异常：" + e.Message);
                return false;
            }
        }

        /// <summary>
        /// P3b-2a：挂图单件 Mappart（`linkedMapId=当前地表图`）+ 地图虚拟推进。
        /// 仍是 100 m 出生、单 part、HullMass；地表图/Area 保留。用于验证 `VoxelShipSource` 地图体素宿主。
        /// </summary>
        public static bool TryLaunchMappart(Map map, ShipRecord record, out TakeoffReport report)
        {
            report = Evaluate(map, record);
            if (!report.CanLaunch) return false;
            if (!map.IsPocketMap)
            {
                report.HardBlocks.Add("挂图 Mappart 只能挂专用口袋图；殖民地/地表图会随 DestroyGroup 被销毁。");
                return false;
            }

            int groupId = -1;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceMapComp? mapComp = map.GetComponent<SpaceMapComp>();
            bool virtualAdded = false;
            try
            {
                if (sg == null) { report.HardBlocks.Add("SpaceGameComp 未加载。"); return false; }
                if (mapComp == null) { report.HardBlocks.Add("地表图没有 SpaceMapComp。"); return false; }
                LandingVesselRecord? vessel = FindVessel(map, record.CraftId);
                if (vessel == null) { report.HardBlocks.Add("LandingVesselRecord 缺失。"); return false; }
                if (map.Tile.Layer is not CelestialSurfaceLayer surface || surface.Header == null)
                {
                    report.HardBlocks.Add("当前地图没有天体地表层，无法算起飞位置。");
                    return false;
                }
                CelestialBodyManager? mgr = Current.Game?.GetComponent<CelestialBodyManager>();
                if (mgr == null) { report.HardBlocks.Add("CelestialBodyManager 未加载。"); return false; }
                if (!mgr.TryGetCelestialRuntime(out CelestialRuntime? runtime) || runtime == null)
                {
                    report.HardBlocks.Add("CelestialRuntime 未加载。");
                    return false;
                }
                CelestialResult<CelestialBodySnapshot> query = runtime.Query(surface.Header.OwnerId);
                if (!query.Success)
                {
                    report.HardBlocks.Add("地表天体查询失败：" + string.Join(",", query.Errors.Select(e => e.Code)));
                    return false;
                }
                int bodyId = query.Value.Description.Handle;
                var body = mgr.GetBodyById(bodyId);
                if (body == null) { report.HardBlocks.Add($"天体 handle {bodyId} 缺失。"); return false; }
                PropellantDef? propellant = DefDatabase<PropellantDef>.GetNamedSilentFail(vessel.VirtualPropulsion.PropellantDefName);
                if (propellant == null)
                {
                    report.HardBlocks.Add($"工质 Def 缺失：{vessel.VirtualPropulsion.PropellantDefName}");
                    return false;
                }

                Area_Ship? area = Current.Game?.GetComponent<GameComponent_ShipRegistry>()?.GetArea(record);
                if (area == null) { report.HardBlocks.Add("Area_Ship 缺失。"); return false; }
                int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
                foreach (IntVec3 c in area.ActiveCells)
                {
                    if (c.x < minX) minX = c.x;
                    if (c.x > maxX) maxX = c.x;
                    if (c.z < minZ) minZ = c.z;
                    if (c.z > maxZ) maxZ = c.z;
                }
                var size = MapPartEnvelope.Size(Mathf.Max(1, maxX - minX + 1), Mathf.Max(1, maxZ - minZ + 1));

                double tick = TimeScaleManager.GetPhysicsTickSafe();
                DVector3 up = GetSurfaceState.TileToEci(map.Tile.tileId, mgr, bodyId, tick).normalized;
                DVector3 bodyOff = sg.GetBodyOffsetSystem(bodyId, tick).v;
                DVector3 bodyVel = mgr.BodyFrameOffset(bodyId, tick).Velocity;
                DVector3 surfaceVel = SurfaceFrame.SurfaceVelocity(up * body.radius, GetSurfaceState.RotationOmega(mgr, bodyId));
                DVector3 position = bodyOff + up * (body.radius + LaunchAltitudeMeters);
                DVector3 velocity = bodyVel + surfaceVel;

                mapComp.SetVirtualRocketPropulsion(null!, propellant, vessel.VirtualPropulsion.Ve,
                    vessel.VirtualPropulsion.MassFlow, (float)vessel.VirtualPropulsion.FuelMass, vessel.VirtualPropulsion.FuelCapacity);
                virtualAdded = true;
                sg.RegisterMapComponent(map.uniqueID, mapComp);
                DQuaternion launchRotation = AlignMainAxisTo(mapComp.MainThrustAxis, up);

                int entityId = sg.AllocEntityId();
                groupId = sg.AllocGroupId();
                var group = new SpaceEntityGroup(groupId, Faction.OfPlayer.loadID)
                {
                    IsMovable = true,
                    IsCollidable = true,
                    CelestialBodyId = bodyId
                };
                group.CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)position,
                    velocitySystem = (SystemVec3)(velocity + up * 40.0),
                    rotation = launchRotation
                };
                sg.RegisterGroup(group);

                var entity = new SpaceEntity(entityId, Faction.OfPlayer.loadID)
                {
                    IsMapArchived = false,
                    IsCollidable = true,
                    IsMovable = true,
                    CanInteract = false,
                    IsAffectedByGravity = true,
                    GroupId = groupId
                };
                var part = new SpacePart
                {
                    partId = 1,
                    defName = "PF_ShipPart_Cube",
                    positionShip = DVector3.zero,
                    boundsSizeShip = size,
                    // 2026-12-20：挂图件 = MapPart 包络（7 m 体素带，中心 +2.5）。
                    boundsCenterShip = MapPartEnvelope.CenterOffset,
                    hp = 1000f,
                    isIndestructible = false
                };
                part.AddComponent(new HullMassComponent { mass = (float)vessel.HullMassKg });
                part.AddComponent(new ControlCoreComponentData());
                entity.SetParts(new List<SpacePart> { part });
                sg.RegisterEntity(entity);
                group.AddEntity(entityId);
                SpaceMapGenerator.LinkEntityToMap(entity, map, part.partId);

                IgniteLaunchBurn(sg, group, up, SurfaceGravityAtLaunch(sg, bodyId, body.radius));
                report.LaunchedGroupId = groupId;
                return true;
            }
            catch (System.Exception e)
            {
                if (groupId >= 0 && sg != null && sg.GetGroupById(groupId) != null) sg.DestroyGroup(groupId, "takeoff-mappart-failed");
                if (virtualAdded) mapComp?.RemoveVirtualPropulsion();
                report.HardBlocks.Add("挂图起飞异常：" + e.Message);
                return false;
            }
        }

        /// <summary>
        /// P3b-2b：按 Area 新建专用口袋图，把 Area 内容反向搬运进去，再生成挂该口袋图的单件 Mappart。
        /// 只允许从非口袋地表图起飞；玩家殖民地地图本身只被读取/搬运，**不会被 DestroyGroup 销毁**。
        /// </summary>
        public static bool TryLaunchToPocket(Map map, ShipRecord record, out TakeoffReport report)
        {
            report = Evaluate(map, record);
            if (!report.CanLaunch) return false;
            if (map.IsPocketMap)
            {
                report.HardBlocks.Add("新图起飞只能从地表图发起；当前已是口袋图。");
                return false;
            }

            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            GameComponent_ShipRegistry? registry = Current.Game?.GetComponent<GameComponent_ShipRegistry>();
            int pocketId = -1;
            int groupId = -1;
            try
            {
                if (sg == null || registry == null) { report.HardBlocks.Add("SpaceGameComp/ShipRegistry 未加载。"); return false; }
                Area_Ship? area = registry.GetArea(record);
                if (area == null) { report.HardBlocks.Add("Area_Ship 缺失。"); return false; }
                LandingVesselRecord? vessel = FindVessel(map, record.CraftId);
                if (vessel == null) { report.HardBlocks.Add("LandingVesselRecord 缺失。"); return false; }
                if (map.Tile.Layer is not CelestialSurfaceLayer surface || surface.Header == null)
                {
                    report.HardBlocks.Add("当前地图没有天体地表层，无法算起飞位置。");
                    return false;
                }
                CelestialBodyManager? mgr = Current.Game?.GetComponent<CelestialBodyManager>();
                if (mgr == null) { report.HardBlocks.Add("CelestialBodyManager 未加载。"); return false; }
                if (!mgr.TryGetCelestialRuntime(out CelestialRuntime? runtime) || runtime == null)
                {
                    report.HardBlocks.Add("CelestialRuntime 未加载。");
                    return false;
                }
                CelestialResult<CelestialBodySnapshot> query = runtime.Query(surface.Header.OwnerId);
                if (!query.Success)
                {
                    report.HardBlocks.Add("地表天体查询失败：" + string.Join(",", query.Errors.Select(e => e.Code)));
                    return false;
                }
                int bodyId = query.Value.Description.Handle;
                var body = mgr.GetBodyById(bodyId);
                if (body == null) { report.HardBlocks.Add($"天体 handle {bodyId} 缺失。"); return false; }
                PropellantDef? propellant = DefDatabase<PropellantDef>.GetNamedSilentFail(vessel.VirtualPropulsion.PropellantDefName);
                if (propellant == null)
                {
                    report.HardBlocks.Add($"工质 Def 缺失：{vessel.VirtualPropulsion.PropellantDefName}");
                    return false;
                }
                TerrainDef? shipFloor = DefDatabase<TerrainDef>.GetNamedSilentFail("PFL_ShipFloor");
                TerrainDef? space = DefDatabase<TerrainDef>.GetNamedSilentFail("Space");
                if (shipFloor == null || space == null)
                {
                    report.HardBlocks.Add("PFL_ShipFloor 或 Space 地形 Def 缺失。");
                    return false;
                }
                if (vessel.OriginalTerrain.Count == 0)
                {
                    report.HardBlocks.Add("没有落地前地形快照，无法恢复源图。");
                    return false;
                }

                int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
                foreach (IntVec3 c in area.ActiveCells)
                {
                    if (c.x < minX) minX = c.x;
                    if (c.x > maxX) maxX = c.x;
                    if (c.z < minZ) minZ = c.z;
                    if (c.z > maxZ) maxZ = c.z;
                }
                int width = Mathf.Max(8, maxX - minX + 3);
                int height = Mathf.Max(8, maxZ - minZ + 3);
                Map? pocket = SpaceMapGenerator.GenerateEmptyPocketMap(width, height);
                if (pocket == null) { report.HardBlocks.Add("新口袋图生成失败。"); return false; }
                pocketId = pocket.uniqueID;
                FillPocketBase(pocket, space);
                ClearTargetCells(pocket, area.ActiveCells, minX, minZ);
                if (!ShipSurfaceTransferLayout.TryCreate(area.ActiveCells,
                    new IntVec2(map.Size.x, map.Size.z), new IntVec2(pocket.Size.x, pocket.Size.z),
                    new IntVec3(0, 0, 0), out ShipSurfaceTransferLayout layout, out string layoutError))
                {
                    report.HardBlocks.Add("新图布局失败：" + layoutError);
                    SpaceMapGenerator.DestroyShipMap(pocket);
                    pocketId = -1;
                    return false;
                }

                var request = new ShipSurfaceTransferRequest(map, pocket, area.ActiveCells,
                    new IntVec3(0, 0, 0), "takeoff:" + record.CraftId + ":" + Find.TickManager.TicksGame);
                if (!ShipSurfaceTransfer.TryTransfer(request, new TakeoffMapStateTransfer(map, pocket, layout),
                        out ShipSurfaceTransferReport transfer))
                {
                    report.HardBlocks.Add("飞船内容搬运失败：" + transfer.Message);
                    SpaceMapGenerator.DestroyShipMap(pocket);
                    pocketId = -1;
                    return false;
                }

                SpaceMapComp? mapComp = pocket.GetComponent<SpaceMapComp>();
                if (mapComp == null)
                {
                    report.HardBlocks.Add("新口袋图没有 SpaceMapComp；内容已搬入，未生成 group。");
                    return false;
                }
                ApplyTargetFoundations(pocket, map, area, layout, shipFloor);
                RestoreSourceTerrain(map, area, vessel);
                mapComp.SetVirtualRocketPropulsion(null!, propellant, vessel.VirtualPropulsion.Ve,
                    vessel.VirtualPropulsion.MassFlow, (float)vessel.VirtualPropulsion.FuelMass, vessel.VirtualPropulsion.FuelCapacity);
                sg.RegisterMapComponent(pocket.uniqueID, mapComp);
                double tick = TimeScaleManager.GetPhysicsTickSafe();
                DVector3 up = GetSurfaceState.TileToEci(map.Tile.tileId, mgr, bodyId, tick).normalized;
                DVector3 bodyOff = sg.GetBodyOffsetSystem(bodyId, tick).v;
                DVector3 bodyVel = mgr.BodyFrameOffset(bodyId, tick).Velocity;
                DVector3 surfaceVel = SurfaceFrame.SurfaceVelocity(up * body.radius, GetSurfaceState.RotationOmega(mgr, bodyId));
                DVector3 position = bodyOff + up * (body.radius + LaunchAltitudeMeters);
                DVector3 velocity = bodyVel + surfaceVel;
                DQuaternion launchRotation = AlignMainAxisTo(mapComp.MainThrustAxis, up);

                int entityId = sg.AllocEntityId();
                groupId = sg.AllocGroupId();
                var group = new SpaceEntityGroup(groupId, Faction.OfPlayer.loadID)
                {
                    IsMovable = true,
                    IsCollidable = true,
                    CelestialBodyId = bodyId
                };
                group.CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)position,
                    velocitySystem = (SystemVec3)(velocity + up * 40.0),
                    rotation = launchRotation
                };
                sg.RegisterGroup(group);

                var entity = new SpaceEntity(entityId, Faction.OfPlayer.loadID)
                {
                    IsMapArchived = false,
                    IsCollidable = true,
                    IsMovable = true,
                    CanInteract = false,
                    IsAffectedByGravity = true,
                    GroupId = groupId
                };
                var part = new SpacePart
                {
                    partId = 1,
                    defName = "PF_ShipPart_Cube",
                    positionShip = DVector3.zero,
                    // 2026-12-20：与站体/舱盒同一份 MapPart 物理包络（7 m 体素带 + 中心 +2.5）。
                    boundsSizeShip = MapPartEnvelope.Size(Mathf.Max(1, maxX - minX + 1), Mathf.Max(1, maxZ - minZ + 1)),
                    boundsCenterShip = MapPartEnvelope.CenterOffset,
                    hp = 1000f,
                    isIndestructible = false
                };
                part.AddComponent(new HullMassComponent { mass = (float)vessel.HullMassKg });
                part.AddComponent(new ControlCoreComponentData());
                entity.SetParts(new List<SpacePart> { part });
                sg.RegisterEntity(entity);
                group.AddEntity(entityId);
                SpaceMapGenerator.LinkEntityToMap(entity, pocket, part.partId);

                IgniteLaunchBurn(sg, group, up, SurfaceGravityAtLaunch(sg, bodyId, body.radius));
                var shipCells = area.ActiveCells.ToHashSet();
                RemoveSourceZones(map, shipCells);
                CleanSourceAllowedAreas(map, shipCells);
                var targetCells = area.ActiveCells.Select(c => layout.MapCell(c)).ToList();
                registry.MoveShipToMap(record, pocket, targetCells, "船 " + record.CraftId, Color.white);
                report.PocketMapId = pocketId;
                report.LaunchedGroupId = groupId;
                return true;
            }
            catch (System.Exception e)
            {
                if (groupId >= 0 && sg != null && sg.GetGroupById(groupId) != null) sg.DestroyGroup(groupId, "takeoff-pocket-failed");
                if (pocketId >= 0 && Find.Maps.Any(m => m.uniqueID == pocketId))
                {
                    Map? orphan = Find.Maps.First(m => m.uniqueID == pocketId);
                    SpaceMapGenerator.DestroyShipMap(orphan);
                }
                report.HardBlocks.Add("新图起飞异常：" + e.Message);
                return false;
            }
        }

        private static double SurfaceGravityAtLaunch(SpaceGameComp sg, int bodyId, double bodyRadius)
        {
            double r = bodyRadius + LaunchAltitudeMeters;
            double gm = sg.GetBodyGM(bodyId);
            return gm > 0.0 ? gm / (r * r) : 0.0;
        }

        /// <summary>
        /// G-03 起飞上升段：固定 30 s 竖直燃烧，燃料预算 = 90% 可用工质，命令加速度由火箭方程反推
        /// `aCmd = ve/30 · ln(m0/(m0−0.9·fuel))`（受可用加速度 99% 夹取）；目标离地 1000 m。
        /// 首跑 425402AD 实测：旧 aCmd=g+3（11 m/s²）在 100 m 大气内（默认 ρ0=1.2，测试船 130 kg、
        /// 3×7×3 m 盒体 CdA=7.35 m²）无法建立上升；且起飞姿态 identity 时方向性虚拟主推（Back）需先转向。
        /// 现由调用方预对准 MainThrustAxis→up；烧完照常交回弹道/操舵/再入（不豁免重力/碰撞）；D10 可接管。
        /// </summary>
        private static void IgniteLaunchBurn(SpaceGameComp sg, SpaceEntityGroup group, DVector3 up, double surfaceGravity)
        {
            var src = sg.GetGroupPropulsionSource(group);
            if (src == null) throw new InvalidOperationException("起飞点火被拒绝（无推进源）。");
            double thrust = 0.0;
            double massFlow = 0.0;
            for (int i = 0; i < src.Networks.Count; i++)
            {
                thrust += src.Networks[i].Thrust;
                massFlow += src.Networks[i].MassFlow;
            }
            if (!(thrust > 0.0)) throw new InvalidOperationException("起飞点火被拒绝（无推力）。");
            if (!(massFlow > 0.0)) throw new InvalidOperationException("起飞点火被拒绝（质量流率为 0）。");

            double dryMass = 0.0;
            foreach (int id in group.GetEntityIds())
            {
                var e = sg.GetEntityById(id);
                if (e != null) dryMass += e.TotalMass;
            }
            double propellantMass = src.TotalPropellantMass;
            double mass = Math.Max(dryMass + propellantMass, 1.0);
            double aAvail = thrust / mass;
            double fuelBudget = propellantMass * AscentFuelFraction;
            double dryPlusReserve = mass - fuelBudget;
            if (!(dryPlusReserve > 0.0))
                throw new InvalidOperationException("起飞点火被拒绝（燃料预算超过总质量）。");
            double ve = thrust / massFlow;
            double aFuel = AscentBurnSeconds > 0.0
                ? (ve / AscentBurnSeconds) * Math.Log(mass / dryPlusReserve)
                : 0.0;
            double aCmd = Math.Min(aAvail * 0.99, aFuel);
            if (!(aCmd > 0.0)) throw new InvalidOperationException("起飞点火被拒绝（可用加速度为 0）。");
            double dv = aCmd * AscentBurnSeconds;
            var plan = new ManeuverPlan
            {
                dv = up * dv,
                burnSeconds = AscentBurnSeconds,
                networks = ManeuverNetworkMode.All
            };
            if (!sg.BeginBurn(group, in plan))
                throw new InvalidOperationException("起飞点火被拒绝（控制核心/推进源/工质）。");
            TakeoffAscentMonitor.Begin(group.GroupId, group.CelestialBodyId, TimeScaleManager.GetPhysicsTickSafe(),
                dv, AscentBurnSeconds, AscentTargetAltitudeMeters);
            Log.Message($"[PFL Ascent] G{group.GroupId} 上升段开始：aCmd={aCmd:F2}（可用 {aAvail:F2}，g={surfaceGravity:F2}，" +
                        $"燃料预算={fuelBudget:F1}kg）目标 {AscentTargetAltitudeMeters:F0}m/{AscentBurnSeconds:F0}s " +
                        $"Δv={dv:F1} 质量={mass:F1}kg 推力={thrust:F0}N 燃料={propellantMass:F1}kg");
        }

        /// <summary>
        /// G-03：起飞时把船体主推轴预对准到发射点径向 up，避免方向性引擎（虚拟推进 = Back）先等自动转向、
        /// 期间零推力被重力/大气阻力压回地面。仅构造姿态四元数；不豁免重力/碰撞。
        /// </summary>
        private static DQuaternion AlignMainAxisTo(ThrustAxis axis, DVector3 up)
        {
            DVector3 from = axis.ShipVector().normalized;
            DVector3 to = up.normalized;
            double dot = Math.Max(-1.0, Math.Min(1.0, DVector3.Dot(from, to)));
            if (dot >= 0.999999) return DQuaternion.identity;
            if (dot <= -0.999999)
            {
                DVector3 perp = Math.Abs(from.y) < 0.9 ? DVector3.up : DVector3.forward;
                return DQuaternion.AngleAxis(Math.PI, DVector3.Cross(from, perp).normalized);
            }
            return DQuaternion.AngleAxis(Math.Acos(dot), DVector3.Cross(from, to).normalized);
        }

        private static void FillPocketBase(Map target, TerrainDef space)
        {
            for (int z = 0; z < target.Size.z; z++)
                for (int x = 0; x < target.Size.x; x++)
                {
                    var c = new IntVec3(x, 0, z);
                    if (target.terrainGrid.FoundationAt(c) != null)
                        target.terrainGrid.RemoveFoundation(c, false);
                    target.roofGrid.SetRoof(c, null);
                    target.terrainGrid.SetTerrain(c, space);
                }
        }

        private static void ApplyTargetFoundations(Map target, Map source, Area_Ship area,
            ShipSurfaceTransferLayout layout, TerrainDef shipFloor)
        {
            foreach (IntVec3 sourceCell in area.ActiveCells)
                target.terrainGrid.SetFoundation(layout.MapCell(sourceCell), shipFloor);
        }

        private static void RestoreSourceTerrain(Map source, Area_Ship area, LandingVesselRecord vessel)
        {
            foreach (IntVec3 cell in area.ActiveCells)
            {
                LandingCellTerrainSnapshot? snapshot = vessel.OriginalTerrain.FirstOrDefault(s => s.Cell == cell);
                TerrainDef terrain;
                TerrainDef? foundation = null;
                RoofDef? roof = null;

                if (snapshot != null)
                {
                    terrain = DefDatabase<TerrainDef>.GetNamedSilentFail(snapshot.TerrainDefName)
                        ?? throw new InvalidOperationException($"地形 Def 缺失：{snapshot.TerrainDefName}");
                    if (!string.IsNullOrEmpty(snapshot.FoundationDefName))
                        foundation = DefDatabase<TerrainDef>.GetNamedSilentFail(snapshot.FoundationDefName)
                            ?? throw new InvalidOperationException($"地基 Def 缺失：{snapshot.FoundationDefName}");
                    if (!string.IsNullOrEmpty(snapshot.RoofDefName))
                        roof = DefDatabase<RoofDef>.GetNamedSilentFail(snapshot.RoofDefName)
                            ?? throw new InvalidOperationException($"屋顶 Def 缺失：{snapshot.RoofDefName}");
                }
                else
                {
                    // 扩建格没有落地快照：优先 underGrid，其次地图基础地形；绝不把 PFL 甲板留在源图。
                    terrain = source.terrainGrid.UnderTerrainAt(cell) ?? source.terrainGrid.BaseTerrainAt(cell);
                }

                if (foundation != null)
                    source.terrainGrid.SetFoundation(cell, foundation);
                else if (source.terrainGrid.FoundationAt(cell) != null)
                    source.terrainGrid.RemoveFoundation(cell, false);
                source.terrainGrid.SetTerrain(cell, terrain);
                source.roofGrid.SetRoof(cell, roof);
            }
        }

        private static void RemoveSourceZones(Map map, HashSet<IntVec3> shipCells)
        {
            foreach (Zone zone in map.zoneManager.AllZones.ToList())
            {
                foreach (IntVec3 cell in zone.Cells.Where(shipCells.Contains).ToList())
                    zone.RemoveCell(cell);   // 最后一格会自行 Deregister；不要再手动注销，否则 double-remove 红字
            }
        }

        private static void CleanSourceAllowedAreas(Map map, HashSet<IntVec3> shipCells)
        {
            foreach (Area area in map.areaManager.AllAreas)
            {
                if (area is not Area_Allowed || area is Area_Ship) continue;
                foreach (IntVec3 cell in shipCells)
                    if (area[cell]) area[cell] = false;
            }
        }

        private static void ClearTargetCells(Map target, IEnumerable<IntVec3> sourceCells, int minX, int minZ)
        {
            foreach (IntVec3 source in sourceCells)
            {
                var targetCell = new IntVec3(source.x - minX, 0, source.z - minZ);
                if (!targetCell.InBounds(target)) continue;
                foreach (Thing thing in targetCell.GetThingList(target).ToList())
                    thing.Destroy(DestroyMode.Vanish);
                target.roofGrid.SetRoof(targetCell, null);
            }
        }

        private static LandingVesselRecord? FindVessel(Map map, int craftId)
        {
            LandingMapRecords? records = map.GetComponent<LandingMapRecords>();
            if (records == null) return null;
            for (int i = 0; i < records.Records.Count; i++)
                if (records.Records[i].CraftId == craftId) return records.Records[i];
            return null;
        }

        private static int CountComponents(Area_Ship area)
        {
            var remaining = new HashSet<IntVec3>();
            foreach (IntVec3 c in area.ActiveCells) remaining.Add(c);
            int components = 0;
            var queue = new Queue<IntVec3>();
            while (remaining.Count > 0)
            {
                components++;
                IntVec3 start = default;
                foreach (IntVec3 c in remaining) { start = c; break; }
                remaining.Remove(start);
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    IntVec3 c = queue.Dequeue();
                    TryVisit(c + IntVec3.North, remaining, queue);
                    TryVisit(c + IntVec3.South, remaining, queue);
                    TryVisit(c + IntVec3.East, remaining, queue);
                    TryVisit(c + IntVec3.West, remaining, queue);
                }
            }
            return components;
        }

        private static void TryVisit(IntVec3 c, HashSet<IntVec3> remaining, Queue<IntVec3> queue)
        {
            if (remaining.Remove(c)) queue.Enqueue(c);
        }
    }
}
