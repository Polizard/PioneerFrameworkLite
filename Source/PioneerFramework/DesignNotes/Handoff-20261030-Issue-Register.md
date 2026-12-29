> [English Translation](#english-translation)

# 交接 2026-10-30：问题登记（② 已修；① 等 C 的裁定）

> 本件源于用户令"现在你记录一下我们的问题"；随后用户追加："1. 我们再讨论一下是不是 C 才是最根本的。2. 直接删"。
> ⇒ **问题②已按"直接删"落地（部署 `1648CF25…`）**；**问题①仍只登记 + C 的取舍分析，未动码**。
> 代码现场（并联/设计门/顺序 + 圆柱化）见 `Handoff-20261029-Parallel-Engines-and-DesignGate.md`。

## 1. 现状

- **已部署 `AC383055…`（2,376,704 B）**（§16 火箭外壳渲染接线；此前 = `C16C27CD…` 三条路径跳过残骸、`5C3F9129…` 圆轨化消旋、`FABCD754…` 圆轨先物化再分离、`08BC23FF…` 级间空隙、`C0876C13…` A门+批量移除+分离重写）；仓库 = 游戏目录同哈希；
  编译 0 error / 209 warning（= 基线）。
- 8 批施工已全部落地（§9–§16）。当前判据：Debug 0 error / 209 warning；纯数学 **866/866**；游戏 **983/985**（2 条既有红）；确定性 `AC383055…` 同字节；仓库 = 游戏目录。
- 用户登记的两条：
  - **① 分级时位置不严格 ⇒ 分离时有交叠** —— **✅ 已修并实测**（§9–§12：A 门 + 0.3 m 级间空隙 + 双半重定质心 + 中心冲量 + 圆轨先物化再分离）
  - **② 丑陋而无用的黄色主推方向指示依然还在** —— **✅ 已修（直接删）**，§3.2

## 2. 问题①：抛级不产生分离（位置/速度/级号三处都不严格）

### 2.1 现场证据（全部实测代码，非推测）

1. **新组直接抄父组轨道状态，零偏置零相对速度** ——
   `SpaceGameComp.TrySeparateStage`（`Base/Game/SpaceGameComp.cs:985`）：
   `group.CurrentOrbit = new OrbitState { positionSystem = parent…, velocitySystem = parent…, rotation = parent… }`（:1011–1016）；
   新实体 `new SpaceEntity(...)` 的 `Position` **不设**（默认 0，:1020–1028），
   而零件 `positionShip` 原样跟着走（`entity.SetParts(jettisoned)`）⇒ **两组的原点、姿态、速度完全重合**。
   ⇒ 全仓 grep 无任何"分离冲量/相对速度/轴向偏置"（`separationImpulse|分离.*冲量` 均 0 命中）。
2. **零件是精确贴面** —— `DesignPartAssembler` 按 `stackLength` 逐站推进（`zCursor -= stackLength`），
   站与站之间**零间隙**、也不插级间环 ⇒ 切分点两侧的 part 面贴面（穿透量恰 0，任何姿态/数值抖动就变负）。
3. **级号允许在堆叠里交错** —— `StagePartition.Split`（`Base/Core/StagePartition.cs:24`）只按
   `part.stageId == maxStage` 分两堆，**不看堆叠顺序**；而设计侧 `+级/−级`（`ShiftPartStage`）只改数字：
   `EnginePlacementError` 只要求"本级内引擎在该级末尾"，**不要求同级连成一块** ⇒
   像 `[控制0, 罐1, 引擎0, 罐1, 引擎1]` 这种设计**能过设计门**，切组后两组的 z 区间**真的互相穿插**。
4. **两组都是可碰撞体** —— 新组 `IsCollidable = true`（`SpaceGameComp.cs:1008`），
   父组由 `LaunchService` 建组时 `IsCollidable = true`（`Launch/LaunchService.cs:158`）
   ⇒ 交叠从下一物理 tick 起就进 `CombatManager`：`CollectPartContacts` → `CollisionSolver.Resolve`
   → **最多 8 轮位置投影**（`Combat/CombatManager.cs:3786–3821`）⇒ 抖动 / 被弹开 / 速度解算注入能量。
5. **新组原点不是它自己的原点** —— 被抛级的 part 坐标仍以**父组原点**为基准（例如 z≈−40…−46 m），
   新组的 `positionSystem` 却是父组原点 ⇒ 它的轨道状态/质心记账带一个"半条船"的系统偏移。
   （这正是用户说的"位置不严格"的另一半；视觉上两级也仍贴在原位，看起来像没分开。）

### 2.2 结论

抛级现在只是**逻辑切组**：没有任何几何分离、没有相对速度、也没有"同级必须连续"的几何保证。
在**两级块连续**且**完全静止**的顺境下可能只是"贴在一起不动"；一旦级号交错、或碰撞求解器判到穿透，
就变成用户看到的"分离时交叠"。

### 2.3 修复方向（**待批，不擅自开工**）

- **A（设计门，最便宜）**：`RocketDesignRules` 加"**同级必须连续**"（同级行在堆叠里连成一段），
  或更彻底：`StagePartition.Split` 改成**按堆叠顺序在级边界切**（不认级号，只认"连续段"）。
  ⇒ 几何上必然不交叠。**代价**：见 §5 的判据与窗口提示。
- **B（分离动作）**：抛级时给新组沿 −Z（船体轴向，用 `rotation` 旋到世界系）**轴向偏置**（级长 + 1–2 m 间隙）
  与 **0.5–2 m/s 相对速度**；可选给 0.3–1 s 的**碰撞豁免窗口**（新字段 `collisionGraceTicks`）。
  与真实分离器"弹簧推离"同构。⚠ 动量守恒要不要做（母舰反向小 Δv，按质量比分配）是个可选项。
- **C（原点口径）**：把被抛级的 part 坐标平移到**它自己的**中心，让新组 `positionSystem` 就是它自己的质心。
  ⚠ **C 单独不能治交叠**（代数证明见 §8.2）——它治的是"位置读数/高度/气动/落地/相机/对接距离"那一族。
  C 有三个粒度：**C1** 只在分离时重定（~15 行，跟 B 同一处，最便宜）、**C2** 装配时就重定（动发射链 +
  地图锚定例外）、**C′** 改 `GetGroupPos` 语义（风险最高，不建议）。
- **D（兜底）**：只求"别叠着" ⇒ A + B（不动 C），并接受"新组位置读数带半条船偏移"的美观问题。

## 3. 问题②：黄色主推方向棒还在（**已按"直接删"修掉**）

### 3.1 现场证据（登记时）

1. **画法**：`ShipModelRenderer.HeadingBarColor = (1f, 0.75f, 0.15f, 1f)`（`PFView/ShipModelRenderer.cs:144`）——
   纯黄；`DrawHeadingBar` 把**同一个 cube 网格**拉伸成
   `(width, width, barLen)` 的细棒（:150–163），`width = max(barLen×0.08, 0.05)`，
   `barLen` 由调用方给（近距 = 包围盒对角线×0.7，**下限 3 视图单位 = 30 m**；远距 = 标记尺寸×1.5）
   ⇒ 就是一根**穿过船体的长黄棒**。
2. **两处调用**：
   - 远距 billboard 路径：`MainTabWindow_PFView.Scene.cs:468–469`，条件是 `if (!GroupHasMapEntity(g))`；
   - 近距 part 绘制：`Scene.cs:557–571`，`if (drewRelief) return;` 之后**无条件**画。
   **两处都只对"有 Map 的编队"跳过**。
3. **用户 2026-10-02 的令只落了一半**：那次"把那个黄色的指示取消掉"只落到**有 Map（浮雕）编队**上；
   而 2026-10-28 用户硬约束"**发射的火箭一律没有地图**"⇒ 我们现在发射的火箭**全是无图编队**，
   正好落在那两处照画的路径上。
4. **信息没有丢**：主推轴读数仍在——姿态球 T 记号、左栏"主推轴（T 记号）/ 方位/仰角"
   （`PFView/MainTabWindow_PFView.Layout.cs:427–436`）、右栏图例"T 主推轴"（:456）。

### 3.2 已做（用户 2026-10-30："直接删"）

删掉的**全部**是表现层，0 行物理/数据：

| 位置 | 删了什么 |
|---|---|
| `PFView/ShipModelRenderer.cs` | `HeadingBarColor`、`HeadingBarWidthRatio`、`HeadingBarMinWidth`、`DrawHeadingBar(...)` 整段；类头注释里"朝向棒"那一条改成"已整段移除" |
| `PFView/MainTabWindow_PFView.Scene.cs` | 远距 billboard 里的 `if (!GroupHasMapEntity(g)) DrawHeadingBar(...)` + `GroupHasMapEntity` 方法；近距 `DrawGroupParts` 末尾的黄棒块（含 `drewRelief` 变量与 `hull×0.7` 计算）+ 私有 `DrawHeadingBar` 方法 |

- 判据：`HeadingBar|GroupHasMapEntity` 在 `Source/**/*.cs` 的引用 **2 文件 → 0**（`bin/` 里的旧副本不算）；
  姿态球 T 记号与左栏"主推轴（T 记号）"文字**保留**；`drawHeadingBar` 不改任何物理/数据路径。
- 读数：编译 0 error / **209 warning**（= 基线）；纯 **849/849**；全量游戏 **970/972**（同样 2 条既有红）；
  确定性双构建 `1648CF25…`；交付件 = 部署 = 仓库（2,361,856 B）。
- ⚠ **未目视**：删完没进游戏看过（纯删，风险低；下次进 PFView 顺路确认近距/远距都没有黄棒）。

## 4. 两条的共性

都是"**按旧前提写的**，前提在 10-28 那批变了"：
① 前提 = "船体是贴着堆的、抛级只是换组、原点≈质心"（旧单 part/单池的简化）；
② 前提 = "发射的火箭有地图，有 Map 的编队才画黄棒"（结果无图火箭正好漏网）。
⇒ 修的时候别只补现象，**把前提写进代码注释/判据**。

## 5. 现在要定的（给用户）

1. 问题①：**A+B**（先治交叠）还是 **A+B+C1**（顺手把被抛级的位置口径掰正，~15 行）？
   C2（装配时全局重定 + "船在哪"消费者清单）要不要单独排一期？
   **我的建议：A+B+C1 一批，C2 单独立案。**
2. 问题②：已按"直接删"完成（§3.2），不用再选。

## 6. 未做 / 未验证

- **问题①一行未改**（等 §5 的裁定）。
- 问题②改完**没目视**：纯删，风险低；下次进 PFView 顺路确认近距/远距两种标记都不再有黄棒。
- 问题①的"交叠"目前是**代码链推出来的**（无分离动作 + 级号可交错 + 双方可碰撞），
  没有游戏内逐帧读数（用户已实报现象）——修的时候先加一条瞬时读数：
  `[抛级] 两组 AABB 交叠体积/最小间距 | 新组原点偏移 R·com`，跑一次两级火箭看数。

## 7. 回退

- 问题②：动的是 `ShipModelRenderer.cs` + `MainTabWindow_PFView.Scene.cs` 两个文件；按 hunk 回退最稳
  （⚠ 这两个文件同时带着别的未提交改动，别整文件 `git checkout`）。
- 问题①：无改动，无需回退。

## 8. 讨论：C 是不是"最根本"的？

### 8.1 结论

**是"位置口径"的根本，但不是"分离交叠"的根本。**

- C 单独做，**世界坐标一个零件都不动**（§8.2）⇒ 该叠还是叠。治交叠的必需项是 **A（几何上同级不穿插）+ B（真的给位移/速度）**。
- 但 C 确实碰到了一个更深的病：2026-10-28 用"叠零件"替代舱盒之后，`positionSystem` 的语义
  **从"舱盒中心"悄悄变成了"机头"**，而所有"船在哪"的消费者没跟着复核 ⇒ 全船带一个**随姿态旋转的半条船偏移**
  （当前火箭 30–60 m）。这才是"位置不严格"的全貌，不只抛级才有。
- 物理层**已经**是 COM-aware：`CollisionBodyState.CenterOfMassWorld = Position + R·com`、
  `CollisionSolver` 的力臂用 `contact − comWorld`、引擎力矩走 `GetEngineTorqueAboutCom`、限速读 `p1..p3`（绕质心）。
  ⇒ 原点≠质心**没有**让碰撞/力矩算错，所以 C 不是"物理正确性"修复，而是"读数与近距判据"修复。
- 要立的不变量**不是**"原点 = 质心"（质心会随烧油漂，追它会把轨道积分/存档/相机搅乱），而是：
  **"`positionSystem` = 装配/分离那一刻的质心；之后 COM 相对它漂，需要'船中心'的消费者必须加 `InertiaResult.com`。"**

### 8.2 为什么 C 单独治不了交叠（一行代数）

零件世界位置 = `groupPos + R·(entityPos + partPos)`。重定原点 = `partPos' = partPos − c`、`groupPos' = groupPos + R·c`
⇒ 世界位置**逐件不变**（只差浮点舍入）。两组仍重合、仍贴面、仍同速度 ⇒ 现象不变。

### 8.3 C 的真实收益（按消费者列，当前火箭 R·com ≈ 30–60 m）

| 消费者 | 现状读的是 | C 之后 | 影响 |
|---|---|---|---|
| 碰撞冲量/角速度 | **已是 COM**（`CenterOfMassWorld`） | 不变 | 无（C 不修这个） |
| 引擎力矩/姿态限速 | **已是质心**（`GetEngineTorqueAboutCom` / `p1..p3`） | 不变 | 无 |
| 轨道要素/远地点读数 | `positionBody`（原点） | 质心 | 5,000 km 轨道上相对 1e-5，**只是读数好看** |
| 高度/气动密度 | 同上 | 质心 | 8 km 标高处 40 m ≈ 0.5% 密度 ⇒ 0.5% 阻力，可忽略 |
| **落地/触地判据** | 同上 | 质心 | **早/晚触发几十米**（真影响） |
| **对接/交会距离门** | 两组原点互比 | 各自质心 | 10 m 级的"到位门"会被几十米偏移吃掉 ⇒ **假通过/假失败** |
| 相机/选中焦点 | 同上 | 质心 | 视觉上"船不在选中框中心" |
| 地图锚定（有图件） | `ownerPart.positionShip` | **例外：不能动** | 动了会挪图 ⇒ C2 必须跳过有图实体 |

### 8.4 三个粒度（成本/风险递增）

- **C1（推荐，和 B 同批）**：只在 `TrySeparateStage` 里重定被抛级 —— `partPos -= c`（体轴）、
  `positionSystem += R·c`、速度不变；世界位置逐件不变。代价 ~15 行 + 2 条判据
  （"世界位置不变" + "新组 `com≈0`"）。收益：碎片自己那一组的高度/落地/读数自洽。
- **C2（单独立案）**：装配时全局重定（`LaunchService` 装配完 → `RecenterToCom(entity)`），让**每条**无图火箭原点 = COM。
  代价：发射链 1 处 + **地图锚定例外**（有图实体不重定）+ 落地/对接/相机判据回归。
  收益：所有无图船的"船在哪"一次性对齐。
- **C′（不建议）**：改 `GetGroupPos` 返回 COM —— 会与碰撞里 `Position=原点 / COM=Position+R·com` 双计，
  且全仓 ~30 处调用点语义一起变；风险/收益最差。

### 8.5 建议顺序（每步都"先加读数再改"）

1. **A**（设计门"同级必须连续"或按堆叠切）——零物理风险，先落。
2. **B + C1**（分离动作 + 新组重定）——同一函数，一次做完；配瞬时读数 `[抛级] 最小间距/交叠体积 | 新组 com 偏移`。
3. **C2 + "船在哪"消费者清单**（落地/对接/相机/轨道读数）——单独立案，因为它改的是全局前提。
### 8.6 用户方案（2026-10-30 12:4x）与评估：两组都重定到各自质心 + 严格速度

> 用户原话："我们之后要把分离产生的两个 Group 的原点都取在质心，速度按照分离时的角速度和速度和原整体与新
> group 的质心位置来严格计算。"

**评估：方向正确，而且比我上一轮的框法更硬 —— 这是"模型自洽"级的问题，不只是读数。**

**8.6.1 为什么"原点=质心"是对的（新证据，上一轮没写）**

- 积分器把 `CurrentOrbit.positionSystem/velocitySystem` **当点质量状态**积分（引力/气动/轨道全按它算），
  而碰撞层把 `velocitySystem` **当质心速度**用（`CollisionBodyState.Velocity` 注释就是"质心线速度"，
  `CenterOfMassWorld = Position + R·com`）。⇒ 存储状态**本来就该是质心状态**；
  机头原点等价于让"质心速度"少了 `ω×r_com` 那一项（1°/s × 45 m ⇒ **0.8 m/s** 的系统误差）。
- 仓里已有同口径先例：`DzhanibekovDemo` 用 `DVector3.Rotate(bodyOmega, rotation)` 把 ω 旋到世界系
  （⇒ **`angularVelocity` 是世界系**）；`StructureSpatialService` 的子体状态就是
  `V + Cross(ω, offset)` —— 正是用户要的"刚体速度场"。

**8.6.2 严格式子（按用户三条落成公式）**

体轴系（`R` = 体→世界、`ω` = `group.angularVelocity` 世界系）：

```
c_A, c_B        = 两半的质量加权质心（体轴；质量口径必须与 InertiaTensor.Compose 一致
                  = part.Mass + 罐内 tank.massKg，否则 c_A/c_B 与 c_whole 不自洽）
r_i             = R·(c_i − c_whole)                  世界系、相对整体质心
V_i             = V_whole + ω × r_i                  ← 刚体速度场（用户要的"严格"）
ω_i             = ω                                  （分裂瞬间两边角速度相同）
partPos_i      -= c_i                                体轴平移
positionSystem_i += R·c_i                            世界几何**逐件不变**（可逐位验收）
```

守恒自动成立（两行）：
`Σ m_i V_i = (Σm_i) V + ω×Σ(m_i r_i) = m_whole V`（因为 `Σ m_i r_i = 0`）；
`L = Σ(I_i ω + m_i r_i×V_i) = (I_A+I_B)ω + 平行轴项 = I_whole ω`。

**8.6.3 必须补一件：严格刚体分裂在 ω≈0 时相对速度为 0**

火箭正常姿态受控（ω≈0）时 `V_A = V_B = V` ⇒ **仍然贴着走**（甚至被碰撞求解器推）。所以还要分离机构：
沿分离面法线的一对**等大反向冲量** `J`（`Δv_i = J/m_i`，动量守恒）+ **0.5 m 初始间隙** + **1 步碰撞豁免**。
物理步长 = 2 s（`UPDATE_INTERVAL_TICKS=2`）⇒ 1 m/s 一步就是 2 m，足够。真实值 0.3–2 m/s。
若冲量不通过各自质心（异形级），再补 `Δω_i = I_i⁻¹ (r_apply,i × J_i)`；对称串联时该力矩 ≈ 0。

**8.6.4 三个实现坑（动手前必须钉）**

1. **质量口径**：`InertiaTensor.Compose` 用的是 `part.Mass + 罐内 massKg`（损毁罐不算燃料）；
   分离算 `c_A/c_B` 必须同一函数/同一规则，否则 `Σ m_i r_i ≠ 0` ⇒ 动量不守恒（差在几十 kg 级上就看得见）。
2. **惯性缓存**：只改 `partPos` **不会**自增 `partSetVersion` ⇒ 必须 `InvalidateStats()`（顺带触发 `PartPropulsionBuilder`
   重建，正好和抛级重建同处）否则 `InertiaResult.com` 还是旧值、`com` 不归零。
3. **母舰也跳**：`Δpos = R·c_A`（几十 m）、`Δv = ω×r_A`（≤ ~1 m/s）。这是把参数化改对，但引导/落地判据要回归一次，
   并在抛级那一步打一条 `[抛级·帧] 母舰 Δpos/Δv | 两组 com | 最小间距` 的即时读数（先探针后改的规矩）。

**8.6.5 范围建议**

- **C2 先做**（装配即质心原点，所有无图船，含调试 spawner/载荷展开）：否则"分离才重定"会让同一种船有两种口径
  （单级船永远机头原点）。
- **分离**用 8.6.2 的公式 + 8.6.3 的机构冲量/间隙/豁免（= B + C1 的严格版）。
- **A 仍是前提**：级号交错 ⇒ 两半几何互相穿插，"严格公式"描述的也不是一个合法的刚体分裂。
- **地图件例外**：`MapCoordMapper` 锚在 `ownerPart.positionShip`，有图实体不重定（或同步挪锚点，后置）。

**8.6.6 待裁参数**

`J`（0.3 / 1 / 2 m/s 等效）、初始间隙（0.5 m？）、碰撞豁免（1–2 步？）、母舰反向 Δv 按质量分配要不要做、
C2 是否与分离同批（我的建议：C2 与分离同批，否则口径会分叉）。
### 8.7 性能审视（2026-10-30 用户追问"这套方案到底多大消耗、怎么削减"）

**结论：这套方案不碰任何每 tick 路径，成本全在事件上（装配 1 次 / 抛级 1–3 次每飞行），μs 级；
抛级后两组各少一半件，碰撞配对成本反而下降。真正的红线是"别把它做成每 tick 维护的不变量"。**

**8.7.1 逐项成本（口径 = Release；Debug 慢 2–6×；N = 件数，典型 15–30，上限 256）**

| 步骤 | 触发 | 复杂度 | N=30 | N=256 |
|---|---|---|---|---|
| 装配重定（Σm/Σm·p 一遍 → c；平移 `partPos`；`+R·c`） | 每次发射 1 次 | O(N) | ~2–5 µs | ~20–40 µs |
| 惯性重算（`Compose` + 3×3 Jacobi） | 每次事件 1 次（抛级本来也要重算） | O(N) | ~2–5 µs | ~20–40 µs |
| 分离帧（c_A/c_B + `V+ω×r` + 平移） | 每次抛级 1 次 | O(N) 一遍 | ~2–4 µs | ~20 µs |
| 机构冲量 + 0.5 m 间隙（并入同一趟平移） | 同上 | O(N) | ~1 µs | ~8 µs |
| 碰撞豁免（`int graceUntilTick`，配对循环里一次比较） | 每步每组对 | O(1) | ns 级，且**省掉**重叠时 8 轮位置投影 | 同 |
| **每 tick 新增** | — | — | **0** | **0** |

**8.7.2 三种"会变贵"的写法（明确不要）**

1. **每 tick 追质心**（"每步检查 com≈0 并修正"）= O(N)/步；256 件船就是每步上万次浮点 × 组数 ⇒ 纯浪费。
   重定只允许发生在**装配 / 分离**两个事件。
2. 用 `InvalidateStats()` 做重定：它会 `RebuildMapless` + `InvalidateSignal` + `SyncStageFeedValves` + `RefreshWheelCapacity`，
   而抛级路径**已经**显式重建过一次推进 ⇒ 双跑。改用窄入口 `BumpPartGeometryVersion()`（只 `statsDirty=true; partSetVersion++`）。
3. 豁免实现成"每步扫描组对/建 HashSet" ⇒ 把 O(1) 变 O(G²)。用组上的 `gyaceUntilTick` + 配对时比较即可。

**8.7.3 削减清单（按收益排序）**

1. **事件化**：只在装配/分离做，不在 Step 里。
2. **一遍遍历多累加器**：`Σm_A, Σm_A·p, Σm_B, Σm_B·p` 一次算完；`m_whole` 直接用 `InertiaResult.mass`（已有），不重算。
3. **质量快路径**：`part.Mass + (tank?.massKg ?? 0)`，同趟把 `PropellantTankComponentData` 取出来缓存
   （`GetComponent<T>` 是组件列表线性扫描，别在循环里调两次）。
4. **窄失效**：`BumpPartGeometryVersion()` 代替 `InvalidateStats()`；惯性缓存由 `partSetVersion` 触发一次重算即可。
5. **只对无图组**重定（有图件锚在 `ownerPart.positionShip`，跳过 ⇒ 零成本零风险）。
6. **间隙并入平移**：`partPos = partPos − c_i ± gap/2` 一趟写完，不另开循环、不重建几何。
7. **探针先上**：`PerfProbe.ExtraClockStart/End(slot)`（已有 API，不必动 `ColStage*` 枚举）包住两个事件；
   判据 = 事件 < 0.1 ms 且 **抛级那一帧之后每步耗时分布不劣化**（同场景同件数、前后对比）。
8. **别塞进 `SpaceEntityGroup.Inertia` 的缓存重建路径**：那条路径被 `partSetVersion` 频繁触发，
   把重定放进去会把"事件成本"变成"每次缓存失效成本"。
9. 顺手（可做可不做）：`CenterOfMassWorld` 加 `if (com.sqrMagnitude > 1e-12)` 早退 —— 重定后 com≈0，
   每次接触求解省一次四元数旋转（ns 级，纯白送）。

**8.7.4 净收益面（白送）**

- 抛级后每个组只有一半件 ⇒ 组内 part 对 ~O(n²) 下降约 4×（母舰侧），碰撞配对/接触成本下降。
- 首步跳过两组接触求解（豁免）⇒ 省掉"重叠时最多 8 轮位置投影 × ≤8 接触"的那一段。
- 8.7.2 第 2 条若照做，还省掉一次 `RebuildMapless`。

**8.7.5 结论**

这套方案**不需要新增算力预算**（事件 μs 级）；要守的只有三条：事件化、一遍过、窄失效。
若实测超预算（Debug > 200 µs），第一刀是把两半质心在**装配时**缓存到实体上（`bodyComOffset`），
抛级时直接用，省掉一次全扫描。
### 8.8 施工前正确性复核（2026-10-30）：核心对，但有 5 个洞必须先钉

**站得住的部分**

1. **重定是纯重参数化**：`partPos -= c`、`groupPos += R·c` ⇒ 世界坐标逐件不变（可逐位验收）。
2. **`V_i = V + ω×r_i` 是刚体速度场**（`r_i = R(c_i − c_whole)`）⇒ 动量 **和** 角动量都精确守恒：
   `Σm_i V_i = mV + ω×Σ(m_i r_i) = mV`；`Σ[I_i ω + m_i r_i×V_i] = (I_A+I_B)ω + 平行轴项 = I_whole ω`。
3. `ω_i = ω`（无冲量极限下两边瞬时速度场一致）。
4. 质量口径必须与 `InertiaTensor.Compose` 同源：`part.Mass + 罐内 massKg`（损毁罐不算燃料）。

**五个洞（按严重度）**

1. **分离方向要按几何，不能按级号/−Z**：`ReverseStages`/`+级−级` 允许级号与几何脱钩，
   被抛级可能几何上在"上面" ⇒ 沿 −Z 推 = 把两级推到一起。⇒ `n_body = normalize(c_B − c_A)`；
   `|c_B − c_A| < eps`（两组质心重合/穿插）⇒ **拒绝分离**并报设计非法（A 门应在装配期先拦）。
2. **冲量必须"线性 + 角量成对"施加，否则不对称级丢角动量**：
   `ΔL = (r_A−r_B)×J + [I_AΔω_A + I_BΔω_B]`；取 `Δω_i = I_i⁻¹((x_sep−c_i)×J_i)` 时两项**精确抵消** = 0。
   ⇒ 上一轮写的"异形级再补 Δω"不是可选项，是守恒的必要项（对称串联时它恰好为 0，所以才显得"不用"）。
3. **重定要平移 `partPos`，不要改 `entity.Position`**：`MapCoordMapper.ShipToMapLocal/MapToShip` 只用
   `ownerPart.positionShip`（**不加** `entity.Position`），而 Inertia / Engine / `MapCoordMapper:94` /
   `AutonomousVehicleManager` / `ShipMapBackgroundCamera` / `CombatManager:986` 都加。今天无图火箭
   `entity.Position` 恒 0 ⇒ 两边都对；改成非 0 后前者错位。⇒ 无图单实体船**保持 E=0，平移 partPos**。
4. **`InertiaResult` 缓存不会因"位置变了"自动失效**：stamp = `entitySetVersion ^ partSetVersion ^ tankMassVersion`，
   位置不在其中。抛级路径里 `RemovePart`/`SetParts` 恰好 bump 了，但**没有代码保证**以后不在中间读 ⇒
   加窄入口 `BumpPartGeometryVersion()`（`statsDirty = true; partSetVersion++`），重定末尾必调。
5. **重定是"换参"事件 ⇒ 所有存了绝对位置/速度快照的读数都看到一次跳变**：
   `burnDiagR/V/Tick`（"实收 vs 指令"对账会把跳变算成冲量）· `burnPreBurnOrbit`（旧帧绝对轨道）·
   `positionBody` 派生的制导读数 · 近距门（`ApproachCompletionDistance = 300 m`）。
   ⇒ 重定后 `burnDiagTick = −1` 重新基线 + `burnPreBurnOrbit` 重取；抛级帧打一行
   `[抛级·帧] 母舰 Δpos/Δv | 两组 com | 相对速度`。

**两个必须成立的前提（已核）**

- `entity.Rotation` 必须等于组旋转（Inertia/Engine 用组旋转；launch 时两者同值）⇒ 重定前 assert。
- `ω` 是**世界系**（`DzhanibekovDemo` 用 `Rotate(bodyOmega, rotation)`；`SteeringController.GetRotationWorldAngularVelocity`）；
  `R` = 体→世界（`DVector3.Rotate(part.positionShip, rotation)` 的口径）。

**修正后的算法顺序（10 步）**

```
1 读 V, ω, R（父舰当前状态，先读后改）
2 一遍扫全件：m_A,m_B,c_A,c_B（质量口径 = part.Mass + 罐内燃料；顺带 c_whole 与 InertiaResult.com 对账）
3 n_body = normalize(c_B − c_A)（< eps ⇒ 拒绝分离）
4 新组：P_B = P + R·c_B；V_B = V + ω×R(c_B−c_whole)；ω_B = ω；partPos -= c_B
5 父舰：P_A = P + R·c_A；V_A = V + ω×R(c_A−c_whole)；ω_A = ω；partPos -= c_A
6 冲量：J 沿 n_body（世界 n = R·n_body）；Δv_A = −J/m_A、Δv_B = +J/m_B
7 角量：Δω_i = I_i⁻¹((x_sep − c_i) × J_i)（对称级 ≈ 0，异形级必须算）
8 窄失效（BumpPartGeometryVersion）+ 各一次推进重建（父舰 RebuildMapless / 新组 BuildForMapless）
9 诊断重基线（burnDiagTick = −1；burnPreBurnOrbit 重取）
10 读数：[抛级·帧] 母舰 Δpos/Δv | 两组 com | 相对速度 | 两组件数/质量
```

**判据矩阵（先落纯核 `StageSeparationCore`，再集成）**

| # | 判据 | 容差 |
|---|---|---|
| 1 | 世界位置逐件不变 | 1e-9 相对 |
| 2 | 质心守恒 `m_A c_A + m_B c_B = m c` | 1e-9 |
| 3 | 动量守恒（含冲量） | 1e-9 相对 |
| 4 | 角动量守恒（含 Δω） | 1e-9 相对 |
| 5 | 新组 `|com| ≈ 0` | < 1e-6 m |
| 6 | 方向与标签无关（`ReverseStages` 后 n 仍背离） | 断言 |
| 7 | 对称级 `Δω≈0`；异形级 `Δω≠0` | 1e-9 / 非零 |
| 8 | 相对速度 = `J/m_A + J/m_B` ± ω×r 分量 | 1e-9 |
| 9 | 集成：件数/质量/推进池/两组 com | 逐项 |
| 10 | 读数对账：母舰 `Δpos = R·c_A`、`Δv = ω×r_A` | 1e-6 |

**会改变观感/行为的三点（写进交接，别当 bug 报）**

- **旋转支点从"机头"变成"质心"**（C2 之后）：姿态机动时船不再以机头为支点摆尾 —— 是修正，但看得见。
- 抛级瞬间母舰位置/速度各跳一次（几十 m / ≤ ~1 m/s，量级 = ω×c）⇒ 读数与"实收"对账必须重基线。
- 旧存档的船仍是机头原点（各自自洽）；新船/新分离才用新口径 ⇒ 混编编队的相对距离有几十米偏置（门限 300 m 级，可容忍但要记录）。
### 8.9 第二次复核（2026-10-30 12:5x）：4 个新洞 + 撤回上轮 2 条

**新洞（按严重度）**

- **N1（真 bug，且不只影响本方案）**：`TrySeparateStage` 建子实体时**没有复制父实体旋转**
  （`SpaceGameComp.cs:1020–1029` 只设 GroupId/HasMap/IsMovable/…）。而
  `CombatManager.CollectPartAabbs` 用的是 **`entity.Rotation`**（`entityRot = EffectiveRotation(entity.Rotation)`），
  绘制用的却是**组旋转** ⇒ 碎片在飞行中（R≠identity）**碰撞盒朝向与画面不一致**。
  ⇒ 修：`child.SetRotation(parentEntity.Rotation)`（并顺手 assert 父实体旋转 == 组旋转）。
- **N2（边界，现网可触发）**：`StagePartition.Split` 只切 `stageId == max`；若设计里**没有更低的级**
  （全部件都是 stageId=1，例如用"加入级"全填 1），`kept` 为空 ⇒ **父组变空壳**：`Inertia.HasData=false`、
  质量 0、`SetParts` 在 0 件时**不刷新 bounds**。⇒ 分离入口加 `kept.Count == 0 ⇒ 拒绝`（reason `would-orphan`）。
- **N3（设计门缺口，待裁）**：控制核心可以放在**将被抛掉的 max 级**里 ⇒ 抛级后 `SyncControlCorePresence` 归零 ⇒
  **永久失控**。建议加门：**控制核心必须在保留下来的那一级（= 最小 stageId）**，否则拒绝设计。
- **N4（顺序坑）**：平移 `partPos` 必须发生在 `SetParts` / `OnPartsChanged` **之前**（那两者才刷新 bounds/stats/
  控制核心/地图链）；否则缓存的 bounds 与几何不同步。⇒ 子组：先平移 jettisoned 的 `partPos`，再 `SetParts`；
  父组：先 `RemovePart` 循环，再平移 kept 的 `partPos`，最后 `OnPartsChanged(true)`（或 `SetParts(自家列表)`）。

**撤回上一轮 2 条**

- **撤回①"Δω 是守恒的必要项"**：若冲量沿**两半质心连线** `u = (c_B − c_A)/|c_B − c_A|`（中心冲量），
  则 `ΔL = (c_A − c_B)×J = −|Δc|·u×(j u) = 0` ⇒ **Δω = 0 且角动量精确守恒**。
  只有把冲量改成沿**结构轴**（与 u 不平行）时才需要 `Δω_i = I_i⁻¹((x_sep−c_i)×J_i)` 去抵消那一项。
  ⇒ 采用 `u` 做方向：更简单、可证、且物理上是"沿质心连线推开"。
- **撤回②"加窄入口 `BumpPartGeometryVersion`"**：`OnPartsChanged(true)` 才是唯一收口（bump `partSetVersion` +
  bounds + 控制核心 + 地图链）；**手写 `partSetVersion++` 会漏掉后面三项**。代价与现有 `RemovePart` 同级，
  批量移除优化后一次事件只跑一次。

**复核确认（好消息）**

- 碰撞只在**接近**（`vRel > 0`，`CombatManager.cs:1389`）时施加冲量；`vRel <= 0` 的分支只做**位置投影**
  （`max(穿透, 0.001) m`/接触）⇒ **分离冲量不会被碰撞求解器吃掉**；分离速度 ~1 m/s，远低于 CCD/爆炸阈值。
- `IsActive` 默认 **true**（碎片会被正常积分）；`DetachComponents()` 只调 `OnDetached()`，而**全仓无 `OnDetached` 重写**
  ⇒ 现有"先 `SetParts(jettisoned)` 后 `RemovePart`"的顺序**不会把子组件的组件摘掉**。
- `SetParts` 会 `SyncNextPartIdFromParts` + `SyncControlCorePresence` + `NotifyMapLinksChanged` + `InvalidateStats`
  ⇒ 子组状态自洽。

**判据矩阵的两处修订**

- 第 4 条（角动量）保持；第 7 条改为：**中心冲量 ⇒ `Δω ≡ 0`**（断言）+（可选）结构轴变体下 `Δω ≠ 0` 且 L 仍守恒。
- 第 9 条加两项：**子实体旋转 == 父实体旋转**；**父组件数 > 0**（否则拒绝分离）。
### 8.10 第三次复核（2026-10-30 13:0x）：只剩护栏与观感，**没有新的"会算错"的洞**

**新增 3 条护栏（都是"防住不该发生的情形"，不改变主算法）**

- **N5 圆轨档**：`EnterCircularOrbit` 的组（调试船/站）是**解析档**，位置/速度每步由
  `circularRadius/StartAngle/ω` 重新导出 ⇒ 对其做原点重定会被**下一步覆盖**（船体看去瞬移 c）。
  ⇒ `TrySeparateStage` 对 `parent.IsCircularOrbit` **拒绝分离**（reason `circular-orbit`）；要支持就"先退出圆轨档再分离"（另案）。
  （发射链本身从不进圆轨档 —— 全仓调用者只有调试 spawner 与 PFView 的调试按钮。）
- **N6 多实体组**：现在的 `TrySeparateStage` 把所有实体的被抛件塞进**一个新实体**，且不管父组是否留空实体
  ⇒ 多实体组会"合体/留空壳"。⇒ 护栏：`parent 的实体数 > 1 ⇒ 拒绝`（本期只做单实体无图火箭；
  将来要做，就按实体拆/合并，并给空实体收尾）。
- **N7 零质量护栏**：冲量除以 `m_A/m_B` ⇒ 若某半质量为 0（理论上目录件都有质量，但 `cabin` 质量为 0 是合法值）
  会出 Inf/NaN。⇒ 护栏：`m_A <= 0 || m_B <= 0 ⇒ 拒绝分离`（与 N2 的 `kept.Count==0` 同一层）。

**两条"行为变化/观感"要记账（不是 bug）**

- 被抛级会**真的掉回地面**：`CheckPlanetCollision` 只在 `|r| ≤ 地表半径` 才判（不是"进大气就炸"），
  所以它会正常下落、最后走"坠毁 `/ ThreatBig` 或安全着陆"。⇒ 每发火箭都会多一条
  `Group N 坠毁于地球… ThreatBig` 的消息 —— 噪声，需要在**消息层**过滤"被抛级"（另批，先记录）。
- 子组的**显示名**没复制（`vesselName` 之类默认名）⇒ 列表里是默认名；`exemptPlanetCollision` 不继承（**这是对的**：
  碎片就该能落地）；`wheelMomentum` 全留在母舰（设计如此："切走那份从 0 起算"）；
  子组**不建推进网络**（`PropulsionFromParts=false`，现状如此）⇒ 碎片是死重；要支持"回收助推器"再补 `BuildForMapless`。

**本轮确认（都查了实现，不是推断）**

- `RecalculateBoundsFromParts` / `entity.GetAabbSystem` / `CombatManager.GetGroupAabbSystem` **全部按 part 逐个算**
  （`groupPos + entity.Position + relMin/Max`），**不假设 bounds 居中** ⇒ 重定平移后世界 AABB 仍逐件正确。
- `StepAutoStagePlans` 在**主线程**、`ApplyPendingImpulses` **之后**、并行物理区**之前** ⇒
  `pendingImpulse` 此刻为 0（不会被重复计），且新组会**同一步**进入 `movableGroups` 被积分。
- 碰撞窄/宽相、`vRel ≤ 0` 分支、CCD、爆炸阈值：分离冲量 ~1 m/s 全不触发（只有 1 mm/接触的位置投影）。
- `SetParts` / `RemovePart` 的收口（`SyncNextPartIdFromParts` / `SyncControlCorePresence` / `NotifyMapLinksChanged` /
  `InvalidateStats` / bounds）⇒ 重定只要**夹在它们之间/之后调一次 `OnPartsChanged(true)`** 就够。
- `IsActive` 默认 true；`DetachComponents` 无 `OnDetached` 重写 ⇒ 现有"先 SetParts 后 RemovePart"顺序安全。

**收敛判据**

到本轮为止，**"会算错 / 会崩 / 会静默错位"的洞已清零**；剩下的是：3 条护栏（N5/N6/N7）+ 2 条行为记账 +
1 组待定参数（J、间隙、豁免、母舰反向 Δv）+ 只能在游戏里验的观感（旋转支点变、碎片坠落消息）。
另外**批量移除**要在 API 上写清：抑制 `OnPartsChanged` 期间必须自己处理 `DestroyRoomMap`/`RecalculatePrimaryMap`
（对被抛级 = 全无图 ⇒ 无操作，但别把这条约束丢了）。
### 8.11 第三次复核的收尾三条（2026-10-30 13:1x）

- **N9（低风险，但便宜，照做）**：`CombatManager` 的扫掠历史 `shipPrevPositions` / `shipLastPositions` 是
  "上一步组位置"；重定后母舰位置跳 `|c|`（20–60 m）而不清历史 ⇒ **下一趟碰撞/CCD 会看到一次虚假位移**
  （partner 就在旁边时可能触发假 TOI；实测概率低，因为分离那一对 `vRel<0` 会早退）。
  ⇒ 重定后调一个内部入口 `ResetSweepHistory(groupId)`（从两个字典里删掉），让下一趟按"首次见到"重新登记。
- **N10（实现细节，已核安全）**：`OrbitState` 是**只含 3 字段的 struct**（`positionSystem/velocitySystem/rotation`），
  而 `CurrentOrbit` 是**公有字段** ⇒ 母舰**原地改**两个分量即可，不要 `new OrbitState{...}` 覆盖（省得哪天加字段丢状态）。
  另：`OrbitDirty` **只写不读**（全仓无读点）⇒ 重定时不用管它（死标记，登记为清理项）。
- **收敛确认**：`SystemVec3` 有隐式/显式转换（现有子组代码已在用 `(SystemVec3)pos`）；
  `CurrentOrbit` 原地写不触发任何缓存（位置/速度是权威字段，`positionBody` 每次现算）。

**⇒ 本轮以后仍能找到的只有"护栏/参数/观感"三类；"算式/状态机/坐标系"三类的洞已清零。**
若还要继续"复合成瘾"，下一层只能靠**游戏内实测**（`[抛级·帧]` 读数、碎片坠落消息、旋转支点变化）——
那已不是纸面复核能推进的部分了。
### 8.12 第四次批判性复核（2026-10-30 13:0x）：3 条反直觉修正 + 2 条简化（无新算式错误）

**R1（判据必须改口径）**：判据 #1"世界位置逐件不变"**不能按逐位判**。重定后
`world_new = P + R·c + Rotate(p − c, R)`，而 `world_old = P + Rotate(p, R)`；
浮点的旋转**不满足** `Rotate(p−c)+Rotate(c) = Rotate(p)`（~1e-16 相对）⇒ 必须按 **1e-9 相对容差**判。
写"逐位不变"的判据会假红，而写"逐位"又去凑数值就是软化 —— 口径只能是容差。

**R2（统一成一条规则，少一套公式）**：重定 = **`P += R·c；V += ω×(R·c)；partPos −= c`**（**c 相对"当前原点"**）。
理由：存储速度是**原点那一点的速度**，换原点到体轴 `c` 处 ⇒ 新原点的速度 = `V + ω×(R·c)`。
于是：**装配期重定（c = `InertiaResult.com`）与分离期两半重定（c = c_A / c_B）是同一个操作**，
上一轮公式里的 `c_whole` 项只在"不重定"时才有意义 ⇒ 删掉，少一套推导。
⚠ 装配期发射时 `ω = 0` ⇒ 速度不变（但 helper 仍要写 `V += ω×R·c`，否则将来旋转中装配就错）。

**R3（删两个魔数）**：**初始间隙 0.5 m 与碰撞豁免都不必要** ——
分离方向（`vRel<0`）只走位置投影（`max(穿透,0.001)`，零穿透 ⇒ 1 mm/接触）；且 1 m/s 在 2 s 步长下
**第一步就分开 2 m**。⇒ 不引入"瞬移间隙"，也不引入"豁免计数字段"（少两个参数、少一个状态）。

**R4（参数换成物理语义）**：冲量参数不要直接给 `J`，给**相对分离速度** `v_rel`（0.3 / 1 / 2 m/s），
`J = v_rel / (1/m_A + 1/m_B)` ⇒ 两半 Δv = `J/m` 自动按质量分配，读数也直观。

**R5（装配期接线顺序）**：C2 必须在 `LaunchService` 的 `SetParts(...)` **之后**、`RocketLaunchController` 接管**之前**
（否则制导会先读到"机头原点"的出生点）；重定后世界几何不变 ⇒ 出生点/安全半径判据（`R+10km < R+100km`）不受影响。

**本轮"试图打破但没打破"的清单**（都查了实现/推导）：
`velocitySystem` 到底是不是原点速度（是；朝向积分左乘世界 ω ⇒ 刚体速度场 = `V+ω×(x−O)`）；
质心/动量/角动量三条守恒（含中心冲量 ⇒ `ΔL=0`）；质心在轴上的前提（并联环对称 + 目录件 boundsX==boundsZ 保证
每级 c 落在体轴上 ⇒ `u` 与结构轴一致，无需 Δω）；碰撞只对接近施加冲量；AABB/bounds 全按 part 逐件；
主线程相位与 `pendingImpulse` 时机；`OrbitState`/`OrbitDirty`；`IsActive`/`DetachComponents`/`SetParts`/地图链。

**结论**：算式层无新增洞；本轮把"判据口径、统一规则、删魔数、参数语义、接线顺序"磨了一遍。
纸面复核到此为止——再往下只有三条路能产出新信息：① 写纯核把 10 条判据跑起来（数值会自证或打脸）；
② 游戏内 `[抛级·帧]` 实测；③ 把 A 门/批量移除先落地（它们是独立于裁定的低风险件）。
## 9. 施工批（2026-10-30 下午）：① 落地 —— A 门 + 批量移除 + 分离重定/刚体速度/中心冲量 + C2

用户令："好，继续"。范围 = 纸面复核对齐后的 6 步里**不需要新裁定的那 5 步**（N3 控制核心门仍未做，见 §9.5）。

### 9.1 改了什么

| 文件 | 改动 |
|---|---|
| `Base/Core/StageSeparationCore.cs`（新，纯核） | 两半质量/质心累加（`SeparationMass`）+ 刚体分裂解算 + 中心冲量；口径 = 原点速度 + 世界 ω；守恒式与"为什么 C2 只是口径统一"写在类注释里 |
| `Base/Core/StageSeparation.cs`（新，游戏侧） | `PartMass`（**结构 + 罐内工质，损毁罐不算燃料**，与 `InertiaTensor.Compose` 同源）+ 一次遍历分流累加 |
| `Base/Core/SpaceEntity.cs` | `RemoveParts(ids)` 批量移除（**一次 `OnPartsChanged`**）+ `RecenterParts(offset)`（平移 partPos 并刷新包围盒/统计/版本） |
| `Base/Game/SpaceGameComp.cs` | `TrySeparateStage` 重写：护栏（圆轨/多实体/空壳/质量/退化几何）+ 两半重定 + 刚体速度 + 中心冲量（`StageSeparationRelativeSpeedMps = 1.0`）+ `[抛级·帧]` 读数 |
| `Combat/CombatManager.cs` | `ResetSweepHistory(group)`：重定后丢掉扫掠历史/粗网格，防"人造位移"被当隧穿 |
| `Launch/LaunchService.cs` | **C2**：装配完 `SetParts` 后按整船质心重定（`P += R·c`、`V += ω×R·c`、`partPos −= c`），世界几何不变 |
| `GroundAssembly/RocketDesignRules.cs` + `CompRocketAssembler` + 窗口 | **A 门**：同级行必须连成一段（`StageContiguityError`），`StartBuild`/`BeginLaunch` 都拦，窗口红行/红字/按钮置灰 |
| `PioneerFramework.Pure.Tests` / `Tests` | 纯核 10 条判据 + 接线 4 条 + A 门 3 条 |

### 9.2 判据（全部通过）

| 口径 | 读数 |
|---|---|
| Debug 构建 | 0 error / **209 warning**（= 基线） |
| 纯数学 | **859 / 859**（+10 分离判据） |
| 全量游戏套件 | **977 / 979**（2 条既有红，§6） |
| 新增游戏判据 | 装配器门 3 条（违规/移序修好/两级示范合法）+ 接线 4 条（批量移除/重定/质量口径/分流） |
| 确定性双构建 | `C0876C13…`（同字节） |
| 交付件 / 部署 | 仓库 = 游戏目录 `C0876C13…`（2,367,488 B） |

纯核 10 条覆盖：世界几何逐件不变（1 µm 容差）、质心守恒、动量守恒（含/不含冲量）、角动量守恒（含/不含冲量）、
新原点=各自质心、方向与级号标签无关、中心冲量无自旋、相对速度=请求值、**无冲量+ω≈0 ⇒ 相对速度 0**（"必须给机构冲量"）、
退化输入拒绝（zero-mass / coincident-centers / 非有限位置）。

### 9.3 写判据时抓到的两条口径错（记忆价值最高）

1. **"动量守恒 = m·V"只在原点即质心时成立**。核的口径是"`velocitySystem` = **原点那一点**的速度"，
   整船动量 = `m·(V + ω×r_com)`。第一版判据按 `m·V` 写 ⇒ 直接红 —— 这不是实现错，是**口径没写清**。
   （⇒ 也解释了 C2 的价值：让"存的速度"= 质心速度，读数与碰撞层注释同口径。）
2. **"世界位置逐件不变"不能逐位判**：`Rotate(p−c)+Rotate(c) ≠ Rotate(p)`（数学相等、比特不等）。
   100 万米坐标下差 ~2e-10 m ⇒ 判据只能用 1 µm 容差（写"逐位"必假红）。

### 9.4 刻意保留/没做的

- **相对分离速度 = 1.0 m/s 常量**（`StageSeparationRelativeSpeedMps`）：真实机构 0.3–2 m/s，先取中间值；要调就改一行。
- **碰撞豁免没做**：推导 + 实测口径都指向"不需要"（分离方向只走 1 mm/接触位置投影；2 s 步长下 1 m/s 一步分 2 m）。
- **初始间隙没做**：同上（且会破坏"原点=质心"）。
- **C2 只作用于发射链**（`LaunchService`）：空间站/调试 spawner 的老口径不动（有图件的地图锚定是另一案）。
- **批量移除没有改成"抑制回调"**：直接给 `SpaceEntity` 加批量 API，逐件语义（毁图/摘组件/出列/`fuelPlanVersion`）保持不变。

### 9.5 仍未做（等裁定/等实测）

- **N3 控制核心必须在最小 stageId 级**（设计门）—— **没实现**，因为这是新增的"拒绝设计通过"规则，要用户点头。
- **碎片坠落消息过滤**：被抛级落地会走 `ThreatBig` 的"坠毁"消息（现状如此，本次未动）。
- **实测**：整套只过了纸面+单测；游戏内首飞/抛级未跑（`[抛级·帧]` 读数已加，DevMode 下每抛一次一行）。

### 9.6 回退

- 分离行为：`TrySeparateStage` 回到"抄父组状态"版本（一个方法）+ 删 `StageSeparationCore/StageSeparation` 两个文件。
- C2：删 `LaunchService` 里那 8 行（world 几何不变，回退后原点回到机头）。
- 批量移除/重定：`SpaceEntity` 两个新方法可保留（无调用即无行为），或一起删。
- A 门：`RocketDesignRules.StageContiguityError` + 两处调用 + 窗口三处（可单独回退，不影响其它门）。

## 10. 实测读数（2026-10-30 13:16–13:19，只看日志、未改码）

日志 = `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`
（962 KB，13:19:44 收尾；玩家在抛级后一直暂停）。**无 PFL 相关 Exception/Error**
（2 条 ERROR 是 `cof.moretorture` 重复 packageId + 中文翻译 28 条警告，既有噪声）。

### 10.1 发次概况

`[Launch] body=1 R=5000km → h=500km vC=6030` · `[组装器发射] 网络=1 推力=7200kN 干重=31.80t 工质=400.00t TWR≈2.08`
⇒ 示范火箭（12 机并联 6×2）正常发射。全程**只有一次**成功抛级（手动），一次自动抛级被拒。

### 10.2 分离那一帧（新代码首次实战，数值自洽）

```
[抛级·帧] G1→G2 母舰 Δpos=24.68m Δv=0.207m/s｜两半质量 105800/27035kg
          ｜相对分离速度 1.00m/s（J=21532.8N·s）｜质心 A=(0.0,0.0,24.7) B=(0.0,0.0,-10.9)
[抛级·重建] G1 池 100000.0 → 100000.0 kg｜活动级罐Σ=100000.0 kg｜剩余件=1 实体
```

- `Δpos = 24.68 m = |c_A|` ✓（换参量级与预言一致）；`Δv = 0.207 m/s = |ω×(R·c_A)|`（ω≈0.48°/s）✓。
- `J = 21,532.8 N·s` 与 `v_rel/(1/m_A+1/m_B) = 1/(1/105800+1/27035) = 21,529 N·s` 吻合（0.02% = 显示取整）。
- 两半 Δv：母舰 −J/m_A = **0.204 m/s** + 换参 0.207；碎片 +J/m_B = **0.796 m/s**；相对 = 1.00 ✓。
- 质心 A=+24.7 m / B=−10.9 m（体轴）⇒ 相距 35.6 m、纯轴向 ⇒ **中心冲量无自旋**（与设计一致）。
- 质量口径把燃料算进去了：母舰 105.8 t ≈ 控制 0.1 + 引擎 0.5 + 满罐 100 t + 罐干重 5 t；
  碎片 27.0 t ≈ 400 t 罐干重 20 + 12 机 6 + 残油 ~1 t ✓。
- 抛级后推进池 `100000 → 100000`、活动级罐Σ=100000 ⇒ **正确切到上面级，无"池分叉"** ✓。

### 10.3 一帧碰撞尖峰（唯一像"代价"的读数）

分离所在那 300 步窗口：`[碰撞链成本] 平均=57.9µs 最慢=4376.7µs（第9步/t=15018）｜船对 平均 46.8 / 最慢 4364.3µs`；
随后四个窗口 `37.0/79.0`、`38.4/146.2`、`35.3/62.3`、`37.7/68.8`、`43.5/86.7 µs` ⇒
**只有分离当帧贵（4.36 ms 船对），之后回到 25–45 µs/步**。
没有爆炸、没有 `[ShipCollision]` 撞击记录、没有把两级弹开 ⇒ **"不给间隙/不给豁免"在正确性上成立**；
但 4.4 ms 是**可感知的一帧卡顿** ⇒ 记一条：分离后给 1 步碰撞豁免（或 0.2–0.5 m 初始间距）二选一，下一批做。

### 10.4 两个真问题（都不是本批新代码引入的，但都会被它踩到）

1. **自动抛级阈值与剖面不匹配 ⇒ 上升段从不抛级**：
   · 第一级燃尽时 `池=12688 kg / 400 t = 3.2% > 2%` ⇒ `ShouldStageByFuel` 不满足；之后滑行 `燃烧=False` 池不再下降
     ⇒ **永远等不到 2%**（判据是"油比 ≤ 2% **且**（熄火/已空）"，顺序写反了：应该在**熄火那一刻**就抛）。
   · 最后那次"圆轨化"仍用**第一级**（活动级=1），又烧掉 6,462 kg ⇒ `池=6,226 (1.56%)` 才满足阈值 —— 但此时
     `EnterCircularOrbit` 已经执行 ⇒ 被 N5 护栏拒绝：`[发射] G1 抛级失败：circular-orbit`（1 条，无副作用）。
   · ⇒ 修法建议：判据加"**熄火即抛**"（`!burning` 且本级没在烧 ⇒ 直接 due），或把阈值调到"燃尽占位"（>3.2%）；
     另：`StagesLeft=99` 是哨兵，**抛级失败一次就 `RemoveAt` 删计划**（本次靠手动按钮才抛成）。
2. **"圆轨化"是直接造速度**：`|v|=5375 m/s`（r=5500 km，vC=6030）→ `EnterCircularOrbit` 直接把速度设成 vC=6030，
   **不吃燃料不耗时** ⇒ 第一级带着 27 t 死重飞完全程、**上面级从未点火** ⇒ 这条演示没验到上面级。

### 10.5 探针可用性

`[抛级判据]` 探针 0 条：它走 `TickLog()`，只在 `PerfProbe.TickLog` 开关打开时输出（不是 DevMode）。
⇒ 下次要看判据的池/罐容/油比/燃烧输入，需开 `PerfProbe.TickLog`（或把那 8 行改 `Log.Message`）。
### 10.6 用户两问的答复（2026-10-30，只读分析）

**问①"入轨时油没烧完，不抛也对吧？"**

- **对**：不该把还有燃料、还有用的级扔掉（白扔 Δv；带燃料的碎片还是危险源）。本发手动抛掉的那级
  只剩 ~1 t / 400 t（≈0.25%），才是"该抛"的样子。
- 但**本发"上升段没抛"不能算"对"**：那是判据错位 —— 现在是"油比 ≤2% **且**（熄火/已空）"，
  而制导在 r=5500 km 收油门时还剩 3.2%，滑行期池不再下降 ⇒ **永远等不到**；最后圆轨化又把这级烧到 1.56%
  才满足，但那时已入轨（且被 N5 拒）。⇒ 正确触发应是"**本级任务结束**"（制导宣布本轮燃烧结束 / 切圆轨化），
  不是"油比到某个数"。另外**入轨时应清掉自动抛级计划**（否则只会打 `抛级失败：circular-orbit` 的噪声）。
- ⚠ 别改成"熄火即抛"这种一刀切：制导中途收油门（掠过后再点）会误抛。判据要绑"任务结束"事件。

**问②"分完以后看到我的二级转起来了，是不是磕到了？"**

- **分离代码不会给力矩**：中心冲量沿两半质心连线 ⇒ `Δω ≡ 0`（纯核判据 #4/#7 已证 L 守恒且无自旋）；
  `recenter/RemoveParts/ResetSweepHistory` 都不碰 `angularVelocity`。
- **日志反推：分离前船本来就在慢滚** —— `Δv=0.207 m/s = |ω×(R·c_A)|`、`|c_A|=24.68 m`
  ⇒ `ω = 0.0084 rad/s ≈ 0.48°/s`。所以至少有 1/3 的解释是"本来就在转"（14 s ≈ 6.7°，慢滚）。
- **"磕到了"仍很可能成立**（3 个候选，按可能性）：
  1. **分离当帧贴面接触**：两组零间隙，零件跨组相贴；船有 0.48°/s 时，界面两侧零件的相对速度里带
     横向分量 `≈ ω·|Δc| ≈ 0.3 m/s`，只要某个接触对的法向是横向且该分量"+", 求解器就会给它法向+摩擦冲量
     ⇒ **横向踢 + 转一点**。同一帧 `船对 4.36 ms` 说明那帧确实解了一批接触。
  2. 姿态控制器/制导在分离后继续命令旋转（SAS 保持/圆轨化转向）。
  3. 慢滚原本就有，只是分离后没了 27 t 死重、参照变了才注意到。
- **判别手段**（下一批加一行读数即可）：`[抛级·帧]` 里补 `ω前/ω后`，以及"该帧与对方的接触数/法向冲量和"。
  若 `ω后` 明显大于 `ω前` ⇒ 是磕的；若相等 ⇒ 只是慢滚/控制器。
- **修法**：**分离后 1 步碰撞豁免**（跳过这两组之间的接触）—— 同时消掉 `4.36 ms` 卡顿和"磕一下"的可能，
  成本极低；比"给 0.2–0.5 m 初始间距"更干净（不引入瞬移、不破坏"原点=质心"）。
## 11. 施工批二（2026-10-30 晚）：**级间空隙**（用户方案）—— 已部署 `08BC23FF…`

### 11.1 方案（用户提的，比"碰撞豁免"好）

装配时在**每一处级边界**留出 `StageGapMeters = 0.3 m` 的空当 ⇒ 抛级瞬间两组 AABB 不相交 ⇒
**一对接触都不会产生**。依据：窄相要 `depth > 0.0` 才算接触（`CombatManager.cs:2732/2938/2965/2984/3003/3022`），
宽相 `AabbOverlap` 是**纯重叠、无 margin** ⇒ 只要空隙 > 0 就够，0.3 只是"看得像接缝"的折中。
⇒ 同时消掉 §10.3 的 **4.36 ms 贴面求解尖峰** 和 §10.6 的**"磕一下/二级被踢转"**；
气动不受影响（`GetGroupAeroShape` 是整船包围盒，"空当也算面积"已写在注释里）。

### 11.2 改了什么（全部 opt-in，默认 0 ⇒ 既有调用点逐位不变）

| 文件 | 改动 |
|---|---|
| `GroundAssembly/RocketDesignRules.cs` | 新常量 `StageGapMeters = 0.3f`（注释写清原理/取值范围） |
| `GroundAssembly/DesignPartAssembler.cs` | `BuildParts(..., float stageGapMeters = 0f)`；级号一变 `zCursor -= gap`；`useExplicitPose` 条目跳过（位姿由调用方权威） |
| `GroundAssembly/RocketSchematic.cs` | `Build(..., float stageGapMeters = 0f)` + `RocketSchematic.stageGapM`；`totalHeightM` 计入空隙 |
| `GroundAssembly/Window_RocketAssembler.cs` | 预览传常量；画到级边界先 `y += stageGapM*scale` 再画分隔线（缝就在分隔线处） |
| `GroundAssembly/CompRocketAssembler.cs` | 检视面板"总高"用同一常量（读数与真实几何一致） |
| `Launch/LaunchService.cs` | 发射装配传 `RocketDesignRules.StageGapMeters`（**只有火箭发射链开**；舱盒/地图船/载荷路径保持 0） |
| `PioneerFramework.Tests/DesignPartAssemblerTests.cs` | +4：边界处让出 0.3、同级不受影响、显式位姿不被平移、示意图总高 +0.3 / 单级不变 |

### 11.3 判据

| 口径 | 读数 |
|---|---|
| Debug 构建 | 0 error / **209 warning**（= 基线） |
| 游戏套件 | **981 / 983**（+4 空隙判据；2 条既有红） |
| 纯数学 | **859 / 859** |
| 确定性双构建 | `08BC23FF…` 同字节 |
| 交付件 / 部署 | 仓库 = 游戏目录 `08BC23FF…`（2,367,488 B） |

### 11.4 代价与遗留

- **视觉**：40 m 箭体上一条 0.3 m 缝（0.75%），正好落在原来的级分隔线上；上面级喷管悬在缝里（真实级间段的样子）。
- 总长 +0.3 m / 级边界（检视面板与预览同步）；`[抛级·帧]` 的 `Δpos` 会涨 ~0.15 m（无意义）。
- **将来**若做"结构连接/断裂"，级间缝要显式豁免（登记）。
- **没做**（独立问题，等下一批）：① 抛级触发从"油比 ≤2%"改"本级任务结束"；② 入轨时清自动抛级计划；
  ③ `[抛级·帧]` 补 `ω前/ω后`（用来确认"磕一下"确实消失）。
- **未实测**：本批只过构建/单测/确定性；游戏内还没飞（下次飞应看到：碰撞成本窗口**没有** 4–5 ms 尖峰、
  抛级后二级不再被踢转、两级之间有一条细缝）。

## 12. 用户裁定（2026-10-30 晚）：**油烧干抛级（判据不动）+ 圆轨先物化再分离** —— 已部署 `FABCD754…`

### 12.1 两条裁定

1. **"油烧干抛级是对的"** ⇒ 抛级判据**保持原样**，不加"任务结束"事件：
   现行 `ShouldStageByFuel` 已经是 —— 池 ≤ 容量×2% **且**熄火 ⇒ 抛；**池 ≤ 0 ⇒ 立刻抛（哪怕还在"燃烧"状态）**。
   所以 13:18:04 那次自动抛级**不是判据错**：当时池已烧到 1.56% 且熄火 ⇒ 判据成立，它确实触发了。
2. **"圆轨抛级有问题那抛级先退圆轨不就行了"** ⇒ `TrySeparateStage` **不再拒绝圆轨档**，改成
   `if (parent.IsCircularOrbit) parent.ExitCircularOrbit();` 再照常分离（DevMode 打一行
   `[抛级] G… 先退出圆轨解析档（物化位置/速度）再分离`）。

⇒ §8.10 的 **N5（圆轨拒绝）**、§10.4 ① 的"被护栏拒绝"、§10.6 的"该拒绝"三段口径**均被本条取代**。
现在同样的时序（入轨后油比降到 2% 以下）会**成功抛级**，不会再有 `抛级失败：circular-orbit`。

### 12.2 机制依据（`ExitCircularOrbit` 真的会物化）

`SpaceEntityGroup.ExitCircularOrbit()`（`Base/Core/SpaceEntityGroup.cs:2388`）：
按 `circular*` 参数算出**当前位置/切向速度**写回 `CurrentOrbit.positionSystem/velocitySystem`、
清 `circularCentralBodyId/Radius/AngularVelocity/StartAngle/StartTick/Normal/RadialRef`、`InvalidateOrbitCache()`、
`ExitOrbitKeeping()`，最后 `IsCircularOrbit = false`。
⇒ 之后再改原点/速度**不会被下一步覆盖**；重定与分离的守恒式照旧成立。

### 12.3 代价（要记账）

- **抛级会让船退出解析圆轨档**：之后走数值积分（每步 Kepler 推进），轨道会缓慢漂移、也不再享受"解析档"的廉价/精确。
  `EnterCircularOrbit` 是**强制圆轨**（v 取 √(μ/r)），拿它"回档"等于把轨道抹平 ⇒ 不做自动回档。
- 碎片同理（继承物化后的状态）。

### 12.4 判据

| 口径 | 读数 |
|---|---|
| Debug 构建 | 0 error / **209 warning**（= 基线） |
| 游戏套件 | **981 / 983**（2 条既有红） |
| 纯数学 | **859 / 859** |
| 确定性双构建 | `FABCD754…` 同字节 |
| 交付件 / 部署 | 仓库 = 游戏目录 `FABCD754…`（2,368,000 B） |

### 12.5 未改 / 未实测 / 回退

- **未改**：`autoStageFuelFraction = 0.02`、`StagesLeft = 99` 哨兵、失败即 `RemoveAt`（都符合"油烧干即抛"口径；
  抛完最后一级后 `MaxStage = 0` ⇒ `single-stage` ⇒ 删计划属终态，合理）。
- **未实测**：仍只是构建/单测/确定性；游戏内要验的是"入轨后自动抛级能成，且不会再打 `circular-orbit`"。
- **回退**：该块换回 `if (parent.IsCircularOrbit) { reason = "circular-orbit"; return null; }` 即可。

## 13. 用户裁定（2026-10-30 晚）：**圆轨化收尾要中和角速度（消旋）** —— 已部署 `5C3F9129…`

### 13.1 动机（日志复盘得出）

圆轨化本身**不写 ω/rotation**（`BeginCircularize` / `TryCompleteCircularize` / `EnterCircularOrbit` /
`ExitCircularOrbit` 四段全查过，只写位置/速度/轨道参数 + 扣工质）。但圆轨化成功 = **制导交接点**：
`RocketLaunchController` 随后 `EndBurn` → `aeroAlignToAirflow=false` → `BeginCircularize` →
`activeLaunches.RemoveAt` ⇒ **之后没有任何东西再写 ω**，而空间里也没有阻尼 ⇒
交接瞬间的残余 ω 被**永久冻结**，玩家看到"二级一直在转"。
日志实证：`[抛级·帧] Δv=0.184 m/s` = `|ω×(R·c_A)|`、`|c_A|=24.92 m` ⇒ 交接时横向 ω⊥≈0.42°/s（已非零）。
（⚠ 这条读数只约束横向分量：绕长轴的**滚转**在日志里完全测不到，可以更大。）

### 13.2 改了什么

`SpaceGameComp.TryCompleteCircularize` 成功分支，在 `EnterCircularOrbit` 之后加一步消旋：

```csharp
bool manualRotation = SteeringController.IsOpen && SteeringController.GroupId == group.GroupId
    && (SteeringController.AnyRotation || SteeringController.SasKind != SasTargetKind.None);
double spinBeforeDeg = group.angularVelocity.magnitude * Mathf.Rad2Deg;
if (!manualRotation) group.angularVelocity = DVector3.zero;
```

- **不碰 rotation**：只停转，不改朝向。
- **手动旋转/SAS 在控时不碰 ω**（判据与机动队列消旋那处 `SpaceGameComp.cs:5127` 一致），避免抢玩家输入。
- 两条进入路径都覆盖：发射链 `BeginCircularize → TryCompleteCircularize`、机动链 `:4957 TryCompleteCircularize`。
- **顺带白送一条读数**：成功日志后面追加 `｜已消旋（交接前 |ω|=X.XXX°/s）`（手动在控则打"保留"）——
  这就是之前要的"松手瞬间 ω"探针，不用再单独加。

### 13.3 判据

| 口径 | 读数 |
|---|---|
| Debug 构建 | 0 error / **209 warning**（= 基线） |
| 游戏套件 | **981 / 983**（2 条既有红） |
| 纯数学 | **859 / 859** |
| 确定性双构建 | `5C3F9129…` 同字节 |
| 交付件 / 部署 | 仓库 = 游戏目录 `5C3F9129…`（2,368,000 B） |

**无单测**：该路径要 `CelestialBodyManager`（`TryComputeCircularState`），headless 起不来；
判据只能靠游戏内那一行日志（`已消旋（交接前 |ω|=…）`）。

### 13.4 遗留/未做

- **圆轨化失败的交接**（`BeginCircularize` 返回 false，`:466` 之后仍 `activeLaunches.RemoveAt`）**没有消旋** ——
  那时船也是"交给玩家且没人再写 ω"。要不要同样消旋，等裁定（一行的事）。
- 分离瞬间的接触（若有）仍会给一次横向/滚转冲量：消旋只解决"交接时带进去的 ω"，
  不解决"分离撞出来的 ω"。**若下次飞行后二级仍转，就是分离接触** ⇒ 走"间隙 0.3→0.5 / 1 步豁免"那条。
- **未实测**。

### 13.5 实测

**用户 2026-10-30 22:40 确认：圆轨化收尾消旋正常工作（二级不再转）** ⇒ 说明"交接瞬间的残余 ω"确实是主因之一；
交接后没人写 ω + 空间无阻尼这条机制也得到反证（一消旋就稳）。

## 14. 未闭合清单（2026-10-30 22:40 盘点；本线唯一权威）

### 14.1 ~~待实测/待判定~~ → **✅ 2026-10-30 22:36 实测结案：分离帧零接触（H1）**

1. **分离瞬间到底还有没有接触**（级间 0.3 m 空隙是否真的把两组分开）：§11 那次日志在分离帧仍有
   `船对 6.27 ms`、`候选=75`、`接触收集/解算/位置投影` 首次计时。两种解释未区分：
   **H1** 横置船体的世界轴 AABB 必然相交 ⇒ 宽相照配、胶囊窄相 0 接触，6.27 ms 是"首次真跑（JIT+组缓存）"；
   **H2** 真有接触 ⇒ 仍然会磕。
   **判定探针**（下一批）：分离后**下一步**打 `G1↔G2：接触数 / 法向冲量和 / 组 AABB 轴向间隙 / ω前ω后`。
   H1 ⇒ 结案；H2 ⇒ 间隙 0.3→0.5，或分离后 1 步豁免。
   ⚠ 现在"交接时的残余 ω"已经被消旋堵死 ⇒ **若还会看到二级转，基本就是 H2**。

**✅ 结案证据（22:34:29–22:38:12 那次飞行的日志）**：

- 分离帧精确时间：`22:36:15.713 进入圆轨（已消旋，交接前 |ω|=0.436°/s）` → `15.747 先退出圆轨` → `15.749 抛级`
  → `15.777` 该步的碰撞链首次打印。首次子段**只有** `组缓存=1108.6µs`、`球快筛=107.0µs`、`扫掠盒=0.7µs`；
  **`接触收集` / `最深对` / `解算` / `位置投影` / `CCD` 整场一次都没触发** ⇒ 窄相止步于**球快筛**（全部候选被拒）。
- 26 个成本窗口：分离帧 `船对 31.5/1887.8 µs`（首次建缓存+JIT），之后稳定 **60–120 µs**；
  **没有**上一轮的 6.27 ms 级尖峰；`[ShipCollision]`=0、爆炸=0、坠毁=0、Exception=0。
- `[抛级·帧] Δv=0.000 m/s`（ω 已被消旋 ⇒ 换参项归零，自洽）；两半 105800/29058 kg、`J=22796.8`。
- **判据口径**：`碰撞子段·首次` 每场每子段只打一次 ⇒ "整场没出现 `接触收集`" = **整场没有产生过接触**，
  因此分离帧也没有。⇒ **H2 排除**：0.3 m 级间空隙够用，**不需要**加到 0.5，也不需要"分离后 1 步豁免"。

**副产品读数（回答了§13 的"残余 ω 哪来的"）**：本次三处交接的 `|ω|` 分别是 **0.436 / 7.801 / 2.951 °/s**
（第二处是机动预对准留下的 7.8°/s，一秒转 7.8° ⇒ 最显眼）。消旋后均为 0。
另：G2（碎片）的 2.951°/s **不是分离带来的**（分离时父组 ω=0，拷贝的是 0），且本场零接触 ⇒ 只能是分离后玩家/RCS 给的。

### 14.2 ~~待用户裁定~~ → **✅ 2026-10-30 22:42 用户裁定：B 组四条全部「维持现状」（不改代码）**

| # | 原议 | 裁定 | 维持现状的含义 / 后果 |
|---|---|---|---|
| 2 | 圆轨化**失败**的交接要不要也消旋 | **维持现状（不消旋）** | 失败路径（残差 > 25 m/s）极少见；那条船玩家还在开，可自己 SAS 消旋。要改就是一行的 `manualRotation` 分支，留作将来 |
| 3 | N3：控制核心必须在最小 stageId（上面级） | **维持现状（不做这个门）** | 设计门就保持现在两道：引擎在本级末尾、同级行连成一段。**不再新增**"控制核心在上层"这类门 |
| 4 | 2% 预留 ⇒ 被抛级带走 ~3–4.6 t 残油 | **维持现状（`autoStageFuelFraction = 0.02` 不动）** | 残油风险只在"碎片会爆/会烧"的模型下才成立，本仓没这模型 ⇒ 无害；想更"烧干"时才改 0.005 |
| 5 | 自动抛级失败一次就 `RemoveAt` 删计划 | **维持现状** | 现有 reason（single-stage / empty-stage / would-orphan / multi-entity / 退化几何）都是终态 ⇒ 删掉是对的；不改成"仅终态才删" |

⇒ **§14 的"待裁"清零**。剩下只有 14.3 三条小活（碎片坠落消息、探针开关、老档在飞火箭不追溯）。

（下面是原提案原文，仅供追溯；裁定以上表为准。）

## 15. 用户裁定（2026-10-30 22:5x）：**射弹跳过残骸** —— 已部署 `256B81D1…`

### 15.1 裁定与改动

**推翻 B5 / D-P7 的"残骸挡弹"**。`CombatManager.TryPickHitPart`（`Combat/CombatManager.cs:908`）加一条：

```csharp
if (p == null || p.isDestroyed) continue;   // 射弹跳过残骸（2026-10-30 裁定）
```

⇒ 子弹**穿过残骸**、命中它后面最近的那件**还活着**的件；**整船全成残骸**时该函数返回 false，
命中链继续（`CheckSegmentGroupHit` 落到 `return false`）⇒ **弹丸不被残骸吃掉**。

### 15.2 影响面（改了哪些、没改哪些）

| 路径 | 现状 |
|---|---|
| 主射弹（`CheckSegmentGroupHit`） | ✅ 跳过残骸；整船残骸 ⇒ 不命中 |
| 光束（`:5491` 复用同一 picker） | ✅ 不再给残骸补伤害；⚠ **整船残骸时仍被 AABB 最近命中遮挡**（光束不穿），未改 —— 登记 |
| 船-船碰撞 | **不变**：残骸仍参与（`CountUsableParts` 只排除 `noCollide`，`noCollide` 全仓无写入点；包围盒也含残骸） |
| 爆炸范围伤害 | **不变**：`if (part.isDestroyed) continue;`（不给残骸补刀） |
| 导弹/弹头 | **不变**：`MissileSegmentHitsTarget` 是**组 AABB 级**接触判定 ⇒ 弹头仍会在残骸上引爆（不穿） |

### 15.3 判据

| 口径 | 读数 |
|---|---|
| Debug 构建 | 0 error / **209 warning**（= 基线） |
| 游戏套件 | **982 / 984**（+1 新判据"整船残骸不吸弹"；2 条既有红） |
| 纯数学 | **859 / 859** |
| 确定性双构建 | `256B81D1…` 同字节 |
| 交付件 / 部署 | 仓库 = 游戏目录 `256B81D1…`（2,368,000 B） |

测试改动（**翻转判据，不是软化**）：`PartHitSelectionTests`（`DestroyedPart_IsStillHit` → `DestroyedPart_IsSkipped_AlivePartBehindIsHit`，
新增 `AllPartsDestroyed_HulkDoesNotAbsorbShot`）· `DamagedPartSemanticsTests`（`DestroyedPart_StillHitByRay` → `DestroyedPart_NotHitByRay`）·
`MultipartAcceptanceRunner` 判据"残骸不再挡弹"。

### 15.4 回退

把 picker 里那行恢复成 `if (p == null) continue;`，三处判据翻回去即可（单点 + 三个测试）。

### 15.5 ~~待办~~ → **✅ 已完成：三条路径全部跳过残骸**

- **光束（已改）**：候选循环改成"**先选件、再提交命中**" —— 全是残骸的实体 `continue`（光束穿过去找后面的船），
  不再被 AABB 最近命中卡住。判据：原来的 `closestT/hit/hitGroup/hitEntity/hitPartIndex/hitShip/entryShip`
  全部挪到选件成功之后提交；无 Part 数据的实体仍走 AABB 兜底。
- **弹头（已改）**：`ResolveEntityContacts` 在目标实体循环里加 `if (!ey.HasAlivePart) continue;`
  ⇒ 纯残骸实体不产生接触、弹头穿过去。仍是 AABB 级粒度（部分损毁的船照常接战）。
- **新增共用判据** `SpaceEntity.HasAlivePart`（线性扫，全仓唯一"纯残骸"判定；**不要**给它按 `partSetVersion` 加缓存 ——
  `isDestroyed` 有直接写入路径）。测试：`DamagedPartSemanticsTests.HasAlivePart_TracksWreckState`。

### 15.5.1 性能口径（用户问"HasAlivePart 压力大吗"，2026-10-30 23:2x）

- **调用点只有 1 处**（`ResolveEntityContacts` 的弹头接触解析）；光束/射弹路径**不调它**（`TryPickHitPart` 自己逐件跳 `isDestroyed`，零额外扫描）。
- **单次成本**：O(件) 的 bool 读 ≈ **1–2 ns/件**（Release）⇒ 20 件 ≈ 30 ns、256 件 ≈ 0.4 µs。
- **调用量**：原本放在 AABB 之前 ⇒ 每步"弹群实体 × 目标实体"次（8 弹 × 3 目标 = 24 次/步，≈0.7 µs）；
  已改成**只在 `MissileSegmentHitsTarget` 几何命中之后**才查 ⇒ 变成"每次真接触一次"（战斗中就是几次/秒 ⇒ 纳秒级）。
- 结论：**压力可以忽略**；纪律写进 `HasAlivePart` 的 XML 注释（"只允许在几何命中之后调用"）。
- 判据：0 error / 209 warning、游戏 **983/985**、纯 859/859、确定性 `C16C27CD…`、部署仓库=游戏目录（2,368,000 B）。

### 15.6 判据（三条路径全跳过残骸这一版）

| 口径 | 读数 |
|---|---|
| Debug 构建 | 0 error / **209 warning** |
| 游戏套件 | **983 / 985**（+1 HasAlivePart 判据；2 条既有红） |
| 纯数学 | **859 / 859** |
| 确定性双构建 | `ADF7E0D0…` 同字节 |
| 交付件 / 部署 | 仓库 = 游戏目录 `ADF7E0D0…`（2,368,000 B） |

## 16. 火箭外壳渲染：规格锁定 + 步 1（纯几何）已落地（2026-10-30 23:4x）

### 16.1 规格（用户 2026-10-30 逐条确认）

| 条目 | 锁定值 |
|---|---|
| 几何风格 | **24 边**（lowpoly）**棱柱 + 棱台**组合；**圆截面**（半径 = `max(x,y)/2`） |
| 每级 | 各自一段壳；**壳代替零件盒**渲染（被包住的件不再画） |
| 级间 | 每级在与**更小编号（上方，0 = 上面级）**对接的一侧对齐该级尺寸 ⇒ 顶部一段棱台 |
| 0.3 m 空隙 | **归编号较大一侧**（落在下面那级壳内 ⇒ 外形连续，缝在对接面）——与 `DesignPartAssembler:105` 实际插入位置一致 |
| 引擎 | **算进筒径**（活动级也算）；**非活动级 / 碎片**把引擎包进壳（底封口）；**活动级**底部开口露喷管 |
| 整流罩 | 只认 **0 级最上面的载荷件**；罩 = 棱柱（下 35%）+ 棱台（上 65%），**顶面很小**（顶径 = 0.15×直径，避免锥尖）；罩下缘 = 0 级壳顶 |
| 损毁 | 按**站**上色（该站有损毁件 ⇒ 这段用残骸色） |

### 16.2 步 1 已落地（纯核，无 Unity 依赖）

`Base/Core/RocketHullCore.cs`：输入 `Part[]`（stageId/centerZ/lengthZ/halfX/halfY/destroyed/isEngine/isPayload）+
`activeStage` + `jettisoned` ⇒ 输出 `bands`（每段 zTop/zBottom/rTop/rBottom/destroyed/isFairing）+ `caps`（封底）+ 整流罩参数。
判据（`PioneerFramework.Pure.Tests/RocketHullCoreTests.cs`，**7/7 绿**）：
24 边常量 · 引擎算进筒径且活动级底开口在引擎顶面 · 两级时下级壳顶 = 上级壳底 且 0.3 m 空隙在下级壳内 ·
碎片包引擎并封底 · 整流罩只在"0 级最上面的载荷件"时出现且 = 棱柱+棱台、顶面 < 0.5×底半径 · 损毁按站上色 · 空输入。

**判据**：Debug 构建 0 error / 209 warning；纯数学 **866/866**。

### 16.3 步 2 已完成（2026-10-30 23:5x，`AC383055…` 已部署）

落地文件（**全部在渲染层**）：`PFView/RocketHullCore.cs`（纯几何，7 条判据）·
`PFView/RocketHullMesh.cs`（分段→3 网格 + "被包住"partId 集 + `partSetVersion` 缓存）·
`ShipModelRenderer.DrawHull`（三批颜色，复用 `WorldQuadBatch`）·
`MainTabWindow_PFView.Scene.cs`（有壳 ⇒ 画壳 + 只补画"露出的活动级喷管"）。
碎片判定是**渲染侧推断**（实体没有控制核心 ⇒ 被抛级 ⇒ 包引擎/封底），不改任何游戏状态。
判据：0 error / 209 warning · 纯 **866/866** · 游戏 **983/985** · 确定性 `AC383055…` · 仓库=游戏目录。

原设计稿（供追溯）：

1. `PFView/RocketHullMesh.cs`：把 `bands` 转成 24 边形环网格（每 ring 24 顶点，棱柱/棱台同构），按"健康/残骸/整流罩"三批交给
   `WorldQuadBatch.Flush`（复用现有 Toon 描边）；封底用三角扇。
2. `Scene.cs` 的 `DrawRuntimeParts` 前加分支：**有壳 ⇒ 画壳 + 只画"没被包住"的件（活动级引擎）**；无壳（无图/无零件）⇒ 旧路。
3. 缓存：键 = `entity.partSetVersion`（损毁/重定/分离都会 bump）⇒ 零件集不变就不重建网格。
4. DevMode 开关（一键切回零件盒）便于对照。

### 16.4 两个待确认

- **视觉后果**（✅ 已按用户"考虑引擎"确认）：引擎算进筒径 ⇒ 活动级筒身和喷管环一样宽，喷管从筒底露出。
- **设计门**：现在只是渲染规则（载荷件在别处就不画罩）；要不要新增"**载荷件必须放在 0 级最上面**"这条"拒绝设计通过"的门？—— 新增门需要你点头。

---

## English Translation

# Handoff 2026-10-30: Issue Register (② Fixed; ① Awaiting Ruling on C)

> This document originated from the user's instruction "record our issues now"; subsequently the user added: "1. Let's discuss again whether C is truly the most fundamental. 2. Delete it directly."
> ⇒ **Issue ② has been implemented via "delete it directly" (deployed `1648CF25…`)**; **Issue ① is still registered + trade-off analysis of C, no code touched yet.**
> Code context (parallel engines / design gate / ordering + cylinderization) is in `Handoff-20261029-Parallel-Engines-and-DesignGate.md`.

## 1. Current Status

- **Deployed `AC383055…` (2,376,704 B)** (§16 rocket hull rendering wiring; prior = `C16C27CD…` all three paths skip wrecks, `5C3F9129…` circularize despin, `FABCD754…` materialize circular orbit before staging, `08BC23FF…` inter-stage gap, `C0876C13…` Gate A + batch remove + separation rewrite); repo = game directory same hash;
  build 0 error / 209 warning (= baseline).
- All 8 construction batches landed (§9–§16). Current criteria: Debug 0 error / 209 warning; pure math **866/866**; game **983/985** (2 pre-existing reds); determinism `AC383055…` byte-identical; repo = game directory.
- Two user-registered items:
  - **① Positions are not strict during staging ⇒ overlap on separation** — **✅ Fixed and measured** (§9–§12: Gate A + 0.3 m inter-stage gap + both-halves COM recenter + central impulse + materialize circular orbit before staging)
  - **② Ugly and useless yellow main-thrust direction indicator is still there** — **✅ Fixed (deleted directly)**, §3.2

## 2. Issue ①: Stage Separation Does Not Produce Separation (Position / Velocity / Stage ID All Loose)

### 2.1 Field Evidence (All Verified from Code, Not Speculation)

1. **New group copies parent orbit state directly, zero offset and zero relative velocity** —
   `SpaceGameComp.TrySeparateStage` (`Base/Game/SpaceGameComp.cs:985`):
   `group.CurrentOrbit = new OrbitState { positionSystem = parent…, velocitySystem = parent…, rotation = parent… }` (:1011–1016);
   new entity `new SpaceEntity(...)`'s `Position` is **not set** (defaults to 0, :1020–1028),
   and part `positionShip` values come along verbatim (`entity.SetParts(jettisoned)`) ⇒ **both groups have identical origin, attitude, and velocity.**
   ⇒ Whole-repo grep finds zero "separation impulse / relative velocity / axial offset" (`separationImpulse|分离.*冲量` both 0 hits).
2. **Parts sit flush face-to-face** — `DesignPartAssembler` advances station by station using `stackLength` (`zCursor -= stackLength`),
   **zero gap** between stations and no interstage ring inserted ⇒ parts on opposite sides of the cut plane touch face-to-face (penetration is exactly 0; any attitude or numerical jitter turns it negative).
3. **Stage IDs are allowed to interleave in the stack** — `StagePartition.Split` (`Base/Core/StagePartition.cs:24`) only splits into two piles by
   `part.stageId == maxStage`, **ignoring stack order**; and on the design side `+Stage/−Stage` (`ShiftPartStage`) only changes the number:
   `EnginePlacementError` only requires "engines in this stage are at the end of this stage," **not that parts of the same stage form a contiguous block** ⇒
   a design like `[Control 0, Tank 1, Engine 0, Tank 1, Engine 1]` **passes the design gate**, and after splitting, the two groups' z-intervals **genuinely interpenetrate**.
4. **Both groups are collidable** — new group `IsCollidable = true` (`SpaceGameComp.cs:1008`),
   parent group created by `LaunchService` has `IsCollidable = true` (`Launch/LaunchService.cs:158`)
   ⇒ overlap enters `CombatManager` on the very next physics tick: `CollectPartContacts` → `CollisionSolver.Resolve`
   → **up to 8 rounds of position projection** (`Combat/CombatManager.cs:3786–3821`) ⇒ jitter / bouncing apart / energy injected by velocity solver.
5. **New group's origin is not its own origin** — the jettisoned stage's part coordinates are still relative to the **parent group's origin** (e.g., z≈−40…−46 m),
   yet the new group's `positionSystem` is the parent group's origin ⇒ its orbital state / COM bookkeeping carries a "half-ship" systematic offset.
   (That is the other half of what the user meant by "positions are not strict"; visually the two stages also sit glued in place, looking unseparated.)

### 2.2 Conclusion

Staging today is only a **logical group split**: no geometric separation, no relative velocity, and no geometric guarantee that "same stage must be contiguous."
In the happy case where **both stage blocks are contiguous** and **completely motionless**, they might merely "sit glued together"; once stage IDs interleave, or the collision solver sees penetration,
it becomes the "overlap on separation" the user observed.

### 2.3 Fix Directions (**Pending Approval; Do Not Start Unilaterally**)

- **A (design gate, cheapest)**: add "**same stage must be contiguous**" to `RocketDesignRules` (rows with the same stage ID form one contiguous segment in the stack),
  or more thoroughly: change `StagePartition.Split` to **split at stage boundaries in stack order** (ignore stage numbers, only recognize "contiguous segments").
  ⇒ Geometrically guaranteed not to overlap. **Cost**: see §5 criteria and window prompts.
- **B (separation action)**: on staging, give the new group an **axial offset** along −Z (ship axis, rotated to world frame by `rotation`) (stage length + 1–2 m gap)
  and **0.5–2 m/s relative velocity**; optionally give a 0.3–1 s **collision grace window** (new field `collisionGraceTicks`).
  Isomorphic to real separator "spring push-off." ⚠ Whether to conserve momentum (small opposite Δv on parent, split by mass ratio) is optional.
- **C (origin convention)**: shift the jettisoned stage's part coordinates to **its own** center, so the new group's `positionSystem` is its own center of mass.
  ⚠ **C alone cannot cure overlap** (algebraic proof in §8.2) — it cures the "position readout / altitude / aero / landing / camera / docking distance" family.
  C has three granularities: **C1** recenter only at separation (~15 lines, same place as B, cheapest), **C2** recenter at assembly (touches launch chain +
  map-anchor exception), **C′** change `GetGroupPos` semantics (highest risk, not recommended).
- **D (fallback)**: just stop overlapping ⇒ A + B (leave C alone), and accept the cosmetic issue that "new group's position readout carries a half-ship offset."

## 3. Issue ②: Yellow Main-Thrust Direction Bar Still Present (**Fixed by "Delete Directly"**)

### 3.1 Field Evidence (At Registration)

1. **Drawing**: `ShipModelRenderer.HeadingBarColor = (1f, 0.75f, 0.15f, 1f)` (`PFView/ShipModelRenderer.cs:144`) —
   pure yellow; `DrawHeadingBar` stretches the **same cube mesh** into
   a thin bar of `(width, width, barLen)` (:150–163), `width = max(barLen×0.08, 0.05)`,
   `barLen` supplied by caller (close range = bounding-box diagonal × 0.7, **floor 3 view units = 30 m**; far range = marker size × 1.5)
   ⇒ a **long yellow stick piercing straight through the hull**.
2. **Two call sites**:
   - Far-range billboard path: `MainTabWindow_PFView.Scene.cs:468–469`, gated by `if (!GroupHasMapEntity(g))`;
   - Close-range part draw: `Scene.cs:557–571`, drawn **unconditionally** after `if (drewRelief) return;`.
   **Both only skip "formations that have a Map."**
3. **User's 2026-10-02 instruction only landed halfway**: "remove that yellow indicator" only landed on **formations with a Map (relief)**;
   and on 2026-10-28 the user set a hard constraint "**launched rockets never have a map**" ⇒ all rockets we launch now are **mapless formations**,
   falling squarely onto those two drawing paths.
4. **No information lost**: main-thrust axis readout remains — navball T marker, left column "Main Thrust Axis (T marker) / Azimuth / Elevation"
   (`PFView/MainTabWindow_PFView.Layout.cs:427–436`), right-column legend "T Main Thrust Axis" (:456).

### 3.2 Done (User 2026-10-30: "Delete Directly")

**Everything** deleted is presentation layer, 0 lines of physics/data:

| Location | What was deleted |
|---|---|
| `PFView/ShipModelRenderer.cs` | `HeadingBarColor`, `HeadingBarWidthRatio`, `HeadingBarMinWidth`, entire `DrawHeadingBar(...)`; class header comment line for "heading bar" changed to "entirely removed" |
| `PFView/MainTabWindow_PFView.Scene.cs` | `if (!GroupHasMapEntity(g)) DrawHeadingBar(...)` + `GroupHasMapEntity` method in far-range billboard; yellow bar block at the end of close-range `DrawGroupParts` (including `drewRelief` variable and `hull×0.7` computation) + private `DrawHeadingBar` method |

- Criteria: `HeadingBar|GroupHasMapEntity` references in `Source/**/*.cs`: **2 files → 0** (old copy in `bin/` excluded);
  navball T marker and left-column "Main Thrust Axis (T marker)" text **kept**; `drawHeadingBar` does not touch any physics/data path.
- Readout: build 0 error / **209 warning** (= baseline); pure **849/849**; full game **970/972** (same 2 pre-existing reds);
  determinism double build `1648CF25…`; artifact = deployed = repo (2,361,856 B).
- ⚠ **Not visually verified**: did not enter the game after deletion (pure deletion, low risk; next time in PFView, verify neither close nor far range shows a yellow bar).

## 4. What Both Issues Share

Both were "**written under old assumptions** that changed in the 10-28 batch":
① Assumption = "ship is stacked flush, staging just swaps groups, origin≈COM" (old single-part/single-pool simplification);
② Assumption = "launched rockets have a map, so only Map formations draw the yellow bar" (so mapless rockets slipped right through).
⇒ When fixing, do not just patch the symptom — **write the assumption into code comments / assertions**.

## 5. Decisions Needed Now (For User)

1. Issue ①: **A+B** (fix overlap first) or **A+B+C1** (also straighten out the jettisoned stage's position convention, ~15 lines)?
   Should C2 (global recenter at assembly + "where is the ship" consumer inventory) be scheduled separately?
   **My recommendation: A+B+C1 in one batch, C2 tracked separately.**
2. Issue ②: already completed via "delete directly" (§3.2); no further choice needed.

## 6. Not Done / Not Verified

- **Issue ①: zero lines changed** (awaiting ruling in §5).
- Issue ②: **not visually checked** after edit (pure delete, low risk; check close/far markers next time in PFView).
- Issue ①'s "overlap" is currently **deduced from the code chain** (no separation action + interleaved stage IDs allowed + both collidable),
  without per-frame in-game readout (user already reported the symptom) — when fixing, first add a one-shot readout:
  `[抛级] AABB overlap volume / min gap of two groups | new group origin offset R·com`, fly a two-stage rocket and read the numbers.

## 7. Rollback

- Issue ②: touched `ShipModelRenderer.cs` + `MainTabWindow_PFView.Scene.cs`; safest to revert by hunk
  (⚠ both files also carry other uncommitted changes; do not run whole-file `git checkout`).
- Issue ①: no changes, no rollback needed.

## 8. Discussion: Is C "the Most Fundamental"?

### 8.1 Conclusion

**It is fundamental to the "position convention," not to "separation overlap."**

- Doing C alone **moves zero parts in world coordinates** (§8.2) ⇒ what overlapped still overlaps. The mandatory fixes for overlap are **A (no geometric interleaving of stages) + B (actually apply displacement/velocity)**.
- But C does touch a deeper disease: after replacing the capsule box with "stacked parts" on 2026-10-28, `positionSystem`'s semantics
  **quietly shifted from "capsule center" to "nose"**, while "where is the ship" consumers were never re-audited ⇒ the whole ship carries an
  **attitude-dependent half-ship offset** (30–60 m on the current rocket). That is the full picture of "positions are not strict," not just staging.
- The physics layer is **already** COM-aware: `CollisionBodyState.CenterOfMassWorld = Position + R·com`,
  `CollisionSolver` lever arm uses `contact − comWorld`, engine torque goes through `GetEngineTorqueAboutCom`, angular-rate limits read `p1..p3` (about COM).
  ⇒ Origin≠COM did **not** make collisions/torques wrong, so C is not a "physics correctness" fix, it is a "readout and close-range criterion" fix.
- The invariant to establish is **not** "origin = COM" (COM drifts as propellant burns; chasing it disrupts orbit integration/saves/camera), but rather:
  **"`positionSystem` = COM at the moment of assembly/separation; afterward COM drifts relative to it, and any consumer needing 'ship center' must add `InertiaResult.com`."**

### 8.2 Why C Alone Cannot Cure Overlap (One Line of Algebra)

Part world position = `groupPos + R·(entityPos + partPos)`. Recentering = `partPos' = partPos − c`, `groupPos' = groupPos + R·c`
⇒ world position is **unchanged per part** (up to floating-point rounding). Both groups still coincide, still touch flush, still share velocity ⇒ symptom unchanged.

### 8.3 Real Benefits of C (By Consumer; Current Rocket R·com ≈ 30–60 m)

| Consumer | Currently reads | After C | Impact |
|---|---|---|---|
| Collision impulse / angular velocity | **Already COM** (`CenterOfMassWorld`) | Unchanged | None (C does not fix this) |
| Engine torque / attitude rate limit | **Already COM** (`GetEngineTorqueAboutCom` / `p1..p3`) | Unchanged | None |
| Orbital elements / apoapsis readout | `positionBody` (origin) | COM | 1e-5 relative on a 5,000 km orbit, **only nicer readout** |
| Altitude / aero density | Same | COM | 40 m at 8 km scale height ≈ 0.5% density ⇒ 0.5% drag, negligible |
| **Landing / touchdown criterion** | Same | COM | **Triggers tens of meters early/late** (real impact) |
| **Docking / rendezvous distance gate** | Origin vs origin | COM vs COM | A 10 m-class "arrival gate" gets swallowed by a tens-of-meters offset ⇒ **false pass / false fail** |
| Camera / selection focus | Same | COM | Visually "ship is not centered in selection box" |
| Map anchor (mapped parts) | `ownerPart.positionShip` | **Exception: must not move** | Moving it shifts the map ⇒ C2 must skip mapped entities |

### 8.4 Three Granularities (Increasing Cost / Risk)

- **C1 (recommended, same batch as B)**: recenter only the jettisoned stage inside `TrySeparateStage` — `partPos -= c` (body frame),
  `positionSystem += R·c`, velocity unchanged; world positions unchanged per part. Cost ~15 lines + 2 criteria
  ("world position unchanged" + "new group `com≈0`"). Benefit: the debris group's altitude/landing/readouts are self-consistent.
- **C2 (separate task)**: global recenter at assembly (`LaunchService` after assembly → `RecenterToCom(entity)`), so **every** mapless rocket has origin = COM.
  Cost: 1 site in launch chain + **map-anchor exception** (do not recenter mapped entities) + landing/docking/camera criterion regression.
  Benefit: all mapless ships align on "where is the ship" in one shot.
- **C′ (not recommended)**: change `GetGroupPos` to return COM — double-counts against collision's `Position=origin / COM=Position+R·com`,
  and changes semantics of ~30 call sites across the repo; worst risk/reward.

### 8.5 Suggested Order ("Probe First, Then Change" at Every Step)

1. **A** (design gate "same stage must be contiguous" or split by stack order) — zero physics risk, land first.
2. **B + C1** (separation action + new-group recenter) — same function, done in one pass; add one-shot readout `[抛级] min gap / overlap volume | new group com offset`.
3. **C2 + "where is the ship" consumer inventory** (landing/docking/camera/orbit readout) — separate task, since it changes a global assumption.

### 8.6 User Proposal (2026-10-30 12:4x) and Evaluation: Recenter Both Groups to Their Own COM + Exact Velocity

> User quote: "After this, we should place the origins of both Groups produced by separation at their centers of mass, and strictly compute velocity from the angular velocity and velocity at separation and the COM positions of the original whole and new group."

**Evaluation: right direction, and harder than my previous framing — this is a "model self-consistency" issue, not just readouts.**

**8.6.1 Why "Origin = COM" Is Right (New Evidence Not Written Last Round)**

- The integrator treats `CurrentOrbit.positionSystem/velocitySystem` **as a point-mass state** (gravity/aero/orbit all use it),
  while the collision layer treats `velocitySystem` **as COM velocity** (`CollisionBodyState.Velocity` comment literally says "COM linear velocity,"
  `CenterOfMassWorld = Position + R·com`). ⇒ The stored state **should have been COM state all along**;
  a nose origin means "COM velocity" is missing the `ω×r_com` term (1°/s × 45 m ⇒ **0.8 m/s** systematic error).
- Existing same-convention precedents in the repo: `DzhanibekovDemo` uses `DVector3.Rotate(bodyOmega, rotation)` to rotate ω to world frame
  (⇒ **`angularVelocity` is world frame**); `StructureSpatialService`'s child state is
  `V + Cross(ω, offset)` — exactly the "rigid-body velocity field" the user wants.

**8.6.2 Exact Formulas (Writing the User's Three Points as Equations)**

Body frame (`R` = body→world, `ω` = `group.angularVelocity` world frame):

```
c_A, c_B        = 两半的质量加权质心（体轴；质量口径必须与 InertiaTensor.Compose 一致
                  = part.Mass + 罐内 tank.massKg，否则 c_A/c_B 与 c_whole 不自洽）
r_i             = R·(c_i − c_whole)                  世界系、相对整体质心
V_i             = V_whole + ω × r_i                  ← 刚体速度场（用户要的"严格"）
ω_i             = ω                                  （分裂瞬间两边角速度相同）
partPos_i      -= c_i                                体轴平移
positionSystem_i += R·c_i                            世界几何**逐件不变**（可逐位验收）
```

Conservation holds automatically (two lines):
`Σ m_i V_i = (Σm_i) V + ω×Σ(m_i r_i) = m_whole V` (because `Σ m_i r_i = 0`);
`L = Σ(I_i ω + m_i r_i×V_i) = (I_A+I_B)ω + 平行轴项 = I_whole ω`.

**8.6.3 One Thing Must Be Added: Exact Rigid-Body Split Has Zero Relative Velocity When ω≈0**

Under normal attitude control (ω≈0), `V_A = V_B = V` ⇒ **still rides glued together** (even pushed by the collision solver). So a separation mechanism is still needed:
an **equal-and-opposite impulse pair** `J` along the separation-plane normal (`Δv_i = J/m_i`, momentum conserved) + **0.5 m initial gap** + **1-step collision grace**.
Physics step = 2 s (`UPDATE_INTERVAL_TICKS=2`) ⇒ 1 m/s gives 2 m on the first step, plenty. Real values 0.3–2 m/s.
If the impulse does not pass through each COM (asymmetric stages), add `Δω_i = I_i⁻¹ (r_apply,i × J_i)`; for symmetric tandem stacks that torque ≈ 0.

**8.6.4 Three Implementation Pitfalls (Pin Down Before Coding)**

1. **Mass convention**: `InertiaTensor.Compose` uses `part.Mass + tank massKg` (destroyed tanks don't count fuel);
   separation's `c_A/c_B` must use the exact same function/rule, or `Σ m_i r_i ≠ 0` ⇒ momentum not conserved (visible at tens-of-kg scale).
2. **Inertia cache**: modifying only `partPos` does **not** increment `partSetVersion` ⇒ must call `InvalidateStats()` (also triggers `PartPropulsionBuilder`
   rebuild, right where staging already rebuilds), else `InertiaResult.com` stays stale and `com` doesn't zero out.
3. **Parent jumps too**: `Δpos = R·c_A` (tens of m), `Δv = ω×r_A` (≤ ~1 m/s). That corrects the parameterization, but guidance/landing criteria need one regression check,
   and log a one-shot readout on the staging step: `[抛级·帧] 母舰 Δpos/Δv | 两组 com | 最小间距` ("probe first, change second").

**8.6.5 Scope Recommendation**

- **Do C2 first** (assembly-time COM origin for all mapless ships, including debug spawners / payload deployment): otherwise "recenter only on staging" gives the same ship class two conventions
  (single-stage ships stay nose-origin forever).
- **Separation** uses §8.6.2's formulas + §8.6.3's mechanism impulse/gap/grace (= strict version of B + C1).
- **A remains a prerequisite**: interleaved stage IDs ⇒ the two halves interpenetrate geometrically; the "exact formula" doesn't describe a valid rigid-body split.
- **Map-part exception**: `MapCoordMapper` anchors on `ownerPart.positionShip`; do not recenter mapped entities (or shift anchor in sync, deferred).

**8.6.6 Parameters Pending Decision**

`J` (0.3 / 1 / 2 m/s equivalent), initial gap (0.5 m?), collision grace (1–2 steps?), whether to apply opposite Δv to parent by mass ratio,
whether C2 ships in the same batch as separation (my recommendation: same batch, otherwise conventions fork).

### 8.7 Performance Review (2026-10-30 User Asked "How Expensive Is This and How to Cut It?")

**Conclusion: this design touches zero per-tick paths; all cost is event-driven (1× at assembly / 1–3× per flight at staging), µs-scale;
after staging each group has half the parts, so collision pairing cost actually drops. The real red line is "do not turn it into a per-tick invariant."**

**8.7.1 Cost Breakdown (Release; Debug is 2–6× slower; N = part count, typically 15–30, cap 256)**

| Step | Trigger | Complexity | N=30 | N=256 |
|---|---|---|---|---|
| Assembly recenter (one pass Σm/Σm·p → c; shift `partPos`; `+R·c`) | 1× per launch | O(N) | ~2–5 µs | ~20–40 µs |
| Inertia recompute (`Compose` + 3×3 Jacobi) | 1× per event (staging recomputes anyway) | O(N) | ~2–5 µs | ~20–40 µs |
| Separation frame (c_A/c_B + `V+ω×r` + shift) | 1× per staging | O(N) single pass | ~2–4 µs | ~20 µs |
| Mechanism impulse + 0.5 m gap (folded into same shift pass) | Same | O(N) | ~1 µs | ~8 µs |
| Collision grace (`int graceUntilTick`, one compare in pair loop) | Per step per group pair | O(1) | ns-scale, and **saves** 8 rounds of position projection on overlap | Same |
| **Added per tick** | — | — | **0** | **0** |

**8.7.2 Three Ways It *Would* Get Expensive (Explicitly Forbidden)**

1. **Per-tick COM chasing** ("check com≈0 every step and correct") = O(N)/step; a 256-part ship wastes tens of thousands of floats × group count per step.
   Recentering is allowed only at the two events: **assembly / separation**.
2. Calling `InvalidateStats()` for recentering: it runs `RebuildMapless` + `InvalidateSignal` + `SyncStageFeedValves` + `RefreshWheelCapacity`,
   while the staging path **already** explicitly rebuilds propulsion once ⇒ double run. Use narrow entry `BumpPartGeometryVersion()` (only `statsDirty=true; partSetVersion++`).
3. Implementing grace as "scan group pairs / build HashSet every step" ⇒ turns O(1) into O(G²). Put `graceUntilTick` on the group and compare during pairing.

**8.7.3 Cost-Cutting List (Ordered by Benefit)**

1. **Event-driven**: only at assembly/separation, never in Step.
2. **Single-pass multi-accumulator**: compute `Σm_A, Σm_A·p, Σm_B, Σm_B·p` in one pass; reuse existing `InertiaResult.mass` for `m_whole`.
3. **Mass fast path**: `part.Mass + (tank?.massKg ?? 0)`, cache `PropellantTankComponentData` in the same pass
   (`GetComponent<T>` is a linear scan over the component list; never call it twice in the loop).
4. **Narrow invalidation**: `BumpPartGeometryVersion()` instead of `InvalidateStats()`; let `partSetVersion` trigger one inertia rebuild.
5. **Only recenter mapless groups** (mapped parts anchor on `ownerPart.positionShip`; skipping ⇒ zero cost, zero risk).
6. **Fold gap into shift**: `partPos = partPos − c_i ± gap/2` in one pass, no extra loop, no geometry rebuild.
7. **Probe first**: wrap both events with `PerfProbe.ExtraClockStart/End(slot)` (existing API, no need to touch `ColStage*` enum);
   criterion = event < 0.1 ms and **per-step latency distribution after the staging frame does not regress** (same scene, same part count, before/after).
8. **Do not put it in `SpaceEntityGroup.Inertia`'s cache rebuild path**: that path triggers frequently on `partSetVersion`;
   putting recentering there turns an "event cost" into a "per-invalidation cost."
9. Optional bonus: early-out `if (com.sqrMagnitude > 1e-12)` in `CenterOfMassWorld` — after recentering com≈0,
   saves one quaternion rotation per contact solve (ns-scale, free).

**8.7.4 Net Gains (Free)**

- After staging, each group has half the parts ⇒ intra-group part pairs ~O(n²) drop ~4× (parent side); collision pairing/contact cost drops.
- Skipping contact solve between the two groups on step 1 (grace) ⇒ saves the "up to 8 rounds of position projection × ≤8 contacts" burst on overlap.
- Doing item 2 of §8.7.2 also saves one `RebuildMapless`.

**8.7.5 Conclusion**

This design **needs no new compute budget** (µs-scale events); the only three rules to keep are: event-driven, single-pass, narrow invalidation.
If measurement ever exceeds budget (Debug > 200 µs), the first cut is caching the two half-COMs on the entity at **assembly** (`bodyComOffset`)
and reusing them at staging to save one full scan.

### 8.8 Pre-Implementation Correctness Audit (2026-10-30): Core Is Sound, 5 Holes Must Be Pinned First

**What Holds Up**

1. **Recentering is pure reparameterization**: `partPos -= c`, `groupPos += R·c` ⇒ world coordinates unchanged per part (verifiable within tolerance).
2. **`V_i = V + ω×r_i` is a rigid-body velocity field** (`r_i = R(c_i − c_whole)`) ⇒ both momentum **and** angular momentum are exactly conserved:
   `Σm_i V_i = mV + ω×Σ(m_i r_i) = mV`; `Σ[I_i ω + m_i r_i×V_i] = (I_A+I_B)ω + 平行轴项 = I_whole ω`.
3. `ω_i = ω` (zero-impulse limit has identical instantaneous velocity field on both sides).
4. Mass convention must match `InertiaTensor.Compose`: `part.Mass + tank massKg` (destroyed tanks don't count fuel).

**Five Holes (By Severity)**

1. **Separation direction must come from geometry, not stage ID / −Z**: `ReverseStages` / `+Stage−Stage` allow stage IDs to decouple from geometry;
   the jettisoned stage may geometrically be "on top" ⇒ pushing along −Z pushes the two stages *together*. ⇒ `n_body = normalize(c_B − c_A)`;
   `|c_B − c_A| < eps` (coincident/interpenetrating COMs) ⇒ **refuse separation** and report illegal design (Gate A should catch it at assembly).
2. **Impulse must be applied as a "linear + angular pair," else asymmetric stages lose angular momentum**:
   `ΔL = (r_A−r_B)×J + [I_AΔω_A + I_BΔω_B]`; choosing `Δω_i = I_i⁻¹((x_sep−c_i)×J_i)` makes the two terms **cancel exactly** = 0.
   ⇒ Last round's "add Δω for asymmetric stages" is not optional, it is required for conservation (it just happens to be 0 for symmetric stacks).
3. **Recenter by shifting `partPos`, not `entity.Position`**: `MapCoordMapper.ShipToMapLocal/MapToShip` only uses
   `ownerPart.positionShip` (**does not add** `entity.Position`), while Inertia / Engine / `MapCoordMapper:94` /
   `AutonomousVehicleManager` / `ShipMapBackgroundCamera` / `CombatManager:986` all add it. Today mapless rockets have
   `entity.Position ≡ 0` ⇒ both agree; making it non-zero breaks the former. ⇒ Keep `E=0` on mapless single-entity ships, shift `partPos`.
4. **`InertiaResult` cache does not auto-invalidate when "position changes"**: stamp = `entitySetVersion ^ partSetVersion ^ tankMassVersion`;
   positions are not in it. Staging's `RemovePart`/`SetParts` happened to bump it, but **nothing guarantees** no intermediate read ⇒
   add narrow entry `BumpPartGeometryVersion()` (`statsDirty = true; partSetVersion++`), always called at the end of recentering.
5. **Recentering is a "coordinate-change" event ⇒ every readout storing an absolute position/velocity snapshot sees a one-time jump**:
   `burnDiagR/V/Tick` ("received vs commanded" reconciliation counts the jump as impulse) · `burnPreBurnOrbit` (old-frame absolute orbit) ·
   guidance readouts derived from `positionBody` · close-range gate (`ApproachCompletionDistance = 300 m`).
   ⇒ After recentering, set `burnDiagTick = −1` to re-baseline + re-capture `burnPreBurnOrbit`; on the staging frame log one line
   `[抛级·帧] 母舰 Δpos/Δv | 两组 com | 相对速度`.

**Two Required Premises (Verified)**

- `entity.Rotation` must equal group rotation (Inertia/Engine use group rotation; launch sets both equal) ⇒ assert before recentering.
- `ω` is **world frame** (`DzhanibekovDemo` uses `Rotate(bodyOmega, rotation)`; `SteeringController.GetRotationWorldAngularVelocity`);
  `R` = body→world (`DVector3.Rotate(part.positionShip, rotation)` convention).

**Corrected Algorithm Order (10 Steps)**

```
1 读 V, ω, R（父舰当前状态，先读后改）
2 一遍扫全件：m_A,m_B,c_A,c_B（质量口径 = part.Mass + 罐内燃料；顺带 c_whole 与 InertiaResult.com 对账）
3 n_body = normalize(c_B − c_A)（< eps ⇒ 拒绝分离）
4 新组：P_B = P + R·c_B；V_B = V + ω×R(c_B−c_whole)；ω_B = ω；partPos -= c_B
5 父舰：P_A = P + R·c_A；V_A = V + ω×R(c_A−c_whole)；ω_A = ω；partPos -= c_A
6 冲量：J 沿 n_body（世界 n = R·n_body）；Δv_A = −J/m_A、Δv_B = +J/m_B
7 角量：Δω_i = I_i⁻¹((x_sep − c_i) × J_i)（对称级 ≈ 0，异形级必须算）
8 窄失效（BumpPartGeometryVersion）+ 各一次推进重建（父舰 RebuildMapless / 新组 BuildForMapless）
9 诊断重基线（burnDiagTick = −1；burnPreBurnOrbit 重取）
10 读数：[抛级·帧] 母舰 Δpos/Δv | 两组 com | 相对速度 | 两组件数/质量
```

**Criteria Matrix (Land Pure Core `StageSeparationCore` First, Then Integrate)**

| # | Criterion | Tolerance |
|---|---|---|
| 1 | World positions unchanged per part | 1e-9 relative |
| 2 | COM conservation `m_A c_A + m_B c_B = m c` | 1e-9 |
| 3 | Momentum conservation (with impulse) | 1e-9 relative |
| 4 | Angular momentum conservation (with Δω) | 1e-9 relative |
| 5 | New group `|com| ≈ 0` | < 1e-6 m |
| 6 | Direction independent of label (after `ReverseStages`, `n` still separates) | assert |
| 7 | Symmetric stage `Δω≈0`; asymmetric stage `Δω≠0` | 1e-9 / non-zero |
| 8 | Relative velocity = `J/m_A + J/m_B` ± `ω×r` component | 1e-9 |
| 9 | Integration: part counts / mass / propulsion pool / both COMs | item by item |
| 10 | Readout reconciliation: parent `Δpos = R·c_A`, `Δv = ω×r_A` | 1e-6 |

**Three Observable / Behavioral Changes (Record in Handoff, Do Not Report as Bugs)**

- **Pivot shifts from "nose" to "COM"** (after C2): attitude maneuvers no longer swing the tail around the nose — a fix, but visible.
- On the staging instant, parent position/velocity each jump once (tens of m / ≤ ~1 m/s, magnitude = `ω×c`) ⇒ readouts and "received" reconciliation must re-baseline.
- Ships in old saves keep nose-origin (internally consistent); new ships / new separations use the new convention ⇒ mixed formations have tens of meters of relative-distance bias (300 m gate, tolerable but worth recording).

### 8.9 Second Audit (2026-10-30 12:5x): 4 New Holes + 2 Retractions from Last Round

**New Holes (By Severity)**

- **N1 (real bug, affects more than this design)**: `TrySeparateStage` creates the child entity **without copying parent entity rotation**
  (`SpaceGameComp.cs:1020–1029` only sets GroupId/HasMap/IsMovable/…). Yet
  `CombatManager.CollectPartAabbs` uses **`entity.Rotation`** (`entityRot = EffectiveRotation(entity.Rotation)`),
  while rendering uses **group rotation** ⇒ in flight (R≠identity), debris **collision-box orientation disagrees with visuals**.
  ⇒ Fix: `child.SetRotation(parentEntity.Rotation)` (and assert parent entity rotation == group rotation).
- **N2 (edge case, triggerable live)**: `StagePartition.Split` only cuts `stageId == max`; if the design has **no lower stage**
  (all parts stageId=1, e.g. filled via "Add to Stage"), `kept` is empty ⇒ **parent becomes an empty shell**: `Inertia.HasData=false`,
  mass 0, `SetParts` with 0 parts **does not refresh bounds**. ⇒ Add `kept.Count == 0 ⇒ refuse` at staging entry (reason `would-orphan`).
- **N3 (design-gate gap, pending ruling)**: control core can sit inside the **max stage being jettisoned** ⇒ after staging `SyncControlCorePresence` drops to 0 ⇒
  **permanent loss of control**. Suggested gate: **control core must be in the retained stage (= minimum stageId)**, else reject design.
- **N4 (ordering pitfall)**: shifting `partPos` must happen **before** `SetParts` / `OnPartsChanged` (those refresh bounds/stats/
  control core/map links); else cached bounds go out of sync with geometry. ⇒ Child group: shift jettisoned `partPos` first, then `SetParts`;
  parent group: `RemovePart` loop first, then shift kept `partPos`, finally `OnPartsChanged(true)` (or `SetParts(ownList)`).

**Two Retractions from Last Round**

- **Retraction ① "Δω is required for conservation"**: if the impulse acts along the **line connecting the two half-COMs** `u = (c_B − c_A)/|c_B − c_A|` (central impulse),
  then `ΔL = (c_A − c_B)×J = −|Δc|·u×(j u) = 0` ⇒ **Δω = 0 and angular momentum is exactly conserved**.
  Only if the impulse is along the **structural axis** (not parallel to `u`) do you need `Δω_i = I_i⁻¹((x_sep−c_i)×J_i)` to cancel that term.
  ⇒ Use `u` as direction: simpler, provable, and physically "push apart along the COM line."
- **Retraction ② "add narrow entry `BumpPartGeometryVersion`"**: `OnPartsChanged(true)` is the sole convergence point (bumps `partSetVersion` +
  bounds + control core + map links); **hand-rolling `partSetVersion++` misses the other three**. Cost is comparable to existing `RemovePart`,
  and after batch removal it runs only once per event.

**Confirmed by Audit (Good News)**

- Collision only applies impulse when **approaching** (`vRel > 0`, `CombatManager.cs:1389`); the `vRel <= 0` branch only performs **position projection**
  (`max(penetration, 0.001) m`/contact) ⇒ **separation impulse will not be eaten by the collision solver**; separation speed ~1 m/s is far below CCD/explosion thresholds.
- `IsActive` defaults to **true** (debris integrates normally); `DetachComponents()` only calls `OnDetached()`, and **no `OnDetached` override exists in the repo**
  ⇒ existing "SetParts(jettisoned) then RemovePart" order **does not strip components from the child's parts**.
- `SetParts` runs `SyncNextPartIdFromParts` + `SyncControlCorePresence` + `NotifyMapLinksChanged` + `InvalidateStats`
  ⇒ child group state is self-consistent.

**Two Revisions to Criteria Matrix**

- Criterion #4 (angular momentum) stays; #7 changes to: **central impulse ⇒ `Δω ≡ 0`** (assert) + (optional) structural-axis variant gives `Δω ≠ 0` and L still conserved.
- Criterion #9 adds two checks: **child entity rotation == parent entity rotation**; **parent part count > 0** (else refuse separation).

### 8.10 Third Audit (2026-10-30 13:0x): Only Guardrails and Cosmetics Left, **No New "Computes Wrong" Holes**

**3 New Guardrails ("Prevent Invalid Cases," Do Not Alter Main Algorithm)**

- **N5 Circular-orbit mode**: `EnterCircularOrbit` groups (debug ships/stations) are **analytic mode**; position/velocity are re-derived each step from
  `circularRadius/StartAngle/ω` ⇒ recentering them gets **overwritten next step** (ship appears to teleport by `c`).
  ⇒ `TrySeparateStage` refuses separation when `parent.IsCircularOrbit` (reason `circular-orbit`); to support it, "exit circular mode first" (separate task).
  (The launch chain itself never enters circular mode — only callers in repo are debug spawner and PFView debug button.)
- **N6 Multi-entity groups**: current `TrySeparateStage` dumps jettisoned parts from all entities into **one new entity**, ignoring whether the parent is left with empty entities
  ⇒ multi-entity groups would "merge/leave empty shells." ⇒ Guardrail: `parent entity count > 1 ⇒ refuse` (this phase only covers single-entity mapless rockets;
  future support splits/merges per entity and cleans up empties).
- **N7 Zero-mass guardrail**: impulse divides by `m_A/m_B` ⇒ if either half has mass 0 (catalog parts all have mass, but `cabin` mass 0 is legal),
  you get Inf/NaN. ⇒ Guardrail: `m_A <= 0 || m_B <= 0 ⇒ refuse` (same layer as N2's `kept.Count==0`).

**Two "Behavioral Changes / Cosmetics" to Log (Not Bugs)**

- Jettisoned stages will **genuinely fall back to the ground**: `CheckPlanetCollision` only triggers at `|r| ≤ surfaceRadius` (not "burn up on reentry"),
  so they fall normally and end with "crashed / ThreatBig" or safe landing. ⇒ Every rocket launch adds a
  `Group N crashed on Earth… ThreatBig` message — noise that should be filtered at the **message layer** for "jettisoned stages" (separate batch, logged).
- Child group's **display name** is not copied (`vesselName` etc. default) ⇒ shows default name in lists; `exemptPlanetCollision` is not inherited (**correct**:
  debris should land); `wheelMomentum` all stays on parent (by design: "split-off piece starts from 0");
  child group **builds no propulsion network** (`PropulsionFromParts=false`, current behavior) ⇒ debris is dead weight; add `BuildForMapless` if "recoverable booster" is needed later.

**Confirmed This Round (Checked Implementation, Not Inferred)**

- `RecalculateBoundsFromParts` / `entity.GetAabbSystem` / `CombatManager.GetGroupAabbSystem` **all compute per part**
  (`groupPos + entity.Position + relMin/Max`), **without assuming bounds are centered** ⇒ world AABBs stay exact per part after recenter shift.
- `StepAutoStagePlans` runs on the **main thread**, **after** `ApplyPendingImpulses` and **before** the parallel physics region ⇒
  `pendingImpulse` is 0 at that moment (never double-counted), and the new group enters `movableGroups` for integration on the **same step**.
- Collision narrow/broad phase, `vRel ≤ 0` branch, CCD, explosion threshold: ~1 m/s separation impulse triggers none of them (only 1 mm/contact position projection).
- `SetParts` / `RemovePart` convergence (`SyncNextPartIdFromParts` / `SyncControlCorePresence` / `NotifyMapLinksChanged` /
  `InvalidateStats` / bounds) ⇒ calling `OnPartsChanged(true)` once between/after recentering is enough.
- `IsActive` defaults true; `DetachComponents` has no `OnDetached` overrides ⇒ existing "SetParts then RemovePart" order is safe.

**Convergence Criterion**

As of this round, **holes that "compute wrong / crash / silently misalign" are zero**; what remains: 3 guardrails (N5/N6/N7) + 2 behavioral notes +
1 set of pending parameters (J, gap, grace, parent opposite Δv) + in-game-only observations (pivot shift, debris crash message).
Also, **batch removal** must document in its API: while suppressing `OnPartsChanged`, callers must handle `DestroyRoomMap`/`RecalculatePrimaryMap`
(for jettisoned stages = all mapless ⇒ no-op, but don't lose that constraint).

### 8.11 Closing Notes of Third Audit (2026-10-30 13:1x)

- **N9 (low risk, cheap, do it)**: `CombatManager`'s sweep history `shipPrevPositions` / `shipLastPositions` stores
  "previous-step group position"; jumping parent position by `|c|` (20–60 m) without clearing history ⇒ **next collision/CCD pass sees a fake displacement**
  (could trigger a false TOI if a partner is right next to it; low probability in practice since the separating pair exits early on `vRel<0`).
  ⇒ After recentering, call an internal entry `ResetSweepHistory(groupId)` (remove from both dictionaries) so the next pass re-registers as "first seen."
- **N10 (implementation detail, verified safe)**: `OrbitState` is a **3-field struct** (`positionSystem/velocitySystem/rotation`),
  and `CurrentOrbit` is a **public field** ⇒ mutate the parent's two components **in place**; don't overwrite with `new OrbitState{...}` (avoids dropping future fields).
  Also: `OrbitDirty` is **write-only** (zero readers in repo) ⇒ ignore it during recentering (dead flag, logged for cleanup).
- **Convergence confirmed**: `SystemVec3` has implicit/explicit conversions (existing child-group code already uses `(SystemVec3)pos`);
  mutating `CurrentOrbit` in place touches no caches (position/velocity are authoritative; `positionBody` is computed on demand).

**⇒ Beyond this round, only "guardrails / parameters / cosmetics" remain; holes in "formulas / state machine / coordinate frames" are zero.**
To go further, the next layer requires **in-game measurement** (`[抛级·帧]` readout, debris crash message, pivot shift) —
no longer something paper audits can advance.

### 8.12 Fourth Critical Audit (2026-10-30 13:0x): 3 Counter-Intuitive Corrections + 2 Simplifications (No New Formula Errors)

**R1 (criterion tolerance must change)**: criterion #1 "world positions unchanged per part" **cannot be checked bitwise**. After recentering,
`world_new = P + R·c + Rotate(p − c, R)`, while `world_old = P + Rotate(p, R)`;
floating-point rotation does **not** satisfy `Rotate(p−c)+Rotate(c) = Rotate(p)` (~1e-16 relative) ⇒ must use **1e-9 relative tolerance**.
A "bitwise equal" test would false-red, while massaging numbers to make it bitwise is softening — tolerance is the only honest criterion.

**R2 (unify into one rule, drop one set of formulas)**: recentering = **`P += R·c; V += ω×(R·c); partPos −= c`** (**`c` relative to "current origin"**).
Reason: stored velocity is the velocity of **the origin point**; moving the origin to body-frame `c` ⇒ new origin velocity = `V + ω×(R·c)`.
Thus: **assembly recentering (`c = InertiaResult.com`) and separation half-recentering (`c = c_A / c_B`) are the exact same operation**;
the `c_whole` term from last round only mattered when "not recentering" ⇒ deleted, one fewer derivation.
⚠ At launch assembly `ω = 0` ⇒ velocity unchanged (but the helper must still write `V += ω×R·c` so future mid-spin assembly isn't broken).

**R3 (delete two magic numbers)**: **both the 0.5 m initial gap and collision grace are unnecessary** —
in the separating direction (`vRel<0`), only position projection runs (`max(penetration,0.001)`, zero penetration ⇒ 1 mm/contact); and 1 m/s over a 2 s step
**separates by 2 m on the very first step**. ⇒ Introduce neither a "teleport gap" nor a "grace counter field" (two fewer parameters, one fewer state).

**R4 (replace parameter with physical meaning)**: do not specify impulse `J` directly; specify **relative separation speed** `v_rel` (0.3 / 1 / 2 m/s),
`J = v_rel / (1/m_A + 1/m_B)` ⇒ both halves' Δv = `J/m` auto-distribute by mass, and readouts are intuitive.

**R5 (assembly wiring order)**: C2 must run **after** `LaunchService`'s `SetParts(...)` and **before** `RocketLaunchController` takes over
(else guidance reads the "nose origin" spawn point first); world geometry is unchanged after recentering ⇒ spawn point / safe-radius checks (`R+10km < R+100km`) are unaffected.

**"Tried to Break, Couldn't" Checklist** (all verified from implementation/derivation):
whether `velocitySystem` is truly origin velocity (yes; attitude integration left-multiplies world `ω` ⇒ rigid-body velocity field = `V+ω×(x−O)`);
COM / momentum / angular-momentum conservation (with central impulse ⇒ `ΔL=0`); on-axis COM premise (parallel-ring symmetry + catalog parts `boundsX==boundsZ` keep
each stage's `c` on the body axis ⇒ `u` aligns with structural axis, no Δω needed); collision only applies impulse when approaching; AABB/bounds all per part;
main-thread phase and `pendingImpulse` timing; `OrbitState`/`OrbitDirty`; `IsActive`/`DetachComponents`/`SetParts`/map links.

**Conclusion**: zero new holes in the math layer; this round polished "criterion tolerance, unified rule, magic-number removal, parameter semantics, wiring order."
Paper auditing stops here — only three paths produce new information now: ① write the pure core and run the 10 criteria (numbers prove or refute themselves);
② in-game `[抛级·帧]` measurement; ③ land Gate A / batch removal first (low-risk items independent of rulings).

## 9. Build Batch (2026-10-30 Afternoon): ① Landed — Gate A + Batch Remove + Separation Recenter / Rigid-Body Velocity / Central Impulse + C2

User instruction: "OK, continue." Scope = the 5 of 6 steps from the paper audit that **need no new rulings** (N3 control-core gate still deferred, see §9.5).

### 9.1 What Changed

| File | Change |
|---|---|
| `Base/Core/StageSeparationCore.cs` (new, pure core) | Two-half mass/COM accumulation (`SeparationMass`) + rigid-body split solver + central impulse; convention = origin velocity + world `ω`; conservation equations and "why C2 is just convention unification" documented in class comments |
| `Base/Core/StageSeparation.cs` (new, game side) | `PartMass` (**structure + tank propellant, destroyed tanks don't count fuel**, same source as `InertiaTensor.Compose`) + single-pass split accumulation |
| `Base/Core/SpaceEntity.cs` | `RemoveParts(ids)` batch remove (**single `OnPartsChanged`**) + `RecenterParts(offset)` (shift `partPos` and refresh bounds/stats/version) |
| `Base/Game/SpaceGameComp.cs` | `TrySeparateStage` rewritten: guardrails (circular orbit / multi-entity / empty shell / mass / degenerate geometry) + both-halves recenter + rigid-body velocity + central impulse (`StageSeparationRelativeSpeedMps = 1.0`) + `[抛级·帧]` readout |
| `Combat/CombatManager.cs` | `ResetSweepHistory(group)`: drop sweep history / broad-phase cell after recentering so "artificial displacement" isn't treated as tunneling |
| `Launch/LaunchService.cs` | **C2**: after `SetParts` at assembly, recenter to whole-ship COM (`P += R·c`, `V += ω×R·c`, `partPos −= c`), world geometry unchanged |
| `GroundAssembly/RocketDesignRules.cs` + `CompRocketAssembler` + window | **Gate A**: rows of the same stage must be contiguous (`StageContiguityError`); both `StartBuild`/`BeginLaunch` block; window shows red row / red text / disabled button |
| `PioneerFramework.Pure.Tests` / `Tests` | 10 pure-core criteria + 4 wiring tests + 3 Gate A tests |

### 9.2 Verification (All Passed)

| Metric | Readout |
|---|---|
| Debug build | 0 error / **209 warning** (= baseline) |
| Pure math | **859 / 859** (+10 separation criteria) |
| Full game suite | **977 / 979** (2 pre-existing reds, §6) |
| New game tests | 3 assembler-gate (invalid / reorder-fixed / 2-stage demo valid) + 4 wiring (batch remove / recenter / mass convention / split) |
| Determinism double build | `C0876C13…` (byte-identical) |
| Artifact / deploy | Repo = game directory `C0876C13…` (2,367,488 B) |

10 pure-core criteria cover: world geometry unchanged per part (1 µm tolerance), COM conservation, momentum conservation (with/without impulse), angular-momentum conservation (with/without impulse),
new origins = respective COMs, direction independent of stage-ID labels, central impulse adds no spin, relative velocity = requested value, **no impulse + ω≈0 ⇒ zero relative velocity** ("mechanism impulse is mandatory"),
degenerate input rejection (zero-mass / coincident-centers / non-finite positions).

### 9.3 Two Convention Bugs Caught While Writing Tests (Highest Memory Value)

1. **"Momentum conservation = m·V" holds only when origin == COM**. The core's convention is "`velocitySystem` = velocity of **the origin point**";
   whole-ship momentum = `m·(V + ω×r_com)`. First test draft wrote `m·V` ⇒ red immediately — not an implementation bug, a **vague convention**.
   (⇒ Also explains C2's value: making "stored velocity" = COM velocity aligns readouts with the collision layer's comment.)
2. **"World positions unchanged per part" cannot be bitwise**: `Rotate(p−c)+Rotate(c) ≠ Rotate(p)` (mathematically equal, bitwise different).
   At 1,000,000 m coordinates the difference is ~2e-10 m ⇒ criterion must use 1 µm tolerance ("bitwise" guarantees false red).

### 9.4 Intentionally Kept / Not Done

- **Relative separation speed = 1.0 m/s constant** (`StageSeparationRelativeSpeedMps`): real mechanisms 0.3–2 m/s, mid value chosen; one-line tweak.
- **Collision grace not added**: both derivation and measurement say "unnecessary" (separating direction only runs 1 mm/contact projection; 1 m/s on a 2 s step separates 2 m on step 1).
- **Initial gap not added**: same reason (and would break "origin = COM").
- **C2 only applies to launch chain** (`LaunchService`): legacy station/debug-spawner conventions untouched (mapped-part anchoring is a separate task).
- **Batch remove did not switch to "suppress callbacks"**: added a batch API directly on `SpaceEntity`, preserving per-part semantics (destroy map / detach components / dequeue / `fuelPlanVersion`).

### 9.5 Still Not Done (Awaiting Ruling / Measurement)

- **N3 control core must be in minimum stageId stage** (design gate) — **not implemented**, since it adds a new "reject design" rule requiring user approval.
- **Debris crash message filter**: jettisoned stages landing hit `ThreatBig` "crashed" messages (unchanged).
- **In-game test**: only passed paper + unit tests; first flight/staging in-game not run yet (`[抛级·帧]` readout added, one line per staging in DevMode).

### 9.6 Rollback

- Separation behavior: revert `TrySeparateStage` to "copy parent state" version (one method) + delete `StageSeparationCore/StageSeparation`.
- C2: delete the 8 lines in `LaunchService` (world geometry unchanged; origin reverts to nose).
- Batch remove / recenter: the two new `SpaceEntity` methods can stay (no callers = no behavior) or be deleted together.
- Gate A: `RocketDesignRules.StageContiguityError` + 2 call sites + 3 window sites (independently revertible without affecting other gates).

## 10. In-Game Readouts (2026-10-30 13:16–13:19, Log Inspection Only, No Code Changes)

Log = `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`
(962 KB, ended 13:19:44; player kept paused after staging). **No PFL-related Exception/Error**
(2 ERRORs are duplicate packageId in `cof.moretorture` + 28 Chinese-translation warnings, pre-existing noise).

### 10.1 Launch Overview

`[Launch] body=1 R=5000km → h=500km vC=6030` · `[组装器发射] 网络=1 推力=7200kN 干重=31.80t 工质=400.00t TWR≈2.08`
⇒ demo rocket (12 engines parallel 6×2) launched normally. Whole flight had **only one** successful staging (manual) and one rejected auto-stage.

### 10.2 The Separation Frame (First Live Combat for New Code, Numerically Self-Consistent)

```
[抛级·帧] G1→G2 母舰 Δpos=24.68m Δv=0.207m/s｜两半质量 105800/27035kg
          ｜相对分离速度 1.00m/s（J=21532.8N·s）｜质心 A=(0.0,0.0,24.7) B=(0.0,0.0,-10.9)
[抛级·重建] G1 池 100000.0 → 100000.0 kg｜活动级罐Σ=100000.0 kg｜剩余件=1 实体
```

- `Δpos = 24.68 m = |c_A|` ✓ (reparameterization matches prediction); `Δv = 0.207 m/s = |ω×(R·c_A)|` (ω≈0.48°/s) ✓.
- `J = 21,532.8 N·s` matches `v_rel/(1/m_A+1/m_B) = 1/(1/105800+1/27035) = 21,529 N·s` (0.02% = display rounding).
- Half Δvs: parent −J/m_A = **0.204 m/s** + reparam 0.207; debris +J/m_B = **0.796 m/s**; relative = 1.00 ✓.
- COM A=+24.7 m / B=−10.9 m (body axis) ⇒ 35.6 m apart, purely axial ⇒ **central impulse with zero spin** (matches design).
- Mass convention includes fuel: parent 105.8 t ≈ control 0.1 + engine 0.5 + full tank 100 t + tank dry 5 t;
  debris 27.0 t ≈ 400 t tank dry 20 + 12 engines 6 + residual propellant ~1 t ✓.
- Post-staging propulsion pool `100000 → 100000`, active-stage tank Σ=100000 ⇒ **switched cleanly to upper stage, no "pool fork"** ✓.

### 10.3 One-Frame Collision Spike (Only Cost-Looking Readout)

300-step window containing separation: `[碰撞链成本] 平均=57.9µs 最慢=4376.7µs（第9步/t=15018）｜船对 平均 46.8 / 最慢 4364.3µs`;
next four windows `37.0/79.0`, `38.4/146.2`, `35.3/62.3`, `37.7/68.8`, `43.5/86.7 µs` ⇒
**only the separation frame was expensive (4.36 ms ship-pair), then back to 25–45 µs/step**.
No explosions, no `[ShipCollision]` hit records, no stages kicked apart ⇒ **"no gap / no grace" holds for correctness**;
but 4.4 ms is a **perceptible single-frame hitch** ⇒ note: choose either 1-step collision grace or 0.2–0.5 m initial gap in the next batch.

### 10.4 Two Real Bugs (Neither Introduced by This Batch, Both Hit by It)

1. **Auto-stage threshold mismatches flight profile ⇒ never stages during ascent**:
   · At stage-1 burnout, `pool=12688 kg / 400 t = 3.2% > 2%` ⇒ `ShouldStageByFuel` false; during coast `burning=False` pool stops dropping
     ⇒ **never reaches 2%** (rule is "fuel ratio ≤ 2% **and** (cutoff/empty)," order inverted: should stage **at cutoff**).
   · The final "circularize" still used **stage 1** (active stage = 1), burning another 6,462 kg ⇒ `pool=6,226 (1.56%)` finally met threshold — but by then
     `EnterCircularOrbit` had already run ⇒ rejected by guardrail N5: `[发射] G1 抛级失败：circular-orbit` (1 line, no side effects).
   · ⇒ Suggested fix: add "**stage on cutoff**" (`!burning` and stage no longer firing ⇒ due), or raise threshold to "burnout reserve" (>3.2%);
     also `StagesLeft=99` is a sentinel, and **a single staging failure calls `RemoveAt` to delete the plan** (only the manual button saved this flight).
2. **"Circularize" directly fabricates velocity**: `|v|=5375 m/s` (r=5500 km, vC=6030) → `EnterCircularOrbit` directly sets velocity to vC=6030,
   **zero fuel, zero time** ⇒ stage 1 flew the whole mission dragging 27 t of dead weight, **upper stage never ignited** ⇒ this demo never tested the upper stage.

### 10.5 Probe Usability

`[抛级判据]` probe printed 0 lines: it uses `TickLog()`, which only outputs when `PerfProbe.TickLog` is toggled on (not DevMode).
⇒ Next time you need to inspect pool/capacity/ratio/burning inputs, enable `PerfProbe.TickLog` (or change those 8 lines to `Log.Message`).

### 10.6 Replies to User's Two Questions (2026-10-30, Read-Only Analysis)

**Q1 "At orbital insertion, fuel wasn't empty — isn't not staging right?"**

- **Yes**: you shouldn't throw away a stage that still has useful fuel (wastes Δv; fueled debris is also a hazard). The stage manually jettisoned on this flight
  had only ~1 t / 400 t (≈0.25%) left — *that* is what "should stage" looks like.
- But **this flight's "didn't stage during ascent" still isn't "right"**: that's a rule mismatch — currently "ratio ≤2% **and** (cutoff/empty),"
  and guidance throttled back at r=5500 km with 3.2% left; during coast the pool never drops ⇒ **waits forever**; circularize then burned it down to 1.56%,
  triggering only after insertion (and rejected by N5). ⇒ Proper trigger should be "**this stage's mission ended**" (guidance announces end of burn / switch to circularize),
  not "fuel ratio hits some number." Also **clear auto-stage plans at orbital insertion** (else it only logs `抛级失败：circular-orbit` noise).
- ⚠ Do not turn it into a blanket "stage on any cutoff": mid-ascent guidance throttle-backs (re-ignite after coast) would false-stage. Tie the rule to a "mission ended" event.

**Q2 "After separation I saw my stage 2 spinning — did they bump?"**

- **Separation code applies no torque**: central impulse runs along the line between the two half-COMs ⇒ `Δω ≡ 0` (pure-core criteria #4/#7 prove L conserved and zero spin);
  `recenter/RemoveParts/ResetSweepHistory` never touch `angularVelocity`.
- **Log deduction: the ship was already slowly rolling before separation** — `Δv=0.207 m/s = |ω×(R·c_A)|`, `|c_A|=24.68 m`
  ⇒ `ω = 0.0084 rad/s ≈ 0.48°/s`. So at least 1/3 of the explanation is "already spinning" (14 s ≈ 6.7°, slow roll).
- **"They bumped" is still plausible** (3 candidates, ordered by likelihood):
  1. **Flush contact on the separation frame**: zero gap, parts touch across groups; at 0.48°/s, relative velocity of interface parts has a
     transverse component `≈ ω·|Δc| ≈ 0.3 m/s`; if any contact normal is transverse and positive, the solver applies normal + friction impulse
     ⇒ **transverse kick + slight spin**. That same frame's `船对 4.36 ms` shows a batch of contacts *was* solved.
  2. Attitude controller/guidance kept commanding rotation post-separation (SAS hold / circularize slew).
  3. Slow roll was already there, only noticed after losing 27 t of dead weight changed the visual reference.
- **Discriminator** (add one log line next batch): add `ω_before/ω_after` to `[抛级·帧]`, plus "contact count / sum of normal impulses against partner on this frame."
  If `ω_after` is noticeably larger than `ω_before` ⇒ bump; if equal ⇒ slow roll / controller.
- **Fix**: **1-step collision grace after separation** (skip contacts between the two groups) — eliminates both the `4.36 ms` hitch and any chance of a bump,
  at tiny cost; cleaner than "0.2–0.5 m initial gap" (no teleport, preserves "origin = COM").

## 11. Build Batch 2 (2026-10-30 Evening): **Inter-Stage Gap** (User Proposal) — Deployed `08BC23FF…`

### 11.1 Proposal (User's Idea, Better Than "Collision Grace")

Leave a `StageGapMeters = 0.3 m` gap at **every stage boundary** during assembly ⇒ at staging, the two groups' AABBs do not intersect ⇒
**zero contact pairs are generated**. Basis: narrow phase requires `depth > 0.0` to count a contact (`CombatManager.cs:2732/2938/2965/2984/3003/3022`),
broad phase `AabbOverlap` is **pure overlap, zero margin** ⇒ any gap > 0 suffices; 0.3 is simply a "looks like a seam" compromise.
⇒ Simultaneously kills §10.3's **4.36 ms flush-contact spike** and §10.6's **"bump / stage 2 kicked into a spin"**;
aero unaffected (`GetGroupAeroShape` uses whole-ship bounding box, "gap counts as area" documented in comments).

### 11.2 What Changed (All Opt-In, Default 0 ⇒ Existing Call Sites Bitwise Identical)

| File | Change |
|---|---|
| `GroundAssembly/RocketDesignRules.cs` | New constant `StageGapMeters = 0.3f` (comments explain rationale/range) |
| `GroundAssembly/DesignPartAssembler.cs` | `BuildParts(..., float stageGapMeters = 0f)`; on stage-ID change, `zCursor -= gap`; `useExplicitPose` entries skipped (pose owned by caller) |
| `GroundAssembly/RocketSchematic.cs` | `Build(..., float stageGapMeters = 0f)` + `RocketSchematic.stageGapM`; `totalHeightM` includes gap |
| `GroundAssembly/Window_RocketAssembler.cs` | Preview passes constant; at stage boundaries advance `y += stageGapM*scale` before drawing divider line (seam lands right at divider) |
| `GroundAssembly/CompRocketAssembler.cs` | Inspector "Total Height" uses same constant (readout matches true geometry) |
| `Launch/LaunchService.cs` | Launch assembly passes `RocketDesignRules.StageGapMeters` (**only rocket launch chain enables it**; capsule / map ship / payload paths stay 0) |
| `PioneerFramework.Tests/DesignPartAssemblerTests.cs` | +4: 0.3 offset at boundary, same stage unaffected, explicit pose not shifted, schematic total height +0.3 / single stage unchanged |

### 11.3 Verification

| Metric | Readout |
|---|---|
| Debug build | 0 error / **209 warning** (= baseline) |
| Game suite | **981 / 983** (+4 gap tests; 2 pre-existing reds) |
| Pure math | **859 / 859** |
| Determinism double build | `08BC23FF…` byte-identical |
| Artifact / deploy | Repo = game directory `08BC23FF…` (2,367,488 B) |

### 11.4 Trade-Offs and Remaining

- **Visual**: a 0.3 m seam on a 40 m rocket (0.75%), sitting right on the original stage divider; upper-stage nozzles hang inside the seam (looks like a real interstage).
- Total length +0.3 m per stage boundary (inspector and preview in sync); `[抛级·帧]` `Δpos` grows ~0.15 m (insignificant).
- **Future**: if "structural links / fracture" are added, inter-stage seams must be explicitly exempted (logged).
- **Not done** (separate items, next batch): ① change staging trigger from "ratio ≤2%" to "stage mission ended"; ② clear auto-stage plans at orbital insertion;
  ③ add `ω_before/ω_after` to `[抛级·帧]` (to verify the "bump" is truly gone).
- **Not tested in-game**: only passed build/unit tests/determinism; on next flight expect: **no** 4–5 ms collision window spike,
  stage 2 no longer kicked into a spin after separation, thin seam visible between stages.

## 12. User Ruling (2026-10-30 Evening): **Stage on Empty Fuel (Rule Unchanged) + Materialize Circular Orbit Before Staging** — Deployed `FABCD754…`

### 12.1 Two Rulings

1. **"Staging when fuel runs dry is right"** ⇒ staging rule **stays unchanged**, no "mission ended" event added:
   current `ShouldStageByFuel` already does — pool ≤ capacity×2% **and** cutoff ⇒ stage; **pool ≤ 0 ⇒ stage immediately (even while "burning")**.
   So the 13:18:04 auto-stage was **not a rule bug**: pool had hit 1.56% and was cut off ⇒ condition held, it fired properly.
2. **"If circular orbit staging is a problem, just exit circular orbit before staging"** ⇒ `TrySeparateStage` **no longer rejects circular orbit**; instead
   `if (parent.IsCircularOrbit) parent.ExitCircularOrbit();` and separate normally (DevMode logs
   `[抛级] G… 先退出圆轨解析档（物化位置/速度）再分离`).

⇒ §8.10's **N5 (circular-orbit reject)**, §10.4 ①'s "rejected by guardrail," and §10.6's "should reject" statements are **all superseded by this ruling**.
Now the same timeline (fuel ratio drops below 2% after insertion) **stages successfully**, with no more `抛级失败：circular-orbit`.

### 12.2 Mechanism Basis (`ExitCircularOrbit` Actually Materializes)

`SpaceEntityGroup.ExitCircularOrbit()` (`Base/Core/SpaceEntityGroup.cs:2388`):
computes **current position/tangential velocity** from `circular*` parameters, writes back to `CurrentOrbit.positionSystem/velocitySystem`,
clears `circularCentralBodyId/Radius/AngularVelocity/StartAngle/StartTick/Normal/RadialRef`, calls `InvalidateOrbitCache()` and
`ExitOrbitKeeping()`, finally sets `IsCircularOrbit = false`.
⇒ Subsequent origin/velocity edits **will not be overwritten next step**; recentering and separation conservation laws hold as usual.

### 12.3 Cost (Logged)

- **Staging takes the ship out of analytic circular mode**: afterward it uses numerical integration (Kepler step each tick), so orbit drifts slowly and loses the cheap/exact analytic mode.
  `EnterCircularOrbit` **forces a circular orbit** (`v = √(μ/r)`), so "re-entering" would flatten the orbit ⇒ no automatic re-entry.
- Debris likewise (inherits materialized state).

### 12.4 Verification

| Metric | Readout |
|---|---|
| Debug build | 0 error / **209 warning** (= baseline) |
| Game suite | **981 / 983** (2 pre-existing reds) |
| Pure math | **859 / 859** |
| Determinism double build | `FABCD754…` byte-identical |
| Artifact / deploy | Repo = game directory `FABCD754…` (2,368,000 B) |

### 12.5 Unchanged / Untested / Rollback

- **Unchanged**: `autoStageFuelFraction = 0.02`, `StagesLeft = 99` sentinel, delete plan on failure (all match "stage when fuel runs dry";
  after last stage is dropped, `MaxStage = 0` ⇒ `single-stage` ⇒ deleting plan is terminal and proper).
- **Untested in-game**: only build/unit/determinism; in-game check is "auto-stage succeeds after insertion and never logs `circular-orbit`."
- **Rollback**: change that block back to `if (parent.IsCircularOrbit) { reason = "circular-orbit"; return null; }`.

## 13. User Ruling (2026-10-30 Evening): **Neutralize Angular Velocity at End of Circularize (Despin)** — Deployed `5C3F9129…`

### 13.1 Motivation (From Log Post-Mortem)

Circularize itself **does not write ω/rotation** (checked all four segments `BeginCircularize` / `TryCompleteCircularize` / `EnterCircularOrbit` /
`ExitCircularOrbit`: only position/velocity/orbit params + propellant deduction). But successful circularize = **guidance handoff point**:
`RocketLaunchController` then runs `EndBurn` → `aeroAlignToAirflow=false` → `BeginCircularize` →
`activeLaunches.RemoveAt` ⇒ **nothing ever writes ω again**, and space has no damping ⇒
the residual ω at handoff is **frozen forever**, so the player sees "stage 2 keeps spinning."
Log proof: `[抛级·帧] Δv=0.184 m/s` = `|ω×(R·c_A)|`, `|c_A|=24.92 m` ⇒ transverse ω⊥≈0.42°/s at handoff (already non-zero).
(⚠ That readout only constrains transverse components: **roll** about the long axis is completely invisible to the log and could be larger.)

### 13.2 What Changed

In the success branch of `SpaceGameComp.TryCompleteCircularize`, add despin right after `EnterCircularOrbit`:

```csharp
bool manualRotation = SteeringController.IsOpen && SteeringController.GroupId == group.GroupId
    && (SteeringController.AnyRotation || SteeringController.SasKind != SasTargetKind.None);
double spinBeforeDeg = group.angularVelocity.magnitude * Mathf.Rad2Deg;
if (!manualRotation) group.angularVelocity = DVector3.zero;
```

- **Does not touch `rotation`**: stops spin only, never changes attitude.
- **Does not touch `ω` while manual rotation / SAS is active** (matches the maneuver-queue despin check at `SpaceGameComp.cs:5127`), avoiding fighting player input.
- Covers both entry paths: launch chain `BeginCircularize → TryCompleteCircularize`, maneuver chain `:4957 TryCompleteCircularize`.
- **Bonus readout**: appends `｜已消旋（交接前 |ω|=X.XXX°/s）` to the success log (or "retained" when manual control is active) —
  gives the exact "ω at release" probe requested earlier without adding a separate one.

### 13.3 Verification

| Metric | Readout |
|---|---|
| Debug build | 0 error / **209 warning** (= baseline) |
| Game suite | **981 / 983** (2 pre-existing reds) |
| Pure math | **859 / 859** |
| Determinism double build | `5C3F9129…` byte-identical |
| Artifact / deploy | Repo = game directory `5C3F9129…` (2,368,000 B) |

**No unit test**: this path requires `CelestialBodyManager` (`TryComputeCircularState`), which cannot run headless;
verified solely via the in-game log line (`已消旋（交接前 |ω|=…）`).

### 13.4 Remaining / Not Done

- **Failed circularize handoff** (`BeginCircularize` returns false, `activeLaunches.RemoveAt` still runs after `:466`) **does not despin** —
  there too the ship is "handed to the player with nothing writing ω." Whether to despin there too is pending ruling (one line).
- Contact at the staging instant (if any) can still impart a transverse/roll impulse: despin only eliminates "ω carried in at handoff,"
  not "ω created by a separation bump." **If stage 2 still spins after next flight, it is a separation contact** ⇒ go to "gap 0.3→0.5 / 1-step grace."
- **Not yet tested in-game.**

### 13.5 In-Game Verification

**User confirmed 2026-10-30 22:40: circularize-end despin works properly (stage 2 no longer spins)** ⇒ proves "residual ω at handoff" was indeed a primary cause;
the mechanism "nothing writes ω post-handoff + zero space damping" is confirmed (stable as soon as despun).

## 14. Open-Item Inventory (2026-10-30 22:40; Single Authority for This Line)

### 14.1 ~~Pending Measurement / Decision~~ → **✅ 2026-10-30 22:36 In-Game Closed: Zero Contact on Separation Frame (H1)**

1. **Whether contact still occurs at separation** (did the 0.3 m inter-stage gap truly separate the two groups?): §11's log still showed on the separation frame
   `船对 6.27 ms`, `候选=75`, first timings of `接触收集/解算/位置投影`. Two explanations were undistinguished:
   **H1** world-axis AABBs of a tilted rocket inevitably intersect ⇒ broad phase pairs them, capsule narrow phase finds 0 contacts, 6.27 ms is "first real run (JIT + group cache)";
   **H2** real contact occurred ⇒ still bumps.
   **Discriminator probe** (next batch): on the **next step** after separation, log `G1↔G2: contact count / normal impulse sum / group AABB axial gap / ω_before ω_after`.
   H1 ⇒ close; H2 ⇒ gap 0.3→0.5, or 1-step grace after separation.
   ⚠ Now that "residual ω at handoff" is blocked by despin ⇒ **if stage 2 still visibly spins, it is almost certainly H2**.

**✅ Closing Evidence (22:34:29–22:38:12 Flight Log)**:

- Exact separation timeline: `22:36:15.713 进入圆轨（已消旋，交接前 |ω|=0.436°/s）` → `15.747 先退出圆轨` → `15.749 抛级`
  → `15.777` first collision-chain print for that step. First-time sub-stages were **only** `组缓存=1108.6µs`, `球快筛=107.0µs`, `扫掠盒=0.7µs`;
  **`接触收集` / `最深对` / `解算` / `位置投影` / `CCD` never triggered once the entire flight** ⇒ narrow phase stopped at the **sphere fast-reject** (all candidates rejected).
- 26 cost windows: separation frame `船对 31.5/1887.8 µs` (first cache build + JIT), then steady **60–120 µs**;
  **no** 6.27 ms spike from last round; `[ShipCollision]`=0, explosions=0, crashes=0, Exceptions=0.
- `[抛级·帧] Δv=0.000 m/s` (ω was despun ⇒ reparameterization term zeroed, self-consistent); halves 105800/29058 kg, `J=22796.8`.
- **Criterion**: `碰撞子段·首次` prints once per sub-stage per session ⇒ "`接触收集` never appeared the whole session" = **zero contacts generated the whole session**,
  therefore none on the separation frame either. ⇒ **H2 ruled out**: the 0.3 m inter-stage gap is sufficient; **no need** to raise it to 0.5 or add "1-step grace after separation."

**Bonus Readout (Answers §13's "Where Did Residual ω Come From?")**: the three handoff `|ω|` values were **0.436 / 7.801 / 2.951 °/s**
(the second came from maneuver pre-alignment leaving 7.8°/s — one second rotates 7.8° ⇒ very noticeable). All zeroed after despin.
Also: G2 (debris)'s 2.951°/s did **not come from separation** (parent ω=0 at separation, so 0 was copied), and zero contacts occurred this flight ⇒ must have been given by player/RCS post-separation.

### 14.2 ~~Pending User Ruling~~ → **✅ 2026-10-30 22:42 User Ruling: All Four Group-B Items "Keep As-Is" (No Code Changes)**

| # | Original proposal | Ruling | Meaning / Consequence of Keeping As-Is |
|---|---|---|---|
| 2 | Also despin on **failed** circularize handoff | **Keep as-is (do not despin)** | Failure path (residual > 25 m/s) is rare; player is still flying that ship and can SAS-despin. Would be a 1-line `manualRotation` branch, left for later |
| 3 | N3: control core must be in min stageId (upper stage) | **Keep as-is (no gate)** | Design gates stay at the current two: engines at end of stage, same-stage rows contiguous. **No new** "control core on top" gate |
| 4 | 2% reserve ⇒ jettisoned stage carries away ~3–4.6 t residual | **Keep as-is (`autoStageFuelFraction = 0.02` untouched)** | Residual risk only matters under an "exploding/burning debris" model, which this repo lacks ⇒ harmless; lower to 0.005 only if you want it "drier" |
| 5 | Auto-stage calls `RemoveAt` on first failure | **Keep as-is** | Current reasons (single-stage / empty-stage / would-orphan / multi-entity / degenerate geometry) are all terminal ⇒ deleting is right; don't switch to "delete only on terminal" |

⇒ **§14's "pending ruling" count is zero.** Only the three small items from 14.3 remain (debris crash message, probe toggle, old-save in-flight rockets not retrofitted).

(Below is the original proposal text for traceability; the table above is authoritative.)

## 15. User Ruling (2026-10-30 22:5x): **Projectiles Skip Wrecks** — Deployed `256B81D1…`

### 15.1 Ruling and Change

**Overturns B5 / D-P7's "wrecks block shots."** Added one line in `CombatManager.TryPickHitPart` (`Combat/CombatManager.cs:908`):

```csharp
if (p == null || p.isDestroyed) continue;   // 射弹跳过残骸（2026-10-30 裁定）
```

⇒ Bullets **pass through wrecks** and hit the nearest **living** part behind them; when the **entire ship is wrecked**, this function returns false,
and the hit chain continues (`CheckSegmentGroupHit` falls through to `return false`) ⇒ **projectiles are not absorbed by wrecks**.

### 15.2 Impact Surface (Changed vs Unchanged)

| Path | Status |
|---|---|
| Main projectiles (`CheckSegmentGroupHit`) | ✅ Skips wrecks; all-wreck ship ⇒ miss |
| Beams (`:5491` reuses same picker) | ✅ No longer damages wrecks; ⚠ **all-wreck ship still occludes via closest AABB hit** (beam doesn't pass through), unchanged — logged |
| Ship-ship collision | **Unchanged**: wrecks still participate (`CountUsableParts` only excludes `noCollide`, which has zero writers in repo; bounds also include wrecks) |
| Explosion AoE damage | **Unchanged**: `if (part.isDestroyed) continue;` (doesn't overkill wrecks) |
| Missiles / warheads | **Unchanged**: `MissileSegmentHitsTarget` is **group AABB-level** contact ⇒ warheads still detonate on wrecks (no pass-through) |

### 15.3 Verification

| Metric | Readout |
|---|---|
| Debug build | 0 error / **209 warning** (= baseline) |
| Game suite | **982 / 984** (+1 new test "all-wreck ship doesn't absorb shot"; 2 pre-existing reds) |
| Pure math | **859 / 859** |
| Determinism double build | `256B81D1…` byte-identical |
| Artifact / deploy | Repo = game directory `256B81D1…` (2,368,000 B) |

Test changes (**criteria flipped, not softened**): `PartHitSelectionTests` (`DestroyedPart_IsStillHit` → `DestroyedPart_IsSkipped_AlivePartBehindIsHit`,
added `AllPartsDestroyed_HulkDoesNotAbsorbShot`) · `DamagedPartSemanticsTests` (`DestroyedPart_StillHitByRay` → `DestroyedPart_NotHitByRay`) ·
`MultipartAcceptanceRunner` criterion "wrecks no longer block shots."

### 15.4 Rollback

Restore that picker line to `if (p == null) continue;` and flip the three tests back (single point + three tests).

### 15.5 ~~TODO~~ → **✅ Done: All Three Paths Skip Wrecks**

- **Beams (done)**: candidate loop changed to "**pick part first, then commit hit**" — entities with zero living parts `continue` (beam passes through to ships behind),
  no longer blocked by closest AABB hit. Criterion: original `closestT/hit/hitGroup/hitEntity/hitPartIndex/hitShip/entryShip`
  all moved after part-pick success; entities with no Part data still use AABB fallback.
- **Warheads (done)**: `ResolveEntityContacts` adds `if (!ey.HasAlivePart) continue;` in the target-entity loop
  ⇒ pure-wreck entities generate no contact and warheads pass through. Still AABB-level granularity (partially damaged ships engage normally).
- **New shared predicate** `SpaceEntity.HasAlivePart` (linear scan, sole "pure wreck" check in repo; **do not** cache it by `partSetVersion` —
  `isDestroyed` has direct write paths). Test: `DamagedPartSemanticsTests.HasAlivePart_TracksWreckState`.

### 15.5.1 Performance Note (User Asked "Is HasAlivePart Heavy?", 2026-10-30 23:2x)

- **Only 1 call site** (warhead contact resolution in `ResolveEntityContacts`); beam/projectile paths **never call it** (`TryPickHitPart` skips `isDestroyed` per part directly, zero extra scans).
- **Single-call cost**: O(parts) bool read ≈ **1–2 ns/part** (Release) ⇒ 20 parts ≈ 30 ns, 256 parts ≈ 0.4 µs.
- **Call volume**: originally placed before AABB ⇒ "projectile entities × target entities" per step (8 missiles × 3 targets = 24/step, ≈0.7 µs);
  moved to **after `MissileSegmentHitsTarget` geometric hit** ⇒ once per real contact (a few times per second in combat ⇒ ns-scale).
- Conclusion: **pressure is negligible**; rule documented in `HasAlivePart`'s XML comment ("may only be called after a geometric hit").
- Verification: 0 error / 209 warning, game **983/985**, pure 859/859, determinism `C16C27CD…`, deployed repo = game directory (2,368,000 B).

### 15.6 Verification (Version Where All Three Paths Skip Wrecks)

| Metric | Readout |
|---|---|
| Debug build | 0 error / **209 warning** |
| Game suite | **983 / 985** (+1 `HasAlivePart` test; 2 pre-existing reds) |
| Pure math | **859 / 859** |
| Determinism double build | `ADF7E0D0…` byte-identical |
| Artifact / deploy | Repo = game directory `ADF7E0D0…` (2,368,000 B) |

## 16. Rocket Hull Rendering: Spec Locked + Step 1 (Pure Geometry) Landed (2026-10-30 23:4x)

### 16.1 Specification (Confirmed Item by Item by User on 2026-10-30)

| Item | Locked value |
|---|---|
| Geometry style | **24-sided** (lowpoly) **prism + frustum** combination; **circular cross-section** (radius = `max(x,y)/2`) |
| Per stage | Each stage has its own hull segment; **hull replaces part boxes** in rendering (enclosed parts are not drawn) |
| Inter-stage | Each stage aligns to the size of the stage with the **smaller ID (upper, 0 = top stage)** it mates with ⇒ frustum section at the top |
| 0.3 m gap | **Belongs to the larger-ID side** (falls inside the lower stage's hull ⇒ continuous outer profile, seam at mating plane) — matches where `DesignPartAssembler:105` actually inserts it |
| Engines | **Counted into barrel diameter** (including active stage); **inactive / debris stages** enclose engines inside the hull (bottom capped); **active stage** opens bottom to expose nozzles |
| Fairing | Recognizes only **topmost payload part(s) of stage 0**; fairing = prism (lower 35%) + frustum (upper 65%), **small flat top** (top diameter = 0.15× diameter, avoids sharp cone point); bottom edge = stage-0 hull top |
| Damage | Colored by **station** (if any part at that station is destroyed ⇒ that band uses wreck color) |

### 16.2 Step 1 Landed (Pure Core, Zero Unity Dependency)

`Base/Core/RocketHullCore.cs`: input `Part[]` (stageId/centerZ/lengthZ/halfX/halfY/destroyed/isEngine/isPayload) +
`activeStage` + `jettisoned` ⇒ output `bands` (each band zTop/zBottom/rTop/rBottom/destroyed/isFairing) + `caps` (bottom caps) + fairing parameters.
Criteria (`PioneerFramework.Pure.Tests/RocketHullCoreTests.cs`, **7/7 green**):
24-side constant · engine counts into barrel diameter and active-stage bottom opens at engine top face · on 2-stage rocket, lower hull top = upper hull bottom and 0.3 m gap sits inside lower hull ·
debris encloses engine and caps bottom · fairing appears only for "topmost payload of stage 0" and = prism+frustum with top < 0.5× base radius · damage colored by station · empty input.

**Verification**: Debug build 0 error / 209 warning; pure math **866/866**.

### 16.3 Step 2 Completed (2026-10-30 23:5x, `AC383055…` Deployed)

Files landed (**all in rendering layer**): `PFView/RocketHullCore.cs` (pure geometry, 7 tests) ·
`PFView/RocketHullMesh.cs` (bands → 3 meshes + "enclosed" partId set + `partSetVersion` cache) ·
`ShipModelRenderer.DrawHull` (3 color batches, reuses `WorldQuadBatch`) ·
`MainTabWindow_PFView.Scene.cs` (if hull exists ⇒ draw hull + only draw "exposed active-stage nozzles").
Debris detection is a **render-side inference** (entity has no control core ⇒ jettisoned stage ⇒ enclose engine / cap bottom); modifies zero game state.
Verification: 0 error / 209 warning · pure **866/866** · game **983/985** · determinism `AC383055…` · repo = game directory.

Original design draft (for traceability):

1. `PFView/RocketHullMesh.cs`: convert `bands` into 24-sided ring meshes (24 vertices per ring, prism/frustum isomorphic), submit in 3 batches ("healthy/wreck/fairing") to
   `WorldQuadBatch.Flush` (reuses existing Toon outline); bottom caps use triangle fans.
2. Add branch before `DrawRuntimeParts` in `Scene.cs`: **if hull ⇒ draw hull + only draw "unenclosed" parts (active-stage engines)**; if no hull (no map / no parts) ⇒ legacy path.
3. Cache: key = `entity.partSetVersion` (bumped on damage/recenter/separation) ⇒ no mesh rebuild while part set is unchanged.
4. DevMode toggle (one-click switch back to part boxes) for comparison.

### 16.4 Two Pending Confirmations

- **Visual consequence** (✅ confirmed by user "consider engines"): engines count into barrel diameter ⇒ active-stage barrel is as wide as the nozzle ring, nozzles poke out the bottom.
- **Design gate**: currently only a rendering rule (payload elsewhere simply gets no fairing); should we add a new "**payload must be at the top of stage 0**" gate that rejects designs? — New gate requires your approval.
