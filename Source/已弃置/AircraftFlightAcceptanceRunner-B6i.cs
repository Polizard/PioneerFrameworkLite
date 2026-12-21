using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// B6i：真实飞行一键自检（调试）。直接驱动既有引擎/操纵面接口，验证真实重力下的
    /// 高度上升、燃料消耗、操纵面偏转；不经 HUD/按键，不改物理公式。
    /// </summary>
    public static class AircraftFlightAcceptanceRunner
    {
        private const double RunSeconds = 10.0;
        private static int groupId = -1;
        private static double startPhysicsTick;
        private static double lastPhysicsTick;
        private static double startAltitude;
        private static double startFuel;
        private static MethodInfo? thrustMethod;

        public static void Run()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { Log.Warning("[B6飞行自检] 不在太空场景"); return; }
            if (SteeringController.IsOpen) Window_Steering.StopControl();
            var group = DebugShipSpawner.SpawnAircraftFlightDemo();
            if (group == null) { Log.Error("[B6飞行自检] 生成失败"); return; }
            thrustMethod ??= AccessTools.Method(typeof(SpaceGameComp), "ApplyNoMapManualThrust");
            if (thrustMethod == null) { Log.Error("[B6飞行自检] ApplyNoMapManualThrust 不存在"); return; }
            group.flightControlCommand = new DVector3(-0.2, 0.0, 0.0);
            group.controlTargetValid = false;
            groupId = group.GroupId;
            startPhysicsTick = TimeScaleManager.GetPhysicsTickSafe();
            lastPhysicsTick = startPhysicsTick;
            startAltitude = Altitude(group);
            startFuel = Fuel(group);
            Log.Message($"[B6飞行自检] 开始 G{groupId} 起始高度={startAltitude:F1}m 燃料={startFuel:F2}kg；"
                + "10 物理秒后判高度/燃料/操纵面（SAS/keys 不参与；按物理 tick 计时）。");
        }

        public static void Tick()
        {
            if (groupId < 0) return;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            var group = sg?.GetGroupById(groupId);
            if (sg == null || group == null)
            {
                Log.Error("[B6飞行自检] 组/场景丢失，终止");
                groupId = -1;
                return;
            }
            double nowPhysics = TimeScaleManager.GetPhysicsTickSafe();
            if (nowPhysics - startPhysicsTick >= RunSeconds)
            {
                double alt = Altitude(group);
                double fuel = Fuel(group);
                double surfaces = group.flightControlActual.magnitude;
                bool ok = alt > startAltitude + 10.0 && fuel < startFuel - 0.1 && surfaces > 0.01;
                double speed = group.CurrentOrbit.velocitySystem.magnitude;
                double pending = group.pendingImpulse.magnitude;
                bool burning = group.HasActiveBurn;
                bool landed = group.landed;
                bool steering = SteeringController.IsOpen;
                string line = $"[B6飞行自检] {(ok ? "PASS" : "FAIL")} G{groupId} "
                    + $"起始高度={startAltitude:F1}m 终高度={alt:F1}m 起始燃料={startFuel:F2}kg 终燃料={fuel:F2}kg "
                    + $"操纵面={surfaces:F3} 目标有效={group.controlTargetValid} "
                    + $"速度={speed:F1}m/s pending={pending:F2} 燃烧={burning} landed={landed} steeringOpen={steering}";
                // B6l：自检结束清理控制命令/尾冲量，避免调试命令在测试后继续影响飞机。
                group.flightControlCommand = DVector3.zero;
                group.flightTrimCommand = DVector3.zero;
                group.controlTargetValid = false;
                group.pendingImpulse = DVector3.zero;
                if (ok) Log.Message(line); else Log.Error(line);
                groupId = -1;
                return;
            }
            group.flightControlCommand = new DVector3(-0.2, 0.0, 0.0);
            group.controlTargetValid = false;
            double dt = nowPhysics - lastPhysicsTick;
            if (dt > 0.0)
            {
                lastPhysicsTick = nowPhysics;
                thrustMethod!.Invoke(sg, new object[] { group, dt });
            }
        }

        private static double Altitude(SpaceEntityGroup group)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            var earth = mgr?.GetBodyById(1);
            return earth == null ? double.NaN
                : group.CurrentOrbit.positionSystem.v.magnitude - earth.radius;
        }

        private static double Fuel(SpaceEntityGroup group)
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return 0.0;
            double sum = 0.0;
            foreach (int eid in group.GetEntityIds())
            {
                var e = sg.GetEntityById(eid);
                if (e != null) sum += e.TotalPropellantMass;
            }
            return sum;
        }
    }
}
