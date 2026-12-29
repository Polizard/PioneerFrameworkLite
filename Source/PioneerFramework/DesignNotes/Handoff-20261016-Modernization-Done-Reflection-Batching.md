> [English Translation](#english-translation)

# 交接-20261016 —— 现代化收官 · 反射清理（46→20）· 渲染合批

> **原名 = `交接-20261015-语句现代化三批与可空族手清与推送通道.md`**（2026-10-16 按活文档命名规矩改名：文件名日期 = 最近一次编辑）。

**状态一行**：`test-all` 11/11 全绿 · 交付件 `1.7/Assemblies/PioneerFrameworkLite.dll` = `6875730EFD0A7842…`（反射清理第十批 + 渲染合批第十一批含两修）· **游戏目录已部署**（2026-10-16，= 同一哈希）· **★ 现代化总纲 N0–N5 主线收官（2026-10-16，尾巴 6 条入账：总纲「现代化收官」节）** · **已推送 `3448549`**（本批 23 文件：反射清理第十批 + 渲染合批 + 一键验收自检 + 现代化收官入账；上一推送 `1c6618a`）。

---

## §0 现场速览

| 项 | 值 |
|---|---|
| 构建警告（Debug 唯一数） | **136**（N1 基线 2006 起 **−93.2%**；残量全是可空族 CS86xx） |
| 交付件哈希 | `6875730EFD0A7842…`（第十一批：渲染合批 + 图标 UV/启动 NRE 两修）· `6ED8D38E95F3D991…`（合批首版）· `9FC5265DD145C962…`（第十批：反射清理收尾）· `8A7169AB9225B87B…`（A-14 换层改 XML patch 后）· `558DCE72DA69DE69…`（机制在册自检 + 文案同步后）· `84192A76346B99D2…`（机制在册自检首版）· `BB703E22A6A320DF…`（行为迁移第七批后；再往前 `D86249AE10CE3407…`（第六批）· `A7C116DE194ADCF1…`（第五批）· `DCA8F628F86F3E7D…`（第四批）· `402B0C4957A1FECE…`（第三批）· `ADBD0673052BF633…`（第二+A-16）· `5B2833F498CD5CF6…`（A-12②）· `D0DD3CFD2ECB114A…`（第一批）· `A9FB1CA65C0C18B7…`（补丁专项）· `B1CCF40D9F1702BA…`（调试窗淘汰）· `D86553A0319E7221…`（手清第八站）· `295CFBD52BB0A2EE…` · `216407FC…`（RK4-50）——口径见 §5-1） |
| 远端 | `origin` = `git@github.com:Polizard/PioneerFrameworkLite.git`（**SSH，无需 VPN**） |
| 最近推送 | `3448549`（23 文件：+1005/−200；含改名 R068）· 上上次 `1c6618a`（68 文件） |
| 未提交 | **无**（本批已入库 `3448549`；库外仅剩根策划稿/时代MD/根 DesignNotes/`_tmp_*` 等既定不入库项） |
| 待进游戏 | **渲染合批已验（用户 2026-10-16 确认「正常了」= 图标恢复 + 启动无 NRE）**；余项可选：分类列读数对照（§5-12）· **机制在册自检 31 项待重跑**（多"执行序 −50 自证"一条）；**A-13b 背景相机（含图编队地图：背景跟甲板转、天空盒不发飘）是本批头号人眼项** + 世界视图右下角按钮位置 · 「查看天体」Gizmo · 切天体视图后地形立即刷新；还欠：三~七批人工项（浮雕/特效/切线/天空开关/跟随/叠加/建造链）+ 烘焙线自检读数 |

---

## §1 本轮（2026-10-15）做了什么

### 1.1 语句/算法现代化批 A（目标类型 new · 集合表达式）—— 工具 `tools/CodeModernizer/`
- **IDE0090 目标类型 new 474 处**（两刀：453 + 工具修好后 21）· **IDE0300 集合表达式 98 处**（44 + 裸初始化器 54）· **IDE0301 `Array.Empty→[]` 12 处**。
- 前置：`Source/Directory.Build.props` 增 `EnforceCodeStyleInBuild=true` + `.editorconfig` 临时把 IDE0090/0300/0301/0305/0063 升 warning（**该块必须排在 ThirdParty 段之前**——后段覆盖前段，踩过）。
- **六条工具纪律**（每条都是当场事故换的）：① 诊断位置必须压在 `new` 关键字上（截距 ≤64）才认节点；② `new[]`（ImplicitArrayCreation）**按规则分叉**（IDE0090 跳过 / IDE0300 是靶子）；③ 带初始化器写 **`new() { … }`**（写 `new { … }` = 匿名类型 ✗）；④ 跨行初始化器**只 Trim 头**（`]` 不许粘进行尾注释）；⑤ 回退定位**必须 CollectionLike**（对象初始化器不许转 `[…]`）；⑥ **裸初始化器** `Type[] X = {…}` 直接换 Initializer 节点。
- **残 34 行逐条留档**：IDE0305 的 18（`ToList/ToArray → [.. x]` 判过不接·与"LINQ 不动"同族）· IDE0301 3（`System.Array.Empty` 全限定）· IDE0090 4（定位未解）· IDE0063 3（会动语义不改）。
- **收口**：IDE 规则降回 `suggestion`（构建计数回归"只剩可空族"）。

### 1.2 批 B 控制流表达化 —— 工具 `tools/SwitchModernizer/`
- 41 处 `switch` 语句分类：值产出型 24 · 同变量 2 · 字段分派 15。
- **16 处转 switch 表达式**（2 手 + 14 工具）：只吃"switch = 方法体唯一语句 + 每 section 单 return"；多标签合并 `A or B =>`、`when` 守卫原样搬、无 default 时**保守兜底** `_ => throw InvalidOperationException("unreachable")`；值从原文切片（含中文，不重敲）。
- 跳过留档：17 非唯一语句 + 4 访问器 + 4 非单 return。

### 1.3 批 C `#region` 归并
- 38 处折行指令 → 房内 `// ── 标题 ──` 注释线（`#endregion` 直删；`tools/_tmp_region_sweep.py`）；**移植面 24 处不动**（上游保真）。零语义。

### 1.4 批 D 重新定位（**实测推翻前提**）
- `static readonly Dictionary/HashSet` 23 处**几乎全是可变缓存/计数器**（`cache`/`aggLast`/`baked`…）⇒ `Frozen*` 不适用。真候选只剩 2 处（`ComponentRegistry.factories`、`ParamEditor.ParamTable` 一族）⇒ 降级并入可空族手清尾。**教训（第三次同族）**：grep 计数是"机制描述"，动手前必须再判"用途/频率"。

### 1.5 批 E：BurnArc
- **泰勒 V2 复查 ⇒ ⛔ 判过不接**：流传的"6.6×"是对旧 RK4-400；生产早已 RK4-100 ⇒ 真实倍率 ≈1.8×（V2-100 27.5 µs vs RK4-100 49.4 µs，net48 口径）。**等效成本下（V2-100 ≈ RK4-58 步）RK4-50 的 Δe 小约 2×10⁵ 倍**（根因：V2 未把推力方向变化的二阶项进 jerk）。原型（含补测的 50 档）归位 `_backups/20260930-2305-temp-rk4-vs-taylor-measurement/`。
- **RK4 100 → 50 已落地**（用户 2026-10-15 裁定）：net10 实测 RK4-50 Δe **1.43e-13 = 判别余量 1.2e-10**（长燃 LEO）/ 9.9e-16（月球）；相位 argmin 在 400/200/100/50 四档 7 组几何全同（`BurnArcPhaseChoiceTests` 硬判据在闸门里全绿 ✓）；成本再减半。**注意：这是唯一让交付件哈希真正变化的批**（数值确有改变），与 A/B/C 的"纯语法糖哈希不变"形成对照。

### 1.6 可空族手清（战果最大的一项）
- **2006 → 156（−92.2%）**，全程 0 编译错、每轮过闸门。构成：**机械七批**（工具 `tools/NullableFixer/` 八模式：cs8603/8618/8625/8625f/8600/8604/8601/8619）**+ 手清七站 + 机械不动点**（`tools/_tmp_nullable_fixpoint.py`：build→跑全模式→再 build，0 错才续）。
- **方法论（定型）**：降账靠"**找本来就该宽松的契约**"——实现容 null 就把形参放开（`GetBySpacecraftId`）、清理归零的字段就标 `T?`（`design`/`builtRocket`/状态属性）、查找器就收 `T?`（`GetEntityById/GetGroupById`）；**契约改真必须带消费方成对改**，否则计数先反弹（实证：查找器那刀 +3 由调用点守卫收回）。
- **两条硬事实**：① **`= null!` 不能用在 struct 字段上**（CS1519；批 1 家规只适用 class）；② Scribe DTO（struct）的非空字段**判过不接**（`default(T)` 才为 null、装载路径必填）。
- **两次同族自伤**：注解插进"实参列表行内"（吃右括号，CS1026）与"表达式体方法行中"（吃 `=>`，CS1002）⇒ **硬性纪律：`//` 注解只许占整行，或写在语句已完整结束之后**。

### 1.7 推送通道（★ GFW 对策）
- 实测：**GFW 只挡 `github.com:443`；SSH 通道通**（`github.com:22` 与 `ssh.github.com:443` 均可达）。已生成并登记 ed25519（`~/.ssh/id_ed25519`，无口令；指纹 `SHA256:tzK4/8x91MZyQ5TJ1Of/m1TyoN52rvpKQraSLjQdq8Y`；GitHub 名 `pfl-lite-push`）⇒ **`origin` 已切 SSH，推送不再需要 VPN**（22 若被挡：`~/.ssh/config` 加 `Host github.com` / `Port 443` 走官方备线）。
- **已推送**：`be3a838「1.7版本现代化」`（按入库边界：根策划稿 / `DesignNotes/`（根）/ `_backups/` / `1.6·Docs-1.7` / `Source/TopologyLab*` / `tools/_tmp_*` / `__pycache__` 均**未入库** ✓）。

---

## §2 待办与落点（按优先级）

1. **可空族余量 156 → 136**（2026-10-15 二次会话清了 21 处：`Window_SpaceBattleView3D` 用法侧 5 处 + `SpaceGameComp` 全部余簇 + `burnEnabledNetworks` 一刀五消 ⇒ 唯一站点 132→111；明细见总纲"手清第八站"与 §5-6）：
   - **修后余量分布（唯一站点，碎片化）**：DebugShipSpawner 8 · RuntimePlanetLayerService 7 · ManeuverPlanner 6 · BoardingManager 6 · PFViewOutlineAssetBundleProvider 5 · RocketLaunchController 4 · Render.cs 4 · PFViewMaskOutlineRenderer 4 · CombatManager 4 · CompMapDesignator 4 …
   - **新仪器事实**：构建日志对**局部变量**的同类告警**只报一次**（两例）⇒ 站点计数 = 下界，修一处后必须重建看下一层。
   - 机械侧**已到不动点**（工具给不出更多）⇒ 余量全是"消费方假设对不对"的语义判断。
2. **批 E 尾巴**：烘焙脏区重烘 · 局部性降级（各单独立项）。
3. **进游戏那一趟**（攒一起跑）：烘焙线自检（覆被 92.6% 等）+ 本会话所有"不进 IL"改动的中性回归 + 若做 BoxBlur 横向转置（需 8×8 转置机器，暂缓）。
4. **补提交 N0 工具链尾巴（7 文件 + 本交接件）** —— **实测：不补则"新克隆 / CI 不可构建"（§5-3）**，建议最先做。
5. **挂账**：`tools/Namend` 的 cs8625f 只"看见"17/55 处（工具匹配漏，留档待修）· P2-e 轮廓线重写（需进游戏验）。

---

## §3 红线与新增纪律（本轮）

- **浮点归约顺序/判据不许软化**（老红线，未动）· 测试场景不许改软。
- **`//` 注解只许占整行**（两次 CS1026/CS1002 自伤换的）。
- **写源文件的工具一律按原 BOM 写**（本会话踩三次）。
- **别在 heredoc 里写反斜杠**（Windows 路径/正则转义会被吃，踩十余次）⇒ 脚本一律用编辑器写。
- **`= null!` 只适用 class**（struct 字段会 CS1519）。
- **取样式台架纪律**：预热 350ms + 同轮交错 A/B + 报散度（本机会漂 ±30–45%，跨轮绝对数不可比）。
- **工具纪律六条**见 §1.1（`tools/CodeModernizer/` 代码注释里也逐条有）。

---

## §4 关键路径与命令

| 东西 | 位置 |
|---|---|
| 总纲（含全部台账/判过不接） | `docs/plans/Project-Modernization-MasterPlan-20261013.md` |
| 数学核心计划（M0–M5 台账） | `docs/plans/MathCore-NET10-Optimization-Plan-20261013.md` |
| 基线台架 | `Source/PioneerFramework.Bench/`（`dotnet run -c Release`；**必须 Release**） |
| 可空族工具 | `tools/NullableFixer/`（八模式；`--dry-run` 支持）+ `tools/_tmp_nullable_fixpoint.py` |
| 语句现代化工具 | `tools/CodeModernizer/` + `tools/SwitchModernizer/` |
| 闸门 | `powershell -File tools/test-all.ps1`（11 步：构建/344/238/6248/确定性/冻结守卫…） |
| 冻结 1.6 守卫 | `tools/check-frozen-1.6.ps1`（哈希 `3C9B3812528C4445…`） |
| 游戏内验收 | 开发模式 → Debug 菜单 → [PFL Test] → 一键验收（5 场景） |

---

## §5 复核补记（2026-10-15 二次会话 · 实测取证）

1. **交付件哈希口径修正**：§0 原记的 `216407FC3D5D8D93…` 是 RK4-50 时刻的读数。实测 `tools/check-committed-dll.ps1`（绿）：提交件（= 工作区 = `be3a838` 内）= **`295CFBD52BB0A2EE…`**，且与「SDK 10.0.401（= CI 钉版）全新 Release 构建」**逐字节一致** ⇒ 交付件本身健康；字节变化来自其后的可空族手清（改签名元数据），属预期。（总纲 220/222 行的同值系各自时刻的历史读数，按"每批记当时哈希"体例未动。）**二次会话再刷新 = `D86553A0319E7221…`（手清第八站，见 §5-6）；调试窗淘汰后再刷新 = `B1CCF40D9F1702BA…`（§5-7）；补丁专项后再刷新 = `A9FB1CA65C0C18B7…`（§5-8）；反射清理第一批后 = `D0DD3CFD2ECB114A…`、第二批（含 A-16 补件）后 = `ADBD0673052BF633…`、行为迁移第三批后 = `402B0C4957A1FECE…`、第四批后 = `DCA8F628F86F3E7D…`、第五批后 = `A7C116DE194ADCF1…`、第六批后 = `D86249AE10CE3407…`、第七批后 = `BB703E22A6A320DF…`（§5-9 执行记录）。**
2. **未提交面实况（更正 §2.4 的"2 个"）**：实测 **7 个文件** + 本交接件：
   `global.json`（8.0.100→10.0.401）· `tools/test-all.ps1` · `tools/Deploy-LiteToGame.ps1` · `tools/check-committed-dll.ps1`（1.6/→1.7/）· `tools/check-def-fields.ps1`（1.6+1.7 双扫）· `tools/rebuild-dll.ps1`（→1.7/）· `tools/validate_config.py`（版本化）。
   另有 5 个根 MD 的删除未提交（已挪入 `docs/archive/1.6/`——该目录按入库边界不入库 ⇒ 待定：提交删除 = 出库，或还原）。**✅ 2026-10-16：以上全部随 `1c6618a` 入库并推送**（含 5 个根 MD 的删除——磁盘副本在 `docs/archive/1.6/`、git 历史亦在，取出随时可行）。
3. **⚠ 实测风险：`be3a838` 的新克隆不可构建**。提交里的 `global.json` 仍是 8.0.100 + `rollForward: disable`，而树是 `net10.0` ⇒ HEAD worktree 实测：`dotnet --version` = 8.0.100、`dotnet build` = **NETSDK1045**（本机复现）。CI 只装 10.0.401 ⇒「找不到 8.0.100」或「同样的 NETSDK1045」必中其一 ⇒ **CI 在 `be3a838` 上必红**（本机无 gh，无法直接看面板）。**✅ 已修（2026-10-16）：7 文件已随 `1c6618a` 入库；随后在 HEAD 的**干净 worktree** 实测——`dotnet --version` = **10.0.401** · Release 构建 **0 错** · 且构建产物与提交的交付件**逐字节相同**（`bb703e22…`）⇒ 缺陷关闭。**
4. **部署包 vs 仓库**：`diff -rq` 实测——游戏 `1.7/` 与仓库 `1.7/` **只有 DLL 不同**（游戏 = `9C81E9BF…`，10-14 00:56；Defs/Shaders/Textures/About/LoadFolders 全部一致）⇒ 下次部署只需重拷 DLL。自那以来的全部差异都在 DLL 里：RK4-50（唯一数值变化）+ 数核 M1/M3 已落件（逐位同、性能向：烘焙三核 ≈3× · 回读 −72 MB · 并行地板 16 µs）+ 等价/注解批（N2①/N2③/可空族/语句三批）。
5. **P2-e 轮廓线：确认未重写**（`PFViewMaskOutlineRenderer.cs` 仍走 CommandBuffer，1.7 侧 CB ≈ 全空实现；`1.7/Shaders/` 只有 PFLit）。机制已定型（队列绘制 mask + `Graphics.Blit` + `Shader.SetGlobal*`），改完须进游戏验。
6. **二次会话施工（可空族手清一站，2026-10-15）**：`Window_SpaceBattleView3D` 用法侧 5 处 + `SpaceGameComp` 余簇（事件 `GroupDestroyed`→`?` · `GetMapComponent<T>`→`T?` · `mainAxisShip!` 凭据 · `slices`/`okSrc` 收窄 · 三处 `Estimate` 传参 `src!` 凭据）+ `burnEnabledNetworks` 契约一刀五消（连带 `SpaceMapComp` 三个 `enabled` 形参成对放宽、`LinkEntityToMap` 的 `map` 与 `Spawn*ForTest` 形参 → `Map?`）⇒ **唯一站点 132→111、MSBuild 总 157→136、0 错、0 新暴露**；闸门 11/11 绿；**交付件刷新 = `D86553A0319E7221…`**（注解/元数据级变更，行为等价）。**源码改动未提交**（与 §5-2 那批一起待你定）。
7. **`Window_SpaceBattleView3D` 整体淘汰（2026-10-15，用户裁定）**：25 处调用点全清（`DebugShipSpawner` 22 · `BoardingTestScenarios.FinishDeploy` · `Window_LaunchTest`（连带删 `OpenViewerFor` 方法及其 2 个调用点）· `SpaceGroupVisualManager` 面板按钮——"跟随"顶到左槽）；文件入 `Source/Deprecated/`（README 台账已记，**零生产调用者**判据达成；走 `git mv`）。四个场景入口的 `openView` 参数改名 **`announce`**（此后只管部署消息；`SpawnEquatorHoverTest` 的那个已无用途、直接删除）；文案/注释里"3D视角已打开"等口径同步清掉。**0 错、警告面不变（136 / 111 唯一站点——该文件本就不进告警）、闸门 11/11 全绿、交付件刷新 `B1CCF40D9F1702BA…`**。副产物：1.7 计划 P2-d"调试窗 13 处 `Standard`"与 P2 台账 #4"BlendMode 字面量"**随之作废**（计划文档已加 2026-10-15 注）；全仓生产侧 `Shader.Find("Standard")` 现在只剩 `PFView/MainTabWindow_PFView.Render.cs` 一处**有意的回退**（PFLit 注册失败时用）。**源码改动未提交**。
8. **补丁专项核对（2026-10-15，非渲染线；= 1.7 计划 §5 风险表 #4 的待办，已办结）**：**46 处**补丁安装点（属性式 22 · 手工 `harmony.Patch` 24，含 2 个 Transpiler）逐条对 1.7 反编译基准核签名与绑定 —— **零缺失、零绑定不匹配**（`TerrainGrid/RoofGrid` 的私有 `map` 字段仍在、GenDate 重载歧义正确、`Skyfaller.GetDrawPositionAndRotation` 的 `ref`/`out` 差被 Harmony 接受、`WorldDrawLayerBase.Render` 无参且两个天穹层都没 override）。**揪出并修掉一个真缺陷**：`Transpiler_MaxAltitude_Update` 的守卫只认 1.6 形态（`ldc.r4 5f`），而 1.7 的 `MinAltitude` 变成了**静态属性**（`call get_MinAltitude`）⇒ 在 1.7 上**静默空操作**（症状：拉远到高高度后世界拖拽转速被放大 ~43×）。修法 = 两种形态都认；守卫判据抽成纯函数 **`PatchIlGuards`**（单一出处；因 `SpaceGroupVisualManager` 静态构造要 Unity、headless 测不了它本身——"闸门盲区"教训的又一实例）+ **5 条回归测试** `PatchGuardRegressionTests`（1.7/1.6 形态必认、无关形态必不认、Clamp 与比较两态）；OnGUI 文档同步更正（行星层切换阈值 `num2 > 1100f` **有意**保持原版——1.6 亦未替换）。覆盖备注（核对结论，非缺陷）：`Thing.SpawnSetup/DeSpawn` 有 78/32 个子类覆盖会绕过基类补丁；火箭 Skyfaller 用的 `DropPodIncoming`/`FlyShipLeaving` 均未 override ⇒ 切线补丁生效。**0 错、警告面不变（136/111）、测试桶 238→243 全绿、闸门 11/11、交付件刷新 `A9FB1CA65C0C18B7…`**（源码改动未提交）。

9. **反射与补丁替代评估（2026-10-15；用户指示"能不反射就不反射（含 Harmony）"——**本轮只评估、未改码**，结论留档、以后看情况施工）**：
   清点面：Harmony 安装点 46 · vanilla 私有成员直取 4 组（`CelestialBodyLayerManager.planetLayers` · `RuntimePlanetLayerService` 4 字段 · `MapArchiveManager` Scribe 私有 · `CalendarAndSunPatch` 私有曲线）· 本仓自用反射 6 处。逐条对 1.7 基准核"非反射通道是否存在"，三类结论：

   **A. 可替代（Def/扩展点或公共 API；机制出处均已核到 1.7 基准）**
   1. `Map.FinalizeInit` 补丁（注入两个 MapComponent）⇒ **整删、无需替代物**：`Map.FillComponents()`（`Verse/Map.cs:674-683`）自动实例化所有非抽象 `MapComponent` 子类（ctor `(Map)`），新档+读档都跑。⚠ 不要继承 `CustomMapComponent`（会被跳过）。
   2. 世界图叠加（`WorldRenderer.DrawWorldLayers` postfix）⇒ def 通道：`GlobalWorldDrawLayerDef.worldDrawLayer` / `PlanetLayerDef.worldDrawLayers`（Type 字段，`Activator` 实例化）；`Render()` public virtual、`RenderLayer` protected virtual 可抬到地形之上（先例 `GlobalDrawLayer_Sun`）。⚠ 全局层先于行星层；挂 vanilla 层需 XML patch。
   3. `PlanetLayer.Visible/Raycastable` 两 getter 补丁 ⇒ `PlanetLayerDef.layerType`（`WorldGrid.cs:327` 实例化；vanilla 先例 `SurfaceLayer`）+ 子类覆写（两者皆 virtual）。
   4. 世界视图开关按钮（`WorldInterfaceOnGUI` prefix 的一半）⇒ `MainButtonDef.workerClass`（Type）+ `MainButtonWorker` 子类（先例 `MainButtonWorker_ToggleWorld`）。⚠ 点击选中/信息面板那半段无 def 通道（WorldInterface 全硬编码）⇒ **部分可替代**。
   5. `CompLaunchable.CompGetGizmosExtra` 补丁（压制我方火箭的 vanilla 发射 Gizmo）⇒ 我方 def 的 `comps` 换自有 `CompProperties_Launchable`（compClass = 我们的 `CompLaunchable` 子类，覆写 `CompGetGizmosExtra`；子类里保留同一 `IsManagedRocket` 运行时判据即 1:1）——纯 XML 完成。
   6. 三处 PlaceWorker 补丁（`PlaceWorker_FuelingPort.DrawGhost` · `PlaceWorker_NeedsFuelingPort.{DrawGhost,AllowsPlacing}` · base `PlaceWorker.DrawGhost` 的 NotUnderRoof 守卫）⇒ 自有 PlaceWorker 子类（皆 public virtual；`BuildableDef.placeWorkers` 为 `List<Type>`）+ 只改我方 def（发射台/火箭 CV/返回舱）的 `placeWorkers`。已核对补丁判据**本身就只改我方 def 的结论**（`IsRocket`/`IsReturnedBooster`/`IsAssemblyPad` 守卫）⇒ 语义可 1:1 搬进子类。
   7. `SkyfallerRocketTangentPatch`（切线旋转）⇒ 自有 `DropPodIncoming`/`FlyShipLeaving` 子类 + 我方 def 的 `<thingClass>`（`ThingDef.thingClass` 为 Type 字段；类未 sealed、方法 protected virtual；vanilla 无 `typeof()==` 硬比较）⇒ **连 `TargetMethod()` 那处反射一起消失**。我方火箭 def 现状：Leaving=`FlyShipLeaving`、Incoming=`DropPodIncoming`（经 ParentName 继承）。
   8. relief 脏标记五补丁（`TerrainGrid.SetTerrain/RemoveTopLayer` · `RoofGrid.SetRoof` · `Thing.SpawnSetup/DeSpawn`）⇒ **`MapEvents` 事件**（`map.events.TerrainChanged/RoofChanged/ThingSpawned/ThingDespawned`，vanilla 先例 `PathFinderMapData`）+ 自有 MapComponent 订阅（可与 A-1 同一个组件）。⚠ 载荷只有 cell/thing（重读或直接失效）；两条 vanilla 路径绕过事件（`RemoveGravshipTerrainUnsafe` / `RemoveRoofUnsafe`）；读档不触发（`FinalizeInit` 重建）；回调高频、handler 要便宜。
   9. `CelestialBodyLayerManager` 的 `planetLayers` 私有字段 ×5（**全为只读**）⇒ `WorldGrid.PlanetLayers` 公开 `IReadOnlyDictionary`（`WorldGrid.cs:97`）。
   10. `RuntimePlanetLayerService` 的 `zoomInToLayer`/`zoomOutToLayer` ⇒ **1.7 里是 public 字段**（`PlanetLayer.cs:1544/1547`）⇒ 两处 `AccessTools.Field` 可直接删。`worldGenSteps`/`worldTabs` 仍私有无 setter（动态建 def 只能留反射；静态路径已在 XML——`PlanetLayers_Celestial.xml` 即如此）。
   11. `BuildIdentity` / `PFViewToonShader` / `AssetBundleProvider` 的 `Assembly.GetExecutingAssembly()` ⇒ `typeof(X).Assembly` 等价（低优先）。
   12. 调试开关反射（`DebugTabMenu_PFL.cs:472` · `PflTestKit.cs:452`）⇒ 强类型开关表（getter/setter 委托）可替（dev 面，低优先）。
   13. **世界相机三处复核（2026-10-15 二次查，用户点名"换引擎了还非得用 mono 吗"）⇒ 帧内次序已查实、**两处半可替代****：
       - **窗口（有据）**：`WorldCameraDriver.Update`（注册序 −103）→（`Root_Play`/`Game.UpdatePlay`/`World.WorldUpdate`——其中 `DrawWorldLayers` 只提交绘制命令、不做相机数学）→ **`UnityWorld.PostUpdate` 事件**（`UnityWorld.cs:721`）→ LateUpdate → `Camera.DispatchPreCullForScreenCameras`（`onPreCull`，`Camera.cs:631` **公开 static**）→ **`FrameRenderer.CaptureFrame`**（feature 1 = `WorldRenderFeature` 在此**冻结**世界相机视图；feature 2 = `MapRenderFeature` 处理地图背景 `PreserveSceneColor`）→ IMGUI repaint（**注意：post-capture 的 OnGUI 还会再摆一次相机——但在本帧捕获之后、不偷本帧**）。
       - ⇒ **在"vanilla Update 之后、世界捕获之前"的窗口里写 `Find.WorldCamera.transform.position/rotation` 即可**；四个入口任选：`UnityWorld.PostUpdate` 事件 / 协程 `yield return null` / 自有 `MonoBehaviour`（`UnityWorld.RegisterExecutionOrder(Type, int)` 公开，排 > −103）/ `Camera.onPreCull`。
       - **① 背景相机接管**（`ShipMapBackgroundCamera` 2 处）⇒ **可替代**（同窗口每帧写 transform）。⚠ 遗留评估项：`World.WorldUpdate` 期间读相机位姿的 vanilla 代码（`WorldDrawLayerBase.cs:100`、`ExpandableWorldObjectsUtility.cs:246`）会看到**上一帧**我们的写入——需评估我方绘制是否受影响。
       - **② 相机跟随**（1 处）⇒ **可替代**（同窗口；或写 public 的 `sphereRotation`+`altitude` 让 vanilla 算，但 vanilla 的 altitude 缓动每步拉回 40% 朝 private `desiredAltitude` ⇒ 要精确必须每帧重写）。
       - **③a farClip**（`Awake` postfix）⇒ **可替代**：`Find.WorldCamera.farClipPlane` 是 public setter，全树唯一其他写者是创建时的 7500f ⇒ 一次（或每帧懒设）即可，不需要补丁。
       - **③b 1100f 字面量** ⇒ **不可替代**（见 B 段）；**但"拉远看高轨道"这个需求可改由我们自己的取景达成**（post-Update 窗口写 `altitude`/`sphereRotation`/transform，绕开 `desiredAltitude` 的 clamp）⇒ **设计级替代**（不再动 vanilla 上限），待裁。
       - **★★ 新发现（对渲染线同样有用）**：Waylith 有**公开的渲染特性注册 API**——`EngineApplication.Instance.FrameRenderer.{AddFeature, InsertFeature, RemoveFeature}` + `IRenderFeature`（内置先例 `CameraCaptureFeature` 在 `Bootstrap.cs:282-284` 注册）；**`InsertFeature(0/1, …)` 可在 `WorldRenderFeature.CaptureFrame` 之前跑**（能改位姿与绘制命令）⇒ **比 Harmony 更"原生"的钩子**（正合 D5"Waylith 原生优先"）、零补丁。
       - 复核同时确认：世界相机 transform **全树只有 `WorldCameraDriver` 一个每帧写者**、渲染阶段只读不写（我们"之后写"不会和第二个写者打架）。**注**：`MonoBehaviour` 在 1.7 是 UnityStubs 的兼容类（由 `UnityWorld.InvokeMessagesForActiveBehaviours` 每帧泵），"换 CoreCLR"不自动产生扩展点——上面这些改造靠的是**引擎公开回调**，与运行时语言无关。
   14. **天空压制 ⇒ 可替代（零补丁、且保住运行时开关）**：`WorldDrawLayerBase.Visible` 是 **public virtual（get-only）**，而 `DrawWorldLayers` 的 foreach（`WorldRenderer.cs:222`）与 `Render()` 自身（`WorldDrawLayerBase.cs:183`）**都查它** ⇒ 唯一堵点是"改不了 vanilla 实例的 `Visible`"。**正解**：模组启动时把两个 vanilla `GlobalWorldDrawLayerDef.worldDrawLayer`（**public 可变 Type 字段**）换成我们的子类（`PF_GlobalDrawLayer_SunProxy : GlobalDrawLayer_Sun`，只覆写 `Visible => !ReplaceEnabled && base.Visible`）——每次建层（新世界生成 `GameSetupStep_Grids.cs:27` / 每次读档 `WorldGrid.ExposeData`→`CreateRequiredLayers`）都会实例化我们的子类，每帧读活选项 ⇒ **开关即时、无补丁**。两个 vanilla 层都没 override `Visible`、也无别处类型检查（`GetGlobalLayer<T>` 走 `as T`）⇒ 子类安全。备选：`Find.WorldGrid.GlobalLayers` 运行时就是 `List<WorldDrawLayerBase>`（`readonly` 只挡换引用）⇒ 列表手术（每次世界初始化后要重做）。
   15. **`Frame.CompleteConstruction` / `Blueprint_Build.MakeSolidThing` 两补丁 ⇒ 都可替代（"非 virtual"不是堵点）**：
       - `MakeSolidThing` ⇒ 自有 `PF_Blueprint_Rocket : Blueprint_Build` 覆写（`MakeSolidThing` 是 `Blueprint` 的 abstract 链、override 开放）+ 我方 def 的 `<building><blueprintClass>`（`BuildingProperties.blueprintClass` 是公开 XML 字段）⇒ 把规格复制进帧。**帧侧拉取反而不可行**（蓝图在 `Blueprint_Build.cs:84` 已销毁、帧在 :90 才 spawn——引用块事实）——这正是"非 virtual"只挡住错路的地方。
       - `CompleteConstruction` ⇒ 把"通知装配台完成"搬到**火箭自己 comp 的 `PostSpawnSetup`**（我方两枚火箭 def 的 comps 加一个；守卫 `State == Building && BuiltRocket == null && design.rocketDefName == def.defName`）；帧位置 = 火箭位置（`Frame.cs:347` 在同一格 spawn）⇒ 触发窗口与现在等价。
   16. **`MapArchiveManager` 的"Scribe 私有" ⇒ 判据推翻：那些成员全是 public！** 实测 1.7 基准：`Scribe.saver`/`Scribe.loader` 是 **public static 字段**（非 readonly）、`ScribeLoader.curXmlParent` 与 `Scribe.mode` 皆 **public**；`ScribeSaver`/`ScribeLoader` 也是 public 类带公开方法（`InitSaving/FinalizeSaving/EnterNode/ExitNode/DebugOutputFor`…）；vanilla 自己就直接驱动它们（`SafeSaver.cs:121`、`LoadedModManager.cs:692`）。⇒ 那三个 `FieldInfo` + `SetValue/GetValue` 属**过度反射**（代码注释"这是 Scribe 系统唯一的扩展入口"是错的）⇒ **改直接成员访问即可**（零语义变化、纯收益）。**另注：`Scribe.Save/Load` 在 1.7 不存在**（只有 `EnterNode/ExitNode/ForceStop` + 三个公开静态字段）——正道就是驱动这两个公开实例。
   17. **MJ"插件扫描"（`Operation.cs` 的 `AppDomain.GetAssemblies()`）⇒ 可替代（低优先）**：12 个 `Operation` 子类**全在本程序集**（`Base/Orbital/Operation*.cs`）⇒ "发现未知程序集"的能力在本产品**无实际用途**（我们不是插件宿主）⇒ 改手维护注册表（`static readonly Type[]`，编译期检查、加一条机动 = 加一行）。保留扫描 = 产品级决定（将来要不要第三方扩展），不是技术必须。
   18. **日历/太阳组的"减反射"与边界（2026-10-15 三次查）**：
       - **① 可整删一个私有委托反射**：`CurCelestialSunGlow_Prefix` 现在用 `Delegate.CreateDelegate` 反射私有 `CelestialSunGlowPercent`；而 1.7 有**公开**入口 `GenCelestial.CelestialSunGlow(Map map, int ticksAbs)`（内部即 `CelestialSunGlowPercent(longLat.y, DayOfYear(ticksAbs,0), DayPercent(ticksAbs,0))`——与我们手抄的等价式同构）⇒ **直接用公开 API 注入我们的 ticks 即可**，那个 `Func<float,int,float,float>` 委托连同 `AccessTools.Method` 可删。
       - **② 每帧反射必须缓存**（= 高优先小项那条）：`CurSunPositionInWorldSpace_Prefix` 的 `SunLatCurveField.GetValue(null)` **每次调用都反射**（世界图每帧）；该值实为常量语义（`Evaluate(0f)` ≡ `0.2f`，SimpleCurve 越界 clamp 到首点）⇒ 至少缓存成 `static`（或硬编码 0.2f + 注释，接受"vanilla 改曲线则漂移"）。
       - **③ 覆盖缺口（记档，非本次所修）**：`GenDate.DaysPassed/DaysPassedFloat/TwelfthsPassed/YearsPassed` 与 `IncidentWorker_SeasonalFlooding` 走 **TicksGame**（非 TicksAbs）⇒ 我们的参数替换**盖不到**它们（vanilla 自身混用两种时钟；`DateNotifier` 的季节信还把 `DaysPassed>5` 当门）。
       - **④ 判过不接：不做"单点替换"**。机械上"只补 `TickManager.TicksAbs` + `GenTicks.TicksAbs` 一处即可覆盖 8 个 GenDate 方法"，但 TicksAbs 还被 **40+ 处非日历用途**消费（商队到达估算、任务到期、腐坏、温度档案、`Tale.date`…）⇒ 改它 = 改全游戏时间基准，爆炸半径不可接受 ⇒ **维持 8 处定点替换**。（另：`PlaySettings.usePlanetDayNightSystem` 只是世界图日照着色的玩家开关，与日长无关，不可用作通道。）
   19. **"藏掉原版日历、另写一个"能否省掉这组补丁？⇒ 不能（2026-10-15 判，用户提议）**：11 处里 **UI 独占的只有 `DateReadoutStringAt`（`DayOfTwelfth` 近乎独占）**，其余 9 处的消费者全是**游戏系统**——温度日摆（`GenTemperature.OffsetFromSunCycle`）· 太阳/阴影光源向量与天空 shader（`SkyManager.DayPercent`）· 植物成长（`MapPlantGrowthRateCalculator`）· 年龄/生日（`Pawn_AgeTracker`）· 夜猫子想法/聚会/婚礼/技能学习 · 季节信与事件（`DateNotifier`）· **世界路径冬季减速**（`WorldPathGrid.DayOfYearAt0Long`）· 音乐 · 天气/极光/观星。⇒ **日历在 RimWorld 里是"时间基准"而非 UI 功能**，补丁替换的是*时间参数*、所有系统都从这同一组静态方法取时间；藏掉原版日期面板不影响它们。另两点：`DateReadout` **没有自带显隐开关**（"藏"本身还得补丁或遮挡）、且它直接读 `Find.TickManager.TicksAbs`。⇒ 真实省法 = **砍需求**（若产品上决定地表殖民地不看季节/不种地/不过生日/不要温度日摆，对应补丁才可退役）；"自写日历"若为 UI 目的可以做，但**不省反射**——我们本来就有自己的时钟（`TimeScaleManager.GetDisplayTicksAbs`），这 8 处正是"把我们的时钟注入原版系统"（最省形态，减反射见 A-18①②）。
   20. **⭐ "真·改历法"其实有两条路（2026-10-15 三次查补记；用户追问"我就不信没有办法"——上条判得太绝）**：读全 `TimeScaleManager` 后确认时间模型 = **`1 真实 tick ≡ 1 游戏秒`（Normal 档恒等）**，档位只缩放"每 tick 多少游戏秒"（Combat 1/60 · Normal 1 · Fast 8）⇒ **8 处 GenDate 补丁在 Normal 档是恒等变换，只在 Combat/Fast 出真值**；即"要改的历法"= 那两档的语义。两条非补丁路线：
       - **路线① 档位 = 真实游戏速度（tick 速率）**：1 tick 恒 = 1 游戏秒 ⇒ 原版日历自动正确、**8 处 GenDate 补丁 + `GetDisplayTicksAbs` 日历注入整套退役**；物理精度靠 **tick 内子步进**（现成 `SubSteps` 机制）——算过账：Combat 30 子步/秒、Fast 240 子步/秒，**总工作量与现状等价**。**代价（产品级）**：Combat 档 = **整个游戏** 1/60 慢动作（殖民地也停摆）、Fast = 整游戏 8×（现在是"只有我们的模拟变速、殖民地照常"）。**技术前提**：1.7 的 `TickManager.TickRateMultiplier` 是**只读计算属性**（由 `TimeSpeed` 枚举推出：0/1/3/6/12/18/15/150/20000——**没有 1/60 也没有 8**）⇒ 任意速率仍需**≤1 处补丁**（改速率取值；比 8 处少、且语义 = 原版自己的"游戏速度"概念）。`DoSingleTick()` 是 public、`CurTimeSpeed` 我们已在改（`Window_LaunchTest` 有先例）。
       - **路线②（或可零补丁）我们自己驱动 tick**：把原版速度钉在 `Paused`（⇒ `TickRateMultiplier=0`、vanilla 不再自行 tick），由我们的帧钩子（`PostUpdate`/协程）按档位节奏调 `Find.TickManager.DoSingleTick()` ⇒ **1/60×~8× 任意速率（含 <1）零补丁可表达** ⇒ 日历同样自动正确。**待解**：原版 UI 会显示"暂停"、底部原版速度按钮会与我们对打（玩家一按就恢复自驱）⇒ 需要"接管/禁用原版速度控件"（又是一处拦截或改 UI）+ 逐一核 `TickManager.Paused` 的全游戏读取副作用。
       - **两条路线都必须保留**：3 处太阳补丁（月球 `dayLengthTicks=317900` ≠ 60000——**vanilla 没有"日长"这个概念**，那组解决的是日长、不是历法）。
       - **共同前提**：全球统一"1 tick = 1 游戏秒"这条映射（Normal 档已成立）⇒ 真要做，改动面 44 个文件的档位消费者（`PhysicsSpeedMultiplier`/`SubSteps`/`GetPhysicsTick` 的语义迁移，机械但量大）；**待裁**。
       - **⛔ 两条路线已否（用户 2026-10-15 裁定）**：①"加速 tick 会带来巨大的性能压力"——Fast = 整个游戏 8× tick，压力落在殖民地面（我们自家物理的 8× 本来就有，**额外**的是整局游戏）；②"tick 由我们驱动改动过于巨大"——44 文件 + 接管原版速度 UI + `Paused` 全游戏读取审计。⇒ **定为"判过不接"，正式收敛：现行 8+3 处定点补丁即该需求在 vanilla 里的最省形态**（vanilla 唯一能表达"可变时间刻度"的原生旋钮 = `TimeSpeed`/tick 速率，而它只读 + 档位固定〔没有 1/60、没有 8〕⇒ 要么改速率〔性能/产品代价〕、要么改时间读数〔补丁〕，**无第三条**）。
       - **⭐ 性能关切落到两个真收益（太阳路径，A-9/A-18 的具体化，随时可做）**：`CelestialBodyLayerManager.GetDayLengthForMap/GetDayLength`（`:67` 等）**每次调用都 `AccessTools.Field(WorldGrid,"planetLayers") + GetValue`**，而它们是 `CurCelestialSunGlow_Prefix`/`GenLocalDate_DayPercent_Map_Prefix` 的**每帧级**输入 ⇒ 换公开 `WorldGrid.PlanetLayers`（= A-9）；`CurSunPositionInWorldSpace_Prefix` 的曲线 `GetValue` 亦为每调用一次（= A-18②）⇒ 缓存。两处清掉后**太阳路径零反射**，并省掉每帧反射开销（A-18① 的私有委托反射替换同批）。

   **B. 不可替代（保留；理由随条）·**（2026-10-15 三次查后 B 组只剩这些）
   - 日历/太阳 11 处 prefix（`GenDate`/`GenCelestial`/`GenLocalDate`）：**必要（三次查已实证）**——① `GenDate` 的日长/年长**全是 `const`**，且方法体里用的是**硬编码字面量**（整个 1.7 基准里那些常量在 GenDate.cs 之外**零引用**）⇒ 既无字段可写、也无 def/设置通道；② 1.7 的行星层**没有**自转周期/日长/solarDay/angularVelocity 任何概念（全树零命中），太阳数学（`SunPositionUnmodified`/`CelestialSunGlowPercent`/`GetLightSourceInfo`）**从不读层**，只有纬度 + ticksAbs；③ 11 处的消费者遍布全游戏（日期 UI、殖民地光照与温度日摆、植物成长、年龄/生日、夜猫子想法、音乐、季节事件、极光/荧光孢子、天空 shader 的 DayPercent、世界路径冬季减速…）——**不替换则"日历/光照跟着墙钟走"**，与我们的模拟时间（与 tick 解耦 = 产品前提）对不上。**两处可减反射 + 一条覆盖缺口 + 一条判过不接，见 A-18。**
   - `WorldCameraDriver` 的 **MaxAltitude 1100f 字面量**（2 个 transpiler）：**真·不可替代**——clamp 在 vanilla 的 `desiredAltitude` 计算里，而 `desiredAltitude` 是 private、外部改不了；且 `AltitudePercent`/`CurrentZoom`/`WorldFeatures` 阈值会因 `InverseLerp` 饱和。**（同组另两处已改判"可替代"，见 A-13。）**
   - `FuelingPortUtility` ×3：**必要（三次查已实证）**——vanilla 燃料口模型 = def 布尔 `hasFuelingPort` + **纯几何**（口 = `Position` + 顺时针前向格；查找只扫**四邻格**、要求精确命中），而我们的台是 7×7、火箭在**中心格**（偏移 (3,3)）⇒ **任何旋转都算不出中心格，def 层无解**。不修的后果：① 我方火箭的 vanilla 燃料/发射链全断——`ConnectedToFuelingPort` 假 ⇒ `CanLaunch` 被拒（**`RocketLaunchManager` 正是拿它当门**）、`TryLaunch` 不扣油、`INotifyLaunchableLaunch` 不触发 ⇒ 发射焰/助推器回收/`NotifyLaunched` 全不跑；② **放置直接失败**（`PlaceWorker_NeedsFuelingPort.AllowsPlacing` 返回 "MustPlaceNearFuelingPort"）；③ 拆台不取消装载（`Building.DeSpawn` 走 (IntVec3,Rot4) 重载——那是 patch #2 存在的唯一 vanilla 调用者）。**两条附带发现**：(a) patch #1（Building 重载）部分属"自找"——我方两处调用点（`MapComponent_LaunchBlastFX`、`RocketBoosterReturnUtility`）可改用 `pad.OccupiedRect().CenterCell`，vanilla 侧只有 pod-launcher 自动建蓝图与一处 ghost 用得到；(b) **patch #2 的 `Find.CurrentMap` 是真 bug**（非当前地图上拆台会误解析）⇒ 待修（该重载没有 Map 参数，修法要设计）。
   - `MoonSurfaceMapGeneration` 的 `AccessTools.Method`：Harmony 目标解析（public static 方法）⇒ Harmony 路径内最小必要。
   - `WorldGrid` 的 `RegisterPlanetLayer/CreateRequiredLayers/GetGizmos/ExposeData` 4 处：hook 的是 vanilla 层注册流程本身 ⇒ **待细判**（`GetGizmos` 一处或可用 MainButtonDef 另说）。
   - ~~⚠ 高优先小项：`CalendarAndSunPatch.cs:194` 每次 prefix 调用都 `SunLatCurveField.GetValue(null)`（世界图每帧一次反射）~~ ⇒ **✅ 已修（2026-10-15 反射清理第一批；整个太阳路径零反射，见文末执行记录）**。
   - ~~天空压制~~ / ~~`Frame.CompleteConstruction`~~ / ~~Scribe 私有~~ / ~~MJ 插件扫描~~ ⇒ **均已改判"可替代"，见 A-14…A-17**（原判各自的漏洞：漏看 `Visible` 公开闸门 / 把"非 virtual"当成唯一落点 / 没核公开性 / 没核子类是否全在本程序集）。

   **施工建议序**：① ~~A-1 + A-8 同做（一次删 6 个补丁）~~ **✅ 已完成（第三批）**；② ~~A-7（切线补丁 + `TargetMethod` 反射一并消）~~ **✅ 已完成（第三批）**；③ ~~A-9/A-10（两处纯反射清理，零风险）~~ **✅ 已完成（连同 A-11/A-18）**；④ 其余（A-2/3/4/5/6 属 UI/表现层，与渲染线一起做更顺）随各自线路走。

   **✅ 执行记录（2026-10-15，第一批 = "纯减法"四件，已落地 + 闸门绿）**：
   - **A-9**：`CelestialBodyLayerManager` 的 **5 处** `planetLayers` 字段反射 → 公开 `WorldGrid.PlanetLayers`（IReadOnlyDictionary；只读语义不变）。
   - **A-10**：`RuntimePlanetLayerService` 的 `zoomInToLayer/zoomOutToLayer` 反射 → **1.7 的 public 字段直取**（`worldGenSteps/worldTabs` 因 private 无 setter 仍留反射、已在注释写明理由）。
   - **A-11**：`BuildIdentity` → `typeof(BuildIdentity).Assembly`。
   - **A-18（含①修正）**：`CalendarAndSunPatch` 现在**零反射**（只剩 Harmony 注册）。⚠ 原记的"改调公开 `CelestialSunGlow(Map,int)`"**判错**：该公开重载内部**再入我们打了补丁的 `GenDate.DayOfYear/DayPercent`** ⇒ 会被二次替换、算出错值；正解 = 新建 **`PF_SunMath`**（就地移植 `SurfaceNormal`/`SunPositionUnmodified`/`SunPosition`/`CelestialSunGlowPercent` + 两条私有曲线；基准文件与行号写在文件头注、含漂移风险声明），并删掉 `SunLatCurveField` 与私有叶子委托 ⇒ **太阳路径零反射**，顺带消掉原先"每次调用一次"的曲线 `GetValue`（即上条高优先小项）。
   - **数字**：0 错 · 警告 **136 不变** · 测试桶 344/243/6248 全绿 · **闸门 11/11** · 交付件刷新 **`D0DD3CFD2ECB114A…`**。
   - **✅ 第二批（2026-10-15，A-12/A-17 复查）**：**A-12②** `PflTestKit.DetailedSwitches` 反射表 → **强类型访问器表**（9 个开关字段全为 `public static`；字段改名/删除会**当场编译错**，不再运行期静默失效）⇒ 该文件反射清零。**A-12① 判过不接**——`DebugTabMenu_PFL.AddCheckbox` 的 `settingsField` 是**原版框架字段**（`LudeonTK.DebugActionNode.settingsField`，`Dialog_Debug.cs:418-444` 靠它渲染**并切换**复选框）⇒ 做成框架复选框就必须提供 `FieldInfo`，`GetField` 是这条 API 的硬要求（原版自己的设置页 `DebugTabMenu_Settings.cs:55` 同款）。**A-17 判过不接**——`Operation.cs` **被链接进 `MechJebLibTest`**（csproj:99），且 `OperationTests.cs:522` / `PlanParamTests.cs` 直接以 `GetAvailableOperations()`（= 上游的反射发现机制）当契约断言 ⇒ 换注册表 = 偏离上游移植面 + 可能编炸测试工程（红线：MJ 移植面保真）。
   - **✅ 第二批补件（A-16，进度复核时发现遗漏）**：`MapArchiveManager` 的三个 `FieldInfo`（`Scribe.saver`/`Scribe.loader`/`ScribeLoader.curXmlParent`）→ **直接成员访问**——实测三者**在 1.7 全是 public**（原注释"这是 Scribe 系统唯一的扩展入口（才需反射）"是错的；原版自己也直接驱动它们，`SafeSaver.cs:121`/`LoadedModManager.cs:692`）；必须原地换 saver/loader 的真实理由 = 封存/取档期间不能与主存档流程共用同一实例（注释已更正）。⇒ 该文件反射清零（只剩注释里的字样）。
   - **数字（第二批）**：0 错 · 警告 **136 不变** · 测试桶 344/243/6248 全绿 · **闸门 11/11** · 交付件刷新 **`ADBD0673052BF633…`**（A-12② 后在 `5B2833F498CD5CF6…`，A-16 补件后为现值）。
   - **纯减法尾至此收官**（第一批 A-9/10/11/18 + 第二批 A-12②/A-16；A-12①/A-17 已判过不接）。
   - **✅ 第三批（2026-10-15，行为迁移批 1：A-1/A-8/A-7 ⇒ 一次消掉 7 个补丁安装点）**：
     - **A-1**：`Map.FinalizeInit` 注入补丁**整删**——两个组件本就是 `MapComponent`（非 `CustomMapComponent`）子类，`Map.FillComponents` 自动实例化（新档 + 每次读档；已存在跳过、**缺失补齐 ⇒ 老存档也自动获得**）。
     - **A-8**：浮雕置脏的 **5 处补丁**（`TerrainGrid.SetTerrain`/`RemoveTopLayer` · `RoofGrid.SetRoof` · `Thing.SpawnSetup`/`DeSpawn`）→ 新组件 **`MapComponent_ReliefDirtyWatcher`**（ctor 订阅 `map.events` 四事件，照原版 `PathFinderMapData` 的先例）。**覆盖等价已逐条核**：事件源与被补方法同点触发；两条 `*Unsafe` 直写路径（`RemoveGravshipTerrainUnsafe`/`RemoveRoofUnsafe`）原本就不经过被补方法 ⇒ 无覆盖损失。
     - **A-7**：`Skyfaller.GetDrawPositionAndRotation` 基类补丁 + `TargetMethod()` 反射 → **def 子类覆写**（`PF_Skyfaller_Leaving : FlyShipLeaving` · `PF_Skyfaller_Incoming : DropPodIncoming`，`Launch/PF_Skyfaller_RocketTangent.cs`）+ **5 处 def 的 `<thingClass>`**（`PF_RocketLeavingBase` 抽象父 + 4 个 incoming def）。覆盖等价：该 comp 只在 def 里声明、无运行期添加。
     - 两个退役补丁文件按房规 `git mv` 入 `Source/Deprecated/`（README 台账各加一行，含"取回代价 = 会双重置脏/双重切线，须二选一"）。
     - **数字**：0 错 · 警告 **136 不变** · 测试桶 344/243/6248 · `validate_config`/XML 校验过 · **闸门 11/11** · 交付件刷新 **`402B0C4957A1FECE…`**。
     - **⚠ 待进游戏验**（这批判据不是线上可判的）：① 铺/拆地板、盖/拆屋顶、建筑生灭后 **PFView 浮雕仍刷新**（= watcher 生效）；② 发射/回收场景的**爆炸特效与助推器回收调度仍触发**（= 两个 MapComponent 仍被实例化）；③ 火箭离港/返回舱下落的**切线朝向**仍对（= def 子类生效，且未双重应用）。
   - **下一批（剩余行为迁移）= A-2~A-6**（世界图叠加 → `GlobalWorldDrawLayerDef`；层可见性 → `PlanetLayerDef.layerType` 子类；世界视图按钮 → `MainButtonDef`（部分，点击选中无 def 通道）；`CompLaunchable` gizmo → 自有 comp 子类 + def；PlaceWorker 三补丁 → 自有 worker 子类 + def）——判据同批写，进游戏一次验。
   - **✅ 第四批（2026-10-15，行为迁移批 2：A-3/A-5/A-6 ⇒ 再消 6 个补丁安装点）**：
     - **A-3**：`PlanetLayer.Visible` / `Raycastable` 两处 getter 补丁 → **`PF_CelestialSurfaceLayer : SurfaceLayer`**（`Base/Game/PF_CelestialSurfaceLayer.cs`，覆写两个属性、判据 1:1 搬运）；挂法 = def 的 `layerType`：月球 def 直指本类 + **原版 `Surface`（地球）def 由新 patch 文件 `Patches/PlanetLayerDefs_CelestialSurface.xml` 改指同一类**（纯 XML、无 Harmony）。⇒ `CelestialBodyLayerManager` 补丁 **6 → 4**（余 4 处仍待细判）。
     - **A-5**：`CompLaunchable.CompGetGizmosExtra` 补丁 → **`CompProperties_Launchable_PF` / `CompLaunchable_PF`**（`Launch/CompLaunchable_PF.cs`），4 个火箭 def 的 `Class=` 已换；判据 `IsManagedRocket`（= 带 `CompRocketPocketMap`，只在 def 里声明）未变。
     - **A-6**：三处 PlaceWorker 补丁 → **自有 `PF_PlaceWorker_NeedsFuelingPort` / `PF_PlaceWorker_FuelingPort`**（`GroundAssembly/PF_PlaceWorkers.cs`；判据同一套 `LaunchPadUtility`）+ 3 个 def 的 `placeWorkers` 已换；**第三处（base `PlaceWorker.DrawGhost` 的 NotUnderRoof 守卫）经核实为死补丁**——守卫要求"带该 worker 且是 returned booster"，而唯一的 returned booster（`PF_Building_Booster_Returned_Basic`）**没有 placeWorkers** ⇒ 作用集为空 ⇒ 整删归档。
     - **4 个退役补丁文件入 `Source/Deprecated/`**（README 台账各一行，取回代价写明）。
     - **⭐ 验证器当场逮住一处真缺口**：`validate_config.py` 的"Def 字段绑定"检查只扫 `Source/`、**看不见 vanilla 基类字段**（此前那几个 comp 是 vanilla 类 ⇒ 整条检查被跳过；换成我们的子类才开始查）⇒ 给继承 vanilla 的自有 `CompProperties` 子类加了**带出处的继承字段登记** `INHERITED_FIELDS`（登记纪律写进注释：每条须对 1.7 基准核实过）。
     - **数字**：0 错 · 警告 **136 不变**（中途曾 +4：`Thing thing = null` 默认值 → 已按房规改 `Thing?` 契约改真）· 测试桶 344/243/6248 · 闸门 **11/11** · 交付件刷新 **`DCA8F628F86F3E7D…`**。
     - **⚠ 待进游戏验**：① 选中月球时地球球壳不遮挡、月球 tile 可点（A-3）；② 我方火箭无原版发射 Gizmo、普通运输舱照旧（A-5）；③ 火箭/返回舱放置校验与放置幽灵、发射台燃料口图标（A-6）。
   - **剩余行为迁移**：**A-2**（世界图叠加 → `GlobalWorldDrawLayerDef` 子类，最大一件）· **A-4（部分）**——按钮可迁 `MainButtonDef`（−1 补丁），但会从"世界视图右下角"**挪到底部主按钮条**（UX 变化，待裁）；点击选中/信息面板那半段**无 def 通道** ⇒ 补丁保留。
   - **✅ 第五批（2026-10-15，行为迁移批 3：A-2 ⇒ 再消 1 个补丁）**：
     - **A-2**：世界图叠加（卫星图标/轨道/波束/标记）从 `WorldRenderer.DrawWorldLayers` 的 Harmony **Postfix** → **def 驱动的全局绘制层 `PF_WorldDrawLayer_SpaceOverlay`**（`Source/PioneerFramework/WorldDrawLayer/`，配 `Defs/WorldDrawLayerDefs/PF_SpaceOverlay.xml` 的 `GlobalWorldDrawLayerDef`）。绘制主体仍是 `SpaceGroupVisualManager.RenderSpaceOverlayFrame()`（原 postfix 改名；**帧耗时/GC/draw-call 探针原样保留**），**调用点与旧 postfix 逐字相同**（都在 `DrawWorldLayers` 里、同帧同阶段）。
     - ⚠ 两条纪律（写进类头注）：① 构造 `dirty = false`——本层不批处理，别进 `ShouldRegenerate` 路径空跑（已核 `WorldRenderer.ShouldRegenerateDirtyLayersInLongEvent` **只认行星层的 `WorldDrawLayer_Terrain`**，全局层不触发长事件）；② `Visible` 沿用旧自查（世界视图 + 玩家开关）。
     - 顺带清掉 `SpaceGameComp` 一处**未使用**的 `using System.Reflection;`（该文件因此退出"反射名单"）。
     - **数字**：0 错 · 警告 **136** · 测试桶 344/243/6248 · defs 91 · 闸门 **11/11** · 交付件刷新 **`A7C116DE194ADCF1…`**。
     - **⚠ 待进游戏验**：世界视图里图标/轨道线/波束仍照旧显示、开关仍能藏它（= 层被实例化且每帧被调用）。
   - **✅ 第六批（2026-10-15，行为迁移批 4：A-14 + A-15 ⇒ 再消 4 个补丁）**：
     - **A-14（天空压制 ×2 → 0）**：① 原版两层的"停用"改为**换 def 的 layerType**——启动时（`[StaticConstructorOnStartup]`）把 Core 的 `Sun`/`Stars` 两条 `GlobalWorldDrawLayerDef.worldDrawLayer` 换成 `PF_GlobalDrawLayer_Sun` / `PF_GlobalDrawLayer_Stars`（子类 `Visible => !开关 && base.Visible` ⇒ **运行时开关依旧**，且每次建层都实例化我们的子类）；② 我们补画的太阳/星空改为 def 图层 `PF_WorldDrawLayer_SkyBillboards`（`Defs/WorldDrawLayerDefs/PF_SkyBillboards.xml`）；绘制主体与两个 `Draw()` 的"开关关就早退"原样不动。
       - ⚠ **语义差异（记档）**：旧判据 `IsAssignableFrom`（第三方派生类也会被停用），新机制**只认精确类型**——实际影响为零（无此第三方），语义反而更准。
       - **测试改写**（`VanillaSkySuppressionTests`，4 条 → **3 条**：`NullType_IsSafe` 折进"只换这两层"）：`ReplacementLayerTypeFor(Sun/Stars)` = 我们的子类 · 其余层与 null **一律 null** · `VanillaLayersVisible(false)==true / (true)==false`（开关两条腿）。**3/3 绿**。⇒ 集成桶 243 → **242** 即由此而来，**覆盖未减**。
     - **A-15（建造链 ×2 → 0）**：① 蓝图→框架规格传递 → **蓝图子类 `PF_Blueprint_Rocket`**（4 个火箭 def 的 `<building><blueprintClass>` 已指过去）；② 框架完工通知 → **火箭自己的 comp `CompRocketCompletionNotify`**（`PostSpawnSetup` + 守卫三连：台在建造中 · 台未记录火箭 · `Design.rocketDefName` 配对；`respawningAfterLoad` 排除读档）。`CompRocketBlueprint` 的注释同步更正。
     - 两个退役补丁文件入 `Source/Deprecated/`（README 两行）。
     - **数字**：0 错 · 警告 **136 不变**（中途 +1 已按口径修：`parent` 可空性 → 捕获非空局部）· 测试桶 344/**242**/6248 · defs 92 · 闸门 **11/11** · 交付件刷新 **`D86249AE10CE3407…`**。
     - **⚠ 待进游戏验**：① 开关关 ⇒ 原版太阳/星空照画、开 ⇒ 只剩我们那一份（无"两个太阳"）；② 建造链：设规格 → 蓝图 → 框架 → 完工 ⇒ 台状态到 `Completed` 且规格未丢。
   - **✅ 第七批（2026-10-15，行为迁移批 5：A-13a ⇒ 再消 2 个补丁 + 修 1 个真 bug）**：
     - **A-13a（`SpaceGroupVisualManager` 的相机跟随 + farClip → 0）**：新增常驻 MonoBehaviour **`PF_CameraFollowDriver`**（静态构造里建 GameObject + `DontDestroyOnLoad`），`Update()` 做两件事——farClip 兜底抬到 200000 · 调 `SpaceGroupVisualManager.ApplyFollowCameraFrame()`（原 `WorldCameraDriver_Update_Postfix` 改名搬运，逐行同逻辑）。**时序等价性已核**：两项都**不写相机 transform**——farClip 是持续属性；跟随只改 `sphereRotation`，而它由**下一帧** vanilla `Update → ApplyPositionToGameObject` 消费（旧 postfix 同样是在 Update 之后写这个字段）⇒ 普通 MonoBehaviour（默认执行序、每帧、Entry 态也跑）与原补丁同效，**无需碰引擎执行序注册**。
       - ⚠ 保留：MaxAltitude 的两处 transpiler（改的是 vanilla 字面量，无可替代）。
     - **`FuelingPortUtilityPatches` 的真 bug 已修**：`GetFuelingPortCell(IntVec3, Rot4)` 的 postfix 原只用 `Find.CurrentMap`（vanilla 唯一调用者 `Building.DeSpawn` 不带 Map）⇒ **非当前地图上拆台会误解析**。现在**先查当前图、再扫其余已载入地图**（该重载无 Map 参数，"格上有总装台"足以唯一确定；此路径稀有、代价可忽略）。
     - **数字**：0 错 · 警告 **136 不变** · 测试桶 344/242/6248 · 闸门 **11/11** · 交付件刷新 **`BB703E22A6A320DF…`**。
     - **⚠ 待进游戏验**：① 跟随编队仍跟手（相机平滑跟随、暂停/切档不抖）；② 拉远到高高度时远处不被裁（farClip 生效）。
   - **剩余（反射清理收尾清单）**：
     - **A-13b** = `ShipMapBackgroundCamera` 的**背景相机接管 ×2**：可替代，但**必须写在世界层绘制之前**（天空盒按相机位姿提交、晚一帧会"游泳"）⇒ 需要**执行序 −50 的自有 MonoBehaviour**（`UnityRuntime.Current.World.RegisterExecutionOrder(type, -50)` —— 已核 public，Bootstrap 自己就用 −50 给 `Root_Entry`）。
     - **A-4** = 世界视图按钮 ×1（UX 变化：从右下角挪到底部主按钮条，**待裁**）。
     - **待细判** = `WorldGrid` 四补丁。**保留** = 日历太阳 11 · MaxAltitude transpiler ×2 · `FuelingPortUtility` 3（必要）。
   - **✅ 第八批（2026-10-16）：提交 + 推送**——`1c6618a「反射清理 + 行为迁移五批：补丁点 46→24 · 太阳/星球链反射清零 · 工具链尾巴补入库」`（**68 文件，+1673/−2738**）已推 `master`（SSH，推送前 fetch 无分叉）。**入库按边界精确 `git add`**：入库 = `Source/` + `1.7/` + 7 个工具/配置文件 + 交接件 + `git add -u .` 收全部已跟踪改动（含 5 个根 MD 删除）；**未入库** = `1.6/docs/guides/` · 根策划稿（总纲/数学核心/1.7 迁移计划）· 根 `DesignNotes/` · `Source/TopologyLab` · `tools/_tmp_*` · `__pycache__` ✓。**干净 worktree 实测**（对 HEAD）：`dotnet --version` = 10.0.401 · Release 构建 0 错 · 构建产物与提交交付件**逐字节相同**（`bb703e22…`）⇒ 上批"新克隆不可构建/CI 必红"缺陷**关闭**。
   - **反射清点总账（2026-10-15 收束 · 2026-10-16 复议刷新）**：
     - **Harmony 安装点：46 → 20**（最新精确重数：手工 17 + 属性式 3；2026-10-16 一轮 **−5**：A-13b 背景相机 ×2 属性式补丁删 · A-4 世界视图按钮 prefix 合并 · WorldGrid 四补丁 → 2）。余下 20 = 日历太阳 11（必要）· `SpaceGroupVisualManager` 3（WorldInterface postfix 选中/面板 1 + MaxAltitude transpiler ×2）· `CelestialBodyLayerManager` 2（`CreateRequiredLayers` + `GetGizmos`）· `MoonSurfaceMapGeneration` 1（月球图生成，一次/图）· `FuelingPortUtility` 3（必要）。**属性式只剩 3**（全在 `FuelingPortUtility`）。
     - **非 Harmony 真反射 23 处 → 3 处**（不变）：`RuntimePlanetLayerService` 的 `worldGenSteps/worldTabs`（private 无 setter、必须，且只在**动态建层**时用一次）· `DebugTabMenu_PFL` 的框架 `settingsField`（原版 API 硬要求，判过不接）· `Operation.cs` 的 `AppDomain` 扫描（MJ 移植面 + MJTest 上游契约，判过不接；**已是一次性发布**，非每帧）。**轻量 2 处已清零**：`PFViewToonShader`/`PFViewOutlineAssetBundleProvider`（+ `GroundAssemblyHarmony`）的 `Assembly.GetExecutingAssembly()` → `typeof(X).Assembly`。
     - **未做清单（2026-10-16 更新）**：A-13b **✅ 已做** · A-4 **✅ 已做（并入同方法 postfix，零 UX 变化）** · `WorldGrid` 四补丁 **✅ 细判完（4→2）**。**仍挂**：无（本轮清完；余下 20 + 真反射 3 都已在总账注明"必要/判过不接"）。（`FuelingPortUtility` 的 `Find.CurrentMap` bug **已修**，见第七批。）

### §5-10 第九批（2026-10-16）：一键验收——机制在册自检并入

- **缘起**：用户点名"**一键验收我们上次启动以来的改变**"（上次启动 = 10-14 部署的 `9C81E9BF…`；本轮攒了三~七批共 11 条待验）。
- **新增 `Source/PioneerFramework/Base/Debug/RefactorMechanismsSelfTest.cs`**（**只读**：Def 表 + 已载入地图组件表，不造景、不改状态），**29 项断言**（无已载入地图时 28：地图组件两条并成 1 条跳过）：
  - **A-14 天空**：Core `Sun`/`Stars` 两条 `GlobalWorldDrawLayerDef.worldDrawLayer` 已换我们的子类；`PF_SkyBillboards`/`PF_SpaceOverlay`（A-2）两条 def 在册且指向我们的类；
  - **A-3 地表层**：`Surface` 与 `Moon` 的 `layerType` == `PF_CelestialSurfaceLayer`；
  - **A-1**：每张已载入地图自动拿到 `MapComponent_LaunchBlastFX` + `MapComponent_RocketBoosterReturnScheduler`（旧注入补丁删后仍全在 ⇒ 自动实例化真生效）；**A-8**：每张图有 `MapComponent_ReliefDirtyWatcher`；
  - **A-5/A-15/A-7/A-6**：4 个火箭 def（`blueprintClass` / 完工通知 comp / 发射 comp / 放置 worker）+ 发射台 worker + 2 个 skyfaller `thingClass`；
  - **A-13a**：`PF_CameraFollowDriver.Instance` 在册 且 `UpdateFrames > 0`（**活体证明**：引擎真在泵它；两个静态成员为本自检新增）。
- **接线**：`PerfAcceptanceRunner` 即时电池段（「一键验收」按钮）现在 = 引力自检 + 机制在册，摘要与失败清单分段（`[电池·引力]` / `[电池·机制]`）；`FullTestRunner`（「一键测试（全覆盖）」）新增 ②b 同步用例；调试页签 `00 验收` 新增单选按钮（优先级 69）。
- **数字**：0 错 · 警告 **136 不变** · 测试桶 344/242/6248 · 闸门 **11/11** · 交付件 **`84192A76346B99D2…`（首版）⇒ `558DCE72DA69DE69…`**（跑完闸门后又做了三处文案同步：按钮/窗口/结论行改称"即时电池（引力 + 机制在册）" ⇒ 再跑闸门 + 重部署）· **已部署游戏目录并核实逐字节同哈希**（10-14 `9C81E9BF…` 起首次同步）。
- **机器判不了、要点人眼的**（机制在册 ≠ 表现正确）：浮雕重建时机 · 爆炸特效/助推回收触发 · 切线朝向观感 · 天空开关视觉 · 跟随相机手感 · 世界图叠加渲染 · 建造链端到端（设规格→蓝图→框架→完工）。

#### §5-10 续（2026-10-16 00:37：**首次游戏内跑**——自检立刻抓到一条真问题）

- **首跑读数**（玩家 00:35/00:36 各点一次，两次同结果）：**通过 25 / 失败 4**。✓ 的部分把 A-1（每图自动拿到爆炸特效 + 回收调度两个组件）· A-3（Surface/Moon 两层 type 已换）· A-5/A-15（4 条火箭的 comp 与蓝图类）· A-7（两个 skyfaller）· A-8（浮雕 watcher）· A-13a（驱动器帧计数 21769）**逐条钉实在册**。
- **失败 2 条 = 自检自己的断言写宽了**（非本轮差异）：`PF_Building_Rocket_Basic` / `..._Recoverable_Basic` **本来就没有 `<placeWorkers>`**——取证三处一致（1.6 冻结树 · 改造前 `be3a838` · 现版）⇒ 改判据为"CV 两条带我们的 worker、Basic 两条无 worker"（按现状钉住；若将来裁定 Basic 也受总装台约束，另立一件）。**A-6 的迁移语义不受影响**：旧补丁只作用于带该 worker 的 def。
- **失败 2 条 = 真问题：A-14 换层没生效**（def 仍是 `GlobalDrawLayer_Sun/Stars`）。取证：单次加载、无静态构造异常、SCOS 确在 defs 载入后跑（日志栈 `PlayDataLoader.DoPlayLoad → CallAll`）⇒ **"只在 SCOS 里改 def 字段"这条通道在 1.7 不可靠**。
  - **修法（改走已验证的通道）**：新增 `1.7/Patches/GlobalWorldDrawLayers_SkySwap.xml`（`PatchOperationReplace` 把两条原版 def 的 `worldDrawLayer` 换成我们的子类，**def 解析期定型**——同一局里 A-3 的同类 patch 是生效的，即"总装台"这条机制已被本日志证实可用）；C# 侧只留**兜底 + 一行启动读数**（`EnsureLayerTypesSwapped(phase, logAlways)`：共见 N / 已是我们的 M / 本次替换 K；`PF_CameraFollowDriver` 每 60 帧兜底一次，成功后单布尔早退）。
  - **自检新增实例级判据**：`Find.World.grid.GlobalLayers`（公开）里原版太阳/星空层**实例**必须已是我们的子类——层实例在**开世界时**建 ⇒ **既有存档要重载才换实例**（这条判据会把该状态如实标红）。
  - **数字**：0 错 · 警告 **136 不变** · 测试桶 344/242/6248 · 闸门 **11/11** · 交付件 **`8A7169AB9225B87B…`**（`558DCE72…` → 本修）· **已部署并核实逐字节同哈希**。
- **教训（已入 `rw17-migration-baseline` 记忆）**：改 Def 字段**优先 XML patch（解析期）**，C# 只做兜底；`[StaticConstructorOnStartup]` 改 def 字段在 1.7 实测不可靠。
- **下次要看的两行日志**：`[PF·天空] 换层核对（启动静态构造）：共见 3 / 已是我们的 2 / 本次替换 0`（= patch 生效）——若"已是 0 / 替换 2"说明 patch 没吃到、兜底救回；若"共见 0"则 def 此刻未定型（帧兜底会补上）。

#### §5-10 续二（2026-10-16 00:46 起第二轮：**修复确认**）

- **换层读数**：`[PF·天空] 换层核对（启动静态构造）：共见 **4** 条 GlobalWorldDrawLayerDef｜已是我们的子类 **2**｜本次替换 **0**` ⇒ **XML patch 生效**（def 解析期就是我们的子类，无需兜底）。
- **机制在册自检：通过 30 / 失败 0**（含新增的"世界层实例"判据——世界已重载/新建，层实例已是我们的子类）⇒ **三~七批全部机制 + A-14 修复在运行时逐条钉实**。
- **全局 ERROR = 1 条**，且是无关第三方 mod（`cof.moretorture` 重复 packageId）⇒ 本模零红字。
- **一键验收**：**用户口述"八段全通过"**（游戏内所见）；磁盘日志只到 3/8（00:48:05 `Log closed`，关闭时机所致，日志未落盘）⇒ 按口述记档（**证据 = 口述，非日志**；用户裁定不再追查）。日志里能证实的：**阶段 1 PASS**（⑮ 弹头 AoE 细网格 +2）· **阶段 2 PASS**（① 聚合器 reused+1）· **所有探针"不一致"全 0**。
- 步钟旁读（非判据）：平均 235→442 µs/步、最慢 2.8 ms、引力段占 0.4–0.5%——与既有基线同型。

### §5-11 第十批（2026-10-16 续）：反射清理收尾（"能消就消，不能消就降成本"）

- **消掉 5 个安装点（46 → 20）**：
  1. **A-13b 背景相机 ×2 → 0**：两处属性式补丁（`WorldCameraDriver.ApplyMapPositionToGameObject` / `.Update` 的 Postfix）收进常驻组件 —— 原 `PF_CameraFollowDriver` **更名为 `PF_WorldCameraService`**（改名非删除，内容延续；多收一件事：背景接管 + near clip 还原）。
     - **执行序 −50 是关键**：核过引擎源码（`Bootstrap.RegisterExecutionOrders`：相机驱动 −103 → Root_Entry −50 → Root_Play −20，而**世界层绘制在 Root_Play 里**）⇒ 我们的写入要晚于相机驱动、早于世界绘制。`[DefaultExecutionOrder]` **引擎不认**（UnityWorld 里没有读它的代码）⇒ 只能用 `UnityRuntime.Current.World.RegisterExecutionOrder(type, -50)`；该 API 需要引用 **`Waylith.UnityCompat.dll`**（`UnityWorld` 定义在那；`UnityStubs` 只有 `UnityRuntime` 壳）⇒ csproj 新增该引用（D5"Waylith 原生优先"）。注册失败/拿不到 runtime 时显式报错（退化 = 默认序 ⇒ 天空盒晚一帧）。
     - 时序等价性：相机驱动在背景模式里**不写**这台相机（我们的 `MapParent.WorldCameraPosition == zero` ⇒ vanilla `ApplyMapPositionToGameObject` 早退）；GUI 阶段那条写在**渲染之后**、只影响下一帧、被我们覆盖 ⇒ 与旧 postfix 同效。
  2. **A-4 世界视图按钮 ×1 → 0**：与"选中/信息面板"那处**本就是同一个方法**（`WorldInterface.WorldInterfaceOnGUI`）上的 prefix + postfix ⇒ 按钮搬进 postfix 的绘制体（`DrawToggleButton`）。**零 UX 变化**（位置/文案/时机不变；画序从"vanilla 内容之前"变"之后"= 更不会被盖）。
  3. **WorldGrid 四补丁 → 2**（源码取证）：① `RegisterPlanetLayer` postfix **冗余**——该函数在 vanilla 里唯一生产调用者就是 `CreateRequiredLayers`（另一处是开发者调试动作），而 `CreateRequiredLayers` 的 postfix 会全量扫描注册；我们自己的建层路径（`RuntimePlanetLayerService.CreateLayerIfMissing`）改为**显式调用** `CelestialBodyLayerManager.NotifyLayerCreated`。② `ExposeData` postfix **冗余**——读档时 `ExposeData` 的 `PostLoadInit` 分支自己会调 `CreateRequiredLayers()`（`WorldGrid.cs:924` 无条件）⇒ 已被覆盖。留：`CreateRequiredLayers`（两条路都经它）+ `GetGizmos`（无 def 通道）。
- **降成本 3 处**（都是"消不掉但能便宜"的）：
  1. **`GetGizmos` 命令缓存**：`WorldGrid.GetGizmos` **每帧**枚举 ⇒ 旧实现每帧 `GetAllCelestialBodyLayers().ToList()`（LINQ + List 分配）+ `new Command_Action`（含闭包）= 每帧 GC 垃圾；现在只在"换局/换世界/注册数变化/选中的天体层变化"时重建（浮窗候选项本就点击时才建）。
  2. **日历/太阳链的每次调用**：三个 prefix 里的 `Current.Game?.GetComponent<TimeScaleManager>()`（组件表查）→ **`GameComponentRef<TimeScaleManager>`**（跨局自动失效、命中即字段读）——这些 prefix 是每帧多次的热方法。
  3. **`GetDayLengthForMap` O(n) → O(1)**：原先**遍历全部 PlanetLayer 比 Def**（被两条每帧前缀各调一次）⇒ 改用 1.7 的 `PlanetTile.Layer`（`PlanetLayers[layerId]` 一次字典查）+ `GetDayLength`（按 LayerID 字典查）。
- **轻量 3 处清零**：`PFViewToonShader` / `PFViewOutlineAssetBundleProvider` / `GroundAssemblyHarmony` 的 `Assembly.GetExecutingAssembly()` → `typeof(X).Assembly`。
- **判过不动的**（成本已是最优）：`FuelingPortUtility` 3（只在放置/拆除路径）· `MoonSurfaceMapGeneration` 1（一次/图）· `RuntimePlanetLayerService` 的两处 FieldInfo（已 static readonly，只在动态建层时用一次）· `DebugTabMenu_PFL` 的 `settingsField`（框架 API，且在菜单构建期一次）· `Operation.cs` 的 AppDomain 扫描（已一次性发布，调用者都在窗口构建/计划期，不在每帧）。
- **数字**：0 错 · 警告 **136 不变** · 测试桶 344/242/6248 · 闸门 **11/11** · 交付件 **`9FC5265DD145C962…`**（`8A7169AB…` → 本批；中间态 `831BC7AE…` 为"加执行序自证位之前"）· **已部署并核实逐字节同哈希**。
- **⚠ 待进游戏验（人眼）**：① 含图编队地图的背景相机仍"跟着甲板转"（A-13b 换了执行机制——**这是本批最需要看的一项**；若看到天空盒随船转动晚一帧/发飘，就是执行序没吃到，日志会有显式报错行）；② 世界视图右下角按钮仍在、位置与文案不变；③ 「查看天体」Gizmo 仍在且浮窗内容正确；④ 切天体视图后地形仍立即刷新（`SetDirty` 那半段未动）。

### §5-12 第十一批（2026-10-16 续）：渲染线优化审查（合批第一批 + 第二批）

- **缘起**：用户 2026-10-12 登记的「渲染线优化审查」（"先登记，我们做完剩下的三项就讨论"）——三项（D-2 夜灯 / PFView 参考系 / B4 渲染时钟）均已验；用户裁定"**直接做**"。
- **清点结论**：世界视图叠加层与 PFView 零件路是"**一个元素一次 `DrawMesh`**"的系统性写法；量级最大 = 轨道点（采样常量 `MinOrbitSamples=36` / `MaxOrbitSamples=180` ⇒ **36–180 次/帧/选中轨道**）。
- **新增 `WorldQuadBatch`（`Base/Debug/`）**：把 N 个实例按各自矩阵变换后**拼进一个 mesh**、用单位矩阵一次提交。
  - 两条 1.7 语义（读 UnityStubs 源码）：`Graphics.DrawMesh` → `MeshDrawCommand(mesh.EngineMesh, …)` → `MeshDrawSubmission.Enqueue` ⇒ **MPB 入队时被拷贝**（改 MPB 安全）、**网格是引用**（改网格 = 改已入队那一笔）⇒ 必须**按批给网格**：槽位 + 帧代双缓冲（`UnityRuntime.FrameCount` 驱动换代 + 64 槽安全阀；池上限 128 个 mesh）。
  - 源网格几何按网格缓存（`Mesh.vertices` 每次读都分配拷贝）；支持任意**单 submesh** 网格（四边形 = `plane10`、PFView 零件 = 立方体）。
- **落地四处**：① 轨道点 `DrawOrbitPath`（36–180 → **1**/条）② 点阵 `DrawMarkerPoints`（σ 圈 24 → 1；波束锥点阵 → 1；返回值口径不变，`[波束锥]` 读数不受影响）③ 编队图标 `DrawGroupIcon` + 组循环后收口（N 群 → **1**/帧——蜂群/星座场景的关键）④ PFView 零件 `ShipModelRenderer.DrawParts`（每实体 N 零件 → **1**）。
- **判过不做**（量小或结构不同，代码注释已留档）：认知点（每接触一次、颜色各异）、Pe/Ap/AN/DN 标记（≤8）、赤道经度标记（2 色）、天体球（各 1）、PFView 朝向棒（1/次）、PFView 浮雕（3/实体，各实体网格不同）、推进器火焰/尾迹/放置幽灵（量小）。
- **仪器口径**：`[帧耗时]` / `[帧耗时·尖峰]` 的"分类"列改为 **draw｜点数** 两栏（合批后 draw≠可见元素数，点数单列不失真）。
- **数字**：0 错 · 警告 **136 不变** · 测试桶 344/242/6248 · 闸门 **11/11** · 交付件 **`6ED8D38E95F3D991…`** · **已部署并核实逐字节同哈希**。
- **⚠ 待进游戏验（人眼）**：① 世界视图：轨道点 / 图标 / σ 圈 / 波束锥**外观应与合批前同**（批内顺序 = 原顺序；拖镜头看有无闪跳或次序差）② PFView：零件盒体与选中高亮照旧 ③ 读数对照：选中一条轨道时 `[帧耗时]` 分类列应显示"轨道点 1 次/帧（N 点）"、图标 1 次/帧。

#### §5-12 续（2026-10-16 01:29：首跑抓到两个事故，都已修 —— 交付件 `6875730EFD0A7842…`）

- **事故 ①（用户报「世界视图看不到 Group icon」）＝合批网格只拼了位置（我的错）**：
  `Mesh.RebuildFromCompat` **只采用「数组长度 == 顶点数」的顶点属性**（法线/切线/颜色/UV 逐个判长度）⇒
  自建批网格没有 UV ⇒ 全批 UV=(0,0) ⇒ `MaterialPool` 的图层材质是**拿 UV 采 `_MainTex`** 的 ⇒
  图标贴图那个纹素透明 ⇒ **整批图标不可见**。轨道点用的是**白贴图**（`BaseContent.WhiteTex`）⇒ 任何 UV 都一样
  ⇒ 它看着没事（「看起来没事」不等于没事）。
  **修**：`AddMesh` 逐实例把源网格的 **UV0 / 法线 / 颜色**也拼进去（几何缓存里一起读，仍是零额外分配）；
  `Flush` 长度一致时再 `SetUVs/SetNormals/SetColors`。
- **事故 ②（日志：启动窗口 0.4 秒内 60 次 `PF_WorldCameraService.Update threw NullReferenceException`）**：
  栈 = `ApplyAfterVanillaMapPosition → WorldRendererUtility.WorldBackgroundNow → CurrentWorldRenderMode → Find.World.renderer.wantedMode`；
  `World.renderer` 在「世界已建、渲染器未就绪」的启动窗口里是 **null**。vanilla 在自己的调用点
  （`WorldCameraDriver.Update`）**先挡了两道**（`LongEventHandler.ShouldWaitForEvent` 与 `Find.World == null`）——
  A-13b 把这段逻辑搬进常驻组件时**把守卫丢了**。
  **修**：接管/还原块加守卫 `!LongEventHandler.ShouldWaitForEvent && Find.World?.renderer != null`（比 vanilla 那两道更精确）。
  **教训：搬逻辑要连前置条件一起搬 —— 补丁挂在别人方法上时，别人的早退就是你的守卫。**
- **数字**：0 错 · 警告 **136 不变** · 测试桶 344/242/6248 · 闸门 **11/11** · 交付件 **`6875730EFD0A7842…`** · 已部署核实。
- **✅ 待进游戏验（已结，2026-10-16）**：用户确认「正常了」⇒ ① 图标恢复 ✓ ② 联动观感（轨道点/σ 圈/波束锥/PFView 零件）✓ ③ 启动期 NRE 清除 ✓。余项可选：分类列读数对照（选中轨道时应显示「轨道点 1 次/帧（N 点）」）。

### §5-13 第十一批附：**1.7 并行基线首测**（2026-10-16 01:42，用户点「规模验收·N 扫描」）

- **判断：多核在游戏内有效，且比 Mono 时代的门槛更低**（地板 60 → 16 µs，见 `ParallelOps.MinParallelWorkSeconds` 注释里的 net10 重标表）。
- **读数**（`SwarmScaleAcceptanceRunner`，档位 8/16/32/64/128 组 × 30 物理步；**用例结算 PASS，判据 11/11**）：
  | N | 平均/步 | **每群每步** | 引力段/步 | 建表段/步 | Gen0 |
  |---|---|---|---|---|---|
  | 8 | 502.8 µs | 62.85 µs ⚠ | 20.3 | 4.72 | 1 |
  | 16 | 63.8 µs | **3.98 µs** | 2.0 | 0.88 | 2 |
  | 32 | 112.0 µs | **3.50 µs** | 3.3 | 2.52 | 2 |
  | 64 | 148.6 µs | **2.32 µs** | 6.3 | 3.87 | 4 |
  | 128 | 226.7 µs | **1.77 µs** | 11.3 | 7.00 | 7 |
  - **N8 档的 62.85 µs/群是首步尖峰污染**（该档 30 步里含一步 **13.3 ms** 的建场首步 ⇒ 均值被抬高 ≈444 µs/步）⇒ 稳态 ≈ **7.4 µs/群**（仍高于 N16：N8 在 32 组分区/并行分界之下，固定成本摊不开）。
  - **N16→N128 每群每步 3.98 → 1.77 µs（2.25×）**、引力段每群 0.12 → 0.09 µs ⇒ **随 N 下降 = 并行 + 摊薄两条都在起作用**。
- **S-a 预取契约成立**：30 张表 / **用上 3840 次 / 退回 0**（主线程预取、并行区内零回退）。
- **扫描后常态步钟**：平均 **31.0 µs/步**、最慢 283.6 µs、引力段占 3.7%。
- **两个首步尖峰的分型**（"尖峰归因"仪器原样）：① 11.86 ms（**GC 187/77/12**，残差=全部、墙钟−CPU=−66 ⇒ 纯 CPU 烧在 GC 上）② 13.31 ms（**GC 0**，组物理 7.6 + 应用 5.7 + 预取建表 2.7 ms ⇒ 建场首步的真活儿）。⇒ 与"**108 ms 停顿 = GC/IO 家族**"那条挂账同族，`本步CPU` vs `墙钟−CPU` 判别器工作正常。
- **本局 ERROR = 1**（无关第三方 `cof.moretorture`）⇒ **A-13b 的启动 NRE 已清除**（守卫修复生效）。
- **还缺**：① 「G1 守卫自检」未跑 ② **ForceSerial 同轮 A/B 未做**——`ParallelOps.ForceSerial` 是 public static、但没有游戏内按钮 ⇒ 想要"游戏内并行倍率"这个硬数字，得加一个调试页签复选框（~10 行）。

---

## English Translation

# Handoff-20261016 — Modernization Wrap-Up · Reflection Cleanup (46→20) · Render Batching

> **Original name = `交接-20261015-语句现代化三批与可空族手清与推送通道.md`** (renamed on 2026-10-16 per living-document naming rule: filename date = last edit).

**Status one-liner**: `test-all` 11/11 all green · Deliverable `1.7/Assemblies/PioneerFrameworkLite.dll` = `6875730EFD0A7842…` (reflection cleanup batch 10 + render batching batch 11 incl. two fixes) · **Game dir deployed** (2026-10-16, = same hash) · **★ Modernization Master Plan N0–N5 mainline wrapped up (2026-10-16, 6 tail items logged: Master Plan "Modernization Wrap-Up" section)** · **Pushed `3448549`** (this batch 23 files: reflection cleanup batch 10 + render batching + one-click acceptance self-check + modernization wrap-up entry; previous push `1c6618a`).

---

## §0 Live Snapshot

| Item | Value |
|---|---|
| Build warnings (Debug unique count) | **136** (**−93.2%** from N1 baseline 2006; remainder is all nullable family CS86xx) |
| Deliverable hash | `6875730EFD0A7842…` (batch 11: render batching + icon UV/startup NRE two fixes) · `6ED8D38E95F3D991…` (batching v1) · `9FC5265DD145C962…` (batch 10: reflection cleanup finish) · `8A7169AB9225B87B…` (after A-14 layer swap moved to XML patch) · `558DCE72DA69DE69…` (after mechanism-registry self-check + copy sync) · `84192A76346B99D2…` (mechanism-registry self-check v1) · `BB703E22A6A320DF…` (after behavior migration batch 7; earlier `D86249AE10CE3407…` (batch 6) · `A7C116DE194ADCF1…` (batch 5) · `DCA8F628F86F3E7D…` (batch 4) · `402B0C4957A1FECE…` (batch 3) · `ADBD0673052BF633…` (batch 2+A-16) · `5B2833F498CD5CF6…` (A-12②) · `D0DD3CFD2ECB114A…` (batch 1) · `A9FB1CA65C0C18B7…` (patch audit) · `B1CCF40D9F1702BA…` (debug window retired) · `D86553A0319E7221…` (manual cleanup stop 8) · `295CFBD52BB0A2EE…` · `216407FC…` (RK4-50) — see §5-1 for basis) |
| Remote | `origin` = `git@github.com:Polizard/PioneerFrameworkLite.git` (**SSH, no VPN needed**) |
| Latest push | `3448549` (23 files: +1005/−200; incl. rename R068) · previous `1c6618a` (68 files) |
| Uncommitted | **None** (this batch committed as `3448549`; outside repo only root planning drafts/era MDs/root DesignNotes/`_tmp_*` and other designated untracked items remain) |
| Pending in-game | **Render batching verified (user confirmed "normal now" on 2026-10-16 = icon restored + no startup NRE)**; optional remaining: category column readout comparison (§5-12) · **mechanism-registry self-check 31 items to rerun** (adds "execution order −50 self-proof"); **A-13b background camera (with-map formation map: background turns with deck, skybox doesn't float) is this batch's #1 eyeball item** + world view bottom-right button position · "View Celestial Body" Gizmo · terrain immediate refresh after switching celestial view; still owed: batch 3–7 manual items (relief/VFX/tangent/sky toggle/follow/overlay/build chain) + bake line self-check readout |

---

## §1 What Was Done This Round (2026-10-15)

### 1.1 Statement/Algorithm Modernization Batch A (target-typed new · collection expressions) — tool `tools/CodeModernizer/`
- **IDE0090 target-typed new 474 sites** (two passes: 453 + 21 after tool fix) · **IDE0300 collection expressions 98 sites** (44 + 54 bare initializers) · **IDE0301 `Array.Empty→[]` 12 sites**.
- Prerequisite: `Source/Directory.Build.props` added `EnforceCodeStyleInBuild=true` + `.editorconfig` temporarily elevated IDE0090/0300/0301/0305/0063 to warning (**this block must be placed before the ThirdParty section** — later section overrides earlier section, learned the hard way).
- **Six tool disciplines** (each paid for by a live incident): ① diagnostic span must sit on the `new` keyword (offset ≤64) before accepting a node; ② `new[]` (ImplicitArrayCreation) **branches by rule** (IDE0090 skips / IDE0300 targets it); ③ with initializer write **`new() { … }`** (writing `new { … }` = anonymous type ✗); ④ multi-line initializers **only Trim leading** (`]` must not stick onto trailing comments); ⑤ fallback matching **must be CollectionLike** (object initializers must not convert to `[…]`); ⑥ **bare initializer** `Type[] X = {…}` replaces the Initializer node directly.
- **Remaining 34 lines logged item by item**: 18 of IDE0305 (`ToList/ToArray → [.. x]` rejected · same family as "don't touch LINQ") · 3 of IDE0301 (`System.Array.Empty` fully qualified) · 4 of IDE0090 (span unresolved) · 3 of IDE0063 (would alter semantics, untouched).
- **Closing**: IDE rules lowered back to `suggestion` (build count returned to "nullable family only").

### 1.2 Batch B Control Flow Expressionization — tool `tools/SwitchModernizer/`
- 41 `switch` statements classified: value-producing 24 · same-variable 2 · field-dispatch 15.
- **16 converted to switch expressions** (2 manual + 14 tool): only accepts "switch = sole statement in method body + single return per section"; multi-label merged `A or B =>`, `when` guard preserved verbatim, when no default **conservative fallback** `_ => throw InvalidOperationException("unreachable")`; values sliced from original text (incl. Chinese, not retyped).
- Skipped and logged: 17 non-sole-statement + 4 accessors + 4 non-single-return.

### 1.3 Batch C `#region` Consolidation
- 38 folding directives → in-house `// ── 标题 ──` comment lines (`#endregion` deleted directly; `tools/_tmp_region_sweep.py`); **24 on ported surface untouched** (upstream fidelity). Zero semantics.

### 1.4 Batch D Repositioning (**measurements overturned premise**)
- `static readonly Dictionary/HashSet` 23 sites are **almost all mutable caches/counters** (`cache`/`aggLast`/`baked`…) ⇒ `Frozen*` does not apply. Only 2 real candidates left (`ComponentRegistry.factories`, `ParamEditor.ParamTable` family) ⇒ demoted and merged into nullable manual cleanup tail. **Lesson (3rd of same family)**: grep counts are "mechanism descriptions"; before acting, judge "purpose/frequency" again.

### 1.5 Batch E: BurnArc
- **Taylor V2 re-review ⇒ ⛔ rejected**: the rumored "6.6×" was against old RK4-400; production has long been RK4-100 ⇒ true ratio ≈1.8× (V2-100 27.5 µs vs RK4-100 49.4 µs, net48 baseline). **At equivalent cost (V2-100 ≈ RK4-58 steps), RK4-50's Δe is ~2×10⁵× smaller** (root cause: V2 omitted the second-order term of thrust direction change in jerk). Prototype (incl. supplemental 50-step bench) archived to `_backups/20260930-2305-temp-rk4-vs-taylor-measurement/`.
- **RK4 100 → 50 landed** (user ruling 2026-10-15): net10 measured RK4-50 Δe **1.43e-13 = discrimination margin 1.2e-10** (long-burn LEO) / 9.9e-16 (Moon); phase argmin identical across 400/200/100/50 tiers for all 7 geometries (`BurnArcPhaseChoiceTests` hard criterion green in gate ✓); cost cut in half again. **Note: this is the only batch that actually changed the deliverable hash** (numeric output did change), contrasting with A/B/C's "pure syntax sugar, hash unchanged".

### 1.6 Nullable Family Manual Cleanup (biggest win)
- **2006 → 156 (−92.2%)**, 0 compile errors throughout, passed gate every round. Composition: **7 mechanical batches** (tool `tools/NullableFixer/` 8 modes: cs8603/8618/8625/8625f/8600/8604/8601/8619) **+ 7 manual cleanup stops + mechanical fixpoint** (`tools/_tmp_nullable_fixpoint.py`: build→run all modes→rebuild, continue only on 0 errors).
- **Methodology (finalized)**: reducing the count relies on **"finding contracts that should have been relaxed all along"** — if implementation tolerates null, relax the parameter (`GetBySpacecraftId`); if a field is cleared to null, mark `T?` (`design`/`builtRocket`/state properties); if lookup returns null, use `T?` (`GetEntityById/GetGroupById`); **changing a contract for real requires paired updates on consumers**, otherwise count rebounds first (verified: the lookup cut +3 was clawed back by call-site guards).
- **Two hard facts**: ① **`= null!` cannot be used on struct fields** (CS1519; batch 1 house rule applies only to class); ② non-null fields on Scribe DTOs (struct) **rejected** (only `default(T)` is null; load path always populates).
- **Two self-inflicted wounds of the same family**: inserting comment inline in "argument list" (ate closing paren, CS1026) and inside "expression-bodied method line" (ate `=>`, CS1002) ⇒ **hard discipline: `//` comments may only occupy a full line, or appear after a statement has completely ended**.

### 1.7 Push Channel (★ GFW Countermeasure)
- Verified: **GFW only blocks `github.com:443`; SSH channel is open** (`github.com:22` and `ssh.github.com:443` both reachable). Generated and registered ed25519 (`~/.ssh/id_ed25519`, no passphrase; fingerprint `SHA256:tzK4/8x91MZyQ5TJ1Of/m1TyoN52rvpKQraSLjQdq8Y`; GitHub name `pfl-lite-push`) ⇒ **`origin` switched to SSH, pushing no longer needs VPN** (if 22 ever gets blocked: add `Host github.com` / `Port 443` in `~/.ssh/config` for the official fallback).
- **Pushed**: `be3a838「1.7版本现代化」` (per commit boundary: root planning drafts / `DesignNotes/` (root) / `_backups/` / `1.6·Docs-1.7` / `Source/TopologyLab*` / `tools/_tmp_*` / `__pycache__` were **not committed** ✓).

---

## §2 Backlog & Landings (by Priority)

1. **Nullable remainder 156 → 136** (2026-10-15 second session cleared 21 sites: `Window_SpaceBattleView3D` caller side 5 + `SpaceGameComp` all remaining clusters + `burnEnabledNetworks` one-cut five-kill ⇒ unique sites 132→111; details see Master Plan "manual cleanup stop 8" and §5-6):
   - **Post-fix remainder distribution (unique sites, fragmented)**: DebugShipSpawner 8 · RuntimePlanetLayerService 7 · ManeuverPlanner 6 · BoardingManager 6 · PFViewOutlineAssetBundleProvider 5 · RocketLaunchController 4 · Render.cs 4 · PFViewMaskOutlineRenderer 4 · CombatManager 4 · CompMapDesignator 4 …
   - **New instrument fact**: build log **reports same warning kind on local variables only once** (two examples) ⇒ site count = lower bound; after fixing one, must rebuild to see the next layer.
   - Mechanical side **has hit fixpoint** (tool gives no more) ⇒ remainder is all semantic judgment of "whether consumer assumptions hold".
2. **Batch E tail**: bake dirty-region rebake · locality downgrade (each its own task).
3. **Single in-game run** (batch together): bake line self-check (coverage 92.6% etc.) + neutral regression for all "no-IL-change" edits this session + if doing BoxBlur horizontal transpose (needs 8×8 transpose machinery, deferred).
4. **Backfill N0 toolchain tail commit (7 files + this handoff doc)** — **verified: without it, "fresh clone / CI cannot build" (§5-3)**, recommended first.
5. **Open ledger**: `tools/Namend`'s cs8625f only "sees" 17/55 sites (tool matching gap, logged for fix) · P2-e outline rewrite (needs in-game verification).

---

## §3 Red Lines & New Disciplines (This Round)

- **Float reduction order/criteria must not be softened** (old red line, unchanged) · test scenarios must not be softened.
- **`//` comments may only occupy a full line** (paid for by two CS1026/CS1002 self-inflicted wounds).
- **All source-writing tools must preserve original BOM** (hit 3 times this session).
- **Do not write backslashes in heredocs** (Windows paths/regex escapes get eaten, hit >10 times) ⇒ always write scripts with the editor.
- **`= null!` applies to class only** (CS1519 on struct fields).
- **Sampling bench discipline**: warmup 350ms + same-round interleaved A/B + report spread (this machine drifts ±30–45%, cross-round absolute numbers are not comparable).
- **Six tool disciplines** see §1.1 (also documented line-by-line in `tools/CodeModernizer/` comments).

---

## §4 Key Paths & Commands

| Item | Location |
|---|---|
| Master Plan (incl. all ledgers/rejected items) | `docs/plans/Project-Modernization-MasterPlan-20261013.md` |
| Math Core Plan (M0–M5 ledger) | `docs/plans/MathCore-NET10-Optimization-Plan-20261013.md` |
| Baseline Bench | `Source/PioneerFramework.Bench/` (`dotnet run -c Release`; **must be Release**) |
| Nullable Tool | `tools/NullableFixer/` (8 modes; `--dry-run` supported) + `tools/_tmp_nullable_fixpoint.py` |
| Statement Modernization Tools | `tools/CodeModernizer/` + `tools/SwitchModernizer/` |
| Gate | `powershell -File tools/test-all.ps1` (11 steps: build/344/238/6248/determinism/frozen guard…) |
| Frozen 1.6 Guard | `tools/check-frozen-1.6.ps1` (hash `3C9B3812528C4445…`) |
| In-Game Acceptance | Dev mode → Debug menu → [PFL Test] → One-click acceptance (5 scenarios) |

---

## §5 Verification Addendum (2026-10-15 Second Session · Measured Evidence)

1. **Deliverable hash basis correction**: `216407FC3D5D8D93…` originally recorded in §0 was the reading at the RK4-50 moment. Measured `tools/check-committed-dll.ps1` (green): committed artifact (= workspace = inside `be3a838`) = **`295CFBD52BB0A2EE…`**, and **byte-for-byte identical** to "fresh Release build with SDK 10.0.401 (= CI pinned version)" ⇒ deliverable itself is healthy; byte changes came from subsequent nullable manual cleanup (metadata signature edits), as expected. (Same values on Master Plan lines 220/222 are historical readings at their respective moments, left untouched per "log the hash at each batch" convention.) **Refreshed again in second session = `D86553A0319E7221…` (manual cleanup stop 8, see §5-6); after debug window retirement = `B1CCF40D9F1702BA…` (§5-7); after patch audit = `A9FB1CA65C0C18B7…` (§5-8); after reflection cleanup batch 1 = `D0DD3CFD2ECB114A…`, batch 2 (incl. A-16 addendum) = `ADBD0673052BF633…`, behavior migration batch 3 = `402B0C4957A1FECE…`, batch 4 = `DCA8F628F86F3E7D…`, batch 5 = `A7C116DE194ADCF1…`, batch 6 = `D86249AE10CE3407…`, batch 7 = `BB703E22A6A320DF…` (§5-9 execution log).**
2. **Uncommitted surface reality (correcting "2" in §2.4)**: measured **7 files** + this handoff doc:
   `global.json` (8.0.100→10.0.401) · `tools/test-all.ps1` · `tools/Deploy-LiteToGame.ps1` · `tools/check-committed-dll.ps1` (1.6/→1.7/) · `tools/check-def-fields.ps1` (1.6+1.7 dual scan) · `tools/rebuild-dll.ps1` (→1.7/) · `tools/validate_config.py` (versioned).
   Plus deletions of 5 root MDs uncommitted (moved to `docs/archive/1.6/` — that directory is untracked per boundary ⇒ pending: commit deletion = drop from repo, or restore). **✅ 2026-10-16: all of the above committed and pushed with `1c6618a`** (incl. the 5 root MD deletions — disk copies exist in `docs/archive/1.6/` and in git history, recoverable anytime).
3. **⚠ Measured risk: fresh clone of `be3a838` cannot build**. `global.json` in the commit is still 8.0.100 + `rollForward: disable`, while the tree is `net10.0` ⇒ HEAD worktree measured: `dotnet --version` = 8.0.100, `dotnet build` = **NETSDK1045** (reproduced locally). CI only installs 10.0.401 ⇒ either "8.0.100 not found" or "same NETSDK1045" must hit ⇒ **CI on `be3a838` is guaranteed red** (no gh locally, cannot view panel directly). **✅ Fixed (2026-10-16): 7 files committed with `1c6618a`; subsequently tested in a **clean worktree** at HEAD — `dotnet --version` = **10.0.401** · Release build **0 errors** · build artifact **byte-for-byte identical** to committed deliverable (`bb703e22…`) ⇒ defect closed.**
4. **Deployed package vs repo**: `diff -rq` measured — game `1.7/` vs repo `1.7/` **differs only in DLL** (game = `9C81E9BF…`, 10-14 00:56; Defs/Shaders/Textures/About/LoadFolders all identical) ⇒ next deploy only needs to recopy the DLL. All differences since then are in the DLL: RK4-50 (only numeric change) + math core M1/M3 landed (bit-identical, performance-oriented: bake 3 cores ≈3× · readback −72 MB · parallel floor 16 µs) + equivalence/annotation batches (N2①/N2③/nullable/3 statement batches).
5. **P2-e outline: confirmed not rewritten** (`PFViewMaskOutlineRenderer.cs` still goes through CommandBuffer, 1.7 side CB ≈ completely empty; `1.7/Shaders/` only has PFLit). Mechanism finalized (queue-drawn mask + `Graphics.Blit` + `Shader.SetGlobal*`), must verify in-game after change.
6. **Second session work (nullable manual cleanup stop, 2026-10-15)**: `Window_SpaceBattleView3D` caller side 5 + `SpaceGameComp` remaining clusters (event `GroupDestroyed`→`?` · `GetMapComponent<T>`→`T?` · `mainAxisShip!` justification · `slices`/`okSrc` narrowing · 3 `Estimate` call args `src!` justification) + `burnEnabledNetworks` contract one-cut five-kill (paired relaxation of 3 `enabled` params in `SpaceMapComp`, `LinkEntityToMap`'s `map` and `Spawn*ForTest` params → `Map?`) ⇒ **unique sites 132→111, MSBuild total 157→136, 0 errors, 0 newly exposed**; gate 11/11 green; **deliverable refreshed = `D86553A0319E7221…`** (annotation/metadata-level change, behavior equivalent). **Source edits uncommitted** (pending your decision together with §5-2 batch).
7. **`Window_SpaceBattleView3D` fully retired (2026-10-15, user ruling)**: all 25 call sites cleared (`DebugShipSpawner` 22 · `BoardingTestScenarios.FinishDeploy` · `Window_LaunchTest` (also deleted `OpenViewerFor` method and its 2 call sites) · `SpaceGroupVisualManager` panel button — "Follow" promoted to left slot); file moved to `Source/Deprecated/` (README ledger updated, **zero production callers** criterion met; via `git mv`). The `openView` param on four scenario entry points renamed **`announce`** (now only controls deployment message; the one on `SpawnEquatorHoverTest` had no use and was deleted); copy/comments like "3D视角已打开" cleaned in sync. **0 errors, warning surface unchanged (136 / 111 unique sites — file was not in warnings), gate 11/11 all green, deliverable refreshed `B1CCF40D9F1702BA…`**. Byproduct: 1.7 plan P2-d "debug window 13 `Standard` sites" and P2 ledger #4 "BlendMode literal" **obsoleted accordingly** (plan doc annotated 2026-10-15); whole-repo production `Shader.Find("Standard")` now only remains in `PFView/MainTabWindow_PFView.Render.cs` as one **intentional fallback** (when PFLit registration fails). **Source edits uncommitted**.
8. **Patch audit (2026-10-15, non-rendering line; = 1.7 plan §5 risk table #4 backlog, closed)**: **46** patch install sites (attribute 22 · manual `harmony.Patch` 24, incl. 2 Transpilers) checked one by one against 1.7 decompiled baseline for signatures and bindings — **zero missing, zero binding mismatches** (`TerrainGrid/RoofGrid` private `map` field still exists, GenDate overload disambiguation correct, `Skyfaller.GetDrawPositionAndRotation` `ref`/`out` difference accepted by Harmony, `WorldDrawLayerBase.Render` parameterless and neither sky layer overrides it). **Caught and fixed one real defect**: `Transpiler_MaxAltitude_Update`'s guard only recognized the 1.6 shape (`ldc.r4 5f`), whereas in 1.7 `MinAltitude` became a **static property** (`call get_MinAltitude`) ⇒ **silent no-op** on 1.7 (symptom: zooming out to high altitude amplified world drag rotation speed ~43×). Fix = recognize both shapes; guard predicate extracted into pure function **`PatchIlGuards`** (single source of truth; because `SpaceGroupVisualManager`'s static ctor requires Unity, headless cannot test it directly — another instance of the "gate blind spot" lesson) + **5 regression tests** `PatchGuardRegressionTests` (1.7/1.6 shapes must match, unrelated must not, Clamp and comparison states); OnGUI doc corrected in sync (planet layer switch threshold `num2 > 1100f` **intentionally** kept vanilla — 1.6 didn't replace it either). Coverage note (audit conclusion, not defect): `Thing.SpawnSetup/DeSpawn` has 78/32 subclass overrides that bypass the base patch; rocket Skyfallers use `DropPodIncoming`/`FlyShipLeaving`, neither overrides ⇒ tangent patch active. **0 errors, warning surface unchanged (136/111), test bucket 238→243 all green, gate 11/11, deliverable refreshed `A9FB1CA65C0C18B7…`** (source edits uncommitted).

9. **Reflection & patch replacement assessment (2026-10-15; user directive "avoid reflection whenever possible (incl. Harmony)" — **assessment only this round, no code changes**, conclusions archived for later work)**:
   Inventory: Harmony install sites 46 · direct vanilla private member accesses 4 groups (`CelestialBodyLayerManager.planetLayers` · `RuntimePlanetLayerService` 4 fields · `MapArchiveManager` Scribe privates · `CalendarAndSunPatch` private curves) · repo self-reflection 6 sites. Checked each against 1.7 baseline for "whether a non-reflection path exists", three categories:

   **A. Replaceable (Def/extension point or public API; mechanism sources all verified against 1.7 baseline)**
   1. `Map.FinalizeInit` patch (injecting two MapComponents) ⇒ **delete entirely, no replacement needed**: `Map.FillComponents()` (`Verse/Map.cs:674-683`) auto-instantiates all non-abstract `MapComponent` subclasses (ctor `(Map)`), runs on both new game and load. ⚠ Do not inherit `CustomMapComponent` (gets skipped).
   2. World map overlay (`WorldRenderer.DrawWorldLayers` postfix) ⇒ def path: `GlobalWorldDrawLayerDef.worldDrawLayer` / `PlanetLayerDef.worldDrawLayers` (Type field, `Activator` instantiation); `Render()` public virtual, `RenderLayer` protected virtual can lift above terrain (precedent `GlobalDrawLayer_Sun`). ⚠ Global layers precede planet layers; attaching to vanilla layers requires XML patch.
   3. `PlanetLayer.Visible/Raycastable` two getter patches ⇒ `PlanetLayerDef.layerType` (`WorldGrid.cs:327` instantiation; vanilla precedent `SurfaceLayer`) + subclass override (both virtual).
   4. World view toggle button (half of `WorldInterfaceOnGUI` prefix) ⇒ `MainButtonDef.workerClass` (Type) + `MainButtonWorker` subclass (precedent `MainButtonWorker_ToggleWorld`). ⚠ Click-select/info-panel half has no def path (WorldInterface is all hardcoded) ⇒ **partially replaceable**.
   5. `CompLaunchable.CompGetGizmosExtra` patch (suppressing vanilla launch Gizmo on our rockets) ⇒ swap `comps` on our defs to our own `CompProperties_Launchable` (compClass = our `CompLaunchable` subclass overriding `CompGetGizmosExtra`; keeping same `IsManagedRocket` runtime check = 1:1) — pure XML.
   6. Three PlaceWorker patches (`PlaceWorker_FuelingPort.DrawGhost` · `PlaceWorker_NeedsFuelingPort.{DrawGhost,AllowsPlacing}` · base `PlaceWorker.DrawGhost` NotUnderRoof guard) ⇒ own PlaceWorker subclasses (all public virtual; `BuildableDef.placeWorkers` is `List<Type>`) + change `placeWorkers` only on our defs (launchpad/rocket CV/return capsule). Verified the patch predicates **already only alter our defs' outcomes** (`IsRocket`/`IsReturnedBooster`/`IsAssemblyPad` guards) ⇒ semantics move 1:1 into subclasses.
   7. `SkyfallerRocketTangentPatch` (tangent rotation) ⇒ own `DropPodIncoming`/`FlyShipLeaving` subclasses + `<thingClass>` on our defs (`ThingDef.thingClass` is a Type field; classes unsealed, method protected virtual; vanilla has no `typeof()==` hard checks) ⇒ **also eliminates the `TargetMethod()` reflection**. Our rocket def status: Leaving=`FlyShipLeaving`, Incoming=`DropPodIncoming` (inherited via ParentName).
   8. Five relief dirty-flag patches (`TerrainGrid.SetTerrain/RemoveTopLayer` · `RoofGrid.SetRoof` · `Thing.SpawnSetup/DeSpawn`) ⇒ **`MapEvents` events** (`map.events.TerrainChanged/RoofChanged/ThingSpawned/ThingDespawned`, vanilla precedent `PathFinderMapData`) + own MapComponent subscription (can share component with A-1). ⚠ Payload is only cell/thing (reread or invalidate directly); two vanilla paths bypass events (`RemoveGravshipTerrainUnsafe` / `RemoveRoofUnsafe`); load does not fire them (rebuild in `FinalizeInit`); high-frequency callback, handler must be cheap.
   9. `CelestialBodyLayerManager` `planetLayers` private field ×5 (**all read-only**) ⇒ `WorldGrid.PlanetLayers` public `IReadOnlyDictionary` (`WorldGrid.cs:97`).
   10. `RuntimePlanetLayerService`'s `zoomInToLayer`/`zoomOutToLayer` ⇒ **public fields in 1.7** (`PlanetLayer.cs:1544/1547`) ⇒ both `AccessTools.Field` calls can be deleted directly. `worldGenSteps`/`worldTabs` remain private with no setter (dynamic def creation must keep reflection; static path is already in XML — `PlanetLayers_Celestial.xml` does this).
   11. `BuildIdentity` / `PFViewToonShader` / `AssetBundleProvider`'s `Assembly.GetExecutingAssembly()` ⇒ `typeof(X).Assembly` equivalent (low priority).
   12. Debug switch reflection (`DebugTabMenu_PFL.cs:472` · `PflTestKit.cs:452`) ⇒ strongly-typed switch table (getter/setter delegates) can replace (dev surface, low priority).
   13. **Three world-camera sites re-checked (2026-10-15 second check, user asked "we switched engines, do we still have to use mono?") ⇒ intra-frame order verified, **two-and-a-half sites replaceable****:
       - **Window (sourced)**: `WorldCameraDriver.Update` (order −103)→(`Root_Play`/`Game.UpdatePlay`/`World.WorldUpdate` — where `DrawWorldLayers` only submits draw commands, no camera math)→ **`UnityWorld.PostUpdate` event** (`UnityWorld.cs:721`)→ LateUpdate → `Camera.DispatchPreCullForScreenCameras` (`onPreCull`, `Camera.cs:631` **public static**)→ **`FrameRenderer.CaptureFrame`** (feature 1 = `WorldRenderFeature` **freezes** world camera view here; feature 2 = `MapRenderFeature` handles map background `PreserveSceneColor`)→ IMGUI repaint (**Note: post-capture OnGUI repositions the camera again — but after this frame's capture, doesn't steal this frame**).
       - ⇒ **Write `Find.WorldCamera.transform.position/rotation` inside the window "after vanilla Update, before world capture"**; any of four entry points: `UnityWorld.PostUpdate` event / coroutine `yield return null` / own `MonoBehaviour` (`UnityWorld.RegisterExecutionOrder(Type, int)` public, order > −103) / `Camera.onPreCull`.
       - **① Background camera takeover** (`ShipMapBackgroundCamera` 2 sites) ⇒ **replaceable** (write transform every frame in same window). ⚠ Open evaluation item: vanilla code reading camera pose during `World.WorldUpdate` (`WorldDrawLayerBase.cs:100`, `ExpandableWorldObjectsUtility.cs:246`) will see our write from **previous frame** — need to evaluate if our drawing is affected.
       - **② Camera follow** (1 site) ⇒ **replaceable** (same window; or write public `sphereRotation`+`altitude` and let vanilla compute, but vanilla altitude easing pulls back 40% per step toward private `desiredAltitude` ⇒ exactness requires rewriting every frame).
       - **③a farClip** (`Awake` postfix) ⇒ **replaceable**: `Find.WorldCamera.farClipPlane` has a public setter, sole other writer in whole tree is 7500f at creation ⇒ once (or lazy-set per frame) suffices, no patch needed.
       - **③b 1100f literal** ⇒ **irreplaceable** (see §B); **but the requirement "zoom out to view high orbit" can be met by our own framing** (write `altitude`/`sphereRotation`/transform in post-Update window, bypassing `desiredAltitude` clamp) ⇒ **design-level replacement** (stop touching vanilla cap), pending ruling.
       - **★★ New finding (also useful for rendering line)**: Waylith has a **public render feature registration API** — `EngineApplication.Instance.FrameRenderer.{AddFeature, InsertFeature, RemoveFeature}` + `IRenderFeature` (built-in precedent `CameraCaptureFeature` registered at `Bootstrap.cs:282-284`); **`InsertFeature(0/1, …)` can run before `WorldRenderFeature.CaptureFrame`** (can alter pose and draw commands) ⇒ **more "native" hook than Harmony** (fits D5 "Waylith native first"), zero patches.
       - Re-check also confirmed: world camera transform has **only `WorldCameraDriver` as a per-frame writer across the whole tree**, rendering phase only reads (our "write afterward" won't fight a second writer). **Note**: `MonoBehaviour` in 1.7 is a UnityStubs compat class (pumped per frame by `UnityWorld.InvokeMessagesForActiveBehaviours`); "switching to CoreCLR" does not automatically create extension points — these refactors rely on **public engine callbacks**, independent of runtime language.
   14. **Sky suppression ⇒ replaceable (zero patches, preserves runtime toggle)**: `WorldDrawLayerBase.Visible` is **public virtual (get-only)**, and both `DrawWorldLayers`'s foreach (`WorldRenderer.cs:222`) and `Render()` itself (`WorldDrawLayerBase.cs:183`) **check it** ⇒ the only blocker was "can't change `Visible` on vanilla instances". **Right fix**: at mod startup replace the two vanilla `GlobalWorldDrawLayerDef.worldDrawLayer` (**public mutable Type field**) with our subclasses (`PF_GlobalDrawLayer_SunProxy : GlobalDrawLayer_Sun`, overriding only `Visible => !ReplaceEnabled && base.Visible`) — every layer build (new world gen `GameSetupStep_Grids.cs:27` / every load `WorldGrid.ExposeData`→`CreateRequiredLayers`) instantiates our subclass, reading live option every frame ⇒ **instant toggle, no patch**. Neither vanilla layer overrides `Visible`, nor are there type checks elsewhere (`GetGlobalLayer<T>` uses `as T`) ⇒ subclass safe. Alternative: `Find.WorldGrid.GlobalLayers` at runtime is `List<WorldDrawLayerBase>` (`readonly` only blocks replacing the reference) ⇒ list surgery (must redo after each world init).
   15. **`Frame.CompleteConstruction` / `Blueprint_Build.MakeSolidThing` two patches ⇒ both replaceable ("non-virtual" is not a blocker)**:
       - `MakeSolidThing` ⇒ own `PF_Blueprint_Rocket : Blueprint_Build` override (`MakeSolidThing` is an abstract chain on `Blueprint`, override open) + `<building><blueprintClass>` on our defs (`BuildingProperties.blueprintClass` is a public XML field) ⇒ copy spec into frame. **Pulling from the frame side is infeasible** (blueprint already destroyed at `Blueprint_Build.cs:84`, frame only spawns at :90 — fact from ref block) — "non-virtual" only blocks the wrong path.
       - `CompleteConstruction` ⇒ move "notify assembly pad complete" to **rocket's own comp `PostSpawnSetup`** (add one to our two rocket defs' comps; guard `State == Building && BuiltRocket == null && design.rocketDefName == def.defName`); frame position = rocket position (`Frame.cs:347` spawns on same cell) ⇒ trigger window equivalent to current.
   16. **`MapArchiveManager` "Scribe privates" ⇒ premise overturned: those members are all public!** Verified on 1.7 baseline: `Scribe.saver`/`Scribe.loader` are **public static fields** (not readonly), `ScribeLoader.curXmlParent` and `Scribe.mode` are both **public**; `ScribeSaver`/`ScribeLoader` are also public classes with public methods (`InitSaving/FinalizeSaving/EnterNode/ExitNode/DebugOutputFor`…); vanilla drives them directly (`SafeSaver.cs:121`, `LoadedModManager.cs:692`). ⇒ Those three `FieldInfo` + `SetValue/GetValue` are **over-reflection** (code comment "这是 Scribe 系统唯一的扩展入口" is wrong) ⇒ **change to direct member access** (zero semantic change, pure win). **Note: `Scribe.Save/Load` do not exist in 1.7** (only `EnterNode/ExitNode/ForceStop` + the three public static fields) — the right way is driving those two public instances.
   17. **MJ "plugin scan" (`Operation.cs`'s `AppDomain.GetAssemblies()`) ⇒ replaceable (low priority)**: all 12 `Operation` subclasses **are in this assembly** (`Base/Orbital/Operation*.cs`) ⇒ "discover unknown assemblies" has **no real use** in this product (we aren't a plugin host) ⇒ switch to hand-maintained registry (`static readonly Type[]`, compile-time checked, add a maneuver = add a line). Keeping scan = product decision (whether to allow 3rd-party extensions later), not technical necessity.
   18. **Calendar/Sun group "reflection reduction" and boundaries (2026-10-15 3rd check)**:
       - **① One private delegate reflection can be deleted**: `CurCelestialSunGlow_Prefix` currently uses `Delegate.CreateDelegate` to reflect private `CelestialSunGlowPercent`; 1.7 has **public** entry `GenCelestial.CelestialSunGlow(Map map, int ticksAbs)` (internally `CelestialSunGlowPercent(longLat.y, DayOfYear(ticksAbs,0), DayPercent(ticksAbs,0))` — isomorphic to our hand-copied formula) ⇒ **directly use public API injecting our ticks**, deleting that `Func<float,int,float,float>` delegate and `AccessTools.Method`.
       - **② Per-frame reflection must be cached** (= high-priority minor item): `CurSunPositionInWorldSpace_Prefix`'s `SunLatCurveField.GetValue(null)` **reflects on every call** (world map every frame); its value is semantically constant (`Evaluate(0f)` ≡ `0.2f`, SimpleCurve clamps out-of-range to first point) ⇒ at least cache as `static` (or hardcode 0.2f + comment, accepting "drift if vanilla changes curve").
       - **③ Coverage gap (logged, not fixed here)**: `GenDate.DaysPassed/DaysPassedFloat/TwelfthsPassed/YearsPassed` and `IncidentWorker_SeasonalFlooding` use **TicksGame** (not TicksAbs) ⇒ our param replacement **doesn't cover them** (vanilla itself mixes two clocks; `DateNotifier` seasonal letter even gates on `DaysPassed>5`).
       - **④ Rejected: no "single-point replacement"**. Mechanically "patching just `TickManager.TicksAbs` + `GenTicks.TicksAbs` covers all 8 GenDate methods", but TicksAbs is also consumed by **40+ non-calendar uses** (caravan ETA, quest expiry, rot, temperature archive, `Tale.date`…) ⇒ altering it = altering whole-game time base, blast radius unacceptable ⇒ **keep 8 targeted replacements**. (Also: `PlaySettings.usePlanetDayNightSystem` is only a player toggle for world-map sunlight shading, unrelated to day length, unusable as a channel.)
   19. **"Hide vanilla calendar and write our own" — can it eliminate this patch group? ⇒ No (2026-10-15 ruling, user proposal)**: of the 11 sites, **only `DateReadoutStringAt` (`DayOfTwelfth` nearly exclusive) is UI-only**; the other 9 serve **game systems** — diurnal temp swing (`GenTemperature.OffsetFromSunCycle`) · sun/shadow light vector & sky shader (`SkyManager.DayPercent`) · plant growth (`MapPlantGrowthRateCalculator`) · age/birthday (`Pawn_AgeTracker`) · night-owl thought/party/wedding/skill learning · seasonal letters & events (`DateNotifier`) · **world path winter slowdown** (`WorldPathGrid.DayOfYearAt0Long`) · music · weather/aurora/stargazing. ⇒ **Calendar in RimWorld is a "time base", not a UI feature**; patches replace *time parameters*, all systems read time from this same static set; hiding the vanilla date panel doesn't affect them. Two more points: `DateReadout` **has no built-in visibility toggle** ("hiding" itself needs a patch or occlusion), and it reads `Find.TickManager.TicksAbs` directly. ⇒ Real savings = **cut requirements** (only if product decides surface colonies ignore seasons/farming/birthdays/temp swings can corresponding patches retire); "custom calendar" can be done for UI, but **saves zero reflection** — we already have our own clock (`TimeScaleManager.GetDisplayTicksAbs`), these 8 sites are literally "injecting our clock into vanilla systems" (leanest form; reflection reduction see A-18①②).
   20. **⭐ "True calendar change" actually has two paths (2026-10-15 3rd-check addendum; user pushed back "I don't believe there's no way" — previous item ruled too absolutely)**: after reading all of `TimeScaleManager`, confirmed time model = **`1 real tick ≡ 1 game second` (Normal tier identity)**; tiers only scale "game seconds per tick" (Combat 1/60 · Normal 1 · Fast 8) ⇒ **the 8 GenDate patches are identity transforms in Normal tier, only producing non-trivial values in Combat/Fast**; i.e., "calendar to change" = semantics of those two tiers. Two non-patch routes:
       - **Route ① Tier = true game speed (tick rate)**: 1 tick always = 1 game second ⇒ vanilla calendar automatically correct, **all 8 GenDate patches + `GetDisplayTicksAbs` calendar injection retire**; physics precision via **intra-tick sub-stepping** (existing `SubSteps` mechanism) — math done: Combat 30 substeps/s, Fast 240 substeps/s, **total work equivalent to current**. **Cost (product level)**: Combat tier = **entire game** 1/60 slow-mo (colony freezes too), Fast = entire game 8× (currently "only our sim changes speed, colony runs normally"). **Tech premise**: 1.7's `TickManager.TickRateMultiplier` is a **read-only computed property** (derived from `TimeSpeed` enum: 0/1/3/6/12/18/15/150/20000 — **no 1/60 and no 8**) ⇒ arbitrary rates still need **≤1 patch** (override rate value; fewer than 8, semantics = vanilla's own "game speed" concept). `DoSingleTick()` is public; we already mutate `CurTimeSpeed` (`Window_LaunchTest` precedent).
       - **Route ② (potentially zero patches) We drive ticks ourselves**: pin vanilla speed at `Paused` (⇒ `TickRateMultiplier=0`, vanilla stops ticking itself), our frame hook (`PostUpdate`/coroutine) calls `Find.TickManager.DoSingleTick()` at tier cadence ⇒ **1/60×~8× arbitrary rate (incl. <1) expressible with zero patches** ⇒ calendar likewise automatically correct. **Open issues**: vanilla UI shows "Paused", bottom vanilla speed buttons fight us (player clicking resumes self-driving) ⇒ need to "take over/disable vanilla speed controls" (another intercept or UI change) + audit every read of `TickManager.Paused` across the game.
       - **Both routes must still keep**: the 3 sun patches (Moon `dayLengthTicks=317900` ≠ 60000 — **vanilla has no concept of "day length"**; that group solves day length, not calendar).
       - **Shared premise**: globally unify "1 tick = 1 game second" (already true in Normal tier) ⇒ doing it touches tier consumers across 44 files (semantic migration of `PhysicsSpeedMultiplier`/`SubSteps`/`GetPhysicsTick`, mechanical but large); **pending ruling**.
       - **⛔ Both routes rejected (user ruling 2026-10-15)**: ① "accelerating ticks creates massive performance pressure" — Fast = entire game 8× tick, load hits colony side (our own physics 8× already exists; **extra** is the whole rest of the game); ② "driving ticks ourselves is way too big a change" — 44 files + take over vanilla speed UI + full-game `Paused` read audit. ⇒ **Marked "rejected", formally converged: current 8+3 targeted patches are the leanest form in vanilla** (vanilla's only native knob for "variable timescale" = `TimeSpeed`/tick rate, which is read-only + fixed tiers [no 1/60, no 8] ⇒ either change rate [perf/product cost] or change time readings [patches], **no third option**).
       - **⭐ Performance concern lands on two real wins (sun path, concretization of A-9/A-18, doable anytime)**: `CelestialBodyLayerManager.GetDayLengthForMap/GetDayLength` (`:67` etc.) **runs `AccessTools.Field(WorldGrid,"planetLayers") + GetValue` on every call**, yet they are **per-frame-level** inputs to `CurCelestialSunGlow_Prefix`/`GenLocalDate_DayPercent_Map_Prefix` ⇒ switch to public `WorldGrid.PlanetLayers` (= A-9); `CurSunPositionInWorldSpace_Prefix`'s curve `GetValue` is also per-call (= A-18②) ⇒ cache. Clearing both gives **zero reflection on sun path** and removes per-frame reflection overhead (A-18① private delegate replacement in same batch).

   **B. Irreplaceable (keep; reason per item)** (after 2026-10-15 3rd check, only these remain in B)
   - Calendar/Sun 11 prefixes (`GenDate`/`GenCelestial`/`GenLocalDate`): **necessary (verified on 3rd check)** — ① `GenDate`'s day/year lengths are **all `const`**, and method bodies use **hardcoded literals** (those constants have **zero references** outside GenDate.cs across the entire 1.7 baseline) ⇒ no writable field, no def/settings channel; ② 1.7 planet layers have **no** concept of rotation period/day length/solarDay/angularVelocity (zero hits repo-wide), sun math (`SunPositionUnmodified`/`CelestialSunGlowPercent`/`GetLightSourceInfo`) **never reads the layer**, only latitude + ticksAbs; ③ consumers of the 11 sites span the whole game (date UI, colony lighting & diurnal temp swing, plant growth, age/birthday, night-owl thought, music, seasonal events, aurora/glowpods, sky shader DayPercent, world path winter slowdown…) — **without replacement, "calendar/lighting follow wall clock"**, mismatching our sim time (decoupled from ticks = product premise). **Two reflection reductions + one coverage gap + one rejected idea, see A-18.**
   - `WorldCameraDriver`'s **MaxAltitude 1100f literal** (2 transpilers): **genuinely irreplaceable** — clamp is inside vanilla's `desiredAltitude` math, and `desiredAltitude` is private, unmodifiable externally; plus `AltitudePercent`/`CurrentZoom`/`WorldFeatures` thresholds saturate via `InverseLerp`. **(The other two in the same group were reclassified "replaceable", see A-13.)**
   - `FuelingPortUtility` ×3: **necessary (verified on 3rd check)** — vanilla fueling port model = def bool `hasFuelingPort` + **pure geometry** (port = `Position` + clockwise forward cell; lookup scans only **4 adjacent cells**, requires exact hit), whereas our pad is 7×7 with rocket at the **center cell** (offset (3,3)) ⇒ **no rotation can produce the center cell, unsolvable at def layer**. Consequences if unfixed: ① our rockets' vanilla fuel/launch chain breaks — `ConnectedToFuelingPort` false ⇒ `CanLaunch` rejected (**`RocketLaunchManager` gates on it**), `TryLaunch` doesn't deduct fuel, `INotifyLaunchableLaunch` doesn't fire ⇒ launch flame/booster recovery/`NotifyLaunched` don't run; ② **placement fails outright** (`PlaceWorker_NeedsFuelingPort.AllowsPlacing` returns "MustPlaceNearFuelingPort"); ③ deconstructing pad doesn't cancel loading (`Building.DeSpawn` calls (IntVec3,Rot4) overload — sole vanilla caller of patch #2). **Two side findings**: (a) patch #1 (Building overload) is partly "self-inflicted" — our two call sites (`MapComponent_LaunchBlastFX`, `RocketBoosterReturnUtility`) can switch to `pad.OccupiedRect().CenterCell`, vanilla only needs it for pod-launcher auto-blueprint and one ghost; (b) **patch #2's `Find.CurrentMap` is a real bug** (deconstructing pad on non-current map mis-resolves) ⇒ to fix (that overload has no Map param, fix needs design).
   - `MoonSurfaceMapGeneration`'s `AccessTools.Method`: Harmony target resolution (public static method) ⇒ minimal necessity inside Harmony path.
   - `WorldGrid`'s `RegisterPlanetLayer/CreateRequiredLayers/GetGizmos/ExposeData` 4 sites: hooks vanilla layer registration flow itself ⇒ **pending detailed judgment** (`GetGizmos` might be doable via MainButtonDef).
   - ~~⚠ High-priority minor item: `CalendarAndSunPatch.cs:194` calls `SunLatCurveField.GetValue(null)` every prefix invocation (one reflection per frame on world map)~~ ⇒ **✅ Fixed (2026-10-15 reflection cleanup batch 1; zero reflection on entire sun path, see execution log below)**.
   - ~~Sky suppression~~ / ~~`Frame.CompleteConstruction`~~ / ~~Scribe privates~~ / ~~MJ plugin scan~~ ⇒ **all reclassified "replaceable", see A-14…A-17** (flaws in original verdicts: missed `Visible` public gate / treated "non-virtual" as sole landing spot / didn't check visibility / didn't check whether subclasses are all in this assembly).

   **Suggested build order**: ① ~~A-1 + A-8 together (delete 6 patches at once)~~ **✅ Done (batch 3)**; ② ~~A-7 (eliminate tangent patch + `TargetMethod` reflection together)~~ **✅ Done (batch 3)**; ③ ~~A-9/A-10 (two pure reflection cleanups, zero risk)~~ **✅ Done (with A-11/A-18)**; ④ remainder (A-2/3/4/5/6 are UI/presentation, smoother with rendering line) follow their respective tracks.

   **✅ Execution log (2026-10-15, batch 1 = 4 "pure subtractions", landed + gate green)**:
   - **A-9**: `CelestialBodyLayerManager`'s **5** `planetLayers` field reflections → public `WorldGrid.PlanetLayers` (IReadOnlyDictionary; read-only semantics unchanged).
   - **A-10**: `RuntimePlanetLayerService`'s `zoomInToLayer/zoomOutToLayer` reflection → **1.7 direct public field access** (`worldGenSteps/worldTabs` still use reflection due to private without setter, reason noted in comments).
   - **A-11**: `BuildIdentity` → `typeof(BuildIdentity).Assembly`.
   - **A-18 (incl. ① correction)**: `CalendarAndSunPatch` now has **zero reflection** (only Harmony registration). ⚠ Earlier note "call public `CelestialSunGlow(Map,int)`" was **wrong**: that public overload **re-enters our patched `GenDate.DayOfYear/DayPercent`** ⇒ gets double-replaced and computes wrong values; right fix = new **`PF_SunMath`** (in-place port of `SurfaceNormal`/`SunPositionUnmodified`/`SunPosition`/`CelestialSunGlowPercent` + two private curves; baseline file & line numbers in header comment, incl. drift risk note), deleting `SunLatCurveField` and private leaf delegate ⇒ **zero reflection on sun path**, also removing the per-call curve `GetValue` (the high-priority minor item above).
   - **Numbers**: 0 errors · warnings **136 unchanged** · test buckets 344/243/6248 all green · **gate 11/11** · deliverable refreshed **`D0DD3CFD2ECB114A…`**.
   - **✅ Batch 2 (2026-10-15, A-12/A-17 re-check)**: **A-12②** `PflTestKit.DetailedSwitches` reflection table → **strongly-typed accessor table** (all 9 switch fields are `public static`; rename/delete becomes **immediate compile error**, no longer silent runtime failure) ⇒ zero reflection in that file. **A-12① rejected** — `DebugTabMenu_PFL.AddCheckbox`'s `settingsField` is a **vanilla framework field** (`LudeonTK.DebugActionNode.settingsField`, `Dialog_Debug.cs:418-444` uses it to render **and toggle** checkboxes) ⇒ framework checkboxes require providing a `FieldInfo`, `GetField` is a hard requirement of that API (vanilla's own settings page `DebugTabMenu_Settings.cs:55` does the same). **A-17 rejected** — `Operation.cs` **is linked into `MechJebLibTest`** (csproj:99), and `OperationTests.cs:522` / `PlanParamTests.cs` assert directly on `GetAvailableOperations()` (= upstream reflection discovery) as a contract ⇒ replacing with a registry = diverging from upstream ported surface + risking breaking the test project (red line: MJ ported-surface fidelity).
   - **✅ Batch 2 addendum (A-16, omission spotted during progress check)**: `MapArchiveManager`'s three `FieldInfo` (`Scribe.saver`/`Scribe.loader`/`ScribeLoader.curXmlParent`) → **direct member access** — verified all three are **public in 1.7** (original comment "这是 Scribe 系统唯一的扩展入口（才需反射）" was wrong; vanilla drives them directly, `SafeSaver.cs:121`/`LoadedModManager.cs:692`); the real reason to swap saver/loader in place = cannot share instance with main save flow during archive/extract (comment corrected). ⇒ Zero reflection in that file (only word in comments).
   - **Numbers (batch 2)**: 0 errors · warnings **136 unchanged** · test buckets 344/243/6248 all green · **gate 11/11** · deliverable refreshed **`ADBD0673052BF633…`** (after A-12② was `5B2833F498CD5CF6…`, after A-16 addendum is current).
   - **Pure-subtraction tail wrapped up** (batch 1 A-9/10/11/18 + batch 2 A-12②/A-16; A-12①/A-17 rejected).
   - **✅ Batch 3 (2026-10-15, behavior migration batch 1: A-1/A-8/A-7 ⇒ eliminated 7 patch install sites at once)**:
     - **A-1**: `Map.FinalizeInit` injection patch **deleted entirely** — both components are already `MapComponent` (non-`CustomMapComponent`) subclasses; `Map.FillComponents` auto-instantiates them (new game + every load; skips if present, **backfills if missing ⇒ old saves get them automatically**).
     - **A-8**: 5 relief dirty-flag patches (`TerrainGrid.SetTerrain`/`RemoveTopLayer` · `RoofGrid.SetRoof` · `Thing.SpawnSetup`/`DeSpawn`) → new component **`MapComponent_ReliefDirtyWatcher`** (ctor subscribes to 4 `map.events` events, following vanilla `PathFinderMapData` precedent). **Coverage equivalence verified line by line**: event sources fire at same points as patched methods; the two `*Unsafe` direct-write paths (`RemoveGravshipTerrainUnsafe`/`RemoveRoofUnsafe`) never went through the patched methods anyway ⇒ no coverage loss.
     - **A-7**: `Skyfaller.GetDrawPositionAndRotation` base patch + `TargetMethod()` reflection → **def subclass overrides** (`PF_Skyfaller_Leaving : FlyShipLeaving` · `PF_Skyfaller_Incoming : DropPodIncoming`, `Launch/PF_Skyfaller_RocketTangent.cs`) + **5 def `<thingClass>` changes** (`PF_RocketLeavingBase` abstract parent + 4 incoming defs). Coverage equivalence: the comp is only declared in defs, never added at runtime.
     - Both retired patch files moved via `git mv` to `Source/Deprecated/` (one line each in README ledger, incl. "cost of restoring = double dirty-flag/double tangent, must pick one").
     - **Numbers**: 0 errors · warnings **136 unchanged** · test buckets 344/243/6248 · `validate_config`/XML checks passed · **gate 11/11** · deliverable refreshed **`402B0C4957A1FECE…`**.
     - **⚠ Pending in-game verification** (not verifiable offline): ① after placing/removing floors, roofs, or buildings, **PFView relief still refreshes** (= watcher active); ② launch/recovery **blast FX and booster recovery scheduling still trigger** (= both MapComponents still instantiated); ③ rocket leaving/return capsule **tangent orientation** still correct (= def subclass active, not double-applied).
   - **Next batch (remaining behavior migrations) = A-2~A-6** (world map overlay → `GlobalWorldDrawLayerDef`; layer visibility → `PlanetLayerDef.layerType` subclass; world view button → `MainButtonDef` (partial, click-select has no def path); `CompLaunchable` gizmo → own comp subclass + def; PlaceWorker 3 patches → own worker subclasses + def) — write criteria in same batch, verify in one in-game run.
   - **✅ Batch 4 (2026-10-15, behavior migration batch 2: A-3/A-5/A-6 ⇒ eliminated 6 more patch install sites)**:
     - **A-3**: `PlanetLayer.Visible` / `Raycastable` two getter patches → **`PF_CelestialSurfaceLayer : SurfaceLayer`** (`Base/Game/PF_CelestialSurfaceLayer.cs`, overrides both properties, predicates ported 1:1); attached via def `layerType`: Moon def points directly to it + **vanilla `Surface` (Earth) def redirected by new patch file `Patches/PlanetLayerDefs_CelestialSurface.xml`** (pure XML, no Harmony). ⇒ `CelestialBodyLayerManager` patches **6 → 4** (remaining 4 pending detailed judgment).
     - **A-5**: `CompLaunchable.CompGetGizmosExtra` patch → **`CompProperties_Launchable_PF` / `CompLaunchable_PF`** (`Launch/CompLaunchable_PF.cs`), `Class=` updated on 4 rocket defs; predicate `IsManagedRocket` (= has `CompRocketPocketMap`, declared only in defs) unchanged.
     - **A-6**: 3 PlaceWorker patches → **own `PF_PlaceWorker_NeedsFuelingPort` / `PF_PlaceWorker_FuelingPort`** (`GroundAssembly/PF_PlaceWorkers.cs`; same `LaunchPadUtility` predicates) + `placeWorkers` updated on 3 defs; **3rd patch (base `PlaceWorker.DrawGhost` NotUnderRoof guard) verified dead** — guard required "has that worker AND is returned booster", but the only returned booster (`PF_Building_Booster_Returned_Basic`) **has no placeWorkers** ⇒ empty target set ⇒ deleted and archived.
     - **4 retired patch files moved to `Source/Deprecated/`** (one line each in README ledger, restore cost documented).
     - **⭐ Validator caught a real gap on the spot**: `validate_config.py`'s "Def field binding" check only scans `Source/`, **blind to vanilla base class fields** (previously those comps were vanilla classes ⇒ whole check skipped; only began checking after swapping to our subclasses) ⇒ added **sourced inherited-field registry** `INHERITED_FIELDS` for our `CompProperties` subclasses inheriting vanilla (discipline noted in comments: each entry must be verified against 1.7 baseline).
     - **Numbers**: 0 errors · warnings **136 unchanged** (briefly +4 mid-way: `Thing thing = null` default → relaxed to `Thing?` per house rule) · test buckets 344/243/6248 · **gate 11/11** · deliverable refreshed **`DCA8F628F86F3E7D…`**.
     - **⚠ Pending in-game verification**: ① when Moon is selected, Earth shell doesn't occlude and Moon tiles are clickable (A-3); ② our rockets have no vanilla launch Gizmo, normal transport pods unaffected (A-5); ③ rocket/return capsule placement validation & ghosts, launchpad fueling port icon (A-6).
   - **Remaining behavior migrations**: **A-2** (world map overlay → `GlobalWorldDrawLayerDef` subclass, biggest piece) · **A-4 (partial)** — button can move to `MainButtonDef` (−1 patch), but moves from "world view bottom-right" to **bottom main button bar** (UX change, pending ruling); click-select/info-panel half has **no def path** ⇒ patch stays.
   - **✅ Batch 5 (2026-10-15, behavior migration batch 3: A-2 ⇒ eliminated 1 more patch)**:
     - **A-2**: world map overlay (satellite icons/orbits/beams/markers) moved from `WorldRenderer.DrawWorldLayers` Harmony **Postfix** → **def-driven global draw layer `PF_WorldDrawLayer_SpaceOverlay`** (`Source/PioneerFramework/WorldDrawLayer/`, paired with `GlobalWorldDrawLayerDef` in `Defs/WorldDrawLayerDefs/PF_SpaceOverlay.xml`). Drawing body remains `SpaceGroupVisualManager.RenderSpaceOverlayFrame()` (old postfix renamed; **frame-time/GC/draw-call probes kept verbatim**), **call point literally identical to old postfix** (both inside `DrawWorldLayers`, same frame, same phase).
     - ⚠ Two disciplines (noted in class header): ① construct with `dirty = false` — this layer doesn't batch, keep out of `ShouldRegenerate` path (verified `WorldRenderer.ShouldRegenerateDirtyLayersInLongEvent` **only checks planet layer `WorldDrawLayer_Terrain`**, global layers don't trigger long events); ② `Visible` keeps old self-check (world view + player toggle).
     - Also removed an **unused** `using System.Reflection;` in `SpaceGameComp` (file exits the "reflection list").
     - **Numbers**: 0 errors · warnings **136** · test buckets 344/243/6248 · defs 91 · **gate 11/11** · deliverable refreshed **`A7C116DE194ADCF1…`**.
     - **⚠ Pending in-game verification**: icons/orbit lines/beams still render as before in world view, toggle still hides them (= layer instantiated and called every frame).
   - **✅ Batch 6 (2026-10-15, behavior migration batch 4: A-14 + A-15 ⇒ eliminated 4 more patches)**:
     - **A-14 (sky suppression ×2 → 0)**: ① disabling two vanilla layers switched to **swapping def layerType** — at startup (`[StaticConstructorOnStartup]`), swap Core's `Sun`/`Stars` `GlobalWorldDrawLayerDef.worldDrawLayer` to `PF_GlobalDrawLayer_Sun` / `PF_GlobalDrawLayer_Stars` (subclass `Visible => !toggle && base.Visible` ⇒ **runtime toggle preserved**, every layer build instantiates our subclass); ② our replacement sun/stars moved to def layer `PF_WorldDrawLayer_SkyBillboards` (`Defs/WorldDrawLayerDefs/PF_SkyBillboards.xml`); drawing body and both `Draw()` "early out when toggle off" untouched.
       - ⚠ **Semantic difference (logged)**: old predicate used `IsAssignableFrom` (3rd-party subclasses would also be disabled), new mechanism **only matches exact type** — zero practical impact (no such 3rd party), semantics actually cleaner.
       - **Test rewritten** (`VanillaSkySuppressionTests`, 4 → **3 tests**: `NullType_IsSafe` folded into "only swap these two layers"): `ReplacementLayerTypeFor(Sun/Stars)` = our subclasses · all other layers and null **always null** · `VanillaLayersVisible(false)==true / (true)==false` (both toggle legs). **3/3 green**. ⇒ Integration bucket 243 → **242** comes from this, **coverage not reduced**.
     - **A-15 (build chain ×2 → 0)**: ① blueprint→frame spec transfer → **blueprint subclass `PF_Blueprint_Rocket`** (`<building><blueprintClass>` updated on 4 rocket defs); ② frame completion notification → **rocket's own comp `CompRocketCompletionNotify`** (`PostSpawnSetup` + triple guard: pad Building · pad has no rocket yet · `Design.rocketDefName` match; `respawningAfterLoad` excludes load). `CompRocketBlueprint` comment updated in sync.
     - Both retired patch files moved to `Source/Deprecated/` (two README lines).
     - **Numbers**: 0 errors · warnings **136 unchanged** (briefly +1 mid-way, fixed per convention: `parent` nullability → capture non-null local) · test buckets 344/**242**/6248 · defs 92 · **gate 11/11** · deliverable refreshed **`D86249AE10CE3407…`**.
     - **⚠ Pending in-game verification**: ① toggle off ⇒ vanilla sun/stars draw, on ⇒ only ours remain (no "two suns"); ② build chain: set spec → blueprint → frame → complete ⇒ pad reaches `Completed` with spec intact.
   - **✅ Batch 7 (2026-10-15, behavior migration batch 5: A-13a ⇒ eliminated 2 more patches + fixed 1 real bug)**:
     - **A-13a (`SpaceGroupVisualManager` camera follow + farClip → 0)**: new persistent MonoBehaviour **`PF_CameraFollowDriver`** (creates GameObject + `DontDestroyOnLoad` in static ctor), `Update()` does two things — bumps farClip floor to 200000 · calls `SpaceGroupVisualManager.ApplyFollowCameraFrame()` (renamed move of `WorldCameraDriver_Update_Postfix`, line-by-line identical logic). **Timing equivalence verified**: neither **writes camera transform** — farClip is a persistent property; follow only modifies `sphereRotation`, which is consumed by vanilla `Update → ApplyPositionToGameObject` on the **next frame** (old postfix also wrote this field after Update) ⇒ plain MonoBehaviour (default execution order, every frame, also runs in Entry state) matches old patch, **no need to touch engine execution order registration**.
       - ⚠ Kept: MaxAltitude's two transpilers (modify vanilla literals, irreplaceable).
     - **`FuelingPortUtilityPatches` real bug fixed**: `GetFuelingPortCell(IntVec3, Rot4)` postfix previously only used `Find.CurrentMap` (sole vanilla caller `Building.DeSpawn` passes no Map) ⇒ **deconstructing pad on non-current map mis-resolved**. Now **checks current map first, then scans other loaded maps** (that overload has no Map param; "cell has assembly pad" uniquely identifies it; rare path, negligible cost).
     - **Numbers**: 0 errors · warnings **136 unchanged** · test buckets 344/242/6248 · **gate 11/11** · deliverable refreshed **`BB703E22A6A320DF…`**.
     - **⚠ Pending in-game verification**: ① following formation still tracks smoothly (no jitter on pause/tier switch); ② zooming out to high altitude doesn't clip far objects (farClip active).
   - **Remaining (reflection cleanup wrap-up list)**:
     - **A-13b** = `ShipMapBackgroundCamera`'s **background camera takeover ×2**: replaceable, but **must write before world layer drawing** (skybox submits from camera pose; one frame late causes "swimming") ⇒ needs **own MonoBehaviour at execution order −50** (`UnityRuntime.Current.World.RegisterExecutionOrder(type, -50)` — verified public, Bootstrap itself uses −50 for `Root_Entry`).
     - **A-4** = world view button ×1 (UX change: moves from bottom-right to bottom main button bar, **pending ruling**).
     - **Pending detailed judgment** = `WorldGrid` 4 patches. **Kept** = calendar/sun 11 · MaxAltitude transpiler ×2 · `FuelingPortUtility` 3 (necessary).
   - **✅ Batch 8 (2026-10-16): commit + push** — `1c6618a「反射清理 + 行为迁移五批：补丁点 46→24 · 太阳/星球链反射清零 · 工具链尾巴补入库」` (**68 files, +1673/−2738**) pushed to `master` (SSH, fetched before push, no divergence). **Committed precisely per boundary via `git add`**: committed = `Source/` + `1.7/` + 7 tool/config files + handoff doc + `git add -u .` for all tracked changes (incl. 5 root MD deletions); **not committed** = `1.6/docs/guides/` · root planning drafts (Master Plan/Math Core/1.7 Migration Plan) · root `DesignNotes/` · `Source/TopologyLab` · `tools/_tmp_*` · `__pycache__` ✓. **Clean worktree verified** (at HEAD): `dotnet --version` = 10.0.401 · Release build 0 errors · artifact **byte-for-byte identical** to committed deliverable (`bb703e22…`) ⇒ prior "fresh clone can't build / CI guaranteed red" defect **closed**.
   - **Reflection inventory total ledger (2026-10-15 converged · 2026-10-16 refreshed)**:
     - **Harmony install sites: 46 → 20** (latest exact recount: manual 17 + attribute 3; 2026-10-16 round **−5**: A-13b bg camera ×2 attribute patches deleted · A-4 world view button prefix merged · WorldGrid 4 patches → 2). Remaining 20 = calendar/sun 11 (necessary) · `SpaceGroupVisualManager` 3 (WorldInterface postfix select/panel 1 + MaxAltitude transpiler ×2) · `CelestialBodyLayerManager` 2 (`CreateRequiredLayers` + `GetGizmos`) · `MoonSurfaceMapGeneration` 1 (Moon map gen, once/map) · `FuelingPortUtility` 3 (necessary). **Only 3 attribute patches remain** (all in `FuelingPortUtility`).
     - **Non-Harmony real reflection 23 → 3** (unchanged): `RuntimePlanetLayerService`'s `worldGenSteps/worldTabs` (private no setter, necessary, only used once on **dynamic layer creation**) · `DebugTabMenu_PFL` framework `settingsField` (vanilla API hard req, rejected) · `Operation.cs` `AppDomain` scan (MJ ported surface + MJTest upstream contract, rejected; **already one-shot lazy**, not per-frame). **2 lightweight sites cleared**: `PFViewToonShader`/`PFViewOutlineAssetBundleProvider` (+ `GroundAssemblyHarmony`) `Assembly.GetExecutingAssembly()` → `typeof(X).Assembly`.
     - **Unfinished list (updated 2026-10-16)**: A-13b **✅ Done** · A-4 **✅ Done (merged into same method's postfix, zero UX change)** · `WorldGrid` 4 patches **✅ Audited (4→2)**. **Still open**: none (all done this round; remaining 20 + 3 real reflections are all marked "necessary/rejected" in the ledger). (`FuelingPortUtility`'s `Find.CurrentMap` bug **fixed**, see batch 7.)

### §5-10 Batch 9 (2026-10-16): One-Click Acceptance — Mechanism-Registry Self-Check Integrated

- **Origin**: user asked for **"one-click acceptance of changes since our last launch"** (last launch = 10-14 deployed `9C81E9BF…`; batches 3–7 had piled up 11 pending items).
- **New `Source/PioneerFramework/Base/Debug/RefactorMechanismsSelfTest.cs`** (**read-only**: Def table + loaded map component table, spawns nothing, mutates nothing), **29 assertions** (28 with no loaded map: two map-component checks collapse into 1 skip):
  - **A-14 sky**: Core `Sun`/`Stars` `GlobalWorldDrawLayerDef.worldDrawLayer` swapped to our subclasses; `PF_SkyBillboards`/`PF_SpaceOverlay` (A-2) defs registered and pointing to our classes;
  - **A-3 surface layer**: `Surface` and `Moon` `layerType` == `PF_CelestialSurfaceLayer`;
  - **A-1**: each loaded map automatically gets `MapComponent_LaunchBlastFX` + `MapComponent_RocketBoosterReturnScheduler` (both still present after deleting injection patch ⇒ auto-instantiation works); **A-8**: each map has `MapComponent_ReliefDirtyWatcher`;
  - **A-5/A-15/A-7/A-6**: 4 rocket defs (`blueprintClass` / completion-notify comp / launch comp / place worker) + launchpad worker + 2 skyfaller `thingClass`;
  - **A-13a**: `PF_CameraFollowDriver.Instance` registered AND `UpdateFrames > 0` (**liveness proof**: engine is genuinely pumping it; both static members added for this self-check).
- **Wiring**: `PerfAcceptanceRunner` instant battery ("One-click acceptance" button) now = gravity self-check + mechanism registry, summary and failure list split (`[电池·引力]` / `[电池·机制]`); `FullTestRunner` ("One-click test (full coverage)") adds ②b sync case; debug tab `00 验收` adds standalone button (priority 69).
- **Numbers**: 0 errors · warnings **136 unchanged** · test buckets 344/242/6248 · **gate 11/11** · deliverable **`84192A76346B99D2…` (v1) ⇒ `558DCE72DA69DE69…`** (after gate, made 3 copy-sync edits: button/window/conclusion renamed "即时电池（引力 + 机制在册）" ⇒ reran gate + redeployed) · **deployed to game dir and verified byte-for-byte identical** (first sync since 10-14 `9C81E9BF…`).
- **Machine cannot judge, needs eyeballs** (registered ≠ visually correct): relief rebuild timing · blast FX/booster recovery trigger · tangent orientation look · sky toggle visuals · camera follow feel · world map overlay rendering · build chain end-to-end (set spec→blueprint→frame→complete).

#### §5-10 Cont. (2026-10-16 00:37: **first in-game run** — self-check immediately caught a real bug)

- **First run reading** (player clicked at 00:35/00:36, identical both times): **25 passed / 4 failed**. Passes nailed down A-1 (each map auto-got blast FX + recovery scheduler components) · A-3 (Surface/Moon layer types swapped) · A-5/A-15 (4 rockets' comps and blueprint classes) · A-7 (both skyfallers) · A-8 (relief watcher) · A-13a (driver frame count 21769).
- **2 failures = self-check's own assertions too broad** (not a regression): `PF_Building_Rocket_Basic` / `..._Recoverable_Basic` **never had `<placeWorkers>`** — verified across 3 sources (1.6 frozen tree · pre-refactor `be3a838` · current) ⇒ updated criteria to "CV two have our worker, Basic two have no worker" (pinned to current state; if Basic should later be pad-constrained, file separately). **A-6 migration semantics unaffected**: old patch only applied to defs with that worker.
- **2 failures = real bug: A-14 layer swap didn't take effect** (def still `GlobalDrawLayer_Sun/Stars`). Evidence: single load, no static ctor exception, SCOS definitely ran after defs loaded (log stack `PlayDataLoader.DoPlayLoad → CallAll`) ⇒ **"mutating def fields only inside SCOS" is unreliable in 1.7**.
  - **Fix (switch to verified channel)**: new `1.7/Patches/GlobalWorldDrawLayers_SkySwap.xml` (`PatchOperationReplace` swaps both vanilla defs' `worldDrawLayer` to our subclasses, **finalized at def-parse time** — same session proved A-3's identical patch works); C# keeps only **fallback + one startup reading line** (`EnsureLayerTypesSwapped(phase, logAlways)`: total seen N / already ours M / replaced K; `PF_CameraFollowDriver` falls back every 60 frames, single bool early-out after success).
  - **Self-check added instance-level assertion**: vanilla sun/star layer **instances** in `Find.World.grid.GlobalLayers` (public) must already be our subclasses — instances are built at **world creation** ⇒ **existing saves must reload to swap instances** (assertion honestly flags that state red).
  - **Numbers**: 0 errors · warnings **136 unchanged** · test buckets 344/242/6248 · **gate 11/11** · deliverable **`8A7169AB9225B87B…`** (`558DCE72…` → this fix) · **deployed and verified byte-for-byte identical**.
- **Lesson (recorded in `rw17-migration-baseline` memory)**: **prefer XML patch (parse time)** to mutate Def fields, C# only as fallback; mutating def fields in `[StaticConstructorOnStartup]` is empirically unreliable in 1.7.
- **Two log lines to check next time**: `[PF·天空] 换层核对（启动静态构造）：共见 3 / 已是我们的 2 / 本次替换 0` (= patch active) — if "already 0 / replaced 2", patch missed and fallback saved it; if "seen 0", defs weren't finalized yet (frame fallback catches up).

#### §5-10 Cont. 2 (2026-10-16 00:46 second round: **fix confirmed**)

- **Swap reading**: `[PF·天空] 换层核对（启动静态构造）：共见 **4** 条 GlobalWorldDrawLayerDef｜已是我们的子类 **2**｜本次替换 **0**` ⇒ **XML patch active** (already our subclasses at def parse time, no fallback needed).
- **Mechanism-registry self-check: 30 passed / 0 failed** (incl. new "world layer instance" check — world reloaded/created, layer instances are our subclasses) ⇒ **all batch 3–7 mechanisms + A-14 fix nailed down at runtime**.
- **Global ERROR = 1**, unrelated 3rd-party mod (`cof.moretorture` duplicate packageId) ⇒ zero red lines from our mod.
- **One-click acceptance**: **user verbally reported "all 8 stages passed"** (seen in-game); disk log only reached 3/8 (00:48:05 `Log closed`, timing prevented flushing) ⇒ logged per verbal report (**evidence = verbal, not log**; user ruled no further investigation). Confirmed in log: **Stage 1 PASS** (⑮ warhead AoE fine grid +2) · **Stage 2 PASS** (① aggregator reused+1) · **all probes "mismatch" = 0**.
- Side reading of step clock (non-criterion): avg 235→442 µs/step, slowest 2.8 ms, gravity 0.4–0.5% — consistent with existing baseline.

### §5-11 Batch 10 (2026-10-16 cont.): Reflection Cleanup Wrap-Up ("eliminate if possible, lower cost if not")

- **Eliminated 5 install sites (46 → 20)**:
  1. **A-13b background camera ×2 → 0**: both attribute patches (`WorldCameraDriver.ApplyMapPositionToGameObject` / `.Update` Postfix) folded into persistent component — `PF_CameraFollowDriver` **renamed `PF_WorldCameraService`** (rename, not delete, content continues; adds: background takeover + near clip restore).
     - **Execution order −50 is critical**: checked engine source (`Bootstrap.RegisterExecutionOrders`: camera driver −103 → Root_Entry −50 → Root_Play −20, and **world layer drawing runs in Root_Play**) ⇒ our write must follow camera driver and precede world drawing. `[DefaultExecutionOrder]` **is ignored by the engine** (no code reads it in UnityWorld) ⇒ must use `UnityRuntime.Current.World.RegisterExecutionOrder(type, -50)`; that API needs reference to **`Waylith.UnityCompat.dll`** (`UnityWorld` is defined there; `UnityStubs` only has `UnityRuntime` shell) ⇒ added ref to csproj (D5 "Waylith native first"). Logs explicit error if registration fails/runtime unavailable (degrades to default order ⇒ skybox 1 frame late).
     - Timing equivalence: camera driver **doesn't write** this camera in background mode (our `MapParent.WorldCameraPosition == zero` ⇒ vanilla `ApplyMapPositionToGameObject` early-outs); GUI-phase write happens **after rendering**, only affects next frame, overwritten by us ⇒ equivalent to old postfix.
  2. **A-4 world view button ×1 → 0**: prefix and postfix were on **the exact same method** (`WorldInterface.WorldInterfaceOnGUI`) as "select/info panel" ⇒ button moved into postfix draw body (`DrawToggleButton`). **Zero UX change** (position/copy/timing unchanged; draw order moves from "before vanilla" to "after" = less likely to be occluded).
  3. **WorldGrid 4 patches → 2** (source-verified): ① `RegisterPlanetLayer` postfix **redundant** — its only production caller in vanilla is `CreateRequiredLayers` (the other is a dev debug action), and `CreateRequiredLayers`'s postfix does a full scan registration; our own layer-creation path (`RuntimePlanetLayerService.CreateLayerIfMissing`) changed to **explicitly call** `CelestialBodyLayerManager.NotifyLayerCreated`. ② `ExposeData` postfix **redundant** — on load, `ExposeData`'s `PostLoadInit` branch unconditionally calls `CreateRequiredLayers()` (`WorldGrid.cs:924`) ⇒ already covered. Kept: `CreateRequiredLayers` (both paths pass through it) + `GetGizmos` (no def channel).
- **Cost reduced at 3 sites** (all "can't eliminate, can make cheaper"):
  1. **`GetGizmos` command caching**: `WorldGrid.GetGizmos` enumerates **every frame** ⇒ old code did `GetAllCelestialBodyLayers().ToList()` (LINQ + List alloc) + `new Command_Action` (with closure) every frame = per-frame GC churn; now only rebuilds on "new game/new world/registry count change/selected celestial layer change" (float-menu options were already built only on click).
  2. **Calendar/Sun chain per-call cost**: 3 prefixes' `Current.Game?.GetComponent<TimeScaleManager>()` (component table lookup) → **`GameComponentRef<TimeScaleManager>`** (auto-invalidates across games, field read on hit) — these prefixes are hot methods called multiple times per frame.
  3. **`GetDayLengthForMap` O(n) → O(1)**: previously **iterated all PlanetLayers comparing Def** (called by two per-frame prefixes each) ⇒ switched to 1.7's `PlanetTile.Layer` (`PlanetLayers[layerId]` single dict lookup) + `GetDayLength` (dict lookup by LayerID).
- **3 lightweight sites cleared**: `PFViewToonShader` / `PFViewOutlineAssetBundleProvider` / `GroundAssemblyHarmony` `Assembly.GetExecutingAssembly()` → `typeof(X).Assembly`.
- **Rejected as already optimal**: `FuelingPortUtility` 3 (placement/deconstruct paths only) · `MoonSurfaceMapGeneration` 1 (once/map) · `RuntimePlanetLayerService` two FieldInfos (already static readonly, used once on dynamic layer creation) · `DebugTabMenu_PFL` `settingsField` (framework API, once on menu build) · `Operation.cs` AppDomain scan (already one-shot lazy, callers in window build/planning, never per-frame).
- **Numbers**: 0 errors · warnings **136 unchanged** · test buckets 344/242/6248 · **gate 11/11** · deliverable **`9FC5265DD145C962…`** (`8A7169AB…` → this batch; intermediate `831BC7AE…` was before adding execution-order self-proof bit) · **deployed and verified byte-for-byte identical**.
- **⚠ Pending in-game verification (eyeball)**: ① background camera of with-map formation map still "turns with deck" (A-13b changed execution mechanism — **#1 item to check this batch**; if skybox lags 1 frame/floats when ship turns, execution order didn't take and log will show explicit error); ② world view bottom-right button still present, position & copy unchanged; ③ "View Celestial Body" Gizmo still present with right float-menu content; ④ terrain still refreshes immediately after switching celestial view (`SetDirty` half untouched).

### §5-12 Batch 11 (2026-10-16 cont.): Rendering Line Optimization Audit (Batching 1 + 2)

- **Origin**: user-registered "rendering line optimization audit" from 2026-10-12 ("register first, discuss once remaining 3 items finish") — all 3 (D-2 night lights / PFView reference frame / B4 render clock) verified; user ruled **"just do it"**.
- **Audit conclusion**: world view overlay and PFView part path systematically did "**one `DrawMesh` per element**"; largest magnitude = orbit dots (sample constants `MinOrbitSamples=36` / `MaxOrbitSamples=180` ⇒ **36–180 calls/frame/selected orbit**).
- **New `WorldQuadBatch` (`Base/Debug/`)**: transforms N instances by their matrices and **packs them into one mesh**, submitted once with identity matrix.
  - Two 1.7 semantics (read from UnityStubs source): `Graphics.DrawMesh` → `MeshDrawCommand(mesh.EngineMesh, …)` → `MeshDrawSubmission.Enqueue` ⇒ **MPB is copied at enqueue** (mutating MPB safe), **mesh is by reference** (mutating mesh = mutating already-enqueued draw) ⇒ must **allocate mesh per batch**: slot + frame-generation double buffer (`UnityRuntime.FrameCount` advances generation + 64-slot safety valve; pool cap 128 meshes).
  - Source mesh geometry cached per mesh (reading `Mesh.vertices` allocates a copy every time); supports any **single-submesh** mesh (quad = `plane10`, PFView part = cube).
- **Landed at 4 sites**: ① orbit dots `DrawOrbitPath` (36–180 → **1**/orbit) ② point clouds `DrawMarkerPoints` (σ ring 24 → 1; beam cone points → 1; return value semantics unchanged, `[波束锥]` reading unaffected) ③ formation icons `DrawGroupIcon` + flush after group loop (N groups → **1**/frame — key for swarms/constellations) ④ PFView parts `ShipModelRenderer.DrawParts` (N parts/entity → **1**).
- **Judged not worth batching** (small count or heterogeneous, noted in code comments): track dots (once/contact, distinct colors), Pe/Ap/AN/DN markers (≤8), equator longitude markers (2 colors), celestial spheres (1 each), PFView heading stick (1/time), PFView relief (3/entity, distinct meshes), thruster flame/trail/placement ghost (tiny count).
- **Instrument basis**: `[帧耗时]` / `[帧耗时·尖峰]` "category" column changed to **draw｜points** two sub-columns (after batching, draw ≠ visible element count, point count kept separate to avoid distortion).
- **Numbers**: 0 errors · warnings **136 unchanged** · test buckets 344/242/6248 · **gate 11/11** · deliverable **`6ED8D38E95F3D991…`** · **deployed and verified byte-for-byte identical**.
- **⚠ Pending in-game verification (eyeball)**: ① world view: orbit dots / icons / σ ring / beam cone **should look identical to pre-batching** (in-batch order = original order; drag camera checking for flicker/ordering diff) ② PFView: part boxes & selection highlight unchanged ③ reading check: when an orbit is selected, `[帧耗时]` category column should show "轨道点 1 次/帧（N 点）", icons 1 次/帧.

#### §5-12 Cont. (2026-10-16 01:29: first run caught 2 incidents, both fixed — deliverable `6875730EFD0A7842…`)

- **Incident ① (user reported "world view can't see Group icon") = batched mesh only packed positions (my bug)**:
  `Mesh.RebuildFromCompat` **only adopts vertex attributes whose "array length == vertex count"** (normals/tangents/colors/UV checked individually) ⇒
  self-built batch mesh had no UV ⇒ whole batch UV=(0,0) ⇒ `MaterialPool` layer material **samples `_MainTex` with UV** ⇒
  that texel on icon texture is transparent ⇒ **whole icon batch invisible**. Orbit dots use **white texture** (`BaseContent.WhiteTex`) ⇒ any UV looks the same
  ⇒ appeared fine ("looking fine" ≠ actually fine).
  **Fix**: `AddMesh` also packs source mesh's **UV0 / normals / colors** per instance (read together into geometry cache, still zero extra alloc);
  `Flush` calls `SetUVs/SetNormals/SetColors` when lengths match.
- **Incident ② (log: 60× `PF_WorldCameraService.Update threw NullReferenceException` in 0.4s startup window)**:
  Stack = `ApplyAfterVanillaMapPosition → WorldRendererUtility.WorldBackgroundNow → CurrentWorldRenderMode → Find.World.renderer.wantedMode`;
  `World.renderer` is **null** during the startup window "world exists, renderer not ready". Vanilla guarded its own call site
  (`WorldCameraDriver.Update`) with **two checks** (`LongEventHandler.ShouldWaitForEvent` and `Find.World == null`) —
  A-13b moved this logic into a persistent component and **dropped the guards**.
  **Fix**: guard takeover/restore block with `!LongEventHandler.ShouldWaitForEvent && Find.World?.renderer != null` (more precise than vanilla's two checks).
  **Lesson: when moving logic, move preconditions too — when a patch hangs on someone else's method, their early-out is your guard.**
- **Numbers**: 0 errors · warnings **136 unchanged** · test buckets 344/242/6248 · **gate 11/11** · deliverable **`6875730EFD0A7842…`** · deployed and verified.
- **✅ Pending in-game verification (closed, 2026-10-16)**: user confirmed "normal now" ⇒ ① icons restored ✓ ② linked visuals (orbit dots/σ ring/beam cone/PFView parts) ✓ ③ startup NRE cleared ✓. Optional remaining: category column readout comparison (selected orbit should show "轨道点 1 次/帧（N 点）").

### §5-13 Batch 11 Addendum: **1.7 Parallel Baseline First Run** (2026-10-16 01:42, user clicked "规模验收·N 扫描")

- **Verdict: multicore is effective in-game, with a lower threshold than Mono era** (floor 60 → 16 µs, see net10 re-calibration table in `ParallelOps.MinParallelWorkSeconds` comment).
- **Readings** (`SwarmScaleAcceptanceRunner`, tiers 8/16/32/64/128 groups × 30 physics steps; **case settled PASS, criteria 11/11**):
  | N | Avg/step | **Per group/step** | Gravity/step | Table-build/step | Gen0 |
  |---|---|---|---|---|---|
  | 8 | 502.8 µs | 62.85 µs ⚠ | 20.3 | 4.72 | 1 |
  | 16 | 63.8 µs | **3.98 µs** | 2.0 | 0.88 | 2 |
  | 32 | 112.0 µs | **3.50 µs** | 3.3 | 2.52 | 2 |
  | 64 | 148.6 µs | **2.32 µs** | 6.3 | 3.87 | 4 |
  | 128 | 226.7 µs | **1.77 µs** | 11.3 | 7.00 | 7 |
  - **N8 tier's 62.85 µs/group is polluted by first-step spike** (those 30 steps include one **13.3 ms** field-init first step ⇒ mean raised ≈444 µs/step) ⇒ steady state ≈ **7.4 µs/group** (still higher than N16: N8 is below the 32-group partition/parallel threshold, fixed overhead doesn't amortize).
  - **N16→N128 per group/step 3.98 → 1.77 µs (2.25×)**, gravity per group 0.12 → 0.09 µs ⇒ **drop with N = both parallelism and amortization working**.
- **S-a prefetch contract holds**: 30 tables / **used 3840 times / fell back 0** (main-thread prefetch, zero fallback inside parallel region).
- **Post-scan steady step clock**: avg **31.0 µs/step**, slowest 283.6 µs, gravity share 3.7%.
- **Classification of two first-step spikes** ("spike attribution" instrument verbatim): ① 11.86 ms (**GC 187/77/12**, residual=all, wall−CPU=−66 ⇒ pure CPU burned in GC) ② 13.31 ms (**GC 0**, group physics 7.6 + apply 5.7 + prefetch table-build 2.7 ms ⇒ real work of field-init first step). ⇒ Same family as "**108 ms stall = GC/IO family**" open item; `本步CPU` vs `墙钟−CPU` discriminator works properly.
- **Session ERROR = 1** (unrelated 3rd-party `cof.moretorture`) ⇒ **A-13b startup NRE cleared** (guard fix active).
- **Still missing**: ① "G1 守卫自检" not run ② **ForceSerial same-round A/B not done** — `ParallelOps.ForceSerial` is public static, but has no in-game button ⇒ to get the hard "in-game parallel speedup" number, need to add a debug tab checkbox (~10 lines).
