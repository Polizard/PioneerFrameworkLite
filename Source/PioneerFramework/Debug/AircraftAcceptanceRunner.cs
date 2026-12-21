using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **B2b2 单 part 翼面飞机·生成+自检（2026-12-20；B3b 真评估；B3c 测试组保稳）**。
    /// 生成 XML 调试飞机（地球 5 km），等下一物理步检查：T2 表建立、`hasControlSurfaces`、
    /// `useFlightControl`、`HasPropulsionData`，再做真实 TryEvaluate 探针；通过后把飞机留在场上供手动飞行。
    /// B3c：测试组忽略地球引力（不让它掉进行星）、无手动输入时每步把 P0-1 目标设为 0（姿态保持）；
    /// 只改调试组行为，不改气动表/公式/XML。
    /// 挂在既有每物理步钩子 `DebugShipSpawner.TickSimpleCcdDemoOneClick`（Debug 文件；无新增后端调用点）。
    /// </summary>
    public static class AircraftAcceptanceRunner
    {
        private const int MaxSteps = 10;
        private static bool pending;
        private static int groupId = -1;
        private static int waitedSteps;
        private static int readyTicks;
        private static readonly List<int> heldGroups = new List<int>();

        public static bool IsRunning => pending;

        public static void Run()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null)
            {
                Log.Warning("[B2b2飞机] 不在太空场景（缺 SpaceGameComp）");
                return;
            }
            if (pending)
            {
                Messages.Message("B2b2 飞机生成/自检已在跑；等自动结果。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            sg.DesiredTimeScale = TimeScaleLevel.Normal;
            Current.Game?.GetComponent<TimeScaleManager>()?.SetNormalMode();
            Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;

            var group = DebugShipSpawner.SpawnAircraftDebug();
            if (group == null)
            {
                Log.Error("[B2b2飞机] 生成失败（见前一条日志）");
                return;
            }
            groupId = group.GroupId;
            if (!heldGroups.Contains(groupId)) heldGroups.Add(groupId);
            // B3d：目标必须在**第一个物理步之前**就位；B3c 只在 Tick（物理步之后）设置，
            // 第一步无目标，单侧 Roll 操纵面在第一步先把 ω 推到 4 rad/s，随后 P0-1 只能饱和。
            group.SetControlTargetOmega(DVector3.zero);
            waitedSteps = 0;
            readyTicks = 0;
            pending = true;
            Log.Message($"[B2b2飞机] G{groupId} 生成完成，等下一物理步检查 T2/操纵面/飞行控制（不自动清场）；"
                + "测试组忽略地球引力，无手动输入时 P0-1 目标=0（姿态保持；目标已在生成时置位）。");
            Messages.Message("B2b2 飞机生成完成：下一物理步出 T2/操纵面/飞行控制自检结果（看日志）；"
                + "测试组忽略引力并姿态保持，手动键时让出控制。",
                MessageTypeDefOf.TaskCompletion, false);
        }

        public static void Tick()
        {
            ApplyHolds();
            if (!pending) return;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            var group = sg?.GetGroupById(groupId);
            if (sg == null || group == null)
            {
                Log.Error($"[B2b2飞机] G{groupId} 已不存在，生成/自检中止。");
                pending = false;
                return;
            }

            var table = group.aeroTable;
            bool propulsion = false;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = sg.GetEntityById(eid);
                if (entity != null && entity.HasPropulsionData) { propulsion = true; break; }
            }
            bool gravityIgnored = group.IsGravityIgnored(group.CelestialBodyId);
            double omega = group.angularVelocity.magnitude;
            if (group.useAeroTable && table != null && table.hasControlSurfaces && group.useFlightControl && propulsion)
            {
                readyTicks++;
                if (readyTicks < 2) return;   // 让真正的一次物理步先跑 T2 评估（B3b：表建好不再冒充气动生效）
                string probe = sg.DebugProbeGroupAero(groupId);
                if (!probe.StartsWith("ok=True"))
                {
                    Log.Error($"[B2b2飞机] FAIL G{groupId}：T2 真实评估失败：{probe}（飞机保留用于诊断）。");
                    pending = false;
                    return;
                }
                if (!gravityIgnored || omega > 0.1)
                {
                    Log.Error($"[B2b2飞机] FAIL G{groupId}：测试组未保持（gravityIgnored={gravityIgnored}, "
                        + $"|ω|={omega:F4} rad/s，目标阈值 0.1）；AERO PROBE {probe}；"
                        + $"flightControlCommand=({group.flightControlCommand.x:F3},"
                        + $"{group.flightControlCommand.y:F3},{group.flightControlCommand.z:F3})，"
                        + $"useFlightControl={group.useFlightControl}；飞机保留用于诊断。");
                    pending = false;
                    return;
                }
                Log.Message($"[B2b2飞机] PASS G{groupId}：T2 表已建、hasControlSurfaces=true、"
                    + $"useFlightControl=true、propulsion=true、gravityIgnored=true、|ω|={omega:F4} rad/s；"
                    + $"AERO PROBE {probe}；操纵面通道速率=({table.controlPitchRate:F2},"
                    + $"{table.controlRollRate:F2},{table.controlYawRate:F2})/s。飞机留在场上，手动键试飞。");
                Messages.Message("B2b2/B3a/B3b/B3c 翼面飞机自检 PASS：T2 真实评估通过；测试组忽略引力并姿态保持，"
                    + "手动键时让出控制；飞机留在场上。",
                    MessageTypeDefOf.TaskCompletion, false);
                pending = false;
                return;
            }

            waitedSteps++;
            if (waitedSteps <= MaxSteps) return;
            Log.Error($"[B2b2飞机] FAIL G{groupId}：超时未建表/未启用飞行控制/无推进（useAeroTable={group.useAeroTable}, "
                + $"table={(table == null ? "null" : "present")}, hasControlSurfaces={(table != null && table.hasControlSurfaces)}, "
                + $"useFlightControl={group.useFlightControl}, propulsion={propulsion}, gravityIgnored={gravityIgnored}, "
                + $"|ω|={omega:F4}）。飞机保留用于诊断。");
            pending = false;
        }

        /// <summary>B3c 测试组保稳：无手动飞行通道输入时，每步让 P0-1 以 ω=0 为目标（快路径/饱和由 P0-1 自己判）。
        /// 手动键按下时 `flightControlCommand` 非零，这里不抢，保留操纵面手动飞行。</summary>
        private static void ApplyHolds()
        {
            if (heldGroups.Count == 0) return;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            for (int i = heldGroups.Count - 1; i >= 0; i--)
            {
                int gid = heldGroups[i];
                var g = sg?.GetGroupById(gid);
                if (g == null) { heldGroups.RemoveAt(i); continue; }
                if (!g.useFlightControl) continue;
                if (g.flightControlCommand.sqrMagnitude > 1e-12) continue;
                if (!g.controlTargetValid) g.SetControlTargetOmega(DVector3.zero);
            }
        }
    }
}
