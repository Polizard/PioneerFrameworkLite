> [English Translation](#english-translation)

# NPC AI 策划骨架（2026-10-09）

> 定位：**策划稿**（不写码）。四份参考＝论文《空间轨道博弈》/ BDArmory / CDE（含全量反编译存档）/ RimWorld 原生机制。
> 原则：**能抄就抄，有限创新**。创新只留两条（都用既有件，不加新机制）。
> 目标：**智能水平略高于 CDE**——定义见 §7（三句可判定的话）。

---

## 0. 先划三条红线（与既有纪律相容）

1. **不新建"决策层巨型 GameComponent"**（沿设计稿 [D11]）：决策天然分布——每舰一份战术脑、每编队一份战略脑；全局只加"节拍调度"。
2. **NPC 选目标只读认知层**（沿 [V3] 红线 ②）：`SensorManager` 的接触视图（含影子/σ/失联）是唯一输入；"选中之后读该目标的真值元数据"这一既有例外照旧允许（选它 vs 怎么打它）。
3. **不做学习型 AI**（用户已裁定"要大脑不要环境"）：不引入 RL、不引入外部仿真环境；大脑＝规则 + 打分 + 小规模计划。

---

## 1. 抄谁什么（参考 → 落点）

| 参考 | 抄什么 | 落到我们的 |
|---|---|---|
| **论文**（9 类博弈 + 6 阶段流程） | **任务词汇表与任务链模板**：取其中游戏玩得到的 5 类——追逃（pursuit-evasion）、拦截（interception）、防御（defense/escort）、封锁·巡逻（blockade→patrol）、监视（surveillance）；流程模板取"接近 → 追逃/拦截 → 撤离"三段 | 任务的 Def 名称与阶段枚举 |
| **BDArmory** | ①三层契约（薄接口 + 基类骨架 + 每类实现）②状态机 + 固定优先级 + **重决策节流与迟滞** ③**用 CPA（最近接近点）预测替代规则触发** ④输出＝期望速度/朝向 + 对准门限 ⑤每队一份目标板（共享情报）⑥三态可见性 + 失联降权 ⑦**显式目标分配防集火** ⑧阈值全参数化、难度=参数集 | `ShipBrain` 骨架、`TargetBoard`、参数 Def |
| **CDE** | ①**两层**（战略舰队脑 / 战术单舰脑），AI 是**无状态薄壳**、每拍现读条令 ②**命令对象语言**（AI 与玩家同一写入口）③**Δv 预算三约束取最小**（含"给事后重新圆化留余量"）④**免费拦截（滑行白嫖）优先** ⑤**计划—预算—期限闭环**，不够就降级/认输 ⑥**威胁判据＝"对面还能不能打"** ⑦**每武器索敌 + 分火轮转 `(模块+分布) % 目标数`** ⑧航程表节点（时刻+类型+Δv账）⑨条令即数据（十套人格）+ 简报叙事 ⑩评测文化（每关记录耗时/Δv/无损率） | `FleetBrain`、`Command`、`MissionPlan`、`NpcDoctrine` Def、跑批器指标 |
| **RimWorld 原生** | ①`ThinkNode_Priority`（**硬排序**）与 `PrioritySorter`（**打分**）的混合范式 ②`Job/JobDriver` 的"意图数据 ↔ 执行状态机"分离 ③`Lord/LordJob` 的 **StateGraph + Toil + Trigger** 群体任务语义 ④`DutyDef` 的按角色决策子树 ⑤**`IncidentDef`/`IncidentWorker` 威胁生成**（事件驱动、与本体兼容）⑥派系敌对判定 `FactionUtility.HostileTo` | `MissionPlan` 的触发器语义、`IncidentWorker` 生成 NPC 舰队、`FactionResolver` 复用 |
| **不抄** | CDE 的轨道数学（我们更强：MJ 移植/交会/上升段均在手）；BDA 的 KSP 专有件（SAS/地形射线/OnFlyByWire）；任何**代码搬运**（反编译产物只作思路参考，不重分发不搬运） | — |

---

## 2. 分层架构（4 层 + 1 数据面）

```
[数据面] NpcDoctrine（XML/Def）：人格参数 × 十套起步
                │ 每拍现读（无状态薄壳）
[L3 组织层] 阵营层：Doctrine 分配 · Incident 生成舰队 · 任务下达（StateGraph 语义）
                │ 任务（Mission）
[L2 战略层] FleetBrain（每编队一份）：维护 → 门控 → 主决策（威胁→选目标→计划→执行/降级）
                │ 命令（Command）
[L1 战术层] ShipBrain（每舰一份）：状态机 + 优先级 + 节流/迟滞 + 索敌 + 对抗
                │ 命令写入（唯一写入口）
[L0 执行层] 舰上控制组件：期望推力/朝向 → 推进器分配 → 开火（既有动作词汇表 + 操舵台/控制台）
                ▲
[感知层]    SensorManager 接触视图（已有 [V3]）——L1/L2 的唯一输入
```

- **节拍**：挂在既有物理步序列"**物理 → 能力面 → 认知 → 决策**"的决策槽（`SpaceGameComp.cs:1129-1145`，注释里早就留了门）。不新开计时器：战略脑与战术脑各带**重决策节流**（照 BDA：常规 2–3 s、紧急 0.5 s）。
- **状态归属**：船意图存船（`SpaceEntityGroup` 上的字段，沿既有 [O5] 准入判据）；编队任务存编队；**大脑对象本身不持状态**（抄 CDE 薄壳——可回放、可调参、存档不腐）。

---

## 3. 命令语言（AI 与玩家共用一套，抄 CDE 的"小而共用的口"）

裁剪 CDE 的 7 条命令 + 接我们的动作词汇表：

| # | 命令 | 参数 | 语义 | AI | 玩家 |
|---|---|---|---|---|---|
| 1 | `机动` | 目标位点/方向 | 给定期望推力方向（推力、朝向各一份载荷） | ✔ | ✔ |
| 2 | `转向` | 期望朝向（四元数） | 一次性，到位自动清令 | ✔ | ✔ |
| 3 | `滚转` | 绕纵轴角 | 对抗受弹截面/散热朝向 | ✔ | ✔ |
| 4 | `交战` | 目标（接触 ID）+ 方式 | 攻击航线：趋近/保持射程 + 开火授权（沿用"寻的"语义，推力走我们的制导核） | ✔ | ✔ |
| 5 | `散开` | — | 远离友军质心、沿敌我质心轴的正交方向 | ✔ | ✔ |
| 6 | `指向` | 目标 | 主武器指向目标（我们的船是任意构型，等价于 CDE 的"摆侧舷"） | ✘(先留) | ✔ |
| 7 | `驻留` | 位点/天体 | **我们特有**：悬浮/定点保持（既有 `HoverCore`/解析搬运） | ✔ | ✔ |
| 8 | `电磁` | 开关集 | 开机/静默/干扰/诱饵（既有 `ActivePingEnabled`/`JammingEnabled`/`InjectDecoy`） | ✔ | ✔ |
| 9 | `发射` | 齐射数/弹种 | 导弹/无人机发射（既有 `AVM.IssueCommand`） | ✔ | ✔ |

要点（抄 CDE 的关键取舍）：**AI 只用少数几条**（1/2/4/5/7/8/9）；姿态精修留给执行层与武器射界；**玩家可对任何 NPC 舰下同样的命令**（接管/指挥体验，零额外 AI 复杂度）。

---

## 4. L2 战略层（FleetBrain）——主要抄 CDE

**决策单位＝编队**（既有 `SpaceEntityGroup` + 星座/编组关系）。每拍三遍 pass（照 CDE 四遍合并）：

1. **维护遍**：拆分"没油的分队"（抄 `SplitOutShipsWithoutDeltaV`）；全队无战力或油尽 → 解散/撤退（抄 Disband）。
2. **门控遍**：非战斗时收武器、雷达/干扰开关归位（抄 `DisableWeaponsOutsideOfCombat`）。
3. **主决策遍**：
   - 威胁评估 → **选目标**：`分数 = 吨位权重×(吨位/最大) + 距离权重×(1 − 距离/上限)`（抄 CDE 两旋钮），目标须"同天体 + 类型开关匹配"；再加 BDA 的**显式分配防集火**（已被指定/已被围攻的目标降权）。
   - **计划**：生成/更新航程表——不足则降级（见下）。
   - **执行**：把第一个节点的 burn 交 `StartBurn`（原子脉冲口），交会/拦截段走既有引导注册。

**计划对象 `MissionPlan`（抄 CDE `Itinerary`）**：
- 节点 = `{ 时刻, 参考系（天体/编队）, 类型, Δv 账, 期限 }`；节点类型（裁剪自 CDE 的 0/2/3/4 + 论文的任务表）：
  `机动` · `交会友军` · `拦截敌舰` · `监视/巡逻` · `驻留` · `撤离`。
- 重排 = 截断其后节点 → 循环加节点直到可行（抄 `RegenerateTrajectoryAfter`）；**战后自动重排**（抄 `OnFleetChanged`）。

**约束机制（抄 CDE 三件套，这是"像 CDE 一样守纪律"的核心）**：
- **Δv 预算三约束取最小**：`min(剩余 − (1−瞬时预算%)×原始, 总预算%×剩余, 剩余 − 事后重新圆化/返程余量)`，下限 0。
- **免费优先**：能滑行抵达（我们既有交会/转移解算判定）就不点火。
- **期限**：节点时刻超过任务死线 → 报"来不及"并降级（换目标/撤退），不硬冲。

---

## 5. L1 战术层（ShipBrain）——主要抄 BDArmory + CDE 的索敌

**状态机（8 态，含节流与迟滞）**：

| 状态 | 进入 | 退出 | 备注 |
|---|---|---|---|
| 待命 Standby | 默认 | 有指令/有威胁 | — |
| 巡逻 Patrol | 任务节点 | 发现目标 | 走航程表 |
| 趋近 Approach | 有目标但未进射程 | 进射程/目标失联 | 用 CPA 预测（抄 BDA） |
| 交战 Engage | 进射程且已授权 | 目标丢失/弹药尽/受损 | 每武器索敌 + 分火 |
| 规避 Evade | **来袭撞击时间 ≤ 阈值**（CPA 预测，抄 BDA 的"能赢的最省机动"筛选） | 威胁解除 + 最短规避时长 | 状态单调保守，不抖动 |
| 撤离 Withdraw | 损伤/弹药/油量越线 或 收到撤退令 | 脱离 + 任务节点 | 撤退也是"有计划"的（走航程表） |
| 受损 Disabled | 船体/武器毁损超线 | 修复(未来)/被丢弃 | 只保命、发求救（广播=可探测） |
| 驻留 Hold | 驻留命令 | 新命令 | 走既有悬浮/解析保持 |

- 优先级固定（抄 CDE 的 if 链精神）：**避碰 > 规避 > 交战 > 趋近 > 巡逻/待命**。
- 重决策节流：常规 2–3 s、紧急 0.5 s、指令变化即刷（抄 BDA）。
- **威胁判据**：主判据抄 CDE"**对面还能不能打**"（有 Δv + 有可用武器），但我们**用接触三态加权**——影子接触算"威胁但降权"、失联不算（这就是"略高于 CDE"的第一处）。
- **索敌管线（抄 CDE）**：每阵营目标板（BDA 的 TargetManager 范式）→ 候选 → 排除（射界/射程/掩体/友军，友军仅"与我相撞航线"例外）→ **每武器一份目标表** → **分火轮转 `(武器索引 + 分布索引) % 目标数`**。
- **开火前查认知**：沿用 [V3] S3b 的漏斗，把 `PlayerCanSee` 换成"本方看得见"（同一判据，两个阵营对称）。
- **对抗（接我们的电磁动作）**：干扰/静默/诱饵按条令阈值释放；抄 CDE 热焰的三条判据（在飞数量 < 需要数、有威胁、有效果）映射到我们的诱饵/干扰。

---

## 6. L3 组织层与威胁生成——主要抄 RimWorld 原生

- **条令即数据**：`NpcDoctrine` Def（XML），十套起步（照抄 CDE 的人格名单与参数族，改成我们的量纲）：

| 条令块 | 参数（抄自 CDE，改我们的量纲） |
|---|---|
| 交战条令 | 交战距离系数、射程豁免（`NeverIgnoreRange`/超弹药阈值/仅对开火者）、**目标优先级序表**（武器/引擎/罐/散热…换成我们的部件类别）、规避阈值、撤离阈值、最短规避时长 |
| 拦截条令 | **Δv 预算%**（瞬时/总）、`DistanceMaximum`、`TonnageWeightFactor`/`DistanceWeightFactor`、目标类型开关（打不打主力舰/导弹/无人机→我们的舰种） |
| 发射条令 | 在飞波数、每波发数、预留数、错峰距离、是否只在有利几何发射 |
| 对抗条令 | 诱饵在飞数量、是否只对无人目标、开关阈值 |
| 全局旗 | 别赖在引力球里、非战斗关武器、是否可被外交约束 |

- **人格＝叙事**（抄 CDE 的包装）：每个敌对指挥官一份条令，简报里告诉玩家"对面风格偏谨慎"，玩家的对策从'看参数'变成'读人'。
- **威胁生成＝事件**（RimWorld 原生）：`IncidentDef`/`IncidentWorker` 生成 NPC 舰队（本体叙事者驱动，天然与本体事件系统、难度曲线、派系关系兼容）；生成即派任务（走 L3 的任务下达）。
- **群体任务语义**：抄 `LordJob` 的 **StateGraph**（目标态 + 触发器），但**不强行塞进 Lord/Job 体系**（空间实体在 Map 之外，已核实进不去）。①轨道层用我们自己的小型状态图 runner；②只有"要有血肉"的旗舰才做 pocket map + 真船员 + 原生 Lord/Duty（可选、后期）。

---

## 7. 验收判据——"略高于 CDE"的定义（三句话）

1. **同样能打，但只靠接触**：在"AI 只能读认知层"的前提下完成拦截/交战/撤离（CDE 读真值）。⇒ 被干扰/诱饵欺骗时行为**正确退化**（追影子、追丢、恢复），这是 CDE 没有的维度。
2. **同样守纪律**：Δv 花费 ≤ 预算、超期＝0（降级被观测到）、"打不起就不打"。⇒ 用跑批器记录 CDE 同款指标：**耗时 / Δv / 存活率 / 无损率 / 敌方剩余**，每个 AI 场景一份记录。
3. **能被指挥**：玩家可用同一套命令接管任何 NPC 舰（CDE 的 AI 命令玩家也可下，这条我们做到对称）。

---

## 8. 分期（第一刀必须小）

| 阶段 | 内容 | 判据 |
|---|---|---|
| **0 · 接口**（几乎零新增机制） | 命令对象 + 舰上命令容器（唯一写入口）；决策挂点接进物理步序列；一个"手喂命令"调试件 | 手写命令能让船动、停、开火、开关电磁 |
| **1 · 单舰战术脑** | 8 态状态机 + 节流/迟滞 + 威胁判据 + 每武器索敌 + 分火 + 规避 | 跑批器：一对一（NPC vs 目标）自主索敌→交战→规避→撤离全链 |
| **2 · 舰队战略脑** | 编队为决策单位 + 三遍 pass + 选目标两旋钮 + 预算三约束 + 免费优先 + 期限 + 简化航程表 | 跑批器：NPC 舰队拦截机动目标；缺油/超期**降级**被观测到 |
| **3 · 组织与威胁生成** | `NpcDoctrine` Def 十套 + Incident 生成舰队 + 任务下达 + 叙事包装 | 叙事者按事件生成 NPC 舰队并完成任务链（含撤退） |
| **4 · 评测与难度** | 指标记录 + 难度＝参数集 + 与玩家交战的平衡档 | 每场景一份 CDE 式记录；三档难度只差参数 |

**推荐起点**：阶段 0 + 1（做完就能在游戏里看到"一艘会自己打架的船"）。

---

## 9. 不做清单（本轮）

- 不做：学习/RL、外部仿真环境（用户已裁定）；"决策层巨型组件"（[D11]）；NPC 读真值选目标（[V3] 红线）。
- 缓做：论文里的**附着/接管/伪装/潜伏**（我们游戏里暂无对应玩法）；旗舰 pocket map + 船员（阶段 3 可选）；玩家舰队托管（`IsPlayerAIControlled` 式，后期顺手做）。
- 不搬：闭源代码；反编译产物仅作参考（`D:\tmp\cde_full\`）。

---

## 10. 开工前要裁定的三件事

1. **命令语言定几条**（上表 9 条是否都进第一阶段）？
2. **决策挂点**：战略脑/战术脑是各挂一个轻量 driver，还是复用既有 `AVM`/`RocketLaunchController` 的"注册表 + 每步闭环"样板？（推荐后者，零新形态）
3. **第一阶段场景**：单舰对单舰？还是"一艘 NPC 拦截一艘无武装玩家船"（更接近 CDE 的示威/巡逻玩法）？

---

## English Translation

# NPC AI Design Skeleton (2026-10-09)

> Positioning: **Design draft** (no code written). Four references = paper *Space Orbital Games* (*空间轨道博弈*) / BDArmory / CDE (including full decompiled archive) / RimWorld native mechanisms.
> Principle: **Copy what can be copied, innovate sparingly**. Innovation is limited to two items (both using existing pieces, adding no new mechanics).
> Goal: **Intelligence slightly above CDE** — defined in §7 (three verifiable sentences).

---

## 0. Three Red Lines First (Consistent with Existing Discipline)

1. **Do not create a "giant decision-layer GameComponent"** (per design doc [D11]): decisions are naturally distributed — one tactical brain per ship, one strategic brain per fleet; globally only add "cadence scheduling".
2. **NPC target selection reads only the perception layer** (per [V3] red line ②): `SensorManager`'s contact view (including ghosts/σ/lost-track) is the sole input; the existing exception "after selecting it, read that target's ground-truth metadata" remains allowed (selecting it vs how to engage it).
3. **No learning-based AI** (user adjudicated "brains, not environment"): do not introduce RL or external simulation environments; brains = rules + scoring + small-scale planning.

---

## 1. What to Copy from Whom (Reference → Landing Spot)

| Reference | What to Copy | Where It Lands in Ours |
|---|---|---|
| **Paper** (9 game types + 6-stage flow) | **Mission vocabulary and mission-chain template**: take the 5 playable types — pursuit-evasion, interception, defense/escort, blockade→patrol, surveillance; process template uses 3 stages: "approach → pursuit-evasion/interception → withdraw" | Mission Def names and phase enum |
| **BDArmory** | ① Three-layer contract (thin interface + base skeleton + per-class impl) ② State machine + fixed priority + **re-decision throttling & hysteresis** ③ **CPA (closest point of approach) prediction replacing rule triggers** ④ Output = desired velocity/heading + alignment threshold ⑤ One target board per team (shared intel) ⑥ Three-state visibility + lost-track de-weighting ⑦ **Explicit target assignment to prevent over-focusing** ⑧ All thresholds parameterized; difficulty = parameter set | `ShipBrain` skeleton, `TargetBoard`, parameter Defs |
| **CDE** | ① **Two layers** (strategic fleet brain / tactical single-ship brain); AI is a **stateless thin shell**, reading doctrine fresh every tick ② **Command object language** (same write entry for AI and player) ③ **Δv budget minimum of 3 constraints** (including "reserve for post-op re-circularization") ④ **Free interception (coasting) first** ⑤ **Plan–budget–deadline closed loop**, downgrade/forfeit if insufficient ⑥ **Threat criterion = "can the other side still shoot"** ⑦ **Per-weapon targeting + fire distribution round-robin `(module + distribution) % targetCount`** ⑧ Itinerary nodes (time + type + Δv ledger) ⑨ Doctrine as data (10 personas) + briefing narrative ⑩ Evaluation culture (log time/Δv/no-loss rate per scenario) | `FleetBrain`, `Command`, `MissionPlan`, `NpcDoctrine` Def, batch-runner metrics |
| **RimWorld native** | ① Hybrid paradigm of `ThinkNode_Priority` (**hard ordering**) and `PrioritySorter` (**scoring**) ② `Job/JobDriver` separation of "intent data ↔ execution state machine" ③ `Lord/LordJob` **StateGraph + Toil + Trigger** group-task semantics ④ `DutyDef` role-based decision subtrees ⑤ **`IncidentDef`/`IncidentWorker` threat spawning** (event-driven, native-compatible) ⑥ Faction hostility check `FactionUtility.HostileTo` | `MissionPlan` trigger semantics, `IncidentWorker` spawning NPC fleets, `FactionResolver` reuse |
| **Do NOT copy** | CDE's orbital math (ours is stronger: MJ port / rendezvous / ascent all in hand); BDA's KSP-specific pieces (SAS / terrain raycast / OnFlyByWire); any **code copying** (decompiled artifacts are idea reference only, no redistribution or copying) | — |

---

## 2. Layered Architecture (4 Layers + 1 Data Plane)

```
[Data Plane] NpcDoctrine (XML/Def): persona parameters × 10 to start
                │ read fresh each tick (stateless thin shell)
[L3 Org]     Faction layer: Doctrine assignment · Incident fleet spawning · mission dispatch (StateGraph semantics)
                │ Mission
[L2 Strat]   FleetBrain (one per fleet): maintain → gate → main decision (threat → target → plan → execute/downgrade)
                │ Command
[L1 Tact]    ShipBrain (one per ship): state machine + priority + throttle/hysteresis + targeting + countermeasures
                │ Command write (single write entry)
[L0 Exec]    Onboard control components: desired thrust/heading → thruster allocation → fire (existing action vocabulary + helm/console)
                ▲
[Perception] SensorManager contact view (existing [V3]) — sole input to L1/L2
```

- **Cadence**: hooks into the existing physics-step decision slot "**physics → capability plane → perception → decision**" (`SpaceGameComp.cs:1129-1145`, comment gate already reserved). No new timers: strategic and tactical brains each carry **re-decision throttling** (per BDA: normal 2–3 s, urgent 0.5 s).
- **State ownership**: ship intent lives on the ship (fields on `SpaceEntityGroup`, per existing [O5] admission criterion); fleet mission lives on the fleet; **brain objects themselves hold no state** (copy CDE thin shell — replayable, tunable, save-safe).

---

## 3. Command Language (Shared by AI and Player, Copying CDE's "Small Shared Port")

Trimmed from CDE's 7 commands + wired to our action vocabulary:

| # | Command | Parameters | Semantics | AI | Player |
|---|---|---|---|---|---|
| 1 | `机动` (Maneuver) | target point/direction | Desired thrust direction (separate payloads for thrust and heading) | ✔ | ✔ |
| 2 | `转向` (Turn) | desired heading (quaternion) | One-shot, auto-clears on arrival | ✔ | ✔ |
| 3 | `滚转` (Roll) | roll angle around longitudinal axis | Present aspect / thermal orientation | ✔ | ✔ |
| 4 | `交战` (Engage) | target (contact ID) + mode | Attack vector: close / hold range + weapons free (follows "homing" semantics, thrust uses our guidance core) | ✔ | ✔ |
| 5 | `散开` (Scatter) | — | Move away from friendly CoM, orthogonal to enemy-friendly CoM axis | ✔ | ✔ |
| 6 | `指向` (Point) | target | Point main weapon at target (our ships have arbitrary layouts, equivalent to CDE's "broadside") | ✘(reserve) | ✔ |
| 7 | `驻留` (Hold) | point/body | **Unique to us**: hover / station-keeping (existing `HoverCore` / analytic transport) | ✔ | ✔ |
| 8 | `电磁` (EM) | switch set | Active / silent / jam / decoy (existing `ActivePingEnabled`/`JammingEnabled`/`InjectDecoy`) | ✔ | ✔ |
| 9 | `发射` (Launch) | salvo count / munition type | Missile/drone launch (existing `AVM.IssueCommand`) | ✔ | ✔ |

Key point (copying CDE's core tradeoff): **AI uses only a few commands** (1/2/4/5/7/8/9); fine attitude trim stays in the execution layer and weapon arcs; **the player can issue the exact same commands to any NPC ship** (takeover/command experience, zero extra AI complexity).

---

## 4. L2 Strategic Layer (`FleetBrain`) — Mostly Copied from CDE

**Decision unit = fleet** (existing `SpaceEntityGroup` + constellation/formation relation). Three passes per tick (collapsing CDE's four passes):

1. **Maintenance pass**: split out "fuel-empty detachments" (copy `SplitOutShipsWithoutDeltaV`); entire fleet out of combat power or fuel → disband/retreat (copy Disband).
2. **Gating pass**: outside combat, stow weapons and reset radar/jammer switches (copy `DisableWeaponsOutsideOfCombat`).
3. **Main decision pass**:
   - Threat assessment → **target selection**: `score = tonnageWeight × (tonnage / max) + distanceWeight × (1 − distance / cap)` (copy CDE's two knobs); target must be "same body + type switch enabled"; plus BDA's **explicit assignment to prevent focus-fire pileups** (already assigned/engaged targets de-weighted).
   - **Plan**: generate/update itinerary — downgrade if insufficient (see below).
   - **Execute**: hand the first node's burn to `StartBurn` (atomic impulse port); rendezvous/intercept legs go through existing guidance registration.

**Plan object `MissionPlan` (copy CDE `Itinerary`)**:
- Node = `{ time, referenceFrame (body/fleet), type, Δv ledger, deadline }`; node types (trimmed from CDE 0/2/3/4 + paper mission table):
  `机动` (maneuver) · `交会友军` (rendezvous ally) · `拦截敌舰` (intercept enemy) · `监视/巡逻` (surveil/patrol) · `驻留` (hold) · `撤离` (withdraw).
- Replan = truncate subsequent nodes → loop adding nodes until feasible (copy `RegenerateTrajectoryAfter`); **auto-replan post-battle** (copy `OnFleetChanged`).

**Constraint mechanism (copy CDE's three-piece kit — the core of "disciplined like CDE")**:
- **Δv budget min of 3 constraints**: `min(remaining − (1 − instantBudget%) × original, totalBudget% × remaining, remaining − post-op re-circularization/return reserve)`, floored at 0.
- **Free first**: if coasting can reach it (per our existing rendezvous/transfer solver), do not burn.
- **Deadline**: node time exceeds mission deadline → report "too late" and downgrade (switch target / retreat), do not force-charge.

---

## 5. L1 Tactical Layer (`ShipBrain`) — Mostly Copied from BDArmory + CDE Targeting

**State machine (8 states, with throttling and hysteresis)**:

| State | Entry | Exit | Notes |
|---|---|---|---|
| 待命 Standby | Default | Has command / threat | — |
| 巡逻 Patrol | Mission node | Target spotted | Follows itinerary |
| 趋近 Approach | Target exists, out of range | In range / track lost | Uses CPA prediction (copy BDA) |
| 交战 Engage | In range & authorized | Target lost / ammo out / damaged | Per-weapon targeting + fire split |
| 规避 Evade | **Incoming impact time ≤ threshold** (CPA prediction, copy BDA's "cheapest winning maneuver" filter) | Threat cleared + min evade duration | Monotonic conservative state, no jitter |
| 撤离 Withdraw | Damage/ammo/fuel crosses line or retreat order | Disengaged + mission node | Retreat is also "planned" (uses itinerary) |
| 受损 Disabled | Hull/weapon damage over limit | Repaired (future) / abandoned | Self-preservation only, broadcast SOS (= detectable) |
| 驻留 Hold | Hold command | New command | Uses existing hover / analytic hold |

- Fixed priority (copy CDE if-chain spirit): **collision avoidance > evade > engage > approach > patrol/standby**.
- Re-decision throttle: normal 2–3 s, urgent 0.5 s, immediate refresh on command change (copy BDA).
- **Threat criterion**: primary criterion copies CDE's "**can the other side still shoot**" (has Δv + usable weapons), but we **weight by three-state contact** — ghost contacts count as "threat, de-weighted", lost tracks do not count (this is the first place we go "slightly above CDE").
- **Targeting pipeline (copy CDE)**: per-faction target board (BDA `TargetManager` pattern) → candidates → exclusions (arc/range/cover/friendly; friendly excepted only when on collision course with self) → **per-weapon target list** → **fire split round-robin `(weaponIndex + distributionIndex) % targetCount`**.
- **Check perception before firing**: reuse [V3] S3b funnel, replacing `PlayerCanSee` with "visible to our side" (same criterion, symmetric across factions).
- **Countermeasures (wired to our EM actions)**: jam/silent/decoy release by doctrine thresholds; copy CDE flare's three criteria (in-flight count < needed, threat present, effective) mapped to our decoy/jammer.

---

## 6. L3 Org Layer and Threat Spawning — Mostly Copied from RimWorld Native

- **Doctrine as data**: `NpcDoctrine` Def (XML), 10 presets to start (copying CDE persona list and parameter families, converted to our units):

| Doctrine Block | Parameters (copied from CDE, converted to our units) |
|---|---|
| Engagement doctrine | Engagement range factor, range exemptions (`NeverIgnoreRange` / excess ammo threshold / attackers only), **target priority order** (weapons/engines/tanks/radiators… mapped to our part categories), evade threshold, withdraw threshold, min evade duration |
| Intercept doctrine | **Δv budget%** (instant/total), `DistanceMaximum`, `TonnageWeightFactor`/`DistanceWeightFactor`, target-type toggles (capital/missile/drone → our ship classes) |
| Launch doctrine | In-flight waves, count per wave, reserve count, stagger distance, favorable-geometry-only flag |
| Countermeasure doctrine | In-flight decoy count, unmanned-targets-only flag, toggle thresholds |
| Global flags | Do not linger in gravity well, stow weapons outside combat, diplomatic-constraint flag |

- **Persona = narrative** (copy CDE packaging): each hostile commander gets a doctrine, briefing tells the player "this opponent leans cautious", turning counterplay from "read numbers" into "read the person".
- **Threat spawning = incidents** (RimWorld native): `IncidentDef`/`IncidentWorker` spawns NPC fleets (driven by native storyteller, naturally compatible with core events, difficulty curve, and faction relations); spawn immediately dispatches a mission (via L3 mission dispatch).
- **Group task semantics**: copy `LordJob`'s **StateGraph** (goal states + triggers), but **do not force-fit into Lord/Job** (space entities live outside Maps and are confirmed incompatible). ① Orbital layer uses our own small state-graph runner; ② only flagships that "want flesh and blood" get a pocket map + real crew + native Lord/Duty (optional, later phase).

---

## 7. Acceptance Criteria — Definition of "Slightly Above CDE" (Three Sentences)

1. **Equally capable, but contact-only**: complete intercept / engage / withdraw under the constraint that "AI can only read the perception layer" (CDE reads ground truth). ⇒ Under jamming/decoy deception, behavior **degrades properly** (chases ghosts, loses track, recovers) — a dimension CDE lacks.
2. **Equally disciplined**: Δv spent ≤ budget, deadline overruns = 0 (downgrades observed), "if you can't afford to fight, don't". ⇒ Batch runner logs CDE-style metrics: **time / Δv / survival rate / no-loss rate / enemy remaining**, one record per AI scenario.
3. **Commandable**: player can take over any NPC ship with the same command set (CDE also allows player-issued AI commands; we match symmetrically).

---

## 8. Phasing (First Cut Must Be Small)

| Phase | Content | Criterion |
|---|---|---|
| **0 · Interface** (near-zero new mechanics) | Command object + onboard command container (single write entry); decision hook wired into physics step sequence; a "hand-fed command" debug tool | Hand-written commands move, stop, fire, and toggle EM on a ship |
| **1 · Single-ship tactical brain** | 8-state FSM + throttle/hysteresis + threat criterion + per-weapon targeting + fire split + evade | Batch runner: 1v1 (NPC vs target) autonomous acquire → engage → evade → withdraw full chain |
| **2 · Fleet strategic brain** | Fleet as decision unit + 3 passes + 2-knob target selection + 3-constraint budget + free-first + deadline + simplified itinerary | Batch runner: NPC fleet intercepts maneuvering target; low-fuel/deadline **downgrades** observed |
| **3 · Org & threat spawning** | 10 `NpcDoctrine` Defs + Incident fleet spawning + mission dispatch + narrative packaging | Storyteller spawns NPC fleet via incident and completes mission chain (incl. retreat) |
| **4 · Evaluation & difficulty** | Metric logging + difficulty = parameter set + player-engagement balance | One CDE-style record per scenario; 3 difficulty tiers differ only in parameters |

**Recommended starting point**: Phase 0 + 1 (once done, you can watch "a ship that fights on its own" in-game).

---

## 9. Out-of-Scope List (This Round)

- Do not do: learning/RL, external sim environment (user adjudicated); "giant decision-layer component" ([D11]); NPC reading ground truth for target selection ([V3] red line).
- Defer: paper's **docking/boarding/disguise/stealth-lurking** (no matching gameplay yet); flagship pocket map + crew (Phase 3 optional); player fleet autopilot (`IsPlayerAIControlled`-style, easy late addition).
- Do not copy: closed-source code; decompiled artifacts are reference only (`D:\tmp\cde_full\`).

---

## 10. Three Decisions Needed Before Starting

1. **How many commands in the command language** (do all 9 in the table above enter Phase 1)?
2. **Decision hook**: give strategic/tactical brains their own lightweight driver each, or reuse the existing `AVM`/`RocketLaunchController` "registry + per-step closed loop" template? (Recommend the latter — zero new patterns.)
3. **Phase 1 scenario**: ship vs ship? Or "one NPC intercepting an unarmed player ship" (closer to CDE's show-of-force/patrol gameplay)?
