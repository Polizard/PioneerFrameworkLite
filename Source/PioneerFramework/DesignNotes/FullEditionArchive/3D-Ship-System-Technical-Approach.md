> [English Translation](#english-translation)

# 3D 飞船系统 — 技术思路概要

## 一句话目标

在 RimWorld (Unity) Mod 中实现一个 **Gizmo 触发的弹窗式 3D 飞船装配/查看系统**，玩家在 3D 空间中组装引擎、散热板、反应堆、舱室等部件，每个舱室部件永久对应一张 RW 2D 地图，双方实时双向同步（"扎小人"）。

---

## 设计简化（重要）

这些简化是整套方案可行的关键前提：

1. **永不损坏的框架** — 飞船有一个"骨架"框架，部件挂在上面。部件可以被打烂，但框架不毁，船不会四分五裂。无需处理级联解体。
2. **二阶段建造流程** — 玩家先在 3D 视口中自由摆放部件（无惩罚），满意后按下"生成框架"按钮，系统根据当前布局锁定框架质量。生成后框架锁死，部件损坏不影响。
3. **宽松的建造逻辑** — 不需要 KSP 式的节点匹配。**空间允许即可**，部件之间不重叠就放得下。
4. **形状** — 棱锥体、棱柱体、角球体、圆柱体、球体。（Unity 中球体本质上是高面数角球体，圆柱体是高面数棱柱体。）
5. **自由朝向** — 每个部件的旋转四元数任意指定，后果自负。

---

## 架构总览

```
┌────────────────────────────────────────────────────────┐
│                    RimWorld 主游戏 (2D)                   │
│                                                         │
│  正常游玩时：纯 2D，3D 零开销                            │
│                                                         │
│  点击 Gizmo ──→ 弹出一个 Window                          │
│                    └── 内部渲染 3D RenderTexture          │
│                        └── 3D Camera + Scene             │
│                                                         │
│  关闭窗口 → 3D Camera 禁用，零 GPU 开销                 │
└────────────────────────────────────────────────────────┘
          ↕ 双向数据同步 ("扎小人")
┌────────────────────────────────────────────────────────┐
│                    RW Map 系统 (2D)                      │
│   每个舱室部件 ↔ 一张独立 Map                            │
│   - 3D 部件受损 → Map 对应位置出现破损                   │
│   - Map 内被破坏 → 3D 部件状态同步                       │
│   - 多 Map 同时运行，无人的 Map 降频 Tick                │
└────────────────────────────────────────────────────────┘
```

---

## 技术可行性

| 需求 | 方案 | 可行性 |
|------|------|--------|
| 弹窗内 3D 渲染 | RW Window + GUI.DrawTexture(RenderTexture) | ✅ Unity 原生 |
| 3D Camera + Scene | 运行时 new GameObject + Camera + Light | ✅ 纯 C# API |
| 加载 3D 模型 | AssetBundle / Resources.Load / 程序化生成 | ✅ |
| 鼠标操作 3D 场景 | Camera.ScreenPointToRay + 轨道控制脚本 | ✅ |
| 仅在弹窗打开时渲染 | Camera.enabled / GameObject.SetActive 控制 | ✅ |
| 部件碰撞检测（空间允许） | OBB 重叠检测（自由朝向）/ AABB（规整朝向） | ✅ 简单 |
| 框架边界约束 | 部件 Bounds 与框架 Bounds 求交 | ✅ O(1) |
| 自由朝向存储 | 四元数 rotation | ✅ Unity 原生 |
| 双向损伤映射 | 部件 HP ↔ Map 对应位置 damage handler | ✅ |
| 多 Map 同时运行 | RW Map 已支持多实例，需降频优化 | ✅ |

**关键前提**：确认 RW 的 Unity 版本，避免使用新版不兼容的 API（RW 约在 Unity 2019-2021）。

---

## 核心数据结构

### 关于"框架"

框架**不存在于游戏世界中**——它不是玩家需要建造或定义的物体。框架的质量和外形**完全从部件布局派生**，由运行时实时计算得出。见下方「紧凑度 → 框架质量」章节。

### 部件定义

```
ShipPartDef (XML + C#):
  - mesh: "Parts/Engine_NuclearFusion.fbx"
  - shapeType: Prism | Pyramid | SphericalCorner | Cylinder | Sphere
  - bounds: (3, 2, 5)              # 轴对齐包围盒尺寸（基础尺寸，随旋转变化）
  - mass: 2.5                      # 部件自身质量
  - stats: [thrust, powerGen, heatDissipation, ...]

  - isRoomModule: true              # 是否是舱室
  - roomMapSize: (15, 15)           # 对应的 RW Map 尺寸
  - roomMapDef: "Map_EngineRoom"    # 地图模板
```

### 运行时实例

```
Ship3D (WorldObject):
  - parts: List<ShipPartInstance>   # 所有已装配的部件
  - roomMaps: Dict<PartID, Map>     # 舱室部件 → Map 的映射

ShipPartInstance:
  - def: ShipPartDef
  - position: (x, y, z)            # 相对于飞船原点的位置
  - rotation: (qx, qy, qz, qw)    # 四元数，任意朝向
  - hp: float                      # 当前耐久
  - roomMap: Map (if isRoomModule) # 对应的 RW 2D 地图
```

### 装配验证（空间允许检测）

```
bool CanPlace(Ship3D ship, ShipPartInstance newPart):
  // 1. 获取部件的 OBB（有向包围盒，由 bounds × rotation 计算）
  obb = ComputeOBB(newPart.bounds, newPart.position, newPart.rotation)

  // 2. 检查是否与已有部件重叠
  for each existingPart in ship.parts:
    if OBB_Overlap(obb, ComputeOBB(existingPart)):
      return false

  return true
```

--- 

## 紧凑度 → 框架质量

框架质量由部件布局实时计算，采用**转动惯量（跨度²）**的思想：

```
float ComputeFrameMass(List<ShipPartInstance> parts):
    // 1. 计算质心（所有部件位置的平均值）
    centroid = Σ(part.position) / parts.Count

    // 2. 每个部件对质量的贡献 = 距离质心距离² × 系数
    totalSpan = 0
    for each part in parts:
        distSq = (part.position - centroid).sqrMagnitude
        totalSpan += distSq

    // 3. 框架质量
     return totalSpan × frameMassCoefficient
 ```

 **效果**：
 - 部件紧密堆在一起 → 跨度²小 → 框架质量小 → 推重比高 ✓
 - 部件散开放 → 每个部件都离质心远 → 距离→平方增长 → 框架质量大 → 推重比低 ✗
 - O(n) 一次遍历，几行代码，几乎零开销

 **计算时机**：框架质量**仅在玩家主动按下"生成框架"按钮时计算一次**。在此之前是自由装配阶段，部件随意摆放无惩罚。计算后框架质量锁定，部件损坏不影响该数值。

---

## 关于形状的技术说明

在 Unity 中：

| 形状 | Mesh 生成方式 | 碰撞检测用 | 面数 |
|------|-------------|-----------|------|
| 棱锥体 | 自定义 Mesh（4-6 三角面） | OBB 近似 | 低 |
| 棱柱体 | 自定义 Mesh（三角/六角柱） | OBB 近似 | 中 |
| 角球体 | 程序化生成 1/8 球面 | OBB 近似 | 可控 |
| 圆柱体 | 内置 Cylinder（默认 48 段） | OBB 近似 | 中 |
| 球体 | 内置 Sphere（经线 20 段） | OBB 近似 | 中 |

**关键**：碰撞检测统一用 OBB 近似即可，细碎形状差异只体现在视觉 Mesh 上。这显著简化了「空间允许」的检测逻辑。

---

## 实现路线（建议 MVP）

### Phase 0：技术预研（1-2 天）
- 确认 RW 使用的 Unity 具体版本
- 验证 `new Camera + RenderTexture` 在 RW Mod 上下文中能否正常工作
- 验证 RW Window 中 GUI.DrawTexture 渲染 RenderTexture

### Phase 1：框架 + 一个方块（骨架验证）
- 定义一个 ShipFrameworkDef（10x6x8 的 Box）
- 在 3D 弹窗中显示这个框架的线框
- 在框架内放一个方块部件，验证「空间允许」检测
- 实现鼠标 Orbit 控制（旋转/平移/缩放）

### Phase 2：一个舱室部件 + 对应 Map（扎小人闭环）
- 一个部件标记 isRoomModule
- 放置时创建对应的 10x10 RW Map
- **双向同步**：3D 部件掉 HP → Map 出现破损；Map 内修复 → 3D 状态恢复

### Phase 3：多部件 + 多种形状
- 棱锥/棱柱/角球/圆柱/球体 的 Mesh 生成
- 任意朝向放置
- 部件列表 UI（选中、删除、查看属性）

### Phase 4：完整游戏集成
- 3D 太空战斗（远程命中 → 部件损伤）
- 接舷战（展开为 Map 内战斗）
- 多 Map 优化（无人 Map 降频）
- 存档/读档

---

## 不影响现有系统

- 3D 系统完全**独立**于现有 PW 的轨道规划、战斗结算、物资管理
- 现有代码（OrbitTransferPlanner 等）不需要改动
- 装配产生的数据可序列化为标准 RW savegame 的一部分

---

## 风险和注意事项

- **Unity 版本兼容**：必须先确认 RW 的 Unity 版本
- **3D 模型来源**：棱锥/棱柱/角球体需要程序化生成或 ProBuilder
- **多 Map 性能**：舱室数量多时需降频 Tick 机制
- **存档兼容**：3D 飞船数据需序列化到 RW 存档
- **UI/UX 一致性**：3D 弹窗需要融入 RimWorld 的视觉风格

---

## English Translation

# 3D Ship System — Technical Approach Overview

## One-Sentence Goal

Implement a **Gizmo-triggered popup 3D ship assembly/viewing system** in a RimWorld (Unity) mod, where players assemble engines, radiator panels, reactors, room modules, and other parts in 3D space, and each room module permanently maps to a RW 2D map with real-time bidirectional synchronization ("voodoo doll" / puppet sync).

---

## Design Simplifications (Important)

These simplifications are the key premise making the whole approach feasible:

1. **Indestructible frame** — The ship has a "skeleton" frame with parts mounted on it. Parts can be destroyed, but the frame never breaks, so the ship never falls apart. No need to handle cascading disintegration.
2. **Two-phase building workflow** — Players first freely place parts in the 3D viewport (no penalty); once satisfied, they press the "Generate Frame" button and the system locks the frame mass based on the current layout. After generation, the frame is locked and part damage does not affect it.
3. **Permissive building logic** — No KSP-style node matching required. **If space permits, it fits**—as long as parts do not overlap.
4. **Shapes** — Pyramid, prism, spherical corner, cylinder, sphere. (In Unity, a sphere is essentially a high-poly spherical corner, and a cylinder is a high-poly prism.)
5. **Free orientation** — Each part's rotation quaternion can be set arbitrarily, at the player's own risk.

---

## Architecture Overview

```
┌────────────────────────────────────────────────────────┐
│                    RimWorld 主游戏 (2D)                   │
│                                                         │
│  正常游玩时：纯 2D，3D 零开销                            │
│                                                         │
│  点击 Gizmo ──→ 弹出一个 Window                          │
│                    └── 内部渲染 3D RenderTexture          │
│                        └── 3D Camera + Scene             │
│                                                         │
│  关闭窗口 → 3D Camera 禁用，零 GPU 开销                 │
└────────────────────────────────────────────────────────┘
          ↕ 双向数据同步 ("扎小人")
┌────────────────────────────────────────────────────────┐
│                    RW Map 系统 (2D)                      │
│   每个舱室部件 ↔ 一张独立 Map                            │
│   - 3D 部件受损 → Map 对应位置出现破损                   │
│   - Map 内被破坏 → 3D 部件状态同步                       │
│   - 多 Map 同时运行，无人的 Map 降频 Tick                │
└────────────────────────────────────────────────────────┘
```

*(Diagram translation: Top box — RimWorld Main Game (2D): During normal play: pure 2D, zero 3D overhead; Click Gizmo → open a Window → internally render 3D RenderTexture → 3D Camera + Scene; Close window → 3D Camera disabled, zero GPU overhead. Vertical arrow — Bidirectional data sync ("voodoo doll"). Bottom box — RW Map System (2D): Each room module ↔ an independent Map; 3D part damaged → corresponding location on Map shows damage; Destroyed inside Map → 3D part state synced; Multiple Maps run simultaneously, unoccupied Maps tick at reduced frequency.)*

---

## Technical Feasibility

| Requirement | Approach | Feasibility |
|------|------|--------|
| 3D rendering inside popup | RW Window + `GUI.DrawTexture(RenderTexture)` | ✅ Unity native |
| 3D Camera + Scene | Runtime `new GameObject` + `Camera` + `Light` | ✅ Pure C# API |
| Loading 3D models | AssetBundle / `Resources.Load` / procedural generation | ✅ |
| Mouse manipulation of 3D scene | `Camera.ScreenPointToRay` + orbit control script | ✅ |
| Render only when popup is open | Controlled via `Camera.enabled` / `GameObject.SetActive` | ✅ |
| Part collision detection (space permits) | OBB overlap test (free orientation) / AABB (aligned orientation) | ✅ Simple |
| Frame boundary constraint | Intersection of part Bounds and frame Bounds | ✅ O(1) |
| Free orientation storage | Quaternion `rotation` | ✅ Unity native |
| Bidirectional damage mapping | Part HP ↔ corresponding Map position damage handler | ✅ |
| Multiple Maps running simultaneously | RW Map already supports multiple instances; needs down-ticking optimization | ✅ |

**Key Prerequisite**: Confirm RW's Unity version to avoid using incompatible newer APIs (RW is roughly on Unity 2019–2021).

---

## Core Data Structures

### About the "Frame"

The frame **does not exist in the game world**—it is not an object the player needs to build or define. The frame's mass and shape are **entirely derived from the part layout**, calculated at runtime. See the "Compactness → Frame Mass" section below.

### Part Definition

```
ShipPartDef (XML + C#):
  - mesh: "Parts/Engine_NuclearFusion.fbx"
  - shapeType: Prism | Pyramid | SphericalCorner | Cylinder | Sphere
  - bounds: (3, 2, 5)              # 轴对齐包围盒尺寸（基础尺寸，随旋转变化）
  - mass: 2.5                      # 部件自身质量
  - stats: [thrust, powerGen, heatDissipation, ...]

  - isRoomModule: true              # 是否是舱室
  - roomMapSize: (15, 15)           # 对应的 RW Map 尺寸
  - roomMapDef: "Map_EngineRoom"    # 地图模板
```

*(Field comments: `bounds` = axis-aligned bounding box dimensions (base size, varies with rotation); `mass` = part's own mass; `isRoomModule` = whether it is a room module; `roomMapSize` = corresponding RW Map size; `roomMapDef` = map template.)*

### Runtime Instances

```
Ship3D (WorldObject):
  - parts: List<ShipPartInstance>   # 所有已装配的部件
  - roomMaps: Dict<PartID, Map>     # 舱室部件 → Map 的映射

ShipPartInstance:
  - def: ShipPartDef
  - position: (x, y, z)            # 相对于飞船原点的位置
  - rotation: (qx, qy, qz, qw)    # 四元数，任意朝向
  - hp: float                      # 当前耐久
  - roomMap: Map (if isRoomModule) # 对应的 RW 2D 地图
```

*(Field comments: `parts` = all assembled parts; `roomMaps` = room module → Map mapping; `position` = position relative to ship origin; `rotation` = quaternion, arbitrary orientation; `hp` = current durability; `roomMap` = corresponding RW 2D map.)*

### Assembly Validation (Space-Permits Check)

```
bool CanPlace(Ship3D ship, ShipPartInstance newPart):
  // 1. 获取部件的 OBB（有向包围盒，由 bounds × rotation 计算）
  obb = ComputeOBB(newPart.bounds, newPart.position, newPart.rotation)

  // 2. 检查是否与已有部件重叠
  for each existingPart in ship.parts:
    if OBB_Overlap(obb, ComputeOBB(existingPart)):
      return false

  return true
```

---

## Compactness → Frame Mass

Frame mass is computed in real time from the part layout using the idea of **moment of inertia (span²)**:

```
float ComputeFrameMass(List<ShipPartInstance> parts):
    // 1. 计算质心（所有部件位置的平均值）
    centroid = Σ(part.position) / parts.Count

    // 2. 每个部件对质量的贡献 = 距离质心距离² × 系数
    totalSpan = 0
    for each part in parts:
        distSq = (part.position - centroid).sqrMagnitude
        totalSpan += distSq

    // 3. 框架质量
     return totalSpan × frameMassCoefficient
```

**Effect**:
- Parts packed tightly together → small span² → small frame mass → high thrust-to-weight ratio ✓
- Parts spread out → every part is far from centroid → distance² grows quadratically → large frame mass → low thrust-to-weight ratio ✗
- Single O(n) pass, a few lines of code, practically zero overhead

**Calculation Timing**: Frame mass is **computed only once when the player actively presses the "Generate Frame" button**. Prior to that is the free assembly phase where parts can be placed freely with no penalty. Once computed, the frame mass is locked and part damage does not affect this value.

---

## Technical Notes on Shapes

In Unity:

| Shape | Mesh Generation | Collision Detection | Poly Count |
|------|-------------|-----------|------|
| Pyramid | Custom Mesh (4–6 triangles) | OBB approximation | Low |
| Prism | Custom Mesh (triangular/hexagonal prism) | OBB approximation | Medium |
| Spherical Corner | Procedurally generated 1/8 sphere | OBB approximation | Controllable |
| Cylinder | Built-in Cylinder (default 48 segments) | OBB approximation | Medium |
| Sphere | Built-in Sphere (20 meridian segments) | OBB approximation | Medium |

**Key**: Uniformly use OBB approximation for collision detection; fine shape differences only appear in the visual Mesh. This significantly simplifies the "space permits" check logic.

---

## Implementation Roadmap (Suggested MVP)

### Phase 0: Technical Spike (1–2 days)
- Confirm the exact Unity version used by RW
- Verify whether `new Camera + RenderTexture` works properly in RW Mod context
- Verify `GUI.DrawTexture` rendering a `RenderTexture` inside an RW Window

### Phase 1: Frame + One Cube (Skeleton Validation)
- Define a `ShipFrameworkDef` (10x6x8 Box)
- Display the wireframe of this frame in the 3D popup
- Place one cube part inside the frame and verify the "space permits" check
- Implement mouse Orbit controls (rotate/pan/zoom)

### Phase 2: One Room Module + Corresponding Map ("Voodoo Doll" Closed Loop)
- Mark one part as `isRoomModule`
- Create the corresponding 10x10 RW Map when placed
- **Bidirectional sync**: 3D part loses HP → Map shows damage; repaired in Map → 3D state restored

### Phase 3: Multiple Parts + Multiple Shapes
- Mesh generation for pyramid/prism/spherical corner/cylinder/sphere
- Placement with arbitrary orientation
- Part list UI (select, delete, inspect stats)

### Phase 4: Full Game Integration
- 3D space combat (ranged hits → part damage)
- Boarding actions (expand into combat inside the Map)
- Multi-Map optimization (down-tick unoccupied Maps)
- Save/load

---

## No Impact on Existing Systems

- The 3D system is completely **independent** of PW's existing orbit planning, combat resolution, and resource management
- Existing code (`OrbitTransferPlanner`, etc.) does not need modification
- Data produced by assembly can be serialized as part of a standard RW savegame

---

## Risks and Caveats

- **Unity version compatibility**: Must confirm RW's Unity version first
- **3D model sources**: Pyramid/prism/spherical corner require procedural generation or ProBuilder
- **Multi-Map performance**: Needs down-ticking mechanism when there are many room modules
- **Save compatibility**: 3D ship data needs to be serialized into RW saves
- **UI/UX consistency**: The 3D popup needs to blend into RimWorld's visual style
