using System;
using System.Collections.Generic;
using PioneerFramework.Components;
using PioneerFramework.Launch;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **气动总验收·游戏内一键测试（2026-12-27，最终实机冒烟用）**。
    ///
    /// 设计口径：
    ///   · 同步段：复用 B1 盒 / B2a 翼面 / B2b1 操纵面纯表自检，另加**组合角精确**与**控制偏转精确**回归
    ///     （与逐翼精确求和比对；当前 T2 翼组精确模型的核心判据）；
    ///   · 实机段（等物理步，自动结算）：① 单 part 调试飞机（地球 5 km 大气：T2 表/操纵面/推进/真实评估 +
    ///     Pitch 指令 ⇒ 实际操纵面偏转）；② 多 part 无 aeroDef 船（地球 5 km 大气：Phase3 自动 T2 + 包络盒）；
    ///     ③ 真空单 part 船（Phase3 自动 T2 flag 置位，但大气外惰性 ⇒ 不建表）；
    ///   · 自动清场（只清本按钮生成的组）；不改生产逻辑；日志前缀 `[气动总验收]`；
    ///   · **不覆盖（显式 UNCHECKED）**：Map/Mappart 体素面与包络表（由 MappartAeroTests/MapVoxel 验收覆盖）、
    ///     再入热/动压/过载、actuatorTorqueNm。
    /// 挂在既有每物理步钩子 `DebugShipSpawner.TickSimpleCcdDemoOneClick`（Debug 文件；无新增后端调用点）。
    /// </summary>
    public static class AeroFinalAcceptanceRunner
    {
        private const int EARTH_BODY_ID = 1;
        private const int MaxWaitSteps = 30;

        private enum Stage
        {
            Idle,
            AircraftWait,
            AircraftControl,
            MultiPartWait,
            VacuumWait,
        }

        private static Stage stage;
        private static int groupId = -1;
        private static int stageSteps;
        private static int pass, fail;
        private static readonly List<int> spawned = new List<int>();

        public static bool IsRunning => stage != Stage.Idle;

        public static void Run()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null)
            {
                Log.Warning("[气动总验收] 不在太空场景（缺 SpaceGameComp）");
                return;
            }
            if (IsRunning)
            {
                Messages.Message("气动总验收已在跑；等自动结果。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (PhysicsChangeAcceptanceRunner.IsRunning || AttitudeTorqueAcceptanceRunner.IsRunning ||
                AircraftAcceptanceRunner.IsRunning || AircraftFreeFlightProbeRunner.IsRunning)
            {
                Messages.Message("有其它物理/飞行验收在跑 ⇒ 先等它结束（避免抢场景/时间基）。",
                    MessageTypeDefOf.RejectInput, false);
                return;
            }

            sg.DesiredTimeScale = TimeScaleLevel.Normal;
            Current.Game?.GetComponent<TimeScaleManager>()?.SetNormalMode();
            Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;

            pass = fail = 0;
            stageSteps = 0;
            groupId = -1;
            spawned.Clear();
            Log.Message("[气动总验收] ═══ 开始：纯表同步段 → 单part飞机 → 多part大气 → 真空惰性；自动清场 ═══");

            try
            {
                RunPureChecks(sg);
            }
            catch (Exception e)
            {
                Check(false, "纯表同步段异常", e.GetType().Name + ": " + e.Message);
                Log.Error("[气动总验收] 纯表段异常：" + e);
            }
            try
            {
                BeginAircraft(sg);
            }
            catch (Exception e)
            {
                Check(false, "实机段启动异常", e.GetType().Name + ": " + e.Message);
                Log.Error("[气动总验收] 实机段启动异常：" + e);
                CleanupAll();
                Finish();
            }
        }

        public static void Tick()
        {
            if (stage == Stage.Idle) return;
            try
            {
                stageSteps++;
                switch (stage)
                {
                    case Stage.AircraftWait: TickAircraftWait(); break;
                    case Stage.AircraftControl: TickAircraftControl(); break;
                    case Stage.MultiPartWait: TickMultiPartWait(); break;
                    case Stage.VacuumWait: TickVacuumWait(); break;
                }
            }
            catch (Exception e)
            {
                Check(false, "气动总验收运行异常", e.GetType().Name + ": " + e.Message);
                Log.Error("[气动总验收] 异常：" + e);
                CleanupAll();
                Finish();
            }
        }

        // ── 同步段：纯表 + 精确组合角 ───────────────────────────────────

        private static void RunPureChecks(SpaceGameComp sg)
        {
            try
            {
                GroupAeroCoreAcceptanceRunner.Run();
                pass += GroupAeroCoreAcceptanceRunner.LastPass;
                fail += GroupAeroCoreAcceptanceRunner.LastFail;
            }
            catch (Exception e)
            {
                fail++;
                Log.Error("[气动总验收] B1 纯表自检异常：" + e);
            }
            try
            {
                WingAeroAcceptanceRunner.Run();
                pass += WingAeroAcceptanceRunner.LastPass;
                fail += WingAeroAcceptanceRunner.LastFail;
            }
            catch (Exception e)
            {
                fail++;
                Log.Error("[气动总验收] B2a 翼面自检异常：" + e);
            }
            try
            {
                FlightControlAcceptanceRunner.Run();
                pass += FlightControlAcceptanceRunner.LastPass;
                fail += FlightControlAcceptanceRunner.LastFail;
            }
            catch (Exception e)
            {
                fail++;
                Log.Error("[气动总验收] B2b1 操纵面自检异常：" + e);
            }

            CheckCombinedExact();
            CheckControlCombinedExact();
        }

        private static AeroAirfoilTable Airfoil()
        {
            var slices = new List<AeroAirfoilSlice>();
            foreach (double mach in new[] { 0.0, 0.5, 1.0, 2.0, 5.0 })
            {
                var alphas = new double[37];
                var cls = new double[37];
                var cds = new double[37];
                for (int i = 0; i < 37; i++)
                {
                    alphas[i] = -180.0 + i * 10.0;
                    cls[i] = 0.1 * alphas[i];
                    cds[i] = 0.02;
                }
                slices.Add(new AeroAirfoilSlice(mach, 4.0, alphas, cls, cds, 0.5));
            }
            if (!AeroAirfoilTable.TryBuild(slices, out var table) || table == null)
                throw new InvalidOperationException("test airfoil build failed");
            return table;
        }

        private static (AeroBoxElement[] boxes, List<AeroWingElement> wings) BuildCombinedGeometry()
        {
            var airfoil = Airfoil();
            var boxes = new[]
            {
                new AeroBoxElement(DVector3.zero, DVector3.right, DVector3.up, DVector3.forward,
                    0.35 * 2 * 2, 0.35 * 2 * 6, 0.35 * 2 * 2),
            };
            var wings = new List<AeroWingElement>
            {
                new(new DVector3(0, 0.6, 0), DVector3.right, DVector3.forward, DVector3.up,
                    16.0, 12.0, airfoil),
            };
            for (int i = 1; i < 5; i++)
            {
                double x = (i % 2 == 0 ? 1 : -1) * (3.0 + i);
                var span = DVector3.Rotate(DVector3.right, DQuaternion.AngleAxis(0.25 * i, DVector3.forward));
                wings.Add(new AeroWingElement(new DVector3(x, 0.4 + 0.1 * i, -1.0 * i),
                    span, DVector3.forward, DVector3.up, 2.0, 3.0, airfoil));
            }
            return (boxes, wings);
        }

        private static DVector3 UnitDir(double alphaDeg, double betaDeg)
        {
            double a = alphaDeg * (Math.PI / 180.0);
            double b = betaDeg * (Math.PI / 180.0);
            double ca = Math.Cos(a), sa = Math.Sin(a);
            double cb = Math.Cos(b), sb = Math.Sin(b);
            return new DVector3(sb * ca, sa, cb * ca);
        }

        private static void CheckCombinedExact()
        {
            var (boxes, wings) = BuildCombinedGeometry();
            if (!GroupAeroTable.TryBuild(boxes, wings, 1, out var table) || table == null)
            {
                Check(false, "组合角精确（5翼+盒 vs 逐翼求和）", "TryBuild 失败");
                return;
            }
            const double speed = 100.0, rho = 1.225, sound = 340.0, mass = 1800.0;
            const double mach = speed / sound;
            double maxRelForce = 0.0, maxRelTorque = 0.0;
            foreach (double ai in new[] { -30.0, -15.0, 0.0, 15.0, 30.0 })
            foreach (double bi in new[] { -30.0, -15.0, 0.0, 15.0, 30.0 })
            {
                var u = UnitDir(ai, bi);
                double q = 0.5 * rho * speed * speed;
                DVector3 fqExact = DVector3.zero, mqExact = DVector3.zero;
                foreach (var b in boxes)
                {
                    var fb = b.ForcePerQ(u);
                    fqExact += fb;
                    mqExact += AeroMath.Cross(b.center, fb);
                }
                foreach (var w in wings)
                {
                    if (!w.TryForcePerQ(u, mach, out var fw, out var mw)) throw new Exception("per-wing TryForcePerQ failed");
                    fqExact += fw;
                    mqExact += mw;
                }
                DVector3 exactForce = fqExact * q;
                DVector3 exactTorque = mqExact * q;
                if (!table.TryEvaluate(u * speed, DQuaternion.identity, rho, sound, mass, 0.0,
                        DVector3.zero, out var accel, out var torque))
                    throw new Exception("table TryEvaluate failed");
                DVector3 tableForce = accel * mass;
                double relF = (tableForce - exactForce).magnitude / exactForce.magnitude;
                double relT = exactTorque.magnitude > 1e-9
                    ? (torque - exactTorque).magnitude / exactTorque.magnitude
                    : (torque.magnitude > 1e-9 ? 1.0 : 0.0);
                if (relF > maxRelForce) maxRelForce = relF;
                if (relT > maxRelTorque) maxRelTorque = relT;
            }
            Check(maxRelForce < 1e-9 && maxRelTorque < 1e-9, "组合角精确（5翼+盒 vs 逐翼求和）",
                $"maxRelForce={maxRelForce:E2} maxRelTorque={maxRelTorque:E2}");
        }

        private static void CheckControlCombinedExact()
        {
            var (boxes, wings) = BuildCombinedGeometry();
            var airfoil = wings[0].airfoil;
            wings[1] = new AeroWingElement(wings[1].position, wings[1].axisSpan, wings[1].axisChord,
                wings[1].axisNormal, wings[1].area, wings[1].span, airfoil,
                AeroWingElement.ChannelPitch, 25.0 * Math.PI / 180.0, 2.4);
            wings[2] = new AeroWingElement(wings[2].position, wings[2].axisSpan, wings[2].axisChord,
                wings[2].axisNormal, wings[2].area, wings[2].span, airfoil,
                AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 4.0, 1.0);
            wings[3] = new AeroWingElement(wings[3].position, wings[3].axisSpan, wings[3].axisChord,
                wings[3].axisNormal, wings[3].area, wings[3].span, airfoil,
                AeroWingElement.ChannelRoll, 20.0 * Math.PI / 180.0, 4.0, -1.0);
            if (!GroupAeroTable.TryBuild(boxes, wings, 1, out var table) || table == null)
            {
                Check(false, "控制偏转组合角精确（含升力+阻力导数）", "TryBuild 失败");
                return;
            }
            const double speed = 100.0, rho = 1.225, sound = 340.0, mass = 1800.0;
            const double mach = speed / sound;
            var control = new DVector3(0.4, -0.3, 0.25);
            var com = new DVector3(0.2, -0.1, 0.3);
            double maxRelForce = 0.0, maxRelTorque = 0.0;
            foreach (var (ai, bi) in new[] { (25.0, 30.0), (-30.0, -30.0), (5.0, -15.0) })
            {
                var u = UnitDir(ai, bi);
                double q = 0.5 * rho * speed * speed;
                DVector3 fqExact = DVector3.zero, mqExact = DVector3.zero;
                foreach (var b in boxes)
                {
                    var fb = b.ForcePerQ(u);
                    fqExact += fb;
                    mqExact += AeroMath.Cross(b.center, fb);
                }
                foreach (var w in wings)
                {
                    if (!w.TryForcePerQ(u, mach, out var fw, out var mw)) throw new Exception("per-wing base failed");
                    fqExact += fw; mqExact += mw;
                }
                for (int ch = 0; ch < 3; ch++)
                {
                    double s = ch == 0 ? control.x : ch == 1 ? control.y : control.z;
                    if (s == 0.0) continue;
                    double absS = s < 0 ? -s : s;
                    foreach (var w in wings)
                    {
                        if (!w.TryControlForcePerQ(u, mach, ch + 1, out var fw, out var mw))
                            throw new Exception("per-wing control lift failed");
                        if (!w.TryControlDragForcePerQ(u, mach, ch + 1, out var dfw, out var dmw))
                            throw new Exception("per-wing control drag failed");
                        fqExact += fw * s + dfw * absS;
                        mqExact += mw * s + dmw * absS;
                    }
                }
                DVector3 exactForce = fqExact * q;
                DVector3 exactTorque = mqExact * q - DVector3.Cross(com, exactForce);
                if (!table.TryEvaluate(u * speed, DQuaternion.identity, rho, sound, mass, 0.0, com, control,
                        out var accel, out var torque))
                    throw new Exception("table TryEvaluate(control) failed");
                DVector3 tableForce = accel * mass;
                double relF = (tableForce - exactForce).magnitude / exactForce.magnitude;
                double relT = (torque - exactTorque).magnitude / exactTorque.magnitude;
                if (relF > maxRelForce) maxRelForce = relF;
                if (relT > maxRelTorque) maxRelTorque = relT;
            }
            Check(maxRelForce < 1e-9 && maxRelTorque < 1e-9, "控制偏转组合角精确（含升力+阻力导数）",
                $"maxRelForce={maxRelForce:E2} maxRelTorque={maxRelTorque:E2}");
        }

        // ── 实机段 ①：单 part 调试飞机（大气） ─────────────────────────

        private static void BeginAircraft(SpaceGameComp sg)
        {
            // 用隔离经纬度（避开用户/旧验收器停在 (0,0) 的调试飞机），避免同点碰撞。
            var group = DebugShipSpawner.SpawnAircraftDebug(freeFlight: false, latRad: 0.31, lonRad: 1.07);
            if (group == null)
            {
                Check(false, "单part飞机生成", "SpawnAircraftDebug 返回 null（见前一条日志）");
                BeginMultiPart(sg);
                return;
            }
            groupId = group.GroupId;
            spawned.Add(groupId);
            group.flightControlCommand = DVector3.zero;
            stageSteps = 0;
            stage = Stage.AircraftWait;
            Log.Message($"[气动总验收] ① 单part飞机 G{groupId} 已生成（地球 5 km 隔离点），等下一物理步建 T2 表…");
        }

        private static void TickAircraftWait()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            var group = sg?.GetGroupById(groupId);
            if (sg == null || group == null)
            {
                Check(false, "单part飞机存活", "组已消失");
                CleanupGroup(sg, groupId);
                BeginMultiPart(sg);
                return;
            }
            bool tableBuilt = group.useAeroTable && group.aeroTable != null;
            if (!tableBuilt && stageSteps < MaxWaitSteps) return;
            if (!tableBuilt)
            {
                Check(false, "单part飞机 T2 表已建",
                    $"超时 {MaxWaitSteps} 步：useAeroTable={group.useAeroTable} table={group.aeroTable != null}");
                CleanupGroup(sg, groupId);
                BeginMultiPart(sg);
                return;
            }

            var table = group.aeroTable!;
            Check(group.aeroInMediumThisStep, "单part飞机在大气介质内", $"aeroInMedium={group.aeroInMediumThisStep}");
            Check(table.hasControlSurfaces, "单part飞机 hasControlSurfaces");
            Check(group.useFlightControl, "单part飞机 useFlightControl");
            Check(group.aeroTableSourceKind == AeroTableSourceKind.SinglePartBox,
                "单part飞机 T2 来源=SinglePartBox", $"source={group.aeroTableSourceKind}");
            Check(group.aeroTableGeometryVersion == group.GeometryVersion, "单part飞机表版本=GeometryVersion",
                $"tableV={group.aeroTableGeometryVersion} geomV={group.GeometryVersion}");
            bool propulsion = false;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = sg.GetEntityById(eid);
                if (entity != null && entity.HasPropulsionData) { propulsion = true; break; }
            }
            Check(propulsion, "单part飞机推进数据存在");
            string probe = sg.DebugProbeGroupAero(groupId);
            Check(probe.StartsWith("ok=True"), "单part飞机真实 TryEvaluate 探针", probe);

            group.flightControlCommand = new DVector3(0.5, 0.0, 0.0);
            stageSteps = 0;
            stage = Stage.AircraftControl;
            Log.Message("[气动总验收] ① 发出 Pitch 指令 0.5，等物理步推动操纵面实际偏转…");
        }

        private static void TickAircraftControl()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            var group = sg?.GetGroupById(groupId);
            if (sg == null || group == null)
            {
                Check(false, "单part飞机控制响应", "组已消失");
                CleanupGroup(sg, groupId);
                BeginMultiPart(sg);
                return;
            }
            bool moved = group.flightControlActual.x > 0.05;
            if (!moved && stageSteps < MaxWaitSteps) return;
            Check(moved, "单part飞机 Pitch 指令 ⇒ 操纵面实际偏转",
                $"actual=({group.flightControlActual.x:F3},{group.flightControlActual.y:F3},{group.flightControlActual.z:F3}) command=({group.flightControlCommand.x:F3},0,0) steps={stageSteps}");
            string probe = sg.DebugProbeGroupAero(groupId);
            Check(probe.StartsWith("ok=True"), "单part飞机偏转后 TryEvaluate 仍 ok", probe);
            group.flightControlCommand = DVector3.zero;
            CleanupGroup(sg, groupId);
            BeginMultiPart(sg);
        }

        // ── 实机段 ②：多 part 无 aeroDef 船（大气 ⇒ 包络盒） ───────────

        private static void BeginMultiPart(SpaceGameComp sg)
        {
            var group = SpawnSurfaceTestGroup(sg, multiPart: true, altitude: 5000.0, out _);
            if (group == null)
            {
                Check(false, "多part船生成", "SpawnSurfaceTestGroup 返回 null");
                BeginVacuum(sg);
                return;
            }
            groupId = group.GroupId;
            spawned.Add(groupId);
            stageSteps = 0;
            stage = Stage.MultiPartWait;
            Log.Message($"[气动总验收] ② 多part船 G{groupId} 已生成（地球 5 km，2 parts，无 aeroDef），等下一物理步建包络盒表…");
        }

        private static void TickMultiPartWait()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            var group = sg?.GetGroupById(groupId);
            if (sg == null || group == null)
            {
                Check(false, "多part船存活", "组已消失");
                CleanupGroup(sg, groupId);
                BeginVacuum(sg);
                return;
            }
            bool tableBuilt = group.useAeroTable && group.aeroTable != null;
            if (!tableBuilt && stageSteps < MaxWaitSteps) return;
            if (!tableBuilt)
            {
                Check(false, "多part船 T2 包络盒表已建",
                    $"超时 {MaxWaitSteps} 步：useAeroTable={group.useAeroTable} table={group.aeroTable != null} inMedium={group.aeroInMediumThisStep}");
                CleanupGroup(sg, groupId);
                BeginVacuum(sg);
                return;
            }
            var table = group.aeroTable!;
            Check(group.aeroInMediumThisStep, "多part船在大气介质内", $"aeroInMedium={group.aeroInMediumThisStep}");
            Check(group.aeroTableSourceKind == AeroTableSourceKind.EnvelopeBox,
                "多part船 T2 来源=EnvelopeBox", $"source={group.aeroTableSourceKind}");
            Check(table.hasGeometry, "多part船包络盒表有几何");
            Check(!table.hasControlSurfaces, "无 aeroDef 多part船无操纵面表");
            string probe = sg.DebugProbeGroupAero(groupId);
            Check(probe.StartsWith("ok=True"), "多part船真实 TryEvaluate 探针", probe);
            CleanupGroup(sg, groupId);
            BeginVacuum(sg);
        }

        // ── 实机段 ③：真空单 part 船（Phase3 自动 T2 flag + 惰性无表） ──

        private static void BeginVacuum(SpaceGameComp sg)
        {
            var group = SpawnSurfaceTestGroup(sg, multiPart: false, altitude: 5_000_000.0, out _);
            if (group == null)
            {
                Check(false, "真空船生成", "SpawnSurfaceTestGroup 返回 null");
                Finish();
                return;
            }
            groupId = group.GroupId;
            spawned.Add(groupId);
            stageSteps = 0;
            stage = Stage.VacuumWait;
            Log.Message($"[气动总验收] ③ 真空船 G{groupId} 已生成（地球 5000 km 高度，无大气），等下一物理步验惰性跳过…");
        }

        private static void TickVacuumWait()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            var group = sg?.GetGroupById(groupId);
            if (sg == null || group == null)
            {
                Check(false, "真空船存活", "组已消失");
                CleanupGroup(sg, groupId);
                Finish();
                return;
            }
            if (stageSteps < 2) return;
            Check(group.useAeroTable, "真空船 Phase3 自动选择 T2（useAeroTable=true）",
                $"useAeroTable={group.useAeroTable} aeroCheckV={group.aeroDefCheckVersion} geomV={group.GeometryVersion}");
            Check(!group.aeroInMediumThisStep, "真空船 aeroInMediumThisStep=false",
                $"inMedium={group.aeroInMediumThisStep}");
            Check(group.aeroTable == null, "真空船不建表（大气外惰性）",
                $"table={(group.aeroTable == null ? "null" : "present")}");
            Check(group.aeroTableSourceKind == AeroTableSourceKind.None, "真空船未解析来源（Kind=None）",
                $"source={group.aeroTableSourceKind}");
            CleanupGroup(sg, groupId);
            Finish();
        }

        // ── 测试用铺场/清场 ─────────────────────────────────────────────

        private static SpaceEntityGroup? SpawnSurfaceTestGroup(SpaceGameComp sg, bool multiPart, double altitude,
            out int entityId)
        {
            entityId = -1;
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            var earth = mgr?.GetBodyById(EARTH_BODY_ID);
            if (mgr == null || earth == null) return null;
            double omega = GetSurfaceState.RotationOmega(mgr, EARTH_BODY_ID);
            double tick = TimeScaleManager.GetPhysicsTickSafe();
            var (pos, velSurf) = SurfaceFrame.SurfaceState(earth.radius + altitude, 0.31, 1.07, omega, tick);
            DVector3 up = pos.normalized;
            DVector3 east = SurfaceFrame.SurfaceVelocity(pos, omega).normalized;
            if (!(east.sqrMagnitude > 0.5) || !(up.sqrMagnitude > 0.5)) return null;
            DVector3 velocity = velSurf + east * 50.0;
            var group = DebugShipSpawner.CreateShipNoMap(sg, Faction.OfPlayer?.loadID ?? 0, pos,
                new DVector3(4, 2, 6), Quaternion.identity, multiPart ? "气动总验收·多part" : "气动总验收·真空",
                velocity, 500f, quiet: true);
            if (group == null) return null;
            group.exemptPlanetCollision = true;
            if (!group.SetGravityMask(new List<int> { EARTH_BODY_ID }))
            {
                Log.Warning("[气动总验收] 测试组引力掩码设置失败（可能已闩锁）");
                return null;
            }
            SpaceEntity? entity = null;
            foreach (int eid in group.GetEntityIds())
            {
                entityId = eid;
                entity = sg.GetEntityById(eid);
                break;
            }
            if (entity == null) return null;
            if (multiPart)
            {
                var p1 = new SpacePart
                {
                    partId = 1, defName = "PF_ShipPart_Cube", positionShip = DVector3.zero,
                    boundsSizeShip = new DVector3(4, 2, 6), hp = 200f
                };
                p1.AddComponent(new HullMassComponent { mass = 500f });
                var p2 = new SpacePart
                {
                    partId = 2, defName = "PF_ShipPart_Cube", positionShip = new DVector3(3.0, 0.5, 0.0),
                    boundsSizeShip = new DVector3(2, 2, 2), hp = 100f
                };
                p2.AddComponent(new HullMassComponent { mass = 100f });
                entity.SetParts(new List<SpacePart> { p1, p2 });
            }
            return group;
        }

        private static void CleanupGroup(SpaceGameComp? sg, int id)
        {
            if (id < 0 || sg == null) return;
            if (sg.GetGroupById(id) != null)
                sg.DestroyGroup(id, "气动总验收·清场");
            spawned.Remove(id);
            if (groupId == id) groupId = -1;
        }

        private static void CleanupAll()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            for (int i = spawned.Count - 1; i >= 0; i--)
            {
                int id = spawned[i];
                if (sg != null && sg.GetGroupById(id) != null)
                    sg.DestroyGroup(id, "气动总验收·清场");
            }
            spawned.Clear();
            groupId = -1;
        }

        private static void Check(bool ok, string what, string detail = "")
        {
            if (ok) pass++; else fail++;
            Log.Message($"[气动总验收] {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? "：" + detail : "")}");
        }

        private static void Finish()
        {
            CleanupAll();
            stage = Stage.Idle;
            stageSteps = 0;
            string verdict = fail == 0 && pass > 0 ? "PASS" : "FAIL";
            Log.Message($"[气动总验收] ═══════════ 结论：{verdict}（PASS={pass} FAIL={fail}）═══════════");
            Log.Message("[气动总验收] 覆盖：纯表（B1盒/B2a翼面/B2b1操纵面/组合角精确+控制偏导精确）｜" +
                "实机单part飞机（T2表+操纵面+推进+真实TryEvaluate+Pitch实际偏转）｜" +
                "实机多part大气（Phase3自动T2+EnvelopeBox）｜真空（Phase3自动T2+惰性不建表）；已自动清场。");
            Log.Message("[气动总验收] UNCHECKED（本按钮不验）：Map/Mappart 体素面与包络表（由 MappartAeroTests/MapVoxel 验收覆盖）、" +
                "再入热/动压/过载、actuatorTorqueNm。");
            Messages.Message($"气动总验收：{verdict}（PASS={pass} FAIL={fail}；详见日志 [气动总验收]）",
                fail == 0 ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }
    }
}
