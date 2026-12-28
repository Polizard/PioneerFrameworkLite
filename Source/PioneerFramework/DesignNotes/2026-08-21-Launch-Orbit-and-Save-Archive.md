> [English Translation](#english-translation)

# 2026-08-21 发射入轨与存档完善归档

> 分支：migration/dmsnf-to-pfl
> 状态：已完成本阶段开发与验证，等待后续正式化/扩展。

## 本阶段完成内容

### 1. 发射台总装流程

- 发射台燃料口改为返回中心格。
- 可建造区域恢复为中心 3×3。
- 基础火箭、基础可回收火箭占地改为 3×3。
- 建造流程改为原版 Blueprint：
  - 确认设计 → 生成 Blueprint；
  - pawn 先搬运建材；
  - 建材到位后转为 Frame；
  - 施工完成生成已完工火箭。
- 新增 `CompRocketBlueprint`，在 Blueprint 阶段携带 `RocketDesignSpec`。
- 新增 `BlueprintMakeSolidThingPatch`，Blueprint 转 Frame 时移交设计数据。
- 新增 `FrameCompleteConstructionPatch`，正常施工完成后通知发射台进入 `Completed`。
- “标记完工”调试 Gizmo 现在真正调用 `Frame.CompleteConstruction`。

### 2. 发射入轨

- 新增 `RocketLaunchConditions`：
  - 硬校验：推进器、燃料；
  - 人员校验：控制台、密封舱室（调试模式可跳过）。
- 新增 `CompRocketConsole`，供 DMS:NF 正式控制台接入。
- 发射入轨改为正式两段式圆轨化：
  - 发射后进入 92% 圆轨速度插入轨道；
  - 调用 `SpaceGameComp.BeginCircularize`；
  - 真实消耗化学工质。
- `LaunchService.ConfigureRocketPropulsion` 按 `RocketDesignSpec` 注入虚拟推进。

### 3. 存档（LA-18 部分）

- `SpaceMapComp` 持久化：
  - `RocketDesignSpec`；
  - 虚拟推进引擎参数；
  - 虚拟燃料当前存量与容量。
- 保存时自动同步虚拟燃料为工质向量中的真实剩余量。
- 读档后 `FinalizeInit` 重建虚拟推进。
- 读档后 `SpaceMapComp` 重新注册到 `SpaceGameComp.mapComponents`。
- `SpaceEntityGroup.GetLinkedMapComp` 与 `SpaceEntity.GetMapComp` 增加按 `MapId` 兜底查找。

### 4. 发射接口图标修复

- 燃料口图标在 PFL 总装发射台中心直接绘制原版 `FuelingPortCellMaterial`。
- 不再依赖原版“中心 + 右 1 格”的燃料口定位。
- 修复 `DrawGhost_Patch` 缺少 `[StaticConstructorOnStartup]` 的启动检查警告。

### 5. 存档失败修复

- 查明 `MapArchiveManager` 在封存/取出后把 `Scribe.saver / Scribe.loader` 置为 `null`。
- 修复为结束后恢复原始 Scribe 实例，避免后续存档/读档 NRE。

## 关键文件

- `Source/PioneerFramework/Launch/LaunchService.cs`
- `Source/PioneerFramework/Launch/RocketLaunchConditions.cs`
- `Source/PioneerFramework/Launch/CompRocketConsole.cs`
- `Source/PioneerFramework/GroundAssembly/CompAssemblyPad.cs`
- `Source/PioneerFramework/GroundAssembly/CompUnfinishedRocket.cs`
- `Source/PioneerFramework/GroundAssembly/CompRocketBlueprint.cs`
- `Source/PioneerFramework/GroundAssembly/LaunchPadUtility.cs`
- `Source/PioneerFramework/GroundAssembly/Patches/*`
- `Source/PioneerFramework/Base/MapComp/SpaceMapComp.cs`
- `Source/PioneerFramework/Base/MapComp/MapArchiveManager.cs`
- `Source/PioneerFramework/Base/Core/SpaceEntity.cs`
- `Source/PioneerFramework/Base/Core/SpaceEntityGroup.cs`
- `1.6/Defs/Things/GroundAssembly/PF_Buildings_Basic.xml`

## 后续待办

- LA-3 装配界面。
- LA-4 设计校验完善（载荷安装位/框架尺寸范围）。
- LA-8 框架拆除/取消设计。
- LA-9/10/11 口袋地图完整船体轮廓、进出口袋地图、对接预留。
- LA-13 燃料加注链路。
- LA-16/17 检修口、载荷部署。
- LA-18 剩余：发射台状态完整存档验证、检修口配置存档。
- LA-19 未来扩展。

---

## English Translation

# 2026-08-21 Launch-to-Orbit and Save/Load Refinement Archive

> Branch: migration/dmsnf-to-pfl
> Status: Development and verification for this phase are complete, pending subsequent formalization/expansion.

## Completed in This Phase

### 1. Launch Pad Final Assembly Workflow

- Changed the launch pad fueling port to return the center cell.
- Restored the buildable area to the center 3×3.
- Changed the footprint of the basic rocket and basic reusable rocket to 3×3.
- Changed the construction workflow to vanilla Blueprint:
  - Confirm design → generate Blueprint;
  - Pawns haul construction materials first;
  - Once materials arrive, it converts to a Frame;
  - Completing construction spawns the finished rocket.
- Added `CompRocketBlueprint` to carry `RocketDesignSpec` during the Blueprint stage.
- Added `BlueprintMakeSolidThingPatch` to transfer design data when a Blueprint turns into a Frame.
- Added `FrameCompleteConstructionPatch` to notify the launch pad to transition to `Completed` after normal construction finishes.
- The "Mark Complete" debug Gizmo now actually calls `Frame.CompleteConstruction`.

### 2. Launch to Orbit

- Added `RocketLaunchConditions`:
  - Hard checks: thruster, fuel;
  - Crew checks: console, sealed cabin (can be skipped in debug mode).
- Added `CompRocketConsole` for integration with the formal DMS:NF console.
- Changed launch-to-orbit to formal two-stage circularization:
  - After launch, enters an insertion orbit at 92% circular orbital velocity;
  - Calls `SpaceGameComp.BeginCircularize`;
  - Actually consumes chemical propellant.
- `LaunchService.ConfigureRocketPropulsion` injects virtual propulsion based on `RocketDesignSpec`.

### 3. Save/Load (Partial LA-18)

- `SpaceMapComp` persists:
  - `RocketDesignSpec`;
  - Virtual propulsion engine parameters;
  - Current virtual fuel amount and capacity.
- Automatically syncs virtual fuel to the actual remaining amount in the propellant vector when saving.
- `FinalizeInit` rebuilds virtual propulsion after loading a save.
- `SpaceMapComp` re-registers with `SpaceGameComp.mapComponents` after loading a save.
- Added fallback lookup by `MapId` in `SpaceEntityGroup.GetLinkedMapComp` and `SpaceEntity.GetMapComp`.

### 4. Launch Port Icon Fix

- Draws the vanilla `FuelingPortCellMaterial` directly at the center of the PFL assembly pad for the fueling port icon.
- No longer relies on the vanilla "center + 1 cell right" fueling port placement.
- Fixed the startup check warning caused by `DrawGhost_Patch` missing `[StaticConstructorOnStartup]`.

### 5. Save Failure Fix

- Identified that `MapArchiveManager` set `Scribe.saver / Scribe.loader` to `null` after archiving/restoring.
- Fixed by restoring the original Scribe instance after completion, preventing subsequent save/load NREs.

## Key Files

- `Source/PioneerFramework/Launch/LaunchService.cs`
- `Source/PioneerFramework/Launch/RocketLaunchConditions.cs`
- `Source/PioneerFramework/Launch/CompRocketConsole.cs`
- `Source/PioneerFramework/GroundAssembly/CompAssemblyPad.cs`
- `Source/PioneerFramework/GroundAssembly/CompUnfinishedRocket.cs`
- `Source/PioneerFramework/GroundAssembly/CompRocketBlueprint.cs`
- `Source/PioneerFramework/GroundAssembly/LaunchPadUtility.cs`
- `Source/PioneerFramework/GroundAssembly/Patches/*`
- `Source/PioneerFramework/Base/MapComp/SpaceMapComp.cs`
- `Source/PioneerFramework/Base/MapComp/MapArchiveManager.cs`
- `Source/PioneerFramework/Base/Core/SpaceEntity.cs`
- `Source/PioneerFramework/Base/Core/SpaceEntityGroup.cs`
- `1.6/Defs/Things/GroundAssembly/PF_Buildings_Basic.xml`

## Follow-Up TODOs

- LA-3 Assembly UI.
- LA-4 Design validation refinement (payload mount slots / frame size range).
- LA-8 Frame deconstruction / design cancellation.
- LA-9/10/11 Full hull outline in pocket map, entering/exiting pocket map, docking port reservation.
- LA-13 Fueling chain.
- LA-16/17 Maintenance hatch, payload deployment.
- LA-18 Remaining: full save/load verification of launch pad state, maintenance hatch config persistence.
- LA-19 Future extensions.
