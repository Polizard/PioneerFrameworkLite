> [English Translation](#english-translation)

# 视觉与玩家交互阶段 · 现状与开工（2026-10-12）

> ⚠ **本件曾用名 `…-20261002.md` / `…-20261011.md`** —— 2026-10-12 随最近一次编辑改名（**活文档：文件名日期 = 最近一次编辑**，用户 2026-10-11 裁定）。
> 归档交接件里若还引用旧名，按日期找到本件即可；本件内容不因此改名而变动。

> **本件 = 本阶段的可执行开工清单**（现状快照 + 工作面 + 顺序）。
> **现场身份证与仪器教训仍以交接件为准**：`Source/PioneerFramework/DesignNotes/Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md`
> （§1 身份证 · §2 本轮做完的 · §2.6 仪器六坑 · §3 入口清单）。状态变了先改交接件顶部四节，再回改本件。
> 性质 = 计划稿：**默认不入库**（与仓库根 `Final-Plan-20260926.md` 同）；提交/推送时机由用户挑。
>
> **定性（2026-10-02 复核）**：承重结构已封顶；本阶段 = **把已经算对的链接上玩家的眼睛和手 + 还三笔硬账**。
> "视觉"是从零到一（认知层今天一格都没画），不是打磨既有画面；"细节"里混着正确性/性能的硬账，不是打磨。

---

## 0. 现状快照（开工前核对这些）

| 项 | 值 |
|---|---|
| 交付 DLL | `F668305E98BA6415…`（1,126,912 B · SDK 8.0.100）——交接件记"已部署、游戏目录哈希逐位一致" |
| 已建成（有判据背书） | 八批工序 + 引力场 A 批 + MJ 移植面（移植 **6248** / 纯 **220** / 集成 **123**）· 终端交会律（游戏内三条全过：地球低推 1975 m/4.63 · 月球 1997.5 m/4.885 · 高推 1969 m 走捷径）· **[V7] 能力面 + [V3] 认知层 + [E3]/[E5]/[E8] 电子战浅层全链收官** |
| 一键全测 | `00 验收` → 「★ 电子战系统·一键全测」五段 = **42 条 / 未过 0 / UNCHECKED 4 / 0 异常**（UNCHECKED = 三处存档往返 + 揭示窗口到期，手动登记） |
| 闸门 | `tools/test-all.ps1` **11 步全绿**：0 错 · 唯一警告 535 = 基线 · Def 校验 ok · 两次 Release 字节一致 · 交付 DLL 一致 |
| 还原点（当前态 = 回退到这） | `_backups/20261002-1534-EW-complete-handoff-F668305E98BA6415/` |
| 提交状态 | `master` = `fc3b70f`；EW/认知层整轮 **56 条未提交**（31 改 + 25 新增，2026-10-02 实测）⇒ **建议先落一次库再开新阶段** |

**开工第一条**：读交接件 §1 + 核游戏内 `[PFL] 构建自证`（MVID / 构建时间）——**别测错版本**。
**动手前**：照惯例先建新还原点 `_backups/<YYYYMMDD-HHMM>-<主题>-<交付DLL前8位>/`。

---

## 1. 缺口的三种性质（本阶段分工的依据）

| 性质 | 内容 | 组 |
|---|---|---|
| **玩家看不见**（从零到一） | 影子接触 · 假接触与识破标记 · 波束锥 · 干扰效果 | §2.B |
| **玩家碰不着**（功能没装门） | 开机 Gizmo · 波束三模式 UI · 诱饵生产端 · 建造入口待核 · 目标列表 Live/Shadow | §2.C |
| **账没还完**（正确性/性能） | 108 ms 停顿 · 交会总修缮 · 间歇性红用例 · E1 · 性能台账 | §2.D |

---

## 2. 工作面（A → D 为建议顺序）

### A. 先收账：判据自动化（纯台架，不占游戏轮，性价比最高）

- [ ] **4 条 UNCHECKED 转自动**：①②⑤的存档往返 ⇒ 脚本化 Scribe 往返断言；④的揭示窗口到期 ⇒ 等 5 步后读同一群的 S（料：`EwSystemAcceptanceRunner` / `SensorCognitionAcceptanceRunner`）
- [ ] **`[认知]` 读数接常规输出**：`PerfProbe` 已有认知层分段槽（`ExtraClockSensor`，"认知层"已进 `[步耗时]` 分段钟）⇒ 把"感知段墙钟"接进常规输出与停止判据
- [ ] **收共用件**：三份"造匿踪来袭体"小助手合一（`SwarmAttackPerfRunner.SpawnMissile` / `SensorCognitionAcceptanceRunner.SpawnTarget` / `SensorAmbushDemo.SpawnMissile`）

判据：一键全测 UNCHECKED **4 → 0**；闸门 11 步全绿不回退。

### B. 视觉：让认知层第一次可见（从零到一 · 四样）

> ▶ **详细方案已出（2026-10-02）：仓库根 `PFView-and-Visuals-Remediation-Plan-20261002.md`** —— 本组与 C 组的条目全部并入其批次表（V-0 地基 / V-1 PFView 结构 / V-2 世界层认知图层 / V-3 PFView 图层 / V-4 交互装门 / V-5 性能旧账）。用户已定：**视觉与 PFView UI = 首要工作**。下方表仍是缺口的原始出处。

设计稿 §11.9 早已点名"表现力全压在 UI 上"。今天世界视图只画"看得见的棋子"（S3a 准入），下面四样**一格都没有**：

| 可画的东西 | 现成的料 |
|---|---|
| **影子接触**（记忆中的目标 + 不确定度） | `Contact.positionSigma`（读时值）+ `ContactMemory.PhaseOf` |
| **假接触与识破标记** | `Contact.decoyId` / `isDecoy`（深层提示）+ 标记单调（去伪存真） |
| **波束锥** | `RadarCap.beamHalfAngleDeg/beamRangeMeters` + `RadarBoresight(physicsTick)` |
| **干扰效果**（"我在被干扰"） | `SensorManager` 里的 J_eff（可加读数）+ `JamStrength`/`JammingEnabled` |

纪律：绘制**一律读认知层**（`IsVisibleTo`/`PlayerCanSee` 统一准入）；真值只经 dev 开关 `DebugShowGroundTruth`（对照"认知层挡掉了什么"用）；新贴图先过 `tools/validate_config.py` 的 `KNOWN_BASE_TEX` 白名单。

### C. 交互：给玩家装门

> ▶ 详细方案见 `PFView-and-Visuals-Remediation-Plan-20261002.md` §3 V-4（含群级开关的两条落点比较与建议）。

| 缺口 | 现状 | 落点 |
|---|---|---|
| **雷达/干扰机开机** | `ActivePingEnabled`/`JammingEnabled` 是群级属性，**没有 Gizmo** | [E2]；照 `CompMapDesignator` 的 Gizmo 写法 |
| **波束三模式 + 手选方位/跟踪对象** | 组级状态齐（`RadarAim`/`RadarManualDir`/`RadarTrackGroupId`），**没有 UI** | 三模式 = 三按钮 + 一个方向/目标选择器 |
| **建筑建造入口** | 三 Def 有 `costList` + `Power` 分类；**全库 XML 无任何 `ResearchProjectDef`/`RecipeDef`**（2026-10-02 实测） | 先在游戏内确认可达性，再决定要不要研究前置——"玩家交互第一课" |
| **目标列表 Live/Shadow** | 已过滤到"看得见"（S3b），但**没有影子/假设的呈现** | `SensorManager.ContactPhaseOf` |
| **诱饵生产端** | 只有认知层 API（`InjectDecoy`）+ 演示按钮 | 决策/武器线：谁投、几发、成本；命中消耗（§6.3）与它同批（**用户裁定：暂不做**） |

判据（本组验收）：一次游戏轮里以上可操作项逐条用过 + B 组四样同框肉眼核对。

### D. 还账（正确性/性能——不属于"细节"，排期由用户定）

按 2026-10-01 清点（**动手前先核对对应台账的最新状态**）：

- **108 ms 主线程停顿**：未定案，头号嫌疑 = 日志同步写盘；已按用户意见挂起 ⇒ 仓库根 `Performance-Todo-MainThread-Stalls-20261001.md`（该 MD 不入库）
- **交会"总修缮"剩余四项**：小 Δv 失配 2.39× · 同轨"只肯抬轨" · 倾角差游戏内零覆盖 · **"一圈交会"未达成（5.41 周期）**
- **间歇性移植用例红** `ManeuversTests.Simple.DeltaVToEllipticizeTest`（≈2/10）· **E1 两个 Lambert 合并**（前置 = 250 用例 oracle 换 `DP5` 传播残差）
- **性能台账**：P26/P27/P28（燃烧执行器三笔）· 第 9 条 `TickDifferenceSync` · 第 17/18 条（制导控制律降频 / 目标选择降频）

### 门外（不在本阶段；别顺手做，等排期）

- 航天器管理界面 V4–V6（`ISpacecraftPage` 重构 / 指纹缓存 / PreOpen-PostClose——设计稿"待审批"）
- 地面建设与发射流程 LA 表尾项 · `DesignNotes/TODO.md` 老族（用前先判"是否已随后续批次完成"）
- 视野/电子战 [E9] 自航诱饵 · [E10] 定向能 EW
- **机制层仍为零**：研究 / 维修打捞 / 生命维持 / 经济 / 威胁生成（`IncidentDef`）——[V7]/[V3] 只把"检测 / 威胁感知 / 干扰 / 诱饵"从零变成有
- 发布工程：`About.xml` 只声明 Harmony（实际用了奥德赛的 `Orbit` biome / `canLaunchGravship`，依赖未声明）· 无 `Languages/` · 无 `LoadFolders.xml`

---

## 3. 红线（照旧，逐条都真踩过）

1. **别改判据去适应读数；读数先怀疑仪器**（交接件 §2.6 六条坑：读数直打 / DevMode 刷屏 / 时间函数读钟必须短路 / 纯测试关跨 collection 并行 / 场景系数判据自算 / 快照=清场口径）。
2. **报告首行写部署状态**：`tools/test-all.ps1` 只写仓库；游戏目录要 `tools/Deploy-LiteToGame.ps1`。
3. **每轮游戏至多一次运行请求**——把要读的合并进同一轮。
4. **提交/推送由用户挑时机**（当前 56 条未提交）。
5. 新建筑照"**传感器阵列那条投影链**"：只登记 → `SpaceMapComp` 汇总 → 物理步投影（块顺序：物理 → 能力面 → 认知 → 决策）。

---

## 4. 开工顺序（建议）

1. 落一次库（56 条未提交）+ 建新还原点 —— 用户挑时机
2. **A 组**判据自动化（纯台架，无需游戏轮）
3. **B/C 第一刀**建议选：影子接触 + Live/Shadow 列表 + 开机 Gizmo（三者可用**一次游戏轮**一起验收）
4. 之后按 **D 组**排期还账

---

## 5. 追加记录（2026-10-02 晚 · Map 编队浮雕）

> 用户当场裁定并施工；**待游戏内验收**。口径三条（用户原话）：
> ① 分三档显示——**结构梁**（只有地板/墙体、不形成房间）/ **舱室**（成房间）/ **装甲**（房间有屋顶），三色；
> ② **上下对称**挤出，竖向预设取"**墙体上下预设的高度**"= 10 m 船体厚度（±5 m —— 与"命中 |Δy|≤5 即贴地直射"同一条判据线；AABB 的 ±25 m 是缓冲，不是墙）；结构梁 ±1 m；
> ③ **参与形成房间的墙体也计入房间渲染模式**（墙归最近房间；等距取高档；只沿不可通行格蔓延，不会漏到甲板）。

- **缓存按用户指定放 `SpaceMapComp`**（`SpaceMapComp.Relief.cs`）：逐格分类 + 版本号；事件置脏（地板/屋顶/建筑 spawn-despawn 四处 Harmony 钩子）、按需重建（PFView 取用时才算），不落盘。
- 纯逻辑 `Base/MapComp/MapReliefPlan.cs`（分类网格 → 矩形盒体合并 + 超限降采样 + 墙归房蔓延），链进纯测试 **14 条**。
- PFView 侧 `MainTabWindow_PFView.MapRelief.cs`：每图按版本号缓存 Mesh，工具条有 dev 勾选"地图浮雕"（默认开）；**回退原则** = 无图 / 已封存 / 房间未追平 / 整图无建造 ⇒ 画回旧盒体，不让船消失。
- 游戏内验收要点：三色三档可辨（拉近看）；`Player.log` 的 `[PFView] 地图浮雕 Map=… 结构梁/舱室/装甲` 普查行；图上盖/拆墙 ⇒ 浮雕跟着变；双格厚舱壁两层都应归房。

### 后续（用户点名"先记着"，未排期）

- **特殊飞船建筑要有特殊渲染**：**引擎 / 电子战建筑 / 炮台**等（当前一律按 1×1、3×3 方块挤出；以后这些要有各自的专门表现）。

## 6. 追加记录（2026-10-11 · 世界视图叠加飞船模型）· ⛔ **本提案已取消（用户 2026-10-11 改主意）**

> ⛔ **用户 2026-10-11 裁定：不在世界视图叠加模型。** 本节**整节保留** —— 它不是废稿，而是「**为什么不做**」的依据
> （浮点基 0.64 m · 细节载体（瓦片几何 vs 贴图）· 坐标系换基 · 抖动四层 · 战略-战术-辅助分工 —— 这五条结论**继续有效**，
> 并且正是它们把这条路排除了）。**仍然有效的子条目**见 §7：**B4**（「别的航天器闪」＝ 表示切换要平滑，与本节无关地保留）、
> 以及「**PFView 参考系按场景选**」（贴地/低空近景那个空缺，待裁）；**随提案一起取消**的只有：叠加开关本身 ·
> 远 icon/近模型分档（其原目的随叠加而去）· 左栏选择/聚焦（「点不中」已确认不是问题）。

> 用户原话：「PFview 保留，但是我们加一个开关：**是否在世界视图下叠加 PFview 对航天器的渲染**。不开启，就是我们现在这样；
> 开启了，就是在世界视图上叠加。为了防止 Group 小了看不见点不中，我们之后会加入**远看 icon 近看模型的分档**，并在**左侧 UI 加入选择聚焦 Group**。」

**结论（讨论）**：方案成立，而且比"在世界视图里搭多台相机"干净得多 —— 关键在**把模型整体等比放大**这一步，
它同时解决尺度、深度精度、float 精度三件事；代价是它看到的是**放大出来的"玩具模型"**，不是真实尺度的船。

**渲染事实（先钉住）**：世界视图 1 单位 = 50 km、行星半径 100 单位 ⇒ 40 m 的船 = **0.0008 单位**（真尺度永远不可见；
世界相机的高度下限是**球心外 125 单位**，永远离船 ≥1000 km）。现有"标记"就是靠放大造假：`SurfaceIconSize = 28` 单位、
按 `sqrt(altitude/850)∈[1,3]` 缩放 ⇒ **28–84 单位**（行星半径的 1/4~3/4）——这才是它必须是抽象方块的原因。
⇒ 叠加 = **用真正的船模型（零件/地图浮雕）替换那块方块，整体等比放大到"看得见、点得中"的量级**。
**红利**：放大把"米级 vs 天体级"的 7 个数量级压到 ≤3 ⇒ 世界视图的 near/far 只有 2/7500 ⇒ **δz 处处小** ⇒
零件互相遮挡、壳与行星那类深度问题（PFView 那两条闪烁的病根）在这个场景**自动不存在**。

**落点**：画进 **`WorldCameraManager.WorldLayer`（第 8 层）** 即可 —— **不需要第二台相机**；
模板已在仓库里（`SpaceGroupVisualManager` 就是借世界相机画球面/图标/轨道的）；不透明行星会**正确遮挡**它后面的船。

**三个前置（否则第一次开出来必然难看）**：
1. **换系（头号坑）**：世界视图是**固连系视角**、PFView 是**惯性视角** ⇒ 叠加必须走 `ViewFrame.ToViewUnity / ToViewRotation`
   （模板 `SpaceGroupVisualManager` / `ShipMapBackgroundCamera`）。**绝不能把 PFView 那套（`AbsToView`＝纯平移+缩放）搬过来**
   —— 2026-10-11 刚踩过"把两边约定套来套去"的坑（凭空造了个"姿态漏换系"结论，复查后撤回）。
2. **缩放必须"屏幕尺寸恒定"**（沿用现有 icon 的 `sqrt(altitude/850)` 式，沿距离可变 + 夹取），**不能是常数倍**（拉近会撑满屏、拉远看不见）；
   分档阈值按**屏幕像素尺寸**定（icon ↔ 模型）。⚠ 这里的"近"**不是"相机靠近船"**（世界相机做不到），而是"**世界视图拉近**（相机降低/放大）"。
3. **分档是前置不是后续**：现在每可见组 = 1–2 个 draw（方块+黄棒）；换零件模型后每组可达几十–几百个 ⇒
   必须"远 = icon（1 draw）/ 近 = 模型（距离裁剪）"。**建议顺序：(a) 把"船模型绘制"抽成与场景无关的一段
   （帧已换算好的位置/姿态 + 缩放 + 材质/层）→ (b) 屏幕尺寸恒定缩放 + icon/model 分档 → (c) 世界视图叠加开关 → (d) 左栏列表（选择/聚焦）**。

**交互**：**左栏列表当主路径是对的**（屏幕拾取在世界视图里天然难：船是"放大出来的假物"，命中体得我们自己做屏幕空间射线，
与 RimWorld 按 tile 的 world-object 命中不是一套）。**聚焦的把手已存在**：世界相机由 `WorldCameraDriver` 驱动，
`sphereRotation`（朝向）与 `altitude`（高度）可写（现有代码已有一段把它 Slerp 看向目标方向的补丁）⇒ 聚焦 = 对准该组方向 + 高度推到
允许的最小（125 单位 = 离地 1250 km，**这是"近"的物理上限，要写进 UI**）。
⚠ **"点不中"的根因要先查**（命中半径小 or 该组没有可点的 world object）⇒ 决定是"加屏幕拾取"还是"修命中半径"。

**两个开关别混**：①「替换世界视图的太阳与星空」（天空，2026-10-11 已落地，默认开）；②「世界视图叠加飞船模型」（船，本提案）。
**默认值建议**：**先默认关**（新渲染面 + 每帧零件数上去，先看性能与观感），验一轮再议。

**⛔ 更正并作废（2026-10-11，用户指出）：上一轮我写的"更干净的做法是别并排两台相机，而是让世界相机自己能降到船旁"——错，作废。**
理由（用户原话："如果只用一台相机，我们的飞船就被浮点精度吃掉了"）：**float32 在世界坐标 5.4e6 m（108 单位）处的 ULP = 0.64 m**，
而船的零件是 2 m（≈3 个 float 步）、零件间距 0.2 m 级（**< 1 步**）⇒ 在**世界的坐标基**里，零件之间的间距连"一个可表示的数"都不是 ⇒
零件并成同一点、整艘船化掉。**这不是"抖"，是分辨率**。⇒ "漂浮原点"只在**相机与整个场景一起换基**时才成立
（视图矩阵的平移也得是小量）；而世界视图的相机与场景（行星在原点、量级 100 单位）**都归 RimWorld**，我们无法整体换基 ⇒ **单相机（含"把世界相机降下去"）在数学上做不到**。
⇒ **⇒ 硬判据（本节的票）：能不能米级精确渲染，先看"谁控制坐标基"** —— 必须"我们自己的相机 + 一套我们自己重基过的场景"（= PFView 的构造）。
换成自己的相机后两者可共存：换基后船是**米级小量**（float 在 40 m 处 ULP ≈5e-6 m ✓），行星只是"离基 5.4e6 m 的东西"（0.64 m 精度 ⇒ 对一颗行星绰绰有余 ✓）。

**⭐ 分工定案（用户总结）：战略看世界视图 · 战术看 PFView · 特殊视图窗口做辅助。**

我们这几轮把这条从「习惯」升级成「有判据的分工」，判据是**三条轴**（缺一条就会选错视图）：

| 轴 | 世界视图 | PFView |
|---|---|---|
| **细节载体** | 瓦片**几何**（一格几十公里、**无亚格细节**） | **贴图**（像素格 ⇒ 能承载山/河/路这类亚格内容；几何只管轮廓） |
| **坐标基 / 精度** | 世界的基（顶点在 5e6 m 量级，ULP **0.64 m**）⇒ **只能「放大造假」**（标记 28–84 单位 / 叠加模型） | **自持「相机 + 重基场景」**（绑在编组附近）⇒ **米级精确**（40 m 处 ULP ≈5e-6 m） |
| **参考系** | **固连系**（地面静止） | **惯性系**（现状）；⇒ 见下 |

⇒ 各自擅长什么（照这条表推，不用记）：
- **战略 = 世界视图**：行星系尺度的态势——轨道/相位、行星与卫星、编队位置、补给；**看得见、看不准**（它的一切都是放大出来的假体）；
  但它的 UI/标签/点选/滚轮全是 RimWorld 现成的 ⇒ 便宜、稳。
- **战术 = PFView**：米级的**真实**几何——姿态、编队、对接、指向、点火/机动预演、大气壳与地表（细节在贴图里所以看得见）✓；
  代价是它自己的窗口（UI/交互自管）。
- **特殊视图窗口 = 辅助**：已有先例——3D 战视图（`Window_SpaceBattleView3D`）、搬运控制台（地块图 `Window_Transfer`）、调试页签里的烘焙/跑批面板；
  以及将来「特殊飞船建筑渲染」之类的专项预览 ⇒ 各自专用、不进主流程。

**⚠ 一处必须补上的细化（也是「参考系」那一格的空缺）**：**「贴地/低空近景」目前没有家** —— 它同时要求**米级精度 + 固连系**：
PFView 是米级但**惯性系** ⇒ 贴地时地面以 523 m/tick（1× 速度下每帧 523 m）掠过去，没法看。
⇒ 正确做法不是新开第四格，而是**让 PFView 的参考系「按场景选」**：**它是我们自己的相机 + 自己的场景，换系只是给整套场景乘一个旋转**
（轨道/机动场景用惯性系；贴地/悬浮/对接落位场景用固连系）⇒ 这样「战术」这一格就把「贴地近景」接住了。

**⭐ 讨论补充之四（用户换了个说法："如果 PFView 那边用世界视图的方法渲染天体，靠近了能不抖吗"）——不行，两条都撞，且这条反证了当初的选型。**
- **① 基：会抖。** 世界视图那套天体几何（`PlanetLayer` 的瓦片网格，顶点在半径 100 单位 = 5e6 m 量级，ULP ≈0.6 m）⇒ 贴到几十/几百米量级看，
  地面以 **0.6 m 粒度**抖/糊（与"世界相机降下去"撞的是同一堵墙：**几何住在世界的基里**）。
- **② 粒度：根本没细节。** 世界视图的天体是"**一格几十公里的平面瓦片 + 每格 biome 贴图**"，**没有亚格几何**（RimWorld 的世界视图不建模格内起伏）
  ⇒ 靠近了看到的是一片片平板，抖不抖都一样。
- ⇒ **反证**：**PFView 现在这条路（几何粗：光滑球／细节全交给贴图）恰恰是"米级不抖"的正解** —— 细节放进**贴图像素**（不受世界基 float 粒度的限制，也天然能画山/河/路这种亚格内容），
  几何保持粗糙（球面顶点在 5e5 单位、精度 0.6 m，对一颗 5000 km 的球完全无所谓），而**相机与飞船落在"编组附近的小基"里**（米级精确）。
  ⇒ **"细节放贴图、几何粗、场景换基"这三条是一体的**；换成"用几何承载细节"就必然把顶点按回世界基 ⇒ 抖 + 无细节。
  这也是"世界视图那边永远只能放大造假"（现有标记 28–84 单位 / 叠加模型）的根本原因。

**⭐ 讨论补充之三（用户追一句："能保证一点也不抖吗"）——分层回答：几何/深度能保证为零；时间只能压到看不见；换档与 UI 一致要设计。**

- **① 几何（float）——能保证消掉**：世界系里船在 |位置|≈112 单位处，float 的 ULP ≈0.67 m（2 m 零件会抖三成）。
  手法：**局部（漂浮）原点** —— 位置差在 **double**（`DVector3`）里算完再转 float（PFView 的 `AbsToView` 正是这个形状：双精度相减 ⇒ 小量 ⇒ 满精度）。
  满足这条 ⇒ **船侧抖动 = float 在小量上的极限（~1e-7 m 级），可视作零** ✓。
- **② 深度（z-fighting）——能保证消掉**：近档 near=50 m / far=3000 km ⇒ 船零件 δz≈**0.1 mm**、近地行星面 ≈**190 m**、地平线 ≈**10.7 km**
  （一格 25 km）；贴地场景把 near 再压到 ~5 m 也够（行星面 δz ≈1 mm）。**只要分档正确就没有可翻的边** ✓。
- **③ 时间（物理离散）——不能"保证零"，只能压到看不见**：物理每 tick 跳一步（低轨 7 km/tick；发动机点火/大气里速度还在变）。
  要靠**渲染外推**：按 physicsTick 用速度（最好含加速度）把每个被渲染对象解析外推到当前帧 —— **射弹那条路径已经就是这么修的**
  （它的注释写着原因："不依赖每 2 tick 的离散步进点"）。⚠ 边界：高加速度/大角速度下外推有残差（亚像素到像素级）；
  **相机必须用同一个时刻外推**，否则相机与船差一步 = 抖。
- **④ 换档 / 接缝 / UI 一致 —— 不能保证零，只能设计得看不见**：近档↔远档切换会有一次性跳变（建议交叉淡入，或只在两画面几乎一致时切）；
  ~~更干净的做法是"别并排两台相机，而是让世界相机自己能降到船旁"~~ ⛔ **已作废**（见本节前面的更正：世界视图的相机+场景都归 RimWorld，
  "降下去"不换基 ⇒ 船被 0.64 m 的 float 粒度吃掉；UI/图标一致这一条仍然成立，但它不足以成为"单相机"的理由）。
- **⭐ 顺带一个新维度：贴地场景天然属于固连系**。世界视图是**固连系**（地面静止 ✓）；PFView 是**惯性视角** ⇒ **在 PFView 里贴地看船，地面以 （**523 m/tick**；1× 速度下 = 每帧 523 m ≈ 31 km/实时秒 —— 先前写「31 km/s」是口误，真实数 = ωR = 1.047e-4 × 5e6 = 523 m/物理秒） 掠过**
  ⇒ **⇒ "两个尺度档"之外还有"两个参考系档"**：轨道近景归 PFView（惯性、真实轨道几何）；**贴地/低空近景要"米级 + 固连系"** —— 世界视图叠加做不到米级（放大造假），
    所以它的归属是**"PFView 按场景换参考系"**（它自持相机+场景 ⇒ 换系只是给整套场景乘一个旋转），不是"世界视图叠加" ⛔（此前的写法有误，已按本页"分工定案"更正）✓。
  ⇒ 对"一点也不抖"的总结：**低轨、匀速或微机动、单档内看船 ⇒ 可以承诺（几何+深度+时间三样都压得住）；跨档切换或强机动 ⇒ 不承诺零抖，只承诺"看不出来"。**

**⭐ 讨论补充之二（用户直问："到底能不能在世界视图下同时精确渲染 1 单位 = 50 km 的天体和我们单位很短的船"）——答：能。**

把数摆出来（世界视图的尺子：1 单位 = 50 km；船 40 m、零件 2 m；船在 400 km 低轨）：
**在现有世界相机上叠一台"贴到船的米级相机"**（相机离船 ~300 m ⇒ 0.006 单位）：

| 项 | 取值 | 精度（δz = d²/(near·2²⁴)） | 对照 |
|---|---|---|---|
| near / far | **50 m / 3000 km**（0.001 / 60 单位） | — | 400 km 高的地平线 ≈2030 km < 3000 km ⇒ **整个可见行星都在同一台相机里** ✓ |
| 船的零件（2 m） | d ≈ 0.006 单位 | **≈0.1 mm** | 零件 2 m ⇒ 富余 2 万倍 ✓ |
| 行星面（近处） | d ≈ 8 单位 | **≈190 m** | 一格 25 km ⇒ 富余 130 倍 ✓ |
| 行星缘（地平线附近） | d ≈ 60 单位 | **≈10.7 km** | 一格 25 km ⇒ 仍够 ✓ |
| 天空 / 星 / 太阳 | — | — | **不在这台相机里**：仍走天穹层那台（各管各的 far）✓ |

**两个必须做的手法**：① **船的绘制要用"漂浮原点"/局部坐标**（船在世界系里 |位置|≈112 单位，float 的 ULP ≈0.6 m ⇒ 直接画会有 ~0.3–0.7 m 抖动 = 2 m 零件的三成；用局部坐标就没这事——**PFView 现在正是这么画的**：渲染原点=编组、零件用 `eVp + gRot*pv`）；② 近档与远档之间**不能比深度**（跨相机深度不可比）⇒ 缝由**几何/画序**兜（而我们这台近档的 far=3000 km 已把"整个可见行星"装进去，缝根本落不到行星上）。

**⇒ 所以"不能"的不是尺度，是"世界视图**现在那台相机**"**：它的 near = 2 单位 = **100 km**（300 m 外的船整艘被裁掉）、高度下限离地 **1250 km**（永远离船 ≥1000 km）⇒ 用它无论如何看不见米级船。
**⇒ "能"的前提 = 在它上面叠一台米级相机（= 甲），而那台相机看到的内容 = PFView 现在看到的内容** ⇒ 差别只在**宿主**：PFView 是独立窗口（自己的 RT + 自绘 UI + 完全控制交互）；世界视图叠加是把它插进 RimWorld 的世界渲染流程（世界相机归它管、别的 mod 会改、UI/要让路）。
**⇒ 一句话：能精确渲染，而且精度富余；这是"把 PFView 那台相机搬进世界视图"的可行性问题——可行，剩下的全是工程与产品选择。**

**⭐ 讨论补充（用户强调："当初分出 PF 就是因为两边比例尺差太多"）——"相机叠加能不能解决比例尺差距"，要分两句：**

- **能解决的那半：一台相机装不下两个尺度。** 分成近/远两档（各自一套 near/far + 用画序或合成拼），深度精度与裁剪问题就没了
  —— 这就是甲，也是 KSP 那套"scaled space / local space"的本质。**而且本仓库已经有半个证明**：`ShipMapBackgroundCamera`
  （把世界相机贴到船底、near 压到 0.01 单位）就是"世界视图里的一条米级近档" ✓。
- **解决不了的那半：真实尺度差 7 个数量级这个事实。** 相机只决定"投影与深度精度"，**改变不了坐标系里的真实比例**
  ⇒ 由此两条推不掉：
  ① **"在天上看得见船"永远要靠放大造假**（世界视图 1 单位 = 50 km：40 m 船 = 0.0008 单位；现有标记 28–84 单位 = 1400–4200 km 的假体）
     ⇒ 叠加只是把假体的**外观**从方块换成模型；
  ② ⇒ ⚠ **叠加版看到的船是"玩具"，不是"准的"**：在这个尺子里，**两艘相距 60 m 的船和相距 6 km 的船完全同框重叠、看起来一样**
     （60 m = 0.0012 单位）⇒ **对接 / 编队 / 间距 / 指向这类"看得准"的判断，永远得在米级近档里做**。
- ⇒ **结论**：**PFView 的存在理由没有被推翻，反而更清楚了** —— 它不是"因为世界视图不能叠相机"，而是"**因为必须有第二个尺度档**"。
  将来若把近档搬进世界视图，那是**把同一套东西换个宿主**（技术等价；工程上把复杂度绑一起：世界相机归 RimWorld 控制、别的 mod 会改它、UI/交互要让路）。
  **一句话口径：相机叠加解决"装得下"，不解决"比例尺差"；叠加解决"看得见"，不解决"看得准"。**

**与 PFView 的关系**：不是二选一，是**两个尺度档** —— 世界视图叠加 = 放大模型（全局态势、看得见点得中）；PFView = 真实尺度近景
（细节/机动/大气与地表烘焙）。两边**共享同一段"船模型绘制"**（帧无关），各自的换系/缩放/交互不同。

## 7. 视觉缺口总盘点（2026-10-11 · 一次性合成，以后以此表为准）

> 来源：本件 §2.A–D / §5 / §6 + 交接件 `交接-20261012-渲染线-…md` §3.3 + `PFView-and-Visuals-Remediation-Plan-20261002.md` 的 V-0…V-6 批次表 + 2026-10-11 本轮新查（标记 NEW）。
> **分五桶**：A 只差眼睛 · B 已点名未做 · C 本轮新查出 · D 被前置卡住 · E 待裁口径。
> ⚠ **本节的 A–E 五桶与 §2 的「工作面 A–D」不是一套**（§2 = 施工面/排期；本节 = 缺口性质）—— 引用时请写「§7 的 D」这种带出处的方式，免得撞名。

### A. 已做完、只差「眼睛」（验一遍就销账）

> ✅ **用户 2026-10-11 已看：没问题 ⇒ 本节六项全部销账**（本轮三处改动的观感一并确认：壳分层 / 原版天空停用 / icon 只留上限）。
> ⚠ 随之一条**代价被接受**：大气壳排在行星之前 ⇒ **盘面那层 18% 蓝雾不再有**（天空与球缘照旧）⇒ `PFViewLayers.AtmosphereShell` **保持 1950**，"换回 2900"那条不再作为待办。

1. **PFView 太阳圆片 + 星空 + 大气壳分层**（本轮 11:10 版：球缘闪刚修）——待看：绕行星转动/拉近拉远时**球缘不再闪**；代价是**盘面那层 18% 蓝雾没了**（要不要换回是一个数）。
2. **世界视图的太阳与星空**（10-09 起就在）——**从未报告**：太阳应与行星明暗面一致；星空应是约上百颗软点。
3. **「世界视图有两个太阳」已修**（10:43 版）——待看：船落地/低空、进含图编队地图看背景时，那枚原版「大一圈的太阳」与软光斑星星是否真没了。
4. **含图编队地图的背景跟甲板转**（10-09）——从未报告。
5. **PFView V-0/V-1/V-2 那批**（`2B69A380…` / `3F9E10A4…`）的**游戏内验收清单从未跑**（方案件 §8 那份）。
6. **大气表现那批**（壳浓淡 0.18 / 雾 0.3 / 晨昏 0.15 / 壳外沿硬边）——从未报告。

### B. 已点名、明确未做

1. **交互装门（＝ V-4 ＝ 原 §2.C）** —— **✅ 已落地（2026-10-11 12:51 · DLL `1B922428…`）**：
   **雷达/干扰开机 Gizmo ✓**（挂 `CompActiveRadar`/`CompJammer` 建筑；玩家闸 = **船的派系**，收进新件 `ShipBuildingUI`）·
   **波束三模式 + 手选方位（六向）/跟踪目标 UI ✓**（手选取向走 `GetThrustAxisSystem` —— 与主推轴同一个换系口）·
   **目标列表 Live/Shadow ✓**（纯核心 `TargetListCore.PhaseSuffix` + `SensorManager.PlayerPhaseSuffix`；五处列表接上，
   **其中三处顺带补上准入**——原来不筛、会列出玩家还没发现的敌舰）·
   建造入口**离线核查通过**（三 Def 有 `costList` + `Power` 分类、全库无研究前置）—— **实机可达性待验**。
   验收步骤 = 还原点 `_backups/20261011-1251-ew-interaction-gates-1B922428/说明.md` §二（搭 D-1 的眼睛检查走同一次游戏轮）。
   ⚠ **追补（13:06，DLL `0508554C…`）**：实测报「看不见波束锥」⇒ ① 波束锥**不再被 dev 真值开关整体跳过**（它画的是我自己的雷达指向）·
   ② 新增 **`[波束锥]` 限频读数**（"该画没画"给出具名原因：未开机 / RadarCap 为空 / 全部被剔除）·
   ③ 开机开关补日志 + 群信息面板「认知:」行加 `· 波束 X°/Ykm（开机）` ⇒ 还原点 `_backups/20261011-1306-beam-cone-readout-0508554C/`。
   ⚠ **再追补（13:17，DLL `472C2E92…`）**：二轮日志证明"**在画**（锥点 84/视可见 84）"⇒ 真根 = **点太小**（1.1 单位 = 图标的 ~1/25、屏上 3–5 px）
   + α 0.45 ⇒ 改 **3–9 单位 + α 0.8**；并把"视可见"这个**只判行星遮挡**的假安心读数补上**真·视口判断**（锥顶坐标）⇒ 还原点 `_backups/20261011-1317-beam-cone-visible-472C2E92/`。
   ✅ **用户当场确认「这次我看见了」**（同一行读数点径 6.1 单位 = 与上一版唯一的区别 ⇒ 根因逐位证实）。
   **本组已验**：雷达开机 · 波束三模式（含跟踪目标选择器，日志 `G1 跟踪目标 → G2/G3`）· 波束锥可见；**仍待验**：建菜单可达性 · 干扰开机 · 目标列表 Live/Shadow · 搭车的 D-1 眼睛。
   *（原文保留：`ActivePingEnabled` / `JammingEnabled` / `RadarAim` **全在代码里有状态、没有任何玩家入口** ⇒ **玩家碰不着**。）*
2. **PFView 面板消费续航口径**（`GetGroupEnduranceReport`）——大气线把口径备好、UI 未接，明确「属视觉线」。
3. **世界视图叠加飞船模型 + 远 icon/近模型分档 + 左栏选择/聚焦**（§6 提案）⇒ **⛔ 用户 2026-10-11 改主意：整条取消**
   （依据见 §6：浮点基 0.64 m · 细节载体在贴图不在几何 · 世界视图只能放大造假）。**随提案取消**：叠加开关 · 远 icon/近模型分档（其目的随叠加而去）· 左栏选择/聚焦（「点不中」已确认不是问题）。
   ✅ **已落地（2026-10-12 19:23 · DLL `40351C3A…` · ⏳ 待验）**：**PFView 参考系按场景选** ——
   惯性（默认/轨道）/ **固连**（贴地/低空：整套场景乘"绝对系→固连系"旋转 ⇒ **地面静止**）/**自动**（按相机高度，阈值 `max(大气厚度/2, 100 km)`）；
   工具栏「参考系: 自动/惯性/固连」循环切换；`AbsToView` = **唯一换系口**（所有位置都走它）+ 自转/姿态/太阳方向左乘同一旋转；
   ⚠ 同批修掉自检的必然假红（自检喂未换系的旋转，在 ECI 系里比）。详见渲染线交接件 §0 第 30 块；还原点 `_backups/20261012-1923-pfview-frame-select-40351C3A/`。
4. **「别的航天器左右瞬移样闪」的真身** —— **✅ 已定性并修（2026-10-12，DLL `4CA361B8…` · ⏳ 待验）**：
   用户实测分流（10-11 晚）＝「**大小形状没变，但整体位置在抖**」 ⇒ **不是**表示切换、**也不是**深度；
   真根 = **渲染时间轴是阶梯**（物理 tick 由整数 `TicksGame` 推出 ⇒ 快相对运动在高于 tick 率的帧率下一格一格跳）。
   修法 = **连续渲染时钟**（`TimeScaleManager.GetRenderTick()`：物理 tick + 子 tick 相位）+ 消费侧全改（PFView + 世界视图）
   + 积分轨按速度外推 ⇒ 详见渲染线交接件 §0 第 28 块 / §4 第 27 条；还原点 `_backups/20261012-1240-render-clock-continuous-4CA361B8/`。
   *（原文保留：`PartRenderDist = 300 km` 处的表示/尺寸突变是候选之一——现已排除；「分档」仍是将来可选项。）*
5. **特殊飞船建筑渲染**（引擎 / 电子战建筑 / 炮台）——用户点名「先记着」。
6. **细节清单余项**：高程质感（高程场用于平原微起伏）· 生物群系边界软化 · 宏噪声。
7. **V-3 PFView 内认知可视化（第二通道）**：V-2 做的是世界层那半，PFView 内那半未做。
8. **V-5 性能与旧账（PFView 侧）** + **V-6 航天器管理窗 V4–V6**（独立排期，属「门外」名单）。
   ⏳ **用户 2026-10-12 点名登记：渲染线优化审查**（原话「我们的渲染改动该考虑优化了，先登记」）——**做完①的三项待裁后讨论**；
   候补清单与读数口径见渲染线交接件 §3.3「已登记·待议」条（最像「该批未批」= **波束锥 84 次 DrawMesh/锥/帧**；星穹两边都已合批，别查）。
9. **`PF_Toon` 上身**：差一次 Unity 2022.3.35f1 打包（本机无 Unity）⇒ 卡通描边观感还没生效。

### C. 本轮新查出、还没来得及登记的（NEW）

1. **PFView 相机可以钻进行星内部**（用户日志实证 `相机 h=-4250.6 km`）：那时**天空 α 饱和 100%**、行星面从内部不可见（材质单面）⇒ 玩家会看到「天空突然变成一片纯蓝」。
   ⇒ **用户裁定（2026-10-11）：暂时不管**（登记在案，不再重复提议）。
2. **轨道线的采样取整**：`cachedRenderTick = (int)Math.Round(tick)`（只作轨道线采样）⇒ **2026-10-11 已查：不可见，不必动**。
   理由：① 这些线是给**天体**（行星/卫星，按 `bodyId`）画的、**不是给船画的** ⇒「线与船不重合」本不成立；② 半个物理步的位移相对轨道半径极小
   （月球 790 m / 8e7 m = 0.001%；地球 6.4 km / 1.2e8 m 同量级；月球本体半径 1.5e6 m ⇒ 790 m 仅占 0.05%）⇒ 肉眼不可见；
   ③ 世界视图那边用**精确** tick（`PhysicsTickNow = GetPhysicsTickSafe`，无取整）。
   ⚠ **将来会变真的条件**：若哪天在 PFView 里画**船自己的轨道线**（近景、1 单位 = 10 m），半个物理步 = 3.5 km = **350 视图单位** ⇒ 那时必须与船用**同一个 tick**。
3. **「点不中」的根因** ⇒ **用户裁定（2026-10-11）：没有这个问题** ⇒ **撤销**（不做屏幕拾取、不改命中半径）；§6 里那条待查随之作废。
4. **世界视图标记的尺寸两端** ⇒ **用户裁定（2026-10-11）：「改 icon，只有最大尺寸没有最小尺寸」** ⇒ **已落地（12:12 版）**：
   `scale = Clamp(sqrt(h/850), 1, 3)` → **`Min(sqrt(h/850), 3)`**（去掉下限、保留上限 3× = 84 单位）。
   最近高度（125 单位）处图标 28 → **10.7 单位**（约占屏高 **24%**，原来 **65%** 撑满视野）；拉远时仍封顶；屏幕观感 ∝ **1/√h**（拉远会变小）。

### D. 被前置/工具卡住的（**只剩两件：一件等你裁、一件等工具**；D-1 已于 2026-10-11 落地）

**D-1 ✅ 已落地（2026-10-11 12:31 · DLL `3A1E1847…`）· 把「船模型绘制」抽成与场景无关的静态段** —— 零行为变化的重构（不占游戏轮）。
- **落地形态**：`PFView/ShipModelRenderer.cs`（新增）= **零件盒体 / 朝向棒 / 地图浮雕**三支绘制，入参全显式
  （视图系位置 · 姿态 · 缩放 · 材质 · 层 · MaterialPropertyBlock · 网格 · 米→视图换算）；PFView 三处调用点
  （`DrawRuntimeParts` / `TryDrawMapRelief` / `DrawHeadingBar`）退化成**薄适配层**——只解析窗口状态，画法与矩阵口径全在绘制段。
  其下原文即为抽段时的设计记录（已按此执行）：
- **现状（抽段前）**：画船的代码住在 **PFView 窗口自己身上**（`MainTabWindow_PFView.DrawRuntimeParts` / `TryDrawMapRelief` / `DrawHeadingBar`），
  并且依赖 PFView 的私有状态与隐含约定：它自己的 `matBlock`、`ToonMat`、`SceneLayer`、`debugScaleParts`，
  以及「位置已由 `AbsToView` 换算到本视图系、单位 = 米×0.1」这套**没说出口的约定**。
- **要抽出什么**：一个**静态绘制段**（`ShipModelRenderer`），入参全部显式化
  —— 也就是把「**画什么**」与「**在哪儿画、按哪套换算**」解耦：它只管按给定矩阵把零件盒体/浮雕画出去，**不碰窗口状态、不含换系与尺度假设**。
- **为什么它挡着三件事**：世界视图叠加模型、特殊飞船建筑渲染、远 icon/近模型分档 —— 都要在**别的视图 / 别的尺度 / 别的参考系**里画同一艘船。
  不抽就会**复制三份 PFView 的画船代码** ⇒ 三份真相（违红线），而且**换系约定多半会被抄错**（本会话刚踩过：把世界视图的固连系约定套到 PFView 的惯性系上）。
- **交付物与验收**：① `ShipModelRenderer` 存在，且 **PFView 输出逐位不变**（同样的矩阵/材质/层 ⇒ 观感完全一致）——**✅**（乘法结合顺序
  逐字保留 + 颜色/描边宽常量逐字搬运；闸门 11/11 全绿、警告 531 零新增）；
  ② 一条**纯用例**钉住零件矩阵的组装——**✅ 落成 5 条**（`ShipModelRendererTests`：位置 = 枢轴 + 姿态×偏移 / 尺寸 = 盒体 × 米→视图 × scale /
  姿态只作用偏移不作用尺寸 / "放大部件"同倍 / 下限夹取与边界；集成 206 → 211）。
  ⚠ 同批实测新事实：**`Matrix4x4.TRS` 也是 ECall**（headless 一调即抛）⇒ 纯算术接缝 = `PartViewTransform`（矩阵构造只在游戏里跑）；
  ③ 眼睛：PFView 里船与浮雕照旧——**搭下次视觉运行顺路看**（零行为变化，不单独立轮）。
- **排期**：地基类（零行为变化），可插在任何批次之前；但要真「用上」得等 B3/B4 开工。

**D-2 ✅ 已落地（2026-10-12 12:59 · DLL `E13154E5…` · ⏳ 待验）**：用户裁定「**做：实时画一层（含夜灯）**」⇒ 定居点**不烘**、PFView 每帧现取现画（纯核心 `PFViewSettlementLayer` + 渲染 `MainTabWindow_PFView.Settlements.cs`；貼地 = 与烘焙补丁共用同一套 TRS；昼中性淡点 / 夜暖黄灯；工具条「定居点」勾选；读数 `[PFView·定居点]`）——详见渲染线交接件 §0 第 29 块；还原点 `_backups/20261012-1259-settlement-layer-E13154E5/`。
   ⚠ **增量（13:10，`0EA860EE…`）**：用户实测「只能看到半个圆」+ 点名「光点→弥散噪点、按派系科技改光照、预先烘噪点贴图别吃 CPU」
   ⇒ ① 沿外法线抬起 `0.6×尺寸` 治半圆；② 弥散噪点贴图（两级噪声、确定性哈希、64²+mip、**只生成一次**）；
   ③ `TechIntensity` 八档调亮度 ⇒ 用例 10 条（集成 221）；还原点 `_backups/20261012-1310-settlement-noise-tech-0EA860EE/`。
   ⚠ **三增量（13:23，`A932949F…`）**：实测「还是一个圆点、区别几乎看不出、要铺开到一圈格子且要锐」⇒ **细胞 8×8→5×5**（每格 ~8 px，结构可见；
   旧版每格 ~3 px ⇒ 糊成点）+ **覆盖改平台+快收**（整块都亮）+ **标记 2→3 格**（本格 + 一圈）+ 每颗灯改**锐点**（边缘带宽仅半径 12%）⇒ 用例 16 条（集成 227）。
   ⚠ **四增量（19:05，`1DFE2804…`）**：实测「斑块始终朝我，应贴地但不被地表遮挡；覆盖直径 ×4」⇒ ① 朝向 billboard→**切平面**（局部 +Z=外法线）；
   ② 抬升改几何算的 `TangentLift = 2×s²/(4R) + R×5e-4`；③ 标记 **3 → 12 格**（= 直径 ×4，地球档 600 km）。
   ⚠ **二增量（13:17，`0543BA50…`）**：用户口径「**科技差用噪点覆盖的面积、密度、亮度来做**」⇒ `CoverageFor`/`DensityFor`/`LightAlphaFor` 三轴；
   **每档一张预烘贴图**（八档纹理各不相同、每帧零成本）；色温那半按口径收掉（夜色定色暖黄）⇒ 用例 13 条（集成 224）；还原点 `_backups/20261012-1317-settlement-tech-axes-0543BA50/`。*（下面是立项时的原文）*

**D-2（等你拍板的那件）· 动态内容归属**：定居点（含夜面城市灯光）**不烘、在 PFView 里实时画一层**？——这不是按距离切档，是「**动态数据不进静态图**」；
数据 = `Find.WorldObjects.Settlements`（几十个，每帧成本可忽略）。**要你裁**：做不做、夜灯点不点。

**D-3（等外部工具的那件）· `PF_Toon` 打包**：卡通描边观感要一次 Unity 2022.3.35f1 打包（本机无 Unity）⇒ 只能等，不占排期。

### E. 待裁的口径（旋钮都在，只差定数）

- 两边太阳尺寸不一致（世界视图 ≈4.1° / PFView 1.43°）——要统一需裁（改哪边都行）。
- 星点观感（`StarDrawSize` / 曲线）· 大气壳浓淡（0.18）/ 雾（0.3）/ 晨昏宽度（0.15）/ 壳外沿硬边要不要处理。
- 山体起伏「一点点」是否到位（0.08，旋钮 0.05–0.22）· 河/路粗细（0.8/0.6）· 河岸描边要不要 · 路的层色要不要换。
- 显存：DXT1（再省 6 MiB）要不要做 · 叠加模型开关的默认值（建议先关）。

**建议的下一步顺序**（按「代价小 × 收益大」；2026-10-12 更新：A 组已销账 · 叠加提案已取消 · D-1 / B1 / B4 均已落地）：
**① 待裁剩一项**（**D-2 与"参考系按场景选"均已落地**）：**E 组观感旋钮** →
**② ⏳ 渲染线优化审查**（用户 2026-10-12 已登记，做完①讨论）→
**③ 挂账**（§7 的 B2 面板续航 · B5 特殊建筑渲染 · B6 细节余项 · B7 V-3 PFView 内认知可视化 · B8 V-5/V-6）——排期由用户定。


---

*材料索引：交接件 `Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md` · 设计稿 `视野与电子战机制设计-20260914.md`（§11.9）· 实施计划 `视野与电子战实施计划-20260915.md` · 可执行面旧总表 `Final-Plan-20260926.md`*

---

## English Translation

### Visuals & Player Interaction Phase · Status & Kickoff (2026-10-12)

> ⚠ **Previously named `…-20261002.md` / `…-20261011.md`** — renamed on 2026-10-12 with the latest edit (**living document: filename date = last edit date**, user ruling 2026-10-11).
> If archived handoffs still reference the old name, locate this file by date; its contents did not change due to renaming.

> **This document = executable kickoff checklist for this phase** (status snapshot + workstreams + sequence).
> **For live identity and instrumentation lessons, the handoff doc remains authoritative**: `Source/PioneerFramework/DesignNotes/Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md`
> (§1 Identity · §2 Completed this round · §2.6 Six instrumentation pitfalls · §3 Entry points). When status changes, update the top 4 sections of the handoff first, then update this doc.
> Nature = planning draft: **not committed to Git by default** (same as repo-root `Final-Plan-20260926.md`); commit/push timing is up to the user.
>
> **Assessment (2026-10-02 review)**: Load-bearing structure is topped out; this phase = **hook already-correct math up to the player's eyes and hands + pay off three hard debts**.
> "Visuals" is 0-to-1 (the cognition layer draws zero pixels today), not polishing existing graphics; "details" mixes in hard correctness/performance debts, not polish.

---

#### 0. Status Snapshot (Verify Before Starting)

| Item | Value |
|---|---|
| Delivered DLL | `F668305E98BA6415…` (1,126,912 B · SDK 8.0.100) — handoff records "deployed, game-dir hash matches byte-for-byte" |
| Built (backed by criteria) | 8 batches + gravity batch A + MJ port surface (port **6248** / pure **220** / integration **123**) · terminal rendezvous law (3/3 passed in-game: Earth low-thrust 1975 m/4.63 · Moon 1997.5 m/4.885 · high-thrust 1969 m shortcut) · **[V7] capability surface + [V3] cognition layer + [E3]/[E5]/[E8] shallow EW chain complete** |
| One-click full test | `00 验收` → "★ 电子战系统·一键全测" 5 stages = **42 items / 0 failed / 4 UNCHECKED / 0 exceptions** (UNCHECKED = 3 save round-trips + reveal-window expiry, logged manually) |
| Gate | `tools/test-all.ps1` **11/11 green**: 0 errors · unique warnings 535 = baseline · Def validation ok · two Release builds byte-identical · delivered DLL matches |
| Restore point (current state = roll back here) | `_backups/20261002-1534-EW-complete-handoff-F668305E98BA6415/` |
| Commit state | `master` = `fc3b70f`; entire EW/cognition round has **56 uncommitted entries** (31 modified + 25 new, measured 2026-10-02) ⇒ **recommend one commit before opening the next phase** |

**First step on kickoff**: Read handoff §1 + check in-game `[PFL] 构建自证` (MVID / build time) — **don't test the wrong build**.
**Before touching code**: Per convention, create a new restore point `_backups/<YYYYMMDD-HHMM>-<topic>-<first 8 chars of DLL>/`.

---

#### 1. Three Kinds of Gaps (Basis for Phase Split)

| Kind | Content | Group |
|---|---|---|
| **Player can't see** (0 → 1) | Shadow contacts · fake contact & reveal markers · beam cones · jamming effects | §2.B |
| **Player can't touch** (no doors wired) | Power-on Gizmos · 3 beam modes UI · decoy producer · build entry to verify · target list Live/Shadow | §2.C |
| **Unpaid debts** (correctness/perf) | 108 ms stalls · rendezvous overhaul · flaky red test · E1 · perf backlog | §2.D |

---

#### 2. Workstreams (A → D Recommended Order)

##### A. Collect Debts First: Automate Criteria (Pure Harness, No Game Run, Highest ROI)

- [ ] **Automate 4 UNCHECKED items**: save round-trips for ①②⑤ ⇒ scripted Scribe round-trip assertions; reveal-window expiry for ④ ⇒ wait 5 steps then read S for the same group (sources: `EwSystemAcceptanceRunner` / `SensorCognitionAcceptanceRunner`)
- [ ] **Hook `[认知]` readout into regular output**: `PerfProbe` already has cognition segment slot (`ExtraClockSensor`, "cognition layer" already in `[步耗时]` segment clock) ⇒ wire "sensing segment wall clock" into regular output and stop criteria
- [ ] **Consolidate shared helper**: merge three copies of "spawn stealth incoming object" (`SwarmAttackPerfRunner.SpawnMissile` / `SensorCognitionAcceptanceRunner.SpawnTarget` / `SensorAmbushDemo.SpawnMissile`)

Criterion: one-click full test UNCHECKED **4 → 0**; gate 11/11 stays green.

##### B. Visuals: Make Cognition Layer Visible for the First Time (0 → 1 · Four Items)

> ▶ **Detailed plan published (2026-10-02): repo-root `PFView-and-Visuals-Remediation-Plan-20261002.md`** — all items in groups B and C are merged into its batch table (V-0 foundation / V-1 PFView structure / V-2 world-layer cognition overlay / V-3 PFView layers / V-4 interaction gates / V-5 perf backlog). User decided: **visuals & PFView UI = top priority**. Table below remains the original gap source.

Design doc §11.9 already warned "all expressiveness falls on UI". Today the world view only draws "visible pieces" (S3a admission); **none of the four below draw a single pixel**:

| Drawable | Existing Data |
|---|---|
| **Shadow contacts** (remembered target + uncertainty) | `Contact.positionSigma` (read-time value) + `ContactMemory.PhaseOf` |
| **Fake contact & reveal markers** | `Contact.decoyId` / `isDecoy` (deep hint) + monotonic marking (truth separates from decoy) |
| **Beam cone** | `RadarCap.beamHalfAngleDeg/beamRangeMeters` + `RadarBoresight(physicsTick)` |
| **Jamming effects** ("I am being jammed") | `J_eff` inside `SensorManager` (readout can be added) + `JamStrength`/`JammingEnabled` |

Discipline: drawing **always reads from the cognition layer** (`IsVisibleTo`/`PlayerCanSee` unified admission); ground truth only via dev toggle `DebugShowGroundTruth` (to compare what cognition filtered out); new textures must pass `KNOWN_BASE_TEX` whitelist in `tools/validate_config.py`.

##### C. Interaction: Put Doors on for the Player

> ▶ Detailed plan in `PFView-and-Visuals-Remediation-Plan-20261002.md` §3 V-4 (incl. comparison and recommendation for the two placements of group-level toggles).

| Gap | Current State | Landing Spot |
|---|---|---|
| **Radar/jammer power-on** | `ActivePingEnabled`/`JammingEnabled` are group-level properties, **no Gizmo** | [E2]; follow `CompMapDesignator` Gizmo pattern |
| **3 beam modes + manual dir / track target** | Group-level state exists (`RadarAim`/`RadarManualDir`/`RadarTrackGroupId`), **no UI** | 3 modes = 3 buttons + 1 dir/target picker |
| **Building construction entry** | 3 Defs have `costList` + `Power` category; **zero `ResearchProjectDef`/`RecipeDef` anywhere in repo XML** (measured 2026-10-02) | Verify reachability in-game first, then decide whether research prerequisites are needed — "lesson 1 of player interaction" |
| **Target list Live/Shadow** | Filtered to "visible" (S3b), but **no shadow/hypothesis display** | `SensorManager.ContactPhaseOf` |
| **Decoy producer** | Only cognition-layer API (`InjectDecoy`) + demo button | Decision/weapon line: who launches, how many, cost; impact consumption (§6.3) ships in same batch (**user ruling: defer**) |

Criterion (acceptance for this group): in one game run, exercise every interactive control above + visually inspect all four items from group B together.

##### D. Pay Off Debts (Correctness/Perf — Not "Polish"; Schedule TBD by User)

Per 2026-10-01 inventory (**check latest status in corresponding backlog before starting**):

- **108 ms main-thread stalls**: unresolved; prime suspect = synchronous disk log writes; parked per user preference ⇒ repo-root `Performance-Todo-MainThread-Stalls-20261001.md` (untracked MD)
- **4 remaining items from rendezvous overhaul**: small-Δv mismatch 2.39× · co-orbital "only willing to raise orbit" · inclination delta 0 in-game coverage · **"1-orbit rendezvous" unachieved (5.41 periods)**
- **Flaky red port test** `ManeuversTests.Simple.DeltaVToEllipticizeTest` (≈2/10) · **E1 merge two Lamberts** (prereq = swap 250-case oracle to `DP5` propagation residual)
- **Perf backlog**: P26/P27/P28 (3 burn-executor items) · Item 9 `TickDifferenceSync` · Items 17/18 (guidance control-law down-rate / target-selection down-rate)

##### Out of Scope (Not in This Phase; Don't Do Opportunistically, Wait for Scheduling)

- Spacecraft management UI V4–V6 (`ISpacecraftPage` refactor / fingerprint cache / PreOpen-PostClose — design doc "awaiting approval")
- Ground construction & launch flow LA table tail items · legacy items in `DesignNotes/TODO.md` (check first if already completed in later batches)
- Vision/EW [E9] self-propelled decoys · [E10] directed-energy EW
- **Mechanics layer still zero**: research / repair & salvage / life support / economy / threat generation (`IncidentDef`) — [V7]/[V3] only took "detection / threat awareness / jamming / decoys" from 0 to 1
- Release engineering: `About.xml` declares only Harmony (actually uses Odyssey's `Orbit` biome / `canLaunchGravship`, undeclared dependencies) · no `Languages/` · no `LoadFolders.xml`

---

#### 3. Red Lines (As Before, Every One Was Learned the Hard Way)

1. **Never adjust criteria to fit readings; suspect the instrument first** (handoff §2.6 six pitfalls: direct readout prints / DevMode spam / clock-reading time functions must short-circuit / disable cross-collection parallelism in pure tests / scenario coefficient criteria self-computed / snapshot = cleared state).
2. **Put deployment status on the first line of reports**: `tools/test-all.ps1` only writes the repo; the game directory requires `tools/Deploy-LiteToGame.ps1`.
3. **At most one game launch request per round** — bundle everything to read into the same run.
4. **User picks commit/push timing** (currently 56 uncommitted entries).
5. New buildings follow the **"sensor array projection chain"**: register only → `SpaceMapComp` aggregates → physics step projects (block order: physics → capability surface → cognition → decision).

---

#### 4. Suggested Kickoff Order

1. Commit once (56 uncommitted) + create new restore point — user picks timing
2. **Group A** automate criteria (pure harness, no game run)
3. **First cut of B/C**: shadow contacts + Live/Shadow list + power-on Gizmos (all 3 verifiable in **one game run**)
4. Then schedule **Group D** debt payoff

---

#### 5. Addendum (2026-10-02 Evening · Map Formation Relief)

> User ruled on the spot and implemented; **awaiting in-game acceptance**. Three rules (user's words):
> ① Display in 3 tiers — **structural beams** (floors/walls only, no room) / **compartments** (forms room) / **armor** (roofed room), 3 colors;
> ② Extrude **symmetrically up and down**, vertical preset = "**preset height above/below wall**" = 10 m hull thickness (±5 m — same threshold line as "hit \|Δy\|≤5 is direct surface graze"; AABB's ±25 m is buffer, not wall); structural beams ±1 m;
> ③ **Walls participating in forming a room also render in room mode** (wall assigned to nearest room; ties take higher tier; floods only through impassable cells so it won't leak onto deck).

- **Cache placed in `SpaceMapComp` per user direction** (`SpaceMapComp.Relief.cs`): per-cell classification + version number; dirtied by events (4 Harmony hooks: floor/roof/building spawn-despawn), rebuilt on demand (when PFView fetches), not persisted.
- Pure logic `Base/MapComp/MapReliefPlan.cs` (classification grid → rectangular box merging + over-limit downsampling + wall-to-room flood), linked into pure tests (**14 cases**).
- PFView side `MainTabWindow_PFView.MapRelief.cs`: per-map Mesh cached by version number, dev toggle "地图浮雕" on toolbar (default on); **fallback rule** = no map / sealed / rooms not caught up / nothing built on map ⇒ draw legacy box so ships never vanish.
- In-game acceptance checklist: 3 colors / 3 tiers distinguishable (zoom in); `[PFView] 地图浮雕 Map=… 结构梁/舱室/装甲` census line in `Player.log`; building/removing walls updates relief; both layers of double-thick bulkheads assign to room.

##### Follow-Up (User Said "Keep Note", Unscheduled)

- **Special ship buildings need custom rendering**: **engines / EW buildings / turrets**, etc. (currently all extruded as 1×1 or 3×3 boxes; should eventually get dedicated visuals).

#### 6. Addendum (2026-10-11 · Overlay Ship Models in World View) · ⛔ **Proposal Canceled (User Changed Mind 2026-10-11)**

> ⛔ **User ruling 2026-10-11: Do NOT overlay ship models in the world view.** This **entire section is retained** — not dead text, but the record of **"why we don't do it"**
> (float basis 0.64 m · detail carrier (tile geometry vs texture) · frame basis swap · 4 layers of jitter · strategic-tactical-auxiliary split — these five conclusions **remain valid**,
> and are precisely what ruled out this path). **Sub-items still valid** are in §7: **B4** ("other spacecraft flicker" = representation transitions need smoothing, retained independently of this section),
> and **"PFView reference frame selectable by scene"** (the surface/low-altitude close-up gap, pending ruling). **Canceled along with the proposal** only: the overlay toggle itself ·
> far-icon / near-model LOD (its purpose died with the overlay) · left-pane select/focus ("unclickable" confirmed not an issue).

> User's exact words: "Keep PFView, but add a toggle: **whether to overlay PFView spacecraft rendering onto the world view**. Off = what we have now; on = overlay onto world view. To prevent tiny Groups from being invisible/unclickable, we'll later add **far-icon / near-model LOD**, and add **Group selection & focus in the left UI**."

**Conclusion (discussion)**: Viable, and much cleaner than "stacking multiple cameras inside the world view" — the key is **uniformly scaling the model up**, which simultaneously solves scale, depth precision, and float precision; the cost is viewing a **scaled-up "toy model"**, not a true-scale ship.

**Rendering facts (pinned first)**: World view 1 unit = 50 km, planet radius 100 units ⇒ a 40 m ship = **0.0008 units** (forever invisible at true scale; world camera's minimum height is **125 units from planet center**, always ≥1000 km from ship). Existing "markers" fake it by scaling up: `SurfaceIconSize = 28` units, scaled by `sqrt(altitude/850)∈[1,3]` ⇒ **28–84 units** (1/4 to 3/4 of planet radius) — which is why they had to be abstract blocks.
⇒ Overlay = **replace that block with the real ship model (parts/map relief), uniformly scaled up to a "visible & clickable" size**.
**Bonus**: Scaling up compresses the 7 orders of magnitude between "meters vs planet" to ≤3 ⇒ world view near/far is only 2/7500 ⇒ **δz is tiny everywhere** ⇒ inter-part occlusion and shell-vs-planet depth issues (root cause of both PFView flickers) **automatically vanish** in this scene.

**Landing spot**: Draw into **`WorldCameraManager.WorldLayer` (layer 8)** — **no second camera needed**; template already in repo (`SpaceGroupVisualManager` borrows the world camera for sphere/icons/orbits); opaque planet **correctly occludes** ships behind it.

**Three prerequisites (otherwise first run will definitely look bad)**:
1. **Frame conversion (pitfall #1)**: World view is **body-fixed**, PFView is **inertial** ⇒ overlay must go through `ViewFrame.ToViewUnity / ToViewRotation` (template: `SpaceGroupVisualManager` / `ShipMapBackgroundCamera`). **Never copy PFView's `AbsToView` (pure translate + scale) here** — just stepped on mixing both conventions on 2026-10-11 (falsely concluded "attitude forgot frame swap", later retracted).
2. **Scaling must be "constant screen size"** (reuse existing icon's `sqrt(altitude/850)` formula, variable with distance + clamped), **not a constant multiplier** (fills screen zoomed in, invisible zoomed out); LOD threshold set by **screen pixel size** (icon ↔ model). ⚠ "Near" here **doesn't mean "camera close to ship"** (world camera can't do that), it means **"world view zoomed in" (camera lowered/magnified)**.
3. **LOD is a prerequisite, not a follow-up**: Currently each visible group = 1–2 draws (block + yellow bar); part models mean tens–hundreds per group ⇒ need "far = icon (1 draw) / near = model (distance culled)". **Suggested sequence: (a) extract "ship model drawing" into a scene-agnostic piece (pre-converted pos/rot + scale + material/layer) → (b) constant-screen-size scaling + icon/model LOD → (c) world-view overlay toggle → (d) left-pane list (select/focus)**.

**Interaction**: **Left-pane list as primary path is right** (screen picking is inherently awkward in world view: the ship is a "scaled-up fake", so hit volumes need custom screen-space raycasting separate from RimWorld's tile-based world-object picking). **Focus handle already exists**: world camera is driven by `WorldCameraDriver`, with writable `sphereRotation` (heading) and `altitude` (height); existing code already patches Slerp toward target ⇒ focus = aim at group direction + push altitude to minimum allowed (125 units = 1250 km AGL, **the physical limit of "near", document in UI**).
⚠ **Investigate root cause of "unclickable" first** (small hit radius vs group lacks clickable world object) ⇒ decides "add screen picking" vs "fix hit radius".

**Don't confuse two toggles**: ① "Replace world view sun & starfield" (sky, landed 2026-10-11, default on); ② "Overlay ship models in world view" (ships, this proposal).
**Default recommendation**: **default off initially** (new render surface + higher per-frame part count; check perf and visuals first), revisit after one test round.

**⛔ Corrected & retracted (2026-10-11, user pointed out): my prior suggestion "cleaner to avoid two cameras and let the world camera descend beside the ship" — wrong, retracted.**
Reason (user's words: "with only one camera, float precision eats our ship alive"): **float32 ULP at world coordinate 5.4e6 m (108 units) is 0.64 m**, while ship parts are 2 m (≈3 float steps) and part spacing is ~0.2 m (**< 1 step**) ⇒ in **world coordinate basis**, gaps between parts aren't even representable numbers ⇒ parts collapse together and the ship melts. **This is resolution, not "jitter"**. ⇒ "Floating origin" only works when **camera and entire scene re-base together** (view-matrix translation must also be small); world view's camera and scene (planet at origin, ~100 units) **both belong to RimWorld**, so we cannot re-base globally ⇒ **single camera (incl. "lowering the world camera") is mathematically impossible**.
⇒ **Hard criterion (the takeaway of this section): to judge whether meter-accurate rendering is possible, check "who owns the coordinate basis"** — requires "our own camera + a scene we re-base ourselves" (= PFView's construction). With our own camera, both coexist: re-based ship is **small meter-scale values** (float ULP at 40 m ≈5e-6 m ✓), and the planet is simply "something 5.4e6 m from basis" (0.64 m precision is plenty for a planet ✓).

**⭐ Division of Labor Finalized (user summary): Strategic = World View · Tactical = PFView · Specialized View Windows = Auxiliary.**

Upgraded from "habit" to a **criterion-backed split** along **three axes** (missing one causes wrong view choice):

| Axis | World View | PFView |
|---|---|---|
| **Detail carrier** | Tile **geometry** (tens of km per tile, **no sub-tile detail**) | **Textures** (pixel grid ⇒ holds sub-tile content like mountains/rivers/roads; geometry only carries silhouette) |
| **Coordinate basis / precision** | World basis (vertices at ~5e6 m, ULP **0.64 m**) ⇒ **can only "scale up & fake"** (markers 28–84 units / overlaid models) | **Owns "camera + re-based scene"** (anchored near group) ⇒ **meter-accurate** (ULP ≈5e-6 m at 40 m) |
| **Reference frame** | **Body-fixed** (ground stationary) | **Inertial** (current); ⇒ see below |

⇒ What each excels at (follows directly from table):
- **Strategic = World View**: planetary-system situational awareness — orbits/phases, planets & moons, formation positions, supply; **visible, not accurate** (everything is scaled-up fakes); UI/labels/clicking/zooming all come free from RimWorld ⇒ cheap & stable.
- **Tactical = PFView**: meter-level **true** geometry — attitude, formations, docking, pointing, burn/maneuver previews, atmosphere shell & surface (detail lives in textures so it's visible) ✓; cost is managing its own window (UI/interaction).
- **Specialized View Windows = Auxiliary**: existing precedents — 3D battle view (`Window_SpaceBattleView3D`), transfer console (map `Window_Transfer`), bake/batch panels in debug tabs; and future dedicated previews like "special ship building rendering" ⇒ single-purpose, outside main loop.

**⚠ One refinement needed (the gap in the "reference frame" cell)**: **"Surface/low-altitude close-up" currently has no home** — it needs both **meter precision AND body-fixed frame**: PFView is meter-accurate but **inertial** ⇒ near the ground, terrain whizzes by at 523 m/tick (523 m/frame at 1× speed), unwatchable.
⇒ Fix isn't adding a 4th cell; it's **making PFView's reference frame "selectable by scene"**: **it owns camera + scene, so swapping frames is just multiplying the scene by a rotation** (inertial for orbit/maneuver scenes; body-fixed for surface/hover/docking scenes) ⇒ "Tactical" now covers surface close-ups too.

**⭐ Supplement 4 (user rephrased: "if PFView rendered planets the world-view way, would it stop jittering up close?") — No, fails both ways, proving the original design right.**
- **① Basis: jitters.** World view planet geometry (`PlanetLayer` tile mesh, vertices at radius 100 units = 5e6 m, ULP ≈0.6 m) ⇒ zoomed to tens/hundreds of meters, ground jitters/smears at **0.6 m steps** (same wall as "lowering world camera": **geometry lives in world basis**).
- **② Granularity: no detail exists.** World view planets are "**flat tiles tens of km wide + per-tile biome textures**", **no sub-tile geometry** (RimWorld doesn't model intra-tile relief) ⇒ close up you just see flat slabs, jittering or not.
- ⇒ **Proof by contradiction**: **PFView's current path (coarse geometry: smooth sphere / all detail in textures) is the exact right answer for "meter-accurate, jitter-free"** — detail lives in **texture pixels** (free from world-basis float granularity and naturally represents sub-tile mountains/rivers/roads), geometry stays coarse (sphere vertices at 5e5 units, 0.6 m precision is irrelevant for a 5000 km sphere), while **camera & ships sit in a "small basis near the group"** (meter-accurate).
  ⇒ **"Detail in textures, coarse geometry, re-based scene" form one indivisible trio**; putting detail in geometry forces vertices back into world basis ⇒ jitter + no detail. That's why "world view can only ever scale up & fake".

**⭐ Supplement 3 (user asked: "can we guarantee zero jitter?") — Layered answer: geometry/depth can be guaranteed zero; time only pushed below visibility; LOD & UI consistency require design.**

- **① Geometry (float) — guaranteed zero**: In world frame at \|pos\|≈112 units, float ULP ≈0.67 m (2 m parts jitter 30%). Fix: **local (floating) origin** — subtract positions in **double** (`DVector3`) before casting to float (PFView's `AbsToView` already does this: double subtract ⇒ small value ⇒ full precision). With this ⇒ **ship-side jitter = float limit on small numbers (~1e-7 m), effectively zero** ✓.
- **② Depth (z-fighting) — guaranteed zero**: Near tier near=50 m / far=3000 km ⇒ ship part δz≈**0.1 mm**, near planet surface ≈**190 m**, horizon ≈**10.7 km** (one tile is 25 km); surface scenes can tighten near to ~5 m (planet surface δz ≈1 mm). **With proper tiering, no flipping edges exist** ✓.
- **③ Time (discrete physics) — cannot "guarantee zero", only push below visibility**: Physics steps discretely per tick (LEO 7 km/tick; velocity changes under thrust/atmosphere). Requires **render extrapolation**: extrapolate each rendered object analytically by velocity (ideally acceleration) from `physicsTick` to current frame — **projectiles already do this** (comment states: "do not depend on discrete 2-tick step points"). ⚠ Edge case: residual error under high acceleration/angular rate (sub-pixel to pixel); **camera must extrapolate to the same timestamp**, otherwise camera–ship delta = jitter.
- **④ Tier switch / seams / UI consistency — cannot guarantee zero, only design to hide it**: Near↔far switches cause a one-time pop (suggest cross-fade, or switch only when frames nearly match);
  ~~cleaner to avoid two cameras and let the world camera descend beside the ship~~ ⛔ **retracted** (see earlier correction: world camera+scene belong to RimWorld, descending without re-basing gets eaten by 0.64 m float step; UI/icon consistency still matters, but not enough for single-camera).
- **⭐ Bonus dimension: surface scenes inherently belong to body-fixed frame**. World view is **body-fixed** (ground still ✓); PFView is **inertial** ⇒ **viewing a ship near the surface in PFView makes ground rush by at (523 m/tick; at 1× speed = 523 m/frame ≈ 31 km/real-sec — earlier "31 km/s" was a slip, true value = ωR = 1.047e-4 × 5e6 = 523 m/physics-sec)**
  ⇒ **Beyond "two scale tiers" there are "two reference-frame tiers"**: orbital close-up belongs to PFView (inertial, true orbital geometry); **surface/low-altitude close-up needs "meter accuracy + body-fixed"** — world-view overlay can't do meter accuracy (scaled-up fake), so it belongs to **"PFView selecting reference frame by scene"** (owns camera+scene ⇒ frame swap is one scene rotation), not "world-view overlay" ⛔ (prior wording was wrong, corrected per finalized split) ✓.
  ⇒ Summary on "zero jitter": **LEO, coasting or gentle maneuvering, single tier ⇒ guaranteed (geometry+depth+time all contained); cross-tier switches or hard maneuvers ⇒ no zero-jitter guarantee, only "imperceptible".**

**⭐ Supplement 2 (user asked directly: "can we accurately render both a 1 unit = 50 km planet and our tiny ship in world view simultaneously?") — Yes.**

Numbers (world view scale: 1 unit = 50 km; ship 40 m, parts 2 m; ship in 400 km LEO):
**Stack a "meter-scale camera hugging the ship" onto the existing world camera** (camera ~300 m from ship ⇒ 0.006 units):

| Item | Value | Precision (δz = d²/(near·2²⁴)) | Reference |
|---|---|---|---|
| near / far | **50 m / 3000 km** (0.001 / 60 units) | — | Horizon at 400 km ≈2030 km < 3000 km ⇒ **entire visible planet fits in one camera** ✓ |
| Ship parts (2 m) | d ≈ 0.006 units | **≈0.1 mm** | Part 2 m ⇒ 20,000× margin ✓ |
| Planet surface (near) | d ≈ 8 units | **≈190 m** | Tile 25 km ⇒ 130× margin ✓ |
| Planet limb (horizon) | d ≈ 60 units | **≈10.7 km** | Tile 25 km ⇒ still sufficient ✓ |
| Sky / stars / sun | — | — | **Not in this camera**: stays on skybox layer (separate far) ✓ |

**Two required techniques**: ① **Ship drawing uses "floating origin"/local coords** (at \|pos\|≈112 units in world frame, float ULP ≈0.6 m ⇒ drawing directly jitters ~0.3–0.7 m = 30% of a 2 m part; local coords avoid it — **how PFView already draws**: render origin = group, parts use `eVp + gRot*pv`); ② **No depth comparison between near and far tiers** (depth isn't comparable across cameras) ⇒ seams handled by **geometry/draw order** (and with near tier's far=3000 km containing the entire visible planet, seams never hit the planet).

**⇒ So what's impossible isn't the scale gap, it's "the existing world camera"**: its near = 2 units = **100 km** (a ship 300 m away is completely clipped) and min altitude is **1250 km AGL** (always ≥1000 km from ship) ⇒ it can never see a meter-scale ship.
**⇒ What "yes" requires = stacking a meter-scale camera on top (= Option A), whose content = what PFView currently renders** ⇒ difference is solely **host**: PFView is an independent window (own RT + custom UI + full input control); world-view overlay injects into RimWorld's world render loop (world camera owned by RimWorld, other mods mutate it, UI must yield).
**⇒ One-liner: accurate rendering is possible with huge margin; it's purely a feasibility question of "moving PFView's camera into world view" — technically feasible, remaining issues are engineering & product choices.**

**⭐ Supplement 1 (user stressed: "we originally split out PF because the scale gap was too huge") — "does camera stacking solve the scale gap?" splits into two sentences:**

- **The solvable half: one camera cannot hold two scales.** Splitting near/far tiers (separate near/far + draw-order/composite) eliminates depth precision and clipping issues — that's Option A, and the essence of KSP's "scaled space / local space". **This repo already has half a proof**: `ShipMapBackgroundCamera` (hugging the world camera under the ship with near pulled down to 0.01 units) is a "meter-scale near tier inside world view" ✓.
- **The unsolvable half: the true scale really differs by 7 orders of magnitude.** Cameras only set "projection and depth precision"; they **cannot change true ratios in the coordinate system** ⇒ two inescapable consequences:
  ① **"Seeing a ship from orbit" always requires scaling up & faking** (world view 1 unit = 50 km: 40 m ship = 0.0008 units; existing marker 28–84 units = 1400–4200 km fake object) ⇒ overlay just swaps the fake's **appearance** from block to model;
  ② ⇒ ⚠ **Overlay view shows a "toy", not "truth"**: at that scale, **two ships 60 m apart and two ships 6 km apart overlap identically** (60 m = 0.0012 units) ⇒ **judgments requiring accuracy (docking / formation / spacing / pointing) must always live in the meter-scale near tier**.
- ⇒ **Conclusion**: **PFView's reason to exist isn't refuted — it's sharper**: not "world view can't stack cameras", but **"a second scale tier is mandatory"**. Moving the near tier into world view later would just be **re-hosting the same thing** (technically equivalent; operationally couples complexity: RimWorld owns world camera, other mods touch it, UI must yield).
  **One-liner: camera stacking solves "fitting it in", not "scale gap"; overlay solves "visible", not "accurate".**

**Relationship to PFView**: Not either/or, **two scale tiers** — world-view overlay = scaled-up model (global situation, visible & clickable); PFView = true-scale close-up (detail/maneuvers/atmosphere & surface bakes). Both **share the same "ship model renderer"** (frame-agnostic), differing in frame conversion / scaling / interaction.

#### 7. Master Visual Gap Inventory (2026-10-11 · Consolidated Single Reference)

> Sources: this doc §2.A–D / §5 / §6 + handoff `交接-20261012-渲染线-…md` §3.3 + `PFView-and-Visuals-Remediation-Plan-20261002.md` V-0…V-6 table + 2026-10-11 new findings (marked NEW).
> **Five buckets**: A Eyes-only · B Named & undone · C Newly found this round · D Blocked on prereq/tool · E Pending parameter rulings.
> ⚠ **These buckets A–E are NOT the same as §2's "workstreams A–D"** (§2 = work areas/schedule; this section = gap nature) — cite as "§7 D" to avoid collision.

##### A. Done, Just Needs "Eyes" (Verify Once to Close)

> ✅ **User checked 2026-10-11: looks good ⇒ all six items closed** (confirmed visual result of all 3 changes: shell layering / vanilla sky disabled / icon max-only clamp).
> ⚠ **One accepted trade-off**: atmosphere shell drawn before planet ⇒ **18% blue haze over planet disk is gone** (sky & limb unchanged) ⇒ `PFViewLayers.AtmosphereShell` **stays 1950**; "switch back to 2900" removed from backlog.

1. **PFView sun disk + starfield + layered atmosphere shell** (11:10 build: limb flicker just fixed) — check: orbiting/zooming shows **no limb flicker**; trade-off: **18% blue haze over disk is gone** (reverting is one number).
2. **World-view sun & starfield** (in since 10-09) — **never reported**: sun should match planet day/night; ~100 soft star points.
3. **"Two suns in world view" fixed** (10:43 build) — check: landed/low-altitude, entering map-backed formation background, the larger vanilla sun and soft star blobs are gone.
4. **Map-backed formation background rotates with deck** (10-09) — never reported.
5. **PFView V-0/V-1/V-2 batch** (`2B69A380…` / `3F9E10A4…`) **in-game checklist never run** (plan doc §8).
6. **Atmosphere tuning batch** (shell opacity 0.18 / haze 0.3 / terminator 0.15 / hard outer shell edge) — never reported.

##### B. Named, Explicitly Undone

1. **Interaction gates (= V-4 = original §2.C)** — **✅ Landed (2026-10-11 12:51 · DLL `1B922428…`)**:
   **Radar/jammer power-on Gizmos ✓** (on `CompActiveRadar`/`CompJammer` buildings; player gate = **ship faction**, placed in new `ShipBuildingUI`) ·
   **3 beam modes + manual dir (6-way) / track target UI ✓** (manual dir uses `GetThrustAxisSystem` — same frame conversion as main thrust axis) ·
   **Target list Live/Shadow ✓** (pure core `TargetListCore.PhaseSuffix` + `SensorManager.PlayerPhaseSuffix`; wired to 5 lists, **3 of which also gained missing admission filtering** — previously listed undiscovered enemy ships) ·
   Build entry **passed offline check** (3 Defs have `costList` + `Power` category, zero research prereqs in XML) — **in-game reachability pending check**.
   Acceptance steps = restore point `_backups/20261011-1251-ew-interaction-gates-1B922428/说明.md` §二 (share same game run as D-1 eye check).
   ⚠ **Follow-up (13:06, DLL `0508554C…`)**: User reported "can't see beam cone" ⇒ ① beam cone **no longer skipped by dev ground-truth toggle** (draws my own radar pointing) ·
   ② added **`[波束锥]` rate-limited readout** (logs explicit reason when not drawn: powered off / `RadarCap` null / all culled) ·
   ③ power-on toggle logs + group info panel "认知:" line adds `· 波束 X°/Ykm（开机）` ⇒ restore point `_backups/20261011-1306-beam-cone-readout-0508554C/`.
   ⚠ **Second follow-up (13:17, DLL `472C2E92…`)**: Log proved "**it IS drawing** (84 cone pts / 84 visible)" ⇒ root cause = **dots too small** (1.1 units = ~1/25 of icon, 3–5 px on screen) + α 0.45 ⇒ raised to **3–9 units + α 0.8**; also added **true viewport check** (cone apex coords) to the "visible" readout that previously only checked planet occlusion ⇒ restore point `_backups/20261011-1317-beam-cone-visible-472C2E92/`.
   ✅ **User confirmed on the spot "I see it now"** (same log line dot size 6.1 units = only diff from prior build ⇒ root cause confirmed bitwise).
   **Verified in this group**: radar power-on · 3 beam modes (incl. track-target picker, log `G1 跟踪目标 → G2/G3`) · beam cone visible; **still pending**: build menu reachability · jammer power-on · target list Live/Shadow · piggybacked D-1 eye check.
   *(Original note kept: `ActivePingEnabled` / `JammingEnabled` / `RadarAim` **all existed in state with zero player entry points** ⇒ **player couldn't touch them**.)*
2. **PFView panel consuming endurance readout** (`GetGroupEnduranceReport`) — atmosphere line prepared the API, UI hasn't hooked it up; explicitly "belongs to visuals line".
3. **World-view overlay ship models + far-icon/near-model LOD + left-pane select/focus** (§6 proposal) ⇒ **⛔ User changed mind 2026-10-11: entire item canceled** (see §6 rationale: 0.64 m float basis · detail in textures not geometry · world view can only scale up & fake). **Canceled with it**: overlay toggle · far-icon/near-model LOD · left-pane select/focus ("unclickable" confirmed not an issue).
   ✅ **Landed (2026-10-12 19:23 · DLL `40351C3A…` · ⏳ pending check)**: **PFView reference frame selectable by scene** —
   inertial (default/orbital) / **body-fixed** (surface/low-alt: whole scene multiplied by "abs→body-fixed" rotation ⇒ **ground stationary**) / **auto** (by camera altitude, threshold `max(atmosphereThickness/2, 100 km)`);
   toolbar cycles "参考系: 自动/惯性/固连"; `AbsToView` = **sole frame-conversion gate** (all positions route through it) + rotation/attitude/sun dir left-multiplied by same rotation;
   ⚠ same batch fixed guaranteed false-red self-test (fed unconverted rotation, compared in ECI frame). Details: render handoff §0 block 30; restore point `_backups/20261012-1923-pfview-frame-select-40351C3A/`.
4. **Root cause of "other spacecraft flicker like teleporting left/right"** — **✅ Diagnosed & fixed (2026-10-12, DLL `4CA361B8…` · ⏳ pending check)**:
   User test (10-11 evening) narrowed it to: "**size/shape unchanged, whole position jitters**" ⇒ **not** LOD switching and **not** depth;
   true root = **stepped render clock** (physics tick derived from integer `TicksGame` ⇒ fast relative motion steps cell-by-cell at frame rates above tick rate).
   Fix = **continuous render clock** (`TimeScaleManager.GetRenderTick()`: physics tick + sub-tick phase) + updated all consumers (PFView + world view) + velocity extrapolation for integrated orbits ⇒ render handoff §0 block 28 / §4 item 27; restore point `_backups/20261012-1240-render-clock-continuous-4CA361B8/`.
   *(Original note kept: representation/size jump at `PartRenderDist = 300 km` was a candidate — now ruled out; "LOD tiering" remains a future option.)*
5. **Special ship building rendering** (engines / EW buildings / turrets) — user noted "keep in mind".
6. **Remaining detail checklist items**: elevation texture (elevation field for subtle plain relief) · biome boundary softening · macro noise.
7. **V-3 Cognition visualization inside PFView (second channel)**: V-2 covered the world layer; PFView side undone.
8. **V-5 Perf & old debts (PFView side)** + **V-6 Spacecraft management window V4–V6** (separate schedule, on "out of scope" list).
   ⏳ **User requested registration 2026-10-12: render-line optimization review** ("our rendering changes should consider optimization, log it first") — **discuss after finishing pending items in ①**; candidates and measurement conventions in render handoff §3.3 "registered / pending" (most likely unbatched item = **beam cone: 84 DrawMesh/cone/frame**; starfield is already batched on both sides, don't chase it).
9. **`PF_Toon` live**: awaiting one Unity 2022.3.35f1 AssetBundle build (no Unity on this machine) ⇒ toon outline visuals not active yet.

##### C. Newly Found This Round, Not Yet Logged (NEW)

1. **PFView camera can dive inside the planet** (user log proved `相机 h=-4250.6 km`): **sky α saturates at 100%**, planet surface is single-sided so invisible from inside ⇒ player sees "sky suddenly turns solid blue".
   ⇒ **User ruling (2026-10-11): ignore for now** (logged, don't re-propose).
2. **Orbit-line sample rounding**: `cachedRenderTick = (int)Math.Round(tick)` (orbit-line sampling only) ⇒ **checked 2026-10-11: invisible, no action needed**.
   Reasons: ① lines are drawn for **celestial bodies** (planets/moons by `bodyId`), **not ships** ⇒ "line separates from ship" doesn't apply; ② half-step displacement is tiny relative to orbital radius (Moon 790 m / 8e7 m = 0.001%; Earth 6.4 km / 1.2e8 m similar; Moon radius 1.5e6 m ⇒ 790 m is 0.05%) ⇒ invisible; ③ world view uses **exact** tick (`PhysicsTickNow = GetPhysicsTickSafe`, unrounded).
   ⚠ **When this becomes real**: if we ever draw a **ship's own orbit line** in PFView (close-up, 1 unit = 10 m), half a physics step = 3.5 km = **350 view units** ⇒ must use the **same tick** as the ship then.
3. **Root cause of "unclickable"** ⇒ **User ruling (2026-10-11): problem does not exist** ⇒ **retracted** (no screen picking, no hit-radius change); pending check in §6 voided.
4. **World-view marker size bounds** ⇒ **User ruling (2026-10-11): "change icon to max size only, no min size"** ⇒ **landed (12:12 build)**:
   `scale = Clamp(sqrt(h/850), 1, 3)` → **`Min(sqrt(h/850), 3)`** (dropped floor, kept 3× cap = 84 units).
   At closest altitude (125 units), icon shrinks 28 → **10.7 units** (~**24%** of screen height vs **65%** filling view before); zoomed out still capped; perceived size ∝ **1/√h** (shrinks with distance).

##### D. Blocked on Prerequisite / Tool (**Only Two Left: One Pending Ruling, One Pending Tool**; D-1 Landed 2026-10-11)

**D-1 ✅ Landed (2026-10-11 12:31 · DLL `3A1E1847…`) · Extract "ship model drawing" into scene-agnostic static helper** — zero-behavior-change refactor (no game run).
- **Landed shape**: `PFView/ShipModelRenderer.cs` (new) = **part boxes / heading bar / map relief**, all inputs explicit (view-space pos · rotation · scale · material · layer · `MaterialPropertyBlock` · mesh · meters→view factor); three PFView call sites (`DrawRuntimeParts` / `TryDrawMapRelief` / `DrawHeadingBar`) reduced to **thin adapters** — resolving window state only, while draw logic and matrix assembly live in the renderer.
  Original design rationale below (executed as written):
- **Before**: Ship-drawing code lived **on the PFView window itself** (`MainTabWindow_PFView.DrawRuntimeParts` / `TryDrawMapRelief` / `DrawHeadingBar`), tied to PFView private state and implicit conventions (`matBlock`, `ToonMat`, `SceneLayer`, `debugScaleParts`, plus the unstated contract "positions already converted via `AbsToView`, unit = meters×0.1").
- **What to extract**: A **static renderer** (`ShipModelRenderer`) with fully explicit params — decoupling **"what to draw"** from **"where & at what scale to draw"**: draws boxes/relief from given matrices, **never touches window state, contains no frame or scale assumptions**.
- **Why it blocked 3 items**: World-view overlay, special ship buildings, and far-icon/near-model LOD all need to draw the same ship in **another view / scale / frame**. Without extracting, we'd **copy PFView draw code 3 times** (3 sources of truth, violates red line) and **probably copy frame conventions wrong** (just happened this session).
- **Deliverables & acceptance**: ① `ShipModelRenderer` exists and **PFView output is bitwise identical** (same matrices/materials/layers) — **✅** (multiply order and color/outline constants moved verbatim; gate 11/11 green, warnings 531 zero new);
  ② One **pure test** pins part-matrix assembly — **✅ 5 cases landed** (`ShipModelRendererTests`: pos = pivot + rot×offset / size = box × meters→view × scale / rot affects offset only not size / "scale parts" multiplier / floor clamp & edge; integration 206 → 211).
  ⚠ New empirical fact: **`Matrix4x4.TRS` is also an ECall** (throws headless) ⇒ pure arithmetic seam = `PartViewTransform` (matrix constructed in-game only);
  ③ Eyes: ship & relief look identical in PFView — **piggyback next visual run** (zero behavior change, no dedicated run).
- **Schedule**: Foundation (zero behavior change), insertable before any batch; actual use awaits B3/B4.

**D-2 ✅ Landed (2026-10-12 12:59 · DLL `E13154E5…` · ⏳ pending check)**: User ruled "**do it: draw live layer (with night lights)**" ⇒ settlements are **not baked**, drawn live per frame in PFView (pure core `PFViewSettlementLayer` + renderer `MainTabWindow_PFView.Settlements.cs`; ground placement shares TRS with bake patch; muted dots by day / warm yellow lights by night; toolbar toggle "定居点"; readout `[PFView·定居点]`) — see render handoff §0 block 29; restore point `_backups/20261012-1259-settlement-layer-E13154E5/`.
   ⚠ **Increment 1 (13:10, `0EA860EE…`)**: User saw "only half a circle" + requested "dot → diffuse noise, light scaled by faction tech, pre-bake noise texture to save CPU" ⇒ ① lift along outward normal by `0.6×size` fixes half-circle; ② diffuse noise texture (2-level noise, deterministic hash, 64²+mip, **generated once**); ③ 8-tier `TechIntensity` scales brightness ⇒ 10 cases (integration 221); restore point `_backups/20261012-1310-settlement-noise-tech-0EA860EE/`.
   ⚠ **Increment 3 (13:23, `A932949F…`)**: User saw "still a dot, difference barely visible, spread over a ring of tiles and make crisp" ⇒ **cells 8×8→5×5** (~8 px/cell, structure visible vs ~3 px blurring into a dot) + **plateau+fast-falloff coverage** (whole patch lights up) + **marker 2→3 tiles** (center + ring) + **sharp light dots** (edge band only 12% of radius) ⇒ 16 cases (integration 227).
   ⚠ **Increment 4 (19:05, `1DFE2804…`)**: User saw "patches always face me; should lie flat on surface without occlusion; diameter ×4" ⇒ ① billboard → **tangent plane** (local +Z = outward normal); ② geometric lift `TangentLift = 2×s²/(4R) + R×5e-4`; ③ marker **3 → 12 tiles** (= diameter ×4, 600 km on Earth scale).
   ⚠ **Increment 2 (13:17, `0543BA50…`)**: User specified "**express tech difference via noise coverage area, density, and brightness**" ⇒ `CoverageFor`/`DensityFor`/`LightAlphaFor` 3 axes; **one pre-baked texture per tier** (8 distinct textures, zero per-frame cost); color-temp shift dropped (fixed warm yellow at night) ⇒ 13 cases (integration 224); restore point `_backups/20261012-1317-settlement-tech-axes-0543BA50/`. *(Original scoping text below.)*

**D-2 (awaiting decision) · Dynamic content ownership**: Settlements (incl. night city lights) — **don't bake, draw live in PFView**? Not distance-LOD, rather "**dynamic data stays out of static maps**"; source = `Find.WorldObjects.Settlements` (dozens, negligible per-frame cost). **User to decide**: build or not, night lights or not.

**D-3 (awaiting external tool) · `PF_Toon` AssetBundle**: Toon outline visuals require a Unity 2022.3.35f1 build (no Unity installed here) ⇒ wait only, occupies no schedule.

##### E. Pending Parameter Rulings (Knobs Ready, Numbers Needed)

- Sun size mismatch between views (world view ≈4.1° / PFView 1.43°) — unify requires picking which side to match.
- Star appearance (`StarDrawSize` / curve) · atmosphere shell opacity (0.18) / haze (0.3) / terminator width (0.15) / whether to soften hard outer edge.
- Whether subtle mountain relief (0.08, range 0.05–0.22) is enough · river/road thickness (0.8/0.6) · riverbank outline or not · road layer color.
- VRAM: DXT1 (saves another 6 MiB) yes/no · default for overlay-model toggle (suggested off).

**Recommended next order** ("low cost × high reward"; updated 2026-10-12: Group A closed · overlay canceled · D-1 / B1 / B4 landed):
**① One pending ruling left** (**D-2 & "reference frame by scene" both landed**): **Group E visual knobs** →
**② ⏳ Render-line optimization review** (registered by user 2026-10-12, discuss after ①) →
**③ Parked backlog** (§7 B2 panel endurance · B5 special building visuals · B6 detail leftovers · B7 V-3 PFView cognition visuals · B8 V-5/V-6) — user sets schedule.


---

*Material index: handoff `Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md` · design doc `视野与电子战机制设计-20260914.md` (§11.9) · implementation plan `视野与电子战实施计划-20260915.md` · legacy master table `Final-Plan-20260926.md`*
