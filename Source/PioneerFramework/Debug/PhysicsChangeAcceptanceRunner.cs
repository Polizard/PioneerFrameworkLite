using System;
using System.Collections.Generic;
using System.Text;
using PioneerFramework.Combat;
using PioneerFramework.Components;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **物理动刀一键验收（C / A / B）**（2026-12-11）。
    ///
    /// C（倾斜粗筛）、A（旋转感知 CCD）、B（part 几何缓存版本键）是 2026-12-11 对碰撞后端的三刀。
    /// 既有「CCD part 细化·一键」只覆盖**平移**，覆盖不到旋转/倾斜/缓存失效。本入口一次点击跑三条：
    ///   · **C 倾斜粗筛**：45° 倾斜 20×400×20 件 → `GetLocalBounds` 必须含倾斜（x≈±148.5），
    ///     射线 x=140 命中；未倾斜对照必须仍是 x≈±10、射线不命中。
    ///   · **B 缓存失效**：两船轻挤压，`MovePart` 改一件坐标 → 下一步该组几何必须重建、件 AABB 真的变。
    ///   · **A 旋转 CCD**：20×400×20 长杆 90°/步 自转 + 2×2×2 目标一步穿越（P0-S1 同款）。
    ///     生产落点 vs 同运动学真值（件级 OBB 首触）误差 ≤0.5 m，且必须由**旋转扫掠**接管
    ///     （`CcdRefineEvents` 不得增加——增加说明扫掠回落到旧细化）。
    ///
    /// 2026-12-11 19:19 实机首跑 FAIL 的教训（本版修正）：
    ///   ① 真值只在**武装时**抓一次起点 —— 若该对在第一步没被处理，碰撞其实在后面的步，真值会用旧起点；
    ///      现在**每步推进** `prevRel/prevRodRot/prevVel`，只在 `sweeps/resp` 增量的那一步用“该步起点”算。
    ///   ② 步长原来用 `TicksGame` 差 —— 同 tick 多步会被记成 1；现在读 `TimeScaleManager.CurrentPhysicsStep.Duration`。
    ///   ③ `RotatingCcdSweeps` 是**入口**计数，返回 false 也会 +1；现在同时看 `CcdRefineEvents` 增量，
    ///      细化也涨 ⇒ 扫掠没给出停点、走的是旧路径，直接判 FAIL 并打印两组增量。
    ///   ④ 打印 `dt`、转角、`prev/cur/free`、真值、实体/组姿态差、组盒旧路径，便于下一轮定因。
    ///
    /// 口径：`Tick()` 每物理步调用一次（挂在 `DebugShipSpawner.TickSimpleCcdDemoOneClick` 顶部，
    /// 不新增后端调用点）。空闲第一行返回，零成本。只清理自己创建的组。
    /// </summary>
    public static class PhysicsChangeAcceptanceRunner
    {
        private const int TimeoutSteps = 30;
        private const double BaseX = 1.2e9;
        private const double BaseY = -6.0e8;
        private static readonly DVector3 RodHalf = new(10, 200, 10);
        private static readonly DVector3 TargetHalf = new(1, 1, 1);

        private static bool pending;
        private static int stage;          // 1=暖步（让姿态历史就位） 2=已武装
        private static int stageSteps;

        private static int rodGroup = -1, targetGroup = -1;
        private static int cacheAGroup = -1, cacheBGroup = -1;
        private static readonly List<int> spawned = new();

        private static bool savedCaptureRecords, savedDetailedCollision;

        // A 的“本步起点”快照（每步推进）
        private static DVector3 prevRel;
        private static DQuaternion prevRodRot;
        private static DVector3 prevVel;     // 目标的本步起始绝对速度
        private static DVector3 prevVelA;    // 长杆的本步起始绝对速度（引力场里不能假设为 0）
        private static DVector3 prevOmegaA;  // 长杆本步起始角速度（还原多圈转角，720° 不能读成 0°）
        private static double prevStepTick;
        // 基线
        private static int sweepBaseline, respBaseline, refineBaseline;
        private static int buildsBaseline;
        private static bool bDone, aDone;
        private static bool cPass, bPass, aPass;
        private static string cDetail = "", bDetail = "", aDetail = "";

        public static bool IsRunning => pending;

        /// <summary>headless 自测用：测试宿主的 `TickManager` 是未初始化对象，直接写 `CurTimeSpeed`
        /// 会走到 `Find.GravshipController` 空引用；自测把它置 true 跳过这一行（游戏内保持 false）。</summary>
        internal static bool SkipTickSpeedWrite;

        /// <summary>最近一次一键验收的结果（headless 自测/外部读用）。</summary>
        internal static bool LastFinished, LastC, LastB, LastA;
        internal static string LastDetail = "";
        internal static void ResetLastResult()
        {
            LastFinished = LastC = LastB = LastA = false;
            LastDetail = "";
        }

        // ── 入口（调试菜单按钮）─────────────────────────────────────────────

        public static void Run()
        {
            var spaceGame = Current.Game?.GetComponent<SpaceGameComp>();
            var combat = Current.Game?.GetComponent<CombatManager>();
            if (spaceGame == null || combat == null)
            {
                Log.Warning("[物理动刀验收] 不在太空场景（缺 SpaceGameComp / CombatManager）");
                return;
            }
            if (pending)
            {
                Messages.Message("物理动刀验收已在跑：等自动结算即可。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            CleanupPrevious(spaceGame);
            bDone = aDone = false;
            cPass = bPass = aPass = false;
            cDetail = bDetail = aDetail = "";
            spawned.Clear();

            savedCaptureRecords = CombatManager.CaptureCollisionRecords;
            savedDetailedCollision = CombatManager.DebugDetailedCollision;
            CombatManager.CaptureCollisionRecords = true;    // 记撞击记录 + 关掉静置对休眠
            CombatManager.DebugDetailedCollision = false;    // 验收不刷日志

            // 用户可能是暂停/0× 点的按钮 ⇒ 强制回 1×（与复杂碰撞验收同口径）。
            spaceGame.DesiredTimeScale = TimeScaleLevel.Normal;
            Current.Game?.GetComponent<TimeScaleManager>()?.SetNormalMode();
            if (!SkipTickSpeedWrite) Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;

            // C：纯内存实体，立即判（不占地、不用等物理）
            CheckTiltedCoarseBounds();

            // B 的场地：两艘 2 件小船，轻挤压（保证每步都走精确窄相）
            int faction = Faction.OfPlayer?.loadID ?? 0;
            var basePos = new DVector3(BaseX, BaseY, 0);
            var cacheA = CreateShip(spaceGame, faction, basePos, DVector3.zero, BuildCacheParts());
            var cacheB = CreateShip(spaceGame, faction, basePos + new DVector3(2.0 - 0.01, 0, 0),
                DVector3.zero, BuildCacheParts());
            cacheAGroup = cacheA.GroupId;
            cacheBGroup = cacheB.GroupId;
            spawned.Add(cacheAGroup);
            spawned.Add(cacheBGroup);

            // A 的场地：长杆 + 小目标。先静止空跑 2 步（让 shipPrev/姿态历史就位），再武装。
            var rod = CreateShip(spaceGame, faction, basePos + new DVector3(0, 2.0e8, 0),
                DVector3.zero, BuildRodParts());
            var target = CreateShip(spaceGame, faction, basePos + new DVector3(-100, 2.0e8, 0),
                DVector3.zero, BuildTargetParts());
            rodGroup = rod.GroupId;
            targetGroup = target.GroupId;
            spawned.Add(rodGroup);
            spawned.Add(targetGroup);
            rod.exemptPlanetCollision = true;
            target.exemptPlanetCollision = true;
            rod.IsMovable = true;
            target.IsMovable = true;

            stage = 1;
            stageSteps = 0;
            pending = true;
            Log.Message("[物理动刀验收] 已布置：C 已判（见下）；B 两船轻挤压；A 长杆+目标先静止 2 步。" +
                        "接着会自动旋转/推进并结算（约 3–5 个物理步）。");
            Messages.Message("物理动刀验收：已布置，等 3–5 个物理步自动出结论。",
                MessageTypeDefOf.TaskCompletion, false);
        }

        // ── 每物理步（挂在既有 CCD 一键 tick 上）────────────────────────────

        public static void Tick()
        {
            if (!pending) return;
            var spaceGame = Current.Game?.GetComponent<SpaceGameComp>();
            if (spaceGame == null) { Finish(spaceGame); return; }

            stageSteps++;

            if (stage == 1)
            {
                if (stageSteps < 2) return;
                var rod = spaceGame.GetGroupById(rodGroup);
                var target = spaceGame.GetGroupById(targetGroup);
                if (rod == null || target == null) { aDetail = "长杆/目标丢失"; aDone = true; Finish(spaceGame); return; }

                // 武装：让长杆以 90°/步 自转、目标以 200 m/s 穿过来。快照 = 本步起点（下一步的“上一步末”）。
                // ⚠ 2026-12-11 实机教训：测试在引力场里，两船都会先加速；只重置目标会让“相对速度”混入长杆的下落速度。
                // 这里把两边绝对速度都归零，真值再用“相对速度”算（见 VerifyA）。
                rod.CurrentOrbit.velocitySystem = SystemVec3.zero;
                rod.OrbitDirty = true;
                target.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(200, 0, 0);
                target.OrbitDirty = true;
                prevRel = target.CurrentOrbit.positionSystem.v - rod.CurrentOrbit.positionSystem.v;
                prevRodRot = rod.CurrentOrbit.rotation;
                prevVel = new DVector3(200, 0, 0);
                prevVelA = DVector3.zero;
                prevStepTick = spaceGame.LastPhysicsStepTick;   // 本步结束 tick = 下一步起点
                target.CurrentOrbit.velocitySystem = (SystemVec3)prevVel;
                target.OrbitDirty = true;
                rod.angularVelocity = new DVector3(0, 0, Math.PI / 2.0);   // 90°/s（本步时长决定总角）
                prevOmegaA = rod.angularVelocity;
                sweepBaseline = CombatManager.RotatingCcdSweeps;
                respBaseline = CombatManager.RespImpactCcd + CombatManager.RespExplosionCcd;
                refineBaseline = CombatManager.CcdRefineEvents;

                // B：在这一步之前改件坐标，下一步必须重建
                var cacheA = spaceGame.GetGroupById(cacheAGroup);
                var cacheEntity = cacheA != null ? FirstEntity(spaceGame, cacheA) : null;
                buildsBaseline = CombatManager.ExactLocalPartsBuilds;
                if (cacheEntity == null) { bDetail = "B 场景丢失"; bDone = true; }
                else if (!cacheEntity.MovePart(1, new DVector3(0.5, 0, 0))) { bDetail = "MovePart 失败"; bDone = true; }

                stage = 2;
                stageSteps = 0;
                return;
            }

            // stage 2：先把本步终态读出来
            var rodNow = spaceGame.GetGroupById(rodGroup);
            var targetNow = spaceGame.GetGroupById(targetGroup);
            if (rodNow == null || targetNow == null) { aDetail = "撞击后长杆/目标丢失"; aDone = true; Finish(spaceGame); return; }

            DVector3 curRel = targetNow.CurrentOrbit.positionSystem.v - rodNow.CurrentOrbit.positionSystem.v;
            DQuaternion curRot = rodNow.CurrentOrbit.rotation;
            DVector3 curVel = targetNow.CurrentOrbit.velocitySystem.v;
            DVector3 curVelA = rodNow.CurrentOrbit.velocitySystem.v;

            if (!bDone) CheckCacheInvalidated(spaceGame);

            int sweepDelta = CombatManager.RotatingCcdSweeps - sweepBaseline;
            int respDelta = CombatManager.RespImpactCcd + CombatManager.RespExplosionCcd - respBaseline;
            int refineDelta = CombatManager.CcdRefineEvents - refineBaseline;
            double stepEnd = spaceGame.LastPhysicsStepTick;
            double dt = stepEnd - prevStepTick;
            if (!aDone && (sweepDelta > 0 || respDelta > 0))
            {
                VerifyA(spaceGame, rodNow, curRel, curRot, dt, sweepDelta, respDelta, refineDelta);
            }

            // 推进“本步初 = 上一步末”快照（关键修正：不是只在武装时抓一次）
            prevRel = curRel;
            prevRodRot = curRot;
            prevVel = curVel;
            prevVelA = curVelA;
            prevOmegaA = rodNow.angularVelocity;
            prevStepTick = stepEnd;

            // B 场景持续推进：每步给小速度，保证接触帧不断
            var cb = spaceGame.GetGroupById(cacheBGroup);
            if (cb != null)
            {
                cb.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-0.5, 0, 0);
                cb.OrbitDirty = true;
            }

            if ((bDone && aDone) || stageSteps >= TimeoutSteps)
            {
                if (!bDone) { bPass = false; bDetail = "超时未结算"; }
                if (!aDone)
                {
                    aPass = false;
                    int sd = CombatManager.RotatingCcdSweeps - sweepBaseline;
                    int rd = CombatManager.CcdRefineEvents - refineBaseline;
                    aDetail = $"超时未触发 CCD（扫掠+{sd} 细化+{rd}）——看 [CCD探针]/[碰撞链成本]";
                }
                Finish(spaceGame);
            }
        }

        // ── C：倾斜粗筛 ─────────────────────────────────────────────────────

        private static void CheckTiltedCoarseBounds()
        {
            var tilt = DQuaternion.AngleAxis(Math.PI / 4, new DVector3(0, 0, 1));

            var tilted = new SpaceEntity(990001, 1);
            tilted.SetRotation(DQuaternion.identity);
            tilted.SetParts(new List<SpacePart>
            {
                new SpacePart
                {
                    partId = 1, positionShip = DVector3.zero,
                    boundsSizeShip = new DVector3(20, 400, 20), rotationShip = tilt
                }
            });
            tilted.GetLocalBounds(out DVector3 tMin, out DVector3 tMax);
            var rayA = new DVector3(140, -300, 0);
            var rayB = new DVector3(140, 300, 0);
            bool tiltedRay = CombatGrid.RaySlabIntersection(rayA, rayB, tMin, tMax,
                out _, out _, out _);
            DQuaternion inv = DQuaternion.Inverse(tilt);
            bool actualObb = CombatGrid.RaySlabIntersection(
                DVector3.Rotate(rayA, inv), DVector3.Rotate(rayB, inv),
                -new DVector3(10, 200, 10), new DVector3(10, 200, 10), out _, out _, out _);

            var flat = new SpaceEntity(990002, 1);
            flat.SetRotation(DQuaternion.identity);
            flat.SetParts(new List<SpacePart>
            {
                new SpacePart { partId = 1, positionShip = DVector3.zero, boundsSizeShip = new DVector3(20, 400, 20) }
            });
            flat.GetLocalBounds(out DVector3 fMin, out DVector3 fMax);
            bool flatRay = CombatGrid.RaySlabIntersection(rayA, rayB, fMin, fMax, out _, out _, out _);

            double tiltHalfX = tMax.x;
            double flatHalfX = fMax.x;
            cPass = tiltedRay && actualObb && !flatRay
                    && tiltHalfX > 140.0 && tiltHalfX < 160.0
                    && Math.Abs(flatHalfX - 10.0) < 0.01;
            cDetail = $"倾斜件 localBounds.x=±{tiltHalfX:F2}（期望 ≈148.49）· 射线 x=140 命中={tiltedRay} · " +
                      $"未倾斜对照 x=±{flatHalfX:F2}（期望 10）命中={flatRay}";
        }

        // ── B：缓存失效 ─────────────────────────────────────────────────────

        private static void CheckCacheInvalidated(SpaceGameComp spaceGame)
        {
            var a = spaceGame.GetGroupById(cacheAGroup);
            var e = a != null ? FirstEntity(spaceGame, a) : null;
            if (e == null) { bPass = false; bDetail = "B 场景丢失"; bDone = true; return; }

            e.GetPartAabbSystem(0, out DVector3 min, out _);
            double movedMinX = min.x;              // 件心 0.5、半宽 1 ⇒ −0.5
            int built = CombatManager.ExactLocalPartsBuilds - buildsBaseline;
            bool geometryMoved = Math.Abs(movedMinX - (-0.5)) < 1e-6;
            bool rebuilt = built >= 1;
            bPass = geometryMoved && rebuilt;
            bDetail = $"MovePart 后下一步：几何 min.x={movedMinX:F3}（期望 −0.500）· 重建 +{built}（期望 ≥1）";
            bDone = true;
        }

        // ── A：旋转 CCD ─────────────────────────────────────────────────────

        private static void VerifyA(SpaceGameComp spaceGame, SpaceEntityGroup rodNow,
            DVector3 curRel, DQuaternion curRot, double dt,
            int sweepDelta, int respDelta, int refineDelta)
        {
            if (!(dt > 0.0))
            {
                aPass = false;
                aDetail = $"拿不到物理步长（LastPhysicsStepTick 未推进：dt={dt:F3}）——不做猜测";
                aDone = true;
                return;
            }

            StepRotation(prevRodRot, curRot, dt, out DVector3 stepAxis, out double angle);
            DVector3 vRel0 = prevVel - prevVelA;              // 相对速度（引力场里绝不能用目标的绝对速度）
            DVector3 curFree = prevRel + vRel0 * dt;
            double truthX = TruthFirstHitX(prevRel, curFree, prevRodRot, stepAxis, angle);
            double err = curRel.x - truthX;

            // 旧路径回放：用“终点姿态”的组盒算停点（A 之前的做法）
            var rodEntity = FirstEntity(spaceGame, rodNow);
            string oldPath;
            double syncDeg = double.NaN;
            if (rodEntity != null)
            {
                rodEntity.GetBroadphaseAabb(out DVector3 aMin, out DVector3 aMax);
                bool oldHit = CombatManager.TryComputeTunneledStopWithNormal(prevRel, curFree,
                    -TargetHalf, TargetHalf, aMin, aMax, out DVector3 oldStop, out _);
                oldPath = oldHit ? $"{oldStop.x - prevRel.x:F2}m" : "无停点（起点已在盒内）";
                RotationDelta(rodEntity.Rotation, rodNow.CurrentOrbit.rotation, out _, out double sync);
                syncDeg = sync * 180.0 / Math.PI;
            }
            else oldPath = "无实体";

            // 判据：扫掠必须接管（细化不得增加），停点误差 ≤0.5 m，且确实停在长杆之前。
            aPass = sweepDelta > 0 && refineDelta == 0 && Math.Abs(err) <= 0.5 && curRel.x < 0;
            double appliedRelX = CombatManager.RotatingCcdLastAppliedWorldX
                                 - rodNow.CurrentOrbit.positionSystem.v.x;
            aDetail = $"dt={dt:F2}s · 转角={angle * 180.0 / Math.PI:F1}° · vRel0={vRel0.x:F2} · " +
                      $"扫掠+{sweepDelta} 细化+{refineDelta} 响应+{respDelta} · " +
                      $"prevRel.x={prevRel.x:F2} curRel.x={curRel.x:F3} free.x={curFree.x:F2} · " +
                      $"真值 x={truthX:F3} 误差={err:F3}m（阈值 0.5）· " +
                      $"实体/组姿态差={syncDeg:F1}° · 组盒旧路径={oldPath} · " +
                      $"扫掠输入[prev={CombatManager.RotatingCcdLastPrevRelX:F2} " +
                      $"delta={CombatManager.RotatingCcdLastDeltaX:F2} " +
                      $"angle={CombatManager.RotatingCcdLastAngleDeg:F1}° " +
                      $"n={CombatManager.RotatingCcdLastSweepSamples} " +
                      $"found={CombatManager.RotatingCcdLastFound} " +
                      $"firstYes={CombatManager.RotatingCcdLastFirstYes:F4} " +
                      $"stopRel={CombatManager.RotatingCcdLastStopRelX:F3}] " +
                      $"应用落点={appliedRelX:F3} 件接触={CombatManager.RotatingCcdLastHasPartContact} · " +
                      $"绝对[ΔA={CombatManager.RotatingCcdLastCurAX - CombatManager.RotatingCcdLastPrevAX:F2} " +
                      $"ΔB={CombatManager.RotatingCcdLastCurBX - CombatManager.RotatingCcdLastPrevBX:F2} " +
                      $"prevA={CombatManager.RotatingCcdLastPrevAX - BaseX:F2} " +
                      $"prevB={CombatManager.RotatingCcdLastPrevBX - BaseX:F2} " +
                      $"curA={CombatManager.RotatingCcdLastCurAX - BaseX:F2} " +
                      $"curB={CombatManager.RotatingCcdLastCurBX - BaseX:F2}]";
            aDone = true;
        }

        /// <summary>真值：杆从 prevRot 起、绕 axis 线性转 angle（可多圈），目标直线运动；件级 OBB 首触。</summary>
        private static double TruthFirstHitX(DVector3 prevRel, DVector3 curRel,
            DQuaternion prevRot, DVector3 axis, double angle)
        {
            var delta = curRel - prevRel;
            bool Hit(double t)
            {
                DQuaternion r = angle <= 0
                    ? prevRot
                    : DQuaternion.AngleAxis(angle * t, axis) * prevRot;
                DVector3 b = prevRel + delta * t;
                return PartGeometry.ObbObbSat(DVector3.zero, RodHalf, r, b, TargetHalf,
                    DQuaternion.identity, out _, out _, out _);
            }

            const int n = 4096;
            double lastNo = 0, firstYes = -1;
            for (int i = 1; i <= n; i++)
            {
                double t = i / (double)n;
                if (!Hit(t)) { lastNo = t; continue; }
                firstYes = t;
                break;
            }
            if (firstYes < 0) return double.NaN;
            for (int k = 0; k < 32; k++)
            {
                double mid = 0.5 * (lastNo + firstYes);
                if (Hit(mid)) firstYes = mid; else lastNo = mid;
            }
            return prevRel.x + delta.x * firstYes;
        }

        /// <summary>本步转角：优先 |ω|·dt（保留多圈；720° 的四元数最小角是 0°），与终点姿态核对后采用。</summary>
        private static void StepRotation(DQuaternion prev, DQuaternion cur, double dt,
            out DVector3 axis, out double angle)
        {
            double w = prevOmegaA.magnitude;
            if (w > 1e-3 && dt > 0.0)
            {
                double theta = w * dt;
                DVector3 ax = prevOmegaA / w;
                DQuaternion predicted = DQuaternion.AngleAxis(theta, ax) * prev;
                double dot = predicted.x * cur.x + predicted.y * cur.y
                             + predicted.z * cur.z + predicted.w * cur.w;
                if (Math.Abs(dot) > 0.9999)
                {
                    axis = ax;
                    angle = theta;
                    return;
                }
            }
            RotationDelta(prev, cur, out axis, out angle);
        }

        private static void RotationDelta(DQuaternion from, DQuaternion to,
            out DVector3 axis, out double angle)
        {
            DQuaternion q = to * DQuaternion.Inverse(from);
            double n = Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (n <= 1e-9) { axis = new DVector3(0, 0, 1); angle = 0; return; }
            q = new DQuaternion(q.x / n, q.y / n, q.z / n, q.w / n);
            if (q.w < 0) q = new DQuaternion(-q.x, -q.y, -q.z, -q.w);
            double w = q.w > 1 ? 1 : q.w;
            angle = 2 * Math.Acos(w);
            double s = Math.Sqrt(Math.Max(0, 1 - w * w));
            axis = s < 1e-9 ? new DVector3(0, 0, 1) : new DVector3(q.x / s, q.y / s, q.z / s);
            if (angle < 1e-9) angle = 0;
        }

        // ── 结算 / 清理 ─────────────────────────────────────────────────────

        private static void Finish(SpaceGameComp spaceGame)
        {
            var sb = new StringBuilder();
            sb.Append("[物理动刀验收] ═══ C/A/B 一键验收 ═══");
            sb.Append("\n[物理动刀验收] C 倾斜粗筛：").Append(cPass ? "PASS" : "FAIL").Append(" —— ").Append(cDetail);
            sb.Append("\n[物理动刀验收] B 缓存失效：").Append(bPass ? "PASS" : "FAIL").Append(" —— ").Append(bDetail);
            sb.Append("\n[物理动刀验收] A 旋转 CCD：").Append(aPass ? "PASS" : "FAIL").Append(" —— ").Append(aDetail);
            int pass = (cPass ? 1 : 0) + (bPass ? 1 : 0) + (aPass ? 1 : 0);
            sb.Append("\n[物理动刀验收] ═══ 总判定：").Append(pass == 3 ? "PASS" : "**FAIL**")
              .Append("（").Append(pass).Append("/3）═══");
            Log.Message(sb.ToString());
            Messages.Message($"物理动刀验收：{pass}/3（C {(cPass ? "PASS" : "FAIL")} / B {(bPass ? "PASS" : "FAIL")} / A {(aPass ? "PASS" : "FAIL")}）",
                pass == 3 ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.NegativeEvent, false);

            LastFinished = true;
            LastC = cPass;
            LastB = bPass;
            LastA = aPass;
            LastDetail = sb.ToString();

            CleanupPrevious(spaceGame);
            CombatManager.CaptureCollisionRecords = savedCaptureRecords;
            CombatManager.DebugDetailedCollision = savedDetailedCollision;
            pending = false;
            stage = 0;
        }

        private static void CleanupPrevious(SpaceGameComp spaceGame)
        {
            if (spaceGame == null) { spawned.Clear(); return; }
            for (int i = 0; i < spawned.Count; i++)
            {
                var g = spaceGame.GetGroupById(spawned[i]);
                if (g != null) spaceGame.DestroyGroup(spawned[i], "物理动刀验收清场");
            }
            spawned.Clear();
            rodGroup = targetGroup = cacheAGroup = cacheBGroup = -1;
        }

        // ── 造船 ────────────────────────────────────────────────────────────

        private static SpaceEntityGroup CreateShip(SpaceGameComp sg, int factionId, DVector3 pos,
            DVector3 vel, List<SpacePart> parts)
        {
            int groupId = sg.AllocGroupId();
            int entityId = sg.AllocEntityId();
            var group = new SpaceEntityGroup(groupId, factionId)
            {
                IsMovable = true,
                IsCollidable = true,
                CelestialBodyId = 0,
                exemptPlanetCollision = true
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)pos,
                velocitySystem = (SystemVec3)vel,
                rotation = DQuaternion.identity
            };
            sg.RegisterGroup(group);

            var entity = new SpaceEntity(entityId, factionId)
            {
                HasMap = false,
                IsCollidable = true,
                IsMovable = true,
                IsAffectedByGravity = false,
                CanInteract = false
            };
            entity.GroupId = groupId;
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetRotation(DQuaternion.identity);
            entity.SetParts(parts);
            sg.RegisterEntity(entity);
            group.AddEntity(entityId);
            return group;
        }

        private static SpaceEntity FirstEntity(SpaceGameComp sg, SpaceEntityGroup g)
        {
            foreach (int eid in g.GetEntityIds())
            {
                var e = sg.GetEntityById(eid);
                if (e != null) return e;
            }
            return null;
        }

        private static List<SpacePart> BuildRodParts()
        {
            var p = new List<SpacePart>();
            Add(p, DVector3.zero, new DVector3(20, 400, 20), 1000f);
            return p;
        }

        private static List<SpacePart> BuildTargetParts()
        {
            var p = new List<SpacePart>();
            Add(p, DVector3.zero, new DVector3(2, 2, 2), 1000f);
            return p;
        }

        private static List<SpacePart> BuildCacheParts()
        {
            var p = new List<SpacePart>();
            Add(p, DVector3.zero, new DVector3(2, 2, 2), 1000f);
            Add(p, new DVector3(2, 0, 0), new DVector3(2, 2, 2), 1000f);
            return p;
        }

        private static void Add(List<SpacePart> parts, DVector3 pos, DVector3 size, float mass)
        {
            var part = new SpacePart
            {
                partId = parts.Count + 1,
                defName = "PF_ShipPart_Cube",
                positionShip = pos,
                boundsSizeShip = size,
                hp = 10000f,
                isIndestructible = true
            };
            part.AddComponent(new HullMassComponent { mass = mass });
            parts.Add(part);
        }
    }
}
