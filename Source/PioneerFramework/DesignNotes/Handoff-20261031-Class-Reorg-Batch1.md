> [English Translation](#english-translation)

# 交接 2026-10-31：类重组批 1/2 已落地（过程记录）

> ⚠ **权威已被 `Handoff-20261101-Class-Reorg-InProgress.md` 取代**；本文保留作逐批流水（§3a–§3n）。
> 开工先读新交接；本文只用来查"某一批当时怎么做的/踩了什么"。
>
> 前置：`类重组方案-20261031.md`（判据/目标树/批 2–5）、`class-reorg-mapping-20261031.csv`（717 行归属表）、
> `后端变更授权-20261031-类重组.md`（用户 13:02 授权原话）。
> 回退点：`_backups/20261031-1240-pre-class-reorg-9519D1FC/`（逐文件 SHA256 已校验）。

## 1. 状态一行

**批 1 完成**：682 个 `.cs` + 2 个 Celestial 文档按归属表搬到
`PhysicsEngine/`(131) `Gameplay/`(165) `World/`(227) `Presentation/`(90) `Debug/`(54) `Platform/`(15)；
**零代码语义改动**（只动路径与路径引用）。全量闸门 12/12 绿，变异 34/34。

## 2. 判据（实测）

| 项 | 结果 |
|---|---|
| 搬迁 | moved=682，missing=0，leftover-old=0，无重名；旧目录 21 个已删 |
| csproj | 4 工程 193 条显式链接（含 6 通配）全部存在 |
| tools | `mutation-checks.json` 15 文件全在；`tools/**` 旧路径扫描 0 命中 |
| Debug 构建 | 0 error / 214 warning（= 基线） |
| `test-all` | **12/12 ALL GREEN**（1010 · 1522 · 6271 · 27） |
| 变异 | **34/34** |
| 确定性 | 双构建同字节 |

## 3. 交付件新基线（重要）

**纯文件移动会改 DLL 字节**（实测）：
`9519D1FC6DB93A41…` → **`D31C327E26BE81940069964C5BABF6BD425ED59C5DAED3D1D917C04F97398BF7`**，大小同为 3,271,680 B。
原因：编译单元顺序变化 ⇒ 元数据 token 顺序变化。行为判据全绿。
批 2（新增 API 类型）后基线再变为 **`E3219BE2941B7EA3…`**（3,274,752 B）。
**仓库 = 新基线；游戏目录仍是旧 DLL（`9519D1FC…`），未部署。**

## 3b. 批 2（快照面）已落地

`PhysicsEngine/Api/` 新增 4 个文件（`SpacecraftSnapshot` / `PhysicsApi` / `PhysicsCommands` / `PhysicsQueries`）+
`PhysicsApiTests`（7 条）。壳外只拿得到值拷贝，拿不到 `SpaceEntityGroup`/`SpaceGameComp`。

- 判据：`test-all` 12/12（游戏 **1529**）、变异 34/34、Debug 0 error / 214 warning。
- 交付件新基线：**`E3219BE2941B7EA3…`**（3,274,752 B）。
- 发现的分层债：`ThrustAxis` 在 `Gameplay/Maps/SpaceMapComp.cs`，批 3 挪进 `PhysicsEngine`。

## 3c. 批 3a/3b（第一个物理概念）已落地

- **3a**：`ThrustAxis` 从 `Gameplay/Maps/SpaceMapComp.cs` 挪进 `PhysicsEngine/Propulsion/ThrustAxis.cs`（引擎不再依赖玩法文件）。
- **3b**：新增 `PowerThermalState`（15 个字段，全值类型）；`SpaceEntityGroup` 15 个散字段 → 1 个 `powerThermal`；
  copy/publish 各 15 行 → 1 行；契约 schema 自动收紧；新增 `ConceptStateCopySafetyTests`。
- 判据：`test-all` 12/12（游戏 **1530**）、变异 34/34、Debug 214 warning。
- 交付件新基线：**`BE9DBA68B1821BED…`**（3,274,240 B）。
- 复制的“试刀”结论：值类型概念状态确实不用给预演副本加任何机制。

## 3d. 批 3c（玩家选网）已落地

- 新增 `PropulsionSelection`（defName + RCS 标记，值类型）；`SpaceEntityGroup` 2 字段 → 1 个 `propulsionSelection`。
- 存档键 `enabledNetworkDef` / `enabledNetworkRcsOnly` 不变；copy 2 行 → 1 行；publish **不回写**（输入单向下发，契约排除表已写明）。
- 判据：`test-all` 12/12（1010/1530/6271/27）、变异 34/34、Debug 214 warning、确定性 `998DFBAE…`（3,274,752 B）。
- ⚠ 施工异常：`SpaceEntityGroup.cs` 两次从工作区消失（index 仍在），用 `git checkout-index` 恢复；原因未定。
- ⚠ 抖动：`LadderPlanCostTests.PlanCost_Intercept_DiagnosticsOnOff` 是计时判据，首跑 −10.1% 红、单跑 3/3 过；**未改容差**。
- **3c-2 未做**：聚合器/掩码/`thrustSliceScratch`/`playerEnabledNetworks` 是缓存与容器，需要先定 `CloneForPreparedCopy()` 约定。

## 3e. 批 3d（姿态请求）已落地

- 新增 `AttitudeRequest`（targetSystem/priority/axis，值类型）+ `AttitudeAxis` 枚举一并迁入 `PhysicsEngine/Systems/AttitudeRequest.cs`。
- 组上 3 字段 → 1 个 `attitudeRequest`；copy 3 行 → 1 行；publish 不回写（契约排除项合并）。
- 判据：`test-all` 12/12（1010/1530/6271/27）、变异 34/34、Debug 214 warning、确定性 `8C2CB9CF…`（3,274,752 B）。
- **3c-2 已按原则关闭**：推进缓存/容器不是概念，留组上。

## 3f. 批 3e（传感器）已落地 —— 批 3 收口

- 新增 `SensorSuite`（12 个值字段）+ 顶层 `RadarAim` 枚举；组上 12 字段 → 1 个 `sensorSuite`，原位置改转发属性。
- `IsStealth` 留在组上（船级事实，19 个文件直接读）；copy/publish 各 12 行 → 1 行。
- 判据：`test-all` 12/12（1010/1530/6271/27）、变异 34/34、Debug 214 warning、确定性 `1B929D09…`（3,275,776 B）。
- **批 3 全部完成**（3a–3e）；下一步 = 批 4（`SpaceGameComp` 拆编排器 + 步服务）。

## 3g. 批 4a（地图封存服务）已落地

- 新增 `PhysicsEngine/Step/MapArchiveService.cs`（静态服务、显式传宿主）；搬出 6 个方法，宿主只留状态与入口转发。
- `SpaceGameComp.cs` 8284 → 8192 行；操作状态仍在宿主（预演副本契约不变）。
- 判据：`test-all` 12/12（1010/1530/6271/27）、变异 34/34、Debug 214 warning、确定性 `A5E80EFA…`（3,275,776 B）。
- ⚠ 计时抖动第二次出现（同上条 3c 记录），单跑 3/3 过；**容差未改**，是否改台架待裁。
- 下一步：4b `StagingService`（自动抛级/分离/载荷）、4c `BurnExecutor`、4d `HoverController`、4e `RendezvousGuidance`。

## 3h. 批 4b（抛级/载荷/自动分级）已落地

- 新 partial 文件 `PhysicsEngine/Step/SpaceGameComp.Staging.cs`（422 行）：载荷注册表 + 部署/抛级 + 自动分级全部搬入。
- `SpaceGameComp.cs` 8192 → **7793** 行；纯文件搬家、零语义改动。
- 为什么不是静态服务：这段用宿主私有状态（`payloadDesigns`/`autoStagePlans`），服务化要暴露状态或改写几百处访问；先用 partial，服务拆分留到批 5 后。
- 判据：`test-all` 12/12（1010/1530/6271/27）、变异 34/34、Debug 214 warning、确定性 `880AFC82…`（3,275,776 B）。
- 计时抖动：用户关闭吃性能的游戏后，全量首跑即绿（此前 2 次红均为负载）。

## 3i. 批 4c–4f（宿主按职责拆 partial）已落地 —— 批 4 收口

- 新增 `SpaceGameComp.Hover.cs`(635) / `.Burn.cs`(339) / `.Guidance.cs`(501) / `.Persistence.cs`(146)，纯搬家零语义。
- `SpaceGameComp.cs` 7793 → **6251** 行（本轮起点 8284，−24%）；宿主现由 6 个 partial + `MapArchiveService` 组成。
- 判据：`test-all` 12/12（1010/1530/6271/27）、变异 34/34、Debug 214 warning、确定性 `6328FCAA…`（3,276,288 B）。
- 下一步 = **批 5**：PFView 迁 `PhysicsApi` 快照 + 架构闸门 `tools/check-architecture.ps1`。

## 3j. 批 5a（架构闸门 + 首个迁移）已落地

- 新闸门 `tools/check-architecture.ps1` + `tools/architecture-baseline.json`（棘轮）：Presentation 对引擎类型的引用，新增/上升即红。
- 基线 **131 → 127**；首个迁移 `PFView/MainTabWindow_PFView.Piloting.cs` 4 → 0（改走 `PhysicsApi`/`PhysicsQueries`/`ShipAxis`）。
- API 补充：`ShipAxis` 对外枚举、`TryGetMainThrustAxis`、`PhysicsApi.TryGetHost`(internal)。
- 判据：`test-all` 12/12（1010/1530/6271/27）、变异 34/34、Debug 214 warning、确定性 `264D8235…`（3,276,288 B）、闸门 exit 0。
- **批 5b（下一轮）**：23 文件 / 127 处；核心是把 UI 的 `selectedGroup` 状态换成 id + 快照（数据流重构），再逐文件清。

## 3k. 批 5b（Feedback 迁移 + 帧闸门事故）已落地

- `Feedback.cs` 1→0：新增 `CanInspectGroup(int)` + `GetGroupPosAbs(int,tick)`（表现层），引擎新增 `PhysicsQueries.TryGetGroupSystemPosition`。
- 事故：第一版把绝对帧组合放进 `PhysicsEngine/Api`，被 `check-frame-crossing` 判红；已改回“引擎给系统系、表现层拼绝对帧”。
- 基线 127→126；架构闸门与帧闸门都 exit 0。
- 判据：`test-all` 12/12、变异 34/34、Debug 214 warning、确定性 `AFEA226A…`（3,276,800 B）。
- 剩余 22 文件 / 126 处；下一轮继续外围文件。

## 3l. 批 5c（RadarSweep 迁移）已落地

- `RadarSweep.cs` 4→0：快照新增 `RadarScanning`；波束投影走 `TryGetRadarBoresight`；相位用快照 `scanRate`。
- 基线 126→122（21 文件）。
- 判据：`test-all` 12/12、变异 34/34、Debug 214 warning、确定性 `9AB1E9CB…`（3,276,800 B）。
- 累计迁移：Piloting / Feedback / RadarSweep 三个文件归零；剩 21 文件 / 122 处。
- 下一轮：`Inspector`（需部件/舱室 API）与 `FleetTelemetry`（需聚合查询）。

## 3m. 批 5d 开工前的判断（**下一会话从这里接**）

外围“单点取数”文件清完后（Piloting / Feedback / RadarSweep 归零），剩余 **21 文件 / 122 处** 全部挂在
`MainTabWindow_PFView` 的**主取数路径**上：窗口用 `selected = space.GetGroupById(selectedGroupId)` 拿到组对象，
然后把它传给 `ToggleManualSteering` / `DrawNetworkSelectorButton` / `TrySeparateStage` / `SetAutoStage` /
`ResolvePilotFollowFrame` 等一长串 helper。

**2026-11-01 01:3x 复核（重要）**：`Inspector` 也不能单独清——它虽然只 8 处引用，但 `selected` / `source`
（`ResolveOperationGroup()`）这两个组对象被 `CanOperateGroup` / `ToggleManualSteering` / `TryOpenWeaponsFor` /
`DrawNetworkSelectorButton` / `ShowGroupMapMenu` / `TrySeparateStage` 共享，**改一个就要改一串**。
`Inspector` 的舱室列表还要 `SpaceMapGenerator.GenerateRoomMap(entity, part)`（需要对象）⇒ 只能走命令：
`PhysicsCommands.EnterRoomMap(groupId, partId)`。
所以剩余 19 文件是一个**整体**，逐文件迁移会在 `Inspector` 这一步再次撞墙。

**这不是逐文件替换能做完的**，建议作为一轮独立重构（需游戏内验证）：

1. **命令面补齐**：`PhysicsCommands.SeparateStage(id) → (newId, reason)`、`SetAutoStage(id, bool)`、
   `SetSteering(id)`、`SelectBurnNetwork(id, ...)`；
2. **查询面补齐**：`CopyLinkedMapIds`、`CopyNetworkOptions`、`CopyRoomParts`（舱室）、
   `TryCollectTelemetry`（部件健康/地图/武器/Δv/续航的聚合）；
3. **主窗口取数改 id + 快照**：`selected` 局部对象 → `(selectedGroupId, SpacecraftSnapshot)`，
   逐一把 helper 签名改成 id；
4. 每改一组跑 `check-architecture` + 全量闸门，最后进游戏验收 PFView（选中/编队/雷达/检查器/驾驶面板）。

在完成前，`architecture-baseline.json` 继续当棘轮：只许降，不许升。

## 3n. 批 5d（MapNavigation + PilotCamera 迁移）已落地

- `MapNavigation.cs` 2→0、`PilotCamera.cs` 1→0；新增 `PhysicsQueries.CopyLinkedMapIds`；`ResolvePilotFollowFrame` 改收 `int groupId`。
- 测试同步：`PFViewMapNavigationTests` 改新签名；“无引擎”用例改成临时 `Current.Game = null`。
- 基线 119（19 文件）；判据：`test-all` 12/12、变异 34/34、确定性 `C9D5A2FA…`（3,276,800 B）。
- 坑 1：改签名漏改测试 ⇒ 测试工程编译失败，`test-all` 3.5 s 红（**先重建测试工程**）。
- 坑 2：`--no-build` 跑到了变异检查残留的旧测试 DLL ⇒ `PartRepairTests` 假红。
- 累计归零：Piloting / Feedback / RadarSweep / MapNavigation / PilotCamera；剩 19 文件 / 119 处。

## 4. git 现场

- 已暂存：`R 684`（移动）、` M 16`（csproj/tools/测试源码/DLL，未暂存）。
- 未跟踪 11 项（含 `DesignNotes/`、`PF-FullEdition-Staging/` 等，照旧）。
- **未提交**（按守则，由用户提交）。

## 5. 下一步（按方案）

- ~~**批 2**：`PhysicsEngine/Api/` 快照面~~ ✅ 已落地（见 §3b）。
- **批 3**：`SpaceEntityGroup` 概念拆分——~~3a `ThrustAxis`~~ / ~~3b PowerThermal~~ ✅ 已落地（见 §3c）；
  剩 **3c Propulsion → 3d Attitude → 3e Sensors**（派生量进 `Derived/`）。
- **批 4**：`SpaceGameComp` → 编排器 + 步服务。
- **批 5**：PFView 迁快照 + `tools/check-architecture.ps1` 闸门（壳外禁止引用非 `Api/` 类型）。

## 6. 回退

源码：`_backups/.../Source/` 覆盖回仓库（或 `git restore --source=HEAD --staged --worktree` + 清未跟踪新目录）。
交付件：快照里的 `1.7/Assemblies/PioneerFrameworkLite.dll` 覆盖回仓库 → `Deploy-LiteToGame.ps1 -Version 1.7`。

---

## English Translation

# Handoff 2026-10-31: Class Reorganization Batch 1/2 Landed (Process Log)

> ⚠ **Authority has been superseded by `Handoff-20261101-Class-Reorg-InProgress.md`**; this document is kept as a batch-by-batch log (§3a–§3n).
> Read the new handoff before starting work; use this file only to look up "how a given batch was done / what went wrong."
>
> Prerequisites: `类重组方案-20261031.md` (criteria / target tree / batches 2–5), `class-reorg-mapping-20261031.csv` (717-row ownership table),
> `后端变更授权-20261031-类重组.md` (user 13:02 authorization quote).
> Rollback point: `_backups/20261031-1240-pre-class-reorg-9519D1FC/` (file-by-file SHA256 verified).

## 1. Status in One Line

**Batch 1 complete**: 682 `.cs` files + 2 Celestial docs moved per the ownership table into
`PhysicsEngine/` (131), `Gameplay/` (165), `World/` (227), `Presentation/` (90), `Debug/` (54), `Platform/` (15);
**zero code semantic changes** (only paths and path references changed). Full gate 12/12 green, mutations 34/34.

## 2. Verification (Measured)

| Item | Result |
|---|---|
| Move | moved=682, missing=0, leftover-old=0, no name collisions; 21 old directories deleted |
| csproj | 4 projects, 193 explicit links (including 6 wildcards) all exist |
| tools | All 15 files in `mutation-checks.json` exist; `tools/**` old-path scan 0 hits |
| Debug build | 0 error / 214 warning (= baseline) |
| `test-all` | **12/12 ALL GREEN** (1010 · 1522 · 6271 · 27) |
| Mutations | **34/34** |
| Determinism | Double build byte-identical |

## 3. New Artifact Baseline (Important)

**Pure file moves change DLL bytes** (measured):
`9519D1FC6DB93A41…` → **`D31C327E26BE81940069964C5BABF6BD425ED59C5DAED3D1D917C04F97398BF7`**, same size 3,271,680 B.
Reason: compilation unit order changed ⇒ metadata token order changed. Behavioral criteria all green.
After Batch 2 (new API types), the baseline changed again to **`E3219BE2941B7EA3…`** (3,274,752 B).
**Repo = new baseline; game directory still has the old DLL (`9519D1FC…`), not deployed.**

## 3b. Batch 2 (Snapshot Surface) Landed

Added 4 files in `PhysicsEngine/Api/` (`SpacecraftSnapshot` / `PhysicsApi` / `PhysicsCommands` / `PhysicsQueries`) +
`PhysicsApiTests` (7 tests). Outside the shell, callers can only get value copies, never `SpaceEntityGroup`/`SpaceGameComp`.

- Verification: `test-all` 12/12 (game **1529**), mutations 34/34, Debug 0 error / 214 warning.
- New artifact baseline: **`E3219BE2941B7EA3…`** (3,274,752 B).
- Layering debt found: `ThrustAxis` is in `Gameplay/Maps/SpaceMapComp.cs`; move it into `PhysicsEngine` in Batch 3.

## 3c. Batch 3a/3b (First Physics Concept) Landed

- **3a**: Moved `ThrustAxis` from `Gameplay/Maps/SpaceMapComp.cs` into `PhysicsEngine/Propulsion/ThrustAxis.cs` (engine no longer depends on gameplay file).
- **3b**: Added `PowerThermalState` (15 fields, all value types); `SpaceEntityGroup` 15 loose fields → 1 `powerThermal`;
  copy/publish each 15 lines → 1 line; contract schema tightened automatically; added `ConceptStateCopySafetyTests`.
- Verification: `test-all` 12/12 (game **1530**), mutations 34/34, Debug 214 warning.
- New artifact baseline: **`BE9DBA68B1821BED…`** (3,274,240 B).
- Copy "trial cut" conclusion: value-type concept state indeed needs no extra mechanism for prepared copies.

## 3d. Batch 3c (Player Network Selection) Landed

- Added `PropulsionSelection` (defName + RCS flag, value type); `SpaceEntityGroup` 2 fields → 1 `propulsionSelection`.
- Save keys `enabledNetworkDef` / `enabledNetworkRcsOnly` unchanged; copy 2 lines → 1 line; publish **does not write back** (one-way input, noted in contract exclusion table).
- Verification: `test-all` 12/12 (1010/1530/6271/27), mutations 34/34, Debug 214 warning, determinism `998DFBAE…` (3,274,752 B).
- ⚠ Construction anomaly: `SpaceEntityGroup.cs` disappeared from the workspace twice (still in index), restored via `git checkout-index`; cause undetermined.
- ⚠ Flake: `LadderPlanCostTests.PlanCost_Intercept_DiagnosticsOnOff` is a timing test; first run red at −10.1%, solo runs 3/3 passed; **tolerance not modified**.
- **3c-2 not done**: aggregator / masks / `thrustSliceScratch` / `playerEnabledNetworks` are caches and containers; need to define `CloneForPreparedCopy()` convention first.

## 3e. Batch 3d (Attitude Request) Landed

- Added `AttitudeRequest` (targetSystem/priority/axis, value type) + `AttitudeAxis` enum moved into `PhysicsEngine/Systems/AttitudeRequest.cs`.
- 3 fields on group → 1 `attitudeRequest`; copy 3 lines → 1 line; publish does not write back (contract exclusion entry merged).
- Verification: `test-all` 12/12 (1010/1530/6271/27), mutations 34/34, Debug 214 warning, determinism `8C2CB9CF…` (3,274,752 B).
- **3c-2 closed by principle**: propulsion caches/containers are not concepts; keep them on the group.

## 3f. Batch 3e (Sensors) Landed — Batch 3 Closed

- Added `SensorSuite` (12 value fields) + top-level `RadarAim` enum; 12 fields on group → 1 `sensorSuite`, original positions turned into forwarding properties.
- `IsStealth` stays on group (ship-level fact, directly read by 19 files); copy/publish each 12 lines → 1 line.
- Verification: `test-all` 12/12 (1010/1530/6271/27), mutations 34/34, Debug 214 warning, determinism `1B929D09…` (3,275,776 B).
- **Batch 3 fully complete** (3a–3e); next step = Batch 4 (`SpaceGameComp` split into orchestrator + step services).

## 3g. Batch 4a (Map Archive Service) Landed

- Added `PhysicsEngine/Step/MapArchiveService.cs` (static service, explicit host parameter); moved out 6 methods, host keeps only state and entry forwarding.
- `SpaceGameComp.cs` 8284 → 8192 lines; operational state stays on host (prepared-copy contract unchanged).
- Verification: `test-all` 12/12 (1010/1530/6271/27), mutations 34/34, Debug 214 warning, determinism `A5E80EFA…` (3,275,776 B).
- ⚠ Timing flake appeared a second time (same as 3c note above), solo runs 3/3 passed; **tolerance not modified**, whether to adjust the bench is pending decision.
- Next steps: 4b `StagingService` (auto-staging/separation/payload), 4c `BurnExecutor`, 4d `HoverController`, 4e `RendezvousGuidance`.

## 3h. Batch 4b (Staging / Payload / Auto-Staging) Landed

- New partial file `PhysicsEngine/Step/SpaceGameComp.Staging.cs` (422 lines): payload registry + deploy/separate + auto-staging all moved in.
- `SpaceGameComp.cs` 8192 → **7793** lines; pure file move, zero semantic change.
- Why not a static service: this code uses host private state (`payloadDesigns`/`autoStagePlans`), and servicing it would require exposing state or rewriting hundreds of accesses; start with partial, defer service extraction until after Batch 5.
- Verification: `test-all` 12/12 (1010/1530/6271/27), mutations 34/34, Debug 214 warning, determinism `880AFC82…` (3,275,776 B).
- Timing flake: after the user closed a heavy game, the full run went green on the first try (both prior reds were under load).

## 3i. Batch 4c–4f (Host Split into Partials by Responsibility) Landed — Batch 4 Closed

- Added `SpaceGameComp.Hover.cs` (635) / `.Burn.cs` (339) / `.Guidance.cs` (501) / `.Persistence.cs` (146), pure moves with zero semantics.
- `SpaceGameComp.cs` 7793 → **6251** lines (start of this round: 8284, −24%); host now consists of 6 partials + `MapArchiveService`.
- Verification: `test-all` 12/12 (1010/1530/6271/27), mutations 34/34, Debug 214 warning, determinism `6328FCAA…` (3,276,288 B).
- Next step = **Batch 5**: migrate PFView to `PhysicsApi` snapshots + architecture gate `tools/check-architecture.ps1`.

## 3j. Batch 5a (Architecture Gate + First Migration) Landed

- New gate `tools/check-architecture.ps1` + `tools/architecture-baseline.json` (ratchet): Presentation references to engine types fail immediately on any addition/increase.
- Baseline **131 → 127**; first migration `PFView/MainTabWindow_PFView.Piloting.cs` 4 → 0 (now uses `PhysicsApi`/`PhysicsQueries`/`ShipAxis`).
- API additions: public enum `ShipAxis`, `TryGetMainThrustAxis`, `PhysicsApi.TryGetHost` (internal).
- Verification: `test-all` 12/12 (1010/1530/6271/27), mutations 34/34, Debug 214 warning, determinism `264D8235…` (3,276,288 B), gate exit 0.
- **Batch 5b (next round)**: 23 files / 127 references; the core work is replacing the UI's `selectedGroup` state with id + snapshot (data-flow refactor), then clearing files one by one.

## 3k. Batch 5b (Feedback Migration + Frame Gate Incident) Landed

- `Feedback.cs` 1→0: added `CanInspectGroup(int)` + `GetGroupPosAbs(int,tick)` (presentation layer); engine added `PhysicsQueries.TryGetGroupSystemPosition`.
- Incident: the first version put absolute-frame composition inside `PhysicsEngine/Api`, flagged red by `check-frame-crossing`; fixed back to "engine returns system frame, presentation layer composes absolute frame."
- Baseline 127→126; both architecture gate and frame gate exit 0.
- Verification: `test-all` 12/12, mutations 34/34, Debug 214 warning, determinism `AFEA226A…` (3,276,800 B).
- Remaining: 22 files / 126 references; next round continues with peripheral files.

## 3l. Batch 5c (RadarSweep Migration) Landed

- `RadarSweep.cs` 4→0: snapshot added `RadarScanning`; beam projection uses `TryGetRadarBoresight`; phase uses snapshot `scanRate`.
- Baseline 126→122 (21 files).
- Verification: `test-all` 12/12, mutations 34/34, Debug 214 warning, determinism `9AB1E9CB…` (3,276,800 B).
- Cumulative migrations: Piloting / Feedback / RadarSweep cleared to zero; 21 files / 122 references remain.
- Next round: `Inspector` (needs part/room API) and `FleetTelemetry` (needs aggregate query).

## 3m. Pre-Batch-5d Assessment (**Resume Here in Next Session**)

Once the peripheral "single-point getter" files are cleared (Piloting / Feedback / RadarSweep at zero), the remaining **21 files / 122 references** all hang off
`MainTabWindow_PFView`'s **main data-fetching path**: the window grabs the group object via `selected = space.GetGroupById(selectedGroupId)`,
then passes it to a long chain of helpers like `ToggleManualSteering` / `DrawNetworkSelectorButton` / `TrySeparateStage` / `SetAutoStage` / `ResolvePilotFollowFrame`.

**2026-11-01 01:3x re-check (important)**: `Inspector` cannot be cleared alone either — although it only has 8 references, the two group objects `selected` / `source` (`ResolveOperationGroup()`) are shared by `CanOperateGroup` / `ToggleManualSteering` / `TryOpenWeaponsFor` / `DrawNetworkSelectorButton` / `ShowGroupMapMenu` / `TrySeparateStage`; **changing one requires changing the whole chain**.
`Inspector`'s room list also needs `SpaceMapGenerator.GenerateRoomMap(entity, part)` (needs objects) ⇒ must go through a command:
`PhysicsCommands.EnterRoomMap(groupId, partId)`.
So the remaining 19 files are a **single unit**; file-by-file migration will hit the same wall again at `Inspector`.

**This cannot be finished by per-file substitution**; recommended as a standalone refactor round (needs in-game verification):

1. **Complete the command surface**: `PhysicsCommands.SeparateStage(id) → (newId, reason)`, `SetAutoStage(id, bool)`, `SetSteering(id)`, `SelectBurnNetwork(id, ...)`;
2. **Complete the query surface**: `CopyLinkedMapIds`, `CopyNetworkOptions`, `CopyRoomParts` (rooms), `TryCollectTelemetry` (aggregate of part health/maps/weapons/Δv/endurance);
3. **Switch main window state to id + snapshot**: `selected` local object → `(selectedGroupId, SpacecraftSnapshot)`, changing helper signatures to id one by one;
4. After each group of changes, run `check-architecture` + full gate; finally verify PFView in-game (selection/formation/radar/inspector/piloting panel).

Until finished, `architecture-baseline.json` continues acting as a ratchet: only allowed to decrease, never increase.

## 3n. Batch 5d (MapNavigation + PilotCamera Migration) Landed

- `MapNavigation.cs` 2→0, `PilotCamera.cs` 1→0; added `PhysicsQueries.CopyLinkedMapIds`; `ResolvePilotFollowFrame` now takes `int groupId`.
- Tests synced: `PFViewMapNavigationTests` updated to the new signature; "no engine" case changed to temporarily set `Current.Game = null`.
- Baseline 119 (19 files); verification: `test-all` 12/12, mutations 34/34, determinism `C9D5A2FA…` (3,276,800 B).
- Pitfall 1: changed signature without updating tests ⇒ test project failed to compile, `test-all` red in 3.5 s (**rebuild the test project first**).
- Pitfall 2: `--no-build` ran a stale test DLL left behind by mutation checking ⇒ false red on `PartRepairTests`.
- Cumulative cleared to zero: Piloting / Feedback / RadarSweep / MapNavigation / PilotCamera; 19 files / 119 references remain.

## 4. git State

- Staged: `R 684` (moves), ` M 16` (csproj/tools/test sources/DLL, unstaged).
- Untracked: 11 items (including `DesignNotes/`, `PF-FullEdition-Staging/`, etc., unchanged).
- **Uncommitted** (per rule, committed by the user).

## 5. Next Steps (Per Plan)

- ~~**Batch 2**: `PhysicsEngine/Api/` snapshot surface~~ ✅ landed (see §3b).
- **Batch 3**: `SpaceEntityGroup` concept split — ~~3a `ThrustAxis`~~ / ~~3b PowerThermal~~ ✅ landed (see §3c);
  remaining **3c Propulsion → 3d Attitude → 3e Sensors** (derived quantities into `Derived/`).
- **Batch 4**: `SpaceGameComp` → orchestrator + step services.
- **Batch 5**: migrate PFView to snapshots + `tools/check-architecture.ps1` gate (outside the shell, referencing non-`Api/` types is forbidden).

## 6. Rollback

Sources: copy `_backups/.../Source/` back over the repo (or `git restore --source=HEAD --staged --worktree` + remove untracked new directories).
Artifact: copy `1.7/Assemblies/PioneerFrameworkLite.dll` from the snapshot back to the repo → `Deploy-LiteToGame.ps1 -Version 1.7`.
