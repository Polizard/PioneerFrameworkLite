> [English Translation](#english-translation)

# 交接：电子战全链收官 → 交互装门（电子战 / 玩家交互）

> 日期：**2026-10-12**（活文档：文件名日期 = 最近一次编辑；**曾用名 = `交接-20261011-电子战全链收官与交互装门.md` ← `交接-20261002-电子战全链收官与下阶段.md`**）。
> 本文件**取代** `Handoff-20261001-Batch6-7-Done-Terminal-Rendezvous.md` 作为现场入口（那份留作历史，其 §0/§1 已过期，**别照它测 DLL**）。
> ⚠ 顶部四节（§0/§1/§4）是**唯一随状态更新**的地方：状态一变先改这几节。
> **分线说明**：本件 = **电子战 / 玩家交互线**的现场；渲染与 PFView 现场在 `Handoff-20261012-Rendering-BgCamera-Celestials-PFViewBake.md`；
> 大气线以它自己的 `Handoff-20261008-Atmosphere-L1-Done-Console-UI.md` 为准。

---

## 0. 现场一句话

**[V7] 能力面 + [V3] 认知层 + [E3]/[E5]/[E8] 电子战浅层全链收官，全部有游戏内判据**：
一条命令（`00 验收` → **「★ 电子战系统·一键全测」**）跑五段 —— ①[V7] 能力面（19 条）②[V3] 认知层（10 条）③视野对账（1 条）④[E3]/[N6] 干扰与揭示（6 条）⑤[E5] 假目标（6 条）
⇒ **合计判据 42 条｜未过 0 条｜UNCHECKED 4 条**（UNCHECKED = 手动登记项：三处存档往返 + 揭示窗口到期），**0 异常**。
**下一阶段（用户 2026-10-02 定）= debug 调整 + 视觉与玩家交互完善** ⇒ 入口清单见 §3（视觉那半已由渲染线接走）。

**⏭ 2026-10-11 12:51（B1 交互装门 · 已部署 `1B922428…`）**：按施工清单 §7 的建议顺序接着做 **B1** ——
把"玩家碰不着"的装上入口，**机制一行未动**：
① **雷达开机 / 干扰开机 Gizmo**（挂 `CompActiveRadar` / `CompJammer` 建筑上；[E2] 口径）；
② **波束三模式 UI**（扫掠 / 手选方位六向 / 跟踪目标——按钮带"（当前）"读数、desc 带波束几何）；
③ **目标列表 Live/Shadow**（新纯核心 `TargetListCore.PhaseSuffix` + `SensorManager.PlayerPhaseSuffix`；五处列表接上：
定位机×2 / 发射器×2 / 无人机窗；**其中三处顺带补上准入**——原来不筛、会列出玩家还没发现的敌舰 = 泄漏）；
④ **建造入口离线核查**：三 Def 均有 `costList` + `Power` 分类、**全库无研究前置** ⇒ 应直接出现在建筑师菜单（**实机可达性待验**）。
⚠ 玩家闸新口径（收进新件 `Base/Buildings/ShipBuildingUI.cs`）：**判"这东西属于谁"看船的派系（归属链），不是建筑自己的 `Thing.Faction`**
（调试直生的建筑没有派系——2026-10-07 操舵台 Gizmo 踩过）。**验收步骤 = 还原点 `_backups/20261011-1251-ew-interaction-gates-1B922428/说明.md` §二。**
✅ **已验（游戏内 13:2x）**：雷达开机 · **波束三模式**（扫掠 / 手选方位 / **跟踪目标**——日志 `G1 跟踪目标 → G2/G3`）· **波束锥可见**。
**仍待验**：建菜单可达性（三件建筑能见/能放）· 干扰开机（Gizmo + 效果）· 目标列表 Live/Shadow（定位机/发射器/无人机窗）· 搭车的 D-1 眼睛（PFView 船/浮雕照旧）。

**⏭ 2026-10-11 13:06（波束锥现场治本 · 已部署 `0508554C…`）**：用户实测报「**看不见波束锥**」。
排查（`Player.log` + 读码）：DLL 是新的 ✓、测试站三座建筑都生了 ✓、`[雷达] G1 波束模式 → 扫掠` = 按钮点到了 ✓，
但**没有任何"开机"痕迹**——而开机开关当时**没打日志** ⇒ 分不清"没开机"还是"画了看不见"（这就是仪器缺口）。修法三件：
① **波束锥不再被 dev 真值开关整体跳过**（它画的是"**我自己的**雷达指向哪"，是我方已知状态、不是对敌认知）；
② 新增 **`[波束锥]` 限频读数**（有开机编队 60 物理秒一行 / 常态 300 秒心跳）——
`开机编队 N（命中"选中或我方" M）⇒ 绘制 D｜锥点 P/视可见 V｜未画原因：…`（原因是"RadarCap 为空 / 全部被剔除"这类**具名**结论）；
③ 开机开关补日志（`[雷达] G… 开机 → True/False`、`[干扰] G… 开机 → …`）+ 群信息面板「认知:」行加 `· 波束 X°/Ykm（开机）`。
详见还原点 `_backups/20261011-1306-beam-cone-readout-0508554C/说明.md`（含读数分流表）。

**⏭ 2026-10-11 13:17（波束锥"看不见"治本 · 已部署 `472C2E92…` · ✅ 用户已确认「这次我看见了」）**：二轮实测 —— 日志写明
`[波束锥] 开机编队 1（命中 1）⇒ 绘制 1｜锥点 84/视可见 84`（**每帧都在画**）⇒ 排除"没开机/没画/被行星挡"，
**是画了看不见**。真根两条（都是量级问题）：① **锥点只有 1.1 视图单位**（= 编队图标 28–84 单位的 **~1/25**，屏上 3–5 px）且 α 0.45
⇒ 改 **3–9 单位**（照图标的"屏幕尺寸恒定"公式 `3×clamp(sqrt(h/850),1,3)`）+ α **0.8**；② 原读数 `视可见` 走
`IsViewPosVisible`——它**只判行星遮挡、不是视锥/屏幕判断**（点在屏外照样报 84，**读数自己给假安心**）⇒ 补 **锥顶视口坐标**读数
（`WorldToViewportPoint`，屏外时给具名未画原因）。**画法全链**（回答"你用什么画的"）= `MeshPool.plane10`（1×1 面片）
+ `MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.WorldOverlayCutout, Color.white)`（renderQueue 3575）
+ `MaterialPropertyBlock._Color` 着色 + `WorldCameraManager.WorldLayer`（**与图标同一层、同一套 billboard**）。
⚠ **同族风险（未报未动）**：影子点/假接触点仍是 1.2–1.7 单位，有同样的"太小看不见"风险。
详见还原点 `_backups/20261011-1317-beam-cone-visible-472C2E92/说明.md`。

**⏭ 2026-10-02 晚（视觉线第一刀 · 已部署）**：用户七条裁定见仓库根 `PFView-and-Visuals-Remediation-Plan-20261002.md` §6；
**V-0 地基 + V-1 PFView 重修 + V-2 世界层认知图层全部落地**——
PFView 拆 4 个 partial（灰度 `PFViewPalette` + 共享 `UiKit.SpacecraftUIDecor`）、左文字栏 + KSP 式姿态球 + 只显示雷达 + 中键平移；
世界层画**影子（最后已知位置 + σ 圈）/ 假接触（识破换标记）/ 波束锥**，`SensorManager` 加 **J_eff 只读快照**（面板读数：受扰 J + 灵敏度%）。
闸门 **11/11 全绿**（534 警告 = 删一个 CS0414 死字段后 −1）· 交付件 **`3889B81B…`（已部署，哈希逐位一致）** · **游戏内验收未跑**（清单 = 方案 §8）。
⚠ 拆文件连坐两处已修：`Tests.csproj` 的源码复制清单 + `check-frame-crossing.ps1` 的文件名白名单（**下次再拆文件要同步这两处**）。
**V-1.1（同日追加）**：编队读数面板并入左栏（去独立小框与旧标签「（射手）」）；姿态球放大到 **1.5×**（222 px），**左右各加文字区**（左=姿态/角速度/主推轴/夹角；右=速度 + 记号图例），姿态两行从读数面板迁出（同一数据只显示一处）。
**V-1.2（同日追加 · Toon 调色接线 → 已全链完成）**：查实"团队调好的三渲二 `PF_Toon.shader` 运行时不可达"（RimWorld 不加载散装 `Shaders/`；打包脚本从不打包它 ⇒ `Shader.Find` 恒失败、一直回退 Standard）。
**已备齐并执行**：新打包工具链 `tools/PFViewShaderBundle/Build-PFViewToonBundles.ps1`（`-PrepareOnly` 已验证）+ Unity 侧 `PFViewToonBundleBuilder`；运行时加载器 `PFView/PFViewToonShader.cs`（双通道：RimWorld 保留包 → DLL 相邻 `1.6/AssetBundles/`，取不到回退 Standard）。
**本机已装 Unity 2022.3.35f1 → `D:\U3D`**（+ 三平台构建支持 + Hub Personal 许可证）→ **打包成功并部署**：`1.6/AssetBundles/pfview_toon_{win,linux,mac}`（win `7425675C…` / linux `e87B1531…` / mac `100B5921…`，游戏目录哈希逐位一致；闸门 11/11 全绿、交付件 `3F9E10A4…` 未变——本轮只加资产不动代码）。
⚠ **用中国版编辑器 `2022.3.35f1c1_dcf06934cc2b` 打的**（国内 CDN 只发它；changeset ≠ 国际版 `011206c7a712`）——**若游戏内 Toon 加载失败，第一嫌疑就是它**（换国际版重打即可）。
**判定信号**：`Player.log` 里 `[PFView] Toon shader loaded: PioneerFramework/Toon`（失败会打 `not found ...（原因：…）`）；生效后**飞船/天体带逐物体描边**（shader 自带；与裁定②不接的屏幕空间描边模块无关）。

---

## 1. 身份证（下一会话先核对，别测错版本）

| 项 | 值 |
|---|---|
| 交付 DLL | **`0508554C…`**（`0508554c48dbfe2a…`，**1,322,496 B**，2026-10-11 13:06 · **已部署**，仓库↔游戏逐位一致）〔本线自 10-02 起经渲染线多版：`1B922428…`（B1）← `3A1E1847…`（D-1）← `2128B8EFAC4562F5…`（PFView 观感基线）← … ← `3F9E10A4…`（V-1.2 Toon 加载器）← `3889B81B…` ← `2B69A380…` ← `F668305E…`；SDK **8.0.100** = 仓库默认 `dotnet`〕 |
| Def（3 个，均同步到游戏目录） | `1.6/Defs/Things/Buildings_SensorArray.xml` · `Buildings_ActiveRadar.xml` · **`Buildings_Jammer.xml`（新）** |
| 闸门 | `tools/test-all.ps1` **11 步全绿**（2026-10-11 实测；带可选 `-WarningDiff` 时共 12 步）：0 错 · **唯一警告 531 = 基线** · 纯 **344** · 集成 **211** · 移植 **6248** · **Def 校验 ok**（含贴图白名单——新贴图要在 `tools/validate_config.py` 的 `KNOWN_BASE_TEX` 里）· 两次 Release 字节一致 · 交付 DLL 一致 |
| 工具链 | **SDK 已锁**（`global.json` = `rollForward: disable` + 8.0.100 装进标准根）⇒ 默认 `dotnet` 即可，**不必再钉 PATH** |
| 推送状态 | `origin/master` == `master` == **`0ad32d7`**；**渲染线 26 块 + D-1 + B1 全部未提交**（`git status` **122 条**，2026-10-11 实测）——提交/推送由用户挑时机 |
| 还原点（**当前态 = 回退到这**） | `_backups/20261011-1251-ew-interaction-gates-1B922428/`（本批 = **B1 交互装门**；含交付 DLL `1B922428…`）· 前序 `_backups/20261011-1231-ship-model-renderer-3A1E1847/`（D-1 船模型绘制抽段）· 渲染线那一串见渲染线交接件 §1 |
| 还原点（本会话其余，按时间倒序） | `20261002-1519-E3-jammer-building-F668305E98BA6415/` · `20261002-1450-C8-destroy-clears-contacts-3677FD8123B0C07F/`（[C8] 清接触 + 早退两修）· `20261002-1445-EW-suite-fixes-EBDDF9325BAC48C4/` · `20261002-1439-EW-oneclick-suite-4FE31936589B811B/`（一键全测总控）· `20261002-1434-E8-ruling-monotone-mark-E248C706580D6E8B/` · `20261002-1424-E5-decoys-0B10B02276CBD957/` · `20261002-1248-S4b-criteria-calibration-7A9E8FFF3BBF2C4A/` · `20261002-1228-S4-ew-shallow-51DDDF6568539F62/` · `20261002-1219-V3-S3c-guidance-eats-contacts-1A92071405B843D2/` · `20261002-1131-V3-S3b-no-auto-assign-B19D9C6856E0AC13/` · `20261002-1123-ambush-demo-A6C7992A4A9DD340/` · `20261002-1117-V3-S3a-view-filter-truth-switch-5098E26FD939EC66/` · `20261002-1101-V3-S2-SensorManager-F6836B2F0361D53F/` · `20261002-1053-V3-S1-pure-core-C059DA67E4C0924E/` · `20261002-1046-V3-rulings-rcs-memory-89DAC074A40D61F7/` |

---

## 2. 本会话做完的（逐块 · 判据/读数）

### 2.1 [V7] 能力面三片（收官，游戏内 PASS）
建筑级投影链（`CompSensorArray` → `SpaceMapComp` → 每物理步投影 → `Group.BuildingTechBonus`）· 主动雷达（`CompActiveRadar` + `ShipStats.activeGainBonus/activeRadiation` + W1 升幅 = 基准 10 + 设备）· **波束指向三模式**（`RadarAim` Scan/Track/Manual + `RadarBoresight(physicsTick)` + `RadarBeamContains`；扫掠相位 = 时间的纯函数、不落盘；跟踪失败退化扫掠）。

### 2.2 三条裁定落地（用户 2026-10-02）
① **RCS 姿态无关**（尺寸项改船体系 `AabbHalfSize`；判据 = `SignalAttitudeTests` + 游戏内"转 45° ⇒ S 逐位不变"）·
② **记忆时长 T = 观测者具名分量**（`ShipStats.memorySeconds` → `SensorTech.memorySeconds` → 建筑 Def → 群级；唯一兜底 `DetectionCore.DefaultMemorySeconds`）·
③ **[V3] 每物理步无条件刷新 + 状态门控**（不是读触发；写进计划稿"口径冻结"表）。

### 2.3 [V3] 认知层（S1→S3c）
- **S1 纯核心**：判据收成**唯一算式 `d² ≤ A_obs·B_tgt`**（`ObserverFactor` + `IsVisibleByProduct`；`EffectiveDetectRange` 降派生视图；**删 `DetectRangeWithoutJam`**）+ 记忆三态 `TrackPhase`/`ContactMemory`（σ 增长、默认兜底）+ 六条判据（含等价性网格 864 点）。
- **S2 本体**：`SensorManager`（GameComponent）——每阵营 `FactionPicture` + 配对扫描（外=观测者 / 内=敌方匿踪）+ **两个读入口**（`AppendVisible` 追加式 / `TryGetContact` 点查询**绝不刷新**）+ 落盘（只落匿踪接触）+ 波束窄相（开机有锥、平方口径）。物理步块顺序固定为 **物理 → 能力面 → 认知 → 决策**。
- **S3a** 绘制/点击改读认知层（`IsVisibleTo`/`PlayerCanSee` 统一准入）+ **dev 真值开关**（`DebugShowGroundTruth`：「80 调试日志」勾选框）+ 视野对账判据。
- **S3b** **[N] 落地**：`CompMissileLauncher`/`CompMapDesignator` **删自动分配**（`manualMode`/`MapDesignatorMode`/`AcquireAutoTarget` + 两个模式 gizmo）⇒ **出厂不自动交战**；**开火前过认知层**（`CanEngage` = `PlayerCanSee`，两个开火漏斗各一道）。⚠ 行为变化。
- **S3c** **弹末制导吃接触**（§9）：`ContactMemory.CoastedPosition`（影子外推）+ `SensorManager.TryGetKnownState` + `AVM.TickAttack` 改"可解析为已知状态" ⇒ **接触丢失即追丢**（K6 路）、**影子可打**。

### 2.4 电子战浅层
- **[E3] 压制式干扰**：`JammerComponentData` + **建筑级 `PF_Building_Jammer`**（投影链第三个住户，按 HP 折算）⇒ 群级 `JamStrength`；扫描把**敌方**干扰机按"干扰机→观测方"平方反比折算抬阈值 ⇒ **烧穿是免费推论**（判据两侧钉）。
- **[N6] 开火揭示**：`FireWeapon` 唯一漏斗（**导弹按 A4 不计**）；窗口**靠时间流逝**结束 ⇒ 读时检查。
- **[E5] 假目标**：注入/感知（**只对主动开机者有效** = DRFM）/识破 = **深层提示**（`isDecoy` 标）/标记**单调**（去伪存真）/生命期（只受自己的生命期管）/落盘。
- **[E8] 用户裁定**：**同阵营直接共享、不辐射、去伪存真**（设计稿 §11.7 原"最小版"取消）。

### 2.5 台架与总控
- **来袭演示**（可视化）：一键布置"看不见的敌人"（我方船/我方弹/敌船/敌弹×3 + 敌干扰机 + 诱饵），**开机/点火/干扰/投饵**四个开关肉眼对照；**dev 真值开关**看全 7 组。
- **一键全测总控** `EwSystemAcceptanceRunner`：五段依次跑 + 每段自动清场 + **合并结论**。
- **性能**：离线 MC 台架（2040 组 ⇒ 感知段 **372 µs/步** = 物理步的 ~5%）+ 游戏内三档场景（`SwarmAttackPerfRunner`）+ 块/消费者钟。

### 2.6 ⚠ 本会话的仪器教训（下会话最容易踩，逐条都真踩过）
1. **"我要看的读数"必须直打**，别只挂在判据 detail 上（`PflTestKit` 读数预算已 240→**1200**）。
2. **DevMode 逐组审计会刷爆物理步**（2040 组时 5,813 行 ⇒ "冲量"相位 54 ms 全是日志）：已加"只审与燃烧有关的冲量 + 每步 40 行上限"。
3. **时间函数读钟必须短路**：`TimeScaleManager.GetPhysicsTickSafe()` 会进 `Find.TickManager`，**无 Game 直接 NRE**（`?.` 救不了）⇒ 只在窗口激活过之后才读钟。
4. **纯测试工程必须关跨 collection 并行**（`ParallelOps.InParallelRegion`/`ForceSerial` 是进程级；批 7 并行化的纯核心内部就会调它）⇒ `DisableTestParallelization = true`。
5. **判据里的"场景系数"必须由判据自己算**（写死"远距 × 0.25"会被强干扰打败）；**一次性动作里时钟不前进**（"很小的正数"≠"立刻过期"，用 0）。
6. **快照位置 = 清场口径**：`SnapshotGroups()` 必须在**铺场之前**取，否则 `CleanupSince` 永远清不掉；空场景下"0 == 0"是**平凡成立**（禁止的假绿）⇒ 判据要自铺最小场景。

---

## 3. 下一阶段的入口清单（debug 调整 · 视觉 · 玩家交互）

> ▶ **施工清单/顺序（含还账项与门外大块汇总）= 仓库根 `视觉与玩家交互-现状与开工-20261002.md`**（计划稿，默认不入库；本节的表仍是缺口原始出处）。

### 3.1 玩家交互（今天**几乎全在调试页签里**）

> ⚠ **2026-10-11 更新**：下表**除"诱饵生产端"外全部已落地**（B1 交互装门，见 §0）——
> 雷达/干扰开机 Gizmo ✓ · 波束三模式 UI ✓ · 目标列表 Live/Shadow ✓ · 建造入口**离线核查通过**（实机可达性待验）。
> 本表保留作**缺口原始出处**。
| 缺口 | 现状 | 落点提示 |
|---|---|---|
| **雷达/干扰机开机** | `ActivePingEnabled` / `JammingEnabled` 是群级属性，**没有 Gizmo** | [E2]；照 `CompMapDesignator` 的 Gizmo 写法 |
| **波束三模式 + 手选方位/跟踪对象** | 组级状态齐（`RadarAim`/`RadarManualDir`/`RadarTrackGroupId`），**没有 UI** | [E2]；三模式正好对应三个按钮 + 一个方向/目标选择器 |
| **诱饵生产端** | 只有认知层 API（`InjectDecoy`）+ 演示按钮 | 决策/武器线：谁投、几发、成本；**命中消耗**（§6.3）与它同批（用户裁定暂不做） |
| **建筑能不能造** | 三个 Def 有 `costList` + `designationCategory Power`，**没有研究/配方** | 需确认建造入口可达（这是"玩家交互"的第一课） |
| 目标列表/索敌 UI | 已过滤到"看得见"（S3b），但**没有"影子/假设"的呈现** | 列表里区分 Live/Shadow（`SensorManager.ContactPhaseOf`） |

### 3.2 视觉（设计稿 §11.9 早就点名"表现力全压在 UI 上"）
今天世界视图只画"**看得见的棋子**"（S3a 的准入），而下面四样**都没有画**——玩家**感知不到**认知层的存在：
| 可画的东西 | 现成的料 |
|---|---|
| **影子接触**（记忆中的目标 + 不确定度） | `Contact.positionSigma`（读时值）+ `ContactMemory.PhaseOf` |
| **假接触与识破标记** | `Contact.decoyId` / `isDecoy`（深层提示） |
| **波束锥** | `RadarCap.beamHalfAngleDeg/beamRangeMeters` + `RadarBoresight(physicsTick)` |
| **干扰效果**（"我在被干扰"） | `SensorManager` 里的 J_eff（可加读数）+ 干扰机的 `JamStrength`/`JammingEnabled` |

### 3.3 debug 调整（低成本、先把"判据自动化"补齐）
- **4 条手动项可以自动化**：①②⑤的存档往返（做成脚本化 Scribe 往返断言）+ ④的"揭示窗口到期"（等 5 步后读同一群的 S）。
- **`[认知]` 读数**：`PerfProbe` 已有认知层分段槽（`ExtraClockSensor`，"认知层"已进 `[步耗时]` 的分段钟）⇒ 把"感知段墙钟"接到常规输出与停止判据。
- **收共用件**：三处 debug 各有一份"造匿踪来袭体"小助手（`SwarmAttackPerfRunner.SpawnMissile` / `SensorCognitionAcceptanceRunner.SpawnTarget` / `SensorAmbushDemo.SpawnMissile`）⇒ 可合成一个共用件（每个场景自足现状可用）。
- **dev 真值开关**（`DebugShowGroundTruth`）已就位，专用于"对比认知层挡掉了什么"。

---

## 4. 提交状态

- `origin/master` == `master` == **`fc3b70f`**；**本会话全部改动未提交**（`git status` 55 条：**31 个已跟踪文件改动 + 24 个未跟踪**）。
- 新增未跟踪里，本会话的新件（按用途）：
  - **认知层**：`Base/Game/SensorManager.cs` · `Components/JammerComponentData.cs` · `Base/Buildings/Comp{ActiveRadar,Jammer,SensorArray}.cs`
  - **Debug/台架**：`Base/Debug/{EwSystemAcceptanceRunner,SensorCognitionAcceptanceRunner,SensorProjectionAcceptanceRunner,SensorAmbushDemo,SwarmAttackPerfRunner}.cs` · `Tests/{MissileSwarmMonteCarloBench,SignalAttitudeTests}.cs` · `Pure.Tests/{AssemblyInfo,TrackMemoryTests}.cs`
  - **Def**：`1.6/Defs/Things/Buildings_{SensorArray,ActiveRadar,Jammer}.xml`
- 按用户纪律：**提交与推送都由用户自己挑时机**（本文件不催）。
- **2026-10-11 实测**：`git status` **122 条**（渲染线 26 块 + D-1 + B1 全未提交）；HEAD == `origin/master` == `0ad32d7`（0/0）。

---

## 5. 一句话给下一会话

> 别改判据去适应读数；**读数先怀疑仪器**（§2.6 六条都真踩过）。
> 新贴图要先过 `validate_config.py` 的白名单；新建筑照**传感器阵列那条投影链**（只登记 → `SpaceMapComp` 汇总 → 物理步投影）。
> 想快速看全局：`00 验收` → **★ 电子战系统·一键全测**（五段 / 42 条）+ **来袭演示**（肉眼对照）。

---

## English Translation

# Handoff: Electronic Warfare Full-Chain Complete → Interaction Gates (EW / Player Interaction)

> Date: **2026-10-12** (live doc: filename date = last edited; **formerly `交接-20261011-电子战全链收官与交互装门.md` ← `交接-20261002-电子战全链收官与下阶段.md`**).
> This file **supersedes** `Handoff-20261001-Batch6-7-Done-Terminal-Rendezvous.md` as the field entry point (kept for history; its §0/§1 are stale, **do not test DLLs against it**).
> ⚠ The top four sections (§0/§1/§4) are the **only places updated with status**: update them first whenever state changes.
> **Line split**: this file = **EW / player interaction line**; rendering & PFView status is in `Handoff-20261012-Rendering-BgCamera-Celestials-PFViewBake.md`;
> atmosphere line is tracked in `Handoff-20261008-Atmosphere-L1-Done-Console-UI.md`.

---

## 0. Live Status in One Paragraph

**[V7] capability surface + [V3] cognition layer + [E3]/[E5]/[E8] shallow EW full chain complete, all with in-game criteria**:
One command (`00 验收` → **"★ 电子战系统·一键全测"**) runs 5 stages — ①[V7] capability surface (19) ②[V3] cognition layer (10) ③vision reconciliation (1) ④[E3]/[N6] jamming & reveal (6) ⑤[E5] decoys (6)
⇒ **Total criteria 42 | Failed 0 | UNCHECKED 4** (UNCHECKED = manual items: 3 save/load roundtrips + reveal window expiry), **0 exceptions**.
**Next phase (user-set 2026-10-02) = debug polish + visuals & player interaction** ⇒ entry list in §3 (visuals half handed over to rendering line).

**⏭ 2026-10-11 12:51 (B1 interaction gates · deployed `1B922428…`)**: Continuing with **B1** per checklist §7 —
adding player-facing entry points to "unreachable" features, **zero mechanism lines touched**:
① **Radar Power / Jammer Power Gizmos** (on `CompActiveRadar` / `CompJammer` buildings; [E2] spec);
② **Beam 3-mode UI** (scan / manual 6-way heading / track target — buttons show "(current)" readout, desc shows beam geometry);
③ **Target list Live/Shadow** (new pure core `TargetListCore.PhaseSuffix` + `SensorManager.PlayerPhaseSuffix`; wired into 5 lists:
designator×2 / launcher×2 / drone window; **3 of them also gained admission filtering** — previously unfiltered, leaking undiscovered enemy ships);
④ **Build-menu offline audit**: all 3 Defs have `costList` + `Power` category, **no research prereqs anywhere in repo** ⇒ should appear directly in Architect menu (**in-game reachability pending**).
⚠ New player-gate convention (collected in new `Base/Buildings/ShipBuildingUI.cs`): **ownership checks ship's faction (ownership chain), not building's own `Thing.Faction`**
(debug-spawned buildings have no faction — learned on 2026-10-07 steering console Gizmo). **Acceptance steps = restore point `_backups/20261011-1251-ew-interaction-gates-1B922428/说明.md` §二.**
✅ **Verified (in-game 13:2x)**: radar power · **beam 3 modes** (scan / manual heading / **track target** — log `G1 跟踪目标 → G2/G3`) · **beam cone visible**.
**Still pending**: build-menu reachability (3 buildings visible/placeable) · jammer power (Gizmo + effect) · target list Live/Shadow (designator/launcher/drone window) · piggyback D-1 eye check (PFView ship/relief unchanged).

**⏭ 2026-10-11 13:06 (Beam cone live root-fix · deployed `0508554C…`)**: User reported "**cannot see beam cone**".
Diagnosis (`Player.log` + code read): DLL is new ✓, all 3 test-station buildings spawned ✓, `[雷达] G1 波束模式 → 扫掠` = button clicked ✓,
but **no "power on" trace** — power toggle didn't log yet ⇒ couldn't distinguish "not powered" from "drawn but invisible" (instrument gap). Three fixes:
① **Beam cone no longer skipped by dev ground-truth toggle** (it draws **my own** radar direction, friendly known state, not enemy cognition);
② Added **`[波束锥]` rate-limited readout** (1 line / 60 physics sec when powered / 300 sec heartbeat idle) —
`开机编队 N（命中"选中或我方" M）⇒ 绘制 D｜锥点 P/视可见 V｜未画原因：…` (reason gives **named** conclusions like "RadarCap null / all culled");
③ Added logs to power toggles (`[雷达] G… 开机 → True/False`, `[干扰] G… 开机 → …`) + group info panel "认知:" line shows `· 波束 X°/Ykm（开机）`.
Details in restore point `_backups/20261011-1306-beam-cone-readout-0508554C/说明.md` (with readout triage table).

**⏭ 2026-10-11 13:17 (Beam cone "invisible" root-fix · deployed `472C2E92…` · ✅ user confirmed "I can see it now")**: Second test — log read
`[波束锥] 开机编队 1（命中 1）⇒ 绘制 1｜锥点 84/视可见 84` (**drawn every frame**) ⇒ ruled out "not powered / not drawn / occluded by planet",
**it was drawn too small to see**. Two real root causes (both scale issues): ① **Cone dots were only 1.1 view units** (~**1/25** of group icon's 28–84 units, 3–5 px on screen) at α 0.45
⇒ bumped to **3–9 units** (matching icon's constant-screen-size formula `3×clamp(sqrt(h/850),1,3)`) + α **0.8**; ② Old readout `视可见` used
`IsViewPosVisible` — which **only checks planet occlusion, not frustum/screen** (offscreen points still reported 84, **false reassurance**) ⇒ added **cone-tip viewport coord** readout
(`WorldToViewportPoint`, named reason when offscreen). **Full draw chain** (answering "what draws it") = `MeshPool.plane10` (1×1 quad)
+ `MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.WorldOverlayCutout, Color.white)` (renderQueue 3575)
+ `MaterialPropertyBlock._Color` tint + `WorldCameraManager.WorldLayer` (**same layer and billboard setup as icons**).
⚠ **Same-class risk (unreported, untouched)**: shadow/decoy dots are still 1.2–1.7 units, same "too small to see" risk.
Details in restore point `_backups/20261011-1317-beam-cone-visible-472C2E92/说明.md`.

**⏭ 2026-10-02 evening (visuals line first cut · deployed)**: User's 7 rulings in repo root `PFView-and-Visuals-Remediation-Plan-20261002.md` §6;
**V-0 foundation + V-1 PFView rework + V-2 world-layer cognition overlay all landed** —
PFView split into 4 partials (grayscale `PFViewPalette` + shared `UiKit.SpacecraftUIDecor`), left text panel + KSP-style navball + radar-only display + middle-drag pan;
world layer draws **shadows (last known pos + σ ring) / false contacts (marker swap on unmask) / beam cone**, `SensorManager` adds **J_eff read-only snapshot** (panel readout: jammed J + sensitivity %).
Gate **11/11 all green** (534 warnings = −1 after removing one dead CS0414 field) · deliverable **`3889B81B…` (deployed, hash matches bit-for-bit)** · **in-game acceptance not run yet** (checklist = plan §8).
⚠ Split-file collateral fixed in 2 places: `Tests.csproj` source copy list + `check-frame-crossing.ps1` filename allowlist (**sync both next time files are split**).
**V-1.1 (same-day addendum)**: Group readout panel merged into left column (removed small box & old label "(Shooter)"); navball enlarged **1.5×** (222 px), **text columns on both sides** (left = attitude/ang-vel/main thrust axis/angle; right = velocity + legend), attitude rows moved out of readout panel (single source of display).
**V-1.2 (same-day addendum · Toon shader wiring → full chain complete)**: Confirmed "team's cel-shaded `PF_Toon.shader` unreachable at runtime" (RimWorld ignores loose `Shaders/`; build script never bundled it ⇒ `Shader.Find` always failed, fell back to Standard).
**Prepared & executed**: new bundle toolchain `tools/PFViewShaderBundle/Build-PFViewToonBundles.ps1` (`-PrepareOnly` verified) + Unity-side `PFViewToonBundleBuilder`; runtime loader `PFView/PFViewToonShader.cs` (dual-path: RimWorld reserved bundle → DLL-adjacent `1.6/AssetBundles/`, fallback Standard).
**Local Unity 2022.3.35f1 installed → `D:\U3D`** (+ 3-platform build support + Hub Personal license) → **bundled & deployed**: `1.6/AssetBundles/pfview_toon_{win,linux,mac}` (win `7425675C…` / linux `e87B1531…` / mac `100B5921…`, game dir hash matches; gate 11/11 all green, deliverable `3F9E10A4…` unchanged — assets only, no code change).
⚠ **Built with China-region editor `2022.3.35f1c1_dcf06934cc2b`** (domestic CDN only serves it; changeset ≠ international `011206c7a712`) — **if Toon fails to load in-game, suspect this first** (rebuild with international editor).
**Pass signal**: `Player.log` prints `[PFView] Toon shader loaded: PioneerFramework/Toon` (failure prints `not found ...（原因：…）`); when active, **ships/celestials show per-object outlines** (built into shader; unrelated to the screen-space outline module excluded by ruling ②).

---

## 1. Identity Card (Verify First Next Session — Don't Test the Wrong Build)

| Item | Value |
|---|---|
| Deliverable DLL | **`0508554C…`** (`0508554c48dbfe2a…`, **1,322,496 B**, 2026-10-11 13:06 · **deployed**, repo↔game matches bit-for-bit) [since 10-02, multiple rendering-line builds in between: `1B922428…` (B1) ← `3A1E1847…` (D-1) ← `2128B8EFAC4562F5…` (PFView look baseline) ← … ← `3F9E10A4…` (V-1.2 Toon loader) ← `3889B81B…` ← `2B69A380…` ← `F668305E…`; SDK **8.0.100** = repo default `dotnet`] |
| Defs (3, all synced to game dir) | `1.6/Defs/Things/Buildings_SensorArray.xml` · `Buildings_ActiveRadar.xml` · **`Buildings_Jammer.xml` (new)** |
| Gate | `tools/test-all.ps1` **11 steps all green** (tested 2026-10-11; 12 with optional `-WarningDiff`): 0 errors · **unique warnings 531 = baseline** · pure **344** · integration **211** · port **6248** · **Def check ok** (incl. texture whitelist — new textures go in `tools/validate_config.py`'s `KNOWN_BASE_TEX`) · 2× Release byte-identical · deliverable DLL matches |
| Toolchain | **SDK locked** (`global.json` = `rollForward: disable` + 8.0.100 installed in standard root) ⇒ default `dotnet` works, **no need to pin PATH** |
| Push Status | `origin/master` == `master` == **`0ad32d7`**; **26 rendering batches + D-1 + B1 all uncommitted** (`git status` **122 entries**, measured 2026-10-11) — commit/push timing is user's call |
| Restore Point (**current state = roll back here**) | `_backups/20261011-1251-ew-interaction-gates-1B922428/` (this batch = **B1 interaction gates**; incl. deliverable DLL `1B922428…`) · prior `_backups/20261011-1231-ship-model-renderer-3A1E1847/` (D-1 ship model renderer extraction) · rendering line series in rendering handoff §1 |
| Restore Points (rest of session, reverse chronological) | `20261002-1519-E3-jammer-building-F668305E98BA6415/` · `20261002-1450-C8-destroy-clears-contacts-3677FD8123B0C07F/` ([C8] clear contacts + 2 early-return fixes) · `20261002-1445-EW-suite-fixes-EBDDF9325BAC48C4/` · `20261002-1439-EW-oneclick-suite-4FE31936589B811B/` (one-click suite controller) · `20261002-1434-E8-ruling-monotone-mark-E248C706580D6E8B/` · `20261002-1424-E5-decoys-0B10B02276CBD957/` · `20261002-1248-S4b-criteria-calibration-7A9E8FFF3BBF2C4A/` · `20261002-1228-S4-ew-shallow-51DDDF6568539F62/` · `20261002-1219-V3-S3c-guidance-eats-contacts-1A92071405B843D2/` · `20261002-1131-V3-S3b-no-auto-assign-B19D9C6856E0AC13/` · `20261002-1123-ambush-demo-A6C7992A4A9DD340/` · `20261002-1117-V3-S3a-view-filter-truth-switch-5098E26FD939EC66/` · `20261002-1101-V3-S2-SensorManager-F6836B2F0361D53F/` · `20261002-1053-V3-S1-pure-core-C059DA67E4C0924E/` · `20261002-1046-V3-rulings-rcs-memory-89DAC074A40D61F7/` |

---

## 2. Completed Work This Session (Block by Block · Criteria/Readouts)

### 2.1 [V7] Capability Surface — 3 Slices (Complete, In-Game PASS)
Building-level projection chain (`CompSensorArray` → `SpaceMapComp` → per-physics-step projection → `Group.BuildingTechBonus`) · active radar (`CompActiveRadar` + `ShipStats.activeGainBonus/activeRadiation` + W1 gain = base 10 + hardware) · **beam pointing 3 modes** (`RadarAim` Scan/Track/Manual + `RadarBoresight(physicsTick)` + `RadarBeamContains`; sweep phase = pure function of time, not persisted; track failure degrades to scan).

### 2.2 Three Rulings Landed (User 2026-10-02)
① **Attitude-independent RCS** (size term switched to ship-frame `AabbHalfSize`; criteria = `SignalAttitudeTests` + in-game "rotate 45° ⇒ S bit-for-bit identical") ·
② **Memory duration T = named observer component** (`ShipStats.memorySeconds` → `SensorTech.memorySeconds` → building Def → group; sole fallback `DetectionCore.DefaultMemorySeconds`) ·
③ **[V3] Unconditional per-physics-step refresh + state gating** (not read-triggered; recorded in plan's "frozen specs" table).

### 2.3 [V3] Cognition Layer (S1→S3c)
- **S1 pure core**: Criterion collapsed to **sole formula `d² ≤ A_obs·B_tgt`** (`ObserverFactor` + `IsVisibleByProduct`; `EffectiveDetectRange` demoted to derived view; **`DetectRangeWithoutJam` deleted**) + 3-state memory `TrackPhase`/`ContactMemory` (σ growth, default fallback) + 6 criteria (incl. 864-point equivalence grid).
- **S2 core impl**: `SensorManager` (GameComponent) — per-faction `FactionPicture` + paired scan (outer = observer / inner = enemy stealth) + **two read entry points** (`AppendVisible` append-only / `TryGetContact` point query **never refreshes**) + persistence (stealth contacts only) + beam narrow phase (powered = has cone, squared formulation). Physics-step block order fixed as **Physics → Capability Surface → Cognition → Decision**.
- **S3a**: Drawing/clicking reads cognition layer (`IsVisibleTo`/`PlayerCanSee` unified admission) + **dev ground-truth toggle** (`DebugShowGroundTruth`: checkbox in "80 调试日志") + vision reconciliation criterion.
- **S3b**: **[N] landed**: `CompMissileLauncher`/`CompMapDesignator` **removed auto-assign** (`manualMode`/`MapDesignatorMode`/`AcquireAutoTarget` + 2 mode gizmos) ⇒ **no auto-engagement out of the box**; **pre-fire check through cognition layer** (`CanEngage` = `PlayerCanSee`, one gate per firing funnel). ⚠ Behavior change.
- **S3c**: **Missile terminal guidance consumes contacts** (§9): `ContactMemory.CoastedPosition` (shadow extrapolation) + `SensorManager.TryGetKnownState` + `AVM.TickAttack` switched to "resolvable to known state" ⇒ **lost contact = lost lock** (K6 path), **shadows are targetable**.

### 2.4 Shallow Electronic Warfare
- **[E3] Barrage/noise jamming**: `JammerComponentData` + **building-level `PF_Building_Jammer`** (3rd tenant on projection chain, scaled by HP) ⇒ group `JamStrength`; scan folds **enemy** jammers via inverse-square distance ("jammer → observer") to raise threshold ⇒ **burn-through falls out for free** (pinned on both sides).
- **[N6] Firing reveal**: `FireWeapon` single funnel (**missiles excluded per A4**); window expires **by elapsed time** ⇒ checked at read time.
- **[E5] Decoys**: inject/sense (**only effective against active emitters** = DRFM) / unmask = **deep hint** (`isDecoy` flag) / **monotone** marking (truth overwrites decoy) / lifetime (governed only by its own lifetime) / persisted.
- **[E8] User ruling**: **Same-faction direct sharing, zero radiation, truth-monotone** (original "minimal version" in design doc §11.7 cancelled).

### 2.5 Testbeds & Master Controller
- **Ambush demo** (visual): one-click setup of "invisible enemies" (our ship / our missile / enemy ship / 3 enemy missiles + enemy jammer + decoy), **power / ignite / jam / decoy** 4 toggles for side-by-side visual check; **dev ground-truth toggle** shows all 7 groups.
- **One-click suite controller** `EwSystemAcceptanceRunner`: runs all 5 stages sequentially + auto-cleanup between stages + **merged verdict**.
- **Perf**: offline MC bench (2040 groups ⇒ sensing phase **372 µs/step** = ~5% of physics step) + 3-tier in-game scenes (`SwarmAttackPerfRunner`) + block/consumer clocks.

### 2.6 ⚠ Instrument Lessons from This Session (Easiest Traps Next Session — Every One Hit in Practice)
1. **"Readouts I want to see" must print directly**, don't bury them only in criterion `detail` (`PflTestKit` readout budget bumped 240→**1200**).
2. **DevMode per-group audits flood the physics step** (at 2040 groups, 5,813 lines ⇒ "impulse" phase 54 ms of pure logging): restricted to burn-related impulses + 40 lines/step cap.
3. **Time helpers must short-circuit**: `TimeScaleManager.GetPhysicsTickSafe()` enters `Find.TickManager`, **throws NRE directly without a Game** (`?.` won't save it) ⇒ only read clock after window has been activated.
4. **Pure test project must disable cross-collection parallelism** (`ParallelOps.InParallelRegion`/`ForceSerial` are process-wide; batch-7 parallelized pure cores call them internally) ⇒ `DisableTestParallelization = true`.
5. **"Scene factors" inside criteria must be computed by the criterion itself** (hardcoded "far range × 0.25" gets defeated by strong jamming); **clocks don't advance inside one-shot actions** ("tiny positive" ≠ "immediately expired" — use 0).
6. **Snapshot location = cleanup scope**: `SnapshotGroups()` must be called **before spawning**, otherwise `CleanupSince` never cleans anything; "0 == 0" in an empty scene is **vacuously true** (forbidden false green) ⇒ criteria must spawn their own minimal scene.

---

## 3. Next-Phase Entry List (Debug Polish · Visuals · Player Interaction)

> ▶ **Active checklist/order (incl. debt & out-of-scope roll-up) = repo root `视觉与玩家交互-现状与开工-20261002.md`** (plan doc, untracked by default; table below remains the original gap source).

### 3.1 Player Interaction (Today **Almost Everything Lives in the Debug Tab**)

> ⚠ **2026-10-11 update**: everything below **except "decoy producer" has landed** (B1 interaction gates, see §0) —
> radar/jammer power Gizmo ✓ · beam 3-mode UI ✓ · target list Live/Shadow ✓ · build menu **verified offline** (in-game reachability pending).
> Table retained as original gap source.
| Gap | Current State | Landing Hint |
|---|---|---|
| **Radar/jammer power** | `ActivePingEnabled` / `JammingEnabled` are group properties, **no Gizmo** | [E2]; follow `CompMapDesignator` Gizmo pattern |
| **Beam 3 modes + manual heading / track target** | Group state ready (`RadarAim`/`RadarManualDir`/`RadarTrackGroupId`), **no UI** | [E2]; 3 modes map directly to 3 buttons + 1 direction/target picker |
| **Decoy producer** | Only cognition API (`InjectDecoy`) + demo button | Decision/weapons line: who fires, how many, cost; **hit consumption** (§6.3) pairs with it (deferred by user ruling) |
| **Can buildings be built** | All 3 Defs have `costList` + `designationCategory Power`, **no research/recipe** | Verify build-menu reachability (first lesson of player interaction) |
| Target list / acquisition UI | Already filtered to "visible" (S3b), **no "shadow/hypothesis" presentation** | Distinguish Live/Shadow in list (`SensorManager.ContactPhaseOf`) |

### 3.2 Visuals (Design Doc §11.9 Noted "Expressiveness Rests Entirely on UI")
Today the world view only draws **"visible pieces"** (S3a admission); the 4 items below **are not drawn at all** — the player **cannot perceive** the cognition layer:
| Drawable Element | Ready Data |
|---|---|
| **Shadow contact** (remembered target + uncertainty) | `Contact.positionSigma` (read-time value) + `ContactMemory.PhaseOf` |
| **Decoy contact & unmask marker** | `Contact.decoyId` / `isDecoy` (deep hint) |
| **Beam cone** | `RadarCap.beamHalfAngleDeg/beamRangeMeters` + `RadarBoresight(physicsTick)` |
| **Jamming effect** ("I am being jammed") | J_eff inside `SensorManager` (add readout) + jammer's `JamStrength`/`JammingEnabled` |

### 3.3 Debug Polish (Low Cost — Complete "Criteria Automation" First)
- **4 manual items can be automated**: save/load roundtrips for ①②⑤ (scripted Scribe roundtrip assertions) + ④'s "reveal window expiry" (wait 5 steps, read same group's S).
- **`[认知]` readout**: `PerfProbe` already has a cognition slot (`ExtraClockSensor`, "认知层" is already in `[步耗时]` breakdown) ⇒ wire sensing wall-clock into normal output and stop criteria.
- **Deduplicate helper**: 3 debug files each have a "spawn stealth incoming" helper (`SwarmAttackPerfRunner.SpawnMissile` / `SensorCognitionAcceptanceRunner.SpawnTarget` / `SensorAmbushDemo.SpawnMissile`) ⇒ can merge into one shared helper (works standalone as-is).
- **Dev ground-truth toggle** (`DebugShowGroundTruth`) is in place for "comparing what the cognition layer hid".

---

## 4. Commit Status

- `origin/master` == `master` == **`fc3b70f`**; **all session changes uncommitted** (`git status` 55 entries: **31 tracked modified + 24 untracked**).
- New untracked files from this session (by purpose):
  - **Cognition layer**: `Base/Game/SensorManager.cs` · `Components/JammerComponentData.cs` · `Base/Buildings/Comp{ActiveRadar,Jammer,SensorArray}.cs`
  - **Debug/testbeds**: `Base/Debug/{EwSystemAcceptanceRunner,SensorCognitionAcceptanceRunner,SensorProjectionAcceptanceRunner,SensorAmbushDemo,SwarmAttackPerfRunner}.cs` · `Tests/{MissileSwarmMonteCarloBench,SignalAttitudeTests}.cs` · `Pure.Tests/{AssemblyInfo,TrackMemoryTests}.cs`
  - **Defs**: `1.6/Defs/Things/Buildings_{SensorArray,ActiveRadar,Jammer}.xml`
- Per user discipline: **commit & push timing is always the user's call** (this doc does not nag).
- **2026-10-11 check**: `git status` **122 entries** (26 rendering batches + D-1 + B1 all uncommitted); HEAD == `origin/master` == `0ad32d7` (0/0).

---

## 5. One Sentence for the Next Session

> Never bend criteria to fit readouts; **suspect the instrument first** (all 6 traps in §2.6 hit for real).
> New textures must pass `validate_config.py`'s whitelist first; new buildings follow the **sensor-array projection chain** (register only → `SpaceMapComp` aggregates → physics-step projection).
> Quick global check: `00 验收` → **★ 电子战系统·一键全测** (5 stages / 42 criteria) + **来袭演示** (eyeball comparison).
