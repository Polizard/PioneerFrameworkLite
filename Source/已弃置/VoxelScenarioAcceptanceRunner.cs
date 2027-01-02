using System;
using System.Collections.Generic;
using PioneerFramework.Combat;
using PioneerFramework.Debug;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 体素碰撞**场景验收**（2026-11-28，授权件 `后端变更授权-20261128-体素宿主接线` / `体素完整接管`）：
    /// 一键铺一对真船（低速对撞 4 m/s）→ 开/关体素开关 → 等宿主 → 等首次接触 → **观测若干物理步** →
    /// 判定 → 关开关收工。两个入口：`Run(true)` = 盒路径，`Run(false)` = 旧 SAT 回退演练（G3）。
    ///
    /// 判据（开）：宿主挂上、生产接管 pairs&gt;0、投影重取&gt;0（G8）、首接触集 1..8、深度 (0,6)、
    /// 观测步接触数 ≤8、法向翻转 0、两船仍在。
    /// 判据（关）：旧 SAT 有接触、最小间距 &lt;12 m、接触后分离、两船仍在。
    /// 收工只关开关/探针，**不在物理步里销毁群组**（两船留在原地，用场景清场按钮删）。
    /// </summary>
    public static class VoxelScenarioAcceptanceRunner
    {
        private const int HostTimeoutTicks = 1800;
        private const int CollisionTimeoutTicks = 3000;
        private const int ObserveHardTicks = 60;    // 首次接触后最多再观测 1 s（1×）

        private static int stage;                    // 0 空闲 / 1 等宿主 / 2 等碰撞 / 3 观测 / 4 收工
        private static bool voxelMode;
        private static bool autoSecond, pendingSecond;
        private static int aId = -1, bId = -1, startedTick, observeStartTick;
        private static int lastSerial, observed, firstCount, obsSteps;
        private static double minSep = double.MaxValue, finalSep, firstDepth;
        private static DVector3 firstNormal;
        private static DVector3 vAFirst, vBFirst;   // 首次接触步的**碰撞后**组速度（系统系）
        private static double sepFirst;             // 首次接触步的间距
        private static readonly List<int> obsCounts = new(8);
        private static readonly List<double> obsNormalDots = new(8);

        // ── A 的一键 A/B（2026-11-28 宽相收口 §2-A）：同一对真船跑**四趟** ──
        // 为什么不是两趟：铺场起跑与复位起跑的**天体系帧相位不同**（实测第1趟首接触 A=(2.1e10,0,-4.96e6)、
        // v=(-8.61,0,-34906.58)，第2趟 A=(1e9,0,0)、v=(-194.96,0,0)）⇒ 两趟的起点不是同一状态，
        // "深度逐位一致"在两趟设计下永远不成立（实测差 4e-5 m），那是场景噪声不是 A 的差。
        // 四趟设计用**同模式对照**把这个噪声量出来，再拿它当判据基准（不软化、也不拍容差）：
        //   第1趟：丢弃（让场景进入"复位起跑"域）
        //   第2、3趟：旧窄相照跑 ×2 = 同模式对照 ⇒ 测"复位起跑"的可复现噪声
        //   第4趟：旧窄相跳过 = A ⇒ 与第3趟比
        // 判据：对照必须逐位 0（否则 A/B 不可归因，如实打未验证）；对照为 0 时 A 也必须逐位 0。
        private const int AbPassCount = 4;
        private static bool skipAb;
        private static int passIndex;
        // 工具不得把 A 的默认值改掉：进来先存、收工还原（2026-11-28 A 默认已改 true）。
        private static bool prevSkipNarrow, prevShadow;
        private static WidePhaseAbScene.Snapshot abScene;

        private struct AbPass
        {
            public int firstCount, flips, maxObs, skipPairs, skipEmpty;
            public int shadowRuns, oldTrueBoxFalse, oldFalseBoxTrue, normalOver5, contactMismatch;
            public double firstDepth, maxAngleDeg, minSep, finalSep;
            public DVector3 firstNormal, relFinal;
            public DVector3 posA, posB, velA, velB;
        }

        private static readonly AbPass[] abPasses = new AbPass[AbPassCount];

        public static bool Running => stage >= 1 && stage <= 3;

        /// <summary>一键连跑：先开（盒路径），跑完自动清船并接着跑关（G3 回退）。</summary>
        public static void RunAll()
        {
            if (Running)
            {
                Messages.Message("体素场景正在跑，等它结束。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            // 2026-11-28 P1：旧 SAT 回退已废弃，连跑的第二跑取消；只跑体素。
            autoSecond = false;
            Run(true);
        }

        /// <summary>UI 安全时机的续跑（每个 game tick 在物理步之前调用）：清掉上一对船，再开第二跑。</summary>
        public static void TickUi()
        {
            if (!pendingSecond) return;
            pendingSecond = false;
            autoSecond = false;

            var sg = SpaceGameComp.GetCached();
            if (sg != null)
            {
                if (aId >= 0) sg.DestroyGroup(aId, "体素场景重开");
                if (bId >= 0) sg.DestroyGroup(bId, "体素场景重开");
            }
            Log.Message("[体素验收] 连跑：上一对已清，开始第二跑（关=回退）。");
            Run(false);
        }

        /// <summary>菜单入口：`voxel=true` 开盒路径，`false` 走旧 SAT（G3 回退演练）。</summary>
        public static void Run(bool voxel)
        {
            if (Running)
            {
                Messages.Message("体素场景正在跑，等它结束再点（或直接用「开+关 连跑」）。",
                    MessageTypeDefOf.RejectInput, false);
                Log.Warning("[体素验收] 场景已在跑，本次点击被忽略。");
                return;
            }

            prevSkipNarrow = CombatManager.VoxelSkipLegacyNarrow;
            prevShadow = CombatManager.VoxelSkipLegacyShadow;
            if (!voxel)
            {
                Log.Warning("[体素验收] 旧 SAT 回退已废弃（2026-11-28 P1）；请用「体素碰撞 场景验收（单跑）」。");
                Messages.Message("旧 SAT 回退已废弃，只能用体素路径验收。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            voxelMode = voxel;
            string mode = voxel ? "开" : "关";
            PflTestKit.Begin(skipAb
                    ? "体素跳过窄相 A/B（丢弃1+同模式对照2+跳过1 · 四趟）"
                    : (voxel ? "体素场景（真船对撞 · 开）" : "体素场景（真船对撞 · 关=回退）"),
                "体素");
            CombatManager.VoxelProbeEnabled = true;
            CombatManager.ResetVoxelProbe();
            CombatManager.VoxelCollisionEnabled = voxel;
            // A 的一键 A/B：四趟全开体素；只有最后一趟跳过旧窄相（前三趟都是"照跑"，其中第2/3趟是同类对照）。
            CombatManager.VoxelSkipLegacyShadow = skipAb;
            // 非 A/B 场景验收走"当前生产默认值"（A 默认已 true）；A/B 才按趟控（前三趟关、最后一趟开）。
            CombatManager.VoxelSkipLegacyNarrow = skipAb ? passIndex == AbPassCount - 1 : prevSkipNarrow;

            DebugShipSpawner.SpawnLowSpeedCollisionDemo(out aId, out bId);
            if (aId < 0 || bId < 0)
            {
                CombatManager.VoxelProbeEnabled = false;
                CombatManager.VoxelCollisionEnabled = false;
                CombatManager.VoxelSkipLegacyNarrow = prevSkipNarrow;
                CombatManager.VoxelSkipLegacyShadow = prevShadow;
                skipAb = false;
                passIndex = 0;
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "场景铺设",
                    "SpawnLowSpeedCollisionDemo 未返回组 id（没进地图/没开时间档？）");
                PflTestKit.End();
                stage = 4;
                return;
            }

            if (skipAb)
            {
                var sg0 = SpaceGameComp.GetCached();
                abScene = WidePhaseAbScene.Capture(sg0?.GetGroupById(aId), sg0?.GetGroupById(bId));
                if (!abScene.valid)
                {
                    Log.Error("[体素跳过窄相 A/B] 对撞船是圆轨/无效快照，做不了趟间复位。");
                    CombatManager.VoxelProbeEnabled = false;
                    CombatManager.VoxelCollisionEnabled = false;
                    CombatManager.VoxelSkipLegacyNarrow = prevSkipNarrow;
                    CombatManager.VoxelSkipLegacyShadow = prevShadow;
                    skipAb = false;
                    passIndex = 0;
                    PflTestKit.Check(PflTestKit.Kind.Invariant, false, "场景快照", "圆轨船无法复位");
                    PflTestKit.End();
                    stage = 4;
                    return;
                }
            }

            startedTick = Find.TickManager.TicksGame;
            stage = 1;
            observed = 0;
            firstCount = 0;
            firstDepth = 0;
            minSep = double.MaxValue;
            finalSep = 0;
            obsCounts.Clear();
            obsNormalDots.Clear();
            Log.Message($"[体素验收] 场景（{mode}）{(skipAb ? $"｜A/B 第 {passIndex + 1}/{AbPassCount} 趟（旧窄相={(passIndex == AbPassCount - 1 ? "跳过" : "照跑")}）" : "")}" +
                        $"：低速对撞 A=G{aId} B=G{bId}｜体素开关={mode}｜等宿主…（1×，约 9 s 后撞）");
        }

        /// <summary>菜单入口（A 的一键 A/B）：四趟 = 丢弃1 + 同模式对照2 + 跳过1，趟间复位。
        /// 对照用来量"复位起跑"的噪声，A 与对照的差必须 ≤ 该噪声（对照为 0 时要求逐位 0）。</summary>
        public static void RunSkipAb()
        {
            if (Running)
            {
                Messages.Message("体素场景正在跑，等它结束。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            Log.Warning("[体素验收] 旧窄相影子已废弃（2026-11-28 P1）；P5 重写为体素单路径验收。");
            return;
            autoSecond = false;
            pendingSecond = false;
            skipAb = true;
            passIndex = 0;
            System.Array.Clear(abPasses, 0, abPasses.Length);
            Run(true);
        }

        /// <summary>每物理步调用一次（`SpaceGameComp.Time.cs` 的消费者块里）。空闲时第一行返回。</summary>
        public static void Tick()
        {
            if (stage < 1 || stage > 3) return;
            var sg = SpaceGameComp.GetCached();
            if (sg == null) { Finish("没有 SpaceGameComp"); return; }

            int now = Find.TickManager.TicksGame;
            double sep = Separation(sg);
            if (sep >= 0.0)
            {
                if (sep < minSep) minSep = sep;
                finalSep = sep;
            }

            if (stage == 1)
            {
                if (!voxelMode) { stage = 2; return; }
                var ha = VoxelPartRegistry.Get(aId);
                var hb = VoxelPartRegistry.Get(bId);
                if (ha?.Grid != null && hb?.Grid != null)
                {
                    Log.Message($"[体素验收] 场景（开）：宿主已挂（{now - startedTick} tick）｜" +
                                $"A 网格 {ha.Grid.Nx}×{ha.Grid.Ny}×{ha.Grid.Nz} 偏移=({ha.LocalOffset.x:F1},{ha.LocalOffset.y:F1},{ha.LocalOffset.z:F1})｜" +
                                $"B 网格 {hb.Grid.Nx}×{hb.Grid.Ny}×{hb.Grid.Nz}｜{VoxelHostBinding.DebugLine()}");
                    stage = 2;
                    return;
                }
                if (now - startedTick > HostTimeoutTicks) Finish("等宿主超时（开关开了但 VoxelHostBinding 没挂上）");
                return;
            }

            if (stage == 2)
            {
                bool hit = voxelMode ? CombatManager.VoxelProbePairs > 0 : CombatManager.LegacyProbeSteps > 0;
                if (hit) { BeginObserve(); return; }
                if (now - startedTick > CollisionTimeoutTicks) Finish("等碰撞超时（3 km tick 内未发生接触）");
                return;
            }

            // stage 3：观测（盒模式按生产步号采样；关模式只看间距时序）
            obsSteps++;
            if (voxelMode && CombatManager.VoxelProbeStepSerial != lastSerial) SampleObserve();
            if (obsSteps >= 8 || now - observeStartTick > ObserveHardTicks) { Finish(null); return; }
        }

        private static void BeginObserve()
        {
            var list = voxelMode ? CombatManager.VoxelProbeContacts : CombatManager.LegacyProbeContacts;
            firstCount = list.Count;

            var c = default(CollisionContactPoint);
            for (int i = 0; i < list.Count; i++)
                if (i == 0 || list[i].Penetration > c.Penetration) c = list[i];
            firstDepth = c.Penetration;
            firstNormal = c.Normal;

            lastSerial = CombatManager.VoxelProbeStepSerial;
            observeStartTick = Find.TickManager.TicksGame;
            obsCounts.Clear();
            obsNormalDots.Clear();
            // 首次接触本身就是第 1 个观测样本（否则"一帧就分开"会被误判成 0 样本）
            obsCounts.Add(firstCount);
            obsNormalDots.Add(1.0);
            observed = 1;
            obsSteps = 0;
            stage = 3;

            // 碰撞后速度（诊断：区分"求解器给了速度" vs "投影推了位置"）
            var sg0 = SpaceGameComp.GetCached();
            var ga0 = sg0?.GetGroupById(aId);
            var gb0 = sg0?.GetGroupById(bId);
            if (ga0 != null && gb0 != null)
            {
                vAFirst = ga0.CurrentOrbit.velocitySystem.v;
                vBFirst = gb0.CurrentOrbit.velocitySystem.v;
                sepFirst = (PosOf(gb0) - PosOf(ga0)).magnitude;
            }

            string mode = voxelMode ? "开" : "关";
            Log.Message($"[体素验收] 场景（{mode}）：首次接触 集={firstCount}" +
                        $" 法向=({c.Normal.x:F2},{c.Normal.y:F2},{c.Normal.z:F2}) 深度={c.Penetration:F3}" +
                        $"｜首帧 va=({vAFirst.x:F2},{vAFirst.y:F2},{vAFirst.z:F2}) vb=({vBFirst.x:F2},{vBFirst.y:F2},{vBFirst.z:F2})" +
                        $" 相对=({vBFirst.x - vAFirst.x:F2},{vBFirst.y - vAFirst.y:F2},{vBFirst.z - vAFirst.z:F2}) 间距={sepFirst:F1}" +
                        $"｜开始观测 {ObserveHardTicks} tick");
        }

        private static void SampleObserve()
        {
            lastSerial = CombatManager.VoxelProbeStepSerial;
            var list = CombatManager.VoxelProbeLastContacts;
            obsCounts.Add(list.Count);

            double dot = 1.0;
            if (list.Count > 0)
            {
                double best = double.MinValue;
                var n = default(DVector3);
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Penetration > best) { best = list[i].Penetration; n = list[i].Normal; }
                dot = DVector3.Dot(n, firstNormal);
            }
            obsNormalDots.Add(dot);
            observed++;
        }

        private static void Finish(string? failWhy)
        {
            stage = 4;
            var sg = SpaceGameComp.GetCached();
            bool alive = sg?.GetGroupById(aId) != null && sg?.GetGroupById(bId) != null;

            int maxObs = 0, flips = 0;
            for (int i = 0; i < obsCounts.Count; i++)
            {
                if (obsCounts[i] > maxObs) maxObs = obsCounts[i];
                if (obsNormalDots[i] < 0.9) flips++;
            }

            var gaF = sg?.GetGroupById(aId);
            var gbF = sg?.GetGroupById(bId);
            DVector3 vAFinal = gaF != null ? gaF.CurrentOrbit.velocitySystem.v : default;
            DVector3 vBFinal = gbF != null ? gbF.CurrentOrbit.velocitySystem.v : default;
            DVector3 relFirst = vBFirst - vAFirst;
            DVector3 relFinal = vBFinal - vAFinal;
            DVector3 sepVec = (gaF != null && gbF != null) ? PosOf(gbF) - PosOf(gaF) : default;
            DVector3 posA = gaF != null ? PosOf(gaF) : default;
            DVector3 posB = gbF != null ? PosOf(gbF) : default;

            string mode = voxelMode ? "开" : "关";
            if (skipAb)
                mode += $"·A/B 第{passIndex + 1}/{AbPassCount}趟（旧窄相{(passIndex == AbPassCount - 1 ? "跳过" : "照跑")}）";
            string counts = obsCounts.Count > 0 ? string.Join("/", obsCounts) : "-";
            Log.Message($"[体素验收] 场景结果（{mode}）：首接触集={firstCount} 深度={firstDepth:F6}" +
                        $"｜法向=({firstNormal.x:F3},{firstNormal.y:F3},{firstNormal.z:F3})" +
                        $"｜观测物理步={obsSteps} 接触步={observed} 接触数=[{counts}] 法向翻转={flips}" +
                        $"｜首帧相对=({relFirst.x:F2},{relFirst.y:F2},{relFirst.z:F2})" +
                        $" 末相对=({relFinal.x:F2},{relFinal.y:F2},{relFinal.z:F2}) m/s" +
                        $"｜最小间距={minSep:F1} 末间距={finalSep:F1}" +
                        $" 末分离向量=({sepVec.x:F1},{sepVec.y:F1},{sepVec.z:F1})" +
                        $"｜末位置 A=({posA.x:F1},{posA.y:F1},{posA.z:F1}) B=({posB.x:F1},{posB.y:F1},{posB.z:F1})" +
                        $"｜开关={mode}｜{VoxelHostBinding.DebugLine()}");

            // A/B 的前三趟只做"铺场/对照"用，不重复记标准判据（否则同一套判据记四遍）；标准判据记在最后一趟。
            bool recordChecks = !skipAb || passIndex == AbPassCount - 1;
            if (recordChecks)
            {
                PflTestKit.Check(PflTestKit.Kind.Invariant, failWhy == null, "场景跑完", failWhy ?? "ok");
                PflTestKit.Check(PflTestKit.Kind.Value, firstCount >= 1 && firstCount <= 8, "首接触集 1..8", $"{firstCount}");
                PflTestKit.Check(PflTestKit.Kind.Value, firstDepth > 0.0 && firstDepth < 6.0,
                    "最深深度在域内", $"{firstDepth:F3} m");
                PflTestKit.Check(PflTestKit.Kind.Invariant, alive, "两船仍在（未爆炸）", alive ? "在" : "没了");
                // 判据看**末态**：首帧采样发生在 pendingImpulse 落盘之前，相对速度仍是撞击前的（2026-11-28 实测 -4）。
                PflTestKit.Check(PflTestKit.Kind.Value, relFinal.x > 0.3,
                    "碰撞后分离（末相对 x > 0.3 m/s）", $"{relFinal.x:F2} m/s");

                if (voxelMode)
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, CombatManager.VoxelProbePairs > 0,
                        "生产分派接管", $"{CombatManager.VoxelProbePairs} 次");
                    PflTestKit.Check(PflTestKit.Kind.Value, CombatManager.VoxelProjectionResolves > 0,
                        "投影也走盒流形（G8）", $"{CombatManager.VoxelProjectionResolves} 次");
                    PflTestKit.Check(PflTestKit.Kind.Value, observed >= 1, "观测到接触步", $"{observed}");
                    PflTestKit.Check(PflTestKit.Kind.Value, flips == 0, "法向无翻转", $"{flips} 次");
                    PflTestKit.Check(PflTestKit.Kind.Value, maxObs <= 8, "各步接触数 ≤ 8", $"最大 {maxObs}");
                }
                else
                {
                    PflTestKit.Check(PflTestKit.Kind.Value, CombatManager.LegacyProbeSteps > 0,
                        "旧 SAT 有接触", $"{CombatManager.LegacyProbeSteps} 步");
                    PflTestKit.Check(PflTestKit.Kind.Value, minSep < 12.0, "确实接触（最小间距 < 12 m）", $"{minSep:F1} m");
                    PflTestKit.Check(PflTestKit.Kind.Value, finalSep > minSep + 0.5, "接触后分离",
                        $"{minSep:F1} → {finalSep:F1}");
                }
            }

            if (skipAb)
            {
                if (failWhy != null)
                {
                    // 本趟就没跑成（超时/没有 SpaceGameComp）⇒ 不许把半截读数拿去比。
                    Log.Error("[体素跳过窄相 A/B] 本趟未跑完（" + failWhy + "），不继续后续趟。");
                    PflTestKit.Check(PflTestKit.Kind.Invariant, false, "A/B 趟跑完", failWhy);
                    EndRun();
                    return;
                }

                abPasses[passIndex] = new AbPass
                {
                    firstCount = firstCount,
                    firstDepth = firstDepth,
                    firstNormal = firstNormal,
                    relFinal = relFinal,
                    flips = flips,
                    maxObs = maxObs,
                    minSep = minSep,
                    finalSep = finalSep,
                    skipPairs = CombatManager.VoxelSkipNarrowPairs,
                    skipEmpty = CombatManager.VoxelSkipNarrowEmpty,
                    shadowRuns = CombatManager.VoxelShadowRuns,
                    oldTrueBoxFalse = CombatManager.VoxelShadowOldTrueBoxFalse,
                    oldFalseBoxTrue = CombatManager.VoxelShadowOldFalseBoxTrue,
                    normalOver5 = CombatManager.VoxelShadowNormalOver5,
                    maxAngleDeg = CombatManager.VoxelShadowMaxAngleDeg,
                    contactMismatch = CombatManager.VoxelShadowContactMismatches,
                    posA = posA,
                    posB = posB,
                    velA = vAFinal,
                    velB = vBFinal,
                };

                if (passIndex < AbPassCount - 1)
                {
                    if (!AdvancePass()) { EndRun(); return; }
                    return;
                }

                CompareAb();
                EndRun();
                return;
            }

            EndRun();
        }

        /// <summary>复位到同一初始位姿并开下一趟（宿主已在 ⇒ 直接进"等碰撞"）。</summary>
        private static bool AdvancePass()
        {
            if (!WidePhaseAbScene.Restore(abScene, out string why))
            {
                Log.Error("[体素跳过窄相 A/B] 趟间复位失败：" + why);
                PflTestKit.Check(PflTestKit.Kind.Invariant, false, "趟间复位", why);
                return false;
            }
            passIndex++;
            // 只有最后一趟开 A；其余都是"旧窄相照跑"（第 2/3 趟构成同模式对照）。
            CombatManager.VoxelSkipLegacyNarrow = passIndex == AbPassCount - 1;
            CombatManager.ResetVoxelProbe();
            observed = 0;
            firstCount = 0;
            firstDepth = 0;
            firstNormal = default;
            minSep = double.MaxValue;
            finalSep = 0;
            obsCounts.Clear();
            obsNormalDots.Clear();
            lastSerial = 0;
            startedTick = Find.TickManager.TicksGame;
            stage = 2;
            Log.Message($"[体素跳过窄相 A/B] 已复位位姿/速度/姿态；第 {passIndex + 1}/{AbPassCount} 趟起跑" +
                        $"（旧窄相={(passIndex == AbPassCount - 1 ? "跳过" : "照跑")}）…");
            return true;
        }

        private static double AngleDeg(DVector3 a, DVector3 b)
        {
            var n0 = a.normalized;
            var n1 = b.normalized;
            if (n0.sqrMagnitude <= 0.5 || n1.sqrMagnitude <= 0.5) return 180.0;
            double dot = Math.Clamp(DVector3.Dot(n0, n1), -1.0, 1.0);
            return Math.Acos(dot) * (180.0 / Math.PI);
        }

        /// <summary>
        /// A 的一键 A/B 判定（四趟）：先用第 2/3 趟（都是"旧窄相照跑"）量同模式噪声，
        /// 再用第 4 趟（跳过）与第 3 趟比。**对照不为 0 ⇒ 场景不可复现、A/B 无法归因 ⇒ 不通过（不是软化）。**
        /// </summary>
        private static void CompareAb()
        {
            AbPass p0 = abPasses[0];   // 丢弃（只报读数）
            AbPass c1 = abPasses[1];   // 对照 A
            AbPass c2 = abPasses[2];   // 对照 B
            AbPass t = abPasses[3];    // A 开

            double noiseDepth = Math.Abs(c2.firstDepth - c1.firstDepth);
            int noiseCount = Math.Abs(c2.firstCount - c1.firstCount);
            double noiseRel = (c2.relFinal - c1.relFinal).magnitude;
            double noiseAngle = AngleDeg(c1.firstNormal, c2.firstNormal);

            double testDepth = Math.Abs(t.firstDepth - c2.firstDepth);
            int testCount = Math.Abs(t.firstCount - c2.firstCount);
            double testRel = (t.relFinal - c2.relFinal).magnitude;
            double testAngle = AngleDeg(c2.firstNormal, t.firstNormal);
            double relMag = Math.Max(c2.relFinal.magnitude, 1e-9);

            Log.Message($"[体素跳过窄相 A/B] 四趟：丢弃(第1趟) 集={p0.firstCount} 深={p0.firstDepth:F6} 末相对={p0.relFinal.x:F3}；" +
                        $"对照A(第2趟) 集={c1.firstCount} 深={c1.firstDepth:F6} 末相对={c1.relFinal.x:F3}；" +
                        $"对照B(第3趟) 集={c2.firstCount} 深={c2.firstDepth:F6} 末相对={c2.relFinal.x:F3}；" +
                        $"A开(第4趟) 集={t.firstCount} 深={t.firstDepth:F6} 末相对={t.relFinal.x:F3}");
            Log.Message($"[体素跳过窄相 A/B] 同模式噪声（第2↔3趟）：集Δ={noiseCount} 深Δ={noiseDepth:E2} 法向Δ={noiseAngle:F3}° 末相对Δ={noiseRel:E2}" +
                        $"｜A vs 对照（第4↔3趟）：集Δ={testCount} 深Δ={testDepth:E2} 法向={testAngle:F3}° 末相对Δ={testRel:E2}（|v|={relMag:F3}）");
            Log.Message($"[体素跳过窄相 A/B] 影子（第4趟）：跑={t.shadowRuns} 次｜usedPartPair 不符={t.oldTrueBoxFalse}+{t.oldFalseBoxTrue}" +
                        $"｜法向>5°={t.normalOver5}（最大 {t.maxAngleDeg:F2}°）｜盒接触集重算不一致={t.contactMismatch}" +
                        $"｜跳过对数={t.skipPairs}（盒零接触跳过 {t.skipEmpty}）");

            // **判据口径（2026-11-28 用户裁定）**：硬判据 = 同帧影子（同一帧、同一位姿，逐位精确）；
            // 跨趟差异（对照/跳过之间）只作**读数**——两趟起点不是同一状态（铺场起跑 vs 复位起跑的天体系帧相位不同，
            // 实测第1趟首接触位置/速度与第2趟差一个量级、深度差 4e-5 m），把它当判据会误杀 A。
            Log.Message("[体素跳过窄相 A/B] 判据口径：**硬判据 = 同帧影子**（usedPartPair/法向≤5°/盒接触集逐项）；" +
                        "跨趟差异只作读数（帧相位不同，不作判据）。");

            PflTestKit.Check(PflTestKit.Kind.Coverage, true, "四趟跑完（读数见日志）", $"对照噪声 深Δ={noiseDepth:E2} / A-vs-对照 深Δ={testDepth:E2}");
            // 跨趟读数也给一条 Coverage 记录（不通过也不判错，只看"跑到了、差异多大"）。
            PflTestKit.Check(PflTestKit.Kind.Coverage,
                noiseCount == 0 && noiseDepth == 0.0 && noiseRel == 0.0 && noiseAngle == 0.0,
                "跨趟对照噪声（读数，不作判据）",
                $"集Δ={noiseCount} 深Δ={noiseDepth:E2} 法向Δ={noiseAngle:F3}° 末相对Δ={noiseRel:E2}");
            PflTestKit.Check(PflTestKit.Kind.Coverage,
                testCount == 0 && testDepth == 0.0 && testAngle <= 5.0 && testRel <= 0.01 * relMag,
                "A vs 对照跨趟差异（读数，不作判据）",
                $"集Δ={testCount} 深Δ={testDepth:E2} 法向={testAngle:F3}° 末相对Δ={testRel:E2} / |v|={relMag:F3}");

            // 硬判据①：A 真生效（跳过 + 影子真跑过）。
            PflTestKit.Check(PflTestKit.Kind.Value, t.skipPairs > 0, "A 最后一趟真的跳过旧窄相", $"{t.skipPairs} 对");
            PflTestKit.Check(PflTestKit.Kind.Value, t.shadowRuns > 0, "A1 影子跑过", $"{t.shadowRuns} 次");
            // 硬判据②：同帧影子零不一致（A 的等价性证据）。
            PflTestKit.Check(PflTestKit.Kind.Invariant,
                t.contactMismatch == 0 && t.oldTrueBoxFalse == 0 && t.oldFalseBoxTrue == 0 && t.normalOver5 == 0,
                "A1/A2/A3 影子零不一致",
                $"接触集 {t.contactMismatch}｜bool 不符 {t.oldTrueBoxFalse}+{t.oldFalseBoxTrue}｜法向>5° {t.normalOver5}");
        }

        private static void EndRun()
        {
            // 收工：关探针（体素路径常开；旧 SAT 已废弃）。物理步内**不销毁群组**（两船留在原地，用清场按钮删）。
            CombatManager.VoxelProbeEnabled = false;
            CombatManager.VoxelSkipLegacyNarrow = prevSkipNarrow;
            CombatManager.VoxelSkipLegacyShadow = prevShadow;
            Log.Message("[体素验收] 场景：探针已关（体素路径常开；旧 SAT 已废弃）；两艘对撞船留在原地（用场景清场按钮删）。");
            PflTestKit.End();

            bool wasAb = skipAb;
            skipAb = false;
            passIndex = 0;

            if (autoSecond && voxelMode && !wasAb)
            {
                pendingSecond = true;
                Log.Message("[体素验收] 连跑：第一跑（开）完成，下一 tick 清船并开第二跑（关=回退）。");
            }
        }

        private static DVector3 PosOf(SpaceEntityGroup g)
            => g.IsCircularOrbit
                ? g.GetCircularPositionAtTick(TimeScaleManager.GetPhysicsTickSafe())
                : g.CurrentOrbit.positionSystem.v;

        private static double Separation(SpaceGameComp sg)
        {
            var a = sg.GetGroupById(aId);
            var b = sg.GetGroupById(bId);
            if (a == null || b == null) return -1.0;
            return (PosOf(b) - PosOf(a)).magnitude;
        }
    }
}
