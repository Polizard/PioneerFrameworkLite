> [English Translation](#english-translation)

# 航天器管理界面规划（Brainstorm 草稿）

> 状态：Brainstorm 中，待用户补充关键决策
> 本文档不是最终实施计划；最终计划将在问题确认后整理为正式 Markdown 计划案。

---

## 1. 背景与问题

当前“地面装配 / 发射”存在两条相互交错的链路：

1. **原版链路**
   - 火箭自带 `CompLaunchable_TransportPod`。
   - 点选火箭可直接走原版 TransportPod 发射到世界地格。
   - 与 PFL 的轨道实体、舱内口袋地图没有统一关联。

2. **PFL 链路**
   - 发射台负责总装状态机：设计 → 施工 → 完工。
   - 火箭/发射台都有各自 Gizmo。
   - 发射方式已开始统一到 `RocketLaunchManager` / `Dialog_RocketLaunch`，但仍偏“操作入口”，不是完整“航天器管理”。

**核心痛点：**

- 火箭 Gizmo 与发射台 Gizmo 任务边界不清晰。
- 原版发射与 PFL 入轨同时存在，缺少统一的产品化入口。
- “设计航天器”的 UI 仍缺失。
- 发射方式、发射轨迹、舱内地图类型等没有统一规划。
- 玩家无法从同一界面完成“设计 → 建造 → 装载 → 选择发射方式 → 发射”。

---

## 2. 目标

建立一个统一的“航天器管理界面”，作为地面航天器的总入口：

1. **设计航天器**
   - 选择型号/模板。
   - 配置 Part、载荷、框架尺寸。
   - 区分“航天舱室”与“普通运输仓”。
   - 决定是否生成/使用口袋地图。

2. **规划发射方式**
   - 原版 TransportPod 发射。
   - PFL 轨道入轨。
   - 两种方式的适用条件、校验、录入统一界面。

3. **规划发射轨迹**
   - PFL：目标轨道 / 入轨机动 / 后续转移规划。
   - 原版：世界地图目标地格 / 运输舱到达行为。

4. **整合入口**
   - 点选火箭：只保留“进入火箭舱内”以及真正进入口袋地图。
   - 点选发射台：打开“航天器管理”界面。
   - 其他管理动作收进管理界面，减少 Gizmo 泛滥。

---

## 3. 初步信息架构

### 3.1 建议的 UI 形态

优先考虑“发射台 Gizmo → 航天器管理窗口”，窗口内用标签页组织：

| 标签页 | 内容 |
|--------|------|
| 总览 | 当前航天器状态、设计摘要、建造进度、燃料/载荷/人员概况 |
| 设计 | 型号、Part、载荷、框架尺寸、舱室类型、是否生成舱内地图 |
| 施工 | 材料需求、施工进度、蓝图/框架状态 |
| 舱内 | 进入舱内地图、人员/建筑装载、舱内检查 |
| 发射 | 发射方式选择、条件校验、发射确认 |
| 轨迹 | PFL 轨道规划 / 原版目的地规划 |

### 3.2 备选形态

- **向导式流程**：设计 → 建造 → 装载 → 发射，逐步引导。
- **单一窗口 + 分区**：不做标签页，所有信息一屏展示，适合首发可用即可。

---

## 4. 核心数据模型设想

引入一个“航天器”聚合对象（暂名 `Spacecraft` / `RocketProject`），统合：

- `RocketDesignSpec`：设计数据。
- 建造状态：蓝图 / 框架 / 已完工。
- 发射方式：`RocketLaunchMode`。
- 发射轨迹配置：PFL 轨道参数 / 原版世界目标。
- 关联地面火箭 Building / 发射台 / 舱内口袋地图。
- 燃料、载荷、人员、检修口等信息。

这样 Gizmo 不再分散管理状态，而是都读取/写入同一个航天器对象。

---

## 5. 与现有系统的衔接

| 现有对象 | 未来角色 |
|----------|----------|
| `CompAssemblyPad` | 发射台状态机，持有当前航天器项目 |
| `CompRocketPocketMap` | 火箭舱内地图入口 |
| `RocketLaunchManager` | 统一发射调度，被管理界面调用 |
| `Dialog_RocketLaunch` | 可被“航天器管理 - 发射”页替代/合并 |
| `CompLaunchable` | 原版发射能力，作为“原版模式”的后端执行器 |
| `LaunchService` | PFL 入轨执行器 |

---

## 6. 需要用户确认的关键问题

### Q1. 管理界面的入口层级
- A. 只从“发射台 Gizmo”进入。
- B. 还可以从火箭 Gizmo 进入（但火箭只保留舱内入口）。
- C. 增加全局“航天器管理”主按钮/Architect 菜单。
- 推荐：A + 全局主按钮可选，避免火箭 Gizmo 复杂化。

### Q2. 管理范围
- A. 只管理“当前发射台上的这一艘航天器”。
- B. 管理“该发射台历史/所有航天器”。
- C. 管理“全殖民地所有航天器/在轨航天器”。
- 推荐：先做 A，预留 B/C 扩展。

### Q3. 设计 UI 的深度
- A. 参数表单：型号/Part/载荷/尺寸下拉 + 数字输入。
- B. 可视化网格：发射台/框架上拖拽布局。
- C. 两步走：先 A，后 B。
- 推荐：C。

### Q4. “航天舱室 / 普通运输仓”是否进入本期设计？
- A. 进入：在设计页选择类型，决定是否生成口袋地图。
- B. 暂缓：仍只记录为设计，本期继续自动生成舱内地图。
- 推荐：A 作为本期核心设计点，因为当前管理界面刚好需要统合这一点。

### Q5. 原版与 PFL 是否由“舱室类型”决定？
- A. 是：普通运输仓 → 只能原版；航天舱室 → PFL 入轨。
- B. 否：同一航天器可任选发射方式。
- C. 可配置：默认绑定，但允许 dev 覆盖。
- 推荐：A（更清晰），dev 保留强制切换。

### Q6. 原版发射的目的地如何规划？
- A. 在管理界面内选世界地格，然后交给原版 `CompLaunchable` 执行。
- B. 仍由原版世界目标选择器完成，管理界面只负责发起。
- 推荐：A 的第一版可简化成 B，后续增强为 A。

### Q7. PFL 发射轨迹规划首版范围
- A. 只选“目标轨道高度/近圆轨道”+自动圆轨化。
- B. 支持轨道面/倾角/远地点等参数。
- C. 接入完整机动规划（Lambert/交会/转移）。
- 推荐：A 作为首发，B/C 后续。

### Q8. “进入火箭舱内”的具体含义
- A. 直接切换相机到舱内地图。
- B. 选中 pawn 后执行“登船”，pawns 真正移动到舱内地图。
- C. 需要建立登船口/门，pawn 通过 Job 走进舱内。
- 推荐：B 作为首发，C 后续；用户已提到“pawn 真的从该入口进入”，所以至少 B。

### Q9. 如何让 pawn 真的进入？
- 是“选中多个 pawn → 点击进入 → 传送到舱内出生点”。
- 还是“点击火箭 → 自动把该火箭附近的 pawn 装入”？
- 还是“需要站在火箭入口格，点击进入”？
- 需要用户指定。

### Q10. 原版 Gizmo 的裁剪范围
- 除了火箭“进入舱内”外，是否连“装载/卸载殖民者”“发射…”“强制发射”等也全部移入管理界面？
- 推荐：是，火箭 Gizmo 只保留“进入舱内”；其他一律通过管理界面。

### Q11. 存档兼容
- 现有发射台/火箭/地图数据如何迁移到新“航天器”对象？
- 旧存档没有航天器对象时，是否自动从 `CompAssemblyPad` 升级？
- 推荐：提供兼容读取，旧存档按当前单航天器模型自动迁移。

### Q12. PFL 与 DMS:NF 内容层分工
- 正式型号、Part 定义、控制台/舱室建筑 Def 由 DMS:NF 提供；
- PFL 只做机制层、管理界面框架、通用操作。
- 请确认是否有其他内容层需要在本界面预留接入点。

---

## 7. 用户已确认的决策（截至当前）

1. 管理界面入口：只从发射台 Gizmo 进入。
2. 管理范围：只管理当前发射台上的这一艘航天器。
3. 设计 UI：两步走，先参数表单、后可视化布局。
4. 舱室类型本期进入设计页，并决定是否生成舱内口袋地图。
5. 舱室类型不直接决定发射方式，只做限制：
   - 普通运输仓：可 PFL 入轨，但无舱体/无口袋地图；原版着陆按原版运输仓处理。
   - 航天舱室：可原版、可 PFL；原版着陆后生成持久乘员舱 Building，并可重连口袋地图。
6. 原版目的地选择仍由原版世界目标选择器完成，管理界面只发起。
7. PFL 轨迹首版：只选目标高度/近圆轨道并自动圆轨化。
8. 进入舱内：采用原版 `MapPortal` / `Dialog_EnterPortal` 模式，pawn/物品经 Job 真正进入。
9. 舱内 5×5 地图固定一个出口格，火箭地面同一格作为入口；进出都走它。
10. 落地乘员舱被摧毁：物品/pawn 按 PortalContainerProxy/掉落方式转移到周边；在轨状态销毁或后续再定。
11. 火箭 Gizmo 只保留“进入火箭舱内”。
12. 不兼容旧存档；当前开发都在 PFL 内，解耦后续再做。

## 8. 尚待确认

### Q7 澄清：原版发射后的“乘员舱”是否仍属于同一航天器项目？

用户提到的“航天舱室使用原版发射、返回原版地图内地格、保留口袋地图”落地后：

- 会生成一个持久乘员舱 Building。
- 该 Building 是否仍可通过“航天器管理”界面继续管理？
- 由于当前管理入口限定为“发射台 Gizmo”，如果乘员舱降落到其他地图/地格，玩家如何再次打开管理？
  - A. 持久乘员舱自身提供“航天器管理”Gizmo。
  - B. 需要另一座发射台/着陆台在旁边才能管理。
  - C. 后续再引入全殖民地航天器列表，本期不管。
- 已着陆的乘员舱是否可以被再次发射（PFL 入轨）？

请确认后，我会输出正式《Spacecraft-Management-UI-Implementation-Plan.md》。

## 9. 下一步

1. 确认 Q7 及乘员舱后续管理入口。
2. 根据答案收敛设计范围。
3. 输出正式《Spacecraft-Management-UI-Implementation-Plan.md》，含：
   - 信息架构与界面草图流程
   - 数据模型与状态机
   - 原版/PFL 发射统一方案
   - 火箭/发射台 Gizmo 裁剪清单
   - 存档兼容与扩展点
   - 实现阶段拆分
   - 验收标准
4. 交由用户审批后再进入实现。

---

## English Translation

# Spacecraft Management UI Planning (Brainstorm Draft)

> Status: Brainstorming, awaiting key decisions from the user
> This document is not the final implementation plan; the final plan will be compiled into a formal Markdown plan once open questions are confirmed.

---

## 1. Background and Problems

Currently, "ground assembly / launch" has two intertwined pipelines:

1. **Vanilla Pipeline**
   - Rockets come with `CompLaunchable_TransportPod`.
   - Selecting a rocket allows launching directly to a world tile via vanilla TransportPod.
   - No unified association with PFL's orbital entities or interior pocket maps.

2. **PFL Pipeline**
   - The launch pad handles the assembly state machine: Design → Construction → Complete.
   - Both the rocket and the launch pad have their own Gizmos.
   - Launch modes have begun unifying under `RocketLaunchManager` / `Dialog_RocketLaunch`, but it is still oriented toward an "action entry point" rather than full "spacecraft management."

**Core Pain Points:**

- Unclear responsibility boundaries between rocket Gizmos and launch pad Gizmos.
- Vanilla launch and PFL orbital insertion coexist without a unified, productized entry point.
- UI for "designing a spacecraft" is still missing.
- Launch mode, launch trajectory, cabin map type, etc. lack unified planning.
- Players cannot complete "Design → Build → Load → Select Launch Mode → Launch" from a single interface.

---

## 2. Goals

Build a unified "Spacecraft Management UI" as the single entry point for ground spacecraft:

1. **Design Spacecraft**
   - Select model/template.
   - Configure Parts, payload, and frame size.
   - Distinguish between "Spacecraft Cabin" and "Standard Transport Pod."
   - Decide whether to generate/use a pocket map.

2. **Plan Launch Mode**
   - Vanilla TransportPod launch.
   - PFL orbital insertion.
   - Unified UI for preconditions, validation, and entry for both modes.

3. **Plan Launch Trajectory**
   - PFL: target orbit / insertion maneuver / subsequent transfer planning.
   - Vanilla: world map target tile / transport pod arrival behavior.

4. **Consolidate Entry Points**
   - Selecting the rocket: only keep "Enter Rocket Cabin" to actually enter the pocket map.
   - Selecting the launch pad: open the "Spacecraft Management" UI.
   - Move other management actions into the management UI to reduce Gizmo clutter.

---

## 3. Preliminary Information Architecture

### 3.1 Proposed UI Form

Prioritize "Launch Pad Gizmo → Spacecraft Management Window", organized with tabs inside the window:

| Tab | Content |
|-----|---------|
| Overview | Current spacecraft status, design summary, construction progress, fuel/payload/crew overview |
| Design | Model, Parts, payload, frame size, cabin type, whether to generate interior map |
| Construction | Material requirements, construction progress, blueprint/frame status |
| Cabin | Enter interior map, crew/building loading, interior inspection |
| Launch | Launch mode selection, precondition checks, launch confirmation |
| Trajectory | PFL orbital planning / vanilla destination planning |

### 3.2 Alternative Forms

- **Wizard-style flow**: Design → Build → Load → Launch, guiding step by step.
- **Single window + sections**: No tabs; display all information on one screen, suitable for an initial MVP.

---

## 4. Core Data Model Concept

Introduce a "spacecraft" aggregate object (tentatively named `Spacecraft` / `RocketProject`) to unify:

- `RocketDesignSpec`: design data.
- Construction status: blueprint / frame / complete.
- Launch mode: `RocketLaunchMode`.
- Launch trajectory config: PFL orbital parameters / vanilla world target.
- Linked ground rocket Building / launch pad / interior pocket map.
- Fuel, payload, crew, service hatch, and related info.

This way, Gizmos no longer manage fragmented state, and instead all read/write the same spacecraft object.

---

## 5. Integration with Existing Systems

| Existing Object | Future Role |
|-----------------|-------------|
| `CompAssemblyPad` | Launch pad state machine, holding the current spacecraft project |
| `CompRocketPocketMap` | Rocket interior map entry point |
| `RocketLaunchManager` | Unified launch dispatcher, invoked by the management UI |
| `Dialog_RocketLaunch` | Can be replaced/merged into "Spacecraft Management - Launch" tab |
| `CompLaunchable` | Vanilla launch capability, acting as the backend executor for "vanilla mode" |
| `LaunchService` | PFL orbital insertion executor |

---

## 6. Key Questions Requiring User Confirmation

### Q1. Entry point level for the management UI
- A. Enter only from the "Launch Pad Gizmo."
- B. Also allow entering from the rocket Gizmo (while keeping the rocket focused on cabin entry).
- C. Add a global "Spacecraft Management" main button / Architect menu entry.
- Recommendation: A + optional global main button, avoiding complication of rocket Gizmos.

### Q2. Management scope
- A. Manage only "the single spacecraft currently on this launch pad."
- B. Manage "all/historical spacecraft of this launch pad."
- C. Manage "all colony spacecraft / orbital spacecraft."
- Recommendation: Start with A, reserve extensibility for B/C.

### Q3. Depth of the Design UI
- A. Parameter form: model/Part/payload/size dropdowns + numeric inputs.
- B. Visual grid: drag-and-drop layout on the launch pad/frame.
- C. Two phases: A first, then B.
- Recommendation: C.

### Q4. Should "Spacecraft Cabin / Standard Transport Pod" enter this phase's design?
- A. Yes: select the type on the Design tab, determining whether to generate a pocket map.
- B. Defer: keep recording it only as design metadata; continue auto-generating interior maps for now.
- Recommendation: A as a core design point for this phase, since the management UI is the right place to unify this.

### Q5. Should cabin type determine vanilla vs. PFL?
- A. Yes: Standard Transport Pod → vanilla only; Spacecraft Cabin → PFL orbital insertion.
- B. No: the same spacecraft can choose either launch mode.
- C. Configurable: bound by default, but allow dev override.
- Recommendation: A (cleaner), keeping a forced switch for dev.

### Q6. How should the destination for vanilla launches be planned?
- A. Pick a world tile inside the management UI, then hand off to vanilla `CompLaunchable` for execution.
- B. Still handled by the vanilla world target selector; the management UI only initiates it.
- Recommendation: Simplify v1 of A to B, and enhance to A later.

### Q7. v1 scope for PFL launch trajectory planning
- A. Only select "target orbit altitude / near-circular orbit" + auto-circularize.
- B. Support orbital plane / inclination / apogee, etc.
- C. Integrate full maneuver planning (Lambert / rendezvous / transfer).
- Recommendation: A for initial release, B/C later.

### Q8. Concrete meaning of "Enter Rocket Cabin"
- A. Switch camera directly to the interior map.
- B. Select pawns and execute "Board", physically moving pawns into the interior map.
- C. Require building a boarding hatch/door so pawns walk inside via a Job.
- Recommendation: B for initial release, C later; the user already mentioned "pawns really enter through this entrance," so at least B.

### Q9. How do pawns physically enter?
- Is it "select multiple pawns → click Enter → teleport to interior spawn point"?
- Or "click rocket → automatically load pawns near that rocket"?
- Or "must stand on the rocket entrance cell and click Enter"?
- Needs user specification.

### Q10. Scope of trimming vanilla Gizmos
- Besides the rocket's "Enter Cabin," should "Load/Unload Colonists," "Launch...," "Force Launch," etc. also all move into the management UI?
- Recommendation: Yes; rocket Gizmos only keep "Enter Cabin"; everything else goes through the management UI.

### Q11. Save compatibility
- How should existing launch pad/rocket/map data migrate to the new "spacecraft" object?
- When an old save lacks a spacecraft object, should it auto-upgrade from `CompAssemblyPad`?
- Recommendation: Provide compatible loading, auto-migrating old saves under the current single-spacecraft model.

### Q12. Division between PFL and DMS:NF content layers
- Official models, Part definitions, and console/cabin building Defs are provided by DMS:NF;
- PFL only implements the mechanism layer, management UI framework, and generic operations.
- Please confirm whether any other content layers need reserved integration points in this UI.

---

## 7. User-Confirmed Decisions (So Far)

1. Management UI entry point: Launch Pad Gizmo only.
2. Management scope: only the single spacecraft currently on the launch pad.
3. Design UI: two phases — parameter form first, visual layout later.
4. Cabin type enters the Design tab this phase and determines whether to generate an interior pocket map.
5. Cabin type does not directly dictate launch mode, only imposes constraints:
   - Standard Transport Pod: can do PFL orbital insertion, but has no cabin body / no pocket map; vanilla landing behaves as a vanilla transport pod.
   - Spacecraft Cabin: can do vanilla or PFL; vanilla landing spawns a persistent crew cabin Building and reconnects the pocket map.
6. Vanilla destination selection remains handled by the vanilla world target selector; the management UI only initiates it.
7. PFL trajectory v1: target altitude / near-circular orbit only, with auto-circularization.
8. Entering the cabin: adopt vanilla `MapPortal` / `Dialog_EnterPortal` pattern; pawns/items genuinely enter via Jobs.
9. The 5×5 interior map has one fixed exit cell, and the same cell on the ground rocket serves as the entrance; both entry and exit use it.
10. Landed crew cabin destroyed: items/pawns transfer to the surrounding area via PortalContainerProxy/drop behavior; orbital destruction or later behavior TBD.
11. Rocket Gizmo only keeps "Enter Rocket Cabin."
12. No backward compatibility for old saves; current development is all inside PFL, decoupling will happen later.

## 8. Still Pending Confirmation

### Q7 Clarification: Does the landed "crew cabin" after a vanilla launch still belong to the same spacecraft project?

When a "Spacecraft Cabin uses vanilla launch, returns to a vanilla map tile, and retains its pocket map" after landing:

- A persistent crew cabin Building is spawned.
- Can that Building still be managed via the "Spacecraft Management" UI?
- Since the current management entry is limited to the "Launch Pad Gizmo," if the crew cabin lands on another map/tile, how does the player open management again?
  - A. The persistent crew cabin provides its own "Spacecraft Management" Gizmo.
  - B. Another launch pad / landing pad must be adjacent to manage it.
  - C. Introduce a colony-wide spacecraft list later; ignore for this phase.
- Can a landed crew cabin be launched again (PFL orbital insertion)?

Once confirmed, I will output the formal *Spacecraft-Management-UI-Implementation-Plan.md*.

## 9. Next Steps

1. Confirm Q7 and the post-landing management entry point for the crew cabin.
2. Converge design scope based on the answers.
3. Output the formal *Spacecraft-Management-UI-Implementation-Plan.md*, including:
   - Information architecture and UI wireframe flow
   - Data model and state machine
   - Unified vanilla/PFL launch plan
   - Rocket/launch pad Gizmo trimming checklist
   - Save compatibility and extension points
   - Implementation phase breakdown
   - Acceptance criteria
4. Submit to the user for approval before entering implementation.
