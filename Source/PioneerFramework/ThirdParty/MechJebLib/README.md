> [English Translation](#english-translation)

# ThirdParty/MechJebLib —— 逐字移植的 MechJebLib 数值底座

**本目录下的 `.cs` 文件不是我们的代码。** 它们是从 MechJeb2 逐字复制的上游文件，
用来替换我们自研的、靠手工护栏兜着的数值工具（求根 / 极小化 / 传播 / 近点角换算 / 轨道几何与事件）。

## 来源

| 项 | 值 |
|---|---|
| 上游仓库 | `https://github.com/MuMech/MechJeb2`（本地参考克隆 `D:\tmp\MechJeb2`） |
| 分支 / 提交 | `dev` @ `c5a6d8f` |
| 上游路径 | `MechJebLib/` |
| 原作者 | Lamont Granquist、Sebastien Gaggini 及 MechJeb 贡献者 |
| 许可证 | 见下节 |

## 许可证

每个文件的头部保留了上游的 SPDX 标识，逐字未改：

```
SPDX-License-Identifier: LicenseRef-PD-hp OR Unlicense OR CC0-1.0 OR 0BSD OR MIT-0 OR MIT OR LGPL-2.1+
```

这是一个**宽松许可的析取**（"OR" = 使用方可任选其一）。本项目选择 **MIT**，
理由：MIT 是标准 SPDX 许可（`LicenseRef-PD-hp` 是上游自定义引用标识，含义需自行解释），
且与本项目的 GPL-3.0 兼容。

> ⚠ **注意不要把它与 MechJeb2 仓库根的 `LICENSE.md` 混淆**：那份声明的是 **GPL-3.0**，
> 约束的是 `MechJeb2/`（KSP mod 本体，含 `OrbitExtensions.cs` 等宿主层代码）。
> `MechJebLib/` 是独立许可的纯数值库——`MechJebLib/` 下全部 90 个文件都带上面这一行 SPDX，无例外。
>
> 因此："移植 MechJebLib 的数值代码"的合规义务是**保留文件头署名 + 本文档**；
> 而"移植 `MechJeb2/OrbitExtensions.cs`"（宿主层）才落在 GPL-3.0 那一侧。

## 移植范围（P0）

只取**自包含、无 alglib 依赖、无 Unity/KSP 依赖**的那部分。共 **35 个文件**（2026-09-22 实地清点核实），
按上游目录结构原样摆放：

```
Primitives/     V3  M3  Q3  Dual  DualV3  Scale  Vec  VecOps
Utils/          Statics  Check  Logger  MechJebLibException  ObjectPool
Rootfinding/    Bisection  BrentRoot  Newton
Minimization/   BrentMin
TwoBody/        Shepperd  Farnocchia
Functions/      Angles  Astro  SingleImpulseHyperbolicBurn
Lambert/        Izzo
Maneuvers/      Simple
FunctionImpls/  RealDeltaVToChangeApoapsisPrograde
ODE/            AbstractIVP  AbstractRungeKutta  BS3  DP5  DP8  DenseNode  DenseOutput  Event  Tsit5
Interpolants/   IInterpolant
```

> ⚠ **计数与清单以 `find . -name '*.cs'` 为准**：本清单曾漏掉 `Lambert/Izzo.cs` 并因此长期写着"34 个文件"，
> 2026-09-22 核对时更正。新增移植物后请重新清点，不要沿用旧数。

**`ODE/` 是 2026-09-18 由用户裁定补入的**（原文：*"赶紧补上，别手搓了"*）。原因见下节"手写 RK4"那条——
不加它，上游 `TwoBodyTests`（`Shepperd`/`Farnocchia` 的验收）搬不进来，P0 核心就没有上游验收。

**`Maneuvers/Simple.cs` + `FunctionImpls/RealDeltaVToChangeApoapsisPrograde.cs`** 是同日为 **A4（1 个 Operation 端到端）**
补入的：`OperationCircularize` / `OperationInclination` / `OperationEllipticize` 只依赖它们
（**这三个不含 alglib，可移植**），而 `OrbitalManeuverCalculator` 的多数函数依赖 `ChangeOrbitalElement`
——**那个是 alglib 依赖的，属 P1**。上游测试 `ManeuversTests/Simple.cs` 一并搬入。

> ⚠ **`ODE/` 的定位是"验收层的数值参照"，不是生产传播器。**
> 生产的传播权威是 **`NBodyIntegrator.ThirdOrderTaylorStep`**（我们的多体场三阶泰勒）。
> **不要把移植的积分器接进游戏的物理步或规划路径**——那会造成与泰勒并行的第二条传播链，
> 正是「一个概念两个权威」的事故形态。完整裁定见《MechJeb参考大修计划》§14.3 的裁定块。

**刻意不取**（各自的原因）：

| 不取 | 原因 |
|---|---|
| `Maneuvers/` **除 `Simple.cs` 外**全部、`PSG/` 全部、`Utils/AutoDiff.cs` | 依赖 vendored `alglib`（另有许可证）。属 P1 范围，且计划是用"网格扫描 + Brent"换掉 `minbleic` |
| `OrbitPool` / `PatchedConics` / `SOI_intercept` | 上游全库零调用者的死代码 |
| `Primitives/H1` `H3` `HBase` `Hn` | 只被 `FuelFlowSimulation` 与彼此引用，与本闭包无关 |
| `Utils/NullableAttributes.cs` | 是 net48/netstandard 的 BCL polyfill，在 net8 目标下会与 BCL 重复定义 |
| `FuelFlowSimulation/` `Control/` `HoverslamSimulation/` | 不在 P0 闭包内（宿主/着陆/上升相关） |
| `Functions/Interpolants.cs` | `ODE/DenseOutput.cs` 要的是 `Interpolants/IInterpolant.cs`（同名的另一个文件在 `Functions/` 命名空间下） |

> 闭包是**实测**出来的（沿 `using` 逐层追），不是估的。追的过程中曾漏掉
> `Functions/SingleImpulseHyperbolicBurn.cs`（被 `Astro.cs:838` 引用）——编译器抓到了。
> 若日后新增移植物，**照上面同样的方式把闭包重新跑一遍**，不要凭记忆。

## 当前编译环境：RimWorld 1.7 / .NET 10

主工程与两个数值测试工程现均使用 `net10.0`。2026-10-14 迁移时，仅将
`Functions/Angles.cs`、`Lambert/Izzo.cs`、`TwoBody/Farnocchia.cs` 中的
`Asinh/Atanh/Acosh` 调用明确限定为 `MechJebLib.Utils.Statics`，消除与现代
`System.Math` 的同名冲突；这些调用的公式、求值顺序和实现保持原样。
`MechJebLibTest/StaticTests.cs` 同样明确限定 `Statics.Clamp`，断言不变。

全量验收还复现了 `Maneuvers/Simple.cs` 极端椭圆的消去误差：原角动量表达式
对两个近似相等的平方项做差。现用数学等价的 `h² = 2 mu rp ra / (rp + ra)`
计算，轨道模型与最小速度增量的分支选择保持原样。新增 `rp=1e4, ra=1e17`
的确定性回归用例；修改前失败、修改后通过。原椭圆随机用例改为两个固定种子，
并从状态角动量和离心率独立核对近心点，保留原有 1e-4 误差阈值和远心点断言。
这是明确记录的数值稳定性改动。

`Source/MechJebLibTest/` 与 `Source/PioneerFramework.Pure.Tests/` 均继续链接同一份
数值源码，且无 RimWorld / Unity 引用。下文的 net48 记录属于迁移前的历史。

### L1：搬了哪些、为什么少了那些

从 `MechJebLibTest` 搬来 **40 个测试文件**（含 2 个支撑文件 `AssertionExtensions` / `ApproximateEqualException`），
覆盖 `RootfindingTests` · `FunctionsTests`（含 4 个 `KeplerianFromStateVectors*`）· **`TwoBodyTests`（`Shepperd`/`Farnocchia`）** ·
`Utils/StaticsTests/TrigonometryTests` · `StaticTests` · `Primitives/{V3,M3,Q3}Tests` 全部。

**没搬的，以及原因**：

| 没搬 | 原因 |
|---|---|
| `ODETests/` | 上游直接测 `ODE` 积分器本身。**我们已有 `TwoBodyTests` 用 `DP5` 做参照**，覆盖了我们要的用途；且 `ODETests` 依赖 `Functions`/`Astro` 全量。**若要补，属独立决定** |
| `LambertTests/` · `ManeuversTests/`（**除 `Simple.cs`**——它已搬） · `PSGTests/` · `ControlTests/` · `HoverslamTests.cs` | `Lambert` **已移 `Izzo`**（见上表），但其上游测试尚未搬；其余模块未移植（`Maneuvers` 与 `PSG` 依赖 alglib） |
| `Primitives/HTests.cs` · `VecTests` · `VecOpsTests` · `Utils/ObjectPoolTests.cs` | 类型虽已随 `ODE/` 移植，但它们的测试尚未搬——**属可补的**（当前由 `TwoBodyTests` 间接覆盖） |
| `Utils/AutoDiffTests.cs` | 依赖 alglib |
| `TestInitialization.cs` | **它的行为已合并进本项目自己的 `TestCulture.cs`**（`ObjectPoolBase.UseGlobal = false`）。原因：一个程序集只能有一个 `[assembly: TestFramework]`，而这个钩子已被 `TestCulture` 占用。**行为与上游一致** |
| `Properties/AssemblyInfo.cs` | 纯程序集元数据（标题/GUID/ComVisible），与测试无关 |

### ⚠ 一条上游测试的环境假设（我们加了 `TestCulture.cs`）

上游 `StaticTests.ToSITest` 断言 `double.PositiveInfinity.ToSI() == "Infinity"`，
而 `Statics.ToSI` 对非有限值走 `d.ToString()`（**无格式 ⇒ 吃当前文化**）。
在 zh-CN 机器上 `PositiveInfinitySymbol` 是 `"∞"` ⇒ **上游这条断言在非英文机器上必然红**。
这是上游测试的环境假设，**不是移植缺陷**（移植文件 diff 为空）。
处置 = `Source/MechJebLibTest/TestCulture.cs`（**本项目的基础设施文件，不是移植文件**）把测试进程文化钉为
`InvariantCulture`，与 `tools/test-all.ps1` 强制 `DOTNET_CLI_UI_LANGUAGE=en` 同源。

### ✅ 已结清：手写 RK4 那段债

L3 互证台里曾有一段**我们自己写的 RK4** 数值传播。它当时存在**只因为 `ODE/` 还没移植**，
而本项目方法论明确反对自造求解器（§11.3：§23–§29 七连败的根因就是"每个求解器都现推、靠手工护栏兜着"）。

**2026-09-18 已结清**：用户裁定补 `ODE/` ⇒ 手写 RK4 **连同它的自检用例一起删除**，
互证台的数值第三方改为**上游的 `DP5`**（并且把状态无量纲化到 μ=1、`|r|`=O(1)，
以对齐上游测试的尺度 regime——`Hmin = EPS` 是绝对量，不这么做求解器会工作在完全不同的尺度上）。
**`TwoBodyTests` 也已搬入并全绿**，`Shepperd`/`Farnocchia` 的上游验收不再缺席。

> **留个记号给下一个想手搓求解器的人**：这一段存在了几天，期间它"看起来在工作"。
> 它的替代品是上游被 ~5000 条用例验过的积分器。**没有理由再自己写一个。**


## ⚠ 移植面改动规则（**2026-09-26 用户裁定后重写；原「逐字不变式＝一个字不许动」已作废**）

> 用户原话：**「必要时可以修改我们移植过来的 MJ 部分，使得移植的 MJ 和我们的 PFL 之间尽可能少转换。」**
> ⇒ 旧护栏"**diff 必须为空**"**不再是禁令**。它的真实价值是"**上游 6179 条用例是我们最强的验证资产**"，
> 所以新规则按"**改一下要付多少验证成本**"分三档：

| 档 | 允许的形态 | 上游用例 | 判据 |
|---|---|---|---|
| **T-A ✅ 鼓励** | **语句级重写，公式与求值序都不变**：提循环不变量 / 提局部变量 / 同一个子表达式只算一次 / 加 `AggressiveInlining` | **仍全绿** ⇒ 资产完好 | 逐位差分 + **移植用例数不减** |
| **T-B ⚠ 逐条裁定** | **加可选参数、默认值 = 上游行为**（例：把"极轴"参数化，默认 `+z`） | 仍绿，但**宿主走的那条路不被上游覆盖** | 需**自建**差分：宿主路径 vs 上游路径（默认参数）逐位比 |
| **T-C ❌ 不做** | **改公式 / 改约定 / 改默认容差 / 改迭代上限** | **红** ⇒ 资产作废 | 必须自建整套替代验证。**不值得** |

**⚠ `Math.Pow(x,2.0) → x*x` 不算 T-A**：`pow` 是否特判 `y=2.0` 不是 CLR/CRT 保证，
而目标运行时是 Unity/Mono 的 libm ⇒ 属**待实测**。**可证的只有 `Statics.Powi(x,3)`**（平方-乘序与 C# 同结合序）。

**已改清单（每次改完在此登记：文件 · 为什么 · 上游用例是否仍全绿）**：

### 批5「类型统一」（2026-09-28）—— 全部属 **T-A**（断言与求值序都没变），上游 **6207/6207 仍全绿**

| 改动 | 涉及文件 | 为什么 | 上游用例 |
|---|---|---|---|
| **6 个 NED 船体常量改名**：`up/down/left/right/forward/back` → `bodyUp/bodyDown/bodyLeft/bodyRight/bodyForward/bodyBack`（**值一个都没动**） | 原 `Primitives/V3.cs` + 9 个上游测试文件（`Q3Tests/*`、`M3Tests/*`、`V3Tests/*`）**共 139 处** | 类型统一（U2/U3）后这 6 个 NED 常量与宿主 `DVector3` 的**世界系**同名常量撞名（同名、值正交）⇒ 必须有一边改名；改的是"名字在说谎"的那一边 | 仍全绿 |
| **`Primitives/V3.cs` 删除**，`V3` 改为指向宿主的别名 `global using V3 = PioneerFramework.DVector3;` | 新增 `_PFL/GlobalAlias.cs`（**本目录里唯一的非上游文件**，`_PFL` 前缀 + 文件头声明）；`MechJebLibTest` 的 `LangVersion` 8 → 12（`global using` 要 C# ≥ 10） | 用户 2026-09-26 裁定「`V3` 与 `DVector3` 统一」；上游测试源码因此**一个字不用改** | 仍全绿 |
| **4 个分歧成员采用上游语义** | 合并后的 `Base/Core/DVector3.cs`：`Equals`（NaN 判相等）· `ToString`（`[G17]` 不变文化 + `IFormattable`）· `normalized`（NaN→zero）· `Normalize()`（NaN→zero + 赋值 `this`） | 让上游赢 ⇒ 那批断言（`EqualityHashingTests` / `StringRepresentationTests`）继续有效 | 仍全绿 |
| **两个恒等转换函数删除**（`OrbitView` 那一对 + `OrbitAdapter` 的两个转发） | 宿主侧 39 处调用点 + 两个测试工程 27 处 | 类型统一后它们退化为"原样搬运三个分量" ⇒ 零行为变化，纯减法（§12.4） | 不涉及（宿主/自研文件） |

⇒ 净效果：**全库一个双精度三矢量类型**，且宿主 `DVector3` 从此被上游 6207 条用例覆盖（§12.4 的"白拿收益"）。
⚠ **文件计数口径**：`find . -name '*.cs'` 现在会多出 `_PFL/GlobalAlias.cs` 这一个**我们自己的**文件（它不属上游）。

**核验方式（改成"报出差异"而不是"必须为空"）**：

```bash
SRC=/path/to/MechJeb2/MechJebLib; DST=Source/PioneerFramework/ThirdParty/MechJebLib
for f in $(cd "$DST" && find . -name '*.cs' | sed 's|^\./||'); do diff -q "$SRC/$f" "$DST/$f" || echo "DIFF: $f"; done
```

### U-4「方位基准统一」—— ⛔ **2026-10-01 试做后撤回**（T-C 档；上游用例**确实会红**）

**结论：不做（维持"已登记未统一"）。** 用户 2026-10-01 先裁"要做"，但**实测推翻了当时的影响面估计**，按本规则 T-C 档撤回。

| 试过什么 | 结果 | 为什么撤回 |
|---|---|---|
| `LongitudeFromBCI` 的方位基准改成宿主口径（`Atan2(-r.z, r.x)` → `Atan2(r.x, -r.z)`）、`RhatFromLatLng` 同步、`ECIToENU`/`ENUToECI` 两份矩阵按新 λ 重写 | **上游用例红 ≥2 条**（闸门实测：`Failed: 2`，已确认其一 = `FunctionsTests.ECIToPitchHeadingTest1` 第 80 行，期望 π/2、实得 3π/2） | 属 **T-C（改约定）**：要动**上游用例的期望值**，而"期望值原样保留"是移植面的红线（对比：批5 类型统一之所以是 T-A，正因为断言一个没动） |

**为什么当初的影响面估计错了（留档给下次）**：我只 grep 了 `LongitudeFromBCI`/`ECIToENU`/`ENUToECI` 三个**核心符号**，
而真正把它吃进断言的是**包装层**（`ECIToPitchHeading` ← `ECIToENU`；`VelocityForInclination`/`HeadingForLaunchInclination` ← `Simple.cs`）。
⇒ 教训与 P1 那次同族：**改这一族前，要把包装层一起数进来**（"谁的输出会因此变"要按依赖闭包数，不是按符号名数）。

### 上游外依赖：`JetBrains.Annotations` —— 不引入，靠 Unity 白拿

`Functions/Angles.cs` 有 6 处 `[UsedImplicitly]`（纯 ReSharper 提示、**零运行时语义**），
来自 `using JetBrains.Annotations;`。

- **主工程（net48 + Unity）**：`UsedImplicitlyAttribute` **已经存在于 RimWorld 自带的
  `UnityEngine.CoreModule`**（Unity 内置了这份 JetBrains 标注）⇒ `using` 直接解析到它，
  **不需要任何包**。实测：试图 `PackageReference` 引入 `JetBrains.Annotations` 会立刻
  **CS0433（类型同时存在于 Unity 与包中）**。
- 因此**不引入包**，文件也**不删属性** ⇒ 逐字不变式完整保留。
- ⚠ 这也是这些文件**不能进 net8 工程**的第二个原因：net8 侧没有 Unity，`using JetBrains.Annotations;`
  会因找不到命名空间而编译失败。

## 与我们的代码的边界

- 本目录**只有上游代码**。我们自己的适配层（`OrbitView` / `BodyView` / `ITargetView` / `PlanNode`）
  以及自己的算法**一律不放进这里**。
- 移植物的命名空间保持上游的 `MechJebLib.*`，类型名保持上游原名 ⇒
  "哪一份是上游、哪一份是我们的"在文件系统与命名空间两个层面都机械可判。
- **单一来源**：本目录引入的每个概念只允许一个权威。若我们已有的实现与之重合，
  按《MechJeb参考大修计划》§14.2 的 J2 **删除我们的那份**，不得"移植一份留一份"。

### ✅ 已消解：重复权威 `Base/Core/MJStatics.cs`（2026-09-22 记）

`PioneerFramework.MJStatics` 是上游 `MechJebLib.Utils.Statics` 的**手抄残缺版**，且已经漂移
（`Asinh/Atanh/Acosh` 是朴素一行式）。**2026-09-18 已删除该文件**，`Base/Orbital/Gooding.cs`
改为直接 `using static MechJebLib.Utils.Statics`（文件头留有这段沿革注释）。

原先"当前做不了"的理由是结构性的：`Gooding.cs` 被链进 **net8** 的 `Pure.Tests`，而移植的
`Statics` 无法在 net8 下编译。**该前提已消失** —— 同日用户裁定 `Pure.Tests` 由 net8.0 改为 **net48**，
移植面整份 `Compile Include`，net8/net48 分裂不复存在。
⇒ 本项**不再是待办**；若日后有人把 `Pure.Tests` 改回 net8，这条会立刻复活。

---

## English Translation

# ThirdParty/MechJebLib — Verbatim-Ported MechJebLib Numerical Foundation

**The `.cs` files in this directory are not our code.** They are upstream files copied verbatim from MechJeb2
to replace our in-house numerical utilities that relied on manual guardrails (rootfinding / minimization / propagation / anomaly conversion / orbital geometry and events).

## Source

| Item | Value |
|---|---|
| Upstream Repository | `https://github.com/MuMech/MechJeb2` (local reference clone `D:\tmp\MechJeb2`) |
| Branch / Commit | `dev` @ `c5a6d8f` |
| Upstream Path | `MechJebLib/` |
| Original Authors | Lamont Granquist, Sebastien Gaggini, and MechJeb contributors |
| License | See next section |

## License

The header of every file preserves the upstream SPDX identifier verbatim:

```
SPDX-License-Identifier: LicenseRef-PD-hp OR Unlicense OR CC0-1.0 OR 0BSD OR MIT-0 OR MIT OR LGPL-2.1+
```

This is a **disjunction of permissive licenses** ("OR" = the user may choose any one). This project selects **MIT**,
because MIT is a standard SPDX license (`LicenseRef-PD-hp` is a custom upstream reference identifier whose meaning requires self-interpretation)
and is compatible with this project's GPL-3.0.

> ⚠ **Do not confuse this with `LICENSE.md` at the root of the MechJeb2 repository**: that file declares **GPL-3.0**,
> which governs `MechJeb2/` (the KSP mod itself, including host-layer code such as `OrbitExtensions.cs`).
> `MechJebLib/` is an independently licensed pure numerical library — all 90 files under `MechJebLib/` carry the SPDX line above without exception.
>
> Therefore, the compliance obligation for "porting MechJebLib's numerical code" is **preserving file-header attribution + this document**;
> whereas "porting `MechJeb2/OrbitExtensions.cs`" (host layer) falls on the GPL-3.0 side.

## Porting Scope (P0)

Only the **self-contained, no-alglib, no-Unity/KSP** subset is taken. Total of **35 files** (verified by on-disk inventory on 2026-09-22),
arranged following the upstream directory structure verbatim:

```
Primitives/     V3  M3  Q3  Dual  DualV3  Scale  Vec  VecOps
Utils/          Statics  Check  Logger  MechJebLibException  ObjectPool
Rootfinding/    Bisection  BrentRoot  Newton
Minimization/   BrentMin
TwoBody/        Shepperd  Farnocchia
Functions/      Angles  Astro  SingleImpulseHyperbolicBurn
Lambert/        Izzo
Maneuvers/      Simple
FunctionImpls/  RealDeltaVToChangeApoapsisPrograde
ODE/            AbstractIVP  AbstractRungeKutta  BS3  DP5  DP8  DenseNode  DenseOutput  Event  Tsit5
Interpolants/   IInterpolant
```

> ⚠ **The authoritative count and list come from `find . -name '*.cs'`**: this list previously omitted `Lambert/Izzo.cs` and therefore long read "34 files";
> corrected during verification on 2026-09-22. Re-inventory after adding new ported files instead of reusing old counts.

**`ODE/` was added on 2026-09-18 by user ruling** (original quote: *"Add it right away, stop hand-rolling it"*). See the "hand-written RK4" item below for the reason —
without it, upstream `TwoBodyTests` (acceptance tests for `Shepperd`/`Farnocchia`) could not be brought over, leaving the P0 core without upstream verification.

**`Maneuvers/Simple.cs` + `FunctionImpls/RealDeltaVToChangeApoapsisPrograde.cs`** were added on the same day for **A4 (1 end-to-end Operation)**:
`OperationCircularize` / `OperationInclination` / `OperationEllipticize` depend only on them
(**these three have no alglib dependency and are portable**), whereas most functions in `OrbitalManeuverCalculator` depend on `ChangeOrbitalElement`
— **which depends on alglib and belongs to P1**. The upstream test `ManeuversTests/Simple.cs` was brought over alongside them.

> ⚠ **`ODE/` is positioned as a "numerical reference for the verification layer", not a production propagator.**
> The production propagation authority is **`NBodyIntegrator.ThirdOrderTaylorStep`** (our multi-body 3rd-order Taylor).
> **Do not wire the ported integrators into the game's physics step or planning path** — that would create a second propagation chain parallel to Taylor,
> which is exactly the "two authorities for one concept" failure mode. See the ruling block in §14.3 of the *MechJeb Reference Overhaul Plan*.

**Deliberately excluded** (with reasons):

| Excluded | Reason |
|---|---|
| All of `Maneuvers/` **except `Simple.cs`**, all of `PSG/`, `Utils/AutoDiff.cs` | Depend on vendored `alglib` (separate license). Belongs to P1, with plans to replace `minbleic` with "grid scan + Brent" |
| `OrbitPool` / `PatchedConics` / `SOI_intercept` | Dead code with zero callers across the entire upstream repository |
| `Primitives/H1` `H3` `HBase` `Hn` | Referenced only by `FuelFlowSimulation` and each other; unrelated to this closure |
| `Utils/NullableAttributes.cs` | BCL polyfill for net48/netstandard; causes duplicate definitions with the BCL on net8 targets |
| `FuelFlowSimulation/` `Control/` `HoverslamSimulation/` | Outside the P0 closure (host/landing/ascent related) |
| `Functions/Interpolants.cs` | `ODE/DenseOutput.cs` requires `Interpolants/IInterpolant.cs` (a different file of the same name under the `Functions/` namespace) |

> The closure was **measured** (traced layer-by-layer along `using`), not estimated. Along the way,
> `Functions/SingleImpulseHyperbolicBurn.cs` (referenced by `Astro.cs:838`) was initially missed — the compiler caught it.
> If adding ported files in the future, **re-run the closure the same way** instead of relying on memory.

## Current Build Environment: RimWorld 1.7 / .NET 10

Both the main project and the two numerical test projects now use `net10.0`. During the 2026-10-14 migration, only the
`Asinh/Atanh/Acosh` calls in `Functions/Angles.cs`, `Lambert/Izzo.cs`, and `TwoBody/Farnocchia.cs` were explicitly qualified with `MechJebLib.Utils.Statics` to resolve name collisions with modern
`System.Math`; the formulas, evaluation order, and implementations of those calls remain unchanged.
`MechJebLibTest/StaticTests.cs` similarly qualifies `Statics.Clamp` explicitly, with assertions unchanged.

Full acceptance also reproduced a cancellation error for extreme ellipses in `Maneuvers/Simple.cs`: the original angular-momentum expression
subtracted two nearly equal squared terms. It is now computed using the mathematically equivalent `h² = 2 mu rp ra / (rp + ra)`,
keeping the orbital model and minimum-delta-V branch selection unchanged. Added a deterministic regression test with `rp=1e4, ra=1e17`;
it failed before the fix and passed after. The original randomized ellipse test was switched to two fixed seeds
and independently verifies periapsis from state angular momentum and eccentricity, retaining the original 1e-4 error threshold and apoapsis assertion.
This is an explicitly documented numerical-stability change.

Both `Source/MechJebLibTest/` and `Source/PioneerFramework.Pure.Tests/` continue to link the same
numerical source files with no RimWorld / Unity references. The net48 notes below are pre-migration history.

### L1: What Was Ported and What Was Omitted

Ported **40 test files** from `MechJebLibTest` (including 2 support files `AssertionExtensions` / `ApproximateEqualException`),
covering `RootfindingTests`, `FunctionsTests` (including 4 `KeplerianFromStateVectors*`), **`TwoBodyTests` (`Shepperd`/`Farnocchia`)**,
`Utils/StaticsTests/TrigonometryTests`, `StaticTests`, and all of `Primitives/{V3,M3,Q3}Tests`.

**Not ported, and why**:

| Omitted | Reason |
|---|---|
| `ODETests/` | Directly tests the upstream `ODE` integrators themselves. **We already have `TwoBodyTests` using `DP5` as a reference**, covering our use case; and `ODETests` depends on all of `Functions`/`Astro`. **Adding it later is a separate decision** |
| `LambertTests/`, `ManeuversTests/` (**except `Simple.cs`**, which is ported), `PSGTests/`, `ControlTests/`, `HoverslamTests.cs` | **`Izzo` is ported** under `Lambert` (see table above), but its upstream tests are not yet ported; remaining modules are not ported (`Maneuvers` and `PSG` depend on alglib) |
| `Primitives/HTests.cs`, `VecTests`, `VecOpsTests`, `Utils/ObjectPoolTests.cs` | The types were ported along with `ODE/`, but their tests are not yet ported — **candidates to add later** (currently covered indirectly by `TwoBodyTests`) |
| `Utils/AutoDiffTests.cs` | Depends on alglib |
| `TestInitialization.cs` | **Its behavior was merged into this project's own `TestCulture.cs`** (`ObjectPoolBase.UseGlobal = false`). Reason: an assembly may have only one `[assembly: TestFramework]`, and that hook is already occupied by `TestCulture`. **Behavior matches upstream** |
| `Properties/AssemblyInfo.cs` | Pure assembly metadata (title/GUID/ComVisible), unrelated to tests |

### ⚠ An Upstream Test Environment Assumption (We Added `TestCulture.cs`)

Upstream `StaticTests.ToSITest` asserts `double.PositiveInfinity.ToSI() == "Infinity"`,
whereas `Statics.ToSI` formats non-finite values with `d.ToString()` (**unformatted ⇒ uses current culture**).
On zh-CN machines, `PositiveInfinitySymbol` is `"∞"` ⇒ **this upstream assertion necessarily fails on non-English machines**.
This is an upstream test environment assumption, **not a porting defect** (the ported file diff is empty).
Resolution = `Source/MechJebLibTest/TestCulture.cs` (**this project's infrastructure file, not a ported file**) pins the test process culture to
`InvariantCulture`, matching `tools/test-all.ps1` forcing `DOTNET_CLI_UI_LANGUAGE=en`.

### ✅ Resolved: The Hand-Written RK4 Debt

The L3 cross-verification harness previously contained a **hand-written RK4** numerical propagator. It existed **only because `ODE/` had not yet been ported**,
while this project's methodology explicitly opposes home-grown solvers (§11.3: the root cause of the §23–§29 seven-in-a-row failure streak was "deriving each solver from scratch and propping it up with manual guardrails").

**Resolved on 2026-09-18**: User ruled to add `ODE/` ⇒ the hand-written RK4 **and its self-check test cases were deleted together**,
and the numerical third party in the cross-verification harness was switched to **upstream `DP5`** (and states were nondimensionalized to μ=1, `|r|`=O(1)
to align with the upstream test scale regime — `Hmin = EPS` is an absolute quantity, and without this the solver operates in a completely different regime).
**`TwoBodyTests` was also brought over and is all green**, so upstream verification of `Shepperd`/`Farnocchia` is no longer absent.

> **A note for the next person tempted to hand-roll a solver**: this piece existed for a few days, during which it "appeared to work".
> Its replacement is an upstream integrator verified by ~5000 test cases. **There is no reason to write another one yourself.**


## ⚠ Port Surface Modification Rules (**Rewritten after 2026-09-26 user ruling; original "verbatim invariant = not a single character may change" is deprecated**)

> Original user quote: **"When necessary, we may modify the ported MJ parts so that as little conversion as possible is needed between ported MJ and our PFL."**
> ⇒ The old guardrail "**diff must be empty**" is **no longer a ban**. Its real value is that "**the 6179 upstream test cases are our strongest verification asset**",
> so the new rules divide changes into three tiers based on **"how much verification cost a change incurs"**:

| Tier | Allowed Form | Upstream Tests | Criterion |
|---|---|---|---|
| **T-A ✅ Encouraged** | **Statement-level rewrites leaving formulas and evaluation order unchanged**: hoist loop invariants / extract locals / compute identical subexpressions once / add `AggressiveInlining` | **Still all green** ⇒ asset intact | Bitwise diff + **no reduction in ported test count** |
| **T-B ⚠ Case-by-case Ruling** | **Add optional parameters whose default value = upstream behavior** (e.g., parameterize "polar axis", default `+z`) | Still green, but **the host path is not covered by upstream** | Requires **custom** differential test: host path vs upstream path (default args) compared bitwise |
| **T-C ❌ Do Not Do** | **Change formulas / change conventions / change default tolerances / change iteration caps** | **Red** ⇒ asset invalidated | Requires building an entire replacement verification suite. **Not worth it** |

**⚠ `Math.Pow(x,2.0) → x*x` is NOT T-A**: whether `pow` special-cases `y=2.0` is not guaranteed by the CLR/CRT,
and the target runtime is Unity/Mono's libm ⇒ **pending measurement**. **Only `Statics.Powi(x,3)` is provable** (square-multiply order matches C# associativity).

**Change Log (record each change here: file · why · whether upstream tests remain all green)**:

### Batch 5 "Type Unification" (2026-09-28) — All **T-A** (assertions and evaluation order unchanged), upstream **6207/6207 still all green**

| Change | Affected Files | Why | Upstream Tests |
|---|---|---|---|
| **Renamed 6 NED body constants**: `up/down/left/right/forward/back` → `bodyUp/bodyDown/bodyLeft/bodyRight/bodyForward/bodyBack` (**no values changed**) | Former `Primitives/V3.cs` + 9 upstream test files (`Q3Tests/*`, `M3Tests/*`, `V3Tests/*`), **139 occurrences total** | After type unification (U2/U3), these 6 NED constants collided with the **world-frame** constants of the same names on host `DVector3` (same names, orthogonal values) ⇒ one side had to be renamed; the side whose "names were lying" was renamed | Still all green |
| **Deleted `Primitives/V3.cs`**, turning `V3` into an alias pointing to the host: `global using V3 = PioneerFramework.DVector3;` | Added `_PFL/GlobalAlias.cs` (**the only non-upstream file in this directory**, `_PFL` prefix + file-header declaration); `MechJebLibTest` `LangVersion` 8 → 12 (`global using` requires C# ≥ 10) | User ruled on 2026-09-26 to "unify `V3` and `DVector3`"; upstream test source therefore **required zero character changes** | Still all green |
| **Adopted upstream semantics for 4 diverging members** | Merged `Base/Core/DVector3.cs`: `Equals` (NaN equals NaN) · `ToString` (`[G17]` invariant culture + `IFormattable`) · `normalized` (NaN→zero) · `Normalize()` (NaN→zero + assigns `this`) | Let upstream win ⇒ those assertions (`EqualityHashingTests` / `StringRepresentationTests`) remain valid | Still all green |
| **Deleted two identity conversion functions** (the `OrbitView` pair + two forwarders in `OrbitAdapter`) | 39 host call sites + 27 sites across two test projects | After type unification they degenerated into "copy three components verbatim" ⇒ zero behavior change, pure subtraction (§12.4) | N/A (host / in-house files) |

⇒ Net effect: **a single double-precision 3-vector type across the entire codebase**, and host `DVector3` is now covered by all 6207 upstream test cases (the "free gain" of §12.4).
⚠ **File count note**: `find . -name '*.cs'` now includes the single extra **in-house** file `_PFL/GlobalAlias.cs` (not from upstream).

**Verification command (changed to "report diffs" instead of "must be empty")**:

```bash
SRC=/path/to/MechJeb2/MechJebLib; DST=Source/PioneerFramework/ThirdParty/MechJebLib
for f in $(cd "$DST" && find . -name '*.cs' | sed 's|^\./||'); do diff -q "$SRC/$f" "$DST/$f" || echo "DIFF: $f"; done
```

### U-4 "Azimuth Reference Unification" — ⛔ **Reverted after trial on 2026-10-01** (T-C tier; upstream tests **do fail**)

**Conclusion: do not do (remains "logged, not unified").** The user initially ruled "do it" on 2026-10-01, but **measurement overturned the impact estimate made at the time**, so it was reverted under the T-C rule.

| What Was Tried | Result | Why Reverted |
|---|---|---|
| Changed `LongitudeFromBCI` azimuth reference to host convention (`Atan2(-r.z, r.x)` → `Atan2(r.x, -r.z)`), synced `RhatFromLatLng`, and rewrote `ECIToENU`/`ENUToECI` matrices for the new λ | **Upstream tests failed ≥2** (gate measured `Failed: 2`; one confirmed = `FunctionsTests.ECIToPitchHeadingTest1` line 80, expected π/2, got 3π/2) | Belongs to **T-C (convention change)**: would require modifying **expected values in upstream tests**, and "keep expected values unchanged" is the red line of the port surface (by contrast, Batch 5 type unification was T-A precisely because not a single assertion changed) |

**Why the original impact estimate was wrong (archived for next time)**: I only grepped the three **core symbols** `LongitudeFromBCI`/`ECIToENU`/`ENUToECI`,
while what actually fed them into assertions were the **wrapper layers** (`ECIToPitchHeading` ← `ECIToENU`; `VelocityForInclination`/`HeadingForLaunchInclination` ← `Simple.cs`).
⇒ Same family of lesson as P1: **before changing this family, count the wrapper layers together** ("whose output changes" must be counted by dependency closure, not by symbol name).

### External Upstream Dependency: `JetBrains.Annotations` — Not Added, Provided Free by Unity

`Functions/Angles.cs` has 6 `[UsedImplicitly]` attributes (pure ReSharper hints, **zero runtime semantics**),
coming from `using JetBrains.Annotations;`.

- **Main project (net48 + Unity)**: `UsedImplicitlyAttribute` **already exists in RimWorld's bundled
  `UnityEngine.CoreModule`** (Unity includes this JetBrains annotation) ⇒ `using` resolves directly to it,
  **requiring no package**. Verified: attempting to add `JetBrains.Annotations` via `PackageReference` immediately causes
  **CS0433 (type exists in both Unity and the package)**.
- Therefore **no package is added** and **no attributes are removed from the file** ⇒ verbatim invariant stays fully intact.
- ⚠ This is also the second reason these files **cannot enter a net8 project**: net8 has no Unity, so `using JetBrains.Annotations;`
  fails to compile because the namespace cannot be found.

## Boundary with Our Code

- This directory contains **only upstream code**. Our own adapter layer (`OrbitView` / `BodyView` / `ITargetView` / `PlanNode`)
  and our own algorithms **must never be placed here**.
- Ported files keep upstream namespaces (`MechJebLib.*`) and upstream type names ⇒
  "which is upstream and which is ours" is mechanically decidable at both the filesystem and namespace levels.
- **Single source of truth**: each concept introduced in this directory may have only one authority. If an existing implementation of ours overlaps with it,
  delete ours per J2 of the *MechJeb Reference Overhaul Plan* §14.2 — never "port one and keep one".

### ✅ Resolved: Duplicate Authority `Base/Core/MJStatics.cs` (noted 2026-09-22)

`PioneerFramework.MJStatics` was a **hand-copied incomplete version** of upstream `MechJebLib.Utils.Statics` and had already drifted
(`Asinh/Atanh/Acosh` were naive one-liners). **That file was deleted on 2026-09-18**, and `Base/Orbital/Gooding.cs`
was changed to use `using static MechJebLib.Utils.Statics` directly (its file header keeps this history comment).

The previous reason "cannot do this right now" was structural: `Gooding.cs` was linked into **net8** `Pure.Tests`, while the ported
`Statics` could not compile under net8. **That premise has disappeared** — on the same day, the user ruled to change `Pure.Tests` from net8.0 to **net48**,
so the entire port surface is included via `Compile Include`, and the net8/net48 split no longer exists.
⇒ This item is **no longer pending**; if anyone ever reverts `Pure.Tests` back to net8, this issue will immediately return.
