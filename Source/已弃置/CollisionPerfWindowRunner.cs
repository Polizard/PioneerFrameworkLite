using System;
using System.Text;
using PioneerFramework.Combat;
using Verse;

namespace PioneerFramework.Debug
{
    /// <summary>
    /// 碰撞性能**一键决策窗口**（2026-11-28）：点一次，量"当前场景"接下来 600 个物理步的
    /// 碰撞子段分档 + 每步对数，然后按门槛直接给出「A 上/不上 + 下一步该看哪段」。
    ///
    /// 为什么量当前场景（而不是自铺场）：A（跳过旧窄相）的收益 = **每对成本 × 每步有多少对这种对**。
    /// 每对成本台架能给（`part盒重组` 40–61 µs/对 + `最深对` 0.5–0.7 ms/对旧读数），
    /// 但对密度只有真实战斗能给。所以这个工具**不铺场、不改物理**，只采样；空场会如实打"没样本"。
    ///
    /// 样本口径：
    /// · `PerfProbe` 的子段累加器每 300 步被 `[碰撞链成本]` 清零 ⇒ 这里**每步自己差分**，
    ///   检测到计数回退（被清零）就把当前值当新段累加，不丢账；
    /// · 嵌套关系：`最深对` 包含 `part盒重组` 与 `SAP枚举`，求"碰撞段占比"时只用 `配对循环` 作分母、不重复相加；
    /// · 子段钟自身成本 ≈ 0.4 µs/对（10 段×2 次 Stopwatch），量的是相对占比，不追绝对值到小数点后。
    /// </summary>
    internal static class CollisionPerfWindowRunner
    {
        private const int WindowSteps = 600;

        /// <summary>裁决门槛（2026-11-28 定，用户可改）：省下的 ≥ 50 µs/步 且 ≥ 配对循环的 10% 才算"值得上"。</summary>
        private const double MinSavingMsPerStep = 0.05;
        private const double MinSavingShare = 0.10;

        private static bool running;
        private static int steps;
        private static int stepsWithNarrow;
        private static readonly long[] prevTicks = new long[PerfProbe.ColStageCount];
        private static readonly long[] prevCounts = new long[PerfProbe.ColStageCount];
        private static readonly long[] accTicks = new long[PerfProbe.ColStageCount];
        private static readonly long[] accCounts = new long[PerfProbe.ColStageCount];
        private static int prevVoxel;
        private static long accVoxel;
        private static long prevSwept;
        private static long accSwept;

        public static bool Running => running;

        /// <summary>菜单入口：点一次开始采样；采样中再点一次=提前出读数。</summary>
        public static void Run()
        {
            if (running)
            {
                Finish("手动提前结束");
                return;
            }
            Log.Warning("[碰撞性能窗口] 旧窄相已废弃（2026-11-28 P1），窄相/对数口径失效；待 P5 重写为体素读数。");
            return;
            if (!PerfProbe.CollisionStagesEnabled)
            {
                Log.Warning("[碰撞性能窗口] 碰撞子段钟没开 ⇒ 量不了。它由 `CombatManager` 每步按 `Prefs.DevMode` 同步；" +
                            "请先开开发者模式（本菜单存在即通常已开），并在下一次物理步后再点。");
                return;
            }

            PerfProbe.ResetCollisionStages();
            Array.Clear(prevTicks, 0, prevTicks.Length);
            Array.Clear(prevCounts, 0, prevCounts.Length);
            Array.Clear(accTicks, 0, accTicks.Length);
            Array.Clear(accCounts, 0, accCounts.Length);
            steps = 0;
            stepsWithNarrow = 0;
            accVoxel = 0;
            accSwept = 0;
            prevVoxel = CombatManager.VoxelHandledCount;
            prevSwept = PerfProbe.PairSweptHit;
            Sample();          // 建立基线（把上一窗口的残值吸收掉）
            running = true;
            Log.Message($"[碰撞性能窗口] 开始：量当前场景 {WindowSteps} 个物理步（再点一次 = 提前出读数）。" +
                        $"口径：收益 = 最深对+part盒重组 的每对成本 × 每步体素接管对数；占比分母 = 配对循环。");
        }

        /// <summary>每物理步一次（由 `TileIndexAcceptanceRunner.Tick()` 顶部驱动——复用一个既有验收钩子，不新增后端驱动点）。</summary>
        public static void Tick()
        {
            if (!running) return;
            Sample();
            steps++;
            if (steps >= WindowSteps) Finish(null);
        }

        private static void Sample()
        {
            long dcNarrow = 0;
            for (int i = 0; i < PerfProbe.ColStageCount; i++)
            {
                PerfProbe.CollisionStageRaw(i, out long t, out long c);
                // 计数回退 = 被 `[碰撞链成本]` 清零 ⇒ 当前值就是新段的全部。
                long dt = t >= prevTicks[i] ? t - prevTicks[i] : t;
                long dc = c >= prevCounts[i] ? c - prevCounts[i] : c;
                accTicks[i] += dt;
                accCounts[i] += dc;
                prevTicks[i] = t;
                prevCounts[i] = c;
                if (i == PerfProbe.ColStageNarrow) dcNarrow = dc;
            }
            if (dcNarrow > 0) stepsWithNarrow++;

            int vox = CombatManager.VoxelHandledCount;
            accVoxel += vox >= prevVoxel ? vox - prevVoxel : vox;
            prevVoxel = vox;

            long sw = PerfProbe.PairSweptHit;
            accSwept += sw >= prevSwept ? sw - prevSwept : sw;
            prevSwept = sw;
        }

        private static void Finish(string why)
        {
            running = false;
            int n = Math.Max(steps, 1);
            double loopMs = PerfProbe.TicksToMs(accTicks[PerfProbe.ColStagePairLoop]);
            double narrowMs = PerfProbe.TicksToMs(accTicks[PerfProbe.ColStageNarrow]);
            double partBuildMs = PerfProbe.TicksToMs(accTicks[PerfProbe.ColStagePartBuild]);
            long narrowCalls = accCounts[PerfProbe.ColStageNarrow];
            long partBuildCalls = accCounts[PerfProbe.ColStagePartBuild];
            double perCallNarrowUs = narrowCalls > 0 ? narrowMs * 1000.0 / narrowCalls : 0.0;
            double perCallPartUs = partBuildCalls > 0 ? partBuildMs * 1000.0 / partBuildCalls : 0.0;

            // A 的潜在收益：每对成本 × 每步"体素接管对"数（A 只跳过这些对的旧窄相）。
            double voxelPerStep = (double)accVoxel / n;
            double savingMsPerStep = narrowCalls > 0
                ? (narrowMs / narrowCalls) * accVoxel / n
                : 0.0;
            double savingShare = loopMs > 0.0 ? savingMsPerStep / (loopMs / n) : 0.0;

            var sb = new StringBuilder(420);
            sb.Append("[碰撞性能窗口] 读数（").Append(why ?? $"{steps} 步").Append("）：步数=").Append(steps)
              .Append(System.Globalization.CultureInfo.InvariantCulture, $" 有窄相的步={stepsWithNarrow}")
              .Append("｜配对循环=").Append(Inv($"{loopMs / n:F3}ms/步"))
              .Append("｜最深对=").Append(Inv($"{narrowMs / n * 1000.0:F1}µs/步（{narrowCalls} 次，{perCallNarrowUs:F1}µs/次）"))
              .Append("｜part盒重组=").Append(Inv($"{partBuildMs / n * 1000.0:F1}µs/步（{partBuildCalls} 次，{perCallPartUs:F1}µs/次）"))
              .Append("｜体素接管=").Append(Inv($"{accVoxel} 对 / {voxelPerStep:F2} 对/步"));
            Log.Message(sb.ToString());

            // 分档表：按 ms/步 排序，只打前 6 段（配对循环是外层，不参与排名）。
            var order = new int[PerfProbe.ColStageCount];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            for (int i = 0; i < order.Length; i++)
                for (int j = i + 1; j < order.Length; j++)
                    if (accTicks[order[j]] > accTicks[order[i]]) (order[i], order[j]) = (order[j], order[i]);
            var top = new StringBuilder(240);
            int shown = 0;
            for (int k = 0; k < order.Length && shown < 6; k++)
            {
                int i = order[k];
                if (i == PerfProbe.ColStagePairLoop || accTicks[i] == 0) continue;
                double ms = PerfProbe.TicksToMs(accTicks[i]);
                double share = loopMs > 0.0 ? ms / loopMs * 100.0 : 0.0;
                if (shown > 0) top.Append(' ');
                top.Append(PerfProbe.CollisionStageName(i))
                   .Append(Inv($"{ms / n * 1000.0:F1}µs/步/{share:F0}%"));
                shown++;
            }
            Log.Message("[碰撞性能窗口] 分档（µs/步 / 占配对循环）：" + (top.Length > 0 ? top.ToString() : "（无样本）"));

            if (narrowCalls == 0)
            {
                Log.Warning("[碰撞性能窗口] 本窗口**没有走到窄相的对**（空场/只是转圈）⇒ 没有样本，判不了。去打一场再来点一次。");
                return;
            }
            if (accVoxel == 0)
            {
                Log.Warning("[碰撞性能窗口] 有窄相调用（" + narrowCalls + " 次）但**没有体素接管对** ⇒ A 在本场景无收益" +
                            "（需要双方都有体素宿主的对）。要判 A 请在有体素船的碰撞里再点一次。");
                return;
            }

            string verdict;
            if (CombatManager.VoxelSkipLegacyNarrow)
                verdict = "**A 已默认开**（2026-11-28 17:4x 用户裁定「旧兜底去掉」）⇒ 本窗口只报当前分档，" +
                          "不再算「A 能省多少」（此时窄相本来就不跑）；要量收益对比用「碰撞性能台架·自铺场」。";
            else if (savingMsPerStep >= MinSavingMsPerStep && savingShare >= MinSavingShare)
                verdict = $"**A 值得上**：预计省 {savingMsPerStep * 1000.0:F0}µs/步（占配对循环 {savingShare * 100.0:F0}%）" +
                          "⇒ 下一步做侧擦/斜碰的角冲量检查（contactPoint 换源会改力臂），过了再开默认。";
            else
                verdict = $"**A 不上**：预计省 {savingMsPerStep * 1000.0:F0}µs/步（占配对循环 {savingShare * 100.0:F0}%）" +
                          $"，低于门槛（≥{MinSavingMsPerStep * 1000:F0}µs/步 且 ≥{MinSavingShare * 100:F0}%）" +
                          "⇒ 这条不是瓶颈，别为它承担 contactPoint 换源的风险。";

            string next = "（无）";
            for (int k = 0; k < order.Length; k++)
            {
                int i = order[k];
                if (i == PerfProbe.ColStagePairLoop || i == PerfProbe.ColStageNarrow
                    || i == PerfProbe.ColStagePartBuild || i == PerfProbe.ColStageSap || accTicks[i] == 0)
                    continue;
                next = $"{PerfProbe.CollisionStageName(i)}（{PerfProbe.TicksToMs(accTicks[i]) / n * 1000.0:F1}µs/步）";
                break;
            }

            Log.Message($"[碰撞性能窗口] **裁决**：{verdict}｜下一步该看的最大段（除窄相/part盒）：{next}");
        }

        private static string Inv(FormattableString s) => FormattableString.Invariant(s);
    }
}
