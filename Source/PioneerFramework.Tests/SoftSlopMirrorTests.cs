using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **软约束 slop 的 tests-only 镜像**（2026-12-11）。
    ///
    /// 目的：在动生产前，只回答“slop 会不会改变 8 箱堆叠的蠕变方向”。
    /// 镜像的是生产语义：**solver 6 迭代 + 冲量进 pending（下一步首生效） + exact 路径 1 轮最深点投影**；
    /// 但它是 **1D 链**，不含 CCD/休眠/3D 姿态/多 part —— **不是生产链，只作方向判据**。
    ///
    /// 场景：8 箱 40×40×40、相邻 2 mm 挤压、顶层每步 -1 mm/s 下压、300 步、dt=2 s。
    /// 变量：slop = 0 / 0.5 / 1 / 2 mm；投影只在 depth > slop 时推，推到 slop。
    /// </summary>
    public class SoftSlopMirrorTests
    {
        private readonly ITestOutputHelper _out;
        public SoftSlopMirrorTests(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;
        private const double Pitch = 2 * Half - 0.002;
        private const int Bodies = 8;
        private const int Steps = 300;
        private const double Dt = 2.0;

        private static List<CombatManager.PartLocal> OneBox()
            => new()
            {
                new CombatManager.PartLocal(DVector3.zero,
                    new DVector3(Half, Half, Half), new DVector3(Half, Half, Half),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
            };

        private static (int count, double depth, DVector3 normal) Deepest(double aY, double bY)
        {
            var contacts = new List<CollisionContactPoint>(8);
            CombatManager.CollectLocalExactForTest(OneBox(), OneBox(),
                DQuaternion.identity, new DVector3(0, bY - aY, 0),
                DVector3.zero, DQuaternion.identity, contacts, 8);
            int best = 0;
            for (int i = 1; i < contacts.Count; i++)
                if (contacts[i].Penetration > contacts[best].Penetration) best = i;
            if (contacts.Count == 0) return (0, 0, DVector3.zero);
            return (contacts.Count, contacts[best].Penetration, contacts[best].Normal);
        }

        private static CollisionBodyState Body(double y, double vy)
            => new()
            {
                Mass = 1000,
                Inertia = default,
                Rotation = DQuaternion.identity,
                Position = new DVector3(0, y, 0),
                Velocity = new DVector3(0, vy, 0),
                AngularVelocity = DVector3.zero,
            };

        private readonly struct Result
        {
            public readonly double TopSinkMm, BottomSinkMm, HeightChangeMm, ResidualMm, MaxStepJumpMm;
            public Result(double topSink, double bottomSink, double heightChange, double residual, double jump)
            {
                TopSinkMm = topSink; BottomSinkMm = bottomSink; HeightChangeMm = heightChange;
                ResidualMm = residual; MaxStepJumpMm = jump;
            }
        }

        private static Result Run(double slop)
        {
            var y = new double[Bodies];
            var vy = new double[Bodies];
            var pending = new double[Bodies];
            for (int i = 0; i < Bodies; i++) y[i] = i * Pitch;

            double initialTop = y[Bodies - 1];
            double initialBottom = y[0];
            double initialHeight = initialTop - initialBottom;
            double prevTop = initialTop;
            double maxJump = 0;

            for (int step = 0; step < Steps; step++)
            {
                // 生产语义：pending 在步首并入速度，然后清空
                for (int i = 0; i < Bodies; i++) { vy[i] += pending[i]; pending[i] = 0; }
                vy[Bodies - 1] = -0.001;      // 顶层持续下压
                for (int i = 0; i < Bodies; i++) y[i] += vy[i] * Dt;

                // 逐对：生产 solver 6 迭代；冲量只进 pending，不直接改本步速度
                for (int i = 0; i < Bodies - 1; i++)
                {
                    var (count, depth, normal) = Deepest(y[i], y[i + 1]);
                    if (count == 0 || depth <= 0) continue;
                    var a = Body(y[i], vy[i]);
                    var b = Body(y[i + 1], vy[i + 1]);
                    Span<CollisionContactPoint> cs = stackalloc CollisionContactPoint[1];
                    cs[0] = new CollisionContactPoint
                    {
                        Point = new DVector3(0, (y[i] + y[i + 1]) * 0.5, 0),
                        Normal = normal,
                        Penetration = depth,
                    };
                    CollisionSolver.Resolve(ref a, ref b, cs, restitution: 0, friction: 0, iterations: 6);
                    pending[i] += a.Velocity.y - vy[i];
                    pending[i + 1] += b.Velocity.y - vy[i + 1];
                }

                // exact 路径：1 轮、最深点、推到 slop 为止
                for (int i = 0; i < Bodies - 1; i++)
                {
                    var (count, depth, normal) = Deepest(y[i], y[i + 1]);
                    if (count == 0 || depth <= slop) continue;
                    double d = depth - slop;
                    y[i] -= normal.y * d * 0.5;
                    y[i + 1] += normal.y * d * 0.5;
                }

                double top = y[Bodies - 1];
                maxJump = Math.Max(maxJump, Math.Abs(top - prevTop));
                prevTop = top;
            }

            double residual = 0;
            for (int i = 0; i < Bodies - 1; i++)
            {
                var (count, depth, _) = Deepest(y[i], y[i + 1]);
                if (count > 0) residual = Math.Max(residual, depth);
            }
            double topSink = (initialTop - y[Bodies - 1]) * 1000.0;
            double bottomSink = (initialBottom - y[0]) * 1000.0;
            double heightChange = (initialHeight - (y[Bodies - 1] - y[0])) * 1000.0;
            return new Result(topSink, bottomSink, heightChange, residual * 1000.0, maxJump * 1000.0);
        }

        [Fact]
        public void SlopVariants_CreepDirection()
        {
            double[] slops = { 0.0, 0.0005, 0.001, 0.002 };
            _out.WriteLine("[SLOP] 8 箱 1D 镜像：solver 6 + pending + exact 1 轮；300 步；顶层 -1 mm/s");
            foreach (double s in slops)
            {
                var r = Run(s);
                _out.WriteLine($"[SLOP] slop={s * 1000.0:F1} mm：顶层下沉 {r.TopSinkMm:F2} mm  底层下沉 {r.BottomSinkMm:F2} mm  高度变化 {r.HeightChangeMm:F2} mm  末残余 {r.ResidualMm:F2} mm  单步最大位移 {r.MaxStepJumpMm:F2} mm");
            }
            _out.WriteLine("[SLOP] 口径：1D 镜像，不含 CCD/休眠/3D 姿态/多 part；只回答方向，不是生产结论");

            var baseline = Run(0.0);
            Assert.True(double.IsFinite(baseline.TopSinkMm) && double.IsFinite(baseline.HeightChangeMm)
                && double.IsFinite(baseline.ResidualMm));
            Assert.True(baseline.TopSinkMm >= 0);
        }
    }
}
