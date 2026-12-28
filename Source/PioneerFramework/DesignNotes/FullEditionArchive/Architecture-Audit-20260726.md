> [English Translation](#english-translation)

# PioneerFramework 架构审计

> 审计日期：2026-07-26
> 审计范围：全项目源码
> 目的：找出真实存在的架构问题，不分轻重，一个不放过

---

## 严重问题（Bug / 会导致错误行为）

### 1. PFView 轨道绘制二次缩放

**文件**: `Source/PioneerFramework/PFView/MainTabWindow_PFView.cs`  
**位置**: `DrawOrbitLinesGL` 方法（约 L946-L955）

轨道点数据从 `GetOrbitPathUnity` 获取时已经是 Unity 单位（内部已乘 `UnitsPerMeter = 1/50000`），但在 `WorldToView` 中又被乘了一次 `MetersToView = 0.1`。同一个量被两个不同的缩放因子处理，产生错误渲染结果。

```csharp
// 问题代码示例
Vector3 a = WorldToView(new DVector3(
    pts[i].x * SpaceConstants.MetersPerUnit, ...
// pts[i] 已经是 Unity 单位，又乘了一次 MetersPerUnit
// WorldToView 内部又乘了 MetersToView，三重缩放
```

**根因**: 坐标链中 "米→Unity" 的转换分散在多个位置，缺少统一入口。

### 2. 两个 3D 视图缩放因子不统一

| 视图 | 常量 | 1 Unity = |
|------|------|-----------|
| `MainTabWindow_PFView` | `MetersToView = 0.1` | 10m |
| `Window_SpaceBattleView3D` | `SpaceConstants.UnitsPerMeter` | 50,000m |

两处相差 **5000 倍**。同一飞船在两个视图中渲染尺寸完全不同。这不是功能不完整，是两个视图各自定义了独立的缩放常量，从未统一。

### 3. Morton3D 越界静默返回 0

**文件**: `Source/PioneerFramework/SpatialIndexing/Morton3D.cs`  
**位置**: `Encode` 方法（L21）

```csharp
if (x < 0 || x >= MAX_DIM || y < 0 || y >= MAX_DIM || z < 0 || z >= MAX_DIM)
    return 0;
```

坐标越界时不报错，返回 0（原点格子）。多个越界的 Part 会被压缩到同一个格子，产生幽灵碰撞。这是调试噩梦——错误只在特定飞船尺寸和射弹轨迹下才会触发。

**建议**: 至少加 `Log.Warning`，最好在构建 Morton grid 时就拒绝越界的 Part。

---

## 高优先级问题（设计缺陷 / 会导致长期维护成本）

### 4. DVector3 隐式转换到 Vector3

**文件**: `Source/PioneerFramework/Base/Core/DVector3.cs`  
**位置**: L81

```csharp
public static implicit operator Vector3(DVector3 v)
```

双精度是整个坐标系统的核心设计目标，但这个隐式转换让任何地方都可以无警告地将 DVector3 截断为单精度。编译器不会帮你找到这些精度泄漏点。

**实际影响**: `TargetingSystem.EngageTarget` 中位置被直接 cast 到 `float`，在 10^9 米尺度上引入 ~64m 量化误差。

**建议**: 删除隐式转换，改为显式方法 `ToVector3()` 或 `ToVector3Precise()`，强制调用方明确表示接受精度损失。

### 5. 战斗缓存 CombatCache 在战斗期间从不更新

**文件**: `Source/PioneerFramework/Base/Game/TimeScaleManager.cs`  
**位置**: `InitializeCombatCacheIfNeeded`（L324）

进入 Combat 模式时计算一次加速度和急动度，存入 `PhysicsStateCache`。整个战斗期间——无论飞船如何机动变轨——缓存值不变。插值用的是进入战斗瞬间的加速度，随时间越插越歪。

**建议**: 每次物理步进时重新计算缓存，或改用不依赖缓存的插值方案。

### 6. `OrbitMath.GetWorldDeltaV` 不接受 `mu` 参数

**文件**: `Source/PioneerFramework/Base/Orbital/OrbitMath.cs`  
**位置**: `GetWorldDeltaV` 方法

该方法计算 R/T/N 基向量时硬编码使用 `OrbitMath.GM`（主天体的引力参数）。如果飞船绕火星飞行，调用者即使传入了火星的 GM，该方法也会用地球/太阳的 GM 来推导角动量方向。

**建议**: 给 `GetWorldDeltaV` 增加 `mu` 参数。

### 7. `SpatialGrid3D.ApplyChanges()` 是空方法

**文件**: `Source/PioneerFramework/SpatialIndexing/SpatialGrid3D.cs`  
**位置**: L171

```csharp
public void ApplyChanges()
{
    // 空实现
}
```

惰性 GC 方案（600 tick TTL + 每 tick 回收 1/20）的设计文档写得完整，但实现从未完成。粗网格在运行期间持续膨胀，从未被清理。

**建议**: 实现该方法，或如果粗网格不需要 GC（cell 数量少且固定），直接删除整个 emptyQueue 机制。

---

## 中等问题（过度工程 / 设计冗余）

### 8. RendezvousPlanner 中 AutoSweepTransfer 扫参范围可能遗漏最优解

**文件**: `Source/PioneerFramework/Base/Orbital/RendezvousPlanner.cs`

~~*(已订正：RendezvousPlanner/OrbitTransferPlanner 均有 UI 接入，Gooding Lambert 在交会规划中正常使用，非死代码。)*~~

`AutoSweepTransfer` 目前在 `departureDelay ∈ [0, 1]`（归一化到轨道周期）和 `transferTime ∈ [0.1, 2.0]`（归一化到最小转移时间）的 2D 网格上搜索最小 dV。当目标与自身在同一轨道上（相位角极小）或异面转移时，最优解可能落在这个网格之外。网格的采样密度（当前每维 20 步）也可能错过尖锐的 dV 谷值。

**建议**: 检查扫描范围是否覆盖所有合理转移场景，考虑在最小值附近局部细化。

### 9. RendezvousPlanner/OrbitTransferPlanner 的离开和到达机动使用硬编码倒计时

两个规划器使用 `executeTick = departureTick = Find.TickManager.TicksGame + delayTicks` 硬编码机动执行时刻。如果玩家在规划后暂停或变速，实际执行可能不是预期的时机。这是功能性的——队列在 displayTick 到达时执行——但缺少"距机动还有 X 秒"的用户反馈。

**建议**: 在 ManeuverQueueWindow 中显示倒数计时（已有部分实现），并添加机动到期的 UI 通知。

### 10. 时间缩放命令队列过度工程

**文件**: `Source/PioneerFramework/Base/Game/TimeScaleManager.cs`  
**规模**: 约 200 行

`Queue<TimeScaleCommand>` + 延迟执行 + `CanExecuteNow` 检查构成了一套完整的命令队列系统。实际场景中：
- 非战斗下命令立即执行，队列深度从不超过 1
- 是单生产者单消费者场景
- 可以用两个变量代替整个队列

**建议**: 简化为直接状态切换 + 一个 `pendingCommand` 字段。

### 11. ThreadSafety 目录对单线程项目过度武装

**目录**: `Source/PioneerFramework/ThreadSafety/`  
**规模**: 8 个文件、约 1000 行

包含 `RaceConditionDetector`、`FMA支持检测`、`压力测试`、`性能基准` 等。项目中唯一的并发操作是 `SpaceGameComp.UpdateAllMovements` 中的一次 `Parallel.ForEach`（标准用法，写入 `ConcurrentBag`，主线程消费，无竞态风险）。

**建议**: 删除 `RaceConditionDetector` 和相关压力测试代码。保留 FMA 检测和性能基准（可能有实际用途）。

### 12. SpatialGrid3D 和 CombatGrid 的重复模式

两个类有几乎相同的结构（Dictionary 存储 + Queue 延迟 GC + DebugPrintStats），但没有共享接口或基类。是复制粘贴衍生。

**建议**: 提取公共抽象，或如果 SpatialGrid3D 确实不需要 GC（见问题 7），则让它显式声明自己不需要 GC。

---

## 低优先级问题（命名误导 / 文档偏差）

### 13. "N 体摄动"实为限制性多体

**文件**: `Source/PioneerFramework/Base/Orbital/NBodyIntegrator.cs`

`MultiBodyAccelJerk` 只遍历主天体和主天体的卫星。其他行星和恒星的引力摄动全不算。这是"限制性 N+1 体"而非"N 体"。

**建议**: 重命名为 `RestrictedMultiBodyAccelJerk` 并在注释中明确说明限制范围。如果将来需要真正的 N-body，再扩展。

### 14. `SpaceEntity.Position` 与 `SpaceEntityGroup.Position` 语义冲突

两者都实现 `ISpatialEntity`，但：
- `SpaceEntity.Position` = Entity 在 Group 内的局部偏移
- `SpaceEntityGroup.Position` = Group 在世界坐标系的位置

通过同一个接口暴露但语义不同，粗网格中两种对象混合存储，`GetNearby` 对不同类型返回不同含义的结果。

**建议**: 将 SpaceEntity 从 ISpatialEntity 中移除，或让 SpaceEntity 返回世界坐标（组合 Group.Position + localOffset）。

### 15. 战斗重力缓存的加速效果可忽略

**文件**: `Source/PioneerFramework/SpatialIndexing/CombatGrid.cs`  
**位置**: `ComputeProjectileGravity`（L249-L275）

缓存只缓存了重力源列表（不缓存位置），每次仍重新计算每个天体的具体位置。`GetGravitySources` 就是一个简单遍历，缓存带来的加速微乎其微，但增加了代码复杂度。

**建议**: 要么缓存位置（需要确保 tick 对齐），要么去掉缓存，简化代码。

### 16. 炮塔旋转纯粹装饰

`WeaponInstance.UpdateTurretRotation` 使炮塔向目标旋转，但 `FireWeapon` 发射时完全忽略 `turretRotation`，直接用 `(target - spawnPos).normalized` 作为方向。

**建议**: 如果不需要物理约束，在注释中明确标注"仅视觉效果"。如果需要物理约束，让 FireWeapon 使用实际的 turretRotation。

---

## 修复优先级建议

### 立即（影响正确性）
1. 修复 PFView 轨道绘制二次缩放
2. 统一两个视图的缩放因子到 `SpaceConstants`
3. Morton3D 越界加报错

### 近期（改进架构）
4. 删除 DVector3 隐式转换
5. 修复 CombatCache 不更新的问题
6. `GetWorldDeltaV` 增加 `mu` 参数

### 中期（清理代码）
7. 实现或删除 SpatialGrid3D 的 GC
8. 简化时间缩放命令队列
9. 删除 RaceConditionDetector

### 长期（文档与命名）
10. 重命名 NBody 相关方法
11. 解决 ISpatialEntity 语义冲突
12. 删除战斗重力缓存

---

## 教训

1. **双精度坐标的隐式转换是自己打自己脸**——如果架构的核心约束不能被编译器强制执行，架构就是纸面上的。
2. **审计也会犯错**——Gooding Lambert 经重新追踪确认在 `RendezvousPlanner → ComputeTransfer` 中被正常调用，RendezvousPlanner 由 `SpaceGroupVisualManager` 的"交会规划"按钮打开。整个链路（UI → Lambert → QueueManeuver → StartBurn → 三阶积分）是贯通的。
3. **多个视图中各自定义缩放常量必然导致不一致**——应该有且只有一个 `CoordinateTransform` 工具类。
4. **"以后可能用到的"框架代码（ThreadSafety、命令队列）是对当前代码的债务**——每行代码都有维护成本，无论它是否在执行。

---

## English Translation

# PioneerFramework Architecture Audit

> Audit date: 2026-07-26
> Audit scope: Full project source code
> Purpose: Identify real existing architecture issues regardless of severity, leaving none behind

---

## Critical Issues (Bugs / Cause Incorrect Behavior)

### 1. PFView Orbit Rendering Double Scaling

**File**: `Source/PioneerFramework/PFView/MainTabWindow_PFView.cs`
**Location**: `DrawOrbitLinesGL` method (approx. L946–L955)

Orbit point data fetched from `GetOrbitPathUnity` is already in Unity units (internally multiplied by `UnitsPerMeter = 1/50000`), yet in `WorldToView` it gets multiplied again by `MetersToView = 0.1`. The same quantity is processed by two different scaling factors, producing incorrect rendering results.

```csharp
// 问题代码示例
Vector3 a = WorldToView(new DVector3(
    pts[i].x * SpaceConstants.MetersPerUnit, ...
// pts[i] 已经是 Unity 单位，又乘了一次 MetersPerUnit
// WorldToView 内部又乘了 MetersToView，三重缩放
```

**Root cause**: The "meters → Unity" conversion in the coordinate chain is scattered across multiple places without a single unified entry point.

### 2. Inconsistent Scaling Factors Between Two 3D Views

| View | Constant | 1 Unity = |
|------|------|-----------|
| `MainTabWindow_PFView` | `MetersToView = 0.1` | 10m |
| `Window_SpaceBattleView3D` | `SpaceConstants.UnitsPerMeter` | 50,000m |

The two differ by a factor of **5000x**. The same ship renders at completely different sizes in the two views. This is not an incomplete feature—it is two views independently defining separate scaling constants that were never unified.

### 3. Morton3D Silently Returns 0 on Out-of-Bounds

**File**: `Source/PioneerFramework/SpatialIndexing/Morton3D.cs`
**Location**: `Encode` method (L21)

```csharp
if (x < 0 || x >= MAX_DIM || y < 0 || y >= MAX_DIM || z < 0 || z >= MAX_DIM)
    return 0;
```

Out-of-bounds coordinates raise no error and return 0 (origin cell). Multiple out-of-bounds Parts get compressed into the same cell, causing phantom collisions. This is a debugging nightmare—the bug only triggers under specific ship sizes and projectile trajectories.

**Recommendation**: At minimum add `Log.Warning`; ideally reject out-of-bounds Parts when building the Morton grid.

---

## High Priority Issues (Design Flaws / Long-Term Maintenance Cost)

### 4. Implicit Conversion from `DVector3` to `Vector3`

**File**: `Source/PioneerFramework/Base/Core/DVector3.cs`
**Location**: L81

```csharp
public static implicit operator Vector3(DVector3 v)
```

Double precision is a core design goal of the entire coordinate system, yet this implicit conversion lets any call site silently truncate `DVector3` to single precision with no warning. The compiler cannot help you locate these precision leaks.

**Actual impact**: In `TargetingSystem.EngageTarget`, positions are directly cast to `float`, introducing ~64m quantization error at the `10^9` meter scale.

**Recommendation**: Remove the implicit conversion and replace it with explicit methods `ToVector3()` or `ToVector3Precise()`, forcing callers to explicitly acknowledge precision loss.

### 5. Combat Cache `CombatCache` Is Never Updated During Combat

**File**: `Source/PioneerFramework/Base/Game/TimeScaleManager.cs`
**Location**: `InitializeCombatCacheIfNeeded` (L324)

Acceleration and jerk are computed once when entering Combat mode and stored in `PhysicsStateCache`. Throughout the entire combat—regardless of how ships maneuver or change orbits—the cached values never change. Interpolation uses the acceleration from the instant combat started, drifting further off over time.

**Recommendation**: Recompute the cache on every physics step, or switch to an interpolation scheme that does not rely on a cache.

### 6. `OrbitMath.GetWorldDeltaV` Does Not Accept a `mu` Parameter

**File**: `Source/PioneerFramework/Base/Orbital/OrbitMath.cs`
**Location**: `GetWorldDeltaV` method

When computing R/T/N basis vectors, this method hardcodes `OrbitMath.GM` (the primary body's gravitational parameter). If a ship orbits Mars, even if the caller passed Mars's GM, this method uses Earth's/Sun's GM to derive the angular momentum direction.

**Recommendation**: Add a `mu` parameter to `GetWorldDeltaV`.

### 7. `SpatialGrid3D.ApplyChanges()` Is an Empty Method

**File**: `Source/PioneerFramework/SpatialIndexing/SpatialGrid3D.cs`
**Location**: L171

```csharp
public void ApplyChanges()
{
    // 空实现
}
```

The design doc for the lazy GC scheme (600-tick TTL + reclaim 1/20 per tick) is fully written, yet the implementation was never finished. The coarse grid keeps growing during runtime and is never cleaned up.

**Recommendation**: Implement the method, or if the coarse grid does not need GC (small, fixed cell count), remove the entire `emptyQueue` mechanism.

---

## Medium Issues (Over-Engineering / Design Redundancy)

### 8. `AutoSweepTransfer` Parameter Sweep Range in `RendezvousPlanner` May Miss Optimal Solution

**File**: `Source/PioneerFramework/Base/Orbital/RendezvousPlanner.cs`

~~*(Corrected: Both `RendezvousPlanner` and `OrbitTransferPlanner` have UI wiring; Gooding Lambert is actively used in rendezvous planning and is not dead code.)*~~

`AutoSweepTransfer` currently searches for minimum dV over a 2D grid of `departureDelay ∈ [0, 1]` (normalized to orbital period) and `transferTime ∈ [0.1, 2.0]` (normalized to minimum transfer time). When the target shares the same orbit (very small phase angle) or requires a plane-change transfer, the optimal solution may fall outside this grid. The sampling density (currently 20 steps per dimension) may also miss sharp dV valleys.

**Recommendation**: Check whether the sweep range covers all reasonable transfer scenarios, and consider local refinement around the minimum.

### 9. Hardcoded Countdowns for Departure and Arrival Maneuvers in `RendezvousPlanner`/`OrbitTransferPlanner`

Both planners hardcode maneuver execution time using `executeTick = departureTick = Find.TickManager.TicksGame + delayTicks`. If the player pauses or changes time speed after planning, actual execution may not happen at the expected moment. This is functional—the queue executes when `displayTick` is reached—but lacks user feedback like "X seconds until maneuver."

**Recommendation**: Display a countdown in `ManeuverQueueWindow` (partially implemented already) and add a UI notification when a maneuver expires/executes.

### 10. Over-Engineered Time Scale Command Queue

**File**: `Source/PioneerFramework/Base/Game/TimeScaleManager.cs`
**Size**: Approx. 200 lines

`Queue<TimeScaleCommand>` + delayed execution + `CanExecuteNow` checks form a full command queue system. In actual scenarios:
- Outside combat, commands execute immediately and queue depth never exceeds 1
- It is a single-producer, single-consumer scenario
- Two variables could replace the entire queue

**Recommendation**: Simplify to direct state switching + a single `pendingCommand` field.

### 11. `ThreadSafety` Directory Is Over-Armed for a Single-Threaded Project

**Directory**: `Source/PioneerFramework/ThreadSafety/`
**Size**: 8 files, approx. 1000 lines

Includes `RaceConditionDetector`, FMA support detection, stress tests, performance benchmarks, etc. The only concurrent operation in the entire project is a single `Parallel.ForEach` in `SpaceGameComp.UpdateAllMovements` (standard usage, writes to `ConcurrentBag`, consumed on main thread, no race condition risk).

**Recommendation**: Delete `RaceConditionDetector` and related stress test code. Keep FMA detection and performance benchmarks (may have practical use).

### 12. Duplicated Patterns Between `SpatialGrid3D` and `CombatGrid`

The two classes have nearly identical structures (`Dictionary` storage + `Queue` delayed GC + `DebugPrintStats`) with no shared interface or base class. They are copy-paste derivatives.

**Recommendation**: Extract a common abstraction, or if `SpatialGrid3D` truly doesn't need GC (see Issue 7), explicitly declare that it does not need GC.

---

## Low Priority Issues (Misleading Naming / Doc Drift)

### 13. "N-Body Perturbation" Is Actually Restricted Multi-Body

**File**: `Source/PioneerFramework/Base/Orbital/NBodyIntegrator.cs`

`MultiBodyAccelJerk` only iterates over the primary body and the primary body's moons. Gravitational perturbations from other planets and stars are ignored. This is "restricted N+1 body," not "N-body."

**Recommendation**: Rename to `RestrictedMultiBodyAccelJerk` and explicitly document the limitation in comments. Extend later if true N-body is needed.

### 14. Semantic Conflict Between `SpaceEntity.Position` and `SpaceEntityGroup.Position`

Both implement `ISpatialEntity`, yet:
- `SpaceEntity.Position` = Entity's local offset within its Group
- `SpaceEntityGroup.Position` = Group's position in world coordinates

Exposing both through the same interface with different semantics means the coarse grid mixes both types, and `GetNearby` returns differently-meaning results depending on type.

**Recommendation**: Remove `SpaceEntity` from `ISpatialEntity`, or have `SpaceEntity` return world coordinates (`Group.Position + localOffset`).

### 15. Negligible Speedup from Combat Gravity Cache

**File**: `Source/PioneerFramework/SpatialIndexing/CombatGrid.cs`
**Location**: `ComputeProjectileGravity` (L249–L275)

The cache only caches the list of gravity sources (not positions), still recomputing every body's exact position each time. `GetGravitySources` is just a simple traversal; the cache yields negligible speedup while adding complexity.

**Recommendation**: Either cache positions (ensuring tick alignment) or remove the cache to simplify the code.

### 16. Turret Rotation Is Purely Cosmetic

`WeaponInstance.UpdateTurretRotation` rotates the turret toward the target, yet `FireWeapon` completely ignores `turretRotation` when firing and uses `(target - spawnPos).normalized` directly as the direction.

**Recommendation**: If no physical constraint is desired, explicitly mark it "visual only" in comments. If physical constraint is desired, make `FireWeapon` use the actual `turretRotation`.

---

## Fix Priority Recommendations

### Immediate (Affects Correctness)
1. Fix PFView orbit rendering double scaling
2. Unify scaling factors of both views into `SpaceConstants`
3. Add error/warning logging for Morton3D out-of-bounds

### Near-Term (Improves Architecture)
4. Remove implicit conversion from `DVector3`
5. Fix `CombatCache` not updating
6. Add `mu` parameter to `GetWorldDeltaV`

### Medium-Term (Code Cleanup)
7. Implement or remove GC in `SpatialGrid3D`
8. Simplify time scale command queue
9. Delete `RaceConditionDetector`

### Long-Term (Docs and Naming)
10. Rename NBody-related methods
11. Resolve `ISpatialEntity` semantic conflict
12. Remove combat gravity cache

---

## Lessons Learned

1. **Implicit conversion on double-precision coordinates defeats its own purpose**—if a core architectural constraint cannot be enforced by the compiler, the architecture only exists on paper.
2. **Audits can make mistakes too**—re-tracing confirmed Gooding Lambert is actively called in `RendezvousPlanner → ComputeTransfer`, and `RendezvousPlanner` is opened by the "Rendezvous Planning" button in `SpaceGroupVisualManager`. The entire chain (UI → Lambert → QueueManeuver → StartBurn → 3rd-order integration) is connected.
3. **Independently defining scaling constants in multiple views inevitably leads to inconsistency**—there should be one and only one `CoordinateTransform` utility class.
4. **"Might need later" framework code (`ThreadSafety`, command queue) is debt against current code**—every line of code carries maintenance cost, whether or not it runs.
