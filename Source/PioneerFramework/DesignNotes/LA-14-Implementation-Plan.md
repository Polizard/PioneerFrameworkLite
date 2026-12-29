> [English Translation](#english-translation)

# LA-14「发射入轨」完善计划与实现记录

> 日期：2026-08-21
> 范围：TODO LA-14。目标是把「调试级瞬间入轨」升级为带条件校验、燃料/dV 消耗、正式入轨机动的最小闭环。

## 拆分

| 子项 | 内容 | 状态 |
|------|------|------|
| LA-14-1 | 发射条件校验基础设施 | ✅ 已实现：`RocketLaunchConditions`（推进器/燃料硬校验 + 控制台/封闭房间人员校验；debug 可跳过人员项） |
| LA-14-2 | Part 数据注入 SpaceMapComp（虚拟推进/储罐） | ✅ 已实现：`LaunchService.ConfigureRocketPropulsion` 按 `RocketDesignSpec.parts` 注册引擎与工质 |
| LA-14-3 | 正式入轨机动替换瞬间圆轨 | ✅ 已实现：发射后进入 92% 圆轨速度的插入轨道，调用 `SpaceGameComp.BeginCircularize` 两段式圆轨化并真实消耗工质 |
| LA-14-4 | 发射台/调试 Gizmo 接入 | ✅ 已实现：`CompAssemblyPad.TryLaunch(bool debug)`，调试 Gizmo 传 `debug=true` |
| LA-14-5 | 存档持久化（LA-18 部分） | ✅ 已实现：`SpaceMapComp` 保存 `RocketDesignSpec` 与虚拟推进参数（引擎/工质/容量），`FinalizeInit` 读档后自动重建 |
| LA-14-6 | 待办：游戏内验证 | ⬜ 待用户进游戏验证：入轨 burn 可见、工质消耗、回收/离港动画不回归 |

## 实现要点

- `RocketLaunchConditions.Validate` 始终检查「至少 1 推进器 / 燃料 > 0」；非调试模式额外检查「有人控制台 / 密封舱室」。
- `CompRocketConsole` 是 PFL 提供的控制台标记 Comp；DMS:NF 正式控制台 Def 挂载该 Comp 或命名含 Console/Control/控制台 即可被识别。
- 入轨不再 `EnterCircularOrbit` 免费置态，而是插入轨道 + `BeginCircularize`：burn 消耗 `SpaceMapComp` 中注入的化学工质，完成后由现有两段式圆轨逻辑进入 500km 圆轨。
- 发射失败（条件不满足 / 圆轨化不可行）会清理已生成的群组与口袋地图，地面火箭保留。

## 施工修复（测试反馈后追加）

| 子项 | 内容 | 状态 |
|------|------|------|
| 施工-1 | 基础火箭（建造中）pawn 不施工 | ✅ 已修复：不再直接生成空建材 Frame，改为 `GenConstruct.PlaceBlueprintForBuild` 生成原版 Blueprint，pawn 先搬运建材再施工 |
| 施工-2 | “标记完工”调试 Gizmo 无效 | ✅ 已修复：`NotifyConstructionCompleted` 改为调用 `Frame.CompleteConstruction(worker)` 真正生成已完工火箭，并通知发射台进入 `Completed` 状态 |
| 施工-3 | 正常施工完成后的回调 | ✅ 已实现：`FrameCompleteConstructionPatch`（Harmony）在 Frame 完工后通知发射台 `NotifyRocketCompleted`，状态切到 Completed |


## 测试反馈第二轮修复

| 问题 | 修复 |
|------|------|
| 发射接口（燃料供给端）图标偏移一格 | `FuelingPortUtilityPatches` 改为返回 `pad.OccupiedRect().CenterCell`，不再用 `pad.Position` |
| 可建造区域只剩偏右一格 | 同上：燃料口回到中心后，`PlaceWorker_NeedsFuelingPort` 能正确识别中心格，恢复中心 3×3 可建造 |
| 基础火箭/基础可回收火箭占地 1×1 | XML 中两个基础火箭 ThingDef 的 `<size>` 改为 `(3,3)` |

## LA-18 存档持久化说明

- `SpaceMapComp` 新增持久化：`rocketSpec`、虚拟引擎 ve/massFlow、虚拟燃料当前存量/容量。
- 保存时自动把当前虚拟燃料同步为工质向量中的真实剩余量。
- 读档后 `FinalizeInit` 重新注册虚拟推进，不依赖地图建筑。
- 发射台状态机、检修口等 LA-18 其余内容仍待后续实现。

### 读档推进源重连（LA-18 补强）

- `SpaceMapComp.FinalizeInit()` 重新注册到 `SpaceGameComp`。
- `SpaceEntityGroup.GetLinkedMapComp()` 与 `SpaceEntity.GetMapComp()` 增加按 `MapId` 兜底查找。

## 审查点

1. 调试直发仍应可用（`TryLaunch(true)`）。
2. 正式发射路径需有控制台与密封舱室；当前 PFL 未提供正式控制台 Def，由 DMS:NF 后续补齐。
3. 虚拟推进未持久化；若在入轨后存档读档，需在 LA-18 中把 `RocketDesignSpec` 存入 `SpaceMapComp` 并重建。
4. 请重点验证：确认设计后 pawn 是否开始施工；点击“标记完工 (调试)”后是否立即变为已完工火箭。

---

## English Translation

# LA-14 "Launch to Orbit" Refinement Plan and Implementation Record

> Date: 2026-08-21
> Scope: TODO LA-14. Goal: upgrade "debug-level instant orbit entry" into a minimal closed loop with condition checks, fuel/dV consumption, and a formal orbital insertion maneuver.

## Breakdown

| Sub-item | Content | Status |
|------|------|------|
| LA-14-1 | Launch condition validation infrastructure | ✅ Implemented: `RocketLaunchConditions` (hard checks for thruster/fuel + crew checks for console/enclosed room; debug can skip crew items) |
| LA-14-2 | Part data injection into SpaceMapComp (virtual propulsion/tanks) | ✅ Implemented: `LaunchService.ConfigureRocketPropulsion` registers engines and propellant according to `RocketDesignSpec.parts` |
| LA-14-3 | Replace instant circular orbit with formal orbital insertion maneuver | ✅ Implemented: after launch, enters an insertion orbit at 92% circular orbital velocity, calls `SpaceGameComp.BeginCircularize` for two-stage circularization and actually consumes propellant |
| LA-14-4 | Launch pad / debug Gizmo integration | ✅ Implemented: `CompAssemblyPad.TryLaunch(bool debug)`, debug Gizmo passes `debug=true` |
| LA-14-5 | Save persistence (partial LA-18) | ✅ Implemented: `SpaceMapComp` saves `RocketDesignSpec` and virtual propulsion parameters (engine/propellant/capacity), `FinalizeInit` auto-rebuilds after load |
| LA-14-6 | TODO: In-game verification | ⬜ Pending user in-game verification: insertion burn visible, propellant consumption, no regression in recovery/departure animation |

## Implementation Highlights

- `RocketLaunchConditions.Validate` always checks "at least 1 thruster / fuel > 0"; non-debug mode additionally checks "manned console / sealed cabin".
- `CompRocketConsole` is the console marker Comp provided by PFL; formal DMS:NF console Defs can be recognized by attaching this Comp or having a name containing Console/Control/控制台.
- Orbit insertion no longer sets state for free via `EnterCircularOrbit`; instead it inserts into orbit + `BeginCircularize`: the burn consumes chemical propellant injected into `SpaceMapComp`, and upon completion the existing two-stage circularization logic enters a 500km circular orbit.
- On launch failure (conditions not met / circularization infeasible), the spawned group and pocket map are cleaned up, and the ground rocket is preserved.

## Construction Fixes (Added After Test Feedback)

| Sub-item | Content | Status |
|------|------|------|
| Construction-1 | Pawns do not build the Basic Rocket (under construction) | ✅ Fixed: no longer spawns an empty-material Frame directly; changed to `GenConstruct.PlaceBlueprintForBuild` to spawn a vanilla Blueprint so pawns haul materials before building |
| Construction-2 | "Mark Complete" debug Gizmo had no effect | ✅ Fixed: `NotifyConstructionCompleted` changed to call `Frame.CompleteConstruction(worker)` to actually spawn the finished rocket and notify the launch pad to enter the `Completed` state |
| Construction-3 | Callback after normal construction finishes | ✅ Implemented: `FrameCompleteConstructionPatch` (Harmony) notifies the launch pad `NotifyRocketCompleted` after the Frame completes, switching state to Completed |

## Test Feedback Round 2 Fixes

| Issue | Fix |
|------|------|
| Launch port (fuel supply side) icon offset by one cell | `FuelingPortUtilityPatches` changed to return `pad.OccupiedRect().CenterCell` instead of `pad.Position` |
| Buildable area reduced to only one cell offset to the right | Same as above: once the fueling port returns to the center, `PlaceWorker_NeedsFuelingPort` correctly recognizes the center cell, restoring the center 3×3 buildable area |
| Basic rocket / basic reusable rocket footprint is 1×1 | Changed `<size>` of both basic rocket ThingDefs in XML to `(3,3)` |

## LA-18 Save Persistence Notes

- `SpaceMapComp` added persistence for: `rocketSpec`, virtual engine ve/massFlow, current virtual fuel amount/capacity.
- On save, automatically syncs current virtual fuel to the actual remaining amount in the propellant vector.
- On load, `FinalizeInit` re-registers virtual propulsion without depending on map buildings.
- The remaining LA-18 items such as the launch pad state machine and maintenance hatch are still pending future implementation.

### Post-Load Propulsion Source Reconnection (LA-18 Hardening)

- `SpaceMapComp.FinalizeInit()` re-registers with `SpaceGameComp`.
- `SpaceEntityGroup.GetLinkedMapComp()` and `SpaceEntity.GetMapComp()` add fallback lookup by `MapId`.

## Review Points

1. Debug direct launch should remain usable (`TryLaunch(true)`).
2. The formal launch path requires a console and a sealed cabin; PFL currently does not provide a formal console Def, to be added later by DMS:NF.
3. Virtual propulsion was previously not persisted; if saving/loading after orbit insertion, `RocketDesignSpec` must be stored in `SpaceMapComp` and rebuilt in LA-18.
4. Please focus verification on: whether pawns start building after confirming the design; whether clicking "Mark Complete (Debug)" immediately turns it into a completed rocket.
