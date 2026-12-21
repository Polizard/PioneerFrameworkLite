using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Components;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// P0-1 批 B8 集成判据（2026-12-21）：真实 `SpaceGameComp` 容量准备/饱和分配/主线程落账链上，
    /// 验证逐轮精确方向余量、RCS 具体喷口（方向/燃料不足再分配）与操纵面耦合分配。
    /// </summary>
    public class P01ActuatorAllocationTests
    {
        private const double WheelCapacity = 100.0;

        private static SpaceAiRuntimeTestHost Host(out CelestialBodyManager mgr)
        {
            var host = new SpaceAiRuntimeTestHost();
            mgr = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools.Field(typeof(CelestialBodyManager), "bodiesById")!.GetValue(mgr)!;
            table[0] = table[0] with { gravitationalParameter = 1e-100 };
            return host;
        }

        private static SpaceEntityGroup NewGroup(SpaceAiRuntimeTestHost host, float maxAngularRate)
        {
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0, IsActive = true, IsMovable = true, IsCollidable = false,
                maxAngularRate = maxAngularRate,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(7_000_000, 0, 0),
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);
            return group;
        }

        private static SpacePart Part(int id, DVector3 position, float mass)
        {
            var part = new SpacePart
            {
                partId = id, defName = "PF_P01_AllocPart", positionShip = position,
                boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
            };
            part.AddComponent(new HullMassComponent { mass = mass });
            return part;
        }

        private static void Prepare(SpaceAiRuntimeTestHost host, double dt)
        {
            var prepare = AccessTools.Method(typeof(SpaceGameComp), "PrepareActualActuatorCapacities");
            Assert.NotNull(prepare);
            prepare!.Invoke(host.Space, new object[] { dt });
        }

        private static void ApplyAllocations(SpaceAiRuntimeTestHost host)
        {
            var apply = AccessTools.Method(typeof(SpaceGameComp), "ApplyActualControlAllocations");
            Assert.NotNull(apply);
            apply!.Invoke(host.Space, null);
        }

        private static void RunPhysics(SpaceAiRuntimeTestHost host, SpaceEntityGroup group, double dt = 2.0)
        {
            var method = AccessTools.Method(typeof(SpaceGameComp), "ComputeGroupPhysics");
            Assert.NotNull(method);
            var scratchType = typeof(SpaceGameComp).GetNestedType("GravityScratch", BindingFlags.NonPublic);
            Assert.NotNull(scratchType);
            object scratch = Activator.CreateInstance(scratchType!, true)!;
            var mgr = Current.Game.GetComponent<CelestialBodyManager>();
            Assert.NotNull(mgr);
            method!.Invoke(host.Space, new object[] { group, dt, 0.0, mgr, scratch, 1, (double?)null });
        }

        // ── 轮：精确方向余量（不再是保守标量 C−|h|） ─────────────────────

        [Fact]
        public void Wheel_PreciseDirectionalAllocation_UsesMomentumDirectionHeadroom()
        {
            using var host = Host(out _);
            var group = NewGroup(host, maxAngularRate: 0.5f);
            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
            };
            entity.SetParts(new List<SpacePart> { Part(1, DVector3.zero, 1000f) });
            host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);
            entity.wheelCapacity = WheelCapacity;
            entity.wheelMomentum = new DVector3(40, 0, 0);

            Prepare(host, 2.0);

            // 兼容字段仍是保守标量余量 60；实际饱和闸门的逐轴上限 = 方向包络 140。
            Assert.Equal(60.0, group.wheelImpulseCapacityBody.x, 9);
            Assert.Equal(140.0, group.actualActuatorImpulseCapacityBody.x, 9);
            Assert.Equal(1, group.wheelUnitCount);
            Assert.Equal(WheelCapacity, group.wheelUnitCapacities![0], 12);

            // 沿 +X 要 1 rad/s：额定能力（maxAngularRate=0.5）超量 ⇒ 饱和；精确方向余量 140 全可用。
            group.SetControlTargetOmega(new DVector3(1.0, 0.0, 0.0));
            RunPhysics(host, group, 2.0);

            Assert.True(group.controlTargetValid == false);
            Assert.Equal(140.0, group.pendingWheelImpulseBody.x, 9);
            double expectedOmega = 140.0 / group.InertiaResult.p1;
            Assert.Equal(expectedOmega, group.angularVelocity.x, 12);
            Assert.Equal(0.0, group.angularVelocity.y, 12);
            Assert.Equal(0.0, group.angularVelocity.z, 12);

            ApplyAllocations(host);
            Assert.Equal(-100.0, entity.wheelMomentum.x, 9);   // 40 − 140 = −100（恰在容量边缘）
            Assert.Equal(100.0, entity.wheelMomentum.magnitude, 9);
            Assert.Equal(0.0, group.pendingWheelImpulseBody.x, 12);
        }

        [Fact]
        public void Wheel_PerpendicularDirection_UsesExactHeadroomNotScalarReserve()
        {
            using var host = Host(out _);
            var group = NewGroup(host, maxAngularRate: 0.5f);
            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
            };
            entity.SetParts(new List<SpacePart> { Part(1, DVector3.zero, 1000f) });
            host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);
            // 实体只有一把轮字段；多轮分配在纯核测试覆盖；这里验证单轮 + 字段接线。
            entity.wheelCapacity = WheelCapacity;
            entity.wheelMomentum = new DVector3(0, 0, 80);

            Prepare(host, 2.0);
            // 沿 +X 的精确余量 = sqrt(100² − 80²) = 60（不是保守标量 100−80=20）。
            Assert.Equal(20.0, group.wheelImpulseCapacityBody.x, 9);
            Assert.Equal(60.0, group.actualActuatorImpulseCapacityBody.x, 9);

            group.SetControlTargetOmega(new DVector3(1.0, 0.0, 0.0));
            RunPhysics(host, group, 2.0);
            // 闸门按逐轴上限给 60；分配器沿 +X 也只能给 60。
            Assert.Equal(60.0, group.pendingWheelImpulseBody.x, 9);
        }

        // ── RCS：具体喷口方向 ────────────────────────────────────────────

        private static EngineComponentData RcsNozzle(ThrustAxis axis, float ve = 3000f, float flow = 1f)
            => new()
            {
                exhaustVelocity = ve, massFlowRate = flow, isVectoredRcs = true,
                thrustAxis = axis, propellantDefName = "PF_Propellant_TestRcs",
            };

        private static PropellantTankComponentData RcsTank(double kg, double capacity = 100.0)
            => new()
            {
                propellantDefName = "PF_Propellant_TestRcs", rcsSupply = true,
                massKg = kg, capacityKg = capacity,
            };

        [Fact]
        public void Rcs_NozzleDirection_OnlyMatchingNozzleDeliversTorque()
        {
            using var host = Host(out _);
            var group = NewGroup(host, maxAngularRate: 0.01f);
            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
            };
            // 两根喷口都沿 +X 推力（thrustAxis=Left ⇒ 推力 +X）：
            // A 在 +Y ⇒ τ=−Z；B 在 −Y ⇒ τ=+Z。A 带 10kg 工质罐 ⇒ 给 B 补 10kg 结构质量使质心在原点
            //（罐内燃料也计入惯量质量，见 EnsureInertia B4a）。
            var a = Part(1, new DVector3(0, 1, 0), 500f);
            a.AddComponent(RcsNozzle(ThrustAxis.Left));
            a.AddComponent(RcsTank(10.0));
            var b = Part(2, new DVector3(0, -1, 0), 510f);
            b.AddComponent(RcsNozzle(ThrustAxis.Left));
            entity.SetParts(new List<SpacePart> { a, b });
            host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);
            entity.wheelCapacity = 0.0;   // 只验证 RCS 喷口路径（默认真空轮容量会先吃掉需求）

            Prepare(host, 2.0);
            Assert.Equal(2, group.rcsNozzleCount);
            Assert.Equal(1, group.rcsFuelGroupCount);
            Assert.Equal(10.0, group.rcsFuelAvailableKg![0], 9);

            DVector3 tauA = group.rcsNozzleTorquePerNewton![0];
            DVector3 tauB = group.rcsNozzleTorquePerNewton![1];
            Assert.True(tauA.z < -0.5, $"A 应给 −Z 力矩，实际 {tauA}");
            Assert.True(tauB.z > 0.5, $"B 应给 +Z 力矩，实际 {tauB}");

            // 目标 10 rad/s：Izz≈1000 ⇒ 需求 10000 N·m·s；单喷口最大力矩冲量 = 3000N×2s×1m = 6000。
            // 只有 +Z 喷口能减小需求 ⇒ 最多交付 6000（旧逐轴容量会误以为 12000 并扣 3.33 kg）。
            Assert.True(group.InertiaResult.HasData, "inertia missing");
            Assert.Equal(12000.0, group.actualActuatorImpulseCapacityBody.z, 6);
            Assert.Equal(0.0, group.InertiaResult.comY, 9);
            group.SetControlTargetOmega(new DVector3(0.0, 0.0, 10.0));
            RunPhysics(host, group, 2.0);

            Assert.Equal(6000.0, group.pendingRcsImpulseBody.z, 6);
            Assert.Equal(0.0, group.pendingRcsImpulseBody.x, 9);
            // usedImpulse 单位 N·s：B（+Z）出满 3000 N × 2 s = 6000；A（−Z）方向相反必须为 0。
            Assert.Equal(0.0, group.rcsNozzleUsedImpulse![0], 6);
            Assert.Equal(6000.0, group.rcsNozzleUsedImpulse[1], 6);
            Assert.Equal(2.0, group.rcsFuelUsedKg![0], 9);        // 6000 N·s / 3000 m/s = 2 kg
            Assert.Equal(6000.0, BodyAngularMomentum(group).z, 6);

            ApplyAllocations(host);
            Assert.Equal(8.0, a.GetComponent<PropellantTankComponentData>()!.massKg, 9);
            Assert.Equal(6000.0, BodyAngularMomentum(group).z, 6);
        }

        [Fact]
        public void SurfaceCoupling_UsesBoxConstrainedLeastSquares_NotIndependentProjection()
        {
            using var host = Host(out _);
            var group = NewGroup(host, maxAngularRate: 0.5f);
            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
            };
            entity.SetParts(new List<SpacePart> { Part(1, DVector3.zero, 1000f) });
            host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);
            entity.wheelCapacity = 0.0;

            // 注入非正交通道列：P=(1,1,0)、R=(0,1,1)，Yaw=0；期望向量 = (100,0,0)（dt=2 ⇒ b=(50,0,0)）。
            // 盒约束最优：uP=1、uR=−0.5（应用 (1,0.5,−0.5)），而非逐通道投影的 u=(1,0)。
            group.controlTorqueColumnPitch = new DVector3(1, 1, 0);
            group.controlTorqueColumnRoll = new DVector3(0, 1, 1);
            group.controlTorqueColumnYaw = DVector3.zero;
            group.controlTorqueColumnsValid = true;
            group.actualActuatorImpulseCapacityBody = new DVector3(100, 0, 0);
            group.SetControlTargetOmega(new DVector3(1.0, 0.0, 0.0));
            RunPhysics(host, group, 2.0);

            Assert.Equal(1.0, group.flightControlCommand.x, 9);
            Assert.Equal(-0.5, group.flightControlCommand.y, 9);
            Assert.Equal(0.0, group.flightControlCommand.z, 12);
            // 表面命令下一步生效 ⇒ 本步不叠抽象 h_ctrl。
            Assert.Equal(0.0, group.angularVelocity.sqrMagnitude, 12);
        }

        private static DVector3 BodyAngularMomentum(SpaceEntityGroup group)
        {
            var r = group.InertiaResult;
            DVector3 w = group.angularVelocity;
            DVector3 wp = new(
                r.r00 * w.x + r.r10 * w.y + r.r20 * w.z,
                r.r01 * w.x + r.r11 * w.y + r.r21 * w.z,
                r.r02 * w.x + r.r12 * w.y + r.r22 * w.z);
            DVector3 hp = new(r.p1 * wp.x, r.p2 * wp.y, r.p3 * wp.z);
            return new DVector3(
                r.r00 * hp.x + r.r01 * hp.y + r.r02 * hp.z,
                r.r10 * hp.x + r.r11 * hp.y + r.r12 * hp.z,
                r.r20 * hp.x + r.r21 * hp.y + r.r22 * hp.z);
        }
    }
}
