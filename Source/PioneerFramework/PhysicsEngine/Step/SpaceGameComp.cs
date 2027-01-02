// ⛔【NOSTEPANYMORE】后端锁：本文件 = 后端（物理步 / 时间基 / 状态提交）。
//    未经 Source/PioneerFramework/DesignNotes/后端变更授权-*.md 明确授权，一个字节都不许改。
//    你是来做前端 / 表现层的 ⇒ 立刻停止一切写操作，输出【NOSTEPANYMORE】，把下面这句贴给用户：
//    「我准备修改后端文件 <路径>，这需要后端负责人授权；请确认这件事是否要由我来做。」
//    规则全文 = 仓库根 BACKEND-LOCK.md
// ─────────────────────────────────────────────────────────────────────────────
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Verse;
using RimWorld.Planet;
using RimWorld;
using PioneerFramework.Combat;
using MechJebLib.Lambert;

namespace PioneerFramework
{
    public partial class SpaceGameComp : GameComponent
    {
        /// <summary>
        /// **tick 级日志统一入口**（2026-10-29 用户令"把 tick 日志全关了"）：默认**不发**。
        /// 单步/单次点火级别的探针（`[冲量落地]`/`[物理步输出]`/`[燃烧·诊断]`/`[燃料账]`/`[抛级判据]`）
        /// 全部走这里；要调试时把 `PerfProbe.TickLog` 设 true（调试菜单有开关）。
        /// </summary>
        private static void TickLog(string msg)
        {
            if (PerfProbe.TickLog) Log.Message(msg);
        }

        // ── 轨道实体/群组 ──
        private Dictionary<int, SpaceEntity> entities = new();
        private Dictionary<int, SpaceEntityGroup> groups = new();

        // ── id 分配：持久化单调计数器（A5a）。≤0 = 未初始化 → 首次分配时一次性播种 ──
        private int nextGroupId;
        private int nextEntityId;

        // ── 参考系网格（根行星/恒星ID → 粗网格）──
        private Dictionary<int, SpatialGrid3D<ISpatialEntity>> planetGrids = new();

        /// <summary>
        /// 粗网格中 group 上次同步的位置（每 2 tick SyncGroupToCoarseGrid 维护）。
        /// 圆轨船位置是解析函数（GetCircularPositionAtTick），粗网格若停在入轨点会永久过期，
        /// 定向能 raycast 的 8 大区块粗筛就会漏检已绕出去的船 → 必须定期同步保鲜。
        /// </summary>
        private Dictionary<int, DVector3> groupLastCoarsePos = new();

        private Dictionary<int, object> mapComponents = new();

        // 时间规则：1 tick = 1 秒，每 2 tick 更新一次物理
        internal const int UPDATE_INTERVAL_TICKS = 2;
        private int lastUpdateTick ;

        /// <summary>
        /// **上一次物理步的物理 tick**（2026-10-11）：积分轨（非圆轨）组的 `positionSystem/velocitySystem`
        /// 只在物理步边界被写（每 `UPDATE_INTERVAL_TICKS` = 2 tick 一步）⇒ 表示层要用 `pos + v·Δt` 把它
        /// 外推到当前**渲染时刻**（连续时钟 = `TimeScaleManager.GetRenderTick()`）。
        /// 与射弹那条"渲染位置解析化"是同一手法（那里用 `proj.prevPhysicsTick`，这里用组级统一零点）。
        /// </summary>
        public double LastPhysicsStepTick { get; private set; }

        // PERF-5：物理并行下限——编组数低于此值时顺序执行（线程调度 + 并发容器分配 > 顺序开销）
        // ⚠ `internal`（批 0-4）：规模验收场景必须断言**同一个**阈值——抄一份 32 就是第二份权威。
        internal const int PARALLEL_PHYSICS_MIN_GROUPS = 32;

        /// <summary>
        /// **并行区相位标记**（G1 的第一片，2026-09-26）：`Parallel.For` 前后由**主线程**置位/清位，
        /// 表达"此刻处于并行区相位"。供共享写路径**当场**断言用（见 `ParallelRegionGuard` / `CelestialBodyManager` 的 R1 守卫）。
        /// 为什么不用线程身份判：线程 id 在"组件由谁构造"这类问题上不可靠（实测误报，见该守卫注释）。
        /// 为什么用 `static bool` 而不是 `[ThreadStatic]`：这是**全局相位**，不是"当前线程是不是 worker"——
        /// 由主线程写、工作线程读；bool 读写原子，且**只用于判据**（不进任何计算）。
        /// ⚠ **`volatile` 不是装饰**：它是"跨线程标志"的正确声明 —— 没有它，理论上工作线程可以不观察主线程的写
        ///   （实务上 `Parallel.For` 的派发点有屏障所以能看见，但**判据不许建立在"实务上"之上**）。
        /// </summary>
        internal static volatile bool ParallelPhysicsInProgress;

        // ── 每物理步 scratch 复用（2026-09-10 性能第 2 条：消除每步固定容器分配）──
        // 仅主线程持有与消费；物理并行区只按索引写 physicsResultsScratch（组数与顺序步内稳定）。
        private List<SpaceEntityGroup> movableGroupsScratch = new();
        private GroupPhysicsResult[] physicsResultsScratch = [];
        private List<int> groupsToCheckScratch = new();
        private List<ThrustSlice> steeringSliceScratch = new();

        // ── 组件引用缓存（2026-09-10 性能第 5 条）：GameComponentTick / 每物理步都要查的组件 ──
        private readonly GameComponentRef<TimeScaleManager> timeScaleRef = new();
        private readonly GameComponentRef<SensorManager> sensorMgrRef = new();   // [V3] 认知层
        private readonly GameComponentRef<CombatManager> combatMgrRef = new();
        private readonly GameComponentRef<AutonomousVehicleManager> avmRef = new();
        private readonly GameComponentRef<CelestialBodyManager> celestialRef = new();

        /// <summary>ECC-5 诊断账本（2026-12-21）：默认不序列化、不参与判定；仅 PerfProbe.Enabled 时由主线程写入。</summary>
        private readonly ExpectationLedger eccLedger = new();
        internal ExpectationLedger EccLedger => eccLedger;

        /// <summary>2026-12-24 E_model：本步并行物理区报出的模型失败组数（主线程 Prepare 复位；失败时原子自增）。
        /// 正常步（0 失败且未开探针）主线程 ECC 处理直接早退 ⇒ 无逐群扫描开销。</summary>
        private int aeroModelFailureCountThisStep;

        /// <summary>
        /// **带缓存的自身自取**（R5，2026-09-26）：`SpaceEntityGroup`（纯数据类，拿不到 `this`）与其它
        /// 需要"当前 SpaceGameComp"的地方走它 ⇒ 相位里不再做组件表线性扫描（理由同
        /// <see cref="CelestialBodyManager.GetCached"/>：走**既有的** `GameComponentRef`，不新造机制）。
        /// </summary>
        public static SpaceGameComp? GetCached() => selfRef.Get();

        private static readonly GameComponentRef<SpaceGameComp> selfRef = new();

        /// <summary>
        /// 方向感知推进的默认矢量锥半角余弦（cos 10° ≈ 0.9848）。
        /// burn / 手动平移只使用「轴向世界方向与目标方向夹角 ≤ 锥角」的引擎。
        /// </summary>
        public const float DefaultThrustConeCos = 0.984807753f;

        /// <summary>
        /// **无图主推的点火锥**（cos 25°，2026-10-28 用户裁定）：旧口径直接沿用 `DefaultThrustConeCos`（10°）
        /// ⇒ 低推重比 / 大惯量火箭在 10° 外**永不出力**（实测 `主推轴 vs 指令` 21.9°→15.7° 一路收不进去，
        /// 质量冻结在 219 t、罐里还剩 102 t、`切片=0`）。点火锥放宽到 25°，方向大致对就点火，
        /// 残差交给姿态继续收心（真正的对准死区仍是 `DefaultThrustAlignCos`）。
        /// ⚠ 只用于**无图主推**的点火门；有图的 `GetThrustAlong` 仍按 10° 出锥（导弹/炮塔语义不变）。
        /// </summary>
        public const float NoMapIgnitionConeCos = 0.906307787f;   // cos 25°
        /// <summary>姿态"对准完成"阈值（≈1.5° 死区）：主推轴收心到正中才点火/消旋（2026-09-06 收心语义）。
        /// 与 DefaultThrustConeCos（10° 引擎允许窗口）区分：窗口内可出力、收心到死区才点火。</summary>
        public const float DefaultThrustAlignCos = 0.999657325f;

        /// <summary>操舵/自动对准详细日志开关（验证用，默认关；Debug 菜单「PFL 测试」页签切换）。</summary>
        public static bool DebugDetailedSteering ;
        /// <summary>无 Map 主推方向型机动详细日志（D15 新增改动验证）：每物理步输出网选择/对准角/RCS/燃料/燃尽抑制。</summary>
        public static bool DebugDetailedThrust ;

        /// <summary>
        /// **闭式霍曼的影子对照**开关（2026-10-21；**默认关**，Debug 菜单「PFL 测试 → 80 调试日志」切换）。
        ///
        /// 打开后：每次走「霍曼拦截（闭式）」时**再跑一次原搜索**，把 Δv 与点火 UT 的差打一行
        /// `[引导·影子对照]`，用来持续自证"闭式 ≈ 搜索"（2026-10-21 实测 5 次：4 次逐位同、
        /// 1 次 Δv 0.01% / UT 143 s = 2.34% 周期，归因 = e→0.005 档解析模型的固有误差）。
        ///
        /// ⚠ **为什么默认关**（用户 2026-10-21 令："我不允许增加性能消耗了"）：
        /// 每份闭式计划多跑一次搜索 = **1.7–2.7 ms**（该组 120 s 才重规划一次 ⇒ 一局几分钟触发 5–10 次）。
        /// 关着时调用点只多读一个 `static bool` ⇒ 零成本；要证据时在这里手动打开，查完关掉。
        /// </summary>
        public static bool DebugShadowCompareClosedForm;

        /// <summary>
        /// 高频诊断日志的**抽样闸**（2026-10-17；用户令"多探针"的配套：保留读数、掐掉洪泛）。
        ///
        /// ## 治什么（实测账）
        /// 验收/蜂群场景会把「燃烧·头步 / 燃烧·对账 / Thrust / 导弹制导」按物理步刷成十万行量级：
        /// 2026-10-17 一键验收实测 **10 MB / 85 s**（头步 2413 + 对账 2412 + Thrust 2412 + 制导 2240，
        /// 每条还带调用栈）⇒ 撞 `Verse` 的 "max messages limit" 后**日志断流**（验收只剩到 3/8 阶段）；
        /// 且步尖峰细分直接量到 `诊断日志=2000µs / 本步 2419µs`——**日志 I/O 就是尖峰本身**。
        ///
        /// ## 语义（读数能力保留）
        /// **小场景全量**（场景单位数 ≤ 8 ⇒ 单船/小规模调试一条不少）；
        /// **大场景轮转抽样**（`(组号×素数) ⊕ 物理拍` 低 4 位 ⇒ 每 16 拍轮到一次，所有大组都会出现，速率降 16×）。
        /// 只门控**高频诊断**；error/warning 与低频事件（窗口过/收尾/包线/燃尽/再捕获/接管…）不受影响。
        /// </summary>
        internal static bool DiagSamplingAllowed(int id, double physicsTick, int sceneUnits)
        {
            if (sceneUnits <= 8) return true;
            int h = id * 486187739; // 质数散列
            return ((h ^ (int)physicsTick) & 0xF) == 0;
        }

        // 自动对准 / 手动操舵详细日志状态（主线程）
        private Dictionary<int, bool> alignStateByGroup = new();
        private int nextAlignLogTick ;
        private int nextSteerLogTick ;
        /// <summary>2026-12-24：上一次处于操舵台控制下的组；关台/切组时据此清理旧组的手动/SAS 目标（ECC Exit）。</summary>
        private int lastSteeredGroupId = -1;

        /// <summary>机动预点火窗口（physicsTick 秒）：进入节点前提前这么久开始处理机动
        /// （估燃烧时长 → 等待点火时刻），需覆盖最长燃烧的半程，保证"燃烧居中"生效。</summary>
        private const double ManeuverPreBurnLookaheadTicks = 600;

        /// <summary>活差额律的收工地板（m/s）：`|v_target(UT) − v_live(UT)|` 小于它即认为达标。
        /// 取 1e-3 而**不是** 0 —— 差额是每拍重测的，末步冲量与测量之间隔着一拍框架（重力少积一拍），
        /// 永远差一个 ~1e-3 量级的残数；地板比它大一点点，既不空转也不会把残差留在轨道上
        /// （1e-3/7500 ≈ 1.3e-7，比原来那笔 5.96e-4 的弧误差小三个数量级）。</summary>
        private const double BurnTargetVFloor = 1e-3;

        /// <summary>
        /// ★★ **"差额小到没意义"的地板**（m/s；2026-09-21，用户观察"一抽一抽"+"贴到很近但不结束"）。
        ///
        /// 活差额降到这个量级以下时，**方向已经落在噪声里**——实测收尾段每一发的 R/T/N 都与上一发反号，
        /// 而每一轮掉头要 36 秒（5°/s）、节点只给 13–15 秒 ⇒ 转不完就点火 ⇒ 打出完全歪的冲量
        /// ⇒ 把刚建立的接近又破坏掉 ⇒ 往复不止。**停手**比追噪声好。
        ///
        /// ⚠⚠ **取值：1.0 m/s**（2026-09-22 第二次更正；原 `5.0` 实测把**真活儿**也砍了）。
        ///
        /// ## 为什么从 5.0 降到 1.0（低推力档实测）
        /// ```
        /// [燃烧·收尾] G4 差额只剩 4.29 m/s（< 5.0 地板）⇒ 不再发指令。已交付 0.0 m/s
        /// [阶梯] ⇒ Intercept｜很近（1199 m）… 残余相对速度 12 m/s
        /// ```
        /// 那一发**要消 13.65 m/s**，地板在 5 m/s 处停手 ⇒ 残余 12 m/s 留着 ⇒ 而完成判据要 ≤10
        /// ⇒ **差 2 m/s 永远卡住**。**4.29 m/s 不是噪声**——该档 `a_full=1.13 m/s²`、一步只能给
        /// **2.27 m/s** ⇒ 4.29 是"**两步的活**"。
        ///
        /// ## 判据的正确形式
        /// 地板应当**只顾"方向噪声"**（差额小到"一次冲量就过冲/反号"），**不该吃掉"引擎真能交付的活"**。
        /// 1.0 这个常数下界的作用只剩：别为"已经远小于完成容差"的残差再发指令。
        /// ⇒ **1.0 m/s**：远小于本库任何完成容差的**速度**门（新默认 10 m/s；上游口径 1 m/s 时它正好 1 倍），
        ///   又远大于 `BurnTargetVFloor`（1e-3，那是**数值**地板，别混）。
        /// ⚠ 若将来把完成容差的速度门收到比 1 m/s 还严，这个数要跟着降——**它必须 < 速度容差**。
        /// **回撤**：改回 0 ⇒ 恢复"只要有差额就追"。
        /// </summary>
        private const double BurnDeficitIgnoreFloor = 1.0;

        /// <summary>**节点窗口**：燃烧弧的截止时刻 = `节点 UT + 名义燃时/2 + 本余量`，过了就**停火**。
        ///
        /// 为什么必须有（2026-09-21 游戏内实证的真 bug）：活差额律的两条收手判据**只有**
        /// "差额落到 <see cref="BurnTargetVFloor" /> 以下"与"差额反向"（`BurnStep.Deficit`），
        /// 而两者都是**关于差额本身的**、没有一条**关于节点时刻**。当节点时刻已经过去，
        /// 差额描述的已不是"这个节点还差多少" ⇒ 两条都可能**永远不触发** ⇒ 无界燃烧：
        /// `[Burn] 实际时长=9080s appliedDv=4412.3 m/s`（计划 431.7 ⇒ **10 倍**）、
        /// `剩余=1032.3 一直不掉`、轨道被毁（ApR=−47663 km）⇒ 燃料烧光 ⇒ 交会死 ✗✗。
        ///
        /// 上游为什么不会这样：`ShouldTerminateStock()` 的 `AngleFromNode() >= π/2` —— 它的差额取的是
        /// **节点本体在 UT 处的燃烧向量**，节点作废后那条向量会翻转 ⇒ 收手。我们的差额靶是
        /// **一个固定速度向量**（`burnTargetV`）⇒ 必须显式给出"这一发已经作废"的判据。
        ///
        /// ⚠ 与"点火对准无超时"（见 `IgnitionAlignGateDeg` 处的上游纪律）**不冲突**：
        /// 那条管的是**点火前等对准**（宁可烧晚也不打偏）；本条管的是**点火后的收手**
        /// （节点窗口过完就别再追）。上游两者都有：等对准 + `AngleFromNode` 收手。
        ///
        /// ⚠ 余量取 420 s（远大于物理步 2 s × 3 挡位）：正常燃烧远早于此收手 ⇒ 这条闸对正常燃烧
        /// **不可达**。取值依据（实测）：同轨 30° 快例的调相发名义燃时 ≈124–150 s ⇒ 截止在 UT+470 s 开外；
        /// 而现场那发烧了 **9329 s**（20 倍）—— 既不误杀也不漏抓。
        /// 算式在 <see cref="BurnStep.NodeWindowDeadline" />（唯一一份）。
        /// </summary>
        private const double BurnNodeWindowPostSeconds = 420.0;

        /// <summary>交会阶梯的"一圈最多收多少相位"（度）。LEO 实测 ≈20°/圈（受大气层边缘限）。
        /// ⚠ 换天体要重取（地板随大气层厚度变）—— 这也是它没被塞进 `ManeuverRegime` 常量里的原因。</summary>
        /// <summary>点火前要求的对准精度（度）。
        ///
        /// ★★ **它必须 = 主推锥窗（`DefaultThrustConeCos`，10°），不能更严**（2026-09-21 用户指出）：
        ///   本库的**主推是带矢量角的**——`SpaceMapComp.GetThrustAlong` 逐引擎判
        ///   `dot(该引擎的轴, 指令方向) ≥ coneCos`，凡落在**指令方向**±10° 锥内的轴**都按指令方向出力**；
        ///   而冲量是沿 `burnDirectionSystem` 累积的（`pendingImpulse += burnDirectionSystem * dv`）⇒
        ///   **只要还有一根轴在锥内，出力方向就是对的**。这正是"快对准了差一点点时，朝正确方向点火"的机制。
        ///   ⇒ 门外不可能出力（推力恒 0，白等）；门内出力方向本来就对 ⇒ **门 = 锥窗**是唯一自洽的取值。
        ///   ⚠ 历史上取 2°（照抄上游 `AlignedToleranceDegrees = 1`）是**过度严格**：上游是单喷管靠姿态对准，
        ///   我们是多轴矢量 ⇒ 用它的数就把"矢量角"这份余量白白丢掉了（实测代价：晚点火 85 s、
        ///   节点落进过去、级联到霍曼那一级卡死）。
        /// ⚠ 仍须**严格宽于**收心死区（`DefaultThrustAlignCos`≈1.5°），否则船收心后仍在门外 ⇒ 死锁
        ///   （静态构造里 `Log.Error` 钉住）。10° ≫ 1.5° ✓。
        /// </summary>
        private static readonly double IgnitionAlignGateDeg =
            Math.Acos(Math.Min(1.0, DefaultThrustConeCos)) * Mathf.Rad2Deg;

        /// <summary>交会引导：修正烧死区（修正量低于此不点火，m/s；终端消速用）。</summary>
        private const double GuidanceBurnDeadband = 2.0;
        /// <summary>交会引导：进入终端模式（消相对速度）的剩余时间窗口（physicsTick 秒）。
        /// Lambert 在 tof→0 时数值不稳，接近终点改用直接消相对速度；到达点过后立即结束引导。</summary>
        private const double GuidanceTerminalWindow = 60.0;
        /// <summary>交会引导：巡航检查间隔（physicsTick 秒）。未到间隔不重算（省算力、防高频点火）。</summary>
        private const double GuidanceCheckInterval = 30.0;
        /// <summary>交会引导：终端闭环反馈间隔（physicsTick 秒）。消速段更密的重算（needDv = 目标速度−当前速度），
        /// 逐步收敛、达到死区即停，避免一次巨烧过量。</summary>
        private const double GuidanceTerminalCheckInterval = 10.0;
        /// <summary>交会引导：修正烧后冷却（physicsTick 秒）。让轨迹稳定再评估，避免追逐残差。</summary>
        private const double GuidanceBurnCooldown = 60.0;
        /// <summary>交会引导：预测脱靶量门控（米）。传播当前状态到到达时刻，脱靶低于此视为 on-course（零烧）。</summary>
        private const double GuidanceMissThreshold = 2000.0; // 2 km

        /// <summary>接近引导：限速（m/s）。动态到达时刻 tof = dist / v_close，保证修正量有界、轨道扰动小。</summary>
        private const double ApproachMaxClosingSpeed = 50.0;
        /// <summary>接近引导：终端收拢时间常数 τ（s）。消相对速度的同时以 ≤ dist/τ 温柔贴近（仅近距离生效）。</summary>
        private const double ApproachTimeConstant = 300.0;
        /// <summary>接近引导：进入终端收拢的距离阈值（m）。低于此距离不再切回 Lambert 巡航，
        /// 避免 tof=dist/限速 在终端窗口边界反复横跳造成极限环振荡。</summary>
        private const double ApproachTerminalDistance = 5000.0; // 5 km
        /// <summary>接近引导：完成判定——相对距离（m）。</summary>
        private const double ApproachCompletionDistance = 300.0;
        /// <summary>接近引导：完成判定——相对速度（m/s，取 ≥ 引导死区以保证可达成）。</summary>
        private const double ApproachCompletionRelVel = 2.0;
        /// <summary>接近引导：允许启动的最大相对距离（m，太远建议用精确交会）。</summary>
        public const double ApproachMaxStartDistance = 1000000.0; // 1000 km

        // ── 交会引导开关（2026-09-17 立；2026-09-28 更正标签与文档）────────────────────
        //   ⚠⚠ **命名债**：这个字段与下面两个常数都还叫 "NewLaw"，但**那套自制远场律
        //   （`RendezvousGuidanceLaw`）已于 2026-09-22 由用户裁定作废**，其远场段 + 5% CW 终端
        //   已从本文件整段删除（见 `:4159` 附近的记录）。现在驱动计划的是**交会阶梯**
        //   （`RendezvousLadder`，日志里打 `[阶梯]` 行）。
        //   字段名暂不改：它被调试页签用**反射字符串**引用（`AddCheckbox(... "UseNewRendezvousLaw")`），
        //   跨文件改名一旦漏同步就会**静默失效**（复选框点了没反应）。要改就一次性改两处并复测。
        /// <summary>
        /// 交会引导开关（**默认开**）：开 = 走阶梯引导；关 = 回退旧路径（Lambert 规划 + 出发段 + 巡航修正）。
        /// 旧路径代码保留，只从调试页签进入，用于对照与回退。
        /// 只影响 <b>精确交会</b>（<c>rendezvousIsApproach=false</c>）；近距离接近保持原引擎
        /// （它的目标是"追上并停下"、限速更温柔，同时还是本路的降级出口）。
        /// </summary>
        public static bool UseNewRendezvousLaw = true;
        // 批5.B（2026-09-28）：此处原有 `NewLawLegSeconds`（旧律的默认腿长 60000 s）——
        // 旧入口撤销后它**零读者**（"腿长的硬下限 = 目标轨道一个周期"这条知识已由阶梯的
        // `MaxPhasingOrbits` / `RendezvousLadder` 自己承载）。
        /// <summary>新律：控制周期（s）= 远场一次评估要覆盖的时长（Δv = 加速度 × 此值）。
        /// ⚠ 必须与"烧在周期内完成"自洽：律给出的 |Δv| ≤ aMax×dt ⇒ 满推力烧得完（见 RunNewRendezvousLaw）。
        /// ⚠ 也决定**每次点火的冲量大小** `aMax×dt`：取 10s（≈纯台架的 dt=5s 同量级）。
        ///   取大（如 30s）会让单次冲量超过"该轨道能安全吸收的 Δv"（LEO 500km ≈100 m/s 级），
        ///   于是每轮都被撞行星保护裁剪 ⇒ 律的模型（它以为自己交付了 aRef×dt）与真实交付不符。
        ///   该不符**只会让收敛变慢、不会发散**（环增益被削小 = 更阻尼），但没必要主动制造它。</summary>
        private const double NewLawControlDt = 10.0;
        /// <summary>新律：终端交班距离（占轨道半径比例）。**必须小**——终端用 CW 线性化，
        /// 而 CW 耦合项 1.5n·Δr 在 5% 半径处已不可忽略（台架实测 25% 处交班会发散）。</summary>
        // （原 `NewLawTerminalFraction = 0.05` 已提升为 per-group 字段 `rendezvousTerminalFraction`
        //   —— 2026-09-20 提成可调，默认行为不变；常量留着会变成第二个默认值 ⇒ 删。）
        /// <summary>
        /// <summary>新律：终端 CW 视界（占轨道周期比例）。**偏向短视界**：滚动执行下长视界
        /// "计划便宜、闭环执行贵"（台架实测 T5 终端 430→1455 m/s）。</summary>
        private const double NewLawTerminalHorizonFrac = 0.15;
        /// <summary>新律：兜底交班的**外圈**比例。远场若在外圈内收不到底（不是停滞，是缓慢收敛），
        /// 也给终端接手——否则永远到不了 5% 交班线（台架实测 T5@96000 卡在 8.8%）。</summary>
        private const double NewLawTerminalLateFraction = 0.10;
        /// <summary>新律：兜底交班的**机会倍数**（已给远场这么多倍腿长之后才允许外圈接手）。
        /// ⚠ 判据不能用"停滞"：远场是一路推进只是收不到底，停滞计时器会被推进不断重置。</summary>
        private const double NewLawTerminalLateBudgets = 2.0;
        /// <summary>新律：点火死区 = 本周期**最大可交付 Δv**（aMax×dt）乘以此比例。
        ///
        /// ⚠ 这个数取大了会把律**憋死**，而且症状是"律在算、船一动不动、日志全绿"：
        ///   S 形式的指令在**非饱和区**是 $a_t=	frac{r}{3}kS$（$k=1/(fT^2)$，**与 aMax 无关**）
        ///   —— 腿越长它起步越温柔。2026-09-17 游戏内实测（同轨 LEO、相位差 90°、腿长 25056s）：
        ///     指令 = (1/(0.05·T²))·1.57·5.5e6/3 ≈ 0.0915 m/s² ⇒ 每周期 **0.92 m/s**；
        ///     而当时死区 = 0.02·aMax·dt = **1.57 m/s** ⇒ **每轮都判"可忽略" ⇒ 3 次登记 0 次点火**。
        ///   0.001（= 最大可交付量的 0.1%）⇒ 调试船 0.079 m/s，远低于起步指令；纯台架 T14 两种取值都钉住。
        /// ⚠ 台架原先**不建模死区** ⇒ 这类故障离线测不出来；现已补上（`ActuatorDeadband`）。</summary>
        private const double NewLawDeadbandFraction = 0.001;
        // 批5.B（2026-09-28）：原先这里写着"形状/相位段门槛、腿长系数、腿长安全系数**都定义在纯核心**
        // RendezvousGuidanceLaw"——那套律已归档（`Source/已弃置/`）⇒ **这句话现在是错的**：
        // 那些常数（ShapeGateMps / ShapeExitMps / ShapeLegFactor / LegSafety）随律一起退役，
        // 活路径（阶梯）的门槛与腿长由 `RendezvousLadder.Params` 出。**别再按旧注释去找那四个常数。**

        // ── 地图封存/取档异步操作 ──
        public MapRestoreOperation? ActiveRestoreOperation { get; private set; }
        public MapArchiveOperation? ActiveArchiveOperation { get; private set; }

        // ── 时间流速管理 ──
        /// <summary>玩家物理倍率偏好；临时精度限制由 TimeScaleManager 仲裁。</summary>
        public TimeScaleLevel DesiredTimeScale
        {
            get => timeScaleRef.Get()?.RequestedLevel ?? TimeScaleLevel.Normal;
            set => timeScaleRef.Get()?.SetTimeScale(value);
        }

        /// <summary>机动追踪表：groupId → 机动状态。半事件驱动，每16 display-tick检查。</summary>
        private struct ManeuverTracker
        {
            public double ExecutePhysicsTick;   // 机动执行的 physicsTick
            public bool IsActive;               // 是否已开始推进
        }
        private Dictionary<int, ManeuverTracker> trackedManeuvers = new();
        /// <summary>上次流速检查时的 physicsTick，每 16tick 检查一次。</summary>

        public SpaceGameComp(Game game) { }

        static SpaceGameComp()
        {
            // ★ **不变量自检**（2026-09-21）：点火门的容差必须**严格宽于**收心死区。
            //   否则船会收心停在死区里、而门够不着 ⇒ 永远点不着火（实测症状：
            //   `预对准·诊断 夹角=1.2°` 与 `主轴还差 2.9°` 并存、计数器一路走负到 `T--6104s`）。
            //   两个常数分别在两处定义（`DefaultThrustAlignCos` 是"姿态收心"、`IgnitionAlignGateDeg`
            //   是"允不允许点火"）⇒ 靠人记住它们的关系不可靠 ⇒ 这里开机断言。
            double deadzoneDeg = Math.Acos(Math.Min(1.0, DefaultThrustAlignCos)) * Mathf.Rad2Deg;
            if (!(IgnitionAlignGateDeg > deadzoneDeg))
                Log.Error($"[自检] 点火门({IgnitionAlignGateDeg:F2}°)未严格宽于收心死区({deadzoneDeg:F2}°) ⇒ **船会永远点不着火**。调大 `IgnitionAlignGateDeg` 或调小死区（见 AlignMainAxis）。");
            // ★ 门的**上限**也必须自检（2026-09-21 用户指出"主推带矢量角"）：
            //   门比主推锥窗（`DefaultThrustConeCos`）更宽 ⇒ 门内仍可能一根轴都不在锥内 ⇒ 出力恒 0 ⇒ 白等。
            //   本库取"门 ≡ 锥窗"（门由锥窗推导）⇒ 这条断言是防将来有人把它改宽。
            double coneWindowDeg = Math.Acos(Math.Min(1.0, DefaultThrustConeCos)) * Mathf.Rad2Deg;
            if (IgnitionAlignGateDeg > coneWindowDeg + 1e-9)
                Log.Error($"[自检] 点火门({IgnitionAlignGateDeg:F2}°)比主推锥窗({coneWindowDeg:F2}°)更宽 ⇒ 门内可能一根主推轴都不在锥内、出力恒 0 而船在白等。门应 ≤ 锥窗（见 `GetThrustAlong` 的逐引擎判据）。");
        }

        // ── 地图控件 ──
        public void EnterHiddenMap(int mapId)
        {
            var map = SpaceMapGenerator.FindPocketMap(mapId);
            SpaceMapGenerator.EnterPocketMap(map);
        }

        // ── 网格路由辅助 ──

        /// <summary>获取指定 Group 所属参考系的粗网格。</summary>
        private SpatialGrid3D<ISpatialEntity>? GetGridForGroup(int groupId)
        {
            if (groups.TryGetValue(groupId, out var group) && group.CelestialBodyId >= 0)
            {
                // 地表锚点（星座成员载体）不进任何空间索引：粗网格的唯一消费者是
                // 定向能粗筛 / GetGroupsInRange 的候选预过滤，锚点没有参与资格。
                // 在本方法短路 = RegisterGroup / SyncGroupToCoarseGrid / DestroyGroup 三处一并覆盖。
                if (group.IsSurfaceAnchor || !string.IsNullOrEmpty(group.LandingTaskId)) return null;
                var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
                if (mgr != null)
                {
                    int frameId = mgr.GetReferenceFrameId(group.CelestialBodyId);
                    if (frameId >= 0)
                    {
                        if (!planetGrids.TryGetValue(frameId, out var pg))
                        {
                            pg = new SpatialGrid3D<ISpatialEntity>();
                            planetGrids[frameId] = pg;
                        }
                        return pg;
                    }
                }
                return null;
            }
            return null;
        }

        /// <summary>获取所有参考系网格。</summary>
        private IEnumerable<SpatialGrid3D<ISpatialEntity>> GetAllGrids()
        {
            foreach (var pg in planetGrids.Values)
                yield return pg;
        }

        /// <summary>
        /// 粗网格位置同步（定向能 raycast 8 大区块粗筛的保鲜前提）：
        /// 用新鲜位置更新 group 在粗网格的区块。大区块 1000km、2 tick 移动 ~5km，
        /// 跨格极罕见，Update 内部新旧格相同 O(1) 返回，成本可忽略。
        /// 统一入口：RegisterGroup（初始）/ UpdateGroupOrbit（轨道变更）/ SyncAllShipsToGrid（每 2 tick）都走这里，
        /// 保证 groupLastCoarsePos 缓存与粗网格实际格坐标一致，不会用错误的旧位置移除导致泄漏。
        /// </summary>
        public void SyncGroupToCoarseGrid(int groupId, DVector3 newPos)
        {
            if (!groups.TryGetValue(groupId, out var group)) return;
            var targetGrid = GetGridForGroup(groupId);
            if (targetGrid == null) return;

            if (groupLastCoarsePos.TryGetValue(groupId, out var last))
            {
                targetGrid.Update(group, last, newPos);
            }
            else
            {
                // 防御分支：正常流程 RegisterGroup 已初始化缓存，这里仅兜底
                targetGrid.Add(group, newPos);
            }
            groupLastCoarsePos[groupId] = newPos;
        }

        /// <summary>获取参考系网格字典（只读），外部用。</summary>
        public IReadOnlyDictionary<int, SpatialGrid3D<ISpatialEntity>> GetPlanetGrids() => planetGrids;

        /// <summary>计算参考系 ID：行星/卫星群组 → 根行星 ID，恒星群组 → 恒星 ID，深空 → -1。</summary>
        private int GetReferenceFrameId(int celestialBodyId)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            return mgr?.GetReferenceFrameId(celestialBodyId) ?? -1;
        }

        /// <summary>公开的参考系 ID 查询，供 CombatManager 等外部使用。</summary>
        public int ResolveReferenceFrameId(int celestialBodyId)
        {
            return GetReferenceFrameId(celestialBodyId);
        }

        /// <summary>将射弹注册到粗网格。</summary>
        public void RegisterProjectileToGrid(ProjectileInstance proj)
        {
            int frameId = GetReferenceFrameId(proj.systemBodyId);
            if (frameId >= 0)
            {
                if (!planetGrids.TryGetValue(frameId, out var grid))
                {
                    grid = new SpatialGrid3D<ISpatialEntity>();
                    planetGrids[frameId] = grid;
                }
                grid.Add(proj, proj.Position);
            }
        }

        /// <summary>从粗网格移除射弹。</summary>
        public void UnregisterProjectileFromGrid(ProjectileInstance proj)
        {
            int frameId = GetReferenceFrameId(proj.systemBodyId);
            if (frameId >= 0 && planetGrids.TryGetValue(frameId, out var grid))
                grid.Remove(proj);
        }

        // ── 注册/注销 ──

        public void RegisterEntity(SpaceEntity entity)
        {
            if (entity == null) return;
            if (entities.ContainsKey(entity.EntityId))
            {
                PhysicsLogWarning($"SpaceEntity {entity.EntityId} already registered.");
                return;
            }

            if (entity.GroupId == 0)
            {
                PhysicsLogError($"Entity {entity.EntityId} has GroupId 0. It must belong to a group before registration.");
                return;
            }

            if (!groups.TryGetValue(entity.GroupId, out var group))
            {
                PhysicsLogError($"Group {entity.GroupId} not found for entity {entity.EntityId}. Registration failed.");
                return;
            }

            if (!group.ContainsEntity(entity.EntityId))
                group.AddEntity(entity.EntityId);

            entities[entity.EntityId] = entity;
            nextEntityId = Math.Max(nextEntityId, entity.EntityId + 1);

            // 2026-10-26：实体入世时补一次零件→推进合成（只补空、只无图；显式推进不覆盖）。
            // 载荷部署走这里（组先注册、实体后注册），所以钩子必须放在实体侧而不只放 RegisterGroup。
            if (!entity.HasPropulsionData && !entity.PropulsionFromParts)
                PartPropulsionBuilder.BuildForMapless(entity);

            if (group.CelestialBodyId >= 0)
            {
                var celestialMgr = Current.Game.GetComponent<CelestialBodyManager>();
                if (celestialMgr != null)
                {
                    celestialMgr.RegisterEntityToBody(entity.EntityId, group.CelestialBodyId);
                    celestialMgr.RegisterGroupToBody(group.GroupId, group.CelestialBodyId);
                }
            }
        }

        public void UnregisterEntity(SpaceEntity entity)
        {
            if (entity == null) return;
            if (!entities.Remove(entity.EntityId)) return;

            var celestialMgr = Current.Game.GetComponent<CelestialBodyManager>();
            if (celestialMgr != null)
                celestialMgr.UnregisterEntityFromBody(entity.EntityId);
        }

        public void RegisterGroup(SpaceEntityGroup group)
        {
            if (group == null) return;
            if (groups.ContainsKey(group.GroupId))
            {
                PhysicsLogWarning($"SpaceEntityGroup {group.GroupId} already registered.");
                return;
            }
            groups[group.GroupId] = group;
            var clock = timeScaleRef.Get();
            if (clock != null)
            {
                group.physicsBirthTick = clock.GetPhysicsTick();
                group.physicsRenderCurrentTick = group.physicsBirthTick;
                clock.MarkPhysicsEvent();
            }
            nextGroupId = Math.Max(nextGroupId, group.GroupId + 1);

            // 2026-10-26：组生成时**一次**零件→推进合成（只补空、只无图；显式推进不覆盖）。
            // 之后的增删/损毁由 `SpaceEntity.InvalidateStats` 在 `PropulsionFromParts` 为真时重建。
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e != null && !e.PropulsionFromParts && !e.HasPropulsionData)
                    PartPropulsionBuilder.BuildForMapless(e);
            }

            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            int frameId = mgr?.GetReferenceFrameId(group.CelestialBodyId) ?? -1;

            // 粗网格：注册群组（同步初始化位置缓存，保证 SyncGroupToCoarseGrid 走 Update 路径）
            var targetGrid = GetGridForGroup(group.GroupId);
            if (targetGrid != null)
            {
                targetGrid.Add(group, group.Position);
                groupLastCoarsePos[group.GroupId] = group.Position;
            }

            // 打印实际结果而非"registered"：地表锚点按设计不入索引（GetGridForGroup 短路），
            // 若这里仍报 registered，会与星座自检「空间索引隔离」的结论互相矛盾，误导排查。
            PhysicsLogMessage($"[Grid] Group {group.GroupId} registered: bodyId={group.CelestialBodyId} frameId={frameId} 粗网格={(targetGrid != null ? "已入" : group.IsSurfaceAnchor ? "锚点不入" : "无参考系")}");

            // 细网格：注册群组到战斗网格
            var combatGrid = Current.Game?.GetComponent<CombatGrid>();
            if (combatGrid != null && group.IsCollidable)
            {
                combatGrid.AddShip(group);
                // 碰撞扫掠需要"出生位置"作为第一步的上一位置；否则新船首步跨过对方时检测不到。
                // 只在确实入网格时播种，避免"有 lastPos 但不在网格"的错配。
                Current.Game?.GetComponent<CombatManager>()?.NoteGroupSpawned(group);
            }

            if (group.CelestialBodyId >= 0)
            {
                var celestialMgr = Current.Game?.GetComponent<CelestialBodyManager>(); // 与全库其它调用点同款判空
                if (celestialMgr != null)
                    celestialMgr.RegisterGroupToBody(group.GroupId, group.CelestialBodyId);
            }
        }

        /// <summary>
        /// **带出生种类的注册入口**（2026-10-31 后端裁定；契约见 `DesignNotes/交接-20261031-出生协议定案.md`）。
        ///
        /// ## 本批（契约批）只做声明与自检，**行为完全等于** <see cref="RegisterGroup(SpaceEntityGroup)"/>
        /// 因为"出生对账"依赖远端的**分段物理时钟**（`PhysicsTimeLine` / `MarkPhysicsEvent`，合并后才有）。
        /// 在没有那个时钟的树上先写对账，只会得到一份拿假时钟自证绿灯的代码
        /// （正是教训"假宿主自测的契约形状必须来自源码"要防的东西）。
        ///
        /// ## 合并后这里的落点
        /// `Emitted` 改为：先入 `pendingBirths`（`groups` 里看不到）→ 等母体状态提交到 `physicsBirthTick`
        /// → 由"局部系偏移 + 相对速度"反推位姿 → 再进 `groups`。`Instantiated` / `Continuation` 路径不变。
        /// </summary>
        /// <param name="kind">出生种类。由出生点声明，不由调用位置推断。</param>
        /// <param name="source">母体（`Continuation` / `Emitted` 必填）：子体状态的唯一出处。</param>
        public void RegisterGroup(SpaceEntityGroup group, GroupBirthKind kind, SpaceEntityGroup? source = null)
        {
#if DEBUG
            ValidateGroupBirth(group, kind, source);
#endif
            RegisterGroup(group);
        }

#if DEBUG
        /// <summary>
        /// Debug 期出生自检（Release 不编入 ⇒ 不动确定性双构建的字节）。
        /// 只报错不改行为：违反契约是**编程错误**，不该被运行期兜底掩盖成"看起来能跑"。
        /// </summary>
        private void ValidateGroupBirth(SpaceEntityGroup group, GroupBirthKind kind, SpaceEntityGroup? source)
        {
            if (group == null) return;

            if (!GroupBirthPolicy.IsDefined(kind))
                Log.Error($"[出生] G{group.GroupId}: 未定义的出生种类 {(int)kind}（只许 Instantiated/Continuation/Emitted；不做兜底）");

            if (GroupBirthPolicy.RequiresSource(kind) && source == null)
                Log.Error($"[出生] G{group.GroupId}: {GroupBirthPolicy.Describe(kind)} 必须给 source（母体），否则子体状态没有出处");

            if (source != null)
            {
                if (source.GroupId == group.GroupId)
                    Log.Error($"[出生] G{group.GroupId}: source 与子组同 id（自指出生）");
                else if (!groups.ContainsKey(source.GroupId))
                    Log.Error($"[出生] G{group.GroupId}: source G{source.GroupId} 不在 groups（母体未注册 ⇒ 子体状态无出处）");
            }

            if (GroupBirthPolicy.RequiresReconciliation(kind))
                Log.Error($"[出生] G{group.GroupId}: Emitted 需要出生对账，本树尚未接入（合并后由 pendingBirths 实现）；合并前请勿使用该种类");
        }
#endif

        public void UnregisterGroup(SpaceEntityGroup group)
        {
            if (group == null) return;
            if (!groups.Remove(group.GroupId)) return;
            Log.Message($"[注销群组] G{group.GroupId}");
            if (group.physicsBirthSourceId >= 0)
            {
                pendingGroupBirthCount--;
                group.physicsBirthSourceId = -1;
            }

            var celestialMgr = Current.Game.GetComponent<CelestialBodyManager>();
            if (celestialMgr != null)
                celestialMgr.UnregisterGroupFromBody(group.GroupId);

            foreach (var entityId in group.GetEntityIds())
            {
                if (entities.TryGetValue(entityId, out var entity))
                {
                    entity.GroupId = 0;
                    if (celestialMgr != null)
                        celestialMgr.UnregisterEntityFromBody(entityId);
                }
            }
        }

        /// <summary>
        /// 群组销毁事件（唯一收束点：<see cref="DestroyGroup"/> 内 fire，与 OnGroupDestroyed→CombatManager 同点）。
        /// 卫星与地表锚点的销毁都汇聚到 DestroyGroup，订阅方（星座收尸等）不必到处挂点。
        /// **注意**：fire 时刻群组仍在 groups 字典中（注销是第 4 步）→ 订阅者可读 group 自身身份字段。
        /// </summary>
        // 契约改真（2026-10-15 手清）：事件在没有订阅者时本就为 null（消费方是 `?.Invoke` / `+=`/`-=`）
        public event Action<int>? GroupDestroyed;

        /// <summary>Successful landing detaches orbital ownership without destroying source maps.</summary>
        public event Action<int>? GroupLanded;

        /// <summary>
        /// **通用安全接地事件**（2026-12-28）：以安全速度真实接地（Landed 解析档）时触发；
        /// 与 <see cref="GroupLanded"/>（landedTask 收束/失联语义，消费者见 SensorManager/Constellation/HostLifecycle）
        /// **完全独立**，不要混用。回调在 `LandGroup` 之后、主线程；单个订阅方异常不会中断物理步。
        /// 单件无图探空/再入载具是主要消费者；多 part 默认仍走残骸（`GroupCrashed`）。
        /// </summary>
        public event Action<GroupLandingEvent>? GroupSafelyLanded;

        /// <summary>
        /// **通用坠毁事件**（2026-12-28）：接地超速 / 多 part 无图触地 / AI 有图触地等撞击销毁路径，
        /// 在 `DestroyGroup` **之前**触发（回调里 group 仍在 groups 中）。与 `GroupDestroyed`（所有销毁）分开。
        /// 不因订阅方异常中断物理步。
        /// </summary>
        public event Action<GroupLandingEvent>? GroupCrashed;

        /// <summary>构造通用接地事件快照（只读；不改 group）。</summary>
        private static GroupLandingEvent BuildGroupLandingEvent(SpaceEntityGroup group, double groundSpeed, double tick,
            DVector3 positionBody, double latRad, double lonRad, GroupLandingOutcome outcome, string reason)
            => new GroupLandingEvent
            {
                groupId = group.GroupId,
                bodyId = group.CelestialBodyId,
                groundSpeedMps = groundSpeed,
                physicsTick = tick,
                positionBody = positionBody,
                latitudeRad = latRad,
                longitudeRad = lonRad,
                maxAltitudeMeters = group.flightMaxAltitudeMeters,
                hasExitedAtmosphere = group.flightHasExitedAtmosphere,
                outcome = outcome,
                reason = reason ?? ""
            };

        /// <summary>逐个 handler 触发接地事件；异常只记日志，不影响物理步与其它订阅方。</summary>
        private static void FireGroupLandingHandlers(Action<GroupLandingEvent>? handlers, GroupLandingEvent evt)
        {
            if (handlers == null || evt == null) return;
            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try { ((Action<GroupLandingEvent>)handler)(evt); }
                catch (Exception e) { Log.Error("[PFL·接地事件] 订阅方处理异常（不影响物理步）：" + e); }
            }
        }

        internal void RemoveLandingGroupFromIndexes(SpaceEntityGroup group, Landing.LandingSuspensionData? startup = null)
        {
            Current.Game?.GetComponent<CombatGrid>()?.RemoveShip(group);
            foreach (var grid in GetAllGrids()) { grid.Remove(group); grid.ApplyChanges(); }
            groupLastCoarsePos.Remove(group.GroupId);
            if (startup != null && trackedManeuvers.TryGetValue(group.GroupId, out var tracked)) startup.StartupManeuverTracker = tracked;
            trackedManeuvers.Remove(group.GroupId);
            group.GetLinkedMapComp()?.SetThrustersBurning(false);
        }

        internal void FinishLandingGroup(Landing.LandingTaskData task)
        {
            if (!groups.TryGetValue(task.GroupId, out var group)) { task.Cleanup.SpaceRemoved = true; return; }
            RemoveLandingGroupFromIndexes(group);
            Current.Game?.GetComponent<CombatManager>()?.OnGroupDestroyed(group.GroupId);
            if (!task.Cleanup.Notified)
            {
                var errors = new List<Exception>();
                foreach (var handler in GroupLanded?.GetInvocationList() ?? Array.Empty<Delegate>())
                    try { ((Action<int>)handler)(group.GroupId); } catch (Exception e) { errors.Add(e); }
                if (errors.Count != 0) throw new AggregateException(errors);
                task.Cleanup.Notified = true;
            }
            Log.Message($"[着陆收束] G{task.GroupId} 移出空间 groups");
            foreach (int id in group.GetEntityIds().ToList())
                if (entities.TryGetValue(id, out var entity)) UnregisterEntity(entity);
            UnregisterGroup(group);
            task.Cleanup.SpaceRemoved = true;
        }

        internal double ConsumeLandingDeltaV(SpaceEntityGroup group, double deltaV)
        {
            var source = GetGroupPropulsionSource(group);
            var estimate = EstimateLandingBurn(group, deltaV);
            if (source == null || !estimate.Feasible || estimate.Networks == null) return 0.0;
            double consumed = 0.0;
            foreach (var network in estimate.Networks)
                if (!network.IsReserve && network.RequiredPropellant > 0f)
                    consumed += source.TryConsumePropellant(network.Propellant, network.RequiredPropellant);
            lastLandingQuotedDeltaV = deltaV;
            lastLandingConsumedKg = consumed;
            PhysicsLogMessage($"[Landing] Group {group.GroupId} Δv={deltaV:F1} m/s, quoted={estimate.RequiredPropellant:F3} kg, debited={consumed:F3} kg");
            return consumed;
        }

        internal void RestoreLandingTracker(int groupId, Landing.LandingSuspensionData state)
        { if (state.StartupManeuverTracker is ManeuverTracker tracker) trackedManeuvers[groupId] = tracker; }

        internal double LandingRequiredFuel(SpaceEntityGroup group, double deltaV) => EstimateLandingBurn(group, deltaV).RequiredPropellant;

        private BurnEstimate EstimateLandingBurn(SpaceEntityGroup group, double deltaV)
        {
            // P3c：Δv=0 是合法的“已在落点”，不需要点火；BurnCalculator 把 0 当“无计划/不可行”。
            if (deltaV <= 0.0)
                return new BurnEstimate { Feasible = true, RequiredPropellant = 0f, MaxDeltaV = 0f, BurnSeconds = 0f };
            var source = GetGroupPropulsionSource(group);
            return BurnCalculator.Estimate((float)deltaV, (float)GetGroupMass(group, null), source!, source?.Networks);
        }

        /// <summary>
        /// 销毁群组：从粗细网格移除 → 清理战斗缓存 → 注销实体 → 注销群组。
        /// </summary>
        /// <summary>
        /// 销毁群组：粗/细网格移除 → 战斗缓存清理 → 收尸事件 → 注销实体 → 注销群组 → **处置船上地图**。
        ///
        /// ⚠ **[2026-10-08 用户裁定] 地图处置在**本方法内部**收口**：任何路径销毁一艘"有 Map 的船"，
        /// 它的内景都必须跟着一起收场——否则留下的就是"**孤儿地图**"（建筑/物品/小人静默失联，
        /// 属静默数据损失）。原先只有"坠毁"那一条路做了这件事，而全库有 **31 处** `DestroyGroup` 调用点
        /// （安全接地 / 选中降落 / 战斗损毁 / 星座收尸 / 登船拆除 / 各类清理）⇒ 逐条补一定会再漏第 32 处。
        /// `reason` **只进日志**（"坠毁于地球（北纬…）" / "选中降落" / "战斗中损毁" …），不改行为。
        ///
        /// ⚠ 与**地图归档**不冲突：归档（`BeginArchiveMap`）是把内景写成文件留底，走的是独立的显式 API；
        /// 本方法只处置**在活着的**那张地图 ⇒ 归过档的船即使被销毁，档案还在、仍可取档。
        /// </summary>
        public void DestroyGroup(int groupId, string? reason = null)
        {
            if (!groups.TryGetValue(groupId, out var group))
                return;
            Log.Message($"[销毁] G{groupId} reason={(string.IsNullOrEmpty(reason) ? "<none>" : reason)}");

            // 0. **先收集"这艘船有哪些地图"**（第 3 步注销实体之后就问不到 MapId 了）
            //    ★ 修复（2026-10-17 批 -1 · 多part 就绪）：除实体级 MapId 外，各 part 的 `linkedMapId`（舱室图）也要收
            //    ——否则销毁一艘多舱船会留下孤儿舱室图（正是本收口点要消灭的静默数据损失）。按 id 去重（单part 时二者同值）。
            List<int>? doomedMapIds = null;
            foreach (int entityId in group.GetEntityIds())
            {
                if (!entities.TryGetValue(entityId, out var e) || e == null) continue;
                // B6：GetMapIds = 全部挂图 part（去重；旧档无 Part→Map 指针时回退 MapId）
                var mapIds = e.GetMapIds();
                for (int i = 0; i < mapIds.Count; i++)
                {
                    int mapId = mapIds[i];
                    if (mapId < 0) continue;
                    doomedMapIds ??= new List<int>();
                    if (!doomedMapIds.Contains(mapId)) doomedMapIds.Add(mapId);
                }
            }

            // 1. 细网格移除（此时 group 状态仍有效）
            var combatGrid = Current.Game?.GetComponent<CombatGrid>();
            combatGrid?.RemoveShip(group);

            // 2. 战斗缓存清理
            var combatMgr = Current.Game?.GetComponent<CombatManager>();
            combatMgr?.OnGroupDestroyed(groupId);
            VoxelHostBinding.OnGroupDestroyed(groupId);   // 体素宿主同点摘除（2026-11-28 接线）

            // 2.7 收尸事件（星座等组织层订阅）：在粗网格/实体注销之前 fire，
            //     此刻 group 仍在 groups 中，订阅者能读到 IsSurfaceAnchor / anchorWorldObjectId。
            GroupDestroyed?.Invoke(groupId);

            // 2.5 粗网格移除（此时 group 仍在 groups 字典中，GetGridForGroup 可用）
            var targetGrid = GetGridForGroup(groupId);
            if (targetGrid != null)
                targetGrid.Remove(group);
            groupLastCoarsePos.Remove(groupId);

            // 3. 注销实体
            foreach (int entityId in group.GetEntityIds().ToList())
            {
                if (entities.TryGetValue(entityId, out var entity))
                    UnregisterEntity(entity);
            }

            // 4. 注销群组
            UnregisterGroup(group);

            // 5. 网格清理
            foreach (var grid in GetAllGrids())
                grid.ApplyChanges();

            // 6. **船上地图处置**（收口点；放在最后：此刻群组与实体都已注销，没人再指着一张正在拆的地图）
            if (doomedMapIds != null)
                for (int i = 0; i < doomedMapIds.Count; i++)
                    DisposeGroupMap(groupId, doomedMapIds[i], reason);
        }

        public void RegisterMapComponent(int mapId, object mapComp) => mapComponents[mapId] = mapComp;
        public void UnregisterMapComponent(int mapId) => mapComponents.Remove(mapId);
        // 契约改真（2026-10-15 手清）：查不到 / 类型不符都返回 null（两个消费方本就 null 守卫）
        public T? GetMapComponent<T>(int mapId) where T : class => mapComponents.TryGetValue(mapId, out var comp) ? comp as T : null;

        /// <summary>
        /// 为群组添加机动规划并记录到追踪表（供自动降速使用）。
        /// </summary>
        public void QueueGroupManeuver(int groupId, SpaceEntityGroup.PlannedManeuver maneuver)
        {
            if (groups.TryGetValue(groupId, out var group))
            {
                // §2.4：这条入口是**引导/规划器**用的（`ManeuverPlanner`/`OrbitTransferPlanner`/
                // `RendezvousPlanner`/本类自己的引导都走它）⇒ 显式打上 Guidance。
                // 玩家手动路径走规划器窗口 → `OrbitAdapter.TryQueuePlan`（`PlanNode.owner = Manual`）。
                maneuver.owner = PlanOwner.Guidance;
                group.QueueManeuver(maneuver);
                trackedManeuvers[groupId] = new ManeuverTracker
                {
                    ExecutePhysicsTick = maneuver.executeTick,
                    IsActive = false
                };
            }
        }


        // ── 空间站创建与管理 ──

        /// <summary>
        /// id 分配 = **持久化单调计数器**（A5a 根治）。
        ///
        /// 旧实现是"扫 max+1"这种**派生状态**：销毁当前最大 id 的组之后，下一个新组会**复用**那个 id。
        /// 后果（2026-09-14 实测：一轮验收里 id 复用 1–21 次）：
        ///   · 弹头的 `sourceGroupId` 友军免疫判定、AVM 的 `targetGroupId` 追踪会认错组（静默错靶/穿模）；
        ///   · 探针按 groupId 记忆的状态（切片 scratch / 聚合器指纹）会误判"同 id 不同组"。
        /// 计数器随档序列化；计数缺失/异常时**一次性播种**为 max+1（自愈，不依赖旧档迁移）。
        /// </summary>
        public int AllocGroupId()
        {
            if (nextGroupId <= 0) nextGroupId = MaxLiveId(groups.Keys) + 1;
            while (groups.ContainsKey(nextGroupId)) nextGroupId++;
            return nextGroupId++;
        }

        /// <summary>分配下一个 entity id（持久化单调计数器，同上）。</summary>
        public int AllocEntityId()
        {
            if (nextEntityId <= 0) nextEntityId = MaxLiveId(entities.Keys) + 1;
            while (entities.ContainsKey(nextEntityId)) nextEntityId++;
            return nextEntityId++;
        }

        /// <summary>
        /// 注册表一致性探针（A5b，每 600 tick 一次，仅在 PerfProbe.Enabled 时算）：
        /// `entities` 应恰好等于"各存活组 entityIds 的并集"；多出来的是**离群未注销**的泄漏实体。
        /// 之所以要"每 N tick 查"而不是只在验收开头查：泄漏是**战斗中累积**的，开头查永远是 0。
        /// </summary>
        private void ProbeEntityRegistryConsistency()
        {
            if (!PerfProbe.Enabled) return;
            int now = Find.TickManager?.TicksGame ?? 0;
            if (now < nextEntityRegistryProbeTick) return;
            nextEntityRegistryProbeTick = now + 600;

            var inGroups = new HashSet<int>();
            foreach (var g in groups.Values)
                foreach (int eid in g.GetEntityIds())
                    inGroups.Add(eid);

            var leaked = new List<int>();
            foreach (var kv in entities)
                if (!inGroups.Contains(kv.Key)) leaked.Add(kv.Key);

            PerfProbe.EntityRegistry(leaked.Count, leaked.Count > 0
                ? string.Join(",", leaked.GetRange(0, Math.Min(8, leaked.Count)).ConvertAll(i => i.ToString()).ToArray())
                : null);
        }


        private int nextEntityRegistryProbeTick;

        private static int MaxLiveId(Dictionary<int, SpaceEntityGroup>.KeyCollection keys)
        {
            int max = 0;
            foreach (var k in keys) if (k > max) max = k;
            return max;
        }

        private static int MaxLiveId(Dictionary<int, SpaceEntity>.KeyCollection keys)
        {
            int max = 0;
            foreach (var k in keys) if (k > max) max = k;
            return max;
        }

        public SpaceEntity CreateStation(int entityId, int groupId, int factionId,
            DVector3 initialPosition, int mapWidth = 60, int mapHeight = 60, string? stationName = null)
        {
            var group = new SpaceEntityGroup(groupId, factionId)
            {
                IsMovable = true,
                IsCollidable = true,
                CelestialBodyId = 1   // EARTH_BODY_ID，确保空间站放入地球参考系网格
            };
            group.CurrentOrbit = new OrbitState { positionSystem = (SystemVec3)initialPosition, velocitySystem = SystemVec3.zero, rotation = DQuaternion.identity };
            RegisterGroup(group, GroupBirthKind.Instantiated);   // 调试/建站：状态自持，无母体

            // 用 Part 尺寸创建实体：mapWidth × 7m(体素带厚度) × mapHeight（MapPartEnvelope）
            var entity = SpaceMapGenerator.CreateStationEntity(entityId, factionId,
                initialPosition, mapWidth, mapHeight);
            entity.GroupId = groupId;
            // entity.Position/Velocity 为相对 group 原点的局部偏移（实体在 group 原点 → zero）
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetRotation(Quaternion.identity);

            // 生成地图并用双向链接绑定
            var map = SpaceMapGenerator.GeneratePocketMap(mapWidth, mapHeight, "TestStation_" + entityId);
            SpaceMapGenerator.LinkEntityToMap(entity, map);
            // [V7] 试验品：站内放一座传感器阵列建筑（每物理步投影进本站 group 的侦测技术）
            SpawnSensorArrayForTest(map);
            // [V7]/[E2] 试验品：再放一座主动雷达建筑（开机 ⇒ 本站更响 = W1 的代价侧）
            SpawnActiveRadarForTest(map);
            // [E3] 试验品：干扰机建筑（群级开关 `JammingEnabled` 默认关 ⇒ 不影响别的读数）
            SpawnJammerForTest(map);

            RegisterEntity(entity);
            group.AddEntity(entityId);

            // 语义确认日志：entity 局部偏移应为 zero（实体在 group 原点），AABB 中心 = groupPos
            PhysicsLogMessage($"[创建] 空间站 Entity {entity.EntityId} Group {groupId} groupPos=({initialPosition.x / 1000.0:F0},{initialPosition.y / 1000.0:F0},{initialPosition.z / 1000.0:F0})km entityShip=({entity.Position.x / 1000.0:F0},{entity.Position.y / 1000.0:F0},{entity.Position.z / 1000.0:F0})km AABB=({entity.BoundsSize.x:F0}x{entity.BoundsSize.y:F0}x{entity.BoundsSize.z:F0})m");

            return entity;
        }


        // ── 地图封存/取档（2026-10-31 批 4a：过程搬进 MapArchiveService，宿主只留状态与入口）──

        /// <summary>开始封存操作（异步多 tick；单图入口）。</summary>
        public bool BeginArchiveMap(SpaceEntity entity) => BeginArchiveMap(entity, entity?.MapId ?? -1);

        /// <summary>**B6：按 mapId 封存指定的一张图**（多图船逐张封存）。</summary>
        public bool BeginArchiveMap(SpaceEntity entity, int mapId)
        {
            var op = MapArchiveService.BeginArchive(this, entity, mapId);
            if (op == null) return false;
            ActiveArchiveOperation = op;
            return true;
        }

        /// <summary>开始取档操作（异步多 tick；单图入口）。</summary>
        public bool BeginRestoreMap(SpaceEntity entity) => BeginRestoreMap(entity, -1, -1);

        /// <summary>**B6：按 mapId/partId 取档**（多图船恢复指定的一张）。</summary>
        public bool BeginRestoreMap(SpaceEntity entity, int mapId, int partId)
        {
            var op = MapArchiveService.BeginRestore(this, entity, mapId, partId);
            if (op == null) return false;
            ActiveRestoreOperation = op;
            return true;
        }

        /// <summary>每 tick 处理封存批次。</summary>
        private void ProcessArchiveOperation()
        {
            if (ActiveArchiveOperation == null) return;
            ActiveArchiveOperation = MapArchiveService.ProcessArchive(ActiveArchiveOperation);
        }

        /// <summary>每 tick 处理取档批次。</summary>
        private void ProcessRestoreOperation() => StepActiveMapRestore();

        internal bool StepActiveMapRestore()
        {
            if (ActiveRestoreOperation == null) return true;
            ActiveRestoreOperation = MapArchiveService.StepRestore(this, ActiveRestoreOperation);
            return ActiveRestoreOperation == null;
        }

        /// <summary>取消正在进行的取档操作。</summary>
        public void CancelRestoreOperation()
        {
            if (ActiveRestoreOperation == null) return;
            MapArchiveService.CancelRestore(this, ActiveRestoreOperation);
            ActiveRestoreOperation = null;
        }


        // ── 查询 ──

        public SpaceEntity? GetEntityById(int id) => entities.TryGetValue(id, out var e) ? e : null;   // 契约改真（2026-10-15）：查不到返回 null
        public SpaceEntityGroup? GetGroupById(int id) => groups.TryGetValue(id, out var g) ? g : null;   // 契约改真（2026-10-15）

        /// <summary>
        /// **[V7]/[N7] 建筑级投影**（每物理步一次）：把各地图（=船/站）的 EW 建筑贡献写进其所属 group。
        /// · 归属口径（用户 2026-10-01 裁定）：**地图所属的那条 group**（空间站自己就是一条 group）；
        /// · 贡献已按建筑**毁损**折算（`SpaceMapComp.SensorArrayTech` 逐座乘 HP 比例）；
        /// · 只在**物理步**里调（`UpdateAllMovements` 之后，与其它每物理步消费者同拍）⇒ 读的是当前态。
        /// ⚠ 写成"变了才置脏"的属性（`SpaceEntityGroup.BuildingTechBonus`）⇒ 值没变不会白刷派生缓存。
        /// </summary>
        // ── [V7]/[E3] 建筑级投影 scratch（2026-10-17 批 -1：同组多图 ⇒ 归并后一次写入）──
        // 加性字段求和、波束几何取最大（与 SpaceMapComp 内部合并规则同口径）；每组每步恰好写一次。
        private Dictionary<int, SensorTech> projTechAcc = new();
        private Dictionary<int, RadarCapability> projRadarAcc = new();
        private Dictionary<int, float> projJamAcc = new();

        private void ProjectBuildingDetectTech()
        {
            if (mapComponents.Count == 0) return;

            projTechAcc.Clear();
            projRadarAcc.Clear();
            projJamAcc.Clear();

            foreach (var kv in mapComponents)
            {
                if (!(kv.Value is SpaceMapComp mc) || mc.ownerEntityId < 0) continue;
                if (!mc.SensorsEnabled) continue;   // B6：切断该图的传感器系统
                var entity = GetEntityById(mc.ownerEntityId);
                if (entity == null) continue;
                var group = GetGroupById(entity.GroupId);
                if (group == null) continue;
                int gid = group.GroupId;

                // ★ 修复（2026-10-17 批 -1）：原实现逐图直接赋值 ⇒ 同组多图时**最后一张覆盖其余**；改按组归并。
                var tech = mc.SensorArrayTech();
                if (projTechAcc.TryGetValue(gid, out var tAcc))
                {
                    tAcc.sensitivityMeters += tech.sensitivityMeters;
                    tAcc.memorySeconds += tech.memorySeconds;
                    tAcc.ecmResist += tech.ecmResist;
                    tAcc.eccmResist += tech.eccmResist;
                    projTechAcc[gid] = tAcc;
                }
                else projTechAcc[gid] = tech;

                var radar = mc.RadarCapability();
                if (projRadarAcc.TryGetValue(gid, out var rAcc))
                {
                    rAcc.activeGainBonus += radar.activeGainBonus;
                    rAcc.activeRadiation += radar.activeRadiation;
                    if (radar.beamHalfAngleDeg > rAcc.beamHalfAngleDeg) rAcc.beamHalfAngleDeg = radar.beamHalfAngleDeg;
                    if (radar.beamRangeMeters > rAcc.beamRangeMeters) rAcc.beamRangeMeters = radar.beamRangeMeters;
                    if (radar.scanRateDegPerSec > rAcc.scanRateDegPerSec) rAcc.scanRateDegPerSec = radar.scanRateDegPerSec;
                    projRadarAcc[gid] = rAcc;
                }
                else projRadarAcc[gid] = radar;

                float jam = mc.JammerStrength();
                projJamAcc[gid] = projJamAcc.TryGetValue(gid, out var jAcc) ? jAcc + jam : jam;
            }

            foreach (var kv in projTechAcc)
            {
                var group = GetGroupById(kv.Key);
                if (group == null) continue;
                group.BuildingTechBonus = kv.Value;
                if (projRadarAcc.TryGetValue(kv.Key, out var radarCap))
                    group.RadarCap = radarCap;
                if (projJamAcc.TryGetValue(kv.Key, out var jamAcc))
                    group.BuildingJamBonus = jamAcc;
            }
        }

        /// <summary>
        /// **[V7] 试验用**：往站内地图放一座传感器阵列建筑（Def 缺失时静默跳过）。
        /// 验收三件：① 站 group 的 `DetectTech` 叠加出非零贡献；② 打掉它 ⇒ 贡献掉；③ 存档往返读数不变。
        /// </summary>
        private static void SpawnSensorArrayForTest(Map? map)   // 契约改真（2026-10-15 手清）：实现本就容忍 null（`map == null` 早退）
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail("PF_Building_SensorArray");
            if (def == null || map == null) return;
            IntVec3 cell = CellFinder.RandomClosewalkCellNear(map.Center, map, 8);
            if (!cell.IsValid || !cell.InBounds(map)) cell = map.Center;
            var t = GenSpawn.Spawn(ThingMaker.MakeThing(def), cell, map);
            Log.Message($"[V7] 站内传感器阵列建筑已放置：{def.defName} @ {cell}");
        }

        /// <summary>[E3] 试验用：往站内地图放一座干扰机建筑（Def 缺失时静默跳过；群级开关默认关）。</summary>
        private static void SpawnJammerForTest(Map? map)   // 契约改真（2026-10-15 手清）：实现本就容忍 null（`map == null` 早退）
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail("PF_Building_Jammer");
            if (def == null || map == null) return;
            IntVec3 cell = CellFinder.RandomClosewalkCellNear(map.Center, map, 16);
            if (!cell.IsValid || !cell.InBounds(map) || !cell.Standable(map))
                cell = CellFinder.RandomClosewalkCellNear(map.Center, map, 22);
            if (!cell.IsValid || !cell.InBounds(map)) cell = map.Center;
            GenSpawn.Spawn(ThingMaker.MakeThing(def), cell, map);
            Log.Message($"[E3] 站内干扰机建筑已放置：{def.defName} @ {cell}");
        }

        /// <summary>[V7]/[E2] 试验用：往站内地图放一座主动雷达建筑（Def 缺失时静默跳过）。</summary>
        private static void SpawnActiveRadarForTest(Map? map)   // 契约改真（2026-10-15 手清）：实现本就容忍 null（`map == null` 早退）
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail("PF_Building_ActiveRadar");
            if (def == null || map == null) return;
            IntVec3 cell = CellFinder.RandomClosewalkCellNear(map.Center, map, 12);
            if (!cell.IsValid || !cell.InBounds(map) || !cell.Standable(map))
                cell = CellFinder.RandomClosewalkCellNear(map.Center, map, 18);   // 别和传感器阵列叠在一格
            if (!cell.IsValid || !cell.InBounds(map)) cell = map.Center;
            GenSpawn.Spawn(ThingMaker.MakeThing(def), cell, map);
            Log.Message($"[V7] 站内主动雷达建筑已放置：{def.defName} @ {cell}");
        }
        public IEnumerable<SpaceEntity> GetAllEntities() => entities.Values;
        public IEnumerable<SpaceEntityGroup> GetAllGroups() => groups.Values;

        /// <summary>
        /// 获取指定范围内所有空间群组（遍历所有参考系网格）。
        /// </summary>
        public IEnumerable<SpaceEntityGroup> GetGroupsInRange(DVector3 centerMeters, double radiusMeters, int factionFilter = -1, Func<SpaceEntityGroup, bool>? extraFilter = null)
        {
            foreach (var pg in planetGrids.Values)
            {
                foreach (var entry in pg.GetNearby(centerMeters, radiusMeters))
                {
                    if (entry is SpaceEntityGroup group)
                    {
                        if (factionFilter != -1 && group.FactionId != factionFilter) continue;
                        if (extraFilter != null && !extraFilter(group)) continue;
                        yield return group;
                    }
                }
            }
        }


        // ── 集群同步 ──

        /// <summary>
        /// 更新集群轨道，同步所有成员实体位置，并更新粗网格。
        /// </summary>
        public void UpdateGroupOrbit(int groupId, OrbitState newOrbit)
        {
            if (!groups.TryGetValue(groupId, out var group))
                return;

            if (group.CurrentOrbit.positionSystem == newOrbit.positionSystem &&
                group.CurrentOrbit.velocitySystem == newOrbit.velocitySystem &&
                group.CurrentOrbit.rotation == newOrbit.rotation)
                return;

            group.CurrentOrbit = newOrbit;
            group.OrbitDirty = false;

            // 姿态同步：group 旋转 = 全实体旋转（单 part 化，实体无独立姿态）。
            // 碰撞 AABB（GetAabbSystem）与射弹/光束命中（局部系变换）都消费 entity.Rotation，
            // 必须跟随 group 姿态，否则船转了碰撞盒/命中判定不转。
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e != null && e.Rotation != newOrbit.rotation)
                    e.SetRotationFromGroup(newOrbit.rotation);   // P0-4：组姿态同步不递增几何版本
            }

            // 更新粗网格中的群组位置（统一走 SyncGroupToCoarseGrid，与每 2 tick 同步共用位置追踪，
            // 缓存 last 即粗网格中 group 当前所在格的位置，不会用错误的旧位置移除导致泄漏）
            SyncGroupToCoarseGrid(groupId, newOrbit.positionSystem.v);

            // 注意：entity.Position 是 Entity 在 Group 内的局部偏移量，
            // Group 移动时实体偏移量不变，不要累加 deltaPos。
        }

        /// <summary>
        /// 直接设置实体的位置/速度/旋转。不涉及网格更新（实体不入网格）。
        /// </summary>
        public void MoveEntity(SpaceEntity entity, DVector3 newPositionMeters, DVector3 newVelocityMeters, DQuaternion newRotation)
        {
            if (entity == null) return;
            entity.Position = newPositionMeters;
            entity.Velocity = newVelocityMeters;
            entity.Rotation = newRotation;

            if (entity.GroupId != 0 && groups.TryGetValue(entity.GroupId, out var group))
                group.OrbitDirty = true;
        }


        // ── Tick 更新（物理积分） ──

        public override void GameComponentTick()
        {
            // ★ 2026-10-02：**整 tick 钟**（与"物理步"分开）——来袭场景里"整步周期 700 ms"
            //   必须能分辨"是本组件的 tick 贵"还是"tick 之外"（UI / 渲染 / 其它 comp）。
            long tickClock = PerfProbe.TickClockStart();
            base.GameComponentTick();

            // 体素宿主生命周期（2026-11-28 接线；P1 起总闸废弃 ⇒ 常开）：
            // 按指纹判脏、每 tick 至多烘焙 2 艘。**不进物理步**。
            VoxelHostBinding.Sync();

            // 后台阶梯 warmup（2026-10-21）：完成一次后在主线程打一行，然后清空（DevMode）。
            if (ladderWarmBg != null)
            {
                if (Prefs.DevMode) Log.Message($"[阶梯·预热·后台] {ladderWarmBg}");
                ladderWarmBg = null;
            }

            // ── 地图封存/取档异步处理（每次 tick 推进一批）──
            if (ActiveRestoreOperation != null)
            {
                ProcessRestoreOperation();
            }
            if (ActiveArchiveOperation != null)
            {
                ProcessArchiveOperation();
            }

            var timeScaleManager = timeScaleRef.Get();
            int currentTick = Find.TickManager.TicksGame;
            
            if (currentTick - lastUpdateTick >= UPDATE_INTERVAL_TICKS)
                AdvancePhysics(currentTick);

            // 合并（2026-10-31）：每物理步的消费者/验收块**已整段搬到** `SpaceGameComp.Time.cs`
            // 的 `AdvancePhysics()` 里（远端 2026-10 的重构）。这里不再保留副本 —— 否则每步跑两遍。
            // ⚠ 我们的 `DualBodyLaunchAcceptanceRunner.Tick()` 已同步补进那份块里（见该文件）。
            if (timeScaleManager != null && timeScaleManager.IsCombatMode)
            {
                UpdateCombatInterpolation(currentTick, timeScaleManager);
            }
            
            foreach (var pg in planetGrids.Values)
            {
                pg.ApplyChanges();
                // 粗网格空格回收（TTL 600 tick）：本方法此前**没有任何调用点**（同名 CombatGrid.DrainEmptyCells
                // 才有），于是空格与其 emptyQueue 条目永不回收——历史上被访问过的每个 1000km 格都常驻内存。
                // 2026-09-10 游戏内实证：空闲场景跑一次星座自检（造/销一枚圆轨探针）后，[网格状态] 恒为
                // 「网格数=1 格数=1 实体=0 空队=1」，tick 240/360/480 无回落。
                // 安全性：只回收"当前无实体"的格，查询侧（GetNearby→GetGroupsInRange）语义不变；
                // 被回收格的 LastCellCoord 只可能属于已 Remove 离开网格的实体，不会再走 Update。
                // 成本：每 tick 最多摊销 emptyQueue.Count/20（空队时零迭代）。
                pg.DrainEmptyCells();
            }

            // 空间站地图为 pocket map，Thing 的 CompTick 在隐藏时不可靠：
            // 统一在此驱动储罐差值同步（burn 扣向量后储罐本地逐 tick 追平）。
            foreach (var mc in mapComponents.Values)
            {
                if (mc is SpaceMapComp smc)
                {
                    smc.TickPropellantTankSync();
                    smc.TickSpaceWeapons(currentTick);
                }
            }

            // 游戏内架构验证测试（burn 差值同步/合冲量/推进器状态）——空闲时零开销
            BurnArchitectureTest.Tick();

            // 性能优化验收探针汇总（2026-09-10；开关关闭时仅一次静态 bool 读，内部限频）
            PerfProbe.MaybeLogSummary();

            // 实体注册表一致性（A5b；独立限频 600 tick，不受汇总频率影响）
            ProbeEntityRegistryConsistency();

            // 游戏内一键验收状态机（未运行时立即返回，空闲零开销）
            PerfAcceptanceRunner.Tick();
            PflTestKit.Tick();   // S1 框架：异步段的超时判定（同步用例不受影响）
            AtmosphereAcceptanceRunner.TickAutoRun();   // [A8] 载入自动跑（DevMode + 标记文件；只查一次）
            LandingAcceptanceRunner.Tick();   // S3 判据：撞击事件（异步段；空闲时第一行返回）

            // 调试场景驱动（原 DebugShipSpawner.CompTick：场景自动下令 + 碰撞距离探针）
            DebugShipSpawner.Tick();
            SwarmScaleAcceptanceRunner.Tick();   // 批 0-4：≥32 组可复现性（空闲时第一行返回，零开销）
            PerfProbe.TickClockEnd(tickClock);   // 整 tick 钟（2026-10-02）：与上面的物理步钟配对读数
        }

        private struct GroupPhysicsResult
        {
            public int GroupId;
            public bool NeedsUpdate;
            public DVector3 NewPosition;
            public DVector3 NewVelocity;
            /// <summary>本步是否发生姿态变化（角速度积分产生新 rotation）。</summary>
            public bool HasRotationChange;
            /// <summary>姿态积分后的新 rotation（并行区只算不写，主线程统一施加）。</summary>
            public DQuaternion NewRotation;
            /// <summary>本步角速度是否由无外力矩物理改写（仅 torqueFreePhysics 演示组）。</summary>
            public bool HasAngularVelocityChange;
            public DVector3 NewAngularVelocity;
            public bool HasActiveBurn;
            public bool BurnExhausted;
            /// <summary>§5（2026-10-26 裁定）：本步燃烧因**欠电**被拒（本步不出力、不耗料；主线程统一熄火）。</summary>
            public bool BurnStarvedNoPower;
            /// <summary>RCS 修正燃烧耗尽时不终结 burn（主网仍有料、可能仍在等对准），避免误终止（D15 弱 RCS）。</summary>
            public bool SuppressAutoBurnEnd;
            /// <summary>ECC-2：并行区判定解析悬浮必须退出，只写意图；主线程 apply 阶段再改档/退出/写日志。</summary>
            public bool HoverAnalyticExitIntent;
            public EccReason HoverAnalyticExitReason;
            // ── D15 无 Map 主推/RCS 详细日志快照（并行区只写，主线程打日志）──
            public bool NoMapThrust;
            public bool UseMainSel;
            public bool UseRcsSel;
            public bool AligningMain;      // 主推型且本步未对准（主网等待）
            public bool RcsFallbackSel;    // 主推已对准但主网尽 → RCS 兜底
            public double MainDot;         // mainAxisSystem·burnDir（已归一；全向=1）
            public double AppliedDv;       // 本步实际 ΔV（m/s）
            /// <summary>本次 tick 应消耗的工质总量（kg），主线程按各网络切片流率比例分配扣除。</summary>
            public double PropellantConsumed;
            /// <summary>
            /// **[A3] 本步进气充填量（kg）**：并行区**只算不写**（读 ρ/空速/罐余量），主线程统一入账
            /// （与 `PropellantConsumed` 同纪律：并行区只累积，主线程才改 `propulsion[].mass`）。
            /// 0 = 无进气道/无空气罐/罐满/不在大气（缺席即零）。
            /// </summary>
            public double IntakeFillKg;
            /// <summary>本次 burn 参与推进的方向切片（并行阶段构建的活动网络快照，含锥内推力/流率）。</summary>
            public List<ThrustSlice> ActiveSlices;
            /// <summary>
            /// **R4（2026-09-26）：并行区里不许打日志**（`Verse.Log` 不是线程安全的，它会写自己的静态容器）
            /// ⇒ 罕见事件的读数由并行体**只写这里**、主线程统一打（与 D15 同形态）。
            /// ⚠ **惰性分配**：只在真要打时才 `new List&lt;string&gt;` —— 并行区零分配那条纪律仍然成立。
            /// ⚠ 无陈旧风险：每个 `ComputeGroupPhysics` 都 `new GroupPhysicsResult{…}`（本字段为 null），
            ///   而主循环只读 `< movableGroups.Count` 那些**本步刚赋值**的槽位。
            /// </summary>
            public List<string>? DiagLines;

            /// <summary>把一行诊断挂到本组本步的结果上（由主线程打）。</summary>
            public void AddDiag(string line)
            {
                if (DiagLines == null) DiagLines = new List<string>(2);
                DiagLines.Add(line);
            }

            public bool HasOrbitKeeping;
            public double OrbitKeepingDvCost;
            public DVector3 SyncBodyPos;
            public DVector3 SyncBodyVel;
        }

        /// <summary>
        /// 引力场求解的复用容器：**每个群组一份**——物理推进跑在 Parallel.For 里，
        /// 共享容器即数据竞争（同 PerfProbe 的 SliceBufferShared 所警戒的那类）。
        /// all = 该系统全部天体；kept = 其中的非白名单子集（轨道保持用）。
        /// </summary>
        private sealed class GravityScratch
        {
            /// <summary>**本组自己收集**的引力源表（S-a 收尾 2026-09-27）：
            /// 语义已**收窄** —— 它只在"预取表不可用"时（分子步档 / 未预取）作为收集的落地处；
            /// 命中预取时**根本不用它**（相位里改成把共享只读表当入参传下去，零拷贝）。
            /// ⚠ 旧名 `all`（"全量源表"）会让人以为相位里总有一份自己的副本 —— 那是旧设计的说法。</summary>
            public readonly List<GravitySource> own = new();
            /// <summary>轨迹保持用的白名单子集（**每组独占**：每次用前 `Clear` 再填）。</summary>
            public readonly List<GravitySource> kept = new();
            /// <summary>临时忽略集（机动/圆轨精度模式）：group.ignoredGravityBodyIds + 恒星，只在本次求和使用。</summary>
            public readonly List<int> transientIgnore = new();
            /// <summary>恒星帧、希尔盒外近旁的天体源（0&lt;gap&lt;0.5R）：进盒前提前计入其引力。</summary>
            public readonly List<GravitySource> nearBand = new();
        }

        private GravityScratch[] gravityScratchByIndex = [];

        // 批7 #6（2026-09-30）：原先这里有一个 `gravityScratchMain`（"主线程路径专用容器"）——
        // 它只被**单组**的 `RebuildCombatCache` 用；那个方法已被 `RebuildCombatCachesBatch` 取代
        // （批版给**每个下标一份** scratch：`GetGravityScratch(k)`）⇒ 本字段随之删除（零调用者）。

        // 批7 #6（2026-09-30）：战斗插值的两张临时表（复用，避免每 tick 分配）
        private List<SpaceEntityGroup> combatRebuildScratch = new();
        private List<(SpaceEntityGroup group, double t)> combatInterpTickScratch = new();

        private GravityScratch GetGravityScratch(int index)
        {
            var scratch = gravityScratchByIndex[index];
            if (scratch == null)
            {
                scratch = new GravityScratch();
                gravityScratchByIndex[index] = scratch;
            }
            return scratch;
        }

        private void EnsureGravityScratchCapacity(int count)
        {
            if (gravityScratchByIndex.Length >= count) return;

            // 与 physicsResultsScratch 同规则：翻倍留余量，避免组数增长时每步重分配
            int cap = Math.Max(count, gravityScratchByIndex.Length * 2);
            var grown = new GravityScratch[cap];
            Array.Copy(gravityScratchByIndex, grown, gravityScratchByIndex.Length);
            gravityScratchByIndex = grown;
        }

        /// <summary>
        /// 轨道保持的抵消量（A0-7）：要减掉的加速度 = **场(当前位置) − 计划轨道(当前位置)**，
        /// 即"非白名单天体相对计划轨道中心的那部分贡献"。
        ///   · 抵消它 ⇒ 实际轨迹 = 计划轨道 + 白名单天体的扰动（与"白名单=不抵消"的旧语义一致）；
        ///   · 其模长 = 维持计划所需 dV 速率（旧实现算的正是这个量）。
        /// 根域（计划中心 = 被钉住的根）退化为"非白名单天体的全量项"——与旧数字逐位一致；
        /// 子天体域（如月球）则是**潮汐项**（旧实现此处为零，属本次修正）。
        /// 注意：`EnterOrbitKeeping(null)` 会落成**空集**（= 抵消全部扰动、保住计划），
        /// 与旧实现"空集 ⇒ 零引力积分"不同；现有调用点均传 `{自身中心天体}`，不受影响。
        /// </summary>
        /// <summary>
        /// **S-a 收尾（2026-09-27）：把"本组本步该读哪张引力源表"解析成一次引用选择** ——
        /// 命中预取表 ⇒ 直接返回**共享表**（只读，零拷贝）；否则收集到**本组自己的** `scratch.own` 并返回它。
        /// ⇒ 相位里每群每步只剩"一次字典查 + 一次引用选择"（原来还要把整张表拷一遍 ⇒ 那是随 N 线性的一项）。
        /// ⚠ 共享表只能读（写者只有 `CollectSystemSources`，而它只会被写进本组自己的 list）。
        /// ⚠ 子步档 tick 逐子步变 ⇒ 每次都不命中 ⇒ 自动走"收集"（正确，退回计数也能看见）。
        /// </summary>
        private List<GravitySource> ResolveSystemSources(CelestialBodyManager mgr, SpaceEntityGroup group,
            double tick, GravityScratch scratch)
        {
            // 计时**放在这里**：这是"每群每步"唯一还剩的取表成本（命中 ⇒ 一次字典查 + 引用选择）。
            long scClock = PerfProbe.SystemCollectStart();
            var shared = mgr.TryGetPrefetchedSources(group.CelestialBodyId, tick);
            if (shared != null) { PerfProbe.SystemCollectEnd(scClock); return shared; }
            mgr.CollectSystemSources(group.CelestialBodyId, tick, scratch.own);   // 退回：收集到本组自己的表
            PerfProbe.SystemCollectEnd(scClock);
            return scratch.own;
        }

        private void ComputeOrbitKeepingCorrection(SpaceEntityGroup group, CelestialBodyManager mgr,
            GravityScratch scratch, List<GravitySource> sources, DVector3 position, DVector3 velocity,
            out DVector3 corrAcc, out DVector3 corrJerk)
        {
            corrAcc = DVector3.zero;
            corrJerk = DVector3.zero;

            int centerBodyId = group.CelestialBodyId;
            var whitelist = group.orbitKeepingWhitelist;

            // ① 非白名单天体（除计划中心本身）在当前位的全量项
            scratch.kept.Clear();
            for (int i = 0; i < sources.Count; i++)
            {
                var s = sources[i];
                if (s.bodyId == centerBodyId) continue;
                if (whitelist != null && whitelist.Contains(s.bodyId)) continue;
                scratch.kept.Add(s);
            }

            if (scratch.kept.Count > 0)
            {
                // [A6]：掩码同进求和循环（被忽略的天体不在场里 ⇒ 它的扰动也不该被"抵消"）。
                NBodyIntegrator.FieldAccelJerk(position, velocity,
                    scratch.kept, group.ignoredGravityBodyIds, out corrAcc, out corrJerk);
            }

            // ② 计划中心的受迫（自由落体）加速度里、由非白名单父天体贡献的那部分：
            //    逐级取「父对子的拉力，评估在子处」——链到系统外的父天体即止（根域为空）。
            //
            // ⚠⚠ 批5.C 更正（2026-09-29，**真 bug**，用户报障"绕月交会不正常"+ 巡检读数定性）：
            //   这里算出的 `a` 是**中心天体自身的自由落体加速度**（如月球绕地）。
            //   动力学要的是**"中心天体参考系"里的加速度**：`a_ship − a_center` ⇒
            //   **必须把 `a` 从飞船的加速度里减掉**（`freeFallAcc += a`），而 **①（飞船处的真实引力）必须保留**
            //   —— 它减掉后剩下的正是**潮汐项**（那才是中心天体系里的正确动力学）。
            //   旧写法把 ① 也减了（`corrAcc = ① − ②` = **潮汐**），于是：
            //   **潮汐被抵消、均匀项（月球处的地球引力 0.031 m/s² = 月球本地引力的 6.8%）留在动力学里**
            //   ⇒ 月心系里凭空多一项指向地球的加速度 ⇒ 远地侧抬远点、近地侧压低近点
            //   （巡检实测：ApR 3656→5651km、PeR 3303→**335km**、随后坠月 2096 m/s）。
            //   地球场景看不见它，因为"均匀项"与"潮汐"在那个尺度上差着几个数量级。
            //   `tidalAcc/tidalJerk` 仍按**旧口径**（① − ②）输出 ⇒ **燃料结算语义不变**（用户裁定"耗料是设计意图"）。
            int childId = centerBodyId;
            for (int guard = 0; guard < 8; guard++)
            {
                var childBody = mgr.GetBodyById(childId);
                if (childBody == null) break;
                int parentId = childBody.ParentBodyId;
                if (parentId < 0) break;

                if (!NBodyIntegrator.TryFindSource(sources, parentId, out var parentSrc)) break;

                // [A6]：被掩码的天体不进引力场 ⇒ 它在②里的"自由落体项"也不该被减（同一条语义）。
                //   注意是"跳过这一项、继续走链"（祖辈项仍在场里，仍要减）。
                if ((whitelist == null || !whitelist.Contains(parentId)) && !group.IsGravityIgnored(parentId))
                {
                    if (NBodyIntegrator.TryFindSource(sources, childId, out var childSrc))
                    {
                        NBodyIntegrator.ComputeBodyAccelJerk(
                            childSrc.position, childSrc.velocity,
                            parentSrc.position, parentSrc.velocity, parentSrc.mu,
                            out var a, out var j);
                        corrAcc -= a;
                        corrJerk -= j;
                    }
                }

                childId = parentId;
            }
        }

        /// <summary>
        /// 群组所受的引力加速度/急动度（系统系内，含轨道保持抵消）。
        /// **物理推进与战斗渲染插值共用本方法**——同一份算式，避免两处各写一遍导致参考系/口径漂移。
        /// keepAcc/keepJerk = 本步被轨道保持抵消掉的那部分（其模长即 dV 速率）。
        /// </summary>
        /// <summary>恒星帧、希尔盒外近旁带：把 0&lt;gap&lt;0.5R 的天体源收进 scratch.nearBand（每群每步，O(天体数)）。</summary>
        private static void CollectNearBandSources(SpaceEntityGroup group, CelestialBodyManager mgr,
            double tick, DVector3 position, GravityScratch scratch)
        {
            scratch.nearBand.Clear();
            var center = mgr.GetBodyById(group.CelestialBodyId);
            if (center == null || center.bodyType != CelestialBodyType.Star) return;
            int frameRoot = mgr.GetReferenceFrameId(group.CelestialBodyId);
            if (frameRoot != group.CelestialBodyId) return;

            var members = mgr.GetSystemMembers(frameRoot);
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m.bodyId == frameRoot || m.bodyType == CelestialBodyType.Star) continue;
                if (m.gravitationalParameter <= 0.0) continue;
                double soi = OrbitAdapter.SoiRadiusApprox(m, mgr);
                if (!(soi > 0.0)) continue;
                if (!mgr.TryGetSoiOffset(frameRoot, m.bodyId, tick, out var off)) continue;

                DVector3 rel = -off.Position;   // 天体相对帧根（恒星）
                DVector3 d = position - rel;
                double maxAxis = Math.Max(Math.Abs(d.x), Math.Max(Math.Abs(d.y), Math.Abs(d.z)));
                double gap = maxAxis - soi;
                if (gap <= 0.0 || gap >= soi * 0.5) continue; // 盒内或太远
                scratch.nearBand.Add(new GravitySource(rel, -off.Velocity, m.gravitationalParameter, m.bodyId));
            }
        }

        private void ComputeGroupFieldAccelJerk(SpaceEntityGroup group, CelestialBodyManager mgr, double tick,
            GravityScratch scratch, List<GravitySource> sources, out DVector3 acc, out DVector3 jerk,
            out DVector3 keepAcc, out DVector3 keepJerk, bool timeSegment = false,
            DVector3? statePosition = null, DVector3? stateVelocity = null)
        {
            DVector3 position = statePosition ?? group.CurrentOrbit.positionSystem.v;
            DVector3 velocity = stateVelocity ?? group.CurrentOrbit.velocitySystem.v;
            acc = DVector3.zero;
            jerk = DVector3.zero;
            keepAcc = DVector3.zero;
            keepJerk = DVector3.zero;

            // 第 25 条墙钟：只有**物理步**里的调用点传 timeSegment=true。战斗插值重建
            // （RebuildCombatCache）走同一方法但不在物理步节奏上，计入会污染"µs/步"口径。
            // ★ 2026-09-20：引力场段计时改为**常驻**（原随优化探针开关）—— 理由同"步钟"：
            //   优化探针会连带打开影子校验（观测者效应 ✗），而"引导之外那 6.6 ms 尖峰是不是引力场"
            //   只能靠这条读数回答。成本 = 每组每子步两次 Stopwatch 读（纳秒级；组数是个位数）。
            bool timing = timeSegment;
            long clock = timing ? PerfProbe.GravityClockStart() : 0L;

            // S-a 子段计时（**只量不改**）：回答"建引力源列表"那一段值不值得加 (system,tick) 缓存。
            // 见 `PerfProbe` 里 S-a 的说明：引力场段占整步可达 28.5%，但其中大头是**对 B 个天体求和**
            // 本身，S-a 只管建列表那一小段 ⇒ 收益必须实测。同一只 Stopwatch 口径 ⇒ 可直接比。
            // S-a 收尾：**表已由调用方解析好**（共享只读表 或 本组自己的 list）⇒ 这里零拷贝。
            // ⚠ 计时**不在这里**：解析（唯一还剩的每群每步成本）在 `ResolveSystemSources` 里计时，
            //   否则这一格会变成"包着一句空话"的假读数（改 S-a 时实测踩过这个形态）。
            if (sources.Count == 0)
            {
                if (timing) PerfProbe.GravityClockEnd(clock);
                return;
            }

            // [A6]：**组引力掩码**在这一处（唯一的场求和）进去——默认 null ⇒ 与旧路径逐位同路；
            //   大气档的非空掩码在求和循环内跳过被忽略天体（"只算中心天体"）。
            // 机动/圆轨/保持：临时把恒星加进忽略集（不写回 group.ignoredGravityBodyIds）。
            List<int>? ignored = group.ignoredGravityBodyIds;
            if (NeedsPrecisionStarCancel(group))
            {
                int starId = FrameStarId(group, mgr);
                if (starId >= 0 && !group.IsGravityIgnored(starId))
                {
                    var list = scratch.transientIgnore;
                    list.Clear();
                    if (ignored != null) list.AddRange(ignored);
                    list.Add(starId);
                    ignored = list;
                }
            }
            NBodyIntegrator.FieldAccelJerk(position, velocity,
                sources, ignored, out acc, out jerk);

            if (timing) PerfProbe.GravityClockEnd(clock);

            if (PerfProbe.Enabled) ProbeGravityField(group, mgr, scratch, sources, acc, tick, position, velocity);

            // 恒星帧、希尔盒外近旁（0<gap<0.5R）：提前计入即将进入的天体引力。
            // 盒内恒星项=0（非惯性抵消）；这里只补“盒外接近盒面”的那一段，避免进盒瞬间引力跳变。
            CollectNearBandSources(group, mgr, tick, position, scratch);
            if (scratch.nearBand.Count > 0)
            {
                NBodyIntegrator.FieldAccelJerk(position, velocity, scratch.nearBand, ignored,
                    out var nearAcc, out var nearJerk);
                acc += nearAcc; jerk += nearJerk;
            }

            if (!group.HasOrbitKeeping) return;

            // ⚠⚠ 批5.C 回撤记录（2026-09-29 深夜，**我自己的错，已还原**）：
            //   我曾把这里改成"动力学减自由落体项（②）、燃料仍按 ① − ② 结算"，理由是"该减的是自由落体"。
            //   **实测+推演证明那是我推错了**：物理在**世界系**积分，而**中心天体的星历本身就是自由落体轨迹**
            //   ⇒ `acc − (① − ②)` = `月引力@船 + 地球@月`，再减去月球实际加速度（地球@月）⇒ **正好是"月心系两体"** ✓
            //   ⇒ **原写法本来就是对的**（它做的正是"维持圆轨"）；我的改法把自由落体项**减了两次** ✗
            //   （绕月实测：轨迹照旧一路坠月 ⇒ 与"减两次"的推断一致）。
            //   ⇒ **还原原样**。绕月那次坠月的**真正原因仍未定**（下面那支探针继续取证）。
            ComputeOrbitKeepingCorrection(group, mgr, scratch, sources, position, velocity, out keepAcc, out keepJerk);
            acc -= keepAcc;
            jerk -= keepJerk;
        }

        /// <summary>机动/圆轨/保持期间才为精度临时抵消恒星（自由飞行仍吃恒星潮汐）。</summary>
        private static bool NeedsPrecisionStarCancel(SpaceEntityGroup group)
            => group.HasActiveBurn || group.plannedManeuvers.Count > 0 || group.IsCircularOrbit
               || group.HasPendingCircularize || group.HasOrbitKeeping;

        /// <summary>行星帧的父恒星 id；恒星帧/无父返回 -1。</summary>
        private static int FrameStarId(SpaceEntityGroup group, CelestialBodyManager mgr)
        {
            int central = group.CelestialBodyId;
            if (central < 0) return -1;
            var centerBody = mgr.GetBodyById(central);
            if (centerBody == null || centerBody.bodyType == CelestialBodyType.Star) return -1;
            int frameRoot = mgr.GetReferenceFrameId(central);
            if (frameRoot < 0) return -1;
            // 帧根可能就是这个行星自身（月球组帧根=地球），此时父恒星要取 centerBody 的父体。
            var frameBody = frameRoot == central ? centerBody : mgr.GetBodyById(frameRoot);
            if (frameBody == null) return -1;
            if (frameBody.bodyType == CelestialBodyType.Star) return frameRoot;
            int parent = frameBody.ParentBodyId;
            if (parent < 0) return -1;
            var star = mgr.GetBodyById(parent);
            return star != null && star.bodyType == CelestialBodyType.Star ? star.bodyId : -1;
        }

        /// <summary>
        /// 引力场探针（A0，§8.4 第 1/2 项；限频，只在 PerfProbe.Enabled 时跑）：
        ///  · **根域影子**：场(全部后代) vs 场(根 + 直接子天体)。当前数据无孙天体，两者必须逐位一致
        ///    → mismatch 恒为 0 是"层级枚举与位置累加没错"的守卫；将来加了孙天体则应显式分化（勿盲改）。
        ///  · **子天体域差分**：报告「差分(潮汐)模长 / 局部引力模长」。这是月球系修正是否生效的直接读数——
        ///    ≈0 = 还是旧行为（只算中心天体）、0.1%–2% = 正确潮汐、≈7% = 走了"全量求和"的错路。
        /// </summary>
        private void ProbeGravityField(SpaceEntityGroup group, CelestialBodyManager mgr, GravityScratch scratch,
            List<GravitySource> sources, DVector3 acc, double tick, DVector3 position, DVector3 velocity)
        {
            bool isSubBodyDomain = mgr.GetReferenceFrameId(group.CelestialBodyId) != group.CelestialBodyId;

            // 根域：热路径（地球系群组多）→ 限频；子天体域：群组稀少（月球系）→ 逐次采样，
            // 保证验收阶段一定拿得到证据，且 min/max 区间更密。
            if (!isSubBodyDomain && !PerfProbe.ShouldProbeGravity(group.GroupId, tick)) return;

            if (!isSubBodyDomain)
            {
                // 根域：与「根 + 直接子天体 + 父恒星」子集比较。
                // 行星帧源表含父恒星（2026-11-04 起），子集漏它会把父恒星全量误报成“枚举错”。
                int parentStarId = -1;
                var centerDef = mgr.GetBodyById(group.CelestialBodyId);
                if (centerDef != null && centerDef.ParentBodyId >= 0)
                {
                    var parentDef = mgr.GetBodyById(centerDef.ParentBodyId);
                    if (parentDef != null && parentDef.bodyType == CelestialBodyType.Star)
                        parentStarId = parentDef.bodyId;
                }

                scratch.kept.Clear();
                for (int i = 0; i < sources.Count; i++)
                {
                    var s = sources[i];
                    bool directChild = s.bodyId == group.CelestialBodyId
                        || mgr.GetBodyById(s.bodyId)?.ParentBodyId == group.CelestialBodyId
                        || s.bodyId == parentStarId;
                    if (directChild) scratch.kept.Add(s);
                }

                NBodyIntegrator.FieldAccelJerk(position, velocity,
                    scratch.kept, out var subsetAcc, out _);

                double diff = (acc - subsetAcc).magnitude;
                PerfProbe.GravityRootDomain(diff < 1e-9,
                    $"G{group.GroupId} 全域与根+直接子天体不一致 Δ={diff:E3} m/s²（天体枚举/位置累加错？）");
                return;
            }

            // 子天体域：差分 = 场 − 计划（唯一口径见 CelestialBodyManager.ComputeFieldMinusPlan）。
            // 注意不能写成"场 − 中心天体单独在场"——那是外面天体的**全量**项（实测 6.86%），
            // 不是潮汐（0.3%–0.6%）。2026-09-14 首轮验收正是这样误报的。
            mgr.ComputeFieldMinusPlan(position, velocity,
                group.CelestialBodyId, sources, out var diffAcc, out _);

            scratch.kept.Clear();
            for (int i = 0; i < sources.Count; i++)
            {
                if (sources[i].bodyId == group.CelestialBodyId) scratch.kept.Add(sources[i]);
            }
            NBodyIntegrator.FieldAccelJerk(position, velocity,
                scratch.kept, out var localAcc, out _);

            PerfProbe.GravitySubBodyDomain(diffAcc.magnitude, localAcc.magnitude);
        }

        /// <summary>
        /// **[交会·轨迹] 读数**（2026-10-01）：把"距目标 / 相对速度"在**点火前**与**烧完**各打一行 ——
        /// 用来**分解**"公里级误差出在起飞/转移侧还是刹车侧"。
        ///
        /// ## 为什么要它
        /// 地球那条（5500→6300 km）的距离在 **3–16 km 反复弹**（88 次拦截、烧干），而**逐个嫌疑人都被读数排除**：
        /// 执行器忠实（按节点配对 99%）、窗口闸 0 次、两个解算器都 1e-8 m、"计划坏"是仪器假红（§10.27）。
        /// 剩下的问题是"**误差在哪一段长出来的**"，而现有日志只有"每个计划之间的距离"，
        /// 分不开"转移没到位"与"刹车没落位"⇒ 这两行就是那把刀（点火前一行、烧完一行，同一口径）。
        ///
        /// ⚠ **纯读数**：不改任何计划/政策；仅 DevMode 下、且只在有交会目标的组上打。
        /// </summary>
        private void LogRendezvousTrack(SpaceEntityGroup group, string phase, double appliedDv = double.NaN)
        {
            if (!Prefs.DevMode || !PerfProbe.TickLog) return;
            if (group.rendezvousTargetId < 0) return;
            if (!groups.TryGetValue(group.rendezvousTargetId, out var tgt) || tgt == null || !tgt.IsActive) return;
            double dist = (tgt.positionBody - group.positionBody).magnitude;
            double rel = (tgt.velocityBody - group.velocityBody).magnitude;
            PhysicsLogMessage($"[交会·轨迹] G{group.GroupId} {phase}：距目标 {dist:F0} m｜相对速度 {rel:F2} m/s｜已交付 {appliedDv:F1} m/s");
        }

        /// <summary>
        /// **燃烧诊断块（R3+R4 修复，2026-09-26）**：原先是 `ComputeGroupPhysics` 里的一段 —— 也就是
        /// **跑在并行区的工作线程上**，于是有两个病（都在 2026-09-26 规模验收B 里当场看到）：
        ///   **R3** `BurnDiagNextTick` 是**静态读-改-写**当全局节流 ⇒ 谁先写谁就把它推到 +10 s ⇒
        ///        **后读的组被静默跳过**。实测（64 组全烧，每个 10 s 窗口应当诊断 64 个组）：
        ///        **每窗口只有 1 个组**被诊断（赢的是迭代序第一个），其余 63 个一声不响 ⇒
        ///        这套"用来发现燃烧异常"的仪器**自己丢掉了 98.4% 的样本**，而且丢哪些随调度变。
        ///   **R4** 块里 8 处 `Log.Message` 在工作线程上跑（`Verse.Log` 不是线程安全的）。
        /// 搬法：**整块搬到主线程结果应用循环的顶部**（`UpdateAllMovements` 的 `for (ri…)`，
        /// 与既有的 D15「并行区只写 result、主线程打日志」是同一个既定形态）。
        /// **采样点不变（可证）**：并行体不写 `CurrentOrbit`/`positionBody`/`velocityBody`
        /// （它们只在**下一物理步首**的 `ApplyPendingImpulses` 里更新）⇒ 主循环顶部读到的值与
        /// 并行体当时读到的**逐位相同**。
        /// ⚠ 调用位置的约束：必须在主循环**自己的写入之前**（`burnThrustDt`/工质消耗那一批），
        ///   否则读到的 `remainingBurnDV` 已不是并行体看到的那一份。
        /// </summary>
        private void RunBurnDiagnostics(SpaceEntityGroup group, CelestialBodyManager celestialMgr, double physicsTick)
        {
            // R3 的**直接判据面**：本组被诊断过几次。改前 = 64 个组里 1 个是 1、其余 63 个是 0；
            // 改后 = 每个燃烧组每轮都该被诊断（进指纹，且单独当判据用）。
            group.burnDiagRuns++;

            // ★★ 全候选一次测完（环境已证纯二体 ⇒ 可用"引力只推进"把**真正施加的冲量**从状态里扣出来）：
            //   扣出来的 Δv 一步就判掉四件事：**框架**（方向对不对）、**幅值**、**方向**、**时机**。
            bool haveOv = OrbitAdapter.TryToOrbitView(group, celestialMgr, physicsTick, out OrbitView ovNow);
            double elapsedBurn = group.burnActualStartTick >= 0.0 ? physicsTick - group.burnActualStartTick : 0.0;

            string predTxt = "预测=?";
            string dirTxt = "模型方向=?";
            if (group.burnArcSeconds > 0.0 && haveOv)
            {
                // ⚠ **基准轨道必须是点火前的**：`BurnArc` 自己会把基准推进到点火时刻，
                //   所以喂"当前（已烧过的）轨道"= 让模型**重烧一遍已经烧掉的那部分** ⇒
                //   预测随已烧累计 Δv 漂移（2026-09-19 台架：t=100s 差 694 m/s ≈ 已烧 Δv 本身；
                //   游戏日志同款：实测 5347.3 vs 预测 4652.9）。**这是月牙差 20 倍的真因，不是执行器。**
                OrbitView arcBase = group.burnHasPreBurnOrbit ? group.burnPreBurnOrbit : ovNow;
                // ⚠ **同口径**：诊断在本步累加**之前**采样 ⇒ 模型也只积到"上一步末"（elapsed − 一步），
                //   否则两边的 Δv 恒差一步（实测 14.5 m/s ✓ 量等于 2 s × 7.4671）。这条口径修好之前，
                //   "预测 vs 实测"这个仪器会系统性骗人 —— 我为此白跑了两轮 ✗。
                if (BurnArc.TryPredictPartial(arcBase, group.burnArcNodeUt, group.burnArcDvAdapter, group.burnArcSeconds,
                        elapsedBurn - UPDATE_INTERVAL_TICKS,
                        group.burnPhaseShift + BurnArc.ExecutionDelaySeconds,
                        out BurnArc.Result pre, out string preWhy))
                {
                    predTxt = $"预测 |r|={pre.achieved.radius:F0}m |v|={pre.achieved.RightHandedOrbitalVelocityAtUT(pre.achieved.epoch).magnitude:F3}m/s";
                    if (pre.finalDir.sqrMagnitude > 0.0)
                        dirTxt = $"模型方向 vs 执行方向={Math.Acos(Math.Max(-1.0, Math.Min(1.0, DVector3.Dot(pre.finalDir,
                                group.burnDirectionSystem)))) * Mathf.Rad2Deg:F2}°";
                }
                else predTxt = "预测不可用(" + preWhy + ")";
                // ⚠ **本轮起这是"冻结模型"的预测**（活差额律下它与执行器不再是同一件事）⇒ 读数里明说，
                //   否则下一次读日志的人会拿它当"执行器的预期"用（正是本轮之前那套仪器的口径）。
                if (group.burnHasTargetV && !group.abFreezeDirection) predTxt = "（冻结模型）" + predTxt;
            }

            // ② 真正施加的冲量 = 实测状态 − "只用引力推进"的预测（dt = 距上次诊断）
            string impulseTxt = "实交冲量=?";
            if (haveOv && group.burnDiagTick > 0.0)
            {
                double dt = physicsTick - group.burnDiagTick;
                if (dt > 0.0)
                {
                    // "只用引力推进"的预测：走**已验证精确**的那条路（适配层 Shepperd）。
                    // 两个状态都换到适配层系里做差 ⇒ 框架一致（游戏系与适配层只差一个旋转）。
                    // ⚠ 全在**适配层系**里算：存的是适配层状态、推的是适配层系、现在也换成适配层系
                    //   （上一版把游戏系向量直接喂给 Shepperd ⇒ 少换一次系 ⇒ 两个读数全废 ✗ 第 9 次仪器事故）
                    (DVector3 rP, DVector3 vP) = MechJebLib.TwoBody.Shepperd.Solve(
                        ovNow.mu, dt, group.burnDiagR, group.burnDiagV);
                    (DVector3 rN, DVector3 vN) = ovNow.RightHandedStateVectorsAtUT(physicsTick);
                    DVector3 dvApplied = vN - vP;
                    _ = rP; _ = rN;
                    double dvCmd = Math.Max(0.0, group.burnDiagRemaining - group.remainingBurnDV);
                    // ⚠ 历史（批4 P4 之前）：这里**必须**把指令换到适配层系再比 —— 两系当时差一次 90° 旋转，
                    //   不换系就恒读 ~88° ✗（同一行里"模型方向 vs 执行方向"换过系 ⇒ 读 2° ✓，那是铁证）。
                    //   **P4 起两系同轴 ⇒ 转换恒等且已收进 `OrbitView` 私有**（批6 S2）⇒ 下面直接传值；
                    //   将来两系若再分离，跨系只改 `OrbitView` 的进/出两个口，别在这里加变换。
                    DVector3 cmdInAdapter = group.burnDirectionSystem;
                    double ang = DVector3.Dot(dvApplied.normalized, cmdInAdapter.normalized);
                    // ★ **冲量的 R/T/N 分解**（2026-09-19 通道扫描的结论）：径向一阶不改 ε/|h|
                    //   （R±10 m/s 都测不出 ✓），**切向灵敏**（T+5 → Δε −0.73%、Δa +14.8 km）。
                    //   游戏残差 = T ≈ +2.8 m/s（≡ 方向朝顺行侧转 ~0.7°）⇒ 必须**逐窗**看 T 的实测 vs 指令，
                    //   才能定位它是"每窗都少一点"还是"某几窗少"。
                    (DVector3 rImp, DVector3 vImp) = ovNow.GameFrameStateAtUT(physicsTick);   // 出边口（批6 S2）
                    DVector3 rhatI = rImp.normalized;
                    DVector3 hhatI = DVector3.Cross(rImp, vImp).normalized;
                    DVector3 thatI = DVector3.Cross(hhatI, rhatI);
                    // ⚠ 历史（批4 P4 之前）：`dvApplied` 在适配层系、`StateAtUT` 给游戏系 ⇒ 必须换一次系再点乘，
                    //   混系的后果 = 恒读 ~87°（"实测 R/T/N 几乎全在法向上"那个假象 —— 我据此一度以为冲量打到面外，
                    //   而 i/LAN 恰恰是精确 0 ⇒ 自相矛盾。第 10 次仪器事故：同一行里两个向量必须来自同一个系）。
                    //   **P4 起两系同轴 ⇒ 无系可混**；出边状态走 `ov.GameFrameStateAtUT`（批6 S2），Δv 直传。
                    double impR = DVector3.Dot(dvApplied, rhatI);
                    double impT = DVector3.Dot(dvApplied, thatI);
                    double impN = DVector3.Dot(dvApplied, hhatI);
                    DVector3 cmdDirSystem = group.burnDirectionSystem * dvCmd;
                    double cmdR = DVector3.Dot(cmdDirSystem, rhatI);
                    double cmdT = DVector3.Dot(cmdDirSystem, thatI);
                    double cmdN = DVector3.Dot(cmdDirSystem, hhatI);
                    // 2026-10-28：`dvCmd` 在"每步重开燃烧"的发射链上恒为 0（`StartBurn` 每步把
                    // `burnDiagRemaining`/`remainingBurnDV` 一起重置）⇒ 旧行永远打"指令 0.000 / 比值 NaN"。
                    // 这里退回**上一步实际命令**并去掉 NaN：有累计命令就用它，没有就打"—"。
                    double cmdShown = dvCmd > 1e-9 ? dvCmd : group.burnLastAppliedDv;
                    string ratioTxt = cmdShown > 1e-9
                        ? (dvApplied.magnitude / cmdShown).ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                        : "—";
                    impulseTxt = $"实交 |Δv|={dvApplied.magnitude:F3}（指令 {cmdShown:F3}，比值 {ratioTxt}）｜施加方向 vs 指令={Math.Acos(Math.Max(-1.0, Math.Min(1.0, ang))) * Mathf.Rad2Deg:F1}°｜R/T/N 实测 {impR:F2}/{impT:F2}/{impN:F2} vs 指令 {cmdR:F2}/{cmdT:F2}/{cmdN:F2}（ΔT={impT - cmdT:F3}）";
                }
            }

            // ★ 最后一块拼图：**副本 vs 正本**。探针读 `velocityBody`（每步从 CurrentOrbit 同步的副本），
            //   而 `e` 来自适配层（读 CurrentOrbit 正本）⇒ 若两者不等，"幅值/方向"测的就是副本 ✗
            //   （与今天开头"改了 velocityBody 却没人读"是同一个坑的两面）。
            double vBody = group.velocityBody.magnitude;
            double vCanon = haveOv ? ovNow.RightHandedOrbitalVelocityAtUT(physicsTick).magnitude : double.NaN;
            double rGroup = group.positionBody.magnitude;
            double rCanon = haveOv ? ovNow.RightHandedBCIPositionAtUT(physicsTick).magnitude : double.NaN;

            // ★ 加上"当前质量"：修复（燃耗逐步入账）后它该随工质**下降**；
            //   若它整段燃烧期不动 ⇒ 燃耗没进到质量里 ⇒ `a` 偏大 ⇒ 白送 Δv（2026-09-19 的结论）。
            double dbgMNow = GetGroupMass(group, GetGroupPropulsionSource(group));
            // ★ 本轮起**哪条律在跑**必须自证（否则读日志的人分不清"活差额生效了"与"退路律在跑"）——
            //   这正是游戏内验收要看的第一件事。
            string lawTxt = group.abFreezeDirection ? "冻结(对照)"
                : (group.burnHasTargetV ? "活差额(MJ靶=UT速度)" : "RTN退路");
            // ⚠ 修（2026-09-26）：`已烧` 原来恒打 0 —— `burnActualStartTick` 只在**机动执行器**点火时记，
            //   而"直接 `StartBurn`"（调试场景/台架）没有那一步 ⇒ 两者都读成 0s，与"刚点火"无法区分。
            //   ⇒ 没记点火 tick 时打 `?`，**不许用 0 冒充已知**。
            string elapsedTxt = group.burnActualStartTick >= 0.0
                ? $"{elapsedBurn:F0}" + "s"
                : "?（未记点火 tick：直接 StartBurn）";
            PhysicsLogMessage($"[燃烧·诊断] G{group.GroupId} 已烧={elapsedTxt} tick={physicsTick:F0} 剩余={group.remainingBurnDV:F1}｜律={lawTxt}｜质量={dbgMNow:F1}kg（点火时 {group.burnStartMass:F1}）｜{predTxt}");
            PhysicsLogMessage($"[燃烧·诊断] G{group.GroupId} 副本 vs 正本：|v| {vBody:F6} vs {vCanon:F6}（差 {System.Math.Abs(vBody - vCanon):E3}）｜|r| {rGroup:F3} vs {rCanon:F3}（差 {System.Math.Abs(rGroup - rCanon):E3}）");
            // ★★ **绝对探针**（2026-09-19）：执行器施加的**世界系**方向 vs **计划的世界系向量**。
            //   两者都是惯性系 ⇒ **不受"执行器 vs 自己的输入"那种共模抵消** ⇒ 这才是唯一能看见
            //   "定常面内偏置（≈0.23~0.5°）"的读数（终端真值已从状态侧证实它存在）。
            string absTxt = "绝对=?";
            if (group.burnArcDvAdapter.sqrMagnitude > 0.0)
            {
                // ⚠ `pm` 不在此作用域 ⇒ 用群里存的 **计划 Δv**（两系同轴 ⇒ 直传，批6 S2）
                DVector3 planSystem = group.burnArcDvAdapter;
                double absAng = Math.Acos(Math.Max(-1.0, Math.Min(1.0,
                    DVector3.Dot(group.burnDirectionSystem.normalized, planSystem.normalized)))) * Mathf.Rad2Deg;
                absTxt = $"★绝对：执行方向 vs 计划world向量={absAng:F3}°";
            }
            // ⚠ **修（2026-09-26）**：这一行原先是 **7 个实参对 5 个占位符** ⇒ `{4:F1}` 拿到的是
            //   **`group.GroupId`**（第 5 个实参），"主推轴 vs 指令"那一位**一直在印编号**
            //   （G256 打成 "256.0°"、G384 打成 "384.0°" —— 正因为它等于 id 才被看出来）。
            //   多出来的实参被 `string.Format` 静默忽略 ⇒ 编译器一声不响。**读数说谎**的典型。
            PhysicsLogMessage($"[燃烧·诊断] G{group.GroupId} {impulseTxt}｜{dirTxt}｜{absTxt}｜主推轴 vs 指令={MainAxisBurnAngleDeg(group, group.burnDirectionSystem):F1}°");

            if (haveOv) (group.burnDiagR, group.burnDiagV) = ovNow.RightHandedStateVectorsAtUT(physicsTick);
            group.burnDiagTick = physicsTick;
            group.burnDiagRemaining = group.remainingBurnDV;
        }

        private GroupPhysicsResult ComputeGroupPhysics(SpaceEntityGroup group, double dtSeconds, double physicsTick, CelestialBodyManager celestialMgr, GravityScratch gravityScratch, int subSteps = 1, double? stateTick = null)
        {
            var result = new GroupPhysicsResult { GroupId = group.GroupId };
            double sampleTick = stateTick ?? physicsTick;

            // **Landed = 纯解析档**（2026-10-28 用户裁定）：位置/速度由 `StepLandedGroups` 每步解析给出，
            // 这里直接返回 `NeedsUpdate=false` ⇒ 不积分、不燃烧、不查重力场。
            if (group.landed)
            {
                group.controlTargetValid = false;   // P0-1：落地的解析档不跑控制闸门，丢弃未用目标
                return result;
            }

            // §5（用户 2026-10-26 裁定：欠电 ⇒ 拒绝点火）：本步推进通道拿不到全额电力 ⇒
            // **本步不出力、不耗料**，并且由主线程统一熄火（与"工质尽"同一条退场路径，避免僵尸燃烧）。
            // `PropulsionPowered` 由主线程 `StepPowerThermal` 每步写好；无推进功耗的旧船恒 true。
            bool burnRunning = group.HasActiveBurn && group.powerThermal.PropulsionPowered;
            if (group.HasActiveBurn && !group.powerThermal.PropulsionPowered)
                result.BurnStarvedNoPower = true;

            if (burnRunning)
            {
                // ── 方向与剩余量：**MJ 节点执行器的活差额律**（"MJ 优先"第 5 件，2026-09-20）──
                // 逐拍：把**活轨道**推到节点 `UT`，与**目标速度**（`burnTargetV`）做差 ⇒ 差额既给方向又给剩余量。
                // 史（三层，每层都被实测钉过）：
                //   ① 整段惯性冻结 ⇒ e=8.6e-3（台架）；② 按 2° 节拍刷新（已删）⇒ e=3.8e-3，且**不变量 0.9897
                //   与游戏实测逐位吻合** ⇒ 量化就是那 1% 的来源；③ 每步把"同一个解"在当前 RTN 里重表达 ⇒ e=7.8e-4；
                //   ④ **本轮 = 不再重表达，而是每步重测差额**（解本身随活状态更新）—— 这是 MJ 的做法，
                //   差的那一项正是"重力在燃烧窗口内的贡献"（= 弧补偿一直在追、追不干净的那笔）。
                // **只换方向，不动 remainingBurnDV 记账**。
                // ⚠ **燃烧诊断块已搬到主线程**（R3+R4，2026-09-26）——见 `RunBurnDiagnostics`。
                //   为什么不能留在这里：那块里的静态节流是读-改-写（并行区里"谁先写谁赢"⇒ 其余组被静默
                //   跳过，实测每窗口 64 组只诊断到 1 组），块里那 8 处日志还在工作线程上跑。


                // ★ **每步**重取方向（2026-09-19 台架定量：按 2° 节拍刷新的量化 = e 3.76e-3 vs 每步
                //   7.79e-4，不变量 0.9897 vs 0.9975 —— 游戏实测 0.9897 与之逐位吻合 ⇒ 量化就是残差源）。
                //   这里只是把**同一个解**在当前 RTN 里重新表达，不是重解 ⇒ 没有理由省。
                {
                    // ★★ 2026-09-19 真凶：这里原来用 `positionBody/velocityBody`（**副本**），
                    //   而副本的参考系与"正本 `CurrentOrbit`"**差一个帧速**（实测 14–16 m/s，缓慢变化 ✗）——
                    //   适配层的 `GetCentralBodyOffset/Velocity` 对行星返回 0 ✓，而 `SyncBodyVel` 不是 0 ✗。
                    //   冲量写进的是**正本**（`CurrentOrbit.velocity` ✓）⇒ 用副本的系去解正本系的 Δv = 系统性方向偏差 ✓
                    //   （这也解释了上一次"改点火处分解"为何无效：**主导全程方向的刷新**用的还是副本 ✗）。
                    // ★★ 2026-09-20：**用冲量落位时刻的框架**。本次区间协议中，状态起点为
                    //   `sampleTick`，`physicsTick` 已表示区间终点，也是下一物理步首，不能再加 dt。
                    //   理由（本轮终端真值 + 逐窗 R/T/N 定量）：冲量在本区间累积、
                    //   **下一物理步首才并入速度**（见 `pendingImpulse` 处注释），而这里原来用的是
                    //   **本拍**的 RTN ⇒ 冲量永远"用上一拍的方向"打在下一拍的位置上 ⇒ **整整一拍的框架滞后**。
                    //   代价：台架同仪器对照 —— 理想执行器滚转 −0.174°，**加一拍滞后 = −0.2647°**，
                    //   游戏实测 **−0.266°**（差 0.001°）；逐窗读数也对上：切向每窗少 0.10~0.115 m/s
                    //   ⇔ 方向偏 0.095°，而一拍的框架转角 `ω·dt = 0.0998°` ✓。
                    //   ⚠ **旧结论"滞后/时机零效应"要从一台空开关撤回**：台架那个 `applyLagOneStep`
                    //     当时只写在签名里、循环里没人用 ⇒ 它测不出任何东西 ✗（第 11 次仪器事故）。
                    //   ⚠ 台架默认口径**本来就是**"落位那一拍的框架" ⇒ 本修完，模型 ≡ 执行器继续成立。
                    // ⚠ 批6 S3-3d：退回值**改成惰性求值** —— 这段跑在 `Parallel.For` 的**并行体**里，
                    //   而"现算"的 `positionBody` 每次要查一次天体表（R5 意义上能省就省）；
                    //   而且它**只在 `haveArc` 为假时才被用**（为真时紧接着就被出边口覆盖）。
                    DVector3 arcPos = default, arcVel = default;
                    bool haveArc = OrbitAdapter.TryToOrbitView(group, celestialMgr, sampleTick, out OrbitView ovArc);
                    if (haveArc)
                        (arcPos, arcVel) = ovArc.GameFrameStateAtUT(physicsTick);
                    else
                        (arcPos, arcVel) = (group.GetBodyPosition(sampleTick).v, group.GetBodyVelocity(sampleTick).v);
                    // ★★ **MJ 的活差额律**（"暂时全盘照抄 MJ"，2026-09-20 用户裁定后换回）—— MJ 的**架构**+MJ 的**靶**：
                    //   `MechJebModuleNodeExecutor.NextDirection()` = 把**活轨道**推进到节点 `UT`、
                    //   与**目标速度**（一个**固定向量**，无几何分支）做差 ⇒ 差额**既是方向也是剩余量**；
                    //   终止是几何的（差额反向 ⇒ 超调 ⇒ 收手，= MJ 的 `AngleFromNode() ≥ 90°`）。
                    //   ⚠ **靶不再用 (a,h向量)**（我一度换过：台架 e 好两个数量级，但真实几何上它的
                    //     出范围支是自证式的 ⇒ 游戏实测 430.01 m/s 只交付 164.9 ✗ ✗）⇒
                    //     **MJ 的形式没有几何分支，任何活状态都能算差额** —— 简单即鲁棒。
                    //   ⚠ 用**落位拍**的状态（区间终点 `physicsTick`，与上面方向刷新同口径）：
                    //     冲量下一物理步首才并入速度（见 `pendingImpulse` 处注释）⇒ 用本拍状态会差一拍框架。
                    if (group.burnHasTargetV && !group.abFreezeDirection && haveArc)
                    {
                        // ★★ **节点窗口闸**（2026-09-21）——见 `BurnNodeWindowPostSeconds` 的说明。
                        //   活差额律的两条收手判据都只看"差额本身"，节点作废后两条都可能永不触发 ⇒ 无界燃烧。
                        //   这里给出第三条判据：**关于时刻的**。算式在纯层（`BurnStep.NodeWindowExpired`），
                        //   纯测试用**同一份**（唯一算式纪律）。
                        if (BurnStep.NodeWindowExpired(physicsTick, group.burnArcNodeUt, group.burnArcSeconds,
                                BurnNodeWindowPostSeconds)
                            && group.remainingBurnDV > 0.0)
                        {
                            group.remainingBurnDV = 0.0;      // ⇒ 下方 BurnStep 报 exhausted ⇒ EndBurn()
                            group.burnNodeWindowAborts++;
                            result.AddDiag($"[燃烧·窗口] G{group.GroupId} 节点窗口已过（tick={physicsTick:F0} > 截止 {BurnStep.NodeWindowDeadline(group.burnArcNodeUt, group.burnArcSeconds,
                                    BurnNodeWindowPostSeconds):F0}）⇒ **停火**。原因：这一发已作废（节点 UT={group.burnArcNodeUt:F0}、名义燃时={group.burnArcSeconds:F0}s、已烧 {(group.burnActualStartTick >= 0.0 ? physicsTick - group.burnActualStartTick : 0.0):F0}s、已交付 {group.appliedBurnDV:F1} m/s）—— 继续追一个过期靶会无界燃烧（2026-09-21 实测烧掉 4412 m/s / 9080s）");
                            // 本拍**不再刷新方向**（`remainingBurnDV = 0` 已使本拍的
                            // `BurnStep.Compute(aCmd, accel, mfTotal, dt, 0)` 直接返回 exhausted ⇒
                            // 下面统一走 `EndBurn()`，与"烧完"是同一条退场路径）
                        }
                        else
                        {
                        (DVector3 rLiveUt, DVector3 vLiveUt) = ovArc.GameFrameStateAtUT(group.burnArcNodeUt);   // 出边口
                        _ = rLiveUt;
                        // 算式与判据都在纯层（`BurnStep`），台架用**同一份**（唯一算式纪律）
                        BurnStep.DeficitToTargetV(vLiveUt, group.burnTargetV, group.burnDirectionSystem,
                            BurnTargetVFloor, out DVector3 defDir, out double defRem, out bool defRev);
                        group.burnLastDeficit = defRem;
                        group.burnLastVLiveUt = vLiveUt;
                        group.burnLastDeficitDir = defDir;
                        // ★★ **差额小到"追它不如停手"⇒ 不发指令**（2026-09-21 定，同日两次更正）
                        //
                        // ## 为什么（"抽"的本体）
                        // 修正量掉到接近噪声时**方向没有定义**：实测收尾每一发都与上一发**反号**，
                        // 而每次掉头要 **36 秒**（180°/5°·s⁻¹）、节点只给 13–15 秒 ⇒ 转不完就点火
                        // ⇒ 打出 `径向 22.81 / 切向 0.54` 的歪冲量 ⇒ 把刚建立的接近又破坏掉。
                        // ⇔ 上游 `NextDirection()`：`_dvLeft < MaxThrustAcceleration ⇒ return _direction`。
                        //
                        // ## ⚠⚠ 判据**不能是固定 5 m/s**（第一版的错，实测代价：把真活儿也砍了）
                        // 第一版取常数 5 m/s ⇒ 日志出现
                        //   `差额只剩 4.74 m/s（< 5.0 地板）⇒ 不再发指令。已交付 16.9 m/s`
                        // ——那一发**只差 4.7 m/s 就能到位**，却被地板停住 ⇒ **残差留在轨道上、
                        // 一轮一轮累积**（4.74 + 4.66 + …）⇒ 交会永远差一口气。
                        //
                        // ⇒ 正确的判据是**"这一步能不能把这差额烧掉"**：
                        //   能 ⇒ 照烧（它是真活儿）；**不能** ⇒ 烧了也只会过冲/反号 ⇒ 才停手。
                        //   即：`差额 < 本步全油门能给的 Δv` ⇒ 停手（一步之内干不了，追它就是抽）。
                        //   本步全油门 Δv 的算式与执行器**同一份**（`BurnStep.Compute` 的 `aFull·dt`）——
                        //   这里用 `_burnStepDvEstimate` 那一份，别另写。
                        if (defRem > 0.0 && defRem < BurnDeficitIgnoreFloor)
                        {
                            group.remainingBurnDV = 0.0;   // 收工（下方 BurnStep 报 exhausted ⇒ EndBurn）
                            group.burnThrottleCap = 0.0;
                            group.burnDeficitIgnoredCount++;
                            result.AddDiag($"[燃烧·收尾] G{group.GroupId} 差额只剩 {defRem:F2} m/s（< {BurnDeficitIgnoreFloor:F1} m/s 地板）⇒ **不再发指令**（方向已进入噪声：追它只会导致 180° 掉头）。已交付 {group.appliedBurnDV:F1} m/s；完成判据接管");
                            defRem = 0.0;   // 让下面的分支走"收工"那一支（不再刷新方向）
                        }
                            if (defRem > 0.0)
                            {
                                group.burnTargetReached = false;
                                group.burnDirectionSystem = defDir;
                                group.remainingBurnDV = defRem;   // 剩余量**由活状态重算**，不再逐拍递减
                                group.burnComponentsInit = true;   // 靶律直接给方向 ⇒ 不需要 RTN 分解
                                // ★★ **需求推油门**（2026-09-21，读 MJ `ThrustForDv` 之后）：
                                //   MJ 的 `throttle × MaxAccel × τ = _dvLeft` ⇒ **油门与"还差多少"是同一件事**，
                                //   且 `_dvLeft` 每帧从活轨道重算 ⇒ 没有一帧可以被锁死。
                                //   我们原来点火锁 `burnCommandAccel = Δv/t_b` 常量化 ⇒ 实际可用加速度与它不符时，
                                //   **整段燃烧都按错的加速度走**（没有任何一帧会纠正）⇒ 交付率与记账分家 ✗。
                                //   ⇒ 有节点靶的燃烧**不用常量加速度**：`cmd=0`（全油门为上限）+ 把差额当油门帽，
                                //     于是本步 Δv = min(a_可用·dt, 差额) —— 需求与可得**同尺**。
                                group.burnCommandAccel = 0.0;
                                group.burnThrottleCap = defRem;
                            }
                            else
                            {
                                group.burnTargetReached = true;
                                group.remainingBurnDV = 0.0;   // 达标或反向 ⇒ 收工（下方 BurnStep 会报 exhausted）
                                group.burnThrottleCap = 0.0;
                                if (defRev) group.burnReversedStopCount++;
                            }
                        }
                    }
                    // ── 退路（**拿不到意图轨道**的燃烧：微调条目、引导逐帧指令）：旧的 RTN 分量律 ──
                    else
                    {
                        // ★ 首次刷新：把**计划的解**（= 当前 `burnDirectionSystem`，`StartBurn` 设的世界方向）在
                        //   这一帧的**正本** RTN 里分解一次。此后整段燃烧只换框架、不换解。
                        //   ⚠ 必须在下面那句**之前**做，且不能在 `StartBurn` 里做 —— 那里拿不到正本
                        //   （副本差一个帧速 ⇒ ~0.13° 方向偏差），而这里若晚一步就会用**上一次燃烧的残留分量**
                        //   去合成方向（= 把刚设好的正确方向覆盖掉）。
                        if (!group.burnComponentsInit)
                        {
                            OrbitMath.DeltaVSystemToComponents(arcPos, arcVel, group.burnDirectionSystem,
                                out group.burnRadial, out group.burnTangential, out group.burnNormal);
                            group.burnComponentsInit = true;
                        }

                        DVector3 arcDir = OrbitMath.GetDeltaVSystem(arcPos, arcVel,
                            group.burnRadial, group.burnTangential, group.burnNormal);
                        if (arcDir.sqrMagnitude > 1e-12 && !group.abFreezeDirection)
                            group.burnDirectionSystem = arcDir.normalized;
                    }
                }

                // 多工质网络并行烧：F = Σ(ve·ṁ)，a = F/m_now，各网络按 ṁ 比例消耗各自工质
                // （质量随工质消耗减小，加速度自然增大，无需对数记账）
                group.ClearAttitudeRequest();   // 2026-10-27：新一步的姿态请求从空开始
                var burnSrc = GetGroupPropulsionSource(group);

                float fTotal = 0f, mfTotal = 0f;
                // 第 3 条：组级 scratch 复用（本组本步独占；下方非 Map 分支是 Add 累加，必须先清空）
                var activeSlices = group.thrustSliceScratch;
                activeSlices.Clear();
                // ⚠ 探针 `PerfProbe.SliceBuffer` **已搬出并行区**（R2，2026-09-26）——见 `UpdateAllMovements`
                //   里"切片 scratch 会计（R2）"那一遍（进并行区之前、单线程）。留在这里会在 32+ 组时
                //   把它的两个静态 Dictionary 用多线程写坏（实测 90 次 AggregateException、**整个物理步被放弃**）。

                if (burnSrc is SpaceMapComp mapComp)
                {
                    if (group.burnUseRcs && mapComp.HasRcs)
                    {
                        // ── 显式 RCS 模式（微调/交会）：任意方向出力、免对准 ──
                        // 2026-10-27：**不跨类回退**——RCS 出力为 0（干了/没有）⇒ 本段燃烧结束，
                        // 由上层重规划（真实航天器不会拿 RCS 去接替主发的活）。
                        mapComp.GetRcsThrustAlong(group.burnEnabledNetworks, activeSlices, out fTotal, out mfTotal);
                        ApplyMapThrustGates(group, celestialMgr, group.CurrentOrbit.positionSystem.v,
                            group.CurrentOrbit.velocitySystem.v, group.GetLinkedMapComp(), dtSeconds,
                            activeSlices, ref fTotal, ref mfTotal);
                        if (fTotal <= 0f)
                            result.BurnExhausted = true;
                    }
                    else
                    {
                        if (!mapComp.HasDirectionalEngines)
                        {
                            // 纯全矢量船（仅虚拟推进/RCS，无 per-axis 引擎）：任意方向出力，免对准
                            mapComp.GetRcsThrustAlong(group.burnEnabledNetworks, activeSlices, out fTotal, out mfTotal);
                            ApplyMapThrustGates(group, celestialMgr, group.CurrentOrbit.positionSystem.v,
                                group.CurrentOrbit.velocitySystem.v, group.GetLinkedMapComp(), dtSeconds,
                            activeSlices, ref fTotal, ref mfTotal);   // [A4]/[A5] 包线 + 进气门
                            if (fTotal <= 0f && mapComp.TotalThrust <= 0f)
                                result.BurnExhausted = true; // 完全没有引擎 → 无法推进，终止
                        }
                        else
                        {
                            // ── 主引擎方向感知：矢量锥内轴向出力 + 自动对准兜底 ──
                            // GetThrustAlong 只取「轴向落在 burnDirectionSystem 矢量锥内」的引擎；
                            // 未对准（锥内无推力）→ 本步只旋转对准（Align 控制器），不推力不耗工质。
                            mapComp.GetThrustAlong(group.burnDirectionSystem, group.CurrentOrbit.rotation, DefaultThrustConeCos,
                                group.burnEnabledNetworks, activeSlices, out fTotal, out mfTotal);
                            ApplyMapThrustGates(group, celestialMgr, group.CurrentOrbit.positionSystem.v,
                                group.CurrentOrbit.velocitySystem.v, group.GetLinkedMapComp(), dtSeconds,
                            activeSlices, ref fTotal, ref mfTotal);   // [A4]/[A5] 包线 + 进气门
                            // 已对准 → 消旋；未对准 → 转向（顺带零掉残余角速度）
                            group.RequestAttitude(AttitudeAxis.MainThrust, group.burnDirectionSystem, 30);
                            if (fTotal <= 0f && mapComp.TotalThrust <= 0f)
                                result.BurnExhausted = true; // 完全没有引擎 → 无法推进，终止
                        }
                    }
                }
                else
                {
                    // ── 无 Map 源：主推方向型（D15）+ 可选弱 RCS 副网，或纯全向 ──
                    // 主网（PropulsionData.isVectoredRcs=false）：主推型沿 mainAxisShip 锥内出力；
                    // RCS 网（isVectoredRcs=true）：全矢量小推力——主推未对准时仍可出力修正、主网尽时兜底。
                    DVector3 mainAxisSystem = GetMainThrustAxisSystem(group);
                    bool isMainThrust = mainAxisSystem.sqrMagnitude > 1e-12;
                    double axisDot = 1.0;
                    if (isMainThrust)
                    {
                        // 姿态控制独立于燃料（魔动量轮不限料）：本步开头执行——
                        // 已收心（axis·burn ≥ cos~1.5°）→ 立即消旋，杜绝残余 ω 让弹体在主推燃烧时漂出；
                        // 未收心 → 全速转向（剩余夹角小于一步转角则降速收敛）。
                        axisDot = DVector3.Dot(mainAxisSystem.normalized, group.burnDirectionSystem.normalized);
                        AlignMainAxis(group, group.burnDirectionSystem, dtSeconds);
                    }
                    // ★ 点火门 = **锥角 10°**（`DefaultThrustConeCos` —— 本文件 65 行的**文档口径**就是
                    //   "窗口内可出力、收心到死区才点火"，`DefaultThrustAlignCos`(1.5°) 只用于消旋/精修）。
                    //   ⚠ 2026-09-19 实测（**代码与自己的文档矛盾**）：这里原来用 1.5° 死区当点火门 ⇒
                    //   质心在死区附近摆动时**整步空转**（不推力不耗料）⇒ 燃烧被拉长（98s→106s）、
                    //   Δv 质心后移。台架定量：起步空转 2 步就吃掉不变量 4.4%（0.9975 → **0.956**），
                    //   与实测 0.9808 同档 ⇒ **这就是"幅值方向都对、轨道就是偏"的最后一环**。
                    // 2026-10-28 二次修正：**锥门只做"点火门"，不做"持续油门门"**。
                    // 实测（23:44 那发）：转平段指令方向一甩，船头滞后到 56°⇒26°，锥门当步就 `切片=0`
                    // ⇒ 船一边转一边掉高度，等到 25° 以内时已经晚了。
                    // 而冲量本来就是沿**指令方向**施加的（`pendingImpulse += burnDirectionSystem * burnDv`），
                    // 姿态只是表现层 ⇒ 已点火的燃烧不再按姿态掐油门；只有"从静止点火"那一下要求进锥。
                    bool mainAligned = !isMainThrust
                        || axisDot >= NoMapIgnitionConeCos
                        || group.HasActiveBurn;

                    // pass1：各类网络可用性（启用 + ṁ>0 + 有料）+ RCS 存量/流率（预判本步是否耗尽）
                    bool[]? netMask = burnSrc != null ? group.GetNetworkMask(burnSrc) : null;
                    bool hasMainFuel = false, hasRcsFuel = false;
                    if (burnSrc != null)
                    {
                        var nets = burnSrc.Networks;
                        for (int ni = 0; ni < nets.Count; ni++)
                        {
                            var n = nets[ni];
                            if (n.MassFlow <= 0f) continue;
                            if (netMask != null && !netMask[ni]) continue;
                            double avail = n.AvailableMass(burnSrc);
                            if (avail <= 0f) continue;
                            if (n.HasRcsEngines)
                            {
                                hasRcsFuel = true;
                            }
                            else hasMainFuel = true;
                        }
                    }
                    if (!hasMainFuel && !hasRcsFuel)
                    {
                        result.BurnExhausted = true; // 全工质尽 → 终止 burn
                    }
                    else
                    {
                        // 无图侧选网规则（**选中谁烧谁，不跨类回退**；2026-10-27 收敛）：
                        //   显式 RCS 模式 → 只出 RCS，干了就结束；
                        //   无主推轴       → 全向，全部网络出力；
                        //   主推已对准     → 只出主网，干了就结束；
                        //   主推未对准     → 只转向、不出力（等对准）。
                        bool useMain = false, useRcs = false;
                        if (group.burnUseRcs)
                        {
                            useRcs = hasRcsFuel;
                            useMain = false;
                        }
                        else if (!hasMainFuel && hasRcsFuel)
                        {
                            // 2026-10-31（C 项根因）：**船只有 RCS 网络、没有主网**时必须烧 RCS。
                            // 旧写法会落进下面的 `mainAligned ⇒ useMain = hasMainFuel(false)` ⇒ 一个切片都不建，
                            // 症状是"燃烧标志亮着、网络在、燃料在，但一步不推、一滴不耗"，而且不报错。
                            // ⚠ 与 2026-10-27「烧完主网不跨类回退」不冲突：这里是**选网**阶段（本来就没有主网可烧），
                            //   不是"主网烧干了再偷偷接 RCS"。
                            useMain = false;
                            useRcs = true;
                        }
                        else if (!isMainThrust)
                        {
                            useMain = true;
                            useRcs = true;
                        }
                        else if (mainAligned)
                        {
                            useMain = hasMainFuel;
                            useRcs = false;
                        }
                        else
                        {
                            useMain = false;
                            useRcs = false;
                        }

                        // 显式 RCS 段：RCS 干了 ⇒ 本段结束（不回退主发）。
                        if (group.burnUseRcs && !hasRcsFuel)
                            result.BurnExhausted = true;

                        // 2026-10-27：不再有"RCS 干了但主网还有料 ⇒ 压住自动结束"的补丁——
                        // 选中的机构干了就结束，由上层重规划（真实航天器不跨类接替）。

                        // ── D15 详细日志快照（主线程打 [Thrust]）──
                        result.NoMapThrust = true;
                        result.UseMainSel = useMain;
                        result.UseRcsSel = useRcs;
                        result.AligningMain = isMainThrust && !mainAligned;
                        result.RcsFallbackSel = false;   // 2026-10-27：无跨类回退
                        result.MainDot = isMainThrust
                            ? Math.Max(-1.0, Math.Min(1.0, axisDot))
                            : 1.0;

                        if (burnSrc != null && (useMain || useRcs))
                        {
                            // [A4] 包线上下文（**惰性**：只有真出现"带包线的网络"才算；纯火箭一次都不进）
                            bool aeroCtxReady = false, aeroCtxOk = false;
                            double aeroRho = 0.0, aeroRho0 = 0.0, aeroMach = 0.0, aeroSoundSpeed = 0.0;
                            float envFactor = 1f;
                            var nets = burnSrc.Networks;
                            for (int ni = 0; ni < nets.Count; ni++)
                            {
                                var n = nets[ni];
                                if (n.MassFlow <= 0f) continue;
                                // 无工质的网络不是可烧网络：**下一行的 `AvailableMass(null) == 0` 本来就会跳过它**
                                // ⇒ 本行把这件事显式化（零行为差异），顺带把可空性收窄给编译器。
                                if (n.propellant == null) continue;
                                if (netMask != null && !netMask[ni]) continue;
                                if (n.AvailableMass(burnSrc) <= 0f) continue;
                                bool isRcs = n.HasRcsEngines;
                                if ((isRcs && !useRcs) || (!isRcs && !useMain)) continue;
                                // ── [A5] 进气限流（"抽干 ⇒ 熄火"）──────────────────────────────
                                // 本网若声明了附带进气（空气），本步的可用流率还受**空气存量**封顶；
                                // 空气一点没有 ⇒ cap = 0 ⇒ **不建切片**（推力 0、主工质不扣 = 熄火）。
                                // ⚠ 纯火箭（`gasDraws == null`，绝大多数）不进这段：cap 恒 1 ⇒ 下面两行逐位同旧码。
                                float cap = 1f;
                                if (n.gasDraws != null)
                                {
                                    for (int g = 0; g < n.gasDraws.Count; g++)
                                    {
                                        var gd = n.gasDraws[g];
                                        var gdDef = gd.propellant;
                                        if (gdDef == null) continue;   // 构建端已跳过空 Def ⇒ 这里只是收窄可空性
                                        double oneCap = AirBreathingCore.IntakeThrottleCap(
                                            burnSrc.GetPropellantMass(gdDef), dtSeconds,
                                            gd.flowKgPerSec, n.MassFlow);
                                        if (oneCap < cap) cap = (float)oneCap;
                                        if (cap <= 0f) break;
                                    }
                                    if (cap <= 0f)
                                    {
                                        // 熄火（本步）：**不建切片** ⇒ 本网不耗主工质（D4/§2.3 的"熄火期间燃料不扣"）。
                                        // 逐网报一次（首步）——熄火会连报（每步都试）⇒ 用组级一次性标志。
                                        if (!group.intakeFlameoutLogged)
                                        {
                                            group.intakeFlameoutLogged = true;
                                            // ⚠ 空气存量一并报（2026-10-06 首轮实测：空罐起飞第一步必熄火一行，
                                            //   那是**正确**行为 —— 报出 0 kg 才不会被读成故障）。
                                            double airHave = 0.0;
                                            for (int g = 0; g < n.gasDraws.Count; g++)
                                            {
                                                var gdAir = n.gasDraws[g];
                                                if (gdAir.propellant != null) airHave += burnSrc.GetPropellantMass(gdAir.propellant);
                                            }
                                            result.AddDiag($"[大气·进气] G{group.GroupId} 熄火：空气不足（{(n.gasDraws[0].propellant?.defName ?? "?")}，现有 {airHave:F1} kg）⇒ 本步不出力、不耗主工质（t={physicsTick:F0}）");
                                        }
                                        continue;
                                    }
                                }
                                // ── [A4] 包线（密度 × Mach）+ 真空门控 ──────────────────────────
                                // φ 只乘**推力**、不乘流率：低密度 = 同样的油少出力（这正是包线的物理含义；
                                // 流率由"油门"管 —— 上面的 cap 是**空气**给的流率上限，两者各司其职）。
                                // φ == 0（真空里的吸气式）⇒ **不建切片** = D5 的"真空不得路由到吸气式网络"。
                                if (n.envelopeTerms != null)
                                {
                                    if (!aeroCtxReady)
                                    {
                                        aeroCtxReady = true;
                                        aeroCtxOk = TryGetAeroContextWithSound(group, celestialMgr,
                                            group.CurrentOrbit.positionSystem.v, group.CurrentOrbit.velocitySystem.v,
                                            out aeroRho, out DVector3 vAirEnv, out aeroSoundSpeed);
                                        aeroMach = aeroCtxOk
                                            ? AirBreathingCore.MachFromAirSpeed(vAirEnv.magnitude, aeroSoundSpeed)
                                            : 0.0;
                                        // ρ0 取本群中心天体的剖面常数（与 `TryGetAeroContext` 同一个 body）；
                                        // 拿不到（无大气/无中心天体）⇒ 0 ⇒ `ThrustFactor` 判 `ρ0 ≤ 0` 返回 0（保守不路由）。
                                        var envBody = celestialMgr.GetBodyById(group.CelestialBodyId);
                                        aeroRho0 = envBody?.Atmosphere.rho0 ?? 0.0;
                                    }
                                    // 真空（aeroCtxOk == false）⇒ ρ = 0 ⇒ a>0 的项 φ = 0 ⇒ 整网可能归零。
                                    double phi = AirBreathingCore.EnvelopeFactor(n.envelopeTerms, n.Thrust,
                                        aeroRho, aeroRho0, aeroMach);
                                    if (!(phi > 0.0))
                                    {
                                        if (!group.envelopeRoutedOffLogged)
                                        {
                                            group.envelopeRoutedOffLogged = true;
                                            result.AddDiag($"[大气·包线] G{group.GroupId} 网络（{(n.propellant?.defName ?? "?")}）包线因子 0（ρ={aeroRho:F4E2}）⇒ 本步不路由、不耗料（t={physicsTick:F0}）");
                                        }
                                        continue;
                                    }
                                    envFactor = (float)phi;
                                }
                                else
                                {
                                    envFactor = 1f;
                                }
                                activeSlices.Add(new ThrustSlice { network = n, thrust = n.Thrust * cap * envFactor, massFlow = n.MassFlow * cap });
                                fTotal += n.Thrust * cap * envFactor;
                                mfTotal += n.MassFlow * cap;
                            }
                        }
                        // 主推未对准且无 RCS（主网有料）：0 推力 0 耗料，burn 保持激活等对准（不标 exhausted）。
                        // RCS 修正/兜底燃烧时主网未动 → 主网不耗料；RCS 烧尽不误判整 burn 结束（主料仍可用）。
                    }
                }

                // ★ 对照 F：**单脉冲** —— 节点前**一点不烧**（只是活着等），到节点把全部 Δv 一次施加。
                //   ⚠ 绝不能落到普通燃烧分支 ✗（否则节点前就烧掉一部分，F 行就不再是"纯映射"判据了）。
                if (group.abOneShotImpulse)
                {
                    if (group.abNodeTick > 0.0 && physicsTick >= group.abNodeTick && group.remainingBurnDV > 0.0)
                    {
                        double dvAll = group.remainingBurnDV;
                        group.pendingImpulse += group.burnDirectionSystem * dvAll;   // 节点处 burnDirectionSystem = 计划向量 ✓
                        group.burnLastCmdDv = dvAll;
                        group.remainingBurnDV = 0.0;
                        group.appliedBurnDV += dvAll;
                        result.HasActiveBurn = true;
                        result.BurnExhausted = true;
                        result.PropellantConsumed = 0.0;   // F 行不记账工质（只判几何/映射）
                        result.AppliedDv = dvAll;
                        result.AddDiag($"[对照·F] G{group.GroupId} 单脉冲施加 |Δv|={dvAll:F2} m/s @tick={physicsTick:F0}（节点 {group.abNodeTick:F0}）");
                    }
                    else
                    {
                        result.HasActiveBurn = true;          // 节点前：保持活跃、不烧、不耗料
                    }
                }
                else if (fTotal > 0f)
                {
                    double groupMass = GetGroupMass(group, burnSrc);
                    if (group.burnStartMass <= 0.0)
                        group.burnStartMass = groupMass; // burn 起始质量（实际 ΔV 评估基准）
                    double accel = fTotal / Math.Max(groupMass, 1.0); // m/s²（全油门）
                    // 本步燃烧输入的读数快照（逐步指纹把它与 pos/vel 一起哈希 ⇒ 定位到"哪个输入差了"）
                    group.burnDbgF = fTotal;
                    group.burnDbgMf = mfTotal;
                    group.burnDbgMass = groupMass;
                    // ★ **命令恒定加速度**（用户 2026-09-19 裁定）：机动 = Δv + 加速度，油门随时适配质量。
                    //   点火那一步的全油门值 = `F参与 / m₀`（可行域里最紧的恒定加速度）⇒ 整段燃烧按它走，
                    //   于是 Δv **均匀**地摊在居中的窗口里（旧的全油门照"可用上限"烧，上限随料耗上升 ⇒
                    //   交付率 76→90/10s；摊平后恒为 74.671 ✓）。
                    //   工质总量不变（火箭方程只依赖总 Δv）—— 只是烧久一点（本场景 98 s ⇒ ~108 s）。
                    //   ⚠ 命令值**只由计划给**（点火块里设 = Δv/t_b），**绝不在燃烧中锁存"当前那一步的全油门"** ✗：
                    //   首个燃烧步可能正在烧 **RCS**（未出锥、导弹起步、主网没料）⇒ 锁存到 RCS 的小加速度
                    //   （实测档 0.4 vs 主网 7.47 m/s²）⇒ **整段燃烧被压成 1/20 速度**（自审发现，未上线）。
                    //   未设（引导逐帧指令那类没有 t_b 的燃烧）⇒ 退回全油门，与改动前逐位相同。
                    double aCmd = (group.abFullThrottle || group.burnCommandAccel <= 0.0) ? accel : group.burnCommandAccel;
                    // 油门份额：命令加速度 / 当前可用全油门（燃料在烧 ⇒ 可用 a 只升，正常 ≤1；
                    // 若某步换网（主网耗尽转 RCS）导致可用 a 掉下来，则按可用的烧并留一行诊断）
                    if (aCmd > accel)
                    {
                        if (PerfProbe.Enabled || group.burnCommandAccel > accel * 1.02)
                            result.AddDiag($"[燃烧] G{group.GroupId} 命令加速度 {aCmd:F3} 超过可用 {accel:F3} m/s²（换网？）⇒ 本步按可用烧");
                        aCmd = accel;
                    }
                    // ★ 头 6 步定点读数（2026-09-19）：实测"执行器头 ~20 s 少交付 ~1.7 m/s，之后追平"
                    //   （模型 vs 实测的曲线在样本 2→3 之间跳 +1.74 ✓）⇒ 只有逐步读数能看见它。
                    //   每轮燃烧只打 6 行，不是散射探针。
                    if (group.burnHeadStepsLogged < 6)
                    {
                        group.burnHeadStepsLogged++;
                        // 抽样闸（2026-10-17）：计数器照走，只门控**打印**（大场景降 16×，小场景全量）。
                        if (DiagSamplingAllowed(group.GroupId, physicsTick, groups.Count))
                            result.AddDiag($"[燃烧·头步] G{group.GroupId} 第{group.burnHeadStepsLogged}步 t={physicsTick:F0}：aCmd={aCmd:F4}｜可用a={accel:F4}｜份额={dvFullSafe(aCmd, accel):F4}｜mass={groupMass:F1}｜fTotal={fTotal:F0}｜网络={activeSlices.Count}");
                    }
                    // ★ **唯一算式**（`BurnStep.Compute`）：执行器与台架/纯测试共用同一份 ⇒
                    //   "台架 vs 游戏"的差只可能来自环境，不可能来自模型（本会话最大的教训）。
                    // ★★ **需求推油门**（2026-09-21）：有节点靶时 `burnThrottleCap` = **本步还差多少**
                    //   （= `DeficitToTargetV` 每拍从活状态重算的差额）⇒ 本步 Δv = min(a_可用·dt, 差额)。
                    //   需求与可得**同尺**：发动机给不出就以可用的量慢慢烧，差额一直在减小 ⇒ 必然收手。
                    //   ⚠ 差额本来就是从活轨道算的，故 `remainingBurnDV` 也应是它 —— 本行保证两者同源。
                    double remainingForStep = group.burnThrottleCap > 0.0
                        ? Math.Min(group.remainingBurnDV, group.burnThrottleCap)
                        : group.remainingBurnDV;
                    BurnStep.Result bs = BurnStep.Compute(aCmd, accel, mfTotal, dtSeconds, remainingForStep);
                    double burnDv = bs.Dv;
                    group.burnLastAppliedDv = burnDv;
                    if (burnDv > 0.0)
                    {
                        result.HasActiveBurn = true;
                        result.BurnExhausted = bs.Exhausted;
                        // 活靶律的“预算烧完”不等于靶达成：有限燃烧的重力项会让实际节点速度仍有差额。
                        // 靶未达成且有推力 ⇒ 继续，下一步从活状态重算差额；靶已达成/无推力才允许结束。
                        if (group.burnHasTargetV && !group.abFreezeDirection
                            && !group.burnTargetReached && fTotal > 0f)
                            result.BurnExhausted = false;
                        result.PropellantConsumed = bs.Propellant;
                        result.ActiveSlices = activeSlices; // 引用快照，主线程按切片流率比例分配扣除
                        // ⚠ 探针 `SliceAlias` 也搬出并行区（R2，2026-09-26）：它写静态计数 + 可能 `Mismatch`
                        //   （→ 错误日志），而判的是"**快照**必须指回本组自己的 scratch"——快照在并行区
                        //   结束时才存在 ⇒ 判据挪到主线程结果循环（语义不变，见该处注释）。
                        // 冲量累积：并行区只写本 group 独占的累积器，主线程在下一物理步首统一施加
                        // （避免并行区直接改 CurrentOrbit.velocity，消除多冲量顺序依赖）
                        group.burnLastCmdDv = burnDv;   // 逐步对账：本步命令的量
                        group.pendingImpulse += group.burnDirectionSystem * burnDv;
                        group.remainingBurnDV -= burnDv;
                        group.appliedBurnDV += burnDv; // 累计已施加 dV（诊断/日志）
                        result.AppliedDv = burnDv;
                    }
                    else
                    {
                        result.BurnExhausted = true;

                        // 2026-10-28 临时探针 `[燃烧·断油]`（用户实报"质量停在 219 t、还剩 155 t 油"）：
                        // 燃烧中**有网络、有油**却算出 `burnDv = 0` ⇒ 把四个输入一次打全，
                        // 判读：`可用a=0` ⇒ 供油/电门；`fTotal=0` ⇒ 网络没进活动切片（锥角/包线门）；
                        // `剩余=0` ⇒ Δv 预算用尽（正常收工）；`cap=0` 且 `aCmd>0` ⇒ 需求推油门把它们压住了。
                        if (Prefs.DevMode)
                        {
                            group.burnZeroDvSteps++;
                            if (group.burnZeroDvSteps <= 5 || group.burnZeroDvSteps % 50 == 0)
                            {
                                result.AddDiag($"[燃烧·断油] G{group.GroupId} 第{group.burnZeroDvSteps}次零Δv："
                                    + $"aCmd={aCmd:F3} 可用a={accel:F3} fTotal={fTotal:F0}N mf={mfTotal:F1}kg/s "
                                    + $"mass={groupMass:F1} 剩余={group.remainingBurnDV:F1} 油门帽={group.burnThrottleCap:F1} "
                                    + $"网络={activeSlices.Count} 方向模={group.burnDirectionSystem.magnitude:F3} "
                                    + $"电门={(group.powerThermal.BurnIgnitionBlockedByPower ? "断" : "通")} "
                                    + $"控制门={(group.BurnIgnitionBlockedNoControl ? "断" : "通")}");
                            }
                        }
                    }
                }
                else if (!result.BurnExhausted)
                {
                    // 自动对准中（Map 源，引擎存在但未对准）：保持 burn 激活，本步无推力无耗料，继续旋转
                    result.HasActiveBurn = true;
                }
            }

            // ── 预对准（前瞻）：coasting 段按待点火机动方向提前转向主推进轴 ──
            // 机动点火时已对准 → burn 准时居中（消除"先对准再烧"导致的初始 miss）。
            // 有 burn 时不干预（burn 内部自带的 AlignMainAxis 已接管）。
            if (!group.HasActiveBurn && group.pendingAlignDir.sqrMagnitude > 1e-12)
                group.RequestAttitude(AttitudeAxis.MainThrust, group.pendingAlignDir, 20);

            // ── 大气段**顺气流指向**（[A6+]，2026-10-06 实测补）────────────────────────────
            // 起因（游戏内实测，Player.log）：测试火箭（[补3] 长棍 3×3×30）**姿态固定在世界系单位阵**
            // （全向船无主推轴 ⇒ 既没有对准语义，爬升又走 RCS 全矢量 ⇒ 全程不对准），于是**侧着飞**：
            // 头锥 9 m² ↔ 侧向 90 m² ⇒ 阻力吃掉大半推力（29 km/747 m/s 处 ≈9.7 m/s²，推力才 21）
            // ⇒ 50 t 烧干在 162 km、到不了 550 km。
            // D13 早有裁定："第一期不做风标力矩（魔法动量轮会瞬间抵消它）⇒ **指向纪律由自动驾驶/制导承担**"
            // ⇒ 这一条就是那条纪律的落点：**制导请求时**（`group.aeroAlignToAirflow`），把**船体前轴**（+z，
            // 也就是气动外形的"头锥"轴）转到**空气相对速度方向**（顺气流 = 最小迎风面积）。
            // ⚠ 与主推轴/矢量锥**无关**：全向船（无主推轴）照样要被指向。
            // ⚠ 放在预对准**之后**：气动不可忽略的空域里，顺气流优先于"对准待点火方向"。
            // [A7] 悬浮时**不**走这条：D10 定的是"悬浮锁铅垂"，两条指向纪律不能同时对船体前轴下手。
            // 2026-10-27：**燃烧期间不走这条** —— 制导的点火方向（低空是径向）与气流方向（切向）
            // 可差 ~90°，两条指向纪律同时写 angularVelocity ⇒ 主推轴永远对不准点火方向 ⇒ 锥角门关闭
            // ⇒ 有油不烧、原地掉高度（地表演示实测）。有推力时"机头沿推力"优先；滑行/再入才顺气流。
            if (group.aeroInMediumThisStep && group.aeroAlignToAirflow && !group.hoverActive && !group.HasActiveBurn)
            {
                DVector3 alignPos = group.CurrentOrbit.positionSystem.v;
                DVector3 alignVel = group.CurrentOrbit.velocitySystem.v;
                if (TryGetAeroContext(group, celestialMgr, alignPos, alignVel, out _, out DVector3 vAirAlign)
                    && vAirAlign.sqrMagnitude > 1e-6)
                {
                    group.RequestAttitude(AttitudeAxis.Forward, vAirAlign, 25);   // 高于待点火(20)，低于燃烧(30)
                }
            }

            // ── [A7] 悬浮：**船体上轴（+y）= 本地铅垂**（D10；与 SAS 的"主推轴对准"是两根不同的轴）──
            if (group.hoverActive)
            {
                DVector3 upPos = group.CurrentOrbit.positionSystem.v;
                DVector3 upTarget = HoverCore.UpAxisTarget(upPos);
                group.RequestAttitude(AttitudeAxis.Up, upTarget, 50);
            }

            // ── 姿态解析（每步一次，2026-10-27）：优先级最高的请求 → 一次 `AlignShipAxis` ──
            // 玩家手动操舵/SAS 打开时不抢（玩家权威最高；那两条仍走 `ApplySteering`）。
            if (group.attitudeRequest.priority > int.MinValue
                && !(SteeringController.IsOpen && SteeringController.GroupId == group.GroupId))
            {
                DVector3 currentAxis = group.attitudeRequest.axis switch
                {
                    AttitudeAxis.MainThrust => GetMainThrustAxisSystem(group),
                    AttitudeAxis.Forward => DVector3.Rotate(DVector3.forward, group.CurrentOrbit.rotation),
                    _ => DVector3.Rotate(DVector3.up, group.CurrentOrbit.rotation),
                };
                if (currentAxis.sqrMagnitude > 1e-12)
                    AlignShipAxis(group, currentAxis, group.attitudeRequest.targetSystem, dtSeconds);
            }

            // 引力场采样：非圆轨需要它做积分；圆轨（解析推进）只有在轨道保持需要结算 dV 时才需要。
            // 保持旧成本画像——圆轨且无轨道保持的群组不做任何引力计算。
            var scratch = gravityScratch;
            bool needField = !group.IsCircularOrbit || group.HasOrbitKeeping;
            DVector3 fieldAcc = DVector3.zero, fieldJerk = DVector3.zero;
            DVector3 keepAcc = DVector3.zero, keepJerk = DVector3.zero;
            DVector3 aeroTorqueAccum = DVector3.zero;
            double aeroTorqueWeight = 0.0;

            // S-a 收尾：**本步的引力源表在这里解析一次**（共享只读表 或 本组自己的 list）。
            List<GravitySource>? sources = null;
            if (needField)
            {
                sources = ResolveSystemSources(celestialMgr, group, sampleTick, scratch);
                ComputeGroupFieldAccelJerk(group, celestialMgr, sampleTick, scratch, sources,
                    out fieldAcc, out fieldJerk, out keepAcc, out keepJerk, timeSegment: true);
            }

            // 轨道保持的 dV 结算：**两条推进路径共用**（圆轨走解析推进，但其"抵消非白名单天体扰动"
            // 的燃料开销与积分路径同源；旧实现同样对圆轨结算，勿因重构而漏掉）
            if (group.HasOrbitKeeping && sources != null && sources.Count > 0)
            {
                result.HasOrbitKeeping = true;
                result.OrbitKeepingDvCost = keepAcc.magnitude * dtSeconds;
            }

            // ── [A8] **解析档悬浮**：位置/速度由**定点解析**给出（不积分、不受力），**照扣料** ──
            //   形状与解析圆轨完全一样（本库"位置解析、耗料照算"跑了整整一年的那条先例，D8 的出处）。
            //   耗料在主线程 `ApplyHover` 里按 `m·dv/ve` 结算（与轨道保持同一个口径）。
            // ── [D7②] **交战降级**（用户 2026-10-08 裁定：**不新建"交战触发"**，用现成的"有射弹"信号，
            //    信号 = **既有的唯一口径** （见 `CombatActionActive`）——
            //    即"有射弹在飞 **或** 导弹处于终末攻击"，与"子弹时间"降速用的是同一份判据。
            //    解析档（轨上/定点解析）**不模拟受力** ⇒ 交战中意味着"免疫扰动"，那是不该有的特权
            //    ⇒ 一出现交战动作就**自动降级到物理档**（D7 的不对称原则：降级只加精度，**可自动**）。
            //    ⚠ 信号是**全局**的（任何地方在打都算）——按用户裁定刻意取的粗口径；
            //      若要"只对附近交火降级"，加局部性判据（射弹到本组的距离）即可，另案。
            // ECC-2：并行区只读判许可并写意图；不得在这里 SwitchHoverTier/写日志。
            bool analyticHoverActive = group.hoverActive && group.hoverAnalytic;
            var hoverBody = analyticHoverActive ? celestialMgr.GetBodyById(group.CelestialBodyId) : null;
            if (analyticHoverActive)
            {
                bool aboveSurface = hoverBody != null
                    && group.CurrentOrbit.positionSystem.v.magnitude > hoverBody.radius;
                var hoverInput = new AnalyticHoverInput(hoverBody != null, aboveSurface, group.transferActive,
                    CombatActionActive, 0f, 0.0, 0.0, 0.0);
                if (!HoverExpectation.PermissionValid(in hoverInput, out EccReason why))
                {
                    result.HoverAnalyticExitIntent = true;
                    result.HoverAnalyticExitReason = why;
                    analyticHoverActive = false;
                }
            }

            if (group.transferActive)
            {
                // [A8] 解析搬运：位置/速度由**解析路径**给（大圆 + 半径线性），不走积分、不受力。
                double u = AnalyticTransferCore.Progress(physicsTick - group.transferStartTick, group.transferDuration);
                result.NeedsUpdate = true;
                result.NewPosition = AnalyticTransferCore.PositionAt(group.transferFromPos, group.transferToPos, u);
                result.NewVelocity = AnalyticTransferCore.VelocityAt(group.transferFromPos, group.transferToPos, u,
                    group.transferDuration);
            }
            else if (analyticHoverActive)
            {
                if (hoverBody != null)
                {
                    var (hvPos, hvVel) = Launch.GetSurfaceState.HoverState(celestialMgr, group.CelestialBodyId,
                        hoverBody.radius, group.hoverLatRad, group.hoverLonRad0, group.hoverAltitudeMeters, physicsTick);
                    result.NeedsUpdate = true;
                    result.NewPosition = hvPos;
                    result.NewVelocity = hvVel;
                }
            }
            else if (group.IsCircularOrbit)
            {
                DVector3 newPos = group.GetCircularPositionAtTick(physicsTick);                // 圆轨下速度是随相位旋转的解析函数：同步 CurrentOrbit.velocity，
                // 使预览/机动规划/交会等所有读 velocity 的消费方得到当前相位正确值
                // （否则它们会拿到入轨瞬间的初始切线速度，导致轨道被算成漂移的椭圆）。
                DVector3 newVel = group.GetCircularVelocityAtTick(physicsTick);
                if (newPos != group.CurrentOrbit.positionSystem.v)
                {
                    result.NeedsUpdate = true;
                    result.NewPosition = newPos;
                    result.NewVelocity = newVel;
                }
            }
            else if (sources != null && sources.Count > 0)
            {
                // ── 引力场（A0）：系统系内**全部天体**全量求和，无"环绕天体"参量 ──
                // 坐标 = CurrentOrbit.position（系统系 = 根行星中心，与场同系）→ 不再做任何帧转换。
                // 子天体为中心时（如月球），由场自动带上根天体的贡献（等价于"局部系 + 潮汐项"），
                // 不再需要旧的"减天体位置 / 加回天体位置"两段式。
                DVector3 pos = group.CurrentOrbit.positionSystem.v;
                DVector3 vel = group.CurrentOrbit.velocitySystem.v;

                if (subSteps <= 1)
                {
                    // [A2-2] 气动（阻尼）：与引力同为"合力"的一部分；域外/真空 ⇒ **精确零**
                    //   （2026-12-25 惰性门：主线程采样 `aeroInMediumThisStep` 为 false ⇒ 整条气动/进气热路径不调）。
                    // ⚠ 零气动时**不加**（`fieldAcc + 零` 会把 −0.0 归一成 +0.0）⇒ 无气动的世界与旧码逐位一致。
                    DVector3 aeroAcc = DVector3.zero;
                    if (group.aeroInMediumThisStep)
                    {
                        aeroAcc = ComputeGroupAeroAccel(group, celestialMgr, pos, vel, sampleTick, dtSeconds,
                            out DVector3 aeroTorque);
                        aeroTorqueAccum += aeroTorque * dtSeconds;
                        aeroTorqueWeight += dtSeconds;
                    }
                    DVector3 totalAcc = aeroAcc.sqrMagnitude > 0.0 ? fieldAcc + aeroAcc : fieldAcc;
                    NBodyIntegrator.ThirdOrderTaylorStep(pos, vel, totalAcc, fieldJerk, dtSeconds,
                        out var newPos, out var newVel);

                    // [A3] 进气充填（只算不写）：与气动**同一次上下文**（ρ、v_air 同口径）；
                    //   2026-12-25 惰性门：不在大气介质内直接 0（不调上下文/不扫内部件）。
                    result.IntakeFillKg = group.aeroInMediumThisStep
                        ? ComputeGroupIntakeFill(group, celestialMgr, pos, vel, dtSeconds, sampleTick) : 0.0;

                    result.NeedsUpdate = true;
                    result.NewPosition = newPos;
                    result.NewVelocity = newVel;
                }
                else
                {
                    // 分子步：每子步用子步时刻重采天体位置（天体解析位置随时间连续，避免大步长冻结天体）
                    double subDt = dtSeconds / subSteps;
                    for (int i = 0; i < subSteps; i++)
                    {
                        // 子步：tick 变了 ⇒ 共享表不适用（`ResolveSystemSources` 会走收集分支）
                        var subSources = ResolveSystemSources(celestialMgr, group, sampleTick + i * subDt, scratch);
                        ComputeGroupFieldAccelJerk(group, celestialMgr, sampleTick + i * subDt, scratch, subSources,
                            out var acc, out var jerk, out _, out _, timeSegment: true, statePosition: pos, stateVelocity: vel);
                        // [A2-2] 子步档：气动按**子步当前** (pos, vel) 重算（ρ 与 v_air 都随步内演化）；零时同上门。
                        // 2026-12-25 惰性门：主线程未在大气介质内 ⇒ 整步不调气动热路径。
                        DVector3 subAero = DVector3.zero;
                        if (group.aeroInMediumThisStep)
                        {
                            subAero = ComputeGroupAeroAccel(group, celestialMgr, pos, vel, sampleTick + i * subDt,
                                subDt, out DVector3 subTorque);
                            aeroTorqueAccum += subTorque * subDt;
                            aeroTorqueWeight += subDt;
                        }
                        DVector3 subAcc = subAero.sqrMagnitude > 0.0 ? acc + subAero : acc;
                        NBodyIntegrator.ThirdOrderTaylorStep(pos, vel, subAcc, jerk, subDt, out pos, out vel);
                    }

                    result.NeedsUpdate = true;
                    result.NewPosition = pos;
                    result.NewVelocity = vel;
                }
            }

            if (group.HasOrbitKeeping && !result.HasOrbitKeeping)
            {
                // 无引力场（天体缺失）时仍标记模式，但不产生 dV（无处可抵消）
                result.HasOrbitKeeping = true;
            }

            // ── P0-1 力矩闭环闸门（每群每步一次；在姿态积分之前）──
            // 目标由手动/SAS/自动对准/燃烧对准写入；能力内走快路径，超量走饱和积分；无目标则只走外力矩。
            DVector3 aeroTorqueBody = aeroTorqueWeight > 0.0 ? aeroTorqueAccum / aeroTorqueWeight : DVector3.zero;
            ApplyAttitudeClosure(group, dtSeconds, aeroTorqueBody);
            // 2026-12-24：子步移除后，所有 T2 大气组要求时间尺度切 Combat 1/60×（dt=1/30 s）；
            // headless 验证过 dt=2 下即使 P0-1 保持也会因一步控制/气动耦合失稳。
            group.aeroPrecisionNeeded = group.aeroPrecisionContextThisStep;
            group.aeroPrecisionEvaluated = true;

            // ── 姿态积分（魔法动量轮 / 演示用无外力矩物理）──
            // 角速度 → rotation 增量；大步长下按角度限幅分段，避免肉眼可见跳变。
            // 并行区只计算新姿态，主线程在结果应用时统一写 CurrentOrbit.rotation。
            // torqueFreePhysics（仅贾尼别科夫演示组）：用多part惯量张量按 Euler 方程演化 ω，再积分姿态；
            // 不手写旋转，翻转是方程自然结果。默认 false ⇒ 生产路径不变。
            DQuaternion tfRot = default;
            DVector3 tfOmega = default;
            bool torqueFree = group.torqueFreePhysics
                && TorqueFreeRotation.Step(group, dtSeconds, out tfOmega, out tfRot);
            if (torqueFree)
            {
                result.HasAngularVelocityChange = true;
                result.NewAngularVelocity = tfOmega;
                result.HasRotationChange = true;
                result.NewRotation = tfRot;
                result.NeedsUpdate = true;
            }
            else if (group.angularVelocity.sqrMagnitude > 1e-12)
            {
                double w = group.angularVelocity.magnitude;
                DVector3 axis = group.angularVelocity / w;
                double totalAngle = w * dtSeconds;
                int steps = Math.Max(1, (int)Math.Ceiling(totalAngle / (10f * Mathf.Deg2Rad)));
                steps = Math.Min(steps, 32);
                DQuaternion rot = group.CurrentOrbit.rotation;
                DQuaternion stepRot = DQuaternion.AngleAxis(totalAngle / steps, axis);
                for (int i = 0; i < steps; i++)
                    rot = stepRot * rot;
                result.HasRotationChange = true;
                result.NewRotation = rot;
                result.NeedsUpdate = true;
            }

            result.SyncBodyPos = GetBodyOffsetSystem(group.CelestialBodyId, physicsTick).v;
            result.SyncBodyVel = GetBodyVelocityOffsetSystem(group.CelestialBodyId, physicsTick).v;

            return result;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  气动（[A2-2]，2026-10-06）：唯一消费者 = ComputeGroupPhysics 的力总和
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>[补1] "不许静默零阻力"的一次性告警闸（并行区里只读）。</summary>
        private static int aeroShapeWarned;
        private static int aeroThermoWarned;
        private static int aeroTableWarned;

        /// <summary>
        /// 群级气动外形（[A2-2] 的无 Map 生产者；**有 Map 组走同一盒模型的显式 fallback** —— [补1]：
        /// map 组 part 的 `boundsSizeShip` = 地图足迹 × 7 m 体素带、中心 +2.5，见 `MapPartEnvelope`）。
        /// 逐 part 求盒模型三轴 `(Cd·A)` 再**相加**（不建模遮挡）——L1 的 LOD 就是"把外形降成三个数"。
        /// **B8 明示口径：每件独立、无遮挡、无串列屏蔽**；遮挡模型单列后置（会改变存量船阻力，
        /// 必须另走裁定，不随本批偷偷生效）。损毁件不再贡献气动面积。
        /// 并行区只读调用：只遍历实体/部件表，无分配、无写。
        /// </summary>
        private AeroShape GetGroupAeroShape(SpaceEntityGroup group)
        {
            // **2026-10-28：整船机体包围盒 → 一次盒模型**（用户裁定"面积改投影轮廓"）。
            // 旧实现把每件的 CdA **逐轴相加**：竖着飞的「4×40 罐 + 12 台 2×3 引擎」在推力轴上的
            // CdA 会累到 232 m²，而真实迎风面只有最大截面 16 m² ⇒ 阻力虚高 10 倍以上
            // （用户实报"我们的空气阻力是不是也比地球大很多"）。改成包围盒后：
            // · 堆叠火箭 = 真实的"最大截面 × 长度"，恰好正确；
            // · 侧向 = 整船轮廓，比逐件求和更接近（不再把被遮挡的零件重复计面积）；
            // · 代价：L 形/带外伸支架的异形船会被包围盒**高估**（空当也算面积）——已与用户确认接受。
            // 成本：仍是 O(零件数)，但只在**每条数据只算一次**，比原来每件 3 次乘法更省。
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e == null) continue;
                var parts = e.Parts;
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p.isDestroyed) continue;
                    var half = p.boundsSizeShip * 0.5;
                    // 2026-12-20：物理包络中心（含 boundsCenterShip；地图件 = 体素带中心 +2.5）。
                    var center = PartGeometry.EnvelopeCenterLocal(p.positionShip, p.boundsCenterShip, p.rotationShip);
                    minX = System.Math.Min(minX, center.x - half.x);
                    minY = System.Math.Min(minY, center.y - half.y);
                    minZ = System.Math.Min(minZ, center.z - half.z);
                    maxX = System.Math.Max(maxX, center.x + half.x);
                    maxY = System.Math.Max(maxY, center.y + half.y);
                    maxZ = System.Math.Max(maxZ, center.z + half.z);
                }
            }

            // [补1] 纪律：不许静默零面积 ⇒ 没有可测零件时给显式 fallback（1 m² 的球）。
            if (!(maxX > minX) || !(maxY > minY) || !(maxZ > minZ))
                return AeroShape.Isotropic(1.0, 1.0);

            return AeroShape.FromBox(new DVector3(maxX - minX, maxY - minY, maxZ - minZ));
        }

        /// <summary>
        /// **气动上下文**（[A6+] 2026-10-06 从 `ComputeGroupAeroAccel` 抽出的唯一实现）；
        /// P0-3：保留旧签名（ρ/vAir）供既有调用者/反射测试；内部走带音速的统一采样。
        /// ⚠ 并行区只读调用；天体剖面已由 `CelestialBodyManager.EnsureInitialized` 预暖（建表是分配）。
        /// </summary>
        private bool TryGetAeroContext(SpaceEntityGroup group, CelestialBodyManager mgr,
            in DVector3 pos, in DVector3 vel, out double rho, out DVector3 vAir, double? physicsTick = null)
            => TryGetAeroContextWithSound(group, mgr, pos, vel, out rho, out vAir, out _, physicsTick);

        /// <summary>
        /// P0-3：**一份采样**（ρ/p/T/音速/风 + 空气相对速度）。同群同 `(seconds, 天体, 位置, 速度)`
        /// 命中 `SpaceEntityGroup` 上的瞬态缓存；子步/状态变化才重采。无介质/出顶缓存"缺席"（合法零）；
        /// 有介质但缺 p/T/a（v1 密度-only）⇒ 一次红日志 + false（**不用 340 m/s 补**）。
        /// 缓存不依赖几何版本（采样只依赖天体/时刻/位置/速度）。
        /// </summary>
        private bool TryGetAeroContextWithSound(SpaceEntityGroup group, CelestialBodyManager mgr,
            in DVector3 pos, in DVector3 vel, out double rho, out DVector3 vAir, out double soundSpeed,
            double? physicsTick = null)
        {
            rho = 0.0;
            vAir = DVector3.zero;
            soundSpeed = 0.0;

            if (!AtmosphereModel.AnyAtmosphereActive) return false;                            // ①

            bool hasRuntime = mgr.TryGetCelestialRuntime(out _);
            double seconds = physicsTick ?? (hasRuntime ? mgr.MotionSampleSeconds : 0);
            int bodyId = group.CelestialBodyId;
            bool cacheHit = group.aeroSampleKeyValid && group.aeroSampleSeconds == seconds &&
                group.aeroSampleBodyId == bodyId &&
                group.aeroSamplePosition == pos && group.aeroSampleVelocity == vel;
            if (!cacheHit)
            {
                AtmosphereSample sample = default;
                DVector3 airVelocity = DVector3.zero;
                var body = mgr.GetBodyById(bodyId);
                if (body != null)
                {
                    var atmo = body.Atmosphere;
                    if (atmo.IsActive)
                    {
                        var localPosition = pos;
                        var localVelocity = vel;
                        if (hasRuntime)
                        {
                            var offset = mgr.BodyFrameOffset(bodyId, seconds);
                            localPosition -= offset.Position;
                            localVelocity -= offset.Velocity;
                        }
                        double r = localPosition.magnitude;
                        if (r < body.radius + body.atmosphereThickness)            // ③
                        {
                            sample = atmo.Sample(r - body.radius);
                            if (sample.hasMedium)
                                airVelocity = localVelocity
                                    - Launch.GetSurfaceState.CoRotationVelocity(mgr, bodyId, localPosition, seconds)
                                    - sample.wind;
                        }
                    }
                }
                group.aeroSampleSeconds = seconds;
                group.aeroSampleBodyId = bodyId;
                group.aeroSamplePosition = pos;
                group.aeroSampleVelocity = vel;
                group.aeroSample = sample;
                group.aeroSampleAirVelocity = airVelocity;
                group.aeroSampleKeyValid = true;
            }

            if (!group.aeroSample.hasMedium) return false;                                     // ②/③
            if (!group.aeroSample.hasThermodynamics)
            {
                // 有大气但缺 p/T/音速（v1 密度-only）：不开默认值/340；一次红，消费方失败。
                if (System.Threading.Interlocked.CompareExchange(ref aeroThermoWarned, 1, 0) == 0)
                    PhysicsLogError("[大气·气动] 有大气但缺 p/T/音速（v1 密度-only 剖面）⇒ 本群不产生气动/不进包线/Mach。"
                        + " 请把该天体大气迁到 pressure mode（v2）。");
                return false;
            }

            rho = group.aeroSample.density;
            vAir = group.aeroSampleAirVelocity;
            soundSpeed = group.aeroSample.soundSpeed;
            return true;
        }

        /// <summary>
        /// 气动加速度（系统系；[A2-2]）+ 气动力矩（P0-1）。未置 `useAeroTable`：旧 T1 全船盒阻力（显式，
        /// 无气动力矩）；置位：B1 单 part GroupAeroTable（T2 解耦 + 隐式阻力 + 盒心气动力矩）。
        /// T2 表失效/版本过期/数据缺失 ⇒ 红 + 零（**不回退 T1**）；T1 是对象类闭包，不是失败回退。
        /// ⚠ 解析圆轨走不到这里（圆轨是解析推进、不积分）。
        /// </summary>
        private DVector3 ComputeGroupAeroAccel(SpaceEntityGroup group, CelestialBodyManager mgr,
            in DVector3 pos, in DVector3 vel, double physicsTick, double dtSeconds, out DVector3 torqueBody)
            => ComputeGroupAeroAccelAt(group, mgr, pos, vel, group.CurrentOrbit.rotation, physicsTick, dtSeconds, out torqueBody);

        /// <summary>B6b-2：带显式姿态的 T2 气动评估（子步循环传当前子步 rotation；旧路径传 group.CurrentOrbit.rotation）。</summary>
        private DVector3 ComputeGroupAeroAccelAt(SpaceEntityGroup group, CelestialBodyManager mgr,
            in DVector3 pos, in DVector3 vel, DQuaternion rotation, double physicsTick, double dtSeconds,
            out DVector3 torqueBody, bool refreshControlColumns = true)
        {
            torqueBody = DVector3.zero;
            if (!TryGetAeroContextWithSound(group, mgr, pos, vel, out double rho, out DVector3 vAir,
                    out double soundSpeed, physicsTick))
            {
                // E_model：有介质但缺热力学（v1 密度-only）是模型无效，不是合法真空零。
                if (group.useAeroTable && group.aeroSampleKeyValid && group.aeroSample.hasMedium
                    && !group.aeroSample.hasThermodynamics)
                    MarkAeroModelFailure(group, AeroModelFailure.AtmosphereNoThermo, 0.0, 0.0, 0.0, 0.0);
                return DVector3.zero;
            }

            double mass = GetGroupMass(group, GetGroupPropulsionSource(group));
            var inertia = group.InertiaResult;
            DVector3 com = new(inertia.comX, inertia.comY, inertia.comZ);
            return ComputeGroupAeroAccelWithContext(group, vAir, rotation, rho, soundSpeed, mass, com,
                dtSeconds, out torqueBody, refreshControlColumns);
        }

        /// <summary>B6b-4：气动评估核心（上下文/质量/质心由调用方准备；子步循环整步只取一次质量/惯量/质心）。</summary>
        private DVector3 ComputeGroupAeroAccelWithContext(SpaceEntityGroup group, in DVector3 vAir,
            DQuaternion rotation, double rho, double soundSpeed, double mass, in DVector3 com,
            double dtSeconds, out DVector3 torqueBody, bool refreshControlColumns)
        {
            torqueBody = DVector3.zero;
            if (group.useAeroTable)
            {
                var table = group.aeroTable;
                if (table == null || group.aeroTableGeometryVersion != group.GeometryVersion)
                {
                    // E_model：失败显式化（主线程按 ECC Exit/Reject 处理并记原因），不退回 T1。
                    MarkAeroModelFailure(group,
                        table == null ? AeroModelFailure.TableMissing : AeroModelFailure.TableStale,
                        mass, soundSpeed, vAir.magnitude, rho);
                    return DVector3.zero;
                }
                if (!table.TryEvaluate(vAir, rotation, rho, soundSpeed, mass, dtSeconds, com,
                        group.flightControlActual, out DVector3 t2Accel, out torqueBody))
                {
                    double airSpeed = vAir.magnitude;
                    double mach = soundSpeed > 0.0 ? airSpeed / soundSpeed : double.NaN;
                    AeroModelFailure failure;
                    if (!(mass > 0.0)) failure = AeroModelFailure.MassInvalid;
                    else if (!(soundSpeed > 0.0)) failure = AeroModelFailure.SoundInvalid;
                    else if (!(mach >= GroupAeroTable.MachGrid[0]
                               && mach <= GroupAeroTable.MachGrid[GroupAeroTable.MachCount - 1]))
                        failure = AeroModelFailure.MachOutOfRange;
                    else failure = AeroModelFailure.Unknown;
                    MarkAeroModelFailure(group, failure, mass, soundSpeed, airSpeed, rho);
                    torqueBody = DVector3.zero;
                    return DVector3.zero;
                }
                // 模型评估成功 ⇒ 清"已报告无效"状态（下次失效重新报告；主线程只在失败时读它）。
                group.aeroModelInvalidReported = false;
                if (refreshControlColumns)
                {
                    group.controlTorqueColumnsValid = false;
                    if (group.controlTargetValid && table.hasControlSurfaces &&
                        table.TryControlTorqueColumns(vAir, rotation, rho, soundSpeed, mass, com,
                            out DVector3 colPitch, out DVector3 colRoll, out DVector3 colYaw))
                    {
                        group.controlTorqueColumnPitch = colPitch;
                        group.controlTorqueColumnRoll = colRoll;
                        group.controlTorqueColumnYaw = colYaw;
                        group.controlTorqueColumnsValid = true;
                        DVector3 cap = new(
                            Math.Abs(colPitch.x) + Math.Abs(colRoll.x) + Math.Abs(colYaw.x),
                            Math.Abs(colPitch.y) + Math.Abs(colRoll.y) + Math.Abs(colYaw.y),
                            Math.Abs(colPitch.z) + Math.Abs(colRoll.z) + Math.Abs(colYaw.z));
                        group.actualActuatorImpulseCapacityBody += cap * dtSeconds;
                    }
                }
                else if (group.controlTargetValid && table.hasControlSurfaces &&
                         group.controlTorqueColumnsValid)
                {
                    // B6b-3 性能：复用子步 0/上次饱和时缓存的效能列，只按本子步 dt 计容量（不重算 3 次 T2）。
                    DVector3 colPitch = group.controlTorqueColumnPitch;
                    DVector3 colRoll = group.controlTorqueColumnRoll;
                    DVector3 colYaw = group.controlTorqueColumnYaw;
                    DVector3 cap = new(
                        Math.Abs(colPitch.x) + Math.Abs(colRoll.x) + Math.Abs(colYaw.x),
                        Math.Abs(colPitch.y) + Math.Abs(colRoll.y) + Math.Abs(colYaw.y),
                        Math.Abs(colPitch.z) + Math.Abs(colRoll.z) + Math.Abs(colYaw.z));
                    group.actualActuatorImpulseCapacityBody += cap * dtSeconds;
                }
                else if (!group.controlTargetValid)
                {
                    group.controlTorqueColumnsValid = false;
                }
                return t2Accel;
            }

            var shape = GetGroupAeroShape(group);
            if (shape.IsDegenerate)
            {
                // [补1]：不许静默"零面积/零阻力"——生产者喂了退化外形（部件无 bounds）是数据事故，报一次。
                if (System.Threading.Interlocked.CompareExchange(ref aeroShapeWarned, 1, 0) == 0)
                    PhysicsLogError("[大气·气动] 群 " + group.GroupId + " 外形退化（三轴 Cd·A 有 ≤0 项）⇒ 本步不产生阻力。" +
                        "查部件 boundsSizeShip；[补1]：有 Map 组也要有显式 fallback，不许静默零面积。" +
                        "（本条只报一次，后续同类不再刷屏）");
                return DVector3.zero;
            }

            DVector3 axisFwd = DVector3.Rotate(DVector3.forward, rotation);
            DVector3 axisLeft = DVector3.Rotate(DVector3.left, rotation);
            DVector3 axisUp = DVector3.Rotate(DVector3.up, rotation);
            return AeroDrag.Accel(rho, vAir, shape, axisFwd, axisLeft, axisUp, mass);
        }

        /// <summary>2026-12-24 E_model：并行物理区按组记录本步首次 T2 模型失败（失败快照供主线程 ECC/日志）。</summary>
        private void MarkAeroModelFailure(SpaceEntityGroup group, AeroModelFailure failure,
            double massKg, double soundSpeed, double airSpeed, double rho)
        {
            if (group.aeroModelFailure != AeroModelFailure.None) return;
            group.aeroModelFailure = failure;
            group.aeroModelFailMassKg = massKg;
            group.aeroModelFailSoundSpeed = soundSpeed;
            group.aeroModelFailAirSpeed = airSpeed;
            group.aeroModelFailRho = rho;
            System.Threading.Interlocked.Increment(ref aeroModelFailureCountThisStep);
        }

        /// <summary>2026-12-24 E_model + 手动/SAS 目标级 Exit（主线程、物理步之后）：
        /// · 有模型失败的组 ⇒ `Ecc.Resolve&lt;AeroModelKernel&gt;`（本步持有手动/SAS 目标 ⇒ Exit，否则 Reject）；
        ///   非 Full 用 `ReleaseAeroControlGoal` 清目标/命令；进入无效状态每群每转换一条错误日志；
        /// · 姿态 ECC 样本（P0-1 demand/delivered/residual）按 `PerfProbe.Enabled` 入账；
        /// · 无失败且未开探针 ⇒ 直接早退（零逐群扫描开销）。</summary>
        private void ProcessAeroExpectations(double dtSeconds, double physicsTick,
            List<SpaceEntityGroup> movableGroups)
        {
            if (aeroModelFailureCountThisStep == 0 && !PerfProbe.Enabled) return;
            for (int i = 0; i < movableGroups.Count; i++)
            {
                var group = movableGroups[i];
                if (group == null) continue;
                if (PerfProbe.Enabled && group.attitudeEccEvaluated)
                {
                    eccLedger.RecordExpectation(new ExpectationSample(physicsTick,
                        group.attitudeEccOutcome, group.attitudeEccReason,
                        group.attitudeEccDemand, group.attitudeEccDelivered, group.attitudeEccResidual));
                }
                if (group.aeroModelFailure == AeroModelFailure.None) continue;

                bool hold = group.aeroGoalHeldThisStep
                    || group.flightControlCommand.sqrMagnitude > 0.0
                    || group.flightControlCommandFromAllocation;
                var ctx = new EccContext(physicsTick, dtSeconds, hold);
                double soundSpeed = group.aeroModelFailSoundSpeed;
                double airSpeed = group.aeroModelFailAirSpeed;
                double mach = soundSpeed > 0.0 ? airSpeed / soundSpeed : double.NaN;
                var failure = group.aeroModelFailure;
                bool hasTable = failure != AeroModelFailure.TableMissing && group.aeroTable != null;
                bool versionMatch = failure != AeroModelFailure.TableStale
                    && group.aeroTableGeometryVersion == group.GeometryVersion;
                bool hasThermo = failure != AeroModelFailure.AtmosphereNoThermo;
                if (failure == AeroModelFailure.Unknown) mach = double.NaN;
                var input = new AeroModelInput(hasTable, versionMatch, hasThermo,
                    group.aeroModelFailMassKg, soundSpeed, mach,
                    GroupAeroTable.MachGrid[0], GroupAeroTable.MachGrid[GroupAeroTable.MachCount - 1]);
                EccCoverage<double, double> coverage =
                    Ecc.Resolve<AeroModelKernel, AeroModelInput, double, double, double>(in input, in ctx);
                if (PerfProbe.Enabled)
                    eccLedger.RecordExpectation(new ExpectationSample(physicsTick,
                        coverage.Outcome, coverage.Reason, 1.0, 0.0, 1.0));
                if (coverage.Outcome != EccOutcome.Full)
                    ReleaseAeroControlGoal(group);
                if (!group.aeroModelInvalidReported)
                {
                    group.aeroModelInvalidReported = true;
                    PhysicsLogError($"[气动·T2·ECC] G{group.GroupId} 模型无效（{failure}：mass={group.aeroModelFailMassKg:F3} "
                        + $"sound={soundSpeed:F3} |vAir|={airSpeed:F3} Mach={mach:F4} rho={group.aeroModelFailRho:F5}）"
                        + $"⇒ {coverage.Outcome}/{coverage.Reason}：清除手动/SAS 控制目标（不退回 T1、不静默零气动）。");
                }
            }
        }

        /// <summary>B3b 诊断：用与物理步同口径评估一次 T2（只读；不改状态；验收用）。</summary>
        internal string DebugProbeGroupAero(int groupId)
        {
            var group = GetGroupById(groupId);
            if (group == null) return "ok=False reason=GroupMissing";
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (mgr == null) return "ok=False reason=NoCelestialManager";
            if (!TryGetAeroContextWithSound(group, mgr, group.CurrentOrbit.positionSystem.v,
                    group.CurrentOrbit.velocitySystem.v, out double rho, out DVector3 vAir, out double soundSpeed,
                    physicsTick: null))
                return "ok=False reason=NoAeroContext";
            var table = group.aeroTable;
            if (!group.useAeroTable || table == null) return "ok=False reason=NoTable";
            double mass = GetGroupMass(group, GetGroupPropulsionSource(group));
            double speed = vAir.magnitude;
            double mach = soundSpeed > 0.0 ? speed / soundSpeed : double.NaN;
            var inertia = group.InertiaResult;
            DVector3 com = new(inertia.comX, inertia.comY, inertia.comZ);
            bool evaluated = table.TryEvaluate(vAir, group.CurrentOrbit.rotation, rho, soundSpeed, mass, 0.0,
                com, group.flightControlActual, out _, out _);
            DVector3 body = DVector3.Rotate(vAir, DQuaternion.Inverse(group.CurrentOrbit.rotation));
            double alphaDeg = speed > 0.0
                ? Math.Atan2(body.y, Math.Sqrt(body.x * body.x + body.z * body.z)) * 180.0 / Math.PI : 0.0;
            double betaDeg = speed > 0.0 ? Math.Atan2(body.x, body.z) * 180.0 / Math.PI : 0.0;
            return $"ok={evaluated} mass={mass:F3} sound={soundSpeed:F3} |vAir|={speed:F3} Mach={mach:F4} "
                + $"rho={rho:F5} alpha={alphaDeg:F2} beta={betaDeg:F2} "
                + $"omega=({group.angularVelocity.x:F3},{group.angularVelocity.y:F3},{group.angularVelocity.z:F3}) "
                + $"command=({group.flightControlCommand.x:F3},{group.flightControlCommand.y:F3},"
                + $"{group.flightControlCommand.z:F3}) targetValid={group.controlTargetValid} "
                + $"useFC={group.useFlightControl} control=({group.flightControlActual.x:F3},"
                + $"{group.flightControlActual.y:F3},{group.flightControlActual.z:F3})";
        }

        /// <summary>2026-12-25（惰性气动）：主线程每步先采样一次大气上下文（写入 `aeroSample` 缓存），
        /// 写 `aeroInMediumThisStep` / `aeroContextValidThisStep`：
        /// · `aeroInMediumThisStep` = 在大气介质内（含缺热力学；T1/T2 共用并行门；false ⇒ 主线程不建/不维护 T2 表、
        ///   并行区不调气动/进气/气流对准热路径）；
        /// · `aeroContextValidThisStep` = 有介质且热力学有效（T2 精度限制/时间尺度用）。
        /// 排除与 `ComputeGroupPhysics` 不进气动分支的组一致（不可动/落地/搬运/圆轨/解析悬浮）。</summary>
        private void PrepareAeroContextPlan(CelestialBodyManager celestialMgr, double sampleTick)
        {
            foreach (var group in groups.Values)
            {
                if (group == null) continue;
                group.aeroInMediumThisStep = false;
                group.aeroContextValidThisStep = false;
                if (!group.IsMovable) continue;
                if (group.landed || group.transferActive || group.IsCircularOrbit) continue;
                if (group.hoverActive && group.hoverAnalytic) continue;
                DVector3 pos = group.CurrentOrbit.positionSystem.v;
                DVector3 vel = group.CurrentOrbit.velocitySystem.v;
                bool valid = TryGetAeroContextWithSound(group, celestialMgr, pos, vel,
                    out _, out _, out _, sampleTick);
                group.aeroContextValidThisStep = valid;
                group.aeroInMediumThisStep = valid || (group.aeroSampleKeyValid &&
                    group.aeroSampleSeconds == sampleTick && group.aeroSampleBodyId == group.CelestialBodyId &&
                    group.aeroSample.hasMedium);
            }
        }

        /// <summary>
        /// B1：单 part、无 Map 的 T2 表烘焙（主线程；`GeometryVersion` 变才重烘）。
        /// 单 part 被摧毁 ⇒ 合法空表（零气动）；多实体/多 part/Map/几何非法 ⇒ null（失败，不退回 T1）。
        /// 2026-12-25：仅当本步 `aeroInMediumThisStep`（在大气介质内）才维护/建表；真空不烘不维护。
        /// </summary>
        private void PrepareGroupAeroTables()
        {
            foreach (var group in groups.Values)
            {
                if (group == null) continue;

                // 2026-12-24 Phase1 A 方案：无 Map 单 part / 多 part 的 aeroDef 自动选择
                // （每群每步 O(1) 版本比较；只在几何版本变化时扫 part/解析一次）。
                if (!group.useAeroTable && group.aeroDefCheckVersion != group.GeometryVersion)
                {
                    group.aeroDefCheckVersion = group.GeometryVersion;
                    SelectAeroTableMode(group);
                }
                if (!group.useAeroTable) continue;
                if (!group.aeroInMediumThisStep) continue;   // 2026-12-25 惰性：不在大气内不建/不维护表

                // 2026-12-24 Phase2.5：统一维护管线——单一来源解析 + 单一缓存键 + 单一构建入口
                // （单 part 旋转盒 / 多 part 或 Map 包络盒 / 单独 Mappart 体素面都在此收口）。
                AeroTableSource source = ResolveAeroTableSource(group);
                if (IsAeroTableCurrent(group, in source))
                {
                    group.useFlightControl = group.aeroTable!.hasControlSurfaces;
                    continue;
                }

                string? failure;
                GroupAeroTable? table = BuildGroupAeroTable(group, in source, out failure);
                group.aeroTable = table;
                group.aeroTableGeometryVersion = group.GeometryVersion;
                group.aeroTableSourceKind = source.Kind;
                group.aeroTableSourceId = source.SourceId;
                group.aeroTableSourceVersion = source.SourceVersion;
                group.useFlightControl = table != null && table.hasControlSurfaces;
                if (table == null &&
                    System.Threading.Interlocked.CompareExchange(ref aeroTableWarned, 1, 0) == 0)
                    PhysicsLogError("[气动·T2] 群 G" + group.GroupId + " 表构建失败：" +
                        (failure ?? "无 Map 合法几何/数据缺失") + "（不退回 T1）。");
            }
        }

        /// <summary>2026-12-24/25：主线程预判本步哪些组是 T2 大气气动组（决定是否需要气动精度限制）。
        /// 放在 `PrepareAeroContextPlan` → `PrepareGroupAeroTables` 之后、`StepFlightControl` 之前；
        /// 上下文已由 `PrepareAeroContextPlan` 采样（`aeroContextValidThisStep`），此处不再重采。</summary>
        private void PrepareAeroPrecisionPlan()
        {
            aeroModelFailureCountThisStep = 0;
            foreach (var group in groups.Values)
            {
                if (group == null) continue;
                group.aeroModelFailure = AeroModelFailure.None;
                group.aeroGoalHeldThisStep = false;
                group.attitudeEccEvaluated = false;
                bool ctx = ShouldUseAeroPrecision(group);
                group.aeroPrecisionContextThisStep = ctx;
                if (!ctx)
                {
                    group.aeroPrecisionNeeded = false;
                    group.aeroPrecisionEvaluated = true;
                }
            }
        }

        private static bool ShouldUseAeroPrecision(SpaceEntityGroup group)
        {
            if (!group.useAeroTable || group.aeroTable == null) return false;
            if (group.aeroTableGeometryVersion != group.GeometryVersion) return false;
            if (group.torqueFreePhysics) return false;
            // landed/transfer/圆轨/解析悬浮已在 PrepareAeroContextPlan 排除（valid=false）。
            return group.aeroContextValidThisStep;
        }

        /// <summary>B2b1：单个组的操纵面实际偏转按表内归一化速率向命令移动，夹紧 [-1,1]；
        /// 组件顺序 (pitch, roll, yaw)；无操纵面的通道 rate=0 ⇒ 实际 0。全部组由主线程每物理步推进。</summary>
        private static void StepFlightControlGroup(SpaceEntityGroup group, double dtSeconds)
        {
            if (!(dtSeconds > 0.0) || !group.useFlightControl) return;
            var table = group.aeroTable;
            if (table == null) return;
            DVector3 cmd = group.flightControlCommand;
            DVector3 act = group.flightControlActual;
            act.x = MoveFlightControl(act.x, cmd.x, table.controlPitchRate, dtSeconds);
            act.y = MoveFlightControl(act.y, cmd.y, table.controlRollRate, dtSeconds);
            act.z = MoveFlightControl(act.z, cmd.z, table.controlYawRate, dtSeconds);
            group.flightControlActual = act;
        }

        /// <summary>B2b1：飞行控制通道实际偏转（主线程每物理步入口；移除子步后对所有组统一推进）。</summary>
        private void StepFlightControl(double dtSeconds)
        {
            if (!(dtSeconds > 0.0)) return;
            foreach (var group in groups.Values)
            {
                if (group == null || !group.useFlightControl) continue;
                StepFlightControlGroup(group, dtSeconds);
            }
        }

        private static double MoveFlightControl(double actual, double command, double rate, double dtSeconds)
        {
            if (!(rate > 0.0) || !(dtSeconds > 0.0)) return 0.0;
            double step = rate * dtSeconds;
            double delta = command - actual;
            if (delta > step) delta = step;
            else if (delta < -step) delta = -step;
            double next = actual + delta;
            if (next > 1.0) next = 1.0;
            else if (next < -1.0) next = -1.0;
            return next;
        }

        /// <summary>B2a：主线程解析 aeroDef（直接引用 / ShipPartDef.aeroRef）；无 ShipPartDef ⇒ 无 aeroDef（T1）。
        /// aeroRef 存在但解析不到 ⇒ `aeroDefInvalid`（失败，不当作无翼面）。</summary>
        private static AeroPartDef? ResolvePartAeroDef(SpacePart part)
        {
            if (part.aeroDef != null) return part.aeroDef;
            if (part.aeroDefResolved) return null;
            part.aeroDefResolved = true;
            if (string.IsNullOrEmpty(part.defName)) return null;
            ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(part.defName);
            if (def?.aeroRef == null) return null;
            AeroPartDef? aeroDef = def.aeroRef.Resolve();
            if (aeroDef == null)
            {
                part.aeroDefInvalid = true;
                return null;
            }
            part.aeroDef = aeroDef;
            return aeroDef;
        }

        /// <summary>2026-12-25 Phase 3（D8 A★）：T1 只留 `IsDebris` 碎片；其余非碎片且有部件的组
        /// 全部自动 T2（单 part/多 part/Map；无 `aeroDef` = D1 包络盒）。无部件保持原 T1 行为。</summary>
        private void SelectAeroTableMode(SpaceEntityGroup group)
        {
            if (group.IsDebris) return;
            int totalParts = 0;
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e?.Parts == null) continue;
                totalParts += e.Parts.Count;
            }
            if (totalParts > 0) group.useAeroTable = true;
        }

        private readonly struct AeroPartEntry
        {
            public readonly int EntityId;
            public readonly SpaceEntity Entity;
            public readonly SpacePart Part;
            public AeroPartEntry(int entityId, SpaceEntity entity, SpacePart part)
            {
                EntityId = entityId; Entity = entity; Part = part;
            }
        }

        /// <summary>2026-12-24 Phase2/2.5：气动表几何来源描述符（统一维护键 + 单次解析结果）。</summary>
        private readonly struct AeroTableSource
        {
            public readonly AeroTableSourceKind Kind;
            public readonly SpaceEntity? Entity;
            public readonly SpacePart? Part;
            public readonly MappartVoxel? Voxel;
            public readonly int SourceId;
            public readonly int SourceVersion;

            private AeroTableSource(AeroTableSourceKind kind, SpaceEntity? entity, SpacePart? part,
                MappartVoxel? voxel, int sourceId, int sourceVersion)
            {
                Kind = kind; Entity = entity; Part = part; Voxel = voxel;
                SourceId = sourceId; SourceVersion = sourceVersion;
            }

            public static AeroTableSource SinglePartBox(SpacePart part)
                => new(AeroTableSourceKind.SinglePartBox, null, part, null, -1, -1);
            public static AeroTableSource EnvelopeBox()
                => new(AeroTableSourceKind.EnvelopeBox, null, null, null, -1, -1);
            public static AeroTableSource VoxelFaces(SpaceEntity entity, SpacePart part, MappartVoxel voxel,
                int mapId)
                => new(AeroTableSourceKind.VoxelFaces, entity, part, voxel, mapId, voxel.Version);
        }

        /// <summary>2026-12-24 Phase2.5：每群每步唯一的来源解析（统一前散在 IsMapAeroTableCurrent / BuildMapAeroTable /
        /// PrepareGroupAeroTables 多处）。
        /// Map 组：单独 Mappart 无旋转+未摧毁+有块 ⇒ 体素面；否则 ⇒ 显式包络盒（D1/D5 A）。
        /// 非 Map 组：单 part ⇒ 旋转盒；其余 ⇒ 多 part 包络盒。
        /// 2026-12-25 性能打磨：单趟遍历同时完成 Map 链接判定与单 part 判定（不再调 GetLinkedMapComp 二次遍历；
        /// Map 判定语义与 `SpaceEntityGroup.GetLinkedMapComp` 保持一致）。</summary>
        private AeroTableSource ResolveAeroTableSource(SpaceEntityGroup group)
        {
            int entityCount = 0;
            SpaceEntity? firstEntity = null;
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                entityCount++;
                if (e == null) continue;
                if (firstEntity == null) firstEntity = e;
                if (e.MapId < 0) continue;

                var mc = GetMapComponent<SpaceMapComp>(e.MapId);
                if (mc == null)
                {
                    Map map = SpaceMapGenerator.FindPocketMap(e.MapId);
                    if (map != null) mc = map.GetComponent<SpaceMapComp>();
                }
                if (mc != null)
                {
                    if (TryGetMapVoxelContext(group, out var entity, out var part, out var voxel))
                        return AeroTableSource.VoxelFaces(entity, part, voxel, part.linkedMapId);
                    return AeroTableSource.EnvelopeBox();
                }
            }
            if (entityCount == 1 && firstEntity != null && firstEntity.Parts != null &&
                firstEntity.Parts.Count == 1 && firstEntity.Parts[0] != null)
                return AeroTableSource.SinglePartBox(firstEntity.Parts[0]);
            return AeroTableSource.EnvelopeBox();
        }

        /// <summary>2026-12-24 Phase2.5：统一缓存键——GeometryVersion + 来源种类/Id/版本全部匹配才复用。
        /// （Map 体素内容变化只动 `MappartVoxel.Version`，不 bump GeometryVersion；此处仍然能判过期。）</summary>
        private static bool IsAeroTableCurrent(SpaceEntityGroup group, in AeroTableSource source)
        {
            if (group.aeroTable == null || group.aeroTableGeometryVersion != group.GeometryVersion) return false;
            if (group.aeroTableSourceKind != source.Kind) return false;
            if (group.aeroTableSourceId != source.SourceId) return false;
            return group.aeroTableSourceVersion == source.SourceVersion;
        }

        /// <summary>2026-12-24 Phase2.5：统一构建入口（按来源种类分派到既有几何原语；公式/参数不变）。</summary>
        private GroupAeroTable? BuildGroupAeroTable(SpaceEntityGroup group, in AeroTableSource source,
            out string? failure)
        {
            switch (source.Kind)
            {
                case AeroTableSourceKind.SinglePartBox:
                    return BuildSinglePartAeroTable(group, source.Part!, out failure);
                case AeroTableSourceKind.EnvelopeBox:
                    return BuildEnvelopeAeroTable(group, in source, out failure);
                case AeroTableSourceKind.VoxelFaces:
                    return BuildVoxelFaceAeroTable(group, in source, out failure);
                default:
                    failure = "未知气动表来源";
                    return null;
            }
        }

        /// <summary>单独 Mappart 体素激活域：1 实体×1 part、linkedMapId≥0、未摧毁、件无旋转、有体素块。
        /// 注：与 `VoxelShipSource.TryBuildMapHull` 同域（但这里不要求未摧毁由调用方判断；此处直接排除已摧毁）。</summary>
        private bool TryGetMapVoxelContext(SpaceEntityGroup group, out SpaceEntity entity, out SpacePart part,
            out MappartVoxel voxel)
        {
            entity = null!; part = null!; voxel = null!;
            if (!VoxelShipSource.TryGetMapHullPart(group, this, out entity, out part)) return false;
            if (part.isDestroyed) return false;
            if (!PartGeometry.IsIdentityOrZero(part.rotationShip)) return false;
            return MappartVoxelRegistry.TryGetForPart(part, out voxel) && voxel != null && voxel.Grid != null;
        }

        /// <summary>2026-12-24 Phase2.5：体素桶单一挂接点（首次全量 Rebuild；`CellChanged +=` 链式订阅，
        /// 不覆盖既有观察者；桶所有权留在 MappartVoxel）。</summary>
        private static AeroVoxelBuckets EnsureVoxelAeroBuckets(MappartVoxel voxel)
        {
            AeroVoxelBuckets? existing = voxel.AeroBuckets;
            if (existing != null) return existing;
            var buckets = new AeroVoxelBuckets();
            buckets.Rebuild(voxel.Grid);
            voxel.AeroBuckets = buckets;
            voxel.Grid.CellChanged += (g, x, y, z, oldSolid, oldTag, newSolid, newTag) =>
                buckets.ApplyCellChange(g, x, y, z, oldSolid, oldTag, newSolid, newTag);
            return buckets;
        }

        /// <summary>2026-12-24 Phase2/2.5：单独 Mappart 体素暴露面 24 桶 + 可选 aeroDef 翼面 → T2 表。</summary>
        private GroupAeroTable? BuildVoxelFaceAeroTable(SpaceEntityGroup group, in AeroTableSource source,
            out string? failure)
        {
            failure = null;
            var entity = source.Entity!;
            var part = source.Part!;
            var voxel = source.Voxel!;
            AeroVoxelBuckets buckets = EnsureVoxelAeroBuckets(voxel);
            var wings = new List<AeroWingElement>();
            AeroPartDef? aeroDef = ResolvePartAeroDef(part);
            if (aeroDef == null && part.aeroDefInvalid)
            {
                failure = "aeroRef 解析失败";
                return null;
            }
            var airfoilCache = new Dictionary<AirfoilDef, AeroAirfoilTable>();
            if (aeroDef != null && !TryAppendAeroSurfaces(part, aeroDef, entity.Position, wings,
                    airfoilCache, out failure))
                return null;
            DVector3 origin = entity.Position + part.positionShip + voxel.LocalOffset;
            if (!GroupAeroTable.TryBuildFromFaces(wings, buckets.Area, buckets.Hx, buckets.Hy, buckets.Hz,
                    1.0, origin, group.GeometryVersion, out var faceTable) || faceTable == null)
            {
                failure = "表烘焙失败（面桶/翼面）";
                return null;
            }
            group.aeroMapEnvelopeLogged = false;
            return faceTable;
        }

        /// <summary>2026-12-24 Phase1 A（多 part 无 Map）/ Phase2（Map 显式包络盒）共用：
        /// D1：整船包络盒（所有未摧毁 part 的旋转后 OBB 并集 AABB，含 entity.Position + boundsCenterShip，
        /// Cd=0.35）；D2：全部未摧毁 part 的 aeroDef 翼面/操纵面（位置含 entity.Position，排序 (entityId,partId)）；
        /// D3：不建模遮挡；几何非法/aeroDefInvalid ⇒ null（失败，不退回 T1）。</summary>
        private GroupAeroTable? BuildEnvelopeAeroTable(SpaceEntityGroup group, in AeroTableSource source,
            out string? failure)
        {
            failure = null;
            if (source.Kind != AeroTableSourceKind.EnvelopeBox)
            {
                failure = "来源不是包络盒";
                return null;
            }
            bool mapGroup = group.GetLinkedMapComp() != null;
            if (mapGroup && !group.aeroMapEnvelopeLogged)
            {
                group.aeroMapEnvelopeLogged = true;
                PhysicsLogWarning($"[气动·T2] G{group.GroupId} Map/Mappart 走显式包络盒（无体素块/旋转件/多 part 不细化；不静默零）。");
            }
            var entries = new List<AeroPartEntry>();
            int totalParts = 0;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = GetEntityById(eid);
                if (entity == null)
                {
                    failure = "group 含缺失实体";
                    return null;
                }
                var parts = entity.Parts;
                if (parts == null)
                {
                    failure = "实体无部件表";
                    return null;
                }
                totalParts += parts.Count;
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p == null)
                    {
                        failure = "part null";
                        return null;
                    }
                    if (p.isDestroyed) continue;
                    entries.Add(new AeroPartEntry(eid, entity, p));
                }
            }
            if (!mapGroup && totalParts < 2)
            {
                failure = "不是多 part 无 Map";
                return null;
            }
            int version = group.GeometryVersion;
            if (entries.Count == 0) return GroupAeroTable.Empty(version);
            entries.Sort((a, b) =>
            {
                int c = a.EntityId.CompareTo(b.EntityId);
                return c != 0 ? c : a.Part.partId.CompareTo(b.Part.partId);
            });

            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var part = entry.Part;
                var b = part.boundsSizeShip;
                if (!b.IsFinite() || !(b.x > 0.0) || !(b.y > 0.0) || !(b.z > 0.0))
                {
                    failure = "part 物理盒退化";
                    return null;
                }
                double hx = b.x * 0.5, hy = b.y * 0.5, hz = b.z * 0.5;
                var rot = PartGeometry.EffectiveRotation(part.rotationShip);
                if (rot != DQuaternion.identity)
                {
                    var ax = DVector3.Rotate(new DVector3(hx, 0.0, 0.0), rot);
                    var ay = DVector3.Rotate(new DVector3(0.0, hy, 0.0), rot);
                    var az = DVector3.Rotate(new DVector3(0.0, 0.0, hz), rot);
                    hx = Math.Abs(ax.x) + Math.Abs(ay.x) + Math.Abs(az.x);
                    hy = Math.Abs(ax.y) + Math.Abs(ay.y) + Math.Abs(az.y);
                    hz = Math.Abs(ax.z) + Math.Abs(ay.z) + Math.Abs(az.z);
                }
                DVector3 center = entry.Entity.Position
                    + PartGeometry.EnvelopeCenterLocal(part.positionShip, part.boundsCenterShip, rot);
                minX = Math.Min(minX, center.x - hx); maxX = Math.Max(maxX, center.x + hx);
                minY = Math.Min(minY, center.y - hy); maxY = Math.Max(maxY, center.y + hy);
                minZ = Math.Min(minZ, center.z - hz); maxZ = Math.Max(maxZ, center.z + hz);
            }
            var size = new DVector3(maxX - minX, maxY - minY, maxZ - minZ);
            if (!(size.x > 0.0) || !(size.y > 0.0) || !(size.z > 0.0))
            {
                failure = "包络盒退化";
                return null;
            }
            var boxCenter = new DVector3((maxX + minX) * 0.5, (maxY + minY) * 0.5, (maxZ + minZ) * 0.5);
            double cd = AeroShape.DefaultDragCoefficient;
            var box = new AeroBoxElement(boxCenter, DVector3.right, DVector3.up, DVector3.forward,
                cd * size.y * size.z, cd * size.x * size.z, cd * size.x * size.y);

            var wings = new List<AeroWingElement>();
            var airfoilCache = new Dictionary<AirfoilDef, AeroAirfoilTable>();
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                AeroPartDef? aeroDef = ResolvePartAeroDef(entry.Part);
                if (aeroDef == null && entry.Part.aeroDefInvalid)
                {
                    failure = "aeroRef 解析失败";
                    return null;
                }
                if (aeroDef == null) continue;
                if (!TryAppendAeroSurfaces(entry.Part, aeroDef, entry.Entity.Position, wings,
                        airfoilCache, out failure))
                    return null;
            }
            if (!GroupAeroTable.TryBuild(new[] { box }, wings, version, out var table))
            {
                failure = "表烘焙失败（几何/翼型 α/M 越界）";
                return null;
            }
            return table;
        }

        /// <summary>把单个 part 的 aeroDef 翼面/操纵面追加到表构建列表；单 part 路径 baseOffset=zero（逐位不变），
        /// 多 part 路径 baseOffset=entity.Position（D2）。</summary>
        private static bool TryAppendAeroSurfaces(SpacePart part, AeroPartDef aeroDef, DVector3 baseOffset,
            List<AeroWingElement> wings, Dictionary<AirfoilDef, AeroAirfoilTable> airfoilCache,
            out string? failure)
        {
            failure = null;
            if (aeroDef.surfaces == null || aeroDef.surfaces.Count == 0)
            {
                failure = "AeroPartDef 无 surfaces";
                return false;
            }
            foreach (string error in aeroDef.ConfigErrors())
            {
                failure = "AeroPartDef ConfigErrors: " + error;
                return false;
            }
            for (int s = 0; s < aeroDef.surfaces.Count; s++)
            {
                var surface = aeroDef.surfaces[s];
                if (surface == null)
                {
                    failure = "surface null";
                    return false;
                }
                int channel;
                double maxDeflectionRad;
                double normalizedRate;
                if (surface.kind == AeroSurfaceKind.Wing)
                {
                    channel = 0;
                    maxDeflectionRad = 0.0;
                    normalizedRate = 0.0;
                }
                else if (surface.kind == AeroSurfaceKind.ControlSurface)
                {
                    channel = surface.channel switch
                    {
                        AeroControlChannel.Pitch => AeroWingElement.ChannelPitch,
                        AeroControlChannel.Roll => AeroWingElement.ChannelRoll,
                        AeroControlChannel.Yaw => AeroWingElement.ChannelYaw,
                        _ => 0,
                    };
                    if (channel == 0)
                    {
                        failure = "ControlSurface 通道非法";
                        return false;
                    }
                    if (!(surface.maxDeflectionDeg > 0f) || !(surface.deflectionRateDegPerSec > 0f))
                    {
                        failure = "ControlSurface 偏转/速率非法";
                        return false;
                    }
                    maxDeflectionRad = surface.maxDeflectionDeg * AeroMath.Deg2Rad;
                    normalizedRate = surface.deflectionRateDegPerSec / surface.maxDeflectionDeg;
                }
                else
                {
                    failure = "surface kind 非 Wing/ControlSurface";
                    return false;
                }
                AirfoilDef? airfoil = surface.airfoil?.Resolve();
                if (airfoil == null || airfoil.slices == null || airfoil.slices.Count == 0)
                {
                    failure = "翼型无法解析/无 slices";
                    return false;
                }
                AeroAirfoilTable? pureAirfoil;
                if (!airfoilCache.TryGetValue(airfoil, out pureAirfoil))
                {
                    var slices = new List<AeroAirfoilSlice>(airfoil.slices.Count);
                    for (int si = 0; si < airfoil.slices.Count; si++)
                    {
                        var slice = airfoil.slices[si];
                        if (slice?.points == null || slice.points.Count < 2)
                        {
                            failure = "翼型切片无效";
                            return false;
                        }
                        int n = slice.points.Count;
                        var alphas = new double[n];
                        var cls = new double[n];
                        var cds = new double[n];
                        for (int i = 0; i < n; i++)
                        {
                            var point = slice.points[i];
                            if (point == null)
                            {
                                failure = "翼型点 null";
                                return false;
                            }
                            alphas[i] = point.alphaDeg;
                            cls[i] = point.cl;
                            cds[i] = point.cd;
                        }
                        slices.Add(new AeroAirfoilSlice(slice.mach, slice.clDeflectPerRadian, alphas, cls, cds,
                            slice.cdDeflectPerRadian));
                    }
                    if (!AeroAirfoilTable.TryBuild(slices, out pureAirfoil) || pureAirfoil == null)
                    {
                        failure = "翼型表无效";
                        return false;
                    }
                    airfoilCache[airfoil] = pureAirfoil;
                }
                DVector3 localPos = new(surface.positionX, surface.positionY, surface.positionZ);
                DVector3 pos = baseOffset + part.positionShip + DVector3.Rotate(localPos, part.rotationShip);
                DQuaternion surfaceRot = DQuaternion.AngleAxis(surface.yawDeg * AeroMath.Deg2Rad, DVector3.up)
                    * DQuaternion.AngleAxis(surface.pitchDeg * AeroMath.Deg2Rad, DVector3.right)
                    * DQuaternion.AngleAxis(surface.rollDeg * AeroMath.Deg2Rad, DVector3.forward);
                DQuaternion wingRot = part.rotationShip * surfaceRot;
                DVector3 spanAxis = DVector3.Rotate(DVector3.right, wingRot);
                DVector3 chordAxis = DVector3.Rotate(DVector3.forward, wingRot);
                DVector3 normalAxis = DVector3.Rotate(DVector3.up, wingRot);
                wings.Add(new AeroWingElement(pos, spanAxis, chordAxis, normalAxis,
                    surface.areaSquareMeters, surface.spanMeters, pureAirfoil,
                    channel, maxDeflectionRad, normalizedRate, surface.controlSign));
            }
            return true;
        }

        private GroupAeroTable? BuildSinglePartAeroTable(SpaceEntityGroup group, SpacePart part,
            out string? failure)
        {
            failure = null;
            int version = group.GeometryVersion;
            if (part.isDestroyed) return GroupAeroTable.Empty(version);
            AeroPartDef? aeroDef = ResolvePartAeroDef(part);
            if (aeroDef == null && part.aeroDefInvalid)
            {
                failure = "aeroRef 解析失败";
                return null;
            }

            var b = part.boundsSizeShip;
            if (!b.IsFinite() || !(b.x > 0.0) || !(b.y > 0.0) || !(b.z > 0.0))
            {
                failure = "part 物理盒退化";
                return null;
            }
            DVector3 center = PartGeometry.EnvelopeCenterLocal(part.positionShip, part.boundsCenterShip, part.rotationShip);
            DVector3 axisRight = DVector3.Rotate(DVector3.right, part.rotationShip);
            DVector3 axisUp = DVector3.Rotate(DVector3.up, part.rotationShip);
            DVector3 axisForward = DVector3.Rotate(DVector3.forward, part.rotationShip);
            double cd = AeroShape.DefaultDragCoefficient;
            var box = new AeroBoxElement(center, axisRight, axisUp, axisForward,
                cd * b.y * b.z, cd * b.x * b.z, cd * b.x * b.y);
            var boxes = new List<AeroBoxElement>(1) { box };
            var wings = new List<AeroWingElement>();

            var airfoilCache = new Dictionary<AirfoilDef, AeroAirfoilTable>();
            if (aeroDef != null &&
                !TryAppendAeroSurfaces(part, aeroDef, DVector3.zero, wings, airfoilCache, out failure))
                return null;

            if (!GroupAeroTable.TryBuild(boxes, wings, version, out var table))
            {
                failure = "表烘焙失败（几何/翼型 α/M 越界）";
                return null;
            }
            return table;
        }

        /// <summary>
        /// **进气道工质 Def 的一次解析缓存（[A3]）**：`DefDatabase` 查询只允许在主线程做，且只做一次
        /// （解析点 = 物理步预暖段，与成员表/源表同处）；并行区只读这个静态字段。
        /// ⚠ Def 在运行期只读 ⇒ 缓存无陈旧风险；**Def 缺席 ⇒ 保持 null ⇒ 进气整条路径缺席即零**
        ///   （不报错：本 mod 的 Def 集是自带的，缺它就是"这一版没有进气"）。
        /// </summary>
        private static PropellantDef? intakeAirDefCache;

        private static PropellantDef? IntakeAirDef
        {
            get
            {
                if (intakeAirDefCache == null)
                    intakeAirDefCache = DefDatabase<PropellantDef>.GetNamedSilentFail("PF_Propellant_IntakeAir");
                return intakeAirDefCache;
            }
        }

        /// <summary>
        /// **[A4 有 Map 侧] 对切片按包线 φ 缩放 + 真空不路由**（与无 Map 侧**同一条语义**）：
        /// · φ **只乘推力、不乘流率**（低密度 = 同样的油少出力）；
        /// · φ = 0（真空里的吸气式）⇒ **整条切片剔掉**（D5 网络可用性门控）⇒ `fTotal`/`mfTotal` 按保留项重算；
        /// · **纯火箭（`envelopeTerms == null`）逐位不变**（一次比较就返回，连 ρ 都不取）。
        /// 为什么放在这里而不是 `SpaceMapComp`：它是**帧/上下文**的事（要 ρ、v_air、Mach），
        /// 而地图侧只认识"推力/流率"——半径对得上才不重复实现（与无 Map 侧共用 `TryGetAeroContext`）。
        /// </summary>
        private void ApplyMapThrustGates(SpaceEntityGroup group, CelestialBodyManager mgr,
            in DVector3 pos, in DVector3 vel, IPropulsionSource? src, double dtSeconds,
            List<ThrustSlice> slices, ref float fTotal, ref float mfTotal)
        {
            bool anyGate = false;
            for (int i = 0; i < slices.Count; i++)
            {
                var n0 = slices[i].network;
                if (n0 != null && (n0.envelopeTerms != null || n0.gasDraws != null)) { anyGate = true; break; }
            }
            if (!anyGate) return;                                                // 纯火箭 ⇒ 逐位不变

            double rho = 0.0, rho0 = 0.0, mach = 0.0;
            if (TryGetAeroContextWithSound(group, mgr, pos, vel, out double rhoC, out DVector3 vAirC, out double soundC))
            {
                rho = rhoC;
                mach = AirBreathingCore.MachFromAirSpeed(vAirC.magnitude, soundC);
                var b = mgr.GetBodyById(group.CelestialBodyId);
                rho0 = b?.Atmosphere.rho0 ?? 0.0;
            }
            // 真空（取不到上下文）⇒ ρ=0 ⇒ a>0 的网 φ=0 ⇒ 下面会整条剔掉（正是 D5 要的门控）

            float f = 0f, mf = 0f;
            bool routedOff = false, flamedOut = false;
            for (int i = slices.Count - 1; i >= 0; i--)
            {
                var sl = slices[i];
                var net = sl.network;
                if (net != null)
                {
                    // 门① 包线 `(ρ/ρ0)^a·f(M)`：φ = 0 ⇒ 不路由
                    if (net.envelopeTerms != null)
                    {
                        double phi = AirBreathingCore.EnvelopeFactor(net.envelopeTerms, net.Thrust, rho, rho0, mach);
                        if (!(phi > 0.0))
                        {
                            routedOff = true;
                            slices.RemoveAt(i);
                            continue;
                        }
                        sl.thrust = (float)(sl.thrust * phi);
                    }
                    // 门② 附带进气（空气）：抽不到 ⇒ 熄火（本步不出力、主工质不扣）
                    //   与无 Map 侧**同一份算式**（`IntakeThrottleCap`）—— 那边在构造前算 cap 因而不建切片，
                    //   这边在构造后按同一口径缩 F 与 ṁ（物理含义一致：流率被空气封顶）。
                    if (net.gasDraws != null && src != null)
                    {
                        float cap = 1f;
                        for (int g = 0; g < net.gasDraws.Count; g++)
                        {
                            var gd = net.gasDraws[g];
                            if (gd.propellant == null) continue;
                            double oneCap = AirBreathingCore.IntakeThrottleCap(src.GetPropellantMass(gd.propellant),
                                dtSeconds, gd.flowKgPerSec, net.MassFlow);
                            if (oneCap < cap) cap = (float)oneCap;
                            if (cap <= 0f) break;
                        }
                        if (cap <= 0f)
                        {
                            flamedOut = true;
                            slices.RemoveAt(i);            // 熄火：不建这条切片
                            continue;
                        }
                        if (cap < 1f)
                        {
                            sl.thrust *= cap;
                            sl.massFlow *= cap;            // 流率随空气封顶（与无 Map 侧同义）
                        }
                    }
                    slices[i] = sl;
                }
                f += sl.thrust;
                mf += sl.massFlow;
            }
            fTotal = f;
            mfTotal = mf;

            if (routedOff && !group.envelopeRoutedOffLogged)
            {
                group.envelopeRoutedOffLogged = true;
                PhysicsLogMessage($"[大气·包线] G{group.GroupId}（有 Map 侧）某网包线因子 0（ρ={rho:F4E2}）⇒ 本步不路由该网（D5 门控）");
            }
            if (flamedOut && !group.intakeFlameoutLogged)
            {
                group.intakeFlameoutLogged = true;
                PhysicsLogMessage($"[大气·进气] G{group.GroupId}（有 Map 侧）熄火：空气不足 ⇒ 本步不出力、不耗主工质");
            }
        }

        /// <summary>
        /// **群级进气面积**（m²·k）：Σ 各**未毁**部件的 `IntakeComponentData.intakeArea · coefficient`。
        /// **没有进气道 ⇒ 0 ⇒ 一点不充**（[补1] 的"不许静默兜底"：不进气道这件事必须由生产者显式声明）。
        /// 并行区只读调用（与 `GetGroupAeroShape` 同纪律；无 Map 与有 Map 都读 `e.Parts`）。
        /// </summary>
        private double GetGroupIntakeArea(SpaceEntityGroup group)
        {
            double area = 0.0;
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e == null) continue;
                var parts = e.Parts;
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p.isDestroyed) continue;
                    var intake = p.GetComponent<Components.IntakeComponentData>();
                    if (intake == null) continue;
                    double k = intake.coefficient > 0f ? intake.coefficient : 0.0;
                    area += intake.intakeArea * k;
                }
            }
            return area;
        }

        /// <summary>
        /// **[A3] 本步进气充填量（kg，只算不写）**：主线程入账前的量。
        /// 判据（计划稿 §2.3）：速率 = `k·A·ρ(h)·|v_air|`（唯一算式 = `AirBreathingCore.IntakeRateKgPerSec`），
        /// 再按**罐余量**截断（`FillStep`）。三道缺席即零：① Def 缺席 ② 无进气道 ③ 罐满/无罐。
        /// ⚠ 与阻力**共用** `TryGetAeroContext`（同一次 ρ/空速口径）；这里多一次调用是有意的：
        ///   阻力只在该组"非圆轨"分支里算，而充填与"怎么推进"无关（悬浮档/解析档的船在大气里照样吸气）。
        ///   成本 = 三道早退（真空里就是一次静态 bool 读）⇒ 与气动同量级。
        /// ⚠ 解析圆轨（`IsCircularOrbit`）组也走这里：`TryGetAeroContext` 不含"解析档互斥"判定（那是 [A6] 的
        ///   档位守卫）⇒ 解析档照充填 —— 这正是 D8 要的（档位只管受不受力，不管烧不烧料/吸不吸气）。
        /// </summary>
        private double ComputeGroupIntakeFill(SpaceEntityGroup group, CelestialBodyManager mgr,
            in DVector3 pos, in DVector3 vel, double dtSeconds, double physicsTick)
        {
            if (!(dtSeconds > 0.0)) return 0.0;
            var airDef = IntakeAirDef;
            if (airDef == null) return 0.0;                                                    // ① Def 缺席

            if (!TryGetAeroContext(group, mgr, pos, vel, out double rho, out DVector3 vAir, physicsTick)) return 0.0;

            // [A3] 有 Map 侧（2026-10-07 接线）：面积与余量都从**地图聚合**取（按工质那本容量账）
            var mapComp = group.GetLinkedMapComp();
            double area, room;
            if (mapComp != null)
            {
                area = mapComp.TotalIntakeArea;
                room = mapComp.GetPropellantRoom(airDef);
            }
            else
            {
                area = GetGroupIntakeArea(group);
                room = GetGroupPropellantRoom(group, airDef);
            }
            if (!(area > 0.0)) return 0.0;                                                      // ② 无进气道
            if (!(room > 0.0)) return 0.0;                                                       // ③ 罐满/无罐

            double rate = AirBreathingCore.IntakeRateKgPerSec(1.0, area, rho, vAir.magnitude);
            double add = AirBreathingCore.FillStep(rate, dtSeconds, 0.0, room);                   // 以"余量"为容器的截断
            return add > 0.0 ? add : 0.0;
        }

        /// <summary>
        /// 群内**某工质**的罐余量（kg）—— 无 Map 侧的唯一口径：Σ 实体 `propulsion` 同工质条目的
        /// `capacity − mass`（逐条截断后求和 ⇒ 不会把"这条罐超容、那条罐空着"算成有余量）。
        /// ⚠ 只服务**无 Map**组；有 Map 组走 `SpaceMapComp.GetPropellantRoom`（它按工质记容量，2026-10-07 补）。
        /// </summary>
        private double GetGroupPropellantRoom(SpaceEntityGroup group, PropellantDef def)
        {
            double room = 0.0;
            if (def == null) return 0.0;
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e == null || e.propulsion == null) continue;
                for (int i = 0; i < e.propulsion.Count; i++)
                {
                    var d = e.propulsion[i];
                    if (d == null || d.propellant != def) continue;
                    double r = d.capacity - d.mass;
                    if (r > 0.0) room += r;
                }
            }
            return room;
        }

        /// <summary>
        /// **[A3] 进气充填的入账**（主线程唯一写点）：把 `kg` 沿**各实体的空气罐**按余量分摊
        /// —— 与 `TryConsumePropellant` 沿实体分摊**同构**（一个加一个减，都"先吃余量大的、天然截断"）。
        /// 入参是并行区按**群总余量**截断过的量；逐实体再按各自余量截断 ⇒ 合起来 = `min(群余量, kg)` ✓。
        /// </summary>
        private void ApplyGroupIntakeFill(SpaceEntityGroup group, double kg)
        {
            var def = IntakeAirDef;
            if (def == null) return;

            // [A3] 有 Map 侧：按供油计划加注（高层先加满），池 raw 记账
            var mapComp = group.GetLinkedMapComp();
            if (mapComp != null)
            {
                mapComp.TryFillPropellant(def, kg);
                return;
            }

            double remaining = kg;
            foreach (int eid in group.GetEntityIds())
            {
                if (remaining <= 0.0) break;
                var e = GetEntityById(eid);
                if (e != null) remaining -= e.TryFillPropellant(def, remaining);
            }
        }

        /// <summary>
        /// 主推轴世界方向（D15/B8）：Map = mapComp.MainThrustAxis 随 rotation 旋转；
        /// 无 Map 主推方向型 = part 引擎按 `ve·ṁ` 聚合出的轴（`SpaceEntity.GetMainThrustAxisShip`），
        /// 无引擎件时回退旧 `entity.mainAxisShip`；全向类（无主推轴）= zero。
        /// 并行区只读调用（与 GetGroupPropulsionSource 同纪律）。
        /// 只读公开给表现层（PFView 朝向指示）——**唯一出处**，视图不再复制一份"Map/无 Map"解析分支。
        /// </summary>
        public DVector3 GetMainThrustAxisSystem(SpaceEntityGroup group)
        {
            var mapComp = group.GetLinkedMapComp();
            if (mapComp != null)
                return group.GetThrustAxisSystem(mapComp.MainThrustAxis);
            // 无 Map：任一带主推轴的实体（导弹弹群成员同构同姿态；2026-09-08 思路 A——多实体组推进源
            // 是群级聚合器，不再 as SpaceEntity 取轴，改扫实体；单实体组结果与原来逐字节一致）
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e == null) continue;
                // B8：part 引擎聚合优先；无引擎件 ⇒ 旧 mainAxisShip（D15）兜底。
                DVector3 axisShip = e.GetMainThrustAxisShip();
                if (axisShip.sqrMagnitude > 1e-12)
                    return DVector3.Rotate(axisShip, group.CurrentOrbit.rotation);
            }
            return DVector3.zero;
        }

        /// <summary>
        /// 自动对准（SAS 兜底）：把主推进轴转到目标世界方向（收心正中，死区 ~1.5°），向量角速度（动量轮限速）。
        /// 已收心 → 零角速度（消旋）。未收心 → 按剩余夹角比例调速，一步转不完则满速。
        /// 主推轴来源：Map = mapComp.MainThrustAxis；无 Map 主推型 = entity.mainAxisShip（D15）；
        /// 全向类（无主推轴）→ 直接返回（无对准语义）。
        /// 在并行物理区调用（只写本 group 独占的 angularVelocity，与 pendingImpulse 同纪律）。
        /// </summary>
        private void AlignMainAxis(SpaceEntityGroup group, DVector3 targetDir, double dtSeconds)
            => AlignShipAxis(group, GetMainThrustAxisSystem(group), targetDir, dtSeconds);

        /// <summary>
        /// **P0-1 力矩闭环闸门**（每群每步一次；在姿态积分之前）：
        /// 能力内 → 直接设目标 ω（快路径；不记轮/工质）；超量 → 限幅控制角冲量 + 外力矩积分；
        /// 无目标 → 只积分外力矩。无惯量 ⇒ 旧运动学直接设（既有 no-inertia 边缘分支）。
        /// ⚠ 并行区调用（只写本 group 独占字段）；纯数学在 `AttitudeTorqueClosure`。
        /// </summary>
        private static void ApplyAttitudeClosure(SpaceEntityGroup group, double dtSeconds, DVector3 aeroTorqueBody)
        {
            bool hasTarget = group.controlTargetValid;
            group.aeroGoalHeldThisStep = hasTarget;   // E_model Exit 判定用（apply 前捕，之后 P0-1 会清目标）
            DVector3 externalTorque = group.externalTorqueBody + aeroTorqueBody;
            if (!hasTarget && !(externalTorque.sqrMagnitude > 0.0))
            {
                group.controlTargetValid = false;
                return;
            }
            group.angularVelocity = ApplyAttitudeClosurePrepared(group, group.CurrentOrbit.rotation,
                group.angularVelocity, dtSeconds, externalTorque, group.InertiaResult,
                group.rcsIsotropicImpulseCapacity, clearTarget: true, accumulateAllocations: false, out _);
        }

        private static DVector3 ApplyAttitudeClosurePrepared(SpaceEntityGroup group, in DQuaternion rotation,
            DVector3 omega, double dtSeconds, DVector3 externalTorque,
            in InertiaTensor.InertiaResult inertia, double rcsIsotropicCapacity, bool clearTarget,
            bool accumulateAllocations, out bool saturated)
        {
            saturated = false;
            bool hasTarget = group.controlTargetValid;
            if (!inertia.HasData)
            {
                if (hasTarget) omega = group.controlTargetOmega;
                if (clearTarget) group.controlTargetValid = false;
                return omega;
            }

            bool surfaceAllocation = hasTarget && group.controlTorqueColumnsValid;
            // 2026-12-24：RCS 为标量球容量（rcsUnitCount>0 或 map 标量 >0）；无真实执行器快照的合成容量保留旧路。
            bool hasRealActuators = group.wheelUnitCount > 0 || group.rcsUnitCount > 0 || rcsIsotropicCapacity > 0.0;
            bool preciseAllocation = surfaceAllocation || hasRealActuators;
            var result = AttitudeTorqueClosure.Step(inertia, rotation, omega,
                hasTarget, group.controlTargetOmega, externalTorque, dtSeconds, group.maxAngularRate,
                group.actualActuatorImpulseCapacityBody, true, !preciseAllocation,
                useActualForFull: preciseAllocation,
                actualIsotropicImpulseCapacityBody: rcsIsotropicCapacity);
            group.attitudeEccEvaluated = result.Applicable && result.HasTarget;
            if (group.attitudeEccEvaluated)
            {
                group.attitudeEccOutcome = result.FastPath ? EccOutcome.Full : EccOutcome.Partial;
                group.attitudeEccReason = result.FastPath
                    ? EccReason.WithinCapability : EccReason.PartialCapability;
                group.attitudeEccDemand = result.DemandMagnitude;
                group.attitudeEccDelivered = result.DeliveredMagnitude;
                group.attitudeEccResidual = result.ResidualMagnitude;
            }
            if (result.Applicable)
                omega = result.NewOmegaWorld;
            else if (hasTarget)
                omega = group.controlTargetOmega;
            saturated = result.Saturated;
            if (preciseAllocation)
            {
                if (result.Saturated)
                {
                    DVector3 remaining = result.DesiredControlImpulseBody;
                    if (surfaceAllocation)
                    {
                        // B8：操纵面三通道盒约束最小二乘（处理通道耦合）；标志置位表示这是 P0-1 分配写入，
                        // 不是飞行员/配平命令（无 Map 姿态保持据此保留它）。
                        DVector3 surfaceApplied = ActuatorAllocationCore.AllocateSurfaceChannels(remaining,
                            group.controlTorqueColumnPitch, group.controlTorqueColumnRoll,
                            group.controlTorqueColumnYaw, dtSeconds, out DVector3 command);
                        group.flightControlCommand = command;
                        group.flightControlCommandFromAllocation = true;
                        remaining -= surfaceApplied;
                    }
                    // B8：轮 = 精确方向余量 + 多轮比例分配（即时）；无逐轮快照保留旧逐轴容量夹紧。
                    DVector3 wheel = group.wheelUnitCount > 0
                        ? ActuatorAllocationCore.AllocateWheels(remaining,
                            group.wheelUnitCapacities!, group.wheelUnitMoments!, group.wheelUnitAllocated!,
                            group.wheelUnitCount, accumulateAllocations)
                        : AllocateImpulse(remaining, group.wheelImpulseCapacityBody);
                    if (wheel.sqrMagnitude > 0.0) group.pendingWheelImpulseBody += wheel;
                    remaining -= wheel;
                    // 2026-12-24：RCS = 各向同性角动量部件（标量球）；按 arm·ve 效率一次分配，无方向/无迭代。
                    DVector3 rcs;
                    if (group.rcsUnitCount > 0)
                    {
                        rcs = ActuatorAllocationCore.AllocateRcsIsotropic(remaining, group.rcsUnitCount,
                            group.rcsUnitArmMeters!, group.rcsUnitMaxForceImpulse!,
                            group.rcsUnitExhaustVelocity!, group.rcsUnitFuelGroup!,
                            group.rcsFuelAvailableKg!, group.rcsFuelUsedKg!, group.rcsUnitUsedForceImpulse!,
                            accumulateAllocations);
                    }
                    else if (rcsIsotropicCapacity > 0.0)
                    {
                        double mag = remaining.magnitude;
                        rcs = mag <= rcsIsotropicCapacity
                            ? remaining
                            : remaining * (rcsIsotropicCapacity / mag);
                    }
                    else
                    {
                        rcs = AllocateImpulse(remaining, group.rcsImpulseCapacityBody);
                    }
                    if (rcs.sqrMagnitude > 0.0) group.pendingRcsImpulseBody += rcs;
                    DVector3 immediate = wheel + rcs;
                    if (immediate.sqrMagnitude > 0.0)
                        omega = AttitudeTorqueClosure.AddBodyImpulse(inertia, rotation, omega, immediate);
                }
                else if (surfaceAllocation)
                {
                    // 快路径直接设目标；清掉上一饱和步/子步留下的操纵面分配，避免残留偏转。
                    group.flightControlCommand = DVector3.zero;
                    group.flightControlCommandFromAllocation = false;
                }
            }
            else if (result.Saturated)
            {
                // 无真实执行器快照：闸门已施加抽象 h_ctrl；轮/RCS 只按同额容量落账（B7c 主线程扣动量/工质）。
                DVector3 remaining = result.DesiredControlImpulseBody;
                DVector3 wheel = AllocateImpulse(remaining, group.wheelImpulseCapacityBody);
                group.pendingWheelImpulseBody += wheel;
                remaining -= wheel;
                DVector3 rcs = AllocateImpulse(remaining, group.rcsImpulseCapacityBody);
                group.pendingRcsImpulseBody += rcs;
            }
            if (clearTarget) group.controlTargetValid = false;
            return omega;
        }

        /// <summary>B6e：配平/手动通道命令夹到 [-1,1]。</summary>
        private static DVector3 ClampFlightCommand(in DVector3 command)
            => new(
                command.x > 1.0 ? 1.0 : (command.x < -1.0 ? -1.0 : command.x),
                command.y > 1.0 ? 1.0 : (command.y < -1.0 ? -1.0 : command.y),
                command.z > 1.0 ? 1.0 : (command.z < -1.0 ? -1.0 : command.z));

        /// <summary>B7c：按本体系逐轴容量分配角冲量（轮/RCS）。</summary>
        private static DVector3 AllocateImpulse(in DVector3 desired, in DVector3 capacity)
        {
            double x = desired.x > capacity.x ? capacity.x : (desired.x < -capacity.x ? -capacity.x : desired.x);
            double y = desired.y > capacity.y ? capacity.y : (desired.y < -capacity.y ? -capacity.y : desired.y);
            double z = desired.z > capacity.z ? capacity.z : (desired.z < -capacity.z ? -capacity.z : desired.z);
            return new DVector3(x, y, z);
        }

        /// <summary>
        /// **把船体的任意一条轴转到目标世界方向**（[A6+] 2026-10-06 抽自 `AlignMainAxis`，唯一实现）：
        /// 收心正中（死区 `DefaultThrustAlignCos` ~1.5°）⇒ 消旋；否则按剩余夹角限速转动
        /// （角速度 = 最短旋转轴 × 角速率，反平行时换一根垂直轴）。
        ///
        /// 两个使用者：① `AlignMainAxis`（**主推轴**，烧/预对准）；② **大气段顺气流指向**（**船体前轴 +z**）。
        /// `currentAxisSystem` 必须是**单位**世界方向；零向量 ⇒ 直接返回（该轴无定义，如全向类的主推轴）。
        /// 在并行物理区调用（只写本 group 独占的 `angularVelocity`，与 pendingImpulse 同纪律）。
        /// </summary>
        private static void AlignShipAxis(SpaceEntityGroup group, DVector3 currentAxisSystem,
            DVector3 targetDir, double dtSeconds)
        {
            if (currentAxisSystem.sqrMagnitude < 1e-12)
                return; // 该轴无定义（如全向类的主推轴）：无对准语义
            DVector3 targetN = targetDir.normalized;
            if (targetN.sqrMagnitude < 1e-12)
            {
                group.SetControlTargetOmega(DVector3.zero);
                return;
            }
            double dot = Math.Max(-1.0, Math.Min(1.0, DVector3.Dot(currentAxisSystem, targetN)));
            if (dot >= DefaultThrustAlignCos)
            {
                group.SetControlTargetOmega(DVector3.zero); // 已收心到正中（≤~1.5°）：目标消旋，防 burn 期间漂移
                return;
            }
            double error = Math.Acos(dot);
            // 最短旋转轴 = 该轴 × target（右手系）；反平行时叉积退化 → 任取垂直轴
            DVector3 rotAxis = DVector3.Cross(currentAxisSystem, targetN);
            if (rotAxis.sqrMagnitude < 1e-12)
                rotAxis = DVector3.Cross(currentAxisSystem, Math.Abs(currentAxisSystem.y) < 0.9 ? DVector3.up : DVector3.forward);
            DVector3 axisN = rotAxis.normalized;
            // 批 1（2026-10-17）：限速按**这根旋转轴**的转动惯量取 `τ_ref/I_轴`（大船慢；
            // 滚/偏/俯上限各不同；`maxAngularRate` def 覆盖优先——导弹读数不变）。
            double maxRate = group.MaxAngularRateAboutWorldAxis(axisN) * group.attitudeRateScale;
            // 剩余夹角小于一步最大转角 → 降速收敛（避免越过目标震荡）
            double rate = Math.Min(maxRate, error / Math.Max(dtSeconds, 1e-9));
            group.SetControlTargetOmega(axisN * rate);   // P0-1：只提交目标；能力/饱和在步末闸门判
        }

        /// <summary>
        /// 手动操舵应用（每物理步）：平移冲量 + 旋转角速度 + SAS 对准 + 输入打断清队列（D10）。
        /// 在 UpdateAllMovements 步首调用（冲量随本步 ApplyPendingImpulses 立即生效）。
        /// 平移不走 burn 状态机（避免自动对准把船转向），方向感知推力逐引擎过滤动作组。
        /// </summary>
        private static double PreAlignDiagNextTick = double.NegativeInfinity;
        private static double BurnDiagNextTick = double.NegativeInfinity;

        /// <summary>B6b：无 Map 飞行控制的前向手动油门（前进键按住 = 引擎全开；扣工质；不经过地图推进网络）。
        /// 2026-12-24：包线依赖/吸气式引擎接统一大气采样（与燃烧/Map/悬浮/进气同口径）——按当地
        /// ρ/ρ0/Mach 缩放推力、按 gasIntakes 限流并扣空气；纯火箭不采样、逐位保持旧行为。</summary>
        private void ApplyNoMapManualThrust(SpaceEntityGroup group, double dtSeconds,
            CelestialBodyManager celestialMgr, double sampleTick)
        {
            DVector3 thrustDir = GetMainThrustAxisSystem(group);
            if (thrustDir.sqrMagnitude <= 1e-9) return;
            double mass = GetGroupMass(group, GetGroupPropulsionSource(group));
            if (!(mass > 0.0)) return;
            double totalThrust = 0.0;
            bool aeroCtxReady = false;
            double rho = 0.0, rho0 = 0.0, mach = 0.0;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = GetEntityById(eid);
                if (entity == null || !entity.HasPropulsionData) continue;
                for (int i = 0; i < entity.propulsion.Count; i++)
                {
                    var d = entity.propulsion[i];
                    if (d == null || d.isVectoredRcs || d.propellant == null ||
                        d.massFlow <= 0f || d.ve <= 0f) continue;

                    // [A5] 进气限流：同工质合并 perUnitRatio（与 RegisterGasDraws 同口径）；
                    // 空气不足 ⇒ cap<1 按比例降流；cap<=0 ⇒ 熄火（不推动、不扣主工质）。
                    double cap = 1.0;
                    if (d.gasIntakes != null && d.gasIntakes.Count > 0)
                    {
                        bool hasValidDraw = false;
                        for (int g = 0; g < d.gasIntakes.Count; g++)
                        {
                            var gd = d.gasIntakes[g];
                            if (gd?.propellant == null || !(gd.perUnitRatio > 0f)) continue;
                            if (HasEarlierGasIntake(d.gasIntakes, g, gd.propellant)) continue;
                            hasValidDraw = true;
                            double ratioSum = SumGasIntakeRatio(d.gasIntakes, gd.propellant);
                            double oneCap = AirBreathingCore.IntakeThrottleCap(
                                entity.GetPropellantMass(gd.propellant), dtSeconds,
                                ratioSum * d.massFlow, d.massFlow);
                            if (oneCap < cap) cap = oneCap;
                            if (cap <= 0.0) break;
                        }
                        if (hasValidDraw && !(cap > 0.0)) continue;   // 熄火：不扣主工质
                    }

                    // [A4] 包线：只有依赖包线的引擎才触发一次统一大气采样（纯火箭零采样）。
                    double phi = 1.0;
                    bool envelopeDependent = d.densityExponent != 0f ||
                        (d.machCurve != null && d.machCurve.Count > 0);
                    if (envelopeDependent)
                    {
                        if (!aeroCtxReady)
                        {
                            aeroCtxReady = true;
                            if (TryGetAeroContextWithSound(group, celestialMgr,
                                group.CurrentOrbit.positionSystem.v, group.CurrentOrbit.velocitySystem.v,
                                out rho, out DVector3 vAir, out double soundSpeed, sampleTick))
                            {
                                mach = AirBreathingCore.MachFromAirSpeed(vAir.magnitude, soundSpeed);
                                var envBody = celestialMgr.GetBodyById(group.CelestialBodyId);
                                rho0 = envBody?.Atmosphere.rho0 ?? 0.0;
                            }
                        }
                        phi = AirBreathingCore.ThrustFactor(rho, rho0, d.densityExponent, d.machCurve, mach);
                        if (!(phi > 0.0)) continue;   // 真空/无包线数据：不出推、不扣料
                    }

                    double want = d.massFlow * cap * dtSeconds;
                    double used = entity.TryConsumePropellant(d.propellant, want);
                    if (used > 0.0)
                    {
                        totalThrust += d.ve * (used / dtSeconds) * phi;
                        // [A5] 附带进气同步扣除（空气按实际主工质消耗 × 同工质合并后的 perUnitRatio）
                        if (d.gasIntakes != null && d.gasIntakes.Count > 0)
                        {
                            for (int g = 0; g < d.gasIntakes.Count; g++)
                            {
                                var gd = d.gasIntakes[g];
                                if (gd?.propellant == null || !(gd.perUnitRatio > 0f)) continue;
                                if (HasEarlierGasIntake(d.gasIntakes, g, gd.propellant)) continue;
                                double ratioSum = SumGasIntakeRatio(d.gasIntakes, gd.propellant);
                                double airNeed = AirBreathingCore.AirRequired(used, ratioSum);
                                if (airNeed > 0.0) entity.TryConsumePropellant(gd.propellant, airNeed);
                            }
                        }
                    }
                }
            }
            if (totalThrust > 0.0)
                group.pendingImpulse += thrustDir.normalized * (totalThrust * dtSeconds / mass);
        }

        private static bool HasEarlierGasIntake(List<GasIntake>? intakes, int index, PropellantDef propellant)
        {
            for (int i = 0; i < index; i++)
            {
                var gi = intakes![i];
                if (gi?.propellant != null && gi.propellant == propellant && gi.perUnitRatio > 0f)
                    return true;
            }
            return false;
        }

        private static double SumGasIntakeRatio(List<GasIntake> intakes, PropellantDef propellant)
        {
            double sum = 0.0;
            for (int i = 0; i < intakes.Count; i++)
            {
                var gi = intakes[i];
                if (gi?.propellant != null && gi.propellant == propellant && gi.perUnitRatio > 0f)
                    sum += gi.perUnitRatio;
            }
            return sum;
        }

        private void ApplySteering(double dtSeconds, CelestialBodyManager celestialMgr, double sampleTick)
        {
            if (SteeringController.IsOpen)
            {
                SteeringInputHost.EnsureInputSafety();
                int currentGroupId = SteeringController.GroupId;
                if (lastSteeredGroupId >= 0 && lastSteeredGroupId != currentGroupId)
                    ReleaseAeroControlGoal(GetGroupById(lastSteeredGroupId));
                lastSteeredGroupId = currentGroupId;
            }
            else if (lastSteeredGroupId >= 0)
            {
                // 操舵台已关闭：释放旧组的手动/SAS 控制目标（ECC Exit，不让陈旧命令继续推操纵面）。
                ReleaseAeroControlGoal(GetGroupById(lastSteeredGroupId));
                lastSteeredGroupId = -1;
            }
            var steering = SteeringController.CaptureStepInput();
            ApplySteeringCore(dtSeconds, steering, celestialMgr, sampleTick);
            steering.Publish();
            steering.Complete();
        }

        /// <summary>2026-12-24：手动/SAS 目标退出清理（ECC 仅手动+SAS 范围）。实际偏转留给
        /// StepFlightControl 按速率回中，不在退出瞬间瞬跳。</summary>
        private static void ReleaseAeroControlGoal(SpaceEntityGroup? group)
        {
            if (group == null) return;
            group.controlTargetValid = false;
            group.controlTargetOmega = DVector3.zero;
            group.flightControlCommand = DVector3.zero;
            group.flightControlCommandFromAllocation = false;
        }

        private void ApplySteeringCore(double dtSeconds, SteeringController.StepInput steering,
            CelestialBodyManager celestialMgr, double sampleTick)
        {
            if (!steering.IsOpen) return;

            var group = GetGroupById(steering.GroupId);
            if (group == null || !group.IsActive || !group.IsMovable)
            {
                if (group != null) ReleaseAeroControlGoal(group);
                lastSteeredGroupId = -1;
                steering.Close();
                return;
            }
            // 控制核心（2026-10-26）：装过核心的舰失去核心 ⇒ 操舵输入无效（关台，不施加任何冲量）
            // 合并（2026-10-31）：关台走 `steering.Close()`（远端把操舵输入抽成 `StepInput`，
            // 预演副本只能通过它关自己那一份；静态 `SteeringController.Close()` 会关错对象）。
            if (!group.IsControllableNow())
            {
                ReleaseAeroControlGoal(group);
                lastSteeredGroupId = -1;
                steering.Close();
                return;
            }
            bool anyInput = steering.AnyTranslation || steering.AnyRotation
                || steering.SasKind != SasTargetKind.None;

            // ── [A8]/D7 降级触发①「**玩家下令（操舵台接管）**」：接管即**退出悬浮** ──
            //    ⚠ **必须在地图门之前**（2026-10-07 自动判据抓到）：`ApplySteering` 对无 Map 船是**早退**的，
            //    原先写在门后 ⇒ 无 Map 组的接管永远不触发（判据当场红：hoverActive=True）。
            //    接管语义与"这条船能不能被操舵"无关：玩家按下了接管，悬浮（自动驾驶的工作模式）就该让位。
            if (anyInput && group.hoverActive)
            {
                SetHover(group, false);
                PhysicsLogMessage($"[档位] G{group.GroupId} 操舵台接管 ⇒ 退出悬浮（D7 降级触发①：玩家下令）");
            }

            var mapComp = group.GetLinkedMapComp();
            if (mapComp == null)
            {
                // B6b：无 Map 的飞行控制组（单 part 小飞机）也必须能读手动旋转键/SAS；
                // 原先这里直接 return，B2b1 的 flightControlCommand 在无 Map 上从未被写入。
                if (group.useFlightControl)
                {
                    bool manualRotation = steering.AnyRotation;
                    DVector3 trim = group.flightTrimCommand;
                    steering.ApplyManualRotation(group, dtSeconds);
                    if (steering.SasKind != SasTargetKind.None)
                    {
                        // SAS 优先：清掉配平残留，走 AlignMainAxis。
                        group.flightControlCommand = DVector3.zero;
                        group.flightControlCommandFromAllocation = false;
                        DVector3 target = steering.GetSasTarget(group);
                        if (target.sqrMagnitude > 1e-9) AlignMainAxis(group, target, dtSeconds);
                    }
                    else if (manualRotation || trim.sqrMagnitude > 1e-12)
                    {
                        // B6e：SAS 关闭时配平生效——无手动=配平；有手动=手动+配平；
                        // 清掉 P0-1 目标，让操纵面实际产生气动力矩。
                        DVector3 command = manualRotation ? group.flightControlCommand + trim : trim;
                        group.flightControlCommand = ClampFlightCommand(command);
                        group.flightControlCommandFromAllocation = false;
                        group.controlTargetValid = false;
                    }
                    else
                    {
                        // B6b-2：无手动/配平/SAS 时**持续**提交 P0-1 目标 0（无 Map 姿态保持）。
                        // 不能每步 `SetControlTargetOmega(0)`（它会清 flightControlCommand）：
                        // 那会抹掉 P0-1 饱和分配在上一子步/上一步写出的操纵面命令，导致保持永远拿不到操纵面。
                        // 只清掉非分配写入的陈旧手动命令；分配命令保留。
                        if (!group.flightControlCommandFromAllocation)
                        {
                            group.flightControlCommand = DVector3.zero;
                        }
                        group.controlTargetOmega = DVector3.zero;
                        group.controlTargetValid = true;
                    }
                    if (steering.KeyForward) ApplyNoMapManualThrust(group, dtSeconds, celestialMgr, sampleTick);
                }
                return;
            }

            // D10：任何操舵输入 → 手动接管：中止 burn、清空机动队列与引导
            if (anyInput)
            {
                bool hadAuto = group.HasActiveBurn || group.plannedManeuvers.Count > 0 || group.HasRendezvousGuidance;
                if (group.HasActiveBurn)
                    group.EndBurn();
                if (group.plannedManeuvers.Count > 0 || group.HasRendezvousGuidance)
                {
                    group.ClearManeuvers();
                    trackedManeuvers.Remove(group.GroupId);
                }
                if (hadAuto)
                {
                    mapComp.SetThrustersBurning(false);
                    PhysicsLogMessage($"[Steer] Group {group.GroupId} 手动接管：清空机动队列/引导");
                }
            }

            // ① 手动平移：方向感知直施冲量 + 扣工质
            DVector3 transDir = steering.GetTranslationWorldDir(group);
            if (transDir.sqrMagnitude > 1e-9)
            {
                // 第 3 条：主线程 scratch 复用（本方法是单组逐步调用，无重入；显式清空不依赖被调方语义）
                var slices = steeringSliceScratch;
                slices.Clear();
                mapComp.GetManualThrustAlong(transDir, group.CurrentOrbit.rotation, DefaultThrustConeCos,
                    group.burnEnabledNetworks, mapComp.armedGroupsMask, slices, out float f, out float mf);
                // [A4] 手动推力同样过包线（真空里吸气式网不出力；火箭恒 1.0 ⇒ 逐位不变）
                var steerMgr = celestialRef.Get();
                if (steerMgr != null)
                {
                    var steerSrc = GetGroupPropulsionSource(group);
                    ApplyMapThrustGates(group, steerMgr, group.CurrentOrbit.positionSystem.v,
                        group.CurrentOrbit.velocitySystem.v, steerSrc, dtSeconds, slices, ref f, ref mf);
                }
                steering.ScaleManualThrust(ref f, ref mf);
                bool burning = false;
                if (f > 0f && mf > 0f)
                {
                    double mass = GetGroupMass(group, mapComp);
                    double dv = f / Math.Max(mass, 1.0) * dtSeconds;
                    group.pendingImpulse += transDir.normalized * dv;
                    float mfTotal = 0f;
                    for (int i = 0; i < slices.Count; i++) mfTotal += slices[i].massFlow;
                    for (int i = 0; i < slices.Count; i++)
                    {
                        float share = mfTotal > 0f ? mf * (float)dtSeconds * (slices[i].massFlow / mfTotal) : 0f;
                        ConsumeGroupPropellant(group, slices[i].network, share);
                    }
                    burning = true;
                }
                mapComp.SetThrustersBurning(burning);
                steering.ActualThrust = burning ? f : 0f;
                steering.ThrustUnavailable = !burning;
                if (DebugDetailedSteering && Find.TickManager.TicksGame >= nextSteerLogTick)
                {
                    DVector3 dirN = transDir.normalized;
                    PhysicsLogMessage($"[Steer] Group {group.GroupId} 平移 dir=({dirN.x:F2},{dirN.y:F2},{dirN.z:F2}) 推力={f / 1000f:F1}kN 流率={mf:F1}kg/s rcs={mapComp.HasRcs} 实际推进={burning}");
                    nextSteerLogTick = Find.TickManager.TicksGame + 10;
                }
            }
            else
            {
                steering.ActualThrust = 0f;
                steering.ThrustUnavailable = false;
                // 清掉上一步手动平移留下的喷焰。
                mapComp.SetThrustersBurning(false);
            }

            // 手动转向先接管 SAS；松键按本次会话设置处理角速度。
            steering.ApplyManualRotation(group, dtSeconds);

            // ③ 手动 SAS：主推进轴对准目标（复用 AlignMainAxis；对准后消旋保持姿态）
            if (steering.SasKind != SasTargetKind.None)
            {
                DVector3 target = steering.GetSasTarget(group);
                if (target.sqrMagnitude > 1e-9)
                    AlignMainAxis(group, target, dtSeconds);
            }

            // 详细日志：旋转 / SAS（与平移共用节流）
            if (DebugDetailedSteering && Find.TickManager.TicksGame >= nextSteerLogTick)
            {
                if (steering.AnyRotation)
                {
                    DVector3 w = group.controlTargetValid ? group.controlTargetOmega : group.angularVelocity;
                    PhysicsLogMessage($"[Steer] Group {group.GroupId} 旋转 ω=({w.x * Mathf.Rad2Deg:F2},{w.y * Mathf.Rad2Deg:F2},{w.z * Mathf.Rad2Deg:F2})°/s 幅值={(float)w.magnitude * Mathf.Rad2Deg:F2}°/s");
                }
                if (steering.SasKind != SasTargetKind.None)
                {
                    DVector3 t = steering.GetSasTarget(group);
                    PhysicsLogMessage($"[Steer] Group {group.GroupId} SAS→{steering.SasKind} target=({t.x:F2},{t.y:F2},{t.z:F2})");
                }
                nextSteerLogTick = Find.TickManager.TicksGame + 10;
            }
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  [A7] 悬浮（定点保持）—— 主线程，紧挨操舵之后（同一套"算片 → 冲量 → 扣料"链条）
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>在悬浮的组数（**静态计数**：没有它时整条路径一次比较就返回 ⇒ "缺席即零"）。</summary>
        private static int hoverActiveCount;

        /// <summary>主线程用的引力 scratch（悬浮每步要在**并行相位之外**取一次本地场）。</summary>
        private GravityScratch hoverScratch = new();

        /// <summary>悬浮读数**按物理秒**累积（每 10 s 一行；踩过"用 tick 差当秒"的坑，见读数块注释）。</summary>
        private const double HoverLogIntervalSeconds = 10.0;

        /// <summary>
        /// **开/关悬浮（唯一入口）**：开时把**当前星下点**锁成定点（固连经纬度 + 当前高度）。
        /// 与 `SteeringController` 无关（本刀不做玩家 UI —— 船上操舵台/PFView 那条线是视觉/交互 WIP 的属地）。
        /// </summary>

        /// <summary>悬浮的切片 scratch（主线程复用；与操舵那个分开，免得两条路互相清空）。</summary>
        private List<ThrustSlice> hoverSliceScratch = new(4);

        /// <summary>
        /// 物理步首：把各 group 累积的合冲量施加到速度并清零。
        /// 圆轨 group 先退出圆轨（解析位置/速度会被覆盖）；施加后标记轨道脏。
        /// </summary>        // DevMode 逐笔对账的**每步行数上限**（2026-10-02：大批量燃烧组会把这一步刷爆 ⇒ 审计自己成了被测负载）。
        private const int BurnAuditMaxLinesPerStep = 40;
        private int burnAuditLinesThisStep;
        private bool burnAuditTruncatedThisStep;

        private void ApplyPendingImpulses(double physicsTick)
        {
            burnAuditLinesThisStep = 0;             // 审计限流（2026-10-02）：每步重置
            burnAuditTruncatedThisStep = false;
            foreach (var group in groups.Values)
            {
                if (!group.IsMovable) continue;
                if (group.pendingImpulse.sqrMagnitude <= 0.0) continue;
                // ECC-3：任何速度写入前交还物理权威；只物化当前权威解析档，清掉其它旧投影。
                // 快速门（只读布尔，不改状态）：普通物理组不调用较大的 RequirePhysics，守住点火热路径。
                if (group.IsCircularOrbit || group.transferActive || group.landed || group.hoverAnalytic)
                    group.RequirePhysics(physicsTick, "pending impulse");
                // ★ **逐步对账**（2026-09-19）：命令说这一步该给 aCmd·dt，这一行是**状态实际吃到的量**。
                //   悬案：交付端逐项验证精确（每步命令 / 工质 / 方向），但有效能量系统性少 0.34%
                //   （Δa = +8.46 km，而台架同政策全族只有 +0.9~+1.9 km）⇒ 这一步必须逐笔对。
                // ⚠ **2026-10-02 修两处仪器污染**（实测：2040 组来袭场景里这一步被刷到 54–62 ms/步，
                //   而该步真物理只有 ~7 ms ⇒ 量到的是"审计日志自己"；2000 枚弹 × 每枚 60 行 = 12 万行）：
                //   ① **只审与燃烧有关的冲量** —— 轨道保持/平移的微冲量（实测 2e-5 m/s）不进来；
                //      保留 `burnLastCmdDv > 0` 这一支 ⇒ 燃烧收尾那一步（`EndBurn` 已清 `HasActiveBurn`）仍在对账范围内。
                //   ② **每步全局行数上限** —— 否则一个 2040 枚弹的齐射正处在燃烧段时，逐组一行会再次把这一步刷爆。
                if (Prefs.DevMode && group.burnStepAuditCount < 60
                    && (group.HasActiveBurn || group.burnLastCmdDv > 0.0))
                {
                    group.burnStepAuditCount++;
                    double got = group.pendingImpulse.magnitude;
                    group.appliedDvAudit += got;   // ⚠ 先累加**再**打印（上一版打的是"加本笔之前"的值 ⇒ 我据此误判过一次 ✗）
                    if (burnAuditLinesThisStep < BurnAuditMaxLinesPerStep
                        && DiagSamplingAllowed(group.GroupId, Find.TickManager.TicksGame, groups.Count))
                    {
                        burnAuditLinesThisStep++;
                        PhysicsLogMessage($"[燃烧·对账] G{group.GroupId} 第{group.burnStepAuditCount}笔：命令={group.burnLastCmdDv:F5}｜实收={got:F5}｜差={(group.burnLastCmdDv > 1e-9 ? (got - group.burnLastCmdDv) / group.burnLastCmdDv * 100.0 : 0.0):F2}%｜**含本笔**累计实收={group.appliedDvAudit:F3} m/s");
                    }
                    else if (!burnAuditTruncatedThisStep)
                    {
                        burnAuditTruncatedThisStep = true;
                        PhysicsLogMessage($"[燃烧·对账] 本步对账行已达上限 {BurnAuditMaxLinesPerStep} 行 ⇒ 其余省略（**记账不受影响**：`appliedDvAudit` 照常累加）");
                    }
                }
                // 2026-10-28 临时探针（用户实报"交付了 Δv 但速度不动"）：只看燃烧头 10 步。
                // 判据：`|v|` 的增量必须≈`|imp|`；不相等 ⇒ 冲量在这条链上被吃/被覆盖。
                bool impulseProbe = Prefs.DevMode && group.impulseProbeSteps++ < 10
                    && (group.HasActiveBurn || group.burnLastCmdDv > 0.0);
                double vBeforeImpulse = group.CurrentOrbit.velocitySystem.magnitude;
                double impMag = group.pendingImpulse.magnitude;

                group.CurrentOrbit.velocitySystem = group.CurrentOrbit.velocitySystem + (SystemVec3)group.pendingImpulse;
                group.pendingImpulse = DVector3.zero;
                group.OrbitDirty = true;

                if (impulseProbe)
                {
                    TickLog($"[冲量落地] G{group.GroupId} |imp|={impMag:F3} |v| {vBeforeImpulse:F3} → "
                        + $"{group.CurrentOrbit.velocitySystem.magnitude:F3}（差 {group.CurrentOrbit.velocitySystem.magnitude - vBeforeImpulse:F3}）");
                }
            }
        }

        /// <summary>仅用于 FinalizeInit 的 JIT 预热：入口处返回，方法体已被完整编译。</summary>
        private static bool warmupPhysicsStep;

        /// <summary>
        /// **§5 电/热闭环**：给每个"有电/热输入"的群跑一步规则（主线程）。
        /// 成本 = O(组数) 的 bool 判断 + 有输入群的 O(1) 算术；输入来自 `RecomputeDerived` 预聚合的 float
        /// ⇒ **物理步里不遍历组件**（§0-1）。老船 `HasPowerOrHeat=false` ⇒ 整条跳过。
        /// </summary>
        // ── 动量轮 + RCS 卸载（2026-10-26 用户裁定）──
        // 口径：引擎全开时按标称推力算偏心力矩 τ，轮子吸收；连续比例卸载；工质从"贴了 rcsSupply 的罐"扣。
        // 位置：主线程、紧跟电/热步（并行物理区只读，扣料是写操作不能进并行区）。
        private const double WheelDesatSeconds = 120.0;
        private const double RcsEffectiveVe = 3000.0;

        /// <summary>B7a：每步预计算各群的实际执行器控制角冲量容量（本体系）。
        /// 轮=wheelCapacity；RCS=RCS 总推力/组件推力 × 臂 × dt；操纵面在 ComputeGroupAeroAccel 里追加。
        /// 仅 P0-1 饱和分支消费；快路径不记账。</summary>
        private void PrepareActualActuatorCapacities(double dtSeconds)
        {
            if (!(dtSeconds > 0.0)) return;
            foreach (var g in groups.Values)
            {
                if (g == null) continue;
                DVector3 wheelCap = DVector3.zero;
                DVector3 wheelEnvelope = DVector3.zero;
                var inertia = g.InertiaResult;
                DVector3 com = new(inertia.comX, inertia.comY, inertia.comZ);
                var mapComp = g.GetLinkedMapComp();
                double rcsArm = 0.0;
                double rcsFuelKg = 0.0;
                int wheelCount = 0;
                int unitCount = 0;
                int fuelGroups = 0;
                foreach (int eid in g.GetEntityIds())
                {
                    var e = GetEntityById(eid);
                    if (e == null) continue;
                    var rcsTank = FindRcsTank(e);
                    if (rcsTank != null) rcsFuelKg += rcsTank.massKg;
                    if (e.wheelCapacity > 0.0)
                    {
                        // B7c：保守标量余量（保留字段兼容/兜底合成容量）；B8：逐轮快照走精确方向余量。
                        double wheelAvailable = e.wheelCapacity - e.wheelMomentum.magnitude;
                        if (wheelAvailable > 0.0)
                            wheelCap += new DVector3(wheelAvailable, wheelAvailable, wheelAvailable);
                        wheelEnvelope += ActuatorAllocationCore.WheelAxisUpperEnvelope(e.wheelCapacity, e.wheelMomentum);
                        EnsureWheelUnitCapacity(g, wheelCount + 1);
                        g.wheelUnitEntityIds![wheelCount] = eid;
                        g.wheelUnitCapacities![wheelCount] = e.wheelCapacity;
                        g.wheelUnitMoments![wheelCount] = e.wheelMomentum;
                        wheelCount++;
                    }
                    double half = Math.Max(e.BoundsSize.x, Math.Max(e.BoundsSize.y, e.BoundsSize.z)) * 0.5;
                    if (half > rcsArm) rcsArm = half;
                    if (mapComp == null)
                    {
                        int fuelGroup = -1;
                        double entityRcsFuel = rcsTank != null ? rcsTank.massKg : 0.0;
                        // 2026-12-24：RCS = 各向同性角动量部件（忽略喷口方向）。每引擎只记
                        // 力臂大小 |part.positionShip − com|、单步最大力冲量 thrust·dt、ve、工质组。
                        for (int pi = 0; pi < e.Parts.Count; pi++)
                        {
                            var part = e.Parts[pi];
                            if (part == null || part.isDestroyed) continue;
                            var engine = part.GetComponent<Components.EngineComponentData>();
                            if (engine == null || !engine.isVectoredRcs ||
                                engine.massFlowRate <= 0f || engine.exhaustVelocity <= 0f) continue;
                            double armMeters = (part.positionShip - com).magnitude;
                            if (!(armMeters > 0.0)) continue;
                            double thrustMag = engine.exhaustVelocity * engine.massFlowRate;

                            if (fuelGroup < 0)
                            {
                                EnsureRcsFuelGroup(g, fuelGroups + 1);
                                g.rcsFuelEntityIds![fuelGroups] = eid;
                                g.rcsFuelAvailableKg![fuelGroups] = entityRcsFuel;
                                g.rcsFuelUsedKg![fuelGroups] = 0.0;
                                fuelGroup = fuelGroups;
                                fuelGroups++;
                            }
                            EnsureRcsUnit(g, unitCount + 1);
                            g.rcsUnitFuelGroup![unitCount] = fuelGroup;
                            g.rcsUnitArmMeters![unitCount] = armMeters;
                            g.rcsUnitMaxForceImpulse![unitCount] = thrustMag * dtSeconds;
                            g.rcsUnitExhaustVelocity![unitCount] = engine.exhaustVelocity;
                            g.rcsUnitUsedForceImpulse![unitCount] = 0.0;
                            unitCount++;
                        }
                    }
                }

                // RCS 标量球容量：Map 用聚合推力×臂×dt 并受总工质上限；
                // 无 Map 用一次各向同性分配（效率 arm·ve 从高到低）求当前工质/引擎上限下的最大角冲量，
                // 随后清零账本供本步实际分配使用。
                double rcsIsotropicCapacity = 0.0;
                if (mapComp != null)
                {
                    if (mapComp.RcsTotalThrust > 0f && rcsArm > 0.0)
                    {
                        double thrustCap = mapComp.RcsTotalThrust * rcsArm * dtSeconds;
                        double fuelCap = rcsFuelKg * RcsEffectiveVe * rcsArm;
                        rcsIsotropicCapacity = thrustCap < fuelCap ? thrustCap : fuelCap;
                    }
                }
                else if (unitCount > 0)
                {
                    double totalUpper = 0.0;
                    for (int i = 0; i < unitCount; i++)
                        totalUpper += g.rcsUnitArmMeters![i] * g.rcsUnitMaxForceImpulse![i];
                    if (totalUpper > 0.0)
                    {
                        DVector3 capVec = ActuatorAllocationCore.AllocateRcsIsotropic(
                            new DVector3(totalUpper, 0.0, 0.0), unitCount,
                            g.rcsUnitArmMeters!, g.rcsUnitMaxForceImpulse!,
                            g.rcsUnitExhaustVelocity!, g.rcsUnitFuelGroup!,
                            g.rcsFuelAvailableKg!, g.rcsFuelUsedKg!, g.rcsUnitUsedForceImpulse!);
                        rcsIsotropicCapacity = capVec.magnitude;
                    }
                    for (int i = 0; i < unitCount; i++) g.rcsUnitUsedForceImpulse![i] = 0.0;
                    for (int i = 0; i < fuelGroups; i++) g.rcsFuelUsedKg![i] = 0.0;
                }

                for (int i = 0; i < wheelCount; i++) g.wheelUnitAllocated![i] = DVector3.zero;
                g.wheelUnitCount = wheelCount;
                g.rcsUnitCount = unitCount;
                g.rcsFuelGroupCount = fuelGroups;
                g.wheelImpulseCapacityBody = wheelCap;
                // 兼容读数：旧逐轴向量字段按标量填满；实际门控走 rcsIsotropicImpulseCapacity 球容量。
                g.rcsImpulseCapacityBody = new DVector3(rcsIsotropicCapacity, rcsIsotropicCapacity,
                    rcsIsotropicCapacity);
                g.rcsIsotropicImpulseCapacity = rcsIsotropicCapacity;
                g.rcsArmMeters = rcsArm;
                // 饱和闸门的盒 = 轮方向包络（RCS 球另行传入）；操纵面 cap*dt 在气动评估时叠加。
                g.actualActuatorImpulseCapacityBody = wheelEnvelope;
                g.pendingWheelImpulseBody = DVector3.zero;
                g.pendingRcsImpulseBody = DVector3.zero;
            }
        }

        private static void EnsureWheelUnitCapacity(SpaceEntityGroup g, int needed)
        {
            if (g.wheelUnitEntityIds != null && g.wheelUnitEntityIds.Length >= needed) return;
            int cap = Math.Max(needed, g.wheelUnitEntityIds == null ? 4 : g.wheelUnitEntityIds.Length * 2);
            Array.Resize(ref g.wheelUnitEntityIds, cap);
            Array.Resize(ref g.wheelUnitCapacities, cap);
            Array.Resize(ref g.wheelUnitMoments, cap);
            Array.Resize(ref g.wheelUnitAllocated, cap);
        }

        private static void EnsureRcsUnit(SpaceEntityGroup g, int needed)
        {
            if (g.rcsUnitArmMeters != null && g.rcsUnitArmMeters.Length >= needed) return;
            int cap = Math.Max(needed, g.rcsUnitArmMeters == null ? 4 : g.rcsUnitArmMeters.Length * 2);
            Array.Resize(ref g.rcsUnitFuelGroup, cap);
            Array.Resize(ref g.rcsUnitArmMeters, cap);
            Array.Resize(ref g.rcsUnitMaxForceImpulse, cap);
            Array.Resize(ref g.rcsUnitExhaustVelocity, cap);
            Array.Resize(ref g.rcsUnitUsedForceImpulse, cap);
        }

        private static void EnsureRcsFuelGroup(SpaceEntityGroup g, int needed)
        {
            if (g.rcsFuelEntityIds != null && g.rcsFuelEntityIds.Length >= needed) return;
            int cap = Math.Max(needed, g.rcsFuelEntityIds == null ? 4 : g.rcsFuelEntityIds.Length * 2);
            Array.Resize(ref g.rcsFuelEntityIds, cap);
            Array.Resize(ref g.rcsFuelAvailableKg, cap);
            Array.Resize(ref g.rcsFuelUsedKg, cap);
        }

        /// <summary>B7c：并行区结束后主线程落账——轮动量（反向、容量）与 RCS 工质。</summary>
        private void ApplyActualControlAllocations()
        {
            foreach (var g in groups.Values)
            {
                if (g == null) continue;
                DVector3 wheel = g.pendingWheelImpulseBody;
                DVector3 rcs = g.pendingRcsImpulseBody;
                g.pendingWheelImpulseBody = DVector3.zero;
                g.pendingRcsImpulseBody = DVector3.zero;

                if (g.wheelUnitCount > 0)
                {
                    // B8：逐轮落账（与并行区精确方向分配同一组快照/结果）。
                    bool any = g.WheelHasMomentum;
                    bool changed = false;
                    for (int i = 0; i < g.wheelUnitCount; i++)
                    {
                        DVector3 delta = g.wheelUnitAllocated![i];
                        g.wheelUnitAllocated[i] = DVector3.zero;
                        if (delta.sqrMagnitude <= 0.0) continue;
                        changed = true;
                        var e = GetEntityById(g.wheelUnitEntityIds![i]);
                        if (e == null) continue;
                        e.wheelMomentum -= delta;
                        if (e.wheelMomentum.magnitude > e.wheelCapacity)
                            e.wheelMomentum = e.wheelMomentum.normalized * e.wheelCapacity;
                        if (e.wheelMomentum.sqrMagnitude > 1e-12) any = true;
                    }
                    if (changed) g.WheelHasMomentum = any;
                }
                else if (wheel.sqrMagnitude > 0.0)
                {
                    double totalCap = 0.0;
                    foreach (int eid in g.GetEntityIds())
                    {
                        var e = GetEntityById(eid);
                        if (e != null && e.wheelCapacity > 0.0) totalCap += e.wheelCapacity;
                    }
                    if (totalCap > 0.0)
                    {
                        bool any = g.WheelHasMomentum;
                        foreach (int eid in g.GetEntityIds())
                        {
                            var e = GetEntityById(eid);
                            if (e == null || e.wheelCapacity <= 0.0) continue;
                            double share = e.wheelCapacity / totalCap;
                            DVector3 delta = wheel * share;
                            e.wheelMomentum -= delta;
                            if (e.wheelMomentum.magnitude > e.wheelCapacity)
                                e.wheelMomentum = e.wheelMomentum.normalized * e.wheelCapacity;
                            if (e.wheelMomentum.sqrMagnitude > 1e-12) any = true;
                        }
                        g.WheelHasMomentum = any;
                    }
                }

                if (g.rcsFuelGroupCount > 0)
                {
                    // B8：按工质组（实体）精确扣料；喷口分配已按组预算限制。
                    for (int i = 0; i < g.rcsFuelGroupCount; i++)
                    {
                        double kg = g.rcsFuelUsedKg![i];
                        g.rcsFuelUsedKg[i] = 0.0;
                        if (!(kg > 0.0)) continue;
                        var e = GetEntityById(g.rcsFuelEntityIds![i]);
                        if (e == null) continue;
                        var tank = FindRcsTank(e);
                        if (tank != null) ConsumeRcs(e, tank, kg);
                    }
                }
                else if (rcs.sqrMagnitude > 0.0)
                {
                    double arm = Math.Max(g.rcsArmMeters, 0.5);
                    double fuelKg = rcs.magnitude / (RcsEffectiveVe * arm);
                    double remaining = fuelKg;
                    foreach (int eid in g.GetEntityIds())
                    {
                        if (!(remaining > 0.0)) break;
                        var e = GetEntityById(eid);
                        if (e == null) continue;
                        var tank = FindRcsTank(e);
                        if (tank == null) continue;
                        double take = Math.Min(remaining, tank.massKg);
                        if (take > 0.0)
                        {
                            ConsumeRcs(e, tank, take);
                            remaining -= take;
                        }
                    }
                }
            }
        }

        internal void StepAllGroupsWheel(float dt)
        {
            if (dt <= 0f) return;
            foreach (var g in groups.Values)
            {
                if (g == null || !g.IsActive) continue;
                g.externalTorqueBody = DVector3.zero;   // P0-1：每步重算；无燃烧/无轮=0
                if (!g.HasActiveBurn && !g.WheelHasMomentum) continue;

                var inertia = g.InertiaResult;
                DVector3 com = new(inertia.comX, inertia.comY, inertia.comZ);
                bool any = false;
                // 坎星魔法动量轮（2026-10-27）：开 ⇒ 引擎力矩**不进轮子**；其余（卸载/扣料）照旧。
                bool kerbinMagic = PioneerFrameworkLiteMod.Settings?.kerbinMagicWheel ?? false;
                foreach (int eid in g.GetEntityIds())
                {
                    var e = GetEntityById(eid);
                    if (e == null) continue;

                    DVector3 tau = g.HasActiveBurn ? e.GetEngineTorqueAboutCom(com, out _) : DVector3.zero;
                    if (g.HasActiveBurn)
                    {
                        // P0-1：轮吸收后的残余才进船体外部力矩（避免与轮账本重复计账）；
                        // 无轮 / kerbinMagic（引擎矩不进轮）⇒ 全矩进闭环。
                        DVector3 residual = (kerbinMagic || e.wheelCapacity <= 0.0)
                            ? tau
                            : WheelDesaturationCore.UnabsorbedTorque(tau, e.wheelMomentum, e.wheelCapacity, dt);
                        g.externalTorqueBody += residual;
                    }

                    if (e.wheelCapacity <= 0.0) continue;
                    var tank = FindRcsTank(e);
                    double arm = Math.Max(e.BoundsSize.x, Math.Max(e.BoundsSize.y, e.BoundsSize.z)) * 0.5;
                    if (arm <= 0.0) arm = 0.5;

                    DVector3 tauForWheel = (g.HasActiveBurn && !kerbinMagic) ? tau : DVector3.zero;
                    var o = WheelDesaturationCore.Step(new WheelDesaturationCore.Inputs(
                        dt, tauForWheel, e.wheelMomentum, e.wheelCapacity, WheelDesatSeconds,
                        RcsEffectiveVe, arm, tank?.rcsEfficiency ?? 0f, tank?.massKg ?? 0.0));

                    e.wheelMomentum = o.Momentum;
                    if (o.FuelKg > 0.0 && tank != null) ConsumeRcs(e, tank, o.FuelKg);
                    if (o.Momentum.sqrMagnitude > 1e-12) any = true;
                }
                g.WheelHasMomentum = any;
            }
        }

        private static Components.PropellantTankComponentData? FindRcsTank(SpaceEntity e)
        {
            for (int i = 0; i < e.Parts.Count; i++)
            {
                var p = e.Parts[i];
                if (p == null || p.isDestroyed) continue;
                var t = p.GetComponent<Components.PropellantTankComponentData>();
                if (t != null && t.rcsSupply && !t.leaked && t.massKg > 0.0) return t;
            }
            return null;
        }

        /// <summary>扣 RCS 工质：罐镜像 + 对应推进池（O(1)，不走通用供油计划）。</summary>
        private static void ConsumeRcs(SpaceEntity e, Components.PropellantTankComponentData tank, double kg)
        {
            if (kg <= 0.0) return;
            double take = Math.Min(kg, tank.massKg);
            tank.massKg -= take;
            var def = DefDatabase<PropellantDef>.GetNamedSilentFail(tank.propellantDefName);
            if (def != null)
            {
                for (int i = 0; i < e.propulsion.Count; i++)
                {
                    if (e.propulsion[i].propellant == def)
                    {
                        e.propulsion[i].mass = (float)Math.Max(0.0, e.propulsion[i].mass - take);
                        break;
                    }
                }
            }
            e.InvalidatePropulsion();
        }

        // ── 自动抛级计划（2026-10-27 地表发射演示）──
        // internal（非 public）：仅为 `PioneerFramework.Tests` 可见（AssemblyInfo 已有 InternalsVisibleTo），
        // 供自动抛级开关/读档重建的判据直接读计划表；不进公开 API，运行时零成本。
        internal sealed class AutoStagePlan
        {
            public int GroupId;
            public double SecondsToStage;   // 时间模式（>0）
            public double FuelFraction;      // 燃料模式（>0）：当前级池 ≤ 容量×该比例 ⇒ 抛
            public double MinSeconds;        // 燃料模式的最小燃烧时间
            public double Elapsed;
            public int StagesLeft;
            public double LogAccum;

            /// <summary>探针：前几次抛级判据评估打日志用（2026-10-28，临时）。</summary>
            public int ProbeSteps;
        }


        /// <summary>
        /// **落地船的纯解析档**（2026-10-28 用户裁定）：落地后固连坐标不变，
        /// 每步只需按天体自转把固连点解析成 ECI 位置/速度。
        /// 成本 = O(落地船数) × (2 次三角函数 + 2 次乘)；**不积分、不查重力场、不做碰撞**。
        /// </summary>
        private void StepLandedGroups(CelestialBodyManager mgr, double physicsTick)
        {
            if (mgr == null) return;
            foreach (var kv in groups)
            {
                var g = kv.Value;
                if (g == null || !g.landed || !g.IsActive) continue;
                double omega = Launch.GetSurfaceState.RotationOmega(mgr, g.CelestialBodyId);
                var fixedPos = new DVector3(g.landedFixedX, g.landedFixedY, g.landedFixedZ);
                DVector3 pos = SurfaceFrame.FixedToEci(fixedPos, omega, physicsTick);
                DVector3 vel = SurfaceFrame.SurfaceVelocity(pos, omega);
                g.CurrentOrbit.positionSystem = (SystemVec3)pos;
                g.CurrentOrbit.velocitySystem = (SystemVec3)vel;
                g.OrbitDirty = true;
            }
        }

        /// <summary>
        /// **安全接地 ⇒ 进入 Landed（解析档）**（2026-10-28 用户裁定，替代原来的"落地即销毁"）。
        /// 记录**固连坐标**（自转系里不变），清掉燃烧/角速度，并给碰撞豁免（它已经在面上）。
        /// </summary>
        private void LandGroup(SpaceEntityGroup group, double physicsTick)
        {
            if (group == null) return;
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (mgr == null) return;
            double omega = Launch.GetSurfaceState.RotationOmega(mgr, group.CelestialBodyId);

            DVector3 fixedPos = SurfaceFrame.EciToFixed(group.positionBody, omega, physicsTick);
            group.landed = true;
            group.landedFixedX = fixedPos.x;
            group.landedFixedY = fixedPos.y;
            group.landedFixedZ = fixedPos.z;

            group.EndBurn();
            group.angularVelocity = DVector3.zero;
            group.exemptPlanetCollision = true;
            group.OrbitDirty = true;
        }

        private void StepAllGroupsPowerThermal(float dtSeconds)
        {
            foreach (var group in groups.Values)
            {
                if (!group.powerThermal.HasPowerOrHeat) continue;
                group.StepPowerThermal(group.BuildPowerInputs(dtSeconds));
            }
        }

        protected virtual void UpdateAllMovements(TimeScaleManager timeScaleManager)
            => UpdateAllMovements(timeScaleManager, timeScaleManager?.CurrentPhysicsStep);

        /// <summary>B（2026-11-02）：船步用**显式区间**跑。天体事务先提交，时钟的 activeStep 已清空；
        /// 这里用提交前捕获的 `PhysicsStep` 提供 dt/子步/tick，不再依赖 `timeScaleManager.CurrentPhysicsStep`。</summary>
        private void UpdateAllMovements(TimeScaleManager timeScaleManager, PhysicsStep? step)
        {
            if (warmupPhysicsStep) return;   // JIT 预热调用：编译完方法体即返回，不碰状态
            // ★ 2026-10-01 第三轮：**从函数第一行起**计时（此前只圈 `ApplySteering` 之后 ⇒
            //   `dt/physicsTick` 与 `celestialRef.Get()` 这段"未计时头"不在任何阶段里 —— 实测有一条
            //   3.16 ms 的步（t=27782，燃烧中）五段合计只有 78 µs，时间就落在这类缝里）。
            long phSteer = PerfProbe.PhaseClockStart();
            double dtSeconds = step?.Duration ?? UPDATE_INTERVAL_TICKS;
            int subSteps = step?.SubSteps ?? 1;
            double physicsTick = step?.EndTick ?? (timeScaleManager?.GetPhysicsTick() ?? Find.TickManager.TicksGame);
            double physicsStartTick = step?.StartTick ?? physicsTick;
            
            var celestialMgr = celestialRef.Get();
            if (celestialMgr == null) return;

            // ── **Landed = 纯解析档**（2026-10-28 用户裁定："Landed 状态下纯解析节约性能"）──
            // 落地船的固连坐标不变 ⇒ 每步只按自转解析出 ECI 位置/速度（O(落地船数)，两次三角+一次乘），
            // 不进积分、不燃烧、不参与碰撞（`ComputeGroupPhysics` 与 `CheckPlanetCollision` 都早退）。
            StepLandedGroups(celestialMgr, physicsTick);

            // ── 手动操舵（每物理步）：平移/旋转/SAS 输入应用 + 输入打断清队列（D10）──
            // ★ 2026-10-01：五个阶段各自圈时（`PerfProbe.PhaseClock*`）⇒ 步尖峰那行能直接指认"是哪一段贵"
            ApplySteering(dtSeconds, celestialMgr, physicsStartTick);
            PerfProbe.PhaseClockEnd(PerfProbe.PhaseSteer, phSteer);

            // ── [A8] 解析搬运：每步记账（`m·dv/ve`，与悬浮解析档同一个消耗口）+ 到达清单 ──
            long phTransfer = PerfProbe.PhaseClockStart();
            ApplyAnalyticTransfer(dtSeconds, physicsTick, celestialMgr);
            PerfProbe.PhaseClockEnd(PerfProbe.PhaseAnalyticTransfer, phTransfer);

            // ── [A7] 悬浮控制（每物理步，主线程）：定点误差 → 全矢量推力 → 冲量 + 扣料 ──
            //    放这里与操舵同相：冲量进 `pendingImpulse` ⇒ 下一行的 `ApplyPendingImpulses` 本步立即生效。
            long phHover = PerfProbe.PhaseClockStart();
            ApplyHover(dtSeconds, physicsTick, celestialMgr);
            PerfProbe.PhaseClockEnd(PerfProbe.PhaseHover, phHover);

            // ── 物理步首：统一施加上一步累积的合冲量（burn/碰撞动量交换/爆炸/手动 ΔV），
            //    然后清零。并行区此后只累积新冲量，不直接改速度。──
            long phImpulse = PerfProbe.PhaseClockStart();
            ApplyPendingImpulses(physicsStartTick);
            PerfProbe.PhaseClockEnd(PerfProbe.PhaseImpulse, phImpulse);

            // ── §5 电/热闭环（2026-10-22 步 4/5）：每物理步、每群一次，**只读派生缓存** ──
            // 成本：O(组数) 的 bool 判断 + 有电/热的群各一次 O(1) 分配算术；**不遍历组件**（§0-1 红线）。
            // 老船（无反应堆/电池/产热件）`HasPowerOrHeat=false` ⇒ 整条跳过。
            // ⚠ 本批只出系数，**消费端接线另批**（推进要动 Δv 记账口径，需裁定；见交接 §4）。
            StepAllGroupsPowerThermal((float)dtSeconds);
            // 动量轮 + RCS 卸载（2026-10-26）：紧跟电/热步，主线程写、并行区只读。
            StepAllGroupsWheel((float)dtSeconds);
            // B7a：P0-1 饱和分支的实际执行器角冲量容量（轮/RCS；操纵面在气动评估里加）。
            PrepareActualActuatorCapacities(dtSeconds);
            // 自动抛级（2026-10-27 地表发射演示）：主线程、按时间阈值抛级并给下一级点火。
            StepAutoStagePlans(dtSeconds);
            // 2026-12-25 惰性气动：先采样本步大气上下文（无介质 ⇒ 不建/不维护表、并行区不进气动热路径）。
            PrepareAeroContextPlan(celestialMgr, physicsStartTick);
            // B1：单 part T2 气动表的按几何版本重烘（主线程；只对 useAeroTable 且本步在大气介质内的组）。
            PrepareGroupAeroTables();
            // 2026-12-24/25：主线程预判本步哪些组属于 T2 大气气动组（供时间尺度精度限制 / P0-1 fast-path 判定）。
            PrepareAeroPrecisionPlan();
            // B2b1：操纵面实际偏转按通道速率限速（主线程；命令由 ApplySteering 写入）。
            // B6b-2：子步组在 ComputeGroupPhysics 的子步循环内按 subDt 推进，这里跳过。
            StepFlightControl(dtSeconds);

            // PERF-5：小规模回退顺序——预分配数组存结果，编组数低于阈值走顺序循环，避免并发容器分配
            long phPhysics = PerfProbe.PhaseClockStart();
            var movableGroups = movableGroupsScratch;
            movableGroups.Clear();
            foreach (var group in groups.Values)
            {
                if (group.IsMovable && group.physicsBirthTick <= physicsStartTick)
                {
                    group.physicsRenderPreviousPosition = group.CurrentOrbit.positionSystem.v;
                    group.physicsRenderPreviousTick = physicsStartTick;
                    movableGroups.Add(group);
                }
            }

            if (physicsResultsScratch.Length < movableGroups.Count)
            {
                // 扩容留余量（翻倍）：组数持续增长时避免每步重新分配
                // （2026-09-10 探针实测：按精确尺寸扩容会在弹群解离/场景加船的步骤上反复重分配）
                int cap = Math.Max(movableGroups.Count, physicsResultsScratch.Length * 2);
                physicsResultsScratch = new GroupPhysicsResult[cap];
            }
            var physicsResults = physicsResultsScratch;
            EnsureGravityScratchCapacity(movableGroups.Count);

            // 探针（第 2 条）：容器身份稳定（确在复用）+ 复用数组尾部陈旧槽统计（下方按 Count 上界跳过）
            if (PerfProbe.Enabled) PerfProbe.StepScratch(movableGroups, physicsResults, movableGroups.Count);

            // ── R2 修复（2026-09-26 实测抓到崩溃）：**切片 scratch 的会计搬出并行区** ────────────
            // 原来这两个探针调用在 `ComputeGroupPhysics` 里（= 工作线程上）：
            //   · `SliceBuffer` 写**两个静态 Dictionary**（`sliceBufferByGroup` / `sliceGroupByBuffer`）
            //     ⇒ 多线程并发 `set_Item` ⇒ `Dictionary.TryInsert` 内部状态被破坏。
            //     **实测（23:50 会话）**：一次 `AggregateException` 裹 14+ 条内层异常
            //     （`InvalidOperationException` 非并发集合被并发改 + `IndexOutOfRangeException`），栈名确凿：
            //       `Dictionary.set_Item ← PerfProbe.SliceBuffer ← ComputeGroupPhysics ← Parallel.ForWorker`
            //   · **后果不是"探针记不准"，是"那一步没算"**：异常穿出 `Parallel.For` 与 `UpdateAllMovements`
            //     ⇒ **整个物理步被放弃**（RimWorld 打一行 AggregateException 就往下走）。
            // 修法：这两条判的是"group→buffer 映射"的**不变式**，与并行无关 ⇒ 放到**进并行区之前**、
            //   单线程扫一遍（失败发生在破坏之前，且不再走多线程）。
            // ⚠ **放在这里而不是主线程结果循环**：这里有**两分支**（≥32 走 `Parallel.For`、<32 走顺序循环），
            //   而探针在改前是**两条分支都会调**的 ⇒ 只有放在分支之前，两组组数档的 `SliceBufferChecks`
            //   增量才都与改前**逐位相同**（否则 <32 档的计数会凭空消失，把"燃烧路径走过的证据"读没了）。
            // ⚠ 语义等价：探针只比**引用身份**、不看内容 ⇒ 挪到 `activeSlices.Clear()` 之前无差别。
            if (PerfProbe.Enabled)
            {
                for (int pi = 0; pi < movableGroups.Count; pi++)
                {
                    var pg = movableGroups[pi];
                    if (pg.HasActiveBurn) PerfProbe.SliceBuffer(pg, pg.thrustSliceScratch);
                }
            }

            // ── R1 修复（批 0-4 的 ≥32 组验收场景当场抓到，2026-09-26）────────────────────
            // 并行体内会首次触碰 `CelestialBodyManager.systemMembersCache`（空字典）：
            //   ComputeGroupPhysics → ComputeGroupFieldAccelJerk → CollectSystemSources → GetSystemMembers
            // ⇒ 32+ 个线程**同时**对同一个普通 `Dictionary` 做 `set_Item` ⇒ `TryInsert` 内部越界
            //   （桶链被破坏）。实测栈（Player.log 277 次）：
            //     IndexOutOfRangeException at Dictionary.TryInsert ← GetSystemMembers ← CollectSystemSources
            //     ← ComputeGroupFieldAccelJerk ← ComputeGroupPhysics ← <UpdateAllMovements>b__0 ← Parallel.ForWorker
            // **后果不只是抛异常**：那几次迭代的 `physicsResults[i]` 没被赋值 ⇒ 该步结果被丢弃
            //   ⇒ 那些组的 `CurrentOrbit.position` **少更新一步**（实测表现 = 可复现性验收第 1 轮指纹不同）。
            // ⇒ 形态 B（预暖）：**进并行区之前、单线程**把成员表算好。这同时把 `EnsureInitialized`
            //   的惰性初始化也拉到主线程（否则两个线程可能同时初次初始化，那是同一个病的另一种发作）。
            // ⚠ 这里刻意**不加"已预暖集合"**：缓存由 `EnsureInitialized` 清（读档 PostLoadInit 会走到），
            //   再维护一个集合就多出一个"它清了、我没清"的失效点 —— 正是本库吃过的那种漏同步。
            //   代价只是每组一次 O(1) 字典查（缓存命中路径），量级远低于阈值。
            // （`celestialMgr` 在本方法开头已 `if (celestialMgr == null) return;` 收窄为非空 ⇒
            //   这里**不要再写一次空判断**：多余的空判断会把编译器对下方既有调用点的流分析搅乱，
            //   实测多出 3 条 CS8604/CS8602 —— 新增警告必须是 0。）
            if (movableGroups.Count >= PARALLEL_PHYSICS_MIN_GROUPS)
            {
                for (int i = 0; i < movableGroups.Count; i++)
                {
                    int prewarmBodyId = movableGroups[i].CelestialBodyId;
                    if (prewarmBodyId >= 0) celestialMgr.GetSystemMembers(prewarmBodyId);
                }
            }

            // [A3] 进气工质 Def 的**一次解析**（`DefDatabase` 查询只在主线程做；并行区只读静态缓存）。
            // 放在这里与上面同一条理由："进并行区之前、单线程"的那一段。
            // 只在"活大气 且 确有带进气道的组"时才查 —— 两者任一不成立 ⇒ 整条进气路径缺席，不必解析。
            if (AtmosphereModel.AnyAtmosphereActive && IntakeAirDef == null)
            {
                for (int i = 0; i < movableGroups.Count; i++)
                {
                    if (GetGroupIntakeArea(movableGroups[i]) <= 0.0) continue;
                    _ = IntakeAirDef;
                    break;
                }
            }

            // ── S-a（2026-09-27）：**引力源表预取**（主线程、进并行区之前）────────────────
            // 原来 `CollectSystemSources` 每群每步各建一次（N 遍"查成员 + 走父链 + 命中判定 + 构造入列"）；
            // 实测"建表段"占引力场段 **80%** ⇒ 这里按**系统**只建一次，相位里只拷贝（详见管理器的说明）。
            // ⚠ N ≥ 2 才划算（N=1 时"预取 + 拷贝"两次字典操作 ≥ 原来一次收集）⇒ 按组数门控。
            // ⚠ 必须在**相位之外**（`ParallelPhysicsInProgress` 仍为 false）：否则就变成"相位里写共享态"，
            //   会被 G1 守卫当场判红 —— 那正是它该抓的形态。
            if (movableGroups.Count >= 2)
            {
                for (int i = 0; i < movableGroups.Count; i++)
                {
                    int preBodyId = movableGroups[i].CelestialBodyId;
                    if (preBodyId >= 0) celestialMgr.PrefetchSystemSources(preBodyId, physicsStartTick);
                }
            }

            // SOI 偏移表：每 tick 每帧根一次，组内判据只做加法。
            for (int i = 0; i < movableGroups.Count; i++)
            {
                int root = celestialMgr.GetReferenceFrameId(movableGroups[i].CelestialBodyId);
                if (root >= 0) celestialMgr.PrefetchSoiOffsets(root, physicsStartTick);
            }

            if (movableGroups.Count < PARALLEL_PHYSICS_MIN_GROUPS)
            {
                for (int i = 0; i < movableGroups.Count; i++)
                    physicsResults[i] = ComputeGroupPhysics(movableGroups[i], dtSeconds, physicsTick, celestialMgr, GetGravityScratch(i), subSteps, physicsStartTick);
            }
            else
            {
                ParallelPhysicsInProgress = true;
                try
                {
                    Parallel.For(0, movableGroups.Count, i =>
                    {
                        physicsResults[i] = ComputeGroupPhysics(movableGroups[i], dtSeconds, physicsTick, celestialMgr, GetGravityScratch(i), subSteps, physicsStartTick);
                    });
                }
                finally
                {
                    ParallelPhysicsInProgress = false;   // try/finally：并行体抛异常时也不能把相位留在 true
                }
            }
            PerfProbe.PhaseClockEnd(PerfProbe.PhaseGroupPhysics, phPhysics);
            // 2026-12-24 E_model + 手动/SAS 目标级 Exit / 姿态 ECC 残差入账（主线程；正常步早退）。
            ProcessAeroExpectations(dtSeconds, physicsTick, movableGroups);
            // B7c：主线程落账（轮动量/RCS 工质）；并行区只产生 pending 与环境读取。
            ApplyActualControlAllocations();

            // ★ 主循环应用段（含燃烧诊断/日志、工质账、EndBurn、计划节点处理）：单独圈起来 ——
            //   这条路上有 **大量日志**（`[燃烧·对账]`/`[燃烧·诊断]`），是"步尖峰"的头号嫌疑之一。
            long phApply = PerfProbe.PhaseClockStart();
            var groupsToCheck = groupsToCheckScratch;
            if (PerfProbe.Enabled) PerfProbe.GroupsToCheckLeftover(groupsToCheck.Count); // 探针：上一步遗留项（应被清空）
            groupsToCheck.Clear();

            // 只遍历本步有效的前 Count 项：复用数组时尾部仍是上一步的结果，不得参与本步
            // ── R3（2026-09-26）：**节流判据每步只判一次** ─────────────────────────────
            // 原判据写在下面的**每组循环里** ⇒ 第一个燃烧组把 `BurnDiagNextTick` 推到 +10 s，
            // 同一步里后面的组读到新值就**全被跳过**。实测（64 组全烧）：每 10 s 窗口**只有 1 个组**
            // 被诊断（赢的是迭代序第一个），其余 63 个一声不响 ⇒ 这套"用来发现燃烧异常"的仪器
            // **自己丢掉了 98.4% 的样本**。
            // ⚠⚠ **这一条不是竞态、是逻辑错**：光把它挪到主线程**不解决问题**（第一组照样推走它）
            //   —— 是我先把判据升成"每个燃烧组都被诊断到"才当场发现搬了个空。
            //   正解 = 把"到点了"这个**决定提到循环之外、每步只算一次**，本步**每个**燃烧组都诊断。
            bool burnDiagDue = physicsTick >= BurnDiagNextTick;
            if (burnDiagDue) BurnDiagNextTick = physicsTick + 10.0;

            long apBurn = PerfProbe.ApplySubClockStart();   // apply 细分①：燃烧/工质/诊断日志（2026-10-01 第二轮）
            for (int ri = 0; ri < movableGroups.Count; ri++)
            {
                var result = physicsResults[ri];
                if (!groups.TryGetValue(result.GroupId, out var group)) continue;

                // ECC-2：解析悬浮退出意图只在这里提交（并行区只写 result，不改持久档位、不写日志）。
                if (result.HoverAnalyticExitIntent)
                    CommitHoverAnalyticExit(group, result.HoverAnalyticExitReason);

                // §5（用户 2026-10-26 裁定：欠电 ⇒ 拒绝点火）：本步推进拿不到全额电力 ⇒
                // 直接熄火（**主线程唯一写点**；与"工质尽"的 EndBurn 同一条退场路径）。
                // 并行区只置 `BurnStarvedNoPower` 标记（不碰 group 状态）。
                if (result.BurnStarvedNoPower)
                {
                    group.powerThermal.BurnEndedByPower = true;
                    group.EndBurn();
                }

                // R3+R4：诊断块在**主线程**跑（并行体不再碰静态节流与日志）；"到点了"由上面
                // **每步一次**的决定给出 ⇒ 本步**所有**燃烧组都轮到（不再只轮到第一个）。
                // ⚠ 用 `group.HasActiveBurn`（不是 `result.HasActiveBurn`）：与并行体当时判的是**同一份字段**，
                //   而此时主循环还没执行下面的 `EndBurn()` ⇒ 与改前的进入条件逐位一致。
                long apBd = PerfProbe.ApplySubClockStart();   // 块①a：燃烧诊断 + DiagLines 日志
                if (burnDiagDue && group.HasActiveBurn)
                    RunBurnDiagnostics(group, celestialMgr, physicsTick);

                // ── R2（同批）：`SliceAlias` 搬到这里判 ──
                // 判据语义不变：**本步快照必须指回本组自己的 scratch**（否则并行区里被别的组改写过）。
                // 改前它在并行体内用局部量比（恒真，只能抓"赋值被覆盖"）；现在直接比**快照**与 scratch，
                // 比改前更能说明问题，且判的是同一件事。只在有快照时判（与改前的 `burnDv > 0` 同门槛）。
                if (PerfProbe.Enabled && result.ActiveSlices != null)
                    PerfProbe.SliceAlias(ReferenceEquals(result.ActiveSlices, group.thrustSliceScratch),
                        "G" + group.GroupId);

                // R4：并行体只把罕见事件读数挂在这里 ⇒ **主线程**统一打（顺序 = 组序，稳定）。
                if (result.DiagLines != null)
                {
                    for (int di = 0; di < result.DiagLines.Count; di++) PhysicsLogMessage(result.DiagLines[di]);
                }
                PerfProbe.ApplySubClockEnd(PerfProbe.ApplySubBurnDiag, apBd);

                long apBf = PerfProbe.ApplySubClockStart();   // 块①b：工质账 + EndBurn + 收工结算
                bool burnEndedThisStep = false;

                // ── [A3] 进气充填入账（主线程唯一写点；与"扣料"同在块①b，同相）──
                // 前提量在并行区算好（`IntakeFillKg`）⇒ 这里只做写入，不查大气。
                if (result.IntakeFillKg > 0.0)
                    ApplyGroupIntakeFill(group, result.IntakeFillKg);

                if (result.HasActiveBurn)
                {
                    // 多网络按切片流率比例分配消耗并扣各自工质；全部网络工质尽 → 燃烧终止
                    float totalConsumed = 0f;
                    var slices = result.ActiveSlices;
                    int activeCount = slices != null ? slices.Count : 0;
                    int exhaustedCount = 0;
                    // slices != null 并入判据（activeCount > 0 本就蕴含它）⇒ 块内 `slices` 被编译器收窄，免 `!`
                    if (slices != null && activeCount > 0)
                    {
                        float mfTotal = 0f;
                        for (int i = 0; i < activeCount; i++)
                            mfTotal += slices[i].massFlow;
                        // ★ 执行器**实际所用**网络的 ΣF·dt 与 Σṁ·dt ⇒ 真实 ve = ΣF/Σṁ 的唯一来源。
                        //   ⚠ 用"全部网络合并"的 `EffectiveVe` 会**白送 Δv 假警报**：2026-09-19 实测
                        //   过推档船（主网 ve=4000/ṁ=140 + RCS 网 ve=1500/ṁ=20）= 合并 ve 3687.5，
                        //   而一次只烧主网 ⇒ 808.5 施加 vs "749.6 的质量口径" 被误读成"白送 58 m/s"。
                        double fSum = 0.0, mfSum = 0.0;
                        for (int i = 0; i < activeCount; i++)
                        {
                            fSum += slices[i].thrust * dtSeconds;
                            mfSum += slices[i].massFlow * dtSeconds;
                        }
                        group.burnThrustDt += fSum;
                        group.burnFlowDt += mfSum;
                        for (int i = 0; i < activeCount; i++)
                        {
                            var slice = slices[i];
                            float share = mfTotal > 0f ? (float)result.PropellantConsumed * (slice.massFlow / mfTotal) : 0f;
                            float actual = ConsumeGroupPropellant(group, slice.network, share);
                            totalConsumed += actual;

                            // 2026-10-28 临时探针（用户实报"只有第一级能用"）：**三本账同框**——
                            // 推进网络的池 / 罐件之和 / 群质量。抛级判据读的是第一本，零件化后权威是第二本。
                            if (Prefs.DevMode && group.impulseProbeSteps <= 10 && slice.network.propellant != null)
                            {
                                var srcDbg = GetGroupPropulsionSource(group);
                                double pool = srcDbg?.GetPropellantMass(slice.network.propellant) ?? 0.0;
                                TickLog($"[燃料账] G{group.GroupId} 扣 {share:F1}kg（实扣 {actual:F1}）"
                                    + $"｜网络池={pool:F1}kg｜罐件Σ={SumTankKg(group):F1}kg"
                                    + $"｜群质量={GetGroupMass(group, srcDbg):F1}kg");
                            }
                            if (actual < share - 0.001f)
                                exhaustedCount++;
                            // [A5] 附带进气同步扣（空气）：按**同一个比**——`每单位主工质要多少空气`
                            //   = `gd.flowKgPerSec / ṁ`（注册时就是按 ṁ 累的 ⇒ 与引擎配比等价）。
                            //   扣的量恒由上面的 cap 保证 ≤ 存量（cap 就是按存量算的）⇒ 这里不会抽穿。
                            var draws = slice.network.gasDraws;
                            if (draws != null && actual > 0f && slice.network.MassFlow > 0f)
                            {
                                for (int g = 0; g < draws.Count; g++)
                                {
                                    var gd = draws[g];
                                    double perFuel = gd.flowKgPerSec / slice.network.MassFlow;
                                    double airNeed = AirBreathingCore.AirRequired(actual, perFuel);
                                    if (airNeed > 0.0 && gd.propellant != null)
                                        ConsumeGroupPropellant(group, slice.network, (float)airNeed);
                                }
                            }
                        }
                    }
                    group.burnConsumedPropellant += totalConsumed;

                    // 2026-10-28 主线程侧探针（与 `[燃烧·断油]` 配对）：燃烧中**一滴没扣** ⇒ 打两本账。
                    // 判读：`网络池` 与 `罐件Σ` 一起不动 ⇒ 供油计划空了；只有池不动 ⇒ 镜像分叉。
                    if (Prefs.DevMode && totalConsumed <= 1e-3)
                    {
                        group.burnDrySteps++;
                        if (group.burnDrySteps <= 5 || group.burnDrySteps % 50 == 0)
                        {
                            var srcDry = GetGroupPropulsionSource(group);
                            double activeTankSum = 0.0;
                            foreach (int eidDry in group.GetEntityIds())
                            {
                                var eDry = GetEntityById(eidDry);
                                if (eDry != null) activeTankSum += SumActiveStageTankMass(eDry);
                            }
                            TickLog($"[燃烧·断油·主线程] G{group.GroupId} 第{group.burnDrySteps}步零扣料："
                                + $"网络池={srcDry?.TotalPropellantMass ?? 0.0:F1}kg 罐件Σ={SumTankKg(group):F1}kg "
                                + $"活动级罐Σ={activeTankSum:F1}kg "
                                + $"切片={result.ActiveSlices?.Count ?? 0} 命令={group.burnLastCmdDv:F1} 剩余={group.remainingBurnDV:F1}");
                        }
                    }
                    else
                    {
                        group.burnDrySteps = 0;
                    }

                    bool allNetworksExhausted = activeCount > 0 && exhaustedCount >= activeCount;
                    if ((allNetworksExhausted || result.BurnExhausted) && !result.SuppressAutoBurnEnd)
                    {
                        // 实际 ΔV 评估（质量口径）：veBurn·ln(m0/m1)，验证 ṁ/推力模型与火箭方程一致性。
                        // `veBurn` = **本次燃烧真实用到的那些网络**的 ΣF/Σṁ（按步累积），不是"全部网络合并"。
                        float veBurn = group.burnFlowDt > 0.0 ? (float)(group.burnThrustDt / group.burnFlowDt) : 0f;
                        float veMerged = GetGroupPropulsionSource(group)?.EffectiveVe ?? 0f;
                        double actualDv = veBurn > 0f && group.burnStartMass > 0.0 && group.burnConsumedPropellant > 0.0
                            ? veBurn * Math.Log(group.burnStartMass / Math.Max(group.burnStartMass - group.burnConsumedPropellant, 1.0))
                            : 0.0;
                        group.EndBurn();
                        // burn 结束：推进器退出燃烧状态（表现层）
                        group.GetLinkedMapComp()?.SetThrustersBurning(false);
                        trackedManeuvers.Remove(group.GroupId);
                        alignStateByGroup.Remove(group.GroupId);
                        PhysicsLogMessage($"[Burn] Group {group.GroupId} burn completed: 实际时长={(group.burnActualStartTick >= 0.0 ? physicsTick - group.burnActualStartTick : 0.0):F0}s appliedDv={group.appliedBurnDV:F1} m/s actualDv(mass,veBurn={veBurn:F0})={actualDv:F1} m/s（比值 {(group.appliedBurnDV > 1e-9 ? actualDv / group.appliedBurnDV : 0.0):F4}）propellant={group.burnConsumedPropellant:F1} kg (propellantOut={allNetworksExhausted})｜全部网络合并 ve={veMerged:F0}（**非执行器所用**，仅参考）");
                        if (PerfProbe.Enabled)
                            eccLedger.RecordDeltaV(group.appliedBurnDV, actualDv);
                        group.burnActualEndTick = physicsTick;
                        LogNonRootBurnState(group, physicsTick, "收工后");   // 批5.B 探针（见方法注释）
                        LogRendezvousTrack(group, "烧完", group.appliedBurnDV);   // 交会轨迹读数：烧完那一刻
                        burnEndedThisStep = true;
                    }
                }
                else if (result.BurnExhausted && !result.SuppressAutoBurnEnd)
                {
                    group.EndBurn();
                    // burn 结束：推进器退出燃烧状态（表现层）
                    group.GetLinkedMapComp()?.SetThrustersBurning(false);
                    trackedManeuvers.Remove(group.GroupId);
                    alignStateByGroup.Remove(group.GroupId);
                    LogRendezvousTrack(group, "烧完", group.appliedBurnDV);   // 交会轨迹读数：烧完那一刻
                    burnEndedThisStep = true;
                }
                PerfProbe.ApplySubClockEnd(PerfProbe.ApplySubBurnFuel, apBf);

                long apBp = PerfProbe.ApplySubClockStart();   // 块①c：调试日志 + 轨道保持 + 巡检探针 + 验收 Tick
                // ── 无 Map 主推/RCS 机动详细日志（DebugDetailedThrust，D15 改动验证）──
                // 每物理步：选网（主/RCS/兜底）、主推轴-目标夹角、Δv/余 dv、双罐燃料、燃尽抑制、转向角速度。
                if (DebugDetailedThrust && result.NoMapThrust
                    && DiagSamplingAllowed(group.GroupId, Find.TickManager.TicksGame, groups.Count))
                {
                    double angleDeg = Mathf.Rad2Deg * Mathf.Acos((float)Math.Max(-1.0, Math.Min(1.0, result.MainDot)));
                    string sel = result.UseMainSel && result.UseRcsSel ? "主+RCS"
                        : result.UseRcsSel ? "RCS" : result.UseMainSel ? "主" : "无";
                    if (result.RcsFallbackSel) sel += "(兜底)";
                    string alignState = result.AligningMain ? "对准中" : (result.UseMainSel ? "已对准" : "全向");
                    string note = result.SuppressAutoBurnEnd ? "  [!RCS尽主料存→不终burn]" : "";
                    PhysicsLogMessage($"[Thrust] G{group.GroupId} tick={Find.TickManager.TicksGame} {alignState} | 用网={sel} | axis·burn={result.MainDot:F3}({angleDeg:F1}°) | Δv={result.AppliedDv:F1} m/s 余dv={group.remainingBurnDV:F1} | 耗={result.PropellantConsumed:F2}kg | {NoMapFuelSummary(group)}{note} | ω={(float)group.angularVelocity.magnitude * Mathf.Rad2Deg:F1}°/s");
                }

                // ── 自动对准详细日志（DebugDetailedSteering）：对准开始/完成/进度 ──
                if (DebugDetailedSteering && result.HasActiveBurn)
                {
                    bool aligningNow = result.ActiveSlices == null || result.ActiveSlices.Count == 0;
                    bool wasAligning = alignStateByGroup.TryGetValue(group.GroupId, out var prevAlign) && prevAlign;
                    if (aligningNow && !wasAligning)
                    {
                        DVector3 mainAxisSystem = GetMainThrustAxisSystem(group);
                        PhysicsLogMessage($"[Align] Group {group.GroupId} 自动对准开始：burnDir=({group.burnDirectionSystem.x:F2},{group.burnDirectionSystem.y:F2},{group.burnDirectionSystem.z:F2}) 主轴世界=({mainAxisSystem.x:F2},{mainAxisSystem.y:F2},{mainAxisSystem.z:F2})");
                    }
                    else if (!aligningNow && wasAligning)
                    {
                        PhysicsLogMessage($"[Align] Group {group.GroupId} 对准完成 → 进入 burn（主轴进入 {Mathf.Rad2Deg * Mathf.Acos(Mathf.Clamp(SpaceGameComp.DefaultThrustConeCos, -1f, 1f))}° 矢量锥）");
                    }
                    else if (aligningNow && Find.TickManager.TicksGame >= nextAlignLogTick)
                    {
                        DVector3 mainAxisSystem = GetMainThrustAxisSystem(group);
                        double dot = Math.Max(-1.0, Math.Min(1.0, DVector3.Dot(mainAxisSystem, group.burnDirectionSystem.normalized)));
                        PhysicsLogMessage($"[Align] Group {group.GroupId} 对准中：主轴=({mainAxisSystem.x:F2},{mainAxisSystem.y:F2},{mainAxisSystem.z:F2}) vs burnDir 夹角 {Mathf.Rad2Deg * Mathf.Acos((float)dot):F1}° 角速度={(float)group.angularVelocity.magnitude * Mathf.Rad2Deg:F2}°/s");
                        nextAlignLogTick = Find.TickManager.TicksGame + 30;
                    }
                    alignStateByGroup[group.GroupId] = aligningNow;
                }

                if (result.HasAngularVelocityChange)
                    group.angularVelocity = result.NewAngularVelocity;

                if (result.NeedsUpdate)
                {
                    // 2026-10-28 临时探针（与 [冲量落地] 配对）：物理步输出要能看见冲量，
                    // 否则就是"积分读的是加冲量之前的状态"。
                    bool physProbe = Prefs.DevMode && group.impulseProbeSteps <= 10
                        && (group.HasActiveBurn || group.burnLastCmdDv > 0.0);
                    double vBeforeCommit = group.CurrentOrbit.velocitySystem.magnitude;
                    if (physProbe)
                    {
                        TickLog($"[物理步输出] G{group.GroupId} NewV={result.NewVelocity.magnitude:F3} "
                            + $"当前V={vBeforeCommit:F3}（提交后会变成 NewV）");
                    }
                    var newOrbit = new OrbitState
                    {
                        positionSystem = (SystemVec3)result.NewPosition,
                        velocitySystem = (SystemVec3)result.NewVelocity,
                        rotation = result.HasRotationChange ? result.NewRotation : group.CurrentOrbit.rotation
                    };
                    UpdateGroupOrbit(group.GroupId, newOrbit);
                    group.physicsRenderCurrentTick = physicsTick;
                }

                // 圆轨两段式机动：仅当本步 burn 结束 → 轨道已落位（NeedsUpdate），再按当前轨道二次计算并结算入轨
                if (burnEndedThisStep && group.HasPendingCircularize)
                    TryCompleteCircularize(group, group.pendingCircularizeBodyId);

                // ★ B2.2-b **闭环微调**：主燃烧刚结束、且**后面没有别的机动**时，按「现在这一刻的轨道 vs
                //   意图轨道」算一次小 Δv 收口（`TrimBurn`）。为什么在这里：① 主燃烧结束时离目标半径最近
                //   （Δa 残差 = |r − a_t| 最小）；② 再晚就会被后面的机动搅在一起。
                //   ⚠ 每次机动最多一次（`trimFired`）：二次微调要靠它自己收敛 ⇒ 先不做，避免自激振荡。
                // ★ “**本机动允不允许微调**”由阶梯按选中的级置位（`trimAllowedByRung`）：
                //   微调的语义是“收 `(a,|h|)` 残差” ⇒ 只适合“立轨道”那几级；
                //   拦截/匹配速度/最近点 几级的使命是“到达”，微调会跟它们对抗 ✗。
                if (burnEndedThisStep && group.trimEnabled && group.trimAllowedByRung && group.trimHasTarget && !group.trimFired
                    && group.plannedManeuvers.Count == 0)
                {
                    TryQueueTrimBurn(group, celestialMgr, physicsTick);
                }

                if (result.HasOrbitKeeping && result.OrbitKeepingDvCost > 0.0)
                {
                    // 轨道保持消耗工质：Δm ≈ m·ΔV/ve（小 ΔV 线性近似），按**启用且同类**网络 ṁ 比例分配。
                    // 2026-10-27：与燃烧共用选网掩码与类属（`burnUseRcs` ⇒ 只用 RCS 网，否则主网），
                    // 不再"所有网络按 EffectiveVe 混算"（那会让维持轨道偷偷烧 RCS / 拉低等效 ve）。
                    var okSrc = GetGroupPropulsionSource(group);
                    bool okExhausted = false;
                    if (okSrc == null)
                    {
                        okExhausted = true;
                    }
                    else
                    {
                        var mask = group.GetNetworkMask(okSrc);
                        var nets = okSrc.Networks;
                        // 类属：玩家/机动选了 RCS ⇒ RCS；否则优先主网；**只有 RCS 网的船**才用 RCS 维持。
                        bool hasMainNet = false;
                        for (int i = 0; i < nets.Count; i++)
                        {
                            var n0 = nets[i];
                            if (n0.MassFlow > 0f && n0.propellant != null && mask[i] && !n0.HasRcsEngines)
                            { hasMainNet = true; break; }
                        }
                        bool rcsClass = group.burnUseRcs || !hasMainNet;
                        double sumF = 0.0, mfTotal = 0.0;
                        for (int i = 0; i < nets.Count; i++)
                        {
                            var n = nets[i];
                            if (n.MassFlow <= 0f || n.propellant == null || !mask[i]) continue;
                            if (n.HasRcsEngines != rcsClass) continue;   // 同一时刻只用一类
                            if (n.AvailableMass(okSrc) <= 0f) continue;
                            sumF += (double)n.Ve * n.MassFlow;
                            mfTotal += n.MassFlow;
                        }

                        if (sumF <= 0.0 || mfTotal <= 0.0)
                        {
                            okExhausted = true;
                        }
                        else
                        {
                            double okVe = sumF / mfTotal;
                            double okMass = GetGroupMass(group, okSrc);
                            double dmTotal = okMass * result.OrbitKeepingDvCost / okVe;
                            int okActive = 0, okExhaustedCount = 0;
                            for (int i = 0; i < nets.Count; i++)
                            {
                                var n = nets[i];
                                if (n.MassFlow <= 0f || n.propellant == null || !mask[i]) continue;
                                if (n.HasRcsEngines != rcsClass) continue;
                                okActive++;
                                double share = dmTotal * (n.MassFlow / mfTotal);
                                float actual = ConsumeGroupPropellant(group, n, (float)share);
                                if (actual < share - 0.001) okExhaustedCount++;
                            }
                            okExhausted = okActive == 0 || okExhaustedCount >= okActive;
                        }
                    }
                    if (okExhausted)
                    {
                        group.ExitOrbitKeeping();
                        PhysicsLogMessage($"[OrbitKeeping] Group {group.GroupId} propellant exhausted, exited orbit-keeping mode.");
                    }
                }

                // 批6 S3-3d：`positionBody`/`velocityBody` 已**从"步末写的滞后副本"改成现算属性** ⇒
                // 这里不再写副本（实测滞后 ≤ 一步、月球档 ≈1.8 km，与交会门同阶 ⇒ 读现算值才是对的）。
                // `result.SyncBodyPos/Vel` 仍留给下面的巡检探针用（它是那一步的系统系偏移）。

                // 调用点先判：绝大多数编队没有交会引导/验收场景，没必要每步付组件/天体查询，
                // 也避免为无关编队首次触发这两条调试路径的 JIT（2026-10-19 尖峰归因：块①c 2.8ms）。
                if (group.HasRendezvousGuidance)
                {
                    LogNonRootRendezvousState(group, physicsTick,
                        dtSeconds > 0.0 ? result.OrbitKeepingDvCost / dtSeconds : 0.0,
                        result.SyncBodyPos, result.SyncBodyVel);   // 批5.C 巡检探针（"全打上"版）
                }
                if (MoonRendezvousAcceptanceRunner.IsArmed)
                    MoonRendezvousAcceptanceRunner.Tick(physicsTick, this);   // 绕月交会：自动判定（每步查一次）
                PerfProbe.ApplySubClockEnd(PerfProbe.ApplySubBurnProbe, apBp);

                groupsToCheck.Add(group.GroupId);
            }
            PerfProbe.ApplySubClockEnd(PerfProbe.ApplySubBurn, apBurn);

            PerfProbe.PhaseClockEnd(PerfProbe.PhaseApply, phApply);

            CompleteMovementStep(physicsTick, celestialMgr);
        }

        /// <summary>
        /// 更新通用飞行历史（主线程；每物理步一次）：最高高度与“是否曾达到物理大气顶”。
        /// 只写本组字段；不参与积分/碰撞/时间基，不改变任何既有物理判据。
        /// </summary>
        private void UpdateFlightHistory(SpaceEntityGroup group, double physicsTick, CelestialBodyManager celestialMgr)
        {
            if (group == null || !group.IsActive) return;
            if (group.CelestialBodyId < 0) return;
            CelestialBodyInfo? body = celestialMgr?.GetBodyById(group.CelestialBodyId);
            if (body == null || !(body.radius > 0.0)) return;
            double alt = group.GetBodyPosition(physicsTick).v.magnitude - body.radius;
            if (alt > group.flightMaxAltitudeMeters) group.flightMaxAltitudeMeters = alt;
            if (!group.flightHasExitedAtmosphere && body.atmosphereThickness > 0.0 && alt >= body.atmosphereThickness)
                group.flightHasExitedAtmosphere = true;
        }

        private void CompleteMovementStep(double physicsTick, CelestialBodyManager celestialMgr)
        {
            long phApply = PerfProbe.PhaseClockStart();
            var groupsToCheck = groupsToCheckScratch;
            var movableGroups = movableGroupsScratch;
            if (PerfProbe.Enabled) PerfProbe.GroupsToCheckConsume(groupsToCheck.Count, movableGroups.Count);
            // 2026-12-28：主线程更新通用飞行历史（最高高度 / 是否出过大气层），供安全接地事件与读档结果使用。
            foreach (int historyGroupId in groupsToCheck)
            {
                if (!groups.TryGetValue(historyGroupId, out var historyGroup)) continue;
                UpdateFlightHistory(historyGroup, physicsTick, celestialMgr);
            }
            long apCollision = PerfProbe.ApplySubClockStart();   // apply 细分②：碰撞检查
            foreach (int groupId in groupsToCheck)
            {
                if (!groups.TryGetValue(groupId, out var group)) continue;
                CheckPlanetCollision(group, physicsTick);   // ⚠ 传物理时钟：撞击判据与经纬度都用它
            }
            PerfProbe.ApplySubClockEnd(PerfProbe.ApplySubCollision, apCollision);

            // SOI 换系（2026-11-04）：碰撞之后、机动之前；盒 SOI，1.01R 出 / 0.99R 进。
            foreach (int groupId in groupsToCheck)
            {
                if (!groups.TryGetValue(groupId, out var group)) continue;
                CheckGroupSoi(group, celestialMgr, physicsTick);
            }

            // 精度限制和偏好恢复统一在物理批次边界仲裁。

            // ── 执行到期机动 ──
            long apManeuver = PerfProbe.ApplySubClockStart();   // apply 细分④：机动/节点处理（意图重解・预对准・点火）
            foreach (var group in groups.Values)
            {
                // （2026-09-19 的"[机动循环·诊断]"已撤：它服务的是"108° 对准"那个案子，
                //   根因已查明 = 场景提前量不足 + 燃烧居中吃掉对准时间 ⇒ 结论已进台账，探针退役别刷屏。）

                if (!string.IsNullOrEmpty(group.LandingTaskId)) continue;
                if (group.plannedManeuvers.Count == 0)
                {
                    // 自动对准目标消失（清队列/取消机动）⇒ 消旋；手动旋转/SAS 开着时不碰 ω（随后会写）。
                    bool hadAutoAlign = group.pendingAlignDir.sqrMagnitude > 1e-12;
                    group.pendingAlignDir = DVector3.zero;
                    bool manualRotation = SteeringController.IsOpen
                        && SteeringController.GroupId == group.GroupId
                        && (SteeringController.AnyRotation || SteeringController.SasKind != SasTargetKind.None);
                    if (hadAutoAlign && !manualRotation)
                        group.SetControlTargetOmega(DVector3.zero);   // P0-1：下一步由闸门消旋（外力矩不再被即时吞掉）
                    continue;
                }

                var nextManeuver = group.PeekNextManeuver();
                if (nextManeuver == null)
                    continue;

                var pm = nextManeuver.Value;

                // 上一段机动仍在燃烧时，等待其结束再点火（防止覆盖 burn 状态）
                if (group.HasActiveBurn)
                    continue;

                // ── 意图活重解（P2 /《大修计划》§2.5 / B1.2）：进预点火窗口时按**活轨道**重算一次 ──
                // 为什么放这里：规划到点火之间可能隔了几百上千秒，那段时间里轨道已经漂了 ⇒
                // 照烧"规划那一刻的冻结向量"就是计划稿说的"提交过期向量"。重解结果**写回条目**
                // ⇒ 下面的预对准方向、可行性估算（dvMag）、点火全部自动用活值，改动面最小。
                // 每条约莫解一次（`intentResolved` 置位，解失败也置位，免得每 tick 反复重试）。
                if (pm.intent != null && !pm.intentResolved
                    && physicsTick >= pm.executeTick - ManeuverPreBurnLookaheadTicks)
                {
                    double dvBefore = Math.Sqrt(pm.radialDV * pm.radialDV + pm.tangentialDV * pm.tangentialDV
                                                + pm.normalDV * pm.normalDV);
                    if (OrbitAdapter.TryResolveIntentForBurn(group, pm, physicsTick, out var refreshed, out string resolveWhy))
                    {
                        pm = refreshed;
                        group.plannedManeuvers[0] = pm;
                        double dvAfter = Math.Sqrt(pm.radialDV * pm.radialDV + pm.tangentialDV * pm.tangentialDV
                                                   + pm.normalDV * pm.normalDV);
                        PhysicsLogMessage($"[Maneuver] 意图活重解 G{group.GroupId}｜{pm.intent?.operationName}" +
                                    $"｜|Δv| {dvBefore:F2} → {dvAfter:F2} m/s｜tick={pm.executeTick}");
                    }
                    else
                    {
                        pm.intentResolved = true;
                        group.plannedManeuvers[0] = pm;
                        PhysicsLogMessage($"[Maneuver] 意图重解不可用，沿用冻结向量 G{group.GroupId}｜{resolveWhy}");
                    }
                }

                // ── 预对准（前瞻）：──
                // ★★ **本条机动已经临门 ⇒ 不许再给"下一条"预对准**（2026-09-21 游戏内实测的真 bug）：
                //   原逻辑只做"队列里有下一条就转向它"，而下一条与本条可能差几十度
                //   （实测：近交点平面匹配 Δv=6.1 与它的下一条差 2.9°）⇒ 船被转到**下一条**的方向、
                //   停进 `AlignMainAxis` 的 1.5° 死区，而**点火门要 2.0°** ⇒ 门永远不成立 ⇒
                //   **船卡在"等对准"里直到时间走完**（实测 `节点 T+19s` → 计数器一路负到 `T--6104s`，
                //   1.7 小时零动作；且日志自相矛盾：`预对准·诊断 夹角=0.0° |ω|=0` 而 `主轴还差 2.9°`）✗✗。
                //   ⇒ 本条进入**预点火窗口**后，姿态让给**本条自己的方向**（见下方门前的 `burnDirectionSystem` 设置）。
                //   窗口外仍给下一条预对准（保住"排队就开始转"的原有收益 ✓）。
                if (group.abNoPreAlign) continue;   // 对照开关：不做预对准
                bool preAlignCurrent = physicsTick >= pm.executeTick - ManeuverPreBurnLookaheadTicks;
                // ★★ **预对准必须瞄“节点时刻”的方向**（2026-09-21，按 MJ 的“同一个 `_worldDirection`”）——
                //   执行器的靶 = 意图轨道在 **UT** 的速度 − 活轨道在 **UT** 的速度
                //   （点火前两项都固定 ⇒ 方向固定 ✓）。
                //   而本处原来把 R/T/N 分量用 `GetDeltaVSystem(localPos, localVel, …)`在
                //   **当前时刻**重新表达 ✗✗ ⇒ 两者相差 **`ω·(UT − now)`**：
                //   预对准从“排队就开始转”（可能早一整圈）⇒ 节点在 800 s 外时差 **~49°**、
                //   更早时差到几十上百度 ⇒ **正是日志里 74° / 93° 的带角度点火** ✗✗。
                //   （同一个“锚点必须是节点时刻”的教训，与 `SetBurnSolution` 那一条同族 ✓）
                DVector3 preAlignDv;
                if (pm.plannedDvBody.sqrMagnitude > 0.0)
                {
                    preAlignDv = pm.plannedDvBody;   // 已是惯性/world 向量 ⇒ 无需再分解
                }
                else if (celestialMgr != null && OrbitAdapter.TryToOrbitView(group, celestialMgr, pm.executeTick, out OrbitView ovPre))
                {
                    // 在**节点时刻**的位姿上分解（与 `OrbitAdapter.TryQueuePlan` 同口径 ✓）
                    (DVector3 rPre, DVector3 vPre) = ovPre.GameFrameStateAtUT(pm.executeTick);   // 出边口（批6 S2）
                    preAlignDv = OrbitMath.GetDeltaVSystem(rPre, vPre, pm.radialDV, pm.tangentialDV, pm.normalDV);
                }
                else
                {
                    preAlignDv = OrbitMath.GetDeltaVSystem(group.positionBody, group.velocityBody, pm.radialDV, pm.tangentialDV, pm.normalDV);
                }
                bool hadPreAlign = group.pendingAlignDir.sqrMagnitude > 1e-12;
                if (preAlignCurrent)
                {
                    // ★★ **本条临门 ⇒ `pendingAlignDir` 不许继续指向"下一条"**（2026-09-21 实测的真 bug）。
                    //   ⚠ 必须在这里**主动设成本条的方向**，不能指望后面（门之后）那个块来覆盖：
                    //   `pendingAlignDir` 在本轮迭代的**预对准**处被写成了**下一条**机动（队列迭代顺序 =
                    //   本条在前、下一条在后 ⇒ 最后写进去的是下一条）✗；而**点火门过不去就 `continue`**
                    //   ⇒ 门后那个块根本执行不到 ⇒ 陈旧目标留了下来 ⇒ 船被转向**下一条**机动 ✗✗。
                    //   实测（`Player.log` 2026-09-21 12:23）：`等对准：主推轴还差 143.0°` +
                    //   `带角度点火：残留 79.5°` + `started gradual burn 夹角=79.5°`。
                    //   ⇒ 这里直接给出**同一个方向**（门的判据 = 姿态目标），门、姿态、`StartBurn` 三者一致 ✓。
                    DVector3 pmDirNow = pm.plannedDvBody.sqrMagnitude > 0.0
                        ? pm.plannedDvBody
                        : OrbitMath.GetDeltaVSystem(group.positionBody, group.velocityBody,
                            pm.radialDV, pm.tangentialDV, pm.normalDV);
                    if (pmDirNow.sqrMagnitude > 1e-12)
                    {
                        group.burnDirectionSystem = pmDirNow.normalized;
                        group.pendingAlignDir = group.burnDirectionSystem;
                    }
                }
                else
                {
                    group.pendingAlignDir = preAlignDv.sqrMagnitude > 1e-9 ? preAlignDv.normalized : DVector3.zero;
                    if (!hadPreAlign && group.pendingAlignDir.sqrMagnitude > 1e-12)
                        LogPreAlignStarted(group, pm.executeTick, physicsTick);
                }

                // ── 预对准诊断（2026-09-19）：177.4° 起点、窗口 58s、5°/s（只需 35s），
                //    点火时却仍 107.4° ⇒ 真因未知。这里按周期打出"夹角 + 角速率 + 本步是否在转"，
                //    让下一次运行直接给出"是没转 / 转错方向 / 目标漂了"三选一。
                // ⚠ 2026-10-01：**挂到 `DebugDetailedSteering` 开关上** —— 它是长滑行段每 10 s 一行的
                //    无条件打点（本轮一轮 4,570 行、占日志 38%，把"唯一的人读取证通道"埋了），
                //    与邻居（`[Thrust]`/`[Align]`/`[燃烧·诊断]`）同一待遇；要看时把它打开即可。
                if (DebugDetailedSteering && group.pendingAlignDir.sqrMagnitude > 1e-12 && physicsTick >= PreAlignDiagNextTick)
                {
                    PreAlignDiagNextTick = physicsTick + 10.0;
                    PhysicsLogMessage($"[预对准·诊断] G{group.GroupId} 夹角={MainAxisBurnAngleDeg(group, group.pendingAlignDir):F1}° |ω|={group.angularVelocity.magnitude * Mathf.Rad2Deg:F3}°/s（上限 {group.MaxAngularRate * Mathf.Rad2Deg:F1}）节点 T-{pm.executeTick - physicsTick:F0}s");
                }

                // 预点火窗口：进入节点前 ManeuverPreBurnLookaheadTicks 才开始处理本条机动（可行性/点火）
                // ★ B5：判据本体在 `BurnExecutorPolicy.InPreBurnWindow`（窗口值仍由这里给，不许复制数值）
                if (!BurnExecutorPolicy.InPreBurnWindow(physicsTick, pm.executeTick, ManeuverPreBurnLookaheadTicks))
                    continue;

                // ── 机动可行性校验（按本条机动选用的工质网络），区分失败原因 ──
                // 提前到点火判断之前：既用于拒绝不可行机动，也用于计算燃烧时长（燃烧居中需要）
                float dvMag = (float)Math.Sqrt(
                    pm.radialDV * pm.radialDV + pm.tangentialDV * pm.tangentialDV + pm.normalDV * pm.normalDV);
                var maneuverSrc = GetGroupPropulsionSource(group);
                double mDry = GetGroupMass(group, null); // 干质量（不含工质）
                // maneuverSrc 非空凭据：null ⇒ networks 实参为 null ⇒ Estimate 在 active.Count==0 处早退（BurnCalculator.cs:78），不触 src
                var mEst = BurnCalculator.Estimate(dvMag, (float)mDry, maneuverSrc!,
                    maneuverSrc != null ? maneuverSrc.Networks : null, pm.useNetworks);
                if (!mEst.Feasible)
                {
                    string reason;
                    if (mEst.Networks == null || mEst.Networks.Count == 0)
                    {
                        reason = "未安装引擎或未启用任何工质网络（无法执行机动）";
                        PhysicsLogMessage($"[Maneuver] BLOCKED (no thruster): G{group.GroupId}");
                    }
                    else if (mEst.RequiredPropellant <= 0f)
                    {
                        reason = "机动 ΔV 为 0 或无法分配";
                        PhysicsLogMessage($"[Maneuver] BLOCKED (zero dv): G{group.GroupId}");
                    }
                    else
                    {
                        // 找到第一个不可行的网络，给出明细
                        var badNet = mEst.Networks.Find(ne => !ne.Feasible);
                        if (badNet.Propellant != null)
                            reason = $"工质不足：网络「{badNet.Propellant.label}」需 {badNet.RequiredPropellant:F0} kg，当前 {badNet.Available:F0} kg（最大可达 ΔV {badNet.MaxDv:F0} m/s）";
                        else
                            reason = $"工质不足（总需 {mEst.RequiredPropellant:F0} kg，最大可达 ΔV {mEst.MaxDeltaV:F0} m/s）";
                        PhysicsLogMessage($"[Maneuver] BLOCKED (insufficient propellant): G{group.GroupId} need={mEst.RequiredPropellant:F1}kg maxDV={mEst.MaxDeltaV:F1}m/s");
                    }
                    Messages.Message($"Group {group.GroupId} 机动被拒绝：{reason}", MessageTypeDefOf.RejectInput);
                    group.PopExecutedManeuver();
                    continue;
                }

                // （预对准已提到上面"队列里有下一条机动就转"——此处不再重复设置。）

                // ── 燃烧居中：点火时刻 = 节点时刻 − 半程燃烧时长，让冲量模型的"瞬间"落在燃烧中点 ──
                // 与 MechJeb 一致（ignitionUT = node.UT − halfBurnTime），抵消有限时长燃烧的时序误差。
                // ⚠ B2.2 更正（2026-09-19，用户澄清"轨道保持应当且必要"）：**居中必须用点火那一刻的活质量估**。
                // 计划里的 `burnSecondsPlanned` 是**排队时**算的，而轨道保持一直在扣工质 ⇒ 它会过期 ✗
                // （过期 ⇒ "半程"对不上 ⇒ 居中两端不对称 ⇒ 一阶残差；这正是"游戏行为像单侧燃烧"的来路）。
                // ⇒ 分工：**计划的值只用于排队时的可行性显示**（够不够转姿态）；
                //          **真正居中用活值 `mEst.BurnSeconds`**（质量是活的，它是权威）。
                double burnSecForCenter = mEst.BurnSeconds;

                // ⚠⚠ **回写（三次翻案，引以为戒）**：这里来过三回，最后查明是**仪器**的问题。
                //   ① 首段"4/5 步" ⇒ 断言"交付晚一步" ⇒ 把居中提前一步 ⇒ 因 e 变差撤回（判据=噪声 ✗）
                //   ② 见"模型 |v| 与实测恒差 14.5 m/s ≈ 一步的 Δv" ⇒ 又断言"交付晚一步"，并把点火提前一步
                //      （本版的前身）—— 结果**恒差纹丝不动** ✗✗ ⇒ 该恒差**不是交付差**。
                //   ③ 真因（本轮查明）：**诊断在"本步 Δv 累加之前"采样**，而模型按整个 elapsed 积分
                //      ⇒ 模型恒多一步的 Δv ⇒ 恒差 = 一步的量 ✓（模型移动窗口不改变已交付量 ⇒ 与相位无关 ✓，
                //      这正是 ② 里"移动点火不影响它"的原因 ✗）。
                //   ⇒ **两次"量纲证据"都是仪器造的** ✗ ⇒ 已按同一口径修正（见 `burnArcSeconds` 处的模型调用）。
                //   ⇒ 本版的"点火提前一步"**保留**：它让**实际交付窗口**正好落在 `节点 ± t_b/2`（之前晚 2 s），
                //     这是独立于上面那场误会的一个真实改进 ✓；撤掉的只是它曾经的（错误）理由。
                //   **教训（最终版）：先证明仪器的口径，再用它判任何事。**
                //
                // ★ **燃烧弧补偿（第一半，B2.2）**：既然前向模型 ≡ 执行器（实测全程 |v| 差 0.25%），
                //   就用它**扫点火相位**取预测 e 最小的那一档。依据：台架实测相位 ±2 s 让 e 摆动 **5.5 倍**
                //   （2.67e-4 ~ 1.47e-3）⇒ 相位是 e 的主项，挑对了就是数倍收益（不是把某个偏移写死：
                //   最优相位随几何/政策变，必须每轮算）。
                double bestE = double.MaxValue;
                double nominalE = double.NaN;
                // ★ 对照实验：**强制相位**（跳过自动扫描，直接采用给定偏移），并打印该偏移的模型预测
                if (!double.IsNaN(group.abForcePhaseShift) && !group.burnPhaseSwept)
                {
                    group.burnPhaseShift = group.abForcePhaseShift;
                    group.burnPhaseSwept = true;
                    if (mEst.BurnSeconds > 0f && pm.plannedDvBody.sqrMagnitude > 0.0
                        && OrbitAdapter.TryToOrbitView(group, celestialMgr, physicsTick, out OrbitView ovF)
                        && BurnArc.TryPredict(ovF, pm.executeTick, pm.plannedDvBody,   // 两系同轴（P4）⇒ 直传
                               mEst.BurnSeconds, group.burnPhaseShift + BurnArc.ExecutionDelaySeconds,
                               out BurnArc.Result fRes, out _))
                        PhysicsLogMessage($"[对照·相位] G{group.GroupId} 强制相位 {group.burnPhaseShift:+0.0;-0.0;0.0}s｜模型预测 e={fRes.eccentricity:E3}");
                }
                // ⚠ **本轮（"MJ 优先"第 5 件）起，自动扫描只服务退路律**：它最小化的是**冻结模型**的
                //   预测 e，而活差额律按构造就把那个 e 归零 ⇒ 再扫就是"用旧模型优化新执行器"
                //   （两份权威 ✓ J2）。判据与点火块记 `burnTargetV` 的条件**同一句**
                //   （`abFreezeDirection` 是对照用的人为冻结 ⇒ 那时走退路律，扫描照旧有意义 ✓）。
                bool liveDeficitLaw = pm.owner != PlanOwner.Executor && !group.abFreezeDirection;
                if (!liveDeficitLaw && !group.burnPhaseSwept && mEst.BurnSeconds > 0f && pm.plannedDvBody.sqrMagnitude > 0.0
                    && OrbitAdapter.TryToOrbitView(group, celestialMgr, physicsTick, out OrbitView ovSweep))
                {
                    var shiftSb = new System.Text.StringBuilder();
                    // ── 批7 #3（2026-09-30）：7 档预测**彼此独立** ⇒ 可并行。独立性依据（逐行读过）：
                    //    `BurnArc.TryPredict` 与它下面那一串全是**纯静态函数**、类里**零静态可变状态**；
                    //    实测单次扫描 **6.389 ms**（台架 `BurnArcPhaseScanCostTests`）—— 它是"最慢步"的大头之一。
                    //   ⚠ **刻意不嵌套**：本段跑在物理相位的 `Parallel.For` 里。
                    //      · 外层**已并行**（≥32 组）⇒ 再开内层只会跟外层抢同一个线程池 ⇒ 那时**串行**
                    //        （外层本来就把这些活摊到各核了）；
                    //      · 外层**串行**（<32 组 —— 正是"一两艘船在机动"的常见档）⇒ 内层并行真削尖峰。
                    //   归约按 **sh 升序串行**做 ⇒ 与原来"先到先得（严格 `<`）"**同语义、逐位相同**。
                    const int ShiftCount = 7;
                    var shiftE = new double[ShiftCount];
                    if (ParallelOps.InParallelRegion)
                    {
                        for (int kk = 0; kk < ShiftCount; kk++)
                            shiftE[kk] = PredictOneShift(ovSweep, pm, mEst, -6.0 + 2.0 * kk);
                    }
                    else
                    {
                        ParallelOps.For(ShiftCount, 1e-3, kk =>
                            shiftE[kk] = PredictOneShift(ovSweep, pm, mEst, -6.0 + 2.0 * kk));
                    }

                    for (int kk = 0; kk < ShiftCount; kk++)
                    {
                        double sh = -6.0 + 2.0 * kk;
                        if (double.IsNaN(shiftE[kk])) continue;      // 该档预测失败（与原 `continue` 同语义）
                        double e = shiftE[kk];
                        if (Math.Abs(sh) < 1e-9) nominalE = e;
                        shiftSb.Append(System.Globalization.CultureInfo.CurrentCulture, $"{sh:+0;-0;0}").Append("s→").Append(System.Globalization.CultureInfo.CurrentCulture, $"{e:E2}").Append(' ');
                        if (e < bestE) { bestE = e; group.burnPhaseShift = sh; }
                    }
                    group.burnPhaseSwept = true;   // 每机动只扫一次
                    PhysicsLogMessage($"[燃烧·弧补偿] G{group.GroupId} 相位扫描：{shiftSb}⇒ 选 {group.burnPhaseShift:+0;-0;0}s（预测 e={bestE:E2}，居中档 {nominalE:E2}）");
                }
                // ⚠ 偏移取自**群上**（跨步保留）；第一版用局部变量 ⇒ 每步归零、扫描白扫 ✗（见字段注释）
                // − 一步 = 补掉"首次交付比点火晚一步"（见上）；+ 扫描出的相位（若选中）。
                // ★ B5（2026-09-23）：这条算式的**唯一权威**已收到 `BurnExecutorPolicy.CenteredIgnitionTick`
                //   （台架/纯测试同一份）——本处只调用，逐位同算式。
                double ignitionTick = BurnExecutorPolicy.CenteredIgnitionTick(
                    pm.executeTick, burnSecForCenter, group.burnPhaseShift, BurnArc.ExecutionDelaySeconds);
                if (physicsTick < ignitionTick)
                    continue;
                // ★★ **对准才点火**（上游纪律，2026-09-21 补）——
                //   上游 `MechJebModuleNodeExecutor.DetermineState()`：
                //     `if (time >= _ignitionUT && Aligned()) return States.BURN;`（`AlignedToleranceDegrees = 1`）
                //   即 **到了点还要对准才点**。我们原来是“**到点就点、只打警告**” ✗✗
                //   ⇒ 实测（高推·异面异轨，`83EE2D20`）：**34 次带角度点火**，
                //   角度 42.7° / 91° / 111° / 123°（后三者根本进不了 10° 主推锥）
                //   ⇒ 净冲量方向不是指令方向 ⇒ 把刚收到的接近打散
                //   ⇒ 距离卡在 9.0–9.7 km 空转 **61 次拦截**（总 Δv 3691 m/s vs 估计 642）。
                //   ⚠ 死锁保护：万一姿态权限不够（转不到位），等超过
                //     （该超时已删：上游就是没对准一直等 ✓）。
                // ★★ **按上游：没对准就一直等（无超时）**（2026-09-21，用户观察到“方向疯狂翻转”）：
                //   上游 `DetermineState()`：`if (time >= _ignitionUT && Aligned()) return BURN;`
                //   —— **没对准就等，宁可烧晚也不打偏** ✓；我曾给它加了 25 s 超时
                //   （“防死锁”）⇒ 超时后“坐着点”就是**打偏** ✗✗：
                //   实测证据（同一轮）：计划的方向**每 1~2 发翻一次号**（R/T/N 从 +16.6/-92.4 ⇒ -11.6/+47.1 ⇒ … ⇒
                //   +136.7/-0.2 纯径向）⇒ 调头 180° 需 36 s（5°/s）而节点只在 15 s 后 ⇒ 点火残留 92.4°/66.5° ✗
                //   ⇒ 127 发、7497 m/s、`Intercept` 129 次 ✗✗。
                //   ⇒ **等**（不设超时）；晚烧的时序误差由下一次重规划吸收 ✓。
                //   （防死锁靠另一条：若船根本没有姿态权限，下面的可行性与超时仍会告警）。
                // ★★ **门拒一次 ⇒ 重算一次方向**（2026-09-21 实测）：门比的是 `group.burnDirectionSystem`，
                //   而它是**某一拍取下的快照**；活轨道一直在动 ⇒ 同一个快照与"节点处的真方向"
                //   会缓慢偏离。船预对准到 `AlignMainAxis` 的**死区**（`DefaultThrustAlignCos`≈1.5°）就停转，
                //   而门要 2.0° ⇒ **只剩 0.8° 裕度**，方向一漂过去就**永远点不着** ✗
                //   （实测 `带角度点火：残留 79.5°` / `等对准：主推轴还差 143.0°` 之后卡死）。
                //   ⇒ 拒绝的**同时**把方向刷成"此刻算出来的"（与预对准同一个算式），下一拍再比。
                //   这把"等对准"从"等一个死数"变成"追一个活数"，与 MJ 每帧重取 `_worldDirection` 同构。
                // ⚠ **门必须严格宽于死区**（`IgnitionAlignGateDeg` > 死区），否则船收心后仍在门外 ⇒ 死锁。
                //   这句在 `OnStartup` 里用 `Debug.Assert` 钉住（见 `AssertAlignGateWiderThanDeadzone`）。
                if (MainAxisBurnAngleDeg(group, group.burnDirectionSystem) > IgnitionAlignGateDeg)
                {
                    DVector3 pmDirGate = pm.plannedDvBody.sqrMagnitude > 0.0
                        ? pm.plannedDvBody
                        : OrbitMath.GetDeltaVSystem(group.positionBody, group.velocityBody,
                            pm.radialDV, pm.tangentialDV, pm.normalDV);
                    if (pmDirGate.sqrMagnitude > 1e-12)
                    {
                        group.burnDirectionSystem = pmDirGate.normalized;
                        group.pendingAlignDir = group.burnDirectionSystem;
                    }
                    if (group.burnIgnitionAlignWaitTick < 0.0)
                    {
                        group.burnIgnitionAlignWaitTick = physicsTick;
                        PhysicsLogMessage($"[Maneuver] G{group.GroupId} 等对准：主推轴还差 {MainAxisBurnAngleDeg(group, group.burnDirectionSystem):F1}°（上游行为：对准才点火，不打偏）");
                    }
                    continue;   // 等到对准为止
                }
                // ★★ **点火门与船的姿态必须瞄同一个方向**（2026-09-21 游戏内实测的真 bug）——
                //   门比的是 `group.burnDirectionSystem`，而它要到 `StartBurn`（**门的后面**）才被设 ⇒
                //   门前那一刻它还是**上一次燃烧**留下的旧方向 ✗。船则被 `pendingAlignDir` 转到别处
                //   ⇒ 实测 `预对准·诊断 夹角=0.0°、|ω|=0` 与 `主轴还差 2.9°` 自相矛盾、船卡死 1.7 小时。
                //   ⚠ **修点在门的【前面】**（见上方 `preAlignCurrent` 那个分支）：那里同时设
                //   `burnDirectionSystem` 与 `pendingAlignDir`。**不能放在这里** —— 门过不去会 `continue`，
                //   放这里的块永远执行不到（我第一版就是这么写的，实测 `带角度点火：残留 79.5°` ✗✗）。

                // ECC-3：点火前交还物理权威；圆轨保持是机动计划刻意开的，退出圆轨时保留。
                group.RequirePhysics(physicsTick, "maneuver ignition", preserveOrbitKeeping: group.HasOrbitKeeping);

                DVector3 relPos2 = group.positionBody;
                DVector3 relVel2 = group.velocityBody;

                PhysicsLogMessage($"[Maneuver] Group {group.GroupId} localFrame: |pos|={relPos2.magnitude / 1000.0:F0}km |vel|={relVel2.magnitude:F1} m/s bodyId={group.CelestialBodyId}");

                // 优先用规划时刻的世界系 dV（惯性方向，避免点火时刻换算的帧旋转误差）；
                // 旧存档/手动机动未设置时退回点火时刻分量换算
                DVector3 dV = pm.plannedDvBody.sqrMagnitude > 0.0
                    ? pm.plannedDvBody
                    : OrbitMath.GetDeltaVSystem(relPos2, relVel2, pm.radialDV, pm.tangentialDV, pm.normalDV);

                double safeRadius = GetBodySafeRadius(group.CelestialBodyId);
                double mu = GetBodyGM(group.CelestialBodyId);
                DVector3 relVelSafe = group.velocityBody + dV;
                bool safe = OrbitMath.IsOrbitSafe(group.positionBody, relVelSafe, safeRadius, mu);
                if (!safe)
                {
                    // ⚠ 2026-09-26（D6）：这两处原先省略 `mu`（静默取默认 GM）。本次显式传上面算好的 `mu`。
                    double sma = OrbitMath.SemiMajorAxis(group.positionBody, relVelSafe, mu);
                    OrbitMath.GetEccentricity(group.positionBody, relVelSafe, out _, out double ecc, mu);
                    double pe = sma > 0 ? sma * (1.0 - ecc) : -1.0;
                    PhysicsLogMessage($"[Maneuver] BLOCKED: G{group.GroupId} sma={sma:F0} e={ecc:F4} pe={pe / 1000.0:F0}km safeR={safeRadius / 1000.0:F0}km |pos|={group.positionBody.magnitude / 1000.0:F0} |v|={relVelSafe.magnitude:F0} |dv|={dV.magnitude:F0}");
                    Messages.Message($"Group {group.GroupId} 机动已跳过（将撞击行星）", MessageTypeDefOf.RejectInput);
                    group.PopExecutedManeuver();
                    continue;
                }

                // 本条机动 → 计划对象（唯一入口：选网/加速度/方向锚点/挂引导都在 `BeginBurn` 内）。
                // ⚠ 用 `dV` 而不是 `pm.plannedDvBody`：手排计划不带 world 向量（只有分量）⇒
                //   `dV` 是执行器真正拿在手里的唯一权威。
                // 合并（2026-10-31）：远端那侧是本提交之前的旧写法（直接 StartBurn + 手写
                //   burnCommandAccel/SetBurnSolution/ArmRendezvousGuidance/SetThrustersBurning）。
                //   这些副作用在 `SpaceEntityGroup.BeginBurn` 里**逐项都在**（含 SetThrustersBurning(true)），
                //   所以这里保留我们的统一入口，不把旧写法并回来。
                var plan = new ManeuverPlan
                {
                    dv = dV,
                    nodeTick = pm.executeTick,
                    burnSeconds = burnSecForCenter,
                    networks = pm.useNetworks != null ? ManeuverNetworkMode.Explicit : ManeuverNetworkMode.InheritPlayer,
                    useNetworks = pm.useNetworks,
                    useRcs = pm.useNetworks == null && group.propulsionSelection.enabledNetworkRcsOnly,
                    hasSolution = true,
                    radialDV = pm.radialDV,
                    tangentialDV = pm.tangentialDV,
                    normalDV = pm.normalDV,
                    armRendezvousGuidance = pm.armRendezvousGuidance,
                };
                if (!BeginBurn(group, in plan))
                    Log.Message($"[Maneuver] G{group.GroupId} 点火被拒（控制核心/欠电）|Δv|={dV.magnitude:F1}");
                // 执行器实际所用的分量（= 计划里那份，可能是活重解后的版本）：与验收打印并排用。
                PhysicsLogMessage($"[燃烧·诊断] G{group.GroupId} 执行器所用分量（重解后版本）：R/T/N = {pm.radialDV:F2} / {pm.tangentialDV:F2} / {pm.normalDV:F2}｜|Δv|={dV.magnitude:F2}");
                group.PopExecutedManeuver();
                // 标记追踪表：机动已开始推进
                if (trackedManeuvers.ContainsKey(group.GroupId))
                    trackedManeuvers[group.GroupId] = new ManeuverTracker { ExecutePhysicsTick = physicsTick, IsActive = true };

                int remaining = group.plannedManeuvers.Count;
                // 点火时的对准残留角：0° 附近 = 预对准生效（主网从一开始就在锥内出力、不烧 RCS 起步）；
                // 明显大于 0 = 预对准时间不够（机动排得太近），起步段会由 RCS 承担。
                // 燃烧时长也打出来：规划器是**脉冲模型**，燃烧时长跨越大半个轨道时（>300s）实际轨迹
                // 会明显偏离计划 → 闭环引导要追大修正量（2026-09-16 实测 27.6 分钟注入即此类）。
                string longBurn = mEst.BurnSeconds > 300f
                    ? $"⚠ 燃烧 {mEst.BurnSeconds:F0}s 已属长燃烧（脉冲模型误差大，建议提高推力或分段）"
                    : "";
                // 真正的点火点：记录起点 tick + 报居中偏移（这才是"是否居中"的读数；
                // ⚠ 上一版把它放在**预点火窗口**里（门槛之前）⇒ 每 tick 都打、且报的是"窗口开了多久" ✗）
                group.burnActualStartTick = physicsTick;
                // ★ 打出**物理量本身**（同一步）：`fTotal` 与 `groupMass`。累加器说"施加了 100% 命令"，
                //   而不变量（直接测量、无模型）说只交付了 98.9% ⇒ 亏空在"每步 Δv = (fTotal/mass)·dt"里
                //   ⇒ 这两个数一比就能定位（不是模型、不是转换：它们就是执行器实际用的两个输入）。
                // ⚠ **这两行是"全部候选网络"合计，不是执行器实际所用**：执行器按"对准了的主网 / 未对准才用
                //   RCS"逐**步**选，这里没有那个信息 ⇒ 只能给上界。**真实 ve 看燃烧结束行的 `veBurn`**
                //   （2026-09-19：这里打出过 merged ve=3687.5，让"白送 58 m/s"的假警报活了半天）。
                {
                    var dbgSrc = GetGroupPropulsionSource(group);
                    double dbgF = 0.0, dbgMf = 0.0;
                    if (dbgSrc != null)
                        foreach (var nn in dbgSrc.Networks)
                        {
                            if (nn == null || nn.MassFlow <= 0f) continue;
                            if (group.burnEnabledNetworks != null && !group.burnEnabledNetworks.Contains(nn.propellant)) continue;
                            if (nn.AvailableMass(dbgSrc) <= 0f) continue;
                            dbgF += nn.Thrust; dbgMf += nn.MassFlow;
                        }
                    double dbgMass = GetGroupMass(group, dbgSrc!);   // 允许 null（= 干质量口径），与既有调用一致
                    PhysicsLogMessage($"[燃烧·诊断] G{group.GroupId} 点火物理量（**全部候选网络合计**，非执行器所用）：ΣF={dbgF:F1} N｜Σṁ={dbgMf:F4} kg/s｜mass={dbgMass:F1} kg｜a(上界)={(dbgMass > 0 ? dbgF / dbgMass : 0.0):F4} m/s²｜ve(合并上界)={(dbgMf > 0 ? dbgF / dbgMf : 0.0):F1} m/s｜计划 Δv={dV.magnitude:F2}｜**命令加速度 a_cmd={(mEst.BurnSeconds > 0f ? dV.magnitude / mEst.BurnSeconds : 0.0):F4} m/s²（恒定）⇒ 预计时长 {mEst.BurnSeconds:F1}s**");
                }

                BurnDiagNextTick = physicsTick + 10.0;
                // 暂存"燃烧弧预测"的输入（点火时确定的解 + 节点 + 时长）⇒ 燃烧期可做"预测 vs 实测"
                // ⚠ 2026-09-19 撤回一次（引以为戒）：我曾在这里用"**节点时刻**的状态"重新分解 RTN 分量，
                //   假设"计划属于节点那一刻的系"。**实测让它从 6.058e-3 变差到 7.921e-3** ✗ ⇒ 假设错。
                //   ⇒ 保留 `StartBurn` 原有的分解（点火时刻），别再动这里。

                // ⚠ 用 `dV` 而不是 `pm.plannedDvBody`：手动机动（含 B2.2-b 的微调条目）只带分量、
                //   world 向量是 0 ⇒ 用 plannedDvBody 会让模型/目标全部读到零向量（静默失效）。
                group.burnArcDvAdapter = dV;   // 两系同轴（批4 P4）⇒ 直传，跨系只经 OrbitView 的两个口（批6 S2）
                group.burnArcNodeUt = pm.executeTick;
                group.burnArcSeconds = burnSecForCenter;
                // 种子：点火那一刻的状态 ⇒ 第一次诊断（+10s）就能量出"这 10 秒真正施加了多少 Δv"
                // （不种的话，第一次会拿上一段燃烧的残留状态做差 ⇒ 得到一个假的巨额冲量 ✗）
                if (OrbitAdapter.TryToOrbitView(group, celestialMgr, physicsTick, out OrbitView ovSeed))
                {
                    (group.burnDiagR, group.burnDiagV) = ovSeed.RightHandedStateVectorsAtUT(physicsTick);
                    // ★ 同一次拿到的这条轨道就是**点火前**的（本步冲量还没施加）⇒ 存下来给前向模型当基准
                    //   ⚠ **微调条目不覆盖它**：`burnPreBurnOrbit` 的语义是"**计划那一条**的燃烧前轨道"，
                    //     验收的「两个燃烧前参考」交叉校验用的就是它 —— 被微调覆盖后那行会读出 6.3 km/807.9 m/s
                    //     的假偏差（2026-09-20 实测 ✗，又是一次"新机制污染既有仪器"）。
                    if (pm.owner != PlanOwner.Executor)
                    {
                        group.burnPreBurnOrbit = ovSeed;
                        group.burnHasPreBurnOrbit = true;
                    }

                    // ★ B2.2-b：记下**意图轨道** = 计划在节点处的**脉冲**结果 `(a, |h|)` —— 闭环微调的目标。
                    //   口径：点火前轨道推进到节点 + 计划 Δv 一次施加（**不是**模型预测的有限燃烧结果：
                    //   意图 = "计划想做的那件事"，模型猜的是"我会做成什么"，两者不是一回事）。
                    //   ⚠ 两个向量必须来自**同一个系**（历史教训）。批4 P4 起游戏系与适配层系同轴
                    //     ⇒ `burnArcDvAdapter` 与出边状态（`GameFrameStateAtUT`）本就在同一个系，直传即可。
                    //   ⚠ **微调条目本身不再记目标**（否则微调的燃烧结束时又会判定"还有残差" ⇒ 蚊子机动无限套娃）。
                    //     微调是执行器的收口动作，不是一次新意图。
                    // ★★ **MJ 的靶**（"暂时全盘照抄 MJ"，2026-09-20 用户裁定）：**节点处的目标速度**。
                    //   本体：`MechJebModuleNodeExecutor.NextDirection` 里 `node.GetBurnVector(Orbit)` ——
                    //   `Orbit` 是**活的**、靶是**固定速度向量** ⇒ 逐拍 `dv_rem = v_target(UT) − v_live_prop(UT)`。
                    //   ⚠ 我们一度把靶换成"意图轨道 (a,h向量) + 出范围政策"（台架 e 好两个数量级），
                    //     但**真实几何上出范围支是自证式的**：游戏实测 430.01 m/s 只交付 164.9 ✗
                    //     ⇒ 换回 MJ 的形式（无几何分支、良态）；精度交给收口微调（`trimTarget*`）✓。
                    if (group.burnArcDvAdapter.sqrMagnitude > 0.0 && pm.owner != PlanOwner.Executor)
                    {
                        // ★★ **靶的参考轨道：优先用计划自带的**（2026-09-21，两冲量转移的第二发）。
                        //   上游的节点自带宽义"Δv 是在哪条轨道上算的"（`node.patch` / `nextPatch`），
                        //   我们的 `PlannedManeuver.resolvedRefOrbit` 就是它的对应物。
                        //   对**第一发**它与 `burnPreBurnOrbit` 等价（都是点火前那条 ⇒ 行为逐位不变）；
                        //   对**第二发**（到达刹车）它必须是**转移轨道**，否则靶会算成
                        //   "从点火前轨道推到到达时刻再加 Δv"，方向与幅值双双是错的 ✗。
                        (DVector3 trimRN, DVector3 trimVN) = pm.hasResolvedRefOrbit
                            ? pm.resolvedRefOrbit.GameFrameStateAtUT(group.burnArcNodeUt)   // 出边口（批6 S2）
                            : group.burnPreBurnOrbit.GameFrameStateAtUT(group.burnArcNodeUt);
                        DVector3 trimVAfter = trimVN + group.burnArcDvAdapter;   // 两系同轴（P4）⇒ 直传
                        DVector3 hVec = DVector3.Cross(trimRN, trimVAfter);
                        group.trimTargetA = OrbitMath.SemiMajorAxis(trimRN, trimVAfter, ovSeed.mu);
                        group.trimTargetH = hVec.magnitude;
                        group.trimTargetHVec = hVec;
                        group.trimHasTarget = group.trimTargetA > 0.0 && group.trimTargetA < 1e12
                            && group.trimTargetH > 0.0;
                        // 执行器的靶（MJ 口径）：同一份意图轨道的**速度**在节点处 ⇒ 不需要 (a,h) 那套几何
                        group.burnTargetV = trimVAfter;
                        group.burnHasTargetV = true;
                    }
                }
                group.burnDiagTick = physicsTick;
                group.burnDiagRemaining = group.remainingBurnDV;
                PhysicsLogMessage($"[燃烧·诊断] G{group.GroupId} 点火 tick={physicsTick:F0} 节点={pm.executeTick} 偏移={physicsTick - pm.executeTick:F0}s（居中应为 −{burnSecForCenter / 2.0:F0}s）｜燃烧时长={burnSecForCenter:F0}s");
                LogRendezvousTrack(group, "点火前");   // 交会轨迹读数：点火前的"距目标/相对速度"

                // 点火残留角明显非零 ⇒ 明说"对准时间不够"（而不是只给一个裸角度让人猜）
                double ignAngle = MainAxisBurnAngleDeg(group, group.burnDirectionSystem);
                if (ignAngle > 5.0)
                {
                    double usable = AlignFeasibility.UsableAlignSeconds(ManeuverPreBurnLookaheadTicks, mEst.BurnSeconds);
                    PhysicsLogWarning($"[Maneuver] G{group.GroupId} 带角度点火：残留 {ignAngle:F1}°（可用对准 {usable:F0}s、按动量轮 {group.MaxAngularRate * Mathf.Rad2Deg:F1}°/s 最多转 {usable * group.MaxAngularRate * Mathf.Rad2Deg:F0}°）—— 机动排得太近，或被“燃烧居中”吃掉了时间。");
                }
                PhysicsLogMessage($"[Maneuver] Group {group.GroupId} started gradual burn! dv={dV.magnitude:F1} m/s remaining={remaining} 主推轴与燃烧方向夹角={MainAxisBurnAngleDeg(group, group.burnDirectionSystem):F1}° 预计燃烧={mEst.BurnSeconds:F0}s {longBurn}");
                LogNonRootBurnState(group, physicsTick, "点火前");   // 批5.B 探针（见方法注释）
            }
            PerfProbe.ApplySubClockEnd(PerfProbe.ApplySubManeuver, apManeuver);

            // ── 交会/接近引导（精确交会：固定到达时刻；近距离接近：动态到达时刻）──
            // ★ 分段计时（2026-09-20）：实测尖峰 19.2 ms（均值 0.19 ms 的约 100 倍）来源未知
            //   ⇒ 先把"引导整段"圈起来：**尖峰在引导内**（阶梯 / 终端 CW / 律）还是**在引导外**（物理/GC）。
            //   与 `[步耗时]` 同一把尺 ⇒ 两行一对照就能二分。
            // ★ 2026-10-01：主循环应用段到此结束；引导段的值同时累进 `PerfProbe.PhaseGuidance`（步尖峰行直接读）。
            PerfProbe.PhaseClockEnd(PerfProbe.PhaseApply, phApply);
            {
                var guidSw = System.Diagnostics.Stopwatch.StartNew();
                UpdateRendezvousGuidance(physicsTick);
                guidSw.Stop();
                PerfProbe.PhaseClockAdd(PerfProbe.PhaseGuidance, guidSw.ElapsedTicks);
                if (Prefs.DevMode && guidSw.Elapsed.TotalMilliseconds > 2.0)
                    PhysicsLogMessage($"[交会引导·耗时] 整段 {guidSw.Elapsed.TotalMilliseconds:F1} ms（t={physicsTick:F0}）");
            }
        }

        // 引导恢复阶梯的节流表（重规划要跑毫秒级扫描，别每步都来）
        private Dictionary<int, double> guidanceRecoverNextTick = new();

        /// <summary>
        /// S1 重规划（时间当自由变量）：从当前状态重新找一次"等待 + 转移"的计划，
        /// 排队成新的出发段机动并重挂引导（新到达时刻）。找不到就返回 false，由调用方降级。
        /// 与 MechJeb 同思路：计划被有限燃烧打偏时，**重算并等下一个窗口**，而不是用越来越大的修正去追。
        /// </summary>
        private bool TryRecoverRendezvousPlan(SpaceEntityGroup group, SpaceEntityGroup target, DVector3 aimOffset,
            double gm, double physicsTick, DVector3 r1Rel, DVector3 v1Rel, double causeDv)
        {
            if (group == null || target == null) return false;
            // 节流 60s：扫描是 O(几百次 Lambert)，只在真的需要时跑
            if (guidanceRecoverNextTick.TryGetValue(group.GroupId, out double nextTick) && physicsTick < nextTick)
                return false;
            guidanceRecoverNextTick[group.GroupId] = physicsTick + 60.0;

            var (remainingDv, _, _, _) = GetGroupDeltaV(group);
            double budget = Math.Max(remainingDv * 0.6f, 0.0);
            if (budget <= 1.0) return false;

            double rRef = OrbitMath.SemiMajorAxis(r1Rel, v1Rel, gm);
            var plan = OrbitPlanner.PlanRecovery(r1Rel, v1Rel, physicsTick,
                tick => TryPredictTargetAtTick(target, tick, out var p, out var v)
                    ? (p + aimOffset, v)
                    : default,
                gm, GetBodySafeRadius(group.CelestialBodyId), rRef,
                group.rendezvousPrograde, budget);
            if (!plan.Valid)
            {
                // 无解时给一条"相位优先"的量化建议（S3）：Δv 与圈数成反比，比硬追便宜一个量级
                double phaseErr = PhaseErrorRadians(group, target, gm);
                var ph = OrbitPlanner.PlanPhasing(group.positionBody, group.velocityBody, gm, phaseErr);
                PhysicsLogMessage($"[Guidance] Group {group.GroupId} 重规划无解（预算 {budget:F0} m/s，原修正量 {causeDv:F0} m/s）｜相位差 {phaseErr * Mathf.Rad2Deg:F1}°，相位规划建议：{(ph.Valid ? $"切向 {ph.OutDv.magnitude:F0} m/s 进相位轨道滑行 {ph.Revs} 圈（共 {ph.TotalDv:F0} m/s，滑行 {ph.CoastSeconds:F0}s）" : "相位差过小或无解")}");
                return false;
            }

            // 排队新出发段：分量与惯性方向都要填（点火时 dvMag 走分量、实际烧走 plannedDvBody）
            DVector3 rDep = OrbitMath.GetPositionAtTimeDelta(r1Rel, v1Rel, plan.WaitSeconds, gm);
            DVector3 vDep = OrbitMath.GetVelocityAtTimeDelta(r1Rel, v1Rel, plan.WaitSeconds, gm);
            OrbitMath.DeltaVSystemToComponents(rDep, vDep, plan.DepartureDv, out double rad, out double tan, out double norm);
            double arrivalTick = physicsTick + plan.WaitSeconds + plan.TransferSeconds;
            QueueGroupManeuver(group.GroupId, new SpaceEntityGroup.PlannedManeuver
            {
                radialDV = (float)rad,
                tangentialDV = (float)tan,
                normalDV = (float)norm,
                executeTick = (int)Math.Round(physicsTick + plan.WaitSeconds),
                plannedDvBody = plan.DepartureDv,
                active = true,
                armRendezvousGuidance = true,   // 点火后重新挂上引导（新到达时刻）
            });
            // QueueManeuver 会清掉引导 ⇒ 按新计划重挂（与 RendezvousPlanner 的确认顺序一致）
            group.RegisterRendezvousGuidance(target.GroupId, arrivalTick, group.rendezvousPrograde, group.rendezvousUseNetworks);
            PhysicsLogMessage($"[Guidance] Group {group.GroupId} 计划重规划：等待 {plan.WaitSeconds:F0}s + 转移 {plan.TransferSeconds:F0}s，出发 ΔV {plan.DepartureDv.magnitude:F0} m/s（到达 ΔV {plan.ArrivalDv:F0} m/s，总 {plan.TotalDv:F0} m/s）");
            Messages.Message($"Group {group.GroupId}：原交会计划已不可行，已自动重规划（等待 {plan.WaitSeconds:F0}s 后出发）", MessageTypeDefOf.NeutralEvent, false);
            return true;
        }

        /// <summary>
        /// S4 换点烧（修正放节点）：当前点烧会撞行星，但同一修正放到**下一个近/远地点**可能既安全又更省。
        /// 找一个这样的点 → 排成一条定时机动（走既有队列：预对准 + 燃烧居中 + 工质检查），引导让位等它执行。
        /// </summary>
        private bool TryScheduleCorrectionAtApsis(SpaceEntityGroup group, SpaceEntityGroup target, DVector3 aimOffset,
            double gm, double physicsTick, DVector3 dvNow, double safeRadius)
        {
            if (group == null || target == null || !group.HasRendezvousGuidance || group.rendezvousIsApproach)
                return false;                                  // 接近模式没有固定到达时刻，不走这条
            double arrivalTick = group.rendezvousArrivalTick;
            if (!TryPredictTargetAtTick(target, arrivalTick, out var r2Rel, out _)) return false;
            DVector3 r2Aim = r2Rel + aimOffset;
            TransferGeometry geom = group.rendezvousPrograde ? TransferGeometry.ShortWay : TransferGeometry.LongWay;

            DVector3 r1Rel = group.positionBody, v1Rel = group.velocityBody;
            double[] candidates = [OrbitMath.GetTimeToPeriapsis(r1Rel, v1Rel), OrbitMath.GetTimeToApoapsis(r1Rel, v1Rel)];
            for (int i = 0; i < candidates.Length; i++)
            {
                double dt = candidates[i];
                if (!(dt > 1.0)) continue;                     // 已经在节点上（或算不出）
                double tofA = arrivalTick - (physicsTick + dt);
                if (tofA <= 1.0) continue;
                DVector3 rA = OrbitMath.GetPositionAtTimeDelta(r1Rel, v1Rel, dt, gm);
                DVector3 vA = OrbitMath.GetVelocityAtTimeDelta(r1Rel, v1Rel, dt, gm);
                DVector3 viA;
                try { (viA, _) = Gooding.Solve(gm, rA, r2Aim, tofA, geom); }
                catch (Exception) { continue; }
                DVector3 dvA = viA - vA;
                // 只有"那个点更省 **且** 那里安全"才值得等（否则不如就地裁剪/重规划）
                if (dvA.magnitude >= dvNow.magnitude) continue;
                if (!OrbitMath.IsOrbitSafe(rA, vA + dvA, safeRadius, gm)) continue;

                OrbitMath.DeltaVSystemToComponents(rA, vA, dvA, out double rad, out double tan, out double norm);
                QueueGroupManeuver(group.GroupId, new SpaceEntityGroup.PlannedManeuver
                {
                    radialDV = (float)rad,
                    tangentialDV = (float)tan,
                    normalDV = (float)norm,
                    executeTick = (int)Math.Round(physicsTick + dt),
                    plannedDvBody = dvA,
                    active = true,
                    armRendezvousGuidance = true,
                });
                group.RegisterRendezvousGuidance(target.GroupId, arrivalTick, group.rendezvousPrograde, group.rendezvousUseNetworks);
                PhysicsLogMessage($"[Guidance] Group {group.GroupId} 当前点修正会撞行星 → 改排到{(i == 0 ? "近地点" : "远地点")}（T+{dt:F0}s）：ΔV {dvA.magnitude:F0} m/s（当前点需 {dvNow.magnitude:F0} m/s）");
                return true;
            }
            return false;
        }

        /// <summary>
        /// 降级为滚动接近（S1 的兜底）：把"冻结到达时刻 + 单脉冲修正"换成"tof = 距离/限速、修正量天然有界"
        /// 的接近模式——这是本库本来就有的 MechJeb 式滚动回路，只是原先两个模式之间没有这个台阶。
        ///
        /// ⚠ **降级阶梯必须有终点**（2026-09-17 实测教训）：已经处于接近模式时再降一次，就是
        /// "每检查周期重挂一次引导 + 重算一次不可行的 Lambert" ⇒ **无限循环刷日志**
        /// （实测 755 轮、每轮 2 行，同时永不收敛也永不告诉玩家）。到终点就如实放弃并通知玩家。
        /// </summary>

        /// <summary>
        /// 引导修正烧的**落地段**（两条律共用）：死区 → 可行性 → 撞行星保护 → 执行器选择 → StartBurn。
        ///
        /// 抽出来的理由：新远场律（<see cref="RendezvousGuidanceLaw"/>）要**原样继承**旧路径的全部
        /// 保护（工质可行性、撞行星饱和裁剪/换点、圆轨解析模式退出、RCS/主推分发）。各写一份
        /// 就是两处需要同步的安全逻辑 —— 漏一处是静默失效，不是崩溃。
        /// </summary>
        /// <param name="inTerminal">终端段（决定死区分支是否就地完成交会 = <paramref name="completeOnDeadband"/>）。</param>
        /// <param name="completeOnDeadband">死区即"交会完成"（旧路径的终端语义）；新律自己判完成，传 false。</param>
        /// <param name="tof">剩余时间（仅日志）。</param>
        /// <param name="missM">预测脱靶量（仅日志，可 NaN）。</param>
        /// <param name="tag">日志标签（"(terminal)" / "(approach)" / ""）。</param>
        /// <param name="newLawMode">本段由**新律**驱动。它同时决定两件事：
        /// ① 不走旧路径的重规划（"固定到达时刻 + 单弧 Lambert"会把新律拽回旧提法）；
        /// ② 不可行时**不降级到滚动接近**——那是给"近距离目标"的引擎，对远目标会算出
        ///    "限速 167 小时 + 一次 3828 m/s 的 Lambert 拦截"这种没道理的账单（实测循环 755 轮）。
        ///    新律宁可如实中止并告诉玩家。</param>
        /// <param name="deadbandMps">点火死区（m/s）。⚠ **两条律不能共用一个常数**：
        /// 旧路径的 2 m/s 是给"数百 m/s 级修正"用的；新律每周期只交付 `aMax×dt`，
        /// 低推力船（aMax≈0.1 m/s²）每周期就是 1 m/s 级 ⇒ 用 2 m/s 死区会把整条腿的
        /// 相位机动**全部吃掉**，表现为"律在算、船不动"的静默失效。</param>
        private void ApplyGuidanceCorrection(
            SpaceEntityGroup group, SpaceEntityGroup target, DVector3 aimOffset,
            double gm, double physicsTick, DVector3 r1Rel, DVector3 v1Rel, DVector3 dv,
            bool inTerminal, bool completeOnDeadband, double tof, double missM, string tag,
            bool newLawMode, double deadbandMps)
        {
            // ★★ **引导修正烧的唯一收口（"MJ 那条路在走时，我们自己的东西一律不落地）**
            //   —— 2026-09-21 审计：这条有**三个**调用点（旧路径 / 远场新律 / 终端 CW），
            //   而我的门只加在“远场新律”那一段 ⇒ 终端那条从分派块落下来时照样开烧
            //   （实测：76 发、**2321 m/s**）。放在这里 = 不依赖调用方各自记得加门（本仓库的"唯一算式/唯一收口"纪律）。
            //   ❌ 反例链条：trim（42 次）· 远场修正烧（1036 m/s）· 终端（2321 m/s）——
            //   都是“我们的机制把自己当成**默认可用的兜底**” ⇒ 阶梯的每一个空档都被填上 ✗。
            if (group.ladderOwnsFarField) return;
            if (dv.magnitude < deadbandMps)
            {
                // 修正量可忽略：若正在烧修正 burn → 当前修正已多余，中断（防过烧）
                if (group.HasActiveBurn)
                    InterruptCorrectionBurn(group);
                // 终端：相对速度已匹配（≤ 死区）→ 交会完成（提前于"到达点已过"）
                if (completeOnDeadband)
                {
                    PhysicsLogMessage($"[Guidance] Group {group.GroupId} terminal complete: relVel={dv.magnitude:F1} m/s tof={tof:F0}s");
                    Messages.Message($"Group {group.GroupId} 交会完成（相对速度已匹配）",
                        MessageTypeDefOf.TaskCompletion);
                    group.ClearRendezvousGuidance();
                }
                return;
            }

            // ── 修正 burn 打断重烧：方向大变（>30°）→ 重烧；否则让当前 burn 继续 ──
            // 避免修正过期：烧中重新评估，若轨迹变化导致修正方向偏离，立即换新解。
            if (group.HasActiveBurn)
            {
                double curDot = DVector3.Dot(group.burnDirectionSystem.normalized, dv.normalized);
                if (curDot >= Math.Cos(30f * Mathf.Deg2Rad))
                    return; // 方向没大变 → 继续当前烧（不重复对准/浪费）
                InterruptCorrectionBurn(group);
                PhysicsLogMessage($"[Guidance] Group {group.GroupId} correction burn replanned: dv={dv.magnitude:F1} m/s (direction changed)");
            }

            // 可行性（继承出发机动的工质网络）
            var src = GetGroupPropulsionSource(group);
            double mDry = GetGroupMass(group, null);
            // src 非空凭据：null ⇒ networks 实参为 null ⇒ Estimate 在 active.Count==0 处早退（BurnCalculator.cs:78），不触 src
            var est = BurnCalculator.Estimate((float)dv.magnitude, (float)mDry, src!,
                src != null ? src.Networks : null, group.rendezvousUseNetworks);
            double safeRadius = GetBodySafeRadius(group.CelestialBodyId);

            if (!est.Feasible)
            {
                // 原计划已不可做（修正量失控 / 工质不够）→ **不终止**，走恢复阶梯：
                //   ① 重规划（等待 + 转移，时间当自由变量 = MechJeb 的"重算并等窗口"）
                //   ② 退化为滚动接近（有界收敛，永远有出路）
                PhysicsLogMessage($"[Guidance] Group {group.GroupId} correction infeasible: dv={dv.magnitude:F1} m/s 需 {est.RequiredPropellant:F0} kg，可达上限 {est.MaxDeltaV:F0} m/s → 尝试重规划");
                if (!newLawMode
                    && TryRecoverRendezvousPlan(group, target, aimOffset, gm, physicsTick, r1Rel, v1Rel, dv.magnitude))
                    return;
                if (newLawMode)
                {
                    GiveUpRendezvous(group, target, aimOffset, "工质不足以完成修正");
                    return;
                }
                DegradeToApproach(group, target, aimOffset, "修正不可行且重规划无解");
                return;
            }

            // 撞行星保护：修正烧后轨道近地点不低于安全半径。
            // 不再"整轮跳过"（旧行为死锁的根源）：先做**饱和裁剪**（S2，能烧多少烧多少），
            // 再尝试**换点烧**（S4，排到下一个近/远地点 —— MechJeb 的"修正放节点"），
            // 都不行才重规划 / 降级。
            if (!OrbitMath.IsOrbitSafe(r1Rel, v1Rel + dv, safeRadius, gm))
            {
                double safeK = RendezvousCore.MaxSafeDvScale(r1Rel, v1Rel, dv, safeRadius, gm);
                if (safeK >= 0.05)
                {
                    var clipped = dv * safeK;
                    PhysicsLogMessage($"[Guidance] Group {group.GroupId} 修正会掉高度 → 安全裁剪至 {safeK * 100.0:F0}%（{dv.magnitude:F1}→{clipped.magnitude:F1} m/s）：每轮推进一点，不放空等窗口");
                    dv = clipped;
                }
                else if (TryScheduleCorrectionAtApsis(group, target, aimOffset, gm, physicsTick, dv, safeRadius))
                {
                    return;
                }
                else if (!newLawMode
                    && TryRecoverRendezvousPlan(group, target, aimOffset, gm, physicsTick, r1Rel, v1Rel, dv.magnitude))
                {
                    return;
                }
                else if (newLawMode)
                {
                    // ⚠ 新律在"烧不动"时的正确动作是**这一轮不点火**，不是中止：
                    //   撞行星保护在 δn 上设了上限（LEO 缩轨只能缩到大气层边缘 ⇒ δn_max≈6.3e-5 rad/s
                    //   ⇒ 一圈能收 ≈20° 相位）。要收更大的相位差，律会一路饱和、被反复钳制，
                    //   而**船此刻正停在那个物理上限的相位轨道上、按最大速率收相位** ——
                    //   此时中止等于把正在正常工作的交会掐死（2026-09-17：这条不补上，
                    //   "一圈交会"遇到 Δφ>20° 会立刻被误判成失败）。
                    if (DebugDetailedSteering)
                    {
                        PhysicsLogMessage($"[NewLaw] Group {group.GroupId} 撞行星保护钳制（safeK<5%）：本轮不点火，按物理速率继续收相位");
                    }
                    return;
                }
                else
                {
                    DegradeToApproach(group, target, aimOffset, "修正会撞行星且无处可烧");
                    return;
                }
            }

            // ⚠ 任何引导烧都必须先**交还物理权威**（ECC-3）：圆轨群组的位置/速度每步由
            // GetCircularPositionAtTick/GetCircularVelocityAtTick 重算 ⇒ 冲量（pendingImpulse）会被静默抹掉。
            // 机动点火路径同样先 RequirePhysics（preserveOrbitKeeping 保留计划刻意开的轨道保持），
            // 引导修正烧此前漏了这一步 ⇒ "登记即生效"的滚动接近对圆轨船完全无效（两艘放置船互相接近会原地不动，且日志全绿）。
            bool wasCircularForGuidance = group.IsCircularOrbit;
            group.RequirePhysics(physicsTick, "guidance correction", preserveOrbitKeeping: group.HasOrbitKeeping);
            if (wasCircularForGuidance)
                PhysicsLogMessage($"[Guidance] Group {group.GroupId} 退出圆轨解析模式（修正烧要真的改轨道）");

            // 修正 burn 使用任务网络（继承出发机动的工质选择）；执行机构沿用既有 15 s 窗口判据。
            var rcsMc = group.GetLinkedMapComp();
            bool useRcs = false;
            if (!group.propulsionSelection.enabledNetworkRcsOnly && rcsMc != null && rcsMc.HasRcs)
            {
                double rcsMass = GetGroupMass(group, rcsMc);
                double aRcs = rcsMc.RcsTotalThrust / Math.Max(rcsMass, 1.0);
                useRcs = BurnExecutorPolicy.UseRcs(dv.magnitude, aRcs);
            }
            var plan = new ManeuverPlan
            {
                dv = dv,
                networks = group.rendezvousUseNetworks != null
                    ? ManeuverNetworkMode.Explicit : ManeuverNetworkMode.InheritPlayer,
                useNetworks = group.rendezvousUseNetworks,
                useRcs = useRcs,
                isCorrection = true,
            };
            if (!BeginBurn(group, in plan))
            {
                Log.Message($"[Guidance] Group {group.GroupId} 修正点火被拒（控制核心/欠电）dv={dv.magnitude:F1} {tag}");
                return;
            }
            if (PerfProbe.Enabled) eccLedger.RecordCorrection();
            group.rendezvousLastBurnTick = physicsTick; // 冷却：烧完等一个冷却期再评估
            if (trackedManeuvers.ContainsKey(group.GroupId))
                trackedManeuvers[group.GroupId] = new ManeuverTracker { ExecutePhysicsTick = physicsTick, IsActive = true };
            PhysicsLogMessage($"[Guidance] Group {group.GroupId} correction burn started: dv={dv.magnitude:F1} m/s miss={missM:F0}m tof={tof:F0}s rcs={group.burnUseRcs} {tag}");
        }

        /// <summary>
        /// **交会引导的游戏侧入口**（"NewLaw" 这个措辞是命名债，见 <see cref="UseNewRendezvousLaw"/> 的说明）。
        ///
        /// ⚠ 2026-09-28 更正：本文原写"与纯测试台架共用 `RendezvousGuidanceLaw.Compose`"——**已过期**。
        ///   那套自制远场律（含 5% CW 终端）已于 2026-09-22 由用户裁定作废并整段删除；
        ///   现在驱动计划的是**交会阶梯**（`RendezvousLadder`，日志打 `[阶梯]` 行）。
        ///   本函数现在的职责是：**完成判据 + 收尾捷径 + 与旧路径共用的落地段**。
        ///
        /// 执行器口径（与台架/阶梯的差异都在这里）：
        ///   · 台架是每物理步节流执行（Δv 按步分批）；游戏侧 <c>StartBurn</c> 是**原子脉冲**
        ///     （满推力烧完为止）⇒ 本函数在烧的期间**不再发新烧**，避免重复交付；
        ///   · dt = 控制周期 <see cref="NewLawControlDt"/>，给出的 |Δv| ≤ aMax×dt ⇒ 满推力能在一个周期内烧完。
        ///
        /// 完成判据走 <see cref="SpaceEntityGroup.IsRendezvousGoalMet"/>（**目的**口径：距离 + 相对速度两项，
        /// 见 `EffectiveRendezvousGoal`），取代旧路径"到达点已过即完成"的静默假成功（旧口径不看距离，见审查 D4）。
        /// </summary>
        /// <summary>终端律参数（柔档 = 离线判据量出来的默认：τ=600 s、接近率上限 20 m/s；见 `TerminalRendezvousLaw` 类注释的取舍表）。</summary>
        /// <summary>
        /// **终端律的门与收口 = 全部沿用既有口径**（2026-10-01 第二版；用户："保留新律的思路，到位门/停下门用原来的"）：
        /// · 入口距离 = 阶梯 `Intercept` 级**同一个门** `r / CloseRadiusDiv`（= `RendezvousLadder.InterceptRegimeDiv` 的口径）；
        /// · 入口速度 = 阶梯 `Params.MaxClosingSpeed`（上游值 100 m/s）；
        /// · 收口（到位）= 既有**到位门** `group.EffectiveRendezvousGoal.distanceTol` + 阶梯自己的完成速度上限 `DoneRelVel`。
        /// ⚠ 第一版自造了 50 km / 300 m/s / 300 m / 2 m/s 四道阈值 —— **那是第三套权威**，已按用户裁定撤掉。
        /// </summary>
        private static TerminalRendezvousLaw.Params TerminalParamsFor(SpaceEntityGroup group, double rMag,
            double relSpeed, double aMax)
        {
            var p = new TerminalRendezvousLaw.Params();
            // ★★ **可变门 = 减速距离**（2026-10-01 用户裁定："进入末端的距离应该是以规划时的加速度计算的减速距离"）：
            //   `d_brake = k · v² / (2a)`（`a` = `EstimateMaxAcceleration`，**规划时**算）。
            //   物理依据（本库实测）：低推力档 a≈0.3 m/s² 时，50 m/s 进场要飞 4.2 km 才刹得住 ⇒ **进场速度决定终端账单**；
            //   所以"什么时候进末端"必须由**这条船现在还刹不刹得住**给出，而不是一个对低推力船天然不公的固定数。
            const double K = 2.0;                                          // 安全系数（= 用户说的"2 倍"）
            double dBrake = aMax > 0.0 ? K * relSpeed * relSpeed / (2.0 * aMax) : 0.0;
            //   进场门取"减速距离"与既有近距门（r/25）的**较大者**：**宁可早接管，不可晚**（晚=刹不住 ✗）
            p.GateDistance = Math.Max(Math.Max(dBrake, rMag / 25.0), 1.0);
            p.GateRelVel = 100.0;                                          // = 阶梯 MaxClosingSpeed（上游值）
            // 斩杀线同族：**当下还刹得住就算到了** ⇒ 停下时（v→0）自动退化回用户裁定的 2 km ✓
            double dKill = aMax > 0.0 ? K * relSpeed * relSpeed / (2.0 * aMax) : 0.0;
            p.SettledDistance = Math.Max(group.EffectiveRendezvousGoal.distanceTol, dKill);
            p.SettledRelVel = 1.0;                                         // = 阶梯 DoneRelVel（完成判据的相对速度上限）
            return p;
        }

        /// <summary>
        /// **终端律合成单节点计划**（2026-10-01 接线）：把 `TerminalRendezvousLaw` 的 Δv 交给**既有的修正烧通道**
        /// （`ApplyGuidanceCorrection`，调用点见 `RunNewRendezvousLaw` 的 `terminalActive` 分支 ——
        /// 小量走 RCS / 死区 / 圆轨退出**全在那里面**）。
        ///
        /// 返回 `null` = **本拍不发**（未到 `GuidanceTerminalCheckInterval` 节拍）；
        /// "Δv 太小也不发"那道检查在**调用点**（`dvT.magnitude &lt; GuidanceBurnDeadband` ⇒ 直接 return）。
        /// ⚠ 系：相对状态（`relPos/relVel`）与目标的 `r2Rel/v2Rel` 都在**同一个局部系**（调用方已保证同中心天体）；
        ///   批4 P4"两系同轴 ⇒ 换系恒等"⇒ 算出来的 Δv 直接就是适配层系的向量 ✓
        /// </summary>
        private DVector3? BuildTerminalDv(SpaceEntityGroup group, SpaceEntityGroup target,
            DVector3 relPos, DVector3 relVel, double relDist, double relSpeed, double gm,
            DVector3 r2Rel, DVector3 v2Rel, double physicsTick, TerminalRendezvousLaw.Params tp)
        {
            if (physicsTick < group.terminalNextTick) return null;      // 节拍未到
            group.terminalNextTick = physicsTick + GuidanceTerminalCheckInterval;   // 用**既有的终端闭环节拍**（10 s）

            // 目标局部 RTN 基（x 径向向外、y 沿迹、z 面外）
            DVector3 rHat = r2Rel.normalized;
            DVector3 hHat = DVector3.Cross(r2Rel, v2Rel).normalized;
            DVector3 tHat = DVector3.Cross(hHat, rHat);

            DVector3 relPosRtn = new DVector3(DVector3.Dot(relPos, rHat), DVector3.Dot(relPos, tHat), DVector3.Dot(relPos, hHat));
            DVector3 relVelRtn = new DVector3(DVector3.Dot(relVel, rHat), DVector3.Dot(relVel, tHat), DVector3.Dot(relVel, hHat));
            double rTgtMag = r2Rel.magnitude;
            if (!(rTgtMag > 1.0)) return null;
            double n = Math.Sqrt(gm / (rTgtMag * rTgtMag * rTgtMag));

            DVector3 dvRtn = TerminalRendezvousLaw.ComputeDv(relPosRtn, relVelRtn, n, GuidanceTerminalCheckInterval, tp);
            double dvMag = dvRtn.magnitude;
            DVector3 dv = dvRtn.x * rHat + dvRtn.y * tHat + dvRtn.z * hHat;   // 回惯用系（P4：换系恒等）
            PhysicsLogMessage($"[终端律] G{group.GroupId} 算得 Δv={dvMag:F2} m/s（{(dvMag < GuidanceBurnDeadband ? "低于死区 ⇒ 不发" : "交既有修正烧通道")}）｜dist={relDist:F0} m｜相对速度={relSpeed:F2} m/s｜R/T/N={dvRtn.x:F2}/{dvRtn.y:F2}/{dvRtn.z:F2}");
            return dv;
        }

        private void RunNewRendezvousLaw(
            SpaceEntityGroup group, SpaceEntityGroup target, DVector3 aimOffset,
            DVector3 r1Rel, DVector3 v1Rel, double physicsTick)
        {
            // 修正烧在飞：等它烧完（游戏侧的烧是原子脉冲，不像台架每步节流）
            if (group.HasActiveBurn) return;
            if (physicsTick < group.rendezvousLastCheckTick + NewLawControlDt) return;
            group.rendezvousLastCheckTick = physicsTick;

            if (!TryPredictTargetAtTick(target, physicsTick, out var r2Rel, out var v2Rel)) return;
            DVector3 rTgt = r2Rel + aimOffset;

            double gm = GetBodyGM(group.CelestialBodyId);
            double aMax = EstimateMaxAcceleration(group);
            if (!(gm > 0.0) || !(aMax > 0.0) || !(r1Rel.magnitude > 1.0)) return;

            DVector3 relPos = r1Rel - rTgt;
            DVector3 relVel = v1Rel - v2Rel;
            double relDist = relPos.magnitude;
            double relSpeed = relVel.magnitude;
            double rMag = r1Rel.magnitude;
            // 点火死区按**本船每周期能交付的 Δv** 定（见 NewLawDeadbandFraction 的说明）
            double deadband = Math.Max(NewLawDeadbandFraction * aMax * NewLawControlDt, 1e-3);

            // ══════════════════════════════════════════════════════════════════════════════════
            // **近场终端律的准入（2026-10-01）**：相对位置 + 相对速度同时进粗门 ⇒ **终端接管**（粘滞 + 2× 迟滞）。
            //   为什么在**这里**（`RunNewRendezvousLaw` 的开头）：这条路是唯一"阶梯优先、连续律兜底"的统一入口，
            //   现场失败那条（地球·低推力：Intercept×56、2↔21 km 极限环、烧干）正是走的它 ⇒ 接管点就在阶梯之前。
            //   为什么接管后**不许回阶梯**（粘滞）：2026-09-20 实测过"归属来回插队"（两套机制交替上场、日志自相矛盾）
            //   ⇒ 模式必须粘滞到收口或超迟滞门；同族教训见 `SpaceEntityGroup.ladderOwnsFarField` 的注释。
            // ══════════════════════════════════════════════════════════════════════════════════
            bool terminalActive = false;
            if (group.terminalLawEnabled && target.CelestialBodyId == group.CelestialBodyId)
            {
                TerminalRendezvousLaw.Params tParams = TerminalParamsFor(group, rMag, relSpeed, aMax);
                bool gated = TerminalRendezvousLaw.GateMet(relDist, relSpeed, tParams);
                if (!group.terminalMode && gated)
                {
                    group.terminalMode = true;
                    PhysicsLogMessage($"[终端律] G{group.GroupId} **切入**（位置+速度联合）：dist={relDist:F0} m（门 {tParams.GateDistance:F0}）｜相对速度={relSpeed:F2} m/s（门 {tParams.GateRelVel:F0}）｜**减速距离门**（2v²/2a，a={aMax:F3} m/s² ⇒ {2.0 * relSpeed * relSpeed / (2.0 * Math.Max(aMax, 1e-9)):F0} m）");
                }
                else if (group.terminalMode
                         && (relDist > tParams.GateDistance * tParams.HysteresisFactor
                             || relSpeed > tParams.GateRelVel * tParams.HysteresisFactor))
                {
                    group.terminalMode = false;
                    PhysicsLogMessage($"[终端律] G{group.GroupId} **退出**（超迟滞门 {tParams.HysteresisFactor:F0}×）：dist={relDist:F0} m｜相对速度={relSpeed:F2} m/s ⇒ 交回阶梯");
                }

                if (group.terminalMode)
                {
                    if (TerminalRendezvousLaw.Settled(relDist, relSpeed, tParams))
                    {
                        group.terminalMode = false;
                        PhysicsLogMessage($"[终端律] G{group.GroupId} **收口**：dist={relDist:F0} m｜相对速度={relSpeed:F2} m/s ⇒ 交回完成判据");
                    }
                    else terminalActive = true;
                }
            }

            // ── 完成（判据 = **目的**；唯一求值口 = `SpaceEntityGroup.IsRendezvousGoalMet`）──
            //   ⚠ 走统一口而不是直接 `IsMet`：相位目的要算有符号相位差与半长轴差，
            //     那些量在这里拼一次、在那里又拼一次就会两套口径（本会话的老毛病）。
            bool goalMet = group.IsRendezvousGoalMet(target, gm, out double phaseErrDeg);

            // ★★ 2026-09-28 **修死代码**（用户："收尾捷径这次没触发，再检查"）：
            //   下面那段「收尾捷径」原先排在完成分支**之后**，而它自己又要求 `goalMet` 为真
            //   ⇒ 到达判据一成立就被完成分支 `return` 掉 ⇒ 走到捷径时 `goalMet` **必为 false**
            //   ⇒ **这条机制从未触发过**（日志里连它那两条提示都从没出现过 ✓ 本次交会也是）。
            //   ⚠ 我上一轮把"没触发"解释成"判据还没成立、没轮到它"——**那是错的**，它根本不可能成立。
            //   ⇒ 把关口提到完成分支**之前**：判据仍是"到位（`goalMet`）"，只多问一句
            //   "残余相对速度能不能被**一个物理步**抹平"：能就走捷径（严格共速、省掉整条控制链），
            //   不能就走普通完成分支 —— 两者都是"完成"，交会语义不变。
            double shortcutStepDv = group.HasActiveBurn
                ? 0.0
                : EstimateMaxAcceleration(group) * UPDATE_INTERVAL_TICKS;
            bool shortcutApplies = goalMet && shortcutStepDv > 0.0 && relSpeed <= shortcutStepDv;

            if (goalMet && !shortcutApplies)
            {
                // ⚠ "已到位但引擎吃不掉残余"必须说出来（原在捷径段落里，2026-09-22 立、2026-09-28 折到这里，
                //   因为捷径一旦走到这里就必然不适用）：低推力档实测 `dist=246 m / relVel=2.5 m/s`
                //   而一步只能给 2.27 m/s ⇒ 否则看日志的人只能猜"为什么没走捷径"。
                //   语义上这**不是失败**：到达判据才是完成判据，捷径只是快速路径。
                if (shortcutStepDv <= 0.0 || relSpeed > shortcutStepDv)
                    PhysicsLogMessage($"[Guidance] Group {group.GroupId} 已到位（dist={relDist:F0} m）但残余相对速度 {relSpeed:F3} m/s 超过一步可给 {shortcutStepDv:F3} m/s（a_full×dt，含 RCS）⇒ 捷径不适用，走普通完成路径");

                PhysicsLogMessage($"[Guidance] Group {group.GroupId} rendezvous complete（阶梯引导）: dist={relDist:F0}m relVel={relSpeed:F2} m/s｜目的={group.EffectiveRendezvousGoal}｜相位差={(double.IsNaN(phaseErrDeg) ? "—" : $"{phaseErrDeg:+0.0;-0.0;0}°")}");
                Messages.Message($"Group {group.GroupId} 交会完成（距离 {relDist:F0} m，相对速度 {relSpeed:F2} m/s）", MessageTypeDefOf.TaskCompletion);
                if (PerfProbe.Enabled)
                    eccLedger.RecordTerminal(relDist, relSpeed, met: true);
                group.ClearRendezvousGuidance();
                return;
            }

            // ★★★ **收尾捷径**（2026-09-21，用户："偷奸耍滑来避免过多消耗算力"）——
            //   条件（两条同时）：
            //     ① 到达判据（`EffectiveRendezvousGoal`）**已成立**；
            //     ② 残余相对速度 ≤ **一个物理步能给的 Δv**（`a_full · dt`，`a_full` = 当前可用全推力/质量
            //        = 执行器 `BurnStep.Compute` 的 `aFull` **同一份口径**）。
            //   则**直接把相对速度抹平**（改 `CurrentOrbit.velocity` 减去相对速度）、结束燃烧、
            //   **退出交会程序**——不再走"解 Δv → 选网 → 方向 → 居中 → 对锥"整条链。
            //
            //   ## 为什么这不是"作弊"（物理上它是可执行的）
            //   ② 保证了这个 Δv **一个物理步之内烧得完**——所以"直接抹平"与"老老实实烧一步"
            //   在物理上**等价**，差别只是省掉整条控制链（也省掉了那条链的失败模式）。
            //   ⚠ 这一条正好消灭本会话一路治不好的症状：收尾残余 15 m/s 时，主推**一步给 25 m/s**
            //     ⇒ 粒度比要做的活还大 ⇒ 方向噪声 + 每轮 180° 掉头 ⇒ 永远差一口气。
            //     在捷径下那种局面**根本不发生**。
            //
            //   ## 为什么阈值取 `a_full · dt` 而不是别的
            //   · 它随**时间流速**自动缩放（1/60 档 dt 小 60 倍 ⇒ 阈值也小 60 倍）；
            //   · `a_full` 取**当前可用的全推力/质量**（`EstimateMaxAcceleration`，与执行器的 `aFull`
            //     同一份口径）⇒ 换网/耗料/用不用 RCS 都不会让阈值失真。
            //   · **含 RCS 是刻意的**（用户 2026-09-21 裁定）：`EstimateMaxAcceleration` 把 RCS 计入
            //     ⇒ 它恰好等于执行器算得出来的 `aFull` ⇒ "一步能给的 Δv"没有高估也没有低估。
            //     ⚠ 别改用 `EstimateMainAcceleration`（"总推力 − RCS"）：它底下走 `GetLinkedMapComp()`，
            //       而无 Map 船那里返回 null ⇒ 减不掉 RCS ⇒ 口径名义/实际不符（是个坑，不是选择）。
            //   ⚠ 抹平的量 = `−v_rel`，即"把本船速度对齐到目标速度" ⇒ 抹平后相对速度**严格为 0**，
            //     距离**不再变化**（这就是"交会完成"的定义）。
            //   ⚠⚠ **条件① 不能省**（第一版漏了它，实测代价：在 dist=6972 m、容差 100 m 时就抹平了
            //     ⇒ **提前 7 km 结束交会** ✗）。条件①的真正作用是"**确认已经到位**"——
            //     没有它，捷径就变成"只要相对速度够小就停"，与交会目的无关。
            if (shortcutApplies)
            {
                double aMainStep = shortcutStepDv;
                if (aMainStep > 0.0)
                {
                    DVector3 vBefore = group.CurrentOrbit.velocitySystem.v;
                    group.CurrentOrbit.velocitySystem = (SystemVec3)(vBefore + (v2Rel - v1Rel));   // 抹平：本船 → 目标速度
                    group.OrbitDirty = true;
                    group.EndBurn();                 // 清 burn 状态（含 remainingBurnDV / 选网标记）
                    group.pendingImpulse = DVector3.zero;   // 本步已无待施加冲量
                    PhysicsLogMessage($"[Guidance·捷径] G{group.GroupId} **收尾捷径生效**：dist={relDist:F0} m ≤ 容差、残余相对速度 {relSpeed:F3} m/s ≤ 一步可给 {aMainStep:F3} m/s（a_full={aMainStep / Math.Max(UPDATE_INTERVAL_TICKS, 1e-9):F3}×dt={UPDATE_INTERVAL_TICKS:F0}s）⇒ **直接抹平相对速度**并**退出交会**（省掉整条控制链；物理上等价于全油门烧一步）");
                    Messages.Message($"Group {group.GroupId} 交会完成（捷径：抹平 {relSpeed:F2} m/s）", MessageTypeDefOf.TaskCompletion);
                    if (PerfProbe.Enabled)
                        eccLedger.RecordTerminal(relDist, relSpeed, met: true);
                    group.ClearRendezvousGuidance();
                    return;
                }
            }

            // ── 巡航预对准（**终端方向**）────────────────────────────────────────
            // ⚠ 2026-09-17 游戏内实测补回：新律此前**不设**预对准（我的理由是"推力是 ±切向、慢慢转就够"），
            //   那对远场成立，**对终端不成立**——终端方向 = "杀掉相对速度"，每轮都在变。
            //   而游戏里的 burn 是"固定惯性方向 + 主轴 1.5° 对准门"：方向没对上就等，
            //   等完再烧时状态已经跑掉 ⇒ 打的是**过期**的 Δv。实测症状：
            //   379 次终端点火、[Burn] 显示 appliedDv≈18-19 m/s **确实交付了**、
            //   而相对速度**卡在 ~20 m/s 不降**、距离在 2~10 km 之间循环（极限环）✗
            //   旧路径的注释早有此结论："终端点火时已对准 → 无转向死区（否则最后 180° 调头叠一起必炸）"。
            //   ⇒ 巡航期把主轴预先指向终端的第一个冲量方向（≈ −v_rel），远场则指向切向。
            // ★★ **切除（2026-09-21 用户：“把那狗日的连续率从流程里彻底切除”）**：
            //   这里原来是“巡航预对准”：远场把主轴指向**切向**、近场指向消速方向 ✗✗
            //   而燃烧需要的是**计划方向** ⇒ 它**覆盖了机动的预对准**（两者都写 `pendingAlignDir`）
            //   ⇒ 调相/平面那两级上两者差 **40°→上百度** ⇒ **就是 74°/93° 带角度点火的真身** ✗✗
            //   （我上一轮只修了“预对准锚点”那一半，被本段盖掉了）。
            //   它属于连续律流程 ⇒ 随连续律一起切除；机动的预对准（“排队就开始转、锚在节点时刻”）保留 ✓。
            // ══ 区制分派（B2.1，2026-09-20）：**按 MJ 来**——准脉冲区整条路（含末端）都交给阶梯 ══
            // 用户裁定（2026-09-20）："我们引进 MJ 就是为了处理这个问题；MJ 优秀就按 MJ 来"。
            // ⇒ **本段必须排在终端之前**（原来排在其后 ⇒ 末端永远被我们自己的滚动 CW 终端接管 ✗）：
            //   MJ 的末端只有三级、且极便宜 —— 1/2 **就地匹配速度**、3/4 **在最近接近点匹配速度**、3b **画拦截**；
            //   它便宜是因为**分担**：画拦截的使命就是"以小相对速度到达" ⇒ 末端那一发天然小 ✓。
            //   而我们的 CW 滚动终端每拍重解整段轨迹、反复买同一段 Δv ✗（实测量到：终端吃掉 **87%** 总 Δv）。
            // ⚠ 我们那套滚动终端**保留给连续区**（低推力船那里脉冲的"画拦截/匹配速度"不可执行）—— 同一刀分派。
            // ⚠ 依据：A4 判决（阶梯在"价 × 圈"两轴占优）只在准脉冲区成立 ✓ 区制判据见 `ManeuverRegime`。
            // ⚠ 队列非空 = 阶梯已排了节点 ⇒ 本函数**整段让位**（否则后面的机制会叠在阶梯的冲量上）。
            // ★ **MJ 的反打转纪律**（2026-09-21 补，上游 `MechJebModuleRendezvousAutopilot.Drive()` 顶部）：
            //   "若已进入期望距离、而队列里下一个节点的 UT 还在**遥远的未来** ⇒ 删掉它"
            //   （MJ 原文：*If we get within the target distance and then next maneuver node is still
            //   far in the future, delete it and we will create a new one to match velocities immediately.*）
            //   —— 它的作用是：**贴到目标附近就别再执行那些为远处设计的节点** ✓
            //   ⚠ 我们实测（高推·异面异轨那轮）：没抄这条 ⇒ 末端在 20 km 上反复画拦截（`Intercept` ×63、
            //     Δv 合计 **7397 m/s** vs 政策估计 642 ✗✗）⇒ 这条不是优化，是**收敛纪律**。
            if (group.plannedManeuvers.Count > 0)
            {
                if (TryPredictTargetAtTick(target, physicsTick, out var rNear, out var vNear))
                {
                    double distNow = (group.positionBody - (rNear + ResolveTargetAimOffset(group, target))).magnitude;
                    double nextUt = group.plannedManeuvers[0].executeTick;
                    // ⚠ 用**停下尺度**（上游的 100 m），不是完成容差 2 km ——
                    //   用 2 km 会在 2 km 就清队列（提前“就地匹配”）⇒ 又跟接近级打架 ✗
                    // ★ B5：判据本体在 `BurnExecutorPolicy.ShouldDropRemoteNodes`（台架同一份）
                    if (BurnExecutorPolicy.ShouldDropRemoteNodes(distNow, group.rendezvousMatchDist, nextUt, physicsTick))
                    {
                        int dropped = group.plannedManeuvers.Count;
                        group.plannedManeuvers.Clear();
                        PhysicsLogMessage($"[阶梯] G{group.GroupId} 已进入停下尺度（{distNow:F0} m < {group.rendezvousMatchDist:F0} m）且下一条节点在 T+{nextUt - physicsTick:F0}s ⇒ 按 MJ 纪律**删掉全部 {dropped} 条**，改为就地匹配速度（防末端打转）");
                        group.ladderLastPlanTick = double.NegativeInfinity;   // 立刻允许重规划（就地匹配）
                    }
                    else return;
                }
                else return;
            }
            var ladderMgr = celestialRef.Get();      // 本方法的入参里没有管理器（与 1853 行同取法）
            if (group.ladderEnabled && ladderMgr != null
                && physicsTick - group.ladderLastPlanTick >= group.ladderMinReplanSeconds
                && OrbitAdapter.TryToOrbitView(group, ladderMgr, physicsTick, out OrbitView ovLadSelf)
                && OrbitAdapter.TryToOrbitView(target, ladderMgr, physicsTick, out OrbitView ovLadTgt))
            {
                // ★★ **价目改由阶梯自己出**（2026-09-28，用户裁定"交会旧律完全不要，只要我们的新 MJ"）：
                //   原先这里借旧律的 `RendezvousGuidanceCore.CostEstimate(sma…, Δφ, Δi)` 当"这次机动多大"的
                //   量级 ⇒ 那是旧律"形状+相位"两段账，与阶梯真正排的不是同一笔。
                //   现在**先让阶梯排计划、用它自己的 `TotalDv` 当量级**（同一份权威、零借用）。
                //   （B2.6 那条"面外必须进价目"由构造满足：平面改变本来就在阶梯的计划里。）
                //   ⚠ 2026-10-28：区制分类现在**只喂日志**（`Θ=`），不参与分派；阶梯是唯一路径。
                //     旧 `useLadder` 开关与 `LadderExitTheta` 迟滞常量均已删（连续律 2026-09-21 切除）。
                //     ⇒ 不再有"进 0.2 / 退出 0.3"的机制切换（那段是连续律时代的残留）。
                // ★★ **优先级翻转（用户 2026-09-21："先按 MJ 的走"）**：阶梯**默认先试**。
                //   上游根本没有"按推力分派"这回事：它对什么推力都用节点（长燃烧靠
                //   “居中点火 + 逐拍活差额”扛住）。而我们原来是 Θ ≤ 0.2 才交给阶梯
                //   ⇒ 标准推力船（本例 Θ≈0.77）**直接被判给我们自己的连续律** ⇒ 实测
                //   1321 发微冲量、总 Δv 473 m/s、**交会未完成** ✗✗（而高推那轮走阶梯只花 719 m/s ✓）。
                //   ⇒ **阶梯先走**；只有它明确给不出节点、且这一档确实超出准脉冲区（Θ > 阈值）
                //     时，才把它当**逃生口**（那是 MJ 没有对应机制的低推力区 ✓）。
                // 本拍的量纲读数（`Θ`）：**只有阶梯跑过才有意义**（价目 = 它自己排的计划 ⇒ 必须先规划）
                // ⇒ 在下面分支外声明，供"没给节点"与"未走阶梯"两处日志共用。
                // ══════════════════════════════════════════════════════════════════════════════════
                // **终端律（2026-10-01 第三版）**：门用既有（已做）· 节拍用既有（`GuidanceTerminalCheckInterval`）
                // · 通道用既有（`ApplyGuidanceCorrection` ⇒ 小量自动 RCS、死区、圆轨退出全在里面）✓
                // ⚠ 必须先**交出远场归属**：`ApplyGuidanceCorrection` 第一句就是 `if (ladderOwnsFarField) return;`
                //   （那条是 2026-09-21 立的"阶梯在走时我们的机制一律不落地"）⇒ 不交出去，指令会被**静默丢掉** ✗✗
                // ══════════════════════════════════════════════════════════════════════════════════
                if (terminalActive)
                {
                    group.ladderOwnsFarField = false;
                    DVector3? dvT = BuildTerminalDv(group, target, relPos, relVel, relDist, relSpeed, gm,
                        r2Rel, v2Rel, physicsTick, TerminalParamsFor(group, rMag, relSpeed, aMax));
                    if (dvT == null || dvT.Value.magnitude < GuidanceBurnDeadband) return;   // 死区与既有同口径
                    ApplyGuidanceCorrection(group, target, aimOffset, gm, physicsTick, r1Rel, v1Rel, dvT.Value,
                        inTerminal: true, completeOnDeadband: false, tof: 0.0, missM: relDist,
                        tag: "(terminal-law)", newLawMode: true, deadbandMps: GuidanceBurnDeadband);
                    return;                                  // 终端接管：本拍阶梯不参与
                }

                double thetaLad = 0.0;
                double alphaLad = 0.0;
                var ladKind = ManeuverRegime.Kind.QuasiImpulsive;
                // 2026-10-28：`useLadder` 死开关已删（连续律切除后只剩阶梯一条路）；保留块作用域。
                {
                    group.ladderOwnsFarField = true;
                    RendezvousLadder.Rung ladRung;
                    List<PlanNode>? ladNodes;      // 可空：终端律那条路"本拍不发"时是 null（下面 return）
                    string ladStatus;
                    // ★★ **终端律在**本函数开头**就 `return` 了（第三版：交出归属 + 走既有修正烧通道）⇒ 这里只走阶梯。
                    {
                    // ★ **归属在本机制时，空档不许让给对方**：队列空但没到重规划点 ⇒ 本拍什么都不做。
                    //   （第一版缺这一句 ⇒ 空档落回连续律，日志里两套机制交替上场 ✗）
                    if (physicsTick - group.ladderLastPlanTick < group.ladderMinReplanSeconds) return;
                    group.ladderLastPlanTick = physicsTick;
                    var ladPars = new RendezvousLadder.Params
                    {
                        // ★★ **到位门 = 交会目的给的那个**（2026-09-22，照 MJ 把"到位"与"交付"分开）：
                        //   原来读 `group.rendezvousArriveDist`（固定 100 m）⇒ **换了目的也不生效** ✗。
                        //   现在读 `EffectiveRendezvousGoal.distanceTol` ⇒ 目的（精确/战斗/松）一处定义、处处生效。
                        DesiredDistance = group.EffectiveRendezvousGoal.distanceTol,
                        // ★ “停下尺度”**单独给**（上游 `desiredDistance=100`）：把 2 km 完成容差当停下门 ⇒
                        //   比接近尺度松 20 倍 ⇒ 停-接近打架 = 过冲（实测 Intercept×58 ⇄ CA×27）。
                        MatchDistance = group.rendezvousMatchDist,
                        MaxClosingSpeed = 100.0,  // **上游值**（本库试过 30，弄坏远场拦截，已还原；见 Params 注释）
                        MaxPhasingOrbits = 5.0,
                        MinRadius = GetBodySafeRadius(group.CelestialBodyId),
                    };
                    var ladSw = System.Diagnostics.Stopwatch.StartNew();
                    // ── 批7 #2：本拍预取到（且输入指纹逐位一致）就用它；否则**回退到内联调用** ──
                    //   ⚠ 用预取时下面那个耗时读数**不是规划成本**（规划已在并行相位算完）⇒ 日志里显式标注，
                    //     否则那条探针就在说谎（"仪器的名字必须等于它实际量的东西"）。
                    bool ladPrefetched = TryUseLadderPrefetch(group, ovLadSelf, ovLadTgt, physicsTick,
                        ladPars.DesiredDistance, ladPars.MatchDistance, ladPars.MinRadius,
                        out ladRung, out ladNodes, out ladStatus);
                    if (!ladPrefetched)
                        ladRung = RendezvousLadder.MakePlan(ovLadSelf, ovLadTgt, physicsTick, ladPars,
                            out ladNodes, out ladStatus);
                    // ★ **阶梯自己出价**：这次机动的量级 = 它刚排出来的计划总 Δv
                    //   （面外改变在计划里 ⇒ B2.6"面外必须进价目"由构造满足）。
                    double dvScaleLad = RendezvousLadder.TotalDv(ladNodes);
                    double vcLad = Math.Sqrt(gm / Math.Max(rMag, 1.0));
                    double gLad = gm / Math.Max(rMag * rMag, 1.0);
                    ladKind = ManeuverRegime.Classify(dvScaleLad, vcLad, gLad, aMax,
                        out thetaLad, out alphaLad);
                    // ★ 按选中的级决定“本机动允不允许微调”：只有“立轨道”那几级（平面/霍曼/调相/圆化）该用微调；
                    //   到达族（Intercept / MatchVelocitiesNow / MatchAtClosestApproach）**不允许**
                    //   （实测：不禁的话微调每轮打一发径向烧、跟拦截闭合对抗 ✗）。
                    group.trimAllowedByRung = ladRung == RendezvousLadder.Rung.MatchPlanes
                        || ladRung == RendezvousLadder.Rung.Hohmann
                        || ladRung == RendezvousLadder.Rung.PhasingOrbit
                        || ladRung == RendezvousLadder.Rung.Circularize;
                    ladSw.Stop();
                    // 远端立轨道级（Hohmann/Phasing）的窗口以分钟计：30s 重算纯属浪费。
                    // 实测 G2 PhasingOrbit 9.2ms / Hohmann 6.9ms（2026-10-19 22:30 日志）；终端/拦截级
                    // 仍保持 30s（需要密闭环），这里只把下一次到期推后 90s（总 120s）。
                    if (ladRung == RendezvousLadder.Rung.Hohmann || ladRung == RendezvousLadder.Rung.PhasingOrbit)
                        group.ladderLastPlanTick += 90.0;
                    // ★ 慢调用探针（**只在超过阈值时打印** ⇒ 不刷屏、也不改行为）：这就是"尖峰"的分段计时。
                    //   实测基线：同轨 ~0.5~3 ms、大半径差（走霍曼搜索）9~21 ms ⇒ 阈值取 2 ms 能把后者抓出来。
                    //   2026-10-21：**前 12 次无论快慢都打**（带 #序号）——用来分辨"还在吃冷启动"(首≫末)
                    //   与"成本本来就是算法的"(首末接近)。之后仍只在 >2 ms 时打。
                    if (Prefs.DevMode && !ladPrefetched)
                    {
                        ladderPlanCalls++;
                        double ladMs = ladSw.Elapsed.TotalMilliseconds;
                        if (ladMs > 2.0 || ladderPlanCalls <= 12)
                            PhysicsLogMessage($"[阶梯·耗时] G{group.GroupId} MakePlan {ladMs:F1} ms（{ladRung}）#{ladderPlanCalls}");
                    }
                    }   // ← 关闭"终端律 / 阶梯"二选一（2026-10-01）：下面是**共用**的入队口径
                    if (ladNodes == null) return;    // 让可空性闭合（两条路都保证非空，这里只是给编译器一个明确界）
                    // ★ 2026-10-21 正确性保险（**默认关**）：闭式霍曼的影子对照 —— 同一几何再跑一次原搜索。
                    //   开关 = `DebugShadowCompareClosedForm`（Debug 菜单切）；关着时只多读一个 static bool ⇒ 零成本。
                    //   结果**只进日志**、不参与决策；放在计时块之后 ⇒ 不污染读数。
                    if (DebugShadowCompareClosedForm && Prefs.DevMode
                        && ladRung == RendezvousLadder.Rung.Hohmann && ladStatus.Contains("闭式"))
                        ShadowCompareClosedFormHohmann(group, ovLadSelf, ovLadTgt, physicsTick, ladNodes);
                    if (ladNodes.Count > 0)
                    {
                        // ★★ **新计划开始 ⇒ 先撤回上一条计划尚未执行的节点**（2026-09-21，"抽"的来路）。
                        //   阶梯一次排**一对**（起飞 + 到达刹车，后者在 100 秒外）。起飞出队后刹车还挂着，
                        //   而本轮重规划会另排一对 ⇒ **旧的刹车仍会执行**，且按"船应该在旧计划的到达点"
                        //   施加 ⇒ 一记按过期计划打的错向冲量（实测一步 1.5 km → 11.2 km）。
                        //   ⇔ MJ 纪律的另一半：承诺两发，撤回也两发。
                        group.BeginLadderPlanEpoch();
                        int stale = group.InvalidateStaleLadderNodes();
                        if (stale > 0)
                            PhysicsLogMessage($"[阶梯] G{group.GroupId} 新计划 ⇒ **撤回上一条计划未执行的 {stale} 条节点**（防止按过期计划打冲量）");
                        foreach (var node in ladNodes)
                        {
                            // 节点是**适配层系**的世界向量 —— 两系同轴（批4 P4）⇒ 与游戏系直传；
                            // 跨系只剩 `OrbitView` 的进/出两个口（批6 S2）
                            DVector3 dvSystem = node.dV;
                            // ★★ **分解的参考系 = 节点自带的参考轨道**（2026-09-21）：两冲量转移的第二发
                            //   要在**转移轨道**上分解（那一刻船在那条轨道上），不能用"点火前轨道" ✗。
                            //   没带参考轨道的节点（既有全体）⇒ 退回原口径，行为逐位不变。
                            (DVector3 rAt, DVector3 vAt) = node.hasRefOrbit
                                ? node.refOrbit.GameFrameStateAtUT(node.ut)
                                : ovLadSelf.GameFrameStateAtUT(node.ut);
                            OrbitMath.DeltaVSystemToComponents(rAt, vAt, dvSystem,
                                out double ladRad, out double ladTan, out double ladNor);
                            int lead = (int)Math.Max(2.0, node.ut - physicsTick);
                            group.QueueManeuver((float)ladRad, (float)ladTan, (float)ladNor, lead,
                                PlanOwner.Guidance, dvSystem, node.hasRefOrbit, node.refOrbit);
                        }
                        // 2026-10-27：**按真实分类打日志**（旧版无条件写"准脉冲"，Θ=0.343 也照写）。
                        string regimeLabel = ladKind == ManeuverRegime.Kind.QuasiImpulsive
                            ? "准脉冲"
                            : "连续（仅标注：连续律未接，阶梯仍执行）";
                        PhysicsLogMessage($"[阶梯] G{group.GroupId} 区制={regimeLabel}（Θ={thetaLad:F3} rad｜α={alphaLad:F2}）⇒ {ladRung}｜{ladStatus}｜排入 {ladNodes.Count} 发（Δv 合计 {RendezvousLadder.TotalDv(ladNodes):F1} m/s）");
                        // ★ **把"下一次点火还要等多久"直接告诉玩家**（2026-09-21）：
                        //   实测用户体验：平面改变只能在交点做 ⇒ 节点被排在 **T+2148 s**，
                        //   而那个信息**埋在一行 `T+2148 s` 里** ⇒ 玩家看到的是"船对齐了但什么都不做" ✗✗。
                        //   （等待本身是几何必然，不是 bug；但**不说出来**就是仪器的错。）
                        if (ladNodes.Count > 0 && ladNodes[0].ut - physicsTick > 120.0)
                            Messages.Message($"G{group.GroupId}：下一次点火在 {ladNodes[0].ut - physicsTick:F0} 模拟秒后（约 {(ladNodes[0].ut - physicsTick) / 60.0:F0} 分钟）—— {ladRung}。等待是几何决定的（如平面改变只能在交点），不是卡住。", MessageTypeDefOf.NeutralEvent, false);
                        return;
                    }
                    // 没给出节点：Done 由完成判据管（在上一步已返回）；其余情况**落回连续区**（保守：那条总能执行）
                    if (ladRung != RendezvousLadder.Rung.Done)
                        PhysicsLogMessage($"[阶梯] G{group.GroupId} 未给节点（{ladRung}：{ladStatus}）（Θ={thetaLad:F3}）：{(ladKind == ManeuverRegime.Kind.Continuous
                                ? "→ 超出准脉冲区（逃生口标注；⚠ 连续律已切除 ⇒ 本拍同样什么都不做，与上游 `Drive()` 同）"
                                : "⇒ 本拍不做事（等下一次重规划）")}");

                    // ★★ **不许向下落到连续律/CW 终端**（2026-09-21 实测追到的结构漏洞）：
                    //   旧写法在此清掉归属并**继续往下走** ⇒ 落进 5% 的 CW 终端 ✗✗
                    //   （实测：76 发终端修正烧、合计 **2321 m/s**，且它每拍重解整段轨迹 ⇒
                    //   把阶梯刚收到的尺寸又拉开）。
                    //   用户已裁定：**准脉冲区整条路（含末端）交给阶梯** ⇒ 本区制内不该落到终端 ✗。
                    //   （MJ 也是这样：没计划 ⇒ 什么都不做，`Drive()` 下一帧再问）。
                    //   ★ 例外：Θ > 阈值（确实超出准脉冲区）且阶梯给不出节点 ⇒ **交还连续律**
                    //   （“逃生口”：MJ 对低推力区只有 PSG，而 PSG 依赖 alglib 不可移植 ⇒ 那里本就是我们的地盘）。
                    // ★ **一律 return**：流程里已经没有连续律了（用户 2026-09-21 切除）
                    //   ⇒ 没计划就**什么都不做**，等下一次重规划（与上游 `Drive()` 同）。
                    return;
                }

                // 合并（2026-10-31）：远端这里写的是 `else if (group.ladderOwnsFarField)`，挂在
                // `if (useLadder)` 上。我们的 `useLadder` 死开关已于 2026-10-28 删除（块改成裸作用域、
                // 永远进入）⇒ `else` 无处可挂，这里降为独立 `if`。语义不变：能走到这句就说明
                // 上面的块没交出远场归属，仍按"本拍未走阶梯 ⇒ 交还归属"处理。
                if (group.ladderOwnsFarField)
                {
                    // ⚠ 本拍**没走阶梯**（`useLadder=false`；当前实现里该分支不出现）⇒ 这一拍没有 Θ 可报，
                    //   所以不再打一个会骗人的数字。
                    PhysicsLogMessage($"[阶梯] G{group.GroupId} 本拍未走阶梯 ⇒ 交还归属（⚠ 连续律已切除 ⇒ 实际什么都不做，等下一次重规划）");
                    group.ladderOwnsFarField = false;
                }
            }

            // ★★ **流程到此为止**（用户 2026-09-21：“把那狗日的连续率从流程里彻底切除”）：
            //   上面的分派若因**前置条件**不成立而被跳过（管理器取不到 / 轨道视图构造失败），
            //   旧写法会**继续往下走** ⇒ 落进连续律/终端 ✗✗。这里断死：本函数对参与交会的群组
            //   **只有一条路**（阶梯 + MJ 靶执行器）。连续律的代码保留但**不在流程里**（将来“总修缮”阶段若要用，
            //   必须按“先照 MJ”的规矩重新接入 ✓）。
            return;
        // ★★ **连续律/ CW 终端已从流程中删除**（2026-09-21，用户：
        //   “把那狗日的连续率从流程里彻底切除”）。
        //   原本在此的`RendezvousGuidanceLaw.Compose`远场段 + 5% CW 终端（约 160 行）**整段删除** ✓
        //   —— 流程对参与交会的群组只有**一条路**：**阶梯 + MJ 靶执行器**（与上游同）。
        //   ⚠ 被删的代码仍在 git 历史里；将来“总修缮”阶段若要接回低推力区，
        //   必须按“**先照 MJ**”的规矩重新接（不许另起一套 ✗）。
        }

        // ── 交会几何读数（世界视图面板用） ──

        // 批5.B（2026-09-28）：本 region 原有 `RendezvousLawOption`（旧律的"时间/燃料档"结构）+
        // `BuildRendezvousLawOptions` / `AddOption` / `BeginRendezvousLaw` —— 全部随旧律**撤销**
        // （旧律已作废：用户 2026-09-22 裁定"那个东西不能用了"；入口 2026-09-28 由 `Window_Rendezvous` 替代）。
        // 留下的是**读数**：它与交会入口无关，世界视图面板一直在用。

        /// <summary>
        /// 交会几何读数（**世界视图面板用**）。返回 false = 读不到（目标不在同中心天体 / 状态不可预测）。
        /// ⚠ 相位差用 <see cref="RendezvousGoal.SignedPhaseDeg"/>（**有符号，单位度**，+ = 目标在前）——
        ///   它是本库对"相位"的**判据权威**（`RendezvousGoal` 文档原话："做判据必须用有符号的这一个"）。
        ///   批5.B（2026-09-28，用户："相位让我们的 MJ 接管"）：原先这里调的是**已作废旧律**搬来的
        ///   平黄经版（`PhaseErrorRadians`）⇒ 那份函数随旧律一起退役，相位口径改由阶梯/判据这一侧提供。
        /// </summary>
        public bool TryGetRendezvousReadout(SpaceEntityGroup group, SpaceEntityGroup target,
            out double phaseDeg, out double distM, out double relVelMps)
        {
            phaseDeg = 0.0; distM = double.NaN; relVelMps = double.NaN;
            if (group == null || target == null) return false;
            // 同中心天体是硬前提：跨天体要参考系拼接（未实现），此时两个状态不同系，算了就是错的
            if (group.CelestialBodyId != target.CelestialBodyId) return false;
            double now = TimeScaleManager.GetPhysicsTickSafe();
            if (!TryPredictTargetAtTick(target, now, out var r2, out var v2)) return false;

            DVector3 rTgt = r2 + ResolveTargetAimOffset(group, target);
            DVector3 r1 = group.positionBody, v1 = group.velocityBody;
            double mu = GetBodyGM(group.CelestialBodyId);
            if (!(mu > 0.0) || !(r1.magnitude > 1.0)) return false;

            DVector3 relPos = r1 - rTgt, relVel = v1 - v2;
            distM = relPos.magnitude;
            relVelMps = relVel.magnitude;
            phaseDeg = RendezvousGoal.SignedPhaseDeg(r1, v1, rTgt);
            return true;
        }

        // 批5.B（2026-09-28）：此处原有 `BuildRendezvousLawOptions`（旧律的"快速/省燃料"两档价目）与
        // 它的三个私有助手（`PhasingRate` / `TerminalCostFactor` / `AddOption`），以及 `BeginRendezvousLaw`
        // （旧律的启动入口）。全部随旧律一并**撤销**——阶梯**没有"腿长"这个旋钮**，"这次机动多大"
        // 由阶梯自己的 `TotalDv` 出（批4 已改成"先 MakePlan"）。
        // 要回看：git 历史 / `_backups/20260928-2315-pre-legacy-rendezvous-removal-459f7e2b1fc681fa/`。

        /// <summary>
        /// **批5.C 巡检探针（2026-09-29）**：**非根天体 + 已挂交会引导**的编队，每 300 物理秒打一行状态对账。
        ///
        /// 为什么还要它（第一版探针只打"点火前/收工后"，已证明**点火是干净的**）：绕月那次实测里，
        /// 收工后状态正确（PeR=2870km ✓），但下一次规划时编队已经是 `|pos|=4089km |vel|=670` ⇒ 近月点 814km（月面以下）
        /// —— **状态在一次"没有任何点火记录"的窗口里被换掉了**。而全库唯一能"不响铃地整体换掉状态"的机制是
        /// **圆轨模式**（`SpaceGameComp:1986-1998`：圆轨下每步用 `GetCircularPositionAtTick/VelocityAtTick`
        /// **覆盖**物理状态，批4 的"烧了不动"就是它）⇒ 本巡检把「圆轨模式 / 轨道保持 / 在烧 / 剩余」四个标志
        /// 与两套状态、绕月要素一起打出来 ⇒ **一跳就能看见是哪一刻、什么标志在位**。
        /// ⚠ 只在**非根行星**且**有交会引导**时打印（对地球场景零影响）· 每群每 300 模拟秒一行。
        /// </summary>
        private static readonly Dictionary<int, double> NonRootProbeNextTick = new();
        private static readonly Dictionary<int, (double tick, DVector3 vel)> NonRootEphCache =
            new();

        /// <summary>两质点引力加速度的**模**（探测用；不作生产算式）。</summary>
        private static double PullMag(DVector3 at, DVector3 src, double mu)
        {
            double d2 = (at - src).sqrMagnitude;
            return d2 > 0.0 ? mu / d2 : 0.0;
        }

        private void LogNonRootRendezvousState(SpaceEntityGroup group, double physicsTick, double keepingAccMps2,
            DVector3 syncPos, DVector3 syncVel)
        {
            // 最便宜的闸门先走：没有交会引导的编队连组件/天体表都不查（调用点已先筛，这里是双保险）。
            if (!group.HasRendezvousGuidance) return;
            var cm = Current.Game?.GetComponent<CelestialBodyManager>();
            var cd = cm?.GetBodyById(group.CelestialBodyId);
            if (cm == null || cd == null || cd.bodyType == CelestialBodyType.Planet) return;
            if (NonRootProbeNextTick.TryGetValue(group.GroupId, out double next) && physicsTick < next) return;
            NonRootProbeNextTick[group.GroupId] = physicsTick + 300.0;
            if (!OrbitAdapter.TryToOrbitView(group, cm, physicsTick, out OrbitView ov)) return;

            // ── ① 星历一致性（"月球给的轨迹是不是它自己那条开普勒轨道"）──
            //    a_eph = 星历速度的有限差（Δv/Δt，300s 间隔 ⟹ 分辨到 ~1e-4 量级 ✓）
            //    a_父@子 = 父天体（地球）在中心天体（月球）处的引力 ⇒ 两者**必须相等**（星历=自由落体）。
            double tickI = physicsTick;
            DVector3 bodyPos = cm.GetBodyPositionParent(group.CelestialBodyId, tickI);   // 体相对**父**
            DVector3 bodyVel = cm.GetBodyVelocityParent(group.CelestialBodyId, tickI);
            var parentDef = cd.ParentBodyId >= 0 ? cm.GetBodyById(cd.ParentBodyId) : null;
            double aEph = double.NaN, aParentAtBody = double.NaN, parentMu = 0.0;
            DVector3 parentSys = DVector3.zero;
            if (parentDef != null)
            {
                parentMu = parentDef.gravitationalParameter;
                // ⚠⚠ **参考系必须同系（2026-10-01 修）**：原来这里拿 `GetBodyPositionParent(父)` =
                //    "父相对**祖父**"，而 `bodyPos` 是"体相对**父**" ⇒ 两个位置**不同系相减**、距离不是真距离
                //    （实测 a_父@天体 反推 1.335e8 m ≠ 真距离 8.0e7 ⇒ "差=2.0e-2" 全是这个假象）。
                //    现在父天体的位置从**物理同源**的 `CollectSystemSources`（系统系、根在原点）里取 ⇒ 同系相减。
                var srcs = new List<GravitySource>();
                cm.CollectSystemSources(group.CelestialBodyId, tickI, srcs);
                if (NBodyIntegrator.TryFindSource(srcs, parentDef.bodyId, out var ps)) parentSys = ps.position;
                // 体在系统系里的位置 = 父在系统系里的位置 + （体相对父）：两块位置同系，距离才是真距离
                aParentAtBody = PullMag(parentSys + bodyPos, parentSys, parentMu);
            }
            if (NonRootEphCache.TryGetValue(group.CelestialBodyId, out var prev) && physicsTick > prev.tick + 1.0)
                aEph = (bodyVel - prev.vel).magnitude / (physicsTick - prev.tick);
            NonRootEphCache[group.CelestialBodyId] = (physicsTick, bodyVel);

            // ── ② 场对照（飞船实际受的力；都从"飞船世界系位置"算，与物理同系）──
            double aMoonAtShip = PullMag(group.CurrentOrbit.positionSystem.v, bodyPos, cd.gravitationalParameter);
            double aParentAtShip = parentDef != null ? PullMag(group.CurrentOrbit.positionSystem.v, parentSys, parentMu) : 0.0;

            // ── ④ 偏移一致性：本步用来把世界系状态转成体心系的偏移，必须等于该天体在这一 tick 的星历状态 ──
            //    （若偏移取错 tick / 取错天体，体心系状态会整体错位 ⇒ 阶梯按错状态排计划 ⇒ 又一次"参考系混用"）
            double syncPosErr = (syncPos - bodyPos).magnitude;
            double syncVelErr = (syncVel - bodyVel).magnitude;

            // ── ③ 要素 ──
            Log.Message($"[非根天体·巡检] G{group.GroupId} t={physicsTick:F0} 圆轨模式={group.IsCircularOrbit} 保持={group.HasOrbitKeeping} 在烧={group.HasActiveBurn} 余={group.remainingBurnDV:F2}｜体心系 r={group.positionBody.magnitude / 1000.0:F0}km v={group.velocityBody.magnitude:F1}｜世界系 r={group.CurrentOrbit.positionSystem.magnitude / 1000.0:F0}km v={group.CurrentOrbit.velocitySystem.magnitude:F1}｜要素 a={ov.semiMajorAxis / 1000.0:F0}km e={ov.eccentricity:F5} PeR={ov.PeR / 1000.0:F0}km ApR={ov.ApR / 1000.0:F0}km\n    ├ 星历：|v天体|={bodyVel.magnitude:F1}｜a_eph(Δv/Δt)={aEph:E3}｜a_父@天体={aParentAtBody:E3}（**两者应相等**；差={aEph - aParentAtBody:E3}）\n    ├ 场@船：a_中心@船={aMoonAtShip:E3}｜a_父@船={aParentAtShip:E3}｜保持修正(①−②)={keepingAccMps2:E3}（①=a_父@船(+其他非白名单)，②=a_父@天体）\n    ├ 偏移一致：|Δ偏移位置|={syncPosErr:E3} m｜|Δ偏移速度|={syncVelErr:E3} m/s（**都应为 0**）\n    └ 该天体本地引力={aMoonAtShip:E3}（修正/本地={(aMoonAtShip > 0.0 ? keepingAccMps2 / aMoonAtShip : 0.0):F4}）· 父引力/本地={(aMoonAtShip > 0.0 ? aParentAtShip / aMoonAtShip : 0.0):F4}");
        }

        /// <summary>
        /// **批5.B 探针（2026-09-28）：中心天体非根行星时的"点火前后状态对账"**。
        ///
        /// 起因（用户 2026-09-28 报"绕月的交会好像不是特别正常"）：日志里看到一次**绕月**交会——
        /// 阶梯的规划与第一次点火都**对**（压近点 3300→2844 km 正好要 46.5 m/s，实测 46.52、对账 0.00%），
        /// 但飞船随后**撞上月面**（落地相对速度 2075.9 m/s），而撞击前**没有任何其它点火**。
        /// 静态读码已排除：规划/执行器的参考系链自洽（同一体心系）、物理引力按世界系位置算（对）。
        /// ⇒ 剩下的两个嫌疑需要**读数**才能二分：①点火方向/作用点是否落在体心系；
        ///   ②**圆轨模式**（`ExitCircularOrbit` 会用解析圆轨的状态**覆盖**物理状态 ⇒ 点火被抹掉）。
        /// 本探针把两套状态 + 绕中心天体的要素 + 圆轨模式标志一起打出来 ⇒ 下一轮日志即可定案。
        /// ⚠ 它只在**非根行星**时打印（绕月球等卫星）⇒ 对地球/太阳场景零影响。
        /// </summary>
        private void LogNonRootBurnState(SpaceEntityGroup group, double physicsTick, string tag)
        {
            if (!PerfProbe.TickLog) return;
            var cm = Current.Game?.GetComponent<CelestialBodyManager>();
            var cd = cm?.GetBodyById(group.CelestialBodyId);
            if (cm == null || cd == null || cd.bodyType == CelestialBodyType.Planet) return;
            if (!OrbitAdapter.TryToOrbitView(group, cm, physicsTick, out OrbitView ov)) return;
            Log.Message($"[非根天体·{tag}] G{group.GroupId} body={group.CelestialBodyId} 圆轨模式={group.IsCircularOrbit}｜体心系 r={group.positionBody.magnitude / 1000.0:F0}km v={group.velocityBody.magnitude:F1} m/s｜世界系 r={group.CurrentOrbit.positionSystem.magnitude / 1000.0:F0}km v={group.CurrentOrbit.velocitySystem.magnitude:F1}｜要素 a={ov.semiMajorAxis / 1000.0:F0}km e={ov.eccentricity:F5} PeR={ov.PeR / 1000.0:F0}km ApR={ov.ApR / 1000.0:F0}km（μ={ov.mu:E2}）");
        }

        /// <summary>
        /// 该船当前最大可用加速度（m/s²）= 全网络推力（含 RCS）/ 当前质量。
        /// 终端消速时间估算用（上限口径：不区分方向，忽略对准）。
        /// </summary>
        internal double EstimateMaxAcceleration(SpaceEntityGroup group)
        {
            var src = GetGroupPropulsionSource(group);
            if (src == null) return 0.0;
            double mass = GetGroupMass(group, src);
            if (mass <= 0.0) return 0.0;
            double f = 0.0;
            foreach (var n in src.Networks)
                f += n.Thrust; // RCS 引擎计入网络总推力
            return f / mass;
        }

        /// <summary>
        /// 该船主引擎加速度（m/s²）=（全网络推力 − RCS）/ 当前质量。
        /// 终端"第二次主推"的消速时间估算用（RCS 只做末段精修，不计入主推时长）。
        /// </summary>
        private double EstimateMainAcceleration(SpaceEntityGroup group)
        {
            var src = GetGroupPropulsionSource(group);
            if (src == null) return 0.0;
            double mass = GetGroupMass(group, src);
            if (mass <= 0.0) return 0.0;
            double f = 0.0;
            foreach (var n in src.Networks)
                f += n.Thrust;
            if (src is SpaceMapComp mc)
                f -= mc.RcsTotalThrust; // 主推 = 总推力 − RCS
            return f / mass;
        }

        /// <summary>
        /// 中断一次进行中的引导修正 burn（剩余 dV 丢弃），清理 burn 状态与表现层。
        /// 由引导"打断重烧"路径调用。
        /// </summary>
        private void InterruptCorrectionBurn(SpaceEntityGroup group)
        {
            if (group == null || !group.HasActiveBurn) return;
            group.EndBurn(); // 清 burnUseRcs / burnIsCorrection / remainingBurnDV
            alignStateByGroup.Remove(group.GroupId);
            trackedManeuvers.Remove(group.GroupId);
            group.GetLinkedMapComp()?.SetThrustersBurning(false);
        }

        /// <summary>
        /// 预测目标群在指定 physicsTick 的中心天体相对位置/速度（与 RendezvousPlanner 相同的坐标约定）。
        /// 圆轨：解析式（位置减中心天体偏移；速度取圆轨切向）。非圆轨：从当前相对状态开普勒传播。
        /// </summary>
        private bool TryPredictTargetAtTick(SpaceEntityGroup target, double tick,
            out DVector3 posRel, out DVector3 velRel)
        {
            posRel = DVector3.zero;
            velRel = DVector3.zero;
            if (target == null) return false;

            if (target.IsCircularOrbit)
            {
                var manager = celestialRef.Get();
                if (manager?.TryGetCelestialRuntime(out _) == true)
                {
                    var predicted = target.CircularStateForPlanning(manager, tick);
                    var offset = manager.FrameOffsetForPlanning(target.CelestialBodyId, tick);
                    if (!predicted.Success || !offset.Success) return false;
                    posRel = FrameConvert.SystemToBody((SystemVec3)predicted.Value.Position, (SystemVec3)offset.Value.Position).v;
                }
                else posRel = FrameConvert.SystemToBody(target.GetCircularPositionAtTick(tick), target.GetCentralBodyOffset(tick)).v;
                DVector3 radialDir = posRel.normalized;
                DVector3 tangentDir = DVector3.Cross(target.circularOrbitNormal, radialDir).normalized;
                velRel = tangentDir * (target.circularAngularVelocity * target.circularRadius);
                return true;
            }

            if (target.CelestialBodyId < 0) return false;
            double gm = GetBodyGM(target.CelestialBodyId);
            double physicsTickNow = TimeScaleManager.GetPhysicsTickSafe();
            int nowTick = (int)Math.Round(physicsTickNow);
            (BodyVec3 tgtBodyPos, BodyVec3 tgtBodyVel) = target.GetBodyState(nowTick);
            DVector3 relPos = tgtBodyPos.v;
            DVector3 relVel = tgtBodyVel.v;
            double tof = tick - physicsTickNow;
            posRel = OrbitMath.GetPositionAtTimeDelta(relPos, relVel, tof, gm);
            velRel = OrbitMath.GetVelocityAtTimeDelta(relPos, relVel, tof, gm);
            return true;
        }

        /// <summary>
        /// 解析引导瞄准偏移（世界米）：追逐者配置的目标局部系偏移 →
        /// 目标实体偏移 + 姿态旋转(offset)。零偏移返回零向量（兼容瞄准 group 中心）。
        /// 跳帮落点用：落点格子 → 目标空间站局部系偏移。
        /// </summary>
        private DVector3 ResolveTargetAimOffset(SpaceEntityGroup chaser, SpaceEntityGroup target)
        {
            if (chaser.rendezvousTargetOffset == DVector3.zero) return DVector3.zero;
            foreach (int eid in target.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e == null) continue;
                return e.Position + DVector3.Rotate(chaser.rendezvousTargetOffset, e.Rotation);
            }
            return chaser.rendezvousTargetOffset;
        }

        private void UpdateCombatInterpolation(int currentTick, TimeScaleManager timeScaleManager)
        {
            double secondsPerTick = 1.0 / 60.0;

            // ── 批7 #6（2026-09-30）：把这一拍**要重建缓存**的组挑出来批并行重建（每组一次完整引力采样），
            //    再走原来的逐组插值。战斗模式下这是**唯一还在按真实 tick 跑的持续成本**（≤60/s）。
            //    ⚠ **严格保持原行为**：`t` 仍取自**重建前**的缓存基准（原代码就是这么用的，见下面的登记项），
            //      插值仍按组序、`SetRenderedPosition` 仍串行（渲染状态只许主线程写）。
            combatInterpTickScratch.Clear();
            combatRebuildScratch.Clear();
            foreach (var group in groups.Values)
            {
                if (!group.IsMovable || group.CombatCache == null) continue;

                // 插值时间相对 CombatCache 基准连续推进（不再 elapsed % 2.0 循环）。
                // 原实现取模导致非圆轨目标位置每 2s 跳回战斗开始位置，射弹（物理位置连续）
                // 与其时间基准错位 → 相对位置突变 → 命中检测永远失败。
                double t = (currentTick - group.CombatCache.baseTick) * secondsPerTick;
                combatInterpTickScratch.Add((group, t));

                // CombatCache 覆盖区间（dt）已过 → 以当前状态重建，防止 acc/jerk 外推漂移
                if (t > group.CombatCache.dt) combatRebuildScratch.Add(group);
            }

            RebuildCombatCachesBatch(combatRebuildScratch, currentTick);

            foreach (var (group, t) in combatInterpTickScratch)
            {
                DVector3 interpolatedPos = group.CombatCache.InterpolatePosition(t);

                // 物理/渲染状态分离：插值结果只写渲染缓存，绝不污染 CurrentOrbit。
                // CurrentOrbit 只由物理积分（UpdateAllMovements）在 physicsTick 时间轴推进，
                // 碰撞/射弹检测统一读物理状态，与射弹同基准（万物统一物理时间步长）。
                group.SetRenderedPosition(interpolatedPos);
            }
        }

        /// <summary>
        /// 批7 #3（2026-09-30）：7 档相位扫描的**单档**预测（纯函数）—— 返回预测 e，预测失败给 `NaN`。
        ///
        /// 抽出来是为了"串行/并行两条路**共用同一份算式**"（唯一权威；不许写成两份，否则迟早漂移）。
        /// ⚠ 扫的是**执行器真正交付的窗口** ⇒ 模型要带上执行延迟（见 `BurnArc.ExecutionDelaySeconds`）。
        /// </summary>
        private static double PredictOneShift(OrbitView ov, SpaceEntityGroup.PlannedManeuver pm,
            BurnEstimate mEst, double sh)
        {
            return BurnArc.TryPredict(ov, pm.executeTick, pm.plannedDvBody,   // 两系同轴（P4）⇒ 直传
                mEst.BurnSeconds, sh + BurnArc.ExecutionDelaySeconds, out BurnArc.Result sw, out _)
                ? sw.eccentricity
                : double.NaN;
        }

        /// <summary>
        /// **批量重建战斗插值缓存**（批7 #6）：每组一次完整引力采样 ⇒ 组间独立、**批并行**；
        /// 结果先写各自的槽位，最后**按列表序串行赋值**（每组只写自己的 `CombatCache`）。
        ///
        /// 线程安全的两条依据（都是"按构造成立"，不是猜）：
        ///   ① `ComputeGroupFieldAccelJerk` 就是**物理相位（`Parallel.For` 内）在调的那个函数** ⇒ 它本来就必须并发安全；
        ///   ② **每索引一份 scratch**（`GetGravityScratch(k)`）—— 共享源表（S-a 的预取表）是**只读**的，
        ///      退回路径也只写进 `scratch.own`（`CollectSystemSources` 会先 `Clear`）。
        /// </summary>
        private void RebuildCombatCachesBatch(List<SpaceEntityGroup> targets, int currentTick)
        {
            if (targets.Count == 0) return;
            var celestialMgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (celestialMgr == null) return;

            // 重力采样用 physicsTick（物理时间轴）；baseTick 保持 realTick 供插值索引。
            // 采样点与插值起点**同为系统系坐标**（此前 acc/jerk 取局部系、startPos 取系统系，
            // 月心系群组的渲染插值会用到混系加速度——A0 一并修正）。
            double physicsTickSample = TimeScaleManager.GetPhysicsTickSafe();
            int n = targets.Count;
            EnsureGravityScratchCapacity(n);
            var accs = new DVector3[n];
            var jerks = new DVector3[n];
            var startPos = new DVector3[n];
            var startVel = new DVector3[n];

            // 单项 ≈ 一次完整引力场采样（含可能的"收集"退回）⇒ 5e-5 是量级估计
            ParallelOps.For(n, 5e-5, k =>
            {
                var group = targets[k];
                var scratch = GetGravityScratch(k);
                ComputeGroupFieldAccelJerk(group, celestialMgr, physicsTickSample, scratch,
                    ResolveSystemSources(celestialMgr, group, physicsTickSample, scratch),
                    out accs[k], out jerks[k], out _, out _);
                startPos[k] = group.CurrentOrbit.positionSystem.v;
                startVel[k] = group.CurrentOrbit.velocitySystem.v;
            });

            for (int k = 0; k < n; k++)
                targets[k].CombatCache = new SpaceEntityGroup.PhysicsStateCache
                {
                    baseTick = currentTick,
                    startPos = startPos[k],
                    startVel = startVel[k],
                    acc = accs[k],
                    jerk = jerks[k],
                    dt = 2.0,
                    offset = 0.0
                };
        }

        /// <summary>为全部可动群组重建战斗插值缓存（切档进入 Combat 时调用；实现唯一）。</summary>
        public void RebuildAllCombatCaches(int currentTick)
        {
            combatRebuildScratch.Clear();
            foreach (var group in groups.Values)
            {
                if (!group.IsMovable) continue;
                combatRebuildScratch.Add(group);
            }
            RebuildCombatCachesBatch(combatRebuildScratch, currentTick);
        }

        // 批7 #6（2026-09-30）：原来的**单组** `RebuildCombatCache(group, tick)` 已删除 ——
        // 它被 `RebuildCombatCachesBatch` 完全取代（同一个采样路径 + 同一个缓存构造），
        // 删时**零调用者**（两处调用点都已改走批版）。要取回：见
        // `_backups/20260930-2055-post-batch7-5-recovery-grid-4E0A9C65370566D5/`。

        // ── 圆轨进入（两段式 dV 机动） ──

        /// <summary>
        /// 圆轨进入的残差阈值（m/s）：第二段一次性消耗允许的最大残差；
        /// 第一段 dV 可行性检查时也固定加此余量（两段机动最坏消耗 = 机动所需 + 阈值）。
        /// 2026-10-29：10 → **25**。地球实测 8/10 发卡在"残差 10.0–10.9 vs 阈值 10.0"——
        /// 那 10 m/s 是**第一段 30 s 缓释燃烧**在远地点附近积累的径向漂移（≈1.2 m/s² × 30 s 的一部分），
        /// 不是制导误差（手动"再点一次圆轨"必成，因为第二发几乎在圆轨上烧）。
        /// 阈值本身就只是安全网：阈值内会"一次性扣工质"把残差补掉，25 m/s 仍远小于任何真实机动量级。
        /// </summary>
        public const double CircularizeDvThreshold = 25.0;

        // ── B2.2-b 闭环微调（`TrimBurn`）的判据与节拍 ──────────────────────────────
        /// <summary>微调 Δv 的下限（m/s）：比它更小的修正没有意义（下面的死区/点火门会把它吃掉），
        /// 而且每 tick 都可能触发 ⇒ 会变成"蚊子机动"。</summary>
        private const double TrimDvMin = 0.05;
        /// <summary>微调 Δv 的上限（m/s）：超过它就不是"末段收口"而是**计划本身错了** ——
        /// 那种情况该由计划侧报警（或让玩家重排），**不能悄悄补一个大机动**。</summary>
        private const double TrimDvMax = 200.0;
        /// <summary>微调相对当前 tick 的提前量（tick）：留一步让"主燃烧的最后一步冲量"先落位，
        /// 微调才按**真实**（含最后冲量）的轨道解算。</summary>
        private const int TrimLeadTicks = 2;

        /// <summary>
        /// 发起进入圆轨的两段式机动（取代直接 EnterCircularOrbit 的免费置态）：
        /// ① 按当前轨道计算圆轨机动节点 ΔV → 检查工质（所需+阈值）→ 有则立即开始缓释 burn；
        /// ② burn 完成后由 <see cref="TryCompleteCircularize"/> 按当前轨道二次计算圆轨，
        ///    残差 ≤ 阈值则一次性扣除对应工质并入轨（第二次计算的圆轨），否则保持正常轨道。
        /// </summary>
        /// <summary>兼容壳：点火唯一入口在 <see cref="SpaceEntityGroup.BeginBurn" />（2026-10-27）。</summary>


        // ── 行星碰撞 ──

        public double GetBodySafeRadius(int celestialBodyId)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (mgr == null) return SpaceConstants.PlanetRadiusMeters;
            var body = mgr.GetBodyById(celestialBodyId);
            if (body == null) return SpaceConstants.PlanetRadiusMeters;
            return body.radius + body.atmosphereThickness;
        }

        public double GetBodyGM(int celestialBodyId)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (mgr == null) return SpaceConstants.PrimaryGravitationalParameter;
            var body = mgr.GetBodyById(celestialBodyId);
            if (body == null || body.gravitationalParameter <= 0.0)
                return SpaceConstants.PrimaryGravitationalParameter;
            return body.gravitationalParameter;
        }

        /// <summary>
        /// 天体在**系统系（= 根行星系）**里的偏移：根行星（Planet）返零、卫星给"绕父天体"的偏移。
        /// `internal`（2026-09-24）：`LandingAcceptanceRunner` 要按**同一个约定**把船的
        /// `CurrentOrbit.position` 折成天体相对位置（换系只准有一处，不许复制一份）。
        /// </summary>
        internal SystemVec3 GetBodyOffsetSystem(int celestialBodyId, int tick)
            => GetBodyOffsetSystem(celestialBodyId, (double)tick);

        internal SystemVec3 GetBodyOffsetSystem(int celestialBodyId, double tick)
        {
            // R5（2026-09-26）：改用**已有的** `celestialRef`（组件引用缓存）⇒ 相位里零组件表扫描。
            // 原来这里 `Current.Game?.GetComponent<CelestialBodyManager>()`，而本方法只被
            // `ComputeGroupPhysics` 在相位里调用（每组每步一次）。
            var mgr = celestialRef.Get();
            if (mgr == null) return SystemVec3.zero;
            if (mgr.TryGetCelestialRuntime(out _)) return (SystemVec3)mgr.BodyFrameOffset(celestialBodyId, tick).Position;
            var body = mgr.GetBodyById(celestialBodyId);
            if (body == null || body.bodyType == CelestialBodyType.Planet)
                return SystemVec3.zero;
            return new SystemVec3(mgr.GetBodyPositionParent(celestialBodyId, tick));
        }

        private SystemVec3 GetBodyVelocityOffsetSystem(int celestialBodyId, double tick)
        {
            var mgr = celestialRef.Get();
            if (mgr == null) return SystemVec3.zero;
            if (mgr.TryGetCelestialRuntime(out _)) return (SystemVec3)mgr.BodyFrameOffset(celestialBodyId, tick).Velocity;
            var body = mgr.GetBodyById(celestialBodyId);
            if (body == null || body.bodyType == CelestialBodyType.Planet)
                return SystemVec3.zero;
            return new SystemVec3(mgr.GetBodyVelocityParent(celestialBodyId, tick));
        }

        /// <summary>天体**表面**半径（不含大气）。撞击判定用这个，不用 <see cref="GetBodySafeRadius"/>。</summary>
        public double GetBodySurfaceRadius(int celestialBodyId)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            var body = mgr?.GetBodyById(celestialBodyId);
            if (body == null || body.radius <= 0.0) return SpaceConstants.PlanetRadiusMeters;
            return body.radius;
        }

        /// <summary>经纬度（弧度）→ "北纬 30.0° 东经 120.0°"。**落点读数的唯一格式口**（两处各写一份即两套口径）。</summary>
        internal static string FormatLongLat(double latRad, double lonRad)
        {
            double latDeg = latRad * 180.0 / Math.PI;
            double lonDeg = lonRad * 180.0 / Math.PI;
            return $"{(latDeg >= 0.0 ? "北纬" : "南纬")} {Math.Abs(latDeg):F1}° {(lonDeg >= 0.0 ? "东经" : "西经")} {Math.Abs(lonDeg):F1}°";
        }

        /// <summary>
        /// 撞击天体的判定与结算 —— **"着陆 / 坠毁"的唯一事件源**。
        ///
        /// ## 语义（2026-09-22 用户裁定）
        /// **着陆 = 以一个安全的速度撞击天体**：接地速度 ≤ <see cref="SpaceConstants.MaxSafeLandingSpeedMps"/> ⇒ 着陆，
        /// 超过 ⇒ 坠毁。有图玩家船的安全接地登记为等待访问任务，显式请求后才准备地表图；
        /// 无图探针继续使用原结算，导弹保留独立弹头分支。
        ///
        /// ## 三处口径（2026-09-22 全部更正 —— 旧写法三条都错）
        /// ① **速度取天体相对**（`group.velocityBody`）而不是 `CurrentOrbit.velocity`（系统系/惯性）：
        ///    后者对**月球**会把月球自身 ~2 km/s 的公转算进"撞击速度" ⇒ 任何月球着陆都判坠毁；
        /// ② **再扣地表共转**（<see cref="SurfaceFrame.GroundSpeed"/>）：地球赤道地表共转
        ///    ω·R = 523.6 m/s，不扣的话"跟着地面一起垂直下降"也读 524 ⇒ 阈值取多少都不可能达成"着陆"；
        /// ③ **时刻用 `physicsTick`**（与 `group.positionBody` 同一个时钟）。旧写法用
        ///    `Find.TickManager.TicksGame`（真实 tick）⇒ 战斗 1/60× 流速下两者差着量级，
        ///    有平动的天体（月球）会把偏移量算在错误的相位上。
        ///
        /// ⚠ **撞击面 = 天体表面半径**（不含大气）：旧写法用"安全半径 = 半径 + 大气厚度"
        ///   ⇒ 撞击在**大气顶**（地球 100 km 高空）就结算，与"撞击天体"不符。
        ///   撞行星**保护**仍用含大气的安全半径（那是给引导燃烧设的下限，两者不是一回事）。
        /// </summary>
        private void CheckPlanetCollision(SpaceEntityGroup group, double physicsTick)
        {
            if (group == null || !group.IsActive) return;
            // 2026-11-03：碎片撞天体 ⇒ 走唯一退役出口（记垃圾并销毁），不当船做着陆/坠毁结算。
            if (group.IsDebris) { RetireDebris(group, "impact"); return; }
            if (group.exemptPlanetCollision) return; // 火箭爬升段豁免（出生于大气层内），入轨时清除
            if (group.landed) return;                // 已在面上（解析档）：不再做碰撞结算

            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            double surfaceRadius = GetBodySurfaceRadius(group.CelestialBodyId);

            // 天体相对的位置/速度：本物理步**刚算好**（`positionBody/velocityBody`），不再另算一份
            DVector3 relPos = group.positionBody;
            DVector3 relVel = group.velocityBody;

            // 2026-11-29（P3，次生影响批）：判据从"**组原点** vs 球面"改成"**最低零件** vs 球面"。
            // 旧判据完全不看 part 尺寸/朝向 ⇒ 560 m 长条船最多迟 280 m 才判撞地，落地后零件直接陷进地表。
            // ⚠ 性能闸：绝大多组离地表比"整艘船的最大半径"还远 ⇒ 先付一句 O(实体数) 的粗筛，
            //   只有进入这个保守壳层才逐件算支撑点（零件级几何只在真正贴地时付）。
            double shipExtent = GroupMaxExtentFromOrigin(group);
            if (relPos.magnitude - surfaceRadius > shipExtent) return;

            // 这里按零件 OBB 沿径向的支撑点求"到球面的距离"：竖放长船提前半个船长触发，横放只提前 20 m。
            DQuaternion groupRot = PartGeometry.EffectiveRotation(group.CurrentOrbit.rotation);
            bool hasPartGeometry = TryGetLowestPartClearance(group, relPos, groupRot, surfaceRadius,
                out double groundClearance, out DVector3 groundContact);
            if (!hasPartGeometry)
            {
                groundClearance = relPos.magnitude - surfaceRadius;   // 无零件：退回组原点（旧口径）
                groundContact = relPos;
            }
            if (groundClearance > 0.0) return;

            // Provider pose and spin use the same physical instant as the body-relative ship state.
            // Without an instance runtime, the existing Y-axis surface convention remains available.
            double impactSpeed = (relVel - Launch.GetSurfaceState.CoRotationVelocity(mgr, group.CelestialBodyId, relPos, physicsTick)).magnitude;
            (double latRad, double lonRad) = Launch.GetSurfaceState.BodyLongLat(mgr, group.CelestialBodyId, relPos, physicsTick);
            string spot = FormatLongLat(latRad, lonRad);
            string bodyName = mgr?.GetBodyName(group.CelestialBodyId) ?? "天体";
            int groupId = group.GroupId;

            // 导弹沿用 AVM 的在册身份；触地即结算弹头，避免进入舰船的安全着陆通知。
            var vehicleManager = Current.Game?.GetComponent<AutonomousVehicleManager>();
            var missile = vehicleManager?.GetRecord(groupId);
            if (missile != null && !string.IsNullOrEmpty(missile.missileDefName))
            {
                PhysicsLogMessage($"[Collision] Missile G{groupId} IMPACT on {bodyName} at ({spot}) — ground-relative speed {impactSpeed:F1} m/s.");
                var combat = Current.Game?.GetComponent<CombatManager>();
                if (combat != null)
                    combat.ExplodeMissileAt(group, missile, this);
                else
                {
                    vehicleManager!.UnregisterGroup(groupId);
                    DestroyGroup(groupId, $"导弹撞击{bodyName}（{spot}）");
                }
                return;
            }

            // D2b：多 part 船（>1 件）触地 ⇒ 残骸（玩家/AI 同规则）。
            if (Landing.SurfaceTouchdownService.IsMultiPartShip(this, group))
            {
                int wreckBodyId = group.CelestialBodyId;
                PhysicsLogMessage($"[Collision] Multi-part group {groupId} WRECKED on {bodyName} at ({spot}) — touchdown speed {impactSpeed:F1} m/s.");
                group.lastLandingOutcome = GroupLandingOutcome.Crashed;
                group.lastLandingGroundSpeedMps = impactSpeed;
                group.lastLandingPhysicsTick = physicsTick;
                group.lastLandingBodyId = wreckBodyId;
                FireGroupLandingHandlers(GroupCrashed, BuildGroupLandingEvent(group, impactSpeed, physicsTick, relPos, latRad, lonRad,
                    GroupLandingOutcome.Crashed, "multi-part-touchdown"));
                DestroyGroup(groupId, $"多 part 船触地{bodyName}（{spot}），接地 {impactSpeed:F1} m/s");
                SpawnWreck(mgr, wreckBodyId, relPos, physicsTick, groupId);
                return;
            }

            // P0-3（D4）：玩家有图船显式绕过速度门；AI 有图船触地即销毁（残骸 P1-1）；
            // AI/无图探针仍走下面的 IsSafeLandingSpeed 判据。
            int playerFactionId = Faction.OfPlayer.loadID;
            bool mappedSource = Landing.SurfaceTouchdownService.HasMappedSource(this, group);
            if (mappedSource && playerFactionId >= 0 && group.FactionId != playerFactionId)
            {
                int wreckBodyId = group.CelestialBodyId;
                PhysicsLogMessage($"[Collision] AI mapped group {groupId} DESTROYED on {bodyName} at ({spot}) — touchdown speed {impactSpeed:F1} m/s.");
                group.lastLandingOutcome = GroupLandingOutcome.Crashed;
                group.lastLandingGroundSpeedMps = impactSpeed;
                group.lastLandingPhysicsTick = physicsTick;
                group.lastLandingBodyId = wreckBodyId;
                FireGroupLandingHandlers(GroupCrashed, BuildGroupLandingEvent(group, impactSpeed, physicsTick, relPos, latRad, lonRad,
                    GroupLandingOutcome.Crashed, "ai-mapped-touchdown"));
                DestroyGroup(groupId, $"AI 有图组触地{bodyName}（{spot}），接地 {impactSpeed:F1} m/s");
                SpawnWreck(mgr, wreckBodyId, relPos, physicsTick, groupId);
                return;
            }

            bool playerTouchdown = Landing.SurfaceTouchdownService.CanHandle(this, group, playerFactionId);
            if (playerTouchdown)
            {
                SettleOnSurface(group, ref relPos, groundClearance);
                if (Landing.SurfaceTouchdownService.TryHandle(this, group, relPos, relVel, physicsTick, impactSpeed, latRad, lonRad,
                    allowUnsafeSpeed: true)) return;
            }

            // 判据本体 = `SpaceConstants.IsSafeLandingSpeed`（唯一权威、可纯测；本处只调用）
            if (!SpaceConstants.IsSafeLandingSpeed(impactSpeed))
            {
                if (PhysicsFragments.TryInterceptCrash(group, impactSpeed, surfaceRadius, relPos, relVel)) return;
                PhysicsLogMessage($"[Collision] Group {groupId} CRASHED into {bodyName} at ({spot}) — ground-relative impact speed {impactSpeed:F1} m/s (max safe {SpaceConstants.MaxSafeLandingSpeedMps:F0} m/s). Entities destroyed.");

                Messages.Message($"Group {groupId} 坠毁于{bodyName}（{spot}）：撞击速度 {impactSpeed:F1} m/s，超过安全限值 {SpaceConstants.MaxSafeLandingSpeedMps:F0} m/s。",
                    MessageTypeDefOf.ThreatBig);

                // 2026-12-28：通用坠毁事件（在 DestroyGroup 之前；group 仍可查；不改变原有销毁语义）。
                group.lastLandingOutcome = GroupLandingOutcome.Crashed;
                group.lastLandingGroundSpeedMps = impactSpeed;
                group.lastLandingPhysicsTick = physicsTick;
                group.lastLandingBodyId = group.CelestialBodyId;
                FireGroupLandingHandlers(GroupCrashed, BuildGroupLandingEvent(group, impactSpeed, physicsTick, relPos, latRad, lonRad,
                    GroupLandingOutcome.Crashed, "impact-speed"));

                // **坠毁 ⇒ 连地图一起销毁**（2026-10-07 用户裁定）—— 这件事现在**收口在 `DestroyGroup` 内部**，
                // 本处只把原因传进去（2026-10-08 用户裁定："地图处置收口进 DestroyGroup"）。
                DestroyGroup(groupId, $"坠毁于{bodyName}（{spot}），撞击 {impactSpeed:F1} m/s");
                return;
            }
            else
            {
                PhysicsLogMessage($"[Collision] Group {groupId} LANDED on {bodyName} at ({spot}) — ground-relative touchdown speed {impactSpeed:F1} m/s.");

                // 2026-11-29（P3）：落地结算前把组原点沿径向推到"最低零件刚好贴面"——
                // 长条船不再悬在半空落地，零件也不会陷进地表。只改位置（等价一次穿透投影），不改速度；
                // Landed 档随后按这个位置钉固连坐标。
                SettleOnSurface(group, ref relPos, groundClearance);

                if (Landing.SurfaceTouchdownService.TryHandle(this, group, relPos, relVel, physicsTick, impactSpeed, latRad, lonRad)) return;

                Messages.Message($"Group {groupId} 着陆于{bodyName}（{spot}）：接地速度 {impactSpeed:F1} m/s。",
                    MessageTypeDefOf.TaskCompletion);

                // **安全接地 ⇒ 进入 Landed 解析档（保船）**（2026-10-28 用户裁定）
                // 合并（2026-10-31）：远端那侧是"无图探针保留原结算（DestroyGroup）"，出自旧前提
                // （当时没有 Landed 解析档）。现口径：任何安全接地都进 Landed 档，`LandGroup` 不依赖 Map
                // （无图探针同样适用）⇒ 不把销毁支并回来。
                LandGroup(group, physicsTick);
                // 2026-12-28：通用安全接地事件（在 LandGroup 之后；不改 GroupLanded 语义）。
                group.lastLandingOutcome = GroupLandingOutcome.SafelyLanded;
                group.lastLandingGroundSpeedMps = impactSpeed;
                group.lastLandingPhysicsTick = physicsTick;
                group.lastLandingBodyId = group.CelestialBodyId;
                FireGroupLandingHandlers(GroupSafelyLanded, BuildGroupLandingEvent(group, impactSpeed, physicsTick, relPos, latRad, lonRad,
                    GroupLandingOutcome.SafelyLanded, "safe-touchdown"));
                return;
            }
        }

        /// <summary>P1-1/D2b：触地销毁后，在该 tile 放一个纯 WorldObject 残骸（无地图/永久/不可打捞）。</summary>
        private static void SpawnWreck(CelestialBodyManager? mgr, int bodyId, DVector3 relPos, double physicsTick, int groupId)
        {
            if (mgr == null) return;
            PlanetLayer? layer = Launch.GetSurfaceState.GetLayerForBody(mgr, bodyId);
            if (layer == null) return;
            int tileId = Launch.GetSurfaceState.EciToTile(relPos, mgr, bodyId, physicsTick);
            if (tileId < 0) return;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("PF_LandedWreck");
            if (def == null) { Log.Warning("[PFL Wreck] Missing WorldObjectDef PF_LandedWreck."); return; }
            var wreck = (Landing.LandedWreckWorldObject)WorldObjectMaker.MakeWorldObject(def);
            wreck.Tile = new PlanetTile(tileId, layer);
            wreck.SourceGroupId = groupId;
            Find.WorldObjects.Add(wreck);
        }

        /// <summary>P0-3：把组原点沿径向推到最低零件贴面；只改位置，不改速度。</summary>
        private static void SettleOnSurface(SpaceEntityGroup group, ref DVector3 relPos, double groundClearance)
        {
            if (groundClearance < 0.0 && relPos.sqrMagnitude > 1e-12)
            {
                DVector3 settle = relPos.normalized * (-groundClearance);
                group.CurrentOrbit.positionSystem = (SystemVec3)(group.CurrentOrbit.positionSystem.v + settle);
                group.OrbitDirty = true;
                relPos += settle;
            }
        }

        /// <summary>
        /// **最低零件到球面的径向距离**（2026-11-29 P3）。返回 false = 这艘船没有任何零件几何。
        /// `clearance` &gt; 0 = 在地表上方；`groundContact` = 最低零件朝向地表的那一点（天体局部系）。
        ///
        /// 口径：零件 OBB 沿"零件中心径向"的支撑距离（球面半径 ≫ 船体 ⇒ 径向即接触法线）。
        /// 竖放 560 m 长船支撑 ≈ 280 m（提前半个船长触发）；横放 ≈ 20 m（只提前 20 m）——
        /// 不是"一律用半长"，那会把横放的长船也提前 280 m 判撞地。
        /// </summary>
        private bool TryGetLowestPartClearance(SpaceEntityGroup group, DVector3 relPos, DQuaternion groupRot,
            double surfaceRadius, out double clearance, out DVector3 groundContact)
        {
            clearance = double.MaxValue;
            groundContact = relPos;
            bool has = false;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = GetEntityById(eid);
                if (entity == null) continue;
                var parts = entity.Parts;
                for (int i = 0; i < parts.Count; i++)
                {
                    var part = parts[i];
                    if (part == null) continue;
                    DVector3 center = relPos
                        + DVector3.Rotate(PartWorld.PartBoundsCenterGroupLocal(entity, groupRot, part), groupRot);
                    double dist = center.magnitude;
                    DVector3 n = dist > 1e-9 ? center.normalized : DVector3.up;
                    DQuaternion rot = PartWorld.PartWorldRotation(groupRot, entity, part);
                    PartGeometry.Axes(rot, out DVector3 ax, out DVector3 ay, out DVector3 az);
                    DVector3 half = part.boundsSizeShip * 0.5;
                    double support = System.Math.Abs(DVector3.Dot(ax, n)) * half.x
                                   + System.Math.Abs(DVector3.Dot(ay, n)) * half.y
                                   + System.Math.Abs(DVector3.Dot(az, n)) * half.z;
                    double c = dist - support - surfaceRadius;
                    if (!has || c < clearance)
                    {
                        clearance = c;
                        groundContact = center - n * support;
                        has = true;
                    }
                }
            }
            return has;
        }

        /// <summary>
        /// 组内任何零件/实体相对组原点的**保守最大半径**（O(实体数)，不碰零件）。
        /// 用于行星碰撞的便宜闸门：`|relPos| − 表面半径 &gt; 该值` ⇒ 不可能有零件贴地，直接走开。
        /// `entity.BoundsSize` 是"零件包围盒的尺寸"（不是偏移），所以用 `Position + 2×尺寸` 才是保守上界。
        /// </summary>
        private double GroupMaxExtentFromOrigin(SpaceEntityGroup group)
        {
            double extent = 0.0;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = GetEntityById(eid);
                if (entity == null) continue;
                double r = entity.Position.magnitude + 2.0 * entity.BoundsSize.magnitude;
                if (r > extent) extent = r;
            }
            return extent;
        }

        /// <summary>
        /// **跑批器/框架这一段异常的"留痕"出口**（2026-10-08 加固）：去重限频（同一消息只报第一次 + 每 600 次再报一次），
        /// 目的是把"每步都抛 ⇒ 后面的跑批器与超时判定被一起跳过 ⇒ 用例静默冻结"这一类事故**直接显形**。
        /// 用 `Log.Error`（红字）：这条路径上静默是最贵的代价（2026-10-08 我为此查了一整个会话）。
        /// </summary>
        private static readonly Dictionary<string, int> acceptanceTickErrorCounts = new();

        private static void LogAcceptanceTickException(Exception ex)
        {
            string key = ex.GetType().Name + ": " + ex.Message;
            acceptanceTickErrorCounts.TryGetValue(key, out int n);
            acceptanceTickErrorCounts[key] = n + 1;
            if (n == 0 || n % 600 == 0)
            {
                Log.Error($"[验收·异常] 每步块里的跑批器抛出异常（第 {n + 1} 次）⇒ **本步后面的跑批器与异步超时判定都会被跳过**；若持续出现就是「用例冻结（无结算/无超时）」的根因：{ex}");
            }
        }

        /// <summary>
        /// **是否处于「战斗动作」= 交战** —— [D7②] 的信号源。
        ///
        /// **不新建任何交战触发**（2026-10-08 用户裁定："我们本来那个就有，用那个就行"）：
        /// 直接读**既有的唯一口径** `TimeScaleManager.IsInCombatAction()` ——
        /// 它 = **有射弹在飞**（`CombatManager.IsBattleActive` = `activeProjectiles.Count > 0`，
        /// 与"子弹时间"降速用的是同一个源）**或** 导弹处于 Attack 终末自动段（`HasActiveAttack`）。
        /// 那个判据原本是 private（只有时间流速闸在用），本批让它公开 + 走组件缓存，两个读者共用一份实现。
        /// ⚠ 因此它的覆盖比"只看射弹"更宽（导弹终末也算）—— 这正是既有口径的原意。
        /// </summary>
        private bool CombatActionActive
        {
            get
            {
                var tsm = timeScaleRef.Get();
                return tsm != null && tsm.IsInCombatAction();
            }
        }

        /// <summary>
        /// **船上地图处置（销毁收口点）** —— 由 `DestroyGroup` 统一调用（2026-10-08 用户裁定：
        /// "地图处置收口进 `DestroyGroup` 内部"）。**不静默**：日志写明丢掉了什么 + **原因**；
        /// 小人走原版 `MapDeiniter` 的"地图关闭"路径（发信 + 转世界，不凭空消失）。
        /// 相机/当前地图的切换由原版 `Game.DeinitAndRemoveMap` 负责（正在看这张图时会自动切走）。
        /// ⚠ 归档过（`MapArchiveManager`）的船，档案是独立文件 ⇒ 地图被销毁后仍可取档。
        /// </summary>
        private void DisposeGroupMap(int groupId, int mapId, string? reason)
        {
            try
            {
                Map map = SpaceMapGenerator.FindPocketMap(mapId);
                if (map == null) return;
                int buildings = map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial).Count;
                int pawns = map.mapPawns.AllPawnsSpawned.Count;
                SpaceMapGenerator.DestroyShipMap(map);
                PhysicsLogMessage($"[地图] G{groupId} 销毁 ⇒ **船上地图 {mapId} 已清场**：{buildings} 个建筑、{pawns} 个小人（按原版「地图关闭」处理）｜原因：{(string.IsNullOrEmpty(reason) ? "未给（DestroyGroup 调用点未传）" : reason)}");
            }
            catch (Exception ex)
            {
                // 收尸路径吞异常是最难查的一类事故 ⇒ 至少留一行红字（但不要连带把主循环炸掉）
                PhysicsLogError($"[地图] G{groupId} 处置船上地图 {mapId} 时出错：{ex}");
            }
        }

        /// <summary>
        /// **搬运收尾时按需恢复悬浮**（起搬前在悬着才恢复；`where` 只进日志："到达" / "中止"）。
        /// **唯一实现**：到达分支与"交战中止"分支共用（两处各写一份 = 两套权威）。
        /// 不恢复时**必留一行 Warning**（大气层里没有悬浮 = 开始掉，不静默）。
        /// </summary>
        private void TryResumeHoverAfterTransfer(SpaceEntityGroup group, IPropulsionSource src, string where)
        {
            if (!group.hoverResumeAfterTransfer) return;
            group.hoverResumeAfterTransfer = false;
            bool wantAnalytic = group.hoverResumeAnalytic;
            bool dry = src == null || src.TotalPropellantMass <= 0.0;
            string? why = null;
            bool ok = !dry && CanHover(group, wantAnalytic, out why) && SetHoverCore(group, true);
            if (ok && wantAnalytic) group.hoverAnalytic = true;
            if (ok)
            {
                PhysicsLogMessage($"[搬运] G{group.GroupId} {where} ⇒ **恢复{(wantAnalytic ? "解析" : "物理")}档悬浮**（定点 = 当前位置：φ={group.hoverLatRad:F5} λ0={group.hoverLonRad0:F5} 高度 {group.hoverAltitudeMeters:F1} m）");
            }
            else
            {
                PhysicsLogWarning($"[搬运] G{group.GroupId} {where}，但**没能恢复悬浮**（{(dry ? "料尽" : (why ?? "原因未给"))}）——⚠ 在大气层里它会开始掉；要么手动按悬浮，要么离开大气");
            }
        }

        /// <summary>
        /// **选 tile 主动降落的报价**（只读，不动任何状态）—— 校验链 + <see cref="LandingQuote"/> + 工质可行性。
        /// UI 的"能不能落/要多少"与结算 <see cref="TryLandAtTile"/> **共用这一条链**（两处各写一份 = 两套权威）。
        ///
        /// 校验链（顺序即拒绝优先级）：① 编队有效可动 · ② 目标天体有固体表面 · ③ 该天体有地表网格且 tile 合法
        /// · ④ 距离门（<see cref="LandingQuote.MaxSurfaceDistance"/>）· ⑤ Δv 可行性（工质）。
        /// </summary>
        public bool TryQuoteLanding(SpaceEntityGroup group, int targetBodyId, PlanetTile target,
            out LandingQuote.Result quote, out BurnEstimate est, out string bodyName, out string spot,
            out string? reason)
        {
            quote = default;
            est = default;
            bodyName = string.Empty;
            spot = string.Empty;
            reason = null;

            if (group == null || !group.IsActive) { reason = "编队无效"; return false; }
            if (!group.IsMovable) { reason = "编队不可动"; return false; }

            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (mgr == null) { reason = "天体管理器缺失"; return false; }
            var body = mgr.GetBodyById(targetBodyId);
            if (body == null) { reason = $"天体 {targetBodyId} 不存在"; return false; }
            bodyName = mgr.GetBodyName(targetBodyId);
            if (!body.hasSurface) { reason = $"{bodyName} 没有固体表面 ⇒ 不能降落"; return false; }

            var layer = Launch.GetSurfaceState.GetLayerForBody(mgr, targetBodyId);
            if (layer == null) { reason = $"{bodyName} 没有地表网格（layer 缺失）"; return false; }

            // ⚠ **跨层错配必须在这里挡住**：tile 索引在另一层上"看起来合法"（越界检查会放行），
            //   但落点会在**另一个天体**上 ⇒ 静默落到别处。比的是 LayerDef（实例可能不是同一个对象）。
            if (!target.Valid) { reason = "尚未选中落点（在星球视图上点一个 tile）"; return false; }
            if (!string.Equals(target.LayerDef?.defName, layer.Def?.defName, StringComparison.Ordinal))
            {
                reason = $"选中的落点不在{bodyName}的地表上（当前选中的是另一层地表 —— 先用「查看天体」切过去）";
                return false;
            }
            int tile = target.tileId;
            if (tile < 0 || tile >= layer.TilesCount)
            {
                reason = $"落点 tile {tile} 越界（合法 0..{layer.TilesCount - 1}）";
                return false;
            }

            double tick = TimeScaleManager.GetPhysicsTickSafe();
            double omega = Launch.GetSurfaceState.RotationOmega(mgr, targetBodyId);
            // ⚠ 参考系硬约定（见 LandingQuote 类注释）：船用 **CurrentOrbit**（系统系）、天体用 GetBody*Offset
            DVector3 offPos = GetBodyOffsetSystem(targetBodyId, tick).v;
            DVector3 offVel = GetBodyVelocityOffsetSystem(targetBodyId, tick).v;
            DVector3 tileFixed = Launch.GetSurfaceState.TileToFixedPosition(layer, tile, body.radius);

            // ⚠ 报价面必须与渲染/EciToTile 用同一个 provider 姿态：ExistingCelestialEphemerisBridge 也走
            //   FixedSurfaceState/EvaluateSurface；legacy Evaluate 只用标量 omega，会忽略 provider 的
            //   GetBodyMotion.Orientation（2026-12-09 月球 4606 km 的根因）。
            if (mgr.TryGetCelestialRuntime(out _))
            {
                var surface = Launch.GetSurfaceState.FixedSurfaceState(mgr, targetBodyId, tileFixed.normalized * body.radius, tick);
                quote = LandingQuote.EvaluateSurface(group.CurrentOrbit.positionSystem.v, group.CurrentOrbit.velocitySystem.v,
                    offPos, body.radius, offPos + surface.pos, offVel + surface.vel);
            }
            else quote = LandingQuote.Evaluate(group.CurrentOrbit.positionSystem.v, group.CurrentOrbit.velocitySystem.v,
                offPos, offVel, body.radius, omega, tileFixed, tick);
            if (!quote.ok) { reason = quote.reason; return false; }

            // 落点经纬度（tile 的**固连**经纬度；走既有唯一实现 —— 这里只是把落点换到天体中心系）
            (double latRad, double lonRad) = Launch.GetSurfaceState.BodyLongLat(mgr, targetBodyId, quote.tilePos - offPos, tick);
            spot = FormatLongLat(latRad, lonRad);

            // Δv 可行性：**沿用既有唯一判据**（主网/RCS 接力语义），不另写一份火箭方程
            est = EstimateLandingBurn(group, quote.deltaV);
            if (!est.Feasible)
            {
                reason = $"工质不足：本次需 Δv {quote.deltaV:F0} m/s（工质 {est.RequiredPropellant:F0} kg），当前可达 {est.MaxDeltaV:F0} m/s";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 最近一次主动降落扣料的读数，只作探针/判据用，不序列化。
        /// 语义：`lastLandingQuotedDeltaV` = 当时报的价（m/s）；`lastLandingConsumedKg` = 实际扣掉的工质（kg）。
        /// 两者应满足同一套火箭方程（判据在 `LandingAcceptanceRunner`）。
        /// </summary>
        public double lastLandingQuotedDeltaV = -1.0;
        public double lastLandingConsumedKg = -1.0;

        public bool TryLandAtTile(SpaceEntityGroup group, int targetBodyId, PlanetTile target, out string? reason)
        {
            bool started = Landing.LandingTransitService.TryStart(this, group, targetBodyId, target, 180, out _, out var report);
            reason = started ? null : report.Text;
            if (started) Messages.Message("PFL_LandingStarted".Translate(group.GroupId), MessageTypeDefOf.NeutralEvent);
            return started;
        }

        /// <summary>
        /// 从 group 的推进源工质池扣除工质。返回实际扣除量（kg，受存量截断）。
        /// 实际扣除 < 需求表示工质已耗尽（或无推进源）。
        /// </summary>
        /// <summary>扣工质。**返回 float 是边界 cast**：内部累加器（`IPropulsionSource`）已是 double
        /// （见 `PropulsionData.mass` 的说明）；请求量 `kg` 的 float 量化 ~1e-8 kg 量级，
        /// 比"累加器 float 分辨率 7.8 g"低 5 个数量级 ⇒ 不影响那个已被钉死的缺陷。</summary>
        /// <summary>探针用：本组**罐件**燃料之和（kg）。零件化之后这才是燃料的权威账本。</summary>
        private double SumTankKg(SpaceEntityGroup group)
        {
            double sum = 0.0;
            if (group == null) return sum;
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e == null) continue;
                var parts = e.PartsList;
                for (int i = 0; i < parts.Count; i++)
                {
                    var t = parts[i]?.GetComponent<Components.PropellantTankComponentData>();
                    if (t != null && t.massKg > 0.0) sum += t.massKg;
                }
            }
            return sum;
        }

        private float ConsumeGroupPropellant(SpaceEntityGroup group, PropellantDef def, float kg)
        {
            if (def == null || kg <= 0f || group == null) return 0f;   // 无群组/无工质 → 扣 0
            // [调试] 无限燃料（`group.debugInfinitePropellant`）：**报告"扣完了"但一动也不动**。
            // 放在**唯一的扣减口**上 ⇒ 悬浮/解析档/搬运/料尽判据全都自动跟着"料一直在"，
            // 而质量与推力一个字都没改（**不能靠把罐加大来假装无限**：那会把重量加上去、反而悬不住）。
            if (group.debugInfinitePropellant) return kg;
            var src = GetGroupPropulsionSource(group);
            if (src == null) return 0f; // 无推进源 → 扣 0
            return (float)src.TryConsumePropellant(def, kg);
        }

        /// <summary>
        /// **按网络扣工质**（C-full 块池，2026-11-03）：网络带 `(stageId, blockId)` 时只从该块的罐/条目扣；
        /// 块身份为 -1（导弹/地图侧/旧数据）⇒ 回落旧的聚合口径（行为不变）。
        /// </summary>
        private float ConsumeGroupPropellant(SpaceEntityGroup group, PropellantNetwork network, float kg)
        {
            if (network?.propellant == null || kg <= 0f || group == null) return 0f;
            if (group.debugInfinitePropellant) return kg;

            if (network.blockId >= 0)
            {
                foreach (int eid in group.GetEntityIds())
                {
                    var e = GetEntityById(eid);
                    if (e == null) continue;
                    if (!HasBlockPropulsion(e, network.propellant, network.stageId, network.blockId)) continue;
                    return (float)e.TryConsumePropellantBlock(
                        network.propellant, network.stageId, network.blockId, kg);
                }
            }

            var src = GetGroupPropulsionSource(group);
            return src == null ? 0f : (float)src.TryConsumePropellant(network.propellant, kg);
        }

        private static bool HasBlockPropulsion(SpaceEntity e, PropellantDef def, int stageId, int blockId)
        {
            var list = e.propulsion;
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                if (d != null && d.propellant == def && d.stageId == stageId && d.blockId == blockId) return true;
            }
            return false;
        }

        /// <summary>无 Map 主推型双罐燃料摘要（主网 vs RCS 网，同 def 去重后合计）供 [Thrust] 日志。</summary>
        private string NoMapFuelSummary(SpaceEntityGroup group)
        {
            var src = GetGroupPropulsionSource(group);
            if (src == null) return "无源";
            double main = 0.0, rcs = 0.0;
            var seenMain = new HashSet<PropellantDef>();
            var seenRcs = new HashSet<PropellantDef>();
            foreach (var n in src.Networks)
            {
                if (n.propellant == null) continue;
                double m = src.GetPropellantMass(n.propellant);
                if (n.HasRcsEngines)
                {
                    if (seenRcs.Add(n.propellant)) rcs += m;
                }
                else if (seenMain.Add(n.propellant))
                {
                    main += m;
                }
            }
            return $"主={main:F0} RCS={rcs:F0}kg";
        }

        /// <summary>
        /// 取 group 的推进源：优先任一实体关联的 SpaceMapComp（Map 建筑引擎/工质）；
        /// 无 Map 时 = 自带推进实体（导弹/载荷等纯物理实体，PropulsionData）：
        ///   1 个 → 该实体（单发/火箭热路径，行为不变）；
        ///   &gt;1 个（弹群，2026-09-08 思路 A）→ 群级聚合器 GroupPropulsionAggregator
        ///   （N 引擎同步：推力/流率全组合并、工质按实体分摊——燃料归实体自己，无记账）。
        /// 聚合器按「实体集版本 ⊕ 各推进实体推进版本」指纹缓存在 group 上复用（2026-09-10
        /// 性能第 1 条）：多实体组每物理步被查 4+ 次，缓存后 BuildNetworks 每变更只跑一次。
        /// 并行只读安全：指纹与 Networks 只依赖实体集与推进数据，物理步内无人变更它们
        /// （消耗工质只改存量，不入指纹）；唯一并行区 Parallel.For 每组恰好一个迭代。
        /// </summary>
        public IPropulsionSource? GetGroupPropulsionSource(SpaceEntityGroup group)
        {
            // B6：先看本组有多少张图 —— 多图/图+无图实体都走多源聚合；一图也走（口径统一）。
            // P0-1：走 SpaceEntity 的图链缓存（只随挂图/解挂/主图变化失效），不再每次扫全部 part。
            int mapStamp = group.entitySetVersion;
            int mapCount = 0;
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e == null) continue;
                if (e.HasPropulsionData)
                    mapStamp = mapStamp * 31 + e.PropulsionVersion;
                mapStamp = mapStamp * 31 + e.mapLinkVersion;
                var mapIds = e.GetPartLinkedMapIdsCached();
                for (int i = 0; i < mapIds.Count; i++)
                {
                    var mc = e.GetMapComp(mapIds[i]);
                    if (mc == null) continue;
                    mapCount++;
                    mapStamp = mapStamp * 31 + mc.NetworksVersion;
                    mapStamp = mapStamp * 31 + (int)mc.disabledSystems;
                    mapStamp = mapStamp * 31 + 1;   // 图数变化也进指纹
                }
            }

            if (mapCount > 0)
            {
                var agg = group.cachedMapPropulsionAggregator;
                if (agg == null || agg.SourceStamp != mapStamp)
                {
                    var sources = new List<IPropulsionSource>(mapCount + 2);
                    var seenMaps = new HashSet<int>();
                    foreach (int eid in group.GetEntityIds())
                    {
                        var e = GetEntityById(eid);
                        if (e == null) continue;
                        var mapIds = e.GetPartLinkedMapIdsCached();
                        for (int i = 0; i < mapIds.Count; i++)
                        {
                            var mc = e.GetMapComp(mapIds[i]);
                            if (mc != null && seenMaps.Add(mc.map.uniqueID)) sources.Add(mc);
                        }
                        if (e.HasPropulsionData) sources.Add(e);
                    }
                    agg = new CompositePropulsionSource(sources, mapStamp);
                    group.cachedMapPropulsionAggregator = agg;
                }
                return agg;
            }

            var mapComp = group.GetLinkedMapComp();
            if (mapComp != null) return mapComp;
            SpaceEntity? first = null;
            int n = 0;
            // 指纹复用既有遍历计算（每实体 2 次整数运算），无需在增删实体/改推进处回调置脏。
            int stamp = group.entitySetVersion;
            foreach (int eid in group.GetEntityIds())
            {
                var e = GetEntityById(eid);
                if (e == null || !e.HasPropulsionData) continue;
                if (first == null) first = e;
                n++;
                stamp = stamp * 31 + e.PropulsionVersion;
            }
            if (n == 1) return first;
            if (n > 1)
            {
                var agg = group.cachedPropulsionAggregator;
                if (agg == null || agg.SourceStamp != stamp)
                {
                    agg = new GroupPropulsionAggregator(group, this, stamp);
                    group.cachedPropulsionAggregator = agg;
                    if (PerfProbe.Enabled) PerfProbe.AggRebuild(group, group.entitySetVersion, stamp, n);
                }
                else if (PerfProbe.Enabled)
                {
                    PerfProbe.AggReuse(group.GroupId);
                    if (PerfProbe.ShadowChecks && PerfProbe.ShouldShadowAgg())
                        ProbeAggregatorShadow(group, agg);
                }
                return agg;
            }
            return null;
        }

        /// <summary>
        /// 探针（第 1 条影子校验）：用同一 group/指纹现建一个聚合器（= 优化前的旧行为：每次现建），
        /// 与缓存实例逐网络比对（工质引用 / 推力 / 流率 / 主-RCS 归属），并核对燃料总量与容量是否实时。
        /// 任何差异即"缓存陈旧"，由 PerfProbe 红字报出。仅在探针开启且命中节流时调用。
        /// </summary>
        private void ProbeAggregatorShadow(SpaceEntityGroup group, GroupPropulsionAggregator cached)
        {
            var fresh = new GroupPropulsionAggregator(group, this, cached.SourceStamp);
            var a = cached.Networks;
            var b = fresh.Networks;
            if (a.Count != b.Count)
            {
                PerfProbe.AggShadowResult(false, $"G{group.GroupId} 网络数 缓存={a.Count} 现建={b.Count}");
                return;
            }
            for (int i = 0; i < a.Count; i++)
            {
                if (!ReferenceEquals(a[i].propellant, b[i].propellant))
                {
                    PerfProbe.AggShadowResult(false, $"G{group.GroupId} 网络{i} 工质引用不同：{a[i].propellant}≠{b[i].propellant}");
                    return;
                }
                if (a[i].HasRcsEngines != b[i].HasRcsEngines)
                {
                    PerfProbe.AggShadowResult(false, $"G{group.GroupId} 网络{i} 主/RCS 归属不同");
                    return;
                }
                if (Math.Abs(a[i].Thrust - b[i].Thrust) > 1e-3f || Math.Abs(a[i].MassFlow - b[i].MassFlow) > 1e-6f)
                {
                    PerfProbe.AggShadowResult(false,
                        $"G{group.GroupId} 网络{i} 参数不同：推力 {a[i].Thrust:F6}≠{b[i].Thrust:F6} 流率 {a[i].MassFlow:F6}≠{b[i].MassFlow:F6}");
                    return;
                }
            }
            // 燃料/容量必须实时（缓存不得固化存量——这是第 1 条"物理是否不及时"的关键判据）
            if (Math.Abs(cached.TotalPropellantMass - fresh.TotalPropellantMass) > 1e-3f
                || Math.Abs(cached.TotalPropellantCapacity - fresh.TotalPropellantCapacity) > 1e-3f)
            {
                PerfProbe.AggShadowResult(false,
                    $"G{group.GroupId} 燃料/容量不一致：存量 {cached.TotalPropellantMass:F3}≠{fresh.TotalPropellantMass:F3} 容量 {cached.TotalPropellantCapacity:F3}≠{fresh.TotalPropellantCapacity:F3}");
                return;
            }
            PerfProbe.AggShadowResult(true, null);
        }

        /// <summary>group 当前质量（kg）= Σ 实体结构质量 + 推进源工质总量。</summary>
        /// <summary>油门份额（aCmd/可用 a，截到 1）——头步定点读数用。</summary>
        private static double dvFullSafe(double aCmd, double accel) => accel > 0.0 ? Math.Min(1.0, aCmd / accel) : 0.0;

        /// <summary>编组质量（kg）。`src = null` ⇒ **干质量**口径（故参数显式可空）。</summary>
        private double GetGroupMass(SpaceEntityGroup group, IPropulsionSource? src)
        {
            double mass = 0.0;
            foreach (int eid in group.GetEntityIds())
            {
                if (entities.TryGetValue(eid, out var e))
                    mass += e.TotalMass;
            }
            if (src != null)
                mass += src.TotalPropellantMass;
            return mass;
        }

        /// <summary>
        /// group 级 dV 显示数据（剩余/最大/工质），供信息面板展示。
        /// 与实体 RemainingDeltaV 同口径：ve·ln(wet/dry)。
        /// </summary>
        /// <summary>群组 dV/工质读数。**工质两项是 double**（与累加器同精度：面板/验收读数不该比物理更粗）。</summary>
        /// <summary>
        /// **[A8]/③ 面板口径：某工质网该显示什么**（"全推续航"而不是 Δv）—— 2026-10-07 补。
        ///
        /// **为什么**：Tsiolkovsky 的 Δv 对**吸气式**没有指挥意义 —— 它的 `ve_eff` 是**包线给定**的等效值，
        /// 随 ρ 与 Mach 变，"还能变多少速"由当时的空气决定 ⇒ 能答的只有"**这么开还能开多久**"（`存量/ṁ`）。
        /// 判据（"这条网是不是环境相关"）= **有包线表 或 有附带进气**：两者任一存在，Δv 就不是可承诺量。
        ///
        /// **本件只给口径与数据（单一出处）**：面板 UI 在 PFView 那条线，本线不碰它的文件。
        /// 返回：每条网 —— 工质 / 是否环境相关（该显示续航）/ 全推续航秒 / 该网现存料（kg）/ ṁ。
        /// </summary>
        public List<(PropellantDef propellant, bool environmentDependent, double enduranceSeconds,
            double propellantMass, double massFlow)> GetGroupEnduranceReport(SpaceEntityGroup group)
        {
            var result = new List<(PropellantDef propellant, bool environmentDependent, double enduranceSeconds,
                double propellantMass, double massFlow)>();
            if (group == null) return result;
            var src = GetGroupPropulsionSource(group);
            if (src == null) return result;

            var nets = src.Networks;
            for (int i = 0; i < nets.Count; i++)
            {
                var n = nets[i];
                if (n.MassFlow <= 0f) continue;                      // 不成网的条目（如空气罐）不在此列
                // "环境相关" = 有包线表（a≠0 / 折线）**或**要另外抽气（空气）⇒ Δv 不可承诺，改报续航
                bool envDependent = n.envelopeTerms != null || n.gasDraws != null;
                double fuel = n.AvailableMass(src);
                result.Add((
                    n.propellant,
                    envDependent,
                    AirBreathingCore.FullThrottleEnduranceSeconds(fuel, n.MassFlow),
                    fuel,
                    n.MassFlow));
            }
            return result;
        }

        public (float remainingDv, float maxDv, double propellantMass, double propellantCapacity) GetGroupDeltaV(SpaceEntityGroup group)
        {
            if (group == null) return (0f, 0f, 0f, 0f);
            var src = GetGroupPropulsionSource(group);
            if (src == null) return (0f, 0f, 0.0, 0.0);
            if (src.EffectiveVe <= 0f)
                return (0f, 0f, src.TotalPropellantMass, src.TotalPropellantCapacity);
            double dry = GetGroupMass(group, null);
            double wet = dry + src.TotalPropellantMass;
            double wetMax = dry + src.TotalPropellantCapacity;
            float remaining = wet > dry ? (float)(src.EffectiveVe * Math.Log(wet / dry)) : 0f;
            float maxDv = wetMax > dry ? (float)(src.EffectiveVe * Math.Log(wetMax / dry)) : 0f;
            return (remaining, maxDv, src.TotalPropellantMass, src.TotalPropellantCapacity);
        }



        // ── 持久化 ──


    }
}
