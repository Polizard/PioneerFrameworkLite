> [English Translation](#english-translation)

---
design_type: design
created_at: 2026-08-29
---

# 定向能炮塔设计（PFL Ray 武器链补全）

> 施工状态 2026-08-29：T1a ✅ → T1a' ✅ → T1b ✅（预留未启用）→ T2 ✅ → T3 ✅ → T4 ✅ → T5 ✅ → T6 ✅。
> 代码全部完成：Release 编译通过（0 错误）、单元测试全绿（80+12）。DLL 已出到 `1.6/Assemblies/`。
> 详细日志 ✅（DebugDetailedCombat 下）：`[激光候选]`（候选船数+距离）→ `[激光slab]`（局部系线段/tEntry/命中距离，逐船）→ `[激光part]`（盒入口/partT/命中局部/船壳入口）→ `[激光命中判定]`（候选数+命中距离）；未命中带候选数。
> 测试场景 ✅（CompDebugShipSpawner 四个 Gizmo）：① 定向能对射（Auto 打 20km 敌站）② 遮挡验证（Manual 指 20km 远站 + 10km 近站挡路）③ 旋转命中验证（敌站 Z 轴 45°，验证旋转正确 part 检测）④ 多目标齐射（四方位敌站 4 炮齐射）。
> 待游戏内验证 🟡：日志链 + 旋转场景（[激光slab] 局部线段 45° 倾斜、[激光part] 命中局部 y≠0、船壳入口 y>0）+ 遮挡语义（近站挡路命中近站）。

> 定位：M4-F2 待办 #2「更多武器类型」中的 **Ray 定向能炮塔**。
> 前置：射弹炮塔全链已验证（[Turret-Implementation-Log-20260819.md](./Turret-Implementation-Log-20260819.md)）；本文在其上做「即时命中」变体，**复用同一套 Map 炮塔基础设施**。

---

## 0. 目标与非目标

### 目标
- 一种**不产生 3D 物理射弹**的炮塔：开火瞬间即命中目标（定向能/光束）。
- 命中后：目标 Part 伤害 + 目标 Map 上**贯通视觉弹**（入口在 Map 边缘，极速贯穿到命中格，"一条光束切进船体"）。
- 3D 侧保留光束视觉残留（`LaserBeamInstance`，60 tick 淡出）。
- 全链路接入现有基础设施：定位机索敌 → 整体式炮塔 → 出膛点 → 即时判定 → Map 落点。

### 非目标（本阶段不做）
- 穿透命中多船（遮挡语义：**只命中最近一艘**）。
- 光束偏转/拦截/护盾。
- 激光落点范围伤害与 pawn 伤害（沿用现有 `SpawnPenetrationMote` 落点建筑伤害语义，范围伤害仍在炮塔记录待办 #1）。
- 弹药链（`ammo` 保持无限）。

---

## 1. 核心架构决策

### 1.1 不生成 3D 射弹（与射弹炮塔的本质区别）

| | 射弹炮塔（Projectile） | 定向能炮塔（Ray） |
|---|---|---|
| 物理对象 | `ProjectileInstance` 入 CombatGrid | **无**（开火瞬间结算） |
| 检测时机 | 每 2 tick，对每发在飞射弹 | **仅开火那一瞬间**，一次性 |
| 飞行时间 | 有（弹速 5km/s，需提前量） | **零**（即时命中，无需提前量） |
| 命中几何 | 目标参考系（同轨高速，tunneling 防御） | 当前时刻世界系 slab 求交 |
| 时间流速 | 自动降 Combat 档（子弹时间） | 不触发 |

> 结论：定向能的检测成本是**每发一次性的**，比射弹炮塔"每 2 tick × 每发在飞"便宜一个量级。高速射弹检测的那套复杂度（目标参考系回退、segmentLength 防御、子弹时间）在定向能路径上**根本不会出现**。

### 1.2 检测方式 = 细网格正方体粗筛 + 射程过滤（A）∥ 细网格 DDA 走格（B，预留）

```
输入：spawnPos（出膛点世界坐标）、direction（世界系单位向量）、beamLength（光束长度）
endPos = spawnPos + direction × beamLength
候选收集（A）：
  ① 正方体粗筛：以 spawnPos 为中心、边长 2×beamLength 的正方体，收集其覆盖的
     战斗区块（CombatGrid 细网格 20km）内的所有船
  ② 射程过滤：dist(groupPos - spawnPos) ≤ beamLength（球内）
  ③ 过滤敌对/IsActive/IsCollidable → slab 最近命中（遮挡语义）
走格工具（B，预留）：CombatGrid.GetShipsNearSegment 薄封装（线段 DDA，候选更精确），
         射线当前不调用，等射程/规模变化或需要更紧候选时切换（切换点已留好，见 T2）
```

**为什么用战斗区块而不是粗网格 8 大区块**（2026-08-29 用户拍板）：
- 激光射程 50km 量级，正方体边长 2R=100km。粗网格大区块 1000km，正方体只压 **1** 个大区块，而整个月球系战场几十艘船都在同一大区块内 → 粗筛≈没筛。
- 战斗区块 20km：正方体覆盖 5×5×5=125 个细格，但**每格船少**（0-1 艘），粗筛后候选 ≈ 射程内实际船数。125 次字典查找（多数 miss）换取候选精确。
- **取舍边界**：正方体覆盖格数 ≈ (2R/20)³。射程 < ~100km 细网格优；到 200km 变 20³=8000 格爆炸，届时切粗网格（≤8 大区块）或线段 DDA（B）。格数按区间动态计算，无需硬编码。
- 复杂度：A = O(覆盖细格数 + 射程球内船数)；B = O(线段跨格数 + 每格船数)。两者收敛到同一个精确判定（slab + part）。

### 1.3 最近命中（遮挡语义，已确认）

- 光束沿直线飞行，路径上多艘船时命中 **tEntry 最小**的那一艘（与现有 `FireRayWeapon` 的 closestT 逻辑一致）。
- 命中后光束结束（不穿透），视觉残留 `LaserBeamInstance` 端点 = 命中点。

### 1.4 Map 落点贯通视觉弹（已确认）

- 命中目标 `entity.MapId >= 0` 时，在目标 Map 生成 `PFProjectile3D` 贯通视觉弹：
  - **入口点** = 命中点沿入射方向**反方向**延长到船体 AABB 六面（`MapCoordMapper.RayExitAabb` 反向复用，与出膛点几何对称）。
  - **落点** = 命中点映射格（现有 `ShipLocalToMapWorld`，y=0）。
  - `Launch3D(start=入口, end=落点, speedOverride=大值)` → 1~2 tick 贯穿，视觉是光束切进船体。
- 实现方式：给 [SpawnPenetrationMote](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L1467) 增加**可选入口点参数**；F3 射弹命中继续传"入口=落点"（瞬爆，现状不动），定向能传贯通入口。

### 1.5 光束视觉（已有）

- 命中/未命中都追加 `LaserBeamInstance`（60 tick 视觉残留，`systemBodyId` 已贯通渲染）。
- 光束颜色沿用 `WeaponDef.beamVisualColor`。

---

## 2. 射线检测优化专题（本设计的核心疑虑）

用户担心的"射线检测优化" = **定向能即时命中判定（raycast：光束与战场求交）怎么做又快又准**。结论拆成"快"与"准"两面：

### 2.1 "快"：瞬态成本 + 战斗区块正方体粗筛

| | 射弹炮塔（每 2 tick） | 定向能（每炮一次） |
|---|---|---|
| 检测频率 | 每 2 tick × 每发在飞（可能 30+ 发） | **开火那一瞬间，一次** |
| 单次成本 | 细网格 DDA 走格 + 候选 slab | 细网格正方体（~125 格）+ 射程过滤 + slab |
| 持续负担 | 高（战场全程） | **瞬态**（打完即走） |

- 定向能 raycast 是**瞬态成本**：正方体粗筛（125 次字典查找，多数 miss）+ 射程球内船数 slab，一炮成本可忽略。
- **粗筛正确性前提**：战斗区块（CombatGrid 细网格）位置由 `SyncAllShipsToGrid` 每 2 tick 更新（射弹检测同源，天然新鲜）；不依赖粗网格位置。
- 真正值得投入优化的持续成本在**射弹炮塔那条链**（每 2 tick × 每发在飞），不在定向能这里。

### 2.2 "准"：正确性优先于性能（本设计真正要做的事）

现 [FireRayWeapon](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L1546) 的暴力遍历骨架可以保留，但有两个正确性缺陷必须修：

1. **part 检测旋转**：现有实现用"世界方向在局部系延伸"（`localOrigin + dir*maxDist`），船无旋转时恰好成立，旋转时失效。→ 照 [CheckSegmentGroupHit](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L404) 的完整旋转处理写。
2. **遮挡语义**：现有 closestT 逻辑方向正确，但候选来自 `GetAllGroups()` 全量（含非敌对），需改为战斗区块正方体候选 + 射程过滤 + 过滤条件与射弹检测一致（敌对/IsCollidable/IsActive）。

### 2.3 与已弃置 `multi_projectile_optimization.md` 的关系

- 该文档的 Morton 化 / 全局 Part Morton / 跳表，属于"上百艘船混战"量级，Lite 当前不引入。
- 其中"优化二（完整 DDA）"已在 `GetShipsNearProjectile` 落地，是 B（走格预留）可直接复用的基础。

---

## 3. 技术节点拆解

### T1a：粗网格位置保鲜（独立正确性修复 ✅，非 raycast 必要）

**粗网格位置同步** ✅（2026-08-29 已实施，编译通过）：
- `SpaceGameComp` 新增 `Dictionary<int, DVector3> groupLastCoarsePos` + 公开 `SyncGroupToCoarseGrid(int groupId, DVector3 newPos)`：
  - 首次：`targetGrid.Add(group, newPos)`；
  - 后续：`targetGrid.Update(group, last, newPos)`（新旧格相同 O(1) 返回），再缓存 `last = newPos`。
- 统一入口：`RegisterGroup`（初始）+ `UpdateGroupOrbit`（轨道变更）+ `CombatManager.SyncAllShipsToGrid`（每 2 tick，已有每个 group 的新鲜位置 `GetGroupPos`）都走它，缓存与粗网格格坐标恒一致，不会用错误旧位置移除导致泄漏。
- `DestroyGroup` / `ExposeData`（PostLoadInit 重建）同步维护缓存。
- 说明：定向能 raycast 改走战斗区块后，此修复不再是 raycast 必要前提，但仍是独立正确性 bug 修复（粗网格还被射弹注册/渲染使用）。

### T1a'：CombatGrid 正方体覆盖查询 `CollectShipsInCube`（A 所需）

- `CombatGrid` 新增公开方法（细网格 20km，复用 `systemGrids` + `cells`）：
```csharp
/// <summary>收集以 center 为中心、边长 2×halfSize 的正方体覆盖的所有细网格内的船。
/// 覆盖格数 ≈ (2·halfSize/20)³；射程 50km → 5×5×5=125 格（多数不存在，TryGetValue 跳过）。</summary>
public void CollectShipsInCube(int systemBodyId, DVector3 center, double halfSize,
    HashSet<SpaceEntityGroup> results)
{
    // min = WorldToFineCell(center - halfSize), max = WorldToFineCell(center + halfSize)
    // 每维 min..max 闭区间三重循环 → grid.cells.TryGetValue → fCell.ships 汇入 results
}
```
- 射程过滤（球内）由调用方做：`dist(groupPos - spawnPos) ≤ beamLength`。

### T1b：CombatGrid 薄封装 `GetShipsNearSegment`（B，预留）

现有 `GetShipsNearProjectile` 是"射弹专用"签名（含 `startCell` 输入、`finalCell` 输出）。为不误用语义，加一个薄封装（**射线当前不调用**，仅留切换入口）：

```csharp
/// <summary>沿线段走格收集候选船（即时射线/射弹共用同一 DDA 核心；定向能预留）。</summary>
public void GetShipsNearSegment(int systemBodyId, DVector3 startPos, DVector3 endPos,
    HashSet<SpaceEntityGroup> results)
{
    // 内部复用现有 DDA（起点格 = WorldToFineCell(startPos)），丢弃 finalCell 语义
}
```

实现原则：**抽 DDA 核心为私有方法，两个公开入口共用**，不复制代码。

### T2：CombatManager 改造 `FireRayWeapon`（核心改动，A 起步）

- 光束长度：`weapon.def.maxRange`（Ray 语义 = 光束长度；Def 与 `orbitalEngageRange` 对齐，50km 量级）。
- **候选（A）**：`combatGrid.CollectShipsInCube(射手参考系, spawnPos, beamLength, 候选集)` → 射程过滤 `dist ≤ beamLength` → 过滤 `IsActive && IsCollidable && 敌对`。
- **候选（B，预留切换点）**：将来替换为 `GetShipsNearSegment` 走格结果，精确判定循环体不变——把"取候选"抽成一个私有方法 `CollectRayCandidates(...)`，A/B 两种来源都汇入同一个 HashSet，切换只改一行。
- 精确判定：对每个候选 group，**当前时刻** `GetGroupPos(group)` + Entity AABB（`±AabbHalfSize`）→ `RaySlabIntersection(startPos, endPos, ...)` → 取最小 `tEntry`（遮挡语义）。
- Part 级检测：**照 [CheckSegmentGroupHit](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L404) 的旋转正确版**写（命中点 → 局部系 → part slab），不照抄旧 `FireRayWeapon` 的"世界方向在局部系延伸"简化版。
- 命中 → Part `ApplyDamage`（OnDamaged/OnDestroyed 回调）→ `SpawnPenetrationMote` 贯通视觉弹（T3）→ `LaserBeamInstance`（端点到命中点）。
- 未命中 → `LaserBeamInstance`（端点到 endPos）。

### T3：`SpawnPenetrationMote` 贯通视觉弹参数化

- 新增可选参数：`DVector3? entryWorld = null`（世界系入口点）。
- 传入时：入口点映射到 Map（`ShipLocalToMapWorld` 同款逻辑，含高度规则），`Launch3D(start=入口世界, end=落点, landingCell, speedOverride=贯穿速)`，入口高度遵循炮塔记录 §2 的贯穿高度规则。
- 不传时：现状（入口=落点，1 tick 瞬爆），F3 射弹命中路径不动。
- 调用方（T2 命中分支）计算入口点：`MapCoordMapper.RayExitAabb(hitLocal, -入射方向local, -half, half)` → 出口即入口（与出膛 `RayExitAabb` 对称）。

### T4：WeaponDef 语义明确（Ray）

| 字段 | Ray 语义 | 现有 PF_Weapon_Laser |
|---|---|---|
| `maxRange` | **光束长度**（即时命中，= 索敌距离） | 3000 → **改 50000**（50km） |
| `orbitalEngageRange` | 定位机索敌距离（与光束长度对齐） | 默认 100000 → 50000 |
| `rayMaxLength` | 保留（视觉/衰减备用），现用 maxRange | 3000 → 50000 |
| `cooldownTicks` / `overheatThreshold` | 快速射击低伤害 | 30 / 20（保留） |
| `beamVisualColor` | 光束颜色 | (1, 0.3, 0.1) 可调 |

> 射程 50km：正方体覆盖 5×5×5=125 细格，处于战斗区块正方体粗筛的舒适区（射程 < ~100km）。

### T5：Defs

- 新增 `PF_Building_Turret_Laser`（激光炮塔）：整体式结构复刻 `PF_Building_Turret_Cannon`，`weaponDefName=PF_Weapon_Laser`，`designationCategory=Power`，texPath 用已验证路径（底座 TurretHeavy_Base + 炮头自绘）。
- 更新 `PF_Weapon_Laser`（T4 参数）。
- 命名空间节点用全名 `PioneerFramework.Combat.WeaponDef`（Lite 铁律）。

### T6：调试测试场景（CompDebugShipSpawner 新增 Gizmo）

「部署定向能对射场景」：
- 玩家空间站：定位机（Auto）+ 激光炮塔（`PF_Building_Turret_Laser`），自动绑定。
- 敌对空间站 20km 赤道面（vRel≈0），同现有 `SpawnTurretTest` 布局。
- 自动开启 `DebugDetailedCombat`。
- 验证点（日志链）：`[齐射详情]` → `[炮塔出膛]`（出膛面）→ `[激光发射]`（方向/射程）→ `[激光命中!]`（Part/HP）→ `[贯穿生成]`（Map 落点格）→ `[激光未命中]`（若有）。
- 遮挡验证（扩展）：第二个敌站置于光束路径上更近处，验证只命中近者。

---

## 4. 接入链路（全部复用现有）

```
Pocket Map（= 船）
  ├── CompMapDesignator（索敌：orbitalEngageRange，Auto/Manual）     ← 不动
  │      └─ FireVolley → CompMapTurret.Mount.weapon（Ray 武器）      ← 不动
  │             └─ MapCoordMapper.RayExitAabb 出膛点                 ← 不动
  │                    └─ CombatManager.FireFromMapBuilding → FireWeapon
  │                           └─ weaponType==Ray → FireRayWeapon（T2 改造）
  │                                  ├─ CollectRayCandidates
  │                                  │    └─ 战斗区块 CollectShipsInCube（T1a'）+ 射程过滤；B 走格预留
  │                                  ├─ slab 最近命中 → Part.ApplyDamage（复用）
  │                                  ├─ SpawnPenetrationMote 贯通视觉弹（T3）
  │                                  └─ LaserBeamInstance 光束残留（已有）
另：CombatManager.SyncAllShipsToGrid 每 2 tick 顺手 SyncGroupToCoarseGrid（T1a，粗网格保鲜独立修复）
```

改动面：**CombatGrid（+CollectShipsInCube 正方体查询 + GetShipsNearSegment 预留）、SpaceGameComp（+粗网格位置同步，已完成 ✅）、CombatManager（FireRayWeapon + SpawnPenetrationMote + SyncAllShipsToGrid 挂同步）、WeaponDefs.xml、Buildings_Turrets.xml、CompDebugShipSpawner（+1 场景）**。不触碰射弹炮塔已验证路径。

---

## 5. 验收标准（游戏内）

1. 部署定向能对射场景 → 定位机索敌 → 激光炮塔齐射。
2. 日志链完整：`[激光发射]` 射程 = 50km；`[激光命中!]` 目标 Part HP 下降；`[贯穿生成]` 落点格在目标 Map 边缘到命中格的贯通弹道。
3. 3D 视角：光束从出膛点直达命中点，60 tick 淡出。
4. 目标 Map 视角：一道极速贯穿弹切进船体，落点建筑伤害生效。
5. 无新红字/警告（对照炮塔记录 §3 已修复清单）。

## 6. 待办与风险

| # | 事项 | 风险/说明 |
|---|---|---|
| 1 | 贯通视觉弹入口点计算 ✅ | `RayExitAabb` 反向复用已实现（FireRayWeapon 内局部系入口 → SpawnPenetrationMote entryLocalMeters），命中点必在盒内，恒出射；入口 y<0 夹地面 |
| 2 | 光束长度 vs 索敌距离 ✅ | `PF_Weapon_Laser` maxRange=orbitalEngageRange=50000，索敌与光束同长 |
| 3 | part 检测旋转 ✅ | 已按 CheckSegmentGroupHit 的逆旋转写法重写（localStart/localEnd → rotInv → 局部 slab）；旧版"世界方向局部延伸 + 起点漏乘 maxRange"已废弃 |
| 4 | 激光视觉与 Map 贯通弹的时序 🟡 | 光束 60 tick、贯通弹 1~2 tick（dist/2），视觉节奏待实机确认 |
| 5 | 与射弹炮塔共用出膛点 🟡 | 激光炮塔走同一 RayExitAabb 出膛几何（[炮塔出膛] 日志），待实机确认 |
| 6 | 粗网格位置保鲜 ✅ | `SyncGroupToCoarseGrid` 挂在 `SyncAllShipsToGrid`，圆轨船不再漏筛；`groupLastCoarsePos` 与射弹粗网格注册互不干扰。已实施编译通过，游戏内验证待做 |
| 7 | 走格切换入口（B） ✅ 预留 | `CollectRayCandidates` 已抽好，方案 B `GetShipsNearSegment` 已实现（当前未调用）；射程 >~100km 或需要更紧候选时切换，只改一行 |

---

## English Translation

# Directed-Energy Turret Design (PFL Ray Weapon Chain Completion)

> Construction status 2026-08-29: T1a ✅ → T1a' ✅ → T1b ✅ (reserved, inactive) → T2 ✅ → T3 ✅ → T4 ✅ → T5 ✅ → T6 ✅.
> All code complete: Release build passed (0 errors), unit tests all green (80+12). DLL deployed to `1.6/Assemblies/`.
> Verbose logging ✅ (under DebugDetailedCombat): `[激光候选]` (candidate ship count + distance) → `[激光slab]` (local segment / tEntry / hit distance, per ship) → `[激光part]` (box entry / partT / hit local / hull entry) → `[激光命中判定]` (candidate count + hit distance); misses include candidate count.
> Test scenarios ✅ (four Gizmos on CompDebugShipSpawner): ① Directed-energy exchange (Auto fires at 20km enemy station) ② Occlusion verification (Manual aims at 20km far station + 10km near station blocking) ③ Rotation hit verification (enemy station rotated 45° around Z axis, verifying correct rotated part detection) ④ Multi-target salvo (4 turrets firing at stations in four directions).
> Pending in-game verification 🟡: log chain + rotation scenario (`[激光slab]` local segment tilted 45°, `[激光part]` hit local y≠0, hull entry y>0) + occlusion semantics (near blocking station takes the hit).

> Positioning: **Ray directed-energy turret** from M4-F2 todo #2 "more weapon types".
> Prerequisite: projectile turret full chain verified ([Turret-Implementation-Log-20260819.md](./Turret-Implementation-Log-20260819.md)); this doc builds an "instant-hit" variant on top, **reusing the exact same Map turret infrastructure**.

---

## 0. Goals and Non-Goals

### Goals
- A turret that **produces no 3D physical projectile**: hits the target the instant it fires (directed energy / beam).
- On hit: target Part damage + a **penetrating visual bolt** on the target Map (entering from the Map edge, streaking to the impact cell, "a beam slicing into the hull").
- 3D side retains a residual beam visual (`LaserBeamInstance`, 60-tick fade-out).
- Full chain hooks into existing infrastructure: designator targeting → integrated turret → muzzle point → instant hit check → Map impact point.

### Non-Goals (Not in This Phase)
- Piercing through multiple ships (occlusion semantics: **only hits the closest ship**).
- Beam deflection / interception / shields.
- Laser impact AoE damage and pawn damage (retains existing `SpawnPenetrationMote` impact building damage semantics; AoE stays in turret log todo #1).
- Ammo chain (`ammo` stays infinite).

---

## 1. Core Architectural Decisions

### 1.1 No 3D Projectile Spawned (Fundamental Difference from Projectile Turrets)

| | Projectile Turret (Projectile) | Directed-Energy Turret (Ray) |
|---|---|---|
| Physics object | `ProjectileInstance` entered into CombatGrid | **None** (resolved on firing instant) |
| Check timing | Every 2 ticks, per in-flight projectile | **Only at the firing instant**, one-shot |
| Flight time | Yes (5km/s bolt speed, requires lead) | **Zero** (instant hit, no lead needed) |
| Hit geometry | Target reference frame (co-orbital high speed, tunneling defense) | World-frame slab intersection at current instant |
| Time scale | Auto-drops to Combat mode (bullet time) | Does not trigger |

> Conclusion: directed-energy check cost is **one-shot per shot**, an order of magnitude cheaper than projectile turrets' "every 2 ticks × per in-flight bolt". High-speed projectile detection complexity (target-frame fallback, segmentLength guard, bullet time) **never appears** on the directed-energy path.

### 1.2 Detection = Fine-Grid Cube Broadphase + Range Filter (A) ∥ Fine-Grid DDA Traversal (B, Reserved)

```
Input: spawnPos (muzzle world pos), direction (world unit vector), beamLength (beam length)
endPos = spawnPos + direction * beamLength
Candidate collection (A):
  ① Cube broadphase: cube centered at spawnPos with side length 2*beamLength, collect all ships
     inside the combat cells (CombatGrid fine grid 20km) it covers
  ② Range filter: dist(groupPos - spawnPos) ≤ beamLength (within sphere)
  ③ Filter hostile / IsActive / IsCollidable → slab closest hit (occlusion semantics)
Traversal tool (B, reserved): thin wrapper CombatGrid.GetShipsNearSegment (segment DDA, tighter candidates),
         currently unused by rays; switch when range/scale changes or tighter candidates are needed (switch point ready, see T2)
```

**Why combat cells instead of 8 coarse-grid macro-cells** (decided by user 2026-08-29):
- Laser range is ~50km, cube side 2R=100km. Coarse macro-cells are 1000km, so the cube only overlaps **1** macro-cell, containing dozens of ships in the entire lunar theater → broadphase ≈ no filtering.
- Combat cells are 20km: cube covers 5×5×5=125 fine cells, but **few ships per cell** (0–1), so broadphase yields ≈ actual ships in range. 125 dictionary lookups (mostly misses) buy tight candidates.
- **Trade-off boundary**: covered cells ≈ (2R/20)³. Range < ~100km favors fine grid; at 200km it explodes to 20³=8000 cells, where you switch to coarse grid (≤8 macro-cells) or segment DDA (B). Cell count is computed dynamically from bounds, no hardcoding needed.
- Complexity: A = O(covered fine cells + ships in range sphere); B = O(cells crossed by segment + ships per cell). Both converge to the same exact check (slab + part).

### 1.3 Closest Hit (Occlusion Semantics, Confirmed)

- The beam travels in a straight line; with multiple ships along its path it hits the one with the **smallest tEntry** (consistent with existing `FireRayWeapon` closestT logic).
- On hit the beam terminates (no piercing); residual `LaserBeamInstance` endpoint = hit point.

### 1.4 Map Impact Penetrating Visual Bolt (Confirmed)

- When the hit target has `entity.MapId >= 0`, spawn a `PFProjectile3D` penetrating visual bolt on the target Map:
  - **Entry point** = extend from hit point **opposite** the incident direction to the ship AABB's 6 faces (reverse reuse of `MapCoordMapper.RayExitAabb`, geometrically symmetric with muzzle exit).
  - **Impact point** = mapped cell of hit point (existing `ShipLocalToMapWorld`, y=0).
  - `Launch3D(start=entry, end=impact, speedOverride=high)` → penetrates in 1–2 ticks, looking like a beam slicing into the hull.
- Implementation: add an **optional entry point parameter** to [SpawnPenetrationMote](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L1467); F3 projectile hits keep passing "entry=impact" (instant burst, unchanged), directed-energy passes the penetrating entry.

### 1.5 Beam Visual (Existing)

- Both hits and misses append a `LaserBeamInstance` (60-tick visual residual, `systemBodyId` already plumbed through rendering).
- Beam color reuses `WeaponDef.beamVisualColor`.

---

## 2. Raycast Optimization Deep Dive (Core Concern of This Design)

The user's concern about "raycast optimization" = **how to make directed-energy instant-hit checks (raycast against battlefield) both fast and accurate**. Split into "fast" and "accurate":

### 2.1 "Fast": Transient Cost + Combat-Cell Cube Broadphase

| | Projectile Turret (every 2 ticks) | Directed Energy (once per shot) |
|---|---|---|
| Check frequency | Every 2 ticks × in-flight bolts (potentially 30+) | **At firing instant, once** |
| Per-check cost | Fine-grid DDA traversal + candidate slab | Fine-grid cube (~125 cells) + range filter + slab |
| Sustained load | High (whole battle) | **Transient** (gone once fired) |

- Directed-energy raycast is a **transient cost**: cube broadphase (125 dict lookups, mostly misses) + slab on ships inside the range sphere; per-shot cost is negligible.
- **Broadphase correctness premise**: combat-cell (CombatGrid fine grid) positions are updated every 2 ticks by `SyncAllShipsToGrid` (same source as projectile checks, naturally fresh); does not rely on coarse-grid positions.
- The sustained cost worth optimizing lives in the **projectile turret chain** (every 2 ticks × in-flight bolts), not here.

### 2.2 "Accurate": Correctness Before Performance (What This Design Actually Fixes)

The existing [FireRayWeapon](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L1546) brute-force skeleton can be kept, but two correctness bugs must be fixed:

1. **Rotated part detection**: existing code extends "world direction in local frame" (`localOrigin + dir*maxDist`), which works only when the ship is unrotated and fails when rotated. → Rewrite following the full rotation handling in [CheckSegmentGroupHit](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L404).
2. **Occlusion semantics**: existing closestT logic points the right way, but candidates come from full `GetAllGroups()` (including non-hostiles). Switch to combat-cell cube candidates + range filter + same filter criteria as projectiles (hostile / IsCollidable / IsActive).

### 2.3 Relationship to Deprecated `multi_projectile_optimization.md`

- That document's Morton coding / global Part Morton / skip lists target "hundreds of ships brawling" scale, which Lite does not introduce now.
- Its "Optimization 2 (full DDA)" already landed in `GetShipsNearProjectile`, which B (reserved traversal) can directly reuse.

---

## 3. Technical Node Breakdown

### T1a: Coarse-Grid Position Freshness (Independent Correctness Fix ✅, Not Required for Raycast)

**Coarse-grid position sync** ✅ (implemented 2026-08-29, builds clean):
- `SpaceGameComp` adds `Dictionary<int, DVector3> groupLastCoarsePos` + public `SyncGroupToCoarseGrid(int groupId, DVector3 newPos)`:
  - First time: `targetGrid.Add(group, newPos)`;
  - Subsequent: `targetGrid.Update(group, last, newPos)` (O(1) return if same cell), then cache `last = newPos`.
- Unified entry: `RegisterGroup` (initial) + `UpdateGroupOrbit` (orbit change) + `CombatManager.SyncAllShipsToGrid` (every 2 ticks, already has fresh `GetGroupPos` for every group) all call it, keeping the cache strictly in sync with coarse-grid cell coords so stale positions never leak entries on removal.
- `DestroyGroup` / `ExposeData` (rebuilt in PostLoadInit) maintain the cache in lockstep.
- Note: after directed-energy raycasts moved to combat cells, this fix is no longer a raycast prerequisite, but remains a valid standalone bugfix (coarse grid is still used for projectile registration/rendering).

### T1a': CombatGrid Cube Coverage Query `CollectShipsInCube` (Required by A)

- Add public method on `CombatGrid` (20km fine grid, reuses `systemGrids` + `cells`):
```csharp
/// <summary>Collect all ships in fine-grid cells covered by the cube centered at center with side 2*halfSize.
/// Covered cells ≈ (2·halfSize/20)³; 50km range → 5×5×5=125 cells (mostly empty, skipped via TryGetValue).</summary>
public void CollectShipsInCube(int systemBodyId, DVector3 center, double halfSize,
    HashSet<SpaceEntityGroup> results)
{
    // min = WorldToFineCell(center - halfSize), max = WorldToFineCell(center + halfSize)
    // Triple closed-interval loop min..max per axis → grid.cells.TryGetValue → add fCell.ships to results
}
```
- Range filter (sphere) is done by caller: `dist(groupPos - spawnPos) ≤ beamLength`.

### T1b: CombatGrid Thin Wrapper `GetShipsNearSegment` (B, Reserved)

Existing `GetShipsNearProjectile` has a "projectile-specific" signature (with `startCell` input, `finalCell` output). To avoid misusing semantics, add a thin wrapper (**currently unused by rays**, switch hook only):

```csharp
/// <summary>Traverse cells along a segment to collect candidate ships (shared DDA core for instant ray/projectile; reserved for directed energy).</summary>
public void GetShipsNearSegment(int systemBodyId, DVector3 startPos, DVector3 endPos,
    HashSet<SpaceEntityGroup> results)
{
    // Internally reuses existing DDA (startCell = WorldToFineCell(startPos)), discards finalCell semantics
}
```

Implementation principle: **extract DDA core as a private method shared by both public entries**, zero code duplication.

### T2: CombatManager Refactor `FireRayWeapon` (Core Change, Starting with A)

- Beam length: `weapon.def.maxRange` (Ray semantics = beam length; Def aligned with `orbitalEngageRange`, ~50km).
- **Candidates (A)**: `combatGrid.CollectShipsInCube(shooterFrame, spawnPos, beamLength, candidates)` → range filter `dist ≤ beamLength` → filter `IsActive && IsCollidable && hostile`.
- **Candidates (B, reserved switch point)**: later swap in `GetShipsNearSegment` traversal results without touching the exact-hit loop — extract candidate gathering into a private `CollectRayCandidates(...)` method so A/B both feed the same HashSet, making the switch a one-line change.
- Exact check: for each candidate group, **current-instant** `GetGroupPos(group)` + Entity AABB (`±AabbHalfSize`) → `RaySlabIntersection(startPos, endPos, ...)` → keep smallest `tEntry` (occlusion semantics).
- Part-level check: **follow the rotation-correct version in [CheckSegmentGroupHit](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L404)** (hit point → local frame → part slab); do not copy old `FireRayWeapon`'s simplified "extend world dir in local frame".
- Hit → Part `ApplyDamage` (OnDamaged/OnDestroyed callbacks) → `SpawnPenetrationMote` penetrating visual bolt (T3) → `LaserBeamInstance` (endpoint at hit point).
- Miss → `LaserBeamInstance` (endpoint at endPos).

### T3: Parameterize `SpawnPenetrationMote` for Penetrating Visual Bolts

- Add optional parameter: `DVector3? entryWorld = null` (world-frame entry point).
- When provided: map entry point to Map (same logic as `ShipLocalToMapWorld`, including height rule), `Launch3D(start=entryWorld, end=impact, landingCell, speedOverride=penetrateSpeed)`, with entry height following the penetration height rule in turret log §2.
- When omitted: current behavior (entry=impact, 1-tick instant burst); F3 projectile hit path untouched.
- Caller (T2 hit branch) computes entry point: `MapCoordMapper.RayExitAabb(hitLocal, -incidentDirLocal, -half, half)` → exit equals entry (symmetric with muzzle `RayExitAabb`).

### T4: Clarify WeaponDef Semantics (Ray)

| Field | Ray Semantics | Existing PF_Weapon_Laser |
|---|---|---|
| `maxRange` | **Beam length** (instant hit, = targeting range) | 3000 → **50000** (50km) |
| `orbitalEngageRange` | Designator targeting range (aligned with beam length) | default 100000 → 50000 |
| `rayMaxLength` | Retained (visual/falloff reserve), currently uses maxRange | 3000 → 50000 |
| `cooldownTicks` / `overheatThreshold` | Rapid fire, low damage | 30 / 20 (kept) |
| `beamVisualColor` | Beam color | (1, 0.3, 0.1) tunable |

> 50km range: cube covers 5×5×5=125 fine cells, squarely in the comfort zone of combat-cell cube broadphase (range < ~100km).

### T5: Defs

- Add `PF_Building_Turret_Laser` (laser turret): integrated structure cloning `PF_Building_Turret_Cannon`, `weaponDefName=PF_Weapon_Laser`, `designationCategory=Power`, verified texPath (TurretHeavy_Base + custom-drawn barrel).
- Update `PF_Weapon_Laser` (T4 params).
- Namespace nodes use full name `PioneerFramework.Combat.WeaponDef` (Lite iron rule).

### T6: Debug Test Scenario (New Gizmo on CompDebugShipSpawner)

"Deploy directed-energy exchange scenario":
- Player station: designator (Auto) + laser turret (`PF_Building_Turret_Laser`), auto-bound.
- Hostile station 20km on equatorial plane (vRel≈0), same layout as existing `SpawnTurretTest`.
- Auto-enables `DebugDetailedCombat`.
- Verification points (log chain): `[齐射详情]` → `[炮塔出膛]` (exit face) → `[激光发射]` (direction/range) → `[激光命中!]` (Part/HP) → `[贯穿生成]` (Map landing cell) → `[激光未命中]` (if any).
- Occlusion verification (extension): place a second enemy station closer along the beam path and verify only the nearer one is hit.

---

## 4. Integration Chain (Reuses All Existing Systems)

```
Pocket Map (= ship)
  ├── CompMapDesignator (targeting: orbitalEngageRange, Auto/Manual)  ← untouched
  │      └─ FireVolley → CompMapTurret.Mount.weapon (Ray weapon)      ← untouched
  │             └─ MapCoordMapper.RayExitAabb muzzle point            ← untouched
  │                    └─ CombatManager.FireFromMapBuilding → FireWeapon
  │                           └─ weaponType==Ray → FireRayWeapon (T2 refactor)
  │                                  ├─ CollectRayCandidates
  │                                  │    └─ combat-cell CollectShipsInCube (T1a') + range filter; B traversal reserved
  │                                  ├─ slab closest hit → Part.ApplyDamage (reused)
  │                                  ├─ SpawnPenetrationMote penetrating visual bolt (T3)
  │                                  └─ LaserBeamInstance beam residual (existing)
Also: CombatManager.SyncAllShipsToGrid calls SyncGroupToCoarseGrid every 2 ticks (T1a, standalone coarse-grid freshness fix)
```

Change surface: **CombatGrid (+CollectShipsInCube cube query + GetShipsNearSegment reserved), SpaceGameComp (+coarse-grid pos sync, done ✅), CombatManager (FireRayWeapon + SpawnPenetrationMote + SyncAllShipsToGrid sync hook), WeaponDefs.xml, Buildings_Turrets.xml, CompDebugShipSpawner (+1 scenario)**. Does not touch the verified projectile turret path.

---

## 5. Acceptance Criteria (In-Game)

1. Deploy directed-energy exchange scenario → designator acquires target → laser turret fires volley.
2. Complete log chain: `[激光发射]` range = 50km; `[激光命中!]` target Part HP drops; `[贯穿生成]` landing cell traces a penetrating path from target Map edge to impact cell.
3. 3D view: beam runs straight from muzzle to hit point, fading out over 60 ticks.
4. Target Map view: an ultra-fast penetrating bolt slices into the hull; impact building damage applies.
5. No new red errors/warnings (checked against turret log §3 resolved list).

## 6. Todo and Risks

| # | Item | Risk / Notes |
|---|---|---|
| 1 | Penetrating visual bolt entry computation ✅ | Reverse reuse of `RayExitAabb` implemented (local-frame entry in FireRayWeapon → SpawnPenetrationMote entryLocalMeters); hit point is guaranteed inside box, always exits; entry y<0 clamped to ground |
| 2 | Beam length vs. targeting range ✅ | `PF_Weapon_Laser` maxRange=orbitalEngageRange=50000, targeting matches beam length |
| 3 | Rotated part detection ✅ | Rewritten with inverse rotation matching CheckSegmentGroupHit (localStart/localEnd → rotInv → local slab); old "extend world dir in local frame + missing maxRange on origin" deprecated |
| 4 | Timing between laser visual and Map penetrating bolt 🟡 | Beam 60 ticks, penetrating bolt 1–2 ticks (dist/2); visual pacing pending live test |
| 5 | Shared muzzle point with projectile turrets 🟡 | Laser turret uses same RayExitAabb exit geometry (`[炮塔出膛]` log), pending live test |
| 6 | Coarse-grid position freshness ✅ | `SyncGroupToCoarseGrid` hooked into `SyncAllShipsToGrid`; circular-orbit ships no longer missed; `groupLastCoarsePos` does not interfere with projectile coarse-grid registration. Implemented and compiled, in-game verification pending |
| 7 | Traversal switch hook (B) ✅ Reserved | `CollectRayCandidates` extracted, Scheme B `GetShipsNearSegment` implemented (unused); switch with one line when range >~100km or tighter candidates needed |
