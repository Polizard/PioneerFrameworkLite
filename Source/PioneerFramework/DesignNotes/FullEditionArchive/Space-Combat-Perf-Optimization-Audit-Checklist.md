> [English Translation](#english-translation)

# 太空战斗性能优化 - 审计清单

> 审计日期：2026-08-04
> 审计范围：太空战相关算法（CombatManager / CombatGrid / TargetingSystem / ProjectileInstance / SpaceEntityGroup / SpaceEntity / SpaceGameComp 战斗路径）
> 目的：评估"航天器多格占用"方案的性能压力，找出战斗循环中的性能优化空间，逐项讨论后落地

---

## 结论摘要

1. **多格注册本身便宜**（一次性注册 + 射弹查询反而受益），**真正的固定开销来自"每 2 tick 全量重算 + 全量比较"**——即使船完全没跨格。
2. 战斗循环存在两类问题：
   - **GC 分配洪水**：每 2 tick 恒定分配 List/HashSet（武器重建、覆盖格列表、pair 去重、Morton 查询缓冲）；
   - **重复计算**：同一 tick 内圆轨位置被重复算 4~6 次（每次含 Cos/Sin + 天体字典链）。
3. 按性价比排序，前 4 项（per-tick 位置缓存 / 武器脏标记 / 覆盖格盒体化 / scratch 集合复用）预计可把每 tick 分配次数降一个数量级、重复计算减少约 70%。

---

## 一、多格占用的成本分析（核心关切）

### 现状

`CombatGrid.AddShip` 把船注册到其世界 AABB 覆盖的所有细网格格（20km/格），`shipCoveredCells` 记录每艘船的覆盖格列表。

### 成本拆解

| 环节 | 频率 | 成本 | 结论 |
|------|------|------|------|
| `AddShip` 注册 | 1 次/船 | AABB 计算 + 格枚举 | 可忽略 |
| 射弹查询命中 | 每射弹 | DDA 第一步即命中（船注册在全部覆盖格），`projectileQueryResults` HashSet 去重 | **收益**：跨格船不漏检，多格是高速射弹隧穿防护的前提 |
| `UpdateShipPosition` | **每 2 tick × 每艘移动船** | 重算 `GetGroupWorldBounds` + `CoverCells`（分配 List）+ `CellsEqual`（O(k²) Contains） | **主要固定开销**：与是否跨格无关 |

### 关键问题

- [CombatGrid.cs L136-L190](file:///d:/PioneerFramework/Source/PioneerFramework/SpatialIndexing/CombatGrid.cs#L136-L190) `UpdateShipPosition`：每 2 tick 无条件全量重算。母舰覆盖 40 格 → 每次 1600 次元组比较 + 1 个 List 分配。
- [CombatManager.cs L114-L162](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L114-L162) `SyncAllShipsToGrid`：每 2 tick 新建 `HashSet<int>`、对所有船调 `GetGroupPos`，仅为判断"是否跨格"服务，属于"为更新而更新"。

---

## 二、五大热点（按严重度排序）

### 热点 1：`UpdateWeapons` 每 2 tick 全量重建武器列表（最大 GC 元凶）

- **位置**：[CombatManager.cs L666-L695](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L666-L695)
- **问题**：每 2 tick 为**每个 group** `new List<WeaponInstance>()` + `AddRange` 后整体覆盖 `groupWeapons[groupId]`。武器只在部件变更时才变，却按固定节拍重建。30 艘船 = 每 2 tick 30 个 List 分配。
- **讽刺点**：`SpaceEntity.GetWeapons()` 已有缓存（`weaponsDirty`），此路径完全没用上。
- **方向**：脏标记触发重建 + 复用列表实例。

### 热点 2：`GetPhysicsTickSafe()` 每次都是 GetComponent 链

- **位置**：[TimeScaleManager.cs L119-L123](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Game/TimeScaleManager.cs#L119-L123)
- **问题**：static 方法，每次 `Current.Game?.GetComponent<TimeScaleManager>()`。被 `GetGroupPos`、射弹更新、重力计算、圆轨查询到处调用，一个 tick 内调用几十次。
- **方向**：缓存组件引用。

### 热点 3：圆轨位置每次调用全量重算（三角 + 字典链）

- **位置**：[SpaceEntityGroup.cs L487-L519](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Core/SpaceEntityGroup.cs#L487-L519) `GetCircularPositionAtTick`；[SpaceEntityGroup.cs L276-L305](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Core/SpaceEntityGroup.cs#L276-L305) `GetCentralBodyOffset`
- **问题**：一个圆轨 group 每 2 tick 内该函数被调 **4~6 次**（SyncAllShips 1 次 → UpdateShipPosition 内部 1 次 → 碰撞 GetGroupPos 1 次 → GetGroupVelocity 1~2 次），每次 = Cos+Sin + `GetBodyById` 字典 + `GetBodyLocalPosition`（又是 Cos/Sin 链）。同一 tick 相同结果算 6 遍，无 per-tick 缓存。
- **方向**：per-tick 位置/速度缓存（键 = groupId + tick 戳）。

### 热点 4：`TargetingSystem` 每 tick O(N²) 全组扫描

- **位置**：[TargetingSystem.cs L38-L63](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/TargetingSystem.cs#L38-L63)
- **问题**：**每个真实 tick**（非每 2 tick）对每个 group 扫全部 group，每对调 `GetGroupPos`（三角+字典链）。30 艘船 = 870 次位置重算/秒。节拍与其他战斗逻辑不一致（2 tick）。`EngageTarget` 里每 tick 每 group 又 `new List` 收集武器（与热点 1 重复）。
- **方向**：降频（4~6 tick）+ 走粗网格 `GetGroupsInRange` + 复用列表。

### 热点 5：激光武器每发射一次线性扫全部船

- **位置**：[CombatManager.cs L1039-L1079](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L1039-L1079) `FireRayWeapon`
- **问题**：不查细网格，`foreach` 全部 group × 全部 entity 做 slab 测试。O(N×E) 每次开火。
- **方向**：复用 `CombatGrid.GetShipsNearProjectile` 走网格查询。

---

## 三、多格方案专项优化空间

- [x] **覆盖格盒体化**：`CoverCells` 始终产出完整矩形盒（minX..maxX × minY..maxY × minZ..maxZ），`shipCoveredCells` 无需存 `List<(int,int,int)>`，存 **6 个 int**（min/max 格坐标）即可。比较 O(1)，迭代时才物化。直接消灭"每 2 tick 分配 List + O(k²) 比较"。（✅ 2026-08-04）
- [ ] **格内列表去重**：`fCell.ships.Contains/Remove` 是 O(n) 线性扫描，同格多船时 O(n²)，覆盖格多时被放大。
- [x] **`EnumerateShipPairs` 的 `GetFrameId` 每格调用**：[CombatGrid.cs L271](file:///d:/PioneerFramework/Source/PioneerFramework/SpatialIndexing/CombatGrid.cs#L271) 每船每覆盖格调一次 `GetReferenceFrameId`（字典链），应提升为每船一次。（✅ 随 #3 完成）
- [ ] **DDA 3 步上限复核**：射弹最坏位移 = 速度 × 2s（2 tick），当前 20000m 格下安全（10000m/s 刚好一格）。未来若武器速度提升需重查上限。
- [x] **旋转保守放大 2 倍**（✅ 2026-08-04）：`SpaceEntity` 新增统一入口 `AabbHalfSize => BoundsSize`（半边长 = 整个 BoundsSize，覆盖任意旋转最坏投影），6 处 `BoundsSize*0.5` 消费方（CombatGrid.GetGroupWorldBounds、CombatManager 碰撞/球快筛/激光/命中检测、SpaceEntity.QueryRayHit 快速拒绝）全部改用该属性，避免局部不一致。

---

## 四、其他热点

- [ ] **战斗日志门控**：每次 `FireWeapon` 无条件 2 条 `string.Format` 日志（[L965-L976](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L965-L976)），命中/碰撞/爆炸/机动各 1 条，均不在 `#if DEBUG` 内。高射速战斗时 `Log.Message` 成本可观。→ 进 DEBUG 门控或 verbose 开关。
- [ ] **`QueryRayHit` 每次查询分配**：[SpaceEntity.cs L357-L479](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Core/SpaceEntity.cs#L357-L479) 每次查询 `new HashSet<ulong>` + results List + Sort，射弹雨/激光连发时 GC 抖动。→ scratch 缓冲复用。

---

## 五、优化优先级（Backlog，逐个讨论推进）

| # | 优化项 | 收益 | 改动范围 | 状态 |
|---|--------|------|----------|------|
| 1 | per-tick 位置/速度缓存（消灭 4~6 次重复三角计算） | 重复计算 ↓70% | SpaceEntityGroup + CombatManager + TimeScaleManager | ✅ 2026-08-04 |
| 2 | `UpdateWeapons` 改脏标记 + 复用列表 | 消灭每 2 tick List 洪水 | SpaceEntity + CombatManager + TargetingSystem | ✅ 2026-08-04 |
| 3 | 覆盖格盒体化（6 int 替代 List） | 消灭每 2 tick 分配 + O(k²) 比较 | CombatGrid | ✅ 2026-08-04 |
| 4 | scratch 集合复用（checkedPairs / SyncAllShips / QueryRayHit） | GC 分配降一个数量级 | CombatManager / CombatGrid / SpaceEntity | ✅ 2026-08-04 |
| 5 | `GetPhysicsTickSafe` 缓存组件引用 | 消灭每 tick 几十次 GetComponent | TimeScaleManager | ✅ 随 #1 完成 |
| 6 | TargetingSystem 降频 + 走粗网格 | O(N²) → O(N×k) | TargetingSystem | ⬜ |
| 7 | 激光改走细网格 | O(N×E) → O(k) | CombatManager | ⬜ |
| 8 | 战斗日志进 DEBUG 门控 | 高射速战斗开销大减 | CombatManager | ⬜ |

> 注：轨道动力学（NBodyIntegrator 并行积分）已并行化，不在本次范围；战斗系统多线程此前评估收益仅 1.7x，不值得。

### 2026-08-06 更新

**Backlog 状态同步**：#6/#7/#8 仍待办（未做）；新增候选见 [ToDoList.md](./ToDoList.md)「CPU 优化候选」。

**新增量化结论**（详见 [Performance-Optimization-Ideas-and-Lessons.md](./Performance-Optimization-Ideas-and-Lessons.md) §3）：
- Fast 档下三角函数每 2 tick ~170-200µs，是当前最大单一热点（≈ N 体积分本体的 3 倍）；
- 星历材料表 + `GetBodyLocalState` 合并 + 角度递推可把三角成本压到 ~10µs 级；
- 现状射弹是**显式欧拉 1 阶**（`ProjectileInstance.UpdatePosition`），2s 步长近地误差 ~cm/步累积。

**新增候选（已入 ToDoList）**：
- **O1 射弹弹道多项式**：发射/重采样固化 acc+jerk，8s 区间泰勒 3 阶多项式求值——误差 ~1.65mm（比现状欧拉高 2 个数量级）且引力计算省 87.5%；顺带解决"四、DDA 3 步上限"隧穿隐患（改完整 DDA）；
- **O2 时间维度惰性宇宙**：冻结无观察者的轨道，恢复时解析回放/快速前推；
- **O3 能量漂移测量**：Taylor 3 阶非辛、能量不守恒，先量化长期漂移再决定是否动。

**文档整理**：优化脑洞经验已合并为《Performance-Optimization-Ideas-and-Lessons.md》（§0 含全量落地核查表）；Morton 三份外部参考（PDEP/SIMD 环境不可用、全局 Part 索引动态失效、跳表对 300 部件过度设计）审阅结论见合集 §5，原文档已移入「已弃置」文件夹。

---

## 附：#1 实现记录（2026-08-04）

**方案**：group 懒缓存（键 = physicsTick，纯解析函数保证同一 tick 结果恒定）。

**改动文件**：
- `SpaceEntityGroup.cs`：新增 `cachedPosTick/cachedPos`、`cachedVelTick/cachedVel` 四个私有字段（不序列化）；`GetCircularPositionAtTick` 内部懒缓存；新增对称方法 `GetCircularVelocityAtTick`（圆轨解析速度 + 中心天体公转速度，逻辑自 CombatManager 迁入）；`Enter/ExitCircularOrbit` 调 `InvalidateOrbitCache()` 重置。
- `CombatManager.cs`：`GetGroupVelocity` 圆轨分支改为调用 `GetCircularVelocityAtTick`；`LogGridStats` 增加圆轨缓存命中/未命中增量统计（每 120 tick 打印，`#if DEBUG`）。
- `TimeScaleManager.cs`：`GetPhysicsTickSafe` 缓存组件引用（`ReferenceEquals` 校验所属 Game，跨存档安全）。

**缓存失效**：键为 physicsTick，圆轨是 tick 纯函数 → 物理积分/战斗插值/碰撞分离均不影响圆轨解析结果；仅 Enter/Exit 圆轨重置。`CheckSegmentGroupHit` 用计算值 `physicsTick - dt` 查询时不命中缓存，退化为原行为，正确性不受影响。

**验证方法**：DEBUG 日志每 120 tick 输出 `圆轨缓存: 位置命中=X 未命中=Y 速度命中=A 未命中=B`。正常战斗时：每组每 tick 位置应仅 miss 1 次、命中多次；命中率应接近 (调用次数-1)/调用次数。若所有组均非圆轨（无环形轨道船），该行不输出。

---

## 附：#2 实现记录（2026-08-04）

**方案**：事件驱动版本号（层级 2）。SpaceEntity 武器缓存失效点全网仅 3 处，收敛为 `InvalidateWeapons()`（置脏 + `weaponsVersion++`），CombatManager 比对 Σ版本决定是否重建。

**改动文件**：
- `SpaceEntity.cs`：新增 `weaponsVersion` 字段 + `internal WeaponsVersion` 只读属性 + `InvalidateWeapons()` 私有方法；`SetParts` / `MarkPartDestroyed` / `PostLoadInit` 三处 `weaponsDirty = true` 改为 `InvalidateWeapons()`。
- `CombatManager.cs`：新增 `groupWeaponVersions` 字典；`UpdateWeapons` 改为版本比对驱动（版本不变 `continue`，不碰武器），重建时复用 List 实例（`Clear()` 保留容量，零分配）；`OnGroupDestroyed` 同步清理版本字典。
- `TargetingSystem.cs`：`EngageTarget` 删除每 tick `new List` + AddRange 的手动收集，改为复用 `combatManager.GetGroupWeapons(attacker.GroupId)` 缓存（顺带消灭第 2 个 List 分配点）。

**稳态开销**：每 2 tick 每个 group 仅 N 次 int 加法/比较（N = 实体数），零 List 分配、零武器遍历。武器列表仅当部件变更（SetParts / MarkPartDestroyed / 读档）时重建。

**注意点**：
- `GetGroupWeapons(groupId)` 的即时收集 fallback 不更新 `groupWeaponVersions` → 下次 `UpdateWeapons` 会多重建一次（内容一致，仅浪费一次，可接受）。
- Σ版本 int 加法：实体数 × 失效次数量级极小，无溢出风险。

---

## 附：#3 实现记录（2026-08-04）

### 前置修复：entity.Position 语义统一（现存错位 bug）

**Bug**：`entity.Position` 约定为"相对 group 原点的局部偏移"（所有消费方：CombatManager 碰撞、CombatGrid、PFView 渲染均按 `groupPos + entity.Position` 使用），但 4 个创建路径把**世界位置**写入了 `entity.Position` → `GetGroupWorldBounds` 算出 AABB 中心双倍平移，覆盖格错位（CreateStation 空间站、CompDebugSpatialGrid 测试集群受影响；Window_CombatTest 用 zero 所以战斗测试未暴露）。

**修复**（统一为局部偏移，实体在 group 原点 → zero）：
- `SpaceGameComp.CreateStation`：`SetPositionVelocity(initialPosition, zero)` → `(zero, zero)`
- `SpaceMapGenerator.CreateStationEntity`：同上
- `CompDebugSpatialGrid`：L298/L375/L430/L464（新建 group 单实体）→ `(zero, zero)`；L501（加入现有 group）→ `(zero, zero)`；L543（多实体 group）→ `(offsetMeters, zero)`
- `entity.Velocity` 语义同步归为局部偏移速度（无战斗消费，仅调试显示）

### 盒体化（CombatGrid.cs）

- 新增 `CoverBox` struct（6 int 闭区间 + O(1) Equals + CellCount）
- `shipCoveredCells` 类型 `Dictionary<SpaceEntityGroup, List<(int,int,int)>>` → `Dictionary<SpaceEntityGroup, CoverBox>`
- `CoverCells`（分配 List）→ `CoverBoxOf`（6 个 Floor，零分配）
- `AddShip` / `RemoveShip` / `UpdateShipPosition`：注册/移除改为内联三重循环（**不用 yield 迭代器**，避免状态机分配）；比较改 `oldBox.Equals(newBox)` O(1)
- `EnumerateShipPairs`：内层循环改内联三重循环 + **GetFrameId 提升为每船一次**
- 删除 `CellsEqual` / `CoverCells`

**收益**：每 2 tick 每船消灭 1 次 List 分配 + O(k²) 元组比较（母舰 40 格从 1600 次降到 6 次 int 比较）；EnumerateShipPairs 的 GetFrameId 字典链调用降 8~40 倍。

---

## 附：#4 实现记录（2026-08-04）

scratch 集合复用（全部改成员字段，方法内 Clear 后复用，零分配）：

- **旋转放大 2 倍**（随 #4 完成）：`SpaceEntity.AabbHalfSize => BoundsSize`，6 处消费点统一（见"三、多格专项优化"条目）。
- `CombatGrid.EnumerateShipPairs`：`checkedPairs` HashSet → `pairScratch` 成员复用（注意：yield 枚举器共享同一字段，禁止嵌套枚举；当前单层使用安全）。
- `CombatManager.SyncAllShipsToGrid`：`aliveThisTick` HashSet → `aliveScratch` 成员复用。
- `SpaceEntity.QueryRayHit`：`visited` HashSet + `results` List → `queryVisitedScratch` / `queryResultsScratch` 成员复用。⚠️ 返回的 results 是内部缓冲引用，调用方（CheckSegmentGroupHit / FireRayWeapon）均立即消费 `hits[0]`，已确认无跨查询持有。

**收益**：消灭每 2 tick 的 HashSet 分配 + 射弹雨/激光连发时每次查询的 HashSet/List 分配。

---

## 附：诊断日志指南（2026-08-04）

**简单操作 → 日志分析**：正常进游戏 → 用调试窗口创建船/空间站/开一场战斗 → 跑 60 秒 → 把 `Player.log` 给我即可分析。

日志位置：`%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log`

### 关键日志行（前缀索引）

| 前缀 | 频率 | 用途 |
|------|------|------|
| `[网格状态]` | 每 120 tick | **总览**：格/船/弹数量、阶段耗时、事件计数、圆轨缓存命中率 |
| `[创建] 空间站` | 创建时 | 验证 entity 局部偏移语义（应 entityLocal=0,0,0） |
| `[射弹生成]` | 每次开火 | 提前量/速度继承正确性 |
| `[命中Part!]` / `[命中!]` | 命中时 | 命中链路 + Part HP |
| `[射弹脱靶]` | 超时销毁 | 时间基准/命中检测是否漏检 |
| `[锁定]` | 每 60 tick | 目标解析位置/速度输入 |
| `[ShipCollision]` / `[爆炸]` | 碰撞时 | 船-船碰撞处理 |

### [网格状态] 新增字段解读（DEBUG）

- `阶段耗时[弹= 武= 同步= 碰=ms/次]`：战斗循环四个阶段的平均耗时——定位性能热点（正常情况下全部 < 1ms；若某阶段异常高即为热点）
- `弹生=X 弹灭=Y`：本间隔射弹生成/销毁数——校验射弹生命周期（应有生有灭，若只生不灭 = 命中检测失效）
- `武重建=N`：武器列表重建次数——验证 #2（部件不变时应为 0，频繁重建 = 部件频繁被毁或版本失效异常）
- `跨格=C`：船覆盖格盒变化次数——验证 #3（船低速时应小，高频跨格 = 覆盖格抖动）

---

## 附：射弹 Bug 修复记录（2026-08-04，日志分析发现）

### Bug A：非圆轨目标射弹 100% 脱靶（高速弹隧穿检测失效）

**症状**：目标距射弹仅 800m，射弹却飞 100s/572km 脱靶；射弹实际飞行方向与瞄准方向相反（x 分量反）。

**根因**：[CheckSegmentGroupHit](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L320-L326) 目标参考系检测中，非圆轨目标的 `groupPosPrev` 直接取 `CurrentOrbit.position`（未回退上一步）→ "射弹世界位移 - 目标位移" 变成纯射弹世界位移。射弹继承 6000m/s 轨道速度，世界位移方向背离目标 → slab 检测永远不命中。圆轨分支用解析函数回退所以正常（此前测试用圆轨船未暴露）。

**修复**：非圆轨分支改为线性回退 `CurrentOrbit.position - velocity × (physicsTick - prevPhysicsTick)`（dt ≤ 2s，误差米级）。

### Bug B：射弹粗细网格双向泄漏（实体/射弹数量持续增长）

**症状**：细网格射弹 8→43、粗网格实体 2→13 持续增长，与 activeProjectiles（始终 0~1）脱节。

**根因**：`ProjectileInstance.LastCellCoord` 与 `fineCx/fineCy/fineCz` 共享存储。粗网格（1000km 格）`RegisterProjectileToGrid` 写入覆盖细网格坐标；细网格移动/删除用被污染的坐标删不掉旧格；粗网格注销读被细网格更新过的坐标也删不掉。ISpatialEntity 接口缺陷，双向践踏。

**修复**：[ProjectileInstance](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/ProjectileInstance.cs#L35-L45) 新增独立 `coarseCellCoord` 字段，`LastCellCoord` 不再映射到 fineCx，粗细网格坐标彻底分离。

### 验证方法（重新进游戏）
1. 非圆轨船对射 → 应出现 `[命中Part!]`/`[命中!]`，不再 100% 脱靶
2. `[网格状态]` 中 `弹灭` 应 ≈ `弹生`（细网格不再泄漏）
3. 粗网格 `实体=` 应稳定在船数（不再增长）

### Bug C：Combat 插值 2s 周期跳变（非圆轨目标仍脱靶的真根因）

**症状**：Bug A/B 修复后射弹能逼近目标（命中诊断距离 607m）但仍擦肩而过；非圆轨船 100% 脱靶，圆轨船正常；目标位置日志恒不变。

**根因**：[UpdateCombatInterpolation](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L885-L909) 中 `elapsed % 2.0` 取模循环，`CombatCache.dt=2.0` → 非圆轨目标的 `CurrentOrbit.position` **每 2s 跳回战斗开始位置**。射弹用连续物理位置，检测基准错位 → 相对位置突变 → 命中检测永远失败。圆轨目标 `GetGroupPos` 用解析位置（physicsTick 连续）不受影响，故此前圆轨测试正常。

**修复**：插值时间改为相对 `CombatCache.baseTick` 连续推进（去取模）；`t > dt` 时调用新增 `RebuildCombatCache`（以当前轨道状态重采样 acc/jerk，更新 baseTick），位置/速度连续无跳变。日志目标位置恒定是 2s 周期采样对齐的巧合，佐证了插值跳变。

### Bug C 深化：物理/渲染状态分离（万物统一物理时间步长）

**原则**：所有物理实体（船/射弹/天体）统一在 physicsTick 时间轴推进；渲染插值只是显示层平滑，**不得写回物理状态**。

**重构**：
- `SpaceEntityGroup` 新增 `RenderPosition` 属性（Combat 插值 / 圆轨解析 / 物理位置三态）+ `SetRenderedPosition` 内部方法。
- `UpdateCombatInterpolation` 插值结果只写 `SetRenderedPosition`，**不再覆盖 `CurrentOrbit.position/velocity`**——物理状态只由 `UpdateAllMovements` 在 physicsTick 推进，碰撞/射弹检测统一读物理状态，与射弹同基准。
- 渲染视图（Window_SpaceBattleView3D / Window_SolarSystemMap / Window_CombatTest 3 处）改读 `RenderPosition`；PFView 轨道图与位置对比日志保持物理基准（非战斗显示，物理更准）。
- 副作用收益：`RebuildCombatCache` 重建基准现在读的是真实物理位置（不再被插值污染），插值更准。

### Bug C 终局：目标参考系回退 dt 恒为 0（100% 脱靶真根因）

**症状（[命中调试] 日志铁证）**：`groupPos=(487366,...) groupPosPrev=(487366,...)` **完全相同**；目标船 AABB 半边长仅 140m（Ship3D 设计小船），射弹相对目标 431m，slab 偶发 HIT 但 QueryRayHit hits=0。

**根因**：[UpdateProjectiles](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L211-L216) 先把 `proj.prevPhysicsTick` 覆盖为当前值，再调用碰撞检测 → [CheckSegmentGroupHit](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L326-L329) 里 `physicsTick - proj.prevPhysicsTick` **恒为 0** → `groupPosPrev = groupPos` → 目标参考系退化，`worldDir` = 纯射弹世界位移（被 6000m/s 轨道速主导、背离目标）→ 永远脱靶。**此前 Bug A 的线性回退因 dt=0 从未生效。**

**修复**：射弹新增 `prevUpdatePhysicsTick` 字段（更新前保存旧值），回退改用 `dtPhysics = physicsTick - proj.prevUpdatePhysicsTick`；圆轨/非圆轨分支统一用此 dt。Normal 档行为不变（2s），Combat/Fast 档修正（0.033s / 16s）。

### Bug D：目标与炮口重合 → 卡膛弹（muzzle=0）

**症状**：[射弹生成] 日志铁证——`proj=2 (G2→G1) 位置=目标当前=瞄准点=完全相同，炮口速=0`。两船轨道接近到 <1m 时，`direction = (targetPos - spawnPos)` 零向量，`muzzle=0`，射弹只有船速无出膛速度 → 物理荒谬的"子弹卡在枪膛里"（射弹相对发射者速度 = 0 而非炮口速）。

**根因**：[FireWeapon](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L1039-L1050) 未检查出膛方向有效性，重合时零向量归一化产生 muzzle=0。

**修复**：开火前计算 `aimDelta = aimPos - spawnPos`，`sqrMagnitude < 1.0`（重合）时跳过开火（不消耗冷却）；`weapon.Fire()` 移到方向检查通过之后。

---

## 附：射弹在飞自动降速 1/60（2026-08-04）

**需求**：有射弹在飞 → 时间流速自动降到 Combat 档（1/60，"子弹时间"）；射弹清空后恢复用户期望流速。

**实现**：
- `CombatManager.ManageProjectileTimeScale()`（每 2 tick 战斗循环末尾调用）：`activeProjectiles.Count > 0` 且当前非 Combat → `QueueCommand(ToCombat())`。**只降不升**，限频 60 tick（覆盖用户手动切走高流速，同时防 QueueCommand 刷屏）。
- `SpaceGameComp` 流速检查（每 240 tick）：新增分支——射弹在飞时**跳过恢复期望流速**，避免与降速逻辑打架（否则每 4s 会把 Combat 拉回 Fast）；射弹清空后走原恢复逻辑。

**行为**：射弹生成 → 1 秒内降到 1/60；射弹清空 → 最多 4 秒后恢复 DesiredTimeScale。射弹持续交火时保持 1/60。

---

## 附：会话总结（2026-08-04 收尾，下个会话从这里续接）

### 一、本会话成果

1. **性能优化 5 项落地**（#1~#5）：per-tick 位置/速度缓存、武器版本号脏标记、覆盖格盒体化（CoverBox 6 int）、scratch 集合复用、GetPhysicsTickSafe 组件缓存。日志验证：战斗阶段耗时全部 <0.05ms/次，命中率 63%（145 命中 vs 84 未命中，无缓存时全部重算）。
2. **射弹系统 5 个 bug 修复**（A/B/C/终局/D）：非圆轨目标参考系回退、粗细网格坐标分离、插值写回物理状态、dt 恒为 0、卡膛弹。**最终日志验证：proj=1/2/4 确认命中（PartHP 正常扣减），炮口速全部 3000，groupPosPrev 每步正确回退。**
3. **新功能**：射弹在飞自动降速 1/60（子弹时间），射弹清空后恢复。
4. **诊断日志体系**：`[网格状态]` 总览（阶段耗时/事件计数/缓存命中率）、`[射弹生成]`、`[命中调试]`、`[命中Part!]`——简单操作即可通过日志定位问题。

### 二、遗留问题（下个会话优先）

| 优先级 | 问题 | 状态 |
|---|---|---|
| 高 | **proj=3 未命中**（Normal→Combat 切换瞬间生成的那发没看到命中日志，其余全命中）——疑似切换瞬间的个例，需复测 | 待验证 |
| 高 | **细网格合计格累积 169→579 + 新/2s≈80**——140m 船只该覆盖 1 格，疑为统计口径问题或 DrainEmptyCells（600 tick）清理周期过长导致的旧格累积，可能有真格泄漏 | 待查 |
| 低 | **弹灭=0**：命中销毁路径未计入 `弹灭` 统计（`射弹=` 数正确归零，纯统计缺口） | 待补 |
| 低 | 命中调试日志（[命中调试] 4 段）是临时探针，用户拍板"啥也别动"保留；如要清理需先征得同意 | 保留 |
| 低 | 旋转 2 倍放大（`AabbHalfSize => BoundsSize`）是近似（测试船不旋转），可回退到 `BoundsSize*0.5` | 可选回退 |

### 三、Backlog 未做（下个会话可选）

- #6 TargetingSystem 降频（每 2 tick → 4~6 tick）+ 走粗网格 `GetGroupsInRange`（O(N²) → O(N×k)）
- #7 激光 `FireRayWeapon` 改走细网格（O(N×E) → O(k)）
- #8 战斗日志进 DEBUG 门控
- 多格专项：格内列表去重（`fCell.ships.Contains` O(n²)）、DDA 3 步上限复核（武器速度 >10000m/s 时需重查）

### 四、经验教训（血泪，防止重蹈覆辙）

1. **先查射弹本身，再查命中检测**。"射弹不对劲"应该先看 `[射弹生成]` 的**出膛速度（muzzle，相对发射者）**——用户一句"子弹会卡在枪膛里吗"点破 muzzle=0 的卡膛 bug。本会话在命中检测上绕了 3 轮，漏看了 muzzle=0 的直接证据。
2. **参考系意识**：射弹继承 6000m/s 轨道速度后，世界系速度 ≠ 相对目标速度。检测必须在目标参考系做（射弹位移 - 目标位移）。两船相对静止时互相射击应该对称命中——这是判断检测对错的最快标尺。
3. **dt=0 陷阱**：`proj.prevPhysicsTick` 在碰撞检测**之前**被覆盖为当前值 → 回退 dt 恒为 0 → 修复代码从未生效。**任何"用差值做时间步长"的地方，必须确认字段在计算时未被覆盖**（新增 `prevUpdatePhysicsTick` 保存旧值解决）。
4. **单位/尺寸差异**：Ship3D 设计的小船（AABB 半边长 140m）vs 战斗测试船（3000m 级）——AABB 尺寸直接决定命中难度（射弹 431m 外对 140m 盒基本 miss）。排查时要先确认目标实际尺寸。
5. **圆轨测试掩盖非圆轨 bug**：早期测试全用圆轨船（解析位置走缓存），非圆轨分支（CurrentOrbit 直读）的 bug 一直没暴露。**测试场景必须覆盖两种轨道模式。**
6. **测试船不要重叠创建**：CompDebugShipSpawner 用 `DateTime.Now.Millisecond` 算角度，毫秒相同 → 两船完全重合 → 触发卡膛弹路径。测试应给船明显不同的轨道参数。

### 五、验证环境备忘

- 调试档测试路径：CompDebugShipSpawner 部署 G1/G2（非圆轨小船，AABB 半边长 ~140m），对射验证命中。
- 日志位置：`%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log`
- 编译命令：`MSBuild PioneerFramework.csproj /p:Configuration=Debug`（产物到 `1.6\Assemblies\`）
- 本地分支领先远端 2 个提交未 push（DLL 冲突已解决保留本地版）——下个会话如需分享成果记得先 push。

---

## English Translation

# Space Combat Performance Optimization - Audit Checklist

> Audit Date: 2026-08-04
> Audit Scope: Space combat algorithms (`CombatManager` / `CombatGrid` / `TargetingSystem` / `ProjectileInstance` / `SpaceEntityGroup` / `SpaceEntity` / `SpaceGameComp` combat paths)
> Purpose: Evaluate performance pressure of the "multi-cell spacecraft occupancy" approach, identify optimization opportunities in the combat loop, and implement them after item-by-item discussion

---

## Executive Summary

1. **Multi-cell registration itself is cheap** (one-time registration, and projectile queries actually benefit); **the real fixed overhead comes from "full recomputation + full comparison every 2 ticks"** — even when a ship does not cross any cell boundary.
2. Two categories of issues exist in the combat loop:
   - **GC allocation flood**: Constant `List`/`HashSet` allocations every 2 ticks (weapon rebuilds, covered-cell lists, pair deduplication, Morton query buffers);
   - **Redundant computation**: Circular orbit positions are recomputed 4–6 times within the same tick (each involving `Cos`/`Sin` + celestial body dictionary chains).
3. Ranked by ROI, the top 4 items (per-tick position cache / weapon dirty flag / covered-cell bounding box / scratch collection reuse) are expected to cut per-tick allocations by an order of magnitude and redundant computations by roughly 70%.

---

## 1. Multi-Cell Occupancy Cost Analysis (Core Concern)

### Current State

`CombatGrid.AddShip` registers a ship into all fine-grid cells (20 km/cell) covered by its world AABB, and `shipCoveredCells` tracks each ship's list of covered cells.

### Cost Breakdown

| Stage | Frequency | Cost | Conclusion |
|------|------|------|------|
| `AddShip` registration | 1× per ship | AABB calculation + cell enumeration | Negligible |
| Projectile query hit | Per projectile | Hits on first DDA step (ship is registered in all covered cells), deduplicated via `projectileQueryResults` `HashSet` | **Benefit**: Cross-cell ships are never missed; multi-cell is prerequisite for preventing high-speed projectile tunneling |
| `UpdateShipPosition` | **Every 2 ticks × every moving ship** | Recomputes `GetGroupWorldBounds` + `CoverCells` (allocates `List`) + `CellsEqual` (O(k²) `Contains`) | **Primary fixed overhead**: independent of whether the ship crossed cells |

### Key Issues

- [CombatGrid.cs L136-L190](file:///d:/PioneerFramework/Source/PioneerFramework/SpatialIndexing/CombatGrid.cs#L136-L190) `UpdateShipPosition`: Unconditionally recomputes everything every 2 ticks. A carrier covering 40 cells → 1,600 tuple comparisons + 1 `List` allocation each time.
- [CombatManager.cs L114-L162](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L114-L162) `SyncAllShipsToGrid`: Allocates a new `HashSet<int>` every 2 ticks and calls `GetGroupPos` for every ship purely to check "did it cross a cell" — pure update-for-the-sake-of-updating.

---

## 2. Five Major Hotspots (Sorted by Severity)

### Hotspot 1: `UpdateWeapons` Rebuilds Weapon Lists Every 2 Ticks (Biggest GC Culprit)

- **Location**: [CombatManager.cs L666-L695](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L666-L695)
- **Problem**: Every 2 ticks, allocates `new List<WeaponInstance>()` + `AddRange` for **every group** and overwrites `groupWeapons[groupId]`. Weapons only change when parts change, yet they are rebuilt on a fixed cadence. 30 ships = 30 `List` allocations every 2 ticks.
- **Irony**: `SpaceEntity.GetWeapons()` already has caching (`weaponsDirty`), and this path completely bypasses it.
- **Direction**: Dirty-flag-triggered rebuild + reuse list instances.

### Hotspot 2: `GetPhysicsTickSafe()` Performs a `GetComponent` Chain Every Call

- **Location**: [TimeScaleManager.cs L119-L123](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Game/TimeScaleManager.cs#L119-L123)
- **Problem**: Static method calling `Current.Game?.GetComponent<TimeScaleManager>()` every time. Called everywhere by `GetGroupPos`, projectile updates, gravity calculations, and circular orbit queries — dozens of times per tick.
- **Direction**: Cache the component reference.

### Hotspot 3: Circular Orbit Position Fully Recomputed Every Call (Trig + Dictionary Chain)

- **Location**: [SpaceEntityGroup.cs L487-L519](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Core/SpaceEntityGroup.cs#L487-L519) `GetCircularPositionAtTick`; [SpaceEntityGroup.cs L276-L305](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Core/SpaceEntityGroup.cs#L276-L305) `GetCentralBodyOffset`
- **Problem**: For a circular-orbit group, this function is called **4–6 times** within every 2 ticks (1× `SyncAllShips` → 1× inside `UpdateShipPosition` → 1× collision `GetGroupPos` → 1–2× `GetGroupVelocity`), each doing `Cos`+`Sin` + `GetBodyById` dictionary lookup + `GetBodyLocalPosition` (another `Cos`/`Sin` chain). Computes the exact same result 6 times in the same tick with no per-tick cache.
- **Direction**: Per-tick position/velocity cache (key = `groupId` + tick stamp).

### Hotspot 4: `TargetingSystem` Runs O(N²) Full-Group Scan Every Tick

- **Location**: [TargetingSystem.cs L38-L63](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/TargetingSystem.cs#L38-L63)
- **Problem**: **Every real tick** (not every 2 ticks), scans all groups for each group, calling `GetGroupPos` (trig + dictionary chain) per pair. 30 ships = 870 position recomputations/sec. Cadence is inconsistent with other combat logic (2 ticks). `EngageTarget` also allocates `new List` per tick per group to collect weapons (duplicating Hotspot 1).
- **Direction**: Lower frequency (4–6 ticks) + use coarse grid `GetGroupsInRange` + reuse lists.

### Hotspot 5: Laser Weapons Linearly Scan All Ships on Every Shot

- **Location**: [CombatManager.cs L1039-L1079](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L1039-L1079) `FireRayWeapon`
- **Problem**: Does not query the fine grid; runs `foreach` across all groups × all entities for slab tests. O(N×E) per shot.
- **Direction**: Reuse `CombatGrid.GetShipsNearProjectile` to query the grid.

---

## 3. Multi-Cell Specific Optimization Opportunities

- [x] **Covered-cell bounding box**: `CoverCells` always produces a full rectangular box (`minX..maxX × minY..maxY × minZ..maxZ`), so `shipCoveredCells` does not need `List<(int,int,int)>` — just **6 `int`s** (min/max cell coordinates). Comparison is O(1); materialize only during iteration. Eliminates "per-2-tick `List` allocation + O(k²) comparison." (✅ 2026-08-04)
- [ ] **In-cell list deduplication**: `fCell.ships.Contains/Remove` is an O(n) linear scan; becomes O(n²) with multiple ships in the same cell and is amplified by many covered cells.
- [x] **`GetFrameId` called per cell in `EnumerateShipPairs`**: [CombatGrid.cs L271](file:///d:/PioneerFramework/Source/PioneerFramework/SpatialIndexing/CombatGrid.cs#L271) calls `GetReferenceFrameId` (dictionary chain) once per ship per covered cell; hoist to once per ship. (✅ Done with #3)
- [ ] **DDA 3-step cap review**: Worst-case projectile displacement = velocity × 2s (2 ticks); currently safe for 20,000 m cells (10,000 m/s is exactly one cell). Must re-verify the cap if future weapon speeds increase.
- [x] **Conservative 2× rotation enlargement** (✅ 2026-08-04): Added unified entry `AabbHalfSize => BoundsSize` on `SpaceEntity` (half-extent = full `BoundsSize`, covering worst-case projection under arbitrary rotation). All 6 `BoundsSize*0.5` consumers (`CombatGrid.GetGroupWorldBounds`, `CombatManager` collision/sphere quick-filter/laser/hit detection, `SpaceEntity.QueryRayHit` quick reject) switched to this property to avoid local inconsistencies.

---

## 4. Other Hotspots

- [ ] **Combat log gating**: Every `FireWeapon` unconditionally logs 2 `string.Format` messages ([L965-L976](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L965-L976)); hit/collision/explosion/maneuver log 1 each, none inside `#if DEBUG`. Under high fire-rate combat, `Log.Message` cost is substantial. → Move behind `#if DEBUG` or a verbose flag.
- [ ] **Per-query allocations in `QueryRayHit`**: [SpaceEntity.cs L357-L479](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Core/SpaceEntity.cs#L357-L479) allocates `new HashSet<ulong>` + results `List` + `Sort` on every query, causing GC jitter during projectile barrages/rapid laser fire. → Reuse scratch buffers.

---

## 5. Optimization Priority (Backlog, Discuss and Advance One by One)

| # | Optimization | Benefit | Scope | Status |
|---|--------|------|----------|------|
| 1 | Per-tick position/velocity cache (eliminates 4–6× redundant trig) | Redundant compute ↓70% | `SpaceEntityGroup` + `CombatManager` + `TimeScaleManager` | ✅ 2026-08-04 |
| 2 | `UpdateWeapons` dirty flag + reused list | Eliminates per-2-tick `List` flood | `SpaceEntity` + `CombatManager` + `TargetingSystem` | ✅ 2026-08-04 |
| 3 | Covered-cell bounding box (6 `int`s instead of `List`) | Eliminates per-2-tick allocation + O(k²) comparison | `CombatGrid` | ✅ 2026-08-04 |
| 4 | Scratch collection reuse (`checkedPairs` / `SyncAllShips` / `QueryRayHit`) | GC allocations ↓1 order of magnitude | `CombatManager` / `CombatGrid` / `SpaceEntity` | ✅ 2026-08-04 |
| 5 | `GetPhysicsTickSafe` cached component reference | Eliminates dozens of `GetComponent` calls per tick | `TimeScaleManager` | ✅ Done with #1 |
| 6 | `TargetingSystem` lower cadence + coarse grid | O(N²) → O(N×k) | `TargetingSystem` | ⬜ |
| 7 | Laser queries fine grid | O(N×E) → O(k) | `CombatManager` | ⬜ |
| 8 | Combat logs behind `DEBUG` gate | Major overhead reduction in rapid-fire combat | `CombatManager` | ⬜ |

> Note: Orbital dynamics (`NBodyIntegrator` parallel integration) is already parallelized and out of scope; multithreading the combat system was previously evaluated at only 1.7× speedup and not worth it.

### 2026-08-06 Update

**Backlog status sync**: #6/#7/#8 remain open (not started); new candidates tracked in [ToDoList.md](./ToDoList.md) under "CPU Optimization Candidates."

**New quantified findings** (details in [Performance-Optimization-Ideas-and-Lessons.md](./Performance-Optimization-Ideas-and-Lessons.md) §3):
- Under Fast speed, trig functions take ~170–200 µs per 2 ticks — currently the single largest hotspot (≈ 3× the N-body integration itself);
- Ephemeris lookup tables + merged `GetBodyLocalState` + angle recurrence can bring trig cost down to ~10 µs;
- Projectiles currently use **1st-order explicit Euler** (`ProjectileInstance.UpdatePosition`); with a 2s step near planets, ~cm/step error accumulates.

**New candidates (added to ToDoList)**:
- **O1 Projectile trajectory polynomial**: Lock `acc`+`jerk` at launch/resample, evaluate a 3rd-order Taylor polynomial over 8s intervals — error ~1.65 mm (2 orders of magnitude better than current Euler) while reducing gravity calculations by 87.5%; also resolves the "DDA 3-step cap" tunneling risk (switch to full DDA);
- **O2 Time-dimension lazy universe**: Freeze unobserved orbits and analytically replay/fast-forward when resumed;
- **O3 Energy drift measurement**: 3rd-order Taylor is non-symplectic and does not conserve energy; quantify long-term drift before deciding whether to change it.

**Doc consolidation**: Optimization ideas and lessons were merged into `Performance-Optimization-Ideas-and-Lessons.md` (§0 contains full implementation checklist); review conclusions for the three external Morton references (PDEP/SIMD unavailable in environment, global Part indices invalidated dynamically, skip lists over-engineered for 300 parts) are in §5 of that doc, and the original files were moved to the "Deprecated" folder.

---

## Appendix: #1 Implementation Log (2026-08-04)

**Approach**: Group lazy cache (key = `physicsTick`; pure analytical function guarantees identical result for the same tick).

**Modified files**:
- `SpaceEntityGroup.cs`: Added four private non-serialized fields (`cachedPosTick/cachedPos`, `cachedVelTick/cachedVel`); added lazy caching inside `GetCircularPositionAtTick`; added symmetric method `GetCircularVelocityAtTick` (circular orbit analytical velocity + central body orbital velocity, moved from `CombatManager`); `Enter/ExitCircularOrbit` calls `InvalidateOrbitCache()` to reset.
- `CombatManager.cs`: Circular orbit branch of `GetGroupVelocity` now calls `GetCircularVelocityAtTick`; `LogGridStats` adds circular orbit cache hit/miss delta stats (printed every 120 ticks, `#if DEBUG`).
- `TimeScaleManager.cs`: `GetPhysicsTickSafe` caches the component reference (checks owning `Game` via `ReferenceEquals`, safe across saves).

**Cache invalidation**: Keyed by `physicsTick`; circular orbit is a pure function of tick → physics integration/combat interpolation/collision separation do not affect circular orbit analytical results; only entering/exiting circular orbit resets it. When `CheckSegmentGroupHit` queries with computed `physicsTick - dt`, it misses the cache and falls back to original behavior with no correctness impact.

**Verification**: DEBUG logs output `圆轨缓存: 位置命中=X 未命中=Y 速度命中=A 未命中=B` every 120 ticks. In normal combat: each group should miss position only once per tick and hit multiple times; hit rate should approach `(calls - 1) / calls`. If no group is on a circular orbit, this line is not printed.

---

## Appendix: #2 Implementation Log (2026-08-04)

**Approach**: Event-driven version number (Tier 2). There are only 3 invalidation points for `SpaceEntity`'s weapon cache across the entire codebase; consolidated into `InvalidateWeapons()` (mark dirty + `weaponsVersion++`), and `CombatManager` compares Σversions to decide whether to rebuild.

**Modified files**:
- `SpaceEntity.cs`: Added `weaponsVersion` field + `internal WeaponsVersion` read-only property + private `InvalidateWeapons()` method; replaced `weaponsDirty = true` in `SetParts` / `MarkPartDestroyed` / `PostLoadInit` with `InvalidateWeapons()`.
- `CombatManager.cs`: Added `groupWeaponVersions` dictionary; `UpdateWeapons` now compares versions (if unchanged, `continue` without touching weapons) and reuses `List` instances when rebuilding (`Clear()` retains capacity, zero allocation); `OnGroupDestroyed` cleans up the version dictionary too.
- `TargetingSystem.cs`: Removed per-tick `new List` + `AddRange` manual collection in `EngageTarget`, reusing `combatManager.GetGroupWeapons(attacker.GroupId)` cache instead (also eliminates the 2nd `List` allocation site).

**Steady-state cost**: Every 2 ticks, each group performs only N integer additions/comparisons (N = entity count), zero `List` allocations, zero weapon iterations. Weapon lists rebuild only when parts change (`SetParts` / `MarkPartDestroyed` / save load).

**Notes**:
- `GetGroupWeapons(groupId)`'s immediate-collection fallback does not update `groupWeaponVersions` → next `UpdateWeapons` rebuilds once extra (identical content, only one wasted rebuild, acceptable).
- Σversion `int` addition: entity count × invalidation count is tiny, zero overflow risk.

---

## Appendix: #3 Implementation Log (2026-08-04)

### Prerequisite Fix: Unified `entity.Position` Semantics (Existing Misalignment Bug)

**Bug**: `entity.Position` is defined as "local offset relative to the group origin" (all consumers — `CombatManager` collision, `CombatGrid`, `PFView` rendering — use `groupPos + entity.Position`), yet 4 creation paths wrote **world position** into `entity.Position` → `GetGroupWorldBounds` computed an AABB center translated twice, shifting covered cells (affected `CreateStation` space stations and `CompDebugSpatialGrid` test clusters; `Window_CombatTest` used `zero` so combat tests never exposed it).

**Fix** (unified to local offset; entity at group origin → `zero`):
- `SpaceGameComp.CreateStation`: `SetPositionVelocity(initialPosition, zero)` → `(zero, zero)`
- `SpaceMapGenerator.CreateStationEntity`: same as above
- `CompDebugSpatialGrid`: L298/L375/L430/L464 (new single-entity group) → `(zero, zero)`; L501 (join existing group) → `(zero, zero)`; L543 (multi-entity group) → `(offsetMeters, zero)`
- `entity.Velocity` semantics likewise aligned to local offset velocity (unused in combat, debug display only)

### Bounding Box Optimization (`CombatGrid.cs`)

- Added `CoverBox` struct (6 `int` closed interval + O(1) `Equals` + `CellCount`)
- Changed `shipCoveredCells` from `Dictionary<SpaceEntityGroup, List<(int,int,int)>>` → `Dictionary<SpaceEntityGroup, CoverBox>`
- Changed `CoverCells` (allocates `List`) → `CoverBoxOf` (6 `Floor` calls, zero allocation)
- `AddShip` / `RemoveShip` / `UpdateShipPosition`: registration/removal switched to inline triple loops (**no `yield` iterator**, avoiding state-machine allocation); comparison switched to `oldBox.Equals(newBox)` O(1)
- `EnumerateShipPairs`: inner loop switched to inline triple loop + **`GetFrameId` hoisted to once per ship**
- Deleted `CellsEqual` / `CoverCells`

**Benefit**: Eliminates 1 `List` allocation + O(k²) tuple comparison per ship every 2 ticks (carrier with 40 cells drops from 1,600 comparisons to 6 `int` comparisons); `GetFrameId` dictionary-chain calls in `EnumerateShipPairs` drop 8–40×.

---

## Appendix: #4 Implementation Log (2026-08-04)

Scratch collection reuse (all moved to member fields, `Clear()`ed inside methods and reused, zero allocation):

- **2× rotation enlargement** (done with #4): `SpaceEntity.AabbHalfSize => BoundsSize`, unified across 6 consumer sites (see Section 3 "Multi-Cell Specific Optimization Opportunities").
- `CombatGrid.EnumerateShipPairs`: `checkedPairs` `HashSet` → member `pairScratch` reused (note: `yield` enumerator shares the same field, so nested enumeration is forbidden; current single-layer usage is safe).
- `CombatManager.SyncAllShipsToGrid`: `aliveThisTick` `HashSet` → member `aliveScratch` reused.
- `SpaceEntity.QueryRayHit`: `visited` `HashSet` + `results` `List` → member `queryVisitedScratch` / `queryResultsScratch` reused. ⚠️ Returned `results` is a reference to the internal buffer; callers (`CheckSegmentGroupHit` / `FireRayWeapon`) immediately consume `hits[0]`, confirmed no cross-query retention.

**Benefit**: Eliminates per-2-tick `HashSet` allocations + per-query `HashSet`/`List` allocations during projectile barrages and rapid laser fire.

---

## Appendix: Diagnostic Log Guide (2026-08-04)

**Simple workflow → log analysis**: Launch game normally → use debug window to spawn ships/stations/start a battle → run 60 seconds → send `Player.log` for analysis.

Log path: `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log`

### Key Log Lines (Prefix Index)

| Prefix | Frequency | Purpose |
|------|------|------|
| `[网格状态]` | Every 120 ticks | **Overview**: grid/ship/projectile counts, stage timings, event counts, circular orbit cache hit rate |
| `[创建] 空间站` | On creation | Verify `entity` local offset semantics (should be `entityLocal=0,0,0`) |
| `[射弹生成]` | Every shot | Lead prediction / velocity inheritance correctness |
| `[命中Part!]` / `[命中!]` | On hit | Hit pipeline + Part HP |
| `[射弹脱靶]` | Timeout destroy | Whether time baseline / hit detection missed |
| `[锁定]` | Every 60 ticks | Target analytical position/velocity inputs |
| `[ShipCollision]` / `[爆炸]` | On collision | Ship-ship collision handling |

### New `[网格状态]` Field Explanations (DEBUG)

- `阶段耗时[弹= 武= 同步= 碰=ms/次]`: Average duration of the 4 combat-loop stages — pinpoints hotspots (normally all < 1 ms; an unusually high stage is the hotspot)
- `弹生=X 弹灭=Y`: Projectiles spawned/destroyed in this interval — verifies projectile lifecycle (should spawn and die; spawn-only = broken hit detection)
- `武重建=N`: Weapon list rebuild count — verifies #2 (should be 0 when parts do not change; frequent rebuilds = frequent part destruction or faulty version invalidation)
- `跨格=C`: Ship cover-box change count — verifies #3 (should be low at low speeds; high rate = cover-box jitter)

---

## Appendix: Projectile Bug Fix Log (2026-08-04, Discovered via Log Analysis)

### Bug A: 100% Miss Rate on Non-Circular-Orbit Targets (High-Speed Tunneling Check Broken)

**Symptom**: Target was only 800 m away from projectile, yet projectile flew 100 s / 572 km and missed; actual flight direction was opposite to aim direction (inverted x component).

**Root cause**: In [CheckSegmentGroupHit](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L320-L326) target-frame detection, `groupPosPrev` for non-circular-orbit targets directly took `CurrentOrbit.position` (without stepping back) → "projectile world displacement − target displacement" became pure projectile world displacement. Inheriting 6,000 m/s orbital velocity made world displacement point away from the target → slab test never hit. The circular-orbit branch stepped back analytically, so it worked (earlier tests only used circular-orbit ships and missed this).

**Fix**: Changed the non-circular branch to linear rollback `CurrentOrbit.position - velocity × (physicsTick - prevPhysicsTick)` (`dt ≤ 2s`, meter-level error).

### Bug B: Bidirectional Leak in Coarse/Fine Projectile Grids (Entity/Projectile Counts Growing Forever)

**Symptom**: Fine-grid projectiles grew 8→43 and coarse-grid entities grew 2→13, decoupled from `activeProjectiles` (always 0–1).

**Root cause**: `ProjectileInstance.LastCellCoord` shared storage with `fineCx/fineCy/fineCz`. Coarse grid (1,000 km cells) `RegisterProjectileToGrid` overwrote the fine-grid coordinates; fine-grid move/delete couldn't remove old cells with corrupted coordinates; coarse-grid unregister couldn't remove using coordinates updated by the fine grid. `ISpatialEntity` interface flaw causing mutual clobbering.

**Fix**: Added independent `coarseCellCoord` field to [ProjectileInstance](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/ProjectileInstance.cs#L35-L45); `LastCellCoord` no longer maps to `fineCx`, completely separating coarse and fine grid coordinates.

### Verification (Relaunch Game)
1. Non-circular-orbit ship duel → should log `[命中Part!]`/`[命中!]`, no longer 100% miss
2. In `[网格状态]`, `弹灭` should ≈ `弹生` (no more fine-grid leak)
3. Coarse-grid `实体=` should stay stable at ship count (no longer growing)

### Bug C: Combat Interpolation 2s Periodic Jump (True Root Cause of Continued Non-Circular Misses)

**Symptom**: After fixing Bugs A/B, projectiles approached the target (hit diagnostic distance 607 m) but still slipped past; non-circular ships still missed 100%, circular ships hit; logged target position never changed.

**Root cause**: In [UpdateCombatInterpolation](file:///d:/PioneerFramework/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L885-L909), `elapsed % 2.0` wrapped periodically with `CombatCache.dt=2.0` → non-circular target `CurrentOrbit.position` **jumped back to the combat start position every 2s**. Projectiles used continuous physics positions, so detection baselines diverged → relative position jumped → hit detection always failed. Circular-orbit `GetGroupPos` used analytical position (continuous `physicsTick`) so it was unaffected.

**Fix**: Changed interpolation time to advance continuously relative to `CombatCache.baseTick` (removed modulo); when `t > dt`, call newly added `RebuildCombatCache` (resample `acc`/`jerk` from current orbit state, update `baseTick`), keeping position/velocity continuous with no jumps. The constant target position in logs was a 2s sampling-alignment coincidence confirming the interpolation jump.

### Bug C Deepening: Physics/Render State Separation (Unified Physics Timestep for Everything)

**Principle**: All physical entities (ships/projectiles/celestial bodies) advance uniformly on the `physicsTick` timeline; render interpolation is purely display smoothing and **must never write back to physics state**.

**Refactor**:
- Added `RenderPosition` property on `SpaceEntityGroup` (three states: Combat interpolation / circular analytical / physics position) + internal `SetRenderedPosition` method.
- `UpdateCombatInterpolation` writes only via `SetRenderedPosition` and **no longer overwrites `CurrentOrbit.position/velocity`** — physics state advances only in `UpdateAllMovements` on `physicsTick`, so collision/projectile checks read the same baseline as projectiles.
- Render views (`Window_SpaceBattleView3D` / `Window_SolarSystemMap` / `Window_CombatTest`, 3 sites) switched to `RenderPosition`; `PFView` orbit map and position comparison logs stay on physics baseline (non-combat display, physics is more accurate).
- Bonus benefit: `RebuildCombatCache` now reads real physics position (no longer polluted by interpolation), improving interpolation accuracy.

### Bug C Finale: Target-Frame Rollback `dt` Always 0 (True Root Cause of 100% Miss Rate)

**Symptom (smoking-gun `[命中调试]` log)**: `groupPos=(487366,...) groupPosPrev=(487366,...)` were **identical**; target ship AABB half-extent was only 140 m (small `Ship3D` design), projectile was 431 m from target, slab test occasionally hit but `QueryRayHit` returned `hits=0`.

**Root cause**: [UpdateProjectiles](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L211-L216) overwrote `proj.prevPhysicsTick` with the current value *before* calling collision detection → `physicsTick - proj.prevPhysicsTick` in [CheckSegmentGroupHit](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L326-L329) was **always 0** → `groupPosPrev = groupPos` → target-frame degenerated, `worldDir` = pure projectile world displacement (dominated by 6,000 m/s orbital speed, pointing away from target) → perpetual miss. **Bug A's linear rollback never actually ran because `dt=0`.**

**Fix**: Added `prevUpdatePhysicsTick` field on projectiles (saves old value before update); rollback now uses `dtPhysics = physicsTick - proj.prevUpdatePhysicsTick` uniformly for both circular and non-circular branches. Normal speed unchanged (2s); Combat/Fast fixed (0.033s / 16s).

### Bug D: Target Coincident with Muzzle → Stuck-in-Barrel Round (`muzzle=0`)

**Symptom**: Smoking-gun `[射弹生成]` log — `proj=2 (G2→G1) 位置=目标当前=瞄准点=完全相同，炮口速=0`. When two ships approached within <1 m, `direction = (targetPos - spawnPos)` was a zero vector, producing `muzzle=0`; the projectile had only ship velocity with zero muzzle velocity — physically absurd "bullet stuck in barrel" (projectile velocity relative to shooter = 0 instead of muzzle speed).

**Root cause**: [FireWeapon](file:///d:/PioneerFramework/Source/PioneerFramework/Combat/CombatManager.cs#L1039-L1050) did not validate firing direction; normalizing a zero vector produced `muzzle=0`.

**Fix**: Before firing, compute `aimDelta = aimPos - spawnPos`; if `sqrMagnitude < 1.0` (coincident), skip firing (do not consume cooldown); move `weapon.Fire()` after the direction check passes.

---

## Appendix: Auto Slowdown to 1/60 While Projectiles Are in Flight (2026-08-04)

**Requirement**: While projectiles are in flight → automatically drop time scale to Combat speed (1/60, "bullet time"); restore user's desired speed after projectiles clear.

**Implementation**:
- `CombatManager.ManageProjectileTimeScale()` (called at the end of every 2-tick combat loop): if `activeProjectiles.Count > 0` and not currently Combat → `QueueCommand(ToCombat())`. **Only slows down, never speeds up**, rate-limited to 60 ticks (overrides manual switching to faster speed while preventing `QueueCommand` spam).
- `SpaceGameComp` speed check (every 240 ticks): added branch — **skip restoring desired speed** while projectiles are in flight to avoid fighting the slowdown logic (otherwise it would pull Combat back to Fast every 4s); restore logic runs once projectiles clear.

**Behavior**: Projectile spawned → drops to 1/60 within 1 second; projectiles cleared → restores `DesiredTimeScale` within 4 seconds. Stays at 1/60 during sustained fire.

---

## Appendix: Session Summary (2026-08-04 Wrap-Up, Resume Here Next Session)

### 1. Session Accomplishments

1. **5 performance optimizations landed** (#1–#5): per-tick position/velocity cache, weapon version-number dirty flag, covered-cell bounding box (`CoverBox` 6 `int`s), scratch collection reuse, `GetPhysicsTickSafe` component cache. Verified by logs: all combat stages < 0.05 ms/call, cache hit rate 63% (145 hits vs 84 misses; all would recompute without cache).
2. **5 projectile system bugs fixed** (A/B/C/Finale/D): non-circular target-frame rollback, coarse/fine grid coordinate separation, interpolation writing back to physics state, `dt` always 0, stuck-in-barrel round. **Final log verification: `proj=1/2/4` confirmed hits (`PartHP` deducted properly), all muzzle speeds 3000, `groupPosPrev` rolled back correctly each step.**
3. **New feature**: Auto slowdown to 1/60 ("bullet time") while projectiles are in flight; restores after clearing.
4. **Diagnostic logging system**: `[网格状态]` overview (stage timings/event counts/cache hit rate), `[射弹生成]`, `[命中调试]`, `[命中Part!]` — easy log-driven diagnosis.

### 2. Remaining Issues (Priority for Next Session)

| Priority | Issue | Status |
|---|---|---|
| High | **`proj=3` missed** (the shot fired right at the Normal→Combat transition moment had no hit log; all others hit) — suspected transition-moment edge case, needs retest | Pending verification |
| High | **Fine-grid total cell accumulation 169→579 + new/2s≈80** — a 140 m ship should only cover 1 cell; suspected counting definition issue or old cells accumulating due to long `DrainEmptyCells` (600 tick) cycle, possibly a real cell leak | To investigate |
| Low | **`弹灭=0`**: hit-destruction path is not counted in `弹灭` stat (`射弹=` count drops to zero correctly; pure stat gap) | To fill |
| Low | Hit debug logs (`[命中调试]` 4 segments) are temporary probes; user decided "don't touch anything" and keep them; ask before removing | Keep |
| Low | 2× rotation enlargement (`AabbHalfSize => BoundsSize`) is an approximation (test ships don't rotate); can revert to `BoundsSize*0.5` | Optional revert |

### 3. Open Backlog (Optional for Next Session)

- #6 `TargetingSystem` lower cadence (2 ticks → 4–6 ticks) + coarse grid `GetGroupsInRange` (O(N²) → O(N×k))
- #7 Laser `FireRayWeapon` switched to fine grid (O(N×E) → O(k))
- #8 Combat logs behind `DEBUG` gate
- Multi-cell specifics: in-cell list deduplication (`fCell.ships.Contains` O(n²)), DDA 3-step cap review (needed when weapon speed > 10,000 m/s)

### 4. Lessons Learned (Hard-Won, Don't Repeat)

1. **Check the projectile itself before checking hit detection.** When a projectile behaves oddly, inspect `[射弹生成]`'s **muzzle velocity (relative to shooter)** first — the user's one line "can a bullet get stuck in the barrel?" immediately exposed the `muzzle=0` bug. Spent 3 rounds circling hit detection while missing the direct `muzzle=0` evidence.
2. **Reference frame awareness**: Once a projectile inherits 6,000 m/s orbital velocity, world velocity ≠ velocity relative to target. Detection must run in the target frame (projectile displacement − target displacement). Two ships stationary relative to each other should hit symmetrically — the fastest sanity check for detection correctness.
3. **`dt=0` trap**: `proj.prevPhysicsTick` was overwritten with the current value *before* collision detection → rollback `dt` was always 0 → the fix never ran. **Whenever computing a timestep via subtraction, verify the field has not already been overwritten** (solved by adding `prevUpdatePhysicsTick`).
4. **Unit/size differences**: Small `Ship3D` designs (AABB half-extent 140 m) vs combat test ships (3,000 m scale) — AABB size directly dictates hit difficulty (a projectile 431 m off basically always misses a 140 m box). Always confirm actual target dimensions first.
5. **Circular-orbit tests mask non-circular bugs**: Early tests all used circular-orbit ships (analytical position via cache), so bugs in the non-circular branch (direct `CurrentOrbit` reads) stayed hidden. **Test scenarios must cover both orbit modes.**
6. **Do not spawn test ships overlapping**: `CompDebugShipSpawner` computed angle using `DateTime.Now.Millisecond`; identical milliseconds → two ships completely overlapped → triggered the stuck-in-barrel path. Give test ships clearly distinct orbital parameters.

### 5. Verification Environment Notes

- Debug build test path: `CompDebugShipSpawner` deploys G1/G2 (non-circular small ships, AABB half-extent ~140 m) to duel and verify hits.
- Log path: `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log`
- Build command: `MSBuild PioneerFramework.csproj /p:Configuration=Debug` (outputs to `1.6\Assemblies\`)
- Local branch is 2 commits ahead of remote and unpushed (DLL conflict resolved keeping local version) — remember to push first if sharing results next session.
