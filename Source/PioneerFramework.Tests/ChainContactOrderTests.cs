using System;
using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework;
using PioneerFramework.Combat;
using PioneerFramework.Components;
using Verse;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **B2：三体链的顺序敏感性**（2026-12-10 台架计划）。
    ///
    /// 场景：三艘单件船 A-B-C 沿 X 排成链，A 以 1 m/s 推向 B，B/C 初始静止；
    /// 相邻各挤压 2 mm。走**生产链**：`TimeScaleProtocolTests` + `SpaceAiRuntimeTestHost`
    /// → `SpaceGameComp.AdvancePhysics` → `CombatManager.OnPhysicsStepCompleted`
    /// → `CheckShipCollisions`。
    ///
    /// 两种布置：正序 spawn（A,B,C，对序 A-B → B-C）与反序 spawn（C,B,A，对序 C-B → B-A）。
    /// 物理布置相同，只有 GroupId/枚举顺序不同。
    ///
    /// 读数：
    ///   · 第 1 步后的位置与 `pendingImpulse`（冲量在本步末累积，下一步首才并入速度）；
    ///   · 第 2 步后的速度（此时第 1 步的冲量已生效）；
    ///   · 第 10 步后的位置/速度。
    ///
    /// 判据（计划 §2 B2）：
    ///   · max|Δv| < 1e-9 ⇒ 顺序无关，岛级迭代无收益；
    ///   · 1e-9 – 1e-2 ⇒ 有差但可忽略；
    ///   · > 1e-2（相对 1 m/s）⇒ 顺序依赖实锤；仅当 N 体堆叠是玩法需求才立项岛级。
    /// 本测试只对「B 确实被推动」做硬断言；顺序差只打印（读数决定）。
    /// </summary>
    public class ChainContactOrderTests
    {
        private readonly ITestOutputHelper _out;
        public ChainContactOrderTests(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;             // 40×40×40
        private const double Overlap = 0.002;         // 2 mm
        private const double Pitch = 2 * Half - Overlap;

        private sealed class Rig
        {
            public SpaceEntityGroup Group = null!;
            public double X => Group.CurrentOrbit.positionSystem.v.x;
            public double Vx => Group.CurrentOrbit.velocitySystem.v.x;
        }

        private static Rig Ship(SpaceAiRuntimeTestHost host, double x, double y)
        {
            int gid = host.Space.AllocGroupId();
            int eid = host.Space.AllocEntityId();
            var group = new SpaceEntityGroup(gid, 2)
            {
                IsMovable = true,
                IsCollidable = true,
                CelestialBodyId = 0,
                exemptPlanetCollision = true,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(x, y, 0),
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(eid, 2)
            {
                GroupId = gid,
                IsCollidable = true,
                IsMovable = true,
                IsAffectedByGravity = false,
                HasMap = false,
                CanInteract = false,
            };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            var part = new SpacePart
            {
                partId = 1,
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2 * Half, 2 * Half, 2 * Half),
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            group.AddEntity(eid);
            return new Rig { Group = group };
        }

        private static void TinyGravity(SpaceAiRuntimeTestHost host)
        {
            var bodies = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools
                .Field(typeof(CelestialBodyManager), "bodiesById").GetValue(bodies);
            table[0] = table[0] with { gravitationalParameter = 1e-100 };
        }

        private readonly struct Readings
        {
            public readonly double[] X1, V2, X10, V10, Pending1;

            public Readings(double[] x1, double[] v2, double[] x10, double[] v10, double[] p1)
            {
                X1 = x1; V2 = v2; X10 = x10; V10 = v10; Pending1 = p1;
            }
        }

        private static Readings Run(bool reverse)
        {
            Readings result = default;
            TimeScaleProtocolTests.WithClock((host, _) =>
            {
                TinyGravity(host);
                const double baseX = 1e9 + 19900.0;
                const double y = -2e8;

                Rig a, b, c;
                if (reverse)
                {
                    c = Ship(host, baseX + 2 * Pitch, y);
                    b = Ship(host, baseX + Pitch, y);
                    a = Ship(host, baseX, y);
                }
                else
                {
                    a = Ship(host, baseX, y);
                    b = Ship(host, baseX + Pitch, y);
                    c = Ship(host, baseX + 2 * Pitch, y);
                }

                a.Group.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(1.0, 0, 0);
                a.Group.OrbitDirty = true;

                var x1 = new double[3];
                var v2 = new double[3];
                var x10 = new double[3];
                var v10 = new double[3];
                var p1 = new double[3];

                void CaptureX(double[] dst) { dst[0] = a.X; dst[1] = b.X; dst[2] = c.X; }
                void CaptureV(double[] dst) { dst[0] = a.Vx; dst[1] = b.Vx; dst[2] = c.Vx; }
                void CaptureP(double[] dst)
                {
                    dst[0] = a.Group.pendingImpulse.x;
                    dst[1] = b.Group.pendingImpulse.x;
                    dst[2] = c.Group.pendingImpulse.x;
                }

                TimeScaleProtocolTests.SetTick(101);
                host.Space.AdvancePhysics(101);
                CaptureX(x1);
                CaptureP(p1);

                TimeScaleProtocolTests.SetTick(102);
                host.Space.AdvancePhysics(102);
                CaptureV(v2);

                for (int i = 3; i <= 10; i++)
                {
                    TimeScaleProtocolTests.SetTick(100 + i);
                    host.Space.AdvancePhysics(100 + i);
                }
                CaptureX(x10);
                CaptureV(v10);

                result = new Readings(x1, v2, x10, v10, p1);
            }, 100);
            return result;
        }

        private static double MaxAbsDiff(double[] a, double[] b)
        {
            double m = 0;
            for (int i = 0; i < a.Length; i++) m = Math.Max(m, Math.Abs(a[i] - b[i]));
            return m;
        }

        private static string Fmt(double[] v)
            => $"[{v[0]:F6}, {v[1]:F6}, {v[2]:F6}]";

        [Fact]
        public void ThreeBodyChain_OrderSensitivity_Measured()
        {
            var fwd = Run(reverse: false);
            var rev = Run(reverse: true);

            double dx1 = MaxAbsDiff(fwd.X1, rev.X1);
            double dv2 = MaxAbsDiff(fwd.V2, rev.V2);
            double dx10 = MaxAbsDiff(fwd.X10, rev.X10);
            double dv10 = MaxAbsDiff(fwd.V10, rev.V10);
            double dp1 = MaxAbsDiff(fwd.Pending1, rev.Pending1);

            _out.WriteLine("[B2] 三体链 A(1 m/s)→B→C，相邻挤压 2 mm；生产链，10 步");
            _out.WriteLine($"[B2] 正序 A,B,C：x1={Fmt(fwd.X1)}  v2={Fmt(fwd.V2)}");
            _out.WriteLine($"[B2] 反序 C,B,A：x1={Fmt(rev.X1)}  v2={Fmt(rev.V2)}");
            _out.WriteLine($"[B2] 正序 x10={Fmt(fwd.X10)}  v10={Fmt(fwd.V10)}");
            _out.WriteLine($"[B2] 反序 x10={Fmt(rev.X10)}  v10={Fmt(rev.V10)}");
            _out.WriteLine($"[B2] pending@1 正序={Fmt(fwd.Pending1)} 反序={Fmt(rev.Pending1)}");
            _out.WriteLine($"[B2] max|Δx|@1={dx1 * 1000.0:F4} mm  max|Δv|@2={dv2:F6} m/s");
            _out.WriteLine($"[B2] max|Δx|@10={dx10 * 1000.0:F4} mm  max|Δv|@10={dv10:F6} m/s");
            _out.WriteLine($"[B2] max|Δpending|@1={dp1:F6} m/s");

            string verdict = dv2 < 1e-9
                ? "顺序无关（<1e-9）"
                : dv2 > 1e-2 ? "顺序依赖实锤（>1e-2）" : "有差但可忽略（1e-9–1e-2）";
            _out.WriteLine("[B2] 判定（计划阈値）：" + verdict);

            Assert.True(double.IsFinite(dx1) && double.IsFinite(dv2)
                        && double.IsFinite(dx10) && double.IsFinite(dv10));
            // 台架自证：A 必须真的前进，B 必须真的被推动；否则是建船/质量/物理步没接上。
            Assert.True(fwd.X1[0] > 1e9 + 19900.0 + 0.1,
                $"B2 台架失效：A 第 1 步只走到 x={fwd.X1[0]:F3}（1 m/s × 一步应 >0.1 m）");
            Assert.True(fwd.V2[1] > 0.1,
                $"B2 台架失效：B 第 2 步速度只有 {fwd.V2[1]:F4} m/s（A→B 冲量没接上；检查质量/求解器）");
            Assert.True(rev.V2[1] > 0.1,
                $"B2 台架失效：反序下 B 第 2 步速度只有 {rev.V2[1]:F4} m/s");
        }
    }
}
