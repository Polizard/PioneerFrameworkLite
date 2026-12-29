> [English Translation](#english-translation)

# 太空战斗系统 — 设计思路

## 一句话目标

在现有 3D 太空战视图和飞船装配系统之上，实现一套**弹丸命中 → 部件损伤 → 结构失效**的战斗闭环，玩家可操控飞船与敌舰交火，远程炮击摧毁对方部件，必要时展开接舷战进入 Map 内战斗。

---

## 架构立场：无边界战斗（世界连续模拟）

**定义**：战斗不是"切入的实例/战场"，而是世界连续模拟的一部分。没有 StartBattle/EndBattle 生命周期、没有战场边界、没有"战斗场景"。

**排除的方案**：CoDE 式领域展开（作战区域实例）、Starsector/Nebulous 式战斗场景切换。

**依据**：RimWorld 本体哲学——袭击不是"进入战斗"，而是敌人在地图上走过来开打，战斗与生存、建造、外交共享同一世界状态。本项目把这一哲学扩展到太空层。

**推论**：

1. **战斗网格是常驻子系统**：`CombatGrid` 是持久 `GameComponent`，随世界存在，不随任何一场战斗创建/销毁。
2. **交战是涌现的**：敌对 Group 进入武器射程即产生交战（engagement），由常驻系统检测与结算；不区分"哪场战斗"，也没有"生成一波敌人"的刷怪器。
3. **战斗结束不留战场**：残骸留在世界里（残骸打捞、物流约束自然成立）。
4. **精度分层**：世界处处有战斗可能，但全精度模拟的成本不允许处处全精度 → 三层模拟 tier（见「未来方向：无边界战斗的三层模拟 tier」章节）。
5. **实体表示统一**：`SpaceEntityGroup` 是唯一实体表示，战斗状态（weapons/combatState）挂在 Group 上，而非独立的"战斗"对象。

---

## 架构总览

```
┌──────────────────────────────────────────────────────────────────┐
│                       SpaceGameComp (Tick)                        │
│                                                                   │
│  ┌──────────┐   ┌────────────┐   ┌──────────────┐               │
│  │ 轨道物理  │   │ 战斗管理器  │   │ AI 决策器     │               │
│  │ (已有)    │   │ (新增)      │   │ (新增)        │               │
│  └────┬─────┘   └─────┬──────┘   └──────┬───────┘               │
│       │               │                  │                        │
│       ▼               ▼                  ▼                        │
│  ┌─────────────────────────────────────────────────────┐         │
│  │               SpaceEntityGroup                      │         │
│  │  - 已有: 轨道、dV、机动规划                           │         │
│  │  + 新增: weapons[], shields[], combatState           │         │
│  └─────────────────────┬───────────────────────────────┘         │
│                        │                                          │
│                        ▼                                          │
│  ┌─────────────────────────────────────────────────────┐         │
│  │               Ship3D (飞船装配数据)                   │         │
│  │  parts[] 每个 ShipPartInstance.hp 实时同步            │         │
│  └─────────────────────────────────────────────────────┘         │
└──────────────────────────────────────────────────────────────────┘
          ↕ 每 tick 同步
┌──────────────────────────────────────────────────────────────────┐
│                  Window_SpaceBattleView3D                         │
│  展示: 飞船、天体、弹丸轨迹、命中特效、部件状态                    │
└──────────────────────────────────────────────────────────────────┘
```

### 数据流向

```
每 Tick（战斗管理器更新）:
  1. AI 决策 → 目标选择、开火指令
  2. 武器冷却计时 →
     冷却完毕 → 发射弹丸（生成 ProjectileInstance）
  3. 弹丸推进 → 每 tick 更新位置
  4. 碰撞检测 → 弹丸 OBB 与目标部件 OBB 求交
  5. 命中 → 扣除部件 hp → 触发特效 → 销毁弹丸
  6. 部件 hp ≤ 0 → 部件移除 / 功能失效
  7. 视图同步 → Window_SpaceBattleView3D 更新场景
```

---

## 核心新增数据结构

### 武器定义

```
WeaponDef (XML + C#):
  # 基础信息
  - defName: "PF_Weapon_LaserCannon"
  - label: "激光炮"
  - description: "快速射击的定向能武器，精度高但单发伤害低。"

  # 武器类型（四选一）
  - weaponType: Ray                            # Projectile | Ray | Missile | Drone

  # 通用属性
  - damagePerShot: 15                          # 单发伤害
  - armorPenetration: 5                        # 穿甲值（穿透层数）
  - fireRate: 0.5                              # 射速（发/秒）
  - maxRange: 5000                             # 最大射程（Unity 单位）
  - minRange: 50                               # 最小射程

  # 精度
  - accuracyRadius: 2.0                        # 散布圆半径（米）
  - accuracyFalloff: 0.001                     # 散布随距离增长系数

  # 冷却
  - cooldownTicks: 60                          # 射击后冷却 tick
  - overheatThreshold: 10                      # 过热阈值（连续射击次数）
  - overheatCooldownTicks: 300                 # 过热后强制冷却 tick

  # 安装
  - mountSize: (2, 1, 2)                       # 安装尺寸
  - mountShape: Cube                           # 安装形状
  - turret: true                               # 是否炮塔
  - turretRotationSpeed: 30                    # 炮塔旋转速度（度/秒）
  - trackingArc: 120                           # 跟踪角度（度），360 = 全向

  # ── 射弹专属 ──
  - projectileSpeed: 800                       # 弹丸速率（Unity 单位/秒）
  - projectileMass: 0.5                        # 弹丸质量（未来太空垃圾用）
  - affectedByGravity: true                     # 是否受引力影响弹道
  - projectileLifetime: 30                     # 最大飞行时间（秒），超时自毁

  # ── 射线专属 ──
  - referenceDistance: 100                     # 伤害参考距离（米）
  - inverseSquareFalloff: true                 # 是否启用平方反比衰减
  - rayMaxLength: 3000                         # 射线最大长度（Unity 单位）
  - beamVisualColor: (1, 0.3, 0.1)            # 光束颜色

  # ── 导弹/无人机专属 ──
  - missileCount: 1                            # 每次发射的弹群数量
  - missileSpeed: 300                          # 导弹初速度（Unity 单位/秒）
  - terminalSpeed: 800                         # 终末阶段最大速度
  - missileFuel: 60                            # 燃料上限（秒）
  - engageDistance: 50                         # 进入终末阶段的接舷战距离（米）
  - requiresDirectPath: false                  # 是否需要直飞路径（false = 可绕过遮挡）

  # ── 无人机专属 ──
  - isWeaponized: true                         # 无人机是否携带武器
  - droneWeaponDef: "PF_Weapon_DroneGun"       # 无人机自带武器（射弹/射线）
  - weaponsEngageRange: 20                    # 武器激活的距离阈值
```

### 导弹/无人机 Group（扩展现有 SpaceEntityGroup）

```
MissileGroupData（通过 SpaceEntityGroup.CustomData["MissileData"] 挂载）:
  - Phase: EnRoute | Terminal | Impacted
  - ParentGroupId: int                         # 发射方 Group ID
  - TargetGroupId: int                        # 目标 Group ID
  - MissileCount: int                         # 剩余导弹数量
  - FuelRemaining: float                      # 剩余燃料
  - LaunchPosition: Vector3                    # 发射位置（用于轨迹计算）
  - InterceptPoint: Vector3                    # 预测拦截点
  # 以下为无人机专属
  - weapons: List<WeaponInstance>             # 自有武器列表
  - weaponsEngageRange: float                 # 武器激活距离
  - IsWeaponsActive: bool                     # 武器是否已激活
  - IsWeaponized: bool                        # 是否携带武器（区分导弹/无人机）
```
```

### 弹丸运行时实例（射弹专属）

```
ProjectileInstance（运行时数据，不序列化存档）:
  - sourceGroupId: int         # 发射方 Group ID（用于统计/特效归属，不用于友军识别）
  - weaponDef: WeaponDef       # 发射的武器定义
  - position: Vector3          # 当前世界坐标（Unity 单位）
  - velocity: Vector3          # 当前速度向量（受引力影响）
  - remainingLife: float       # 剩余飞行时间（秒），超时自动销毁
  - damage: float              # 命中伤害（无差别）
  - armorPenetration: float    # 穿甲值（穿透层数）
  - affectedByGravity: bool    # 是否继续受引力影响
  - flybyDistance: float        # 最近一次飞越任意 Group 的距离（太空垃圾判定用）
  - trailEffect: bool          # 是否显示拖尾特效
  - currentGravitySources: List<int> # 当前受引力影响的天体 ID 列表（优化用）

**设计决策：射弹飞行使用欧拉积分（显式一阶）**

```
每 tick（游戏世界 1 秒）:
  acceleration = CalculateGravity(projectile.position)  # 当前位置的引力加速度
  projectile.velocity += acceleration × TickDelta       # 更新速度
  projectile.position += projectile.velocity × TickDelta # 更新位置
```

**时间步长设定**：
  - TickDelta = **1 秒**（游戏世界时间）
  - 炮弹速度 = **800 m/s**
  - 每 tick 飞行距离 = **800 m**
  - 线段检测是**必须的**（点检测会漏检，隧道效应严重）

为什么用欧拉积分而不是高阶方法：
  1. **简单快速**：每 tick 只需一次引力计算 + 两次向量乘加，无额外存储
  2. **步长足够小**：TickDelta = 1s，对于秒级飞行时间的炮弹可接受
  3. **误差不敏感**：命中判定用线段检测，位置误差不影响碰撞结果
  4. **与轨道系统一致**：SpaceEntityGroup 的轨道更新也使用类似积分方式
  5. **无需预测**：射弹只做实时飞行，不需要像轨道规划那样做长期预测

对比：
  - 欧拉积分：1 次加速度计算/tick，误差 O(Δt²)
  - 三阶泰勒：3 次加速度计算/tick，误差 O(Δt⁴)
  - 对于 1s 步长，三阶泰勒精度提升显著，但计算成本也提升 3 倍
  - 结论：欧拉积分足够简单，命中判定不依赖精确位置，无需高阶方法
```

**设计决策**：射弹**无敌我识别**，命中任何 Group 的部件都会造成伤害。这意味着：
- 友军在射弹路径上会被误伤
- 战斗中需要注意阵型和距离，避免"友军伤害"
- 简化了碰撞检测逻辑（无需判断目标阵营）

### 飞船战斗状态

```
ShipCombatState（挂载到 SpaceEntityGroup）:
  - weapons: List<WeaponInstance>    # 武器实例列表
  - shields: List<ShieldInstance>    # 护盾实例（预留）
  - combatMode: CombatMode           # Idle / Defensive / Aggressive / Evasive
  - currentTargetGroupId: int        # 当前目标 Group ID
  - targetAcquiredTick: int          # 锁定目标时的 tick
  - isWeaponReady: bool              # 是否有武器就绪
  - threatLevel: float               # 威胁评估值（0~1）

WeaponInstance:
  - def: WeaponDef
  - mountPartIndex: int              # 安装在哪个部件上
  - cooldownRemaining: int           # 剩余冷却 tick
  - overheatCounter: int             # 当前连续射击计数
  - isOverheated: bool               # 是否过热
  - turretRotation: Quaternion       # 炮塔当前朝向
  - targetRotation: Quaternion       # 炮塔目标朝向（跟踪用）
  - isFiring: bool                   # 是否正在射击
  - ammo: int                        # 弹药（实弹武器用，能量武器 = -1 无限）
```

---

## 战斗流程

### 1. 交战触发

```
进入交战距离（例如 ≤ maxRange 的 120%）→ 战斗管理器标记交战状态
  ├─ AI 模式：自动选择目标、开火
  └─ 玩家模式：通过 Gizmo 选择目标、手动/自动开火
```

### 2. 目标选择

```
FindTarget(SpaceEntityGroup attacker):
  1. 遍历 SpaceGameComp 中所有敌方 Group
  2. 筛选条件：
     - 敌方 faction
     - 距离 ≤ maxRange × 1.2
     - 在武器跟踪弧线内（如炮塔有 trackingArc 限制）
  3. 评分排序：
     - 距离近 + 分
     - 体积大（部件多）+ 分
     - 残血（hp 比例低）+ 分
     - 威胁大（有武器已锁定自己）+ 分
  4. 返回最高分目标 GroupId
```

### 3. 开火（按武器类型分发）

```
FireWeapon(attacker, target):
  1. 遍历 attacker 所有 WeaponInstance
  2. 对每个冷却完毕、未过热的武器，按 weaponType 分发：

  【射弹】
    a. 计算目标提前量（考虑相对速度）
    b. 加入精度散布（accuracyRadius + distance × accuracyFalloff）
    c. 生成 ProjectileInstance
    d. 设置冷却、增加 overheatCounter

  【射线】
    a. 计算射线方向 + 散布
    b. 执行射线逐层穿透判定（见射线章节）
    c. 显示光束视觉
    d. 设置冷却

  【导弹/无人机】
    a. 计算拦截弹道（预测目标位置 + 导弹初速度）
    b. 生成新的 MissileGroup / DroneGroup
    c. MissileGroup 初始轨道指向拦截点
    d. 将 MissileGroup 加入 SpaceGameComp
    e. 设置冷却

  3. 若 overheatCounter ≥ overheatThreshold → 进入过热状态
```

### 4. 射弹飞行（每 tick 更新，欧拉积分）

```
时间步长：TickDelta = 1 秒（游戏世界）
炮弹速度：800 m/s → 每 tick 飞 800 m

UpdateProjectiles():
  for each projectile in activeProjectiles:
    1. if projectile.affectedByGravity:
         acceleration = CalculateGravityAt(projectile.position)
         projectile.velocity += acceleration × TickDelta（1秒）
    2. prevPosition = projectile.position
       projectile.position += projectile.velocity × TickDelta（1秒）
    3. 更新 flybyDistance（最近一次飞越任意 Group 的距离）
    4. projectile.remainingLife -= TickDelta（1秒）
    5. if remainingLife ≤ 0 → 销毁（miss）
    6. 射弹碰撞检测（用 prevPosition → position 的线段，防止穿透）

CalculateGravityAt(position):
  // 复用 NBodyIntegrator 的引力计算
  totalAcceleration = Vector3.zero
  for each celestialBody in activeGravitySources:
    direction = celestialBody.position - position
    distance = direction.magnitude
    gravity = G × celestialBody.mass / (distance × distance)
    totalAcceleration += direction.normalized × gravity
  return totalAcceleration
```

**线段检测必要性**：
  - 每 tick 飞 800 m，部件尺寸约 10-50 m
  - 点检测会漏检（隧道效应）
  - 必须用 **SegmentHitsOBB(prevPosition → position)** 检测

### 5. 命中判定（按武器类型）

**射弹：点/线段 vs OBB**

```
HitDetection(projectile):
  1. 获取 targetGroup 对应的 Ship3D 数据
  2. 遍历所有 ShipPartInstance：
     a. 计算部件的 OBB（bounds × rotation + position）
     b. 检测弹丸运动线段与 OBB 求交
     c. 若命中多个部件 → 取弹丸进入方向的第一个（入口部件）
  3. 若命中 → ApplyDamage(part, projectile) → 销毁弹丸
  4. 若未命中 → 记录 miss（用于太空垃圾判定）
```

**射线：收集所有被穿过的部件（逐层穿透）**

```
RayHitDetection(weapon, sourcePos, direction, maxRange):
  1. 收集射线路径上的所有部件（按距离近 → 远排序）
  2. 穿透力 = weapon.armorPenetration
  3. for each part in sortedParts:
       a. damageAtRange = damage / (distance / referenceDistance)²
       b. ApplyDamage(part, damageAtRange, "Ray")
       c. 穿透力 -= part.armorValue
       d. 若穿透力 ≤ 0 → 停止传递
  4. 返回最远命中点（用于视觉）
```

**导弹/无人机：终末阶段碰撞**

```
UpdateMissileGroups():
  for each missileGroup in missileGroups:
    1. 获取 targetGroup 的当前坐标
    2. if distance_to_target < engageDistance:
         → 切换 Phase = Terminal
         → 向目标当前位置直线加速
    3. for each targetPart in targetShip.parts:
         if missile_position within part.OBB:
           → ApplyDamage(part, missileImpactDamage)
           → 导弹销毁，MissileCount--
           → 若 MissileCount == 0 → 移除 MissileGroup
    4. if fuel_remaining ≤ 0 && Phase != Impacted:
         → 导弹自毁
    5. 若 missileGroup 是无人机且 Phase == Terminal:
         → 每 tick 执行自有武器开火判定（同射弹/射线）
```

### 6. 伤害应用（简化版：直接摧毁）

```
MVP 阶段设计决策：
  - 命中部件 → 直接摧毁（无 HP 计算、无装甲减免）
  - 简化实现：命中即 part.isActive = false

ApplyDamage(ShipPartInstance part):
  1. part.isActive = false  // 直接摧毁
  2. 从 Ship3D.parts 移除/禁用
  3. 若部件是 isRoomModule → 对应的 Map 标记为"受损"状态
  4. 更新框架质量（质量中心变化）
  5. 触发摧毁特效（爆炸粒子、碎片）

后续扩展（可选）：
  - 部件 HP 系统
  - 装甲减免公式：effectiveDamage = damage × (1 - armor / penetration)
  - 穿甲值递减
  - 护盾拦截
```

### 7. 战斗结束

```
当一方所有部件被摧毁 / 所有武器失效 / 跳转离开战场 → 战斗结束
  - 胜利方：保留战场残骸（可选回收）
  - 失败方：飞船残骸变为静态物体，可对接打捞
```

---

## 碰撞检测细节

### 射弹：线段 vs OBB

弹丸在每 tick 内飞行一段距离，用**线段与 OBB 求交**检测，防止高速穿透（速度 > 部件尺寸 / tick 时长时，点检测会穿透）。

```
bool SegmentHitsOBB(Vector3 p0, Vector3 p1, ShipPartInstance part):
  // 1. 将线段端点转换到部件局部坐标系
  Matrix4x4 worldToLocal = Matrix4x4.TRS(part.position, part.rotation, part.def.bounds).inverse
  Vector3 a = worldToLocal.MultiplyPoint(p0)   // 线段起点
  Vector3 b = worldToLocal.MultiplyPoint(p1)   // 线段终点

  // 2. 转换为相对线段 d = b - a，起点 a
  // 3. 标准 Slab 算法：检测 AABB([-0.5,0.5]³) 与线段求交
  // 4. 若有交点，返回命中，记录命中位置（用于特效）
```

#### 部件级碰撞检测优化（五层过滤）

针对每 tick 飞 800m 的高速射弹，部件级检测采用多层优化：

**第一层：包围球预判（淘汰 80%）**

```csharp
// ShipPartInstance 预计算字段（部件创建时计算一次）
public float boundingRadius;  // 包围球半径 = max(size.x, size.y, size.z) * 0.866f
public Vector3 worldCenter;   // 世界坐标中心

// 线段-球检测（极快，约 10 次浮点运算）
bool SegmentHitsSphere(Vector3 p0, Vector3 p1, Vector3 center, float radius)
{
    Vector3 lineDir = p1 - p0;
    Vector3 toCenter = center - p0;

    float t = Mathf.Clamp01(Vector3.Dot(toCenter, lineDir) / lineDir.sqrMagnitude);
    Vector3 closest = p0 + lineDir * t;

    float distSqr = (closest - center).sqrMagnitude;
    return distSqr <= radius * radius;
}
```

**第二层：方向预过滤（淘汰 20-30%）**

```csharp
// ShipPartInstance 预计算字段
public Vector3 forward;  // 部件朝向（引擎朝后、武器朝前）

// 快速过滤：射弹从后方飞来，引擎不太可能命中
bool CanHitPart(Vector3 projectileDir, ShipPartInstance part)
{
    float dot = Vector3.Dot(projectileDir, -part.forward);
    if (dot < -0.5f)  // 夹角 > 120°
        return false;
    return true;
}
```

**第三层：距离预排序（命中后跳过 50%）**

```csharp
// Ship3D 创建时排序一次（按 boundingRadius 降序）
partsSorted = parts.OrderByDescending(p => p.boundingRadius).ToArray();

// 检测顺序：先大部件后小部件
foreach (var part in partsSorted)
{
    if (SegmentHitsSphere(proj.prevPosition, proj.position, part.worldCenter, part.boundingRadius))
    {
        if (SegmentHitsOBB(proj.prevPosition, proj.position, part.obb))
        {
            ApplyDamage(part);
            return;  // 命中后快速退出
        }
    }
}
```

**第四层：Slab 算法优化**

```csharp
bool SegmentHitsOBB_Optimized(Vector3 p0, Vector3 p1, OBB obb)
{
    Vector3 localP0 = obb.WorldToLocal(p0);
    Vector3 localP1 = obb.WorldToLocal(p1);
    Vector3 dir = localP1 - localP0;

    float tMin = 0, tMax = 1;

    // X 轴 Slab（优化：预计算逆矩阵，避免重复乘法）
    float invDirX = 1.0f / dir.x;
    float t1 = (-obb.halfSize.x - localP0.x) * invDirX;
    float t2 = (obb.halfSize.x - localP0.x) * invDirX;
    if (t1 > t2) Swap(ref t1, ref t2);
    tMin = Math.Max(tMin, t1);
    tMax = Math.Min(tMax, t2);
    if (tMin > tMax) return false;

    // Y 轴 Slab（同样逻辑，提前退出）
    float invDirY = 1.0f / dir.y;
    t1 = (-obb.halfSize.y - localP0.y) * invDirY;
    t2 = (obb.halfSize.y - localP0.y) * invDirY;
    if (t1 > t2) Swap(ref t1, ref t2);
    tMin = Math.Max(tMin, t1);
    tMax = Math.Min(tMax, t2);
    if (tMin > tMax) return false;

    // Z 轴 Slab（同样逻辑）
    float invDirZ = 1.0f / dir.z;
    t1 = (-obb.halfSize.z - localP0.z) * invDirZ;
    t2 = (obb.halfSize.z - localP0.z) * invDirZ;
    if (t1 > t2) Swap(ref t1, ref t2);
    tMin = Math.Max(tMin, t1);
    tMax = Math.Min(tMax, t2);
    if (tMin > tMax) return false;

    return true;
}
```

**第五层：缓存友好布局**

```csharp
// Ship3D 结构：部件数据连续排列
public class Ship3D
{
    // 连续内存，CPU 缓存预取友好
    public ShipPartInstance[] parts;  // ~30 个部件，~10 KB

    // 预计算数据（避免每 tick 重算）
    public AABB cachedAABB;
    public ShipPartInstance[] partsSortedByRadius;
}

// 遍历时：parts[i] 在内存中是连续的
// CPU 缓存预取下一个部件的数据
for (int i = 0; i < ship.parts.Length; i++)
{
    var part = ship.parts[i];  // part 数据已在缓存中
    // ...
}
```

**优化效果汇总**

| 优化层 | 减少检测比例 | 成本 |
|--------|------------|------|
| 包围球预判 | 80% | 极低（预计算字段） |
| 方向预过滤 | 20-30% | 极低（预计算字段） |
| 距离预排序 | 命中后跳过 50% | 极低（排序一次） |
| Slab 算法优化 | 10-20% | 中等（代码优化） |
| 缓存友好布局 | 10-20% | 低（结构设计） |

**综合效果**：部件级 OBB 检测减少 **90% 以上**。

### Unity 物理引擎 vs 纯 C# 数学：性能对比与策略

项目已验证 Unity 3D Physics 模块可用（`Window_Physics3DTest`），但直接使用 `Physics.Raycast` 或创建大量 `Rigidbody`/`Collider` 未必是最优解。以下是详细分析：

#### 方案一：纯 C# 数学计算（当前设计）

```
优点:
  - 零 GC 分配（避免频繁创建 GameObject/Collider）
  - 完全可控（自定义碰撞检测逻辑）
  - 不依赖 Unity 物理层（不受 Layer/碰撞矩阵限制）
  - 精度可控（OBB 线段求交完全精确）

缺点:
  - O(n×m) 时间复杂度（需手动剪枝）
  - 无法利用 GPU 加速
  - 需自行实现空间哈希等优化
```

#### 方案二：Unity Physics.Raycast（每枚射弹发射射线）

```
优点:
  - Unity 内部有空间分区（Broad Phase），自动剪枝
  - 可利用 GPU 加速（若启用）
  - 代码简洁

缺点:
  - 每次 Raycast 都有函数调用开销
  - 大量射弹时（100+），Raycast 调用本身成为瓶颈
  - 创建 Collider 有 GC 开销
  - Layer 和碰撞矩阵配置复杂
  - 精度不如自定义 OBB 检测
```

#### 方案三：Unity Physics.SphereCast（模拟弹丸体积）

```
优点:
  - 可模拟弹丸体积（非质点）
  - 避免高速穿透（球体移动更稳定）
  - 同样受益于空间分区

缺点:
  - 比 Raycast 更慢（球体求交计算量更大）
  - 无法精确检测部件级命中（只能检测到最近的 Collider）
```

#### 方案四：Unity Rigidbody + Collider（完全物理化）

```
优点:
  - 利用 PhysX 的完整物理模拟
  - 自动处理碰撞响应、反弹等
  - 可利用 GPU 物理加速

缺点:
  - 创建/销毁 Rigidbody 的巨大 GC 开销
  - 射弹数量受限（通常 < 100）
  - 无法精确控制命中判定（PhysX 有容差）
  - 重力影响难以与自定义引力系统融合
  - 性能取决于物理设置（Solver Iteration Count 等）
```

#### 方案五：混合策略（推荐）

```
核心思路：用 Unity Physics 做粗筛，用纯 C# 做细粒度检测

流程:
  1. 为每艘飞船创建一个大型 MeshCollider（Group 级别）
  2. 使用 Physics.SphereCastAll / Physics.OverlapSphere 做粗筛
     → 获取可能命中的飞船列表
  3. 对命中的飞船，用纯 C# OBB 线段求交做部件级精确检测
     → 确定具体命中哪个部件

性能对比:
  - 粗筛阶段：Unity Physics 自动空间分区，O(n×k)，k 很小
  - 细筛阶段：仅对候选飞船做精确检测，部件数有限
  - 总体复杂度：O(n) 粗筛 + O(k×m) 细筛，远低于 O(n×m)

实现细节:
  - Group 级 MeshCollider：合并所有部件的 Mesh 为一个
  - Layer 设置：飞船设为同一 Layer，射弹射线只检测该 Layer
  - 碰撞矩阵：只启用飞船层与射弹层的碰撞
  - GC 优化：复用 RaycastHit 数组，避免每次分配

伪代码:
  void UpdateProjectiles_Hybrid():
    for each projectile in activeProjectiles:
      // 阶段 1: Unity Physics 粗筛
      RaycastHit[] hits = Physics.SphereCastAll(
          projectile.position,
          projectile.radius,
          projectile.velocity.normalized,
          projectile.speed * TickDelta,
          LayerMask.GetMask("Ships")
      );

      // 阶段 2: 纯 C# 细粒度检测
      foreach (hit in hits):
        GroupId = GetGroupIdFromCollider(hit.collider)
        Ship3D ship = GetShip3D(GroupId)
        foreach (part in ship.parts):
          if SegmentHitsOBB(projectile.posLast, projectile.posNow, part):
            ApplyDamage(part, projectile)
            break
```

#### 方案六：Compute Shader（GPU 并行计算）

```
终极优化方案，但实现复杂度高

优点:
  - 数千枚射弹并行处理
  - 完全释放 CPU
  - 理论上每秒可处理百万级射弹

缺点:
  - 实现复杂（需编写 Compute Shader）
  - 数据传输开销（CPU ↔ GPU）
  - 需要将部件数据上传到 GPU
  - 结果回读有延迟（可能需要双缓冲）
  - RimWorld 环境下 Compute Shader 支持不确定

适用场景:
  - 大规模太空战役（1000+ 射弹）
  - 弹幕武器、导弹饱和攻击
  - 作为后期性能优化选项
```

#### 性能对比表

| 方案 | 单 tick 检测量 | GC 开销 | 实现难度 | 适用场景 |
|------|--------------|---------|---------|---------|
| 纯 C# | O(n×m) | 低 | 中 | 小规模战斗 |
| Raycast | O(n×k) | 中 | 低 | 中等规模 |
| Rigidbody | O(1)（物理引擎处理） | 高 | 低 | 小规模 |
| 混合策略 | O(n) + O(k×m) | 低 | 中 | 全规模 |
| Compute Shader | 并行 | 中 | 高 | 大规模 |

#### 推荐策略

```
MVP 阶段（Phase 1-2）:
  → 使用纯 C# OBB 检测 + 手动空间哈希剪枝
  → 实现简单，满足 2-4 艘船、10-50 枚射弹的需求
  → 无需修改 Unity 物理设置

中期优化（Phase 3）:
  → 引入混合策略（Unity Physics 粗筛 + 纯 C# 细筛）
  → 创建 Group 级 MeshCollider
  → 使用 Physics.SphereCastAll 做粗筛
  → 性能提升 5-10 倍

后期优化（Phase 4+）:
  → 根据实际性能数据决定是否引入 Compute Shader
  → 仅在大规模战斗（> 500 枚射弹）时启用
```

### CPU 开销专项优化

针对 CPU 性能的核心关切，以下是具体的开销估算和优化策略：

#### CPU 开销估算（基准）

```
假设：现代 CPU（3 GHz），每个 OBB 线段求交约 100 次浮点运算

场景 1：小规模战斗（2 艘船，10 枚射弹，每艘 30 部件）
  - 每 tick 检测量：10 × 60 = 600 次 OBB 检测
  - 每 tick 浮点运算：600 × 100 = 60,000 次
  - CPU 耗时：≈ 20 微秒（60,000 / 3,000,000,000）
  - 占比：< 0.1%（60 fps 下每帧约 16.7 毫秒）

场景 2：中等规模（4 艘船，50 枚射弹，每艘 30 部件）
  - 每 tick 检测量：50 × 120 = 6,000 次
  - CPU 耗时：≈ 200 微秒
  - 占比：≈ 1.2%

场景 3：大规模（4 艘船，200 枚射弹，每艘 30 部件）
  - 每 tick 检测量：200 × 120 = 24,000 次
  - CPU 耗时：≈ 800 微秒
  - 占比：≈ 4.8%

场景 4：射弹雨（4 艘船，500 枚射弹，每艘 30 部件）
  - 每 tick 检测量：500 × 120 = 60,000 次
  - CPU 耗时：≈ 2,000 微秒 = 2 毫秒
  - 占比：≈ 12%

结论：
  - 小规模战斗：CPU 压力可忽略
  - 中等规模：CPU 占比 < 5%，可接受
  - 大规模/射弹雨：需要优化
```

#### 优化策略 1：时间分片（Time Slicing）

```
核心思路：将检测工作分摊到多个 tick

实现:
  1. 将 activeProjectiles 分成 N 个批次（如 N=4）
  2. 每 tick 只处理一个批次
  3. 剩余批次延后到后续 tick

效果:
  - 射弹雨（500 枚）分摊到 4 个 tick：
    → 每 tick 检测量：125 × 120 = 15,000 次
    → CPU 耗时：≈ 500 微秒
    → 占比：≈ 3%（从 12% 降至 3%）

缺点:
  - 弹丸命中响应延迟 N 个 tick
  - 需要权衡延迟和 CPU 负载
  - 推荐 N=2~4（延迟 1~2 帧，玩家几乎无感知）
```

#### 优化策略 2：GPU 加速可行性（暂时不考虑）

```
核心思路：借道 Unity 让 GPU 算些东西

设计决策：
  - MVP 阶段：不用 GPU，先验证 CPU 方案能否满足需求
  - 如果瓶颈出现：先试 Job System + Burst（CPU 并行）
  - 如果还不够：再试 Compute Shader（需评估 RimWorld 框架兼容性）

可行性分析:
  1. Compute Shader（难度高）
     - RimWorld 使用的 Unity 版本可能不支持 Compute Shader
     - 需要评估框架兼容性
     - 数据传输开销（CPU → GPU → CPU）可能抵消加速收益
     - 适用场景：数万射弹的极端场景

  2. Unity Job System + Burst Compiler（难度中）
     - CPU 并行（不是 GPU），但比 Compute Shader 更容易集成
     - 自动利用多核，编译为高度优化的机器码
     - 不需要数据传输（都在 CPU 内存）
     - 适用场景：数千射弹的中等场景

  3. Physics.SphereCastAll（难度低）
     - Unity Physics 可能自动 GPU 加速（取决于版本）
     - 最简单，只需调用 Unity API
     - 适用场景：中等规模，快速验证

限制:
  - RimWorld 主线程限制：伤害应用必须在主线程
  - 碰撞检测可以 GPU/并行，命中结果需收集后回到主线程

串行依赖分析（GPU 不值得的核心理由）:

  碰撞检测流程存在严格串行依赖，GPU 无法有效处理：

  依赖点 1：命中后部件状态变化
    射弹 A 检测 → 命中部件 X → ApplyDamage → 部件 X.isDestroyed = true
    射弹 B 检测 → 检查部件 X → 发现已摧毁 → 跳过检测

    GPU 并行问题：
      - 射弹 A 和 B 同时检测部件 X
      - 两者都报告"命中部件 X"
      - CPU 应用伤害时，部件 X 被重复摧毁（或第二次命中无效）
      - GPU 无法知道射弹 A 已经摧毁了部件 X

  依赖点 2：射弹命中后销毁
    射弹 A 检测 → 命中部件 → 射弹 A 销毁 → 从 activeProjectiles 移除
    下一个射弹检测 → 射弹 A 已不在列表中

    GPU 并行问题：
      - 500 枚射弹同时检测 → 可能多枚射弹都命中同一部件
      - CPU 应用伤害时，多枚射弹都报告命中
      - 实际上只应该有一枚射弹命中（命中后部件可能被摧毁）

  依赖点 3：穿透传递（射线武器）
    射线命中逻辑：
      射线检测 → 命中部件 X → ApplyDamage → 穿甲值 -= 部件 X.armor
      → 检测下一个部件 Y → 穿甲值可能不够 → 跳过部件 Y

    GPU 并行问题：
      - 射线同时检测所有部件 → 报告命中部件 X, Y, Z
      - CPU 无法正确计算穿透传递（穿甲值递减是严格串行逻辑）

  结论：
    - GPU 无法处理串行依赖（核心间无法通信）
    - 即使勉强并行，CPU 后处理成本更高
    - 总耗时反而增加（GPU 传输开销 + CPU 串行处理）
    - 纯 CPU 串行处理更快更简单

伪代码（Job System 示例，供参考）:
  struct CollisionCheckJob : IJobParallelFor {
    [ReadOnly] public NativeArray<ProjectileData> projectiles;
    [ReadOnly] public NativeArray<ShipPartData> parts;
    public NativeArray<HitResult> results;  // 输出

    public void Execute(int index) {
      var proj = projectiles[index];
      // 检测逻辑...
      results[index] = hitResult;
    }
  }

  // 主线程收集结果后应用伤害
  job.Schedule(projectileCount, 64).Complete();
  foreach (var hit in results)
    ApplyDamage(hit);  // 主线程应用
```

#### 优化策略 3：LOD 碰撞检测（Level of Detail）

```
核心思路：根据距离动态调整碰撞检测精度

实现:
  1. 远距战斗（> 2 km）：使用 Group 级 AABB 检测（不检测部件）
     → 命中即造成随机部件伤害
  2. 中距战斗（500 m ~ 2 km）：检测关键部件（武器、引擎、核心）
     → 减少部件遍历数量
  3. 近距战斗（< 500 m）：检测所有部件（完整 OBB）

效果:
  - 远距战斗：检测量减少 80%（仅 Group 级）
  - 中距战斗：检测量减少 50%（仅关键部件）
  - 近距战斗：完整检测（但距离近，射弹数量少）

伪代码:
  void UpdateProjectiles_LOD():
    foreach (projectile in activeProjectiles):
      distance = Distance(projectile, targetGroup)
      if distance > 2000:
        // 远距：Group 级检测
        if SegmentHitsAABB(projectile, targetGroup.aabb):
          ApplyRandomDamage(targetGroup)
      elif distance > 500:
        // 中距：关键部件检测
        foreach (part in targetGroup.keyParts):
          if SegmentHitsOBB(projectile, part):
            ApplyDamage(part, projectile)
      else:
        // 近距：全部件检测
        foreach (part in targetGroup.parts):
          if SegmentHitsOBB(projectile, part):
            ApplyDamage(part, projectile)
```

#### 优化策略 4：Early Out（尽早退出）

```
核心思路：在检测过程中尽早发现无命中，提前退出

实现:
  1. 距离过滤：Sphere-Sphere 距离检测（O(1)），距离太远直接跳过
  2. 方向过滤：射弹方向与目标方向夹角过大，直接跳过
  3. 速度过滤：射弹速度方向与目标方向相反，直接跳过
  4. AABB 先判：部件 AABB 不相交，直接跳过 OBB 检测
  5. Slab 算法 Early Out：线段与任一 Slab 不相交，立即返回 false

效果:
  - 多数射弹在距离过滤阶段就被跳过（约 70%）
  - 剩余射弹在 AABB 阶段被跳过（约 20%）
  - 仅 10% 的射弹需要做完整 OBB 检测

伪代码:
  bool SegmentHitsOBB_EarlyOut(p0, p1, part):
    // Early Out 1: 距离过滤
    if Distance(p0, part.position) > maxRange:
      return false
    
    // Early Out 2: 方向过滤
    direction = (p1 - p0).normalized
    toTarget = (part.position - p0).normalized
    if Dot(direction, toTarget) < 0:
      return false  // 射弹背向目标
    
    // Early Out 3: AABB 先判
    if !SegmentHitsAABB(p0, p1, part.aabb):
      return false
    
    // 完整 OBB 检测（仅 10% 会走到这里）
    return SegmentHitsOBB(p0, p1, part)
```

#### 优化策略 5：对象池（Object Pooling）

```
核心思路：避免频繁创建/销毁射弹对象，减少 GC

设计决策：
  - 池大小：4096（约 16 KB 内存，固定数组）
  - 池满策略：随机删除一个活跃射弹（O(1)，无动态扩容）
  - 优点：实现简单，复杂度低，零 GC
  - 缺点：可能销毁"不该销毁的射弹"（概率极低，4096 > 实际需求）

伪代码:
  class ProjectilePool:
    private ProjectileInstance[] pool;       // 固定大小数组
    private int activeCount;                 // 当前活跃数量
    private const int MAX_SIZE = 4096;
    
    public ProjectilePool() {
      pool = new ProjectileInstance[MAX_SIZE];
      for (int i = 0; i < MAX_SIZE; i++)
        pool[i] = new ProjectileInstance();
      activeCount = 0;
    }
    
    public ProjectileInstance Get() {
      // 查找空闲槽位（O(n)，但 n 很小）
      for (int i = 0; i < MAX_SIZE; i++) {
        if (!pool[i].isActive) {
          pool[i].Reset();
          pool[i].isActive = true;
          activeCount++;
          return pool[i];
        }
      }
      
      // 池满：随机删除一个活跃射弹（O(1)）
      int randomIndex = Random.Range(0, MAX_SIZE);
      pool[randomIndex].isActive = false;  // 销毁旧射弹
      pool[randomIndex].Reset();
      pool[randomIndex].isActive = true;
      return pool[randomIndex];
    }
    
    public void Release(ProjectileInstance proj) {
      proj.isActive = false;
      activeCount--;
    }
    
    public void ReleaseAll() {
      for (int i = 0; i < MAX_SIZE; i++)
        pool[i].isActive = false;
      activeCount = 0;
    }

效果:
  - 零 GC 分配（射弹创建/销毁）
  - 固定内存（无动态扩容）
  - 满池时 O(1) 随机删除（无需复杂策略）
```

#### 综合 CPU 优化效果

```
优化策略组合效果（射弹雨场景：500 枚射弹）:

无优化:
  - CPU 耗时：~2000 微秒（12%）

启用空间哈希粗筛:
  - CPU 耗时：~600 微秒（3.6%）
  - 提升：3.3x

+ 时间分片（N=4）:
  - CPU 耗时：~150 微秒（0.9%）
  - 提升：13.3x

+ Early Out:
  - CPU 耗时：~45 微秒（0.27%）
  - 提升：44x

+ GPU 加速（假设可行）:
  - CPU 耗时：~15 微秒（0.09%）
  - 提升：133x
  - 注意：实际效果取决于框架兼容性和数据传输开销

结论：通过组合优化，500 枚射弹的 CPU 占比可从 12% 降至 < 0.1%
```

#### 多线程优化对比：轨道动力学 vs 战斗系统

```
核心问题：轨道动力学天生可并行，战斗系统存在串行依赖

对比分析：

| 系统 | 并行性 | 串行依赖 | 计算量 | 单线程耗时 | 多线程提升 |
|------|--------|---------|--------|-----------|-----------|
| 轨道动力学 | 高（天生可并行） | 无（飞船间独立） | 高（1000 次） | ~500 μs | ~4x |
| 战斗系统 | 中（碰撞检测可并行） | 高（伤害应用串行） | 低（2500 次） | ~100 μs | ~1.7x |

轨道动力学多线程方案（优先实现）：

  方案 A：引力计算并行（Job System + Burst）

    数据结构（NativeArray，零 GC）:
      public struct BodyData {
        public Vector3 position;
        public float GM;  // 引力常数 × 质量
      }

      public struct ShipData {
        public Vector3 position;
        public Vector3 velocity;
        public int id;
      }

    Job 定义:
      [BurstCompile]
      public struct GravityCalculationJob : IJobParallelFor {
        [ReadOnly] public NativeArray<BodyData> bodies;
        [ReadOnly] public NativeArray<ShipData> ships;
        public NativeArray<Vector3> accelerations;  // 输出

        public void Execute(int shipIndex) {
          var ship = ships[shipIndex];
          Vector3 totalAcc = Vector3.zero;

          foreach (var body in bodies) {
            Vector3 direction = body.position - ship.position;
            float distance = direction.magnitude;
            float gravity = body.GM / (distance * distance);
            totalAcc += direction.normalized * gravity;
          }

          accelerations[shipIndex] = totalAcc;
        }
      }

    性能预估:
      - 100 飞船 × 10 天体 = 1000 次引力计算
      - 单线程：约 500 μs
      - 4 线程并行：约 125 μs（理论 4x，实际接近）
      - 无串行依赖 → 提升接近理论值

  方案 B：三阶泰勒积分多步并行

    流程:
      Job 1: 计算所有飞船当前位置的加速度（acc1）
      Job 2: 更新到中间位置，计算 acc2
      Job 3: 更新到预测位置，计算 acc3
      Job 4: 综合三次加速度，更新最终位置和速度

    性能预估:
      - 三次引力计算 × 100 飞船 = 3000 次
      - 单线程：约 1500 μs
      - 4 线程并行：约 400 μs（三步 Job）
      - 提升：约 3.75x

战斗系统多线程方案（暂不值得）：

  可并行部分：碰撞检测（只读操作）
    - 线程 1-4 各检测 125 射弹
    - 输入：射弹位置、部件位置（只读）
    - 输出：命中结果列表（每个线程写不同索引）

  必须串行部分：伤害应用（状态更新）
    - ApplyDamage：部件.isDestroyed = true（写入）
    - 射弹销毁：射弹.isActive = false（写入）
    - RimWorld 主线程限制：所有状态修改必须在主线程

  性能预估:
    - 碰撞检测并行：80 μs → 25 μs（4 线程）
    - 伤害应用串行：20 μs（不变）
    - 数据准备/清理：10 μs（新增）
    - Job 调度开销：5 μs（新增）
    - 总耗时：60 μs（vs 单线程 100 μs）
    - 提升仅 1.7x，不值得增加复杂度

综合决策:
  - 轨道动力学：优先实现多线程（4x 提升，收益 375 μs）
  - 战斗系统：暂不实现多线程（当前已优化到位，100 μs足够快）
  - 战斗子 Grid：已完成（30x 提升）

总性能提升预估:
  轨道动力学多线程：从 500 μs → 125 μs（节省 375 μs）
  战斗子 Grid：从 2000 μs → 100 μs（已完成）
  战斗系统多线程：从 100 μs → 60 μs（暂不实现）
  总节省：约 375 μs/ tick（占每帧约 2.3%）
```

#### CPU 优化优先级

```
推荐实现顺序（性价比从高到低）:

1. Early Out（距离过滤 + AABB 先判）
   → 实现简单，立即减少 90% 的无效检测
   → 性价比最高

2. 战斗子 Grid（位图 + 数组）
   → 将 O(n×m) 降至 O(n×k)
   → 30x 提升（已完成）

3. 对象池
   → 零 GC 分配
   → 实现简单

4. 轨道动力学多线程（Job System + Burst）
   → 4x 提升，收益 375 μs
   → 天生可并行，无串行依赖
   → 优先实现

5. 战斗系统多线程
   → 1.7x 提升，收益仅 40 μs
   → 串行依赖限制，暂不值得

6. LOD 碰撞检测
   → 根据距离动态调整精度
   → 需维护关键部件列表

7. GPU 加速（Job System / Compute Shader）
   → 串行依赖 + 传输开销导致不值得
   → MVP 阶段不考虑
```

### 射弹雨优化（大规模射弹的性能策略）

当战斗中存在大量射弹（速射炮、弹幕武器），直接做 n 射弹 × m 部件的全量检测会导致 O(n×m) 计算量爆炸。采用以下分层优化方案（基于位图 + 数组的战斗子 Grid）：

```
第一层：位图 + 数组粗筛（10km 格子存 Group）

  核心数据结构:
    - cells: CellData[]（固定大小三维数组，零GC）
    - occupancy: ulong[]（位图标记哪些格子有船）
    - activeShipCells: HashSet<(int,int,int)>（仅记录有船的格子，通常 5-20 个）
  
  坐标转换（与战略 Grid 对齐）:
    - 战略 Grid: 1000 km
    - 战斗子 Grid: 10 km
    - 对齐: 1000 / 10 = 100（整数倍）
    - 转换: cellIndex = (int)posKm（直接截断，无除法）
  
  内存估算（200km³ 战场）:
    - 20×20×20 = 8000 格
    - 数组: 8000 × 8 字节 ≈ 64 KB
    - 位图: 8000 bits ≈ 125 bytes
  
  流程:
    1. 战斗开始时创建战斗子 Grid，将所有参战 Group 放入对应格子
    2. 维护 activeShipCells（仅包含有船的格子，数量极少）
    3. 每枚射弹只遍历 activeShipCells（5-20 个），而非扫 27 个格子
    4. 整数比较：射弹格子与船格子是否在 3×3×3 范围内（3 次整数比较）

第二层：activeShipCells 剪枝（仅遍历有船的格子）

  关键洞察：船的数量远少于格子数量
  - 5 条船 → 最多占用 5 个格子（船的跨度 < 10km）
  - 500 枚射弹 × 5 个格子 = 2500 次整数比较
  - 对比方案（扫 27 个格子）：500 × 27 = 13500 次字典查找
  - 提升：约 5 倍

第三层：Early Out（距离 + 方向过滤）

  对每个候选 Group，在做几何检测前快速淘汰：
  1. 距离过滤：(ship.position - proj.position).sqrMagnitude > maxRangeSqr → 跳过
  2. 方向过滤：Dot(proj.direction, ship.position - proj.position) < 0 → 跳过
  
  成本：约 6-12 次浮点运算
  跳过比例：约 50-70%（距离太远或射弹飞向反方向）

第四层：Group 级 AABB 先判

  对每个候选 Group，先做 Group 级别的 AABB 检测：
  1. 计算 Group 的整体 AABB（所有部件合并的包围盒）
  2. 射弹线段与 Group AABB 求交 → 无交则跳过该 Group 所有部件
  3. 若有交，再遍历该 Group 的部件做细粒度 OBB 检测
  
  成本：约 30 次浮点运算（Slab 算法）
  跳过比例：约 20-30%

第五层：部件级 OBB 检测（精确命中判定）

  对命中的 Group，逐个检测其部件：
  1. 射弹线段与部件 OBB 求交
  2. 命中 → ApplyDamage → 销毁射弹
  
  成本：约 100 次浮点运算
  命中比例：约 5-10%（每枚射弹命中一个部件）

综合效果（500 枚射弹 vs 5 条船）:
  - 无优化：500 × 5 × 30 = 75,000 次检测
  - 第一层：500 × 5 = 2,500 次整数比较
  - 第三层：约 1,000 次距离检测
  - 第四层：约 700 次 AABB 检测
  - 第五层：约 50-100 次 OBB 检测
  - 最终 CPU 耗时：约 50-100 μs（占 0.3-0.6% 帧时间）

性能提升：
  - 正常战斗（10-20 枚射弹）：几乎无开销变化
  - 射弹雨（100+ 枚射弹）：性能提升 50-100 倍
  - 空间稀疏时（多数射弹在空区域）：性能提升 100+ 倍
```

### 极端优化方法（真正硬核的性能策略）

当射弹数量达到 **数千枚**（如大规模舰队战、弹幕武器饱和攻击），上述分层优化仍可能不够。以下是一些**以牺牲精度/功能为代价**的极端优化方法，按激进程度排序：

```
第六层：时间压缩（牺牲精度换性能）

  将多个 tick 的射弹运动合并为一次检测：
  1. 累积 N 个 tick 的射弹位置变化（N = 2~4）
  2. 用一条更长的线段做一次碰撞检测
  3. 代价：可能跳过中间的部件（高速穿透风险增加）
  4. 适用场景：远距离射弹（飞行时间长，精度要求低）

  效果：检测次数减少 N 倍，精度下降（可能漏检小部件）

第七层：距离 LOD（远处射弹降级处理）

  根据射弹与最近 Group 的距离动态调整检测精度：
  - 距离 < 500 m：完整 OBB 检测（最高精度）
  - 距离 500~2000 m：简化为 Group 级 AABB 检测（命中即随机选一个部件受伤）
  - 距离 > 2000 m：完全跳过碰撞检测（视为"可能命中，概率判定"）

  概率命中判定（距离 > 2000 m）:
    hitProbability = exp(-distance / 500) × weaponAccuracy
    if Random() < hitProbability:
      随机选择目标 Group 的一个部件造成伤害
      生成命中特效（延迟渲染）

  效果：远距离射弹开销从 O(n×m) 降为 O(n)，视觉上几乎无差别

第八层：空间投影（降维打击）

  将 3D 碰撞检测降为 2D：
  1. 选择一个投影平面（如 XY 平面，或垂直于战场主轴的平面）
  2. 将所有射弹和部件投影到该平面
  3. 在 2D 平面上做碰撞检测（AABB 或 Circle-Circle）
  4. 对 2D 命中的候选对，再做 3D 验证

  优化点：2D 检测比 3D 快约 3-5 倍
  代价：可能误判（投影重叠但实际不相交），需要 3D 回检

  进阶：使用轴对齐投影，选择最能区分实体的轴（如战斗主轴）

第九层：蒙特卡洛采样（概率替代精确）

  当射弹数量极大（> 1000），用概率模拟替代精确检测：
  1. 将战场划分为网格，统计每个网格内的射弹密度和部件面积
  2. 每个网格的命中概率 = 射弹密度 × 部件面积 × 武器精度
  3. 根据概率生成命中事件，随机选择部件
  4. 完全跳过逐枚射弹的几何检测

  适用场景：弹幕武器、防空火力网（不需要精确命中哪一枚）
  代价：完全失去命中位置的精确控制，视觉上需要模拟弹丸轨迹

  效果：O(n+m) 复杂度，与射弹数量几乎无关

第十层：GPU 并行化（终极武器）

  将碰撞检测卸载到 GPU：
  1. 将射弹位置、速度、目标数据上传到 GPU 显存
  2. 将部件 OBB 数据上传到 GPU 显存
  3. 使用 Compute Shader 并行执行碰撞检测
  4. 每帧只上传变化的数据（增量更新）
  5. GPU 返回命中结果列表，CPU 处理伤害应用和特效

  优势：
    - 单帧可处理数万枚射弹的碰撞检测
    - 释放 CPU 资源用于其他逻辑
  劣势：
    - 实现复杂（需要学习 GPU 编程）
    - 数据传输开销（CPU ↔ GPU）
    - RimWorld 引擎对 Compute Shader 的支持有限

  可行性：Unity 支持 Compute Shader，理论上可行，但需要评估与 RimWorld 框架的兼容性

第十一层：量子隧道（玄学优化）

  开玩笑的，不存在这个方法。
```

**极端优化的适用场景与代价**

| 优化方法 | 适用场景 | 性能提升 | 精度损失 | 实现难度 |
|---------|---------|---------|---------|---------|
| 时间压缩 | 远距离射弹 | 2-4x | 中等 | 低 |
| 距离 LOD | 大规模战斗 | 10-50x | 低（远处） | 中 |
| 空间投影 | 扁平战场 | 3-5x | 低 | 中 |
| 蒙特卡洛采样 | 弹幕武器 | 100+x | 高 | 高 |
| GPU 并行化 | 数万射弹 | 100+x | 无 | 极高 |

**推荐的极端优化组合**

```
大规模战斗（1000+ 射弹）:

  第一层：空间哈希粗筛（过滤 90% 射弹）
  第二层：距离 LOD（远距离射弹降级）
  第三层：时间压缩（合并多个 tick 的检测）
  第四层：蒙特卡洛采样（弹幕武器用概率模拟）

  效果：
    - CPU 开销降低 50-100 倍
    - 视觉上几乎无差别
    - 实现复杂度中等

  不推荐：
    - GPU 并行化（实现成本太高，收益不确定）
    - 空间投影（精度损失较大，实现复杂度不低）
```

**性能监控与自适应切换**

```
在 CombatManager 中添加性能监控：

PerformanceMonitor:
  - projectileCount: int              # 当前活跃射弹数
  - detectionTimePerTick: float       # 碰撞检测耗时（毫秒）
  - averageHitsPerTick: float         # 平均每 tick 命中数

自适应优化策略:
  if projectileCount < 100:
    仅使用基础优化（距离过滤 + Group AABB）
  elif projectileCount < 500:
    启用空间哈希粗筛 + 距离 LOD
  elif projectileCount < 2000:
    启用时间压缩（N=2）+ 蒙特卡洛采样
  else:
    启用时间压缩（N=4）+ 蒙特卡洛采样 + 降低渲染帧率

触发条件：
  - 检测耗时 > 16ms（60fps 帧时间）→ 自动提升优化等级
  - 检测耗时 < 5ms → 自动降低优化等级（恢复精度）
```

## 战斗子 Grid 系统：当前实现与历史方案

> ⚠️ **实现状态（2026-08-05 对齐）**：本节以下保留的「为什么需要战斗子 Grid / 为什么选择 10km 格子 / 实现方案 / 详细实现」是早期方案（BattleSpatialGrid：固定数组 + 位图 + StartBattle/EndBattle 生命周期），**已被实际实现 `CombatGrid.cs` 取代**。请以「实际实现」为准，旧方案仅作性能分析过程的参考。

### 实际实现：CombatGrid.cs（现行方案）

> 代码：[CombatGrid.cs](../SpatialIndexing/CombatGrid.cs)（持久 `GameComponent`，与"无边界战斗"立场一致）

| 项 | 旧方案（已废弃） | 现行实现（CombatGrid.cs） |
|----|------------------|---------------------------|
| 生命周期 | StartBattle/EndBattle 随战斗创建销毁 | 持久 `GameComponent`，随世界存在 |
| 网格组织 | 固定三维数组 + 位图 + activeShipCells | `Dictionary<int frameId, SystemGrid>` → `Dictionary<(cx,cy,cz), FineCell>`，无边界按需创建 |
| 细格大小 | 10 km | 20,000 m（20 km） |
| 参考系 | 无 | `GetFrameId` 统一根行星/恒星参考系（绕卫星的船与绕行星的船进同一网格） |
| 船注册 | 单格 | 世界 AABB 覆盖格多格注册（`CoverBox` 闭区间 6-int，O(1) 比较），位置变更差集增删 |
| 射弹检索 | 弹丸扫 3×3×3 邻格 | 射弹入格 + 跨格时 Slab 方法沿路径走格（最多 3 步，防高速穿格） |
| 碰撞对 | 每弹遍历邻格 | `EnumerateShipPairs` 遍历船覆盖格（与空格数解耦），`pairScratch` 去重 |
| 空格回收 | 无 | `DrainEmptyCells`：快路径每 2 tick 队首 20% 斩杀 + 慢路径每 600 tick 全量兜底；`queuedEmpties` 去重防膨胀 |
| 引力计算 | 每弹每 tick 全量 | 按 physicsTick 缓存引力源列表 |

**设计要点**：

- **无边界**：格子按需创建、空格 TTL（600 tick）后回收，`CellCount` 反映实际占用，不随世界尺寸膨胀。
- **完备性保证**：两船重叠必共享至少一个覆盖格（AABB 覆盖格注册保证）；射弹跨格走 Slab，高速不穿格。
- **多格覆盖**：普通船最多覆盖 2×2×2=8 格，巨型船更多；位置变更时仅差集增删覆盖格。

### 为什么需要战斗子 Grid

```
战略 Grid（1000 km 粒度） vs 战斗子 Grid（10 km 粒度）

场景：两艘飞船在相距 200 km 的距离上交战，各有 30 个部件，战场区域约 200 km³

战略 Grid:
  - 整个战场在同一个单元格内（200km < 1000km）
  - GetNearby 返回所有部件（无剪枝）
  - 射弹碰撞检测：n 射弹 × 60 部件（全量）

战斗子 Grid（10 km 粒度）:
  - 战场被划分为约 8000 个单元格（20 × 20 × 20）
  - 每个单元格平均只有 0.0075 个 Group
  - 射弹碰撞检测：n 射弹 × activeShipCells（通常 5-20 个 Group）
```

**核心价值**：当战斗涉及大量射弹（100+），战斗子 Grid 能将 O(n×m) 降为 O(n×k)，其中 k 是 activeShipCells 的数量（远小于 m）。

### 为什么选择 10 km 格子

```
关键决策理由：

1. 内存可控（200km³ 战场）:
   - 20×20×20 = 8000 格
   - 数组: 8000 × 8 字节 ≈ 64 KB
   - 位图: 8000 bits ≈ 125 bytes

2. 与战略 Grid 对齐:
   - 战略 Grid: 1000 km
   - 1000 / 10 = 100（整数倍）
   - 坐标转换: cellIndex = (int)posKm（直接截断，无除法）

3. 27格覆盖合理:
   - 27格 = 3×3×3 = 30 km 覆盖范围
   - 炮弹速度 800 m/s → 每 tick 飞 800 m → **12.5 tick 才跨格一次**
   - 30 km 覆盖远大于炮弹每 tick 飞行距离，无漏检风险

4. 存 Group 而非部件:
   - 战斗子 Grid 存储的是 Group（方盒子）而非部件
   - 粗筛后进入 Group 级 AABB 检测，命中后才进入部件级 OBB 检测
   - 避免在 Grid 层面处理大量部件

5. 1km 格子不可行:
   - 200km 战场需要 8,000,000 格
   - 数组约 64 MB（不可接受）

6. 50km 格子太粗:
   - 27格覆盖 150 km，剪枝效果差
   - 每个格子可能包含多个 Group
```

### 战斗子 Grid 的实现方案

**数据结构设计（位图 + 数组方案）**

```
BattleSpatialGrid:
  - cellSize: 10 km（固定）
  - cells: CellData[]（固定大小三维数组，零GC）
  - occupancy: ulong[]（位图标记哪些格子有船，快速剪枝）
  - activeShipCells: HashSet<(int,int,int)>（记录有船的格子，仅 5-20 个）

CellData:
  - ships: SpaceEntityGroup[]（预分配 4 个槽位）
  - count: byte（当前实际数量）

ProjectileInstance（新增字段）:
  - cellIndex: int（缓存当前所在格子索引，避免每 tick 重算）
```

**坐标转换（与战略 Grid 对齐）**

```
战略 Grid: 1000 km
战斗子 Grid: 10 km

对齐: 1000 / 10 = 100（整数倍）

坐标转换（以 km 为单位）:
  cx = (int)position.x    // 直接截断，无除法
  cy = (int)position.y
  cz = (int)position.z

一维索引计算（预计算步长）:
  const int Y_STRIDE = 200  // 200 格/轴（-100km ~ +100km）
  const int X_STRIDE = 200 * 200
  index = (cx + 100) * X_STRIDE + (cy + 100) * Y_STRIDE + (cz + 100)
```

**碰撞检测流程**

```
UpdateProjectiles():
  for each projectile in activeProjectiles:
    1. 获取 projectile 缓存的 cellIndex（整数，无需每 tick 重算）
    2. 遍历 activeShipCells（仅 5-20 个，远小于扫 27 个格子）:
         a. 整数比较：射弹格子与船格子是否在 3×3×3 范围内（3 次整数比较）
         b. 距离过滤：(ship.position - proj.position).sqrMagnitude > maxRangeSqr → 跳过
         c. 方向过滤：Dot(proj.direction, ship.position - proj.position) < 0 → 跳过
         d. Group 级 AABB 检测（Slab 算法，约 30 次浮点运算）
         e. 命中 → 进入部件级 OBB 检测 → ApplyDamage → 销毁弹丸
    3. 更新 projectile 位置，检查是否跨格:
         a. 新 cellIndex = ToCellIndex(newPos)
         b. 若跨格 → 更新缓存（约 12.5 tick 才发生一次）
```

**战斗子 Grid 生命周期**

```
1. CombatManager.StartBattle() → 创建战斗子 Grid
   - 确定战场范围（所有参战 Group 的包围盒扩展 100km）
   - 创建 cells 数组（8000 格，约 64 KB）
   - 将所有参战 Group 放入对应格子
   - 初始化 activeShipCells

2. 每 tick 更新：
   a. 更新所有 Group 在战斗子 Grid 中的位置（船移动慢，每 5-10 tick 更新一次即可）
   b. 碰撞检测（上述流程）

3. CombatManager.EndBattle() → 销毁战斗子 Grid，释放内存
```

**战斗子 Grid 创建条件（满足任一）**

```
1. 战场内射弹数量 > 50
2. 参与战斗的 Group 数量 > 4
3. 战场面积 > 5 km²（通过所有 Group 的包围盒计算）
```

**性能对比**

| 场景 | 无战斗子 Grid | 有战斗子 Grid（10km） | 提升 |
|------|--------------|---------------------|------|
| 2 艘船，10 枚射弹 | ~1200 次检测/tick | ~50 次检测/tick | 24x |
| 4 艘船，50 枚射弹 | ~12000 次检测/tick | ~250 次检测/tick | 48x |
| 4 艘船，200 枚射弹 | ~48000 次检测/tick | ~1000 次检测/tick | 48x |
| 5 艘船，500 枚射弹 | ~150000 次检测/tick | ~2500 次检测/tick | 60x |

**注意**：战斗子 Grid 存储的是 Group（方盒子）而非部件。粗筛后进入 Group 级 AABB 检测，命中后才进入部件级 OBB 检测。

### 结论：建议实现

```
推荐方案：

1. MVP 阶段：实现战斗子 Grid（10km 格子）
   - 开发成本适中
   - 满足所有规模战斗需求
   - 内存仅 64 KB

2. 性能监控：
   - 在 CombatManager 中添加性能统计（每 tick 检测次数、耗时）
   - 低于阈值时可跳过战斗子 Grid，直接全量检测（小规模战斗）

3. 未来扩展：
   - 近距离接舷战（< 10km）时，可在 10km 格子内部再套一层 100m 的局部位图
   - 当前不实现，待需要时添加

不推荐方案：
- 不实现战斗子 Grid（大规模战斗性能瓶颈）
- CellSize 固定为 1000 km（与战略 Grid 相同，失去战斗级剪枝效果）
- CellSize 固定为 1 km（200km 战场需 64 MB 内存）
```

### 与现有 SpatialGrid3D 的关系

```
推荐：创建独立的 BattleSpatialGrid 类，不继承 SpatialGrid3D

原因：
  - SpatialGrid3D 用 Dictionary 存储格子，我们用固定数组
  - SpatialGrid3D 用浮点除法转换坐标，我们用整数截断
  - 独立实现更简单，避免修改现有类影响其他模块
```

### 战斗子 Grid 详细实现（C# 伪代码）

**核心数据结构定义**

```csharp
// 战场范围（以 km 为单位）
public struct BattleBounds
{
    public double minX, maxX;  // 例如：-100km ~ +100km
    public double minY, maxY;
    public double minZ, maxZ;
    
    public int GridSizeX => (int)((maxX - minX) / 10.0);  // 例如：200 格
    public int GridSizeY => (int)((maxY - minY) / 10.0);
    public int GridSizeZ => (int)((maxZ - minZ) / 10.0);
    public int TotalCells => GridSizeX * GridSizeY * GridSizeZ;  // 例如：8000 格
}

// 每个格子的数据
public struct CellData
{
    public SpaceEntityGroup[] ships;  // 预分配 4 个槽位
    public byte count;                // 当前实际数量（通常 0 或 1）
    
    public void Initialize()
    {
        ships = new SpaceEntityGroup[4];  // 预分配，避免动态扩容
        count = 0;
    }
    
    public void AddShip(SpaceEntityGroup ship)
    {
        if (count < 4)
        {
            ships[count] = ship;
            count++;
        }
        else
        {
            // 理论上不会触发（船的跨度 < 10km，单格最多 1 条船）
            // 但如果发生，记录警告或扩展数组
        }
    }
    
    public void RemoveShip(SpaceEntityGroup ship)
    {
        for (int i = 0; i < count; i++)
        {
            if (ships[i] == ship)
            {
                ships[i] = ships[count - 1];  // 用最后一个元素填补空位
                ships[count - 1] = null;
                count--;
                break;
            }
        }
    }
}

// 战斗子 Grid 主类
public class BattleSpatialGrid
{
    // 常量
    private const double CELL_SIZE_KM = 10.0;  // 10 km 格子
    private const double STRATEGIC_CELL_KM = 1000.0;  // 战略 Grid
    
    // 战场范围
    private BattleBounds bounds;
    
    // 核心数据结构
    private CellData[] cells;           // 固定大小三维数组（一维索引）
    private ulong[] occupancy;          // 位图（标记哪些格子有船）
    private HashSet<(int, int, int)> activeShipCells;  // 有船的格子集合
    
    // 预计算步长（用于坐标转换）
    private int yStride;
    private int xStride;
    
    // 参战 Group 缓存（用于快速遍历）
    private List<SpaceEntityGroup> allShips;
    
    // 初始化
    public void Initialize(BattleBounds bounds)
    {
        this.bounds = bounds;
        
        int totalCells = bounds.TotalCells;
        
        // 创建数组（零 GC，预分配）
        cells = new CellData[totalCells];
        for (int i = 0; i < totalCells; i++)
            cells[i].Initialize();
        
        // 创建位图（totalCells bits，约 125 bytes for 8000 cells）
        int bitmapSize = (totalCells + 63) / 64;  // 每个 ulong 64 bits
        occupancy = new ulong[bitmapSize];
        
        // 创建活跃格子集合
        activeShipCells = new HashSet<(int, int, int)>();
        
        // 预计算步长
        yStride = bounds.GridSizeZ;  // Z 轴跨度
        xStride = bounds.GridSizeY * bounds.GridSizeZ;  // Y×Z
        
        // 参战船列表
        allShips = new List<SpaceEntityGroup>();
    }
    
    // 坐标转换：世界坐标 → 格子索引（无除法！）
    private int WorldToCellIndex(DVector3 posKm)
    {
        // 截断到格子坐标（相对于战场原点）
        int cx = (int)(posKm.x - bounds.minX);  // 直接截断，无除法
        int cy = (int)(posKm.y - bounds.minY);
        int cz = (int)(posKm.z - bounds.minZ);
        
        // 边界检查（避免越界）
        cx = Math.Clamp(cx, 0, bounds.GridSizeX - 1);
        cy = Math.Clamp(cy, 0, bounds.GridSizeY - 1);
        cz = Math.Clamp(cz, 0, bounds.GridSizeZ - 1);
        
        // 一维索引计算
        return cx * xStride + cy * yStride + cz;
    }
    
    // 坐标转换：格子索引 → 格子坐标
    private (int cx, int cy, int cz) CellIndexToCoord(int index)
    {
        int cz = index % bounds.GridSizeZ;
        int cy = (index / bounds.GridSizeZ) % bounds.GridSizeY;
        int cx = index / xStride;
        return (cx, cy, cz);
    }
    
    // 添加船到格子
    public void AddShip(SpaceEntityGroup ship)
    {
        DVector3 posKm = ship.Position / 1000.0;  // 转换为 km（假设原始单位是 m）
        int cellIndex = WorldToCellIndex(posKm);
        
        // 添加到格子数组
        cells[cellIndex].AddShip(ship);
        
        // 更新位图
        int bitIndex = cellIndex;
        occupancy[bitIndex / 64] |= (1UL << (bitIndex % 64));
        
        // 更新活跃格子集合
        var coord = CellIndexToCoord(cellIndex);
        activeShipCells.Add(coord);
        
        // 缓存到船列表
        allShips.Add(ship);
    }
    
    // 移除船从格子
    public void RemoveShip(SpaceEntityGroup ship)
    {
        DVector3 posKm = ship.Position / 1000.0;
        int cellIndex = WorldToCellIndex(posKm);
        
        // 从格子数组移除
        cells[cellIndex].RemoveShip(ship);
        
        // 如果格子空了，更新位图和活跃集合
        if (cells[cellIndex].count == 0)
        {
            int bitIndex = cellIndex;
            occupancy[bitIndex / 64] &= ~(1UL << (bitIndex % 64));
            
            var coord = CellIndexToCoord(cellIndex);
            activeShipCells.Remove(coord);
        }
        
        // 从船列表移除
        allShips.Remove(ship);
    }
    
    // 更新船的位置（船移动时调用）
    public void UpdateShipPosition(SpaceEntityGroup ship, DVector3 oldPosKm, DVector3 newPosKm)
    {
        int oldIndex = WorldToCellIndex(oldPosKm);
        int newIndex = WorldToCellIndex(newPosKm);
        
        if (oldIndex != newIndex)
        {
            RemoveShip(ship);
            // 临时设置位置用于 AddShip
            ship.Position = newPosKm * 1000.0;
            AddShip(ship);
        }
    }
    
    // 查询射弹附近的船
    public List<SpaceEntityGroup> GetNearbyShips(ProjectileInstance proj)
    {
        var result = new List<SpaceEntityGroup>();
        
        // 获取射弹的格子坐标（从缓存的 cellIndex 获取）
        var projCoord = CellIndexToCoord(proj.cellIndex);
        
        // 遍历活跃格子（仅 5-20 个）
        foreach (var shipCoord in activeShipCells)
        {
            // 整数比较：是否在 3×3×3 范围内
            if (Math.Abs(shipCoord.cx - projCoord.cx) <= 1 &&
                Math.Abs(shipCoord.cy - projCoord.cy) <= 1 &&
                Math.Abs(shipCoord.cz - projCoord.cz) <= 1)
            {
                // 在范围内，获取该格子的船
                int shipIndex = shipCoord.cx * xStride + shipCoord.cy * yStride + shipCoord.cz;
                var cell = cells[shipIndex];
                
                for (int i = 0; i < cell.count; i++)
                    result.Add(cell.ships[i]);
            }
        }
        
        return result;
    }
    
    // 快速位图检查（用于剪枝）
    public bool HasShipsNearCell(int cellIndex)
    {
        var coord = CellIndexToCoord(cellIndex);
        
        // 检查周围 27 个格子的位图
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    int cx = coord.cx + dx;
                    int cy = coord.cy + dy;
                    int cz = coord.cz + dz;
                    
                    // 边界检查
                    if (cx < 0 || cx >= bounds.GridSizeX ||
                        cy < 0 || cy >= bounds.GridSizeY ||
                        cz < 0 || cz >= bounds.GridSizeZ)
                        continue;
                    
                    int neighborIndex = cx * xStride + cy * yStride + cz;
                    int bitIndex = neighborIndex;
                    
                    // 位图检查：1 个 CPU 周期
                    if ((occupancy[bitIndex / 64] & (1UL << (bitIndex % 64))) != 0)
                        return true;  // 有船在附近
                }
        
        return false;  // 附近无船
    }
}
```

**ProjectileInstance 扩展字段**

```csharp
public class ProjectileInstance
{
    // 原有字段
    public Vector3 position;          // 当前位置（Unity 单位，米）
    public Vector3 prevPosition;      // 上一 tick 位置（用于线段检测）
    public Vector3 velocity;          // 速度向量
    public float damage;              // 伤害值
    public float armorPenetration;    // 穿甲值
    public WeaponDef weaponDef;       // 武器定义
    public bool isActive;             // 是否活跃
    
    // 新增字段：战斗子 Grid 相关
    public int cellIndex;             // 缓存的格子索引（避免每 tick 重算）
    public int ticksSinceLastUpdate;  // 距上次跨格的 tick 数（用于统计）
    
    // 更新位置（每 tick 调用，欧拉积分）
    public void UpdatePosition(float deltaTime, BattleSpatialGrid grid, List<CelestialBody> gravitySources)
    {
        prevPosition = position;
        
        // 欧拉积分第一步：更新速度（受引力影响）
        if (affectedByGravity && gravitySources != null)
        {
            Vector3 acceleration = CalculateGravity(position, gravitySources);
            velocity += acceleration * deltaTime;
        }
        
        // 欧拉积分第二步：更新位置
        position += velocity * deltaTime;

        // 检查是否跨格（约 12.5 tick 才发生一次）
        DVector3 posKm = new DVector3(position.x / 1000.0, position.y / 1000.0, position.z / 1000.0);
        int newIndex = grid.WorldToCellIndex(posKm);
        
        if (newIndex != cellIndex)
        {
            cellIndex = newIndex;
            ticksSinceLastUpdate = 0;
        }
        else
        {
            ticksSinceLastUpdate++;
        }
    }
    
    // 计算当前位置的引力加速度
    private Vector3 CalculateGravity(Vector3 pos, List<CelestialBody> sources)
    {
        Vector3 totalAccel = Vector3.zero;
        const float G = 6.674e-11f;  // 引力常数
        
        foreach (var body in sources)
        {
            Vector3 dir = body.position - pos;
            float distSq = dir.sqrMagnitude;
            if (distSq < 1e-6f) continue;  // 避免除零
            
            float accel = G * body.mass / distSq;
            totalAccel += dir.normalized * accel;
        }
        
        return totalAccel;
    }
}
```

**碰撞检测主流程**

```csharp
public class CombatManager
{
    private BattleSpatialGrid battleGrid;
    private List<ProjectileInstance> activeProjectiles;
    private List<CelestialBody> activeGravitySources;  // 当前活跃引力源
    private PerformanceMonitor perfMonitor;
    
    // 每 tick 更新射弹碰撞
    public void UpdateProjectileCollisions()
    {
        perfMonitor.StartTimer("CollisionDetection");
        
        int totalChecks = 0;
        int aabbChecks = 0;
        int obbChecks = 0;
        int hits = 0;
        
        foreach (var proj in activeProjectiles)
        {
            if (!proj.isActive) continue;

            // 第一层：位图粗筛（快速检查附近是否有船）
            if (!battleGrid.HasShipsNearCell(proj.cellIndex))
            {
                // 附近无船，跳过后续检测，但仍需更新位置（欧拉积分，1秒步长）
                proj.UpdatePosition(1.0f, battleGrid, activeGravitySources);
                continue;
            }
            
            // 第二层：获取附近的船（遍历 activeShipCells）
            var nearbyShips = battleGrid.GetNearbyShips(proj);
            
            foreach (var ship in nearbyShips)
            {
                totalChecks++;
                
                // 第三层：Early Out（距离过滤）
                float distSqr = (ship.Position - proj.position).sqrMagnitude;
                if (distSqr > proj.weaponDef.maxRange * proj.weaponDef.maxRange)
                    continue;  // 距离太远
                
                // 第三层：Early Out（方向过滤）
                Vector3 toShip = (ship.Position - proj.position).normalized;
                if (Vector3.Dot(proj.velocity.normalized, toShip) < 0)
                    continue;  // 射弹飞向反方向
                
                // 第四层：Group 级 AABB 检测
                aabbChecks++;
                AABB shipAABB = GetGroupAABB(ship);
                if (!SegmentHitsAABB(proj.prevPosition, proj.position, shipAABB))
                    continue;  // 不命中 Group AABB
                
                // 第五层：部件级 OBB 检测
                obbChecks++;
                Ship3D ship3D = GetShip3D(ship);
                
                foreach (var part in ship3D.parts)
                {
                    if (!part.isActive) continue;
                    
                    OBB partOBB = GetPartOBB(part);
                    if (SegmentHitsOBB(proj.prevPosition, proj.position, partOBB))
                    {
                        // 命中！
                        hits++;
                        ApplyDamage(part, proj);
                        proj.isActive = false;
                        SpawnHitEffect(proj.position, part, proj.weaponDef);
                        break;  // 一枚射弹只能命中一个部件
                    }
                }
                
                if (!proj.isActive) break;  // 射弹已命中，跳过后续船
            }
            
            // 更新射弹位置（欧拉积分，1秒步长）
            proj.UpdatePosition(1.0f, battleGrid, activeGravitySources);
            
            // 检查射弹是否超时
            if (proj.ticksSinceLastUpdate > proj.weaponDef.projectileLifetime * 60)
            {
                proj.isActive = false;
            }
        }
        
        perfMonitor.EndTimer("CollisionDetection");
        perfMonitor.RecordStats(totalChecks, aabbChecks, obbChecks, hits);
    }
    
    // 性能监控
    private class PerformanceMonitor
    {
        private Dictionary<string, long> timers = new Dictionary<string, long>();
        
        public void StartTimer(string name)
        {
            timers[name] = System.Diagnostics.Stopwatch.GetTimestamp();
        }
        
        public void EndTimer(string name)
        {
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - timers[name];
            double ms = elapsed / (double)System.Diagnostics.Stopwatch.Frequency * 1000.0;
            
            // 记录到日志或显示到 UI
            if (ms > 1.0)
                Log.Warning($"CollisionDetection took {ms:F2}ms (可能需要优化)");
        }
        
        public void RecordStats(int total, int aabb, int obb, int hits)
        {
            // 记录到统计系统
        }
    }
}
```

**辅助函数：AABB 和 OBB 检测**

```csharp
// Group 级 AABB 获取
private AABB GetGroupAABB(SpaceEntityGroup group)
{
    Ship3D ship3D = GetShip3D(group);
    
    // 遍历所有部件，计算合并的 AABB
    Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
    Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
    
    foreach (var part in ship3D.parts)
    {
        if (!part.isActive) continue;
        
        OBB obb = GetPartOBB(part);
        // 将 OBB 的 8 个顶点投影到世界坐标
        for (int i = 0; i < 8; i++)
        {
            Vector3 vertex = obb.GetVertex(i);
            min = Vector3.Min(min, vertex);
            max = Vector3.Max(max, vertex);
        }
    }
    
    return new AABB(min, max);
}

// 部件 OBB 获取
private OBB GetPartOBB(ShipPartInstance part)
{
    Ship3D ship3D = part.ship;

    // 获取部件在飞船坐标系中的 OBB
    Vector3 localCenter = part.def.localPosition;
    Vector3 localSize = part.def.size;
    Quaternion localRotation = part.def.localRotation;

    // 转换到世界坐标系
    Vector3 worldCenter = ship3D.transform.TransformPoint(localCenter);
    Quaternion worldRotation = ship3D.transform.rotation * localRotation;

    // 更新预计算字段（供碰撞检测优化使用）
    part.worldCenter = worldCenter;

    // 计算包围球半径（对角线的一半）
    float maxDim = Mathf.Max(localSize.x, Mathf.Max(localSize.y, localSize.z));
    part.boundingRadius = maxDim * 0.866f;  // sqrt(3)/2 ≈ 0.866

    // 计算部件世界朝向（用于方向预过滤）
    part.forward = worldRotation * Vector3.forward;

    return new OBB(worldCenter, localSize, worldRotation);
}

// ShipPartInstance 初始化时计算一次，后续仅在部件变换时更新
public void InitializePart(ShipPartInstance part, Ship3D ship)
{
    // 从 def 获取基础数据
    part.def = ...;
    part.ship = ship;
    part.isActive = true;

    // 初始预计算
    GetPartOBB(part);  // 同时更新 worldCenter, boundingRadius, forward
}

// 线段-AABB 检测（Slab 算法）
private bool SegmentHitsAABB(Vector3 p0, Vector3 p1, AABB box)
{
    Vector3 direction = p1 - p0;
    float length = direction.magnitude;
    direction /= length;  // 归一化
    
    float tMin = 0.0f;
    float tMax = length;
    
    // X 轴 Slab
    if (Math.Abs(direction.x) < 1e-6f)
    {
        if (p0.x < box.min.x || p0.x > box.max.x)
            return false;
    }
    else
    {
        float t1 = (box.min.x - p0.x) / direction.x;
        float t2 = (box.max.x - p0.x) / direction.x;
        if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
        tMin = Math.Max(tMin, t1);
        tMax = Math.Min(tMax, t2);
        if (tMin > tMax) return false;
    }
    
    // Y 轴 Slab（类似）
    // Z 轴 Slab（类似）
    
    return true;
}

// 线段-OBB 检测
private bool SegmentHitsOBB(Vector3 p0, Vector3 p1, OBB obb)
{
    // 将线段转换到 OBB 的局部坐标系
    Vector3 localP0 = obb.WorldToLocal(p0);
    Vector3 localP1 = obb.WorldToLocal(p1);
    
    // 在局部坐标系中做 AABB 检测（OBB 变成了 AABB）
    AABB localAABB = new AABB(-obb.size / 2, obb.size / 2);
    return SegmentHitsAABB(localP0, localP1, localAABB);
}
```

**边界情况处理**

```csharp
// 射弹超出战场范围
public void CheckProjectileOutOfBounds(ProjectileInstance proj)
{
    DVector3 posKm = new DVector3(proj.position.x / 1000.0, proj.position.y / 1000.0, proj.position.z / 1000.0);
    
    if (posKm.x < battleGrid.bounds.minX || posKm.x > battleGrid.bounds.maxX ||
        posKm.y < battleGrid.bounds.minY || posKm.y > battleGrid.bounds.maxY ||
        posKm.z < battleGrid.bounds.minZ || posKm.z > battleGrid.bounds.maxZ)
    {
        proj.isActive = false;  // 超出战场，销毁
    }
}

// 船移动过快导致跨多个格子
public void HandleFastShipMovement(SpaceEntityGroup ship, DVector3 oldPos, DVector3 newPos)
{
    // 计算移动距离
    double dist = (newPos - oldPos).magnitude;
    
    if (dist > 10.0)  // 超过 10km（一个格子）
    {
        // 线性插值，确保不跳过中间格子
        int steps = (int)(dist / 10.0) + 1;
        for (int i = 1; i <= steps; i++)
        {
            DVector3 interpPos = oldPos + (newPos - oldPos) * (i / (double)steps);
            battleGrid.UpdateShipPosition(ship, oldPos, interpPos);
            oldPos = interpPos;
        }
    }
    else
    {
        battleGrid.UpdateShipPosition(ship, oldPos, newPos);
    }
}

// 格子内多船（理论上不应发生）
public void HandleMultipleShipsInCell(int cellIndex)
{
    CellData cell = battleGrid.cells[cellIndex];
    
    if (cell.count > 1)
    {
        Log.Warning($"格子 {cellIndex} 包含 {cell.count} 条船，可能船的跨度超过预期");
        
        // 仍然正常处理，只是每个格子可能有多个船
        for (int i = 0; i < cell.count; i++)
        {
            SpaceEntityGroup ship = cell.ships[i];
            // 正常碰撞检测...
        }
    }
}
```

**内存管理**

```csharp
// 战斗开始时创建
public void StartBattle(List<SpaceEntityGroup> participants)
{
    // 计算战场范围（所有参战 Group 的包围盒扩展 100km）
    BattleBounds bounds = CalculateBattleBounds(participants, 100.0);
    
    battleGrid = new BattleSpatialGrid();
    battleGrid.Initialize(bounds);
    
    // 将所有参战船放入格子
    foreach (var ship in participants)
    {
        battleGrid.AddShip(ship);
    }
    
    activeProjectiles = new List<ProjectileInstance>();
}

// 战斗结束时销毁
public void EndBattle()
{
    // 清空射弹
    activeProjectiles.Clear();
    activeProjectiles = null;
    
    // 销毁战斗子 Grid
    battleGrid = null;  // 释放约 64 KB 内存
}

// 战场范围计算
private BattleBounds CalculateBattleBounds(List<SpaceEntityGroup> participants, double marginKm)
{
    double minX = double.MaxValue, maxX = double.MinValue;
    double minY = double.MaxValue, maxY = double.MinValue;
    double minZ = double.MaxValue, maxZ = double.MinValue;
    
    foreach (var ship in participants)
    {
        DVector3 posKm = ship.Position / 1000.0;
        minX = Math.Min(minX, posKm.x);
        maxX = Math.Max(maxX, posKm.x);
        minY = Math.Min(minY, posKm.y);
        maxY = Math.Max(maxY, posKm.y);
        minZ = Math.Min(minZ, posKm.z);
        maxZ = Math.Max(maxZ, posKm.z);
    }
    
    // 扩展边界
    minX -= marginKm;
    maxX += marginKm;
    minY -= marginKm;
    maxY += marginKm;
    minZ -= marginKm;
    maxZ += marginKm;
    
    // 确保 10km 对齐（整数格子）
    minX = Math.Floor(minX / 10.0) * 10.0;
    maxX = Math.Ceiling(maxX / 10.0) * 10.0;
    minY = Math.Floor(minY / 10.0) * 10.0;
    maxY = Math.Ceiling(maxY / 10.0) * 10.0;
    minZ = Math.Floor(minZ / 10.0) * 10.0;
    maxZ = Math.Ceiling(maxZ / 10.0) * 10.0;
    
    return new BattleBounds(minX, maxX, minY, maxY, minZ, maxZ);
}
```

### 射线：收集射线路径穿过的所有部件

```
List<(ShipPartInstance part, float t)> GetPartsAlongRay(Vector3 origin, Vector3 direction, float maxRange):
  // 遍历目标 Ship3D 的所有部件
  // 对每个部件 OBB 与射线求交
  // 按 t（起点到命中点的比例）排序：t 小 → 近，t 大 → 远
  // 返回排序后的命中列表
```

### 导弹/无人机：点 vs OBB

终末阶段速度相对较慢（max 800 Unity/s，约 8m/tick），部件尺寸通常 > 1m，因此用点检测即可（无需线段求交）。

---

## 损伤与视觉反馈

### 命中特效（按武器类型）

| 武器类型 | 命中特效 | 实现方式 |
|---------|---------|---------|
| 射弹 | 撞击闪光 + 火花 + 弹坑 | 粒子系统 + 动态 Mesh |
| 射线 | 命中点高温闪光 + 贯穿伤痕 | 粒子系统 + 材质变色 |
| 导弹 | 爆炸火球 + 浓烟 + 碎片四散 | 粒子系统 + 碎片物理 |
| 无人机 | 爆炸 + 射击特效（持续到命中） | 粒子系统 + 光束线条 |

### 部件状态视觉

```
ShipPartInstance.hp 比例 → 视觉表现:
  hp > 70%  → 正常材质
  hp 30~70% → 变色（焦黑/裂纹纹理）
  hp < 30%  → 闪烁 + 冒烟粒子
  hp ≤ 0    → 部件消失 / 替换为残骸模型
```

### 弹丸拖尾

弹丸移动时在路径上留下一串逐渐淡出的光点/线条，用 TrailRenderer 或 LineRenderer 实现。

---

## 与现有系统的集成

### 与 Ship3D 的集成

```
SpaceEntityGroup → Ship3D 的关联:
  - SpaceEntityGroup.CustomData["Ship3D"] = Ship3D 实例
  - 或 SpaceEntityGroup 新增 shipData: Ship3D 字段

战斗管理器通过 GroupId 查找对应的 Ship3D:
  - 获取部件的 OBB 列表
  - 更新部件 HP
  - 移除被摧毁的部件
```

### 与 MissileGroup / DroneGroup 的集成

```
导弹/无人机依赖现有 SpaceEntityGroup 体系:
  - 发射时在 SpaceGameComp 中注册新的 Group
  - Group 接受 Tick 物理更新（轨道机动）
  - Group 通过 CustomData["MissileData"] 携带战斗数据
  - 命中或自毁时从 SpaceGameComp 移除 Group

与普通 Group 的区别:
  - MissileGroup 无 Faction（不被视为可交互实体）
  - MissileGroup 碰撞箱比普通飞船小得多
  - MissileGroup 可以在任何 Group 附近飞行（包括友军）
  - MissileGroup 的轨迹计算复用 NBodyIntegrator（引力影响）
```

### 与 SpaceBattleView3D 的集成

```
Window_SpaceBattleView3D 新增渲染内容:
  1. 射弹：小发光球体 / 拖尾线段
  2. 射线：武器挂载点到命中点的渐变光束（1 tick）
  3. 导弹/无人机群：小三角或箭头，拖尾粒子
  4. 命中特效：粒子系统（按武器类型区分）
  5. 部件损伤视觉：变色、烟尘、碎裂
  6. 武器开火闪光：炮口焰粒子

数据同步:
  - activeProjectiles → 射弹渲染
  - activeMissileGroups → 导弹/无人机渲染
  - Ship3D.parts → 部件状态视觉
```

### 与轨道系统的关系

```
战斗可以不依赖轨道系统独立运行:
  - 战斗发生在 SpaceEntityGroup 之间
  - 弹丸坐标直接用 Unity 世界坐标
  - 飞船在战斗中可以保持当前轨道运动（弹道计算已考虑相对速度）

或者:
  - 进入战斗后切换到"战斗轨道模式"
  - 飞船相对速度归零（进入同一轨道）
  - 战斗在局部参考系中进行
  - 战斗结束后恢复到原轨道
  
设计选择: 初期采用后者简化，相对位置战斗。
```

---

## 四类武器详解

武器按攻击方式和行为分为四类，**每类有完全不同的物理模型和命中判定**。

---

### 1. 射弹（Projectile）

最常见的实弹武器。弹丸是一个有质量的运动点，发射后受引力场影响沿弹道飞行。

```
射弹行为:
  - 有初速度和方向，发射后不受武器本身控制
  - 轨迹受经过的所有天体引力影响（复用 NBodyIntegrator）
  - 超时未命中目标则消散
  - 命中 → 一次性伤害

射弹命中判定（每 tick）:
  - 方法：点 vs OBB（线段求交用于防高速穿透，见碰撞检测章节）
  - 若命中：调用 ApplyDamage
  - 若脱靶：弹丸消散（不造成伤害）

射弹伤害应用:
  - ApplyDamage(part, proj)
  - 命中即造成 damage，不考虑平方反比

射弹特殊机制（未来）:
  - 太空垃圾：每次射弹miss/flyby（飞越目标一定距离内），在飞越位置生成太空垃圾威胁
  - 太空垃圾密度达到阈值 → 影响轨道、损伤过往飞船
  - 由独立的 SpaceDebrisManager 管理（后续 Phase）
```

---

### 2. 射线（Beam/Ray）

定向能武器，瞬时到达，沿射线路径进行**逐层伤害判定**。

**射线比射弹简单得多**：
  - 无飞行时间（瞬时命中，无需每 tick 更新位置）
  - 无引力影响（直线，无需欧拉积分）
  - 无碰撞检测循环（一次射线判定，收集所有命中部件）
  - 无对象池需求（瞬时判定，无需存储运行时实例）
  - 只需要：起点 + 方向 + 距离 → 收集命中部件 → ApplyDamage

```
射线行为:
  - 瞬时到达（无飞行时间）
  - 轨迹为直线（不受引力、介质影响）
  - 威力随距离衰减（平方反比律）
  - 沿射线方向，从近到远依次判定命中部件

射线威力衰减:
  damageAtDistance(d) = damageAtReference / (d / referenceDistance)²
  即：距离翻倍 → 伤害变为 1/4

射线命中判定（逐层穿透）:
  1. 从武器发射点向目标方向发射射线
  2. 收集射线穿过的所有部件（按距离排序：近 → 远）
  3. 对第一个部件进行伤害判定（damage × 衰减系数）
  4. 若穿透（armorPenetration > 部件装甲）：
     a. 伤害传递到第二个部件
     b. 若仍有穿透力 → 继续传递
  5. 直到穿透力耗尽或遍历完所有部件

  穿透计算:
    remainingPen = armorPenetration - 部件装甲值
    若 remainingPen > 0 → 可穿透下一层
    穿透后 damage × 衰减系数（模拟能量扩散）

射线视觉:
  - 从武器发射点画一条线段到最远命中点（或最大射程）
  - 材质：高亮渐变（近端亮、远端暗）
  - 持续时间：1 tick（瞬时）
  - 命中点附加闪光粒子
```

---

### 3. 导弹（Missile）

制导弹药，本质上是一个**拥有独立轨道的 SpaceEntityGroup**，可以集群作战。

```
导弹行为:
  - 发射后形成一个新的 Group（MissileGroup）
  - MissileGroup 和普通 Group 一样接受轨道指令、机动规划
  - 当 MissileGroup 进入目标"接舷战距离"（例如 50m）时：
    → 导弹脱离正常轨道，切换为终末阶段
    → 向目标当前位置直线加速（终末速度）
    → 不再机动，锁定目标位置

导弹 Group 结构:
  MissileGroup:
    - ParentGroupId: 发射方 Group ID（用于区分敌我）
    - TargetGroupId: 目标 Group ID
    - Phase: EnRoute | Terminal | Impacted
    - MissileCount: 该 Group 下的导弹数量（1 枚或多枚）
    - FuelRemaining: 剩余燃料（超过燃料上限仍未命中 → 自毁）

导弹命中判定:
  - 当任一导弹进入目标部件 OBB → 触发命中
  - 命中判定：终末阶段中，任一导弹坐标 vs 目标部件 OBB
  - 命中 → ApplyDamage → 该导弹销毁
  - 全部导弹命中或自毁 → MissileGroup 从 SpaceGameComp 移除

导弹特性:
  - 可被拦截：其他武器命中 MissileGroup 中的成员 → 导弹销毁
  - 难以规避：终末阶段直线加速，拦截窗口短
  - 适合饱和攻击

Group 体系的价值:
  一个 MissileGroup 可包含一枚导弹，也可包含数十枚。
  复用 Group 系统意味着导弹可以像普通飞船一样接受复杂的机动指令，
  例如"绕过小行星带"、"覆盖式饱和攻击"、"分波次打击"。
```

---

### 4. 无人机（Drone）

带武器的微型飞船，本质上是**可自主开火的导弹 Group**。

```
无人机行为:
  - 和导弹一样以独立 Group 飞行
  - 在接舷战距离外时：接受母舰指令，保持阵型
  - 进入接舷战距离后：
    → 向目标飞行（类似导弹终末阶段）
    → 同时用自有武器向目标开火（近距离射击）
    → 撞击目标 → 触发命中

无人机 vs 导弹的关键区别:
  - 导弹：终末阶段无武器，纯撞击伤害
  - 无人机：终末阶段持续开火 + 撞击（双重伤害来源）
  - 无人机需要独立的 WeaponDef

无人机 Group 结构:
  DroneGroup:
    - 继承 MissileGroup 的所有字段
    - weapons: List<WeaponInstance>（自有武器）
    - weaponsEngageRange: 接触目标后武器激活的距离阈值
    - IsWeaponsActive: bool

无人机命中判定:
  1. 武器命中：和普通武器一样（见射弹/射线判定）
  2. 撞击命中：Group 坐标进入目标 OBB → 触发撞击伤害
  3. 两者可以叠加（先被炮击打残，再撞击摧毁）
```

---

## 武器类型与战斗流程的对应关系

```
FireWeapon(attacker, target):
  1. 遍历 attacker 所有 WeaponInstance
  2. 按武器类型分发：

  【射弹】
    - 冷却完毕、未过热 → 生成 ProjectileInstance
    - 计算提前量（考虑相对速度）
    - 散布计算（accuracyRadius）
    - 发射：projectile.velocity = (aimPoint - weaponPos).normalized × speed
    - 监控 activeProjectiles 列表中该弹丸的飞行

  【射线】
    - 冷却完毕、未过热 → 直接执行射线判定
    - Raycast：从武器挂载点向目标方向发射
    - 收集穿过的所有部件
    - 从近到远逐层 ApplyDamage + 穿透传递
    - 显示射线视觉效果（1 tick）
    - 设置冷却

  【导弹/无人机】
    - 冷却完毕、未过热 → 生成新的 MissileGroup / DroneGroup
    - 初始轨道：继承母舰位置 + 指向目标的初速度
    - 轨道机动：向目标预计拦截点飞行
    - 加入 SpaceGameComp.activeGroups（接受 Tick）
    - 监控 Group 状态：接舷战距离 → 终末阶段 → 命中/自毁

  3. 若 overheatCounter ≥ overheatThreshold → 进入过热状态
```

---

## 武器类型设计（建议 MVP 实现顺序）

### Phase 1：射弹（最简单）

```
电磁炮:
  - 有飞行时间，需要提前量
  - 点 vs OBB 碰撞检测
  - 单发高伤害，射速慢
  - 适合作为 MVP 的基础调试武器
```

### Phase 2：射线（次简单）

```
激光炮:
  - 瞬时到达，无飞行时间
  - 射线逐层穿透判定
  - 平方反比衰减
  - 视觉上激光闪烁特效
```

### Phase 3：导弹（利用现有 Group 系统）

```
导弹群:
  - 复用 SpaceEntityGroup 的轨道机动能力
  - 接舷战距离触发终末加速
  - MissileGroup 下可包含多枚导弹（Group 存在的意义）
  - 发射后不再受母舰控制，独立执行拦截弹道
```

### Phase 4：无人机

```
无人机:
  - 在导弹基础上增加自有武器系统
  - 终末阶段边飞边开火
  - 比导弹更复杂，适合作为最终武器类型
```

---

## 未来方向：无边界战斗的三层模拟 tier

无边界战斗的核心约束：**世界处处有战斗可能，但全精度模拟的成本不允许处处全精度**。解决方案是"精度分层"——全精度是成本，抽象是常态，玩家存在才升级精度。

### 三层模拟 tier（区域 LOD）

| Tier | 范围 | 精度 | 节律 |
|------|------|------|------|
| Tier 0 | 玩家视野内 | 部件 OBB、逐弹丸、逐 tick 物理 | 每 tick |
| Tier 1 | 附近区域 | Group AABB、武器级结算（DPS×命中率×相对速度窗口） | 每 N tick |
| Tier 2 | 远处 / 无玩家 | 统计抽象（期望损伤率、按事件结算） | 低频 / 事件驱动 |

**迁移规则**：实体在 tier 间**渐进迁移**（不瞬切，避免跳变）；玩家靠近时从抽象"着陆"到全精度。需要为每个实体维护一个"精度等级"字段。

**参照**：X4: Foundations 的 Zone 模拟 LOD——玩家所在 Zone 全精度、相邻降频、远处用粗粒度状态演进。本项目三层网格（1000km 战略格 / 20km 战斗细格 / 部件 OBB）已有空间 LOD，缺的是**时间 LOD**。

### 区域级时间膨胀（TiDi）

参照 EVE Online 的 Time Dilation：负载超过预算时，把**受影响区域**的模拟时间步按比例放慢（如 10% 速率），保证区域内各系统以同一比例减速、不产生系统间漂移。

- 落地位置：`TimeScaleManager` 增加"区域倍率"维度（现有物理 tick 体系可直接承载）。
- 与全局慢速模式的区别：只对高负载区域降速，远处区域保持正常节律。

### 相关集合（兴趣管理）

MMO/分布式系统的 Interest Management 思路：每个实体维护"它需要精确知道什么"（看到它的、攻击它的、它攻击的），其余只接收摘要。单机版的意义在于**决定哪些实体进全精度、哪些进抽象**：

- 只有**敌对且互相在武器射程内**的 Group 对，才进入逐弹模拟。
- CombatGrid 的 AABB 覆盖格已是"空间相关"的雏形，可叠加"交战相关集合"。

### 确定性

连续世界模拟的底线：伤害结算顺序、AI 决策顺序必须与 tick 绑定（随机数种子 = f(tick)），否则回放、存档、未来联机都会塌。参见 `ThreadSafety/` 目录的既有测试方向。

### 架构推论（对现有系统的要求）

1. 战斗不需要 StartBattle/EndBattle——**交战检测**（敌对进入射程）+ **结算调度**（按相关等级定精度）是两个常驻子系统。
2. **涌现式遭遇取代刷怪器**：faction AI 决定意图（劫掠/巡逻/封锁补给线），遭遇是意图冲突的自然结果——势力系统与战斗是同一套系统的两面。
3. 战斗结束不留"战场"，残骸留在世界里（残骸打捞、物流约束自然成立）。

---

## 战斗 AI 设计（基础）

### 行为状态机

```
Idle ──(进入交战距离)──→ Defensive
Defensive ──(目标锁定)──→ Aggressive
Aggressive ──(HP < 30%)──→ Evasive
Evasive ──(脱离/恢复)──→ Defensive
```

### 各状态行为

| 状态 | 行为 |
|------|------|
| Idle | 不做任何战斗动作，继续轨道运动 |
| Defensive | 面向目标，缓慢调整姿态，仅还击 |
| Aggressive | 全速接近目标，所有武器开火 |
| Evasive | 随机横向机动，停止开火，尝试拉远距离 |

### 目标优先级

```
1. 正在攻击自己的敌人
2. 血量最低的敌人
3. 距离最近的敌人
4. 部件最多的敌人（威胁最大）
```

---

## 实现路线

### Phase 0：技术预研 ✅（已完成）
- 3D 弹窗渲染 ✅
- 飞船装配系统 ✅
- 太空战视图 ✅

### Phase 1：最小战斗闭环（弹丸 → 命中 → 伤害）

**目标**：能从一艘船发射弹丸，击中另一艘船，看到部件掉血。

```
新增:
  - WeaponDef（XML 定义：激光炮）
  - ProjectileInstance（运行时弹丸数据）
  - CombatManager（战斗管理器，SpaceGameComp 子组件）
  - 弹丸 Mesh 生成（小发光球体）
  - 弹丸位置更新 + 碰撞检测（点 vs OBB）
  - 部件 hp 更新 → 视觉变色反馈
  - WeaponInstance（武器挂载到 Group）

修改:
  - Window_SpaceBattleView3D → 渲染弹丸
  - ShipPartInstance → 新增装甲值字段
```

**工作量估算**：3-5 天

### Phase 2：武器多样化 + 精度系统

```
新增:
  - 电磁炮（提前量计算）
  - 速射炮（散布机制）
  - 炮塔旋转跟踪
  - 武器过热系统
  - 射击特效（闪光、拖尾）

修改:
  - 碰撞检测升级为线段求交（防高速穿透）
  - 弹道提前量计算
```

**工作量估算**：2-3 天

### Phase 3：战斗 AI + 接舷战入口

```
新增:
  - 基础 AI 状态机
  - 自动目标选择
  - 战斗机动（横向漂移、拉距）
  - 部件摧毁 → Map 损伤同步
  - 接舷战按钮：进入被摧毁舱室的 Map

修改:
  - SpaceEntityGroup 新增 combatState
  - 接舷战 UI
```

**工作量估算**：3-4 天

### Phase 4：完全体

```
新增:
  - 导弹武器（追踪弹道）
  - 近防炮拦截系统
  - 护盾系统
  - 爆炸特效 + 碎片
  - 战斗结果结算（击沉判定）
  - 残骸打捞
  - 战斗音效（RimWorld 风格）
```

---

## 不影响现有系统

- **轨道系统**：射弹复用 NBodyIntegrator 引力计算；导弹/无人机本身即 SpaceEntityGroup，天然融入轨道体系；射线完全独立
- **飞船装配**：战斗只读取 Ship3D.parts 的 HP，不修改装配逻辑
- **存档系统**：战斗运行时数据（弹丸、导弹 Group）为运行时数据，不序列化到存档
- **RimWorld 地图**：部件受损后，对应的 Map 损伤同步是新增回调，不影响现有 Map 逻辑

---

## 风险和注意事项

| 风险 | 影响 | 缓解方案 |
|------|------|---------|
| 射弹碰撞检测性能 | 大量弹丸 × 大量部件 → 性能下降 | 空间哈希裁剪、每 tick 限制弹丸数 |
| 射弹高速穿透 | 高速弹丸跨 tick 穿过部件未被检测 | 线段求交替代点检测 |
| 射线逐层穿透性能 | 单次射线命中可能遍历全部部件 | OBB 与射线求交优化，部件数量 ≤ 几十 |
| 导弹 Group 数量爆炸 | 大量导弹导致 SpaceGameComp 管理的 Group 数激增 | 设置每艘船最大导弹携带量；旧导弹命中/自毁后及时移除 |
| 战斗时轨道漂移 | 双方相对速度导致快速脱离射程 | 进入战斗后锁定相对轨道（或进入"战斗模式"） |
| AI 过于复杂 | 开发周期失控 | MVP 仅做还击，逐步迭代 |
| 多 Map 性能 | 多个舱室同时战斗 | 无人 Map 降频（已有方案） |

---

## 未来扩展：电子战 GPU 计算（最低优先级）

**优先级说明**：电子战系统本身未在 MVP 阶段规划，此章节仅作为未来扩展的技术储备。

### 电子战为何适合 GPU

```
对比分析：

| 场景 | 计算量 | 并行性 | 串行依赖 | GPU 提升 | 值得性 |
|------|--------|--------|---------|---------|--------|
| 电子战信号矩阵 | 100,000+ | 高（完全独立） | 无 | 94-98x | 非常值得 |
| 电子战覆盖网格 | 600,000+ | 高（完全独立） | 无 | 98x | 非常值得 |
| 战斗碰撞检测 | 2,500 | 中 | 高（伤害应用串行） | 受串行限制 | 不值得 |

核心原因：
  1. 计算量巨大（信号源 × 目标矩阵 = 100,000+）
  2. 完全独立（信号A对目标X的强度不影响信号B对目标Y）
  3. 传输开销占比极低（30 μs / 50,000 μs = 0.06%）
  4. 可批量处理（每 N tick 计算一次，容忍延迟）
```

### 方案 A：信号强度矩阵计算

```
场景：100 信号源（雷达、通信节点） × 1000 目标（飞船、残骸）

数据结构（NativeArray，零 GC）：
  public struct SignalSourceData {
    public Vector3 position;
    public float basePower;       // 基础功率（MW）
    public float frequency;       // 频率
    public float bandwidth;       // 带宽
    public Vector3 direction;     // 信号方向（定向天线）
    public float beamWidth;       // 波束宽度（度）
    public int sourceId;
  }

  public struct TargetData {
    public Vector3 position;
    public float stealthFactor;   // 隐身系数（0-1）
    public float reflectivity;    // 反射率（雷达截面积）
    public int targetId;
  }

  public struct SignalStrengthMatrix {
    public int sourceId;
    public int targetId;
    public float strength;        // 信号强度（dB）
    public float detectionProb;   // 探测概率
  }

GPU Job（并行计算所有信号源对所有目标的强度）：
  [BurstCompile]
  public struct SignalCalculationJob : IJobParallelFor {
    [ReadOnly] public NativeArray<SignalSourceData> sources;  // 100 个
    [ReadOnly] public NativeArray<TargetData> targets;        // 1000 个
    public NativeArray<SignalStrengthMatrix> matrix;          // 100 × 1000 = 100,000 元素

    public void Execute(int index) {
      int sourceIndex = index / targets.Length;
      int targetIndex = index % targets.Length;

      var source = sources[sourceIndex];
      var target = targets[targetIndex];

      // 计算距离和方向
      Vector3 direction = target.position - source.position;
      float distance = direction.magnitude;

      // 信号强度计算（平方反比衰减）
      float distanceFactor = Pow(distance / 1000f, 2);
      float powerFactor = source.basePower / distanceFactor;

      // 波束指向性（定向天线增益）
      float angle = Angle(source.direction, direction);
      float beamFactor = Cos(angle / source.beamWidth * PI / 180);
      if (beamFactor < 0) beamFactor = 0;

      // 隐身影响
      float stealthFactor = target.stealthFactor;

      // 最终信号强度
      float strength = powerFactor * beamFactor * stealthFactor;

      // 转换为 dB（对数尺度）
      float strengthDb = Log10(strength) * 10;

      // 探测概率（基于信号强度阈值）
      float threshold = 50;
      float detectionProb = Clamp01((strengthDb - threshold) / 20);

      // 写入结果矩阵
      matrix[index] = new SignalStrengthMatrix {
        sourceId = source.sourceId,
        targetId = target.targetId,
        strength = strengthDb,
        detectionProb = detectionProb
      };
    }
  }

性能预估：
  - 100 信号源 × 1000 目标 = 100,000 次计算
  - CPU 单线程：约 50,000 μs（50 ms）
  - GPU 并行：约 500 μs
  - 传输开销：约 30 μs
  - GPU 总耗时：约 530 μs
  - 提升：约 94x

调用策略：
  - 每 5 tick 计算一次（信号强度变化慢，容忍延迟）
  - 目标数据常驻 GPU（只传输位置更新）
  - 信号源数据常驻 GPU（只传输功率/频率变化）
```

### 方案 B：电子战覆盖网格（实时可视化）

```
场景：(20+10+30) 信号源 × 10,000 网格点 = 600,000 次计算

用途：
  - 实时可视化电子战覆盖范围（雷达覆盖图、干扰区域）
  - UI 显示"当前区域的信号强度"
  - 决策辅助（舰队指挥官看覆盖热力图）

数据结构：
  public struct EWGridPoint {
    public Vector3 position;
    public float radarCoverage;    // 雷达覆盖强度（0-1）
    public float jamCoverage;      // 干扰强度（0-1）
    public float comCoverage;      // 通信覆盖强度（0-1）
  }

GPU Job（计算每个网格点的覆盖强度）：
  [BurstCompile]
  public struct EWGridCalculationJob : IJobParallelFor {
    [ReadOnly] public NativeArray<SignalSourceData> radarSources;  // 20 个
    [ReadOnly] public NativeArray<SignalSourceData> jamSources;    // 10 个
    [ReadOnly] public NativeArray<SignalSourceData> comSources;    // 30 个
    public NativeArray<EWGridPoint> grid;                          // 10,000 网格点

    public void Execute(int gridIndex) {
      var point = grid[gridIndex];

      // 雷达覆盖强度（叠加所有雷达）
      float radarCoverage = 0;
      foreach (var radar in radarSources) {
        float distance = Distance(point.position, radar.position);
        float strength = radar.basePower / Pow(distance / 1000f, 2);
        radarCoverage += strength;
      }
      radarCoverage = Clamp01(radarCoverage / 100);

      // 干扰强度（叠加所有干扰器）
      float jamCoverage = 0;
      foreach (var jam in jamSources) {
        float distance = Distance(point.position, jam.position);
        float strength = jam.basePower / Pow(distance / 1000f, 2);
        jamCoverage += strength;
      }
      jamCoverage = Clamp01(jamCoverage / 50);

      // 通信覆盖强度
      float comCoverage = 0;
      foreach (var com in comSources) {
        float distance = Distance(point.position, com.position);
        float strength = com.basePower / Pow(distance / 1000f, 2);
        comCoverage += strength;
      }
      comCoverage = Clamp01(comCoverage / 30);

      // 更新网格点
      point.radarCoverage = radarCoverage;
      point.jamCoverage = jamCoverage;
      point.comCoverage = comCoverage;
      grid[gridIndex] = point;
    }
  }

性能预估：
  - 600,000 次计算
  - CPU 单线程：约 300,000 μs（300 ms）
  - GPU 并行：约 3,000 μs
  - 传输开销：约 50 μs
  - GPU 总耗时：约 3,050 μs
  - 提升：约 98x

调用策略：
  - 每 10 tick 计算一次（可视化辅助，容忍延迟）
  - 网格数据常驻 GPU（只读取结果渲染热力图）
```

### 与战斗系统的对比

```
为什么电子战适合 GPU，而战斗系统不适合：

战斗系统：
  - 计算量小（500 射弹 × 5 船 = 2500）
  - 有串行依赖（命中后部件状态变化，射弹销毁）
  - GPU 传输开销占比高（30 μs / 100 μs = 30%）
  → 提升受限（串行依赖），不值得

电子战：
  - 计算量大（100 信号源 × 1000 目标 = 100,000）
  - 无串行依赖（信号强度计算完全独立）
  - GPU 传输开销占比低（30 μs / 50,000 μs = 0.06%）
  → 提升显著（94-98x），非常值得

优先级排序：
  1. 战斗子 Grid（已完成）
  2. 轨道动力学多线程（优先）
  3. 电子战 GPU（未来扩展，电子战系统实现后）
  4. 战斗系统多线程（不值得）
```

### 实现时机建议

```
阶段规划：
  MVP：不实现电子战，仅储备技术方案
  阶段 2：实现基础电子战系统（CPU 版本）
  阶段 3：电子战 GPU 优化（当计算量达到瓶颈时）

触发条件：
  - 信号源数量 > 50
  - 目标数量 > 500
  - CPU 计算时间 > 10 ms
  → 此时 GPU 优化收益显著

兼容性评估：
  - 需测试 RimWorld Unity 版本的 Compute Shader 支持
  - 优先使用 Unity Job System + Burst（CPU 并行）
  - Compute Shader 作为终极方案
```


---

## English Translation

# Space Combat System — Design Approach

## One-Sentence Goal

Building on the existing 3D space battle view and ship assembly system, implement a combat loop of **projectile hit → part damage → structural failure**, allowing players to control ships in firefights against enemy vessels, destroy enemy parts with long-range bombardment, and launch boarding actions to enter Map-level combat when necessary.

---

## Architectural Stance: Borderless Combat (Continuous World Simulation)

**Definition**: Combat is not an "instanced/entered battlefield," but part of the continuous world simulation. There is no StartBattle/EndBattle lifecycle, no battlefield boundary, and no "battle scene."

**Rejected Approaches**: CoDE-style domain expansion (combat zone instances), Starsector/Nebulous-style battle scene transitions.

**Rationale**: RimWorld's core philosophy — a raid is not "entering combat," but enemies walking onto the map and opening fire; combat shares the same world state with survival, construction, and diplomacy. This project extends that philosophy to the space layer.

**Corollaries**:

1. **The combat grid is a persistent subsystem**: `CombatGrid` is a persistent `GameComponent` that exists with the world and is not created/destroyed with any single battle.
2. **Engagements are emergent**: When hostile Groups enter weapon range, an engagement arises and is detected and resolved by the persistent system; there is no distinction of "which battle" and no spawner that "generates a wave of enemies."
3. **Combat ends leaving no battlefield**: Wreckage remains in the world (wreck salvage and logistics constraints follow naturally).
4. **Precision tiering**: Combat is possible everywhere in the world, but the cost of full-precision simulation does not allow full precision everywhere → three-tier simulation (see the "Future Direction: Three-Tier Simulation for Borderless Combat" section).
5. **Unified entity representation**: `SpaceEntityGroup` is the sole entity representation; combat state (weapons/combatState) is attached to the Group rather than to a separate "battle" object.

---

## Architecture Overview

```
┌──────────────────────────────────────────────────────────────────┐
│                       SpaceGameComp (Tick)                        │
│                                                                   │
│  ┌───────────────┐   ┌────────────────┐   ┌────────────────┐     │
│  │ Orbital       │   │ Combat Manager │   │ AI Decision    │     │
│  │ Physics       │   │ (New)          │   │ Maker (New)    │     │
│  │ (Existing)    │   │                │   │                │     │
│  └──────┬────────┘   └───────┬────────┘   └───────┬────────┘     │
│         │                    │                    │               │
│         ▼                    ▼                    ▼               │
│  ┌─────────────────────────────────────────────────────┐         │
│  │               SpaceEntityGroup                      │         │
│  │  - Existing: orbit, dV, maneuver planning           │         │
│  │  + New: weapons[], shields[], combatState           │         │
│  └─────────────────────┬───────────────────────────────┘         │
│                        │                                          │
│                        ▼                                          │
│  ┌─────────────────────────────────────────────────────┐         │
│  │               Ship3D (Ship Assembly Data)           │         │
│  │  parts[] each ShipPartInstance.hp synced real-time  │         │
│  └─────────────────────────────────────────────────────┘         │
└──────────────────────────────────────────────────────────────────┘
          ↕ Synced every tick
┌──────────────────────────────────────────────────────────────────┐
│                  Window_SpaceBattleView3D                         │
│  Displays: ships, celestial bodies, projectile trails,           │
│            hit VFX, part status                                   │
└──────────────────────────────────────────────────────────────────┘
```

### Data Flow

```
Every Tick (Combat Manager update):
  1. AI decision → target selection, fire commands
  2. Weapon cooldown timer →
     cooldown complete → fire projectile (spawn ProjectileInstance)
  3. Projectile advancement → update position every tick
  4. Collision detection → intersect projectile OBB with target part OBB
  5. Hit → deduct part hp → trigger VFX → destroy projectile
  6. Part hp ≤ 0 → remove part / disable function
  7. View sync → Window_SpaceBattleView3D updates scene
```

---

## Core New Data Structures

### Weapon Definition

```
WeaponDef (XML + C#):
  # Basic info
  - defName: "PF_Weapon_LaserCannon"
  - label: "Laser Cannon"
  - description: "Rapid-fire directed energy weapon, high accuracy but low per-shot damage."

  # Weapon type (choose one of four)
  - weaponType: Ray                            # Projectile | Ray | Missile | Drone

  # Common properties
  - damagePerShot: 15                          # Damage per shot
  - armorPenetration: 5                        # Armor penetration (layers penetrated)
  - fireRate: 0.5                              # Rate of fire (shots/sec)
  - maxRange: 5000                             # Maximum range (Unity units)
  - minRange: 50                               # Minimum range

  # Accuracy
  - accuracyRadius: 2.0                        # Dispersion circle radius (meters)
  - accuracyFalloff: 0.001                     # Dispersion growth factor with distance

  # Cooldown
  - cooldownTicks: 60                          # Cooldown ticks after firing
  - overheatThreshold: 10                      # Overheat threshold (consecutive shots)
  - overheatCooldownTicks: 300                 # Forced cooldown ticks after overheating

  # Mounting
  - mountSize: (2, 1, 2)                       # Mount dimensions
  - mountShape: Cube                           # Mount shape
  - turret: true                               # Whether turret-mounted
  - turretRotationSpeed: 30                    # Turret rotation speed (deg/sec)
  - trackingArc: 120                           # Tracking arc (degrees), 360 = omnidirectional

  # ── Projectile-specific ──
  - projectileSpeed: 800                       # Projectile speed (Unity units/sec)
  - projectileMass: 0.5                        # Projectile mass (for future space debris)
  - affectedByGravity: true                    # Whether trajectory is affected by gravity
  - projectileLifetime: 30                     # Max flight time (sec), self-destructs on timeout

  # ── Ray-specific ──
  - referenceDistance: 100                     # Damage reference distance (meters)
  - inverseSquareFalloff: true                 # Whether inverse-square falloff is enabled
  - rayMaxLength: 3000                         # Maximum ray length (Unity units)
  - beamVisualColor: (1, 0.3, 0.1)             # Beam color

  # ── Missile/Drone-specific ──
  - missileCount: 1                            # Salvo count per launch
  - missileSpeed: 300                          # Initial missile speed (Unity units/sec)
  - terminalSpeed: 800                         # Maximum speed in terminal phase
  - missileFuel: 60                            # Fuel limit (sec)
  - engageDistance: 50                         # Engagement distance to enter terminal phase (meters)
  - requiresDirectPath: false                  # Whether direct path is required (false = can route around occlusion)

  # ── Drone-specific ──
  - isWeaponized: true                         # Whether drone carries weapons
  - droneWeaponDef: "PF_Weapon_DroneGun"       # Drone's onboard weapon (Projectile/Ray)
  - weaponsEngageRange: 20                     # Distance threshold to activate weapons
```

### Missile/Drone Group (Extending Existing SpaceEntityGroup)

```
MissileGroupData (attached via SpaceEntityGroup.CustomData["MissileData"]):
  - Phase: EnRoute | Terminal | Impacted
  - ParentGroupId: int                         # Launching Group ID
  - TargetGroupId: int                         # Target Group ID
  - MissileCount: int                          # Remaining missile count
  - FuelRemaining: float                       # Remaining fuel
  - LaunchPosition: Vector3                    # Launch position (for trajectory calculation)
  - InterceptPoint: Vector3                    # Predicted intercept point
  # Below are drone-specific
  - weapons: List<WeaponInstance>              # Onboard weapon list
  - weaponsEngageRange: float                  # Weapon activation distance
  - IsWeaponsActive: bool                      # Whether weapons are active
  - IsWeaponized: bool                         # Whether armed (distinguishes missile vs. drone)
```

### Projectile Runtime Instance (Projectile-specific)

```
ProjectileInstance (runtime data, not serialized to save):
  - sourceGroupId: int         # Launching Group ID (for stats/VFX attribution, not for friend-or-foe)
  - weaponDef: WeaponDef       # Weapon definition that fired it
  - position: Vector3          # Current world coordinates (Unity units)
  - velocity: Vector3          # Current velocity vector (affected by gravity)
  - remainingLife: float       # Remaining flight time (sec), auto-destroyed on timeout
  - damage: float              # Hit damage (indiscriminate)
  - armorPenetration: float    # Armor penetration (layers penetrated)
  - affectedByGravity: bool    # Whether still affected by gravity
  - flybyDistance: float       # Closest recent flyby distance to any Group (for space debris check)
  - trailEffect: bool          # Whether to show trail VFX
  - currentGravitySources: List<int> # List of celestial body IDs currently affecting gravity (for optimization)
```

**Design Decision: Projectile flight uses Euler integration (explicit first-order)**

```
Every tick (1 second game world time):
  acceleration = CalculateGravity(projectile.position)   # Gravity acceleration at current position
  projectile.velocity += acceleration × TickDelta        # Update velocity
  projectile.position += projectile.velocity × TickDelta # Update position
```

**Time step configuration**:
  - TickDelta = **1 second** (game world time)
  - Projectile speed = **800 m/s**
  - Distance traveled per tick = **800 m**
  - Segment detection is **mandatory** (point detection misses hits; severe tunneling)

Why Euler integration instead of higher-order methods:
  1. **Simple and fast**: Only one gravity calculation + two vector multiply-adds per tick, no extra storage
  2. **Step size is small enough**: TickDelta = 1s is acceptable for projectiles with seconds-long flight times
  3. **Insensitive to error**: Hit detection uses segment checks, so minor position error does not affect collision results
  4. **Consistent with orbital system**: `SpaceEntityGroup` orbital updates also use a similar integration method
  5. **No prediction needed**: Projectiles only fly in real time and do not require long-term prediction like maneuver planning

Comparison:
  - Euler integration: 1 acceleration calculation/tick, error O(Δt²)
  - 3rd-order Taylor: 3 acceleration calculations/tick, error O(Δt⁴)
  - For a 1s step, 3rd-order Taylor improves accuracy significantly, but computational cost triples
  - Conclusion: Euler integration is simple enough; hit detection does not rely on exact positions, so higher-order methods are unnecessary

**Design Decision**: Projectiles have **no IFF (friend-or-foe identification)**; hitting any Group's part deals damage. This means:
- Allies in a projectile's path will suffer friendly fire
- Formations and spacing matter in combat to avoid "friendly fire"
- Simplifies collision detection logic (no need to check target faction)

### Ship Combat State

```
ShipCombatState (attached to SpaceEntityGroup):
  - weapons: List<WeaponInstance>    # Weapon instance list
  - shields: List<ShieldInstance>    # Shield instances (reserved)
  - combatMode: CombatMode           # Idle / Defensive / Aggressive / Evasive
  - currentTargetGroupId: int        # Current target Group ID
  - targetAcquiredTick: int          # Tick when target was locked
  - isWeaponReady: bool              # Whether any weapon is ready
  - threatLevel: float               # Threat assessment value (0~1)

WeaponInstance:
  - def: WeaponDef
  - mountPartIndex: int              # Which part it is mounted on
  - cooldownRemaining: int           # Remaining cooldown ticks
  - overheatCounter: int             # Current consecutive shot count
  - isOverheated: bool               # Whether overheated
  - turretRotation: Quaternion       # Current turret orientation
  - targetRotation: Quaternion       # Target turret orientation (for tracking)
  - isFiring: bool                   # Whether currently firing
  - ammo: int                        # Ammunition (for kinetic weapons; energy weapons = -1 infinite)
```

---

## Combat Flow

### 1. Engagement Trigger

```
Enter engagement range (e.g., ≤ 120% of maxRange) → Combat Manager marks engagement state
  ├─ AI mode: automatically selects target and opens fire
  └─ Player mode: selects target via Gizmo, manual/auto fire
```

### 2. Target Selection

```
FindTarget(SpaceEntityGroup attacker):
  1. Iterate over all hostile Groups in SpaceGameComp
  2. Filter criteria:
     - Hostile faction
     - Distance ≤ maxRange × 1.2
     - Within weapon tracking arc (if turret has trackingArc constraint)
  3. Score and sort:
     - Closer distance + score
     - Larger size (more parts) + score
     - Low HP (lower hp ratio) + score
     - Higher threat (has weapons locked onto self) + score
  4. Return highest-scoring target GroupId
```

### 3. Firing (Dispatched by Weapon Type)

```
FireWeapon(attacker, target):
  1. Iterate over all WeaponInstance on attacker
  2. For each weapon that is off cooldown and not overheated, dispatch by weaponType:

  [Projectile]
    a. Calculate target lead (accounting for relative velocity)
    b. Add accuracy dispersion (accuracyRadius + distance × accuracyFalloff)
    c. Spawn ProjectileInstance
    d. Set cooldown, increment overheatCounter

  [Ray]
    a. Calculate ray direction + dispersion
    b. Execute layer-by-layer ray penetration check (see Ray section)
    c. Display beam visual
    d. Set cooldown

  [Missile/Drone]
    a. Calculate intercept trajectory (predicted target position + missile initial velocity)
    b. Spawn new MissileGroup / DroneGroup
    c. MissileGroup initial orbit points toward intercept point
    d. Register MissileGroup in SpaceGameComp
    e. Set cooldown

  3. If overheatCounter ≥ overheatThreshold → enter overheated state
```

### 4. Projectile Flight (Updated Every Tick, Euler Integration)

```
Time step: TickDelta = 1 second (game world)
Projectile speed: 800 m/s → travels 800 m per tick

UpdateProjectiles():
  for each projectile in activeProjectiles:
    1. if projectile.affectedByGravity:
         acceleration = CalculateGravityAt(projectile.position)
         projectile.velocity += acceleration × TickDelta (1 sec)
    2. prevPosition = projectile.position
       projectile.position += projectile.velocity × TickDelta (1 sec)
    3. Update flybyDistance (closest recent flyby distance to any Group)
    4. projectile.remainingLife -= TickDelta (1 sec)
    5. if remainingLife ≤ 0 → destroy (miss)
    6. Projectile collision detection (using segment prevPosition → position to prevent tunneling)

CalculateGravityAt(position):
  // Reuse NBodyIntegrator gravity calculation
  totalAcceleration = Vector3.zero
  for each celestialBody in activeGravitySources:
    direction = celestialBody.position - position
    distance = direction.magnitude
    gravity = G × celestialBody.mass / (distance × distance)
    totalAcceleration += direction.normalized × gravity
  return totalAcceleration
```

**Necessity of segment detection**:
  - Travels 800 m per tick; part size is roughly 10-50 m
  - Point detection will miss hits (tunneling)
  - Must use **SegmentHitsOBB(prevPosition → position)**

### 5. Hit Detection (by Weapon Type)

**Projectile: Point/Segment vs. OBB**

```
HitDetection(projectile):
  1. Get the Ship3D data corresponding to targetGroup
  2. Iterate over all ShipPartInstance:
     a. Compute part OBB (bounds × rotation + position)
     b. Intersect projectile motion segment with OBB
     c. If multiple parts are hit → take the first along projectile travel direction (entry part)
  3. If hit → ApplyDamage(part, projectile) → destroy projectile
  4. If miss → record miss (for space debris check)
```

**Ray: Collect All Penetrated Parts (Layer-by-Layer Penetration)**

```
RayHitDetection(weapon, sourcePos, direction, maxRange):
  1. Collect all parts along ray path (sorted near → far by distance)
  2. penetration = weapon.armorPenetration
  3. for each part in sortedParts:
       a. damageAtRange = damage / (distance / referenceDistance)²
       b. ApplyDamage(part, damageAtRange, "Ray")
       c. penetration -= part.armorValue
       d. If penetration ≤ 0 → stop propagation
  4. Return farthest hit point (for visual)
```

**Missile/Drone: Terminal-Phase Collision**

```
UpdateMissileGroups():
  for each missileGroup in missileGroups:
    1. Get current coordinates of targetGroup
    2. if distance_to_target < engageDistance:
         → switch Phase = Terminal
         → accelerate straight toward target's current position
    3. for each targetPart in targetShip.parts:
         if missile_position within part.OBB:
           → ApplyDamage(part, missileImpactDamage)
           → destroy missile, MissileCount--
           → if MissileCount == 0 → remove MissileGroup
    4. if fuel_remaining ≤ 0 && Phase != Impacted:
         → missile self-destructs
    5. if missileGroup is a drone && Phase == Terminal:
         → execute onboard weapon firing check every tick (same as Projectile/Ray)
```

### 6. Damage Application (Simplified: Instant Destruction)

```
MVP Design Decision:
  - Hit part → instant destruction (no HP calculation, no armor mitigation)
  - Simplified implementation: on hit, part.isActive = false

ApplyDamage(ShipPartInstance part):
  1. part.isActive = false  // Instant destruction
  2. Remove/disable from Ship3D.parts
  3. If part is isRoomModule → mark corresponding Map as "damaged"
  4. Update frame mass (center of mass shifts)
  5. Trigger destruction VFX (explosion particles, debris)

Future Extensions (Optional):
  - Part HP system
  - Armor mitigation formula: effectiveDamage = damage × (1 - armor / penetration)
  - Armor penetration decay
  - Shield interception
```

### 7. Combat End

```
When all parts of one side are destroyed / all weapons disabled / jumped out of the engagement → combat ends
  - Victor: wreckage remains in the field (optional salvage)
  - Defeated: ship wreckage becomes a static object, dockable for salvage
```

---

## Collision Detection Details

### Projectile: Segment vs. OBB

A projectile travels a distance within each tick, so **segment vs. OBB intersection** is used to prevent high-speed tunneling (when speed > part size / tick duration, point detection passes straight through).

```
bool SegmentHitsOBB(Vector3 p0, Vector3 p1, ShipPartInstance part):
  // 1. Transform segment endpoints into part's local coordinate frame
  Matrix4x4 worldToLocal = Matrix4x4.TRS(part.position, part.rotation, part.def.bounds).inverse
  Vector3 a = worldToLocal.MultiplyPoint(p0)   // Segment start
  Vector3 b = worldToLocal.MultiplyPoint(p1)   // Segment end

  // 2. Convert to relative segment d = b - a, origin a
  // 3. Standard Slab algorithm: test AABB([-0.5,0.5]³) against segment
  // 4. If intersection exists, return hit and record hit position (for VFX)
```

#### Part-Level Collision Optimization (Five-Layer Filtering)

For high-speed projectiles traveling 800m per tick, part-level detection uses multi-layer optimization:

**Layer 1: Bounding Sphere Pre-check (eliminates 80%)**

```csharp
// ShipPartInstance precomputed fields (computed once on part creation)
public float boundingRadius;  // Bounding sphere radius = max(size.x, size.y, size.z) * 0.866f
public Vector3 worldCenter;   // World coordinate center

// Segment-sphere test (very fast, ~10 float ops)
bool SegmentHitsSphere(Vector3 p0, Vector3 p1, Vector3 center, float radius)
{
    Vector3 lineDir = p1 - p0;
    Vector3 toCenter = center - p0;

    float t = Mathf.Clamp01(Vector3.Dot(toCenter, lineDir) / lineDir.sqrMagnitude);
    Vector3 closest = p0 + lineDir * t;

    float distSqr = (closest - center).sqrMagnitude;
    return distSqr <= radius * radius;
}
```

**Layer 2: Direction Pre-filter (eliminates 20–30%)**

```csharp
// ShipPartInstance precomputed field
public Vector3 forward;  // Part facing (engines face aft, weapons face forward)

// Fast filter: projectile coming from aft is unlikely to hit forward-facing mount
bool CanHitPart(Vector3 projectileDir, ShipPartInstance part)
{
    float dot = Vector3.Dot(projectileDir, -part.forward);
    if (dot < -0.5f)  // angle > 120°
        return false;
    return true;
}
```

**Layer 3: Distance/Size Pre-sort (skips 50% after hit)**

```csharp
// Sorted once on Ship3D creation (by boundingRadius descending)
partsSorted = parts.OrderByDescending(p => p.boundingRadius).ToArray();

// Check order: large parts before small parts
foreach (var part in partsSorted)
{
    if (SegmentHitsSphere(proj.prevPosition, proj.position, part.worldCenter, part.boundingRadius))
    {
        if (SegmentHitsOBB(proj.prevPosition, proj.position, part.obb))
        {
            ApplyDamage(part);
            return;  // Early exit after hit
        }
    }
}
```

**Layer 4: Slab Algorithm Optimization**

```csharp
bool SegmentHitsOBB_Optimized(Vector3 p0, Vector3 p1, OBB obb)
{
    Vector3 localP0 = obb.WorldToLocal(p0);
    Vector3 localP1 = obb.WorldToLocal(p1);
    Vector3 dir = localP1 - localP0;

    float tMin = 0, tMax = 1;

    // X-axis Slab (optimization: precompute inverse matrix to avoid repeated multiplications)
    float invDirX = 1.0f / dir.x;
    float t1 = (-obb.halfSize.x - localP0.x) * invDirX;
    float t2 = (obb.halfSize.x - localP0.x) * invDirX;
    if (t1 > t2) Swap(ref t1, ref t2);
    tMin = Math.Max(tMin, t1);
    tMax = Math.Min(tMax, t2);
    if (tMin > tMax) return false;

    // Y-axis Slab (same logic, early exit)
    float invDirY = 1.0f / dir.y;
    t1 = (-obb.halfSize.y - localP0.y) * invDirY;
    t2 = (obb.halfSize.y - localP0.y) * invDirY;
    if (t1 > t2) Swap(ref t1, ref t2);
    tMin = Math.Max(tMin, t1);
    tMax = Math.Min(tMax, t2);
    if (tMin > tMax) return false;

    // Z-axis Slab (same logic)
    float invDirZ = 1.0f / dir.z;
    t1 = (-obb.halfSize.z - localP0.z) * invDirZ;
    t2 = (obb.halfSize.z - localP0.z) * invDirZ;
    if (t1 > t2) Swap(ref t1, ref t2);
    tMin = Math.Max(tMin, t1);
    tMax = Math.Min(tMax, t2);
    if (tMin > tMax) return false;

    return true;
}
```

**Layer 5: Cache-Friendly Layout**

```csharp
// Ship3D structure: part data stored contiguously
public class Ship3D
{
    // Contiguous memory, CPU cache prefetch friendly
    public ShipPartInstance[] parts;  // ~30 parts, ~10 KB

    // Precomputed data (avoid recalculating every tick)
    public AABB cachedAABB;
    public ShipPartInstance[] partsSortedByRadius;
}

// During traversal: parts[i] are contiguous in memory
// CPU prefetches the next part's data into cache
for (int i = 0; i < ship.parts.Length; i++)
{
    var part = ship.parts[i];  // part data already in cache
    // ...
}
```

**Optimization Summary**

| Optimization Layer | Detection Reduction | Cost |
|--------------------|---------------------|------|
| Bounding sphere pre-check | 80% | Very low (precomputed fields) |
| Direction pre-filter | 20–30% | Very low (precomputed fields) |
| Distance/size pre-sort | Skips 50% after hit | Very low (sorted once) |
| Slab algorithm optimization | 10–20% | Medium (code optimization) |
| Cache-friendly layout | 10–20% | Low (structural design) |

**Combined effect**: Reduces part-level OBB checks by **over 90%**.

### Unity Physics Engine vs. Pure C# Math: Performance Comparison and Strategy

The project has already verified that Unity's 3D Physics module is available (`Window_Physics3DTest`), but directly using `Physics.Raycast` or creating large numbers of `Rigidbody`/`Collider` objects is not necessarily optimal. Below is a detailed analysis:

#### Approach 1: Pure C# Math (Current Design)

```
Pros:
  - Zero GC allocation (avoids frequent GameObject/Collider creation)
  - Fully controllable (custom collision detection logic)
  - Independent of Unity physics layer (not constrained by Layers/collision matrix)
  - Controllable precision (OBB segment intersection is completely exact)

Cons:
  - O(n×m) time complexity (requires manual pruning)
  - Cannot leverage GPU acceleration
  - Must implement spatial hashing and other optimizations manually
```

#### Approach 2: Unity Physics.Raycast (One Ray per Projectile)

```
Pros:
  - Unity has internal spatial partitioning (Broad Phase) for automatic pruning
  - Can leverage GPU acceleration (if enabled)
  - Concise code

Cons:
  - Every Raycast has function-call overhead
  - With many projectiles (100+), Raycast calls themselves become a bottleneck
  - Creating Colliders causes GC overhead
  - Complex Layer and collision matrix configuration
  - Less precise than custom OBB detection
```

#### Approach 3: Unity Physics.SphereCast (Simulating Projectile Volume)

```
Pros:
  - Can simulate projectile volume (non-point mass)
  - Avoids high-speed tunneling (sphere sweep is more stable)
  - Also benefits from spatial partitioning

Cons:
  - Slower than Raycast (sphere intersection is heavier)
  - Cannot precisely detect part-level hits (only hits the nearest Collider)
```

#### Approach 4: Unity Rigidbody + Collider (Fully Physics-Driven)

```
Pros:
  - Uses PhysX's full physics simulation
  - Automatically handles collision response, ricochets, etc.
  - Can leverage GPU physics acceleration

Cons:
  - Huge GC overhead from creating/destroying Rigidbodies
  - Limited projectile count (typically < 100)
  - Cannot precisely control hit detection (PhysX has tolerances)
  - Gravity effects are hard to integrate with the custom gravity system
  - Performance depends on physics settings (Solver Iteration Count, etc.)
```

#### Approach 5: Hybrid Strategy (Recommended)

```
Core idea: Use Unity Physics for broad-phase filtering, pure C# for fine-grained detection

Flow:
  1. Create one large MeshCollider per ship (Group level)
  2. Use Physics.SphereCastAll / Physics.OverlapSphere for broad-phase filtering
     → Get list of potentially hit ships
  3. For candidate ships, use pure C# OBB segment intersection for exact part-level detection
     → Determine the exact part hit

Performance comparison:
  - Broad phase: Unity Physics automatic spatial partitioning, O(n×k), where k is small
  - Fine phase: Exact checks only on candidate ships with limited part counts
  - Overall complexity: O(n) broad phase + O(k×m) fine phase, far lower than O(n×m)

Implementation details:
  - Group-level MeshCollider: merge all part meshes into one
  - Layer setup: put ships on the same Layer; projectile rays check only that Layer
  - Collision matrix: enable collisions only between Ship layer and Projectile layer
  - GC optimization: reuse RaycastHit arrays to avoid per-frame allocations

Pseudocode:
  void UpdateProjectiles_Hybrid():
    for each projectile in activeProjectiles:
      // Stage 1: Unity Physics broad-phase filter
      RaycastHit[] hits = Physics.SphereCastAll(
          projectile.position,
          projectile.radius,
          projectile.velocity.normalized,
          projectile.speed * TickDelta,
          LayerMask.GetMask("Ships")
      );

      // Stage 2: Pure C# fine-grained detection
      foreach (hit in hits):
        GroupId = GetGroupIdFromCollider(hit.collider)
        Ship3D ship = GetShip3D(GroupId)
        foreach (part in ship.parts):
          if SegmentHitsOBB(projectile.posLast, projectile.posNow, part):
            ApplyDamage(part, projectile)
            break
```

#### Approach 6: Compute Shader (GPU Parallelism)

```
Ultimate optimization approach, but high implementation complexity

Pros:
  - Processes thousands of projectiles in parallel
  - Fully frees up the CPU
  - Theoretically handles millions of projectiles per second

Cons:
  - Complex implementation (requires writing Compute Shaders)
  - Data transfer overhead (CPU ↔ GPU)
  - Requires uploading part data to the GPU
  - Readback latency (may require double buffering)
  - Uncertain Compute Shader support in the RimWorld environment

Use cases:
  - Large-scale space battles (1000+ projectiles)
  - Barrage weapons, missile saturation attacks
  - Late-stage performance optimization option
```

#### Performance Comparison Table

| Approach | Checks per Tick | GC Overhead | Implementation Difficulty | Use Case |
|----------|-----------------|-------------|---------------------------|----------|
| Pure C# | O(n×m) | Low | Medium | Small battles |
| Raycast | O(n×k) | Medium | Low | Medium battles |
| Rigidbody | O(1) (handled by physics engine) | High | Low | Small battles |
| Hybrid Strategy | O(n) + O(k×m) | Low | Medium | All scales |
| Compute Shader | Parallel | Medium | High | Large battles |

#### Recommended Strategy

```
MVP Stage (Phase 1-2):
  → Use pure C# OBB detection + manual spatial hash pruning
  → Simple to implement, meets needs for 2–4 ships and 10–50 projectiles
  → No changes required to Unity physics settings

Mid-term Optimization (Phase 3):
  → Introduce hybrid strategy (Unity Physics broad-phase + pure C# fine-phase)
  → Create Group-level MeshCollider
  → Use Physics.SphereCastAll for broad-phase filtering
  → 5–10x performance improvement

Late-stage Optimization (Phase 4+):
  → Decide whether to introduce Compute Shaders based on actual profiling data
  → Enable only for large-scale battles (> 500 projectiles)
```

### Dedicated CPU Overhead Optimization

For core CPU performance concerns, here are concrete overhead estimates and optimization strategies:

#### CPU Overhead Estimates (Baseline)

```
Assumption: Modern CPU (3 GHz), ~100 floating-point ops per OBB segment intersection

Scenario 1: Small battle (2 ships, 10 projectiles, 30 parts each)
  - Checks per tick: 10 × 60 = 600 OBB checks
  - Float ops per tick: 600 × 100 = 60,000 ops
  - CPU time: ≈ 20 microseconds (60,000 / 3,000,000,000)
  - Frame share: < 0.1% (~16.7 ms per frame at 60 fps)

Scenario 2: Medium scale (4 ships, 50 projectiles, 30 parts each)
  - Checks per tick: 50 × 120 = 6,000 checks
  - CPU time: ≈ 200 microseconds
  - Frame share: ≈ 1.2%

Scenario 3: Large scale (4 ships, 200 projectiles, 30 parts each)
  - Checks per tick: 200 × 120 = 24,000 checks
  - CPU time: ≈ 800 microseconds
  - Frame share: ≈ 4.8%

Scenario 4: Projectile rain (4 ships, 500 projectiles, 30 parts each)
  - Checks per tick: 500 × 120 = 60,000 checks
  - CPU time: ≈ 2,000 microseconds = 2 milliseconds
  - Frame share: ≈ 12%

Conclusion:
  - Small battles: negligible CPU pressure
  - Medium scale: CPU share < 5%, acceptable
  - Large scale / projectile rain: optimization required
```

#### Optimization Strategy 1: Time Slicing

```
Core idea: Spread detection work across multiple ticks

Implementation:
  1. Divide activeProjectiles into N batches (e.g., N=4)
  2. Process only one batch per tick
  3. Defer remaining batches to subsequent ticks

Effect:
  - Projectile rain (500 projectiles) spread over 4 ticks:
    → Checks per tick: 125 × 120 = 15,000 checks
    → CPU time: ≈ 500 microseconds
    → Frame share: ≈ 3% (down from 12% to 3%)

Drawbacks:
  - Projectile hit response delayed by N ticks
  - Must balance latency vs. CPU load
  - Recommended N=2~4 (1–2 frame delay, barely noticeable to players)
```

#### Optimization Strategy 2: GPU Acceleration Feasibility (Deferred)

```
Core idea: Offload some computation to the GPU via Unity

Design decision:
  - MVP stage: Do not use GPU; verify whether CPU approach suffices first
  - If bottlenecks appear: Try Job System + Burst first (CPU parallelism)
  - If still insufficient: Try Compute Shaders (requires evaluating RimWorld compatibility)

Feasibility analysis:
  1. Compute Shader (High difficulty)
     - RimWorld's Unity version may not support Compute Shaders
     - Framework compatibility must be evaluated
     - Data transfer overhead (CPU → GPU → CPU) may cancel speedup
     - Use case: extreme scenarios with tens of thousands of projectiles

  2. Unity Job System + Burst Compiler (Medium difficulty)
     - CPU parallelism (not GPU), easier to integrate than Compute Shaders
     - Automatically utilizes multi-core, compiles to highly optimized machine code
     - No data transfer needed (all in CPU memory)
     - Use case: medium scenarios with thousands of projectiles

  3. Physics.SphereCastAll (Low difficulty)
     - Unity Physics may automatically use GPU acceleration (version-dependent)
     - Simplest option; just call the Unity API
     - Use case: medium scale, quick validation

Limitations:
  - RimWorld main-thread constraint: damage application must run on the main thread
  - Collision detection can run on GPU/parallel, but hit results must be gathered back on the main thread

Serial Dependency Analysis (Core Reason GPU Is Not Worth It):

  Collision detection has strict serial dependencies that GPUs cannot handle effectively:

  Dependency 1: Part state changes after hit
    Projectile A checks → hits part X → ApplyDamage → part X.isDestroyed = true
    Projectile B checks → inspects part X → sees it is destroyed → skips check

    GPU parallelism issue:
      - Projectiles A and B check part X simultaneously
      - Both report "hit part X"
      - When CPU applies damage, part X is destroyed twice (or second hit is wasted)
      - GPU cannot know that projectile A already destroyed part X

  Dependency 2: Projectile destruction after hit
    Projectile A checks → hits part → projectile A destroyed → removed from activeProjectiles
    Next projectile checks → projectile A is no longer in the list

    GPU parallelism issue:
      - 500 projectiles checked simultaneously → multiple may hit the same part
      - CPU receives multiple hit reports
      - In reality only one projectile should hit (the part may be destroyed afterward)

  Dependency 3: Penetration propagation (ray weapons)
    Ray hit logic:
      Ray checks → hits part X → ApplyDamage → armorPen -= part X.armor
      → checks next part Y → penetration may be insufficient → skips part Y

    GPU parallelism issue:
      - Ray tests all parts simultaneously → reports hitting X, Y, Z
      - CPU cannot correctly compute penetration falloff (strictly serial logic)

  Conclusion:
    - GPUs cannot handle serial dependencies (no inter-core communication)
    - Even if forced parallel, CPU post-processing costs more
    - Total runtime actually increases (GPU transfer + serial CPU handling)
    - Pure serial CPU processing is faster and simpler

Pseudocode (Job System example, for reference):
  struct CollisionCheckJob : IJobParallelFor {
    [ReadOnly] public NativeArray<ProjectileData> projectiles;
    [ReadOnly] public NativeArray<ShipPartData> parts;
    public NativeArray<HitResult> results;  // Output

    public void Execute(int index) {
      var proj = projectiles[index];
      // Detection logic...
      results[index] = hitResult;
    }
  }

  // Main thread gathers results and applies damage
  job.Schedule(projectileCount, 64).Complete();
  foreach (var hit in results)
    ApplyDamage(hit);  // Applied on main thread
```

#### Optimization Strategy 3: LOD Collision Detection (Level of Detail)

```
Core idea: Dynamically adjust collision detection precision based on distance

Implementation:
  1. Long range (> 2 km): Use Group-level AABB check (no part checks)
     → Hit damages a random part
  2. Medium range (500 m ~ 2 km): Check key parts only (weapons, engines, core)
     → Reduces number of parts traversed
  3. Close range (< 500 m): Check all parts (full OBB)

Effect:
  - Long range: 80% fewer checks (Group-level only)
  - Medium range: 50% fewer checks (key parts only)
  - Close range: full detection (fewer projectiles at close range)

Pseudocode:
  void UpdateProjectiles_LOD():
    foreach (projectile in activeProjectiles):
      distance = Distance(projectile, targetGroup)
      if distance > 2000:
        // Long range: Group-level check
        if SegmentHitsAABB(projectile, targetGroup.aabb):
          ApplyRandomDamage(targetGroup)
      elif distance > 500:
        // Medium range: key parts check
        foreach (part in targetGroup.keyParts):
          if SegmentHitsOBB(projectile, part):
            ApplyDamage(part, projectile)
      else:
        // Close range: all parts check
        foreach (part in targetGroup.parts):
          if SegmentHitsOBB(projectile, part):
            ApplyDamage(part, projectile)
```

#### Optimization Strategy 4: Early Out

```
Core idea: Detect misses as early as possible and exit early

Implementation:
  1. Distance filter: Sphere-Sphere distance check (O(1)); skip if too far
  2. Direction filter: Skip if angle between projectile velocity and target direction is too large
  3. Velocity filter: Skip if projectile moves away from target
  4. AABB pre-check: If part AABB does not intersect, skip OBB check
  5. Slab early out: If segment misses any Slab, immediately return false

Effect:
  - Most projectiles are skipped at the distance filter (~70%)
  - Remaining projectiles skipped at the AABB stage (~20%)
  - Only 10% require full OBB checks

Pseudocode:
  bool SegmentHitsOBB_EarlyOut(p0, p1, part):
    // Early Out 1: Distance filter
    if Distance(p0, part.position) > maxRange:
      return false
    
    // Early Out 2: Direction filter
    direction = (p1 - p0).normalized
    toTarget = (part.position - p0).normalized
    if Dot(direction, toTarget) < 0:
      return false  // Projectile flying away from target
    
    // Early Out 3: AABB pre-check
    if !SegmentHitsAABB(p0, p1, part.aabb):
      return false
    
    // Full OBB check (only 10% reach here)
    return SegmentHitsOBB(p0, p1, part)
```

#### Optimization Strategy 5: Object Pooling

```
Core idea: Avoid frequent creation/destruction of projectile objects to reduce GC

Design decision:
  - Pool size: 4096 (~16 KB memory, fixed array)
  - Pool full policy: randomly evict one active projectile (O(1), no dynamic resizing)
  - Pros: simple implementation, low complexity, zero GC
  - Cons: might destroy an "active projectile that shouldn't be" (very low probability, 4096 > actual need)

Pseudocode:
  class ProjectilePool:
    private ProjectileInstance[] pool;       // Fixed-size array
    private int activeCount;                 // Current active count
    private const int MAX_SIZE = 4096;
    
    public ProjectilePool() {
      pool = new ProjectileInstance[MAX_SIZE];
      for (int i = 0; i < MAX_SIZE; i++)
        pool[i] = new ProjectileInstance();
      activeCount = 0;
    }
    
    public ProjectileInstance Get() {
      // Find free slot (O(n), but n is small)
      for (int i = 0; i < MAX_SIZE; i++) {
        if (!pool[i].isActive) {
          pool[i].Reset();
          pool[i].isActive = true;
          activeCount++;
          return pool[i];
        }
      }
      
      // Pool full: randomly evict one active projectile (O(1))
      int randomIndex = Random.Range(0, MAX_SIZE);
      pool[randomIndex].isActive = false;  // Destroy old projectile
      pool[randomIndex].Reset();
      pool[randomIndex].isActive = true;
      return pool[randomIndex];
    }
    
    public void Release(ProjectileInstance proj) {
      proj.isActive = false;
      activeCount--;
    }
    
    public void ReleaseAll() {
      for (int i = 0; i < MAX_SIZE; i++)
        pool[i].isActive = false;
      activeCount = 0;
    }

Effect:
  - Zero GC allocations (projectile creation/destruction)
  - Fixed memory (no dynamic resizing)
  - O(1) random eviction when full (no complex policy needed)
```

#### Combined CPU Optimization Effect

```
Combined optimization effect (projectile rain scenario: 500 projectiles):

No optimization:
  - CPU time: ~2000 microseconds (12%)

With spatial hash broad-phase:
  - CPU time: ~600 microseconds (3.6%)
  - Speedup: 3.3x

+ Time slicing (N=4):
  - CPU time: ~150 microseconds (0.9%)
  - Speedup: 13.3x

+ Early Out:
  - CPU time: ~45 microseconds (0.27%)
  - Speedup: 44x

+ GPU acceleration (assuming feasible):
  - CPU time: ~15 microseconds (0.09%)
  - Speedup: 133x
  - Note: actual effect depends on framework compatibility and transfer overhead

Conclusion: With combined optimizations, CPU share for 500 projectiles drops from 12% to < 0.1%
```

#### Multithreading Comparison: Orbital Dynamics vs. Combat System

```
Core question: Orbital dynamics is inherently parallelizable; combat system has serial dependencies

Comparison:

| System | Parallelism | Serial Dependency | Workload | Single-Thread Time | Multithread Speedup |
|--------|-------------|-------------------|----------|--------------------|---------------------|
| Orbital Dynamics | High (naturally parallel) | None (ships independent) | High (1000 ops) | ~500 μs | ~4x |
| Combat System | Medium (detection parallel) | High (damage serial) | Low (2500 ops) | ~100 μs | ~1.7x |

Orbital Dynamics Multithreading Approach (Prioritized):

  Approach A: Parallel gravity calculation (Job System + Burst)

    Data structures (NativeArray, zero GC):
      public struct BodyData {
        public Vector3 position;
        public float GM;  // Gravitational constant × mass
      }

      public struct ShipData {
        public Vector3 position;
        public Vector3 velocity;
        public int id;
      }

    Job definition:
      [BurstCompile]
      public struct GravityCalculationJob : IJobParallelFor {
        [ReadOnly] public NativeArray<BodyData> bodies;
        [ReadOnly] public NativeArray<ShipData> ships;
        public NativeArray<Vector3> accelerations;  // Output

        public void Execute(int shipIndex) {
          var ship = ships[shipIndex];
          Vector3 totalAcc = Vector3.zero;

          foreach (var body in bodies) {
            Vector3 direction = body.position - ship.position;
            float distance = direction.magnitude;
            float gravity = body.GM / (distance * distance);
            totalAcc += direction.normalized * gravity;
          }

          accelerations[shipIndex] = totalAcc;
        }
      }

    Performance estimate:
      - 100 ships × 10 celestial bodies = 1000 gravity calculations
      - Single-threaded: ~500 μs
      - 4-thread parallel: ~125 μs (theoretical 4x, close in practice)
      - No serial dependencies → speedup approaches theoretical limit

  Approach B: Parallel multi-step 3rd-order Taylor integration

    Flow:
      Job 1: Compute acceleration at all ships' current positions (acc1)
      Job 2: Update to midpoint position, compute acc2
      Job 3: Update to predicted position, compute acc3
      Job 4: Combine three accelerations, update final position and velocity

    Performance estimate:
      - 3 gravity calculations × 100 ships = 3000 calculations
      - Single-threaded: ~1500 μs
      - 4-thread parallel: ~400 μs (three-step Job)
      - Speedup: ~3.75x

Combat System Multithreading Approach (Not Worth It For Now):

  Parallelizable part: collision detection (read-only)
    - Threads 1–4 each check 125 projectiles
    - Input: projectile positions, part positions (read-only)
    - Output: hit result list (each thread writes to a distinct index)

  Must be serial: damage application (state mutation)
    - ApplyDamage: part.isDestroyed = true (write)
    - Projectile destruction: proj.isActive = false (write)
    - RimWorld main-thread constraint: all state mutations must occur on main thread

  Performance estimate:
    - Parallel collision detection: 80 μs → 25 μs (4 threads)
    - Serial damage application: 20 μs (unchanged)
    - Data prep/cleanup: 10 μs (new overhead)
    - Job scheduling overhead: 5 μs (new overhead)
    - Total time: 60 μs (vs. 100 μs single-threaded)
    - Only 1.7x speedup, not worth the added complexity

Overall decision:
  - Orbital dynamics: prioritize multithreading (4x speedup, saves 375 μs)
  - Combat system: defer multithreading (already optimized, 100 μs is fast enough)
  - Combat sub-Grid: complete (30x speedup)

Total estimated performance gain:
  Orbital dynamics multithreading: 500 μs → 125 μs (saves 375 μs)
  Combat sub-Grid: 2000 μs → 100 μs (complete)
  Combat system multithreading: 100 μs → 60 μs (deferred)
  Total savings: ~375 μs/tick (~2.3% of each frame)
```

#### CPU Optimization Priority

```
Recommended implementation order (highest ROI first):

1. Early Out (distance filter + AABB pre-check)
   → Simple to implement, immediately eliminates 90% of wasted checks
   → Highest ROI

2. Combat sub-Grid (bitmap + array)
   → Reduces O(n×m) to O(n×k)
   → 30x speedup (complete)

3. Object pool
   → Zero GC allocations
   → Simple to implement

4. Orbital dynamics multithreading (Job System + Burst)
   → 4x speedup, saves 375 μs
   → Inherently parallel, no serial dependencies
   → Prioritize implementation

5. Combat system multithreading
   → 1.7x speedup, saves only 40 μs
   → Limited by serial dependencies, not worth it yet

6. LOD collision detection
   → Dynamically adjusts precision based on distance
   → Requires maintaining a key-parts list

7. GPU acceleration (Job System / Compute Shader)
   → Serial dependencies + transfer overhead make it not worth it
   → Not considered in MVP stage
```

### Projectile Rain Optimization (Performance Strategy for Large Projectile Counts)

When a battle has massive projectile counts (rapid-fire cannons, barrage weapons), directly performing full n-projectile × m-part detection causes O(n×m) explosion. The following layered optimization is used (based on bitmap + array combat sub-Grid):

```
Layer 1: Bitmap + array broad-phase filter (10km cells store Groups)

  Core data structures:
    - cells: CellData[] (fixed-size 3D array, zero GC)
    - occupancy: ulong[] (bitmap marking which cells contain ships)
    - activeShipCells: HashSet<(int,int,int)> (tracks only occupied cells, typically 5–20)
  
  Coordinate conversion (aligned with strategic Grid):
    - Strategic Grid: 1000 km
    - Combat sub-Grid: 10 km
    - Alignment: 1000 / 10 = 100 (integer multiple)
    - Conversion: cellIndex = (int)posKm (direct truncation, no division)
  
  Memory estimate (200km³ battlefield):
    - 20×20×20 = 8000 cells
    - Array: 8000 × 8 bytes ≈ 64 KB
    - Bitmap: 8000 bits ≈ 125 bytes
  
  Flow:
    1. When battle starts, create combat sub-Grid and place all participating Groups into their cells
    2. Maintain activeShipCells (only cells with ships, very small count)
    3. Each projectile iterates only over activeShipCells (5–20), instead of scanning 27 neighbors
    4. Integer check: whether projectile cell and ship cell are within 3×3×3 range (3 integer comparisons)

Layer 2: activeShipCells pruning (iterate only occupied cells)

  Key insight: ship count is far smaller than cell count
  - 5 ships → occupy at most 5 cells (ship span < 10km)
  - 500 projectiles × 5 cells = 2500 integer comparisons
  - Alternative (scanning 27 cells): 500 × 27 = 13500 dictionary lookups
  - Speedup: ~5x

Layer 3: Early Out (distance + direction filter)

  For each candidate Group, quickly cull before geometric tests:
  1. Distance filter: (ship.position - proj.position).sqrMagnitude > maxRangeSqr → skip
  2. Direction filter: Dot(proj.direction, ship.position - proj.position) < 0 → skip
  
  Cost: ~6–12 float ops
  Skip rate: ~50–70% (too far or projectile moving away)

Layer 4: Group-level AABB pre-check

  For each candidate Group, perform a Group-level AABB test first:
  1. Compute Group's overall AABB (merged bounding box of all parts)
  2. Intersect projectile segment with Group AABB → no hit skips all parts of that Group
  3. If hit, proceed to fine-grained part-level OBB checks
  
  Cost: ~30 float ops (Slab algorithm)
  Skip rate: ~20–30%

Layer 5: Part-level OBB detection (exact hit determination)

  For hit Groups, test parts one by one:
  1. Intersect projectile segment with part OBB
  2. Hit → ApplyDamage → destroy projectile
  
  Cost: ~100 float ops
  Hit rate: ~5–10% (each projectile hits one part)

Combined effect (500 projectiles vs. 5 ships):
  - No optimization: 500 × 5 × 30 = 75,000 checks
  - Layer 1: 500 × 5 = 2,500 integer comparisons
  - Layer 3: ~1,000 distance checks
  - Layer 4: ~700 AABB checks
  - Layer 5: ~50–100 OBB checks
  - Final CPU time: ~50–100 μs (0.3–0.6% of frame time)

Speedup:
  - Normal battle (10–20 projectiles): virtually zero overhead change
  - Projectile rain (100+ projectiles): 50–100x speedup
  - Sparse space (most projectiles in empty space): 100+x speedup
```

### Extreme Optimization Methods (Hardcore Performance Strategies)

When projectile counts reach **thousands** (e.g., large fleet battles, barrage saturation attacks), the layered optimizations above may still not suffice. Below are **extreme optimization methods that trade precision/features for speed**, ordered by aggressiveness:

```
Layer 6: Time compression (trade precision for speed)

  Merge multiple ticks of projectile motion into a single check:
  1. Accumulate N ticks of projectile displacement (N = 2~4)
  2. Run a single collision check along the longer segment
  3. Cost: may skip intermediate parts (higher tunneling risk)
  4. Use case: long-range projectiles (long flight time, low precision needed)

  Effect: N-fold fewer checks, lower precision (may miss small parts)

Layer 7: Distance LOD (degrade distant projectiles)

  Dynamically adjust detection precision by distance to nearest Group:
  - Distance < 500 m: full OBB check (highest precision)
  - Distance 500~2000 m: simplify to Group-level AABB check (hit damages a random part)
  - Distance > 2000 m: skip collision detection entirely ("probabilistic hit")

  Probabilistic hit check (distance > 2000 m):
    hitProbability = exp(-distance / 500) × weaponAccuracy
    if Random() < hitProbability:
      Pick a random part on target Group and apply damage
      Spawn hit VFX (deferred rendering)

  Effect: long-range projectile cost drops from O(n×m) to O(n), nearly identical visually

Layer 8: Spatial projection (dimensionality reduction)

  Reduce 3D collision detection to 2D:
  1. Choose a projection plane (e.g., XY plane, or plane perpendicular to battle main axis)
  2. Project all projectiles and parts onto that plane
  3. Perform 2D collision detection (AABB or Circle-Circle)
  4. Verify 2D hit candidates back in 3D

  Optimization: 2D checks are ~3–5x faster than 3D
  Cost: false positives (overlapping projections that miss in 3D), requiring 3D verification

  Advanced: axis-aligned projection choosing the axis with greatest entity separation

Layer 9: Monte Carlo sampling (probability instead of exactness)

  When projectile count is extreme (> 1000), replace exact detection with probabilistic simulation:
  1. Partition battlefield into cells; count projectile density and part area per cell
  2. Cell hit probability = projectile density × part area × weapon accuracy
  3. Generate hit events from probability, picking parts at random
  4. Completely skip per-projectile geometric checks

  Use case: barrage weapons, point-defense flak nets (exact projectile identity unnecessary)
  Cost: loses exact hit-position control; visual trails must be simulated

  Effect: O(n+m) complexity, nearly independent of projectile count

Layer 10: GPU parallelization (ultimate weapon)

  Offload collision detection to GPU:
  1. Upload projectile positions, velocities, target data to GPU memory
  2. Upload part OBB data to GPU memory
  3. Run collision detection in parallel using a Compute Shader
  4. Upload only changed data per frame (incremental updates)
  5. GPU returns hit list; CPU handles damage application and VFX

  Pros:
    - Can check tens of thousands of projectiles in a single frame
    - Frees CPU resources for other logic
  Cons:
    - Complex implementation (requires GPU programming)
    - Data transfer overhead (CPU ↔ GPU)
    - Limited Compute Shader support in the RimWorld engine

  Feasibility: Unity supports Compute Shaders; theoretically feasible, but RimWorld compatibility must be evaluated

Layer 11: Quantum tunneling (mystical optimization)

  Just kidding, this method does not exist.
```

**Use Cases and Trade-offs of Extreme Optimizations**

| Optimization Method | Use Case | Speedup | Precision Loss | Implementation Difficulty |
|---------------------|----------|---------|----------------|---------------------------|
| Time compression | Long-range projectiles | 2–4x | Medium | Low |
| Distance LOD | Large-scale battles | 10–50x | Low (far away) | Medium |
| Spatial projection | Flat battlefields | 3–5x | Low | Medium |
| Monte Carlo sampling | Barrage weapons | 100+x | High | High |
| GPU parallelization | Tens of thousands of projectiles | 100+x | None | Very high |

**Recommended Extreme Optimization Combination**

```
Large-scale battle (1000+ projectiles):

  Layer 1: Spatial hash broad-phase (filters 90% of projectiles)
  Layer 2: Distance LOD (degrades distant projectiles)
  Layer 3: Time compression (merges multiple ticks of checks)
  Layer 4: Monte Carlo sampling (probabilistic simulation for barrage weapons)

  Effect:
    - CPU overhead reduced 50–100x
    - Virtually indistinguishable visually
    - Moderate implementation complexity

  Not recommended:
    - GPU parallelization (too high cost, uncertain payoff)
    - Spatial projection (significant precision loss, non-trivial complexity)
```

**Performance Monitoring and Adaptive Switching**

```
Add performance monitoring to CombatManager:

PerformanceMonitor:
  - projectileCount: int              # Current active projectile count
  - detectionTimePerTick: float       # Collision detection time (ms)
  - averageHitsPerTick: float         # Average hits per tick

Adaptive optimization strategy:
  if projectileCount < 100:
    Use only basic optimizations (distance filter + Group AABB)
  elif projectileCount < 500:
    Enable spatial hash broad-phase + distance LOD
  elif projectileCount < 2000:
    Enable time compression (N=2) + Monte Carlo sampling
  else:
    Enable time compression (N=4) + Monte Carlo sampling + lower render framerate

Trigger conditions:
  - Detection time > 16ms (60fps frame budget) → automatically raise optimization level
  - Detection time < 5ms → automatically lower optimization level (restore precision)
```

## Combat Sub-Grid System: Current Implementation and Historical Approach

> ⚠️ **Implementation Status (Aligned 2026-08-05)**: The subsections retained below ("Why a Combat Sub-Grid Is Needed / Why 10km Cells / Implementation Approach / Detailed Implementation") describe an early proposal (`BattleSpatialGrid`: fixed array + bitmap + `StartBattle`/`EndBattle` lifecycle) that **has been superseded by the actual implementation `CombatGrid.cs`**. Treat the "Actual Implementation" subsection as authoritative; the old proposal is kept only as a reference for the performance analysis process.

### Actual Implementation: CombatGrid.cs (Current Solution)

> Code: [CombatGrid.cs](../SpatialIndexing/CombatGrid.cs) (persistent `GameComponent`, consistent with the "borderless combat" stance)

| Item | Old Proposal (Deprecated) | Current Implementation (CombatGrid.cs) |
|------|---------------------------|----------------------------------------|
| Lifecycle | Created/destroyed with StartBattle/EndBattle | Persistent `GameComponent`, lives with the world |
| Grid organization | Fixed 3D array + bitmap + activeShipCells | `Dictionary<int frameId, SystemGrid>` → `Dictionary<(cx,cy,cz), FineCell>`, borderless on-demand creation |
| Fine cell size | 10 km | 20,000 m (20 km) |
| Reference frame | None | `GetFrameId` unifies root planet/star reference frame (ships orbiting moons and ships orbiting planets share the same grid) |
| Ship registration | Single cell | Multi-cell registration across world AABB footprint (`CoverBox` closed interval 6-int, O(1) comparison), diff-based add/remove on position change |
| Projectile query | Projectile scans 3×3×3 neighbor cells | Projectile cell insertion + Slab traversal along path when crossing cells (up to 3 steps, prevents high-speed cell tunneling) |
| Collision pairs | Each projectile iterates neighbor cells | `EnumerateShipPairs` iterates ship coverage cells (decoupled from empty cell count), deduplicated with `pairScratch` |
| Empty cell reclamation | None | `DrainEmptyCells`: fast path trims 20% from queue head every 2 ticks + slow path full sweep every 600 ticks; `queuedEmpties` deduplication prevents bloat |
| Gravity calculation | Full per projectile per tick | Gravity source list cached per physicsTick |

**Key Design Points**:

- **Borderless**: Cells are created on demand and reclaimed after an empty-cell TTL (600 ticks); `CellCount` reflects actual occupancy and does not grow with world size.
- **Completeness guarantee**: Two overlapping ships always share at least one coverage cell (guaranteed by AABB footprint registration); projectiles crossing cells use Slab stepping so high speed does not skip cells.
- **Multi-cell coverage**: Normal ships cover at most 2×2×2=8 cells; giant ships cover more. Only the diff of coverage cells is added/removed when positions change.

### Why a Combat Sub-Grid Is Needed

```
Strategic Grid (1000 km granularity) vs. Combat Sub-Grid (10 km granularity)

Scenario: Two ships engage at 200 km separation, 30 parts each, battlefield volume ~200 km³

Strategic Grid:
  - Entire battlefield sits in a single cell (200km < 1000km)
  - GetNearby returns all parts (no pruning)
  - Projectile collision detection: n projectiles × 60 parts (full scan)

Combat Sub-Grid (10 km granularity):
  - Battlefield is partitioned into ~8000 cells (20 × 20 × 20)
  - Average cell holds only 0.0075 Groups
  - Projectile collision detection: n projectiles × activeShipCells (typically 5–20 Groups)
```

**Core value**: When combat involves many projectiles (100+), the combat sub-Grid reduces O(n×m) to O(n×k), where k is the size of `activeShipCells` (far smaller than m).

### Why 10 km Cells

```
Key decision rationale:

1. Controllable memory (200km³ battlefield):
   - 20×20×20 = 8000 cells
   - Array: 8000 × 8 bytes ≈ 64 KB
   - Bitmap: 8000 bits ≈ 125 bytes

2. Aligned with Strategic Grid:
   - Strategic Grid: 1000 km
   - 1000 / 10 = 100 (integer multiple)
   - Coordinate conversion: cellIndex = (int)posKm (direct truncation, no division)

3. Reasonable 27-cell coverage:
   - 27 cells = 3×3×3 = 30 km coverage range
   - Projectile speed 800 m/s → 800 m per tick → **crosses a cell only once every 12.5 ticks**
   - 30 km coverage far exceeds per-tick travel distance; no risk of missed hits

4. Stores Groups rather than parts:
   - Combat sub-Grid stores Groups (bounding boxes), not individual parts
   - Broad phase leads into Group-level AABB test; only hits enter part-level OBB tests
   - Avoids handling huge numbers of parts at the Grid layer

5. 1km cells are infeasible:
   - 200km battlefield requires 8,000,000 cells
   - Array ≈ 64 MB (unacceptable)

6. 50km cells are too coarse:
   - 27 cells cover 150 km; poor pruning effectiveness
   - Each cell may hold multiple Groups
```

### Combat Sub-Grid Implementation Approach

**Data Structure Design (Bitmap + Array Approach)**

```
BattleSpatialGrid:
  - cellSize: 10 km (fixed)
  - cells: CellData[] (fixed-size 3D array, zero GC)
  - occupancy: ulong[] (bitmap marking occupied cells for fast pruning)
  - activeShipCells: HashSet<(int,int,int)> (tracks occupied cells, only 5–20)

CellData:
  - ships: SpaceEntityGroup[] (4 pre-allocated slots)
  - count: byte (current actual count)

ProjectileInstance (new field):
  - cellIndex: int (cached current cell index, avoids per-tick recalculation)
```

**Coordinate Conversion (Aligned with Strategic Grid)**

```
Strategic Grid: 1000 km
Combat Sub-Grid: 10 km

Alignment: 1000 / 10 = 100 (integer multiple)

Coordinate conversion (in km):
  cx = (int)position.x    // Direct truncation, no division
  cy = (int)position.y
  cz = (int)position.z

1D index calculation (precomputed strides):
  const int Y_STRIDE = 200  // 200 cells/axis (-100km ~ +100km)
  const int X_STRIDE = 200 * 200
  index = (cx + 100) * X_STRIDE + (cy + 100) * Y_STRIDE + (cz + 100)
```

**Collision Detection Flow**

```
UpdateProjectiles():
  for each projectile in activeProjectiles:
    1. Get projectile's cached cellIndex (integer, no per-tick recalculation)
    2. Iterate activeShipCells (only 5–20, far fewer than scanning 27 cells):
         a. Integer check: whether projectile cell and ship cell are within 3×3×3 range (3 integer comparisons)
         b. Distance filter: (ship.position - proj.position).sqrMagnitude > maxRangeSqr → skip
         c. Direction filter: Dot(proj.direction, ship.position - proj.position) < 0 → skip
         d. Group-level AABB test (Slab algorithm, ~30 float ops)
         e. Hit → enter part-level OBB test → ApplyDamage → destroy projectile
    3. Update projectile position, check if it crossed a cell boundary:
         a. New cellIndex = ToCellIndex(newPos)
         b. If changed → update cache (only happens once every ~12.5 ticks)
```

**Combat Sub-Grid Lifecycle**

```
1. CombatManager.StartBattle() → create combat sub-Grid
   - Determine battlefield bounds (bounding box of all participating Groups expanded by 100km)
   - Create cells array (8000 cells, ~64 KB)
   - Place all participating Groups into their cells
   - Initialize activeShipCells

2. Per-tick update:
   a. Update all Group positions in combat sub-Grid (ships move slowly; every 5–10 ticks suffices)
   b. Collision detection (flow above)

3. CombatManager.EndBattle() → destroy combat sub-Grid and release memory
```

**Combat Sub-Grid Creation Conditions (Any One)**

```
1. Active projectile count > 50
2. Participating Group count > 4
3. Battlefield area > 5 km² (computed from bounding box of all Groups)
```

**Performance Comparison**

| Scenario | Without Combat Sub-Grid | With Combat Sub-Grid (10km) | Speedup |
|----------|-------------------------|-----------------------------|---------|
| 2 ships, 10 projectiles | ~1200 checks/tick | ~50 checks/tick | 24x |
| 4 ships, 50 projectiles | ~12000 checks/tick | ~250 checks/tick | 48x |
| 4 ships, 200 projectiles | ~48000 checks/tick | ~1000 checks/tick | 48x |
| 5 ships, 500 projectiles | ~150000 checks/tick | ~2500 checks/tick | 60x |

**Note**: The combat sub-Grid stores Groups (bounding boxes), not parts. After broad-phase filtering, Group-level AABB checks run; only hits proceed to part-level OBB checks.

### Conclusion: Recommended Implementation

```
Recommended approach:

1. MVP stage: implement combat sub-Grid (10km cells)
   - Moderate development cost
   - Meets all battle scales
   - Only 64 KB memory

2. Performance monitoring:
   - Add performance stats to CombatManager (checks per tick, duration)
   - Below threshold, skip combat sub-Grid and do full checks directly (small battles)

3. Future extension:
   - For close-range boarding (< 10km), nest a 100m local bitmap inside a 10km cell
   - Not implemented now; add when needed

Not recommended:
- Skipping the combat sub-Grid (bottleneck in large battles)
- Fixing CellSize to 1000 km (same as strategic Grid, loses combat-level pruning)
- Fixing CellSize to 1 km (200km battlefield requires 64 MB memory)
```

### Relationship to Existing SpatialGrid3D

```
Recommendation: Create a standalone BattleSpatialGrid class; do not inherit from SpatialGrid3D

Reasons:
  - SpatialGrid3D uses Dictionary for cells; we use a fixed array
  - SpatialGrid3D uses float division for coordinates; we use integer truncation
  - Standalone implementation is simpler and avoids modifying existing classes used elsewhere
```

### Combat Sub-Grid Detailed Implementation (C# Pseudocode)

**Core Data Structure Definitions**

```csharp
// Battlefield bounds (in km)
public struct BattleBounds
{
    public double minX, maxX;  // e.g., -100km ~ +100km
    public double minY, maxY;
    public double minZ, maxZ;
    
    public int GridSizeX => (int)((maxX - minX) / 10.0);  // e.g., 200 cells
    public int GridSizeY => (int)((maxY - minY) / 10.0);
    public int GridSizeZ => (int)((maxZ - minZ) / 10.0);
    public int TotalCells => GridSizeX * GridSizeY * GridSizeZ;  // e.g., 8000 cells
}

// Data per cell
public struct CellData
{
    public SpaceEntityGroup[] ships;  // 4 pre-allocated slots
    public byte count;                // Current actual count (usually 0 or 1)
    
    public void Initialize()
    {
        ships = new SpaceEntityGroup[4];  // Pre-allocate to avoid dynamic resizing
        count = 0;
    }
    
    public void AddShip(SpaceEntityGroup ship)
    {
        if (count < 4)
        {
            ships[count] = ship;
            count++;
        }
        else
        {
            // Should not trigger theoretically (ship span < 10km, max 1 ship per cell)
            // Log warning or expand array if it happens
        }
    }
    
    public void RemoveShip(SpaceEntityGroup ship)
    {
        for (int i = 0; i < count; i++)
        {
            if (ships[i] == ship)
            {
                ships[i] = ships[count - 1];  // Swap-remove with last element
                ships[count - 1] = null;
                count--;
                break;
            }
        }
    }
}

// Main combat sub-Grid class
public class BattleSpatialGrid
{
    // Constants
    private const double CELL_SIZE_KM = 10.0;  // 10 km cells
    private const double STRATEGIC_CELL_KM = 1000.0;  // Strategic Grid
    
    // Battlefield bounds
    private BattleBounds bounds;
    
    // Core data structures
    private CellData[] cells;           // Fixed-size 3D array (1D indexed)
    private ulong[] occupancy;          // Bitmap (marks occupied cells)
    private HashSet<(int, int, int)> activeShipCells;  // Set of occupied cells
    
    // Precomputed strides (for coordinate conversion)
    private int yStride;
    private int xStride;
    
    // Cached participating Group list (for fast iteration)
    private List<SpaceEntityGroup> allShips;
    
    // Initialization
    public void Initialize(BattleBounds bounds)
    {
        this.bounds = bounds;
        
        int totalCells = bounds.TotalCells;
        
        // Create array (zero GC, pre-allocated)
        cells = new CellData[totalCells];
        for (int i = 0; i < totalCells; i++)
            cells[i].Initialize();
        
        // Create bitmap (totalCells bits, ~125 bytes for 8000 cells)
        int bitmapSize = (totalCells + 63) / 64;  // 64 bits per ulong
        occupancy = new ulong[bitmapSize];
        
        // Create active cell set
        activeShipCells = new HashSet<(int, int, int)>();
        
        // Precompute strides
        yStride = bounds.GridSizeZ;  // Z-axis span
        xStride = bounds.GridSizeY * bounds.GridSizeZ;  // Y×Z
        
        // Participating ship list
        allShips = new List<SpaceEntityGroup>();
    }
    
    // Coordinate conversion: world coordinates → cell index (no division!)
    private int WorldToCellIndex(DVector3 posKm)
    {
        // Truncate to cell coordinates (relative to battlefield origin)
        int cx = (int)(posKm.x - bounds.minX);  // Direct truncation, no division
        int cy = (int)(posKm.y - bounds.minY);
        int cz = (int)(posKm.z - bounds.minZ);
        
        // Bounds clamp (prevent out-of-range)
        cx = Math.Clamp(cx, 0, bounds.GridSizeX - 1);
        cy = Math.Clamp(cy, 0, bounds.GridSizeY - 1);
        cz = Math.Clamp(cz, 0, bounds.GridSizeZ - 1);
        
        // 1D index calculation
        return cx * xStride + cy * yStride + cz;
    }
    
    // Coordinate conversion: cell index → cell coordinates
    private (int cx, int cy, int cz) CellIndexToCoord(int index)
    {
        int cz = index % bounds.GridSizeZ;
        int cy = (index / bounds.GridSizeZ) % bounds.GridSizeY;
        int cx = index / xStride;
        return (cx, cy, cz);
    }
    
    // Add ship to cell
    public void AddShip(SpaceEntityGroup ship)
    {
        DVector3 posKm = ship.Position / 1000.0;  // Convert to km (assuming meters)
        int cellIndex = WorldToCellIndex(posKm);
        
        // Add to cell array
        cells[cellIndex].AddShip(ship);
        
        // Update bitmap
        int bitIndex = cellIndex;
        occupancy[bitIndex / 64] |= (1UL << (bitIndex % 64));
        
        // Update active cell set
        var coord = CellIndexToCoord(cellIndex);
        activeShipCells.Add(coord);
        
        // Cache in ship list
        allShips.Add(ship);
    }
    
    // Remove ship from cell
    public void RemoveShip(SpaceEntityGroup ship)
    {
        DVector3 posKm = ship.Position / 1000.0;
        int cellIndex = WorldToCellIndex(posKm);
        
        // Remove from cell array
        cells[cellIndex].RemoveShip(ship);
        
        // If cell is now empty, update bitmap and active set
        if (cells[cellIndex].count == 0)
        {
            int bitIndex = cellIndex;
            occupancy[bitIndex / 64] &= ~(1UL << (bitIndex % 64));
            
            var coord = CellIndexToCoord(cellIndex);
            activeShipCells.Remove(coord);
        }
        
        // Remove from ship list
        allShips.Remove(ship);
    }
    
    // Update ship position (called when ship moves)
    public void UpdateShipPosition(SpaceEntityGroup ship, DVector3 oldPosKm, DVector3 newPosKm)
    {
        int oldIndex = WorldToCellIndex(oldPosKm);
        int newIndex = WorldToCellIndex(newPosKm);
        
        if (oldIndex != newIndex)
        {
            RemoveShip(ship);
            // Temporarily set position for AddShip
            ship.Position = newPosKm * 1000.0;
            AddShip(ship);
        }
    }
    
    // Query ships near a projectile
    public List<SpaceEntityGroup> GetNearbyShips(ProjectileInstance proj)
    {
        var result = new List<SpaceEntityGroup>();
        
        // Get projectile cell coordinates (from cached cellIndex)
        var projCoord = CellIndexToCoord(proj.cellIndex);
        
        // Iterate active cells (only 5–20)
        foreach (var shipCoord in activeShipCells)
        {
            // Integer check: within 3×3×3 range
            if (Math.Abs(shipCoord.cx - projCoord.cx) <= 1 &&
                Math.Abs(shipCoord.cy - projCoord.cy) <= 1 &&
                Math.Abs(shipCoord.cz - projCoord.cz) <= 1)
            {
                // In range: collect ships in this cell
                int shipIndex = shipCoord.cx * xStride + shipCoord.cy * yStride + shipCoord.cz;
                var cell = cells[shipIndex];
                
                for (int i = 0; i < cell.count; i++)
                    result.Add(cell.ships[i]);
            }
        }
        
        return result;
    }
    
    // Fast bitmap check (for pruning)
    public bool HasShipsNearCell(int cellIndex)
    {
        var coord = CellIndexToCoord(cellIndex);
        
        // Check bitmap of surrounding 27 cells
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    int cx = coord.cx + dx;
                    int cy = coord.cy + dy;
                    int cz = coord.cz + dz;
                    
                    // Bounds check
                    if (cx < 0 || cx >= bounds.GridSizeX ||
                        cy < 0 || cy >= bounds.GridSizeY ||
                        cz < 0 || cz >= bounds.GridSizeZ)
                        continue;
                    
                    int neighborIndex = cx * xStride + cy * yStride + cz;
                    int bitIndex = neighborIndex;
                    
                    // Bitmap check: 1 CPU cycle
                    if ((occupancy[bitIndex / 64] & (1UL << (bitIndex % 64))) != 0)
                        return true;  // Ship nearby
                }
        
        return false;  // No ships nearby
    }
}
```

**ProjectileInstance Extended Fields**

```csharp
public class ProjectileInstance
{
    // Existing fields
    public Vector3 position;          // Current position (Unity units, meters)
    public Vector3 prevPosition;      // Previous tick position (for segment check)
    public Vector3 velocity;          // Velocity vector
    public float damage;              // Damage value
    public float armorPenetration;    // Armor penetration value
    public WeaponDef weaponDef;       // Weapon definition
    public bool isActive;             // Whether active
    
    // New fields: combat sub-Grid related
    public int cellIndex;             // Cached cell index (avoids per-tick recalculation)
    public int ticksSinceLastUpdate;  // Ticks since last cell crossing (for stats)
    
    // Update position (called every tick, Euler integration)
    public void UpdatePosition(float deltaTime, BattleSpatialGrid grid, List<CelestialBody> gravitySources)
    {
        prevPosition = position;
        
        // Euler integration step 1: update velocity (affected by gravity)
        if (affectedByGravity && gravitySources != null)
        {
            Vector3 acceleration = CalculateGravity(position, gravitySources);
            velocity += acceleration * deltaTime;
        }
        
        // Euler integration step 2: update position
        position += velocity * deltaTime;

        // Check cell crossing (occurs ~once every 12.5 ticks)
        DVector3 posKm = new DVector3(position.x / 1000.0, position.y / 1000.0, position.z / 1000.0);
        int newIndex = grid.WorldToCellIndex(posKm);
        
        if (newIndex != cellIndex)
        {
            cellIndex = newIndex;
            ticksSinceLastUpdate = 0;
        }
        else
        {
            ticksSinceLastUpdate++;
        }
    }
    
    // Calculate gravitational acceleration at current position
    private Vector3 CalculateGravity(Vector3 pos, List<CelestialBody> sources)
    {
        Vector3 totalAccel = Vector3.zero;
        const float G = 6.674e-11f;  // Gravitational constant
        
        foreach (var body in sources)
        {
            Vector3 dir = body.position - pos;
            float distSq = dir.sqrMagnitude;
            if (distSq < 1e-6f) continue;  // Avoid division by zero
            
            float accel = G * body.mass / distSq;
            totalAccel += dir.normalized * accel;
        }
        
        return totalAccel;
    }
}
```

**Main Collision Detection Flow**

```csharp
public class CombatManager
{
    private BattleSpatialGrid battleGrid;
    private List<ProjectileInstance> activeProjectiles;
    private List<CelestialBody> activeGravitySources;  // Active gravity sources
    private PerformanceMonitor perfMonitor;
    
    // Update projectile collisions every tick
    public void UpdateProjectileCollisions()
    {
        perfMonitor.StartTimer("CollisionDetection");
        
        int totalChecks = 0;
        int aabbChecks = 0;
        int obbChecks = 0;
        int hits = 0;
        
        foreach (var proj in activeProjectiles)
        {
            if (!proj.isActive) continue;

            // Layer 1: bitmap broad-phase (quickly check for nearby ships)
            if (!battleGrid.HasShipsNearCell(proj.cellIndex))
            {
                // No ships nearby; skip collision checks, still update position (Euler integration, 1s step)
                proj.UpdatePosition(1.0f, battleGrid, activeGravitySources);
                continue;
            }
            
            // Layer 2: fetch nearby ships (iterates activeShipCells)
            var nearbyShips = battleGrid.GetNearbyShips(proj);
            
            foreach (var ship in nearbyShips)
            {
                totalChecks++;
                
                // Layer 3: Early Out (distance filter)
                float distSqr = (ship.Position - proj.position).sqrMagnitude;
                if (distSqr > proj.weaponDef.maxRange * proj.weaponDef.maxRange)
                    continue;  // Too far
                
                // Layer 3: Early Out (direction filter)
                Vector3 toShip = (ship.Position - proj.position).normalized;
                if (Vector3.Dot(proj.velocity.normalized, toShip) < 0)
                    continue;  // Projectile flying away
                
                // Layer 4: Group-level AABB test
                aabbChecks++;
                AABB shipAABB = GetGroupAABB(ship);
                if (!SegmentHitsAABB(proj.prevPosition, proj.position, shipAABB))
                    continue;  // Misses Group AABB
                
                // Layer 5: part-level OBB test
                obbChecks++;
                Ship3D ship3D = GetShip3D(ship);
                
                foreach (var part in ship3D.parts)
                {
                    if (!part.isActive) continue;
                    
                    OBB partOBB = GetPartOBB(part);
                    if (SegmentHitsOBB(proj.prevPosition, proj.position, partOBB))
                    {
                        // Hit!
                        hits++;
                        ApplyDamage(part, proj);
                        proj.isActive = false;
                        SpawnHitEffect(proj.position, part, proj.weaponDef);
                        break;  // One projectile can only hit one part
                    }
                }
                
                if (!proj.isActive) break;  // Projectile hit, skip remaining ships
            }
            
            // Update projectile position (Euler integration, 1s step)
            proj.UpdatePosition(1.0f, battleGrid, activeGravitySources);
            
            // Check projectile timeout
            if (proj.ticksSinceLastUpdate > proj.weaponDef.projectileLifetime * 60)
            {
                proj.isActive = false;
            }
        }
        
        perfMonitor.EndTimer("CollisionDetection");
        perfMonitor.RecordStats(totalChecks, aabbChecks, obbChecks, hits);
    }
    
    // Performance monitor
    private class PerformanceMonitor
    {
        private Dictionary<string, long> timers = new Dictionary<string, long>();
        
        public void StartTimer(string name)
        {
            timers[name] = System.Diagnostics.Stopwatch.GetTimestamp();
        }
        
        public void EndTimer(string name)
        {
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - timers[name];
            double ms = elapsed / (double)System.Diagnostics.Stopwatch.Frequency * 1000.0;
            
            // Log or display in UI
            if (ms > 1.0)
                Log.Warning($"CollisionDetection took {ms:F2}ms (optimization may be needed)");
        }
        
        public void RecordStats(int total, int aabb, int obb, int hits)
        {
            // Record to stats system
        }
    }
}
```

**Helper Functions: AABB and OBB Tests**

```csharp
// Group-level AABB retrieval
private AABB GetGroupAABB(SpaceEntityGroup group)
{
    Ship3D ship3D = GetShip3D(group);
    
    // Iterate all parts to compute merged AABB
    Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
    Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
    
    foreach (var part in ship3D.parts)
    {
        if (!part.isActive) continue;
        
        OBB obb = GetPartOBB(part);
        // Project the 8 vertices of the OBB into world coordinates
        for (int i = 0; i < 8; i++)
        {
            Vector3 vertex = obb.GetVertex(i);
            min = Vector3.Min(min, vertex);
            max = Vector3.Max(max, vertex);
        }
    }
    
    return new AABB(min, max);
}

// Part OBB retrieval
private OBB GetPartOBB(ShipPartInstance part)
{
    Ship3D ship3D = part.ship;

    // Get part OBB in ship local coordinates
    Vector3 localCenter = part.def.localPosition;
    Vector3 localSize = part.def.size;
    Quaternion localRotation = part.def.localRotation;

    // Transform to world coordinates
    Vector3 worldCenter = ship3D.transform.TransformPoint(localCenter);
    Quaternion worldRotation = ship3D.transform.rotation * localRotation;

    // Update precomputed fields (for collision optimization)
    part.worldCenter = worldCenter;

    // Compute bounding sphere radius (half diagonal)
    float maxDim = Mathf.Max(localSize.x, Mathf.Max(localSize.y, localSize.z));
    part.boundingRadius = maxDim * 0.866f;  // sqrt(3)/2 ≈ 0.866

    // Compute part world forward (for direction pre-filter)
    part.forward = worldRotation * Vector3.forward;

    return new OBB(worldCenter, localSize, worldRotation);
}

// Computed once on ShipPartInstance init; updated only when part transforms
public void InitializePart(ShipPartInstance part, Ship3D ship)
{
    // Load base data from def
    part.def = ...;
    part.ship = ship;
    part.isActive = true;

    // Initial precomputation
    GetPartOBB(part);  // Also updates worldCenter, boundingRadius, forward
}

// Segment-AABB intersection (Slab algorithm)
private bool SegmentHitsAABB(Vector3 p0, Vector3 p1, AABB box)
{
    Vector3 direction = p1 - p0;
    float length = direction.magnitude;
    direction /= length;  // Normalize
    
    float tMin = 0.0f;
    float tMax = length;
    
    // X-axis Slab
    if (Math.Abs(direction.x) < 1e-6f)
    {
        if (p0.x < box.min.x || p0.x > box.max.x)
            return false;
    }
    else
    {
        float t1 = (box.min.x - p0.x) / direction.x;
        float t2 = (box.max.x - p0.x) / direction.x;
        if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
        tMin = Math.Max(tMin, t1);
        tMax = Math.Min(tMax, t2);
        if (tMin > tMax) return false;
    }
    
    // Y-axis Slab (similar)
    // Z-axis Slab (similar)
    
    return true;
}

// Segment-OBB intersection
private bool SegmentHitsOBB(Vector3 p0, Vector3 p1, OBB obb)
{
    // Transform segment into OBB's local coordinate frame
    Vector3 localP0 = obb.WorldToLocal(p0);
    Vector3 localP1 = obb.WorldToLocal(p1);
    
    // Run AABB test in local space (OBB becomes AABB)
    AABB localAABB = new AABB(-obb.size / 2, obb.size / 2);
    return SegmentHitsAABB(localP0, localP1, localAABB);
}
```

**Edge Case Handling**

```csharp
// Projectile leaves battlefield bounds
public void CheckProjectileOutOfBounds(ProjectileInstance proj)
{
    DVector3 posKm = new DVector3(proj.position.x / 1000.0, proj.position.y / 1000.0, proj.position.z / 1000.0);
    
    if (posKm.x < battleGrid.bounds.minX || posKm.x > battleGrid.bounds.maxX ||
        posKm.y < battleGrid.bounds.minY || posKm.y > battleGrid.bounds.maxY ||
        posKm.z < battleGrid.bounds.minZ || posKm.z > battleGrid.bounds.maxZ)
    {
        proj.isActive = false;  // Out of bounds, destroy
    }
}

// Ship moves fast enough to cross multiple cells
public void HandleFastShipMovement(SpaceEntityGroup ship, DVector3 oldPos, DVector3 newPos)
{
    // Compute travel distance
    double dist = (newPos - oldPos).magnitude;
    
    if (dist > 10.0)  // Exceeds 10km (one cell)
    {
        // Linear interpolation to avoid skipping intermediate cells
        int steps = (int)(dist / 10.0) + 1;
        for (int i = 1; i <= steps; i++)
        {
            DVector3 interpPos = oldPos + (newPos - oldPos) * (i / (double)steps);
            battleGrid.UpdateShipPosition(ship, oldPos, interpPos);
            oldPos = interpPos;
        }
    }
    else
    {
        battleGrid.UpdateShipPosition(ship, oldPos, newPos);
    }
}

// Multiple ships in one cell (should not happen theoretically)
public void HandleMultipleShipsInCell(int cellIndex)
{
    CellData cell = battleGrid.cells[cellIndex];
    
    if (cell.count > 1)
    {
        Log.Warning($"Cell {cellIndex} contains {cell.count} ships; ship span may exceed expectation");
        
        // Still process normally, just with multiple ships in the cell
        for (int i = 0; i < cell.count; i++)
        {
            SpaceEntityGroup ship = cell.ships[i];
            // Normal collision detection...
        }
    }
}
```

**Memory Management**

```csharp
// Created at battle start
public void StartBattle(List<SpaceEntityGroup> participants)
{
    // Compute battlefield bounds (bounding box of all Groups expanded by 100km)
    BattleBounds bounds = CalculateBattleBounds(participants, 100.0);
    
    battleGrid = new BattleSpatialGrid();
    battleGrid.Initialize(bounds);
    
    // Place all participating ships into cells
    foreach (var ship in participants)
    {
        battleGrid.AddShip(ship);
    }
    
    activeProjectiles = new List<ProjectileInstance>();
}

// Destroyed at battle end
public void EndBattle()
{
    // Clear projectiles
    activeProjectiles.Clear();
    activeProjectiles = null;
    
    // Destroy combat sub-Grid
    battleGrid = null;  // Releases ~64 KB memory
}

// Battlefield bounds calculation
private BattleBounds CalculateBattleBounds(List<SpaceEntityGroup> participants, double marginKm)
{
    double minX = double.MaxValue, maxX = double.MinValue;
    double minY = double.MaxValue, maxY = double.MinValue;
    double minZ = double.MaxValue, maxZ = double.MinValue;
    
    foreach (var ship in participants)
    {
        DVector3 posKm = ship.Position / 1000.0;
        minX = Math.Min(minX, posKm.x);
        maxX = Math.Max(maxX, posKm.x);
        minY = Math.Min(minY, posKm.y);
        maxY = Math.Max(maxY, posKm.y);
        minZ = Math.Min(minZ, posKm.z);
        maxZ = Math.Max(maxZ, posKm.z);
    }
    
    // Expand bounds
    minX -= marginKm;
    maxX += marginKm;
    minY -= marginKm;
    maxY += marginKm;
    minZ -= marginKm;
    maxZ += marginKm;
    
    // Ensure 10km alignment (integer cells)
    minX = Math.Floor(minX / 10.0) * 10.0;
    maxX = Math.Ceiling(maxX / 10.0) * 10.0;
    minY = Math.Floor(minY / 10.0) * 10.0;
    maxY = Math.Ceiling(maxY / 10.0) * 10.0;
    minZ = Math.Floor(minZ / 10.0) * 10.0;
    maxZ = Math.Ceiling(maxZ / 10.0) * 10.0;
    
    return new BattleBounds(minX, maxX, minY, maxY, minZ, maxZ);
}
```

### Ray: Collect All Parts Along the Ray Path

```
List<(ShipPartInstance part, float t)> GetPartsAlongRay(Vector3 origin, Vector3 direction, float maxRange):
  // Iterate over all parts of target Ship3D
  // Intersect ray with each part's OBB
  // Sort by t (fraction from origin to hit point): small t → near, large t → far
  // Return sorted hit list
```

### Missile/Drone: Point vs. OBB

Terminal-phase speed is relatively slow (max 800 Unity/s, ~8m/tick), and part sizes are typically > 1m, so point detection suffices (no segment intersection required).

---

## Damage and Visual Feedback

### Hit VFX (by Weapon Type)

| Weapon Type | Hit VFX | Implementation |
|-------------|---------|----------------|
| Projectile | Impact flash + sparks + crater | Particle system + dynamic Mesh |
| Ray | High-temperature flash at impact + through-and-through scorch | Particle system + material color shift |
| Missile | Explosion fireball + thick smoke + scattered debris | Particle system + debris physics |
| Drone | Explosion + firing VFX (until impact) | Particle system + beam lines |

### Part Status Visuals

```
ShipPartInstance.hp ratio → visual representation:
  hp > 70%  → normal material
  hp 30~70% → discolored (scorched / cracked texture)
  hp < 30%  → flickering + smoke particles
  hp ≤ 0    → part disappears / replaced with wreckage model
```

### Projectile Trail

As a projectile travels, it leaves a fading chain of luminous dots/lines along its path, implemented via `TrailRenderer` or `LineRenderer`.

---

## Integration with Existing Systems

### Integration with Ship3D

```
SpaceEntityGroup → Ship3D association:
  - SpaceEntityGroup.CustomData["Ship3D"] = Ship3D instance
  - Or add shipData: Ship3D field on SpaceEntityGroup

Combat Manager looks up Ship3D via GroupId:
  - Fetch part OBB list
  - Update part HP
  - Remove destroyed parts
```

### Integration with MissileGroup / DroneGroup

```
Missiles/drones build on the existing SpaceEntityGroup architecture:
  - On launch, register a new Group in SpaceGameComp
  - Group receives Tick physics updates (orbital maneuvers)
  - Group carries combat data via CustomData["MissileData"]
  - On hit or self-destruct, remove Group from SpaceGameComp

Differences from normal Groups:
  - MissileGroup has no Faction (not treated as an interactable entity)
  - MissileGroup collider box is much smaller than a normal ship's
  - MissileGroup can fly near any Group (including allies)
  - MissileGroup trajectory calculation reuses NBodyIntegrator (gravity effects)
```

### Integration with SpaceBattleView3D

```
New rendering elements in Window_SpaceBattleView3D:
  1. Projectiles: small glowing spheres / trail segments
  2. Rays: gradient beam from weapon mount to hit point (1 tick)
  3. Missile/drone swarms: small triangles or arrows, trail particles
  4. Hit VFX: particle systems (distinct per weapon type)
  5. Part damage visuals: discoloration, smoke, shattering
  6. Muzzle flash: firing flare particles

Data sync:
  - activeProjectiles → projectile rendering
  - activeMissileGroups → missile/drone rendering
  - Ship3D.parts → part status visuals
```

### Relationship to the Orbital System

```
Combat can run independently of the orbital system:
  - Combat occurs between SpaceEntityGroups
  - Projectile coordinates directly use Unity world coordinates
  - Ships maintain orbital motion during combat (ballistics already account for relative velocity)

Or:
  - Switch to "combat orbit mode" when entering combat
  - Relative ship velocity zeroes out (shared orbit)
  - Combat proceeds in a local reference frame
  - Restore original orbits after combat ends
  
Design choice: use the latter simplification initially (relative-position combat).
```

---

## Detailed Design of the Four Weapon Types

Weapons are divided into four categories by attack method and behavior; **each category has completely different physics and hit detection**.

---

### 1. Projectile

The most common kinetic weapon. A projectile is a moving point mass affected by gravitational fields along its ballistic trajectory.

```
Projectile behavior:
  - Has initial velocity and direction; uncontrolled after launch
  - Trajectory affected by gravity of all celestial bodies passed (reuses NBodyIntegrator)
  - Dissipates on timeout without hitting a target
  - Hit → one-time damage

Projectile hit detection (every tick):
  - Method: point vs. OBB (segment intersection prevents high-speed tunneling; see Collision Detection section)
  - On hit: call ApplyDamage
  - On miss: projectile dissipates (deals no damage)

Projectile damage application:
  - ApplyDamage(part, proj)
  - Deals full damage on hit; no inverse-square falloff

Special projectile mechanic (future):
  - Space debris: whenever a projectile misses/flies by within a threshold distance of a target, spawn a space debris hazard at the flyby location
  - When debris density exceeds threshold → affects orbits and damages passing ships
  - Managed by a separate SpaceDebrisManager (future Phase)
```

---

### 2. Ray (Beam/Ray)

Directed-energy weapon; arrives instantaneously and performs **layer-by-layer damage resolution** along its path.

**Rays are much simpler than projectiles**:
  - No flight time (instant hit, no per-tick position update)
  - No gravity effect (straight line, no Euler integration)
  - No collision detection loop (single ray test collects all hit parts)
  - No object pool needed (instant resolution, no runtime instance stored)
  - Needs only: origin + direction + distance → collect hit parts → ApplyDamage

```
Ray behavior:
  - Instant arrival (no flight time)
  - Straight-line trajectory (unaffected by gravity or medium)
  - Power decays with distance (inverse-square law)
  - Evaluates hit parts sequentially along the ray from near to far

Ray power attenuation:
  damageAtDistance(d) = damageAtReference / (d / referenceDistance)²
  i.e.: double distance → 1/4 damage

Ray hit detection (layer-by-layer penetration):
  1. Cast ray from weapon mount toward target direction
  2. Collect all parts intersected by the ray (sorted near → far)
  3. Apply damage to the first part (damage × attenuation factor)
  4. If it penetrates (armorPenetration > part armor):
     a. Propagate damage to the second part
     b. If penetration remains → continue propagating
  5. Stop when penetration is exhausted or all parts are processed

  Penetration formula:
    remainingPen = armorPenetration - partArmorValue
    if remainingPen > 0 → can penetrate next layer
    After penetration, damage × attenuation factor (simulates beam dispersion)

Ray visual:
  - Draw a line segment from weapon mount to farthest hit point (or max range)
  - Material: bright gradient (bright near, dim far)
  - Duration: 1 tick (instantaneous)
  - Add flash particles at hit point
```

---

### 3. Missile

Guided munition, essentially a **`SpaceEntityGroup` with its own orbit**, capable of swarm operations.

```
Missile behavior:
  - Forms a new Group (MissileGroup) upon launch
  - Like normal Groups, MissileGroup accepts orbital commands and maneuver planning
  - When MissileGroup enters the target's "engagement distance" (e.g., 50m):
    → Missiles break off normal orbit and switch to terminal phase
    → Accelerate straight toward target's current position (terminal speed)
    → No further maneuvering; locked onto target position

Missile Group structure:
  MissileGroup:
    - ParentGroupId: launching Group ID (for friend-or-foe attribution)
    - TargetGroupId: target Group ID
    - Phase: EnRoute | Terminal | Impacted
    - MissileCount: number of missiles in this Group (1 or many)
    - FuelRemaining: remaining fuel (self-destructs if exhausted before hit)

Missile hit detection:
  - When any missile enters a target part OBB → triggers hit
  - Hit detection: during terminal phase, each missile coordinate vs. target part OBB
  - On hit → ApplyDamage → destroy that missile
  - All missiles hit or self-destruct → remove MissileGroup from SpaceGameComp

Missile traits:
  - Interceptable: other weapons hitting members of MissileGroup destroy missiles
  - Hard to evade: straight acceleration in terminal phase, short intercept window
  - Suited for saturation attacks

Value of the Group architecture:
  A MissileGroup can contain one missile or dozens.
  Reusing the Group system lets missiles accept complex maneuver orders like normal ships,
  e.g., "route around asteroid belt," "blanket saturation attack," or "staggered wave strikes."
```

---

### 4. Drone

Armed miniature spacecraft, essentially a **missile Group capable of firing autonomously**.

```
Drone behavior:
  - Flies as an independent Group just like a missile
  - Outside engagement distance: accepts mothership orders and holds formation
  - After entering engagement distance:
    → Flies toward target (similar to missile terminal phase)
    → Simultaneously fires onboard weapons at target (close-range fire)
    → Rams target → triggers impact hit

Key differences: Drone vs. Missile:
  - Missile: unarmed in terminal phase, pure impact damage
  - Drone: continuous fire + ramming in terminal phase (dual damage sources)
  - Drone requires its own WeaponDef

Drone Group structure:
  DroneGroup:
    - Inherits all fields from MissileGroup
    - weapons: List<WeaponInstance> (onboard weapons)
    - weaponsEngageRange: distance threshold to activate weapons after approaching target
    - IsWeaponsActive: bool

Drone hit detection:
  1. Weapon hits: same as normal weapons (see Projectile/Ray detection)
  2. Impact hit: Group coordinates enter target OBB → triggers impact damage
  3. Both stack (softened by gunfire, then finished by impact)
```

---

## Mapping Weapon Types to Combat Flow

```
FireWeapon(attacker, target):
  1. Iterate over all WeaponInstance on attacker
  2. Dispatch by weapon type:

  [Projectile]
    - Off cooldown, not overheated → spawn ProjectileInstance
    - Compute lead (accounting for relative velocity)
    - Compute dispersion (accuracyRadius)
    - Launch: projectile.velocity = (aimPoint - weaponPos).normalized × speed
    - Track projectile flight in activeProjectiles

  [Ray]
    - Off cooldown, not overheated → execute ray detection immediately
    - Raycast: cast from weapon mount toward target direction
    - Collect all intersected parts
    - ApplyDamage + penetration propagation near → far
    - Display ray visual effect (1 tick)
    - Set cooldown

  [Missile/Drone]
    - Off cooldown, not overheated → spawn new MissileGroup / DroneGroup
    - Initial orbit: inherit mothership position + initial velocity toward target
    - Orbital maneuver: fly toward predicted target intercept point
    - Register in SpaceGameComp.activeGroups (receives Tick)
    - Monitor Group state: engagement distance → terminal phase → hit/self-destruct

  3. If overheatCounter ≥ overheatThreshold → enter overheated state
```

---

## Weapon Type Design (Recommended MVP Implementation Order)

### Phase 1: Projectile (Simplest)

```
Railgun:
  - Has flight time, requires lead calculation
  - Point vs. OBB collision detection
  - High single-shot damage, low fire rate
  - Ideal baseline debugging weapon for MVP
```

### Phase 2: Ray (Second Simplest)

```
Laser Cannon:
  - Instant arrival, no flight time
  - Layer-by-layer ray penetration check
  - Inverse-square falloff
  - Visual laser flicker VFX
```

### Phase 3: Missile (Reuses Existing Group System)

```
Missile Salvo:
  - Reuses SpaceEntityGroup orbital maneuver capability
  - Engagement distance triggers terminal acceleration
  - MissileGroup can hold multiple missiles (reason for Group design)
  - No longer controlled by mothership after launch; executes intercept trajectory independently
```

### Phase 4: Drone

```
Drone:
  - Extends missile with onboard weapon system
  - Fires while flying in terminal phase
  - More complex than missiles; suited as final weapon type
```

---

## Future Direction: Three-Tier Simulation for Borderless Combat

Core constraint of borderless combat: **combat is possible everywhere in the world, but full-precision simulation costs prohibit full precision everywhere**. The solution is "precision tiering" — full precision is a cost, abstraction is the default, and player presence upgrades precision.

### Three-Tier Simulation (Regional LOD)

| Tier | Scope | Precision | Cadence |
|------|-------|-----------|---------|
| Tier 0 | Within player view | Part OBB, per-projectile, per-tick physics | Every tick |
| Tier 1 | Nearby region | Group AABB, weapon-level resolution (DPS × hit rate × relative velocity window) | Every N ticks |
| Tier 2 | Distant / no player | Statistical abstraction (expected damage rate, event-driven resolution) | Low frequency / event-driven |

**Transition rules**: Entities **migrate gradually** between tiers (no instant snap, avoiding pops); when the player approaches, entities "land" from abstraction into full precision. Each entity requires a "precision tier" field.

**Reference**: X4: Foundations' Zone simulation LOD — player's current Zone runs at full precision, adjacent zones downscale frequency, distant zones evolve via coarse state. This project's three-layer grid (1000km strategic cell / 20km combat fine cell / part OBB) already provides spatial LOD; what is missing is **temporal LOD**.

### Regional Time Dilation (TiDi)

Inspired by EVE Online's Time Dilation: when load exceeds budget, slow down the simulation timestep of the **affected region** proportionally (e.g., 10% rate), ensuring all systems inside that region slow in lockstep without inter-system drift.

- Integration point: add a "regional multiplier" dimension to `TimeScaleManager` (supported directly by the existing physics tick system).
- Difference from global slow-mo: only high-load regions slow down; distant regions maintain normal cadence.

### Interest Sets (Interest Management)

MMO/distributed-systems Interest Management idea: each entity maintains "what it needs to know precisely" (what sees it, what attacks it, what it attacks); everything else receives summaries. In single-player, its role is **deciding which entities enter full precision and which stay abstract**:

- Only Group pairs that are **hostile AND mutually within weapon range** enter per-projectile simulation.
- `CombatGrid`'s AABB coverage cells are already an embryonic form of "spatial relevance," onto which an "engagement interest set" can be layered.

### Determinism

Baseline requirement for continuous world simulation: damage resolution order and AI decision order must be bound to tick (RNG seed = f(tick)), otherwise replays, saves, and future multiplayer break. See the existing test direction under `ThreadSafety/`.

### Architectural Corollaries (Requirements on Existing Systems)

1. Combat needs no StartBattle/EndBattle — **engagement detection** (hostiles entering range) + **resolution scheduling** (precision set by relevance tier) are two persistent subsystems.
2. **Emergent encounters replace spawners**: faction AI decides intent (raiding/patrolling/blockading supply lines); encounters are the natural result of conflicting intents — faction systems and combat are two sides of the same system.
3. Combat ends leaving no "battlefield"; wreckage remains in the world (wreck salvage and logistics constraints follow naturally).

---

## Combat AI Design (Baseline)

### Behavior State Machine

```
Idle ──(enter engagement range)──→ Defensive
Defensive ──(target locked)──→ Aggressive
Aggressive ──(HP < 30%)──→ Evasive
Evasive ──(disengage/recover)──→ Defensive
```

### State Behaviors

| State | Behavior |
|-------|----------|
| Idle | No combat action; continue orbital motion |
| Defensive | Face target, slowly adjust attitude, return fire only |
| Aggressive | Close distance at full thrust, fire all weapons |
| Evasive | Random lateral maneuvers, cease fire, attempt to open distance |

### Target Priority

```
1. Enemies currently attacking self
2. Lowest-HP enemies
3. Nearest enemies
4. Enemies with the most parts (highest threat)
```

---

## Implementation Roadmap

### Phase 0: Technical Spike ✅ (Completed)
- 3D popup rendering ✅
- Ship assembly system ✅
- Space battle view ✅

### Phase 1: Minimal Combat Loop (Projectile → Hit → Damage)

**Goal**: Fire a projectile from one ship, hit another ship, and see part HP decrease.

```
New:
  - WeaponDef (XML definition: laser cannon)
  - ProjectileInstance (runtime projectile data)
  - CombatManager (combat manager, SpaceGameComp sub-component)
  - Projectile Mesh generation (small glowing sphere)
  - Projectile position update + collision detection (point vs. OBB)
  - Part HP update → visual discoloration feedback
  - WeaponInstance (weapons mounted to Group)

Modified:
  - Window_SpaceBattleView3D → render projectiles
  - ShipPartInstance → add armor value field
```

**Estimated effort**: 3–5 days

### Phase 2: Weapon Diversity + Accuracy System

```
New:
  - Railgun (lead calculation)
  - Rapid-fire cannon (dispersion mechanic)
  - Turret rotation tracking
  - Weapon overheat system
  - Firing VFX (muzzle flash, trail)

Modified:
  - Upgrade collision detection to segment intersection (anti-tunneling)
  - Ballistic lead calculation
```

**Estimated effort**: 2–3 days

### Phase 3: Combat AI + Boarding Entry

```
New:
  - Basic AI state machine
  - Automatic target selection
  - Combat maneuvers (lateral drift, range control)
  - Part destruction → Map damage sync
  - Boarding button: enter the Map of a damaged compartment

Modified:
  - Add combatState to SpaceEntityGroup
  - Boarding UI
```

**Estimated effort**: 3–4 days

### Phase 4: Full Feature Set

```
New:
  - Missile weapons (homing trajectory)
  - Point-defense interception system
  - Shield system
  - Explosion VFX + debris
  - Combat resolution (kill confirmation)
  - Wreckage salvage
  - Combat SFX (RimWorld style)
```

---

## Non-Interference with Existing Systems

- **Orbital system**: Projectiles reuse `NBodyIntegrator` gravity calculation; missiles/drones are `SpaceEntityGroup` instances and naturally fit the orbital system; rays are fully independent.
- **Ship assembly**: Combat only reads `Ship3D.parts` HP and does not modify assembly logic.
- **Save system**: Runtime combat data (projectiles, missile Groups) is transient and not serialized to saves.
- **RimWorld Maps**: Syncing part damage to Maps uses a new callback and does not alter existing Map logic.

---

## Risks and Considerations

| Risk | Impact | Mitigation |
|------|--------|------------|
| Projectile collision performance | Many projectiles × many parts → slowdown | Spatial hash pruning, cap projectiles per tick |
| High-speed projectile tunneling | Fast projectiles skip parts across ticks | Segment intersection instead of point checks |
| Ray layer-by-layer penetration cost | Single ray may traverse all parts | Optimize ray-OBB intersection; keep part counts ≤ a few dozen |
| Missile Group count explosion | Large missile salvos spike SpaceGameComp Group count | Cap missile capacity per ship; remove impacted/expired missiles promptly |
| Orbital drift during combat | Relative velocity separates ships rapidly | Lock relative orbits during combat (or enter "combat mode") |
| Overly complex AI | Schedule overrun | MVP implements return-fire only; iterate incrementally |
| Multi-Map performance | Combat inside multiple compartments simultaneously | Downscale tick rate on unmanned Maps (existing plan) |

---

## Future Extension: Electronic Warfare GPU Compute (Lowest Priority)

**Priority note**: Electronic warfare (EW) is not planned for MVP. This section is strictly a technical reserve for future expansion.

### Why Electronic Warfare Suits GPUs

```
Comparison:

| Scenario | Workload | Parallelism | Serial Dependency | GPU Speedup | Worth It |
|----------|----------|-------------|-------------------|-------------|----------|
| EW signal matrix | 100,000+ | High (fully independent) | None | 94–98x | Very much |
| EW coverage grid | 600,000+ | High (fully independent) | None | 98x | Very much |
| Combat collision | 2,500 | Medium | High (serial damage) | Limited by seriality | No |

Core reasons:
  1. Massive workload (sources × targets matrix = 100,000+)
  2. Fully independent (signal A on target X does not affect signal B on target Y)
  3. Negligible transfer overhead (30 μs / 50,000 μs = 0.06%)
  4. Batchable (compute every N ticks; tolerates latency)
```

### Approach A: Signal Strength Matrix Calculation

```
Scenario: 100 signal sources (radars, comm nodes) × 1000 targets (ships, wrecks)

Data structures (NativeArray, zero GC):
  public struct SignalSourceData {
    public Vector3 position;
    public float basePower;       // Base power (MW)
    public float frequency;       // Frequency
    public float bandwidth;       // Bandwidth
    public Vector3 direction;     // Signal direction (directional antenna)
    public float beamWidth;       // Beam width (degrees)
    public int sourceId;
  }

  public struct TargetData {
    public Vector3 position;
    public float stealthFactor;   // Stealth coefficient (0–1)
    public float reflectivity;    // Reflectivity (radar cross-section)
    public int targetId;
  }

  public struct SignalStrengthMatrix {
    public int sourceId;
    public int targetId;
    public float strength;        // Signal strength (dB)
    public float detectionProb;   // Detection probability
  }

GPU Job (compute strength from all sources to all targets in parallel):
  [BurstCompile]
  public struct SignalCalculationJob : IJobParallelFor {
    [ReadOnly] public NativeArray<SignalSourceData> sources;  // 100 items
    [ReadOnly] public NativeArray<TargetData> targets;        // 1000 items
    public NativeArray<SignalStrengthMatrix> matrix;          // 100 × 1000 = 100,000 elements

    public void Execute(int index) {
      int sourceIndex = index / targets.Length;
      int targetIndex = index % targets.Length;

      var source = sources[sourceIndex];
      var target = targets[targetIndex];

      // Compute distance and direction
      Vector3 direction = target.position - source.position;
      float distance = direction.magnitude;

      // Signal strength (inverse-square falloff)
      float distanceFactor = Pow(distance / 1000f, 2);
      float powerFactor = source.basePower / distanceFactor;

      // Beam directivity (directional antenna gain)
      float angle = Angle(source.direction, direction);
      float beamFactor = Cos(angle / source.beamWidth * PI / 180);
      if (beamFactor < 0) beamFactor = 0;

      // Stealth effect
      float stealthFactor = target.stealthFactor;

      // Final signal strength
      float strength = powerFactor * beamFactor * stealthFactor;

      // Convert to dB (logarithmic scale)
      float strengthDb = Log10(strength) * 10;

      // Detection probability (based on threshold)
      float threshold = 50;
      float detectionProb = Clamp01((strengthDb - threshold) / 20);

      // Write result matrix
      matrix[index] = new SignalStrengthMatrix {
        sourceId = source.sourceId,
        targetId = target.targetId,
        strength = strengthDb,
        detectionProb = detectionProb
      };
    }
  }

Performance estimate:
  - 100 sources × 1000 targets = 100,000 calculations
  - Single-threaded CPU: ~50,000 μs (50 ms)
  - Parallel GPU: ~500 μs
  - Transfer overhead: ~30 μs
  - Total GPU time: ~530 μs
  - Speedup: ~94x

Invocation policy:
  - Compute every 5 ticks (signal strength changes slowly; tolerates latency)
  - Keep target data resident on GPU (transfer position updates only)
  - Keep source data resident on GPU (transfer power/frequency changes only)
```

### Approach B: Electronic Warfare Coverage Grid (Real-Time Visualization)

```
Scenario: (20+10+30) sources × 10,000 grid points = 600,000 calculations

Uses:
  - Real-time EW coverage visualization (radar coverage map, jamming zones)
  - UI display of "signal strength in current area"
  - Decision aid (fleet commander views coverage heatmap)

Data structure:
  public struct EWGridPoint {
    public Vector3 position;
    public float radarCoverage;    // Radar coverage strength (0–1)
    public float jamCoverage;      // Jamming strength (0–1)
    public float comCoverage;      // Comms coverage strength (0–1)
  }

GPU Job (compute coverage strength at each grid point):
  [BurstCompile]
  public struct EWGridCalculationJob : IJobParallelFor {
    [ReadOnly] public NativeArray<SignalSourceData> radarSources;  // 20 items
    [ReadOnly] public NativeArray<SignalSourceData> jamSources;    // 10 items
    [ReadOnly] public NativeArray<SignalSourceData> comSources;    // 30 items
    public NativeArray<EWGridPoint> grid;                          // 10,000 grid points

    public void Execute(int gridIndex) {
      var point = grid[gridIndex];

      // Radar coverage strength (sum all radars)
      float radarCoverage = 0;
      foreach (var radar in radarSources) {
        float distance = Distance(point.position, radar.position);
        float strength = radar.basePower / Pow(distance / 1000f, 2);
        radarCoverage += strength;
      }
      radarCoverage = Clamp01(radarCoverage / 100);

      // Jamming strength (sum all jammers)
      float jamCoverage = 0;
      foreach (var jam in jamSources) {
        float distance = Distance(point.position, jam.position);
        float strength = jam.basePower / Pow(distance / 1000f, 2);
        jamCoverage += strength;
      }
      jamCoverage = Clamp01(jamCoverage / 50);

      // Comms coverage strength
      float comCoverage = 0;
      foreach (var com in comSources) {
        float distance = Distance(point.position, com.position);
        float strength = com.basePower / Pow(distance / 1000f, 2);
        comCoverage += strength;
      }
      comCoverage = Clamp01(comCoverage / 30);

      // Update grid point
      point.radarCoverage = radarCoverage;
      point.jamCoverage = jamCoverage;
      point.comCoverage = comCoverage;
      grid[gridIndex] = point;
    }
  }

Performance estimate:
  - 600,000 calculations
  - Single-threaded CPU: ~300,000 μs (300 ms)
  - Parallel GPU: ~3,000 μs
  - Transfer overhead: ~50 μs
  - Total GPU time: ~3,050 μs
  - Speedup: ~98x

Invocation policy:
  - Compute every 10 ticks (visual aid; tolerates latency)
  - Keep grid data resident on GPU (read back only to render heatmap)
```

### Comparison with the Combat System

```
Why electronic warfare suits GPU while combat does not:

Combat system:
  - Small workload (500 projectiles × 5 ships = 2500)
  - Has serial dependencies (part state mutates on hit, projectile destroyed)
  - High relative GPU transfer cost (30 μs / 100 μs = 30%)
  → Limited speedup (serial dependency); not worth it

Electronic warfare:
  - Huge workload (100 sources × 1000 targets = 100,000)
  - No serial dependencies (signal strengths are fully independent)
  - Tiny relative GPU transfer cost (30 μs / 50,000 μs = 0.06%)
  → Massive speedup (94–98x); very worthwhile

Priority order:
  1. Combat sub-Grid (complete)
  2. Orbital dynamics multithreading (prioritize)
  3. EW GPU compute (future extension, after EW system exists)
  4. Combat system multithreading (not worth it)
```

### Recommended Implementation Timing

```
Phase plan:
  MVP: do not implement EW; keep technical design in reserve
  Phase 2: implement basic EW system (CPU version)
  Phase 3: EW GPU optimization (when workload becomes a bottleneck)

Trigger conditions:
  - Signal sources > 50
  - Targets > 500
  - CPU compute time > 10 ms
  → At this point GPU optimization yields major gains

Compatibility evaluation:
  - Test Compute Shader support in RimWorld's Unity version
  - Prefer Unity Job System + Burst (CPU parallelism) first
  - Keep Compute Shaders as the ultimate option
```
