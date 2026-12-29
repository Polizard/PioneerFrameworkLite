> [English Translation](#english-translation)

# 【RUSH】后端补完计划（2026-11-02 19:03）

> 状态：**用户已口述计划；代码修改权限已收回**。本文件只做记录/设计，不落代码。
> 后续开工必须重新授权，并按后端锁带「证据 + 判据 + 回退」。
> 关联：性能计划 `RUSH-Performance-Optimization-Plan-202611021857.md`；B 解耦 = 交接 §14。
> 当前交付件：**`5AB14E34DE73C87A…`（3,223,040 B）**，仓库 = 游戏目录，已部署。

---

## 0. 任务总览

| # | 任务 | 类型 | 优先级 | 状态 |
|---|---|---|---|---|
| 1 | **多组抛级 + 设计器径向安装**（科罗廖夫十字） | 后端 + 设计器 | P0 | **施工中：Step 1 ✅（数据 + 纯核）**；Step 2–5 待做 |
| 2 | **行星系进出 + 行星际导航**（星际暂缓） | 后端 + 天体 | P0 | planned |
| 3 | **出生协议 B/C**（Emitted 对账：优化 + 准确性） | 后端 | P1 | 设计评估 |

两项都是后端大改；在重新授权前只做只读勘察、方案和台架设计。

---

## 1. 任务 1：一次抛多个 Group + 径向安装

### 1.1 现状（证据）

- `TrySeparateStage` 只支持**单实体组**：`entityCount > 1` 直接 `multi-entity` 拒绝
  （`SpaceGameComp.Staging.cs:157-158`）。
- 即使单实体，也只按 `stageId == max` 把所有被抛件收成**一个**新组
  （`SpaceGameComp.Staging.cs:179-223`）⇒ 四台助推器会粘成一个 Group，做不了科罗廖夫十字。
- 没有“分离簇 / booster root”概念；`SpacePart.parentId` 存在，但 `TrySeparateStage` 不用它做分组。
- 设计器：`DesignPartSpec` 已有 `parallelCount`（绕主推轴成环）、`useExplicitPose` /
  `localPosition` / `localRotation` / `parentIndex`，但 `DesignPartAssembler` 明写
  **“v1 无 3D 自由布局”**（`DesignPartAssembler.cs:23`）；`Window_RocketAssembler` 只编辑
  `stageId`/堆叠，没有径向/并联控件；`installPosition` 只保存、不消费。
- 分离核 `StageSeparationCore.Solve` 是**两半**解算（A/B），不是 N 子体
  （`StageSeparationCore.cs:105-166`）。

### 1.2 目标

- **一次 staging event 同时抛出 N 个 Group**（N ≥ 2；科罗廖夫十字 = 芯级 + 4 助推器）。
- 设计器支持**径向安装**：围绕芯级/主推轴，按角度、半径、数量、父件安装；
  可预览质量/质心/包围盒；旧设计默认零变化。
- 分离保持动量/角动量守恒、无互相穿插、确定性、可存档/读档。

### 1.3 设计要点（原始方案，2026-11-02）

- **数据模型（2026-11-02 用户方案）**
  - 在级序号后面加**块号**：`(stageId, blockId)`。`stageId` = 抛级批次；`blockId` = 同一级里的第几个刚体块。
  - 科罗廖夫十字 = **级 1 有 4 个块**（4 台助推器），芯级是级 0/块 0；一次级 1 抛级 → 4 个 Group。
  - `blockId` 默认 0；旧设计一 stage 一块，逐位不变。
  - 径向安装优先用结构化字段（`parentIndex` + 角度/半径/数量），
    `localPosition`/`localRotation` 保留为显式覆盖；`parallelCount` 只负责“同一站的环”。
- **设计器**
  - 径向安装控件：父件、角度（0–360°）、径向半径、件数、镜像/环；
  - cluster 分组：把若干径向 booster 标成同一分离簇；
  - 预览：质量/COM/AABB/是否穿插；至少一个芯级、每簇质量 > 0、总件数 ≤ 256；
  - 保存/读档：旧设计（无 cluster/无显式 pose）逐位不变。
- **组装器**
  - `DesignPartAssembler` 支持“父件 + 径向位姿”的部件；不要简单的“沿 −Z 堆叠”。
  - 级间空隙保留（2026-10-30 的 `stageGapMeters`），径向 booster 与芯级之间也要留缝隙。
- **分离核（N 子体）**
  - 对每个 cluster 求 `(mass, COM)`；父组刚体状态 `P, V, ω, R`：
    `P_i = P + R·c_i`、`V_i = V + ω×(R·c_i)`（与现有两半核同口径）。
  - 分离冲量：沿“簇质心相对芯级质心”的径向方向施加；对称 4 助推器时芯级反冲相消，
    非对称按动量守恒分配到芯级/其余簇。
  - 每簇原点 = 自身质心；母舰/其余簇做反向修正；角速度保持（中心冲量无力矩）。
  - `TrySeparateStage` 返回 `IReadOnlyList<SpaceEntityGroup>`（保留单组兼容包装）。
- **事务/出生**
  - 一次事件注册 N 个组，确定顺序；与 `GroupBirthKind` / `pendingBirths` 对齐；
    要么全抛、要么不抛（失败不留半组）。
  - 存档/读档：多组出生后重新加载，位置/速度/质量/簇关系一致。
- **碰撞/表现**
  - 径向/轴向 gap；分离瞬间宽相不接触；多组 AABB/SAP 正常；
  - 选中/通知/自动抛级 UI 支持多组；相机/轨道线不跳。

### 1.3a 定稿（2026-11-03 00:21）

> 用户 2026-11-03 确认：C-full、块池、整级事件、父级规则；§1.3 未写死的以下面为准。

**数据（全部 Scribe；默认值 = 旧行为）**

- `RocketDesignSpec`：`keepStageIds` / `recoverableStageIds` / `parallelIgnitionStageIds`
  （空 = 全 `Jettison`、不并联）。
- `DesignPartSpec`：加 `blockId`（默认 0）；`parentIndex` 已有。径向安装**不新增字段**：
  UI 用“径向复制”把选中行展开 N 份，写 `useExplicitPose=true` + `localPosition/localRotation`
  + `blockId=0..N−1` + `parentIndex=芯级行`。
- `SpacePart`：`blockId`、`stageDisposition`、`parentStageId`（默认 -1；装配时按 `parentId`
  的父件 stage 烘焙，供父/子规则用）。
- `SpaceEntityGroup`：§1.6 的两个碎片字段（`debrisExpireTick` + `debrisPolicy`）。

**几何**

- 半径 = `max(环相切 R = w/(2·sin(π/k)), 芯级半宽 + 本体半宽 + 0.3 m)`；UI 算，写显式位姿。
- 助推器与芯级**并排**（显式 z），不按堆叠顺序；`stageGapMeters` 只作用于堆叠行，
  显式行不受影响（现有行为）。
- 碎片 `IsCollidable=false`，径向缝只服务外观；仍按 0.3 m 留。

**组装 / 设计门**

- `DesignPartAssembler`：显式位姿行走 `localPosition/localRotation`；`blockId` 抄到 part；其余不变。
- 两道设计门（引擎在级末、同级行连成段）**对 `useExplicitPose` 行豁免**；
  **不新增第三道门**（裁定 `L36ujjwrf`）。
- 几何校验移到预览：穿插 / COM / 包围盒 / 每块质量 > 0 / 总件 ≤ 256；
  旧设计（无 blockId、无显式 pose）逐位不变。
- 预览 `RocketSchematic.Build` **必须认 `useExplicitPose`**（现在完全忽略，`RocketSchematic.cs:114-174`），
  并加俯视图。

**分离核（N 块）**

- 新增 `StageSeparationCore.SolveMany(core, blocks[], P, V, ω, R, relSpeed)`：
  每块 `c_i`（体轴），`P_i = P + R·c_i`、`V_i = V + ω×(R·c_i)`；
  冲量沿 `normalize(c_i − c_core)`，`J_i = relSpeed/(1/m_i + 1/m_core)`，
  芯级吸收 `−ΣJ_i`（对称 4 块时相消）。
- 单块仍走现有 `Solve`（**逐位不变**）；`SolveMany` 只在 ≥2 块时用。
- 失败：任一块质量 ≤0 / 质心重合 / 非有限 ⇒ 整次拒绝（先校验后提交）。

**宿主**

- `TrySeparateStage` → `TrySeparateStageMulti` 返回 `IReadOnlyList<SpaceEntityGroup>`；
  单块包装保持旧签名/旧行为。
- 拒绝原因新增：`stage-kept`（§1.6）、`child-stage-attached`（父/子规则）、`invalid-block`。
- 提交：校验全部块 → `RemoveParts` 一次 → 父组 `RecenterParts(c_core)` →
  每块建 entity + group（`Continuation`）→ 各自 `BuildForMapless` → 父组 `RebuildMapless`
  → 设碎片字段。
- 顺序 = `blockId` 升序；part 顺序保持；ID 分配确定。

**API / UI**

- `PhysicsCommands.SeparateStage` 保留单组签名；新增 `SeparateStageMulti(out int[] newGroupIds)`；
  PFView 按钮/通知、自动抛级日志都按多组显示。
- 分离后默认选中/跟随母组（芯级）。
- 设计器：每行显示块号（按簇着色）；级控件三态标签 + 并联点火开关 + “Keep 锁上级”提示。

### 1.4 判据（定稿 2026-11-03）

- 纯核：N=2/4/6，对称/非对称，质量/动量/角动量守恒到容差，COM/方向正确；
  单块输出与旧 `Solve` **逐位相同**。
- 接线：4 块抛级 = 4 个新组 + 母组；part 归属/ID/推进重建正确；`multi-entity` 仍拒绝。
- 规则：`Keep` 级拒绝（手动 + 自动）；子级在场时父级拒绝；`blockId` 升序、确定性。
- 碎片（§1.6）：`IsCollidable=false`、`debrisExpireTick = birth + 5400`、90 s 后退役、
  垃圾按天体 kg 加一次、可回收不记垃圾。
- C-full（§1.7）：R-7 发射时级 {1,0} 同时点火（TWR 按两池合计）；块池独立；
  抛助推器后芯级继续；每步 0 新分配。
- 设计器：径向 4 助推器位置/质量/COM 与预览一致；显式行不受两道门拦截；存读档；旧设计逐位不变。
- 场景：R-7 一次命令 → 母组 + 4 碎片组；分离瞬间不穿插 / 宽相 0 接触；30 步母组状态连续。
- 闸门：`test-all` 12/12、变异、确定性双构建、部署；R-7 在场同轮 A/B（Δstep ≤2% 或 ≤10 µs）。

### 1.5 风险 / 待定（定稿后）

- 已定：单实体多块（不扩 Group 跨实体）；冲量口径；多组出生 = `Continuation`（不走 pending）；
  预览/径向校验放设计器。
- 待定：C-full 的实测量级（先按 §1.7 的 A/B 判据跑）；DMS:NF 回收对接（§1.6 占位）；
  垃圾量的 UI 读数；设计器 3D 预览工作量。
- 风险：显式位姿行绕过两道门后，几何坏设计只能靠预览拦——预览必须与组装器同源（否则假绿灯）。

### 1.6 级标签 + 碎片退役（**定稿 2026-11-02 23:42**，未落码）

> 状态：用户已拍板设计；**代码一行未动**，开工需 `DesignNotes/后端变更授权-*.md`。
> 范围：只解决“抛出去的级怎么退场”，**不解决并联点火**（芯级在助推段是否同时点火，见 §1.3 待裁）。

**用户裁定（2026-11-02）**

| # | 裁定 |
|---|---|
| 1 | “不抛弃”是**设计期按级打的标签**，不是事件作用域 |
| 2 | 碎片继续算物理（`IsMovable=true`），`IsCollidable=false`（不互撞、不被射弹/光束命中） |
| 3 | 碎片撞天体：一行早退，走同一条退役路径，不产生 landed 僵尸（“不用管”= 不另做机制） |
| 4 | 不做乘员/地图门——玩家自由（含人会死，玩家自己的事） |
| 5 | 可回收只留标签 + 退役分支，**DMS:NF 未接，占位** |
| 6 | 碎片寿命 = **90 游戏秒 = 5,400 物理 tick**（单位链见下） |
| 7 | 轨道垃圾按**天体 → 质量 kg** 记账 |

**数据（全部 Scribe；旧档/旧设计默认 = 现行为）**

- `RocketDesignSpec`：`List<int> keepStageIds`、`List<int> recoverableStageIds`（空 = 全 `Jettison`）。
  ⇒ **不新增设计门**（设计门维持两道，见教训 `L36ujjwrf`）。
- `SpacePart`：`stageDisposition`（`Jettison` / `JettisonRecoverable` / `Keep`，默认 `Jettison`）——
  装配时从 design 的集合烘焙；运行时只看 part，发射后不再读 design。
- `SpaceEntityGroup`：`debrisExpireTick`（double，-1 = 非碎片）+ `debrisPolicy`
  （`None` / `Scrap` / `Recoverable`）。**两个字段**，不再单加 `isDebris`/`recoverable` 布尔。
- 新 `SpaceDebrisTracker : GameComponent`：`天体Id → 质量(kg)`，Scribe；同 tick 多笔按 groupId 升序加。

**运行时**

1. 抛级：max 级是 `Keep` ⇒ 拒绝（`stage-kept`），父组一个字节不变；否则新组置
   `debrisExpireTick = now + 5400`、`debrisPolicy = Scrap|Recoverable`、`IsCollidable = false`。
2. 到期：**不建持久列表**——`UpdateAllMovements` 已有的 `foreach (var group in groups.Values)`
   （`SpaceGameComp.cs:3439`）顺手把到期 id 收进 scratch，`CompleteMovementStep` 之后统一处理。
3. **唯一出口** `RetireDebris(groupId, reason)`：`Scrap` ⇒ `DebrisTracker[天体] += GetGroupMass(...)`；
   `Recoverable` ⇒ **不记垃圾**（占位期），只退役；最后 `DestroyGroup(groupId, reason)`。
   到期与撞天体都走它。
4. 撞天体：`CheckPlanetCollision` 顶部 `if (group.IsDebris) { RetireDebris(group, Impact); return; }`。

**单位链（教训 `L6ysoa4vi`；实现与测试必须按这条）**

```
PhysicsStep 的单位 = 物理秒（PhysicsTimeLine.cs:22 注释）
1 物理 tick = 1 秒
Normal 档：1 游戏 tick → 1 物理秒（Scale = 1.0）
1x：60 游戏 tick = 1 真实秒 ⇒ 90 游戏秒 = 5,400 物理 tick（8x 下约 11 真实秒）
```

常量名带头写 `DebrisLifetimeGameSeconds = 90`；测试断言 `expire - birth == 5400`。
**禁止**把 90 当物理 tick 存（那只有 1.5 真实秒@1x）。

**防堆屎规矩（2026-11-02 自审结论）**

- 新代码只准用 `group.IsDebris` 谓词，不准散读 `debrisExpireTick`。
- 只有 `RetireDebris` 一个退役出口；到期 / 撞天体 / 将来回收都走它。
- 不新增持久列表或计数器旁路；到期收集用每步既有遍历的 scratch。
- 占位字段先不加：`sourceRocketDefName`、`GroupRetired` 事件等 DMS:NF 对接时一起加。
- 补一张“组模式 × 消费者”表（`IsActive` / `IsMovable` / `IsCollidable` / `landed` / anchor / debris ×
  物理 / 碰撞 / 雷达 / PFView / 存档 / 收尸）；新增模式必须加行 + 一条测试。
- `Keep` 级会把上方级锁死（级只能从下往上抛）——不加设计门，UI 提示一句。

**判据**

- 旧设计/旧档逐位不变；`Keep` 级拒绝抛且父组无变化（手动 + 自动抛级两条入口）。
- 4 块抛级 = 4 个碎片组，全部 `IsCollidable=false`、`debrisExpireTick` 正确。
- 到期：记账/事件先于销毁，垃圾恰好加一次；`Recoverable` 不记垃圾。
- 撞天体：不留 `landed` 组；垃圾按该天体记。
- 存读档往返；同轮交错 A/B 无回归；`test-all` 12/12 + 确定性双构建。

**回退**：全部是加字段/加分支，旧路径不碰；回退 = 还原 DLL（字段默认值保证降级可读）。

**未决**：`sourceRocketDefName`（等 DMS:NF）；可回收的落地时长/回收场（DMS:NF）；
垃圾量的 UI 读数（可后置）；后端授权。

### 1.7 并行级（C-full）与自动抛级（**定稿 2026-11-03 00:21**，未落码）

> 用户 2026-11-02 裁定：**C-full**（每块独立油池，不是共享池）；自动抛级用**块罐占比**；
> 特殊规则：**子级不抛时父级也不抛**（只能从叶子往根抛）。

**激活口径（不是“挂着的级全开”）**

- 设计期仍有“并联点火”标签：`RocketDesignSpec.parallelIgnitionStageIds` → 装配时烘到 `SpacePart`。
- 活动集 = 最大级 + 标了并联的下级（可传递）。R-7：级 0 标并联 ⇒ 发射时 {1,0} 同时烧；
  抛掉助推器后 {0}。
- 否则三级串联火箭一发射就三级全开——C-full 不等于“所有附着级默认点火”。

**分池（C-full）**

- 池 = 最小可抛单元（**块**）：`PropulsionData` 加 `(stageId, blockId)` 键；
  `PartPropulsionBuilder` 按 (工质, 块) 建网；`FuelPlan` 键加块；
  `GroupPropulsionAggregator` 合并键加块；`SyncStageFeedValves` 按活动集开阀。
- 每步仍 O(引擎+罐)，网络数 1→N（典型 2–3）；判据用 R-7 在场同轮 A/B：Δstep ≤2% 或 ≤10 µs。

**自动抛级算法（块罐占比 + 叶子优先）**

1. 每块 `fraction = 块罐质量 / 块容量`；阈值沿用 `autoStageFuelFraction`（默认 2%），
   `minSeconds`（默认 20 s）、燃烧中不切（现有 `AutoStageCore.ShouldStageByFuel` 口径）。
2. 候选 = **叶子级**（没有任何在场子级的级）；父级被在场子级挡住。
3. 候选级**所有块** fraction ≤ 阈值 ⇒ 抛整级（一次事件，N 个碎片组，走 §1.6）。
4. 候选级是 `Keep` ⇒ 它与其祖先都不抛，计划停在它前面。
5. 现有 `StepAutoStagePlans` 的 `FirstEntityOf + propulsion[0]` 假设要拆
   （单实体/单网络 → 多块多网络）。
6. R-7 行为：助推器（级 1，芯级的子级）罐见底 ⇒ 抛级 1（4 块 → 4 个碎片组）；
   芯级（级 0）在助推器还在时**不能抛**；助推器若标 `Keep`，芯级永远不能抛。

**已确认（2026-11-03）**

- 池粒度 = **块**（每个可抛块自己的罐 + 引擎一张网；`PropulsionData` 键 = 工质 + 块）。
- 事件粒度 = **整级所有块一起抛**（候选级所有块低于阈值 ⇒ 一次事件 N 个碎片组）。
- 父/子 = 按 `parentIndex`（靠机头 = 父）；R-7 助推器 = 芯级的子级；**手动抛级也套**。
- 并联点火 = 最大级 + 标了并联的下级（可传递），见上“激活口径”。

### 1.8 施工顺序与授权（2026-11-03）

1. **数据 + 纯核**：`blockId` / `parentStageId` / `stageDisposition`、`SolveMany`、
   `BlocksOf` / `SplitBlock`；单块路径逐位不变。
2. **宿主多块 + 碎片生命周期（§1.6）**：`TrySeparateStageMulti`、`RetireDebris`、
   `SpaceDebrisTracker`、父/子规则。
3. **C-full（§1.7）**：块池网络、`FuelPlan` / 聚合器 / 阀、活动集、
   自动抛级（块罐占比 + 叶子优先）。
4. **设计器**：`blockId` 行、径向复制、级三态/并联开关、预览认显式位姿、两道门豁免。
5. **API/UI + 验收**：多组返回、按钮/通知、R-7 场景、全闸门。

每步独立回退（加字段/加分支，旧路径不碰）。**全部文件在后端锁内**：
`PhysicsEngine/Step`、`PhysicsEngine/Propulsion`、`PhysicsEngine/Model`、
`Gameplay/GroundAssembly`、`Gameplay/Launch`；
开工前需 `Source/PioneerFramework/DesignNotes/后端变更授权-*.md`
（现有授权只覆盖 2026-10-31 类重组，不覆盖本批）。

**进度（2026-11-03 01:0x）**：
- Step 1 ✅ 数据 + 纯核（`StageTypes` 枚举、`blockId`/`stageDisposition`/`parentStageId`、
  `RocketDesignSpec` 三个级号列表、`BlocksOf`/`SplitBlock`、`SolveMany`、装配烘焙）。
- Step 2 ✅ 宿主多块 + 碎片退役（`TrySeparateStageMulti`、`Keep`/父级规则、`RetireDebris`、
  `SpaceDebrisTracker`、撞天体早退、5,400 物理 tick 寿命）。
- Step 3 ✅ C-full 块池（活动集 + 并联点火、`PropulsionData`/`PropellantNetwork` 带 stage/block、
  `FuelPlan` 分块、按网络扣料、自动抛级 = 块罐占比 + 整级事件）。
- Step 4 ✅ 设计器：两道门对显式位姿行豁免、级三态/并联开关、块号显示 + `SetPartBlock`、
  径向复制（4 份/独立 blockId）、侧视图按绝对 z + 横向偏移、活动集 TWR/发射门。
- Step 5 ✅ API/UI + 验收：`SeparateStageMulti` + PFView 多组提示、R-7 验收测试、
  `test-all` 12/12、变异 34/34、确定性双构建同字节、已部署。
- 收口证据：确定性 `1ADD8E8CC228B405…`；仓库 = 游戏目录 **已部署**（3,244,032 B）。
- 2026-11-03 补充：**装配改为侧视图直接放置**（KSP 式）：
  点目录行选中件 → 点左侧火箭：空白=轴向追加、件侧面=径向×N（`blockId 0..N−1`）、
  件底/顶=**轴向挂接到该件**（同 x/y、同 block/stage ⇒ 径向罐下面直接挂引擎）；右键取消。
  放置模式 自动/轴向/径向 + 对称数 2–6；`AddPartRadial` / `AddPartAxialTo` + 测试（设计器 8/8）。
- 另：示范火箭是 R-7 测试火箭（`BuildR7TestDesign`）；`test-all` 12/12（游戏 1558，确定性 `1ADD8E8C…`，已部署）。
- 未做（cosmetic，另立）：俯视图、外壳引擎按活动集露出、进游戏冒烟（需用户跑）。

### 挂起：装配器 UX / 径向块缺引擎门（2026-11-03 12:26 用户裁定）

**状态：挂起，等后续前端。** 本轮不再改 `Window_RocketAssembler` / `CompRocketAssembler` 的装配交互，
也不再加“块有罐无引擎”的设计门/警告；等前端阶段一起做。

**已落地（保持现状，不撤）**：
- 侧视图直接放置：目录行选中 → 空白=轴向追加、侧面=径向×N、底/顶=轴向挂接
  （`AddPartAxialTo`：同 x/y、同 block/stage ⇒ 径向罐下面可直接挂引擎）。
- `AddPartRadial` / `AddPartAxialTo` + `StageLabelDesignerTests` 8/8。

**挂起的事（前端阶段再做）**：
1. “块内有罐无引擎”的红字警告 + 发射门（本次实机 4 块 / 3 网络 / 300 t / 400 t、圆轨化失败的直接原因）。
2. 每块“罐/引擎/燃料”清单与加注口径（为什么只装 300 t）。
3. 拖拽已有件、撤销/重做、精确吸附预览、俯视图、外壳引擎按活动集露出。
4. 装配器的整体 KSP 化重排（级列表/子装配/对称镜像）。

**证据**：`Player.log` 2026-11-03 01:42–01:45（构建 01:39:02）：`块=4`、`网络=3`、
`工质=300.00t`、罐容 400,000 kg；01:45:40 远地点 r=5,499.9 km / v=3,565 m/s，`圆轨化失败`；无异常。

**恢复条件**：前端阶段开工，或用户明确要求先做第 1 项。

---

## 2. 任务 2：行星系进出 + 行星际/星际导航

### 2.1 现状（证据）

- 一个世界只加载**一个** `CelestialSystemDef`：`CelestialWorldBootstrap.DefaultSystem` =
  `PF_DefaultCelestialSystem`；`1.7/Defs/CelestialFramework/CelestialSystems.xml` 里只有
  **Sun / Earth / Moon**，没有第二行星系，也没有多恒星系统。
- `ExistingCelestialEphemerisBridge.ReferenceFrame` 是**单一绝对惯性系**
  （`PFL.ExistingEphemeris.inertial.v1`）；`CelestialBodyManager.GetReferenceFrameId` 按父链
  静态选“行星/恒星根”（`:523-540`）——这是分区键，**不是 SOI 边界切换**。
- SOI 目前只是 Hill 近似，供发射夹取/UI 提示；`OrbitAdapter` 明写
  “我们从不拿 SOI 判定参考系”（`OrbitAdapter.cs:78-80`）；`ViewFrame` 也按单行星系锚点。
- 没有“离开行星 SOI → 绕恒星”“进入另一行星 SOI”的入口/验收；
  没有行星际转移规划（当前 `ManeuverPlanner` 是当前中心天体的 RTN）；
  没有多行星系/星际导航。

### 2.2 目标

- **行星际空间**：从行星 SOI 逃逸后绕恒星（helio），可从恒星空间进入另一行星 SOI。
- **行星际导航**：先做 **Earth→Venus**（金星；火星轨道高、后置），Hohmann/Lambert/porkchop，
  出发/到达窗口、捕获。
- **多行星系/星际**：**暂缓**（用户 2026-11-02：先不管恒星际航行）；先做太阳系内行星际。
- **目标行星口径（2026-11-02）**：任何**公转周期 < 60 游戏日**的行星（地球年 = 60 游戏日）。
  真实金星在 60 日/年的游戏日历下 ≈ **36.9 游戏日**，符合；水星 ≈14.5 日但太近太热。
- 时间基/确定性/存档/读档一致，不双重推进。

### 2.3 设计要点（待评审）

- **SOI / 参考系**
  - 给天体补 `SphereOfInfluence`（真值或 Hill；当前只有 Hill 近似）；
  - 在 SOI 边界做父/子系状态变换：位置/速度/时间连续，切换 `CelestialBodyId` /
    `ReferenceFrameId` / 中心天体；
  - 采用 patched conics（SOI 内绕子体，SOI 外绕父体/恒星）；边界匹配、确定性、存档。
- **行星际**
  - 先加 **金星（Venus，公转 36.9 游戏日 < 60）**；0.723 AU、SOI ≈ 0.6×10⁶ km；
    Earth→Venus Hohmann ≈ 0.4 地球年 = **24 游戏日**；按 RimWorld 1 日≈1000 s/1x 折算，
    1x 约 6.7 小时，8x 有效倍率约 **50 真实分钟**（实际以档位/实测为准）。
  - 火星后置；金星先做飞掠/环绕，着陆（92 bar 大气）另算。
  - 转移规划：Hohmann/Lambert + 出发/到达窗口 + 捕获点火；
  - UI：选目标天体、显示窗口、规划/执行；现有 `ManeuverPlanner` 扩到“目标天体转移”。
- **时间尺度现实性（2026-11-02 更新）**
  - 星际暂缓；行星际在 8x 下：Earth→Venus 24 游戏日 ⇒ 约 **50 真实分钟**
    （1x 约 6.7 小时；按 1 日=1000 s/1x 折算，实际以档位/实测为准）。
  - 8x 对光年级仍不够（Proxima 0.1c 需 42.5 年游戏时间/8x=5.3 年真实时间）——
    这是以后星际立项的门槛，不影响本轮。
- **多行星系/星际**
  - 系统目录：多个 `CelestialSystemDef` 实例，各自 runtime/frame；
  - 星际段：真实距离/时间（年）还是抽象跳跃，需用户裁定；时间尺度/存档；
  - 目标系统进入：切换 runtime/frame，进入行星 SOI；
  - `CelestialBodyManager` / `CelestialRuntime` / `ReferenceFrame` 的单例假设要拆。
- **物理/表现**
  - `SpaceGameComp.ResolveReferenceFrameId`、combat grid、map、ViewFrame、轨道线全链路适配；
  - 交会/发射/着陆按新中心天体解析；不改变现有地月系结果。

### 2.4 分阶段

1. **SOI 字段 + 边界变换纯核 + 测试**（Sun/Earth/Moon，不改多系统）。
2. **地月系进出**：Earth SOI 逃逸→绕日；再入 Moon/Earth SOI；验收状态连续。
3. **加金星 + 行星际转移**：Earth→Venus，窗口/捕获/燃料/时间。
4. **多恒星系统 + 星际导航**：**暂缓（2026-11-02 用户令）**；单独立项，不在本轮。

### 2.5 判据

- 逃逸 Earth SOI → heliocentric orbit：边界处位置/速度连续（无跳变/无双重推进），
  轨道要素符合 patched conics；再入 Moon/Earth SOI 可捕获。
- Earth→Venus：Hohmann/Lambert 转移，到达窗口/捕获，燃料/时间与规划一致；确定性。
- 时间尺度：先证明行星际（Earth→Venus）在现有 8x 下可玩；星际段暂缓。
- 性能：不因 SOI 切换/多中心天体把常规地月系拖慢（同轮 A/B）。

### 2.6 风险 / 待定

- **SOI 口径（2026-11-02）**：先向**希尔球（Hill）投降**，用 Hill 近似 + patched conics；
  真 SOI/更精确模型以后再说。当前代码的 Hill 只用于发射夹取/UI，要升级为“边界判定 + 换系”。
- 星际段：**暂缓**；真实距离/高时间加速是以后的事，不影响本轮。
- 单系统假设遍布 `CelestialRuntime`/`ReferenceFrame`/`CelestialBodyManager`/`ViewFrame`/
  combat grid/map；本轮的太阳系内 SOI 切换只动“中心天体/参考系”，不动多 runtime。
- 金星任务的验收边界（飞掠/环绕/着陆）待定。

---

## 3. 依赖与顺序建议

1. **任务 1（多组抛级 + 径向安装）**先做：范围较窄，能直接解决科罗廖夫十字。
   **出生协议 B/C 不是前置**（抛级 = `Continuation`，不走 `Emitted`/`pendingBirths`）。
2. **任务 2 分三阶段（本轮）**：SOI 纯核 → 地月系进出 → 金星行星际；多恒星系统暂缓。
3. 两项都属后端锁；**重新授权后**才开工，每阶段独立判据/回退。

---

## 4. 待用户裁定（2026-11-02 已答部分）

1. **SOI = 引力影响球**：行星 SOI = 行星周围“行星引力压过恒星”的区域，边界用 patched conics 换中心天体；
   不是“行星系”。**“行星系”= 恒星的行星系**。先做太阳系内行星际，星际暂缓。
2. **真实距离/时间**；星际暂缓；8x 只用于行星际验证（Earth→Venus 24 游戏日 ≈ 50 真实分钟，按 1 日=1000 s/1x 折算，实测为准）。
   星际的真实距离/时间加速/推进，等以后立项再裁。
3. **目标行星 = 公转周期 < 60 游戏日的行星**；金星在 60 日/年日历下 36.9 日，符合；火星后置。
4. **SOI 先向希尔球投降**：Hill 近似 + patched conics；真 SOI 以后再说。
5. **块号方案已采纳**：`(stageId, blockId)`，级 1 的块 1–4 = 科罗廖夫十字 4 台助推器；
   芯级 = 级 0/块 0；默认 `blockId=0`，旧设计逐位不变；先按“单实体多块”，不扩 Group 跨实体。
6. **出生协议 B/C 不是抛级前置**：抛级/载荷释放是 `Continuation`（出生协议 R6），
   不走 `Emitted`/`pendingBirths`；B/C 是导弹/弹丸的 `Emitted` 对账线，另算（见 §5）。
7. 顺序：任务 1 → SOI 纯核 → 地月系进出 → 金星行星际；星际暂缓。

仍待裁定：

- 金星任务验收边界（飞掠/环绕/着陆）；
- SOI Hill 近似 + patched conics 的误差容限/边界处理；
- 行星际是否需要比 8x 更高的时间档（Earth→Venus 24 游戏日）。

---

## 5. 出生协议 B/C：优化与准确性评估（只读勘察，未落码）

### 5.1 现状（两套机制并存）

- 契约层：`GroupBirthKind`（Instantiated / Continuation / Emitted）+ `GroupBirthPolicy` 已落地；
  `RegisterGroup(group, kind, source)` 在 DEBUG 只做自检，**行为仍然等于单参 `RegisterGroup`**；
  `Emitted` 直接 `Log.Error`“本树尚未接入”（`SpaceGameComp.cs:607-640`）。
- 旧机制：`AnchorGroupBirth` + `physicsBirthSourceId/OffsetShip/MuzzleSystem` + `ResolveGroupBirths`
  仍在用（`SpaceGameComp.Time.cs:46-90`）；`CombatManager.cs:4598` 直接调 `AnchorGroupBirth`。
- 旧机制的代价：
  - `ResolveGroupBirths` 每步 `foreach (groups.Values)` 找 pending——**O(全组)**，不是 O(pending)；
  - 每个组常驻 3 个出生字段，`GroupIsVisibleAt` 每查询都判 `physicsBirthSourceId`；
  - `pendingGroupBirthCount` + `invalidGroupBirths` 两个旁路状态，易与契约层分叉；
  - `Emitted` 实际没走 `pendingBirths`，导弹/弹丸仍是旧路径。

### 5.2 目标

**准确**：弹丸/导弹在母体状态提交前不进入 `groups`（碰撞/传感器/渲染/制导都看不见），
提交后用母体**已提交**位姿 + 局部偏移/相对速度反推，避免一帧瞬移/速度双计。
**优化**：解析只走 pending 列表（O(pending)），不扫全组；热路径没有每组的出生分支；
每步 0 新分配；存档只存 pending。

### 5.3 建议设计

- **数据**
  - 新增 `PendingBirth`（groupId、sourceId、birthTick、offsetShip、muzzleSystem、kind），
    存在 `List<PendingBirth>` 或 `Dictionary<int, PendingBirth>`（按 source 分组）；
  - **从 `SpaceEntityGroup` 移除** `physicsBirthSourceId/OffsetShip/MuzzleSystem` 三个字段；
    `groups` 只含已提交体 ⇒ `GroupIsVisibleAt` 不再需要出生分支。
- **入队（Emitted）**
  - `RegisterGroup(group, Emitted, source)`：
    - 只做 ID/实体/组对象的准备，**不进 `groups`、不进粗网格/战斗网格/天体登记**；
    - 捕获 `source` 的已提交 `position/rotation/velocity`；
    - 记录 `offsetShip = R⁻¹·(p_local − p_source)`、`muzzleSystem = v_local − v_source`、
      `birthTick = source` 的提交 tick；
    - 加入 pending；不调 `RegisterGroup` 的可见侧效应。
  - `CombatManager` 的导弹/弹丸出生改调这个入口；不再直接 `AnchorGroupBirth`。
- **解析（提交边界）**
  - 在 `AdvancePhysics` 提交后、消费者之前，遍历 pending（只 pending）：
    - `source` 存在且已提交 ⇒ `p = p_source + R_source·offsetShip`、
      `v = v_source + muzzleSystem`；写回 orbit；调可见注册（网格/天体/战斗）；
    - `source` 失效 / 超时 ⇒ 销毁 pending，`PhysicsLogWarning`；
  - 解析顺序按 `(birthTick, groupId)` 确定；同一批多个 pending 一次处理。
- **消亡对称**
  - `UnregisterGroup` / `DestroyGroup` 同样 `MarkPhysicsEvent()`（批次内延后到边界）；
    pending 的 source 死亡时，pending 直接失效，不等 2 区间。
- **超时**
  - 最多等 2 个物理区间（1×=4 s / 8×=32 s）；超时销毁 + 警告（带 groupId/birthTick/sourceId）。
- **存档**
  - pending 单独 Scribe（v+1）；`RestorePhysicsClockAnchor` 从 pending 重算；
  - 旧档：把旧的 `physicsBirthSourceId` 组迁移成 pending（或按已提交处理），保留旧档读取路径一个版本。

### 5.4 为什么这是“又优化又准确”

- 准确：解析用的是**提交态**，不是 mid-step 的活状态；pending 不在 `groups`，所有消费者天然看不到，
  不需要在碰撞/传感器/渲染里各加一道过滤。
- 优化：旧路径每步扫全组；新路径只扫 pending（通常 0–几个）。`GroupIsVisibleAt` 去掉每组的出生判断；
  存档/恢复只处理 pending。
- 一致性：契约层（`GroupBirthKind`）和实现层（pending）合成一条路径，不再有两套出生逻辑。

### 5.5 判据

- 运动/旋转母体发射：提交前 `groups` 不含弹丸；提交后位置误差 <1e-6，速度无双计；
- 母体在出生前死亡：弹丸销毁 + 警告；超时 2 区间销毁；
- 存档往返：pending 仍 pending、tick 不变；旧档可读；v+1 兼容；
- 性能：10k 组 + 10 pending，解析不出现 O(10k) 扫描；每步 0 新分配；
- 全量 gates/确定性。

### 5.6 风险

- 存档 v+1 与旧档迁移；`RegisterGroup` 的可见侧效应必须延迟到解析，不能提前入网格/天体；
- `CombatManager` 可能在出生后立刻用组做制导/碰撞——pending 期间它不可见，需确认调用方不假设“注册即可见”；
- 多 pending 同源/同 tick 的顺序与 ID 分配；确定性；
- 与多组抛级无关（抛级 = `Continuation`，立即入世界，不走 pending）。

---

## 6. 用户安排原文

> 1.我们现在这个分级连个科罗廖夫十字都做不了，这显然是不合理的。我希望完善分级机制，让一次分级可以同时抛多个Group。同时，我们的设计器也要具备径向安装的能力。2.我们现在还是单行星系的，没有脱离与进入某个行星系的方法，也没有从一个行星系到另一个行星系的导航。也许我们连行星际空间都没有做（绕恒星）。我们得补全这些。以上只是计划，现在我收回你的动代码权限。

---

## English Translation

# [RUSH] Backend Completion Plan (2026-11-02 19:03)

> Status: **User has dictated the plan; code-modification permission has been revoked**. This file only records/designs; no code is written.
> Future work requires re-authorization, with "evidence + criteria + rollback" under the backend lock.
> Related: performance plan `RUSH-Performance-Optimization-Plan-202611021857.md`; B decoupling = handoff §14.
> Current delivery artifact: **`5AB14E34DE73C87A…` (3,223,040 B)**, repo = game directory, deployed.

---

## 0. Task Overview

| # | Task | Type | Priority | Status |
|---|---|---|---|---|
| 1 | **Multi-group staging + designer radial mounting** (Korolev Cross) | Backend + Designer | P0 | **In progress: Step 1 ✅ (data + pure core)**; Steps 2–5 pending |
| 2 | **Planetary-system entry/exit + interplanetary navigation** (interstellar deferred) | Backend + Celestial | P0 | planned |
| 3 | **Birth protocol B/C** (`Emitted` reconciliation: optimization + accuracy) | Backend | P1 | Design evaluation |

Both major items are backend overhauls; before re-authorization, do only read-only reconnaissance, design, and bench planning.

---

## 1. Task 1: Jettisoning Multiple Groups at Once + Radial Mounting

### 1.1 Current State (Evidence)

- `TrySeparateStage` supports only **single-entity groups**: `entityCount > 1` immediately rejects with `multi-entity` (`SpaceGameComp.Staging.cs:157-158`).
- Even with a single entity, it collects all jettisoned parts matching `stageId == max` into **one** new group (`SpaceGameComp.Staging.cs:179-223`) ⇒ four boosters stick together as a single Group, making a Korolev Cross impossible.
- There is no "separation cluster / booster root" concept; `SpacePart.parentId` exists, but `TrySeparateStage` does not use it for grouping.
- Designer: `DesignPartSpec` already has `parallelCount` (ring around main thrust axis), `useExplicitPose` / `localPosition` / `localRotation` / `parentIndex`, but `DesignPartAssembler` explicitly notes **"v1 has no 3D free layout"** (`DesignPartAssembler.cs:23`); `Window_RocketAssembler` only edits `stageId`/stacking with no radial/parallel controls; `installPosition` is saved but not consumed.
- Separation core `StageSeparationCore.Solve` is a **two-half** solver (A/B), not N-body (`StageSeparationCore.cs:105-166`).

### 1.2 Goal

- **A single staging event simultaneously jettisons N Groups** (N ≥ 2; Korolev Cross = core stage + 4 boosters).
- Designer supports **radial mounting**: around the core stage / main thrust axis, mount by angle, radius, count, and parent part; preview mass/CoM/bounding box; zero change to old designs by default.
- Separation preserves linear/angular momentum conservation, avoids interpenetration, and is deterministic and save/load-safe.

### 1.3 Design Key Points (Original Proposal, 2026-11-02)

- **Data model (2026-11-02 user proposal)**
  - Add a **block ID** after stage ID: `(stageId, blockId)`. `stageId` = staging batch; `blockId` = which rigid-body block within that stage.
  - Korolev Cross = **Stage 1 has 4 blocks** (4 boosters), core stage is Stage 0 / Block 0; one Stage 1 separation → 4 Groups.
  - `blockId` defaults to 0; old designs have one block per stage and remain bit-identical.
  - Radial mounting prefers structured fields (`parentIndex` + angle/radius/count); `localPosition`/`localRotation` remain explicit overrides; `parallelCount` handles only "ring at the same station".
- **Designer**
  - Radial mounting controls: parent part, angle (0–360°), radial radius, count, mirror/ring;
  - Cluster grouping: mark several radial boosters as one separation cluster;
  - Preview: mass/CoM/AABB/interpenetration check; at least one core stage, each cluster mass > 0, total parts ≤ 256;
  - Save/load: old designs (no cluster / no explicit pose) remain bit-identical.
- **Assembler**
  - `DesignPartAssembler` supports parts with "parent + radial pose", not just naive "stack along −Z".
  - Preserve inter-stage gap (`stageGapMeters` from 2026-10-30), and leave a gap between radial boosters and core stage.
- **Separation core (N sub-bodies)**
  - Compute `(mass, CoM)` for each cluster; parent rigid-body state `P, V, ω, R`:
    `P_i = P + R·c_i`, `V_i = V + ω×(R·c_i)` (same convention as the existing two-half core).
  - Separation impulse: applied along the radial direction "cluster CoM relative to core CoM"; for symmetric 4 boosters the core recoil cancels; for asymmetric cases distribute to core/other clusters by momentum conservation.
  - Each cluster's origin = its own CoM; mother ship / remaining clusters receive counter-correction; angular velocity is preserved (central impulse creates zero torque).
  - `TrySeparateStage` returns `IReadOnlyList<SpaceEntityGroup>` (keeping single-group compatibility wrapper).
- **Transaction / Birth**
  - Register N groups in one event in deterministic order; align with `GroupBirthKind` / `pendingBirths`; all-or-nothing (no half-group left behind on failure).
  - Save/load: after reloading post-multi-group birth, position/velocity/mass/cluster relations match.
- **Collision / Presentation**
  - Radial/axial gap; zero broadphase contact at separation instant; multi-group AABB/SAP works normally;
  - Selection/notification/auto-stage UI supports multiple groups; camera/orbit lines do not jump.

### 1.3a Finalized Spec (2026-11-03 00:21)

> User confirmed on 2026-11-03: C-full, block pools, whole-stage events, parent-child rule; anything left open in §1.3 is governed by the following.

**Data (all Scribe; defaults = old behavior)**

- `RocketDesignSpec`: `keepStageIds` / `recoverableStageIds` / `parallelIgnitionStageIds` (empty = all `Jettison`, no parallel ignition).
- `DesignPartSpec`: add `blockId` (default 0); `parentIndex` already exists. Radial mounting **adds no new fields**:
  UI "radial duplicate" expands the selected row into N copies, writing `useExplicitPose=true` + `localPosition/localRotation` + `blockId=0..N−1` + `parentIndex=core row`.
- `SpacePart`: `blockId`, `stageDisposition`, `parentStageId` (default -1; baked at assembly time from `parentId`'s parent stage for parent/child rule).
- `SpaceEntityGroup`: the two debris fields from §1.6 (`debrisExpireTick` + `debrisPolicy`).

**Geometry**

- Radius = `max(ring-tangent R = w/(2·sin(π/k)), core half-width + body half-width + 0.3 m)`; computed by UI, written as explicit pose.
- Boosters sit **side-by-side** with the core (explicit z), not by stack order; `stageGapMeters` applies only to stacked rows; explicit rows are unaffected (existing behavior).
- Debris has `IsCollidable=false`, so radial gap is cosmetic only; still keep 0.3 m.

**Assembly / Design Gates**

- `DesignPartAssembler`: explicit-pose rows use `localPosition/localRotation`; copy `blockId` to part; rest unchanged.
- The two design gates (engines at end of stage, same-stage rows contiguous) **exempt `useExplicitPose` rows**; **no third gate is added** (adjudication `L36ujjwrf`).
- Geometry checks move to preview: interpenetration / CoM / bounding box / each block mass > 0 / total parts ≤ 256; old designs (no `blockId`, no explicit pose) remain bit-identical.
- Preview `RocketSchematic.Build` **must honor `useExplicitPose`** (currently ignores it completely, `RocketSchematic.cs:114-174`), and add a top-down view.

**Separation Core (N blocks)**

- Add `StageSeparationCore.SolveMany(core, blocks[], P, V, ω, R, relSpeed)`:
  for each block `c_i` (body frame), `P_i = P + R·c_i`, `V_i = V + ω×(R·c_i)`;
  impulse along `normalize(c_i − c_core)`, `J_i = relSpeed/(1/m_i + 1/m_core)`, core absorbs `−ΣJ_i` (cancels for symmetric 4 blocks).
- Single block still uses existing `Solve` (**bit-identical**); `SolveMany` is used only when ≥2 blocks.
- Failure: any block mass ≤0 / coincident CoM / non-finite ⇒ reject entire separation (validate before commit).

**Host**

- `TrySeparateStage` → `TrySeparateStageMulti` returning `IReadOnlyList<SpaceEntityGroup>`; single-block wrapper preserves old signature/behavior.
- New rejection reasons: `stage-kept` (§1.6), `child-stage-attached` (parent/child rule), `invalid-block`.
- Commit: validate all blocks → `RemoveParts` once → parent `RecenterParts(c_core)` → create entity + group (`Continuation`) per block → `BuildForMapless` each → parent `RebuildMapless` → set debris fields.
- Ordering = `blockId` ascending; part order preserved; deterministic ID allocation.

**API / UI**

- Keep single-group `PhysicsCommands.SeparateStage`; add `SeparateStageMulti(out int[] newGroupIds)`; PFView button/notification and auto-stage logs display multiple groups.
- After separation, default selection/follow stays on mother group (core).
- Designer: each row shows block ID (color-coded by cluster); stage controls show tri-state label + parallel ignition toggle + "Keep locks upper stage" hint.

### 1.4 Criteria (Finalized 2026-11-03)

- Pure core: N=2/4/6, symmetric/asymmetric, mass/momentum/angular-momentum conservation within tolerance, correct CoM/direction; single-block output **bit-identical** to old `Solve`.
- Wiring: 4-block separation = 4 new groups + mother group; part ownership/ID/propulsion rebuild correct; `multi-entity` still rejected.
- Rules: `Keep` stage rejected (manual + auto); parent stage rejected while child stage attached; `blockId` ascending, deterministic.
- Debris (§1.6): `IsCollidable=false`, `debrisExpireTick = birth + 5400`, retired after 90 s, junk added once per body in kg, recoverable logs no junk.
- C-full (§1.7): R-7 launches with stages {1,0} lit simultaneously (TWR sums both pools); block pools independent; core continues after booster separation; 0 new allocations per step.
- Designer: 4 radial boosters match preview in position/mass/CoM; explicit rows bypass the two gates; save/load round-trip; old designs bit-identical.
- Scenario: single R-7 command → mother group + 4 debris groups; no interpenetration at separation / 0 broadphase contacts; mother group state continuous over 30 steps.
- Gates: `test-all` 12/12, mutation, deterministic dual-build, deploy; same-round A/B with R-7 present (Δstep ≤2% or ≤10 µs).

### 1.5 Risks / Open Items (Post-Finalization)

- Decided: single-entity multi-block (do not extend Group across entities); impulse convention; multi-group birth = `Continuation` (skips pending); preview/radial checks live in designer.
- Open: measured cost of C-full (run per §1.7 A/B criterion first); DMS:NF recovery hookup (§1.6 placeholder); UI readout for debris mass; designer 3D preview effort.
- Risk: once explicit-pose rows bypass the two gates, geometrically bad designs can only be caught by preview — preview must share the exact same source of truth as the assembler (otherwise false green light).

### 1.6 Stage Labels + Debris Retirement (**Finalized 2026-11-02 23:42**, Not Implemented)

> Status: design approved by user; **not a single line of code touched**; starting requires `DesignNotes/后端变更授权-*.md`.
> Scope: solves only "how jettisoned stages exit"; **does not solve parallel ignition** (whether core fires during boost phase, see §1.3).

**User Adjudications (2026-11-02)**

| # | Ruling |
|---|---|
| 1 | "Do not jettison" is a **design-time per-stage tag**, not an event scope |
| 2 | Debris still runs physics (`IsMovable=true`), `IsCollidable=false` (no mutual collisions, un-hittable by projectiles/beams) |
| 3 | Debris hitting a body: one-line early exit to the same retirement path; no landed zombies ("ignore it" = no extra mechanism) |
| 4 | No crew/map gate — player freedom (if someone dies, that's on the player) |
| 5 | Recoverable keeps only a tag + retirement branch; **DMS:NF not hooked up, placeholder** |
| 6 | Debris lifetime = **90 game seconds = 5,400 physics ticks** (unit chain below) |
| 7 | Orbital debris accounted as **body → mass kg** |

**Data (all Scribe; old saves/designs default to current behavior)**

- `RocketDesignSpec`: `List<int> keepStageIds`, `List<int> recoverableStageIds` (empty = all `Jettison`). ⇒ **No new design gate** (keep design gates at two, per lesson `L36ujjwrf`).
- `SpacePart`: `stageDisposition` (`Jettison` / `JettisonRecoverable` / `Keep`, default `Jettison`) — baked from design sets at assembly; runtime reads only part, never re-reads design post-launch.
- `SpaceEntityGroup`: `debrisExpireTick` (double, -1 = non-debris) + `debrisPolicy` (`None` / `Scrap` / `Recoverable`). **Two fields**; do not add separate `isDebris`/`recoverable` booleans.
- New `SpaceDebrisTracker : GameComponent`: `bodyId → mass (kg)`, Scribe; multiple entries in the same tick added in ascending `groupId` order.

**Runtime**

1. Separation: max stage is `Keep` ⇒ reject (`stage-kept`), parent group unchanged by a single byte; otherwise new group sets `debrisExpireTick = now + 5400`, `debrisPolicy = Scrap|Recoverable`, `IsCollidable = false`.
2. Expiration: **no persistent list** — the existing `foreach (var group in groups.Values)` in `UpdateAllMovements` (`SpaceGameComp.cs:3439`) collects expired IDs into scratch and processes them together after `CompleteMovementStep`.
3. **Single exit** `RetireDebris(groupId, reason)`: `Scrap` ⇒ `DebrisTracker[body] += GetGroupMass(...)`; `Recoverable` ⇒ **do not add junk** (placeholder), just retire; finally `DestroyGroup(groupId, reason)`. Both expiration and planet impact go through it.
4. Planet impact: top of `CheckPlanetCollision`: `if (group.IsDebris) { RetireDebris(group, Impact); return; }`.

**Unit Chain (Lesson `L6ysoa4vi`; implementation and tests must follow this)**

```
PhysicsStep unit = physics seconds (PhysicsTimeLine.cs:22 comment)
1 physics tick = 1 second
Normal tier: 1 game tick → 1 physics second (Scale = 1.0)
1x: 60 game ticks = 1 real second ⇒ 90 game seconds = 5,400 physics ticks (~11 real seconds at 8x)
```

Name the constant clearly starting with `DebrisLifetimeGameSeconds = 90`; assert `expire - birth == 5400` in tests.
**Forbidden**: storing 90 as physics ticks (that is only 1.5 real seconds @1x).

**Anti-Spaghetti Rules (2026-11-02 Self-Audit Conclusions)**

- New code may use only the `group.IsDebris` predicate; do not scatter reads of `debrisExpireTick`.
- Only one retirement exit: `RetireDebris`; expiration / planet impact / future recovery all go through it.
- Do not add persistent lists or bypass counters; use scratch in the existing per-step iteration.
- Do not add placeholder fields yet: add `sourceRocketDefName`, `GroupRetired` events, etc. together when DMS:NF integrates.
- Add a "group mode × consumer" table (`IsActive` / `IsMovable` / `IsCollidable` / `landed` / anchor / debris × physics / collision / radar / PFView / save / cleanup); any new mode must add a row + one test.
- A `Keep` stage locks all stages above it (stages can only jettison bottom-up) — no design gate, just a UI hint.

**Criteria**

- Old designs/saves bit-identical; `Keep` stage rejects separation with parent unchanged (both manual + auto-stage entries).
- 4-block separation = 4 debris groups, all `IsCollidable=false`, correct `debrisExpireTick`.
- Expiration: ledger/event precedes destruction, junk added exactly once; `Recoverable` adds no junk.
- Planet impact: no `landed` group left behind; junk logged under that body.
- Save/load round-trip; same-round interleaved A/B no regression; `test-all` 12/12 + deterministic dual-build.

**Rollback**: purely additive fields/branches; old path untouched; rollback = restore DLL (field defaults keep downgrade readable).

**Open**: `sourceRocketDefName` (waiting on DMS:NF); recoverable ground duration / recovery yard (DMS:NF); UI readout for junk mass (deferrable); backend authorization.

### 1.7 Parallel Stages (C-full) and Auto-Staging (**Finalized 2026-11-03 00:21**, Not Implemented)

> User ruled on 2026-11-02: **C-full** (independent fuel pool per block, not shared pool); auto-staging uses **block tank fraction**; special rule: **while a child stage is attached, its parent stage cannot separate** (leaf-to-root only).

**Activation Convention (NOT "all attached stages ignite")**

- Design time still has a "parallel ignition" tag: `RocketDesignSpec.parallelIgnitionStageIds` → baked onto `SpacePart` at assembly.
- Active set = max stage + lower stages tagged parallel (transitive). R-7: Stage 0 tagged parallel ⇒ {1,0} burn together at launch; after jettisoning boosters, {0}.
- Otherwise a 3-stage serial rocket would light all 3 stages at liftoff — C-full does not mean "all attached stages ignite by default".

**Pool Splitting (C-full)**

- Pool = smallest jettisonable unit (**block**): add `(stageId, blockId)` key to `PropulsionData`; `PartPropulsionBuilder` builds networks by `(propellant, block)`; `FuelPlan` key adds block; `GroupPropulsionAggregator` merge key adds block; `SyncStageFeedValves` opens valves by active set.
- Per step remains O(engines + tanks); network count grows 1 → N (typically 2–3); criterion uses same-round A/B with R-7 present: Δstep ≤2% or ≤10 µs.

**Auto-Staging Algorithm (Block Tank Fraction + Leaf-First)**

1. Per block `fraction = blockTankMass / blockCapacity`; threshold reuses `autoStageFuelFraction` (default 2%), `minSeconds` (default 20 s), no staging mid-burn (existing `AutoStageCore.ShouldStageByFuel` convention).
2. Candidates = **leaf stages** (stages with no attached child stages); parent stages are blocked by attached children.
3. If **all blocks** of candidate stage have fraction ≤ threshold ⇒ jettison entire stage (one event, N debris groups, via §1.6).
4. If candidate stage is `Keep` ⇒ neither it nor its ancestors can separate; plan stops in front of it.
5. Break the existing `FirstEntityOf + propulsion[0]` assumption in `StepAutoStagePlans` (single entity / single network → multi-block multi-network).
6. R-7 behavior: boosters (Stage 1, child of core) run dry ⇒ jettison Stage 1 (4 blocks → 4 debris groups); core (Stage 0) **cannot jettison** while boosters remain; if boosters are tagged `Keep`, core can never jettison.

**Confirmed (2026-11-03)**

- Pool granularity = **block** (each jettisonable block has its own tank+engine network; `PropulsionData` key = propellant + block).
- Event granularity = **all blocks of the stage jettison together** (all blocks of candidate stage below threshold ⇒ one event, N debris groups).
- Parent/child = by `parentIndex` (toward nose = parent); R-7 boosters = children of core; **applies to manual staging too**.
- Parallel ignition = max stage + lower stages tagged parallel (transitive), per "Activation Convention" above.

### 1.8 Construction Order and Authorization (2026-11-03)

1. **Data + pure core**: `blockId` / `parentStageId` / `stageDisposition`, `SolveMany`, `BlocksOf` / `SplitBlock`; single-block path bit-identical.
2. **Host multi-block + debris lifecycle (§1.6)**: `TrySeparateStageMulti`, `RetireDebris`, `SpaceDebrisTracker`, parent/child rule.
3. **C-full (§1.7)**: block-pool networks, `FuelPlan` / aggregator / valves, active set, auto-staging (block tank fraction + leaf-first).
4. **Designer**: `blockId` rows, radial duplicate, stage tri-state / parallel toggles, preview honors explicit pose, two-gate exemption.
5. **API/UI + acceptance**: multi-group return, buttons/notifications, R-7 scenario, full gates.

Each step rolls back independently (additive fields/branches, old path untouched). **All files sit inside the backend lock**:
`PhysicsEngine/Step`, `PhysicsEngine/Propulsion`, `PhysicsEngine/Model`, `Gameplay/GroundAssembly`, `Gameplay/Launch`;
starting requires `Source/PioneerFramework/DesignNotes/后端变更授权-*.md` (existing authorization covers only the 2026-10-31 class reorg, not this batch).

**Progress (2026-11-03 01:0x)**:
- Step 1 ✅ Data + pure core (`StageTypes` enum, `blockId`/`stageDisposition`/`parentStageId`, `RocketDesignSpec` three stage-ID lists, `BlocksOf`/`SplitBlock`, `SolveMany`, assembly baking).
- Step 2 ✅ Host multi-block + debris retirement (`TrySeparateStageMulti`, `Keep`/parent rule, `RetireDebris`, `SpaceDebrisTracker`, planet-impact early exit, 5,400 physics-tick lifetime).
- Step 3 ✅ C-full block pools (active set + parallel ignition, `PropulsionData`/`PropellantNetwork` carry stage/block, `FuelPlan` split by block, per-network consumption, auto-stage = block tank fraction + whole-stage event).
- Step 4 ✅ Designer: two gates exempt explicit-pose rows, stage tri-state / parallel toggles, block ID display + `SetPartBlock`, radial duplicate (4 copies / distinct `blockId`), side view uses absolute z + lateral offset, active-set TWR / launch gate.
- Step 5 ✅ API/UI + acceptance: `SeparateStageMulti` + PFView multi-group notice, R-7 acceptance test, `test-all` 12/12, mutation 34/34, deterministic dual-build byte-identical, deployed.
- Closeout evidence: determinism `1ADD8E8CC228B405…`; repo = game directory **deployed** (3,244,032 B).
- 2026-11-03 addition: **assembly switched to direct placement on side view** (KSP-style):
  click catalog row to select part → click rocket on left: empty space = axial append, side of part = radial ×N (`blockId 0..N−1`), bottom/top of part = **axial attach to that part** (same x/y, same block/stage ⇒ engine hangs directly under radial tank); right-click cancels.
  Placement mode auto / axial / radial + symmetry 2–6; `AddPartRadial` / `AddPartAxialTo` + tests (designer 8/8).
- Also: demo rocket is the R-7 test rocket (`BuildR7TestDesign`); `test-all` 12/12 (game 1558, determinism `1ADD8E8C…`, deployed).
- Not done (cosmetic, separate item): top-down view, fairing engines exposed by active set, in-game smoke (user runs).

### On Hold: Assembler UX / Radial Block Missing-Engine Gate (2026-11-03 12:26 User Ruling)

**Status: on hold, awaiting later frontend phase.** Do not modify `Window_RocketAssembler` / `CompRocketAssembler` assembly interaction this round, nor add a "block has tank without engine" design gate/warning; batch with frontend phase.

**Landed (keep as-is, do not revert)**:
- Direct placement on side view: select catalog row → empty = axial append, side = radial ×N, bottom/top = axial attach (`AddPartAxialTo`: same x/y, same block/stage ⇒ engines attach directly beneath radial tanks).
- `AddPartRadial` / `AddPartAxialTo` + `StageLabelDesignerTests` 8/8.

**On Hold (frontend phase)**:
1. Red warning + launch gate for "block has tank without engine" (direct cause of the live run's 4 blocks / 3 networks / 300 t / 400 t and circularization failure).
2. Per-block "tank/engine/fuel" manifest and fill convention (why only 300 t loaded).
3. Dragging existing parts, undo/redo, exact snap preview, top-down view, fairing engines exposed by active set.
4. Full KSP-style overhaul of assembler (stage list / sub-assemblies / mirror symmetry).

**Evidence**: `Player.log` 2026-11-03 01:42–01:45 (build 01:39:02): `块=4`, `网络=3`, `工质=300.00t`, tank capacity 400,000 kg; 01:45:40 apoapsis r=5,499.9 km / v=3,565 m/s, `圆轨化失败`; no exceptions.

**Resume condition**: frontend phase begins, or user explicitly asks to do item 1 first.

---

## 2. Task 2: Planetary-System Entry/Exit + Interplanetary/Interstellar Navigation

### 2.1 Current State (Evidence)

- A world loads only **one** `CelestialSystemDef`: `CelestialWorldBootstrap.DefaultSystem` = `PF_DefaultCelestialSystem`; `1.7/Defs/CelestialFramework/CelestialSystems.xml` contains only **Sun / Earth / Moon** — no second planetary system, no multi-star system.
- `ExistingCelestialEphemerisBridge.ReferenceFrame` is a **single absolute inertial frame** (`PFL.ExistingEphemeris.inertial.v1`); `CelestialBodyManager.GetReferenceFrameId` statically picks "planet/star root" along the parent chain (`:523-540`) — this is a partitioning key, **not an SOI boundary switch**.
- SOI is currently only a Hill approximation for launch clamping / UI hints; `OrbitAdapter` explicitly states "we never use SOI to determine reference frame" (`OrbitAdapter.cs:78-80`); `ViewFrame` also anchors to a single planetary system.
- No entry/acceptance for "leave planetary SOI → orbit star" or "enter another planetary SOI"; no interplanetary transfer planning (current `ManeuverPlanner` is RTN around the current primary body); no multi-system / interstellar navigation.

### 2.2 Goal

- **Interplanetary space**: escape a planet's SOI to orbit the star (heliocentric), and enter another planet's SOI from heliocentric space.
- **Interplanetary navigation**: start with **Earth→Venus** (Mars orbits higher, deferred), Hohmann/Lambert/porkchop, departure/arrival windows, capture.
- **Multi-system / interstellar**: **deferred** (user 2026-11-02: skip interstellar travel for now); focus on solar-system interplanetary first.
- **Target planet criterion (2026-11-02)**: any planet with **orbital period < 60 game days** (Earth year = 60 game days). Real Venus on the 60-day/year game calendar ≈ **36.9 game days** (qualifies); Mercury ≈14.5 days but too close and hot.
- Consistent time base / determinism / save / load, no double-stepping.

### 2.3 Design Key Points (Pending Review)

- **SOI / Reference Frame**
  - Add `SphereOfInfluence` to bodies (true value or Hill; currently Hill approx only);
  - At SOI boundaries, transform parent/child frame state: continuous position/velocity/time, switch `CelestialBodyId` / `ReferenceFrameId` / primary body;
  - Use patched conics (orbit child inside SOI, orbit parent/star outside SOI); boundary matching, determinism, save/load.
- **Interplanetary**
  - Add **Venus (36.9 game-day period < 60)** first; 0.723 AU, SOI ≈ 0.6×10⁶ km; Earth→Venus Hohmann ≈ 0.4 Earth year = **24 game days**; converting at RimWorld 1 day ≈ 1000 s/1x, that is ~6.7 real hours at 1x or ~**50 real minutes** at 8x effective rate (actual depends on tier/measurements).
  - Defer Mars; start Venus with flyby/orbit, landing (92 bar atmosphere) separate.
  - Transfer planning: Hohmann/Lambert + departure/arrival windows + capture burn;
  - UI: pick target body, show windows, plan/execute; extend existing `ManeuverPlanner` to "target-body transfer".
- **Timescale Realism (Updated 2026-11-02)**
  - Interstellar deferred; interplanetary at 8x: Earth→Venus 24 game days ⇒ ~**50 real minutes** (~6.7 real hours at 1x; based on 1 day = 1000 s/1x, actual measured).
  - 8x is still insufficient for light-year scales (Proxima at 0.1c takes 42.5 game years / 8x = 5.3 real years) — a gate for future interstellar work, unaffected this round.
- **Multi-System / Interstellar**
  - System catalog: multiple `CelestialSystemDef` instances, each with its own runtime/frame;
  - Interstellar leg: real distance/time (years) vs abstract jump, needs user adjudication; timescale/save;
  - Target system entry: switch runtime/frame, enter planetary SOI;
  - Break singleton assumptions in `CelestialBodyManager` / `CelestialRuntime` / `ReferenceFrame`.
- **Physics / Presentation**
  - Adapt full chain: `SpaceGameComp.ResolveReferenceFrameId`, combat grid, map, ViewFrame, orbit lines;
  - Resolve rendezvous/launch/landing against the new primary body; do not alter existing Earth-Moon results.

### 2.4 Phases

1. **SOI field + boundary-transform pure core + tests** (Sun/Earth/Moon, no multi-system changes).
2. **Earth-Moon entry/exit**: escape Earth SOI → heliocentric; re-enter Moon/Earth SOI; verify state continuity.
3. **Add Venus + interplanetary transfer**: Earth→Venus, windows/capture/fuel/time.
4. **Multi-star systems + interstellar navigation**: **deferred (2026-11-02 user order)**; separate future project, not this round.

### 2.5 Criteria

- Escape Earth SOI → heliocentric orbit: position/velocity continuous across boundary (no jump / no double-step), orbital elements match patched conics; re-entering Moon/Earth SOI supports capture.
- Earth→Venus: Hohmann/Lambert transfer, arrival window/capture, fuel/time match plan; deterministic.
- Timescale: first prove interplanetary (Earth→Venus) is playable at existing 8x; interstellar deferred.
- Performance: SOI switching / multiple primaries must not slow normal Earth-Moon sim (same-round A/B).

### 2.6 Risks / Open Items

- **SOI convention (2026-11-02)**: **yield to Hill sphere** first — use Hill approximation + patched conics; defer true SOI / higher-precision models. Existing Hill code is used only for launch clamping/UI and must be upgraded to "boundary check + frame switch".
- Interstellar leg: **deferred**; real distances / higher time warp are for later, unaffected this round.
- Single-system assumptions span `CelestialRuntime`/`ReferenceFrame`/`CelestialBodyManager`/`ViewFrame`/combat grid/map; this round's solar-system SOI switch touches only "primary body/reference frame", not multiple runtimes.
- Venus mission acceptance boundary (flyby / orbit / landing) pending.

---

## 3. Dependencies and Suggested Order

1. **Task 1 (multi-group staging + radial mounting)** first: narrower scope, directly solves Korolev Cross. **Birth protocol B/C is NOT a prerequisite** (staging = `Continuation`, does not go through `Emitted`/`pendingBirths`).
2. **Task 2 in three phases (this round)**: SOI pure core → Earth-Moon entry/exit → Venus interplanetary; multi-star systems deferred.
3. Both sit under the backend lock; begin only **after re-authorization**, with independent criteria/rollback per phase.

---

## 4. User Adjudications (Partially Answered 2026-11-02)

1. **SOI = sphere of influence**: planetary SOI = region where planet gravity dominates the star, switching primary via patched conics at the boundary; NOT "planetary system". **"Planetary system" = a star's system of planets**. Do solar-system interplanetary first; interstellar deferred.
2. **Real distance/time**; interstellar deferred; 8x used only to verify interplanetary (Earth→Venus 24 game days ≈ 50 real minutes, at 1 day = 1000 s/1x, actual measured). Real interstellar distance / time warp / propulsion deferred until later scoping.
3. **Target planet = orbital period < 60 game days**; Venus is 36.9 days on the 60-day/year calendar (qualifies); Mars deferred.
4. **SOI yields to Hill sphere first**: Hill approximation + patched conics; true SOI deferred.
5. **Block-ID scheme adopted**: `(stageId, blockId)`, Stage 1 blocks 1–4 = 4 Korolev Cross boosters; core = Stage 0 / Block 0; default `blockId=0`, old designs bit-identical; start with "single-entity multi-block", do not extend Group across entities.
6. **Birth protocol B/C is not a staging prerequisite**: staging/payload release is `Continuation` (birth protocol R6) and skips `Emitted`/`pendingBirths`; B/C is the `Emitted` reconciliation line for missiles/projectiles, tracked separately (§5).
7. Order: Task 1 → SOI pure core → Earth-Moon entry/exit → Venus interplanetary; interstellar deferred.

Still pending adjudication:

- Venus mission acceptance boundary (flyby / orbit / landing);
- Error tolerance / boundary handling for Hill SOI + patched conics;
- Whether interplanetary needs a time-warp tier higher than 8x (Earth→Venus 24 game days).

---

## 5. Birth Protocol B/C: Optimization and Accuracy Assessment (Read-Only Recon, Not Implemented)

### 5.1 Current State (Two Mechanisms Coexist)

- Contract layer: `GroupBirthKind` (Instantiated / Continuation / Emitted) + `GroupBirthPolicy` landed; `RegisterGroup(group, kind, source)` only self-checks in DEBUG and **still behaves like single-arg `RegisterGroup`**; `Emitted` logs `Log.Error` "not wired in this tree yet" (`SpaceGameComp.cs:607-640`).
- Old mechanism: `AnchorGroupBirth` + `physicsBirthSourceId/OffsetShip/MuzzleSystem` + `ResolveGroupBirths` still active (`SpaceGameComp.Time.cs:46-90`); `CombatManager.cs:4598` calls `AnchorGroupBirth` directly.
- Cost of the old mechanism:
  - `ResolveGroupBirths` runs `foreach (groups.Values)` every step looking for pending — **O(all groups)**, not O(pending);
  - Every group permanently carries 3 birth fields, and `GroupIsVisibleAt` checks `physicsBirthSourceId` on every query;
  - Two bypass states `pendingGroupBirthCount` + `invalidGroupBirths` risk diverging from the contract layer;
  - `Emitted` does not actually use `pendingBirths`; missiles/projectiles stay on the old path.

### 5.2 Goal

**Accurate**: projectiles/missiles do not enter `groups` before the source commits (invisible to collision/sensors/rendering/guidance); after commit, compute from source's **committed** pose + local offset / relative velocity to prevent one-frame teleport or double-counted velocity.
**Optimized**: resolution scans only the pending list (O(pending)), never all groups; hot paths have no per-group birth branch; 0 new allocations per step; save stores only pending.

### 5.3 Suggested Design

- **Data**
  - Add `PendingBirth` (groupId, sourceId, birthTick, offsetShip, muzzleSystem, kind) stored in `List<PendingBirth>` or `Dictionary<int, PendingBirth>` (grouped by source);
  - **Remove** `physicsBirthSourceId/OffsetShip/MuzzleSystem` from `SpaceEntityGroup`; `groups` holds only committed bodies ⇒ `GroupIsVisibleAt` no longer needs a birth branch.
- **Enqueue (`Emitted`)**
  - `RegisterGroup(group, Emitted, source)`:
    - Prepare ID/entity/group objects only; **do not insert into `groups`, coarse grid, combat grid, or celestial registry**;
    - Capture `source`'s committed `position/rotation/velocity`;
    - Record `offsetShip = R⁻¹·(p_local − p_source)`, `muzzleSystem = v_local − v_source`, `birthTick = source`'s committed tick;
    - Enqueue into pending; do not call `RegisterGroup` visibility side effects.
  - `CombatManager` missile/projectile birth switches to this entry; stop calling `AnchorGroupBirth` directly.
- **Resolve (commit boundary)**
  - After `AdvancePhysics` commits and before consumers run, iterate pending (pending only):
    - `source` exists and committed ⇒ `p = p_source + R_source·offsetShip`, `v = v_source + muzzleSystem`; write back to orbit; run visible registration (grid/celestial/combat);
    - `source` invalid / timed out ⇒ destroy pending, `PhysicsLogWarning`;
  - Deterministic resolution order by `(birthTick, groupId)`; handle all pending in a batch together.
- **Death Symmetry**
  - `UnregisterGroup` / `DestroyGroup` likewise call `MarkPhysicsEvent()` (deferred to boundary within batch); when a pending's source dies, pending invalidates immediately without waiting 2 intervals.
- **Timeout**
  - Wait at most 2 physics intervals (1×=4 s / 8×=32 s); destroy on timeout + warning (with groupId/birthTick/sourceId).
- **Save**
  - Scribe pending separately (v+1); `RestorePhysicsClockAnchor` recomputes from pending;
  - Old saves: migrate old `physicsBirthSourceId` groups into pending (or treat as committed), keeping old-save read path for one version.

### 5.4 Why This Is Both Faster and More Accurate

- Accurate: resolution uses **committed state**, not mid-step live state; pending items are not in `groups`, so all consumers naturally skip them without adding per-consumer filters in collision/sensor/render.
- Optimized: old path scans all groups every step; new path scans only pending (typically 0–a few). `GroupIsVisibleAt` drops per-group birth checks; save/restore handles only pending.
- Consistency: contract layer (`GroupBirthKind`) and implementation layer (pending) merge into one path — no more duplicate birth logic.

### 5.5 Criteria

- Firing from moving/rotating source: `groups` excludes projectile before commit; post-commit position error <1e-6, no double-counted velocity;
- Source dies before birth: projectile destroyed + warning; destroyed on 2-interval timeout;
- Save round-trip: pending stays pending, tick unchanged; old saves readable; v+1 compatible;
- Performance: 10k groups + 10 pending, resolution exhibits no O(10k) scan; 0 new allocations per step;
- Full gates / determinism.

### 5.6 Risks

- Save v+1 and old-save migration; `RegisterGroup` visibility side effects must defer until resolution, never entering grid/celestial early;
- `CombatManager` may immediately use the group for guidance/collision right after birth — it is invisible while pending, so verify callers do not assume "registered = visible";
- Ordering and ID allocation for multiple pending from same source/tick; determinism;
- Unrelated to multi-group staging (staging = `Continuation`, enters world immediately, skips pending).

---

## 6. Original User Instructions

> 1. Right now our staging cannot even do a Korolev Cross, which is clearly unreasonable. I want to improve the staging mechanism so a single staging event can jettison multiple Groups at once. At the same time, our designer needs radial mounting capability. 2. We are still single-planetary-system, with no way to exit or enter a planetary system, and no navigation from one planetary system to another. Maybe we haven't even built interplanetary space (orbiting the star). We need to complete these. The above is only a plan; I am revoking your permission to modify code for now.
