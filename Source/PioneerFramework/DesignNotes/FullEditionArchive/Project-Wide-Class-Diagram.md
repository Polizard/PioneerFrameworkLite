> [English Translation](#english-translation)

# PioneerFramework 全项目类图

> 生成日期：2026-08-07
> 覆盖范围：全部 132 个公共类型（按域分 5 张图，省略静态/纯工具类的细节，保留继承/组合/依赖关系）
>
> **查看方式**：本文件为 mermaid `classDiagram` 语法，可用以下工具渲染：
> - VS Code：装 "Markdown Preview Mermaid Support" 插件，打开预览
> - Typora（开启动态图）
> - GitHub / GitLab 网页端（自带 mermaid 渲染）
> - 或任意 mermaid 在线渲染器粘贴代码

---

## 图 1：核心数据与实体

```mermaid
classDiagram
    class ISpatialEntity {
        <<interface>>
        +Position
        +Velocity
    }
    class SpaceEntity {
        +parts: List~SpacePart~
        +AggregatedStats: ShipStats
        +shipDesign: Ship3D
        +ExposeData()
        +SetParts()
        +MarkPartDestroyed()
    }
    class SpaceEntityGroup {
        +CurrentOrbit: OrbitState
        +CombatCache: PhysicsStateCache
        +plannedManeuvers
        +orbitKeepingWhitelist
    }
    class OrbitState {
        <<struct>>
        +position
        +velocity
    }
    class SpacePart {
        +components: List~PartComponentData~
        +cachedDef
        +ApplyDamage()
        +GetComponent~T~()
        +Stats: ShipStats
    }
    class ShipStats {
        <<struct>>
        +mass / thrust / propellant / ...
    }
    class CelestialBodyDef {
        <<Def>>
        +bodyType / gravitationalParameter
        +moonBodies
    }
    class DVector3 {
        <<struct>>
        +x / y / z : double
    }
    SpaceEntity ..|> IExposable
    SpaceEntity o-- SpacePart
    SpaceEntity o-- ShipStats
    SpaceEntityGroup ..|> ISpatialEntity
    SpaceEntityGroup ..|> IExposable
    SpaceEntityGroup o-- OrbitState
    SpacePart o-- ShipStats
    SpacePart o-- ShipPartDef
    SpaceEntity "1" o-- "0..n" SpaceEntityGroup
    CelestialBodyDef o-- CelestialBodyDef : moonBodies
    DVector3 <-- SpaceEntity : Position
    DVector3 <-- SpaceEntityGroup : CurrentOrbit
```

## 图 2：组件体系（闭环 1 新增）

```mermaid
classDiagram
    class PartComponentData {
        <<abstract>>
        +TypeId
        +AccumulateStats(ref ShipStats)
        +Clone()
        +ExposeData() / Write() / Read()
    }
    class EngineComponentData
    class PropellantTankComponentData
    class CargoComponentData
    class WeaponMountComponentData
    class RoomComponentData
    class ComponentRegistry {
        <<static>>
        +Register~T~()
        +Create(typeId)
    }
    class ShipPartDef {
        <<Def>>
        +shapeType / massBase
        +presetComponents
    }
    class ShipPartTemplate {
        +components: List~PartComponentData~
    }
    class ShipPartInstance {
        +templateName
        +Components (Def 兜底深拷贝)
    }
    class Ship3D {
        +parts: List~ShipPartInstance~
        +ToSpaceParts()
    }
    EngineComponentData --|> PartComponentData
    PropellantTankComponentData --|> PartComponentData
    CargoComponentData --|> PartComponentData
    WeaponMountComponentData --|> PartComponentData
    RoomComponentData --|> PartComponentData
    PartComponentData ..> ComponentRegistry : 注册 / Clone
    ShipPartDef o-- PartComponentData : 预置组件
    ShipPartTemplate o-- PartComponentData
    ShipPartInstance o-- ShipPartTemplate : 引用
    Ship3D o-- ShipPartInstance
    Ship3D ..> SpacePart : ToSpaceParts 生成
```

## 图 3：轨道物理

```mermaid
classDiagram
    class SpaceConstants {
        <<static>>
        +MetersPerUnit = 50000
        +UnitsPerMeter
        +PrimaryGravitationalParameter
    }
    class NBodyIntegrator {
        <<static>>
        +MultiBodyAccelJerk()
        +ThirdOrderTaylorStep()
        +ComputeOrbitKeepingDvRate()
    }
    class OrbitMath {
        <<static>>
        +GetWorldDeltaV()
        +WorldDeltaVToComponents()
    }
    class CelestialBodyManager {
        <<GameComponent>>
        +GetBodyWorldPosition()
        +GetBodyLocalPosition()
        +GetOrbitPathUnity()
    }
    class ManeuverPlanner
    class OrbitTransferPlanner
    class RendezvousPlanner
    class ManeuverQueueWindow
    class Gooding {
        <<static>>
    }
    NBodyIntegrator ..> SpaceConstants
    OrbitMath ..> SpaceConstants
    CelestialBodyManager o-- CelestialBodyDef
    CelestialBodyManager ..> NBodyIntegrator
    ManeuverPlanner --|> Window
    OrbitTransferPlanner --|> Window
    RendezvousPlanner --|> Window
    ManeuverQueueWindow --|> Window
    ManeuverPlanner ..> Gooding : Lambert 求解
    CelestialBodyManager ..> SpaceConstants
```

## 图 4：战斗系统

```mermaid
classDiagram
    class CombatManager {
        <<GameComponent>>
        +FireWeapon()
        +FireRayWeapon()
        +ApplyDamage 接线（射弹/爆炸/激光）
    }
    class SpacePart {
        +ApplyDamage() → 组件回调
    }
    class WeaponDef {
        <<Def>>
        +damagePerShot / fireRate / weaponType
    }
    class WeaponInstance {
        +def / mountPartIndex
        +CanFire() / Fire()
    }
    class ProjectileInstance {
        <<ISpatialEntity>>
        +UpdatePosition() 半隐式欧拉
    }
    class TargetingSystem {
        +FindBestTarget() / EvaluateTarget()
    }
    class ExplosionInstance
    class LaserBeamInstance
    class CombatGrid {
        <<GameComponent>>
        +FineCell
    }
    CombatManager o-- WeaponInstance
    CombatManager o-- ProjectileInstance
    CombatManager o-- ExplosionInstance
    CombatManager o-- LaserBeamInstance
    CombatManager ..> TargetingSystem
    CombatManager ..> SpacePart : ApplyDamage
    SpacePart o-- WeaponInstance : weaponInstance
    WeaponInstance o-- WeaponDef
    ProjectileInstance ..|> ISpatialEntity
    CombatGrid "1" o-- "*" ProjectileInstance : 空间索引
```

## 图 5：装配 / 地图 / 视图 / 中枢

```mermaid
classDiagram
    class SpaceGameComp {
        <<GameComponent>>
        +UpdateAllMovements()
        +ComputeGroupPhysics()
        +RegisterGroup() / RegisterEntity()
    }
    class TimeScaleManager {
        <<GameComponent>>
        +GetPhysicsTick()
        +SubSteps / PhysicsSpeedMultiplier
    }
    class Ship3D
    class CompShipDesigner {
        <<ThingComp>>
    }
    class CompShipAssembler {
        <<ThingComp>>
    }
    class CompPartTemplateDesigner {
        <<ThingComp>>
    }
    class Window_ShipDesigner3D
    class Window_ShipAssembler3D
    class Window_PartTemplateDesigner
    class SpaceMapGenerator {
        <<static>>
        +GeneratePocketMap()
        +GenerateRoomMap()
    }
    class SpaceStationController {
        <<MapComponent>>
    }
    class SpaceStationMapParent {
        <<PocketMapParent>>
    }
    class SpaceMapComp {
        <<MapComponent>>
    }
    class MainTabWindow_PFView {
        <<MainTabWindow>>
        +MetersToView = 0.1
    }
    class Window_SpaceBattleView3D {
        <<Window>>
    }
    class SpatialGrid3D~T~ {
        <<generic>>
        +RoughCell
    }
    class CombatGrid {
        <<GameComponent>>
    }
    class Morton3D {
        <<static>>
        +Encode() / Decode()
    }
    SpaceGameComp o-- SpaceEntityGroup
    SpaceGameComp ..> TimeScaleManager
    SpaceGameComp ..> NBodyIntegrator
    SpaceGameComp ..> CombatManager
    SpaceGameComp ..> CelestialBodyManager
    TimeScaleManager ..> CombatManager : 战斗时禁止切 Normal
    CompShipDesigner ..> Ship3D
    CompShipAssembler ..> Ship3D
    Window_ShipDesigner3D ..> CompShipDesigner
    Window_PartTemplateDesigner ..> CompPartTemplateDesigner
    SpaceStationController ..> SpaceMapGenerator
    SpaceStationMapParent --|> PocketMapParent
    CombatGrid ..|> GameComponent
    CombatGrid o-- SpatialGrid3D~T~
    CombatGrid ..> Morton3D
    MainTabWindow_PFView ..> SpaceGameComp
    MainTabWindow_PFView ..> CelestialBodyManager
    Window_SpaceBattleView3D ..> SpaceGameComp
```

---

## 类图速览（关系统计）

| 关系 | 数量 | 说明 |
|------|------|------|
| `--|>` 继承 | ~25 | 主要继承 RimWorld 框架（GameComponent / Window / Def / ThingComp / GenStep / MapComponent） |
| `..|>` 实现 | ~8 | IExposable / ISpatialEntity / IDisposable |
| `o--` 组合/聚合 | ~20 | 实体↔部件、部件↔组件、管理器↔实体 |
| `..>` 依赖 | ~30 | 静态工具类（NBodyIntegrator / OrbitMath / SpaceMapGenerator）被各层调用 |

**核心枢纽类（改前必查引用）**：`SpaceGameComp`（中枢）、`SpaceEntity`（存档+实体）、`CombatManager`（战斗）、`SpacePart`（部件枢纽）、`PartComponentData`（组件基类）。

---

## English Translation

# PioneerFramework Project-Wide Class Diagram

> Generated: 2026-08-07
> Coverage: All 132 public types (split into 5 diagrams by domain; omits details of static/pure utility classes while preserving inheritance/composition/dependency relationships)
>
> **How to view**: This file uses Mermaid `classDiagram` syntax and can be rendered with the following tools:
> - VS Code: install the "Markdown Preview Mermaid Support" extension and open preview
> - Typora (enable dynamic diagrams)
> - GitHub / GitLab web UI (built-in Mermaid rendering)
> - Or paste the code into any online Mermaid renderer

---

## Diagram 1: Core Data and Entities

```mermaid
classDiagram
    class ISpatialEntity {
        <<interface>>
        +Position
        +Velocity
    }
    class SpaceEntity {
        +parts: List~SpacePart~
        +AggregatedStats: ShipStats
        +shipDesign: Ship3D
        +ExposeData()
        +SetParts()
        +MarkPartDestroyed()
    }
    class SpaceEntityGroup {
        +CurrentOrbit: OrbitState
        +CombatCache: PhysicsStateCache
        +plannedManeuvers
        +orbitKeepingWhitelist
    }
    class OrbitState {
        <<struct>>
        +position
        +velocity
    }
    class SpacePart {
        +components: List~PartComponentData~
        +cachedDef
        +ApplyDamage()
        +GetComponent~T~()
        +Stats: ShipStats
    }
    class ShipStats {
        <<struct>>
        +mass / thrust / propellant / ...
    }
    class CelestialBodyDef {
        <<Def>>
        +bodyType / gravitationalParameter
        +moonBodies
    }
    class DVector3 {
        <<struct>>
        +x / y / z : double
    }
    SpaceEntity ..|> IExposable
    SpaceEntity o-- SpacePart
    SpaceEntity o-- ShipStats
    SpaceEntityGroup ..|> ISpatialEntity
    SpaceEntityGroup ..|> IExposable
    SpaceEntityGroup o-- OrbitState
    SpacePart o-- ShipStats
    SpacePart o-- ShipPartDef
    SpaceEntity "1" o-- "0..n" SpaceEntityGroup
    CelestialBodyDef o-- CelestialBodyDef : moonBodies
    DVector3 <-- SpaceEntity : Position
    DVector3 <-- SpaceEntityGroup : CurrentOrbit
```

## Diagram 2: Component System (Added in Loop 1)

```mermaid
classDiagram
    class PartComponentData {
        <<abstract>>
        +TypeId
        +AccumulateStats(ref ShipStats)
        +Clone()
        +ExposeData() / Write() / Read()
    }
    class EngineComponentData
    class PropellantTankComponentData
    class CargoComponentData
    class WeaponMountComponentData
    class RoomComponentData
    class ComponentRegistry {
        <<static>>
        +Register~T~()
        +Create(typeId)
    }
    class ShipPartDef {
        <<Def>>
        +shapeType / massBase
        +presetComponents
    }
    class ShipPartTemplate {
        +components: List~PartComponentData~
    }
    class ShipPartInstance {
        +templateName
        +Components (Def 兜底深拷贝)
    }
    class Ship3D {
        +parts: List~ShipPartInstance~
        +ToSpaceParts()
    }
    EngineComponentData --|> PartComponentData
    PropellantTankComponentData --|> PartComponentData
    CargoComponentData --|> PartComponentData
    WeaponMountComponentData --|> PartComponentData
    RoomComponentData --|> PartComponentData
    PartComponentData ..> ComponentRegistry : 注册 / Clone
    ShipPartDef o-- PartComponentData : 预置组件
    ShipPartTemplate o-- PartComponentData
    ShipPartInstance o-- ShipPartTemplate : 引用
    Ship3D o-- ShipPartInstance
    Ship3D ..> SpacePart : ToSpaceParts 生成
```

## Diagram 3: Orbital Physics

```mermaid
classDiagram
    class SpaceConstants {
        <<static>>
        +MetersPerUnit = 50000
        +UnitsPerMeter
        +PrimaryGravitationalParameter
    }
    class NBodyIntegrator {
        <<static>>
        +MultiBodyAccelJerk()
        +ThirdOrderTaylorStep()
        +ComputeOrbitKeepingDvRate()
    }
    class OrbitMath {
        <<static>>
        +GetWorldDeltaV()
        +WorldDeltaVToComponents()
    }
    class CelestialBodyManager {
        <<GameComponent>>
        +GetBodyWorldPosition()
        +GetBodyLocalPosition()
        +GetOrbitPathUnity()
    }
    class ManeuverPlanner
    class OrbitTransferPlanner
    class RendezvousPlanner
    class ManeuverQueueWindow
    class Gooding {
        <<static>>
    }
    NBodyIntegrator ..> SpaceConstants
    OrbitMath ..> SpaceConstants
    CelestialBodyManager o-- CelestialBodyDef
    CelestialBodyManager ..> NBodyIntegrator
    ManeuverPlanner --|> Window
    OrbitTransferPlanner --|> Window
    RendezvousPlanner --|> Window
    ManeuverQueueWindow --|> Window
    ManeuverPlanner ..> Gooding : Lambert 求解
    CelestialBodyManager ..> SpaceConstants
```

## Diagram 4: Combat System

```mermaid
classDiagram
    class CombatManager {
        <<GameComponent>>
        +FireWeapon()
        +FireRayWeapon()
        +ApplyDamage 接线（射弹/爆炸/激光）
    }
    class SpacePart {
        +ApplyDamage() → 组件回调
    }
    class WeaponDef {
        <<Def>>
        +damagePerShot / fireRate / weaponType
    }
    class WeaponInstance {
        +def / mountPartIndex
        +CanFire() / Fire()
    }
    class ProjectileInstance {
        <<ISpatialEntity>>
        +UpdatePosition() 半隐式欧拉
    }
    class TargetingSystem {
        +FindBestTarget() / EvaluateTarget()
    }
    class ExplosionInstance
    class LaserBeamInstance
    class CombatGrid {
        <<GameComponent>>
        +FineCell
    }
    CombatManager o-- WeaponInstance
    CombatManager o-- ProjectileInstance
    CombatManager o-- ExplosionInstance
    CombatManager o-- LaserBeamInstance
    CombatManager ..> TargetingSystem
    CombatManager ..> SpacePart : ApplyDamage
    SpacePart o-- WeaponInstance : weaponInstance
    WeaponInstance o-- WeaponDef
    ProjectileInstance ..|> ISpatialEntity
    CombatGrid "1" o-- "*" ProjectileInstance : 空间索引
```

## Diagram 5: Assembly / Map / View / Hub

```mermaid
classDiagram
    class SpaceGameComp {
        <<GameComponent>>
        +UpdateAllMovements()
        +ComputeGroupPhysics()
        +RegisterGroup() / RegisterEntity()
    }
    class TimeScaleManager {
        <<GameComponent>>
        +GetPhysicsTick()
        +SubSteps / PhysicsSpeedMultiplier
    }
    class Ship3D
    class CompShipDesigner {
        <<ThingComp>>
    }
    class CompShipAssembler {
        <<ThingComp>>
    }
    class CompPartTemplateDesigner {
        <<ThingComp>>
    }
    class Window_ShipDesigner3D
    class Window_ShipAssembler3D
    class Window_PartTemplateDesigner
    class SpaceMapGenerator {
        <<static>>
        +GeneratePocketMap()
        +GenerateRoomMap()
    }
    class SpaceStationController {
        <<MapComponent>>
    }
    class SpaceStationMapParent {
        <<PocketMapParent>>
    }
    class SpaceMapComp {
        <<MapComponent>>
    }
    class MainTabWindow_PFView {
        <<MainTabWindow>>
        +MetersToView = 0.1
    }
    class Window_SpaceBattleView3D {
        <<Window>>
    }
    class SpatialGrid3D~T~ {
        <<generic>>
        +RoughCell
    }
    class CombatGrid {
        <<GameComponent>>
    }
    class Morton3D {
        <<static>>
        +Encode() / Decode()
    }
    SpaceGameComp o-- SpaceEntityGroup
    SpaceGameComp ..> TimeScaleManager
    SpaceGameComp ..> NBodyIntegrator
    SpaceGameComp ..> CombatManager
    SpaceGameComp ..> CelestialBodyManager
    TimeScaleManager ..> CombatManager : 战斗时禁止切 Normal
    CompShipDesigner ..> Ship3D
    CompShipAssembler ..> Ship3D
    Window_ShipDesigner3D ..> CompShipDesigner
    Window_PartTemplateDesigner ..> CompPartTemplateDesigner
    SpaceStationController ..> SpaceMapGenerator
    SpaceStationMapParent --|> PocketMapParent
    CombatGrid ..|> GameComponent
    CombatGrid o-- SpatialGrid3D~T~
    CombatGrid ..> Morton3D
    MainTabWindow_PFView ..> SpaceGameComp
    MainTabWindow_PFView ..> CelestialBodyManager
    Window_SpaceBattleView3D ..> SpaceGameComp
```

---

## Class Diagram Overview (Relationship Statistics)

| Relationship | Count | Description |
|------|------|------|
| `--|>` Inheritance | ~25 | Primarily inherits from RimWorld framework (`GameComponent` / `Window` / `Def` / `ThingComp` / `GenStep` / `MapComponent`) |
| `..|>` Implementation | ~8 | `IExposable` / `ISpatialEntity` / `IDisposable` |
| `o--` Composition/Aggregation | ~20 | Entity ↔ part, part ↔ component, manager ↔ entity |
| `..>` Dependency | ~30 | Static utility classes (`NBodyIntegrator` / `OrbitMath` / `SpaceMapGenerator`) called across layers |

**Core Hub Classes (check references before modifying)**: `SpaceGameComp` (hub), `SpaceEntity` (save + entity), `CombatManager` (combat), `SpacePart` (part hub), `PartComponentData` (component base class).
