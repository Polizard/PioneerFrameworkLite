> [English Translation](#english-translation)

# 交接：大气层 L1 收官 + 控制台 UI / 测试船（2026-10-08 收尾）

> **下一会话先读本件。** 本件 = **现场状态 + 开工入口 + 待办/待裁 + 已验/待验**。
> 设计裁定（D1–D13 + 补1–补4）与 10-07 之前的逐批历史在
> `DesignNotes/Handoff-20261006-Atmosphere-Finalized-L1-Start.md`（**本件不复述**，要细节去翻那份；计划稿 = `DesignNotes/大气层实施计划-20261006.md`）。

---

## 0. 现场一句话

**大气层 L1 全链已收官**（[A1]–[A8] + 有 Map 三件套含飞行 + 悬浮（物理/解析两档）+ 解析搬运/巡航 + 定点前馈）。
**2026-10-07** 在其上又落六件：**坠毁销毁地图（用户裁定）** · **控制台 UI**（操舵台入口 / 地块图 / 点选目的地 / 读数 / 悬浮档位）·
**红字治本（贴图路径）** · **无限燃料调试开关** · **测试用超级引擎 + 赤道原点超级测试船** · **悬浮×搬运模式互斥 + 搬运到点恢复悬浮**。

**2026-10-08 白天两件（用户指令）**：① **地图处置收口进 `DestroyGroup` 内部**（任何路径销毁「有 Map 的船」都处置其内景，不再留孤儿地图；
顺带给生产销毁点补了"原因"）；② **D7② 交战降级复用既有口径**（用户：「我们本来那个就有，用那个就行」）——
判据 = `TimeScaleManager.IsInCombatAction()`（**有射弹在飞** 或 **导弹 Attack 终末**；与"子弹时间"降速同一源），
本批把它**公开 + 走组件缓存**（原来每次现查两个组件，而新读者是**每物理步**），两个读者共用一份实现；
行为 = **准入拒绝**（控制台解析档按钮变灰写明原因；起搬被拒且门在**任何副作用之前**）+ **自动降级**（解析悬浮每步检查⇒切物理、定点不变；解析搬运⇒中途中止并就地恢复悬浮）。
⚠ **行为变化**：安全接地 / 选中降落 / 战斗中被击毁的「有 Map 的船」，其**内景现在都会跟着销毁**（原先只有坠毁那条路会）。
⚠ **新查清**：射弹（`ProjectileInstance`）**不吃大气阻力**（纯引力三阶泰勒 + 直线）⇒ 稠密大气里弹道与真空相同——处置待定（§3.5）。

**2026-10-08 晚 19:21 三件（用户报「一键测试好像变了」）**：
① **跑批器异常留痕**（`SpaceGameComp` 每步块里那一段跑批器/框架加统一兜底 + `Log.Error` 去重限频——那一段**一荣俱荣一损俱损**：一处抛异常会连带跳过后面的跑批器与 `PflTestKit.Tick()` 的异步超时判定）；
② **框架心跳**（`PflTestKit.Tick()` 每 600 真实 tick 一行）⇒「框架还在不在 tick」直接可读；
③ **交战前提护栏**（用既有判据 `IsInCombatAction()`）：开跑前拒绝 + 跑到一半按 UNCOVERED 收场。
⚠ **判据一行未动**（没改软）。⚠ 那次"用例在 `HoverPhysical 142/150` 后再无一字输出、也没结算/没超时/没被顶掉/无异常"的**机制仍未定案**
（那一段本来没有 try/catch ⇒ "异常被吞"也解释不通）⇒ 本批改为**让它下次自己显形**（§3.2-4 就是那次复现确认）。

**2026-10-08 晚 19:35 一刀（用户报「弹群齐射那个为什么没过」）**：**不是导弹打不中** —— 是我上一批的「交战中断」护栏收场时，
`AtmosphereAcceptanceRunner.Cleanup()` 里那道按快照清场的 `PflTestKit.CleanupSince()`（口径 = "本段新建的编队"）**把别人那段的场景一起清了**：
证据链 = `[大气判据] 交战中断…清场` → `[地图] G21/G22 销毁` → `[大气判据] 清场：销毁本段新建的 10 个编队`
（这 10 个正好是弹群齐射的**发射舰 + 靶舰 + 8 枚导弹**）→ `[AutonomousVehicle] G23..G30 3D 对象已消失` ⇒ 该阶段此后 4800 物理秒无物可观测 ⇒ UNCOVERED。
（导弹侧**全部正常**：8 枚都进了终末接管，表距 8.3–22.3 km、接近 150 m/s、横差 3–14 m/s —— 是在这一瞬间被清掉的。）
**修**：本跑批器**只销毁自己记过 id 的探针**（悬浮/吸气式/有 Map 正负对照/搬运五个），`CleanupSince` 与 `SnapshotGroups` 一并摘掉（注释里留了完整证据链）；
`TryDestroy` 带上原因。
**✅ 已在游戏里被证实**（20:11 那局，同一场景）：`[验收] PASS: ⑮ 弹群命中 → 弹头 AoE 走细网格 +2 次` + `总判定：PASS（硬指标全 0）`，
细节 = 撞击 → 单枚转化弹头 → 部件命中（Part HP 100→-700）→ 贯穿进内景爆炸 → **"AoE 损伤"与"爆炸冲量"各走一次细网格**、两次影子比对 **漏伤=0**。
⚠ **同类隐患登记（未动码）**：**性能验收那台**的 `CleanupSinceLastStageEntry()` 是同一口径 ⇒ 反向也会误杀别人（长期在用的台，见 §3.3-4）。
**纪律：别让两个验收入口同时跑。**

- **当前交付件 `9960BA2708E900CE…`（1,229,312 B）已部署**（2026-10-08 19:36；仓库 ↔ 游戏目录哈希逐位一致 ✓）。
- **闸门 12 步全绿**（**2026-10-08 19:35 跑**）：Debug 0 错 / **警告 534 → 534**（9 类、零新增）/ 纯 339 / 集成 138 / 移植 6248 / 确定性 ×2 = `9960BA27…` / 交付件与构建一致。
- **自动判据 20 条**（L1 跑批器：17 条老判据 + 2 条"悬浮×搬运模式互斥" + 1 条"到达恢复悬浮"）。
- **已验 / 待验见 §3.2**（不要再凭"最新一局时间"猜）。

---

## 1. 身份证（下一会话先核对，别测错版本）

| 项 | 值 |
|---|---|
| 交付 DLL | **`9960BA2708E900CE…`**（**1,229,312 B**，2026-10-08 19:35:50 构建 / 19:36 部署）· **已部署**（本批 = **清场只清自己的**（弹群齐射被误杀事故）；前序 `0124F248…` = 跑批器异常留痕 + 框架心跳 + 交战前提护栏；前序 `F6D838FD…` = D7② 复用既有战斗口径；前序 `11864AE4…` = 地图处置收口（第一版只看射弹）；前序 `01FDBA46…` = 搬运到点恢复悬浮） |
| 游戏目录 | `C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\PioneerFrameworkLite`（部署 = `tools/Deploy-LiteToGame.ps1`；**只跑 `test-all` 不会改游戏**） |
| 闸门 | `tools/test-all.ps1`（12 步）；`-WarningDiff` 看警告类别差 |
| 跑批器 | 调试页签 →「**大气/悬浮/档位·判据（L1 自动跑）**」：程序自判 20 条，结论落日志（我读日志判定，不必玩家读数）；另有一台**性能验收**（8 阶段，可勾选）——**别和 L1 同时开** |
| 工作区 | HEAD = **`0ad32d7`**；**71 项未提交**（`git status --porcelain`：35 改 + 36 新；视觉/交互 WIP 源 + 大气线 ~40 件 + 交付件 DLL）；**与 `origin/master` 同步**（`git rev-list --count` 双向 = 0）——旧交接里"比 origin 多 1 个提交/未推送"的说法**已作废**（2026-10-08 复核） |
| 最新还原点 | `_backups/20261008-1935-cleanup-only-own-groups-9960BA2708E900CE/`（清场只清自己的）· 前序 `20261008-1921-acceptance-watchdog-and-combat-guard-0124F248662F2B02/`（跑批器加固 + 交战护栏）· 前序 `20261008-1320-reuse-combat-caliber-F6D838FD0D7A35CE/`（地图处置收口 + D7②）· 前序 `20261008-1312-map-disposal-funnel-and-d7b-projectiles-11864AE455368AC1/`（只看射弹那版）· 前序 `20261008-1223-session-close-01FDBA468D9816CA/`（10-07 会话收尾快照） |
| 计划稿 / 设计裁定 | `DesignNotes/大气层实施计划-20261006.md` · 交接 `DesignNotes/Handoff-20261006-Atmosphere-Finalized-L1-Start.md`（§2 = D1–D13） |
| 记忆 | `MEMORY.md`「大气层」节 → `atmosphere-design-decisions.md`（**本会话新增段都写在那里**） |

---

## 2. 逐批清单（10-07 白天 → 10-08 晚；每批 = 一个还原点）

| 时间 | 批次 | 哈希 | 一句话 |
|---|---|---|---|
| 10-08 19:35 | **清场只清自己的** | `9960BA27…` | 弹群齐射被 L1 清场误杀（见 §0 证据链）⇒ 本跑批器只销毁自己记过 id 的五个探针；`CleanupSince`/`SnapshotGroups` 摘除；`TryDestroy` 带原因。**已被 20:11 那局证实（弹群 PASS）**。 |
| 10-08 19:21 | 跑批器加固 + 交战护栏 | `0124F248…` | 异常留痕 / 框架心跳 / 交战前提护栏（判据一行未动）。 |
| 10-08 13:20 | D7② 复用既有战斗口径 | `F6D838FD…` | `IsInCombatAction()` 公开 + 组件缓存；四个门共用；界面/日志口径同步。 |
| 10-08 13:12 | **地图处置收口进 `DestroyGroup`** | `11864AE4…` | 先收 mapId → 统一 `DisposeGroupMap`（`DeinitAndRemoveMap(notifyPlayer:true)`）+ 生产销毁点补原因；31 处调用点不再留孤儿地图。 |
| 10-08 13:35 | `graphicClass` 修 + **闸门补第 7.5 条** | `B0125D02…`（DLL 未变） | 用户撞到 `Config error … graphicClass is null` ⇒ 修 Def + 校验器补"自带 `graphicData` 的 ThingDef 必须显式 `graphicClass` 且 `texPath` 非空"（**已用故意造的坏 Def 验证会 FAIL**）。**教训：原版 `ConfigErrors` 就是免费检查清单。** |
| 10-08 13:21 | **测试用超级引擎 + 赤道原点超级测试船** | `B0125D02…` | 新 Def `PF_Building_Thruster_TestSuper`（全矢量 RCS、**单台 300 MN**、不进建造菜单、真贴图）+ `SpawnEquatorHoverTest` 改为**有 Map** 超级测试船（φ0 λ0 / 30 km / 操舵台 / 氢罐 / **引擎台数按质量当场推** / 无限燃料 / 物理档悬浮）。 |
| 10-08 13:14 | 赤道 × 本初子午线 悬停船（无 Map 版） | `79EF186B…` | `debugInfinitePropellant`（**唯一扣减口报"已扣完"但不动账**；**不是**把罐加大——那会把重量加上去反而悬不住）。附：查明 **有 Map 站质量 = `mapW×50×mapH×90` ⇒ 60×60 = 16,200 t ⇒ 悬停要 ≈128 MN ⇒ 现口径下根本悬不住**（"推力不足⇒会掉"的真因）。 |
| 10-08 14:02 | **坠毁 ⇒ 销毁地图（用户裁定）** + 地块图"全黑"治本 + `CanHover` | `5532E9E9…` | ① 崩溃分支原来**不碰地图** ⇒ 内景成"孤儿地图"（静默数据损失）⇒ 先收 mapId → `DestroyGroup` → 销毁地图（日志写明丢了多少建筑/小人）；② 全黑根因 = **船在海上、原版海洋贴图是给着色器调制的细节图**（直接画=黑）⇒ 底色改**配色表**、贴图降为低透明度叠加、加 NaN 守卫、空态写原因并落日志、`EciToTile` 反查改**距离驱动**；③ 悬浮被拒的原因**不许三选一** ⇒ 新增 `CanHover` 只读预检。（注：那次的处置函数后来在 13:12 批次里改名/收口为 `DisposeGroupMap`。） |
| 10-07 14:56 | **搬运到点恢复悬浮** | `01FDBA46…` | 用户"一搬就坠毁"：搬运本体**完全正确**（落位误差 0.000 m），错在**到达后没悬浮** ⇒ 大气里无升力 ⇒ 30 km 掉到地面 ⇒ 坠毁。修：`hoverResumeAfterTransfer` 记下"原来在悬着+档位"，**到达时在到达点重新锁点并恢复原档位**。**教训：让位出去的工作模式必须恢复回来。** |
| 10-07 14:50 | **悬浮×搬运 模式互斥** | `3E254935…` | 用户"船被锚死了、走不出去"：修：起搬**显式退悬浮** / **搬运中拒开悬浮**（`CanHover` 写明 ⇒ 控制台按钮变灰）。**教训：两种"每步改位置"的模式必须互斥，且互斥要在入口处理。** |
| 10-07 13:48 | 控制台 UI 首版（地块图） | `60533D37…` | 「船上控制台」：**以星下点为中心的 7×7 地块图**（`GetTileNeighbors` BFS + `LongLatOf` + 生物群系贴图；比例尺 = 原版同公式 `averageTileSize/R`）· **点地块 = 选目的地** · 航线用 `AnalyticTransferCore.PositionAt` 采样 · 本船标记 + 航向线 · 右栏读数/目的地/起搬/停止/悬浮档位；入口从储罐**挪到操舵台**；红字治本（图标只用真资产）。 |
| 10-07 ≤13:27 | L1 全链收官 + UI 入口可发现性 | `50DD702C…`/`491A7C49…`/`AFE07E1D…` | 17/17 全绿（13:12 实测，含"落位误差 0.000 m"）；Gizmo 玩家判定改看**船的派系**（调试场景建筑无派系 ⇒ 旧闸把入口整条藏掉）。 |

**本会话新增的六条施工纪律**（都在 §5）：
① 让位出去的工作模式必须**恢复**回来；② 两种"每步改位置"的模式必须**互斥且入口处理**；③ 原版 `ConfigErrors` 当检查清单；
④ **清场只清自己的**；⑤ **别让两个验收入口同时跑**；⑥ **跑批器不许静默失败**。

---

## 3. 下一会话从哪开始

### 3.1 先核对（5 分钟，不用玩家）
1. `tools/test-all.ps1` ⇒ 12 步全绿、警告 **534**、确定性哈希 = **`9960BA2708E900CE…`**；
2. 游戏目录 DLL 哈希与仓库一致（不一致 ⇒ `tools/Deploy-LiteToGame.ps1`）；
3. 读 `C:\Users\minec\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log` 末尾，看有无
   `Config error` / `Could not load Texture2D` / 异常 / **`[验收·异常]`**（后者 = 跑批器那一段抛了异常）。

### 3.2 验收状态（**已验 = 日志里有证据；待验 = 还没拿到证据**）

**已验（游戏内）**：
- **弹群齐射 → 解离 → 弹头 AoE：PASS**（2026-10-08 20:11 那局；`⑮ +2` = "AoE 损伤"与"爆炸冲量"各走一次细网格、两次影子比对**漏伤=0**；总判定 PASS、硬指标全 0）
  ⇒ 同时**证实**了 19:35 那一刀（清场只清自己的）有效 —— 同一场景上一版 UNCOVERED、这一版 PASS。
- **地块图数据层**：`[控制台] 地块图：层=Surface｜中心格 …｜共 37 格（有贴图 37）｜每格≈25 km`（10-07 14:52）。
- **坠毁销毁地图**：`[地图] G… 销毁 ⇒ 船上地图 N 已清场：X 个建筑、Y 个小人`（10-07 14:52 顺带验过；10-08 两局也都见到）。
- **搬运到达精确**：`[搬运] G… **到达**（解析档）：落位误差 0.000 m`（10-07 14:52）。

**待验（按优先级）**：
1. **L1 跑批器单独跑一次**：期望 **20 条判据结算** + 日志里每 600 tick 一行 `[测试框架·心跳] 异步用例「大气/悬浮/档位…」仍在跑`。
   ⚠ 这一跑同时是"静默冻结"的**复现确认**：护栏 / 心跳 / 异常留痕**都还没在游戏里验过**；若冻结再现，日志里必定留下可定位的一行（跑批器异常红字 / 心跳停点 / 交战护栏行）。
   ⚠ 前提：**天上没有射弹、时间流速正常**（否则新护栏会直接拒绝开跑，这是设计行为）。
2. **控制台地块图的视觉层**：操舵台 → Gizmo「船上控制台」⇒ 地图应有**配色打底 + 贴图叠加**（海=蓝，每格约 25 km）、点地块选目的地、航线画出来。
3. **超级测试船**：调试页签 →「06 场景 · 大气(A)」→「赤道 × 本初子午线 测试船」⇒ 日志应见
   `质量 16200 t｜需 254.x MN（含 1.6× 余量）｜调试引擎 1 台 × 300 MN｜无限燃料=开｜悬浮=物理档`；启动时**不该再有** `Config error … PF_Building_Thruster_TestSuper`。
4. **搬运到点恢复悬浮**：悬着的船上点目的地 →「起搬」⇒ `起搬 ⇒ 退出悬浮（…到点自动恢复…）` → `中点` → `到达（落位误差 ~0）` → **`到达 ⇒ 恢复物理档悬浮`**，船**停在目的地不再往下掉**。
5. **性能验收其余 7 阶段**（2026-10-08 20:11 那局只勾了 1/8；日志里写着 `已跳过 7 个阶段（取消勾选）`）。

⚠ **跑法纪律：两个验收入口别同时开** —— 性能入口（弹群/对射…）一开火 ⇒ 全局 1/60 子弹时间 ⇒ L1 那边会被新护栏按 UNCOVERED 收场；
而且**反向**还存在一条未修的隐患（性能验收的阶段间清场会误杀 L1 的探针，见 §3.3-4）。

### 3.3 待用户裁定
| # | 事 | 选项 |
|---|---|---|
| 1 | **站体质量 vs 悬浮**（真设计问题，不是 bug）：`CreateStationEntity` 站体质量 = `mapW×50×mapH×90 kg/m³` ⇒ 60×60 = **16,200 t** ⇒ 悬停要 **≈128 MN**（常规 RCS 4.5 kN/台 ⇒ 2.8 万台） | ① 接受"有 Map 船不悬浮"（调试场景用超级引擎/无 Map 船）；② 有 Map 走**解析档**悬浮（定点 + 照扣 `m·g/ve`，**不需真推力** ⇒ 万吨级也停得住）；③ 改站体质量口径（会牵动碰撞冲量手感） |
| 2 | **6 个 Def 挂着不存在的贴图** `Things/Building/Ship/ShipSensorCluster`（`Buildings_Shuttle` / `Buildings_Turrets` / `Buildings_Steering` / `Buildings_Thrusters`×3）⇒ 那几件**没有贴图**；且 `validate_config.py` 的 `KNOWN_BASE_TEX` 还把它当"原版贴图"**放行**（校验器盲区，已登记） | 换哪张图（本 mod `1.6/Textures/...` 里有 8 张真图）· 或从白名单删除该路径让闸门报红。**外观决定，等用户** |
| 3 | ~~D7 触发②~~ **已结清（2026-10-08）**：用户裁定**不搞专门的交战触发** ⇒ 直接用既有口径 `TimeScaleManager.IsInCombatAction()`；触发③（"危险区"概念不存在）**仍不接线** | ② 已做；③ 保持不做 |
| 4 | **（新）性能验收的 `CleanupSinceLastStageEntry()` 要不要按同一修法改**（= 只清自己记过 id 的）| ① 改（推荐：与 L1 同口径，堵掉反向误杀）；② 不改，只靠"两个入口别同时跑"这条纪律。**那台长期在用 ⇒ 等点头** |
| 5 | **（新）那 5 台按物理秒预算的跑批器要不要装同一个交战护栏**（`LiveBurnAcceptanceRunner` / `BurnABAcceptanceRunner` / `BurnPhaseAcceptanceRunner` / `SwarmScaleAcceptanceRunner` / `SensorCognitionAcceptanceRunner`）| ① 装（一处一行，调用既有 `IsInCombatAction()`）；② 不装（靠纪律） |

### 3.4 挂账（判过不接 / 明确不做，防止重复提议）
- **PFView 面板**消费 `GetGroupEnduranceReport`（属**视觉/交互线**，本线不碰其文件）；
- **悬浮慢周期**（后段缓移）：用户已裁定"维持 10 m 区间即算过"⇒ **不压增益**；
- **本线不做 L2**：升力 / 控制权限 ∝ 动压 / 风标力矩 / 气动加热（明确不做，写进玩家向文档）；
- **launch/ascent 线的台架细节**（80→500 km 段径向极限环、执行器一拍延迟）见 10-06 交接 §3——**注意**：该线已用 **10-06 14:16 游戏内实测**验过（到达余料 2040 kg、海岸段 R/T/N 单调衰减 ⇒"抽抽"消失），§3 那段是**历史过程记录**，不是未完成项。

### 3.5 队列（2026-10-08 用户点名，做完上面后）
- **⑤ 完善与标准化**：① Mach 折线**没有任何 Def 数据**（实际 `f≡1`）· ② 音速是海平面常数 340（不随高度）·
  ③ 生产里仍有**手写 `PropulsionData`**（`BoardingManager`×2 / `CombatManager`×2 / `LaunchService`）⇒ 收口到 `StandardPropulsion` 单一口径。
- **射弹在大气中的轨迹**（已查清、待定处置）：射弹 = `CombatManager.ProjectileInstance`（**不是**编队）⇒ 积分 = 纯引力（2 s 段三阶泰勒）+ 直线，
  **不吃大气阻力** ⇒ 稠密大气里弹道与真空相同。两条路：给它加气动阻力；或**裁定"射弹不走气动"**并写进玩家向文档。
- **有 Map 精细气动外形**：用户裁定**暂时别管**（已登记）。
- **跑批器"静默冻结"复现确认**：见 §3.2-1（单独跑一次 L1）。

---

## 4. 现场操作提醒（本线特有的坑，逐条都踩过）

1. **改了 DLL 必须重启游戏**才生效（游戏只在启动时读 DLL）——用户有两次"没生效"都是这个原因。
2. **报告首行写部署状态**；`test-all.ps1` 只写仓库，游戏目录要 `Deploy-LiteToGame.ps1`。
3. **1 tick ≈ 1 物理秒**：凡是"每 N 秒"一律按 dt 累积或直接换算（读数节拍与跑批预算各踩过一次）。
4. **跑批器**：调试页签一键；预算一律写**物理秒**；试验台的油量要够整链（不然"料尽退出"会伪装成功能红）。
5. **两个验收入口别同时跑**（L1 与性能验收）：性能入口一开火 ⇒ 全局 1/60 ⇒ L1 被护栏收场；反向还有一条未修的误杀隐患（§3.3-4）。
6. **清场只能清自己**：跑批器的收工清场**按自己记过的 id**，不许用"按快照清本段新建"（那会误杀别人那段的场景 —— 弹群齐射那次事故）。
7. **校验器**：`validate_config.py` 已有"贴图必须存在 / 自家 Def 元素对得上字段 / 自带 `graphicData` 必须有 `graphicClass`"三条；
   ⚠ 但 `KNOWN_BASE_TEX` 里仍留着**运行时不存在**的 `Things/Building/Ship/ShipSensorCluster`（盲区，见 §3.3-2）。
8. **移植测试偶发红**：`ManeuversTests.Simple.DeltaVToEllipticizeTest` 用**无种子 `Random()`** 撒随机轨道（上游 MJ 原样、逐字移植不许改软）
   ⇒ **红了先单独复跑，再跑闸门；别动测试**。
9. **0 新增警告**是纪律（唯一警告数 = 534 基线，任何 ≠534 视为缺陷并找出来）。
10. **写文件只用 `Write`/`Edit` 工具**，别用带中文的 heredoc（这个 shell 输出编码是 GBK，会把中文写成乱码——交接件真被写乱过一次）。
11. **还原点标签取 `date` 真实读数**（曾凭感觉累加时长，标签快了 14–26 分钟）。
12. **纯测试工程是逐文件源码链接**（不是 ProjectReference）：新增纯核心 `.cs` 要同步 `PioneerFramework.Pure.Tests.csproj` 的 `Compile Include`；
    改文件名要同步 `tools/check-frame-crossing.ps1` 的名单与 `tools/check-frame-names.ps1` 的词表。

---

## 5. 红线（本会话追加六条，其余见 10-06 交接 §4）

- 不动能用基干（掩码/包线/火箭路径逐位不变）· 唯一换系口 · 一切新能力 = **数据退化情形**（别做成抽象层）· 缺席即零 · 不分子步 · 改"修"与"偏离"分开 · **测试场景不改软**；
- **（新）让位出去的工作模式必须恢复回来**——否则物理后果（掉下去 ⇒ 坠毁 ⇒ 销毁地图）会在几十秒后到账，玩家看到的是"一搬就炸"；
- **（新）两种"每步改位置"的工作模式必须互斥，且互斥在入口处理**——不能指望玩家记得先关掉另一个；
- **（新）原版自带的 `ConfigErrors` 是免费检查清单**——能离线复刻的一律复刻进闸门（已收：贴图存在 / Def 字段 / `graphicClass`+`texPath`）；
- **（新）清场只清自己的**（按自己记过的 id，别按快照扫"本段新建"）；
- **（新）别让两个验收入口同时跑**（它们共用同一批场景与同一根时间轴）；
- **（新）跑批器不许静默失败**——冻结、超时不触发、被跳过，都必须留下可定位的一行（异常留痕 / 心跳 / 护栏行）。

---

## 6. 现场其余账（本件不接管，原样保留）

- **视觉/交互线**（现役施工清单）：仓库根 `Visuals-and-Player-Interaction-Status-20261012.md`；方案 = `PFView-and-Visuals-Remediation-Plan-20261002.md`；
  其 WIP 文件（`CompSteeringConsole.cs` / `Window_Steering.cs` / `PFView/MainTabWindow_PFView.*`）**本线不接管也不许覆盖**
  —— 本会话只在 `CompSteeringConsole.CompGetGizmosExtra` 里**加了一条 Gizmo + 修了一行错图标**（入口改挂操舵台那次）。
- **八批工序** = `Final-Plan-20260926.md`；**性能待办** = `Performance-Todo-MainThread-Stalls-20261001.md`；
  **玩家向总览** = `Player-Guide-PioneerFrameworkLite-Overview-20261006.md`；记忆索引 = `MEMORY.md`。

---

## 附：本会话涉及的新/改文件（便于 review）

```
Source/PioneerFramework/Base/Game/Window_Transfer.cs        ← 控制台窗口（地块图/读数/搬运/悬浮 + PropulsionGizmo）
Source/PioneerFramework/Base/Buildings/CompSteeringConsole.cs ← +1 条 Gizmo（入口）+ 修图标路径（WIP 线的文件，只加不改布局）
Source/PioneerFramework/Base/Buildings/CompPropellantTank.cs  ← 撤掉挂在储罐上的入口
Source/PioneerFramework/Base/Game/SpaceGameComp.cs           ← CanHover / StopAnalyticTransfer / 模式互斥 / 到点恢复悬浮 /
                                                                DisposeGroupMap（地图处置收口）/ DestroyGroup(reason) /
                                                                CombatActionActive（D7②）/ 无限燃料分支 / 验收段异常留痕
Source/PioneerFramework/Base/Game/TimeScaleManager.cs        ← IsInCombatAction 公开 + 两个 GameComponentRef 缓存
Source/PioneerFramework/Base/Core/SpaceEntityGroup.cs        ← debugInfinitePropellant / hoverResumeAfterTransfer(±Analytic)
Source/PioneerFramework/Base/Debug/AtmosphereAcceptanceRunner.cs ← +3 条判据（模式互斥 ×2 / 到达恢复悬浮）+ 交战护栏 + 清场只清自己
Source/PioneerFramework/Base/Debug/PflTestKit.cs             ← 异步用例心跳（每 600 tick）
Source/PioneerFramework/Base/Debug/DebugShipSpawner.cs       ← SpawnEquatorHoverTest（超级测试船）
Source/PioneerFramework/Base/Debug/DebugTabMenu_PFL.cs       ← 调试钮（uiOrder 89）
1.6/Defs/Things/Buildings_DebugParts.xml                     ← PF_Building_Thruster_TestSuper（新）
tools/validate_config.py                                     ← 第 7.5 条（graphicClass / texPath）
```

---

## English Translation

# Handoff: Atmosphere L1 Complete + Console UI / Test Ship (2026-10-08 Closeout)

> **Next session reads this file first.** This file = **live status + entry points + TODO/decisions pending + verified/pending verification**.
> Design rulings (D1–D13 + Addendum 1–Addendum 4) and batch-by-batch history prior to 10-07 are in
> `DesignNotes/Handoff-20261006-Atmosphere-Finalized-L1-Start.md` (**not repeated here**; check that file for details; plan doc = `DesignNotes/大气层实施计划-20261006.md`).

---

## 0. Live Status in One Paragraph

**The entire Atmosphere L1 chain is complete** ([A1]–[A8] + with-Map trio including in-flight + hover (physical/analytic two tiers) + analytic transfer/cruise + fixed-point feedforward).
**2026-10-07** landed six more items on top: **Crash destroys map (user ruling)** · **Console UI** (steering console entry / tile map / click destination / readouts / hover tier) ·
**Red-error root fix (texture paths)** · **Infinite propellant debug toggle** · **Super test engine + equator origin super test ship** · **Hover × Transfer mode mutual exclusion + resume hover on transfer arrival**.

**2026-10-08 daytime, two items (user instructions)**: ① **Map disposal funneled inside `DestroyGroup`** (any path destroying a "with-Map ship" disposes its interior map, leaving no orphan maps;
also added "reason" to production destroy sites); ② **D7② combat downgrade reuses existing criteria** (user: "we already have that, just use it") —
criterion = `TimeScaleManager.IsInCombatAction()` (**projectile in flight** or **missile Attack terminal phase**; same source as bullet-time slowdown).
This batch **made it public + cached via component refs** (previously looked up two components every call, and the new reader runs **every physics step**), so both readers share one implementation;
behavior = **admission rejection** (console analytic-tier button grayed out with reason; transfer start rejected before **any side effects**) + **auto-downgrade** (analytic hover checked every step ⇒ switch to physical, lock point unchanged; analytic transfer ⇒ abort mid-way and resume hover in place).
⚠ **Behavior change**: Safe touchdown / selected landing / combat-destroyed "with-Map ships" now **destroy their interior maps as well** (previously only the crash path did).
⚠ **Newly confirmed**: Projectiles (`ProjectileInstance`) **do not experience atmospheric drag** (pure gravity 3rd-order Taylor + straight line) ⇒ trajectory in dense atmosphere matches vacuum — disposition pending (§3.5).

**2026-10-08 evening 19:21, three items (user reported "one-click test seems changed")**:
① **Runner exception trace** (added unified catch + deduplicated rate-limited `Log.Error` around the runner/framework block inside `SpaceGameComp`'s per-step loop — that block **sinks or swims together**: one thrown exception skips subsequent runners and `PflTestKit.Tick()`'s async timeout check);
② **Framework heartbeat** (`PflTestKit.Tick()` prints one line every 600 real ticks) ⇒ "whether the framework is still ticking" is directly readable;
③ **Combat precondition guardrail** (using existing criterion `IsInCombatAction()`): refuses to start during combat + ends as UNCOVERED if combat starts mid-run.
⚠ **Zero criterion lines modified** (not loosened). ⚠ The mechanism of that earlier "case produced zero output after `HoverPhysical 142/150`, never settled/timed out/got evicted/threw" **remains undetermined**
(that block had no try/catch originally ⇒ "swallowed exception" doesn't explain it either) ⇒ this batch makes it **reveal itself next time** (§3.2-4 is that repro confirmation).

**2026-10-08 evening 19:35, one cut (user reported "why did the missile swarm salvo test fail")**: **Not missiles missing** — it was my previous batch's "combat abort" guardrail cleanup:
`PflTestKit.CleanupSince()` inside `AtmosphereAcceptanceRunner.Cleanup()` (scope = "groups newly created in this segment") **wiped out the other runner's scene too**:
evidence chain = `[大气判据] 交战中断…清场` → `[地图] G21/G22 销毁` → `[大气判据] 清场：销毁本段新建的 10 个编队`
(those 10 were exactly the salvo test's **launcher + target + 8 missiles**) → `[AutonomousVehicle] G23..G30 3D 对象已消失` ⇒ nothing left to observe for the next 4800 physics seconds ⇒ UNCOVERED.
(Missile side was **completely normal**: all 8 entered terminal takeover, surface range 8.3–22.3 km, closing 150 m/s, lateral diff 3–14 m/s — wiped at that exact instant.)
**Fix**: This runner **only destroys probes whose IDs it recorded itself** (hover / air-breathing / with-Map positive & negative controls / transfer — five total); `CleanupSince` and `SnapshotGroups` removed (full evidence chain kept in comments);
`TryDestroy` now carries a reason.
**✅ Verified in-game** (20:11 run, same scene): `[验收] PASS: ⑮ 弹群命中 → 弹头 AoE 走细网格 +2 次` + `总判定：PASS（硬指标全 0）`,
details = impact → single-round warhead conversion → part hit (Part HP 100→-700) → penetration & interior detonation → **"AoE damage" and "blast impulse" each hit the fine grid once**, both shadow comparisons **missed damage = 0**.
⚠ **Same-class hazard logged (code untouched)**: **The perf acceptance runner's** `CleanupSinceLastStageEntry()` uses the same scope ⇒ in reverse it could accidentally kill the other runner's probes too (long-used runner, see §3.3-4).
**Discipline: never run two acceptance entry points simultaneously.**

- **Current deliverable `9960BA2708E900CE…` (1,229,312 B) deployed** (2026-10-08 19:36; repo ↔ game dir hash matches bit-for-bit ✓).
- **12-step gate all green** (run **2026-10-08 19:35**): Debug 0 errors / **warnings 534 → 534** (9 categories, zero new) / pure 339 / integration 138 / port 6248 / deterministic ×2 = `9960BA27…` / deliverable matches build.
- **20 automated criteria** (L1 runner: 17 legacy criteria + 2 "hover × transfer mutual exclusion" + 1 "resume hover on arrival").
- **Verified / pending verification see §3.2** (stop guessing from "latest session timestamp").

---

## 1. Identity Card (Verify First Next Session — Don't Test the Wrong Build)

| Item | Value |
|---|---|
| Deliverable DLL | **`9960BA2708E900CE…`** (**1,229,312 B**, built 2026-10-08 19:35:50 / deployed 19:36) · **Deployed** (this batch = **cleanup only deletes own probes** (swarm salvo friendly-fire incident); prior `0124F248…` = runner exception trace + framework heartbeat + combat guardrail; prior `F6D838FD…` = D7② reuse existing combat criteria; prior `11864AE4…` = map disposal funnel (v1 checked projectiles only); prior `01FDBA46…` = resume hover on transfer arrival) |
| Game Dir | `C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\PioneerFrameworkLite` (deploy = `tools/Deploy-LiteToGame.ps1`; **running `test-all` alone does NOT update the game**) |
| Gate | `tools/test-all.ps1` (12 steps); `-WarningDiff` for warning category delta |
| Runner | Debug tab → "**大气/悬浮/档位·判据（L1 自动跑）**": auto-judges 20 criteria, results written to log (I read the log, player does not need to read numbers); there is also **Perf Acceptance** (8 stages, checkable) — **do not run simultaneously with L1** |
| Workspace | HEAD = **`0ad32d7`**; **71 uncommitted items** (`git status --porcelain`: 35 modified + 36 new; visuals/interaction WIP sources + ~40 atmosphere files + deliverable DLL); **in sync with `origin/master`** (`git rev-list --count` both ways = 0) — the old handoff note saying "1 commit ahead of origin / unpushed" is **obsolete** (re-checked 2026-10-08) |
| Latest Restore Point | `_backups/20261008-1935-cleanup-only-own-groups-9960BA2708E900CE/` (cleanup only own) · prior `20261008-1921-acceptance-watchdog-and-combat-guard-0124F248662F2B02/` (runner hardening + combat guard) · prior `20261008-1320-reuse-combat-caliber-F6D838FD0D7A35CE/` (map disposal funnel + D7②) · prior `20261008-1312-map-disposal-funnel-and-d7b-projectiles-11864AE455368AC1/` (projectiles-only version) · prior `20261008-1223-session-close-01FDBA468D9816CA/` (10-07 session close snapshot) |
| Plan / Design Rulings | `DesignNotes/大气层实施计划-20261006.md` · Handoff `DesignNotes/Handoff-20261006-Atmosphere-Finalized-L1-Start.md` (§2 = D1–D13) |
| Memory | `MEMORY.md` "Atmosphere" section → `atmosphere-design-decisions.md` (**all new segments from this session are recorded there**) |

---

## 2. Batch-by-Batch Log (10-07 Daytime → 10-08 Evening; Each Batch = One Restore Point)

| Time | Batch | Hash | One-Liner |
|---|---|---|---|
| 10-08 19:35 | **Cleanup only own probes** | `9960BA27…` | Swarm salvo accidentally killed by L1 cleanup (evidence chain in §0) ⇒ this runner now only destroys the 5 probes whose IDs it recorded; `CleanupSince`/`SnapshotGroups` removed; `TryDestroy` carries reason. **Confirmed in 20:11 run (swarm salvo PASS)**. |
| 10-08 19:21 | Runner hardening + combat guard | `0124F248…` | Exception trace / framework heartbeat / combat precondition guardrail (zero criterion lines changed). |
| 10-08 13:20 | D7② reuse existing combat criteria | `F6D838FD…` | `IsInCombatAction()` public + component cached; 4 gates share it; UI/log wording synced. |
| 10-08 13:12 | **Map disposal funneled into `DestroyGroup`** | `11864AE4…` | Collect mapId first → unified `DisposeGroupMap` (`DeinitAndRemoveMap(notifyPlayer:true)`) + reason added to production destroy sites; 31 call sites no longer leave orphan maps. |
| 10-08 13:35 | `graphicClass` fix + **gate adds rule 7.5** | `B0125D02…` (DLL unchanged) | User hit `Config error … graphicClass is null` ⇒ fixed Def + validator now requires explicit `graphicClass` and non-empty `texPath` on any ThingDef with its own `graphicData` (**verified FAIL with intentionally broken Def**). **Lesson: vanilla `ConfigErrors` is a free checklist.** |
| 10-08 13:21 | **Super test engine + equator origin super test ship** | `B0125D02…` | New Def `PF_Building_Thruster_TestSuper` (full-vector RCS, **300 MN per unit**, excluded from build menu, real texture) + `SpawnEquatorHoverTest` converted to **with-Map** super test ship (φ0 λ0 / 30 km / steering console / H2 tank / **engine count derived from mass on the spot** / infinite fuel / physical-tier hover). |
| 10-08 13:14 | Equator × Prime Meridian hover ship (no-Map version) | `79EF186B…` | `debugInfinitePropellant` (**sole deduction funnel reports "deducted" without mutating ledger**; **NOT** oversized tank — that would add mass and prevent hovering). Note: confirmed **with-Map station mass = `mapW×50×mapH×90` ⇒ 60×60 = 16,200 t ⇒ hover needs ≈128 MN ⇒ fundamentally cannot hover under current formula** (true cause of "insufficient thrust ⇒ falls"). |
| 10-08 14:02 | **Crash ⇒ destroy map (user ruling)** + tile map "all black" root fix + `CanHover` | `5532E9E9…` | ① Crash branch previously **didn't touch the map** ⇒ interior became an "orphan map" (silent data loss) ⇒ collect mapId first → `DestroyGroup` → destroy map (log prints destroyed buildings/pawns); ② All-black root cause = **ship over ocean, vanilla ocean texture is a shader-modulation detail map** (draws black directly) ⇒ base color switched to **color table**, texture downgraded to low-alpha overlay, NaN guard added, empty state states reason + logs, `EciToTile` switched to **distance-driven**; ③ Hover rejection reason **must not give 3-way ambiguity** ⇒ added `CanHover` read-only precheck. (Note: that disposal function was later renamed/funneled into `DisposeGroupMap` in the 13:12 batch.) |
| 10-07 14:56 | **Resume hover on transfer arrival** | `01FDBA46…` | User "crashes immediately on transfer": transfer core was **100% accurate** (arrival error 0.000 m), bug was **no hover after arrival** ⇒ no lift in atmosphere ⇒ 30 km freefall ⇒ crash. Fix: `hoverResumeAfterTransfer` records "was hovering + tier", **re-locks at arrival point and restores original tier**. **Lesson: a yielded working mode must be restored.** |
| 10-07 14:50 | **Hover × Transfer mode mutual exclusion** | `3E254935…` | User "ship seems anchored, can't move": fix: starting transfer **explicitly exits hover** / **refuses to enable hover during transfer** (`CanHover` states reason ⇒ console button grayed out). **Lesson: two modes that mutate position every step must be mutually exclusive, enforced at entry.** |
| 10-07 13:48 | Console UI v1 (tile map) | `60533D37…` | "Ship Console": **7×7 tile map centered on sub-satellite point** (`GetTileNeighbors` BFS + `LongLatOf` + biome texture; scale = vanilla formula `averageTileSize/R`) · **click tile = pick destination** · route sampled with `AnalyticTransferCore.PositionAt` · ship marker + heading line · right panel readouts/destination/start/stop/hover tier; entry moved from tank **to steering console**; red-error root fix (icons only use real assets). |
| 10-07 ≤13:27 | L1 full-chain closeout + UI entry discoverability | `50DD702C…`/`491A7C49…`/`AFE07E1D…` | 17/17 all green (13:12 test, incl. "arrival error 0.000 m"); Gizmo player check switched to **ship's faction** (debug-spawned buildings have no faction ⇒ old gate hid the entry completely). |

**Six new construction disciplines added this session** (all in §5):
① A yielded working mode must be **restored**; ② two "position-mutating every step" modes must be **mutually exclusive at entry**; ③ treat vanilla `ConfigErrors` as a checklist;
④ **cleanup only deletes its own probes**; ⑤ **never run two acceptance entry points simultaneously**; ⑥ **runners must never fail silently**.

---

## 3. Where to Start Next Session

### 3.1 Verify First (5 min, no player needed)
1. `tools/test-all.ps1` ⇒ 12 steps all green, warnings **534**, deterministic hash = **`9960BA2708E900CE…`**;
2. Game dir DLL hash matches repo (if not ⇒ `tools/Deploy-LiteToGame.ps1`);
3. Read the tail of `C:\Users\minec\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log` for any
   `Config error` / `Could not load Texture2D` / exceptions / **`[验收·异常]`** (the last = runner block threw an exception).

### 3.2 Verification Status (**Verified = log evidence exists; Pending = no evidence yet**)

**Verified (in-game)**:
- **Missile swarm salvo → dissociation → warhead AoE: PASS** (2026-10-08 20:11 run; `⑮ +2` = "AoE damage" and "blast impulse" each hit the fine grid once, both shadow comparisons **missed damage = 0**; overall PASS, all hard metrics 0)
  ⇒ also **confirmed** the 19:35 cut (cleanup only own) worked — same scene was UNCOVERED before, PASS after.
- **Tile map data layer**: `[控制台] 地块图：层=Surface｜中心格 …｜共 37 格（有贴图 37）｜每格≈25 km` (10-07 14:52).
- **Crash destroys map**: `[地图] G… 销毁 ⇒ 船上地图 N 已清场：X 个建筑、Y 个小人` (10-07 14:52 verified along the way; also seen in both 10-08 runs).
- **Transfer arrival precision**: `[搬运] G… **到达**（解析档）：落位误差 0.000 m` (10-07 14:52).

**Pending Verification (by priority)**:
1. **Run L1 runner alone once**: expect **20 criteria settled** + one `[测试框架·心跳] 异步用例「大气/悬浮/档位…」仍在跑` line every 600 ticks in the log.
   ⚠ This run also serves as **repro confirmation** for the "silent freeze": guardrail / heartbeat / exception trace **have not been verified in-game yet**; if the freeze recurs, the log will definitely leave a locatable line (runner exception red line / heartbeat stop point / combat guard line).
   ⚠ Precondition: **no projectiles in the sky, normal time speed** (otherwise the new guardrail refuses to start, by design).
2. **Console tile map visual layer**: Steering console → Gizmo "Ship Console" ⇒ map should show **color-table base + texture overlay** (ocean = blue, ~25 km/tile), click tile to pick destination, route drawn.
3. **Super test ship**: Debug tab → "06 场景 · 大气(A)" → "赤道 × 本初子午线 测试船" ⇒ log should show
   `质量 16200 t｜需 254.x MN（含 1.6× 余量）｜调试引擎 1 台 × 300 MN｜无限燃料=开｜悬浮=物理档`; startup must **no longer show** `Config error … PF_Building_Thruster_TestSuper`.
4. **Resume hover on transfer arrival**: Pick destination on a hovering ship → "Start Transfer" ⇒ `起搬 ⇒ 退出悬浮（…到点自动恢复…）` → `中点` → `到达（落位误差 ~0）` → **`到达 ⇒ 恢复物理档悬浮`**, ship **stops at destination without falling**.
5. **Remaining 7 stages of Perf Acceptance** (2026-10-08 20:11 run only checked 1/8; log states `已跳过 7 个阶段（取消勾选）`).

⚠ **Run discipline: never run two acceptance entry points simultaneously** — as soon as the perf runner (salvo/duel…) fires ⇒ global 1/60 bullet time ⇒ L1 gets aborted as UNCOVERED by the new guardrail;
and **in reverse**, there is still an unfixed hazard (perf runner's inter-stage cleanup can kill L1's probes, see §3.3-4).

### 3.3 Pending User Rulings
| # | Item | Options |
|---|---|---|
| 1 | **Station mass vs hover** (real design issue, not a bug): `CreateStationEntity` mass = `mapW×50×mapH×90 kg/m³` ⇒ 60×60 = **16,200 t** ⇒ hover needs **≈128 MN** (regular RCS 4.5 kN/unit ⇒ 28k units) | ① Accept "with-Map ships don't hover" (debug uses super engine / no-Map ship); ② Allow **analytic-tier** hover for with-Map (fixed point + deducts `m·g/ve`, **no real thrust required** ⇒ 10kt+ holds steady); ③ Change station mass formula (affects collision impulse feel) |
| 2 | **6 Defs reference non-existent texture** `Things/Building/Ship/ShipSensorCluster` (`Buildings_Shuttle` / `Buildings_Turrets` / `Buildings_Steering` / `Buildings_Thrusters`×3) ⇒ those buildings **have no texture**; and `validate_config.py`'s `KNOWN_BASE_TEX` still **allows it** as a "vanilla texture" (validator blind spot, logged) | Choose replacement texture (8 real textures exist in this mod's `1.6/Textures/...`) · or remove from whitelist so the gate goes red. **Visual decision, awaiting user** |
| 3 | ~~D7 trigger ②~~ **Settled (2026-10-08)**: user ruled **no bespoke combat trigger** ⇒ directly reuse existing criterion `TimeScaleManager.IsInCombatAction()`; trigger ③ ("danger zone" concept doesn't exist) **still not wired** | ② Done; ③ Keep unwired |
| 4 | **(New) Should Perf Acceptance's `CleanupSinceLastStageEntry()` get the same fix** (= only delete IDs it recorded itself) | ① Fix (recommended: same scope as L1, closes reverse friendly-fire); ② Don't fix, rely on "don't run both simultaneously" discipline. **Long-used runner ⇒ awaiting nod** |
| 5 | **(New) Should the 5 physics-second-budgeted runners install the same combat guardrail** (`LiveBurnAcceptanceRunner` / `BurnABAcceptanceRunner` / `BurnPhaseAcceptanceRunner` / `SwarmScaleAcceptanceRunner` / `SensorCognitionAcceptanceRunner`) | ① Install (one line each, calls existing `IsInCombatAction()`); ② Don't install (rely on discipline) |

### 3.4 Deferred / Explicitly Out of Scope (to Prevent Re-Proposing)
- **PFView panel** consuming `GetGroupEnduranceReport` (belongs to **visuals/interaction line**; this line doesn't touch its files);
- **Hover slow cycle** (late slow drift): user already ruled "staying within 10 m band passes" ⇒ **do not retune gains**;
- **No L2 in this line**: lift / control authority ∝ dynamic pressure / weathervane torque / aero heating (explicitly excluded, document in player guide);
- **launch/ascent bench details** (80→500 km radial limit cycle, 1-step actuator lag) see 10-06 handoff §3 — **note**: that line was already verified by **10-06 14:16 in-game test** (arrival fuel remaining 2040 kg, coast R/T/N monotonic decay ⇒ "jitter" gone); §3 there is **historical log**, not unfinished work.

### 3.5 Queue (User-Listed 2026-10-08, After Items Above)
- **⑤ Polish & standardization**: ① Mach curve **has no Def data** (effectively `f≡1`) · ② Speed of sound is sea-level constant 340 (doesn't vary with altitude) ·
  ③ Production still has **hand-written `PropulsionData`** (`BoardingManager`×2 / `CombatManager`×2 / `LaunchService`) ⇒ funnel into `StandardPropulsion` single source.
- **Projectile trajectory in atmosphere** (confirmed, disposition pending): projectile = `CombatManager.ProjectileInstance` (**not** a group) ⇒ integration = pure gravity (2 s step 3rd-order Taylor) + straight line,
  **no atmospheric drag** ⇒ trajectory in dense atmosphere matches vacuum. Two paths: add aero drag; or **rule "projectiles ignore aero"** and document in player guide.
- **With-Map fine aero shape**: user ruled **leave alone for now** (logged).
- **Runner "silent freeze" repro confirmation**: see §3.2-1 (run L1 alone once).

---

## 4. Field Operation Reminders (Line-Specific Pitfalls, Every One Hit in Practice)

1. **Must restart the game after DLL changes** for them to take effect (RimWorld only loads DLLs at startup) — two "didn't take effect" reports from the user were both this.
2. **First line of reports states deployment status**; `test-all.ps1` only writes repo; game dir requires `Deploy-LiteToGame.ps1`.
3. **1 tick ≈ 1 physics second**: any "every N seconds" must accumulate dt or convert directly (hit twice: readout cadence and runner budget).
4. **Runners**: one click in debug tab; budgets always in **physics seconds**; testbed fuel must last the whole chain (otherwise "out-of-fuel exit" disguises as a functional failure).
5. **Never run two acceptance entry points simultaneously** (L1 and perf acceptance): perf fires ⇒ global 1/60 ⇒ L1 gets aborted by guardrail; reverse also has an unfixed friendly-fire hazard (§3.3-4).
6. **Cleanup only deletes its own probes**: runner teardown uses **self-recorded IDs**, never "snapshot-diff newly created" (kills the other runner's scene — the swarm salvo incident).
7. **Validator**: `validate_config.py` has 3 rules: "texture must exist / custom Def elements match fields / own `graphicData` must specify `graphicClass`";
   ⚠ `KNOWN_BASE_TEX` still retains **runtime non-existent** `Things/Building/Ship/ShipSensorCluster` (blind spot, see §3.3-2).
8. **Flaky port test**: `ManeuversTests.Simple.DeltaVToEllipticizeTest` uses **unseeded `Random()`** for random orbits (verbatim upstream MJ, do not weaken)
   ⇒ **if red, re-run it solo first, then re-run gate; do not touch the test**.
9. **Zero new warnings** is discipline (unique warning count = 534 baseline; anything ≠534 is treated as a defect and hunted down).
10. **Only use `Write`/`Edit` tools to write files**, never heredocs with Chinese (this shell's output encoding is GBK and will garble Chinese — already corrupted a handoff file once).
11. **Restore point labels use real `date` output** (previously estimated elapsed time mentally; labels ran 14–26 minutes fast).
12. **Pure test project uses per-file source linking** (not ProjectReference): adding a pure core `.cs` requires syncing `Compile Include` in `PioneerFramework.Pure.Tests.csproj`;
    renaming files requires syncing the allowlist in `tools/check-frame-crossing.ps1` and vocabulary in `tools/check-frame-names.ps1`.

---

## 5. Red Lines (6 Added This Session; Remainder in 10-06 Handoff §4)

- Do not touch working backbones (mask/envelope/rocket paths bit-for-bit unchanged) · single frame-conversion entry · every new capability = **data-degenerate case** (don't build abstraction layers) · absent = zero · no sub-stepping · separate "fix" from "deviation" · **do not weaken test scenarios**;
- **(New) A yielded working mode must be restored** — otherwise the physical consequence (falling ⇒ crash ⇒ map destroyed) arrives dozens of seconds later and the player sees "transfer = instant boom";
- **(New) Two "position-mutating every step" modes must be mutually exclusive at entry** — never rely on the player remembering to turn the other one off;
- **(New) Vanilla's built-in `ConfigErrors` is a free checklist** — replicate offline-checkable ones into the gate (already added: texture exists / Def fields / `graphicClass`+`texPath`);
- **(New) Cleanup only deletes its own probes** (by self-recorded IDs, never snapshot-diff "created in this segment");
- **(New) Never run two acceptance entry points simultaneously** (they share the same scene pool and timeline);
- **(New) Runners must never fail silently** — freezes, misfired timeouts, and skips must all leave a locatable line (exception trace / heartbeat / guardrail line).

---

## 6. Remaining Accounts (Not Owned by This File, Kept As-Is)

- **Visuals/interaction line** (active checklist): repo root `Visuals-and-Player-Interaction-Status-20261012.md`; plan = `PFView-and-Visuals-Remediation-Plan-20261002.md`;
  its WIP files (`CompSteeringConsole.cs` / `Window_Steering.cs` / `PFView/MainTabWindow_PFView.*`) **are not owned by this line and must not be overwritten**
  — this session only **added 1 Gizmo + fixed 1 wrong icon line** inside `CompSteeringConsole.CompGetGizmosExtra` (when moving the entry to the steering console).
- **Eight-batch plan** = `Final-Plan-20260926.md`; **Perf TODO** = `Performance-Todo-MainThread-Stalls-20261001.md`;
  **Player guide overview** = `Player-Guide-PioneerFrameworkLite-Overview-20261006.md`; memory index = `MEMORY.md`.

---

## Appendix: New/Modified Files in This Session (for Review)

```
Source/PioneerFramework/Base/Game/Window_Transfer.cs        ← 控制台窗口（地块图/读数/搬运/悬浮 + PropulsionGizmo）
Source/PioneerFramework/Base/Buildings/CompSteeringConsole.cs ← +1 条 Gizmo（入口）+ 修图标路径（WIP 线的文件，只加不改布局）
Source/PioneerFramework/Base/Buildings/CompPropellantTank.cs  ← 撤掉挂在储罐上的入口
Source/PioneerFramework/Base/Game/SpaceGameComp.cs           ← CanHover / StopAnalyticTransfer / 模式互斥 / 到点恢复悬浮 /
                                                                DisposeGroupMap（地图处置收口）/ DestroyGroup(reason) /
                                                                CombatActionActive（D7②）/ 无限燃料分支 / 验收段异常留痕
Source/PioneerFramework/Base/Game/TimeScaleManager.cs        ← IsInCombatAction 公开 + 两个 GameComponentRef 缓存
Source/PioneerFramework/Base/Core/SpaceEntityGroup.cs        ← debugInfinitePropellant / hoverResumeAfterTransfer(±Analytic)
Source/PioneerFramework/Base/Debug/AtmosphereAcceptanceRunner.cs ← +3 条判据（模式互斥 ×2 / 到达恢复悬浮）+ 交战护栏 + 清场只清自己
Source/PioneerFramework/Base/Debug/PflTestKit.cs             ← 异步用例心跳（每 600 tick）
Source/PioneerFramework/Base/Debug/DebugShipSpawner.cs       ← SpawnEquatorHoverTest（超级测试船）
Source/PioneerFramework/Base/Debug/DebugTabMenu_PFL.cs       ← 调试钮（uiOrder 89）
1.6/Defs/Things/Buildings_DebugParts.xml                     ← PF_Building_Thruster_TestSuper（新）
tools/validate_config.py                                     ← 第 7.5 条（graphicClass / texPath）
```
