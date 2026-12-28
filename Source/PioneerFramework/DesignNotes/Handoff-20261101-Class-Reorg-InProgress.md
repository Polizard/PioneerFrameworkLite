> [English Translation](#english-translation)

# 交接 2026-11-01：类重组现场（批 1–5d 完成，批 5e 待续）

> **本文 = 当前现场权威**，取代 `Handoff-20261031-Class-Reorg-Batch1.md` 的权威地位（那份保留作逐批过程记录）。
> 设计/判据：`类重组方案-20261031.md`（§1–§19）· 归属表 `class-reorg-mapping-20261031.csv`
> · 预演副本分析 `预演副本-2PC-分析-20261031.md` · 授权件 `后端变更授权-20261031-类重组.md`
> · 回退点 `_backups/20261031-1240-pre-class-reorg-9519D1FC/`（逐文件 SHA256 已校验）。

---

## 0. 一行状态

批 1–5 **全部完成**（1–5d 已落地并全绿；批 5e 的 §4.1–§4.3b 落地 + **2026-11-01 12:37 进游戏验收通过**，用户确认功能正常）。
**表现层 → 引擎引用已归零、架构基线文件已删（闸门零容忍）**。
交付件 **`5AB14E34DE73C87A…`（3,223,040 B，Release 双构建同字节）**，**已部署**（游戏目录 = 仓库同哈希，
2026-11-02 13:15；中间各批哈希见 §8–§13）；HEAD `03880b4`；**未提交**。

| 现场 | 值 |
|---|---|
| 架构基线 | **0 文件 / 0 处**（`tools/architecture-baseline.json` 已删 ⇒ 闸门零容忍） |
| 小闸门 | Debug 0 error / **212 warning**（基线 214 −2）· 相关子集全过 · 架构/帧/后端锁 exit 0 |
| 全量闸门 | **12/12 ALL GREEN**：纯数学 1010 · 游戏 **1545** · MJ 6271 · Python 27（§4.3b 后重跑） |
| 变异 | **34/34**（§4.3b 后重跑） |
| 确定性 | Release 双构建同字节 `B7C9673F…` |
| 验收 | 2026-11-01 12:33–12:37 新包冒烟：用户确认功能正常；日志 **0 异常**（唯一 ERROR 是别的 mod 重复 packageId）· PFView 593 行读数全绿 · 搬运控制台地块图 37/37 |
| git | 暂存 715；未暂存 48（DLL/csproj/tools + 本轮改的 PFView/Orbital/Windows/API 文件 + 交接件）；未跟踪 15 |

## 1. 30 秒上手（先跑这四条）

```powershell
git log -1 --oneline; git status --short
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-architecture.ps1 -Fail    # 期望 exit 0（0/0，基线文件已删）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-frame-crossing.ps1        # 期望 passed
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1 -Fail    # 期望 exit 0（授权件在位）
```

全量闸门（本机 SDK 不在 PATH，**必须同一条命令先垫**）：

```powershell
$env:PATH='D:\PioneerFrameworkLite\.zcode\dotnet10;'+$env:PATH
powershell -NoProfile -ExecutionPolicy Bypass -File tools/test-all.ps1        # 12/12
powershell -NoProfile -ExecutionPolicy Bypass -File tools/MutationCheck.ps1   # 34/34，约 4 min
```

## 2. 当前结构

```
Source/PioneerFramework/
├─ PhysicsEngine/  146   Api(6) Math(5) Model(14) Parts(21) Systems(9) Propulsion(9)
│                        Trajectory(43) Guidance(11) Aero(4) Collision(3) Step(20) Derived(1)
├─ Gameplay/       165   Maps/Buildings/Launch/Landing/GroundAssembly/Combat/SpaceAI/Fleet
├─ World/          227   Celestial(117) Megastructures(60) RingWorld(39) Ephemeris(5) …
├─ Presentation/    90   PFView(73) Orbital(8) Windows(2) Visuals(3) …
├─ Debug/           54
├─ Platform/        15
└─ ThirdParty/     35
```

- **壳外唯一入口** = `PhysicsEngine/Api/`：`SpacecraftSnapshot` / `PhysicsApi` / `PhysicsCommands` /
  `PhysicsQueries` / 载荷契约两个。壳外代码**不许**直接引用 `SpaceEntityGroup` / `SpaceEntity` / `SpacePart` /
  `SpaceGameComp` / `ManeuverPlan` / `OrbitState` / `ThrustAxis` / `RadarAim` / `SpaceMapComp` 等。
- **概念类型**（`SpaceEntityGroup` 上的散字段已收成 4 个字段）：
  `PowerThermalState`(15) · `PropulsionSelection`(2) · `AttitudeRequest`(3) · `SensorSuite`(12)。
  原字段位置留了**转发属性**（过渡用，批 5e 后下线）。`IsStealth` 仍是组字段（船级事实，19 文件直接读）。
- **宿主**：`SpaceGameComp.cs` 6251 行 + 5 个 partial（`Staging/Hover/Burn/Guidance/Persistence`）
  + `MapArchiveService`（静态服务、显式传宿主；状态仍留宿主，保证预演副本契约不变）。
- **预演副本**：保留两阶段提交（Prepare 在副本上跑 → Publish 回写 / Abort 丢弃）；结论与测量计划见
  `预演副本-2PC-分析-20261031.md`。概念字段用值类型 ⇒ 副本不需要额外 Clone。

## 3. 已完成（批 1–5d）

| 批 | 内容 | 交付件 / 判据 |
|---|---|---|
| 1 | 目录重排：682 文件 → 6 层；4 工程 193 条显式链接；tools 路径同步 | `D31C327E`（纯移动**会**改字节：编译顺序） |
| 2 | `PhysicsEngine/Api` 快照面 + 7 条测试 | `E3219BE2` |
| 3a | `ThrustAxis` 从 `Gameplay/Maps/SpaceMapComp.cs` 迁入引擎 | — |
| 3b | `PowerThermalState`：15 字段 → 1；copy/publish 各 15 行 → 1 行 | `BE9DBA68` |
| 3c | `PropulsionSelection`：2 → 1；publish 不回写（输入单向下发） | `998DFBAE` |
| 3d | `AttitudeRequest`：3 → 1；`AttitudeAxis` 一并迁入 | `8C2CB9CF` |
| 3e | `SensorSuite`：12 → 1；`RadarAim` 上提；新增 `ConceptStateCopySafetyTests` | `1B929D09` |
| 4a | `MapArchiveService`（6 方法）；宿主 8284 → 8192 | `A5E80EFA` |
| 4b | `SpaceGameComp.Staging.cs`（422 行）；8192 → 7793 | `880AFC82` |
| 4c–4f | `.Hover.cs`(635) `.Burn.cs`(339) `.Guidance.cs`(501) `.Persistence.cs`(146)；7793 → **6251** | `6328FCAA` |
| 5a | 架构闸门（棘轮）+ `Piloting.cs` 4→0；基线 131→127 | `264D8235` |
| 5b | `Feedback.cs` 1→0；帧闸门事故（绝对帧不许进引擎） | `AFEA226A` |
| 5c | `RadarSweep.cs` 4→0；快照加 `RadarScanning` | `9AB1E9CB` |
| 5d | `MapNavigation.cs` 2→0、`PilotCamera.cs` 1→0；`CopyLinkedMapIds` | `C9D5A2FA` |
| 5e-1 | **§4.1 命令面**：`PhysicsCommands` 加 `SeparateStage` / `DeployPayload` / `SetAutoStage` / `EnterRoomMap`（按 id 解析 + 包宿主）；新增 `PhysicsCommandsTests` 7 条 | `380EA116`（3,277,824 B） |
| 5e-2 | **§4.2 查询/快照面**：`CopyNetworkOptions` / `CopyRoomParts` / `TryCollectTelemetry` / `TryGetLinkedMap` + `QuerySnapshots.cs` 三个类型；新增 `PhysicsQueriesTests` 8 条 | `B4364116`（3,282,944 B） |
| 5e-3 | **§4.3 PFView 主窗口取数改 id**：13 个 PFView 文件 77 处 → 0；新增 `EntitySnapshot` + `PartSnapshot` 三个角色位 + `CopyEntities`/`TryCopyEntityParts` + `GroupVisibleAt`/`TryGetGroupExactPosition`/`TryGetMapRelief`；`SensorManager`/`ContactTargetService` 加 id 重载；调试入口迁 `Debug/PFViewDebugBridge`；架构基线 119→43 | `AF8E28FA`（3,281,920 B） |
| 5e-4 | **§4.3b Orbital/Windows 窗口**：6 个文件 42 处 → 0；快照补机动/交会/搬运面 + `PlannedManeuverSnapshot`/`BurnQuote` + 7 条查询 + 13 条命令；四个窗口改收 id、`ManeuverPlanner.TryOpen(int)`；**架构基线归零并删除文件** | `B7C9673F`（3,287,040 B） |

每批都跑：Debug 0 error / 214 warning、`test-all` 12/12、变异 34/34、确定性双构建、架构/帧闸门（批 5 起）。

## 4. 批 5e 施工单（已完成：§4.1–§4.3b / 剩 §4.4 游戏内验收）

**为什么必须整体做**：`selected`（`SpaceEntityGroup`）与 `source`（`ResolveOperationGroup()`）这两个组对象被
`CanOperateGroup` / `ToggleManualSteering` / `TryOpenWeaponsFor` / `DrawNetworkSelectorButton` /
`ShowGroupMapMenu` / `TrySeparateStage` 共享；`Inspector` 的舱室列表还要 `SpaceMapGenerator.GenerateRoomMap(entity, part)`。
逐文件迁移会在 `Inspector` 撞墙——所以按下面顺序，一组一跑闸门。

### 4.1 命令面（先做，零 UI 风险；放 `PhysicsCommands`）— ✅ 2026-11-01 已完成（`380EA116`）

> 落地口径：四条命令只做「组 id / partId → 宿主对象」解析，语义全调既有宿主方法（`TrySeparateStage` /
> `TryDeployPayload` / `SetAutoStage` / `SpaceMapGenerator.GenerateRoomMap` + `EnterPocketMap`），
> **零物理语义新增**（授权件 §2「不在授权范围：物理算式 / 时间基 / 状态提交」未触碰）。
> reason 口径：组不存在 = `group-not-found`；无引擎 = `no-engine`；部件找不到 = `bay-part-not-found`；
> 其余（`single-stage` / `multi-entity` / `no-payload-design-id` …）**原样透传宿主**。
> 判据：`PhysicsCommandsTests` 7 条（未知组 / 部件解析成功与失败 / 开关落计划 / 非舱室件不进图）；
> 子集 31/31；Debug 214 warning；确定性 `380EA116…`；交付件同哈希；架构 119 未涨。

| 命令 | 实现要点 |
|---|---|
| `SeparateStage(int groupId, out int newGroupId, out string reason)` | 包 `host.TrySeparateStage(group, out reason)` |
| `DeployPayload(int groupId, int partId, out int newGroupId, out string reason)` | 先按 partId 定位 bay 件，再包 `TryDeployPayload` |
| `SetAutoStage(int groupId, bool enabled)` | 包 `host.SetAutoStage(group, enabled)` |
| `EnterRoomMap(int groupId, int partId)` | 解析 entity/part → `SpaceMapGenerator.GenerateRoomMap` + `EnterPocketMap` |

> `ToggleManualSteering` 只用到 `g.GroupId` + `CanOperateGroup`，改成 id 即可，不必新增命令。

### 4.2 查询 / 快照面 — ✅ 2026-11-01 已完成（`B4364116`）

> 落地口径：三条聚合查询 + 一条地图查询进 `PhysicsQueries`，类型进 `PhysicsEngine/Api/QuerySnapshots.cs`。
> · `CopyNetworkOptions`：只收 `ṁ>0`、同工质去重（首见者胜）、`AvailableKg` = 该网现存料（double）；
> · `CopyRoomParts`：只收未毁 `IsRoomModulePart`；`RoomLabel` 可为 null（UI 自己兜底文案）；
> · `TryCollectTelemetry`：数据部分与旧 `PFViewFleetTelemetry` 逐项相同（成员排序 / 最小 HP 口径 / 图装载 /
>   受损建筑 / Δv / 续航），每次 new 一份（UI 刷新频率，不在物理步内）；武器仍由调用方走 `CombatManager`；
> · `TryGetLinkedMap`：交付 §4.3 的 `CanOperateGroup(int)`，口径 = `group.GetLinkedMapComp()?.map`。
> **快照未加 `HasMap` / `MapCount`**：`Context` 只读 `GetLinkedMapComp`（→ `TryGetLinkedMap`），图计数已有
> `CopyLinkedMapIds` ⇒ 不加字段、不给每帧快照加工，避免新增每帧成本。
> 判据：`PhysicsQueriesTests` 8 条；全量 `test-all` 12/12（游戏 **1545**）；确定性 `B4364116…`。

| 查询 | 内容 |
|---|---|
| `CopyNetworkOptions(int, List<NetworkOptionSnapshot>)` | `DefName / Label / IsRcs / Ve / MassFlow / AvailableKg` |
| `CopyRoomParts(int, List<RoomPartSnapshot>)` | `PartId / EntityId / RoomLabel` |
| `TryCollectTelemetry(int, out TelemetrySnapshot)` | 部件健康（min hp / destroyed）、地图（loaded/archived）、Δv/续航 |
| `TryGetLinkedMap(int, out Map)`（§4.3 用） | 组的主图（操舵台准入口径） |

> 武器仍走 `CombatManager`（不是被闸门标记的引擎类型）；`FleetTelemetry` 只需去掉 `SpaceGameComp`/`SpaceEntity`/`SpacePart`。

### 4.3 主窗口取数改 id + 快照 — ✅ 2026-11-01 已完成（PFView 13 文件 77 处 → 0；`AF8E28FA`）

> 落地口径：
> · 新增 `EntitySnapshot`（实体级：图/姿态/偏移/件数/`PartSetVersion`）+ `PartSnapshot` 补**部件角色**
>   （`IsEngine` / `IsPayloadBay` / `HasControlCore`，火箭外壳网格用）；`CopyEntities` / `TryCopyEntityParts`；
> · 新增查询 `GroupVisibleAt`（出生淡入）/ `TryGetGroupExactPosition`（**开火基准**，不插值）/
>   `TryGetMapRelief`（图 + 逐格分类 + 版本；取图走 `FindPocketMap`，与旧 `GetEntityMap` 同口径）；
> · `SensorManager.PlayerCanSee(int)` / `TryGetKnownState(int,int,...)`、`ContactTargetService.TryResolve/TryFire` id 重载
>   （挂载点解析下沉，旧入口逐字保留）；
> · 窗口侧全走 `PhysicsApi`/`PhysicsQueries`/`PhysicsCommands`：网络选择/自动抛级/立即抛级/舱室进图 = 命令；
>   调试入口（传送/调速/交配队/预生成舱室图）迁 `Debug/PFViewDebugBridge`（引擎侧实现，PFView 只按 id 调）；
> · 删除 3 个无调用点的私有 helper（`IsIntelContact` / `ContactBodyMatches` / `EntityCountOf`）与 `groupListBuf` —— 死代码，git 历史可查。
> **剩余**：无（`Fleet.cs` 的最后 1 处已随 §4.3b 的 `ManeuverQueueWindow(int)` / `ManeuverPlanner.TryOpen(int)` 下线）。
> 判据：Debug 0 error / 213 warning（基线 −1）；PFView/API 子集 **389/389**（含 8 条结构守卫按新形态重钉，
> 语义不变：可见性先于真姿态读取、显式源先于宿主派发、仪表不读 `selectedGroupId`）；全量 `test-all` 12/12（游戏 1545）；
> 变异 34/34；确定性/交付件 `AF8E28FA…`；架构基线 119 → **43**。

- `selected`（局部组对象）→ `selectedGroupId` + 每帧快照；`ResolveOperationGroup()` → `ResolveOperationGroupId()`；
- `CanOperateGroup(SpaceEntityGroup?)` → `CanOperateGroup(int)`（快照 + `PhysicsQueries.TryGetLinkedMap`，§4.2 已加）；
- helper 签名改 id：`ToggleManualSteering` / `TryOpenWeaponsFor` / `DrawNetworkSelectorButton` / `ShowGroupMapMenu` / `DrawOperationPanel`；
- 连带文件：`Context` / `GUI` / `Layout` / `Scene` / `Objects` / `FleetTelemetry` / `Camera` / `FollowCamera` / `Atmosphere` / `Render`。

### 4.3b Orbital / Windows 窗口 — ✅ 2026-11-01 已完成（42 处 → 0；`B7C9673F`）

> 落地口径：
> · 窗口改收 **组 id**：`ManeuverQueueWindow(int)` / `Window_PlanEditor(int)` / `Window_Rendezvous(int)` /
>   `Window_LandingTarget(int)`；`ManeuverPlanner.TryOpen(int)` 静态入口（组不存在不开空窗）；
> · 新增快照/查询：`SpacecraftSnapshot` 补机动/交会/搬运面（队列总数、燃烧进度、交会目标/容差、当前网络、
>   `MaxAngularRate`、悬浮档、搬运进度/误差、调试无限燃料）；`PlannedManeuverSnapshot` + `CopyPlannedManeuvers`；
>   `BurnQuote` + `TryBuildBurnQuote`（干质量/选网口径收在引擎）；`TryToOrbitView`、`TryGetRendezvousProbe`、
>   `TryQuoteLanding`、`CopyEnduranceNetworks`、`CanHover`、`ResolvePlayerGroupIdForMap`；
> · 新增命令：`EmergencyStopBurn` / `CancelManeuversFrom` / `ClearManeuvers` / `ClearRendezvousGuidance` /
>   `EngageRendezvous` / `QueuePlan` / `SetCurrentNetwork` / `BeginLandingPrepare` / `LandAtTile` /
>   `SetHover` / `SwitchHoverTier` / `StopAnalyticTransfer` / `StartAnalyticTransfer`；
> · 等价性按旧窗口逐行对照：机动条目网络标签/`useNetworks` 语义、燃烧估算的备用网与"无网络"分支、
>   起搬的端点与共转速度、悬浮预检拒绝原因、Gizmo 的"玩家船主"判定（取图 `GetMapComponent` 优先 + `FindPocketMap` 兜底）。
> 判据：Debug 0 error / **212 warning**（基线 −2）；全量 `test-all` 12/12（游戏 1545）；变异 34/34；
> 确定性/交付件 `B7C9673F…`；**架构 0/0，基线文件已删**。
> 结构守卫：`CelestialSurfaceConsumerTests.AnalyticHoverAndTransferWindowFollowTheSameProviderPose` 改为按快照构造入参（同一语义）。

| 文件 | 处数 | 处理 |
|---|---|---|
| `Orbital/ManeuverQueueWindow.cs` | 10 | id + 快照 + 队列/机动命令 |
| `Orbital/Window_Rendezvous.cs` | 8 | id + `CopySpacecrafts` 过滤 + `TryGetRendezvousProbe` + 接合/断开命令 |
| `Windows/Window_Transfer.cs` | 15 | id + 快照几何 + 续航查询 + 悬浮/搬运命令 |
| `Windows/Window_LandingTarget.cs` | 5 | id + `TryQuoteLanding` + 着陆准备/落地命令 |
| `Orbital/Window_PlanEditor.cs` | 4 | id + `TryToOrbitView`/`TryBuildBurnQuote`/`QueuePlan` |
| `PFView/MainTabWindow_PFView.Fleet.cs` | 1 | `ManeuverPlanner.TryOpen(int)` 后归零 |

### 4.4 收口 — 2/3 完成（2026-11-01；剩游戏内验收）

1. ✅ `tools/architecture-baseline.json` 已降到 **0** 并**删除文件** ⇒ 闸门零容忍（`-Fail` exit 0，当前 0/0）；
2. ✅ 全量 `test-all` **12/12**（游戏 1545）· 变异 **34/34** · 确定性双构建同字节 `B7C9673F…`，交付件同哈希；
3. ✅ **进游戏验收**（2026-11-01 12:37，用户确认"功能正常"）：新包日志 12:33:13–12:37:42 / 106,348 行，
   **0 异常**、唯一 ERROR = 别的 mod 重复 packageId、**无日志断流**；PFView **593 行**诊断读数全绿
   （自转 296 行 `差 0.00 km ✓`、大气 73、抖动 52、参考系 31、蒙皮 5；地图浮雕 60×60 正常、Toon shader 已载）；
   搬运控制台地块图 **37/37 贴图**（25 km/格）；`[交会·批量20]` 20/20 对、引导 2–20 ms。
   **本局未触发、下次冒烟可补**：抛级（`[抛级]` 0 行）、解析搬运的起搬/停搬（`[搬运]` 0 行）、着陆、
   以及交会/机动队列窗口内的按钮动作（窗口本身无日志签名）。

**收口后的清理候选（非验收项，单独开工）**：§2 提到的 `SpaceEntityGroup` 上位概念字段的**转发属性**（3b/3c/3d/3e
过渡用、计划"批 5e 后下线"）现已到期——下线前先 grep 全部消费点（含 `Debug/` 与引擎内部），按"死代码先归档再删"做。
✅ **2026-11-02 批 6 已完成**：实际只剩 `SensorSuite` 的 12 个私有访问器（单文件、约 65 处使用），见 §10。

## 5. 判据口径（沿用到收口）

- Debug 构建 **0 error / 212 warning**（§4.3b 基线；原 214 有 2 条随删改的死代码消失，**不得新增**）。
- `test-all` 12/12：纯数学 1010 · 游戏 **1546**（§4.1 前 1530，§4.1 +7、§4.2 +8；批 6 +1 回归用例）· MJ 6271 · Python 27。
- 变异 34/34（`tools/MutationCheck.ps1`；不要强杀进程）。
- 确定性：`tools/verify-deterministic.ps1` 同字节；交付件 `1.7/Assemblies/PioneerFrameworkLite.dll` 与之同哈希。
- 架构闸门 `-Fail` exit 0 —— **零容忍**（基线文件已删，任何新增 Presentation→引擎引用直接红）；帧闸门 passed；后端锁闸门 exit 0。

## 6. 坑与红线（都踩过）

1. **绝对帧 display-only**：不许进 `PhysicsEngine/Api`；引擎只给系统系位置，绝对帧在表现层拼
   （教训 `Lmz0g30pa`；`check-frame-crossing` 会判红）。
2. **改公开签名漏改测试** ⇒ 测试工程编译失败，`test-all` 第 3 步 **3.5 s** 就红（不是行为回归）；
   先 `dotnet build Source/PioneerFramework.Tests/...` 再 `--no-build`（教训 `Lo9u18kxb`）。
3. **`--no-build` 会跑到变异检查残留的旧测试 DLL** ⇒ 假红（`PartRepairTests` 那次）；
   跑全量前确认测试工程刚重建过。
4. **计时用例** `LadderPlanCostTests.PlanCost_Intercept_DiagnosticsOnOff` 受机器负载影响（全量里红、单跑 3/3 过）；
   **不许改容差**；是否移出闸门改为台架，待用户裁定。
5. `SpaceEntityGroup.cs` 曾**两次**从工作区消失（git index 仍在）；恢复：`git checkout-index -f -- <path>`。
   再遇到先查文件系统/同步工具，不要慌着重写。
6. **编码**：含中文的 `.ps1` 必须 UTF-8 **BOM**；行内 `pwsh -Command` 不要写中文字面量（会乱码/解析错）（教训 `Lutk4qt0j`）。
7. **后端锁仍生效**：`PhysicsEngine/**`、`Gameplay/{Combat,Launch,Landing,GroundAssembly}/**`、
   `World/Celestial/Adapters/Physics/**`、`1.7/Assemblies/**`。授权件在位；改动仍要带证据/判据/回退。
8. **归档不删**；死代码进 `Source/Deprecated/`。
9. ~~**观察项（未裁定，勿顺手改）**~~ → **✅ 2026-11-02 批 6 裁定并修**：`HasMap` 是**实体级**事实，改到 `maps.Add`
   **之前**按实体复核（共享同一张图的后续实体不再被跳过；建筑计数仍按图去重）。回归测试
   `PhysicsQueriesTests.TryCollectTelemetry_SharedMap_MaplessFirstEntityDoesNotHideLaterMap`（修复前红、修复后绿）。
10. **结构守卫测试按源码形态判**（`PFViewUiIntegrationTests` / `PFViewThirdPersonTests` 读 IL 成员引用、
   `CelestialSurfaceConsumerTests` 反射调窗口私有方法）：改签名/换取数面后这些用例会红——**只许按新形态重钉同一语义**
   （可见性先于真姿态、显式源先于宿主派发、仪表不读 `selectedGroupId`、窗口几何按快照），不许删断言或放宽判据。
   §4.3 重钉 8 条、§4.3b 重钉 1 条。

## 7. 回退

| 范围 | 做法 |
|---|---|
| 源码 | `_backups/20261031-1240-pre-class-reorg-9519D1FC/Source/` 覆盖回仓库；或 `git restore --source=HEAD --staged --worktree` + 清未跟踪新目录 |
| 交付件 | 快照里的 `1.7/Assemblies/PioneerFrameworkLite.dll` 覆盖回仓库 → `Deploy-LiteToGame.ps1 -Version 1.7` |
| 单批 | 每批都有独立哈希；按 §3 表回退到对应提交/快照 |
| 架构基线 | `tools/architecture-baseline.json` 已删除（零容忍）；若要回退到棘轮模式，从 `_backups/` 或 git 历史恢复该文件再 `check-architecture.ps1 -Update` |

## 8. 过程记录

逐批流水（§3a–§3n）在 `Handoff-20261031-Class-Reorg-Batch1.md`；设计判据在 `类重组方案-20261031.md`（§1–§19）。
预演副本“有没有必要”的结论：**保留 2PC、先量化复制量**（`预演副本-2PC-分析-20261031.md`）。

**§4.1 流水（2026-11-01）**：`PhysicsCommands` +87 行（4 条命令）、新增 `PhysicsCommandsTests` 7 条（未暂存/未跟踪）；
Debug 0 error / 214 warning；全量 `test-all` **12/12**（游戏 1530→**1537**）；变异 **34/34**；确定性 `380EA116…`；
交付件同哈希（反编译确认 4 条命令在 DLL 内，成员 06000749/4A/4B/4C）。**未部署**（游戏目录仍 `9519D1FC…`）。

**§4.2 流水（2026-11-01）**：新增 `PhysicsEngine/Api/QuerySnapshots.cs`（3 类型）+ `PhysicsQueries` 4 条查询、
`PhysicsQueriesTests` 8 条；Debug 214 warning；`test-all` 12/12（游戏 **1545**）；变异 **34/34**；
确定性/交付件 `B4364116…`（3,282,944 B）。**未部署**。

**§4.3 流水（2026-11-01）**：PFView 主窗口 13 文件 **77 处 → 0**（`Fleet.cs` 留 1 处给 §4.3b）；
新增 `EntitySnapshot` + `PartSnapshot` 三个角色位、`CopyEntities`/`TryCopyEntityParts`、`GroupVisibleAt`/
`TryGetGroupExactPosition`/`TryGetMapRelief`，`SensorManager`/`ContactTargetService` 各 2 个 id 重载；
调试入口迁 `Debug/PFViewDebugBridge.cs`（传送/调速/交配队/预生成舱室图）；删 3 个无调用私有 helper；
结构守卫测试按新形态重钉 8 条（语义不变）。Debug **0 error / 213 warning**；PFView/API 子集 **389/389**；
`test-all` 12/12（游戏 1545）；变异 **34/34**；确定性/交付件 `AF8E28FA…`（3,281,920 B）；架构基线 **119 → 43**。

**§4.3b 流水（2026-11-01）**：Orbital/Windows 6 文件 **42 处 → 0**；`SpacecraftSnapshot` 补机动/交会/搬运面，
新增 `PlannedManeuverSnapshot`/`CopyPlannedManeuvers`/`BurnQuote`/`TryBuildBurnQuote`/`TryToOrbitView`/
`TryGetRendezvousProbe`/`TryQuoteLanding`/`CopyEnduranceNetworks`/`CanHover`/`ResolvePlayerGroupIdForMap`，
以及 13 条机动/交会/着陆/悬浮/搬运命令；四个窗口改收 id、`ManeuverPlanner.TryOpen(int)`；
`CelestialSurfaceConsumerTests` 的窗口几何用例按快照构造入参（同一语义）。
Debug **0 error / 212 warning**；`test-all` 12/12（游戏 1545）；变异 **34/34**；确定性/交付件
`B7C9673F…`（3,287,040 B）；**架构 0/0，`tools/architecture-baseline.json` 已删除（零容忍）**。
**未部署**。下一步 = §4.4 第 3 条：进游戏验收（PFView 七项 + 四个新迁窗口）。

**2026-11-01 12:32 部署**：`Deploy-LiteToGame.ps1 -Version 1.7` 成功；游戏目录 DLL = 仓库 `B7C9673F…`（3,287,040 B），
替换旧包 `9519D1FC…`（10-31 旧件）。同日 12:23–12:27 的冒烟日志是**旧包**的（见 §8 末尾读数），新包验收从下次启动开始。

**旧包冒烟日志读数（2026-11-01 12:23:53–12:27:00，Player.log 10.9 MB / 138,623 行）**：
· 真 ERROR 1 条（`cof.moretorture` 重复 packageId，别的 mod）· 异常 0 · Verse 警告 19 条（翻译 28 处、
  5 个别的 mod 缺 downloadUrl、9 条 PF 类型 StaticCtor、2 条 `[Maneuver] 带角度点火`、1 条日志上限）·
  Waylith 关闭期 NativeAllocation 警告 312 条 · Vulkan 警告 1 条；**无 `[PFView·…]` 读数行**；
· 物理侧正常：阶梯预热 Hohmann 0.27 ms / Phasing 2.57–4.95 ms；`[交会·批量20]` 20/20 对、G2–G40 出计划、
  交会引导整段 21.8 ms（t=277）；12:25:04–05 G18/G20 圆化、G22 霍曼；
· **日志 12:26:36 断流**：`Reached max messages limit` —— 触发前是 DevMode 的 `[燃烧·对账]`（40 行/步，
  每条 Waylith 还附 11 行调用栈）+ `[燃烧·诊断]`。旧包同样存在；下次冒烟若要读后半段，DevMode 下别同时烧 40 组。

**新包验收日志读数（2026-11-01 12:33:13–12:37:42，Player.log 8.8 MB / 106,348 行）**：
· ERROR 1 条（同上，别的 mod）· 异常 **0** · Verse 警告 17 条（全是既有/别人家：翻译 28 处、别的 mod 缺
  downloadUrl、PF 类型 StaticCtor、1 条 `[Maneuver] G13 带角度点火 7.3°`）· **无日志断流**（`[燃烧` 6746 行但未撞上限）；
· PFView **593 行**无一条 WARN/ERROR：自转 296（全部 `差 0.00 km ✓`）、大气 73、定居点 62、抖动 52、光照 31、
  参考系 31、基底球 12、恒星性能探针 11、蒙皮 5；`[PFView] 地图浮雕 Map=1 60×60 结构梁 3600 格`、`Toon shader loaded`；
· `[控制台] 地块图：37 格（有贴图 37）｜高度 500 km｜每格≈25 km` ×2 —— **§4.3b 迁的搬运控制台**在新包上正常出图；
· `[交会·批量20]` 20/20 对；`[交会引导·耗时]` 2–20 ms；`[Maneuver]` 122 行（正常执行日志）。

## 9. 后端性能优化（台架优先）——第一块：规划链纯核内存复用（2026-11-01）

- **授权**：用户 2026-11-01 14:1x 明确「我给予你后端授权，【FULLSPEEDFORWARD】」；范围 = 规划链纯核
  （`RendezvousCore` / `OrbitMath` / `Gooding` / `TransferGeometry` / `TwoImpulseTransfer` /
  `ChangeOrbitalElement` / `RendezvousGuidanceCore` / `RendezvousGoal` / `ManeuverRegime`）+ 为实现长度化
  归约追加的 `Platform/Threading/ParallelOps.MinIndex(values,count)` 重载；台架工程 `PioneerFramework.Bench` 同步。
- **备份**：`_backups/20261101-1407-pre-backend-perf-B7C9673F/`（2005 文件 / 94.3 MB，SHA256 全量校验 0 差异）。
- **改动**：
  · `RendezvousCore.PlanRecovery`：6 List + 6 ToArray + 3 工作数组 → **线程隔离 Scratch 复用**
    （规划预取会多线程调用 ⇒ `[ThreadStatic]`；同线程重入走一次性兜底，不破坏外层缓冲）；
  · 同函数内等待点位置/速度由**两次 Shepperd 传播**改为**一次** `OrbitView.Propagate`；
  · `ParallelOps.MinIndex(double[], int count)` 长度化重载（复用数组只归约前 count 项；语义与原归约**逐字相同**）。
- **台架 A/B**（Release、同轮交错 best-of、固定输入逐位探针）：
  · `PlanRecovery` 240/227 → **155–169 µs（≈1.46×）**；分配 **163,405 → 2,268 B/次（−98.6%）**；
  · 传播单次 317 ns vs 两次 636 ns（2.0×，已用于 PlanRecovery 内部）；
  · **`planningProbeHash = -4015677393109078714` 改前/改后完全一致**
    （换回备份文件 + `-t:Rebuild` 强制重建复核，排除增量构建假对照）。
- **闸门**：主工程 Debug 0 error；纯测试 RendezvousCore/ParallelOps **11/11**；全量 `test-all` **12/12**
  （纯数学 1010 / 游戏 1545 / MJ 6271 / Python 27；212 warning）；确定性双构建同字节；
  交付件 **`AEDABD5EB1A0FFF2…`（3,288,064 B）**。**已部署**（游戏目录同哈希）。
- **回退**：`_backups/20261101-1407-pre-backend-perf-B7C9673F` 覆盖两文件 + 台架回退；单块可回退。
- **下一块候选（未动）**：`ChangeOrbitalElement` 10.8 KB/次、`TwoImpulseTransfer` 3.8 KB/次；
  其余成对传播调用点（`ManeuverPlanner` / `HohmannCore` / `SpaceGameComp` / `AiOrbitPlanningJob`）需扩授权范围。

**调试菜单按钮编号（2026-11-01 用户要求）**：`[PFL Test]` → `00 验收` 下已加编号 ——
【01】一键验收 · 【02】中止验收（立即打印结论与计数）· 【03】机制在册自检 · 【04】tick 级日志（勾选）·
【05】物理步耗时·打印并清零 · 【06】规模验收·N 扫描 · 【07】性能优化验收探针（勾选）· 【08】一键测试（全覆盖）。
交付件 **`6CF6A0BE…`（3,288,064 B，仅标签变更）已部署**。

**验收日志读数（2026-11-01 14:33:50–14:36:30，新包 `AEDABD5E`，22.4 MB / 281,258 行）**：
- 一键验收两次（14:35:44 / 14:36:25），第一次 **14:35:59 撞 max messages 断流**（才 2/8 阶段），
  日志里**没有最终判定块**；只有阶段 1 `PASS: ⑮ 弹群命中…`。
- 真 ERROR 1 条（别的 mod 重复 packageId）；**[机制自检] A-3 ×2/次 = 过时断言**（Defs 已是
  `PioneerFramework.Celestial.CelestialSurfaceLayer`，自检仍比 `PF_CelestialSurfaceLayer`）。
- **[性能探针][不一致] ×38，两类，均属既有 2PC 结构（非本轮优化引入）**：
  ① `physicsResultsScratch` 在 2PC 输入契约里（`CelestialShipInputCopy.g.cs:27`）⇒ 副本扩容后下一步被正本旧数组覆盖 ⇒ 反复扩容；
  ② `CopyForCelestialStep` 每步把 `cachedPropulsionAggregator`/`cachedMapPropulsionAggregator` 置 null ⇒ 版本未变仍重建（G32）。
- 验收期间探针/影子全开 ⇒ 步钟读数（149→200→348 µs/步）**不能当优化收益口径**；`[交会引导·耗时]` 仅 1 条 2.0 ms。

**验收第二次（2026-11-01 14:45:20–14:46:13，新包 `6CF6A0BE`，玩家按【02】中止）= 完整判定块**：
- 总判定 **FAIL**：不变式 3 项（①聚合器无变更重建 **235**、②每步 scratch 身份变化 **644**、③探针兜底 **879**）
  + 值判据 2 项（A-3 ×2）；覆盖度 1/8（阶段 2 中止，未覆盖≠失败）；
- ㉖步钟 54 步 平均 **214.2 µs/步**、最慢 529.6 µs（探针全开，不可当收益口径）；引力段 0.6 µs/步、
  解析源表 0.44 µs、预取 1.64 µs；⑤组件缓存命中 585,423 / 实查 9；㉕实体注册表泄漏 0；㉑引力场影子 121/0。

**2PC / A-3 修复（2026-11-01 15:0x，用户"好，我们继续"授权）**：
- A-3 自检断言更新到权威类型 `PioneerFramework.Celestial.CelestialSurfaceLayer`（`PF_CelestialSurfaceLayer` 已是基类）；
- **scratch**：`prepared.physicsResultsScratch` 在输入拷贝后**恢复副本自己的数组**（纯缓冲，各宿主保身份；
  修"容量够却重分配"644 次/54 步；内容每步由 `UpdateAllMovements` 重填，无跨步语义）；
- **聚合器**：预演副本**自己的** `cachedPropulsionAggregator`/`cachedMapPropulsionAggregator` 跨步保活
  （首次 clone 仍置 null；`SourceStamp` 变则照常重建）。
- 闸门：全量 `test-all` **12/12**（1010/1545/6271/27，212 warning）；确定性双构建同字节；
  交付件 **`AB69F639…`（3,288,064 B）已部署**。
- 待验：再按【01】→【02】；预期 ①② 归零、A-3 通过。**若 `①聚合器影子 mismatch > 0` ⇒ 回退聚合器保活**
  （只留 scratch + A-3），因为那说明保活的缓存引用了过期的副本 parts/maps。

**【09】2PC 专项自检（2026-11-01，用户："专门做一个测试按钮"）**：
- `PerfAcceptanceRunner.RunFocusedSelfTest(phaseIndex=1, maxTicks=180)`：只跑阶段 2（合并态聚合器），
  **3 秒后自动出结论并清场**；进入前按"会话基线"清掉上次测试残留组；跑完自动恢复阶段勾选/电池开关。
- 菜单 `00 验收` 新增 **【09】2PC 专项自检（单阶段·自动清场·自动判定）**；不再需要手动中止。
- 交付件 **`9E603D1B…`（3,289,600 B）已部署**；`test-all` 12/12。
- 使用前提：**先重读档/重启**——会话基线在第一次调用时建立，本会话已残留的测试组会进基线，清不掉。
- **首跑读数（15:44:50）**：FAIL，`①无变更却重建聚合器 13 次`、兜底 13；`②scratch 校验=14/身份变化 0`；
  覆盖 1/1。**根因不是副本缓存**：`PublishCelestialStep` 按契约每步清空**正本**缓存（`cachedPropulsionAggregator=null`
  + stamp=MinValue），而探针把正本下一次查询重建误判成"复用失效"；副本缓存 `reused=1` 是另一回事。
- **修法（2026-11-01 15:5x）**：新增 `SpaceEntityGroup.IsPreparedCopy`；`PerfProbe.AggRebuild` 对正本重建
  记 `AggRebuiltPublished`（**契约预期，非缺陷**），只有**预演副本**的"输入未变却重建"才记 `AggRebuiltNoChange`；
  发布路径恢复原清空（字段覆盖契约测试通过）；结论行同时报"正本发布后重建 N 次=契约预期"。
- 闸门：全量 `test-all` **12/12**；交付件 **`870CE31A…`（3,289,600 B）已部署**。
- 再跑【09】预期：硬指标 0、覆盖 1/1 ⇒ PASS；`reused` 仍可能小（副本缓存保活只覆盖"副本自己查询"的路径），
  但不再被误判为缺陷。

**【09】PASS（2026-11-01 15:56:49，`870CE31A`）**：
- `PASS: ① 合并态弹群（N=8）群级燃烧走聚合器缓存 reused+1`；
- 硬指标 **全部为 0**；覆盖 **1/1**；**总判定 PASS**；
- `① reused=1 / rebuilt=1`（另有"正本发布后重建 14 次 = 契约预期"单独计数）；`② scratch 校验=15 / 身份变化=0`；
- 会话仅 3 行 ERROR（别的 mod 重复 packageId + 2 栈帧），`maxmsg=0`，**WorldCameraDriver NRE=0**（重启后消失）。
- 结论：**2PC 聚合器/scratch 两条探针红字已消**；【09】单按钮自检可用（无需手动中止）。
- 下一步（可选）：干净局跑一次正常场景（如 `交会批量20`）读 `[交会引导·耗时]`/`[步耗时]`，验证台架 1.46× 的游戏内表现；
  或继续第二块台架优化（`ChangeOrbitalElement` 10.8 KB/次、`TwoImpulseTransfer` 3.8 KB/次）。

**第二块（规划链 CPU）：`TwoImpulseTransfer` 的 dt 传播缓存（2026-11-01 16:0x）**：
- `LambertFunctionCached`：目标函数里的第一次 Shepperd 传播只依赖 `x[0]=dt`；切 `tt`/`offset` 轴时 dt 不变
  ⇒ 按线程记忆省一次传播。epoch 每次 `Maneuver` 递增（防不同搜索/args 串缓存），`[ThreadStatic]` 保证并行种子互不影响；
  另留 `UseBurnCache` 诊断开关供台架同轮 A/B。
- 台架（Release、同轮交错 best-of，三轮）：缓存开 **207.16 / 207.34 / 207.22 µs** vs 关 **222.14 / 236.52 / 220.92 µs**
  ⇒ **快 6–12%**；中位受笔记本抖动（散 30–60%）未作为判据；**`planningProbeHash` 逐位不变**。
- 未做：`ChangeOrbitalElement` 的 10.9 KB/次（主要来自 `Parallel.For` 分区，不划算）；其余候选留台账。
- 闸门：全量 `test-all` **12/12**；交付件 **`E2ACDA48…`（3,290,624 B）已部署**。

**2PC 结构成本量化（2026-11-01 18:2x，只量不改）**：
- `PerfProbe` 新增 `2PC拷贝/2PC提交` 两段钟（`CopyForCelestialStep` / `ShipPart.Commit`），
  并复用既有 `ExtraClock` 把**认知层/碰撞·战斗/AVM** 三段并进 `[步耗时]` 行；
- `[步耗时]` 现在直接给出：`2PC拷贝=X µs/步 占整步=Y%｜2PC提交=…｜消费者：认知层/碰撞·战斗/AVM`；
- 判据：拷贝占比 ≥15% ⇒ 做热/冷字段拆分；消费者占大头 ⇒ 先做消费者预算/节流；都小 ⇒ 2PC 收手。
- 闸门 12/12；交付件 **`7ACF02D7…`（3,291,136 B）已部署**。

**P0-1（2PC 缩表，2026-11-01 18:4x）**：
- 从 `CopyCelestialInputFieldsTo` / `PublishCelestialStep` 移除 **28 个纯诊断/日志字段**：
  `burnDbg*`/`burnDiag*`/`burnHeadStepsLogged`/`hoverLog*`/`transferMidLogged`/`transferArriveLogged`/
  `hoverShortfallLogged`/`intakeFlameoutLogged`/`envelopeRoutedOffLogged`/`appliedDvAudit`/`burnStepAuditCount`/
  `impulseProbeSteps`/DEBUG 查询计数；`CelestialInputFieldSchema` **保留全部字段名**（它是"每个字段都有策略"的清单，
  不是 copy 列表；删它会挂 `CelestialShipStepBufferTests`）。
- 契约：`CelestialShipFieldCoverageTests` + `CelestialShipStepBufferTests` **13/13**；全量 `test-all` **12/12**。
- 预期：`2PC拷贝` 中位 99.5 µs → ~87 µs（223→195 字段，−12.6% 拷贝，约 −3–4% 整步）；等一次 `交会批量20` 读数。
- 回退：`_backups/20261101-1900-pre-p01-copy-shrink`（两个原文件）→ 重建 Release → DLL 回 `7ACF02D7…`。
- 交付件 **`584F3132…`（3,290,624 B）已部署**。

**台架收口（2026-11-01 19:0x，三轮完整 bench）**：
- **`planningProbeHash = -4015677393109078714` 三轮恒同**（改前/改后一致）；checksum 每轮非零；
- 本机热节流证据：4M sqrt 标定 **10.2 → 13.8 → 14.7 ms**（后两轮慢 35–44%）⇒ 只信同轮 A/B 与比值，绝对值用第一轮；
- 第一轮：`PlanRecovery` **156.2 µs / 2,273 B**（优化前 227.4 µs / 163,405 B ⇒ **1.46× / −98.6%**）；
  `TwoImpulse` 242.7 µs / 3,798 B，dt 缓存 A/B **207.7 vs 218.6 µs**（后两轮 268.5/290.3、272.4/292.4 ⇒ **5–8%**）；
  `ChangeApoapsis` 31.3 µs / 9.4 KB；传播单次 316 ns vs 两次 633 ns；`GetOrbitPoints(60)` 882 ns / 1,496 B；
  Gooding 300 ns、Izzo 169 ns；分配面与优化后一致，无新增。
- 结论：台架线收口；下一步是游戏内的碰撞配对循环（`[碰撞链成本]` 配对循环 ≈350 µs/步，占碰撞链 86%）。

**碰撞配对循环拆账（2026-11-01 19:2x，只数不改）**：
- `CombatGrid.EnumerateShipPairs` 增三个计数：**原始格对**（各格 C(n,2) 之和）/ **配对测试**（逐对过滤调用）/
  **产出**（过筛后 yield）；`[碰撞链成本]` 行同步打印，窗口末清零。
- 判读：原始对或配对测试 ≫ 产出 ⇒ 枚举层（格注册/SAP/去重）；三者接近 ⇒ 逐对体（缓存/球/扫掠/窄相）。
- 交付件 **`90A3D35D…`（3,291,136 B）已部署**；等一次 `交会批量20` 读数。

**枚举段拆账（2026-11-01 19:4x，只量不改）**：
- 新增 `枚举` 子段（`EnumerateShipPairs` 遍历格/SAP/过滤的时间，yield 出去的逐对体不计入），
  并在 `[碰撞链成本]` 加 `格=总/≥2艘/船-格条目`；上一轮证明逐对体（缓存 0.7 / 球 0.0 / 扫掠 0.2 µs）
  与候选（≈产出）都很小，故用这一刀验证 394 µs/步 是否全在枚举。
- 判读：`枚举` ≈ `配对循环` ⇒ 改枚举（只遍历 ≥2 艘格，保持确定性顺序）；否则查逐对体外的其它路径。
- 交付件 **`B61D887C…`（3,291,648 B）已部署**；等一次 `交会批量20` 读数。

**同格 256 读数 + SAP 轴选择（2026-11-01 22:5x–23:0x）**：
- 稳态：碰撞链总 595–599 µs/步，船对 **488–492 µs**；`枚举` 0.1 µs/样本 × ≈1,760 样本/步 ≈ **176 µs/步**；
  配对测试 **9.4–9.6M/窗口（≈31k/步，接近 n²/2）**；候选=产出 528k/窗口（≈1,760/步）；格=38/1/256。
- 结论：枚举不在 0/1 艘格，而在 **256 艘格的 SAP 轴选择**——固定 X 轴几乎不剪枝。
- 改：每格按扫掠 AABB **最大跨度轴**（X/Y/Z）排序与 break，其余两轴区间检查；轴选择确定性。
- 闸门 12/12；交付件 **`D2116ADE…`（3,292,160 B）已部署**；待同格 256 复测（预期配对测试大降；若配对顺序敏感回归再评估）。

**同格 256 复测 + 配对循环体（2026-11-01 23:0x–23:3x）**：
- 轴选择后：配对测试 **9.5M → 600k/窗口（−94%）**，但船对仍 **~490 µs/步**、候选 528–547k/窗口（≈1,800 对/步）
  ⇒ **成本在每对循环体（~0.27 µs/对）**，不在 SAP 扫描；`枚举` 0.1 µs/样本 × ≈1,800 ≈ 180 µs/步。
- 改：① `TimeScaleManager.GetPhysicsTickSafe()` 提到循环外（原每对 2 次）；② 同一 `a` 在 SAP 内层连续配多个 `b`，
  局部复用 `GroupCollisionCache`（用 `epoch` 校验，防碰撞解算后的失效缓存被复用）。
- 闸门 12/12；交付件 **`15260DA4…`（3,292,160 B）已部署**；待同格 256 复测船对。若仍不动，再拆早退对固定开销。

**生产口径开关（2026-11-01 23:4x）**：
- 同格 256 复测（`15260DA4`）：船对 498.3 → **410.3 µs（−17.7%）**，但每步 ≈1,760 对 × 3 子段 × 2 Stopwatch
  ≈ **200 µs/步是仪表税**（DevMode 才开）；`组缓存` 已降到 0.0。
- 新增 `PerfProbe.CollisionStagesForceOff` + 调试菜单 `80 调试日志 → 碰撞链成本·关子段钟（生产口径）`：
  保留 `[碰撞链成本]` 外层总/同步/船对，关掉逐对子段钟（生产口径）。
- 判读：生产口径船对 ≤200 µs ⇒ 同格 256 收，转多 part 接触；≥300 µs ⇒ 继续拆早退对/字典查找。
- 闸门 12/12；交付件 **`0D694387…`（3,292,160 B）已部署**。

**收口验证（2026-11-02 00:21，同一 `0D694387`）**：
- 【09】2PC 专项自检 **PASS**：硬指标全 0、覆盖 1/1、① reused=1 / rebuilt=1（正本发布后重建 14 = 契约预期）、② scratch 15/0；
- 00:00 的 `多part 多点对撞`（同一 build）接触求解正常（初始 3 接触 → 末 0，无异常/双解算）；
- 碰撞性能线按用户裁定**收口**，最终部署 **`0D694387…`**。

## 10. 批 6：类重组清尾（2026-11-02）

**背景**：§4.4 清理候选到期（批 3b/3c/3d/3e 的过渡转发属性），加上 §6.9 的 `TryCollectTelemetry` 观察项经用户裁定修。
**授权**：用户 2026-11-02 选择「② 类重组清尾」；范围 = `后端变更授权-20261031-类重组.md`（批 5 后下线条款）+ 该选择。

**改了什么**
- `SpaceEntityGroup.cs`：删除 **12 个** `SensorSuite` 私有转发访问器（`activePing` / `jamming` / `revealUntilPhysics` /
  `buildingJamBonus` / `cachedJamStrength` / `buildingTechBonus` / `radarCap` / `radarAim` / `radarManualDir` /
  `radarTrackGroupId` / `cachedSignal` / `cachedDetect`），内部引用全部改 `sensorSuite.*`；公共 API 签名不变。
  清点口径：12 处定义 + 65 处使用，**只在 `SpaceEntityGroup.cs` 一个文件**（4 个 partial 零引用）。
- `PhysicsQueries.TryCollectTelemetry`：`HasMap` 复核从 `maps.Add` **之后**移到**之前**（逐实体复核；建筑计数仍按图去重）。
- `PhysicsQueriesTests` 新增回归用例 `TryCollectTelemetry_SharedMap_MaplessFirstEntityDoesNotHideLaterMap`
  （共享图的后续实体仍被计入；修复前红、修复后绿——已做回退/恢复自证）。
- **刻意没动**：`sensorSuite.cachedJamStrength` 重算不清零（已登记缺陷，属 EW 平衡改动，等单独裁定）。

**判据**
- Debug **0 error / 212 warning**；相关子集 `Signal|Sensor|ConceptState|PhysicsQueries` **31/31**。
- 全量 `test-all` **12/12**：纯数学 1010 · 游戏 **1546** · MJ 6271 · Python 27。
- 变异 **34/34**（全部变异必红、还原逐字节同）。
- 确定性双构建同字节 **`1CE64C261274421E7522FD4B68B08426F70BC0B9C245CE85F0FD1098F1504BB8`**（3,291,136 B）；
  交付件同哈希，`check-committed-dll` 通过。
- 架构 0/0 · 帧 passed · 后端锁 exit 0。
- **已部署**：游戏目录 = 仓库 = `1CE64C26…`（2026-11-02 00:49，替换 `0D694387…`）。

**回退**：`_backups/20261102-0040-pre-reorg-cleanup-0D694387/` 覆盖 3 个源文件 + 旧 DLL → 重建 Release → 回 `0D694387…`。

**下一步（未动）**：出生协议批 B/C（`Emitted` → `pendingBirths`、单入口、消亡对称/超时/存档）仍是已裁定未施工的最大一块；
功能化欠账里的 `cachedJamStrength` 累加是 1 行 + 1 测试的候选（需先裁 EW 口径）。

## 11. P0-2/P0-3 微批（2026-11-02 01:1x–01:37）

**来源**：`Handoff-20261031-Merge-Landed.md` §6.5 的 P0-2 / P0-3；用户 2026-11-02 选「P0-2 + P0-3 零风险微批」。

**P0-2（`PhysicsTimeLine.EpochIndex` 缓存索引）—— 先判后不接**
- 算法模型台架（与 `EpochIndex`/`Evaluate` 同形；200M 次/轮、预热 2M、best-of-9）：
  old/current(2)=**2.62 ns**、new=2.91 ns；old/historical(3)=**2.90**、new=3.35；old/current(3)=**2.66**、new=2.90。
- 结论：epoch 列表实际只有 2–3 项，且从末项回溯、当前 tick 直接命中；缓存索引多两道边界检查 ⇒
  **未观察到收益（反而略慢）**，按“先判后修 + 不许增加性能消耗”**不落码**，只登记。
- 台架源码存档：`_backups/20261102-0115-pre-p02p03-1CE64C26/p0-2-bench/`。

**P0-3（宿主解析走 `GameComponentRef` 缓存）—— 已落地**
- 7 处 `(preparedPhysicsHost ?? Current.Game?.GetComponent<SpaceGameComp>())` → `(preparedPhysicsHost ?? SpaceGameComp.GetCached())`：
  `SpaceEntity.cs:202/235/604/1499`、`SpaceEntityGroup.cs:257/490`、`SpaceEntityGroup.Inertia.cs:119`；
  同文件另 2 处（`GetLinkedMapComp` / `GetEngineThrustTorque`）本来就用 `GetCached()`，物理模型共 9 处统一。
- 语义：`GameComponentRef` 按 Game 缓存、跨局自动失效、未命中不写缓存（`Platform/Shared/GameComponentRef.cs`）；
  “组件表在 Game 生命周期内不增删”是该类既有前提；`GetCached()` 返回 `SpaceGameComp?`，`??` 表达式类型不变。
- 另加 **`AdvancePhysics` 进并行区之前的首次实查预热**（`SpaceGameComp.Time.cs` 顶部）：
  `GameComponentRef` 首次实查若落在 `ParallelPhysicsInProgress` 相位里会打一次 G1/R5 告警
  （`SwarmScaleAcceptanceRunner` 已有同款预热先例）；预热后相位内全是缓存命中，成本 = 每批一次缓存检查。

**判据**
- Debug **0 error / 212 warning**；子集 `SpaceEntity|Inertia|ConceptState|CelestialShip|Propulsion` **66/66**；
  `Celestial|TimeScale|Physics` **354/354**。
- 全量 `test-all` **12/12**（1010/1546/6271/27）；变异 **34/34**；确定性
  **`E71B4171E9FB3C690969ADA7BF2DDD43213A2E859E0597C4834BE316651349CA`**（3,291,136 B）；
  `check-committed-dll` 通过。
- 架构 0/0 · 帧 passed · 后端锁 exit 0；**已部署**（游戏目录 = 仓库 = `E71B4171…`，2026-11-02 01:37）。

**Flake 登记（未软化测试）**：`CelestialPhysicsPropertiesTests.NativeXmlResolvesOpaqueInitialization…`
在两次 `test-all` 全量首跑各红一次（`DirectXmlToObject` 处抛；`CelestialXmlTestScope` 把任何 `Log.Error`
抛成异常）；随后单测/单类/5 连跑直连全量/最终 `test-all` 均绿。该用例不触达本次改动路径（grep 无交集），
测试程序集 `DisableTestParallelization = true` ⇒ 判为既有全局 `Log.Error` 夹具 + 异步尾部的低概率 flake，
登记观察；**不改测试断言/容差**。若再红，先查“前一个测试的异步尾部是否在 XML 夹具窗口里 `Log.Error`”。

**回退**：`_backups/20261102-0115-pre-p02p03-1CE64C26/` 覆盖 4 个源文件 + 旧 DLL `1CE64C26…` → 重建 Release → 回 `1CE64C26…`。

## 12. P1-1：诊断日志编译期切除（PF_DIAG，2026-11-02 01:5x）

**目标**：开发版有日志、发布版把诊断 **Message** 在编译期整体切除（不是运行时 `Prefs.DevMode` 兜底）。
**范围**：Message 级（`PhysicsLogMessage` / `GroupPhysicsMessage`）；Warning / Error / 用户可见 `Verse.Messages` 保留。

**改了什么**
- `PioneerFramework.csproj`：`EnableDiagnostics`（Debug=true / Release=false）→ `PF_DIAG`；新增 `GuardDiagnosticRelease`
  （`PrepareForBuild` 前拦截：诊断版 Release 的 OutputPath 含 `1.7` 直接 Error，必须显式输出到临时目录）。
- `SpaceGameComp.CelestialStep.cs`：`PhysicsLogMessage` 加 `[Conditional("PF_DIAG")]`；
  `SpaceEntityGroup.CelestialStep.cs`：`GroupPhysicsMessage` 同款。**调用点一行未改**
  （源码 101 处匹配 = 1 定义 + 100 调用行）。
- Warning/Error 路径不变：`PhysicsLogWarning`→`PhysicsLog(1)`、`PhysicsLogError`→`PhysicsLog(2)`；
  `PhysicsLogMessage`→`PhysicsLog(0)` 被条件化。`GroupPhysicsMessage` 是 `private void`，仅做日志。

**构建矩阵**

| 配置 | 命令 | PF_DIAG | 用途 |
|---|---|---|---|
| Debug | `dotnet build -c Debug` | on | 开发/测试（全日志 + pdb） |
| Release | `dotnet build -c Release` | off | 发布（优化、无 pdb、诊断 Message 切除） |
| ReleaseDiag | `dotnet build -c Release -p:EnableDiagnostics=true -p:OutputPath=D:\tmp\p11-diag\` | on | 同优化 + 日志，A/B 用 |

**IL 级证据**（DecompilerServer，三个 DLL 同一份源码）
- Debug：`PhysicsLogMessage` 有调用点（工具报 99，含 `GroupPhysicsMessage` 内一处；源码 100 处调用行，差 1 未逐一核对）；
- Release：**0 调用点**；`GroupPhysicsMessage` 0 调用点；Warning 在 Release 仍有 **18** 个调用点（保留）；
- ReleaseDiag：有调用点（同 Debug 口径）；体积 Release **3,264,000 B**（P1-1 前 3,291,136 B，−27,136 B）。

**判据**
- `test-all` **12/12**（Debug，日志开着；1010/1546/6271/27）；`dotnet test -c Release` 全量 **1546/1546**（PF_DIAG 关）；
- 变异 **34/34**；确定性 `BE8AAB90D9363FC4…`（3,264,000 B）；`check-committed-dll` 通过；
- 架构 0/0 · 帧 passed · 后端锁 exit 0；**已部署**（仓库=游戏目录，2026-11-02 01:56）。
- 注：Release 全量测试通过只证明“无日志构建不破测试”，**不能**证明切除生效；切除判据是上面的 IL 0 调用点。

**副作用审计（`[Conditional]` 会删实参求值）**：100 处调用行里，实参只含字段/属性读、纯数学（`Math.*`/`Mathf.*`）、
只读列表索引、`StringBuilder.ToString()`，以及三个只读辅助（`MainAxisBurnAngleDeg` / `NoMapFuelSummary` /
`TryGetAeroContext`——后两者会分配但无状态写）。未发现赋值/自增/集合写。

**明确没切**：Warning（18）/Error（5）保持；物理目录 114 处直接 `Log.Message`（多在 Debug/验收器/一次性命令）未动；
`PerfProbe.StepClockMaybeAutoLog` 仍是 `Prefs.DevMode` 运行时门（每 300 步一行）——第二刀再按“每步 vs 一次性”分类。

**踩坑（已挡）**：守卫最初放 `BeforeTargets="Build"`，报错时 DLL 已被写进 `1.7/Assemblies`
（诊断版 `D9D70F67` 短暂覆盖交付件）；已重建正常 Release 恢复 `BE8AAB90`，守卫改到 `PrepareForBuild` 并按
OutputPath 拦截。`-p:EnableDiagnostics=true` 必须配显式 `-p:OutputPath=<临时目录>`。

**回退**：`_backups/20261102-0150-pre-p11-nolog-E71B4171/` 覆盖 3 个源文件 + 旧 DLL `E71B4171…` → 重建 Release → 回 `E71B4171…`。

## 13. P1-2/P2（2PC 深水区）第一刀：只读零件整体共享（2026-11-02 02:0x–02:33）

**先判（无头台架，Release，32 舰；`CelestialShipBenchScope`）**
- 0 件/舰：`copy=56.94 µs/步（10.2%）`、`commit=7.48（1.3%）`、`step=555.58 µs`。
- 20 件/舰：`copy=147.36 µs（18.9%）`、`commit=11.04（1.4%）`、`step=778.05 µs`
  ⇒ **越过交接件“拷贝占比 ≥15% ⇒ 做热/冷拆分”的触发线**。
- 拆账：临时去掉零件 25 个字段赋值只省 **6.7 µs**（147.36→140.69）⇒ 字段级 P2 的收益上限只有 ~4.5% copy（~0.9% step）；
  零件增量的大头是**每件一次的私有对象/容器/Project**。

**因此 P2 改道**：253 字段拆三表（字段级）**不落**——按测量不划算，且契约测试重写风险高；改为在**对象粒度**做“只读共享 / 可变私有”：
- 零组件零件在物理步里**整体只读**（无储罐/组件可变；位置/形状/装甲不在步内改）⇒ 直接共享规范侧 `SpacePart` 对象；
  Prepare 时预热一次 `Stats`（派生缓存，非预演写），步内只读；
- **全船零件都零组件**时，prepared 实体直接共享规范侧 `parts` 列表（省掉每件 Project/委托）；
- 只要有一件带组件（储罐等）⇒ 回到逐件 `CopyForCelestialStep` / `Project`（储罐私有克隆 + 回写）。

**改动**
- `SpaceEntity.CelestialStep.cs`：
  · `SpacePart.CopyForCelestialStep`：`components.Count == 0` ⇒ `_ = Stats; return this;`（整体共享）；
  · `SpaceEntity.CopyForCelestialStep`：先扫一遍零件，全零组件则 `copy.parts = parts`（共享列表），否则原 `Project`。
- `CelestialShipBenchScope`：新增 `partsPerShip` 参数（默认 0，既有测试不变）。
- `CelestialShipStepBufferTests`：
  · `ReusedAndFreshGraphsWithPartsProduceBitwiseIdenticalBurns`（16 舰 × 20 件 × 30 commit，复用图 vs 全新图逐位同）；
  · `ZeroComponentPartsAreSharedReadOnly`（part 与 `parts` 列表均 Same；步后规范侧 hp/condition/isDestroyed/组件数不变）；
  · `PartsWithComponentsAreCopiedNotShared`（part 与列表均 NotSame；储罐组件 NotSame + 质量一致）。

**判据**
- 同台架 copy **147.36 → 73.31 µs/步（≈−50% copy；占比 18.9% → 9.8%）**；commit 9.77 µs、step 745.48 µs。
- 目标子集 16/16；全量 `test-all` **12/12**（游戏 **1549**）；`dotnet test -c Release` **1549/1549**；变异 **34/34**；
- 确定性 **`AB44494C1DE519E3…`**（3,264,000 B）；架构/帧/锁 exit 0；**已部署**（仓库=游戏目录，2026-11-02 02:33）。
- 注：自审抓过两版问题——共享规范侧空表（2PC 违规）与残留旧容器；最终版改为整体共享 + `Stats` 预热 + 步内只读快照测试。

**下一步候选（未做）**
- **B 已落地（2026-11-02，见 §14）**：船退出天体事务，天体先提交、船在已提交区间跑；copy/commit = 0，
  台架状态哈希与 pre-B 逐位同。A（publish-undo）/ C（状态块/SoA）保留为替代方案，
  见 `2PC复制替代-架构对比-20261102.md`；当前不需要再为 copy 做字段/容器优化。
- 有组件但无储罐的零件、混合船 `Project`、组/实体字段缩表：**随 copy 一起作废**（不再有复制面）。
- 其他线：多 part 接触、P1-1 第二刀、出生协议 B/C 仍待排。

**回退**：`_backups/20261102-0205-post-p12-2pcparts-E017A65B/PRE_STATE.md`
（删 `SpacePart` 整体共享分支 + `SpaceEntity` allPartsShareable 分支 + 三条测试；DLL 回 `BE8AAB90…`）。

---

## 14. 2026-11-02：B 解耦落地（船退出天体事务）

**裁定**：用户要求铲除 2PC 防御性编程。按 B 改：**天体/时钟先提交，船在已提交区间上跑；
ship participant、2PC 副本、字段契约、提交回写整条删除。** 动态天体命令不再能中途 abort 船。

### 14.1 改了什么

- `SpaceGameComp.CelestialStep.cs`
  - `AttachCelestialParticipants` 只挂 Clock（不再挂 ShipParticipant）；
  - 删 `ShipParticipant` / `ShipPreparation` / `CopyForCelestialStep` / `ShipPart` /
    `CompleteCelestialShipStep` / `physicsPreparation` / 诊断消息队列；
  - 新增 `celestialShipStepFaulted` 硬故障闩锁。
- `SpaceGameComp.Time.cs`
  - 先 `AdvanceCelestialPhysicsInterval`（provider + clock 提交），再 `UpdateAllMovements(tsm, step)`；
  - 船步异常：置闩锁、`CelestialPhysicsErrors=[ShipStepFault]`、`Log.Error`、`throw`；之后 `AdvancePhysics` 早退。
- `SpaceGameComp.cs`
  - `UpdateAllMovements(tsm)` 委托到 `UpdateAllMovements(tsm, PhysicsStep?)`；
  - 用**提交前捕获的显式区间**（dt / 子步 / start / end），不再依赖已清空的 `activeStep`。
- 删除文件：`CelestialShipInputCopy.g.cs`、`CelestialShipStepBuffers.cs`、
  `SpaceEntity.CelestialStep.cs`、`SpaceMapComp.CelestialStep.cs`。
- `SpaceEntityGroup.CelestialStep.cs` 只留组诊断消息；`preparedPhysicsHost` / `IsPreparedCopy` /
  `physicsPreparation` 引用全部清成 live 路径（`SpaceGameComp.GetCached()`）。
- 删除测试：`CelestialShipFieldCoverageTests`、`CelestialShipStepBufferTests` 的
  prepared/共享用例、`CelestialRealPhysicsAcceptanceTests` 的 4 条 2PC 用例；
  保留 bitwise、ManualFuel、其余天体/物理测试。

### 14.2 判据（全绿）

- 16 舰 × 4 图 × 20 件台架：**copy/步 = 0.00 µs、commit/步 = 0.00 µs**；
  step **549.16 µs** vs pre-B **583.45 µs**（−34.3 µs）；状态哈希 **`CF9EF37B4BE65992…` 与 pre-B 逐位相同**。
- 全量 `dotnet test -c Release` **1533/1533**；`test-all` **12/12**（纯数学 1010 · 游戏 1533 · MJ 6271 · Python 27）；
  变异 **34/34**；确定性双构建同字节 **`5AB14E34…`**；架构/帧/后端锁 exit 0。
- 交付件 **`5AB14E34DE73C87A…`**（3,223,040 B），仓库 = 游戏目录，已部署 2026-11-02 13:15。

### 14.3 失败语义（已落地）

- 船步在区间提交后跑；异常 → `celestialShipStepFaulted=true`、`CelestialPhysicsErrors=[ShipStepFault]`、
  `Log.Error`、throw；之后 `AdvancePhysics` 早退（停推进，不带半更新状态继续跑）。
- `PublicationConflict` 只影响天体区间：船还没跑，失败就 break，下一 tick 重试；不需要船回滚。
- 动态天体创建/注销按边界语义：不参与船事务，下一区间生效。
- **未做**：进游戏冒烟 / 一键验收（需用户跑）。

### 14.4 回退

- `_backups/20261102-1250-pre-b-decouple-AB44494C/`：pre-B 的
  `SpaceGameComp.CelestialStep.cs` / `SpaceGameComp.Time.cs` / `SpaceGameComp.cs` + 2 个测试 + DLL `AB44494C…`；
  `b-version/` = B 版 3 个源码；`b-probe.log` / `preb-probe2.log`。
- `_backups/20261102-1305-pre-b-deadcode-cleanup/`：删除前的 2PC 资产 + 4 个测试 + DLL；
  `b-final-probe.log` / `test-all-final.log` / `mutation-final.log`。
- 回退 = 拷回 1250 的 3 个源码 + 1305 的 2PC 资产/测试，重建；DLL 回 `AB44494C…`；测试 1533→1549。

### 14.5 已知风险 / 待办

- `celestialShipStepFaulted` 不落盘；读档后清零，可能从半更新状态继续（fault 是 bug 路径，已登记）。
- `PublicationConflict` 仍是“Abort 天体区间”，未做命令排队；船不受影响（失败发生在船之前）。
- 游戏内冒烟 / 一键验收待跑。
- **当前性能计划**：`DesignNotes/RUSH-Performance-Optimization-Plan-202611021857.md`（本 §14 是 B 的落地记录；旧 `MultiPart-Optimization-Plan-20261018.md` 只管多 part）。
- **后端补完计划**：`DesignNotes/RUSH-Backend-Completion-Plan-202611021903.md`（多组抛级/径向安装 + 行星系进出/行星际/星际；用户已收回代码权限，仅计划）。

---

## English Translation

# Handoff 2026-11-01: Class Reorganization State (Batches 1–5d Complete, Batch 5e Pending)

> **This document = current state authority**, superseding the authority of `Handoff-20261031-Class-Reorg-Batch1.md` (retained as a batch-by-batch log).
> Design/criteria: `类重组方案-20261031.md` (§1–§19) · Mapping table `class-reorg-mapping-20261031.csv`
> · Prepared-copy analysis `预演副本-2PC-分析-20261031.md` · Authorization `后端变更授权-20261031-类重组.md`
> · Rollback point `_backups/20261031-1240-pre-class-reorg-9519D1FC/` (file-by-file SHA256 verified).

---

## 0. One-Line Status

Batches 1–5 **all complete** (1–5d landed and all green; Batch 5e §4.1–§4.3b landed + **2026-11-01 12:37 in-game acceptance passed**, user confirmed functionality normal).
**Presentation → engine references reduced to zero, architecture baseline file deleted (zero-tolerance gate).**
Deliverable **`5AB14E34DE73C87A…` (3,223,040 B, Release dual-build byte-identical)**, **deployed** (game directory = repo same hash, 2026-11-02 13:15; intermediate batch hashes in §8–§13); HEAD `03880b4`; **uncommitted**.

| Field | Value |
|---|---|
| Architecture baseline | **0 files / 0 occurrences** (`tools/architecture-baseline.json` deleted ⇒ zero-tolerance gate) |
| Small gate | Debug 0 error / **212 warning** (baseline 214 −2) · related subset all passed · arch/frame/backend-lock exit 0 |
| Full gate | **12/12 ALL GREEN**: pure math 1010 · game **1545** · MJ 6271 · Python 27 (re-run after §4.3b) |
| Mutation | **34/34** (re-run after §4.3b) |
| Determinism | Release dual-build byte-identical `B7C9673F…` |
| Acceptance | 2026-11-01 12:33–12:37 new package smoke test: user confirmed functionality normal; log **0 exceptions** (sole ERROR is another mod's duplicate packageId) · PFView 593 readout lines all green · transfer console tile map 37/37 |
| git | staged 715; unstaged 48 (DLL/csproj/tools + PFView/Orbital/Windows/API files modified this round + handoff docs); untracked 15 |

## 1. 30-Second Quickstart (Run These Four First)

```powershell
git log -1 --oneline; git status --short
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-architecture.ps1 -Fail    # 期望 exit 0（0/0，基线文件已删）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-frame-crossing.ps1        # 期望 passed
powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1 -Fail    # 期望 exit 0（授权件在位）
```

Full gate (local SDK is not on PATH, **must prepend in the same command**):

```powershell
$env:PATH='D:\PioneerFrameworkLite\.zcode\dotnet10;'+$env:PATH
powershell -NoProfile -ExecutionPolicy Bypass -File tools/test-all.ps1        # 12/12
powershell -NoProfile -ExecutionPolicy Bypass -File tools/MutationCheck.ps1   # 34/34，约 4 min
```

## 2. Current Structure

```
Source/PioneerFramework/
├─ PhysicsEngine/  146   Api(6) Math(5) Model(14) Parts(21) Systems(9) Propulsion(9)
│                        Trajectory(43) Guidance(11) Aero(4) Collision(3) Step(20) Derived(1)
├─ Gameplay/       165   Maps/Buildings/Launch/Landing/GroundAssembly/Combat/SpaceAI/Fleet
├─ World/          227   Celestial(117) Megastructures(60) RingWorld(39) Ephemeris(5) …
├─ Presentation/    90   PFView(73) Orbital(8) Windows(2) Visuals(3) …
├─ Debug/           54
├─ Platform/        15
└─ ThirdParty/     35
```

- **Sole entry outside shell** = `PhysicsEngine/Api/`: `SpacecraftSnapshot` / `PhysicsApi` / `PhysicsCommands` /
  `PhysicsQueries` / two payload contracts. Code outside the shell **must not** directly reference `SpaceEntityGroup` / `SpaceEntity` / `SpacePart` /
  `SpaceGameComp` / `ManeuverPlan` / `OrbitState` / `ThrustAxis` / `RadarAim` / `SpaceMapComp`, etc.
- **Concept types** (loose fields on `SpaceEntityGroup` consolidated into 4 fields):
  `PowerThermalState`(15) · `PropulsionSelection`(2) · `AttitudeRequest`(3) · `SensorSuite`(12).
  Original field positions kept **forwarding properties** (transitional, removed after Batch 5e). `IsStealth` remains a group field (ship-level fact, directly read by 19 files).
- **Host**: `SpaceGameComp.cs` 6251 lines + 5 partials (`Staging/Hover/Burn/Guidance/Persistence`)
  + `MapArchiveService` (static service, explicit host passing; state remains on host to keep prepared-copy contract unchanged).
- **Prepared copy**: retains two-phase commit (Prepare runs on copy → Publish writes back / Abort discards); conclusions and measurement plan in
  `预演副本-2PC-分析-20261031.md`. Concept fields use value types ⇒ copy needs no extra Clone.

## 3. Completed (Batches 1–5d)

| Batch | Content | Deliverable / Criteria |
|---|---|---|
| 1 | Directory reorg: 682 files → 6 layers; 4 projects 193 explicit links; tools paths synced | `D31C327E` (pure move **does** change bytes: compile order) |
| 2 | `PhysicsEngine/Api` snapshot surface + 7 tests | `E3219BE2` |
| 3a | `ThrustAxis` moved from `Gameplay/Maps/SpaceMapComp.cs` into engine | — |
| 3b | `PowerThermalState`: 15 fields → 1; copy/publish each 15 lines → 1 line | `BE9DBA68` |
| 3c | `PropulsionSelection`: 2 → 1; publish does not write back (one-way input push) | `998DFBAE` |
| 3d | `AttitudeRequest`: 3 → 1; `AttitudeAxis` moved alongside | `8C2CB9CF` |
| 3e | `SensorSuite`: 12 → 1; `RadarAim` promoted; added `ConceptStateCopySafetyTests` | `1B929D09` |
| 4a | `MapArchiveService` (6 methods); host 8284 → 8192 | `A5E80EFA` |
| 4b | `SpaceGameComp.Staging.cs` (422 lines); 8192 → 7793 | `880AFC82` |
| 4c–4f | `.Hover.cs`(635) `.Burn.cs`(339) `.Guidance.cs`(501) `.Persistence.cs`(146); 7793 → **6251** | `6328FCAA` |
| 5a | Architecture gate (ratchet) + `Piloting.cs` 4→0; baseline 131→127 | `264D8235` |
| 5b | `Feedback.cs` 1→0; frame gate incident (absolute frame forbidden in engine) | `AFEA226A` |
| 5c | `RadarSweep.cs` 4→0; snapshot adds `RadarScanning` | `9AB1E9CB` |
| 5d | `MapNavigation.cs` 2→0, `PilotCamera.cs` 1→0; `CopyLinkedMapIds` | `C9D5A2FA` |
| 5e-1 | **§4.1 Command surface**: `PhysicsCommands` adds `SeparateStage` / `DeployPayload` / `SetAutoStage` / `EnterRoomMap` (resolve by id + wrap host); added `PhysicsCommandsTests` 7 tests | `380EA116` (3,277,824 B) |
| 5e-2 | **§4.2 Query/snapshot surface**: `CopyNetworkOptions` / `CopyRoomParts` / `TryCollectTelemetry` / `TryGetLinkedMap` + 3 types in `QuerySnapshots.cs`; added `PhysicsQueriesTests` 8 tests | `B4364116` (3,282,944 B) |
| 5e-3 | **§4.3 PFView main window data fetch switched to id**: 13 PFView files 77 occurrences → 0; added `EntitySnapshot` + 3 role flags on `PartSnapshot` + `CopyEntities`/`TryCopyEntityParts` + `GroupVisibleAt`/`TryGetGroupExactPosition`/`TryGetMapRelief`; `SensorManager`/`ContactTargetService` added id overloads; debug entry moved to `Debug/PFViewDebugBridge`; architecture baseline 119→43 | `AF8E28FA` (3,281,920 B) |
| 5e-4 | **§4.3b Orbital/Windows windows**: 6 files 42 occurrences → 0; snapshot adds maneuver/rendezvous/transfer surface + `PlannedManeuverSnapshot`/`BurnQuote` + 7 queries + 13 commands; 4 windows switched to take id, `ManeuverPlanner.TryOpen(int)`; **architecture baseline hit zero and file deleted** | `B7C9673F` (3,287,040 B) |

Every batch ran: Debug 0 error / 214 warning, `test-all` 12/12, mutation 34/34, deterministic dual-build, arch/frame gates (from Batch 5 on).

## 4. Batch 5e Work Order (Complete: §4.1–§4.3b / Remaining: §4.4 In-Game Acceptance)

**Why it had to be done as a whole**: the two group objects `selected` (`SpaceEntityGroup`) and `source` (`ResolveOperationGroup()`) were shared by
`CanOperateGroup` / `ToggleManualSteering` / `TryOpenWeaponsFor` / `DrawNetworkSelectorButton` /
`ShowGroupMapMenu` / `TrySeparateStage`; `Inspector`'s room list also needed `SpaceMapGenerator.GenerateRoomMap(entity, part)`.
Migrating file-by-file would hit a wall at `Inspector` — so proceed in the order below, running the gate per group.

### 4.1 Command Surface (First, Zero UI Risk; Put in `PhysicsCommands`) — ✅ 2026-11-01 Complete (`380EA116`)

> Landed contract: the 4 commands only resolve "group id / partId → host object", delegating all semantics to existing host methods (`TrySeparateStage` /
> `TryDeployPayload` / `SetAutoStage` / `SpaceMapGenerator.GenerateRoomMap` + `EnterPocketMap`),
> **zero new physics semantics** (authorization §2 "out of scope: physics formulas / timebase / state commit" untouched).
> `reason` contract: missing group = `group-not-found`; no engine = `no-engine`; part not found = `bay-part-not-found`;
> others (`single-stage` / `multi-entity` / `no-payload-design-id` …) **passed through verbatim from host**.
> Criteria: `PhysicsCommandsTests` 7 tests (unknown group / part resolution success & failure / toggle applied to plan / non-room part does not enter map);
> subset 31/31; Debug 214 warning; deterministic `380EA116…`; deliverable same hash; architecture 119 unchanged.

| Command | Implementation Notes |
|---|---|
| `SeparateStage(int groupId, out int newGroupId, out string reason)` | Wraps `host.TrySeparateStage(group, out reason)` |
| `DeployPayload(int groupId, int partId, out int newGroupId, out string reason)` | Resolves bay part by partId first, then wraps `TryDeployPayload` |
| `SetAutoStage(int groupId, bool enabled)` | Wraps `host.SetAutoStage(group, enabled)` |
| `EnterRoomMap(int groupId, int partId)` | Resolves entity/part → `SpaceMapGenerator.GenerateRoomMap` + `EnterPocketMap` |

> `ToggleManualSteering` only uses `g.GroupId` + `CanOperateGroup`, so changing it to id suffices without adding a command.

### 4.2 Query / Snapshot Surface — ✅ 2026-11-01 Complete (`B4364116`)

> Landed contract: 3 aggregate queries + 1 map query in `PhysicsQueries`, types in `PhysicsEngine/Api/QuerySnapshots.cs`.
> · `CopyNetworkOptions`: includes only `ṁ>0`, dedupes same propellant (first seen wins), `AvailableKg` = existing mass in that network (double);
> · `CopyRoomParts`: includes only undestroyed `IsRoomModulePart`; `RoomLabel` may be null (UI handles fallback text);
> · `TryCollectTelemetry`: data identical item-for-item to old `PFViewFleetTelemetry` (member sort / min HP basis / map loaded /
>   damaged buildings / Δv / endurance), allocates a new copy each call (UI refresh rate, not inside physics step); weapons still go through `CombatManager` at caller;
> · `TryGetLinkedMap`: delivers `CanOperateGroup(int)` for §4.3, basis = `group.GetLinkedMapComp()?.map`.
> **Did not add `HasMap` / `MapCount` to snapshot**: `Context` only reads `GetLinkedMapComp` (→ `TryGetLinkedMap`), map count already has
> `CopyLinkedMapIds` ⇒ avoid adding fields or per-frame snapshot work, preventing extra per-frame cost.
> Criteria: `PhysicsQueriesTests` 8 tests; full `test-all` 12/12 (game **1545**); deterministic `B4364116…`.

| Query | Content |
|---|---|
| `CopyNetworkOptions(int, List<NetworkOptionSnapshot>)` | `DefName / Label / IsRcs / Ve / MassFlow / AvailableKg` |
| `CopyRoomParts(int, List<RoomPartSnapshot>)` | `PartId / EntityId / RoomLabel` |
| `TryCollectTelemetry(int, out TelemetrySnapshot)` | Part health (min hp / destroyed), maps (loaded/archived), Δv/endurance |
| `TryGetLinkedMap(int, out Map)` (for §4.3) | Group's primary map (cockpit access criterion) |

> Weapons still go through `CombatManager` (not a gate-flagged engine type); `FleetTelemetry` only needs to drop `SpaceGameComp`/`SpaceEntity`/`SpacePart`.

### 4.3 Main Window Fetch Switched to id + Snapshot — ✅ 2026-11-01 Complete (PFView 13 files 77 occurrences → 0; `AF8E28FA`)

> Landed contract:
> · Added `EntitySnapshot` (entity-level: map/pose/offset/part count/`PartSetVersion`) + `PartSnapshot` **part roles**
>   (`IsEngine` / `IsPayloadBay` / `HasControlCore`, for rocket shell mesh); `CopyEntities` / `TryCopyEntityParts`;
> · Added queries `GroupVisibleAt` (spawn fade-in) / `TryGetGroupExactPosition` (**firing baseline**, uninterpolated) /
>   `TryGetMapRelief` (map + per-cell classification + version; map fetch uses `FindPocketMap`, same basis as old `GetEntityMap`);
> · `SensorManager.PlayerCanSee(int)` / `TryGetKnownState(int,int,...)`, `ContactTargetService.TryResolve/TryFire` id overloads
>   (mount-point resolution pushed down, old entries kept verbatim);
> · Window side all goes through `PhysicsApi`/`PhysicsQueries`/`PhysicsCommands`: network select/auto-stage/separate stage/enter room map = commands;
>   debug entries (teleport/set speed/spawn formation/pre-generate room map) moved to `Debug/PFViewDebugBridge` (engine-side impl, PFView calls by id only);
> · Deleted 3 uncalled private helpers (`IsIntelContact` / `ContactBodyMatches` / `EntityCountOf`) and `groupListBuf` — dead code, retrievable from git history.
> **Remaining**: none (last 1 occurrence in `Fleet.cs` removed with §4.3b's `ManeuverQueueWindow(int)` / `ManeuverPlanner.TryOpen(int)`).
> Criteria: Debug 0 error / 213 warning (baseline −1); PFView/API subset **389/389** (incl. 8 structural guards re-pinned to new shape,
> same semantics: visibility before true-pose read, explicit source before host dispatch, instruments do not read `selectedGroupId`); full `test-all` 12/12 (game 1545);
> mutation 34/34; deterministic/deliverable `AF8E28FA…`; architecture baseline 119 → **43**.

- `selected` (local group object) → `selectedGroupId` + per-frame snapshot; `ResolveOperationGroup()` → `ResolveOperationGroupId()`;
- `CanOperateGroup(SpaceEntityGroup?)` → `CanOperateGroup(int)` (snapshot + `PhysicsQueries.TryGetLinkedMap`, added in §4.2);
- Helper signatures changed to id: `ToggleManualSteering` / `TryOpenWeaponsFor` / `DrawNetworkSelectorButton` / `ShowGroupMapMenu` / `DrawOperationPanel`;
- Related files: `Context` / `GUI` / `Layout` / `Scene` / `Objects` / `FleetTelemetry` / `Camera` / `FollowCamera` / `Atmosphere` / `Render`.

### 4.3b Orbital / Windows Windows — ✅ 2026-11-01 Complete (42 occurrences → 0; `B7C9673F`)

> Landed contract:
> · Windows switched to take **group id**: `ManeuverQueueWindow(int)` / `Window_PlanEditor(int)` / `Window_Rendezvous(int)` /
>   `Window_LandingTarget(int)`; `ManeuverPlanner.TryOpen(int)` static entry (does not open empty window if group missing);
> · Added snapshot/queries: `SpacecraftSnapshot` gains maneuver/rendezvous/transfer surface (queue count, burn progress, rendezvous target/tolerance, current network,
>   `MaxAngularRate`, hover tier, transfer progress/error, debug infinite fuel); `PlannedManeuverSnapshot` + `CopyPlannedManeuvers`;
>   `BurnQuote` + `TryBuildBurnQuote` (dry mass/network-selection basis moved inside engine); `TryToOrbitView`, `TryGetRendezvousProbe`,
>   `TryQuoteLanding`, `CopyEnduranceNetworks`, `CanHover`, `ResolvePlayerGroupIdForMap`;
> · Added commands: `EmergencyStopBurn` / `CancelManeuversFrom` / `ClearManeuvers` / `ClearRendezvousGuidance` /
>   `EngageRendezvous` / `QueuePlan` / `SetCurrentNetwork` / `BeginLandingPrepare` / `LandAtTile` /
>   `SetHover` / `SwitchHoverTier` / `StopAnalyticTransfer` / `StartAnalyticTransfer`;
> · Equivalence verified line-by-line against old windows: maneuver entry network label/`useNetworks` semantics, burn quote fallback network and "no network" branch,
>   transfer start endpoints and co-rotation speed, hover pre-check rejection reason, Gizmo "player ship owner" check (map fetch prefers `GetMapComponent` + `FindPocketMap` fallback).
> Criteria: Debug 0 error / **212 warning** (baseline −2); full `test-all` 12/12 (game 1545); mutation 34/34;
> deterministic/deliverable `B7C9673F…`; **architecture 0/0, baseline file deleted**.
> Structural guard: `CelestialSurfaceConsumerTests.AnalyticHoverAndTransferWindowFollowTheSameProviderPose` updated to construct inputs from snapshot (same semantics).

| File | Occurrences | Handling |
|---|---|---|
| `Orbital/ManeuverQueueWindow.cs` | 10 | id + snapshot + queue/maneuver commands |
| `Orbital/Window_Rendezvous.cs` | 8 | id + `CopySpacecrafts` filter + `TryGetRendezvousProbe` + engage/clear commands |
| `Windows/Window_Transfer.cs` | 15 | id + snapshot geometry + endurance query + hover/transfer commands |
| `Windows/Window_LandingTarget.cs` | 5 | id + `TryQuoteLanding` + landing prep/land commands |
| `Orbital/Window_PlanEditor.cs` | 4 | id + `TryToOrbitView`/`TryBuildBurnQuote`/`QueuePlan` |
| `PFView/MainTabWindow_PFView.Fleet.cs` | 1 | Hit zero after `ManeuverPlanner.TryOpen(int)` |

### 4.4 Wrap-Up — 2/3 Complete (2026-11-01; Remaining: In-Game Acceptance)

1. ✅ `tools/architecture-baseline.json` lowered to **0** and **file deleted** ⇒ zero-tolerance gate (`-Fail` exit 0, currently 0/0);
2. ✅ Full `test-all` **12/12** (game 1545) · mutation **34/34** · deterministic dual-build byte-identical `B7C9673F…`, deliverable same hash;
3. ✅ **In-game acceptance** (2026-11-01 12:37, user confirmed "functionality normal"): new package log 12:33:13–12:37:42 / 106,348 lines,
   **0 exceptions**, sole ERROR = another mod's duplicate packageId, **no log truncation**; PFView **593 lines** diagnostic readouts all green
   (rotation 296 lines `差 0.00 km ✓`, atmosphere 73, jitter 52, frame 31, skinning 5; map relief 60×60 normal, Toon shader loaded);
   transfer console tile map **37/37 textures** (25 km/tile); `[交会·批量20]` 20/20 pairs, guidance 2–20 ms.
   **Not triggered in this session, can cover in next smoke test**: staging (`[抛级]` 0 lines), analytic transfer start/stop (`[搬运]` 0 lines), landing,
   and button actions inside rendezvous/maneuver queue windows (windows themselves have no log signature).

**Post-wrap-up cleanup candidate (non-acceptance item, separate work)**: forwarding properties on `SpaceEntityGroup` concept fields mentioned in §2 (3b/3c/3d/3e
transitional, planned "removed after Batch 5e") are now due — grep all consumers first (including `Debug/` and engine internals), follow "archive dead code before deleting".
✅ **2026-11-02 Batch 6 complete**: only 12 private accessors on `SensorSuite` remained (single file, ~65 usages), see §10.

## 5. Criteria Baseline (Carried Through to Wrap-Up)

- Debug build **0 error / 212 warning** (§4.3b baseline; 2 of the original 214 disappeared with deleted dead code, **must not add new ones**).
- `test-all` 12/12: pure math 1010 · game **1546** (1530 before §4.1, §4.1 +7, §4.2 +8; Batch 6 +1 regression test) · MJ 6271 · Python 27.
- Mutation 34/34 (`tools/MutationCheck.ps1`; do not force-kill processes).
- Determinism: `tools/verify-deterministic.ps1` byte-identical; deliverable `1.7/Assemblies/PioneerFrameworkLite.dll` same hash.
- Architecture gate `-Fail` exit 0 — **zero tolerance** (baseline file deleted, any new Presentation→engine reference turns red immediately); frame gate passed; backend-lock gate exit 0.

## 6. Pitfalls and Red Lines (All Encountered)

1. **Absolute frame is display-only**: forbidden in `PhysicsEngine/Api`; engine provides system-frame position only, absolute frame assembled in presentation layer
   (lesson `Lmz0g30pa`; `check-frame-crossing` fails red).
2. **Changing public signatures without updating tests** ⇒ test project compile failure, `test-all` step 3 fails red in **3.5 s** (not a behavioral regression);
   run `dotnet build Source/PioneerFramework.Tests/...` first before `--no-build` (lesson `Lo9u18kxb`).
3. **`--no-build` can run stale test DLL left over from mutation checks** ⇒ false red (`PartRepairTests` incident);
   ensure the test project was just rebuilt before running full gate.
4. **Timing test** `LadderPlanCostTests.PlanCost_Intercept_DiagnosticsOnOff` is sensitive to machine load (red in full run, 3/3 green standalone);
   **do not alter tolerance**; whether to move out of gate into a bench awaits user decision.
5. `SpaceEntityGroup.cs` disappeared from the workspace **twice** (git index still intact); restore with: `git checkout-index -f -- <path>`.
   If encountered again, check filesystem/sync tools first; do not panic and rewrite.
6. **Encoding**: `.ps1` containing Chinese must be UTF-8 **BOM**; do not put Chinese literals inline in `pwsh -Command` (mojibake/parse errors) (lesson `Lutk4qt0j`).
7. **Backend lock still active**: `PhysicsEngine/**`, `Gameplay/{Combat,Launch,Landing,GroundAssembly}/**`,
   `World/Celestial/Adapters/Physics/**`, `1.7/Assemblies/**`. Authorization is in place; changes still require evidence/criteria/rollback.
8. **Archive, do not delete**; dead code goes to `Source/Deprecated/`.
9. ~~**Observation (undecided, do not opportunistically change)**~~ → **✅ 2026-11-02 Batch 6 decided & fixed**: `HasMap` is an **entity-level** fact; moved check
   **before** `maps.Add` per entity (subsequent entities sharing the same map are no longer skipped; building counts still deduplicated per map). Regression test
   `PhysicsQueriesTests.TryCollectTelemetry_SharedMap_MaplessFirstEntityDoesNotHideLaterMap` (red before fix, green after fix).
10. **Structural guard tests assert on source/IL shape** (`PFViewUiIntegrationTests` / `PFViewThirdPersonTests` read IL member refs,
    `CelestialSurfaceConsumerTests` reflects private window methods): changing signatures/fetch surface turns these red — **only re-pin the same semantics to the new shape**
    (visibility before true pose, explicit source before host dispatch, instruments do not read `selectedGroupId`, window geometry from snapshot); never delete assertions or relax criteria.
    §4.3 re-pinned 8 tests, §4.3b re-pinned 1 test.

## 7. Rollback

| Scope | Procedure |
|---|---|
| Source | Overwrite repo from `_backups/20261031-1240-pre-class-reorg-9519D1FC/Source/`; or `git restore --source=HEAD --staged --worktree` + remove untracked new dirs |
| Deliverable | Copy `1.7/Assemblies/PioneerFrameworkLite.dll` from snapshot back to repo → `Deploy-LiteToGame.ps1 -Version 1.7` |
| Single batch | Each batch has its own hash; roll back to corresponding commit/snapshot per §3 table |
| Architecture baseline | `tools/architecture-baseline.json` deleted (zero tolerance); to revert to ratchet mode, restore from `_backups/` or git history then `check-architecture.ps1 -Update` |

## 8. Process Log

Batch-by-batch log (§3a–§3n) is in `Handoff-20261031-Class-Reorg-Batch1.md`; design criteria in `类重组方案-20261031.md` (§1–§19).
Conclusion on whether prepared copies are "necessary": **keep 2PC, quantify copy volume first** (`预演副本-2PC-分析-20261031.md`).

**§4.1 log (2026-11-01)**: `PhysicsCommands` +87 lines (4 commands), added `PhysicsCommandsTests` 7 tests (unstaged/untracked);
Debug 0 error / 214 warning; full `test-all` **12/12** (game 1530→**1537**); mutation **34/34**; deterministic `380EA116…`;
deliverable same hash (decompile confirmed all 4 commands in DLL, tokens 06000749/4A/4B/4C). **Not deployed** (game directory still `9519D1FC…`).

**§4.2 log (2026-11-01)**: added `PhysicsEngine/Api/QuerySnapshots.cs` (3 types) + 4 `PhysicsQueries` queries,
`PhysicsQueriesTests` 8 tests; Debug 214 warning; `test-all` 12/12 (game **1545**); mutation **34/34**;
deterministic/deliverable `B4364116…` (3,282,944 B). **Not deployed**.

**§4.3 log (2026-11-01)**: PFView main window 13 files **77 occurrences → 0** (`Fleet.cs` kept 1 for §4.3b);
added `EntitySnapshot` + 3 role flags on `PartSnapshot`, `CopyEntities`/`TryCopyEntityParts`, `GroupVisibleAt`/
`TryGetGroupExactPosition`/`TryGetMapRelief`, 2 id overloads each on `SensorManager`/`ContactTargetService`;
debug entries moved to `Debug/PFViewDebugBridge.cs` (teleport/set speed/spawn formation/pre-generate room map); deleted 3 uncalled private helpers;
re-pinned 8 structural guard tests to new shape (same semantics). Debug **0 error / 213 warning**; PFView/API subset **389/389**;
`test-all` 12/12 (game 1545); mutation **34/34**; deterministic/deliverable `AF8E28FA…` (3,281,920 B); architecture baseline **119 → 43**.

**§4.3b log (2026-11-01)**: Orbital/Windows 6 files **42 occurrences → 0**; `SpacecraftSnapshot` gained maneuver/rendezvous/transfer surface,
added `PlannedManeuverSnapshot`/`CopyPlannedManeuvers`/`BurnQuote`/`TryBuildBurnQuote`/`TryToOrbitView`/
`TryGetRendezvousProbe`/`TryQuoteLanding`/`CopyEnduranceNetworks`/`CanHover`/`ResolvePlayerGroupIdForMap`,
plus 13 maneuver/rendezvous/landing/hover/transfer commands; 4 windows switched to take id, `ManeuverPlanner.TryOpen(int)`;
`CelestialSurfaceConsumerTests` window geometry test updated to construct inputs from snapshot (same semantics).
Debug **0 error / 212 warning**; `test-all` 12/12 (game 1545); mutation **34/34**; deterministic/deliverable
`B7C9673F…` (3,287,040 B); **architecture 0/0, `tools/architecture-baseline.json` deleted (zero tolerance)**.
**Not deployed**. Next step = §4.4 item 3: in-game acceptance (7 PFView items + 4 newly migrated windows).

**2026-11-01 12:32 deploy**: `Deploy-LiteToGame.ps1 -Version 1.7` succeeded; game directory DLL = repo `B7C9673F…` (3,287,040 B),
replacing old package `9519D1FC…` (10-31 build). The smoke log from 12:23–12:27 the same day was from the **old package** (see readings below); new-package acceptance starts next launch.

**Old-package smoke log readings (2026-11-01 12:23:53–12:27:00, Player.log 10.9 MB / 138,623 lines)**:
· Real ERROR 1 (`cof.moretorture` duplicate packageId, other mod) · exceptions 0 · Verse warnings 19 (28 translations,
  5 other mods missing downloadUrl, 9 PF type StaticCtor, 2 `[Maneuver] 带角度点火`, 1 log limit) ·
  Waylith shutdown NativeAllocation warnings 312 · Vulkan warning 1; **no `[PFView·…]` readout lines**;
· Physics side normal: ladder warmup Hohmann 0.27 ms / Phasing 2.57–4.95 ms; `[交会·批量20]` 20/20 pairs, G2–G40 planned,
  whole rendezvous guidance 21.8 ms (t=277); 12:25:04–05 G18/G20 circularized, G22 Hohmann;
· **Log truncated at 12:26:36**: `Reached max messages limit` — preceded by DevMode `[燃烧·对账]` (40 lines/step,
  each accompanied by 11 Waylith stack lines) + `[燃烧·诊断]`. Same existed in old package; next smoke test, avoid burning 40 groups simultaneously in DevMode if reading the second half.

**New-package acceptance log readings (2026-11-01 12:33:13–12:37:42, Player.log 8.8 MB / 106,348 lines)**:
· ERROR 1 (same as above, other mod) · exceptions **0** · Verse warnings 17 (all pre-existing/other mods: 28 translations, other mods missing
  downloadUrl, PF type StaticCtor, 1 `[Maneuver] G13 带角度点火 7.3°`) · **no log truncation** (`[燃烧` 6746 lines but under limit);
· PFView **593 lines** with zero WARN/ERROR: rotation 296 (all `差 0.00 km ✓`), atmosphere 73, settlements 62, jitter 52, lighting 31,
  frame 31, base sphere 12, star perf probe 11, skinning 5; `[PFView] 地图浮雕 Map=1 60×60 结构梁 3600 格`, `Toon shader loaded`;
· `[控制台] 地块图：37 格（有贴图 37）｜高度 500 km｜每格≈25 km` ×2 — **§4.3b-migrated transfer console** renders normally on new package;
· `[交会·批量20]` 20/20 pairs; `[交会引导·耗时]` 2–20 ms; `[Maneuver]` 122 lines (normal execution log).

## 9. Backend Performance Optimization (Bench-First) — Piece 1: Planning-Chain Pure-Core Memory Reuse (2026-11-01)

- **Authorization**: user explicitly granted on 2026-11-01 14:1x "我给予你后端授权，【FULLSPEEDFORWARD】"; scope = planning-chain pure core
  (`RendezvousCore` / `OrbitMath` / `Gooding` / `TransferGeometry` / `TwoImpulseTransfer` /
  `ChangeOrbitalElement` / `RendezvousGuidanceCore` / `RendezvousGoal` / `ManeuverRegime`) + added `Platform/Threading/ParallelOps.MinIndex(values,count)` overload for length-bounded reduction; bench project `PioneerFramework.Bench` synced.
- **Backup**: `_backups/20261101-1407-pre-backend-perf-B7C9673F/` (2005 files / 94.3 MB, full SHA256 verified 0 diffs).
- **Changes**:
  · `RendezvousCore.PlanRecovery`: 6 Lists + 6 ToArrays + 3 work arrays → **thread-isolated Scratch reuse**
    (planning prefetch calls from multiple threads ⇒ `[ThreadStatic]`; same-thread reentrancy falls back to one-shot allocation so outer buffer is never corrupted);
  · Within same function, waiting-point pos/vel changed from **two Shepperd propagations** to **one** `OrbitView.Propagate`;
  · `ParallelOps.MinIndex(double[], int count)` length-bounded overload (reduces only first `count` items of reused array; semantics **verbatim identical** to original).
- **Bench A/B** (Release, same-round interleaved best-of, fixed-input bitwise probe):
  · `PlanRecovery` 240/227 → **155–169 µs (≈1.46×)**; allocations **163,405 → 2,268 B/call (−98.6%)**;
  · Single propagation 317 ns vs double 636 ns (2.0×, already applied inside PlanRecovery);
  · **`planningProbeHash = -4015677393109078714` bitwise identical before and after**
    (swapped backup file back + `-t:Rebuild` forced rebuild to rule out incremental-build false control).
- **Gate**: main project Debug 0 error; pure tests RendezvousCore/ParallelOps **11/11**; full `test-all` **12/12**
  (pure math 1010 / game 1545 / MJ 6271 / Python 27; 212 warning); deterministic dual-build byte-identical;
  deliverable **`AEDABD5EB1A0FFF2…` (3,288,064 B)**. **Deployed** (game directory same hash).
- **Rollback**: overwrite two files from `_backups/20261101-1407-pre-backend-perf-B7C9673F` + revert bench; single-piece rollbackable.
- **Next candidates (untouched)**: `ChangeOrbitalElement` 10.8 KB/call, `TwoImpulseTransfer` 3.8 KB/call;
  other paired-propagation sites (`ManeuverPlanner` / `HohmannCore` / `SpaceGameComp` / `AiOrbitPlanningJob`) need expanded authorization.

**Debug menu button numbering (2026-11-01 user request)**: under `[PFL Test]` → `00 验收`, numbered:
【01】一键验收 · 【02】中止验收（立即打印结论与计数）· 【03】机制在册自检 · 【04】tick 级日志（勾选）·
【05】物理步耗时·打印并清零 · 【06】规模验收·N 扫描 · 【07】性能优化验收探针（勾选）· 【08】一键测试（全覆盖）.
Deliverable **`6CF6A0BE…` (3,288,064 B, label change only) deployed**.

**Acceptance log readings (2026-11-01 14:33:50–14:36:30, new package `AEDABD5E`, 22.4 MB / 281,258 lines)**:
- Ran one-click acceptance twice (14:35:44 / 14:36:25); first run **hit max messages truncation at 14:35:59** (only 2/8 phases),
  no final verdict block in log; only phase 1 `PASS: ⑮ 弹群命中…`.
- Real ERROR 1 (other mod duplicate packageId); **[机制自检] A-3 ×2/run = stale assertion** (Defs already use
  `PioneerFramework.Celestial.CelestialSurfaceLayer`, self-check still compares `PF_CelestialSurfaceLayer`).
- **[性能探针][不一致] ×38, two categories, both pre-existing 2PC structure (not introduced by this optimization)**:
  ① `physicsResultsScratch` is in the 2PC input contract (`CelestialShipInputCopy.g.cs:27`) ⇒ after copy grows, next step overwrites it with live old array ⇒ repeated resizing;
  ② `CopyForCelestialStep` resets `cachedPropulsionAggregator`/`cachedMapPropulsionAggregator` to null every step ⇒ rebuilt even when version unchanged (G32).
- Probes/shadows all on during acceptance ⇒ step clock readings (149→200→348 µs/step) **cannot be used as optimization gain metrics**; `[交会引导·耗时]` only 1 entry at 2.0 ms.

**Second acceptance run (2026-11-01 14:45:20–14:46:13, new package `6CF6A0BE`, player pressed 【02】 to abort) = full verdict block**:
- Overall verdict **FAIL**: 3 invariant items (① aggregator rebuilt with no change **235**, ② scratch identity changed every step **644**, ③ probe fallback **879**)
  + 2 value criteria (A-3 ×2); coverage 1/8 (aborted at phase 2; uncovered ≠ fail);
- ㉖ step clock 54 steps avg **214.2 µs/step**, slowest 529.6 µs (probes full on, not usable as gain metric); gravity section 0.6 µs/step,
  analytic source table 0.44 µs, prefetch 1.64 µs; ⑤ component cache hit 585,423 / real lookup 9; ㉕ entity registry leak 0; ㉑ gravity field shadow 121/0.

**2PC / A-3 fix (2026-11-01 15:0x, authorized by user "好，我们继续")**:
- A-3 self-check assertion updated to authoritative type `PioneerFramework.Celestial.CelestialSurfaceLayer` (`PF_CelestialSurfaceLayer` is already a base class);
- **scratch**: `prepared.physicsResultsScratch` restores the copy's **own array** after input copy (pure buffer, each host preserves identity;
  fixes "reallocated despite sufficient capacity" 644 times / 54 steps; contents refilled every step by `UpdateAllMovements`, no cross-step semantics);
- **aggregator**: prepared copy's **own** `cachedPropulsionAggregator`/`cachedMapPropulsionAggregator` kept alive across steps
  (first clone still nulls; `SourceStamp` change rebuilds normally).
- Gate: full `test-all` **12/12** (1010/1545/6271/27, 212 warning); deterministic dual-build byte-identical;
  deliverable **`AB69F639…` (3,288,064 B) deployed**.
- Pending verification: press 【01】→【02】 again; expected ①② hit zero, A-3 passes. **If `① aggregator shadow mismatch > 0` ⇒ revert aggregator keep-alive**
  (keep only scratch + A-3), because that would mean the kept-alive cache referenced stale copy parts/maps.

**【09】 2PC Dedicated Self-Test (2026-11-01, user: "专门做一个测试按钮")**:
- `PerfAcceptanceRunner.RunFocusedSelfTest(phaseIndex=1, maxTicks=180)`: runs only phase 2 (merged-state aggregator),
  **auto-prints verdict and cleans up after 3 seconds**; clears residual test groups from prior run using "session baseline" before starting; auto-restores phase toggles/battery switch after completion.
- Menu `00 验收` adds **【09】2PC 专项自检（单阶段·自动清场·自动判定）**; no manual abort needed.
- Deliverable **`9E603D1B…` (3,289,600 B) deployed**; `test-all` 12/12.
- Prerequisite: **reload save / restart first** — session baseline is established on first invocation; already-residual test groups from this session enter the baseline and cannot be cleaned.
- **First run reading (15:44:50)**: FAIL, `① no-change aggregator rebuild 13 times`, fallback 13; `② scratch checks=14 / identity changes 0`;
  coverage 1/1. **Root cause was not copy cache**: `PublishCelestialStep` per contract clears **live** cache (`cachedPropulsionAggregator=null`
  + stamp=MinValue), while probe misjudged the next live query rebuild as "reuse failure"; copy cache `reused=1` is a separate matter.
- **Fix (2026-11-01 15:5x)**: added `SpaceEntityGroup.IsPreparedCopy`; `PerfProbe.AggRebuild` records live rebuilds as
  `AggRebuiltPublished` (**expected by contract, not a defect**); only **prepared copy** "rebuilt with unchanged input" records `AggRebuiltNoChange`;
  publish path restored original clear (field-coverage contract test passed); verdict line also reports "live post-publish rebuild N times = contract expected".
- Gate: full `test-all` **12/12**; deliverable **`870CE31A…` (3,289,600 B) deployed**.
- Re-running 【09】 expects: hard metrics 0, coverage 1/1 ⇒ PASS; `reused` may remain small (copy cache keep-alive only covers "copy queries itself" path),
  but is no longer misreported as a defect.

**【09】 PASS (2026-11-01 15:56:49, `870CE31A`)**:
- `PASS: ① 合并态弹群（N=8）群级燃烧走聚合器缓存 reused+1`;
- Hard metrics **all 0**; coverage **1/1**; **overall verdict PASS**;
- `① reused=1 / rebuilt=1` (plus "live post-publish rebuild 14 times = contract expected" counted separately); `② scratch checks=15 / identity changes=0`;
- Session had only 3 ERROR lines (other mod duplicate packageId + 2 stack frames), `maxmsg=0`, **WorldCameraDriver NRE=0** (gone after restart).
- Conclusion: **both 2PC aggregator/scratch probe red flags resolved**; 【09】 single-button self-test is usable (no manual abort needed).
- Next (optional): run a normal scenario in a clean session (e.g. `交会批量20`) and read `[交会引导·耗时]`/`[步耗时]` to verify in-game manifestation of bench 1.46×;
  or continue piece 2 bench optimization (`ChangeOrbitalElement` 10.8 KB/call, `TwoImpulseTransfer` 3.8 KB/call).

**Piece 2 (Planning-Chain CPU): `TwoImpulseTransfer` dt Propagation Cache (2026-11-01 16:0x)**:
- `LambertFunctionCached`: first Shepperd propagation in objective only depends on `x[0]=dt`; sweeping `tt`/`offset` axes keeps `dt` unchanged
  ⇒ thread-local memoization saves one propagation. `epoch` increments per `Maneuver` (prevents cross-search/args leakage), `[ThreadStatic]` isolates parallel seeds;
  also keeps `UseBurnCache` diagnostic switch for same-round bench A/B.
- Bench (Release, same-round interleaved best-of, 3 rounds): cache on **207.16 / 207.34 / 207.22 µs** vs off **222.14 / 236.52 / 220.92 µs**
  ⇒ **6–12% faster**; median not used as criterion due to laptop jitter (30–60% spread); **`planningProbeHash` bitwise unchanged**.
- Not done: `ChangeOrbitalElement` 10.9 KB/call (mostly from `Parallel.For` partitioning, not worthwhile); other candidates left in ledger.
- Gate: full `test-all` **12/12**; deliverable **`E2ACDA48…` (3,290,624 B) deployed**.

**2PC Structural Cost Quantification (2026-11-01 18:2x, measure only)**:
- `PerfProbe` added two clocks `2PC拷贝/2PC提交` (`CopyForCelestialStep` / `ShipPart.Commit`),
  and reused existing `ExtraClock` to fold **cognition layer / collision·combat / AVM** into the `[步耗时]` line;
- `[步耗时]` now prints directly: `2PC拷贝=X µs/步 占整步=Y%｜2PC提交=…｜消费者：认知层/碰撞·战斗/AVM`;
- Decision rule: copy share ≥15% ⇒ split hot/cold fields; consumers dominate ⇒ budget/throttle consumers first; both small ⇒ stop on 2PC.
- Gate 12/12; deliverable **`7ACF02D7…` (3,291,136 B) deployed**.

**P0-1 (2PC Table Shrink, 2026-11-01 18:4x)**:
- Removed **28 pure diagnostic/logging fields** from `CopyCelestialInputFieldsTo` / `PublishCelestialStep`:
  `burnDbg*`/`burnDiag*`/`burnHeadStepsLogged`/`hoverLog*`/`transferMidLogged`/`transferArriveLogged`/
  `hoverShortfallLogged`/`intakeFlameoutLogged`/`envelopeRoutedOffLogged`/`appliedDvAudit`/`burnStepAuditCount`/
  `impulseProbeSteps`/DEBUG query counts; `CelestialInputFieldSchema` **keeps all field names** (it is the "every field has a policy" manifest,
  not the copy list; removing them breaks `CelestialShipStepBufferTests`).
- Contract: `CelestialShipFieldCoverageTests` + `CelestialShipStepBufferTests` **13/13**; full `test-all` **12/12**.
- Expected: `2PC拷贝` median 99.5 µs → ~87 µs (223→195 fields, −12.6% copy, ~−3–4% whole step); waiting for one `交会批量20` reading.
- Rollback: `_backups/20261101-1900-pre-p01-copy-shrink` (2 original files) → rebuild Release → DLL back to `7ACF02D7…`.
- Deliverable **`584F3132…` (3,290,624 B) deployed**.

**Bench Wrap-Up (2026-11-01 19:0x, 3 full bench rounds)**:
- **`planningProbeHash = -4015677393109078714` identical across all 3 rounds** (before/after consistent); checksum non-zero each round;
- Thermal-throttling evidence on this machine: 4M sqrt calibration **10.2 → 13.8 → 14.7 ms** (rounds 2–3 slower 35–44%) ⇒ trust only same-round A/B and ratios; use round 1 for absolutes;
- Round 1: `PlanRecovery` **156.2 µs / 2,273 B** (pre-opt 227.4 µs / 163,405 B ⇒ **1.46× / −98.6%**);
  `TwoImpulse` 242.7 µs / 3,798 B, dt cache A/B **207.7 vs 218.6 µs** (rounds 2–3: 268.5/290.3, 272.4/292.4 ⇒ **5–8%**);
  `ChangeApoapsis` 31.3 µs / 9.4 KB; single propagation 316 ns vs double 633 ns; `GetOrbitPoints(60)` 882 ns / 1,496 B;
  Gooding 300 ns, Izzo 169 ns; allocation profile matches post-opt with no regressions.
- Conclusion: bench line closed; next step is the in-game collision pair loop (`[碰撞链成本]` pair loop ≈350 µs/step, 86% of collision chain).

**Collision Pair-Loop Accounting (2026-11-01 19:2x, count only)**:
- Added 3 counters to `CombatGrid.EnumerateShipPairs`: **raw cell pairs** (sum of C(n,2) per cell) / **pair tests** (per-pair filter calls) /
  **emitted** (yielded after filtering); printed on `[碰撞链成本]` line, reset at end of window.
- Interpretation: raw pairs or pair tests ≫ emitted ⇒ enumeration layer (cell registration/SAP/dedupe); all three close ⇒ pair body (cache/sphere/sweep/narrowphase).
- Deliverable **`90A3D35D…` (3,291,136 B) deployed**; waiting for one `交会批量20` reading.

**Enumeration Sub-Timing (2026-11-01 19:4x, measure only)**:
- Added `枚举` sub-segment (time spent in `EnumerateShipPairs` iterating cells/SAP/filtering, excluding yielded pair body),
  and added `格=总/≥2艘/船-格条目` to `[碰撞链成本]`; previous round proved pair body (cache 0.7 / sphere 0.0 / sweep 0.2 µs)
  and candidates (≈emitted) are small, so this slice tests whether 394 µs/step is all in enumeration.
- Interpretation: `枚举` ≈ `配对循环` ⇒ change enumeration (only visit ≥2-ship cells, keep deterministic order); otherwise inspect paths outside pair body.
- Deliverable **`B61D887C…` (3,291,648 B) deployed**; waiting for one `交会批量20` reading.

**Same-Cell 256 Reading + SAP Axis Selection (2026-11-01 22:5x–23:0x)**:
- Steady state: collision chain total 595–599 µs/step, ship pairs **488–492 µs**; `枚举` 0.1 µs/sample × ≈1,760 samples/step ≈ **176 µs/step**;
  pair tests **9.4–9.6M/window (≈31k/step, close to n²/2)**; candidates = emitted 528k/window (≈1,760/step); cells = 38/1/256.
- Conclusion: enumeration cost is not 0/1-ship cells, it is **SAP axis selection in the 256-ship cell** — fixed X axis barely prunes.
- Change: sort and break each cell along the **max-span axis** (X/Y/Z) of swept AABBs, range-check the other two axes; axis selection is deterministic.
- Gate 12/12; deliverable **`D2116ADE…` (3,292,160 B) deployed**; pending same-cell 256 retest (expected sharp drop in pair tests; evaluate if any pair-order-sensitive regressions appear).

**Same-Cell 256 Retest + Pair Loop Body (2026-11-01 23:0x–23:3x)**:
- After axis selection: pair tests **9.5M → 600k/window (−94%)**, yet ship pairs still **~490 µs/step**, candidates 528–547k/window (≈1,800 pairs/step)
  ⇒ **cost is in the per-pair loop body (~0.27 µs/pair)**, not SAP scan; `枚举` 0.1 µs/sample × ≈1,800 ≈ 180 µs/step.
- Changes: ① hoisted `TimeScaleManager.GetPhysicsTickSafe()` outside loop (was twice per pair); ② same `a` pairs consecutively with multiple `b` in inner SAP loop,
  locally reusing `GroupCollisionCache` (validated with `epoch` to prevent reusing stale cache after collision resolution).
- Gate 12/12; deliverable **`15260DA4…` (3,292,160 B) deployed**; pending same-cell 256 retest of ship pairs. If still flat, decompose fixed overhead of early-exit pairs next.

**Production-Basis Switch (2026-11-01 23:4x)**:
- Same-cell 256 retest (`15260DA4`): ship pairs 498.3 → **410.3 µs (−17.7%)**, but ≈1,760 pairs/step × 3 sub-segments × 2 Stopwatches
  ≈ **200 µs/step is instrumentation tax** (only on in DevMode); `组缓存` already dropped to 0.0.
- Added `PerfProbe.CollisionStagesForceOff` + debug menu `80 调试日志 → 碰撞链成本·关子段钟（生产口径）`:
  keeps outer total/sync/ship-pairs on `[碰撞链成本]`, disables per-pair sub-segment clocks (production basis).
- Interpretation: production-basis ship pairs ≤200 µs ⇒ close same-cell 256, move to multi-part contact; ≥300 µs ⇒ keep decomposing early-exit pairs/dict lookups.
- Gate 12/12; deliverable **`0D694387…` (3,292,160 B) deployed**.

**Wrap-Up Verification (2026-11-02 00:21, same `0D694387`)**:
- 【09】 2PC dedicated self-test **PASS**: hard metrics all 0, coverage 1/1, ① reused=1 / rebuilt=1 (live post-publish rebuild 14 = contract expected), ② scratch 15/0;
- 00:00 `多part 多点对撞` (same build) contact solve normal (initial 3 contacts → final 0, no exceptions/double solves);
- Collision perf line **closed** per user decision; final deploy **`0D694387…`**.

## 10. Batch 6: Class Reorganization Cleanup (2026-11-02)

**Background**: §4.4 cleanup candidate came due (transitional forwarding properties from Batches 3b/3c/3d/3e), plus §6.9 `TryCollectTelemetry` observation decided to fix by user.
**Authorization**: user chose "② 类重组清尾" on 2026-11-02; scope = `后端变更授权-20261031-类重组.md` (post-Batch-5 removal clause) + that choice.

**What Changed**
- `SpaceEntityGroup.cs`: deleted **12** `SensorSuite` private forwarding accessors (`activePing` / `jamming` / `revealUntilPhysics` /
  `buildingJamBonus` / `cachedJamStrength` / `buildingTechBonus` / `radarCap` / `radarAim` / `radarManualDir` /
  `radarTrackGroupId` / `cachedSignal` / `cachedDetect`), switching all internal references to `sensorSuite.*`; public API signatures unchanged.
  Inventory: 12 definitions + 65 usages, **only in the single file `SpaceEntityGroup.cs`** (0 references across the 4 partials).
- `PhysicsQueries.TryCollectTelemetry`: moved `HasMap` check from **after** `maps.Add` to **before** (per-entity check; building counts still deduplicated per map).
- `PhysicsQueriesTests` added regression test `TryCollectTelemetry_SharedMap_MaplessFirstEntityDoesNotHideLaterMap`
  (subsequent entity sharing a map is still counted; red before fix, green after fix — self-verified via revert/restore).
- **Intentionally untouched**: `sensorSuite.cachedJamStrength` not reset on recompute (logged defect, EW balance change, awaits separate decision).

**Criteria**
- Debug **0 error / 212 warning**; related subset `Signal|Sensor|ConceptState|PhysicsQueries` **31/31**.
- Full `test-all` **12/12**: pure math 1010 · game **1546** · MJ 6271 · Python 27.
- Mutation **34/34** (every mutant red, restore byte-identical).
- Deterministic dual-build byte-identical **`1CE64C261274421E7522FD4B68B08426F70BC0B9C245CE85F0FD1098F1504BB8`** (3,291,136 B);
  deliverable same hash, `check-committed-dll` passed.
- Architecture 0/0 · frame passed · backend lock exit 0.
- **Deployed**: game directory = repo = `1CE64C26…` (2026-11-02 00:49, replacing `0D694387…`).

**Rollback**: overwrite 3 source files + old DLL from `_backups/20261102-0040-pre-reorg-cleanup-0D694387/` → rebuild Release → back to `0D694387…`.

**Next (untouched)**: birth protocol Batches B/C (`Emitted` → `pendingBirths`, single entry, symmetric despawn/timeout/save) remains the largest decided-but-unbuilt block;
functional debt `cachedJamStrength` accumulation is a 1-line + 1-test candidate (needs EW basis decision first).

## 11. P0-2/P0-3 Micro-Batch (2026-11-02 01:1x–01:37)

**Source**: P0-2 / P0-3 from `Handoff-20261031-Merge-Landed.md` §6.5; user chose "P0-2 + P0-3 零风险微批" on 2026-11-02.

**P0-2 (`PhysicsTimeLine.EpochIndex` Cached Index) — Bench First, Not Shipped**
- Algorithm model bench (same shape as `EpochIndex`/`Evaluate`; 200M calls/round, warmup 2M, best-of-9):
  old/current(2)=**2.62 ns**, new=2.91 ns; old/historical(3)=**2.90**, new=3.35; old/current(3)=**2.66**, new=2.90.
- Conclusion: epoch list actually has only 2–3 entries, walked backward from end, current tick hits immediately; cached index adds two bounds checks ⇒
  **no gain observed (slightly slower instead)**; per "measure first + no perf regressions" **not coded**, only logged.
- Bench source archived at: `_backups/20261102-0115-pre-p02p03-1CE64C26/p0-2-bench/`.

**P0-3 (Host Resolution via `GameComponentRef` Cache) — Landed**
- 7 occurrences `(preparedPhysicsHost ?? Current.Game?.GetComponent<SpaceGameComp>())` → `(preparedPhysicsHost ?? SpaceGameComp.GetCached())`:
  `SpaceEntity.cs:202/235/604/1499`, `SpaceEntityGroup.cs:257/490`, `SpaceEntityGroup.Inertia.cs:119`;
  the other 2 in the same files (`GetLinkedMapComp` / `GetEngineThrustTorque`) already used `GetCached()`, unifying all 9 sites in physics model.
- Semantics: `GameComponentRef` caches per Game, auto-invalidates across games, does not cache misses (`Platform/Shared/GameComponentRef.cs`);
  "component table does not add/remove during Game lifetime" is an existing premise of that class; `GetCached()` returns `SpaceGameComp?`, keeping `??` expression type unchanged.
- Also added **first-lookup warmup before `AdvancePhysics` enters parallel section** (top of `SpaceGameComp.Time.cs`):
  if `GameComponentRef`'s first real lookup lands inside the `ParallelPhysicsInProgress` phase, it fires a G1/R5 warning once
  (`SwarmScaleAcceptanceRunner` already has the same warmup precedent); after warmup, every access inside the phase is a cache hit, costing one cache check per batch.

**Criteria**
- Debug **0 error / 212 warning**; subset `SpaceEntity|Inertia|ConceptState|CelestialShip|Propulsion` **66/66**;
  `Celestial|TimeScale|Physics` **354/354**.
- Full `test-all` **12/12** (1010/1546/6271/27); mutation **34/34**; deterministic
  **`E71B4171E9FB3C690969ADA7BF2DDD43213A2E859E0597C4834BE316651349CA`** (3,291,136 B);
  `check-committed-dll` passed.
- Architecture 0/0 · frame passed · backend lock exit 0; **deployed** (game directory = repo = `E71B4171…`, 2026-11-02 01:37).

**Flake Logged (Test Not Softened)**: `CelestialPhysicsPropertiesTests.NativeXmlResolvesOpaqueInitialization…`
turned red once on each of two full `test-all` first runs (threw at `DirectXmlToObject`; `CelestialXmlTestScope` throws any `Log.Error`
as an exception); subsequent single test / single class / 5x consecutive / direct full / final `test-all` were all green. The test does not touch this batch's changed paths (grep disjoint),
test assembly has `DisableTestParallelization = true` ⇒ classified as pre-existing global `Log.Error` fixture + async tail low-probability flake,
logged for observation; **do not modify test assertions/tolerances**. If red again, check first whether "the previous test's async tail emitted `Log.Error` inside the XML fixture window".

**Rollback**: overwrite 4 source files + old DLL `1CE64C26…` from `_backups/20261102-0115-pre-p02p03-1CE64C26/` → rebuild Release → back to `1CE64C26…`.

## 12. P1-1: Compile-Time Removal of Diagnostic Logs (`PF_DIAG`, 2026-11-02 01:5x)

**Goal**: dev builds keep logs; release builds compile out diagnostic **Message** logs entirely (not runtime `Prefs.DevMode` fallback).
**Scope**: Message level (`PhysicsLogMessage` / `GroupPhysicsMessage`); Warning / Error / user-visible `Verse.Messages` retained.

**What Changed**
- `PioneerFramework.csproj`: `EnableDiagnostics` (Debug=true / Release=false) → `PF_DIAG`; added `GuardDiagnosticRelease`
  (blocks before `PrepareForBuild`: diagnostic Release whose `OutputPath` contains `1.7` fails with Error immediately; must explicitly output to a temp dir).
- `SpaceGameComp.CelestialStep.cs`: added `[Conditional("PF_DIAG")]` to `PhysicsLogMessage`;
  `SpaceEntityGroup.CelestialStep.cs`: same for `GroupPhysicsMessage`. **Zero lines changed at call sites**
  (101 source matches = 1 definition + 100 call lines).
- Warning/Error paths unchanged: `PhysicsLogWarning`→`PhysicsLog(1)`, `PhysicsLogError`→`PhysicsLog(2)`;
  `PhysicsLogMessage`→`PhysicsLog(0)` conditionalized. `GroupPhysicsMessage` is `private void`, logging only.

**Build Matrix**

| Config | Command | PF_DIAG | Purpose |
|---|---|---|---|
| Debug | `dotnet build -c Debug` | on | Dev/test (full logs + pdb) |
| Release | `dotnet build -c Release` | off | Ship (optimized, no pdb, diagnostic Messages stripped) |
| ReleaseDiag | `dotnet build -c Release -p:EnableDiagnostics=true -p:OutputPath=D:\tmp\p11-diag\` | on | Same optimization + logs, for A/B |

**IL-Level Evidence** (DecompilerServer, three DLLs from same source)
- Debug: `PhysicsLogMessage` has call sites (tool reported 99, incl. one inside `GroupPhysicsMessage`; source has 100 call lines, diff of 1 not checked individually);
- Release: **0 call sites**; `GroupPhysicsMessage` 0 call sites; Warning in Release still has **18** call sites (retained);
- ReleaseDiag: has call sites (same basis as Debug); size Release **3,264,000 B** (pre-P1-1: 3,291,136 B, −27,136 B).

**Criteria**
- `test-all` **12/12** (Debug, logs on; 1010/1546/6271/27); `dotnet test -c Release` full **1546/1546** (`PF_DIAG` off);
- Mutation **34/34**; deterministic `BE8AAB90D9363FC4…` (3,264,000 B); `check-committed-dll` passed;
- Architecture 0/0 · frame passed · backend lock exit 0; **deployed** (repo = game directory, 2026-11-02 01:56).
- Note: Release full tests passing only proves "no-log build does not break tests", **not** that stripping took effect; stripping proof is the 0 IL call sites above.

**Side-Effect Audit (`[Conditional]` removes argument evaluation)**: across 100 call lines, arguments contain only field/property reads, pure math (`Math.*`/`Mathf.*`),
read-only list indexing, `StringBuilder.ToString()`, and 3 read-only helpers (`MainAxisBurnAngleDeg` / `NoMapFuelSummary` /
`TryGetAeroContext` — latter two allocate but perform no state writes). No assignments/increments/collection writes found.

**Explicitly Not Stripped**: Warning (18) / Error (5) kept; 114 direct `Log.Message` calls under physics dirs (mostly Debug/acceptance runners/one-shot commands) untouched;
`PerfProbe.StepClockMaybeAutoLog` remains gated at runtime by `Prefs.DevMode` (one line per 300 steps) — second slice will classify "per-step vs one-shot".

**Pitfall (Now Blocked)**: guard was initially placed on `BeforeTargets="Build"`, so when it errored the DLL had already been written into `1.7/Assemblies`
(diagnostic build `D9D70F67` briefly overwrote deliverable); rebuilt normal Release to restore `BE8AAB90`, moved guard to `PrepareForBuild` checking
`OutputPath`. `-p:EnableDiagnostics=true` must always be paired with explicit `-p:OutputPath=<temp dir>`.

**Rollback**: overwrite 3 source files + old DLL `E71B4171…` from `_backups/20261102-0150-pre-p11-nolog-E71B4171/` → rebuild Release → back to `E71B4171…`.

## 13. P1-2/P2 (Deep 2PC) Slice 1: Whole-Object Sharing for Read-Only Parts (2026-11-02 02:0x–02:33)

**Measure First (Headless Bench, Release, 32 Ships; `CelestialShipBenchScope`)**
- 0 parts/ship: `copy=56.94 µs/步（10.2%）`, `commit=7.48（1.3%）`, `step=555.58 µs`.
- 20 parts/ship: `copy=147.36 µs（18.9%）`, `commit=11.04（1.4%）`, `step=778.05 µs`
  ⇒ **crossed the handoff trigger "copy share ≥15% ⇒ do hot/cold split"**.
- Breakdown: temporarily removing 25 part-field assignments saved only **6.7 µs** (147.36→140.69) ⇒ field-level P2 upside is only ~4.5% copy (~0.9% step);
  the bulk of per-part overhead is **per-part private objects/containers/Project**.

**P2 Pivot**: splitting 253 fields into 3 tables (field-level) **not shipped** — uneconomical by measurement, and high contract-test rewrite risk; pivoted to **object granularity** "read-only shared / mutable private":
- Zero-component parts are **completely read-only** during physics step (no tank/component mutation; position/shape/armor unchanged in-step) ⇒ share canonical `SpacePart` object directly;
  warm `Stats` once during Prepare (derived cache, not prepared write), read-only in-step;
- When **all parts on a ship have zero components**, the prepared entity directly shares the canonical `parts` list (skipping per-part Project/delegate);
- If even one part has components (tank, etc.) ⇒ fall back to per-part `CopyForCelestialStep` / `Project` (private tank clone + writeback).

**Changes**
- `SpaceEntity.CelestialStep.cs`:
  · `SpacePart.CopyForCelestialStep`: `components.Count == 0` ⇒ `_ = Stats; return this;` (whole-object sharing);
  · `SpaceEntity.CopyForCelestialStep`: scan parts first; if all zero-component then `copy.parts = parts` (shared list), else original `Project`.
- `CelestialShipBenchScope`: added `partsPerShip` parameter (default 0, existing tests unchanged).
- `CelestialShipStepBufferTests`:
  · `ReusedAndFreshGraphsWithPartsProduceBitwiseIdenticalBurns` (16 ships × 20 parts × 30 commits, reused vs fresh graph bitwise identical);
  · `ZeroComponentPartsAreSharedReadOnly` (part and `parts` list both Same; canonical hp/condition/isDestroyed/component count unchanged post-step);
  · `PartsWithComponentsAreCopiedNotShared` (part and list both NotSame; tank component NotSame + mass consistent).

**Criteria**
- Same bench copy **147.36 → 73.31 µs/step (≈−50% copy; share 18.9% → 9.8%)**; commit 9.77 µs, step 745.48 µs.
- Target subset 16/16; full `test-all` **12/12** (game **1549**); `dotnet test -c Release` **1549/1549**; mutation **34/34**;
- Deterministic **`AB44494C1DE519E3…`** (3,264,000 B); arch/frame/lock exit 0; **deployed** (repo = game directory, 2026-11-02 02:33).
- Note: self-review caught two earlier versions — sharing canonical empty list (2PC violation) and leftover old container; final version uses whole-object sharing + `Stats` warmup + read-only in-step snapshot test.

**Next Candidates (Untouched)**
- **B landed (2026-11-02, see §14)**: ships exited the celestial transaction, celestial commits first, ships run on the committed interval; copy/commit = 0,
  bench state hash bitwise identical to pre-B. A (publish-undo) / C (state block/SoA) retained as alternatives,
  see `2PC复制替代-架构对比-20261102.md`; no further field/container optimization needed for copy.
- Parts with components but no tanks, mixed-ship `Project`, group/entity field shrinking: **obsoleted along with copy** (copy surface no longer exists).
- Other lines: multi-part contact, P1-1 slice 2, birth protocol B/C still queued.

**Rollback**: `_backups/20261102-0205-post-p12-2pcparts-E017A65B/PRE_STATE.md`
(remove `SpacePart` whole-sharing branch + `SpaceEntity` allPartsShareable branch + 3 tests; DLL back to `BE8AAB90…`).

---

## 14. 2026-11-02: B Decoupling Landed (Ships Exit Celestial Transaction)

**Decision**: user ordered removal of 2PC defensive programming. Changed per B: **celestial/clock commits first, ships run on committed interval;
ship participant, 2PC copies, field contracts, and commit writebacks deleted wholesale.** Dynamic celestial commands can no longer abort ships mid-step.

### 14.1 What Changed

- `SpaceGameComp.CelestialStep.cs`
  - `AttachCelestialParticipants` attaches only Clock (no longer attaches ShipParticipant);
  - Deleted `ShipParticipant` / `ShipPreparation` / `CopyForCelestialStep` / `ShipPart` /
    `CompleteCelestialShipStep` / `physicsPreparation` / diagnostic message queue;
  - Added `celestialShipStepFaulted` hard-fault latch.
- `SpaceGameComp.Time.cs`
  - Runs `AdvanceCelestialPhysicsInterval` (provider + clock commit) first, then `UpdateAllMovements(tsm, step)`;
  - On ship-step exception: set latch, `CelestialPhysicsErrors=[ShipStepFault]`, `Log.Error`, `throw`; subsequent `AdvancePhysics` calls exit early.
- `SpaceGameComp.cs`
  - `UpdateAllMovements(tsm)` delegates to `UpdateAllMovements(tsm, PhysicsStep?)`;
  - Uses **explicit interval captured before commit** (dt / substeps / start / end), no longer relying on cleared `activeStep`.
- Deleted files: `CelestialShipInputCopy.g.cs`, `CelestialShipStepBuffers.cs`,
  `SpaceEntity.CelestialStep.cs`, `SpaceMapComp.CelestialStep.cs`.
- `SpaceEntityGroup.CelestialStep.cs` retains only group diagnostic messages; all `preparedPhysicsHost` / `IsPreparedCopy` /
  `physicsPreparation` references cleaned to live path (`SpaceGameComp.GetCached()`).
- Deleted tests: `CelestialShipFieldCoverageTests`, prepared/sharing cases in `CelestialShipStepBufferTests`,
  4 2PC cases in `CelestialRealPhysicsAcceptanceTests`;
  retained bitwise, ManualFuel, and remaining celestial/physics tests.

### 14.2 Criteria (All Green)

- 16 ships × 4 maps × 20 parts bench: **copy/step = 0.00 µs, commit/step = 0.00 µs**;
  step **549.16 µs** vs pre-B **583.45 µs** (−34.3 µs); state hash **`CF9EF37B4BE65992…` bitwise identical to pre-B**.
- Full `dotnet test -c Release` **1533/1533**; `test-all` **12/12** (pure math 1010 · game 1533 · MJ 6271 · Python 27);
  mutation **34/34**; deterministic dual-build byte-identical **`5AB14E34…`**; arch/frame/backend-lock exit 0.
- Deliverable **`5AB14E34DE73C87A…`** (3,223,040 B), repo = game directory, deployed 2026-11-02 13:15.

### 14.3 Failure Semantics (Landed)

- Ship step runs after interval commit; exception → `celestialShipStepFaulted=true`, `CelestialPhysicsErrors=[ShipStepFault]`,
  `Log.Error`, throw; subsequent `AdvancePhysics` exits early (stops advancing instead of continuing with half-updated state).
- `PublicationConflict` affects only celestial interval: ships have not run yet, so break on failure and retry next tick; no ship rollback needed.
- Dynamic celestial creation/removal follows boundary semantics: does not participate in ship transaction, takes effect next interval.
- **Not done**: in-game smoke test / one-click acceptance (requires user run).

### 14.4 Rollback

- `_backups/20261102-1250-pre-b-decouple-AB44494C/`: pre-B
  `SpaceGameComp.CelestialStep.cs` / `SpaceGameComp.Time.cs` / `SpaceGameComp.cs` + 2 tests + DLL `AB44494C…`;
  `b-version/` = 3 B-version source files; `b-probe.log` / `preb-probe2.log`.
- `_backups/20261102-1305-pre-b-deadcode-cleanup/`: pre-deletion 2PC assets + 4 tests + DLL;
  `b-final-probe.log` / `test-all-final.log` / `mutation-final.log`.
- Rollback = copy back 3 source files from 1250 + 2PC assets/tests from 1305, rebuild; DLL back to `AB44494C…`; tests 1533→1549.

### 14.5 Known Risks / To-Do

- `celestialShipStepFaulted` is not persisted; cleared on save load, so loading may continue from half-updated state (fault is a bug path, logged).
- `PublicationConflict` is still "Abort celestial interval", no command queueing yet; ships unaffected (failure happens before ships run).
- In-game smoke test / one-click acceptance pending.
- **Current performance plan**: `DesignNotes/RUSH-Performance-Optimization-Plan-202611021857.md` (this §14 records B landing; old `MultiPart-Optimization-Plan-20261018.md` covers multi-part only).
- **Backend completion plan**: `DesignNotes/RUSH-Backend-Completion-Plan-202611021903.md` (multi-group staging/radial attach + planetary entry/exit/interplanetary/interstellar; user revoked code permission, plan only).
