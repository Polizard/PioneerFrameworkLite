> [English Translation](#english-translation)

# 碰撞性能对照：我们 vs KSA/Bepu · Sable/Rapier（2026-10-19）

> 状态：**2026-10-19 晚 P0（加载期预热 + 子段钟）+ hoisted 矩阵 + solver 预计算 + P4 CCD 采样复用已落地；clip 负结果门失败回退；sorted/SAP 区间包含漏对已修复（SAP 穷举 + 接触按 Order 排序）；初始接触走 clip 预过滤；P5 同格配对先做枚举快速路径（9 ms → 0.8 ms 台架），但游戏内 01:34 读数证明全链仍 4–8 ms/步、枚举不是瓶颈 ⇒ 已改为每船精确扫掠 AABB + 格内 SAP（500m 间距 256 艘 32,640 原始对 → 0 候选 / 110 µs），部署 `52FE15D3…`**；P1.1 跨 epoch 复用因实测复用=0 已删除；其余仍是计划/待验证。
> 口径：不以“平均亚毫秒”为达标。按 **每单位工作的常数因子 · 最坏情况 · 冷启动 · 规模上限** 对照。
> 对象：
> - **KSA**：同代自研引擎 + BepuPhysics v2（源码 `D:\tmp\ksa\src`，反编译基准）
> - **Sable**：Create 航空学物理库，Rapier 3D（Rust）经 JNI（见 `多part实施计划-20261016.md` §4）
> - **宿主 RimWorld/CE**：运行环境基线（同主线程 tick 模型）
> 我们的读数：Release 台架 + 2026-10-19 游戏内日志（`B9228EA6…` / 后续热态轮）。
> 验证台架：`Source/PioneerFramework.Tests/CollisionPlanValidationBench.cs`（只读诊断，未改生产；Release 跑）。

---

## §0 结论

1. **当前 256 件、稀疏空间的主场景，绝对碰撞开销不落后**：碰撞后 300 步平均 20.9–23.6 µs/步，热态单次碰撞链 0.42–0.52 ms；这比跑一套连续刚体引擎便宜得多。
2. **落后的是“每单位工作”的常数因子**：我们一次 256 件接触大约做 **6 次全量 part 收集**（`EnsurePartBoxes` 2 次 + 位置投影 2 轮 × 2 组）。Release 台架实测：完整收集 **76–87 µs/次**（256 件全 identity，约 341 ns/件），6 次约 **0.46–0.52 ms**；**相对几何缓存实测只省 37–54%**（不是 73%）——因为缓存构建本身≈一次完整收集，缓存平移仍要构造 `PartAabb`。
3. **落后的是最坏情况**：同格 **256 艘配对枚举实测 9–16 ms**（64 艘已 0.93–0.97 ms）；CCD 每采样 O(nA×nB)，64×64 的 64 次采样仅重叠扫描就 **0.76 ms**（256×256 达 5.6 ms）；1000+ 件会进入 ms 级。
4. **落后的是冷启动**：首次 10 km/s 碰撞 7.7 ms、首次多点 24.5 ms、首次同步 1.35 ms、首次物理步 4.3 ms。热态同路径只有 0.4–0.5 ms / 20 µs。**JIT 是当前最大的用户可感成本，且是可消除的。**
5. **落后的是测量**：`[步耗时] 碰撞=` 是行星表面碰撞，不是船-船；第一轮 7.3 ms 曾被误读成算法成本。没有碰撞子段时钟，就无法证明“完美”。
6. **不建议整体换 Bepu/Rapier**。我们的事件驱动、解析轨道 + 碰撞窗口架构是对的；要抄的是它们的**局部持久结构、SoA/SIMD、warm start、接触受限步长**，不是引擎本身。

一句话：**不是“算法慢”，是“重复做同一件事 + 用错数据布局 + 冷启动没预热 + 最坏情况没封顶”。**

---

## §1 对照对象在做什么（有源码依据）

### 1.1 KSA / Bepu

| 项 | 事实 | 出处 |
|---|---|---|
| 接触物理频率 | `CONTACT_PHYSICS_RATE = 60f`；接近接触时把步长压到 1/60 s，并带自适应子步 | `KSA/KSA/PhysicsBubble.cs:77`、`PhysicsBubble.cs:1560+`、`:2280+` |
| 求解器 | Bepu `SolveDescription(8, 1)` = 8 个速度迭代、1 个子步 | `KSA/KSA/ConstraintSim.cs:223` |
| 并行 | `BepuWorkerDispatcher` + `ForEachVehicleParallel`；Bepu 内部按 worker 分发 | `ConstraintSim.cs:224`、`PhysicsBubble.cs` |
| 休眠 | `BodyActivityDescription(0.005f, 255)` + `Simulation.Sleeper` | `ConstraintSim.cs:249–256` |
| 船体模型 | **一船 = 一个动态刚体 + Compound/BigCompound**；零件是 compound child（局部 pose） | `ConstraintSim.cs:250`、`Vehicle.cs:2116` |
| 零件树 | `BigCompound` 自带 `Tree`，child 是局部 pose；narrowphase 用树枚举子对 | `BepuPhysics/Collidables/BigCompound.cs`、`Trees/Tree.cs:3641 GetOverlaps` |
| 窄相 | Bepu convex/compound 管线，speculative margin、persistent manifold、contact callback | `KSA/KSA/NarrowPhaseCallbacks.cs` |
| 求解 | Bepu solver：warm start、SIMD wide、按 island 批量 | `BepuPhysics/Solver.cs:109/1650` |
| CCD | Bepu `ContinuousDetection`（KSA 主要靠自适应步长，不靠 CCD） | `Collidables/ContinuousDetection.cs` |
| 诊断 | `PhysicsStepDiagnostics`：步长限制原因（Contact/Situation/FreefallEvent…）、子步数 | `KSA/KSA/PhysicsStepDiagnostics.cs` |

### 1.2 Sable / Rapier

| 项 | 事实 |
|---|---|
| 后端 | Rapier 3D（Rust）经 JNI（`dev.ryanhcode.sable`，`physics/impl/rapier/*`） |
| 时间模型 | 与 tick 解耦，默认 2 子步 ⇒ 40 Hz |
| 质量属性 | mass/CoM/惯量张量一等公民（`MassData`/`MassTracker`） |
| 碰撞体 | `RapierVoxelColliderBakery` 把 voxel 烘焙成图元 |
| 结构 | 刚体 + 约束族（fixed/rotary/free）；splitting 多刚体 |
| 求解 | Rapier：island、warm start、SIMD、CCD（具体开关以 Sable 配置为准） |

### 1.3 我们

| 项 | 事实 | 出处 |
|---|---|---|
| 时间步 | 常规 2 s/步；战斗 1/30 s/步（1/60 × 2）；30 步/s；**无接触受限降速** | `SpaceGameComp.UpdateAllMovements`、交接 §2.1 |
| 船级宽相 | 固定 20 km 格；扫掠注册 = 上一步当前格 ∪ 本步当前格；`HashSet<long>` 去重 | `CombatGrid.cs:20/401` |
| 零件表示 | group 刚体 + 每 part **世界 AABB 现算**；`PartAabb` ≈ 144 B AoS | `CombatManager.cs:1758`、`:113` |
| 窄相 | 嵌套 / 有序双指针 / SAP；OBB SAT；最多 8 接触 | `CombatManager.cs:1721–1860` |
| 求解 | 顺序冲量 6 迭代；每次冲量做四元数逆 + 旋转；无 warm start | `CollisionSolver.cs:59+` |
| 位置投影 | 最多 8 轮；每轮重新 `CollectPartAabbs` + `CollectPartContacts` | `CombatManager.cs:3094–3120` |
| CCD | 8..64 采样 + 8 次二分；每采样重收集 B；`PartsOverlap` O(nA×nB)；>2 km 或件数积 >4096 回退 | `CombatManager.cs:1276–1358` |
| 并行 | 单线程 | `CheckShipCollisions` |
| 休眠 | 无；停船仍每步枚举 | `SettleSweptBox` 只缩扫掠格 |
| 冷启动 | 首次命中各分支 JIT 7–25 ms | 交接 §4.5 第八/十次日志 |

---

## §2 逐层对照

| 层 | KSA/Bepu | Sable/Rapier | 我们 | 判断 |
|---|---|---|---|---|
| 时间步 | 接触 60 Hz，自适应，1 子步 | 40 Hz，2 子步 | 2 s / 1/30 s，无接触降速 | **差一档**：我们用 CCD 补，代价是精度/成本 |
| 船级宽相 | 动态 BVH + bubble/on-rails | Rapier BVH | 20 km 固定格 + 扫掠 + 哈希去重 | 稀疏场景我们更便宜；**同格密集 O(k²)** |
| 零件结构 | 一船一刚体 + BigCompound 局部树 | 刚体 + voxel 图元 | 每 part 世界 AABB 现算 | **架构级差距**：局部持久树 vs 每次世界重建 |
| 窄相 | Bepu convex/compound，speculative，persistent manifold | Rapier manifold | AABB/SAP + OBB SAT；8 接触上限 | 256 件够用；**大规模/复杂接触差** |
| 求解 | 8 迭代 + warm start + SIMD + 世界逆惯量 | 迭代 + warm start + SIMD | 6 迭代，标量 double，每次冲量四元数逆 | **2–5× 常数 + 静置稳定性差** |
| CCD | 自适应步长 + Bepu continuous | Rapier CCD | 采样 + 二分 + O(n²) overlap | **精度和成本都落后**；当前只保证“撞上” |
| 并行 | Bepu worker + vehicle jobs | Rapier 可并行 | 单线程 | 256 件不需要；**1000+ 的上限** |
| 休眠 | Bepu sleeper | Rapier island sleep | 无 | 空闲场景每步仍付固定成本 |
| 冷启动 | 启动期预热/长生命周期 | 原生 Rapier，JNI 预热 | 首次路径 JIT 7–25 ms | **用户可感最大差距** |
| 测量 | PhysicsStepDiagnostics + profiler | Rapier counters | PerfProbe；子段缺失；曾误标 | **无法证明完美** |

---

## §3 我们的实测账（Release / 游戏内）

### 3.1 热态

- 256 件对撞后 300 步：**平均 20.9–23.6 µs/步，最慢 37–51 µs，>2 ms 尖峰 0**。
- 空场 300 步：`[碰撞链成本] 总 平均=2.6–3.0 µs｜船对=0.8–1.1 µs`。
- 热态 10 km/s 碰撞：**船对 0.42–0.52 ms**（第 2/3 次点击；第 1 次 7.7 ms 是 JIT）。
- 热态多点：侧靠尾巴每步 ≤~300 µs，300 步平均 3–19 µs。
- 窄相台架：`GetPartAabbSystem` **209.9 ns/件**（完整收集见 §3.2）；`CollectPartContacts` 256×256 **37.0 µs**；最深对 **20.9 µs**；solver 8 接触 × 6 迭代 **1.7–8.9 µs**（单位惯量到随机惯量/姿态的口径）。

### 3.2 256 件碰撞的成本分解（完整收集台架 + 代码路径推算）

旧的 `209.9 ns/件` 只量了 `GetPartAabbSystem`；**完整 `CollectPartAabbs`（含 `PartAabb` 构造 + List.Add）Release 实测 76–87 µs/次（256 件全 identity，约 341 ns/件）**。

```
6 次完整收集（Ensure 2 + 投影 2 轮 × 2）   约 0.46–0.52 ms
3 次 CollectPartContacts（37 µs/次）        约 0.11 ms
solver（1.7–8.9 µs，取决于惯量/姿态）       约 0.002–0.009 ms
------------------------------------------------
合计                                       约 0.57–0.64 ms（推算）
```

- 256 件接触**尚无同口径的实机子段读数**；日志里 0.42–0.52 ms 是 10 km/s 爆炸路径，不是同一件事。必须先加子段钟。
- 6 次收集占总成本约 **80%**，所以“重复几何”这个方向是对的；但**相对几何缓存只省 37–54%**：缓存构建≈一次完整收集，缓存平移仍要构造 `PartAabb`。缓存后总成本约 **0.35–0.45 ms**，不是 50–100 µs。
- 剩下的最大单项变成 3 次 `CollectPartContacts`（111 µs）；要再往下走必须动接触收集本身（SoA/SIMD/减少投影轮次），不是继续做几何缓存。
- `ObbObbSat` 完整 **340.8 ns/对**；其中 `Axes` 两根只占 **3.7%**——**预存轴几乎不解决问题**；要治 OBB 必须是矩阵式 SAT 或减少 OBB 候选对。密集团实测 OBB 窄相是 AABB 的 **2.4–13×**（多次运行，方差大）。

### 3.3 冷启动

| 路径 | 首次 | 热态 |
|---|---|---|
| 10 km/s 碰撞 | 7.7 ms | 0.42–0.52 ms |
| 多点/侧靠 | 14.4–24.5 ms | ≤0.3 ms/步 |
| 同步 | 1.35 ms | 21–26 µs |
| 第一个物理步 | 4.3 ms | 亚 µs |
| 交会引导重规划 | 2.1 ms | —（30 s 到点才重算） |

合成组预热已证明手法有效：首次组物理 **4.3 ms → 193 µs**。

**纯函数隔离冷启动台架（Release，单独进程只跑这一条）**：

| 函数 | 首次（多次运行范围） | 第二次 |
|---|---|---|
| `CollectPartContacts` 256×256 | **1,760–2,318 µs** | 20–25 µs |
| `TryFindDeepestPartPair` 256×256 | **525–660 µs** | 17–23 µs |
| `CollisionSolver.Resolve` 1 接触 | **4,386–5,573 µs** | 1.4–1.7 µs |

三项合计 ≈ **6.7–8.5 ms**，覆盖多点/多接触首次执行的大部分。**10 km/s 的 7.7 ms 是 `ResolveTunneled` → `TriggerExplosion`/AoE/伤害路径，不经过 solver**；要消它必须单独预热爆炸/伤害分支（有副作用，需隔离），纯函数预热覆盖不到。
solver 预热 200 次内**没有观察到 tier-1 尖峰**（最大 1.3 µs@第 11 次）⇒ 加载期调用几十次足够，不必只调一次。

---

## §4 差距排序（按“完美口径”的用户可感 × 可避免程度，2026-10-19 台架修正）

1. **冷启动 JIT（8.5 ms 纯函数 + 爆炸/伤害另计）**：最大、最可避免。纯函数预热后多点/多接触首步应 <1 ms；10 km/s 爆炸路径仍需单独预热。
2. **同格密集船对（256 艘 9–16 ms；64 艘 0.93–0.97 ms）**：比原估高一个数量级，是规模上限的头号悬崖；且 9 ms 里大部分是哈希/迭代器开销，不是真实撞击对数。
3. **part 世界几何重复收集（0.46–0.52 ms 中约 80%）**：相对缓存逐位等价，但只省 37–54%（缓存构建≈一次完整收集）；缓存后还剩 0.35–0.45 ms。
4. **CCD 采样 + O(n²)**：64×64 每次重叠扫描 11.9 µs，64 次采样仅扫描就 0.76 ms；128×128 1.6 ms；256×256 5.6 ms。再加上每采样重收集 B，实际更高。KSA 用接触受限 60 Hz，我们还在 2 s 步上补采样。
5. **接触收集（3 × 37 µs = 111 µs）**：几何缓存之后的最大单项；要进 0.1 ms 必须动它。
6. **solver 常数因子**：预计算世界逆惯量实测 **1.4–7.5×（多次运行；中位约 4×）**（8 接触 × 6 迭代 8.9 → 1.9 µs），但只占总碰撞成本的 ~1%，优先级低。
7. **SAT 轴预计算**：`Axes` 两根只占完整 SAT 的 **3.7%**，**这条路基本不解决问题**；OBB 密集团是 AABB 的 2.4–13×（多次运行，方差大），要治得换矩阵式 SAT 或减少候选对。
8. **无休眠/单线程**：256 件不需要；1000+ 是上限。
9. **测量缺失**：没有子段时钟，前 8 项无法逐项验收。

---

## §5 完美口径的工程目标（待 A/B 验证）

| 项 | 现在（实测） | 目标 | 手段 |
|---|---|---|---|
| 256 件单次碰撞 | 0.57–0.64 ms（推算） | **P1 后 0.35–0.45 ms；接触收集后 0.15–0.25 ms** | 相对几何缓存 + 接触收集 SoA/SIMD；50–100 µs 需要更大改（少投影轮次/持久流形） |
| 单件完整收集 | 341 ns | **80–90 ns（缓存后）；SoA 后 30–60 ns** | 每实体矩阵只建一次；相对量缓存；避免 144 B AoS 拷贝 |
| solver 8 接触 × 6 迭代 | 8.9 µs（随机惯量/姿态） | **1.5–2 µs** | 预计算世界逆惯量（实测 1.4–7.5×（多次运行；中位约 4×））；warm start 另裁 |
| 1000+ 件窄相 | ms 级 | **待测** | 持久局部结构（不是 per-call BVH）+ SIMD；先量 |
| 同格 256 艘配对 | **9–16 ms**（64 艘 0.93–0.97 ms） | **枚举 ≤0.1 ms；全链 32k 真实候选约 1.6–3.2 ms（稀疏格 ≤1 ms）** | 每格 SAP + 数组注册表；先去 HashSet/迭代器开销 |
| CCD 64×64（1000 m/s） | 扫描 0.76 ms + 重收集 | **≤0.2 ms** | 相对几何缓存 + 局部 SAP/BVH；part 级 TOI 另裁 |
| 冷启动（多点/多接触） | 8.5 ms 纯函数 + 编排 | **<1 ms** | 加载期纯函数预热 + first-hit 标记 |
| 冷启动（10 km/s 爆炸） | 7.7 ms | **待测/需爆炸分支预热** | 爆炸/AoE/伤害的隔离预热；纯函数覆盖不到 |
| 帧尖峰 | 偶发 2–4 ms | **0 个 >2 ms（正常玩法）** | 逐项归因 + 降档/预算 |

> 这些是**工程目标**，不是已实现读数；每项都必须以同轮交错 A/B 钉死，收益 <5% 或风险高于收益就登记“判过不接”。

---

## §6 实现路径（2026-10-19 台架修订后的顺序）

> 修订顺序：**P0 纯函数预热 + 子段钟 → P5 同格密集 → P1 相对几何缓存 → P4 CCD → P3 solver → P2 SAT（判过不接）**。
> 理由：冷启动 8.5 ms 与同格 9–16 ms 是实测最大两项；几何缓存只省 37–54%；SAT 轴只占 3.7%。

### P0：先让“完美”可测 + 消掉最大冷启动

1. `CheckShipCollisions` 子段时钟：配对枚举 / 组缓存 / 球 / 扫掠 / part 收集 / 窄相 / 求解 / 投影 / CCD / 爆炸 / 伤害。**单独开关**，不要叠在常驻步钟上（10 段 × 2 次 ~20 ns ≈0.4 µs，会把 0.8 µs 的 `船对` 读数抬高 ~50%）。
2. `PerfProbe` 增加 **first-hit 标记**：首次执行单独记一行，稳态统计剔除；避免再把 JIT 当算法。
3. 把 `[步耗时] 碰撞=` 改名为 `行星碰撞=`，与船-船链彻底分开。
4. **加载期纯函数预热**（`FinalizeInit`，纯静态、无副作用）：`CollectPartContacts`、`TryFindDeepestPartPair`、`CollisionSolver.Resolve` 各调用若干次（建议 ≥32 次以触发 tier-1）。实测隔离冷启动分别 2.3 ms / 0.66 ms / 5.57 ms。
5. **爆炸/伤害路径另案**：10 km/s 的 7.7 ms 不经过 solver，纯函数预热覆盖不到；`TriggerExplosion`/AoE/伤害有副作用（日志、伤害、销毁），需要隔离的合成场景，不能直接塞进 FinalizeInit。
6. 补 64/128/256 艘同格、500/1000 m/s CCD 两组基线。

### P1：part 相对几何缓存（逐位等价，但只省 37–54%）

- **缓存范围 = 一个 `collisionCacheEpoch`（一个物理步）**。键必须含 **实体 `Rotation` + `partSetVersion` + part 自身 `rotationShip`/尺寸**；只按 `partSetVersion` 会在船转向后陈旧（`Rotation` 变化不增 `partSetVersion`）。
- 与 `EnsurePartBoxes` **合并**：构建缓存的那一次同时产出当步的 `ca.parts`，不要“先 build 再 collect”付两次。
- 每实体算一次 `abs(R)`；identity part 缓存实体系 `relMin/relMax`；带姿态 part 缓存 `centerOffset`、投影半尺寸、`worldRot`。
- 平移时保持原运算顺序：`entityPos = groupPos + entity.Position`，再 `entityPos + relMin`；**不要**缓存世界 AABB 后 `Min+δ`（那会差 1 ulp）。
- 位置投影轮次只做平移；CCD 采样复用 B 侧相对几何。
- 对拍：单实体 20 个随机组位置 × 256 件（含 16 件带自身姿态、noCollide 过滤）已证 Min/Max/Center/Half 逐位一致；多实体组、损毁件、Rotation 变更后的重建仍需覆盖。

### P2：SAT 轴预计算 —— **判过不接**

- 实测 `Axes` 两根只占完整 SAT 的 **3.7%**（Axes 6.4 ns vs SAT 340.8 ns/对）。预存轴收益 <5%，还会把 `PartAabb` 撑大、压坏缓存。
- OBB 密集团确实慢（AABB 的 2.4–13×（多次运行，方差大）），但主因是 15 轴循环，不是轴矩阵。**只有 OBB 密集团被实测为真实主场景时**，才另开“矩阵式 SAT”擂台；必须保留轴顺序/并列深度规则并做影子 A/B。
- 当前 `PartAabb` 的 `Rotation` 字段保留，不加轴。

### P3：solver 预计算（成立，但优先级低）

- `CollisionBodyState` 增加世界逆惯量（对称 3×3，double），`Resolve` 开头算一次。
- `EffectiveMass`/`ApplyImpulse` 改矩阵-向量，去掉每次冲量的 `Inverse(rotation)`。
- 实测：随机惯量/姿态 **8.87 → 1.93 µs（4.6×）**；单位惯量 **1.71 → 1.21 µs（1.4×）**；2000 随机例最大绝对差 **1.276e-15**（不是逐位，需跑全闸门/32 条验收）。
- 只占总碰撞约 1%；先不做也不影响大局。warm start 是语义变更，另裁。

### P4：CCD / 时间步（问题真实，方案未证）

- 实测 `PartsOverlap` 最坏：64×64 **11.9 µs/次**、128×128 25.0 µs、256×256 87.2 µs；64 次采样分别 **0.76 / 1.60 / 5.58 ms**（还只是重叠扫描，未含每采样重收集 B）。
- 第一步应做**相对几何缓存 + 每采样复用**，把重收集消掉；第二步把 `PartsOverlap` 换成 SAP/局部 BVH，避免 O(nA×nB)。
- “接触受限局部子步”会改时间语义，是用户裁定项；不要先写。
- 先量 500/1000 m/s 的真实触发率；若 CCD 很少触发，ms 级可接受，不必为它重构。

### P5：同格密集（比预估严重，优先做）

- 实测 `EnumerateShipPairs`：**64 艘 0.93–0.97 ms / 128 艘 1.20 ms / 256 艘 9–16 ms**（2016 / 8128 / 32640 对）。
- 分解：纯数组双重循环 256 艘 **7.7 µs**；加 `HashSet<long>` 去重变成 **4.17 ms**；网格版再翻到 **9.1 ms**（`Dictionary`/迭代器/GetFrameId 的剩余开销）。⇒ 9 ms 不是真实撞击对数，是数据结构开销；数组注册表 + 每格 SAP 有明确的下探空间。
- **已落地（三刀）**：
  - 第一刀：全单格快速路径（`AllShipsSingleCell`）⇒ 256 艘 **695–733 µs**（21–22 ns/对）。
  - 第二刀：按格快速路径（无关多格船不再一票否决）+ 混合格回退 ⇒ 新开一局含无关多格船时 **857.6 µs**（旧 9 ms）；距离无关（50 km vs 1e9 m 差 17 µs）。
  - **第三刀（游戏内读数后的修正）**：01:34 日志显示全链仍 **4–8 ms/步**，枚举快速路径没有改变游戏内成本——瓶颈是 32,640 对的逐对几何过滤（组缓存/球/扫掠盒），不是枚举。改为每船存**精确扫掠 AABB**（上一步∪本步；传送不扫掠），格内按 AABB 精确过滤：
    - 船少（≤8）二重循环；
    - 船多走**格内 SAP**（按 minX 排序后扫描，只输出精确相交对）；
    - 混合格回退也加同一 AABB 过滤。
  - 台架：256 艘同格 500 m 间距（互不重叠）**0 候选 / 109.9 µs**（原始格内对 32,640）；全部同点（最坏）仍 32,640 对 / 1.24 ms；64/128/256 全重叠 96/336/1,237 µs。
- 剩余：混合格（多格船与 256 艘同格）仍走回退路径，但其逐对几何也被 AABB 预过滤；极端“全部真重叠”的 C(n,2) 是真相交，不可再省。
- 必须用扫掠 AABB（上一步∪本步），不能用当前 AABB（会重新引入 10 km/s 漏配对）。

### P6：并行（后置）

- 256 件不并行；同格 9–16 ms 先做 P5；只有 P4/P5 证明单线程仍 >1 ms 且可分解时才考虑。Bepu 的 worker 模型可参考，但不要为此重构 ECS。

---

## §7 不建议做的事

| 项 | 原因 |
|---|---|
| 整体换 Bepu/Rapier | 我们是事件驱动轨道模拟，不是连续刚体；引入引擎会改架构/确定性/交付面 |
| per-call BVH 重建 | 已实测 512²/1024² 慢于 SAP；要做就做**持久局部树**，不是每次 `ArrayPool.Rent` 重建 |
| SAT 轴预计算 | `Axes` 只占完整 SAT 的 3.7%；收益 <5%，还会撑大 `PartAabb` |
| 256 件上多线程 | 20 µs 量级，线程调度/同步会吃掉收益 |
| 用平均 µs 当验收 | 完美口径看 first-hit、p99/max、规模斜率、每单位工作常数 |
| 为追 0.1 µs 改物理语义 | 位置投影 epsilon/warm start/CCD 口径都是语义变更，必须单独裁定 |

---

## §8 方案判定（一行一项）

| 方案 | 判定 | 证据 |
|---|---|---|
| P0 纯函数加载期预热 | **成立，优先做** | 隔离冷启动 2.3 + 0.66 + 5.57 = 8.5 ms；第二次调用 25/23/1.7 µs |
| P0 爆炸/伤害路径预热 | **未证** | 10 km/s 7.7 ms 不走 solver；有副作用，需隔离合成场景 |
| P0 子段钟 + first-hit | **成立，需门控** | 10 段计时会把 0.8 µs 的 `船对` 抬高 ~50%；单独开关 |
| P1 相对几何缓存 | **成立；逐位等价** | 20 位置 × 256 件 Min/Max/Center/Half 全逐位同；6 次收集省 37–54% |
| P2 SAT 轴预计算 | **判过不接** | Axes 6.4 ns vs 完整 SAT 340.8 ns/对，只占 3.7% |
| P3 solver 世界逆惯量 | **成立；非逐位** | 1.4–7.5×（多次运行；中位约 4×）；最大绝对差 1.3e-15；需全闸门 |
| P4 CCD 局部 BVH/SAP | **问题真实，方案未证** | 64 次采样 0.76/1.6/5.6 ms（64/128/256 件） |
| P5 同格精确 AABB/SAP | **已落地** | 枚举 9–16 ms → 0.8–1.2 ms；游戏内真正病灶是逐对几何 4–8 ms ⇒ 500m 间距 32,640 原始对 → 0 候选 / 110 µs；全重叠最坏仍 32,640 对 / 1.24 ms |
| P6 并行 | **后置** | 先做 P5；256 件单线程不值得并行 |

---

## §9 一句话给下一位

**碰撞平均已经够快，但“完美口径”下的实测排序是：冷启动 8.5 ms 纯函数（+爆炸路径另计）> 同格 256 艘的逐对几何过滤 4–8 ms（枚举只占 ~0.8 ms；已用精确扫掠 AABB/SAP 把不重叠的 32,640 对降到 0）> 6 次几何收集 0.46–0.52 ms（缓存只省 37–54%）> CCD 0.76–5.6 ms > 接触收集 111 µs > solver 1.4–7.5×（多次运行；中位约 4×）（总量占比 ~1%）。SAT 轴预计算实测只占 3.7%，不要再做。** 先预热纯函数、再加子段钟；同格先做精确 AABB/SAP，再做相对几何缓存；CCD 和爆炸预热要单独立项。

---

## English Translation

# Collision Performance Comparison: Us vs KSA/Bepu · Sable/Rapier (2026-10-19)

> Status: **On the evening of 2026-10-19, P0 (load-time warmup + sub-stage clocks) + hoisted matrix + solver precomputation + P4 CCD sample reuse landed; the clip negative-result gate failed and was rolled back; sorted/SAP interval-containment missed-pair bug was fixed (exhaustive SAP + contacts sorted by Order); initial contacts go through clip pre-filtering; P5 same-cell pairing first used an enumeration fast path (9 ms → 0.8 ms bench), but in-game 01:34 readings proved the full chain was still 4–8 ms/step and enumeration was not the bottleneck ⇒ switched to per-ship exact swept AABB + in-cell SAP (256 ships at 500m spacing: 32,640 raw pairs → 0 candidates / 110 µs), deployed `52FE15D3…`**; P1.1 cross-epoch reuse was deleted because measured reuse = 0; the rest remain planned/pending verification.
> Criterion: Do not use "average sub-millisecond" as the pass bar. Compare by **constant factor per unit of work · worst case · cold start · scale ceiling**.
> Subjects:
> - **KSA**: same-generation in-house engine + BepuPhysics v2 (source at `D:\tmp\ksa\src`, decompiled baseline)
> - **Sable**: Create aeronautics physics library, Rapier 3D (Rust) via JNI (see `多part实施计划-20261016.md` §4)
> - **Host RimWorld/CE**: runtime environment baseline (same main-thread tick model)
> Our readings: Release bench + 2026-10-19 in-game logs (`B9228EA6…` / subsequent warm-state rounds).
> Verification bench: `Source/PioneerFramework.Tests/CollisionPlanValidationBench.cs` (read-only diagnostics, production untouched; run in Release).

---

## §0 Conclusion

1. **In the current primary scenario of 256 parts in sparse space, absolute collision overhead does not lag behind**: 300 steps after collision average 20.9–23.6 µs/step, warm single collision chain 0.42–0.52 ms; this is far cheaper than running a continuous rigid-body engine.
2. **What lags is the constant factor "per unit of work"**: one 256-part contact performs roughly **6 full part collections** (`EnsurePartBoxes` ×2 + position projection 2 rounds × 2 groups). Release bench measurement: full collection is **76–87 µs/call** (256 parts all identity, ~341 ns/part), so 6 calls are ~**0.46–0.52 ms**; **relative geometry caching actually saves only 37–54%** (not 73%) — because building the cache itself ≈ one full collection, and translating cached entries still requires constructing `PartAabb`.
3. **What lags is the worst case**: same-cell **256-ship pair enumeration measures 9–16 ms** (64 ships already 0.93–0.97 ms); CCD is O(nA×nB) per sample, where 64 samples of 64×64 spend **0.76 ms** on overlap scans alone (256×256 reaches 5.6 ms); 1000+ parts enter the ms range.
4. **What lags is cold start**: first 10 km/s collision 7.7 ms, first multi-point 24.5 ms, first sync 1.35 ms, first physics step 4.3 ms. Warm same-path timings are only 0.4–0.5 ms / 20 µs. **JIT is currently the largest user-perceptible cost, and it is eliminable.**
5. **What lags is measurement**: `[步耗时] 碰撞=` is planet-surface collision, not ship-ship; the first-round 7.3 ms was once misread as algorithm cost. Without collision sub-stage clocks, "perfection" cannot be proven.
6. **Do not replace the whole engine with Bepu/Rapier**. Our event-driven, analytic-orbit + collision-window architecture is right; what to copy from them are **persistent local structures, SoA/SIMD, warm start, and contact-limited timesteps**, not the engine itself.

In one sentence: **It is not that "the algorithm is slow"; it is "repeating the same work + using the wrong data layout + un-warmed cold start + uncapped worst case".**

---

## §1 What the Comparison Targets Do (Source-Backed)

### 1.1 KSA / Bepu

| Item | Fact | Source |
|---|---|---|
| Contact physics rate | `CONTACT_PHYSICS_RATE = 60f`; near contact, clamps step to 1/60 s with adaptive substeps | `KSA/KSA/PhysicsBubble.cs:77`, `PhysicsBubble.cs:1560+`, `:2280+` |
| Solver | Bepu `SolveDescription(8, 1)` = 8 velocity iterations, 1 substep | `KSA/KSA/ConstraintSim.cs:223` |
| Parallelism | `BepuWorkerDispatcher` + `ForEachVehicleParallel`; Bepu dispatches internally by worker | `ConstraintSim.cs:224`, `PhysicsBubble.cs` |
| Sleeping | `BodyActivityDescription(0.005f, 255)` + `Simulation.Sleeper` | `ConstraintSim.cs:249–256` |
| Ship model | **One ship = one dynamic rigid body + Compound/BigCompound**; parts are compound children (local pose) | `ConstraintSim.cs:250`, `Vehicle.cs:2116` |
| Part tree | `BigCompound` carries its own `Tree`, children hold local poses; narrowphase uses tree to enumerate child pairs | `BepuPhysics/Collidables/BigCompound.cs`, `Trees/Tree.cs:3641 GetOverlaps` |
| Narrowphase | Bepu convex/compound pipeline, speculative margin, persistent manifold, contact callback | `KSA/KSA/NarrowPhaseCallbacks.cs` |
| Solve | Bepu solver: warm start, SIMD wide, batched by island | `BepuPhysics/Solver.cs:109/1650` |
| CCD | Bepu `ContinuousDetection` (KSA relies primarily on adaptive step size, not CCD) | `Collidables/ContinuousDetection.cs` |
| Diagnostics | `PhysicsStepDiagnostics`: step-limiting reason (Contact/Situation/FreefallEvent…), substep count | `KSA/KSA/PhysicsStepDiagnostics.cs` |

### 1.2 Sable / Rapier

| Item | Fact |
|---|---|
| Backend | Rapier 3D (Rust) via JNI (`dev.ryanhcode.sable`, `physics/impl/rapier/*`) |
| Time model | Decoupled from tick, default 2 substeps ⇒ 40 Hz |
| Mass properties | mass/CoM/inertia tensor are first-class citizens (`MassData`/`MassTracker`) |
| Colliders | `RapierVoxelColliderBakery` bakes voxels into primitives |
| Structure | Rigid bodies + constraint families (fixed/rotary/free); splitting multi-body |
| Solve | Rapier: island, warm start, SIMD, CCD (specific switches per Sable config) |

### 1.3 Us

| Item | Fact | Source |
|---|---|---|
| Timestep | Normal 2 s/step; combat 1/30 s/step (1/60 × 2); 30 steps/s; **no contact-limited slowdown** | `SpaceGameComp.UpdateAllMovements`, handoff §2.1 |
| Ship broadphase | Fixed 20 km grid; swept registration = previous-step cell ∪ current-step cell; `HashSet<long>` dedup | `CombatGrid.cs:20/401` |
| Part representation | group rigid body + per-part **world AABB computed on the fly**; `PartAabb` ≈ 144 B AoS | `CombatManager.cs:1758`, `:113` |
| Narrowphase | Nested / sorted two-pointer / SAP; OBB SAT; max 8 contacts | `CombatManager.cs:1721–1860` |
| Solve | Sequential impulse, 6 iterations; quaternion inverse + rotation per impulse; no warm start | `CollisionSolver.cs:59+` |
| Position projection | Up to 8 rounds; re-runs `CollectPartAabbs` + `CollectPartContacts` each round | `CombatManager.cs:3094–3120` |
| CCD | 8..64 samples + 8 bisections; re-collects B per sample; `PartsOverlap` O(nA×nB); falls back if >2 km or part-count product >4096 | `CombatManager.cs:1276–1358` |
| Parallelism | Single-threaded | `CheckShipCollisions` |
| Sleeping | None; parked ships still enumerated every step | `SettleSweptBox` only shrinks swept box |
| Cold start | First hit of each branch JITs 7–25 ms | handoff §4.5 logs #8/#10 |

---

## §2 Layer-by-Layer Comparison

| Layer | KSA/Bepu | Sable/Rapier | Us | Assessment |
|---|---|---|---|---|
| Timestep | Contact 60 Hz, adaptive, 1 substep | 40 Hz, 2 substeps | 2 s / 1/30 s, no contact slowdown | **One tier behind**: we compensate with CCD at the cost of accuracy/performance |
| Ship broadphase | Dynamic BVH + bubble/on-rails | Rapier BVH | 20 km fixed grid + swept + hash dedup | Cheaper in sparse scenes; **same-cell dense is O(k²)** |
| Part structure | One ship one body + BigCompound local tree | Rigid body + voxel primitives | Per-part world AABB recomputed on the fly | **Architectural gap**: persistent local tree vs per-call world rebuild |
| Narrowphase | Bepu convex/compound, speculative, persistent manifold | Rapier manifold | AABB/SAP + OBB SAT; 8-contact cap | Enough for 256 parts; **weak for large scale/complex contacts** |
| Solve | 8 iterations + warm start + SIMD + world inverse inertia | Iterative + warm start + SIMD | 6 iterations, scalar double, quaternion inverse per impulse | **2–5× constant + weaker resting stability** |
| CCD | Adaptive step + Bepu continuous | Rapier CCD | Sampling + bisection + O(n²) overlap | **Behind in both accuracy and cost**; currently only guarantees "hits" |
| Parallelism | Bepu worker + vehicle jobs | Rapier parallel-capable | Single-threaded | Unneeded at 256 parts; **ceiling for 1000+** |
| Sleeping | Bepu sleeper | Rapier island sleep | None | Idle scenes still pay fixed cost every step |
| Cold start | Startup warmup / long lifetime | Native Rapier, JNI warmup | First-path JIT 7–25 ms | **Largest user-perceptible gap** |
| Measurement | PhysicsStepDiagnostics + profiler | Rapier counters | PerfProbe; sub-stages missing; once mislabeled | **Cannot prove perfection** |

---

## §3 Our Measured Ledger (Release / In-Game)

### 3.1 Warm State

- 300 steps after 256-part head-on collision: **avg 20.9–23.6 µs/step, slowest 37–51 µs, 0 spikes >2 ms**.
- Empty field, 300 steps: `[碰撞链成本] 总 平均=2.6–3.0 µs｜船对=0.8–1.1 µs`.
- Warm 10 km/s collision: **ship pair 0.42–0.52 ms** (2nd/3rd click; 1st click 7.7 ms is JIT).
- Warm multi-point: side-scrape tail ≤~300 µs/step, 300-step avg 3–19 µs.
- Narrowphase bench: `GetPartAabbSystem` **209.9 ns/part** (full collection see §3.2); `CollectPartContacts` 256×256 **37.0 µs**; deepest pair **20.9 µs**; solver 8 contacts × 6 iterations **1.7–8.9 µs** (range from identity inertia to random inertia/orientation).

### 3.2 Cost Breakdown of 256-Part Collision (Full-Collection Bench + Code-Path Estimate)

The old `209.9 ns/part` measured only `GetPartAabbSystem`; **full `CollectPartAabbs` (including `PartAabb` construction + `List.Add`) measures 76–87 µs/call in Release (256 parts all identity, ~341 ns/part)**.

```
6 full collections (Ensure 2 + projection 2 rounds × 2)   ~0.46–0.52 ms
3 CollectPartContacts (37 µs/call)                         ~0.11 ms
solver (1.7–8.9 µs, depends on inertia/orientation)        ~0.002–0.009 ms
------------------------------------------------
Total                                                      ~0.57–0.64 ms (estimated)
```

- 256-part contact **still lacks an apples-to-apples in-game sub-stage reading**; the 0.42–0.52 ms in logs is the 10 km/s explosion path, not the same thing. Sub-stage clocks must be added first.
- The 6 collections account for ~**80%** of total cost, so the "repeated geometry" direction is right; however, **relative geometry caching actually saves only 37–54%**: cache build ≈ one full collection, and cache translation still constructs `PartAabb`. Post-cache total cost is ~**0.35–0.45 ms**, not 50–100 µs.
- The largest remaining single item becomes 3 × `CollectPartContacts` (111 µs); going lower requires touching contact collection itself (SoA/SIMD/fewer projection rounds), not further geometry caching.
- Full `ObbObbSat` is **340.8 ns/pair**; its two `Axes` calls account for only **3.7%** — **precomputing axes barely solves anything**; fixing OBB requires matrix-form SAT or fewer OBB candidate pairs. In dense clusters, measured OBB narrowphase is **2.4–13×** AABB (multiple runs, high variance).

### 3.3 Cold Start

| Path | First Hit | Warm State |
|---|---|---|
| 10 km/s collision | 7.7 ms | 0.42–0.52 ms |
| Multi-point / side-scrape | 14.4–24.5 ms | ≤0.3 ms/step |
| Sync | 1.35 ms | 21–26 µs |
| First physics step | 4.3 ms | sub-µs |
| Rendezvous guidance replan | 2.1 ms | — (recomputes only on 30 s mark) |

Synthetic-group warmup already proved the technique works: first group physics **4.3 ms → 193 µs**.

**Isolated pure-function cold-start bench (Release, dedicated process running only that item)**:

| Function | First Call (multi-run range) | Second Call |
|---|---|---|
| `CollectPartContacts` 256×256 | **1,760–2,318 µs** | 20–25 µs |
| `TryFindDeepestPartPair` 256×256 | **525–660 µs** | 17–23 µs |
| `CollisionSolver.Resolve` 1 contact | **4,386–5,573 µs** | 1.4–1.7 µs |

Total of the three ≈ **6.7–8.5 ms**, covering most of the first-execution cost of multi-point/multi-contact. **The 7.7 ms at 10 km/s is `ResolveTunneled` → `TriggerExplosion`/AoE/damage path and does not pass through the solver**; eliminating it requires warming the explosion/damage branch separately (has side effects, needs isolation), which pure-function warmup cannot cover.
No tier-1 spike was observed in 200 solver warmup calls (max 1.3 µs at call #11) ⇒ calling a few dozen times at load time is sufficient; no need to call only once.

---

## §4 Gap Ranking (User-Perceptible × Avoidable under "Perfection Criterion", Revised by 2026-10-19 Bench)

1. **Cold-start JIT (8.5 ms pure functions + explosion/damage separate)**: largest and most avoidable. After pure-function warmup, first multi-point/multi-contact step should be <1 ms; the 10 km/s explosion path still needs separate warmup.
2. **Same-cell dense ship pairs (256 ships 9–16 ms; 64 ships 0.93–0.97 ms)**: an order of magnitude higher than originally estimated, the #1 scale-ceiling cliff; and most of the 9 ms is hash/iterator overhead, not actual colliding pair count.
3. **Repeated part world-geometry collection (~80% of 0.46–0.52 ms)**: relative caching is bit-identical, but saves only 37–54% (cache build ≈ one full collection); 0.35–0.45 ms remains after caching.
4. **CCD sampling + O(n²)**: 64×64 overlap scan is 11.9 µs per call, 64 samples spend 0.76 ms scanning alone; 128×128 is 1.6 ms; 256×256 is 5.6 ms. Add per-sample B re-collection and actual cost is higher. KSA uses contact-limited 60 Hz; we still patch 2 s steps with sampling.
5. **Contact collection (3 × 37 µs = 111 µs)**: largest single item after geometry caching; must be tackled to reach 0.1 ms.
6. **Solver constant factor**: precomputing world inverse inertia measures **1.4–7.5× (multiple runs; median ~4×)** (8 contacts × 6 iterations 8.9 → 1.9 µs), but represents only ~1% of total collision cost; low priority.
7. **SAT axis precomputation**: the two `Axes` calls account for only **3.7%** of full SAT — **this route essentially solves nothing**; dense-cluster OBB is 2.4–13× AABB (multiple runs, high variance), so fixing it requires matrix-form SAT or fewer candidate pairs.
8. **No sleeping / single-threaded**: unneeded at 256 parts; ceiling for 1000+.
9. **Missing measurement**: without sub-stage clocks, the previous 8 items cannot be verified individually.

---

## §5 Engineering Targets for the Perfection Criterion (Pending A/B Verification)

| Item | Current (Measured) | Target | Means |
|---|---|---|---|
| 256-part single collision | 0.57–0.64 ms (estimated) | **0.35–0.45 ms after P1; 0.15–0.25 ms after contact collection** | Relative geometry cache + SoA/SIMD contact collection; 50–100 µs needs larger changes (fewer projection rounds / persistent manifold) |
| Single-part full collection | 341 ns | **80–90 ns (cached); 30–60 ns (SoA)** | Build each entity matrix once; cache relative quantities; avoid 144 B AoS copy |
| solver 8 contacts × 6 iterations | 8.9 µs (random inertia/orientation) | **1.5–2 µs** | Precomputed world inverse inertia (measured 1.4–7.5× (multiple runs; median ~4×)); warm start decided separately |
| 1000+ part narrowphase | ms range | **TBD** | Persistent local structure (not per-call BVH) + SIMD; measure first |
| Same-cell 256-ship pairing | **9–16 ms** (64 ships 0.93–0.97 ms) | **Enumeration ≤0.1 ms; full chain with 32k real candidates ~1.6–3.2 ms (sparse cell ≤1 ms)** | Per-cell SAP + array registry; remove HashSet/iterator overhead first |
| CCD 64×64 (1000 m/s) | Scan 0.76 ms + re-collection | **≤0.2 ms** | Relative geometry cache + local SAP/BVH; part-level TOI decided separately |
| Cold start (multi-point/multi-contact) | 8.5 ms pure functions + orchestration | **<1 ms** | Load-time pure-function warmup + first-hit marker |
| Cold start (10 km/s explosion) | 7.7 ms | **TBD / needs explosion-branch warmup** | Isolated warmup of explosion/AoE/damage; pure functions cannot cover it |
| Frame spikes | Occasional 2–4 ms | **0 spikes >2 ms (normal gameplay)** | Item-by-item attribution + downshifting/budgeting |

> These are **engineering targets**, not achieved readings; every item must be pinned down with same-round interleaved A/B testing. Gains <5% or risk > gain are recorded as "evaluated, not adopted".

---

## §6 Implementation Path (Order Revised by 2026-10-19 Bench)

> Revised order: **P0 pure-function warmup + sub-stage clocks → P5 same-cell dense → P1 relative geometry cache → P4 CCD → P3 solver → P2 SAT (evaluated, not adopted)**.
> Rationale: 8.5 ms cold start and 9–16 ms same-cell are the two largest measured items; geometry caching saves only 37–54%; SAT axes are only 3.7%.

### P0: Make "Perfection" Measurable + Eliminate Largest Cold Start

1. `CheckShipCollisions` sub-stage clocks: pair enumeration / group cache / sphere / swept / part collection / narrowphase / solve / projection / CCD / explosion / damage. **Separate toggle** — do not stack onto the always-on step clock (10 stages × 2 calls ~20 ns ≈ 0.4 µs would inflate the 0.8 µs `船对` reading by ~50%).
2. Add **first-hit marker** to `PerfProbe`: log first execution on its own line and exclude from steady-state stats; stop mistaking JIT for algorithm cost.
3. Rename `[步耗时] 碰撞=` to `行星碰撞=` to cleanly separate it from the ship-ship chain.
4. **Load-time pure-function warmup** (`FinalizeInit`, pure static, side-effect-free): call `CollectPartContacts`, `TryFindDeepestPartPair`, and `CollisionSolver.Resolve` several times each (recommend ≥32 calls to trigger tier-1). Isolated cold starts measure 2.3 ms / 0.66 ms / 5.57 ms respectively.
5. **Explosion/damage path handled separately**: the 7.7 ms at 10 km/s skips the solver, so pure-function warmup does not cover it; `TriggerExplosion`/AoE/damage have side effects (logs, damage, destruction) and require an isolated synthetic scene rather than going straight into `FinalizeInit`.
6. Add two baselines: 64/128/256 ships in the same cell, and 500/1000 m/s CCD.

### P1: Part Relative Geometry Cache (Bit-Identical, Saves 37–54%)

- **Cache scope = one `collisionCacheEpoch` (one physics step)**. Key must include **entity `Rotation` + `partSetVersion` + part's own `rotationShip`/dimensions**; keying only on `partSetVersion` goes stale after a ship rotates (`Rotation` changes do not increment `partSetVersion`).
- **Merge** with `EnsurePartBoxes`: the cache-building pass also outputs `ca.parts` for that step — do not pay twice by "build then collect".
- Compute `abs(R)` once per entity; identity parts cache entity-frame `relMin/relMax`; oriented parts cache `centerOffset`, projected half-extents, and `worldRot`.
- Preserve original evaluation order on translation: `entityPos = groupPos + entity.Position`, then `entityPos + relMin`; **do not** cache world AABB and add `Min+δ` (that differs by 1 ulp).
- Position projection rounds only translate; CCD samples reuse B-side relative geometry.
- Cross-check: single entity × 20 random group positions × 256 parts (including 16 oriented parts and `noCollide` filtering) already proved bit-identical Min/Max/Center/Half; multi-entity groups, damaged parts, and rebuild after `Rotation` change still need coverage.

### P2: SAT Axis Precomputation — **Evaluated, Not Adopted**

- Measured `Axes` calls account for only **3.7%** of full SAT (Axes 6.4 ns vs SAT 340.8 ns/pair). Precomputing axes yields <5% and bloats `PartAabb`, hurting cache locality.
- Dense-cluster OBB really is slow (2.4–13× AABB (multiple runs, high variance)), but the main cause is the 15-axis loop, not the axis matrix. **Only if dense-cluster OBB is measured to be a real primary scenario** should a separate "matrix-form SAT" arena be opened; it must preserve axis ordering/tie-breaking depth rules and pass shadow A/B.
- Current `PartAabb` `Rotation` field stays; no axes added.

### P3: Solver Precomputation (Valid, Low Priority)

- Add world inverse inertia (symmetric 3×3, double) to `CollisionBodyState`, computed once at the start of `Resolve`.
- Switch `EffectiveMass`/`ApplyImpulse` to matrix-vector, eliminating `Inverse(rotation)` per impulse.
- Measured: random inertia/orientation **8.87 → 1.93 µs (4.6×)**; identity inertia **1.71 → 1.21 µs (1.4×)**; max absolute diff over 2000 random cases is **1.276e-15** (not bit-identical; must pass full gate / 32 acceptance checks).
- Represents only ~1% of total collision cost; deferring it does not affect the big picture. Warm start is a semantic change, decided separately.

### P4: CCD / Timestep (Real Problem, Solution Unproven)

- Measured `PartsOverlap` worst case: 64×64 **11.9 µs/call**, 128×128 25.0 µs, 256×256 87.2 µs; 64 samples cost **0.76 / 1.60 / 5.58 ms** respectively (overlap scan only, excluding per-sample B re-collection).
- Step 1 should be **relative geometry cache + per-sample reuse** to eliminate re-collection; Step 2 replaces `PartsOverlap` with SAP/local BVH to avoid O(nA×nB).
- "Contact-limited local substepping" alters time semantics and requires user adjudication; do not write it first.
- Measure the real trigger rate at 500/1000 m/s first; if CCD rarely triggers, ms-level cost is acceptable and does not justify refactoring.

### P5: Same-Cell Dense (Worse Than Estimated, Prioritize)

- Measured `EnumerateShipPairs`: **64 ships 0.93–0.97 ms / 128 ships 1.20 ms / 256 ships 9–16 ms** (2016 / 8128 / 32640 pairs).
- Breakdown: pure array double loop for 256 ships is **7.7 µs**; adding `HashSet<long>` dedup raises it to **4.17 ms**; the grid version doubles it to **9.1 ms** (remaining `Dictionary`/iterator/`GetFrameId` overhead). ⇒ The 9 ms is not real colliding pairs, it is data-structure overhead; an array registry + per-cell SAP has clear headroom.
- **Landed (three cuts)**:
  - Cut 1: all-single-cell fast path (`AllShipsSingleCell`) ⇒ 256 ships **695–733 µs** (21–22 ns/pair).
  - Cut 2: per-cell fast path (unrelated multi-cell ships no longer veto the whole grid) + mixed-cell fallback ⇒ new game with unrelated multi-cell ship: **857.6 µs** (down from 9 ms); distance-independent (50 km vs 1e9 m differs by 17 µs).
  - **Cut 3 (revision after in-game readings)**: the 01:34 log showed the full chain was still **4–8 ms/step**, so the enumeration fast path did not change in-game cost — the bottleneck was per-pair geometry filtering (group cache / sphere / swept box) over 32,640 pairs, not enumeration. Switched to storing an **exact swept AABB** per ship (previous ∪ current; teleports do not sweep) and filtering exactly by AABB inside the cell:
    - few ships (≤8): double loop;
    - many ships: **in-cell SAP** (sort by `minX` then sweep, emitting only exact overlapping pairs);
    - mixed-cell fallback also gets the same AABB filter.
  - Bench: 256 ships in same cell at 500 m spacing (non-overlapping): **0 candidates / 109.9 µs** (32,640 raw pairs in cell); all co-located (worst case): still 32,640 pairs / 1.24 ms; 64/128/256 full overlap: 96/336/1,237 µs.
- Remaining: mixed cells (multi-cell ship sharing a cell with 256 ships) still take the fallback path, though its per-pair geometry is also AABB pre-filtered; extreme "all truly overlapping" C(n,2) are real overlaps and cannot be skipped.
- Must use swept AABB (previous ∪ current), never current AABB (would re-introduce 10 km/s missed pairs).

### P6: Parallelism (Deferred)

- Do not parallelize 256 parts; do P5 first for same-cell 9–16 ms; consider parallelism only if P4/P5 prove single-threaded still >1 ms and decomposable. Bepu's worker model is a reference, but do not refactor ECS for this.

---

## §7 What Not to Do

| Item | Reason |
|---|---|
| Replace whole engine with Bepu/Rapier | We are an event-driven orbital sim, not continuous rigid body; adding an engine alters architecture/determinism/delivery surface |
| Per-call BVH rebuild | Already measured slower than SAP at 512²/1024²; if building a tree, make it a **persistent local tree**, not per-call `ArrayPool.Rent` rebuild |
| SAT axis precomputation | `Axes` accounts for only 3.7% of full SAT; <5% gain and bloats `PartAabb` |
| Multithreading on 256 parts | 20 µs scale; thread scheduling/sync eats the gain |
| Using average µs as pass bar | Perfection criterion looks at first-hit, p99/max, scale slope, and per-unit constant |
| Changing physics semantics for 0.1 µs | Position projection epsilon / warm start / CCD criteria are semantic changes requiring separate adjudication |

---

## §8 Proposal Verdicts (One Line Each)

| Proposal | Verdict | Evidence |
|---|---|---|
| P0 pure-function load-time warmup | **Valid, prioritize** | Isolated cold start 2.3 + 0.66 + 5.57 = 8.5 ms; second call 25/23/1.7 µs |
| P0 explosion/damage path warmup | **Unproven** | 10 km/s 7.7 ms skips solver; has side effects, needs isolated synthetic scene |
| P0 sub-stage clocks + first-hit | **Valid, needs gating** | 10 timed stages inflate 0.8 µs `船对` by ~50%; separate toggle |
| P1 relative geometry cache | **Valid; bit-identical** | 20 positions × 256 parts Min/Max/Center/Half all bit-identical; 6 collections save 37–54% |
| P2 SAT axis precomputation | **Evaluated, not adopted** | Axes 6.4 ns vs full SAT 340.8 ns/pair, only 3.7% |
| P3 solver world inverse inertia | **Valid; non-bit-identical** | 1.4–7.5× (multiple runs; median ~4×); max abs diff 1.3e-15; needs full gate |
| P4 CCD local BVH/SAP | **Real problem, unproven fix** | 64 samples 0.76/1.6/5.6 ms (64/128/256 parts) |
| P5 same-cell exact AABB/SAP | **Landed** | Enumeration 9–16 ms → 0.8–1.2 ms; real in-game bottleneck was per-pair geometry 4–8 ms ⇒ 500m spacing 32,640 raw pairs → 0 candidates / 110 µs; full overlap worst case still 32,640 pairs / 1.24 ms |
| P6 parallelism | **Deferred** | Do P5 first; 256 parts single-threaded is not worth parallelizing |

---

## §9 One Sentence for the Next Person

**Average collision is already fast enough, but under the "perfection criterion" the measured ranking is: cold-start 8.5 ms pure functions (+ explosion path separate) > same-cell 256-ship per-pair geometry filtering 4–8 ms (enumeration only ~0.8 ms; exact swept AABB/SAP dropped 32,640 non-overlapping pairs to 0) > 6 geometry collections 0.46–0.52 ms (cache saves only 37–54%) > CCD 0.76–5.6 ms > contact collection 111 µs > solver 1.4–7.5× (multiple runs; median ~4×) (~1% of total). SAT axis precomputation measured only 3.7%; do not do it again.** Warm up pure functions first, then add sub-stage clocks; for same-cell do exact AABB/SAP first, then relative geometry cache; track CCD and explosion warmup as separate work items.
