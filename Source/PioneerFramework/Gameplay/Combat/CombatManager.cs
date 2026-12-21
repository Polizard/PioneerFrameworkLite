using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using Verse;
using System.Text;
using System;
using RimWorld;
using PioneerFramework.Components;

namespace PioneerFramework.Combat
{
    public partial class CombatManager : GameComponent
    {
        private readonly List<ProjectileInstance> activeProjectiles = new();
        // 群组武器列表（Lite 裁剪后：实体级武器收集已删除，此容器由 M4 Map 炮塔桥接填充）
        private readonly Dictionary<int, List<WeaponInstance>> groupWeapons = new();
        private readonly HashSet<SpaceEntityGroup> projectileQueryResults = new();
        /// <summary>齐射弹群实体数上限（§5，2026-09-08 深度队列制：同深度仅 1 枚、深度间距 = min(2km, 10km/(N−1))，
        /// 致死带 ~1km 余量下 10km 内安全容量 = 8；方形同排成员会被兄弟弹头 AoE 击杀，已废弃）。</summary>
        /// <summary>单次齐射枚数上限：**单一来源**——深度队列安全容量（N 枚沿航向排开、
        /// 间距受弹头爆炸冲量作用半径约束；N=8 时 16km/(8−1) ≈ 2.29km &gt; 爆炸半径 1.5km）。
        /// 发射器 UI（`CompMissileLauncher` / `Window_VolleyCountSlider`）与齐射工厂都引用它。</summary>
        public const int MaxVolleyCount = 8;

        /// <summary>§11.2：**爆炸的装甲穿透**（占位值；口径未定）。武器弹道用 `WeaponDef.armorPenetration`，
        /// 爆炸没有"弹头穿透"这个字段 —— 先给中等常量，将来按装药量/爆距算再替换（登记在交接 §2）。</summary>
        private const float ExplosionArmorPenetration = 10f;
        // 定向能射线候选集（每炮一次收集复用，方案 A 正方体粗筛 / B 走格预留共用）
        private readonly HashSet<SpaceEntityGroup> rayCandidateResults = new();
        // 命中诊断：已记录过的射弹 id（每个射弹只打印一次）
        private readonly HashSet<int> hitDiagnosticLogged = new();
        private readonly Dictionary<int, DVector3> shipLastPositions = new();
        // #4：SyncAllShipsToGrid 的本 tick 存活船缓冲（复用，避免每 2 tick 分配 HashSet）
        private readonly HashSet<int> aliveScratch = new();
        // 性能第 4 条：CheckShipCollisions 本步待销毁导弹组缓冲（复用，避免场上无导弹时每物理步也分配）
        private readonly HashSet<int> destroyedMissilesScratch = new();

        // 性能第 15 条：爆炸 AoE 候选组缓冲（走细网格；每次爆炸复用，CollectShipsInCube 内部会 Clear）。
        // 复用安全：ApplyExplosionDamage 的循环体不会重入自身（部件伤害回调无重写实现），
        // 冲量函数在其返回后才再次收集。
        private readonly HashSet<SpaceEntityGroup> explosionCandidateResults = new();

        // 激光射线（仅视觉残留，不参与物理模拟）
        private readonly List<LaserBeamInstance> activeLaserBeams = new();
        internal IReadOnlyList<LaserBeamInstance> ActiveLaserBeams => activeLaserBeams;

        // 爆炸视觉残留（仅视觉，物理效果即时结算）
        private readonly List<ExplosionInstance> activeExplosions = new();
        internal IReadOnlyList<ExplosionInstance> ActiveExplosions => activeExplosions;

        // 船-船碰撞参数（可配置）──
        public const float CollisionExplosionSpeedThreshold = 50f;   // m/s：低于此值按撞击等效（动量交换），高于触发真爆炸
        public const float CollisionRestitution = 0.2f;              // 弹性系数（2026-10-17 批 3 碰7：汽车撞汽车 ≈0.2；低于阈值时按完全非弹性）
        /// <summary>碰7：接近速度低于此值视为完全非弹性（避免接触瞬间抖动）。</summary>
        public const float CollisionRestitutionMinSpeed = 1.0f;
        /// <summary>生产多接触求解的库仑摩擦系数（单接触旧路径不启用，验收采集不受影响）。</summary>
        public const float CollisionFriction = 0.25f;
        /// <summary>盒投影收敛阈值：最深处 ≤1 mm 即停，残余留给下一物理步/组盒兜底。</summary>
        public const double ProjectionDepthEpsilonMeters = 0.001;
        public const double CollisionExplosionBaseRadius = 8000.0;   // 爆炸基础半径 m
        public const double CollisionExplosionRadiusK = 2.0;         // R = base + K·E^(1/3)
        public const double CollisionExplosionDamageK = 0.005;       // D0 = K·√E（中心损伤，随距离衰减）
        public const double CollisionImpulseK = 500.0;               // 爆炸径向冲量 Δv = K·√E·falloff/mass

        // 碰撞性能统计（仅 DEBUG 日志使用）
        private readonly System.Diagnostics.Stopwatch collisionStopwatch = new();
        private double collisionMsAccum ;
        private int collisionSamples ;

        // ── 船-船链 300 步窗口（2026-10-19，DevMode 输出）────────────────────────────
        // ⚠ `[步耗时]` 的 `碰撞=` 是 `CheckPlanetCollision`（行星表面碰撞），**不是船-船**；
        //   船-船链在 `OnPhysicsStepCompleted`（位于步钟之外）⇒ 这里单独量四段并每 300 步打一行。
        private const int ChainReportSteps = 300;
        private readonly System.Diagnostics.Stopwatch chainSectionStopwatch = new();
        private readonly System.Diagnostics.Stopwatch chainTotalStopwatch = new();
        private int chainSteps;
        private readonly double[] chainAccumMs = new double[4];   // 0 射弹 1 武器 2 同步 3 船对
        private readonly double[] chainMaxMs = new double[4];
        private readonly int[] chainMaxStep = new int[4];
        private readonly int[] chainMaxTick = new int[4];
        private long chainPairCandidates;   // 本窗口进入逐对几何的候选数（验证 SAP 是否真的过滤）
        private double chainTotalAccumMs, chainTotalMaxMs;
        private int chainTotalMaxStep, chainTotalMaxTick;
        // 2026-10-21：窗口内 GC 增量。用来判定"偶发 1.5–2.1 ms 的重建尖峰"是不是 GC 停顿
        // （重建本身就是最大分配点，GC 会正好落在它里面 ⇒ 单看子段钟分不清）。
        private int chainGc0, chainGc1, chainGc2;
        private double chainGcPauseMs;
        private bool chainGcInit;

        /// <summary>是否处于交战状态。原为 `activeProjectiles.Count > 0 || TargetingSystem != null`，
        /// 而 `TargetingSystem` 恒为 null（死代码，2026-09-16 随 [V9] 删除）⇒ 语义等价退化为弹量判断。</summary>
        public bool IsBattleActive => activeProjectiles.Count > 0;

        internal IReadOnlyList<ProjectileInstance> ActiveProjectiles => activeProjectiles;

        private int lastLogTick = -1;
        private const int LOG_INTERVAL = 120;

        // 船-船碰撞扫掠膨胀盒：保存"上一次 SyncAllShipsToGrid 读到的 group 位置"（上一步）。
        // 检测时用「当前 AABB ∪ 上一步 AABB」并集，覆盖两步间运动路径，消除大步长 tunneling
        // （离散采样点全部落在重叠窗口外导致穿模）。组件 tick 顺序不保证 → 用上次 sync 位置，
        // 两种顺序下每个物理步运动段都会被并集覆盖一次，仅响应延迟不同（0 或 2 tick）。
        private readonly Dictionary<int, DVector3> shipPrevPositions = new();
        /// <summary>上一步最终组 AABB（复用 CombatGrid 已算的 bounds + 碰撞后位移；O(1) 字典，无额外 AABB）。</summary>
        private readonly Dictionary<int, (DVector3 Min, DVector3 Max)> shipPrevAabbs = new();
        /// <summary>A（2026-12-11）：组姿态历史 `(本步起始, 本步终点)`，供旋转 CCD 插值。
        /// 与 `shipPrevPositions` 同源同生命周期（Sync 时推进），但**只在姿态真的变了才写**：
        /// 非旋转组稳态下每步只多一次字典读，不产生写入/分配。</summary>
        private readonly Dictionary<int, (DQuaternion Prev, DQuaternion Last)> shipStepRotations = new();
        /// <summary>组形状戳（组旋转 + entity.Position/partSetVersion/IsCollidable），用于原地旋转时也更新 CombatGrid 格登记。</summary>
        private readonly Dictionary<int, int> shipLastShapeStamps = new();

        // #2 性能优化：CheckShipCollisions 本 tick 组级缓存（位置/半径/当前盒/上一步盒每组只算一次，
        // 消除每对重复的 GetAabbSystem 旋转计算——原先每对最多 6 次）。
        // 2026-10-17：缓存改为**跨 tick 复用对象 + epoch 失效**（不再每 tick Clear 重建），
        // 并把逐 part AABB 列表一起缓存 ⇒ 同一组与多个对手窄相时只收集一次。
        private readonly Dictionary<int, GroupCollisionCache> groupCollisionCache = new();
        private int collisionCacheEpoch;
        private int collisionCachePruneAt;
        private readonly List<int> collisionPruneScratch = new();
        private readonly List<CollisionContactPoint> contactScratch = new();
        /// <summary>精确窄相 clip 小树暂存（不与主接触集混用）。</summary>
        private readonly List<PartAabb> exactClipA = new();
        private readonly List<PartAabb> exactClipB = new();
        private readonly List<int> exactRangeA = new();
        private readonly List<int> exactRangeB = new();
        private readonly List<CollisionContactPoint> exactLocalContacts = new();
        /// <summary>2026-11-29：无相对旋转时的**预排序单轴扫描**暂存（候选对索引 + 排序键）。</summary>
        private readonly List<int> sweepPairA = new();
        private readonly List<int> sweepPairB = new();
        private readonly List<long> sweepPairKeys = new();
        /// <summary>CCD 体素细化专用接触暂存（不与主接触集混用）。</summary>
        private readonly List<CollisionContactPoint> voxelCcdScratch = new();

        // ── 体素盒路径（2026-11-28 接线；P1 起总闸废弃 ⇒ 常开）──
        /// <summary>体素盒路径被接管次数（诊断用）。</summary>
        internal static int VoxelHandledCount;
        /// <summary>体素×单盒（无网格船 part box）接管次数（诊断用）。</summary>
        internal static int VoxelBoxHandledCount;
        /// <summary>精确窄相只读计数：BVH 节点访问数 / 叶 part 对数（每 300 步窗口）。</summary>
        internal static long ExactNodeVisits, ExactPartPairs;

        /// <summary>P1（2026-11-28）：永久无网格组的组盒回退对数 / 待烘焙组被跳过的对数（诊断）。</summary>
        internal static int NoGridFallbackPairs;
        internal static int NoGridPendingSkips;
        /// <summary>CCD 体素细化进入次数（诊断/一键验收用）。</summary>
        internal static int CcdRefineEvents;
        /// <summary>A（2026-12-11）：件级旋转 CCD 扫掠进入次数 / 因件对超上限跳过次数 / 最近一次耗时（µs）。</summary>
        internal static int RotatingCcdSweeps, RotatingCcdPairCapSkips;
        internal static double RotatingCcdLastMicros;
        /// <summary>B（2026-12-11）：组局部 part 几何实际重建次数（`CollectLocalParts` 调用）。
        /// 证据用：每步每组应 ≤1（版本未变则 0）。缓存实现 = `EnsureExactLocalParts`。</summary>
        internal static int ExactLocalPartsBuilds;
        /// <summary>最近一次旋转扫掠的 SAT 调用次数（诊断：成本归因用）。</summary>
        internal static int RotatingCcdHitTests;
        /// <summary>旋转扫掠因“无上一步姿态”跳过次数（诊断；正常只在新组/被 prune 后出现）。</summary>
        internal static int RotatingCcdNoHistory;
        /// <summary>旋转扫掠因 |ω| 门控跳过次数（诊断）。</summary>
        internal static int RotatingCcdSpinGate;
        /// <summary>旋转扫掠因“本步姿态没变”跳过次数（诊断）。</summary>
        internal static int RotatingCcdZeroAngle;
        /// <summary>旋转扫掠最近一次输入的只读诊断（in-game 与台架口径对照用）。</summary>
        internal static bool RotatingCcdLastFound;
        internal static double RotatingCcdLastPrevRelX, RotatingCcdLastDeltaX, RotatingCcdLastStopRelX;
        internal static double RotatingCcdLastAngleDeg, RotatingCcdLastFirstYes;
        internal static int RotatingCcdLastSweepSamples;
        /// <summary>最近一次 CCD 停位实际写入的世界 X / 是否有件接触（区分“扫掠错”与“停后被推走”）。</summary>
        internal static double RotatingCcdLastAppliedWorldX;
        internal static bool RotatingCcdLastHasPartContact;
        /// <summary>最近一次 CCD 处理对的**绝对**起止中心 X（区分“目标多走”与“长杆反向动”）。</summary>
        internal static double RotatingCcdLastPrevAX, RotatingCcdLastPrevBX;
        internal static double RotatingCcdLastCurAX, RotatingCcdLastCurBX;
        /// <summary>本物理步时长（秒）：由 `LastPhysicsStepTick` 差得出，供旋转扫掠还原**多圈**转角
        ///（四元数最小角会把 720° 读成 0°）。</summary>
        private double lastStepEndTick = double.NaN;
        private double stepDurationSeconds;
        /// <summary>旋转扫掠入口调用次数 / 因件为空跳过次数（诊断）。</summary>
        internal static int RotatingCcdCalls, RotatingCcdNoParts;
        /// <summary>最近一次 CCD 体素细化耗时（µs，含采样+二分；一键第二发即稳态）。</summary>
        internal static double CcdRefineLastMicros;

        // 投影循环只读读数（每 300 步 [碰撞链成本] 清零）
        private static int projectionEvents, projectionRoundsTotal, projectionRoundsMax, projectionManifoldFetches;
        private static double projectionLastDepthMax;

        // ── 碰撞响应分支计数（2026-11-28，只读诊断）──
        // 用途：A 把 nDir 换成盒法向 ⇒ 改 vRel ⇒ 可能改"爆炸/撞击"选择。船死不死不能当证据
        // （大件血厚，炸了也活着），所以直接在四个分支出口计数，一次点击就能看出翻没翻。
        internal static int RespExplosion, RespExplosionCcd, RespImpact, RespImpactCcd, RespContacts, RespSeparating;
        internal static void ResetResponseBranches()
        {
            RespExplosion = RespExplosionCcd = RespImpact = RespImpactCcd = RespContacts = RespSeparating = 0;
        }

        // 场景验收探针（默认关；2026-11-28）：体素分派**生产接管**时抄一份首个接触集，供「体素场景」读。
        internal static bool VoxelProbeEnabled;
        internal static readonly List<CollisionContactPoint> VoxelProbeContacts = new();
        internal static int VoxelProbePairs;
        /// <summary>盒路径投影重取盒流形的次数（G8：&gt;0 且旧投影计数=0 才算完整接管）。</summary>
        internal static long VoxelProjectionResolves;
        /// <summary>生产接管步号（每处理一对 +1）；`VoxelProbeLastContacts` 是该步的接触集（稳定性采样用）。</summary>
        internal static int VoxelProbeStepSerial;
        internal static readonly List<CollisionContactPoint> VoxelProbeLastContacts = new();
        internal static void ResetVoxelProbe()
        {
            VoxelProbeContacts.Clear();
            VoxelProbePairs = 0;
            VoxelProjectionResolves = 0;
            VoxelProbeStepSerial = 0;
            VoxelProbeLastContacts.Clear();
            NoGridFallbackPairs = 0;
            NoGridPendingSkips = 0;
            CcdRefineEvents = 0;
            RotatingCcdSweeps = 0;
            RotatingCcdPairCapSkips = 0;
            RotatingCcdLastMicros = 0.0;
            RotatingCcdHitTests = 0;
            RotatingCcdNoHistory = 0;
            RotatingCcdSpinGate = 0;
            RotatingCcdCalls = 0;
            RotatingCcdNoParts = 0;
            RotatingCcdZeroAngle = 0;
            RotatingCcdLastFound = false;
            RotatingCcdLastPrevRelX = RotatingCcdLastDeltaX = RotatingCcdLastStopRelX = 0.0;
            RotatingCcdLastAngleDeg = RotatingCcdLastFirstYes = 0.0;
            RotatingCcdLastSweepSamples = 0;
            RotatingCcdLastAppliedWorldX = 0.0;
            RotatingCcdLastHasPartContact = false;
            RotatingCcdLastPrevAX = RotatingCcdLastPrevBX = 0.0;
            RotatingCcdLastCurAX = RotatingCcdLastCurBX = 0.0;
            ExactLocalPartsBuilds = 0;
        }

        /// <summary>船对碰撞检测的组级缓存条目（跨 tick 复用；epoch 标记本步是否已刷新）。</summary>
        internal sealed class GroupCollisionCache
        {
            public int epoch;
            public DVector3 pos;
            public double radius;
            public DVector3 curMin;
            public DVector3 curMax;
            public bool hasPrev;
            public DVector3 prevPos;
            public DVector3 prevMin;
            public DVector3 prevMax;
            public int lastBuiltEpoch = -1;

            /// <summary>2026-11-29：精确 part 窄相的**组局部 part 列表**；只在 part/实体姿态版本变化时重建。
            /// 查询时按 clip 扫出少量 part，再建小 BVH；不再遍历 256 件全树。</summary>
            public readonly List<PartLocal> exactParts = new();
            public int exactVersion = -1;
            public int exactEnsuredEpoch = -1;
            public DVector3 exactLocalMin;
            public DVector3 exactLocalMax;
            public BvhNode[]? exactNodes;
            public int[]? exactIdx;
            public int exactRoot = -1;

            /// <summary>2026-11-29：组局部 part 按 `Center.x − Projected.x` 升序的索引（与 `exactParts` 同版本重建）。
            /// 组平移/组旋转都不影响组局部序 ⇒ 可以跨 epoch 复用；相对旋转非零的对不走这条快路。</summary>
            public int[]? exactSortedX;
            /// <summary>与 `exactSortedX` 配对的排序键（复用缓冲，避免每次重建分配）。</summary>
            public double[]? exactSortKeys;
        }

        /// <summary>
        /// **贴靠静置对的休眠记录**（2026-11-29，性能批「一次接触吃太多」）：
        /// 一对船已经"贴着、且几乎不动"时，没必要每步重跑 AABB 判定 → 隧道/CCD → 精确窄相（实测 4–5 µs/步，
        /// 而其中真正结算接触的只有 1/6 的步）。这里记一份"上一趟走完全链、无残余穿透"的对级凭证，
        /// 下一步先做 O(1) 校验（形状戳 / 相对位移 / 相对速度 / 相对姿态），全过就直接跳过这对。
        ///
        /// 物理正确性由四道闸门保证（任何一条不过 ⇒ 立即退回正常路径并删记录）：
        /// ① 形状戳（`GroupShapeStamp`：组旋转 + entity.Position + partSetVersion + IsCollidable）逐位相同；
        /// ② 相对位移 ≤ <see cref="RestingPairMaxDriftMeters"/>（默认 5 cm；等于一步相对速度 ≤ ~0.05 m/s@1s）；
        /// ③ 相对速度 ≤ <see cref="RestingPairMaxRelSpeed"/>（兜底，防"位移小但速度大"的病态帧）；
        /// ④ 相对姿态四元数点积 ≥ <see cref="RestingPairMinQuatDot"/>（≈0.9°）。
        /// 另外：导弹对、接舷单位、验收采集、详细日志、组盒回退对**一律不休眠**（这些分支不能被跳过）。
        /// </summary>
        internal struct RestingPairEntry
        {
            public int epoch;
            public int stampA, stampB;
            public DVector3 relPos;
            public DQuaternion relRot;
            /// <summary>A→B 的近似法线（组心连线或当时的接触法线）：用来做"是否还在接近"的闸门。</summary>
            public DVector3 normal;
        }

        internal static bool RestingPairSleepEnabled = true;
        internal const double RestingPairMaxDriftMeters = 0.15;
        internal const double RestingPairMaxRelSpeed = 0.05;   // 相对速度：必须"几乎静止"
        internal const double RestingPairMinQuatDot = 0.99985;   // ≈0.9°
        internal static int RestingPairSleeps, RestingPairWakes;
        internal static void ResetRestingPairCounters() => RestingPairSleeps = RestingPairWakes = 0;
        private readonly Dictionary<long, RestingPairEntry> restingPairs = new();
        private readonly List<long> restingPruneScratch = new();
        private static DVector3 CenterDir(DVector3 pa, DVector3 pb)
        {
            DVector3 d = pb - pa;
            return d.sqrMagnitude > 1e-18 ? d.normalized : DVector3.right;
        }

        private static long RestingPairKey(int a, int b)
            => ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);

        /// <summary>休眠判定（放在配对循环最前面，省掉组缓存/球/扫掠/隧道/窄相）。true = 本步跳过这对。</summary>
        private bool TrySleepRestingPair(SpaceEntityGroup a, SpaceEntityGroup b,
            AutonomousVehicleManager? missileMgr, BoardingManager? boarding)
        {
            if (!RestingPairSleepEnabled || CaptureCollisionRecords || DebugDetailedCollision) return false;
            long key = RestingPairKey(a.GroupId, b.GroupId);
            if (!restingPairs.TryGetValue(key, out var entry)) return false;

            // 只认"上一步刚确认过"的凭证；断链/超时就丢掉，逼回正常路径重判。
            if (entry.epoch < collisionCacheEpoch - 1) { restingPairs.Remove(key); return false; }

            // 不能跳的分支：导弹对（会转化成射弹）、接舷单位（会消费接触驱动降落）。
            if (missileMgr != null && (missileMgr.GetRecord(a.GroupId) != null || missileMgr.GetRecord(b.GroupId) != null))
                return false;
            if (boarding != null && boarding.ActiveUnitCount > 0) return false;

            if (!shipLastShapeStamps.TryGetValue(a.GroupId, out int stampA) || stampA != entry.stampA ||
                !shipLastShapeStamps.TryGetValue(b.GroupId, out int stampB) || stampB != entry.stampB)
            {
                restingPairs.Remove(key);
                return false;
            }

            DVector3 pa = GetGroupPos(a), pb = GetGroupPos(b);
            DVector3 drift = (pb - pa) - entry.relPos;
            if (drift.sqrMagnitude > RestingPairMaxDriftMeters * RestingPairMaxDriftMeters)
            {
                RestingPairWakes++;
                restingPairs.Remove(key);
                return false;
            }
            DVector3 va = GetGroupVelocity(a), vb = GetGroupVelocity(b);
            DVector3 vRel = va - vb;
            if (vRel.sqrMagnitude > RestingPairMaxRelSpeed * RestingPairMaxRelSpeed) return false;
            // **物理安全闸**：只要还在沿法线接近（哪怕很慢），绝不休眠 —— 否则会带着穿透睡着。
            // 分离率 = dot(vb − va, n)；接近 ⇒ 分离率 < 0 ⇒ dot(va − vb, n) > 0。
            if (DVector3.Dot(va - vb, entry.normal) > 1e-6) return false;

            DQuaternion rotA = PartGeometry.EffectiveRotation(a.CurrentOrbit.rotation);
            DQuaternion rotB = PartGeometry.EffectiveRotation(b.CurrentOrbit.rotation);
            DQuaternion relRot = DQuaternion.Inverse(rotA) * rotB;
            double dot = relRot.x * entry.relRot.x + relRot.y * entry.relRot.y
                       + relRot.z * entry.relRot.z + relRot.w * entry.relRot.w;
            if (Math.Abs(dot) < RestingPairMinQuatDot) { restingPairs.Remove(key); return false; }

            entry.epoch = collisionCacheEpoch;
            restingPairs[key] = entry;
            RestingPairSleeps++;
            return true;
        }

        /// <summary>把一对船记成"静置"（只在走完全链、判定无残余穿透/无需响应之后调用）。</summary>
        private void RecordRestingPair(SpaceEntityGroup a, SpaceEntityGroup b, DVector3 normal)
        {
            if (!RestingPairSleepEnabled || CaptureCollisionRecords || DebugDetailedCollision) return;
            if (!shipLastShapeStamps.TryGetValue(a.GroupId, out int stampA) ||
                !shipLastShapeStamps.TryGetValue(b.GroupId, out int stampB)) return;
            DQuaternion rotA = PartGeometry.EffectiveRotation(a.CurrentOrbit.rotation);
            DQuaternion rotB = PartGeometry.EffectiveRotation(b.CurrentOrbit.rotation);
            restingPairs[RestingPairKey(a.GroupId, b.GroupId)] = new RestingPairEntry
            {
                epoch = collisionCacheEpoch,
                stampA = stampA,
                stampB = stampB,
                relPos = GetGroupPos(b) - GetGroupPos(a),
                relRot = DQuaternion.Inverse(rotA) * rotB,
                normal = normal,
            };
        }

        /// <summary>详细碰撞日志开关（调试测试场景置 true；正式玩法保持 false）。</summary>
        public static bool DebugDetailedCollision ;        private int detailedLogNextTick ;
        private int detailPairNextTick ;

        /// <summary>碰撞记录采集（仅验收场景打开；生产 false，零采集开销）。</summary>
        internal static bool CaptureCollisionRecords;
        private readonly List<CollisionDebugRecord> debugCollisionRecords = new();
        private const int MaxDebugCollisionRecords = 64;

        /// <summary>一次低速撞击的完整输入/输出（验收用：冲量公式、角冲量、角动量守恒）。</summary>
        internal struct CollisionDebugRecord
        {
            public int tick;
            public int aGroup, bGroup;
            public DVector3 pa, pb;          // 撞击时组原点（世界系）
            public Quaternion rotA, rotB;     // 撞击时姿态（角动量/惯量换算用）
            public DVector3 va, vb;          // 撞击前速度
            public DVector3 vaAfter, vbAfter; // 冲量后应有速度（pendingImpulse 应用后的目标）
            public DVector3 n;                // 冲击法线（A→B）
            public DVector3 contact;          // 接触点（世界系）
            public double j, vRel;
            public DVector3 wA0, wB0;        // 撞击前角速度（世界系）
            public DVector3 dwA, dwB;         // 角冲量带来的 Δω（世界系）
            public bool usedPartPair;         // true = 走的是 part 窄相；false = 组级回退
        }

        internal void ClearDebugCollisionRecords() => debugCollisionRecords.Clear();
        internal IReadOnlyList<CollisionDebugRecord> DebugCollisionRecords => debugCollisionRecords;

        /// <summary>炮塔战斗全链详细日志开关（开火/出膛/视觉弹/命中/贯穿，调试测试场景自动开启）。</summary>
        public static bool DebugDetailedCombat ;
        /// <summary>射弹飞行状态探针间隔（tick，0=关）：每 N tick 打印全部在飞射弹位置/速度/寿命。</summary>
        public static int DebugProjectileProbeInterval ;
        private int probeNextTick;

#if DEBUG
        // 圆轨缓存统计增量基准（验证 per-tick 懒缓存：每组每 tick 应只 miss 1 次）
        private long lastPosCacheHits, lastPosCacheMisses, lastVelCacheHits, lastVelCacheMisses;
        // 战斗阶段耗时 + 事件计数（每 LOG_INTERVAL 汇总输出，用于日志分析）
        private readonly System.Diagnostics.Stopwatch stageStopwatch = new System.Diagnostics.Stopwatch();
        private double projMsAccum, weaponsMsAccum, syncMsAccum;
        private long projSpawnedTotal, projDestroyedTotal;
        private long lastProjSpawned, lastProjDestroyed, lastCellCross;
#endif

        private DVector3 lastHitPosition;
        private int lastHitGroupId = -1;
        private int lastHitTick = -1;
        private WeaponType lastHitWeaponType;
        public DVector3 LastHitPosition => lastHitPosition;
        public int LastHitGroupId => lastHitGroupId;
        public int LastHitTick => lastHitTick;
        public WeaponType LastHitWeaponType => lastHitWeaponType;
        public bool HasRecentHit => lastHitTick >= 0 && Find.TickManager.TicksGame - lastHitTick < 30;

        public CombatManager(Game game) { }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            int currentTick = Find.TickManager.TicksGame;

            // 清理过期激光射线
            for (int i = activeLaserBeams.Count - 1; i >= 0; i--)
            {
                activeLaserBeams[i].remainingTicks--;
                if (activeLaserBeams[i].remainingTicks <= 0)
                    activeLaserBeams.RemoveAt(i);
            }

            // 清理过期爆炸视觉
            for (int i = activeExplosions.Count - 1; i >= 0; i--)
            {
                activeExplosions[i].remainingTicks--;
                if (activeExplosions[i].remainingTicks <= 0)
                    activeExplosions.RemoveAt(i);
            }

        }

        /// <summary>
        /// 每物理步执行（2026-09-07 起由 SpaceGameComp 在物理推进完成后统一驱动）：
        /// （2026-09-14 更正）本方法**不依赖组件 tick 顺序**：原先它按 `%2` 自行 tick，会读物理推进
        /// **前**的位置，与制导/其他每物理步消费者错位 2s ≈ 5km（09-07 日志实证：同 tick 制导报
        /// 0.7km 即将命中、碰撞实测 2.6km，导弹真实航线从没穿过目标盒）。改为挂在物理推进之后，
        /// 所有每物理步消费者同 tick 同位，顺序依赖消除。
        /// 注：旧注释把组件顺序写成"A V M → SpaceGameComp → CombatManager"，与类型全名字母序不符
        /// （本组件 C 在前、S 在后）——正因为顺序不可指望，才改成由 SpaceGameComp 显式驱动。
        /// </summary>
        internal void OnPhysicsStepCompleted()
        {
            // 2026-12-11（A）：本步时长 = 上一步结束 tick → 本步结束 tick。旋转扫掠用它还原多圈转角
            //（四元数最小角把 720° 读成 0°；游戏内 Normal=2 s/步、Fast=8 s/步）。
            var spaceComp = GetSpaceGameComp();
            if (spaceComp != null)
            {
                double endTick = spaceComp.LastPhysicsStepTick;
                if (double.IsFinite(lastStepEndTick) && endTick > lastStepEndTick)
                    stepDurationSeconds = endTick - lastStepEndTick;
                lastStepEndTick = endTick;
            }
            int currentTick = Find.TickManager.TicksGame;
            bool chainReport = Prefs.DevMode;
            PerfProbe.CollisionStagesEnabled = chainReport && !PerfProbe.CollisionStagesForceOff;   // 子段钟只在 DevMode 开（生产零成本）；可强制关掉量生产口径
            int chainStep = 0;
            if (chainReport)
            {
                chainStep = chainSteps + 1;
                chainTotalStopwatch.Restart();
            }

            var combatGrid = GetCombatGrid();
            if (combatGrid != null)
                combatGrid.DrainEmptyCells();

#if DEBUG
            stageStopwatch.Restart();
#endif
            if (chainReport) chainSectionStopwatch.Restart();
            UpdateProjectiles();
            if (chainReport)
            {
                chainSectionStopwatch.Stop();
                RecordChain(0, chainSectionStopwatch.Elapsed.TotalMilliseconds, chainStep, currentTick);
            }
            // 射弹飞行状态探针：每 N tick 打印全部在飞射弹（验证出膛点/弹道/寿命）
            if (DebugProjectileProbeInterval > 0 && currentTick >= probeNextTick)
            {
                probeNextTick = currentTick + DebugProjectileProbeInterval;
                LogProjectileProbe();
            }
#if DEBUG
            stageStopwatch.Stop();
            projMsAccum += stageStopwatch.Elapsed.TotalMilliseconds;
            stageStopwatch.Restart();
#endif
            if (chainReport) chainSectionStopwatch.Restart();
            UpdateWeapons(currentTick);
            if (chainReport)
            {
                chainSectionStopwatch.Stop();
                RecordChain(1, chainSectionStopwatch.Elapsed.TotalMilliseconds, chainStep, currentTick);
            }
#if DEBUG
            stageStopwatch.Stop();
            weaponsMsAccum += stageStopwatch.Elapsed.TotalMilliseconds;
            stageStopwatch.Restart();
#endif
            if (chainReport) chainSectionStopwatch.Restart();
            SyncAllShipsToGrid();
            if (chainReport)
            {
                chainSectionStopwatch.Stop();
                RecordChain(2, chainSectionStopwatch.Elapsed.TotalMilliseconds, chainStep, currentTick);
            }
#if DEBUG
            stageStopwatch.Stop();
            syncMsAccum += stageStopwatch.Elapsed.TotalMilliseconds;
#endif

            collisionStopwatch.Restart();
            CheckShipCollisions();
            collisionStopwatch.Stop();
            collisionMsAccum += collisionStopwatch.Elapsed.TotalMilliseconds;
            collisionSamples++;
            if (chainReport)
                RecordChain(3, collisionStopwatch.Elapsed.TotalMilliseconds, chainStep, currentTick);
            ManageProjectileTimeScale();
            LogGridStats(currentTick);

            if (chainReport)
            {
                chainTotalStopwatch.Stop();
                double totalMs = chainTotalStopwatch.Elapsed.TotalMilliseconds;
                chainTotalAccumMs += totalMs;
                if (totalMs > chainTotalMaxMs)
                {
                    chainTotalMaxMs = totalMs;
                    chainTotalMaxStep = chainStep;
                    chainTotalMaxTick = currentTick;
                }
                chainSteps++;
                if (chainSteps >= ChainReportSteps)
                    LogChainCost();
            }
        }

        private void RecordChain(int slot, double ms, int step, int tick)
        {
            chainAccumMs[slot] += ms;
            if (ms > chainMaxMs[slot])
            {
                chainMaxMs[slot] = ms;
                chainMaxStep[slot] = step;
                chainMaxTick[slot] = tick;
            }
        }

        /// <summary>船-船链 300 步窗口读数（DevMode）：平均/最慢 + 四段分解。</summary>
        private void LogChainCost()
        {
            if (chainSteps <= 0) return;
            var sb = new StringBuilder(220);
            sb.Append("[碰撞链成本] 步数=").Append(chainSteps)
              .Append(System.Globalization.CultureInfo.CurrentCulture, $" 总 平均={(chainTotalAccumMs / chainSteps) * 1000.0:F1}µs 最慢={chainTotalMaxMs * 1000.0:F1}µs（第{chainTotalMaxStep}步/t={chainTotalMaxTick}）")
              .Append("｜射弹=").Append(ChainPart(0))
              .Append(" 武器=").Append(ChainPart(1))
              .Append(" 同步=").Append(ChainPart(2))
              .Append(" 船对=").Append(ChainPart(3))
              .Append(System.Globalization.CultureInfo.CurrentCulture, $"（平均/最慢 µs）｜船对最慢@第{chainMaxStep[3]}步/t={chainMaxTick[3]}");
            if (PerfProbe.CollisionStagesEnabled)
            {
                string stages = PerfProbe.CollisionStageReport();
                if (stages.Length > 0)
                    sb.Append("｜子段(平均/最慢 µs)：").Append(stages);
                sb.Append("｜候选=").Append(chainPairCandidates)
                  .Append(" 多格船=").Append(GetCombatGrid()?.DebugMultiCellShipCount() ?? -1);
                // 2026-11-01：配对循环拆账（只数不改）——原始格对 / 逐对过滤测试 / 产出。
                var pairGrid = GetCombatGrid();
                if (pairGrid != null)
                {
                    sb.Append(" 原始对=").Append(pairGrid.DebugRawCellPairCount())
                      .Append(" 格=").Append(pairGrid.DebugCellStats())
                      .Append(" 配对测试=").Append(pairGrid.DebugSweptChecks)
                      .Append(" 产出=").Append(pairGrid.DebugYieldedPairs);
                    pairGrid.ResetPairDebugCounters();
                }
                sb.Append("｜投影 事件=").Append(projectionEvents)
                  .Append(" 轮=").Append(projectionRoundsTotal).Append('/').Append(projectionRoundsMax)
                  .Append(" 重取=").Append(projectionManifoldFetches)
                  .Append(System.Globalization.CultureInfo.InvariantCulture, $" 末推max={projectionLastDepthMax * 1000.0:F2}mm")
                  .Append("｜AABB快=").Append(SpaceEntity.AabbFastHits)
                  .Append(" 慢=").Append(SpaceEntity.AabbSlowComputes)
                  .Append("｜混合盒=").Append(VoxelBoxHandledCount)
                  .Append(" 无网格回退=").Append(NoGridFallbackPairs)
                  .Append("｜精确窄相 节点=").Append(ExactNodeVisits)
                  .Append(" 对=").Append(ExactPartPairs);
                string counters = PerfProbe.CollisionCounterReport();
                if (counters.Length > 0)
                    sb.Append("｜窄相计数：").Append(counters);
                // GC 增量（g0/g1/g2 + 累计暂停时长）：判定重建尖峰是不是 GC 停顿。首次只记基线。
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                double pauseMs = GC.GetTotalPauseDuration().TotalMilliseconds;
                if (chainGcInit)
                {
                    sb.Append("｜GC回收=").Append(g0 - chainGc0).Append('/').Append(g1 - chainGc1)
                      .Append('/').Append(g2 - chainGc2)
                      .Append(System.Globalization.CultureInfo.InvariantCulture, $" 暂停={pauseMs - chainGcPauseMs:F1}ms");
                }
                chainGc0 = g0; chainGc1 = g1; chainGc2 = g2; chainGcPauseMs = pauseMs; chainGcInit = true;
                PerfProbe.ResetCollisionStages();
            }
            Log.Message(sb.ToString());

            chainPairCandidates = 0;
            projectionEvents = projectionRoundsTotal = projectionRoundsMax = projectionManifoldFetches = 0;
            projectionLastDepthMax = 0;
            SpaceEntity.ResetAabbCounters();
            VoxelBoxHandledCount = 0;
            NoGridFallbackPairs = 0;
            ExactNodeVisits = 0;
            ExactPartPairs = 0;
            chainSteps = 0;
            chainTotalAccumMs = 0; chainTotalMaxMs = 0; chainTotalMaxStep = 0; chainTotalMaxTick = 0;
            for (int i = 0; i < chainAccumMs.Length; i++)
            {
                chainAccumMs[i] = 0; chainMaxMs[i] = 0; chainMaxStep[i] = 0; chainMaxTick[i] = 0;
            }
        }

        private string ChainPart(int slot)
            => System.FormattableString.Invariant($"{(chainAccumMs[slot] / chainSteps) * 1000.0:F1}/{(chainMaxMs[slot]) * 1000.0:F1}");

        /// <summary>
        /// 射弹飞行状态探针：单行汇总全部在飞射弹的位置/速度/距生成点/寿命。
        /// 由 DebugProjectileProbeInterval 驱动（调试炮塔对射时观察出膛点→目标全弹道）。
        /// </summary>
        private void LogProjectileProbe()
        {
            if (activeProjectiles.Count == 0) return;
            var sb = new StringBuilder();
            sb.Append(System.Globalization.CultureInfo.CurrentCulture, $"[射弹探针] physicsTick={TimeScaleManager.GetPhysicsTickSafe():F1} 在飞={activeProjectiles.Count}");
            foreach (var p in activeProjectiles)
            {
                double flown = (p.position - p.spawnPosition).magnitude;
                sb.Append(System.Globalization.CultureInfo.CurrentCulture, $" | proj{p.id}(G{p.sourceGroupId}): pos=({p.position.x:F0},{p.position.y:F0},{p.position.z:F0}) v=({p.velocity.x:F0},{p.velocity.y:F0},{p.velocity.z:F0}) 速率={p.velocity.magnitude:F0}m/s 距生成点={flown:F0}m 飞行={p.totalFlightSeconds:F1}s 剩余={p.remainingLife:F1}s");
            }
            Log.Message(sb.ToString());
        }

        /// <summary>
        /// 射弹在飞 / 导弹处于 Attack 终末自动段时自动将时间流速降到 1/60（Combat 档），
        /// 导弹终末与射弹同级（2026-09-07 用户定稿）。将当前限制交给统一时间仲裁；
        /// 限制解除后由仲裁器恢复最新偏好，不积累降速或恢复命令。
        /// </summary>
        private void ManageProjectileTimeScale() => GetTimeScaleManager()?.RefreshConstraints();

        // ── 组件引用缓存（2026-09-10 性能第 5 条）：下列组件在每物理步 / 每弹 / 每对 上报，
        //    每次 Current.Game.GetComponent 都是组件表线性扫描，故按 Game 缓存（见 GameComponentRef）。──
        private readonly GameComponentRef<CombatGrid> combatGridRef = new();
        private readonly GameComponentRef<SpaceGameComp> spaceGameRef = new();
        private readonly GameComponentRef<TimeScaleManager> timeScaleRef = new();
        private readonly GameComponentRef<AutonomousVehicleManager> avmRef = new();
        private readonly GameComponentRef<BoardingManager> boardingRef = new();
        private readonly GameComponentRef<CelestialBodyManager> celestialRef = new();

        private CombatGrid GetCombatGrid() => combatGridRef.Get();
        private SpaceGameComp GetSpaceGameComp() => spaceGameRef.Get();
        private TimeScaleManager GetTimeScaleManager() => timeScaleRef.Get();
        private AutonomousVehicleManager GetAvm() => avmRef.Get();
        private BoardingManager GetBoardingManager() => boardingRef.Get();
        private CelestialBodyManager GetCelestialBodyManager() => celestialRef.Get();

        internal DVector3 GetGroupPos(SpaceEntityGroup group)
        {
            if (group.IsCircularOrbit)
                return group.GetCircularPositionAtTick(TimeScaleManager.GetPhysicsTickSafe());
            return group.CurrentOrbit.positionSystem.v;   // 批6 S3-3c：读带系字段
        }

        private void SyncAllShipsToGrid()
        {
            var combatGrid = GetCombatGrid();
            var spaceGame = GetSpaceGameComp();
            if (combatGrid == null || spaceGame == null) return;

            HashSet<int> aliveThisTick = aliveScratch;
            aliveThisTick.Clear();

            foreach (var group in spaceGame.GetAllGroups())
            {
                if (!group.IsActive || !group.IsCollidable) continue;

                int gid = group.GroupId;
                aliveThisTick.Add(gid);
                int shapeStamp = GroupShapeStamp(group, spaceGame);
                bool shapeChanged = !shipLastShapeStamps.TryGetValue(gid, out var oldShapeStamp)
                                    || oldShapeStamp != shapeStamp;
                shipLastShapeStamps[gid] = shapeStamp;
                long syncPosClock = PerfProbe.CollisionStageStart();
                DVector3 currentPos = GetGroupPos(group);
                PerfProbe.CollisionStageEnd(PerfProbe.ColStageSyncPos, syncPosClock);

                // 粗网格位置保鲜（定向能 raycast 8 大区块粗筛依赖）：圆轨船位置是解析函数，
                // 不顺手同步则粗网格永久停在入轨点；大区块 1000km、2 tick 移动 ~5km，跨格罕见 O(1)。
                long syncCoarseClock = PerfProbe.CollisionStageStart();
                spaceGame.SyncGroupToCoarseGrid(gid, currentPos);
                PerfProbe.CollisionStageEnd(PerfProbe.ColStageSyncCoarse, syncCoarseClock);

                if (shipPrevPositions.TryGetValue(gid, out var prevGroupPos)
                    && combatGrid.TryGetLastGroupBounds(gid, out var oldMin, out var oldMax, out var oldGridPos))
                {
                    DVector3 shift = prevGroupPos - oldGridPos;
                    shipPrevAabbs[gid] = (oldMin + shift, oldMax + shift);
                }
                else
                {
                    shipPrevAabbs.Remove(gid);
                    shipLastShapeStamps.Remove(gid);
                }

                if (!shipLastPositions.TryGetValue(gid, out var lastPos))
                {
                    combatGrid.AddShip(group);
                    shipPrevPositions.Remove(gid);
                    shipPrevAabbs.Remove(gid);
                }
                else
                {
                    // 扫掠膨胀盒：保留覆盖前的旧值作为"上一步位置"（供 CheckShipCollisions 并集检测）
                    shipPrevPositions[gid] = lastPos;
                    if (!lastPos.Equals(currentPos) || shapeChanged)
                        combatGrid.UpdateShipPosition(group, lastPos);
                    else
                        // 本步没动：把上一步跨格留下的扫掠格收缩回当前格（无待收缩时 O(1) 早退）
                        combatGrid.SettleSweptBox(group);
                }

                shipLastPositions[gid] = currentPos;
                // A（2026-12-11）：姿态历史 = (本步起始, 本步终点)。Sync 跑在本步碰撞之前，
                // 所以这里推进后 `Prev` 恰好是本步起始姿态。只在姿态变化时写（稳态非旋转组零写入）。
                DQuaternion rotationNow = group.CurrentOrbit.rotation;
                if (!shipStepRotations.TryGetValue(gid, out var rot))
                    shipStepRotations[gid] = (rotationNow, rotationNow);      // 新组：本步不扫
                else if (rot.Last != rotationNow || rot.Prev != rot.Last)
                    shipStepRotations[gid] = (rot.Last, rotationNow);        // 转到停也要把两值收敛
            }

            List<int>? toRemove = null;
            foreach (var gid in shipLastPositions.Keys)
            {
                if (!aliveThisTick.Contains(gid))
                {
                    if (toRemove == null) toRemove = new List<int>();
                    toRemove.Add(gid);
                }
            }
            if (toRemove != null)
            {
                foreach (var gid in toRemove)
                {
                    // 船销毁/失活：从细网格移除，防止覆盖格泄漏
                    var g = spaceGame.GetGroupById(gid);
                    if (g != null)
                        combatGrid.RemoveShip(g);
                    shipLastPositions.Remove(gid);
                    shipPrevPositions.Remove(gid);
                    shipPrevAabbs.Remove(gid);
                    shipStepRotations.Remove(gid);
                    shipLastShapeStamps.Remove(gid);
                }
            }
        }

        private void UpdateProjectiles()
        {
            var spaceGame = GetSpaceGameComp();
            var combatGrid = GetCombatGrid();
            if (spaceGame == null) return;

            for (int i = activeProjectiles.Count - 1; i >= 0; i--)
            {
                var proj = activeProjectiles[i];

                // deltaTime 用 physicsTick 差值（游戏世界秒，1 tick = 1 秒），与飞船物理同基准。
                // 射弹生成于任意 tick（可能非物理步），首次更新只走实际经过时间，避免射弹比
                // 目标（连续轨道运动）超前 1 物理步，否则相对弹道方向被扭曲、擦肩而过。
                // 战斗模式（1/60）下 physicsTick 差值与真实秒相等，行为不变；Normal/Fast 档位
                // 下射弹与飞船同速推进，不再出现射弹被船甩开 60 倍的问题。
                double physicsTickNow = TimeScaleManager.GetPhysicsTickSafe();
                if (!ResolveProjectileBirth(proj, physicsTickNow))
                {
                    combatGrid?.RemoveProjectile(proj);
                    spaceGame.UnregisterProjectileFromGrid(proj);
                    activeProjectiles.RemoveAt(i);
                    continue;
                }
                double deltaTime = physicsTickNow - proj.prevPhysicsTick;
                if (deltaTime <= 0.0) continue;
                // 物理严格基于 physicsTick：deltaTime = physicsTick 差值，不做任何截断。
                // 射弹位置 = spawnPos + velocity×Δt 是 physicsTick 的连续函数，配合渲染精确外推
                // 即得平滑轨迹；人为 clamp 步长反而造成物理点与渲染外推错位 → 折线。
                proj.prevUpdatePhysicsTick = proj.prevPhysicsTick; // 记录上一步（碰撞检测回退用，prevPhysicsTick 随后被覆盖）
                proj.prevPhysicsTick = physicsTickNow;

                proj.prevUpdateRealTick = proj.lastUpdateRealTick;
                proj.lastUpdateRealTick = Find.TickManager.TicksGame;

                // A2：引力射弹走"2 物理秒一段的三阶泰勒传播 + 段内插值"——
                // 引力（含递归取天体位置）每段只求一次，段内位置由多项式给出，
                // 仍是"每物理步一个精确位置"，扫掠碰撞检测的精度不受影响。
                if (proj.affectedByGravity)
                {
                    bool expired = proj.gravitySegment.Expired(physicsTickNow);
                    if (expired)
                    {
                        // 段起点时刻必须是**当前状态所在的时刻**（= 上一步更新时间），不能是 physicsTickNow：
                        // 否则求值时 t = physicsTickNow − baseTick = 0 → 这一步位置不推进，每段丢一步运动。
                        // 实测：Combat 档（2s 段 = 120 步）偏 0.83%，Normal 档（2 步）偏 33% —— 2026-09-14 ㉔ 探针抓到。
                        BuildGravitySegment(proj, proj.prevUpdatePhysicsTick);
                    }

                    proj.BeginStep();
                    proj.ApplyGravitySegment(physicsTickNow);
                    proj.AdvanceLife(deltaTime);

                    if (PerfProbe.Enabled)
                    {
                        proj.gravitySteps++;
                        if (expired) proj.gravityRebuilds++;
                        PerfProbe.NoteProjectileStep(proj.id, proj.gravityRebuilds,
                            proj.totalFlightSeconds, ProjectileGravitySegmentSeconds, expired);
                        // 定量值判据：与"生成时的直线"相比的实际弯曲量 vs ½·|a|·t²
                        PerfProbe.NoteFreeFlightBend(proj.id, proj.isWarhead, proj.totalFlightSeconds,
                            proj.spawnPosition.v, proj.spawnVelocity.v, proj.position.v,
                            proj.gravitySegment.acc.magnitude);
                    }
                }
                else
                {
                    proj.UpdatePosition(deltaTime);
                }

                if (!proj.IsAlive())
                {
                    // ── 调试日志：超时脱靶汇总（验证时间基准 B1 与提前量 A1）──
                    double flightDist = (proj.position - proj.spawnPosition).magnitude;
                    if (DebugDetailedCombat)
                    {
                        Log.Message($"[射弹脱靶] proj={proj.id} 超时销毁 | 生成=({proj.spawnPosition.x:F0},{proj.spawnPosition.y:F0},{proj.spawnPosition.z:F0}) 终点=({proj.position.x:F0},{proj.position.y:F0},{proj.position.z:F0}) 飞行距离={flightDist:F0}m 累计游戏秒={proj.totalFlightSeconds:F2}s 平均速度={(proj.totalFlightSeconds > 0.001 ? flightDist / proj.totalFlightSeconds : 0.0):F0}m/s 末速={proj.velocity.magnitude:F0}m/s physicsTick={TimeScaleManager.GetPhysicsTickSafe():F1}");
                    }
                    combatGrid?.RemoveProjectile(proj);
                    spaceGame.UnregisterProjectileFromGrid(proj);
                    activeProjectiles.RemoveAt(i);
#if DEBUG
                    projDestroyedTotal++;
#endif
                    continue;
                }

                if (combatGrid != null)
                {
                    combatGrid.UpdateProjectileCell(proj, proj.prevPosition.v, proj.position.v);
                }

                CheckProjectileCollision(proj, spaceGame);
            }
        }

        /// <summary>引力射弹的传播段长（物理秒）。用户 2026-09-14 定调：不要算得太勤。</summary>
        private const double ProjectileGravitySegmentSeconds = 2.0;

        private readonly List<GravitySource> projectileGravityScratch = new();

        /// <summary>
        /// 以当前位置/速度为段起点重开一段引力传播（A2）。
        /// 位置/速度取自当前位置 → 段间连续无跳变；引力取**该行星系全部天体**（A0 的场，
        /// 与飞船/导弹同源），因此弹头与弹群吃同一套引力、不存在"弹头绕地球弯而弹群不弯"的几何错位。
        /// </summary>
        private void BuildGravitySegment(ProjectileInstance proj, double physicsTick)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (mgr == null)
            {
                proj.gravitySegment.Rebuild(proj.position.v, proj.velocity.v,
                    DVector3.zero, DVector3.zero, physicsTick, ProjectileGravitySegmentSeconds);
                return;
            }

            // systemBodyId = 参考帧天体（根行星/恒星）= 系统标识 → 取该系全部天体
            mgr.CollectSystemSources(proj.systemBodyId, physicsTick, projectileGravityScratch);
            NBodyIntegrator.FieldAccelJerk(proj.position.v, proj.velocity.v, projectileGravityScratch,
                out var acc, out var jerk);

            if (PerfProbe.Enabled && acc.magnitude > 1e-9)
            {
                // 探针（A2）：|a| / 主导项（μ/r² 最大值）+ "指向行星中心"余弦 —— 旧实现此处是 ~100× 主导项的伪值，
                // 修正后应 ≈1× 主导项（近地即行星真实引力 ~8 m/s² 量级）。
                double dominant = 0.0;
                for (int i = 0; i < projectileGravityScratch.Count; i++)
                {
                    var s = projectileGravityScratch[i];
                    double dSq = (s.position - proj.position.v).sqrMagnitude;
                    if (dSq < 0.01) continue;
                    double term = s.mu / dSq;
                    if (term > dominant) dominant = term;
                }

                DVector3 toCenter = -proj.position.v;
                double cos = toCenter.magnitude > 1.0
                    ? DVector3.Dot(acc.normalized, toCenter.normalized)
                    : 0.0;
                double ratio = dominant > 1e-12 ? acc.magnitude / dominant : 0.0;

                PerfProbe.NoteWarheadSegment(acc.magnitude, cos, ratio);
            }

            proj.gravitySegment.Rebuild(proj.position.v, proj.velocity.v, acc, jerk,
                physicsTick, ProjectileGravitySegmentSeconds);
        }

        private void CheckProjectileCollision(ProjectileInstance proj, SpaceGameComp spaceGame)
        {
            if (proj.shot != null) { CheckConfiguredProjectile(proj, spaceGame); return; }
            var combatGrid = GetCombatGrid();
            if (combatGrid == null) return;

            DVector3 startPos = proj.prevPosition.v;
            DVector3 endPos = proj.position.v;

            // 起点格必须用 prev 位置（射弹移动前的格），不能用 proj.fineCx——
            // 它已被 UpdateProjectileCell 更新为新格，会导致旧格（含目标船）漏检。
            var startCell = CombatGrid.WorldToFineCell(startPos);
            combatGrid.GetShipsNearProjectile(proj.systemBodyId, startCell, startPos, endPos,
                out var nextCell, projectileQueryResults);

            foreach (var group in projectileQueryResults)
            {
                if (!group.IsActive || !group.IsCollidable) continue;
                if (group.physicsBirthTick >= TimeScaleManager.GetPhysicsTickSafe()) continue;
                if (group.GroupId == proj.sourceGroupId) continue;

                // 命中诊断：射弹接近目标但未命中时，打印一次关键数据定位漏检
                if (!hitDiagnosticLogged.Contains(proj.id))
                {
                    DVector3 gPos = GetGroupPos(group);
                    double dist = (gPos - proj.position.v).magnitude;
                    if (dist < 800.0)
                    {
                        hitDiagnosticLogged.Add(proj.id);
                        if (DebugDetailedCombat)
                        {
                            Log.Message($"[命中诊断] proj={proj.id} group={group.GroupId} 查询数={projectileQueryResults.Count} TicksGame={Find.TickManager.TicksGame} physicsTick={TimeScaleManager.GetPhysicsTickSafe():F0} 距离={dist:F0}m | 线段({proj.prevPosition.x:F0},{proj.prevPosition.z:F0})->({proj.position.x:F0},{proj.position.z:F0}) | 目标=({gPos.x:F0},{gPos.z:F0}) | 射弹速=({proj.velocity.x:F0},{proj.velocity.y:F0},{proj.velocity.z:F0})");
                        }
                    }
                }

                bool hit = CheckSegmentGroupHit(proj, group);
                if (hit)
                {
                    combatGrid.RemoveProjectile(proj);
                    spaceGame.UnregisterProjectileFromGrid(proj);
                    activeProjectiles.Remove(proj);
                    break;
                }
            }

            proj.fineCx = nextCell.cx;
            proj.fineCy = nextCell.cy;
            proj.fineCz = nextCell.cz;
        }

        /// <summary>
        /// **在实体 AABB 内选最近命中的 part**（多 part 命中链，批 3；局部系 slab）。
        /// 线段 = 盒内区间 `boxEntry → boxEntry + dir*maxDist`；`t` 为归一化参数（0..1），微负取 0。
        /// 多件重叠时取最小进入参数（先撞到的那件）；全部未命中 ⇒ false（AABB 命中但零件缝里穿过）。
        /// 调用方负责把 `partEnterT * maxDist` 换成命中点；图内映射只对 `linkedMapId >= 0` 的挂图件做。
        ///
        /// **2026-10-30 用户裁定：射弹跳过残骸** —— 已毁件（`isDestroyed`）不参与选件，
        /// 子弹穿过残骸、打后面还活着的件；整船全成残骸 ⇒ 返回 false（弹丸不被残骸吃掉）。
        /// 残骸**仍参与**包围盒 / 船-船碰撞 / 爆炸（那几条语义不变）。
        /// </summary>
        internal static bool TryPickHitPart(SpaceEntity entity, DVector3 boxEntry, DVector3 dirShip, double maxDistShip,
            out int partIndex, out SpacePart hitPart, out double partEnterT)
        {
            partIndex = -1;
            hitPart = null!;                 // null!：调用方只在返回 true 时使用（N2 可空族家规）
            partEnterT = double.MaxValue;
            if (!(maxDistShip > 0.0)) return false;

            // 2026-11-29：实体局部线段的逐件 slab 收口到 `TryFindNearestPart`（与三条命中路径同一实现）。
            // 调用方给的已经是**实体局部**线段（`part.positionShip` 所在系），这里不再做任何坐标合成。
            DVector3 end = boxEntry + dirShip * maxDistShip;
            if (!TryFindNearestPart(entity, boxEntry, end, skipDestroyed: true, out var nearest))
                return false;
            partIndex = nearest.PartIndex;
            hitPart = nearest.Part;
            partEnterT = nearest.TEntry < 0.0 ? 0.0 : nearest.TEntry;
            return true;
        }

        private bool CheckSegmentGroupHit(ProjectileInstance proj, SpaceEntityGroup group)
        {
            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null) return false;

            double physicsTick = TimeScaleManager.GetPhysicsTickSafe();

            // 目标参考系碰撞检测：射弹与目标同轨高速飞行，绝对坐标系中检测采样间隔内
            // 目标 AABB 相对射弹线段快速掠过（高速弹隧穿，3000m/s 下 2tick 相对位移
            // 100m > AABB 直径 50m，线段两端都在 AABB 外）。
            // 转为目标参考系：目标静止、射弹以相对速度逼近，线段稳定穿过 AABB。
            DVector3 groupPos = GetGroupPos(group);
            // 目标"上一步"位置：用射弹上一步 physicsTick（prevUpdatePhysicsTick）回退 dt，
            // 圆轨用解析函数，非圆轨用当前速度×dt 线性回退。
            // 注意：不能直接用 proj.prevPhysicsTick（在 UpdateProjectiles 中已被覆盖为当前值，
            // dt 恒为 0 导致参考系退化、相对位移算成纯射弹世界位移）。
            double dtPhysics = physicsTick - proj.prevUpdatePhysicsTick;
            DVector3 groupPosPrev = group.IsCircularOrbit
                ? group.GetCircularPositionAtTick(physicsTick - dtPhysics)
                : group.CurrentOrbit.positionSystem.v - group.CurrentOrbit.velocitySystem.v * dtPhysics;
            // 2026-11-29（次生影响批）：世界线段 + 两个组位置 + 组姿态 —— 唯一坐标系口在
            // `WorldSegmentToEntityLocal`（`entity.Position` 是组体系量、`entity.Rotation` 是系统系量）。
            DVector3 segStart = proj.prevPosition.v;
            DVector3 segEnd = proj.position.v;
            DVector3 dirSystem = segEnd - segStart;
            double segmentLength = dirSystem.magnitude;
            DQuaternion groupRot = PartGeometry.EffectiveRotation(group.CurrentOrbit.rotation);

            // 防御：相对参考系中无有效位移（射弹生成与首次检测同 tick、或与目标相对静止）时，
            // 零方向线段会让 slab 检测恒命中（tEntry=-Inf tExit=Inf）→ 射弹误判命中任意 group。
            // 跳过本次检测，射弹继续飞行，下一物理步相对位移恢复后再正常判定。
            if (segmentLength < 0.5)
                return false;

#if DEBUG
            // 命中逐步诊断：仅在射弹已触发[命中诊断]（接近目标）后打印，定位检测在哪一步失败
            bool verboseHit = hitDiagnosticLogged.Contains(proj.id);
            if (verboseHit)
                Log.Message($"[命中调试] proj={proj.id} group={group.GroupId} | groupPos=({groupPos.x:F0},{groupPos.y:F0},{groupPos.z:F0}) groupPosPrev=({groupPosPrev.x:F0},{groupPosPrev.y:F0},{groupPosPrev.z:F0}) | start=({segStart.x:F0},{segStart.y:F0},{segStart.z:F0}) end=({segEnd.x:F0},{segEnd.y:F0},{segEnd.z:F0}) | segLen={segmentLength:F0}m 射弹速=({proj.velocity.x:F0},{proj.velocity.y:F0},{proj.velocity.z:F0})");
#endif

            // B1：命中拦截时**不在 foreach 内改 group.entityIds**——只记录，摘除/引爆延后到循环外。
            // 原实现靠"改完立即 return"侥幸安全（HashSet 枚举器只在 MoveNext 校验 version），
            // 后续谁在 return 前补一句逻辑就会抛 InvalidOperationException。
            AutonomousVehicleManager.VehicleRecord? interceptedRec = null;
            int interceptedEntityId = -1;
            DVector3 interceptedHitCenter = DVector3.zero;

            foreach (int entityId in group.GetEntityIds())
            {
                var entity = spaceGame.GetEntityById(entityId);
                if (entity == null || !entity.IsCollidable) continue;

                // 射弹线段 → **实体局部系**（唯一收口）：`entity.Position` 是组体系偏移、`entity.Rotation`
                // 是系统系姿态 ⇒ 先过组旋转逆、再减实体偏移、再乘"实体相对组旋转"的逆。
                // （旧写法把 entity.Position 当系统系直接减、把 entity.Rotation 当组体系用 ⇒ 多实体船必偏。）
                WorldSegmentToEntityLocal(segStart, segEnd, groupPosPrev, groupPos, groupRot, entity,
                    out DVector3 startShip, out DVector3 endShip);
                double entitySegLength = (endShip - startShip).magnitude;

                // 粗筛盒 = **体坐标系局部包围盒**（含 part 偏移）。旧写法 `±AabbHalfSize` 的盒心恒在
                // 实体原点 ⇒ 零件整体偏在一侧时会整件漏掉（2026-11-29 一并收口）。
                entity.GetLocalBounds(out DVector3 min, out DVector3 max);
                if (!CombatGrid.RaySlabIntersection(startShip, endShip, min, max,
                        out double tEntry, out double tExit, out _))
                {
#if DEBUG
                    if (verboseHit)
                        Log.Message($"[命中调试] slab MISS tEntry={tEntry:F3} tExit={tExit:F3}");
#endif
                    continue;
                }

                // 拦截引爆（§10）：目标实体所属 group 是导弹（manager 反查，K9）→ 命中即就地引爆弹头
                // AoE（无阵营过滤，误伤玩法成立）。统一单枚路径（2026-09-08 双路径统一）：只引爆被
                // slab 命中的这枚实体（爆心 = 该实体世界位 = 单实体时即组原位，语义与原整群引爆一致），
                // 实体离群走 AVM.RemoveMissileEntity 出口（燃料随实体、无记账）；组空 → 注销+销毁。
                // 射弹路径内 DestroyGroup 安全（此处不在 EnumerateShipPairs 迭代中）。
                var interceptMgr = GetAvm();
                var missileRec = interceptMgr?.GetRecord(group.GroupId);
                if (missileRec != null)
                {
                    Log.Message($"[导弹拦截] proj={proj.id} 击毁导弹G{group.GroupId} 单枚E{entityId} → 就地引爆");
                    interceptedRec = missileRec;
                    interceptedEntityId = entityId;
                    interceptedHitCenter = PartWorld.EntityWorldPos(groupPos, groupRot, entity); // 命中实体世界位（爆心）
                    double interceptT = Math.Max(0, tEntry);
                    DVector3 contact = startShip + (endShip - startShip) * interceptT;
                    RecordProjectileContact(proj, group, entity, LerpSegment(segStart, segEnd, interceptT), contact);
                    break;   // 摘除/引爆在循环外执行（见方法尾部）
                }

#if DEBUG
                if (verboseHit)
                    Log.Message($"[命中调试] slab HIT tEntry={tEntry:F3} tExit={tExit:F3}");
#endif

                // 命中详情（详细日志，Release 下亦生效）：slab 进入/出射参数 + 射弹-目标几何
                if (DebugDetailedCombat)
                {
                    Log.Message($"[命中详情] proj={proj.id}(G{proj.sourceGroupId})→G{group.GroupId} slab HIT tEntry={tEntry:F3} tExit={tExit:F3} 线段长={segmentLength:F0}m 射弹速=({proj.velocity.x:F0},{proj.velocity.y:F0},{proj.velocity.z:F0})m/s 目标pos=({groupPos.x:F0},{groupPos.y:F0},{groupPos.z:F0})");
                }

                // Entity AABB 被命中，检查 Part 级碰撞（多 part：**逐件 slab，取世界线上最近的进入参数**）。
                // 线段 = 整个射弹步（实体局部系）；part 几何走共享 `TraceEntityParts`，与射击/激光路径同源。
                if (entity.Parts.Count > 0 && entitySegLength > 0.001)
                {
                    DVector3 entryPoint = startShip + (endShip - startShip) * tEntry;
#if DEBUG
                    DVector3 dirShip = (endShip - startShip) / entitySegLength;
#endif
                    bool partHit = TryFindNearestPart(entity, startShip, endShip, skipDestroyed: true, out var nearest);
                    double partEnterT = nearest.TEntry < 0.0 ? 0.0 : nearest.TEntry;
#if DEBUG
                    if (verboseHit)
                        Log.Message($"[命中调试] PartSlab origin=({entryPoint.x:F0},{entryPoint.y:F0},{entryPoint.z:F0}) dir=({dirShip.x:F3},{dirShip.y:F3},{dirShip.z:F3}) partHit={partHit} t={partEnterT:F3}");
#endif
                    if (partHit)
                    {
                        var hitPart = nearest.Part;
                        int firstHitPartIndex = nearest.PartIndex;
                        var firstHitT = partEnterT;

                        // 2026-11-30 Map 体素：命中格 → 该格建筑吃伤害；Mappart 不吃 part HP。
                        if (nearest.IsVoxel)
                        {
                            DVector3 cellCenterShip = MappartVoxelRegistry.CellCenterEntityLocal(
                                hitPart, nearest.MapId, nearest.VoxelX, nearest.VoxelY, nearest.VoxelZ);
                            DVector3 cellPoint = LerpSegment(segStart, segEnd, partEnterT);
                            Map? voxelMap = SpaceMapGenerator.FindPocketMap(nearest.MapId);
                            bool hitBuilding = false;
                            if (voxelMap != null)
                            {
                                if (MappartVoxelRegistry.TryGetBuildingAt(nearest.MapId, nearest.VoxelX, nearest.VoxelZ,
                                        out var building))
                                {
                                    hitBuilding = true;
                                    building.TakeDamage(new DamageInfo(DamageDefOf.Bullet, proj.damage, proj.armorPenetration));
                                }
                                if (proj.isWarhead)
                                    SpawnMapWarheadBlast(voxelMap, cellCenterShip, proj.mapBlastRadiusCells, proj.blastCenterDamage);
                            }
                            lastHitPosition = cellPoint;
                            lastHitGroupId = group.GroupId;
                            lastHitTick = Find.TickManager.TicksGame;
                            lastHitWeaponType = proj.weaponDef?.weaponType ?? WeaponType.Projectile;
                            if (DebugDetailedCombat)
                            {
                                Log.Message($"[命中体素] proj={proj.id}→G{group.GroupId} E{entityId} Part[{firstHitPartIndex}] " +
                                            $"cell=({nearest.VoxelX},{nearest.VoxelY},{nearest.VoxelZ}) layer={nearest.VoxelY + 1} " +
                                            $"t={partEnterT:F3} 建筑={(hitBuilding ? "命中" : "地板/屋顶(无伤害)")} map={nearest.MapId}");
                            }
                            RecordProjectileContact(proj, group, entity, cellPoint, cellCenterShip);
                            return true;
                        }

                        DVector3 entityPosSystem = PartWorld.EntityWorldPos(groupPos, groupRot, entity);
                        lastHitPosition = proj.position.v;
                        lastHitGroupId = group.GroupId;
                        lastHitTick = Find.TickManager.TicksGame;
                        lastHitWeaponType = proj.weaponDef?.weaponType ?? WeaponType.Projectile;
                        if (DebugDetailedCombat)
                        {
                            Log.Message($"[命中Part!] Tick={lastHitTick} 射弹{proj.id}→Group{group.GroupId} Entity{entityId} Part[{firstHitPartIndex}]\"{hitPart.defName}\" hitT={firstHitT:F3} PartHP={hitPart.hp:F0} 穿透={proj.armorPenetration:F1} 装甲={hitPart.ArmorValue:F1} 飞行秒={proj.totalFlightSeconds:F2} EntityPos=({entityPosSystem.x:F0},{entityPosSystem.y:F0},{entityPosSystem.z:F0}) PartPosShip=({hitPart.positionShip.x:F0},{hitPart.positionShip.y:F0},{hitPart.positionShip.z:F0}) PartSize=({hitPart.boundsSizeShip.x:F0},{hitPart.boundsSizeShip.y:F0},{hitPart.boundsSizeShip.z:F0})");
                        }
                        // 应用伤害（§11.2 双通道：结构走装甲、维护不吃装甲；走组件回调 OnDamaged/OnDestroyed）
                        hitPart.ApplyProjectileDamage(proj.damage, proj.armorPenetration);
                        if (hitPart.isDestroyed)
                        {
                            entity.MarkPartDestroyed(hitPart.partId);
                            if (DebugDetailedCombat)
                            {
                                Log.Message($"[Part摧毁] Entity{entityId} Part[{firstHitPartIndex}]\"{hitPart.defName}\" 已被摧毁");
                            }
                        }

                        // 命中点（世界 + 实体局部）：`partEnterT` 是**整条世界线段**的归一化参数
                        // （与配置化射击路径同口径 ⇒ 两条路径的 PointSystem 逐位可比）。
                        DVector3 hitPointSystem = LerpSegment(segStart, segEnd, partEnterT);
                        DVector3 hitShip = startShip + (endShip - startShip) * partEnterT;
                        // B6：按**命中 part 的 linkedMapId** 选图（多舱室船可能挂多图；不再用实体主图）。
                        if (hitPart.linkedMapId >= 0)
                        {
                            Map targetMap = SpaceMapGenerator.FindPocketMap(hitPart.linkedMapId);
                            if (targetMap != null)
                            {
                                if (DebugDetailedCombat)
                                {
                                    DVector3 penDir = hitShip - entryPoint;
                                    Log.Message($"[命中详情] proj={proj.id}→G{group.GroupId} Entity{entityId} partT={partEnterT:F3} 船壳入口局部=({entryPoint.x:F1},{entryPoint.y:F1},{entryPoint.z:F1}) 命中局部=({hitShip.x:F1},{hitShip.y:F1},{hitShip.z:F1})m 贯穿长度={penDir.magnitude:F1}m 贯穿方向=({penDir.x / Math.Max(penDir.magnitude, 0.001):F3},{penDir.y / Math.Max(penDir.magnitude, 0.001):F3},{penDir.z / Math.Max(penDir.magnitude, 0.001):F3})");
                                }
                                SpawnPenetrationMote(entity, targetMap, hitShip);
                                // 弹头 Map 范围爆炸（§10 收尾，2026-09-07）：以命中映射格为心在目标地图上
                                // 做范围爆炸（条件：命中处地板不是"太空"，SpawnMapWarheadBlast 内部判定）——
                                // 3D AoE（HandleWarheadImpact）的 Map 对应物；太空 Pocket Map GenExplosion NRE → 自实现。
                                if (proj.isWarhead)
                                    SpawnMapWarheadBlast(targetMap, hitShip, proj.mapBlastRadiusCells, proj.blastCenterDamage);
                            }
                        }

                        // 弹头命中结算（§10）：part 大额直扣（上方 ApplyDamage）+ F3 Map 落点（上方 mote）
                        // 已走现链；弹头额外在**精确命中点**触发 3D AoE 爆炸（2026-09-07 修：
                        // 原用 proj.position（步末点）作爆炸中心——高速弹头一步穿 ~3.4km，
                        // 偏深超出 AoE 半径导致 damaged=0）。（命中即移除，外层处理。）
                        if (proj.isWarhead)
                            HandleWarheadImpact(proj, group, hitPointSystem, entityId);
                        RecordProjectileContact(proj, group, entity, hitPointSystem, hitShip);
                        return true;
                    }
                }
                else
                {
                    // 无 Part 数据，回退为 Entity AABB 命中即算
                    lastHitPosition = proj.position.v;
                    lastHitGroupId = group.GroupId;
                    lastHitTick = Find.TickManager.TicksGame;
                    lastHitWeaponType = proj.weaponDef?.weaponType ?? WeaponType.Projectile;
                    if (DebugDetailedCombat)
                    {
                        Log.Message($"[命中!] 射弹击中 Entity {entityId} (Group {group.GroupId}) 位置({groupPos.x:F0},{groupPos.y:F0},{groupPos.z:F0})");
                    }
                    double fallbackT = Math.Max(0, tEntry);
                    DVector3 contact = startShip + (endShip - startShip) * fallbackT;
                    DVector3 fallbackPoint = LerpSegment(segStart, segEnd, fallbackT);
                    if (proj.isWarhead)
                        HandleWarheadImpact(proj, group, fallbackPoint, entityId);
                    RecordProjectileContact(proj, group, entity, fallbackPoint, contact);
                    return true;
                }
            }

            // B1：拦截引爆延后到循环外（A 2026-09-09 定稿的"先摘除后引爆"顺序在此保持；
            // B：引爆带 excludeGroupId=本组，成员死亡爆炸不扰动残组）
            if (interceptedRec != null)
            {
                var interceptMgr = GetAvm();
                bool groupEmpty = interceptMgr.RemoveMissileEntity(interceptedRec, interceptedEntityId, "拦截");
                ExplodeMissileEntityAt(group, interceptedRec, interceptedHitCenter, spaceGame, group.GroupId, interceptedEntityId);
                if (groupEmpty)
                {
                    interceptMgr.UnregisterGroup(group.GroupId);
                    spaceGame.DestroyGroup(group.GroupId, "战斗中损毁（射弹/接触）");
                }
                return true;
            }

            return false;
        }

        // ════════════════════════════════════════════════════
        //  船-船碰撞（多格注册 + 速度分层：撞击等效 / 真爆炸）
        // ════════════════════════════════════════════════════

        private void CheckShipCollisions()
        {
            var spaceGame = GetSpaceGameComp();
            var combatGrid = GetCombatGrid();
            if (spaceGame == null || combatGrid == null) return;

            // #2：epoch 推进（缓存对象跨 tick 复用；每 600 步清一次已死/久未用的组，防字典无界增长）
            collisionCacheEpoch++;
            if (collisionCacheEpoch >= collisionCachePruneAt)
            {
                PruneCollisionCache(spaceGame);
                collisionCachePruneAt = collisionCacheEpoch + 600;
            }

            // 转化交接待销毁导弹群：统一在 pair 循环外执行（EnumerateShipPairs 是字典懒迭代器，
            // 迭代体内 DestroyGroup 会并发修改抛异常）。HashSet 防同一导弹本 tick 与多个目标接触时重复转化。
            var destroyedMissiles = destroyedMissilesScratch;
            if (PerfProbe.Enabled) PerfProbe.DestroyedLeftoverReport(destroyedMissiles.Count); // 探针：上一步遗留项数（>0 即复用生效）
            destroyedMissiles.Clear(); // 第 4 条：字段复用，步首清空（早退分支不消费，无需清理）
            // 导弹识别管理器：pair 循环外取一次（GetComponent 线性查组件表，不能每对被拒 pair 都调）
            var missileMgr = GetAvm();
            // 2026-11-01（配对循环体）：物理 tick 在一轮配对内不变，提到循环外，省每对 2 次查询。
            double physicsTick = TimeScaleManager.GetPhysicsTickSafe();
            // 同一 `a` 在 SAP 内层会连续配多个 `b`：复用 a 的组缓存（命中前先验 epoch，失效则重取）。
            SpaceEntityGroup? lastPairA = null;
            GroupCollisionCache? lastPairACache = null;

            long colPairClock = PerfProbe.CollisionStageStart();
            foreach (var (a, b) in combatGrid.EnumerateShipPairs())
            {
                if (!a.IsActive || !b.IsActive || !a.IsCollidable || !b.IsCollidable) continue;
                if (a.physicsBirthTick >= physicsTick || b.physicsBirthTick >= physicsTick) continue;
                if (a.GroupId == b.GroupId) continue;

                // 2026-11-29（性能）：**贴靠静置对休眠**。放在所有几何之前——一对已经"贴着且不动"的船，
                // 上一步走完整条链也没事可做；这一步先做 O(1) 校验就跳过（实测 4–5 µs/步 → ~0.15 µs）。
                // 四道闸门见 `TrySleepRestingPair`；导弹对/接舷单位/验收采集一律不休眠。
                if (RestingPairSleepEnabled
                    && TrySleepRestingPair(a, b, missileMgr, GetBoardingManager()))
                    continue;

                // P49 读数（只量不改）：到这里才算"候选对"（前面两个 continue 是枚举器层面的粗筛）
                if (PerfProbe.Enabled) PerfProbe.PairCandidates++;
                if (PerfProbe.CollisionStagesEnabled) chainPairCandidates++;

                // 枚举对诊断：确认 G1/G2/G3 是否被枚举到（限频）
                if (DebugDetailedCollision && Find.TickManager.TicksGame >= detailPairNextTick)
                {
                    detailPairNextTick = Find.TickManager.TicksGame + 30;
                    DVector3 pa0 = GetGroupPos(a);
                    DVector3 pb0 = GetGroupPos(b);
                    Log.Message($"[碰撞枚举] t={Find.TickManager.TicksGame} 对 G{a.GroupId}-G{b.GroupId} 距离={(pb0 - pa0).magnitude:F1}m");
                }

                // #2 组级缓存：每组本 tick 只算一次（位置/球半径/当前盒/上一步盒），每对直接复用
                long colCacheClock = PerfProbe.CollisionStageStart();
                var ca = ReferenceEquals(a, lastPairA) && lastPairACache != null
                         && lastPairACache.epoch == collisionCacheEpoch
                    ? lastPairACache
                    : GetOrBuildCollisionCache(a, spaceGame);
                if (!ReferenceEquals(a, lastPairA) || !ReferenceEquals(ca, lastPairACache))
                {
                    lastPairA = a;
                    lastPairACache = ca;
                }
                var cb = GetOrBuildCollisionCache(b, spaceGame);
                PerfProbe.CollisionStageEnd(PerfProbe.ColStageCache, colCacheClock);
                DVector3 pa = ca.pos;
                DVector3 pb = cb.pos;

                // 球包围快筛（导弹参与的对豁免——09-07 日志实证根因）：步末距离判据在
                // "相对步长 > 球区跨度"时失效：导弹整步从目标一侧穿到另一侧（0.7km/接近率479，
                // 单步相对位移 958m > 目标球区 ±57m），步末已在另一侧 209m → 误拒 → 扫掠/段级
                // 复核全部没机会执行（收敛直撞线零碰撞）。导弹对改由下方段级时间对齐复核权威判定。
                // 当前实际盒（curOverlap 判定与分离量的基准）
                DVector3 curAMin = ca.curMin, curAMax = ca.curMax;
                DVector3 curBMin = cb.curMin, curBMax = cb.curMax;

                // **相对**扫掠盒（2026-10-17 关键修）：只把 B 的盒沿**相对位移**扩展（A 固定在当前），
                // 而不是"当前 ∪ 上一步"的绝对并集。绝对并集会把两船的共同轨道/自由落体运动
                // （一步几 km）算成重叠 ⇒ 共轨/同落体船假 tunneling（日志实测：G1/G2 每一步
                // 扫掠盒都重叠、当前盒不重叠 ⇒ 只停位置不反速度 ⇒ 用户看到的"一段段靠近又远离"）。
                DVector3 prevPa = ca.hasPrev ? ca.prevPos : pa;
                DVector3 prevPb = cb.hasPrev ? cb.prevPos : pb;
                DVector3 relStart = prevPb - prevPa;
                DVector3 relEnd = pb - pa;
                DVector3 relDelta = relEnd - relStart;

                // 球快筛必须看**本步相对路径到原点的最近距离**，不能只看步末距离：
                // 10 km/s 一步跨 20 km，步末已在另一侧 19.2 km 外 ⇒ 旧判据把真实穿越整对拒掉
                // （2026-10-19 日志实证：G1/G2 从 800m 直接跳到 19200m 并继续远离，无爆炸）。
                double rr = ca.radius + cb.radius;
                long colSphereClock = PerfProbe.CollisionStageStart();
                bool sphereHit = SegmentHitsSphere(relStart, relEnd, rr * rr);
                PerfProbe.CollisionStageEnd(PerfProbe.ColStageSphere, colSphereClock);
                if (!sphereHit)
                {
                    bool anyMissile = missileMgr != null
                        && (missileMgr.GetRecord(a.GroupId) != null || missileMgr.GetRecord(b.GroupId) != null);
                    if (!anyMissile) continue;
                }
                long colSweepClock = PerfProbe.CollisionStageStart();
                DVector3 aMin = new DVector3(
                    Math.Min(curAMin.x - pa.x, ca.prevMin.x - prevPa.x),
                    Math.Min(curAMin.y - pa.y, ca.prevMin.y - prevPa.y),
                    Math.Min(curAMin.z - pa.z, ca.prevMin.z - prevPa.z));
                DVector3 aMax = new DVector3(
                    Math.Max(curAMax.x - pa.x, ca.prevMax.x - prevPa.x),
                    Math.Max(curAMax.y - pa.y, ca.prevMax.y - prevPa.y),
                    Math.Max(curAMax.z - pa.z, ca.prevMax.z - prevPa.z));
                // B：当前终点 + 当前几何在上一步相对位 + 上一步真实几何/朝向。
                DVector3 bMin = new DVector3(
                    Math.Min(Math.Min(curBMin.x - pa.x, curBMin.x - pa.x - relDelta.x), cb.prevMin.x - prevPa.x),
                    Math.Min(Math.Min(curBMin.y - pa.y, curBMin.y - pa.y - relDelta.y), cb.prevMin.y - prevPa.y),
                    Math.Min(Math.Min(curBMin.z - pa.z, curBMin.z - pa.z - relDelta.z), cb.prevMin.z - prevPa.z));
                DVector3 bMax = new DVector3(
                    Math.Max(Math.Max(curBMax.x - pa.x, curBMax.x - pa.x - relDelta.x), cb.prevMax.x - prevPa.x),
                    Math.Max(Math.Max(curBMax.y - pa.y, curBMax.y - pa.y - relDelta.y), cb.prevMax.y - prevPa.y),
                    Math.Max(Math.Max(curBMax.z - pa.z, curBMax.z - pa.z - relDelta.z), cb.prevMax.z - prevPa.z));

                bool sweptHit = AabbOverlap(aMin, aMax, bMin, bMax, out double ox, out double oy, out double oz);
                PerfProbe.CollisionStageEnd(PerfProbe.ColStageSweep, colSweepClock);
                // 注意：本日志全局 30 tick 门控——09-07 诊断期曾临时无门控（穿越窗口 2-4 tick），
                // Combat 档（1/60）下现实 30Hz × 每对刷屏 8725 行/次测试拖垮内存，使命完成后恢复门控。
                if (DebugDetailedCollision && Find.TickManager.TicksGame >= detailedLogNextTick)
                {
                    detailedLogNextTick = Find.TickManager.TicksGame + 30;
                    Log.Message($"[碰撞详细] t={Find.TickManager.TicksGame} G{a.GroupId}扫掠盒=({aMin.x:F0},{aMin.y:F0},{aMin.z:F0})-({aMax.x:F0},{aMax.y:F0},{aMax.z:F0}) G{b.GroupId}扫掠盒=({bMin.x:F0},{bMin.y:F0},{bMin.z:F0})-({bMax.x:F0},{bMax.y:F0},{bMax.z:F0}) 距离={(pb - pa).magnitude:F1}m prevG{a.GroupId}=({prevPa.x:F0},{prevPa.y:F0},{prevPa.z:F0}) prevG{b.GroupId}=({prevPb.x:F0},{prevPb.y:F0},{prevPb.z:F0}) 重叠={(sweptHit ? $"{ox:F1},{oy:F1},{oz:F1}m" : "无")}");
                }
                if (!sweptHit)
                {
                    // 2026-11-29：**贴面静置**会从这条早退走掉（严格重叠判定对"恰好贴住"为假），
                    // 于是这对船每步都要付一次组缓存+球+扫掠（实测 ~1.5–2 µs）。这里补记一份静置凭证，
                    // 前提是"AABB 间隙 ≤5cm 且几乎静止"——远离/接近的对不会误记。
                    if (RestingPairSleepEnabled)
                    {
                        double gapX = Math.Max(curBMin.x - curAMax.x, curAMin.x - curBMax.x);
                        double gapY = Math.Max(curBMin.y - curAMax.y, curAMin.y - curBMax.y);
                        double gapZ = Math.Max(curBMin.z - curAMax.z, curAMin.z - curBMax.z);
                        double maxGap = Math.Max(gapX, Math.Max(gapY, gapZ));
                        if (maxGap <= RestingPairMaxDriftMeters)
                        {
                            DVector3 vRelEarly = GetGroupVelocity(a) - GetGroupVelocity(b);
                            if (vRelEarly.sqrMagnitude <= RestingPairMaxRelSpeed * RestingPairMaxRelSpeed)
                                RecordRestingPair(a, b, CenterDir(pa, pb));
                        }
                    }
                    // 第 10 条：绝大多数对在此早退，故导弹记录查询移到判定之后——每对每步省 2 次
                    // GetRecord 字典查找（此前在判定前取，扫掠未命中的对也白查两次）。
                    if (PerfProbe.Enabled) PerfProbe.NoteRecordLookupsAvoided(2);
                    continue;
                }
                // P49 读数：过扫掠盒 = 真的要往下走的那一串判定（"同 volley 排除"就在后面）
                if (PerfProbe.Enabled) PerfProbe.PairSweptHit++;

                // 导弹对判定（导弹分支复用；GetRecord 字典 O(1)）。放在早退之后：见第 10 条。
                var recA = missileMgr?.GetRecord(a.GroupId);
                var recB = missileMgr?.GetRecord(b.GroupId);
                bool pairHasMissile = recA != null || recB != null;

                // 导弹转化交接分支（§10）：导弹接触任何碰撞体（普通船 / 异 volley 导弹 / 友军）→
                // 一律「先生成弹头射弹（继承方向/速度/位置）、后销毁导弹」——打谁都转为射弹。
                // 例外只有两条：① 同 volley 兄弟互碰永久排除（K1，防齐射同点/编队自爆）；
                // ② 拦截（导弹被射弹击中）= 就地引爆，在 CheckSegmentGroupHit 处理（§10），不在此。
                // 本分支位于 tunneling / 跳帮分支之前：导弹参与的重叠一律先被消费，不落通用船-船
                // 语义（动量交换/弹开/动能爆炸/ResolveTunneled 全错）。销毁收集到 destroyedMissiles
                // 延后到 pair 循环外统一执行（EnumerateShipPairs 是字典懒迭代器，迭代内 DestroyGroup 抛异常）。
                if (missileMgr != null && pairHasMissile)
                {
                    bool sameVolley = recA != null && recB != null && recA.volleyId == recB.volleyId;
                    // P49 读数：同 volley 兄弟对 = **必然被排除、纯白跑**的那部分（占比决定改法）
                    if (sameVolley && PerfProbe.Enabled) PerfProbe.PairSameVolley++;
                    if (!sameVolley)
                    {
                        // 逐实体接触解析（唯一路径，2026-09-08 双路径统一）：导弹对一律走 ResolveEntityContacts
                        // ——单实体组 = 1×1 退化情形，与旧组级复核几何完全一致（组盒=实体盒、组原点=实体
                        // 原点），游戏内单发命中链（撞击→弹头命中）等价；并集盒扫掠只作粗筛：多实体
                        // 10km 阵列"空当"不触发转化；真接触的单枚独立转化离群（组空才整体销毁，延后
                        // pair 循环外统一执行）。假阳性防御（出生/伴飞时间对齐复核）内建于逐实体解析。
                        ResolveEntityContacts(a, b, recA, ca, cb, missileMgr, spaceGame, combatGrid, destroyedMissiles);
                        ResolveEntityContacts(b, a, recB, cb, ca, missileMgr, spaceGame, combatGrid, destroyedMissiles);
                    }
                    continue; // 导弹对一律在本分支消费完（含同 volley 排除），不落通用船-船语义
                }
                // 纯 tunneling（当前盒不重叠但路径相交）→ 快速船停在对方膨胀盒表面；
                // 否则用当前实际盒重叠量分离（扫掠盒 oz 含运动路径长度，直接分离会把船推飞）
                if (!AabbOverlap(curAMin, curAMax, curBMin, curBMax, out ox, out oy, out oz))
                {
                    // 2026-11-28 P3：CCD 细化改体素盒，不再建 part 盒（旧 part 细化退场）。
                    long colCcdClock = PerfProbe.CollisionStageStart();
                    ResolveTunneled(a, b, prevPa, prevPb, curAMin, curAMax, curBMin, curBMax, destroyedMissiles);
                    PerfProbe.CollisionStageEnd(PerfProbe.ColStageCcd, colCcdClock);
                    InvalidateCollisionCache(a, b); // B 位置已改变
                    // 走完隧道全链（含 CCD 停点）之后仍"贴着且不动" ⇒ 下一步可以休眠（闸门在 TrySleepRestingPair）。
                    RecordRestingPair(a, b, CenterDir(pa, pb));
                    continue;
                }

                // A（2026-12-11）：**终点盒重叠 ≠ 没扫过**。一步内转过大角时（P0-S1：90°/步），
                // 终点组盒已把对方罩住 ⇒ 旧逻辑直接走精确窄相，B 被侧向弹出、沿路径穿过 114 m 不停。
                // 闸门：任一方 |ω| 超阈 + **上一步盒不重叠**（真正的新扫掠，排除贴靠/静置对）。
                if ((GroupIsSpinning(a) || GroupIsSpinning(b))
                    && !AabbOverlap(ca.prevMin, ca.prevMax, cb.prevMin, cb.prevMax, out _, out _, out _)
                    && TryResolveRotatingSweepOverlap(a, b, prevPa, prevPb,
                        curAMin, curAMax, curBMin, curBMax, destroyedMissiles))
                {
                    InvalidateCollisionCache(a, b);
                    RecordRestingPair(a, b, CenterDir(pa, pb));
                    continue;
                }

                // 2026-11-29：恢复精确 part 窄相（旧路径 git HEAD e527e84 + BVH）。
                // 体素只保留给 CCD/巨型组/验收，不再决定船-船接触。
                DVector3 nDir;
                DVector3 contactPoint;
                bool usedPartPair;
                bool exactPartPair;
                long colExactClock = PerfProbe.CollisionStageStart();
                // 2b（2026-11-30）：单 Mappart 船（有体素块）改走精确体素（地图内容），不再用外 box；
                // 多 part 船里的 Mappart 仍走 part 窄相（外 box），与用户 ① 一致。
                if (TryCollectMapHullContacts(a, b, pa, pb, spaceGame, contactScratch))
                    exactPartPair = true;
                else
                    exactPartPair = TryCollectExactContacts(a, b, pa, pb, spaceGame, contactScratch);
                PerfProbe.CollisionStageEnd(PerfProbe.ColStageExact, colExactClock);
                if (exactPartPair)
                {
                    usedPartPair = TryTakeDeepestContact(contactScratch, out nDir, out contactPoint);
                    if (!usedPartPair)
                    {
                        // 精确 part 窄相说没接触就是没接触。贴面（0 穿透）会走到这里：
                        // 记一份静置凭证，下一步起可以直接跳过这对的整条几何链。
                        RecordRestingPair(a, b, CenterDir(pa, pb));
                        continue;
                    }
                }
                else
                {
                    // 至少一方没有可用 part：组盒回退（紧 AABB，避免假接触）。
                    GetGroupAabbSystem(a, pa, spaceGame, out DVector3 tightAMin, out DVector3 tightAMax);
                    GetGroupAabbSystem(b, pb, spaceGame, out DVector3 tightBMin, out DVector3 tightBMax);
                    if (!TryBuildGroupFallbackContact(tightAMin, tightAMax, tightBMin, tightBMax, pa, pb,
                            out nDir, out contactPoint, out _))
                        continue;
                    NoGridFallbackPairs++;
                    contactScratch.Clear();
                    usedPartPair = false;
                }

                DVector3 va = GetGroupVelocity(a);
                DVector3 vb = GetGroupVelocity(b);

                // 组级法线符号归一（2026-10-17 S1 间歇性回归）：part 窄相法线是"最深 part 对 A→B"，
                // 两船零件交错、或接触盒中心完全重合（SAT 的 delta≈0）时，轴符号会退化成与**组心连线**
                // 相反（S1 对称侧件恰好对心：delta=0 ⇒ 取轴序 +X，而枚举顺序可能让 A 是右船）。
                // 后果：① vRel<0 ⇒ 正在接近被当成分离，只位置分离不给冲量（继续深穿透）；
                //       ② 沿反方向分离 = 把两船推进彼此怀里 ⇒ 下一次深穿透补撞（实测记录 3 条、
                //          撞击后速度差 0.15 m/s）。组级冲量/分离必须按组心连线定向。
                nDir = AlignImpactNormal(nDir, pb - pa);

                // 一步跨过检测（2026-10-17）：高速时 B 可能在**一步内**从 A 的 +X 侧穿到 -X 侧，
                // 当前盒仍重叠、但"当前中心连线"法线指向已穿过去的一侧 ⇒ vRel 为负、被当成"分离中"，
                // 结果不爆炸、下一步继续假 tunneling。用 prev→cur 在法线上的侧别翻转把法线翻回入射侧。
                DVector3 relPrev = prevPb - prevPa;
                DVector3 relCur = pb - pa;
                double sidePrev = DVector3.Dot(relPrev, nDir);
                double sideCur = DVector3.Dot(relCur, nDir);
                if (sidePrev < 0.0 && sideCur >= 0.0)
                    nDir = -nDir;

                // 稳健化（授权件《爆炸判据重写》）：最小穿透轴在深重叠会翻横向 ⇒ vRel≈0 ⇒ 静默不炸/不弹。
                double vRel = ResolveImpactSpeed(ref nDir, va - vb, pb - pa); // >0 正在接近

                // 跳帮接舷分支（§9）：一方是跳帮单位且低速对准落点 → 消费碰撞（不弹飞/不爆炸，
                // 降落判定由 BoardingManager 每物理步驱动）。高速 → 走正常爆炸。
                // （导弹 vs 跳帮单位不会到达此处：导弹分支已在上方优先消费。）
                var boarding = GetBoardingManager();
                if (boarding != null && boarding.TryResolveBoardingContact(a, b, vRel))
                {
                    InvalidateCollisionCache(a, b); // 跳帮单位位置可能改变
                    continue;
                }

                if (vRel >= CollisionExplosionSpeedThreshold)
                {
                    RespExplosion++;   // 只读分支计数（A 换法向会不会翻"爆/弹"）
                    long colExplosionClock = PerfProbe.CollisionStageStart();
                    TriggerExplosion(a, b, pa, pb, va, vb, nDir, vRel, contactPoint, destroyedMissiles);
                    PerfProbe.CollisionStageEnd(PerfProbe.ColStageExplosion, colExplosionClock);
                }
                else if (vRel > 0)
                {
                    // 单接触/验收采集仍走原路径：验收器按单接触冲量公式核对 j；
                    // 生产 part 碰撞统一走迭代接触求解（单/多接触都由 ResolveContacts 处理）。
                    if (usedPartPair && !CaptureCollisionRecords)
                    {
                        RespContacts++;
                        ResolveContacts(a, b, pa, pb, va, vb, nDir, vRel, contactPoint, exactPartPair);
                    }
                    else
                    {
                        RespImpact++;
                        ResolveImpact(a, b, pa, pb, va, vb, nDir, vRel, contactPoint, usedPartPair);
                    }
                }
                else
                {
                    // 正在分离但仍有重叠：生产 part 碰撞仍用迭代位置投影；组级回退才做一次 AABB 分离。
                    if (usedPartPair && !CaptureCollisionRecords)
                    {
                        RespContacts++;
                        ResolveContacts(a, b, pa, pb, va, vb, nDir, 0.0, contactPoint, exactPartPair);
                    }
                    else
                    {
                        RespSeparating++;
                        SeparateByContacts(a, b);
                    }
                    if (DebugDetailedCollision)
                    {
                        Log.Message($"[ShipCollision] G{a.GroupId} vs G{b.GroupId} 分离中重叠，仅位置分离 重叠=({ox:F0},{oy:F0},{oz:F0})m");
                    }
                }
                // 任何碰撞解决都可能改变 a/b 位置 → 失效缓存，后续对该组的对重建
                InvalidateCollisionCache(a, b);
            }
            PerfProbe.CollisionStageEnd(PerfProbe.ColStagePairLoop, colPairClock);

            // 转化交接统一销毁（pair 循环外：字典懒迭代器内 DestroyGroup 抛异常）
            if (destroyedMissiles.Count > 0)
            {
                var avmDestroy = GetAvm();
                foreach (int gid in destroyedMissiles)
                {
                    if (PerfProbe.Enabled) PerfProbe.DestroyedConsume(gid, Find.TickManager.TicksGame); // 探针：同一步重复销毁检测
                    avmDestroy?.UnregisterGroup(gid); // 弹群登记注销（§11）
                    spaceGame.DestroyGroup(gid, "战斗中损毁（导弹接触）");
                }
            }
        }

        /// <summary>
        /// **加载期碰撞纯函数预热**（2026-10-19，P0）。
        ///
        /// 2026-11-28 P4：旧 part 路径已退场，预热改为**体素盒 + CCD 体素细化 + 求解器**。
        /// 把 `VoxelBoxCollision.Resolve`/`VoxelBoxSet.Build`/`RefineStopBySampling` 的 tier0/JIT
        /// 从“第一次真碰撞”移到读档期；**不碰任何组/实体/地图状态**，无副作用。
        /// 不覆盖：`TriggerExplosion`/AoE 伤害（需要组/实体/伤害上下文）。
        /// </summary>
        internal static void WarmupCollisionPaths()
        {
            try
            {
                // 体素盒：16×16×16 实心 + 两块重叠位姿，暖 Resolve/盒集构建
                var cells = new bool[16 * 16 * 16];
                for (int i = 0; i < cells.Length; i++) cells[i] = true;
                var grid = VoxelGrid.Build(cells, 16, 16, 16);
                var setA = VoxelBoxSet.Build(grid);
                var setB = VoxelBoxSet.Build(grid);
                Span<CollisionContactPoint> vbuf = stackalloc CollisionContactPoint[VoxelBoxCollision.MaxContacts];
                for (int i = 0; i < 16; i++)
                    VoxelBoxCollision.Resolve(setA, DVector3.zero, DQuaternion.identity,
                        setB, new DVector3(15.5, 0.5, 0.0), DQuaternion.identity, vbuf);

                // CCD 体素细化：采样/二分/委托一起暖（生产首次 CCD 的 8.2 ms 尖峰在这里付掉）
                for (int i = 0; i < 8; i++)
                    RefineStopBySampling(t => t > 0.5, new DVector3(100, 0, 0),
                        new DVector3(-100, 0, 0), new DVector3(80, 0, 0), samples: 8);

                // Solver：8 接触 × 6 迭代
                var bodyA = new CollisionBodyState
                {
                    Mass = 1000,
                    Inertia = new InertiaTensor.InertiaResult
                    {
                        HasData = true, mass = 1000,
                        p1 = 1000, p2 = 1000, p3 = 1000,
                        r00 = 1, r11 = 1, r22 = 1,
                    },
                    Rotation = DQuaternion.identity,
                    Position = DVector3.zero,
                    Velocity = new DVector3(4, 0, 0),
                };
                var bodyB = bodyA;
                bodyB.Position = new DVector3(2, 0, 0);
                bodyB.Velocity = new DVector3(-4, 0, 0);
                Span<CollisionContactPoint> solverContacts = stackalloc CollisionContactPoint[8];
                for (int i = 0; i < solverContacts.Length; i++)
                    solverContacts[i] = new CollisionContactPoint
                    {
                        Point = new DVector3(1, i * 0.2 - 0.7, 0),
                        Normal = DVector3.right,
                        Penetration = 0.1,
                    };
                for (int i = 0; i < 64; i++)
                {
                    var aa = bodyA;
                    var bb = bodyB;
                    CollisionSolver.Resolve(ref aa, ref bb, solverContacts, 0.2, 0.25, 6);
                }

                // 精确 part 窄相（2026-11-29）：游戏日志实测**首次真实接触**该段 6.4 ms（含 JIT，
                // 同一步总耗时 19.5 ms 尖峰）。这里把 `CollectLocalExactForTest` 走的同一条链
                // （ToLocalA/ToLocalB → 投影半宽 → clip → 局部 BVH → TryExactPartContact 的 SAT → 世界回代）
                // 在**读档期**跑热：纯函数，只喂局部 part 列表 + 相对变换，不碰任何组/实体/地图状态。
                // 代价：一次性 ~毫秒级（8 接触 × 8 次 + 1 次旋转分支），之后首次碰撞不再付 tier0。
                var warmLocalA = new List<PartLocal>(8);
                var warmLocalB = new List<PartLocal>(8);
                for (int i = 0; i < 8; i++)
                {
                    var half = new DVector3(20, 35, 20);
                    warmLocalA.Add(new PartLocal(new DVector3(0, i * 70.0, 0), half, half,
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, i));
                    warmLocalB.Add(new PartLocal(new DVector3(0, i * 70.0, 0), half, half,
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, i));
                }
                var warmManifold = new List<CollisionContactPoint>(ExactMaxContacts);
                int warmContactTotal = 0;
                for (int i = 0; i < 8; i++)
                {
                    CollectLocalExactForTest(warmLocalA, warmLocalB, DQuaternion.identity,
                        new DVector3(39.0 - i * 0.25, 0.5, 0.0), DVector3.zero, DQuaternion.identity, warmManifold);
                    warmContactTotal += warmManifold.Count;
                }
                // 旋转分支（OBB SAT + ProjectedHalfExtents）也暖一次，别让第一次倾斜接触付 JIT。
                CollectLocalExactForTest(warmLocalA, warmLocalB,
                    DQuaternion.AngleAxis(0.3, new DVector3(0.0, 1.0, 0.0)),
                    new DVector3(38.0, 5.0, 2.0), DVector3.zero, DQuaternion.identity, warmManifold);
                warmContactTotal += warmManifold.Count;
                // 探针先自证：真跑进 SAT 才会产出接触；几何/口径改坏时要当场红，而不是"预热成功但什么都没暖到"。
                if (warmContactTotal == 0)
                    Log.Warning("[Prefetch] 精确 part 窄相预热没生成任何接触（预热几何写错了，等于没暖）");

                // 2026-11-29：**预排序单轴扫描**的 JIT 预热。实测首次走到这条路的窄相 avg 254 µs、单次峰值 4.5 ms
                // （冷启动），热态只有 23–26 µs。这里用两个临时 cache + 合成 part 把方法体跑热：
                // 纯函数，不碰任何组/实体/网格状态。
                var warmMgr = new CombatManager(null!);
                var warmCacheA = new GroupCollisionCache();
                var warmCacheB = new GroupCollisionCache();
                for (int i = 0; i < 4; i++)
                {
                    var half = new DVector3(10, 10, 10);
                    warmCacheA.exactParts.Add(new PartLocal(new DVector3(i * 20.0, 0, 0), half, half,
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, i));
                    warmCacheB.exactParts.Add(new PartLocal(new DVector3(i * 20.0, 0, 0), half, half,
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, i));
                }
                warmCacheA.exactSortedX = new[] { 0, 1, 2, 3 };
                warmCacheB.exactSortedX = new[] { 0, 1, 2, 3 };
                var warmSweep = new List<CollisionContactPoint>(ExactMaxContacts);
                for (int i = 0; i < 4; i++)
                    warmMgr.CollectLocalContactsBySweepX(warmCacheA, warmCacheB, DQuaternion.identity,
                        new DVector3(19.0 + i, 0, 0), DQuaternion.identity, DVector3.zero,
                        warmSweep, ExactMaxContacts);
            }
            catch (System.Exception e)
            {
                Log.Warning($"[Prefetch] 碰撞纯函数预热失败（不影响读档）：{e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>本 tick 组级碰撞缓存：每组只算一次位置/球半径/当前盒/上一步盒，每对重复时直接复用。</summary>
        private GroupCollisionCache GetOrBuildCollisionCache(SpaceEntityGroup group, SpaceGameComp spaceGame)
        {
            if (groupCollisionCache.TryGetValue(group.GroupId, out var c) && c.epoch == collisionCacheEpoch)
                return c;

            if (c == null)
            {
                c = new GroupCollisionCache();
                groupCollisionCache[group.GroupId] = c;
            }

            // 同一 epoch 内被碰撞失效后重建：保留本 epoch 第一次建好的 prevAABB。
            bool sameEpoch = c.lastBuiltEpoch == collisionCacheEpoch;
            int oldEpoch = c.lastBuiltEpoch;
            DVector3 oldPos = c.pos;
            DVector3 oldMin = c.curMin;
            DVector3 oldMax = c.curMax;

            c.epoch = collisionCacheEpoch;
            c.pos = GetGroupPos(group);
            c.radius = GetGroupRadius(group);
            GetGroupBroadphaseAabb(group, c.pos, spaceGame, out c.curMin, out c.curMax);
            if (!sameEpoch)
            {
                c.hasPrev = false;
                c.prevMin = c.curMin;
                c.prevMax = c.curMax;
                if (shipPrevPositions.TryGetValue(group.GroupId, out var prevPos))
                {
                    c.hasPrev = true;
                    c.prevPos = prevPos;
                    if (shipPrevAabbs.TryGetValue(group.GroupId, out var prevAabb))
                    {
                        // SyncAllShipsToGrid 复用 CombatGrid 已算 bounds + 碰撞后位移；不再重算 AABB。
                        c.prevMin = prevAabb.Min;
                        c.prevMax = prevAabb.Max;
                    }
                    else if (oldEpoch == collisionCacheEpoch - 1)
                    {
                        // 上一步的缓存 AABB + 碰撞后位移 → 上一步最终 AABB（碰撞响应不改朝向）。
                        DVector3 shift = prevPos - oldPos;
                        c.prevMin = oldMin + shift;
                        c.prevMax = oldMax + shift;
                    }
                    else
                    {
                        GetGroupBroadphaseAabb(group, prevPos, spaceGame, out c.prevMin, out c.prevMax);
                    }
                }
            }
            c.lastBuiltEpoch = collisionCacheEpoch;
            return c;
        }

        /// <summary>碰撞解决（改变位置/销毁）后使 a/b 的组缓存失效，下次访问重建（对象保留复用）。</summary>
        private void InvalidateCollisionCache(SpaceEntityGroup a, SpaceEntityGroup b)
        {
            InvalidateCollisionCacheEntry(a.GroupId);
            InvalidateCollisionCacheEntry(b.GroupId);
        }

        private void InvalidateCollisionCacheEntry(int groupId)
        {
            if (groupCollisionCache.TryGetValue(groupId, out var c))
            {
                c.epoch = -1;
            }
        }

        /// <summary>
        /// **丢掉某个组的扫掠历史**（2026-10-30，抛级原点重定用）。
        ///
        /// 为什么需要：`shipPrevPositions` 记的是"上一步的组位置"，CCD/扫掠并集靠它算位移。
        /// 抛级把原点移到质心 ⇒ 组位置一次跳 20–60 m；不清历史的话，下一趟会把这段人造位移
        /// 当成真实扫掠（旁边的船可能被误判成"隧穿"）。删掉两个字典 + 从粗网格摘掉，
        /// 下一趟按"首次见到"重新登记（那一步不做扫掠）。
        ///
        /// A（2026-12-11）：**姿态历史 `shipStepRotations` 一并清**。它和位置历史是同一件事的两半
        ///（"上一步的位姿"），任何带外改位姿的入口都必须走本方法；否则那一步的起始姿态不是真的起始姿态。
        /// 全库当前唯一调用点 = `SpaceGameComp.FinishSeparation`（抛级原点重定）。
        /// </summary>
        internal void ResetSweepHistory(SpaceEntityGroup group)
        {
            if (group == null) return;
            shipPrevPositions.Remove(group.GroupId);
            shipPrevAabbs.Remove(group.GroupId);
            shipLastPositions.Remove(group.GroupId);
            shipStepRotations.Remove(group.GroupId);
            GetCombatGrid()?.RemoveShip(group);   // 粗网格也摘掉：下一趟 AddShip 按新位置重加
            InvalidateCollisionCacheEntry(group.GroupId);

            // 2026-11-29（P4，次生影响批）：**静置凭证必须一并作废**。抛级原点重定 / 换系 / 读档后，
            // 这一对组的相对位姿会整段跳；只靠"drift > 0.15 m 会唤醒"是赌，不是判据 —— 直接删。
            // `exactSortedX` 随 part 版本重建，不受影响；`shipLastShapeStamps` 由下一次 Sync 重写。
            if (restingPairs.Count > 0)
            {
                restingPruneScratch.Clear();
                foreach (var kv in restingPairs)
                {
                    int gidA = (int)(kv.Key >> 32);
                    int gidB = (int)(kv.Key & 0xFFFFFFFF);
                    if (gidA == group.GroupId || gidB == group.GroupId)
                        restingPruneScratch.Add(kv.Key);
                }
                for (int i = 0; i < restingPruneScratch.Count; i++)
                    restingPairs.Remove(restingPruneScratch[i]);
            }
        }

        /// <summary>每 600 步清理已死/久未访问的组缓存条目（对象跨 tick 复用的代价：字典不会无界增长）。</summary>
        private void PruneCollisionCache(SpaceGameComp spaceGame)
        {
            collisionPruneScratch.Clear();
            int cutoff = collisionCacheEpoch - 600;
            foreach (var kv in groupCollisionCache)
            {
                var g = spaceGame.GetGroupById(kv.Key);
                if (g == null || !g.IsActive || kv.Value.epoch < cutoff)
                    collisionPruneScratch.Add(kv.Key);
            }
            for (int i = 0; i < collisionPruneScratch.Count; i++)
                groupCollisionCache.Remove(collisionPruneScratch[i]);

            // 静置凭证同样不能无界增长：久未见/组已不在的条一起清（判定闸门里还有一次兜底删除）。
            if (restingPairs.Count > 0)
            {
                restingPruneScratch.Clear();
                foreach (var kv in restingPairs)
                {
                    int gidA = (int)(kv.Key >> 32), gidB = (int)(kv.Key & 0xFFFFFFFF);
                    var ga = spaceGame.GetGroupById(gidA);
                    var gb = spaceGame.GetGroupById(gidB);
                    if (kv.Value.epoch < cutoff || ga == null || gb == null || !ga.IsActive || !gb.IsActive)
                        restingPruneScratch.Add(kv.Key);
                }
                for (int i = 0; i < restingPruneScratch.Count; i++)
                    restingPairs.Remove(restingPruneScratch[i]);
            }
        }

        // ── A（2026-12-11）：旋转感知 CCD（件级 OBB 扫掠 + 姿态插值）────────────────
        // 证据：DesignNotes/P0结果-生产路径停点-20261211.md
        //   · 10°/步：组盒 −34.570 m；现有细化（终点姿态、不插值旋转）仍 −0.222 m（>0.1）；
        //   · 90°/步：终点盒已重叠 ⇒ 根本不进 tunneling 分支，沿路径穿过 114.562 m。
        // 做法：|ω| 门控（非旋转对零额外成本）；对旋转对的**件级 OBB** 按 t 采样 + 二分，
        //       姿态按生产同一规则插值（世界系增量 AngleAxis(Δθ·t) · R0）。
        /// <summary>|ω| 门控（rad/s，≈1.15°/s）。低于此值走现状，零额外成本。</summary>
        private const double RotatingCcdMinAngularSpeed = 0.02;
        private const int RotatingCcdMaxSamples = 32;
        private const int RotatingCcdMinBisectIters = 8;
        private const int RotatingCcdMaxBisectIters = 24;
        /// <summary>件对上限：直接 SAT 扫掠只对 ≤ 此值（64×64）生效；超过回既有组盒+细化路径。</summary>
        private const int RotatingCcdDirectPairCap = 4096;

        private static bool GroupIsSpinning(SpaceEntityGroup group)
            => group.angularVelocity.sqrMagnitude
               > RotatingCcdMinAngularSpeed * RotatingCcdMinAngularSpeed;

        /// <summary>旋转增量：q = to · from⁻¹（世界系增量），返回轴角。</summary>
        private static void RotationDelta(DQuaternion from, DQuaternion to,
            out DVector3 axis, out double angle)
        {
            DQuaternion q = to * DQuaternion.Inverse(from);
            double n = System.Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (!(n > 1e-9))
            {
                axis = new DVector3(0, 0, 1);
                angle = 0.0;
                return;
            }
            q = new DQuaternion(q.x / n, q.y / n, q.z / n, q.w / n);
            if (q.w < 0.0) q = new DQuaternion(-q.x, -q.y, -q.z, -q.w);
            double w = q.w > 1.0 ? 1.0 : q.w;
            angle = 2.0 * System.Math.Acos(w);
            double s = System.Math.Sqrt(System.Math.Max(0.0, 1.0 - w * w));
            axis = s < 1e-9 ? new DVector3(0, 0, 1) : new DVector3(q.x / s, q.y / s, q.z / s);
            if (angle < 1e-9) angle = 0.0;
        }

        /// <summary>姿态插值：与生产 `stepRot * rot` 同一规则（世界系增量、角度线性）。</summary>
        private static DQuaternion RotationAt(DQuaternion from, DVector3 axis,
            double totalAngle, double t)
            => totalAngle <= 0.0
                ? from
                : DQuaternion.AngleAxis(totalAngle * t, axis) * from;

        /// <summary>
        /// 本步转角：优先用 `|ω|·dt`（**保留多圈**：720° 不能读成 0°），并与终点姿态核对；
        /// 只有两者一致才采用（防止外部改姿态/换系导致 ω·dt 与真实转角不符），否则退回四元数最小角。
        /// </summary>
        private void RotationDeltaForStep(SpaceEntityGroup group, DQuaternion prev, DQuaternion cur,
            out DVector3 axis, out double angle)
        {
            double w = group.angularVelocity.magnitude;
            if (w > RotatingCcdMinAngularSpeed && stepDurationSeconds > 0.0)
            {
                double theta = w * stepDurationSeconds;
                DVector3 ax = group.angularVelocity / w;
                DQuaternion predicted = DQuaternion.AngleAxis(theta, ax) * prev;
                double dot = predicted.x * cur.x + predicted.y * cur.y
                             + predicted.z * cur.z + predicted.w * cur.w;
                if (System.Math.Abs(dot) > 0.9999)
                {
                    axis = ax;
                    angle = theta;
                    return;
                }
            }
            RotationDelta(prev, cur, out axis, out angle);
        }

        /// <summary>
        /// A（2026-12-11）：旋转对的**件级 OBB 扫掠**停点（相对 A 群原点）。
        /// 与 `RefineTunneledStopToParts` 的区别：
        ///   ① 从 t=0 起扫（终点组盒不是中间姿态的超集，不能拿组停点当下界）；
        ///   ② 每 t 用**插值姿态** `rg(t)` 合成件级 OBB（不再整段用终点姿态）；
        ///   ③ 粗扫时把 B 件半尺寸膨胀半个采样步长，降低薄件穿越漏检。
        /// 返回 false = 没扫到（或件对超上限）；调用方回既有路径。
        /// </summary>
        private bool TryComputeRotatingPartStop(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 prevRel, DVector3 curRel, DVector3 curA,
            out DVector3 stopRel, out CollisionContactPoint contact)
        {
            stopRel = default;
            contact = default;
            RotatingCcdCalls++;
            if (!GroupIsSpinning(a) && !GroupIsSpinning(b))
            {
                RotatingCcdSpinGate++;
                return false;
            }
            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null) return false;
            DVector3 delta = curRel - prevRel;
            if (delta.sqrMagnitude < 1e-12) return false;

            var ca = GetOrBuildCollisionCache(a, spaceGame);
            var cb = GetOrBuildCollisionCache(b, spaceGame);
            DQuaternion rotACur = PartGeometry.EffectiveRotation(a.CurrentOrbit.rotation);
            DQuaternion rotBCur = PartGeometry.EffectiveRotation(b.CurrentOrbit.rotation);
            EnsureExactLocalParts(ca, a, spaceGame, rotACur, collisionCacheEpoch);
            EnsureExactLocalParts(cb, b, spaceGame, rotBCur, collisionCacheEpoch);
            if (ca.exactParts.Count == 0 || cb.exactParts.Count == 0)
            {
                RotatingCcdNoParts++;
                return false;
            }
            if (ca.exactParts.Count * cb.exactParts.Count > RotatingCcdDirectPairCap)
            {
                RotatingCcdPairCapSkips++;
                return false;
            }

            // 起始姿态来自 Sync 维护的每步姿态历史；没有历史（新组）⇒ 不猜，直接回既有路径。
            if (!shipStepRotations.TryGetValue(a.GroupId, out var rotAHist)
                || !shipStepRotations.TryGetValue(b.GroupId, out var rotBHist))
            {
                RotatingCcdNoHistory++;
                return false;
            }
            DQuaternion rotAPrev = PartGeometry.EffectiveRotation(rotAHist.Prev);
            DQuaternion rotBPrev = PartGeometry.EffectiveRotation(rotBHist.Prev);
            RotationDeltaForStep(a, rotAPrev, rotACur, out DVector3 axisA, out double angleA);
            RotationDeltaForStep(b, rotBPrev, rotBCur, out DVector3 axisB, out double angleB);
            if (angleA < 1e-4 && angleB < 1e-4)
            {
                RotatingCcdZeroAngle++;
                return false;
            }

            var partsA = ca.exactParts;
            var partsB = cb.exactParts;
            int samples = RotatingCcdMaxSamples;
            double stride = delta.magnitude / samples;
            double inflate = 0.5 * stride;
            // 2026-12-11 只读诊断：记录扫掠到底吃了什么（in-game 与 headless 对不上时用来定因）。
            RotatingCcdLastFound = false;
            RotatingCcdLastPrevRelX = prevRel.x;
            RotatingCcdLastDeltaX = delta.x;
            RotatingCcdLastAngleDeg = angleA * 180.0 / System.Math.PI;
            RotatingCcdLastSweepSamples = samples;
            // 二分次数按"步长/1 cm"自适应：粗扫步长 6.25 m 只需 10 次（→6 mm）；
            // 20 km 步长才需要 24 次（→1.2 m…上限处仍按相对精度收敛）。下限 8 次。
            int bisectIters = (int)System.Math.Ceiling(
                System.Math.Log2(System.Math.Max(1.0, stride / 0.01)));
            if (bisectIters < RotatingCcdMinBisectIters) bisectIters = RotatingCcdMinBisectIters;
            else if (bisectIters > RotatingCcdMaxBisectIters) bisectIters = RotatingCcdMaxBisectIters;

            bool HitAt(double t, double pad, out CollisionContactPoint hit)
            {
                RotatingCcdHitTests++;
                hit = default;
                DQuaternion rgA = RotationAt(rotAPrev, axisA, angleA, t);
                DQuaternion rgB = RotationAt(rotBPrev, axisB, angleB, t);
                DVector3 bRel = prevRel + delta * t;
                double bestDepth = double.NegativeInfinity;
                bool any = false;
                for (int i = 0; i < partsA.Count; i++)
                {
                    PartLocal pa = partsA[i];
                    DVector3 ac = DVector3.Rotate(pa.Center, rgA);
                    DQuaternion ar = rgA * pa.Rotation;
                    double aRad = pa.Half.magnitude;
                    for (int j = 0; j < partsB.Count; j++)
                    {
                        PartLocal pb = partsB[j];
                        DVector3 halfB = pad > 0.0
                            ? pb.Half + new DVector3(pad, pad, pad)
                            : pb.Half;
                        DVector3 bc = bRel + DVector3.Rotate(pb.Center, rgB);
                        double rSum = aRad + halfB.magnitude;
                        if ((bc - ac).sqrMagnitude > rSum * rSum) continue;
                        DQuaternion br = rgB * pb.Rotation;
                        if (!PartGeometry.ObbObbSat(ac, pa.Half, ar, bc, halfB, br,
                                out DVector3 n, out double depth, out DVector3 pt)) continue;
                        any = true;
                        if (depth <= bestDepth) continue;
                        bestDepth = depth;
                        hit = new CollisionContactPoint
                        {
                            Point = curA + pt,
                            Normal = n,
                            Penetration = depth,
                        };
                    }
                }
                return any;
            }

            RotatingCcdSweeps++;
            RotatingCcdHitTests = 0;
            long ccdSweepTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            double lastNo = 0.0, firstYes = -1.0;
            for (int k = 1; k <= samples; k++)
            {
                double t = k / (double)samples;
                if (!HitAt(t, 0.0, out _))
                {
                    // 膨胀命中但精确未命中 ⇒ 只是"靠近"，仍算未命中（二分必须用精确命中维持不变式）。
                    lastNo = t;
                    continue;
                }
                firstYes = t;
                break;
            }
            // 粗扫全部落空：用膨胀扫一遍兜"采样点之间的薄件穿越"（命中后从 t=0 密化二分）。
            if (firstYes < 0.0)
            {
                for (int k = 1; k <= samples; k++)
                {
                    double t = k / (double)samples;
                    if (!HitAt(t, inflate, out _)) { lastNo = t; continue; }
                    // 在 [lastNo, t] 内用精确命中做 12 次细分找首个精确命中；
                    // 找不到 ⇒ 只是邻域接近，继续。
                    double lo = lastNo, hi = t;
                    bool found = false;
                    for (int it = 0; it < bisectIters; it++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (HitAt(mid, 0.0, out _)) { hi = mid; found = true; }
                        else lo = mid;
                    }
                    if (found) { lastNo = lo; firstYes = hi; break; }
                    lastNo = t;
                }
            }
            if (firstYes < 0.0)
            {
                RotatingCcdLastMicros = (System.Diagnostics.Stopwatch.GetTimestamp() - ccdSweepTicks)
                    * (1_000_000.0 / System.Diagnostics.Stopwatch.Frequency);
                return false;
            }

            for (int it = 0; it < bisectIters; it++)
            {
                double mid = 0.5 * (lastNo + firstYes);
                if (HitAt(mid, 0.0, out _)) firstYes = mid; else lastNo = mid;
            }
            stopRel = prevRel + delta * firstYes;
            HitAt(firstYes, 0.0, out contact);
            RotatingCcdLastFirstYes = firstYes;
            RotatingCcdLastStopRelX = stopRel.x;
            RotatingCcdLastFound = true;
            RotatingCcdLastMicros = (System.Diagnostics.Stopwatch.GetTimestamp() - ccdSweepTicks)
                * (1_000_000.0 / System.Diagnostics.Stopwatch.Frequency);
            return true;
        }

        /// <summary>
        /// A（2026-12-11）：**终点盒重叠**分支里的旋转扫掠。返回 true = 已经停位并按 CCD 语义响应
        /// （调用方跳过精确窄相）；false = 没扫到 / 正在分离 / 不适用，调用方维持原逻辑。
        /// </summary>
        private bool TryResolveRotatingSweepOverlap(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 prevA, DVector3 prevB,
            DVector3 curAMin, DVector3 curAMax, DVector3 curBMin, DVector3 curBMax,
            HashSet<int>? destroyedMissiles)
        {
            DVector3 curA = GetGroupPos(a);
            DVector3 curB = GetGroupPos(b);
            RotatingCcdLastPrevAX = prevA.x; RotatingCcdLastPrevBX = prevB.x;
            RotatingCcdLastCurAX = curA.x;  RotatingCcdLastCurBX = curB.x;
            DVector3 prevRel = prevB - prevA;
            DVector3 curRel = curB - curA;
            if (!TryComputeRotatingPartStop(a, b, prevRel, curRel, curA,
                    out DVector3 stopRel, out CollisionContactPoint contact))
                return false;
            return RespondTunneled(a, b, stopRel, contact.Normal, true, contact,
                prevRel, curRel, curBMin, curBMax, destroyedMissiles);
        }

        /// <summary>
        /// CCD 命中后的统一响应（原 `ResolveTunneled` 命中体，A 抽出来给两条停点路径复用）。
        /// `hasPartContact` 时把件接触写进 `contactScratch`：否则 `SeparateByContacts` 会拿
        /// 空/陈旧的接触集回退组盒分离，把刚停好的 B 沿最小重叠轴推走（P0-S3 实测 −0.977 m）。
        /// 返回 true = 已停位并响应；false = 正在分离（不改变任何状态）。
        /// </summary>
        private bool RespondTunneled(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 stopRel, DVector3 normal, bool hasPartContact,
            in CollisionContactPoint partContact,
            DVector3 prevCenterRel, DVector3 curCenterRel,
            DVector3 curBMin, DVector3 curBMax,
            HashSet<int>? destroyedMissiles)
        {
            DVector3 curA = GetGroupPos(a);
            DVector3 va = GetGroupVelocity(a);
            DVector3 vb = GetGroupVelocity(b);
            double vRel = ResolveImpactSpeed(ref normal, va - vb, stopRel);
            if (vRel <= 0.0)
            {
                // 已在分离：绝不能再 ApplyTunneledStop（会把 B 拖到 A 的新表面，形成黏着）。
                if (DebugDetailedCollision)
                {
                    Log.Message($"[TOI诊断] G{a.GroupId}→G{b.GroupId} prevRel=({prevCenterRel.x:F1},{prevCenterRel.y:F1},{prevCenterRel.z:F1}) curRel=({curCenterRel.x:F1},{curCenterRel.y:F1},{curCenterRel.z:F1}) stopRel=({stopRel.x:F1},{stopRel.y:F1},{stopRel.z:F1}) n=({normal.x:F2},{normal.y:F2},{normal.z:F2}) vRel={vRel:F2} ⇒ 分离中，跳过停位");
                }
                return false;
            }

            ApplyTunneledStop(b, curA + stopRel, a.GroupId);
            RotatingCcdLastAppliedWorldX = curA.x + stopRel.x;
            RotatingCcdLastHasPartContact = hasPartContact;

            if (hasPartContact)
            {
                // 停位后的位置分离必须用真实件接触；否则退组盒分离（见方法注释）。
                contactScratch.Clear();
                contactScratch.Add(new CollisionContactPoint
                {
                    Point = partContact.Point,
                    Normal = normal,
                    Penetration = partContact.Penetration > 0.0 ? partContact.Penetration : 0.0,
                });
            }

            if (DebugDetailedCollision)
            {
                Log.Message($"[TOI诊断] G{a.GroupId}→G{b.GroupId} prevRel=({prevCenterRel.x:F1},{prevCenterRel.y:F1},{prevCenterRel.z:F1}) curRel=({curCenterRel.x:F1},{curCenterRel.y:F1},{curCenterRel.z:F1}) stopRel=({stopRel.x:F1},{stopRel.y:F1},{stopRel.z:F1}) n=({normal.x:F2},{normal.y:F2},{normal.z:F2}) vRel={vRel:F2} ⇒ {(vRel >= CollisionExplosionSpeedThreshold ? "爆炸" : "撞击")}");
            }

            DVector3 contact;
            if (hasPartContact)
            {
                contact = partContact.Point;
            }
            else
            {
                DVector3 halfB = (curBMax - curBMin) * 0.5;
                double support = System.Math.Abs(normal.x) * halfB.x
                               + System.Math.Abs(normal.y) * halfB.y
                               + System.Math.Abs(normal.z) * halfB.z;
                contact = curA + stopRel - normal * support;
            }
            DVector3 pa = GetGroupPos(a);
            DVector3 pb = GetGroupPos(b);
            if (vRel >= CollisionExplosionSpeedThreshold)
            {
                RespExplosionCcd++;   // 只读分支计数（CCD 入口，A 不影响；分开记免得混淆）
                long colExplosionClock = PerfProbe.CollisionStageStart();
                TriggerExplosion(a, b, pa, pb, va, vb, normal, vRel, contact, destroyedMissiles);
                PerfProbe.CollisionStageEnd(PerfProbe.ColStageExplosion, colExplosionClock);
            }
            else
            {
                RespImpactCcd++;
                ResolveImpact(a, b, pa, pb, va, vb, normal, vRel, contact, false);
            }
            return true;
        }

        /// <summary>
        /// CCD 体素细化（2026-11-28 P3，旧 part 细化退场）：A 固定在当前位姿，B 沿 prevRel→curRel 相对路径；
        /// 从组扫掠停点 t0 到 1 采样**精确 part 窄相**，找首个真实 part 接触，再二分 8 次。
        /// 采样数上限 32；无 part / 无接触 ⇒ 回组级停点。不依赖体素宿主。
        /// 返回停点相对位移，并输出首个命中处的精确 part 接触（法向/点，世界系）。
        /// </summary>
        private DVector3 RefineTunneledStopToParts(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 curA, DVector3 prevRel, DVector3 curRel, DVector3 groupStopRel,
            out CollisionContactPoint partContact, out bool hasPartContact)
        {
            partContact = default;
            hasPartContact = false;
            DVector3 delta = curRel - prevRel;
            if (delta.sqrMagnitude < 1e-12) return groupStopRel;

            int samples = (int)System.Math.Ceiling(delta.magnitude / 8.0);
            if (samples < 8) samples = 8;
            else if (samples > 32) samples = 32;
            if (DebugDetailedCollision)
                Log.Message($"[CCD part] G{a.GroupId}→G{b.GroupId} 进细化：delta={delta.magnitude:F1}m samples={samples} groupStopRel=({groupStopRel.x:F1},{groupStopRel.y:F1},{groupStopRel.z:F1})");
            CcdRefineEvents++;

            long ccdRefineStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            long colCcdRefineClock = PerfProbe.CollisionStageStart();
            CollisionContactPoint lastContact = default;
            bool hasLastContact = false;
            DVector3 refined = RefineStopBySampling(t =>
            {
                DVector3 rel = prevRel + delta * t;
                if (!TryCollectExactContacts(a, b, curA, curA + rel, GetSpaceGameComp(), voxelCcdScratch))
                    return false;
                if (voxelCcdScratch.Count == 0) return false;
                var c = voxelCcdScratch[0];
                for (int i = 1; i < voxelCcdScratch.Count; i++)
                    if (voxelCcdScratch[i].Penetration > c.Penetration) c = voxelCcdScratch[i];
                lastContact = c;
                hasLastContact = true;
                return true;
            }, prevRel, delta, groupStopRel, samples);

            if (hasLastContact)
            {
                partContact = lastContact;
                hasPartContact = true;
            }

            CcdRefineLastMicros = (System.Diagnostics.Stopwatch.GetTimestamp() - ccdRefineStartTicks)
                * (1_000_000.0 / System.Diagnostics.Stopwatch.Frequency);
            PerfProbe.CollisionStageEnd(PerfProbe.ColStageCcdRefine, colCcdRefineClock);
            return refined;
        }

        /// <summary>
        /// 沿相对路径采样首个命中，再二分细化；返回 `prevRel + delta * firstYes`。
        /// 组停点已命中 ⇒ 原样返回组停点（不再细化）；全程无命中 ⇒ 组停点。
        /// 纯函数 + 委托，便于 headless 用 1D/盒集命中函数测。
        /// </summary>
        internal static DVector3 RefineStopBySampling(Func<double, bool> hitAt,
            DVector3 prevRel, DVector3 delta, DVector3 groupStopRel, int samples, int binaryIters = 8)
        {
            double d2 = delta.sqrMagnitude;
            if (d2 < 1e-12) return groupStopRel;
            double t0 = DVector3.Dot(groupStopRel - prevRel, delta) / d2;
            if (t0 < 0.0) t0 = 0.0;
            else if (t0 > 1.0) t0 = 1.0;
            if (hitAt(t0)) return groupStopRel;

            double lastNo = t0;
            double firstYes = -1.0;
            for (int k = 1; k <= samples; k++)
            {
                double t = t0 + (1.0 - t0) * (k / (double)samples);
                if (hitAt(t)) { firstYes = t; break; }
                lastNo = t;
            }
            if (firstYes < 0.0) return groupStopRel;

            for (int it = 0; it < binaryIters; it++)
            {
                double mid = 0.5 * (lastNo + firstYes);
                if (hitAt(mid)) firstYes = mid;
                else lastNo = mid;
            }
            return prevRel + delta * firstYes;
        }

        /// <summary>
        /// 纯 tunneling 响应：B 的当前盒与 A 盒不重叠，但扫掠路径相交（B 一步从 A 一侧穿到另一侧）。
        /// 用「B 中心射线 vs A 膨胀盒（+B 半宽）」求接触时刻，把 B 精确停在接触点（留 0.1m 余量防嵌入）。
        /// 求交失败（无上一步记录 / 起点已在膨胀盒内）⇒ **不做任何停位**——当前盒已不重叠，
        /// 没有可解的穿透；旧回退 `ApplyTunneledStop(b, pbPrev)` 会把 B 钉回上一位置，
        /// 与残余 0.1m 叠成每 tick 一次的黏着回环（2026-10-17 实测）。
        /// </summary>
        private void ResolveTunneled(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 prevA, DVector3 prevB,
            DVector3 curAMin, DVector3 curAMax, DVector3 curBMin, DVector3 curBMax,
            HashSet<int>? destroyedMissiles = null)
        {
            // **相对** TOI（与相对扫掠同一口径）：B 相对 A 的位移，而不是 B 的绝对位移。
            DVector3 curA = GetGroupPos(a);
            DVector3 curB = GetGroupPos(b);
            RotatingCcdLastPrevAX = prevA.x; RotatingCcdLastPrevBX = prevB.x;
            RotatingCcdLastCurAX = curA.x;  RotatingCcdLastCurBX = curB.x;
            DVector3 prevCenterRel = prevB - prevA;
            DVector3 curCenterRel = curB - curA;
            DVector3 bMinRel = curBMin - curB;
            DVector3 bMaxRel = curBMax - curB;
            DVector3 aMinRel = curAMin - curA;
            DVector3 aMaxRel = curAMax - curA;

            // A（2026-12-11）：旋转对优先走**件级 OBB 扫掠**（插值姿态）。
            // |ω| 门控：非旋转对只多一次 sqrMagnitude 判断，零额外成本；扫到了就跳过组盒停点与旧细化。
            if (TryComputeRotatingPartStop(a, b, prevCenterRel, curCenterRel, curA,
                    out DVector3 rotStopRel, out CollisionContactPoint rotContact))
            {
                RespondTunneled(a, b, rotStopRel, rotContact.Normal, true, rotContact,
                    prevCenterRel, curCenterRel, curBMin, curBMax, destroyedMissiles);
                return;
            }

            if (TryComputeTunneledStopWithNormal(prevCenterRel, curCenterRel, bMinRel, bMaxRel,
                    aMinRel, aMaxRel, out var stopRel, out var normal))
            {
                // CCD 第二层（2026-11-28 P3）：组扫掠命中后，沿相对路径用**体素盒**找第一个真实接触。
                // 组盒停点可能落在两船的空当里；盒级细化把它推到真正的体素表面。无网格 ⇒ 组停点。
                // 计时在 `RefineTunneledStopToParts` 内部记 `ColStageCcdRefine`（这里不重复计）。
                stopRel = RefineTunneledStopToParts(a, b, curA, prevCenterRel, curCenterRel, stopRel,
                    out var partContact, out bool hasPartContact);
                // 精确 part 命中时，法向/接触点用 part 的；否则回组盒法向。
                if (hasPartContact) normal = partContact.Normal;
                RespondTunneled(a, b, stopRel, normal, hasPartContact, partContact,
                    prevCenterRel, curCenterRel, curBMin, curBMax, destroyedMissiles);
                return;
            }
            else if (DebugDetailedCollision)
            {
                Log.Message($"[CCD探针] G{a.GroupId}→G{b.GroupId} TryCompute=false｜prevRel=({prevCenterRel.x:F1},{prevCenterRel.y:F1},{prevCenterRel.z:F1}) curRel=({curCenterRel.x:F1},{curCenterRel.y:F1},{curCenterRel.z:F1})｜网格={HasVoxelGrid(a)}/{HasVoxelGrid(b)}｜pending={VoxelHostBinding.IsPending(a.GroupId)}/{VoxelHostBinding.IsPending(b.GroupId)}");
            }
        }

        /// <summary>
        /// 计算 tunneling 停点：B 中心从 prev 直线移动到 cur（一步位移 dir），
        /// 与「A 盒膨胀 B 半宽」（B 中心不可进入区）求交，停在其表面（留 0.1m 余量）。
        /// 纯静态，便于单元测试验证物理正确性。
        /// </summary>
        internal static bool TryComputeTunneledStop(DVector3 prevCenter, DVector3 curCenter,
            DVector3 curBMin, DVector3 curBMax, DVector3 aMin, DVector3 aMax, out DVector3 stopPos)
            => TryComputeTunneledStopWithNormal(prevCenter, curCenter, curBMin, curBMax, aMin, aMax,
                out stopPos, out _);

        /// <summary>
        /// 同 <see cref="TryComputeTunneledStop"/>，并给出**接触面外法线**（A→B，世界系；碰6 响应用）。
        /// 法线 = 射线进入膨胀盒时的那个面（与运动方向反向）；歧义时退化为"B 中心 − A 中心"。
        /// </summary>
        internal static bool TryComputeTunneledStopWithNormal(DVector3 prevCenter, DVector3 curCenter,
            DVector3 curBMin, DVector3 curBMax, DVector3 aMin, DVector3 aMax,
            out DVector3 stopPos, out DVector3 normal)
        {
            stopPos = default;
            normal = DVector3.zero;
            DVector3 dir = curCenter - prevCenter;
            double dirLen = dir.magnitude;
            if (dirLen <= 0.01) return false;
            DVector3 halfB = (curBMax - curBMin) * 0.5;
            DVector3 expandMin = aMin - halfB;
            DVector3 expandMax = aMax + halfB;

            // 起点已在膨胀盒内 ⇒ 没有"进入面"。这是上一步停在接触点（留 0.1m 余量）的接续帧，
            // 不是新的 tunneling；若继续算，RayAabb 会以 t=0 命中、把 B 反复钉回旧相对位置
            // （2026-10-17 实测：爆炸把 A 推走时，B 每步被拖行 ≈536m，表现为"黏着"）。
            if (prevCenter.x > expandMin.x && prevCenter.x < expandMax.x
                && prevCenter.y > expandMin.y && prevCenter.y < expandMax.y
                && prevCenter.z > expandMin.z && prevCenter.z < expandMax.z)
                return false;

            if (!RayAabb(prevCenter, dir, expandMin, expandMax, out double tHit)) return false;
            double tStop = Math.Max(0.0, tHit - 0.1 / dirLen);
            stopPos = prevCenter + dir * tStop;

            DVector3 entry = prevCenter + dir * tHit;
            double dx = Math.Min(System.Math.Abs(entry.x - expandMin.x), System.Math.Abs(entry.x - expandMax.x));
            double dy = Math.Min(System.Math.Abs(entry.y - expandMin.y), System.Math.Abs(entry.y - expandMax.y));
            double dz = Math.Min(System.Math.Abs(entry.z - expandMin.z), System.Math.Abs(entry.z - expandMax.z));
            if (dx <= dy && dx <= dz)
                normal = new DVector3(entry.x >= (expandMin.x + expandMax.x) * 0.5 ? 1.0 : -1.0, 0, 0);
            else if (dy <= dz)
                normal = new DVector3(0, entry.y >= (expandMin.y + expandMax.y) * 0.5 ? 1.0 : -1.0, 0);
            else
                normal = new DVector3(0, 0, entry.z >= (expandMin.z + expandMax.z) * 0.5 ? 1.0 : -1.0);

            if (normal.sqrMagnitude < 0.5)
            {
                DVector3 fallback = curCenter - (aMin + aMax) * 0.5;
                normal = fallback.sqrMagnitude > 1e-12 ? fallback.normalized : (-dir).normalized;
            }
            return true;
        }

        private void ApplyTunneledStop(SpaceEntityGroup b, DVector3 stopPos, int aGroupId)
        {
            // 圆轨组的位置是解析的（GetCircularPositionAtTick），改 CurrentOrbit.position 无效；
            // 必须退出圆轨后停位才能生效（否则 tunneling 对圆轨目标无效，快速船照样穿过）
            if (b.IsCircularOrbit)
                b.ExitCircularOrbit();
            b.CurrentOrbit.positionSystem = (SystemVec3)stopPos;
            b.OrbitDirty = true;
            shipPrevPositions[b.GroupId] = stopPos;
            shipLastPositions[b.GroupId] = stopPos;
            if (DebugDetailedCollision)
            {
                Log.Message($"[ShipCollision] G{aGroupId} vs G{b.GroupId} tunneling 捕获：G{b.GroupId} 停于接触点 ({stopPos.x:F0},{stopPos.y:F0},{stopPos.z:F0})m");
            }
        }

        /// <summary>slab 法射线-AABB 求交：origin + t·dir（t∈[0,1]，dir 为实际位移向量 → t 即位移比例）。</summary>
        internal static bool RayAabb(DVector3 origin, DVector3 dir, DVector3 bmin, DVector3 bmax, out double tHit)
        {
            tHit = 0.0;
            double tmin = 0.0, tmax = 1.0; // 只关心当前物理步内的命中
            if (Math.Abs(dir.x) < 1e-12)
            {
                if (origin.x < bmin.x || origin.x > bmax.x) return false;
            }
            else
            {
                double t1 = (bmin.x - origin.x) / dir.x;
                double t2 = (bmax.x - origin.x) / dir.x;
                if (t1 > t2) { double tmp = t1; t1 = t2; t2 = tmp; }
                tmin = Math.Max(tmin, t1);
                tmax = Math.Min(tmax, t2);
                if (tmin > tmax) return false;
            }
            if (Math.Abs(dir.y) < 1e-12)
            {
                if (origin.y < bmin.y || origin.y > bmax.y) return false;
            }
            else
            {
                double t1 = (bmin.y - origin.y) / dir.y;
                double t2 = (bmax.y - origin.y) / dir.y;
                if (t1 > t2) { double tmp = t1; t1 = t2; t2 = tmp; }
                tmin = Math.Max(tmin, t1);
                tmax = Math.Min(tmax, t2);
                if (tmin > tmax) return false;
            }
            if (Math.Abs(dir.z) < 1e-12)
            {
                if (origin.z < bmin.z || origin.z > bmax.z) return false;
            }
            else
            {
                double t1 = (bmin.z - origin.z) / dir.z;
                double t2 = (bmax.z - origin.z) / dir.z;
                if (t1 > t2) { double tmp = t1; t1 = t2; t2 = tmp; }
                tmin = Math.Max(tmin, t1);
                tmax = Math.Min(tmax, t2);
                if (tmin > tmax) return false;
            }
            tHit = tmin;
            return true;
        }

        /// <summary>轴对齐盒重叠：三轴重叠量均 > 0 即重叠。</summary>
        internal static bool AabbOverlap(DVector3 aMin, DVector3 aMax, DVector3 bMin, DVector3 bMax,
            out double ox, out double oy, out double oz)
        {
            // 窄相内层是 nA×nB 次调用，绝大多数 part 对在 X 轴就分开 ⇒ 逐轴早退（少 2/3 的
            // min/max 运算）。false 时 oy/oz 不保证有值；现有调用方都只在 true 分支读它们。
            ox = Math.Min(aMax.x, bMax.x) - Math.Max(aMin.x, bMin.x);
            if (ox <= 0) { oy = 0; oz = 0; return false; }
            oy = Math.Min(aMax.y, bMax.y) - Math.Max(aMin.y, bMin.y);
            if (oy <= 0) { oz = 0; return false; }
            oz = Math.Min(aMax.z, bMax.z) - Math.Max(aMin.z, bMin.z);
            return oz > 0;
        }

        /// <summary>组形状戳：组旋转 + entity.Position/partSetVersion/IsCollidable；原地旋转也触发 CombatGrid 格更新。</summary>
        private int GroupShapeStamp(SpaceEntityGroup group, SpaceGameComp spaceGame)
        {
            int stamp = group.entitySetVersion * 397;
            DQuaternion rot = PartGeometry.EffectiveRotation(group.CurrentOrbit.rotation);
            stamp = stamp * 31 + rot.x.GetHashCode();
            stamp = stamp * 31 + rot.y.GetHashCode();
            stamp = stamp * 31 + rot.z.GetHashCode();
            stamp = stamp * 31 + rot.w.GetHashCode();
            foreach (int eid in group.GetEntityIds())
            {
                var e = spaceGame.GetEntityById(eid);
                if (e == null) { stamp = stamp * 31 + 1; continue; }
                stamp = stamp * 31 + e.partSetVersion;
                stamp = stamp * 31 + (e.IsCollidable ? 1 : 0);
                stamp = stamp * 31 + e.Position.x.GetHashCode();
                stamp = stamp * 31 + e.Position.y.GetHashCode();
                stamp = stamp * 31 + e.Position.z.GetHashCode();
            }
            return stamp;
        }

        private double GetGroupRadius(SpaceEntityGroup group)        {
            var spaceGame = GetSpaceGameComp();
            double r = 1000.0;
            if (spaceGame == null) return r;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = spaceGame.GetEntityById(eid);
                if (entity == null) continue;
                // 宽相球半径（保守）：实体 AABB 半对角 + 实体在组内的位置偏移。
                entity.GetBroadphaseAabb(out var eMin, out var eMax);
                double er = (eMax - eMin).magnitude * 0.5 + entity.Position.magnitude;
                if (er > r) r = er;
            }
            return r;
        }

        /// <summary>碰撞宽相 AABB（保守，O(8)/实体）；紧 AABB 只给无网格组盒接触。</summary>
        private void GetGroupBroadphaseAabb(SpaceEntityGroup group, DVector3 groupPos, SpaceGameComp spaceGame,
            out DVector3 min, out DVector3 max)
        {
            min = groupPos;
            max = groupPos;
            bool has = false;
            DQuaternion groupRot = PartGeometry.EffectiveRotation(group.CurrentOrbit.rotation);
            foreach (int eid in group.GetEntityIds())
            {
                var entity = spaceGame.GetEntityById(eid);
                if (entity == null || !entity.IsCollidable) continue;
                entity.GetBroadphaseAabb(out var relMin, out var relMax);
                DVector3 eMin = groupPos + DVector3.Rotate(entity.Position, groupRot) + relMin;
                DVector3 eMax = groupPos + DVector3.Rotate(entity.Position, groupRot) + relMax;
                if (!has) { min = eMin; max = eMax; has = true; }
                else
                {
                    min = new DVector3(Math.Min(min.x, eMin.x), Math.Min(min.y, eMin.y), Math.Min(min.z, eMin.z));
                    max = new DVector3(Math.Max(max.x, eMax.x), Math.Max(max.y, eMax.y), Math.Max(max.z, eMax.z));
                }
            }
        }

        private void GetGroupAabbSystem(SpaceEntityGroup group, DVector3 groupPos, SpaceGameComp spaceGame,
            out DVector3 min, out DVector3 max)
        {
            min = groupPos;
            max = groupPos;
            bool has = false;
            DQuaternion groupRot = PartGeometry.EffectiveRotation(group.CurrentOrbit.rotation);
            foreach (int eid in group.GetEntityIds())
            {
                var entity = spaceGame.GetEntityById(eid);
                if (entity == null || !entity.IsCollidable) continue;
                // 旋转后的世界轴对齐包围盒（覆盖倾斜姿态）
                entity.GetAabbSystem(out var relMin, out var relMax);
                DVector3 eMin = groupPos + DVector3.Rotate(entity.Position, groupRot) + relMin;
                DVector3 eMax = groupPos + DVector3.Rotate(entity.Position, groupRot) + relMax;
                if (!has) { min = eMin; max = eMax; has = true; }
                else
                {
                    min = new DVector3(Math.Min(min.x, eMin.x), Math.Min(min.y, eMin.y), Math.Min(min.z, eMin.z));
                    max = new DVector3(Math.Max(max.x, eMax.x), Math.Max(max.y, eMax.y), Math.Max(max.z, eMax.z));
                }
            }
        }

        /// <summary>
        /// 获取 Group 当前世界系速度。圆轨返回解析切向速度（懒缓存）；绕卫星（月球）时补中心天体公转速度。
        /// </summary>
        internal DVector3 GetGroupVelocity(SpaceEntityGroup group)
        {
            if (group.IsCircularOrbit)
            {
                double physicsTick = TimeScaleManager.GetPhysicsTickSafe();
                return group.GetCircularVelocityAtTick(physicsTick);
            }
            return group.CurrentOrbit.velocitySystem.v;   // 批6 S3-3c：读带系字段
        }

        /// <summary>
        /// 碰撞动量交换用的质量（2026-10-17 用户裁定：**燃料参与碰撞动量交换**）：
        /// 干质量（部件结构） + 推进源当前工质质量；下限 1 kg。
        /// </summary>
        internal static double CollisionMassKg(double dryMassKg, double propellantMassKg)
            => Math.Max(dryMassKg + propellantMassKg, 1.0);

        private double GetGroupMass(SpaceEntityGroup group)
        {
            var spaceGame = GetSpaceGameComp();
            double m = 0.0;
            if (spaceGame != null)
            {
                foreach (int eid in group.GetEntityIds())
                {
                    var entity = spaceGame.GetEntityById(eid);
                    if (entity == null) continue;
                    m += entity.TotalMass;
                }
                // 燃料参与碰撞动量交换（2026-10-17 用户裁定）；有图/无图推进源都由聚合器统一给出。
                var src = spaceGame.GetGroupPropulsionSource(group);
                if (src != null)
                    m += src.TotalPropellantMass;
            }
            return CollisionMassKg(m, 0.0);
        }

        /// <summary>
        /// 速度冲量（碰撞动量交换/爆炸径向）入合冲量累积器：物理步首由 SpaceGameComp
        /// 统一施加到速度。任何速度修正都需先退出圆轨（圆轨是解析位置，速度修正会被覆盖）；
        /// 位置分离（防穿透）保持即时，不在此处理。
        /// </summary>
        private void ApplyGroupVelocity(SpaceEntityGroup group, DVector3 newVel)
        {
            if (group.IsCircularOrbit)
                group.ExitCircularOrbit();
            DVector3 delta = newVel - group.CurrentOrbit.velocitySystem.v;
            if (delta.sqrMagnitude <= 0.0) return;
            group.pendingImpulse += delta;
        }

        /// <summary>
        /// AABB 位置分离：三轴同时推开（各推 overlap/2），一次收敛。
        /// 只推最短轴会导致其他轴仍重叠、下一帧重复触发（刷屏 + 重复冲量）。
        /// </summary>
        /// <summary>
        /// 组级 AABB 最小穿透轴（碰1；part 对找不到时回退）。返回单位轴（A→B 方向），`depth` = 该轴重叠量。
        /// 与"质心连线"不同：贴在斜面上时法线由**接触几何**决定，而不是两船中心连线。
        /// </summary>
        internal static DVector3 MinPenetrationAxis(double ox, double oy, double oz, DVector3 pa, DVector3 pb, out double depth)
        {
            if (ox <= oy && ox <= oz)
            {
                depth = ox;
                return new DVector3(pb.x >= pa.x ? 1.0 : -1.0, 0.0, 0.0);
            }
            if (oy <= oz)
            {
                depth = oy;
                return new DVector3(0.0, pb.y >= pa.y ? 1.0 : -1.0, 0.0);
            }
            depth = oz;
            return new DVector3(0.0, 0.0, pb.z >= pa.z ? 1.0 : -1.0);
        }

        /// <summary>
        /// 组级冲击法线符号归一（2026-10-17 S1 间歇性回归的治本）：
        /// part 窄相返回的是"最深 part 对 A→B"法线，但当两侧零件**交错**、或接触盒中心
        /// **完全重合**（SAT 的 `delta≈0`，轴符号按轴序退化）时，这个法线可能与组心连线相反。
        /// 组级冲量与位置分离都以组心连线（`centerDelta = posB - posA`）为准；
        /// 组心重合（`centerDelta≈0`）时无方向可依，保留原法线交给"一步跨过"/相对速度判据。
        /// </summary>
        internal static DVector3 AlignImpactNormal(DVector3 normal, DVector3 centerDelta)
        {
            if (centerDelta.sqrMagnitude > 0.0 && DVector3.Dot(normal, centerDelta) < 0.0)
                return -normal;
            return normal;
        }

        /// <summary>
        /// **撞击接近速度的稳健化**（2026-11-28，授权件《后端变更授权-20261128-爆炸判据重写》）。
        ///
        /// 问题：`vRel = dot(Δv, nDir)`，而 `nDir` 是"最小穿透轴"。深重叠时该轴会翻到**横向**
        /// （两船横向尺寸一致时尤甚）⇒ `vRel≈0` ⇒ 该炸不炸、该弹不弹（headless 复现：
        /// 120×20×20 重叠 25/40/70 m、Δv=55 ⇒ 法向 Y、vRel=0）。
        ///
        /// 判据：所选法向只解释不到 **5%** 的接近运动、且组心连线方向的接近分量更大时，
        /// 把法向换成组心连线并返回其分量；其余情况**原样返回**（常规碰撞逐位不变）。
        /// 两个碰撞入口（接触 / CCD）共用本函数。
        /// </summary>
        internal static double ResolveImpactSpeed(ref DVector3 normal, DVector3 deltaV, DVector3 centerDelta)
        {
            double v = DVector3.Dot(deltaV, normal);
            double mag = deltaV.magnitude;
            if (v < 0.0 || mag < 1e-9 || centerDelta.sqrMagnitude <= 1e-18) return v;   // 只放行"接近或静止"（v=0 正是退化情形，必须继续判）

            var dir = centerDelta * (1.0 / centerDelta.magnitude);
            double vc = DVector3.Dot(deltaV, dir);
            if (v < 0.05 * mag && vc > v)
            {
                normal = dir;
                return vc;
            }
            return v;
        }

        /// <summary>
        /// 球快筛的扫掠版：相对路径线段 `start→end` 到原点（A 参考系）的最近距离是否 ≤ 半径和。
        /// 只看步末距离会在「一步跨过」时把真实穿越整对拒掉（10 km/s / 2 s 步 = 20 km）。
        /// </summary>
        internal static bool SegmentHitsSphere(DVector3 start, DVector3 end, double radiusSquared)
        {
            if (!(radiusSquared > 0.0)) return false;
            DVector3 d = end - start;
            double dd = d.sqrMagnitude;
            double t = dd > 1e-18 ? -DVector3.Dot(start, d) / dd : 0.0;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            DVector3 closest = start + d * t;
            return closest.sqrMagnitude <= radiusSquared;
        }

        /// <summary>
        /// 体素盒路径：双方都有体素宿主时**完全接管**（含零接触）。
        /// 返回 true = 已接管，调用方不要再跑旧路径。
        /// 位姿口径：`pa`/`pb` 用调用方本步的组位置（含圆轨解析位置 + 扫掠口径），**不用** `a.Position`；
        /// 姿态用 `CurrentOrbit.rotation`，与旧 part 窄相同源。
        /// </summary>
        private static bool TryCollectVoxelContacts(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, List<CollisionContactPoint> sink, bool count = true)
        {
            var partA = VoxelPartRegistry.Get(a.GroupId);
            var partB = VoxelPartRegistry.Get(b.GroupId);
            if (partA?.Grid == null || partB?.Grid == null) return false;

            var rotA = a.CurrentOrbit.rotation;
            var rotB = b.CurrentOrbit.rotation;
            var boxA = pa + DVector3.Rotate(partA.LocalOffset, rotA);
            var boxB = pb + DVector3.Rotate(partB.LocalOffset, rotB);

            Span<CollisionContactPoint> buf = stackalloc CollisionContactPoint[VoxelBoxCollision.MaxContacts];
            int n = VoxelBoxCollision.Resolve(
                VoxelBoxSet.Of(partA.Grid), boxA, rotA,
                VoxelBoxSet.Of(partB.Grid), boxB, rotB, buf);

            sink.Clear();
            for (int i = 0; i < n; i++)
            {
                var c = buf[i];
                c.Point = boxA + DVector3.Rotate(c.Point, rotA);
                c.Normal = DVector3.Rotate(c.Normal, rotA);
                sink.Add(c);
            }
            if (count && VoxelProbeEnabled)
            {
                VoxelProbePairs++;
                VoxelProbeStepSerial++;
                if (VoxelProbeContacts.Count == 0)
                    for (int i = 0; i < n; i++) VoxelProbeContacts.Add(sink[i]);
                VoxelProbeLastContacts.Clear();
                for (int i = 0; i < sink.Count; i++) VoxelProbeLastContacts.Add(sink[i]);
            }
            if (count) VoxelHandledCount++;
            return true;
        }

        /// <summary>验收专用入口：把私有分派暴露给游戏内一键验收（不产生物理响应，不计数）。</summary>
        internal static bool TryCollectVoxelContactsForAcceptance(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, List<CollisionContactPoint> sink)
            => TryCollectVoxelContacts(a, b, pa, pb, sink, count: false);

        /// <summary>验收专用入口：体素×单盒（无网格船 part box）接管，不产生物理响应。</summary>
        internal static bool TryCollectVoxelBoxContactsForAcceptance(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, SpaceGameComp spaceGame, List<CollisionContactPoint> sink)
            => TryCollectVoxelBoxContacts(a, b, pa, pb, spaceGame, sink, count: false);

        private const int MaxMixedParts = 512;
        private const double MaxMixedPartHalfExtent = 64.0;
        private const long MaxMixedTotalCells = 2_000_000;

        /// <summary>
        /// 混合窄相（2026-11-29，授权件《体素盒窄相接线》）：体素宿主 × 无网格船的 part box。
        /// 对无网格船的每个 part 调 `VoxelGridBoxQuery`（网格 × 单盒，15 轴 SAT），
        /// 输出在网格局部系 ⇒ 变换到世界；体素侧是 B 时翻转法线保持 A→B。
        /// 返回 true = 已接管（零接触也算，调用方 continue）；false = 护栏/无网格，
        /// 调用方退回组 AABB。
        /// </summary>
        private static bool TryCollectVoxelBoxContacts(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, SpaceGameComp spaceGame, List<CollisionContactPoint> sink, bool count = true)
        {
            bool hasGridA = HasVoxelGrid(a);
            bool hasGridB = HasVoxelGrid(b);
            if (hasGridA == hasGridB) return false;   // 双方都有/都没有：不归本路径
            if (spaceGame == null) return false;

            var voxelGroup = hasGridA ? a : b;
            var boxGroup = hasGridA ? b : a;
            var voxelPos = hasGridA ? pa : pb;
            var boxPos = hasGridA ? pb : pa;
            var voxelPart = VoxelPartRegistry.Get(voxelGroup.GroupId);
            var grid = voxelPart?.Grid;
            if (grid == null) return false;

            var voxelRot = voxelGroup.CurrentOrbit.rotation;
            var gridPos = voxelPos + DVector3.Rotate(voxelPart.LocalOffset, voxelRot);

            sink.Clear();
            Span<CollisionContactPoint> buf = stackalloc CollisionContactPoint[VoxelBoxCollision.MaxContacts];
            Span<CollisionContactPoint> best = stackalloc CollisionContactPoint[VoxelBoxCollision.MaxContacts];
            int bestCount = 0;
            int partCount = 0;
            long estimatedCells = 0;

            foreach (int eid in boxGroup.GetEntityIds())
            {
                var entity = spaceGame.GetEntityById(eid);
                if (entity == null || !entity.IsCollidable || entity.Parts == null) continue;
                var entityRot = PartGeometry.EffectiveRotation(entity.Rotation);

                for (int i = 0; i < entity.Parts.Count; i++)
                {
                    var part = entity.Parts[i];
                    if (part == null || part.noCollide) continue;
                    partCount++;
                    if (partCount > MaxMixedParts) return false;

                    var half = new DVector3(
                        Math.Abs(part.boundsSizeShip.x) * 0.5,
                        Math.Abs(part.boundsSizeShip.y) * 0.5,
                        Math.Abs(part.boundsSizeShip.z) * 0.5);
                    if (half.magnitude > MaxMixedPartHalfExtent) return false;

                    // 粗估扫描格数：大件/多件直接回组盒，避免一格一格的 SAT 爆掉物理步。
                    estimatedCells += (long)((2.0 * half.x + 2.0) * (2.0 * half.y + 2.0) * (2.0 * half.z + 2.0));
                    if (estimatedCells > MaxMixedTotalCells) return false;

                    var partRot = PartGeometry.EffectiveRotation(part.rotationShip);
                    // 2026-11-29：盒中心 = 零件世界位（唯一收口）；姿态仍用"实体绝对姿态 × 件姿态"。
                    // 2026-12-20：盒中心取物理包络中心（含 boundsCenterShip，地图件 y +2.5）。
                    var boxCenter = PartWorld.PartBoundsCenterWorldPos(boxPos,
                        PartGeometry.EffectiveRotation(boxGroup.CurrentOrbit.rotation), entity, part);
                    var boxRot = entityRot * partRot;

                    int n = VoxelGridBoxQuery.Resolve(grid, gridPos, voxelRot,
                        boxCenter, boxRot, half, buf);
                    if (n <= 0) continue;

                    // 每个 part 取最深接触；整对保留最深 8 个（与 VoxelBoxCollision.MaxContacts 同口径）。
                    int deepest = 0;
                    for (int k = 1; k < n; k++)
                        if (buf[k].Penetration > buf[deepest].Penetration) deepest = k;

                    var c = buf[deepest];
                    // VoxelGridBoxQuery 的 Point = cellCenter + n*0.5，n 是 box→grid；
                    // 减 n 把点从“背面”移到朝向 box 的那一面，再变换到世界。
                    c.Point = c.Point - c.Normal;
                    c.Point = gridPos + DVector3.Rotate(c.Point, voxelRot);
                    c.Normal = DVector3.Rotate(c.Normal, voxelRot);
                    // 原始法线是 box→grid（B→A）；体素侧是 A 时要翻成 A→B。
                    if (hasGridA) c.Normal = -c.Normal;
                    InsertTopContact(best, ref bestCount, c);
                }
            }

            for (int i = 0; i < bestCount; i++) sink.Add(best[i]);
            if (count) VoxelBoxHandledCount++;
            return true;
        }

        private static void InsertTopContact(Span<CollisionContactPoint> best, ref int count, in CollisionContactPoint c)
        {
            if (count < best.Length)
            {
                best[count++] = c;
                return;
            }
            int worst = 0;
            for (int i = 1; i < count; i++)
                if (best[i].Penetration < best[worst].Penetration) worst = i;
            if (c.Penetration > best[worst].Penetration) best[worst] = c;
        }

        /// <summary>
        /// **2b：单 Mappart 船的船-船精确体素**（2026-11-30）。任一方是“有块的单 Mappart 船”且双方宿主就绪
        /// ⇒ 用体素×体素（地图块 × 对方 parts 盒网格）接管；否则返回 false 走原 part 窄相。
        /// 多 part 船里的 Mappart 不在此列（仍是外 box）。
        /// </summary>
        private static bool TryCollectMapHullContacts(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, SpaceGameComp? spaceGame, List<CollisionContactPoint> sink)
        {
            if (!VoxelShipSource.IsMapHullGroup(a, spaceGame) && !VoxelShipSource.IsMapHullGroup(b, spaceGame))
                return false;
            // 宿主还没就绪（pending/退化）：退回 part 窄相（Mappart 用外 box，保守，不产生假空当）。
            if (!HasVoxelGrid(a) || !HasVoxelGrid(b)) return false;
            return TryCollectVoxelContacts(a, b, pa, pb, sink, count: false);
        }

        /// <summary>投影重取：双方网格 → 体素盒；混合 → 体素×单盒；否则 false。</summary>
        private bool TryCollectAnyContacts(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, List<CollisionContactPoint> sink)
        {
            bool hasGridA = HasVoxelGrid(a);
            bool hasGridB = HasVoxelGrid(b);
            if (hasGridA && hasGridB)
                return TryCollectVoxelContacts(a, b, pa, pb, sink, count: false);
            if (hasGridA || hasGridB)
                return TryCollectVoxelBoxContacts(a, b, pa, pb, GetSpaceGameComp(), sink, count: false);
            return false;
        }

        /// <summary>该组是否有体素网格（无副作用）。</summary>
        private static bool HasVoxelGrid(SpaceEntityGroup group)
            => VoxelPartRegistry.Get(group.GroupId)?.Grid != null;

        /// <summary>盒流形最深接触 → 组级 `nDir/contactPoint`（盒法线已是 A→B；并列取先出现者）。</summary>
        internal static bool TryTakeDeepestContact(List<CollisionContactPoint> contacts,
            out DVector3 normal, out DVector3 point)
        {
            normal = DVector3.zero;
            point = DVector3.zero;
            if (contacts == null || contacts.Count == 0) return false;
            int best = 0;
            for (int i = 1; i < contacts.Count; i++)
                if (contacts[i].Penetration > contacts[best].Penetration) best = i;
            normal = contacts[best].Normal;
            point = contacts[best].Point;
            return true;
        }

        /// <summary>船-船碰撞分派结果（P1：旧窄相退场后只剩这三条路）。</summary>
        internal enum ShipCollisionPath
        {
            Voxel,
            VoxelBox,
            PendingHost,
            NoGridGroupFallback,
        }

        /// <summary>
        /// 纯分派判定（headless 可测）：双方都有网格 ⇒ 体素；任一方有网格 ⇒ 体素×单盒；
        /// 双方都无网格且宿主未就绪 ⇒ 本步跳过；其余（永久无网格）⇒ 组盒回退。
        /// 顺序必须与生产一致：网格判定优先于 pending。
        /// </summary>
        internal static ShipCollisionPath ClassifyShipCollisionPath(
            bool hasGridA, bool hasGridB, bool pendingA, bool pendingB)
        {
            if (hasGridA && hasGridB) return ShipCollisionPath.Voxel;
            if (hasGridA || hasGridB) return ShipCollisionPath.VoxelBox;
            if (pendingA || pendingB) return ShipCollisionPath.PendingHost;
            return ShipCollisionPath.NoGridGroupFallback;
        }

        /// <summary>
        /// 组盒回退接触（headless 可测）：当前盒必须重叠；法线取 `MinPenetrationAxis`（组心符号），
        /// 接触点取重叠盒中心。与 `CheckShipCollisions` 的 no-grid 分支同一算式/次序。
        /// </summary>
        internal static bool TryBuildGroupFallbackContact(
            DVector3 curAMin, DVector3 curAMax, DVector3 curBMin, DVector3 curBMax,
            DVector3 pa, DVector3 pb,
            out DVector3 normal, out DVector3 point, out double depth)
        {
            normal = DVector3.zero;
            point = DVector3.zero;
            depth = 0.0;
            if (!AabbOverlap(curAMin, curAMax, curBMin, curBMax, out double ox, out double oy, out double oz))
                return false;
            depth = Math.Min(ox, Math.Min(oy, oz));
            normal = MinPenetrationAxis(ox, oy, oz, pa, pb, out _);
            DVector3 oMin = DVector3.Max(curAMin, curBMin);
            DVector3 oMax = DVector3.Min(curAMax, curBMax);
            point = (oMin + oMax) * 0.5;
            return true;
        }

        private void SeparatePositions(SpaceEntityGroup a, SpaceEntityGroup b, DVector3 n, double depth)
        {
            if (PerfProbe.Enabled) PerfProbe.NoteContact(); // 探针：接触解算唯一收口（验收器碰撞阶段判据）
            if (a.IsCircularOrbit) a.ExitCircularOrbit();
            if (b.IsCircularOrbit) b.ExitCircularOrbit();

            // 碰5：质量反比分离（轻的多走、重的少走；总质量退化时各半）
            double ma = GetGroupMass(a);
            double mb = GetGroupMass(b);
            double total = ma + mb;
            double wa = total > 0 ? mb / total : 0.5;
            double wb = total > 0 ? ma / total : 0.5;
            DVector3 beforeA = a.CurrentOrbit.positionSystem.v;
            DVector3 beforeB = b.CurrentOrbit.positionSystem.v;
            a.CurrentOrbit.positionSystem = a.CurrentOrbit.positionSystem - (SystemVec3)(n * (depth * wa));
            b.CurrentOrbit.positionSystem = b.CurrentOrbit.positionSystem + (SystemVec3)(n * (depth * wb));

            a.OrbitDirty = true;
            b.OrbitDirty = true;

            if (DebugDetailedCollision)
            {
                DVector3 afterA = a.CurrentOrbit.positionSystem.v;
                DVector3 afterB = b.CurrentOrbit.positionSystem.v;
                Log.Message($"[分离诊断] G{a.GroupId}/G{b.GroupId} 轴=({n.x:F2},{n.y:F2},{n.z:F2}) 深度={depth:F3}m " +
                    $"A前=({beforeA.x:F1},{beforeA.y:F1},{beforeA.z:F1}) A后=({afterA.x:F1},{afterA.y:F1},{afterA.z:F1}) " +
                    $"B前=({beforeB.x:F1},{beforeB.y:F1},{beforeB.z:F1}) B后=({afterB.x:F1},{afterB.y:F1},{afterB.z:F1}) " +
                    $"pending=({a.pendingImpulse.x:F2},{a.pendingImpulse.y:F2},{a.pendingImpulse.z:F2})/" +
                    $"({b.pendingImpulse.x:F2},{b.pendingImpulse.y:F2},{b.pendingImpulse.z:F2}) " +
                    $"v=({a.CurrentOrbit.velocitySystem.x:F2},{a.CurrentOrbit.velocitySystem.y:F2},{a.CurrentOrbit.velocitySystem.z:F2})/" +
                    $"({b.CurrentOrbit.velocitySystem.x:F2},{b.CurrentOrbit.velocitySystem.y:F2},{b.CurrentOrbit.velocitySystem.z:F2})");
            }

            // 分离后立即刷新扫掠基准：否则下拍并集含"分离前位置"，会误报重叠并反复分离。
            // 必须同时更新 shipLastPositions，否则下个 SyncAllShipsToGrid 会用分离前的旧值
            // 覆盖 shipPrevPositions（扫掠并集又含分离前位置）。
            shipPrevPositions[a.GroupId] = a.CurrentOrbit.positionSystem.v;
            shipPrevPositions[b.GroupId] = b.CurrentOrbit.positionSystem.v;
            shipLastPositions[a.GroupId] = a.CurrentOrbit.positionSystem.v;
            shipLastPositions[b.GroupId] = b.CurrentOrbit.positionSystem.v;
        }

        /// <summary>
        /// **碰撞位置分离唯一收口**：重新读取两组当前 AABB，选最小正重叠轴，按该轴全深度 + 0.01m
        /// 推出。推完至少一轴重叠归零 ⇒ 组 AABB 不再重叠；不依赖 part 对法线/深度是否等于组盒剩余量。
        /// </summary>
        private void SeparateByGroupAabb(SpaceEntityGroup a, SpaceEntityGroup b)
        {
            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null) return;
            DVector3 pa = GetGroupPos(a);
            DVector3 pb = GetGroupPos(b);
            GetGroupAabbSystem(a, pa, spaceGame, out DVector3 amin, out DVector3 amax);
            GetGroupAabbSystem(b, pb, spaceGame, out DVector3 bmin, out DVector3 bmax);
            if (!AabbOverlap(amin, amax, bmin, bmax, out double ox, out double oy, out double oz))
                return;

            DVector3 axis = MinPenetrationAxis(ox, oy, oz, pa, pb, out double depth);
            SeparatePositions(a, b, axis, depth + 0.01);
        }

        /// <summary>
        /// 残余组盒分离：沿 X/Y/Z 每个**正重叠轴**各推一次（各推全重叠 + 0.01m）。
        /// 只用于“仍有 part 接触、但单接触法线已推完”的残余，例如侧靠多 part 船；
        /// 正常单接触/远场碰撞不会用到。
        /// </summary>
        private void SeparateByGroupAabbAllAxes(SpaceEntityGroup a, SpaceEntityGroup b)
        {
            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null) return;
            DVector3 pa = GetGroupPos(a);
            DVector3 pb = GetGroupPos(b);
            GetGroupAabbSystem(a, pa, spaceGame, out DVector3 amin, out DVector3 amax);
            GetGroupAabbSystem(b, pb, spaceGame, out DVector3 bmin, out DVector3 bmax);
            if (!AabbOverlap(amin, amax, bmin, bmax, out double ox, out double oy, out double oz))
                return;

            if (ox > 0.0)
                SeparatePositions(a, b, new DVector3(pb.x >= pa.x ? 1.0 : -1.0, 0, 0), ox + 0.01);
            if (oy > 0.0)
                SeparatePositions(a, b, new DVector3(0, pb.y >= pa.y ? 1.0 : -1.0, 0), oy + 0.01);
            if (oz > 0.0)
                SeparatePositions(a, b, new DVector3(0, 0, pb.z >= pa.z ? 1.0 : -1.0), oz + 0.01);
        }

        /// <summary>
        /// 按当前 part 接触点做位置修正：每个接触点沿其法线推 `max(穿透, 0.001)m`。
        /// 没有 contactScratch（组级回退）时退回组 AABB 分离。
        /// </summary>
        private void SeparateByContacts(SpaceEntityGroup a, SpaceEntityGroup b)
        {
            if (contactScratch.Count == 0)
            {
                SeparateByGroupAabb(a, b);
                return;
            }

            for (int i = 0; i < contactScratch.Count; i++)
            {
                var c = contactScratch[i];
                SeparatePositions(a, b, c.Normal, Math.Max(c.Penetration, 0.001));
            }
        }

        /// <summary>低速撞击等效：碰1/5/7（最小穿透轴、质量反比、e=0.2 + 低速阈值）+ 角冲量（经惯量张量）。</summary>
        private void ResolveImpact(SpaceEntityGroup a, SpaceEntityGroup b, DVector3 pa, DVector3 pb,
            DVector3 va, DVector3 vb, DVector3 nDir, double vRel,
            DVector3 contactPoint, bool usedPartPair)
        {
            double ma = GetGroupMass(a);
            double mb = GetGroupMass(b);
            double e = vRel >= CollisionRestitutionMinSpeed ? CollisionRestitution : 0.0;
            double j = -(1.0 + e) * vRel / (1.0 / ma + 1.0 / mb);

            DVector3 vaAfter = va + nDir * (j / ma);
            DVector3 vbAfter = vb - nDir * (j / mb);
            ApplyGroupVelocity(a, vaAfter);
            ApplyGroupVelocity(b, vbAfter);

            // 角冲量：J 作用在接触点（世界系），Δω = I⁻¹ (r × J)（r 相对质心）
            DVector3 impulse = nDir * j;
            DVector3 wA0 = a.angularVelocity;
            DVector3 wB0 = b.angularVelocity;
            DVector3 dwA = ApplyCollisionAngularImpulse(a, contactPoint, impulse);
            DVector3 dwB = ApplyCollisionAngularImpulse(b, contactPoint, -impulse);

            SeparateByContacts(a, b);

            if (CaptureCollisionRecords && debugCollisionRecords.Count < MaxDebugCollisionRecords)
            {
                debugCollisionRecords.Add(new CollisionDebugRecord
                {
                    tick = Find.TickManager?.TicksGame ?? 0,
                    aGroup = a.GroupId,
                    bGroup = b.GroupId,
                    pa = pa,
                    pb = pb,
                    rotA = a.CurrentOrbit.rotation.ToQuaternion(),
                    rotB = b.CurrentOrbit.rotation.ToQuaternion(),
                    va = va,
                    vb = vb,
                    vaAfter = vaAfter,
                    vbAfter = vbAfter,
                    n = nDir,
                    contact = contactPoint,
                    j = j,
                    vRel = vRel,
                    wA0 = wA0,
                    wB0 = wB0,
                    dwA = dwA,
                    dwB = dwB,
                    usedPartPair = usedPartPair
                });
            }

            if (DebugDetailedCollision)
            {
                Log.Message($"[ShipCollision] 撞击等效 G{a.GroupId} vs G{b.GroupId} 接近速度={vRel:F1}m/s 质量={ma:F0}/{mb:F0}kg e={e:F2} 冲量j={j:F2} 接触=({contactPoint.x:F0},{contactPoint.y:F0},{contactPoint.z:F0}) 已分离");
                // 2026-10-17 用户报「碰撞后双方同向转」⇒ 两侧 Δω 必须可读数：
                // 头对头（接触点/质心/法线共线）应 Δω≈0；点积 ≈0 = 无力矩，<0 = 反向。
                double dot = DVector3.Dot(dwA, dwB);
                Log.Message($"[碰撞角速度] G{a.GroupId}: ω前={FormatOmega(wA0)} Δω={FormatOmega(dwA)} | G{b.GroupId}: ω前={FormatOmega(wB0)} Δω={FormatOmega(dwB)} | ΔωA·ΔωB={dot:E2}（≈0 无力矩 / <0 反向） 接触=({contactPoint.x:F1},{contactPoint.y:F1},{contactPoint.z:F1}) 法线=({nDir.x:F2},{nDir.y:F2},{nDir.z:F2}) J=({impulse.x:F1},{impulse.y:F1},{impulse.z:F1}) 质心A=({a.InertiaResult.comX:F2},{a.InertiaResult.comY:F2},{a.InertiaResult.comZ:F2}) 质心B=({b.InertiaResult.comX:F2},{b.InertiaResult.comY:F2},{b.InertiaResult.comZ:F2})");
            }
        }

        /// <summary>
        /// 多接触点求解：`CollisionSolver` 处理盒流形的 1–8 个接触点；位置投影也重取盒流形。
        /// 2026-11-28 P2：旧 part 投影分支已删（旧路径废弃）；组级回退/爆炸分支仍走 `ResolveImpact`。
        /// </summary>
        private void ResolveContacts(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, DVector3 va, DVector3 vb, DVector3 nDir, double vRel,
            DVector3 contactPoint, bool exactPartPair)
        {
            double ma = GetGroupMass(a);
            double mb = GetGroupMass(b);
            DVector3 wA0 = a.angularVelocity;
            DVector3 wB0 = b.angularVelocity;
            var bodyA = new CollisionBodyState
            {
                Mass = ma,
                Inertia = a.InertiaResult,
                Rotation = a.CurrentOrbit.rotation,
                Position = pa,
                Velocity = va,
                AngularVelocity = wA0,
            };
            var bodyB = new CollisionBodyState
            {
                Mass = mb,
                Inertia = b.InertiaResult,
                Rotation = b.CurrentOrbit.rotation,
                Position = pb,
                Velocity = vb,
                AngularVelocity = wB0,
            };

            double e = vRel >= CollisionRestitutionMinSpeed ? CollisionRestitution : 0.0;
            int initialContacts = contactScratch.Count;
            DVector3 firstN = initialContacts > 0 ? contactScratch[0].Normal : nDir;
            DVector3 firstPoint = initialContacts > 0 ? contactScratch[0].Point : contactPoint;
            long colSolveClock = PerfProbe.CollisionStageStart();
            CollisionSolver.Resolve(ref bodyA, ref bodyB, CollectionsMarshal.AsSpan(contactScratch),
                restitution: e, friction: CollisionFriction, iterations: 6);
            PerfProbe.CollisionStageEnd(PerfProbe.ColStageSolve, colSolveClock);

            ApplyGroupVelocity(a, bodyA.Velocity);
            ApplyGroupVelocity(b, bodyB.Velocity);
            a.angularVelocity = bodyA.AngularVelocity;
            b.angularVelocity = bodyB.AngularVelocity;

            // 流形位置投影：第 0 轮复用 solver 前的初始流形（solver 只读接触、不改位置），
            // 从第 1 轮起重收集 → 推 → 再收集，最多 8 轮；最深 ≤1 mm 即收敛。
            int posIters = 0;
            int manifoldFetches = 0;
            double lastDepth = 0.0;
            long colProjectionClock = PerfProbe.CollisionStageStart();
            for (; posIters < 8; posIters++)
            {
                if (posIters == 0)
                {
                    if (contactScratch.Count == 0) break;   // 初始流形为空（防御）
                }
                else
                {
                    // 精确 part 窄相：流形是当前步的 part OBB；不再重算 part 盒，位置投影只做一轮。
                    if (exactPartPair) break;
                    // 投影重取盒流形：零接触 = 已分开，停；验收调用不计数。
                    if (!TryCollectAnyContacts(a, b, GetGroupPos(a), GetGroupPos(b), contactScratch))
                        break;
                    manifoldFetches++;
                    VoxelProjectionResolves++;
                    if (contactScratch.Count == 0) break;
                }

                // 流形投影：一个接触斑只按**最深**推一次。
                // ⚠ 2026-11-28 实测：逐点推会把同一深度推 N 次（4 点 × 4 m = 16 m，日志 4 条 [分离诊断]）。
                int deepest = 0;
                for (int i = 1; i < contactScratch.Count; i++)
                    if (contactScratch[i].Penetration > contactScratch[deepest].Penetration) deepest = i;
                var pc = contactScratch[deepest];
                lastDepth = pc.Penetration;
                if (pc.Penetration <= ProjectionDepthEpsilonMeters)
                {
                    // 残余 ≤1 mm：不再按 1 mm 推、不再重取、跳过末轮组盒补推（留给下一物理步）。
                    contactScratch.Clear();
                    break;
                }
                SeparatePositions(a, b, pc.Normal, Math.Max(pc.Penetration, 0.001));
                if (exactPartPair)
                {
                    posIters++;
                    break;
                }
            }
            PerfProbe.CollisionStageEnd(PerfProbe.ColStageProjection, colProjectionClock);

            projectionEvents++;
            projectionRoundsTotal += posIters;
            if (posIters > projectionRoundsMax) projectionRoundsMax = posIters;
            projectionManifoldFetches += manifoldFetches;
            if (lastDepth > projectionLastDepthMax) projectionLastDepthMax = lastDepth;

            // 仍有 part 接触但单接触法线已推完：清组盒残余（侧靠多 part 船）。
            // 精确 part 路径只推一轮，残余留给下一物理步，不再用组盒全轴补推。
            if (!exactPartPair && contactScratch.Count > 0)
                SeparateByGroupAabbAllAxes(a, b);

            if (DebugDetailedCollision)
            {
                Log.Message($"[ShipCollision] 多接触求解 G{a.GroupId} vs G{b.GroupId} 初始接触={initialContacts} 末接触={contactScratch.Count} 位置迭代={posIters} 重取={manifoldFetches} 末推={lastDepth:F3}m " +
                    $"接近速度={vRel:F1}m/s 质量={ma:F0}/{mb:F0}kg e={e:F2} " +
                    $"首接触=({firstPoint.x:F0},{firstPoint.y:F0},{firstPoint.z:F0}) 首法线=({firstN.x:F2},{firstN.y:F2},{firstN.z:F2})");
            }
        }

        /// <summary>
        /// 把世界系冲量在接触点处的角冲量加到组的角速度上（`Δω = I⁻¹·(r × J)`）。
        /// 惯量张量在**本体系**（主轴 + 方向矩阵）；r/J 先转进本体系，算完再转回世界系。
        /// 无惯量数据（headless/无部件）⇒ 静默跳过（位置/线速度响应仍然生效）。
        /// </summary>
        private DVector3 ApplyCollisionAngularImpulse(SpaceEntityGroup group, DVector3 worldContact, DVector3 worldImpulse)
        {
            DVector3 dw = ComputeCollisionDeltaOmega(group.InertiaResult, group.CurrentOrbit.rotation,
                GetGroupPos(group), worldContact, worldImpulse);
            group.angularVelocity += dw;
            return dw;
        }

        /// <summary>纯角冲量数学（静态、可单测）：`Δω = R·I_p⁻¹·(Rᵀ(r × J))`。</summary>
        internal static DVector3 ComputeCollisionDeltaOmega(in InertiaTensor.InertiaResult r, DQuaternion rotation,
            DVector3 groupPos, DVector3 worldContact, DVector3 worldImpulse)
        {
            if (!r.HasData || !(r.p1 > 0.0)) return DVector3.zero;

            DVector3 comWorld = DVector3.Rotate(new DVector3(r.comX, r.comY, r.comZ), rotation);
            DVector3 leverWorld = worldContact - groupPos - comWorld;
            DQuaternion qInv = DQuaternion.Inverse(rotation);
            DVector3 lever = DVector3.Rotate(leverWorld, qInv);
            DVector3 impulse = DVector3.Rotate(worldImpulse, qInv);

            DVector3 h = DVector3.Cross(lever, impulse);
            DVector3 dwBody = InertiaTensor.InverseInertiaMultiply(r, h.x, h.y, h.z);
            return DVector3.Rotate(dwBody, rotation);
        }

        private static string FormatOmega(DVector3 w)
            => $"({w.x:F4},{w.y:F4},{w.z:F4})rad/s|{w.magnitude * Mathf.Rad2Deg:F2}°/s";

        /// <summary>高速真爆炸：范围损伤 + 爆炸视觉（2026-10-17 用户裁定：撞击爆炸**不再施加径向冲量**）。
        /// deferredEmptyGroups：本调用处于 pair 迭代内，AoE 击毁导弹成员后变空的组延后销毁（C）。</summary>
        private void TriggerExplosion(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, DVector3 va, DVector3 vb, DVector3 nDir, double vRel,
            DVector3 contactPoint, HashSet<int>? deferredEmptyGroups = null)
        {
            double ma = GetGroupMass(a);
            double mb = GetGroupMass(b);
            double mEff = ma * mb / (ma + mb);
            double E = 0.5 * mEff * vRel * vRel;

            // 碰 6 补（2026-10-17）：爆炸分支也必须**消费法向相对速度**。否则 80 m/s 对穿的两船
            // 在爆炸后仍按原速度互穿，下一 tick 再进重叠/扫掠 ⇒ 反复爆炸（实测 G1/G2 连续 100+ 次
            // "tunneling 捕获"后才靠爆风碰巧分开）。恢复系数与低速撞击同取 e=0.2：
            // e=0（完全非弹性）会让两船以同一速度粘在一起（2026-10-17 实测"粘住"）。
            double e = vRel >= CollisionRestitutionMinSpeed ? CollisionRestitution : 0.0;
            double jn = -(1.0 + e) * vRel / (1.0 / ma + 1.0 / mb);
            ApplyGroupVelocity(a, va + nDir * (jn / ma));
            ApplyGroupVelocity(b, vb - nDir * (jn / mb));

            DVector3 hitPoint = contactPoint.sqrMagnitude > 0.0 ? contactPoint : (pa + pb) * 0.5;
            double R = CollisionExplosionBaseRadius + CollisionExplosionRadiusK * Math.Pow(E, 1.0 / 3.0);
            double D0 = CollisionExplosionDamageK * Math.Sqrt(E);

            int frameId = GetCombatGrid()?.ResolveFrameId(a.CelestialBodyId) ?? -1;
            int damaged = ApplyExplosionDamage(frameId, hitPoint, R, D0, -1, deferredEmptyGroups);
            // 2026-10-17 用户裁定：**撞击爆炸只产生损伤，不再施加径向动量**。
            // 动量交换由上一段的碰撞冲量（jn）完成；弹头爆炸仍走 ApplyExplosionImpulse（另一条路径）。

            // 视觉残留
            activeExplosions.Add(new ExplosionInstance
            {
                position = hitPoint,
                maxRadius = R,
                remainingTicks = 60,
                totalTicks = 60,
                systemBodyId = GetSpaceGameComp()?.ResolveReferenceFrameId(a.CelestialBodyId) ?? -1
            });

            SeparateByContacts(a, b);

            if (DebugDetailedCollision)
            {
                Log.Message($"[爆炸] G{a.GroupId} vs G{b.GroupId} 碰撞点=({hitPoint.x:F0},{hitPoint.y:F0},{hitPoint.z:F0}) 半径={R:F0}m 能量={E:F2}J vRel={vRel:F1}m/s 损伤Part={damaged}（撞击爆炸只损伤，无径向冲量）");
            }
        }

        /// <summary>
        /// 爆炸范围损伤：半径 R 内所有 Part 按 (1 - dist/R) 衰减扣 HP。
        /// excludeGroupId：豁免组（B，2026-09-09 用户定稿——成员死亡爆炸不作用于自家残组）。
        /// emptiedMissileGroups：C（2026-09-09）——导弹实体被打到部件全毁**当场脱队**
        /// （RemoveMissileEntity，只移实体不销毁组，安全），组空则把组 id 交给调用方销毁
        /// （射弹路径当场销毁；pair 迭代内延后到循环外）。此前滞后 120 tick 由 AVM 周期清理兜底。
        /// </summary>
        /// <param name="frameId">爆炸所在参考系（CombatGrid.ResolveFrameId），候选组由该帧细网格给出。</param>
        private int ApplyExplosionDamage(int frameId, DVector3 center, double R, double D0,
            int excludeGroupId = -1, HashSet<int>? emptiedMissileGroups = null)
        {
            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null) return 0;
            var combatGrid = GetCombatGrid();
            if (combatGrid == null) return 0;
            var avm = GetAvm();
            var newlyDeadMissiles = new List<(int groupId, int entityId)>();

            int damaged = 0;

            // 性能第 15 条：候选改走细网格（半径 R 的立方体即保守超集——部件的世界位必落在本船
            // 注册 AABB 内，而注册覆盖 AABB 的全部格）。成本 O(全场组数) → O(R 内格数，R≈1.5km 即 1~8 格)，
            // 与船队总量解耦。网格每物理步由 SyncAllShipsToGrid 保鲜（含深空帧 -1）。
            var candidates = explosionCandidateResults;
            combatGrid.CollectShipsInCube(frameId, center, R, candidates);

            if (PerfProbe.Enabled)
            {
                PerfProbe.ExplosionQuery("AoE损伤", frameId, R, candidates.Count);
                if (PerfProbe.ShadowChecks && PerfProbe.ShouldShadowExplosion())
                    ProbeExplosionShadow("AoE损伤", frameId, center, R, candidates, excludeGroupId);
            }

            foreach (var group in candidates)
            {
                if (!group.IsActive || !group.IsCollidable) continue;
                if (excludeGroupId >= 0 && group.GroupId == excludeGroupId) continue;

                DVector3 gpos = GetGroupPos(group);
                DQuaternion groupRot = PartGeometry.EffectiveRotation(group.CurrentOrbit.rotation);

                // C：导弹群才做"击毁即脱队"收集（普通船部件全毁维持现语义）
                var missileRec = avm != null ? avm.GetRecord(group.GroupId) : null;

                foreach (int eid in group.GetEntityIds())
                {
                    var entity = spaceGame.GetEntityById(eid);
                    if (entity == null) continue;

                    foreach (var part in entity.Parts)
                    {
                        if (part.isDestroyed) continue;
                        // 2026-11-29：爆炸判定落点 = 零件**世界位**（唯一收口）。
                        // 旧写法 `gpos + entity.Position + part.positionShip` 漏了组旋转与实体相对旋转
                        // ⇒ 旋转过的/多实体船会"炸空气"。
                        DVector3 pw = PartWorld.PartBoundsCenterWorldPos(gpos, groupRot, entity, part);
                        double dist = (pw - center).magnitude;
                        if (dist > R) continue;
                        double dmg = D0 * (1.0 - dist / R);
                        if (dmg <= 0) continue;

                        // 应用伤害（§11.2 双通道：结构走装甲、维护不吃装甲；走组件回调 OnDamaged/OnDestroyed）
                        // 爆炸的穿透口径未定（§11.2 只定了武器弹道）⇒ 先给中等常量；将来按装药量算再替换。
                        part.ApplyProjectileDamage((float)dmg, ExplosionArmorPenetration);
                        damaged++;
                        if (part.isDestroyed)
                        {
                            entity.MarkPartDestroyed(part.partId);
                            if (DebugDetailedCollision)
                            {
                                Log.Message($"[爆炸损伤] Entity{eid} Part[{part.partId}]\"{part.defName}\" HP≤0 被摧毁 dist={dist:F0}m");
                            }
                        }
                    }

                    // C：本实体部件全毁（含此前遗留的空壳）→ 当场脱队（组迭代结束后统一执行）
                    if (missileRec != null && entity.Parts.Count > 0)
                    {
                        bool allDead = true;
                        foreach (var pt in entity.Parts)
                            if (!pt.isDestroyed) { allDead = false; break; }
                        if (allDead) newlyDeadMissiles.Add((group.GroupId, eid));
                    }
                }
            }

            // C：组迭代结束后执行离群（不在 GetAllGroups/GetEntityIds 迭代中改集合）
            foreach (var (gid, eid) in newlyDeadMissiles)
            {
                var rec = avm?.GetRecord(gid);
                if (rec == null) continue;
                if (avm.RemoveMissileEntity(rec, eid, "AoE 击毁") && emptiedMissileGroups != null)
                    emptiedMissileGroups.Add(gid);
            }
            return damaged;
        }

        /// <summary>
        /// 爆炸径向冲量：范围内船被炸飞，Δv = K·√E·(1-dist/R)/mass。
        /// excludeGroupId：豁免组（B）。空实体组跳过（冲量模型除以组质量，空组会除零）。
        /// </summary>
        /// <summary>
        /// 探针（第 15 条影子校验）：按优化前的旧算法（全场 GetAllGroups + R+100km 球筛 + 逐部件距离）
        /// 重算一遍候选，与网格候选集比对，专门回答"网格会不会漏伤"：
        ///   · 旧扫有、网格没有、且**确有部件在 R 内** → 真实漏伤（红字，判据必须 0）
        ///   · 旧扫有、网格没有、但无部件在 R 内 → 只是旧球筛 100km 余量的保守差异（正常，仅计数）
        /// 逐部件仍用实时位置（与两版实现同口径），故差异只来自候选枚举本身。
        /// </summary>
        private void ProbeExplosionShadow(string tag, int frameId, DVector3 center, double R,
            HashSet<SpaceEntityGroup> gridCandidates, int excludeGroupId)
        {
            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null) return;
            double rangeCheck = R + 100000.0; // 旧实现的球快筛余量（原样保留以复现旧候选集）
            int oldScan = 0, oldOnly = 0, missed = 0;
            string firstMiss = "";
            foreach (var group in spaceGame.GetAllGroups())
            {
                if (!group.IsActive || !group.IsCollidable) continue;
                if (excludeGroupId >= 0 && group.GroupId == excludeGroupId) continue;
                DVector3 gpos = GetGroupPos(group);
                if ((gpos - center).sqrMagnitude > rangeCheck * rangeCheck) continue;
                oldScan++;
                if (gridCandidates.Contains(group)) continue;
                oldOnly++;

                bool partInRange = false;
                DQuaternion groupRot = PartGeometry.EffectiveRotation(group.CurrentOrbit.rotation);
                foreach (int eid in group.GetEntityIds())
                {
                    var entity = spaceGame.GetEntityById(eid);
                    if (entity == null) continue;
                    foreach (var part in entity.Parts)
                    {
                        if (part.isDestroyed) continue;
                        if ((PartWorld.PartBoundsCenterWorldPos(gpos, groupRot, entity, part) - center).magnitude <= R) { partInRange = true; break; }
                    }
                    if (partInRange) break;
                }
                if (partInRange)
                {
                    missed++;
                    if (firstMiss.Length == 0)
                        firstMiss = $"G{group.GroupId} 组位距心={(gpos - center).magnitude:F0}m";
                }
            }
            PerfProbe.ExplosionShadowResult(tag, oldScan, oldOnly, missed, firstMiss);
        }

        /// <param name="frameId">爆炸所在参考系（CombatGrid.ResolveFrameId）。</param>
        private int ApplyExplosionImpulse(int frameId, DVector3 center, double R, double E, int excludeGroupId = -1)
        {
            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null) return 0;
            var combatGrid = GetCombatGrid();
            if (combatGrid == null) return 0;

            int pushed = 0;
            double sqRtE = Math.Sqrt(E);

            // 第 15 条：同 ApplyExplosionDamage 走细网格。组位置必在注册 AABB 内
            // （GetGroupBoundsSystem 以 groupPos 为初值做并集），故 cube(R) 仍是本判定的保守超集。
            var candidates = explosionCandidateResults;
            combatGrid.CollectShipsInCube(frameId, center, R, candidates);

            if (PerfProbe.Enabled)
            {
                PerfProbe.ExplosionQuery("爆炸冲量", frameId, R, candidates.Count);
                if (PerfProbe.ShadowChecks && PerfProbe.ShouldShadowExplosion())
                    ProbeExplosionShadow("爆炸冲量", frameId, center, R, candidates, excludeGroupId);
            }

            foreach (var group in candidates)
            {
                if (!group.IsActive || !group.IsCollidable) continue;
                if (excludeGroupId >= 0 && group.GroupId == excludeGroupId) continue;
                if (group.GetEntityIds().Count == 0) continue; // 空组（待延后销毁）：防除零

                DVector3 gpos = GetGroupPos(group);
                DVector3 to = gpos - center;
                double dist = to.magnitude;
                if (dist > R || dist < 1e-6) continue;

                double falloff = 1.0 - dist / R;
                double dv = CollisionImpulseK * sqRtE * falloff / GetGroupMass(group);
                ApplyGroupVelocity(group, GetGroupVelocity(group) + (to / dist) * dv);
                pushed++;
            }
            return pushed;
        }

        private void UpdateWeapons(int currentTick)
        {
            // 玩家武器列表引用实际地图设备；Update 按真实 tick 幂等，可与隐藏地图更新共用。
            var spaceGame = GetSpaceGameComp();
            if (spaceGame != null)
            {
                foreach (var kv in groupWeapons)
                {
                    foreach (var weapon in kv.Value)
                    {
                        weapon.Update(currentTick);
                    }
                }
            }

        }

        private void LogGridStats(int currentTick)
        {
#if DEBUG
            if (currentTick - lastLogTick < LOG_INTERVAL) return;
            lastLogTick = currentTick;

            StringBuilder sb = new StringBuilder();
            sb.Append("[网格状态] Tick=").Append(currentTick)
              .Append(" physicsTick=").Append(System.Globalization.CultureInfo.CurrentCulture, $"{TimeScaleManager.GetPhysicsTickSafe():F0}");

            var combatGrid = GetCombatGrid();
            if (combatGrid != null)
                combatGrid.DebugPrintStats(sb);

            var spaceGame = GetSpaceGameComp();
            if (spaceGame != null)
            {
                var planetGrids = spaceGame.GetPlanetGrids();
                if (planetGrids != null)
                {
                    sb.Append(" 网格数=").Append(planetGrids.Count);
                    foreach (var kv in planetGrids)
                    {
                        sb.Append(" [体").Append(kv.Key).Append(']');
                        kv.Value.DebugPrintStats(sb);
                    }
                }
            }

            sb.Append(" 射弹=").Append(activeProjectiles.Count);
            if (activeProjectiles.Count > 0)
            {
                for (int i = 0; i < Mathf.Min(3, activeProjectiles.Count); i++)
                {
                    var proj = activeProjectiles[i];
                    sb.Append(" [G").Append(proj.sourceGroupId);
                    sb.Append(" 命=").Append(System.Globalization.CultureInfo.CurrentCulture, $"{proj.remainingLife:F1}");
                    sb.Append(" 速=").Append(System.Globalization.CultureInfo.CurrentCulture, $"{proj.velocity.magnitude:F0}");
                    sb.Append(" 格(").Append(proj.fineCx).Append(',')
                      .Append(proj.fineCy).Append(',').Append(proj.fineCz).Append(')');
                    sb.Append(']');
                }
                if (activeProjectiles.Count > 3)
                    sb.Append(" ...+").Append(activeProjectiles.Count - 3);
            }

            // 第一条船的格子坐标
            if (spaceGame != null)
            {
                int shown = 0;
                foreach (var g in spaceGame.GetAllGroups())
                {
                    if (!g.IsActive || !g.IsCollidable) continue;
                    if (shown >= 1) break;
                    DVector3 p = GetGroupPos(g);
                    var cell = CombatGrid.WorldToFineCell(p);
                    sb.Append(" 船G").Append(g.GroupId)
                      .Append(" 位(").Append(System.Globalization.CultureInfo.CurrentCulture, $"{(p.x/1000):F0}").Append(',')
                      .Append(System.Globalization.CultureInfo.CurrentCulture, $"{(p.y/1000):F0}").Append(',')
                      .Append(System.Globalization.CultureInfo.CurrentCulture, $"{(p.z/1000):F0}").Append(")km")
                      .Append(" 格(").Append(cell.cx).Append(',')
                      .Append(cell.cy).Append(',').Append(cell.cz).Append(')');
                    shown++;
                }
            }

            if (collisionSamples > 0)
            {
                sb.Append(" 阶段耗时[弹=").Append(System.Globalization.CultureInfo.CurrentCulture, $"{(projMsAccum / collisionSamples):F3}")
                  .Append(" 武=").Append(System.Globalization.CultureInfo.CurrentCulture, $"{(weaponsMsAccum / collisionSamples):F3}")
                  .Append(" 同步=").Append(System.Globalization.CultureInfo.CurrentCulture, $"{(syncMsAccum / collisionSamples):F3}")
                  .Append(" 碰=").Append(System.Globalization.CultureInfo.CurrentCulture, $"{(collisionMsAccum / collisionSamples):F3}")
                  .Append("ms/次]");
                projMsAccum = 0;
                weaponsMsAccum = 0;
                syncMsAccum = 0;
                collisionMsAccum = 0;
                collisionSamples = 0;
            }

            // 事件计数（增量：射弹生/灭、船跨格）
            long dSpawned = projSpawnedTotal - lastProjSpawned;
            long dDestroyed = projDestroyedTotal - lastProjDestroyed;
            long dCross = combatGrid != null ? combatGrid.debugCellCrossCount - lastCellCross : 0;
            lastProjSpawned = projSpawnedTotal;
            lastProjDestroyed = projDestroyedTotal;
            if (combatGrid != null) lastCellCross = combatGrid.debugCellCrossCount;
            sb.Append(" 弹生=").Append(dSpawned)
              .Append(" 弹灭=").Append(dDestroyed)
              .Append(" 跨格=").Append(dCross);

            // 圆轨解析缓存统计（增量：仅本次 LOG_INTERVAL 内的命中/未命中）
            long posHits = 0, posMisses = 0, velHits = 0, velMisses = 0;
            if (spaceGame != null)
            {
                foreach (var g in spaceGame.GetAllGroups())
                {
                    if (!g.IsCircularOrbit) continue;
                    posHits += g.debugPosCacheHits;
                    posMisses += g.debugPosCacheMisses;
                    velHits += g.debugVelCacheHits;
                    velMisses += g.debugVelCacheMisses;
                }
            }
            long dPosHits = posHits - lastPosCacheHits;
            long dPosMisses = posMisses - lastPosCacheMisses;
            long dVelHits = velHits - lastVelCacheHits;
            long dVelMisses = velMisses - lastVelCacheMisses;
            lastPosCacheHits = posHits;
            lastPosCacheMisses = posMisses;
            lastVelCacheHits = velHits;
            lastVelCacheMisses = velMisses;
            if (dPosHits + dPosMisses + dVelHits + dVelMisses > 0)
            {
                sb.Append(" 圆轨缓存: 位置命中=").Append(dPosHits).Append(" 未命中=").Append(dPosMisses)
                  .Append(" 速度命中=").Append(dVelHits).Append(" 未命中=").Append(dVelMisses);
            }

            Log.Message(sb.ToString());
#endif
        }

        /// <summary>
        /// 按索引获取 Group 的第 N 把武器（供调试窗口使用；战斗逻辑请直接传 WeaponInstance 引用）。
        /// </summary>
        public WeaponInstance? GetGroupWeapon(int groupId, int weaponIndex)
        {
            if (!groupWeapons.TryGetValue(groupId, out var weapons)) return null;
            if (weaponIndex < 0 || weaponIndex >= weapons.Count) return null;
            return weapons[weaponIndex];
        }

        /// <summary>获取 Group 的全部武器列表（供调试/UI 展示）。</summary>
        /// <summary>未注册组的共享空容器（第 7 条）：调用方只读（PFView 读 Count），
        /// 不要往里写——它是共享实例。</summary>
        private static readonly List<WeaponInstance> EmptyWeaponList = new();

        public List<WeaponInstance> GetGroupWeapons(int groupId)
        {
            var game = GetSpaceGameComp();
            var group = game?.GetGroupById(groupId);
            if (group == null || !group.IsActive) return EmptyWeaponList;
            if (!groupWeapons.TryGetValue(groupId, out var weapons))
                groupWeapons[groupId] = weapons = new List<WeaponInstance>();
            weapons.Clear();
            foreach (int eid in group.GetEntityIds())
            {
                var entity = game!.GetEntityById(eid);
                if (entity == null || entity.GroupId != groupId || entity.IsMapArchived) continue;
                var map = game.GetMapComponent<SpaceMapComp>(entity.MapId);
                if (map == null || map.ownerEntityId != eid) continue;
                foreach (var building in map.SpaceWeapons)
                {
                    var weapon = MapWeapon(building);
                    if (weapon != null && !weapons.Contains(weapon)) weapons.Add(weapon);
                }
            }
            return weapons;
        }

        private static WeaponInstance? MapWeapon(Thing building) => building.Destroyed || !building.Spawned ? null
            : building.TryGetComp<CompMissileLauncher>()?.Weapon ?? building.TryGetComp<CompMapTurret>()?.Mount?.weapon;

        internal bool TryGetMapWeaponMount(int groupId, WeaponInstance weapon, out SpaceEntity? entity, out Thing? building)
        {
            entity = null; building = null;
            if (weapon == null) return false;
            var game = GetSpaceGameComp();
            var group = game?.GetGroupById(groupId);
            if (group == null || !group.IsActive) return false;
            foreach (int eid in group.GetEntityIds())
            {
                var candidate = game!.GetEntityById(eid);
                if (candidate == null || candidate.GroupId != groupId || candidate.IsMapArchived) continue;
                var map = game.GetMapComponent<SpaceMapComp>(candidate.MapId);
                if (map == null || map.ownerEntityId != eid) continue;
                foreach (var mount in map.SpaceWeapons)
                    if (ReferenceEquals(MapWeapon(mount), weapon))
                    { entity = candidate; building = mount; return true; }
            }
            return false;
        }

        /// <param name="targetVelocity">目标当前世界系速度（用于提前量计算）。null = 瞄准当前位置。</param>
        /// <param name="targetGroupId">目标 group id（导弹默认 Mission=Attack 用；null = 导弹出生即 Standby）。射弹/射线忽略。</param>
        /// <param name="missileFollowMode">导弹出生 Mission = Following（发射器建筑释放：目标跟随发射器、
        /// 不立即进终末，2026-09-06）。false = 出生即 Attack（fire-and-forget）。射弹/射线忽略。</param>
        /// <param name="aimOffsetShip">导弹弹着偏置（目标局部米，y=0，§10 精确打击；零 = 瞄目标质心）。射弹/射线忽略。</param>
        /// <param name="volleyCount">导弹齐射枚数（弹群实体数；null = 武器 Def.missileCount）。射弹/射线忽略。</param>
        public void FireWeapon(int groupId, WeaponInstance weapon, DVector3 targetPosition, DVector3? spawnPosition = null, DVector3? targetVelocity = null, int? targetGroupId = null, bool missileFollowMode = false, DVector3 aimOffsetShip = default, int? volleyCount = null)
            => FireWeaponCore(groupId, weapon, targetPosition, spawnPosition, targetVelocity, targetGroupId,
                missileFollowMode, aimOffsetShip, volleyCount, null, false);

        /// <summary>Fire at an observed contact, including one with no physical entity.</summary>
        public void FireContactWeapon(int groupId, WeaponInstance weapon, Contact contact, DVector3 spawn, int count = 1)
            => FireWeaponCore(groupId, weapon, ContactMemory.CoastedPosition(contact, TimeScaleManager.GetPhysicsTickSafe()),
                spawn, contact.velocity, contact.targetGroupId >= 0 ? contact.targetGroupId : null,
                false, DVector3.zero, count, contact.decoyId >= 0 ? contact.decoyId : null, true);

        private void FireWeaponCore(int groupId, WeaponInstance weapon, DVector3 targetPosition,
            DVector3? spawnPosition, DVector3? targetVelocity, int? targetGroupId, bool missileFollowMode,
            DVector3 aimOffsetShip, int? volleyCount, int? targetDecoyId, bool contactOnlyAim)
        {
            // [N6]/S4 **开火揭示**：非导弹开火 ⇒ 开火者自身信号抬升一个窗口（`SignalModel.RevealMultiplier`）。
            // 依据设计稿 A4/§4.3：**导弹发射器开火不算暴露**（冷发射；弹体点火才是暴露源）⇒ 按武器类型分流。
            var shooter = GetSpaceGameComp()?.GetGroupById(groupId);
            if (shooter != null && weapon?.def != null && weapon.def.weaponType != WeaponType.Missile)
                shooter.NotifyWeaponFire(TimeScaleManager.GetPhysicsTickSafe());

            if (weapon == null)
            {
                Log.Warning($"[FireWeapon] Group {groupId} 武器为空");
                return;
            }
            if (!weapon.CanFire())
            {
                Log.Warning($"[FireWeapon] 武器无法开火: overheated={weapon.isOverheated} cooldown={weapon.cooldownRemaining} ammo={weapon.ammo}");
                return;
            }

            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null)
            {
                Log.Warning("[FireWeapon] SpaceGameComp 未找到");
                return;
            }
            var group = spaceGame.GetGroupById(groupId);
            if (group == null)
            {
                Log.Warning($"[FireWeapon] Group {groupId} 未找到");
                return;
            }

            DVector3 spawnPos;
            if (spawnPosition.HasValue)
            {
                spawnPos = spawnPosition.Value;
            }
            else
            {
                spawnPos = GetGroupPos(group);
            }

            if (!weapon.TryCreateShot(out var configuredShot, out string shotError))
            {
                Log.Warning($"[ShotComp] {weapon.def.defName}: {shotError}");
                return;
            }
            if (configuredShot != null && TryGetMapWeaponMount(groupId, weapon, out _, out var sourceBuilding))
            {
                configuredShot.Instigator = sourceBuilding;
                configuredShot.WeaponThingDef = sourceBuilding.def;
            }
            bool instant = configuredShot?.Profile.Instant ?? weapon.def.weaponType == WeaponType.Ray;
            double muzzleSpeed = configuredShot?.Profile.Speed ?? weapon.def.projectileSpeed;

            // 发射者当前世界系速度（射弹继承 + 提前量解算共用）
            DVector3 groupVelocity = GetGroupVelocity(group);

            // 瞄准：射线瞬时命中瞄准当前位置；射弹带简单提前量（相对运动二次方程）。
            // Missile 无提前量（硬性分叉 §6）：出膛速度量级远低于炮弹且靠制导收敛，收敛归制导循环。
            DVector3 aimPos = targetPosition;
            if (!instant && weapon.def.weaponType != WeaponType.Missile
                && targetVelocity.HasValue && muzzleSpeed > 0f)
                aimPos = ComputeLeadAimPoint(spawnPos, groupVelocity, targetPosition, targetVelocity.Value, muzzleSpeed);

            // 出膛方向有效性检查：目标与炮口重合（<1m）时 aimDelta 为零向量，
            // direction.normalized 为 0 → muzzle=0 → 生成"卡膛弹"（射弹无出膛速度，只有船速）。
            // 跳过本次开火（不消耗冷却），避免物理荒谬的卡膛弹。
            DVector3 aimDelta = aimPos - spawnPos;
            if (aimDelta.sqrMagnitude < 1.0)
            {
                Log.Message($"[FireWeapon] Group {groupId} 目标与炮口重合（<1m），跳过开火避免卡膛弹");
                return;
            }
            DVector3 direction = aimDelta.normalized;

            if (weapon.def.weaponType == WeaponType.Missile)
                volleyCount = weapon.AvailableVolleyCount(volleyCount ?? weapon.def.missileCount, MaxVolleyCount);
            weapon.Fire();

            if (configuredShot?.Profile.Instant == true)
            {
                FireConfiguredRay(group, weapon, configuredShot, spawnPos, direction);
                return;
            }

            if (configuredShot == null && weapon.def.weaponType == WeaponType.Ray)
            {
                FireRayWeapon(group, weapon, groupId, spawnPos, direction);
                return;
            }

            // 导弹（自主武器平台）：创建弹群 + 注册 AutonomousVehicleManager。
            // 不切 Combat 档（分支内无 SetCombatModeImmediate）、不做弹道提前量（上方 aimPos 已排除）。
            if (weapon.def.weaponType == WeaponType.Missile)
            {
                FireMissileWeapon(group, spaceGame, groupId, weapon, spawnPos, direction, groupVelocity, targetGroupId, missileFollowMode, aimOffsetShip, volleyCount, targetDecoyId, contactOnlyAim);
                return;
            }

            DVector3 muzzleVelocity = direction * muzzleSpeed;

            var proj = new ProjectileInstance
            {
                sourceGroupId = groupId,
                factionId = group.FactionId,
                weaponDef = weapon.def,
                shot = configuredShot,
                // 批6 S3-3c：射弹的"出生点/出生速度"来自未标类型的算式 ⇒ 在此**显式跨界**（系统系）
                position = (SystemVec3)spawnPos,
                velocity = (SystemVec3)(groupVelocity + muzzleVelocity),
                remainingLife = configuredShot?.Profile.LifetimeSeconds ?? weapon.def.projectileLifetime / 60f,
                damage = weapon.def.damagePerShot,
                armorPenetration = weapon.def.armorPenetration,
                affectedByGravity = configuredShot?.Profile.Gravity ?? weapon.def.affectedByGravity,
                prevPosition = (SystemVec3)spawnPos,
                spawnPosition = (SystemVec3)spawnPos,
                spawnVelocity = (SystemVec3)(groupVelocity + muzzleVelocity),
                spawnPhysicsTick = TimeScaleManager.GetPhysicsTickSafe(),
                lastUpdateRealTick = Find.TickManager.TicksGame,
                prevUpdateRealTick = Find.TickManager.TicksGame,
                // 上一步物理更新时刻必须初始化：默认 0 会让首步命中检测的 dtPhysics 变成
                // 巨大负数（physicsTick 为负）→ 目标参考系回退到轨道 t=0 → 误判。
                prevPhysicsTick = TimeScaleManager.GetPhysicsTickSafe(),
                prevUpdatePhysicsTick = TimeScaleManager.GetPhysicsTickSafe(),
                systemBodyId = spaceGame.ResolveReferenceFrameId(group.CelestialBodyId)
            };

            activeProjectiles.Add(proj);
            PrepareProjectileBirth(proj, group, targetPosition, targetVelocity, muzzleSpeed);
#if DEBUG
            projSpawnedTotal++;
#endif

            // 射弹生成瞬间立即进入 Combat 档（子弹时间）：排队降速有 ≤2 tick 边界延迟，
            // Normal 档窗口射弹 6.5km/步 瞬移，观感"物理断裂"。立即切换让射弹全程平滑。
            GetTimeScaleManager()?.SetCombatModeImmediate();

            var combatGrid = GetCombatGrid();
            if (combatGrid != null)
                combatGrid.AddProjectile(proj);

            // 射弹入粗网格
            spaceGame.RegisterProjectileToGrid(proj);

            DVector3 totalVel = groupVelocity + muzzleVelocity;

            // ── 完整调试日志：生成位置 / 瞄准提前量 / 速度继承分解 ──
            double leadDist = (aimPos - targetPosition).magnitude;
            double physicsTickNow = TimeScaleManager.GetPhysicsTickSafe();
            DVector3 centralVel = DVector3.zero;
            if (group.IsCircularOrbit && group.circularCentralBodyId >= 0)
            {
                var mgr = GetCelestialBodyManager();
                if (mgr != null)
                {
                    var cd = mgr.GetBodyById(group.circularCentralBodyId);
                    if (cd != null && cd.bodyType != CelestialBodyType.Planet)
                        centralVel = mgr.GetBodyVelocityParent(group.circularCentralBodyId, physicsTickNow);
                }
            }
            double vRelMag = targetVelocity.HasValue ? (targetVelocity.Value - groupVelocity).magnitude : 0.0;
            if (DebugDetailedCombat)
            {
                Log.Message($"[射弹生成] proj={proj.id} Group {groupId} TicksGame={Find.TickManager.TicksGame} physicsTick={physicsTickNow:F1} 位置=({spawnPos.x:F0},{spawnPos.y:F0},{spawnPos.z:F0}) 目标当前=({targetPosition.x:F0},{targetPosition.y:F0},{targetPosition.z:F0}) 瞄准点=({aimPos.x:F0},{aimPos.y:F0},{aimPos.z:F0}) 提前量={leadDist:F0}m");
                Log.Message($"  └ 继承速度: 圆轨={(group.IsCircularOrbit ? "是" : "否")} 中心天体速度=({centralVel.x:F1},{centralVel.y:F1},{centralVel.z:F1}) 轨道速={groupVelocity.magnitude:F0} 炮口速={muzzleVelocity.magnitude:F0} 合速={totalVel.magnitude:F0}m/s 提前量时间≈{leadDist / Math.Max(weapon.def.projectileSpeed, 1f):F1}s 相对速度={vRelMag:F0}m/s");
            }

            // 开火详情（详细日志）：出膛点相对船心偏移 = 炮口在船体 AABB 表面的位置（验证出膛点生成）
            if (DebugDetailedCombat)
            {
                DVector3 groupPosNow = GetGroupPos(group);
                DVector3 offset = spawnPos - groupPosNow;
                Log.Message($"  └ [开火详情] 炮口相对船心偏移=({offset.x:F0},{offset.y:F0},{offset.z:F0})m 出膛方向=({direction.x:F3},{direction.y:F3},{direction.z:F3}) 出膛速度=({muzzleVelocity.x:F0},{muzzleVelocity.y:F0},{muzzleVelocity.z:F0})m/s 继承船速=({groupVelocity.x:F0},{groupVelocity.y:F0},{groupVelocity.z:F0})m/s");
            }
        }

        /// <summary>
        /// Map 炮塔开火入口（M4-F2 桥接）。复用 FireWeapon 全链路（提前量 / 卡膛检查 / 射弹生成 / 入格）。
        /// spawnPos 为炮塔在世界系的炮口位置（由 MapCoordMapper 换算），targetVelocity 供提前量解算。
        /// </summary>
        public void FireFromMapBuilding(int groupId, WeaponInstance weapon, DVector3 spawnPos, DVector3 targetPos, DVector3? targetVelocity = null, int? targetGroupId = null, DVector3 aimOffsetShip = default, int? volleyCount = null)
        {
            // 建筑释放的导弹 = Following：目标跟随发射器（定位机换目标自动同步），不立即进终末
            FireWeapon(groupId, weapon, targetPos, spawnPos, targetVelocity, targetGroupId, missileFollowMode: true, aimOffsetShip: aimOffsetShip, volleyCount: volleyCount);
        }

        // ════════════════════════════════════════════
        //  导弹发射（FireWeapon Missile 分支，《导弹系统设计》§6 / §0.2 K1-K3 / K7 / K10）
        // ════════════════════════════════════════════

        /// <summary>
        /// Missile 分支：创建导弹（N=1 单实体 = 原单发路径；N&gt;1 弹群 = 1 group + N 实体，§5 2026-09-08），
        /// 出生点沿出膛方向外推到母船 AABB 外（K1）、继承母船速度 + 出膛速度（不做提前量），
        /// 默认 Mission = Attack(目标 group) 或 Standby（targetGroupId 为空），注册 AutonomousVehicleManager。
        /// 成本 = 扣 WeaponInstance.ammo：公共路径 weapon.Fire() 已扣 1，齐射 N 在此补扣至 N（K3）。
        /// 弹体/推进/D15 主推/弹头参数全部来自 MissileDef（K2/K10）。
        /// aimOffsetShip = 弹着偏置（§10 精确打击：目标局部米 y=0，随记录进制导瞄准）。
        /// volleyCount = 齐射枚数（null = 武器 Def.missileCount）。
        /// </summary>
        private void FireMissileWeapon(SpaceEntityGroup launcherGroup, SpaceGameComp spaceGame, int launcherGroupId,
            WeaponInstance weapon, DVector3 spawnPos, DVector3 direction, DVector3 groupVelocity, int? targetGroupId, bool followMode = false, DVector3 aimOffsetShip = default, int? volleyCount = null, int? targetDecoyId = null, bool contactOnlyAim = false)
        {
            var wdef = weapon.def;
            var missileDef = DefDatabase<MissileDef>.GetNamedSilentFail(wdef.missileDefName);
            if (missileDef == null)
            {
                Log.Warning($"[导弹发射] 武器 {wdef.defName} 的 missileDefName='{wdef.missileDefName}' 未找到，中止发射（冷却已消耗，请检查 Def 配置）");
                return;
            }

            var manager = GetAvm();
            if (manager == null)
            {
                Log.Warning("[导弹发射] AutonomousVehicleManager 未找到，中止发射");
                return;
            }

            int logicalCount = Mathf.Clamp(volleyCount ?? wdef.missileCount, 1, MaxVolleyCount);

            // ── 出生点：出膛点沿出膛方向外推到母船 AABB 出口之外（K1：发射器侧职责，防出生与母船重叠）──
            DVector3 birthPos = ExtrapolateOutsideMothership(spawnPos, direction, missileDef, launcherGroup, spaceGame);

            // 初速 = 母船当前速度 + 出膛速度（朝目标当前位置方向；不做目标速度提前量，收敛归制导循环）
            double muzzleSpeed = Math.Max(wdef.missileSpeed, 1.0);
            DVector3 birthVelocity = groupVelocity + direction * muzzleSpeed;

            // ── 弹群创建（工厂供调试场景复用；N=1 单实体路径保持原语义零回归）──
            SpaceEntityGroup group;
            int missileEntityId;
            bool volleySqueezed = false;
            if (logicalCount > 1)
            {
                group = CreateMissileVolley(missileDef, launcherGroup.FactionId, birthPos, birthVelocity,
                    launcherGroup.CelestialBodyId, direction, logicalCount, out missileEntityId, out volleySqueezed);
                if (volleySqueezed)
                {
                    Log.Warning($"[导弹发射] 弹群 N={logicalCount} 超阵型边长上限（{missileDef.arraySideLimitMeters:F0}m），已压间距强行创建");
                    Messages.Message($"齐射 {logicalCount} 枚超出安全阵列（边长上限 {missileDef.arraySideLimitMeters:F0}m），已压缩间距强行发射——兄弟弹可能处于弹头 AoE 致死带内", MessageTypeDefOf.RejectInput, false);
                }
            }
            else
            {
                group = CreateMissileGroup(missileDef, launcherGroup.FactionId, birthPos, birthVelocity,
                    launcherGroup.CelestialBodyId, direction, out missileEntityId);
            }
            int missileGroupId = group.GroupId;
            spaceGame.AnchorGroupBirth(group, launcherGroup, GetGroupPos(launcherGroup), groupVelocity);

            // 齐射 N 按弹药计数（K3）：公共路径已扣 1，补扣余下 N-1（ammo<0 = 无限不动）
            if (weapon.ammo > 0 && logicalCount > 1)
                weapon.ammo = Math.Max(0, weapon.ammo - (logicalCount - 1));

            // 队首收敛余量警告（2026-09-08 三轮实测：队列长 14km 打 15.2km 靶 → 队首出生即在靶
            // 1.2km 处，终末收敛时间不足擦过）。前沿余量 ≈ 目标距离 − 队列长 < 5km 提示。
            if (logicalCount > 1 && targetGroupId.HasValue)
            {
                double queueLen = (logicalCount - 1) * MissileVolleyMath.ComputeSpacing(
                    missileDef.safetySpacingMeters, missileDef.arraySideLimitMeters, logicalCount,
                    missileDef.blastRadius * 1.2f);
                var tg = spaceGame.GetGroupById(targetGroupId.Value);
                double targetDist = tg != null ? (GetGroupPos(tg) - birthPos).magnitude : 0.0;
                double frontRunUp = targetDist - queueLen;
                if (tg != null && frontRunUp < 5000.0)
                    Log.Warning($"[导弹发射] 队首收敛余量不足：目标 {targetDist / 1000.0:F1}km − 队列长 {queueLen / 1000.0:F1}km = 前沿余量 {frontRunUp / 1000.0:F1}km（&lt;5km，队首终末收敛时间受限，建议拉远目标或减小齐射数）");
            }

            // 默认 Mission：建筑释放（followMode）→ Following（目标跟随发射器，不立即进终末，
            // 玩家在合适时机从面板下 Attack）；其他来源有目标 → Attack（fire-and-forget 基线）；
            // 无目标 → Standby（K7，等待玩家/AI 指令）
            int volleyId = manager.AllocVolleyId();
            var mission = !targetGroupId.HasValue && !targetDecoyId.HasValue
                ? AutonomousVehicleManager.MissionType.Standby
                : followMode
                    ? AutonomousVehicleManager.MissionType.Following
                    : AutonomousVehicleManager.MissionType.Attack;
            var contactRecord = manager.RegisterMissileLeader(missileGroupId, missileEntityId, volleyId, launcherGroupId,
                logicalCount, missileDef.defName, wdef.defName, mission, targetGroupId ?? -1, aimOffsetShip);
            contactRecord.targetDecoyId = targetDecoyId ?? -1;
            contactRecord.contactOnlyAim = contactOnlyAim;

            // ── 发射摘要（无条件，一次齐射一条）：出生点 / 速度继承分解 / Mission ──
            Log.Message($"[导弹发射] G{launcherGroupId} volley={volleyId} N={logicalCount} 领弹G{missileGroupId}/E{missileEntityId} 目标G{(targetGroupId ?? -1)} Mission={mission} 出生=({birthPos.x:F0},{birthPos.y:F0},{birthPos.z:F0})m 出膛方向=({direction.x:F3},{direction.y:F3},{direction.z:F3}) 继承船速={groupVelocity.magnitude:F0}m/s 出膛速={muzzleSpeed:F0}m/s 合速={birthVelocity.magnitude:F0}m/s 主工质={missileDef.fuelMass:F0}kg RCS={missileDef.rcsFuelMass:F0}kg");

            // 出生点相对母船偏移（详细日志门控）：验证 K1 外推量
            if (DebugDetailedCombat)
            {
                DVector3 motherPos = GetGroupPos(launcherGroup);
                DVector3 offset = birthPos - motherPos;
                Log.Message($"  └ [导弹细节] 母船G{launcherGroupId} 船心=({motherPos.x:F0},{motherPos.y:F0},{motherPos.z:F0})m 出生相对船心偏移=({offset.x:F0},{offset.y:F0},{offset.z:F0})m 外推后离开盒距离={(birthPos - spawnPos).magnitude:F0}m 出膛点=({spawnPos.x:F0},{spawnPos.y:F0},{spawnPos.z:F0})m");
            }
        }

        /// <summary>
        /// 导弹弹群创建工厂（FireMissileWeapon 发射链与调试场景——敌弹/拦截/巡航测试——共用）：
        /// 1 group + 1 领弹实体（巡航单等效体），参数全来自 MissileDef（K2/K10/K11）：
        /// body Part（尺寸/干质量/HP）、主网满罐注入 + RCS 副网（异工质）、D15 主推轴、
        /// 敏捷转向率覆盖、出生姿态 = 局部主推轴（-Z）对准 birthDir（省初始大转向等待）。
        /// 调用方职责：出生点语义（避母船外推是发射侧）、速度继承、AutonomousVehicleManager 登记。
        /// </summary>
        internal SpaceEntityGroup CreateMissileGroup(MissileDef missileDef, int factionId,
            DVector3 birthPos, DVector3 birthVel, int celestialBodyId, DVector3 birthDir, out int entityId)
        {
            var spaceGame = GetSpaceGameComp();
            int missileGroupId = spaceGame.AllocGroupId();
            entityId = spaceGame.AllocEntityId();

            var group = new SpaceEntityGroup(missileGroupId, factionId)
            {
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
                // [N3]：弹体默认匿踪——导弹不广播自己的坐标，只能被探测到。
                // 巡航段不点火 ⇒ 信号只有弹体尺寸基数（很弱）；进入 homing 边界点火 ⇒ 信号跃升。
                // 冷发射语义（设计稿 §4.3）由此保住：信号源是弹不是船，发射器不因此暴露。
                IsStealth = true,
                CelestialBodyId = celestialBodyId
            };
            Quaternion birthRotation = Quaternion.FromToRotation(Vector3.back,
                new Vector3((float)birthDir.x, (float)birthDir.y, (float)birthDir.z));
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)birthPos,
                velocitySystem = (SystemVec3)birthVel,
                rotation = (DQuaternion)birthRotation
            };
            spaceGame.RegisterGroup(group);
            // D15 转向率覆盖：默认 5°/s 对追导太慢（转 90° 要 18s），导弹用 MissileDef 敏捷值（20°/s）
            group.maxAngularRate = missileDef.maxAngularRateDegrees * Mathf.Deg2Rad;

            // 弹体实体（弹体 Part + 满罐主网/RCS 推进）——单发/弹群共用构建器（2026-09-08 思路 A 去重）
            BuildMissileEntity(group, spaceGame, missileDef, factionId, entityId, birthRotation, DVector3.zero);
            return group;
        }

        /// <summary>
        /// 导弹实体构建器（单发 CreateMissileGroup 与弹群 CreateMissileVolley 共用，2026-09-08 思路 A）：
        /// body Part（尺寸定 AABB / HullMassComponent 定干质量 / hp = part HP，K10）+ D15 主推轴 +
        /// **每枚标准满罐**主网/RCS（工质归实体自己——多实体弹群由物理核心 GroupPropulsionAggregator
        /// 按 N 源聚合燃烧，无需任何 ×N 记账）。
        /// localOffset = 组内局部偏移（世界轴向；单发为零）。注册实体并入组。
        /// </summary>
        private void BuildMissileEntity(SpaceEntityGroup group, SpaceGameComp spaceGame,
            MissileDef missileDef, int factionId, int entityId, Quaternion rotation, DVector3 localOffset)
        {
            var entity = new SpaceEntity(entityId, factionId)
            {
                HasMap = false,
                IsMapArchived = false,
                IsCollidable = true,
                IsMovable = true,
                CanInteract = false,
                IsAffectedByGravity = true
            };
            entity.GroupId = group.GroupId;
            entity.SetPositionVelocity(localOffset, DVector3.zero);
            entity.SetRotation(rotation); // 与 group 姿态一致（命中几何/渲染立即正确）

            // body Part（弹体：尺寸定 AABB / HullMassComponent 定干质量 / hp 为 part HP，K10）
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Missile",
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(missileDef.bodySize.x, missileDef.bodySize.y, missileDef.bodySize.z),
                hp = missileDef.hp,
                isIndestructible = false
            };
            part.AddComponent(new HullMassComponent { mass = missileDef.dryMass });
            entity.SetParts(new List<SpacePart> { part });

            // D15 主推方向型：主推轴 body 局部（K11）
            if (missileDef.mainThrustDirectional && missileDef.mainAxisShip.sqrMagnitude > 1e-9f)
                entity.mainAxisShip = new DVector3(missileDef.mainAxisShip.x, missileDef.mainAxisShip.y, missileDef.mainAxisShip.z);

            // 主网（满罐注入 = 作战半径）+ 弱 RCS 副网（与主网异工质，K11）
            var mainProp = missileDef.Propellant;
            if (mainProp == null)
                Log.Warning($"[导弹] MissileDef {missileDef.defName} 主网工质 '{missileDef.propellantDefName}' 未找到");
            else
                entity.AddPropulsion(new PropulsionData
                {
                    propellant = mainProp,
                    ve = missileDef.ve,
                    massFlow = missileDef.massFlow,
                    mass = missileDef.fuelMass,
                    capacity = missileDef.fuelMass
                });
            if (missileDef.hasRcs)
            {
                var rcsProp = missileDef.RcsPropellant;
                if (rcsProp == null)
                    Log.Warning($"[导弹] MissileDef {missileDef.defName} RCS 工质 '{missileDef.rcsPropellantDefName}' 未找到");
                else
                    entity.AddPropulsion(new PropulsionData
                    {
                        propellant = rcsProp,
                        ve = missileDef.rcsVe,
                        massFlow = missileDef.rcsMassFlow,
                        mass = missileDef.rcsFuelMass,
                        capacity = missileDef.rcsFuelMass,
                        isVectoredRcs = true
                    });
            }

            spaceGame.RegisterEntity(entity);
            group.AddEntity(entityId);
        }

        /// <summary>
        /// 齐射弹群工厂（§5，2026-09-08 思路 A）：1 group + count 个导弹实体，**每枚自带标准满罐**——
        /// 群级燃烧由物理核心 GroupPropulsionAggregator 按 N 源同步（数学精确 ≡ N 台同型引擎）。
        /// 散布 = **深度队列**（2026-09-08 用户定稿：方形阵列同深度横排成员到达差离散于物理步
        /// （33ms），先转化者弹头 AoE（致死带 ~1km）必杀后到兄弟 → 方形废弃）：每枚沿出膛方向排开、
        /// 同深度仅 1 枚，深度间距 = min(安全格距, 边长上限/(N−1))（N=8 → 10km/7 ≈ 1.43km > 致死带
        /// 加裕量）——解离后沿航向队列自然错峰到达，前弹 AoE 打不到后到兄弟；横向仅装饰性微偏
        /// （±~0.2·间距，到达差可忽略）。深度自出膛点向前排开（不穿母船）；N ≤ MaxVolleyCount 恒可排布。
        /// 领弹（记录实体）置队列最前方、优先创建。
        /// </summary>
        private SpaceEntityGroup CreateMissileVolley(MissileDef missileDef, int factionId,
            DVector3 birthPos, DVector3 birthVel, int celestialBodyId, DVector3 birthDir, int count,
            out int leaderEntityId, out bool squeezed)
        {
            var spaceGame = GetSpaceGameComp();
            int missileGroupId = spaceGame.AllocGroupId();
            count = Mathf.Clamp(count, 1, MaxVolleyCount);
            squeezed = false;

            DVector3 axisDepth = birthDir.normalized;
            // 深度间距：自适应取「安全格距」与「总长上限/(N−1)」较小者，并以**弹头爆炸冲量作用半径**
            // 为下限（口径统一在 MissileVolleyMath，纯测试固化不变量：间距不足时后弹会被前弹爆炸
            // 侧推数百 m/s、错峰队形被打乱——2026-09-08 弹群仿真复现）
            float minSpacing = missileDef.blastRadius * 1.2f;
            float spacing = count > 1
                ? (float)MissileVolleyMath.ComputeSpacing(missileDef.safetySpacingMeters, missileDef.arraySideLimitMeters, count, minSpacing)
                : 0f;
            // 因爆炸半径下限被迫超出总长上限时提示（原本的压间距分支已由下限保护取代）
            squeezed = count > 1 && (count - 1) * spacing > missileDef.arraySideLimitMeters;
            DVector3 axisCross = DVector3.Cross(axisDepth, DVector3.up);
            if (axisCross.sqrMagnitude < 1e-12)
                axisCross = DVector3.Cross(axisDepth, DVector3.right); // 出膛方向与天顶平行 → 换基准
            axisCross = axisCross.normalized;

            var group = new SpaceEntityGroup(missileGroupId, factionId)
            {
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
                // [N3]：弹群同样默认匿踪（同 CreateMissileGroup 的理由）
                IsStealth = true,
                CelestialBodyId = celestialBodyId
            };
            Quaternion birthRotation = Quaternion.FromToRotation(Vector3.back,
                new Vector3((float)birthDir.x, (float)birthDir.y, (float)birthDir.z));
            // 群原点 = 队列中点：出膛点沿深度前移半队长（后排实体仍在出膛点之前，不穿母船）
            float mid = (count - 1) * 0.5f * spacing;
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)(birthPos + axisDepth * mid),
                velocitySystem = (SystemVec3)birthVel,
                rotation = (DQuaternion)birthRotation
            };
            spaceGame.RegisterGroup(group);
            group.maxAngularRate = missileDef.maxAngularRateDegrees * Mathf.Deg2Rad;

            // 填列：k=0 = 领弹（记录实体）置队列最前方（先到先转化），其余依次靠后
            leaderEntityId = -1;
            for (int k = 0; k < count; k++)
            {
                int depthIndex = count - 1 - k; // k=0 → 最前（depthIndex = count−1）
                float along = (depthIndex - (count - 1) * 0.5f) * spacing; // 相对群原点
                // 横向装饰性微偏（±0.05·间距，交替两侧）：只用于避免同深度完全共线，**必须小**——
                // 队首距靶可能只有 ~1km，0.2·间距（400m）的横偏在 1km 处是 22° 视线偏角，
                // 转向+修正来不及（2026-09-08 游戏内队首擦过实证）→ 收到 0.05（100m ≈ 6.5°）。
                float jitter = (k % 2 == 0 ? -0.05f : 0.05f) * spacing;
                DVector3 offset = axisDepth * along + axisCross * jitter;
                int eid = spaceGame.AllocEntityId();
                BuildMissileEntity(group, spaceGame, missileDef, factionId, eid, birthRotation, offset);
                if (k == 0) leaderEntityId = eid;
            }
            if (leaderEntityId < 0)
            {
                foreach (int eid in group.GetEntityIds()) { leaderEntityId = eid; break; }
            }

            Log.Message($"[导弹弹群] G{group.GroupId} N={count} 深度队列 间距={spacing:F0}m 队长={(count - 1) * spacing:F0}m 领弹E{leaderEntityId}（最前） 深度轴=({axisDepth.x:F3},{axisDepth.y:F3},{axisDepth.z:F3}) 群原点=({group.CurrentOrbit.positionSystem.x:F0},{group.CurrentOrbit.positionSystem.y:F0},{group.CurrentOrbit.positionSystem.z:F0})m｜间距依据：弹头爆炸半径={missileDef.blastRadius:F0}m 下限={minSpacing:F0}m 超长上限={(squeezed ? "是（间距被爆炸半径下限抬高）" : "否")}");

            return group;
        }

        /// <summary>
        /// K1 出生点外推：出膛点沿出膛方向推进到母船 group 世界 AABB（旋转后并集）出口之外，
        /// 再外推「弹体最大半轴 + 5m」缓冲（弹体质心完全离开母船盒，防出生重叠误判碰撞）。
        /// slab 法统一处理出膛点盒内/盒外：盒内向外出 = 正向出口距离；盒外背向/不穿盒 → 原出膛点不动。
        /// </summary>
        private DVector3 ExtrapolateOutsideMothership(DVector3 spawnPos, DVector3 direction, MissileDef missileDef,
            SpaceEntityGroup launcherGroup, SpaceGameComp spaceGame)
        {
            GetGroupAabbSystem(launcherGroup, GetGroupPos(launcherGroup), spaceGame, out DVector3 gMin, out DVector3 gMax);
            if (gMax.x < gMin.x)
                return spawnPos; // group 无碰撞实体 → 无需外推

            const double eps = 1e-9;
            double tNear = double.MinValue;
            double tFar = double.MaxValue;
            // x 轴 slab
            if (Math.Abs(direction.x) < eps)
            {
                if (spawnPos.x < gMin.x || spawnPos.x > gMax.x) return spawnPos; // 平行且已出该轴范围 → 不穿盒
            }
            else
            {
                double t1 = (gMin.x - spawnPos.x) / direction.x;
                double t2 = (gMax.x - spawnPos.x) / direction.x;
                if (t1 > t2) { double tmp = t1; t1 = t2; t2 = tmp; }
                tNear = Math.Max(tNear, t1);
                tFar = Math.Min(tFar, t2);
                if (tNear > tFar) return spawnPos;
            }
            // y 轴 slab
            if (Math.Abs(direction.y) < eps)
            {
                if (spawnPos.y < gMin.y || spawnPos.y > gMax.y) return spawnPos;
            }
            else
            {
                double t1 = (gMin.y - spawnPos.y) / direction.y;
                double t2 = (gMax.y - spawnPos.y) / direction.y;
                if (t1 > t2) { double tmp = t1; t1 = t2; t2 = tmp; }
                tNear = Math.Max(tNear, t1);
                tFar = Math.Min(tFar, t2);
                if (tNear > tFar) return spawnPos;
            }
            // z 轴 slab
            if (Math.Abs(direction.z) < eps)
            {
                if (spawnPos.z < gMin.z || spawnPos.z > gMax.z) return spawnPos;
            }
            else
            {
                double t1 = (gMin.z - spawnPos.z) / direction.z;
                double t2 = (gMax.z - spawnPos.z) / direction.z;
                if (t1 > t2) { double tmp = t1; t1 = t2; t2 = tmp; }
                tNear = Math.Max(tNear, t1);
                tFar = Math.Min(tFar, t2);
                if (tNear > tFar) return spawnPos;
            }

            if (tFar < 0.0)
                return spawnPos; // 盒整体在射线反方向 → 出膛点已在盒外

            double bodyHalf = Math.Max(Math.Max(missileDef.bodySize.x, missileDef.bodySize.y), missileDef.bodySize.z) * 0.5;
            return spawnPos + direction * (Math.Max(tFar, 0.0) + bodyHalf + 5.0);
        }

        // ════════════════════════════════════════════
        //  撞击式命中语义（《导弹系统设计》§10：转化交接 / 拦截引爆 / 弹头 AoE）
        //  2026-09-08 双路径统一：整组转化（HandleMissileContact）已删除——导弹对一律走
        //  ResolveEntityContacts 逐实体解析（单实体 = 1×1 退化情形，几何等价）。
        // ════════════════════════════════════════════

        /// <summary>
        /// 导弹接触时间对齐复核（防扫掠假阳性）：把导弹本步运动段（missilePrev→missileCur）转到
        /// 目标随动参考系（prev 时刻减 prev 中心、当前减 cur 中心——与 CheckSegmentGroupHit 同构，
        /// 相对运动时间对齐），与目标当前盒做 slab。
        /// 通过 = 真实接触（out contactSystem = 参考系首接触点转回世界系，作为弹头出生点）；
        /// 不过 = 假阳性（扫掠并集的"上一步位置带"与刚出生/伴飞导弹时间不重合）。
        /// </summary>
        private static bool MissileSegmentHitsTarget(DVector3 missilePrev, DVector3 missileCur,
            DVector3 targetPrevCenter, DVector3 targetCurMin, DVector3 targetCurMax,
            out DVector3 contactSystem)
        {
            DVector3 curCenter = (targetCurMin + targetCurMax) * 0.5;
            DVector3 half = (targetCurMax - targetCurMin) * 0.5;
            DVector3 start = missilePrev - targetPrevCenter;
            DVector3 end = missileCur - curCenter;
            contactSystem = missileCur;
            if (!CombatGrid.RaySlabIntersection(start, end, -half, half, out double tEntry, out _, out _))
                return false;
            // 首接触点（目标系）→ 世界系：目标系点 + 目标当前中心
            double t = Math.Max(0.0, Math.Min(1.0, tEntry));
            contactSystem = start + (end - start) * t + curCenter;
            return true;
        }

        /// <summary>组内实体数（弹群多实体判定）。</summary>
        private static int CountGroupEntities(SpaceEntityGroup g)
        {
            int n = 0;
            foreach (int _ in g.GetEntityIds()) n++;
            return n;
        }

        /// <summary>本物理步时长（s，与 SpaceGameComp.UpdateAllMovements 同口径：UPDATE_INTERVAL_TICKS × 流速）。</summary>
        private double PhysicsStepSeconds()
        {
            var tsm = GetTimeScaleManager();
            return tsm?.PhysicsStepSeconds ?? SpaceGameComp.UPDATE_INTERVAL_TICKS;
        }

        /// <summary>
        /// 弹群逐实体接触解析（§5，2026-09-08）：x 侧（导弹，recX 非空）每个实体本步运动段 vs
        /// y 侧**每个实体**的世界盒做时间对齐复核——并集盒扫掠只作粗筛，10km 阵列空当不触发转化；
        /// 真接触 → 该实体独立转化弹头（接触点 = 弹头出生点）并走 AVM.RemoveMissileEntity 离群出口
        /// （多实体组只移实体；组空 → destroyedMissileIds 延后统一销毁）。
        /// 两阶段（先全部探测后执行）：y 侧同为导弹时保持"双方各自转化"的对称语义。
        /// 调用约束：pair 循环内（不销毁 group、不改 AVM 登记结构——空组销毁延后到 pair 循环外）。
        /// </summary>
        private void ResolveEntityContacts(SpaceEntityGroup xGroup, SpaceEntityGroup yGroup,
            AutonomousVehicleManager.VehicleRecord? recX, GroupCollisionCache cx, GroupCollisionCache cy,
            AutonomousVehicleManager avm, SpaceGameComp spaceGame, CombatGrid combatGrid,
            HashSet<int> destroyedMissileIds)
        {
            if (recX == null || xGroup == null || yGroup == null) return;
            var missileDef = recX.missileDefName == null
                ? null
                : DefDatabase<MissileDef>.GetNamedSilentFail(recX.missileDefName);

            // 阶段 1：探测（几何快照，全部命中后统一执行——保持导弹-导弹互撞的对称转化）
            var contacts = new List<(int entityId, DVector3 point)>();
            foreach (int exId in new List<int>(xGroup.GetEntityIds()))
            {
                var ex = spaceGame.GetEntityById(exId);
                if (ex == null || !ex.IsCollidable) continue;
                // 首拍（组刚创建，无上一步位置）：按当前速度回推一个物理步作为段起点——
                // 既避免零长段退化判定（RaySlabIntersection 旧版对 dir=0 恒真 → 2026-09-08
                // 弹群场景首步 8 枚全转化），也防"首拍整步穿过目标"漏检（首拍步长可达 5.2km）。
                DVector3 xStart = cx.hasPrev
                    ? cx.prevPos + ex.Position
                    : cx.pos + ex.Position - GetGroupVelocity(xGroup) * PhysicsStepSeconds();
                DVector3 xEnd = cx.pos + ex.Position;
                foreach (int eyId in yGroup.GetEntityIds())
                {
                    var ey = spaceGame.GetEntityById(eyId);
                    if (ey == null || !ey.IsCollidable) continue;
                    ey.GetAabbSystem(out var relMin, out var relMax);
                    DVector3 prevCenter = (cy.hasPrev ? cy.prevPos : cy.pos) + ey.Position + (relMin + relMax) * 0.5;
                    DVector3 curMin = cy.pos + ey.Position + relMin;
                    DVector3 curMax = cy.pos + ey.Position + relMax;
                    if (!MissileSegmentHitsTarget(xStart, xEnd, prevCenter, curMin, curMax, out var contact))
                        continue;
                    // 2026-10-30 用户裁定：**弹头也跳过残骸** —— 目标实体全是残骸 ⇒ 不产生接触
                    // （弹头穿过去；不能拿废船当盾牌）。仍是 AABB 级粒度：部分损毁的船照样接战。
                    // ⚠ 放在**几何命中之后**：`HasAlivePart` 是 O(件) 扫描，只在真撞上时才付这笔钱
                    //   （候选对每步都查的话，弹群×目标实体会放大成几何级调用）。
                    if (!ey.HasAlivePart) continue;
                    contacts.Add((exId, contact));
                    break; // ex 只转化一次
                }
            }
            // 详细门控（§5 场景验证：并集盒扫掠通过但逐实体复核空当放行的对照证据）
            if (DebugDetailedCollision && contacts.Count == 0)
            {
                Log.Message($"[弹群接触] G{xGroup.GroupId}(E{CountGroupEntities(xGroup)}) vs G{yGroup.GroupId}(E{CountGroupEntities(yGroup)}) 并集盒重叠但逐实体复核无真接触（阵列空当/擦边放行，不转化）");
            }

            // 阶段 2：执行转化 + 离群
            for (int i = 0; i < contacts.Count; i++)
            {
                int exId = contacts[i].entityId;
                if (!xGroup.ContainsEntity(exId)) continue; // 已被同 tick 前序对/前序命中转化
                if (missileDef == null)
                {
                    Log.Warning($"[导弹撞击] G{xGroup.GroupId} E{exId} 弹体 Def 缺失，仅移除该实体");
                    if (avm.RemoveMissileEntity(recX, exId, "撞击转化(Def缺失)"))
                        destroyedMissileIds.Add(xGroup.GroupId);
                    continue;
                }
                CreateWarheadProjectile(xGroup, recX, missileDef, exId, contacts[i].point,
                    GetGroupVelocity(xGroup), spaceGame, combatGrid);
                Log.Message($"[导弹撞击] G{xGroup.GroupId} E{exId}→G{yGroup.GroupId} 接触=({contacts[i].point.x:F0},{contacts[i].point.y:F0},{contacts[i].point.z:F0})m 单枚转化弹头（弹群剩余继续）");
                if (avm.RemoveMissileEntity(recX, exId, "撞击转化"))
                    destroyedMissileIds.Add(xGroup.GroupId);
            }
        }

        /// <summary>
        /// 弹头射弹工厂：继承导弹当前位置/速度（方向随速度），照 FireWeapon 射弹生成样板
        /// （prevPhysicsTick 系列初始化防首步参考系回退误判；三处注册）。
        /// 弹头 = 普通射弹 + isWarhead/AoE 参数；命中结算由 CheckSegmentGroupHit 现有链完成。
        /// </summary>
        private void CreateWarheadProjectile(SpaceEntityGroup missileGroup,
            AutonomousVehicleManager.VehicleRecord rec, MissileDef missileDef, int sourceEntityId,
            DVector3 pos, DVector3 vel, SpaceGameComp spaceGame, CombatGrid combatGrid)
        {
            SpawnWarheadProjectileCore(missileGroup.GroupId, missileGroup.FactionId, missileGroup.CelestialBodyId,
                rec.weaponDefName, missileDef, pos, vel, spaceGame, combatGrid, sourceEntityId);
        }

        /// <summary>
        /// 【调试】生成一枚**必定漏靶**的弹头，用于验 A2 的"2 物理秒一段"节奏与长期引力弯曲
        /// （《审查修复计划2026-09-14》§9 第 2 项）。
        /// 实战弹头在命中点出生、通常一个物理步内就结算 —— 段传播只走到"建段"，走不到"段内插值飞行"，
        /// 也验不到"漏靶弹头被引力弯成轨道垃圾"这条设计意图。走**同一条生成核心**，不另起实现。
        /// </summary>
        public bool SpawnDebugMissedWarhead(string missileDefName, int celestialBodyId, DVector3 pos, DVector3 vel)
        {
            var spaceGame = GetSpaceGameComp();
            var def = DefDatabase<MissileDef>.GetNamedSilentFail(missileDefName);
            if (spaceGame == null || def == null)
            {
                Log.Error($"[漏靶弹头测试] 前置缺失：spaceGame={spaceGame != null} def={def != null}");
                return false;
            }

            SpawnWarheadProjectileCore(-1, Faction.OfPlayer.loadID, celestialBodyId,
                null, def, pos, vel, spaceGame, GetCombatGrid());
            return true;
        }

        /// <summary>弹头生成的**唯一实现**（实战与调试共用，避免两条路各自演化）。</summary>
        private void SpawnWarheadProjectileCore(int sourceGroupId, int factionId, int celestialBodyId,
            string weaponDefName, MissileDef missileDef,
            DVector3 pos, DVector3 vel, SpaceGameComp spaceGame, CombatGrid combatGrid, int sourceEntityId = -1)
        {
            var warhead = new ProjectileInstance
            {
                sourceGroupId = sourceGroupId,
                factionId = factionId,
                weaponDef = weaponDefName == null ? null : DefDatabase<WeaponDef>.GetNamedSilentFail(weaponDefName),
                // 批6 S3-3c：弹头的出生状态来自未标类型的算式 ⇒ 在此**显式跨界**（系统系）
                position = (SystemVec3)pos,
                velocity = (SystemVec3)vel,
                remainingLife = missileDef.warheadLifetimeSeconds,
                damage = missileDef.warheadDamage,
                armorPenetration = 0f,
                affectedByGravity = true, // 轨道环境：弹头随引力弯曲，脱靶自然衰减为轨道垃圾
                flybyDistance = 0f,
                trailEffect = false,
                prevPosition = (SystemVec3)pos,
                spawnPosition = (SystemVec3)pos,
                spawnVelocity = (SystemVec3)vel,
                spawnPhysicsTick = TimeScaleManager.GetPhysicsTickSafe(),
                lastUpdateRealTick = Find.TickManager.TicksGame,
                prevUpdateRealTick = Find.TickManager.TicksGame,
                prevPhysicsTick = TimeScaleManager.GetPhysicsTickSafe(),
                prevUpdatePhysicsTick = TimeScaleManager.GetPhysicsTickSafe(),
                systemBodyId = spaceGame.ResolveReferenceFrameId(celestialBodyId),
                isWarhead = true,
                impactMissileDef = missileDef,
                impactSourceEntityId = sourceEntityId,
                blastRadius = missileDef.blastRadius,
                mapBlastRadiusCells = missileDef.mapBlastRadiusCells,
                blastCenterDamage = missileDef.blastCenterDamage,
                blastImpulseEnergy = missileDef.blastImpulseEnergy
            };
            activeProjectiles.Add(warhead);
            combatGrid?.AddProjectile(warhead);
            spaceGame.RegisterProjectileToGrid(warhead);
        }

        /// <summary>
        /// 弹头命中结算（§10）：part 大额直扣与 F3 Map 落点已由命中现链完成，
        /// 此处补 3D AoE（伤害线性衰减 + 径向冲量 + 扩散视觉），以精确命中点 hitPointSystem 为心。
        /// </summary>
        private void HandleWarheadImpact(ProjectileInstance proj, SpaceEntityGroup target, DVector3 hitPointSystem, int targetEntityId)
        {
            // B：弹头源自某弹群成员（sourceGroupId=来源组）——其死亡爆炸豁免自家残组；
            // C：AoE 击毁的导弹成员当场脱队，变空的组当场销毁（射弹路径不在 pair 迭代中，安全）
            var spaceGameHi = GetSpaceGameComp();
            var avmHi = GetAvm();
            var emptiedGroups = new HashSet<int>();
            // 帧号用射弹自带的 systemBodyId：它与网格注册同源（射弹碰撞链一直以它查网格）
            int damaged = ApplyExplosionDamage(proj.systemBodyId, hitPointSystem, proj.blastRadius, proj.blastCenterDamage,
                proj.sourceGroupId, emptiedGroups);
            ApplyExplosionImpulse(proj.systemBodyId, hitPointSystem, proj.blastRadius, proj.blastImpulseEnergy, proj.sourceGroupId);
            foreach (int gid in emptiedGroups)
            {
                avmHi?.UnregisterGroup(gid);
                spaceGameHi?.DestroyGroup(gid, "战斗中损毁（战斗部命中）");
            }
            activeExplosions.Add(new ExplosionInstance
            {
                position = hitPointSystem,
                maxRadius = proj.blastRadius,
                remainingTicks = 60,
                totalTicks = 60,
                systemBodyId = proj.systemBodyId,
                HasImpactEvent = RecordDetonation((Def?)proj.impactMissileDef ?? proj.weaponDef, proj.sourceGroupId,
                    proj.impactSourceEntityId, proj.id, proj.systemBodyId, hitPointSystem, proj.blastRadius,
                    target.GroupId, targetEntityId)
            });
            Log.Message($"[弹头命中] proj={proj.id}→G{target.GroupId} 爆炸中心=({hitPointSystem.x:F0},{hitPointSystem.y:F0},{hitPointSystem.z:F0})m 直扣={proj.damage:F0} AoE R={proj.blastRadius:F0}m D0={proj.blastCenterDamage:F0} damaged={damaged}");
        }

        /// <summary>
        /// 导弹就地引爆（拦截路径与自毁指令共用，§10：导弹被射弹击中 / 玩家下令自毁 =
        /// 在该位置引爆弹头 AoE 后销毁）。internal：AutonomousVehicleManager.IssueCommand(SelfDestruct) 调用。
        /// 多实体弹群 = 逐枚在其世界位引爆（整群自毁语义），单实体 = 原位引爆。
        /// ⚠️ 调用约束：ApplyExplosionDamage 内部遍历 groups 字典，调用点不得处于
        /// EnumerateShipPairs/GetAllGroups 的修改迭代中（射弹命中路径/UI 事件满足）。
        /// </summary>
        internal void ExplodeMissileAt(SpaceEntityGroup missileGroup,
            AutonomousVehicleManager.VehicleRecord rec, SpaceGameComp spaceGame)
        {
            // 整群自毁：逐枚各自爆心（2026-09-08 统一：单实体 = 单次循环，等价原位引爆；多实体覆盖散布）
            DVector3 gpos = GetGroupPos(missileGroup);
            DQuaternion groupRot = PartGeometry.EffectiveRotation(missileGroup.CurrentOrbit.rotation);
            int n = 0;
            foreach (int eid in missileGroup.GetEntityIds())
            {
                var e = spaceGame.GetEntityById(eid);
                if (e == null) continue;
                ExplodeAtPointSystem(missileGroup, rec, spaceGame, PartWorld.EntityWorldPos(gpos, groupRot, e),
                    n == 0 ? "[导弹引爆]" : "[导弹群自毁]", missileGroup.GroupId, eid);
                n++;
            }
            if (n == 0)
                ExplodeAtPointSystem(missileGroup, rec, spaceGame, gpos, "[导弹引爆]", missileGroup.GroupId);

            var avm = GetAvm();
            avm?.UnregisterGroup(missileGroup.GroupId);
            spaceGame.DestroyGroup(missileGroup.GroupId, "导弹自毁/耗尽");
        }

        /// <summary>
        /// 多实体弹群单枚引爆（拦截用，2026-09-08 §5）：爆心 = 被命中那枚实体的世界位；
        /// 只引爆不销毁群——实体离群由调用方走 AVM.RemoveMissileEntity 出口。
        /// </summary>
        internal void ExplodeMissileEntityAt(SpaceEntityGroup missileGroup,
            AutonomousVehicleManager.VehicleRecord rec, DVector3 center, SpaceGameComp spaceGame,
            int excludeGroupId = -1, int sourceEntityId = -1)
        {
            ExplodeAtPointSystem(missileGroup, rec, spaceGame, center, "[导弹单枚引爆]", excludeGroupId, sourceEntityId);
        }

        /// <summary>弹头 AoE 核心（伤害/冲量/视觉/日志）。excludeGroupId：豁免自家残组（B）；
        /// AoE 击毁变空的导弹组当场销毁（C）——调用点均在射弹路径/UI 事件，不在 pair 迭代中。</summary>
        private void ExplodeAtPointSystem(SpaceEntityGroup missileGroup,
            AutonomousVehicleManager.VehicleRecord rec, SpaceGameComp spaceGame,
            DVector3 center, string tag, int excludeGroupId = -1, int sourceEntityId = -1)
        {
            var missileDef = rec.missileDefName == null
                ? null
                : DefDatabase<MissileDef>.GetNamedSilentFail(rec.missileDefName);
            // B3：Def 缺失时仍继续（爆炸必须发生，不能因配置错误让弹头变成哑弹），
            // 但**不再静默**——否则"武器 Def 名写错"这类错误会表现为"弹头能炸但威力不对"，无从察觉。
            if (missileDef == null)
                Log.Error($"[弹头AOE] MissileDef '{(rec.missileDefName ?? "<null>")}' 未找到 → 使用兜底口径 R=1000 D0=500 E=1e9（请检查 Def 配置）");
            double R = missileDef != null ? missileDef.blastRadius : 1000.0;   // 兜底口径（已报错）
            double D0 = missileDef != null ? missileDef.blastCenterDamage : 500.0;
            double E = missileDef != null ? missileDef.blastImpulseEnergy : 1e9;

            var emptiedGroups = new HashSet<int>();
            int frameId = GetCombatGrid()?.ResolveFrameId(missileGroup.CelestialBodyId) ?? -1;
            int damaged = ApplyExplosionDamage(frameId, center, R, D0, excludeGroupId, emptiedGroups);
            foreach (int gid in emptiedGroups)
            {
                var avm = GetAvm();
                avm?.UnregisterGroup(gid);
                spaceGame.DestroyGroup(gid, "战斗中损毁（转化交接）");
            }
            ApplyExplosionImpulse(frameId, center, R, E, excludeGroupId);
            int visualFrameId = spaceGame.ResolveReferenceFrameId(missileGroup.CelestialBodyId);
            activeExplosions.Add(new ExplosionInstance
            {
                position = center,
                maxRadius = R,
                remainingTicks = 60,
                totalTicks = 60,
                systemBodyId = visualFrameId,
                HasImpactEvent = RecordDetonation(missileDef, missileGroup.GroupId, sourceEntityId, -1,
                    visualFrameId, center, R)
            });
            Log.Message($"{tag} G{missileGroup.GroupId} 位置=({center.x:F0},{center.y:F0},{center.z:F0})m AoE R={R:F0}m D0={D0:F0} damaged={damaged}");
        }

        /// <summary>
        /// 3D 命中 → Map 落点视觉弹。
        /// hitShipMeters 为**船体局部系**命中点（CheckSegmentGroupHit / FireRayWeapon 已含 entity.Rotation 逆旋转），
        /// part 局部 = 地图 1:1，直接映射到地图（落点反映"击中倾斜船体的真实部位"）。
        /// entryShipMeters 为可选贯通入口（船体局部系）：传入时从入口贯穿到落点（1~2 tick 极速，
        /// 定向能"光束切进船体"）；不传时瞬爆（F3 射弹命中，现状不动）。
        /// </summary>
        private void SpawnPenetrationMote(SpaceEntity entity, Map map, DVector3 hitShipMeters, DVector3? entryShipMeters = null)
        {
            if (entity == null || map == null) return;
            var def = DefDatabase<ThingDef>.GetNamedSilentFail("PF_Projectile_Shell");
            if (def == null) return;

            Vector3 pos = MapCoordMapper.ShipToMap(map,
                new Vector3((float)hitShipMeters.x, (float)hitShipMeters.y, (float)hitShipMeters.z));
            pos.y = 0f; // 落点恒在地面（爆炸层）
            pos.x = Mathf.Clamp(pos.x, 0f, map.Size.x - 1f);
            pos.z = Mathf.Clamp(pos.z, 0f, map.Size.z - 1f);

            var proj = (PFProjectile3D)ThingMaker.MakeThing(def);
            if (proj == null) return;
            IntVec3 cell = pos.ToIntVec3();
            if (!cell.InBounds(map)) cell = map.Center; // 防御

            // 定向能贯通：入口 = 命中点沿入射方向反方向延长到船体 AABB 六面（Map 边缘），
            // 从入口贯穿到落点（1~2 tick 极速，视觉是"一条光束切进船体"）。
            if (entryShipMeters.HasValue)
            {
                Vector3 entry = MapCoordMapper.ShipToMap(map,
                    new Vector3((float)entryShipMeters.Value.x, (float)entryShipMeters.Value.y, (float)entryShipMeters.Value.z));
                entry.y = Mathf.Max(entry.y, 0f); // 入口在地图下层时夹到地面（与出膛弹同规则）
                entry.x = Mathf.Clamp(entry.x, 0f, map.Size.x - 1f);
                entry.z = Mathf.Clamp(entry.z, 0f, map.Size.z - 1f);

                float dist = (entry - pos).magnitude;
                float speed = Mathf.Max(2f, dist / 2f); // 1~2 tick 贯穿

                // 贯穿生成详情（详细日志）：入口/命中局部 → Map 场景 → 落点格 全链路映射
                if (DebugDetailedCombat)
                {
                    IntVec3 c0 = map.Center;
                    Log.Message($"[贯穿生成] Entity{entity.EntityId} 入口局部=({entryShipMeters.Value.x:F1},{entryShipMeters.Value.y:F1},{entryShipMeters.Value.z:F1})m 命中局部=({hitShipMeters.x:F1},{hitShipMeters.y:F1},{hitShipMeters.z:F1})m → Map场景 入口=({entry.x:F1},{entry.y:F1},{entry.z:F1}) 落点=({pos.x:F1},{pos.y:F1},{pos.z:F1}) → 落点格=({cell.x},{cell.z}) 地图中心=({c0.x},{c0.z}) 地图尺寸={map.Size.x}×{map.Size.z}");
                }

                GenSpawn.Spawn(proj, cell, map);
                proj.Launch3D(entry, pos, cell, speedOverride: speed);
                return;
            }

            // 瞬爆（F3 射弹命中）：入口 = 落点 = 命中点（船体局部映射格），距离 0 → 1 tick 后 ImpactSomething
            // → Impact 造成落点建筑伤害 + 爆闪视觉。
            // 贯穿生成详情（详细日志）：命中局部 → Map 场景 → 落点格 全链路映射
            if (DebugDetailedCombat)
            {
                IntVec3 c0 = map.Center;
                Log.Message($"[贯穿生成] Entity{entity.EntityId} 命中局部=({hitShipMeters.x:F1},{hitShipMeters.y:F1},{hitShipMeters.z:F1})m → Map场景=({pos.x:F1},{pos.y:F1},{pos.z:F1}) → 落点格=({cell.x},{cell.z}) 地图中心=({c0.x},{c0.z}) 地图尺寸={map.Size.x}×{map.Size.z}");
            }

            GenSpawn.Spawn(proj, cell, map);
            proj.Launch3D(pos, pos, cell);
        }

        // ════════════════════════════════════════════
        //  弹头 Map 范围爆炸（§10 结算的 Map 侧 AoE，2026-09-07）
        // ════════════════════════════════════════════

        /// <summary>
        /// 弹头命中带 Map 目标后的地图范围爆炸（3D AoE HandleWarheadImpact 的 Map 对应物）。
        /// 太空 Pocket Map 上 GenExplosion 会 NRE（terrain/roof 缺失，PFProjectile3D 既有注释）→ 自实现：
        /// 命中点（船体局部，已含姿态旋转）映射为地图中心格，半径 = mapBlastRadiusCells（**格**，1 格 = 1 m；
        /// 2026-09-09 用户定稿 5 格——与 3D AoE 1500m 分口径，Map 侧外科手术式拆建筑），
        /// 伤害沿距离线性衰减到 0，对格上建筑（墙/门/家具）与 Pawn 造成 Bomb 伤害——
        /// **拆站伤害语义（2026-09-09 用户定稿）：Map 无血条，进图拆建筑即细化伤害；站体 part 不可摧毁，
        /// "关键建筑被毁 → 空间站毁灭"链后续设计。**
        /// 爆炸条件（2026-09-07 用户定稿）：中心格地板不是"太空"——奥德赛 DLC TerrainDef Space
        /// （真空暴露、无实心甲板）；中心是太空 = 命中点无结构可炸 → 整个 Map 爆炸跳过；
        /// 半径内太空格同样跳过（不伤害不视觉）。
        /// </summary>
        private void SpawnMapWarheadBlast(Map map, DVector3 hitShipMeters, float blastRadiusCells, float blastCenterDamage)
        {
            if (map == null || blastRadiusCells <= 0f || blastCenterDamage <= 0f) return;
            IntVec3 center = MapCoordMapper.ShipToMapCell(map,
                new Vector3((float)hitShipMeters.x, 0f, (float)hitShipMeters.z));
            if (!center.InBounds(map)) return;

            TerrainDef ground = map.terrainGrid.TerrainAt(center);
            if (IsSpaceFloor(ground))
            {
                Log.Message($"[弹头Map爆炸] 中心格=({center.x},{center.z}) 地板='{(ground?.defName ?? "null")}' 是太空 → 命中点无实心甲板，跳过 Map 范围爆炸（仅 3D AoE）");
                return;
            }

            // 先收集后结算：遍历中摧毁建筑会改动 thingGrid，爆炸结算统一在收集后执行
            var targets = new List<KeyValuePair<Thing, float>>(64);
            int radiusCells = Mathf.CeilToInt(blastRadiusCells);
            int buildings = 0, pawns = 0, spaceCells = 0;
            for (int x = Math.Max(center.x - radiusCells, 0); x <= Math.Min(center.x + radiusCells, map.Size.x - 1); x++)
            {
                for (int z = Math.Max(center.z - radiusCells, 0); z <= Math.Min(center.z + radiusCells, map.Size.z - 1); z++)
                {
                    var c = new IntVec3(x, 0, z);
                    if (IsSpaceFloor(map.terrainGrid.TerrainAt(c)))
                    {
                        spaceCells++;
                        continue;
                    }
                    float dist = (c - center).LengthHorizontal;
                    float dmg = blastCenterDamage * (1f - dist / blastRadiusCells);
                    if (dmg <= 0.5f) continue;
                    var things = map.thingGrid.ThingsListAt(c);
                    for (int j = 0; j < things.Count; j++)
                    {
                        Thing th = things[j];
                        if (th is Pawn)
                        {
                            targets.Add(new KeyValuePair<Thing, float>(th, dmg));
                            pawns++;
                        }
                        else if (th.def.category == ThingCategory.Building)
                        {
                            targets.Add(new KeyValuePair<Thing, float>(th, dmg));
                            buildings++;
                        }
                    }
                }
            }
            for (int i = 0; i < targets.Count; i++)
                targets[i].Key.TakeDamage(new DamageInfo(DamageDefOf.Bomb, targets[i].Value));

            SpawnMapBlastFlecks(map, center, radiusCells);

            Log.Message($"[弹头Map爆炸] Map={map.uniqueID} 中心格=({center.x},{center.z}) 地板={(ground?.defName ?? "null")} R={blastRadiusCells:F0}格 D0={blastCenterDamage:F0} 受击建筑={buildings} Pawn={pawns} 跳过太空格={spaceCells}");
        }

        /// <summary>"太空地板"判定（奥德赛 DLC TerrainDef Space：exposesToVacuum、不可站、无实心甲板；
        /// 兼容 defName 与 tag 两种标注）。判据本体已收敛到 <see cref="SpaceTerrainUtility"/>——
        /// 地图浮雕（`SpaceMapComp`）用同一份，别在这里再写第二份。</summary>
        private static bool IsSpaceFloor(TerrainDef terrain)
        {
            return SpaceTerrainUtility.IsSpaceFloor(terrain);
        }

        /// <summary>Map 爆炸视觉（纯 Fleck，GenExplosion NRE 规避）：一次爆炸从命中点炸开的观感——
        /// 中心主爆闪/火球 + 同心冲击波环（确定性角度抽样，中心密、外沿疏）+ 近场火光亮与烟柱。
        /// ⚠️ 09-07 实测修正：不要用"半径内随机撒点"（观感 = 全图散一地）；环形/密集结构才读作一次爆炸。</summary>
        private static void SpawnMapBlastFlecks(Map map, IntVec3 center, int radiusCells)
        {
            Vector3 cv = center.ToVector3Shifted();
            // 中心主爆闪（规模随爆炸半径增长，封顶避免盖满整图）+ 中心火球
            float flashScale = Mathf.Min(5f, Mathf.Max(2.5f, radiusCells * 0.3f));
            FleckMaker.Static(cv, map, FleckDefOf.ExplosionFlash, flashScale);
            for (int e = 0; e < 12; e++)
                FleckMaker.ThrowExplosionInterior(cv + Gen.RandomHorizontalVector(1.6f), map, FleckDefOf.ExplosionFlash);
            // 冲击波环：巨型 AoE 的可见环收敛到核心（观感清晰半径 ~10 格），随实际半径缩小
            float visR = Mathf.Min(radiusCells, 10f);
            float[] shells = [0.25f, 0.5f, 0.75f, 1.0f]; // 环半径（相对 visR）
            int[] counts = [6, 10, 14, 18];              // 中心环少而亮，外环密而淡（读作波前）
            for (int s = 0; s < shells.Length; s++)
            {
                float ringR = shells[s] * visR;
                for (int k = 0; k < counts[s]; k++)
                {
                    float ang = (k / (float)counts[s]) * 2f * Mathf.PI + s * 0.35f; // 环间错相位，不叠放射线
                    Vector3 p = cv + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * ringR;
                    IntVec3 c2 = p.ToIntVec3();
                    if (c2.InBounds(map))
                        FleckMaker.ThrowHeatGlow(c2, map, shells[s] < 0.6f ? Rand.Range(0.85f, 1.2f) : Rand.Range(0.45f, 0.8f));
                }
            }
            // 火光亮（中心附近）+ 烟柱
            for (int f = 0; f < 6; f++)
                FleckMaker.ThrowFireGlow(cv + Gen.RandomHorizontalVector(2.2f), map, Rand.Range(0.6f, 0.95f));
            for (int m = 0; m < 5; m++)
                FleckMaker.ThrowSmoke(cv + Gen.RandomHorizontalVector(1.4f), map, Rand.Range(2.0f, 2.8f));
        }

        /// <summary>
        /// 简单提前量：在相对坐标系（射手静止）中解 |r0 + vRel·t| = muzzleSpeed·t 的二次方程，
        /// 返回目标提前量瞄准点（世界系）。无解（目标逃脱/弹速不足）时回退瞄准当前位置。
        /// </summary>
        private DVector3 ComputeLeadAimPoint(DVector3 shooterPos, DVector3 shooterVel, DVector3 targetPos, DVector3 targetVel, double muzzleSpeed)
        {
            DVector3 r0 = targetPos - shooterPos;
            DVector3 vRel = targetVel - shooterVel;
            double r0Sq = r0.sqrMagnitude;
            if (r0Sq < 1e-6) return targetPos;

            double a = vRel.sqrMagnitude - muzzleSpeed * muzzleSpeed;
            double b = 2.0 * DVector3.Dot(r0, vRel);
            double c = r0Sq;

            double t = 0.0;
            if (System.Math.Abs(a) < 1e-9)
            {
                if (System.Math.Abs(b) < 1e-9) return targetPos;
                t = -c / b;
            }
            else
            {
                double disc = b * b - 4.0 * a * c;
                if (disc < 0.0) return targetPos; // 目标逃脱，无法命中
                double sqrtDisc = System.Math.Sqrt(disc);
                double t1 = (-b - sqrtDisc) / (2.0 * a);
                double t2 = (-b + sqrtDisc) / (2.0 * a);
                if (t1 > 0.0) t = t1;
                else if (t2 > 0.0) t = t2;
                else return targetPos;
            }

            if (t <= 0.0) return targetPos;
            // 相对坐标系正确外推：射弹从射手当前位置沿 (r0 + vRel·t) 方向出膛，
            // 射手自身速度已在 vRel 中扣除（射弹飞行中射手也在移动）。
            // 原实现 targetPos + targetVel·t 用绝对速度外推，共轨场景（船速≈弹速量级）
            // 会偏出 目标AABB（如 2.4km/s×0.27s≈650m >> 30m AABB）导致必然脱靶。
            return targetPos + vRel * t;
        }

        /// <summary>
        /// 激光武器：立即射线命中检测，不生成射弹（定向能，即时命中无需提前量）。
        /// 候选（A）= 战斗区块正方体粗筛 + 射程球内过滤（B 走格预留）；精确判定 = 当前时刻
        /// 世界系 slab → 最小 tEntry（遮挡语义：只命中最近一艘）→ 旋转正确版 part 检测。
        /// </summary>
        private void FireRayWeapon(SpaceEntityGroup group, WeaponInstance weapon, int groupId, DVector3 spawnPos, DVector3 direction)
        {
            var spaceGame = GetSpaceGameComp();
            if (spaceGame == null) return;

            DVector3 startPos = spawnPos;
            DVector3 dir = direction;
            double beamLength = weapon.def.maxRange; // Ray 语义：光束长度（Def 与 orbitalEngageRange 对齐）
            DVector3 endPos = startPos + dir * beamLength;
            int systemBodyId = spaceGame.ResolveReferenceFrameId(group.CelestialBodyId);

            if (DebugDetailedCombat)
            {
                Log.Message($"[激光发射] Group {groupId} 起点=({startPos.x:F0},{startPos.y:F0},{startPos.z:F0}) 方向=({dir.x:F3},{dir.y:F3},{dir.z:F3}) 射程={beamLength:F0}m");
            }

            // 候选收集：A 正方体粗筛（当前）；B 线段走格（预留切换点，见 CollectRayCandidates）
            CollectRayCandidates(groupId, systemBodyId, startPos, endPos, beamLength, rayCandidateResults);

            // 候选收集详情（详细日志）：粗筛后候选船数 + 每艘距离（验证正方体粗筛 + 射程球过滤）
            if (DebugDetailedCombat)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("[激光候选] G").Append(groupId).Append(" 射程=").Append(System.Globalization.CultureInfo.CurrentCulture, $"{beamLength:F0}")
                  .Append("m 候选船数=").Append(rayCandidateResults.Count);
                if (rayCandidateResults.Count > 0)
                {
                    sb.Append(" 列表:");
                    foreach (var cg in rayCandidateResults)
                    {
                        if (cg == null) continue;
                        double cd = (GetGroupPos(cg) - startPos).magnitude;
                        sb.Append(" G").Append(cg.GroupId).Append('@').Append(System.Globalization.CultureInfo.CurrentCulture, $"{(cd / 1000.0):F1}").Append("km");
                    }
                }
                Log.Message(sb.ToString());
            }

            // 立即射线命中检测：候选集 slab 求交 → 取最近 tEntry（遮挡语义）
            bool hit = false;
            double closestT = double.MaxValue;
            SpaceEntity? hitEntity = null;
            SpaceEntityGroup? hitGroup = null;
            int hitPartIndex = -1;
            bool hitVoxel = false;
            int hitVoxelX = 0, hitVoxelY = 0, hitVoxelZ = 0, hitVoxelMapId = -1;
            DVector3 hitShip = DVector3.zero;     // 命中点（船体局部系，含旋转）
            DVector3 entryShip = DVector3.zero;   // 船壳入口（船体局部系，贯通视觉弹入口）

            foreach (var targetGroup in rayCandidateResults)
            {
                if (!targetGroup.IsActive || !targetGroup.IsCollidable) continue;
                if (targetGroup.GroupId == groupId) continue;

                DVector3 targetGroupPos = GetGroupPos(targetGroup);
                DQuaternion targetGroupRot = PartGeometry.EffectiveRotation(targetGroup.CurrentOrbit.rotation);

                foreach (int entityId in targetGroup.GetEntityIds())
                {
                    var entity = spaceGame.GetEntityById(entityId);
                    if (entity == null || !entity.IsCollidable) continue;

                    // 2026-11-29：世界线段 → 实体局部走唯一收口（entity.Position 是组体系、entity.Rotation 是系统系）。
                    // 激光是瞬时命中 ⇒ 起点/终点用同一个组位置。
                    WorldSegmentToEntityLocal(startPos, endPos, targetGroupPos, targetGroupPos, targetGroupRot, entity,
                        out DVector3 startShip, out DVector3 endShip);

                    // 粗筛盒 = 体坐标系局部包围盒（含件偏移）；`±AabbHalfSize` 会漏掉偏置布局的件。
                    entity.GetLocalBounds(out DVector3 min, out DVector3 max);
                    bool slabHit = CombatGrid.RaySlabIntersection(startShip, endShip, min, max,
                        out double tEntry, out double tExit, out _);
                    // slab 详情（详细日志）：局部系线段 + 盒范围 + tEntry/tExit，逐候选逐实体打印
                    // （命中距离 = tEntry × beamLength，验证"局部系 t = 世界系 t"的旋转保持长度前提）
                    if (DebugDetailedCombat)
                    {
                        Log.Message($"[激光slab] G{groupId}→G{targetGroup.GroupId} E{entityId} 局部线段=({startShip.x:F0},{startShip.y:F0},{startShip.z:F0})→({endShip.x:F0},{endShip.y:F0},{endShip.z:F0}) 盒=({min.x:F0},{min.y:F0},{min.z:F0})..({max.x:F0},{max.y:F0},{max.z:F0}) {(slabHit ? "HIT" : "MISS")} tEntry={tEntry:F3} tExit={tExit:F3} 命中距离={(slabHit ? (tEntry * beamLength) / 1000.0 : 0.0):F1}km");
                    }
                    if (!slabHit)
                        continue;

                    if (tEntry >= closestT)
                        continue;

                    // Part 级精确检测（多 part：**逐 part slab 取最近 tEntry**，§5.3/批 3）。
                    // 线段基准 = 盒进入点（局部系）：part 检测从进入点扫盒内区间。
                    // 旋转保持长度，局部系 t 与世界系 t 一致 → 距离 = t × beamLength。
                    // ⚠ 2026-10-30 裁定（射弹/光束跳过残骸）：**先选件、再提交命中** ——
                    //   全是残骸的实体不遮挡光束（光束穿过去找后面的船），等价于"该实体未命中"。
                    int pickedIndex = -1;
                    DVector3 pickedShip = DVector3.zero, pickedEntry = DVector3.zero;
                    bool pickedVoxel = false;
                    int pickedCellX = 0, pickedCellY = 0, pickedCellZ = 0, pickedMapId = -1;
                    if (entity.Parts.Count > 0)
                    {
                        DVector3 dirShip = (endShip - startShip).normalized;
                        DVector3 boxEntry = startShip + dirShip * (tEntry * beamLength);
                        double maxDistShip = (tExit - tEntry) * beamLength;
                        if (TryFindNearestPart(entity, boxEntry, boxEntry + dirShip * maxDistShip,
                                skipDestroyed: true, out var nearest))
                        {
                            pickedIndex = nearest.PartIndex;
                            double partEnterT = nearest.TEntry < 0.0 ? 0.0 : nearest.TEntry;
                            if (nearest.IsVoxel)
                            {
                                // 2026-11-30 Map 体素：命中格中心作为落点；伤害给该格建筑。
                                pickedVoxel = true;
                                pickedCellX = nearest.VoxelX;
                                pickedCellY = nearest.VoxelY;
                                pickedCellZ = nearest.VoxelZ;
                                pickedMapId = nearest.MapId;
                                pickedShip = MappartVoxelRegistry.CellCenterEntityLocal(nearest.Part, nearest.MapId,
                                    nearest.VoxelX, nearest.VoxelY, nearest.VoxelZ);
                            }
                            else
                            {
                                // partEnterT 是归一化参数（0..1 对应 part 线段），命中距离 = partEnterT × maxDistShip
                                pickedShip = boxEntry + dirShip * (partEnterT * maxDistShip);
                            }
                            // 船壳入口（贯通视觉弹）：命中点沿入射方向反方向延长到 AABB 六面
                            // （RayExitAabb 反向复用，与出膛点几何对称；命中点必在盒内 → 恒出射）
                            pickedEntry = (DVector3)MapCoordMapper.RayExitAabb(
                                new Vector3((float)pickedShip.x, (float)pickedShip.y, (float)pickedShip.z),
                                new Vector3((float)(-dirShip.x), (float)(-dirShip.y), (float)(-dirShip.z)),
                                (Vector3)min, (Vector3)max, out _);
                            // part 详情（详细日志）：盒入口 / part 命中参数 / 命中局部点 / 船壳入口
                            if (DebugDetailedCombat)
                            {
                                Log.Message($"[激光part] G{groupId}→G{targetGroup.GroupId} E{entityId} Part[{pickedIndex}] 盒入口=({boxEntry.x:F1},{boxEntry.y:F1},{boxEntry.z:F1})m partT={partEnterT:F3} 命中局部=({pickedShip.x:F1},{pickedShip.y:F1},{pickedShip.z:F1})m 船壳入口=({pickedEntry.x:F1},{pickedEntry.y:F1},{pickedEntry.z:F1})m 入射局部方向=({dirShip.x:F3},{dirShip.y:F3},{dirShip.z:F3}) voxel={pickedVoxel}");
                            }
                        }
                        if (pickedIndex < 0)
                            continue;   // 全是残骸 ⇒ 光束穿过（不遮挡、不结算）
                    }

                    // 提交命中（有活件且选件成功；或实体无 Part 数据 ⇒ AABB 级兜底）
                    closestT = tEntry;
                    hit = true;
                    hitGroup = targetGroup;
                    hitEntity = entity;
                    hitPartIndex = pickedIndex;
                    hitShip = pickedShip;
                    entryShip = pickedEntry;
                    hitVoxel = pickedVoxel;
                    hitVoxelX = pickedCellX;
                    hitVoxelY = pickedCellY;
                    hitVoxelZ = pickedCellZ;
                    hitVoxelMapId = pickedMapId;
                }
            }

            if (hit && hitEntity != null)
            {
                DVector3 hitPoint = startPos + dir * (closestT * beamLength);
                DVector3 targetCenter = PartWorld.EntityWorldPos(GetGroupPos(hitGroup),
                    PartGeometry.EffectiveRotation(hitGroup.CurrentOrbit.rotation), hitEntity);
                DVector3 impactLocal = hitPartIndex >= 0 ? hitShip : DVector3.Rotate(hitPoint - targetCenter, hitEntity.RotationInverse());
                // 体素命中的落点是格中心（件局部 → 世界）；普通 part 命中点本来就在世界线上。
                DVector3 impactPoint = hitVoxel
                    ? PartWorld.EntityLocalToWorld(hitShip, GetGroupPos(hitGroup),
                        PartGeometry.EffectiveRotation(hitGroup.CurrentOrbit.rotation), hitEntity)
                    : hitPoint;
                lastHitPosition = impactPoint;
                lastHitGroupId = hitGroup.GroupId;
                lastHitTick = Find.TickManager.TicksGame;
                lastHitWeaponType = weapon.def.weaponType;

                if (hitPartIndex >= 0 && hitPartIndex < hitEntity.Parts.Count)
                {
                    var hitPart = hitEntity.Parts[hitPartIndex];
                    if (hitVoxel)
                    {
                        // 2026-11-30 Map 体素：Mappart 不吃 part HP，伤害给命中格建筑。
                        Map? voxelMap = SpaceMapGenerator.FindPocketMap(hitVoxelMapId);
                        bool hitBuilding = false;
                        if (voxelMap != null && MappartVoxelRegistry.TryGetBuildingAt(
                                hitVoxelMapId, hitVoxelX, hitVoxelZ, out var building))
                        {
                            hitBuilding = true;
                            building.TakeDamage(new DamageInfo(DamageDefOf.Bullet, weapon.def.damagePerShot, weapon.def.armorPenetration));
                        }
                        if (DebugDetailedCombat)
                        {
                            Log.Message($"[激光体素] Tick={lastHitTick} Group{groupId}→Group{hitGroup.GroupId} E{hitEntity.EntityId} Part[{hitPartIndex}] " +
                                        $"cell=({hitVoxelX},{hitVoxelY},{hitVoxelZ}) layer={hitVoxelY + 1} 建筑={(hitBuilding ? "命中" : "地板/屋顶(无伤害)")} map={hitVoxelMapId}");
                        }
                        if (voxelMap != null)
                            SpawnPenetrationMote(hitEntity, voxelMap, hitShip, entryShip);
                    }
                    else
                    {
                    float preHP = hitPart.hp;
                    // 应用伤害（§11.2 双通道：结构走装甲、维护不吃装甲；走组件回调 OnDamaged/OnDestroyed）
                    hitPart.ApplyProjectileDamage(weapon.def.damagePerShot, weapon.def.armorPenetration);
                    if (DebugDetailedCombat)
                    {
                        Log.Message($"[激光命中!] Tick={lastHitTick} Group{groupId}→Group{hitGroup.GroupId} Part[{hitPartIndex}]\"{hitPart.defName}\" HP={preHP:F0}→{hitPart.hp:F0} 命中点=({hitPoint.x:F0},{hitPoint.y:F0},{hitPoint.z:F0})");
                    }
                    if (hitPart.isDestroyed)
                    {
                        hitEntity.MarkPartDestroyed(hitPart.partId);
                        if (DebugDetailedCombat)
                        {
                            Log.Message($"[Part摧毁] Entity{hitEntity.EntityId} Part[{hitPartIndex}]\"{hitPart.defName}\" 已被摧毁");
                        }
                    }

                    // 定向能贯通视觉弹：命中目标有 Map → 从船壳入口贯穿到落点（光束切进船体）
                    // 多 part：只有命中挂图舱盒才映射图内；非挂图件（引擎/储罐）不落图。
                    // B6：按命中 part 的 linkedMapId 选图（多图船不再只能落在主图）。
                    if (hitPart.linkedMapId >= 0)
                    {
                        Map targetMap = SpaceMapGenerator.FindPocketMap(hitPart.linkedMapId);
                        if (targetMap != null)
                            SpawnPenetrationMote(hitEntity, targetMap, hitShip, entryShip);
                    }
                    }
                }
                else
                {
                    if (DebugDetailedCombat)
                    {
                        Log.Message($"[激光命中!] Tick={lastHitTick} Group{groupId}→Group{hitGroup.GroupId} Entity{hitEntity.EntityId} AABB 命中点=({hitPoint.x:F0},{hitPoint.y:F0},{hitPoint.z:F0})");
                    }
                }

                activeLaserBeams.Add(new LaserBeamInstance
                {
                    startPos = startPos,
                    endPos = impactPoint,
                    remainingTicks = 60,
                    totalTicks = 60,
                    systemBodyId = systemBodyId
                });
                RecordContact(-1, weapon.def, true, groupId, -1, hitGroup, hitEntity, systemBodyId, impactPoint, impactLocal, dir);

                // 命中判定汇总（详细日志）：候选船数 + 命中距离（遮挡语义下 = 最近一艘）
                if (DebugDetailedCombat)
                {
                    Log.Message($"[激光命中判定] G{groupId}→G{hitGroup.GroupId} 命中距离={(hitPoint - startPos).magnitude / 1000.0:F1}km 候选={rayCandidateResults.Count}艘 最近tEntry={closestT:F3} 命中点=({hitPoint.x:F0},{hitPoint.y:F0},{hitPoint.z:F0})");
                }
            }
            else
            {
                // 未命中详情：候选船数（0 = 粗筛/射程过滤后无目标；>0 = 全部 slab 未中）
                if (DebugDetailedCombat)
                {
                    Log.Message($"[激光未命中] Group {groupId} 射线无碰撞（候选船数={rayCandidateResults.Count}）");
                }
                activeLaserBeams.Add(new LaserBeamInstance
                {
                    startPos = startPos,
                    endPos = endPos,
                    remainingTicks = 60,
                    totalTicks = 60,
                    systemBodyId = systemBodyId
                });
            }
        }

        /// <summary>
        /// 定向能射线候选收集：方案 A = 战斗区块正方体粗筛 + 射程球内过滤（当前启用）；
        /// 方案 B = 线段走格（射程 >~100km 正方体格数爆炸、或需要更紧候选时切换，只改下面一行）。
        /// 公共过滤：活性 + 可碰撞 + 排除自己。阵营不过滤（水火无情：光束路径上任何船都遮挡）。
        /// </summary>
        private void CollectRayCandidates(int shooterGroupId, int systemBodyId, DVector3 startPos, DVector3 endPos,
            double beamLength, HashSet<SpaceEntityGroup> results)
        {
            var combatGrid = GetCombatGrid();
            results.Clear();
            if (combatGrid == null) return;

            // 方案 A（当前）：正方体粗筛（覆盖格数 ≈ (2R/20)³，50km → 125 格，多数 miss）
            combatGrid.CollectShipsInCube(systemBodyId, startPos, beamLength, results);

            // 方案 B（预留切换点）：线段走格，候选更精确（GetShipsNearSegment 已实现，待需要时启用）
            // combatGrid.GetShipsNearSegment(systemBodyId, startPos, endPos, results);

            double maxRangeSq = beamLength * beamLength;
            results.RemoveWhere(g =>
            {
                if (g == null || !g.IsActive || !g.IsCollidable || g.GroupId == shooterGroupId) return true;
                return (GetGroupPos(g) - startPos).sqrMagnitude > maxRangeSq; // 射程球内
            });
        }

        /// <summary>
        /// 群组销毁时清理相关战斗缓存。
        /// 由 SpaceGameComp.DestroyGroup 在级联销毁中调用。
        /// </summary>
        public void OnGroupDestroyed(int groupId)
        {
            groupWeapons.Remove(groupId);
            shipLastPositions.Remove(groupId);
            shipPrevPositions.Remove(groupId);
            shipPrevAabbs.Remove(groupId);
            shipStepRotations.Remove(groupId);
            groupCollisionCache.Remove(groupId);
            // 射弹继续飞行，不清理
        }

        /// <summary>
        /// 新组注册时把**出生位置**记为上一位置：否则 `SyncAllShipsToGrid` 第一次看到它时
        /// 已经在本物理步末尾，扫掠段只剩当前点 ⇒ 一步跨过对方的新船（10 km/s 演示）永远不撞。
        /// 已有记录不覆盖（正常注册的组不动）。
        /// </summary>
        internal void NoteGroupSpawned(SpaceEntityGroup group)
        {
            if (group == null) return;
            int gid = group.GroupId;
            if (!shipLastPositions.ContainsKey(gid))
                shipLastPositions[gid] = GetGroupPos(group);
            shipPrevPositions.Remove(gid);
            shipStepRotations.Remove(gid);
            groupCollisionCache.Remove(gid);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            ProjectileInstance.ExposeIdCounter();
        }
    }

    /// <summary>
    /// 爆炸视觉残留数据，物理效果（范围损伤/径向冲量）即时结算，此对象仅用于绘制扩散闪光。
    /// </summary>
    public class ExplosionInstance
    {
        internal bool HasImpactEvent;
        public DVector3 position;
        public double maxRadius;
        public int remainingTicks;
        public int totalTicks;
        public int systemBodyId = -1;   // 所属参考系（渲染时转绝对坐标）
    }

    /// <summary>
    /// 激光射线视觉残留数据，不参与物理模拟。
    /// </summary>
    public class LaserBeamInstance
    {
        public DVector3 startPos;
        public DVector3 endPos;
        public int remainingTicks;
        public int totalTicks;
        public Color color = new(1f, 0.2f, 0.2f, 0.85f);
        public float widthMeters = 0.15f;
        public float minimumViewWidth = 0.15f;
        public int systemBodyId = -1;   // 所属参考系（渲染时转绝对坐标）
    }
}
