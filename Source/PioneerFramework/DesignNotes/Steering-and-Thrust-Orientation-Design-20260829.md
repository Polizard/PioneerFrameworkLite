> [English Translation](#english-translation)

---
design_type: design
created_at: 2026-08-29
---

# 操舵与推进朝向设计（PFL 手动机动链）

> 施工状态 2026-08-30：M-a ✅ → M-b ✅ → M-c ✅ → **D13 矢量 RCS ✅** → **D14 交会精度 ✅（游戏内验证通过：弱 RCS 下 dist 收敛正常）** → M-b2 ⬜ → M-d 收尾中（Release 编译通过、80+12 测试全绿）。**2026-09-06 增补 D15：无 Map 推进分类（全向 vs 主推方向型，导弹/火箭升格）。**
> 实现注记：① 自动对准是「burn 内部融合」而非独立前置状态（StartBurn 调用点零改动，未对准时 burn 只转不推，行为等价 D5）；② 显式转向机动（kind=Turn）与时间前滚未做，见 M-b2；③ 动作组按 def 级 `actionGroups` 掩码（逐引擎过滤手动指令），UI 编组后置；④「需有人操作」开关未实现（默认关）。

> 定位：给「单 part 船/空间站」补齐两个缺失维度——**转动**（魔法动量轮）与**推进朝向**（六方向引擎判定），并接入 KSP 式手动机动（操舵台 + 动作组）。
> 前置：dV 体系（burn / 机动队列 / 交会 / 轨道保持）全链已验证。本文在其上补朝向约束，**不改工质 / 推力数值模型**（ve·ṁ 体系原样保留）。

---

## 0. 目标与非目标

### 目标
- 船可以转动：动量轮**直接叠角速度**，不做转动惯量。
- 推进看朝向：Map 推进器区分**六方向**；机动与手动指令**只用能朝目标方向出力的引擎**。
- 矢量锥判定（默认 **10°** 半锥），机动对准判定放宽。
- 自动机动（机动队列 / 交会 burn）**先自动转向再点火**（SAS 式）；转向可作为**机动队列一等公民**显式排队并预留执行时间（D12）。
- 操舵台建筑解锁操舵 + **动作组**（1-9）按键绑定，KSP 式手动机动。
- 旋转**参与碰撞**：part 盒随 rotation 转成世界 AABB，slab / 扫掠检测照用。

### 非目标（本阶段不做）
- 转动惯量 / 扭矩物理。
- 动量轮耗电（操舵台与动量轮都不接电力闭环，功能解锁即生效）。
- 撞击角速度扰动（碰撞只做平移分离；角速度只由操舵 / 动量轮产生）。
- 无 Map **全向类**（穿梭机 / EVA / 无人机）的姿态约束——一律视为**全矢量**推进（主推方向型见 D15）。
- 推进器锥角差异之外的任何新推力模型（F = ve·ṁ 不变）。

---

## 1. 现状（为什么船缺这两样）

| 痛点 | 现状证据 |
|---|---|
| 推进不看朝向 | `StartBurn(dV)` 只存世界系方向（`SpaceEntityGroup`），每物理步 `pendingImpulse += burnDirection·dv`，推力大小取**全网络聚合**，不检查引擎能否朝该方向出力——侧着也能烧 |
| 引擎列表无方向 | `SpaceMapComp.RegisterEngine(def, ve, mf)` 按工质纯数值聚合；`thrusters` 列表仅用于喷焰表现 |
| 船不能转 | `OrbitState.rotation` 存在且已序列化，但全项目**无人消费**（3D 战斗视图拿速度方向当船头） |
| 碰撞盒不随旋转 | part AABB = `localPosition ± localBoundsSize/2`，世界轴对齐，无旋转参与 |

> 好消息：数学底座已就绪——`DVector3.Rotate` / `DQuaternion.AngleAxis` / 四元数乘法（`Base/Core/DVector3.cs`），转动积分可直接做。

---

## 2. 核心架构决策（2026-08-29 已收敛）

### D1 六方向坐标系
- 船体局部系：**Map +X → 船 +X，Map +Z → 船 +Z，船 +Y = 世界 Y**（地图是水平切片）。
- 推进器方向 = def 的 `thrustAxis`（六向枚举）+ 建筑 `Rot4`（XZ 四向随旋转映射；Up/Down 忽略 Rot4）。
- 这样上/下引擎在 2D 地图上也能摆，现有推进器 Def 只需补一个字段。

### D2 MapComp 引擎列表改造（per-axis 聚合）
- `IPropulsionSource` / 工质网络**契约不动**（dV、ve、工质消耗逻辑全保留）。
- `PropellantNetwork` 增加 `thrustByAxis[6]` / `flowByAxis[6]`，注册时按 (工质, 轴向) 记账；现有 Σ 聚合（`EffectiveVe` / `Thrust`）保留。
- burn 活动网络 = **轴向 ∩ 工质**双重过滤（与现有 `burnEnabledNetworks` 串联）。

### D3 旋转积分（魔法动量轮）
- group 新增 `DVector3 angularVelocity`（rad/s，序列化）+ `maxAngularRate` 限速。
- 每物理步：`rotation = DQuaternion.AngleAxis(|w|·dt, w) * rotation`。
- **并行只读纪律**：与 `pendingImpulse` 一致，rotation 更新走 `GroupPhysicsResult` 回传 + 主线程 `UpdateGroupOrbit` 统一施加。
- 大步长（物理步 2s）下角速度积分用多子步，避免肉眼可见跳变。

### D4 矢量锥 + 方向感知推力
- 每个推进器一个锥角（def 字段，**默认 10°** 半锥）。
- 统一方向查询：`GetThrustAlong(dir, rotation, coneCos, propellantFilter)`：
  - Map 源：遍历 6 轴，`dot(worldAxis, dir) ≥ cos(锥)` 的引擎聚合出力；
  - 全矢量源（无 Map）：直接返全部网络聚合。
- **机动 burn 以主推进方向引擎为主**，矢量锥内其它轴向引擎辅助出力。
- 手动平移（6 向键控）与自动 burn 走**同一个**方向感知函数。

### D5 自动对准 + 点火状态机（Align 执行器）
- 机动点火不再直接 `StartBurn`，先进入 `Align → Burn → End` 状态机：
  - **Align**：每物理步算最短旋转（`axis = cross(mainAxisWorld, burnDir)`），按 `maxAngularRate` 限速逼近；夹角 ≤ 10°（锥角）→ 进入 Burn；
  - **Burn**：现有逻辑，活动网络只取锥内主方向引擎；
  - 状态字段 `pendingAlignDir`（待对准的 burnDir，序列化）。
- **Align 执行器 = 转向机动（D12）与自动对准兜底共用**。
- 自动对准本质是**消旋控制器**，顺带把残余角速度拉回零。

### D6 无 Map 全向类（默认，现状）
- **默认**无 Map 实体 = 全向（穿梭机 / EVA / 无人机）：没有地图没有引擎朝向 → 视为内置 RCS / 动量轮，**任意方向可推力**，无姿态约束。
- `GetThrustAlong` 对全向源直接返回全网络聚合 → 跳帮引导零改动。
- 主推方向型（导弹 / 火箭）不在本决策内，见 **D15**。

### D7 操舵台建筑 + 动作组
- 新建筑 `CompSteeringConsole`（ThingDef `designationCategory=Power`，按项目约定）。
- **打开方式**：选中建筑 → Gizmo「打开操舵」→ `Window_Steering`（沿用项目 `CompGetGizmosExtra` + `Command_Action` 开窗模式，同 CompShuttleDock）。
- **激活条件**：船上存在 ≥1 台完好操舵台 → 激活；**「需有人操作」设置默认关**——开启后需指派 pawn 站台操作（对齐 SOS2 舰桥分工；工作类型可后置）。
- **界面形态**：独立窗口、**HUD 样式**（半透明紧凑、默认贴屏幕角落、可拖动/收放）；打开时吞键（`Event.current` KeyDown/KeyUp），ESC 关闭释放。
- **键位（固定，UI 图示标出）**：
  - 平移：W/S/A/D + R/F（6 向，按住持续出力）；
  - 旋转：Q/E 滚转 + 方向键偏航/俯仰，动量轮直设角速度；
  - 动作组 1-9：引擎编组、按键切换武装。
- 窗口内容：姿态区（当前朝向 vs 顺向/法向夹角、角速度、SAS 目标）、平移区（各轴可用推力实时显示）、旋转区（角速度指示）、主推进方向 6 向单选（**默认 = 推力最大轴向**）、动作组列表（武装状态/总推力）、手动 SAS（对准顺向/逆向/法向/反法向/自定义，复用 Align 执行器）。
- **动作组只影响手动指令**；自动 burn 用主方向锥内全部引擎（不受动作组限制）。

### D8 旋转参与碰撞
- 新增 `GetPartWorldAABB(part, rotation)`：局部半尺寸经 rotation 各轴取绝对值合成世界 AABB，`partMin/partMax` 计算点（CombatManager 命中 / 扫掠检测）统一替换。
- slab / 扫掠膨胀盒 / 分离逻辑不变。

### D9 动量轮不耗电
- 操舵台与动量轮均不接电力闭环；功能解锁即生效。

### D10 输入打断即清空
- **任何手动操舵输入（平移 / 旋转键）→ 清空 `plannedManeuvers` + 取消交会 / 接近引导 + 中止当前 Align/Burn**。
- "手动接管"语义单一、可预测（与现有 `ClearRendezvousGuidance` 玩家接管哲学一致，只是从"规划机动"升级为"任何输入"）。

### D11 撞击不给角速度扰动
- 碰撞只做平移分离（现状）；角速度只由操舵 / 动量轮产生。避免连续碰撞累积乱转，省去偏心 × 冲量的合成逻辑。

### D12 转向机动 = 机动队列一等公民（带时间预留）
- `PlannedManeuver` 加 `kind`：`Burn`（现有）| `Turn`（新增）。
  - **Turn 无 dV、不耗工质、不改轨道**，纯姿态机动，只占用时间。
  - Turn 参数：主推进轴对准的世界方向（预设：顺向 / 逆向 / 法向 / 反法向 + 自定义向量；MVP 先做预设）。
- **时间前滚**：转向时长 = 夹角 / maxAngularRate（线性限速可精确估算）。从当前时刻起每段机动有估算时长（Turn = 转向时长，Burn = 燃烧时长），顺序执行；Turn 完成 → 下一段 Burn 直接点火（已对准）。
- **冲突处理**：插入 / 编辑转向时，**在"机动仍可执行"的前提下**，后续 burn 节点时刻整体后移转向时长；若后移导致机动不可执行（如撞行星保护触发、交会到达时刻锁定）→ 拒绝 / 提示，不动节点。
- **自动对准兜底**：burn 前未排显式转向时，自动生成隐式转向（对准 burnDir），UI 可见可改；**显式转向优先覆盖**兜底。

### D13 矢量 RCS（副网络，微调专用）—— 2026-08-30 新增
- **问题**：交会精度下降——修正 burn 走主引擎需先对准（≤5°/s 转向，最多 ~18s），期间 `HasActiveBurn` 冻结引导闭环（`if (group.HasActiveBurn) continue`），修正方向过期。
- **推进器分类**：`CompProperties_Thruster.isVectoredRcs`（bool）。RCS = **全矢量**（任意方向 = Σ RCS 推力，免对准/免锥），推力小、比冲中等（ve≈4500 液氢、流率 1kg/s）。
- **聚合拆分**（SpaceMapComp）：主引擎进 per-axis（六向判定）；RCS 进独立聚合 `RcsTotalThrust` + 网络级 `RcsThrust/RcsFlow`（不参与主引擎六向）。
- **分发规则**：
  | 场景 | 用哪个 | 对准 |
  |---|---|---|
  | 交会/接近修正（**小修正**：RCS 可在 ~15s 内烧完）| **RCS**（`burnUseRcs=true`）| 无（全矢量，跳过 AlignMainAxis）|
  | 交会/接近修正（**大修正**：RCS 太慢）| **主引擎** | 现逻辑 |
  | 手动操舵平移 | RCS 全矢量 + 主引擎锥内（合并）| 无 |
  | 机动队列大 burn | 主 | 现逻辑 |
  | 无 RCS / RCS 工质尽 | 回退主 | 现逻辑 |
- **修正 burn 网络**：`burnEnabledNetworks = rendezvousUseNetworks`（任务网络），修复沿用上一段机动残留过滤的隐患。
- **教训（2026-08-30）**：最初全部修正走 RCS 反而更差——RCS 推力小（9kN vs 主 45kN），大修正（终端 4446 m/s）用 RCS 要烧 ~20 分钟，期间 `HasActiveBurn` 冻结引导 → 修正全过期 → 死循环。**分发必须按修正量分级：RCS 只做能快速烧完的小修正，大修正走主引擎。**

### D14 交会精度修复（预对准 + 修正打断重烧）—— 2026-08-30
- **问题复盘**：分层后仍差。日志实证三层根因：① 出发 burn 先对准（≤18s）再烧 140s，dV 质心后移 → 初始 miss 2565km；② 修正 burn 期间引导被 `HasActiveBurn` 冻结 → 修正过期；③ 终端消速大（Lambert 只保证到点位置不保证到点速度），被①②放大。
- **D14.1 预对准（前瞻）**：机动可行性通过后、点火前 coasting 段就按机动 dV 方向提前转向主推进轴（`group.pendingAlignDir` + coasting AlignMainAxis）。点火时已对准 → burn 准时居中，初始 miss 恢复。队列空 / 手动接管清 pendingAlignDir。
- **D14.2 修正打断重烧**：`burnIsCorrection` 标记引导修正 burn；引导检查不再被修正 burn 冻结（机动 burn 仍不打断）。烧中重评估：新解 < 死区 → 中断（防过烧）；新解方向与当前偏差 >30° → EndBurn 重烧；否则继续当前烧（避免重复对准）。
- **D14.3 终端消速提前（动态终端窗口）**：日志实证 tof 从 10125s 直接到 45s——巡航 Lambert 只修位置（miss<2km 后 on-course 零烧巡航 ~10080s），到点前 60s 才进终端，4.4km/s 相对速度根本来不及消。改为：终端判定 = 固定 60s **或**「消相对速度所需时间（relVel/a_max）+60s 余量」已逼近剩余时间 → 提前进终端消速，烧中由 D14.2 打断重烧持续精修。
- **D14.4 巡航预对准（终端预姿态）**：出发 burn 完成后船停在出发姿态，终端点火时要从旧姿态转 ~180°（死区叠 4km/s 消速必炸）。改为：引导激活且无 burn 时，每物理步持续对准「目标到达速度 − 本船速度」方向（终端消速方向代理）；修正 burn 点火时由 burn 内部 AlignMainAxis 临时覆盖，烧完自动回归。终端点火时已对准 → 无转向死区。
- **D14.5 终端 = 第二次主推（最终形态，验证通过）**：① 终端 dv = 主引擎全力消速 `vTarget − vShip`（4.4km/s 级主机动）；② **入场门控 = 刹车距离 `relVel²/2aMain`**——过早入场会停短（~1000km），过晚会冲过；③ 速度匹配但距离仍大时补位置收敛（`dr/tof` 轨迹整形）；④ 结论：4.4km/s 相对速度不是"飞掠"，就是第二次主推本身，必须作为主引擎大烧执行。
- **RCS 不参与**：主引擎六向判定、自动对准、动作组只过滤手动指令（自动修正 burn 不受动作组限制）。

### D15 无 Map 推进分类（全向 vs 主推方向型）—— 2026-09-06 新增
> 背景：此前 D6 把一切无 Map 实体当全矢量。导弹 / 火箭是单主引擎体，物理上只能沿体轴推——把无 Map 实体分两类，导弹 / 火箭升格为"主推方向型"。

| 类 | 成员（2026-09-06 定） | 推力约束 | 姿态 |
|---|---|---|---|
| **全向**（D6，默认） | 穿梭机 / EVA / 无人机（将来） | 任意方向（全矢量，现分支） | 无姿态约束（不参与本机制） |
| **主推方向型** | **导弹**（领弹 + 解离子弹）/ **火箭**（发射 / 上升 / 受控返回段）| 主网只沿 body 局部主推轴（默认 -Z，`mainAxisLocal` 可配）**锥角内**出力 + **可选弱 RCS 副网**（`PropulsionData.isVectoredRcs=true`，全矢量小推力）| **魔法动量轮旋转对准**（限角速度、不耗工质）|

- **语义 = Map 主引擎分支的同构搬移**：主推型 burn 前需对准；夹角 > 锥角（默认 10°，Def 可配）→ 该物理步**只转不推、不耗工质**（同 [ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L751-L759) Map 分支的"未对准先转"）；对准后才出力。姿态用魔法动量轮（角速度直设、限 `MaxAngularRate`，导弹可配更高转向率）。
- **弱 RCS 副网（2026-09-06 增补）**：主推方向型可同时带 `PropulsionData.isVectoredRcs=true` 的小推力**全矢量**副网（D13 同构）。选网规则（ComputeGroupPhysics 无 Map 分支）：全向 = 主网 + RCS 全开；主推已对准 = 主网出力（RCS 保留），主网尽 → RCS 兜底；主推未对准 = 主网等待转向 + RCS 小推力修正（RCS 烧尽不误终结仍待对准的 burn）。约束：同一实体内主网与 RCS **必须异 PropellantDef**（同工质消耗口径无法区分）。
- **代码缺口（2026-09-06 已落地 ✅）**：`AlignMainAxis` 解 Map 依赖 + `SpaceEntity.mainAxisLocal`（null=全向，ScribeNullable 序列化）+ `GetMainThrustWorldAxis` 按源取轴 + `ComputeGroupPhysics` 无 Map"主推型/RCS 选网"子分支——已实现并 0 错误编译、80+21 测试通过。
- **声明方式**：no-map 实体不声明主推轴 → 默认全向（向后兼容）。实体级 `mainAxisLocal`（默认 null = 全向）+ PropulsionData `isVectoredRcs`（默认 false = 主引擎）。
- **影响（同步引用文档）**：
  - 导弹（导弹系统设计 2026-08-30）：torch / 变轨 burn 均轴向 + 需对准 → 制导 = "转向 + 点火"两相，把转向时间计入收敛（原"免对准全矢量"表述作废）；
  - 火箭（火箭发射设计 2026-08-31）：发射 / 上升 / 受控返回控制器目前 `burnUseRcs=true` 免对准 → 需改轴向语义（若规划 dv 恒沿轴向则只需初始对准一次）；
  - 姿态即碰撞姿态：主推型长 body 沿推力/速度方向（顺向）→ 碰撞/命中面小，默认该朝向合理。
- **待游戏内验证** 🟡：主推型 no-map 对准-点火时序、锥角边界、转向耗时对制导收敛的影响（并入导弹验收）。

---

## 3. 改动点清单（文件级）

| 文件 | 改动 |
|---|---|
| `Base/Core/SpaceEntityGroup.cs` | `angularVelocity`、`maxAngularRate`、`pendingAlignDir`（序列化）；`GetWorldAxis(localAxis)`；rotation 积分；Align 状态机字段；`PlannedManeuver.kind`（Burn/Turn）+ 转向目标参数 |
| `Base/MapComp/SpaceMapComp.cs` | `ThrustAxis` 枚举；`PropellantNetwork` per-axis 聚合；`GetThrustAlong`；`mainThrustAxis`（序列化，默认未设置→推力最大轴向） |
| `Base/Buildings/CompThruster.cs` | `Props.thrustAxis`（**默认 Back**，旧存档兼容）+ Rot4 映射；注册时带轴向 |
| `Base/Game/SpaceGameComp.cs` | 机动点火改走 Align→Burn 状态机；burn 活动网络按方向过滤；队列执行按段前滚（Turn 完成后接 Burn）；操舵指令入口（平移/旋转写 group 状态） |
| `Base/Orbital/ManeuverPlanner.cs` | 转向时长估算（夹角/maxAngularRate）；时间线前滚：后续 burn 节点后移 + 可行性校验（撞行星/交会到达时刻锁定） |
| `Base/Orbital/ManeuverQueueWindow.cs` | 插入/编辑转向机动 UI；每段时长显示；时间线上标记转向段 |
| `Combat/CombatManager.cs` | `GetPartWorldAABB(part, rotation)` 替换 partMin/partMax 计算点 |
| `Base/Buildings/CompSteeringConsole.cs`（新） | 操舵台 Comp：存在检测、「需有人操作」开关判断、Gizmo 开窗 |
| `Base/Debug/Window_Steering.cs`（新） | 操舵 HUD 窗口（半透明/可拖/收放）：平移/旋转固定键捕获、主推进方向单选、动作组 1-9、手动 SAS |
| `1.6/Defs/Things/Buildings_Steering.xml`（新） | 操舵台 ThingDef（`designationCategory=Power`） |
| `1.6/Defs/Things/Buildings_Thrusters.xml` | 推进器补 `thrustAxis`（化学/核热默认 Back，另配 1-2 个横向/垂直变体做验证） |

---

## 4. 关键数值与约定

- **矢量锥**：默认 10° 半锥（`cos(10°)≈0.985`），推进器 def 可覆盖（如离子推进可给更宽锥）。
- **maxAngularRate**：默认暂定 ~5°/s，实现时按游戏内手感调（无转动惯量，限速即手感）。
- **转向时长** = 夹角 / maxAngularRate（旋转线性限速，规划可精确估算；Turn 机动的时间预留依据）。
- **动作组语义**：只过滤手动指令；自动 burn 用主方向锥内全部引擎。
- **「需有人操作」设置**：默认关；开启后需指派 pawn 站台操作（工作类型后置）。
- **主推进方向默认值**：未设置时取 `thrustByAxis` 最大轴向；操舵台 UI 可改，改后序列化到 SpaceMapComp。
- **旧存档兼容**：新字段全部带默认值；旧推进器 `thrustAxis` 缺省 = Back（全船引擎视为船尾主推进，行为与现状一致）。

---

## 5. 施工顺序与验收

### M-a 朝向地基
- `ThrustAxis` 枚举 + 六向坐标系映射；group `angularVelocity` 积分；`rotation` 真实消费（渲染 / 碰撞 AABB 接入）。
- 验收：3D 战斗视图能看到船按 rotation 朝向；旋转后碰撞盒正确（旋转命中验证可复用定向能 T4 场景的 Z 轴 45° 船）。

### M-b 方向感知
- CompThruster axis + MapComp per-axis 聚合 + `GetThrustAlong` + burn 方向过滤 + Align→Burn 状态机 + **转向机动（kind=Turn）与时间前滚**。
- 验收：机动队列执行时先自动转向再点火（日志 `[Align]` 对准→`[Burn]`）；侧向机动被矢量锥拒绝或辅助出力正确；显式排转向 → burn 节点按转向时长后移且顺序执行（Turn 完成才点火）；未排转向 → 隐式自动对准兜底生效。

### M-c 操舵台
- 建筑 + 操舵窗口 + 动作组 + 手动指令（平移 / 旋转 / 手动 SAS）。
- 验收：操舵台建好后可开窗；按键平移方向正确（沿船轴世界方向出 Δv）；旋转即时生效；任意按键打断自动机动。

### M-d 收尾
- 存档兼容验证（旧船读档：rotation 保留、推进器默认 Back、主推进自动推导）。
- 互斥测试：手动输入 vs 自动 burn / 交会引导。

---

## 6. 待游戏内验证 🟡

> 测试入口：CompDebugShipSpawner Gizmo「**部署操舵测试场景**」（自动开操舵 HUD + 详细操舵日志）；日志开关 Gizmo「**详细操舵日志**」（`SpaceGameComp.DebugDetailedSteering`）。
> 日志链：`[SteerTest]`（场景就绪 + 六向推力/主推进轴/RCS/工质）→ 自动机动 `[Align]`（对准开始 → 对准中 30 tick/条 → 对准完成进入 burn）→ `[Burn]`（burn 结算）→ 手动操舵 `[Steer]`（平移 dir/推力/流率/rcs/实际推进 · 旋转 ω · SAS→target，10 tick/条）→ `[Steer]` 手动接管清队列 → 修正 burn `[Guidance] ... rcs=True`。

- **D13 验证**：交会/接近修正 burn 日志 `[Guidance] ... rcs=True`（无转向死区，修正即时）；手动平移任意方向均有推力（RCS 全矢量）；RCS 工质耗尽后修正回退主引擎（rcs=True 但走 Align）。

- 自动对准在 180° 调头（burnDir 与主推进轴反向）下的最短旋转路径正确、无绕远。
- 显式转向机动排队执行：时间线前滚下 burn 节点后移正确；后移导致不可执行（撞行星/交会到达时刻锁定）时拒绝/提示。
- 大步长物理步（2s）下旋转积分平滑性（子步数调参）。
- 旋转中撞船：AABB 随 rotation 更新，分离逻辑无异常。
- 操舵 HUD 窗口的键捕获（`Input.GetKey` + `Event.current`）、拖动/收放表现、与 RimWorld 相机键冲突排查。
- 动作组开关与手动平移的过滤行为（离子引擎 `actionGroups=1` 武装/解除后 [Steer] 平移推力变化）。
- 「需有人操作」开关打开后的行为（若本期实现）。

---

## English Translation

# Steering and Thrust Orientation Design (PFL Manual Maneuver Chain)

> Implementation status 2026-08-30: M-a ✅ → M-b ✅ → M-c ✅ → **D13 Vectored RCS ✅** → **D14 Rendezvous Precision ✅ (verified in game: dist converges properly under weak RCS)** → M-b2 ⬜ → M-d wrapping up (Release build passes, 80+12 tests green). **2026-09-06 addition D15: Mapless propulsion classification (omnidirectional vs main-thrust directional; missiles/rockets promoted).**
> Implementation notes: (1) Auto-alignment is "fused inside burn" rather than a separate precondition state (zero changes to `StartBurn` call sites; while unaligned, burn rotates only without thrusting, behaviorally equivalent to D5); (2) explicit turn maneuver (`kind=Turn`) and time roll-forward are not yet implemented, see M-b2; (3) action groups use def-level `actionGroups` mask (per-engine filtering for manual commands), UI grouping deferred; (4) "requires operator" toggle not implemented (defaults off).

> Positioning: Add two missing dimensions to "single-part ship/space station" — **rotation** (magic reaction wheels) and **thrust orientation** (6-axis engine check), and integrate KSP-style manual maneuvering (steering console + action groups).
> Prerequisites: dV system (burn / maneuver queue / rendezvous / station-keeping) full chain verified. This doc adds orientation constraints on top **without changing the propellant / thrust numeric model** (`ve·ṁ` system kept as-is).

---

## 0. Goals and Non-Goals

### Goals
- Ships can rotate: reaction wheels **add angular velocity directly**, no moment of inertia.
- Thrust respects orientation: Map thrusters distinguish **6 directions**; maneuvers and manual commands **only use engines capable of thrusting toward the target direction**.
- Vector cone check (default **10°** half-cone), relaxed alignment check for maneuvers.
- Automatic maneuvers (maneuver queue / rendezvous burn) **auto-align before ignition** (SAS-style); turns can be explicitly queued as **first-class citizens of the maneuver queue** with reserved execution time (D12).
- Steering console building unlocks steering + **action groups** (1-9) keybindings, KSP-style manual maneuvering.
- Rotation **participates in collisions**: part boxes rotate into world AABBs; slab / swept detection still apply.

### Non-Goals (Not in This Phase)
- Moment of inertia / torque physics.
- Reaction wheel power draw (neither steering console nor reaction wheels connect to power loop; unlocked and active immediately).
- Collision-induced angular velocity perturbation (collisions only separate translationally; angular velocity comes only from steering / reaction wheels).
- Attitude constraints for mapless **omnidirectional class** (shuttles / EVA / drones) — always treated as **full-vector** thrust (main-thrust directional class see D15).
- Any new thrust model beyond thruster cone-angle differences (`F = ve·ṁ` unchanged).

---

## 1. Current State (Why Ships Lack These Two Features)

| Pain Point | Evidence |
|---|---|
| Thrust ignores orientation | `StartBurn(dV)` stores only world-space direction (`SpaceEntityGroup`); every physics step `pendingImpulse += burnDirection·dv`, thrust magnitude takes **full network aggregate** without checking if engines can push that way — can burn sideways |
| Engine list has no direction | `SpaceMapComp.RegisterEngine(def, ve, mf)` aggregates purely numerically by propellant; `thrusters` list is only for plume visuals |
| Ships cannot rotate | `OrbitState.rotation` exists and is serialized, but **nothing in the project consumes it** (3D battle view uses velocity direction as nose) |
| Collision box ignores rotation | part AABB = `localPosition ± localBoundsSize/2`, world axis-aligned, rotation ignored |

> Good news: math foundation is ready — `DVector3.Rotate` / `DQuaternion.AngleAxis` / quaternion multiplication (`Base/Core/DVector3.cs`), so rotation integration can be built directly.

---

## 2. Core Architecture Decisions (Converged 2026-08-29)

### D1 Six-Direction Coordinate System
- Ship local frame: **Map +X → ship +X, Map +Z → ship +Z, ship +Y = world Y** (map is a horizontal slice).
- Thruster direction = def `thrustAxis` (6-direction enum) + building `Rot4` (XZ 4 directions map with rotation; Up/Down ignore Rot4).
- Allows placing Up/Down engines on a 2D map; existing thruster Defs just need one added field.

### D2 MapComp Engine List Refactor (per-axis aggregation)
- `IPropulsionSource` / propellant network **contract unchanged** (dV, ve, propellant consumption logic preserved).
- `PropellantNetwork` adds `thrustByAxis[6]` / `flowByAxis[6]`, tallied by (propellant, axis) on registration; existing Σ aggregates (`EffectiveVe` / `Thrust`) kept.
- Active burn networks = **axis ∩ propellant** double filter (chained with existing `burnEnabledNetworks`).

### D3 Rotation Integration (Magic Reaction Wheels)
- Group adds `DVector3 angularVelocity` (rad/s, serialized) + `maxAngularRate` speed cap.
- Every physics step: `rotation = DQuaternion.AngleAxis(|w|·dt, w) * rotation`.
- **Parallel read-only discipline**: like `pendingImpulse`, rotation updates return via `GroupPhysicsResult` + applied centrally by main thread `UpdateGroupOrbit`.
- Under large steps (physics step 2s), integrate angular velocity with multiple sub-steps to avoid visible jumps.

### D4 Vector Cone + Direction-Aware Thrust
- Each thruster has a cone angle (def field, **default 10°** half-cone).
- Unified direction query: `GetThrustAlong(dir, rotation, coneCos, propellantFilter)`:
  - Map source: iterate 6 axes, aggregate engines where `dot(worldAxis, dir) ≥ cos(cone)`;
  - Full-vector source (no Map): directly return all-network aggregate.
- **Maneuver burns primarily use main-thrust-direction engines**, assisted by other axes within the vector cone.
- Manual translation (6-way keys) and auto burn go through the **same** direction-aware function.

### D5 Auto-Align + Ignition State Machine (Align Executor)
- Maneuver ignition no longer calls `StartBurn` directly; first enters `Align → Burn → End` state machine:
  - **Align**: every physics step computes shortest rotation (`axis = cross(mainAxisWorld, burnDir)`), approaches capped at `maxAngularRate`; angle ≤ 10° (cone angle) → enter Burn;
  - **Burn**: existing logic, active networks only include main-direction engines within cone;
  - State field `pendingAlignDir` (burnDir awaiting alignment, serialized).
- **Align executor = shared by turn maneuvers (D12) and auto-align fallback**.
- Auto-align is essentially a **despin controller**, also driving residual angular velocity back to zero.

### D6 Mapless Omnidirectional Class (Default, Current)
- **Default** mapless entity = omnidirectional (shuttle / EVA / drone): no map, no engine orientation → treated as built-in RCS / reaction wheels, **thrust in any direction**, no attitude constraint.
- `GetThrustAlong` returns full-network aggregate directly for omnidirectional sources → zero changes to boarding guidance.
- Main-thrust directional class (missiles / rockets) is outside this decision; see **D15**.

### D7 Steering Console Building + Action Groups
- New building `CompSteeringConsole` (ThingDef `designationCategory=Power`, per project convention).
- **Opening**: select building → Gizmo "打开操舵" → `Window_Steering` (follows project `CompGetGizmosExtra` + `Command_Action` pattern, same as CompShuttleDock).
- **Activation**: ≥1 intact steering console on ship → active; **"requires operator" toggle defaults off** — when enabled, requires an assigned pawn at the console (aligned with SOS2 bridge roles; job type deferred).
- **UI form**: standalone window, **HUD style** (semi-transparent compact, docked to screen corner by default, draggable/collapsible); swallows keys when open (`Event.current` KeyDown/KeyUp), ESC closes and releases.
- **Keybindings (fixed, labeled on UI diagram)**:
  - Translation: W/S/A/D + R/F (6-way, hold for continuous thrust);
  - Rotation: Q/E roll + arrow keys yaw/pitch, reaction wheels set angular velocity directly;
  - Action groups 1-9: engine groups, toggle armed state with number keys.
- Window contents: attitude section (current heading vs prograde/normal angles, angular velocity, SAS target), translation section (real-time available thrust per axis), rotation section (angular velocity indicator), main thrust direction 6-way radio (**default = highest-thrust axis**), action group list (armed state / total thrust), manual SAS (align prograde/retrograde/normal/antinormal/custom, reuses Align executor).
- **Action groups affect manual commands only**; auto burn uses all engines within the main direction cone (not restricted by action groups).

### D8 Rotation Participates in Collisions
- Add `GetPartWorldAABB(part, rotation)`: transform local half-sizes with absolute values of rotation axes into world AABB; replace all `partMin/partMax` calculation sites (CombatManager hit / swept checks).
- Slab / swept inflated box / separation logic unchanged.

### D9 Reaction Wheels Draw No Power
- Neither steering console nor reaction wheels connect to the power loop; unlocked and active immediately.

### D10 Input Interrupts and Clears
- **Any manual steering input (translation / rotation key) → clears `plannedManeuvers` + cancels rendezvous/approach guidance + aborts current Align/Burn**.
- Single, predictable "manual takeover" semantics (consistent with existing `ClearRendezvousGuidance` player-takeover philosophy, upgraded from "plan maneuver" to "any input").

### D11 Collisions Do Not Add Angular Velocity
- Collisions only separate translationally (status quo); angular velocity comes only from steering / reaction wheels. Avoids runaway tumbling from consecutive collisions and skips eccentricity × impulse math.

### D12 Turn Maneuver = First-Class Maneuver Queue Citizen (With Reserved Time)
- `PlannedManeuver` adds `kind`: `Burn` (existing) | `Turn` (new).
  - **Turn has no dV, consumes no propellant, does not change orbit** — pure attitude maneuver occupying time only.
  - Turn parameter: world direction to align main thrust axis to (presets: prograde / retrograde / normal / antinormal + custom vector; presets first in MVP).
- **Time roll-forward**: turn duration = angle / maxAngularRate (linear rate cap allows exact estimation). From current time onward, each maneuver segment has an estimated duration (Turn = turn duration, Burn = burn duration), executed sequentially; Turn complete → next Burn ignites directly (already aligned).
- **Conflict handling**: when inserting / editing a turn, **if the maneuver remains executable**, subsequent burn node times shift back by the turn duration; if shifting makes it unexecutable (e.g., planet collision protection triggers, rendezvous arrival time locked) → reject / warn, leave nodes untouched.
- **Auto-align fallback**: when no explicit turn is queued before a burn, an implicit turn is auto-generated (align to burnDir), visible and editable in UI; **explicit turns override** the fallback.

### D13 Vectored RCS (Secondary Network, Fine-Tuning Only) — Added 2026-08-30
- **Problem**: Rendezvous precision degraded — correction burns used main engines requiring alignment first (≤5°/s turn, up to ~18s), during which `HasActiveBurn` froze the guidance loop (`if (group.HasActiveBurn) continue`), causing correction directions to go stale.
- **Thruster classification**: `CompProperties_Thruster.isVectoredRcs` (bool). RCS = **full-vector** (any direction = Σ RCS thrust, no alignment / no cone), low thrust, medium Isp (ve≈4500 LH2, flow rate 1kg/s).
- **Aggregation split** (`SpaceMapComp`): main engines go into per-axis (6-way check); RCS goes into separate aggregate `RcsTotalThrust` + network-level `RcsThrust/RcsFlow` (excluded from main engine 6-way).
- **Dispatch rules**:
  | Scenario | Which to Use | Alignment |
  |---|---|---|
  | Rendezvous/approach correction (**small**: RCS finishes in ~15s) | **RCS** (`burnUseRcs=true`) | None (full-vector, skip AlignMainAxis) |
  | Rendezvous/approach correction (**large**: RCS too slow) | **Main engines** | Existing logic |
  | Manual steering translation | RCS full-vector + main engines in cone (combined) | None |
  | Maneuver queue large burn | Main | Existing logic |
  | No RCS / RCS propellant depleted | Fallback to main | Existing logic |
- **Correction burn networks**: `burnEnabledNetworks = rendezvousUseNetworks` (mission networks), fixing a latent bug that inherited stale filters from the previous maneuver.
- **Lesson (2026-08-30)**: Initially routing all corrections to RCS made things worse — RCS thrust is low (9kN vs main 45kN), so a large correction (terminal 4446 m/s) takes ~20 min on RCS while `HasActiveBurn` freezes guidance → corrections expire → infinite loop. **Dispatch must be tiered by correction magnitude: RCS handles only small fast corrections; large corrections use main engines.**

### D14 Rendezvous Precision Fix (Pre-Align + Interrupt-Reburn Correction) — 2026-08-30
- **Root cause review**: Still poor after tiering. Logs proved three layered causes: (1) departure burn aligned first (≤18s) then burned 140s, shifting dV centroid back → initial miss 2565km; (2) during correction burns guidance was frozen by `HasActiveBurn` → corrections went stale; (3) terminal braking was huge (Lambert guarantees arrival position only, not velocity), amplified by (1) and (2).
- **D14.1 Pre-align (look-ahead)**: Once maneuver feasibility passes, during coasting before ignition, pre-rotate main thrust axis toward maneuver dV direction (`group.pendingAlignDir` + coasting AlignMainAxis). Already aligned at ignition → burn centered on time, initial miss restored. Empty queue / manual takeover clears `pendingAlignDir`.
- **D14.2 Correction interrupt-reburn**: `burnIsCorrection` flags guidance correction burns; guidance checks are no longer frozen by correction burns (maneuver burns still uninterrupted). Mid-burn re-evaluation: new solution < deadband → abort (prevent overburn); new solution direction >30° from current → EndBurn and reburn; otherwise continue current burn (avoid repeated re-alignment).
- **D14.3 Early terminal braking (dynamic terminal window)**: Logs showed tof jumping from 10125s straight to 45s — cruise Lambert only corrects position (on-course zero-burn coast ~10080s once miss<2km), entering terminal only 60s before arrival, far too late to kill 4.4km/s relative velocity. Changed to: terminal check = fixed 60s **or** "time needed to kill relative velocity (relVel/a_max) + 60s margin" approaching remaining time → enter terminal braking early, continuously refined mid-burn by D14.2 interrupt-reburn.
- **D14.4 Cruise pre-align (terminal pre-attitude)**: After departure burn, the ship stayed in departure attitude; at terminal ignition it had to turn ~180° (dead zone + 4km/s braking blew up). Changed to: when guidance is active with no burn, every physics step continuously aligns toward "target arrival velocity − ship velocity" (proxy for terminal braking direction); temporarily overridden by AlignMainAxis inside burn during correction burns, resuming automatically after burn. Already aligned at terminal ignition → zero turn dead zone.
- **D14.5 Terminal = second main burn (final form, verified)**: (1) terminal dv = full main-engine braking `vTarget − vShip` (4.4km/s-class main maneuver); (2) **entry gate = braking distance `relVel²/2aMain`** — entering too early stops short (~1000km), too late overshoots; (3) when velocity matches but distance remains large, add position convergence (`dr/tof` trajectory shaping); (4) conclusion: 4.4km/s relative velocity is not a "flyby", it is the second main burn itself and must execute as a main-engine burn.
- **RCS excluded**: Main engine 6-way check, auto-align, and action groups filter manual commands only (auto correction burns ignore action groups).

### D15 Mapless Propulsion Classification (Omnidirectional vs Main-Thrust Directional) — Added 2026-09-06
> Background: Previously D6 treated all mapless entities as full-vector. Missiles / rockets are single-main-engine bodies that physically push only along their body axis — split mapless entities into two classes, promoting missiles / rockets to "main-thrust directional".

| Class | Members (Set 2026-09-06) | Thrust Constraint | Attitude |
|---|---|---|---|
| **Omnidirectional** (D6, default) | Shuttles / EVA / drones (future) | Any direction (full-vector, existing branch) | No attitude constraint (does not participate) |
| **Main-thrust directional** | **Missiles** (lead + submunitions) / **Rockets** (launch / ascent / controlled return) | Main network thrusts only **within cone** of body local main axis (default -Z, `mainAxisLocal` configurable) + **optional weak RCS secondary** (`PropulsionData.isVectoredRcs=true`, full-vector low thrust) | **Magic reaction wheel rotation alignment** (capped angular rate, no propellant) |

- **Semantics = isomorphic move of Map main-engine branch**: Main-thrust directional must align before burn; angle > cone (default 10°, configurable on Def) → this physics step **rotates only, no thrust, no propellant consumed** (same as [ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L751-L759) Map branch "align before burn"); thrusts only once aligned. Attitude uses magic reaction wheels (direct angular velocity, capped at `MaxAngularRate`; missiles can use a higher turn rate).
- **Weak RCS secondary network (added 2026-09-06)**: Main-thrust directional may also carry a low-thrust **full-vector** secondary network with `PropulsionData.isVectoredRcs=true` (isomorphic to D13). Network selection rules (`ComputeGroupPhysics` mapless branch): omnidirectional = main + RCS full open; main-thrust aligned = main thrusts (RCS kept), main depleted → RCS fallback; main-thrust unaligned = main waits for turn + RCS low-thrust correction (RCS running out does not prematurely terminate a burn still waiting to align). Constraint: within one entity, main and RCS **must use different PropellantDefs** (same propellant cannot be accounted separately).
- **Code gap (landed 2026-09-06 ✅)**: `AlignMainAxis` decoupled from Map + `SpaceEntity.mainAxisLocal` (null=omnidirectional, ScribeNullable serialized) + `GetMainThrustWorldAxis` fetches axis by source + `ComputeGroupPhysics` mapless "main-thrust/RCS network selection" sub-branch — implemented, 0-error build, 80+21 tests green.
- **Declaration**: Mapless entities with no main axis declared → default omnidirectional (backwards compatible). Entity-level `mainAxisLocal` (default null = omnidirectional) + `PropulsionData` `isVectoredRcs` (default false = main engine).
- **Impact (sync referenced docs)**:
  - Missiles (Missile System Design 2026-08-30): torch / maneuver burns are axial + need alignment → guidance = "turn + ignite" two-phase, include turn time in convergence (old "no-align full-vector" wording obsolete);
  - Rockets (Rocket Launch Design 2026-08-31): launch / ascent / controlled return controllers currently use `burnUseRcs=true` no-align → need axial semantics (if planned dv is always along axis, only initial alignment is needed);
  - Attitude is collision attitude: elongated main-thrust body along thrust/velocity direction (prograde) → smaller collision/hit cross-section, reasonable default orientation.
- **Pending in-game verification** 🟡: Main-thrust mapless align-ignite timing, cone boundary, effect of turn duration on guidance convergence (merged into missile acceptance).

---

## 3. Change Checklist (File Level)

| File | Change |
|---|---|
| `Base/Core/SpaceEntityGroup.cs` | `angularVelocity`, `maxAngularRate`, `pendingAlignDir` (serialized); `GetWorldAxis(localAxis)`; rotation integration; Align state machine fields; `PlannedManeuver.kind` (Burn/Turn) + turn target params |
| `Base/MapComp/SpaceMapComp.cs` | `ThrustAxis` enum; `PropellantNetwork` per-axis aggregation; `GetThrustAlong`; `mainThrustAxis` (serialized, defaults unset → highest-thrust axis) |
| `Base/Buildings/CompThruster.cs` | `Props.thrustAxis` (**default Back**, legacy save compatible) + Rot4 mapping; register with axis |
| `Base/Game/SpaceGameComp.cs` | Maneuver ignition uses Align→Burn state machine; active burn networks filtered by direction; queue executes rolling per segment (Turn followed by Burn); steering command entry (translate/rotate writes group state) |
| `Base/Orbital/ManeuverPlanner.cs` | Turn duration estimation (angle/maxAngularRate); timeline roll-forward: shift subsequent burn nodes + feasibility checks (planet collision / locked rendezvous arrival) |
| `Base/Orbital/ManeuverQueueWindow.cs` | UI for inserting/editing turn maneuvers; per-segment duration display; mark turn segments on timeline |
| `Combat/CombatManager.cs` | `GetPartWorldAABB(part, rotation)` replacing `partMin/partMax` calculation sites |
| `Base/Buildings/CompSteeringConsole.cs` (new) | Steering console Comp: presence check, "requires operator" toggle check, Gizmo opens window |
| `Base/Debug/Window_Steering.cs` (new) | Steering HUD window (semi-transparent/draggable/collapsible): fixed-key capture for translate/rotate, main thrust direction radio, action groups 1-9, manual SAS |
| `1.6/Defs/Things/Buildings_Steering.xml` (new) | Steering console ThingDef (`designationCategory=Power`) |
| `1.6/Defs/Things/Buildings_Thrusters.xml` | Add `thrustAxis` to thrusters (chemical/nuclear thermal default Back, plus 1-2 lateral/vertical variants for testing) |

---

## 4. Key Numbers and Conventions

- **Vector cone**: default 10° half-cone (`cos(10°)≈0.985`), overridable per thruster def (e.g., ion thrusters can have a wider cone).
- **`maxAngularRate`**: tentatively ~5°/s default, tune by in-game feel during implementation (no moment of inertia, rate cap IS feel).
- **Turn duration** = angle / maxAngularRate (linear rate cap allows exact estimation; basis for Turn maneuver time reservation).
- **Action group semantics**: filters manual commands only; auto burn uses all engines within the main direction cone.
- **"Requires operator" toggle**: default off; when enabled requires assigning a pawn to operate the console (job type deferred).
- **Default main thrust direction**: when unset, picks highest-thrust axis from `thrustByAxis`; changeable in steering console UI, serialized to `SpaceMapComp`.
- **Legacy save compatibility**: all new fields have defaults; old thrusters default `thrustAxis` = Back (whole ship treated as stern main thrust, matching prior behavior).

---

## 5. Implementation Order and Acceptance

### M-a Orientation Foundation
- `ThrustAxis` enum + 6-way coordinate mapping; group `angularVelocity` integration; `rotation` actually consumed (rendering / collision AABB).
- Acceptance: 3D battle view shows ship facing `rotation`; rotated collision box is accurate (can reuse directed-energy T4 scene's 45° Z-rotated ship).

### M-b Direction Awareness
- CompThruster axis + MapComp per-axis aggregation + `GetThrustAlong` + burn direction filter + Align→Burn state machine + **turn maneuver (`kind=Turn`) and time roll-forward**.
- Acceptance: maneuver queue auto-aligns before ignition (log `[Align]` align→`[Burn]`); lateral maneuvers properly rejected or assisted by vector cone; explicit queued turn shifts burn nodes by turn duration and executes sequentially (Burn fires only after Turn finishes); unqueued turn falls back to implicit auto-align.

### M-c Steering Console
- Building + steering window + action groups + manual commands (translate / rotate / manual SAS).
- Acceptance: window opens once steering console is built; translation keys push in the right direction (Δv along world-space ship axis); rotation takes effect immediately; any key interrupts auto maneuvers.

### M-d Wrap-up
- Save compatibility verification (old ship load: rotation preserved, thrusters default Back, main thrust auto-derived).
- Mutual exclusion test: manual input vs auto burn / rendezvous guidance.

---

## 6. Pending In-Game Verification 🟡

> Test entry: `CompDebugShipSpawner` Gizmo "**部署操舵测试场景**" (auto-opens steering HUD + verbose steering log); log toggle Gizmo "**详细操舵日志**" (`SpaceGameComp.DebugDetailedSteering`).
> Log chain: `[SteerTest]` (scene ready + 6-way thrust/main axis/RCS/propellant) → auto maneuver `[Align]` (align start → aligning 30 tick/line → align complete entering burn) → `[Burn]` (burn settlement) → manual steering `[Steer]` (translate dir/thrust/flow/rcs/actual thrust · rotate ω · SAS→target, 10 tick/line) → `[Steer]` manual takeover clears queue → correction burn `[Guidance] ... rcs=True`.

- **D13 verification**: rendezvous/approach correction burn logs `[Guidance] ... rcs=True` (no turn dead zone, immediate correction); manual translation has thrust in every direction (RCS full-vector); after RCS propellant depletes, correction falls back to main engines (rcs=True but goes through Align).

- Auto-align takes shortest rotation path on 180° reversal (burnDir opposite main thrust axis) with no long way around.
- Explicit queued turn maneuver execution: timeline roll-forward shifts burn nodes properly; rejects/warns when shift makes maneuver unexecutable (planet collision / locked rendezvous arrival).
- Rotation integration smoothness under large physics step (2s) (sub-step tuning).
- Collision while rotating: AABB updates with rotation, separation logic has no anomalies.
- Steering HUD window key capture (`Input.GetKey` + `Event.current`), drag/collapse behavior, conflict check with RimWorld camera keys.
- Action group toggle filtering on manual translation (thrust change in `[Steer]` after arming/disarming ion engine `actionGroups=1`).
- Behavior when "requires operator" toggle is enabled (if implemented this phase).
