using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// G-03 起飞上升段监视：固定时长/高度的上升燃烧结束后给出明确 PASS/FAIL；
    /// 玩家手动接管（操舵输入已按 D10 结束燃烧）视为成功交接。不动重力/碰撞豁免。
    /// </summary>
    public static class TakeoffAscentMonitor
    {
        private sealed class ActiveAscent
        {
            public int GroupId;
            public int BodyId;
            public double StartTick;
            public double PlannedDv;
            public double Duration;
            public double TargetAltitude;
            public int StepLogs;
        }

        private static readonly List<ActiveAscent> active = new();

        public static int ActiveCount => active.Count;

        public static bool IsTracking(int groupId)
        {
            for (int i = 0; i < active.Count; i++)
                if (active[i].GroupId == groupId) return true;
            return false;
        }

        public static void Begin(int groupId, int bodyId, double startTick,
            double plannedDv, double duration, double targetAltitude)
        {
            for (int i = active.Count - 1; i >= 0; i--)
                if (active[i].GroupId == groupId) active.RemoveAt(i);
            active.Add(new ActiveAscent
            {
                GroupId = groupId,
                BodyId = bodyId,
                StartTick = startTick,
                PlannedDv = plannedDv,
                Duration = duration,
                TargetAltitude = targetAltitude,
            });
        }

        /// <summary>验收/测试清场时取消跟踪，避免把主动销毁当成上升失败。</summary>
        public static void Cancel(int groupId)
        {
            for (int i = active.Count - 1; i >= 0; i--)
                if (active[i].GroupId == groupId) active.RemoveAt(i);
        }

        public static void Tick()
        {
            if (active.Count == 0) return;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { active.Clear(); return; }
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            double now = TimeScaleManager.GetPhysicsTickSafe();

            for (int i = active.Count - 1; i >= 0; i--)
            {
                ActiveAscent a = active[i];
                SpaceEntityGroup? group = sg.GetGroupById(a.GroupId);
                if (group == null || !group.IsActive)
                {
                    Finish(a, false, $"group 消失/失活（t={now - a.StartTick:F1}s）");
                    active.RemoveAt(i);
                    continue;
                }

                var body = mgr?.GetBodyById(a.BodyId);
                double altitude = body != null ? group.positionBody.magnitude - body.radius : double.NaN;
                double elapsed = now - a.StartTick;

                if (a.StepLogs < 4)
                {
                    a.StepLogs++;
                    DVector3 mainAxis = sg.GetMainThrustAxisSystem(group);
                    double alignDeg = mainAxis.sqrMagnitude > 1e-12 && group.burnDirectionSystem.sqrMagnitude > 1e-12
                        ? System.Math.Acos(System.Math.Max(-1.0, System.Math.Min(1.0,
                            DVector3.Dot(mainAxis.normalized, group.burnDirectionSystem.normalized)))) * 180.0 / System.Math.PI
                        : double.NaN;
                    Log.Message($"[PFL Ascent·步] G{a.GroupId} t={elapsed:F1}s alt={altitude:F0}m v={group.velocityBody.magnitude:F1}m/s " +
                                $"f={group.burnDbgF:F0}N m={group.burnDbgMass:F1}kg aCmd={group.burnCommandAccel:F2} " +
                                $"dv={group.appliedBurnDV:F1}/{a.PlannedDv:F1} align={alignDeg:F1}° burn={group.HasActiveBurn}");
                }

                if (elapsed >= a.Duration)
                {
                    bool dvOk = group.appliedBurnDV >= a.PlannedDv - System.Math.Max(1.0, a.PlannedDv * 0.01);
                    bool altOk = double.IsFinite(altitude) && altitude >= a.TargetAltitude;
                    Finish(a, dvOk && altOk,
                        $"t={elapsed:F1}s alt={altitude:F0}m/{a.TargetAltitude:F0}m dv={group.appliedBurnDV:F1}/{a.PlannedDv:F1} burn={group.HasActiveBurn}");
                    active.RemoveAt(i);
                    continue;
                }

                if (!group.HasActiveBurn)
                {
                    if (SteeringController.IsOpen && SteeringController.GroupId == a.GroupId)
                    {
                        Log.Message($"[PFL Ascent] G{a.GroupId} 玩家手动接管（t={elapsed:F1}s，alt={altitude:F0}m）；上升段移交。");
                        Messages.Message($"飞船 {a.GroupId} 上升段已由玩家接管。", MessageTypeDefOf.TaskCompletion, false);
                    }
                    else
                    {
                        Finish(a, false, $"燃烧提前结束（t={elapsed:F1}s，剩余Δv={group.remainingBurnDV:F1}，alt={altitude:F0}m）");
                    }
                    active.RemoveAt(i);
                }
            }
        }

        private static void Finish(ActiveAscent a, bool pass, string detail)
        {
            string verdict = pass ? "PASS" : "FAIL";
            Log.Message($"[PFL Ascent] G{a.GroupId} {verdict}：{detail}");
            Messages.Message($"起飞上升段 {verdict}：{detail}",
                pass ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }
    }
}
