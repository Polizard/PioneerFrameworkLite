> [English Translation](#english-translation)

# 航天器管理界面 — 视觉风格规划

> 状态：已实施并归档（前端 V1–V3 已落地，V4–V6 未启动）
> 日期：2026-08-22
> 性质：前端视觉重构实施手册 + 当前视觉基准。本文档基于 [Spacecraft-Management-UI-Implementation-Plan.md](Spacecraft-Management-UI-Implementation-Plan.md) §15 升级建议细化。
> 调研对象：复古未来主义 / 瑞士国际主义 / 磁带盒未来主义三种设计风格 DNA、RimWorld 原版 UI 视觉规范。DMSNF 殖民办公室仅作 §15.1 架构对比参考，不作视觉基准。

---

## 1. 设计哲学

PFL 航天器管理界面服务于"工业拖网渔船式航天工程"——不是银河联邦无菌洁净感，不是赛博朋克 SaaS 美学，而是 1979 年《异形》Nostromo 控制室 + 1950 年代 NASA 控制台 + 瑞士排印纪律的混合体。

**定位声明**：PFL 作为多下游 Mod 共用框架，其视觉身份不应绑定任何单一下游 Mod（如 DMSNF），而应与 RimWorld 原版 UI 视觉和谐——沿用原版暗色窗口基调、`GameFont` 字体层级、`Widgets` 标准 API，在此底色上叠加 PFL 自身的航天工程装饰语言（L 形角标、SpecBar 等），确保任何下游 Mod 引用 PFL 窗口时不产生视觉割裂。

**核心信条**：

1. **形式追随功能**（瑞士国际主义）：每个像素都为信息传达服务。装饰不是点缀，是结构。
2. **温暖近黑的厚度感**（磁带未来主义）：CRT 荧光屏辉光、暗调背景上的米色字符、磁带卡座铬色边框。技术感觉沉重、在场、有死亡可能。
3. **乐观饱和强调色**（复古未来主义）：暖铜/冷青/军绿替代霓虹紫粉。每个标签页主操作使用对应语义色。
4. **数学网格纪律**：12 列基础栅格 + 8px 基线节奏。任何 y 坐标尽量是 8 的倍数，任何 x 坐标落在栅格列上。

**视觉关键词**：工业仪表盘 / Nostromo 控制室 / NASA 1950 控制台 / Helvetica 排印纪律 / 磁带卡座铬色 / 暖调近黑屏底。

---

## 2. 风格 DNA 混合策略

| 风格 | 占比 | 在 PFL 中的具体体现 |
|------|------|---------------------|
| 瑞士国际主义 Swiss International | 50% | 12 列基础栅格、8px 基线节奏、单一 grotesk 字体（GameFont.Small/Medium/Tiny 系统字体替代 Helvetica）、左对齐参差、留白作为构图元素、信息层级靠字号字重而非颜色 |
| 磁带盒未来主义 Cassette Futurism | 30% | 暖调近黑背景（CRT 荧光屏辉光）、等宽终端字体用于数字读数、L 形角标、横向状态条带、磁带卷轴式装饰、URL 栏历史路径 |
| 复古未来主义 Retro Futurism | 20% | 暖铜/冷青/军绿强调色（替代赛博朋克霓虹）、原子时代几何符号（圆/抛物线/星爆）、火箭轨迹线装饰、网点纹理 |

---

## 3. 调色板（PFL 航天主题，与 RimWorld 原版暗色窗口基调和谐）

### 3.1 中性色（瑞士国际主义基底）

```csharp
// 窗底背景 - 暖调近黑（CRT 屏底）
internal static readonly Color ColWindowBg = HexRgb("#0D1018");
// 头部背景 - 深蓝灰
internal static readonly Color ColHeaderBg = HexRgb("#1C222C");
// 侧栏背景 - 半透明深蓝灰
internal static readonly Color ColSidebarBg = new Color(0.07f, 0.09f, 0.12f, 0.92f);
// 面板背景 - 深暖灰
internal static readonly Color SpecPanelBg = HexRgb("#151A22");
// 面板高亮 - 提亮暖灰
internal static readonly Color SpecPanelBgHighlight = HexRgb("#1A1F28");
// 面板悬停 - 暖灰
internal static readonly Color SpecPanelBgHover = HexRgb("#1A2029");
// 边框 - 半透明白
internal static readonly Color ColBorder = new Color(1f, 1f, 1f, 0.08f);
// 分割线 - 暖灰
internal static readonly Color SpecDivider = HexRgb("#2E343D");
```

### 3.2 文字色

```csharp
// 主文字 - 银白
internal static readonly Color ColTextBody = HexRgb("#E6ECF2");
// 次要文字 - 蓝灰
internal static readonly Color ColTextMuted = HexRgb("#889196");
// 标题色 - 银白
internal static readonly Color SpecTextTitle = HexRgb("#E6ECF2");
// 暖白 - 米白
internal static readonly Color SpecWarmWhite = HexRgb("#FAF7F2");
```

### 3.3 强调色（复古未来主义饱和色）

```csharp
// 暖铜 - 主操作、原版 TransportPod 模式
internal static readonly Color SpecWarmCopper = HexRgb("#D48C3C");
internal static readonly Color SpecWarmCopperHover = HexRgb("#E4A060");
// 冷青 - PFL 入轨模式、轨迹参数
internal static readonly Color SpecColdCyan = HexRgb("#3A8A7A");
internal static readonly Color SpecColdCyanHover = HexRgb("#4A9A8A");
internal static readonly Color SpecColdCyanDisabled = new Color(58f/255f, 138f/255f, 122f/255f, 0.35f);
// 军绿 - 已完工状态、施工进度
internal static readonly Color SpecAccentMilitary = HexRgb("#6B8E5A");
internal static readonly Color SpecMilitaryButton = HexRgb("#5A7A4A");
internal static readonly Color SpecMilitaryButtonHover = HexRgb("#6B8E5A");
// 警告 - 锈红
internal static readonly Color SpecDanger = HexRgb("#E76F51");
// 琥珀 - 调试按钮
internal static readonly Color SpecAmber = HexRgb("#F4A261");
```

### 3.4 语义色映射（避免色彩滥用）

| 标签页 | 主操作语义色 | 状态展示色 |
|--------|-------------|-----------|
| 总览 | 暖铜 `#D48C3C`（新建设计） | 军绿（已完工）/ 锈红（取消） |
| 设计 | 无主操作（只读） | 银白（字段值） |
| 施工 | 军绿 `#6B8E5A`（确认生成框架） | 琥珀（调试直接发射） |
| 舱内 | 冷青 `#3A8A7A`（进入舱内） | 蓝灰（未生成时） |
| 发射 | 暖铜（原版方式）/ 冷青（PFL 入轨） | 锈红（条件不满足） |
| 轨迹 | 冷青 `#3A8A7A`（应用参数） | 蓝灰（输入框） |

---

## 4. 字体系统

### 4.1 GameFont 层级（RimWorld 原生字体替代 Helvetica）

| 角色 | GameFont | 字号 | 字重 | 用途 |
|------|---------|------|------|------|
| Display | `GameFont.Medium` | 18 | 700 | 窗口主标题"航天器管理 — 装配台" |
| Title | `GameFont.Medium` | 16 | 600 | 标签页标题"航天器总览"等 |
| Body | `GameFont.Small` | 13 | 400 | 正文、状态字段值、按钮文字 |
| Label | `GameFont.Tiny` | 11 | 500 | 字段标签"发射台状态"等（大写感） |
| Caption | `GameFont.Tiny` | 11 | 400 | 元数据、占位提示、调试日志 |
| Mono | `GameFont.Tiny` | 11 | 400 | 数字读数（PocketMapId、坐标、高度） |

### 4.2 数字读数等宽对齐

数字读数（PocketMapId #12345、坐标 (12,0,5)、目标高度 400.0 km）使用等宽风格——通过 `Text.CurFontStyle.font` 切换或固定宽度 Rect 对齐。

```csharp
// 伪代码：数字读数固定宽度对齐
private static void DrawMonospaceNumber(Rect rect, string number, Color color)
{
    Text.Font = GameFont.Tiny;
    Text.Anchor = TextAnchor.UpperRight;  // 右对齐让数字"对齐位数"
    GUI.color = color;
    Widgets.Label(rect, number);
    GUI.color = Color.white;
    Text.Anchor = TextAnchor.UpperLeft;
}
```

### 4.3 字距与行距

- 标题：`Text.Font = GameFont.Medium` 配合 `Text.Anchor = TextAnchor.UpperLeft` 左对齐
- 正文：默认左对齐，行高 22px（基于 RowHeight）
- 标签：左对齐，固定宽度 180px（栅格 6 列）
- 数字：右对齐，固定宽度 80–120px

---

## 5. 栅格与间距系统

### 5.1 12 列基础栅格（手算）

窗口内容区宽 760px − 安全内边距 32×2 = 696px。12 列栅格：

| 列数 | 宽度 | 用途示例 |
|------|------|---------|
| 12 列 | 696px | 全宽标题、按钮组、状态行 |
| 8 列 | 464px | 主内容卡片、列表 |
| 6 列 | 348px | 双栏布局左/右 |
| 4 列 | 232px | 信息行标签+值 |
| 3 列 | 174px | 字段标签 |
| 2 列 | 116px | 按钮宽度 |
| 1 列 | 58px | 间距、装饰 |

### 5.2 间距常量

```csharp
internal static class SpacecraftUISpacing
{
    internal const float SafePadH = 32f;
    internal const float SafePadV = 24f;
    internal const float SectionGap = 8f;
    internal const float RowHeight = 22f;
    internal const float RowGap = 4f;
    internal const float ButtonHeight = 32f;
    internal const float ButtonGap = 12f;
    internal const float CardPad = 12f;
    internal const float BaselineStep = 8f;  // 所有 y 坐标对齐到 8 的倍数
    internal const int GridCols = 12;
    internal const float UrlBarHeight = 26f;
    internal const float HeaderHeight = 64f;
    internal const float NavHeight = 32f;     // Tab 栏高度
}
```

### 5.3 8px 基线节奏

所有 y 坐标对齐到 8 的倍数：8, 16, 24, 32, 40, 48, 56, 64, 72, 80...

```csharp
// 工具方法：将任意 y 坐标对齐到 8px 基线
private static float SnapToBaseline(float y)
{
    return Mathf.CeilToInt(y / SpacecraftUISpacing.BaselineStep) * SpacecraftUISpacing.BaselineStep;
}
```

---

## 6. 装饰元素库

### 6.1 L 形角标（磁带卡座铬色感）

磁带卡座铬色装饰，四角 L 形边框线：

```csharp
/// <summary>
/// 在矩形四角绘制 L 形边框线，磁带卡座铬色装饰。
/// </summary>
internal static void DrawCornerLBrackets(Rect area, Color lineColor, float inset = 6f, float arm = 14f)
{
    GUI.color = lineColor;
    float x0 = area.x + inset;
    float y0 = area.y + inset;
    float x1 = area.xMax - inset;
    float y1 = area.yMax - inset;
    // 左上
    Widgets.DrawLineHorizontal(x0, y0, arm);
    Widgets.DrawLineVertical(x0, y0, arm);
    // 右上
    Widgets.DrawLineHorizontal(x1 - arm, y0, arm);
    Widgets.DrawLineVertical(x1, y0, arm);
    // 左下
    Widgets.DrawLineHorizontal(x0, y1, arm);
    Widgets.DrawLineVertical(x0, y1 - arm, arm);
    // 右下
    Widgets.DrawLineHorizontal(x1 - arm, y1, arm);
    Widgets.DrawLineVertical(x1, y1 - arm, arm);
    GUI.color = Color.white;
}
```

### 6.2 横向状态条带（SpecBar 风格）

3px 实色条 + 主色左边条 + 标签文字。用于状态机当前态、发射台状态行。

```csharp
internal static void DrawSpecBar(Rect r, string text, Color accentColor)
{
    const float strip = 3f;
    Widgets.DrawBoxSolid(r, SpacecraftUIPalette.SpecBarBg);  // #1C222C
    Widgets.DrawBoxSolid(new Rect(r.x, r.y, strip, r.height), accentColor);  // 主色左边条
    Rect textR = new Rect(r.x + strip + 6f, r.y + 6f, r.width - strip - 10f, r.height - 12f);
    DrawColoredLabel(textR, text, SpacecraftUIPalette.SpecTextTitle, GameFont.Small, TextAnchor.UpperLeft);
}
```

### 6.3 网格线背景（磁带未来主义线框网格）

```csharp
internal static void DrawLightGrid(Rect area, Color lineColor, float step = 40f)
{
    GUI.color = lineColor;
    for (float x = area.x; x < area.xMax; x += step)
        Widgets.DrawLineVertical(x, area.y, area.height);
    for (float y = area.y; y < area.yMax; y += step)
        Widgets.DrawLineHorizontal(area.x, y, area.width);
    GUI.color = Color.white;
}
```

### 6.4 URL 栏历史路径（磁带"已录路径"感）

顶部 26px 条，显示路径"装配台 #3 → 航天器管理 → 总览"。

```csharp
private void DrawUrlBar(Rect rect)
{
    Widgets.DrawBoxSolid(rect, SpacecraftUIPalette.ColHeaderBg);
    string path = $"装配台 #{pad?.ThingID ?? -1} → 航天器管理 → {TabTitle(currentTab)}";
    Text.Font = GameFont.Tiny;
    GUI.color = SpacecraftUIPalette.ColTextMuted;
    Widgets.Label(new Rect(rect.x + 12f, rect.y + 6f, rect.width - 12f, rect.height - 6f), path);
    GUI.color = Color.white;
}
```

### 6.5 序号标签（#01 / #02 两位数前缀）

设计页 Part/载荷列表项使用两位数前缀。

```csharp
private static string IndexLabel(int i)
{
    return $"#{i:D2}";  // #01, #02, ..., #10
}
```

### 6.6 网点纹理（复古印刷感）

1px 点阵步进 8px 半透明，用于卡片背景。

```csharp
internal static void DrawDotGrid(Rect area, Color dotColor, float step = 8f)
{
    GUI.color = dotColor;
    Texture2D tex = BaseContent.WhiteTex;
    for (float x = area.x; x < area.xMax; x += step)
        for (float y = area.y; y < area.yMax; y += step)
            GUI.DrawTexture(new Rect(x, y, 1f, 1f), tex);
    GUI.color = Color.white;
}
```

---

## 7. 组件样式规范

### 7.1 按钮（主要 / 次要 / 警告 / 调试）

| 类型 | 背景 | 边框 | 文字色 | 用途 |
|------|------|------|--------|------|
| 主要 | `SpecWarmCopper` | 无 | `SpecWarmWhite` | 新建设计、应用参数 |
| 次要 | `SpecPanelBg` | `ColBorder` | `ColTextBody` | 取消、关闭 |
| 警告 | `SpecPanelBg` | `SpecDanger` | `SpecDanger` | 取消设计 |
| 调试 | `SpecPanelBg` | `SpecAmber` | `SpecAmber` | 强制发射 PFL (调试) |
| 启用态 | 主色 | 无 | 暖白 | 选中标签页 |

### 7.2 卡片

```
┌─ L 形角标 ─────────────────────────────┐
│  [12px 内边距]                          │
│  ◆ 标题（GameFont.Small, 银白）         │
│  ───── 分割线（SpecDivider） ─────       │
│  字段行 × N（22px 行高）                 │
│  [12px 内边距]                          │
└────────────────────────────────────────┘
背景: SpecPanelBg (#151A22)
```

### 7.3 信息行（标签 + 值）

```
[180px 标签]    [剩余宽度 值]
发射台状态      已完工
设计型号        PF_Building_Rocket_...
```

- 标签：`GameFont.Tiny`，`ColTextMuted`，左对齐
- 值：`GameFont.Small`，`ColTextBody`，左对齐；数字读数右对齐

### 7.4 状态指示符

| 状态 | 符号 | 颜色 |
|------|------|------|
| 已完工/成功 | ✓ | `SpecAccentMilitary` (#6B8E5A) |
| 进行中/已生成 | ● | `SpecWarmCopper` (#D48C3C) |
| 等待/未生成 | ○ | `ColTextMuted` (#889196) |
| 错误/不满足 | ✗ | `SpecDanger` (#E76F51) |
| 调试/dev | ⚠ | `SpecAmber` (#F4A261) |

### 7.5 单选按钮

```
○  原版 TransportPod 发射（世界地格）
●  PFL 入轨发射（生成轨道实体）
```

- 选中：`●` + `SpecWarmCopper`/`SpecColdCyan`（按语义）
- 未选：`○` + `ColTextMuted`
- 按钮 Rect 整体可点击

---

## 8. 各标签页视觉布局规范

### 8.1 总览页（Overview）

```
┌─ URL 栏: 装配台 #3 → 航天器管理 → 总览 ───────────────────────┐
├─ 主标题: 航天器总览 (Display, 银白) ──────────── L 形角标 ─┤
│                                                              │
│ ┌─ SpecBar [暖铜色条] ────────────────────────────────────┐│
│ │ 发射台状态  已完工                                        ││
│ │ 设计型号    PF_Building_Rocket_...                       ││
│ │ 舱室类型    航天舱室                                      ││
│ │ 舱内地图    已生成 #12345                                 ││
│ └──────────────────────────────────────────────────────────┘│
│                                                              │
│ 设计摘要                                                     │
│   框架尺寸 3×3    口袋地图 60×60                            │
│   燃料量 0.0      Part 总数 2                               │
│                                                              │
│ 发射方式 [● PFL 入轨]                                       │
│                                                              │
│ [新建可回收]  [新建不可回收]  [取消设计]                    │
│   暖铜          暖铜            锈红                        │
└──────────────────────────────────────────────────────────────┘
```

### 8.2 设计页（Design — 纯只读）

```
┌─ URL 栏: ... → 设计 ─────────────────────────────────────────┐
├─ 主标题: 设计规格 — 只读展示 ──────────────────────────────┤
│ ⚠ 当前为只读视图（琥珀色提示）                              │
│                                                              │
│ 基础信息                                                     │
│   型号 DefName     PF_Building_Rocket_...                   │
│   框架尺寸         3×3                                      │
│   口袋地图尺寸     60×60                                    │
│   燃料量           0.0                                      │
│   舱室类型         航天舱室                                 │
│   是否生成舱内地图 是                                        │
│                                                              │
│ Part 列表 (2 项)                                             │
│ ┌─ 卡片 ─ L 形角标 ─────────────────────────────────────┐  │
│ │ #01 category=[thruster] defName=[...] qty=2 pos=(0,0)│  │
│ │ #02 category=[tank]     defName=[...] qty=1 pos=(1,0)│  │
│ └──────────────────────────────────────────────────────────┘  │
│                                                              │
│ 载荷列表 (0 项) — 网点纹理背景                               │
│   （空）                                                     │
└──────────────────────────────────────────────────────────────┘
```

### 8.3 施工页（Construction）

```
┌─ URL 栏: ... → 施工 ─────────────────────────────────────────┐
├─ 主标题: 施工状态 ──────────────────────────────────────────┤
│                                                              │
│ 状态机: [空闲] → [设计中] → [建造中] → [已完工] → (发射)    │
│          ──────── ★当前: [建造中]（军绿高亮） ────           │
│                                                              │
│ ┌─ SpecBar [军绿色条] ────────────────────────────────────┐│
│ │ 已关联火箭 Building  是                                  ││
│ │   • DefName  PF_Building_Rocket_...                     ││
│ │   • 位置    (12, 0, 5)                                  ││
│ │   • Spawned true                                        ││
│ └──────────────────────────────────────────────────────────┘│
│                                                              │
│ 施工进度                                                     │
│   • 框架生成 ✓ 是                                            │
│   • 完工     ✗ 否                                            │
│   • 缺失材料清单 (后续版本接入)                              │
│                                                              │
│ [确认设计并生成框架]  [直接发射 (调试)]                     │
│   军绿                  琥珀                                 │
└──────────────────────────────────────────────────────────────┘
```

### 8.4 舱内页（Cabin）

```
┌─ URL 栏: ... → 舱内 ────────────────────────────────────────┐
├─ 主标题: 舱内口袋地图 ──────────────────────────────────────┤
│                                                              │
│ ┌─ 卡片 ─ L 形角标 ─────────────────────────────────────┐  │
│ │ 地图状态  已生成                                       │  │
│ │   • PocketMapId  #12345  (等宽对齐)                   │  │
│ │   • 尺寸        5×5                                    │  │
│ │   • 出口绑定    (待后端定义)                          │  │
│ └──────────────────────────────────────────────────────────┘  │
│                                                              │
│ 舱内人员/物品概况 (只读)                                     │
│   • 自由殖民者  3                                            │
│   • 建筑      5                                              │
│   • 物品      12                                             │
│                                                              │
│ [进入火箭舱内]                                               │
│   冷青                                                       │
└──────────────────────────────────────────────────────────────┘
```

### 8.5 发射页（Launch）

```
┌─ URL 栏: ... → 发射 ────────────────────────────────────────┐
├─ 主标题: 发射管理 ──────────────────────────────────────────┤
│                                                              │
│ 当前火箭    PF_Building_Rocket_...                         │
│ 发射台状态  已完工                                          │
│                                                              │
│ 发射方式                                                     │
│ ○ 原版 TransportPod 发射（世界地格） — 暖铜                │
│ ● PFL 入轨发射（生成轨道实体）    — 冷青                  │
│                                                              │
│ 发射条件校验                                                 │
│   ✓ 已安装推进器                                             │
│   ✗ 燃料不足：当前工质 0.0 kg                                │
│   ✗ 缺少有人控制的控制台                                     │
│   ✗ 舱室未封闭：存在缺口                                     │
│                                                              │
│ [发射]                                                       │
│   按当前方式（暖铜/冷青）                                    │
│ ── 调试 ──                                                  │
│ [强制发射 PFL (调试)] (琥珀，dev only)                      │
└──────────────────────────────────────────────────────────────┘
```

### 8.6 轨迹页（Trajectory）

```
┌─ URL 栏: ... → 轨迹 ─── 背景网格线 ───────────────────────┐
├─ 主标题: 轨迹规划（首版） ─────────────────────────────────┤
│                                                              │
│ PFL 入轨参数                                                 │
│   目标轨道高度 (km): [400.0]    输入框 + 等宽数字            │
│   自动圆轨化        : [✓]       复选框 + 军绿勾选色         │
│                                                              │
│ 说明                                                         │
│   • 首版只支持近圆轨道。                                     │
│   • 轨道面/倾角/远地点等参数后续版本接入。                  │
│   • 原版 TransportPod 模式由原版世界目标选择器处理。       │
│                                                              │
│ [应用轨迹参数]                                               │
│   冷青                                                       │
└──────────────────────────────────────────────────────────────┘
```

---

## 9. 实施代码模板

### 9.1 SpacecraftUIPalette.cs 骨架

```csharp
using UnityEngine;

namespace PioneerFramework.GroundAssembly
{
    /// <summary>
    /// 航天器管理界面调色板。
    /// PFL 航天主题，与 RimWorld 原版暗色窗口基调和谐。
    /// </summary>
    internal static class SpacecraftUIPalette
    {
        // ── 中性色 ──
        internal static readonly Color ColWindowBg = HexRgb("#0D1018");
        internal static readonly Color ColHeaderBg = HexRgb("#1C222C");
        internal static readonly Color SpecPanelBg = HexRgb("#151A22");
        internal static readonly Color SpecPanelBgHighlight = HexRgb("#1A1F28");
        internal static readonly Color SpecPanelBgHover = HexRgb("#1A2029");
        internal static readonly Color ColBorder = new Color(1f, 1f, 1f, 0.08f);
        internal static readonly Color SpecDivider = HexRgb("#2E343D");
        internal static readonly Color SpecBarBg = HexRgb("#1C222C");

        // ── 文字色 ──
        internal static readonly Color ColTextBody = HexRgb("#E6ECF2");
        internal static readonly Color ColTextMuted = HexRgb("#889196");
        internal static readonly Color SpecWarmWhite = HexRgb("#FAF7F2");

        // ── 强调色 ──
        internal static readonly Color SpecWarmCopper = HexRgb("#D48C3C");
        internal static readonly Color SpecWarmCopperHover = HexRgb("#E4A060");
        internal static readonly Color SpecColdCyan = HexRgb("#3A8A7A");
        internal static readonly Color SpecColdCyanHover = HexRgb("#4A9A8A");
        internal static readonly Color SpecAccentMilitary = HexRgb("#6B8E5A");
        internal static readonly Color SpecMilitaryButton = HexRgb("#5A7A4A");
        internal static readonly Color SpecDanger = HexRgb("#E76F51");
        internal static readonly Color SpecAmber = HexRgb("#F4A261");

        private static Color HexRgb(string hex)
        {
            if (hex.Length >= 7 && hex[0] == '#')
            {
                int r = HexNibble(hex[1]) * 16 + HexNibble(hex[2]);
                int g = HexNibble(hex[3]) * 16 + HexNibble(hex[4]);
                int b = HexNibble(hex[5]) * 16 + HexNibble(hex[6]);
                return new Color(r / 255f, g / 255f, b / 255f, 1f);
            }
            return Color.white;
        }

        private static int HexNibble(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return 0;
        }
    }
}
```

### 9.2 SpacecraftUIDecor.cs 骨架

```csharp
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.GroundAssembly
{
    /// <summary>
    /// 航天器管理界面装饰元素绘制工具。
    /// 全部使用 IMGUI 程序化绘制，不依赖外部 Texture2D 资源。
    /// </summary>
    internal static class SpacecraftUIDecor
    {
        internal static void DrawCornerLBrackets(Rect area, Color lineColor, float inset = 6f, float arm = 14f) { /* 见 §6.1 */ }
        internal static void DrawSpecBar(Rect r, string text, Color accentColor) { /* 见 §6.2 */ }
        internal static void DrawLightGrid(Rect area, Color lineColor, float step = 40f) { /* 见 §6.3 */ }
        internal static void DrawDotGrid(Rect area, Color dotColor, float step = 8f) { /* 见 §6.7 */ }

        internal static void DrawColoredLabel(Rect r, string text, Color color, GameFont font, TextAnchor anchor)
        {
            Text.Font = font;
            Text.Anchor = anchor;
            GUI.color = color;
            Widgets.Label(r, text);
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
        }

        internal static void DrawCardBackground(Rect r, Color bg)
        {
            Widgets.DrawBoxSolid(r, bg);
            GUI.color = SpacecraftUIPalette.ColBorder;
            Widgets.DrawBoxSolid(new Rect(r.x, r.y, r.width, 1f), SpacecraftUIPalette.ColBorder);
            Widgets.DrawBoxSolid(new Rect(r.x, r.yMax - 1f, r.width, 1f), SpacecraftUIPalette.ColBorder);
            GUI.color = Color.white;
        }
    }
}
```

### 9.3 Window_SpacecraftManagement.cs 重构要点

重构 `Window_SpacecraftManagement.cs` 时保持以下不变：
- 6 标签页枚举与切换逻辑
- `OnXxx()` 虚方法契约
- `TryResolveRocketAndContext` 只读查询
- `Building pad` 构造参数

变更点：
- 所有颜色常量从 `SpacecraftUIPalette` 引用，移除硬编码 `new Color(...)`
- 所有装饰元素调用 `SpacecraftUIDecor.DrawXxx`
- 窗口背景调用 `GUI.DrawTexture(windowRect, BaseContent.WhiteTex)` 设置为 `ColWindowBg`
- Tab 栏调用 `DrawSpecBar` 或自定义 Tab 绘制
- 内容区四角调用 `DrawCornerLBrackets(contentRect, ColBorder)`
- 顶部 URL 栏调用 `DrawUrlBar(urlBarRect)`
- 信息行使用 `DrawInfoLine` 工具方法（含等宽数字对齐）

---

## 10. 验证方法

### 10.1 视觉对比验证

| # | 测试 | 期望 |
|---|------|------|
| V1 | 编译 PioneerFramework 项目 | 无错误 |
| V2 | 启动 RimWorld，放置装配台，打开管理界面 | 窗口背景为暖调近黑 `#0D1018`，非原版白底 |
| V3 | 检查 URL 栏 | 顶部 26px 条显示"装配台 #X → 航天器管理 → 当前标签页" |
| V4 | 检查 Tab 栏 | 6 个标签页，当前页底部有暖铜/冷青/军绿色强调线 |
| V5 | 检查内容区四角 | 4 个 L 形角标可见 |
| V6 | 切换到总览页 | 状态行使用 SpecBar（3px 实色左边条 + 深蓝灰底） |
| V7 | 切换到设计页 | Part 列表项使用 #01/#02 两位数前缀 |
| V8 | 切换到施工页 | 状态机当前态用军绿色高亮 |
| V9 | 切换到舱内页 | 卡片有 L 形角标，PocketMapId 等宽对齐 |
| V10 | 切换到发射页 | 单选按钮选中态使用语义色（暖铜/冷青） |
| V11 | 切换到轨迹页 | 背景有 40px 网格线 |
| V12 | 检查按钮 | 主操作使用对应语义色背景，调试按钮琥珀色边框 |

### 10.2 性能验证

| # | 测试 | 期望 |
|---|------|------|
| P1 | 高频打开关闭窗口 100 次 | 帧时间无显著增加（< 16ms） |
| P2 | 在窗口打开时连续切换标签页 | 帧时间稳定 |

### 10.3 一致性验证

| # | 测试 | 期望 |
|---|------|------|
| C1 | 与 RimWorld 原版窗口并排打开 | 视觉风格和谐（暗色基调一致、字体层级一致、装饰元素不突兀） |
| C2 | 在浅色/深色游戏背景下 | 窗口始终可读（暗背景已适配） |
| C3 | 在不同分辨率下（1080p / 1440p / 4K） | 栅格比例保持，无错位 |

---

## 11. 不采用的设计（明确拒绝）

| 风格 | 拒绝理由 |
|------|---------|
| 2000 年代赛博朋克 SaaS | 抛光金属 + 蓝紫渐变 + 霓虹流光，与"工业拖网渔船"定位不符 |
| Synthwave 夜驰 | 落日 + 棕榈树 + 紫粉霓虹，过于装饰性 |
| Y2K 数字乐观主义 | 干净铬凝胶 + 数字乐观，过于洁净 |
| Star Trek 银河联邦 | 无菌洁净感，与"工业拖网渔船式航天工程"矛盾 |

---

## 12. 后续扩展（不在本期范围）

- 自定义字体（替代 GameFont.Small/Medium/Tiny，引入类似 IBM Plex Mono 的等宽字体用于数字读数）
- 可视化拖拽设计布局（上游计划 §12 P7）
- 全殖民地航天器总列表（独立 `MainTabWindow_SpacecraftFleet`，本窗口不污染）
- 已着陆乘员舱的再次发射（上游计划 §3 后续）
- PFL 着陆/返回地面系统（上游计划 §3 后续）
- 轨道面/倾角/远地点/转移/交会（上游计划 §8.2 后续）

---

## English Translation

# Spacecraft Management UI — Visual Style Plan

> Status: Implemented and archived (frontend V1–V3 landed, V4–V6 not started)
> Date: 2026-08-22
> Nature: Frontend visual refactor implementation handbook + current visual baseline. Elaborated from the upgrade proposals in [Spacecraft-Management-UI-Implementation-Plan.md](Spacecraft-Management-UI-Implementation-Plan.md) §15.
> Research subjects: DNA of Retro Futurism / Swiss International / Cassette Futurism design styles, RimWorld vanilla UI visual conventions. DMSNF Colonial Office is used only as an architectural comparison in §15.1, not as a visual baseline.

---

## 1. Design Philosophy

The PFL Spacecraft Management UI serves "industrial trawler aerospace engineering" — not sterile Federation cleanliness, not Cyberpunk SaaS aesthetics, but a hybrid of the 1979 *Alien* Nostromo control room + 1950s NASA consoles + Swiss typographic discipline.

**Positioning Statement**: As a shared framework for multiple downstream Mods, PFL's visual identity should not bind to any single downstream Mod (such as DMSNF). Instead, it should harmonize with RimWorld's vanilla UI — reusing the vanilla dark window baseline, `GameFont` hierarchy, and standard `Widgets` APIs, while layering PFL's own aerospace engineering decorative language (L-shaped brackets, SpecBar, etc.) so that no downstream Mod experiences visual dissonance when referencing PFL windows.

**Core Tenets**:

1. **Form follows function** (Swiss International): every pixel serves information communication. Decoration is not ornament; it is structure.
2. **Warm near-black materiality** (Cassette Futurism): CRT phosphor glow, cream characters on dark backgrounds, cassette-deck chrome borders. Technology feels heavy, present, and mortal.
3. **Optimistic saturated accents** (Retro Futurism): warm copper / cold cyan / military green replace neon purple/pink. Each tab's primary action uses its corresponding semantic color.
4. **Mathematical grid discipline**: 12-column base grid + 8px baseline rhythm. Keep every y coordinate a multiple of 8 where possible, and align every x coordinate to a grid column.

**Visual keywords**: industrial instrument panel / Nostromo control room / 1950s NASA console / Helvetica typographic discipline / cassette-deck chrome / warm near-black screen base.

---

## 2. Style DNA Blending Strategy

| Style | Share | Concrete Expression in PFL |
|-------|-------|----------------------------|
| Swiss International | 50% | 12-column base grid, 8px baseline rhythm, single grotesk typeface (`GameFont.Small`/`Medium`/`Tiny` system fonts replacing Helvetica), ragged left alignment, whitespace as composition, hierarchy via size/weight rather than color |
| Cassette Futurism | 30% | Warm near-black background (CRT phosphor glow), monospace terminal styling for numeric readouts, L-shaped brackets, horizontal status bars, cassette-reel decorative motifs, URL bar history path |
| Retro Futurism | 20% | Warm copper / cold cyan / military green accents (replacing cyberpunk neon), atomic-age geometric symbols (circle/parabola/starburst), rocket trajectory line accents, dot-grid textures |

---

## 3. Color Palette (PFL Aerospace Theme, Harmonious with RimWorld Vanilla Dark Windows)

### 3.1 Neutrals (Swiss International Base)

```csharp
// Window background - warm near-black (CRT screen base)
internal static readonly Color ColWindowBg = HexRgb("#0D1018");
// Header background - deep blue-gray
internal static readonly Color ColHeaderBg = HexRgb("#1C222C");
// Sidebar background - translucent deep blue-gray
internal static readonly Color ColSidebarBg = new Color(0.07f, 0.09f, 0.12f, 0.92f);
// Panel background - deep warm gray
internal static readonly Color SpecPanelBg = HexRgb("#151A22");
// Panel highlight - lightened warm gray
internal static readonly Color SpecPanelBgHighlight = HexRgb("#1A1F28");
// Panel hover - warm gray
internal static readonly Color SpecPanelBgHover = HexRgb("#1A2029");
// Border - translucent white
internal static readonly Color ColBorder = new Color(1f, 1f, 1f, 0.08f);
// Divider - warm gray
internal static readonly Color SpecDivider = HexRgb("#2E343D");
```

### 3.2 Text Colors

```csharp
// Primary text - silver-white
internal static readonly Color ColTextBody = HexRgb("#E6ECF2");
// Secondary text - blue-gray
internal static readonly Color ColTextMuted = HexRgb("#889196");
// Title text - silver-white
internal static readonly Color SpecTextTitle = HexRgb("#E6ECF2");
// Warm white - off-white
internal static readonly Color SpecWarmWhite = HexRgb("#FAF7F2");
```

### 3.3 Accent Colors (Retro Futurism Saturated Hues)

```csharp
// Warm copper - primary actions, vanilla TransportPod mode
internal static readonly Color SpecWarmCopper = HexRgb("#D48C3C");
internal static readonly Color SpecWarmCopperHover = HexRgb("#E4A060");
// Cold cyan - PFL orbital insertion mode, trajectory parameters
internal static readonly Color SpecColdCyan = HexRgb("#3A8A7A");
internal static readonly Color SpecColdCyanHover = HexRgb("#4A9A8A");
internal static readonly Color SpecColdCyanDisabled = new Color(58f/255f, 138f/255f, 122f/255f, 0.35f);
// Military green - completed status, construction progress
internal static readonly Color SpecAccentMilitary = HexRgb("#6B8E5A");
internal static readonly Color SpecMilitaryButton = HexRgb("#5A7A4A");
internal static readonly Color SpecMilitaryButtonHover = HexRgb("#6B8E5A");
// Warning - rust red
internal static readonly Color SpecDanger = HexRgb("#E76F51");
// Amber - debug buttons
internal static readonly Color SpecAmber = HexRgb("#F4A261");
```

### 3.4 Semantic Color Mapping (Preventing Color Misuse)

| Tab | Primary Action Semantic Color | Status Display Color |
|-----|-------------------------------|----------------------|
| Overview | Warm copper `#D48C3C` (New Design) | Military green (Complete) / Rust red (Cancel) |
| Design | No primary action (read-only) | Silver-white (field values) |
| Construction | Military green `#6B8E5A` (Confirm & Spawn Frame) | Amber (Debug Direct Launch) |
| Cabin | Cold cyan `#3A8A7A` (Enter Cabin) | Blue-gray (when not generated) |
| Launch | Warm copper (Vanilla mode) / Cold cyan (PFL orbital) | Rust red (preconditions unmet) |
| Trajectory | Cold cyan `#3A8A7A` (Apply Parameters) | Blue-gray (input box) |

---

## 4. Typography System

### 4.1 `GameFont` Hierarchy (RimWorld Native Fonts Replacing Helvetica)

| Role | GameFont | Size | Weight | Usage |
|------|----------|------|--------|-------|
| Display | `GameFont.Medium` | 18 | 700 | Window main title "Spacecraft Management — Assembly Pad" |
| Title | `GameFont.Medium` | 16 | 600 | Tab titles such as "Spacecraft Overview" |
| Body | `GameFont.Small` | 13 | 400 | Body text, status field values, button text |
| Label | `GameFont.Tiny` | 11 | 500 | Field labels such as "Launch Pad Status" (uppercase feel) |
| Caption | `GameFont.Tiny` | 11 | 400 | Metadata, placeholders, debug logs |
| Mono | `GameFont.Tiny` | 11 | 400 | Numeric readouts (PocketMapId, coordinates, altitude) |

### 4.2 Monospace Alignment for Numeric Readouts

Numeric readouts (PocketMapId #12345, coordinates (12,0,5), target altitude 400.0 km) use monospace styling — via `Text.CurFontStyle.font` switching or fixed-width Rect alignment.

```csharp
// Pseudocode: fixed-width alignment for numeric readouts
private static void DrawMonospaceNumber(Rect rect, string number, Color color)
{
    Text.Font = GameFont.Tiny;
    Text.Anchor = TextAnchor.UpperRight;  // Right-align so digits line up by place value
    GUI.color = color;
    Widgets.Label(rect, number);
    GUI.color = Color.white;
    Text.Anchor = TextAnchor.UpperLeft;
}
```

### 4.3 Tracking and Leading

- Titles: `Text.Font = GameFont.Medium` with `Text.Anchor = TextAnchor.UpperLeft`, left-aligned
- Body: default left-aligned, 22px row height (based on `RowHeight`)
- Labels: left-aligned, fixed 180px width (6 grid columns)
- Numbers: right-aligned, fixed 80–120px width

---

## 5. Grid and Spacing System

### 5.1 12-Column Base Grid (Hand-Calculated)

Window content width 760px − safe padding 32×2 = 696px. 12-column grid:

| Columns | Width | Example Usage |
|---------|-------|---------------|
| 12 cols | 696px | Full-width titles, button groups, status rows |
| 8 cols | 464px | Primary content cards, lists |
| 6 cols | 348px | Two-column layout left/right |
| 4 cols | 232px | Info row label + value |
| 3 cols | 174px | Field labels |
| 2 cols | 116px | Button width |
| 1 col | 58px | Spacing, accents |

### 5.2 Spacing Constants

```csharp
internal static class SpacecraftUISpacing
{
    internal const float SafePadH = 32f;
    internal const float SafePadV = 24f;
    internal const float SectionGap = 8f;
    internal const float RowHeight = 22f;
    internal const float RowGap = 4f;
    internal const float ButtonHeight = 32f;
    internal const float ButtonGap = 12f;
    internal const float CardPad = 12f;
    internal const float BaselineStep = 8f;  // Align all y coordinates to multiples of 8
    internal const int GridCols = 12;
    internal const float UrlBarHeight = 26f;
    internal const float HeaderHeight = 64f;
    internal const float NavHeight = 32f;     // Tab bar height
}
```

### 5.3 8px Baseline Rhythm

Align all y coordinates to multiples of 8: 8, 16, 24, 32, 40, 48, 56, 64, 72, 80...

```csharp
// Helper: snap any y coordinate to the 8px baseline
private static float SnapToBaseline(float y)
{
    return Mathf.CeilToInt(y / SpacecraftUISpacing.BaselineStep) * SpacecraftUISpacing.BaselineStep;
}
```

---

## 6. Decorative Element Library

### 6.1 L-Shaped Brackets (Cassette-Deck Chrome Feel)

Cassette-deck chrome decoration — L-shaped border lines at all four corners:

```csharp
/// <summary>
/// Draws L-shaped border lines at the four corners of a rectangle, cassette-deck chrome style.
/// </summary>
internal static void DrawCornerLBrackets(Rect area, Color lineColor, float inset = 6f, float arm = 14f)
{
    GUI.color = lineColor;
    float x0 = area.x + inset;
    float y0 = area.y + inset;
    float x1 = area.xMax - inset;
    float y1 = area.yMax - inset;
    // Top-left
    Widgets.DrawLineHorizontal(x0, y0, arm);
    Widgets.DrawLineVertical(x0, y0, arm);
    // Top-right
    Widgets.DrawLineHorizontal(x1 - arm, y0, arm);
    Widgets.DrawLineVertical(x1, y0, arm);
    // Bottom-left
    Widgets.DrawLineHorizontal(x0, y1, arm);
    Widgets.DrawLineVertical(x0, y1 - arm, arm);
    // Bottom-right
    Widgets.DrawLineHorizontal(x1 - arm, y1, arm);
    Widgets.DrawLineVertical(x1, y1 - arm, arm);
    GUI.color = Color.white;
}
```

### 6.2 Horizontal Status Bar (`SpecBar` Style)

3px solid strip + primary-color left edge + label text. Used for active state-machine state and launch pad status rows.

```csharp
internal static void DrawSpecBar(Rect r, string text, Color accentColor)
{
    const float strip = 3f;
    Widgets.DrawBoxSolid(r, SpacecraftUIPalette.SpecBarBg);  // #1C222C
    Widgets.DrawBoxSolid(new Rect(r.x, r.y, strip, r.height), accentColor);  // Primary-color left bar
    Rect textR = new Rect(r.x + strip + 6f, r.y + 6f, r.width - strip - 10f, r.height - 12f);
    DrawColoredLabel(textR, text, SpacecraftUIPalette.SpecTextTitle, GameFont.Small, TextAnchor.UpperLeft);
}
```

### 6.3 Grid Line Background (Cassette-Futurism Wireframe Grid)

```csharp
internal static void DrawLightGrid(Rect area, Color lineColor, float step = 40f)
{
    GUI.color = lineColor;
    for (float x = area.x; x < area.xMax; x += step)
        Widgets.DrawLineVertical(x, area.y, area.height);
    for (float y = area.y; y < area.yMax; y += step)
        Widgets.DrawLineHorizontal(area.x, y, area.width);
    GUI.color = Color.white;
}
```

### 6.4 URL Bar History Path (Cassette "Recorded Path" Feel)

Top 26px bar showing the path "Assembly Pad #3 → Spacecraft Management → Overview."

```csharp
private void DrawUrlBar(Rect rect)
{
    Widgets.DrawBoxSolid(rect, SpacecraftUIPalette.ColHeaderBg);
    string path = $"Assembly Pad #{pad?.ThingID ?? -1} → Spacecraft Management → {TabTitle(currentTab)}";
    Text.Font = GameFont.Tiny;
    GUI.color = SpacecraftUIPalette.ColTextMuted;
    Widgets.Label(new Rect(rect.x + 12f, rect.y + 6f, rect.width - 12f, rect.height - 6f), path);
    GUI.color = Color.white;
}
```

### 6.5 Sequence Labels (`#01` / `#02` Two-Digit Prefix)

Part/payload list items on the Design tab use a two-digit prefix.

```csharp
private static string IndexLabel(int i)
{
    return $"#{i:D2}";  // #01, #02, ..., #10
}
```

### 6.6 Dot-Grid Texture (Retro Print Feel)

Translucent 1px dot matrix at 8px step, used for card backgrounds.

```csharp
internal static void DrawDotGrid(Rect area, Color dotColor, float step = 8f)
{
    GUI.color = dotColor;
    Texture2D tex = BaseContent.WhiteTex;
    for (float x = area.x; x < area.xMax; x += step)
        for (float y = area.y; y < area.yMax; y += step)
            GUI.DrawTexture(new Rect(x, y, 1f, 1f), tex);
    GUI.color = Color.white;
}
```

---

## 7. Component Style Specifications

### 7.1 Buttons (Primary / Secondary / Warning / Debug)

| Type | Background | Border | Text Color | Usage |
|------|------------|--------|------------|-------|
| Primary | `SpecWarmCopper` | None | `SpecWarmWhite` | New Design, Apply Parameters |
| Secondary | `SpecPanelBg` | `ColBorder` | `ColTextBody` | Cancel, Close |
| Warning | `SpecPanelBg` | `SpecDanger` | `SpecDanger` | Cancel Design |
| Debug | `SpecPanelBg` | `SpecAmber` | `SpecAmber` | Force Launch PFL (Debug) |
| Active | Primary color | None | Warm white | Selected tab |

### 7.2 Cards

```
┌─ L-Shaped Brackets ────────────────────┐
│  [12px padding]                        │
│  ◆ Title (GameFont.Small, silver)      │
│  ───── Divider (SpecDivider) ─────     │
│  Field rows × N (22px row height)      │
│  [12px padding]                        │
└────────────────────────────────────────┘
Background: SpecPanelBg (#151A22)
```

### 7.3 Info Rows (Label + Value)

```
[180px label]      [remaining width value]
Launch Pad Status  Complete
Design Model       PF_Building_Rocket_...
```

- Label: `GameFont.Tiny`, `ColTextMuted`, left-aligned
- Value: `GameFont.Small`, `ColTextBody`, left-aligned; numeric readouts right-aligned

### 7.4 Status Indicators

| Status | Symbol | Color |
|--------|--------|-------|
| Complete / Success | ✓ | `SpecAccentMilitary` (#6B8E5A) |
| In Progress / Generated | ● | `SpecWarmCopper` (#D48C3C) |
| Waiting / Not Generated | ○ | `ColTextMuted` (#889196) |
| Error / Unmet | ✗ | `SpecDanger` (#E76F51) |
| Debug / dev | ⚠ | `SpecAmber` (#F4A261) |

### 7.5 Radio Buttons

```
○  Vanilla TransportPod Launch (world tile)
●  PFL Orbital Insertion Launch (spawn orbital entity)
```

- Selected: `●` + `SpecWarmCopper` / `SpecColdCyan` (per semantic role)
- Unselected: `○` + `ColTextMuted`
- Entire button Rect is clickable

---

## 8. Visual Layout Specifications per Tab

### 8.1 Overview Tab

```
┌─ URL Bar: Assembly Pad #3 → Spacecraft Management → Overview ┐
├─ Main Title: Spacecraft Overview (Display, silver) ─ L-Brk ──┤
│                                                              │
│ ┌─ SpecBar [warm copper strip] ───────────────────────────┐│
│ │ Launch Pad Status  Complete                               ││
│ │ Design Model       PF_Building_Rocket_...                ││
│ │ Cabin Type         Spacecraft Cabin                       ││
│ │ Interior Map       Generated #12345                       ││
│ └──────────────────────────────────────────────────────────┘│
│                                                              │
│ Design Summary                                               │
│   Frame Size 3×3    Pocket Map 60×60                        │
│   Fuel 0.0          Part Count 2                            │
│                                                              │
│ Launch Mode [● PFL Orbital]                                  │
│                                                              │
│ [New Recoverable]  [New Expendable]  [Cancel Design]        │
│   Warm copper        Warm copper       Rust red             │
└──────────────────────────────────────────────────────────────┘
```

### 8.2 Design Tab (Read-Only)

```
┌─ URL Bar: ... → Design ──────────────────────────────────────┐
├─ Main Title: Design Specs — Read-Only View ──────────────────┤
│ ⚠ Read-only view (amber hint)                                │
│                                                              │
│ Basic Info                                                   │
│   Model DefName        PF_Building_Rocket_...               │
│   Frame Size           3×3                                  │
│   Pocket Map Size      60×60                                │
│   Fuel                 0.0                                  │
│   Cabin Type           Spacecraft Cabin                     │
│   Generate Interior    Yes                                  │
│                                                              │
│ Part List (2 items)                                          │
│ ┌─ Card ─ L-Shaped Brackets ────────────────────────────┐  │
│ │ #01 category=[thruster] defName=[...] qty=2 pos=(0,0)│  │
│ │ #02 category=[tank]     defName=[...] qty=1 pos=(1,0)│  │
│ └──────────────────────────────────────────────────────────┘  │
│                                                              │
│ Payload List (0 items) — dot-grid background                 │
│   (empty)                                                    │
└──────────────────────────────────────────────────────────────┘
```

### 8.3 Construction Tab

```
┌─ URL Bar: ... → Construction ────────────────────────────────┐
├─ Main Title: Construction Status ────────────────────────────┤
│                                                              │
│ State: [Idle] → [Designing] → [Building] → [Complete] → (Launch)
│         ──────── ★Current: [Building] (military green) ──    │
│                                                              │
│ ┌─ SpecBar [military green strip] ────────────────────────┐│
│ │ Linked Rocket Building  Yes                              ││
│ │   • DefName  PF_Building_Rocket_...                     ││
│ │   • Pos      (12, 0, 5)                                 ││
│ │   • Spawned  true                                       ││
│ └──────────────────────────────────────────────────────────┘│
│                                                              │
│ Construction Progress                                        │
│   • Frame Spawned  ✓ Yes                                     │
│   • Completed      ✗ No                                      │
│   • Missing Materials (future version)                       │
│                                                              │
│ [Confirm & Spawn Frame]  [Direct Launch (Debug)]             │
│   Military green           Amber                             │
└──────────────────────────────────────────────────────────────┘
```

### 8.4 Cabin Tab

```
┌─ URL Bar: ... → Cabin ───────────────────────────────────────┐
├─ Main Title: Interior Pocket Map ────────────────────────────┤
│                                                              │
│ ┌─ Card ─ L-Shaped Brackets ────────────────────────────┐  │
│ │ Map Status  Generated                                  │  │
│ │   • PocketMapId  #12345  (monospace aligned)          │  │
│ │   • Size         5×5                                   │  │
│ │   • Exit Binding (pending backend definition)          │  │
│ └──────────────────────────────────────────────────────────┘│
│                                                              │
│ Interior Crew/Item Overview (read-only)                      │
│   • Free Colonists  3                                        │
│   • Buildings       5                                        │
│   • Items           12                                       │
│                                                              │
│ [Enter Rocket Cabin]                                         │
│   Cold cyan                                                  │
└──────────────────────────────────────────────────────────────┘
```

### 8.5 Launch Tab

```
┌─ URL Bar: ... → Launch ──────────────────────────────────────┐
├─ Main Title: Launch Management ──────────────────────────────┤
│                                                              │
│ Current Rocket     PF_Building_Rocket_...                   │
│ Launch Pad Status  Complete                                 │
│                                                              │
│ Launch Mode                                                  │
│ ○ Vanilla TransportPod Launch (world tile) — warm copper    │
│ ● PFL Orbital Insertion Launch (orbital)   — cold cyan      │
│                                                              │
│ Launch Precondition Checks                                   │
│   ✓ Thrusters installed                                      │
│   ✗ Insufficient fuel: current propellant 0.0 kg            │
│   ✗ Missing manned console                                   │
│   ✗ Cabin not sealed: gap detected                           │
│                                                              │
│ [Launch]                                                     │
│   Colored by active mode (warm copper / cold cyan)          │
│ ── Debug ──                                                  │
│ [Force Launch PFL (Debug)] (amber, dev only)                │
└──────────────────────────────────────────────────────────────┘
```

### 8.6 Trajectory Tab

```
┌─ URL Bar: ... → Trajectory ─── grid line background ─────────┐
├─ Main Title: Trajectory Planning (v1) ───────────────────────┤
│                                                              │
│ PFL Orbital Insertion Parameters                             │
│   Target Orbit Altitude (km): [400.0]   input + mono digits │
│   Auto-Circularize          : [✓]       checkbox + mil green│
│                                                              │
│ Notes                                                        │
│   • v1 supports near-circular orbits only.                   │
│   • Orbital plane / inclination / apogee come later.        │
│   • Vanilla TransportPod uses the vanilla world selector.   │
│                                                              │
│ [Apply Trajectory Parameters]                                │
│   Cold cyan                                                  │
└──────────────────────────────────────────────────────────────┘
```

---

## 9. Implementation Code Templates

### 9.1 `SpacecraftUIPalette.cs` Skeleton

```csharp
using UnityEngine;

namespace PioneerFramework.GroundAssembly
{
    /// <summary>
    /// Color palette for the Spacecraft Management UI.
    /// PFL aerospace theme, harmonious with RimWorld vanilla dark windows.
    /// </summary>
    internal static class SpacecraftUIPalette
    {
        // ── Neutrals ──
        internal static readonly Color ColWindowBg = HexRgb("#0D1018");
        internal static readonly Color ColHeaderBg = HexRgb("#1C222C");
        internal static readonly Color SpecPanelBg = HexRgb("#151A22");
        internal static readonly Color SpecPanelBgHighlight = HexRgb("#1A1F28");
        internal static readonly Color SpecPanelBgHover = HexRgb("#1A2029");
        internal static readonly Color ColBorder = new Color(1f, 1f, 1f, 0.08f);
        internal static readonly Color SpecDivider = HexRgb("#2E343D");
        internal static readonly Color SpecBarBg = HexRgb("#1C222C");

        // ── Text colors ──
        internal static readonly Color ColTextBody = HexRgb("#E6ECF2");
        internal static readonly Color ColTextMuted = HexRgb("#889196");
        internal static readonly Color SpecWarmWhite = HexRgb("#FAF7F2");

        // ── Accent colors ──
        internal static readonly Color SpecWarmCopper = HexRgb("#D48C3C");
        internal static readonly Color SpecWarmCopperHover = HexRgb("#E4A060");
        internal static readonly Color SpecColdCyan = HexRgb("#3A8A7A");
        internal static readonly Color SpecColdCyanHover = HexRgb("#4A9A8A");
        internal static readonly Color SpecAccentMilitary = HexRgb("#6B8E5A");
        internal static readonly Color SpecMilitaryButton = HexRgb("#5A7A4A");
        internal static readonly Color SpecDanger = HexRgb("#E76F51");
        internal static readonly Color SpecAmber = HexRgb("#F4A261");

        private static Color HexRgb(string hex)
        {
            if (hex.Length >= 7 && hex[0] == '#')
            {
                int r = HexNibble(hex[1]) * 16 + HexNibble(hex[2]);
                int g = HexNibble(hex[3]) * 16 + HexNibble(hex[4]);
                int b = HexNibble(hex[5]) * 16 + HexNibble(hex[6]);
                return new Color(r / 255f, g / 255f, b / 255f, 1f);
            }
            return Color.white;
        }

        private static int HexNibble(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return 0;
        }
    }
}
```

### 9.2 `SpacecraftUIDecor.cs` Skeleton

```csharp
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.GroundAssembly
{
    /// <summary>
    /// Decorative drawing utilities for the Spacecraft Management UI.
    /// Drawn procedurally via IMGUI with no external Texture2D assets.
    /// </summary>
    internal static class SpacecraftUIDecor
    {
        internal static void DrawCornerLBrackets(Rect area, Color lineColor, float inset = 6f, float arm = 14f) { /* see §6.1 */ }
        internal static void DrawSpecBar(Rect r, string text, Color accentColor) { /* see §6.2 */ }
        internal static void DrawLightGrid(Rect area, Color lineColor, float step = 40f) { /* see §6.3 */ }
        internal static void DrawDotGrid(Rect area, Color dotColor, float step = 8f) { /* see §6.6 */ }

        internal static void DrawColoredLabel(Rect r, string text, Color color, GameFont font, TextAnchor anchor)
        {
            Text.Font = font;
            Text.Anchor = anchor;
            GUI.color = color;
            Widgets.Label(r, text);
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
        }

        internal static void DrawCardBackground(Rect r, Color bg)
        {
            Widgets.DrawBoxSolid(r, bg);
            GUI.color = SpacecraftUIPalette.ColBorder;
            Widgets.DrawBoxSolid(new Rect(r.x, r.y, r.width, 1f), SpacecraftUIPalette.ColBorder);
            Widgets.DrawBoxSolid(new Rect(r.x, r.yMax - 1f, r.width, 1f), SpacecraftUIPalette.ColBorder);
            GUI.color = Color.white;
        }
    }
}
```

### 9.3 `Window_SpacecraftManagement.cs` Refactoring Key Points

When refactoring `Window_SpacecraftManagement.cs`, keep the following unchanged:
- 6-tab enum and switching logic
- `OnXxx()` virtual method contract
- `TryResolveRocketAndContext` read-only query
- `Building pad` constructor parameter

Changes:
- Reference all color constants from `SpacecraftUIPalette`; remove hardcoded `new Color(...)`
- Call `SpacecraftUIDecor.DrawXxx` for all decorative elements
- Draw window background with `GUI.DrawTexture(windowRect, BaseContent.WhiteTex)` tinted to `ColWindowBg`
- Use `DrawSpecBar` or custom tab drawing for the tab bar
- Call `DrawCornerLBrackets(contentRect, ColBorder)` on the four corners of the content area
- Call `DrawUrlBar(urlBarRect)` for the top URL bar
- Use a `DrawInfoLine` helper (with monospace numeric alignment) for info rows

---

## 10. Verification Methods

### 10.1 Visual Comparison Verification

| # | Test | Expected |
|---|------|----------|
| V1 | Build PioneerFramework project | No errors |
| V2 | Launch RimWorld, place an assembly pad, open the management UI | Window background is warm near-black `#0D1018`, not vanilla white |
| V3 | Check URL bar | Top 26px bar shows "Assembly Pad #X → Spacecraft Management → active tab" |
| V4 | Check tab bar | 6 tabs; active tab has warm copper / cold cyan / military green bottom accent line |
| V5 | Check content area corners | 4 L-shaped brackets visible |
| V6 | Switch to Overview tab | Status rows use SpecBar (3px solid left strip + deep blue-gray base) |
| V7 | Switch to Design tab | Part list items use `#01`/`#02` two-digit prefixes |
| V8 | Switch to Construction tab | Active state-machine state highlighted in military green |
| V9 | Switch to Cabin tab | Card has L-shaped brackets; PocketMapId monospace-aligned |
| V10 | Switch to Launch tab | Selected radio button uses semantic color (warm copper / cold cyan) |
| V11 | Switch to Trajectory tab | Background shows 40px grid lines |
| V12 | Check buttons | Primary actions use semantic-color fills; debug buttons use amber border |

### 10.2 Performance Verification

| # | Test | Expected |
|---|------|----------|
| P1 | Rapidly open and close window 100 times | No significant frame-time increase (< 16ms) |
| P2 | Continuously switch tabs while window is open | Frame time remains stable |

### 10.3 Consistency Verification

| # | Test | Expected |
|---|------|----------|
| C1 | Open side-by-side with vanilla RimWorld windows | Visual style is harmonious (consistent dark baseline, font hierarchy, unobtrusive accents) |
| C2 | Over light/dark game backgrounds | Window remains legible (dark background adapted) |
| C3 | Across resolutions (1080p / 1440p / 4K) | Grid proportions hold with no misalignment |

---

## 11. Designs Not Adopted (Explicitly Rejected)

| Style | Rejection Reason |
|-------|------------------|
| 2000s Cyberpunk SaaS | Polished metal + blue-purple gradient + neon glow conflicts with "industrial trawler" positioning |
| Synthwave Outrun | Sunset + palm trees + purple-pink neon is overly decorative |
| Y2K Digital Optimism | Clean chrome gel + digital optimism is too sterile |
| Star Trek United Federation | Sterile cleanliness contradicts "industrial trawler aerospace engineering" |

---

## 12. Future Extensions (Out of Scope for This Phase)

- Custom fonts (replacing `GameFont.Small`/`Medium`/`Tiny`, introducing a monospace font like IBM Plex Mono for numeric readouts)
- Visual drag-and-drop design layout (upstream plan §12 P7)
- Colony-wide spacecraft master list (standalone `MainTabWindow_SpacecraftFleet`, without polluting this window)
- Re-launching a landed crew cabin (upstream plan §3 future work)
- PFL landing / return-to-ground system (upstream plan §3 future work)
- Orbital plane / inclination / apogee / transfer / rendezvous (upstream plan §8.2 future work)
