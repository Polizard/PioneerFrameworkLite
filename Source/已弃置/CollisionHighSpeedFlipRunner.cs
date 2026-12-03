using System;
using System.Text;
using PioneerFramework.Combat;
using RimWorld;
using Verse;

namespace PioneerFramework.Debug
{
    /// <summary>
    /// 高速**爆炸分支翻转**读数（2026-11-28）：A（盒法向）与旧兜底（part 法向）在
    /// `vRel ≥ CollisionExplosionSpeedThreshold`（**50 m/s**）附近会不会翻分支。
    ///
    /// 为什么需要：A 把 `nDir` 换成盒最深接触法向；台架实测两者夹角最大 56°（dot 0.56）⇒
    /// `vRel = dot(v, nDir)` 幅值最多缩 44%。50 m/s 的阈值因此有一个 50–~89 m/s 的**潜在翻转带**。
    /// 这不是"对不对"的问题（盒是权威几何），是"玩家会不会看到该爆的不爆"。
    ///
    /// 做法：速度 × {A 关, A 开} 各一小轮；每轮现铺大字对开船（120×20×20，第一步就深重叠，
    /// 走的是爆炸分支而不是 CCD），跑 3 步后读"船还在不在 + 末相对速度"。
    /// 判读：同一速度下 A 关爆、A 开不爆 ⇒ **翻分支**（红）；两档一致 ⇒ 这条风险在本场景不成立。
    /// </summary>
    internal static class CollisionHighSpeedFlipRunner
    {
        private static readonly double[] Speeds = { 45.0, 55.0, 80.0 };
        private const int StepsPerRound = 3;

        private enum Phase { Idle, Settle, Measure }

        private static Phase phase;
        private static int mode;          // 0 = A 关 / 1 = A 开
        private static int steps;
        private static readonly int[] idA = new int[3];
        private static readonly int[] idB = new int[3];
        private static readonly bool[][] exploded = new bool[2][];
        private static readonly double[][] endRel = new double[2][];

        private static bool prevVoxel, prevSkip;
        private static long prevSwept;
        private static int prevHandled;
        private static readonly int[] respStart = new int[6];
        private static readonly int[][] branches = new int[2][];
        private static readonly System.Collections.Generic.List<CollisionContactPoint> probeSink = new();

        public static bool Running => phase != Phase.Idle;

        public static void Run()
        {
            if (phase != Phase.Idle)
            {
                Log.Warning("[高速翻转] 正在跑，等它结束。");
                return;
            }
            Log.Warning("[高速翻转] 旧窄相已废弃（2026-11-28 P1），A 关/开对比失效；待 P5 重写为体素单路径。");
            return;
            prevVoxel = CombatManager.VoxelCollisionEnabled;
            prevSkip = CombatManager.VoxelSkipLegacyNarrow;
            // 需要双方有体素宿主（A 的生效条件），台架临时抬总闸。
            CombatManager.VoxelCollisionEnabled = true;
            exploded[0] = new bool[Speeds.Length];
            exploded[1] = new bool[Speeds.Length];
            branches[0] = new int[6];
            branches[1] = new int[6];
            endRel[0] = new double[Speeds.Length];
            endRel[1] = new double[Speeds.Length];
            mode = 0;
            BeginRound();
        }

        private static void BeginRound()
        {
            CombatManager.VoxelSkipLegacyNarrow = mode == 1;
            CombatManager.ResetResponseBranches();
            steps = 0;
            var sg = SpaceGameComp.GetCached();
            if (sg == null)
            {
                Log.Error("[高速翻转] 没有 SpaceGameComp。");
                Finish();
                return;
            }
            // 两轮用不同 x 基准，避免上一轮的幸存船/碎片掺进来。
            double baseX = 1.0e9 + mode * 5.0e5;
            for (int i = 0; i < Speeds.Length; i++)
            {
                DebugShipSpawner.SpawnHeadOnPairAt(
                    new DVector3(baseX, 0.0, -6000.0 + i * 4000.0),
                    Speeds[i], new DVector3(120, 20, 20), out idA[i], out idB[i]);
                if (idA[i] < 0 || idB[i] < 0)
                {
                    Log.Error($"[高速翻转] 速度 {Speeds[i]} m/s 的船没铺成。");
                    Finish();
                    return;
                }
            }
            prevSwept = PerfProbe.PairSweptHit;
            prevHandled = CombatManager.VoxelHandledCount;
            phase = Phase.Settle;   // 等一个 tick 让 VoxelHostBinding 挂宿主
            Log.Message($"[高速翻转] 第 {mode + 1}/2 轮起跑：A={(mode == 1 ? "开" : "关")}｜" +
                        $"速度={string.Join("/", Speeds)} m/s｜大字对开（120×20×20，第一步即深重叠）");
        }

        /// <summary>每物理步一次（由 `TileIndexAcceptanceRunner.Tick()` 驱动）。</summary>
        public static void Tick()
        {
            switch (phase)
            {
                case Phase.Settle:
                    SampleStep();
                    phase = Phase.Measure;
                    steps = 0;
                    return;
                case Phase.Measure:
                    SampleStep();
                    steps++;
                    if (steps < StepsPerRound) return;
                    Record();
                    mode++;
                    if (mode < 2) BeginRound();
                    else Finish();
                    return;
            }
        }

        /// <summary>
        /// 每步一行诊断：位置/间距/vRel/网格尺寸/盒接触数。
        /// 目的：一次看清是"从没接触"还是"接触了但盒零接触"——上一版只读末相对速度，判不出来。
        /// </summary>
        private static void SampleStep()
        {
            var sg = SpaceGameComp.GetCached();
            var sb = new StringBuilder(240);
            sb.Append($"[高速翻转] A{(mode == 1 ? "开" : "关")} 步{steps + 1}：");
            for (int i = 0; i < Speeds.Length; i++)
            {
                var a = sg?.GetGroupById(idA[i]);
                var b = sg?.GetGroupById(idB[i]);
                if (a == null || b == null) { sb.Append($" {Speeds[i]:F0}m/s=已销毁"); continue; }
                var pa = a.CurrentOrbit.positionSystem.v;
                var pb = b.CurrentOrbit.positionSystem.v;
                var va = a.CurrentOrbit.velocitySystem.v;
                var vb = b.CurrentOrbit.velocitySystem.v;
                double sep = (pb - pa).magnitude;
                double vRel = sep > 1e-9 ? DVector3.Dot(va - vb, (pb - pa) * (1.0 / sep)) : 0.0;
                var ga = VoxelPartRegistry.Get(idA[i])?.Grid;
                var gb = VoxelPartRegistry.Get(idB[i])?.Grid;
                int boxContacts = 0;
                if (ga != null && gb != null)
                {
                    if (CombatManager.TryCollectVoxelContactsForAcceptance(a, b, pa, pb, probeSink))
                        boxContacts = probeSink.Count;
                }
                sb.Append($" {Speeds[i]:F0}m/s 间距={sep:F1} vRel={vRel:F1} 网格={(ga == null ? "A无" : $"{ga.Nx}x{ga.Ny}x{ga.Nz}")}/{(gb == null ? "B无" : $"{gb.Nx}x{gb.Ny}x{gb.Nz}")} 盒接触={boxContacts}");
            }
            long sw = PerfProbe.PairSweptHit;
            int hd = CombatManager.VoxelHandledCount;
            sb.Append($"｜本步扫掠命中={sw - prevSwept} 体素接管={hd - prevHandled}");
            prevSwept = sw;
            prevHandled = hd;
            Log.Message(sb.ToString());
        }

        private static void Record()
        {
            var sg = SpaceGameComp.GetCached();
            var sb = new StringBuilder(240);
            sb.Append($"[高速翻转] A{(mode == 1 ? "开" : "关")}：");
            for (int i = 0; i < Speeds.Length; i++)
            {
                var a = sg?.GetGroupById(idA[i]);
                var b = sg?.GetGroupById(idB[i]);
                bool gone = a == null || b == null;
                exploded[mode][i] = gone;
                double rel = 0.0;
                if (!gone)
                {
                    rel = (b.CurrentOrbit.velocitySystem.v - a.CurrentOrbit.velocitySystem.v).magnitude;
                    endRel[mode][i] = rel;
                }
                if (i > 0) sb.Append("｜");
                sb.Append($"{Speeds[i]:F0}m/s→{(gone ? "爆炸/销毁" : $"存活 末相对={rel:F1}")}");
            }
            // 分支计数（本轮的增量）——"船死没死"不能当爆炸证据，这里才是。
            branches[mode][0] = CombatManager.RespExplosion;
            branches[mode][1] = CombatManager.RespImpact;
            branches[mode][2] = CombatManager.RespContacts;
            branches[mode][3] = CombatManager.RespSeparating;
            branches[mode][4] = CombatManager.RespExplosionCcd;
            branches[mode][5] = CombatManager.RespImpactCcd;
            sb.Append($"｜分支：接触爆={branches[mode][0]} 撞击={branches[mode][1]} 解算={branches[mode][2]} 分离={branches[mode][3]}" +
                      $"｜CCD爆={branches[mode][4]} CCD撞={branches[mode][5]}");
            Log.Message(sb.ToString());
        }

        private static void Finish()
        {
            phase = Phase.Idle;
            CombatManager.VoxelCollisionEnabled = prevVoxel;
            CombatManager.VoxelSkipLegacyNarrow = prevSkip;

            // 判据用**分支计数**，不用"船死没死"（大件血厚，炸了也可能活着）。
            int offContactExpl = branches[0][0], onContactExpl = branches[1][0];
            int offCcdExpl = branches[0][4], onCcdExpl = branches[1][4];
            int offImpact = branches[0][1], onImpact = branches[1][1];
            int offCcdImpact = branches[0][5], onCcdImpact = branches[1][5];
            bool anyExplosion = offContactExpl + onContactExpl + offCcdExpl + onCcdExpl > 0;
            bool sameContact = offContactExpl == onContactExpl && offImpact == onImpact;
            bool sameCcd = offCcdExpl == onCcdExpl && offCcdImpact == onCcdImpact;

            Log.Message($"[高速翻转] **判读**（阈值 50 m/s，按分支计数）：" +
                        $"A关 接触爆={offContactExpl} 撞击={offImpact}｜CCD爆={offCcdExpl} CCD撞={offCcdImpact}；" +
                        $"A开 接触爆={onContactExpl} 撞击={onImpact}｜CCD爆={onCcdExpl} CCD撞={onCcdImpact}；" +
                        $"接触分支{(sameContact ? "一致" : "**翻转**")}｜CCD 分支{(sameCcd ? "一致" : "**翻转**")}");

            if (!anyExplosion)
                Log.Warning("[高速翻转] **本场景一次爆炸都没触发**（两侧都走撞击）⇒ 阈值两侧没被覆盖，" +
                            "这次读数**不能**用来证明「不翻分支」；需要把速度再抬高或把重叠做深。");
            else if (sameContact && sameCcd)
                Log.Message("[高速翻转] 爆炸分支真被触发了（见计数>0），且 A 开/关的分支计数一致 ⇒ " +
                            "「A 换法向导致爆/弹翻转」在本场景**不成立**。");
            else
                Log.Warning("[高速翻转] **同一速度下 A 开/关的爆炸分支计数不一致** ⇒ 盒法向把 vRel 推过/拉回了 50 m/s。" +
                            "要么接受（盒为准，阈值语义随之变），要么给阈值留余量——需要你裁。");

            Log.Message("[高速翻转] 台架船留在原地，用「256/多part 演示·清场」删。");
        }
    }
}
