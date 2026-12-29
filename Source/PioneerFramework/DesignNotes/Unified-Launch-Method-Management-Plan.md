> [English Translation](#english-translation)

# 统一发射方式管理规划（火箭：原版 TransportPod / PFL 入轨）

> 日期：2026-08-21
> 状态：已按用户审查意见定稿并进入实现
> 目标：把当前“火箭自带原版发射”和“发射台调试直发”合并成一套统一入口，并向玩家提供发射方式选择。
>
> **用户决定**
> 1. 口袋地图不在发射时处理；是否生成口袋地图应在“设计航天器”阶段区分“航天舱室 / 普通运输仓”。当前设计界面缺失，该项暂缓，仅记录此设计。
> 2. 剩余三点按建议执行：记住上次选择、原版模式使用原版条件、使用独立发射窗口。

---

## 1. 背景与问题

当前 PFL 的火箭存在两条互不联通的发射路径：

1. **点选火箭 → 原版 TransportPod 发射**
   - 火箭 Def 带 `CompProperties_Launchable_TransportPod` + `CompProperties_Transporter`。
   - 走 RimWorld 原版 `CompLaunchable`：选择世界目标，消耗燃料，作为运输舱发射到原版地格。
   - 这条路径不会创建 PFL `SpaceEntity`，也不会把舱内口袋地图带到轨道。

2. **点选发射台 → PFL 调试直发**
   - `CompAssemblyPad` 提供“直接发射 (调试)”按钮。
   - 走 `LaunchService.LaunchFromGround`，生成 `SpaceEntity` + 口袋地图 + 入轨机动。
   - 但是按钮是调试级，没有正式 UI、没有发射方式选择、没有和火箭自身的原版发射入口统一。

因此需要一个**统一发射管理器**：

- 所有 PFL 建造的火箭都从同一个入口发射；
- 入口上可选择“原版发射”或“PFL 入轨发射”；
- 两种方式共用设计、状态、燃料/条件校验、离港特效、回收逻辑；
- 避免玩家误用原版发射导致 PFL 轨道实体/舱内地图丢失。

---

## 2. 目标

1. 提供统一发射 API，任何调用方（火箭 Gizmo、发射台 Gizmo、未来 DMS:NF 接入点）都走同一入口。
2. 玩家在发射时能明确选择：
   - **原版 TransportPod 发射**：发射到世界地图地格/原版运输舱流程。
   - **PFL 入轨发射**：生成 `SpaceEntity`，携带舱内口袋地图进入轨道。
3. 发射方式可持久化，至少能为当前火箭/发射台记住上次选择。
4. 不破坏非 PFL 火箭的原版发射能力。
5. 离港特效、助推器回收、发射台状态机在两种模式下都正确触发。

---

## 3. 现状梳理

| 模块 | 现状 | 问题 |
|------|------|------|
| `CompAssemblyPad` | 状态机：空闲/设计中/建造中/已完工；有调试直发 | 没有正式发射入口，没有方式选择 |
| `Building_AssemblyPad` | 实现 `INotifyLaunchableLaunch` | 只在原版发射后触发 FX/回收，不负责状态复位 |
| `CompLaunchable` | 原版发射 Gizmo 直接出现在火箭上 | 与 PFL 发射入口并列，玩家容易走错路径 |
| `LaunchService` | PFL 入轨核心，`LaunchFromGround` | 已是正式形态，但缺少 UI/方式路由 |
| `CompRocketPocketMap` | 已能生成/关联舱内地图 | 未参与发射方式选择 |

---

## 4. 方案概述

### 4.1 新增发射方式枚举

```csharp
public enum RocketLaunchMode
{
    VanillaTransportPod, // 原版：世界地格运输舱发射
    PflOrbit             // PFL：生成轨道实体 + 舱内地图入轨
}
```

### 4.2 核心：统一发射管理器

新增 `RocketLaunchManager`（建议放在 `PioneerFramework.Launch`），作为唯一发射入口。

对外只暴露：

```csharp
public static class RocketLaunchManager
{
    // 当前火箭是否属于 PFL 统一管理范围
    public static bool IsManagedRocket(Thing rocket);

    // 获取发射上下文（火箭、发射台、设计、舱内地图、燃料等）
    public static bool TryGetLaunchContext(Thing rocket, out RocketLaunchContext context);

    // 查询某方式是否可发射，返回原因列表
    public static List<string> GetLaunchBlockReasons(RocketLaunchContext ctx, RocketLaunchMode mode);

    // 打开统一发射窗口（由 Gizmo 调用）
    public static void OpenLaunchDialog(Thing rocket);

    // 执行指定方式发射
    public static bool TryLaunch(Thing rocket, RocketLaunchMode mode);
}
```

`RocketLaunchContext` 为快照/引用集合：

```csharp
public class RocketLaunchContext
{
    public Thing Rocket;
    public CompAssemblyPad Pad;
    public RocketDesignSpec Spec;
    public Map PocketMap;
    public CompLaunchable VanillaLaunchable;
    public CompRocketPocketMap PocketMapComp;
}
```

### 4.3 统一入口位置

- **火箭 Gizmo**：给 PFL 火箭新增“发射…”Gizmo，替代/隐藏原版 `CompLaunchable` 的发射 Gizmo。
- **发射台 Gizmo**：`CompAssemblyPad` 的“发射…”按钮也调用同一个 `RocketLaunchManager.OpenLaunchDialog`。
- 两处入口最终都打开同一个发射窗口，不再保留“调试直发”作为唯一正式入口。

### 4.4 屏蔽原版发射 Gizmo 的范围

只屏蔽 **PFL 管理范围内的火箭**，判断依据：

- 火箭上存在 `CompRocketPocketMap`；或
- 火箭位于带 `CompAssemblyPad` 的发射台上；或
- 火箭由 PFL 总装流程建造（`RocketDesignSpec` 可追溯）。

非 PFL 火箭、原版运输舱保持原版发射逻辑不变。

实现方式：

- Harmony Patch `CompLaunchable.CompGetGizmosExtra`，对 PFL 管理火箭过滤掉原版“发射”相关 Gizmo；
- 或者不屏蔽，而是通过 Comps 排序/交互让玩家优先看到统一入口。**推荐前者**，避免双入口误操作。

---

## 5. 发射窗口交互设计

### 5.1 窗口内容

建议新增 `Dialog_RocketLaunch`，第一版只做功能可用：

- 火箭信息：型号、框架尺寸、燃料、载荷、舱内人员数。
- 状态检查：
  - PFL 模式：推进器、燃料、控制台、密封舱室。
  - 原版模式：使用 `CompLaunchable.CanLaunch` 的燃料/装载/连接燃料口检查。
- 发射方式选择：
  - 原版 TransportPod 发射（说明：飞往世界地格，不生成 PFL 轨道实体）
  - PFL 入轨发射（说明：生成轨道实体，舱内地图随火箭入轨）
- 确认按钮：
  - 原版模式 → 关闭窗口并调用 `CompLaunchable.StartChoosingDestination`，由原版世界目标选择流程接管。
  - PFL 模式 → 直接调用 `RocketLaunchManager.TryLaunch(ctx, RocketLaunchMode.PflOrbit)`。

### 5.2 默认方式

- PFL 总装建造的火箭默认 `PflOrbit`。
- 玩家可在窗口中临时切换，也可在发射台/火箭上保存偏好。
- `CompAssemblyPad` 持久化 `RocketLaunchMode`，读档后恢复。

---

## 6. 两种发射路径的职责划分

### 6.1 原版 TransportPod 路径

流程：

1. `RocketLaunchManager.TryLaunch(VanillaTransportPod)`
2. 确认火箭可发射、燃料足够、连接燃料口。
3. 调用 `CompLaunchable.StartChoosingDestination()` 进入原版世界目标选择。
4. `CompLaunchable.TryLaunch` 成功后：
   - `Building_AssemblyPad.Notify_LaunchableLaunched` 继续负责发射特效/助推器回收。
   - 由管理器（或 Harmony 补丁）把 `CompAssemblyPad` 状态复位为 `Idle`，清理设计/舱内地图引用。

注意：

- 原版发射不会创建 PFL `SpaceEntity`。
- 如果玩家已生成 PFL 舱内口袋地图，选择原版发射时需要明确处置：优先提示“舱内地图不会随原版发射入轨”，并允许玩家选择**保留**或**销毁**。规划建议：默认销毁，避免孤立地图；后续可支持“原版发射也携带舱内内容”的扩展。

### 6.2 PFL 入轨路径

流程：

1. `RocketLaunchManager.TryLaunch(PflOrbit)`
2. 执行现有 `RocketLaunchConditions.Validate`。
3. 调用 `LaunchService.LaunchFromGround` 或新封装的正式入口。
4. 成功后：
   - 生成/关联 `SpaceEntity` + `SpaceEntityGroup`；
   - 复用/生成舱内口袋地图；
   - 注入虚拟推进；
   - 执行两段式圆轨化；
   - 地面火箭销毁，发射台保留并回 `Idle`。

---

## 7. 发射台状态机整合

建议保留现有状态，新增一个瞬时“发射中”仅用于 UI 防重复点击/进度显示：

```
Idle -> Designing -> Building -> Completed -> Idle
                        |              |
                        +--- 发射中 ---+
```

- 两种模式发射成功后都应把发射台回 `Idle`。
- 原版发射成功通过 `INotifyLaunchableLaunch` 或 `CompLaunchable.TryLaunch` 后回调，由管理器清状态。
- PFL 发射失败时保持 `Completed`，保留舱内地图供玩家修复后重试。

---

## 8. 存档与兼容

需要新增/扩展存档字段：

- `CompAssemblyPad`：`RocketLaunchMode`（默认 `PflOrbit`）。
- `CompRocketPocketMap`：无新增必要，已有地图 ID。
- `RocketLaunchManager` 无全局状态，不需要独立存档。

兼容性：

- 旧存档没有 `RocketLaunchMode` 字段时，默认按 `PflOrbit` 处理。
- 非 PFL 火箭完全不走新管理器，原版发射不变。
- 后续 DMS:NF 火箭可通过挂 `CompRocketPocketMap` / 关联发射台自动纳入统一管理。

---

## 9. 实施步骤（建议拆分）

| # | 内容 | 说明 |
|---|------|------|
| 1 | 定义 `RocketLaunchMode` + `RocketLaunchContext` + `RocketLaunchManager` 骨架 | 先冻结 API，便于后续接入 |
| 2 | 火箭/发射台统一“发射…”Gizmo | 接管入口，但仍可先只支持 PFL 模式 |
| 3 | Harmony 屏蔽 PFL 火箭的原版发射 Gizmo | 避免双入口 |
| 4 | 实现 `Dialog_RocketLaunch` 方式选择窗口 | 第一版简单列表 + 确认 |
| 5 | 接通原版路径：`CompLaunchable.StartChoosingDestination` + 状态复位 | 保留原版玩法 |
| 6 | 接通 PFL 路径：复用 `LaunchService.LaunchFromGround` | 正式化调试按钮 |
| 7 | 两种模式共用 FX / 回收 / 地图处置 | 消除副作用 |
| 8 | 存档 `RocketLaunchMode` + 旧档兼容 | 后续验证 |
| 9 | 测试与验证 | 编译、进游戏、两种模式各跑一遍 |

---

## 10. 实现状态（2026-08-21 执行中）

已落地：

- `RocketLaunchMode` / `RocketLaunchContext` / `RocketLaunchManager`。
- `Dialog_RocketLaunch` 独立发射方式选择窗口。
- 火箭“发射…”与发射台“发射…”统一入口。
- Harmony 隐藏 PFL 管理火箭的原版发射 Gizmo。
- `CompAssemblyPad` 持久化 `LaunchMode`（默认 PFL 入轨）。
- 原版模式使用原版 `CompLaunchable.CanLaunch` 条件；
- PFL 模式使用 `RocketLaunchConditions`。
- 原版发射成功后发射台状态复位。

暂缓设计（用户决定）：

- 口袋地图的生成/类型区分（航天舱室 vs 普通运输仓）应放入将来的“设计航天器”界面；当前不在发射时才处理。
- 原版发射时对已生成舱内地图的处置策略，等待设计界面确定舱室类型后再定。

## 11. 决策记录

1. **记住上次选择**：已确认并实现。`CompAssemblyPad` 持久化 `RocketLaunchMode`，默认 `PflOrbit`。
2. **原版模式条件**：已确认并实现。原版模式只按原版 `CompLaunchable.CanLaunch`；PFL 模式按 `RocketLaunchConditions`。
3. **发射窗口**：已确认并实现。使用独立 `Dialog_RocketLaunch`。
4. **口袋地图生成/舱室类型**：用户决定不在发射时处理，应放到将来的“设计航天器”界面区分“航天舱室 / 普通运输仓”。当前暂缓。
5. **原版发射时已生成地图的处置**：待设计界面确定舱室类型后再定，当前不销毁、不迁移。

---

## English Translation

# Unified Launch Method Management Plan (Rocket: Vanilla TransportPod / PFL Orbit)

> Date: 2026-08-21
> Status: Finalized per user review feedback and entering implementation
> Goal: Merge the current "vanilla launch built into rocket" and "launch pad debug direct launch" into a single unified entry point, and offer players a choice of launch method.
>
> **User Decisions**
> 1. Pocket maps are not handled at launch time; whether to generate a pocket map should be decided during the "design spacecraft" phase by distinguishing "spacecraft cabin / ordinary transport pod". The design UI is currently missing, so this item is deferred and recorded here only.
> 2. Follow recommendations for the remaining three points: remember last choice, vanilla mode uses vanilla conditions, and use a standalone launch dialog.

---

## 1. Background and Problem

Current PFL rockets have two disconnected launch paths:

1. **Select rocket → Vanilla TransportPod launch**
   - Rocket Def includes `CompProperties_Launchable_TransportPod` + `CompProperties_Transporter`.
   - Uses RimWorld vanilla `CompLaunchable`: choose world target, consume fuel, launch as a transport pod to a vanilla world tile.
   - This path does not create a PFL `SpaceEntity`, nor does it carry the interior pocket map into orbit.

2. **Select launch pad → PFL debug direct launch**
   - `CompAssemblyPad` exposes a "直接发射 (调试)" (Direct Launch (Debug)) button.
   - Calls `LaunchService.LaunchFromGround`, creating `SpaceEntity` + pocket map + orbital insertion maneuver.
   - However, the button is debug-grade, with no formal UI, no launch method selector, and not unified with the rocket's own vanilla launch entry point.

Therefore a **unified launch manager** is needed:

- All PFL-built rockets launch from the same entry point;
- The entry point lets players choose "Vanilla launch" or "PFL orbital launch";
- Both modes share design, state, fuel/condition checks, departure FX, and recovery logic;
- Prevents players from accidentally using vanilla launch and losing their PFL orbital entity / interior map.

---

## 2. Goals

1. Provide a unified launch API so any caller (rocket Gizmo, launch pad Gizmo, future DMS:NF integration) goes through the same entry point.
2. Let players explicitly choose at launch:
   - **Vanilla TransportPod launch**: launch to a world map tile / vanilla transport pod flow.
   - **PFL orbital launch**: create `SpaceEntity` and carry the interior pocket map into orbit.
3. Persist launch mode, at least remembering the last choice for the current rocket/launch pad.
4. Do not break vanilla launch capability for non-PFL rockets.
5. Departure FX, booster recovery, and launch pad state machine all trigger correctly in both modes.

---

## 3. Current State Inventory

| Module | Current State | Issue |
|------|------|------|
| `CompAssemblyPad` | State machine: idle / designing / building / completed; has debug direct launch | No formal launch entry, no mode selector |
| `Building_AssemblyPad` | Implements `INotifyLaunchableLaunch` | Only triggers FX/recovery after vanilla launch; does not reset state |
| `CompLaunchable` | Vanilla launch Gizmo appears directly on rocket | Coexists with PFL launch entry; players can easily click the wrong path |
| `LaunchService` | PFL orbital core, `LaunchFromGround` | Already in formal shape, but lacks UI / mode routing |
| `CompRocketPocketMap` | Can already generate/link interior map | Does not participate in launch mode selection |

---

## 4. Solution Overview

### 4.1 New Launch Mode Enum

```csharp
public enum RocketLaunchMode
{
    VanillaTransportPod, // 原版：世界地格运输舱发射
    PflOrbit             // PFL：生成轨道实体 + 舱内地图入轨
}
```

### 4.2 Core: Unified Launch Manager

Add `RocketLaunchManager` (recommended in `PioneerFramework.Launch`) as the single launch entry point.

Expose publicly only:

```csharp
public static class RocketLaunchManager
{
    // 当前火箭是否属于 PFL 统一管理范围
    public static bool IsManagedRocket(Thing rocket);

    // 获取发射上下文（火箭、发射台、设计、舱内地图、燃料等）
    public static bool TryGetLaunchContext(Thing rocket, out RocketLaunchContext context);

    // 查询某方式是否可发射，返回原因列表
    public static List<string> GetLaunchBlockReasons(RocketLaunchContext ctx, RocketLaunchMode mode);

    // 打开统一发射窗口（由 Gizmo 调用）
    public static void OpenLaunchDialog(Thing rocket);

    // 执行指定方式发射
    public static bool TryLaunch(Thing rocket, RocketLaunchMode mode);
}
```

`RocketLaunchContext` is a snapshot/reference bundle:

```csharp
public class RocketLaunchContext
{
    public Thing Rocket;
    public CompAssemblyPad Pad;
    public RocketDesignSpec Spec;
    public Map PocketMap;
    public CompLaunchable VanillaLaunchable;
    public CompRocketPocketMap PocketMapComp;
}
```

### 4.3 Unified Entry Locations

- **Rocket Gizmo**: Add a "发射…" (Launch…) Gizmo to PFL rockets, replacing/hiding the vanilla `CompLaunchable` launch Gizmo.
- **Launch pad Gizmo**: `CompAssemblyPad`'s "发射…" button also calls the same `RocketLaunchManager.OpenLaunchDialog`.
- Both entries open the exact same launch dialog, eliminating "debug direct launch" as the only formal entry.

### 4.4 Scope for Hiding Vanilla Launch Gizmo

Hide ONLY for **rockets within PFL management scope**, determined by:

- Rocket has `CompRocketPocketMap`; or
- Rocket sits on a launch pad with `CompAssemblyPad`; or
- Rocket was built via the PFL assembly flow (traceable `RocketDesignSpec`).

Non-PFL rockets and vanilla transport pods keep unchanged vanilla launch behavior.

Implementation:

- Harmony Patch `CompLaunchable.CompGetGizmosExtra` to filter out vanilla "Launch" Gizmos for PFL-managed rockets;
- Or do not hide, instead using Comp ordering/UX to steer players toward the unified entry. **The former is recommended** to prevent accidental dual-entry clicks.

---

## 5. Launch Dialog Interaction Design

### 5.1 Dialog Contents

Add `Dialog_RocketLaunch`, keeping v1 strictly functional:

- Rocket info: model, frame size, fuel, payload, crew count inside.
- Status checks:
  - PFL mode: thrusters, fuel, console, sealed cabin.
  - Vanilla mode: uses `CompLaunchable.CanLaunch` checks for fuel / loading / connected fueling port.
- Launch mode selector:
  - Vanilla TransportPod launch (description: flies to world tile, does not create a PFL orbital entity)
  - PFL orbital launch (description: creates orbital entity, interior map enters orbit with rocket)
- Confirm button:
  - Vanilla mode → closes dialog and calls `CompLaunchable.StartChoosingDestination`, handing off to vanilla world-target selection.
  - PFL mode → directly calls `RocketLaunchManager.TryLaunch(ctx, RocketLaunchMode.PflOrbit)`.

### 5.2 Default Mode

- Rockets built via PFL assembly default to `PflOrbit`.
- Players can switch temporarily in the dialog or save a preference on the pad/rocket.
- `CompAssemblyPad` persists `RocketLaunchMode`, restored on load.

---

## 6. Responsibility Split Between Launch Paths

### 6.1 Vanilla TransportPod Path

Flow:

1. `RocketLaunchManager.TryLaunch(VanillaTransportPod)`
2. Verify rocket can launch, sufficient fuel, connected fueling port.
3. Call `CompLaunchable.StartChoosingDestination()` to enter vanilla world targeting.
4. After `CompLaunchable.TryLaunch` succeeds:
   - `Building_AssemblyPad.Notify_LaunchableLaunched` continues handling launch FX / booster recovery.
   - Manager (or Harmony patch) resets `CompAssemblyPad` state to `Idle`, clearing design / pocket map references.

Notes:

- Vanilla launch does not create a PFL `SpaceEntity`.
- If the player has already generated a PFL interior pocket map, vanilla launch needs explicit handling: prompt "interior map will not enter orbit with vanilla launch" and allow choosing **keep** or **destroy**. Plan recommendation: default destroy to avoid orphaned maps; future extension can carry interior contents on vanilla launches too.

### 6.2 PFL Orbital Path

Flow:

1. `RocketLaunchManager.TryLaunch(PflOrbit)`
2. Run existing `RocketLaunchConditions.Validate`.
3. Call `LaunchService.LaunchFromGround` or a newly wrapped formal entry.
4. On success:
   - Create/link `SpaceEntity` + `SpaceEntityGroup`;
   - Reuse/generate interior pocket map;
   - Inject virtual propulsion;
   - Run two-stage circularization;
   - Ground rocket destroyed; launch pad kept and reset to `Idle`.

---

## 7. Launch Pad State Machine Integration

Keep existing states, adding a transient "Launching" state solely for double-click prevention / progress display:

```
Idle -> Designing -> Building -> Completed -> Idle
                        |              |
                        +--- 发射中 ---+
```

- Both modes reset the launch pad to `Idle` on successful launch.
- Vanilla launch success invokes `INotifyLaunchableLaunch` or post-`CompLaunchable.TryLaunch` callback so the manager clears state.
- On PFL launch failure, stay in `Completed` and keep the pocket map so the player can fix and retry.

---

## 8. Saves and Compatibility

Save fields to add / extend:

- `CompAssemblyPad`: `RocketLaunchMode` (default `PflOrbit`).
- `CompRocketPocketMap`: no new fields needed; already has map ID.
- `RocketLaunchManager` has no global state and needs no separate save data.

Compatibility:

- Old saves without `RocketLaunchMode` default to `PflOrbit`.
- Non-PFL rockets bypass the new manager completely; vanilla launches unchanged.
- Future DMS:NF rockets are automatically brought under unified management by attaching `CompRocketPocketMap` / linking a launch pad.

---

## 9. Implementation Steps (Suggested Breakdown)

| # | Item | Description |
|---|------|------|
| 1 | Define `RocketLaunchMode` + `RocketLaunchContext` + `RocketLaunchManager` skeleton | Freeze API first for easier downstream integration |
| 2 | Unified "发射…" Gizmo on rocket / launch pad | Take over entry point; can support PFL mode only initially |
| 3 | Harmony hide vanilla launch Gizmo on PFL rockets | Prevent dual entries |
| 4 | Implement `Dialog_RocketLaunch` mode selector dialog | Simple v1 list + confirm |
| 5 | Wire vanilla path: `CompLaunchable.StartChoosingDestination` + state reset | Preserve vanilla gameplay |
| 6 | Wire PFL path: reuse `LaunchService.LaunchFromGround` | Formalize debug button |
| 7 | Share FX / recovery / map disposal between both modes | Eliminate side effects |
| 8 | Save `RocketLaunchMode` + legacy save compatibility | Verify afterward |
| 9 | Testing and verification | Build, enter game, run both modes once each |

---

## 10. Implementation Status (2026-08-21 In Progress)

Landed:

- `RocketLaunchMode` / `RocketLaunchContext` / `RocketLaunchManager`.
- `Dialog_RocketLaunch` standalone launch mode selector dialog.
- Unified "发射…" entry on rocket and launch pad.
- Harmony hides vanilla launch Gizmo for PFL-managed rockets.
- `CompAssemblyPad` persists `LaunchMode` (default PFL orbit).
- Vanilla mode uses vanilla `CompLaunchable.CanLaunch` conditions;
- PFL mode uses `RocketLaunchConditions`.
- Launch pad state resets after successful vanilla launch.

Deferred design (user decision):

- Pocket map generation / type distinction (spacecraft cabin vs ordinary transport pod) goes into the future "design spacecraft" UI; no longer handled at launch time.
- Disposal policy for already-generated interior maps during vanilla launch waits until cabin types are defined in the design UI.

## 11. Decision Log

1. **Remember last choice**: Confirmed and implemented. `CompAssemblyPad` persists `RocketLaunchMode`, default `PflOrbit`.
2. **Vanilla mode conditions**: Confirmed and implemented. Vanilla mode checks only vanilla `CompLaunchable.CanLaunch`; PFL mode checks `RocketLaunchConditions`.
3. **Launch dialog**: Confirmed and implemented. Uses standalone `Dialog_RocketLaunch`.
4. **Pocket map generation / cabin type**: User decided not to handle at launch time; belongs in the future "design spacecraft" UI distinguishing "spacecraft cabin / ordinary transport pod". Currently deferred.
5. **Disposal of generated map on vanilla launch**: To be decided once cabin types are finalized in the design UI; currently neither destroyed nor migrated.
