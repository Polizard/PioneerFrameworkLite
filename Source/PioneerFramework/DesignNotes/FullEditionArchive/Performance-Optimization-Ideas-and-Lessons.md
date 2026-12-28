> [English Translation](#english-translation)

# 性能优化 · 脑洞与经验合集

> 合并日期：2026-08-06
> 合并来源：《计算合并优化-思路探讨.md》 + 《驾驭CPU-冷门技巧调研.md》（两份已并入本篇并删除）
> 环境前提：RimWorld 跑 **Mono**（.NET Framework 4.8 API 表面）——无 SIMD/硬件 Intrinsics，标量 double 即最优形态
> 关联：落地计划见 [ToDoList.md](./ToDoList.md)；审计与已落地项见 [Space-Combat-Perf-Optimization-Audit-Checklist.md](./Space-Combat-Perf-Optimization-Audit-Checklist.md)；Morton 外部参考见 `已弃置/morton_*.md` 三份（已弃置）

---

## 0. 落地情况核查（2026-08-06）

### 已落地（代码验证 ✅）

| 优化项 | 代码位置 |
|---|---|
| 圆轨 per-tick 位置/速度缓存（cachedPosTick/cachedVelTick） | `SpaceEntityGroup.GetCircularPositionAtTick/VelocityAtTick` |
| `GetPhysicsTickSafe` 静态缓存（cachedTsm + ReferenceEquals 失效） | `TimeScaleManager.cs` |
| 武器脏标记 + 版本缓存（weaponsDirty/WeaponsVersion/InvalidateWeapons，"零 List 分配"） | `SpaceEntity.cs` + `CombatManager.cs`（L755 注释） |
| 覆盖格盒体化（CoverCells 恒产出完整矩形盒，存 6 int，零分配） | `CombatGrid.cs`（L53/L273） |
| Morton 索引 + DDA 走格（QueryRayHit） | `SpaceEntity.cs` |
| 网格回收百分比斩杀（DrainEmptyCells 双路径） | `CombatGrid.cs` |
| 多格注册（AABB 覆盖格 + shipCoveredCells） | `CombatGrid.cs` |
| 速度分层碰撞模型（撞击等效/真爆炸） | `CombatManager.cs` |
| scratch 集合复用（projectileQueryResults 字段级 HashSet） | `CombatManager.cs` |
| `GetFrameId` 提升为每船一次 | `CombatGrid.cs` |

### 未落地（候选，见 ToDoList / 下文）

| 优化项 | 出处 | 状态 |
|---|---|---|
| O1 射弹弹道多项式（采样 + 泰勒插值） | ToDoList | ⬜ |
| O2 时间维度惰性宇宙（冻结无观察者轨道） | ToDoList | ⬜ |
| O3 能量漂移测量 | ToDoList | ⬜ |
| TargetingSystem 降频 + 粗网格裁剪 | 审计热点 4 | ⬜ |
| 激光 FireRayWeapon 走网格 | 审计热点 5 | ⬜ |
| DDA 3 步上限复核（隧穿隐患，O1 相关） | 审计/本文 §5 | ⬜ |
| 格内列表去重（fCell.ships Contains/Remove O(n)） | 审计 | ⬜ |
| 星历材料表（每 tick 预计算源数组） | 本文 §2.3 | ⬜ |
| GetBodyLocalState 合并（pos/vel 一次算） | 本文 §2.1 | ⬜ |
| 版本号缓存（orbitVersion 替代 tick 键） | 本文 §4.5-V1 | ⬜ |
| 角度递推（含四重锚点 + 倍角跳跃） | 本文 §3.6 | ⬜ |
| struct 字段链整块复制提升 | 本文 §4.3-D3 | ⬜ |
| 接口返回类型装箱枚举器修复 | 本文 §4.3-D1 | ⬜ |
| ConcurrentBag → 预分配数组 | 本文 §4.6-P2 | ⬜ |
| Morton 键化网格（Dictionary<ulong, Cell>） | 本文 §4.3-D5 | ⬜ |
| 热路径日志 #if DEBUG 门控 | 本文 §4.3 | ⬜ |
| Parallel 阈值化 + 预热 | 本文 §4.6-P1 | ⬜ |
| 相位分离错峰 | 本文 §4.2-T2 | ⬜ |

### 已否决（记录在案，不再考虑）

SIMD/PDEP/BMI2（Mono 环境无 API）、全局 Part Morton 索引（动态世界失效）、跳表/多级页表/完美哈希（300 部件过度设计）、FMA（调用边界吃掉收益）、全量 bitmask（收益噪声）、DVector3 SIMD（4.8 无 double 向量）、查表/多项式近似用于物理（误差累积）。

---

## 1. 表示层合并：bool / bitmask

### 1.1 技术事实

- **省**：内存占用（7 个 bool = 7 字节 → 1 个 byte）、缓存线、组合条件判断（`(flags & mask) == mask` 一次 AND）。
- **不省**：短链分支判断本身（JIT 下分支预测命中 >95%，收益噪声级）；Mono 无 SIMD，位运算只省内存不省指令。

### 1.2 值得做的落点

| 位置 | 现状 | 合并方式 |
|---|---|---|
| `SpaceEntity.cs` | 7 个 public bool | `[Flags] enum EntityFlags : byte`，getter 语义不变 |
| `SpaceEntityGroup.cs` | IsActive/IsMovable/IsCollidable/HasGravityWell + OrbitDirty | 同上 |
| 战斗/物理循环 | 6 处散落 `!IsActive \|\| !IsCollidable` | 收敛为派生属性 `IsSimulationEligible`，统一一致性 |

```csharp
[Flags] private enum EntityFlags : byte
{
    None = 0, CanInteract = 1 << 0, IsSelectable = 1 << 1, HasMap = 1 << 2,
    IsMapArchived = 1 << 3, IsMovable = 1 << 4, IsAffectedByGravity = 1 << 5, IsCollidable = 1 << 6,
}
private EntityFlags flags;
public bool IsCollidable => (flags & EntityFlags.IsCollidable) != 0;
```

定位：存档体积、序列化路径、字段语义、一致性；**不是性能优化，是一致性重构**。

### 1.3 明确不做

`WeaponInstance.CanFire`（每 tick 每武器至多一次）、`ProjectileInstance` 少量标志（每 2 tick 一次）、"getter 从 byte 解包"反模式（JIT 下与读 bool 等价）。

---

## 2. 计算层共享：真正的合并

合并的本质 = **冗余计算消除 + 表示方式选择**。

### 2.1 公式合并：`GetBodyLocalPosition` + `GetBodyLocalVelocity`

两者是同一套 cos/sin/refX/refY 的两种组合：

```
pos = R·(cos·refX + sin·refY)
vel = ωR·(-sin·refX + cos·refY)
```

现状两次调用 = 2 Cos + 2 Sin + 2 `GetOrbitFrame`（normalize + 叉积）。合并为 `GetBodyLocalState(bodyId, tick, out pos, out vel)`，一次 Cos/Sin 出两个量。**常数缓存**：`angularVelocity` 与 `OrbitFrame` 对同一 body 不随 tick 变，应缓存而非每次重算。

### 2.2 幂运算合并（已做对，保持）

`ComputeBodyAccelJerk_Expanded`：`invR = 1/sqrt(rSq)` → `invRSq = invR·invR` → `invR3 = invRSq·invR`，全程一次 `Math.Sqrt`，教科书式（r²→r³ 用乘法递推）。

### 2.3 共享计算（材料表模式）——最猛的一把

把"每个消费者各自算一遍"变成"每 tick 算一次，所有人共享"。对应两处热路径：

1. **Fast 档子步放大**：`UpdateAllMovements` 中 `subSteps=8`，8 次子步循环每次对每 moon 重算 `GetBodyLocalPosition/Velocity`——同一批天体的 Cos/Sin 每 tick 算 8 遍 × 每 group 各自算一遍；
2. **射弹 × 引力源**：`ComputeProjectileGravity` 每射弹对每源调 `GetBodyWorldPosition`——弹幕战 = 射弹数 × 源数 次完整三角函数。

```csharp
// 每物理 tick，并行积分前顺序预计算一次（材料表）
DVector3[] bodyLocalPos = new DVector3[bodyCount];  // 按 bodyId 索引
DVector3[] bodyLocalVel = new DVector3[bodyCount];
for (int i = 0; i < bodyCount; i++)
    CelestialBodyManager.GetBodyLocalState(i, tick, out bodyLocalPos[i], out bodyLocalVel[i]);

// N 体积分、射弹引力、轨道保持全部只读数组
```

收益：消子步 8 倍重复采样、消"射弹 × 源"乘性开销、连续数组缓存友好、**并行区只读天然线程安全**。配套：whitelist `Contains` 移出子步循环（循环提升）。

### 2.4 循环提升

- `MultiBodyAccelJerk` 内 whitelist `Contains` → 提出子步循环（whitelist 在子步期间不变）；
- `UpdateAllMovements` 内 `GetBodyLocalPosition(primaryBody.bodyId, currentTick + UPDATE_INTERVAL_TICKS)` → 走材料表。

---

## 3. sqrt 与三角函数的量化分析

### 3.1 本质区别

| 函数 | 实现 | 单次成本 |
|---|---|---|
| `Math.Sqrt` | x64 `sqrtsd` 指令（可内联） | ~10-20 周期 |
| `Math.Sin/Cos/Tan` | libm 调用（不可内联），.NET 4.8 无 `Math.SinCos` | ~30-60ns |

**三角函数单位成本是 sqrt 的 5~10 倍，且唯一随"组数 × 月球数 × 子步数"乘性放大。**

### 3.2 调用点分布（热路径）

| 调用点 | 每次成本 | 频率 |
|---|---|---|
| `GetBodyLocalPosition` / `GetBodyLocalVelocity` | 2 libm 各 + `GetOrbitFrame`（**重复算同一份 cos/sin**） | 每 2 tick × 组 × 源 × 子步 |
| `GetCircularPositionAtTick` | 2 libm | 每 tick 每圆轨组首次 miss（Fast 档一帧 8 次 miss） |
| 同函数 `Cross(...).normalized` | 叉积 + 1 sqrt（**轨道常数，应缓存**） | 每 miss 一次 |
| `ComputeProjectileGravity` | 每源 `GetBodyWorldPosition` | 每射弹 × 每源 |
| `GetCentralBodyOffset` | 1 次 `GetBodyLocalPosition` | 每 tick × 每圆轨组 |

### 3.3 量化估算（Fast 档、30 组、1 行星 + 3 月、50 射弹）

```
N-body 星历（每 2 tick）：30 组 × 4 源 × 8 子步 × 2 方法 × 2 libm = 3840 次 ≈ 154µs
  对照：积分器本体乘加 ≈ 48µs → 三角成本 ≈ 积分本体 3 倍
射弹引力（每 2 tick）：50 × 4 × 2 ≈ 400 次 ≈ 16µs
圆轨解析（每帧，Fast）：20 组 × 8 tick × 4 libm ≈ 26µs
结论：Fast 档三角每 2 tick ~170-200µs，是最大单一热点。
```

### 3.4 优化手段（按收益）

1. **星历合并 + 材料表**：3840 → 8 次，收益 ~150µs/2tick；
2. **角度递推**（见 3.6）：线性相位用 `sin(θ+Δ)=sinθ·cosΔ+cosθ·sinΔ`（4 乘 2 加 ~2ns），`cosΔ/sinΔ` 每实体常数，libm 归零；
3. **版本号缓存**（见 4.5-V1）：圆轨 Fast 档 8 次 miss → 1 次；
4. **yDir 常数缓存**：`Cross(normal, radialRef).normalized` 只依赖轨道常数，`EnterCircularOrbit` 时缓存；
5. **射弹引力走材料表**：消"射弹 × 源"乘性开销。

### 3.5 明确不做

sqrt 牛顿迭代/查表（`sqrtsd` 已指令级）、查表/多项式近似用于物理（误差累积进轨道，只适合 `GetOrbitPathUnity` 渲染预览）、FMA（调用边界吃掉收益）。

**查表法澄清**：现代 libm 是"范围归约 + 多项式逼近"不是查表；double 精度下查表插值表太大 + 随机访问 cache miss。本项目角度是百万弧度量级，range reduction 无法避免，**递推可完全绕开**。

### 3.6 角度递推的误差安全性

- **数学性质**：sin/cos 递推 = 旋转矩阵乘法，特征值 `|λ|=1`——**中性稳定**，误差线性增长而非指数爆炸。
- **量化**：double 每步 ~2 ulp ≈ 2.2e-16 rad/步；1 游戏天 ~1.3e-11 rad（7000km 轨道 ~0.1mm），1 游戏年 ~1cm。需求 ≥1m，余量 10⁴~10⁵ 倍。
- **四重锚点护栏**：① 每 60000 tick 精确 `Math.Sin/Cos` 重锚；② `Enter/ExitCircularOrbit`/`InvalidateOrbitCache` 变更时重锚；③ 存档恢复重锚（递推状态不序列化）；④ 惰性重锚（长时间未查询直接重锚）。
- **倍角跳跃（任意 tick 查询）**：`sin(2θ)=2sinθcosθ` 翻倍，O(log Δtick) 步跳任意远，零 libm。
- **确定性边界**：与直接 `Math.Sin/Cos` 比对 1e6 tick 后 ~1e-9 差异——不是 bug，全链路统一走递推即确定，或重锚 + 容差 1e-9。
- **约束**：物理积分（N 体角度非线性）绝不能用，只用于圆轨解析与天体星历。

---

## 4. 冷门技巧调研

### 4.1 已核实的原版机制（Rimsage）

| 机制 | 意义 |
|---|---|
| tick 循环"时间驱动回填"：一帧 0~2×倍率 个 tick，`clock.ElapsedMilliseconds > 45.45f` 硬保护 | Fast 档 8x 一帧最多 ~16 tick → `UPDATE_INTERVAL_TICKS=2`+`subSteps=8` = 每帧最多 64 次 N 体积分；time-slicing 意义是压平峰值 |
| `GameComponentTick()` 每 tick；`GameComponentUpdate()` 每帧（**暂停也执行**） | "暂停也要跑"的工作放 Update |
| 原版 `TickList` 按 `GetHashCode() % interval` 随机入桶 | 低频任务按 hash 分摊而非顺序 |
| `Game.GetComponent<T>()` 是 components 列表线性查找 | 静态缓存组件引用 |
| `GenDate.DayOfYear` 本体 ~10ns | patch 的 prefix 若比本体贵即负优化 |

### 4.2 时序操控

- **T1 TickList 式 hash 分摊**（★4/中）：顺序 `index % N` 会让同类实体峰值挤同一 tick；hash 固定入桶随机化。相位避开 2 的幂倍数。
- **T2 相位分离错峰**（★3/中）：`CombatManager` 与 `SpaceGameComp` 全挤同一 2-tick 边界，峰值 tick 是相邻 3~5 倍；无依赖阶段挪奇数 tick。风险：阶段间顺序依赖（`SyncAllShipsToGrid` 先于 `CheckShipCollisions`）。
- **T3 时间预算驱动增量任务**（★4/中）：`BATCH_SIZE` 固定批次的坑是慢元素超预算；用 `Environment.TickCount`（~10ns）记起点 + 游标续跑。适合 `MapArchiveManager`。
- **T4 节流写法**（★2/确认）：`lastUpdateTick + interval` 优于 `tick % interval`（回绕/跳 tick 会错位）。`CombatManager` 的 `% 2` 待统一。

### 4.3 数据与内存

- **D1 接口返回类型破坏 struct 枚举器**（★5/中）：`GetEntityIds()` 返回 `IReadOnlyCollection<int>` → `foreach` 装箱 `HashSet<T>.Enumerator`，每次遍历隐形分配。改返回 `HashSet<int>` 零分配。中招：`ConsumeGroupDeltaV`/`ApplyExplosionDamage`/`CheckSegmentGroupHit`/`SyncAllShipsToGrid`/`GetGroupRadius`/`GetGroupMass`/`UpdateWeapons`。
- **D2 yield 迭代器分配**（★4/小-中）：`GetAllGroups()`/`GetGroupsInRange`（嵌套 yield 两层状态机）；内部热路径直接遍历 `groups.Values`（零分配），yield 留 UI。
- **D3 struct 字段链整块复制**（★5/大）：`group.CurrentOrbit` 是 64B struct，`CurrentOrbit.position.x` 每次求值复制整块到栈。热循环外 `OrbitState orbit = group.CurrentOrbit;` 提升。风险：写路径保持原样（拷贝语义）。
- **D4 并行结果预分配数组**（★4/中-大）：ConcurrentBag 每次 Add 可能 new node + 枚举顺序不定。`Parallel.For(0, count, i => results[i] = ...)` 无锁零分配，按输入序。伪共享：元素多按线程分块。
- **D5 Morton 键化网格**（★4/中）：`Dictionary<(int,int,int), Cell>` → `Dictionary<ulong, Cell>`（坐标 +2^20 后 `Morton3D.Encode`）。注意 21 位范围（±2M 格）。

### 4.4 计算代数

- **M1 sqrt 别用牛顿迭代**：`sqrtsd` 已指令级；牛顿替代是 x87 时代遗产。
- **M2 角度递推**（★5/大）：见 3.6。
- **M3 GetBodyLocalState 合并**：见 2.1，优先级最高。
- **M4 查表只用于渲染/预览**：物理不可用；UI/`GetOrbitPathUnity` 可用。

### 4.5 版本号缓存 / 惰性失效

- **V1 tick 号缓存 → 版本号缓存**（★5/大）：`GetCircularPositionAtTick` per-tick 缓存键在 Fast 档一帧 8 tick 全 miss；圆轨参数只在 Enter/Exit/碰撞分离时变 → `orbitVersion`（变更 ++）+ `lastCachedTick` 双键，每帧 8 次重算 → 1 次。同款适用 `CombatGrid.cachedGravityTick`。
- **V2 失效点收敛**：版本号是"变更计数"不是"时间"；weaponsVersion 全网 3 处失效点是教科书。
- **V3 缓存哨兵用 int**：double 键在 `deltaReal * scale`（1/60、8）下同 tick 可能差 1 ULP → miss 率高于预期。键用 `(int)Math.Round(physicsTick)`。

### 4.6 多线程与确定性

- **P1 Parallel 阈值化 + 预热**（★3/中）：<~64 元素分区开销超过收益；首调触发线程创建（~几十 ms），加载时预热。两分支走同一套写入逻辑。
- **P2 确定性 = 按输入序写结果**（★4/中-大）：ConcurrentBag 枚举顺序由调度决定 → 顺序敏感阶段（撞行星销毁级联、dV 消耗）不确定。预分配数组 + 按索引处理。浮点本身确定，**破坏点是聚合顺序与共享写**。
- **P3 并行区严禁懒缓存/共享可变状态**（★5/红线）：`ComputeGroupPhysics` 并行区当前写 `group.CurrentOrbit.velocity += burnDv`、懒缓存字段——"碰巧安全"（每 group 独占 + 主线程屏障后读）。**"并行前顺序填充、并行区只读"是唯一安全形态**。
- **P4 档位/子步路径改变物理序列**：`subSteps=1` 与 `8` 是两条积分序列 → 切档轨迹跳变。跨档位确定性需固定权威子步数。
- **P5 超线程假核**：纯 FPU 负载超线程无增益，`MaxDegreeOfParallelism = ProcessorCount - 1`。

### 4.7 Harmony 与引擎层

- **H1 prefix 短路未必划算**（★4/中）：`GenDate.DayOfYear` 本体 ~10ns，prefix 里 `GetComponent` + double 运算贵 3~5 倍。加廉价快速路径——Normal 档直接 `return true`；组件引用切静态缓存。
- **H2 Postfix ref 参数按需声明**：不改写不声明 `ref`；能 `return false` 短路就短路。
- **H3 Transpiler 真相**：一次性成本，运行时零额外；代价是维护性不是性能。
- **H4 GetComponent 静态缓存**（★3/中）：推广 `GetPhysicsTickSafe` 模式到 `CelestialBodyManager`/`CombatGrid`/`SpaceGameComp`/`CombatManager`。
- **H5 委托缓存替代反射**：`Delegate.CreateDelegate` 已做对；`AccessTools.Field(...).GetValue` 每次 ~100ns，应静态缓存。

### 4.8 坑表（看起来对，实际是坑）

| 技巧 | 真相 |
|---|---|
| Mono 上 SIMD 向量化 | Unity 桌面 Mono JIT 无自动向量化，`Vector<T>` 退化标量 |
| Unity Job System / Burst | RimWorld 不打包 `Unity.Jobs`/`Unity.Burst`，mod 无法引用 |
| `[MethodImpl(AggressiveInlining)]` 过度 | 代码膨胀 + i-cache 压力；只给确凿热点叶子函数 |
| `Parallel` 内嵌套 `Parallel` | 线程池饥饿 + 潜在死锁 |
| FMA 优化 | .NET 4.8 无 `Math.FusedMultiplyAdd`，Mono 不自动融合；`FmaSupportTest` 的"JIT 优化"用例是假的（两函数体相同，只查 OS 平台） |
| 手写 `& (n-1)` 替代 `% n` | JIT 对常量 2 的幂已自动优化 |
| ConcurrentBag 线程安全 = 顺序无关 | 线程安全 ≠ 顺序确定（见 P2） |
| `DateTime.Now` 测耗时 | ~100ns+ 受时钟跳变影响；用 `Environment.TickCount`（~10ns） |
| 共享 `System.Random` 于并行区 | 非线程安全；`[ThreadStatic]` 或 seed+threadIdx |
| `List.Remove(proj)` O(n) | 倒序 `RemoveAt(i)`；机动队列用 `Queue<T>.Dequeue` |

---

## 5. Morton 文档审阅结论（2026-08-06）

审阅对象：`已弃置/morton_extreme_optimization.md`、`已弃置/morton_hit_detection (1).md`、`已弃置/multi_projectile_optimization.md`（2026-08-06 移入已弃置）。

**来源疑点**：`multi_projectile_optimization.md` 代码引用路径全是 `d:/Games/PF/PioneerFramework-master/...`（非当前项目）；文件名带 `(1)`；`morton_extreme_optimization.md` 是 Python 示意 + 营销式措辞。判定为**外部参考/AI 生成设计稿**，行号大概率对不上当前代码。

**✅ 成立且值得做**：
1. **射弹完整 DDA 走格**：`GetShipsNearProjectile` 硬编码 `maxSteps = 3`，速度 × 时间加速跨过 ≥4 格时末端船漏检（隧穿）。去上限走完整 DDA 是正确修复。已入 ToDoList。
2. **网格键 Morton 化 + OFFSET**：与 D5 一致；`OFFSET = 1<<20` 解决负坐标返回 0。注意 21 位限制（±2M 格 × 20km = ±4×10⁷km 世界范围）。

**❌ 不成立或过度**：
1. **PDEP/PEXT + AVX2 SIMD**：`System.Runtime.Intrinsics.X86` 是 .NET Core 3.0+ API，Mono/.NET 4.8 无此命名空间，编译不过；且用 float（轨道尺度 7e6m 下仅 ~0.5m 精度）；AVX2 对 double 只 4 路。
2. **全局 Part Morton 索引**：缓存 `worldPos` 却"部署时重建"——船每 2 tick 在动，索引几秒全过时。替代：爆炸扫描用 `GetGroupsInRange` 粗网格。
3. **跳表/多级页表/完美哈希**：文档自己承认"300 部件两次二分 ≈ 18 次比较全在 L1 不输跳表"。300 部件规模全部过度设计。

---

## 6. 涉及文件

- `Base/Orbital/CelestialBodyManager.cs`：`GetBodyLocalPosition/Velocity`（合并候选）、`GetOrbitFrame`（常数缓存候选）
- `Base/Orbital/NBodyIntegrator.cs`：`MultiBodyAccelJerk`（whitelist 提升）、`ComputeBodyAccelJerk_Expanded`（幂合并已做对）
- `Base/Game/SpaceGameComp.cs`：`UpdateAllMovements`（材料表注入点 ~L663-687、ConcurrentBag → 数组、Parallel 阈值化）
- `Base/Game/TimeScaleManager.cs`：静态缓存（已做）、V3 哨兵 int 化
- `Base/Game/CalendarAndSunPatch.cs`：H1 prefix 快速路径
- `SpatialIndexing/CombatGrid.cs`：`ComputeProjectileGravity`（材料表）、`GetShipsNearProjectile`（DDA 上限）、Morton 键化
- `SpatialIndexing/SpatialGrid3D.cs`：Morton 键化
- `SpatialIndexing/Morton3D.cs`：负坐标/越界处理（审计问题）
- `Base/Core/SpaceEntity.cs` / `SpaceEntityGroup.cs`：bitmask 序列化、eligibility 统一、V1 版本号缓存、D3 struct 提升、D1 接口装箱、yDir 常数缓存
- `Combat/CombatManager.cs`：日志 DEBUG 门控、相位分离、激光走网格、targeting 降频
- `Combat/TargetingSystem.cs`：降频 + 粗网格
- `ThreadSafety/`：O3 能量漂移测量、DeterminismTest 扩展

---

*本篇为脑洞与经验合集，不含已落地的代码改动（落地状态见 §0 核查表与 ToDoList.md）。*

---

## English Translation

# Performance Optimization · Ideas & Lessons Learned

> Merged: 2026-08-06
> Merged sources: *Computation Merging Optimization — Brainstorm.md* + *Taming the CPU — Niche Tricks Research.md* (both merged into this document and deleted)
> Environment premise: RimWorld runs on **Mono** (.NET Framework 4.8 API surface) — no SIMD/hardware intrinsics; scalar `double` is the optimal form
> Related: Implementation plan in [ToDoList.md](./ToDoList.md); audit & landed items in [Space-Combat-Perf-Optimization-Audit-Checklist.md](./Space-Combat-Perf-Optimization-Audit-Checklist.md); external Morton references in three deprecated `已弃置/morton_*.md` files

---

## 0. Implementation Status Audit (2026-08-06)

### Landed (Code Verified ✅)

| Optimization | Code Location |
|---|---|
| Circular orbit per-tick pos/vel cache (`cachedPosTick`/`cachedVelTick`) | `SpaceEntityGroup.GetCircularPositionAtTick/VelocityAtTick` |
| `GetPhysicsTickSafe` static cache (`cachedTsm` + `ReferenceEquals` invalidation) | `TimeScaleManager.cs` |
| Weapon dirty flag + version cache (`weaponsDirty`/`WeaponsVersion`/`InvalidateWeapons`, "zero List allocation") | `SpaceEntity.cs` + `CombatManager.cs` (L755 comment) |
| Covered-cell boxification (`CoverCells` always outputs a full rectangular box, stores 6 ints, zero allocation) | `CombatGrid.cs` (L53/L273) |
| Morton index + DDA cell traversal (`QueryRayHit`) | `SpaceEntity.cs` |
| Grid reclamation percentage culling (`DrainEmptyCells` dual path) | `CombatGrid.cs` |
| Multi-cell registration (AABB covered cells + `shipCoveredCells`) | `CombatGrid.cs` |
| Velocity-tiered collision model (equivalent impact / true explosion) | `CombatManager.cs` |
| Scratch collection reuse (`projectileQueryResults` field-level `HashSet`) | `CombatManager.cs` |
| `GetFrameId` hoisted to once per ship | `CombatGrid.cs` |

### Not Landed (Candidates, see ToDoList / below)

| Optimization | Source | Status |
|---|---|---|
| O1 Projectile trajectory polynomial (sampling + Taylor interpolation) | ToDoList | ⬜ |
| O2 Time-dimension lazy universe (freeze unobserved orbits) | ToDoList | ⬜ |
| O3 Energy drift measurement | ToDoList | ⬜ |
| `TargetingSystem` throttling + coarse grid culling | Audit Hotspot 4 | ⬜ |
| Laser `FireRayWeapon` using spatial grid | Audit Hotspot 5 | ⬜ |
| Re-evaluate DDA 3-step cap (tunneling risk, O1-related) | Audit / §5 below | ⬜ |
| Deduplicate in-cell ship list (`fCell.ships` `Contains`/`Remove` O(n)) | Audit | ⬜ |
| Ephemeris material table (per-tick precomputed source array) | §2.3 below | ⬜ |
| Merge `GetBodyLocalState` (compute pos/vel together) | §2.1 below | ⬜ |
| Version-number caching (`orbitVersion` replacing tick key) | §4.5-V1 below | ⬜ |
| Angle recurrence (with 4x anchor + double-angle jump) | §3.6 below | ⬜ |
| Struct field-chain copy hoisting | §4.3-D3 below | ⬜ |
| Fix boxed enumerator from interface return type | §4.3-D1 below | ⬜ |
| `ConcurrentBag` → preallocated array | §4.6-P2 below | ⬜ |
| Morton-keyed grid (`Dictionary<ulong, Cell>`) | §4.3-D5 below | ⬜ |
| Hot-path logging gated behind `#if DEBUG` | §4.3 below | ⬜ |
| `Parallel` thresholding + warmup | §4.6-P1 below | ⬜ |
| Phase separation / staggering | §4.2-T2 below | ⬜ |

### Rejected (On Record, Do Not Reconsider)

SIMD/PDEP/BMI2 (no API on Mono), global Part Morton index (invalidated by dynamic world), skip list / multi-level page table / perfect hashing (over-engineered for 300 parts), FMA (call boundary eats the gain), full bitmasking (gains are noise), `DVector3` SIMD (no double vector in 4.8), lookup tables / polynomial approximation for physics (error accumulation).

---

## 1. Representation-Layer Merging: `bool` / Bitmask

### 1.1 Technical Facts

- **Saves**: Memory footprint (7 `bool`s = 7 bytes → 1 `byte`), cache lines, combined condition checks (`(flags & mask) == mask` is one AND).
- **Does not save**: Short branch checks themselves (branch prediction hits >95% under JIT, gains are noise-level); Mono has no SIMD, so bitwise ops save memory, not instructions.

### 1.2 Worthwhile Locations

| Location | Current | Merge Approach |
|---|---|---|
| `SpaceEntity.cs` | 7 public `bool`s | `[Flags] enum EntityFlags : byte`, getter semantics unchanged |
| `SpaceEntityGroup.cs` | `IsActive`/`IsMovable`/`IsCollidable`/`HasGravityWell` + `OrbitDirty` | Same as above |
| Combat/physics loops | 6 scattered `!IsActive \|\| !IsCollidable` | Consolidate into derived property `IsSimulationEligible` for consistency |

```csharp
[Flags] private enum EntityFlags : byte
{
    None = 0, CanInteract = 1 << 0, IsSelectable = 1 << 1, HasMap = 1 << 2,
    IsMapArchived = 1 << 3, IsMovable = 1 << 4, IsAffectedByGravity = 1 << 5, IsCollidable = 1 << 6,
}
private EntityFlags flags;
public bool IsCollidable => (flags & EntityFlags.IsCollidable) != 0;
```

Positioning: save size, serialization path, field semantics, consistency; **not a performance optimization, a consistency refactor**.

### 1.3 Explicitly Skip

`WeaponInstance.CanFire` (at most once per weapon per tick), few flags on `ProjectileInstance` (once per 2 ticks), "getter unpacks from byte" anti-pattern (equivalent to reading a `bool` under JIT).

---

## 2. Compute-Layer Sharing: True Merging

The essence of merging = **eliminating redundant computation + choosing representation**.

### 2.1 Formula Merge: `GetBodyLocalPosition` + `GetBodyLocalVelocity`

Both are two combinations of the same `cos`/`sin`/`refX`/`refY`:

```
pos = R·(cos·refX + sin·refY)
vel = ωR·(-sin·refX + cos·refY)
```

Currently two calls = 2 Cos + 2 Sin + 2 `GetOrbitFrame` (normalize + cross product). Merge into `GetBodyLocalState(bodyId, tick, out pos, out vel)` to compute both from one Cos/Sin. **Constant caching**: `angularVelocity` and `OrbitFrame` do not change with tick for the same body and should be cached rather than recomputed every time.

### 2.2 Power Operation Merge (Already Right — Keep)

`ComputeBodyAccelJerk_Expanded`: `invR = 1/sqrt(rSq)` → `invRSq = invR·invR` → `invR3 = invRSq·invR`, one `Math.Sqrt` total—textbook (`r²→r³` by multiplication recurrence).

### 2.3 Shared Computation (Material Table Pattern) — The Strongest Lever

Turn "every consumer computes it independently" into "compute once per tick, shared by everyone." Applies to two hot paths:

1. **Fast-mode substep amplification**: `subSteps=8` in `UpdateAllMovements`; the 8 substep iterations recompute `GetBodyLocalPosition/Velocity` for every moon—the same bodies' Cos/Sin run 8 times per tick × once per group;
2. **Projectile × gravity source**: `ComputeProjectileGravity` calls `GetBodyWorldPosition` for every source per projectile—in bullet-hell fights that is `projectiles × sources` full trig calls.

```csharp
// 每物理 tick，并行积分前顺序预计算一次（材料表）
DVector3[] bodyLocalPos = new DVector3[bodyCount];  // 按 bodyId 索引
DVector3[] bodyLocalVel = new DVector3[bodyCount];
for (int i = 0; i < bodyCount; i++)
    CelestialBodyManager.GetBodyLocalState(i, tick, out bodyLocalPos[i], out bodyLocalVel[i]);

// N 体积分、射弹引力、轨道保持全部只读数组
```

*(Comments: Precompute sequentially once per physics tick before parallel integration (material table); indexed by `bodyId`; N-body integration, projectile gravity, and orbit keeping all read the array read-only.)*

Benefits: Eliminates 8x redundant substep sampling, eliminates `projectiles × sources` multiplicative cost, contiguous array is cache-friendly, **read-only in parallel region is naturally thread-safe**. Companion: hoist whitelist `Contains` out of the substep loop (loop-invariant code motion).

### 2.4 Loop Hoisting

- Hoist whitelist `Contains` in `MultiBodyAccelJerk` out of the substep loop (whitelist doesn't change across substeps);
- Route `GetBodyLocalPosition(primaryBody.bodyId, currentTick + UPDATE_INTERVAL_TICKS)` in `UpdateAllMovements` through the material table.

---

## 3. Quantitative Analysis of `sqrt` vs. Trig Functions

### 3.1 Fundamental Difference

| Function | Implementation | Per-Call Cost |
|---|---|---|
| `Math.Sqrt` | x64 `sqrtsd` instruction (inlineable) | ~10–20 cycles |
| `Math.Sin/Cos/Tan` | libm call (not inlineable), no `Math.SinCos` in .NET 4.8 | ~30–60ns |

**Trig functions cost 5–10x more per call than `sqrt`, and are the only thing that scales multiplicatively with `groups × moons × subSteps`.**

### 3.2 Call Site Distribution (Hot Paths)

| Call Site | Cost per Call | Frequency |
|---|---|---|
| `GetBodyLocalPosition` / `GetBodyLocalVelocity` | 2 libm each + `GetOrbitFrame` (**recomputing same cos/sin**) | Every 2 ticks × groups × sources × subSteps |
| `GetCircularPositionAtTick` | 2 libm | First miss per tick per circular group (8 misses/frame in Fast) |
| Same function `Cross(...).normalized` | Cross product + 1 sqrt (**orbital constant, should cache**) | Once per miss |
| `ComputeProjectileGravity` | `GetBodyWorldPosition` per source | Per projectile × per source |
| `GetCentralBodyOffset` | 1 `GetBodyLocalPosition` | Every tick × circular groups |

### 3.3 Quantitative Estimate (Fast Mode, 30 Groups, 1 Planet + 3 Moons, 50 Projectiles)

```
N-body 星历（每 2 tick）：30 组 × 4 源 × 8 子步 × 2 方法 × 2 libm = 3840 次 ≈ 154µs
  对照：积分器本体乘加 ≈ 48µs → 三角成本 ≈ 积分本体 3 倍
射弹引力（每 2 tick）：50 × 4 × 2 ≈ 400 次 ≈ 16µs
圆轨解析（每帧，Fast）：20 组 × 8 tick × 4 libm ≈ 26µs
结论：Fast 档三角每 2 tick ~170-200µs，是最大单一热点。
```

*(Translation: N-body ephemeris (every 2 ticks): 30 groups × 4 sources × 8 substeps × 2 methods × 2 libm = 3840 calls ≈ 154µs. Comparison: integrator multiply-adds ≈ 48µs → trig cost ≈ 3× integrator body. Projectile gravity (every 2 ticks): 50 × 4 × 2 ≈ 400 calls ≈ 16µs. Circular orbit analytic (per frame, Fast): 20 groups × 8 ticks × 4 libm ≈ 26µs. Conclusion: in Fast mode, trig takes ~170–200µs every 2 ticks—the single largest hotspot.)*

### 3.4 Optimizations (Ordered by Payoff)

1. **Merge ephemeris + material table**: 3840 → 8 calls, saves ~150µs/2 ticks;
2. **Angle recurrence** (see 3.6): for linear phase use `sin(θ+Δ)=sinθ·cosΔ+cosθ·sinΔ` (4 muls, 2 adds, ~2ns); `cosΔ`/`sinΔ` constant per entity, libm drops to zero;
3. **Version-number cache** (see 4.5-V1): circular orbit misses in Fast mode drop from 8 to 1 per frame;
4. **`yDir` constant cache**: `Cross(normal, radialRef).normalized` depends only on orbital constants; cache in `EnterCircularOrbit`;
5. **Projectile gravity via material table**: eliminates `projectiles × sources` multiplicative cost.

### 3.5 Explicitly Skip

Newton iteration / lookup tables for `sqrt` (`sqrtsd` is already instruction-level), lookup tables / polynomial approximation for physics (errors accumulate into orbits; only suitable for `GetOrbitPathUnity` render preview), FMA (call boundary eats the gain).

**Lookup table clarification**: Modern libm uses "range reduction + polynomial approximation," not lookup tables; at double precision, interpolation tables are too large and random access causes cache misses. Angles in this project are on the order of millions of radians so range reduction is unavoidable; **recurrence bypasses it completely**.

### 3.6 Error Safety of Angle Recurrence

- **Mathematical property**: sin/cos recurrence = rotation matrix multiplication, eigenvalues `|λ|=1`—**neutrally stable**, error grows linearly rather than exponentially.
- **Quantification**: `double` incurs ~2 ulp ≈ `2.2e-16` rad/step; 1 game day ≈ `1.3e-11` rad (~0.1mm on a 7000km orbit), 1 game year ≈ ~1cm. Requirement is ≥1m, leaving `10⁴–10⁵×` margin.
- **Quadruple anchor guardrails**: ① Re-anchor with exact `Math.Sin/Cos` every 60,000 ticks; ② Re-anchor on `Enter/ExitCircularOrbit`/`InvalidateOrbitCache`; ③ Re-anchor on save load (recurrence state is not serialized); ④ Lazy re-anchor (directly re-anchor if not queried for a long time).
- **Double-angle jump (arbitrary tick query)**: `sin(2θ)=2sinθcosθ` doubling jumps any distance in `O(log Δtick)` steps with zero libm calls.
- **Determinism boundary**: ~`1e-9` difference vs direct `Math.Sin/Cos` after `1e6` ticks—not a bug; deterministic as long as the whole chain uses recurrence, or re-anchor + `1e-9` tolerance.
- **Constraint**: Never use for physics integration (N-body angles are nonlinear); use only for circular orbit analytics and celestial ephemeris.

---

## 4. Niche Tricks Research

### 4.1 Verified Vanilla Mechanisms (Rimsage)

| Mechanism | Implication |
|---|---|
| Tick loop "time-driven backfill": `0~2×multiplier` ticks per frame, hard cap `clock.ElapsedMilliseconds > 45.45f` | Fast mode 8x runs up to ~16 ticks/frame → `UPDATE_INTERVAL_TICKS=2`+`subSteps=8` = up to 64 N-body integrations/frame; time-slicing flattens peaks |
| `GameComponentTick()` runs per tick; `GameComponentUpdate()` runs per frame (**even when paused**) | Put "must run while paused" work in Update |
| Vanilla `TickList` randomly buckets by `GetHashCode() % interval` | Spread low-frequency tasks by hash instead of sequential order |
| `Game.GetComponent<T>()` linearly searches the components list | Cache component references statically |
| `GenDate.DayOfYear` body is ~10ns | If a patch prefix costs more than the body, it's a negative optimization |

### 4.2 Timing Control

- **T1 `TickList`-style hash bucketing** (★4/Med): Sequential `index % N` stacks same-type entity peaks on the same tick; fixed hashing randomizes buckets. Avoid power-of-two multiples for phase.
- **T2 Phase separation / staggering** (★3/Med): `CombatManager` and `SpaceGameComp` both crowd the same 2-tick boundary, making peak ticks 3–5× heavier than neighbors; move independent stages to odd ticks. Risk: ordering dependencies between stages (`SyncAllShipsToGrid` must precede `CheckShipCollisions`).
- **T3 Time-budgeted incremental tasks** (★4/Med): Fixed `BATCH_SIZE` fails when slow elements exceed budget; record start time with `Environment.TickCount` (~10ns) + resume cursor. Good for `MapArchiveManager`.
- **T4 Throttling pattern** (★2/Confirmed): `lastUpdateTick + interval` is better than `tick % interval` (wraparound/skipped ticks misalign). `% 2` in `CombatManager` should be unified.

### 4.3 Data and Memory

- **D1 Interface return type breaks struct enumerator** (★5/Med): `GetEntityIds()` returns `IReadOnlyCollection<int>` → `foreach` boxes `HashSet<T>.Enumerator`, causing hidden allocation on every iteration. Return `HashSet<int>` for zero allocation. Affected: `ConsumeGroupDeltaV`/`ApplyExplosionDamage`/`CheckSegmentGroupHit`/`SyncAllShipsToGrid`/`GetGroupRadius`/`GetGroupMass`/`UpdateWeapons`.
- **D2 `yield` iterator allocations** (★4/Low-Med): `GetAllGroups()`/`GetGroupsInRange` (nested yield, two state machines); hot paths should iterate `groups.Values` directly (zero allocation), leaving `yield` for UI.
- **D3 Struct field-chain full-copy** (★5/High): `group.CurrentOrbit` is a 64B struct; every `CurrentOrbit.position.x` copies the whole struct to the stack. Hoist `OrbitState orbit = group.CurrentOrbit;` outside hot loops. Risk: keep write paths as-is (copy semantics).
- **D4 Preallocated array for parallel results** (★4/Med-High): `ConcurrentBag` may allocate a node on each `Add` and has nondeterministic enumeration order. `Parallel.For(0, count, i => results[i] = ...)` is lock-free, zero-alloc, and preserves input order. False sharing: chunk by thread when element count is large.
- **D5 Morton-keyed grid** (★4/Med): `Dictionary<(int,int,int), Cell>` → `Dictionary<ulong, Cell>` (coordinate `+2^20` then `Morton3D.Encode`). Mind the 21-bit range (±2M cells).

### 4.4 Computational Algebra

- **M1 Don't use Newton iteration for `sqrt`**: `sqrtsd` is already instruction-level; Newton replacement is an x87-era relic.
- **M2 Angle recurrence** (★5/High): See 3.6.
- **M3 Merge `GetBodyLocalState`**: See 2.1, highest priority.
- **M4 Lookup tables only for rendering/preview**: Never for physics; OK for UI/`GetOrbitPathUnity`.

### 4.5 Version-Number Caching / Lazy Invalidation

- **V1 Tick-key cache → version-number cache** (★5/High): `GetCircularPositionAtTick` per-tick cache key misses all 8 ticks per frame in Fast mode; circular orbit parameters only change on Enter/Exit/collision separation → dual key `orbitVersion` (`++` on change) + `lastCachedTick` reduces 8 recomputes/frame to 1. Same applies to `CombatGrid.cachedGravityTick`.
- **V2 Converge invalidation points**: A version number is a "change count," not "time"; the 3 invalidation points across `weaponsVersion` are textbook.
- **V3 Use `int` for cache sentinels**: `double` keys under `deltaReal * scale` (`1/60`, `8`) can differ by 1 ULP for the same tick → higher miss rate than expected. Use `(int)Math.Round(physicsTick)`.

### 4.6 Multithreading and Determinism

- **P1 `Parallel` thresholding + warmup** (★3/Med): Below ~64 elements, partitioning overhead exceeds gains; first call spawns threads (~tens of ms), so warm up at load. Both branches share the same write logic.
- **P2 Determinism = write results in input order** (★4/Med-High): `ConcurrentBag` iteration order is scheduler-dependent → order-sensitive stages (planet-impact destruction cascades, dV consumption) become nondeterministic. Preallocated array + process by index. Floating point itself is deterministic; **what breaks it is aggregation order and shared writes**.
- **P3 Never lazily cache or share mutable state inside parallel regions** (★5/Red Line): `ComputeGroupPhysics`'s parallel region currently writes `group.CurrentOrbit.velocity += burnDv` and lazy cache fields—"safe by coincidence" (exclusive per group + read after main-thread barrier). **"Sequential fill before parallel, read-only inside parallel" is the only safe form**.
- **P4 Speed tier/substep path changes physics sequence**: `subSteps=1` and `8` are two different integration sequences → trajectories jump when switching speeds. Cross-speed determinism requires a fixed authoritative substep count.
- **P5 Hyper-threading pseudo-cores**: Pure FPU workloads see no benefit from HT; use `MaxDegreeOfParallelism = ProcessorCount - 1`.

### 4.7 Harmony and Engine Layer

- **H1 Prefix short-circuit may not pay off** (★4/Med): `GenDate.DayOfYear` body is ~10ns; a prefix calling `GetComponent` + double math costs 3–5× more. Add a cheap fast path—in Normal mode directly `return true`; statically cache component references.
- **H2 Declare Postfix `ref` parameters only when needed**: Don't declare `ref` if not mutating; short-circuit with `return false` when possible.
- **H3 Transpiler truth**: One-time cost, zero runtime overhead; the cost is maintainability, not performance.
- **H4 Static cache for `GetComponent`** (★3/Med): Propagate the `GetPhysicsTickSafe` pattern to `CelestialBodyManager`/`CombatGrid`/`SpaceGameComp`/`CombatManager`.
- **H5 Delegate caching instead of reflection**: `Delegate.CreateDelegate` is already right; `AccessTools.Field(...).GetValue` costs ~100ns each and should be statically cached.

### 4.8 Pitfalls Table (Looks Right, Actually a Trap)

| Trick | Truth |
|---|---|
| SIMD vectorization on Mono | Unity desktop Mono JIT has no auto-vectorization; `Vector<T>` degrades to scalar |
| Unity Job System / Burst | RimWorld does not ship `Unity.Jobs`/`Unity.Burst`; mods cannot reference them |
| Overusing `[MethodImpl(AggressiveInlining)]` | Code bloat + i-cache pressure; use only on proven hot leaf functions |
| Nested `Parallel` inside `Parallel` | Thread pool starvation + potential deadlock |
| FMA optimization | .NET 4.8 lacks `Math.FusedMultiplyAdd`, Mono doesn't auto-fuse; `FmaSupportTest`'s "JIT optimization" case is fake (identical function bodies, only checks OS platform) |
| Manual `& (n-1)` instead of `% n` | JIT already optimizes constant power-of-two modulo |
| `ConcurrentBag` thread-safe = order-independent | Thread-safe ≠ deterministic order (see P2) |
| Timing with `DateTime.Now` | ~100ns+ and affected by clock jumps; use `Environment.TickCount` (~10ns) |
| Sharing `System.Random` in parallel regions | Not thread-safe; use `[ThreadStatic]` or seed + threadIdx |
| `List.Remove(proj)` O(n) | Reverse-loop `RemoveAt(i)`; use `Queue<T>.Dequeue` for maneuver queue |

---

## 5. Morton Document Review Conclusions (2026-08-06)

Reviewed: `已弃置/morton_extreme_optimization.md`, `已弃置/morton_hit_detection (1).md`, `已弃置/multi_projectile_optimization.md` (moved to deprecated on 2026-08-06).

**Source doubts**: Code paths in `multi_projectile_optimization.md` all point to `d:/Games/PF/PioneerFramework-master/...` (not this project); filename has `(1)`; `morton_extreme_optimization.md` has Python pseudocode + marketing phrasing. Classified as **external reference / AI-generated design drafts**; line numbers likely don't match current code.

**✅ Valid and worth doing**:
1. **Full DDA traversal for projectiles**: `GetShipsNearProjectile` hardcodes `maxSteps = 3`; when `velocity × timeScale` crosses ≥4 cells, ships at the far end are missed (tunneling). Removing the cap for full DDA is the right fix. Added to ToDoList.
2. **Morton-keyed grid + OFFSET**: Matches D5; `OFFSET = 1<<20` solves negative coordinates returning 0. Mind the 21-bit limit (±2M cells × 20km = ±4×10⁷km world span).

**❌ Invalid or excessive**:
1. **PDEP/PEXT + AVX2 SIMD**: `System.Runtime.Intrinsics.X86` is a .NET Core 3.0+ API; Mono/.NET 4.8 lacks this namespace and won't compile; also uses `float` (only ~0.5m precision at 7e6m orbit scale); AVX2 only does 4-wide `double`.
2. **Global Part Morton index**: Caches `worldPos` yet "rebuilds on deployment"—ships move every 2 ticks, so the index goes stale in seconds. Alternative: use `GetGroupsInRange` coarse grid for explosion scans.
3. **Skip list / multi-level page table / perfect hashing**: The doc itself admits "for 300 parts, two binary searches ≈ 18 comparisons fit in L1 and don't lose to skip lists." Entirely over-engineered at 300-part scale.

---

## 6. Involved Files

- `Base/Orbital/CelestialBodyManager.cs`: `GetBodyLocalPosition/Velocity` (merge candidate), `GetOrbitFrame` (constant cache candidate)
- `Base/Orbital/NBodyIntegrator.cs`: `MultiBodyAccelJerk` (whitelist hoist), `ComputeBodyAccelJerk_Expanded` (power merge already right)
- `Base/Game/SpaceGameComp.cs`: `UpdateAllMovements` (material table injection point ~L663–687, `ConcurrentBag` → array, `Parallel` thresholding)
- `Base/Game/TimeScaleManager.cs`: static cache (done), V3 `int` sentinel
- `Base/Game/CalendarAndSunPatch.cs`: H1 prefix fast path
- `SpatialIndexing/CombatGrid.cs`: `ComputeProjectileGravity` (material table), `GetShipsNearProjectile` (DDA cap), Morton keying
- `SpatialIndexing/SpatialGrid3D.cs`: Morton keying
- `SpatialIndexing/Morton3D.cs`: negative coordinate / out-of-bounds handling (audit issue)
- `Base/Core/SpaceEntity.cs` / `SpaceEntityGroup.cs`: bitmask serialization, eligibility unification, V1 version-number cache, D3 struct hoisting, D1 interface boxing, `yDir` constant cache
- `Combat/CombatManager.cs`: DEBUG-gated logging, phase separation, laser via grid, targeting throttling
- `Combat/TargetingSystem.cs`: throttling + coarse grid
- `ThreadSafety/`: O3 energy drift measurement, `DeterminismTest` extension

---

*This document is a collection of ideas and lessons learned and contains no landed code changes (see §0 audit table and `ToDoList.md` for implementation status).*
