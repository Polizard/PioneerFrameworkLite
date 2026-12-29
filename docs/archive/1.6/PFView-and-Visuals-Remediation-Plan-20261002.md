> [English Translation](#english-translation)

# PFView 与视觉 · 修缮方案（2026-10-02）

> 性质：计划稿（默认不入库，与仓库根其他计划稿同）。**本件取代**《Visuals-and-Player-Interaction-Status-20261012.md》的 **§2.B（视觉）与 §2.C（交互）**——那两组的条目全部并入本件的批次表。
> 依据：①《PFView 现状调查报告》②《绘制链与 EW 读入口调查报告》（本日现场调查，全部结论有 文件:行 证据）③ 既有设计稿《航天器管理界面-视觉风格规划》（V1–V3 已落地 = **PFL 视觉语言基准**，本方案直接沿用其调色板/装饰库/栅格纪律）。
> 定性：**视觉 = 验收仪器，不只是装饰**。本阶段的成功标准是"已算对的东西能被看到、被操作"，不是"好看"。

---

## 0. 总纲：两条通道 · 三层目标

**两条绘制通道（现状即如此，不是选择）**：

| 通道 | 实现 | 角色 | 打开频率 |
|---|---|---|---|
| ① 世界地图层 | `Base/Debug/SpaceGroupVisualManager.cs`（1530 行，Harmony 补丁类，**世界层唯一注入点**） | 日常**态势**：谁在场、我知道什么 | 常开（每帧） |
| ② PFView | `PFView/MainTabWindow_PFView.cs`（1692 行，全屏 RT+相机） | **详查**：这一组在干什么（姿态/轨道/部件/读数）+ 操作 | 按需打开 |

**三层目标**：

- **L1 判据层**（已有）：一键全测 42 条 / 闸门 11 步——回答"算得对不对"。
- **L2 态势层**（本方案）：世界层画出认知层——回答"**我现在知道什么**"（Live/Shadow/假接触/波束/干扰）。
- **L3 详查层**（本方案）：PFView 修缮 + 认知图层进 3D——回答"**这一组具体怎么样**"。

> ⚠ 纪律：视觉层**只读认知层**（`PlayerCanSee` 统一准入），不得成为"看真值"的旁路；真值只经 dev 开关 `DebugShowGroundTruth`（对照用，消费点已就位 `SpaceGroupVisualManager.cs:291/:946`）。

---

## 1. 诊断：现在"狗屎"在哪（有证据的问题清单）

### 1.1 PFView（`MainTabWindow_PFView.cs`，1692 行单体类）

| # | 问题 | 证据 |
|---|---|---|
| P1 | **无页面/面板抽象**；编队与星系选择是 FloatMenu 弹窗，没有常驻列表——"一览"能力为零 | `:1318-1346`（ShowGroupMenu）/`:1348-1362`（ShowSystemMenu） |
| P2 | **无平移**：`camFocusOffset` 只读不写，相机只有 yaw/pitch/distance 轨道式 | `:487/:616` 只读；仅 `:528` 置零 |
| P3 | **无布局系统**：所有矩形写死（标签 600×30、按钮 120×25、信息面板 280px） | `:1397-1398`、`:1220-1241` |
| P4 | **颜色 14+ 处写死**（背景/行星/编队/主推棒/部件/射弹/轨道线/边缘指示），**完全不经 PFL 调色板** | `:241/:381/:787/:887/:953/:977/:1014/:1049/:1064/:1078/:1114/:1306`；全库只有 `Window_SpacecraftManagement` 用 `SpacecraftUIPalette`（另两文件） |
| P5 | 每帧分配：`DrawInfoPanel` 每帧 `new List` ×2 + `GetGroupWeapons` + 多处 `string.Format` | `:1376-1377`、`:1422-1446` |
| P6 | 逐 part `DrawMesh` 无缓存/无合批；轨道线 GL 每帧重建 | `:963-980`、`:1101-1142` |
| P7 | 死资源：`planetTerrainMat` 创建后从未使用 | `:285-288` |
| P8 | **ToonOutline 描边模块完整但被测试强制"不许接线"**（预留模块，AB 已存在） | `PFView/ToonOutline/` 4 文件；`PioneerFramework.Tests/PFViewOutlineIntegrationTests.cs:88-120/:147-165`；`1.6/AssetBundles/pfview_outline_{win,linux,mac}` |
| P9 | 旧账：`M3-5 描边渲染验证`、`L-2 轨道绘制缩放复核` | `DesignNotes/TODO.md:23/:98` |

**注意**：PFView 与本仓库另一窗口 `Window_SpacecraftManagement`（地面航天器管理，6 页，V1–V3 视觉已落地）**不是同一个界面**；设计稿里的 V4–V6 重构（ISpacecraftPage / 指纹缓存 / PreOpen-PostClose）针对的是后者，两者都未做重构。

### 1.2 世界地图层（`SpaceGroupVisualManager.cs`）

| # | 问题 | 证据 |
|---|---|---|
| W1 | **认知层零表达**：影子/假接触/识破/波束/干扰一个都没画；假接触不在 `groups` 里，世界遍历永远看不到它 | 绘制主循环 `:288-293`；`SensorManager.cs:85-95`（假接触唯一读法 = `AppendVisible`） |
| W2 | 图标**不带文字标签**（`label` 参数收了没用） | `DrawOrbitMarker :910` |
| W3 | 面板 320×500 固定、无分区视觉；逐帧 `string.Format` | `:59-60/:1012-1024`、`:1085` 等 |
| W4 | **常态性能尖峰就在这条路的"轨道绘制"**（唯一已知来源）：平均 98–299 µs/帧、最慢 **11.1 ms**；每帧轨道点 14–60 次、轨道线最多 1200 条；逐点一次 `DrawMesh`、圆轨采样每次 `new List`（注释明说不缓存） | 10-01 游戏内读数；`:809-810`、`:708`、`:338` |

### 1.3 数据面已就绪（只差画——这是本方案能开工的前提）

| 要画的 | 读法（现成） | 备注 |
|---|---|---|
| 影子接触（记忆 + 不确定度） | `SensorManager.AppendVisible(faction, List<Contact>)` `:352`（**全量读唯一形态**，勿引入 IEnumerable）；相位 `ContactPhaseOf :466`；σ `Contact.positionSigma`、`ContactMemory.SigmaAt :136` | 外推口径：`ContactCore.cs:149-152` 明说 `CoastedPosition` 只给制导；**画面先画"停在最后已知点 + σ 圈"** |
| 假接触 / 识破标记 | 同 `AppendVisible`（`decoyId`/`isDecoy`；假接触**不在 groups**） | 样板：`SensorAmbushDemo.cs:312-327` |
| 波束锥 | 群级直读：`RadarCap :205` + `RadarBoresight(physicsTick) :248` + `RadarBeamContains :285` | 无需新接口；**无现成三角扇画笔，需新写**（材质/层口径照 `:84-89`） |
| 干扰效果（"我在被干扰"） | `JamStrength`/`JammingEnabled`（群级）；**`J_eff` 现在是 `SensorManager.cs:211-218` 的方法内局部量——要给视图读数需加只读快照** | 唯一需要"动生产代码"的一项 |

**现成画笔（全部 `private static` 在 SpaceGroupVisualManager 内，用前改 internal 或照抄）**：`DrawGroupIcon :657`、`DrawOrbitPath :794`、`DrawManeuverNode :817`、`DrawOrbitMarker :910`、`FillScaled :783`、`ToView :617`、`IsViewPosVisible :640`、材质 `iconMaterial :84` / `orbitMarkerMaterial :88`；面板件 `DrawPanelBackground :1049` / `DrawSectionTitle :1062`。

---

## 2. PFView 目标状态（信息架构提案）

**现状** = 全屏 3D + 右上 3 按钮 + 右下 280px 面板 + 左上提示；无列表、无平移。

**已定案（裁定①，2026-10-02）**：文字读数 UI 堆左侧；**下边缘中央 = KSP 式姿态球**；**右侧 = 以当前选中编队为中心的雷达界面（只显示，用认知层数据；暂不做功能）**；3D 视图居中，`uiBlockRects` 随分区自动登记，拾取/命中沿用"先画 UI 再收输入"的既有纪律。

```
┌────────────────────────────────────────────────────────────────────────┐
│ 工具条   [星系 ▾] [编队 ▾]  │  [雷达开机] [干扰] [波束 ▾]  [复位 R]    │
├────────────────┬─────────────────────────────────┬─────────────────────┤
│ 文字堆（左）    │                                 │ 雷达（右 · 只显示）  │
│  · 编队列表     │                                 │ 以选中编队为圆心：   │
│  · 接触列表     │          3D 视图 (RT)            │  ├ 距离环           │
│    （Live/      │   轨道线 + 波束锥 + 影子/假接触   │  ├ 接触 blip        │
│      Shadow）   │                                 │  │ （Live/Shadow/假）│
│  · 选中组读数   │                                 │  └ 不响应输入、      │
│    姿态/轨道/   │                                 │     不发命令        │
│    武器/EW      │                                 │                     │
├────────────────┴────────────────┬────────────────┴─────────────────────┤
│ 状态条：相机/时刻/帧             │      ◯ 姿态球（下边居中，KSP 式）     │
└─────────────────────────────────┴──────────────────────────────────────┘
```

**交互（V-1 落地）**：滚轮缩放（有）· 右键旋转（有）· 左键点选（有）· **中键（或 Shift+右键）平移（新）** · 双击列表项聚焦该组（新）· 列表↔视图选中联动（新）· R 复位（有）。

> 雷达"只显示"= 不响应输入、不发命令；数据走认知层（`AppendVisible`）；方位基准提案 = 该编队**顺行方向**为 12 点钟（实现期确认）。

---

## 3. 施工批次（V-0 … V-6）

**V-1/V-2 动的是两套互不相干的文件（PFView / SpaceGroupVisualManager），可并行开发、攒进同一轮游戏验收**（纪律：每轮游戏至多一次运行请求）。

### V-0 地基（零行为变化，不占游戏轮）
- **共享装饰工具**：`GroundAssembly/SpacecraftUIDecor.cs` 移入 `Source/PioneerFramework/UiKit/`（命名空间 `PioneerFramework.UiKit`——**不用 `UI`**：那会让 `PioneerFramework` 树里的 `UI.screenWidth` 被同名子命名空间截胡；`Window_SpacecraftManagement` 同步改 using）——PFView 复用 L 角标/分割线/网格等程序化装饰；`DrawDivider`/`DrawCardBackground`/`DrawWindowBackground` 加**显式颜色重载**（旧签名行为不变）。
- **新建 PFView 灰度调色板**（裁定③）：`PFView/PFViewPalette.cs`——全灰度、`G(v)` 构造保证 R=G=B：屏底 `#0A` / 面板 `#14` / 高亮 `#1C` / 网格 `#24` / 分割 `#3A`；文字三级 `#E6 / #9A / #5C`；**强调 = 明度 + 反白**；**状态 = 符号（✓ ✕ ◐ ◌）+ 明度差**；禁彩色。**地面窗彩色调色板原样不动**。
- PFView 拆类：`MainTabWindow_PFView.cs` 按职责拆 partial 文件（渲染 / 交互 / 覆盖层 / 面板），**只搬家不改逻辑**。
- 清死资源 `planetTerrainMat :285-288`；把写死颜色/尺寸集中为常量表（先不动外观）。
- **判据**：闸门 11 步全绿 + 交付 DLL 行为零变化（对拍）；不需要游戏轮。

### V-1 PFView 结构修缮（首要 · 布局三件套 + 交互）
- **V-1a 布局与左文字栏**：分区矩形系统（含 `uiBlockRects` 自动登记）；左侧文字堆 = 编队列表 + 接触列表（读 `AppendVisible`）+ 选中组读数（现 `DrawInfoPanel` 内容搬入）；工具条收敛现有按钮。
- **V-1b 姿态球（下中，KSP 式）**：姿态三联 + 顺行/逆行标记 + 主推轴标记；数据 = `CurrentOrbit.rotation` / 速度矢量 / `GetMainThrustWorldAxis`；实现期定"小 RT + 球网格"或"2D 投影"。
- **V-1c 雷达（右，只显示）**：极坐标，圆心 = 选中编队，方位基准 = 顺行方向（实现期确认）；距离环 + 接触 blip（Live/Shadow/假，灰度下用符号/明度）；不响应输入。
- **V-1d 交互**：中键（或 Shift+右键）平移；列表↔视图选中联动；双击聚焦；R 复位保持。
- **判据（游戏轮）**：① 五区就位（文字堆在左 / 姿态球在下中 / 雷达在右）② 列表可选且与视图联动 ③ 姿态球与既有姿态读数一致 ④ 雷达 blip 与 dev 真值开关对照正确 ⑤ 中键平移可用、R 复位 ⑥ 全套灰度（无彩色残留）。

### V-2 世界层认知可视化（四样 + 面板，复用现成画笔，最便宜）
- **影子接触**：最后已知点 + σ 圈（`positionSigma` 缩放），相位着色（Live/Shadow/Lost 三色）。
- **假接触与识破标记**：单独一段绘制（`AppendVisible` 的 decoy 条目）；识破后换标记。
- **波束锥**：选中组（与开机组）画半锥角 15°/2e7 m 的锥（新写三角扇画笔）；扫掠相位 = `RadarBoresight(tick)` 纯函数直读。
- **干扰效果**（裁定⑥：要"数值 + 状态"）：给 `SensorManager` 加**只读快照**（`J_eff` 对外读数）→ 面板显示受扰**数值 + 状态图标**。
- **面板**：Live/Shadow 分区 + EW 读数区（抄 `DrawSectionTitle/DrawPanelBackground`）；图标标签（W2，可顺带）。
- **判据（游戏轮）**：来袭演示场景（现成）肉眼对照 + `DebugShowGroundTruth` 开关对比"认知层挡掉了什么"；假接触**只对主动开机者出现**（与 [E5] 判据一致）。

### V-3 PFView 内认知可视化（第二通道）
- 把 V-2 的四样在 3D 视图里画一遍（影子/假接触/波束锥/干扰）；接触列表节与 V-1a 的列表复用同一读法。
- **判据（游戏轮）**：同一场景两个通道对照一致。

### V-4 交互装门（[E2]，用户点名的"碰不着"问题）
- **群级开机/干扰开关**：群不是 Thing、没有 Gizmo 体系 ⇒ 两条路：① 世界面板按钮（`DrawPanelActions :1320-1449`，最省事、与现有点击同源）② 世界地图 Gizmo（先例：`CelestialBodyLayerManager.cs:462-464/:550-562` 的 `WorldGrid.GetGizmos` postfix）。**建议①**（世界层是主通道，且避免污染建筑 Gizmo）。
- **波束三模式 UI**：`RadarAim/RadarManualDir/RadarTrackGroupId` 三属性可直接写、落盘已就绪（`SpaceEntityGroup.cs:1897-1899`）；UI = 三按钮 + 方向选择器（Manual 用 `Find.Targeter` 选点，先例 `CompMapDesignator.cs:635-653`）+ 目标选择（FloatMenu 列可见敌对）。
- **建筑建造入口核对**（裁定⑤）：三个 Def 有 `costList` + `Power` 分类、全库无研究/配方 ⇒ **先在游戏内确认"建筑菜单里造得出"**；研究前置再议。
- **判据（游戏轮）**：面板上开机 → 波束锥出现（V-2）→ 切 Manual/Track 方向变化 → 关干扰后"被干扰"消失。

### V-5 性能与旧账
- 世界层**轨道绘制**（常态尖峰唯一已知来源）：圆轨采样缓存化（`:708` 注释说"明说不缓存"——给指纹：group+pos+vel）、逐点 DrawMesh 的合批/降点数论证（改前先量，别凭感觉）。
- PFView 每帧分配：List 复用、`GetGroupWeapons` 缓存、`string.Format` → 缓存文本。
- `M3-5 描边验证`（依赖 §6 ② 裁定）、`L-2 轨道绘制缩放复核`。
- **判据**：`[帧耗时]` 尖峰读数前后对比（同场景、放同一轮游戏；口径：Debug vs Release 分开记）。

### V-6 航天器管理窗 V4–V6（**独立排期，不混入本方案**）
设计稿已写（`ISpacecraftPage` / 指纹缓存 / PreOpen-PostClose），状态"待审批"；与 PFView 无关，单独立项。

---

## 4. 验收方法（视觉专项）

1. **视觉批的判据 = 游戏内肉眼清单**（每批一张核对表，照 §3 各批"判据"栏）；能离线的（布局数学、配色常量、静态场景布置）先离线做掉。
2. **必须最小场景**：每条"看得见 X"的判据要自铺最小场景——空场景"什么都没画"是**平凡成立**（§2.6 仪器教训第 6 条）。
3. **与 dev 真值开关成对**：认知层图层的意义 = "玩家看到的 vs 真值"的差；每次核对同时开 `DebugShowGroundTruth` 看一遍全量，确认"挡住的是该挡的"。
4. **视觉不得替代物理判据**：它是**补充通道**（回答"肉眼是否与读数一致"），一键全测仍是唯一判决。
5. **攒轮**：V-1/V-2/V-3/V-4 的开发可并行，游戏内核对**合并进尽量少的轮次**（每轮至多一次运行请求）。

---

## 5. 红线与边界

- **不动** `Base/Debug/Window_SpaceBattleView3D.cs`（用户 2026-09-16："废窗口，姑且不要动"）。
- **ToonOutline 保持未接线**：有测试强制（`PFViewOutlineIntegrationTests`）；要接 = 用户另行裁定 + 改测试（见 §6 ②）。
- **贴图规则**：自绘贴图放 `1.6/Textures/<texPath>.png`（无需改白名单）；继续借原版贴图 ⇒ 必须加进 `tools/validate_config.py:173-206` 的 `KNOWN_BASE_TEX` 并附注释。
- **新建筑照投影链**：只登记 → `SpaceMapComp` 汇总 → 物理步投影（块顺序：物理 → 能力面 → 认知 → 决策）。
- 不改物理、不改判据、不软化场景；提交/推送由用户挑时机。

---

## 6. 裁定记录（2026-10-02 用户已裁 · 七条）

| # | 事项 | 裁定 |
|---|---|---|
| ① | PFView 信息架构 | **布局 = 左文字堆 / 下中 KSP 式姿态球 / 右雷达（以选中编队为中心，画出来只显示）**；雷达暂不做功能（方案 §2 已按此重画） |
| ② | ToonOutline 描边接不接 | **本阶段不接**（保持未接线；独立立项） |
| ③ | 视觉语言/调色板 | **灰度只用于 PFView**（新建 `PFViewPalette`）；地面窗彩色调色板原样不动 |
| ④ | 诱饵生产端/命中消耗 | **维持暂不做**（V-4 只做开关与波束） |
| ⑤ | 三建筑建造入口 | **先游戏内确认可达性**；研究前置再议 |
| ⑥ | `J_eff`"被干扰"强度读数 | **要：数值 + 状态**（V-2 加只读快照） |
| ⑦ | 开工顺序 | **V-0 → V-1 + V-2 并行 → 一轮验收**（V-4 → V-3 → V-5 随后） |

---

## 7. 顺序（裁定⑦ · 已定）

**V-0（地基，离线）→ V-1 + V-2 并行开发 → 攒一轮游戏内验收 → V-4 → V-3 → V-5**；V-6（航天器管理窗）另行排期。

---

## 8. 本轮游戏内验收清单（V-0/V-1/V-2 · 2026-10-02 交付件 `2B69A380…`）

> 代码已全部落地、闸门 **11/11 全绿**（534 警告无漂移）、**已部署**游戏目录（`Deploy-LiteToGame.ps1`）。
> **一轮跑完**；开跑先核对 `[PFL] 构建自证`（MVID / 构建时间），别测错版本。
> 建议顺序：`00 验收` →「★ 电子战系统·一键全测」（回归：42 条 / 未过 0）→ 开「来袭演示」做下面各项。

**A. PFView（V-1）**
1. 打开 PFView 页签：五分区就位（顶工具条 / 左文字栏 / 右雷达 / 下中姿态球 / 状态行），**全套灰度、无彩色残留**。
2. 左栏「编队」点一行 = 选中（相机不跳）；**双击** = 聚焦（相机退到 500 m）；左栏底部的「编队 N」读数面板应**看不出是独立小窗**（在栏内、顶部分割线起头、无「（射手）」旧标签），设为目标 / 逐把开火 / 全部开火 / 进舱室 / dev 传送调速都在那里。
3. 姿态球（**V-1.1：放大到 1.5×，222 px**）：**左侧文字** = 姿态三联 / 角速度 / 主推轴 / 与速度夹角（与操舵台读数一致）；**右侧文字** = 本组速度 + 记号图例；P/A/R/r/N/S/T 记号方向合理，船转动时刻号跟着动。
4. 雷达：圆心 = 选中编队、「顺行」在正上；blip 与左栏接触/编队表对得上；再勾 dev 真值开关对照"多出来什么"。
5. 中键拖拽平移；R 复位（平移归零）；滚轮/右键旋转/左键拾取不变。
6. 工具条三按钮（选择编队 / 切换星系 / 部署交火测试对）仍可用。

**B. 世界层（V-2）**（世界地图 + 卫星视图开）
7. 选中一个**匿踪**敌方编队：左面板出现 `认知:` 一行（实况/影子/无接触 + σ）；开**干扰** → 同条出现 `受扰 J=… 灵敏度…%`（裁定⑥：数值 + 状态）。
8. **影子**：让该目标进入影子期（干扰压到判据断 / 关观测方开机）→ 图标**停在最后已知位置**（不再跟真值走），周围出现 σ 点阵圈，σ 随时间变大。
9. **波束锥**：给我方编队开机（演示开关）→ 选中可见青色点阵锥；三模式 UI 属 V-4，本轮只看"锥在不在、指得对不对"。
10. **假接触**：演示"投饵" → 世界层出现橙色点（未识破）；走识破路径（观测方 eccm 高于欺骗强度）→ 变暗红"已识破"标记。

**C. 建造入口核对（裁定⑤）**
11. 建筑菜单（Power 分类）里找三座新建筑（传感器阵列 / 主动雷达 / 干扰机）：**造得出**记 ✓；**找不到**就记"没有建造入口"（这正是要确认的第一课）。

**D. 本轮已知未做（不是缺陷，均已登记）**
- **Toon 调色（V-1.2）✅ 全链完成（2026-10-02）**：团队调好的 `PF_Toon.shader` 原本运行时不可达（RimWorld 不加载散装 `Shaders/`）——打包工具链 `tools/PFViewShaderBundle/Build-PFViewToonBundles.ps1` + 运行时加载器 `PFView/PFViewToonShader.cs` 均已落地，**本机装好 Unity 2022.3.35f1（`D:\U3D`）并打包成功**：`1.6/AssetBundles/pfview_toon_{win,linux,mac}` 已入库并部署。**待游戏内确认**：`Player.log` 应出现 `[PFView] Toon shader loaded`；生效后同时出现**逐物体描边**（Toon shader 自带，与裁定②的屏幕空间描边模块无关）。⚠ 用中国版编辑器打的（`2022.3.35f1c1_dcf06934cc2b`）——加载异常时第一嫌疑。
- 世界层图标旁的**文字标签**：文字必须在 GUI 通道画，而 `DrawWorldLayersBody` 是渲染通道 ⇒ 要做"渲染收集 → OnGUI 绘制"两段式，留后续批次。
- 世界侧独立**接触列表**：PFView 左栏已覆盖（两通道不重复画同一个表的纪律）。
- PFView 常量表集中化：并入 V-1 已重写的调用点，V-5 一起清。

**判读纪律**：任何"看不到 / 不对"，先按交接件 §2.6 怀疑仪器（dev 真值开关、`[PFL] 构建自证`、最小场景）；读数（截图/描述）带回来再判。

---

*材料索引：现场调查（PFView / 绘制链）结论已并入本件；`DesignNotes/Spacecraft-Management-UI-Visual-Style-Plan.md`（PFL 视觉语言基准）· `实施计划.md:315-436`（V4–V6）· 交接件 `交接-20261011-…md §3`（缺口原始出处）· `Visuals-and-Player-Interaction-Status-20261012.md`（本件取代其 §2.B/§2.C）*

---

## English Translation

# PFView and Visuals · Remediation Plan (2026-10-02)

> Nature: Plan draft (untracked by default, same as other plan drafts in the repo root). **This document supersedes** **§2.B (Visuals) and §2.C (Interaction)** of `Visuals-and-Player-Interaction-Status-20261012.md` — all items from those two groups are merged into the batch table in this document.
> Basis: ① *PFView Current-State Investigation Report* ② *Render Chain and EW Read-Entry Investigation Report* (on-site investigations from today, all conclusions backed by `file:line` evidence) ③ Existing design draft *Spacecraft Management UI - Visual Style Plan* (V1–V3 already landed = **PFL visual language baseline**; this plan directly reuses its palette/decor library/grid discipline).
> Positioning: **Visuals = verification instrument, not just decoration**. The success criterion for this phase is "things already computed correctly can be seen and operated", not "looks pretty".

---

## 0. Master Outline: Two Channels · Three Target Layers

**Two rendering channels (this is the current reality, not a choice)**:

| Channel | Implementation | Role | Open Frequency |
|---|---|---|---|
| ① World map layer | `Base/Debug/SpaceGroupVisualManager.cs` (1530 lines, Harmony patch class, **the only injection point on the world layer**) | Daily **situational awareness**: who is present, what I know | Always on (every frame) |
| ② PFView | `PFView/MainTabWindow_PFView.cs` (1692 lines, fullscreen RT + camera) | **Close inspection**: what this group is doing (attitude/orbit/parts/readouts) + controls | Opened on demand |

**Three target layers**:

- **L1 Criterion layer** (already exists): one-click full test 42 items / gate 11 steps — answers "is it computed correctly".
- **L2 Situational awareness layer** (this plan): world layer draws the cognition layer — answers "**what do I know right now**" (Live/Shadow/decoy/beam/jamming).
- **L3 Close inspection layer** (this plan): PFView remediation + cognition layer into 3D — answers "**how is this group specifically doing**".

> ⚠ Discipline: the visual layer **only reads the cognition layer** (`PlayerCanSee` unified gate) and must not become a bypass to "peek at ground truth"; ground truth only goes through the dev toggle `DebugShowGroundTruth` (for comparison; consumption sites already in place at `SpaceGroupVisualManager.cs:291/:946`).

---

## 1. Diagnosis: Where It Is Currently Bad (Evidence-Backed Issue List)

### 1.1 PFView (`MainTabWindow_PFView.cs`, 1692-line monolithic class)

| # | Issue | Evidence |
|---|---|---|
| P1 | **No page/panel abstraction**; group and system selection are FloatMenu popups with no persistent list — zero "at-a-glance" capability | `:1318-1346` (`ShowGroupMenu`) / `:1348-1362` (`ShowSystemMenu`) |
| P2 | **No panning**: `camFocusOffset` is read-only and never written; camera is only yaw/pitch/distance orbital | `:487/:616` read-only; only zeroed at `:528` |
| P3 | **No layout system**: all rects are hardcoded (label 600×30, button 120×25, info panel 280px) | `:1397-1398`, `:1220-1241` |
| P4 | **14+ hardcoded colors** (background/planet/group/main-thrust rod/parts/projectile/orbit line/edge indicator), **completely bypassing the PFL palette** | `:241/:381/:787/:887/:953/:977/:1014/:1049/:1064/:1078/:1114/:1306`; in the whole repo only `Window_SpacecraftManagement` uses `SpacecraftUIPalette` (plus two other files) |
| P5 | Per-frame allocations: `DrawInfoPanel` allocates `new List` ×2 + `GetGroupWeapons` + multiple `string.Format` every frame | `:1376-1377`, `:1422-1446` |
| P6 | Per-part `DrawMesh` with no caching/batching; orbit line GL rebuilt every frame | `:963-980`, `:1101-1142` |
| P7 | Dead resource: `planetTerrainMat` is created and never used | `:285-288` |
| P8 | **ToonOutline module is complete but forced by tests "not to be wired up"** (reserved module, AB already exists) | 4 files under `PFView/ToonOutline/`; `PioneerFramework.Tests/PFViewOutlineIntegrationTests.cs:88-120/:147-165`; `1.6/AssetBundles/pfview_outline_{win,linux,mac}` |
| P9 | Old backlog: `M3-5 outline render verification`, `L-2 orbit drawing zoom re-check` | `DesignNotes/TODO.md:23/:98` |

**Note**: PFView and the repo's other window `Window_SpacecraftManagement` (ground spacecraft management, 6 pages, V1–V3 visuals already landed) are **not the same UI**; the V4–V6 refactor in the design draft (`ISpacecraftPage` / fingerprint cache / PreOpen-PostClose) targets the latter, and neither has been refactored yet.

### 1.2 World Map Layer (`SpaceGroupVisualManager.cs`)

| # | Issue | Evidence |
|---|---|---|
| W1 | **Zero cognition-layer expression**: shadows/decoys/exposure/beams/jamming are none of them drawn; decoys are not in `groups`, so world traversal never sees them | Main draw loop `:288-293`; `SensorManager.cs:85-95` (only way to read decoys = `AppendVisible`) |
| W2 | Icons **have no text labels** (`label` parameter is accepted and unused) | `DrawOrbitMarker :910` |
| W3 | Panel fixed at 320×500, no visual sectioning; per-frame `string.Format` | `:59-60/:1012-1024`, `:1085` etc. |
| W4 | **The steady-state performance spike is right on this path's "orbit drawing"** (only known source): average 98–299 µs/frame, worst **11.1 ms**; 14–60 orbit points per frame, up to 1200 orbit segments; one `DrawMesh` per point, circular orbit sampling allocates `new List` every time (comment explicitly says no caching) | 10-01 in-game readings; `:809-810`, `:708`, `:338` |

### 1.3 Data Surface Ready (Only Drawing Missing — Prerequisite for Starting This Plan)

| What to draw | Read method (existing) | Notes |
|---|---|---|
| Shadow contacts (memory + uncertainty) | `SensorManager.AppendVisible(faction, List<Contact>)` `:352` (**only form for full read**, do not introduce `IEnumerable`); phase `ContactPhaseOf :466`; σ `Contact.positionSigma`, `ContactMemory.SigmaAt :136` | Extrapolation semantics: `ContactCore.cs:149-152` explicitly states `CoastedPosition` is for guidance only; **visuals first draw "parked at last known point + σ ring"** |
| Decoys / exposed markers | Same `AppendVisible` (`decoyId`/`isDecoy`; decoys are **not in groups**) | Example: `SensorAmbushDemo.cs:312-327` |
| Beam cone | Direct group-level read: `RadarCap :205` + `RadarBoresight(physicsTick) :248` + `RadarBeamContains :285` | No new interface needed; **no existing triangle-fan brush, need to write a new one** (material/layer convention follows `:84-89`) |
| Jamming effect ("I am being jammed") | `JamStrength`/`JammingEnabled` (group-level); **`J_eff` is currently a local variable inside `SensorManager.cs:211-218` — needs a read-only snapshot to expose to views** | The only item that needs to "touch production code" |

**Existing brushes (all `private static` inside `SpaceGroupVisualManager`; change to `internal` or copy before using)**: `DrawGroupIcon :657`, `DrawOrbitPath :794`, `DrawManeuverNode :817`, `DrawOrbitMarker :910`, `FillScaled :783`, `ToView :617`, `IsViewPosVisible :640`, materials `iconMaterial :84` / `orbitMarkerMaterial :88`; panel pieces `DrawPanelBackground :1049` / `DrawSectionTitle :1062`.

---

## 2. PFView Target State (Information Architecture Proposal)

**Current state** = fullscreen 3D + 3 top-right buttons + 280px bottom-right panel + top-left hint; no list, no panning.

**Finalized (Decision ①, 2026-10-02)**: text readout UI stacked on the left; **bottom-center edge = KSP-style navball**; **right side = radar view centered on the currently selected group (display-only, using cognition-layer data; no interactivity for now)**; 3D view centered, `uiBlockRects` auto-registered with partitions, picking/hit-testing follows the existing discipline "draw UI first, then consume input".

```
┌────────────────────────────────────────────────────────────────────────┐
│ 工具条   [星系 ▾] [编队 ▾]  │  [雷达开机] [干扰] [波束 ▾]  [复位 R]    │
├────────────────┬─────────────────────────────────┬─────────────────────┤
│ 文字堆（左）    │                                 │ 雷达（右 · 只显示）  │
│  · 编队列表     │                                 │ 以选中编队为圆心：   │
│  · 接触列表     │          3D 视图 (RT)            │  ├ 距离环           │
│    （Live/      │   轨道线 + 波束锥 + 影子/假接触   │  ├ 接触 blip        │
│      Shadow）   │                                 │  │ （Live/Shadow/假）│
│  · 选中组读数   │                                 │  └ 不响应输入、      │
│    姿态/轨道/   │                                 │     不发命令        │
│    武器/EW      │                                 │                     │
├────────────────┴────────────────┬────────────────┴─────────────────────┤
│ 状态条：相机/时刻/帧             │      ◯ 姿态球（下边居中，KSP 式）     │
└─────────────────────────────────┴──────────────────────────────────────┘
```

**Interaction (landed in V-1)**: scroll zoom (existing) · right-drag rotate (existing) · left-click select (existing) · **middle-drag (or Shift+right-drag) pan (new)** · double-click list item to focus that group (new) · list ↔ view selection sync (new) · R to reset (existing).

> Radar "display-only" = does not respond to input, does not issue commands; data comes from the cognition layer (`AppendVisible`); proposed bearing reference = group's **prograde direction** at 12 o'clock (confirm during implementation).

---

## 3. Implementation Batches (V-0 … V-6)

**V-1 and V-2 touch two unrelated sets of files (PFView / SpaceGroupVisualManager), so they can be developed in parallel and batched into the same in-game verification round** (discipline: at most one run request per game round).

### V-0 Foundation (Zero Behavior Change, No Game Round Needed)
- **Shared decor utilities**: move `GroundAssembly/SpacecraftUIDecor.cs` into `Source/PioneerFramework/UiKit/` (namespace `PioneerFramework.UiKit` — **do NOT use `UI`**: that would shadow `UI.screenWidth` inside the `PioneerFramework` tree; update `using` in `Window_SpacecraftManagement`) — PFView reuses L-brackets/dividers/grids and other procedural decor; add **explicit-color overloads** to `DrawDivider`/`DrawCardBackground`/`DrawWindowBackground` (old signatures keep unchanged behavior).
- **New PFView grayscale palette** (Decision ③): `PFView/PFViewPalette.cs` — pure grayscale, `G(v)` helper guarantees R=G=B: screen bg `#0A` / panel `#14` / highlight `#1C` / grid `#24` / divider `#3A`; three text tiers `#E6 / #9A / #5C`; **emphasis = brightness + inverted**; **status = symbols (✓ ✕ ◐ ◌) + brightness contrast**; no color allowed. **Ground window color palette remains untouched.**
- Split PFView class: split `MainTabWindow_PFView.cs` into partial files by responsibility (rendering / interaction / overlay / panel), **move only, do not change logic**.
- Remove dead resource `planetTerrainMat :285-288`; centralize hardcoded colors/sizes into a constants table (do not change appearance yet).
- **Criterion**: gate 11 steps all green + zero behavior change in delivered DLL (side-by-side check); no game round required.

### V-1 PFView Structural Remediation (Primary · Layout Trio + Interaction)
- **V-1a Layout and left text column**: partitioned rect system (with `uiBlockRects` auto-registration); left text stack = group list + contact list (reads `AppendVisible`) + selected group readouts (existing `DrawInfoPanel` contents moved in); toolbar consolidates existing buttons.
- **V-1b Navball (bottom-center, KSP-style)**: attitude triple + prograde/retrograde markers + main thrust axis marker; data = `CurrentOrbit.rotation` / velocity vector / `GetMainThrustWorldAxis`; decide "small RT + sphere mesh" vs "2D projection" during implementation.
- **V-1c Radar (right, display-only)**: polar coordinates, center = selected group, bearing reference = prograde direction (confirm during implementation); range rings + contact blips (Live/Shadow/decoy, using symbols/brightness in grayscale); does not respond to input.
- **V-1d Interaction**: middle-drag (or Shift+right-drag) pan; list ↔ view selection sync; double-click to focus; R reset preserved.
- **Criterion (game round)**: ① all five zones in place (text stack left / navball bottom-center / radar right) ② list selectable and synced with view ③ navball matches existing attitude readouts ④ radar blips match correctly against dev ground-truth toggle ⑤ middle-drag pan works, R resets ⑥ entire UI grayscale (no stray colors).

### V-2 World-Layer Cognition Visualization (Four Items + Panel, Reuses Existing Brushes, Cheapest)
- **Shadow contacts**: last known position + σ ring (scaled by `positionSigma`), phase-colored (three colors for Live/Shadow/Lost).
- **Decoys and exposed markers**: drawn in a separate pass (`AppendVisible` decoy entries); marker changes once exposed.
- **Beam cone**: selected group (and active groups) draw a cone with 15° half-angle / 2e7 m range (new triangle-fan brush); sweep phase = pure function direct read of `RadarBoresight(tick)`.
- **Jamming effect** (Decision ⑥: wants "numeric + status"): add a **read-only snapshot** to `SensorManager` (external readout of `J_eff`) → panel shows jammed **numeric value + status icon**.
- **Panel**: Live/Shadow sections + EW readout section (copy `DrawSectionTitle/DrawPanelBackground`); icon labels (W2, can be included alongside).
- **Criterion (game round)**: eyeball comparison in incoming-threat demo scene (existing) + toggle `DebugShowGroundTruth` to compare "what the cognition layer hid"; decoys **appear only to actively emitting observers** (consistent with [E5] criterion).

### V-3 Cognition Visualization Inside PFView (Second Channel)
- Draw the same four items from V-2 in the 3D view (shadow/decoy/beam cone/jamming); contact list section reuses the same read path as V-1a's list.
- **Criterion (game round)**: both channels agree when inspecting the same scene.

### V-4 Interaction Wiring ([E2], the "Can't Touch It" Issue Raised by User)
- **Group-level radar/jammer toggle**: groups are not Things and have no Gizmo system ⇒ two paths: ① world panel buttons (`DrawPanelActions :1320-1449`, simplest, same source as existing clicks) ② world map Gizmo (precedent: `WorldGrid.GetGizmos` postfix in `CelestialBodyLayerManager.cs:462-464/:550-562`). **Recommend ①** (world layer is the primary channel, and avoids polluting building Gizmos).
- **Three-mode beam UI**: the three properties `RadarAim/RadarManualDir/RadarTrackGroupId` are directly writable and persistence is ready (`SpaceEntityGroup.cs:1897-1899`); UI = three buttons + direction picker (Manual uses `Find.Targeter` point picking, precedent `CompMapDesignator.cs:635-653`) + target picker (FloatMenu listing visible hostiles).
- **Building construction entry check** (Decision ⑤): the three Defs have `costList` + `Power` category, zero research/recipes across the repo ⇒ **first confirm in-game that they can be built from the architect menu**; discuss research prerequisites afterward.
- **Criterion (game round)**: turn on radar from panel → beam cone appears (V-2) → switch Manual/Track and direction changes → turn off jammer and "being jammed" disappears.

### V-5 Performance and Old Backlog
- World-layer **orbit drawing** (only known source of steady-state spikes): cache circular-orbit sampling (`:708` comment says "explicitly not cached" — give it a fingerprint: group+pos+vel), evaluate batching / point-count reduction for per-point `DrawMesh` (measure before changing, don't guess).
- PFView per-frame allocations: reuse `List`, cache `GetGroupWeapons`, `string.Format` → cached text.
- `M3-5 outline verification` (depends on §6 Decision ②), `L-2 orbit drawing zoom re-check`.
- **Criterion**: before/after comparison of `[帧耗时]` spike readings (same scene, same game round; track Debug vs Release separately).

### V-6 Spacecraft Management Window V4–V6 (**Separate Schedule, Not Mixed Into This Plan**)
Design draft already written (`ISpacecraftPage` / fingerprint cache / PreOpen-PostClose), status "pending approval"; unrelated to PFView, tracked as a separate project.

---

## 4. Verification Methodology (Visuals-Specific)

1. **Visual batch criterion = in-game eyeball checklist** (one checklist per batch, following each batch's "Criterion" column in §3); do whatever can be done offline first (layout math, palette constants, static scene setup).
2. **Must use minimal scenes**: every "X is visible" criterion must set up its own minimal scene — "nothing drawn" in an empty scene is **trivially true** (§2.6 instrumentation lesson #6).
3. **Pair with the dev ground-truth toggle**: the meaning of cognition-layer visuals = the difference between "what the player sees vs ground truth"; on every check also toggle `DebugShowGroundTruth` to view the full set and confirm "what is hidden is what should be hidden".
4. **Visuals must never replace physical criteria**: they are a **supplementary channel** (answering "does the eye agree with the readouts"); the one-click full test remains the sole verdict.
5. **Batch rounds**: V-1/V-2/V-3/V-4 development can run in parallel; **merge in-game checks into as few rounds as possible** (at most one run request per round).

---

## 5. Red Lines and Boundaries

- **Do NOT touch** `Base/Debug/Window_SpaceBattleView3D.cs` (user 2026-09-16: "dead window, leave it alone for now").
- **Keep ToonOutline unwired**: enforced by tests (`PFViewOutlineIntegrationTests`); wiring it requires a separate user decision + test changes (see §6 ②).
- **Texture rules**: put custom textures under `1.6/Textures/<texPath>.png` (no whitelist change needed); if continuing to borrow vanilla textures ⇒ must add to `KNOWN_BASE_TEX` in `tools/validate_config.py:173-206` with a comment.
- **New buildings follow the projection chain**: register only → `SpaceMapComp` aggregates → physics step projects (block order: physics → capability surface → cognition → decision).
- Do not alter physics, criteria, or soften scenes; commits/pushes are timed by the user.

---

## 6. Decision Log (User Decisions on 2026-10-02 · Seven Items)

| # | Item | Decision |
|---|---|---|
| ① | PFView information architecture | **Layout = text stack left / KSP-style navball bottom-center / radar right (centered on selected group, display-only)**; no radar interactivity for now (§2 redrawn accordingly) |
| ② | Wire up ToonOutline or not | **Do not wire up in this phase** (keep unwired; separate future project) |
| ③ | Visual language / palette | **Grayscale for PFView only** (new `PFViewPalette`); ground window color palette untouched |
| ④ | Decoy producer side / hit consumption | **Keep deferred for now** (V-4 only does toggles and beam) |
| ⑤ | Construction entry for the three buildings | **First verify reachability in-game**; discuss research prerequisites afterward |
| ⑥ | `J_eff` "being jammed" strength readout | **Yes: numeric + status** (V-2 adds read-only snapshot) |
| ⑦ | Execution order | **V-0 → V-1 + V-2 in parallel → one verification round** (V-4 → V-3 → V-5 after) |

---

## 7. Order (Decision ⑦ · Finalized)

**V-0 (foundation, offline) → V-1 + V-2 parallel dev → batch one in-game verification round → V-4 → V-3 → V-5**; V-6 (spacecraft management window) scheduled separately.

---

## 8. Current In-Game Verification Checklist (V-0/V-1/V-2 · 2026-10-02 Deliverable `2B69A380…`)

> All code has landed, gate **11/11 green** (534 warnings, zero drift), **deployed** to game directory (`Deploy-LiteToGame.ps1`).
> **Complete in one round**; before starting, verify `[PFL] 构建自证` (MVID / build timestamp) so you don't test the wrong version.
> Suggested order: `00 验收` → "★ 电子战系统·一键全测" (regression: 42 items / 0 failed) → open "来袭演示" to do the items below.

**A. PFView (V-1)**
1. Open the PFView tab: all five zones in place (top toolbar / left text column / right radar / bottom-center navball / status line), **entire UI grayscale, no stray colors**.
2. Left column "编队": single-click a row = select (camera does not jump); **double-click** = focus (camera pulls back to 500 m); the "编队 N" readout panel at the bottom of the left column should **not look like a separate mini-window** (inside the column, starts with a top divider, no old "（射手）" label); set-target / fire-per-weapon / fire-all / enter interior / dev teleport & velocity tuning are all there.
3. Navball (**V-1.1: enlarged to 1.5×, 222 px**): **left text** = attitude triple / angular velocity / main thrust axis / angle to velocity (matches helm console readouts); **right text** = group velocity + marker legend; P/A/R/r/N/S/T marker directions look sensible, markers move when the ship rotates.
4. Radar: center = selected group, "顺行" (prograde) straight up; blips match the left column contact/group tables; then toggle dev ground truth to compare "what extra things show up".
5. Middle-drag pans; R resets (pan offset zeroed); scroll/right-drag rotate/left-click pick unchanged.
6. The three toolbar buttons (select group / switch system / deploy combat test pair) still work.

**B. World Layer (V-2)** (world map + satellite view open)
7. Select a **stealth** hostile group: left panel shows a `认知:` line (live/shadow/no contact + σ); turn on **jamming** → the same line shows `受扰 J=… 灵敏度…%` (Decision ⑥: numeric + status).
8. **Shadow**: push the target into shadow phase (jam down below detection threshold / turn off observer radar) → icon **stops at last known position** (no longer follows ground truth), σ dotted ring appears around it, σ grows over time.
9. **Beam cone**: turn on radar for a friendly group (demo toggle) → when selected, a cyan dotted cone is visible; three-mode UI is V-4, this round only checks "is the cone there and pointing right".
10. **Decoy**: demo "投饵" (deploy decoy) → orange dot appears on world layer (unexposed); take the exposure path (observer eccm exceeds deception strength) → switches to dark-red "已识破" (exposed) marker.

**C. Construction Entry Check (Decision ⑤)**
11. Look in the architect menu (`Power` category) for the three new buildings (sensor array / active radar / jammer): **buildable** mark ✓; **not found** note "no construction entry" (that is the exact first lesson to confirm).

**D. Known Not-Done Items This Round (Not Bugs, All Registered)**
- **Toon shading (V-1.2) ✅ full chain completed (2026-10-02)**: the team's tuned `PF_Toon.shader` was originally unreachable at runtime (RimWorld does not load loose `Shaders/`) — packaging toolchain `tools/PFViewShaderBundle/Build-PFViewToonBundles.ps1` + runtime loader `PFView/PFViewToonShader.cs` both landed, **Unity 2022.3.35f1 installed locally (`D:\U3D`) and packed successfully**: `1.6/AssetBundles/pfview_toon_{win,linux,mac}` committed and deployed. **Pending in-game confirmation**: `Player.log` should contain `[PFView] Toon shader loaded`; once active, **per-object outlines** also appear (built into the Toon shader, unrelated to Decision ②'s screen-space outline module). ⚠ Built with the China-region editor (`2022.3.35f1c1_dcf06934cc2b`) — first suspect if loading behaves oddly.
- **Text labels** beside world-layer icons: text must be drawn in the GUI pass, whereas `DrawWorldLayersBody` is a render pass ⇒ requires a two-stage "collect in render → draw in OnGUI" pattern, left for a later batch.
- Separate world-side **contact list**: already covered by PFView's left column (discipline against duplicating the same table across both channels).
- Centralizing PFView constants table: merged into the call sites rewritten in V-1; clean up together in V-5.

**Interpretation discipline**: for any "can't see it / looks wrong", follow Handoff §2.6 and suspect the instrument first (dev ground-truth toggle, `[PFL] 构建自证`, minimal scene); bring back readings (screenshots/descriptions) before judging.

---

*Material index: on-site investigation conclusions (PFView / render chain) have been merged into this document; `DesignNotes/Spacecraft-Management-UI-Visual-Style-Plan.md` (PFL visual language baseline) · `实施计划.md:315-436` (V4–V6) · Handoff `交接-20261011-…md §3` (original source of gaps) · `Visuals-and-Player-Interaction-Status-20261012.md` (this document supersedes its §2.B/§2.C)*
