using System;
using System.Collections.Generic;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// B1 Group T2 解耦气动表（2026-12-20）：BoxElement 投影、网格、前后飞/侧滑、旋转、力矩、隐式阻力、
    /// 快 atan2 误差。纯数学，不依赖游戏/Def。
    /// </summary>
    public class GroupAeroTableTests
    {
        private static AeroBoxElement Box(double sx, double sy, double sz, DVector3? center = null, double cd = 0.35)
        {
            DVector3 c = center ?? DVector3.zero;
            return new AeroBoxElement(c, DVector3.right, DVector3.up, DVector3.forward,
                cd * sy * sz, cd * sx * sz, cd * sx * sy);
        }

        private static GroupAeroTable Table(AeroBoxElement box, int version = 1)
        {
            Assert.True(GroupAeroTable.TryBuild(box, version, out var table));
            return table!;
        }

        private static double Q(double rho, double speed) => 0.5 * rho * speed * speed;

        /// <summary>线性翼型 CL=0.1·α（α 度），CD=0.02；Mach 0..5；α 覆盖 ±180（B2a 表烘焙用）。</summary>
        private static AeroAirfoilTable Airfoil(double clDeflect = 0.0)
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
                slices.Add(new AeroAirfoilSlice(mach, clDeflect, alphas, cls, cds));
            }
            Assert.True(AeroAirfoilTable.TryBuild(slices, out var table));
            return table!;
        }

        private static AeroWingElement Wing(AeroAirfoilTable airfoil, DVector3? position = null)
            => new(position ?? new DVector3(0, 1, 0), DVector3.right, DVector3.forward, DVector3.up,
                10.0, 10.0, airfoil);

        private static GroupAeroTable WingTable(AeroWingElement wing)
        {
            Assert.True(GroupAeroTable.TryBuild(Array.Empty<AeroBoxElement>(), new[] { wing }, 1, out var table));
            return table!;
        }

        [Fact]
        public void Cube_ForwardSideVertical_UseProjectedAreas()
        {
            var table = Table(Box(2, 2, 2));
            Assert.True(table.hasGeometry);
            const int a0 = 6, a90 = 12, b0 = 3, b90 = 5, b180 = 6;
            double expected = 0.35 * 4.0;
            Assert.Equal(expected, table.DragAlphaValue(a0, 0), 12);
            Assert.Equal(expected, table.DragAlphaValue(a90, 0), 12);
            Assert.Equal(expected, table.DragBetaValue(b0, 0), 12);
            Assert.Equal(expected, table.DragBetaValue(b90, 0), 12);
            Assert.Equal(expected, table.DragBetaValue(b180, 0), 12);
            Assert.Equal(0.0, table.LiftAlphaValue(a0, 0), 12);
            Assert.Equal(0.0, table.SideBetaValue(b90, 0), 12);
            // Mach 8 层：盒元素与 M 无关，同值
            for (int m = 1; m < GroupAeroTable.MachCount; m++)
                Assert.Equal(expected, table.DragAlphaValue(a0, m), 12);
        }

        [Fact]
        public void ElongatedBox_UsesCorrectProjectedAreas()
        {
            var table = Table(Box(4, 2, 10));
            const int a0 = 6, a90 = 12, b0 = 3, b90 = 5, b180 = 6;
            Assert.Equal(0.35 * 4 * 2, table.DragAlphaValue(a0, 0), 12);    // 前向：x*y
            Assert.Equal(0.35 * 4 * 10, table.DragAlphaValue(a90, 0), 12);  // 向上：x*z
            Assert.Equal(0.35 * 4 * 2, table.DragBetaValue(b0, 0), 12);
            Assert.Equal(0.35 * 2 * 10, table.DragBetaValue(b90, 0), 12);   // 侧向：y*z
            Assert.Equal(0.35 * 4 * 2, table.DragBetaValue(b180, 0), 12);
        }

        [Fact]
        public void Evaluate_Forward_ForceAndTorqueAboutCom()
        {
            // 盒心在 (0,1,0)，质心在原点 ⇒ 前飞阻力产生 -X 力矩（r × F）。
            var table = Table(Box(2, 2, 2, new DVector3(0, 1, 0)));
            const double rho = 1.2, speed = 50, mass = 1000;
            var res = table.TryEvaluate(new DVector3(0, 0, speed), DQuaternion.identity, rho, 340, mass, 0,
                DVector3.zero, out var accel, out var torque);
            Assert.True(res);
            double q = Q(rho, speed);
            double expectedAccel = -0.35 * 4.0 * q / mass;
            Assert.Equal(0.0, accel.x, 12);
            Assert.Equal(0.0, accel.y, 12);
            Assert.Equal(expectedAccel, accel.z, 12);
            Assert.Equal(-0.35 * 4.0 * q, torque.x, 12);   // r=(0,1,0) × F=(0,0,-F)
            Assert.Equal(0.0, torque.y, 12);
            Assert.Equal(0.0, torque.z, 12);
        }

        [Fact]
        public void Evaluate_ImplicitDrag_ReducesDragNotLift()
        {
            var table = Table(Box(2, 2, 2, new DVector3(0, 1, 0)));
            const double rho = 1.2, speed = 50, mass = 1000, dt = 2;
            Assert.True(table.TryEvaluate(new DVector3(0, 0, speed), DQuaternion.identity, rho, 340, mass, dt,
                DVector3.zero, out var accel, out _));
            double q = Q(rho, speed);
            double drag = 0.35 * 4.0 * q;
            double x = drag * dt / (mass * speed);
            double expected = -(drag / (1.0 + x)) / mass;
            Assert.Equal(expected, accel.z, 12);
        }

        [Fact]
        public void Evaluate_SideFlow_UsesLateralDragAndSideForce()
        {
            var table = Table(Box(2, 2, 2, new DVector3(0, 1, 0)));
            const double rho = 1.2, speed = 50, mass = 1000;
            Assert.True(table.TryEvaluate(new DVector3(speed, 0, 0), DQuaternion.identity, rho, 340, mass, 0,
                DVector3.zero, out var accel, out var torque));
            double q = Q(rho, speed);
            Assert.Equal(-0.35 * 4.0 * q / mass, accel.x, 12);
            Assert.Equal(0.0, accel.y, 12);
            Assert.Equal(0.0, accel.z, 12);
            // r=(0,1,0) × F=(-F,0,0) ⇒ (0,0,+F)
            Assert.Equal(0.35 * 4.0 * q, torque.z, 12);
        }

        [Fact]
        public void Evaluate_BackwardFlight_DragPointsOppositeMotion()
        {
            var table = Table(Box(2, 2, 2, new DVector3(0, 1, 0)));
            const double rho = 1.2, speed = 50, mass = 1000;
            Assert.True(table.TryEvaluate(new DVector3(0, 0, -speed), DQuaternion.identity, rho, 340, mass, 0,
                DVector3.zero, out var accel, out var torque));
            double q = Q(rho, speed);
            Assert.Equal(0.35 * 4.0 * q / mass, accel.z, 12);   // 向后飞，阻力 +Z
            Assert.Equal(0.35 * 4.0 * q, torque.x, 12);
        }

        [Fact]
        public void Evaluate_AngleOfAttack_UsesLongitudinalGrid()
        {
            var table = Table(Box(2, 2, 2));
            double a = 30.0 * Math.PI / 180.0;
            const double speed = 50, rho = 1.2, mass = 1000;
            var v = new DVector3(0, speed * Math.Sin(a), speed * Math.Cos(a));
            Assert.True(table.TryEvaluate(v, DQuaternion.identity, rho, 340, mass, 0, DVector3.zero,
                out var accel, out _));
            double q = Q(rho, speed);
            // 实现用快 atan2 求 α ≈ 30°；按其实际角度在 30° 相邻网格间插值，再验证力方向 = −u。
            double alphaDeg = AeroMath.Atan2Approx(Math.Sin(a), Math.Cos(a)) * AeroMath.Rad2Deg;
            int lower = alphaDeg >= 30.0 ? 9 : 8;
            double frac = alphaDeg >= 30.0 ? (alphaDeg - 30.0) / 10.0 : (alphaDeg - 20.0) / 10.0;
            double d = table.DragAlphaValue(lower, 0)
                + (table.DragAlphaValue(lower + 1, 0) - table.DragAlphaValue(lower, 0)) * frac;
            Assert.Equal(-d * q * Math.Sin(a) / mass, accel.y, 9);
            Assert.Equal(-d * q * Math.Cos(a) / mass, accel.z, 9);
        }

        [Fact]
        public void Evaluate_VerticalFlow_UsesVerticalProjection()
        {
            var table = Table(Box(2, 2, 2));
            const double speed = 50, rho = 1.2, mass = 1000;
            Assert.True(table.TryEvaluate(new DVector3(0, speed, 0), DQuaternion.identity, rho, 340, mass, 0,
                DVector3.zero, out var accel, out _));
            double q = Q(rho, speed);
            Assert.Equal(-0.35 * 4.0 * q / mass, accel.y, 9);
            Assert.Equal(0.0, accel.x, 9);
            Assert.Equal(0.0, accel.z, 9);
        }

        [Fact]
        public void Evaluate_RotatedFrame_RotatesOnlyWorldOutputs()
        {
            var table = Table(Box(2, 2, 2, new DVector3(0, 1, 0)));
            DQuaternion rot = DQuaternion.AngleAxis(Math.PI * 0.5, DVector3.up);
            DVector3 vWorld = DVector3.Rotate(new DVector3(0, 0, 50), rot);
            Assert.True(table.TryEvaluate(vWorld, rot, 1.2, 340, 1000, 0, DVector3.zero,
                out var accel, out var torque));
            DVector3 expected = DVector3.Rotate(new DVector3(0, 0, -0.35 * 4.0 * Q(1.2, 50) / 1000), rot);
            Assert.Equal(expected.x, accel.x, 10);
            Assert.Equal(expected.y, accel.y, 10);
            Assert.Equal(expected.z, accel.z, 10);
            Assert.Equal(-0.35 * 4.0 * Q(1.2, 50), torque.x, 10);   // 本体系力矩
        }

        [Fact]
        public void Interpolation_BetweenAlphaGridPoints_IsLinear()
        {
            var table = Table(Box(2, 2, 2));
            double a = 5.0 * Math.PI / 180.0;
            const double speed = 50, rho = 1.2, mass = 1000;
            Assert.True(table.TryEvaluate(new DVector3(0, speed * Math.Sin(a), speed * Math.Cos(a)),
                DQuaternion.identity, rho, 340, mass, 0, DVector3.zero, out var accel, out _));
            // 用与实现同一快 atan2 求实际 α，再按表线性插值（5° 位于 0–10° 网格间）。
            double alphaRad = AeroMath.Atan2Approx(Math.Sin(a), Math.Cos(a));
            double f = alphaRad * AeroMath.Rad2Deg / 10.0;
            double expectedD = table.DragAlphaValue(6, 0) + (table.DragAlphaValue(7, 0) - table.DragAlphaValue(6, 0)) * f;
            double q = Q(rho, speed);
            double dragAccel = Math.Sqrt(accel.y * accel.y + accel.z * accel.z);
            Assert.Equal(expectedD * q / mass, dragAccel, 9);
        }

        [Fact]
        public void EmptyGeometry_IsLegitimateZero()
        {
            var empty = GroupAeroTable.Empty(3);
            Assert.False(empty.hasGeometry);
            Assert.True(empty.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 1.2, 340, 1000, 2,
                DVector3.zero, out var accel, out var torque));
            Assert.Equal(0.0, accel.magnitude, 12);
            Assert.Equal(0.0, torque.magnitude, 12);
        }

        [Fact]
        public void InvalidInputs_FailInsteadOfDefaulting()
        {
            var table = Table(Box(2, 2, 2));
            Assert.False(table.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 1.2, 340, 0, 2,
                DVector3.zero, out _, out _));
            Assert.False(table.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 1.2, 0, 1000, 2,
                DVector3.zero, out _, out _));
            // Mach 50 > 表顶 5
            Assert.False(table.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 1.2, 1, 1000, 2,
                DVector3.zero, out _, out _));
            // 零速/真空是合法零
            Assert.True(table.TryEvaluate(DVector3.zero, DQuaternion.identity, 1.2, 340, 1000, 2,
                DVector3.zero, out _, out _));
            Assert.True(table.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 0.0, 340, 1000, 2,
                DVector3.zero, out _, out _));
        }

        [Fact]
        public void InvalidBoxOrGeometry_Fails()
        {
            Assert.False(GroupAeroTable.TryBuild(Box(0, 2, 2), 1, out var _));
            Assert.True(GroupAeroTable.TryBuild(Box(2, 2, 2), 1, out _));
        }

        [Fact]
        public void Wing_AtBodyMinus10_ProducesUpwardLiftAndPositivePitchMoment()
        {
            var airfoil = Airfoil();
            var wing = Wing(airfoil);
            var table = WingTable(wing);
            // 体轴 α=-10° ⇒ 翼面局部 α=+10° ⇒ CL=+1.0、CD=0.02；q=1 时 L=10、D=0.2。
            Assert.Equal(10.0, table.LiftAlphaValue(5, 2), 9);
            Assert.Equal(0.2, table.DragAlphaValue(5, 2), 9);
            Assert.True(table.LongMomentXValue(5, 2) > 0.0, "翼在 (0,1,0) 应产生 +X 俯仰力矩");
            Assert.True(table.LiftAlphaValue(7, 2) < 0.0, "体轴 α=+10° ⇒ 局部 α=-10° ⇒ 负升力");

            double aRad = -10.0 * Math.PI / 180.0;
            var v = new DVector3(0, 50 * Math.Sin(aRad), 50 * Math.Cos(aRad));
            Assert.True(wing.TryForcePerQ(v / 50.0, 0.5, out var fq, out var mq));
            Assert.True(table.TryEvaluate(v, DQuaternion.identity, 1.2, 340, 1000, 0, DVector3.zero,
                out var accel, out var torque));
            double q = Q(1.2, 50);
            // 快 atan2 近似（~1e-5 rad）⇒ 实际 α 略偏离网格；数值断言允许 1e-2 量级。
            Assert.Equal(fq.y * q / 1000, accel.y, 2);
            Assert.Equal(fq.z * q / 1000, accel.z, 2);
            Assert.Equal(mq.x * q, torque.x, 0);
            Assert.True(accel.y > 0.0, "正升力应朝 +Y");
        }

        [Fact]
        public void Wing_AirfoilAlphaOutOfRange_FailsTableBuild()
        {
            // 翼型只覆盖 α±10°：T2 表 α 网格会让局部 α 越界 ⇒ 表烘焙失败（不默认/不外推）。
            var slices = new List<AeroAirfoilSlice>
            {
                new(0.0, 0.0, new[] { -10.0, 10.0 }, new[] { -1.0, 1.0 }, new[] { 0.02, 0.02 }),
            };
            Assert.True(AeroAirfoilTable.TryBuild(slices, out var tiny));
            var wing = Wing(tiny!);
            Assert.False(GroupAeroTable.TryBuild(Array.Empty<AeroBoxElement>(), new[] { wing }, 1, out _));
        }

        [Fact]
        public void Airfoil_InterpolatesAndRejectsOutOfRange()
        {
            var airfoil = Airfoil();
            Assert.True(airfoil.TryClCd(0.0, 0.0, out double cl0, out double cd0));
            Assert.Equal(0.0, cl0, 12);
            Assert.Equal(0.02, cd0, 12);
            Assert.True(airfoil.TryClCd(0.5, 10.0, out double cl10, out _));
            Assert.Equal(1.0, cl10, 9);
            Assert.False(airfoil.TryClCd(6.0, 0.0, out _, out _));
            Assert.False(airfoil.TryClCd(0.5, 181.0, out _, out _));
        }

        [Fact]
        public void ControlSurface_DerivativeAndNormalizedRate()
        {
            var airfoil = Airfoil(4.0);
            Assert.True(airfoil.TryClDeflect(0.5, out double clDeflect));
            Assert.Equal(4.0, clDeflect, 12);

            var control = new AeroWingElement(new DVector3(0, 1, -2), DVector3.right, DVector3.forward,
                DVector3.up, 2.0, 2.0, airfoil, AeroWingElement.ChannelPitch, 25.0 * Math.PI / 180.0, 60.0 / 25.0);
            Assert.True(GroupAeroTable.TryBuild(Array.Empty<AeroBoxElement>(), new[] { control }, 1, out var table));
            Assert.True(table!.hasControlSurfaces);
            Assert.Equal(2.4, table.controlPitchRate, 9);
            Assert.Equal(0.0, table.controlRollRate, 12);
            Assert.Equal(0.0, table.controlYawRate, 12);

            // β=0、α=+10°（局部 -10°）处：控制面单位归一化偏转的升力导数 = 4·25°rad·2m² = 3.49066
            double expectedDeriv = 4.0 * (25.0 * Math.PI / 180.0) * 2.0;
            Assert.Equal(expectedDeriv, table.ControlLongLValue(0, 7, 0), 9);

            double aRad = -10.0 * Math.PI / 180.0;
            var v = new DVector3(0, 50 * Math.Sin(aRad), 50 * Math.Cos(aRad));
            Assert.True(table.TryEvaluate(v, DQuaternion.identity, 1.2, 340, 1000, 0, DVector3.zero,
                DVector3.zero, out var accel0, out var torque0));
            Assert.True(table.TryEvaluate(v, DQuaternion.identity, 1.2, 340, 1000, 0, DVector3.zero,
                new DVector3(1, 0, 0), out var accel1, out var torque1));
            Assert.True(accel1.y > accel0.y, "正 pitch 归一化偏转应增加升力");
            Assert.True(Math.Abs(torque1.x - torque0.x) > 1.0, "控制面应改变俯仰力矩");
        }

        [Fact]
        public void PairedAilerons_ControlSign_ZeroBaselineRoll_AndRollAuthority()
        {
            var airfoil = Airfoil(4.0);
            double aRad = 10.0 * Math.PI / 180.0;
            var u = new DVector3(0, Math.Sin(aRad), Math.Cos(aRad));
            var right = new AeroWingElement(new DVector3(5, 0, 0), DVector3.right, DVector3.forward,
                DVector3.up, 1.5, 2.0, airfoil, AeroWingElement.ChannelRoll,
                20.0 * Math.PI / 180.0, 80.0 / 20.0, 1.0);
            var left = new AeroWingElement(new DVector3(-5, 0, 0), DVector3.right, DVector3.forward,
                DVector3.up, 1.5, 2.0, airfoil, AeroWingElement.ChannelRoll,
                20.0 * Math.PI / 180.0, 80.0 / 20.0, -1.0);

            Assert.True(right.TryForcePerQ(u, 0.5, out _, out var mqRightBaseline));
            Assert.True(left.TryForcePerQ(u, 0.5, out _, out var mqLeftBaseline));
            Assert.True(Math.Abs(mqRightBaseline.z) > 1.0);
            Assert.Equal(0.0, mqRightBaseline.z + mqLeftBaseline.z, 9);

            var uFwd = new DVector3(0, 0, 1);
            Assert.True(right.TryControlForcePerQ(uFwd, 0.5, AeroWingElement.ChannelRoll,
                out _, out var mqRightControl));
            Assert.True(left.TryControlForcePerQ(uFwd, 0.5, AeroWingElement.ChannelRoll,
                out _, out var mqLeftControl));
            Assert.True(Math.Abs(mqRightControl.z + mqLeftControl.z) > 1.0);
            Assert.Equal(0.0, mqRightControl.z - mqLeftControl.z, 9);
        }

        [Fact]
        public void ControlTorqueCapacity_FromControlDerivatives()
        {
            var airfoil = Airfoil(4.0);
            var right = new AeroWingElement(new DVector3(5, 0, 0), DVector3.right, DVector3.forward,
                DVector3.up, 1.5, 2.0, airfoil, AeroWingElement.ChannelRoll,
                20.0 * Math.PI / 180.0, 80.0 / 20.0, 1.0);
            var left = new AeroWingElement(new DVector3(-5, 0, 0), DVector3.right, DVector3.forward,
                DVector3.up, 1.5, 2.0, airfoil, AeroWingElement.ChannelRoll,
                20.0 * Math.PI / 180.0, 80.0 / 20.0, -1.0);
            Assert.True(GroupAeroTable.TryBuild(Array.Empty<AeroBoxElement>(), new[] { right, left }, 1, out var table));
            var u = new DVector3(0, 0, 1);
            Assert.True(table!.TryControlTorqueCapacity(u, DQuaternion.identity, 1.2, 340.0, 1000.0,
                DVector3.zero, out var capacity));
            Assert.True(capacity.z > 1.0);
        }

        [Fact]
        public void FastAtan2_MatchesMathWithinTolerance()
        {
            double max = 0.0;
            for (int i = -90; i <= 90; i++)
            {
                for (int j = -90; j <= 90; j++)
                {
                    double y = i * 0.05, x = j * 0.05;
                    if (x == 0.0 && y == 0.0) continue;
                    double e = Math.Abs(AeroMath.Atan2Approx(y, x) - Math.Atan2(y, x));
                    if (e > max) max = e;
                }
            }
            Assert.True(max < 2.0e-5, $"max atan2 error {max:E3} rad");
        }
    }
}
