> [English Translation](#english-translation)

# 多part 性能优化计划（2026-10-18）

> 状态：**只做勘察与计划，未写优化代码**。
> **2026-11-02 注：当前后端/物理性能线 = `RUSH-Performance-Optimization-Plan-202611021857.md`；本文件仍是多 part 计划，
> 两份的 P0/P1 编号不通用。**
> 范围：多part/多图/推进/燃料/碰撞/命中/PFView 渲染的现有实现。
> 前置：当前 `multipart-overhaul` 分支是“本地多part + 远端 master”的合并检查点；
> 本机缺 .NET SDK **10.0.402**，闸门尚未在合并树上跑通，提交内 DLL 是合并前旧件。
> **优化必须以合并树重新构建、闸门全绿、Release 基线建立之后才开始。**

---

## §0 纪律与判据

- 先量后改：没有基线读数不动手；每项优化必须有**同轮交错 A/B**（不是两次不同时刻的绝对数）。
- 只认 Release：Debug 数不能用于收益判断（既有口径：游戏 Release 通常快 2–6×）。
- 数学不变：缓存/预计算不得改变浮点运算顺序；物理结果要能逐位或按既定容差回归。
- 闸门与验收：`test-all` 11/11、366 游戏 / 357 纯数学 / 6248 移植面、变异 24/24；
  一键验收 12/12、复杂碰撞 32/32 不回归。
- 零新增每步分配：热路径缓存不得引入每 tick/每物理步的 `new`。
- 每批只改一个热路径，单独出读数；收益 <5% 或风险高于收益的项直接登记“判过不接”。

---

## §1 已看到的候选（按“热度 × 单次成本 × 风险”排序）

### P0-1 `GetGroupPropulsionSource` 的 map 指纹每调用扫全部 part

现状（`SpaceGameComp.cs:7001` 起）：

- 有图组每次都遍历 `group.GetEntityIds()` → 每个实体的**全部 parts**，对每个
  `part.linkedMapId >= 0` 做 `GetMapComp()` 和指纹乘法；
- 256 件船即使只有 1–2 件挂图，命中路径也要扫 256 件；
- 这个方法是燃烧/质量/推进读数的高频入口（同一文件里可见大量调用点）。

候选：给实体加 `mapLinkVersion`（挂图/解挂/主图切换时自增），组级缓存
`(entitySetVersion, ΣmapLinkVersion, ΣNetworksVersion, 禁用位)` 的指纹；
命中时 O(实体数) 甚至 O(1)，不再 O(parts)。

风险：低。指纹漏项会让聚合器陈旧 ⇒ 必须用影子校验（现成的
`ProbeAggregatorShadow` 模式）先证缓存命中/未命中都对。

### P0-2 燃料消耗每步 `InvalidateStats()`，把功能 stats/信号/惯量全部打脏

现状：

- `SpaceEntity.TryConsumeViaPlan/TryFillViaPlan` 每次实际改罐质量都调 `InvalidateStats()`；
- `InvalidateStats` 同时做：`statsDirty = true`、`partSetVersion++`、`InvalidateSignal()`；
- 但**罐内工质不在 `ShipStats.mass` 里**：质量由 `GetGroupMass` 的
  `src.TotalPropellantMass` 单独加；功能 stats 也不因油量变化；
- 结果：每燃烧步都可能让下一次 `AggregatedStats` 重算 256 件、让群信号重算、
  让群惯量指纹变化（`InertiaRecomputeCount` 增长）。

候选：

1. 纯油量变化走**轻量失效**：不置 `statsDirty`、不 `InvalidateSignal`；
   只更新 `FuelPlan` 自己的 `TotalMass`，并把“惯量/COM 需要重读”记在单独的
   `tankMassVersion`（群惯量指纹纳入它）。
2. 进一步（第二批）：罐质量变化对 COM/惯量做**增量更新**（减去旧贡献、加新贡献），
   避免整船 256 件重算；先做第 1 步并用读数证明第 2 步是否值得。

风险：中。任何“油量不进 stats”的假设若被未来组件打破，会留下陈旧缓存；
需要在 `RecalculateShipStats` 与 `InertiaTensor` 的注释里写死口径，并加影子校验。

### P1-1 碰撞：每对 OBB 都重算两根四元数的轴

现状：

- `PartAabb` 已存 `Center/Half/Rotation`，并已预计算投影 AABB；
- `PartGeometry.ObbObbSat` 每次对 `aBox`/`bBox` 都调 `Axes()`（各一次 3×3 矩阵展开），
  然后 15 轴逐轴归一化；
- 256×256 接触时，SAP 把候选对压到很少；但只要带姿态的 part 接触，每对都重复算轴。

候选：

1. 在 `PartAabb` 构造/收集时**预存三根体轴**（或预存 `abs(R)` 矩阵），SAT 直接取；
2. 用经典 OBB SAT 矩阵式（`R = AᵀB`、`absR + eps`）替代逐轴 `Cross` + 归一化；
3. 保持轴顺序/并列深度规则，确保与现实现逐位一致（先做影子 A/B）。

风险：中。SAT 是最容易“看起来一样、并列时选错轴”的地方；必须保留
`CollisionPartMathTests` 的并列/退化用例，并加随机 OBB 的 A/B 逐位对拍。

### P1-2 碰撞：`CollectPartAabbs` 每接触 tick 重新投影每个 part

现状：

- 组级 part 缓存按 `partSetVersion` 失效；位置变化/接触解算后清空重建；
- `GetPartAabbSystem` 每次对无姿态 part 也算 OBB→AABB；带姿态 part 再算
  `ProjectedHalfExtents`；
- 256 件船一旦进入接触，收集 2×256 件是每 tick 的固定成本。

候选：

- 每个 part 缓存“船体系局部 AABB / 局部半尺寸 / 投影半尺寸”，只在
  `partSetVersion` 或 `rotationShip` 变化时失效；
- 收集时只做 `groupPos + 旋转后的 part 中心` 与偏移，不再重算投影；
- 与 P1-1 的预存轴共用同一份 part 几何缓存。

风险：低–中。缓存失效点必须覆盖 `AddPart/RemovePart/MovePart/rotationShip/尺寸变化`；
现有 `OnPartsChanged` 是收口，但 `rotationShip` 是裸字段，需要版本或 setter。

### P1-3 命中：`TryPickHitPart` 每射弹线性扫全部 part

现状（`CombatManager.TryPickHitPart`）：

- 实体 AABB 命中后，对 `entity.Parts` 逐件 `RayObb`；
- 256 件船 × 多射弹/多光束时，是 O(parts × 投射物)；
- 现有 `PartGeometry.RayObb` 是逐件 slab，单件便宜，但线性扫描的常数乘 256。

候选：

- 先量：命中路径是否真的进入热榜（用 `PerfProbe`/射弹计数；不要凭直觉先写树）。
- 若红：只在**实体局部**做 part AABB 的线段粗筛 + 按进入参数排序/局部网格；
- **不接 BVH**（已判过：512² SAP 49.7µs vs BVH 60.2µs；1024² 118.6 vs 134.2）。
- SIMD 批量 slab 是另一份已备稿（`命中检查SIMD化-20261016.md`），
  必须等本轮命中读数确认它是主矛盾后再启动；不要与缓存优化混成一批。

### P2-1 `GetGroupAeroShape` 每物理步扫全部 part

现状：

- `ComputeGroupAeroAccel` 只在有大气时调用；一旦大气段成立，每步遍历所有 part
  求 `AeroShape.FromBox`，256 件船是每步 256 次；
- 外形只依赖 part 尺寸/损毁态，不依赖姿态/位置。

候选：群/实体级按“part 几何版本 + 损毁集版本”缓存 `AeroShape`；
只在大气段使用，收益取决于大气场景数量。风险低。

### P2-2 `GetMainThrustAxisShip` 每次调用扫全部 part

现状：B8 新增的聚合轴每次遍历 part 找 `EngineComponentData`；
无 Map 船每步对准/PFView 读数会调；256 件无 Map 船虽少见，但缓存成本很低。

候选：按 `partSetVersion` 缓存轴；`rotationShip` 参与轴，需把 part 姿态变更纳入版本。
风险低。

### P2-3 PFView 每帧把 256 件 part 烘进 WorldQuadBatch

现状：

- `ShipModelRenderer.DrawParts` 每帧逐 part 做 `PartShapeMeshes.For` + `PartMatrix`（TRS ECall）
  + `WorldQuadBatch.AddMesh` 逐顶点变换；
- 健康件/损毁件分两批后，通常仍是两次提交；
- 256 件 × 每件顶点数，PFView 打开时是每帧固定 CPU。

候选：

- 量 PFView 帧耗时/提交数；若红，缓存**船体系合并网格**（按 partSetVersion + 分色状态），
  绘制时用实体视图矩阵而不是逐顶点烘进视图系；
- 需要确认 Waylith `Graphics.DrawMesh` 的变换重载/材质颜色口径，并保留浮雕 part 的跳过逻辑；
- 不做渲染管线重写；地图浮雕路径不动。

### P3 低优先/仅登记

- `GetEngineThrustTorque` 每次 `new List`：当前是探针/验收路径；若物理档开始消费再改
  ArrayPool/固定缓冲。
- `GetMapIds()/GetMapComps()` 每次 new List：目前多在 UI/封存/验收；若进入每步路径再缓存。
- `GetPartById` 线性查找：先数调用量；没有热读数不改成字典。
- 组件 `GetComponent<T>` 线性扫描：组件数很小；先不动。
- `FuelPlan.Consume` 的 256 罐线性扫描：真到瓶颈再谈层级游标/累计量；不做提前优化。

---

## §2 已判不接（本轮不要重复提）

| 项 | 理由 |
|---|---|
| BVH 窄相 | 512²/1024² 实测慢于 SAP（49.7 vs 60.2µs；118.6 vs 134.2µs） |
| 全局 Part 索引/跳表 | 既有评估判过不接；没有新读数不翻案 |
| 物理多线程/ECS 重构 | 超出本轮；先解决单线程热路径 |
| 气动遮挡模型 | 改变存量船阻力，属物理口径变更，不是优化 |
| 引擎网络级供油组 | 2026-10-18 已裁定口径降为“只切罐”，不在优化范围 |
| 地图浮雕/大气视觉重写 | 另一条表现线；无读数不动 |

---

## §3 施工顺序与决策门

### 阶段 0：可测基线（必须先完成）

1. 安装/切换 .NET SDK **10.0.402**（或按团队口径调整 `global.json` 的 roll-forward）。
2. 合并树重新 Release 构建；`test-all` 11/11；重建并核对交付 DLL。
3. 建立基线：
   - 无头：`Multipart256Bench`、`CollisionNarrowphaseBench`（Release，预热 + 同轮交错）。
   - 游戏内：256 件船飞行/碰撞/PFView；记录 `[物理步耗时]`、帧耗时、提交数、`InertiaRecomputeCount`。
   - 计数：`GetGroupPropulsionSource` 调用次数与 part visits；燃料消耗次数与
     `InvalidateStats`/`RecalculateShipStats` 次数；命中路径 part visits。
4. 若基线显示某候选不在热榜，直接划掉，不写代码。

**阶段 0 已完成的读数（2026-10-18）**：

- 本地 `.zcode/dotnet10` 安装 SDK `10.0.402`；合并树 `test-all` **11/11**：
  496 纯数学 / 505 游戏 / 6250 移植面，184 警告，Release 哈希 `702BA2CD2F9A6E52…`。
- Release 无头基线：
  - 256 件惯量合成：**8.7 µs/次**（`Multipart256Bench` 的“Debug”字样是旧硬编码，实际以 `-c Release` 运行）；
  - part AABB 变换：**207.7 ns/件**（64 件 4096 次 ≈ 851 µs/对）；
  - 256×256 窄相：嵌套 **271.7 µs** / SAP **21.27 µs**；
  - 裁剪盒：有 clip **1.86 µs** vs 无 clip **10.80 µs**。
- 合并树还修了两个远端测试的 `Quaternion.identity → DQuaternion.identity`，并补了
  `Brutal.Core.Strings` / `Microsoft.Extensions.ObjectPool` 两个测试引用（否则 Verse 静态构造失败）。
- **游戏内 256 飞行/碰撞/PFView 基线仍待测**（需要游戏与一键场景；不阻塞无头 P0-1/P0-2 的候选排序）。

### 阶段 1：P0 低风险缓存/失效（先做）

- P0-1 propulsion map 指纹 O(parts)→O(实体/版本)。
- P0-2 燃料消耗轻量失效（先不做增量惯量）。
- P2-2 主推轴缓存（顺手）。
- 验收：闸门 + 一键 12/12 + 复杂碰撞 32/32；`InertiaRecomputeCount` 在同场景明显下降；
  物理状态逐位/既有容差一致。

**P0-1/P0-2 已落地（2026-10-18，交接 §40）**：

- P0-1：`SpaceEntity.mapLinkVersion` + `GetPartLinkedMapIdsCached`；`GetGroupPropulsionSource`
  不再逐 part 扫，只按图链缓存/图版本算指纹；挂图/解挂/主图切换/部件集变化全部走
  `NotifyMapLinksChanged()`。
- P0-2：`tankMassVersion` 独立于 `partSetVersion`；燃料消耗/加注/镜像重分配/漏光只自增它，
  群惯量指纹纳入它；功能 stats 与群信号不再每燃烧步重算。
- 定向测试 19/19；全闸门 11/11（496 / 507 / 6250）；变异 **26/26**；交付件 `D352327A…` 已部署。
- **仍缺游戏内 A/B**：一键 12/12、256 船飞行/碰撞/PFView、物理步耗时与 `InertiaRecomputeCount`
  的前后同场景读数。

### 阶段 2：碰撞几何

- P1-1 OBB SAT 轴预计算/矩阵式。
- P1-2 part 局部几何缓存。
- 验收：随机 OBB 对拍 + 现有 32/32 + SAP 台架不退化；目标以基线为准，不预设百分比。

### 阶段 3：命中与渲染（按阶段 0 读数决定先后）

- 命中若红：先做局部 AABB 粗筛，再评估 SIMD 备稿。
- PFView 若红：做船体系合并网格缓存；先只对非浮雕/普通 part 路径。
- 任一项收益 <5% 或需要改渲染契约 → 中止并登记。

### 阶段 4：惯量增量（只有阶段 1 读数证明仍红才做）

- 罐质量增量更新 COM/惯量；必须保留数值稳定性与确定性测试。
- 若 256 件满载燃烧的 `InertiaRecomputeCount` 已可接受，不做。

---

## §4 需要新增/复用的读数（不是代码，只是清单）

- 现有：`PerfProbe` 物理步/旋转逆/聚合器影子校验、`InertiaRecomputeCount`、
  `CollisionNarrowphaseBench`、`Multipart256Bench`、游戏 `[帧耗时]`。
- 计划新增（仅测量版）：
  - `propulsionSourceCalls` / `propulsionSourcePartVisits`；
  - `fuelConsumeCalls` / `statsInvalidations` / `shipStatsRecalc`；
  - `hitPickCalls` / `hitPickPartVisits`；
  - PFView 每帧 part 数/提交数/合并网格重建次数。
- 所有计数只在 `PerfProbe.Enabled` 下累加；生产路径零成本。

---

## §5 验收口径

- 功能：一键验收 12/12、复杂碰撞 32/32、256 件装配/惯量/包围盒/图链全过。
- 数值：碰撞法线/深度/角冲量、燃烧质量账、惯量/COM 与基线在既定容差内；
  缓存路径加影子校验（缓存值 vs 现算）。
- 性能：每个候选单独报告“目标指标 + 同轮 A/B + 是否回退”；不以 Debug 数下结论。
- 质量：0 新 ERROR；warning 不增加；每步分配不增加。
- 每批收口才允许进入下一批；没有读数就不动下一项。

---

## §6 第一批建议（等基线后执行）

如果只能先做一件事：**P0-1 + P0-2**。
理由：它们不碰碰撞数学、不改渲染契约，却直接挡住 256 件船每步的 O(parts) 扫描和
燃料消耗引发的全船 stats/信号/惯量失效；风险最低、可观测收益最直接。

P1 碰撞优化放在第二批，等 `CollisionNarrowphaseBench` 与 256 船接触读数确认
“SAT 轴计算/part 收集”确实是主成本后再动。

---

## English Translation

# Multi-Part Performance Optimization Plan (2026-10-18)

> Status: **Reconnaissance and planning only; no optimization code written**.
> **2026-11-02 note: Current backend/physics performance line = `RUSH-Performance-Optimization-Plan-202611021857.md`; this file remains the multi-part plan,
> and the P0/P1 numbering of the two files is not interchangeable.**
> Scope: existing implementations of multi-part / multi-map / propulsion / fuel / collision / hit / PFView rendering.
> Prerequisite: the current `multipart-overhaul` branch is a merge checkpoint of "local multi-part + remote master";
> this machine lacks .NET SDK **10.0.402**, gates have not yet passed on the merged tree, and committed DLLs are pre-merge artifacts.
> **Optimization must begin only after the merged tree rebuilds, all gates are green, and the Release baseline is established.**

---

## §0 Discipline and Criteria

- Measure before modifying: do not touch code without baseline readings; every optimization requires **same-round interleaved A/B** (not absolute numbers from two different times).
- Release only: Debug numbers cannot be used to judge gains (established convention: Release in-game is typically 2–6× faster).
- Math invariance: caching/precomputation must not change floating-point evaluation order; physics results must regress bit-identically or within established tolerances.
- Gates and acceptance: `test-all` 11/11, 366 game / 357 pure-math / 6248 port-surface, mutation 24/24;
  one-click acceptance 12/12, complex collision 32/32 with no regression.
- Zero new per-step allocations: hot-path caches must not introduce per-tick/per-physics-step `new`.
- One hot path per batch, with separate readings; items with gain <5% or risk higher than gain are immediately recorded as "evaluated, not adopted".

---

## §1 Candidates Identified (Sorted by "Heat × Single-Call Cost × Risk")

### P0-1 `GetGroupPropulsionSource` map fingerprint scans every part on every call

Current state (`SpaceGameComp.cs:7001` onward):

- Every call on a map-bearing group iterates `group.GetEntityIds()` → **all parts** of each entity, performing `GetMapComp()` and fingerprint multiplication for each `part.linkedMapId >= 0`;
- On a 256-part ship with only 1–2 parts linked to maps, the hit path still scans all 256 parts;
- This method is a high-frequency entry point for burn/mass/propulsion readings (many call sites visible in the same file).

Candidate: add `mapLinkVersion` to entities (incremented on map attach / detach / primary-map switch), and cache a group-level fingerprint `(entitySetVersion, ΣmapLinkVersion, ΣNetworksVersion, disabled bits)`;
on hit, O(entities) or even O(1), no longer O(parts).

Risk: low. A missing fingerprint term makes the aggregator stale ⇒ must use shadow verification (the existing `ProbeAggregatorShadow` pattern) first to prove both hits and misses are correct.

### P0-2 Fuel consumption calls `InvalidateStats()` every step, dirtying functional stats / signal / inertia

Current state:

- `SpaceEntity.TryConsumeViaPlan/TryFillViaPlan` calls `InvalidateStats()` every time tank mass actually changes;
- `InvalidateStats` does all three at once: `statsDirty = true`, `partSetVersion++`, `InvalidateSignal()`;
- However, **propellant inside tanks is not in `ShipStats.mass`**: mass is added separately via `src.TotalPropellantMass` in `GetGroupMass`; functional stats do not change with fuel level either;
- Result: every burn step can force the next `AggregatedStats` to recompute 256 parts, force group signals to recompute, and mutate the group inertia fingerprint (`InertiaRecomputeCount` climbs).

Candidate:

1. Route pure fuel-mass changes through a **lightweight invalidation**: do not set `statsDirty` or call `InvalidateSignal`;
   only update `FuelPlan`'s own `TotalMass`, and record "inertia/COM need re-reading" in a separate `tankMassVersion` (included in the group inertia fingerprint).
2. Further (batch 2): apply **incremental updates** to COM/inertia on tank mass change (subtract old contribution, add new contribution),
   avoiding full 256-part recomputation; do step 1 first and use readings to prove whether step 2 is worthwhile.

Risk: medium. If any future component breaks the "fuel mass does not enter stats" assumption, stale caches would remain;
the convention must be pinned in comments on `RecalculateShipStats` and `InertiaTensor`, with shadow verification.

### P1-1 Collision: every OBB pair recomputes the axes of both quaternions

Current state:

- `PartAabb` already stores `Center/Half/Rotation` and precomputed projected AABB;
- `PartGeometry.ObbObbSat` calls `Axes()` on both `aBox`/`bBox` every time (one 3×3 matrix expansion each),
  then normalizes across 15 axes one by one;
- In 256×256 contact, SAP cuts candidate pairs down sharply; however, whenever oriented parts contact, every pair recomputes axes.

Candidate:

1. **Pre-store three body axes** (or `abs(R)` matrix) during `PartAabb` construction/collection, read directly by SAT;
2. Replace per-axis `Cross` + normalization with classic matrix-form OBB SAT (`R = AᵀB`, `absR + eps`);
3. Preserve axis ordering / tie-breaking depth rules to ensure bit-identical behavior with the current implementation (run shadow A/B first).

Risk: medium. SAT is the easiest place to "look identical yet pick the wrong axis on ties"; must keep
`CollisionPartMathTests` tie/degenerate cases and add bit-identical A/B cross-checks on random OBBs.

### P1-2 Collision: `CollectPartAabbs` re-projects every part on every contact tick

Current state:

- Group-level part cache invalidates by `partSetVersion`; cleared and rebuilt after position change / contact resolution;
- `GetPartAabbSystem` computes OBB→AABB even for unoriented parts; oriented parts also compute `ProjectedHalfExtents`;
- Once a 256-part ship enters contact, collecting 2×256 parts is a fixed per-tick cost.

Candidate:

- Cache per-part "ship-frame local AABB / local half-extents / projected half-extents", invalidated only when
  `partSetVersion` or `rotationShip` changes;
- Collection only computes `groupPos + rotated part center` and offsets, no longer re-projecting;
- Share the same part geometry cache with P1-1's pre-stored axes.

Risk: low–medium. Invalidation points must cover `AddPart/RemovePart/MovePart/rotationShip/dimension changes`;
existing `OnPartsChanged` is the central funnel, but `rotationShip` is a bare field and needs a version or setter.

### P1-3 Hit Detection: `TryPickHitPart` linearly scans all parts per projectile

Current state (`CombatManager.TryPickHitPart`):

- After an entity AABB hit, linearly runs `RayObb` on every part in `entity.Parts`;
- With a 256-part ship × multiple projectiles/beams, this is O(parts × projectiles);
- Existing `PartGeometry.RayObb` is per-part slab — cheap per part, but multiplied by 256.

Candidate:

- Measure first: confirm whether the hit path actually enters the hot list (via `PerfProbe` / projectile counters; do not write a tree on intuition).
- If hot: do **entity-local** part-AABB segment coarse culling + entry-parameter sort / local grid;
- **Do NOT adopt BVH** (already rejected: at 512² SAP 49.7 µs vs BVH 60.2 µs; at 1024² 118.6 vs 134.2).
- SIMD batched slab is a separate prepared draft (`命中检查SIMD化-20261016.md`);
  only start it after hit readings confirm it is the primary bottleneck; do not mix it with cache optimization in one batch.

### P2-1 `GetGroupAeroShape` scans all parts every physics step

Current state:

- `ComputeGroupAeroAccel` is only called in atmosphere; once atmospheric flight applies, every step iterates all parts
  computing `AeroShape.FromBox` — 256 calls/step for a 256-part ship;
- Shape depends only on part dimensions and damage state, not orientation or position.

Candidate: cache `AeroShape` at group/entity level keyed by "part geometry version + damaged-set version";
used only in atmosphere, so payoff depends on atmospheric scenario prevalence. Low risk.

### P2-2 `GetMainThrustAxisShip` scans all parts on every call

Current state: the aggregate axis added in B8 iterates all parts every call looking for `EngineComponentData`;
mapless ships call it every step for alignment / PFView readings; though 256-part mapless ships are rare, caching cost is very low.

Candidate: cache the axis keyed by `partSetVersion`; `rotationShip` participates in the axis, so part-orientation changes must be included in the version.
Low risk.

### P2-3 PFView bakes 256 parts into `WorldQuadBatch` every frame

Current state:

- `ShipModelRenderer.DrawParts` runs `PartShapeMeshes.For` + `PartMatrix` (TRS ECall) + `WorldQuadBatch.AddMesh` per-vertex transform for every part every frame;
- After splitting healthy/damaged parts into two batches, this is still usually two submissions;
- 256 parts × vertices per part is a fixed per-frame CPU cost while PFView is open.

Candidate:

- Measure PFView frame time / draw calls; if hot, cache a **ship-frame merged mesh** (keyed by `partSetVersion` + color-split state),
  drawing with the entity view matrix instead of baking every vertex into view space;
- Confirm Waylith `Graphics.DrawMesh` transform overload / material color conventions, and preserve skip logic for relief parts;
- Do not rewrite the rendering pipeline; leave the map relief path untouched.

### P3 Low Priority / Registered Only

- `GetEngineThrustTorque` does `new List` every call: currently a probe/acceptance path; if physics starts consuming it, switch to `ArrayPool`/fixed buffer.
- `GetMapIds()/GetMapComps()` do `new List` every call: currently mostly UI/sealing/acceptance; cache only if they enter per-step paths.
- `GetPartById` linear lookup: count calls first; do not convert to dictionary without hot readings.
- Component `GetComponent<T>` linear scan: component counts are very small; leave alone.
- `FuelPlan.Consume` 256-tank linear scan: defer hierarchical cursor/cumulative sum until it is a real bottleneck; no premature optimization.

---

## §2 Already Rejected (Do Not Re-Propose This Round)

| Item | Reason |
|---|---|
| BVH narrowphase | Measured slower than SAP at 512²/1024² (49.7 vs 60.2 µs; 118.6 vs 134.2 µs) |
| Global Part index / skip list | Previously evaluated and rejected; do not reopen without new readings |
| Physics multithreading / ECS refactor | Out of scope this round; solve single-threaded hot paths first |
| Aero occlusion model | Changes drag of existing ships; physics-spec change, not optimization |
| Engine-network-level fuel groups | Adjudicated 2026-10-18 to downgrade to "tank switching only"; out of optimization scope |
| Map relief / atmosphere visual rewrite | Separate presentation line; do not touch without readings |

---

## §3 Construction Order and Decision Gates

### Phase 0: Measurable Baseline (Must Finish First)

1. Install/switch to .NET SDK **10.0.402** (or adjust `global.json` roll-forward per team convention).
2. Rebuild merged tree in Release; `test-all` 11/11; rebuild and verify delivery DLL.
3. Establish baselines:
   - Headless: `Multipart256Bench`, `CollisionNarrowphaseBench` (Release, warmed + same-round interleaved).
   - In-game: 256-part ship flight / collision / PFView; record `[物理步耗时]`, frame time, submission count, `InertiaRecomputeCount`.
   - Counters: `GetGroupPropulsionSource` calls and part visits; fuel consumption calls and `InvalidateStats`/`RecalculateShipStats` counts; hit-path part visits.
4. If the baseline shows a candidate is not on the hot list, cross it out immediately and write no code.

**Phase 0 completed readings (2026-10-18)**:

- Installed SDK `10.0.402` locally at `.zcode/dotnet10`; merged tree `test-all` **11/11**:
  496 pure-math / 505 game / 6250 port-surface, 184 warnings, Release hash `702BA2CD2F9A6E52…`.
- Release headless baseline:
  - 256-part inertia synthesis: **8.7 µs/call** (the "Debug" label in `Multipart256Bench` is stale hardcoding; actually run with `-c Release`);
  - part AABB transform: **207.7 ns/part** (64 parts × 4096 calls ≈ 851 µs/pair);
  - 256×256 narrowphase: nested **271.7 µs** / SAP **21.27 µs**;
  - clip box: with clip **1.86 µs** vs without clip **10.80 µs**.
- Merged tree also fixed `Quaternion.identity → DQuaternion.identity` in two remote tests and added
  test references `Brutal.Core.Strings` / `Microsoft.Extensions.ObjectPool` (otherwise Verse static ctor fails).
- **In-game 256 flight / collision / PFView baseline still pending** (needs game and one-click scenes; does not block headless P0-1/P0-2 candidate ordering).

### Phase 1: P0 Low-Risk Caching / Invalidation (Do First)

- P0-1 propulsion map fingerprint O(parts) → O(entities/version).
- P0-2 fuel consumption lightweight invalidation (no incremental inertia yet).
- P2-2 main thrust axis cache (along the way).
- Acceptance: gates + one-click 12/12 + complex collision 32/32; `InertiaRecomputeCount` clearly drops in the same scene;
  physics state matches bit-identically / within existing tolerances.

**P0-1/P0-2 landed (2026-10-18, handoff §40)**:

- P0-1: `SpaceEntity.mapLinkVersion` + `GetPartLinkedMapIdsCached`; `GetGroupPropulsionSource`
  no longer scans per part, computing fingerprint only from map-link cache / map versions; attach / detach / primary-map switch / part-set changes all go through `NotifyMapLinksChanged()`.
- P0-2: `tankMassVersion` decoupled from `partSetVersion`; fuel consume / fill / mirror redistribution / leak only increment it,
  and group inertia fingerprint includes it; functional stats and group signals no longer recompute on every burn step.
- Targeted tests 19/19; full gate 11/11 (496 / 507 / 6250); mutation **26/26**; delivery artifact `D352327A…` deployed.
- **In-game A/B still missing**: one-click 12/12, 256-ship flight/collision/PFView, and before/after same-scene readings of physics step time and `InertiaRecomputeCount`.

### Phase 2: Collision Geometry

- P1-1 OBB SAT axis precomputation / matrix form.
- P1-2 part local geometry cache.
- Acceptance: random OBB cross-check + existing 32/32 + SAP bench non-regression; targets set by baseline, no preset percentages.

### Phase 3: Hit Detection and Rendering (Order Decided by Phase 0 Readings)

- If hit detection is hot: do local AABB coarse culling first, then evaluate SIMD draft.
- If PFView is hot: build ship-frame merged mesh cache; initially only for non-relief / regular part path.
- If either yields <5% or requires changing rendering contracts → abort and record.

### Phase 4: Incremental Inertia (Only If Phase 1 Readings Still Show Red)

- Incremental COM/inertia update on tank mass change; must preserve numerical stability and determinism tests.
- If `InertiaRecomputeCount` during full-load 256-part burn is already acceptable, skip it.

---

## §4 Readings to Add / Reuse (Checklist, Not Code)

- Existing: `PerfProbe` physics step / rotation inverse / aggregator shadow check, `InertiaRecomputeCount`,
  `CollisionNarrowphaseBench`, `Multipart256Bench`, in-game `[帧耗时]`.
- Planned additions (measurement build only):
  - `propulsionSourceCalls` / `propulsionSourcePartVisits`;
  - `fuelConsumeCalls` / `statsInvalidations` / `shipStatsRecalc`;
  - `hitPickCalls` / `hitPickPartVisits`;
  - PFView per-frame part count / submission count / merged-mesh rebuild count.
- All counters accumulate only under `PerfProbe.Enabled`; zero cost on production paths.

---

## §5 Acceptance Criteria

- Functionality: one-click acceptance 12/12, complex collision 32/32, 256-part assembly / inertia / bounding box / map-link all pass.
- Numerics: collision normal / depth / angular impulse, burn mass ledger, inertia / COM match baseline within established tolerances;
  cached paths add shadow verification (cached vs freshly computed).
- Performance: each candidate reports "target metric + same-round A/B + rolled back or not"; no conclusions from Debug numbers.
- Quality: 0 new ERRORs; warning count does not increase; per-step allocations do not increase.
- Close each batch before entering the next; do not start the next item without readings.

---

## §6 First-Batch Recommendation (Execute After Baseline)

If only one thing can be done first: **P0-1 + P0-2**.
Reason: they do not touch collision math or rendering contracts, yet directly eliminate per-step O(parts) scans and
fuel-driven full-ship stats/signal/inertia invalidation on 256-part ships; lowest risk and most direct observable gain.

Place P1 collision optimizations in batch 2, waiting until `CollisionNarrowphaseBench` and 256-ship contact readings confirm
"SAT axis computation / part collection" is indeed the primary cost.
