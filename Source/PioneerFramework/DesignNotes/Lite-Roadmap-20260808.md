> [English Translation](#english-translation)

# 先驱框架Lite（PioneerFramework Lite）立项规划

> 创建日期：2026-08-08
> 定位：本项目为「先驱框架Lite」的立项与边界规划文档，记录 Lite 与 master 的关系、范围、盘点结论与待决项。
>
> **状态标记**：同 MasterPlan（⬜ 待办 ｜ 🔵 进行中 ｜ 🟡 待验证 ｜ ✅ 已完成 ｜ ⚪ 已废弃）

---

## 1. 决策背景与原则

### 1.1 决策

鉴于先驱框架立项后的开发节奏，启动**先驱框架Lite**的编写：把当前**稳定的地月系部分**整理为 **DMS新边疆** 的前置，使玩家可以更早玩到新边疆。

### 1.2 原则性考虑（立项依据）

- **细心打磨优化算法** — 算法质量不妥协，物理/网格/性能优化持续精进。
- **实现更全面的功能** — 完整框架的功能覆盖面不减。
- **但让玩家不要等太久** — 通过 Lite 先行交付稳定闭环，完整框架继续在 master 演进。

三条原则的平衡点：**Lite 承担「尽早可玩」，master 承担「大而全」**。

### 1.3 与 DMS新边疆 的关系

- Lite 是**纯前置框架**（用户确认）：只提供地月系空间模拟能力，不含新边疆游戏内容。
- DMS新边疆 是独立内容 mod，依赖 Lite 提供的地月系能力。
- 玩家路径：Lite（前置框架）→ DMS新边疆（内容）→ 尽早可玩。

---

## 2. 仓库策略（已确认）

| 项 | 决策 | 说明 |
|----|------|------|
| 组织形态 | **独立新仓库** | 不共享 master 仓库，彻底解耦 |
| 代码来源 | 从 master 当前快照**一次性复制** | 冻结在稳定点 |
| 同步通道 | **切断**（不设 upstream、不自动 merge） | master 后续 commit 不流入 Lite |
| master 端影响 | **零改动** | 不新建分支、不改文件 |
| 移植机制 | 人工单向移植（仅用户主动要求时） | 关键修复/优化按需 cherry-pick 式移植 |

### 2.1 代价与边界

- **代价**：master 后续的 bug 修复、算法优化（如射弹多项式 O1、惰性宇宙 O2）不会自动流入 Lite。
- **边界**：两条线各自演进，互不干扰；只有用户主动要求时才做单向移植。
- **语义**：Lite = 稳定快照的「再发布 + 轻量维护」线；master = 持续研发线。

---

## 3. Lite 范围界定（用户确认）

### 3.1 纳入（已确认为可发布标准）

| 模块 | 说明 | MasterPlan 状态 |
|------|------|-----------------|
| 轨道物理全链 | N体积分、圆轨保持、机动规划、Lambert 转移、交会规划 | ✅ 主体完成 |
| 月球 + 空间站 + 地图 | 月球表面生成、空间站创建、Pocket Map | ✅ 主体完成 |

### 3.2 暂不纳入（设计决策确认，2026-08-08）

| 模块 | 原因 | MasterPlan 状态 |
|------|------|-----------------|
| 飞船装配(3D) | **设计决策：去掉「造大船」**——只保留 SOS2 式「有地图的单 part 船」 | 🔵 进行中 |
| 跨行星系 | **设计决策：不出地月系**——跨行星系/外行星系不做，天体与活动范围锁死地月系 | — |
| 地表探索 / 经济外交 | 未开始 | ⬜ 未开始 |

> **战斗系统保留**：空间站对射是核心玩法，战斗保留。但因单 part 化，部件级检测大幅简化（见 §5.3）。

> 飞船形态定调：**单 part + 内部地图**（SOS2 式）。即每个**载具类** SpaceEntity（船/空间站）仅一个 SpacePart，承载一张 Pocket Map（舱室），进出地图即登船。复用现有空间站模式（`CreateStationEntity` 已是单 part + Map）。
>
> ⚠️ **「单 part 化」只约束载具，不约束所有实体**：导弹/无人机等投射物是**无 Map 的纯物理 part/实体**，形态保留（`SpacePart.linkedMapId = -1` 即"无 Map part"；`ProjectileInstance` 本无 Map）。导弹/无人机武器 Def 字段（`WeaponDef` 的 missile*/drone* 字段）保留，当前实现与 master 一致走通用射弹路径。

### 3.3 首发功能目标（玩法闭环，2026-08-08 用户叙述）

| # | 目标 | 现状 | Lite 落地 |
|---|------|------|-----------|
| F1 | **有 dV 的空间站 / 单 part 卫星 / 导弹能变轨** | 变轨机制已存在（机动规划队列 + 缓释燃烧 + `RemainingDeltaV` 消耗）；**dV 来源未实现**（`RemainingDeltaV`/`MaxDeltaV` 字段有，但无补给/生成路径，测试里硬编码 1e7） | dV 体系落地：空间站/单 part 卫星/导弹携带真实 dV，机动执行消耗 dV 变轨（`ConsumeGroupDeltaV` 已就绪） |
| F2 | **空间站能开火** | 武器挂载机制已删（§5.5）；设计已定：Map 炮塔 Building → 3D 射弹 | 实现"地图建筑 ↔ 太空实体"桥接：炮塔建筑调用 `CombatManager` 新方法在 3D 空间生成射弹 |
| F3 | **空间站被打中 → 在地图对应 part 被击中的位置生成爆炸** | **未实现**（3D 命中目前只损伤 3D part，无 Map 内反馈） | 新增：命中 part 后，将 3D 命中点映射到 part 关联的 Pocket Map 内坐标，在该位置生成爆炸（视觉/伤害反馈） |

> 三个目标构成 Lite 首发最小玩法闭环：**变轨（机动）→ 对射（开火）→ 受击反馈（Map 内爆炸）**。F1 依赖现有变轨机制 + dV 补给新实现；F2 依赖 §5.5 桥接设计；F3 是全新功能（3D→2D 命中坐标映射 + Map 内爆炸生成）。

---

## 4. 盘点结论（2026-08-08 源码核查）

### 4.1 模块独立性核查结果

**纯净可提取（无战斗/装配依赖）**：

| 模块 | 文件 | 依赖情况 |
|------|------|----------|
| 轨道物理全链 | `Base/Orbital/`（NBodyIntegrator、OrbitMath、ManeuverPlanner、OrbitTransferPlanner、RendezvousPlanner、Gooding、CelestialBodyManager） | ✅ 无内部 PioneerFramework 子命名空间依赖 |
| 群组实体 | `Base/Core/SpaceEntityGroup.cs` | ✅ 纯净（仅 System/Unity/Verse/RimWorld） |
| 月球生成链 | `WorldGenStep/`、`WorldDrawLayer/`、`MapGeneration/MoonSurfaceMapGeneration.cs` | ✅ 纯净（无 PioneerFramework 内部依赖） |
| 组件层 | `Components/` | ✅ 纯净（无 Combat/Ships3D/SpatialIndexing 依赖） |

**硬耦合点（Lite 裁剪必须处理）**：

| # | 文件 | 依赖了谁 | 用途 |
|---|------|----------|------|
| C1 | `Base/Core/SpaceEntity.cs` | `Combat`(SpacePart/WeaponInstance/CombatGrid) + `Ship3D` + `Components` | 实体携带部件列表、武器缓存、Morton 索引、射线查询 |
| C2 | `Base/Game/SpaceGameComp.cs` | `Combat`(CombatGrid/CombatManager/ProjectileInstance) | 注册/销毁群组、射弹粗网格、时间缩放 |
| C3 | `Base/MapComp/SpaceMapGenerator.cs` | `Combat`(SpacePart) + `Components` | 空间站实体用 SpacePart 表体积 |
| C4 | `PFView/MainTabWindow_PFView.cs` | `Combat`（射弹/武器 UI） | 3D 视图绘制射弹、武器列表 |
| C5 | `Base/Game/TimeScaleManager.cs` | `CombatManager` | 射弹在飞时维持 Combat 时间档 |

### 4.2 核心结论

- **轨道物理与月球生成是干净的**，可整体提取。
- **但轨道核心实体 SpaceEntity 与战斗/装配深度纠缠**：`SpaceEntity` 内置 `SpacePart`（Combat 命名空间）、`WeaponInstance`、`Ship3D.shipDesign`、Morton 命中索引——这些是战斗与装配共用的运行时载体。
- 因此 **「删掉战斗和装配目录」不是可行方案**，必须选择裁剪策略（见 §5）。

### 4.3 空间站对 SpacePart 的真实依赖

`SpaceMapGenerator.CreateStationEntity` 用 `SpacePart` 构造空间站物理体积（宽×50m×深）——这是**无战斗语义的纯体积表示**，说明 SpacePart 作为「空间实体体积/质量基础层」可独立存在。

---

## 5. 裁剪策略（已收敛：单 part 化）

> 2026-08-08 用户定调：去掉「造大船」（Ships3D 多部件装配），只保留 SOS2 式「有地图的单 part 船」；不出地月系；**战斗保留**（空间站对射），但部件级检测大幅简化。

### 5.1 总体方案：A 型（最小依赖裁剪）+ 单 part 化

- **保留** `SpacePart`/`Components` 作为「空间实体体积/质量」基础层（无战斗语义）。
- **保留** 战斗系统（`CombatManager`/`ProjectileInstance`/`WeaponDef`/`WeaponInstance`/`TargetingSystem`/`CombatGrid`），用于空间站对射。
- **剥离** 装配系统：`Ship3D`/`ShipPartDef`/`ShipPartDefs`/`ShipPartInstance`/`ShipPartTemplate`/`ShipPartMeshGenerator`/装配窗口与 ThingComp。
- **单 part 化**：`SpaceEntity` 的 `List<SpacePart>` 语义收敛为「至多一个 part + 一张地图」；命中检查与船船碰撞随单 part 化大幅简化（§5.3）。

### 5.2 源码删除清单（Ships3D 整套）

| 文件 | 说明 |
|------|------|
| `Ships3D/Ship3D.cs` | 多部件装配数据 + 蓝图二进制序列化 |
| `Ships3D/ShipPartDef.cs` / `ShipPartDefs.cs` | 部件定义与注册表 |
| `Ships3D/ShipPartInstance.cs` / `ShipPartTemplate.cs` | 装配实例 / 模板 |
| `Ships3D/ShipPartMeshGenerator.cs` | 多形状 Mesh 生成 |
| `Ships3D/CompShipDesigner.cs` / `CompShipAssembler.cs` / `CompPartTemplateDesigner.cs` | 装配 ThingComp |
| `Ships3D/Window_ShipDesigner3D.cs` / `Window_ShipAssembler3D.cs` / `Window_PartTemplateDesigner.cs` | 3D 装配窗口 |
| `Ships3D/RoomTypeDef.cs` | ⚠️ **保留但迁出**：`SpacePart`/PFView 引用舱室类型，移到 `Base/Core` 或独立目录 |

### 5.3 战斗：保留 + 单 part 化简化

| 项 | 处理 |
|----|------|
| `Combat/CombatManager.cs` / `TargetingSystem.cs` / `ProjectileInstance.cs` | ✅ **保留**（空间站对射核心；武器来源改为新接口，见 §5.5 连带清理） |
| `Combat/WeaponDef.cs` / `WeaponInstance.cs` | ✅ **保留**（武器类型/实例类保留；"炮塔作为 part 挂载"机制删除，挂载方式待新写） |
| `SpatialIndexing/CombatGrid.cs` | ✅ **保留**（多格注册 + 速度分层碰撞 + RaySlabIntersection 工具） |
| `SpatialIndexing/Morton3D.cs` | ❌ **删除**（2026-08-08 用户定调「Morton 直接不要了」：单 part 化后部件级空间索引无价值） |
| `Base/Nozzle/CompNozzle.cs` + `ThingDef_Nozzle.xml` | ❌ 地面推进器测试（航天器发射系统前置，Lite 不做） |
| `Base/Game/RuntimePlanetLayerService.cs` | ✅ **保留**（运行时动态生成/移除 PlanetLayer 的基础设施，供 DMS新边疆 未来动态造星球） |
| `Base/Debug/RuntimePlanetLayerDebugActions.cs` | ❌ **删除**（纯调试入口，无生产调用路径） |
| `Base/MapComp/SpaceStationController.cs` | ❌ **删除**（2026-08-08 用户定调「冻结地图也删了」）——连带清理引用：`SpaceGameComp` 解冻逻辑、`MapArchiveManager` 封存冻结、`SpaceMapGenerator` 两处 controller 添加、`SpaceStationMapParent` 冻结 Gizmo |
| `ThreadSafety/` 整目录（9 文件） | ❌ **删除**（纯测试工具：DeterminismTest/FmaSupportTest/PerformanceBenchmark/RaceConditionDetector/StressTest/TestResult/ThreadSafetyAssert/ThreadSafetyTestRunner/Window_ThreadSafetyTest） |
| `Base/Debug/CompGPUDebug.cs` + `Window_GPUComputeTest.cs` | ❌ **删除**（GPU 计算纯调试入口） |
| `Base/MapComp/MapArchiveManager.cs` / `MapArchiveData.cs` | ✅ **保留**（地图封存/取档正式功能，`SpaceGameComp.BeginArchiveMap/BeginRestoreMap` 驱动） |

**单 part 化简化（核心收益）**：

1. **射弹命中**（`CombatManager.CheckSegmentGroupHit`）：现状两级检测「Entity AABB slab → `entity.QueryRayHit`(Morton 部件级) → 命中 Part」。载具（船/空间站）单 part 化后命中链路简化为「Entity AABB slab → 命中唯一 part」；`QueryRayHit` 删除（Morton DDA 遍历、二分查找整条链路移除）。
2. **船-船碰撞**（`CombatManager.CheckShipCollisions`）：现状「球快筛 + AABB 重叠 + 速度分层」，本就不依赖部件数，**保持现状**；载具单 part 化后 AABB 即整船外形，无需部件聚合，`GetGroupBounds` 逻辑简化。
3. **导弹/无人机（无 Map part）**：非载具，走 `ProjectileInstance` 通用路径（无部件、无 Morton），不受单 part 化影响。

### 5.4 源码改造清单（核心耦合解耦）

| # | 文件 | 改动 |
|---|------|------|
| C1 | `Base/Core/SpaceEntity.cs` | 移除 `Ship3D.shipDesign` 引用；parts 语义单 part 化；移除 `QueryRayHit` 与 Morton 索引（`GetOrBuildMortonIndex`/`MortonEntry`/`BinarySearchMorton`/`debugCellVisitedCount` 等）；命中改由 `CombatManager` AABB 直判；移除武器缓存（`cachedWeapons`/`GetWeapons`/`GetWeaponForPart`/`WeaponsVersion`——炮塔 part 挂载机制已删，§5.5）；`SpacePart` 由 `Combat` 命名空间迁入（改名/移目录） |
| C2 | `Base/Game/SpaceGameComp.cs` | 保留 `CombatGrid`/`CombatManager` 引用（战斗保留）；移除 `Ship3D` 相关；射弹注册/销毁与时间缩放分支保留 |
| C3 | `Base/MapComp/SpaceMapGenerator.cs` | `SpacePart` 引用改新命名空间；`CreateStationEntity`/`GenerateRoomMap` 保留（单 part 船复用） |
| C4 | `PFView/MainTabWindow_PFView.cs` | 移除 `ShipPartMeshGenerator` 引用（装配 Mesh）；单 part 船用盒体绘制；射弹绘制/武器列表 UI **保留** |
| C5 | `Base/Game/TimeScaleManager.cs` | 保留 `CombatManager` 引用（射弹在飞维持 Combat 档，战斗保留故逻辑不变） |

### 5.5 Components 保留判定

| 组件 | 保留？ | 理由 |
|------|--------|------|
| `RoomComponentData` | ✅ | 载具（船/空间站）核心：内部地图（`SpaceMapGenerator.GenerateRoomMap` 消费） |
| `EngineComponentData` / `PropellantTankComponentData` / `CargoComponentData` | ❌ **删除**（2026-08-08 用户定调） | 无创建路径（无任何 `AddComponent` 调用），thrust/propellant/cargoCapacity 无消费方；F1 dV 体系移植时随 master 组件体系一并带入 |
| `WeaponMountComponentData` | ❌ **删除**（2026-08-08 用户定调「作为 part 的炮塔不需要了」——部件挂载武器机制整体不要，武器系统待新写） |

> ⚠️ **组件体系保留骨架**：`PartComponentData`（基类）+ `SpacePart.components` + `ComponentRegistry` + `ShipStats` 保留——`SpacePart.Mass`（碰撞/爆炸质量口径）依赖组件聚合；`ShipStats` 仍含 thrust/powerGen 等扩展字段（当前只写不读，F1 移植组件时恢复写入）。

> ⚠️ **武器挂载链路连带清理**（删除 `WeaponMountComponentData` 后）：`SpacePart.weaponInstance`/`CreateWeaponInstance`/`DisableWeapon` 删除；`SpaceEntity` 武器缓存（`cachedWeapons`/`GetWeapons`/`GetWeaponForPart`/`WeaponsVersion`）删除；`CombatManager.GetGroupWeapons` 的实体收集来源（`entity.GetWeapons()`）移除；`TargetingSystem` 武器获取改为新接口。

> 💡 **武器来源新设计（2026-08-08 用户定调）**：**Map 炮塔 Building（2D 地图内建筑）→ 新方法直接在 3D 太空空间生成射弹**。即武器不再挂载在船体 part 上，而是由地图内的炮塔建筑发起开火：炮塔建筑调用 `CombatManager` 新增的"Map 炮塔开火"方法（复用现有 `FireWeapon` 的 groupId + targetPosition + spawnPosition 语义，传入炮塔在 3D 空间对应的 spawn 位置与目标），直接在 3D 空间生成 `ProjectileInstance`。这与已删的 CompNozzle（地图建筑 → 3D 推力）同构——"地图建筑 ↔ 太空实体"桥接。对射武器来源由此闭环，无需实体级武器列表。

### 5.6 Defs 删除清单

| Defs | 说明 |
|------|------|
| `ShipParts/ShipPartDefs.xml` | 部件原型 |
| `Things/ThingDef_ShipAssembler.xml` / `ThingDef_ShipDesigner.xml` / `ThingDef_Nozzle.xml` | 装配台 / 推进器测试建筑 |
| `CelestialBodies_SolarSystem.xml` 中的 Mars | 跨行星系不做，火星测试天体删除，仅留 Sun/Earth/Moon |

> `Combat/WeaponDefs.xml` **保留**（空间站对射武器）。

### 5.7 装配是否以后补入 Lite

- 当前决策：**不补入**。Lite 首发 = 地月系 + 单 part 船 + 空间站对射战斗。
- 若 DMS新边疆 首发确需多部件飞船建造，作为 Lite v0.2+ 增量另行评估（需从 master 移植）。

---

## 6. 版本规划（草案）

```
Lite v0.1.0（首个可发布版本）
  ├── 轨道物理全链（N体积分、圆轨、机动、Lambert、交会）
  ├── dV 体系（F1：空间站/单 part 卫星/导弹携带 dV，机动消耗变轨）
  ├── 月球生成（三种生物群系、地表地形）
  ├── 单 part 船（SOS2 式：一个 SpacePart + 内部 Pocket Map）
  ├── 空间站 + Pocket Map（复用单 part 船形态）
  ├── 空间站对射（F2：Map 炮塔 → 3D 射弹；F3：命中 → Map 内爆炸）
  ├── 天体相对坐标同步（Phase 2.4，master 已并入主体）
  └── 存档基础（SpaceGameComp/SpaceEntity/SpaceEntityGroup 序列化）
```

### 6.1 发布清单（Lite v0.1.0 目录结构草案）

```
PioneerFrameworkLite/
  ├── About/
  ├── 1.6/           # 运行时资产（按 §4.1 范围裁剪 Defs/Textures/Patches）
  ├── Assemblies/PioneerFrameworkLite.dll
  ├── Source/        # 裁剪后的源码（§4.1 纯净模块 + 裁剪后核心）
  └── Defs/          # 仅地月系相关（CelestialBodies/PlanetLayers/Biomes/MapGen/Weather/Terrain…）
```

### 6.2 里程碑

| 里程碑 | 内容 | 状态 |
|--------|------|------|
| M1 | 裁剪策略确认（§5，已收敛：单 part 化 + 战斗保留） | ✅ 已完成 |
| M2 | 建仓 + 快照复制 + 源码裁剪（§5.2-5.4） | ✅ 已完成（2026-08-08：裁剪 + 编译通过 + 回归测试通过；游戏内验证归 M3） |
| M3 | 编译通过 + 游戏内验证（轨道/月球/单 part 船/空间站/对射） | 🔵 进行中（天体/轨道已验证；dV burn 自动化测试全绿；单 part 船/空间站/对射全量验证待办；2026-08-10 源码核查：5 测试脚本就位） |
| M4 | 首发功能目标实现（§3.3 F1-F3：dV 体系 / Map 炮塔开火 / 命中→Map 爆炸） | 🔵 进行中（**F1 dV 体系已完成**：工质网络/推进器/dV 显示/burn 执行全链落地并经自动化测试验证；F2/F3 待办） |
| M5 | Defs 精简（§5.6）+ 发布打包 | ⬜ 待办 |

---

## 7. 风险与对策

| 风险 | 说明 | 对策 |
|------|------|------|
| 存档不兼容 | Lite 存档与 master 存档字段集不同，交叉加载会损坏 | Lite 独立存档前缀/独立 mod ID；文档声明不可混用 |
| 裁剪编译断裂 | SpaceEntity/SpaceGameComp/PFView 3 个核心文件带装配引用（战斗引用保留） | 按 §5.4 逐个解耦并编译验证（M3） |
| 单 part 化破坏命中/碰撞 | CombatManager 命中链路（QueryRayHit/Morton）改动后误判 | 命中退化为单 part slab 后，对射验证 `[命中]` 日志（M3） |
| SpacePart 迁移遗漏 | SpacePart 从 Combat 命名空间迁出后，其余引用点漏改 | 迁移后全局 grep `SpacePart`/`Ship3D` 清零（M3） |
| 单 part 化破坏空间站 | SpaceMapGenerator 依赖多 part 语义的地方 | `CreateStationEntity`/`GenerateRoomMap` 保留单 part 路径验证（M3） |
| 功能漂移 | 两条线各自演进，修复不互通 | 建立单向移植清单（用户在 master 修关键 bug 时手动登记） |
| 玩家等待 | Lite 无装配，可玩闭环取决于 DMS新边疆 内容 | §5.7 提前与内容侧对齐首发需求 |

---

## 8. 变更日志

| 日期 | 变更 |
|------|------|
| 2026-08-08 | 立项：用户决策启动先驱框架Lite，地月系稳定部分整理为 DMS新边疆 前置；确认独立新仓库 + 纯前置框架定位 + 范围（轨道物理全链 + 月球/空间站/地图）；完成源码盘点，登记 5 处硬耦合与 3 种裁剪策略；裁剪策略与装配/战斗补入待用户安排 |
| 2026-08-08 | 裁剪策略收敛：用户定调「去掉造大船，只留 SOS2 式有地图的单 part 船」「不出地月系」。§3.2 更新为设计决策；§5 重写为单 part 化方案（删除清单：Ships3D 整套 / 战斗系统 / Nozzle / Morton / CombatGrid；改造清单 C1-C5；Components 保留判定；Defs 删除清单含 Mars）；里程碑 M1 完成 |
| 2026-08-08 | 战斗保留修正：用户确认「战斗不需要砍，空间站对射是核心玩法」；§5.3 改为「战斗保留 + 单 part 化简化」（命中退化单 part slab、船船碰撞保持、Morton 可移除）；C1/C2/C4/C5 回滚战斗删除部分；WeaponDefs.xml 保留；版本规划加入空间站对射；里程碑 M1 更新 |
| 2026-08-08 | 无 Map part 补充：用户确认「导弹这种没有 Map 的 Part 还是要有的」；§3.2 明确单 part 化只约束载具，导弹/无人机为无 Map 纯物理 part（linkedMapId=-1），WeaponDef missile*/drone* 字段保留 |
| 2026-08-08 | Morton 删除定调：用户确认「Morton 直接不要了」；§5.1/§5.3/§5.4 更新——Morton3D.cs 删除、`QueryRayHit`/Morton 索引从 SpaceEntity 移除、命中链路简化为 AABB 直判 |
| 2026-08-08 | 动态 PlanetLayer 确认：`RuntimePlanetLayerService`（运行时动态生成/移除 PlanetLayer）保留为基础设施；纯调试入口 `RuntimePlanetLayerDebugActions.cs` 删除 |
| 2026-08-08 | 功能清查：地图封存/取档（MapArchiveManager/MapArchiveData）保留；**冻结地图（SpaceStationController）删除**（连带清理 SpaceGameComp/MapArchiveManager/SpaceMapGenerator/SpaceStationMapParent 引用）；ThreadSafety 整目录删除；GPU 测试（CompGPUDebug/Window_GPUComputeTest）删除 |
| 2026-08-08 | 武器挂载删除：用户确认「作为 part 的炮塔不需要了」——`WeaponMountComponentData` 删除，部件挂载武器机制整体移除（`SpacePart.weaponInstance`/`CreateWeaponInstance`/`DisableWeapon`、`SpaceEntity` 武器缓存、`CombatManager.GetGroupWeapons` 收集来源、`TargetingSystem` 武器获取接口）；武器类型/实例类（WeaponDef/WeaponInstance/ProjectileInstance）保留，挂载方式待新写 |
| 2026-08-08 | 武器来源新设计：用户定调「Map 上的炮塔 Building 可通过方法在三维空间直接生成射弹」——「地图建筑 ↔ 太空实体」桥接（与已删 CompNozzle 同构）；对射武器来源闭环，无需实体级武器列表；§5.5 登记新接口方案 |
| 2026-08-08 | 首发功能目标（§3.3）：用户叙述玩法闭环 F1 有 dV 的空间站/卫星/导弹变轨（dV 来源待新实现，机动机制已就绪）、F2 空间站开火（Map 炮塔→3D 射弹）、F3 空间站被打中在地图对应 part 位置生成爆炸（全新功能：3D→2D 命中坐标映射 + Map 内爆炸）；里程碑新增 M4 |
| 2026-08-08 | **M2 执行完成（建仓 + 快照 + 源码裁剪）**：commit e3f2d03 快照后完成裁剪——①删除：Ships3D 整套（12 文件，RoomTypeDef 迁至 `Base/Core/`）、ThreadSafety 整目录、Morton3D、Nozzle、SpaceStationController（冻结地图）、RuntimePlanetLayerDebugActions、GPU 测试、WeaponMountComponentData、AutoTest（依赖装配系统，连带删除）；②改造：SpacePart 迁至 `Base/Core/`（namespace 改 PioneerFramework，剥离武器挂载与 ShipPartDef 依赖）、SpaceEntity 单 part 化（删 shipDesign/武器缓存/Morton/QueryRayHit）、CombatManager 命中改单 part slab 直判、PFView/Window_SpaceBattleView3D 去掉设计分支（盒体绘制）、CompDebugShipSpawner 仅留空间站部署、Window_CombatTest 清理 Morton 可视化；③Defs：删 ShipPartDefs/装配 ThingDef/Nozzle/Mars（天体+layer+settings）、PFdebug.xml 去 GPU ThingDef；④mod 身份：About.xml 改 `NewFrontierTeam.PioneerFrameworkLite`、csproj AssemblyName 改 `PioneerFrameworkLite`（输出 dll 改名）、Tests 脚本同步（删 RuntimePlanetLayerDebugActions 断言、补 netstandard SDK 兜底 + handler `$script:` 作用域修复）；编译 0 错误，5 个回归测试脚本全部通过。**M3 游戏内验证待办**（轨道/月球/单 part 船/空间站/对射） |
| 2026-08-08 | **组件精简（§5.5 修订）**：用户复核 `Components/` 后定调删除 `EngineComponentData`/`PropellantTankComponentData`/`CargoComponentData`（无任何 `AddComponent` 创建路径，thrust/propellant/cargoCapacity 无消费方）；保留组件骨架（PartComponentData 基类 + SpacePart.components + ComponentRegistry + ShipStats + RoomComponentData）——`SpacePart.Mass` 碰撞/爆炸质量口径依赖组件聚合；F1 dV 体系移植时随 master 组件体系一并带入。Assert-ShipStats 改为 Room 组件聚合测试（mass=400 → 移除后 1kg 兜底） |
| 2026-08-10 | **现状核查**：源码逐项核对 M2 裁剪 22 项全部落地（Ships3D/ThreadSafety/Morton3D/Nozzle/SpaceStationController/RuntimePlanetLayerDebugActions/GPU 测试/WeaponMountComponentData/Engine/PropellantTank/Cargo/AutoTest 删除；SpacePart+RoomTypeDef 迁 Base/Core（namespace 改 PioneerFramework）；SpaceEntity 单 part 化（删 shipDesign/武器缓存/Morton/QueryRayHit）；CombatManager 命中改单 part slab（`entity.Parts[0]` + RaySlabIntersection）；PFView/Window_SpaceBattleView3D/CompDebugShipSpawner 去装配分支；Mars 天体+layer+settings 删除，仅留 Sun/Earth/Moon）；M1-M5 状态确认与声明一致；新建 `DesignNotes/TODO.md` 作为 Lite 粒度任务清单（M3 游戏内验证 5 项 + M4 F1-F3 拆解 9 项 + M5 打包 4 项 + 遗留 2 项，共 20 项）。详见 §9 |
| 2026-08-12 | **M4/F1 dV 体系落地**（自上次 push 4926b4a 后的核心工作）：①工质储罐 CompPropellantTank（加注/消耗/摧毁同步 mapComp 工质向量，一条船多工质并存）+ PropellantDefs + Buildings_PropellantTank.xml（commit 8353e17「增加工质罐」）；②推进器 CompThruster（ve 在引擎上、ṁ/工质注册）+ Buildings_Thrusters.xml；③SpaceMapComp 工质网络 PropellantNetwork（Σ(ve·ṁ)/Σṁ 聚合、Thrust=ve·ṁ、多网络并行）+ AddPropellantMass/TryConsumePropellant/AddPropellantCapacity；④SpaceEntity `RemainingDeltaV/MaxDeltaV` 改计算属性（Tsiolkovsky 推导、不落盘不被扣），删 TryConsumeDeltaV/RefillDeltaV；⑤BurnCalculator 多网络估算；⑥ManeuverQueueWindow 顶部「当前网络」单选（新机动继承）+ 逐条网络标签/估算；`currentNetwork` Scribe 序列化；⑦双引擎测试场景（核热-液氢 + 离子-氙独立选网）；⑧时间流速策略定调：射弹在飞 1/60x、有机动强制 1x、8x 保留不验证（Lite 后 Full 用）；burn 双流速（1x 大步长 / 1/60x 与地图 tick 对齐）工作逻辑 |
| 2026-08-12 | **burn 表现层 + 合冲量架构**：①储罐差值同步——burn 扣 mapComp 向量后储罐建筑本地逐 tick 追平（液面真实下降）；发现 **pocket map 隐藏状态下 Thing.CompTick 不可靠**，差值同步改由 SpaceGameComp（GameComponent）每 tick 驱动；②推进器 `IsBurning` + PostDraw 喷焰（SpaceMapComp.SetThrustersBurning 传播）；③**合冲量模式**：`SpaceEntityGroup.pendingImpulse` 累积器——burn/碰撞动量交换/爆炸/手动 ΔV 多来源顺序无关地累加，物理步首 `ApplyPendingImpulses` 统一施加并清零；并行物理区不再直接写 `CurrentOrbit.velocity`（消除多冲量顺序依赖 + 并行写隐患，为未来武器后坐冲量铺路） |
| 2026-08-12 | **tick 基准统一 + 圆轨修复**：①executeTick 统一 physicsTick 基准（QueueManeuver/测试场景/ManeuverQueueWindow 显示），修复 Fast 档下"机动永不到期"（physicsTick 8x 偏移 vs TicksGame 正数错位）；②圆轨速度相位修复——SpaceGameComp 圆轨分支同步解析速度、ManeuverPlanner/OrbitTransferPlanner 用 `GetCircularVelocityAtTick`；③Pe/Ap 标记漂移修复（SpaceGroupVisualManager 圆轨分支改解析速度，消除虚假偏心率）；④Group 信息面板改固定屏幕左侧边栏 |
| 2026-08-12 | **游戏内自动化测试 BurnArchitectureTest**：部署核热空间站 → 规划 ΔV=30 机动 → 状态机自动断言（推进器 IsBurning 生命周期 / pendingImpulse 清零 / remainingBurnDV 归零 / burn 冲量对账 / 储罐差值同步 burn 路径与外部扣减路径）——**7 断言全绿**；入口 = Debug 建筑 Gizmo「运行架构验证测试」，SpaceGameComp 每 tick 推进。遗留待办：空间站**建筑质量未计入 group 质量**（GetGroupMass 只算实体 Part + 工质，推进器 3000kg/储罐 300kg 未计入） |

---

## 9. 现状核查（2026-08-10）

> 本节为 2026-08-10 源码核查的完整快照，作为可追溯审计记录。§6.2 里程碑是高层视图，本节是源码核查视图，两者互补。

### 9.1 核查范围与方法

- **范围**：遍历 `Source/PioneerFramework/` 全部目录（Base/Combat/Components/MapGeneration/PFView/SpatialIndexing/WorldDrawLayer/WorldGenStep/Tests/UnityTest）+ `1.6/Defs/` + `About/` + 关键文件源码核查
- **方法**：LS 目录结构 + Grep 全局扫描关键符号（Morton/QueryRayHit/Ship3D/cachedWeapons/GetWeapons/SpaceStationController/WeaponMount 等）+ Read 关键文件源码（SpaceEntity/SpacePart/CombatManager/SpaceGameComp/Components/About.xml/csproj/Tests）
- **原则**：只读核查，未修改源码/Defs/csproj，未进游戏实测；遵循「以瞎猜接口为耻，以认真查询为荣」
- **产出**：M2 裁剪 22 项逐项核查结果 + 模块完成度速览 + 里程碑状态确认 + F1-F3 缺口定位

### 9.2 M2 裁剪核查表（22 项）

| # | 裁剪项 | 声明 | 核查 | 证据 |
|---|--------|------|------|------|
| 1 | Ships3D 整套（12 文件） | 删除 | ✅ | LS 无 Ships3D 目录 |
| 2 | ThreadSafety 整目录（9 文件） | 删除 | ✅ | LS 无 ThreadSafety 目录 |
| 3 | Morton3D.cs | 删除 | ✅ | LS 无 Morton3D.cs |
| 4 | Nozzle（CompNozzle + ThingDef_Nozzle.xml） | 删除 | ✅ | LS/Defs 无对应文件 |
| 5 | SpaceStationController（冻结地图） | 删除 | ✅ | LS 无 SpaceStationController.cs |
| 6 | RuntimePlanetLayerDebugActions | 删除 | ✅ | LS 无对应文件 |
| 7 | GPU 测试（CompGPUDebug + Window_GPUComputeTest） | 删除 | ✅ | LS 无对应文件 |
| 8 | WeaponMountComponentData | 删除 | ✅ | Components/ 仅 4 文件 |
| 9 | Engine/PropellantTank/Cargo ComponentData | 删除 | ✅ | Components/ 仅 4 文件 |
| 10 | AutoTest（依赖装配） | 删除 | ✅ | LS 无 AutoTest 目录 |
| 11 | RoomTypeDef 迁至 Base/Core | 迁移 | ✅ | `Base/Core/RoomTypeDef.cs` 在位 |
| 12 | SpacePart 迁至 Base/Core | 迁移 | ✅ | `Base/Core/SpacePart.cs` namespace=PioneerFramework |
| 13 | Mars 天体 + layer + settings | 删除 | ✅ | `CelestialBodies_SolarSystem.xml` 仅 Sun/Earth/Moon，含删除注释 |
| 14 | PFdebug.xml 去 GPU ThingDef | 改 | ✅ | `1.6/Defs/Debug/PFdebug.xml` 已改 |
| 15 | SpaceEntity 单 part 化 | 改 | ✅ | `SpaceEntity.cs` 无 shipDesign/武器缓存/Morton/QueryRayHit，仅注释提及裁剪 |
| 16 | CombatManager 命中改单 part slab | 改 | ✅ | `CombatManager.cs:407-421` `entity.Parts[0]` + RaySlabIntersection |
| 17 | SpaceGameComp 去 Ship3D/Controller | 改 | ✅ | grep 无 Ship3D/SpaceStationController/WeaponMount/Morton 匹配 |
| 18 | PFView 去设计分支（盒体绘制） | 改 | ✅ | `MainTabWindow_PFView.cs` 仅注释提及裁剪 |
| 19 | CompDebugShipSpawner 仅留空间站部署 | 改 | ✅ | 仅注释提及裁剪 |
| 20 | Window_CombatTest 清理 Morton 可视化 | 改 | ✅ | — |
| 21 | Tests 同步（删 RuntimePlanetLayerDebugActions 断言） | 改 | ✅ | 5 个 ps1 脚本就位 |
| 22 | mod 身份（About/csproj）改名 | 改 | ✅ | About.xml packageId + csproj AssemblyName = PioneerFrameworkLite |

**结论**：M2 裁剪声明与实际源码 100% 吻合，无残留代码（仅注释提及裁剪历史）。

### 9.3 模块完成度速览

| 模块 | 状态 | 关键证据 |
|------|------|----------|
| 轨道物理全链 | ✅ 主体完成 | NBodyIntegrator/OrbitMath/ManeuverPlanner/OrbitTransferPlanner/RendezvousPlanner/Gooding 全部在位 |
| 群组实体 | ✅ 完成 | SpaceEntityGroup 在 Base/Core |
| 月球生成链 | ✅ 完成 | WorldGenStep_MoonTiles + MoonSurfaceMapGeneration + WorldDrawLayer_MoonUngeneratedPlanetParts |
| 组件层（骨架） | ✅ 完成 | PartComponentData 基类 + RoomComponentData + ShipStats + ComponentRegistry |
| 战斗系统 | ✅ 主体完成 | CombatManager/ProjectileInstance/TargetingSystem/WeaponDef/WeaponInstance + CombatGrid（命中已单 part 化） |
| 空间站 + Pocket Map | ✅ 完成 | SpaceMapGenerator + SpaceStationMapParent + MapArchiveManager |
| 单 part 船（SOS2 式） | ✅ 形态完成 | SpaceEntity.Parts 语义单 part + SpaceMapGenerator.CreateStationEntity |
| dV 体系（F1） | ⬜ 未实现 | SpaceEntity 有 MaxDeltaV/RemainingDeltaV/TryConsumeDeltaV，但无补给/生成路径 |
| Map 炮塔开火（F2） | ⬜ 未实现 | CombatManager 无「地图建筑→3D 射弹」桥接方法 |
| 命中→Map 爆炸（F3） | ⬜ 未实现 | CombatManager 命中后无 3D→2D 坐标映射 + Map 内爆炸生成 |
| 动态 PlanetLayer | ✅ 基础设施完成 | RuntimePlanetLayerService 在位（供 DMS新边疆 未来用） |
| PFView 描边 | ✅ 完成 | ToonOutline/ 4 文件 + AssetBundle（linux/mac/win） |
| Toon Shader 资产管线 | ⚠️ 待确认 | PF_Toon.shader 存在，但是否打入 AssetBundle 需核查（归档 MasterPlan 标记为待办，登记到 TODO.md M5-2） |

### 9.4 里程碑状态确认

| 里程碑 | Lite规划声明 | 核查结论 |
|--------|-------------|----------|
| M1 | ✅ 已完成 | ✅ 一致 |
| M2 | ✅ 已完成 | ✅ 一致（裁剪核查 22 项全部落地，见 §9.2） |
| M3 | 🔵 进行中（编译通过，游戏内验证待办） | ✅ 一致（5 测试脚本就位，未见游戏内验证记录） |
| M4 | ⬜ 待办 | ✅ 一致（源码未见 dV 补给路径/Map 炮塔桥接/3D→2D 命中映射，见 §9.5） |
| M5 | ⬜ 待办 | ✅ 一致（Defs 已部分精简，未打发布包） |

### 9.5 F1-F3 缺口详述

详见 [TODO.md](./TODO.md) §2。摘要：

- **F1（dV 体系）**：`SpaceEntity` 有 `MaxDeltaV`/`RemainingDeltaV`/`TryConsumeDeltaV`/`RefillDeltaV` 字段与方法，但无补给/生成路径（测试硬编码 1e7）；`ConsumeGroupDeltaV` 已就绪（声明），需实现 Map 内补给（推进剂罐建筑/调试按钮）+ 验证机动消耗闭环。
- **F2（Map 炮塔开火）**：`CombatManager` 无「Map 炮塔 Building → 3D 射弹」桥接方法；需新增方法（复用 `FireWeapon` 的 groupId + targetPosition + spawnPosition 语义）+ 炮塔建筑 Def 定义。
- **F3（命中→Map 爆炸）**：`CombatManager.CheckSegmentGroupHit` 命中后（`hitEntryPoint`）无 3D→2D 坐标映射 + Map 内爆炸生成；需新增 part.linkedMapId 关联 Map 内坐标映射 + 在该位置生成爆炸（视觉 + 伤害反馈）。

> 三项构成 Lite 首发最小玩法闭环：**变轨（F1）→ 对射（F2）→ 受击反馈（F3）**。全部 ⬜ 待办，登记到 [TODO.md](./TODO.md)。
=======
| 2026-08-12 | **M4/F1 dV 体系落地**（自上次 push 4926b4a 后的核心工作）：①工质储罐 CompPropellantTank（加注/消耗/摧毁同步 mapComp 工质向量，一条船多工质并存）+ PropellantDefs + Buildings_PropellantTank.xml（commit 8353e17「增加工质罐」）；②推进器 CompThruster（ve 在引擎上、ṁ/工质注册）+ Buildings_Thrusters.xml；③SpaceMapComp 工质网络 PropellantNetwork（Σ(ve·ṁ)/Σṁ 聚合、Thrust=ve·ṁ、多网络并行）+ AddPropellantMass/TryConsumePropellant/AddPropellantCapacity；④SpaceEntity `RemainingDeltaV/MaxDeltaV` 改计算属性（Tsiolkovsky 推导、不落盘不被扣），删 TryConsumeDeltaV/RefillDeltaV；⑤BurnCalculator 多网络估算；⑥ManeuverQueueWindow 顶部「当前网络」单选（新机动继承）+ 逐条网络标签/估算；`currentNetwork` Scribe 序列化；⑦双引擎测试场景（核热-液氢 + 离子-氙独立选网）；⑧时间流速策略定调：射弹在飞 1/60x、有机动强制 1x、8x 保留不验证（Lite 后 Full 用）；burn 双流速（1x 大步长 / 1/60x 与地图 tick 对齐）工作逻辑 |
| 2026-08-12 | **burn 表现层 + 合冲量架构**：①储罐差值同步——burn 扣 mapComp 向量后储罐建筑本地逐 tick 追平（液面真实下降）；发现 **pocket map 隐藏状态下 Thing.CompTick 不可靠**，差值同步改由 SpaceGameComp（GameComponent）每 tick 驱动；②推进器 `IsBurning` + PostDraw 喷焰（SpaceMapComp.SetThrustersBurning 传播）；③**合冲量模式**：`SpaceEntityGroup.pendingImpulse` 累积器——burn/碰撞动量交换/爆炸/手动 ΔV 多来源顺序无关地累加，物理步首 `ApplyPendingImpulses` 统一施加并清零；并行物理区不再直接写 `CurrentOrbit.velocity`（消除多冲量顺序依赖 + 并行写隐患，为未来武器后坐冲量铺路） |
| 2026-08-12 | **tick 基准统一 + 圆轨修复**：①executeTick 统一 physicsTick 基准（QueueManeuver/测试场景/ManeuverQueueWindow 显示），修复 Fast 档下"机动永不到期"（physicsTick 8x 偏移 vs TicksGame 正数错位）；②圆轨速度相位修复——SpaceGameComp 圆轨分支同步解析速度、ManeuverPlanner/OrbitTransferPlanner 用 `GetCircularVelocityAtTick`；③Pe/Ap 标记漂移修复（SpaceGroupVisualManager 圆轨分支改解析速度，消除虚假偏心率）；④Group 信息面板改固定屏幕左侧边栏 |
| 2026-08-12 | **游戏内自动化测试 BurnArchitectureTest**：部署核热空间站 → 规划 ΔV=30 机动 → 状态机自动断言（推进器 IsBurning 生命周期 / pendingImpulse 清零 / remainingBurnDV 归零 / burn 冲量对账 / 储罐差值同步 burn 路径与外部扣减路径）——**7 断言全绿**；入口 = Debug 建筑 Gizmo「运行架构验证测试」，SpaceGameComp 每 tick 推进。遗留待办：空间站**建筑质量未计入 group 质量**（GetGroupMass 只算实体 Part + 工质，推进器 3000kg/储罐 300kg 未计入） |
>>>>>>> 932a33d (F1 dV 体系 + burn 架构调整：工质网络/推进器/dV 显示/burn 表现层/合冲量模式/圆轨修复/自动化测试)

---

## English Translation

# PioneerFramework Lite Project Charter & Roadmap

> Created: 2026-08-08
> Purpose: Project charter and boundary planning document for "PioneerFramework Lite", recording the relationship between Lite and master, scope, audit conclusions, and open decisions.
>
> **Status markers**: Same as MasterPlan (⬜ Pending ｜ 🔵 In Progress ｜ 🟡 Pending Verification ｜ ✅ Completed ｜ ⚪ Deprecated)

---

## 1. Decision Background and Principles

### 1.1 Decision

Given the development pace after PioneerFramework's project launch, start developing **PioneerFramework Lite**: organize the currently **stable Earth–Moon system portion** as a prerequisite for **DMS: New Frontier**, so players can play New Frontier earlier.

### 1.2 Guiding Principles (Rationale)

- **Carefully polish and optimize algorithms** — No compromise on algorithm quality; continue refining physics/grid/performance optimization.
- **Deliver more comprehensive features** — Do not reduce the feature coverage of the full framework.
- **Don't make players wait too long** — Deliver a stable closed loop early through Lite, while the full framework continues evolving on master.

The balance point across the three principles: **Lite handles "playable as soon as possible"; master handles "comprehensive and complete."**

### 1.3 Relationship with DMS: New Frontier

- Lite is a **pure prerequisite framework** (confirmed by user): it only provides Earth–Moon system spatial simulation capabilities and contains no New Frontier gameplay content.
- DMS: New Frontier is a standalone content mod depending on the Earth–Moon capabilities provided by Lite.
- Player path: Lite (prerequisite framework) → DMS: New Frontier (content) → playable sooner.

---

## 2. Repository Strategy (Confirmed)

| Item | Decision | Notes |
|------|----------|-------|
| Organization | **Separate new repository** | Does not share the master repo; completely decoupled |
| Code origin | **One-time copy** from the current master snapshot | Frozen at a stable point |
| Sync channel | **Severed** (no upstream, no auto-merge) | Subsequent master commits do not flow into Lite |
| Impact on master | **Zero changes** | No new branches, no modified files |
| Porting mechanism | Manual one-way port (only when explicitly requested by user) | Cherry-pick style porting of critical fixes/optimizations as needed |

### 2.1 Trade-offs and Boundaries

- **Trade-off**: Subsequent bug fixes and algorithm optimizations on master (e.g., projectile polynomial O1, lazy universe O2) will not automatically flow into Lite.
- **Boundary**: Both lines evolve independently without interfering with each other; one-way porting occurs only on explicit user request.
- **Semantics**: Lite = "re-release + lightweight maintenance" line of a stable snapshot; master = continuous R&D line.

---

## 3. Lite Scope Definition (User Confirmed)

### 3.1 Included (Confirmed as Releasable Baseline)

| Module | Notes | MasterPlan Status |
|--------|-------|-------------------|
| Full orbital physics chain | N-body integration, circular orbit maintenance, maneuver planning, Lambert transfer, rendezvous planning | ✅ Mostly complete |
| Moon + space stations + maps | Lunar surface generation, space station creation, Pocket Map | ✅ Mostly complete |

### 3.2 Deferred / Excluded (Design Decisions Confirmed, 2026-08-08)

| Module | Reason | MasterPlan Status |
|--------|--------|-------------------|
| 3D ship assembly | **Design decision: drop "building big ships"** — keep only SOS2-style "single-part ships with an interior map" | 🔵 In Progress |
| Interplanetary travel | **Design decision: stay inside the Earth–Moon system** — no interplanetary/outer-system travel; celestial bodies and play area are locked to Earth–Moon | — |
| Surface exploration / economy & diplomacy | Not started | ⬜ Not Started |

> **Combat system retained**: Station-to-station broadsides/exchanges are core gameplay, so combat is kept. However, due to single-part simplification, part-level hit detection is significantly simplified (see §5.3).

> Ship form factor decision: **single part + interior map** (SOS2 style). That is, each **vehicle-class** SpaceEntity (ship/space station) has only one SpacePart carrying one Pocket Map (cabins); entering/exiting the map is boarding. Reuses the existing space station pattern (`CreateStationEntity` is already single-part + Map).
>
> ⚠️ **"Single-part" constrains only vehicles, not all entities**: Projectiles such as missiles/drones are **pure-physics parts/entities without a Map** and keep that form (`SpacePart.linkedMapId = -1` means "no-Map part"; `ProjectileInstance` inherently has no Map). Missile/drone weapon Def fields (the missile*/drone* fields on `WeaponDef`) are preserved; the current implementation follows the generic projectile path just like master.

### 3.3 Launch Feature Goals (Gameplay Loop, User Description 2026-08-08)

| # | Goal | Current State | Lite Implementation |
|---|------|---------------|---------------------|
| F1 | **Stations / single-part satellites / missiles with dV can change orbits** | Orbit-change mechanics already exist (maneuver queue + gradual burn + `RemainingDeltaV` consumption); **dV source not implemented** (`RemainingDeltaV`/`MaxDeltaV` fields exist, but no refuel/generation path; tests hardcode 1e7) | Implement dV system: stations/single-part satellites/missiles carry real dV; executing maneuvers consumes dV to change orbit (`ConsumeGroupDeltaV` is ready) |
| F2 | **Space stations can fire** | Weapon mounting mechanism removed (§5.5); design decided: Map turret Building → 3D projectile | Implement "map building ↔ space entity" bridge: turret buildings call a new `CombatManager` method to spawn projectiles in 3D space |
| F3 | **When a station is hit → spawn an explosion at the corresponding part location on the map** | **Not implemented** (3D hits currently damage only the 3D part, with no in-Map feedback) | Add: after hitting a part, map the 3D hit point to coordinates inside the part's linked Pocket Map and spawn an explosion there (visual/damage feedback) |

> These three goals form Lite's minimal launch gameplay loop: **orbit change (maneuver) → exchange fire (shooting) → hit feedback (in-Map explosion)**. F1 depends on existing maneuver mechanics + new dV refuel implementation; F2 depends on the §5.5 bridge design; F3 is brand-new functionality (3D→2D hit coordinate mapping + in-Map explosion spawning).

---

## 4. Audit Conclusions (2026-08-08 Source Inspection)

### 4.1 Module Independence Audit Results

**Clean and extractable (no combat/assembly dependencies)**:

| Module | Files | Dependencies |
|--------|-------|--------------|
| Full orbital physics chain | `Base/Orbital/` (NBodyIntegrator, OrbitMath, ManeuverPlanner, OrbitTransferPlanner, RendezvousPlanner, Gooding, CelestialBodyManager) | ✅ No internal PioneerFramework sub-namespace dependencies |
| Group entity | `Base/Core/SpaceEntityGroup.cs` | ✅ Clean (only System/Unity/Verse/RimWorld) |
| Lunar generation chain | `WorldGenStep/`, `WorldDrawLayer/`, `MapGeneration/MoonSurfaceMapGeneration.cs` | ✅ Clean (no internal PioneerFramework dependencies) |
| Component layer | `Components/` | ✅ Clean (no Combat/Ships3D/SpatialIndexing dependencies) |

**Hard coupling points (must be handled in Lite trimming)**:

| # | File | Depends On | Purpose |
|---|------|------------|---------|
| C1 | `Base/Core/SpaceEntity.cs` | `Combat` (SpacePart/WeaponInstance/CombatGrid) + `Ship3D` + `Components` | Entity carries part list, weapon cache, Morton index, raycast query |
| C2 | `Base/Game/SpaceGameComp.cs` | `Combat` (CombatGrid/CombatManager/ProjectileInstance) | Group registration/destruction, coarse projectile grid, time scaling |
| C3 | `Base/MapComp/SpaceMapGenerator.cs` | `Combat` (SpacePart) + `Components` | Station entities use SpacePart to represent volume |
| C4 | `PFView/MainTabWindow_PFView.cs` | `Combat` (projectile/weapon UI) | 3D view renders projectiles and weapon lists |
| C5 | `Base/Game/TimeScaleManager.cs` | `CombatManager` | Keeps Combat time tier while projectiles are in flight |

### 4.2 Core Conclusions

- **Orbital physics and lunar generation are clean** and can be extracted wholesale.
- **However, the core orbital entity SpaceEntity is deeply entangled with combat/assembly**: `SpaceEntity` embeds `SpacePart` (Combat namespace), `WeaponInstance`, `Ship3D.shipDesign`, and the Morton hit index — these are runtime carriers shared by combat and assembly.
- Therefore **"deleting the combat and assembly directories" is not viable**; a trimming strategy must be chosen (see §5).

### 4.3 Actual Dependency of Space Stations on SpacePart

`SpaceMapGenerator.CreateStationEntity` uses `SpacePart` to construct the physical volume of a space station (width × 50m × depth) — this is a **pure volume representation with no combat semantics**, demonstrating that `SpacePart` can exist independently as the "spatial entity volume/mass base layer".

---

## 5. Trimming Strategy (Converged: Single-Part)

> 2026-08-08 user direction: drop "building big ships" (Ships3D multi-part assembly), keep only SOS2-style "single-part ships with maps"; stay within Earth–Moon; **keep combat** (station exchanges), but significantly simplify part-level detection.

### 5.1 Overall Plan: Type A (Minimal-Dependency Trim) + Single-Part

- **Retain** `SpacePart`/`Components` as the "spatial entity volume/mass" base layer (no combat semantics).
- **Retain** the combat system (`CombatManager`/`ProjectileInstance`/`WeaponDef`/`WeaponInstance`/`TargetingSystem`/`CombatGrid`) for station-to-station combat.
- **Strip** the assembly system: `Ship3D`/`ShipPartDef`/`ShipPartDefs`/`ShipPartInstance`/`ShipPartTemplate`/`ShipPartMeshGenerator`/assembly windows and ThingComps.
- **Single-part**: converge `SpaceEntity`'s `List<SpacePart>` semantics to "at most one part + one map"; hit checks and ship-to-ship collisions simplify substantially with single-part (§5.3).

### 5.2 Source Deletion List (Entire Ships3D Suite)

| File | Notes |
|------|-------|
| `Ships3D/Ship3D.cs` | Multi-part assembly data + binary blueprint serialization |
| `Ships3D/ShipPartDef.cs` / `ShipPartDefs.cs` | Part definitions and registry |
| `Ships3D/ShipPartInstance.cs` / `ShipPartTemplate.cs` | Assembly instances / templates |
| `Ships3D/ShipPartMeshGenerator.cs` | Multi-shape Mesh generation |
| `Ships3D/CompShipDesigner.cs` / `CompShipAssembler.cs` / `CompPartTemplateDesigner.cs` | Assembly ThingComps |
| `Ships3D/Window_ShipDesigner3D.cs` / `Window_ShipAssembler3D.cs` / `Window_PartTemplateDesigner.cs` | 3D assembly windows |
| `Ships3D/RoomTypeDef.cs` | ⚠️ **Retain but relocate**: `SpacePart`/PFView references room types; move to `Base/Core` or a dedicated directory |

### 5.3 Combat: Retain + Single-Part Simplification

| Item | Action |
|------|--------|
| `Combat/CombatManager.cs` / `TargetingSystem.cs` / `ProjectileInstance.cs` | ✅ **Retain** (station combat core; weapon source moves to new interface, see §5.5 cascading cleanup) |
| `Combat/WeaponDef.cs` / `WeaponInstance.cs` | ✅ **Retain** (weapon type/instance classes retained; "turret mounted as part" mechanism deleted; mounting method to be newly written) |
| `SpatialIndexing/CombatGrid.cs` | ✅ **Retain** (multi-cell registration + velocity-tiered collision + RaySlabIntersection utility) |
| `SpatialIndexing/Morton3D.cs` | ❌ **Delete** (2026-08-08 user direction "just drop Morton": part-level spatial index has no value after single-part) |
| `Base/Nozzle/CompNozzle.cs` + `ThingDef_Nozzle.xml` | ❌ Ground thruster test (prerequisite for spacecraft launch system, not in Lite) |
| `Base/Game/RuntimePlanetLayerService.cs` | ✅ **Retain** (infrastructure for dynamically generating/removing PlanetLayers at runtime, for future dynamic planet creation in DMS: New Frontier) |
| `Base/Debug/RuntimePlanetLayerDebugActions.cs` | ❌ **Delete** (pure debug entry point, no production callers) |
| `Base/MapComp/SpaceStationController.cs` | ❌ **Delete** (2026-08-08 user direction "delete frozen maps too") — cascading cleanup: `SpaceGameComp` unfreeze logic, `MapArchiveManager` archive freeze, two controller additions in `SpaceMapGenerator`, `SpaceStationMapParent` freeze Gizmo |
| `ThreadSafety/` entire directory (9 files) | ❌ **Delete** (pure test tools: DeterminismTest/FmaSupportTest/PerformanceBenchmark/RaceConditionDetector/StressTest/TestResult/ThreadSafetyAssert/ThreadSafetyTestRunner/Window_ThreadSafetyTest) |
| `Base/Debug/CompGPUDebug.cs` + `Window_GPUComputeTest.cs` | ❌ **Delete** (pure GPU compute debug entry points) |
| `Base/MapComp/MapArchiveManager.cs` / `MapArchiveData.cs` | ✅ **Retain** (formal map archive/restore feature driven by `SpaceGameComp.BeginArchiveMap/BeginRestoreMap`) |

**Single-part simplification (core payoff)**:

1. **Projectile hit** (`CombatManager.CheckSegmentGroupHit`): Previously two-level detection "Entity AABB slab → `entity.QueryRayHit` (Morton part-level) → hit Part". After single-parting vehicles (ships/stations), the hit chain simplifies to "Entity AABB slab → hit the sole part"; `QueryRayHit` is deleted (Morton DDA traversal and binary search chain removed).
2. **Ship-to-ship collision** (`CombatManager.CheckShipCollisions`): Currently "sphere broadphase + AABB overlap + velocity tiering", which already does not depend on part count — **keep as-is**; after single-part, the AABB is the entire ship shape with no part aggregation needed, simplifying `GetGroupBounds`.
3. **Missiles/drones (no-Map parts)**: Not vehicles; use the generic `ProjectileInstance` path (no parts, no Morton), unaffected by single-part.

### 5.4 Source Refactoring List (Decoupling Core Couplings)

| # | File | Changes |
|---|------|---------|
| C1 | `Base/Core/SpaceEntity.cs` | Remove `Ship3D.shipDesign` reference; single-part `parts` semantics; remove `QueryRayHit` and Morton index (`GetOrBuildMortonIndex`/`MortonEntry`/`BinarySearchMorton`/`debugCellVisitedCount`, etc.); hit detection handled directly by `CombatManager` AABB; remove weapon cache (`cachedWeapons`/`GetWeapons`/`GetWeaponForPart`/`WeaponsVersion` — turret-as-part mounting removed, §5.5); move `SpacePart` out of `Combat` namespace (rename/relocate) |
| C2 | `Base/Game/SpaceGameComp.cs` | Retain `CombatGrid`/`CombatManager` references (combat kept); remove `Ship3D`-related code; retain projectile registration/destruction and time-scaling branches |
| C3 | `Base/MapComp/SpaceMapGenerator.cs` | Update `SpacePart` reference to new namespace; retain `CreateStationEntity`/`GenerateRoomMap` (reused by single-part ships) |
| C4 | `PFView/MainTabWindow_PFView.cs` | Remove `ShipPartMeshGenerator` reference (assembly Mesh); draw single-part ships as boxes; **retain** projectile rendering / weapon list UI |
| C5 | `Base/Game/TimeScaleManager.cs` | Retain `CombatManager` reference (keep Combat tier while projectiles are in flight; unchanged since combat is kept) |

### 5.5 Components Retention Verdict

| Component | Retain? | Reason |
|-----------|---------|--------|
| `RoomComponentData` | ✅ | Core to vehicles (ships/stations): interior map (consumed by `SpaceMapGenerator.GenerateRoomMap`) |
| `EngineComponentData` / `PropellantTankComponentData` / `CargoComponentData` | ❌ **Delete** (2026-08-08 user direction) | No creation path (no `AddComponent` calls anywhere), thrust/propellant/cargoCapacity have no consumers; to be brought in with master's component system when porting F1 dV |
| `WeaponMountComponentData` | ❌ **Delete** (2026-08-08 user direction "no longer need turrets as parts" — entire part-mounted weapon mechanism removed, weapon system to be rewritten) |

> ⚠️ **Retain component skeleton**: `PartComponentData` (base class) + `SpacePart.components` + `ComponentRegistry` + `ShipStats` remain — `SpacePart.Mass` (collision/explosion mass basis) depends on component aggregation; `ShipStats` still holds extension fields like thrust/powerGen (currently write-only/unused; restore writing when porting F1 components).

> ⚠️ **Cascading cleanup of weapon mounting chain** (after deleting `WeaponMountComponentData`): delete `SpacePart.weaponInstance`/`CreateWeaponInstance`/`DisableWeapon`; delete `SpaceEntity` weapon cache (`cachedWeapons`/`GetWeapons`/`GetWeaponForPart`/`WeaponsVersion`); remove entity collection source (`entity.GetWeapons()`) in `CombatManager.GetGroupWeapons`; change `TargetingSystem` weapon lookup to the new interface.

> 💡 **New weapon source design (2026-08-08 user direction)**: **Map turret Building (2D in-map building) → new method spawns projectiles directly in 3D space**. Weapons are no longer mounted on hull parts; instead, turret buildings inside the map initiate firing by calling a new "Map turret fire" method on `CombatManager` (reusing `FireWeapon`'s groupId + targetPosition + spawnPosition semantics, passing the turret's corresponding 3D spawn position and target), spawning `ProjectileInstance` directly in 3D space. This is isomorphic to the removed `CompNozzle` (map building → 3D thrust) — a "map building ↔ space entity" bridge. This closes the loop for combat weapon sources with no entity-level weapon list required.

### 5.6 Defs Deletion List

| Defs | Notes |
|------|-------|
| `ShipParts/ShipPartDefs.xml` | Part prototypes |
| `Things/ThingDef_ShipAssembler.xml` / `ThingDef_ShipDesigner.xml` / `ThingDef_Nozzle.xml` | Assembly bench / thruster test building |
| Mars in `CelestialBodies_SolarSystem.xml` | No interplanetary travel; Mars test body deleted, leaving only Sun/Earth/Moon |

> `Combat/WeaponDefs.xml` is **retained** (station combat weapons).

### 5.7 Whether Assembly Will Be Added to Lite Later

- Current decision: **No**. Lite launch = Earth–Moon system + single-part ships + station combat.
- If DMS: New Frontier launch genuinely requires multi-part ship construction, evaluate separately as a Lite v0.2+ addition (requires porting from master).

---

## 6. Version Plan (Draft)

```
Lite v0.1.0 (first releasable version)
  ├── Full orbital physics chain (N-body integration, circular orbit, maneuvers, Lambert, rendezvous)
  ├── dV system (F1: stations/single-part satellites/missiles carry dV and consume it for maneuvers)
  ├── Moon generation (three biomes, surface terrain)
  ├── Single-part ships (SOS2 style: one SpacePart + interior Pocket Map)
  ├── Space stations + Pocket Map (reuses single-part ship form)
  ├── Station combat (F2: Map turret → 3D projectile; F3: hit → in-Map explosion)
  ├── Celestial-body relative coordinate sync (Phase 2.4, already merged into master mainline)
  └── Save basics (SpaceGameComp/SpaceEntity/SpaceEntityGroup serialization)
```

### 6.1 Release Checklist (Lite v0.1.0 Directory Layout Draft)

```
PioneerFrameworkLite/
  ├── About/
  ├── 1.6/           # Runtime assets (Defs/Textures/Patches trimmed per §4.1 scope)
  ├── Assemblies/PioneerFrameworkLite.dll
  ├── Source/        # Trimmed source code (clean modules from §4.1 + trimmed core)
  └── Defs/          # Earth–Moon related only (CelestialBodies/PlanetLayers/Biomes/MapGen/Weather/Terrain…)
```

### 6.2 Milestones

| Milestone | Content | Status |
|-----------|---------|--------|
| M1 | Confirm trimming strategy (§5, converged: single-part + combat retained) | ✅ Completed |
| M2 | Create repo + snapshot copy + source trim (§5.2–5.4) | ✅ Completed (2026-08-08: trimmed + compiles + regression tests pass; in-game verification belongs to M3) |
| M3 | Compile + in-game verification (orbit / Moon / single-part ship / station / combat) | 🔵 In Progress (bodies/orbits verified; dV burn automated test all green; full single-part ship/station/combat verification pending; 2026-08-10 source audit: 5 test scripts in place) |
| M4 | Implement launch feature goals (§3.3 F1–F3: dV system / Map turret fire / hit → Map explosion) | 🔵 In Progress (**F1 dV system complete**: propellant network/thrusters/dV display/burn execution full chain landed and verified by automated test; F2/F3 pending) |
| M5 | Trim Defs (§5.6) + release packaging | ⬜ Pending |

---

## 7. Risks and Mitigations

| Risk | Description | Mitigation |
|------|-------------|------------|
| Save incompatibility | Lite save field set differs from master; cross-loading corrupts saves | Separate Lite save prefix / mod ID; document that saves cannot be mixed |
| Compile breakage after trimming | 3 core files (SpaceEntity/SpaceGameComp/PFView) carry assembly references (combat refs kept) | Decouple one by one per §5.4 and verify compilation (M3) |
| Single-part breaks hit/collision | Misdetection after changing `CombatManager` hit chain (QueryRayHit/Morton) | After degenerating hit to single-part slab, verify `[命中]` logs in combat (M3) |
| Missed `SpacePart` migration sites | Remaining call sites missed after moving `SpacePart` out of Combat namespace | Global grep `SpacePart`/`Ship3D` to zero after migration (M3) |
| Single-part breaks stations | Places where `SpaceMapGenerator` assumes multi-part semantics | Keep single-part path verification for `CreateStationEntity`/`GenerateRoomMap` (M3) |
| Feature drift | Two lines evolve separately; fixes don't propagate | Maintain a manual one-way porting list (register when user fixes critical bugs on master) |
| Player wait | Lite has no assembly; playable loop depends on DMS: New Frontier content | Align launch requirements early with content side (§5.7) |

---

## 8. Changelog

| Date | Change |
|------|--------|
| 2026-08-08 | Project kickoff: user decided to start PioneerFramework Lite, packaging the stable Earth–Moon portion as prerequisite for DMS: New Frontier; confirmed separate new repo + pure prerequisite positioning + scope (full orbital physics + Moon/stations/maps); completed source audit, recorded 5 hard couplings and 3 trimming strategies; trimming strategy and assembly/combat inclusion pending user direction |
| 2026-08-08 | Trimming strategy converged: user directed "drop big-ship building, keep only SOS2-style single-part ships with maps" and "stay in Earth–Moon". §3.2 updated as design decisions; §5 rewritten as single-part plan (deletions: entire Ships3D / combat / Nozzle / Morton / CombatGrid; refactors C1–C5; Components verdict; Defs deletions incl. Mars); milestone M1 complete |
| 2026-08-08 | Combat retention correction: user confirmed "combat doesn't need to be cut, station exchanges are core gameplay"; §5.3 changed to "combat retained + single-part simplification" (hit degenerates to single-part slab, ship-ship collision kept, Morton removable); C1/C2/C4/C5 rolled back combat removals; WeaponDefs.xml retained; version plan adds station combat; milestone M1 updated |
| 2026-08-08 | No-Map part addition: user confirmed "no-Map parts like missiles are still needed"; §3.2 clarifies single-part constrains only vehicles; missiles/drones are no-Map pure-physics parts (`linkedMapId=-1`), WeaponDef missile*/drone* fields retained |
| 2026-08-08 | Morton removal decision: user confirmed "drop Morton outright"; §5.1/§5.3/§5.4 updated — Morton3D.cs deleted, `QueryRayHit`/Morton index removed from SpaceEntity, hit chain simplified to direct AABB check |
| 2026-08-08 | Dynamic PlanetLayer confirmed: `RuntimePlanetLayerService` (runtime dynamic PlanetLayer creation/removal) retained as infrastructure; pure debug entry point `RuntimePlanetLayerDebugActions.cs` deleted |
| 2026-08-08 | Feature audit: map archive/restore (`MapArchiveManager`/`MapArchiveData`) retained; **frozen map (`SpaceStationController`) deleted** (cascading cleanup of `SpaceGameComp`/`MapArchiveManager`/`SpaceMapGenerator`/`SpaceStationMapParent` references); entire `ThreadSafety` directory deleted; GPU tests (`CompGPUDebug`/`Window_GPUComputeTest`) deleted |
| 2026-08-08 | Weapon mount deletion: user confirmed "no longer need turrets as parts" — `WeaponMountComponentData` deleted, entire part-mounted weapon mechanism removed (`SpacePart.weaponInstance`/`CreateWeaponInstance`/`DisableWeapon`, `SpaceEntity` weapon cache, `CombatManager.GetGroupWeapons` collection source, `TargetingSystem` weapon lookup); weapon type/instance classes (`WeaponDef`/`WeaponInstance`/`ProjectileInstance`) retained; mounting method to be newly written |
| 2026-08-08 | New weapon source design: user directed "turret Buildings on the Map can spawn projectiles directly in 3D space via a method" — "map building ↔ space entity" bridge (isomorphic to deleted `CompNozzle`); closes combat weapon source loop without entity-level weapon lists; §5.5 documents new interface plan |
| 2026-08-08 | Launch feature goals (§3.3): user described gameplay loop: F1 stations/satellites/missiles with dV change orbits (dV source to be implemented, maneuver mechanics ready), F2 station firing (Map turret → 3D projectile), F3 station hit spawns explosion at corresponding part location on map (new feature: 3D→2D hit coordinate mapping + in-Map explosion); milestone M4 added |
| 2026-08-08 | **M2 executed (repo + snapshot + source trim)**: after commit e3f2d03 snapshot, completed trimming — ① Deleted: entire Ships3D (12 files; RoomTypeDef moved to `Base/Core/`), entire ThreadSafety, Morton3D, Nozzle, SpaceStationController (frozen maps), RuntimePlanetLayerDebugActions, GPU tests, WeaponMountComponentData, AutoTest (depended on assembly, deleted together); ② Refactored: SpacePart moved to `Base/Core/` (namespace changed to PioneerFramework, stripped weapon mount & ShipPartDef deps), SpaceEntity single-parted (removed shipDesign/weapon cache/Morton/QueryRayHit), CombatManager hit changed to direct single-part slab, PFView/Window_SpaceBattleView3D removed design branches (box draw), CompDebugShipSpawner kept station deployment only, Window_CombatTest cleaned Morton visualization; ③ Defs: deleted ShipPartDefs/assembly ThingDefs/Nozzle/Mars (body+layer+settings), removed GPU ThingDef from PFdebug.xml; ④ Mod identity: About.xml changed to `NewFrontierTeam.PioneerFrameworkLite`, csproj AssemblyName changed to `PioneerFrameworkLite` (output dll renamed), Tests scripts synced (removed RuntimePlanetLayerDebugActions assertion, added netstandard SDK fallback + handler `$script:` scope fix); 0 compile errors, all 5 regression test scripts pass. **M3 in-game verification pending** (orbit / Moon / single-part ship / station / combat) |
| 2026-08-08 | **Component pruning (§5.5 revision)**: after reviewing `Components/`, user decided to delete `EngineComponentData`/`PropellantTankComponentData`/`CargoComponentData` (no `AddComponent` creation path anywhere; thrust/propellant/cargoCapacity unconsumed); retain component skeleton (PartComponentData base + SpacePart.components + ComponentRegistry + ShipStats + RoomComponentData) — `SpacePart.Mass` collision/explosion mass basis relies on component aggregation; F1 dV port will bring them in with master's component system. Assert-ShipStats changed to Room component aggregation test (mass=400 → 1kg fallback after removal) |
| 2026-08-10 | **Current-state audit**: checked all 22 M2 trim items in source and confirmed all landed (Ships3D/ThreadSafety/Morton3D/Nozzle/SpaceStationController/RuntimePlanetLayerDebugActions/GPU tests/WeaponMountComponentData/Engine/PropellantTank/Cargo/AutoTest deleted; SpacePart+RoomTypeDef moved to Base/Core with namespace PioneerFramework; SpaceEntity single-parted without shipDesign/weapon cache/Morton/QueryRayHit; CombatManager hit uses single-part slab `entity.Parts[0]` + RaySlabIntersection; PFView/Window_SpaceBattleView3D/CompDebugShipSpawner stripped assembly branches; Mars body+layer+settings removed leaving Sun/Earth/Moon); M1–M5 statuses confirmed consistent; created `DesignNotes/TODO.md` as Lite's granular task list (5 M3 in-game checks + 9 M4 F1–F3 tasks + 4 M5 packaging + 2 legacy = 20 items). See §9 |
| 2026-08-12 | **M4/F1 dV system landed** (core work since last push 4926b4a): ① Propellant tank `CompPropellantTank` (refuel/consume/destroy syncs mapComp propellant vector; multiple propellants coexist on one ship) + PropellantDefs + Buildings_PropellantTank.xml (commit 8353e17 "add propellant tank"); ② Thruster `CompThruster` (ve on engine, ṁ/propellant registration) + Buildings_Thrusters.xml; ③ `SpaceMapComp` propellant network `PropellantNetwork` (Σ(ve·ṁ)/Σṁ aggregation, Thrust=ve·ṁ, multi-network parallel) + AddPropellantMass/TryConsumePropellant/AddPropellantCapacity; ④ `SpaceEntity` `RemainingDeltaV/MaxDeltaV` converted to computed properties (Tsiolkovsky-derived, not persisted or deducted directly); deleted TryConsumeDeltaV/RefillDeltaV; ⑤ `BurnCalculator` multi-network estimation; ⑥ `ManeuverQueueWindow` top "current network" radio selector (inherited by new maneuvers) + per-item network tag/estimate; `currentNetwork` Scribe serialization; ⑦ Dual-engine test scenario (nuclear thermal–LH2 + ion–Xe independent network selection); ⑧ Time-scale policy decided: projectiles in flight 1/60x, active maneuver forces 1x, 8x retained unverified (for Full after Lite); dual burn speed logic (1x large step / 1/60x aligned to map ticks) |
| 2026-08-12 | **Burn presentation layer + summed-impulse architecture**: ① Tank delta sync — after burn deducts mapComp vector, tank buildings locally catch up each tick (visible fluid drop); discovered **`Thing.CompTick` is unreliable while a pocket map is hidden**, so delta sync moved to `SpaceGameComp` (`GameComponent`) driven every tick; ② Thruster `IsBurning` + PostDraw plume (propagated by `SpaceMapComp.SetThrustersBurning`); ③ **Summed-impulse pattern**: `SpaceEntityGroup.pendingImpulse` accumulator — burn/collision momentum exchange/explosion/manual ΔV accumulate order-independently and are applied & cleared together by `ApplyPendingImpulses` at the start of the physics step; parallel physics no longer writes `CurrentOrbit.velocity` directly (eliminates multi-impulse ordering dependency + parallel write hazard, paving the way for future weapon recoil impulse) |
| 2026-08-12 | **Tick baseline unification + circular orbit fix**: ① Unified `executeTick` to `physicsTick` baseline (`QueueManeuver`/test scenarios/`ManeuverQueueWindow` display), fixing "maneuver never expires" under Fast speed (physicsTick 8x offset vs TicksGame positive mismatch); ② Circular orbit velocity phase fix — `SpaceGameComp` circular orbit branch syncs analytical velocity, `ManeuverPlanner`/`OrbitTransferPlanner` use `GetCircularVelocityAtTick`; ③ Pe/Ap marker drift fix (`SpaceGroupVisualManager` circular branch switched to analytical velocity, eliminating spurious eccentricity); ④ Group info panel changed to fixed left screen sidebar |
| 2026-08-12 | **In-game automated test `BurnArchitectureTest`**: deploys nuclear thermal station → plans ΔV=30 maneuver → state machine auto-asserts (thruster IsBurning lifecycle / pendingImpulse cleared / remainingBurnDV zeroed / burn impulse reconciliation / tank delta sync on both burn and external-deduction paths) — **7/7 assertions green**; entry = Debug building Gizmo "Run Architecture Verification Test", stepped every tick by `SpaceGameComp`. Open TODO: station **building mass is not included in group mass** (`GetGroupMass` counts only entity Part + propellant; 3000kg thruster / 300kg tank excluded) |

---

## 9. Current-State Audit (2026-08-10)

> This section is the complete snapshot of the 2026-08-10 source audit, kept as a traceable audit record. §6.2 milestones are the high-level view; this section is the source-audit view — both complement each other.

### 9.1 Audit Scope and Method

- **Scope**: Traversed all directories under `Source/PioneerFramework/` (Base/Combat/Components/MapGeneration/PFView/SpatialIndexing/WorldDrawLayer/WorldGenStep/Tests/UnityTest) + `1.6/Defs/` + `About/` + key source files
- **Method**: LS directory layout + global Grep for key symbols (Morton/QueryRayHit/Ship3D/cachedWeapons/GetWeapons/SpaceStationController/WeaponMount, etc.) + Read key source files (SpaceEntity/SpacePart/CombatManager/SpaceGameComp/Components/About.xml/csproj/Tests)
- **Principle**: Read-only audit; no source/Defs/csproj modified, no in-game run; followed "shame in guessing interfaces, honor in querying carefully"
- **Output**: Item-by-item check of all 22 M2 trim items + module completeness overview + milestone status confirmation + F1–F3 gap identification

### 9.2 M2 Trim Audit Table (22 Items)

| # | Trim Item | Claimed | Verified | Evidence |
|---|-----------|---------|----------|----------|
| 1 | Entire Ships3D (12 files) | Deleted | ✅ | LS shows no Ships3D directory |
| 2 | Entire ThreadSafety (9 files) | Deleted | ✅ | LS shows no ThreadSafety directory |
| 3 | Morton3D.cs | Deleted | ✅ | LS shows no Morton3D.cs |
| 4 | Nozzle (CompNozzle + ThingDef_Nozzle.xml) | Deleted | ✅ | No matching files in LS/Defs |
| 5 | SpaceStationController (frozen maps) | Deleted | ✅ | LS shows no SpaceStationController.cs |
| 6 | RuntimePlanetLayerDebugActions | Deleted | ✅ | No matching file in LS |
| 7 | GPU tests (CompGPUDebug + Window_GPUComputeTest) | Deleted | ✅ | No matching files in LS |
| 8 | WeaponMountComponentData | Deleted | ✅ | `Components/` has only 4 files |
| 9 | Engine/PropellantTank/Cargo ComponentData | Deleted | ✅ | `Components/` has only 4 files |
| 10 | AutoTest (depends on assembly) | Deleted | ✅ | LS shows no AutoTest directory |
| 11 | RoomTypeDef moved to Base/Core | Moved | ✅ | `Base/Core/RoomTypeDef.cs` present |
| 12 | SpacePart moved to Base/Core | Moved | ✅ | `Base/Core/SpacePart.cs` namespace=PioneerFramework |
| 13 | Mars body + layer + settings | Deleted | ✅ | `CelestialBodies_SolarSystem.xml` has only Sun/Earth/Moon, with deletion comment |
| 14 | Remove GPU ThingDef from PFdebug.xml | Edited | ✅ | `1.6/Defs/Debug/PFdebug.xml` edited |
| 15 | SpaceEntity single-parted | Edited | ✅ | `SpaceEntity.cs` has no shipDesign/weapon cache/Morton/QueryRayHit (only trim-history comments) |
| 16 | CombatManager hit changed to single-part slab | Edited | ✅ | `CombatManager.cs:407-421` `entity.Parts[0]` + RaySlabIntersection |
| 17 | SpaceGameComp stripped Ship3D/Controller | Edited | ✅ | grep has no Ship3D/SpaceStationController/WeaponMount/Morton matches |
| 18 | PFView stripped design branch (box draw) | Edited | ✅ | `MainTabWindow_PFView.cs` only mentions trimming in comments |
| 19 | CompDebugShipSpawner kept station deployment only | Edited | ✅ | Only mentions trimming in comments |
| 20 | Window_CombatTest cleaned Morton visualization | Edited | ✅ | — |
| 21 | Tests synced (removed RuntimePlanetLayerDebugActions assertion) | Edited | ✅ | 5 ps1 scripts in place |
| 22 | Mod identity (About/csproj) renamed | Edited | ✅ | About.xml packageId + csproj AssemblyName = PioneerFrameworkLite |

**Conclusion**: M2 trimming claims match actual source 100%, with no residual code (only comments referencing trimming history).

### 9.3 Module Completeness Overview

| Module | Status | Key Evidence |
|--------|--------|--------------|
| Full orbital physics chain | ✅ Mostly complete | NBodyIntegrator/OrbitMath/ManeuverPlanner/OrbitTransferPlanner/RendezvousPlanner/Gooding all present |
| Group entity | ✅ Complete | SpaceEntityGroup in Base/Core |
| Lunar generation chain | ✅ Complete | WorldGenStep_MoonTiles + MoonSurfaceMapGeneration + WorldDrawLayer_MoonUngeneratedPlanetParts |
| Component layer (skeleton) | ✅ Complete | PartComponentData base + RoomComponentData + ShipStats + ComponentRegistry |
| Combat system | ✅ Mostly complete | CombatManager/ProjectileInstance/TargetingSystem/WeaponDef/WeaponInstance + CombatGrid (hit already single-parted) |
| Space stations + Pocket Map | ✅ Complete | SpaceMapGenerator + SpaceStationMapParent + MapArchiveManager |
| Single-part ships (SOS2 style) | ✅ Form complete | SpaceEntity.Parts single-part semantics + SpaceMapGenerator.CreateStationEntity |
| dV system (F1) | ⬜ Not implemented | SpaceEntity has MaxDeltaV/RemainingDeltaV/TryConsumeDeltaV, but no refuel/generation path |
| Map turret fire (F2) | ⬜ Not implemented | CombatManager lacks "map building → 3D projectile" bridge method |
| Hit → Map explosion (F3) | ⬜ Not implemented | No 3D→2D coordinate mapping + in-Map explosion spawning after CombatManager hit |
| Dynamic PlanetLayer | ✅ Infrastructure complete | RuntimePlanetLayerService present (for future DMS: New Frontier use) |
| PFView outline | ✅ Complete | ToonOutline/ 4 files + AssetBundles (linux/mac/win) |
| Toon Shader asset pipeline | ⚠️ Needs check | PF_Toon.shader exists, but whether it is packed into AssetBundle needs checking (archived MasterPlan marks TODO; logged to TODO.md M5-2) |

### 9.4 Milestone Status Confirmation

| Milestone | Lite Roadmap Claim | Audit Conclusion |
|-----------|--------------------|------------------|
| M1 | ✅ Completed | ✅ Consistent |
| M2 | ✅ Completed | ✅ Consistent (22 trim items verified, see §9.2) |
| M3 | 🔵 In Progress (compiles, in-game verification pending) | ✅ Consistent (5 test scripts present, no in-game verification log yet) |
| M4 | ⬜ Pending | ✅ Consistent (no dV refuel path / Map turret bridge / 3D→2D hit mapping in source, see §9.5) |
| M5 | ⬜ Pending | ✅ Consistent (Defs partially trimmed, release package not built) |

### 9.5 F1–F3 Gap Details

See [TODO.md](./TODO.md) §2. Summary:

- **F1 (dV system)**: `SpaceEntity` has `MaxDeltaV`/`RemainingDeltaV`/`TryConsumeDeltaV`/`RefillDeltaV` fields and methods, but no refuel/generation path (tests hardcode 1e7); `ConsumeGroupDeltaV` is ready (claimed); need in-Map refueling (propellant tank building / debug button) + verify maneuver consumption loop.
- **F2 (Map turret fire)**: `CombatManager` has no "Map turret Building → 3D projectile" bridge method; need new method (reusing `FireWeapon`'s groupId + targetPosition + spawnPosition semantics) + turret building Def definition.
- **F3 (hit → Map explosion)**: After `CombatManager.CheckSegmentGroupHit` hits (`hitEntryPoint`), there is no 3D→2D coordinate mapping + in-Map explosion spawn; need coordinate mapping into `part.linkedMapId`'s linked Map + spawn explosion there (visual + damage feedback).

> These three items form Lite's minimal launch gameplay loop: **orbit change (F1) → exchange fire (F2) → hit feedback (F3)**. All ⬜ Pending, logged in [TODO.md](./TODO.md).
>
> *(Note: The original file contains a Git merge conflict marker `=======` ... `>>>>>>> 932a33d` repeating the four 2026-08-12 changelog entries below; translated verbatim for fidelity.)*
>
> =======
| 2026-08-12 | **M4/F1 dV system landed** (core work since last push 4926b4a): ① Propellant tank `CompPropellantTank` (refuel/consume/destroy syncs mapComp propellant vector; multiple propellants coexist on one ship) + PropellantDefs + Buildings_PropellantTank.xml (commit 8353e17 "add propellant tank"); ② Thruster `CompThruster` (ve on engine, ṁ/propellant registration) + Buildings_Thrusters.xml; ③ `SpaceMapComp` propellant network `PropellantNetwork` (Σ(ve·ṁ)/Σṁ aggregation, Thrust=ve·ṁ, multi-network parallel) + AddPropellantMass/TryConsumePropellant/AddPropellantCapacity; ④ `SpaceEntity` `RemainingDeltaV/MaxDeltaV` converted to computed properties (Tsiolkovsky-derived, not persisted or deducted directly); deleted TryConsumeDeltaV/RefillDeltaV; ⑤ `BurnCalculator` multi-network estimation; ⑥ `ManeuverQueueWindow` top "current network" radio selector (inherited by new maneuvers) + per-item network tag/estimate; `currentNetwork` Scribe serialization; ⑦ Dual-engine test scenario (nuclear thermal–LH2 + ion–Xe independent network selection); ⑧ Time-scale policy decided: projectiles in flight 1/60x, active maneuver forces 1x, 8x retained unverified (for Full after Lite); dual burn speed logic (1x large step / 1/60x aligned to map ticks) |
| 2026-08-12 | **Burn presentation layer + summed-impulse architecture**: ① Tank delta sync — after burn deducts mapComp vector, tank buildings locally catch up each tick (visible fluid drop); discovered **`Thing.CompTick` is unreliable while a pocket map is hidden**, so delta sync moved to `SpaceGameComp` (`GameComponent`) driven every tick; ② Thruster `IsBurning` + PostDraw plume (propagated by `SpaceMapComp.SetThrustersBurning`); ③ **Summed-impulse pattern**: `SpaceEntityGroup.pendingImpulse` accumulator — burn/collision momentum exchange/explosion/manual ΔV accumulate order-independently and are applied & cleared together by `ApplyPendingImpulses` at the start of the physics step; parallel physics no longer writes `CurrentOrbit.velocity` directly (eliminates multi-impulse ordering dependency + parallel write hazard, paving the way for future weapon recoil impulse) |
| 2026-08-12 | **Tick baseline unification + circular orbit fix**: ① Unified `executeTick` to `physicsTick` baseline (`QueueManeuver`/test scenarios/`ManeuverQueueWindow` display), fixing "maneuver never expires" under Fast speed (physicsTick 8x offset vs TicksGame positive mismatch); ② Circular orbit velocity phase fix — `SpaceGameComp` circular orbit branch syncs analytical velocity, `ManeuverPlanner`/`OrbitTransferPlanner` use `GetCircularVelocityAtTick`; ③ Pe/Ap marker drift fix (`SpaceGroupVisualManager` circular branch switched to analytical velocity, eliminating spurious eccentricity); ④ Group info panel changed to fixed left screen sidebar |
| 2026-08-12 | **In-game automated test `BurnArchitectureTest`**: deploys nuclear thermal station → plans ΔV=30 maneuver → state machine auto-asserts (thruster IsBurning lifecycle / pendingImpulse cleared / remainingBurnDV zeroed / burn impulse reconciliation / tank delta sync on both burn and external-deduction paths) — **7/7 assertions green**; entry = Debug building Gizmo "Run Architecture Verification Test", stepped every tick by `SpaceGameComp`. Open TODO: station **building mass is not included in group mass** (`GetGroupMass` counts only entity Part + propellant; 3000kg thruster / 300kg tank excluded) |
> >>>>>>> 932a33d (F1 dV system + burn architecture adjustments: propellant network/thrusters/dV display/burn presentation/summed-impulse pattern/circular orbit fix/automated test)
