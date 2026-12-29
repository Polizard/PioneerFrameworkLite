> [English Translation](#english-translation)

# 航天器管理界面实施计划

> 状态：待审批
> 日期：2026-08-21
> 性质：正式计划案。本阶段**只做规划，不实现代码**。
> 本文档将作为后续开发的基准；审批通过后再进入实现。

---

## 1. 背景

当前 PFL 地面装配与发射存在两条割裂链路：

- 原版 TransportPod 发射链路。
- PFL 入轨/舱内口袋地图链路。

火箭 Gizmo 与发射台 Gizmo 太多且分界不清；缺少一个统一的“航天器管理”入口来承担设计、装载、发射方式、轨迹规划等完整工作流。

---

## 2. 目标

建立一个**统一航天器管理界面**，从发射台进入，管理当前发射台上的这一艘航天器：

1. 设计航天器。
2. 规划发射方式（原版 / PFL 入轨）。
3. 规划发射轨迹（PFL 首版：目标高度 + 自动圆轨化）。
4. 统一管理舱内进入、装载、人员/物品转移。
5. 收敛火箭与发射台 Gizmo，避免双入口交错。

---

## 3. 范围

### 本期范围

- 发射台 Gizmo 作为“航天器管理”唯一入口。
- 管理范围：**当前发射台上的一艘航天器**。
- 设计 UI：**第一阶段参数表单**，可视化布局后续再做。
- 舱室类型进入设计页，由它决定是否生成舱内口袋地图。
- 舱内地图暂定 5×5，固定出口，并与火箭地面位置连接。
- 采用原版 `MapPortal` / `PocketMapExit` / `Dialog_EnterPortal` 机制实现真正登船。
- 原版目的地选择仍由原版世界目标选择器完成。
- 航天舱室原版着陆后生成持久乘员舱 Building 并重连口袋地图。
- 火箭 Gizmo 只保留“进入火箭舱内”；其余操作收入管理界面。

### 本期不做

- 可视化拖拽设计布局。
- 全殖民地/在轨航天器总列表。
- 已着陆乘员舱的再次发射。
- PFL 着陆/返回地面系统。
- 旧存档兼容（当前开发阶段无下游内容）。
- 正式 DMS:NF Def 与内容解耦（当前全部在 PFL 内开发，解耦后续工作）。

---

## 4. 术语

| 术语 | 含义 |
|------|------|
| 航天器 | 当前发射台正在管理的完整项目：设计、建造、装载、发射、轨迹 |
| 乘员舱 | 火箭顶部的载人舱段；在航天舱室原版着陆后成为持久 Building |
| 普通运输仓 | 无舱体类型；可 PFL 入轨，但无舱内口袋地图 |
| 航天舱室 | 有舱内口袋地图类型；可 PFL 入轨，也可原版着陆并保留乘员舱 |
| 登船口 | 完工后的火箭本身，在地面代表舱内入口 |
| 舱内出口 | 5×5 口袋地图中的固定出口格，与火箭地面入口格对应 |

---

## 5. 舱室类型与发射方式限制

舱室类型**不直接决定发射方式**，只决定是否拥有舱体和着陆后行为。

| 类型 | 舱内口袋地图 | PFL 入轨 | 原版 TransportPod | 原版着陆后 |
|------|--------------|----------|-------------------|------------|
| 普通运输仓 | 无 | ✅（无舱体） | ✅ | 按原版运输仓处理：内容物释放，载具溶解 |
| 航天舱室 | ✅ 5×5 | ✅ | ✅ | 目标地格生成持久乘员舱 Building，重连口袋地图 |

### 说明

- 普通运输仓也可以 PFL 入轨，但**不生成舱内地图**。
- 航天舱室两种发射方式都允许。
- 后续如果限制收紧，再调整此矩阵。

---

## 6. 统一航天器管理界面

### 6.1 入口

- **发射台 Gizmo：“航天器管理”**
- 只管理当前发射台上的这一艘航天器。
- 火箭 Gizmo 不再承担设计/发射/轨迹/装载等管理职责。

### 6.2 窗口结构

建议使用标签页：

| 标签页 | 功能 |
|--------|------|
| 总览 | 当前航天器状态、设计摘要、建造进度、燃料/载荷/人员概况 |
| 设计 | 型号、舱室类型、Part、载荷、框架尺寸、是否生成舱内地图 |
| 施工 | 材料需求、蓝图/框架/完工状态 |
| 舱内 | 进入舱内、装载人员/物品、舱内检查 |
| 发射 | 发射方式选择、条件校验、发射确认 |
| 轨迹 | PFL 目标高度 / 自动圆轨化；原版模式说明由原版目标选择器处理 |

### 6.3 设计页（第一阶段：表单）

- 类型选择：
  - 普通运输仓
  - 航天舱室
- 型号/模板。
- Part 列表：推进器、储罐、分级等。
- 载荷配置：类型、数量、安装位置。
- 框架尺寸。
- 是否生成舱内地图：由舱室类型自动决定，普通运输仓不允许生成。

第二阶段再做可视化布局。

---

## 7. 登船与舱内转移（采用原版 MapPortal 模式）

参考原版实现：

- `MapPortal`
- `PocketMapExit`
- `PortalContainerProxy`
- `Dialog_EnterPortal`
- `JobDriver_EnterPortal`
- `LordJob_LoadAndEnterPortal`

### 7.1 映射到 PFL

| 原版对象 | PFL 对应 |
|----------|----------|
| `MapPortal` | 火箭 Building（登船口） |
| `PocketMapExit` | 舱内 5×5 地图出口 |
| `PortalContainerProxy` | 火箭的物品转移代理 |
| `Dialog_EnterPortal` | “进入火箭舱内”打开的装载/登船窗口 |
| `JobDriver_EnterPortal` | pawn 真正走进舱内的 Job |
| `PocketMapUtility` | 生成/销毁 5×5 舱内地图 |

### 7.2 流程

1. 玩家点选火箭。
2. 火箭 Gizmo 只有“进入火箭舱内”。
3. 打开类似 `Dialog_EnterPortal` 的窗口：
   - 选择要进入舱内的 pawn。
   - 选择要搬入舱内的物品。
4. 确认后，通过原版搬运/进入 Job：
   - pawn 走到火箭登船口；
   - 完成进入动作；
   - pawn 被转移到舱内 5×5 地图出口格；
   - 物品通过 `PortalContainerProxy` 投放到舱内出口附近。
5. 舱内也有 `PocketMapExit`，玩家/pawn 可从同一出口返回地面。

### 7.3 舱内地图

- 固定尺寸：5×5。
- 只有一个出口格。
- 出口格与地面火箭建筑入口格一一对应。
- 舱内生成内容仍待后续船体轮廓设计，本期仅保证“出口 + 可进入/可携带”。

---

## 8. 发射管理

### 8.1 发射方式

管理界面“发射”页选择：

- **原版 TransportPod 发射**
  - 管理界面只发起。
  - 目的选择仍由原版世界目标选择器完成。
- **PFL 入轨发射**
  - 使用目标高度参数。
  - 自动执行两段式圆轨化/入轨。

### 8.2 轨迹规划（第一阶段）

- PFL 首版只规划：
  - 目标轨道高度。
  - 近圆轨道。
  - 自动圆轨化。
- 后续再扩展：轨道面、倾角、远地点、转移/交会等。

### 8.3 调试按钮

- 火箭 Gizmo 不再放“强制发射 PFL (调试)”。
- 强制发射按钮移入航天器管理界面的“发射”页，仅在 dev 模式/调试构建下显示。

---

## 9. 原版着陆后的持久乘员舱

### 9.1 普通运输仓

- 原版发射后按原版 TransportPod 行为：
  - 内容物释放到目标地格。
  - 载具按原版逻辑处理。
  - 不生成持久乘员舱，不保留口袋地图。

### 9.2 航天舱室

- 原版发射并着陆后：
  - 目标地格生成持久乘员舱 Building。
  - 该乘员舱重连原 5×5 舱内口袋地图。
  - 它不是一次性运输仓，不会像原版那样溶解。
  - 玩家可以继续进入舱内。
- 乘员舱自身提供 Gizmo：
  - **“撤离乘员舱并拆解”**
  - 指派 pawn 对 Building 执行拆解工作。
  - 可以直接走原版拆解逻辑，不另写复杂逻辑。
- 落地后管理权转移到乘员舱：
  - 原发射台不再远程管理该航天器。
  - 本期乘员舱仅作为可进入的持久建筑存在，不提供再次发射。
- 乘员舱被摧毁时：
  - 物品与 pawn 按 `PortalContainerProxy` / 掉落方式转移到乘员舱所在位置周边。
  - 在轨状态下的摧毁暂按销毁处理，后续再定。

---

## 10. 数据模型设想

新增/扩展“航天器项目”聚合对象，统一保存：

```text
SpacecraftProject
├── 基础信息
│   ├── 型号/模板
│   ├── 舱室类型：普通运输仓 / 航天舱室
│   └── 是否生成舱内地图
├── 设计数据
│   ├── RocketDesignSpec
│   ├── Part 列表
│   ├── 载荷列表
│   └── 框架尺寸
├── 建造状态
│   ├── 设计中 / 建造中 / 已完工
│   └── 关联地面火箭/蓝图/框架
├── 舱内数据
│   ├── 舱内地图 ID
│   └── 出口/登船口绑定
├── 发射数据
│   ├── 发射方式：原版 / PFL
│   ├── PFL 目标高度
│   ├── PFL 自动圆轨化参数
│   └── 原版目的地（由原版目标选择器处理）
└── 着陆后状态
    ├── 持久乘员舱 Building
    └── 是否已转移管理权
```

当前已有对象继续承担底层职责：

- `CompAssemblyPad`：发射台状态机。
- `CompRocketPocketMap`：火箭舱内地图关联。
- `RocketLaunchManager`：统一发射调度。
- `LaunchService`：PFL 入轨执行。
- `CompLaunchable`：原版发射执行。

---

## 11. Gizmo 裁剪计划

| 对象 | 保留 Gizmo | 移除/收敛 |
|------|------------|-----------|
| 火箭 | “进入火箭舱内”（打开登船窗口） | 发射…、强制发射、装载/卸载殖民者、燃料等全部移入管理界面 |
| 发射台 | “航天器管理” | 原有分散设计/发射/进入舱内按钮全部收敛到管理界面 |
| 落地乘员舱 | “进入舱内”（如需）、“撤离乘员舱并拆解” | 不提供再次发射 |

---

## 12. 实现阶段拆分（后续执行）

| 阶段 | 内容 |
|------|------|
| P0 | 定义 `SpacecraftProject` 数据模型、舱室类型、发射模式/轨迹数据 |
| P1 | 发射台“航天器管理”窗口骨架 + 总览/设计/发射/轨迹表单页 |
| P2 | 5×5 舱内地图生成、出口绑定、火箭登船口 |
| P3 | 基于原版 `MapPortal` 模式的装载/进入 Job |
| P4 | 原版/PFL 发射统一、轨迹参数、条件校验 |
| P5 | 航天舱室原版着陆：持久乘员舱 + 地图重连 + 拆解/转移 |
| P6 | Gizmo 收敛、调试按钮移入管理界面 |
| P7 | 可视化设计布局（第二阶段） |

---

## 13. 验收标准

1. 发射台 Gizmo 打开“航天器管理”，管理当前发射台上的航天器。
2. 设计页可选择普通运输仓/航天舱室；普通运输仓不生成舱内地图，航天舱室生成 5×5 地图。
3. 火箭 Gizmo 只剩“进入火箭舱内”。
4. “进入火箭舱内”能打开类 `Dialog_EnterPortal` 窗口，pawn/物品通过 Job 真正进入舱内。
5. 发射页可选择原版/PFL，原版由原版目标选择器接管，PFL 使用目标高度并自动圆轨化。
6. 航天舱室原版着陆后生成持久乘员舱、重连口袋地图；普通运输仓按原版处理。
7. 落地乘员舱提供“撤离乘员舱并拆解”，拆解时物品/pawn 转移到周边。
8. 不兼容旧存档；当前全部在 PFL 内开发。
9. 构建、现有测试、Def 校验保持通过。

---

## 14. 风险与后续扩展

- 原版 `MapPortal` 模式与现有 PFL 口袋地图/火箭生命周期的嫁接存在细节风险，需在 P2/P3 重点验证。
- 本期不做乘员舱再次发射；后续可扩展为"乘员舱可被回收/转运/重新部署"。
- PFL 着陆/返回地面未纳入本期。
- 可视化设计、全殖民地航天器列表、DMS:NF 正式 Def 解耦为后续工作。

---

## 15. 架构改进与视觉风格升级建议

> 状态：调研结论与升级方向，待审批后落入 P1+ 阶段实施。
> 日期：2026-08-22
> 调研对象：DMSNF `Dialog_DMSColonialOffice`（殖民办公室）**架构实现**（仅作架构对比参考）、复古未来主义 / 瑞士国际主义 / 磁带盒未来主义三种设计风格 DNA、RimWorld 原版 UI 视觉规范。

### 15.1 架构改进建议（基于殖民办公室对比）

将当前 `Window_SpacecraftManagement` 的 `enum Tab + switch` 模式向殖民办公室的 `IPage + Dictionary<Section, IPage>` 多态分发模式靠拢，以满足"开放-封闭"原则。当前架构在新增第 7 个标签页时必须修改 Window 类本身，未来扩展受限。

| 改进点 | 当前实现 | 建议目标 | 优先级 |
|--------|---------|---------|--------|
| 页面组织 | `private enum Tab` + 6 个 `DrawXxxTab(Rect)` + `switch` | `interface ISpacecraftPage { string Title; void Draw(Rect, Window_SpacecraftManagement host); }` + `Dictionary<Section, ISpacecraftPage>` 多态分发 | P1+ |
| 缓存策略 | 每帧 `TryResolveRocketAndContext` 遍历 thingGrid；无文字测量缓存 | 引入"指纹检测"（`lastRocketFingerprint` / `lastDesignFingerprint`），仅在状态变化时重算布局与查询 | P1+ |
| 生命周期 | 依赖 `Window` 默认行为；无 PreOpen/PostClose 自定义 | override `PreOpen` 集中刷新缓存 + 暂停 TimeSpeed；override `PostClose` 清理 `altitudeInputBuffer` 等局部状态 | P1+ |
| UI↔后端边界 | `protected virtual OnXxx()` 占位（继承多态） | 保留 `OnXxx` 虚方法契约，但在 Page 类内调用 `host.OnXxx()` 解耦 Page 与具体业务 | P2 |
| 类封闭性 | `public class` + `protected virtual`（开放继承） | 保持开放式；与殖民办公室 `internal sealed` 不同，PFL 允许下游 Mod 子类化扩展 | 不变 |
| 窗口实例 | 每发射台 Building 一个独立实例 | 保持单 Building 局部管理定位；未来扩展"全殖民地总览"时另起 `MainTabWindow_SpacecraftFleet` 而非污染本类 | 不变 |

> ⚠️ 架构改进**不应在 P1 期同步重写**已完成的前端骨架，避免破坏已通过的 §13 验收。建议作为 P1+（P1 完成后的小型重构）独立提交。

### 15.2 视觉风格定位

**拒绝烂俗科幻感**——不使用 2000 年代抛光金属 + 蓝紫渐变 + 霓虹流光的"赛博朋克 SaaS"美学。

**采用三风格混合**（PFL 作为多下游 Mod 共用框架，确立自身视觉身份，同时与 RimWorld 原版 UI 保持和谐）：

| 风格 | 在 PFL 航天器管理界面中的体现 | 占比 |
|------|-------------------------------|------|
| 瑞士国际主义 Swiss International | 12 列基础栅格、8px 基线节奏、单一 grotesk 字体、左对齐参差、留白作为构图元素、信息层级靠字号字重而非颜色 | 50% |
| 磁带盒未来主义 Cassette Futurism | 暖调近黑背景（CRT 荧光屏辉光）、等宽终端字体用于数字读数、L 形角标、横向状态条带、磁带卷轴式装饰 | 30% |
| 复古未来主义 Retro Futurism | 暖铜/冷青/军绿强调色（替代赛博朋克霓虹）、原子时代几何符号（圆/抛物线/星爆）、火箭轨迹线装饰、网点纹理 | 20% |

**视觉关键词**：工业仪表盘 + 1979 年《异形》Nostromo 控制室 + 1950 年代 NASA 控制台 + Helvetica 排印纪律。

### 15.3 配色方案（PFL 航天主题调色板，与 RimWorld 原版暗色窗口基调和谐）

| 角色 | 颜色 | Hex | 用途 |
|------|------|-----|------|
| 窗底背景 | 暖调近黑 | `#0D1018` | 主窗口背景（CRT 屏底） |
| 头部背景 | 深蓝灰 | `#1C222C` | 标题栏、Tab 栏底色 |
| 面板背景 | 深暖灰 | `#151A22` | 卡片、列表项底色 |
| 面板高亮 | 提亮暖灰 | `#1A1F28` | 选中卡片、展开区 |
| 主文字 | 银白 | `#E6ECF2` | 标题、正文 |
| 次要文字 | 蓝灰 | `#889196` | 元数据、说明、占位提示 |
| 边框 | 半透明白 | `rgba(255,255,255,0.08)` | 卡片边、分割线 |
| 强调色 A（暖铜） | 复古橙 | `#D48C3C` | 主操作按钮、发射方式选中 |
| 强调色 B（冷青） | 复古青 | `#3A8A7A` | PFL 入轨模式、轨迹参数 |
| 强调色 C（军绿） | 工业绿 | `#6B8E5A` | 已完工状态、施工进度 |
| 警告 | 锈红 | `#E76F51` | 取消设计、条件不满足 |
| 琥珀 | 警示橙 | `#F4A261` | 调试按钮、dev 区标识 |
| 暖白 | 米白 | `#FAF7F2` | 主按钮文字、高亮读数 |

> 三种强调色（暖铜/冷青/军绿）分别对应：载荷舱（运输）/ 入轨（轨道）/ 已完工（地面）。每个标签页主操作使用对应语义色，避免色彩滥用。

### 15.4 字体与字号层级

| 角色 | GameFont | 字号（px） | 字重 | 用途 |
|------|---------|-----------|------|------|
| Display | `GameFont.Medium` | 18 | 700 | 窗口主标题"航天器管理" |
| Title | `GameFont.Medium` | 16 | 600 | 标签页标题"航天器总览"等 |
| Body | `GameFont.Small` | 13 | 400 | 正文、状态字段值 |
| Label | `GameFont.Tiny` | 11 | 500 | 字段标签"发射台状态"等 |
| Caption | `GameFont.Tiny` | 11 | 400 | 元数据、占位提示、调试日志 |
| Mono | `GameFont.Tiny` | 11 | 400 | 数字读数（PocketMapId、坐标、高度） |

> 数字读数（如 PocketMapId #12345、坐标 (x,y,z)、目标高度 400.0 km）使用等宽对齐风格——通过 `Text.CurFontStyle.font` 切换到 `Courier New` 或保持 `GameFont.Tiny` 但用固定宽度 Rect 对齐。磁带未来主义要求"数字像读数而非文本"。

### 15.5 间距与栅格系统（瑞士国际主义纪律）

| 常量 | 值 | 用途 |
|------|-----|------|
| `SafePadH` | 32px | 窗口左右安全内边距 |
| `SafePadV` | 24px | 窗口上下安全内边距 |
| `SectionGap` | 8px | 区块间距（标题/列表/按钮组之间） |
| `RowHeight` | 22px | 信息行高（标签+值） |
| `RowGap` | 4px | 行间额外间距 |
| `ButtonHeight` | 32px | 标准按钮高度 |
| `ButtonGap` | 12px | 按钮组内间距 |
| `CardPad` | 12px | 卡片内边距 |
| `BaselineStep` | 8px | 基线节奏（所有 y 坐标尽量是 8 的倍数） |
| `GridCols` | 12 | 内容区虚拟 12 列栅格（手算划分，不实装 Grid Layout） |

> 所有 y 坐标对齐到 8px 基线节奏；所有 x 坐标对齐到 12 列栅格的列宽。这是瑞士国际主义的"数学网格"纪律在 IMGUI 中的手算实现。

### 15.6 装饰元素风格（磁带盒未来主义 + 复古未来主义）

| 元素 | 实现 | 用途 |
|------|------|------|
| L 形角标 | 四角 L 线（inset=6, arm=14），程序化绘制 | 主内容区四角，磁带卡座铬色感 |
| 横向状态条带 | 3px 实色条 + 主色左边条（`DrawSpecBar` 风格） | 总览页"发射台状态"行、施工页状态机当前态 |
| 网格线背景 | `DrawLightGrid` 浅色 1px 步进 40px | 轨迹页背景，磁带未来主义线框网格感 |
| 序号标签 | `#01` / `#02` 等两位数前缀 | 设计页 Part/载荷列表项 |
| URL 栏历史 | 顶部 26px 条，显示"装配台 #3 → 航天器管理 → 总览"路径 | 磁带未来主义"已录路径"感 |
| 原子时代符号 | 圆 + 抛物线 + 星爆 SVG 风格图标（不实装图片，纯 IMGUI 绘制） | Tab 栏图标、按钮装饰 |
| 网点纹理 | 1px 点阵步进 8px 半透明 | 卡片背景，复古印刷感 |

> 不使用外部图片/Texture2D 资源；所有装饰元素用 `Widgets.DrawLineHorizontal` / `DrawLineVertical` / `DrawBoxSolid` / `GUI.DrawTexture(BaseContent.WhiteTex)` 程序化绘制。

### 15.7 实施路径

| 阶段 | 内容 | 验收 |
|------|------|------|
| V1 | 创建 `SpacecraftUIPalette.cs` 集中定义所有颜色常量（PFL 自有调色板，与 RimWorld 原版暗色窗口和谐） | 编译通过；颜色常量可被引用 |
| V2 | 创建 `SpacecraftUIDecor.cs` 工具类（`DrawCornerLBrackets` / `DrawSpecBar` / `DrawLightGrid`） | 编译通过；独立单元测试在测试场景调用 |
| V3 | 重构 `Window_SpacecraftManagement.cs` 应用新配色、装饰、栅格（保持原 6 标签页结构与 OnXxx 契约不变） | 视觉对比图通过；编译通过 |
| V4 | 引入 `ISpacecraftPage` 接口，将 6 个 `DrawXxxTab` 重构为独立 Page 类（P1+ 重构） | 编译通过；标签页切换行为一致 |
| V5 | 引入指纹缓存（`lastRocketFingerprint` / `lastDesignFingerprint`） | 性能对比：高频打开关闭下帧时间下降 |
| V6 | override `PreOpen` / `PostClose` 管理状态 | 多次打开关闭无局部状态残留 |

> V1–V3 为视觉升级（可在 P1 期内完成，不破坏已通过验收）；V4–V6 为架构改进（P1+ 独立提交）。
>
> **当前进度（2026-08-23 归档）**：V1–V3 已完成；V4–V6 未启动。前端实现归档见 [Spacecraft-Management-UI-Frontend-Archive.md](Spacecraft-Management-UI-Frontend-Archive.md)。

### 15.8 不采用的设计

- **不采用** 2000 年代抛光金属 + 蓝紫渐变 + 霓虹流光的"赛博朋克 SaaS"美学
- **不采用** Synthwave 落日 + 棕榈树 + 紫粉霓虹的"夜驰"美学
- **不采用** Y2K 干净铬凝胶 + 数字乐观主义美学
- **不采用** Star Trek 银河联邦无菌洁净感

理由：上述风格与 PFL 的"工业拖网渔船式航天工程"定位不符，且偏离 RimWorld 原版的实用主义暗色 UI 基调，会破坏 PFL 作为多下游 Mod 共用框架的视觉普适性。

---

## English Translation

# Spacecraft Management UI Implementation Plan

> Status: Pending approval
> Date: 2026-08-21
> Nature: Formal plan. This phase is **planning only — no code implementation**.
> This document serves as the baseline for subsequent development; implementation begins after approval.

---

## 1. Background

Currently, ground assembly and launch in PFL have two disconnected pipelines:

- Vanilla TransportPod launch pipeline.
- PFL orbital insertion / interior pocket map pipeline.

There are too many rocket Gizmos and launch pad Gizmos with unclear boundaries; a unified "Spacecraft Management" entry point is missing to handle the full workflow of design, loading, launch mode, and trajectory planning.

---

## 2. Goals

Establish a **unified Spacecraft Management UI**, entered from the launch pad, to manage the single spacecraft currently on that pad:

1. Design the spacecraft.
2. Plan the launch mode (vanilla / PFL orbital insertion).
3. Plan the launch trajectory (PFL v1: target altitude + auto-circularize).
4. Unify interior entry, loading, and crew/item transfer management.
5. Consolidate rocket and launch pad Gizmos to avoid dual overlapping entry points.

---

## 3. Scope

### In Scope for This Phase

- Launch pad Gizmo as the sole entry point for "Spacecraft Management."
- Management scope: **the single spacecraft currently on the launch pad**.
- Design UI: **Phase 1 parameter form**; visual layout comes later.
- Cabin type enters the Design tab and determines whether an interior pocket map is generated.
- Interior map tentatively fixed at 5×5 with a fixed exit, linked to the ground rocket position.
- Adopt vanilla `MapPortal` / `PocketMapExit` / `Dialog_EnterPortal` mechanisms for genuine boarding.
- Vanilla destination selection remains handled by the vanilla world target selector.
- After a vanilla landing, a Spacecraft Cabin spawns a persistent crew cabin Building and reconnects the pocket map.
- Rocket Gizmo keeps only "Enter Rocket Cabin"; all other actions move into the management UI.

### Out of Scope for This Phase

- Visual drag-and-drop design layout.
- Colony-wide / orbital spacecraft master list.
- Re-launching a landed crew cabin.
- PFL landing / return-to-ground system.
- Backward compatibility for old saves (no downstream content in the current dev phase).
- Official DMS:NF Defs and content decoupling (currently all developed inside PFL; decoupling is later work).

---

## 4. Terminology

| Term | Meaning |
|------|---------|
| Spacecraft | The full project currently managed on the launch pad: design, construction, loading, launch, trajectory |
| Crew Cabin | The crewed capsule at the top of the rocket; becomes a persistent Building after a Spacecraft Cabin lands via vanilla launch |
| Standard Transport Pod | Type without a cabin body; can do PFL orbital insertion, but has no interior pocket map |
| Spacecraft Cabin | Type with an interior pocket map; can do PFL orbital insertion or vanilla landing while retaining the crew cabin |
| Boarding Hatch | The completed rocket itself, representing the cabin entrance on the ground |
| Interior Exit | The fixed exit cell in the 5×5 pocket map, corresponding to the ground rocket entrance cell |

---

## 5. Cabin Type and Launch Mode Constraints

Cabin type **does not directly dictate launch mode**; it only determines whether a cabin body exists and post-landing behavior.

| Type | Interior Pocket Map | PFL Orbital Insertion | Vanilla TransportPod | After Vanilla Landing |
|------|---------------------|-----------------------|----------------------|-----------------------|
| Standard Transport Pod | None | ✅ (no cabin body) | ✅ | Vanilla transport pod behavior: contents released, vessel dissolves |
| Spacecraft Cabin | ✅ 5×5 | ✅ | ✅ | Spawns persistent crew cabin Building at target tile, reconnects pocket map |

### Notes

- A Standard Transport Pod can also perform PFL orbital insertion, but **does not generate an interior map**.
- A Spacecraft Cabin allows both launch modes.
- If restrictions tighten later, adjust this matrix.

---

## 6. Unified Spacecraft Management UI

### 6.1 Entry Point

- **Launch Pad Gizmo: "Spacecraft Management"**
- Manages only the single spacecraft currently on the launch pad.
- Rocket Gizmo no longer carries design/launch/trajectory/loading management responsibilities.

### 6.2 Window Structure

Recommended tab layout:

| Tab | Function |
|-----|----------|
| Overview | Current spacecraft status, design summary, construction progress, fuel/payload/crew overview |
| Design | Model, cabin type, Parts, payload, frame size, whether to generate interior map |
| Construction | Material requirements, blueprint/frame/complete status |
| Cabin | Enter cabin, load crew/items, interior inspection |
| Launch | Launch mode selection, precondition checks, launch confirmation |
| Trajectory | PFL target altitude / auto-circularize; note that vanilla mode is handled by the vanilla target selector |

### 6.3 Design Tab (Phase 1: Form)

- Type selection:
  - Standard Transport Pod
  - Spacecraft Cabin
- Model/template.
- Part list: thrusters, tanks, staging, etc.
- Payload configuration: type, quantity, mounting position.
- Frame size.
- Whether to generate interior map: automatically determined by cabin type; Standard Transport Pod cannot generate one.

Visual layout will be implemented in Phase 2.

---

## 7. Boarding and Interior Transfer (Vanilla `MapPortal` Pattern)

Vanilla reference implementations:

- `MapPortal`
- `PocketMapExit`
- `PortalContainerProxy`
- `Dialog_EnterPortal`
- `JobDriver_EnterPortal`
- `LordJob_LoadAndEnterPortal`

### 7.1 Mapping to PFL

| Vanilla Object | PFL Equivalent |
|----------------|----------------|
| `MapPortal` | Rocket Building (boarding hatch) |
| `PocketMapExit` | Exit of the 5×5 interior map |
| `PortalContainerProxy` | Rocket's item transfer proxy |
| `Dialog_EnterPortal` | Loading/boarding window opened by "Enter Rocket Cabin" |
| `JobDriver_EnterPortal` | Job for pawns to physically walk into the cabin |
| `PocketMapUtility` | Generate/destroy the 5×5 interior map |

### 7.2 Flow

1. Player selects the rocket.
2. Rocket Gizmo has only "Enter Rocket Cabin."
3. Opens a window similar to `Dialog_EnterPortal`:
   - Select pawns to enter the cabin.
   - Select items to carry into the cabin.
4. Upon confirmation, via vanilla hauling/entering Jobs:
   - Pawns walk to the rocket boarding hatch;
   - Complete the entry action;
   - Pawns are transferred to the exit cell of the 5×5 interior map;
   - Items are deposited near the interior exit via `PortalContainerProxy`.
5. The interior also has a `PocketMapExit`, allowing players/pawns to return to the ground through the same exit.

### 7.3 Interior Map

- Fixed size: 5×5.
- Only one exit cell.
- The exit cell maps 1-to-1 to the ground rocket building entrance cell.
- Interior generated contents await future hull silhouette design; this phase only guarantees "exit + enterable/carriable."

---

## 8. Launch Management

### 8.1 Launch Mode

Selected on the management UI's "Launch" tab:

- **Vanilla TransportPod Launch**
  - Initiated only by the management UI.
  - Destination selection remains handled by the vanilla world target selector.
- **PFL Orbital Insertion Launch**
  - Uses target altitude parameter.
  - Automatically executes two-stage circularization / insertion.

### 8.2 Trajectory Planning (Phase 1)

- PFL v1 plans only:
  - Target orbital altitude.
  - Near-circular orbit.
  - Auto-circularization.
- Future expansions: orbital plane, inclination, apogee, transfer/rendezvous, etc.

### 8.3 Debug Buttons

- Rocket Gizmo no longer shows "Force Launch PFL (Debug)."
- The force launch button moves into the "Launch" tab of the Spacecraft Management UI and is only shown in dev mode / debug builds.

---

## 9. Persistent Crew Cabin After Vanilla Landing

### 9.1 Standard Transport Pod

- After vanilla launch, follows vanilla TransportPod behavior:
  - Contents released at target tile.
  - Vessel handled by vanilla logic.
  - No persistent crew cabin generated; no pocket map retained.

### 9.2 Spacecraft Cabin

- After vanilla launch and landing:
  - Spawns a persistent crew cabin Building at the target tile.
  - Reconnects the original 5×5 interior pocket map to the crew cabin.
  - It is not a single-use transport pod and does not dissolve like vanilla pods.
  - Players can continue entering the cabin.
- The crew cabin provides its own Gizmo:
  - **"Evacuate Crew Cabin and Deconstruct"**
  - Assigns pawns to deconstruct the Building.
  - Can reuse vanilla deconstruction logic directly without complex custom logic.
- After landing, management authority transfers to the crew cabin:
  - The original launch pad no longer manages the spacecraft remotely.
  - In this phase, the crew cabin only exists as an enterable persistent building; re-launching is not provided.
- If the crew cabin is destroyed:
  - Items and pawns transfer to the surrounding area of the crew cabin via `PortalContainerProxy` / drop behavior.
  - Destruction while in orbit is temporarily treated as deletion; TBD later.

---

## 10. Data Model Concept

Add/extend a "Spacecraft Project" aggregate object to store everything uniformly:

```text
SpacecraftProject
├── Basic Info
│   ├── Model/Template
│   ├── Cabin Type: Standard Transport Pod / Spacecraft Cabin
│   └── Whether to generate interior map
├── Design Data
│   ├── RocketDesignSpec
│   ├── Part list
│   ├── Payload list
│   └── Frame size
├── Construction Status
│   ├── Designing / Building / Complete
│   └── Linked ground rocket / blueprint / frame
├── Cabin Data
│   ├── Interior map ID
│   └── Exit / boarding hatch binding
├── Launch Data
│   ├── Launch mode: Vanilla / PFL
│   ├── PFL target altitude
│   ├── PFL auto-circularize parameters
│   └── Vanilla destination (handled by vanilla target selector)
└── Post-Landing Status
    ├── Persistent crew cabin Building
    └── Whether management authority has transferred
```

Existing objects continue handling low-level responsibilities:

- `CompAssemblyPad`: launch pad state machine.
- `CompRocketPocketMap`: rocket interior map association.
- `RocketLaunchManager`: unified launch dispatcher.
- `LaunchService`: PFL orbital insertion executor.
- `CompLaunchable`: vanilla launch executor.

---

## 11. Gizmo Trimming Plan

| Object | Kept Gizmos | Removed / Consolidated |
|--------|-------------|------------------------|
| Rocket | "Enter Rocket Cabin" (opens boarding window) | Launch..., Force Launch, Load/Unload Colonists, fuel, etc. all moved into management UI |
| Launch Pad | "Spacecraft Management" | Previous scattered design/launch/enter-cabin buttons consolidated into management UI |
| Landed Crew Cabin | "Enter Cabin" (if needed), "Evacuate Crew Cabin and Deconstruct" | No re-launch offered |

---

## 12. Implementation Phase Breakdown (For Execution)

| Phase | Content |
|-------|---------|
| P0 | Define `SpacecraftProject` data model, cabin type, launch mode/trajectory data |
| P1 | Launch pad "Spacecraft Management" window skeleton + Overview/Design/Launch/Trajectory form tabs |
| P2 | 5×5 interior map generation, exit binding, rocket boarding hatch |
| P3 | Loading/entry Jobs based on vanilla `MapPortal` pattern |
| P4 | Unified vanilla/PFL launch, trajectory parameters, precondition checks |
| P5 | Vanilla landing for Spacecraft Cabin: persistent crew cabin + map reconnect + deconstruct/transfer |
| P6 | Gizmo consolidation, move debug buttons into management UI |
| P7 | Visual design layout (Phase 2) |

---

## 13. Acceptance Criteria

1. Launch pad Gizmo opens "Spacecraft Management" and manages the spacecraft on the current pad.
2. Design tab allows selecting Standard Transport Pod / Spacecraft Cabin; Standard Transport Pod generates no interior map, Spacecraft Cabin generates a 5×5 map.
3. Rocket Gizmo has only "Enter Rocket Cabin."
4. "Enter Rocket Cabin" opens a `Dialog_EnterPortal`-like window; pawns/items genuinely enter via Jobs.
5. Launch tab allows selecting vanilla/PFL; vanilla hands off to the vanilla target selector, PFL uses target altitude and auto-circularizes.
6. After vanilla landing, Spacecraft Cabin spawns a persistent crew cabin and reconnects the pocket map; Standard Transport Pod follows vanilla behavior.
7. Landed crew cabin provides "Evacuate Crew Cabin and Deconstruct"; deconstruction transfers items/pawns to the surrounding area.
8. No backward compatibility for old saves; current development is all inside PFL.
9. Build, existing tests, and Def validation remain passing.

---

## 14. Risks and Future Extensions

- Grafting vanilla's `MapPortal` pattern onto PFL's existing pocket map/rocket lifecycle carries detail risks; focus verification in P2/P3.
- Re-launching a crew cabin is out of scope this phase; future work can extend it to "recoverable/transportable/redeployable."
- PFL landing / return-to-ground is not included in this phase.
- Visual design, colony-wide spacecraft list, and formal DMS:NF Def decoupling are future work.

---

## 15. Architecture Improvements and Visual Style Upgrade Proposals

> Status: Research conclusions and upgrade direction, to be implemented in P1+ after approval.
> Date: 2026-08-22
> Research subjects: DMSNF `Dialog_DMSColonialOffice` (Colonial Office) **architecture implementation** (for architectural comparison only), DNA of Retro Futurism / Swiss International / Cassette Futurism design styles, and RimWorld vanilla UI visual conventions.

### 15.1 Architecture Improvement Proposals (Based on Colonial Office Comparison)

Move `Window_SpacecraftManagement`'s current `enum Tab + switch` pattern toward Colonial Office's `IPage + Dictionary<Section, IPage>` polymorphic dispatch to satisfy the Open-Closed Principle. Under the current architecture, adding a 7th tab requires modifying the Window class itself, limiting future extensibility.

| Improvement | Current Implementation | Proposed Target | Priority |
|-------------|------------------------|-----------------|----------|
| Page organization | `private enum Tab` + 6 `DrawXxxTab(Rect)` + `switch` | `interface ISpacecraftPage { string Title; void Draw(Rect, Window_SpacecraftManagement host); }` + `Dictionary<Section, ISpacecraftPage>` polymorphic dispatch | P1+ |
| Caching strategy | Every frame `TryResolveRocketAndContext` scans thingGrid; no text measurement cache | Introduce "fingerprint detection" (`lastRocketFingerprint` / `lastDesignFingerprint`), recomputing layout and queries only when state changes | P1+ |
| Lifecycle | Relies on default `Window` behavior; no custom PreOpen/PostClose | Override `PreOpen` to centralize cache refresh + pause TimeSpeed; override `PostClose` to clear local state like `altitudeInputBuffer` | P1+ |
| UI ↔ Backend boundary | `protected virtual OnXxx()` placeholders (inheritance polymorphism) | Keep the `OnXxx` virtual method contract, but call `host.OnXxx()` inside Page classes to decouple Pages from concrete business logic | P2 |
| Class openness | `public class` + `protected virtual` (open inheritance) | Keep open; unlike Colonial Office's `internal sealed`, PFL allows downstream Mods to subclass and extend | Unchanged |
| Window instance | One independent instance per launch pad Building | Keep single-Building local management positioning; for future "colony-wide overview," create a separate `MainTabWindow_SpacecraftFleet` rather than polluting this class | Unchanged |

> ⚠️ Architecture improvements **should not rewrite the completed frontend skeleton during P1**, to avoid breaking the already-passed §13 acceptance criteria. Submit them separately as P1+ (a small refactor after P1 completes).

### 15.2 Visual Style Positioning

**Reject cliché sci-fi** — do not use the 2000s polished-metal + blue-purple gradient + neon-glow "Cyberpunk SaaS" aesthetic.

**Adopt a three-style blend** (establishing PFL's own visual identity as a shared framework for multiple downstream Mods, while staying harmonious with RimWorld's vanilla UI):

| Style | Expression in PFL Spacecraft Management UI | Share |
|-------|--------------------------------------------|-------|
| Swiss International | 12-column base grid, 8px baseline rhythm, single grotesk typeface, ragged left alignment, whitespace as a compositional element, hierarchy via type size/weight rather than color | 50% |
| Cassette Futurism | Warm near-black background (CRT phosphor glow), monospace terminal styling for numeric readouts, L-shaped corner brackets, horizontal status bars, cassette-reel decorative motifs | 30% |
| Retro Futurism | Warm copper / cold cyan / military green accents (replacing cyberpunk neon), atomic-age geometric symbols (circle/parabola/starburst), rocket trajectory line accents, dot-grid textures | 20% |

**Visual keywords**: industrial instrument panel + 1979 *Alien* Nostromo control room + 1950s NASA console + Helvetica typographic discipline.

### 15.3 Color Scheme (PFL Aerospace Theme Palette, Harmonious with RimWorld Vanilla Dark Windows)

| Role | Color | Hex | Usage |
|------|-------|-----|-------|
| Window background | Warm near-black | `#0D1018` | Main window background (CRT screen base) |
| Header background | Deep blue-gray | `#1C222C` | Title bar, tab bar base |
| Panel background | Deep warm gray | `#151A22` | Cards, list item base |
| Panel highlight | Lightened warm gray | `#1A1F28` | Selected cards, expanded regions |
| Primary text | Silver-white | `#E6ECF2` | Titles, body text |
| Secondary text | Blue-gray | `#889196` | Metadata, descriptions, placeholders |
| Border | Translucent white | `rgba(255,255,255,0.08)` | Card edges, dividers |
| Accent A (Warm Copper) | Retro orange | `#D48C3C` | Primary action buttons, selected launch mode |
| Accent B (Cold Cyan) | Retro cyan | `#3A8A7A` | PFL orbital insertion mode, trajectory parameters |
| Accent C (Military Green) | Industrial green | `#6B8E5A` | Completed status, construction progress |
| Warning | Rust red | `#E76F51` | Cancel design, unmet preconditions |
| Amber | Caution orange | `#F4A261` | Debug buttons, dev section indicators |
| Warm white | Off-white | `#FAF7F2` | Primary button text, highlighted readouts |

> The three accent colors (warm copper / cold cyan / military green) correspond respectively to: payload cabin (transport) / orbital insertion (orbit) / completed (ground). Each tab's primary action uses its corresponding semantic color to avoid color misuse.

### 15.4 Typography and Type Scale

| Role | GameFont | Size (px) | Weight | Usage |
|------|----------|-----------|--------|-------|
| Display | `GameFont.Medium` | 18 | 700 | Window main title "Spacecraft Management" |
| Title | `GameFont.Medium` | 16 | 600 | Tab titles such as "Spacecraft Overview" |
| Body | `GameFont.Small` | 13 | 400 | Body text, status field values |
| Label | `GameFont.Tiny` | 11 | 500 | Field labels such as "Launch Pad Status" |
| Caption | `GameFont.Tiny` | 11 | 400 | Metadata, placeholders, debug logs |
| Mono | `GameFont.Tiny` | 11 | 400 | Numeric readouts (PocketMapId, coordinates, altitude) |

> Numeric readouts (e.g., PocketMapId #12345, coordinates (x,y,z), target altitude 400.0 km) use monospace-aligned styling — switching `Text.CurFontStyle.font` to `Courier New` or keeping `GameFont.Tiny` aligned with fixed-width Rects. Cassette futurism demands that "numbers look like readouts, not prose."

### 15.5 Spacing and Grid System (Swiss International Discipline)

| Constant | Value | Usage |
|----------|-------|-------|
| `SafePadH` | 32px | Left/right safe window padding |
| `SafePadV` | 24px | Top/bottom safe window padding |
| `SectionGap` | 8px | Section spacing (between titles/lists/button groups) |
| `RowHeight` | 22px | Info row height (label + value) |
| `RowGap` | 4px | Extra spacing between rows |
| `ButtonHeight` | 32px | Standard button height |
| `ButtonGap` | 12px | Spacing within button groups |
| `CardPad` | 12px | Card inner padding |
| `BaselineStep` | 8px | Baseline rhythm (keep all y coordinates multiples of 8 where possible) |
| `GridCols` | 12 | Virtual 12-column content grid (hand-calculated, no Grid Layout implementation) |

> Align all y coordinates to the 8px baseline rhythm; align all x coordinates to the 12-column grid widths. This is the hand-calculated IMGUI realization of Swiss International's "mathematical grid" discipline.

### 15.6 Decorative Element Style (Cassette Futurism + Retro Futurism)

| Element | Implementation | Usage |
|---------|----------------|-------|
| L-shaped brackets | Four-corner L lines (inset=6, arm=14), procedurally drawn | Four corners of main content area, cassette-deck chrome feel |
| Horizontal status bar | 3px solid strip + primary-color left edge (`DrawSpecBar` style) | Overview "Launch Pad Status" row, Construction state machine active state |
| Grid line background | `DrawLightGrid` light 1px lines at 40px step | Trajectory tab background, cassette-futurism wireframe grid feel |
| Sequence label | `#01` / `#02` two-digit prefixes | Design tab Part/payload list items |
| URL bar history | Top 26px bar showing "Assembly Pad #3 → Spacecraft Management → Overview" | Cassette-futurism "recorded path" feel |
| Atomic-age symbols | Circle + parabola + starburst SVG-style icons (no image assets, pure IMGUI drawing) | Tab bar icons, button accents |
| Dot-grid texture | 1px dots at 8px step, translucent | Card backgrounds, retro print feel |

> Do not use external images or Texture2D assets; draw all decorative elements procedurally using `Widgets.DrawLineHorizontal` / `DrawLineVertical` / `DrawBoxSolid` / `GUI.DrawTexture(BaseContent.WhiteTex)`.

### 15.7 Implementation Path

| Phase | Content | Acceptance |
|-------|---------|------------|
| V1 | Create `SpacecraftUIPalette.cs` to centralize all color constants (PFL's own palette, harmonious with RimWorld vanilla dark windows) | Compiles; color constants are referenceable |
| V2 | Create `SpacecraftUIDecor.cs` utility class (`DrawCornerLBrackets` / `DrawSpecBar` / `DrawLightGrid`) | Compiles; standalone unit test calls in a test scene |
| V3 | Refactor `Window_SpacecraftManagement.cs` to apply the new palette, decorations, and grid (keep original 6-tab structure and OnXxx contract unchanged) | Visual comparison passes; compiles |
| V4 | Introduce `ISpacecraftPage` interface and refactor the 6 `DrawXxxTab` methods into standalone Page classes (P1+ refactor) | Compiles; tab switching behavior unchanged |
| V5 | Introduce fingerprint caching (`lastRocketFingerprint` / `lastDesignFingerprint`) | Performance comparison: frame time drops under frequent open/close |
| V6 | Override `PreOpen` / `PostClose` to manage state | No leftover local state across repeated open/close cycles |

> V1–V3 are visual upgrades (can be completed within P1 without breaking passed acceptance); V4–V6 are architectural improvements (separate P1+ commit).
>
> **Current progress (archived 2026-08-23)**: V1–V3 completed; V4–V6 not started. See [Spacecraft-Management-UI-Frontend-Archive.md](Spacecraft-Management-UI-Frontend-Archive.md) for the frontend implementation archive.

### 15.8 Explicitly Rejected Designs

- **Rejected**: 2000s polished-metal + blue-purple gradient + neon-glow "Cyberpunk SaaS" aesthetic
- **Rejected**: Synthwave sunset + palm trees + purple-pink neon "Outrun" aesthetic
- **Rejected**: Y2K clean chrome gel + digital optimism aesthetic
- **Rejected**: Star Trek United Federation sterile cleanliness

Rationale: These styles conflict with PFL's "industrial trawler aerospace engineering" positioning, diverge from RimWorld vanilla's pragmatic dark UI baseline, and would undermine PFL's visual universality as a shared framework for multiple downstream Mods.
