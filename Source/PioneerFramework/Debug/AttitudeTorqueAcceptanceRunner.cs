using System;
using System.Collections.Generic;
using PioneerFramework.Components;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **P0-1 力矩闭环·游戏内一键验收（2026-12-20）**。
    ///
    /// 按钮只负责布置两艘单件测试船（1000 kg、2×2×2 立方体 ⇒ 各向同性惯量；
    /// `maxAngularRate=0.5` def 覆盖 ⇒ 能力 0.5 rad/s，不依赖 τ_ref 具体数值）：
    ///   · 快路径：目标 0.25 rad/s（能力内）；
    ///   · 饱和：目标 1.0 rad/s（超额定 0.5；验收把测试船的动量轮容量钉成额定，
    ///     所以实际能力=额定，饱和按实际能力夹到 0.5）。
    ///     ⚠ SpaceEntity 默认会按质量自动给 wheelCapacity（1000 kg → 500000）；
    ///     若不钉容量，B7a/B8 实际轮分支会把目标 1.0 完整给出来，验收会假红。
    /// 之后等下一个物理步，让真实的
    /// `ApplySteering → StepAllGroupsWheel → ComputeGroupPhysics → ApplyAttitudeClosure`
    /// 消费目标，读实际 `angularVelocity` 出 PASS/FAIL 并自动清场。
    ///
    /// 挂在既有每物理步钩子 `DebugShipSpawner.TickSimpleCcdDemoOneClick`（Debug 文件；
    /// 不新增后端调用点；空闲时第一行返回）。仅 Debug 测试代码，不改生产物理。
    /// </summary>
    public static class AttitudeTorqueAcceptanceRunner
    {
        private const double FastTarget = 0.25;
        private const double SaturatedTarget = 1.0;
        private const float Cap = 0.5f;
        private const double Tolerance = 1e-9;
        private const int MaxSteps = 10;
        private const int TestBodyId = 0;   // 根帧；位置取远场，行星碰撞豁免

        private static bool pending;
        private static int fastGroupId = -1, satGroupId = -1;
        private static int waitedSteps;
        private static readonly List<int> spawned = new();

        public static bool IsRunning => pending;

        /// <summary>调试菜单按钮入口：布置两艘测试船并等下一物理步自动结算。</summary>
        public static void Run()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null)
            {
                Log.Warning("[P0-1力矩闭环] 不在太空场景（缺 SpaceGameComp）");
                return;
            }
            if (pending)
            {
                Messages.Message("P0-1 姿态力矩闭环验收已在跑：等自动结算即可。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            Cleanup(sg);
            // 用户可能是在暂停/0× 下点的按钮 ⇒ 强制推进物理（与物理动刀验收同口径）。
            sg.DesiredTimeScale = TimeScaleLevel.Normal;
            Current.Game?.GetComponent<TimeScaleManager>()?.SetNormalMode();
            Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;

            int faction = Faction.OfPlayer?.loadID ?? 0;
            var basePos = new DVector3(1.2e9, 6.0e8, 0);
            var fast = CreateShip(sg, faction, basePos);
            var sat = CreateShip(sg, faction, basePos + new DVector3(0, 1.0e5, 0));
            if (fast == null || sat == null)
            {
                Cleanup(sg);
                return;
            }
            fastGroupId = fast.GroupId;
            satGroupId = sat.GroupId;
            // 旧验收器没检查惯量：若这里没有得到有效惯量，P0-1 根本不进力矩闭环（宿主会直接写目标 ω）。
            bool fastInertia = fast.InertiaResult.HasData;
            bool satInertia = sat.InertiaResult.HasData;
            Log.Message($"[P0-1力矩闭环] 诊断：G{fast.GroupId} inertia={fastInertia} maxRate={fast.maxAngularRate:F3}；"
                + $"G{sat.GroupId} inertia={satInertia} maxRate={sat.maxAngularRate:F3}；"
                + $"cachedComp={(SpaceGameComp.GetCached() == sg)}");
            if (!fastInertia || !satInertia)
            {
                Log.Error("[P0-1力矩闭环] 测试船惯量无效 ⇒ 不能验证 P0-1；请查测试船/实体注册，不冒充通过。");
                Cleanup(sg);
                return;
            }
            fast.SetControlTargetOmega(new DVector3(FastTarget, 0, 0));
            sat.SetControlTargetOmega(new DVector3(SaturatedTarget, 0, 0));
            waitedSteps = 0;
            pending = true;
            Log.Message($"[P0-1力矩闭环] 已布置：快路径 G{fastGroupId} 目标 {FastTarget}（能力 {Cap}）；"
                + $"饱和 G{satGroupId} 目标 {SaturatedTarget}（能力 {Cap}）。等下一物理步自动结算并清场。");
            Messages.Message("P0-1 姿态力矩闭环验收已在跑：下一物理步出 PASS/FAIL（看日志）。",
                MessageTypeDefOf.RejectInput, false);
        }

        /// <summary>每物理步结束后调用（挂在既有 Debug 钩子）；空闲第一行返回。</summary>
        public static void Tick()
        {
            if (!pending) return;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { pending = false; return; }
            var fast = sg.GetGroupById(fastGroupId);
            var sat = sg.GetGroupById(satGroupId);
            if (fast == null || sat == null)
            {
                Log.Warning($"[P0-1力矩闭环] 测试船已不在（G{fastGroupId}/G{satGroupId}），中止并清场。");
                Finish(sg, false, "测试船已不在");
                return;
            }
            if (fast.controlTargetValid || sat.controlTargetValid)
            {
                if (++waitedSteps >= MaxSteps)
                {
                    Log.Warning($"[P0-1力矩闭环] 等 {MaxSteps} 个物理步仍未见控制目标被消费 ⇒ FAIL（检查物理步是否推进）。");
                    Finish(sg, false, "目标未被消费");
                }
                return;
            }

            bool fastOk = Math.Abs(fast.angularVelocity.x - FastTarget) <= Tolerance
                && Math.Abs(fast.angularVelocity.y) <= Tolerance
                && Math.Abs(fast.angularVelocity.z) <= Tolerance;
            // B7a/B8：饱和分支按实际执行器能力夹紧。测试船在 CreateShip 里把动量轮容量钉成
            // inertia.p1 * Cap（实际能力=额定 0.5），所以期望仍是 0.5；bypass rated 的旧口径已过时。
            bool satOk = Math.Abs(sat.angularVelocity.x - Cap) <= Tolerance
                && Math.Abs(sat.angularVelocity.y) <= Tolerance
                && Math.Abs(sat.angularVelocity.z) <= Tolerance;
            double fastAngle = RotationAngleDeg(fast.CurrentOrbit.rotation);
            double satAngle = RotationAngleDeg(sat.CurrentOrbit.rotation);
            Log.Message($"[P0-1力矩闭环] 诊断：G{sat.GroupId} inertia={sat.InertiaResult.HasData} "
                + $"actualCap=({sat.actualActuatorImpulseCapacityBody.x:F3},{sat.actualActuatorImpulseCapacityBody.y:F3},{sat.actualActuatorImpulseCapacityBody.z:F3}) "
                + $"wheels={sat.wheelUnitCount} rcs={sat.rcsNozzleCount} surfaces={sat.controlTorqueColumnsValid}");
            Log.Message($"[P0-1力矩闭环] {(fastOk ? "PASS" : "FAIL")} 快路径：目标 {FastTarget} → "
                + $"ω=({fast.angularVelocity.x:F6},{fast.angularVelocity.y:F6},{fast.angularVelocity.z:F6})"
                + $"（期望 {FastTarget}）｜旋转≈{fastAngle:F2}°");
            Log.Message($"[P0-1力矩闭环] {(satOk ? "PASS" : "FAIL")} 饱和：目标 {SaturatedTarget}、实际轮容量=额定 {Cap} → "
                + $"ω=({sat.angularVelocity.x:F6},{sat.angularVelocity.y:F6},{sat.angularVelocity.z:F6})"
                + $"（期望 {Cap}）｜旋转≈{satAngle:F2}°");
            Finish(sg, fastOk && satOk, $"fast={fast.angularVelocity.x:F6} sat={sat.angularVelocity.x:F6}");
        }

        private static SpaceEntityGroup? CreateShip(SpaceGameComp sg, int factionId, DVector3 pos)
        {
            int groupId = sg.AllocGroupId();
            int entityId = sg.AllocEntityId();
            var group = new SpaceEntityGroup(groupId, factionId)
            {
                IsActive = true, IsMovable = true, IsCollidable = false, CelestialBodyId = TestBodyId,
                exemptPlanetCollision = true, maxAngularRate = Cap,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)pos,
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            sg.RegisterGroup(group);

            var entity = new SpaceEntity(entityId, factionId)
            {
                GroupId = groupId, HasMap = false, IsCollidable = false, IsMovable = true,
                IsAffectedByGravity = false, CanInteract = false,
            };
            var part = new SpacePart
            {
                partId = 1, defName = "P0_1_TorqueTest", positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            entity.SetParts(new List<SpacePart> { part });
            sg.RegisterEntity(entity);
            group.AddEntity(entityId);
            // SpaceEntity 默认按质量自动给 wheelCapacity=500000；不钉住的话 B7a/B8 实际轮分支
            // 会把目标 1.0 直接给满。钉成 inertia.p1 * Cap ⇒ 实际能力=额定，饱和验收才有意义。
            var inertia = group.InertiaResult;
            if (inertia.HasData)
                entity.wheelCapacity = inertia.p1 * Cap;
            spawned.Add(groupId);
            return group;
        }

        private static double RotationAngleDeg(DQuaternion q)
        {
            double w = Math.Min(1.0, Math.Abs(q.w));
            return 2.0 * Math.Acos(w) * (180.0 / Math.PI);
        }

        private static void Finish(SpaceGameComp sg, bool pass, string detail)
        {
            Log.Message($"[P0-1力矩闭环] 结论：{(pass ? "PASS" : "FAIL")}（{(pass ? "2/2" : "未全过")}；{detail}）");
            Messages.Message($"P0-1 姿态力矩闭环：{(pass ? "PASS" : "FAIL")}（看日志）",
                pass ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.NegativeEvent, false);
            Cleanup(sg);
            pending = false;
        }

        private static void Cleanup(SpaceGameComp sg)
        {
            for (int i = 0; i < spawned.Count; i++)
            {
                var g = sg?.GetGroupById(spawned[i]);
                if (g != null) sg!.DestroyGroup(spawned[i], "P0-1 力矩闭环验收清场");
            }
            spawned.Clear();
            fastGroupId = satGroupId = -1;
            waitedSteps = 0;
        }
    }
}
