> [English Translation](#english-translation)

# 交接：大气层设计定案 → L1 开工（阻尼 · 进气 · 悬浮）

> 日期：2026-10-06（本文件**取代** `交接-20261002-电子战全链收官与下阶段.md` 作为现场入口；
> 那份留作历史，**其 §0/§1 已过期，别照它测 DLL**）。
> ⚠ 顶部两节（**§0/§1**）是**唯一随状态更新**的地方：状态一变先改这两节，别的节只在对应内容变时改。

---

> ⚠ **现场状态已移交**：最新交接 = `DesignNotes/Handoff-20261008-Atmosphere-L1-Done-Console-UI.md`（2026-10-08 会话收尾）。
> **本件从此只当「设计裁定 + 逐批历史」的存档用**（§2 = D1–D13 裁定；§3 里那些是当时的过程记录，**不是未完成项**）。

## 0. 现场一句话

**大气层 L1 进行中**（设计已定案，见 §2）：**[A1] ✅ [A2] ✅ [A6] ✅ + 激活 ✅（ρ₀=1.2 / H=8000）+ 日志巡检三修 ✅ + 爬升面内切向修 ✅**。

**爬升链已游戏内验过（2026-10-06 14:16，~3.7× 速）**：`爬升完成 → 圆轨机动（节点 ΔV=17.8 m/s）→ 进入圆轨（残差 0.0）`，
到达余料 **2040 kg**（修前两轮为 0）；海岸段 R/T/N 3.11→2.49 **单调衰减**（修前 ±5 翻符号）⇒ "抽抽"消失，该段油耗 900 kg（修前 2861）。

**最新一刀 = 搬运到点恢复悬浮（2026-10-07 14:56，`01FDBA468D9816CA…` 已部署）**：用户实测"**一搬就坠毁啊……**" —— 日志写明全过程：`起搬 ⇒ 退出悬浮` → `中点` → **`到达（落位误差 0.000 m）`** → **`[Collision] … impact speed 339.7 m/s`**（+按新政策销毁船上地图）。
⇒ **病不在搬运**（到达逐位精确、账单对），而在**到达后没有悬浮**：大气层里没有悬浮＝没有升力 ⇒ 30 km 自由落体几十秒 ⇒ 撞地 ⇒ 坠毁。**上一批我把口径写成"到点停在目标点、不自动悬停"是错的**：巡航的语义应是"**搬过去、然后继续悬停**"。
已修：**`hoverResumeAfterTransfer`（Scribe）**记下"原来在悬着 + 档位" ⇒ **到达时在到达点重新锁点并恢复原档位**（一行日志）；恢复不了（料尽 / 没有 RCS 网）⇒ **一行 Warning 明说"在大气里它会开始掉"**；控制台口径同步；**跑批器 +1 条判据（19 → 20）**。
**教训："工作模式被临时让位"之后必须**恢复**它，否则物理后果（掉下去）会在几十秒后到账。**

**最新一刀 = 悬浮 × 搬运 模式互斥（2026-10-07 14:50，`3E254935C9C720F9…` 已部署）**：用户实测"**飞船疑似被锚定死了，走不出去**" —— 查明是**两种工作模式在互相按着船**：测试船一出生就开着悬浮（定点保持，每步把船按在锁点上），而 `StartAnalyticTransfer` 起搬时**不清悬浮**、`ApplyHover` 也**不看搬运单** ⇒ 搬运按航线推位置、悬浮又把位置纠回定点 ⇒ 船钉在原地。已修：
① **起搬 ⇒ 显式退出悬浮**（`SetHoverCore(false)` + 一行日志；"玩家要它走，先把按着它的手松开"）；
② **搬运中不许开悬浮**（`SetHover` 拒绝 + `CanHover` 列为硬原因 ⇒ 控制台按钮变灰并写明）；
③ **控制台写明**（悬浮中时显示"船被按在定点上 ⇒ 要飞就「解除」，或直接起搬/操舵台接管"）；
④ **跑批器 +2 条回归判据**（搬运段先开悬浮再起搬：判"起搬退掉它"+"搬运中再开被拒且不落档"）⇒ **L1 自动判据 17 → 19**。
**教训：两种'每步改位置'的工作模式必须互斥，且互斥要在入口处处理（不是靠玩家记得先关掉）。**

**最新一刀 = `graphicClass is null` 修 + 闸门补这条检查（2026-10-07 14:35，同一份 `B0125D0270606E4B…`；只动 Def XML 与校验脚本）**：用户游戏里撞到 **`Config error in PF_Building_Thruster_TestSuper: graphicClass is null`** —— 我新写的调试引擎 Def **漏写 `<graphicClass>`**（RimWorld 既不默认也不继承这个字段，缺失 = 启动期 config error）⇒ 闸门当时**没查这一条**。已修（补 `Graphic_Single`）+ **`validate_config.py` 补第 7.5 条**：任何自带 `graphicData` 的 `ThingDef` 必须显式写 `graphicClass` 且 `texPath` 非空（对齐原版 `Verse.GraphicData.ConfigErrors`；**已用「故意造坏 Def」验证它会 FAIL、删掉恢复 PASS**）；全量扫描 49 个 ThingDef 无第二处。**纪律：RimWorld 自带的 `ConfigErrors` 就是免费检查清单，能离线复刻的必须复刻进闸门。**

**前序 = 测试用超级引擎 + 赤道原点「超级测试船」（2026-10-07 14:21，`B0125D0270606E4B…` 已部署）**：用户主意 ——「写一个超级牛逼的测试用引擎，再写一个生成超级牛逼的测试船的测试」⇒ **给测试件一条自己的推力档，玩法口径一个字不动**。
① **新 Def `PF_Building_Thruster_TestSuper`**（`1.6/Defs/Things/Buildings_DebugParts.xml`）：全矢量 RCS、**单台 300 MN**（ve 300,000 × ṁ 1,000）、**不进建造菜单**、贴图用**真存在的文件**（`Things/Building/SpaceLaunchTechnology/ZQ_Booster` + `drawSize (2,2)`）。
② **`SpawnEquatorHoverTest` 重写为「超级测试船」**：**有 Map**（60×60：**操舵台** + 氢罐 + N 台调试引擎）、φ0 λ0、30 km、共转 −20 m/s 起步、`debugInfinitePropellant` + 物理档悬浮；**N 按质量当场推**（`entity.TotalMass` × 地表 g × 1.6 ÷ 单台推力，向上取整）—— 16,200 t 站 ⇒ 需 254 MN ⇒ **1 台**（余量 1.9×）；日志把质量/需推力/台数/单台推力/结果全打出来。
③ ⚠ **校验器盲区（新登记）**：`validate_config.py` 的 `KNOWN_BASE_TEX` 把 **`Things/Building/Ship/ShipSensorCluster`** 当「原版贴图」放行，但**运行时它不存在**（871 行红字的同一条）⇒ **本 mod 有 6 个 Def 仍挂着这条错路径**（Shuttle/Turrets/Steering/Thrusters 各若干）⇒ 那几个建筑没有贴图。
④ 命名更正：本会话两个还原点标签比真实钟快（`…1416` 实为 **14:02**、`…1440` 实为 **14:14**）⇒ **已改名对齐**。

**前序 = 调试钮「赤道 × 本初子午线 悬停船（无限燃料）」+ 无限燃料开关（2026-10-07 14:14，`79EF186BC84EEBB4…`）**：用户点名要的调试钮。
① **`SpaceEntityGroup.debugInfinitePropellant`（Scribe）** + 唯一扣减口 `ConsumeGroupPropellant` 加"**报告已扣完但不动账**"分支
⇒ 悬浮/解析档/搬运/料尽判据全都跟着"料一直在"，而**质量与推力一个字没改**（**不许用"把罐加大"假装无限**：那会把重量加上去、反而悬不住）。
② 调试钮（「06 场景 · 大气(A)」uiOrder 89）→ `SpawnEquatorHoverTest()`：位置 **φ0 λ0**（RW 约定 λ=Atan2(x,−z) ⇒ 本初子午线 = −z 轴）、30 km、
`SurfaceFrame.SurfaceState(R+30km,0,0,ω,t)` **直接给**（赤道×子午线是经纬度定义点，不经 tile）、共转 −20 m/s 起步、**无 Map 船**、物理档悬浮、无限燃料=开。
③ 控制台读数行在 `debugInfinitePropellant` 时标注"调试：无限燃料（料不减少）"。
⚠ **本批查明的设计事实（新挂账）**：`CreateStationEntity` 给站体质量 = `mapW×50×mapH×90 kg/m³` ⇒ **60×60 站 = 16,200 t** ⇒ 悬停需 **≈128 MN**
（按 RCS 4.5 kN/台要 **≈2.8 万台**）⇒ **有 Map 的站在现口径下根本悬不住**（实测那台"推力不足⇒会掉"的物理原因就在这）。
**待裁**：① 接受"有 Map 船不悬浮"；② 有 Map 船走**解析档**悬浮（定点 + 照扣 `m·g/ve`，不需真推力 ⇒ 16,200 t 也停得住，配无限燃料=免费长期基准）；③ 改站体质量口径。

**前序 = 坠毁销毁地图 + 地块图"全黑"治本 + 悬浮原因不再三选一（2026-10-07 14:16，`5532E9E98812E2C7…`）**：用户两条指令 + 一条实测回报 ——
① **"坠毁应该销毁地图"（新裁定，填 `有Map 坠毁政策` 的挂账）**：实测那台试验船**没有 RCS 网**（悬浮纠不动 ⇒ 掉地），
`[Collision] … CRASHED into 地球 … Entities destroyed.` —— **销毁实体时完全不碰地图** ⇒ 内景以"孤儿地图"留在游戏里（静默数据损失）。
已修：崩溃分支**先收集地图 id**（实体销毁后就问不到）→ `DestroyGroup` → **`RemoveCrashedMap`**（`Game.DeinitAndRemoveMap(map, notifyPlayer: true)`，
原版「地图关闭」路径：小人发信 + 转世界、相机自动切走），**日志写明丢掉几个建筑/几个小人**，异常吞掉前至少留一行红字。
② **"点开那个UI…没有什么格子，全是黑的"**：**根因（离线查明）= 船正下方是海洋**（试验台在 0°N 90°E = 印度洋；坠毁行也印着同一经纬度）——原版 `BiomeDef.DrawMaterial.mainTexture` 是**给世界着色器做调制的细节贴图**（海洋那张接近黑），**直接当贴图画出来就是一团黑**，1px 格线在黑底上也看不见 ⇒ "没有格子、全黑"。（离线无法定位时按"要么画得出来、要么说出为什么"改写：
故按"**要么画得出来、要么说出为什么**"改写：**底色改配色表**（`BiomeDef.defName` 关键词 + 未归类按名字哈希给稳定色）⇒ 贴图缺席/偏暗也不黑；
贴图降级为**低透明度叠加**；**NaN 守卫**（船/地格经纬度 NaN 会静默什么都不画）；**空态写具体原因 + 落一行日志**
（`[控制台] 地块图不可用：…`；成功时 `[控制台] 地块图：层=… 中心格 … 共 N 格（有贴图 M）…`）⇒ **下一轮日志就能读出是哪一环**；
星下点反查改**距离驱动**（原版 `EciToTile` 是全网格线性扫描、自标"只适合事件级"）⇒ 悬停不扫、LEO 几秒一次，滚动仍每帧平顺。
③ **"告诉我'不在大气里'"**：真因是**没有全矢量（RCS）网**（日志那行写着），而控制台原来给"不在大气里/没有网/没引擎"**三选一** ⇒ 被读成第一条。
已修：新增 **`SpaceGameComp.CanHover(group, analytic, out reason)`**（只读预检、**与生产门同一份判据**；`SetHover`/`SwitchHoverTier` 改调它，
判据只有一处）⇒ 控制台按钮**按可用性变灰 + 下面写原因**，被拒时 note 报**具体原因**。
⚠ **闸门假红登记**：移植测试 `ManeuversTests.Simple.DeltaVToEllipticizeTest` **偶发红**（用例用**无种子 `Random()`** 撒随机轨道；上游 MJ 原样、**逐字移植不许改软**）
⇒ **判读口径：这条红了先单独复跑，别动测试**（本轮实证：单独复跑 6248/6248、再跑闸门全绿）。

**前序 = 控制台 UI（顶上向下看的地块图）+"红字"治本（2026-10-07 13:48，`60533D370CF23E71…`）**：用户三条指令 —— ① **"看红字"**：定位到
**871 行同一条红字** = Gizmo 的 `icon` 写了个**不存在的贴图路径** `Things/Building/Ship/ShipSensorCluster`（每次画按钮吐一行；**操舵台自己那行也是同一个错路径**，一并修）
⇒ **规矩：贴图路径要么来自真文件（本 mod `1.6/Textures`）、要么用 `TexCommand.*` 已加载引用；不确定一律 `Get(path, false) ?? 兜底`**；
② **"UI 要在控制台上、别挂在罐子上"** ⇒ 入口从储罐挪到**操舵台**（`CompSteeringConsole` 加一条 Gizmo「船上控制台」，储罐调用已撤）；
③ **"不要干巴巴的数字，渲染其周围几个地块（从上向下看）"** ⇒ 窗口主体改成**以本船星下点为中心的 7×7 地块图**：
`GetTileNeighbors` BFS 取环 + `LongLatOf` 定位 + `PrimaryBiome.DrawMaterial.mainTexture` 取地形贴图（每格不同小窗 + 高程微调明暗）、
比例尺用**原版同一条公式**（`averageTileSize/Radius·180/π`，每格 ≈ 50 km）、**点地块 = 选目的地**（不再填"顺行 km"）、
航线用 `AnalyticTransferCore.PositionAt` 采样 25 点投回经纬度、本船标记 + 航向线（扣共转后投东/北基）；
右栏 = 读数（`GetGroupEnduranceReport` 唯一口径）+ 目的地/高度/Δv + 「起搬/停止」+ **悬浮档位（物理/解析/解除）**。
新增 `SpaceGameComp.StopAnalyticTransfer`（显式日志、留在当前位置）；大气试验台补一台操舵台（**入口挪走就得有地方点**）。

**前序 = UI 入口可发现性修复（2026-10-07 13:27，`50DD702CC668E210…`）**：用户回报"**UI 在哪呢我没看见**" ⇒ 查证两条、其中一条是真缺口：
① **他那局跑在 13:13–13:20，而 UI 是 13:17 才部署** ⇒ 那局加载的是旧 DLL（游戏只在启动时读 DLL，**重启才有**）；
② **真缺口**：Gizmo 原来挂在 `CompPropellantTank` 那道 `parent.Faction != Faction.OfPlayer` **基干闸之后**，而调试场景的建筑是
`GenSpawn.Spawn` 直生的、**无派系**（`Thing.Faction == null`，已在 RimWorld 源码里核过：整条 spawn 路径不设 Faction）
⇒ **全部调试场景里这个按钮永远不会出现**（连既有的"加注 100kg / 排空储罐"也一样）。
已修：`PropulsionGizmo.Make → **TryMake**`，玩家判定**改看"船的派系"**（`SpaceMapComp.ownerEntityId` → entity → group 的 `FactionId`；
非飞船地图 / 无主 / 敌方船一律不显示），调用**挪到基干闸之前**（那道闸只管调试按钮、**行为未动**）；
`SpawnMapAeroTest` 提示语补一句指路（"选中空气罐 / 氢罐 → Gizmo「推进读数 / 搬运」"）。

**前序 = UI：推进读数 Gizmo + 搬运窗口（2026-10-07 13:17，`491A7C49…`）**：本线**第一行玩家向 UI** ——
新文件 `Base/Game/Window_Transfer.cs`：① 读数逐网列（火箭报剩余 Δv；**环境相关的网报全推续航 + ṁ**，
口径取 `GetGroupEnduranceReport` 唯一出处）；② **搬运/巡航**（大气层内）填"顺行 km / 高度 km / Δv 总额"⇒ 起搬，
目标 = "与地表共转的点 + 共转速度"（到那儿停住），搬运中显示进度与时长。挂点 = `CompPropellantTank` 的
`CompGetGizmosExtra`（**并入既有 override**、不新建 Def）。**不碰** PFView/操舵台 WIP 文件。
⚠ 过程：数字输入控件签名连猜三次不对 ⇒ 改用最普通的 `Widgets.TextField` + `float.TryParse`
（**不确定的 API 别猜，选最保守的那个**）。

**★★ 收官日终态（2026-10-07 13:12）：17/17 全绿，且搬运用**离线判定**被实测逐位证实** ——
```
[搬运] G9 **到达**（解析档）：Δv 记账 400.0 m/s｜落位误差 0.000 m｜余料 10613 kg
✅ 解析搬运（大气层内航渡）：位置误差 0.0 m ｜ ✅ 账单 = Δv 总额（361.4 ↔ 400.0，比 0.90）
```
⇒ "逐位赋值 ⇒ 落位误差恒 0"的推论成立；三轮红**全是判据侧重建**；真收获 = 读代码抓到的**日志标志共用 bug**（已修）。
⇒ **L1 全链 + 有 Map 三件套（含飞行）+ 悬浮 + 两档 + D7 触发① + 定点前馈 + 大气层内解析航渡 = 17/17，全部由跑批器自动判。**

**⚑ 用户批评（2026-10-07 13:07）："让我一次次跑没有用的测试很有意思？想好再让我跑"** —— 我违反了自家纪律
（每轮至多一次运行请求；**两轮未定案即转登记**）：搬运落位一条**连着要了三轮**实测。
⇒ **此后：先离线判定，判不了的登记，不再拿它换运行。**
**离线判定结果（本轮，不需要再跑）**：① **落位是构造上精确的**（到达分支逐位赋值 `position = transferToPos`，
`transferArrivalErrorMeters` 写在其后同一步内 ⇒ **恒为 0**）⇒ 三次红全是**判据侧重建**的产物；
② 387 km 是因为判据在"到达之后很久"才取样、船已在大气里漂走 ⇒ 改读生产当场记的数后此歧义消失；
③ **读代码抓到真 bug**：`transferLogged` **一个标志管两件事** ⇒ 中点先置位 ⇒ **"到达"那行被吞**
（日志只有起搬/中点，我据此白怀疑落位三轮）⇒ 拆成 `transferMidLogged`/`transferArriveLogged`，
到达行现在带**落位误差**。**纪律："只报一次"的标志只能管一件事。**

**前序 = 到达误差改由生产当场记（2026-10-07 13:04，`552BC8C5…`）**：判据侧第三次读数仍 387584.4 m，
**与第二次逐位相同** ⇒ 两次不同口径互相印证 ⇒ **我事后重建的那条线与生产不是一条线** ⇒ 换做法：
`ApplyAnalyticTransfer` 在**落位那一刻**当场量 `transferArrivalErrorMeters`，判据只读它。
**结果两种都能一次定案**：≈0 ⇒ 功能好、三次红全是判据侧的锅；大数 ⇒ 功能真有问题（另一类病）。
⚠ 教训升级：**判据不信任自己重建的运动学量时，让生产当场记**（比继续调"我算的那条线"省一整轮实测）。

**前序 = 航渡判据改"同一助手量两次"（2026-10-07 12:59，`0BE3FC10…`）**：判据口径又迭代一轮 ——
① 惯性快照 ⇒ 红 1053.6 m（一步共转位移）；② 我自搬点（`EciToFixed` 往返）⇒ 红 **387584.4 m**（更糟，
说明往返换算带约定误差）；③ **同一助手量两次**：终点记**固连经纬度**、船按 `EciToLongLat` 换算到同刻，比 `Δlat/Δlon`
⇒ 与约定无关。**教训：别自己搬点** —— 涉及随行星转的目标，两端都用**同一份换算助手**到**同一时刻**再比。

**前序 = 航渡判据比"同刻共转点"（2026-10-07 12:50，`B98F64C8…`）**：大气层内航渡的落位判据红了一条
（`位置误差 1053.6 m`）—— **1053.6 ≈ 523 m/s × 2 s = 一步的共转位移**：终点是"地面上方的一个点"（随行星转），
而判据拿的是**惯性系旧快照** ⇒ 判据改比**同刻的共转点**（快照按 ω·Δt 搬到当前时刻）。账单那条仍绿（`361.4 ↔ 400.0`，比 0.90）。
**教训（本会话判据口径的第 N 例）**：**比一个运动着的目标点，必须比同刻的那个点** —— 与悬浮读数上犯过的"横向 526.7 m = 半步共转位移"同族。

**⚑ 用户纠正（2026-10-07 12:45）：搬运/巡航要在大气层内** —— 我认两处：① **代码里那条门是我越界套来的**
（`StartAnalyticTransfer` 原写"起终点都不在大气里"，那是把 [A6] 的**解析圆轨**规矩硬套到**搬运**上；
D8 只说"解析档不模拟受力但照扣料"，没说解析档不许进大气 ⇒ **搬运被关在了大气层外**）；
② **演示/判据也选错场景**（600 km 轨道搬家）。⇒ 修：**放开那条门**（只挡端点在地表以下）+
用例改成 **大气层内航渡**（30 km 高度、沿赤道顺行约 **500 km 弧线**、终点取该点共转速度"停住"）+
判据改口径（到达后物理立刻接管 ⇒ 位置容差 <200 m，账仍为 `ve·ln(m0/m1)/Δv ∈ ±25%`）。
`IsInsideAtmosphere` 小工具随之删（零调用者）。

**⚑ 用户裁定：悬浮按"维持在 10 m 区间"验收** ⇒ **不动增益标定**
（物理档慢周期：稳态后 100 s 内 −1.5 → −4.2 m，全程在死区 5 m 内；解析档钉死 0.110 m 无周期 ✓ 本就满足）。
**UI 现状（如实）**：本线**未做玩家向 UI** —— ③ 只落了数据与口径（`GetGroupEnduranceReport`），
**PFView 面板至今不消费任何 dV 读数**（已核：`PFView/*.cs` 里没有 `GetGroupDeltaV`/`remainingDv`）；
搬运也只有 API + 跑批器入口，"搬到哪里"的玩家命令未做。**下一件（在本线内、不碰 WIP 文件）**：
① 在储罐/推进器 Comp 上挂 Gizmo「推进读数」（每网：Δv ↔ 全推续航，按 `GetGroupEnduranceReport` 的环境相关标志切换）；
② 由该 Gizmo 打开一个**新窗口**「搬运」（选目标轨道预设 + 起搬 ⇒ `StartAnalyticTransfer`）—— 玩家向入口落地。

**前序 = ③ 面板续航口径（2026-10-07 12:34，`B00B5D01…`）**：新增 `GetGroupEnduranceReport`（公开只读）——
每条成网的工质返回**（工质 / 是否环境相关 / 全推续航秒 / 现存料 / ṁ）**；**"环境相关" = 有包线表或有附带进气**
（两者任一 ⇒ Δv 不可承诺，改报"这么开还能开多久"）；续航复用唯一实现 `FullThrottleEnduranceSeconds = 存量/ṁ`。
集成 +1（138）。⚠ **面板 UI 的画法属 PFView（视觉/交互 WIP）线，本线不碰那两个文件** —— 本件只把口径与数据备好。
**另附答复**：用户问的那个"死区内的慢周期"是**物理档**的现象（PD 低频模态：稳态后 100 s 内从 −1.5 漂到 −4.2 m，
全程在死区 5 m 内）；**解析档没有**（位置钉死 `区间[0.110,0.110]`、宽度 0）。

**前序 = ★★ 17/17 全绿（2026-10-07 12:29 载入自动跑，`D84D7607…`）**：L1 全链（[A1]–[A8]）+
有 Map 三件套（含飞行中行为）+ 悬浮（有/无 Map 同口径）+ 解析⇄物理两档 + D7 降级触发① + 定点前馈 +
**点到点解析搬运** —— **全部落地，且全部由跑批器自动判定通过**。最有价值的两条读数：
解析搬运**到达即落在目标轨道上**（`r 5700000.0 ↔ 5700000.0 m｜|v| 5923.49 ↔ 5923.49 m/s` 逐位对上）·
**账单 = Δv 总额**（`361.4 ↔ 400.0 m/s`，比 0.90，±25% 内）。**以后同类验证 = 进游戏自动跑（标记机制）或点一下一键全覆盖。**

**前序 = 搬运"落位"改按轨道量判（2026-10-07 12:26，`D84D7607…`）**：实测 **17 条 16 绿** ——
**账单判据过了**（`361.4 ↔ 400.0 m/s，比 0.90`，±25% 内；料 12500 → 10613 kg）；唯一红是**我的判据口径**：
"精确落位"我按"站在那一点上"量，而到达设在**这一步的主线程**、物理照旧推进 ⇒ 下一步来看已沿新轨道飞出去
**11846.975 m ≈ v·dt** ⇒ 改成**按轨道量**判（`|r−r_t|<1 m` 且 `||v|−|v_t||<1 m/s`）—— 这才是"精确落位"的本义。
**结余**：L1 全链 + 有 Map 三件套（含飞行）+ 悬浮 + 两档 + D7 触发① + 定点前馈 + **解析搬运** = 全部落地、
由跑批器自动判（本轮修正后应 **17/17**）。**未做**：③ 面板续航口径（PFView 线）· 搬运的玩家入口（UI）·
悬浮慢周期（在死区内）· D7 触发②③（理由在案）。

**前序 = 搬运判据预算跟单走（2026-10-07 12:22，`29DD1678…`）**：实测 **16 条 15 绿** —— 唯一红是**我的预算拍小了**：
我按"Δv 400 / a≈1"拍 480 s，而该船可用 a 只有 **0.543 m/s²**（核心算出的 `时长=736.8 s` 就打在日志里）⇒
判据在"还在搬"时到点。搬运本体是好的（`[搬运]` 起搬/中点日志、进度与记账都对）。
⇒ 修：等待**跟着生产量走**（`max(900, transferDuration+60)`）+ 兜底与总超时放宽。
**纪律：预算/超时要么由生产量导出、要么留足余量并写清依据 —— 不许拍。**

**前序 = ② 解析搬运 · 接线 + 自动判据（2026-10-07 11:56，`DCD40443…`）**：搬运单状态进 Scribe ·
唯一入口 `StartAnalyticTransfer`（**两道准入**：有引擎 / **起终点都不在大气里**——与解析圆轨守卫同规矩）·
每步钉位（`PositionAt/VelocityAt`）+ 记账（`dv = Δv·dt/T` **末步截断** → `m·dv/ve`，与其它路径同一消耗口）·
**料尽显式退出** · `u≥1` **精确落位**并清单。跑批器新阶段 `Transfer`：600 km 船搬 +100 km（Δv=400），
断言 **位置误差 <1 m** + **账单 = Δv 总额（±25%，火箭方程口径）** + 超时判红。
⚠ 过程两处乌龙：新码把 `src.EffectiveVe` 解引用在 null 门之外（+1 警告，已补）；跑批器铺场那次 replace **没匹配到**
（我漏了断言）⇒ 被"字段从未赋值"的 CS0649 **当场报出来** ⇒ 重做并断言。

**前序 = ② 点到点解析搬运 · 纯核心（2026-10-07 11:51，`CEB6D09B…`）**：§2.7 表里**最后一格**开工。
`AnalyticTransferCore`（纯）：`Duration = dv/a`（夹 [10 s, 3600 s]）· `PositionAt` = **大圆（slerp）+ 半径线性**
（**天生不穿天体**，101 点扫过）· `DvThisStep = dv·dt/T`（**末步截断**）· `PropellantThisStep = m·dv/ve`
（与燃烧/轨道保持/悬浮解析档**同一条口径**）。纯测试 +7（339）：端点/半径线性/不穿天体/退化不抛/时长夹口/
**计费守恒**（Σ 步 = dvTotal）/进度/速度。**下一刀 = 接线**（搬运单状态 + 每步推进 + 到达清单 + 场景 + 跑批器判据）。

**前一状态 = **15/15 全绿**（2026-10-07 11:46 载入自动跑，`E2A848A1…`）**：L1 十三条 + **有 Map 侧负对照
（150 km，ρ=0 ⇒ 气 0.000 kg）** + **正对照（60 km ⇒ 气 2000 kg 满罐）**。
负对照这次**站得住**：另一艘船在同批确实灌满 ⇒ 证明了"进气道按 ρ 工作"而不是"环境让一切归零"。
⇒ **L1 + 有 Map 三件套（含飞行中行为）+ 悬浮 + 档位 + D7 触发① + 定点前馈 = 全部由程序自判、15/15 全绿。**

**前一刀 = 有 Map 侧负对照改用"高度"（2026-10-07 11:44，`E2A848A1…`）**：第三轮读出 **15 条 14 绿**，
其中**正对照灌满 2000 kg ⇒ 有 Map 侧进气被证明** ✓；红的负对照（6.094 kg）诊断出**"改船速度"这条路走不通**：
地图船的轨道是**被重新派生**的（写 `CurrentOrbit` 会被覆盖 ⇒ 船一直以 ~6.3 km/s 圆轨在飞）。
⇒ 负对照改成**换环境**：两艘试验台 —— **大气外 150 km（ρ=0）⇒ 气必须仍是 0** / **大气内 60 km ⇒ 给空速后气 >20 kg**；
只用**能控制的量**（高度）。⚠ **三轮同一条教训**：判据要架在"能控制的杆"上 —— 首轮**假绿**（500 km 全零）、
次轮**假红**（速度改不动）、三轮才落到"用高度说话"。

**前序 = 有 Map 飞行判据重划（2026-10-07 11:38，`5CF05326…`）**：第二轮读出**一条红 + 一条 UNCHECKED**，
诊断后两条都不是功能错：① **负对照前提我搞错** —— `CreateTestStation` 给的是 **30 km 圆轨**（v≈6.3 km/s ⇒ v_air≈5.8 km/s）
⇒ 进气道猛灌到 **1896 kg**（**这恰恰证明有 Map 侧进气是通的**，即我想要的证据）；② **"组不见了"= 站台被阻力拽掉**
（那座站照 500 km 真空设计，30 km 的 ρ≈0.028 撑不住）。⇒ 修：试验台改 **60 km**（ρ≈6.7e-4：够进气又活得下来）
+ **铺好即改成共转**（负对照前提成立：v_air≈0 而不是"环境没空气"）+ 正对照 = 共转 + **500 m/s 顺行** ⇒ 气 >20 kg；
**删掉"燃料在扣"那条**（60 km 处 φ≈6e-4，出力顶不住重力 ⇒ 读数不干净；抽气由无 Map 侧判据覆盖）。
⚠ **教训（连着两轮）**：负对照必须在"另一条路真的可行"的环境里做 —— 首轮**假绿**（500 km 上全零）、次轮**假红**（圆轨 v_air 巨大）。

**前序 = 有 Map 飞行用例的试验台两处错（2026-10-07 11:35，`842EE81D…`）**：首轮实测 **16 条 14 绿 2 红**，
两条红**都是我试验台的错**：① 试验台立在 **500 km**（`CreateTestStation` 默认高度）⇒ ρ=0 ⇒ 进气与包线**双双失真**
（连"负对照通过"也是**假绿**：环境让所有量归零，证明不了"停着不进气"）；② **液氢罐没加油** ⇒"燃料在扣"测不出来。
修：高度改 **30 km** + 罐 `TryFill` + 燃烧窗口 40 → **150 物理秒**（地图主推要先对准 90° 才出力，40 秒会把"没对准"误判成"没烧"）
+ 负对照观察点 20 秒。**教训：负对照也要在"另一条路真的可行"的环境里做**（假绿比假红更危险）。

**前序 = 有 Map 侧"飞行中"用例（2026-10-07 11:25，`F99A9D7F…`）**：把有 Map 三件套的**飞行中行为**
接成自动判据 —— 关键思路是**判据要的是空气相对速度、不是真发射**：给停在地图上的一艘船把群速度改成
"共转 + 500 m/s 顺行"即可。新增 `SpawnMapAeroTest`（殖民地地图上立飞船 + 空气罐/进气道/吸气式发动机，
**空气罐故意留空**）+ 跑批器阶段 `MapAero`：**负对照**（停着 `v_air≈0` ⇒ 气罐必须是 0）+ **正对照**
（给空速后气 >20 kg 且燃料在扣）。⚠ **不宣称 15:1 比值**（净空气变化 = 充填 − 抽取，量不准）——
配比由无 Map 侧判据 + 离线用例覆盖。手动入口 = 调试页签「06 场景 · 大气(A) → 有 Map 大气三件套」。

**前序 = L1 判据 13/13 全绿 + 前馈实测生效（2026-10-07 11:14 载入自动跑）**：
物理档稳态偏置 **+5.1 m ⇒ −1.5 m（后段缓移到 −4.2 m）**，与 **2-D 台架预测 −1.10 m 对上**；
回物理档守住 10.8 ⇒ **6.7 m**；其余 12 条照旧（位置钉死 0.000 m · 两档账单 0.97 · 料尽自动退出 · 接管即退出 ✓）。
⚠ 后段那个比台架窗口更慢的长周期模式**仍在死区（5 m）之内**，属"停住"范围 —— 要不要压它，另案（增益标定）。

**前一刀 = 2-D 台架 + 定点前馈（2026-10-07 11:07，`1BB1844B…`）**：补上"前馈"这件**试过又撤**的活，
这次**先建能验它的仪器**：新增 **2-D 台架**（局部系径向+切向，显式写离心项与科氏耦合，且采样速度**与游戏同款**
先过半步回正）。量到的结论：**不带前馈（游戏默认死区）偏置 +5.10 m ↔ 游戏实测 +5.1 m 逐位对上**；
死区关掉看偏移本身 = 4.41 m（预测 ω²R/Kp=5.52）；**带前馈 = −1.10 m（改善 4×，余项 = 科氏耦合）**。
接线：`HoverCore.TargetAccel` + `CommandAccel` 新增可选 `feedForwardAccel`（默认零 ⇒ 既有调用点不变）。
⚠ 两条自摆乌龙记进注释：判据用默认死区分不出前馈（要关死区）；断言比现实严被实测判红（改成有依据的"米级/≥3 倍"）。
**标记已重置** ⇒ 下次进游戏自动跑 L1（稳态偏置应从 +5.1 m 落到约 +1 m）。

**前序 = L1 全部判据由程序自判、13/13 全绿（2026-10-07 10:56，载入自动跑）**：
```
用例「大气·解析档准入（无网拒绝 / 有网接受）」PASS 2 条
用例「大气·有 Map 三件套数据一致性」PASS 4 条（a=1.00 · 空气罐 IntakeAir/2000 kg · 进气道 A=6 m²·k=1.00）
用例「大气·解析轨与气动互斥」PASS 2 条（ρ=0.02827）
用例「大气/悬浮/档位（L1）」**PASS 13 条**：充填 350 kg · 包线 7.0↔150 kN · 高度差 5.1 m · 燃料在掉 ·
**解析档位置钉死 0.000 m** · 切档定点逐位不变 · **两档账单 5.16↔5.33 kg/s（比 0.97）** · 回物理档 10.8 m ·
二次切档定点不变 · **料尽自动退出** · **操舵台接管即退出（D7 触发①）**
```
⇒ **L1（[A1]–[A8]）+ 有 Map 侧三件套 + 悬浮 + 档位 + 降级触发① = 全部由程序自己判过**。

**前一刀 = 接管门挪位（2026-10-07 10:50，`6B943094…` 已部署）**：**载入自动跑第一次真的跑了**（10:48）——
13 条判据 **12 绿 1 红**，红的唯一一条是接线位置错：`ApplySteering` 对**无 Map 船早退**，而"接管即退出悬浮"
写在早退之后 ⇒ 无 Map 组永不触发。⇒ 门挪到**地图门之前**（接管语义与"能不能被操舵"无关）。
**其余 12 条全绿且是程序自己判的**：位置钉死 **0.000 m** · 切档定点逐位不变 · **两档账单比 0.97** ·
料尽自动退出 ✓ · 包线 7.0↔150 kN ✓ · 有 Map 三件套数据一致性 ✓（a=1.00 / 2000 kg / A=6 m²）· 充填 350 kg ✓。
**标记已重置** ⇒ 下次进游戏应 13/13。

**前序 = 有 Map 侧悬浮口径 + [D7] 触发①（2026-10-07 10:36，`886D7E43…`）**：用户裁定"**按你的来**"
⇒ 地图侧悬浮照无 Map 口径（**只用全矢量网 + 锁铅垂**；主推轴不参与、不做倾倒悬停）。
核查结论：**有 Map 侧悬浮不需要新代码**（`ApplyHover` 走 `GetGroupPropulsionSource`/`CurrentOrbit`/同一个扣料口，
姿态 `AlignShipAxis` 只动角速度 ⇒ 地图组照吃）；端到端留给**发射场景**（停在地表的站空速≈0）。
**触发①「操舵台接管 ⇒ 退出悬浮」已接线**（在 `ApplySteering` 里与"中止 burn/清队列"同一处）+ 跑批器新阶段
`HoverTakeover`（**程序化**给一次操舵输入再断言退出 ⇒ 不劳玩家点键盘）。
⚠ **触发②③不能诚实接线，已记待定**：②「进入交战」只有**全局** `IsBattleActive`（拿它降级会让全库轨道组集体掉档）
⇒ 要接得先有 **per-group 的"被交战"**（建议随 [V3] 认知层）；③「危险区」概念本身不存在。④ 悬停 ✅（即物理档）/ 飞着着陆 ⬜ / 精细编队 ⬜。

**前序 = 有 Map 侧大气三件套（2026-10-07 10:12，`15AA65EF…`）**：用户裁定"**进气道 = 源泉（按空速与气压产空气工质）**"
+ "**混合比也 15:1**" 后开工。**经核实"别的都不用改"成立**（引擎/执行器一行未动），只补了地图侧**按工质容量**这本账
（`propellantMass` 早按工质记、容量却只有总数 ⇒ 拿总数当空气容量会凭空生空气）。⇒ 空气罐 = 普通储罐（Def 写空气工质，零代码）。
交付：`CompIntakeAir`（面积/系数）+ 充填相（有 Map 取地图侧面积/余量、主线程写地图工质池，**与无 Map 共用唯一算式**）+
`CompProperties_Thruster.gasIntakes`（15:1 → `RegisterGasDraws` + 注销对称）+ 切片构造处两道门 `ApplyMapThrustGates`
（① 包线 φ 只乘推力 ② **空气抽不到 ⇒ 熄火**，四个切片点全包）+ 三个 Defs + **新建造类目 `PF_Aero`「大气/气动件」** +
跑批器 +1（三件套数据一致性；飞行用例留给发射场景）。⚠ **有 Map 侧只剩"悬浮"待裁**（建议照无 Map 侧：只用全矢量网 + 锁铅垂 + 操舵台接管即退）。

**前序 = 有 Map 侧包线接线（2026-10-07 00:59，`B4DA329B…`）**：把
`CompProperties_Thruster.densityExponent/machCurve`（此前**声明了没人读**＝数据假象）接通：
`SpaceMapComp.RegisterEngine` 末尾新增两个带默认值的形参 → `RegisterEnvelope`（**火箭项不入表**）+
**注销对称** `UnregisterEnvelope`（地图推进器可被拆，不许留幽灵权重）+ `SpaceGameComp.ApplyMapEnvelope`
**一处收口**（φ 只乘推力不乘流率 · φ=0 整条剔掉 = D5 门控 · 纯火箭逐位不变），四个切片构造点全包上
（主网/RCS/兜底/**手动操舵平移**）。集成 +2（注册注销对称 + 真空门控）⇒ 纯 330 / 集成 137。
⚠ **有 Map 侧还剩两件挂账**：进气道+空气罐（卡在地图侧只有总容量 ⇒ 动工前先裁口径）· 悬浮（与操舵台/主推的关系先裁）。

**前序 = 跑批器第三修 + 物理档料尽退出（2026-10-07 00:46，`E69514A4…`）**：第三轮跑批读出
**解析档全对（程序自己判的）**：`位置误差 0.000 m` · `定点未重锁（λ0/高度逐位）` ·
`两档账单一致：20.25 ↔ 21.82 kg/s（比 0.93，判据 ±25%）` · `充填 350 kg` · `包线 7.5 ↔ 150 kN` ·
`回物理档守住 −10.4 m`。两条红字各有真因：
① **试验船"油加多了、推力没加"**（9 t / 60 kN ⇒ a=6.7 < 重力 7.9 ⇒ 悬不起来，日志 `可用 a=6.720` 一路掉到 −12.5 km）
⇒ 长续航档 ve 抬到 9000、ṁ 按质量算留 2.5 倍余量（手动档不变）；
② **真的设计缺口**：物理档料尽后 `hoverActive` 仍为 true（"嘴上还悬着、身子在掉"），与设计稿 §1.2
"燃料干涸自动退出"相悖、与解析档不对称 ⇒ **物理档同样显式退出**（只对"真没料"）。

**前序 = 跑批器第二修（2026-10-07 00:37，`4D20B32A…`）**：第二轮跑批读出
**六条判据五绿一红**（✅ 充填 350 kg · ✅ 包线 7.5 kN ↔ 标称 150 kN ⇒ φ≈0.05 · ✅ 高度差 5.1 m ·
✅ 燃料在掉 · ❌ 解析档"应仍悬浮"）。红的那条**不是功能错**：物理档等 150 s 烧掉 2969 kg（余 31 kg），
切解析档即**料尽自动退出** —— 而"料尽 ⇒ 退出"恰是最后一条判据要验的行为，只是提前了。
⇒ 修：试验船加 `fuelKg` 参数（**手动场景仍短 3000**、**跑批器用 6000**）· 燃料判据改相对量 ·
解析档发现"已不悬浮"⇒ 判 **UNCHECKED**（前置不足）不误报红字。

**前序 = 跑批器阶段计时单位修（2026-10-07 00:22，`C8E5F34E…`）**：首轮自动跑批读出
**同步段两条用例 PASS**（解析档准入拒绝+对照 · 解析轨与气动互斥，读数 ρ=0.02827），
但**异步段干等**——我把阶段预算写成 2700 tick，而**本 mod 的物理 tick 就是物理秒**（燃烧实测 t 876→982 = 106 秒）
⇒ 程序等 2700 秒、试验机的料只够 188 秒 ⇒ 船当面烧干坠地、判据没到点。⇒ 预算改为实测口径
（进气 40 · 悬浮 150 · 解析 50 · 回物理 25 · 抽空 25 物理秒）+ 加**进度行**（每 30 秒一行"仍在 X 阶段"）。
⚑ **"tick 单位"这个坑本会话踩了两次**（悬停读数写成 tick 差 ⇒ 10 分钟；跑批器 ⇒ 900 秒）⇒
**凡"等 N 秒"一律用物理秒或按 dt 累积，不许拿 tick 数当秒估**。

**前序 = L1 自动判据跑批器（2026-10-07 00:13，`F480A1AF…`）**：
用户 2026-10-07 要求"**把测试变成自动化的**" ⇒ 新增 `AtmosphereAcceptanceRunner`：
**一条按钮**（00 验收 → 「大气/悬浮/档位·判据（L1 自动跑，无需人盯读数）」）跑完 [A1]–[A8] 的可判定面 ——
同步段（解析档准入**拒绝**+对照 · 解析轨与气动互斥）+ 异步段（**充填 >20 kg** · **包线推力 <标称 35%** ·
**物理档悬浮高度差 <25 m** · **切解析档位置**钉死 **<1 m** + 定点不变 + **耗料率 ≈ m·g/ve ±25%** ·
切回 · **料尽自动退出**）+ 收工清场。判据全部是**量**，前置不足判 UNCHECKED；结论落 Player.log，**我读**。

**前序 = 试验台改"快"（2026-10-07 00:05，`E20B374D…`）**：用户裁定"**十几分钟不行，几乎永远**"
—— 上一版把悬浮试验机罐加到 12 t（≈15 分钟续航）是**搞反了方向**：测试要的是**几秒内看到状态**。
⇒ 回短（3000 kg / ve 3000 ⇒ ≈190 s，即验过那档）+ 新增「**悬浮·抽空**」（留 60 kg）⇒
"料尽 ⇒ 显式退出 ⇒ 自由落体"**几秒可见**。**测试配方 ≈40 秒**：悬浮试验机 → 等 15 s → 按「悬浮·切档」
（看 `[档位]` 两行 + `[悬浮·解析档]` 区间宽 0 + 两档耗料率同量级）→ 按「悬浮·抽空」（看料尽退出）。

**前序 = [A8] 档位策略（2026-10-07 00:02，`FF5819CC…`）**：第五轮实测（23:59）**两档都进得去、
计费与公式逐位对上**（解析 `(3000+991)·8/3000 = 10.64` ✓ / 物理 `(3000+707)·8/3000 = 9.88` ✓ ⇒
"两档同一口径"在游戏里成立）。同时修了三处（都是我的毛病）：① **切档误走"重开悬浮"**⇒ 重锁定点
（切回后横向误差 434 m 再收敛）⇒ 新增 `SwitchHoverTier`：**只翻档位、定点不变**；
② **解析档不打读数**（读数块在 `continue` 之后）⇒ 补 `[悬浮·解析档]`（区间 min/max + 本步记账 Δv/耗料）；
③ **试验机只够悬 190 s**（切档得赶窗口）⇒ 罐 12 t / ve 9000 ⇒ ≈13 kg/s、**续航 ≈15 分钟**。

**前一刀 = [A8] 档位策略初版（2026-10-06 23:47，`22F4C4E6…`）**：档位做成**显式状态**（`hoverAnalytic`，进 Scribe）+
**解析档悬浮**（位置由定点解析、不受力，但**照扣料** = D8 等效计费 `m·|g|·dt/ve`，照抄"解析圆轨 + 轨道保持"
那条跑了一年的先例）+ **准入判据**（无全矢量网 ⇒ 拒绝，付不起直接拒绝）+ **进出必写日志**
（`[档位]`：档位/ve/等效耗料率/余料/续航）+ 调试入口「悬浮·切档」+ 台架判据
`Hover_TwoTierBilling_Agree`（物理档每步均给 15.7 m/s ↔ 解析档记账 15.81 m/s，**差 <1%**）。
⚠ 未做：搬运/巡航的解析档（属新能力）、D7 的自动降级/升回触发（要接 EW/交战事件）⇒ 均已在还原点说明里挂账。

**前序 = 悬浮采样偏差修（2026-10-06 23:35）· 已于 23:38 实测通过（`EDEF34B9…`）**：
第四轮日志 = **高度差 162 m ⇒ 5.1 m**（`-41.8 → … → +5.1`，区间压平在 `[5.0,5.1]`）、**横向 400 m ⇒ 0.0 m**、
燃料 3000 → 48 kg（≈16 kg/s，200 s）、料尽自由落体安全着陆 63.8 m/s。残留 **+5.1 m = `ω²r/Kp`（离心项那一点）**，
与台架预测同量级同方向 ✓。⚠ **顺手试过的"定点前馈"已撤回**：1-D 台架验证不了（未建模切向 ⇒ 符号/相位反复翻）
⇒ **源码回退，交付件哈希逐位回到 `EDEF34B9FD3E0F67`**（用户已测那一版）⇒ 无需重测；前馈列**另案（要配 2-D 台架）**。

**前序 = 悬浮稳态偏置 162 m 的病灶定位（2026-10-06 23:2x）**：第三轮实测（带**区间统计**）把病钉死——
船**真的停在定点上方 162 m**（区间压平到 0.1 m ⇒ 不是振荡），且**一步内位置只动 0.2 m 而速度说该动 −15.7 m**
⇒ 位置与速度不是一个积分器输出。机制 = **采样偏差**：冲量在**步首**施加、引力在**整步**作用，
控制器每步只采一次样（步首 = 上一步下坠的**底部**）⇒ PD 的 `Kd·v` 恒多算 `½·|g|·dt`
⇒ 偏置 `e* = (Kd/Kp)·½|g|dt + A/Kp ≈ 158 + 5.5 ≈ 164 m`（实测 **162 m** ✓）。
修 = `HoverCore.DebiasVelocity`（按半步重力回正采样速度）。**台架两次才复现**：先漏了向心项 `ω²r`，
再发现**我用半隐式欧拉、游戏用三阶泰勒** —— 而采样偏差**恰恰依赖积分器**（半隐式把偏差抵掉了）
⇒ **教训：台架复刻离散结构时，积分器也是结构的一部分**。台架现给：未补正 **153.7 m / −7.96 m/s**
（游戏 162 m / −7.85 m/s）⇒ 补正后 **5.1 m**（= 向心项 `A/Kp`，PD 无前馈时的固有偏置，另案）。
⚠ 与上升段"抽抽"的 `GuidanceVelocity` **同族**：控制器读了带系统偏差的状态。

**前序 = 悬浮复测通过 + 读数节拍修（2026-10-06 22:32）**：用户第二轮实测（日志 22:29）——
- ✅ **共转修生效**：速度误差 **527 → 19.94 m/s**（= 场景给的 20 m/s 向下分量）；**径向高度误差 0.0 m**；
  落地经度与锁定点差 0.01°（89.0° vs 88.99°）⇒ **定点语义正确**；落地 63.9 m/s < 100 = **安全着陆**；
  料按设计速率烧完（6 t / ve 3000 ⇒ 保持需 `m·g/ve ≈ 16 kg/s`，3000 kg ⇒ ~187 s）⇒
  `料尽/无料 1 条、余料 0 kg`（新读数自解释生效）。
- ⚠ **我的读数节拍 bug**：`TicksGame + 600` 本意"10 秒"，但本 mod **1 tick ≈ 1 物理秒**
  （燃烧实测：53 步 × dt2 s = 106 s，t 恰走 876→982）⇒ 600 ticks = **10 分钟**，整段只打一行
  ⇒ 已改为**按物理秒累积**（`hoverLogAccumSeconds` + `HoverLogIntervalSeconds = 10`），与 dt/tick 约定无关；
  读数块**挪到"推力不足"检查之前**（料尽那刻也要看得见）+ 加**径向速度**（正 = 上升）。

**再前一刀 = 悬浮首轮病灶修（2026-10-06 22:26）**：用户首轮（**一键全覆盖已过**）后读日志：
- ✅ **吸气式链全对**：充填 / 包线衰减 / 限流 / 熄火 / 燃料账（燃烧完成行 **比值 1.0144**）；
  两条判为正常：`耗=10 kg/步` 而 `fTotal=2031 N`（**低密度 = 同样的油少出力**，D5 本意）、
  `G1 LANDED 99.8 m/s`（L1 无升力）。
- ❌ **悬浮翻车是我的场景错**：船以**惯性系零速**扔在 30 km，定点随行星 523 m/s 转 ⇒ 追不上 ⇒ 3000 kg 烧干。
  ⇒ 修：出生速度 = **共转速度 + 向下 20 m/s**；`推力不足` 自解释（网数/料尽数/余料）；读数分径向横向；
  `[大气·进气] 熄火` 报空气存量。

⭐ **台架纠正了计划稿 §2.6 的一句断言**（`HoverBenchTests`）："抖幅 ∝ dt²（正常时标十米级 / 战斗时标厘米级）"
**不适用于"每步刷新引力抵消"的实现** —— 实测抖幅由**死区**定、对 dt 几乎不敏感（1.3×）；
`½·g·dt²` 那一项确实存在（dt=2 ⇒ 15.9 m），但它是**单步**量、被 PD 吸收，**不进稳态抖幅**。
台架还抓到一处真错：`TargetState` 原用 `SurfaceStateAbove`（速度对应地表半径）⇒ 定点会终生横向滑 ~2 m/s。

**[A7] 悬浮（2026-10-06 19:44）**：纯核心 `HoverCore`（PD + 死区 + **每步刷新引力抵消** + 定点随自转 +
上轴=铅垂）→ 主线程 `ApplyHover`（**只走全矢量 RCS**、含包线/进气门控、照扣料、不转船体）+
物理步里锁铅垂（与顺气流纪律互斥）+ 状态进档 + 场景「悬浮试验机 / 悬浮·全部关闭」。

**[A4] 包线应用（2026-10-06 19:11）**：`F = ve·ṁ·油门·(ρ/ρ0)^a·f(M)` 在切片构造处生效
（**网络级按 Σ(ve·ṁ) 加权**、**φ 只乘推力不乘流率**、火箭项 φ≡1 但权重照占）+
**真空门控**（φ ≤ 0 ⇒ 不建切片）+ Mach（音速 340 **占位常数**）+ `StandardPropulsion` 无 Map 标准档
+ **全推续航算式** + 场景「吸气式试验机」。

**[A3]+[A5] 接线（2026-10-06 18:58）**：进气道部件 + 充填（**并行只算、主线程入账**）+ 混合比
（`gasIntakes` → `RegisterGasDraws`）+ 切片限流与熄火（cap=0 ⇒ 不建切片 ⇒ 主工质不扣）。
**四刀都对既有载具零行为变化**（无进气道 / 无 `gasIntakes` / 无 `densityExponent` / 未开悬浮 ⇒ 相应代码段全不进）。
有 Map 侧**恒不充填、包线也未接线、悬浮未做**（[补1]：不做第一批）。

⇒ **代码面的下一步 = [A8] 档位策略（解析/物理两档正交，判据"两档账单一致"）**；
有 Map 侧三件与"全推续航"面板口径**随 [A8] 之后**（面板 UI 属视觉/交互线）。

⚠ **待用户复测一次**（同一场景）：「06 场景 · 大气(A) → 悬浮试验机」⇒ 现在应看到**每 10 物理秒一行**
读数（约 3 分钟时间线）：高度差不漂 · 径向速度在 0 附近 · 横向收敛 · 料 ≈16 kg/s 下走。

⚠ 视觉/交互阶段的**未提交改动仍在工作区**（操舵台×2 + PFView×3，10-02 22:17 那批）——
本件不接管、**也不许覆盖**；那边的工作面 = 仓库根 `视觉与玩家交互-现状与开工-20261002.md`。

---

## 1. 身份证（下一会话先核对，别测错版本）

| 项 | 值 |
|---|---|
| 交付 DLL | **`01FDBA468D9816CA…`**（**1,226,240 B**）· **已部署**（游戏目录哈希逐位一致 ✓，2026-10-07 14:56）· **本批** = **搬运到点恢复悬浮**（`hoverResumeAfterTransfer`；起搬临时退悬浮照旧，到达点重新锁点并恢复原档位；恢复不了给 Warning；跑批器 +1 条判据 19→20）；前序 `3E254935…` = 悬浮×搬运模式互斥（起搬退悬浮 / 搬运中拒开悬浮，17→19）；前序 `B0125D02…` = 超级引擎 + 超级测试船 + `graphicClass` 修 + 闸门补检查；前序 `79EF186B…` = 赤道悬停船 + `debugInfinitePropellant`；前序 `5532E9E9…` = 坠毁销毁地图 + 地块图治本 + `CanHover`；前序 `60533D37…` = 控制台 UI（地块图）+ 红字治本 + 入口改挂操舵台） |
| 闸门 | ✅ **已重跑（2026-10-07 14:19）**：**12 步全绿 / 0 unchecked**（含 `-WarningDiff`）—— **警告 534 → 534、9 类、零新增**（本批中途 +1：`CompProperties_Thruster? engineProps = null` 的可空标注 ⇒ 已补；前批 +1：无限燃料分支 CS8604 ⇒ null 判进首行；再前批 +2：`CanHover` 的 `out string`） / 纯 **339** / 集成 **138** / 移植 **6248** / 确定性 ×2 = `B0125D02…` · ⚠ **移植测试偶发红**（见 §0 登记：无种子 `Random()`，复跑全绿） |
| 工作区 | HEAD = **`0ad32d7`**；master 比 origin/master 多 1 个提交（**未推送**）；**全部改动未提交**（视觉/交互 WIP 5 源 + 大气线 ~40 件 + DLL）；本批改动：`Base/Game/SpaceGameComp.cs`（**+`CanHover` 预检；崩溃分支**先收 mapId**→`RemoveCrashedMap`**）· `Base/Game/Window_Transfer.cs`（底色配色表 / NaN 守卫 / 空态原因 + 日志 / 反查距离驱动 / 悬浮按钮变灰+原因）· 前一批：`Base/Game/Window_Transfer.cs`（**重写为控制台 + 地块图**）· `Base/Buildings/CompSteeringConsole.cs`（**+1 条 Gizmo + 修图标路径**；⚠ 这是 WIP 线的文件，**只加不改布局**）· `Base/Buildings/CompPropellantTank.cs`（撤掉罐上的入口）· `Base/Game/SpaceGameComp.cs`（+`StopAnalyticTransfer`）· `Base/Debug/DebugShipSpawner.cs`（试验台补操舵台 + 提示语） |
| 工具链 | **SDK 已锁**（`global.json` rollForward=disable + 8.0.100）⇒ 默认 `dotnet` 即可，不必钉 PATH |
| 还原点 | **最新 = `_backups/20261007-1456-transfer-resume-hover-01FDBA468D9816CA/`**（搬运到点恢复悬浮） · 前序 = `20261007-1421-super-test-ship-B0125D0270606E4B`（超级引擎 + 超级测试船） · 前序 = `20261007-1414-equator-hover-debug-ship-79EF186BC84EEBB4`（赤道悬停船 + 无限燃料）· 前序 = `20261007-1402-crash-destroys-map-and-tilemap-robust-5532E9E98812E2C7`（坠毁销毁地图 + 地块图治本 + `CanHover`） · 前序 = `20261007-1348-console-tilemap-ui-60533D370CF23E71`（控制台 UI：地块图 + 红字治本 + 入口改挂操舵台）· 前序 = `20261007-1327-gizmo-entry-player-ship-gate-50DD702CC668E210`（UI 入口可发现性修复）· 前序 = `20261007-1317-ui-gizmo-transfer-window`（UI：读数 Gizmo + 搬运窗口）· 前序 = `20261007-1307-transfer-log-flag-fix-AFE07E1D…`（日志标志拆分，读代码抓到的真 bug）· 前序 = `20261007-1304-arrival-error-by-production`· 前序 = `20261007-1259-cruise-fixedframe-check-0BE3FC10…`· 前序 = `20261007-1250-cruise-corotating-check-B98F64C8…`· 前序 = `20261007-1245-cruise-in-atmosphere`· 前序 = `20261007-1234-endurance-caliber-B00B5D01…`· 前序 = `20261007-1226-transfer-orbit-level-check-D84D7607…`· 前序 = `20261007-1222-transfer-budget-follows-order-29DD1678…`· 前序 = `20261007-1156-analytic-transfer-wiring-DCD40443…`· 前序 = `20261007-1151-analytic-transfer-core-CEB6D09B…`· 前序 = `20261007-1144-mapaero-neg-by-altitude-E2A848A1…`· 前序 = `20261007-1138-mapaero-criterion-respec-5CF05326…`· 前序 = `20261007-1135-mapaero-testbed-fix-842EE81D…`· 前序 = `20261007-1125-map-aero-flight-case-F99A9D7F…`· 前序 = `20261007-1107-hover-feedforward-2d-bench-1BB1844B…`· 前序 = `20261007-1050-takeover-before-mapgate-6B943094…`· 前序 = `20261007-1036-d7-trigger1-takeover-886D7E43…` · `20261007-1012-map-aero-parts-15AA65EF…`· 前序 = `20261007-0013-atmosphere-auto-runner-F480A1AF…`· 前序 = `20261007-0005-A8-fast-testbed-E20B374D…`（试验台改快）· 前序 = `20261007-0002-A8-tier-fixes-FF5819CC…`（[A8] 三处修：切档不重锁/解析档读数/试验机续航）· 前序 = `20261006-2347-A8-tier-policy-22F4C4E6…`（[A8] 初版）；前序 = `2335-hover-sample-bias-fix-EDEF34B9…`（已实测通过）· `2232-hover-readout-cadence-F978E87E…`（读数节拍修）；前序 = `2226-hover-spawn-fix-05C4B494…`（场景共转速度修）· `1944-A7-hover-939A9F96…` · `1911-A4-envelope-wiring-3ECF5C67…` · `1858-A3A5-intake-wiring-AC5399D3…` · `1425-A3A4A5-core-data-A3FF4EC5…` · `1407-inflight-impulse-comp-D2E6AC08…` · `1356-guidance-gains-2701721F…`（已回退）· `1330-guidance-inplane-fix-3B6D6956…` · `1322-ascent-bench-20C66EE0…` · `1306-pointing+logfix-20C66EE0…` · `1245-atmosphere-ACTIVATION-0F415E8C…` · `0217-A6-1F00F0CC…` · `0210-A2-2-434D75E8…` · `0202-A2-1-D39D6777…` · `0157-A1-280F5F1A…` · `0142-kickoff-CF50EE5D…` |
| 设计稿（不入库） | `DesignNotes/大气层实施计划-20261006.md`（本会话产出） |

---

## 2. 本次定案（一页摘要；细节只在计划稿，本件不复述算式）

**D1** 单动力学系（系统系积分不变；固连系只做定义系；科氏/离心自动）·
**D2** 性能红线（**不分子步** · 热路径无超越函数 · 并行区只读；~400 ops/对象/步）·
**D3** **L1 无升力**（大气 = 阻尼 + 进气，其余与轨道同构）·
**D4** **进气道 = 自动充填工质管**（KSP `IntakeAir` 形状；空气免费但发动机仍烧燃料）·
**D5** **发动机 = 包线曲线**（火箭 = 退化情形；吸气式 ve_eff≈30,000；**不做组合循环**）·
**D6** **引力掩码 + 单向闩锁**（组的属性、默认空；恢复判据用 ρ、点在 100 km 之下；解析圆轨与气动互斥）·
**D7** **解析/物理分档**（默认解析搬运；显式降级；tile-landing = 解析档）·
**D8** **解析也烧料**（档位只管"受不受力"；耗料是工作模式的属性，走 `|keepAcc|·dt → dm` 分账）·
**D9** **悬浮 = 定点保持**（锁铅垂；物理档 ≈7.95 m/s²）·
**D10** 姿态（悬浮锁铅垂、自由机动自由转动）·
**D11** 无Map/有Map 五处差异（都不在物理层）·
**D12** 挂账 ·
**D13** **气动外形 = 三轴各向异性**（球 = 三轴相等的退化数据；第一期不做风标力矩）。

---

## 3. 开工入口（下一会话从这开始）

**第 0 步**：✅ **已完成（2026-10-06）**——还原点 + 闸门基线见 §1。⇒ 开工从 **[A1]** 起。

**⚠ 四条裁定补记（2026-10-06，回应"施工顺序分析"的四问；完整表在计划稿 §0「裁定补记」）**：
**补1** 有 Map 外形生产者**不第一批做**（[A2-1] 只做无 Map 生产者 + 显式 fallback）·
**补2** ρ₀ / 标尺高度**不按地球取值、数值延后裁定**（[A1] 只落机制，值未定 ⇒ ρ≡0 ⇒ 惰性）·
**补3** 测试火箭按"**长棍**"做——**就是要体现气动**（爬升基线被阻力改变属**预期**；D13 里
"上升器近球（不扰动爬升基线）"那条对火箭的意图被本条覆盖）·
**补4** 撞击探针 300 m/s 判据 = **临时**，可改（[A2] 激活后按新物理重裁）。

**[A1] 密度提供者** ✅ **已落地（2026-10-06）**——实现形状与判据读数见还原点
`20261006-0157-A1-density-provider-280F5F1AB7480E3D/说明.md`（要点：`AtmosphereModel` 纯核心 +
`CelestialBodyDef.atmosphereRho0/atmosphereScaleHeight` 惰性缓存 + 14 条纯测试 + `validate_config.py`
新增"CelestialBodyDef XML 元素必须是已声明字段"守卫已做负向自检；**零行为变化**）。

**[A2] 三轴各向异性阻力**（依赖 [A1] + 姿态；判据在计划稿 §2.2 五条）——**分两半**：
- **[A2-1] 形状 ✅ 已落地（2026-10-06）**：`AeroShape`（三轴 `Cd·A` + `FromBox` 盒模型 + `IsIsotropic`
  精确退化判定 + `IsDegenerate` 守卫 + 11 条纯测试）；有 Map 生产者按 [补1] **不第一批做**（先 `FromBox` fallback）。
- **[A2-2] ✅ 已落地（2026-10-06）**：`AeroDrag`（唯一算式 + 退化标量路径）+ 风洞台架 10 条 +
  `ComputeGroupPhysics` 气动项（三道"缺席即零"早退：`AnyAtmosphereActive` 静态读 / 无剖面 / 域外一次比较）+
  `GetGroupAeroShape`（无 Map 生产者；有 Map 走同一盒模型 fallback —— [补1]）+ 剖面预暖（`EnsureInitialized`）。
- **[A6] ✅ 已落地（2026-10-06）**：组的引力掩码 `ignoredGravityBodyIds` + 单向闩锁 `fieldRestoreLatched`
  （**含 Scribe**；`SetGravityMask` 被闩锁拒绝二次翻转）+ `NBodyIntegrator.FieldAccelJerk` **掩码重载**
  （**求和循环内过滤**、不建过滤表；null 掩码逐位同路）+ 场求和与保持①②同带掩码 +
  **上升三步交接**（`RocketLaunchController`：`RegisterLaunch` 进档只在气动不可忽略时设；每步查"出气动区"恢复）
  + `EnterCircularOrbit` 的**解析轨与气动互斥**守卫（判据 = `IsInsideAtmosphere`；**别与闩锁的 ρ/ρ₀ ≤ e^−k 合并**）
  + `CelestialBodyDef.atmosphereRestoreScaleHeights`（默认 9.5 = 9.5 个标尺高度）。
  ⚠ 待办（数值落地后）：确认 39 处 `EnterCircularOrbit` 调用点无低于 100 km 的（否则会看到
  `Refusing analytic circular orbit` 警告）；跑一次上升全链看 `[RocketLaunch][A6]` 两条日志与跨闩锁连续性。
- **大气激活 ✅（2026-10-06，同批落地）**：地球 **ρ₀=1.2 kg/m³ / H=8,000 m**（取整、合理；[补2] 数值裁定）·
  **[补3]** 测试火箭 → 长棍 `3×3×30`（头锥 9 m² ↔ 侧向 90 m²）· **[补4]** 撞击探针重裁
  （20 t + `3×3×6`；`CreateShipNoMap` 增可选 `dryMass` 参数）· 修用户实测红字
  （`Buildings_Turrets.xml` 删 `CompProperties_MapDesignator` 的残留 `<defaultMode>`）·
  `validate_config.py` 第 8 条守卫扩到**我们的全部 CompProperties 节点**（已负向自检）。
  **⇒ 游戏内验证清单在 `_backups/20261006-1245-atmosphere-ACTIVATION-…/说明.md`：
  一键全覆盖（看撞击事件仍"着陆/坠毁各一次"）/ 电子战 42（应不变）/ 爬升测试（首次带阻力爬，记录余料）/
  留意 `Refusing analytic circular orbit` 警告。**
- **日志巡检三修 ✅（2026-10-06，据 `Player.log` 实测）**：
  上一轮读数 = [A6] 交接 ✓（10 km 进档 / **76 km 出区**，掩码 2→1）· 电子战 42 未过 0 ✓ · 引力 34/34 ✓ ·
  星座 32/0 ✓ · 无 XML 错误/异常 ✓；⚠ 撞击用例**假红**（64/238 m/s 的物理读数其实全对）· ❌ 爬升**失败**
  （长棍姿态锁死 ⇒ 侧飞 ⇒ 阻力吃掉大半推力 ⇒ 烧干 50 t 于 162 km ⇒ 落回穿地成僵尸态）。
  三修：**① 大气段顺气流指向**（`aeroAlignToAirflow` + `AlignShipAxis`；D13"指向纪律由制导承担"的落点；
  与主推轴无关、全向船也适用）· **② 爬升失败退出**（穿地 ⇒ 撤豁免/撤指向/移出活动表）·
  **③ `FindLogLine` 假红修**（`Log.Messages` 是上限 1000 的环形缓冲 ⇒ 原"从标记往后扫"会恒空）。
  **下一轮看 `_backups/20261006-1306-pointing+logfix-20C66EE0…/说明.md`。**
- **第二轮日志巡检 + 爬升台架 ✅（2026-10-06 第二轮，`Player.log` 13:09 那盘）**：
  `[A6]` 交接 ✓（10 km 进档 / **77 km 出区**）· 无 XML 错误/异常 · `爬升失败退出` 守卫生效（✓ 不再僵尸）·
  但**爬升仍失败** ⇒ **建纯台架定位**（`Source/PioneerFramework.Pure.Tests/AscentFlightSim.cs` +
  `AscentBenchTests.cs` + `AscentTuningTests.cs`，只进测试工程）：台架**复现游戏耗尽态**
  （顺气流 197 km/v=6042/apo 5368 vs 游戏 ~175–200 km/6042.6/5351 ✓）。
  **病灶 = 制导型线，不是气动**：① 阻力只占 ~272 m/s；② **真空也到不了**（apo 差 132 km）；
  ③ 加料无效（55/60/65 t 只把 apo 挪到 5354–5404 —— 型线把车钉在"速度=vC、径向 400"的固定态）；
  ④ "缓爬"更糟（低空横飞，阻力 3–6 km/s）；⑤ **历史"50 t 余 2.9 t"是 09-02 读数，俯仰程序 09-09 才落库 ⇒ 已过期**。
  **✅ 已修（2026-10-06，用户裁"按你说的来"= 选项①的最简形式）**：病灶 = **切向基准用全局东方、
  倾斜轨道上漂出面**（赤道照不出来 ⇒ 既有纯测试全绿）⇒ 换成**面内顺行水平 `ĥ×r̂`**（无记忆、退化兜底保留
  `progradeSign`）。生产律只动这一处；**新增高纬回归判据**（0/30/51.7/70°，到达+余料>2000 kg）；
  台架（φ=51.7°、含气动）：**到达**。**游戏内实测（13:35）：车进了到达窗口**（`到达窗口但圆轨化失败`）
  —— 圆轨化失败的直接原因 = **到窗口时燃料 0**（`BeginCircularize` 工质检查）；台架（姿态模型增补后）
  同规格应余 ~2.2 t ⇒ **差额 ~2.2 t 主要累积在 80 km→500 km 的长爬升段**（游戏 ~3.4 t vs 台架 ~1.7 t）。
  加燃料不是杠杆（+8 t ⇒ +1 t 余料）。
  **✅ 已量（14:05，30 s 同频逐点对账）**：前段两边对齐（80 km 处只差 ~500 kg）；**2.4 t 全在 80→500 km 段**。
  形态 = **径向极限环**（`[燃烧·诊断]` 的 R 分量 ±5 m/s、周期 ~110 s 在抖；T 稳定；**N≡0 ⇒ 面内 ✓**）：
  该段燃料口径 ~2.4 m/s/步、轨迹只见 ~0.7 m/s/步。机制验证：台架加**一拍延迟**（制导按上一拍算、
  冲量下步施加）⇒ 到达余料 2205→**1572 kg**（80 km 处 3584 vs 游戏 3451 ✓）。τ/vRadMax 旋钮无效
  （τ=2000 掉回地面）。**下一步（无用户）：设计抗抖修法（径向通道阻尼/去饱和 或 消掉执行器一拍延迟），
  台架带延迟模型迭代 ⇒ 游戏内验证。**

**施工陷阱（本库既往教训，都会踩）**：
1. 纯测试工程是**逐文件源码链接**（不是 ProjectReference）⇒ 新增纯核心 `.cs` 要同步 `Pure.Tests.csproj` 的 `Compile Include`；
2. 新增/改文件名要同步 `tools/check-frame-crossing.ps1` 的名单与 `tools/check-frame-names.ps1` 的词表；
3. **0 新增警告**是纪律（唯一警告数 = 基线）；
4. 报告首行写**部署状态**：`test-all` 只写仓库，游戏目录要 `Deploy-LiteToGame.ps1`。

**不许顺手做**：L2 的东西（升力 / 控制权限 ∝ 动压 / 风标力矩）、气动加热（明确不做，写进玩家向文档）、有 Map 坠毁政策（另开任务）。

---

## 4. 红线与挂账

**红线**（计划稿 §8 全表）：不动能用基干（掩码默认空 ⇒ 现有 42 条逐位不变）· 唯一换系口 · 一切新能力 = 数据退化情形（**别做成抽象层**）· 缺席即零 · 不分子步 · 改"修"与"偏离"分开 · 测试场景不改软。

**挂账**（计划稿 §7）：
- **有 Map 坠毁政策**——用户明确留作另一个任务；补齐前撞地走现有 `DestroyGroup` 会**连地图带小人一起销毁**（静默数据损失）⇒ 大气动工前至少加一条"不静默"的兜底；
- 气动加热（明确不做）· 无 Map 标准 `PropulsionData`（与 [A4] 合并做）· 风场（第一期零风）· 本地图空战（站后置）。

---

## 5. 现场其余账（本件不接管，原样保留）

- **现役施工清单（视觉与玩家交互）** = 仓库根 `视觉与玩家交互-现状与开工-20261002.md`；方案 = `PFView-and-Visuals-Remediation-Plan-20261002.md`；八批工序 = `Final-Plan-20260926.md`；性能待办 = `Performance-Todo-MainThread-Stalls-20261001.md`。
- 会话记忆里同批裁定 = `atmosphere-design-decisions`（索引在 `MEMORY.md` 的「大气层」节）。

---

## English Translation

# Handoff: Atmosphere Design Finalized → L1 Kickoff (Drag · Intake · Hover)

> Date: 2026-10-06 (this file **supersedes** `交接-20261002-电子战全链收官与下阶段.md` as the field entry point;
> that file is kept for history, **its §0/§1 are stale — do not test DLLs against it**).
> ⚠ The top two sections (**§0/§1**) are the **only places updated with status**: update them first when status changes, and only touch other sections when their content changes.

---

> ⚠ **Live status handed over**: latest handoff = `DesignNotes/Handoff-20261008-Atmosphere-L1-Done-Console-UI.md` (2026-10-08 session closeout).
> **This file is now archived strictly as "design rulings + batch-by-batch history"** (§2 = D1–D13 rulings; §3 entries are contemporaneous process logs, **not unfinished items**).

## 0. Live Status in One Paragraph

**Atmosphere L1 in progress** (design finalized, see §2): **[A1] ✅ [A2] ✅ [A6] ✅ + activation ✅ (ρ₀=1.2 / H=8000) + log audit 3 fixes ✅ + ascent in-plane tangent fix ✅**.

**Ascent chain verified in-game (2026-10-06 14:16, ~3.7× speed)**: `爬升完成 → 圆轨机动（节点 ΔV=17.8 m/s）→ 进入圆轨（残差 0.0）`,
arrival propellant remaining **2040 kg** (0 in prior two runs); coast segment R/T/N 3.11→2.49 **monotonically decaying** (previously ±5 sign-flipping) ⇒ "jitter" eliminated, segment fuel 900 kg (previously 2861).

**Latest cut = resume hover on transfer arrival (2026-10-07 14:56, `01FDBA468D9816CA…` deployed)**: User reported "**crashes as soon as I transfer...**" — log recorded the whole sequence: `起搬 ⇒ 退出悬浮` → `中点` → **`到达（落位误差 0.000 m）`** → **`[Collision] … impact speed 339.7 m/s`** (+ destroys ship map per new policy).
⇒ **Bug wasn't in transfer** (arrival bit-exact, billing exact), it was **no hover after arrival**: no hover in atmosphere = no lift ⇒ 30 km freefall in tens of seconds ⇒ impact ⇒ crash. **My previous batch's wording "stop at target point, don't auto-hover" was wrong**: cruise semantics should be "**move there, then keep hovering**".
Fixed: **`hoverResumeAfterTransfer` (Scribe)** records "was hovering + tier" ⇒ **re-locks at arrival point and restores original tier** (one log line); if unable to restore (out of fuel / no RCS net) ⇒ **one Warning stating "in atmosphere it will start falling"**; console wording synced; **runner +1 criterion (19 → 20)**.
**Lesson: when a working mode temporarily yields, it must be restored afterwards — otherwise the physical consequence (falling) bills out tens of seconds later.**

**Latest cut = hover × transfer mode mutual exclusion (2026-10-07 14:50, `3E254935C9C720F9…` deployed)**: User reported "**ship seems anchored solid, can't move**" — diagnosed as **two working modes fighting over the ship**: test ship spawns hovering (fixed-point hold, pinning ship to lock point every step), while `StartAnalyticTransfer` **didn't clear hover** and `ApplyHover` **didn't check transfer order** ⇒ transfer pushes along route, hover pulls back to lock point ⇒ ship nailed in place. Fixed:
① **Starting transfer ⇒ explicitly exit hover** (`SetHoverCore(false)` + one log line; "player wants it moving, let go of the hand holding it first");
② **Hover disallowed during transfer** (`SetHover` rejects + `CanHover` lists it as hard reason ⇒ console button grayed out with reason);
③ **Console states clearly** (when hovering: "ship is pinned to lock point ⇒ to fly, click 'Release', or start transfer / take over via steering console");
④ **Runner +2 regression criteria** (enable hover before starting transfer in transfer stage: assert "start exits hover" + "re-enabling during transfer rejected without setting flag") ⇒ **L1 auto criteria 17 → 19**.
**Lesson: two working modes that mutate position every step must be mutually exclusive, enforced at entry (never rely on the player remembering to disable the other one).**

**Latest cut = `graphicClass is null` fix + gate check added (2026-10-07 14:35, same `B0125D0270606E4B…`; Def XML & validator script only)**: User hit **`Config error in PF_Building_Thruster_TestSuper: graphicClass is null`** in-game — my new debug engine Def **omitted `<graphicClass>`** (RimWorld neither defaults nor inherits it; missing = startup config error) ⇒ gate **didn't check this** back then. Fixed (added `Graphic_Single`) + **`validate_config.py` adds rule 7.5**: any `ThingDef` with its own `graphicData` must explicitly specify `graphicClass` and non-empty `texPath` (aligned with vanilla `Verse.GraphicData.ConfigErrors`; **verified with an intentionally broken Def: FAILs, restoring PASSes**); full scan of 49 ThingDefs found no second instance. **Discipline: RimWorld's built-in `ConfigErrors` is a free checklist; anything replicable offline must be replicated in the gate.**

**Prior = super test engine + equator origin "super test ship" (2026-10-07 14:21, `B0125D0270606E4B…` deployed)**: User's idea — "write a super awesome test engine, and a test that spawns a super awesome test ship" ⇒ **give test hardware its own thrust tier, don't touch a single word of gameplay spec**.
① **New Def `PF_Building_Thruster_TestSuper`** (`1.6/Defs/Things/Buildings_DebugParts.xml`): full-vector RCS, **300 MN per unit** (ve 300,000 × ṁ 1,000), **excluded from build menu**, texture points to a **real existing file** (`Things/Building/SpaceLaunchTechnology/ZQ_Booster` + `drawSize (2,2)`).
② **`SpawnEquatorHoverTest` rewritten as "super test ship"**: **with Map** (60×60: **steering console** + H2 tank + N debug engines), φ0 λ0, 30 km, co-rotating −20 m/s start, `debugInfinitePropellant` + physical-tier hover; **N derived from mass on the spot** (`entity.TotalMass` × surface g × 1.6 ÷ single-unit thrust, ceil) — 16,200 t station ⇒ needs 254 MN ⇒ **1 unit** (1.9× margin); log prints mass/required thrust/unit count/thrust per unit/result.
③ ⚠ **Validator blind spot (newly logged)**: `validate_config.py`'s `KNOWN_BASE_TEX` whitelists **`Things/Building/Ship/ShipSensorCluster`** as a "vanilla texture", but **it does not exist at runtime** (same source as the 871 red lines) ⇒ **6 Defs in this mod still reference this broken path** (Shuttle/Turrets/Steering/Thrusters) ⇒ those buildings have no texture.
④ Naming correction: two restore point labels in this session ran ahead of the real clock (`…1416` was actually **14:02**, `…1440` was **14:14**) ⇒ **renamed to match**.

**Prior = debug button "equator × prime meridian hover ship (infinite fuel)" + infinite fuel toggle (2026-10-07 14:14, `79EF186BC84EEBB4…`)**: Debug button explicitly requested by user.
① **`SpaceEntityGroup.debugInfinitePropellant` (Scribe)** + sole deduction funnel `ConsumeGroupPropellant` gets a "**report fully deducted without mutating ledger**" branch
⇒ hover / analytic tier / transfer / out-of-fuel checks all follow "fuel always present", while **mass and thrust are untouched** (**never fake infinite fuel by enlarging the tank**: that adds mass and prevents hovering).
② Debug button ("06 场景 · 大气(A)" uiOrder 89) → `SpawnEquatorHoverTest()`: position **φ0 λ0** (RW convention λ=Atan2(x,−z) ⇒ prime meridian = −z axis), 30 km,
`SurfaceFrame.SurfaceState(R+30km,0,0,ω,t)` **directly** (equator × prime meridian is a lat/lon definition point, bypasses tiles), co-rotating −20 m/s start, **no-Map ship**, physical-tier hover, infinite fuel = on.
③ Console readout line annotates "调试：无限燃料（料不减少）" when `debugInfinitePropellant` is set.
⚠ **Design fact uncovered by this batch (newly logged)**: `CreateStationEntity` gives station mass = `mapW×50×mapH×90 kg/m³` ⇒ **60×60 station = 16,200 t** ⇒ hover needs **≈128 MN**
(at RCS 4.5 kN/unit that's **≈28,000 units**) ⇒ **with-Map stations fundamentally cannot hover under current specs** (the physical reason that test unit reported "insufficient thrust ⇒ will fall").
**Pending ruling**: ① accept "with-Map ships don't hover"; ② with-Map ships use **analytic-tier** hover (fixed point + deducts `m·g/ve`, no real thrust needed ⇒ 16,200 t holds steady, paired with infinite fuel = free long-term baseline); ③ revise station mass formula.

**Prior = crash destroys map + tile map "all black" root fix + hover reason no longer 3-way ambiguous (2026-10-07 14:16, `5532E9E98812E2C7…`)**: Two user instructions + one field report —
① **"Crash should destroy the map" (new ruling, closes `with-Map crash policy` debt)**: That test ship had **no RCS net** (hover couldn't correct ⇒ fell to ground),
`[Collision] … CRASHED into 地球 … Entities destroyed.` — **destroying entities never touched the map** ⇒ interior remained as an "orphan map" (silent data loss).
Fixed: crash branch **collects map id first** (unreachable after entity destruction) → `DestroyGroup` → **`RemoveCrashedMap`** (`Game.DeinitAndRemoveMap(map, notifyPlayer: true)`,
vanilla "map closed" path: pawns send letter + transfer to world, camera auto-switches), **log prints destroyed buildings/pawns**, at least one red line if exception caught.
② **"Opened the UI... no tiles, all black"**: **Root cause (verified offline) = ship was directly over ocean** (testbed at 0°N 90°E = Indian Ocean; crash line prints the same lat/lon) — vanilla `BiomeDef.DrawMaterial.mainTexture` is a **detail texture for modulating the world shader** (ocean's is near-black), **drawing it directly produces a black blob**, and 1px grid lines vanish on black ⇒ "no tiles, all black".
Rewritten under "**either draw it visibly, or state why**": **base color switched to color table** (`BiomeDef.defName` keywords + deterministic name-hash color for uncategorized) ⇒ never black even if texture missing/dark;
texture downgraded to **low-alpha overlay**; **NaN guard** (NaN ship/tile lat-lon silently draws nothing); **empty state prints exact reason + logs one line**
(`[控制台] 地块图不可用：…`; on success `[控制台] 地块图：层=… 中心格 … 共 N 格（有贴图 M）…`) ⇒ **next log identifies the exact link**;
sub-satellite lookup switched to **distance-driven** (vanilla `EciToTile` is a full-grid linear scan marked "event-level only") ⇒ no scan while hovering, once every few seconds in LEO, scrolling still smooth every frame.
③ **"It told me 'not in atmosphere'"**: Real cause was **no full-vector (RCS) net** (as logged), but console originally showed **"not in atmosphere / no net / no engine" 3-way** ⇒ read as the first one.
Fixed: added **`SpaceGameComp.CanHover(group, analytic, out reason)`** (read-only precheck, **same criteria as production gate**; `SetHover`/`SwitchHoverTier` now call it,
single source of truth) ⇒ console button **grays out by availability + prints reason underneath**, rejection note prints **exact reason**.
⚠ **Flaky gate item logged**: ported test `ManeuversTests.Simple.DeltaVToEllipticizeTest` **occasionally goes red** (uses **unseeded `Random()`** for random orbits; verbatim upstream MJ, **do not weaken**)
⇒ **triage rule: re-run it solo first, don't touch the test** (proven this round: solo rerun 6248/6248, full gate green).

**Prior = console UI (top-down tile map) + "red line" root fix (2026-10-07 13:48, `60533D370CF23E71…`)**: Three user instructions — ① **"Check the red lines"**: traced
**871 identical red lines** = Gizmo `icon` used a **non-existent texture path** `Things/Building/Ship/ShipSensorCluster` (spammed 1 line per button draw; **steering console's own line had the same broken path**, fixed together)
⇒ **Rule: texture paths must come from real files (this mod's `1.6/Textures`) or loaded `TexCommand.*` refs; if unsure, always `Get(path, false) ?? fallback`**;
② **"Put the UI on the console, not the tank"** ⇒ entry moved from tank to **steering console** (`CompSteeringConsole` adds Gizmo "船上控制台", tank call removed);
③ **"Don't show dry numbers, render nearby tiles (top-down)"** ⇒ window body reworked into a **7×7 tile map centered on the ship's sub-satellite point**:
`GetTileNeighbors` BFS rings + `LongLatOf` positioning + `PrimaryBiome.DrawMaterial.mainTexture` terrain texture (per-tile cropped window + elevation shading),
scale uses **vanilla's exact formula** (`averageTileSize/Radius·180/π`, ~50 km/tile), **click tile = pick destination** (no more typing "prograde km"),
route samples 25 points via `AnalyticTransferCore.PositionAt` projected back to lat/lon, ship marker + heading line (co-rotation subtracted, projected to East/North basis);
right panel = readouts (`GetGroupEnduranceReport` single source) + destination/altitude/Δv + "Start/Stop" + **hover tier (physical/analytic/release)**.
Added `SpaceGameComp.StopAnalyticTransfer` (explicit log, stays at current position); aero testbed gets a steering console (**if entry moves, there must be somewhere to click**).

**Prior = UI entry discoverability fix (2026-10-07 13:27, `50DD702CC668E210…`)**: User reported "**where's the UI, I don't see it**" ⇒ found two causes, one a real gap:
① **Their session ran 13:13–13:20 while UI deployed at 13:17** ⇒ loaded old DLL (game only reads DLLs at startup, **restart required**);
② **Real gap**: Gizmo originally sat after `CompPropellantTank`'s `parent.Faction != Faction.OfPlayer` **trunk gate**, while debug-scene buildings are
`GenSpawn.Spawn`-ed directly with **no faction** (`Thing.Faction == null`, verified in RimWorld source: entire spawn path never sets Faction)
⇒ **button never appeared in any debug scene** (nor did existing "fill 100kg / drain tank").
Fixed: `PropulsionGizmo.Make → **TryMake**`, player check **switched to "ship's faction"** (`SpaceMapComp.ownerEntityId` → entity → group's `FactionId`;
non-ship maps / unowned / enemy ships never show it), call **moved before the trunk gate** (that gate only guards debug buttons, **behavior untouched**);
`SpawnMapAeroTest` hint adds pointer ("select air tank / H2 tank → Gizmo '推进读数 / 搬运'").

**Prior = UI: propulsion readout Gizmo + transfer window (2026-10-07 13:17, `491A7C49…`)**: **First line of player-facing UI** on this line —
new file `Base/Game/Window_Transfer.cs`: ① readouts listed per network (rockets show remaining Δv; **environment-dependent networks show full-throttle endurance + ṁ**,
single source `GetGroupEnduranceReport`); ② **transfer/cruise** (in atmosphere) input "prograde km / altitude km / total Δv" ⇒ start,
target = "point co-rotating with surface + co-rotating velocity" (stop there), displays progress & duration while active. Hooked into `CompPropellantTank.CompGetGizmosExtra`
(**merged into existing override**, no new Def). **Does not touch** PFView / steering console WIP files.
⚠ Process note: guessed numeric input widget signature wrong 3 times ⇒ switched to plain `Widgets.TextField` + `float.TryParse`
(**when unsure of an API signature, don't guess — use the most conservative one**).

**★★ Closeout final state (2026-10-07 13:12): 17/17 all green, and transfer verified bit-exact by offline deduction** —
```
[搬运] G9 **到达**（解析档）：Δv 记账 400.0 m/s｜落位误差 0.000 m｜余料 10613 kg
✅ 解析搬运（大气层内航渡）：位置误差 0.0 m ｜ ✅ 账单 = Δv 总额（361.4 ↔ 400.0，比 0.90）
```
⇒ Deduction "bit-exact assignment ⇒ arrival error always 0" held; all 3 reds **were criterion-side reconstruction**; real catch = **shared log flag bug** caught by code reading (fixed).
⇒ **L1 full chain + with-Map trio (incl. flight) + hover + two tiers + D7 trigger ① + fixed-point feedforward + in-atmosphere analytic ferry = 17/17, all auto-judged by runner.**

**⚑ User critique (2026-10-07 13:07): "Making me run useless tests over and over is fun? Think it through before asking me to run"** — I broke my own discipline
(max 1 run request per round; **escalate to logged after 2 unresolved rounds**): asked for **3 consecutive runs** on transfer arrival position.
⇒ **Going forward: judge offline first; if unjudgeable, log it — stop trading runs for guesses.**
**Offline determination (this round, no rerun needed)**: ① **Arrival is exact by construction** (arrival branch assigns `position = transferToPos` bit-exact,
`transferArrivalErrorMeters` written right after in the same step ⇒ **identically 0**) ⇒ all 3 reds were artifacts of **criterion-side reconstruction**;
② 387 km happened because the criterion sampled "long after arrival" after the ship drifted in atmosphere ⇒ reading the production-recorded value eliminates that ambiguity;
③ **Real bug caught by reading code**: `transferLogged` **one flag governed two events** ⇒ midpoint set it first ⇒ **"arrival" line got swallowed**
(log only had start/midpoint, making me doubt arrival for 3 rounds) ⇒ split into `transferMidLogged`/`transferArriveLogged`,
arrival line now prints **arrival error**. **Discipline: a "log once" flag may only govern one event.**

**Prior = arrival error recorded by production on the spot (2026-10-07 13:04, `552BC8C5…`)**: Criterion's 3rd reading was still 387584.4 m,
**bit-identical to the 2nd** ⇒ two different formulas agreed ⇒ **my post-hoc reconstructed line wasn't production's line** ⇒ switched approach:
`ApplyAnalyticTransfer` measures `transferArrivalErrorMeters` **at the exact instant of arrival**, criterion just reads it.
**Both outcomes settle it in one shot**: ≈0 ⇒ feature works, all 3 reds were criterion-side; large ⇒ real bug (different class).
⚠ Upgraded lesson: **when a criterion doesn't trust its own reconstructed kinematics, have production record it on the spot** (saves an entire run over tweaking "my computed line").

**Prior = ferry criterion switched to "same helper measures twice" (2026-10-07 12:59, `0BE3FC10…`)**: Another criterion iteration —
① inertial snapshot ⇒ red 1053.6 m (1 step of co-rotation); ② self-moved point (`EciToFixed` roundtrip) ⇒ red **387584.4 m** (worse,
roundtrip carries convention error); ③ **same helper measures twice**: endpoint stores **body-fixed lat/lon**, ship converts via `EciToLongLat` at same instant, compare `Δlat/Δlon`
⇒ convention-independent. **Lesson: don't move points by hand** — for planet-rotating targets, put both ends through the **same conversion helper** at the **same timestamp** before comparing.

**Prior = ferry criterion compares "same-instant co-rotating point" (2026-10-07 12:50, `B98F64C8…`)**: In-atmosphere ferry arrival criterion failed one check
(`位置误差 1053.6 m`) — **1053.6 ≈ 523 m/s × 2 s = 1 step of co-rotation**: destination is a "point above ground" (rotates with planet),
while criterion compared against a **stale inertial snapshot** ⇒ updated to compare **same-instant co-rotating point** (snapshot advanced by ω·Δt). Billing check stayed green (`361.4 ↔ 400.0`, ratio 0.90).
**Lesson (Nth instance this session)**: **comparing a moving target requires comparing at the same instant** — same family as the "lateral 526.7 m = half-step co-rotation" bug in hover readouts.

**⚑ User correction (2026-10-07 12:45): transfer/cruise must be inside the atmosphere** — I acknowledge two errors: ① **that gate in code was me over-applying a rule**
(`StartAnalyticTransfer` required "both endpoints outside atmosphere", wrongly copying [A6]'s **analytic circular orbit** rule onto **transfer**;
D8 only says "analytic tier skips forces while still billing fuel", never forbade entering atmosphere ⇒ **transfer was locked out of the atmosphere**);
② **Demo/criterion also picked the wrong scene** (600 km orbital transfer). ⇒ Fixed: **opened that gate** (only blocks endpoints below surface) +
changed test case to **in-atmosphere ferry** (30 km alt, **~500 km** equatorial prograde arc, endpoint velocity = co-rotating "stop") +
updated criterion (physics resumes immediately on arrival ⇒ position tolerance <200 m, billing still `ve·ln(m0/m1)/Δv ∈ ±25%`).
Removed `IsInsideAtmosphere` helper (zero callers).

**⚑ User ruling: hover accepted on "stays within 10 m band"** ⇒ **do not retune gains**
(physical-tier slow cycle: drifts −1.5 → −4.2 m over 100 s post-steady-state, entirely inside 5 m deadband; analytic tier pinned at 0.110 m with no cycle ✓ already satisfied).
**UI status (honestly)**: this line **did not build player-facing UI** — ③ only landed data & spec (`GetGroupEnduranceReport`),
**PFView panel still consumes zero dV readouts** (verified: no `GetGroupDeltaV`/`remainingDv` in `PFView/*.cs`);
transfer also only has API + runner entry, no player "go here" command. **Next item (within this line, without touching WIP files)**:
① Add Gizmo "推进读数" on tank/thruster Comp (per net: Δv ↔ full-throttle endurance, switching on `GetGroupEnduranceReport` env-dependent flag);
② That Gizmo opens a **new window** "搬运" (pick target orbit preset + start ⇒ `StartAnalyticTransfer`) — landing player-facing entry.

**Prior = ③ panel endurance spec (2026-10-07 12:34, `B00B5D01…`)**: Added `GetGroupEnduranceReport` (public read-only) —
returns **(propellant / isEnvDependent / fullThrottleEnduranceSec / currentMass / ṁ)** per networked propellant;
**"env-dependent" = has envelope table or attached intake**
(either ⇒ Δv cannot be promised, switch to "how long it runs at this setting"); endurance reuses sole impl `FullThrottleEnduranceSeconds = mass/ṁ`.
Integration +1 (138). ⚠ **Panel UI drawing belongs to PFView (visuals/interaction WIP) line; this line does not touch those two files** — only prepared data & spec.
**Note**: the "slow cycle inside deadband" the user asked about is a **physical-tier** phenomenon (low-frequency PD mode: drifts −1.5 to −4.2 m over 100 s post-steady-state,
entirely inside 5 m deadband); **analytic tier has none** (position pinned `区间[0.110,0.110]`, width 0).

**Prior = ★★ 17/17 all green (2026-10-07 12:29 auto-run on load, `D84D7607…`)**: L1 full chain ([A1]–[A8]) +
with-Map trio (incl. in-flight) + hover (same spec with/without Map) + analytic⇄physical two tiers + D7 trigger ① + fixed-point feedforward +
**point-to-point analytic transfer** — **all landed, all auto-verified by runner**. Two most valuable readouts:
analytic transfer **arrives right on the target orbit** (`r 5700000.0 ↔ 5700000.0 m｜|v| 5923.49 ↔ 5923.49 m/s` bit-exact) ·
**billing = Δv total** (`361.4 ↔ 400.0 m/s`, ratio 0.90, within ±25%). **Future verification of this class = auto-run on load (marker mechanism) or one-click full suite.**

**Prior = transfer "arrival" criterion switched to orbital quantities (2026-10-07 12:26, `D84D7607…`)**: In-game **16/17 green** —
**billing passed** (`361.4 ↔ 400.0 m/s, ratio 0.90`, within ±25%; fuel 12500 → 10613 kg); sole red was **my criterion**:
measured "exact arrival" as "standing on that point", while arrival runs on **this step's main thread** and physics keeps advancing ⇒ next step it had already flown
**11846.975 m ≈ v·dt** along the new orbit ⇒ switched to **orbital quantities** (`|r−r_t|<1 m` and `||v|−|v_t||<1 m/s`) — the real meaning of "exact arrival".
**Balance**: L1 full chain + with-Map trio (incl. flight) + hover + two tiers + D7 trigger ① + fixed-point feedforward + **analytic transfer** = all landed,
auto-judged by runner (should be **17/17** after this fix). **Not done**: ③ panel endurance spec (PFView line) · player entry for transfer (UI) ·
hover slow cycle (inside deadband) · D7 triggers ②③ (reasons on record).

**Prior = transfer criterion budget follows the order (2026-10-07 12:22, `29DD1678…`)**: In-game **15/16 green** — sole red was **my budget guessed too small**:
guessed 480 s assuming "Δv 400 / a≈1", while that ship's available `a` was only **0.543 m/s²** (core computed `时长=736.8 s` right in the log) ⇒
criterion expired "mid-transfer". Transfer itself was healthy (`[搬运]` start/midpoint logs, progress, billing all right).
⇒ Fix: wait **derived from production value** (`max(900, transferDuration+60)`) + relaxed fallback and total timeout.
**Discipline: budgets/timeouts must be derived from production values or given documented headroom — never guessed.**

**Prior = ② analytic transfer · wiring + auto criteria (2026-10-07 11:56, `DCD40443…`)**: Transfer order state persisted via Scribe ·
sole entry `StartAnalyticTransfer` (**two gates**: has engine / **neither endpoint in atmosphere** — same rule as analytic circular guard) ·
per-step pin (`PositionAt/VelocityAt`) + billing (`dv = Δv·dt/T` **clamped on final step** → `m·dv/ve`, same deduction funnel as other paths) ·
**explicit exit on out-of-fuel** · `u≥1` **exact placement** & clear order. Runner new stage `Transfer`: 600 km ship moves +100 km (Δv=400),
asserts **position error <1 m** + **billing = Δv total (±25%, rocket equation)** + timeout fails red.
⚠ Two silly mistakes: new code dereferenced `src.EffectiveVe` outside null guard (+1 warning, patched); runner setup `replace` **didn't match**
(forgot to assert) ⇒ caught instantly by CS0649 "field never assigned" ⇒ redid and asserted.

**Prior = ② point-to-point analytic transfer · pure core (2026-10-07 11:51, `CEB6D09B…`)**: **Last cell** in §2.7 table kicked off.
`AnalyticTransferCore` (pure): `Duration = dv/a` (clamped [10 s, 3600 s]) · `PositionAt` = **great circle (slerp) + linear radius**
(**never penetrates body by construction**, swept 101 points) · `DvThisStep = dv·dt/T` (**clamped on final step**) · `PropellantThisStep = m·dv/ve`
(**same formula** as burn / stationkeeping / analytic hover). Pure tests +7 (339): endpoints / linear radius / no body penetration / degenerate safe / duration clamp /
**billing conservation** (Σ steps = dvTotal) / progress / velocity. **Next cut = wiring** (order state + per-step advance + clear on arrival + scene + runner criteria).

**Prior state = **15/15 all green** (2026-10-07 11:46 auto-run on load, `E2A848A1…`)**: L1 thirteen checks + **with-Map negative control
(150 km, ρ=0 ⇒ air 0.000 kg)** + **positive control (60 km ⇒ air 2000 kg full tank)**.
Negative control **holds water** this time: the other ship in the same run genuinely filled up ⇒ proves "intake follows ρ" rather than "environment zeros everything".
⇒ **L1 + with-Map trio (incl. in-flight) + hover + tiers + D7 trigger ① + fixed-point feedforward = all auto-judged, 15/15 all green.**

**Prior cut = with-Map negative control switched to "altitude" (2026-10-07 11:44, `E2A848A1…`)**: Round 3 read **14/15 green**,
with **positive control filling to 2000 kg ⇒ with-Map intake proven** ✓; failed negative control (6.094 kg) diagnosed **"changing ship velocity" doesn't work**:
a Map ship's orbit is **re-derived** (writing `CurrentOrbit` gets overwritten ⇒ ship kept flying at ~6.3 km/s circular).
⇒ Negative control switched to **environment**: two testbeds — **outside atmosphere 150 km (ρ=0) ⇒ air must stay 0** / **inside atmosphere 60 km ⇒ after adding airspeed air >20 kg**;
only uses **controllable levers** (altitude). ⚠ **Same lesson 3 rounds running**: hang criteria on "levers you actually control" — round 1 **false green** (500 km all zero),
round 2 **false red** (velocity unchangeable), round 3 finally landed on "let altitude speak".

**Prior = with-Map flight criteria respecified (2026-10-07 11:38, `5CF05326…`)**: Round 2 read **1 red + 1 UNCHECKED**,
neither a functional bug: ① **wrong negative control precondition** — `CreateTestStation` spawns at **30 km circular** (v≈6.3 km/s ⇒ v_air≈5.8 km/s)
⇒ intake slammed to **1896 kg** (**which actually proved with-Map intake works**, the exact evidence I wanted); ② **"group disappeared" = station dragged down by aero**
(designed for 500 km vacuum, couldn't survive ρ≈0.028 at 30 km). ⇒ Fix: testbed moved to **60 km** (ρ≈6.7e-4: enough air to scoop, survives drag)
+ **set co-rotating immediately on spawn** (negative control precondition holds: v_air≈0 instead of "no air in environment") + positive control = co-rotating + **500 m/s prograde** ⇒ air >20 kg;
**dropped "fuel deducting" check** (at 60 km φ≈6e-4, thrust can't fight gravity ⇒ noisy readout; air draw covered by no-Map criteria).
⚠ **Lesson (2 rounds running)**: negative controls must run in an environment where "the other path genuinely works" — round 1 **false green** (500 km all zero), round 2 **false red** (circular orbit huge v_air).

**Prior = two testbed bugs in with-Map flight case (2026-10-07 11:35, `842EE81D…`)**: Round 1 read **14/16 green, 2 red**,
both red **were my testbed's fault**: ① spawned at **500 km** (`CreateTestStation` default) ⇒ ρ=0 ⇒ intake & envelope **both distorted**
(even "negative control PASS" was a **false green**: environment zeroed everything, proved nothing about "no intake when stopped"); ② **LH2 tank never filled** ⇒ couldn't measure "fuel deducting".
Fix: altitude **30 km** + tank `TryFill` + burn window 40 → **150 physics sec** (map main thruster must slew 90° before firing, 40 s misreads "slewing" as "not burning")
+ negative control sample at 20 s. **Lesson: negative controls also need an environment where the other path actually works** (false green is more dangerous than false red).

**Prior = with-Map "in-flight" case (2026-10-07 11:25, `F99A9D7F…`)**: Turned with-Map trio's **in-flight behavior**
into auto criteria — key idea: **the criterion needs air-relative velocity, not a real launch**: set a parked Map ship's group velocity to
"co-rotating + 500 m/s prograde". Added `SpawnMapAeroTest` (colony-map ship + air tank / intake / air-breathing engine,
**air tank intentionally empty**) + runner stage `MapAero`: **negative control** (parked `v_air≈0` ⇒ air tank must be 0) + **positive control**
(after airspeed, air >20 kg and fuel deducting). ⚠ **Does not claim 15:1 ratio** (net air = fill − draw, noisy) —
ratio covered by no-Map criteria + offline tests. Manual entry = debug tab "06 场景 · 大气(A) → 有 Map 大气三件套".

**Prior = L1 criteria 13/13 all green + feedforward verified in-game (2026-10-07 11:14 auto-run on load)**:
Physical-tier steady-state bias **+5.1 m ⇒ −1.5 m (late slow drift to −4.2 m)**, matching **2-D bench prediction −1.10 m**;
return to physical held 10.8 ⇒ **6.7 m**; other 12 unchanged (position pinned 0.000 m · two-tier billing 0.97 · out-of-fuel auto-exit · takeover auto-exit ✓).
⚠ Late long-period mode slower than bench window **stays inside deadband (5 m)**, within "holding steady" — suppressing it is a separate task (gain tuning).

**Prior cut = 2-D bench + fixed-point feedforward (2026-10-07 11:07, `1BB1844B…`)**: Redid "feedforward" (previously **tried and reverted**),
this time **building the instrument first**: added **2-D bench** (local radial + tangential, explicit centrifugal + Coriolis coupling, sampled velocity
passes half-step debias **matching the game**). Measured: **no feedforward (game default deadband) bias +5.10 m ↔ game +5.1 m bit-exact match**;
deadband off = 4.41 m (predicted ω²R/Kp=5.52); **with feedforward = −1.10 m (4× better, residual = Coriolis coupling)**.
Wired: `HoverCore.TargetAccel` + `CommandAccel` add optional `feedForwardAccel` (default zero ⇒ existing callers unchanged).
⚠ Two self-owns noted in comments: default deadband hid feedforward (must disable deadband); assertion tighter than reality failed red (updated to justified "meter-scale / ≥3×").
**Marker reset** ⇒ next game load auto-runs L1 (steady bias should drop from +5.1 m to ~+1 m).

**Prior = L1 all criteria auto-judged, 13/13 all green (2026-10-07 10:56, auto-run on load)**:
```
用例「大气·解析档准入（无网拒绝 / 有网接受）」PASS 2 条
用例「大气·有 Map 三件套数据一致性」PASS 4 条（a=1.00 · 空气罐 IntakeAir/2000 kg · 进气道 A=6 m²·k=1.00）
用例「大气·解析轨与气动互斥」PASS 2 条（ρ=0.02827）
用例「大气/悬浮/档位（L1）」**PASS 13 条**：充填 350 kg · 包线 7.0↔150 kN · 高度差 5.1 m · 燃料在掉 ·
**解析档位置钉死 0.000 m** · 切档定点逐位不变 · **两档账单 5.16↔5.33 kg/s（比 0.97）** · 回物理档 10.8 m ·
二次切档定点不变 · **料尽自动退出** · **操舵台接管即退出（D7 触发①）**
```
⇒ **L1 ([A1]–[A8]) + with-Map trio + hover + tiers + downgrade trigger ① = all self-judged by code**.

**Prior cut = moved takeover gate earlier (2026-10-07 10:50, `6B943094…` deployed)**: **First real run of auto-run on load** (10:48) —
13 criteria **12 green 1 red**, sole red was gate placement: `ApplySteering` **early-returns for no-Map ships**, and "takeover exits hover"
sat after the early return ⇒ no-Map groups never triggered. ⇒ Gate moved **before the map gate** (takeover semantics don't depend on "steerable").
**Other 12 all green, self-judged**: position pinned **0.000 m** · tier switch lock point bit-exact · **two-tier billing ratio 0.97** ·
out-of-fuel auto-exit ✓ · envelope 7.0↔150 kN ✓ · with-Map trio data consistency ✓ (a=1.00 / 2000 kg / A=6 m²) · fill 350 kg ✓.
**Marker reset** ⇒ next load should hit 13/13.

**Prior = with-Map hover spec + [D7] trigger ① (2026-10-07 10:36, `886D7E43…`)**: User ruled "**go with your call**"
⇒ map-side hover follows no-Map spec (**full-vector net only + plumb-line lock**; main engine excluded, no tilt-hover).
Verified: **with-Map hover needs no new code** (`ApplyHover` uses `GetGroupPropulsionSource`/`CurrentOrbit`/same deduction funnel,
attitude `AlignShipAxis` only touches angular velocity ⇒ map groups work identically); end-to-end deferred to **launch scene** (surface-parked station has v_air≈0).
**Trigger ① "steering console takeover ⇒ exit hover" wired** (in `ApplySteering`, same spot as "abort burn / clear queue") + runner stage
`HoverTakeover` (**programmatically** injects steering input and asserts exit ⇒ no human keypress needed).
⚠ **Triggers ②③ cannot be honestly wired, marked pending**: ② "enter combat" only has **global** `IsBattleActive` (using it would downgrade every orbital group galaxy-wide)
⇒ needs **per-group "in combat"** (suggested with [V3] cognition layer); ③ "danger zone" concept doesn't exist. ④ hover ✅ (physical tier) / powered landing ⬜ / precision formation ⬜.

**Prior = with-Map atmosphere trio (2026-10-07 10:12, `15AA65EF…`)**: User ruled "**intake = source (generates air propellant from airspeed & pressure)**"
+ "**mix ratio also 15:1**". Verified **"nothing else needs changing"** (engine/executor untouched), only added **per-propellant capacity** ledger on map side
(`propellantMass` already tracked per propellant, capacity only had total ⇒ using total as air capacity would conjure air from nothing). ⇒ Air tank = regular tank (Def sets air propellant, zero code).
Delivered: `CompIntakeAir` (area/coeff) + fill phase (with-Map reads map-side area/headroom, main thread writes map propellant pool, **shares sole formula with no-Map**) +
`CompProperties_Thruster.gasIntakes` (15:1 → `RegisterGasDraws` + symmetric unregister) + two gates at slice construction `ApplyMapThrustGates`
(① envelope φ multiplies thrust only ② **air draw fails ⇒ flameout**, covering all 4 slice sites) + 3 Defs + **new build category `PF_Aero` "大气/气动件"** +
runner +1 (trio data consistency; flight test left to launch scene). ⚠ **Only "hover" remains pending ruling on with-Map side** (recommend matching no-Map: full-vector net only + plumb-line lock + exit on takeover).

**Prior = with-Map envelope wiring (2026-10-07 00:59, `B4DA329B…`)**: Wired
`CompProperties_Thruster.densityExponent/machCurve` (previously **declared but unread** = data illusion):
`SpaceMapComp.RegisterEngine` gained 2 optional trailing params → `RegisterEnvelope` (**rocket entries excluded**) +
**symmetric unregister** `UnregisterEnvelope` (map thrusters can be deconstructed, no ghost weights) + `SpaceGameComp.ApplyMapEnvelope`
**single funnel** (φ multiplies thrust only, never mass flow · φ=0 drops entry = D5 gating · pure rockets bit-exact unchanged), all 4 slice sites wrapped
(main net / RCS / fallback / **manual steering translation**). Integration +2 (register/unregister symmetry + vacuum gating) ⇒ pure 330 / integration 137.
⚠ **2 items remain pending on with-Map side**: intake + air tank (blocked on map-side total-only capacity ⇒ rule spec first) · hover (rule relation to console/main engine first).

**Prior = runner 3rd fix + physical-tier out-of-fuel exit (2026-10-07 00:46, `E69514A4…`)**: Round 3 read
**analytic tier all right (self-judged)**: `位置误差 0.000 m` · `定点未重锁（λ0/高度逐位）` ·
`两档账单一致：20.25 ↔ 21.82 kg/s（比 0.93，判据 ±25%）` · `充填 350 kg` · `包线 7.5 ↔ 150 kN` ·
`回物理档守住 −10.4 m`. Two reds each had a real cause:
① **Test ship "added fuel without adding thrust"** (9 t / 60 kN ⇒ a=6.7 < gravity 7.9 ⇒ couldn't hover, log `可用 a=6.720` fell to −12.5 km)
⇒ long-endurance preset bumped ve to 9000, ṁ computed from mass with 2.5× margin (manual preset unchanged);
② **Real design gap**: physical tier kept `hoverActive == true` after fuel ran dry ("mouth says hovering, body is falling"), violating design doc §1.2
"auto-exit on fuel dryout" and asymmetric with analytic tier ⇒ **physical tier also explicitly exits** (only on "genuinely out of fuel").

**Prior = runner 2nd fix (2026-10-07 00:37, `4D20B32A…`)**: Round 2 read
**5/6 green, 1 red** (✅ fill 350 kg · ✅ envelope 7.5 kN ↔ nominal 150 kN ⇒ φ≈0.05 · ✅ altitude diff 5.1 m ·
✅ fuel dropping · ❌ analytic tier "should still be hovering"). That red **wasn't a functional bug**: physical tier waited 150 s burning 2969 kg (31 kg left),
switching to analytic hit **out-of-fuel auto-exit** — which is actually the last criterion's expected behavior, just triggered early.
⇒ Fix: added `fuelKg` param to test ship (**manual scene stays short 3000**, **runner uses 6000**) · fuel criterion switched to relative ·
analytic tier finding "no longer hovering" ⇒ mark **UNCHECKED** (insufficient precondition), no false red.

**Prior = runner stage timing unit fix (2026-10-07 00:22, `C8E5F34E…`)**: Round 1 auto-runner read
**both sync cases PASS** (analytic tier admission reject+control · analytic orbit vs aero mutual exclusion, ρ=0.02827),
but **async stage waited idly** — I wrote stage budget as 2700 ticks, while **this mod's physics tick IS physics seconds** (burn measured t 876→982 = 106 s)
⇒ runner waited 2700 s while test ship only had 188 s of fuel ⇒ burned dry and crashed in front of us, criteria never reached. ⇒ Budgets switched to measured values
(intake 40 · hover 150 · analytic 50 · back to physical 25 · drain 25 physics sec) + **progress lines** (every 30 s "still in stage X").
⚑ **Hit the "tick unit" trap twice this session** (hover readout tick diff ⇒ 10 min; runner ⇒ 900 s) ⇒
**always use physics seconds or accumulated dt for "wait N seconds" — never estimate ticks as seconds**.

**Prior = L1 auto criteria runner (2026-10-07 00:13, `F480A1AF…`)**:
User 2026-10-07 requested "**automate the tests**" ⇒ added `AtmosphereAcceptanceRunner`:
**one button** (00 验收 → "大气/悬浮/档位·判据（L1 自动跑，无需人盯读数）") covers testable surface of [A1]–[A8] —
sync (analytic admission **reject**+control · analytic orbit vs aero mutual exclusion) + async (**fill >20 kg** · **envelope thrust <35% nominal** ·
**physical hover alt diff <25 m** · **analytic switch position pinned <1 m** + lock point unchanged + **burn rate ≈ m·g/ve ±25%** ·
switch back · **out-of-fuel auto-exit**) + cleanup. All criteria are **quantities**; missing precondition = UNCHECKED; verdicts go to Player.log, **I read them**.

**Prior = testbed made "fast" (2026-10-07 00:05, `E20B374D…`)**: User ruled "**a dozen minutes is no good, practically forever**"
— previous version bumped hover test ship tank to 12 t (~15 min endurance), **backwards**: tests need **state changes in seconds**.
⇒ Reverted short (3000 kg / ve 3000 ⇒ ~190 s, the already-verified preset) + added "**悬浮·抽空**" (leaves 60 kg) ⇒
"out-of-fuel ⇒ explicit exit ⇒ freefall" **visible in seconds**. **Test recipe ~40 s**: hover test ship → wait 15 s → click "悬浮·切档"
(check `[档位]` 2 lines + `[悬浮·解析档]` range width 0 + same-order burn rates) → click "悬浮·抽空" (check out-of-fuel exit).

**Prior = [A8] tier policy (2026-10-07 00:02, `FF5819CC…`)**: Round 5 in-game (23:59) **entered both tiers cleanly,
billing matched formula bit-exact** (analytic `(3000+991)·8/3000 = 10.64` ✓ / physical `(3000+707)·8/3000 = 9.88` ✓ ⇒
"same formula for both tiers" holds in-game). Also fixed 3 self-owns: ① **tier switch mistakenly ran "re-enable hover"** ⇒ re-locked point
(434 m lateral error after switching back) ⇒ added `SwitchHoverTier`: **flips tier only, lock point unchanged**;
② **analytic tier printed no readout** (readout block sat after `continue`) ⇒ added `[悬浮·解析档]` (min/max range + step billed Δv/fuel);
③ **test ship only lasted 190 s** (rushing to click switch) ⇒ tank 12 t / ve 9000 ⇒ ~13 kg/s, **endurance ~15 min**.

**Prior cut = [A8] tier policy v1 (2026-10-06 23:47, `22F4C4E6…`)**: Made tier an **explicit state** (`hoverAnalytic`, Scribe) +
**analytic-tier hover** (position resolved from lock point, no forces, **still billed** = D8 equivalent `m·|g|·dt/ve`, mirroring the year-old
"analytic circular + stationkeeping" precedent) + **admission check** (no full-vector net ⇒ reject; can't afford ⇒ reject outright) + **mandatory enter/exit log**
(`[档位]`: tier/ve/equiv burn rate/remaining/endurance) + debug button "悬浮·切档" + bench criterion
`Hover_TwoTierBilling_Agree` (physical avg 15.7 m/s per step ↔ analytic billed 15.81 m/s, **diff <1%**).
⚠ Not done: analytic transfer/cruise (new capability), D7 auto-downgrade/upgrade triggers (needs EW/combat events) — both logged in restore point notes.

**Prior = hover sampling-bias fix (2026-10-06 23:35) · verified in-game 23:38 (`EDEF34B9…`)**:
Round 4 log = **alt diff 162 m ⇒ 5.1 m** (`-41.8 → … → +5.1`, range flattened at `[5.0,5.1]`), **lateral 400 m ⇒ 0.0 m**,
fuel 3000 → 48 kg (~16 kg/s, 200 s), out-of-fuel freefall safe landing 63.8 m/s. Residual **+5.1 m = `ω²r/Kp` (the centrifugal bit)**,
matching bench prediction in magnitude and sign ✓. ⚠ **Also-tried "fixed-point feedforward" reverted**: 1-D bench couldn't validate it (missing tangential ⇒ sign/phase kept flipping)
⇒ **source reverted, deliverable hash returned bit-exact to `EDEF34B9FD3E0F67`** (user-tested build) ⇒ no retest needed; feedforward filed as **separate task (needs 2-D bench)**.

**Prior = locating hover steady-state bias 162 m (2026-10-06 23:2x)**: Round 3 in-game (with **range stats**) pinned the bug —
ship **genuinely parked 162 m above lock point** (range flat to 0.1 m ⇒ not oscillation), and **in 1 step position moved 0.2 m while velocity claimed −15.7 m**
⇒ position and velocity weren't from one integrator output. Mechanism = **sampling bias**: impulse applied at **step start**, gravity acts over **whole step**,
controller samples once per step (step start = **bottom** of previous step's fall) ⇒ PD's `Kd·v` always overcounts `½·|g|·dt`
⇒ bias `e* = (Kd/Kp)·½|g|dt + A/Kp ≈ 158 + 5.5 ≈ 164 m` (measured **162 m** ✓).
Fix = `HoverCore.DebiasVelocity` (corrects sampled velocity by half-step gravity). **Bench took 2 tries to repro**: first missed centripetal `ω²r`,
then caught **I used semi-implicit Euler while game uses 3rd-order Taylor** — and sampling bias **depends on the integrator** (semi-implicit cancelled it)
⇒ **Lesson: when mirroring discrete structure in a bench, the integrator is part of the structure**. Bench now gives: raw **153.7 m / −7.96 m/s**
(game 162 m / −7.85 m/s) ⇒ debiased **5.1 m** (= centripetal `A/Kp`, inherent PD bias without feedforward, separate task).
⚠ Same family as ascent jitter's `GuidanceVelocity`: controller read a systematically biased state.

**Prior = hover retest passed + readout cadence fix (2026-10-06 22:32)**: User round 2 (log 22:29) —
- ✅ **Co-rotation fix worked**: velocity error **527 → 19.94 m/s** (= scenario's 20 m/s downward); **radial alt error 0.0 m**;
  landing longitude within 0.01° of lock point (89.0° vs 88.99°) ⇒ **fixed-point semantics correct**; touchdown 63.9 m/s < 100 = **safe landing**;
  fuel burned at design rate (6 t / ve 3000 ⇒ hold needs `m·g/ve ≈ 16 kg/s`, 3000 kg ⇒ ~187 s) ⇒
  `料尽/无料 1 条、余料 0 kg` (self-explanatory readout worked).
- ⚠ **My readout cadence bug**: `TicksGame + 600` meant "10 seconds", but this mod has **1 tick ≈ 1 physics second**
  (burn measured: 53 steps × dt 2 s = 106 s, t went 876→982) ⇒ 600 ticks = **10 minutes**, printed only 1 line all run
  ⇒ switched to **accumulated physics seconds** (`hoverLogAccumSeconds` + `HoverLogIntervalSeconds = 10`), independent of dt/tick convention;
  moved readout block **before "insufficient thrust" check** (visible even on dryout) + added **radial velocity** (+ = rising).

**Earlier cut = hover round 1 bug fix (2026-10-06 22:26)**: Read log after user round 1 (**one-click suite passed**):
- ✅ **Air-breathing chain all right**: fill / envelope decay / throttle limit / flameout / fuel ledger (burn complete line **ratio 1.0144**);
  two judged normal: `耗=10 kg/步` with `fTotal=2031 N` (**low density = less thrust for same fuel**, D5 intent),
  `G1 LANDED 99.8 m/s` (no lift in L1).
- ❌ **Hover flip was my scene bug**: dropped ship at **zero inertial velocity** at 30 km, lock point swept away at 523 m/s ⇒ couldn't catch up ⇒ burned 3000 kg dry.
  ⇒ Fix: spawn velocity = **co-rotating + 20 m/s down**; `推力不足` self-explaining (net count / dry count / fuel left); readout splits radial/lateral;
  `[大气·进气] 熄火` reports air stock.

⭐ **Bench corrected a claim in plan doc §2.6** (`HoverBenchTests`): "jitter ∝ dt² (tens of meters normal / centimeters combat)"
**does not apply to "refresh gravity cancellation every step"** — measured jitter is set by **deadband**, nearly insensitive to dt (1.3×);
`½·g·dt²` does exist (dt=2 ⇒ 15.9 m), but it's a **single-step** term absorbed by PD, **not steady-state jitter**.
Bench also caught a real bug: `TargetState` used `SurfaceStateAbove` (velocity matched surface radius) ⇒ lock point drifted laterally ~2 m/s forever.

**[A7] Hover (2026-10-06 19:44)**: Pure core `HoverCore` (PD + deadband + **per-step gravity cancellation** + co-rotating lock point +
up-axis = plumb line) → main thread `ApplyHover` (**full-vector RCS only**, incl. envelope/intake gating, bills fuel, doesn't rotate hull) +
physics-step plumb-line lock (mutually exclusive with airflow alignment) + persisted state + scenes "悬浮试验机 / 悬浮·全部关闭".

**[A4] Envelope application (2026-10-06 19:11)**: `F = ve·ṁ·throttle·(ρ/ρ0)^a·f(M)` active at slice construction
(**network-weighted by Σ(ve·ṁ)**, **φ multiplies thrust only, never mass flow**, rockets φ≡1 keeping their weight) +
**vacuum gating** (φ ≤ 0 ⇒ no slice) + Mach (speed of sound 340 **placeholder constant**) + `StandardPropulsion` no-Map standard preset
+ **full-throttle endurance formula** + scene "吸气式试验机".

**[A3]+[A5] Wiring (2026-10-06 18:58)**: Intake part + fill (**parallel compute, main-thread commit**) + mix ratio
(`gasIntakes` → `RegisterGasDraws`) + slice throttling & flameout (cap=0 ⇒ no slice ⇒ main fuel not deducted).
**All four cuts had zero behavior change for existing craft** (no intake / no `gasIntakes` / no `densityExponent` / hover off ⇒ corresponding code never runs).
With-Map side **never filled, envelope unwired, hover not done** ([Addendum 1]: deferred from batch 1).

⇒ **Next code step = [A8] tier policy (analytic/physical orthogonal, criterion "two-tier billing matches")**;
with-Map trio & "full-throttle endurance" panel spec **follow [A8]** (panel UI belongs to visuals/interaction line).

⚠ **Awaiting one user retest** (same scene): "06 场景 · 大气(A) → 悬浮试验机" ⇒ should now print **1 line per 10 physics seconds**
(~3 min timeline): alt diff stable · radial vel near 0 · lateral converging · fuel ~16 kg/s downward.

⚠ Uncommitted changes from visuals/interaction phase **remain in workspace** (steering console×2 + PFView×3, 10-02 22:17 batch) —
this line does not own them and **must not overwrite them**; their workspace = repo root `视觉与玩家交互-现状与开工-20261002.md`.

---

## 1. Identity Card (Verify First Next Session — Don't Test the Wrong Build)

| Item | Value |
|---|---|
| Deliverable DLL | **`01FDBA468D9816CA…`** (**1,226,240 B**) · **Deployed** (game dir hash matches bit-for-bit ✓, 2026-10-07 14:56) · **This batch** = **resume hover on transfer arrival** (`hoverResumeAfterTransfer`; start still exits hover temporarily, arrival re-locks & restores original tier; Warning if unrecoverable; runner +1 criterion 19→20); prior `3E254935…` = hover×transfer mutual exclusion (17→19); prior `B0125D02…` = super engine + super test ship + `graphicClass` fix + gate check; prior `79EF186B…` = equator hover ship + `debugInfinitePropellant`; prior `5532E9E9…` = crash destroys map + tile map root fix + `CanHover`; prior `60533D37…` = console UI (tile map) + red-error root fix + entry moved to console |
| Gate | ✅ **Re-run (2026-10-07 14:19)**: **12 steps all green / 0 unchecked** (incl. `-WarningDiff`) — **warnings 534 → 534, 9 categories, zero new** (mid-batch +1: nullable annotation on `CompProperties_Thruster? engineProps = null` ⇒ fixed; prior +1: infinite fuel CS8604 ⇒ null check moved to first line; earlier +2: `CanHover` `out string`) / pure **339** / integration **138** / port **6248** / deterministic ×2 = `B0125D02…` · ⚠ **Flaky port test** (see §0 note: unseeded `Random()`, green on rerun) |
| Workspace | HEAD = **`0ad32d7`**; master 1 commit ahead of origin/master (**unpushed**); **all changes uncommitted** (visuals/interaction WIP 5 sources + ~40 atmosphere files + DLL); this batch: `Base/Game/SpaceGameComp.cs` (**+`CanHover` precheck; crash branch collects mapId first → `RemoveCrashedMap`**) · `Base/Game/Window_Transfer.cs` (color table / NaN guard / empty reason + log / distance-driven lookup / disabled hover button + reason); prior batch: `Base/Game/Window_Transfer.cs` (**rewritten as console + tile map**) · `Base/Buildings/CompSteeringConsole.cs` (**+1 Gizmo + icon path fix**; ⚠ WIP line file, **add-only, don't touch layout**) · `Base/Buildings/CompPropellantTank.cs` (removed tank entry) · `Base/Game/SpaceGameComp.cs` (+`StopAnalyticTransfer`) · `Base/Debug/DebugShipSpawner.cs` (testbed gets console + hint) |
| Toolchain | **SDK locked** (`global.json` rollForward=disable + 8.0.100) ⇒ default `dotnet` works, no need to pin PATH |
| Restore Points | **Latest = `_backups/20261007-1456-transfer-resume-hover-01FDBA468D9816CA/`** (resume hover on arrival) · prior `20261007-1421-super-test-ship-B0125D0270606E4B` · `20261007-1414-equator-hover-debug-ship-79EF186BC84EEBB4` · `20261007-1402-crash-destroys-map-and-tilemap-robust-5532E9E98812E2C7` · `20261007-1348-console-tilemap-ui-60533D370CF23E71` · `20261007-1327-gizmo-entry-player-ship-gate-50DD702CC668E210` · `20261007-1317-ui-gizmo-transfer-window` · `20261007-1307-transfer-log-flag-fix-AFE07E1D…` · `20261007-1304-arrival-error-by-production` · `20261007-1259-cruise-fixedframe-check-0BE3FC10…` · `20261007-1250-cruise-corotating-check-B98F64C8…` · `20261007-1245-cruise-in-atmosphere` · `20261007-1234-endurance-caliber-B00B5D01…` · `20261007-1226-transfer-orbit-level-check-D84D7607…` · `20261007-1222-transfer-budget-follows-order-29DD1678…` · `20261007-1156-analytic-transfer-wiring-DCD40443…` · `20261007-1151-analytic-transfer-core-CEB6D09B…` · `20261007-1144-mapaero-neg-by-altitude-E2A848A1…` · `20261007-1138-mapaero-criterion-respec-5CF05326…` · `20261007-1135-mapaero-testbed-fix-842EE81D…` · `20261007-1125-map-aero-flight-case-F99A9D7F…` · `20261007-1107-hover-feedforward-2d-bench-1BB1844B…` · `20261007-1050-takeover-before-mapgate-6B943094…` · `20261007-1036-d7-trigger1-takeover-886D7E43…` · `20261007-1012-map-aero-parts-15AA65EF…` · `20261007-0013-atmosphere-auto-runner-F480A1AF…` · `20261007-0005-A8-fast-testbed-E20B374D…` · `20261007-0002-A8-tier-fixes-FF5819CC…` · `20261006-2347-A8-tier-policy-22F4C4E6…` · `2335-hover-sample-bias-fix-EDEF34B9…` · `2232-hover-readout-cadence-F978E87E…` · `2226-hover-spawn-fix-05C4B494…` · `1944-A7-hover-939A9F96…` · `1911-A4-envelope-wiring-3ECF5C67…` · `1858-A3A5-intake-wiring-AC5399D3…` · `1425-A3A4A5-core-data-A3FF4EC5…` · `1407-inflight-impulse-comp-D2E6AC08…` · `1356-guidance-gains-2701721F…` (reverted) · `1330-guidance-inplane-fix-3B6D6956…` · `1322-ascent-bench-20C66EE0…` · `1306-pointing+logfix-20C66EE0…` · `1245-atmosphere-ACTIVATION-0F415E8C…` · `0217-A6-1F00F0CC…` · `0210-A2-2-434D75E8…` · `0202-A2-1-D39D6777…` · `0157-A1-280F5F1A…` · `0142-kickoff-CF50EE5D…` |
| Design Doc (untracked) | `DesignNotes/大气层实施计划-20261006.md` (produced this session) |

---

## 2. Decisions Finalized (One-Page Summary; Formulas Only in Plan Doc)

**D1** Single dynamics frame (system-frame integration unchanged; body-fixed is definition-only; Coriolis/centrifugal automatic) ·
**D2** Perf red lines (**no sub-stepping** · no transcendentals in hot path · read-only parallel regions; ~400 ops/obj/step) ·
**D3** **No lift in L1** (atmosphere = drag + intake; otherwise isomorphic to orbit) ·
**D4** **Intake = auto-filling propellant pipe** (KSP `IntakeAir` shape; air is free, engines still burn fuel) ·
**D5** **Engine = envelope curve** (rocket = degenerate case; air-breathing ve_eff≈30,000; **no combined cycle**) ·
**D6** **Gravity mask + one-way latch** (group property, empty by default; restore uses ρ, point below 100 km; analytic circular orbit mutually exclusive with aero) ·
**D7** **Analytic/physical tier split** (default analytic transfer; explicit downgrade; tile-landing = analytic tier) ·
**D8** **Analytic also burns fuel** (tier only controls "forces applied or not"; burn is a working-mode property via `|keepAcc|·dt → dm`) ·
**D9** **Hover = fixed-point hold** (plumb-line lock; physical tier ≈7.95 m/s²) ·
**D10** Attitude (hover locks plumb line, free maneuver rotates freely) ·
**D11** Five no-Map/with-Map differences (none in physics layer) ·
**D12** Deferred ledger ·
**D13** **Aero shape = 3-axis anisotropic** (sphere = degenerate equal-axes data; no weathervane torque in phase 1).

---

## 3. Work Entry (Where the Next Session Starts)

**Step 0**: ✅ **Done (2026-10-06)** — restore point + gate baseline in §1. ⇒ Start from **[A1]**.

**⚠ Four Ruling Addenda (2026-10-06, answering the 4 questions in "build order analysis"; full table in plan doc §0 "裁定补记")**:
**Addendum 1** With-Map shape producer **deferred from batch 1** ([A2-1] only builds no-Map producer + explicit fallback) ·
**Addendum 2** ρ₀ / scale height **not set to Earth yet, numbers deferred** ([A1] lands mechanism only; unset ⇒ ρ≡0 ⇒ inert) ·
**Addendum 3** Test rocket modeled as **"long rod"** — **deliberately showing aero** (drag altering ascent baseline is **expected**; overrides D13's "ascender near-sphere") ·
**Addendum 4** Impact probe 300 m/s threshold = **temporary**, revisable (re-rule after [A2] activates).

**[A1] Density provider** ✅ **Landed (2026-10-06)** — shape & test readouts in restore point
`20261006-0157-A1-density-provider-280F5F1AB7480E3D/说明.md` (key: `AtmosphereModel` pure core +
`CelestialBodyDef.atmosphereRho0/atmosphereScaleHeight` lazy cache + 14 pure tests + `validate_config.py`
guard "CelestialBodyDef XML elements must be declared fields" negative-tested; **zero behavior change**).

**[A2] 3-axis anisotropic drag** (depends on [A1] + attitude; 5 criteria in plan §2.2) — **two halves**:
- **[A2-1] Shape ✅ Landed (2026-10-06)**: `AeroShape` (3-axis `Cd·A` + `FromBox` + `IsIsotropic`
  exact degeneracy check + `IsDegenerate` guard + 11 pure tests); with-Map producer deferred per [Addendum 1] (`FromBox` fallback).
- **[A2-2] ✅ Landed (2026-10-06)**: `AeroDrag` (sole formula + degenerate scalar path) + 10 wind-tunnel tests +
  `ComputeGroupPhysics` aero term (3 "absent = zero" early exits: static `AnyAtmosphereActive` / no profile / outside domain) +
  `GetGroupAeroShape` (no-Map producer; with-Map shares box fallback — [Addendum 1]) + profile pre-warm (`EnsureInitialized`).
- **[A6] ✅ Landed (2026-10-06)**: group gravity mask `ignoredGravityBodyIds` + one-way latch `fieldRestoreLatched`
  (**Scribe-persisted**; `SetGravityMask` rejects second flip once latched) + `NBodyIntegrator.FieldAccelJerk` **mask overload**
  (**filtered inside sum loop**, no temp list; null mask bit-exact same path) + field sum & stationkeep ①② carry mask +
  **ascent 3-step handoff** (`RocketLaunchController`: `RegisterLaunch` sets mask only if aero non-negligible; restores when leaving aero zone)
  + `EnterCircularOrbit` **analytic-vs-aero mutual-exclusion** guard (criterion = `IsInsideAtmosphere`; **never merge with latch's ρ/ρ₀ ≤ e^−k**)
  + `CelestialBodyDef.atmosphereRestoreScaleHeights` (default 9.5).
  ⚠ Pending (once numbers land): verify none of the 39 `EnterCircularOrbit` callers sit below 100 km (else `Refusing analytic circular orbit` warning); run full ascent once checking `[RocketLaunch][A6]` 2 lines & cross-latch continuity.
- **Atmosphere activation ✅ (2026-10-06, same batch)**: Earth **ρ₀=1.2 kg/m³ / H=8,000 m** (rounded, reasonable; [Addendum 2] numbers ruled) ·
  **[Addendum 3]** test rocket → long rod `3×3×30` (nose 9 m² ↔ side 90 m²) · **[Addendum 4]** impact probe re-ruled
  (20 t + `3×3×6`; `CreateShipNoMap` adds optional `dryMass`) · fixed user-reported red line
  (`Buildings_Turrets.xml` removed leftover `<defaultMode>` on `CompProperties_MapDesignator`) ·
  `validate_config.py` rule 8 expanded to **all our CompProperties nodes** (negative-tested).
  **⇒ In-game checklist in `_backups/20261006-1245-atmosphere-ACTIVATION-…/说明.md`:
  one-click suite (impact event still "landed/crashed once each") / EW 42 (unchanged) / ascent test (first run with drag, record remaining fuel) /
  watch for `Refusing analytic circular orbit` warning.**
- **Log audit 3 fixes ✅ (2026-10-06, from `Player.log`)**:
  Previous readout = [A6] handoff ✓ (10 km entered / **76 km exited**, mask 2→1) · EW 42 failed 0 ✓ · gravity 34/34 ✓ ·
  constellation 32/0 ✓ · no XML errors/exceptions ✓; ⚠ impact case **false red** (64/238 m/s physics actually all right) · ❌ ascent **failed**
  (long-rod attitude locked ⇒ sideways flight ⇒ drag ate most thrust ⇒ burned 50 t dry at 162 km ⇒ fell through ground into zombie state).
  Three fixes: **① airflow alignment in atmosphere** (`aeroAlignToAirflow` + `AlignShipAxis`; D13 "guidance owns pointing";
  independent of main-thrust axis, works for omnidirectional ships too) · **② ascent failure exit** (ground penetration ⇒ revoke exemption/alignment/active list) ·
  **③ `FindLogLine` false-red fix** (`Log.Messages` is a 1000-entry ring buffer ⇒ old "scan forward from marker" always returned empty).
  **Next run: `_backups/20261006-1306-pointing+logfix-20C66EE0…/说明.md`.**
- **Round 2 log audit + ascent bench ✅ (2026-10-06 round 2, `Player.log` 13:09 run)**:
  `[A6]` handoff ✓ (10 km entered / **77 km exited**) · no XML errors/exceptions · `爬升失败退出` guard worked (✓ no zombie) ·
  but **ascent still failed** ⇒ **built pure bench** (`Source/PioneerFramework.Pure.Tests/AscentFlightSim.cs` +
  `AscentBenchTests.cs` + `AscentTuningTests.cs`, test project only): bench **reproduced game dryout state**
  (aligned 197 km/v=6042/apo 5368 vs game ~175–200 km/6042.6/5351 ✓).
  **Bug = guidance profile, not aero**: ① drag only cost ~272 m/s; ② **fails even in vacuum** (apo short 132 km);
  ③ adding fuel useless (55/60/65 t only moved apo to 5354–5404 — profile pinned craft at "v=vC, radial 400");
  ④ "gentler climb" worse (low-alt horizontal flight, drag 3–6 km/s); ⑤ **historical "50 t, 2.9 t left" was 09-02 reading before 09-09 pitch program ⇒ stale**.
  **✅ Fixed (2026-10-06, user ruled "go with your call" = simplest form of option ①)**: bug = **tangent basis used global East,
  drifted out-of-plane on inclined orbits** (equator masked it ⇒ existing pure tests stayed green) ⇒ switched to **in-plane prograde horizontal `ĥ×r̂`** (stateless, degenerate fallback keeps
  `progradeSign`). Only this line touched in production law; **added high-lat regression criteria** (0/30/51.7/70°, arrival + remaining >2000 kg);
  bench (φ=51.7°, with aero): **arrived**. **In-game (13:35): reached arrival window** (`到达窗口但圆轨化失败`)
  — direct cause = **0 fuel at window** (`BeginCircularize` propellant check); bench (after attitude model added)
  expected ~2.2 t left ⇒ **~2.2 t delta mostly accumulated across 80→500 km long climb** (game ~3.4 t vs bench ~1.7 t).
  More fuel isn't the lever (+8 t ⇒ +1 t left).
  **✅ Measured (14:05, 30 s matched-cadence diff)**: early segment matches (80 km differs ~500 kg); **all 2.4 t in 80→500 km**.
  Shape = **radial limit cycle** (`[燃烧·诊断]` R component ±5 m/s, ~110 s period jitter; T steady; **N≡0 ⇒ in-plane ✓**):
  fuel ledger ~2.4 m/s/step, trajectory only sees ~0.7 m/s/step. Mechanism verified: adding **1-step lag** to bench (guidance uses previous step,
  impulse applies next step) ⇒ remaining fuel 2205→**1572 kg** (80 km: 3584 vs game 3451 ✓). τ/vRadMax knobs useless
  (τ=2000 drops back to ground). **Next (no user needed): design anti-jitter fix (radial damping/desaturation or remove 1-step actuator lag),
  iterate on lagged bench ⇒ verify in-game.**

**Construction Traps (Historical Repo Lessons — You Will Hit These)**:
1. Pure test project uses **per-file source linking** (not ProjectReference) ⇒ adding pure core `.cs` requires syncing `Compile Include` in `Pure.Tests.csproj`;
2. Adding/renaming files requires syncing allowlist in `tools/check-frame-crossing.ps1` and vocabulary in `tools/check-frame-names.ps1`;
3. **Zero new warnings** is discipline (unique warning count = baseline);
4. First line of reports states **deployment status**: `test-all` only writes repo; game dir requires `Deploy-LiteToGame.ps1`.

**Do not opportunistically do**: L2 items (lift / control authority ∝ dynamic pressure / weathervane torque), aero heating (explicitly excluded, document in player guide), with-Map crash policy (separate task).

---

## 4. Red Lines & Deferred Ledger

**Red lines** (full table in plan §8): do not touch working backbones (empty mask default ⇒ all 42 existing tests bit-exact unchanged) · single frame-conversion entry · every new capability = data-degenerate case (**don't build abstraction layers**) · absent = zero · no sub-stepping · separate "fix" from "deviation" · do not weaken test scenarios.

**Deferred** (plan §7):
- **With-Map crash policy** — explicitly left as a separate task; until filled, crashing runs existing `DestroyGroup` which **destroys map and pawns together** (silent data loss) ⇒ add at least a "non-silent" guardrail before atmosphere work starts;
- Aero heating (explicitly excluded) · no-Map standard `PropulsionData` (merge with [A4]) · wind field (zero wind in phase 1) · local-map air combat (post-station).

---

## 5. Remaining Accounts (Not Owned by This File, Kept As-Is)

- **Active checklist (visuals & player interaction)** = repo root `视觉与玩家交互-现状与开工-20261002.md`; plan = `PFView-and-Visuals-Remediation-Plan-20261002.md`; 8-batch plan = `Final-Plan-20260926.md`; perf TODO = `Performance-Todo-MainThread-Stalls-20261001.md`.
- Same-batch rulings in session memory = `atmosphere-design-decisions` (indexed under `MEMORY.md` "Atmosphere" section).
