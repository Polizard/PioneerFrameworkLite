using System;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// Phase 3（T1 退役）前置对照台架：同一整船包络盒下 T1 解析盒（`AeroShape` + `AeroDrag`）
    /// vs T2 表（`GroupAeroTable.TryBuild` + `TryEvaluate`）的力/加速度差异。
    /// 仅测试、仅测量；不设阈值（阈值 = D8 待用户裁定项），不改生产代码。
    /// </summary>
    public class AeroT1T2ComparisonBenchTests
    {
        private readonly ITestOutputHelper _output;

        public AeroT1T2ComparisonBenchTests(ITestOutputHelper output) => _output = output;

        private const double Cd = AeroShape.DefaultDragCoefficient;
        private const double Rho = 1.225;
        private const double Speed = 100.0;
        private const double Sound = 340.0;
        private const double Mass = 1000.0;

        private static AeroShape T1Shape(DVector3 size) => AeroShape.FromBox(size, Cd);

        private static GroupAeroTable T2BoxTable(DVector3 size, out DVector3 center)
        {
            center = DVector3.zero;
            var box = new AeroBoxElement(center, DVector3.right, DVector3.up, DVector3.forward,
                Cd * size.y * size.z, Cd * size.x * size.z, Cd * size.x * size.y);
            Assert.True(GroupAeroTable.TryBuild(new[] { box }, Array.Empty<AeroWingElement>(), 0, out var table));
            return table!;
        }

        private static DVector3 UnitDir(double alphaDeg, double betaDeg)
        {
            double a = alphaDeg * (Math.PI / 180.0);
            double b = betaDeg * (Math.PI / 180.0);
            double ca = Math.Cos(a), sa = Math.Sin(a);
            double cb = Math.Cos(b), sb = Math.Sin(b);
            return new DVector3(sb * ca, sa, cb * ca);
        }

        private static bool IsAlphaGrid(double a)
        {
            foreach (double g in GroupAeroTable.AlphaDeg) if (Math.Abs(g - a) < 1e-9) return true;
            return false;
        }

        private static bool IsBetaGrid(double b)
        {
            foreach (double g in GroupAeroTable.BetaDeg) if (Math.Abs(g - b) < 1e-9) return true;
            return false;
        }

        [Fact]
        public void Box_Drag_T1VsT2_DenseSampling()
        {
            var shapes = new (string name, DVector3 size)[]
            {
                ("Rocket_4x40x4", new DVector3(4, 40, 4)),
                ("Flat_20x2x20", new DVector3(20, 2, 20)),
                ("Cube_10x10x10", new DVector3(10, 10, 10)),
                ("Long_8x2x40", new DVector3(8, 2, 40)),
            };
            foreach (var (name, size) in shapes)
            {
                var shape = T1Shape(size);
                var table = T2BoxTable(size, out _);
                double maxRel = 0.0, maxP99 = 0.0;
                double maxAtAlpha = 0, maxAtBeta = 0;
                double maxGridRel = 0.0;
                double maxA30B30 = 0.0, maxA80 = 0.0;
                double maxA30B30AtA = 0, maxA30B30AtB = 0;
                double maxA80AtA = 0, maxA80AtB = 0;
                var rels = new System.Collections.Generic.List<double>();
                int count = 0;
                for (int ai = -90; ai <= 90; ai++)
                for (int bi = -180; bi <= 180; bi++)
                {
                    var u = UnitDir(ai, bi);
                    var vAir = u * Speed;
                    DVector3 a1 = AeroDrag.Accel(Rho, vAir, shape, DVector3.forward, DVector3.left, DVector3.up, Mass);
                    Assert.True(table.TryEvaluate(vAir, DQuaternion.identity, Rho, Sound, Mass, 0.0,
                        DVector3.zero, DVector3.zero, out DVector3 a2, out DVector3 t2));
                    double m1 = a1.magnitude;
                    double rel = m1 > 0.0 ? (a2 - a1).magnitude / m1 : (a2.magnitude > 0.0 ? 1.0 : 0.0);
                    rels.Add(rel);
                    if (rel > maxRel) { maxRel = rel; maxAtAlpha = ai; maxAtBeta = bi; }
                    if (Math.Abs(ai) <= 30 && Math.Abs(bi) <= 30 && rel > maxA30B30)
                    { maxA30B30 = rel; maxA30B30AtA = ai; maxA30B30AtB = bi; }
                    if (Math.Abs(ai) <= 80 && rel > maxA80)
                    { maxA80 = rel; maxA80AtA = ai; maxA80AtB = bi; }
                    if (IsAlphaGrid(ai) && IsBetaGrid(bi))
                        if (rel > maxGridRel) maxGridRel = rel;
                    Assert.True(t2.magnitude < 1e-12);   // 盒心=质心：力矩应为零
                    count++;
                }
                rels.Sort();
                maxP99 = rels[(int)(rels.Count * 0.99)];
                _output.WriteLine(
                    $"{name}: samples={count} maxRel={maxRel:P3} at(alpha={maxAtAlpha},beta={maxAtBeta}) " +
                    $"p99={maxP99:P3} gridNodeMax={maxGridRel:P3} " +
                    $"|a|<=30,b<=30 max={maxA30B30:P3} at({maxA30B30AtA},{maxA30B30AtB}) " +
                    $"|a|<=80 max={maxA80:P3} at({maxA80AtA},{maxA80AtB})");
            }

            var sampleShape = T1Shape(new DVector3(4, 40, 4));
            var sampleTable = T2BoxTable(new DVector3(4, 40, 4), out _);
            foreach (var (ai, bi) in new[] { (0, 0), (0, 45), (25, 30), (45, 0), (60, 0), (60, 45), (80, 45), (90, 45) })
            {
                var vAir = UnitDir(ai, bi) * Speed;
                var a1 = AeroDrag.Accel(Rho, vAir, sampleShape, DVector3.forward, DVector3.left, DVector3.up, Mass);
                Assert.True(sampleTable.TryEvaluate(vAir, DQuaternion.identity, Rho, Sound, Mass, 0.0,
                    DVector3.zero, DVector3.zero, out DVector3 a2, out _));
                _output.WriteLine(
                    $"Rocket_4x40x4 sample(a={ai},b={bi}): T1={a1.magnitude:F6} T2={a2.magnitude:F6} " +
                    $"rel={(a2 - a1).magnitude / a1.magnitude:P3}");
            }
        }

        [Fact]
        public void Box_Drag_T1VsT2_ProductionDt_And_OffCenterComTorque()
        {
            var size = new DVector3(4, 40, 4);
            var shape = T1Shape(size);
            var table = T2BoxTable(size, out _);
            // 隐式阻力修正（实际 T2 生产 dt=1/30s）对比；T1 显式无此修正。
            double maxRelDt = 0.0, maxImplicitRel = 0.0;
            for (int ai = -90; ai <= 90; ai += 5)
            for (int bi = -180; bi <= 180; bi += 5)
            {
                var vAir = UnitDir(ai, bi) * Speed;
                var a1 = AeroDrag.Accel(Rho, vAir, shape, DVector3.forward, DVector3.left, DVector3.up, Mass);
                Assert.True(table.TryEvaluate(vAir, DQuaternion.identity, Rho, Sound, Mass, 0.0,
                    DVector3.zero, DVector3.zero, out DVector3 a0, out _));
                Assert.True(table.TryEvaluate(vAir, DQuaternion.identity, Rho, Sound, Mass, 1.0 / 30.0,
                    DVector3.zero, DVector3.zero, out DVector3 a2, out _));
                double rel = (a2 - a1).magnitude / a1.magnitude;
                if (rel > maxRelDt) maxRelDt = rel;
                double implicitRel = (a2 - a0).magnitude / a0.magnitude;
                if (implicitRel > maxImplicitRel) maxImplicitRel = implicitRel;
            }
            _output.WriteLine(
                $"Rocket_4x40x4: maxRel(dt=1/30 vs T1)={maxRelDt:P3} implicitOnly(dt vs 0)={maxImplicitRel:P3}");

            // 质心偏离盒心 2 m（如发动机偏置）⇒ T1 无力矩 vs T2 产生绕质心力矩。
            var com = new DVector3(0, -2, 0);
            double maxTorque = 0.0, maxRelLever = 0.0;
            for (int ai = -90; ai <= 90; ai += 5)
            for (int bi = -180; bi <= 180; bi += 5)
            {
                var vAir = UnitDir(ai, bi) * Speed;
                var a1 = AeroDrag.Accel(Rho, vAir, shape, DVector3.forward, DVector3.left, DVector3.up, Mass);
                Assert.True(table.TryEvaluate(vAir, DQuaternion.identity, Rho, Sound, Mass, 0.0,
                    com, DVector3.zero, out DVector3 a2, out DVector3 t2));
                double forceMag = a2.magnitude * Mass;
                double tMag = t2.magnitude;
                if (tMag > maxTorque) maxTorque = tMag;
                if (forceMag > 0.0)
                {
                    double lever = tMag / forceMag;
                    if (lever > maxRelLever) maxRelLever = lever;
                }
            }
            _output.WriteLine(
                $"Rocket_4x40x4 com=(0,-2,0): T1 torque=0 | T2 maxTorque={maxTorque:F3} N·m " +
                $"(rho={Rho}, v={Speed}, m={Mass}; maxLever={maxRelLever:F3} m)");
        }
    }
}
