> [English Translation](#english-translation)

# 数学核心 .NET 10 优化计划（2026-10-13 · **纯计划，未动源码**）

> 定位：1.7 换引擎（.NET 10 / CoreCLR）解放了当年被 Mono 挡死的一整类手段。
> 本文只谈**数学与调度核心**（模拟步、轨道/引力、求解器、传感器配对、地表烘焙），不谈渲染表现层（那部分在 `docs/plans/1.7-Migration-Plan-20261013.md`）。
> 依据：本次对 `Source/` 的只读清点（87k 行生产代码，481 个 .cs）+ 仓库里的实测/注释读数（全部带 file:line）。

---

## 0. 结论与前提

**一句话**：现状不是"有优化没做"，而是**全库零 SIMD、零 `Span`、零依赖池**——net48/Mono 时代所有"零分配"都是**手写**的（复用 scratch、避免装箱枚举器、拒绝 LINQ、拒绝浮点并行归约）。所以这不是"替换几条语句"，而是**给数学核心换一个后端**，按收益/风险排序分三类做：

1. **消除重复计算**（不用任何新 API 就能赚，先做）；→ 2. **零分配换装**（`Span`/`ArrayPool`/`CollectionsMarshal`，把"手写纪律"升级成"语言机制"）；→ 3. **数据并行 SIMD**（逐元素算子、烘焙行处理、配对扫描）。算法层复检（当年因工期/工具链搁置的）放最后。

**两个前提**（都写进红线）：

- **前提 A（树的分家，2026-10-13 裁定）**：1.6 **全面冻结**（源码迁 `legacy/1.6/` 只读，交付 DLL 字节不动）——**不享受任何优化**。本计划全部工作落在 **1.7 主线树**：net10、**无 `#if` 双路径、无双维护**（原"`#if` 隔离"设计作废）。代价：提速只在 1.7 可见 ⇒ 与《1.7 迁移计划》P2/P3 **并行推进**，尽早让 1.7 可玩。
- **前提 B（顺序）**：依赖 1.7 迁移计划的 **P1 构建探针**——net10 目标侧必须先"能编译、能跑我们的测试"（含新增 net10 测试工程，见 M0）。**（2026-10-13 已就绪：SDK 10.0.401 装好、树已分家、1.7 树可构建 ⇒ M0 可开工。）**

**红线（沿用既有纪律）**：

- **浮点求和顺序不许变**。仓库原话：`ThreadSafety/ParallelOps.cs:10-13` —— *"绝不做（浮点并行归约）"*；`ParallelScalingCurveTests`/`TwoImpulseDeterminismTests` 都在守这条。⇒ SIMD 只准用在**逐元素、逐对象独立**的算子上；任何**改变归约顺序**（含 `TensorPrimitives.Sum`、向量宽度化求和、`Math.SinCos` 换 `Sin`+`Cos`）的改动**单独立项 + 全套判据重基线**，不许混进"优化批"。
- **改前先量**：每条优化必须先有 net10 Release 的"改前数字"（**2026-10-14 已补齐：§1.4 实测基线表**；绝对值一律标注构建配置（Debug vs Release 口径坑见记忆 `debug-vs-release-caliber`）。
- **判据先行**：每条都要给"逐位相同 / 分配数 / 耗时 / 命中集合"四类判据之一，"感觉快了"不算。

---

## 1. 现状底账（只读清点结论，全部可复核）

### 1.1 工具面：当前 = 0（这就是"被 Mono 挡住"的实证）

| 手段 | 全库命中 |
|---|---|
| `System.Numerics`（`Vector<T>`/`Vector128/256`） | **0** |
| `unsafe` / `fixed` / `stackalloc` | **0** |
| `Span<` / `Memory<` / `ReadOnlySpan<` / `MemoryMarshal` | **0** |
| `ArrayPool` / 任何依赖池 | **0**（所有 scratch 都是手写字段复用） |
| `System.Runtime.Intrinsics`（`Avx`/`Sse`/`Vector256`） | **0** |
| `Parallel.ForEach` / PLINQ / `Task`（生产代码） | **0**；并行只有 `ParallelOps.For`（6 处生产调用 + 物理相位 1 处） |
| `new Thread` / `ThreadPool` | **0** |
| 同步原语 | 1 处真 `lock`（`Base/Orbital/Operation.cs:144`）+ `Interlocked`/`Volatile` 若干（`PerfProbe`、`Gooding`、`CelestialBodyManager`） |

### 1.2 热区与量级（现有读数，出自注释/实测）

| 热区 | 量级/读数 | 出处 |
|---|---|---|
| 主模拟步 | 稳态 **40–70 µs/步**，最慢 120–470 µs；曾见 108 ms 一次性尖峰（GC=0，已判与引力数学无关） | `Base/Debug/PerfProbe.cs:831,907,922` |
| **引力场段** | 占整步可达 **28.5%**；其中"**建表段**"占引力场段 **80%** | `PerfProbe.cs:1458`、`SpaceGameComp.cs:3864` |
| `DifferentialAccelJerk` | 每源**算两次** `BodyAccelJerkCore`（pos + refPos，6 通道累加 ×2） | `Base/Orbital/NBodyIntegrator.cs:175-197` |
| `ContainsId`（源掩码） | 每次调用线性扫（循环内每源一次） | `NBodyIntegrator.cs:147-152` |
| 地表烘焙贴图 | **3072² ≈ 9.44M 像素**；`ApplyRelief` 每像素 2 次双线性（8 次 Lerp）+ Clamp + 3 通道；高度场 1536²、BoxBlur 2 pass | `PFView/PFViewSurfaceBake.cs:730-780`、`PFViewSurfaceDetails.cs:163-260` |
| 烘焙读回 | `GetPixels32()` 回读整张 + **额外 `new Color32[9.44M]`（≈36 MB）** | `PFViewSurfaceBake.cs:605-628` |
| 传感器/电子战 | `observers × stealth` **O(N²)** 主配对（压测规模 210/1040/2040 组），实测 ~9.3 ns/对（Release） | `Base/Game/SensorManager.cs:229-278`、`DebugTabMenu_PFL.cs:104-110` |
| 碰撞配对 | 船对候选：球快筛→扫掠 AABB（每对 ~18 次标量 Min/Max）→ 早退 | `Combat/CombatManager.cs:816-900` |
| 射弹 | 每弹每步：引力段（每 2 s 重建）+ 应用 + 格子更新 + 碰撞；探针路径每弹重复做一次逐源求导 | `CombatManager.cs:343-527` |
| 并行下限 | `ShouldParallelize`：`count × costPerItem ≥ 60 µs` 且核数>1；物理相位 32 组下限 | `ThreadSafety/ParallelOps.cs:41-67`、`SpaceGameComp.cs:51-53` |
| 已落地过的算法优化 | BurnArc 步数 400→100（49.4 µs/次，3.6×）；Rendezvous 360 格 × 1.8 µs（并行） | `Base/Orbital/BurnArc.cs:39-44`、`RendezvousCore.cs:217-229` |
| 每步分配纪律 | 已有"每群每步分配不随 N 上升"的判据；注释里逐条记着"此处曾每帧 new List/装箱枚举器" | `SwarmScaleAcceptanceRunner.cs:83`、`SpaceEntityGroup.cs:918-928`、`SpaceGroupVisualManager.cs:359,445` |

### 1.3 数据布局现状（决定 SIMD 改造量的关键）

- 实体/物理量都是 **AoS 标量 struct**（`DVector3` = 3×double）逐对象计算；**没有 SoA 平铺数组**。
- 天体位置链是"父链递归 + 缓存"（`CelestialBodyManager.GetBodyPositionAbs` `:616/:635/:696`，`BodySampleCache` `:27`）；局部系"每群每步一次"。
- 求解器：生产侧 `Gooding`（Lambert 忠实移植）、`Shepperd`（二体）、`Izzo`（1 处：`TwoImpulseTransfer.cs:80`）、`BrentMin/BrentRoot`、`BurnArc`（自研 RK4，100 步）、三阶泰勒（`NBodyIntegrator.ThirdOrderTaylorStep:231`）；MJ 的 ODE 族（DP5/DP8/Tsit5/BS3）**不在交付物里**（csproj 排除，纯测试面）。
- 热循环内的查表：`groups.TryGetValue`（每群每步）、`GetBodyById`（字典，散热点多处）、`burnEnabledNetworks.Contains`（List 线性）、`orbitKeepingWhitelist.Contains`（List 线性）、`GetEntityIds()`（返回 `HashSet<int>`，刻意避免接口装箱）、`GetComponent<CelestialBodyManager>()`（在 `GetCircularVelocityAtTick:2050` 慢路径里）。

---

### 1.4 M0 实测基线（2026-10-14 ✓ 已跑；台架 = `Source/PioneerFramework.Bench`，Release）

**环境**：.NET 10.0.12 ｜ 16 核（AMD Zen，本机笔记本）｜ `Vector<T>` **硬件加速 ✓（double×4 · float×8）** ｜ AVX2 ✓ / **AVX512F ✓** / FMA ✓ ｜ 交互式 GC。
⇒ "Mono 挡死的 SIMD"在本机 = 真·硬件指令可用 ✓，§2 的解锁清单成立。

**⚠ 仪器事故与更正（当天，值得记住的事）**：第一版台架用"热 2 遍 + best-of-5、分块先后测"，得出"掩码 +126%、差分 ×1.8 是消重靶"——**两条都是噪声**。查因：本机是笔记本"平衡"电源方案（频率动态爬升）+ 后台 ZCode/firefox 抢占 ⇒ 同一变体散度 49–541%。修法三件：**① 每个变体预热 350 ms**（升频到稳定）、**② 对比必须交错测**（`BenchVariants`：同轮里轮流测全部变体）、**③ 报 好/中位/散度 三列**。修后散度 5–36%。
**残余限制（必须记住）**：跨进程的绝对数字仍随机器状态漂移 ±30–45%（BoxBlur 33→48 ms、ApplyRelief 231→143 ms 都是同一份代码）⇒ **"改前/改后"只能在同一进程内交错 A/B 比（保留两版实现同轮对跑），跨轮只报比值与方向**。

| 热区 | 实测（Release，交错 9 轮，本机） | 分配 | 判定/靶子 |
|---|---|---|---|
| `DVector3` normalized / Dot / Cross / +·* | ≈ 3.6–4.1 ns/次 | 0 B | —（已紧；含台架委托调用开销） |
| `FieldAccelJerk`（11 源，无掩码） | **96.0 ns** | 0 B | —（下一刀：AsSpan/ref 免结构体拷贝 + 核心内联，A/B 同轮对跑） |
| `FieldAccelJerk`（掩码 0/1/10 项） | 107.5 / 105.5 / 92.6 ns | 0 B | **判过不接**：1 项掩码 ≈ 噪声（10 项跳过 10/11 源反而更快 ✓）⇒ 无缺陷，不做位掩码改造 |
| `DifferentialAccelJerk`（11 源） | **176.8 ns（≈1.84×）** | 0 B | **判过不接**：×1.8 = **定义成本**（每源在 pos 与 refPos 两点各求值一次，两处都必需；中间量已由 `BodyAccelJerkCore` 唯一副本共享）⇒ 无"重复计算"可消 |
| `AccumulateHills` 1536² × 14882 座 | 14–17 ms（跨轮漂移） | 0 B | M3（低优先：烘焙有盘缓存 ⇒ 一次性开销） |
| `BoxBlur` 1536² r=8 × 2 pass | 33–48 ms（漂移 ±45%） | 0 B | M3（滑动窗可**逐位保序** SIMD：每 lane 一条独立递推，减/加序不变） |
| `MeanAbsRelief` 1536² | 2.9–4.5 ms | 0 B | **归约红线** ⇒ 单独立项才动 |
| `ApplyRelief` 3072²（2×双线性/px） | 143–231 ms（漂移 ±40%） | 0 B | M3 大靶（但**烘焙有盘缓存 ⇒ 一次性**，降优先级；动手时用同轮 A/B） |
| `DrawSegment` × 2572（真实短段 ≈8 px） | 2.7–3.5 ms | 0 B | —（够快） |
| `Gooding.Solve` | 297–455 ns | 0 B | —（短窗，跨轮 ±50%；够快） |
| `Izzo.Solve` | 170–242 ns | 0 B | — |

**读法（改前口径）**：
- 纯数学核**全部 0 B/次分配已实证** ⇒ M1 零分配批主战场在**宿主侧**（每步容器、烘培回读 3×36 MB 等），不在这些核。
- 引力场两处"白给账"全部作废（掩码/差分皆非缺陷）⇒ **M2 现存靶子要重新找**（候选：建表段 80% 的那 80%、探针路径每弹逐源求导）——不许再拿噪声当靶。
- 烘焙 CPU 核合计 ≈ 165–300 ms/体（漂移内），且**只在盘上没有 PNG 时发生**（`TryLoadSaved` 有盘缓存）⇒ 烘焙优化的优先级整体下调。
- 复跑：`Source/PioneerFramework.Bench/` 下 `dotnet run -c Release`（**必须 Release**；本机数字，换机重标）。



| 当年（net48/Mono 4.7.2） | .NET 10 可用 | 对我们最直接的落点 |
|---|---|---|
| `Vector<T>`/`Vector128/256` 无硬件加速（软件模拟，比标量还慢）；`System.Runtime.Intrinsics` 根本不存在 | 硬件 SIMD 全开（本机需实测 `Vector<T>.Count`/AVX2 档位）；`Vector256`/内建 intrinsics 可直接手写核 | 烘焙行算子、传感器配对、引力求和（**逐元素部分**） |
| `Span<T>`/`MemoryMarshal` 不可用（要拖 System.Memory 包且 Mono 上无收益） | `Span<T>` + 边界检查消除；`GetRawTextureData<T>()`/`SetPixelData<T>` 直读直写纹理；`CollectionsMarshal.AsSpan/GetValueRefOrNullRef` | 烘焙免 36 MB 读回；热字典免二次查找；解析/切片零拷贝 |
| 无 `ArrayPool`/依赖池 | `ArrayPool<T>.Shared`、`GC.AllocateUninitializedArray<T>` | 把"手写复用字段"升级为"池化临时缓冲"（尤其一次性大数组：烘焙、建表） |
| 无 `FrozenDictionary`/`SearchValues` | .NET 8+：只读表冻结、字符串多字符匹配 | 只读查表（bodySlots、Def 表、白名单） |
| `lock` 只有 monitor；无新原语 | **`System.Threading.Lock`（net9）**：`using var s = gate.EnterScope();`；`Interlocked` 现代重载；`Volatile` 同 | 唯一的锁点 + 将来热点锁 |
| JIT 无分层编译/PGO；内联保守 | 分层编译 + **TieredPGO 默认开**；`[MethodImpl(AggressiveInlining/AggressiveOptimization)]`；`[SkipLocalsInit]` | `DVector3` 小算子、热核函数 |
| C# 语法停在 12（我们把 `LangVersion` 抬到 12 已是上限） | C# 13/14：`Lock.EnterScope()` 语句、collection expressions、`field` 关键字、`params` 集合 | 线程语句现代化（你说的"新语句"） |
| 无 `Math.SinCos`/`FMA` | `Math.SinCos`（net8）、`Math.FusedMultiplyAdd` | 轨道递推的三角/乘法（**注意**：FMA 会改末位 ⇒ 见红线，单独立项） |
| 无 `TensorPrimitives`（net8 起） | 批量数学内核（Abs/Add/Multiply/…，部分含归约） | 烘焙均值/缩放（**归约类**单独立项） |
| 无 `Task.WhenEach`（net9）/`Parallel.ForAsync`（net8） | 新 TPL 语句 | 若将来把跑批/烘焙搬出主线程，这是首选 |

---

## 3. 工作包（M0–M5）

### M0 前置：net10 侧的"表"和"尺"（依赖 1.7 计划 P1）—— **✓ 已跑（2026-10-14，数字见 §1.4）**
1. net10 目标侧能编译（`#if NET10_0_OR_GREATER` 骨架 + 参考切到游戏根三件）。**✓**（全闸门绿）
2. **net10 测试工程**：`PioneerFramework.Pure.Tests` 增 net10 目标（同一份源码，两套 TFM 都跑）；`MechJebLibTest` 同理（移植面 6201 条验收要在 net10 下也绿）。**✓**（Pure.Tests 双 TFM 373/373；MJTest 判定**留 net48**——格式差 7/6248 条，上游标定基准即 net48，理由已入 MJTest 注释）
3. **基线台架**：给 §1.2 的每个热区建 net10 Release 微基准（沿用现有离线台架法）。**✓**（`Source/PioneerFramework.Bench`；引力场/烘焙核/求解器已覆盖；**传感器配对与碰撞/射弹核未建**——补时挂进同一台架）：
   - 引力场（单群单步 µs、建表 µs、每源 µs）✓
   - 烘焙分段（高度场 / blur / relief / 河路 / 上传总时长，含 `GC.GetAllocatedBytesForCurrentThread`）✓（河路 `DrawSegment` 已含；**上传总时长仍以入图实测 1831 ms 为口径**）
   - 传感器配对（ns/对，N=210/1040/2040 三档）— 未建（冷路径，M3 时补）
   - 碰撞配对（船对/µs）、射弹步（每弹 µs）— 未建（M3 时补）
   - 求解器单次：BurnArc 100 步、Gooding、Izzo、Brent× — Gooding/Izzo ✓；BurnArc/Brent 未建（M5 前补）
   判据：**基线数字落表 ✓**，并核对 `Vector<T>.Count`/`IsHardwareAccelerated` ✓（**double×4 / float×8，AVX2+AVX512F+FMA 全可用**）。
4. 顺带登记：`ParallelOps.ShouldParallelize` 的 **60 µs 地板要按新内核重标**（注释自己说过"旧口径两端都错"）——仍挂账（M4 一起）。

### M1 工具化改造（零语义变化，纯"换语言机制"）
- 手写 scratch → `ArrayPool<T>`/`CollectionsMarshal`；`GetEntityIds().ToList()`/`new HashSet<int>(whitelist)` 类每步分配 → 池化或复用。
- 热字典 → `CollectionsMarshal.GetValueRefOrNullRef`（免二次哈希）或 `FrozenDictionary`（只读表）。
- `List.Contains` 白名单 → `FrozenSet`/位掩码。
- 判据：**分配数 → 0**（`GC.GetAllocatedBytesForCurrentThread` 前后差）、现有"分配不随 N 上升"判据复跑、**结果逐位相同**。
- **✅ 首条已落（2026-10-14）：`NBodyIntegrator` 两处求和循环 `CollectionsMarshal.AsSpan` + `ref readonly`（免逐源 7-double 结构体拷贝）+ 核心 `AggressiveInlining`** —— 同轮 A/B：FieldAccelJerk 84.9→81.6 ns（−4%），掩码 86.7→82.6，差分 151.4→150.5（≈噪声级；价值在机制换代本身）。逐位相等断言全过（无掩码/掩码1/掩码10/空源表/差分）+ 断言自证 ✓。

### M2 消除重复计算（不用新 API 也是净赚）
- ~~`DifferentialAccelJerk` 每源两次 → 一次算出全部通道~~ **⛔ 判过不接（2026-10-14）**：×1.8 是**定义成本**——每源在 pos 与 refPos 两点各求值一次，两次都必需；中间量已由 `BodyAccelJerkCore` 唯一副本共享。原"靶子"系台架噪声（见 §1.4 仪器事故）。
- ~~白名单掩码线性扫 → 位掩码~~ **⛔ 判过不接（2026-10-14）**：实测掩码 1 项 ≈ 噪声（+7 ns 上限），10 项掩码反而比全量快（跳过 10/11 源）⇒ 无缺陷。
- **仍要查（真实候选）**：建表段（占引力场 80%）里有没有"每群每步重建同一张系统表"——多个群共享同一系统时应能复用（注意 S-a 已删过一版"每群每步拷表"，别复活它）。
- 探针路径每弹重复的逐源求导 → 复用主路径结果。
- `GetCircularVelocityAtTick` 慢路径的组件查找 → 缓存。
- 判据：逐位相同 + 台架耗时。

### M3 SIMD 批（**只碰逐元素/独立算子**）
- ✅ **`ApplyRelief` 已落（2026-10-14，首批头号大靶）**：`map==0.5` 向量快路（生产恒走）。x 侧模式完全周期化（奇 x ⇒ x0=(x−1)/2、tx=0.25；偶 x ⇒ 同 x0、tx=0.75）⇒ 8 像素只需 4 个连续场元素的**固定置换**（两次 128 位加载 + `Avx2.PermuteVar8x32`，不需要 gather）；逐 lane 的 Lerp/Clamp/乘加次序与标量逐字相同 ⇒ **逐位同结果**（台架 §7：32/64/130/256/3072 × 随机场+平场，字节逐位相等断言全过 + 断言自证；判据口径 = **最终字节**）。**同轮 A/B：181.1 → 56.7 ms（3.19×）**，中位 216.7 → 76.6 ms。x=0 与尾部（含 x=size−1 的夹紧特例）走原标量式；非 0.5 比例走原标量（一字未动）。
  ⚠ 自证脚本自身踩了两坑（都已修，值得记）：① 第②步拿"旧 vs 新"比（两腿看到同一份扰动 ⇒ 恒相等）——应比"扰动腿 vs 未扰动腿"；② 自证参数取 field=0.5/low=0.25 ⇒ shade 顶在 hi 饱和、扰动**本来就不该**改变输出。**自证也要先设计对**。
- **✅ `BoxBlur` 竖直半轴已落（2026-10-14）**：lane = **8 个相邻列**（内存连续 ⇒ 无需 gather），每条 lane 沿行方向走自己那条递推链（`(sum−out)+in` 减/加次序、预填 `k=−r..r` 顺序都与标量逐字相同）⇒ 逐位同结果（台架 §8：64/130/512 × r=3,8 × p=1,2，**按 float 位型**比对全过）。**同轮 A/B：22.8 → 12.4 ms（1.84×）**。**横向半轴仍是原标量**：滑动窗沿列方向串行、lane 只能取"行"（跨 size ⇒ 要转置机器）——复杂度换 ~10 ms 级、且烘焙有盘缓存 ⇒ **暂缓**（要做就上 8×8 分块转置，纯搬运、逐位安全）。
- **✅ `AccumulateHills` 已落（2026-10-14）**：x 侧 `dx` 仿射 ⇒ 8 lane 一次；越界用 **`ConditionalSelect` 保留原值**（不是"加 0"——那会把 −0 抹成 +0）；`w·t·t`、`1−d2/r2` 次序与标量逐字相同 ⇒ 逐位同结果。**同轮 A/B：9.05 → 2.67 ms（3.39×）**。
- **M3 累计（本机同轮 A/B 口径）**：ApplyRelief 181→57 · BoxBlur 22.8→12.4 · AccumulateHills 9.05→2.67 ⇒ 三核合计 **213 → 72 ms（≈3×）**。
- **两核断言的自证连踩两次装配错**（都是测试脚本、非实现，值得记）：`BoxBlur` 在 `p+1<passes` 时把 dst 拷回 src（**写穿输入**，既有语义）⇒ 两腿必须各喂独立克隆；自证①"同输入判相等"也必须每次克隆喂入（否则第二次调用跑在被改写的输入上）。**断言是活的**——它两次都当场抓住了装配错误。
- 顶点色/贴图填充（星点、太阳盘、聚落斑点）：SIMD 机会同型，随烘焙线一起做。
- 传感器配对：把 observers/stealth 平铺成 SoA（`double[] x,z,...`），`Vector<double>` 4 宽算差平方与判据；**命中集合逐对相同**为判据。**⚠ 已实测 9.3 ns/对（EW 线验收）⇒ 机制换代性质，优先级低。**
- 碰撞球快筛/扫掠 AABB 的标量 Min/Max → SIMD（18 次标量/对）。
- 判据：**像素/命中逐位（或逐项）相同** + 台架倍率；**不含任何求和**。
- 明确不做（本批）：`FieldAccelJerk` 的**求和**（归约顺序 ⇒ 红线）、`MeanAbsRelief`/任何 `Sum`。

### M4 线程与语句现代化
- ✅ **并行地板重标（2026-10-14 已落）**：`ParallelOps.MinParallelWorkSeconds` **60 µs → 16 µs**。台架 §6 扫描（同轮交错 best-of-9，本机 16 核，Sqrt 环标定）**并行/串行 时间比**：

  | 总工作量 | 8 µs | 16 µs | 32 µs | 64 µs | 128 µs |
  |---|---|---|---|---|---|
  | count=16 | **1.21（亏）** | 0.63 | 0.36 | 0.28 | 0.23 |
  | count=8 | 0.72 | 0.51 | 0.38 | 0.32 | 0.29 |
  | count=4 | 0.71 | 0.69 | 0.55 | 0.51 | 0.53 |
  | count=2 | 0.86 | 0.80 | 0.79 | 0.59 | 0.57 |

  取 16 µs 为地板（最坏 0.80、多数成倍赚；8 µs 档在最坏 count 上仍亏 ⇒ 不取更低）。受益点：`RendezvousCore` 的窗口计数门从 ≥30 格降到 ≥8 格 ⇒ 小窗口交会规划翻进并行（该档实测快 1.5–2×）；其余调用点（每件 ≥50 µs）门槛本就在 count≥2，不受影响。
- ⛔ **`System.Threading.Lock` 判过不接（2026-10-14）**：唯一冷路径锁 `Operation.cs:144` 所在文件**也链进 net48 的 `MechJebLibTest`**（MJ 移植面）⇒ 要用就得上 `#if` 双路径，而收益为零（冷路径一次性）⇒ 保持 `object`（闸门当场拦住的，记录在案）。
- `ParallelOps` 补 `ParallelOptions`/分区策略 —— **暂不做**（无实测支撑；默认分区在测量各档都正常）。
- 若把烘焙搬出主线程 → `Task` + `WhenEach`/`Parallel.ForEachAsync`（新语句），**并给出"主线程停顿"改善数字**（这条正好接上挂账的 `Performance-Todo-MainThread-Stalls-20261001.md`）——仍挂账（烘焙有盘缓存 ⇒ 稀发，优先级低）。
- 判据：现有 `ParallelScalingCurveTests` 复跑 + 主线程步耗时（PerfProbe）/墙钟−CPU 读数。

### M5 算法层复检（当年搁置的"另案"逐个回头看）
- BurnArc 泰勒 V2（6.6× 那份，记忆里"另案"）——net10 下重测。
- 烘焙半分辨率上采样 / 只重烘脏区（每次全量 3072² 是浪费）。
- "局部性降级"（`SpaceGameComp.cs:2345` 另案）。
- 归约顺序类（若你要）：FMA/`SinCos`/向量化求和——**单独立项 + 全判据重基线**。

---

## 4. 第一批十条（M1+M2 混合，可立即开工的清单）

> 选择标准：**语义不变、判据可判、收益可测**。每条落地时填"改前/改后"两列数字。

| # | 位置 | 动作 | 机制 | 判据 |
|---|---|---|---|---|
| 1 | `PFViewSurfaceBake.cs` | **✅ 已落（2026-10-14）**：一次烘焙 3 次 `GetPixels32()`（3×36 MB）→ **回读一次、自检/细节/口径核对共用同一缓冲**（细节就地改、末尾 `SetPixels32` 上传一次；数值口径逐位不变）。**不做**跨次缓存/池（静态留 36 MB 换"稀发事件省一份分配"不值）；field/low/tmp（3×9.4 MB）保持现分配（同理由） | Span/池 | 分配 108 MB→36 MB/次；烘焙自检读数不变（待一次游戏跑确认 覆被 92.6% 等） |
| 2 | `NBodyIntegrator.cs:175-197` | ~~`DifferentialAccelJerk` 每源一次算全通道~~ | 消重 | **⛔ 撤回（2026-10-14）：×1.8 是定义成本，两处求值都必需（台架噪声假靶）** |
| 3 | `NBodyIntegrator.cs:147-152` | ~~`ContainsId` 线性扫 → 32 位掩码~~ | 消重 | **⛔ 撤回（2026-10-14）：实测掩码 1 项 ≈ 噪声，无缺陷** |
| 4 | `SpaceGameComp.cs:4568` | ~~每发点火 `new HashSet<int>(whitelist)`~~ | 池 | **⛔ 判过不接（2026-10-14 读码核实）：频率 = 每次点火一次（非每步）；小对象；且复制有语义纠缠（`ExitCircularOrbit` 就地改集合）** |
| 5 | `SpaceGameComp.cs:2485-2487,2691-2706` | ~~并行体内每实体 `GetEntityIds()`+`GetEntityById`~~ | 查表 | **⛔ 判过不接（2026-10-14 读码核实）：`GetEntityIds()` 返回**存储的** `HashSet<int>`（零分配）；`GetEntityById` 一次字典查 —— "每步分配"前提不成立** |
| 6 | `AutonomousVehicleManager.cs:386-391` | ~~每步 `new List<int>(group.GetEntityIds())`~~ | 池 | **⛔ 判过不接（2026-10-14 读码核实）：门外有 `PruneIntervalTicks = 120` 闸 ⇒ 每 120 tick 才跑一次（非每步）** |
| 7 | `CelestialBodyManager.cs:592-593` + `SpaceGameComp.cs:1409` | ~~`GetBodyById`/`SlotOf` 热查 → `GetValueRefOrNullRef`~~ | 查表 | **⛔ 判过不接（2026-10-14）：一次字典查 ~10–20 ns、无二次查；量级不足立项** |
| 8 | `SpaceGameComp.cs:1993,2074,4140,4155,4665` | ~~`burnEnabledNetworks.Contains`（List）→ `FrozenSet`~~ | 查表 | **⛔ 判过不接（2026-10-14）：网络数 ≤3 ⇒ 线性扫 ≈ 两次比较；且在燃烧步（非每步）路径上** |
| 9 | `SpaceEntityGroup.cs:2050` | ~~慢路径 `GetComponent<CelestialBodyManager>()` → 静态缓存~~ | 消重 | **⛔ 判过不接（2026-10-14）：只在缓存 miss（每 tick 一次）时走；静态缓存有跨局失效风险 ⇒ 收益<风险** |
| 10 | `SensorManager.cs:229-278` | 配对内核 SoA 平铺 + `Vector<double>` 4 宽（**逐对独立、无求和**） | SIMD | 命中集合逐对相同；ns/对（三档 N）。**⚠ 实测 9.3 ns/对已够快（EW 线已验收）⇒ 属"机制换代"而非收益项，优先级低** |

**⚠ M1/M2 台账重估（2026-10-14）**：上表 #2–#9 经读码+实测全部落为"撤回/判过不接" —— 本库的零分配纪律本就靠手写 scratch 做到了，**"每步分配"清单里没有真靶**。M1 现存真项只剩 #1（已落）与"零分配纪律的**守卫**"（继续靠既有"分配不随 N 上升"判据）。**教训**：规划清单里凡"机制描述"必须配"跑在什么频率上"一行；本次六条里有四条是被频率/类型读错（以为每步、实际每 2 s/每次点火；以为分配、实际零分配）。

**已落（同批，与 M1 同名，2026-10-14）**：
- `NBodyIntegrator` 两处求和循环 Span/ref 免拷贝 + 内核 `AggressiveInlining`（同轮 A/B −4%，逐位相等全过）；
- `ParallelOps.MinParallelWorkSeconds` **60 µs → 16 µs**（台架 §6 扫描重标，见 M4 节；16–60 µs 的活由此从串行翻进并行，实测该档并行快 1.5–3×；最坏 count=16 微小件在 8 µs 档会亏 1.21 ⇒ 地板取 16 µs 保底不亏）。

（M3 的烘焙行 SIMD 与碰撞 AABB SIMD 紧随其后，各自单列台架记录。）

---

## 5. 记录、台架与仪器（沿用本仓规矩）

- **每条优化的记录模板**（写进交接件）：`位置 / 机制 / 改前数字 / 改后数字 / 判据 / 回退办法 / 构建配置`。
- 仪器：`Stopwatch.GetTimestamp`（现有）、`GC.GetAllocatedBytesForCurrentThread`、PerfProbe 阶段读数、**1.7 新送的 `Verse.ProfilerUI`**（帧剖析/火焰图/VRAM——挂账的"主线程停顿"调查也吃这个）。
- 台架位置：net10 侧新测试工程（M0-2）；未进游戏的部分全部离线台架判定（沿用"别把用户当测试台"纪律：能离线判的绝不进游戏问）。
- 进游戏只做两类验证：① 全量回归（跑批器/验收跑批）；② 主线程停顿与帧耗（PerfProbe + ProfilerUI）。

---

## 6. 风险与待裁

| # | 事项 | 说明 |
|---|---|---|
| 1 | **浮点归约顺序** | 红线：默认不动。若你想要"归约也 SIMD/重排"，需单独立项 + 全部既有判据（相位/argmin/回归几何）重基线——这是"精度换速度"的显式交易，须你点头。 |
| 2 | **1.6 不享优化**（已裁定） | 提速只在 1.7 可见 ⇒ 尽早让 1.7 可玩（渲染线）的价值上升，两者并行；而 1.7 树无兼容让步 ⇒ `DVector3` SoA 化这类大改**在"判/探"通过后允许**（不再是禁项，但要专门立项）。 |
| 3 | SIMD 收益的上限 | 我们的热点大多是"少对象 × 贵计算"（球面三角/迭代求解），不是长数组流水 ⇒ **预期收益"中"**；真正的大头在消除重复计算（M2）与零分配（M1）——这也是为什么顺序是 M1→M2→M3。 |
| 4 | `#if` 双路径的可维护性 | 每个优化都要保证 net48 分支编译且**行为等价**（我们靠 Pure.Tests 双跑兜底）。 |
| 5 | 本机 CPU 档位 | 需实测 `Vector<T>.Count`（AVX2=4×double，若有 AVX-512 档位另议）；台架数字绑定本机，换机要重标。 |

---

## 7. 与 1.7 迁移计划的关系（执行顺序）

```
1.7 迁移 P1（装 SDK + 编译探针，拿到全量缺口）
   └→ 本计划 M0（net10 侧编译 + 测试双跑 + 基线台架）
        └→ M1/M2（零分配 + 消重，逐条带数字）
             └→ M3（SIMD 逐元素）
                  └→ M4（线程语句现代化，顺带啃"主线程停顿"挂账）
                       └→ M5（算法层另案复检；归约类单独立项待裁）
```

渲染表现层的修复（1.7 计划的 P2–P5）与本计划**互不阻塞**：渲染线修的是"画得出来"，本计划修的是"算得更快"，两者只在 `PerfProbe`/ProfilerUI 的读数上会师。

---

## English Translation

# Math Core .NET 10 Optimization Plan (2026-10-13 · **Plan Only, No Source Code Modified**)

> Positioning: 1.7's engine switch (.NET 10 / CoreCLR) unlocked an entire class of techniques previously blocked by Mono.
> This document covers only the **math and scheduling core** (simulation step, orbit/gravity, solvers, sensor pairing, surface baking), not the rendering presentation layer (that lives in `docs/plans/1.7-Migration-Plan-20261013.md`).
> Basis: read-only inventory of `Source/` this session (87k lines of production code, 481 .cs files) + measured/commented readouts in the repo (all cited with file:line).

---

## 0. Conclusions and Prerequisites

**One sentence**: The current state isn't "optimizations left undone," it's **zero SIMD, zero `Span`, zero pooling repo-wide**—in the net48/Mono era, all "zero allocation" was **hand-written** (reusing scratch buffers, avoiding boxing enumerators, rejecting LINQ, rejecting parallel float reductions). So this isn't "replacing a few statements," it's **giving the math core a new backend**, ordered by gain/risk into three categories:

1. **Eliminate redundant computation** (earns gains without any new APIs—do first); → 2. **Zero-allocation re-outfit** (`Span`/`ArrayPool`/`CollectionsMarshal`, upgrading "manual discipline" into "language mechanism"); → 3. **Data-parallel SIMD** (element-wise operators, bake row processing, pair scans). Algorithmic re-evaluation (items previously shelved due to schedule/toolchain) comes last.

**Two prerequisites** (written into red lines):

- **Prerequisite A (tree split, decided 2026-10-13)**: 1.6 is **fully frozen** (source moved to read-only `legacy/1.6/`, deliverable DLL bytes untouched)—**receives no optimizations**. All work in this plan lands in the **1.7 mainline tree**: net10, **no `#if` dual paths, no dual maintenance** (original "`#if` isolation" design scrapped). Cost: speedups are only visible on 1.7 ⇒ **run in parallel** with *1.7 Migration Plan* P2/P3 to get 1.7 playable ASAP.
- **Prerequisite B (sequencing)**: Depends on **P1 build probe** of the 1.7 migration plan—the net10 target side must first "compile and run our tests" (including new net10 test project, see M0). **(Ready as of 2026-10-13: SDK 10.0.401 installed, trees split, 1.7 tree builds ⇒ M0 can start.)**

**Red lines (carrying over existing discipline)**:

- **Floating-point summation order must not change.** Repo quote: `ThreadSafety/ParallelOps.cs:10-13`—*"Never do (parallel float reduction)"*; `ParallelScalingCurveTests`/`TwoImpulseDeterminismTests` both guard this. ⇒ SIMD is allowed only on **element-wise, per-object independent** operators; any change that **alters reduction order** (including `TensorPrimitives.Sum`, widened-vector summation, replacing `Sin`+`Cos` with `Math.SinCos`) must be a **separate project + full criteria re-baseline**, never mixed into an "optimization batch."
- **Measure before changing**: Every optimization must have a "before" number on net10 Release (**filled in 2026-10-14: §1.4 measured baseline table**; absolute values must always state build configuration—see Debug vs Release caliber pitfall in memory `debug-vs-release-caliber`).
- **Criteria first**: Every item must state one of four criteria types: "bit-exact / allocation count / elapsed time / hit set." "Feels faster" doesn't count.

---

## 1. Current Baseline Ledger (Read-Only Inventory, Fully Verifiable)

### 1.1 Tooling Surface: Currently = 0 (Concrete Evidence of "Blocked by Mono")

| Technique | Repo-Wide Hits |
|---|---|
| `System.Numerics` (`Vector<T>`/`Vector128/256`) | **0** |
| `unsafe` / `fixed` / `stackalloc` | **0** |
| `Span<` / `Memory<` / `ReadOnlySpan<` / `MemoryMarshal` | **0** |
| `ArrayPool` / any pooling | **0** (all scratch buffers are hand-written reused fields) |
| `System.Runtime.Intrinsics` (`Avx`/`Sse`/`Vector256`) | **0** |
| `Parallel.ForEach` / PLINQ / `Task` (production code) | **0**; only parallelism is `ParallelOps.For` (6 production calls + 1 physics phase) |
| `new Thread` / `ThreadPool` | **0** |
| Synchronization primitives | 1 real `lock` (`Base/Orbital/Operation.cs:144`) + several `Interlocked`/`Volatile` (`PerfProbe`, `Gooding`, `CelestialBodyManager`) |

### 1.2 Hotspots and Magnitudes (Existing Readouts from Comments/Measurements)

| Hotspot | Magnitude / Readout | Source |
|---|---|---|
| Main simulation step | Steady state **40–70 µs/step**, slowest 120–470 µs; one-time 108 ms spike observed (GC=0, ruled unrelated to gravity math) | `Base/Debug/PerfProbe.cs:831,907,922` |
| **Gravity field stage** | Up to **28.5%** of full step; "**table-build stage**" takes **80%** of gravity field stage | `PerfProbe.cs:1458`, `SpaceGameComp.cs:3864` |
| `DifferentialAccelJerk` | Calls `BodyAccelJerkCore` **twice per source** (pos + refPos, 6-channel accumulate ×2) | `Base/Orbital/NBodyIntegrator.cs:175-197` |
| `ContainsId` (source mask) | Linear scan per call (once per source inside loop) | `NBodyIntegrator.cs:147-152` |
| Surface bake texture | **3072² ≈ 9.44M pixels**; `ApplyRelief` does 2 bilinear samples per pixel (8 Lerps) + Clamp + 3 channels; heightfield 1536², BoxBlur 2 passes | `PFView/PFViewSurfaceBake.cs:730-780`, `PFViewSurfaceDetails.cs:163-260` |
| Bake readback | `GetPixels32()` reads entire texture + **extra `new Color32[9.44M]` (≈36 MB)** | `PFViewSurfaceBake.cs:605-628` |
| Sensors / EW | `observers × stealth` **O(N²)** primary pairing (stress scale 210/1040/2040 groups), measured ~9.3 ns/pair (Release) | `Base/Game/SensorManager.cs:229-278`, `DebugTabMenu_PFL.cs:104-110` |
| Collision pairing | Ship-pair candidates: sphere fast-reject → swept AABB (~18 scalar Min/Max per pair) → early exit | `Combat/CombatManager.cs:816-900` |
| Projectiles | Per projectile per step: gravity stage (rebuilt every 2 s) + apply + grid update + collision; probe path repeats per-source differentiation per projectile | `Combat.cs:343-527` |
| Parallel floor | `ShouldParallelize`: `count × costPerItem ≥ 60 µs` and cores > 1; physics phase 32-group floor | `ThreadSafety/ParallelOps.cs:41-67`, `SpaceGameComp.cs:51-53` |
| Already-landed algo optimizations | BurnArc steps 400→100 (49.4 µs/call, 3.6×); Rendezvous 360 cells × 1.8 µs (parallel) | `Base/Orbital/BurnArc.cs:39-44`, `RendezvousCore.cs:217-229` |
| Per-step allocation discipline | Already has "allocations per group per step do not grow with N" criterion; comments log "previously `new List`/boxing enumerator per frame here" | `SwarmScaleAcceptanceRunner.cs:83`, `SpaceEntityGroup.cs:918-928`, `SpaceGroupVisualManager.cs:359,445` |

### 1.3 Data Layout Current State (Key Driver of SIMD Refactor Size)

- Entities/physical quantities are **AoS scalar structs** (`DVector3` = 3×double) computed per object; **no flat SoA arrays**.
- Celestial body position chain is "parent-chain recursion + cache" (`CelestialBodyManager.GetBodyPositionAbs` `:616/:635/:696`, `BodySampleCache` `:27`); local frame "once per group per step."
- Solvers: production uses `Gooding` (faithful Lambert port), `Shepperd` (two-body), `Izzo` (1 site: `TwoImpulseTransfer.cs:80`), `BrentMin/BrentRoot`, `BurnArc` (custom RK4, 100 steps), 3rd-order Taylor (`NBodyIntegrator.ThirdOrderTaylorStep:231`); MJ's ODE family (DP5/DP8/Tsit5/BS3) is **not in the deliverable** (excluded in csproj, test-only).
- Lookups inside hot loops: `groups.TryGetValue` (per group per step), `GetBodyById` (dictionary, scattered), `burnEnabledNetworks.Contains` (linear List), `orbitKeepingWhitelist.Contains` (linear List), `GetEntityIds()` (returns `HashSet<int>`, deliberately avoiding interface boxing), `GetComponent<CelestialBodyManager>()` (in slow path `GetCircularVelocityAtTick:2050`).

---

### 1.4 M0 Measured Baseline (2026-10-14 ✓ Executed; Harness = `Source/PioneerFramework.Bench`, Release)

**Environment**: .NET 10.0.12 | 16 cores (AMD Zen, local laptop) | `Vector<T>` **hardware-accelerated ✓ (double×4 · float×8)** | AVX2 ✓ / **AVX512F ✓** / FMA ✓ | Interactive GC.
⇒ "SIMD blocked by Mono" = real hardware instructions available on this machine ✓; §2's unlock list holds.

**⚠ Instrument incident and correction (same day, worth remembering)**: The first version of the harness used "warm 2× + best-of-5, sequential blocks" and reported "mask +126%, differential ×1.8 are dedup targets"—**both were noise**. Root cause: laptop "Balanced" power plan (dynamic frequency ramp) + background ZCode/firefox contention ⇒ same-variant variance of 49–541%. Three fixes: **① warm each variant for 350 ms** (ramp clocks to steady state), **② interleave comparisons** (`BenchVariants`: cycle through all variants in the same round), **③ report best/median/spread columns**. Variance dropped to 5–36%.
**Residual limitation (must remember)**: Cross-process absolute numbers still drift ±30–45% with machine state (BoxBlur 33→48 ms, ApplyRelief 231→143 ms are the exact same code) ⇒ **"before/after" may only be compared via interleaved A/B in the same process (keep both versions running in the same round); across rounds, report only ratios and direction.**

| Hotspot | Measured (Release, 9 interleaved rounds, local) | Alloc | Verdict / Target |
|---|---|---|---|
| `DVector3` normalized / Dot / Cross / +·* | ≈ 3.6–4.1 ns/call | 0 B | — (already tight; includes harness delegate call overhead) |
| `FieldAccelJerk` (11 sources, unmasked) | **96.0 ns** | 0 B | — (next cut: AsSpan/ref to avoid struct copy + core inline, same-round A/B) |
| `FieldAccelJerk` (mask 0/1/10 items) | 107.5 / 105.5 / 92.6 ns | 0 B | **Judged out**: 1-item mask ≈ noise (10-item skips 10/11 sources and is faster ✓) ⇒ no defect, skip bitmask refactor |
| `DifferentialAccelJerk` (11 sources) | **176.8 ns (≈1.84×)** | 0 B | **Judged out**: ×1.8 = **definitional cost** (each source must be evaluated at both pos and refPos; intermediates already shared by single `BodyAccelJerkCore` copy) ⇒ no "redundant work" to eliminate |
| `AccumulateHills` 1536² × 14882 hills | 14–17 ms (cross-round drift) | 0 B | M3 (low priority: bake has disk cache ⇒ one-time cost) |
| `BoxBlur` 1536² r=8 × 2 passes | 33–48 ms (drift ±45%) | 0 B | M3 (sliding window can be **bit-exact order-preserving** SIMD: independent recurrence per lane, subtract/add order unchanged) |
| `MeanAbsRelief` 1536² | 2.9–4.5 ms | 0 B | **Reduction red line** ⇒ separate project only |
| `ApplyRelief` 3072² (2× bilinear/px) | 143–231 ms (drift ±40%) | 0 B | M3 big target (but **bake has disk cache ⇒ one-time**, lowered priority; use same-round A/B when touched) |
| `DrawSegment` × 2572 (real short segments ≈8 px) | 2.7–3.5 ms | 0 B | — (fast enough) |
| `Gooding.Solve` | 297–455 ns | 0 B | — (short window, cross-round ±50%; fast enough) |
| `Izzo.Solve` | 170–242 ns | 0 B | — |

**How to read (before-change caliber)**:
- Pure math kernels are **all proven 0 B/call alloc** ⇒ M1 zero-alloc primary battlefield is the **host side** (per-step containers, bake readback 3×36 MB, etc.), not these kernels.
- Both "free win" gravity field items were scrapped (mask/differential are not defects) ⇒ **real M2 targets must be re-found** (candidates: the 80% table-build stage, probe path per-projectile differentiation)—stop using noise as a target.
- Bake CPU kernels total ≈ 165–300 ms/body (within drift) and **only run when no PNG exists on disk** (`TryLoadSaved` has disk cache) ⇒ overall bake optimization priority lowered.
- Re-run: `dotnet run -c Release` in `Source/PioneerFramework.Bench/` (**must be Release**; local machine numbers, recalibrate on other machines).



| Back Then (net48/Mono 4.7.2) | Available in .NET 10 | Most Direct Landing Spot for Us |
|---|---|---|
| `Vector<T>`/`Vector128/256` had no hardware accel (software-emulated, slower than scalar); `System.Runtime.Intrinsics` didn't exist | Full hardware SIMD (verify `Vector<T>.Count`/AVX2 locally); hand-write kernels with `Vector256`/intrinsics | Bake row operators, sensor pairing, gravity summation (**element-wise parts**) |
| `Span<T>`/`MemoryMarshal` unavailable (required System.Memory package and gave no gain on Mono) | `Span<T>` + bounds-check elimination; `GetRawTextureData<T>()`/`SetPixelData<T>` direct texture read/write; `CollectionsMarshal.AsSpan/GetValueRefOrNullRef` | Skip 36 MB bake readback; avoid double lookup in hot dicts; zero-copy parse/slice |
| No `ArrayPool`/pooling | `ArrayPool<T>.Shared`, `GC.AllocateUninitializedArray<T>` | Upgrade "hand-written reuse fields" to "pooled temp buffers" (esp. one-shot large arrays: bake, table build) |
| No `FrozenDictionary`/`SearchValues` | .NET 8+: frozen read-only tables, multi-char string search | Read-only lookups (bodySlots, Def tables, whitelists) |
| `lock` only monitor; no new primitives | **`System.Threading.Lock` (net9)**: `using var s = gate.EnterScope();`; modern `Interlocked` overloads; same for `Volatile` | The single lock site + future hotspot locks |
| No tiered JIT/PGO; conservative inlining | Tiered JIT + **TieredPGO on by default**; `[MethodImpl(AggressiveInlining/AggressiveOptimization)]`; `[SkipLocalsInit]` | Small `DVector3` ops, hot kernel functions |
| C# syntax stuck at 12 (we already capped `LangVersion` at 12) | C# 13/14: `Lock.EnterScope()`, collection expressions, `field` keyword, `params` collections | Thread statement modernization (the "new statements" you mentioned) |
| No `Math.SinCos`/`FMA` | `Math.SinCos` (net8), `Math.FusedMultiplyAdd` | Orbit propagation trig/mul (**note**: FMA changes last bit ⇒ see red line, separate project) |
| No `TensorPrimitives` (net8+) | Bulk math kernels (Abs/Add/Multiply/…, some with reductions) | Bake mean/scale (**reduction ops** separate project) |
| No `Task.WhenEach` (net9)/`Parallel.ForAsync` (net8) | New TPL statements | First choice if batch runs/bakes move off main thread later |

---

## 3. Work Packages (M0–M5)

### M0 Prerequisite: "Tables and Rulers" on net10 Side (Depends on 1.7 Plan P1) — **✓ Done (2026-10-14, Numbers in §1.4)**
1. net10 target side compiles (`#if NET10_0_OR_GREATER` skeleton + references switched to game root three-piece). **✓** (all gates green)
2. **net10 test project**: Add net10 target to `PioneerFramework.Pure.Tests` (same source, run on both TFMs); same for `MechJebLibTest` (6201 port acceptance tests should also be green on net10). **✓** (Pure.Tests dual TFM 373/373; MJTest decided **stays net48**—format diff on 7/6248 tests, upstream calibration baseline is net48, rationale noted in MJTest comment)
3. **Baseline harness**: Build net10 Release micro-benchmarks for each hotspot in §1.2 (reusing offline harness approach). **✓** (`Source/PioneerFramework.Bench`; gravity field/bake kernels/solvers covered; **sensor pairing and collision/projectile kernels not yet built**—add to same harness when needed):
   - Gravity field (single-group single-step µs, table-build µs, per-source µs) ✓
   - Bake breakdown (heightfield / blur / relief / rivers-roads / total upload time, incl. `GC.GetAllocatedBytesForCurrentThread`) ✓ (rivers-roads `DrawSegment` included; **total upload time still uses 1831 ms live measurement**)
   - Sensor pairing (ns/pair, N=210/1040/2040 tiers)—not built (cold path, add in M3)
   - Collision pairing (ship-pairs/µs), projectile step (µs/projectile)—not built (add in M3)
   - Solvers per call: BurnArc 100 steps, Gooding, Izzo, Brent×—Gooding/Izzo ✓; BurnArc/Brent not built (add before M5)
   Criterion: **baseline numbers tabulated ✓**, and `Vector<T>.Count`/`IsHardwareAccelerated` verified ✓ (**double×4 / float×8, AVX2+AVX512F+FMA all available**).
4. Also logged: `ParallelOps.ShouldParallelize`'s **60 µs floor needs recalibration on new core** (comment itself noted "old caliber was wrong on both ends")—still open (handle with M4).

### M1 Tooling Refactor (Zero Semantic Change, Pure "Swap Language Mechanism")
- Hand-written scratch → `ArrayPool<T>`/`CollectionsMarshal`; per-step allocations like `GetEntityIds().ToList()`/`new HashSet<int>(whitelist)` → pooled or reused.
- Hot dictionaries → `CollectionsMarshal.GetValueRefOrNullRef` (skip double hash) or `FrozenDictionary` (read-only tables).
- `List.Contains` whitelists → `FrozenSet`/bitmask.
- Criteria: **allocations → 0** (`GC.GetAllocatedBytesForCurrentThread` delta), re-run existing "alloc does not grow with N" criterion, **bit-exact results**.
- **✅ First item landed (2026-10-14): `NBodyIntegrator` two sum loops `CollectionsMarshal.AsSpan` + `ref readonly` (avoids per-source 7-double struct copy) + core `AggressiveInlining`**—same-round A/B: FieldAccelJerk 84.9→81.6 ns (−4%), masked 86.7→82.6, differential 151.4→150.5 (≈noise; value is the mechanism upgrade itself). Bit-exact assertions all pass (unmasked/mask1/mask10/empty source table/differential) + assertion self-verification ✓.

### M2 Eliminate Redundant Computation (Net Gain Without New APIs)
- ~~`DifferentialAccelJerk` twice per source → compute all channels once~~ **⛔ Judged out (2026-10-14)**: ×1.8 is **definitional cost**—each source must be evaluated at pos and refPos; intermediates already shared by single `BodyAccelJerkCore` copy. Original "target" was harness noise (see §1.4 incident).
- ~~Whitelist mask linear scan → bitmask~~ **⛔ Judged out (2026-10-14)**: measured 1-item mask ≈ noise (+7 ns ceiling), 10-item mask actually faster than full scan (skips 10/11 sources) ⇒ no defect.
- **Still to investigate (real candidates)**: In table-build stage (80% of gravity field), is "same system table rebuilt per group per step"?—multiple groups sharing one system should reuse it (note S-a already deleted a "copy table per group per step" version; don't resurrect it).
- Repeated per-source differentiation per projectile in probe path → reuse main path result.
- Slow-path component lookup in `GetCircularVelocityAtTick` → cache.
- Criteria: bit-exact + harness elapsed time.

### M3 SIMD Batch (**Element-Wise / Independent Operators Only**)
- ✅ **`ApplyRelief` landed (2026-10-14, #1 big target in first batch)**: `map==0.5` vector fast path (always taken in production). x-side pattern is fully periodic (odd x ⇒ x0=(x−1)/2, tx=0.25; even x ⇒ same x0, tx=0.75) ⇒ 8 pixels need only a **fixed permutation** of 4 contiguous field elements (two 128-bit loads + `Avx2.PermuteVar8x32`, no gather needed); per-lane Lerp/Clamp/multiply-add order matches scalar verbatim ⇒ **bit-exact** (harness §7: 32/64/130/256/3072 × random field + flat field, byte-exact assertions all pass + assertion self-verification; caliber = **final bytes**). **Same-round A/B: 181.1 → 56.7 ms (3.19×)**, median 216.7 → 76.6 ms. x=0 and tail (incl. x=size−1 clamp special case) stay on original scalar; non-0.5 scale stays on original scalar (untouched).
  ⚠ Self-verification script itself hit two bugs (both fixed, worth logging): ① step ② compared "old vs new" (both legs saw same perturbation ⇒ always equal)—should compare "perturbed leg vs unperturbed leg"; ② self-test params field=0.5/low=0.25 ⇒ shade saturated at hi, perturbation **wasn't supposed** to change output. **Self-tests must be designed right too.**
- **✅ `BoxBlur` vertical half-axis landed (2026-10-14)**: lane = **8 adjacent columns** (contiguous memory ⇒ no gather), each lane walks its own recurrence along rows (`(sum−out)+in` subtract/add order, prefill `k=−r..r` order match scalar verbatim) ⇒ bit-exact (harness §8: 64/130/512 × r=3,8 × p=1,2, **float bit-pattern** comparison all pass). **Same-round A/B: 22.8 → 12.4 ms (1.84×)**. **Horizontal half-axis remains original scalar**: sliding window is serial along columns, lanes can only be "rows" (stride size ⇒ needs transpose machinery)—complexity for ~10 ms while bake has disk cache ⇒ **deferred** (if done, use 8×8 tiled transpose—pure data movement, bit-safe).
- **✅ `AccumulateHills` landed (2026-10-14)**: x-side `dx` affine ⇒ 8 lanes at once; out-of-bounds uses **`ConditionalSelect` to preserve original value** (not "add 0"—that turns −0 into +0); `w·t·t`, `1−d2/r2` order matches scalar verbatim ⇒ bit-exact. **Same-round A/B: 9.05 → 2.67 ms (3.39×)**.
- **M3 cumulative (local same-round A/B caliber)**: ApplyRelief 181→57 · BoxBlur 22.8→12.4 · AccumulateHills 9.05→2.67 ⇒ three-kernel total **213 → 72 ms (≈3×)**.
- **Self-test assembly errors hit twice in a row** (both in test script, not impl, worth logging): `BoxBlur` copies dst back to src when `p+1<passes` (**mutates input**, existing semantics) ⇒ both legs must receive independent clones; self-test ① "same input asserts equal" must also clone each feed (otherwise second call runs on mutated input). **The assertion is alive**—it caught the assembly error both times on the spot.
- Vertex color / texture fills (stars, sun disc, settlement dots): similar SIMD opportunities, handle alongside bake line.
- Sensor pairing: flatten observers/stealth into SoA (`double[] x,z,...`), `Vector<double>` 4-wide squared-diff and threshold check; **identical hit set pair-for-pair** as criterion. **⚠ Already measured 9.3 ns/pair (EW acceptance) ⇒ mechanism upgrade, low priority.**
- Collision sphere fast-reject / swept AABB scalar Min/Max → SIMD (18 scalar ops/pair).
- Criteria: **bit-exact pixels / identical hits** + harness speedup multiplier; **excludes any summation**.
- Explicitly NOT done (this batch): `FieldAccelJerk` **summation** (reduction order ⇒ red line), `MeanAbsRelief` / any `Sum`.

### M4 Threading and Statement Modernization
- ✅ **Parallel floor recalibrated (2026-10-14 landed)**: `ParallelOps.MinParallelWorkSeconds` **60 µs → 16 µs**. Harness §6 sweep (interleaved best-of-9, local 16 cores, Sqrt-loop calibrated) **parallel/serial time ratio**:

  | Total Work | 8 µs | 16 µs | 32 µs | 64 µs | 128 µs |
  |---|---|---|---|---|---|
  | count=16 | **1.21 (loss)** | 0.63 | 0.36 | 0.28 | 0.23 |
  | count=8 | 0.72 | 0.51 | 0.38 | 0.32 | 0.29 |
  | count=4 | 0.71 | 0.69 | 0.55 | 0.51 | 0.53 |
  | count=2 | 0.86 | 0.80 | 0.79 | 0.59 | 0.57 |

  Picked 16 µs as floor (worst 0.80, mostly multi-fold wins; 8 µs tier still loses at worst count ⇒ don't go lower). Beneficiary: `RendezvousCore` window-count gate drops from ≥30 cells to ≥8 cells ⇒ small-window rendezvous planning flips into parallel (measured 1.5–2× faster at that tier); other call sites (≥50 µs/item) already had threshold at count≥2, unaffected.
- ⛔ **`System.Threading.Lock` judged out (2026-10-14)**: The file containing the single cold-path lock `Operation.cs:144` **is also linked into net48 `MechJebLibTest`** (MJ port surface) ⇒ using it requires `#if` dual path for zero gain (cold-path one-shot) ⇒ keep `object` (caught on the spot by gate, logged).
- `ParallelOps` adding `ParallelOptions`/partitioning strategy—**not done for now** (no measurement backing; default partitioner behaved normally across all measured tiers).
- If moving bake off main thread → `Task` + `WhenEach`/`Parallel.ForEachAsync` (new statements), **with "main-thread stall" improvement numbers** (connects directly to backlog `Performance-Todo-MainThread-Stalls-20261001.md`)—still open (bake has disk cache ⇒ rare, low priority).
- Criteria: re-run existing `ParallelScalingCurveTests` + main-thread step time (PerfProbe) / wall-minus-CPU readout.

### M5 Algorithmic Re-Evaluation (Revisiting Previously Shelved "Separate Items")
- BurnArc Taylor V2 (the 6.6× one, "separate item" in memory)—re-measure on net10.
- Half-res bake upsampling / dirty-region-only rebaking (full 3072² every time is wasteful).
- "Locality downgrade" (`SpaceGameComp.cs:2345` separate item).
- Reduction-order items (if desired): FMA/`SinCos`/vectorized summation—**separate project + full criteria re-baseline**.

---

## 4. First Batch of Ten (M1+M2 Mix, Ready-to-Start List)

> Selection criteria: **unchanged semantics, decidable criteria, measurable gain**. Fill "before/after" columns as each lands.

| # | Location | Action | Mechanism | Criterion |
|---|---|---|---|---|
| 1 | `PFViewSurfaceBake.cs` | **✅ Landed (2026-10-14)**: 3× `GetPixels32()` per bake (3×36 MB) → **read back once, share buffer across self-check/details/caliber check** (details modify in place, single `SetPixels32` upload at end; numerically bit-exact). **No** cross-call cache/pool (holding 36 MB static to save one rare alloc isn't worth it); keep current allocs for field/low/tmp (3×9.4 MB, same reason) | Span/pool | Alloc 108 MB→36 MB/call; bake self-check readouts unchanged (confirm 92.6% coverage etc. on one game run) |
| 2 | `NBodyIntegrator.cs:175-197` | ~~`DifferentialAccelJerk` compute all channels once per source~~ | Dedup | **⛔ Withdrawn (2026-10-14): ×1.8 is definitional cost, both evaluations required (harness-noise false target)** |
| 3 | `NBodyIntegrator.cs:147-152` | ~~`ContainsId` linear scan → 32-bit mask~~ | Dedup | **⛔ Withdrawn (2026-10-14): measured 1-item mask ≈ noise, no defect** |
| 4 | `SpaceGameComp.cs:4568` | ~~Per-ignition `new HashSet<int>(whitelist)`~~ | Pool | **⛔ Judged out (2026-10-14 code check): frequency = once per ignition (not per step); tiny object; copy has semantic coupling (`ExitCircularOrbit` mutates set in place)** |
| 5 | `SpaceGameComp.cs:2485-2487,2691-2706` | ~~Per-entity `GetEntityIds()`+`GetEntityById` inside parallel body~~ | Lookup | **⛔ Judged out (2026-10-14 code check): `GetEntityIds()` returns the stored `HashSet<int>` (zero alloc); `GetEntityById` is one dict lookup—"per-step alloc" premise false** |
| 6 | `AutonomousVehicleManager.cs:386-391` | ~~Per-step `new List<int>(group.GetEntityIds())`~~ | Pool | **⛔ Judged out (2026-10-14 code check): gated outside by `PruneIntervalTicks = 120` ⇒ runs once per 120 ticks (not per step)** |
| 7 | `CelestialBodyManager.cs:592-593` + `SpaceGameComp.cs:1409` | ~~Hot lookup `GetBodyById`/`SlotOf` → `GetValueRefOrNullRef`~~ | Lookup | **⛔ Judged out (2026-10-14): single dict lookup ~10–20 ns, no double lookup; magnitude too small to justify a task** |
| 8 | `SpaceGameComp.cs:1993,2074,4140,4155,4665` | ~~`burnEnabledNetworks.Contains` (List) → `FrozenSet`~~ | Lookup | **⛔ Judged out (2026-10-14): ≤3 networks ⇒ linear scan ≈ two comparisons; also on burn-step (not per-step) path** |
| 9 | `SpaceEntityGroup.cs:2050` | ~~Slow path `GetComponent<CelestialBodyManager>()` → static cache~~ | Dedup | **⛔ Judged out (2026-10-14): hit only on cache miss (once per tick); static cache risks stale state across saves ⇒ gain < risk** |
| 10 | `SensorManager.cs:229-278` | Flatten pairing kernel to SoA + `Vector<double>` 4-wide (**independent per pair, no summation**) | SIMD | Identical hit set pair-for-pair; ns/pair (3 tiers of N). **⚠ Measured 9.3 ns/pair is already fast enough (EW line accepted) ⇒ "mechanism upgrade" not a gain item, low priority** |

**⚠ M1/M2 Ledger Re-Evaluation (2026-10-14)**: Items #2–#9 above all ended up "withdrawn / judged out" after code review + measurement—this repo's zero-alloc discipline was already achieved via manual scratch buffers; **no real target exists in the "per-step alloc" list**. Real items remaining in M1 are only #1 (landed) and "**guarding** the zero-alloc discipline" (via existing "alloc does not grow with N" criterion). **Lesson**: every "mechanism description" in a planning list must carry a "runs at what frequency" line; four of the six items here had wrong frequency/type assumptions (thought per-step, actually per 2 s / per ignition; thought allocating, actually zero-alloc).

**Landed (same batch, same name as M1, 2026-10-14)**:
- `NBodyIntegrator` two sum loops Span/ref copy-avoidance + core `AggressiveInlining` (same-round A/B −4%, bit-exact all pass);
- `ParallelOps.MinParallelWorkSeconds` **60 µs → 16 µs** (harness §6 sweep recalibration, see M4; 16–60 µs work flips from serial to parallel, measured 1.5–3× faster at that tier; worst-case count=16 tiny items loses 1.21× at 8 µs tier ⇒ floor set to 16 µs to guarantee no loss).

(M3's bake row SIMD and collision AABB SIMD follow right after, each with its own harness record.)

---

## 5. Logging, Harness, and Instrumentation (Following Repo Rules)

- **Record template for each optimization** (write into handoff doc): `location / mechanism / before / after / criterion / rollback / build config`.
- Instrumentation: `Stopwatch.GetTimestamp` (existing), `GC.GetAllocatedBytesForCurrentThread`, PerfProbe stage readouts, **1.7's new `Verse.ProfilerUI`** (frame profiling / flame graph / VRAM—also feeds the open "main-thread stall" investigation).
- Harness location: new test project on net10 side (M0-2); decide everything offline that doesn't require in-game execution (following "don't use the user as a test harness" discipline: never ask in-game what can be decided offline).
- Go in-game only for two verification types: ① full regression (batch runner / acceptance runner); ② main-thread stalls and frame time (PerfProbe + ProfilerUI).

---

## 6. Risks and Pending Decisions

| # | Item | Notes |
|---|---|---|
| 1 | **Float reduction order** | Red line: untouched by default. If you want "reductions also SIMD/reordered," requires a separate project + re-baselining all existing criteria (phase/argmin/regression geometry)—explicit "accuracy for speed" trade, needs your approval. |
| 2 | **1.6 gets no optimizations** (decided) | Speedups visible only on 1.7 ⇒ raises value of making 1.7 playable ASAP (rendering line); run both in parallel. And with no compat concessions in the 1.7 tree ⇒ large refactors like SoA-ifying `DVector3` are **permitted after "judge/probe"** (no longer forbidden, just require a dedicated task). |
| 3 | Upper bound on SIMD gains | Our hotspots are mostly "few objects × expensive math" (spherical trig / iterative solvers), not long-array pipelines ⇒ **expected gain "medium"**; real bulk was eliminating redundant work (M2) and zero alloc (M1)—which is why the order is M1→M2→M3. |
| 4 | Maintainability of `#if` dual paths | Every optimization must keep the net48 branch compiling with **equivalent behavior** (backed by Pure.Tests dual-run). |
| 5 | Local CPU capability tier | Verify `Vector<T>.Count` (AVX2=4×double; revisit separately if AVX-512 tier available); harness numbers bind to this machine—recalibrate on other machines. |

---

## 7. Relationship to the 1.7 Migration Plan (Execution Order)

```
1.7 Migration P1 (install SDK + build probe, obtain full gap list)
   └→ This plan M0 (net10 compile + dual-run tests + baseline harness)
        └→ M1/M2 (zero alloc + dedup, each with numbers)
             └→ M3 (element-wise SIMD)
                  └→ M4 (threading statement modernization, tackling "main-thread stalls" backlog alongside)
                       └→ M5 (re-evaluate separate algorithmic items; reduction items separate pending decision)
```

Presentation-layer fixes (P2–P5 of the 1.7 plan) and this plan **do not block each other**: the render line fixes "can draw," this plan fixes "computes faster," and the two rendezvous only on `PerfProbe`/ProfilerUI readouts.
