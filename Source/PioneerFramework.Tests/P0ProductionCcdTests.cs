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
    /// **P0：生产路径 B7/倾斜停点**（2026-12-11，tests-only；不改生产）。
    ///
    /// 背景：B7 的 3.462 m 与倾斜件的 33.450 m 都是**组件级**读数
    /// （直接调 `TryComputeTunneledStopWithNormal`），没走生产链。生产链还有两层：
    ///   1. `GroupCollisionCache.prevMin/prevMax` 相对扫掠并集（`CombatManager` 1303–1318）；
    ///   2. `RefineTunneledStopToParts` 沿路径采样**精确 part 窄相**再二分（`:1790–1833`）。
    /// 本台架用 `SpaceAiRuntimeTestHost` 跑真实 `SpaceGameComp.AdvancePhysics`
    /// → `CombatManager.OnPhysicsStepCompleted` → `CheckShipCollisions`，量**真实停点**。
    ///
    /// 场景（相对 A 的组参照系；世界坐标加 BaseX/BaseY 防与天体相交）：
    ///   · S1 旋转 90°/步（B7 同款）：A=20×400×20 绕 Z 0→90°，B=2×2×2 从 (−100,0) 到 (+100,0)；
    ///   · S2 旋转 10°/步（现实转速）：同上路径；
    ///   · S3 倾斜 45° 静止（33.450 m 早停同款）：B 从 (−300,100) 到 (+300,100)。
    ///
    /// 真值口径：同一运动学模型（B 直线、A 转角线性）下，逐 part OBB-SAT 的**首个**接触点；
    /// 采样 1e5 + 40 次二分。生产读数 = 该物理步结束后的 B 位置（含停位与响应分离，即玩家实际看到的结果）。
    ///
    /// 判据（交接件 §3 P0）：
    ///   · 生产误差 ≤0.1 m ⇒ A（件级 OBB sweep）降级为“文档 + 组件级原型保留”；
    ///   · 生产误差 &gt;0.1 m ⇒ 进入 A。
    /// 本文件只做读数量测与台架自证（生产链真的接管、真值真的存在）；阈值裁决写进报告/设计件。
    /// </summary>
    public class P0ProductionCcdTests
    {
        private readonly ITestOutputHelper _out;
        public P0ProductionCcdTests(ITestOutputHelper output) => _out = output;

        private const double BaseX = 1e9 + 19900.0;
        private const double BaseY = -2e8;

        private static readonly DVector3 LongHalf = new(10, 200, 10);
        private static readonly DVector3 SmallHalf = new(1, 1, 1);
        private static readonly DVector3 SmallSize = new(2, 2, 2);

        private sealed class Rig
        {
            public SpaceEntityGroup Group;
            public SpaceEntity Entity;
            public double X => Group.CurrentOrbit.positionSystem.v.x - BaseX;
            public double Y => Group.CurrentOrbit.positionSystem.v.y - BaseY;
        }

        private static Rig Ship(SpaceAiRuntimeTestHost host, double x, double y, DVector3 size,
            DQuaternion partRot)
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
                positionSystem = (SystemVec3)new DVector3(BaseX + x, BaseY + y, 0),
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
            entity.SetRotation(DQuaternion.identity);
            var part = new SpacePart
            {
                partId = 1,
                positionShip = DVector3.zero,
                boundsSizeShip = size,
                rotationShip = partRot,
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            group.AddEntity(eid);
            return new Rig { Group = group, Entity = entity };
        }

        private static void TinyGravity(SpaceAiRuntimeTestHost host)
        {
            var bodies = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools
                .Field(typeof(CelestialBodyManager), "bodiesById").GetValue(bodies);
            table[0] = table[0] with { gravitationalParameter = 1e-100 };
        }

        /// <summary>
        /// 真值首触（相对 A 组参照系）：B 从 prev 直线到 cur；A 的件绕 Z 在一步内转 spinAngle（弧度），
        /// 件自身姿态 partRot（船体系）。生产姿态合成 = R_group · R_part。
        /// </summary>
        private static double TruthFirstHitX(DVector3 prev, DVector3 cur, DVector3 halfA,
            DQuaternion partRot, double spinAngle)
        {
            bool Hit(double t)
            {
                var rg = spinAngle == 0.0
                    ? DQuaternion.identity
                    : DQuaternion.AngleAxis(spinAngle * t, new DVector3(0, 0, 1));
                var rotA = rg * partRot;
                var b = prev + (cur - prev) * t;
                return PartGeometry.ObbObbSat(DVector3.zero, halfA, rotA, b, SmallHalf,
                    DQuaternion.identity, out _, out _, out _);
            }

            const int n = 100000;
            double lastNo = 0.0, firstYes = -1.0;
            for (int i = 1; i <= n; i++)
            {
                double t = i / (double)n;
                if (!Hit(t)) { lastNo = t; continue; }
                firstYes = t;
                break;
            }
            Assert.True(firstYes >= 0.0, "P0 台架失效：真值没找到首触（场景几何写错）");
            for (int k = 0; k < 40; k++)
            {
                double mid = 0.5 * (lastNo + firstYes);
                if (Hit(mid)) firstYes = mid; else lastNo = mid;
            }
            return prev.x + (cur.x - prev.x) * firstYes;
        }

        private readonly struct Reading
        {
            public readonly double TruthX, GroupStopX, RefineX, ProdX, ProdY, Err;
            public readonly int CcdRefine, RespCcd, RotatingSweeps, RotatingHitTests;
            public readonly double CcdMicros, RotatingMicros;
            public Reading(double truthX, double groupStopX, double refineX, double prodX, double prodY,
                double err, int ccdRefine, int respCcd, int rotatingSweeps,
                double ccdMicros, double rotatingMicros, int rotatingHitTests)
            {
                TruthX = truthX; GroupStopX = groupStopX; RefineX = refineX;
                ProdX = prodX; ProdY = prodY; Err = err;
                CcdRefine = ccdRefine; RespCcd = respCcd; RotatingSweeps = rotatingSweeps;
                CcdMicros = ccdMicros; RotatingMicros = rotatingMicros;
                RotatingHitTests = rotatingHitTests;
            }
        }

        /// <summary>
        /// 只读回放生产 CCD 的两段：组盒停点（`TryComputeTunneledStopWithNormal`）
        /// + 件级细化（`RefineStopBySampling`，命中函数 = 组当前位姿下的件级 OBB-SAT）。
        /// 用途：把“CCD 停点误差”和“停位后的响应分离”分开；不改生产。
        /// </summary>
        private static (double groupStopX, double refineX) ReplayCcd(
            DVector3 prevRel, DVector3 curRel, DVector3 halfA, DQuaternion partRotA, DQuaternion groupRotA,
            DVector3 aMinRel, DVector3 aMaxRel, DVector3 halfB)
        {
            bool hit = CombatManager.TryComputeTunneledStopWithNormal(prevRel, curRel,
                -halfB, halfB, aMinRel, aMaxRel, out DVector3 stopRel, out _);
            if (!hit) return (double.NaN, double.NaN);

            var rotA = groupRotA * partRotA;
            var delta = curRel - prevRel;
            int samples = (int)Math.Ceiling(delta.magnitude / 8.0);
            if (samples < 8) samples = 8;
            else if (samples > 32) samples = 32;
            DVector3 refined = CombatManager.RefineStopBySampling(t =>
            {
                var rel = prevRel + delta * t;
                return PartGeometry.ObbObbSat(DVector3.zero, halfA, rotA, rel, halfB,
                    DQuaternion.identity, out _, out _, out _);
            }, prevRel, delta, stopRel, samples);
            return (stopRel.x, refined.x);
        }

        /// <summary>
        /// 跑真实生产链：暖步（全员静止，让 `shipPrevPositions/Aabbs` 就位）→ 测量步（设 ω 与 B 速度）。
        /// 每个场景先跑一遍丢弃（JIT/首帧），第二遍才是读数——与 `CcdRefineLastMicros` 的“第二发即稳态”同口径。
        /// </summary>
        private static Reading Run(double aPartTiltDeg, double spinDegPerStep, double bSpeed,
            double bStartX, double bStartY, int dtTicks = 1)
        {
            RunOnce(aPartTiltDeg, spinDegPerStep, bSpeed, bStartX, bStartY, dtTicks);
            return RunOnce(aPartTiltDeg, spinDegPerStep, bSpeed, bStartX, bStartY, dtTicks);
        }

        private static Reading RunOnce(double aPartTiltDeg, double spinDegPerStep, double bSpeed,
            double bStartX, double bStartY, int dtTicks)
        {
            Reading result = default;
            TimeScaleProtocolTests.WithClock((host, _) =>
            {
                TinyGravity(host);
                DQuaternion tilt = aPartTiltDeg == 0.0
                    ? DQuaternion.identity
                    : DQuaternion.AngleAxis(aPartTiltDeg * Math.PI / 180.0, new DVector3(0, 0, 1));
                var a = Ship(host, 0, 0, new DVector3(2 * LongHalf.x, 2 * LongHalf.y, 2 * LongHalf.z), tilt);
                var b = Ship(host, bStartX, bStartY, SmallSize, DQuaternion.identity);

                // 暖步：让上一位置/扫掠历史就位（首步 hasPrev=false ⇒ 检测不到 tunneling）。
                TimeScaleProtocolTests.SetTick(101);
                host.Space.AdvancePhysics(101);

                DVector3 aStart = a.Group.CurrentOrbit.positionSystem.v;
                DVector3 bStart = b.Group.CurrentOrbit.positionSystem.v;

                a.Group.angularVelocity = new DVector3(0, 0, spinDegPerStep * Math.PI / 180.0);
                b.Group.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(bSpeed, 0, 0);
                b.Group.OrbitDirty = true;

                CombatManager.ResetVoxelProbe();          // 同时清 CcdRefineEvents
                CombatManager.ResetResponseBranches();

                int executeTick = 101 + dtTicks;
                TimeScaleProtocolTests.SetTick(executeTick);
                host.Space.AdvancePhysics(executeTick);

                var prevRel = bStart - aStart;
                var curRel = prevRel + new DVector3(bSpeed * dtTicks, 0, 0);
                double truthX = TruthFirstHitX(prevRel, curRel, LongHalf, tilt,
                    spinDegPerStep * Math.PI / 180.0 * dtTicks);

                // 只读回放：生产同一对纯函数（组盒停点 + 件级细化），分开看两段误差。
                a.Entity.GetBroadphaseAabb(out DVector3 aMinRel, out DVector3 aMaxRel);
                var (groupStopX, refineX) = ReplayCcd(prevRel, curRel, LongHalf, tilt,
                    a.Group.CurrentOrbit.rotation, aMinRel, aMaxRel, SmallHalf);

                double prodX = b.X, prodY = b.Y;
                result = new Reading(truthX, groupStopX, refineX, prodX, prodY, prodX - truthX,
                    CombatManager.CcdRefineEvents,
                    CombatManager.RespImpactCcd + CombatManager.RespExplosionCcd,
                    CombatManager.RotatingCcdSweeps,
                    CombatManager.CcdRefineLastMicros,
                    CombatManager.RotatingCcdLastMicros,
                    CombatManager.RotatingCcdHitTests);
            }, 100);
            return result;
        }

        private void Dump(string tag, Reading r, double bStartX, double bSpeed, int dtTicks = 1)
        {
            _out.WriteLine($"[{tag}] 真值首触 x={r.TruthX:F3}；组盒停点 x={r.GroupStopX:F3}；" +
                           $"件级细化停点 x={r.RefineX:F3}；生产落点 x={r.ProdX:F3} y={r.ProdY:F3}");
            _out.WriteLine($"[{tag}] 误差：组盒={r.GroupStopX - r.TruthX:F3} m｜细化={r.RefineX - r.TruthX:F3} m" +
                           $"｜生产落点={r.Err:F3} m（正=晚停/穿透）");
            _out.WriteLine($"[{tag}] 生产链：CcdRefine 次数={r.CcdRefine} 旋转扫掠={r.RotatingSweeps}" +
                           $"（{r.RotatingMicros:F1}µs / SAT {r.RotatingHitTests} 次）CCD 响应={r.RespCcd} " +
                           $"细化耗时={r.CcdMicros:F1}µs；扫掠入口={CombatManager.RotatingCcdCalls} " +
                           $"无件={CombatManager.RotatingCcdNoParts} 无历史={CombatManager.RotatingCcdNoHistory} " +
                           $"ω门控={CombatManager.RotatingCcdSpinGate}；自由飞行终点 x={bStartX + bSpeed * dtTicks:F1}");
        }

        /// <summary>P0 判据：生产停点误差 ≤0.1 m（交接件 §3）。A 之后三条场景都必须满足。</summary>
        private static void AssertStopError(string tag, Reading r)
        {
            Assert.True(Math.Abs(r.Err) <= 0.1,
                $"{tag}：生产停点误差 {r.Err:F3} m（判据 ≤0.1 m）");
        }

        [Fact]
        public void S1_Rotate90PerStep_ProductionStopError()
        {
            // B7 同款：90°/步、200 m/步。生产链此前根本不进 tunneling 分支（终点盒已重叠）⇒ 穿过 114.5 m。
            var r = Run(aPartTiltDeg: 0.0, spinDegPerStep: 90.0, bSpeed: 200.0,
                bStartX: -100.0, bStartY: 0.0);
            Dump("P0-S1 旋转90°/步", r, -100.0, 200.0);

            // 台架自证：A 之后应由「旋转扫掠」接管并真的响应（不是被侧向弹出）。
            Assert.True(r.RotatingSweeps > 0, "P0-S1 台架失效：A 的件级旋转扫掠没进入");
            Assert.True(r.RespCcd > 0, "P0-S1 台架失效：生产链没走 CCD 响应分支");
            AssertStopError("P0-S1", r);
        }

        [Fact]
        public void S1b_Rotate90PerSecond_Dt2_ProductionStopError()
        {
            // 游戏内 Normal 是 2 s/步（in-game 实测 dt=2.00s）：90°/s × 2 s = 180°、200 m/s × 2 s = 400 m。
            // 判据与 dt=1 相同（≤0.1 m）——算法按 t 参数化，dt 不应影响首触 x。
            var r = Run(aPartTiltDeg: 0.0, spinDegPerStep: 90.0, bSpeed: 200.0,
                bStartX: -100.0, bStartY: 0.0, dtTicks: 2);
            Dump("P0-S1b 旋转90°/s·dt=2s", r, -100.0, 200.0, dtTicks: 2);

            Assert.True(r.RotatingSweeps > 0, "P0-S1b 台架失效：A 的件级旋转扫掠没进入");
            Assert.True(r.RespCcd > 0, "P0-S1b 台架失效：生产链没走 CCD 响应分支");
            AssertStopError("P0-S1b", r);
        }

        [Fact]
        public void S1c_Rotate90PerSecond_Dt8_ProductionStopError()
        {
            // Fast 档：8 s/步 ⇒ 90°/s × 8 s = 720°（两整圈）、200 m/s × 8 s = 1600 m。
            // 关键风险：RotationDelta 求四元数最小角，720° ≡ 0° ⇒ 扫掠会以为“没转”。
            var r = Run(aPartTiltDeg: 0.0, spinDegPerStep: 90.0, bSpeed: 200.0,
                bStartX: -100.0, bStartY: 0.0, dtTicks: 8);
            Dump("P0-S1c 旋转90°/s·dt=8s", r, -100.0, 200.0, dtTicks: 8);

            Assert.True(r.TruthX > -200.0 && r.TruthX < 1600.0, "P0-S1c 台架失效：真值异常");
            AssertStopError("P0-S1c", r);
        }

        [Fact]
        public void S2_Rotate10PerStep_ProductionStopError()
        {
            // 现实转速量级（10°/s）：一步转 10°，B 一步 200 m。
            var r = Run(aPartTiltDeg: 0.0, spinDegPerStep: 10.0, bSpeed: 200.0,
                bStartX: -100.0, bStartY: 0.0);
            Dump("P0-S2 旋转10°/步", r, -100.0, 200.0);

            Assert.True(r.RotatingSweeps > 0, "P0-S2 台架失效：A 的件级旋转扫掠没进入");
            Assert.True(r.RespCcd > 0, "P0-S2 台架失效：生产链没走 CCD 响应分支");
            AssertStopError("P0-S2", r);
        }

        [Fact]
        public void S3_Tilted45Static_ProductionStopError()
        {
            // 倾斜件同款：A 绕 Z 倾斜 45° 静止；B 沿 X 从 −300 到 +300（y=100）。
            var r = Run(aPartTiltDeg: 45.0, spinDegPerStep: 0.0, bSpeed: 600.0,
                bStartX: -300.0, bStartY: 100.0);
            Dump("P0-S3 倾斜45°静止", r, -300.0, 600.0);

            // 非旋转对：必须走既有组盒+件级细化（A 的门控不得把非旋转对也拖进新路径）。
            Assert.Equal(0, r.RotatingSweeps);
            Assert.True(r.CcdRefine > 0, "P0-S3 台架失效：生产链没进 CCD 细化（场景没触发 tunneling）");
            Assert.True(r.RespCcd > 0, "P0-S3 台架失效：生产链没走 CCD 响应分支");
            AssertStopError("P0-S3", r);
        }
    }
}
