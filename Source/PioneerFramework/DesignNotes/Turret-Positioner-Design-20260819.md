> [English Translation](#english-translation)

---
design_type: design
created_at: 2026-08-19
---

# 先驱框架Lite（PFL）Map 炮塔定位机设计

> 创建日期：2026-08-19
> 定位：M4-F2「Map 炮塔 → 3D 射弹」桥接的正式设计（对应 [TODO.md §F2](./TODO.md) 与 [PFL-ClosedLoop-Plan-20260810.md](./PFL-ClosedLoop-Plan-20260810.md) 的 P1-3 / P1-5 / P1-6）。
> 参考实现：[SOS2but2D](../SOS2but2D/ShipTurret/CompTargetDesignator.cs)（定位机）+ [NeoTurretComp.cs](../SOS2but2D/ShipTurret/NeoTurretComp.cs)（炮塔锚点）。
>
> **状态标记**：⬜ 待办 ｜ 🔵 进行中 ｜ 🟡 待验证 ｜ ✅ 已完成 ｜ ⚪ 已废弃

---

## 1. 背景（Problem）

PFL 的战斗链路完整（`CombatManager` 射弹 / 命中 / 提前量），但武器来源缺失：`groupWeapons` 是等待填充的空容器（[CombatManager.cs](../Combat/CombatManager.cs) 注释）。空间站对射是核心玩法，需要把 **Pocket Map 上的炮塔建筑** 与 **3D 射弹** 桥接起来。

SOS2but2D 的设计精髓：**索敌逻辑集中到「定位机」建筑一处，N 个炮塔共享同一套目标判定，炮塔只当发射锚点**。本设计照搬该架构，并针对 PFL 的 3D 轨道语境重构。

## 2. 架构总览

```
Pocket Map（= 船）
  ├── CompMapDesignator（定位机：索敌大脑，一个管一组炮塔）
  │      ├─ 索敌: 遍历敌对 3D group → 半球射界过滤 → 距离判定
  │      ├─ 统一冷却 → 齐射
  │      └─ 驱动绑定锚点转向
  └── CompMapTurret × N（炮塔建筑：纯锚点）
         └─ TurretMount 列表（每锚点独立 WeaponInstance / 朝向 / 定位机绑定）
                └─ CombatManager.FireFromMapBuilding → 复用 FireWeapon 链路 → ProjectileInstance
```

## 3. 组件设计

### 3.1 CompMapTurret（炮塔建筑，锚点）

文件：`Base/Buildings/CompMapTurret.cs`

```csharp
public class CompProperties_MapTurret : CompProperties
{
    public string weaponDefName;       // WeaponDef 名
    public TurretMountSide mountSide;  // Both / Top / Bottom
    public float yOffset = 25f;        // 炮口相对船体表面在局部 Y 的偏移（米）
}

public enum TurretMountSide { Both, Top, Bottom }

public class CompMapTurret : ThingComp
{
    private List<TurretMount> mounts;  // PostSpawnSetup 按 mountSide 生成
}

public class TurretMount
{
    public TurretMountSide side;       // Top / Bottom（锚点个体）
    public WeaponInstance weapon;      // 独立状态机（冷却/过热/弹药，ammo 默认无限）
    public float rotation;             // 朝向角（船体局部系，度）
    public Thing boundDesignator;      // 绑定的定位机建筑
}
```

- **三种安装类型**：`Both` 生成 2 个锚点（上 + 下）；`Top` / `Bottom` 各 1 个。
- **渲染**：只渲染含 `Top` 的锚点（`Both` 也只画上炮）。朝向无反射——用原版 `Graphic` 的 `extraRotation` 参数：

```csharp
public override void PostDraw()
{
    base.PostDraw();
    if (topGraphic == null) return;
    topGraphic.Draw(parent.DrawPos, Rot4.North, parent, currentRotation); // 任意度数
}
```

- **Gizmo**：绑定 / 解绑定位机（FloatMenu 列出本地图同 faction 定位机）；`Both` 型提供「绑定上炮 / 绑定下炮」两个入口。
- **不引入反射**：SOS2 因复用原版 `Building_ShipTurret` 被迫用反射读私有 `top` 字段；PFL 炮塔是自建 `ThingDef`，朝向是 Comp 内 float + 自绘，无反射。

### 3.2 CompMapDesignator（定位机，索敌大脑）

文件：`Base/Buildings/CompMapDesignator.cs`

```csharp
public class CompProperties_MapDesignator : CompProperties
{
    public int cooldownTicks = 60;     // 统一齐射冷却
    public int scanIntervalTicks = 32; // 索敌扫描间隔
}

public class CompMapDesignator : ThingComp
{
    private List<TurretBinding> boundMounts;   // { Thing turret; TurretMountSide side; }
    private DesignatorMode mode;              // Manual / Auto
    private int manualTargetGroupId = -1;      // Manual 模式指定的敌对 group
    private int cooldownTicks;
    private bool autoFire = true;
}
```

- **模式**：
  - `Manual`：玩家指定敌对 group（Gizmo 从雷达/目标列表选择），射程内持续开火。
  - `Auto`：自动索敌**最近的敌对 group**（≤ `orbitalEngageRange`）。
- **索敌**（每 `scanIntervalTicks`）：遍历 `SpaceGameComp.GetAllGroups()`，条件：
  - `IsActive && IsCollidable`
  - 敌对 faction（`group.FactionId` 与定位机所属船不同）
  - 世界距离 ≤ `orbitalEngageRange`
  - **半球射界**：每个绑定锚点单独判定（见 §4）
- **齐射**（统一冷却到）：对每个**射界内**的绑定锚点：`weapon.Fire()` → `CombatManager.FireFromMapBuilding(...)`。
- **序列化**：`PostExposeData` 落盘绑定关系（Scribe 引用）、模式、手动目标。

### 3.3 MapCoordMapper（坐标映射基础设施，P1-3，F3 共享）

文件：`Base/Core/MapCoordMapper.cs`

```csharp
// 地图格（RimWorld 2D）→ 船体局部米坐标（y=0）
public static Vector3 MapCellToLocal3D(Map map, IntVec3 cell);

// 船体局部 → 世界（含船姿态旋转）；F2 开火与 F3 命中→Map 爆炸统一走这里
public static DVector3 LocalToWorld(SpaceEntity entity, DVector3 groupPos, Vector3 localMeters);

// 船体局部 3D → Map 场景 3D 坐标（xz=格映射，y=船体高度分量）；F3 贯穿弹道用
public static Vector3 ShipLocalToMapWorld(Map map, Vector3 shipLocalMeters);
```

### 3.4 CombatManager.FireFromMapBuilding（开火入口）

```csharp
public void FireFromMapBuilding(int groupId, WeaponInstance weapon,
    DVector3 spawnPos, DVector3 targetPos, DVector3? targetVelocity = null);
```

复用 `FireWeapon` 公共链路（提前量 / 卡膛检查 / 射弹生成 / 入格），不改动现有语义。

### 3.5 WeaponDef 新增字段

```csharp
public float orbitalEngageRange = 100000f;  // 轨道交战射程（米），炮塔索敌用
```

`maxRange`（默认 5000m）保留给 Ray 射线长度等原语义，两者互不干扰。

## 4. 坐标换算（关键：船在 3D 空间有朝向）

`SpaceEntity.Rotation`（`Quaternion`）为船姿态，**所有局部↔世界换算必须过它**：

```csharp
// 1. 锚点世界位置（炮口）
muzzleWorld = groupPos + entity.Position + entity.Rotation * (localXZ + (0, ±yOffset, 0));
//   localXZ = MapCoordMapper.MapCellToLocal3D(炮塔格)

// 2. 射界判定（船体局部系，船翻转后世界 +Y 不再是"上方"）
targetLocal = Quaternion.Inverse(entity.Rotation) * (targetWorld - (groupPos + entity.Position));
Top:    targetLocal.y > muzzleLocalY;
Bottom: targetLocal.y < muzzleLocalY;

// 3. 炮塔朝向角（地图平面 = 船体 xz 平面，贴图直接可用）
localDir = Quaternion.Inverse(entity.Rotation) * (targetWorld - muzzleWorld);
angle = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
```

## 5. 半球射界与锚点独立性

- 上锚点射界 = 船顶半球（局部 +Y），下锚点 = 船底半球（局部 -Y）。
- 目标几乎不可能同时在船顶与船底 → **上下锚点分开绑定定位机**，各自索敌、各自开火（`Both` 型 = 2 个锚点 2 门炮，仅渲染上炮）。
- 绑定粒度 = 锚点：`RegisterTurret(Thing turret, TurretMountSide side)`。

## 6. Defs（待实现）

`1.6/Defs/Things/Buildings_Turrets.xml`：

| defName | 类型 | 说明 |
|---|---|---|
| `PF_Building_Turret_Cannon_Top` | Top | 向上单侧 |
| `PF_Building_Turret_Cannon_Bottom` | Bottom | 向下单侧 |
| `PF_Building_Turret_Cannon_Both` | Both | 上下双侧 |
| `PF_Building_TargetDesignator` | 定位机 | 索敌建筑 |

- `designationCategory` 一律用 `Power`（项目约定）。
- 美术：**暂用原版铀炮素材**（texPath 指向 `Things/Building/Security/TurretGun_UraniumTop`，实现时从游戏 Defs 核准确切路径）。
- `WeaponDefs.xml` 补 `orbitalEngageRange`。

## 7. 已对齐决策（记录）

| # | 决策 | 结论 |
|---|---|---|
| 1 | 武器状态归属 | 每锚点持独立 `WeaponInstance`（复用冷却/过热/弹药状态机） |
| 2 | 索敌驱动 | 定位机建筑集中管理（照搬 SOS2），炮塔纯锚点 |
| 3 | 交战射程 | `WeaponDef` 新增 `orbitalEngageRange`，`maxRange` 原语义保留 |
| 4 | 绑定方式 | 手动 Gizmo 绑定（FloatMenu，照搬 SOS2） |
| 5 | 定位机模式 | 初始 Manual + Auto（OrbitalStrike 后置给 DMS:NF 轨道放大器） |
| 6 | 炮塔旋转 | 射界 UI 不做；朝向要做且**无反射**（Graphic.extraRotation 自绘） |
| 7 | 安装类型 | Both / Top / Bottom 三种建筑变体，只渲染上炮 |
| 8 | 双侧火力 | 上下锚点独立绑定定位机（半球射界），上下都有开火能力 |
| 9 | 船体朝向 | 所有换算过 `entity.Rotation`（Quaternion） |
| 10 | 美术 | 暂用原版铀炮素材 |
| 11 | 弹药 | `WeaponInstance.ammo` 默认无限；正式弹药链后置接入 F1 补给体系 |
| 12 | F3 贯穿载体 | Map 内弹丸用 **Mote**（性能最优：不占 thing 列表/无 ThinkTree/自动回收），不做 2D 投影，直接按真 3D 路径飞 |
| 13 | 贯穿伤害 | Map 内弹道为**纯视觉**；3D 命中结算即时保留，落点爆炸为视觉表现（内部二次伤害后置，非本期） |

## 8. F3 扩展：命中 → Map 三维贯穿弹道（Mote）

> 从「命中→坐标映射→瞬间爆炸」升级为**完整贯穿叙事**：3D 射弹命中船体后，船内（Map 场景）能看到一发炮弹沿真 3D 路径破壁飞来，落点爆炸。Map 场景本质是 Unity 3D 场景（`Thing.DrawPos` 含 y 高度），三维飞行是现成能力。

**路径来源（现成）**：`CheckSegmentGroupHit` 已计算射弹进入 Part AABB 的 `tEntry`：

```
入口点 = startPos + worldDir * tEntry（3D，船体外壁）
命中点 = hitEntryPoint（3D，Part 内）
路径   = 入口点 → 命中点（船体局部系中的 3D 直线）
```

**映射**：路径两端经 `MapCoordMapper.ShipLocalToMapWorld`（xz = 格映射，y = 船体高度分量）→ Map 场景 3D 坐标。

**生成**：目标 Map 上生成 `MoteThrown`，`exactPosition` 从入口点开始，`velocity` = 3D 方向 × 表现速度（时间放大：3D 穿透是瞬间，Map 内表现 0.5~1s）。Mote 自带 alpha/scale 曲线，可做"越飞越亮、落点爆闪"。

**落点**：Mote 到达命中点映射格 → 销毁并触发落点爆炸视觉（复用现有爆炸/视觉残留）。3D 侧伤害仍在命中瞬间即时结算，二者同步叙事。

**性能结论**：Mote 优于原版 Projectile（重：thing 列表/格物理/命中检测/ThingDef）与自定义 DrawMesh（每颗每帧一次 Draw Call + 手写生命周期）。空间站对射 = 少量炮弹短飞行，Mote 是语义 + 性能双最优。

## 9. 验收 / 待办

- **验收**：进游戏 → 地图建定位机 + 炮塔 → Gizmo 绑定 → 存在敌对 group → Auto 索敌 → 齐射 → 3D 射弹命中日志（复用 `[命中Part!]` 链路）；命中后目标 Map 内出现 Mote 贯穿弹道 → 落点爆炸。
- **后续衔接**：
  - P1-3 `MapCoordMapper`（含 `ShipLocalToMapWorld` 3D 映射）被 F3 贯穿弹道复用；
  - P1-7 调试入口整合（`CompDebugShipSpawner` 扩展炮塔测试）；
  - 落点二次伤害（船内建筑/人员）、弹药链、射界、多定位机目标分配在 DMS:NF 内容层正式化。

---

## English Translation

# PioneerFrameworkLite (PFL) Map Turret Designator Design

> Created: 2026-08-19
> Positioning: Formal design for the M4-F2 "Map turret → 3D projectile" bridge (corresponding to [TODO.md §F2](./TODO.md) and P1-3 / P1-5 / P1-6 of [PFL-ClosedLoop-Plan-20260810.md](./PFL-ClosedLoop-Plan-20260810.md)).
> Reference implementations: [SOS2but2D](../SOS2but2D/ShipTurret/CompTargetDesignator.cs) (designator) + [NeoTurretComp.cs](../SOS2but2D/ShipTurret/NeoTurretComp.cs) (turret anchor).
>
> **Status markers**: ⬜ Todo ｜ 🔵 In Progress ｜ 🟡 Pending Verification ｜ ✅ Completed ｜ ⚪ Deprecated

---

## 1. Background (Problem)

PFL's combat pipeline is complete (`CombatManager` projectiles / hits / lead), but weapon sources are missing: `groupWeapons` is an empty container waiting to be filled ([CombatManager.cs](../Combat/CombatManager.cs) comment). Space station duels are core gameplay, requiring a bridge between **turret buildings on Pocket Maps** and **3D projectiles**.

Core insight of SOS2but2D: **centralize targeting logic in a single "designator" building; N turrets share the same target evaluation, and turrets act only as firing anchors**. This design adopts that architecture and refactors it for PFL's 3D orbital context.

## 2. Architecture Overview

```
Pocket Map (= ship)
  ├── CompMapDesignator (designator: targeting brain, one manages a group of turrets)
  │      ├─ Targeting: iterate hostile 3D groups → hemisphere arc filter → range check
  │      ├─ Unified cooldown → volley
  │      └─ Drives bound anchor rotation
  └── CompMapTurret × N (turret building: pure anchor)
         └─ TurretMount list (independent WeaponInstance / facing / designator binding per anchor)
                └─ CombatManager.FireFromMapBuilding → reuses FireWeapon chain → ProjectileInstance
```

## 3. Component Design

### 3.1 CompMapTurret (Turret Building, Anchor)

File: `Base/Buildings/CompMapTurret.cs`

```csharp
public class CompProperties_MapTurret : CompProperties
{
    public string weaponDefName;       // WeaponDef 名
    public TurretMountSide mountSide;  // Both / Top / Bottom
    public float yOffset = 25f;        // 炮口相对船体表面在局部 Y 的偏移（米）
}

public enum TurretMountSide { Both, Top, Bottom }

public class CompMapTurret : ThingComp
{
    private List<TurretMount> mounts;  // PostSpawnSetup 按 mountSide 生成
}

public class TurretMount
{
    public TurretMountSide side;       // Top / Bottom（锚点个体）
    public WeaponInstance weapon;      // 独立状态机（冷却/过热/弹药，ammo 默认无限）
    public float rotation;             // 朝向角（船体局部系，度）
    public Thing boundDesignator;      // 绑定的定位机建筑
}
```

- **Three mounting types**: `Both` generates 2 anchors (top + bottom); `Top` / `Bottom` generate 1 each.
- **Rendering**: Only renders anchors containing `Top` (`Both` also draws only the top gun). Facing is reflection-free — uses vanilla `Graphic`'s `extraRotation` parameter:

```csharp
public override void PostDraw()
{
    base.PostDraw();
    if (topGraphic == null) return;
    topGraphic.Draw(parent.DrawPos, Rot4.North, parent, currentRotation); // 任意度数
}
```

- **Gizmo**: Bind / unbind designator (FloatMenu lists same-faction designators on the local map); `Both` provides two entries: "绑定上炮 / 绑定下炮" (bind top gun / bind bottom gun).
- **No reflection**: SOS2 was forced to use reflection to read the private `top` field because it reused vanilla `Building_ShipTurret`; PFL turrets are custom `ThingDef`s, so facing is a Comp float + custom draw with zero reflection.

### 3.2 CompMapDesignator (Designator, Targeting Brain)

File: `Base/Buildings/CompMapDesignator.cs`

```csharp
public class CompProperties_MapDesignator : CompProperties
{
    public int cooldownTicks = 60;     // 统一齐射冷却
    public int scanIntervalTicks = 32; // 索敌扫描间隔
}

public class CompMapDesignator : ThingComp
{
    private List<TurretBinding> boundMounts;   // { Thing turret; TurretMountSide side; }
    private DesignatorMode mode;              // Manual / Auto
    private int manualTargetGroupId = -1;      // Manual 模式指定的敌对 group
    private int cooldownTicks;
    private bool autoFire = true;
}
```

- **Modes**:
  - `Manual`: Player picks a hostile group (Gizmo from radar/target list), fires continuously within range.
  - `Auto`: Auto-targets **nearest hostile group** (≤ `orbitalEngageRange`).
- **Targeting** (every `scanIntervalTicks`): iterate `SpaceGameComp.GetAllGroups()`, conditions:
  - `IsActive && IsCollidable`
  - Hostile faction (`group.FactionId` differs from designator's ship)
  - World distance ≤ `orbitalEngageRange`
  - **Hemisphere firing arc**: evaluated separately per bound anchor (see §4)
- **Volley** (when unified cooldown expires): for each bound anchor **in arc**: `weapon.Fire()` → `CombatManager.FireFromMapBuilding(...)`.
- **Serialization**: `PostExposeData` persists bindings (Scribe references), mode, manual target.

### 3.3 MapCoordMapper (Coordinate Mapping Infrastructure, P1-3, Shared with F3)

File: `Base/Core/MapCoordMapper.cs`

```csharp
// 地图格（RimWorld 2D）→ 船体局部米坐标（y=0）
public static Vector3 MapCellToLocal3D(Map map, IntVec3 cell);

// 船体局部 → 世界（含船姿态旋转）；F2 开火与 F3 命中→Map 爆炸统一走这里
public static DVector3 LocalToWorld(SpaceEntity entity, DVector3 groupPos, Vector3 localMeters);

// 船体局部 3D → Map 场景 3D 坐标（xz=格映射，y=船体高度分量）；F3 贯穿弹道用
public static Vector3 ShipLocalToMapWorld(Map map, Vector3 shipLocalMeters);
```

### 3.4 CombatManager.FireFromMapBuilding (Firing Entry Point)

```csharp
public void FireFromMapBuilding(int groupId, WeaponInstance weapon,
    DVector3 spawnPos, DVector3 targetPos, DVector3? targetVelocity = null);
```

Reuses the shared `FireWeapon` pipeline (lead / jam check / projectile spawn / grid insertion) without changing existing semantics.

### 3.5 WeaponDef New Field

```csharp
public float orbitalEngageRange = 100000f;  // 轨道交战射程（米），炮塔索敌用
```

`maxRange` (default 5000m) is retained for original semantics like Ray length; the two do not interfere.

## 4. Coordinate Conversion (Critical: Ships Have 3D Orientation)

`SpaceEntity.Rotation` (`Quaternion`) is the ship's attitude; **all local↔world conversions must pass through it**:

```csharp
// 1. 锚点世界位置（炮口）
muzzleWorld = groupPos + entity.Position + entity.Rotation * (localXZ + (0, ±yOffset, 0));
//   localXZ = MapCoordMapper.MapCellToLocal3D(炮塔格)

// 2. 射界判定（船体局部系，船翻转后世界 +Y 不再是"上方"）
targetLocal = Quaternion.Inverse(entity.Rotation) * (targetWorld - (groupPos + entity.Position));
Top:    targetLocal.y > muzzleLocalY;
Bottom: targetLocal.y < muzzleLocalY;

// 3. 炮塔朝向角（地图平面 = 船体 xz 平面，贴图直接可用）
localDir = Quaternion.Inverse(entity.Rotation) * (targetWorld - muzzleWorld);
angle = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
```

## 5. Hemisphere Firing Arc and Anchor Independence

- Top anchor arc = ship top hemisphere (local +Y); bottom anchor = ship bottom hemisphere (local -Y).
- A target is almost never simultaneously above and below the ship → **top and bottom anchors bind to designators independently**, each targeting and firing on its own (`Both` = 2 anchors, 2 guns, only top gun rendered).
- Binding granularity = anchor: `RegisterTurret(Thing turret, TurretMountSide side)`.

## 6. Defs (To Be Implemented)

`1.6/Defs/Things/Buildings_Turrets.xml`:

| defName | Type | Description |
|---|---|---|
| `PF_Building_Turret_Cannon_Top` | Top | Upward single-side |
| `PF_Building_Turret_Cannon_Bottom` | Bottom | Downward single-side |
| `PF_Building_Turret_Cannon_Both` | Both | Top and bottom dual-side |
| `PF_Building_TargetDesignator` | Designator | Targeting building |

- `designationCategory` always uses `Power` (project convention).
- Art: **temporarily uses vanilla uranium turret assets** (`texPath` pointing to `Things/Building/Security/TurretGun_UraniumTop`; verify exact path from game Defs during implementation).
- Add `orbitalEngageRange` to `WeaponDefs.xml`.

## 7. Aligned Decisions (Record)

| # | Decision | Conclusion |
|---|---|---|
| 1 | Weapon state ownership | Each anchor holds an independent `WeaponInstance` (reuses cooldown/overheat/ammo state machine) |
| 2 | Targeting driver | Centralized in designator building (copied from SOS2); turret is pure anchor |
| 3 | Engagement range | Add `orbitalEngageRange` to `WeaponDef`, keep `maxRange` original semantics |
| 4 | Binding method | Manual Gizmo binding (FloatMenu, copied from SOS2) |
| 5 | Designator modes | Initially Manual + Auto (OrbitalStrike deferred to DMS:NF orbital amplifier) |
| 6 | Turret rotation | No firing-arc UI; facing rotation implemented **without reflection** (`Graphic.extraRotation` custom draw) |
| 7 | Mount types | Both / Top / Bottom 3 building variants, render top gun only |
| 8 | Dual-side fire | Top/bottom anchors bind designators independently (hemisphere arcs), both sides can fire |
| 9 | Ship attitude | All conversions pass through `entity.Rotation` (`Quaternion`) |
| 10 | Art | Temporarily use vanilla uranium turret assets |
| 11 | Ammo | `WeaponInstance.ammo` defaults infinite; formal ammo chain deferred to F1 resupply system |
| 12 | F3 penetration carrier | Map-side projectile uses **Mote** (best performance: no thing list / no ThinkTree / auto cleanup), no 2D projection, flies true 3D path |
| 13 | Penetration damage | Map-side trajectory is **visual only**; 3D hit settlement stays immediate, impact explosion is visual (internal secondary damage deferred, out of scope this phase) |

## 8. F3 Extension: Hit → Map 3D Penetrating Trajectory (Mote)

> Upgraded from "hit → coordinate map → instant explosion" to a **complete penetration narrative**: after a 3D projectile hits the hull, inside the ship (Map scene) a shell can be seen bursting through the wall along a true 3D path and exploding at the impact point. The Map scene is inherently a Unity 3D scene (`Thing.DrawPos` includes y height), so 3D flight is a built-in capability.

**Path source (already exists)**: `CheckSegmentGroupHit` already computes `tEntry` where the projectile enters the Part AABB:

```
入口点 = startPos + worldDir * tEntry（3D，船体外壁）
命中点 = hitEntryPoint（3D，Part 内）
路径   = 入口点 → 命中点（船体局部系中的 3D 直线）
```

**Mapping**: Both endpoints pass through `MapCoordMapper.ShipLocalToMapWorld` (xz = cell mapping, y = ship height component) → Map scene 3D coordinates.

**Spawning**: Spawn a `MoteThrown` on the target Map, `exactPosition` starting at the entry point, `velocity` = 3D direction × visual speed (time-dilated: 3D penetration is instant, Map visual plays over 0.5~1s). Mote has built-in alpha/scale curves for "brighter as it flies, flash on impact".

**Impact**: When Mote reaches the mapped impact cell → destroy and trigger impact explosion visual (reuse existing explosion/residue visuals). 3D-side damage still settles immediately at hit instant; both synchronize the narrative.

**Performance conclusion**: Mote beats vanilla `Projectile` (heavy: thing list / cell physics / hit detection / ThingDef) and custom `DrawMesh` (1 Draw Call per shell per frame + hand-rolled lifecycle). Space station duels = few shells, short flight; Mote is optimal in both semantics and performance.

## 9. Acceptance / Todo

- **Acceptance**: enter game → build designator + turret on map → bind via Gizmo → hostile group present → Auto targeting → volley → 3D projectile hit log (reuses `[命中Part!]` chain); after hit, Mote penetrating trajectory appears in target Map → impact explosion.
- **Downstream links**:
  - P1-3 `MapCoordMapper` (including `ShipLocalToMapWorld` 3D mapping) is reused by F3 penetrating trajectory;
  - P1-7 debug entry consolidation (`CompDebugShipSpawner` extended for turret testing);
  - Impact secondary damage (interior buildings/pawns), ammo chain, firing arcs, and multi-designator target assignment formalized in the DMS:NF content layer.
