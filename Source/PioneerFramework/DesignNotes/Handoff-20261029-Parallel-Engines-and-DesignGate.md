> [English Translation](#english-translation)

# 交接 2026-10-29：火箭组装器 = 并联 1–7 + 引擎必须在级末端 + 顺序可调 ＋ 罐/引擎圆柱化（未提交）

> 前件 = `Handoff-20261028-ControlLayer-Convergence-PlannerFacade.md`（§9 组装器线：第一刀 → 接发射 → 分级/加注 → 纯零件无图发射 → 气动/轴改）。
> 本件 = **同一天两批**：§2–§9 = 并联/设计门/顺序（部署 `C1C596B6…`）；**§10 = 工质罐与引擎圆柱化（当前部署 `3A9761C6…`）**。
> 跨会话现场以本件 + git 为准。

## 1. 现状（部署口径先给）

- **已部署 `3A9761C6…`（2,362,880 B）**；仓库 `1.7/Assemblies/PioneerFrameworkLite.dll` = 游戏目录**同哈希**。
  （§3 并联那批是 `C1C596B6…`／2,362,368 B；再上一件是 10-28 夜里的 `4B82200D…` 那一串，见前件 §9.7–9.12）
- 工作区仍未提交（用户自己掌握提交时机；本批全部落在这批未提交改动之上）。
- 编译 **0 error / 209 warning（= 基线）**；确定性双构建同字节 `3A9761C6…`。
- 纯数学 **849/849**；全量游戏套件 **970 / 972**（2 条红是**既有**的、不属本批，§6 给证据）。
- 组装器/装配/碰撞模块 **71/71**（§4 的并联 40 条 + 装配/碰撞 31 条）。

## 2. 用户令（本批）

1. "让玩家在添加部件时可以选择并联多少台（目前先放 1-7 台）"
2. "并联的部件按照推力对称的方式放置（幸运的是 1-7 的对称放置我们都有简洁的答案）"
3. "火箭发动机只能放在它那级的末端，否则拒绝设计通过"
4. "让选中部件的顺序可以前后移动"

## 3. 落成

### 3.1 并联（数据 + 布局 + 件数口径）

- `DesignPartSpec.parallelCount`（1…7，`Scribe` 默认 1 ⇒ **老存档/老设计逐位零变化**）。
- **`GroundAssembly/ParallelLayout.cs`（新，纯核）**：一个轴向站上 N 件绕主推轴（Z）在 X-Y 平面均匀分布。
  环半径 `R = w / (2·sin(π/k))`（w = 单件宽度 ⇒ **相邻两件恰好相切**），横向跨度 `2R + w`。
  **1…7 的简洁答案**：

  | N | 摆法 | R | 跨度 |
  |---|---|---|---|
  | 1 | 轴上 1 件 | 0 | w |
  | 2 | ±X（相切于轴） | 0.5w | 2w |
  | 3 | 环 120° | 0.577w | 2.155w |
  | 4 | 十字 90° | 0.707w | 2.414w |
  | 5 | 环 72° | 0.851w | 2.701w |
  | 6 | 六方 60° | w | 3w |
  | 7 | **中心 1 + 六环** | w | 3w |

  7 用"六方 + 中心"而不是七边形：半径小 13%、中心件与环件恰好相切、与"芯级 + 六台环绕"的火箭直觉一致。
  实现上**偶数环成对镜像生成**（后半环 = 前半环取反）⇒ Σoffset **逐位**为 0；奇数环解析均分（残差 ~1e-16）。
- `DesignPartAssembler`：`quantity` = **轴向站数**、`parallelCount` = 每站台数；同站共享 z、
  横向落在环上、**轴向只推进一次**；**整站原子**（`MaxTotalParts` 装不下这一站就整站不装 ⇒ 不会出现半个环/残余力矩）。
  `parallelCount = 1` ⇒ 偏移恒 0、代码路径与旧口径逐位一致。
- **件数口径唯一出处 `RocketDesignRules.PartCountOf` = 站数 × 并联台数**，所有数件的地方都改走它：
  推进聚合 `PartPropulsionResolver`、推力/TWR `RocketSchematicBuilder.ThrustN`、工时 `WorkFor`、
  活动级机/罐数、`RocketDesignSpec.IsValid`、`RocketLaunchConditions.SpecHasThrusters`。
  （这是本批最容易分叉的口径 ⇒ 单测按"×6"逐处断言）

### 3.2 引擎必须在级末端（设计门）

- `RocketDesignRules.EnginePlacementError(spec, offenders)`：按 spec 顺序（自上而下 = 上面级 → 主引擎）扫每一级，
  **本级出现主引擎之后不许再有本级非引擎件**；空串 = 通过，否则返回可直接展示的原因（级号/行号/件名 + 修法）。
- 接入两处门：`StartBuild`（造之前）与 `BeginLaunch`（**老档/已完工**兜底，提示"用「下一枚」改设计重建"）。
- 窗口：违规行**标红**、状态条红字（`ShortPlacementError`）、建造/发射按钮置灰 + tooltip 原话。
- 口径边界：只认 `category == "thruster"`；`rcs` 是姿态推力器，**不受限**（单测钉住）。
- 副作用（刻意的）：控制核心/罐/级间结构必须排在引擎**之前**——这就是为什么第 4 条"顺序可调"必须同批落地。

### 3.3 顺序可调

- `CompRocketAssembler.MovePart(index, delta)`：±1 格、夹到两端、返回是否真动；
  连带 `RemapParentIndices`（`parentIndex` 记的是 spec 下标 ⇒ 挪动后重映射；组装器自己不写，
  但 DMS:NF 的显式位姿设计会用，避免静默错位）。
- 窗口：行内 **`↑`/`↓`**（上 = 靠机头、下 = 靠喷口）、**点件名选中**（高亮 + 左侧 Accent 条），
  移动后选中跟着走；表头改成两行（`N 行 / M 件` + 操作提示 ／ 加入级 + 反转），列表起点 y+26 → y+50。

### 3.4 窗口 / 侧视图

- 目录头加 **并联 1…7 选择器**；点 `+` = 加 **1 站 × N 台**（`AddPart(def, 1)` 用 `CurrentParallel`）；
  `+` 与选择器的 tooltip 写清"站 × 台 = 件"与 1–7 的摆法。
- 设计行显示 `×总件数〔N联〕`，行 tooltip 写"站数 × 台数 = 件数"、环半径/跨度、级号、选中提示。
- 侧视图：**一块 = 一个轴向站**；并联站把 N 件按 X 偏移横排、按 Y（深度）排序画 + 明暗渐变（看得见"不止一件"），
  标签写 `名字 ×N`；站跨度 = `2R + w`（`maxWidthM` 跟着变 ⇒ 自动缩放会缩小）。
- `SchematicPiece` 新增 `count / partWidthM / offsetX / offsetY`；`pieces` 语义 = **站**（`quantity` 展开，件数另计）。
  `parallelCount = 1` 时偏移表为 null、几何与旧口径逐位一致（4 条老判据原样通过）。

### 3.5 示范火箭（"示范火箭"按钮）

- 每级改成**先罐后引擎**（新判据）；一级 12 台改成**并联 6 × 2 站 = 12 台**
  （质量/推力/工时全不变，整箭短 30 m：原来 12 站串成 36 m 的引擎棒）。tooltip 同步。

## 4. 判据

| 口径 | 读数 |
|---|---|
| Debug 构建 | 0 error / **209 warning**（= 基线） |
| `RocketAssembler*`（老 23 + 新 17） | **40 / 40** |
| 组装器相关四模块（+DesignPartAssembler/PayloadBay/PartPropulsionResolver） | **58 / 58** |
| 全量游戏套件 | **968 / 970**（2 条既有红，§6） |
| 确定性双构建 | `C1C596B6…`（同字节） |
| 交付件 / 部署 | 仓库 = 游戏目录 `C1C596B6…`（2,362,368 B） |

新增 `Source/PioneerFramework.Tests/RocketAssemblerParallelTests.cs`（**17 条**）：
1–7 横向偏移和为零 · 相邻恰好相切 · 台数夹取 · 同站同 z 且轴向只推进一次 · `parallel=1` 逐位等于旧口径 ·
站数×台数（质量/推力/燃料/工时/机罐数）· **对称并联的引擎合力矩为 0**（`SpaceEntity.GetEngineTorqueAboutCom`）
+ **反证**（两根都放 +X 时力矩必须明显非零）· 引擎门（违规拒 / 移序后放行 / 逐级口径 / RCS 豁免）·
并联是合并键 · `MovePart` 夹取与 `parentIndex` 重映射。

## 5. 顺带修的（同文件，单独回退时注意）

- **4 条 y→z 陈旧判据**（2026-10-28 §9.9 轴改的遗留；那天没跑全量所以一直没暴露）：
  `DesignPartAssemblerTests`（堆叠位置 / `boundsSizeShip` 轴序 / 256 上限的 z 判据）与
  `PayloadBayDataTests.BuildParts_WithoutCabin_StartsAtOrigin`。**判据没软化**，只是期望轴从 Y 改成 Z。
- `RocketAssemblerTests` 里 5 条测试的**建件顺序**改成"罐/控制核心在前、引擎在后"（新判据要求的合法顺序），
  断言的东西没变（缺罐 / 缺引擎 / 缺控制核心 / 活动级 / 建造中禁改 / 发射需 Complete）。
- 设计清单表头一行 → 两行（多占 24 px）。

## 6. 已知红（不是本批）

全量游戏套件 2 条红，**都不在本批改动的文件里**（`git status` 可证），来自 10-28 之前未收口的批次：

1. `LaunchTargetingTests.ForBody_EarthLike_MatchesLegacyShape`（期望 20000、实得 1000）——
   测试文件与 `Launch/LaunchSite.cs` 都还是 **未跟踪新件**（上一批进行中的工作）。
2. `SpaceAiPlanetImpactTests.PlanetImpact_UsesMissileExplosionOnlyForRegisteredMissiles` ——
   `SpaceAI/Runtime/SpaceAiManager.cs` 是上一批的未提交改动；本批未碰 SpaceAI。

⇒ 这也是"全量 11 步 `test-all`"当前不可能全绿的原因（第 3 步会红）；本批按**小闸门协议**只跑了
模块测试 + 确定性 + 交付件（外加手跑一次全量游戏套件以确认没连带）。

## 7. 未验证

- **游戏内目视没做**：并联环的观感、`↑/↓` 手感、红行/置灰、示范火箭（6×2 并联版）首飞。
- 侧视图对 3/4/5 件的遮挡只有"按 Y 排序 + 明暗"这一个近似（几何本身是对的）。
- 全船 256 件上限：**整站原子**（不会半个环），但示意图按全量画 ⇒ 超限时显示与实际有差（既有口径）。
- 并联 6 环的引擎圈（跨度 6 m）比 4 m 宽的 400 t 罐宽 1 m——这是"裙边"，不是 bug（环半径只按件宽算）。

## 8. 回退路径

- 整批：删 3 个新文件（`ParallelLayout.cs` / `RocketDesignRules.cs` / `RocketAssemblerParallelTests.cs`）
  + 还原 8 个改动文件；`parallelCount` 字段留着也无害（默认 1 = 旧行为）。
- 只要并联、不要引擎门：删 `StartBuild`/`BeginLaunch` 里各一行 `engineError` 判断 + 窗口两处置灰。
- 只要引擎门/移序、不要并联：让 `ParallelLayout.Clamp` 恒返回 1（一行），其余自动退化为单件。
- ⚠ **不要整文件 `git checkout`**：这些文件自 10-28 起都带着控制层/组装器那几批未提交改动。

## 9. 下一步候选

1. **游戏内目视本批 + 首飞**（用户点一次就够：并联 6 → 加 2 站 → 罐/控制在前 → 建 → 发）。
2. 并联的**行内改台数**（现在要删了重加）。
3. 环半径按**本级/罐宽**对齐（可选：让引擎圈不超过箭体）。
4. 回到 10-28 的队列：载荷初装 / 台架 / 存档往返；MJ 对标清单在 `AgentMemory/mj-capability-map.md`。

## 10. 工质罐和引擎改圆柱（同日第二批，当前部署 `3A9761C6…`）

**用户令**："现在就是把工质罐和引擎都改为圆柱了"。

两条线：① 目录件标圆柱（数据）；② **圆柱的轴向约定本来就是 10-28 轴改前的遗留（体 Y）**，必须先掰正。

### 10.1 轴向约定 Y → Z（真正的坑，先判后修）

- `InertiaTensor` / `PartShapeMeshes` / `CombatManager.CapsuleSegment` 三处的"圆柱轴"**原来都是体 Y** ——
  那是 2026-10-28 之前"零件沿 −Y 堆"的时代定的。轴改到 −Z 之后没人碰过圆柱（生产零使用），所以一直没暴露。
- **照原样标圆柱会错的**：罐的 `boundsSizeShip` 是 (4,4,40)（长度在 Z），按"轴 = Y"渲染 ⇒ 直径映射到 X、
  "高"取 Y=4 ⇒ 画出来是**躺倒压扁的椭圆饼**；惯量同样落在错误的轴上；碰撞胶囊也沿 Y。
- 改法：三处统一 **轴 = 体 Z**（直径取 X、高取 Z）。渲染网格按"轴 = Y 生成 + 绕 X 转 +90° 搬运"实现
  （用旋转而不是重排分量 ⇒ 绕序/法线/三角形索引都不用动）；碰撞胶囊：半径 = min(half.x, half.y)、
  半长 = half.z − r。
- 受影响的旧判据（**独立重算后更新，不是拟合**）：
  · `InertiaTensorTests.Cylinder_And_Sphere_MatchAnalytic`（轴向从 Iyy 挪到 Izz）；
  · `DebugShipParts` 第三件尺寸 `(3,6,0) → (3,3,6)`；
  · 两条硬编码特征值：先用 numpy 复现**旧值**（`583298.47570393 / 528211.97490608 / 77659.54938999` 逐位重现
    ⇒ 模型对），再取新值 `583785.24444996 / 528200.12158937 / 77184.63396067`；
    绕原点对角 `(524645.83333333, 598245.83333333, 95558.33333333)`；体轴 `(516765.83333333, 583645.83333333, 88758.33333333)`。
- 新增纯判据 `Cylinder_DiameterTakesX_HeightTakesZ`（Z 拉长 ⇒ 径向变大、绕 Z 的轴向惯量不变）。
- `DebugShipSpawner` 的 B3b 样本同步：bounds `(3,6,3)→(3,3,6)`、`dims (3,6,0)→(3,0,6)`、注释改成"轴 = Z"。

### 10.2 目录（数据）

- `ShipParts.xml`：`Thruster_Debug` / `Tank_Debug` / `RcsThruster_Debug` / `RcsTank_Debug` /
  `Thruster_Electric_Debug` → `<shape>Cylinder</shape>`。
- `ShipParts_Realistic.xml`：4 台引擎（Lifter_Small/Heavy、Upper_Hydrolox、Sustainer_Hydrolox）+
  4 个工质箱（Kerolox_Heavy/Medium、Hydrolox_Centaur、Xenon_Small）→ `<shape>Cylinder</shape>`。
- 口径：**直径 = boundsX**（这些件 `boundsX == boundsZ` ⇒ 真圆截面）、**高 = 堆叠长度**；
  其它类别（stage/reactor/battery/radiator/cargo/weapon/control/payload-bay）保持 Box。
- 装配器本来就 `def.shape → part.shape` ⇒ 惯量/渲染/碰撞自动跟上，**装配器侧零改动**。

### 10.3 侧视图

- `SchematicPiece.shape` 透传目录形状；圆柱件画**中间直筒 + 上下椭圆穹顶**
  （各 5 条横带，半宽 = half·√(1−(1−u)²)），不再叠矩形描边；并联站照旧按 X 偏移 + Y 深度排序。
- 纯观感，不进任何判据（几何/质量仍走目录与装配器）。

### 10.4 判据

| 口径 | 读数 |
|---|---|
| Debug 构建 | 0 error / **209 warning**（= 基线） |
| 纯数学 | **849 / 849**（+1 条圆柱轴向） |
| 全量游戏套件 | **970 / 972**（2 条既有红，§6） |
| 组装器/装配/碰撞模块 | **71 / 71**（+2 条 shape 透传：装配器抄到 part、侧视图带上形状） |
| Def 校验 | `validate_config.py` OK（143 defs）· `check-def-fields.ps1` OK |
| 确定性 / 交付件 / 部署 | `3A9761C6…`（2,362,880 B），仓库 = 游戏目录 |

⚠ **游戏内未目视**：圆柱网格朝向（绕 X 转过来的，headless 测不到）、侧视图圆头观感、圆柱件的碰撞手感。
（数学侧已由两条纯判据钉住轴向：解析值对、Z 拉长的单调性对。）

**回退**：三处轴向改回 Y + 删 XML 里 13 行 `<shape>` + 判据回旧值。只想退"圆柱化"而保留 Z 轴向也安全
（Box 件不读圆柱分支）。⚠ 同样不要整文件 checkout。

---

## English Translation

# Handoff 2026-10-29: Rocket Assembler = Parallel 1–7 + Engines Must End Stage + Reorderable + Tank/Engine Cylinderization (Uncommitted)

> Previous doc = `Handoff-20261028-ControlLayer-Convergence-PlannerFacade.md` (§9 assembler track: cut 1 → launch wired → staging/fueling → pure-part mapless launch → aero/axis change).
> This doc = **two batches on the same day**: §2–§9 = parallel/design gate/reorder (deployed `C1C596B6…`); **§10 = propellant tanks & engines cylinderized (currently deployed `3A9761C6…`)**.
> Cross-session live state follows this doc + git.

## 1. Current State (Deployment Basis First)

- **Deployed `3A9761C6…` (2,362,880 B)**; repo `1.7/Assemblies/PioneerFrameworkLite.dll` = game dir **same hash**.
  (§3 parallel batch was `C1C596B6…` / 2,362,368 B; prior was the 10-28 night `4B82200D…` series, see previous doc §9.7–9.12)
- Workspace still uncommitted (user controls commit timing; this batch sits entirely on top of those uncommitted changes).
- Build **0 error / 209 warning (= baseline)**; deterministic dual-build same bytes `3A9761C6…`.
- Pure math **849/849**; full game suite **970 / 972** (2 reds are **pre-existing**, not this batch, evidence in §6).
- Assembler/assembly/collision modules **71/71** (§4 parallel 40 + assembly/collision 31).

## 2. User Directives (This Batch)

1. "Let players choose how many parts to mount in parallel when adding (1–7 for now)"
2. "Place parallel parts symmetrically by thrust (luckily 1–7 all have clean symmetric answers)"
3. "Rocket engines can only sit at the end of their stage; reject the design otherwise"
4. "Let the order of selected parts be movable forward/backward"

## 3. Landed

### 3.1 Parallel Mounting (Data + Layout + Part Count Basis)

- `DesignPartSpec.parallelCount` (1…7, `Scribe` default 1 ⇒ **old saves/designs bit-identical**).
- **`GroundAssembly/ParallelLayout.cs` (new, pure core)**: distributes N parts uniformly in the X-Y plane around the main thrust axis (Z) at one axial station.
  Ring radius `R = w / (2·sin(π/k))` (w = single part width ⇒ **adjacent parts exactly tangent**), lateral span `2R + w`.
  **Clean answers for 1…7**:

  | N | Arrangement | R | Span |
  |---|---|---|---|
  | 1 | 1 on axis | 0 | w |
  | 2 | ±X (tangent at axis) | 0.5w | 2w |
  | 3 | ring 120° | 0.577w | 2.155w |
  | 4 | cross 90° | 0.707w | 2.414w |
  | 5 | ring 72° | 0.851w | 2.701w |
  | 6 | hex 60° | w | 3w |
  | 7 | **center 1 + hex ring 6** | w | 3w |

  7 uses "hex + center" instead of heptagon: 13% smaller radius, center part exactly tangent to ring parts, matches "core + 6 boosters" rocket intuition.
  Implementation generates **even rings as mirrored pairs** (back half = negated front half) ⇒ Σoffset **bit-exact** 0; odd rings analytically spaced (residual ~1e-16).
- `DesignPartAssembler`: `quantity` = **axial stations**, `parallelCount` = units per station; same station shares z,
  spreads laterally on ring, **advances z only once**; **whole-station atomic** (if `MaxTotalParts` can't fit the station, skip the whole station ⇒ never a half ring or residual torque).
  `parallelCount = 1` ⇒ offset always 0, code path bit-identical to old basis.
- **Sole part-count authority `RocketDesignRules.PartCountOf` = stations × parallel units**, all counters switched to it:
  propulsion aggregation `PartPropulsionResolver`, thrust/TWR `RocketSchematicBuilder.ThrustN`, work `WorkFor`,
  active-stage engine/tank counts, `RocketDesignSpec.IsValid`, `RocketLaunchConditions.SpecHasThrusters`.
  (Most fork-prone basis in this batch ⇒ unit tests assert "×6" everywhere.)

### 3.2 Engines Must End Their Stage (Design Gate)

- `RocketDesignRules.EnginePlacementError(spec, offenders)`: scans each stage in spec order (top-to-bottom = upper stage → main engine),
  **once a main engine appears in a stage, no non-engine part of that stage may follow it**; empty string = pass, else returns display-ready reason (stage/row/part + fix).
- Wired into both gates: `StartBuild` (before building) and `BeginLaunch` (**old save/Completed** fallback, prompts "用「下一枚」改设计重建").
- Window: violating rows **highlighted red**, status bar red (`ShortPlacementError`), build/launch buttons disabled + tooltip with exact message.
- Scope boundary: checks only `category == "thruster"`; `rcs` is attitude thruster, **exempt** (pinned by unit test).
- Intentional side effect: control core/tanks/interstage must precede engines — why directive 4 ("reorderable") had to land in the same batch.

### 3.3 Reorderable Parts

- `CompRocketAssembler.MovePart(index, delta)`: ±1 slot, clamped to ends, returns whether it actually moved;
  includes `RemapParentIndices` (`parentIndex` stores spec index ⇒ remap after move; assembler itself doesn't write it,
  but DMS:NF explicit-pose designs use it, avoiding silent misalignment).
- Window: inline **`↑`/`↓`** (up = toward nose, down = toward nozzle), **click name to select** (highlight + left Accent bar),
  selection follows moved row; header changed to 2 lines (`N 行 / M 件` + hint / join-stage + reverse), list start y+26 → y+50.

### 3.4 Window / Side View

- Catalog header adds **parallel 1…7 selector**; clicking `+` adds **1 station × N units** (`AddPart(def, 1)` using `CurrentParallel`);
  tooltips on `+` and selector explain "station × units = parts" and 1–7 layouts.
- Design row displays `×total〔N联〕`; row tooltip shows "stations × units = parts", ring radius/span, stage ID, selection hint.
- Side view: **1 block = 1 axial station**; parallel station draws N parts offset horizontally in X, sorted by Y (depth) with shading gradient (visibly "more than one"),
  label prints `name ×N`; station span = `2R + w` (`maxWidthM` updates ⇒ auto-scale zooms out).
- `SchematicPiece` adds `count / partWidthM / offsetX / offsetY`; `pieces` semantics = **stations** (`quantity` expanded, part count separate).
  When `parallelCount = 1`, offset table is null and geometry is bit-identical to old basis (all 4 old criteria pass untouched).

### 3.5 Demo Rocket ("示范火箭" button)

- Every stage reordered to **tanks before engines** (new rule); stage 1's 12 engines switched to **parallel 6 × 2 stations = 12**
  (mass/thrust/work all unchanged, whole rocket 30 m shorter: previously 12 stations formed a 36 m engine stick). Tooltip synced.

## 4. Criteria

| Basis | Reading |
|---|---|
| Debug build | 0 error / **209 warning** (= baseline) |
| `RocketAssembler*` (23 old + 17 new) | **40 / 40** |
| 4 assembler-related modules (+DesignPartAssembler/PayloadBay/PartPropulsionResolver) | **58 / 58** |
| Full game suite | **968 / 970** (2 pre-existing reds, §6) |
| Deterministic dual-build | `C1C596B6…` (same bytes) |
| Deliverable / deploy | repo = game dir `C1C596B6…` (2,362,368 B) |

Added `Source/PioneerFramework.Tests/RocketAssemblerParallelTests.cs` (**17 tests**):
1–7 lateral offset sum zero · adjacent exactly tangent · unit count clamping · same station same z & z advances once · `parallel=1` bit-identical to old basis ·
stations×units (mass/thrust/fuel/work/engine-tank counts) · **net torque of symmetric parallel engines is 0** (`SpaceEntity.GetEngineTorqueAboutCom`)
+ **counter-proof** (both placed at +X must give clearly non-zero torque) · engine gate (violation rejected / passes after reorder / per-stage basis / RCS exempt) ·
parallel is a merge key · `MovePart` clamping & `parentIndex` remapping.

## 5. Fixed in Passing (Same Files, Note If Reverting Individually)

- **4 stale y→z criteria** (leftover from 2026-10-28 §9.9 axis change; full suite wasn't run that day so stayed hidden):
  `DesignPartAssemblerTests` (stack pos / `boundsSizeShip` axis order / 256-cap z check) and
  `PayloadBayDataTests.BuildParts_WithoutCabin_StartsAtOrigin`. **Criteria not softened**, only expected axis changed Y → Z.
- 5 tests in `RocketAssemblerTests` had **build order** updated to "tank/control core first, engine last" (valid order under new rule);
  assertions unchanged (missing tank / missing engine / missing control core / active stage / locked during build / launch requires Complete).
- Design list header 1 line → 2 lines (+24 px).

## 6. Known Reds (Not This Batch)

The 2 reds in full game suite **are neither in files modified by this batch** (`git status` confirms), coming from pre-10-28 unclosed batches:

1. `LaunchTargetingTests.ForBody_EarthLike_MatchesLegacyShape` (expected 20000, got 1000) —
   both test file and `Launch/LaunchSite.cs` are still **untracked new files** (previous in-progress work).
2. `SpaceAiPlanetImpactTests.PlanetImpact_UsesMissileExplosionOnlyForRegisteredMissiles` —
   `SpaceAI/Runtime/SpaceAiManager.cs` is uncommitted edit from previous batch; this batch didn't touch SpaceAI.

⇒ This is why "full 11-step `test-all`" cannot currently go all green (step 3 goes red); this batch followed the **mini-gate protocol**, running
module tests + determinism + deliverable (plus one manual full game suite run to confirm no collateral damage).

## 7. Unverified

- **No in-game visual check**: parallel ring look, `↑/↓` feel, red rows/disabled buttons, demo rocket (6×2 parallel) maiden flight.
- Side-view occlusion for 3/4/5 units only uses "sort by Y + shading" approximation (geometry itself is exact).
- Ship-wide 256-part cap: **whole-station atomic** (no half rings), but schematic draws full count ⇒ display diverges from actual if over cap (existing behavior).
- Parallel 6-ring engine skirt (span 6 m) is 1 m wider than the 4 m 400 t tank — that's a "skirt", not a bug (ring radius uses part width only).

## 8. Rollback Path

- Whole batch: delete 3 new files (`ParallelLayout.cs` / `RocketDesignRules.cs` / `RocketAssemblerParallelTests.cs`)
  + revert 8 modified files; keeping `parallelCount` field is harmless (default 1 = old behavior).
- Keep parallel, drop engine gate: delete 1 `engineError` check each in `StartBuild`/`BeginLaunch` + 2 window disables.
- Keep engine gate/reorder, drop parallel: make `ParallelLayout.Clamp` always return 1 (1 line), rest auto-degrades to single part.
- ⚠ **Do not full-file `git checkout`**: these files carry uncommitted control-layer/assembler changes since 10-28.

## 9. Next Candidates

1. **In-game visual check + maiden flight** (one user click: parallel 6 → add 2 stations → tank/control first → build → launch).
2. **Inline unit count edit** for parallel rows (currently must delete & re-add).
3. Align ring radius to **stage/tank width** (optional: keep engine ring inside fuselage).
4. Return to 10-28 queue: payload initial fill / bench / save roundtrip; MJ parity list in `AgentMemory/mj-capability-map.md`.

## 10. Propellant Tanks & Engines Cylinderized (Same Day Batch 2, Currently Deployed `3A9761C6…`)

**User directive**: "now turn both propellant tanks and engines into cylinders."

Two tracks: ① mark catalog items Cylinder (data); ② **cylinder axis convention was still leftover from before the 10-28 axis change (body Y)** — had to fix it first.

### 10.1 Axis Convention Y → Z (Real Pitfall, Diagnosed Before Fixing)

- The "cylinder axis" in `InertiaTensor` / `PartShapeMeshes` / `CombatManager.CapsuleSegment` **was all body Y** —
  set in the pre-2026-10-28 "parts stack along −Y" era. Nobody touched cylinders after switching to −Z (zero production use), so it stayed hidden.
- **Labeling Cylinder as-is would have been wrong**: tank `boundsSizeShip` is (4,4,40) (length on Z); rendering with "axis = Y" ⇒ diameter maps to X,
  "height" takes Y=4 ⇒ draws a **squashed sideways oval pancake**; inertia lands on the wrong axis too; collision capsule runs along Y.
- Fix: unify all 3 to **axis = body Z** (diameter takes X, height takes Z). Render mesh implements "generate axis = Y + rotate +90° around X"
  (rotate instead of swizzling components ⇒ winding/normals/triangle indices untouched); collision capsule: radius = min(half.x, half.y),
  half-length = half.z − r.
- Affected old criteria (**updated from independent recomputation, not fitted**):
  · `InertiaTensorTests.Cylinder_And_Sphere_MatchAnalytic` (axis moved from Iyy to Izz);
  · `DebugShipParts` 3rd part dims `(3,6,0) → (3,3,6)`;
  · two hardcoded eigenvalues: first reproduced **old values** in numpy (`583298.47570393 / 528211.97490608 / 77659.54938999` bit-exact
    ⇒ model confirmed), then took new values `583785.24444996 / 528200.12158937 / 77184.63396067`;
    about-origin diagonal `(524645.83333333, 598245.83333333, 95558.33333333)`; body axes `(516765.83333333, 583645.83333333, 88758.33333333)`.
- Added pure criterion `Cylinder_DiameterTakesX_HeightTakesZ` (stretching Z ⇒ radial inertia grows, axial inertia about Z unchanged).
- `DebugShipSpawner` B3b sample synced: bounds `(3,6,3)→(3,3,6)`, `dims (3,6,0)→(3,0,6)`, comment updated to "轴 = Z".

### 10.2 Catalog (Data)

- `ShipParts.xml`: `Thruster_Debug` / `Tank_Debug` / `RcsThruster_Debug` / `RcsTank_Debug` /
  `Thruster_Electric_Debug` → `<shape>Cylinder</shape>`.
- `ShipParts_Realistic.xml`: 4 engines (Lifter_Small/Heavy, Upper_Hydrolox, Sustainer_Hydrolox) +
  4 tanks (Kerolox_Heavy/Medium, Hydrolox_Centaur, Xenon_Small) → `<shape>Cylinder</shape>`.
- Basis: **diameter = boundsX** (these parts have `boundsX == boundsZ` ⇒ true circular cross-section), **height = stack length**;
  other categories (stage/reactor/battery/radiator/cargo/weapon/control/payload-bay) stay Box.
- Assembler already copies `def.shape → part.shape` ⇒ inertia/render/collision auto-follow, **zero assembler changes**.

### 10.3 Side View

- `SchematicPiece.shape` passes through catalog shape; cylinder parts draw **straight barrel + top/bottom elliptic domes**
  (5 horizontal bands each, half-width = half·√(1−(1−u)²)), no longer overlaying rectangular outline; parallel stations still offset in X + sorted by Y depth.
- Purely visual, enters no criteria (geometry/mass stay in catalog & assembler).

### 10.4 Criteria

| Basis | Reading |
|---|---|
| Debug build | 0 error / **209 warning** (= baseline) |
| Pure math | **849 / 849** (+1 cylinder axis) |
| Full game suite | **970 / 972** (2 pre-existing reds, §6) |
| Assembler/assembly/collision modules | **71 / 71** (+2 shape passthrough: assembler copies to part, side view carries shape) |
| Def check | `validate_config.py` OK (143 defs) · `check-def-fields.ps1` OK |
| Determinism / deliverable / deploy | `3A9761C6…` (2,362,880 B), repo = game dir |

⚠ **Not visually checked in-game**: cylinder mesh orientation (rotated around X, untestable headless), side-view dome look, cylinder collision feel.
(Math side pinned by two pure criteria: analytic values match, Z-stretch monotonicity matches.)

**Rollback**: revert 3 axis sites to Y + delete 13 `<shape>` lines in XML + revert criteria to old values. Keeping Z axis while reverting only "cylinderization" is also safe
(Box parts don't read cylinder branch). ⚠ Same rule: no full-file checkout.
