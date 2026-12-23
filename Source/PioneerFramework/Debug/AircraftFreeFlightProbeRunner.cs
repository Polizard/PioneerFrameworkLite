using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// G4（单 part 小飞机真实飞行 27.6 km/s 撞 Rimata）的**配置矩阵探针**。
    /// 只做 Debug 遥测：不修改物理/气动/状态；四组配置顺序跑，自动清场。
    ///
    /// A：引力掩码 + 碰撞豁免 + 姿态保持（B2b2 现状基线）
    /// B：真实重力 + 姿态保持 + 碰撞开启
    /// C：引力掩码 + 无姿态保持 + 碰撞开启
    /// D：真实重力 + 无姿态保持 + 碰撞开启（G4 现状）
    ///
    /// 目的：区分“姿态保持缺失/气动旋转”与“引力/碰撞/参考系速度”三类原因。
    /// 日志前缀 [G4矩阵]。
    /// </summary>
    public static class AircraftFreeFlightProbeRunner
    {
        private sealed class Spec
        {
            public string Label;
            public bool FreeFlight;
            public bool ClearCollisionExempt;
            public bool HoldAttitude;
        }

        private static readonly Spec[] Specs =
        {
            new Spec { Label = "A 掩码+豁免+保持", FreeFlight = false, ClearCollisionExempt = false, HoldAttitude = true },
            new Spec { Label = "B 真实重力+保持+碰撞", FreeFlight = true, ClearCollisionExempt = false, HoldAttitude = true },
            new Spec { Label = "C 掩码+无保持+碰撞", FreeFlight = false, ClearCollisionExempt = true, HoldAttitude = false },
            new Spec { Label = "D 真实重力+无保持+碰撞(G4)", FreeFlight = true, ClearCollisionExempt = false, HoldAttitude = false },
        };

        private const int EARTH_BODY_ID = 1; // 与 DebugShipSpawner / 其它验收器同值
        private const double MaxSeconds = 60.0;
        private const double FirstWindowSeconds = 10.0;
        private const double FirstLogStep = 1.0;
        private const double LaterLogStep = 5.0;
        private const double FastLogSpeed = 1000.0;

        private static bool running;
        private static int configIndex;
        private static int groupId = -1;
        private static double startTick;
        private static double nextLogTime;
        private static double fastNextLogTime;
        private static double maxSpeed;
        private static double lastSpeed;
        private static double lastAltitude;
        private static bool lastAlive;
        private static int clearedGroups;

        private static readonly List<string> results = new();

        public static bool IsRunning => running;

        public static void Run()
        {
            if (running)
            {
                Log.Message("[G4矩阵] 已有探针在运行；忽略重复点击。");
                return;
            }
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null)
            {
                Log.Warning("[G4矩阵] 不在太空场景（缺 SpaceGameComp）。");
                return;
            }

            // 确保没有旧操舵输入/窗口参与这四组配置。
            if (SteeringController.IsOpen) Window_Steering.StopControl();
            if (Find.WindowStack.WindowOfType<Window_Steering>() is { } ws) ws.Close();

            sg.DesiredTimeScale = TimeScaleLevel.Normal;
            Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;

            // 清掉旧的无 Map 飞行控制棋（B2b2 验收棋会留在场上），避免四组互相撞或混入旧速度。
            clearedGroups = 0;
            ClearExistingFlightGroups(sg);

            results.Clear();
            configIndex = 0;
            running = true;
            Log.Message("[G4矩阵] 开始：A/B/C/D 四组配置顺序跑，每组最多 60 物理秒；不要按任何键。");
            StartConfig();
        }

        private static void ClearExistingFlightGroups(SpaceGameComp sg)
        {
            var doomed = new List<int>();
            foreach (var g in sg.GetAllGroups())
            {
                if (g == null || !g.IsActive || !g.useFlightControl) continue;
                if (g.GetLinkedMapComp() != null) continue;
                // 只清“无 Map 飞行控制棋”（调试飞机/旧真实飞行）；有 Map 船不动。
                doomed.Add(g.GroupId);
            }
            for (int i = 0; i < doomed.Count; i++)
            {
                sg.DestroyGroup(doomed[i], "G4矩阵探针清场：旧无Map飞行控制棋");
                clearedGroups++;
            }
            Log.Message($"[G4矩阵] 清场：销毁旧无Map飞行控制棋 {doomed.Count} 组。");
        }

        private static void StartConfig()
        {
            while (configIndex < Specs.Length)
            {
                var spec = Specs[configIndex];
                var sg = Current.Game?.GetComponent<SpaceGameComp>();
                if (sg == null) { FinishAll("缺 SpaceGameComp"); return; }

                var g = DebugShipSpawner.SpawnAircraftDebug(freeFlight: spec.FreeFlight);
                if (g == null)
                {
                    results.Add($"{spec.Label}：生成失败");
                    Log.Message($"[G4矩阵][{spec.Label}] 生成失败；跳过。");
                    configIndex++;
                    continue;
                }
                if (spec.ClearCollisionExempt) g.exemptPlanetCollision = false;
                if (spec.HoldAttitude) g.SetControlTargetOmega(DVector3.zero);

                groupId = g.GroupId;
                startTick = TimeScaleManager.GetPhysicsTickSafe();
                nextLogTime = 0.0;
                fastNextLogTime = 0.0;
                maxSpeed = 0.0;
                lastSpeed = 0.0;
                lastAltitude = AltitudeOf(sg, g);
                lastAlive = true;

                double gravIgnored = g.IsGravityIgnored(EARTH_BODY_ID) ? 1.0 : 0.0;
                Log.Message($"[G4矩阵][{spec.Label}] 开始 G{g.GroupId}：freeFlight={spec.FreeFlight} "
                    + $"hold={spec.HoldAttitude} exempt={g.exemptPlanetCollision} gravIgnored={gravIgnored} "
                    + $"useFlightControl={g.useFlightControl} alt={lastAltitude:F1} m |vSys|={g.CurrentOrbit.velocitySystem.magnitude:F2} "
                    + $"|vBody|={g.velocityBody.magnitude:F2} |ω|={g.angularVelocity.magnitude:F4} "
                    + $"targetValid={g.controlTargetValid} sas={SteeringController.SasKind}");
                return;
            }
            FinishAll("正常完成");
        }

        public static void Tick()
        {
            if (!running) return;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { FinishAll("SpaceGameComp 消失"); return; }
            var g = sg.GetGroupById(groupId);
            if (g == null || !g.IsActive)
            {
                FinishConfig("已销毁");
                return;
            }

            if (Specs[configIndex].HoldAttitude && !g.controlTargetValid)
                g.SetControlTargetOmega(DVector3.zero);

            double tick = TimeScaleManager.GetPhysicsTickSafe();
            double elapsed = tick - startTick;
            lastAlive = true;
            lastAltitude = AltitudeOf(sg, g);
            lastSpeed = g.velocityBody.magnitude;
            if (lastSpeed > maxSpeed) maxSpeed = lastSpeed;

            if (elapsed >= MaxSeconds)
            {
                sg.DestroyGroup(groupId, "G4矩阵探针超时清场");
                FinishConfig("超时存活");
                return;
            }

            if (elapsed >= nextLogTime)
            {
                LogState(sg, g, elapsed);
                nextLogTime = elapsed + (elapsed < FirstWindowSeconds ? FirstLogStep : LaterLogStep);
            }
            if (lastSpeed > FastLogSpeed && elapsed >= fastNextLogTime)
            {
                LogState(sg, g, elapsed);
                fastNextLogTime = elapsed + 0.5;
            }
        }

        private static void LogState(SpaceGameComp sg, SpaceEntityGroup g, double elapsed)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            var earth = mgr?.GetBodyById(EARTH_BODY_ID);
            bool hasRuntime = mgr != null && mgr.TryGetCelestialRuntime(out _);
            double offP = 0.0, offV = 0.0;
            if (hasRuntime && mgr != null)
            {
                var off = mgr.BodyFrameOffset(EARTH_BODY_ID, TimeScaleManager.GetPhysicsTickSafe());
                offP = off.Position.magnitude;
                offV = off.Velocity.magnitude;
            }
            string probe = sg.DebugProbeGroupAero(g.GroupId);
            Log.Message($"[G4矩阵][{Specs[configIndex].Label}] t={elapsed:F1} alt={AltitudeOf(sg, g):F1} "
                + $"|vSys|={g.CurrentOrbit.velocitySystem.magnitude:F2} |vBody|={g.velocityBody.magnitude:F2} "
                + $"|ω|={g.angularVelocity.magnitude:F4} sas={SteeringController.SasKind} "
                + $"exempt={g.exemptPlanetCollision} gravIgnored={g.IsGravityIgnored(EARTH_BODY_ID)} "
                + $"targetValid={g.controlTargetValid} cmd=({g.flightControlCommand.x:F3},{g.flightControlCommand.y:F3},{g.flightControlCommand.z:F3}) "
                + $"runtime={hasRuntime} offPos={offP:F0} offVel={offV:F3} bodyR={(earth != null ? earth.radius : 0.0):F0} "
                + $"AERO={probe}");
        }

        private static double AltitudeOf(SpaceGameComp sg, SpaceEntityGroup g)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            var earth = mgr?.GetBodyById(EARTH_BODY_ID);
            double r = earth != null ? earth.radius : 0.0;
            return g.positionBody.magnitude - r;
        }

        private static void FinishConfig(string status)
        {
            var spec = Specs[Math.Min(configIndex, Specs.Length - 1)];
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg != null && groupId >= 0 && sg.GetGroupById(groupId) is { } live)
                sg.DestroyGroup(live.GroupId, "G4矩阵探针清场：" + status);
            string line = $"{spec.Label}：{status}，max|vBody|={maxSpeed:F1} m/s，最后 alt={lastAltitude:F1} m，最后 |vBody|={lastSpeed:F1} m/s，最后存活={lastAlive}";
            results.Add(line);
            Log.Message($"[G4矩阵][{spec.Label}] 结算：{status}｜max|vBody|={maxSpeed:F1} m/s｜最后alt={lastAltitude:F1} m｜最后|vBody|={lastSpeed:F1} m/s｜最后存活={lastAlive}");
            groupId = -1;
            configIndex++;
            StartConfig();
        }

        private static void FinishAll(string why)
        {
            running = false;
            Log.Message($"[G4矩阵] 全部结束（{why}）｜清场旧棋={clearedGroups}｜请把以上 [G4矩阵] 行发我。");
            for (int i = 0; i < results.Count; i++)
                Log.Message($"[G4矩阵] 汇总 {i + 1}/{results.Count}：{results[i]}");
            configIndex = 0;
            groupId = -1;
        }
    }
}
