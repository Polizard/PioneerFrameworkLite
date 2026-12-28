> [English Translation](#english-translation)

---
design_type: implementation
created_at: 2026-08-19
---

# 先驱框架Lite（PFL）Map 炮塔实现记录

> 创建日期：2026-08-19
> 定位：M4-F2（Map 炮塔 → 3D 射弹桥接）与 F3（命中 → Map 贯穿弹道）的**技术实现记录**。
> 设计文档见 [Turret-Positioner-Design-20260819.md](./Turret-Positioner-Design-20260819.md)；本文档记录代码落地、踩坑修复与待办。
>
> **状态标记**：✅ 已完成 ｜ 🔵 进行中 ｜ ⬜ 待办

---

## 1. 架构总览（已实现 ✅，2026-08-29 整体式改造后）

> **2026-08-29 系统性修改**：① 上下分体式（Top/Bottom 双锚点）→ **整体式单炮塔**（单 TurretMount，360° 无射界限制）；② 废除上下表面炮口偏移（±yOffset），改为 **出膛点生成**——Map 出膛视觉弹沿瞄准方向飞出本船 AABB 六面（`MapCoordMapper.RayExitAabb`，与 F3 命中共用 slab 几何），物理层射弹在出膛碰撞点生成（Map→3D 转换，F2/F3 对称）。详见 [整体式炮塔改造-20260829](#2026-08-29-整体式炮塔改造)。

```
Pocket Map（= 船）
  ├── CompMapDesignator（定位机：索敌大脑）
  │      ├─ Manual / Auto 索敌（敌对 faction、orbitalEngageRange；360° 无射界过滤）
  │      ├─ 统一冷却齐射（偶数物理步对齐开火）
  │      └─ 驱动绑定炮塔朝向
  └── CompMapTurret × N（整体式炮塔：纯锚点）
         └─ TurretMount（单武器 / 朝向 / 定位机绑定）
                ├─ 出膛点 = 炮口射线 ∩ 本船 AABB 六面（MapCoordMapper.RayExitAabb）
                ├─ CombatManager.FireFromMapBuilding → FireWeapon 链路 → 3D ProjectileInstance（出膛点生成）
                └─ PFProjectile3D 出膛视觉弹（visualOnly：纯视觉，不碰撞己方建筑）
```

**文件**：
- `Base/Buildings/CompMapTurret.cs`：整体式炮塔锚点（单 TurretMount；无反射 Graphic.extraRotation 渲染）
- `Base/Buildings/CompMapDesignator.cs`：定位机（索敌/齐射/360° 射界/出膛点解算/出膛视觉弹/序列化/诊断日志）
- `Base/Core/MapCoordMapper.cs`：格↔船局部↔世界 3D 映射 + `RayExitAabb`（六面出膛点）
- `Combat/PFProjectile3D.cs`：Map 内三维贯穿弹（原版 Projectile 子类；`visualOnly` 纯视觉模式）
- `Combat/CombatManager.cs`：FireFromMapBuilding（复用 FireWeapon）/ SpawnPenetrationMote
- `Defs/Things/Buildings_Turrets.xml`：整体式炮塔 `PF_Building_Turret_Cannon` + 定位机（tickerType=Normal）
- `Defs/Misc/Projectiles_Shell.xml`：PF_Projectile_Shell
- `Defs/Combat/WeaponDefs.xml`：orbitalEngageRange / projectileSpeed

## 2. 坐标与物理规范（✅）

| 规范 | 值 |
|---|---|
| 地图中心 ↔ 船体局部原点 | 地图中心 = entity.Position（Part.localPosition = 0） |
| 1 格 | = 1 米（Part = mapWidth×50m×mapHeight） |
| AABB 面积 | = 地图面积（`AabbHalfSize = BoundsSize × 0.5`，不再 2 倍放大） |
| AABB 高度 | 50m = 内部 10m（船体）+ 上下各 20m 缓冲 |
| 空间站 Part | `isIndestructible = true`（无血条，存亡由 Map 内建筑决定） |
| 射弹物理基准 | physicsTick（double），deltaTime = physicsTick 差值不截断 |
| 开火对齐 | 偶数物理步（`TicksGame & 1`） |
| 降速 | `SetCombatModeImmediate`：射弹生成瞬间进 Combat 档（1/60） |
| 天体位置 | 解析函数接受 double physicsTick（int 化会致 1/60x 下集体闪现） |

**贯穿弹道入口高度规则**（AABB = Map + 上下各 25m，中间 10m 是船体）：
```
|hitY| ≤ 5m（船体厚度内）且入射角小（|vy|/|v| < 10%）
  → y = 0（贴地命中船体墙体，Map 2D 表现）
其他（缓冲空间 / 大角度）
  → y = hitY + sign(vy)×5m，夹到 ≥ 0（Map 无地下）
落点（爆炸）：恒 y = 0
```

## 3. 踩坑记录（关键 bug 与修复）

| # | 症状 | 根因 | 修复 |
|---|---|---|---|
| 1 | 定位机完全不工作 | 建筑 Def 缺 `<tickerType>`（默认 Never，CompTick 不跑） | 4 建筑加 `tickerType=Normal` |
| 2 | 只打一发就哑火 | `WeaponInstance` 冷却无人 tick（炮塔武器未注册 groupWeapons） | `CompMapTurret.CompTick` 每 tick 更新武器状态 |
| 3 | 射弹脱靶 650m | 提前量用**绝对速度**外推目标（`targetPos + targetVel×t`），共轨场景偏出 AABB | 改相对外推 `targetPos + vRel×t` |
| 4 | 轨迹折线（降速前瞬移 19.7km） | 降速生效前 Normal 档 physicsTick 1s/tick 大步进 | `SetCombatModeImmediate`（射弹生成即 Combat）+ 开火对齐偶数步 |
| 5 | 折线（渲染离散点） | 渲染插值 `cachedRenderTick`（physicsTick）与 `lastUpdateRealTick`（TicksGame）单位错位 | 插值统一用 physicsTick 基准 |
| 6 | 尾迹伸缩抖动 | 尾迹连 `proj.prevPosition`（物理点，每 2 tick 跳 167m） | 改固定长度拖尾（沿 velocity 反方向） |
| 7 | 射弹/场景集体闪现 | 天体位置 `GetBodyWorldPosition` 收 int tick，1/60x 下每 60 real tick 跳 1 秒 | 方案 C：天体解析函数 int → double physicsTick |
| 8 | 落点爆炸 NRE 刷屏 | `GenExplosion.DoExplosion` 在太空 Pocket Map 上 terrain/roof 缺失 | 改纯 Mote 视觉（爆闪+烟） |
| 9 | 贯穿弹从地图中心刷出 | 入口点基于 2 倍放大 AABB 出界，兜底 clamp 到 center | AABB 1:1 后入口=地图边缘，clamp 仅防御 |
| 10 | 红字 `Could not find PFMoteShell` | 类已删但游戏侧旧 Def（Motes_Shell.xml）残留 | 删旧 Def；后续清理注意同步游戏侧 |
| 11 | 红字 `Exception ticking PF_Projectile_Shell` | `base.Impact` 先 Destroy，之后 `Position.GetEdifice(Map)` 用已销毁射弹 | 伤害/视觉移到 base.Impact 之前，先缓存 Map/Position |
| 12 | 警告 `Look rotation viewing vector is zero` | 垂直贯穿时 xz 方向零向量 | 覆盖 `ExactRotation` 防御 |
| 13 | **射弹生成后立即误判命中（2026-08-29，全方位场景暴露）** | 开火对齐偶数 tick，与 CombatManager 更新同 tick：`deltaTime=0`（射弹未移动）+ `dtPhysics=0`（目标参考系无回退）→ 相对线段长 0m → slab 检测零方向恒命中（`tEntry=-Inf tExit=Inf`）→ 射弹误判命中遍历到的第一个 group（六发水平弹全打中 G6） | ① `FireWeapon` 补初始化 `prevUpdatePhysicsTick`（默认 0 会让首步 dtPhysics 巨大负数）；② `CheckSegmentGroupHit` 防御：`segmentLength<0.5m` 时 `return false`（无有效相对位移跳过检测，下一物理步恢复后正常判定） |

## 4. 调试场景（✅）

`CompDebugShipSpawner` Gizmo「部署炮塔对射测试场景」（2026-08-29 改为整体式版）：
- 玩家空间站（同步轨道 28,560km），**不倾斜**：目标在船体局部 y≈0（赤道面），旧半球射界下"无炮可开"，现 360° 射界正常开火
- 定位机 + 整体式炮塔 `PF_Building_Turret_Cannon`（单绑定）
- 敌对空间站（60×60，同高度圆轨 → vRel≈0 精确命中），20km 间距
- 射弹 5km/s（可观察），命中后敌对 Map 内贯穿弹 + 落点伤害
- 出膛验证：日志 `[炮塔出膛]` 输出六面出膛面（0x- 1x+ 2y- 3y+ 4z- 5z+）与出膛点局部/世界坐标；本场景应为 x+ 侧面（exitFace=1）

`CompDebugShipSpawner` Gizmo「部署全方位炮塔对射场景」（2026-08-29 新增）：
- 玩家站不旋转，6 座整体式炮塔各配一台定位机（Manual 各指一个敌站），敌站分布在六方位 20km：±x/±z（赤道面）→ 期望出膛面 1/0/5/4（四侧面），±y（轨道面法向）→ 期望出膛面 3/2（上/下表面）
- 一次齐射即可通过 `[炮塔出膛]` 日志验证 360° 射界解除 + 六面出膛碰撞点（含上/下表面——旧半球射界需上下分体双锚点，现单炮塔全打）
- 依赖 `CompMapDesignator.DebugSetManualTarget`（调试辅助，等价 Gizmo「指定目标」）
- 精确炮击验证（2026-08-29 加入）：G2(+x 敌站) 定位机预设精确炮击点 (40,30)（60×60 站 → 船心偏移 +10m），日志 `[精确炮击]` 显示偏移量、`[贯穿生成]` 落点格应落在 (40,30) 附近

`CompDebugShipSpawner` Gizmo「部署精确炮击测试场景」（2026-08-29 新增）：
- 目标敌舰位于玩家船**正下方**（世界 -y 20km）→ 期望出膛面 y-（面2），出膛点局部 (≈0,-25,≈0)
- 定位机预设精确炮击点 (40,30)（船心偏移 +10m x），敌舰地图 (40,30) 显示红色标记
- 验证：正下方出膛、瞄准偏移（`[精确炮击]` 日志）、红色标记、落点格 ≈ (40,30)（`[贯穿生成]`）

## 5.1 精确炮击（2026-08-29 新增）

参考 [SOS2but2D CompTargetDesignator.cs](../SOS2but2D/ShipTurret/CompTargetDesignator.cs)（`preciseTargetCell` + `Find.Targeter.BeginTargeting` 选格）。

- **语义**：定位机 Gizmo「设置精确炮击点」→ 锁定目标敌舰（有 Map 者）并跳转其地图 → 点选一格 → 瞄准目标从「船心」偏移到「该格对应的世界点」（格 → 船体局部米 y=0 → `MapCoordMapper.LocalToWorld` 含目标姿态旋转，随船运动/旋转保持）。
- **实现**：`CompMapDesignator` 新增 `preciseStrikeGroupId` + `preciseStrikeCell`（Scribe 落盘）；`GetAimTargetPosition` 统一被 `FireVolley` / `UpdateMountRotations` 使用；目标失效自动清除；`DebugSetPreciseStrike` 调试辅助。
- **日志**：`[精确炮击]`（详细日志）输出瞄准格 / 船心偏移 / 世界瞄准点；`[炮塔出膛]` 出膛方向随偏移点偏转。

## 5. 2026-08-29 整体式炮塔改造（系统性修改记录）

| 项 | 旧（上下分体） | 新（整体式 360°） |
|---|---|---|
| 炮塔结构 | `TurretMountConfig`(Both/Top/Bottom) × `TurretMountSide`(Top/Bottom)，最多 2 锚点 | 单 `TurretMount`（单武器实例），无枚举 |
| 射界 | 半球（上锚点打局部 +Y / 下锚点打局部 -Y），`InHemisphere` 过滤 | 360° 无死角，删除射界过滤 |
| 炮口位置 | 地图格局部 + `yOffset`(±25m) 上下表面偏移 | 地图格局部（y=0）→ 射线出膛点 |
| 物理弹生成点 | 上下表面偏移点（`muzzleLocal.y += ±yOffset`） | 本船 AABB 六面碰撞点（`MapCoordMapper.RayExitAabb`，与 F3 slab 几何对称） |
| Map 侧表现 | 仅炮口长烟 | 出膛视觉弹 `PFProjectile3D`（`visualOnly`：不碰撞己方建筑、无伤害）+ 长烟 |
| Defs | `PF_Building_Turret_Cannon_Top/Bottom/Both` 三变体 | 单一 `PF_Building_Turret_Cannon` |
| 绑定 API | `RegisterTurret(Thing, TurretMountSide)` | `RegisterTurret(Thing)` |

- **关键决策**：出膛点预计算（开火瞬间射线-盒求交）而非事件驱动——与 F3 对称（物理判定先行、Map 视觉随行），零延迟、确定性、不依赖 Map 弹道 tick 时序。
- **详细调试日志（2026-08-29 新增）**：`CombatManager.DebugDetailedCombat`（静态开关）+ `DebugProjectileProbeInterval`（射弹探针，默认 30 tick/条）。日志覆盖全链：`[齐射详情]`（目标状态）→ `[炮塔详情]`（射线输入/出射距离）→ `[炮塔出膛]`（始终输出：出膛面/碰撞点/距离/武器状态）→ `[出膛视觉弹]` → `[射弹生成]`/`[开火详情]`（物理弹生成/出膛偏移/速度继承）→ `[射弹探针]`（飞行状态）→ `[命中详情]`/`[命中Part!]`/`[贯穿生成]`（命中与 Map 映射）。测试场景 `SpawnTurretTest` 自动开启，CompDebugShipSpawner 有「详细战斗日志」Gizmo 开关。
- **单元测试**：`MapCoordMapperTests` 新增 `RayExitAabb` 六面出射用例（轴对齐六面 / 对角线最近面 / 偏移炮口 / 零方向防御），全部通过。
- **验收（游戏内）**：`[炮塔出膛]` 日志验证出膛面与碰撞点；赤道面目标（旧半球射界全过滤）现正常开火命中。

## 6. 等待完成（⬜ 待办）

| # | 事项 | 说明 | 衔接 |
|---|---|---|---|
| 1 | 落点范围伤害 / pawn 伤害 | 当前落点只对命中建筑造成 Bomb 伤害；范围爆炸与 pawn 伤害搁置（原 GenExplosion 太空 Map NRE 需先解决） | P3 二次伤害 |
| 2 | 更多武器类型 | 当前只有直线贯穿弹（Projectile）；Missile 制导 / Drone / Ray 的 Map 内表现未做 | WeaponType 扩展 |
| 3 | 空间站战损闭环 | Part 无血条后，空间站失效判定 = 关键建筑（定位机/炮塔/发电）被毁；需正式化"建筑摧毁→功能失效→实体失活" | P3 |
| 4 | 多定位机目标分配 | 当前一台定位机 = 全部炮塔齐射同一目标；无"不同炮塔组打不同目标"分配（俯冲射界已随 360° 整体式废弃） | DMS:NF 内容层 |
| 5 | 弹药链 | `WeaponInstance.ammo` 默认无限；正式弹药接 F1 补给体系 | P2 |
| 6 | ~~射界 UI（arc 配置）~~ | ⚪ 已废弃：整体式 360° 无射界限制 | — |
| 7 | 炮塔专属美术 | 暂用原版铀炮素材（底座 TurretHeavy_Base + 炮头 TurretSniper_Top） | M5 资产 |
| 8 | 调试入口整合 | P1-7：发射/着陆/dV 补给/炮塔测试统一入口（炮塔部分已并入 CompDebugShipSpawner） | P1-7 |
| 9 | DMS:NF 接入 | 轨道设施控制终端（OrbitalEntityCatalog）、敌对事件钩子 | P2/P3 |
| 10 | **船-船碰撞 tunneling（扫掠膨胀盒）** | 无 Map 碰撞测试发现：物理步 dt=2s，B 以 30m/s 靠近时每步 60m，超过 AABB 重叠窗口（A 半宽30+B旋转后25=55m），离散采样点可能全部落空 → B 穿过 A 无碰撞（运行 1/5 命中、运行 3/4 穿过，2/4 概率）。**已实施并游戏内验证通过（2026-08-23/24）**：① 扫掠膨胀盒——SyncAllShipsToGrid 顺手存上一步位置，CheckShipCollisions 用「当前 AABB ∪ 上一步 AABB」并集检测（每对 +6 比较，零新增 tick，免疫组件 tick 顺序）；② 分离量用**当前实际盒**重叠量（扫掠盒 oz 含整段运动路径长度，直接分离会推飞——A/B 各 2441 m/s 时 oz≈4900m 曾把船推飞）；③ 纯 tunneling（当前不重叠）→ 射线-AABB 求交停于接触点，**停前 ExitCircularOrbit**（圆轨目标位置是解析的，直接改 position 无效）；④ `ResolveTunneled`/`RayAabb` + 48 测试。**验证结果**：B(旋转45°) 撞击等效 30 m/s 正确分离、|B-A| 稳定 89m；C(旋转30°) tunneling 正确拦截。旋转感知盒 GetWorldAabb 全链路工作正常 ✅ | 物理健壮性 |

---

## English Translation

# PioneerFrameworkLite (PFL) Map Turret Implementation Log

> Created: 2026-08-19
> Positioning: **Technical implementation log** for M4-F2 (Map turret → 3D projectile bridge) and F3 (hit → Map penetrating trajectory).
> Design doc: [Turret-Positioner-Design-20260819.md](./Turret-Positioner-Design-20260819.md); this document records code landing, bug fixes, and todos.
>
> **Status markers**: ✅ Completed ｜ 🔵 In Progress ｜ ⬜ Todo

---

## 1. Architecture Overview (Implemented ✅, After 2026-08-29 Monolithic Refactor)

> **2026-08-29 systematic changes**: (1) Split top/bottom dual-anchor → **monolithic single turret** (single `TurretMount`, 360° no firing-arc limit); (2) Removed top/bottom surface muzzle offsets (±yOffset), changed to **muzzle-exit spawning** — Map visual exit projectile flies along the aim direction out through the 6 faces of the ship's AABB (`MapCoordMapper.RayExitAabb`, sharing slab geometry with F3 hits), while the physical projectile spawns at the exit hit point (Map→3D transform, symmetric with F2/F3). Details in [2026-08-29 Monolithic Turret Refactor](#5-2026-08-29-monolithic-turret-refactor-systematic-change-log).

```
Pocket Map (= ship)
  ├── CompMapDesignator (designator: targeting brain)
  │      ├─ Manual / Auto targeting (hostile faction, orbitalEngageRange; 360° no arc filter)
  │      ├─ Unified cooldown volley (even physics-step aligned fire)
  │      └─ Drives bound turret facing
  └── CompMapTurret × N (monolithic turret: pure anchor)
         └─ TurretMount (single weapon / facing / designator binding)
                ├─ Exit point = muzzle ray ∩ ship's 6 AABB faces (MapCoordMapper.RayExitAabb)
                ├─ CombatManager.FireFromMapBuilding → FireWeapon chain → 3D ProjectileInstance (spawned at exit point)
                └─ PFProjectile3D visual exit projectile (visualOnly: visual only, does not collide with friendly buildings)
```

**Files**:
- `Base/Buildings/CompMapTurret.cs`: monolithic turret anchor (single `TurretMount`; reflection-free `Graphic.extraRotation` rendering)
- `Base/Buildings/CompMapDesignator.cs`: designator (targeting / volley / 360° arc / exit-point solver / visual exit projectile / serialization / diagnostic logs)
- `Base/Core/MapCoordMapper.cs`: cell ↔ ship local ↔ world 3D mapping + `RayExitAabb` (6-face exit point)
- `Combat/PFProjectile3D.cs`: 3D penetrating projectile inside Map (vanilla `Projectile` subclass; `visualOnly` visual-only mode)
- `Combat/CombatManager.cs`: `FireFromMapBuilding` (reuses `FireWeapon`) / `SpawnPenetrationMote`
- `Defs/Things/Buildings_Turrets.xml`: monolithic turret `PF_Building_Turret_Cannon` + designator (`tickerType=Normal`)
- `Defs/Misc/Projectiles_Shell.xml`: `PF_Projectile_Shell`
- `Defs/Combat/WeaponDefs.xml`: `orbitalEngageRange` / `projectileSpeed`

## 2. Coordinate and Physics Specifications (✅)

| Specification | Value |
|---|---|
| Map center ↔ ship local origin | Map center = `entity.Position` (`Part.localPosition = 0`) |
| 1 cell | = 1 meter (Part = mapWidth×50m×mapHeight) |
| AABB footprint | = map footprint (`AabbHalfSize = BoundsSize × 0.5`, no longer 2× enlarged) |
| AABB height | 50m = 10m interior (hull) + 20m buffer above and below |
| Space station Part | `isIndestructible = true` (no HP bar; survival determined by buildings on Map) |
| Projectile physics basis | `physicsTick` (double), `deltaTime` = `physicsTick` diff untruncated |
| Fire alignment | Even physics steps (`TicksGame & 1`) |
| Slowdown | `SetCombatModeImmediate`: enters Combat tier (1/60) the instant projectile spawns |
| Celestial positions | Analytical functions accept double `physicsTick` (int cast causes collective teleporting at 1/60x) |

**Penetrating trajectory entry height rule** (AABB = Map + 25m top/bottom, middle 10m is hull):
```
|hitY| ≤ 5m (within hull thickness) and shallow incidence (|vy|/|v| < 10%)
  → y = 0 (ground-level hit on hull wall, Map 2D representation)
Otherwise (buffer space / steep angle)
  → y = hitY + sign(vy)×5m, clamped to ≥ 0 (Map has no underground)
Impact point (explosion): always y = 0
```

## 3. Troubleshooting Log (Key Bugs and Fixes)

| # | Symptom | Root Cause | Fix |
|---|---|---|---|
| 1 | Designator completely inactive | Building Def missing `<tickerType>` (defaults to Never, `CompTick` never runs) | Added `tickerType=Normal` to 4 buildings |
| 2 | Fires one shot then goes silent | Nobody ticks `WeaponInstance` cooldown (turret weapons not registered in `groupWeapons`) | `CompMapTurret.CompTick` updates weapon state every tick |
| 3 | Projectiles miss by 650m | Lead calculation extrapolated target using **absolute velocity** (`targetPos + targetVel×t`), drifting out of AABB in co-orbital scenes | Changed to relative extrapolation `targetPos + vRel×t` |
| 4 | Zigzag trajectory (19.7km teleport before slowdown) | Before slowdown took effect, Normal tier `physicsTick` took large 1s/tick steps | `SetCombatModeImmediate` (Combat mode on spawn) + align fire to even steps |
| 5 | Zigzag (discrete render points) | Render interpolation mismatched `cachedRenderTick` (`physicsTick`) and `lastUpdateRealTick` (`TicksGame`) units | Unified interpolation to `physicsTick` basis |
| 6 | Trail stretches and jitters | Trail connected to `proj.prevPosition` (physics point jumping 167m every 2 ticks) | Changed to fixed-length trail (opposite `velocity`) |
| 7 | Projectiles/scene collectively teleport | Celestial `GetBodyWorldPosition` took int tick; at 1/60x jumped 1 second every 60 real ticks | Option C: celestial analytical function int → double `physicsTick` |
| 8 | Impact explosion NRE spam | `GenExplosion.DoExplosion` missing terrain/roof on space Pocket Map | Changed to pure Mote visual (flash + smoke) |
| 9 | Penetrating shell spawns from map center | Entry point based on 2× enlarged AABB went out of bounds, fallback clamped to center | With 1:1 AABB, entry = map edge; clamp is defensive only |
| 10 | Red error `Could not find PFMoteShell` | Class deleted but old game-side Def (`Motes_Shell.xml`) remained | Deleted old Def; keep game side synced during future cleanups |
| 11 | Red error `Exception ticking PF_Projectile_Shell` | `base.Impact` destroys first, then `Position.GetEdifice(Map)` accessed destroyed projectile | Moved damage/visuals before `base.Impact`, cached `Map`/`Position` first |
| 12 | Warning `Look rotation viewing vector is zero` | Zero xz direction vector during vertical penetration | Overrode `ExactRotation` defensively |
| 13 | **Projectile falsely hits immediately on spawn (2026-08-29, exposed by omnidirectional scene)** | Fire aligned to even tick, same tick as `CombatManager` update: `deltaTime=0` (projectile unmoved) + `dtPhysics=0` (no target frame rollback) → relative segment length 0m → zero-direction slab test always hits (`tEntry=-Inf tExit=Inf`) → projectile falsely hit first iterated group (all 6 horizontal shots hit G6) | (1) `FireWeapon` initializes `prevUpdatePhysicsTick` (default 0 made first step `dtPhysics` huge negative); (2) `CheckSegmentGroupHit` guard: if `segmentLength<0.5m` return `false` (skip when no effective relative displacement; resumes next physics step) |

## 4. Debug Scenes (✅)

`CompDebugShipSpawner` Gizmo "部署炮塔对射测试场景" (updated to monolithic version 2026-08-29):
- Player space station (geosynchronous 28,560km), **untilted**: target at ship local y≈0 (equatorial plane); previously "no turret can fire" under hemisphere arcs, now fires normally with 360° arc
- Designator + monolithic turret `PF_Building_Turret_Cannon` (single binding)
- Hostile space station (60×60, same circular orbit altitude → vRel≈0 exact hit), 20km spacing
- Projectile 5km/s (observable), spawns penetrating shell + impact damage inside hostile Map on hit
- Exit verification: log `[炮塔出膛]` outputs 6-face exit face (0x- 1x+ 2y- 3y+ 4z- 5z+) and local/world exit coordinates; in this scene should be x+ side (`exitFace=1`)

`CompDebugShipSpawner` Gizmo "部署全方位炮塔对射场景" (added 2026-08-29):
- Player station unrotated, 6 monolithic turrets each paired with a designator (Manual each targeting one hostile station), hostile stations distributed at 20km in 6 directions: ±x/±z (equatorial) → expected exit faces 1/0/5/4 (4 sides), ±y (orbit normal) → expected exit faces 3/2 (top/bottom faces)
- One volley verifies via `[炮塔出膛]` log that 360° arc is unlocked + all 6 exit faces work (including top/bottom — old hemisphere arc needed split dual anchors, now a single turret hits all)
- Relies on `CompMapDesignator.DebugSetManualTarget` (debug helper equivalent to Gizmo "指定目标")
- Precision strike verification (added 2026-08-29): G2 (+x hostile station) designator presets precision strike cell (40,30) (60×60 station → +10m offset from ship center), log `[精确炮击]` shows offset, `[贯穿生成]` impact cell should land near (40,30)

`CompDebugShipSpawner` Gizmo "部署精确炮击测试场景" (added 2026-08-29):
- Target hostile ship located **directly below** player ship (world -y 20km) → expected exit face y- (face 2), local exit point (≈0,-25,≈0)
- Designator presets precision strike cell (40,30) (+10m x offset from ship center), red marker shown at (40,30) on hostile ship map
- Verifies: directly-below exit, aim offset (`[精确炮击]` log), red marker, impact cell ≈ (40,30) (`[贯穿生成]`)

## 5.1 Precision Strike (Added 2026-08-29)

Reference [SOS2but2D CompTargetDesignator.cs](../SOS2but2D/ShipTurret/CompTargetDesignator.cs) (`preciseStrikeCell` + `Find.Targeter.BeginTargeting` cell selection).

- **Semantics**: Designator Gizmo "设置精确炮击点" → lock target hostile ship (with Map) and jump to its map → click a cell → aim target offsets from "ship center" to "world point corresponding to that cell" (cell → ship local meters y=0 → `MapCoordMapper.LocalToWorld` including target attitude rotation, maintained as ship moves/rotates).
- **Implementation**: `CompMapDesignator` adds `preciseStrikeGroupId` + `preciseStrikeCell` (Scribe persisted); `GetAimTargetPosition` used uniformly by `FireVolley` / `UpdateMountRotations`; auto-clears if target invalid; `DebugSetPreciseStrike` debug helper.
- **Logs**: `[精确炮击]` (verbose log) outputs aim cell / offset from ship center / world aim point; `[炮塔出膛]` exit direction deflects toward offset point.

## 5. 2026-08-29 Monolithic Turret Refactor (Systematic Change Log)

| Item | Old (Split Top/Bottom) | New (Monolithic 360°) |
|---|---|---|
| Turret structure | `TurretMountConfig` (Both/Top/Bottom) × `TurretMountSide` (Top/Bottom), up to 2 anchors | Single `TurretMount` (single weapon instance), no enum |
| Firing arc | Hemisphere (top anchor hits local +Y / bottom hits local -Y), `InHemisphere` filter | 360° no blind spots, arc filter deleted |
| Muzzle position | Map cell local + `yOffset` (±25m) top/bottom surface offset | Map cell local (y=0) → ray exit point |
| Physical projectile spawn | Top/bottom surface offset point (`muzzleLocal.y += ±yOffset`) | Ship AABB 6-face hit point (`MapCoordMapper.RayExitAabb`, symmetric with F3 slab geometry) |
| Map-side visual | Muzzle long smoke only | Visual exit projectile `PFProjectile3D` (`visualOnly`: no collision with friendly buildings, no damage) + long smoke |
| Defs | `PF_Building_Turret_Cannon_Top/Bottom/Both` 3 variants | Single `PF_Building_Turret_Cannon` |
| Binding API | `RegisterTurret(Thing, TurretMountSide)` | `RegisterTurret(Thing)` |

- **Key decision**: Exit point is precomputed (ray-box intersection at fire instant) rather than event-driven — symmetric with F3 (physics decision first, Map visuals follow), zero latency, deterministic, independent of Map trajectory tick timing.
- **Verbose debug logs (added 2026-08-29)**: `CombatManager.DebugDetailedCombat` (static toggle) + `DebugProjectileProbeInterval` (projectile probe, default 30 tick/line). Logs cover full chain: `[齐射详情]` (target state) → `[炮塔详情]` (ray input / exit distance) → `[炮塔出膛]` (always output: exit face / hit point / distance / weapon state) → `[出膛视觉弹]` → `[射弹生成]`/`[开火详情]` (physical projectile spawn / exit offset / velocity inheritance) → `[射弹探针]` (flight state) → `[命中详情]`/`[命中Part!]`/`[贯穿生成]` (hit and Map mapping). Test scene `SpawnTurretTest` auto-enables it; `CompDebugShipSpawner` has "详细战斗日志" Gizmo toggle.
- **Unit tests**: `MapCoordMapperTests` adds `RayExitAabb` 6-face exit cases (axis-aligned 6 faces / diagonal nearest face / offset muzzle / zero-direction guard), all passing.
- **Acceptance (in-game)**: `[炮塔出膛]` log verifies exit face and hit point; equatorial targets (previously filtered out by hemisphere arcs) now fire and hit normally.

## 6. Pending Work (⬜ Todo)

| # | Item | Description | Link |
|---|---|---|---|
| 1 | Impact AoE damage / pawn damage | Currently impact only deals Bomb damage to the hit building; AoE explosion and pawn damage deferred (vanilla GenExplosion space Map NRE must be solved first) | P3 secondary damage |
| 2 | More weapon types | Currently only straight penetrating shell (Projectile); Map-side visuals for Missile guidance / Drone / Ray not done | WeaponType expansion |
| 3 | Space station combat-loss loop | With indestructible Parts, station failure = key buildings (designator / turret / power) destroyed; formalize "building destroyed → function offline → entity deactivated" | P3 |
| 4 | Multi-designator target assignment | Currently 1 designator = all turrets volley same target; no "different turret groups target different ships" assignment (dive arc deprecated with 360° monolithic) | DMS:NF content layer |
| 5 | Ammo chain | `WeaponInstance.ammo` defaults infinite; formal ammo connects to F1 resupply system | P2 |
| 6 | ~~Firing arc UI (arc config)~~ | ⚪ Deprecated: monolithic 360° has no arc limit | — |
| 7 | Dedicated turret art | Temporarily uses vanilla uranium turret art (base TurretHeavy_Base + top TurretSniper_Top) | M5 assets |
| 8 | Debug entry consolidation | P1-7: unified entry for launch/landing/dV resupply/turret tests (turret portion merged into CompDebugShipSpawner) | P1-7 |
| 9 | DMS:NF integration | Orbital facility control terminal (`OrbitalEntityCatalog`), hostile event hooks | P2/P3 |
| 10 | **Ship-to-ship collision tunneling (swept inflated box)** | Found in mapless collision test: physics step dt=2s; B approaching at 30m/s moves 60m per step, exceeding AABB overlap window (A half-width 30 + rotated B 25 = 55m), so discrete samples can miss entirely → B passes through A without colliding (run 1/5 hit, run 3/4 missed, 2/4 rate). **Implemented and verified in-game (2026-08-23/24)**: (1) Swept inflated box — `SyncAllShipsToGrid` saves previous position in passing, `CheckShipCollisions` tests union "current AABB ∪ previous AABB" (+6 compares per pair, zero new ticks, immune to component tick order); (2) Separation magnitude uses **current actual box** overlap (swept box oz includes entire motion path; direct separation launches ships flying — at A/B each 2441 m/s, oz≈4900m previously launched ships away); (3) Pure tunneling (not currently overlapping) → ray-AABB intersection stops at contact point, **`ExitCircularOrbit` before stopping** (circular orbit target position is analytical; directly editing position has no effect); (4) `ResolveTunneled`/`RayAabb` + 48 tests. **Verification**: B (rotated 45°) impact equiv 30 m/s separates properly, `|B-A|` stable at 89m; C (rotated 30°) tunneling properly intercepted. Rotation-aware box `GetWorldAabb` works end-to-end ✅ | Physics robustness |
