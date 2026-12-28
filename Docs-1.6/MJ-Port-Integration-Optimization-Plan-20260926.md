> [English Translation](#english-translation)

> ⚠ **本文已降级为「证据与推演」。唯一可执行面 = 仓库根 `Final-Plan-20260926.md`。**
> **后续任何新结论只写进那一份**；本文只被引用，不再新增条目（防止"同一件事两个说法"= 两个权威）。
> 本文保留的价值：每一条"为什么这么判"的原始论证，以及**全部已撤回/已改判项的理由**（防止再被提出）。

# MJ 移植融合优化计划（P26/P28 落地 + P29–P34）

- 日期：2026-09-26
- 状态：**计划稿，未动工**（本文件是施工依据，不是设计讨论记录）
- 归属：**`Performance-Optimization-Todo-20260909.md` 的续篇**。该文件仍是性能面的**唯一台账**；
  本文件是它 `新增挂账（2026-09-19）` 一节的展开与续排，**编号接着台账排，不另起一套**（本库有"一个概念一个权威"的硬纪律）
- 上游依据：`ThirdParty/MechJebLib/README.md`（逐字不变式）· `Handoff-20260922-MJ-Port-Remaining-Work.md`（现场与已完成项）· `奇思妙想台账-20260917.md`（历史实测数）

---

## §0 一页入口

### 0.1 现场一句话

**移植进来的 MJ 库本体不是成本中心——接缝才是。** 走游戏运行路径的 MJ 代码全是纯结构体纯函数、零分配；
真正花钱的是三件事：①一个**本可以关掉的观测仪器**（燃烧诊断块，台账 P28 已登记"长期应可关"）常驻生产；
②规划尖峰（`MakePlan` ≤4320 次 Lambert 求解，含"每次不可行都抛/接异常"）；
③宿主适配层**把已有的东西算第二遍**（每次调用重建 `OrbitView`、每次调用问一遍 `GetComponent`、同一帧两次传播）。

⇒ 本批的目标一句话：**把"身体"改到不再对移植进来的器官做重复功，器官本身一个字不动。**

> 📌 **另有两块不在本批内**：
> ①**表示层一致性**（类型 / 坐标系 / 换系点的混乱）——**手性那一半已结清、不是问题**；
> 但"一个类型扛多个系、同一对换算多份实现"确实存在**并已造成事故**，且本次核查**新抓到一处疑似活缺陷**。
> 见 **§8**（与性能批严格分开，唯一交集是 N2 并进 P26）。
> ②**转换最小化**（用户 2026-09-26 裁定"**必要时可以改移植过来的 MJ**，让 MJ 与 PFL 之间尽可能少转换"）——
> 结论是：**最贵的那个转换（极轴 +Y↔+z）不值得消**（消它要放弃 6179 条上游验收），
> 该做的是"让那一次转换不可能漏" + 消掉三个便宜的。见 **§9**。

### 0.2 移植面规则（**2026-09-26 用户裁定后重写：可以改，但要分档**）

**用户原话**："**必要时可以修改我们移植过来的 MJ 部分，使得移植的 MJ 和我们的 PFL 之间尽可能少转换。**"
⇒ 原先"逐字不变式 = 一个字不许动"**已作废**。（该不变式原是我们自己写进 `ThirdParty/MechJebLib/README.md` 的护栏，
不是上游要求；它的**真实价值**是——**上游那 6179 条用例是我们最强的验证资产**。所以新规则按"改一下要付多少验证成本"分档。）

| 档 | 允许的改动形态 | 上游用例 | 判据 |
|---|---|---|---|
| **T-A ✅ 鼓励** | **语句级重写，公式与求值序都不变**：提循环不变量、提局部变量、同一个子表达式只算一次、加 `[MethodImpl(AggressiveInlining)]` | **仍全绿** ⇒ **验证资产完好** | 逐位差分（§4.1）+ 移植用例数不减 |
| **T-B ⚠ 逐条裁定** | **加可选参数、默认值 = 上游行为**（例：把"极轴"参数化，默认 `+z`） | 仍全绿，但**宿主走的那条路不被上游覆盖** | 需**自建**差分：宿主路径 vs 上游路径（默认参数）逐位比 |
| **T-C ❌ 不做** | **改公式 / 改约定 / 改默认容差 / 改迭代上限**（例：把 MJ 的 `+z` 极轴改成 `+Y`） | **红** ⇒ **资产作废** | 必须自建整套替代验证。**不值得**——见 §9.2 |

**另两条不变**（与本次裁定不冲突，它们是**架构**裁定不是"保护上游"）：
- **K1**：`ODE/` 是验收层的数值参照、**不许接进物理步或规划路径**；生产传播权威仍是 `NBodyIntegrator.ThirdOrderTaylorStep`。
  本批**不新增第二条传播链**。
- **K2**：移植面**只能在 net48 编译**（`Angles.cs` 靠 net48 没有 `Math.Asinh` 才通得过）；不许链进 net8 工程。

> ⚠ **T-A 的边界要说清**：`Math.Pow(x,2.0) → x*x` **不算 T-A**——`pow` 是否特判 `y=2.0` 不是 CLR/CRT 保证，
> 而目标运行时是 Unity/Mono 的 libm ⇒ 属**待实测**（§3-F）。`x*x*x` 替 `Pow(x,3.0)` 同理。
> **可证的只有 `Statics.Powi(x,3)`**（平方-乘序 = `(x*x)*x`，与 C# 同结合序）。


> ⚠ **台账 P26 的既有裁定同样有效**（`Performance-Optimization-Todo-20260909.md` 末段，原话）：
> "**P26 是为正确性买的时间**（方向量化会吃掉不变量 1%、e 数倍），**不要为了省它把节拍改回去** ✗ ——
> 真要省，应改成『**只在方向变化超过阈值时重算**』（保正确性、降频次），而不是退回固定节拍。"
> ⇒ 本批次对 P26 的处置**只许做"让每次调用更便宜"，不许动刷新节拍**；"按阈值重算"是台账指定的形态，要做必须单独一条、且不带第二机制。

### 0.3 三类改动（本批唯一的分类轴；照 `先照 MJ、创新放最后` + `别让能用的基干丢在对小处的打磨里` 两条既有裁定）

| 类 | 定义 | 默认动作 | 硬要求 |
|---|---|---|---|
| **修** | 做同样的数学、但少做功；或让代码做到它自己声明要做的事 | **做** | 必须能写出"为什么逐位相同"或"为什么只是少读了没读的东西" |
| **融合** | 消除"我们一份、MJ 一份"的**两份权威** | 做，但**逐条裁定** | 归零判据 = `git grep` 点名删除物**零调用点**（J2 / V1） |
| **偏离** | 会改变数值（哪怕只是末位）、或改变结构选择的 | **不做** | 要做必须有**实测数字 + 回撤点 + 就地标注**；出现"以前能、现在不能"⇒ **先撤偏离、还原基干** |

**本批 90% 是「修」。** 偏离项集中在 §3-F，**默认全部不做**，登记只为让下一个会话不必重新发现它们。

### 0.4 怎么排（详表在 §6，这里只给骨架）

```
第 0 波  记基线（§1.1 闸门四数 + §4.3 读数）+ 先拷一份旧 DLL      ← 仪器先行
A 波     P36（1 行缺陷，先修）→ P28 落地 + P35                    ← 关掉那台常驻生产的观测仪器
B 波     P44 → P38 → P37 → P29 → P33                            ← 削规划尖峰（P44/P38 逐位可证，不依赖测量）
C 波     P30 → P26 落地（含 N2）→ P41 → P31 → P32 + P42           ← 每帧 / 每物理步的边界去重
D 波     P39 · P40 · P43 · P34 · E3 · E4                          ← 微观与卫生，一次一条
E 波     §9 转换最小化（**独立一批，不是性能**）
登记不动  E1/E2/E5 · F 组
```

> ⚠ **缩批条件（先写在这里，免得做到一半才发现不该做）**：
> §2.3 的既有实测已表明，1x 下**物理步在数量级上不可能造成"一直卡"**（0.01% 墙钟）。
> 因此本批的正当性不是"救卡顿"，而是三件别的：①去掉白做功 ②削掉跨帧尖峰 ③**让移植面与宿主层真正融合**。
> ⇒ 若第 0 波读数显示**诊断段占比 < 1% 且同一场景从不出现 `[阶梯·耗时]` 尖峰**，
> **B 波降级为"只做 P44 + P38"**（这两条逐位可证、与读数无关），其余退回登记状态。
> **"测完发现不值得做"是本批的合法结论之一**，比"做到 D 波才发现数字没动"好。

### 0.5 停止判据（"优化够了"的可判定门槛，不是感觉够快）

与台账既有判据**同源**（`Performance-Optimization-Todo-20260909.md` P26 段的判据行："物理步墙钟里『感知/诊断 + 燃烧方向刷新』占比 < 1%"；
完整三条在 `视野与电子战实施计划-20260915.md:853`）：

1. **观测/诊断段墙钟 = 0，或被并入分段计时后占比 < 1%**（P28 落地后这一条直接成立）；
2. **`[阶梯·耗时]` 在固定场景里不再出现 > 2 ms 的行**，或这些行有**已知的单次上限 + 重试节流**（P29/P33）；
3. **`[帧耗时·GUI]` 在"PlanEditor + ManeuverPlanner 同开"的场景里不高于基线**（P30）。

⚠ **这三条的使能条件是"有分段计时"**——没有分段计时就没法测，判据会撒谎。
⚠ **判据测的位置必须与成本实际所在的位置一致**（本库登记过的失败形态，写在台账 P26 段）。

---

## §1 现场状态与冻结约束

### 1.1 开工前先对这几个数

| 项 | 值 | 出处 |
|---|---|---|
| HEAD | `0f41681`（交接文档提交；工作区干净） | `git log` |
| 闸门 | **0 错 / 544 警告 = 基线 / 纯 231 / 集成 119 / 移植 6193 / 确定性字节一致** | `Handoff-20260922-MJ-Port-Remaining-Work.md` 暂停点表（2026-09-24，commit `86b1e79`） |
| 移植面 | **35 个文件**（以 `find ThirdParty/MechJebLib -name '*.cs'` 为准，不要沿用旧数） | 同 README |
| 上游参考 | `D:\tmp\MechJeb2` @ dev `c5a6d8f` | README |
| 一键闸门 | `powershell -ExecutionPolicy Bypass -File tools/test-all.ps1`（9 步，退出码 0 = 全绿） | `tools/` |

**开工第一件事 = 自己重跑一遍闸门并记下这四个数。** 警告数会随提交漂移；拿别人的旧数当基线是本库反复出事的形态。

### 1.2 ⚠ 测量前提：游戏里跑的那份必须是 Release

`1.6/Assemblies/*.dll` **只在 Release 构建时更新**（`tools/rebuild-dll.ps1`），
而 `Check.Finite/PositiveFinite/NonZeroFinite` 是 `[Conditional("DEBUG")]`——
**Debug 构建下它们在每一次 `Astro`/`Angles`/`Simple` 调用上都是活的**。

⇒ 在 Debug 构建上测"MJ 调用便宜不便宜"，量到的是**调试检查**的成本，不是 MJ 的。
**测前必须**：`tools/rebuild-dll.ps1`（Release）→ `tools/Deploy-LiteToGame.ps1` → 用面板上的 **DLL 构建时间**自证被测代码在跑。

### 1.3 ⚠ 测前先关详细日志

`[导弹制导]`/`[碰撞详细]`/`[碰撞枚举]` 开着时单会话 385KB，读数与快照都难比。

### 1.4 ⚠ 底座上有一笔**与本批无关**的旧账：游戏内回归未做

台账明写："⚠️ **未做游戏内回归**：第 1、4、15、16 条动了战斗/推进语义…"。
⇒ 本批的全部前后对比都建在这个底座上 ⇒ **第 0 步的"基线"要标明它含不含这笔旧账**。
若第 0 步测到的行为与预期不符，**先确认是不是这批旧账造成的**，不要把账算到本批头上、也不要顺手替它修
（那是另一条线，掺进来就变成"拿新补丁盖旧补丁"）。


---

## §2 成本地图（**先看这张表再决定做什么**）

### 2.1 负面结论：MJ 库本体不是成本（省下瞎猜的功夫）

对 `ThirdParty/MechJebLib/`（35 文件 / 8666 行）的逐文件核查结论：

| 结论 | 证据 |
|---|---|
| 活路径上**零分配** | 全库 `using System.Linq` = **0 处**；`new double[]` 只在池工厂与两个零调用者的 dump 助手；`new List<>` 只在 ODE 的 IVP/DenseOutput 实例内（活路径不可达） |
| **装箱 = 0** | 库内无 struct→`object` 转换；`Vec.Enumerator` 是 struct |
| 真正跑的只有一小撮 | 宿主实际调用面：`Astro` · `Shepperd` · `Angles` · `Statics` · `Maneuvers/Simple` · `Izzo`（**1 个调用点**）· `BrentRoot`/`BrentMin`（只有用户点"改要素"时）· `V3/M3/Q3` |
| ODE / `Vec` / `VecOps` / `ObjectPool` / `Dual` / `Farnocchia` / `Bisection` / `Newton` | **游戏路径上零执行**（只被 `Source/MechJebLibTest/` 用）。静态初始化器在首次触碰时才跑，而活路径从不触碰 `Vec` |
| `DenseOutput` / `DenseNode` / `Event` / `IInterpolant` | **谁都不执行**（上游事件 API 自带 TODO，仓库内零调用者） |

> ⇒ **`ODE/` 那 ~1600 行、`Vec/VecOps/ObjectPool` 是"有文档背书的零成本块"，不是优化目标。**
> **K1** + 移植面规则（§0.2）两条一起把这条路封死。**别去动它，也别去删它。**

> ⚠ **上表是"读代码"得出的静态核查结论，不是量出来的。** 它的作用是**缩小搜索面**，不是下最终判决。
> 若第 0 步的读数与它矛盾（比如关掉诊断块后 `[步耗时]` 几乎不动），**以读数为准**、回头重做归因——
> "结论对但依据错"在本库发生过不止一次，那比没有结论更危险。


### 2.2 成本在哪（按"每秒墙钟"排序）

| 档 | 位置 | 频率 | 单次成本 | 能否消除 |
|---|---|---|---|---|
| **T1-a** | 燃烧诊断块 `SpaceGameComp.cs:1302-1433`（**= 台账 P28**） | **每 10 物理秒 / 每个在燃烧的群**（1x ⇒ **6 Hz**；Fast ⇒ **~24 Hz**） | 1×`TryToOrbitView` + 1×`BurnArc.TryPredictPartial`（**≤400 步 RK4** + 2 `Shepperd`）+ 1×`Shepperd.Solve` + 4–5 次迭代解 + 若干 `string.Format` + **3×`Log.Message`**（文件 I/O） | ✅ **整块可关** |
| **T1-b** | 交会阶梯重规划 `SpaceGameComp.cs:3798-3843` | 门 = `ladderMinReplanSeconds`(30)；失败时空队列按门重试 ⇒ 1x **2 次/s**、Fast **数十次/s** | 实测 **0.5–21 ms**（同轨 15.6 ms；Δa=1100 km 5.7 ms 里 **5.55 ms 是 `TwoImpulseTransfer` 的模式搜索**）；游戏内 `[阶梯·耗时]` **4–16.9 ms** | ⚠ 只能降压，不能消除（是功能） |
| **T1-c** | 每帧 UI：`Window_PlanEditor` · `ManeuverPlanner` · `ManeuverQueueWindow` | **窗口打开时**每个 GUI 帧（`ManeuverPlanner` 的静态访问器仅在 `ActivePlanner != null` 时才算） | 1×`TryToOrbitView` + `ov.period`；`ComputePredictedPositionUnity` ≤4 次传播（每次重建 `OrbitView`）+ `PropagateLocalOrbit` 2 次；`BurnCalculator.Estimate` **每次 2 个 `List` 分配** | ✅ 全部可记忆化 |
| **T2-a** | 每物理步边界 `SpaceGameComp.cs:1455`（**= 台账 P26**） | **每个在燃烧的群、每个物理步**（30 Hz） | `TryToOrbitView` = 3 次组件查 + 3 次字典查 + `Math.Pow(massRatio,0.4)` + 一次要素提取；紧跟 1 次 `StateAtUT`（第二个 `Shepperd`） | ✅ 边界去重（**值不变**） |
| **T2-b** | `OrbitMath.GetPositionAtTimeDelta`/`GetVelocityAtTimeDelta`（**22 个调用点**） | 规划/交会路径 + 每帧（`ManeuverPlanner`） | 每次**白建一个 `OrbitView`**（21 个 double ≈168B，含 `KeplerianFromStateVectors`：2 `Atan2`+2 `Atan`+2 `Sqrt`+4 dot+2 cross，近圆还要 `NearCircularAngles`）——只为调一个**不读任何要素**的 `Shepperd` | ✅ 可消除（逐位可证） |
| **T2-c** | `CelestialBodyManager` 的 LINQ 列表工厂（`:120-142`、`:272-282`） | 每帧（`ViewFrame.BodySystemPosition` → `RootPlanetId` → `GetPlanets().Where().ToList()`，**每个渲染天体每帧 2 次**） | 每次一个新 `List` | ✅ 可缓存（失效点现成） |
| **T3** | `OrbitView` 单方法内把同一次传播算两遍（`:382` · `:302-308` · `:573-580` · `:505-514` · `:472-497`） | 各自调用点 | 每次多付 1 次 `Shepperd.Solve`（或 3 次 `SafeAcos` + 三角） | ✅ 提局部变量（逐位相同） |
| 挂账 | `P27` 点火相位扫描（**台账已有，本批不动**） | **每机动一次**，非周期 | 7 档 × `BurnArc.TryPredict`（每档 400 步 RK4）≈ 1–2 ms | ❌ 台账判"除非机动数量激增（蜂群），否则可不动"——**同意，不动** |

> ⚠ **规模触发条件（本库登记新条目的既有形态，照抄）**：`T1-b`（阶梯重规划）是**按群**跑的。
> N 个群在同一步里各自重规划 ⇒ 单步尖峰 ≈ N × 5–21 ms。**只有当"同一步里同时重规划的群数 > 1"成为常态时**，
> P29/P33 才算真的非做不可；单船场景下它只是"偶发的一次十几毫秒"。
> ⇒ P29 的判据里**要连带读出"同一步有几个 MakePlan"**，否则会拿单群读数去解释多群体验。

### 2.3 已经量过的账（**引用时带出处，别当绝对性能**）

- `[步耗时]` 基线：`平均=162~268 µs/步`、`最慢=19,238 µs（第109步 / t=1528）`（`奇思妙想台账-20260917.md:1384`）
- `[帧耗时]` 基线：`平均=0.07~0.10 ms/帧`（同 `:1472`；**注意 2026-09-23 已改成 µs 口径**）
- **关键负面结论**：1x 下物理步每 2 s 跑一次 ⇒ `0.2 ms / 2000 ms = 0.01%` 墙钟 ⇒
  **"物理步在数量级上不可能造成'一直卡'"**（同 `:1441-1445`）⇒ **本批的收益目标不是"救卡顿"，是"去掉白做功 + 削尖峰"**
- `MakePlan` 拆解（50 次均值，同轨）：最近点扫描 **0.45 ms** · 相位角 **0.001 ms** · 价目 **0.000 ms**（`:1340`）
- Δa=1100 km：**5.7 ms，其中霍曼求解 5.55 ms（97%）**（`:1341`）
- 一次已被实测否掉的捷径：**"闭式 τ 再在窗口上求解" 11.88 ms vs 直接 5.55 ms**（`:1345`）——**别重走**

> ⚠ **尖峰不跨轮复现**（均值可复现、峰值不可）：比较只能用**同场景同机器**，且要带 `最慢 / 第N步 / t=`。

---

## §3 待办条目

> 每条四栏：**位置 / 是什么 / 改法 / 判据**。凡标「修」的都必须能回答"为什么数学没变"。

### A 组 · 生产里挂着的观测仪器（**先做这组**）

#### 第 0 步（修 · 仪器）记基线
- **做什么**：按 §1.1 重跑闸门记四个数；按 §4.3 记 `[步耗时]`（平均/最慢+第N步/t）· `[帧耗时]` · `[帧耗时·GUI]` · `[阶梯·耗时]`；**并先拷一份当前 DLL** 留作隔离对比（本库吃过"没留旧 DLL ⇒ 整批前后差混在一起"的亏）
- **可选**：给诊断块挂一段墙钟（照 `PerfProbe.StepClockStart/End(timeSegment:)` 现成写法，两次 `Stopwatch` 读）。
  **仅当 ㉖ 的整步读数不足以归因时才做**——不要为不需要的归因造仪器
- **判据**：基线读数入档；该段**不进 PASS/FAIL**（观测项不进判据，与既有纪律一致）

#### P28（修 · 预期最大单笔）**落地：燃烧诊断块落进开关，默认关**

- **位置**：`Base/Game/SpaceGameComp.cs:1302-1433`；门 = `group.HasActiveBurn` + `if (physicsTick >= BurnDiagNextTick)`（`BurnDiagNextTick = physicsTick + 10.0`）
- **台账原文**（P28）："燃烧期诊断（10 s 一次）｜每条含一次适配层调用 + 多次 `GetGroupMass`；**调试期值得，长期应可关**｜与 P26 同批"
- **实测补充（本次核查）**：单次含 1×`TryToOrbitView` + 1×`BurnArc.TryPredictPartial`（**`BurnArc.cs:34 Steps = 400`**，即 ≤400 步 RK4 + 2 `Shepperd`）+ 5–7 次 `Shepperd` 迭代解 + 多个 `string.Format` + **3 次 `Log.Message`**。
  `calendarScale` 1x=1.0 / Fast=8.0 ⇒ **1x 下 6 Hz、Fast 下 ~24 Hz**（每个在燃烧的群）
- **为什么可以整块关（这一条是可证的，不是估的）**：`burnDiagR/burnDiagV/burnDiagTick/burnDiagRemaining`
  的**唯一读者就是这块自己**（`:1342-1356`）。全库 grep：写入点 `:1430-1432`（块内）+ `:2907`/`:2954-2955`（点火时的种子，块外、每机动一次）。
  ⇒ **这是一个自封闭的观测回路，没有任何生产代码读它的输出** ⇒ 关掉对行为的影响是**零**
- **改法**：加显式诊断开关（默认 **false**），照本库既有载体：`Base/Debug/DebugTabMenu_PFL.cs` 的 `AddCheckbox(...)`
  挂 `PFL 测试` 页签（**不要用 `AddAction`**——它需要反复开合，见 `[D-b]`）。**代码本体一字不删**：
  它是历次诊断（5347.3 vs 4652.9 那类）赖以存在的仪器，游戏内验收轮次照开
- **判据**：① 同场景开关各跑一轮，`[步耗时]` 平均/最慢的差值 = 诊断段读数；② 关闭时**零 `[燃烧·诊断]` 行**；
  ③ 验收轮打开后行为与现在逐行一致
- **风险**：低。唯一风险是"以后有人以为这块没了" ⇒ 在开关处写一行注释说明它为什么还在
- ⚠ **不要顺手改诊断的算式**。它现在算的东西（"用引力只推进把真正施加的冲量扣出来"）是历次事故的取证工具，
  改它 = 烧掉取证能力，换不到任何性能

---

### B 组 · 规划尖峰（算法级；**先量再改**）

#### P29（修 · 待测）`MakePlan` 的 5.4–8.3 ms 到底花在哪

- **位置**：`Base/Orbital/TwoImpulseTransfer.cs`（宿主文件，本来就可改）· 入口 `Base/Orbital/RendezvousLadder.cs:148` · 调用 `Base/Game/SpaceGameComp.cs:3843`
- **已知的账**：Δa=1100 km 的 5.7 ms 里 **5.55 ms 全是 `TwoImpulseTransfer` 的模式搜索**（`奇思妙想台账-20260917.md:1341`）
- **头号嫌疑（**必须先用计数证实**）**：`TwoImpulseTransfer.cs:~205` 在**目标函数内部** `catch (Exception) { return INFEASIBLE; }`，
  而 `Izzo.Householder` 用 `throw new Exception("Failed to converge")`（`Izzo.cs:291`）报不收敛，共线几何另有 `ArgumentException`（`:57`）。
  目标函数求值上界 ≈ **12 seeds × ≤60 sweeps × ≤6 evals ≈ 4320**
  ⇒ **每次"不可行"的代价 = 一次异常构造 + 栈回溯捕获**（Mono 下不便宜）
- ⭐ **`Izzo` 现在可以就地改了**（§0.2 的 T-A 档）：`Izzo.cs:278-280` 的 Householder 每轮把 `1 - p0*p0` 算 **3 次**，
  且 `Powi(ll,5)`、`(1-ll*ll)*ll*ll*ll` 是**循环不变量**（`ll` 是参数）⇒ 提出来**逐位相同**、**上游用例仍全绿**。
  上限 `numiter=35`，而目标函数求值上界 ≈ 12 seeds × 60 sweeps × 6 evals ⇒ **这个 3 倍除法被放大到数万次**
- **改法（三选一，由测量决定）**：
  1. **前置几何筛**：在宿主侧用便宜判据（共线 / 零角动量 / `tt <= 0`）**在调用前**剔掉必然抛的样本
  2. **削起点**：减少 seed/sweep 数 —— ⚠ **这改变搜索的解空间 ⇒ 属偏离**，需有"选中级与被选 Δv 逐位相同"的实测
  3. **不改**：若计数显示抛出次数极少（例如每计划 <10 次），那 5.5 ms 花在别处 ⇒ 回到分层计时重做归因
- **判据**：新增**离线探针**（照 `Source/MechJebLibTest/A4_CostProbe.cs` 的形状：**进度写文件**，被杀也留最后一行）
  打印 ①目标函数求值次数 ②异常捕获次数 ③分段 ms。**改完必须**在固定几何集合上断言**选中的级相同、Δv 逐位相同**（§4.1）
- **风险**：中。这是"有数学含义"的第一条，必须走逐位差分

#### P33（修）阶梯重试节流

- **位置**：`Base/Game/SpaceGameComp.cs:3798-3799`（门 `physicsTick - ladderLastPlanTick >= ladderMinReplanSeconds`）
- **是什么**：正常时"一次阶梯纪元一次 `MakePlan`"（队列空才走到这里）；但**计划失败时队列保持空 ⇒ 按门速率重试**
  ⇒ 1x 下 2 次/s、Fast 下数十次/s 地重复付 5–20 ms
- **改法**：失败路径加**指数退避**（或"失败原因不变就不重试"），**成功路径节奏一字不动**
- **判据**：固定场景下 `[阶梯·耗时]` 的**行数**（不是单次 ms）下降；同一固定场景的**交会完成距离 / 总 Δv 与基线一致**
- **风险**：中。**"重试更慢"可能让交会更晚** ⇒ 必须有交会结果前后对照（本库有"降频弄坏远场拦截"的先例，见 `RendezvousLadder.Params` 的 `MaxClosingSpeed` 注：试过 30，已还原）

---

### C 组 · 边界 / 每帧（修；纯去重）

#### P26（修）**落地：每物理步的边界去重**

- **位置**：`Base/Game/OrbitAdapter.cs:119-137`（`TryToOrbitView`），调用点 `Base/Game/SpaceGameComp.cs:1455`（**每个在燃烧的群、每个物理步，无门**）
- **台账原文**（P26）："**每个正在燃烧的群、每个物理步**一次 `OrbitAdapter.TryToOrbitView` + `StateAtUT`（= 建一个 `OrbitView` + 一次 `Shepperd` 求解）。原先每 ~40 s 一次 ⇒ 现在约 20× 频次。**从未实测**（估算 µs 级）"
- **每次调用都在重付的东西**：
  - `g.GetCentralBodyOffset(tick)` → `Current.Game?.GetComponent<CelestialBodyManager>()` + `GetBodyById` + bodyType 判断
  - `g.GetCentralBodyVelocity(tick)` → **同一条链再来一遍**（`SpaceEntityGroup.cs:1309-1333`）
  - `SoiRadiusApprox(def, mgr)` → `mgr.GetBodyById` + **`Math.Pow(massRatio, 0.4)`**（两个**静态 Def** 的纯函数，每次重算）
  - `AngularVelocity(def)` → 一次除法
- 🚫 **台账裁定（必须遵守）**：**不许把刷新节拍改回去**（那个节拍是"为正确性买的时间"）。
  本条的合法形态**只有"让每次调用更便宜"**。"只在方向变化超过阈值时重算"是台账指定的替代形态，
  **要做必须单独一条、单独验收，不许夹带在 P26 里**
- **改法**：**用本库已有的惯用法，不要自己发明**：
  1. **缓存组件引用**：`TimeScaleManager.GetPhysicsTickSafe`（`Base/Game/TimeScaleManager.cs:138-148`）= `cachedTsm` + `ReferenceEquals(cachedGame, game)` 校验
  2. **惰性缓存 + volatile**：`CelestialBodyDef.EnsureOrbitFrame`（`Base/Core/CelestialBodyDef.cs:68-85`）= `volatile bool orbitFrameCached` + **写在文档里的写序论证**（它要在 `Parallel.For` 下成立）
  3. `SoiRadiusApprox` 的结果**收进已有的 `BodyView`** —— `OrbitAdapter.ToBodyView`（`:49-72`）**就是为这件事写的记录类型，而它现在是死代码**：
     `TryToOrbitView` 把 `def.gravitationalParameter`/`def.radius`/`SoiRadiusApprox`/`AngularVelocity` 拆成散参数内联，绕过了它 ⇒ **两份权威，收一份**
- 🔴 **硬约束：这一层跑在 `Parallel.For` 里**（`SpaceGameComp.cs:2208`）⇒ 任何缓存必须**线程安全**或**每次调用一份**。
  `EnsureOrbitFrame` 的 volatile 写法是本库验证过的先例，照它写并**在注释里写清写序论证**
- **判据**：`[步耗时]` 在"多群同时燃烧"的固定场景下低于基线；`Astro.KeplerianFromStateVectors` 的输出改前改后**逐位一致**（要素没变，只是少查了几遍）
- **风险**：中（并发）。**不要**引入可变共享状态；优先"同一方法内少调一次"与"纯函数结果缓存到 Def 级"

#### P30（修）每帧 UI 记忆化

- **位置**（**与台账第 11 条不重叠**：第 11 条管的是 `SpaceGroupVisualManager` 自己的分配，本条是这三个窗口）：
  - `Base/Orbital/Window_PlanEditor.cs:129`（每帧 `TryToOrbitView`）+ `:144`（每帧读 `ov.period`）
  - `Base/Orbital/ManeuverPlanner.cs:42-46`（三个静态访问器**每次读都重算**）← 读点 `Base/Debug/SpaceGroupVisualManager.cs:298,302`，
    位于 **`WorldInterfaceOnGUI` 的 Harmony postfix** ⇒ 每个 GUI 帧。
    `ComputePredictedPositionUnity`（`:353-400`）= `GetBodyGM` + ≤4 次 `GetPosition/GetVelocityAtTimeDelta`（**每次重建 `OrbitView`**）+ `PropagateLocalOrbit`（`e≥1e-3` 时再 2 次）；
    `ComputeMoonPositionsUnity`（`:403-428`）= 每个卫星一次 `ViewFrame.BodySystemPosition`
  - `Base/Orbital/ManeuverQueueWindow.cs:320-321`：每行每帧 `BurnCalculator.Estimate`，而 `BurnCalculator.cs:63-80` **每次分配 2 个 `List`**
- **改法**：记忆化，**键必须覆盖全部输入**：`(groupId, pos, vel, tick)`。**本库已有同款写法**：
  `SpaceGroupVisualManager.cs:255-266` 就是这么缓存选中群的轨道点的（`pos`/`vel` 相等才复用）⇒ **照抄它，不要另发明**
- **为什么数学不变**：键里含 `pos`/`vel` ⇒ 状态一变就重算；"晚一帧"不是近似，是**不可能发生**
- **判据**：`[帧耗时·GUI]`（`SpaceGroupVisualManager.cs:406`，µs 口径）在"PlanEditor + ManeuverPlanner + 队列窗口同开"的固定场景下不高于基线；`[帧耗时]` 同步对照
- **风险**：低。⚠ `Window_PlanEditor` 是 `forcePause` 窗口 ⇒ 这条省的是**玩家操作时的帧**，不是"游戏跑得慢"，**如实写进提交信息**

#### P31（修）`OrbitMath` 传播不再白建 `OrbitView`

- **位置**：`Base/Orbital/OrbitMath.cs:304-319`（`GetPositionAtTimeDelta` / `GetVelocityAtTimeDelta`），**22 个调用点**
- **是什么**：两处都是 `OrbitView ov = OrbitView.FromStateVectors(...); return ...ov.RightHandedStateVectorsAtUT(dt)...;`
- ✅ **等价性已读码证实（不是猜想）**：
  - `OrbitView.RightHandedStateVectorsAtUT(ut)` 的定义就是 **`Shepperd.Solve(mu, ut - epoch, r, v)`**（`OrbitView.cs:259-260`）；
  - `FromStateVectors`（`:103-115`）**原样透传 `r` / `v` / `mu` 进最终构造**（`:113` 的 `new OrbitView(r, v, mu, epoch, …)`），
    中间只算要素与 `NearCircularAngles`；
  - 构造时传的 `epoch = 0.0` ⇒ `ut - epoch == dt`。
  ⇒ 整条链**精确等价于** `Shepperd.Solve(ResolveGM(mu), dt, ToV3(pos), ToV3(vel))`——**同一个函数、同一组实参**。
  **要素提取算了，但一个字节都没进结果。** 近圆还要多付一次 `NearCircularAngles`——而本 mod 的主流 regime **就是近圆**（`OrbitMath.cs:125` 的注释自己写着）
- ⚠ **改写必须保留 `ResolveGM`**：`ResolveGM(mu) => double.IsNaN(mu) ? GM : mu`（`OrbitMath.cs:18`）——
  它承载"传 NaN = 用本 mod 的默认 GM"这个语义，不是装饰。漏掉它 = 静默换一个 μ
- **改法**：去掉构造，**直调 `Shepperd`**。`OrbitMath.cs` 的 doc 已声明"唯一实现是移植来的 `Shepperd`" ⇒
  这是把那次"就地取代"做干净，**不是换算法**
- **判据**：**先写逐位差分测试，再改**（§4.1）。网格要覆盖 `e<1e-6`（`NearCircularAngles` 分支）、`e≈1` 抛物、`e>1` 双曲、大半径差、异面、**`mu = NaN`**
- **风险**：低（等价性已由代码证实）。但**判据顺序不许颠倒**——本库的纪律是"结论对但仪器坏会给出下一个错结论"

#### P32（修）`CelestialBodyManager` 的"每次调用一个新 `List`"

- **位置**：`GetAllBodies:120-124` · `GetBodiesByType:126-130` · `GetGravitySources:132-136` · `GetChildrenOf:138-142` · `GetPlanets:272-276` · `GetMoonsOf:278-282`
- **热消费点**：`Base/Game/ViewFrame.cs:107-116`（`ToViewUnityFromUnity`，渲染侧唯一换系口）
  → `:110` `ViewedBodyId` 又一次 `GetComponent` · `:111` `BodySystemPosition` → `:69` **第三次 `GetComponent`** + `:71` `RootPlanetId` → `GetPlanets()` 的 `.Where().ToList()`
  ⇒ **每个渲染天体每帧 2 次**（`SpaceGroupVisualManager.cs:220` 显式调一次、`:221` 的 `ToViewUnity` 里又一次）
- **附**：`GetChildrenOf` 在 `GetSystemMembers` 的 BFS 循环内（`:165`）⇒ 每次调用 O(nodes) 个列表分配
- ⚠ 这一条**不是 MJ 面**（是宿主渲染面），但被 MJ 覆盖层每帧调用 ⇒ 列入本批，**排在 MJ 面之后**
- **改法**：派生列表缓存在管理器上；**失效点现成**（`EnsureInitialized` 已经在清 `localSamples`/`worldSamples`，`:83-85`）
- **判据**：`[帧耗时]` / `[帧耗时·GUI]` 同场景对照；`GetPlanets()` 返回内容与改前逐项一致

---

### D 组 · 微观（逐位可证；**排在 C 组之后，不与 C 组同步做**）

#### P34（修）`OrbitView` 单方法内把同一次传播算两遍

| 方法 | 行 | 多付的 |
|---|---|---|
| `PhaseAngle(b, ut)` | `:382` | `b.RightHandedBCIPositionAtUT(ut)` 在**同一个表达式里出现两次** ⇒ 2 次 `Shepperd` |
| `East(ut)` | `:302-308` | 调 `North(ut)`（内部 `Up`→传播）后又调 `Up(ut)` ⇒ 2 次 |
| `DeltaVToManeuverNodeCoordinates` | `:573-580` | `Up(ut)` + `Prograde(ut)` ⇒ 2 次 |
| `MeanAnomalyAtUT` | `:505-514` | 每次重算 `Angles.MFromE(Angles.EFromNu(_nu,_ecc),_ecc)`（`(_nu,_ecc)` 的纯函数） |
| `TrueAnomalyFromVector` | `:472-497` | 每次重算 `Astro.EvecFromKeplerian(...)` + **3 次 `SafeAcos`** |

- **改法**：提局部变量 / 在构造时把纯函数的 `(_nu,_ecc)` 派生量缓存进字段
- **为什么数学不变**：同一个函数、同一组实参 ⇒ **逐位相同**（不是"近似相同"）
- **判据**：`OrbitViewTests` / `OrbitViewElementIdentityTests` 全绿 + 新增一条"两种写法逐位一致"的断言
- **收益**：单笔很小（µs 级），**价值在结构性**（同一份算式不再写两遍）——按本库 `[P4]` 的更正，**结构性收益本身就是合格理由，不必折算成纳秒**

---

### G 组 · 语句级与算法细节（**2026-09-26 新增；本批性价比最高的一批**）

> 来源：用户 2026-09-26 ——"语句上和算法细节上也许也有能优化的点"。
> 本组全部经**逐位可证性**审查：标 ✅ 的 = 同一函数同一组实参（或纯函数同输入）⇒ **逐位相同**；
> 会改末位的**一律踢到 §3-F**，不混进本组。

#### P35（修 ✅）诊断块内**同一次传播被算 4 遍**

- **位置**：`SpaceGameComp.cs:1353 / 1395 / 1397 / 1430`（外加 `:1366` 的 `StateAtUT` 是同一状态）
- **是什么**：`RightHandedBCIPositionAtUT` / `RightHandedOrbitalVelocityAtUT` / `RightHandedStateVectorsAtUT` 在 `OrbitView.cs:262-267`
  是**同一句** `Shepperd.Solve(mu, ut - epoch, r, v)`，只取 `.pos`/`.vel`；`mu/epoch/r/v` 全是 readonly、`Shepperd` 无静态可变状态
  ⇒ **4 次调用逐位相同，需要 1 次**。`:1366` 的 `AdapterToGameWorld` 只是纯 swizzle ⇒ 由 `:1353` 的结果换系**逐位相同**
- **频率**：每 10 物理秒 / 每个在燃烧的群（1x 6 Hz、Fast ~24 Hz）⇒ **每次白付 3 个 `Shepperd`**
- **与 P28 的关系**：P28 是"落开关"；**P35 是"开关打开时也要先修"**——否则验收轮次里那几个读数本身带着 3 倍冗余
- **判据**：离线断言"四个访问器在同一 `ut` 上逐位一致"；改后 `[步耗时]` 对照

#### P36（**缺陷** ✅）诊断行**参数错位**——"主推轴 vs 指令"从来没被打印过

- **位置**：`SpaceGameComp.cs:1426-1428`（**已逐字核实**）
  ```csharp
  Log.Message(string.Format("[燃烧·诊断] G{0} {1}｜{2}｜{3}｜主推轴 vs 指令={4:F1}°",
      group.GroupId, impulseTxt, dirTxt, absTxt,
      group.GroupId, impulseTxt, dirTxt, MainAxisBurnAngleDeg(group, group.burnDirection)));
  ```
- **性质**：**5 个占位符、8 个实参**。`{4:F1}` 印的是 `group.GroupId`，真正想要的
  `MainAxisBurnAngleDeg(...)` 被 `string.Format` **静默丢弃**（多余实参不报错）；前 4 个实参是旧版的一份**复制残留**
- **两件事**：① 该角度**算了没人读**（每 10 s 一次 `dot` + `Acos`）；② **修好之后才第一次看得见这个读数**
  （这正是本库登记过 11 次的"仪器撒谎"形态：**行文看起来完全合理**）
- **改法**：删掉多余的 4 个实参（1 行）。**先修它，再谈 P28 的开关**——否则开关打开后给的还是假读数
- **判据**：`[燃烧·诊断]` 行第 5 段是 0–180 的角度，不是 `1.0` 这种组号

#### P37（修 ✅）`RendezvousLadder` 的**诊断复算循环**——一次 `MakePlan` 白跑几百次 `Shepperd`

- **位置**：`RendezvousLadder.cs:274-283`
  ```csharp
  const double dtProbe = 5.0;
  int steps = (int)Math.Round(closingTime / dtProbe);
  for (int si = 0; si < steps; si++) { var (rn, vn) = Shepperd.Solve(self.mu, dtProbe, rr, vv); rr = rn; vv = vn; }
  arrivalMissIndep = (rr - rTgtAtArrival).magnitude;
  ```
- **量级**：文件自己举的例子是 218 km 接近 ⇒ `closingTime ≈ 2187 s` ⇒ **437 次 `Shepperd`**，只为一行日志文本
- **归因**：`arrivalMissIndep` 的**唯一读者是 `status` 字符串**（`:286-290`），**不参与任何分支** ⇒ 纯仪器
- **改法**：**不许换成 `Shepperd.Solve(mu, closingTime, …)` 一步到位**——那是**另一个值**（改末位）。
  合法形态只有两条：① 落进开关／降频；② 保留循环但只在验收轮打开
- **频率**：`MakePlan` 走 `Intercept` 级时每群每 30 s 一次 ⇒ **这是 T1-b 尖峰里此前未被归因的一块**
- **判据**：`[阶梯·耗时]` 的 `Intercept` 级样本前后对照

#### P38（修 ✅）霍曼 / Lambert 链：同一状态传播 **3–4 次**、同一 Lambert 算 **2 次**、同一周期算 **2 次**

| 位置 | 重复 |
|---|---|
| `PhaseWindow.cs:86,87` vs `OrbitalManeuverCalculator.cs:360,361` | 同一 `(o, ut)` 的 `Shepperd` 解**至少 4 次**（`PhaseWindow` 算一遍传下去，被调方又算一遍） |
| `TwoImpulseTransfer.cs:261-274` | `CompassSearch` 接受的 `best` 点上，`objective` **刚刚**算过 `LambertFunction`（1 `Izzo` + 2 `Shepperd`），`LambertFunction(best…)` 又算一遍 ⇒ 每次 `Maneuver` 白付 **1 次完整 Lambert** |
| `TwoImpulseTransfer.cs:213-214` | `Astro.SynodicPeriod(r1,v1,r2,v2)` 内部已含 `PeriodFromStateVectors(r2,v2)`，下一行**逐位重算** |
| `TwoImpulseTransfer.cs:328-332` | `fixedTime` 时 `synodicPeriod` **无条件先算、随后立刻 return** ⇒ 2 次 `Period` 白算（两个活调用点都传 `false` ⇒ 目前是不可达死码） |

- **改法**：把 `(r,v)` / `(dv1,dv2)` 沿调用链**带下去**（纯函数、同输入 ⇒ **逐位相同**）；
  `CompassSearch` 沿 `tt` 轴的两个试探与当前点**同 `dt`** ⇒ `Shepperd.Solve(1.0, dt, r1, v1)` 可单槽命中
- **频率**：`Maneuver` 每次调用（`NextManeuver` 最多 50 次）；`RendezvousLadder:309`（30 s 门 / 群，最贵那条路）
- **判据**：同几何集合上"选中级相同 + Δv 逐位相同"

#### P39（修 ✅）`OrbitalManeuverCalculator`：`Radius(ut)` 与 `RightHandedStateVectorsAtUT(ut)` 是同一件事

- **位置**：`:79+84`（改远点）、`:90+95`（改近点）；另有 `:247` 与 `:269` 处的**第三次**传播
- **证明**：`OrbitView.Radius(ut)`（`:269`）= `RightHandedBCIPositionAtUT(ut).magnitude`，与 `:84` 的 `.pos.magnitude` 是同一次 `Shepperd` ⇒ **逐位相等**
- **频率**：每次"改远/近点/共振轨道"；`RendezvousLadder.PlanPhasingOrbit:416/429` 每次重规划走一次（30 s 门）

#### P40（修 ✅）交点族与最近点：同一次传播算两遍

- `RendezvousLadder.cs:380-382`：`Separation(target, caUt)`（2 次 `Shepperd`）+ `self.RightHandedStateVectorsAtUT(caUt)` + `target.…`
  ⇒ **4 次 → 2 次**（`approachDistance` 由同一对解直接得到）；`:219` 那次也可共用
- `OrbitView.cs:449-450`（及 `:453-454`、`:431-462`）：`*NodePositionEquatorial` 里"存在性判据"与"交点时刻"**各推一份同样的真近点角**，
  其中 `OrbitNormal()` 被调 **3 次**（3 `Cross` + 3 `Sqrt`）、`EvecFromKeplerian` 6 次三角算两遍 ⇒ 提一个"先算 `(exists, ν)`"的私有重载
- **消费者**：`SVM:811-812`（选中群**每帧**两次）
- ⚠ `NextClosestApproachTime` 的 8×20 网格每轮有 1 个点与上一轮重合（~4%）——**收益小、改起来绕，可不做**；
  `distance == 0.0` 的早退只在真撞上时触发，实际不会发生

#### P41（修 ✅）`OrbitView` 是 **168 字节**的 struct，却全部按值传

- **算式**：`V3 r,v` 48B + `mu,epoch` 16B + `equatorialAxis` 24B + `bodyRadius,soi,angularVelocity` 24B + `_sma.._slr` 56B = **168 B**
- **改法**：所有签名加 `in`（**值不变 ⇒ 逐位相同**）。`in` 单独做**零风险**
- **最值钱的一处**：`OrbitView.Separation(OrbitView b, double ut)`（`:319`）在 `NextClosestApproachTime` 最内层被调 **160 次**
  ⇒ 单次调用 **27 KB 栈拷贝**
- **同批只加两个缓存字段**（不要更多）：`_hhat`（`Cross(r,v).normalized`，被 9 个成员消费、一次调用链里重复 3–4 次）、
  `_m0`（`MFromE(EFromNu(_nu,_ecc),_ecc)`，`(_nu,_ecc)` 的纯函数）⇒ **+32 B**。
  **必须与 `in` 同批做**，否则 192 B 的按值拷贝会把收益吃掉

#### P42（修）每帧分配清单（补 P30 的乘数）

| 位置 | 分配 | 频率 |
|---|---|---|
| `SVM:194` | `new HashSet<int>{EARTH_BODY_ID}` | **每帧** |
| `SVM:326` / `:333` | `ConvertAll` ×2（**2 个 `List` + 2 个闭包**） | 每帧 × 每条机动 |
| `SVM:641` | `new List<Vector3>(sampleCount)`（≤180 点） | 每帧（圆轨、选中群） |
| `ManeuverQueueWindow:320-321` | `BurnCalculator.Estimate` = **3 个 `List`**；同帧 `:197` 已算过一次同一个 `src` | 每帧 × 每行 |
| `ManeuverQueueWindow:336` | `string.Join("+", pm.useNetworks.Select(…))`（LINQ + 闭包 + StringBuilder） | 每帧 × 每行 |
| `ManeuverPlanner:405` | `new List<Vector3>()`（被 `SVM:302` 每帧读） | 每帧（规划器开） |

#### P43（修 ✅）同一角度多次三角 / 同一派生量重复

- `ManeuverPlanner.cs:340-341`：`Math.Cos(angle)`/`Math.Sin(angle)` 各算 **2 次** ⇒ 提局部变量 **4→2** ✅
  （⚠ **不要**换 `Math.SinCos`——不是逐位保证，见 §3-F）
- `OrbitMath.GetOrbitFrame:256-268`：`rmag`/`v2`/`Cross(pos,vel)` 在 `SemiMajorAxis`、`GetEccentricity`、`Astro.*` 体内被**算 4 次**
  ⇒ 提为局部量传下去 ✅。频率：`SVM:786` 每帧
- **T-A 档（改移植面、上游仍全绿）**：`Astro.cs:49-51 EvecFromKeplerian` 的 `Cos(argP)`×2 / `Sin(argP)`×3 / `Cos(lan)`×2 / `Sin(lan)`×2
  ⇒ **12 次三角 → 6 次** ✅；`Astro.cs:265 RhatFromLatLng` 的 `Cos(lat)` 算 2 次 ⇒ 4→3 ✅；`V3.cs:389 sph2cart` 的 `Sin(y)` 算 2 次 ✅

#### P44（修 ✅ · **算法级最大一笔**）`ChangeOrbitalElement` 的 θ 粗扫可用**当前最优值剪枝**

- **位置**：`ChangeOrbitalElement.cs:173-182`
  ```csharp
  for (int i = 0; i < THETA_STEPS; i++) {
      double rr = SolveRadiusAlong(new V3(Math.Cos(theta), Math.Sin(theta), 0.0), probe);
      if (!double.IsNaN(rr) && rr < bestR) { bestR = rr; bestIndex = i; }
  }
  ```
- **现状成本**：`SolveRadiusAlong`（`:109-146`）从 `r=0.01` 起 **×1.35 爬阶梯到 `DV_CAP=2.83`** ⇒ 最多 **19 次 `Residual`**
  （每次 `ElementOf` → `Astro.*FromStateVectors` ⇒ 2–3 `Sqrt` + 1 叉积），括号成立再加一次最多 100 轮 `BrentRoot`。
  粗扫 **180 个方向** ⇒ 这个乘数是千级的
- **改法**：给 `SolveRadiusAlong` 传 `cap = bestR`，阶梯里 `if (r >= cap) return NaN;`（括号内求根前也判一次）
- **为什么逐位不变**：`rr` 在粗扫里的**唯一**消费者是 `rr < bestR`。返回 `NaN` 与返回任何 `≥ bestR` 的值，
  对 `bestR`/`bestIndex` 的影响**完全相同**；而 `bestIndex` 定了 `thetaLo/thetaHi`（`:190-191`）与 `BrentMin` 的区间
  ⇒ 后续细化与返回值一字不动 ✅
- **附一条更便宜、但只在"当前已满足"时生效的**：`:177` 前加 `if (rr == 0.0) break;`（`0.0` 只在 `:115` 出现，必然是全局最小）
- ⚠ **不要降 `THETA_STEPS`**：`θ` 与 `θ+π` **不等价**（`SolveRadiusAlong` 只在 `r ≥ 0` 半轴上找括号 = 两条不同射线）⇒ 对折会漏解
- **频率**：`RendezvousLadder.PlanPhasingOrbit:416/429`（30 s 门 / 群）+ 用户点"改要素"

---

### E 组 · 融合与残留（**逐条裁定，不是纯提速**）

> E1/E2 是"两份权威"，E3 是"违规构造点"，E4/E5 是残留与死件——三类放在一张表里只为便于裁定，**性质不同，别混着批量处理**。


| # | 权威 A | 权威 B | 现状定性 | 建议 |
|---|---|---|---|---|
| **E1** | `Base/Orbital/Gooding.cs`（宿主；活：`OrbitalManeuverCalculator.cs:466,475` · `RendezvousCore.cs:185` · `SpaceGameComp.cs:3083,3411` · `RendezvousPlanner.cs:498`） | `ThirdParty/.../Lambert/Izzo.cs`（活的调用点**只有 1 个**：`TwoImpulseTransfer.cs:79`） | ⚠ **2026-09-26 用户裁定：合并「放到之后做」⇒ 从裁决表移入「挂账」**（见 `Final-Plan-20260926.md` 的挂账节）。**真障碍（本轮读到 `MechJebLibTest/LambertTests/GoodingShim.cs` 才发现）**：那 6 处 `Gooding.Solve` 是测试程序集里的**转发壳**，把上游 `IzzoTests` 接成「**两个独立求解器互证**」的 oracle —— **并存本身就是验证仪器，占 250 用例**（`RandomPositionsComparedToGooding:165`，250 种子 × 6 种几何）。⇒ **前置 = 先把它换成 `DP5` 传播残差 oracle**（断言 `(r0,vi)` 传播 `dt` 命中 `rf`，比互证更强：查的是定义方程本身） |
| **E2** | `Astro.HohmannTransferParameters`（`Astro.cs:846`；唯一调用者 `PhaseWindow.cs:84`，且只取 `tt`，`dv1/dv2` 被丢弃） | `OrbitalManeuverCalculator.cs:373-374` **同一表达式的另一种拼法**；另有 `RendezvousCore.cs:152`、`OrbitTransferPlanner.cs:287` ⇒ **共 4 份**"霍曼转移时长" | A/B 是同一算式两种拼法、**各有活调用者** ⇒ 典型两份权威 | 收敛会改末位 ⇒ 归 F 组，**默认不做** |
| **E3** | `OrbitTransferPlanner.ComputeHohmannTransfer`（`:225-307`） | `Astro.HohmannTransferParameters` | **不是重复**：前者算"霍曼 + 到达点平面改变"（更丰富）且**是活的**（`SpaceGroupVisualManager.cs:1329` 推窗口）⇒ **不许合并** | 但它在 `GetCurrentWorldState`（`:192-204`）读 `group.GetCircularPositionAtTick` —— **违反 R5「构造点只从 `CurrentOrbit` 取真值」**（`OrbitView` 的 doc 明令禁止这个"圆轨解析缓存第三态"），且自带一份 `GetCentralBodyOffsetAndVel`（`:210-220`）。**这两处是「修」**：收口到唯一构造点 + 删第二份 |
| **E4** | — | `Base/MechJebLib/` **空目录**（0 文件） | 纯残留 | 删（零风险、零性能） |
| **E5** | — | `Base/Orbital/BurnArcCompensation.cs`：**零调用者**（全库只有它自己的声明） | 死件 | 按 `Source/Deprecated/` 约定**归档**（不是删）。⚠ **铁律：先有替代再搬** ⇒ 先确认活差额律就是它的替代；**不确定就问用户，别自己判** |

**J2 / V1 的收尾纪律**：每收一条，`git grep` 点名删除物必须**零调用点**；一项没归零，这一批就没完成。

---

### F 组 · 登记但默认不做（**偏离**）

> 下面每条都**真的能省**，但**会改数值（哪怕只是末位）**。按 `偏离默认不做` 的既有裁定，本批**全部只登记**。

| # | 项 | 为什么是偏离 |
|---|---|---|
| **F1** | `OrbitView.period`（`:238`）改用已缓存的 `_sma`（写成 `TAU*Sqrt(_sma³/mu)`），与隔壁 `meanMotion`（`:241`）一致 | `_sma` 来自 `Astro.KeplerianFromStateVectors`（`1/(2/r − v²/μ)`），而 `Astro.PeriodFromStateVectors` 走 `SmaFromStateVectors`（`μ/(2μ/r − v·v)`）——**代数等价、末位不同**。省下"2 次 `Sqrt` + 1 次除法 + 一次要素重推" |
| **F2** | 四处"sma/ecc from 状态矢量"收敛到 `Astro`（权威）：`OrbitMath.IsOrbitSafe:131-138` · `OrbitMath.GetOrbitPoints:213-221` · `ManeuverPlanner.PropagateLocalOrbit:331-332`（外加一处手搓 Rodrigues 近圆捷径 `:334-344`，那是第 5 份"平均角速度"写法） | 收敛即改末位 |
| **F3** | `ChangeOrbitalElement` 里 `BrentRoot.Solve`/`BrentMin.Solve` 的 `object? o` 参数：每站一次**装箱**（`Probe` 是 struct），最坏 ~180 站 × 每站一串求值 | 改签名 = 改上游 API 形状（J1/J3 禁止影子类型与另起新名）。**只登记**——它只在用户点"改要素"时跑，不在热路径 |
| **F5** | `Math.Pow(x,2.0) → x*x`（`OrbitalManeuverCalculator.cs:182-184`）· `Math.Pow(x,3.0) → x*x*x`（`:374`） | `pow` 是否特判 `y=2.0` **不是 CLR/CRT 保证**，而目标运行时是 Unity/Mono 的 libm；`x*x*x` 替 `Pow(x,3.0)` 先验不成立（`pow` 走扩展精度）。**可证的只有 `Statics.Powi(x,3)`**（平方-乘序 = `(x*x)*x`，与 C# 同结合序）⇒ 其余必须离线逐位差分后才能改 |
| **F6** | `OrbitView.NextClosestApproachTime:347` 的 `distance < closestApproachDistance` 换平方比较 | 两距离是**相邻网格格点上的采样值**，极小值附近可相等或差 1 ulp ⇒ `closestApproachTime` 会挪一格 ⇒ **结果可观测地变**。**明确不要做** |
| **F7** | 三处"只在阈值附近生效"的比较换平方：`OrbitalManeuverCalculator.cs:317`（`n.magnitude <= 1e-9*r.magnitude`）· `:331`（`<= 1e-12`）· `OrbitView.cs:152`（`node.magnitude < DegenerateNodeMag`） | 阈值处有 ~1 ulp 判定带，而**这些分支存在的意义正是"恰好平行/恰在赤道面"** ⇒ 判定带就在被行使的输入上 |
| **F8** | `Maneuvers/Simple.cs:67/129` 的 `one.magnitude < two.magnitude` 换 `sqrMagnitude` | sqrt 单调单射，但**平方后舍入可把两个幅值压成相等** ⇒ 平局时选支反转 ⇒ 返回的 Δv 换一支 |
| **F9** | `Math.SinCos` 替 `Sin`+`Cos`（`ManeuverPlanner.cs:340-341` · `CwRendezvousCore.cs:66/190/232`） | CLR/CRT **不保证** `SinCos` 与分别调用逐位一致 |
| **F10** | `OrbitView.TrueAnomalyFromVector:487/494` 的 `SafeAcos(dot)` → `Atan2(|cross|, dot)`；`Shepperd` 里 `sqrt(beta³)` → `beta*sqrt(beta)` | 换算式 ⇒ 换数值（前者更稳健，但那是**另一个改动目的**，不是优化） |
| **F11** | 把 `SVM:786`（`OrbitMath` 路线）与 `:809`（`Astro.KeplerianFromStateVectors` 路线）的两套要素提取合并成一份 | 两条路线的 `a/e` 末位可差 ⇒ 会挪 Pe/Ap 标记像素、也会挪 AN/DN 的存在判据（`sqrMagnitude > 1e-24` 在阈值附近翻转）。⚠ **N1 修好后这一条更不该做**——合并会把"两套独立算"这个交叉验证一起消掉 |
| **F12** | `CwRendezvousCore` 用闭式 2×2 消元替通用 3×3 主元消元 | 主元选择与消元次序都要重放 ⇒ 舍入序变。（**但**把 `new double[3,3]` + `Clone` + `new double[3]`（**3 次堆分配/次调用**）换成栈上局部量是**逐位可证的**——只是该文件在生产里**零调用者**，只被 `Pure.Tests` 用） |
| **F4** | 移植面自身**在 T-A 档可以做、但不值得做**的微优化：`Vec` 的 `err` 每步租还 · `AbstractRungeKutta.Beta/_alpha` 每次访问重算 · `Statics.Powi` 缺 `AggressiveInlining` | **活路径上零执行**（§2.1）⇒ **收益 0**。这才是真正的理由，而不是"不许动" |

---

## §4 验收协议（"不影响数学本质"到底怎么证）

三条腿，缺一条不算完成。

### 4.1 腿一：离线**逐位**差分（每一条「修」都要）

本库已有两个现成范式，**照它们写，不要另发明**：

- `Source/MechJebLibTest/OrbitViewElementIdentityTests.cs` —— 用**代数恒等式**（`e = √(1+2εh²/μ²)`、`a = −μ/(2ε)`）独立复算，与适配层输出比对，**不含任何模型假设**
- `Source/MechJebLibTest/MechJebLibPortTests.cs` —— 移植面 ↔ 我们的 L3 互证台

**要求**：
1. 每条「修」**在改之前**先写一条"旧路径 vs 新路径逐位一致"的断言（`Assert.Equal` 而非容差比较）；
2. 输入网格**必须覆盖历史上坏过的 regime**：`e<1e-6`（`NearCircularAngles` 分支）· `e≈1` 抛物 · `e>1` 双曲 · 大半径差 · 异面；
3. **禁用容差比较糊过去**——本库的教训是"容差口径"本身就是一类仪器事故。

### 4.2 腿二：闸门（每次收工）

```
powershell -ExecutionPolicy Bypass -File tools/test-all.ps1
```
通过条件：**0 错 / 警告 ≤ §1.1 记的基线（不许新增）/ 纯 ≥231 / 集成 ≥119 / 移植 ≥6193 / 确定性构建字节相同**。
**用例数只增不减**（`绝不把测试场景改软`）——发现某条"等得久/难过"，只许改**机制**，不许改场景。

### 4.3 腿三：游戏内**同场景同机器**前后对比

- **旧 DLL 从 git 取**：`git show <旧提交>:1.6/Assemblies/PioneerFrameworkLite.dll`
- ⚠ **要单独隔离某一条，必须在改之前先拷一份 DLL**（见 §3 第 0 步）
- **一次只看一条**（一条 = 一个机制），读 `㉖ [步耗时]`（平均 / 最慢 + 第N步 / t=）+ `[帧耗时]` + `[帧耗时·GUI]` + `[阶梯·耗时]`
- **读数口径**：
  - `[步耗时]`/`[帧耗时]` 是 **µs**；`[阶梯·耗时]`/`[交会引导·耗时]` 是 **ms**——**两套单位并存是既有的口径坑，别混着比**
  - **峰值不跨轮复现** ⇒ 结论只能建立在"均值 + 最慢（带第N步/t）"上
  - 探针自身成本不许进判据（`ShadowChecks` 打开时它会**重跑旧算法**，污染计时）

### 4.4 腿四：把判据的使能条件先说清

- 想证 P28 ⇒ **必须先有第 0 步的基线读数**（否则只看到整步差，归不了因）
- 想证 P26 ⇒ 必须**多个群同时燃烧**（单群时它本来就不显著）
- 想证 P30 ⇒ 必须**开着窗口**测（关着窗口 `[帧耗时·GUI]` 里没有这段）
- **判据测的位置必须与成本实际所在的位置一致**——否则停止判据会撒谎（本库登记过的失败形态）

---

## §5 施工纪律与红线

沿用本库既有纪律（逐条照抄，不另立）：

1. **一步 = 一个机制**。四件事缺一不算完成：**写机制 / 写探针（"没法探"是合法结论但必须显式登记） / 跑测试（0 错 + 新增警告 0 + 用例只增不减） / 防回归（开工前记基线、收工逐项对照）**。
2. **红线 = 不夹带第二机制**。想顺手改的东西登记，不夹带。
3. **两轮反思**：每步收工后**先批判**（只管：过度声明 / 遗漏 / 自相矛盾 / 新引入的不完整），**再反思这个批判**（只管：结论是否过度 / 论证是否算错 / 有没有漏掉更重要的）。第二轮不许开新议题，两遍为止。
4. **验证仪器本身必须被验证**。6 例"失败"全在我写的仪器、生产代码只错 1 处的先例在前 ⇒ **红字先怀疑仪器**。
5. **一旦"以前能、现在不能"** ⇒ **先撤偏离、还原基干**，不许拿新补丁盖旧补丁。
6. **迭代次数不是收敛判据**。
7. **探针不进 PASS/FAIL**（`[步耗时]` 那条自己写着"本行不是判据"）。
8. **部署不是自动的**：`test-all.ps1` 只写仓库 `1.6/Assemblies`，游戏目录要 `tools/Deploy-LiteToGame.ps1`；测前自证 DLL 构建时间。

---

## §6 排期（**按波次，不按编号**；一波做完停一次看读数）

| 波 | 条目 | 为什么在此时 |
|---|---|---|
| **0** | 记基线（§1.1 闸门四数 + §4.3 读数）+ **先拷一份旧 DLL** | 没有基线，后面每条的收益都归不了因 |
| **A** | **P36** → **P28 落地 + P35** | **P36 必须先修**（1 行）：它是"仪器撒谎"——修之前打开诊断块，`[燃烧·诊断]` 的第 5 段是组号不是角度。P35 与 P28 同址、同批（开关打开时那几个读数本身带着 3 倍冗余） |
| **B** | **P44** → **P38** → **P37** → **P29** → **P33** | 全是"削 T1-b 尖峰"：P44 是算法级最大一笔且逐位可证、**不依赖任何测量**，所以放最前；P38/P37 是**新归因出来的**两块（此前只记了"最近点扫描 0.45 ms"）；P29 先量后改；P33 有交会结果风险 ⇒ 放最后 |
| **C** | **P30** → **P26 落地（含 N2）** → **P41** → **P31** → **P32 + P42** | 每帧与每步的边界去重。P41（`in`）零风险且是 P26 的前置（168 B 按值拷贝会让边界收益打折） |
| **D** | **P39 · P40 · P43 · P34 · E3 · E4** | 微观与卫生；**一次一条**，不与上面同批 |
| **S1** | **§11.3 Stage 1 命名**（按文件域分多批） | **零行为变化、纯机械**，而且是后面所有阶段的地基：名字不带系，再多注释也拦不住混系。**可以立刻开工**，与下面的波次并行 |
| **S2** | **§11.3 Stage 2 封边界**（两个口 + 删 `ToV3`/`ToD`） | 在 S1 之后；它把「少一次转换」变成「不可能漏一次转换」 |
| **A2** | **§10 做减法**（与 A 波并行，不冲突） | 它跟性能无关、**不依赖任何读数**，而且是"先删干净再改"的次序：删掉的每一份都是后面改动要绕开的东西。⚠ §10.2 要动 csproj ⇒ **DLL 哈希断言必须同批** |
| **B2** | **§10.3 编译器守规矩**（`mu` 非可选 / 删 `OrbitMath` 传播族 / 收口根行星解析） | **顺手逮活缺陷**：`SVM:258` 绕月编队画轨道线用的是**地球 GM**（本轮实测）。放在 C 波之前做，因为 C 波要动那几个文件 |
| **P1–P5** | **§13 坐标系统一到 +Y**（用户裁定；**第一优先**） | 它让 `GameWorldToAdapter` **变成恒等** ⇒ 41 处散落转换 + 那一对函数整体消失，A1/A3 两类混系歧义**在结构上不存在**。**且它是 §12 的前置**：翻完之后类型统一就不再需要保住「换系语义」（§13.6）。单点风险是 `KeplerianFromStateVectors` 的春分点块（B1），判据是那 501 条种子往返 |
| **U1–U4** | **§12 `V3`/`DVector3` 统一**（用户裁定） | 它是**其他一切的前置**：矢量类型统一之后，§10.3 的「`mu` 非可选」、§11.6 的 float/double 收口、§11.3 Stage 3 的类型设计**都会变简单**。而且它能做到上游 6193 条仍全绿（§12.1），**风险比它看起来小** |
| **F1** | **§11.6 第 1 件**：`implicit operator Vector3(DVector3)` → `explicit` | **唯一的先决动作，而且零行为变化**（只是让编译器开始报错）。做完它，L 桶那 58 处 + 44 处 cast + 2 处静默窄化会**自己变成一张待办清单**。**可以最先做** |
| **S3** | **§11.3 Stage 3 类型承载系**（+ §11.4 撤回 C-1） | **必须在 §10 的删除之后**（别给马上要删的代码标类型）。**大改动，用户已授权**。做完这一阶段，A1/A5/A6/A7 四类歧义才算真的没了 |
| **E** | **§9 转换最小化**（**C-1 已被 §11.4 撤回**，只留 §9.2 两个口 + §9.3 T-A 档）：C-1（隐式转换）→ §9.2 ①（`GameFrameStateAtUT`）→ §9.2 ②（`Gooding.Solve` 换 `V3`）→ §9.3（T-A 档改移植面） | **独立一批**：它不是性能（收益是"少一处转换 = 少一次静默出错的机会"），判据也不同（V1 归零 + 上游用例不减）。⚠ §9.3 动移植面，**必须与 §9 的文档改写同批**（见 §9.3 末的警告） |
| — | **E1/E2 · F 组：已判定，不是待定** | **E1（两个 Lambert）判定为「并存」**——本轮核实**两者都在活路径上**（`Gooding` ← 阶梯 Intercept 级 + approach 模式；`Izzo` ← 阶梯 Hohmann 级 + `OperationStationary`）⇒ 合并要同时重跑两条基线，**没有实测理由就不合并**。**E2（4 份霍曼转移时长）与 F 组全部判定为「不做」**——理由是「会改末位」（逐条已在 §3-F 给出），**这是决定，不是欠账**。**真正的欠账只剩 §10.1 的 `BurnArcCompensation`**（前馈 vs 闭环是角色差异，要你拍板） |

**每一步做完要停一次**，把该步的前后读数写成一行结论（例："诊断段 X µs/步 → 0"／"`Intercept` 级 `MakePlan` 从 Y ms 降到 Z ms"），
再决定要不要往下。**不要一口气推到 D 波才发现中间某条的数字其实没动。**

**⚠ 缩批条件已于 2026-09-26 撤回**（用户：不知道玩家会放多少 Group ⇒ 判据不能是当前读数）。
**新判据见 §15.1：随 N 的斜率 / 复杂度阶 / 并行覆盖 / 每群每步分配字节。**

---

## §7 明确不做清单

1. **不动 `ODE/`/`Vec`/`VecOps`/`ObjectPool`/`Dual`/`Farnocchia`**（K1 + 收益为 0）：改它们换不到性能，只会丢掉 6179 条上游验收。
2. **不把 ODE 接进任何生产路径**（K1）。
3. **不删 `ODE`/`Vec`/`VecOps`/`ObjectPool`/`Dual`/`Farnocchia`**——它们是验收层的数值参照，是有文档背书的零成本块。
4. **不新建传播链**（生产权威仍是 `NBodyIntegrator.ThirdOrderTaylorStep`）。
5. **不把 P26 的刷新节拍改回去**（台账明令），"按阈值重算"必须单独成条。
6. **不为 MJ 另起新名 / 不做影子类型 / 不"移植一份留一份"**（J1/J2/J3）。
7. **不放宽容差、不降迭代上限、不改默认精度来"提速"**——那是改数学，正是本批要避免的。
8. **不改测试场景**（不许为了让某条通过而放宽场景）。
9. **不为凑探针伪造可见行为**。
10. **不做"含图编队 / 对接降落"那条线**——那是 `Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md`，与本批无关，别混。

---

## §8 另一条线：表示层一致性（**不是性能批**）

> 起因：用户 2026-09-26 问"各种变量类型和左右手系转来转去也可能造成管理混乱，我们有这种情况吗"。
> 结论：**有，但混乱不在"手性"上**——手性那一半已被实测结清（§8.1）。真正的混乱是
> **一个类型扛多个系、同一个系有多个名字、同一对换算有多份实现**（§8.2），且**已经付过账**（§8.3）。
> **本条线与性能批严格分开**（`不夹带第二机制`）：唯一交集是 N2（见 §8.5）。

### 8.1 先结清：手性不是问题（省得以后再去查一遍）

- **`V3` 与 `DVector3` 同为右手系 XYZ 双精度、纯字段、无 swizzle**（逐字段比对，`P-1适配层决策-20260917.md:234`）。
  R1 原名登记为"手性/轴约定"，实测把它拆开了：**向量表示这一半不成立**；剩下的只是"参考系旋转方向"，
  而它被互证台钉住（`MechJebLibPortTests.R1_RotationSense_IsRightHanded_ForPortedCode`，含反向对照 + 上游 `DP5` 独立复核）。
- **`GameWorldToAdapter` 是正常旋转，det = +1，不翻手**：`x→x, y→z, z→-y`（`OrbitView.cs:202`）——
  它做的是"游戏 +Y 极轴 → 适配层 +z 极轴"。**真正的"换手"在上游的 `MechJebLibBindings/` 里（`vector.xzy.ToV3()`，det = −1），而我们故意没移植它**（`MechJeb参考大修计划-20260917.md:68`）。
- ⚠ **登记一条口头债**：R1 的**名字**（"手性"）与实测结论（"只是极轴不同"）已经不一致 ⇒ **谁按名字去查会查错方向**。
  建议在 R1 登记处就地加一行更正（属文档修，不属本批）。

### 8.2 真正的混乱：五个"名字说了谎"的结构

| 形态 | 实例 | 为什么危险 |
|---|---|---|
| **一个类型扛三个系** | `DVector3` 同时是：系统系（`CurrentOrbit.position`）· 天体局部系（`localPosition`）· **适配层系**（`Gooding.Solve` 的入参与返回、`OrbitAdapter.ToD`） | 编译器帮不上忙。`Gooding.Solve(double mu, DVector3 r1, DVector3 r2, …)`（`Gooding.cs:40`）**签名里没有系**，而类型名暗示"这是通用向量"⇒ 新调用点传游戏系值会静默拿到错的 Lambert 解 |
| **同一规则写多份** | "非行星 → `GetBodyLocalPosition`；行星 → 零"这条规则 + `GetComponent`→`GetBodyById`→`bodyType` 那串查询，在 `SpaceEntityGroup.GetCentralBodyOffset/Velocity`（`SEG:1304-1333`）与 `SpaceGameComp.GetBodyWorldOffset/GetBodyWorldVelOffset`（`SGC:4700-4717`）**各写一遍**（另有 `CelestialBodyManager.AccumulateToRoot` 疑似第三份，未核） | 改一处漏一处 ⇒ 静默不一致。⚠ 讽刺的是 `GetBodyWorldOffset` 的 doc **自己在讲纪律**（"换系只准有一处，不许复制一份"）——**它在论证纪律的同时又拷了一份** |
| **同一个系有 4–6 个名字** | 系统系 / 群组系 / 群组坐标系 / 行星参考系 / 根系 / 地心系 | 读者无法从名字确定一个量在哪个系，只能靠 doc block |
| **同一个词有多个意思** | `*World*`：`GetBodyWorldPosition`=**绝对**、`GetBodyWorldOffset`=**系统**；`*Unity*`：①系统系 Unity 单位 ②视图系 ③纯标量单位；`local*`：`localPosition`=天体相对、`SpacePart.localPosition`=船体局部 | 三个词各扛两三种意思 ⇒ "看名字猜系"必然猜错 |
| **同一接口名两种系** | `ISpatialEntity.Position`：`SpaceEntityGroup.Position`=系统系；`SpaceEntity.Position`=船体局部偏移 | 同名成员、两个实现、两个系 |
| **两套单位尺度并存** | 世界覆盖层 1 unit = 50 km（`SpaceConstants:9`）；船检查器 1 m = 0.1 unit（`PFView:25`） | 同一个"Unity 单位"在不同窗口里量纲不同，`RadiusToSphereScale` 因此不能跨窗口复用 |

### 8.3 已经付过的账（**这不是假想风险**）

| 时间 | 事故 | 代价 |
|---|---|---|
| 2026-09-10 | 星座锚点用 `GetBodyWorldPosition`（绝对系）当群组系 | 锚点被甩到 **12 万 km** 外。⚠ **更值钱的是它的教训**：初版自检"锚点落在天体表面"**与实现同错**（两边都调同一个函数）⇒ **帧错误被判 PASS** |
| 2026-09-14 | `CombatGrid.ComputeProjectileGravity` 拿系统系坐标减绝对坐标 | 太阳项算成 **800 m/s²**（应 1.39）。⚠ **为什么一直没炸**：只有漏靶弹头（寿命 120 s）会累积，正常弹头同一步内销毁 ⇒ **缺陷被"曝光窗口短"掩盖** |
| 第 9 次仪器事故 | `SpaceGameComp:1350`：把游戏系向量直接喂给 `Shepperd`（少换一次系） | 两个诊断读数全废 |
| 第 10 次仪器事故 | `SpaceGameComp:1374`：同一行里两个向量来自不同系 | 恒读 ~87°；混系的特征签名 |
| — | `SpaceGameComp:2921-2922`：两个 Δv 不同系就相加 | 同类，已修 |
| 2026-09-23 | 渲染三处（视图系跟随被查看天体 + 两处既存混系） | 其中一处是 **2,400 Unity 单位**的偏移 |

⇒ **共同签名**（`OrbitViewProbe.cs` 写得最准）："**换系写反/写错的症状是"每个数看起来都合理，但全是错的"…不会有任何东西报警**"。

### 8.4 ⚠ 本次核查新发现（**不在任何既有文档里**）

#### N1（已读码核实 · 疑似活缺陷）AN/DN 标记缺一次换系

- **位置**：`Base/Debug/SpaceGroupVisualManager.cs:811-812`
- **证据链（三条独立）**：
  1. `AscendingNodePositionEquatorial` 返回 `RightHandedBCIPositionAtUT(...)`（`OrbitView.cs:449`）⇒ 由 `ov.r`/`ov.v` 传播而来，**是适配层系（+z 极轴）**；
  2. `OrbitView.ToD(...)` 的 doc 明写"**原样搬运三个分量，不做换系**"（`OrbitView.cs:208-211`）；
  3. 随后喂给的 `ToView`（`SVM:551`）doc 明写"**系统系（Unity 单位）→ 视图系**"，而 `ViewFrame.ToViewUnityFromUnity` 收到的就是游戏系。
  ⇒ **缺一次 `AdapterToGameWorld`。** 同一方法内 Pe/Ap 用的是游戏系 `eDir`（`SVM:786-789`）⇒ **它们是对的，AN/DN 是例外**
- **预期症状**：标记绕 X 轴转 90° 后被画出来 ⇒ **落在轨道线之外**
- **为什么至今没被发现（2026-09-26 二次复查后的解释，比第一版更硬）**：**交换子有个不动轴**——
  `GameWorldToAdapter` 是 `x→x, y→z, z→-y`，**`x` 分量不变** ⇒ **交点线落在 ±X 方向时，画出来是对的**。
  于是两条都不满足才看得见错：① 轨道面与赤道面不共面（`EquatorialNodeIsDefined()` 要求 `|ẑ×ĥ|² > 1e-24`，即 `sin i > 1e-12`；
  **恰好共面的测试轨完全不画标记**）② 升交点经度**不在 0/180° 附近**。
  ⇒ 常用验收场景正好两条都占（本库既有的测试站是**赤道逆行轨**；零速度入轨会退化成逆行）⇒ **判据从未被行使**。
  这正是本库"判据不覆盖 ⇒ 假绿"的同一形态
- **爆炸半径**：就这一对调试标记（全库只有这一处把 `*Equatorial*` **位置**喂给渲染系；另一处 `OrbitalManeuverCalculator.cs:320` 在同一系内消费，看起来是对的）
- **验证方法（**不许先改**）**：离线差一分——用游戏系状态算并交点，① 走现有链路、② 独立用游戏系 `ĥ × Ŷ` 复算，两者应逐位重合；现在应差一次 `GameWorldToAdapter` 旋转
- **性质**：**表现层正确性**，不是性能 ⇒ 归本条线，**不归性能批**

#### N2（已读码核实）"系统系 − 天体偏移"的第二份实现

- **位置**：`SpaceEntityGroup.GetCentralBodyOffset`（`SEG:1304-1318`）· `SpaceGameComp.GetBodyWorldOffset`/`GetBodyWorldVelOffset`（`SGC:4700-…`）
- **核实结论（2026-09-26 二次复查，**更正了第一版的措辞**）**：两者**不是逐字重复**——
  `SEG` 那份取的是**群自己的** `CelestialBodyId`，而 `SGC:4859` 传的是任意 `targetBodyId`、`LandingAcceptanceRunner:525` 传的是形参 `bodyId`。
  ⇒ 准确定性是**同一个规则的第二份拷贝 + 一次参数化泛化**。被复制的**规则**与那串 `GetComponent`→`GetBodyById`→`bodyType` 查询是同一份
- **改法（属融合，方向要选对）**：保留**按 bodyId 参数化**的那个当权威，让 `GetCentralBodyOffset()` 变成 `=> GetBodyWorldOffset(CelestialBodyId, tick)`。
  **判据 = V1**：`git grep` 点名删除物**零调用点**（即 `SEG` 里那条规则体归零）
- **风险**：低（纯去重）。⚠ 先确认 `SGC` 那份能被 `SEG` 调到（`internal` 且同一程序集 ⇒ 可以），否则收口形态要换

#### N3（登记 · **未核实**）其余四处可疑点

本轮静态核查所见、**未验证**，登记备查（**不要当成已确认缺陷**）：

1. `ManeuverPlanner` 旧路径对**绕月编队**用系统系位置/速度配**月球 GM**，且未扣月球公转速度（~1.02 km/s）；同文件 `:139` 冻结预览偏移用**真实 tick**，其余处用物理 tick ⇒ 1/60×/Fast 下会漂
2. `Window_SpaceBattleView3D.SyncSunBillboard:797` 用绝对系，**只因恒星无轨道才恰好正确** ⇒ 恒星一旦有轨道即成陷阱
3. `GetSurfaceState` 文件头声称其 ECI 与 `CurrentOrbit` 同系——**只对根行星成立**，与 `CelestialBodyManager:448` 的权威口径矛盾 ⇒ 将来"月球表面发射"会静默继承一次帧错
4. `PlannedManeuver.previewCurrentOrbit/previewPostOrbit/previewNodePosition` 类型是 `Vector3`/`List<Vector3>` 但**装的是米**（`SEG:447-449`，用时才乘 `toUnity`）⇒ **类型在骗读者**

### 8.5 与性能批的交集（只有一处）

- **N2 与 P26 同源**（都动 `GetCentralBodyOffset` 那一族）⇒ **并进 P26 一起做**，不单独排
- 其余（N1/N3）**不进性能批**：按 `不夹带第二机制` 的红线，必须单独成批、单独验收
- **§8 全线的排期不由本文件决定**——先裁定归属（谁验、什么时候验），再谈施工

---

## §9 转换最小化（用户 2026-09-26 裁定后的新目标）

> 用户原话："**必要时可以修改我们移植过来的 MJ 部分，使得移植的 MJ 和我们的 PFL 之间尽可能少转换。**"
> 本节把"转换"逐类拆开，给**能不能消、要付什么代价**。核心判断：
> **最贵的那个（极轴 +Y↔+z）不值得消；便宜的三个（类型、无系的 API、按值拷贝）应该消。**

### 9.1 转换清单：六类

| # | 转换 | 量级 | 语义含量 | 能否消 | 怎么做 |
|---|---|---|---|---|---|
| **C-1** | `DVector3` ↔ `V3` | **62 个调用点**（`ToV3` 43 / `ToD` 19）+ **5 份私有副本**（探针/台架/测试各写一遍） | **零**——两者同为右手系 XYZ 双精度纯字段，`OrbitView.cs:212/215` 明写"**不做换系**" | ✅ **能，且零风险** | 在**我们的** `DVector3.cs` 里加一对 `implicit operator`（无损、语义为空）⇒ 62 处显式转换全部消失。⚠ **先查有无"同时重载 `DVector3` 与 `V3` 的方法"**——那会二义；用编译器的 CS0121 当判据 |
| **C-2** | 游戏系 ↔ 适配层系（极轴 +Y↔+z） | **37 个调用点**（13 + 24） | **有**——两个系的**极轴方向不同**（**不是**手性差异，§8.1） | ⚠ **不建议消** | 见 §9.2 |
| **C-3** | `DVector3` ↔ `UnityEngine.Vector3` | 46 个文件引用 `Vector3` | **有**（double→float，有损） | ❌ 不能消（渲染必须 float） | 但 `implicit operator Vector3(DVector3)`（`DVector3.cs:84`）是**静默窄化** ⇒ 建议改 `explicit`，让编译器替你找漏。**先数一下会红多少处**再决定 |
| **C-4** | ECI ↔ 固连（`SurfaceFrame`） | **1 份实现**（已收敛） | **有**（真实自转） | ❌ 不可消 | 已收敛，不动 |
| **C-5** | "顺行 = 180°"的用户向倾角换算 | 1 处（`OperationInclination.cs:76-77`） | **有**（本 mod 的世界就是这么构造的） | ❌ 不可消 | 已双向钉桩（游戏内 + 纯测试 `ProgradeEquatorialOrbit_HasInclination180_Not0`）；不动 |
| **C-6** | 两套 Unity 单位尺度（世界覆盖层 50 km/unit vs 船检查器 0.1 unit/m） | 两个窗口 | **有**（观测尺度不同） | ⚠ 可统一但会改两个窗口的观感 | **不做**——属玩法/观感，不是优化 |

**外加两个"不是转换但同族"的债**：`Gooding.Solve` 的签名是 `DVector3` 但没写系（§9.2 末）；`OrbitView` 是 168 B struct 却全按值传（**P41**）。

### 9.2 ~~极轴翻转：量完了，不做~~ **★ 2026-09-26 用户裁定：要统一。方案见 §13。本节的"不做"已作废。**

> 用户原话：**「我希望的是我们的所有坐标系规则都统一，不要有的是 y 朝上有的是 z 朝上。」**
> ⇒ 本节原写"不做"，**那个结论建立在两个错误上**：
> **错误一：我把"上游用例全红"当成了既定事实，没去数。** 实测（§13.3）：极轴相关的断言约 **300 条 / 11 个文件**，
>   其中只有 **~57 条**需要改**输入字面量**，而**需要重新推导期望值的：0 条**（期望值都是手算的物理事实，换系后照样成立）；
>   真正的大宗（`TimeToPlane` ≈4400 条纯标量断言 · 501 条要素往返 · 1503+1002 条传播种子）**与极轴无关，一个字不用改**。
>   ⇒ **"全红"是错的**。这是我在这个题目上第二次把代价估高。
> **错误二：我漏了"统一到 +z"要在 RimWorld 边界永远转下去**，而"统一到 +Y"是**边界零转换**——
>   因为 RimWorld（tile 中心、太阳位置、球体渲染）本身就是 +Y，我们改不了它。**+Y 才是转换最少的那个方向。**
> 下面保留原论证，**只作为"翻转要付什么"的清单**（其中大部分已被 §13 化解）。


> 先认一个事实：**极轴的所有权不在我们手里，在 RimWorld 手里。**
> `GetSurfaceState.TileToFixedPosition:128-132` 直接把 `layer.GetTileCenter(tileId)` **原样**转成 `DVector3`——那是 RimWorld 自己的 UV 球；
> `CalendarAndSunPatch.cs:180-197` 是把 `GenDate.CurSunPositionInWorldSpace` **照抄重实现**（`AngleAxis(deg, Vector3.up)`）；
> 行星球体本身是 RimWorld 的 `PlanetLayer`/`WorldRenderer` 用 RimWorld 的系画的。
> ⇒ **+Y 极轴不是我们的历史遗留，是 RimWorld 的契约。** 我们只是选择"内部跟着它走"，才换来 `SurfaceFrame` 那段**能被 RimWorld 源码逐环节锚定**的约定（2026-09-05）。

**翻转的真实账（已核）**：不是"消掉 41 处转换"，而是**把 R 从 1 个已知交汇点搬到 RimWorld 边界**：

| | 现在 | 翻转后 |
|---|---|---|
| R 所在 | `OrbitView.FromGameStateVectors` **一处**（内部 3 次）+ 41 处散落表达式 | 搬到**入料 / 出料**：tile 入料（`GetSurfaceState` I1/I3、`ConstellationGameComp:546`、`SpaceGameComp:4861`）+ 渲染出料（`ViewFrame:115`、`SVM`、`FormatLongLat`） |
| 转换数 | 41 表达式 / 39 行（实测：`GameWorldToAdapter` **16** · `AdapterToGameWorld` **25**） | ≈10，**但全在"错一次就静默毁掉一切"的位置** |
| 验证锚 | `SurfaceFrame` 的冻结约定**以 RimWorld 源码逐环节锚定** | **这个锚点被拆掉**，而**没有任何测试能区分"tile 被转了"与"行星自转方向不同"** |
| 事故面 | 6 次混系事故都发生在散落转换上 | 从"散落"搬到"入料"——**性质不变、位置更致命** |

⇒ **结论：不做。** 这不是"怕"，是**量完之后判断它不划算**：它把风险从一个已收敛的交汇点**搬到** RimWorld 边界，还拆掉唯一一个能对照官方源码的锚点。
**正当目标仍然是"让那一次转换不可能漏"，不是让它消失。**

> ⚠ 两条**翻转后会静默坏掉**的东西，留给"谁要翻谁先看"：
> ① `OperationInclination.cs:76-77` 的 `π − i` 换算与 `SurfaceFrame` 的自转方向是**耦合**的
> （已核：**全局**旋转下它逐字不变；但**只翻适配层不翻 `SurfaceFrame`** 就会错开 90° 且无任何报警）；
> ② `OrbitView.cs:150` 的交点字面量 `new V3(0,0,1)` **是硬编码的适配层极轴**，而隔壁 `AscendingNodeEquatorial*` 是参数化的 ⇒ 极轴一改，LAN 会相对错的轴算。

### 9.2b 消掉 C-2 的两条路各自要付什么（明细）



| 路 | 做法 | 代价 |
|---|---|---|
| **把 MJ 的极轴改成 +Y** | 改 `Astro`/`Angles` 里所有 `hhat[2]`、`r.z`、"以 +z 为北"的地方 | **T-C**：上游 6179 条用例**全红** ⇒ **丢掉我们最强的验证资产**。而 §8.3 恰恰证明：帧错误"**看起来完全合理、不会有任何东西报警**"——**正是最需要验证资产的那一类错** |
| **把 PFL 内部的极轴改成 +z** | 动 `SurfaceFrame` 的冻结约定、`CelestialBodyManager` 的天体位置、`ViewFrame`、tile↔ECI、发射、`NBodyIntegrator`、碰撞… | 自研面大重构，且**动的是能用的基干**（`别让能用的基干丢在对小处的打磨里`）；换来的是"少转 37 次" |

#### 让那一次转换「不可能漏」的两条具体动作

- **① `OrbitView` 上补一个游戏系访问器**（我们自己的代码，零风险）：`ov.GameFrameStateAtUT(ut) → (DVector3 r, DVector3 v)`
  （内部一次 `AdapterToGameWorld`）。生产侧那 ~10 处 `AdapterToGameWorld` 全改调它
  ⇒ **换系实现收敛到 `OrbitView` 一处**，且调用点的名字**自己说明了系**（`GameFrame...`）。
  **判据 = V1**：改完 `git grep AdapterToGameWorld` 在 `Base/` 下**零调用点**
- **② `Gooding.Solve` 的签名改成 `V3`**（它是我们的文件）：`V3` 在本库的语义**就是**"适配层系"⇒ **签名自带系**，
  调用点那 4 次 `ToV3/ToD` 也一起消失。**判据**：`GoodingTests` 全绿 + `git grep` 归零

### 9.3 移植面可以改的第一批（**T-A 档，上游用例仍全绿**）

| 项 | 位置 | 收益 |
|---|---|---|
| `Izzo` Householder 的循环不变量 | `Izzo.cs:278-280`：`1 - p0*p0` 每轮算 **3 次**；`Powi(ll,5)`、`(1-ll*ll)*ll*ll*ll` 是参数级不变量 | 被放大到数万次求值（救 P29） |
| `EvecFromKeplerian` 的重复三角 | `Astro.cs:49-51`：**12 次 → 6 次** | 每次 `TrueAnomalyFromVector`（每帧） |
| `RhatFromLatLng` | `Astro.cs:265`：`Cos(lat)` 算 2 次 → 1 次 | 表面系路径 |
| `sph2cart` | `V3.cs:389`：`Sin(y)` 算 2 次 → 1 次 | 冷路径 |
| `Statics.Powi` 加 `AggressiveInlining` | `Statics.cs:224`，在 Householder 最内层 | 每次 Householder 迭代 |

**T-A 档唯一的判据**：改完**重跑移植用例（6193 条）**，必须**全绿且条数不减**。

> ⚠ **同时要改文档**：`ThirdParty/MechJebLib/README.md` 的『逐字不变式（本目录的护栏）』一节**现在是错的**（它写着 diff 必须为空）。
> 必须就地改写成"**可改性 + T-A/T-B/T-C 三档规则 + 已改清单**"，
> 否则**下一个会话会照着旧 README 又把它锁上**——这是本次裁定最容易丢的地方。

---

## §10 做减法（**2026-09-26 用户裁定的直接落实**）

> 用户原话："**我们要有魄力。不要为了还在测试中的东西堆积屎山。**"
> 自我批判：本计划上一版的 §3-E/§3-F 里有 **17 条"登记但不动 / 逐条裁定"**——**那 17 条本身就是屎山**，
> 它们是"把决定往后推"的账本，不是知识。**本节把其中能立刻判的全部判掉**，并加进一批本批之前没人提过的删除项。
> 判据统一为：**① 零调用者 ⇒ 删 ② 只有测试用 ⇒ 从交付物里摘掉（仓库保留）③ 两份权威 ⇒ 选一份、删另一份、重跑基线**。

### 10.1 立刻删（零调用者，已核实）

| 目标 | 证据 | 风险 |
|---|---|---|
| `Base/MechJebLib/`（空目录树，0 文件） | 全库零引用 | 零（空目录 git 都追不了） |
| `OrbitView.CircularOrbitSpeed()` / `CircularOrbitPeriod()`（`:311,314`） | 全库零调用者（mod + 两个测试工程都 grep 过） | 零。⚠ 它还是**第二份周期权威**（用瞬时半径），删掉正合 F1 的意 |
| `OrbitMath.GetPeriapsisPosition` / `GetApoapsisPosition` | 本轮新查到：零调用者 | 零 |
| `SpaceMapComp.linkedPartId`（`:204`，`:684` 序列化，`:405/:481` 写） | 唯一读者是一行调试日志（`DebugShipSpawner:462`） | 低。**它是只写字段**——按"开发中不考虑旧档兼容"，连 `Scribe` 一起删 |
| `WeaponInstance.mountPartIndex` | 本轮核实：**已经不存在了**，无需处理 | — |
| `Base/Orbital/BurnArcCompensation.cs` | 零调用者（只有它自己 + 一个测试文件 + csproj 链接） | ⚠ **别急着删**：它声明自己是"**开环**（前馈）"那一半，而活差额律是"闭环"。**活差额律不是它的替代**（角色不同）⇒ 属**能力决策**，要你拍板：归档还是留 |

### 10.2 从**交付物**里摘掉（仓库保留，测试照跑）—— "不要为了测试把东西塞进 mod"

**16 个文件被编进了 `PioneerFrameworkLite.dll`，但游戏里一次都不执行**（本轮独立复核：mod 全目录 grep 这些类型名，命中全是 ThirdParty 内部或同名无关标识符）：
`ODE/`（9 个：`AbstractIVP` `AbstractRungeKutta` `BS3` `DP5` `DP8` `DenseNode` `DenseOutput` `Event` `Tsit5`）·
`Interpolants/IInterpolant` · `TwoBody/Farnocchia` · `Rootfinding/Bisection` · `Rootfinding/Newton` · `Primitives/Vec` · `Primitives/VecOps` · `Utils/ObjectPool`。

**为什么可以安全摘**：两个测试工程**各自用 `<Compile Include="..\PioneerFramework\ThirdParty\MechJebLib\**\*.cs" />` 独立重编整份 MJ**（`MechJebLibTest.csproj:45`、`PioneerFramework.Pure.Tests.csproj:34`）⇒ **仓库里留着、验收照跑**。

**怎么做**：`PioneerFramework.csproj` 是 SDK 风格、没有显式 `<Compile>`（靠默认 glob）⇒ 加
`<Compile Remove="ThirdParty/MechJebLib/ODE/**/*.cs" />` 一类条目即可（`Compile Remove` 与默认 glob 叠加）。
⚠ **必须同批做的三件**：① 重新生成提交的 Release DLL（`tools/rebuild-dll.ps1`）② CI 的 DLL 哈希断言（`check-committed-dll.ps1`）同步
③ `ThirdParty/MechJebLib/README.md` 里**"本目录只有上游代码 / diff 必须为空"那一节本来就要改写**（§0.2 已经定了），顺势记上"哪些文件只进测试工程"。

> ⚠ **`Dual`/`DualV3`/`Check`/`SingleImpulseHyperbolicBurn`/`M3`/`Q3`/`Scale` 不能摘**——它们运行时零执行，但被**活的** `Astro`/`Shepperd`/`Izzo` 在编译期依赖（`Astro.cs:837` 调 `SingleImpulseHyperbolicBurn`）。
> 这是"死但编译期必需"，与"死且可摘"必须分清。

### 10.3 让**编译器**替你守规矩（消灭"静默算错"这一类，而不是靠记性）

比"加注释提醒"强一个数量级，且正是"魄力"该用的地方——**把可选性去掉，让漏掉的调用点直接编译不过**：

| 做什么 | 修掉哪一类 | 判据 |
|---|---|---|
| **`OrbitMath` 的 `mu` 参数改成非可选**（现在 `mu = double.NaN` ⇒ `ResolveGM` 静默取 `SpaceConstants.PrimaryGravitationalParameter`） | 本轮实测的**活缺陷**：`SpaceGroupVisualManager.cs:258` 调 `OrbitMath.GetOrbitPoints(pos, vel, 60)` **不传 `mu`** ⇒ **绕月编队画轨道线时用的是地球 GM**。而 `:786` 隔壁传了 | 改完编译器把每个漏传的点**逐个列出来**；再逐个补对（`GetBodyGM`） |
| `OrbitMath.GetPositionAtTimeDelta/GetVelocityAtTimeDelta` **直接从 `OrbitMath` 删掉**，调用点改调 `OrbitView` | 22 个调用点上的"白建 `OrbitView`"（P31）+ 一个只剩转发意义的壳 | `git grep` 归零；`OrbitView.cs:260` 那句"我们原来的 `OrbitMath.Get...` 有问题"的注释一并删（**它现在已经不成立**：`OrbitAdapter.cs:140` 同样过时） |
| `ViewFrame.RootPlanetId` 删掉，收口到 `CelestialBodyManager.GetRootPlanetId` | 5 份"根行星是谁"。⚠ `ViewFrame` 那份用 `GetPlanets()[0]` + **硬编码兜底 `1`**，而 `GetPlanets()` 曾因 `ParentBodyId == -1` 过滤**长期返回空** ⇒ **兜底把 bug 掩盖了几个月**（2026-09-24 才修） | `git grep RootPlanetId` 只剩一处 |
| `PFView` 里 3 处"月球→父行星"的**手搓遍历**（`:513-514,:641-642,:710-714`）改调管理器 | 同一个"根/中心是谁"的又三份 | `git grep GetRootPlanetId` 覆盖它们 |

### 10.4 ⚠ **本轮纠正了记忆里一条错的**（这条直接挡住一个会闯的祸）

记忆与旧交接都说"**MV 之前那套自制交会律已作废、不要再接回**"。**核实结论：作废的是"远场连续律 + 5%Cw 终端 + `CwRendezvousCore`"，它们确实在 mod 里零调用者（只被 `Pure.Tests` 用）；
但那一族底下的旧 Lambert 路径是活的——"近距离接近"（approach）是一个正常的玩家按钮**：

- `UpdateRendezvousGuidance:3200` 在 `rendezvousIsApproach == true` 时**就**走旧路径（新律分支 `:3247` 要求 `!rendezvousIsApproach`）；
- approach 模式由**活面板**注册：`SpaceGroupVisualManager.cs:1361` → `RegisterApproachGuidance`（`SpaceEntityGroup.cs:1279`）；
- 于是 `Gooding`（`OrbitalManeuverCalculator:466` ← 阶梯 Intercept 级 ← `SpaceGameComp:3843`，**默认路径**）·
  `RendezvousCore.PlanRecovery`（`:185` ← `SpaceGameComp:3013`）· `ApplyGuidanceCorrection` · `TryScheduleCorrectionAtApsis` · `DegradeToApproach` **全部在运行时可达**。

⇒ **不许因为"那个东西不能用了"去删 `Gooding` / `RendezvousCore.PlanRecovery` / approach 路径。** 要删只能删**零调用者的那部分**：
`RendezvousGuidanceLaw.Compose`（唯一调用者在 `Pure.Tests`）· `CwRendezvousCore`（同理）· `RendezvousGuidanceCore` 里那 13 个已退休成员 · `RendezvousPlanner` 窗口链（只由 dev 菜单开）。
**删这些之前先确认它们是"整段没人调"，不是"有人在调但没跑到"。**

### 10.5 顺带清掉的三份过时注释（**它们现在是错的，会误导下一个会话**）

| 位置 | 现在写的 | 实际 |
|---|---|---|
| `OrbitAdapter.cs:139-140` | 避开 `OrbitMath.GetPositionAtTimeDelta`，因为"后者在近圆与双曲上已知有问题" | 它已经是 `Shepperd` 的薄转发（2026-09-18 V1 就取代了） |
| `OrbitAdapter.cs:290` | "交给**终端**（`CwRendezvousCore`）" | `CwRendezvousCore` 在 mod 里零调用者 |
| `Source/Deprecated/README.md:17-18` | "`Source/` 下**没有**任何 `.csproj` 用跨目录通配" | **假的**：两个测试工程都 glob `..\PioneerFramework\ThirdParty\MechJebLib\**\*.cs`（只对 `Source/PioneerFramework/` 成立） |

---

## §11 消除歧义（**2026-09-26 用户重定义的目标；本轮主线**）

> 用户原话：**"我们应该尽可能消除歧义，哪怕要动很多。不过，最好还是先备份一下。"**
> ⇒ 本轮的**目标不是"少几次转换"，是"让歧义不可能存在"**。转换数只是它的一个副产品。
> 备份已落：`_backups/20260926-1451-pre-ambiguity-sweep-AA56D1AB064DE8D2`（闸门 9 步全绿 · DLL `AA56D1AB064DE8D2…` · 确定性构建自证）。

### 11.1 歧义清单（九类；每类给实例、危险、消除法、判据）

| # | 歧义 | 实例（已核） | 危险 | 消除法 | 判据 |
|---|---|---|---|---|---|
| **A1** | **一个类型扛多个系** | `DVector3` 同时是系统系（`CurrentOrbit.position`）· 天体局部系（`localPosition`）· **适配层系**（`Gooding.Solve` 的入参与返回、`OrbitAdapter.ToD`）；`V3` 同时是适配层系 · 旋转不变量 · 被 `ToV3` 搬过去的游戏系 | **编译器零帮助**。6 次混系事故全出自这里 | **让"系"进类型**（§11.3 Stage 3） | 编译器逐点列出所有混用点 |
| **A10** | **float / double 两个矢量类型并存，且窄化是隐式的** | `UnityEngine.Vector3`(float) 与 `DVector3`(double) 同时存在；`implicit operator Vector3(DVector3)`（`DVector3.cs:84`）**不对称静默窄化** ⇒ 已抓到 **2 处没写任何 cast 的静默窄化**（原写 3 处，第 3 处经亲验不成立，见 §14.5b）（`BoardingManager.cs:474` 把 `DVector3 landingLocalOffset` 传进 `Vector3` 形参；`SpaceGroupVisualManager.cs:636` 把 `DVector3 circularRadialRef` 赋给 `Vector3`，**随后轨道面基向量在 float 里算**；`CelestialBodyDef.cs:50` 反向）· 另有 `PlannedManeuver.radialDV/tangentialDV/normalDV` 是 **float**（**Δv 的 m/s 值**，在 double 轨道状态里，9 个窄化点、消费时又宽回 double）· `Vector3` 装**米**的字段若干（`RendezvousPlanner.transferOrbitPoints` 在 3.3e7 m 处 **float ULP ≈ ±2–4 m**） | **精度在计划时就被毁掉、燃烧时找不回**；且"这个 float 是权威还是 DVector3 的有损回声"**无法从类型看出** | **用户 2026-09-26 裁定：逻辑侧全用 `DVector3`、不许有 float 矢量；渲染侧保留（Unity 是 float）但必须唯一化**（§11.6） | `implicit` 改 `explicit` ⇒ 编译器列出全部 44 处 cast + 所有静默窄化 |
| **A2** | **同一个系有多个名字** | 系统系 / 群组系 / 群组坐标系 / 行星参考系 / 根系 / 地心系 —— **同一个东西 6 个名字** | 读者无法从名字确定系别 | §11.2 词汇表：一个系**只准一个**名字 | `git grep` 禁用词归零 |
| **A3** | **同一个名字有多个意思** | `*World*`：`GetBodyWorldPosition`=**绝对**、`GetBodyWorldOffset`=**系统**（差一个词，系正好相反）· `*Unity*`：①系统系 Unity 单位 ②视图系 ③纯标量单位 · `local*`：`localPosition`=天体相对、`SpacePart.localPosition`=船体局部 · `ISpatialEntity.Position`：`SpaceEntityGroup` 上是系统系、`SpaceEntity` 上是船体局部 | "看名字猜系"必然猜错 | 同上 + **禁用 `World`/`Unity`/`Local` 做系标记** | 同上 |
| **A4** | **同一对换算有多份实现** | 系统系↔天体局部 **3+ 份**（`SEG.GetCentralBodyOffset` · `SGC.GetBodyWorldOffset/VelOffset` · `OrbitTransferPlanner.GetCentralBodyOffsetAndVel`）· 根行星解析 **5 份** · 霍曼转移时长 **4 份** · sma/ecc **4 份** · 平均角速度 **4 份** | 改一处漏一处 ⇒ 静默不一致 | 选一份当权威、**删其余**（§10.1/§10.3） | V1：`git grep` 点名删除物**零调用点** |
| **A5** | **可选参数的哨兵默认值** | `OrbitMath(mu = double.NaN)` ⇒ `ResolveGM` 静默取默认 GM ⇒ **已造成活缺陷**：`SVM:258` 绕月编队画轨道线用**地球 GM** · `equatorialAxis = default` ⇒ 零 · `bodyRadius = 0.0` = "调用方没给" | **漏传不报错**，值静默变成另一个 | **参数改非可选**，让编译器列点 | 编译器把每个漏传点列出来 |
| **A6** | **用零矢量当"不存在"** | `AscendingNodePositionEquatorial` 返回 `default` = 无交点（调用方必须自己判长）· 同类还有若干 `Exists()` 与位置分离的 API | 忘了判 ⇒ 拿零矢量继续算 | 改 `bool TryX(out …)` | 编译器迫使调用方处理 |
| **A7** | **缓存副本的"新鲜度"未知** | `localPosition`/`localVelocity` 是**滞后副本**（实测与正本差一个帧速 **14–16 m/s**，曾把诊断器带偏）· `burnArcDv` 缓存的是适配层系而字段名不含系 · `plannedWorldDv` 名字含 World 但存的是系统系 | 拿到的是"什么时候的"不知道 | **删掉缓存副本**，一律从权威 `CurrentOrbit` 现算（`OrbitAdapter` 的 R5 结论已经这么做了） | 字段删除 ⇒ 编译器列出所有读点 |
| **A8** | **死活不明** | 作废但还在的：`RendezvousGuidanceLaw.Compose` · `CwRendezvousCore` · `RendezvousGuidanceCore` 的 13 个退休成员 · `BurnArcCompensation` · `Base/MechJebLib/` 空目录 · 16 个"游戏里从不执行"却被编进 DLL 的文件 | 读者无法判断"这段还能不能碰" | 删 / 从交付物摘掉（§10.1/§10.2）。⚠ **先确认整段没人调**（§10.4 的告诫：approach 路径是活的） | 零调用者 + 闸门绿 |
| **A9** | **文档与代码不符** | 3 条已确认写错的注释（`OrbitAdapter.cs:139-140` · `:290` · `Source/Deprecated/README.md:17-18`）· `ThirdParty/MechJebLib/README.md` 的『逐字不变式』（已被本次裁定作废）· `Handoff-20260922-MJ-Port-Remaining-Work.md` §1 **整张过期表**（DLL 哈希与四个测试数全部不符实测） | **下一个会话照着错的做** | 就地改；过期表**标废止**而不是删（留证据） | `git grep` 到零处引用它 |

### 11.2 词汇表（**一个系一个名字；一个名字一个意思**）

| 系 | 唯一名字 | 代码标记 | 载体 |
|---|---|---|---|
| 内部物理系（根行星中心、根钉住） | **系统系** | `System` | `SpaceEntityGroup.CurrentOrbit`、`ProjectileInstance.position` |
| 相对中心天体 | **天体局部系** | `Body` | `GetBodyLocalPosition/Velocity` |
| MJ 的约定（+z 极轴） | **适配层系** | `Adapter` | `OrbitView`、`PlanNode.dV`、`V3` |
| 渲染 | **视图系** | `View` | `ViewFrame` |
| 地表 | **固连系 / ECI** | `Fixed` / `Eci` | `SurfaceFrame`（已规范，是唯一做对的家族） |
| 船内 | **船体系** | `Ship` | `MapCoordMapper`、`SpacePart.localPosition` |
| 地图 | **地图系** | `Map` | `MapCoordMapper`、`SpaceMapComp` |

**两条硬规则**：
1. **承载"带系量"的字段/变量/方法名里必须出现系标记**；**旋转不变量与纯标量不许出现系标记**（否则标记贬值）。
2. **`World` / `Unity` / `Local` 三个词禁止做系标记**——它们各自已经扛了两三种意思（A3）。

> 具体到本库已诊断出的两处：`SpaceEntityGroup.burnDirection`（系统系）→ `burnDirectionSystem`；
> `SpaceEntityGroup.burnArcDv`（适配层系）→ `burnArcDvAdapter`。
> 这两个字段相邻、都是 Δv、系不同、名字里都没有系 —— 正是 A3 的标本。

### 11.3 三阶段迁移（**每阶段独立验收；Stage 3 可以停，但停之前不许开新特性**）

| 阶段 | 做什么 | 行为变化 | 判据 | 代价 |
|---|---|---|---|---|
| **S1 · 命名** | 按 §11.2 改名：6 个系名收敛成 1 个 · 加系标记 · 禁用词清零 · 改 3 条错注释 + 标废过期表 | **零**（纯改标识符） | 闸门 9 步全绿、用例数不减（**231 / 119 / 6193**）· `git grep` 禁用词归零 | 机械但面广（`DVector3` 引用 112 文件） |
| **S2 · 封边界** | `GameWorldToAdapter`/`AdapterToGameWorld` **降为 `private`**；生产侧只剩两个口：`OrbitView.FromGameStateVectors`（进）/ **新增** `ov.GameFrameStateAtUT`（出）；**删掉 `ToV3`/`ToD`**（它们的 doc 写着"不做换系"——那正是诱饵） | 零（只是把散落调用改走唯一口） | 编译器逐点列出直调点；改完 `git grep AdapterToGameWorld` 在 `Base/` 下**零调用点** | 中（~10 处生产调用点） |
| **S3 · 类型承载系** | 系统系 / 天体局部系各一个薄 struct 包 `DVector3`（适配层系仍是 `V3`）；`OrbitMath` 提供"**旋转不变量**"入口接系统系（`a`/`e`/`h`/`ε` 的闭式，纯测试里已有一份可搬）；可选参数改非可选；零矢量哨兵改 `Try*`；删 `localPosition`/`localVelocity` 缓存副本 | **数值零**（只换类型与调用形态） | ① 编译器逐点列出 ② 闸门全绿 ③ **逐位差分**（证明"只是类型变了"） | **大**——用户已授权（"哪怕要动很多"） |

**顺序约束**：**S3 必须在 §10 的删除之后**——别给马上要删的代码重新标类型。
**S1 可以拆成多批**（按文件域：`Base/Core` → `Base/Orbital` → `Base/Game` → `Debug/UI`），每批一条提交、一条读数。

### 11.4 ⚠ **本计划内部的一处冲突，必须显式登记**（不许和稀泥）

**§9.1 的 C-1（给 `DVector3`↔`V3` 加 `implicit operator`，一次消掉 62 处转换）与 §11.3 Stage 3 互斥。**

- 若**做 Stage 3**（"系进类型"）⇒ **C-1 撤回**。因为那时 `DVector3`↔`V3` 的转换**是有含义的**（游戏系 → 适配层系要旋转），
  **隐式化会把唯一那点含义也抹掉**，等于把歧义从"显式转换"升级成"看不见的转换"——**更糟**。
  正确动作是 **`ToV3`/`ToD` 删掉**（它们声明自己"不做换系"，是错觉的来源），而不是让它们隐式化。
- 若**不做 Stage 3** ⇒ C-1 成立（两者都是双精度纯字段、搬运无语义），62 处噪声可一次消掉。
- **本计划的选择：做 Stage 3，C-1 撤回**——因为本轮的目标是消除歧义，而 C-1 消的是"噪声"、留的是"歧义"。

### 11.6 float / double：按用户裁定做（**逻辑侧全 `DVector3`；渲染侧保留但唯一化**）

> 用户 2026-09-26 原话：**"至于 float 和 double 矢量同时存在的问题，我希望不要转换，直接全用 DVector3。"**
> 以及**同日补充**：**"由于 unity 用的是 float 的矢量，所以我们渲染视觉还是需要转的。"**
> ⇒ 目标 = **逻辑侧一个 double 矢量类型；渲染侧那一次转换合法**，但要**唯一、具名、可枚举**。

**已实测的分类（mod 自有代码，50 个文件 / 378 行 `Vector3` + 106 行 `Quaternion`）**：

| 桶 | 行数 | 处置 |
|---|---|---|
| **R 渲染 / Unity 边界**（`Mesh`·`Graphics.DrawMesh`·`GL`·`Material.SetVector`·`Transform`·`Camera`·`Find.WorldGrid.GetTileCenter`·`PlanetLayer`·`Quaternion` 等 API 强制） | **299** | **保留**（用户已豁免）。`PFView` 75 · `SpaceGroupVisualManager` 63 · `Window_SpaceBattleView3D` 37 是大头 |
| **L 逻辑**（我们自己选的：状态字段、只被自己消费的返回、纯算术、**装米的**） | **58** | **改 `DVector3`**（见下） |
| X 边界定义（`DVector3.cs` 的转换算子本身） | 8 | 唯一化后重写 |
| 调试/测试跑批器 | 11 | 随手 |

**L 桶里最值钱的五件（按危害排）**：

1. **`implicit operator Vector3(DVector3)` 改成 `explicit`**（`DVector3.cs:84`）。**这是唯一的先决动作**：一次改动让编译器把**全部 44 处 `(Vector3)` cast 与所有静默窄化**（含上面亲验的 2 处）逐个列出来。
   ⇒ 从此"想窄化"必须写出来，而写出来就能被 review。**这就是"让编译器守规矩"，不是加注释。**
2. **`PlannedManeuver.radialDV/tangentialDV/normalDV` 从 `float` 改 `double`**（`SpaceEntityGroup.cs:392-394`）。
   这是 **Δv 的 m/s 值**，窄化点 9 处（`ManeuverPlanner:685-687` · `RendezvousPlanner:622-624,681-683` · `OrbitTransferPlanner:317,329-330` · `SpaceGameComp:3039-3041,3093-3095,4577,3884` · `OrbitAdapter:201-203,273-275`），
   而消费侧 `OrbitMath.GetWorldDeltaV` **本来就是 `double` 形参** ⇒ **精度在计划时被砍掉、燃烧时找不回来**。同族的 `plannedWorldDv` 已经是 `DVector3`，这里是自己跟自己不一致。
3. **装米的 `Vector3` 字段全部改 `DVector3`**：`SpaceEntityGroup.previewCurrentOrbit`/`previewPostOrbit`（`List<Vector3>`，float 截断的米）·
   `RendezvousPlanner.transferOrbitPoints`（**3.3e7 m 处 float ULP ≈ ±2–4 m**，而且它还是喂给到达段规划器的**状态**）·
   `MapCoordMapper` 的米制形参 · **`RayExitAabb`**（`MapCoordMapper.cs:80-91`：纯几何，却在内部**float→double→float 往返**，且它是**每次开火命中**路径）。
4. **删掉"死的 float 副本"与重复状态**：`SpaceEntity.PositionUnity`/`VelocityUnity`（**0 调用者**）· `ManeuverPlanner.CurrentOrbitUnity`/`NodePositionUnity`（**0 调用者**）·
   `ManeuverPlanner.OrbitSegment` 的 `pointsMeters`（**被写、从不读**）与 `pointsUnity`（活的）—— **双份状态、活的是 float 那份**。
5. **渲染侧收成一个具名漏斗**：`ViewFrame` 吸收 `ManeuverPlanner`/`RendezvousPlanner` 的 `*Unity` 投影与 `GetCircularOrbitPointsUnity`；`MapCoordMapper` 是地图侧漏斗。
   现状是**具名漏斗全是死代码**（`DVector3.ToVector3()`/`FromVector3()` **0 调用者**），真实转换全是裸 cast + 隐式算子。
   ⇒ 顺手删掉这两个死漏斗或把它们变成唯一入口。

**同族的第六件（`Quaternion`，也属 L）**：`SpaceEntityGroup.rotation` 是 `UnityEngine.Quaternion`（**float**）存在 double 轨道状态里；
积分器 `SpaceGameComp.cs:1938-1943` 是 **double 分子步**算完 `rot.ToQuaternion()` ⇒ **每个物理步把姿态截断回 float**。
⇒ 状态改 `DQuaternion`，**只在渲染处转**。（同族：`DVector3.cs:139-142` 的 `Rotate(v, Quaternion)` 已经是转发到 double 的，所以物理算术本来就是 double，**唯一丢精度的地方是存储**。）

**明确不动**：`SlabMath` / `CombatGrid.RaySlabIntersection` / `NBodyIntegrator` / `CombatManager` 的碰撞段**已经是纯 `DVector3`**——
那是每物理步对所有射弹都跑的路径，**精度是必须的**（3.3e7 m 处 float ULP 2–4 m 会让船体命中直接失效）。**不许"优化"成 float。**

### 11.7 ~~已量过并否决~~ **★ 2026-09-26 用户裁定：要统一。方案见 §12**

> 用户原话：**「我还是希望 V3 和 DVector3 可以统一。」**
> ⇒ 本节原写「否决」，**那个否决是错的**：它建立在「6 个方向常量不可调和」上，
> 而真正不可调和的只是**同一个名字装两个值**，不是这两个概念。**修法在 §12.1 纠正一。**
> 下面保留当时的论证，**只作为「要付哪些代价」的清单**（其中两条已被 §12 化解）。


用户裁定"全用 `DVector3`"之后，最自然的推论是"那 `V3`（也是 double）也一起收掉，全库只剩一个矢量类型"。
**已实测：不划算，否决。** 两条硬阻塞：

1. **6 个方向常量在两个类型里是正交的，不是同号异号。** `V3.up=(0,0,−1)`·`forward=(1,0,0)`（MJ 的 NED 约定）vs `DVector3.up=(0,1,0)`·`forward=(0,0,1)`（游戏世界 Unity 约定）——
   **同一个名字装不下两个值**。强行统一 ⇒ 要么改 6 处活的移植物（`Astro.cs:666` · `Simple.cs:135` · `Q3.cs:206` · `Q3.cs:214`）**并让 `Q3.LookRotation` 的默认 up 静默换向**，
   要么改 **49 处**用 `DVector3.up` 当游戏极轴的地方。**两条都会改数值。**
2. **名字 `V3` 删不掉**：约 40 个上游测试文件 / 2773 个 `V3` 记号引用它，且它们在"不得就地修改"的护栏下（`MechJebLibTest.csproj:16`）。
   ⇒ 只能用 `global using V3 = …` 别名，而 `global using` 要 **C# ≥ 10**，`MechJebLibTest` 被钉在 **LangVersion 8**（模拟上游形状）⇒ **要改那个 csproj 的形状**。

**另外**：约 **55 个成员**要从 `V3` 搬进 `DVector3`（机械），但其中 **4 个必须重定义**（`normalized` 的 NaN 分支 · `Normalize()` 的 NaN/次正规 · `Equals` 的 **NaN 语义** · `ToString` 的 `[G17]` vs `(F3)`），
而后两个**正是上游测试断言的对象**（`EqualityHashingTests:54-61` 断言 `NaN.Equals(NaN) == true`；`StringRepresentationTests` ~25 条断言 `[1.5, 2.5, 3.5]`）。
⇒ 按 §0.2 的分档，这是 **T-C**（改约定 ⇒ 上游红），而**它的收益是纯概念性的、数值与性能收益为零**。

⇒ **结论：不做。** `V3` 的正确处置是**关在边界里**——而这恰好是本库 **2026-09-18 已有的裁定**：
`OrbitView.cs:19-20` 原话：*"按用户 2026-09-18 裁定，本类型内部用 MJ 的 `V3`（**`DVector3` 是明确目标**，见 P-1 §3.1 的迁移债）。**`V3` 只许出现在本类型及其构造工厂里，不得渗进我们自己的代码。**"*
⇒ 那正是 **§11.3 S2（封边界）**。**用户这次要的是 float/double，不是 V3/DVector3**；`V3` 与 `DVector3` **都是 double**，不构成"同时存在 float 和 double"的问题。

### 11.8 小结：哪些"消除歧义"其实是把它藏起来（**不许做**）

1. **给向量加一个运行时"系别"字段**（或在字典里记一份）——那是把**编译期**问题推到**运行期**，编译器仍然不查，事故照旧。
2. **靠注释/文档说明系别**——本库现行做法，**已被 6 次事故证伪**。
3. **两条路都留着，加一个开关**——两个权威 + 一个开关 = **三份**歧义（本库在"新旧交会律"上刚付过这个学费）。
4. **把显式转换改成隐式转换**——见 §11.4。
5. **给"死活不明"的东西加一个 `#if` 或默认关闭的开关**——那是把"该删的"变成"待定的"，正是用户点名的屎山。

---

## §12 `V3` 与 `DVector3` 统一（**用户 2026-09-26 裁定；本节是施工方案**）

> 用户原话：**「我还是希望 V3 和 DVector3 可以统一。」**
> §11.7 的原判「否决」**已撤回**——它错在把「两个名字装两个值」当成了「两个概念不可调和」。**这个统一能做，而且能让上游 6193 条仍全绿。**

### 12.1 为什么可以做（三条纠正）

**纠正一：常量冲突靠「改我们的名字」解决，不必动上游断言。**
`V3.up/forward/…` 是 **NED / 船体姿态**约定，`DVector3.up/forward/…` 是 **游戏世界极轴**约定——**两个概念共用一个名字**。
⇒ **`V3` 那一套的名字与值原样保留**（`ConstantDirectionalVectorTests` 的断言**仍全绿**），
把**我们的**世界轴常量改名成 `worldUp` / `worldForward` / `worldDown` / `worldLeft` / `worldRight` / `worldBack`（**49 处，纯改名、零数值变化**）。
`DVector3.forward` 在宿主里只当「退化时的备用轴」用（`CelestialBodyDef.cs:79` · `SpaceEntityGroup.cs:1419-1425` · `CombatManager.cs:2102` · `SteeringController.cs:103`），
改名成 `worldForward` 后那些 `|radialDir.y| < 0.9 ? up : forward` 的**分量判据依然成立**（世界极轴仍是 +Y）✅

**纠正二：4 个「必须重定义」的成员——让 `V3` 的语义赢，上游断言就仍全绿。**

| 成员 | 现在的 `DVector3` | `V3`（**采用这个**） | 上游断言 |
|---|---|---|---|
| `Equals(T)` | `x == other.x && …`（**NaN 判不等**） | `x.Equals(other.x) && …`（**NaN 判相等**） | `EqualityHashingTests:54-61` 断言 NaN 相等 ⇒ **采用 V3 后仍绿** |
| `ToString()` | `(1.500, 2.500, 3.500)`，当前文化 | `[1.5, 2.5, 3.5]` + `IFormattable` + `G17` 不变文化 | `StringRepresentationTests`（~25 条）⇒ **仍绿**（宿主调试输出格式会变，无害） |
| `normalized` | NaN→NaN · 次正规→`zero` | NaN→`zero` | — |
| `Normalize()` | NaN 保持 · 次正规不动 | NaN→`zero` · 赋值 `this` | — |

⇒ **这个统一可以做到「上游 6193 条全绿」** ⇒ 按 §0.2 的分档**实质上是 T-A 类**，**验证资产完好**。
（§11.7 原判 T-C，是因为预设了「我们的语义赢」；**让上游赢，那个代价就不存在**。）

**纠正三：名字 `V3` 只需一个别名文件，上游测试源码一个字不动。**
`global using V3 = PioneerFramework.DVector3;` 放在**共享树**里（三个工程都编 `ThirdParty/MechJebLib/**`）。
代价是 `MechJebLibTest` 的 `LangVersion` **8 → 12**（`csproj` 形状变了，**测试源码没变**）。
`global using` 要 C# ≥ 10，而 net48 上 C# 12 完全可用；上游测试源码在 C# 12 下向后兼容。

### 12.2 四步迁移（**每步一次闸门；任一步红灯就回滚这一步**）

| 步 | 做什么 | 判据 |
|---|---|---|
| **U1** | **先把我们的世界轴常量改名**（49 处 → `worldUp`/…）；**同批给旧名加 `[Obsolete(…, error: false)]`** ⇒ **编译器把每一处残留逐个列出来**（§10.3 的「让编译器守规矩」用在常量上）。⚠ 这个 `[Obsolete]` **只在 U1 存在**，U2 必须移除（U2 之后 `up` 合法地属于 V3 语义） | 0 错；**警告数 = 544 + 本批新增的 Obsolete 警告（要记账，不许当成「新增警告 0」）**；纯 231 / 集成 119 / 移植 6193 **不减** |
| **U2** | **把 `V3` 的 ~55 个成员逐字搬进 `DVector3`**，并**采用 V3 的语义**（上表 4 项，含常量值）。`DQuaternion` / `Scribe` 留在 `#if !PURE_MATH`；移除 U1 的 `[Obsolete]` | 同上；`EqualityHashingTests` / `StringRepresentationTests` / `ConstantDirectionalVectorTests` **应仍绿** |
| **U3** | **删 `ThirdParty/MechJebLib/Primitives/V3.cs`**；加一个 `global using V3 = PioneerFramework.DVector3;` 到共享树；`MechJebLibTest` 的 `LangVersion` 8 → 12 | 三个工程全编过；**移植 6193 全绿**（本步的核心判据） |
| **U4** | 清理：`MechJebLibPortTests.cs:108/116` 的重载二义（CS0111，我们自己的文件）· 宿主 `ToV3`/`ToD` 的 62 个调用点全部消失（含 `OrbitView.ToV3/ToD` 本身） | `git grep "ToV3\|ToD"` 归零 |

**开工前**：当前 DLL 已存（`_backups/20260926-1451-…`）。**U3 会改 DLL 哈希 ⇒ U3 完成后另开一个还原点。**

### 12.3 ⚠ 对 §11.3 Stage 3 的连带影响（**必须一起改设计**）

§11.3 的 Stage 3 原写「**适配层系仍是 `V3`**」。**统一之后 `V3` 就是 `DVector3`，这条不成立**——
「适配层系」不再自带一个类型。
⇒ Stage 3 改成：**每一个系各一个薄 struct 包同一个 `DVector3`**（**含适配层系**），
而不是「适配层用 `V3`、其他系用新类型」。**统一消掉的是「矢量类型」这一维歧义；坐标系那一维仍需 §11 的封边界 + 类型承载。**

（§11.4 的 C-1 撤回**仍然有效**，而且变得更彻底：统一之后 `DVector3 ⇄ V3` 的转换**根本不存在**，「该不该隐式」这个话题自然消失。）

### 12.4 统一之后白拿的两件（一条收益，一条护栏）

1. **62 个 `ToV3`/`ToD` 调用点消失**——连「删它们」这个动作都不需要，它们失去了存在意义。
2. **上游 6193 条用例开始覆盖我们自己的 `DVector3`**——本库最贵的那份验证资产**第一次**延伸到这个类型上。
   ⚠ 反面同理：**从此 `DVector3` 的任何改动都可能弄红上游用例** ⇒ 既是收益，也是护栏。

---

## §13 坐标系规则统一到 **+Y**（**用户 2026-09-26 裁定；本节是施工方案**）

> 用户原话：**「我希望的是我们的所有坐标系规则都统一，不要有的是 y 朝上有的是 z 朝上。」**
> ⇒ 目标 = **全库一个极轴约定**。**方向选 +Y，不选 +z**，理由见 13.1——这是**转换最少**的那个方向，而不是"另一个折中"。

### 13.1 为什么选 +Y（一句话：**+Y 是唯一能让 RimWorld 边界零转换的方向**）

| 方向 | 极轴在哪几处是"外来的" | 边界转换 |
|---|---|---|
| **统一到 +z** | RimWorld 的 `GetTileCenter` · `CurSunPositionInWorldSpace` · `PlanetLayer` 球体全是 **+Y** ⇒ 必须在 **tile 入料 + 渲染出料** 永远各转一次 | **入料 4 处 + 出料 3~4 处，且落在"错一次就静默毁掉一切"的位置** |
| **统一到 +Y** ✅ | 只有移植来的 `Astro`/`Angles` 是 +z（**那是我们可改的**）⇒ 改完**没有任何一处需要转** | **零** |

**统一到 +Y 之后**：`OrbitView.GameWorldToAdapter`/`AdapterToGameWorld`（`OrbitView.cs:202/205`）**变成恒等** ⇒
**41 处散落表达式 + 这一对函数整体消失**，§11 的 A1/A3 那两类"混系"歧义**在结构上不存在了**（不是"小心地用"，是"没有第二个系"）。

### 13.2 施工清单（已实测；**17 个 +z 位点里 12 个是干净的换元**）

**A. 干净的换元（`Astro` 里）**：`northpole → (0,1,0)`（`V3.cs:376`）· `IncFromStateVectors` `Acos(hhat[2])→Acos(hhat[1])`（`Astro.cs:203`）·
`LatitudeFromBCI` `r.z→r.y`（`:352`）· `EvecFromKeplerian`（`:49-51`）· `HunitFromKeplerian`（`:34`）· `RhatFromLatLng`（`:265`）·
`ECIToENU`/`ENUToECI` 两个矩阵（`:285-289`, `:369-373`）· `Simple.cs:135` 跟着常量走 · 宿主字面量若干。

**B. 四处必须小心（**这四处是全部的风险所在**）**：

| # | 位置 | 陷阱 |
|---|---|---|
| **B1** | `Astro.cs:707-760` `KeplerianFromStateVectors` 的**春分点块** | 🔴 **最危险的一处**：裸把 `[2]→[1]` **能编译、数看着也对、实际错**——`Ω=0,i=30°` 时给出 `lan=π` 而不是 `0`。`q` 要**变号**（`-hhat[1] → +hhat[2]`），`fhat`/`ghat` 要按 `(F0,F1,F2)→(F0,F2,−F1)` 重排。而它的输出**喂着每一个规划决策**（经 `OrbitView`） |
| **B2** | `Astro.cs:665-666` `PerifocalToECIMatrix` | 不能只换轴名（那给的是 `Ry(Ω)Rx(i)Ry(ω)`，差一个右乘 `M⁻¹`）⇒ 正确形态是**新轴下的 3-1-3 乘积再右乘 `M⁻¹`** |
| **B3** | `Astro.cs:355` `LongitudeFromBCI` | 不是换一个分量：`Atan2(r.y,r.x) → Atan2(-r.z,r.x)`（方位基准 `+ŷ → −ẑ`） |
| **B4** | `V3.cs:389-409` `cart2sph`/`sph2cart` | 真把 `z` 当极轴参数化 ⇒ 是重写不是换元。**在本库是死代码** ⇒ 可删 |

**C. 🔴 一个必须点名的雷**：`V3.up/down/left/right/forward/back` **不是世界极轴**——它们文件里写明是 *"valid for vessel body orientations"* 的 **NED 船体约定**（`V3.cs:362`）。
**世界极轴统一不需要动它们。** 但今天 **`V3.down == V3.zaxis == V3.northpole` 三者同值 `(0,0,1)`** ⇒ **盲目的全局替换会静默改错一堆东西**。
⇒ 纪律：**这 6 个常量一个都不许碰**；只改 `northpole` 与"用作极轴的地方"。

### 13.3 测试迁移的成本（**实测，不是估**）

| 类别 | 量 | 处置 |
|---|---|---|
| 极轴相关的断言 | **~300 条 / 11 个文件**（其中六个数列/角度测试文件占 ~280） | 把**输入字面量**按 `AdapterToGameWorld` = `(x,y,z)→(x,z,−y)` 换元，**期望值原样保留** |
| └ 其中需要"改输入字面量"的 | **~57 条** | 同上（**没有一条需要重新推导期望值**） |
| 与极轴无关、一个字不改 | `TimeToPlane` 一族 **≈4400 条** · `Angles` **全文件**（纯标量）· 501 条要素往返 · `Shepperd` 1503 + `Farnocchia` 1002 种子 · `SynodicPeriod`/`Hohmann`/`MeanMotion` | 保持绿 |
| 一条硬要求 | `IzzoTests.cs:56` 的 `bool prograde = Cross(r0,v0).z >= 0` | 改成用 `northpole` 判向 —— **不改则 250 个种子里约一半失败** |

> **为什么"换输入字面量、保留期望值"是合法的**：那些期望值是**手算的物理事实**（注释里就写着推导），
> 换元后同一个物理构型在新坐标系里被重新表达 ⇒ **期望值应当逐字不变**。这不是"用我们的实现反推期望值"，
> 所以**不违反**本库"自检不得与实现同错"的纪律。**这也是为什么这次翻转是廉价的**——
> 那个不变性（极轴旋转是**正常旋转**）正是 §9.2 里我自己写下的那条，我当时用它论证"安全但没意义"，**其实它是"廉价"的原因**。

### 13.4 顺序与判据（**每一步一次闸门**）

| 步 | 做什么 | 判据 |
|---|---|---|
| **P1** | 改 `V3.northpole` + `Astro` 的 A 类换元（**先不碰 B 类**） | 编译过；数列类断言应开始出现**成片的、可解释的**位移 |
| **P2** | 做 B1（春分点块）——**用 501 条种子往返当金丝雀**：`KeplerianFromStateVectorsTests:18` 那个 `[Theory, MemberData]` 会**响亮地、无歧义地**失败如果 `q` 的符号或 `fperifocal` 因子错了 | **该 501 条必须在 B1 做完后立刻回绿**；否则不许往下走 |
| **P3** | B2/B3/B4 + 测试字面量换元（~57 条）+ `IzzoTests.cs:56` | 三个工程全绿；**移植 6193 不减** |
| **P4** | **宿主侧把 `OrbitView.cs:202/205` 改成恒等**，并清掉随之失去意义的字面量（`OrbitView.cs:150` 的 `new V3(0,0,1)` · `OrbitalManeuverCalculator.cs:206-210` · `RendezvousLadder.cs:252,255,419,432` · `LiveBurnAcceptanceRunner.cs:377,380`） | `git grep GameWorldToAdapter` 归零（或只剩恒等实现）；**41 处相关表达式消失** |
| **P5** | 两份探针失去意义需要重写或删除：`OrbitViewProbe` 的"F1 换系"自检 · `OrbitViewTests.A3` 的跨系那一半 | 诚实标注"判据已随被测量消失"，**不许留一个恒真的假判据** |

### 13.5 ⚠ 一处**翻转解决不了**的约定差异（必须登记，别宣布"统一完成"）

移植面的**方位/自转方向**与宿主**相反**：移植面的 ENU "东" 在宿主看来是 "西"
（旧适配系的 `+x̂` 处东向是 `+ŷ_a = −ẑ_g`，而 `SurfaceFrame.SurfaceVelocity` 给的是 `+ẑ_g`）。
⇒ 这就是为什么**即使翻完极轴，宿主仍然需要 `λ = 90° − θ` 与 `180° − i` 那两个换算**。
**极轴统一不修它。** 若用户要的是"连方位方向也统一"，那是**另一笔**（需单独量），
本文件只登记：**"极轴统一"完成后，全库仍存在这一处方向约定差异。**

### 13.6 与 §12（类型统一）的相互作用：**先翻极轴，类型统一就变简单**

翻完极轴之后：
- `GameWorldToAdapter` 是恒等 ⇒ **`ToV3`/`ToD` 不再承载任何"换系"含义** ⇒ §12 的 U1（把我们的世界轴常量改名 `worldUp`）**不再需要**——
  世界极轴**就是** `+Y`，`DVector3.up = (0,1,0)` **本来就是对的**，49 处宿主点**一个字不用动**。
  撞名的另一边（NED 船体那 6 个）**由它改名**（它们才该叫 `bodyUp`/…），代价落在 `ConstantDirectionalVectorTests`（本来就要换元）。
- `V3.northpole` 变成 `(0,1,0)` ⇒ 与 `DVector3.up` **同值同义**，不再是一个名字两种极轴。

⇒ **顺序建议改为：先 §13（极轴，P1–P5），再 §12（类型，U1–U4）。** 这样 §12 从"要小心保住换系语义"退化成"纯粹合并两个双精度三矢量类型"。

**⚠ 极轴翻转会改 DLL 哈希 ⇒ P4 完成后另开一个还原点。**

---

## §14 「完美统一」的收敛判据（**用户 2026-09-26 的最终标准**）

> 用户原话：**「总之，我希望我们的代码最终是完美统一的。」**
> ⇒ 这是**标准**，不是又一条待办。本节把它变成**有限、机械可查、可判定完成**的东西——
> 因为本库自己的纪律就写着「判据必须可判定」，而「完美」作为感觉**是不可判定的**，
> 会退化成无底洞（本库在「永不返回的搜索窗」上刚交过这个学费）。

### 14.1 统一轴清单（**有限 13 条；每条一个机械判据**）

| # | 轴 | 完成态 | 判据 | 现状 |
|---|---|---|---|---|
| **U-1** | 矢量类型 | 一个双精度三矢量类型 | `git grep` 类型定义只剩一处 | §12，待做 |
| **U-2** | 矢量精度 | 逻辑侧零 float 矢量；渲染侧一个具名漏斗 | `implicit operator Vector3` 改 `explicit` 后**编译器不再报隐式窄化**；`ToVector3` 是唯一出口 | §11.6，待做 |
| **U-3** | 极轴 | **+Y 一处** | `GameWorldToAdapter` 是恒等或不存在 | §13，待做 |
| **U-4** | **方位 / 自转方向** | 移植面方位 = 宿主方位 | 移植面 `LongitudeFromBCI = Atan2(a.y, a.x)` 与宿主 `SurfaceFrame` 的 `λ = Atan2(a.x, a.y)` **互为余角**（差正好 90°）；宿主现在靠**先换系再调我们的** `SurfaceFrame` 绕开它（`FixedLongitudeDeg:213-218`）⇒ **不是活 bug，是真的残留差异** | 🔴 **未解决；关系已核实**（§14.5） |
| **U-5** | 坐标系命名 | 一个系一个名字 | `git grep` 禁用词（`World`/`Unity`/`Local` 作系标记）归零 | §11.2，待做 |
| **U-6** | 换算点 | 每对系一个实现 | 换系函数降 `private`；`git grep AdapterToGameWorld` 在 `Base/` 下归零 | §11.3 S2，待做 |
| **U-7** | 权威 | 一个概念一个权威 | 5 份根行星解析 → 1 · 3 份中心天体偏移 → 1 · 4 份霍曼时长 → 1 · 4 份 sma/ecc → 1 · 4 份平均角速度 → 1 | §10 + **§14.3** |
| **U-8** | 死活 | 没有灰色地带 | 零调用者归零；**无「登记待定」** | §10，待做 |
| **U-9** | 表示与文档 | 注释与代码一致 | 已确认写错的注释归零；移植面 README 的『逐字不变式』已改写 | §10.5，待做 |
| **U-10** | 投影 | `OrbitView` 是唯一适配层构造点 | 构造面收在一处 | R5 已定，需核 |
| ~~**U-11**~~ | ~~单位尺度~~ | ❌ **撤回，不是债** | 两个窗口**各自合法的缩放**（见 §14.5） | ✅ **已撤回**（用户 2026-09-26 指出；核实后成立） |
| **U-12** | 时钟基准 | 一处 | `ManeuverPlanner.cs:139` 用 `Find.TickManager.TicksGame`，而同文件 `:365`/`:414` 的注释**记录着这同一件事已被修过两次**（「TicksGame 会差常量偏移导致相位错」）⇒ **是漏改的第三处** | ✅ **已核实，判据更硬**（§14.5） |
| **U-13** | 传播链 | **刻意的两处**（生产三阶泰勒 / 解析二体），有文档边界 | **不是债，不许合并**（K1） | 已完成 |

**⇒「完美统一」= 上表除 U-13 之外全绿。** 13 条里 **2 条未解决（U-4 / U-11）、1 条未量（U-12）**。
所以现在**不能**宣布「统一完成」——但这三件是**具体、有限**的，不是无底洞。

### 14.2 两条纪律（防「完美」变成无底洞）

1. **不许新增灰色地带**：每条要么「做完」、要么「已判定不做 + 带理由」，**不许「待定 / 登记不动」**。
   （本计划 §10 就是按这条把 17 条「登记不动」改写成裁定表的。）
2. **判据必须机械可查**（grep 到零 / 编译器报错 / 一个具名函数 / 一份权威），**不许是「看起来统一了」**。
   理由：本库登记过 11 次仪器事故，形态全都是「看起来对」。

### 14.3 ⚠ 我自己那一组（F1–F12）要**重新分类**——它不是"偏离"，是"统一"

F 组原本是「会改末位 ⇒ 默认不做」的清单。**但按 U-7（一个概念一个权威），F1/F2 那几条恰恰是「同一算式多份实现」——
它们不是「偏离」，它们是「统一」。** 我当时把「会改末位」当成了否决理由，而**F 组里没有一条能拿得出「有测试钉住那些末位」**。
没有断言依赖那些位 ⇒「末位不同」只是**实现噪声**，不是契约。

| 项 | 原判 | **改判** |
|---|---|---|
| **F1**（`OrbitView.period` 用已缓存的 `_sma`）· **F2**（4 份 sma/ecc 收敛到 `Astro`）· **F6–F12** | 不做 | **做**，但付用户 2026-09-21 早就定下的那个代价：**实测数字 + 回撤点 + 就地标注**。判据 = 差分测试在**实输入域**（不是随机全域）上确认差异只在末 ulp，**且无任何断言依赖旧值** |
| **F5**（`Math.Pow(x,2.0) → x*x`） | 不做 | **仍单独看**：它的不确定性在**运行时的 `pow` 实现**，不在我们的算式 ⇒ 必须先离线钉住（属 §0.2 的「待实测」，不是「不做」） |
| **F3**（装箱）· **F4**（移植面活路径零执行） | 不做 | **保留不做**，理由换成硬的：F3 不在热路径且改签名与 U-1 冲突（等 §12 之后再看）；**F4 的活路径执行次数为 0** |

### 14.4 ⚠ 一条自我更正（**写给下一个会话**）

这次对话里我**两次**把「魄力选项」的代价估高（`V3` 统一、极轴翻转），**两次都是用户坚持之后、我实际去数才发现便宜**。

**根因不是「我太谨慎」，是我用推理代替了测量**：我把「上游用例会红」当成既定事实写进了计划，**没去数**。
实测下来一个是「~300 条里 ~57 条换输入字面量、0 条需重推期望值」，另一个是「0 条需重推」。
而这个库的验证网（**6193 条移植用例 + 三个测试工程 + 确定性构建**）**比我的直觉所假设的强得多**。

⇒ **纪律：凡「这会弄红很多测试」这类判断，必须先数出具体条数再写进计划。**
（同族于本库已有的那条教训：「结论对但依据错，会在下一次给出错结论」。）

---

### 14.5 三条轴的逐条核实（**2026-09-26 用户指出 U-11 后，全部改为"我读过代码"**）

> 起因：用户问 **「世界覆盖层 1 unit = 50 km，船检查器 1 m = 0.1 unit，两套并存，这其实是渲染那边的事情吧！
> 其实二者属于两个不同的窗口（世界视图与 PFview），你确认一下」**。
> **核实结论：用户是对的，U-11 撤回。** 而这一条我当初是**照代理摘要写进计划的、自己没打开过代码**——
> 与 §14.4 记的是同一个根因（用推理/转述代替测量）。**⚠ 它是被用户逮住的，不是我自查出来的。**

#### U-11 ❌ **撤回**：两个窗口各有自己的缩放，这是合法的

| 证据 | 内容 |
|---|---|
| `MetersToView` 的作用域 | 是 `MainTabWindow_PFView.cs:25` 的 **`private const float`**，**全库只在该文件内用**（8 处，全在 PFView） |
| PFView 是独立视口 | 有**自己的相机**（`private Camera renderCamera` `:110` · `RenderPipelineManager.endCameraRendering` `:214` · `camDistance` `:53` · 自己的 `SceneLayer` culling mask `:375`） |
| 两个尺度**不互相流动** | PFView 里 `UnitsPerMeter` 出现 **0 次**；`MetersPerUnit = 50000.0` 与 `UnitsPerMeter = 1/50000` 是**精确倒数**（`SpaceConstants.cs:9-10`） |
⇒ **它们是两个视口各自的缩放**（像两张不同比例尺的地图），**不是"同一量两套口径"**。**撤回，不列入统一轴。**

**但留下一处真实的小残留（新条目）**：`CelestialBodyManager.GetOrbitPathUnity`（`:654-683`）**返回的是世界覆盖层的刻度**（内部乘 `UnitsPerMeter`），
而它**唯一的调用者是 PFView**（`MainTabWindow_PFView.cs:1137`），PFView 又必须**乘回 `MetersPerUnit` 才能进自己的 `WorldToView`**（`:1142-1146`）。
⇒ 一次**无意义的 `double→float→double` 往返**，把月球轨道量化到约 **24 m**
（`3.844e8 m × (1/50000) = 7688` 单位，该量级 float ULP ≈ `4.9e-4` 单位 ⇒ `×50000 ≈ 24 m`；相对误差 6e-8，**视觉上不可见**）。
**性质 = A3 类（名字说 Unity，调用方不要那个刻度）**，不是性能问题。**修法**：让它返回**米**（或加一个米制兄弟），PFView 直接喂 `WorldToView`。

#### U-12 ✅ **已核实，而且比我原来写的更硬**

`ManeuverPlanner.cs:139`：`plannedCentralOffset = group.GetCentralBodyOffset(Find.TickManager.TicksGame);`
—— 而**同一个文件**里已经有两处注释记录着"这件事修过了"：
- `:365`：*"圆轨位置必须用 physicsTick 基准（与物理/`EnterCircularOrbit` 一致，**`TicksGame` 会差常量偏移导致相位错**）"*
- `:414`：*"⚠ 时刻用 **physicsTick 时间轴**（天体位置是它的函数）：**原来用 `Find.TickManager.TicksGame`**…"*

⇒ **`:139` 是漏改的第三处，不是新发现。** 判据也因此更强：**同一文件里同一个教训已经写了两遍，第三处漏了。**

#### U-4 ✅ **关系已核实到具体表达式**（仍未解决）

- 移植面：`Astro.LongitudeFromBCI(r) = Atan2(r.y, r.x)`（`Astro.cs:355`）
- 宿主：`SurfaceFrame` 的经度 `λ = Atan2(x, −z)`（`SurfaceFrame.cs:59`）；换算到适配层分量（`game.x = a.x`、`game.z = −a.y`）即 **`λ = Atan2(a.x, a.y)`**
- ⇒ 两者**互为余角**（`Atan2(a.x, a.y) = 90° − Atan2(a.y, a.x)`）——**"90° 关系"是这么来的，不是猜的**
- 宿主现在**靠先换系再调自己的 `SurfaceFrame`** 绕开移植面的那套（`OrbitalManeuverCalculator.FixedLongitudeDeg:213-218`）
  ⇒ **不是活 bug**，是**真实的残留约定差异**：U-3 把极轴对齐之后，**这一条是唯一还没对齐的东西**。
- **要统一它 = 改其中一边的方位基准**（移植面的 `Atan2(y,x)` 或我们的 `Atan2(x,−z)`），两边都牵动活路径（`OperationLongitude`/`OperationStationary`）⇒ **需单独量。**

#### 14.5b 批 0 补验：那 3 处「静默窄化」实际是 **2 处**（**2026-09-26，逐行读过**）

| # | 结论 | 证据 |
|---|---|---|
| **①** | ✅ **成立** | `BoardingManager.cs:53` 声明 `public DVector3 landingLocalOffset;`；`MapCoordMapper.cs:33` 的形参是 `Vector3 localMeters`；而 `BoardingManager.cs:474` **一个 cast 都没写** ⇒ 走隐式算子静默窄化。**是活的逻辑路径**（`LocalToMapCell` 的 doc 写着「跳帮落点用」） |
| **②** | ✅ **成立，而且是相邻两行的两次** | `SpaceEntityGroup.cs:198/199` 两个字段**都是 `DVector3` 且都是序列化字段**；`SpaceGroupVisualManager.cs:636` `Vector3 radialRef = group.circularRadialRef;` 一次；`:638` `Vector3.Cross(group.circularOrbitNormal, radialRef)` **又一次**（实参里窄化）⇒ **画出来的轨道面基向量是在 float 里算的** |
| **③** | ❌ **不成立** | `CelestialBodyDef.cs:50` 的 `OrbitNormalD => (DVector3)orbitNormal` 是**显式 cast**，方向是 `Vector3 → DVector3`，**不是**静默窄化。原判断是转述时的误读 |

⇒ **计数从 3 改为 2。** 另有一类**机制不同、数值后果更重**的窄化要分开记：
`PlannedManeuver.radialDV/tangentialDV/normalDV` 是 **`float`**，装的是 **Δv 的 m/s 值**，9 个写入点，而消费侧 `OrbitMath.GetWorldDeltaV` 的形参**本来就是 `double`**
⇒ **精度在计划时就被砍掉、燃烧时找不回**。**它不是矢量类型转换，是标量数值窄化**，所以不在这个计数里，但属于同一批要治的东西。

**这一节自身的意义**：这 3 处我当初是**照代理摘要**写进判据的（并据此把它列为「批 0 必须先补验」）。真正逐行读过之后，**1 处是误读、1 处实际是两处**。⇒ 印证 §14.6 那条纪律。

#### 14.5c 批 0-4 首跑的 FAIL 是**仪器**，不是生产代码（2026-09-26 诊断留档）

**现象**：`[测试框架] 用例「规模验收」结算：**FAIL**（判据 7 条，未过 4 条）`，
指纹 `C48207426C1C4B55 / 43ED1AD463C296CC / C48207426C1C4B55` ⇒ **第 1、3 轮相同、第 2 轮不同**。

**诊断链（四步，逐步排除）**：
1. `PflTestKit.Case.HasFailure` **只算 `Kind.Invariant` / `Kind.Value`** ⇒ 「未过 4 条」= **1 条实质（指纹）+ 3 条 UNCHECKED 登记**，
   而判据总数 7 也正好对上 ⇒ **框架与判据登记都正常**。
2. 铺场行 **192 行 / 64 个唯一值** ⇒ 同一半径在三轮里 `|localPos|`、`|localVel|` **逐字相同** ⇒ **初始状态一致**。
3. **算了一遍月球摄动**：三轮相隔 ~124 s ⇒ 月球相位差 0.0266° ⇒ 位置差 ~2.7e-5 m，
   而 double 在该量级的 ULP ≈ 9e-10 m ⇒ **差了四万个 ULP** ⇒ 若真是「环境随时刻变」，**三轮应当全不同**。
   与「1==3」矛盾 ⇒ **环境假设被自己的数字否掉**。
4. 读码定音：圆轨组走 `GetCircularPositionAtTick`，位置 `= f(physicsTick − circularStartTick)`（**相对铺场纪元**），
   且根行星的 `GetCentralBodyOffset` 恒零；又 `needField = !IsCircularOrbit || HasOrbitKeeping` 对圆轨为假 ⇒ **不跑引力场**
   ⇒ **圆轨组与环境（月球）不耦合** ⇒ **三轮本该逐位相同**。
   那「第 2 轮不同」就只剩一个解释：**步数不同**。而本状态机每轮跨 `SettleTicks(4) + RunTicks(60) + 1 = 65` tick —— **奇数**；
   物理步每 2 tick 一拍 ⇒ **相位逐轮翻转** ⇒ 交替轮次步数差一步 ⇒ **正是 `1==3 ≠ 2` 的形状**。

**修法（三处）**：
- **按物理步计数**（观察 `GetPhysicsTick()` 的变化），并**在越界当拍**取指纹（不留到下一拍）；
- **计数基准放到「铺场当拍」**——第一版把基准放在「铺场后又等 4 tick」之后，**等于把奇偶问题从推进段挪到等待段**，仍然错；
  这一条是**核 `GetCircularPositionAtTick` 的纪元语义时顺带发现的**（位置相对 `circularStartTick`，所以基准必须与它同源）；
- **新增自检判据「三轮物理步数逐轮相同」**，并把每轮步数与取指纹时的物理时刻**记进读数** ⇒ 下次从日志即可诊断。

**这一节自身的意义**：「红字先怀疑仪器」这条纪律**这次真的救了一次**——若直接把它当生产 bug，会去翻 R1/R5，而它们本来就没问题。

### 14.6 因此新增一条纪律（**补 §14.4**）

**每一条统一轴都必须引用"我实际读过的行"。** 只凭代理摘要/转述写下的条目，**必须标注"未亲自核实"**，
并且在动手前先核 —— U-11 就是这么错的。当前状态：**U-1/U-3/U-6/U-7/U-8/U-9 我逐条核过关键行；U-2 已亲验（原写 3 处，实为 **2 处**，1 处是转述误读 —— 见 §14.5b）；U-4/U-12 已于本节核实。**

## §15 极致性能重定义（**用户 2026-09-26：「我不介意过度工程，我追求的是极致的性能，因为我不知道玩家会放多少 Group 下去」**）

> ⇒ 这一句**推翻了本计划的一个前提**：§0.4 与 §6 里那条「缩批条件」写的是
> 「若第 0 波读数显示诊断段 < 1% 且从无阶梯尖峰，B 波降级……」，判据是**当前读数**。
> **当前规模下测出来的占比，对"未知 N"没有意义。** ⇒ **缩批条件撤回**，判据换成"**随 N 的斜率**"。

### 15.1 判据替换（从"当前占比"到"随 N 的增长"）

| | 旧判据（作废） | **新判据** |
|---|---|---|
| 衡量什么 | `[步耗时]` 里某段的**当前占比** | **每群每步的成本斜率** · **复杂度阶** · **并行覆盖比例** · **每群每步分配字节** |
| 什么时候算做完 | 占比 < 1% | **在目标 N 上每群每步成本有上界、且不随 N 上升**（即处于线性段而非平方段） |
| 允许做什么 | 只做"当前能测出收益"的 | **允许做"当前收益为零但消除悬崖"的**（用户已授权过度工程） |

> ⚠ **仍然不许**：为了让斜率好看而改数值/降频（如 P26 的节拍退回）、或放宽判据把问题藏起来（§14.2）。

### 15.2 🔴 新发现：**并行体内的竞态**（**正确性，不是性能；只在 ≥32 组时暴露**）

`Parallel.For` 的下限是 `PARALLEL_PHYSICS_MIN_GROUPS = 32`（`SpaceGameComp.cs:44`）——
**下面四条全部只在这个门槛之上才会发生**，所以当前规模下**从未暴露过**。这正是"未知 N"会踩的雷。

| # | 位置 | 问题 | 为什么危险 |
|---|---|---|---|
| **R1** | `CelestialBodyManager.cs:169` `systemMembersCache[rootId] = members;` | 普通 `Dictionary` **写**，从并行体内可达（`ComputeGroupPhysics → ComputeGroupFieldAccelJerk → CollectSystemSources → GetSystemMembers`）；冷缓存（`EnsureInitialized` 会 `Clear()`，`:86`）下多个工作线程并发插入 | **本库自己的文档已经把结论写死了**：`BodySampleCache.cs:23-25` —— "并发写 `Dictionary` 不只是撕裂值的问题，还会**丢更新、破坏内部桶链**"。⇒ **不是慢，是可能损坏** |
| **R2** | `PerfProbe.cs:244-277` `SliceBuffer` 写 `sliceBufferByGroup`/`sliceGroupByBuffer` 两个无同步字典（调用点 `:1584`） | 探针开启 + ≥32 组即并发写 | 同上。**并且这两个字典全库没有一处 `Remove`** ⇒ 每个出现过的 group id 永久占一项（探针会话内的单调泄漏） |
| **R3** | `SpaceGameComp.cs:2016` 声明 / **`:1304` 在并行体内写** `private static double BurnDiagNextTick` | **静态字段的读-改-写**在并行体内 | 后果两件：① 一步内多个在燃烧的群可能**同时**跑那台重仪器；② **写序不确定 ⇒ 物理步内行为不确定**。⇒ 违反本库"确定性"这条底线 |
| **R4** | `:1406` `:1410` `:1426` `:1479` `:1524` `:1762` `:1791` `:1802` 的 `Log.Message` | **在工作线程上调 RimWorld/Unity API** | 同一文件**已经有正确范式**：先把文本装进 `GroupPhysicsResult`、主线程再打（见 `:1717-1726`、`:2297-2311`）。**`[燃烧·诊断]` 那一块是唯一的例外** |
| **R5** | `:1947-1948` 调 `GetBodyWorldOffset`/`GetBodyWorldVelOffset`，而它们内部（`:4702`/`:4712`）各自 `Current.Game?.GetComponent<CelestialBodyManager>()` | **工作线程调 RimWorld API + 手里有引用却去查组件表**：`ComputeGroupPhysics` 的签名**本来就收 `celestialMgr`**（`:1288`） | 详见 §17.2。**本批最便宜的一条** |

**→ R1–R4 详细治法见 §16；R5 与候选清单见 §17**（含每条的机制、为什么安全、判据、风险）。**R1–R4 单列一组，优先级高于本批所有性能条目**——它们不是"慢"，是"可能损坏 / 可能不确定"。
**判据**：① R1 在并行区**之前**预暖（每个根各调一次 `GetSystemMembers`）或换 `ConcurrentDictionary`；
② R2 或删探针字典、或改主线程汇总；③ R3 改主线程写或改成 `[ThreadStatic]`；④ R4 照已有范式搬到主线程。
**共同验收**：`PerfProbe` 的既有不变量（影子校验无红字）+ 闸门全绿 + **≥32 组场景下反复跑无异常**。

### 15.3 规模悬崖榜（**实测 file:line；按"先崩"排序**）

| # | 悬崖 | 增长式 | 位置 | 备注 |
|---|---|---|---|---|
| **1** | **每帧渲染**：每个 part 一次 `Graphics.DrawMesh`，**乘的是帧率不是 30 Hz** | `S × (E + N_part) × fps` | `PFView:881` → `:911`/`:920`/`:938`/`:978`；`:943`→`GetMainThrustWorldAxis`（又一次 E 遍历） | 100 组 ×10 实体 ×2 part = **2000 DrawMesh/帧** @60fps |
| **2** | **导弹对豁免球筛** ⇒ 最密的情形恰恰没有便宜拒绝；每对再付 `E_x×E_y` + 一次 `new List<int>` | `Σ_cells C(n,2) × E²` | `CombatManager.cs:816` + `:844-849`（豁免）+ `:2289/:2300` | 同格 32 枚 = 496 对/步；100 枚 = **4950 对/步 ×30/s** |
| **3** | `activeProjectiles.Remove(proj)` **在 P 循环内** | 单步 k 死 ⇒ `k·P` 移位 ⇒ 最坏 `O(P²)` | `CombatManager.cs:532`（循环 `:343`） | 齐射集体到期/被摧毁时最坏 |
| **4** | **`GetComponent` 线性扫描**：每步每群 **6 次**，PFView 每帧每群 1 次 | `6S/步 + S/帧` | `:4702` `:4712` `:384` `:4765` `:4678`；`PFView:497` | ⚠ `:4765`/`:4678` 在**几何早退之前**就扫了 |
| **5** | **装箱枚举器**：`GetEntityIds()` 返回 `IReadOnlyCollection<int>` ⇒ 每个 `foreach` 装箱 `HashSet<int>.Enumerator`（~40 B） | 每群每步 3–6 次（**其中 3 次在并行体内**） | `SpaceEntityGroup.cs:521` + `:1966` `:1982` `:5064` `:937`；`AutonomousVehicleManager:727/902/919`；`CombatManager:594/2289/2300` | **一处类型改动消灭一整类** |
| **6** | `SyncAllShipsToGrid` 每步每群走**全部实体** | `S × E /步` | `CombatManager.cs:286` → `:308` → `CombatGrid.cs:251` | 圆轨组每步都算"动过"（tick 变了） |
| **7** | **每导弹每步 2–3 次目标名单遍历**（`GroupRadius` 无 per-tick 缓存） | `2–3 × M × E_target` | `AutonomousVehicleManager:513/551/653/727/919` | 32 弹 ×50 实体 ⇒ ~4800 次/步 |
| **8** | 每帧分配 | `fps` | `SVM:194`（每帧 `new HashSet<int>`）· `:641`（每帧 `List<Vector3>`）· `:326/:333`（每条机动 `ConvertAll`×2） | 世界图开着就无条件产生 |
| **9** | `TickDifferenceSync` | **`T²` / 每图 / 每真实 tick（60 Hz）** | `CompPropellantTank.cs:123-155` | = 台账第 9 条，仍在 |
| **10** | **Fast 档 ×8 放大 + 采样缓存每子步失配** | 非圆轨组 ×8 ×B，且**每子步 cache miss** | `:1909-1914` + `BodySampleCache.cs:71-79`（单槽 / 天体） | 子步各用不同 tick ⇒ 8 次 `new Sample`/群/步 |

**负面结论（省得瞎找）**：**没有"为单个组扫描所有组"的 O(S²)**——代理逐条追了 `ComputeGroupPhysics` 与结果应用循环的**全部** callee，
没有一个遍历 `groups`/`GetAllGroups()`。所以每步物理本身是 **O(S·E)**，不是 O(S²)。**平方项全在碰撞对与储罐同步那两处。**

### 15.4 Amdahl：**瓶颈是那 5 个串行 O(S) 遍历，不是并行积分器**

物理步不是"一个并行阶段"，是 **5 个串行 O(S) 遍历 + 1 个并行体**：

| 阶段 | 位置 | 并行？ |
|---|---|---|
| ① 冲量应用 | `:2128` | ❌ |
| ② 重建 `movableGroups` | `:2182` | ❌（**可以改成增量维护**） |
| ③ **`ComputeGroupPhysics`** | `:2208` | ✅（≥32 组） |
| ④ 结果应用（燃烧记账 / `UpdateGroupOrbit` / 碰撞检查） | `:2219-2435` | ❌ **最大的串行块** |
| ⑤ 机动执行（意图重解 / 预对准 / 点火） | `:2485` | ❌ |
| ⑥ 交会引导 | `:2983`→`:3202` | ❌（**19.2 ms 尖峰就出在这里**，本库有 `[交会引导·耗时]` 探针为证） |

⇒ 随 N 增长，**并行份额被稀释**，收益递减。**对"未知 N"，第 ④⑤⑥ 段的每群常数才是决定性的。**

### 15.5 新条目（续 P 编号；按"斜率"排序，不按当前 µs）

| 编号 | 做什么 | 判据 | 为什么排这里 |
|---|---|---|---|
| **P45** | **`GetEntityIds()` 返回具体类型**（`HashSet<int>` 或缓存的 `int[]`），消灭装箱 | ~25 处热循环的分配归零；**并行体内分配归零**（台账第 22 条"并行区零分配原则"） | **一处改动、零语义变化、收益随 N·E 线性** —— 全批最便宜的一笔 |
| **P46** | `BodySampleCache` 改按 **(body, 子步)** 或把 `CollectSystemSources` 提到子步循环外 | Fast 档下 `new Sample` 从 `S×8×B` 降到 `S×B` 以下 | 同时治"慢"与"费"，且只影响 Fast 档 |
| **P47** | `GetComponent` 缓存（用现成的 `GameComponentRef<T>`）；并把 `:4765`/`:4678` 移到几何早退**之后** | `[性能探针]` 的 `CompRefHit` 计数上升；每群每步组件扫描 6→0 | 纯常数，但乘 S×30/秒，且是**主线程**上并行吃不掉的部分 |
| **P48** | `activeProjectiles.Remove` ⇒ **swap-remove / 标记-压缩** | 最坏 `O(P²)` → `O(P)` | 归零一个平方项，不动语义（外层已倒序遍历） |
| **P49** | 导弹对快筛换**段-球**（= 台账第 21 条；其触发条件现已视为满足） | 同格 M 枚的 `E_x×E_y` 段测次数大幅下降 | 归零同格导弹对的平方项 |
| **P50** | 每导弹每步 2–3 次目标名单遍历 ⇒ per-tick 缓存（`GroupRadius`/存活数） | `2–3 × M × E_target` → `M × E_target` 或更低 | 乘 M，弹雨直接放大 |
| **P51** | `TickDifferenceSync` 的 `O(T²)`（= 台账第 9 条，唯一"需要维护注册/销毁失效状态"的那条） | 单图大储罐数下不再平方 | 60 Hz 真实 tick，且 T 是玩家可建的 |
| **P52** | 每帧分配清单（`SVM:194/641/326/333` · `PFView`） | `[帧耗时]` 同场景对照 + 分配归零 | 世界图开着就无条件产生 |
| **P53** | **串行阶段**：④⑤⑥ 的每群常数（至少先把 ⑥ 引导里的重复求解按 §3-B/D 去重） | 在目标 N 下第 ④⑤⑥ 段每群成本有上界 | **Amdahl 决定项**；先做零风险的"去重"部分，不动降频 |
| **P54** | `movableGroups` 改**增量维护**，不再每步重建 | 每步 O(S_all) 的重建消失，只剩遍历 | 纯去重；与 P26 无冲突（不动节拍） |

### 15.6 由此**撤回/修正**的旧条目

| 旧条 | 原判 | 现判 |
|---|---|---|
| §0.4 / §6 的**缩批条件** | 读数小就缩到 P28+P26 | ❌ **撤回**（判据换成 §15.1） |
| 台账第 20 条②③（巡航轻量化 / 编队不解离） | 「需玩法拍板」 | **登记不动，但理由换成**：它们改玩法语义，**不是性能技术问题**；且第 20 条的"每枚导弹进所有 per-group 系统清单"这条常数问题，**已由 P45/P47/P50 从侧面削掉** |
| 台账第 23 条（Fast ×8，仅记录） | 「仅记录，不动」 | 保留"不动"，但**新增 P46** 专门治它的缓存失配（不改 ×8 本身） |
| §2.3「本批目标不是救卡顿」 | 以此为据缩小范围 | **修正**：对"未知 N"，**headroom 本身就是目标**（用户 2026-09-26 裁定） |

---

## §16 多核：怎么治（**用户 2026-09-26：「你的意思是我们的多核优化有问题？详细看看怎么治」**）

### 16.1 先定性：**架构是对的，漏的是"写面"**

并行区的**骨架没问题**，而且是有意设计的：`物理并行区只按索引写 physicsResultsScratch（组数与顺序步内稳定）`（`SpaceGameComp.cs:47`）·
`result.ActiveSlices = activeSlices`（`:1823`，主线程同一步内消费）· "累加冲量、主线程统一应用"（`:1826-1827`、`:2175-2177`）。
**唯一的硬跨核串行点是探针**（见 16.3），**没有 `lock`**。

出问题的只有一件事：**三类"不该在并行区里发生的写"漏了进去**。所以治法不是重写并行，而是：

> **把并行区的"写面"穷举出来，并让每一次写只允许落在三种合法形态之一：**
> **A 只写本迭代独占的**（`physicsResults[i]`、`group.*`）——已经在做；
> **B 预暖/预建**（把"第一次会写"变成"进并行区之前已经写好"）；
> **C 搬出并行区**（写变成"装进结果、主线程提交"）。

顺带一条**正面样本**（值得当范式引用）：`BodySampleCache` 是**故意**设计成并发安全的——不可变 `Sample` + 单次引用赋值，
`BodySampleCache.cs:10-26` 连历史撕裂事故都写在注释里。**新代码要写共享状态就照它写。**

### 16.2 逐条治法

#### R1 `systemMembersCache` 的字典写（**正确性**）

- **现状（我读过）**：`private Dictionary<int, List<CelestialBodyDef>> systemMembersCache`（`:18`）；`GetSystemMembers` 在 `:152` 读、**`:169` 写**；清在 `:86`（`EnsureInitialized`）。它从并行体内可达（`ComputeGroupPhysics → ComputeGroupFieldAccelJerk → CollectSystemSources → GetSystemMembers`）。
- **治法 = 形态 B（预暖）**：在并行分发（`:2201` / `:2208`）**之前**，对 movableGroups 里**每个不同的 `CelestialBodyId`** 各调一次 `celestialMgr.GetSystemMembers(id)`。
  **成本 O(不同根数)**（1–2 次），此后全程命中。
- **加固（防下一条）**：`GetSystemMembers` 加**开发构建断言**——若"当前在并行区内"且缓存未命中 ⇒ 报错。
  ⚠ "当前在并行区内"**必须用 `[ThreadStatic]` 标记**（在并行体首尾置位），**不能用 `static bool`（那本身就是竞态）**。
- **判据**：≥32 组场景反复跑，`GetSystemMembers` 的 miss 计数（加探针）在并行区内为 **0**；闸门全绿。
- **风险**：极低。唯一注意：预暖要在**同一 tick**上做（tick 变了缓存键不变——键是 rootId，不含 tick ⇒ 无此问题）。

#### R2 `PerfProbe.SliceBuffer` 的字典写（**只在探针开启时发生**）

- **现状（我读过）**：`sliceBufferByGroup` / `sliceGroupByBuffer` 两个普通 `Dictionary`（`:89`/`:94`），写在 `:253/262/275`，调用点是 `SpaceGameComp.cs:1584`（**并行体内**，门 = `if (PerfProbe.Enabled)`）。
- **⚠ 更正代理的一处错**：它说"全库无 `Remove` ⇒ 无界泄漏"——**不成立**：`Reset()` 里 `sliceBufferByGroup.Clear(); sliceGroupByBuffer.Clear();`（`:771-772`）。所以是"随会话内出现过的 group id 数增长、`Reset()` 时归零"，**不是无界泄漏**。
- **治法 = 形态 C，而且可以做得更省**：这个探针要检验的是**"每组独占一个 scratch 且身份恒定"**——**这件事根本不需要在多线程里做**。
  ⇒ 改成：**分发前**（主线程）扫一遍记 `(groupId → scratch 引用)`，**并行区结束后**再扫一遍比对。零竞态、零并行区分配，还少了并行区的字典开销。
- **判据**：`Mismatch("切片缓冲", …)` 与 `SliceBufferShared` 计数为 0；`[性能探针]` 汇总里该行为 0。

#### R3 + R4 诊断静态 + 工作线程日志（**一处结构性移动同时治两条**）

- **现状（我读过）**：`private static double BurnDiagNextTick`（`:2016`）在**并行体内被读-改-写**（`:1302` 读、`:1304` 写；另有主线程 `:2892`）；
  **并行体内有 8 处 `Log.Message`**：`:1406` `:1410` `:1426` `:1479` `:1524` `:1762` `:1791` `:1802`。
- **治法 = 把整个 `[燃烧·诊断]` 块（`:1302-1433`）搬出并行体**，放到**主线程结果应用循环**（`:2219`）里、在**该组结果被应用之前**。
- **⭐ 采样点为什么能保持（这条不搞清楚就会破坏一个用两轮实测换来的口径）**：
  并行体算的是**结果**，组的字段在应用循环之前**仍是本步开始时的状态** ⇒ 在应用循环内、**先跑诊断再应用该组结果** ⇒ 采到的仍是"本步累加之前"的状态 ⇒ **与现状同口径**。
  （`SpaceGameComp.cs:1320-1323` 那条"诊断在本步累加**之前**采样 ⇒ 模型也只积到上一步末（elapsed − 一步）"的注释，就是这条口径的来源；改完要把注释一并搬到新位置。）
- **附带收益**：静态节流变成单线程读写（无竞态、无不确定性）；8 处日志全部回到主线程（`Log.Message` 的正确用法本文件已有范式：`:1717-1726`、`:2297-2311` "装进结果、主线程打"）；
  重仪器（`TryToOrbitView` + 400 步 RK4）从并行区移到串行区——**但它 10 秒一次、有上界**，而且 P28 还会把它默认关掉。
- **判据**：`git grep -n "Log\." 在 `1288-1960` 区间内**归零**；≥32 组场景反复跑无异常、日志无乱序；`[燃烧·诊断]` 的读数与改前**逐字一致**（同场景对照）。

#### 那个 `Interlocked`（**不是竞态，但随 N 线性放大争用**）

- **现状（我读过，且代码注释自证）**：`PerfProbe.GravityClockEnd` 里 `Interlocked.Add(ref GravityTicksTotal, dt)` + `Interlocked.Increment(ref GravitySegments)`（`PerfProbe.cs:634-639`），
  调用点 `SpaceGameComp.cs:1211/1216/1223`，`bool timing = timeSegment;`，而两个物理步调用点都传 `timeSegment: true`（`:1862`、`:1912`）⇒ **常驻**。
  **代码注释自己写着**：*"★ 2026-09-20：引力场段计时改为**常驻**……成本 = 每组每子步两次 `Stopwatch` 读（纳秒级；**组数是个位数**）"*。
  ⇒ **它的成本论证建立在"组数是个位数"上**，而那正是用户 2026-09-26 推翻的假设。Fast 档下 = 2 × 8 = **每组每步 16 次原子 RMW**，全落在**同两行长**。
- **治法（仍是形态 A，因为结果数组每迭代独占）**：给 `GroupPhysicsResult`（已是 struct 数组，每迭代独占 `physicsResults[i]`）加两个字段
  `fieldTicks` / `fieldSegments`；并行体内只写 **自己那一格**（无 `Interlocked`、无共享行）；**主线程在应用循环里一次归并**进全局。
  ⇒ 争用归零，**读数口径不变**。
- **判据**：同场景同机器下 `[步耗时]` 的引力场段读数与旧值一致；**≥32 组时该段不再随组数上升**。

### 16.3 并行纪律：把"写面"从注释变成可检查的东西

现在并行区的规矩散在三处注释里（`:47`、`:1089-1098`、`:1826-1827`）。治法：

1. **一张显式清单**（并行区**允许**的写，只此三类）：① `physicsResults[i]`（含新加的计时段）② 本迭代持有的 `group.*` ③ 本迭代持有的 scratch（`gravityScratchByIndex[i]`、`group.thrustSliceScratch`）。
2. **`#if DEBUG` 并行区守卫**：进并行体前把 `[ThreadStatic] inRegion = true`，出后置 false；
   在**所有已知的共享写路径**（`GetSystemMembers` 的写、`PerfProbe` 的字典写、任何 `Log.`）里断言 `!inRegion`。
   ⇒ **下一条漏进来的共享写会在开发构建里当场炸**，而不是靠人记得。
   ⚠ 这就是 §10.3「让编译器守规矩」在并发上的对应物；用 `[ThreadStatic]`（**不能**用 `static bool`）。
3. **把台账第 22 条"并行区零分配原则"扩写成"并行区零分配 + 零共享写"**（原文只说了分配；R1/R2/R3 都是"零共享写"的违例）。

### 16.4 Amdahl：扩展并行覆盖的顺序（**先零风险，后结构**）

| 顺序 | 阶段 | 怎么并 | 风险 |
|---|---|---|---|
| **0** | ⑥ 交会引导的**去重**（P37/P38/P39/P40） | 不并行——那些是**逐位可证的去重**，直接削 19.2 ms 尖峰 | 极低。**先做这个**，它可能让"要不要并行引导"这个问题消失 |
| **1** | ④ 结果应用里的**碰撞检测** | 检测并行、**事件串行**（`Messages.Message` 只在主线程发） | 低 |
| **2** | ④ 的**燃烧记账**（`ConsumeGroupPropellant` 等群局部） | 群局部 ⇒ 可并；汇总量走"每迭代一格 + 主线程归并" | 中 |
| **3** | ⑤ 机动执行 | 群局部；但含 `Log`/`messages`/`TimeScaleManager.QueueCommand` ⇒ 需同样改造 | 中 |
| **4** | ④ 的**网格提交**（`planetGrids`） | **保持串行**（它是共享结构） | — |

🔴 **确定性红线（不许越）**：一切并行化必须是"**只写本迭代独占的，主线程按固定顺序提交**"。
**绝对不许并行归约浮点和**——归约顺序不定 ⇒ 结果不定 ⇒ 本库"同场景同机器前后对比"的整套验收方法当场失效。
同理，**不许**为了并行把 `GetEntityIds()` 改成每步快照 `int[]`（那是用每步分配换并行安全，把 P45 的收益吃掉）。

### 16.5 本轮核实里我改正的两处（**代理的说法不是全对**）

| 项 | 代理说 | **我核实后** |
|---|---|---|
| R2 的字典 | "全库无 `Remove` ⇒ 无界泄漏" | ❌ **不成立**：`Reset()` 里 `Clear()`（`PerfProbe.cs:771-772`）。真实性质 = "随会话内出现过的 group id 数增长、`Reset()` 归零" |
| `GravityClockEnd` 是否无条件 | "无条件常驻（`timeSegment: true`）" | ✅ **成立，而且比它说的更硬**——我一开始看 `bool timing = timeSegment;` 以为有门，**代码注释自己写明是常驻的，理由就是"组数是个位数"**（`:1207-1209`）。**是注释自证**，不是推断 |

### 16.6 明确不做（**这些是"把问题藏起来"，不是治**）

1. **用 `[ThreadStatic]` 去修共享缓存**（那是让每个线程各写一份、读到的还是错的）——`[ThreadStatic]` 只许当**守卫标记**用。
2. **给 `systemMembersCache` 套一把锁**——锁在并行区里是新的争用点；能预暖就不要锁。
3. **并行归约浮点和**（见 16.4 红线）。
4. **为了并行安全而引入每步分配**（快照数组、每迭代新建容器）。
5. **把 `Log.Message` 改成"主线程排空一个并发队列"就完事**——那只是把乱序和开销换个地方；
   正确形态是**装进已有的 `GroupPhysicsResult`**（本文件已有两个范式）。

---

## §17 还能塞哪些多核（**用户 2026-09-26：「看看有没有别的可以塞多核优化的」**）

### 17.1 准入判据（对每个候选逐条机械套用）

合格 ⇔ **① 纯 CPU 计算** 且 **② 只读快照，或只写本迭代独占的存储**。
**不合格**：任何 Unity / RimWorld API（`Log` · `Messages` · `Graphics.*` · `GL.*` · `Mesh` · `Find.*` · `Current.Game.*` · `UnityEngine.Random`）·
任何共享结构的写（`groups` / `entities` 注册表 · `planetGrids` / `CombatGrid` · `TimeScaleManager` 命令队列 · `Find.LetterStack`）。

**归约规则**：任何聚合**只许是"按索引序的严格 min/max 折叠"**（逐位可复现），
**绝不许浮点和归约**——顺序不定 ⇒ 结果不定 ⇒ 本库"同场景对比 / 逐位不变"的整套验收当场失效。

### 17.2 🔴 新增 **R5**：并行区内那两处 `GetComponent`（**引用其实已经在手上**）

- **位置（我读过）**：`SpaceGameComp.cs:1947-1948` 调 `GetBodyWorldOffset` / `GetBodyWorldVelOffset`，
  而这两个（`:4702` / `:4712`）内部各自 `Current.Game?.GetComponent<CelestialBodyManager>()`。
- **⭐ 比代理报的更干净**：`ComputeGroupPhysics` 的**签名本来就收 `CelestialBodyManager celestialMgr`**（`:1288`）
  ⇒ 这不是"缺一个引用"，是**手里有引用却去查组件表**。
- **双重代价**：① 工作线程调 RimWorld API（与 R4 同族）② 每群每步 2 次组件表线性扫描（还要乘 2，见 §16.2 的 R1 那条）
- **治法**：把那两个 helper 加一个 `CelestialBodyManager` 形参（或就地内联）。**本批最便宜的一条。**
- **判据**：`git grep -n "GetComponent<CelestialBodyManager>" 在 `1288-1960` 区间内归零；`CompRefHit` 计数上升。

### 17.3 🔴 并行化的**前置**：`Gooding.Solve` 改静态字段（挡住一切"并行调 Lambert"）

- **位置（我读过）**：`public static long DebugTlambCalls`（`:34`）· `DebugSeriesCapHits`（`:36`）· `public static int DebugMaxSeriesIter`（`:38`）；
  写点 `:315` `DebugTlambCalls++` · `:371`/`:438` `if (iter > DebugMaxSeriesIter) DebugMaxSeriesIter = iter;` · `:374`/`:441` `DebugSeriesCapHits++`。
- **性质**：**非原子自增 + 读-比-写取最大** ⇒ 一旦有工作线程调 `Gooding.Solve` 就是丢更新 / 撕裂。
- **影响面**：`RendezvousCore.PlanRecovery`（360 格 `Gooding` 网格）**只有先修它才能并行**；
  而这文件在 `Base/`（是我们的，**F1 不覆盖**），且注释说明它无 Verse 依赖（连进 `Pure.Tests`）⇒ `Interlocked` / `[ThreadStatic]` 都能用。
- **治法**：计数器改 `Interlocked.Increment`；最大值用 CAS 或 `[ThreadStatic]` 分线程收集、由 `PerfProbe` 汇总时归并（`PerfProbe.cs:703-705` 已有读取点）。
- **判据**：`DebugSeriesCapHits` 恒 0（既有判据）；`DebugTlambCalls` 与单线程跑同场景**相等**（改成原子后必须还是这个数）。

### 17.4 候选短榜（按"是否削尖峰 / 是否随 N 增长 / 独立性 / 是否要前置"排）

| # | 候选 | 位置 | 增长式 / 量 | 独立性 | 归约 | 为什么排这里 |
|---|---|---|---|---|---|---|
| **1** | **`TwoImpulseTransfer` 的 12 个多起点种子** | `TwoImpulseTransfer.cs:257-268`（种子 `:249`/`:252`） | 12 × 60 sweeps × ≤6 evals = **≤4320 次 Lambert**，**实测 5.4–8.3 ms** | ✅ 完全独立（种子只共享只读 `Args`；`x`/`s` 每次 `CompassSearch` 新分配） | 种子序严格 min | **全库最大的纯 CPU 块**，而且它就是那个尖峰；**不需要 `Gooding` 前置**（只用 `Izzo`/`Shepperd`，两者零静态）。⚠ 目标函数里的 `try/catch` **必须留在工作体内**（跑出去会变 `AggregateException` 改控制流） |
| **2** | **把三处「每组各算一次」的规划调用并成一个并行相位** | `MakePlan` `SpaceGameComp.cs:3842` · 点火相位扫描 `:2703` · `PlanRecovery` `:3011` | 每群 0.5–21 ms；k 个群同时重规划 ⇒ **Σ(k) 现在串行** | ✅ 跨群独立（要改成"快照 → 并行算 → 串行提交"，模板已存在：`:2201-2211` 的 `GroupPhysicsResult[]`） | 每组独立结果，按群序提交 | **对"未知 N"这一条最值**：k 个同时重规划从 Σ(k) 变 ≈max。**它直接削掉那个实测 19.2 ms 的引导尖峰** |
| **3** | `BurnArc` 的 **7 档点火相位扫描** | `SpaceGameComp.cs:2703-2713` | 7 × 400 步 RK4 = **1–2 ms / 机动**（台账 P27） | ✅ 7 个独立完整预测 | 按 `sh` 升序严格 min（今天就已是"先到先得"） | 被 #2 覆盖，但可单独先做。⚠ **`BurnArc.Predict` 那 400 步本身是顺序 IVP，不可并行** |
| **4** | **`ChangeOrbitalElement` 的 180 方向 θ 粗扫** | `ChangeOrbitalElement.cs:173-182`（`THETA_STEPS=180` `:50`） | 180 × ~35 次要素求值 ≈ **6300 次** | ✅ 180 个方向独立（`probe` 每次只读拷贝）；⚠ 其后的 `BrentMin` 细化**顺序**（它喂粗扫 argmin） | 按 i 严格 min | 喂 `PlanPhasingOrbit` 级与全部 `Operation*` UI 规划 |
| **5** | `RendezvousCore.PlanRecovery` 的 **360 格** Lambert 网格 | `RendezvousCore.cs:163-209` | 24 wait × 15 tof = **360 格**，每格 1 `Gooding` + ≤2 `IsOrbitSafe` | ✅ 格独立 | `wi` 主序严格 min（今天 `:199` 就是严格 min 折叠） | **必须先做 §17.3**；60 s 节流 ⇒ 是尖峰不是持续 |
| **6** | **批量化 `RebuildCombatCache` 的引力采样** | `SpaceGameComp.cs:4319-4345` | 战斗模式下每真实 tick（≤60/s），每群每 2 s 一次完整引力场 | ✅ 纯，但需**每索引一份 scratch**（`gravityScratchMain` `:1103` 是主线程专用，不能借） | 无（每组 `CombatCache` 独立，串行赋值） | 持续成本，随 N 增长 |
| **7** | 轨道折线**延迟批算** + 绘制批量化 | `SVM:244-267`（已 memo 化）· `PFView:1135-1145` | 每帧 × 组数 | 点生成纯；**`GL`/`DrawMesh` 必须主线程** | 无（双缓冲发布） | ⚠ **真正的每帧成本是 180 次 `DrawMesh`，不是数学**（§17.5）；这条只在「要画 N 条轨道」时才有意义 |
| **8** | 传感器 / 接触矩阵（**尚未实现**） | `Base/Game/SensorCore.cs` · `ContactCore.cs` | 未来 `观测者 × 目标` 的 O(N²) | ✅ 每格 `IsVisible(signal, dist, tech, jam)` 纯 | 按观测者分区（每观测者独占自己的 `Contact` 存储） | **登记**：EW 的感知层还没落地（`ConstellationGameComp:58` "零 Tick" 是刻意的）⇒ **让第一版就生而可并行**，别事后改 |

### 17.5 看着能并行、但**必须串行**的（附理由）

| 必须串行 | 位置 | 为什么 |
|---|---|---|
| **绘制**（`DrawOrbitPath` / `DrawOrbitMarker` / `DrawManeuverNode` / `DrawGroupIcon` / `GenerateParticles` / `PFView` 的 `GL.*`） | `SVM:591-608, 722-844` · `PFView:1116-1146` | Unity 渲染 API 只能主线程；**且它是每帧的主成本**（≤180 次 `DrawMesh`/帧）⇒ 该做的是**批绘制**（一个程序化 mesh / 实例化），不是塞线程 |
| **`CheckShipCollisions` 的碰撞消解** | `CombatManager.cs:799-1010` | **顺序相关**：解一对会改 a 的位置 ⇒ 使所有含 a 的其他对失效。并行化**会改变物理结果**，不只是速度。⚠ 注意 `:824-827` 的 `destroyedMissiles` 延迟处理就是为此存在的 |
| `SyncAllShipsToGrid` | `CombatManager.cs:277-330` | 写共享索引 |
| `ResolveEntityContacts` / `CreateWarheadProjectile` / `DissociateVolley` / `ExplodeMissile*` / `DestroyGroup` | 各处 | 改**实体/组注册表**（全库最共享的可变结构） |
| `TickAttack`（整段） | `AutonomousVehicleManager.cs:476` | **`UnityEngine.Random.Range`（`:529`）** + 注册表写 + `Log` ⇒ 整段串行；只有它的**纯制导步**（`MissileGuidanceCore.ComputeStep`，零循环纯结构体）可分离 |
| `RendezvousLadder.MakePlan` 的**九级级联** | `RendezvousLadder.cs:148-359` | **首个适用者胜 + 早退**，第 k 级只因前 k−1 级为假才跑 ⇒ **没有独立工作可分**。要并的是它的**调用方**（= #2），不是它自己 |
| `NextClosestApproachTime` 的外层 8 次 | `OrbitView.cs:340-356` | 嵌套细化（每次围着上次 argmin 重开区间）；内层 20 点 ≈10–20 µs，**低于任何有用的并行粒度** ⇒ 就地并行得不偿失 |
| `BurnArc.Predict` 的 400 步 | `BurnArc.cs:149-153` | 严格顺序 IVP（第 i+1 步吃第 i 步的状态） |
| `TwoImpulseTransfer.NextManeuver` 的外层重试（`maxiter=50`） | `:335-343` | `dtguess` 在累加 ⇒ 只并**内层 12 个种子** |
| `RendezvousPlanner.ComputeTransfer` / `AutoSweepTransfer` | `RendezvousPlanner.cs:285-569` | 写实例字段 · **每格 2 次 `Log.Message`（881 格 ≈ 1760 次文件日志！）** · `GetComponent` · `Find.LetterStack`。⚠ 它是**UI 卡顿**（`forcePause` 窗口）不是 tick 尖峰；真要治，先做成纯函数再并，并且**日志改成只打选中的那一格** |
| `CompPropellantTank.TickDifferenceSync` | `:114-158` | 改 `storedMass`。**但它的 `O(T²)` 是真的** ⇒ 见 §17.6 |

### 17.6 ⭐ 这几条**不要塞线程**——结构改动更优（Amdahl：先削串行）

代理自己给出的结论，我同意并提拔为本节最重要的一条：**下面这些是"随 N 增长的持续成本"，而它们用结构改动解决比用线程好**（线程只是把常数除以核数，结构改动把**阶**降下来）：

| 项 | 现状 | 改成 | 效果 |
|---|---|---|---|
| **`CollectSystemSources` 每群每步重建** | `CelestialBodyManager.cs:180-206`；每个群的 `GravityScratch.all` 重建一次 | **按 `(system, tick)` 缓存一份**（源列表是该二元组的纯函数） | **消灭 `N_group × N_body` 的工作**，且**不需要线程** |
| `CompPropellantTank.TickDifferenceSync` 的 `O(T²)` | `:132-156` 每 tick 重新推导每个推进剂的成员分组 | **按推进剂分组一次**（版本号失效）⇒ `O(T)` | 60 Hz 真实 tick，T 是玩家可建的 |
| `CombatGrid` 全量清扫（每 600 tick 一次扫**全部**格子） | `CombatGrid.cs:556-575` | **摊到 600 tick 里**（每 tick 扫 1/600 的系） | 把一次 0.1 ms 的尖峰摊平；比并行化一个 0.1 ms 的活更值 |
| `GetAllBodies` 一族每帧 `ToList()` | `CelestialBodyManager.cs:120-171, 272-282` | 初始化时缓存（`systemMembersCache` 已是范式） | 消每帧 GC（= 计划 P32） |

### 17.7 统一调度策略：`ThreadSafety/` 是空的（**本库已经预留了这个位置**）

- **事实（我核过）**：`Source/PioneerFramework/ThreadSafety/` **存在且 0 文件**。⇒ 这里就是统一调度的家。
- **为什么必须统一而不是各写各的**：候选的单项成本横跨**三个数量级**——`Separation` 级 ~50–100 ns · 一次 Lambert ~1.5 µs · 一条 400 步 RK4 链 ~2.5 µs。
  现有那个 `PARALLEL_PHYSICS_MIN_GROUPS = 32`（`:44`）**只看条数**，于是在两端都错：32 个 100 ns 的项，派发比省下的还贵；而 12 个 1.5 µs 的项（TwoImpulse 种子批）**是该并的**。
  ⇒ 判据必须是 **`(条数, 单项成本估计)`**，不是条数。
- **建议落三个原语 + 一条守卫**（放 `ThreadSafety/`）：
  1. `For<TResult>(count, body, results)` + 一个 `ShouldParallelize(count, costPerItem)` —— **串行回退走同一段循环体**（串行路径就是参考实现，不产生第二份实现，符合本库"唯一权威"）
  2. `MinIndex(...)` —— 按索引序的严格 min，**唯一允许的聚合器**
  3. `Snapshot/Commit` 约定（或模板）
  4. **DEBUG 并行区守卫**（= §16.3 第 2 条）：worker 体内碰 `Log`/`Current.Game`/`groups`/网格 ⇒ 当场断言失败
- **同时集中一条规则**："**worker 体内禁止 `GetComponent`**，引用一律提前取好传进去"——`ComputeGroupPhysics` 手里已有 `celestialMgr` 却去查表（R5），就是这条规则缺失的实证。

### 17.8 明确不许

1. **浮点和归约**（见 §17.1）。
2. **为了并行把 `GetEntityIds()` 改成每步快照数组**（吃掉 P45 的收益）。
3. **并行化顺序相关的碰撞消解**（会改物理结果，不是提速问题——§17.5）。
4. **给"低于并行粒度"的东西上线程**（`NextClosestApproachTime` 的 160 次 `Separation`、`GetCircularOrbitPointsUnity` 的 180 次 sin/cos）。
5. **把 `Log.Message` 换成并发队列排空**（只把乱序与开销换地方；正确形态是装进已有结果结构）。

---

## §18 显卡能不能加速轨道机动自动规划（**用户 2026-09-26 提问；本节是讨论，不是施工单**）

### 18.1 本库已经就"GPU"裁定过一次，但对象不同

- **已有裁定（感知层，§1.8[O]）**：**拒用 GPU**，理由 = 规模差 2–3 个数量级 · readback 架构性 stall · 必须写两套 · 不确定性 · shader 不可测 · 全库零先例。
- **机动规划与感知层的差别**：感知层是每周期一次的小矩阵；**规划是"一次几百~几千个独立评估"** ⇒ 并行形状**确实比感知层好**。所以值得单独算一遍，不能直接搬那条裁定。
- **本轮核实的两条事实**：① **GPU compute 零先例**——全库 `ComputeShader` 0 处、`.compute` 文件 0 个；② **但渲染侧 shader 管线有先例**（`tools/PFViewShaderBundle/` 自带构建与断言脚本 + `PFViewMaskOutlineRenderer.cs`）⇒ "加 shader"这件事在工程上不是从零，"用 GPU 做通用计算"才是从零。

### 18.2 先算工作量（这一节基本就决定了答案）

| 规划入口 | 并行元素数 | 单元素内容 |
|---|---|---|
| `TwoImpulseTransfer` 多起点 | **12 个种子**（`TwoImpulseTransfer.cs:257-268`） | 每个 = 一次 `CompassSearch`（≤60 sweeps × ≤6 evals） |
| `ChangeOrbitalElement` θ 粗扫 | **180 个方向**（`:173-182`） | 每个 ≈35 次要素求值 |
| `PlanRecovery` 网格 | **360 格**（`RendezvousCore.cs:163-209`） | 每格 1 次 `Gooding`（≤200 级数 + 12 步 Householder） |
| 点火相位扫描 | **7 档**（`SpaceGameComp.cs:2703`） | 每档 400 步 RK4 |
| **合计** | **10¹ ~ 10³ 个元素**，总算术量约 **2–3 × 10⁷ double flops**；单核**实测 5.4–8.3 ms** | |

**GPU 值得用的门槛**（经验值）：**≥10⁵ 个"均匀"工作项**，且**每次派发的活 ≥1 ms**。
⇒ 我们**两个条件都不满足**：元素数是 10¹–10³（差 2–3 个数量级），而且下面 18.3 说明它们**天生不均匀**。

### 18.3 五条硬障碍（前三条是决定性的）

1. **🔴 数据相关的收敛循环 = GPU 最坏的形态。**
   `Shepperd`（外层 `for i < imax=50` + 内层 `while (gcf != gold)`）· `Izzo`（≤35 轮 Householder + 收敛判据）· `Gooding`（≤200 级数）。
   **每个元素迭代到收敛为止** ⇒ 一个 warp 里的线程各自跑不同轮数，**分支发散把吞吐优势吃掉**。
   GPU 擅长"每个元素做同样的常数工作量"，最不擅长"每个元素各自迭代到收敛"。
2. **🔴 双精度。** 全库（含移植的 `V3`/`DVector3`）是 **double**。消费级卡的 **FP64 常常只有 FP32 的 1/32 ~ 1/64**。
   ⇒ 就算把 2–3×10⁷ flops 交给 GPU，实际吞吐可能**低于 8 个 CPU 核**。
   （要换 float 才快——而那会改数值，正是本计划全局禁止的那件事。）
3. **🔴 确定性。** 本库整套验收方法是"**逐位不变 / 同场景同机器前后对比 / 影子校验 / 确定性构建**"（§4.1 腿一）。
   GPU 的归约顺序不定、且**随厂商与驱动变化** ⇒ **这些仪器全部失效**。规划器会从"最可测的模块"变成"唯一没法测的模块"。
4. **readback 延迟**（次要）：同步读回要 stall；异步则至少 1 帧。规划是 30 s 节流、每次一调 ⇒ **1 帧延迟其实可以接受**。
   ⚠ 所以**这条不是主要障碍**——我在上一版里把它当主因是错的；真正拦住的是第 1–3 条。
5. **必须写两套 + 不可测**：kernel 无法单步、无法打日志；而两个纯测试工程是**无 Unity 的 headless**（本库有 `ViewFrame.cs:96-105` 的 ECall→`SecurityException` 先例）
   ⇒ 规划器会**失去全部测试覆盖**。而规划器恰恰是本库测试最密的模块（33 用例仿真 · `RendezvousLadderTests` · `TwoImpulseTransferTests` · `A4_CostProbe`）。
   ⇒ 违反本库"**唯一权威**"（第二份实现）与"**可判定判据**"两条纪律。

### 18.4 唯一诚实的 GPU 形状（如果将来真要）

**满足"≥10⁵ 均匀元素 + 单精度可接受 + 允许不确定 + 异步消费"四项的，只有这两类：**

1. **密集多起点网格**：把 `(t, dt)` 铺成 10⁴–10⁶ 格，每格一次 Lambert，**只回传 argmin**（单标量结果，无逐元素 readback）。
   ⚠ **但那是换算法**（现在是 12 种子的模式搜索），而且台账**已实测否掉过一次同类捷径**：*"闭式 τ 再在窗口上求解" = **11.88 ms vs 直接 5.55 ms***。
   ⇒ 要动必须先证明"换算法后答案不变或更好"，不是"换个硬件跑同一套"。
2. **出发窗口热图（porkchop 式）**：给 UI 显示"什么时候出发便宜"。这是**规划辅助的可视化**，**不改规划器**，而且它的输出本来就是给人看的、不需要逐位可复现。**这是本库唯一"GPU 天然合适"的规划相关形状。**

### 18.5 ⭐ 如果真要用显卡，正确目标是**渲染侧**（数字支持，且已有先例）

- **事实（我核过）**：`DrawOrbitPath`（`SpaceGroupVisualManager.cs:724-738`）**每个点一次 `Graphics.DrawMesh`**（`:736`）；
  采样数被夹在 `[36,180]` ⇒ **一条轨道线每帧最多 180 次 draw call**；`:378`/`:760`/`:839` 是同一形态的逐标记绘制。
- ⇒ **本库每帧真正贵的是 draw call，不是数学**（§17.5 已判）。而 draw call 的替代方案（**一个程序化 mesh / 实例化 / GPU 端顶点生成**）
  正是 GPU 天然擅长的形状：**均匀 per-vertex、无分支、单次提交、无需 readback、不参与确定性判据**。
- **而且本库有基础设施先例**：`tools/PFViewShaderBundle/`（构建 + 两个断言脚本）+ `PFViewMaskOutlineRenderer`。
  ⇒ 这条路的"从零"程度远低于 compute。
- **判据**：`[帧耗时]`（µs 口径）同场景前后对照 + draw call 计数（现在 ≤180/轨道/帧）。

### 18.6 结论

| 问题 | 答案 |
|---|---|
| 机动自动规划能用显卡加速吗？ | **不能，不建议。** 元素数差 2–3 个数量级 · 数据相关收敛（分歧） · 双精度（消费卡 FP64 1/32–1/64） · **确定性验收全废** · 必须写两套且失去测试覆盖 |
| 那该怎么做？ | **CPU 并行那几个 10¹–10³ 的独立项**（§17.4 #1–#5），再叠加 §17.6 的**结构降阶**。零风险、保住全部验收仪器、8 核约 8×，且**不需新硬件假设** |
| GPU 值得投在哪？ | **渲染侧的批绘制**（§18.5）——那是"乘帧率"的成本，形状对、有先例、不碰确定性 |
| 可复用的判据 | GPU 值得用 ⇔ **≥10⁵ 均匀工作项 · 单精度可接受 · 允许不确定 · 异步消费**。**规划器四项全不满足；本库物理/规划侧没有任何一处满足前三项。** |

---

## 附：一页速查

```
移植面：**可以改**（2026-09-26 用户裁定），按三档 —— T-A 语句级重写（上游用例仍全绿，鼓励）/
        T-B 加默认参数（需自建差分）/ T-C 改公式或约定（放弃 6179 条上游验收，不做）
  硬约束：保住"上游移植用例 6193 条仍全绿且条数不减"= T-A 档的唯一判据
  另冻结：K1 ODE/ 不接生产（活路径零执行 ⇒ 改它零收益）· K2 移植面只能 net48
  另沿用：P26 的刷新节拍不许退回去（台账明令）

第 0 波：记基线（闸门四数 + 步/帧/阶梯读数）+ **先拷一份 DLL**
A 波：**P36**（诊断行 5 占位符配 8 实参，"主推轴 vs 指令"从来没打印过 —— 1 行缺陷，先修）
      → **P28 落地 + P35**（关诊断块；诊断块内同一次传播被算 4 遍）
B 波：P44（ChangeOrbitalElement 用当前最优值剪枝，逐位可证、不依赖测量）
      → P38（霍曼/Lambert 链去掉 3–4 次重复传播 + 1 次重复 Lambert）→ P37（阶梯诊断循环白跑几百次 Shepperd）
      → P29 先量后改（Izzo 现在可以就地改了：提循环不变量 = T-A）→ P33 阶梯重试退避
C 波：P30（每帧 UI 记忆化，键 = groupId,pos,vel,tick）→ P26 落地 + N2（每步边界去重，**Parallel.For！**）
      → P41（168 B struct 加 `in` + 只加 `_hhat`/`_m0` 两个字段）→ P31（传播去 OrbitView 构造）
      → P32 + P42（每帧 LINQ 列表与前缀分配）
D 波：P39 · P40 · P43 · P34 · E3 · E4（微观与卫生，一次一条）
A2 波（平行，不依赖读数）：**§10 做减法** —— 立刻删零调用者；**把 16 个"游戏里从不执行"的文件从 mod 编译里摘掉**
      （仓库保留、两个测试工程本来各自独立重编整份 MJ ⇒ 验收照跑）；然后把 5 份"根行星是谁"收成 1 份
B2 波：**§10.3 让编译器守规矩** —— `OrbitMath.mu` 改非可选（**会当场列出所有漏传的点，其中一处是活缺陷：绕月轨道线用了地球 GM**）
      / 删掉 `OrbitMath` 的传播族（22 个调用点改调 `OrbitView`）/ `ViewFrame.RootPlanetId` 收口
**§15 极致性能（用户 2026-09-26）**：**缩批条件已撤回**；判据换成**随 N 的斜率**（不是当前占比）；**允许过度工程**
      ── **§17 还能塞哪些多核**：候选短榜 8 条（**最值 = 把三处「每组各算一次」的规划调用并成一个并行相位** ⇒ k 个同时重规划从 Σ(k) 变 ≈max，直接削 19.2 ms 引导尖峰；**最大纯 CPU 块 = `TwoImpulseTransfer` 的 12 个种子**，≤4320 次 Lambert、不需要前置）
      ⚠ §17.2 **新增 R5**：并行区内 `:1947-1948` 的两处 `GetComponent`——**引用本来就以形参 `celestialMgr` 拿在手上**（`:1288`）⇒ 最便宜的一条
      ⚠ §17.3 前置：**`Gooding.Solve` 改静态字段**（非原子自增 + 读-比-写取最大）⇒ 不修它，任何「并行调 Lambert」都是竞态
      ⭐ §17.6（最重要）：**`CollectSystemSources` 按 (system,tick) 缓存 · `TickDifferenceSync` O(T²)→O(T) · `CombatGrid` 全量清扫摊到 600 tick** —— 这几条**别塞线程，改结构更优**
      ⭐ §17.7：**`ThreadSafety/` 目录已存在且是空的** ⇒ 统一调度放那里；判据必须是 `(条数, 单项成本)` 而不是条数（现有 32 的阈值两端都错）
      🔴 **§16 多核治法**（用户 2026-09-26）：架构对、**漏的是「写面」**；三类合法写 = A 只写本迭代独占 / B 预暖 / C 搬出并行区；
      逐条：R1 预暖 `systemMembersCache` · R2 把切片探针挪到并行区外做（**它本来就不需要在多线程里做**）· **R3+R4 一处移动同时治**（诊断块搬到主线程应用循环**顶部** ⇒ 采样点不变）· `Interlocked` 改按索引累加 + 主线程归并（**它的注释自己写着「组数是个位数」**）
      纪律：显式写面清单 + **`#if DEBUG` 并行区守卫（`[ThreadStatic]` 标记 + 断言）** ⇒ 下一条漏进来的共享写当场炸
      ⚠ 红线：**不许并行归约浮点和**（归约顺序不定 ⇒ 本库整套「同场景对比」验收失效）
      🔴 **§15.2 新发现 4 条并行体内竞态（正确性，只在 ≥32 组时暴露）**：`systemMembersCache` 字典写（本库自己的文档说这能**破坏桶链**）· `PerfProbe` 两个无同步字典 · **`BurnDiagNextTick` 静态读-改-写（⇒ 物理步行为不确定）** · 工作线程 `Log.Message` ⇒ **优先级高于本批所有性能条目**
      悬崖榜（§15.3）：每帧 DrawMesh 乘帧率 · 导弹对豁免球筛的 `E²` · `Remove` 的 `O(P²)` · `GetComponent`×6/群/步 · 装箱枚举器 · …
      Amdahl（§15.4）：**瓶颈是 5 个串行 O(S) 遍历**（结果应用 / 机动执行 / 交会引导，19.2 ms 尖峰就在引导里），不是并行积分器
      新条目 **P45–P54**（按斜率排）：P45 最便宜（一处类型改动消灭一整类装箱）
**§18 显卡能不能加速机动规划（讨论）**：**不能** —— 元素数 10¹–10³（差 2–3 个数量级）· **数据相关收敛循环 = 最坏的分歧形态**（`Shepperd` 内层 `while (gcf != gold)` / `Izzo` 35 轮 / `Gooding` ≤200 级数）· **全库 double 而消费卡 FP64 常为 FP32 的 1/32–1/64** · **GPU 归约不定序 ⇒ 本库「逐位不变/同场景对比」整套仪器失效** · 必须写两套且两个 headless 测试工程覆盖不到规划器
      ⚠ 更正：**readback 延迟不是主因**（30 s 节流、1 帧延迟可接受）；主因是前面三条
      ⭐ **GPU 该投在渲染侧**：`DrawOrbitPath` **每点一次 `DrawMesh`**（`SVM:736`，≤180 次/轨道/帧）⇒ 程序化 mesh / 实例化才是对的形状，且**本库有 shader 管线先例**（`tools/PFViewShaderBundle/`）。⚠ 全库 `ComputeShader` **0 处**、`.compute` **0 个**
      📌 可复用判据：GPU 值得用 ⇔ **≥10⁵ 均匀工作项 · 单精度可接受 · 允许不确定 · 异步消费**；本库物理/规划侧**无一满足前三项**
**收敛判据（§14）：「完美统一」= 12 条统一轴（**U-11 已撤回**）除 U-13 外全绿**；现在只剩 **U-4 方位方向（未解决，关系已核实）** 一条真正的缺口；**U-12 时钟基准已核实**（`ManeuverPlanner.cs:139` 是漏改的第三处）
      ⚠ **U-11 已撤回**：两个尺度属**两个独立窗口各自的缩放**（PFView 自备相机 + 自备 SceneLayer，且 PFView 里 `UnitsPerMeter` 出现 0 次）⇒ **不是债**；只留下 `GetOrbitPathUnity` 把世界刻度漏进 PFView 逼它往返一次（~24 m float 量化，视觉不可见）
      ⚠ **§14.6 新纪律**：每条统一轴必须引用「我实际读过的行」；只凭转述的条目必须标「未亲自核实」——U-11 就是这么错的
      两条纪律：**不许新增灰色地带**（要么做完、要么判定不做带理由）· **判据必须机械可查**（grep 到零 / 编译器报错）
      ⚠ **§14.3 改判：F1/F2/F6–F12 从「不做」改成「做」**（它们不是偏离，是 U-7 意义上的统一；付实测+回撤+标注）
S1/S2/S3 波（**本轮主线，目标是消除歧义不是性能**）：§11 三阶段 —— 命名（一个系一个名字、禁用 World/Unity/Local）
      → 封边界（换系降 private，生产只留两个口，**删掉 ToV3/ToD 这两个「不做换系」的诱饵**）
      → 类型承载系（**要动很多，已授权**；完成前不许开新特性）
      ⚠ **§11.4：C-1（隐式转换）与 Stage 3 互斥 ⇒ 已撤回 C-1**
**P1–P5 波（用户 2026-09-26 裁定，第一优先）：坐标系统一到 +Y** —— 选 +Y 因为它让 RimWorld 边界**零转换**（选 +z 要在 tile/渲染永远转）
      17 个 +z 位点里 12 个是干净换元；**4 处要小心**，最险的是 `Astro.cs:707-760` 春分点块（裸换 `[2]→[1]` **能编译、数看着对、实际错**：`Ω=0,i=30°` 给 `lan=π` 而非 `0`）⇒ 用 **501 条种子往返**当金丝雀
      🔴 **不许碰 `V3.up/down/left/right/forward/back`**（那是 NED 船体约定，不是世界极轴；且今天与 `zaxis`/`northpole` 同值，盲替换会静默改错）
      测试成本实测：极轴相关 ~300 条 / 11 文件，其中 ~57 条换**输入字面量**、**0 条**需重推期望值；≈4400 标量 + 2500 传播种子一个字不改
      → 翻完 `GameWorldToAdapter` **变恒等**，41 处转换消失 → **再做 §12 类型统一（那时它变简单了）**
      ⚠ **翻转解决不了方位方向差**（移植面「东」在宿主是「西」）⇒ `λ=90°−θ` 与 `180°−i` 两个换算**仍需要**（§13.5）
**U1–U4 波（用户 2026-09-26 裁定）：`V3` 与 `DVector3` 统一** —— 保住上游 6193 全绿的做法 = ① 把**我们的**世界轴常量改名 `worldUp/…`（49 处）② 采用 **`V3` 的语义与常量值**（4 个分歧成员让上游赢）
      ③ 删 `V3.cs` + 一个 `global using V3 = DVector3`（`MechJebLibTest` LangVersion 8→12，测试源码不动）
      ④ 62 个 `ToV3`/`ToD` 调用点自然消失
      ⚠ 连带：§11.3 Stage 3 改成「每个系一个薄 struct 包同一个 `DVector3`」（适配层不再用 `V3`）
F1 波：§11.6 把 `implicit operator Vector3(DVector3)` 改成 `explicit` ⇒ 编译器自己列出 L 桶 58 处 + 44 处 cast + 2 处静默窄化
      → 然后按序：`PlannedManeuver` 三个 float Δv 改 `double`（**精度在计划时就被砍掉**）
      → 装米的 `Vector3` 字段改 `DVector3`（含 `RayExitAabb` 的 float↔double 往返）→ 删死的 float 副本
      → 渲染侧收成一个具名漏斗（`ViewFrame` / `MapCoordMapper`）→ `rotation` 状态改 `DQuaternion`（每物理步截断 float）
      ⚠ **§11.7：把 `V3` 收编成 `DVector3` 已量过并否决**（6 个方向常量正交 + 名字删不掉 + 4 个成员必须重定义 ⇒ T-C、零收益）
      ⇒ `V3` 的正确处置 = **关在边界里**（= 本库 2026-09-18 既有裁定 = 上面的 S2）
E 波（独立批，不是性能）：§9 转换最小化（C-1 已撤，只留 §9.2 两个口 + §9.3 T-A） —— C-1 隐式转换 / GameFrameStateAtUT / Gooding 换 V3 / §9.3 T-A 档改移植面

只登记不动：E1 两个 Lambert 并存 · E2 四份霍曼时长 · E5 BurnArcCompensation 归档
          · F1 period 用 _sma · F2 四处要素收敛 · F3 装箱 · F5–F12（Math.Pow/SinCos/平方比较…**全都会改末位**）

⚠ **本轮纠正记忆一条**：旧自制交会律里，**"远场连续律 + 5%Cw 终端 + `CwRendezvousCore`"确实死了（只被 Pure.Tests 用）**，
  但**底下的旧 Lambert 路径是活的**——"近距离接近"是正常玩家按钮，`Gooding`/`RendezvousCore.PlanRecovery`/`ApplyGuidanceCorrection` **运行时可达**。
  ⇒ **不许因为"那个东西不能用了"去删 `Gooding`**。

另一条线（§8，不属本批）：手性**已结清不是问题**（V3/DVector3 同右手系；GameWorldToAdapter det=+1）
  · 真混乱 = 一个类型扛三个系 / 同一规则写多份 / 同一个系 4–6 个名字 / *World* 与 *Unity* 各两三种意思
  · 已付账：12 万 km 锚点（且自检与实现同错 ⇒ 判 PASS）· 太阳项 800 m/s²（被"曝光窗口短"掩盖）· 第 9/10 次仪器事故
  · 新发现：N1 AN/DN 标记缺一次 AdapterToGameWorld（三条证据核实；**不动轴 = X ⇒ 共面轨或节点在 ±X 时才看不出来**）
    · N2 偏移规则第二份拷贝（并进 P26）· N3 四处未核实疑点

每条必带：逐位差分（离线）+ test-all 闸门 + 同场景同机器前后读数
停止判据：诊断段 0 或 <1% · [阶梯·耗时] 无 >2ms 行或有已知上限 · [帧耗时·GUI] 不高于基线
```


---

## English Translation

> ⚠ **This document has been downgraded to "evidence and derivation." The sole executable surface = repo root `Final-Plan-20260926.md`.**
> **All subsequent new conclusions must only be written into that file**; this document is only referenced and no longer receives new entries (to prevent "two statements for the same thing" = two authorities).
> The value preserved in this document: the original reasoning for every "why this judgment was made," plus **the reasons for all retracted/revised items** (to prevent them from being proposed again).

# MJ Port Integration Optimization Plan (P26/P28 Landing + P29–P34)

- Date: 2026-09-26
- Status: **Draft plan, work not started** (this file is the implementation basis, not a design discussion log)
- Attribution: **Continuation of `Performance-Optimization-Todo-20260909.md`**. That file remains the **sole ledger** for performance;
  this file expands and sequences its `新增挂账（2026-09-19）` section, **numbering continues from the ledger without starting a separate series** (this repo enforces the hard discipline of "one concept, one authority")
- Upstream references: `ThirdParty/MechJebLib/README.md` (verbatim invariant) · `Handoff-20260922-MJ-Port-Remaining-Work.md` (current state and completed items) · `奇思妙想台账-20260917.md` (historical measured numbers)

---

## §0 One-Page Entry

### 0.1 Current State in One Sentence

**The ported MJ library core is not the cost center — the seams are.** The MJ code on the live game execution path consists entirely of pure structs and pure functions with zero allocations;
what actually costs time are three things: ① an **observation instrument that can be turned off** (the burn diagnostics block, already logged as P28 in the ledger as "should be toggleable long-term") running permanently in production;
② planning spikes (`MakePlan` ≤4320 Lambert solves, including "throwing/catching an exception on every infeasible sample");
③ the host adapter layer **computing what it already has a second time** (rebuilding `OrbitView` on every call, querying `GetComponent` on every call, propagating twice in the same frame).

⇒ The goal of this batch in one sentence: **change the "body" so it stops doing duplicate work on the ported organ, without touching a single character of the organ itself.**

> 📌 **Two other tracks are outside this batch**:
> ① **Representation-layer consistency** (confusion across types / coordinate frames / frame-conversion sites) — **the handedness half is already closed and is not a problem**;
> however, "one type carrying multiple frames, multiple implementations of the same conversion pair" genuinely exists **and has already caused incidents**, and this audit **caught a new suspected live defect**.
> See **§8** (strictly separated from the performance batch; the only intersection is N2 merged into P26).
> ② **Conversion minimization** (user ruled on 2026-09-26: "**if necessary, the ported MJ may be modified** so there are as few conversions as possible between MJ and PFL") —
> the conclusion is: **the most expensive conversion (polar axis +Y↔+z) is not worth eliminating** (eliminating it forfeits 6179 upstream acceptance tests);
> what should be done is "make that single conversion impossible to miss" + eliminate three cheap ones. See **§9**.

### 0.2 Port Surface Rules (**Rewritten after 2026-09-26 user ruling: modifiable, but tiered**)

**User's exact words**: "**If necessary, we can modify the ported MJ portions so that there are as few conversions as possible between the ported MJ and our PFL.**"
⇒ The previous "verbatim invariant = not a single character may be changed" **is voided**. (That invariant was originally a guardrail we wrote ourselves into `ThirdParty/MechJebLib/README.md`,
not an upstream requirement; its **real value** is — **those 6179 upstream tests are our strongest verification asset**. So the new rules are tiered by "how much verification cost a change incurs.")

| Tier | Allowed Change Form | Upstream Tests | Criterion |
|---|---|---|---|
| **T-A ✅ Encouraged** | **Statement-level rewrites, formulas and evaluation order unchanged**: hoist loop invariants, extract local variables, compute the same subexpression only once, add `[MethodImpl(AggressiveInlining)]` | **Still all green** ⇒ **verification asset intact** | Bit-exact diff (§4.1) + ported test count does not decrease |
| **T-B ⚠ Case-by-case ruling** | **Add optional parameters, default value = upstream behavior** (e.g., parameterize "polar axis", default `+z`) | Still all green, but **the path taken by the host is not covered by upstream** | Requires **self-built** diff: host path vs upstream path (default args) compared bit-for-bit |
| **T-C ❌ Do not do** | **Change formula / change convention / change default tolerance / change iteration cap** (e.g., change MJ's `+z` polar axis to `+Y`) | **Red** ⇒ **asset invalidated** | Must build an entire replacement verification suite. **Not worth it** — see §9.2 |

**Two other things remain unchanged** (no conflict with this ruling; they are **architectural** rulings, not "protecting upstream"):
- **K1**: `ODE/` is the numerical reference for the acceptance layer and **must not be wired into physics steps or planning paths**; the production propagation authority remains `NBodyIntegrator.ThirdOrderTaylorStep`.
  This batch **does not add a second propagation chain**.
- **K2**: The port surface **can only compile on net48** (`Angles.cs` only passes because net48 lacks `Math.Asinh`); do not link it into net8 projects.

> ⚠ **The boundary of T-A must be clear**: `Math.Pow(x,2.0) → x*x` **does not count as T-A** — whether `pow` special-cases `y=2.0` is not a CLR/CRT guarantee,
> and the target runtime is Unity/Mono's libm ⇒ belongs to **pending measurement** (§3-F). Same for `x*x*x` replacing `Pow(x,3.0)`.
> **The only provable one is `Statics.Powi(x,3)`** (square-and-multiply order = `(x*x)*x`, same associativity as C#).

> ⚠ **The existing ledger ruling on P26 also remains in force** (`Performance-Optimization-Todo-20260909.md` final section, verbatim):
> "**P26 is time bought for correctness** (direction quantization eats 1% of invariants and multiples of e), **do not revert the cadence just to save it** ✗ —
> if you really want to save it, change it to '**recompute only when direction change exceeds a threshold**' (preserves correctness, lowers frequency), not reverting to a fixed cadence."
> ⇒ This batch's handling of P26 **is only allowed to "make each call cheaper" and must not touch the refresh cadence**; "recompute on threshold" is the ledger-specified form, and if done must be a separate item without carrying a second mechanism.

### 0.3 Three Categories of Changes (the sole classification axis of this batch; following the two existing rulings `follow MJ first, put innovation last` + `do not lose a working backbone polishing small spots`)

| Category | Definition | Default Action | Hard Requirement |
|---|---|---|---|
| **Fix** | Do the same math, but less work; or make the code do what it already claims to do | **Do** | Must be able to state "why it is bit-exact" or "why it only stopped reading what wasn't read" |
| **Integrate** | Eliminate **two authorities** of "one copy from us, one copy from MJ" | Do, but **rule item by item** | Zero-out criterion = `git grep` on the named deletion returns **zero call sites** (J2 / V1) |
| **Deviation** | Changes numerical results (even just the last bit), or changes structural choices | **Do not do** | Doing it requires **measured numbers + rollback point + in-place annotation**; if "worked before, broken now" ⇒ **revert the deviation first and restore the backbone** |

**90% of this batch is "Fix".** Deviation items are collected in §3-F and **all default to do-not-do**, recorded only so the next session does not have to rediscover them.

### 0.4 Scheduling (full table in §6; skeleton only here)

```
Wave 0   Record baseline (§1.1 gate 4 numbers + §4.3 readings) + copy old DLL first   ← instrument first
Wave A   P36 (1-line defect, fix first) → P28 landing + P35                            ← turn off the always-on production observer
Wave B   P44 → P38 → P37 → P29 → P33                                                   ← shave planning spikes (P44/P38 bit-exact provable, independent of measurement)
Wave C   P30 → P26 landing (incl. N2) → P41 → P31 → P32 + P42                          ← per-frame / per-physics-step boundary dedup
Wave D   P39 · P40 · P43 · P34 · E3 · E4                                               ← micro & hygiene, one item at a time
Wave E   §9 Conversion minimization (**separate batch, not performance**)
Logged   E1/E2/E5 · Group F
```

> ⚠ **Scope-cut condition (written here upfront so we don't realize halfway through we shouldn't do it)**:
> Existing measurements in §2.3 already show that at 1x, **physics steps cannot in order of magnitude cause "constant lag"** (0.01% wall clock).
> Therefore, this batch's justification is not "fix lag," but three other things: ① eliminate wasted work ② shave cross-frame spikes ③ **truly integrate the port surface with the host layer**.
> ⇒ If Wave 0 readings show **the diagnostics segment share < 1% and the same scenario never produces a `[阶梯·耗时]` spike**,
> **downgrade Wave B to "only do P44 + P38"** (those two are bit-exact provable and independent of readings), and return the rest to logged status.
> **"Measured and found not worth doing" is a legitimate conclusion of this batch**, better than "reaching Wave D before noticing the numbers didn't move."

### 0.5 Stop Criteria (decidable thresholds for "optimization is enough," not "feels fast enough")

Same origin as the existing ledger criteria (`Performance-Optimization-Todo-20260909.md` P26 criterion line: "share of 'sensing/diagnostics + burn-direction refresh' in physics-step wall clock < 1%";
all three in `视野与电子战实施计划-20260915.md:853`):

1. **Observation/diagnostics wall clock = 0, or merged into segmented timing with share < 1%** (directly satisfied once P28 lands);
2. **`[阶梯·耗时]` no longer shows rows > 2 ms in the fixed scenario**, or those rows have a **known per-call cap + retry throttling** (P29/P33);
3. **`[帧耗时·GUI]` in the "PlanEditor + ManeuverPlanner both open" scenario is no higher than baseline** (P30).

⚠ **The enabling condition for these three is "segmented timing exists"** — without segmented timing you cannot measure, and the criterion lies.
⚠ **Where the criterion measures must match where the cost actually lives** (a failure mode already logged in this repo, written in the ledger P26 section).

---

## §1 Current State and Frozen Constraints

### 1.1 Check These Numbers Before Starting

| Item | Value | Source |
|---|---|---|
| HEAD | `0f41681` (handoff doc commit; working tree clean) | `git log` |
| Gate | **0 errors / 544 warnings = baseline / pure 231 / integration 119 / port 6193 / deterministic byte-identical** | `Handoff-20260922-MJ-Port-Remaining-Work.md` pause-point table (2026-09-24, commit `86b1e79`) |
| Port surface | **35 files** (use `find ThirdParty/MechJebLib -name '*.cs'` as truth, do not reuse old counts) | Same README |
| Upstream reference | `D:\tmp\MechJeb2` @ dev `c5a6d8f` | README |
| One-click gate | `powershell -ExecutionPolicy Bypass -File tools/test-all.ps1` (9 steps, exit code 0 = all green) | `tools/` |

**First thing on start = re-run the gate yourself and record these four numbers.** Warning count drifts with commits; using someone else's old number as baseline is a recurring failure mode in this repo.

### 1.2 ⚠ Measurement Prerequisite: What Runs in the Game Must Be Release

`1.6/Assemblies/*.dll` is **only updated on Release builds** (`tools/rebuild-dll.ps1`),
and `Check.Finite/PositiveFinite/NonZeroFinite` are `[Conditional("DEBUG")]` —
**under Debug builds they are live on every single `Astro`/`Angles`/`Simple` call**.

⇒ Measuring "is calling MJ cheap" on a Debug build measures the cost of **debug checks**, not MJ.
**Before measuring, must run**: `tools/rebuild-dll.ps1` (Release) → `tools/Deploy-LiteToGame.ps1` → verify the **DLL build timestamp** on the panel to self-prove the tested code is running.

### 1.3 ⚠ Turn Off Verbose Logging Before Measuring

When `[导弹制导]`/`[碰撞详细]`/`[碰撞枚举]` are enabled, a single session hits 385KB, making readings and snapshots hard to compare.

### 1.4 ⚠ Existing Unrelated Debt on the Base: In-Game Regression Not Done

The ledger states explicitly: "⚠️ **In-game regression not done**: items 1, 4, 15, 16 touched combat/propulsion semantics…"
⇒ All before/after comparisons in this batch sit on this base ⇒ **step 0's "baseline" must state whether it includes this old debt**.
If step 0 measures behavior that differs from expectations, **first confirm whether it was caused by this old debt**; do not blame it on this batch, and do not fix it in passing
(that is another track; mixing it in turns into "patching over old patches with new ones").

---

## §2 Cost Map (**Read This Table Before Deciding What to Do**)

### 2.1 Negative Conclusion: The MJ Library Core Is Not the Cost (Save Time Guessing)

File-by-file audit conclusion for `ThirdParty/MechJebLib/` (35 files / 8666 lines):

| Conclusion | Evidence |
|---|---|
| **Zero allocations** on live path | `using System.Linq` across entire lib = **0 occurrences**; `new double[]` only in pool factories and two zero-caller dump helpers; `new List<>` only inside ODE IVP/DenseOutput instances (unreachable on live path) |
| **Boxing = 0** | No struct→`object` conversions inside lib; `Vec.Enumerator` is a struct |
| Only a small subset actually runs | Host live call surface: `Astro` · `Shepperd` · `Angles` · `Statics` · `Maneuvers/Simple` · `Izzo` (**1 call site**) · `BrentRoot`/`BrentMin` (only when user clicks "change element") · `V3/M3/Q3` |
| ODE / `Vec` / `VecOps` / `ObjectPool` / `Dual` / `Farnocchia` / `Bisection` / `Newton` | **Zero execution on game path** (used only by `Source/MechJebLibTest/`). Static initializers run only on first touch, and the live path never touches `Vec` |
| `DenseOutput` / `DenseNode` / `Event` / `IInterpolant` | **Executed by nobody** (upstream event API carries its own TODO, zero callers in repo) |

> ⇒ **Those ~1600 lines of `ODE/`, plus `Vec/VecOps/ObjectPool`, are "documented zero-cost blocks," not optimization targets.**
> **K1** + the port surface rules (§0.2) together seal this road shut. **Do not touch them, and do not delete them.**

> ⚠ **The table above is a static-audit conclusion from "reading code," not measured.** Its job is to **narrow the search space**, not issue a final verdict.
> If step 0 readings contradict it (e.g., turning off the diagnostics block barely moves `[步耗时]`), **trust the readings** and redo attribution —
> "right conclusion, wrong basis" has happened more than once in this repo, and that is more dangerous than having no conclusion.

### 2.2 Where the Cost Lives (Sorted by "Wall Clock per Second")

| Tier | Location | Frequency | Per-Call Cost | Eliminable? |
|---|---|---|---|---|
| **T1-a** | Burn diagnostics block `SpaceGameComp.cs:1302-1433` (**= ledger P28**) | **Every 10 physics seconds / per burning group** (1x ⇒ **6 Hz**; Fast ⇒ **~24 Hz**) | 1×`TryToOrbitView` + 1×`BurnArc.TryPredictPartial` (**≤400 RK4 steps** + 2 `Shepperd`) + 1×`Shepperd.Solve` + 4–5 iterative solves + several `string.Format` + **3×`Log.Message`** (file I/O) | ✅ **Entire block toggleable** |
| **T1-b** | Rendezvous ladder replanning `SpaceGameComp.cs:3798-3843` | Gate = `ladderMinReplanSeconds`(30); on failure empty queue retries at gate rate ⇒ 1x **2/s**, Fast **tens/s** | Measured **0.5–21 ms** (co-orbital 15.6 ms; Δa=1100 km 5.7 ms where **5.55 ms is `TwoImpulseTransfer` pattern search**); in-game `[阶梯·耗时]` **4–16.9 ms** | ⚠ Can only reduce pressure, cannot eliminate (it's a feature) |
| **T1-c** | Per-frame UI: `Window_PlanEditor` · `ManeuverPlanner` · `ManeuverQueueWindow` | **Every GUI frame while window open** (`ManeuverPlanner` static accessors compute only when `ActivePlanner != null`) | 1×`TryToOrbitView` + `ov.period`; `ComputePredictedPositionUnity` ≤4 propagations (rebuilding `OrbitView` each time) + `PropagateLocalOrbit` 2 times; `BurnCalculator.Estimate` **allocates 2 `List`s per call** | ✅ All memoizable |
| **T2-a** | Per-physics-step boundary `SpaceGameComp.cs:1455` (**= ledger P26**) | **Every burning group, every physics step** (30 Hz) | `TryToOrbitView` = 3 component lookups + 3 dict lookups + `Math.Pow(massRatio,0.4)` + one element extraction; immediately followed by 1 `StateAtUT` (second `Shepperd`) | ✅ Boundary dedup (**values unchanged**) |
| **T2-b** | `OrbitMath.GetPositionAtTimeDelta`/`GetVelocityAtTimeDelta` (**22 call sites**) | Planning/rendezvous path + per frame (`ManeuverPlanner`) | **Wastefully builds an `OrbitView`** each time (21 doubles ≈168B, incl. `KeplerianFromStateVectors`: 2 `Atan2`+2 `Atan`+2 `Sqrt`+4 dot+2 cross, plus `NearCircularAngles` for near-circular) — just to call a `Shepperd` that **reads zero elements** | ✅ Eliminable (bit-exact provable) |
| **T2-c** | `CelestialBodyManager` LINQ list factories (`:120-142`, `:272-282`) | Per frame (`ViewFrame.BodySystemPosition` → `RootPlanetId` → `GetPlanets().Where().ToList()`, **2× per rendered body per frame**) | New `List` each time | ✅ Cacheable (invalidation point already exists) |
| **T3** | `OrbitView` computes the same propagation twice inside a single method (`:382` · `:302-308` · `:573-580` · `:505-514` · `:472-497`) | Respective call sites | Extra 1 `Shepperd.Solve` (or 3 `SafeAcos` + trig) per call | ✅ Extract local var (bit-exact) |
| Parked | `P27` ignition phase scan (**already in ledger, untouched in this batch**) | **Once per maneuver**, non-periodic | 7 bins × `BurnArc.TryPredict` (400 RK4 steps per bin) ≈ 1–2 ms | ❌ Ledger judges "unless maneuver count explodes (swarms), leave untouched" — **agreed, untouched** |

> ⚠ **Scale trigger condition (existing form in this repo for logging new items, copied verbatim)**: `T1-b` (ladder replanning) runs **per group**.
> N groups replanning in the same step ⇒ single-step spike ≈ N × 5–21 ms. **Only when "more than 1 group replanning in the same step" becomes normal**
> are P29/P33 truly mandatory; in single-ship scenarios it's just "an occasional dozen-or-so ms."
> ⇒ P29's criterion **must also print "how many `MakePlan` ran in the same step"**, otherwise single-group readings would be used to explain multi-group UX.

### 2.3 Already-Measured Numbers (**Cite with Source, Do Not Treat as Absolute Performance**)

- `[步耗时]` baseline: `平均=162~268 µs/步`, `最慢=19,238 µs（第109步 / t=1528）` (`奇思妙想台账-20260917.md:1384`)
- `[帧耗时]` baseline: `平均=0.07~0.10 ms/帧` (same `:1472`; **note: changed to µs scale on 2026-09-23**)
- **Key negative conclusion**: at 1x, physics steps run once every 2 s ⇒ `0.2 ms / 2000 ms = 0.01%` wall clock ⇒
  **"physics steps cannot in order of magnitude cause 'constant lag'"** (same `:1441-1445`) ⇒ **this batch's payoff target is not "fix lag," it is "eliminate wasted work + shave spikes"**
- `MakePlan` breakdown (50-run mean, co-orbital): closest-approach scan **0.45 ms** · phase angle **0.001 ms** · cost **0.000 ms** (`:1340`)
- Δa=1100 km: **5.7 ms, of which Hohmann solve is 5.55 ms (97%)** (`:1341`)
- A shortcut already disproven by measurement: **"closed-form τ then solve on window" 11.88 ms vs direct 5.55 ms** (`:1345`) — **do not revisit**

> ⚠ **Spikes do not reproduce across runs** (means reproduce, peaks do not): comparisons may only use **same scenario, same machine**, and must include `最慢 / 第N步 / t=`.

---

## §3 Todo Items

> Four fields per item: **Location / What / Fix / Criterion**. Any item marked "Fix" must answer "why the math did not change."

### Group A · Observation Instruments Left Hanging in Production (**Do This Group First**)

#### Step 0 (Fix · Instrument) Record Baseline
- **What to do**: re-run the gate per §1.1 and record the four numbers; record `[步耗时]` (mean/slowest+stepN/t) · `[帧耗时]` · `[帧耗时·GUI]` · `[阶梯·耗时]` per §4.3; **and copy the current DLL first** for isolated comparison (this repo has been bitten by "didn't save old DLL ⇒ before/after delta of the whole batch got mixed together")
- **Optional**: attach wall-clock timing to the diagnostics block (following existing `PerfProbe.StepClockStart/End(timeSegment:)` pattern, two `Stopwatch` reads).
  **Do this only if the whole-step reading in ㉖ is insufficient for attribution** — do not build instruments for attribution you don't need
- **Criterion**: baseline readings logged; this segment **does not enter PASS/FAIL** (observation items do not enter criteria, consistent with existing discipline)

#### P28 (Fix · Expected Largest Single Item) **Land: Put Burn Diagnostics Block Behind a Switch, Default Off**

- **Location**: `Base/Game/SpaceGameComp.cs:1302-1433`; gate = `group.HasActiveBurn` + `if (physicsTick >= BurnDiagNextTick)` (`BurnDiagNextTick = physicsTick + 10.0`)
- **Ledger text** (P28): "Burn-period diagnostics (every 10 s) | each entry includes one adapter-layer call + multiple `GetGroupMass`; **worthwhile during debugging, should be toggleable long-term** | same batch as P26"
- **Measured supplement (this audit)**: each run includes 1×`TryToOrbitView` + 1×`BurnArc.TryPredictPartial` (**`BurnArc.cs:34 Steps = 400`**, i.e., ≤400 RK4 steps + 2 `Shepperd`) + 5–7 `Shepperd` iterative solves + several `string.Format` + **3 `Log.Message`**.
  `calendarScale` 1x=1.0 / Fast=8.0 ⇒ **6 Hz at 1x, ~24 Hz at Fast** (per burning group)
- **Why the whole block can be turned off (provable, not estimated)**: the **only reader** of `burnDiagR/burnDiagV/burnDiagTick/burnDiagRemaining`
  **is this block itself** (`:1342-1356`). Whole-repo grep: write sites `:1430-1432` (inside block) + `:2907`/`:2954-2955` (seed on ignition, outside block, once per maneuver).
  ⇒ **This is a self-contained observation loop; zero production code reads its output** ⇒ turning it off has **zero** behavioral impact
- **Fix**: add an explicit diagnostics switch (default **false**), using the repo's existing carrier: `AddCheckbox(...)` in `Base/Debug/DebugTabMenu_PFL.cs`
  mounted on the `PFL 测试` tab (**do not use `AddAction`** — it needs repeated toggling, see `[D-b]`). **Delete zero lines of the code body**:
  it is the instrument relied upon by past diagnostics (e.g., 5347.3 vs 4652.9), and stays enabled in in-game acceptance runs
- **Criterion**: ① Run once with switch off and once on in the same scenario; delta in `[步耗时]` mean/slowest = diagnostics segment reading; ② **zero `[燃烧·诊断]` lines** when off;
  ③ when enabled in acceptance runs, behavior matches current output line-for-line
- **Risk**: low. Only risk is "someone later assumes this block is gone" ⇒ write a one-line comment at the switch explaining why it remains
- ⚠ **Do not tweak the diagnostics formula while you're here**. What it computes ("gravity-only propagation to subtract out the impulse actually applied") is the forensic tool for past incidents;
  changing it = burning forensic capability for zero performance gain

---

### Group B · Planning Spikes (Algorithm-Level; **Measure Before Changing**)

#### P29 (Fix · Pending Measurement) Where Do `MakePlan`'s 5.4–8.3 ms Actually Go

- **Location**: `Base/Orbital/TwoImpulseTransfer.cs` (host file, already editable) · entry `Base/Orbital/RendezvousLadder.cs:148` · caller `Base/Game/SpaceGameComp.cs:3843`
- **Known numbers**: in Δa=1100 km's 5.7 ms, **5.55 ms is all `TwoImpulseTransfer` pattern search** (`奇思妙想台账-20260917.md:1341`)
- **Prime suspect (**must be confirmed with counts first**)**: `TwoImpulseTransfer.cs:~205` does `catch (Exception) { return INFEASIBLE; }` **inside the objective function**,
  while `Izzo.Householder` uses `throw new Exception("Failed to converge")` (`Izzo.cs:291`) to report non-convergence, and collinear geometry has another `ArgumentException` (`:57`).
  Objective evaluation upper bound ≈ **12 seeds × ≤60 sweeps × ≤6 evals ≈ 4320**
  ⇒ **cost of each "infeasible" sample = one exception allocation + stack unwind catch** (not cheap on Mono)
- ⭐ **`Izzo` can now be edited in place** (§0.2 tier T-A): Householder in `Izzo.cs:278-280` computes `1 - p0*p0` **3 times** per iteration,
  and `Powi(ll,5)` and `(1-ll*ll)*ll*ll*ll` are **loop invariants** (`ll` is a parameter) ⇒ hoisting them is **bit-exact** and **upstream tests stay all green**.
  Cap `numiter=35`, and objective eval upper bound ≈ 12 seeds × 60 sweeps × 6 evals ⇒ **this 3× division is amplified to tens of thousands of calls**
- **Fix (pick one of three, decided by measurement)**:
  1. **Pre-filter geometry**: on the host side, use cheap checks (collinear / zero angular momentum / `tt <= 0`) to reject samples guaranteed to throw **before calling**
  2. **Cut starting points**: reduce seed/sweep count — ⚠ **this changes the search solution space ⇒ Deviation**, requires measurement proving "selected tier and Δv are bit-exact"
  3. **No change**: if counts show throws are rare (e.g., <10 per plan), the 5.5 ms is elsewhere ⇒ return to layered timing and redo attribution
- **Criterion**: add an **offline probe** (shaped like `Source/MechJebLibTest/A4_CostProbe.cs`: **write progress to file**, leaving the last line even if killed)
  printing ① objective evaluation count ② exception catch count ③ segmented ms. **After editing, must** assert on a fixed geometry set that **the selected tier is identical and Δv is bit-exact** (§4.1)
- **Risk**: medium. This is the first item with "mathematical meaning" and must go through bit-exact diffing

#### P33 (Fix) Ladder Retry Throttling

- **Location**: `Base/Game/SpaceGameComp.cs:3798-3799` (gate `physicsTick - ladderLastPlanTick >= ladderMinReplanSeconds`)
- **What**: normally "one `MakePlan` per ladder epoch" (only reaches here when queue is empty); but **on plan failure the queue stays empty ⇒ retries at gate rate**
  ⇒ repeatedly paying 5–20 ms at 2/s (1x) and tens/s (Fast)
- **Fix**: add **exponential backoff** on the failure path (or "do not retry if failure reason unchanged"); **leave success-path cadence untouched**
- **Criterion**: in the fixed scenario, **row count** (not single-call ms) of `[阶梯·耗时]` drops; **final rendezvous distance / total Δv matches baseline** in the same fixed scenario
- **Risk**: medium. **"Retrying slower" may make rendezvous finish later** ⇒ must have before/after rendezvous result comparison (this repo has precedent of "lowering frequency breaking far-field intercept," see `RendezvousLadder.Params` note on `MaxClosingSpeed`: tried 30, reverted)

---

### Group C · Boundary / Per-Frame (Fix; Pure Dedup)

#### P26 (Fix) **Land: Per-Physics-Step Boundary Dedup**

- **Location**: `Base/Game/OrbitAdapter.cs:119-137` (`TryToOrbitView`), call site `Base/Game/SpaceGameComp.cs:1455` (**every burning group, every physics step, ungated**)
- **Ledger text** (P26): "**Every burning group, every physics step**: one `OrbitAdapter.TryToOrbitView` + `StateAtUT` (= build one `OrbitView` + one `Shepperd` solve). Previously once per ~40 s ⇒ now ~20× frequency. **Never measured** (estimated µs range)"
- **What every call re-pays**:
  - `g.GetCentralBodyOffset(tick)` → `Current.Game?.GetComponent<CelestialBodyManager>()` + `GetBodyById` + bodyType check
  - `g.GetCentralBodyVelocity(tick)` → **the exact same chain again** (`SpaceEntityGroup.cs:1309-1333`)
  - `SoiRadiusApprox(def, mgr)` → `mgr.GetBodyById` + **`Math.Pow(massRatio, 0.4)`** (a pure function of two **static Defs**, recomputed every time)
  - `AngularVelocity(def)` → one division
- 🚫 **Ledger ruling (must obey)**: **do not revert the refresh cadence** (that cadence is "time bought for correctness").
  The only legal form of this item is **"make each call cheaper."** "Recompute only when direction change exceeds threshold" is the ledger-specified alternative;
  **if done it must be a separate item with separate acceptance, never bundled into P26**
- **Fix**: **use existing repo idioms, do not invent your own**:
  1. **Cache component reference**: `TimeScaleManager.GetPhysicsTickSafe` (`Base/Game/TimeScaleManager.cs:138-148`) = `cachedTsm` + `ReferenceEquals(cachedGame, game)` check
  2. **Lazy cache + volatile**: `CelestialBodyDef.EnsureOrbitFrame` (`Base/Core/CelestialBodyDef.cs:68-85`) = `volatile bool orbitFrameCached` + **documented write-order argument** (must hold under `Parallel.For`)
  3. **Move `SoiRadiusApprox`'s result into the existing `BodyView`** — `OrbitAdapter.ToBodyView` (`:49-72`) **is a record type written specifically for this job, and it is currently dead code**:
     `TryToOrbitView` unpacks `def.gravitationalParameter`/`def.radius`/`SoiRadiusApprox`/`AngularVelocity` inline as loose parameters, bypassing it ⇒ **two authorities, collapse to one**
- 🔴 **Hard constraint: this layer runs inside `Parallel.For`** (`SpaceGameComp.cs:2208`) ⇒ any cache must be **thread-safe** or **per-call**.
  `EnsureOrbitFrame`'s volatile pattern is this repo's verified precedent; copy it and **write the write-order argument in the comment**
- **Criterion**: `[步耗时]` in the "multiple groups burning simultaneously" fixed scenario is below baseline; `Astro.KeplerianFromStateVectors` output is **bit-exact** before and after (elements unchanged, just fewer lookups)
- **Risk**: medium (concurrency). **Do not** introduce mutable shared state; prefer "fewer calls within the same method" and "pure-function results cached at Def level"

#### P30 (Fix) Per-Frame UI Memoization

- **Location** (**does not overlap ledger item 11**: item 11 covers `SpaceGroupVisualManager`'s own allocations; this item covers these three windows):
  - `Base/Orbital/Window_PlanEditor.cs:129` (per-frame `TryToOrbitView`) + `:144` (per-frame read `ov.period`)
  - `Base/Orbital/ManeuverPlanner.cs:42-46` (three static accessors **recompute on every read**) ← read sites `Base/Debug/SpaceGroupVisualManager.cs:298,302`,
    located inside **`WorldInterfaceOnGUI`'s Harmony postfix** ⇒ every GUI frame.
    `ComputePredictedPositionUnity` (`:353-400`) = `GetBodyGM` + ≤4 `GetPosition/GetVelocityAtTimeDelta` (**rebuilds `OrbitView` each time**) + `PropagateLocalOrbit` (2 more when `e≥1e-3`);
    `ComputeMoonPositionsUnity` (`:403-428`) = one `ViewFrame.BodySystemPosition` per moon
  - `Base/Orbital/ManeuverQueueWindow.cs:320-321`: per-row per-frame `BurnCalculator.Estimate`, and `BurnCalculator.cs:63-80` **allocates 2 `List`s per call**
- **Fix**: memoize, with **key covering all inputs**: `(groupId, pos, vel, tick)`. **Repo already has the same pattern**:
  `SpaceGroupVisualManager.cs:255-266` caches the selected group's orbit points this way (reuses only when `pos`/`vel` match) ⇒ **copy it, do not invent another**
- **Why math is unchanged**: key includes `pos`/`vel` ⇒ recomputes whenever state changes; "one frame stale" is not an approximation, it is **impossible**
- **Criterion**: `[帧耗时·GUI]` (`SpaceGroupVisualManager.cs:406`, µs scale) in the fixed scenario "PlanEditor + ManeuverPlanner + queue window all open" is no higher than baseline; cross-check `[帧耗时]` alongside
- **Risk**: low. ⚠ `Window_PlanEditor` is a `forcePause` window ⇒ this saves **frames while the player is operating UI**, not "game running slow" — **state that honestly in the commit message**

#### P31 (Fix) `OrbitMath` Propagation Stops Wastefully Building `OrbitView`

- **Location**: `Base/Orbital/OrbitMath.cs:304-319` (`GetPositionAtTimeDelta` / `GetVelocityAtTimeDelta`), **22 call sites**
- **What**: both do `OrbitView ov = OrbitView.FromStateVectors(...); return ...ov.RightHandedStateVectorsAtUT(dt)...;`
- ✅ **Equivalence confirmed by reading the code (not guessed)**:
  - `OrbitView.RightHandedStateVectorsAtUT(ut)` is defined as **`Shepperd.Solve(mu, ut - epoch, r, v)`** (`OrbitView.cs:259-260`);
  - `FromStateVectors` (`:103-115`) **passes `r` / `v` / `mu` verbatim into the final constructor** (`new OrbitView(r, v, mu, epoch, …)` at `:113`),
    computing only elements and `NearCircularAngles` in between;
  - constructor receives `epoch = 0.0` ⇒ `ut - epoch == dt`.
  ⇒ The entire chain is **exact-equivalent** to `Shepperd.Solve(ResolveGM(mu), dt, ToV3(pos), ToV3(vel))` — **same function, same arguments**.
  **Elements are extracted, yet not a single byte enters the result.** Near-circular pays an extra `NearCircularAngles` — and this mod's primary regime **is near-circular** (as `OrbitMath.cs:125` comments itself)
- ⚠ **Rewrite must preserve `ResolveGM`**: `ResolveGM(mu) => double.IsNaN(mu) ? GM : mu` (`OrbitMath.cs:18`) —
  it carries the "passing NaN = use this mod's default GM" semantics, not decoration. Dropping it = silently swapping μ
- **Fix**: drop the construction and **call `Shepperd` directly**. `OrbitMath.cs` doc already declares "the sole implementation is the ported `Shepperd`" ⇒
  this finishes cleaning up that "in-place replacement," **not changing the algorithm**
- **Criterion**: **write the bit-exact diff test first, then edit** (§4.1). Grid must cover `e<1e-6` (`NearCircularAngles` branch), `e≈1` parabolic, `e>1` hyperbolic, large radius ratio, inclined/out-of-plane, and **`mu = NaN`**
- **Risk**: low (equivalence verified from code). But **do not invert the criterion order** — this repo's discipline is "right conclusion with broken instrument yields the next wrong conclusion"

#### P32 (Fix) `CelestialBodyManager`'s "New `List` on Every Call"

- **Location**: `GetAllBodies:120-124` · `GetBodiesByType:126-130` · `GetGravitySources:132-136` · `GetChildrenOf:138-142` · `GetPlanets:272-276` · `GetMoonsOf:278-282`
- **Hot consumer**: `Base/Game/ViewFrame.cs:107-116` (`ToViewUnityFromUnity`, sole frame-conversion mouth on render side)
  → `:110` `ViewedBodyId` yet another `GetComponent` · `:111` `BodySystemPosition` → `:69` **third `GetComponent`** + `:71` `RootPlanetId` → `GetPlanets()`'s `.Where().ToList()`
  ⇒ **2× per rendered body per frame** (`SpaceGroupVisualManager.cs:220` explicitly calls once, `:221` inside `ToViewUnity` calls again)
- **Also**: `GetChildrenOf` sits inside `GetSystemMembers`'s BFS loop (`:165`) ⇒ O(nodes) list allocations per call
- ⚠ This item is **not on the MJ surface** (it is the host render surface), but is called every frame by the MJ overlay ⇒ included in this batch, **ordered after MJ surface**
- **Fix**: cache derived lists on the manager; **invalidation point already exists** (`EnsureInitialized` already clears `localSamples`/`worldSamples`, `:83-85`)
- **Criterion**: `[帧耗时]` / `[帧耗时·GUI]` same-scenario comparison; `GetPlanets()` returns items matching before, element-for-element

---

### Group D · Micro (Bit-Exact Provable; **Ordered After Group C, Not Done Together With Group C**)

#### P34 (Fix) `OrbitView` Computes the Same Propagation Twice Within One Method

| Method | Line | Extra Paid |
|---|---|---|
| `PhaseAngle(b, ut)` | `:382` | `b.RightHandedBCIPositionAtUT(ut)` appears **twice in the same expression** ⇒ 2 `Shepperd` |
| `East(ut)` | `:302-308` | Calls `North(ut)` (which calls `Up` → propagate) then calls `Up(ut)` again ⇒ 2 calls |
| `DeltaVToManeuverNodeCoordinates` | `:573-580` | `Up(ut)` + `Prograde(ut)` ⇒ 2 calls |
| `MeanAnomalyAtUT` | `:505-514` | Recomputes `Angles.MFromE(Angles.EFromNu(_nu,_ecc),_ecc)` every time (pure function of `(_nu,_ecc)`) |
| `TrueAnomalyFromVector` | `:472-497` | Recomputes `Astro.EvecFromKeplerian(...)` + **3 `SafeAcos`** every time |

- **Fix**: extract local variables / cache pure-function `(_nu,_ecc)` derived values into fields at construction time
- **Why math is unchanged**: same function, same arguments ⇒ **bit-exact** (not "approximately equal")
- **Criterion**: `OrbitViewTests` / `OrbitViewElementIdentityTests` all green + one new assertion verifying "both forms are bit-exact"
- **Payoff**: small per call (µs range); **value is structural** (same formula no longer written twice) — per this repo's correction in `[P4]`, **structural payoff is itself a qualifying reason without converting to nanoseconds**

---

### Group G · Statement-Level and Algorithm Details (**Added 2026-09-26; Highest ROI in This Batch**)

> Source: user 2026-09-26 — "there may also be optimizable spots at the statement level and in algorithm details."
> Everything in this group passed a **bit-exact provability** review: items marked ✅ = same function same arguments (or pure function same inputs) ⇒ **bit-exact**;
> anything that would alter the last bit **is kicked to §3-F** and not mixed in here.

#### P35 (Fix ✅) Diagnostics Block Computes **the Same Propagation 4 Times**

- **Location**: `SpaceGameComp.cs:1353 / 1395 / 1397 / 1430` (plus `:1366` `StateAtUT` is the same state)
- **What**: `RightHandedBCIPositionAtUT` / `RightHandedOrbitalVelocityAtUT` / `RightHandedStateVectorsAtUT` in `OrbitView.cs:262-267`
  are **the exact same line** `Shepperd.Solve(mu, ut - epoch, r, v)`, only selecting `.pos`/`.vel`; `mu/epoch/r/v` are all readonly, `Shepperd` has zero mutable static state
  ⇒ **4 calls are bit-exact identical; only 1 is needed**. `:1366`'s `AdapterToGameWorld` is a pure swizzle ⇒ converting `:1353`'s result is **bit-exact**
- **Frequency**: every 10 physics seconds / per burning group (6 Hz at 1x, ~24 Hz at Fast) ⇒ **3 wasted `Shepperd` calls each time**
- **Relation to P28**: P28 is "put behind switch"; **P35 is "fix first even when switch is on"** — otherwise acceptance-run readings carry 3× redundancy
- **Criterion**: offline assertion "all four accessors are bit-exact at the same `ut`"; `[步耗时]` comparison after edit

#### P36 (**Defect** ✅) Diagnostics Line **Misaligned Arguments** — "Main Thrust Axis vs Command" Was Never Printed

- **Location**: `SpaceGameComp.cs:1426-1428` (**verified verbatim**)
  ```csharp
  Log.Message(string.Format("[燃烧·诊断] G{0} {1}｜{2}｜{3}｜主推轴 vs 指令={4:F1}°",
      group.GroupId, impulseTxt, dirTxt, absTxt,
      group.GroupId, impulseTxt, dirTxt, MainAxisBurnAngleDeg(group, group.burnDirection)));
  ```
- **Nature**: **5 placeholders, 8 arguments**. `{4:F1}` prints `group.GroupId`, and the actually wanted
  `MainAxisBurnAngleDeg(...)` is **silently dropped** by `string.Format` (extra args do not error); the first 4 args are a **copy leftover** from an older version
- **Two consequences**: ① the angle **is computed and never read** (one `dot` + `Acos` every 10 s); ② **only after fixing this will this reading ever be visible**
  (this is the exact "instrument lies" pattern logged 11 times in this repo: **the line looks completely reasonable**)
- **Fix**: delete the 4 extra arguments (1 line). **Fix this first, then talk about P28's switch** — otherwise turning on the switch still yields fake readings
- **Criterion**: the 5th segment of `[燃烧·诊断]` is an angle in 0–180, not a group ID like `1.0`

#### P37 (Fix ✅) `RendezvousLadder`'s **Diagnostic Re-check Loop** — One `MakePlan` Wastefully Runs Hundreds of `Shepperd` Calls

- **Location**: `RendezvousLadder.cs:274-283`
  ```csharp
  const double dtProbe = 5.0;
  int steps = (int)Math.Round(closingTime / dtProbe);
  for (int si = 0; si < steps; si++) { var (rn, vn) = Shepperd.Solve(self.mu, dtProbe, rr, vv); rr = rn; vv = vn; }
  arrivalMissIndep = (rr - rTgtAtArrival).magnitude;
  ```
- **Scale**: the file's own example is a 218 km approach ⇒ `closingTime ≈ 2187 s` ⇒ **437 `Shepperd` calls**, solely for one log text line
- **Attribution**: the **only reader** of `arrivalMissIndep` is the `status` string (`:286-290`); it **participates in zero branches** ⇒ pure instrument
- **Fix**: **do not replace with a single `Shepperd.Solve(mu, closingTime, …)`** — that is **a different value** (changes last bits).
  The only legal forms are: ① put behind switch / lower frequency; ② keep the loop but only run it in acceptance rounds
- **Frequency**: once per group per 30 s when `MakePlan` takes the `Intercept` tier ⇒ **this is a previously unattributed piece of the T1-b spike**
- **Criterion**: before/after comparison of `Intercept`-tier samples in `[阶梯·耗时]`

#### P38 (Fix ✅) Hohmann / Lambert Chain: Same State Propagated **3–4 Times**, Same Lambert Solved **2 Times**, Same Period Computed **2 Times**

| Location | Duplication |
|---|---|
| `PhaseWindow.cs:86,87` vs `OrbitalManeuverCalculator.cs:360,361` | Same `(o, ut)` `Shepperd` solve run **at least 4 times** (`PhaseWindow` computes and passes down, callee computes again) |
| `TwoImpulseTransfer.cs:261-274` | On the `best` point accepted by `CompassSearch`, `objective` **just** computed `LambertFunction` (1 `Izzo` + 2 `Shepperd`), then `LambertFunction(best…)` computes it again ⇒ **1 full wasted Lambert** per `Maneuver` |
| `TwoImpulseTransfer.cs:213-214` | `Astro.SynodicPeriod(r1,v1,r2,v2)` already contains `PeriodFromStateVectors(r2,v2)`, and the next line **recomputes it bit-for-bit** |
| `TwoImpulseTransfer.cs:328-332` | When `fixedTime`, `synodicPeriod` is **unconditionally computed first, then immediately returns** ⇒ 2 wasted `Period` calls (both live call sites pass `false` ⇒ currently unreachable dead code) |

- **Fix**: **carry `(r,v)` / `(dv1,dv2)` down** the call chain (pure functions, same inputs ⇒ **bit-exact**);
  `CompassSearch`'s two probes along the `tt` axis share the same **`dt`** as the current point ⇒ `Shepperd.Solve(1.0, dt, r1, v1)` can hit a single-slot cache
- **Frequency**: every `Maneuver` call (`NextManeuver` up to 50×); `RendezvousLadder:309` (30 s gate / group, the most expensive path)
- **Criterion**: on the same geometry set, "selected tier identical + Δv bit-exact"

#### P39 (Fix ✅) `OrbitalManeuverCalculator`: `Radius(ut)` and `RightHandedStateVectorsAtUT(ut)` Are the Same Thing

- **Location**: `:79+84` (raise/lower apoapsis), `:90+95` (periapsis); plus a **third** propagation at `:247` and `:269`
- **Proof**: `OrbitView.Radius(ut)` (`:269`) = `RightHandedBCIPositionAtUT(ut).magnitude`, which is the same `Shepperd` call as `:84`'s `.pos.magnitude` ⇒ **bit-exact**
- **Frequency**: every "change ap/pe/resonant orbit"; `RendezvousLadder.PlanPhasingOrbit:416/429` runs once per replan (30 s gate)

#### P40 (Fix ✅) Node Family and Closest Approach: Same Propagation Computed Twice

- `RendezvousLadder.cs:380-382`: `Separation(target, caUt)` (2 `Shepperd`) + `self.RightHandedStateVectorsAtUT(caUt)` + `target.…`
  ⇒ **4 calls → 2 calls** (`approachDistance` comes directly from the same pair of solves); `:219` can also share
- `OrbitView.cs:449-450` (and `:453-454`, `:431-462`): `*NodePositionEquatorial` derives **the same true anomaly twice** — once in "existence check" and once in "node time",
  calling `OrbitNormal()` **3 times** (3 `Cross` + 3 `Sqrt`) and `EvecFromKeplerian`'s 6 trig ops twice ⇒ extract a private overload that "computes `(exists, ν)` once"
- **Consumer**: `SVM:811-812` (selected group, twice **per frame**)
- ⚠ 1 point per round in `NextClosestApproachTime`'s 8×20 grid overlaps the previous round (~4%) — **small payoff, awkward to change, skip**;
  the `distance == 0.0` early exit only fires on an exact collision, never happens in practice

#### P41 (Fix ✅) `OrbitView` Is a **168-Byte** Struct Passed Everywhere by Value

- **Math**: `V3 r,v` 48B + `mu,epoch` 16B + `equatorialAxis` 24B + `bodyRadius,soi,angularVelocity` 24B + `_sma.._slr` 56B = **168 B**
- **Fix**: add `in` to all signatures (**values unchanged ⇒ bit-exact**). `in` alone has **zero risk**
- **Highest-value spot**: `OrbitView.Separation(OrbitView b, double ut)` (`:319`) is called **160 times** in the innermost loop of `NextClosestApproachTime`
  ⇒ **27 KB stack copy** per call
- **Add only two cached fields in the same batch** (no more): `_hhat` (`Cross(r,v).normalized`, consumed by 9 members, repeated 3–4× per call chain),
  `_m0` (`MFromE(EFromNu(_nu,_ecc),_ecc)`, pure function of `(_nu,_ecc)`) ⇒ **+32 B**.
  **Must be done in the same batch as `in`**, otherwise 192 B by-value copies would eat the gain

#### P42 (Fix) Per-Frame Allocation Checklist (Complements P30's Multiplier)

| Location | Allocation | Frequency |
|---|---|---|
| `SVM:194` | `new HashSet<int>{EARTH_BODY_ID}` | **Per frame** |
| `SVM:326` / `:333` | `ConvertAll` ×2 (**2 `List`s + 2 closures**) | Per frame × per maneuver |
| `SVM:641` | `new List<Vector3>(sampleCount)` (≤180 pts) | Per frame (circular orbit, selected group) |
| `ManeuverQueueWindow:320-321` | `BurnCalculator.Estimate` = **3 `List`s**; same frame `:197` already computed the exact same `src` | Per frame × per row |
| `ManeuverQueueWindow:336` | `string.Join("+", pm.useNetworks.Select(…))` (LINQ + closure + StringBuilder) | Per frame × per row |
| `ManeuverPlanner:405` | `new List<Vector3>()` (read every frame by `SVM:302`) | Per frame (planner open) |

#### P43 (Fix ✅) Repeated Trig on Same Angle / Repeated Derived Values

- `ManeuverPlanner.cs:340-341`: `Math.Cos(angle)`/`Math.Sin(angle)` each called **2×** ⇒ extract locals **4→2** ✅
  (⚠ **Do not** switch to `Math.SinCos` — not guaranteed bit-exact, see §3-F)
- `OrbitMath.GetOrbitFrame:256-268`: `rmag`/`v2`/`Cross(pos,vel)` are **computed 4×** inside `SemiMajorAxis`, `GetEccentricity`, `Astro.*`
