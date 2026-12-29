> [English Translation](#english-translation)

---
doc_type: handoff
created_at: 2026-09-18
for: 下一个会话（P0 开工前）
---

# 交接：P0 开工前

> **现场一句话**：三份文书已完成（台账 / P-1 适配层决策 / 计划稿 §11–§14），**尚未写一行代码**。
> 下一步 = **P0 数值底座移植**。MJ2 在 `D:\tmp\MechJeb2`（dev，HEAD `c5a6d8f`）。

---

## 0. 先读什么（顺序不能反）

| # | 文档 | 为什么这个顺序 |
|---|---|---|
| 1 | **`MechJeb参考大修计划-20260917.md` §11** | ⚠ **§11 覆盖 §0–§9**（那几节的立足点是"我们只缺架构"，已被功能覆盖的实测数字推翻）。**先读 §11 再读其它，否则会被旧结论带偏** |
| 2 | **`奇思妙想台账-20260917.md`** | 24 条想法的裁决；核心产出是"条目 4/6/10 三条债务同源"⇒ 真架构选择是"单律三通道 vs 分支化阶梯" |
| 3 | **`P-1适配层决策-20260917.md`** | 移植怎么落地（值类型 + 记录 + 委托；`OrbitExtensions` 逐字移植） |
| 4 | **`MechJeb参考大修计划-20260917.md` §12–§14** | §12 局部优化的三条约束 · §13 参照系方法论 · **§14 单一来源禁令（硬约束）** |
| 5 | `交会物理本质与闭环提法-20260917.md` **§29 起** | 理论稿的现场状态（§23–§29 是失败史，§29 是当前唯一挡在"判定成功"前面的东西） |
| 6 | `视野与电子战实施计划-20260915.md` | 只在需要动认知层时读 |

---

## 1. ⚠ 不要重新辩论的三件事

**(1) "要不要基于 MJ2 重写 / 我们的核心是不是更强"。** 已裁定，且是**用实测数字**裁的，不是口味：
MJ 约 **120 种自动能力** vs 我们约 **5 种**；工具箱我们只覆盖 **≈25–30%** 且**缺整族**（双曲动力学全部 / 任何约束优化器 / 可复用求根极小化 / 自适应 ODE + 事件 / 无量纲化 / SOI）。
**关键**：我方**仅有的两处真深度**（CW、连续律）是**两个格子**，抵不过**六个整族的缺席**。
⇒ 别再写"我们的 X 比 MJ 好"这种句子，除非你**同时**给出它在哪一族里、那一族我们缺不缺。

**(2) "七连败是不是只是运气/个别 bug"。** 个别是真 bug（§29 冻结向量、§27 死区），但**贯穿性机制**是：
$$\textbf{全部评估都是"我们的 A vs 我们的 B"，我们从来\emph{没有外部坐标原点}。}$$
于是判据只能自定，而自定的判据反复出错（§14.6 拿开环成本判闭环 → §19.2 拿静态最优判滚动执行 → §19.6 又拿同一个错判据挑视界，**同一个坑三次**）。
**MJ 当底盘消掉的就是这场判据辩论**——它同时是**参照系**（§13），不只是功能基座。

**(3) "我们特有的东西是不是都该删"。** 不是。台账把它分成了三类：**特有 regime（真价值，保留并推广）** vs **自造债务（可删）** vs **两边都有做法不同（优化战场）**。
判据不是"好不好"，而是**"MJ 为什么没有它"**：KSP 里不需要（CW），还是 MJ 的架构限制（多圈 Lambert 被 `nrev=0` 锁住）。

---

## 2. 不要重新推导的事实（每条都花过代价，直接用）

| 事实 | 备注 |
|---|---|
| MJ2 = `D:\tmp\MechJeb2`，分支 **`dev`**，HEAD **`c5a6d8f`** | **`D:\MechJeb2-dev` 不是克隆**（无 `.git`，是文件堆放） |
| **双方都是 GPL-3.0** ⇒ **可以直接移植代码，也可以移植测试** | 合规义务：`ThirdParty/MechJebLib/` + 文件头注明来源/作者/许可证 + LICENSE/README 加第三方说明 |
| **不要移 MJ 的 `Gooding`** | 我们 `Gooding.cs` 已有且含**MJ 没有的两个护栏**：共线霍曼兜底 `HohmannSolve:118`、`MAX_SERIES_ITER=200:32`（配 `DebugSeriesCapHits`，判据恒 0）。**只移 `Izzo`** |
| MJ 的 `OrbitPool` / `PatchedConics.CalculatePatch` / `SOI_intercept` / `PatchedConicInterceptBody` = **全库零调用死代码** | 不移植 |
| **18 → 移植 ≈15 个 Operation** | 去掉 2 个跨天体（用户已裁定不做）+ 1 个需 patch 链的 `CourseCorrection` |
| **周期算式在 6 处各写一遍**（既存违规） | `RendezvousGuidanceLaw:107,:286`·`RendezvousPlanner:715`·`RendezvousCore:70,:138`·`SpaceGameComp:2936` ⇒ 收敛到 `OrbitView.Period`，**6 处点名删除** |
| **`OrbitTransferPlanner` 是 `: Window`**，里面有一份**私有霍曼** | 与即将引入的 `Astro.HohmannTransferParameters` 是第二份 ⇒ 取代，窗口只留 UI 壳 |
| **`Contact` 没有中心天体字段** | 位置是世界系；而两体问题**必须先知道绕谁转** ⇒ `ITargetView` 从第一天带**中心天体假设 + `positionSigma` + 数据年龄** |
| **经纬度服务双向齐全**（`Launch/GetSurfaceState.cs`） | 反向 = **`EciToLongLat:214`**（= MJ 的 `GetLatitude/GetLongitude`）；正向 = `SurfaceState:59`+`SurfaceStateAbove:72` |
| **我们不需要 SOI** | `CelestialBodyDef` 无该字段，但**参考系是显式跟踪的**（`CelestialBodyId`+`RegisterGroupToBody`）⇒ SOI 只用于少数健全性界，需要时按 Hill 半径近似**并标注**。**禁止用 SOI 做参考系判定** |
| `StartUT`/`EndUT` 活路径上只 2 处，**恰好都在我们跳过的两条路径里** | 给平凡值，别造 patch 链 |
| **侦察报告的行号会漂移** | 我自己核实过：`RendezvousPlanner:709` 实为 `:715`、`RendezvousGuidanceLaw:126` 实为 `:107`/`:286`、`MAX_SERIES_ITER:32` 实为 `200`。**引用前自己 grep 一遍** |
| 物理前提：**轨道保持常开 ⇒ 我们的规划就是 KSP 那样的二体问题** | 设计稿 §20 已核实（不是近似）⇒ **MJ 的算法不需要物理层适配** |

> ---
> #### ⚠️ 更正（2026-09-18，实测）——**本表里有两行是错的，原文保留引以为戒。**
>
> **① 原第 2 行"双方都是 GPL-3.0"—— 错。**
> `MechJeb2/LICENSE.md` 的 GPL-3.0 只约束 **`MechJeb2/`（KSP mod 本体）**；
> **`MechJebLib/` 是独立许可的**：全部 90 个文件无例外都写
> `SPDX-License-Identifier: LicenseRef-PD-hp OR Unlicense OR CC0-1.0 OR 0BSD OR MIT-0 OR MIT OR LGPL-2.1+`
> （宽松许可析取，本项目选 MIT）。⇒ **"可以直接移植"成立且更强**（宽松→GPL-3.0 无约束），
> 但合规义务是"保留文件头署名 + 第三方说明"，**不是 GPL 义务**。详见计划稿 §11.5 的更正。
>
> **② 原第 3 行"MJ 的 `OrbitExtensions` 在仓库里、GPL、且是纯函数 ⇒ 逐字移植"—— 错。**
> 该文件在 **`MechJeb2/`（KSP 层）**、`using UnityEngine` + `MechJebLibBindings`，**不是纯函数文件**，
> 且它**才是** GPL-3.0 那一侧。可逐字的是**成员名与语义**，实现必须去 KSP 化。
> **能整文件逐字复制的只有 `MechJebLib/` 那一侧。** 详见 P-1 §0.1 的更正。
>
> **③ 本表漏了一条关键事实（P0 执行时才暴露）**：**移植面只能在 net48 编译。**
> `Functions/Angles.cs` 靠 net48 没有 `Math.Asinh/Acosh/Atanh` 才写得通（net8 上 CS0121 二义性）。
> ⇒ §3 里"互证台放 Pure.Tests"的口径作废，改为 net48 的 `Source/MechJebLibTest/`。
>
> **④ 本表漏的第二条**：**`TwoBodyTests`（`Shepperd`/`Farnocchia` 的上游验收）依赖 `MechJebLib.ODE`**,
> 当时不在闭包内 ⇒ 若按原计划走，P0 核心会**没有上游验收**。用户 2026-09-18 裁定**补上 `ODE/`**（已完成）。

---

## 3. P0 的第一步（按此顺序，别跳）

1. **先跑 `tools/test-all.ps1` 记下基线**（0 错误 / 新增警告 0 / 纯测试只增不减 / Release 字节一致）。
   ⚠ **基线数字不要写进任何文档**——它会漂，写死了就会制造假警报（本项目有过先例）。
2. **先建 `ThirdParty/MechJebLib/` 与 R1 的跨求解器互证台**，**再**开始移植。
   理由：**手性/轴约定一旦错（R1），后面每一个移植物都会给出"看起来合理"的错数**，而没有互证台就抓不到。
   互证三层：`OrbitView` ↔ `OrbitMath` ↔ 数值传播求根（同一 `(r,v)` 下周期、最近接近时刻必须一致）。
3. 再按"小 → 大"移植：`Scale` → 求根/极小化（`Bisection`/`BrentRoot`/`Newton`/`BrentMin`）→ `Shepperd`+`Farnocchia`（**顺手根治 Q11**）→ `Angles` 全套 → `Astro` 几何与事件块。
4. 然后 `OrbitView` + 逐字 `OrbitExtensions` + **1 个 Operation 端到端**（= P-1 判据 A4，L2 oracle 模板成型）。
5. **收工按 V1/V2 点删**（见 §14.5）：**"被删除的东西"逐项 `git grep` 必须零调用点**；**一项没归零，这一批就没完成**。

---

## 4. ⚠ 三个"不要做"

| # | 不要做 | 为什么 |
|---|---|---|
| **D1** | **先删台账条目 4/6/10**（分通道给权 / 面内 e 通道+继电器 / 点火死区） | 它们**在连续推力单律架构里是正确的解**（§17.5.3/§18.1/§25.2 实测证明拆掉会变差）。**它们只是"另一套架构的必需品"** ⇒ 必须留着工作到 **A4（架构对照实验）判决**，否则就是把还能跑的东西先拆了 |
| **D2** | **在基线和读数之前做"局部优化"** | §12.2：这正是七连败的形态。**先有读数，再谈优化**；且**优先调常数（换代价函数），不要换算法** |
| **D3** | **从"好玩的部分"开工**（把 15 个 Operation 接上、接交会阶梯） | P0 的数值底座与互证台不性感但没有它，后面每一步都在流沙上。**七次失败全在执行链（L4），不在算得对不对**——所以底座与探针优先 |

---

## 5. 仍然开放的未知（别当成已知用）

| # | 未知 | 影响 |
|---|---|---|
| **Q1** | **"提交 dv2 失败"的根因是不是冻结向量？**（MJ 是"冻参考系 + 活重解"，我们冻的是向量本身） | 上一轮台架实测 15° → 9.40 圈不收敛，**原因未查明**。这是"拦截 vs 交会"第四次咬人的现场 |
| **Q2** | 高推船 LEO→GEO **超预算 3.27×**；唯一找到的差别是执行器选择（`aRcs·15` 让它走 RCS，RCS 罐 ≈81 m/s 被打光） | **疑点未查实** |
| **Q8 / R5** | `IsCircularOrbit` 的**解析圆轨 ↔ 积分轨迹**表示切换，会不会让"规划用的轨道 ≠ 实际飞的轨道" | 处置已定（`OrbitView` 构造点**只从 `CurrentOrbit` 取真值**），但**现象本身未核实** |
| **R1** | KSP `Vector3d` ↔ 我们的 `DVector3` 的**手性/轴约定** | 真风险，靠 §3-2 的互证台抓 |
| **Q11** | `OrbitMath.GetPositionAtTimeDelta` 在 `e≥1` 时**静默返回输入**（双曲上传播是 no-op） | 今天不可达；P0 移植 `Shepperd` 顺手根治 |
| **A4** | **单律三通道 vs 分支化阶梯**，哪个更好 | **只有 P1/P2 可跑之后才能测**；判据必须**同场景同判据同执行器模型** |

---

## 6. 给未来自己的四条个人提醒（都是我本轮真犯过的）

1. **"我们更强"这类句子，先问"谁选的尺子"。** 我本轮两次说反：一次把低推力当成船的物理属性（其实是律自己的 `η=0.05·g` 限权），一次用自己挑的两个格子论证"核心更强"。**凡是要论断强弱，先去找外部坐标原点。**
2. **不要替代码辩护。** 七节连续失败是**方法问题**的产物，不是运气的产物；承认这一点之后，整个"以 MJ 为参照系"的路线才成立。**下次会话里最可能发生的事就是我忘了这件事，又开始替我们的实现找理由。如果出现了，回到本文档 §1。**
3. **引用别人的读数前自己核一遍。** 本轮侦察报告的行号漂了三处（结论对、数字错）。**红字先怀疑仪器**——包括怀疑递给你数字的那个东西（也可能是我自己写的上一版文档）。
4. **落地段里凡是在律之外改写指令的环节（死区 / 安全裁剪 / 执行器选择 / 圆轨退出 / 队列让位），台架必须有对应建模。** 这条已经咬过五次，逐条都在 §2.6 的 17 项清单里。

---

## 7. 一句话给实现者

> **照 MJ 的 `OrbitExtensions` 逐字抄，挂到不可变的 `OrbitView` 值类型上；`MakeNodesImpl` 的函数体一行不改；
> GUI 与节点放置留在宿主侧；死代码（`OrbitPool`/`PatchedConics`/`SOI_intercept`）不要抄。
> 唯一必须偏离 MJ 的地方是目标接口——`ITargetView` 从一开始就带中心天体假设、`positionSigma`、数据年龄，
> 因为这正是我们要比 MJ 好的那一处。**
> **每批收工，点名要删的东西必须 `git grep` 到零调用点。**

---

## English Translation

---
doc_type: handoff
created_at: 2026-09-18
for: Next session (before P0 kickoff)
---

# Handoff: Before P0 Kickoff

> **Current status in one sentence**: Three documents are complete (Ledger / P-1 Adapter Layer Decision / Plan Draft §11–§14), **not a single line of code has been written yet**.
> Next step = **P0 numerical foundation port**. MJ2 is at `D:\tmp\MechJeb2` (dev, HEAD `c5a6d8f`).

---

## 0. What to Read First (do not reverse the order)

| # | Document | Why this order |
|---|---|---|
| 1 | **`MechJeb参考大修计划-20260917.md` §11** | ⚠ **§11 overrides §0–§9** (those sections assumed "we only lack architecture," which was overturned by measured feature coverage numbers). **Read §11 before anything else, otherwise old conclusions will mislead you** |
| 2 | **`奇思妙想台账-20260917.md`** | Verdicts on 24 ideas; core output is "debts in items 4/6/10 share the same root" ⇒ the real architectural choice is "single-law three-channel vs branched ladder" |
| 3 | **`P-1适配层决策-20260917.md`** | How the port lands (value types + records + delegates; `OrbitExtensions` ported verbatim) |
| 4 | **`MechJeb参考大修计划-20260917.md` §12–§14** | §12 Three constraints on local optimization · §13 Reference-frame methodology · **§14 Single-source prohibition (hard constraint)** |
| 5 | `交会物理本质与闭环提法-20260917.md` **from §29 onward** | Live state of the theory draft (§23–§29 is the failure history; §29 is currently the only thing standing in front of "declaring success") |
| 6 | `视野与电子战实施计划-20260915.md` | Read only when touching the perception layer |

---

## 1. ⚠ Three Things Not to Re-Debate

**(1) "Should we rewrite based on MJ2 / is our core stronger."** Already decided, and decided with **measured numbers**, not taste:
MJ has roughly **120 automated capabilities** vs our roughly **5**; in the toolbox we only cover **≈25–30%** and **are missing entire families** (all hyperbolic dynamics / any constrained optimizer / reusable root-finding & minimization / adaptive ODE + events / nondimensionalization / SOI).
**Key**: Our **only two areas of real depth** (CW, continuous law) are **two cells**, which cannot outweigh **the absence of six entire families**.
⇒ Stop writing sentences like "our X is better than MJ" unless you **simultaneously** state which family it belongs to and whether we are missing that family.

**(2) "Were seven consecutive failures just bad luck / individual bugs."** Individual ones were real bugs (§29 frozen vector, §27 deadband), but the **through-line mechanism** is:
$$\textbf{All evaluations were "our A vs our B"; we never had \emph{an external coordinate origin}.}$$
So the criteria could only be self-defined, and self-defined criteria repeatedly failed (§14.6 judged closed-loop by open-loop cost → §19.2 judged rolling execution by static optimum → §19.6 picked the horizon by the same wrong criterion again, **the same pitfall three times**).
**Using MJ as the chassis eliminates this criterion debate** — it is simultaneously the **reference frame** (§13), not just a feature base.

**(3) "Should everything unique to us be deleted."** No. The ledger divides them into three categories: **unique regime (real value, keep and generalize)** vs **self-inflicted debt (deletable)** vs **both sides have it, different approach (optimization battlefield)**.
The criterion is not "good or bad," it is **"why doesn't MJ have it"**: not needed in KSP (CW), or MJ architectural limit (multi-rev Lambert locked by `nrev=0`).

---

## 2. Facts Not to Re-Derive (each cost real effort, use directly)

| Fact | Notes |
|---|---|
| MJ2 = `D:\tmp\MechJeb2`, branch **`dev`**, HEAD **`c5a6d8f`** | **`D:\MechJeb2-dev` is not a clone** (no `.git`, just dumped files) |
| **Both sides are GPL-3.0** ⇒ **code and tests can be ported directly** | Compliance duties: `ThirdParty/MechJebLib/` + file header noting source/author/license + third-party notice in LICENSE/README |
| **Do not port MJ's `Gooding`** | Our `Gooding.cs` already exists and has **two guardrails MJ lacks**: collinear Hohmann fallback `HohmannSolve:118`, `MAX_SERIES_ITER=200:32` (with `DebugSeriesCapHits`, criterion always 0). **Only port `Izzo`** |
| MJ's `OrbitPool` / `PatchedConics.CalculatePatch` / `SOI_intercept` / `PatchedConicInterceptBody` = **zero-caller dead code across the whole repo** | Do not port |
| **18 → port ≈15 Operations** | Drop 2 interplanetary ones (user ruled out) + 1 `CourseCorrection` needing a patch chain |
| **Period formula written separately in 6 places** (pre-existing violation) | `RendezvousGuidanceLaw:107,:286` · `RendezvousPlanner:715` · `RendezvousCore:70,:138` · `SpaceGameComp:2936` ⇒ converge to `OrbitView.Period`, **delete all 6 by name** |
| **`OrbitTransferPlanner` is `: Window`** and contains a **private Hohmann** | Second copy alongside the incoming `Astro.HohmannTransferParameters` ⇒ replace it, keep only the UI shell in the window |
| **`Contact` has no central body field** | Position is in world frame; two-body problems **must first know what is being orbited** ⇒ `ITargetView` carries **central body hypothesis + `positionSigma` + data age** from day one |
| **Latitude/longitude services exist in both directions** (`Launch/GetSurfaceState.cs`) | Inverse = **`EciToLongLat:214`** (= MJ's `GetLatitude/GetLongitude`); Forward = `SurfaceState:59` + `SurfaceStateAbove:72` |
| **We do not need SOI** | `CelestialBodyDef` has no such field, and **reference frames are explicitly tracked** (`CelestialBodyId` + `RegisterGroupToBody`) ⇒ SOI is only used for a few sanity bounds, approximated by Hill radius **and annotated** when needed. **Do not use SOI for frame determination** |
| `StartUT`/`EndUT` only appear in 2 live places, **both on the two paths we skip** | Supply trivial values; do not build a patch chain |
| **Recon report line numbers drift** | Verified personally: `RendezvousPlanner:709` is actually `:715`, `RendezvousGuidanceLaw:126` is actually `:107`/`:286`, `MAX_SERIES_ITER:32` is actually `200`. **Grep once yourself before citing** |
| Physics premise: **station-keeping is always on ⇒ our planning is a two-body problem like KSP** | Verified in design doc §20 (not an approximation) ⇒ **MJ's algorithms need no physics-layer adaptation** |

> ---
> #### ⚠️ Corrections (2026-09-18, measured) — **two rows in the table above are wrong; originals kept as a warning.**
>
> **① Original row 2 "Both sides are GPL-3.0" — wrong.**
> `MechJeb2/LICENSE.md`'s GPL-3.0 only binds **`MechJeb2/` (the KSP mod itself)**;
> **`MechJebLib/` is licensed separately**: all 90 files without exception state
> `SPDX-License-Identifier: LicenseRef-PD-hp OR Unlicense OR CC0-1.0 OR 0BSD OR MIT-0 OR MIT OR LGPL-2.1+`
> (permissive license disjunction; this project chooses MIT). ⇒ **"Can be ported directly" still holds and is stronger** (permissive → GPL-3.0 has no restriction),
> but the compliance obligation is "preserve file-header attribution + third-party notice," **not GPL obligations**. See the correction in plan draft §11.5.
>
> **② Original row 3 "MJ's `OrbitExtensions` is in the repo, GPL, and pure functions ⇒ port verbatim" — wrong.**
> That file is in **`MechJeb2/` (KSP layer)**, uses `using UnityEngine` + `MechJebLibBindings`, **is not a pure-function file**,
> and it **is** on the GPL-3.0 side. What can be copied verbatim are **member names and semantics**; the implementation must be de-KSP'd.
> **Only the `MechJebLib/` side can be copied verbatim file-for-file.** See the correction in P-1 §0.1.
>
> **③ One key fact missed by this table (only exposed during P0 execution)**: **The ported surface can only compile on net48.**
> `Functions/Angles.cs` relies on net48 lacking `Math.Asinh/Acosh/Atanh` (CS0121 ambiguity on net8).
> ⇒ The wording in §3 "put cross-check bench in Pure.Tests" is void; changed to net48 `Source/MechJebLibTest/`.
>
> **④ Second omission**: **`TwoBodyTests` (upstream acceptance for `Shepperd`/`Farnocchia`) depends on `MechJebLib.ODE`**,
> which was not in the closure at the time ⇒ following the original plan would leave P0's core **without upstream acceptance**. User ruled 2026-09-18 to **add `ODE/`** (done).

---

## 3. First Steps of P0 (follow this order, do not skip)

1. **First run `tools/test-all.ps1` and record the baseline** (0 errors / 0 new warnings / pure tests non-decreasing / Release byte-identical).
   ⚠ **Do not write baseline numbers into any doc** — they drift, and hardcoding them creates false alarms (this project has prior examples).
2. **Build `ThirdParty/MechJebLib/` and the R1 cross-solver verification bench first**, **before** starting to port.
   Reason: **Once handedness/axis convention is wrong (R1), every subsequent ported artifact yields "plausible-looking" wrong numbers**, which cannot be caught without a cross-check bench.
   Three layers of cross-checking: `OrbitView` ↔ `OrbitMath` ↔ numerical propagation + root-finding (for the same `(r,v)`, period and closest-approach time must match).
3. Then port small → large: `Scale` → root-finding/minimization (`Bisection`/`BrentRoot`/`Newton`/`BrentMin`) → `Shepperd`+`Farnocchia` (**also fixes Q11 root cause**) → full `Angles` → `Astro` geometry and event blocks.
4. Then `OrbitView` + verbatim `OrbitExtensions` + **1 Operation end-to-end** (= P-1 criterion A4, establishing the L2 oracle template).
5. **At wrap-up, delete named items per V1/V2** (see §14.5): **every "deleted item" must have zero call sites under `git grep`**; **if even one is not zero, the batch is not done**.

---

## 4. ⚠ Three "Do Nots"

| # | Do not | Why |
|---|---|---|
| **D1** | **Do not delete ledger items 4/6/10 first** (per-channel weighting / in-plane e-channel + relay / ignition deadband) | They are **the right solutions in the continuous-thrust single-law architecture** (§17.5.3/§18.1/§25.2 measured that removing them makes things worse). **They are simply "necessities of the other architecture"** ⇒ must keep them working until the **A4 (architecture comparison experiment) verdict**, otherwise you tear down something that still runs |
| **D2** | **Do not do "local optimization" before baselines and readings** | §12.2: this is the exact shape of the seven consecutive failures. **Get readings first, then discuss optimization**; and **prefer tuning constants (changing the cost function) over changing algorithms** |
| **D3** | **Do not start with "the fun part"** (wiring up 15 Operations, wiring the rendezvous ladder) | P0's numerical base and cross-check bench are unglamorous, but without them every later step sits on quicksand. **All seven failures were in the execution chain (L4), not in whether the math was right** — so foundation and probes come first |

---

## 5. Still-Open Unknowns (do not treat as known)

| # | Unknown | Impact |
|---|---|---|
| **Q1** | **Was the root cause of "submit dv2 failed" a frozen vector?** (MJ is "frozen frame + live re-solve"; we froze the vector itself) | Last bench run measured 15° → 9.40 orbits without converging; **cause not identified**. Fourth time "intercept vs rendezvous" bit us |
| **Q2** | High-thrust ship LEO→GEO **over budget by 3.27×**; the only difference found was actuator choice (`aRcs·15` routed it to RCS, exhausting the ≈81 m/s RCS tank) | **Suspected, not verified** |
| **Q8 / R5** | Does `IsCircularOrbit`'s **analytic circular orbit ↔ integrated trajectory** representation switch make "planned orbit ≠ actually flown orbit" | Mitigation decided (`OrbitView` constructor **reads ground truth only from `CurrentOrbit`**), but **the phenomenon itself is unverified** |
| **R1** | Handedness/axis convention between KSP `Vector3d` ↔ our `DVector3` | Real risk, caught by the §3-2 cross-check bench |
| **Q11** | `OrbitMath.GetPositionAtTimeDelta` **silently returns input** when `e≥1` (hyperbolic propagation is a no-op) | Unreachable today; P0 port of `Shepperd` fixes it at the root |
| **A4** | **Single-law three-channel vs branched ladder**, which is better | **Can only be measured once P1/P2 are runnable**; must use **same scenario, same criterion, same actuator model** |

---

## 6. Four Personal Reminders for Future Me (all genuinely committed this round)

1. **For sentences like "we are stronger," first ask "who picked the ruler."** I got this backwards twice this round: once treating low thrust as a physical property of the ship (it was actually the law's own `η=0.05·g` cap), and once arguing "stronger core" using two cells I picked myself. **Whenever claiming strength/weakness, find an external coordinate origin first.**
2. **Do not defend the code.** Seven consecutive failures are a product of **methodology**, not luck; admitting that is what makes the entire "MJ as reference frame" roadmap hold together. **The most likely failure mode next session is forgetting this and starting to make excuses for our implementation again. If that happens, come back to §1 of this doc.**
3. **Verify others' readings yourself before citing them.** This round's recon report drifted on three line numbers (right conclusions, wrong numbers). **On red text, suspect the instrument first** — including whatever handed you the number (which may be a previous version of a doc I wrote myself).
4. **Every step in the landing segment that rewrites commands outside the law (deadband / safety clip / actuator selection / circular-orbit exit / queue yield) must have corresponding modeling in the bench.** This has bitten five times already, itemized in the 17-item list in §2.6.

---

## 7. One Sentence for the Implementer

> **Copy MJ's `OrbitExtensions` verbatim onto the immutable `OrbitView` value type; leave `MakeNodesImpl`'s body untouched line-for-line;
> keep GUI and node placement on the host side; do not copy dead code (`OrbitPool`/`PatchedConics`/`SOI_intercept`).
> The only place we must diverge from MJ is the target interface — `ITargetView` carries central body hypothesis, `positionSigma`, and data age from day one,
> because that is the one place we intend to be better than MJ.**
> **At the end of every batch, every item named for deletion must have zero call sites under `git grep`.**
