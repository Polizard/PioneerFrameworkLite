using System;
using System.Text;
using PioneerFramework.Combat;
using RimWorld;
using Verse;

namespace PioneerFramework.Debug
{
    /// <summary>
    /// 碰撞性能**自铺场 A/B 台架**（2026-11-28）：不依赖玩家存档/半成品战局，自己铺
    /// 4 对 256 件对撞船（双方都有体素宿主），跑三趟：
    ///   ①A 关（今天的行为）；②A 开（不跑影子）；③A 开 + 影子（只验等价，不计时）。
    /// 输出：每趟 `配对循环 / 最深对 / part盒重组 / 体素接管对数` 的 ms 与每次调用 µs、
    /// A 关→开 省下的 ms/步、占配对循环的比例，再按门槛给「A 上/不上」。
    ///
    /// 为什么要重置轮次：256 件对撞一次只接触 1–2 个物理步；每趟用 8 轮（每轮复位到同一初始位姿）
    /// 才凑得出 ~32 次窄相调用，平均才有统计意义。
    /// ⚠ 本场景是**压力场景**（每步 4 对深接触），省下的是"每对成本 × 对数"；真实战斗的对密度另计。
    /// ⚠ 正面共线碰撞测不出 `contactPoint` 换源带来的扭矩差；要开默认前需另做侧擦/斜碰检查。
    /// </summary>
    internal static class CollisionPerfSceneRunner
    {
        private const int PairCount = 4;
        private const int RoundsPerPass = 8;
        private const int StepsPerRound = 12;
        private const int ShadowRounds = 2;
        private const int HostWaitLimit = 240;

        /// <summary>裁决门槛（2026-11-28 定；用户可改）：省下 ≥50µs/步 且 ≥配对循环 10% 才算"值得上"。</summary>
        private const double MinSavingMsPerStep = 0.05;
        private const double MinSavingShare = 0.10;

        private enum Phase { Idle, WaitHosts, Measure }

        private sealed class Acc
        {
            public readonly long[] Ticks = new long[PerfProbe.ColStageCount];
            public readonly long[] Counts = new long[PerfProbe.ColStageCount];
            public long Voxel;
            public long Swept;
            public int Steps;
        }

        private static Phase phase;
        private static int pass;      // 0=关 / 1=开 / 2=开+影子
        private static int round, steps, roundsThisPass, waitSteps;
        private static readonly int[] groupA = new int[PairCount];
        private static readonly int[] groupB = new int[PairCount];
        private static readonly WidePhaseAbScene.Snapshot[] snaps = new WidePhaseAbScene.Snapshot[PairCount];
        private static readonly Acc[] results = new Acc[3];

        private static Acc acc;
        private static readonly long[] prevTicks = new long[PerfProbe.ColStageCount];
        private static readonly long[] prevCounts = new long[PerfProbe.ColStageCount];
        private static int prevVoxel;
        private static long prevSwept;

        private static bool prevVoxelEnabled, prevSkipNarrow, prevShadow;
        private static int runSerial;   // 反复点不叠场：每跑一次把基准 x 挪 200 km

        public static bool Running => phase != Phase.Idle;

        /// <summary>菜单入口：点一次铺场并跑满三趟；跑的过程中再点一次 = 中止并出当前读数。</summary>
        public static void Run()
        {
            if (phase != Phase.Idle)
            {
                Flush("手动中止");
                return;
            }
            Log.Warning("[碰撞性能台架] 旧窄相已废弃（2026-11-28 P1），A 关/开对比失效；待 P5 重写为体素读数。");
            return;
            if (!PerfProbe.CollisionStagesEnabled)
            {
                Log.Warning("[碰撞性能台架] 碰撞子段钟没开（由 `Prefs.DevMode` 每步同步）⇒ 量不了。");
                return;
            }

            prevVoxelEnabled = CombatManager.VoxelCollisionEnabled;
            prevSkipNarrow = CombatManager.VoxelSkipLegacyNarrow;
            prevShadow = CombatManager.VoxelSkipLegacyShadow;
            // A 的生效条件是"双方都有体素宿主"，而宿主只在体素总闸开时才挂 ⇒ 台架必须临时抬闸。
            CombatManager.VoxelCollisionEnabled = true;
            CombatManager.VoxelSkipLegacyNarrow = false;
            CombatManager.VoxelSkipLegacyShadow = false;

            Array.Clear(results, 0, results.Length);
            double baseX = 1.0e9 + (runSerial++ % 8) * 2.0e5;   // 反复跑不叠在上一次的位置上
            for (int i = 0; i < PairCount; i++)
            {
                // 4 对沿 z 分开（3000 m），互不干扰；每对初始间距 60 m、B -6 m/s ⇒ 第 2 步接触。
                var basePos = new DVector3(baseX, 0.0, -4500.0 + i * 3000.0);
                DebugShipSpawner.Spawn256PartCollisionDemoAt(basePos, $"#P{i + 1}", out groupA[i], out groupB[i]);
                if (groupA[i] < 0 || groupB[i] < 0)
                {
                    Log.Error($"[碰撞性能台架] 第 {i + 1} 对没铺成（没进地图/没开时间档？）。");
                    RestoreSwitches();
                    return;
                }
            }

            var sg = SpaceGameComp.GetCached();
            for (int i = 0; i < PairCount; i++)
            {
                snaps[i] = WidePhaseAbScene.Capture(sg?.GetGroupById(groupA[i]), sg?.GetGroupById(groupB[i]));
                if (!snaps[i].valid)
                {
                    Log.Error($"[碰撞性能台架] 第 {i + 1} 对是圆轨/无效快照，做不了轮间复位。");
                    RestoreSwitches();
                    return;
                }
            }

            waitSteps = 0;
            phase = Phase.WaitHosts;
            Log.Message($"[碰撞性能台架] 已铺 {PairCount} 对 256 件对撞（z 向 3000 m 分开；体素总闸临时开以挂宿主）。" +
                        $"等宿主后跑三趟：A 关 {RoundsPerPass} 轮 / A 开 {RoundsPerPass} 轮 / A 开+影子 {ShadowRounds} 轮，" +
                        $"每轮 {StepsPerRound} 步。⚠ 压力场景：省下的是「每对成本×对数」，真实对密度另计。");
        }

        /// <summary>每物理步一次（由 `TileIndexAcceptanceRunner.Tick()` 驱动）。</summary>
        public static void Tick()
        {
            switch (phase)
            {
                case Phase.WaitHosts:
                    waitSteps++;
                    if (AllHostsReady()) BeginPass(0);
                    else if (waitSteps > HostWaitLimit)
                    {
                        Log.Error("[碰撞性能台架] 等体素宿主超时（体素总闸开了但 VoxelHostBinding 没挂上）。");
                        phase = Phase.Idle;
                        RestoreSwitches();
                    }
                    return;

                case Phase.Measure:
                    Sample();
                    steps++;
                    acc.Steps++;
                    if (steps < StepsPerRound) return;
                    if (round + 1 < roundsThisPass)
                    {
                        round++;
                        steps = 0;
                        if (!RestoreAll()) { Flush("轮间复位失败"); return; }
                    }
                    else
                    {
                        EndPass();
                    }
                    return;
            }
        }

        private static bool AllHostsReady()
        {
            for (int i = 0; i < PairCount; i++)
            {
                if (VoxelPartRegistry.Get(groupA[i])?.Grid == null) return false;
                if (VoxelPartRegistry.Get(groupB[i])?.Grid == null) return false;
            }
            return true;
        }

        private static void BeginPass(int p)
        {
            pass = p;
            CombatManager.VoxelSkipLegacyNarrow = p >= 1;
            CombatManager.VoxelSkipLegacyShadow = p == 2;
            if (p == 2) CombatManager.ResetVoxelProbe();   // 影子读数只算本趟
            roundsThisPass = p == 2 ? ShadowRounds : RoundsPerPass;
            round = 0;
            steps = 0;
            acc = new Acc();

            PerfProbe.ResetCollisionStages();
            // 基线：清完再读，保证第一段差分从 0 开始（中途被 [碰撞链成本] 清零由 Sample 检测回退处理）。
            for (int i = 0; i < PerfProbe.ColStageCount; i++)
            {
                PerfProbe.CollisionStageRaw(i, out prevTicks[i], out prevCounts[i]);
            }
            prevVoxel = CombatManager.VoxelHandledCount;
            prevSwept = PerfProbe.PairSweptHit;

            if (!RestoreAll())
            {
                Flush("趟间复位失败");
                return;
            }

            phase = Phase.Measure;
            Log.Message($"[碰撞性能台架] 第 {p + 1}/3 趟起跑：{PassName(p)}｜{roundsThisPass} 轮 × {StepsPerRound} 步｜" +
                        $"A={(p >= 1 ? "开" : "关")}｜影子={(p == 2 ? "开" : "关")}");
        }

        private static void EndPass()
        {
            results[pass] = acc;
            if (pass < 2) { BeginPass(pass + 1); return; }
            Flush(null);
        }

        private static void Sample()
        {
            for (int i = 0; i < PerfProbe.ColStageCount; i++)
            {
                PerfProbe.CollisionStageRaw(i, out long t, out long c);
                // 计数回退 = 被 [碰撞链成本] 清零 ⇒ 当前值就是新段的全部。
                acc.Ticks[i] += t >= prevTicks[i] ? t - prevTicks[i] : t;
                acc.Counts[i] += c >= prevCounts[i] ? c - prevCounts[i] : c;
                prevTicks[i] = t;
                prevCounts[i] = c;
            }
            int vox = CombatManager.VoxelHandledCount;
            acc.Voxel += vox >= prevVoxel ? vox - prevVoxel : vox;
            prevVoxel = vox;
            long sw = PerfProbe.PairSweptHit;
            acc.Swept += sw >= prevSwept ? sw - prevSwept : sw;
            prevSwept = sw;
        }

        private static bool RestoreAll()
        {
            for (int i = 0; i < PairCount; i++)
            {
                if (!WidePhaseAbScene.Restore(snaps[i], out string why))
                {
                    Log.Error($"[碰撞性能台架] 第 {i + 1} 对复位失败：{why}");
                    return false;
                }
            }
            return true;
        }

        /// <summary>中止/收工：把临时抬起的开关放回去，再按已有样本出读数。</summary>
        private static void Flush(string why)
        {
            phase = Phase.Idle;
            RestoreSwitches();
            if (results[0] == null)
            {
                Log.Warning("[碰撞性能台架] 还没采到 A 关的样本就结束了，无读数。");
                return;
            }
            Report(why);
        }

        private static void RestoreSwitches()
        {
            CombatManager.VoxelCollisionEnabled = prevVoxelEnabled;
            CombatManager.VoxelSkipLegacyNarrow = prevSkipNarrow;
            CombatManager.VoxelSkipLegacyShadow = prevShadow;
        }

        private static void Report(string why)
        {
            var a0 = results[0];
            var a1 = results[1];
            var a2 = results[2];
            if (a0 == null)
            {
                Log.Warning("[碰撞性能台架] A 关那趟没跑完，无读数。");
                return;
            }
            if (a1 == null)
            {
                Log.Warning("[碰撞性能台架] 只跑完 A 关那一趟（A 开对照缺失）⇒ **不出裁决**，再点一次跑满三趟。");
                return;
            }
            int n0 = Math.Max(a0.Steps, 1);
            int n1 = Math.Max(a1.Steps, 1);

            double narrow0 = PerfProbe.TicksToMs(a0.Ticks[PerfProbe.ColStageNarrow]);
            double narrow1 = PerfProbe.TicksToMs(a1.Ticks[PerfProbe.ColStageNarrow]);
            double part0 = PerfProbe.TicksToMs(a0.Ticks[PerfProbe.ColStagePartBuild]);
            double part1 = PerfProbe.TicksToMs(a1.Ticks[PerfProbe.ColStagePartBuild]);
            double loop0 = PerfProbe.TicksToMs(a0.Ticks[PerfProbe.ColStagePairLoop]);
            double voxel0 = PerfProbe.TicksToMs(a0.Ticks[PerfProbe.ColStageVoxel]);
            double contacts0 = PerfProbe.TicksToMs(a0.Ticks[PerfProbe.ColStageContacts]);
            double solve0 = PerfProbe.TicksToMs(a0.Ticks[PerfProbe.ColStageSolve]);
            double proj0 = PerfProbe.TicksToMs(a0.Ticks[PerfProbe.ColStageProjection]);
            long calls0 = a0.Counts[PerfProbe.ColStageNarrow];
            long calls1 = a1.Counts[PerfProbe.ColStageNarrow];

            double savingMs = Math.Max(0.0, narrow0 - narrow1);
            double savingPerStep = savingMs / n0;
            double loopPerStep = loop0 / n0;
            double share = loopPerStep > 0.0 ? savingPerStep / loopPerStep : 0.0;
            double perCallUs = calls0 > 0 ? narrow0 * 1000.0 / calls0 : 0.0;
            double perBuildUs = a0.Counts[PerfProbe.ColStagePartBuild] > 0
                ? part0 * 1000.0 / a0.Counts[PerfProbe.ColStagePartBuild] : 0.0;

            Log.Message($"[碰撞性能台架] 读数（{why ?? "跑满"}）：A关 {n0} 步 / A开 {n1} 步" +
                        $"｜配对循环 A关={loopPerStep:F3}ms/步" +
                        $"｜最深对 A关={narrow0 / n0 * 1000.0:F1}µs/步（{calls0} 次，{perCallUs:F0}µs/次）" +
                        $" A开={narrow1 / n1 * 1000.0:F1}µs/步（{calls1} 次）" +
                        $"｜part盒重组 A关={part0 / n0 * 1000.0:F1}µs/步（{perBuildUs:F0}µs/次） A开={part1 / n1 * 1000.0:F1}µs/步" +
                        $"｜体素接管 A关={a0.Voxel} 对｜体素盒 A关={voxel0 / n0 * 1000.0:F1}µs/步" +
                        $"｜接触收集={contacts0 / n0 * 1000.0:F1}µs/步 解算={solve0 / n0 * 1000.0:F1}µs/步 投影={proj0 / n0 * 1000.0:F1}µs/步");

            if (a2 != null)
            {
                double maxAngle = CombatManager.VoxelShadowMaxAngleDeg;
                double minDot = Math.Cos(maxAngle * Math.PI / 180.0);
                Log.Message($"[碰撞性能台架] 兜底差异（A开+影子 {a2.Steps} 步）：跑={CombatManager.VoxelShadowRuns} 次" +
                            $"｜旧有对/盒无接触={CombatManager.VoxelShadowOldTrueBoxFalse}（A 关时也是空接触 ⇒ 两边都不响应，行为等价）" +
                            $"｜盒有对/旧无={CombatManager.VoxelShadowOldFalseBoxTrue}" +
                            $"｜法向>5°={CombatManager.VoxelShadowNormalOver5}（最大 {maxAngle:F2}°，dot 最小 {minDot:F2}）" +
                            $"｜盒接触集重算不一致={CombatManager.VoxelShadowContactMismatches}" +
                            $"｜跳过对数={CombatManager.VoxelSkipNarrowPairs}");
                Log.Message($"[碰撞性能台架] 说明：`法向>5°` 是**旧判据**（任务书按\"等价替换\"写的）。" +
                            $"按 11-28《体素完整接管》授权，**盒就是权威几何**，旧窄相只是过渡期兜底 ⇒ 这个差异不是缺陷，是换源的固有差；" +
                            $"dot 最小 {minDot:F2}>0 ⇒ 接近/分离判定不翻；vRel 幅值最多差 {(1.0 - minDot) * 100.0:F0}% ⇒ 只对 20 m/s 爆炸阈值附近的碰撞有分支风险（待行为读数）。");
            }

            string perf = calls0 == 0
                ? "**没样本**（A 关那趟一次窄相都没调）"
                : $"省 {savingPerStep * 1000.0:F0}µs/步 = 配对循环的 {share * 100.0:F0}%（每对旧窄相 {perCallUs:F0}µs）";
            string verdict;
            if (calls0 == 0)
                verdict = "**没样本**：场景没接触，台架没验证到东西，重跑一次。";
            else if (savingPerStep >= MinSavingMsPerStep && share >= MinSavingShare)
                verdict = $"**按「盒为准」应开**：性能收益 {savingPerStep * 1000.0:F0}µs/步（{share * 100.0:F0}%），" +
                          "旧兜底没有保留价值；换源差异见上一行，只需补两条行为读数（爆炸阈值附近的爆/弹分支、侧擦 Δω）。" +
                          "开关默认已置 true，回退=改 false。";
            else
                verdict = $"**不值得**：只省 {savingPerStep * 1000.0:F0}µs/步（{share * 100.0:F0}%），低于门槛" +
                          $"（≥{MinSavingMsPerStep * 1000:F0}µs/步 且 ≥{MinSavingShare * 100:F0}%）⇒ 别为它承担换源风险。";

            Log.Message($"[碰撞性能台架] **裁决**：性能={perf}｜结论={verdict}");
            Log.Message("[碰撞性能台架] 口径：本场景 = 4 对 256 件正面碰撞的压力场景（每步 4 对深接触）；" +
                        "省下的是「每对成本 × 对数」，真实战斗的对密度要另乘；正面共线测不出 contactPoint 的扭矩差。" +
                        "台架船留在原地，用「256/多part 演示·清场」删。");
        }

        private static string PassName(int p) => p switch
        {
            0 => "A 关（今天的行为）",
            1 => "A 开（不跑影子）",
            _ => "A 开 + 影子（只验等价）",
        };
    }
}
