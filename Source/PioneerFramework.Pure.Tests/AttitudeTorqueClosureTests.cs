using System;
using System.Runtime.CompilerServices;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// P0-1 力矩闭环纯数学判据（2026-12-20）：能力内快路径=原目标逐位；超量饱和=限幅积分；
    /// 外力矩小=被快路径抵消、无目标=自由积分、无惯量=不适用。能力基准 = `RateForMoment(p)` / def override。
    /// </summary>
    public class AttitudeTorqueClosureTests
    {
        private static InertiaTensor.InertiaResult Inertia(double p1 = 1000.0, double p2 = 500.0, double p3 = 200.0)
            => new()
            {
                HasData = true, p1 = p1, p2 = p2, p3 = p3,
                r00 = 1.0, r11 = 1.0, r22 = 1.0,
                type = InertiaTensor.InertiaType.Axisymmetric,
            };

        private static double Cap(double p) => InertiaTensor.RateForMoment(p);

        [Fact]
        public void FastPath_WithinCapability_ReturnsTargetExactly()
        {
            var r = Inertia();
            double cap = Cap(r.p1) * 0.5;
            var target = new DVector3(cap, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f);

            Assert.True(res.Applicable);
            Assert.True(res.HasTarget);
            Assert.True(res.FastPath);
            Assert.False(res.Saturated);
            Assert.Equal(target.x, res.NewOmegaWorld.x, 12);
            Assert.Equal(0.0, res.NewOmegaWorld.y, 12);
            Assert.Equal(0.0, res.NewOmegaWorld.z, 12);
        }

        [Fact]
        public void FastPath_AtCapability_IsStillFast()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var target = new DVector3(cap, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f);
            Assert.True(res.FastPath);
            Assert.Equal(cap, res.NewOmegaWorld.x, 12);
        }

        [Fact]
        public void Saturated_ActualActuatorCap_ClampsToActual()
        {
            var r = Inertia();
            double rated = Cap(r.p1);
            var target = new DVector3(rated * 2.0, 0, 0);
            var actual = new DVector3(r.p1 * 0.1, 0, 0);   // 实际执行器只给 0.1 rad/s 的角冲量
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f, actual, true);
            Assert.True(res.Saturated);
            Assert.Equal(0.1, res.NewOmegaWorld.x, 12);
        }

        [Fact]
        public void FastPath_WithinRated_IgnoresClampedActualActuatorCap()
        {
            var r = Inertia();
            var target = new DVector3(Cap(r.p1) * 0.5, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f, DVector3.zero, true);
            Assert.True(res.FastPath);
            Assert.Equal(target.x, res.NewOmegaWorld.x, 12);   // 快路径规则：能力内直接设目标
        }

        [Fact]
        public void FastPath_WithActualGate_WithinActual_IsStillFast()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var target = new DVector3(cap * 0.5, 0, 0);
            var actual = new DVector3(r.p1 * cap * 0.6, 0, 0);   // 实际够 0.6 rad/s > 需求 0.5
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f, actual, true, true, useActualForFull: true);
            Assert.True(res.FastPath);
            Assert.False(res.Saturated);
            Assert.Equal(target.x, res.NewOmegaWorld.x, 12);
        }

        [Fact]
        public void FastPath_WithActualGate_ActualInsufficient_SaturatesAndClampsActual()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var target = new DVector3(cap * 0.5, 0, 0);
            var actual = new DVector3(r.p1 * cap * 0.25, 0, 0);  // 实际只够 0.25 rad/s
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f, actual, true, true, useActualForFull: true);
            Assert.False(res.FastPath);
            Assert.True(res.Saturated);
            Assert.Equal(cap * 0.25, res.NewOmegaWorld.x, 12);
        }

        [Fact]
        public void Saturated_SuppressControl_ReturnsDesiredImpulseAndIntegratesOnlyExternal()
        {
            var r = Inertia();
            double rated = Cap(r.p1);
            var target = new DVector3(rated * 2.0, 0, 0);
            var actual = new DVector3(r.p1 * 0.1, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f, actual, true, false);
            Assert.True(res.Saturated);
            Assert.Equal(100.0, res.DesiredControlImpulseBody.x, 9);
            Assert.Equal(0.0, res.NewOmegaWorld.x, 12);   // 分配器本步不叠 h_ctrl，操纵面下一步产生力矩
        }

        [Fact]
        public void Saturated_ReversingFullRate_OnlyAppliesOneCapability()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var current = new DVector3(-cap, 0, 0);
            var target = new DVector3(cap, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, current, true, target,
                DVector3.zero, 2.0, -1f);

            Assert.True(res.Applicable);
            Assert.True(res.Saturated);
            Assert.False(res.FastPath);
            Assert.Equal(0.0, res.NewOmegaWorld.x, 12);   // −cap + cap/step，不能一步到 +cap
        }

        [Fact]
        public void Saturated_TargetBeyondCapability_ClampsToCapability()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var target = new DVector3(cap * 2.0, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f);
            Assert.True(res.Saturated);
            Assert.Equal(cap, res.NewOmegaWorld.x, 12);
        }

        [Fact]
        public void ExternalTorque_Small_IsCancelledByFastPath()
        {
            var r = Inertia();
            double dt = 2.0;
            double hCapX = r.p1 * Cap(r.p1);
            var ext = new DVector3(hCapX * 0.5 / dt, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, DVector3.zero,
                ext, dt, -1f);
            Assert.True(res.FastPath);
            Assert.False(res.Saturated);
            Assert.Equal(0.0, res.NewOmegaWorld.magnitude, 12);
        }

        [Fact]
        public void ExternalTorque_Large_SaturatesAndIntegrates()
        {
            var r = Inertia();
            double dt = 2.0;
            double cap = Cap(r.p1);
            var ext = new DVector3(r.p1 * cap * 2.0 / dt, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, DVector3.zero,
                ext, dt, -1f);
            Assert.True(res.Saturated);
            Assert.False(res.FastPath);
            Assert.Equal(cap, res.NewOmegaWorld.x, 12);   // (2·hcap − hcap)/p1 = cap
        }

        [Fact]
        public void NoTarget_ExternalTorque_IntegratesFreely()
        {
            var r = Inertia();
            double dt = 2.0;
            var ext = new DVector3(300.0, 100.0, 50.0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, false, DVector3.zero,
                ext, dt, -1f);
            Assert.True(res.Applicable);
            Assert.False(res.HasTarget);
            Assert.False(res.Saturated);
            Assert.Equal(ext.x * dt / r.p1, res.NewOmegaWorld.x, 12);
            Assert.Equal(ext.y * dt / r.p2, res.NewOmegaWorld.y, 12);
            Assert.Equal(ext.z * dt / r.p3, res.NewOmegaWorld.z, 12);
        }

        [Fact]
        public void NoTarget_NoExternal_IsUnchangedExactly()
        {
            var r = Inertia();
            var current = new DVector3(0.1, -0.2, 0.3);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, current, false, DVector3.zero,
                DVector3.zero, 2.0, -1f);
            Assert.True(res.Applicable);
            Assert.Equal(current.x, res.NewOmegaWorld.x, 12);
            Assert.Equal(current.y, res.NewOmegaWorld.y, 12);
            Assert.Equal(current.z, res.NewOmegaWorld.z, 12);
        }

        [Fact]
        public void NoInertia_IsNotApplicable()
        {
            var r = Inertia();
            r.HasData = false;
            var target = new DVector3(0.1, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f);
            Assert.False(res.Applicable);
            Assert.Equal(target.x, res.NewOmegaWorld.x, 12);
        }

        [Fact]
        public void DefOverride_ReplacesRateCapability()
        {
            var r = Inertia();
            const float overrideRate = 0.5f;
            var within = new DVector3(0.25, 0, 0);
            var fast = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, within,
                DVector3.zero, 2.0, overrideRate);
            Assert.True(fast.FastPath);

            var beyond = new DVector3(1.0, 0, 0);
            var sat = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, beyond,
                DVector3.zero, 2.0, overrideRate);
            Assert.True(sat.Saturated);
            Assert.Equal(overrideRate, sat.NewOmegaWorld.x, 12);
        }

        [Fact]
        public void Rotation_IsRespectedInSaturatedStep()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            DQuaternion q = DQuaternion.AngleAxis(0.6, DVector3.up);
            DVector3 targetBody = new(cap * 2.0, 0, 0);
            DVector3 targetWorld = DVector3.Rotate(targetBody, q);
            var res = AttitudeTorqueClosure.Step(r, q, DVector3.zero, true, targetWorld,
                DVector3.zero, 2.0, -1f);
            Assert.True(res.Saturated);
            DVector3 expected = DVector3.Rotate(new DVector3(cap, 0, 0), q);
            Assert.Equal(expected.x, res.NewOmegaWorld.x, 10);
            Assert.Equal(expected.y, res.NewOmegaWorld.y, 10);
            Assert.Equal(expected.z, res.NewOmegaWorld.z, 10);
        }

        // ── ECC-1：显式 Full/Partial 映射不得改变既有需求/能力/交付字段 ──

        [Fact]
        public void Ecc1_Full_KeepsDemandCapabilityAndFastPathMapping()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var target = new DVector3(cap * 0.5, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f);

            Assert.True(res.FastPath);
            Assert.False(res.Saturated);
            Assert.Equal(r.p1 * target.x, res.DemandPrincipal.x, 12);
            Assert.Equal(r.p1 * cap, res.CapabilityPrincipal.x, 12);
            Assert.Equal(0.0, res.DesiredControlImpulseBody.sqrMagnitude);
        }

        [Fact]
        public void Ecc1_Partial_KeepsFullDemandRatedCapabilityAndClampedDelivery()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var target = new DVector3(cap * 2.0, 0, 0);
            var actual = new DVector3(r.p1 * 0.1, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f, actual, true);

            Assert.False(res.FastPath);
            Assert.True(res.Saturated);
            Assert.Equal(r.p1 * target.x, res.DemandPrincipal.x, 12);
            Assert.Equal(r.p1 * cap, res.CapabilityPrincipal.x, 12);
            Assert.Equal(actual.x, res.DesiredControlImpulseBody.x, 12);
            Assert.Equal(0.0, res.DesiredControlImpulseBody.y, 12);
            Assert.Equal(0.0, res.DesiredControlImpulseBody.z, 12);
        }

        [Fact]
        public void EccScalars_FastPath_DemandEqualsDeliveredAndResidualZero()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var target = new DVector3(cap * 0.5, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f);

            Assert.True(res.FastPath);
            Assert.Equal(r.p1 * target.x, res.DemandMagnitude, 12);
            Assert.Equal(res.DemandMagnitude, res.DeliveredMagnitude, 12);
            Assert.Equal(0.0, res.ResidualMagnitude, 12);
        }

        [Fact]
        public void EccScalars_Saturated_DeliveredClampedAndResidualPositive()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var target = new DVector3(cap * 2.0, 0, 0);
            var actual = new DVector3(r.p1 * 0.1, 0, 0);
            var res = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero, true, target,
                DVector3.zero, 2.0, -1f, actual, true);

            Assert.True(res.Saturated);
            Assert.Equal(r.p1 * target.x, res.DemandMagnitude, 12);
            Assert.Equal(r.p1 * 0.1, res.DeliveredMagnitude, 12);
            Assert.True(res.ResidualMagnitude > 0.0);
            Assert.Equal(res.DemandMagnitude - res.DeliveredMagnitude, res.ResidualMagnitude, 9);
        }

        private static long s_stepSink;

        [Fact]
        public void Step_DoesNotAllocateOnManagedHeap()
        {
            var r = Inertia();
            double cap = Cap(r.p1);
            var fast = new DVector3(cap * 0.5, 0, 0);
            var saturated = new DVector3(cap * 2.0, 0, 0);

            _ = MeasureStepAllocations(in r, fast, saturated, 20_000);
            Assert.Equal(0L, MeasureStepAllocations(in r, fast, saturated, 100_000));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long MeasureStepAllocations(in InertiaTensor.InertiaResult r,
            DVector3 fast, DVector3 saturated, int iterations)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            double checksum = 0.0;
            var actual = new DVector3(r.p1 * Cap(r.p1) * 0.75, 0, 0);
            for (int i = 0; i < iterations; i++)
            {
                var a = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero,
                    true, fast, DVector3.zero, 2.0, -1f);
                var b = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero,
                    true, saturated, DVector3.zero, 2.0, -1f);
                var c = AttitudeTorqueClosure.Step(r, DQuaternion.identity, DVector3.zero,
                    true, fast, DVector3.zero, 2.0, -1f, actual, true, false, useActualForFull: true);
                checksum += a.NewOmegaWorld.x + b.NewOmegaWorld.x + c.NewOmegaWorld.x;
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            s_stepSink = (long)checksum;
            return after - before;
        }
    }
}
