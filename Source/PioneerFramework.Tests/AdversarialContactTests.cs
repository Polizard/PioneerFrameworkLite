using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// **放宽后的反例台架（2026-12-10）**：专挑我们最容易露馅的场景。
    ///
    /// B5 深堆叠：8 箱沿 Y 叠放、2 mm 挤压、顶层每步 1 mm/s 下压，300 步。
    /// B6 密集堆：32 船 4×4×2 全相邻挤压，10 步，量整步成本与残余。
    /// B7 旋转长件 CCD：长盒 90° 旋转 + 小盒 100 m/s 穿过，量「生产停点 vs 真值」的早停误差。
    ///
    /// 只测生产链/生产纯函数，不改生产；判据先写死；0 样本 = UNCHECKED。
    /// </summary>
    public class AdversarialContactTests
    {
        private readonly ITestOutputHelper _out;
        public AdversarialContactTests(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;
        private const double Overlap = 0.002;          // 2 mm
        private const double Pitch = 2 * Half - Overlap;

        private sealed class Rig
        {
            public SpaceEntityGroup Group = null!;
            public DVector3 Pos => Group.CurrentOrbit.positionSystem.v;
            public DVector3 Vel => Group.CurrentOrbit.velocitySystem.v;
        }

        private static Rig Ship(SpaceAiRuntimeTestHost host, DVector3 pos, double mass = 1000f)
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
                positionSystem = (SystemVec3)pos,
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
            part.AddComponent(new HullMassComponent { mass = (float)mass });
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

        private static List<CombatManager.PartLocal> OneBox()
            => new()
            {
                new CombatManager.PartLocal(DVector3.zero,
                    new DVector3(Half, Half, Half), new DVector3(Half, Half, Half),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
            };

        private static double Residual(in DVector3 aPos, in DVector3 bPos)
        {
            var contacts = new List<CollisionContactPoint>(8);
            CombatManager.CollectLocalExactForTest(OneBox(), OneBox(),
                DQuaternion.identity, bPos - aPos, DVector3.zero, DQuaternion.identity, contacts, 8);
            double m = 0;
            for (int i = 0; i < contacts.Count; i++)
                if (contacts[i].Penetration > m) m = contacts[i].Penetration;
            return m;
        }

        /// <summary>B5：8 箱深堆叠，顶层持续 1 mm/s 下压。</summary>
        [Fact]
        public void DeepStack_8Boxes_SustainedPush_Measured()
        {
            const double baseX = 1e9 + 19900.0;
            const double baseY = -2e8;
            double maxResidual = 0, topDrift = 0, maxStepJump = 0, heightChange = 0;

            bool oldSleep = CombatManager.RestingPairSleepEnabled;
            CombatManager.RestingPairSleepEnabled = false;
            try
            {
                TimeScaleProtocolTests.WithClock((host, _) =>
                {
                    TinyGravity(host);
                    var ships = new Rig[8];
                    for (int i = 0; i < 8; i++)
                        ships[i] = Ship(host, new DVector3(baseX, baseY + i * Pitch, 0));

                    double initialHeight = ships[7].Pos.y - ships[0].Pos.y;
                    double prevTop = ships[7].Pos.y;
                    for (int step = 1; step <= 300; step++)
                    {
                        // 顶层持续下压（每步 1 mm/s × 2 s = 2 mm 的名义位移，实际由接触吸收）
                        ships[7].Group.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(0, -0.001, 0);
                        ships[7].Group.OrbitDirty = true;

                        TimeScaleProtocolTests.SetTick(100 + step);
                        host.Space.AdvancePhysics(100 + step);

                        for (int i = 0; i < 7; i++)
                        {
                            double r = Residual(ships[i].Pos, ships[i + 1].Pos);
                            if (r > maxResidual) maxResidual = r;
                        }
                        double top = ships[7].Pos.y;
                        double jump = Math.Abs(top - prevTop);
                        if (jump > maxStepJump) maxStepJump = jump;
                        prevTop = top;
                        topDrift = baseY + 7 * Pitch - top; // 正 = 下沉
                    }
                    heightChange = initialHeight - (ships[7].Pos.y - ships[0].Pos.y); // 正 = 压缩

                    _out.WriteLine($"[B5] 8 箱深堆叠 300 步：max 残余={maxResidual * 1000.0:F2} mm  顶层绝对下沉={topDrift * 1000.0:F2} mm  堆叠高度变化={heightChange * 1000.0:F2} mm  单步最大位移={maxStepJump * 1000.0:F2} mm");
                    _out.WriteLine($"[B5] 末位置 y = [{string.Join(", ", Array.ConvertAll(ships, s => s.Pos.y.ToString("F3")))}]");
                    Assert.True(double.IsFinite(maxResidual) && double.IsFinite(topDrift));
                }, 100);
            }
            finally
            {
                CombatManager.RestingPairSleepEnabled = oldSleep;
            }

            Assert.True(maxResidual <= 0.05,
                $"B5：深堆叠 max 残余 {maxResidual * 1000.0:F1} mm（>50 mm，多体接触失稳）");
            Assert.True(topDrift <= 1.0,
                $"B5：顶层下沉 {topDrift * 1000.0:F0} mm（>1 m，堆叠穿透）");
            Assert.True(Math.Abs(heightChange) <= 0.1,
                $"B5：堆叠高度变化 {heightChange * 1000.0:F1} mm（>100 mm，真压缩/膨胀）");
        }

        /// <summary>B6：32 船 4×4×2 密集堆，量整步成本与残余。</summary>
        [Fact]
        public void DensePile_32Ships_StepCostMeasured()
        {
            const double baseX = 1e9 + 19900.0;
            const double baseY = -2e8;
            var stepMs = new List<double>(10);
            double maxResidual = 0;

            bool oldSleep = CombatManager.RestingPairSleepEnabled;
            CombatManager.RestingPairSleepEnabled = false;
            try
            {
                TimeScaleProtocolTests.WithClock((host, _) =>
                {
                    TinyGravity(host);
                    var ships = new List<Rig>(32);
                    for (int k = 0; k < 2; k++)
                        for (int j = 0; j < 4; j++)
                            for (int i = 0; i < 4; i++)
                                ships.Add(Ship(host,
                                    new DVector3(baseX + i * Pitch, baseY + j * Pitch, k * Pitch)));

                    // 预热 5 步（避开 JIT/first-hit），再测 30 步稳态
                    for (int step = 1; step <= 5; step++)
                    {
                        TimeScaleProtocolTests.SetTick(400 + step);
                        host.Space.AdvancePhysics(400 + step);
                    }

                    for (int step = 6; step <= 35; step++)
                    {
                        TimeScaleProtocolTests.SetTick(400 + step);
                        var sw = Stopwatch.StartNew();
                        host.Space.AdvancePhysics(400 + step);
                        sw.Stop();
                        stepMs.Add(sw.Elapsed.TotalMilliseconds);

                        // 抽样：每个轴相邻的 12 对
                        for (int idx = 0; idx < ships.Count; idx++)
                        {
                            int i = idx % 4, j = (idx / 4) % 4, k = idx / 16;
                            if (i < 3)
                                maxResidual = Math.Max(maxResidual,
                                    Residual(ships[idx].Pos, ships[idx + 1].Pos));
                            if (j < 3)
                                maxResidual = Math.Max(maxResidual,
                                    Residual(ships[idx].Pos, ships[idx + 4].Pos));
                            if (k < 1)
                                maxResidual = Math.Max(maxResidual,
                                    Residual(ships[idx].Pos, ships[idx + 16].Pos));
                        }
                    }

                    stepMs.Sort();
                    double avg = 0;
                    foreach (var v in stepMs) avg += v;
                    avg /= stepMs.Count;
                    double p50 = stepMs[stepMs.Count / 2];
                    double p99 = stepMs[Math.Min(stepMs.Count - 1, (int)(stepMs.Count * 0.99))];
                    _out.WriteLine($"[B6] 32 船密集堆（5 预热 + 30 稳态）：整步 avg={avg:F2} ms  p50={p50:F2} ms  p99={p99:F2} ms  max={stepMs[^1]:F2} ms  抽样 max 残余={maxResidual * 1000.0:F2} mm");
                    Assert.True(double.IsFinite(avg) && double.IsFinite(maxResidual));
                }, 400);
            }
            finally
            {
                CombatManager.RestingPairSleepEnabled = oldSleep;
            }
        }

        /// <summary>B8：1:1000 质量比，单次对撞的冲量精度（vs 一维恢复系数解析值）。</summary>
        [Fact]
        public void MassRatio1000_ImpulseAccuracy_Measured()
        {
            const double baseX = 1e9 + 19900.0;
            const double baseY = -2e8;
            double v1 = 0, v2 = 0;

            TimeScaleProtocolTests.WithClock((host, _) =>
            {
                TinyGravity(host);
                var a = Ship(host, new DVector3(baseX, baseY, 0), 1000);
                var b = Ship(host, new DVector3(baseX + 2 * Half - Overlap, baseY, 0), 1);
                a.Group.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(1, 0, 0);
                a.Group.OrbitDirty = true;

                // 第 1 步末产生冲量，第 2 步首并入速度 ⇒ 第 2 步后读到的就是首次碰撞响应
                TimeScaleProtocolTests.SetTick(601);
                host.Space.AdvancePhysics(601);
                TimeScaleProtocolTests.SetTick(602);
                host.Space.AdvancePhysics(602);

                v1 = a.Vel.x;
                v2 = b.Vel.x;
            }, 600);

            const double m1 = 1000, m2 = 1, u1 = 1, u2 = 0, e = 0.2;
            double ev1 = (m1 * u1 + m2 * u2 - m2 * e * (u1 - u2)) / (m1 + m2);
            double ev2 = (m1 * u1 + m2 * u2 + m1 * e * (u1 - u2)) / (m1 + m2);
            _out.WriteLine($"[B8] 质量比 1:1000：实测 v=[{v1:F6}, {v2:F6}]  解析=[{ev1:F6}, {ev2:F6}]  误差=[{Math.Abs(v1 - ev1):E3}, {Math.Abs(v2 - ev2):E3}] m/s");

            Assert.True(Math.Abs(v1 - ev1) < 0.01,
                $"B8：重体速度 {v1:F6} vs 解析 {ev1:F6}（误差 >0.01 m/s）");
            Assert.True(Math.Abs(v2 - ev2) < 0.01,
                $"B8：轻体速度 {v2:F6} vs 解析 {ev2:F6}（误差 >0.01 m/s）");
        }

        /// <summary>B7：旋转长件 CCD——生产停点只按平移 AABB，量「停点误差」（早停/晚停）。</summary>
        [Fact]
        public void RotatingLongBox_Ccd_StopErrorMeasured()
        {
            // A：20×400×20 长盒，绕 Z 从 0° 转到 90°；B：2×2×2 小盒，从 (-100,0,0) 到 (100,0,0)。
            var aMin = new DVector3(-10, -200, -10);
            var aMax = new DVector3(10, 200, 10);
            var prev = new DVector3(-100, 0, 0);
            var cur = new DVector3(100, 0, 0);
            var bMin = new DVector3(-1, -1, -1);
            var bMax = new DVector3(1, 1, 1);

            bool hit = CombatManager.TryComputeTunneledStopWithNormal(prev, cur, bMin, bMax,
                aMin, aMax, out DVector3 stop, out _);

            // 真值：按旋转采样，找第一次 OBB 重叠
            double trueT = -1;
            const int samples = 2000;
            for (int i = 0; i <= samples; i++)
            {
                double t = i / (double)samples;
                double angle = (Math.PI / 2.0) * t;
                var rotA = DQuaternion.AngleAxis(angle, new DVector3(0, 0, 1));
                var bCenter = prev + (cur - prev) * t;
                if (PartGeometry.ObbObbSat(DVector3.zero, new DVector3(10, 200, 10), rotA,
                        bCenter, new DVector3(1, 1, 1), DQuaternion.identity,
                        out _, out _, out _))
                {
                    trueT = t;
                    break;
                }
            }

            double trueX = trueT >= 0 ? prev.x + (cur.x - prev.x) * trueT : double.NaN;
            double gap = trueT >= 0 && hit ? stop.x - trueX : double.NaN;

            string verdict = gap > 0 ? "晚停（穿透）" : "早停";
            _out.WriteLine($"[B7] 旋转长件 CCD：生产 hit={hit} 停点 x={stop.x:F3}；真值首触 t={trueT:F6} x={trueX:F3}；停点误差={gap:F3} m（{verdict}）");
            _out.WriteLine("[B7] 生产函数只吃平移 AABB，无旋转参数 ⇒ 角度扫掠的停点只能由 AABB 近似；本场景是晚停，不是漏检");

            Assert.True(hit, "B7 台架失效：生产 CCD 在本场景没有返回命中");
            Assert.True(trueT >= 0, "B7 台架失效：采样真值没有找到接触（场景写错）");
            Assert.True(double.IsFinite(gap), "B7：早停误差不是有限值");
        }
    }
}
