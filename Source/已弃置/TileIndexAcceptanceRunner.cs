using System;
using PioneerFramework.Combat;
using Verse;

namespace PioneerFramework.Debug
{
    /// <summary>
    /// 瓦片宽相**一键 A/B**（2026-11-28 宽相性能收口 §2-B）：一次点击，同一对 256 件真船连跑四趟，
    /// 每趟固定物理步数、趟间复位到同一初始位姿，最后一次性出对比表与结论。
    ///
    /// 四趟 = 2（候选生成：笛卡尔 / 节点对）× 2（预算：生产 2000 / 强制 MaxValue）：
    /// ①笛卡尔@2000：生产基线（现状：全回退）；
    /// ②节点对@2000：节点对在生产预算下能不能接管；
    /// ③笛卡尔@强制：强制接管 + 影子对拍 ⇒ 等价性基线；
    /// ④节点对@强制：强制接管 + 影子对拍 ⇒ 节点对等价性。
    ///
    /// 判据（**不软化**）：
    /// - 任何一趟只要接管 > 0：`影子跑 == 接管` 且 `不一致 == 0`，否则 FAIL；
    /// - 等价性必须由"强制接管"那两趟证出来（生产预算全回退 ⇒ 该趟只能打**未验证**）；
    /// - ④与③的末态位置/速度差 ≤1e-6 才算"物理同响应"；
    /// - 全程零接管 ⇒ 结论"未验证（全回退）"，不许折算 PASS。
    /// 驱动：`CombatManager.OnPhysicsStepCompleted` 末尾 `Tick()`（既有授权钩子，位置不动）。
    /// </summary>
    public static class TileIndexAcceptanceRunner
    {
        /// <summary>每趟固定物理步数：256 件对撞约 2 步接触（dt=2 s、6 m/s、间距 60 m 减两船各 20 m），60 步是 20× 余量。</summary>
        private const int StepsPerPass = 60;

        private const int Passes = 4;
        private const int ProductionBudget = 2000;

        private struct PassResult
        {
            public string mode;
            public int budget;
            public int queries, handled, fallbacks, shadowRuns, mismatches;
            public long candidates, visited;
            public int nodePairHandled;
            public bool hasState;
            public DVector3 posA, posB, velA, velB;
        }

        private static readonly PassResult[] results = new PassResult[Passes];
        private static readonly string[] modeNames =
        {
            "笛卡尔@2000", "节点对@2000", "笛卡尔@强制", "节点对@强制",
        };

        private static int stage;      // 0 空闲 / 1 观测中
        private static int pass;
        private static int steps;
        private static bool prevTile, prevShadow;
        private static int prevBudget;
        private static WidePhaseAbScene.Snapshot scene;

        public static bool Running => stage == 1;

        /// <summary>菜单入口：一次点击跑完整套。</summary>
        public static void Run()
        {
            if (Running)
            {
                Log.Warning("[瓦片一键] 正在跑，等它结束。");
                return;
            }

            prevTile = CombatManager.TileIndexEnabled;
            prevShadow = CombatManager.TileIndexShadowCompare;
            prevBudget = CombatManager.TileIndexBudget;

            Array.Clear(results, 0, results.Length);
            scene = default;
            pass = 0;
            steps = 0;

            CombatManager.TileIndexEnabled = true;
            CombatManager.TileIndexShadowCompare = true;

            try
            {
                DebugShipSpawner.Spawn256PartCollisionDemo(out int aGroupId, out int bGroupId);
                if (aGroupId < 0 || bGroupId < 0)
                {
                    Log.Error("[瓦片一键] 256 件对撞没铺成（没进地图/没开时间档？）。");
                    Restore();
                    return;
                }
                var sg = SpaceGameComp.GetCached();
                var a = sg?.GetGroupById(aGroupId);
                var b = sg?.GetGroupById(bGroupId);
                if (a == null || b == null)
                {
                    Log.Error("[瓦片一键] 抓不到刚铺的两艘对撞船，放弃本趟。");
                    Restore();
                    return;
                }
                scene = WidePhaseAbScene.Capture(a, b);
                if (!scene.valid)
                {
                    Log.Error("[瓦片一键] 对撞船是圆轨/无效快照，无法多趟复位。");
                    Restore();
                    return;
                }

                BeginPass();
                stage = 1;
                Log.Message($"[瓦片一键] 已开 tileIndex+tileShadow；四趟 A/B（每趟 {StepsPerPass} 物理步）｜" +
                            $"场景 {WidePhaseAbScene.Describe(scene)}");
            }
            catch (Exception e)
            {
                Log.Error("[瓦片一键] 铺场景失败：" + e);
                Restore();
            }
        }

        /// <summary>每物理步一次（`CombatManager.OnPhysicsStepCompleted` 末尾）。</summary>
        public static void Tick()
        {
            // 碰撞性能工具也挂在同一个验收驱动点上（独立工具，空闲时第一行返回；不新增后端驱动行）。
            CollisionPerfWindowRunner.Tick();
            CollisionPerfSceneRunner.Tick();
            CollisionHighSpeedFlipRunner.Tick();
            if (stage != 1) return;
            steps++;
            if (steps < StepsPerPass) return;

            results[pass] = CaptureResult();
            LogPass(results[pass]);
            pass++;
            if (pass < Passes)
            {
                if (!WidePhaseAbScene.Restore(scene, out string why))
                {
                    Log.Error("[瓦片一键] 趟间复位失败：" + why);
                    Conclude(aborted: true);
                    return;
                }
                BeginPass();
                return;
            }
            Conclude(aborted: false);
        }

        private static void BeginPass()
        {
            steps = 0;
            // 清计数（每趟独立读数）
            CombatManager.TileIndexQueries = 0;
            CombatManager.TileIndexHandled = 0;
            CombatManager.TileIndexCandidatePairs = 0;
            CombatManager.TileIndexFallbacks = 0;
            CombatManager.TileIndexShadowRuns = 0;
            CombatManager.TileIndexMismatches = 0;
            CombatManager.TileIndexNodePairQueries = 0;
            CombatManager.TileIndexNodePairVisited = 0;
            CombatManager.TileIndexNodePairCandidates = 0;
            CombatManager.TileIndexNodePairHandled = 0;
            CombatManager.TileIndexNodePairFallbacks = 0;

            bool nodePairs = (pass & 1) == 1;
            CombatManager.TileIndexNodePairs = nodePairs;
            // 前两趟按**生产预算**跑（要看接不接管）；后两趟强制接管（要验等价性）。
            CombatManager.TileIndexBudget = pass < 2 ? ProductionBudget : int.MaxValue;
            Log.Message($"[瓦片一键] 第 {pass + 1}/{Passes} 趟：{modeNames[pass]}｜" +
                        $"节点对={(nodePairs ? "开" : "关")}｜预算={CombatManager.TileIndexBudget}");
        }

        private static PassResult CaptureResult()
        {
            var r = new PassResult
            {
                mode = modeNames[pass],
                budget = CombatManager.TileIndexBudget,
                queries = CombatManager.TileIndexQueries,
                handled = CombatManager.TileIndexHandled,
                fallbacks = CombatManager.TileIndexFallbacks,
                shadowRuns = CombatManager.TileIndexShadowRuns,
                mismatches = CombatManager.TileIndexMismatches,
                candidates = CombatManager.TileIndexCandidatePairs,
                visited = CombatManager.TileIndexNodePairVisited,
                nodePairHandled = CombatManager.TileIndexNodePairHandled,
            };
            var sg = SpaceGameComp.GetCached();
            var a = sg?.GetGroupById(scene.aId);
            var b = sg?.GetGroupById(scene.bId);
            if (a != null && b != null)
            {
                r.hasState = true;
                r.posA = a.CurrentOrbit.positionSystem.v;
                r.posB = b.CurrentOrbit.positionSystem.v;
                r.velA = a.CurrentOrbit.velocitySystem.v;
                r.velB = b.CurrentOrbit.velocitySystem.v;
            }
            return r;
        }

        private static string CandText(in PassResult r)
            => r.candidates > 0
                ? r.candidates.ToString()
                : (r.fallbacks > 0 ? ">" + r.budget : "0");

        private static void LogPass(in PassResult r)
        {
            // 节点对超预算时 `CollectPairs` 立即停（不数完）⇒ 候选数是"0"，只能用预算当下界如实标">预算"。
            Log.Message($"[瓦片一键] 趟结果「{r.mode}」：查询={r.queries}｜候选={CandText(r)}" +
                        $"｜接管={r.handled}（节点对 {r.nodePairHandled}）｜回退={r.fallbacks}" +
                        $"｜影子跑={r.shadowRuns}｜不一致={r.mismatches}" +
                        (r.visited > 0 ? $"｜访问节点对={r.visited}" : "") +
                        $"｜本趟={(r.handled == 0 ? "未接管（全回退）" : (r.mismatches == 0 && r.shadowRuns == r.handled ? "接管且影子一致" : "接管但影子不一致"))}");
        }

        private static void Conclude(bool aborted)
        {
            stage = 0;

            var r0 = results[0];
            var r1 = results[1];
            var r2 = results[2];
            var r3 = results[3];

            bool shadowOk = true;
            for (int i = 0; i < Passes; i++)
            {
                if (results[i].handled == 0) continue;
                if (results[i].mismatches != 0 || results[i].shadowRuns != results[i].handled) shadowOk = false;
            }
            bool forcedOk = r2.handled > 0 && r3.handled > 0 && r2.mismatches == 0 && r3.mismatches == 0
                            && r2.shadowRuns == r2.handled && r3.shadowRuns == r3.handled;

            double stateDelta = double.NaN;
            if (r2.hasState && r3.hasState)
            {
                stateDelta = Math.Max(Math.Max((r2.posA - r3.posA).magnitude, (r2.posB - r3.posB).magnitude),
                                      Math.Max((r2.velA - r3.velA).magnitude, (r2.velB - r3.velB).magnitude));
            }

            // **两个结论分开报，禁止再出现裸 PASS**（2026-11-28 用户裁定：黄字"加速未验证"才是产品判据）。
            // 等价性 = 强制预算下两候选生成器对拍；加速 = 生产预算下节点对到底接管没有。
            string equiv;
            if (aborted) equiv = "未证（趟间复位失败，没跑完）";
            else if (!shadowOk) equiv = "FAIL（影子发现不一致，是真 bug）";
            else if (!forcedOk) equiv = "未证（强制接管没跑成）";
            else if (!(stateDelta <= 1e-6)) equiv = "FAIL（两候选末态不一致：Δ=" + stateDelta.ToString("E2") + "）";
            else equiv = $"PASS（仅强制预算：影子 {r2.shadowRuns + r3.shadowRuns} 次/0 不一致，末态Δ={stateDelta:E2}）";

            string speed;
            if (aborted) speed = "未验证（没跑完）";
            else if (r1.handled > 0) speed = $"已验证（节点对@生产预算 接管 {r1.handled} 次）";
            else if (r0.handled == 0) speed = "未验证（笛卡尔/节点对@生产预算 都全回退）";
            else speed = "未验证（节点对@生产预算 全回退，笛卡尔能接管）";

            Log.Message($"[瓦片一键] A/B 汇总：{r0.mode} 候选={CandText(r0)} 接管={r0.handled} 回退={r0.fallbacks}｜" +
                        $"{r1.mode} 候选={CandText(r1)} 接管={r1.handled} 回退={r1.fallbacks}｜" +
                        $"{r2.mode} 候选={CandText(r2)} 接管={r2.handled} 影子={r2.shadowRuns}/{r2.mismatches}｜" +
                        $"{r3.mode} 候选={CandText(r3)} 接管={r3.handled} 影子={r3.shadowRuns}/{r3.mismatches}｜" +
                        $"末态Δ={(double.IsNaN(stateDelta) ? "n/a" : stateDelta.ToString("E2"))}｜" +
                        $"**等价性={equiv}｜加速={speed}**");

            Log.Message("[瓦片一键] 读数口径：候选=两侧候选对累计（笛卡尔=区域内件数乘积；节点对=产出 (i,j) 数）｜" +
                        "接管=瓦片路径真的接管接触收集的次数｜回退=超预算整对回退 clip 的次数｜影子=每次接管后同帧再跑 clip 并逐项比对｜" +
                        "**等价性≠加速**：强制预算证明「两个生成器等价」，产品判据是生产预算下「节点对能不能接管」");

            if (!aborted && r1.handled == 0)
                Log.Warning($"[瓦片一键] **加速未验证**：生产预算 {ProductionBudget} 下" +
                            $"节点对接管 {r1.handled} 次、回退 {r1.fallbacks} 次" +
                            $"（笛卡尔接管 {r0.handled} 次、回退 {r0.fallbacks} 次）⇒ 这一版节点对**不是加速路径**，" +
                            $"等价性只在强制预算下成立。");

            Restore();
        }


        private static void Restore()
        {
            CombatManager.TileIndexEnabled = prevTile;
            CombatManager.TileIndexShadowCompare = prevShadow;
            CombatManager.TileIndexBudget = prevBudget;
            // 节点对开关不是常驻玩法开关：验收结束一律归零（默认关），避免留下非常驻状态。
            CombatManager.TileIndexNodePairs = false;
            stage = 0;
            steps = 0;
            pass = 0;
        }
    }
}
