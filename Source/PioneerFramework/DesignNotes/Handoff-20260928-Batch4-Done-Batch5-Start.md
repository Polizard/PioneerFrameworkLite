> [English Translation](#english-translation)

# 交接 · 2026-09-28 深夜：批4（极轴统一）完成 + 批5（类型统一）开工在即

> 上一份交接是 `Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md`。本份接它。
> 施工入口仍是仓库根的 `Final-Plan-20260926.md`（八批工序 + 判据 + 红线），证据在 `MJ-Port-Integration-Optimization-Plan-20260926.md`。

---

## 0. 现场一句话

**批4「极轴统一 +Y」全部完成（P1–P5）并在游戏内验收通过；顺手把交会那摊的三个真缺陷修掉（含一条从未触发过的死代码，已在游戏内验证生效）。下一步 = 批5 U2。**
⚠ 但**工作区有 66 个改动未提交、23 个本地提交未推送** ⇒ 见 §2，这是本份交接里最急的一件。

---

## 1. 身份证（下一会话先核对这几行，别测错版本）

| 项 | 值 |
|---|---|
| 交付 DLL | `5DAB00E1F7F35E12…`（`1.6/Assemblies/PioneerFrameworkLite.dll`），**已部署**到游戏目录 |
| 日志自证行 | `[PFL] 构建自证：MVID=…｜DLL 构建时间=2026-09-28 19:32:38｜交会引导=阶梯(开)` |
| 闸门 | `tools/test-all.ps1` **9 步全绿**：0 错 · **538 唯一警告 = 基线** · 纯 **231** · 集成 **120** · 移植 **6207** · 配置 · 资源 7 · 两次字节一致 Release · 交付 DLL 哈希一致 |
| 还原点 | `_backups/20260928-1940-pre-batch5-type-merge-5dab00e1f7f35e12/`（**含 `Source/` 全树** + DLL + `DLL.sha256` + `说明.md` + 计划稿） |

**⚠ 部署不是自动的**：`test-all.ps1` 只写仓库 `1.6/Assemblies`，游戏目录要 `tools/Deploy-LiteToGame.ps1`。

---

## 2. ⚠ 最急的未了事：提交/推送（**要用户开口**）

- 最近提交 **`0f41681`**（09-24 那份交接）；此后 **23 个本地提交未推送**，工作区 **66 个改动**（52 M / 13 未跟踪 / 1 删除）。
⇒ 也就是说**这一整轮（批4 + 交会修复 + 新窗口）全悬在工作区里**，唯一的回退手段就是 §1 那个 `_backups` 快照。
- 规矩（别忘）：**设计思路稿不入库**（`最终计划-*.md` / `MJ移植融合优化计划-*.md` / `DesignNotes/` 里的设计稿）· **Todo/交接性质的可入库** · `_backups/` 不入库。
- **提交这个动作要等用户明确开口**（本库纪律）。

---

## 3. 本会话做完的事（每条带证据，不是"做过了"）

### 3.1 批4 极轴统一 +Y（P1–P5）
- **P1** 适配层族换 +Y（`V3.northpole` → (0,1,0)、`Astro` A 类 8 处、`RhatFromLatLng`/`LatitudeFromBCI`/`ECIToENU`/`ENUToECI`）。
- **P2** 要素提取（B1 春分点块；**B2 文档形态实测差一个符号 ⇒ 改由"按基矢构造"**：`ẑ→ĥ` 的 `FromToRotation` 再绕 `ĥ` 把 `x̂` 旋到 `ê`，`ŷ` 自动落 `q̂=ĥ×ê`）；**B3** `LongitudeFromBCI = Atan2(-r.z, r.x)`；**B4** 改判为登记（`cart2sph/sph2cart` 是唯二还带旧极轴语义的自洽孤岛）。
- **P3** 移植面字面量换元（→ 移植失败 1683 → **0**）。
- **P4** 换系恒等化：`GameWorldToAdapter`/`AdapterToGameWorld` 改恒等；生产侧 6 处（`NearCircularAngles` 的极轴与 **LAN 口径**、`EquatorialDirection`、`RendezvousLadder` 4 处写死极轴 → 改取 `self.equatorialAxis`）。
- **P5** 退役失去意义的判据：`OrbitViewTests.A3` 跨系半边（删并注明"判据已随被测量消失"）、`OrbitViewProbe` 的 F1 文字与**一处会假红的判据**（适配层纬度误取 `.z` → `.y`）。
- **游戏内验收**：`[适配层验收]` PASS 判据 **31/0**（含换系 F1、构造点 R5、端到端圆周化）· `[验收]` **8/8 阶段全覆盖 PASS**（硬指标全 0）· 四个数全 **0**（id 复用 0 / 实体注册表泄漏 0 / 影子不一致 0 / 物理步 scratch 校验 1245 次）· **月球域差分与精确闭式潮汐相对误差 0.0000%** · `[燃烧·对账]` 全部 `差=0.00%`。

### 3.2 交会那摊（顺手挖出并修掉的三个真缺陷）
1. ⭐ **`ECIToENU` / `ENUToECI` 两个函数体被写反了槽位**（P1 那次机械换元的编辑事故）。
   - 抓法：**7 条移植测试同时变红，且全是符号/方向错**（不是精度错）。
   - 定性（不靠实现反推）：`M3` 9 参构造是**行主序**、`operator*` 是**行·v**；数值实测 `ENUToECI(r=(10,0,0),(10,0,0))=(0,0,10)` = "投影到 ENU 基上" ⇒ 该函数实为 ECI→ENU。
   - **为什么游戏里没炸**：`M·Mᵀ = I` ⇒ 往返恒等，**只有中间的 ENU 读数（heading/pitch/水平分量）全错**。
2. ⭐ **「收尾捷径」（用户 2026-09-21："偷奸耍滑"那条）是结构性死代码**：条件①用 `goalMet`，而 `goalMet` 为真的分支已经**先 `return`**了 ⇒ 走到它时该变量**必为 false** ⇒ **从未触发过一次**（连它自己的两条诊断提示都打不出来）。
   - 修法：把关口提到完成分支**之前**（能一步抹平就严格共速，否则走普通完成），"引擎吃不掉残余"的提示折进完成分支。
   - **游戏内已验证**：`[Guidance·捷径] G2 **收尾捷径生效**：dist=656 m ≤ 容差、残余相对速度 0.713 m/s ≤ 一步可给 24.091 m/s（a_full=12.046×dt=2s）` ✓（历史上第一次出现）。
3. ⭐ **阶梯的价目改由它自己出**：原先借已作废律的 `RendezvousGuidanceCore.CostEstimate`（"形状+相位"两段账，与阶梯真正排的不是同一笔 ⇒ 实测估计 642 vs 实际 1207）。现在**先 `MakePlan`、用 `TotalDv(ladNodes)` 当量级**（同一份权威；分类结果只喂日志 ⇒ 零行为变化）。

### 3.3 其它（同批收尾）
- 撒谎标签清掉 5 处：`构建自证` 的"交会新律=" → **"交会引导=阶梯(开)"**；完成行 `(new law)` → `（阶梯引导）`；调试页签复选框；交会场景横幅；`45 放置` 里 **5 个场景按钮**（"新律 30°/腿 9e3s/走连续区"）→ 阶梯口径。**"新律"这个词现在只在 `已弃置/` 的历史文件里**。
- `Operation.MakeNodes` 兜底 catch 的消息改为可读（`改偏心率：ChangeOrbitalElement: 目标不可达（…）`，不再是"创建节点时发生错误"）。**刻意没动** `ChangeOrbitalElement` 自己的 `ArgumentException`（那是文件头写明的取舍），改在**正确的层次**收口 ⇒ 一次覆盖所有操作。
- **新窗口 `Window_Rendezvous`**（照 MJ `MechJebModuleRendezvousAutopilotWindow` 的控件面）：目标列表（只列同一中心天体）+ 接合/断开 + 状态；入口是编队面板**新起的一行**「交会（选目标）」（= 用户要的"从机动节点下面迁出来"）。⚠ **尚未游戏内验证**（UI 点击不打日志 ⇒ 日志里看不出来）⇒ 见 §5「待用户」。

---

## 4. 经验（本会话踩到的，按"下次会犯"排序）

1. **机械换元批量改公式时，变红的是下游 ⇒ 先怀疑"上游有哪一份被装错槽位"**，而不是去改测试期望。且 **`M·Mᵀ=I` 会把这类错藏起来**（往返还恒等）⇒ 只有"中间读数"是真判据。
2. **死代码的形态 = 同一变量 + 前置分支 `return`** ⇒ 后面的判据恒假；**连它的诊断提示也一起死** ⇒ 编译器与测试都不管，只能靠**读分支顺序**发现。（修完必须问一句：它在**什么**情况下为真？）
3. **读数定名错会给出完全不同的结论**：`[Burn] …（比值 X）` 是 **耗料反推 ÷ 执行器累加**（不是实交/指令）；实交/指令 = `appliedDv ÷ 命令 dv`。`**计划到达偏差 0 m**` 是恒等循环（要看旁边的"独立积分到达偏差"）。
4. **改标签要连坐**：作废/改名后，**日志字符串、调试页签文字、构建自证行、场景按钮**必须一起改 —— 漏一处，下一次判断就会朝错方向走（本会话正是靠"日志里的 `新律` 字样"发现按钮漏改的）。
5. **先有替代再撤旧的；不用的代码是搬到 `Source/Deprecated/` 归档，不是删**。撤之前先列**公有件清单**（§6）。
6. **红字先怀疑仪器**（本库 11 次仪器事故）；**0 样本不许报 PASS**（`UNCHECKED` 是合法结论）。
7. **别用 py 脚本改代码**（用户明确要求，Read/Edit 直改更快）——本会话已把残留的 `_p3_lit.py` 删掉。
8. **一次只让用户跑一轮，并说明"为什么这一轮能定案"**（本会话学到的：连续两轮未定案即转"登记 + 离线"）。

---

## 5. 下一步（按顺序，别跳）

### A. 批5「类型统一」—— **U2（含 U1 改名）是第一件事**
- **U1 的原定义已作废**（证据文档 §13.6）：极轴翻完后世界极轴就是 +Y，`DVector3.up=(0,1,0)` 本来就对 ⇒ 宿主 49 处**一个字不用动**。
  **真正要改的是撞名的另一边**：`V3.up/down/left/right/forward/back`（NED 船体约定）与 `DVector3.up/…`（世界系）**同名不同值** ⇒ 应改名 `bodyUp/…`。用量 **167 处 / 10 个文件**（9 个测试 + `ThirdParty/MechJebLib/Primitives/Q3.cs`）—— 这正是 U2/U3 要动的同一批 ⇒ **建议 U1 并进 U2/U3 一次做完**（否则同一批文件过两遍闸门）。
- **U2 规格（4 个分歧成员，全部让上游赢，这样上游断言仍全绿）**：

  | 成员 | `DVector3` 现在 | 采用 `V3` 的 |
  |---|---|---|
  | `Equals(T)` | NaN 判不等 | `x.Equals(other.x)` ⇒ **NaN 判相等** |
  | `ToString()` | `(1.500, 2.500, 3.500)` 当前文化 | **`[1.5, 2.5, 3.5]` + `IFormattable` + `G17` 不变文化** |
  | `normalized` | NaN→NaN · 次正规→zero | **NaN→zero** |
  | `Normalize()` | NaN 保持 | **NaN→zero · 赋值 `this`** |

  规模：`V3.cs` 89 个 `public` / `DVector3.cs` 69 个；`DQuaternion`/`Scribe` 留 `#if !PURE_MATH`。
- **U3**：删 `V3.cs` + `global using` 别名 + `MechJebLibTest` LangVersion 8→12。
- **U4**：清 `ToV3`/`ToD` —— 实测调用点 **118 处**（计划稿当时记 62）；**极轴翻完后这两个函数不再承载换系语义 ⇒ 纯机械**。
- **批5 判据**：上游 **6207 全绿** · `ToV3`/`ToD` **grep 归零** · **用例只增不减** · 新增警告 0 · 改完哈希后重跑闸门 + 部署。
- ⭐ 有个值得记的发现：**§11.7 当年量过并否决过这次合并**（理由：6 方向常量正交 + 名字删不掉 + 4 成员要重定义 ⇒ 零收益）；而用户 09-26 的裁定**恰好逐条化解**它（① 给 NED 改名 = U1 解掉"名字删不掉"；② 语义采用上游 = U2 解掉"4 成员重定义"）⇒ 现在做它**不是翻旧账，是前提变了**。

### B. 旧交会入口撤销 + 旧律文件归档（**等 §7 的新窗口游戏内确认**）
- 撤：`OpenRendezvousLegMenu`（`SpaceGroupVisualManager:1399-1430`）+ `RendezvousLawOption` / `BuildRendezvousLawOptions` / `AddOption` / `BeginRendezvousLaw`（`SpaceGameComp:4184-4345`）。
- 归档到 `Source/Deprecated/`（**不是删**）：`RendezvousGuidanceLaw.cs`、`CwRendezvousCore.cs`（`RendezvousPlanner` 已在里面）+ 只测它们的纯测试。判据 = **零生产调用者**。
- 作废族的**残余活调用**（还欠的）：`SpaceGameComp:4044` 一带、以及 `RendezvousLawOption` 菜单里的价目 —— 迁完即归零。

### C. 提交/推送（**等用户开口**）· D. 旁路可选 **`P36`**（诊断行 5 个占位符配 8 个实参 —— 计划稿自己标"缺陷，先修"；修好之后"主推轴 vs 指令"那个读数才第一次看得见）。

---

## 6. ⛔ 公有件清单（"删旧交会律"时**绝不能**一起端掉）

| 件 | 为什么公有 |
|---|---|
| `TrimBurn` | 被 `RendezvousLadder` / `PlanNode` / `SpaceGameComp` 用 ⇒ **新路在用** |
| `ApplyGuidanceCorrection`（落地段） | 与旧路径共用的执行器口径（死区→可行性→撞行星保护→点火）；台架也有对应模型 |
| `RendezvousGuidanceCore` | **混装**：`ApproachTimeSeconds` 喂**接近**路径、`SelectActuator` 转发到 `BurnExecutorPolicy` 的权威判决 ⇒ **必须成员级拆，绝不整文件搬** |
| `SpaceEntityGroup` 的 `rendezvousLaw*` 状态 + UI 读数 | 新路在用（只有名字带 law = 命名债） |
| **接近**路径整支（`HasApproachGuidance`） | 独立机制，还是交会的降级出口 |
| `RendezvousGoal` / `ManeuverRegime` / `RendezvousLadder` | 新路 |

---

## 7. 待用户做的两件（卡在用户侧）

1. **点一次新窗口**：编队面板 →「交会（选目标）」→ 选目标 → 接合 → 断开。期望：接合后**立刻**出现 `[阶梯] G{n} 区制=准脉冲 ⇒ … 排入 N 发（Δv 合计 …）`；断开后状态回"待命"。**UI 点击不打日志，所以我没法从日志判断你是否点过** ⇒ 这是撤旧入口的前置。
2. **（可选）提交/推送** —— 见 §2。

---

## 8. 当前**已知且用户已接受**的现象（别当缺陷追）

- **交会末端极限环**：硬例一轮实测 `⇒ Intercept` **80 次** + `MatchAtClosestApproach` 8 次、共 **101 次燃烧 / appliedDv 合计 9144.3 m/s**（预算 9986 ⇒ 几乎烧光），距离在 **2 km ⇄ 7.5 km** 震荡、反复买 ~75 m/s 冲量。**用户 2026-09-28 裁定"末端姑且就先这样"** ⇒ 要动必须另开一轮且带实验。
- **小 Δv 失配**：`命令 6.1 → 实跑 14 s → appliedDv=14.6`（**2.39×**，两次独立复现、逐位相同 ⇒ 确定性的政策域问题），登记区间 (0.87–6.52) m/s；另有一发较轻的 RCS 情形（`33.1` 诊断比值 1.0514）。**同族，按"末端先这样"一并不动。**
- **远距拦截的"独立积分到达偏差" 2.8–9.2 km**（近距离为 0）：计划本身到不了，但每轮重规划**闭环收敛**（最终 656 m 收口）⇒ 计划精度问题，不是"交会上不了"。
- `[预对准·诊断]` / `[燃烧·对账]` / `[燃烧·头步]` 在详细开关打开时会刷几百~几千行 ⇒ **测交会时把它们关掉**，留 `[阶梯]` / `[交会·收尾]` / `[Guidance]` 三族就够。

---

## 9. 回退（若批5 改坏了）

1. `cp -r _backups/20260928-1940-pre-batch5-type-merge-5dab00e1f7f35e12/Source/. Source/`
2. 把该目录的 `PioneerFrameworkLite.dll` 放回 `1.6/Assemblies/`，用 `DLL.sha256` 核对；
3. 跑 `tools/test-all.ps1`（应回到 §1 那组读数）→ 需要则 `tools/Deploy-LiteToGame.ps1`。

## 10. 建议的读取顺序（下一会话）

1. 本文件 → 2. 仓库根 `Final-Plan-20260926.md`（八批 + 判据 + 红线，**唯一可执行面**）→ 3. `Source/PioneerFramework/DesignNotes/Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md`（上一份现场）→ 4. 需要证据时才翻 `MJ-Port-Integration-Optimization-Plan-20260926.md` 的对应 §（§13 极轴、§12 类型、§14 统一判据）。

---

## English Translation

# Handoff · Late Night 2026-09-28: Batch 4 (Polar Axis Unification) Complete + Batch 5 (Type Unification) About to Start

> Previous handoff was `Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md`. This one picks up from it.
> Construction entry point is still `Final-Plan-20260926.md` at repo root (eight batches + criteria + red lines); evidence is in `MJ-Port-Integration-Optimization-Plan-20260926.md`.

---

## 0. Current Status in One Sentence

**Batch 4 "Polar Axis Unification +Y" is completely finished (P1–P5) and passed in-game acceptance; along the way, three real defects in the rendezvous stack were fixed (including dead code that had never fired, now verified live in-game). Next step = Batch 5 U2.**
⚠ However, **the working tree has 66 uncommitted changes and 23 unpushed local commits** ⇒ see §2; that is the most urgent item in this handoff.

---

## 1. Identity Card (verify these lines first next session; don't test the wrong build)

| Item | Value |
|---|---|
| Delivered DLL | `5DAB00E1F7F35E12…` (`1.6/Assemblies/PioneerFrameworkLite.dll`), **deployed** to game directory |
| Log self-proof line | `[PFL] 构建自证：MVID=…｜DLL 构建时间=2026-09-28 19:32:38｜交会引导=阶梯(开)` |
| Gate | `tools/test-all.ps1` **all 9 steps green**: 0 errors · **538 unique warnings = baseline** · pure **231** · integration **120** · port **6207** · config · assets 7 · two byte-identical Release builds · delivered DLL hash match |
| Restore point | `_backups/20260928-1940-pre-batch5-type-merge-5dab00e1f7f35e12/` (**includes full `Source/` tree** + DLL + `DLL.sha256` + `说明.md` + plan draft) |

**⚠ Deployment is not automatic**: `test-all.ps1` only writes repo `1.6/Assemblies`; the game directory requires `tools/Deploy-LiteToGame.ps1`.

---

## 2. ⚠ Most Urgent Unfinished Item: Commit/Push (**needs user go-ahead**)

- Latest commit **`0f41681`** (the 09-24 handoff); since then **23 unpushed local commits**, working tree has **66 changes** (52 M / 13 untracked / 1 deleted).
⇒ Meaning **this entire round (Batch 4 + rendezvous fixes + new window) is hanging uncommitted in the working tree**; the only rollback is the `_backups` snapshot in §1.
- Convention (don't forget): **design thinking drafts are not committed** (`最终计划-*.md` / `MJ移植融合优化计划-*.md` / design drafts in `DesignNotes/`) · **Todo/handoff docs may be committed** · `_backups/` is not committed.
- **Committing waits for explicit user instruction** (repo discipline).

---

## 3. What Was Finished This Session (each item with evidence, not just "done")

### 3.1 Batch 4 Polar Axis Unification +Y (P1–P5)
- **P1** Adapter family switched to +Y (`V3.northpole` → (0,1,0), 8 `Astro` class-A sites, `RhatFromLatLng`/`LatitudeFromBCI`/`ECIToENU`/`ENUToECI`).
- **P2** Element extraction (B1 vernal equinox block; **B2 doc form measured off by one sign ⇒ switched to "construct from basis vectors"**: `FromToRotation` from `ẑ→ĥ`, then rotate `x̂` to `ê` around `ĥ`, `ŷ` lands automatically on `q̂=ĥ×ê`); **B3** `LongitudeFromBCI = Atan2(-r.z, r.x)`; **B4** reclassified as registered (`cart2sph/sph2cart` are the only two self-consistent islands still carrying old polar-axis semantics).
- **P3** Ported-surface literal substitution (→ port failures 1683 → **0**).
- **P4** Frame-conversion made identity: `GameWorldToAdapter`/`AdapterToGameWorld` switched to identity; 6 production sites (`NearCircularAngles` polar axis and **LAN convention**, `EquatorialDirection`, 4 hardcoded polar axes in `RendezvousLadder` → now read `self.equatorialAxis`).
- **P5** Retired meaningless criteria: cross-frame half of `OrbitViewTests.A3` (deleted with note "criterion vanished with its measurand"), `OrbitViewProbe` F1 text and **one false-red criterion** (adapter latitude mistakenly read `.z` → `.y`).
- **In-game acceptance**: `[适配层验收]` PASS criteria **31/0** (including frame-conversion F1, constructor point R5, end-to-end circularization) · `[验收]` **8/8 stages full coverage PASS** (all hard metrics 0) · four counters all **0** (id reuse 0 / entity registry leak 0 / shadow mismatch 0 / physics-step scratch checks 1245) · **lunar-domain diff vs exact closed-form tide relative error 0.0000%** · `[燃烧·对账]` all `差=0.00%`.

### 3.2 Rendezvous Stack (three real bugs dug up and fixed along the way)
1. ⭐ **`ECIToENU` / `ENUToECI` bodies were swapped in their slots** (editing accident during P1 mechanical substitution).
   - How caught: **7 port tests turned red at once, all sign/direction errors** (not precision errors).
   - Characterization (not reverse-engineered from implementation): `M3`'s 9-arg constructor is **row-major**, `operator*` is **row·v**; numeric test `ENUToECI(r=(10,0,0),(10,0,0))=(0,0,10)` = "project onto ENU basis" ⇒ that function is actually ECI→ENU.
   - **Why the game didn't blow up**: `M·Mᵀ = I` ⇒ round-trip is identity; **only intermediate ENU readings (heading/pitch/horizontal component) were all wrong**.
2. ⭐ **"Terminal shortcut" (user 2026-09-21: the "cut corners" one) was structurally dead code**: condition ① checked `goalMet`, but the branch where `goalMet` is true **already returned earlier** ⇒ reaching it meant that variable **was always false** ⇒ **it never fired even once** (even its two diagnostic messages never printed).
   - Fix: hoist the check **before** the completion branch (if one step can zero it out, strictly match velocity; otherwise normal completion), fold the "engine can't eat the residual" note into the completion branch.
   - **Verified in-game**: `[Guidance·捷径] G2 **收尾捷径生效**：dist=656 m ≤ 容差、残余相对速度 0.713 m/s ≤ 一步可给 24.091 m/s（a_full=12.046×dt=2s）` ✓ (first time in history).
3. ⭐ **Ladder's cost estimate now comes from the ladder itself**: previously borrowed the retired law's `RendezvousGuidanceCore.CostEstimate` ("shape + phase" two-part bill, not the same bill the ladder actually queues ⇒ measured estimate 642 vs actual 1207). Now **calls `MakePlan` first and uses `TotalDv(ladNodes)` as magnitude** (single authority; classification feeds logs only ⇒ zero behavior change).

### 3.3 Other (same batch wrap-up)
- Cleaned 5 lying labels: `构建自证`'s "交会新律=" → **"交会引导=阶梯(开)"**; completion line `(new law)` → `（阶梯引导）`; debug-tab checkbox; rendezvous scenario banner; **5 scenario buttons** in `45 放置` ("新律 30°/腿 9e3s/走连续区") → ladder wording. **The term "新律" now only appears in historical files under `已弃置/`.**
- `Operation.MakeNodes` fallback catch message made readable (`改偏心率：ChangeOrbitalElement: 目标不可达（…）`, no longer "error while creating node"). **Deliberately did not touch** `ChangeOrbitalElement`'s own `ArgumentException` (tradeoff documented in its file header); caught at the **right layer** instead ⇒ covers all operations at once.
- **New window `Window_Rendezvous`** (modeled on MJ's `MechJebModuleRendezvousAutopilotWindow` controls): target list (same central body only) + engage/disengage + status; entry is a **new row** in the group panel「交会（选目标）」(= what user wanted moved out from under maneuver nodes). ⚠ **Not yet verified in-game** (UI clicks log nothing ⇒ invisible in logs) ⇒ see §5 "pending user."

---

## 4. Lessons Learned (hit this session, ordered by "most likely to repeat")

1. **During mechanical batch formula changes, when downstream turns red ⇒ first suspect "an upstream piece was placed in the wrong slot,"** not the test expectations. Also **`M·Mᵀ=I` hides this class of bug** (round-trip stays identity) ⇒ only "intermediate readings" are real criteria.
2. **Dead-code signature = same variable + earlier `return` branch** ⇒ later condition is always false; **its diagnostic prints die with it** ⇒ neither compiler nor tests catch it, only **reading branch order** does. (After fixing, always ask: under **what** condition is this true?)
3. **Misnamed readings yield completely different conclusions**: `[Burn] …（比值 X）` is **propellant-back-solved ÷ actuator-accumulated** (not actual/commanded); actual/commanded = `appliedDv ÷ command dv`. `**计划到达偏差 0 m**` is an identity loop (look at the adjacent "independent-integration arrival error").
4. **Label updates must propagate**: after deprecating/renaming, **log strings, debug-tab text, build self-proof line, scenario buttons** must all update together — miss one, and the next diagnosis heads the wrong way (this session literally caught missed buttons via "`新律` in the log").
5. **Replace before retiring; unused code is archived to `Source/Deprecated/`, not deleted**. Before retiring, list the **shared items** (§6).
6. **Suspect the instrument first on red text** (11 instrument incidents in this repo); **0 samples may never report PASS** (`UNCHECKED` is a legal verdict).
7. **Do not use py scripts to edit code** (explicit user rule; Read/Edit directly is faster) — deleted the leftover `_p3_lit.py` this session.
8. **Ask the user to run only one round at a time, and state "why this round will decide it"** (learned this session: two consecutive inconclusive rounds ⇒ switch to "register + offline").

---

## 5. Next Steps (in order, do not skip)

### A. Batch 5 "Type Unification" — **U2 (with U1 rename) is first**
- **U1's original definition is void** (evidence doc §13.6): after flipping the polar axis, world polar axis is +Y, so `DVector3.up=(0,1,0)` was right all along ⇒ **zero lines** need touching in the 49 host sites.
  **What actually needs changing is the other side of the name collision**: `V3.up/down/left/right/forward/back` (NED ship-body convention) and `DVector3.up/…` (world frame) have **same name, different values** ⇒ should be renamed `bodyUp/…`. Usage **167 sites / 10 files** (9 tests + `ThirdParty/MechJebLib/Primitives/Q3.cs`) — the exact same batch U2/U3 touch ⇒ **recommend folding U1 into U2/U3 in one pass** (otherwise the same files go through the gate twice).
- **U2 spec (4 diverging members; upstream wins all four so upstream assertions stay green)**:

  | Member | `DVector3` now | Adopted from `V3` |
  |---|---|---|
  | `Equals(T)` | NaN != NaN | `x.Equals(other.x)` ⇒ **NaN == NaN** |
  | `ToString()` | `(1.500, 2.500, 3.500)` current culture | **`[1.5, 2.5, 3.5]` + `IFormattable` + `G17` invariant culture** |
  | `normalized` | NaN→NaN · subnormal→zero | **NaN→zero** |
  | `Normalize()` | preserves NaN | **NaN→zero · assigns `this`** |

  Scale: `V3.cs` 89 `public` / `DVector3.cs` 69; `DQuaternion`/`Scribe` stay inside `#if !PURE_MATH`.
- **U3**: delete `V3.cs` + `global using` alias + `MechJebLibTest` LangVersion 8→12.
- **U4**: clear `ToV3`/`ToD` — measured **118 call sites** (plan draft noted 62); **after the polar-axis flip these no longer carry frame-conversion semantics ⇒ purely mechanical**.
- **Batch 5 criteria**: upstream **6207 all green** · `ToV3`/`ToD` **grep zero** · **test count non-decreasing** · 0 new warnings · re-run gate + deploy after hash changes.
- ⭐ Notable finding: **§11.7 once measured and rejected this merge** (reason: 6 orthogonal direction constants + un-deletable names + 4 members needing redefinition ⇒ zero gain); the user's 09-26 ruling **resolved each objection in turn** (① rename NED = U1 solves "un-deletable names"; ② adopt upstream semantics = U2 solves "4 member redefinitions") ⇒ doing it now is **not re-litigating the past; the premises changed**.

### B. Remove Old Rendezvous Entry + Archive Old Law Files (**pending in-game check of §7's new window**)
- Remove: `OpenRendezvousLegMenu` (`SpaceGroupVisualManager:1399-1430`) + `RendezvousLawOption` / `BuildRendezvousLawOptions` / `AddOption` / `BeginRendezvousLaw` (`SpaceGameComp:4184-4345`).
- Archive to `Source/Deprecated/` (**not delete**): `RendezvousGuidanceLaw.cs`, `CwRendezvousCore.cs` (`RendezvousPlanner` is already there) + pure tests that only test them. Criterion = **zero production callers**.
- **Remaining live calls** of the retired family (still owed): around `SpaceGameComp:4044`, and the price quote in the `RendezvousLawOption` menu — hits zero once migrated.

### C. Commit/Push (**awaiting user**) · D. Optional side task **`P36`** (diagnostic line has 5 placeholders for 8 args — plan draft flags "bug, fix first"; once fixed, the "main thrust axis vs command" reading becomes visible for the first time).

---

## 6. ⛔ Shared-Items Checklist (must **never** be torn out with "delete old rendezvous law")

| Item | Why shared |
|---|---|
| `TrimBurn` | Used by `RendezvousLadder` / `PlanNode` / `SpaceGameComp` ⇒ **new path uses it** |
| `ApplyGuidanceCorrection` (landing segment) | Actuator convention shared with old path (deadband → feasibility → planet-collision guard → ignition); bench models it too |
| `RendezvousGuidanceCore` | **Mixed**: `ApproachTimeSeconds` feeds **approach** path, `SelectActuator` forwards to `BurnExecutorPolicy`'s authoritative verdict ⇒ **must split at member level, never move whole file** |
| `SpaceEntityGroup` `rendezvousLaw*` state + UI readouts | Used by new path (only name has `law` = naming debt) |
| Whole **approach** branch (`HasApproachGuidance`) | Standalone mechanism, also rendezvous's fallback exit |
| `RendezvousGoal` / `ManeuverRegime` / `RendezvousLadder` | New path |

---

## 7. Two Items Pending User (blocked on user side)

1. **Click the new window once**: group panel →「交会（选目标）」→ pick target → engage → disengage. Expected: after engaging, **immediately** see `[阶梯] G{n} 区制=准脉冲 ⇒ … 排入 N 发（Δv 合计 …）`; after disengaging, status returns to standby. **UI clicks don't log, so I can't tell from logs whether you clicked it** ⇒ prerequisite for removing the old entry.
2. **(Optional) Commit/push** — see §2.

---

## 8. Currently **Known and User-Accepted** Phenomena (do not chase as bugs)

- **Rendezvous terminal limit cycle**: one hard-case run measured `⇒ Intercept` **80 times** + `MatchAtClosestApproach` 8 times, **101 burns total / appliedDv sum 9144.3 m/s** (budget 9986 ⇒ nearly empty), distance oscillating **2 km ⇄ 7.5 km**, repeatedly buying ~75 m/s impulses. **User ruled 2026-09-28 "leave the terminal as-is for now"** ⇒ changing it requires a separate round with experiments.
- **Small Δv mismatch**: `command 6.1 → ran 14 s → appliedDv=14.6` (**2.39×**, reproduced twice independently, bit-identical ⇒ deterministic policy-domain issue), registered band (0.87–6.52) m/s; plus a milder RCS case (`33.1` diagnostic ratio 1.0514). **Same family; left untouched per "leave terminal as-is."**
- **Far-range intercept "independent-integration arrival error" 2.8–9.2 km** (0 at close range): plan itself can't quite hit it, but per-round replanning **converges in closed loop** (closed at 656 m) ⇒ planning precision issue, not "can't rendezvous."
- `[预对准·诊断]` / `[燃烧·对账]` / `[燃烧·头步]` spam hundreds–thousands of lines when verbose switches are on ⇒ **turn them off when testing rendezvous**, keeping only `[阶梯]` / `[交会·收尾]` / `[Guidance]`.

---

## 9. Rollback (if Batch 5 breaks)

1. `cp -r _backups/20260928-1940-pre-batch5-type-merge-5dab00e1f7f35e12/Source/. Source/`
2. Copy that directory's `PioneerFrameworkLite.dll` back to `1.6/Assemblies/`, verify against `DLL.sha256`;
3. Run `tools/test-all.ps1` (should return to §1's numbers) → if needed, `tools/Deploy-LiteToGame.ps1`.

## 10. Recommended Reading Order (next session)

1. This file → 2. Repo root `Final-Plan-20260926.md` (eight batches + criteria + red lines, **only executable surface**) → 3. `Source/PioneerFramework/DesignNotes/Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md` (previous state) → 4. Only consult `MJ-Port-Integration-Optimization-Plan-20260926.md` sections when evidence is needed (§13 polar axis, §12 types, §14 unified criteria).
