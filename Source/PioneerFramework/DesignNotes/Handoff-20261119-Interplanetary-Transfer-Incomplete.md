> [English Translation](#english-translation)

# 行星际转移（火炬）—— 未完善，待补清单

> 状态：**可用但未完善**，2026-11-19 收口。
> 作者：DSH（本次会话）；改动已进 `master`（`15381f3` + 合并提交 `47ebf61`）。
> 用途：提醒后来者（包括我）这里还有坑，**不要当成已完工**。

---

## 1. 现在能做什么（已验证）

| 环节 | 状态 | 证据 |
|---|---|---|
| 规划（纯核） | ✅ 5 档成立 | 1 g / 2、3、5 天；0.3 g / 5、8 天 |
| 传播器 | ✅ 自检 | 圆轨道跑满一圈：闭合误差 1.2e-8、能量漂移 0.000% |
| 出航燃烧 | ✅ | `BeginBurn`，方向冻结，实机实交 Δv = 命令 |
| 到达捕获 | ✅ | SOI 边界二维解，重放验证「束缚 + 远心点 ≤0.95×SOI + 近心点 ≤0.70×SOI」 |
| 自动圆化 | ✅ | 等 `r ≤ 0.70×SOI` 再圆化（留 30% 余量），3 天超时兜底 |
| 存档 | ✅ | `torchPlan` 13 个量用 `Scribe_Values` 存，读档可续飞 |
| 距离显示 | ✅ | PFView 驾驶舱面板：`火炬 <阶段>｜距目标 x.xxe9 m（n.n×SOI）` |

真参数（`NFexp/1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml`）：

```
燧阳 GM      2.4369393583e19
Rimata       自转轨道 2.0e10 m、GM 2.0e14、半径 5000 km
赭砂         轨道 1.3333e10 m、GM 2.4e14、半径 5300 km、周期 1959591.794 s、相位 4.596
赭砂 SOI     1.325e8 m（适配器算出的当量半径）
```

---

## 2. 明确不成立 / 会拒绝的情况

| 情况 | 现象 | 原因 |
|---|---|---|
| **1 g / 1 天** | 规划拒绝 | 刹车占飞行时间 15.8%，两段近似失效 |
| **1 g / 2 天（旧版）** | 旧实现给出 19029e6 m 远心点被拒；新版成立 | 旧版在“最近接近点”捕获，深处速度太高刹不住 |
| 船不在恒星帧 | `需要先离开当前天体` | 必须先出当前天体 SOI |
| 目标为恒星本身 | 直接拒绝 | — |

---

## 3. 待补（按优先级）

### P0 —— 功能正确性
1. **捕获精度不足**：设计的近心点是 `0.5×SOI`，实际达成 `0.61–0.64×SOI`（有限燃烧 + 中点近似）。
   现在靠把圆化门槛放宽到 `0.70×SOI` 兜住。应当改为：燃烧结束后**实测一次轨道要素**，若 `r_p` 超窗就补一次小修正（事件驱动，不是每步规划）。
2. **捕获段中点仍是近似**：`SolveCapture` 在边界处解算，燃烧中点落在边界；实际验证时刻是燃尽点。
   建议把“解算点”与“燃尽点”显式区分，并做 2 轮迭代（出航段已经这么做，到达段还没有）。
3. **圆化只在“降到一个半径”时触发**：若捕获后的轨道近心点落在 0.65–0.70×SOI，圆化半径会偏大；
   高轨目标应当明确写进规划（目标圆轨半径作为参数传入，而不是运行时的隐式门限）。

### P1 —— 可用性
4. **UI 只有一行**：没有倒计时、没有“下一事件在 T−xx h”、没有失败原因展示。
5. **距离每 3000 物理秒才刷新**：显示会跳；应改成探测频率不变、显示按最近两次插值。
6. **队列里看不到机动**：B 方案用 `BeginBurn` 直接执行，`plannedManeuvers` 里没有节点。
   若玩家想要“可见的计划”，需要在 PFView 里自绘一条时间轴（不是把节点塞回队列）。

### P2 —— 健壮性
7. **`torchPhase` 的阶段语义散落在 `AdvanceTorchPlan` 里**（1/2/3/4 硬编码），应提成枚举并加注释。
8. **没有失败回退**：规划失败时只打日志，玩家看不到“为什么”。应把 `reason` 送到 UI。
9. **`torchTargetDistance` 不序列化**（只用于显示），读档后要等一次探测才有值——可接受但应写注释。
10. **多船并发**：目前没有测试“两艘船同时转移”的路径（`burnWatch`、`transferProbes` 都是按 groupId 分键，理论支持，但未验证）。

### P3 —— 覆盖
11. **纯核测试只覆盖 1 g / 0.3 g 两档**，没有 3 g、10 g；也没有“目标轨道偏心”的用例。
12. **没有端到端的离线重放**（规划 → 两段燃烧 → 捕获 → 圆化），只有分段验证。
13. **方盒 SOI**：规划用内接球（当量半径），运行时的切系用盒判据；两者在盒角方向最多差 ~1.73 倍。
    目前靠“圆化留 30% 余量”覆盖，没有直接对齐判据。

---

## 4. 关键实现位置

```
Source/PioneerFramework/PhysicsEngine/Trajectory/TorchExecutionCore.cs   纯核：Propagate / SearchBoundary / SolveCapture / TryPlan
Source/PioneerFramework/PhysicsEngine/Trajectory/TorchTransferCore.cs    二维捕获解 TryPlanCaptureVector
Source/PioneerFramework/PhysicsEngine/Step/SpaceGameComp.Interplanetary.cs  TryBeginTorchTransferEventDriven / AdvanceTorchPlan
Source/PioneerFramework/PhysicsEngine/Model/SpaceEntityGroup.cs          torchPlan / torchPhase / torchSoi … + Scribe
Source/PioneerFramework/Presentation/PFView/MainTabWindow_PFView.Cockpit.cs  状态行显示
Source/PioneerFramework.Pure.Tests/Torch*.cs                             复刻台与单元测试
```

授权：`Source/PioneerFramework/DesignNotes/后端变更授权-20261118-火炬转移.md`（含 2026-11-19 追加段：证据 / 判据 / 回退）

---

## 5. 回退方法

若火炬相关路径出问题，回退到队列实现：

```
git revert 15381f3        # 只回退火炬这一批（不含 Defs 迁移）
或
git checkout 038F7ABA 版本对应的 SpaceGameComp.Interplanetary.cs（队列 + 补烧）
并删除 group.torchPlan / torchPhase / torchTargetBodyId / torchSoi / torchStartTick / torchTargetDistance 字段
```

---

## 6. 给后来者的三句话

1. **不要再用“最近接近点捕获”**——深处速度太高，刹不住；边界捕获才对。
2. **不要再用“只沿速度反推”**——会得到近乎径向坠落的轨道；必须二维（消径向 + 设切向）。
3. **任何物理结论先用传播器自检**（`TorchPropagatorSelfCheckTests`）。这一版之前走过的弯路，一半是因为拿错的参数/错的判据当真理反复调参。

---

## English Translation

# Interplanetary Transfer (Torch) — Incomplete, To-Do List

> Status: **Usable but incomplete**, wrapped up 2026-11-19.
> Author: DSH (this session); changes merged into `master` (`15381f3` + merge commit `47ebf61`).
> Purpose: remind future readers (including myself) that pitfalls remain here — **do not treat as finished**.

---

## 1. What Works Now (Verified)

| Stage | Status | Evidence |
|---|---|---|
| Planning (pure core) | ✅ 5 presets valid | 1 g / 2, 3, 5 days; 0.3 g / 5, 8 days |
| Propagator | ✅ Self-checked | Full circular orbit: closure error 1.2e-8, energy drift 0.000% |
| Departure burn | ✅ | `BeginBurn`, frozen direction, actual Δv delivered = commanded |
| Arrival capture | ✅ | 2D solution at SOI boundary; replay verified: bound + apoapsis ≤0.95×SOI + periapsis ≤0.70×SOI |
| Auto-circularize | ✅ | Waits for `r ≤ 0.70×SOI` before circularizing (30% margin), 3-day timeout fallback |
| Save/load | ✅ | 13 `torchPlan` values saved with `Scribe_Values`; resumes flight after loading |
| Distance display | ✅ | PFView cockpit panel: `火炬 <阶段>｜距目标 x.xxe9 m（n.n×SOI）` |

Actual parameters (`NFexp/1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml`):

```
燧阳 GM      2.4369393583e19
Rimata       自转轨道 2.0e10 m、GM 2.0e14、半径 5000 km
赭砂         轨道 1.3333e10 m、GM 2.4e14、半径 5300 km、周期 1959591.794 s、相位 4.596
赭砂 SOI     1.325e8 m（适配器算出的当量半径）
```

---

## 2. Known Unsupported / Rejected Cases

| Case | Symptom | Reason |
|---|---|---|
| **1 g / 1 day** | Planning rejected | Braking takes 15.8% of flight time; two-segment approximation breaks down |
| **1 g / 2 days (old version)** | Old implementation produced 19029e6 m apoapsis and was rejected; new version succeeds | Old version captured at "closest approach", where speed deep in the well was too high to brake |
| Ship not in star frame | `需要先离开当前天体` | Must exit current body's SOI first |
| Target is the star itself | Rejected directly | — |

---

## 3. To-Do (By Priority)

### P0 — Functional Correctness
1. **Insufficient capture accuracy**: target periapsis is `0.5×SOI`, actual achieved is `0.61–0.64×SOI` (finite burn + midpoint approximation).
   Currently masked by widening the circularize threshold to `0.70×SOI`. Should instead: **measure orbital elements once** after the burn completes, and apply a small correction if `r_p` is out of window (event-driven, not per-step planning).
2. **Capture-segment midpoint is still approximate**: `SolveCapture` solves at the boundary with the burn midpoint placed on the boundary; the actual verification point is burnout.
   Suggest explicitly distinguishing "solve point" from "burnout point" and running 2 iterations (departure already does this; arrival does not yet).
3. **Circularize only triggers when "descending to a radius"**: if post-capture periapsis lands in 0.65–0.70×SOI, the circularize radius will be too large;
   high-orbit targets should be explicitly written into the plan (pass target circular orbit radius as a parameter instead of an implicit runtime threshold).

### P1 — Usability
4. **UI is only one line**: no countdown, no "next event in T−xx h", no failure reason display.
5. **Distance refreshes only every 3000 physics seconds**: display jumps; should keep probe frequency unchanged and interpolate display from the last two readings.
6. **Maneuvers invisible in queue**: Plan B executes directly via `BeginBurn`, so there are no nodes in `plannedManeuvers`.
   If players want a "visible plan", draw a custom timeline in PFView (do not stuff nodes back into the queue).

### P2 — Robustness
7. **`torchPhase` stage semantics are scattered in `AdvanceTorchPlan`** (hardcoded 1/2/3/4); should be extracted to an enum with comments.
8. **No failure feedback**: planning failure only logs; players cannot see why. Should surface `reason` to the UI.
9. **`torchTargetDistance` is not serialized** (display only), so after loading a save it has no value until one probe runs — acceptable, but should be commented.
10. **Multi-ship concurrency**: path for "two ships transferring simultaneously" has not been tested (`burnWatch` and `transferProbes` are keyed by `groupId`, so theoretically supported, but unverified).

### P3 — Coverage
11. **Pure-core tests only cover 1 g / 0.3 g**, not 3 g or 10 g; also no "eccentric target orbit" test case.
12. **No end-to-end offline replay** (plan → two burns → capture → circularize), only segmented verification.
13. **Box SOI**: planning uses the inscribed sphere (equivalent radius), while runtime frame switching uses the box check; in box-corner directions they differ by up to ~1.73×.
    Currently covered by "circularize leaves 30% margin" rather than aligning the criteria directly.

---

## 4. Key Implementation Locations

```
Source/PioneerFramework/PhysicsEngine/Trajectory/TorchExecutionCore.cs   纯核：Propagate / SearchBoundary / SolveCapture / TryPlan
Source/PioneerFramework/PhysicsEngine/Trajectory/TorchTransferCore.cs    二维捕获解 TryPlanCaptureVector
Source/PioneerFramework/PhysicsEngine/Step/SpaceGameComp.Interplanetary.cs  TryBeginTorchTransferEventDriven / AdvanceTorchPlan
Source/PioneerFramework/PhysicsEngine/Model/SpaceEntityGroup.cs          torchPlan / torchPhase / torchSoi … + Scribe
Source/PioneerFramework/Presentation/PFView/MainTabWindow_PFView.Cockpit.cs  状态行显示
Source/PioneerFramework.Pure.Tests/Torch*.cs                             复刻台与单元测试
```

Authorization: `Source/PioneerFramework/DesignNotes/后端变更授权-20261118-火炬转移.md` (including 2026-11-19 addendum: evidence / criteria / rollback)

---

## 5. Rollback Method

If torch-related paths break, revert to the queue implementation:

```
git revert 15381f3        # 只回退火炬这一批（不含 Defs 迁移）
或
git checkout 038F7ABA 版本对应的 SpaceGameComp.Interplanetary.cs（队列 + 补烧）
并删除 group.torchPlan / torchPhase / torchTargetBodyId / torchSoi / torchStartTick / torchTargetDistance 字段
```

---

## 6. Three Sentences for Whoever Comes Next

1. **Do not go back to "closest-approach capture"** — speed deep in the gravity well is too high to brake; boundary capture is right.
2. **Do not go back to "retrograde-only burn"** — that yields a nearly radial plunge orbit; it must be 2D (cancel radial + set tangential).
3. **Self-check any physics conclusion with the propagator first** (`TorchPropagatorSelfCheckTests`). Half the detours before this version came from tuning repeatedly against wrong parameters or wrong criteria treated as truth.
