> [English Translation](#english-translation)

# 性能待办：主线程"停顿型"尖峰（日志 IO 头号嫌疑）· 2026-10-01

> **状态：已登记、未处理。**（用户 2026-10-01："放下这个问题，写一个 MD，等以后处理"）
> **不放仓库**（与本目录其它待办/计划稿同待遇）；交接里只有一行指针。
> 现场细节（三轮仪器的过程读数）在 `Source/PioneerFramework/DesignNotes/Handoff-20261001-Batch6-7-Done-Terminal-Rendezvous.md` §3.C 末节。

---

## 0. 一句话

物理步的偶发尖峰里，**"等"（线程被挡）占 2–4 ms/次**，位置**全都落在"我们正在打日志"的主线程路径上**
（燃烧诊断 / 终端律"修正烧起步" / 阶梯）；那条 **108 ms** 最可能是同一机制的最坏一次。
**算法层面无账可查**（那些步的本线程 CPU 只涨了 0.4 ms）。

---

## 1. 现象（读数）

- 尖峰族：`[步耗时·尖峰]` 上 **5–7 ms**，另有一次 **108 ms**（2026-10-01 白天那轮）；稳态 **34–58 µs/步**。
- 第三轮仪器把每条尖峰分成两类（`本步CPU` vs `墙钟−CPU`）：

| 类型 | 样本 | 本步墙钟 | 本线程 CPU | 判读 |
|---|---|---|---|---|
| **等** | t=7334（引导） | 4688 µs | 411 µs | 等 ≈4.2 ms ——那一步正是"终端律修正烧起步" |
| **等** | t=12736（引导） | 2850 µs | 408 µs | 等 ≈2.4 ms（同上） |
| **等** | t=7826（块①诊断日志） | 3916 µs | 455 µs | 等 ≈3.4 ms ——那一步打了 3–4 行 `[燃烧·诊断]` |
| 算 | t=2548（块①诊断日志） | 3739 µs | 3798 µs | 真算：`BurnArc.TryPredictPartial` 前向预测（燃烧诊断里跑的） |
| 算 | t=1960 / t=2538（块④机动） | 2261 / 2978 µs | 2289 / 3035 µs | 真算：机动块 |
| 算 | t=412（部署那步） | 21376 µs | 21767 µs | 一次性铺场（组物理 8.6 + 引导 9.5 + 探针 2.8，全 CPU） |

- 更早两轮（未分"算/等"时）的旁证：**5–7 ms 的尖峰 6/6 都出现在"有组在燃烧"的时段**，
  且 **apply 细分把它们全部指认到块①（燃烧/工质）**；108 ms 那次在"主循环应用"段内（当轮未细分到块）。

## 2. 已排除

- **GC**：相关步的 `GC 本步=0/0/0`（三代都没触发）。
- **等自家并行工作线程**：三条"等"走的都是**单线程路径**（终端律计算、燃烧诊断）——没有派发并行体。
  ⚠ 口径提醒：**并行阶段**（组物理、阶梯并行搜索）天然表现为"低 CPU + 高墙钟"，**与"停顿"不同源**
  —— 本仪器的 CPU 栏只测**主线程**，读的时候别把两者混了。
- **算法慢**：CPU 没涨，没有计算量可优化。

## 3. 头号假设 + 尚未排除的

- **头号假设**：`Verse.Log.Message` → **同步写 `Player.log`** 的偶发 I/O 停顿
  （磁盘忙 / Windows Defender 实时扫描 / 缓冲刷新）。I/O 延迟是**重尾分布**——
  这正好解释"平时 ~20 µs、偶尔 2–4 ms、极偶尔 100 ms"的形状。
  **证据**：三条"等"与"我们在打日志"的位置一一对应（终端律烧起步那一行、燃烧诊断那 3–4 行）。
  **未证实**：还没有直接测到"某一次 Log.Message 花了 N ms"（见 §5.2 的仪器）。
- **未排除**：页错误（工作集被换出后读回）、别的进程占盘、时间片被别的线程抢走。

## 4. 问题的本质：现在"看见"和"代价"是绑在一起的

- **免费的观测**（内存累加，纳秒级）——已经在用：
  `[步耗时]` **窗口行**（每 300 步一行）· **尖峰行**（只在 >2 ms 时打、事件驱动）· **普查计数**（>2ms 步数/合计）。
  ⇒ "能力有没有变化 / 哪一步出事 / 一个窗口里出过几次"这三问**都不贵**。
- **贵的那一半**：**逐屏诊断流**（每行 = 主线程一次同步写盘）：
  `[燃烧·诊断]` / `[燃烧·对账]` / `[燃烧·头步]`（上一轮 3,700+ 行；这一轮 950 行）· `[终端律]`（每 10 s 一行）·
  已挂开关的 `[预对准·诊断]`（不挂之前 4,570 行 = 日志 38%）。
- 日志构成实测：上一轮 11,903 行里诊断类 **≈87%**；这一轮（`[预对准·诊断]` 关掉后）2,905 行里燃烧两族 **33%**。

## 5. 待办（按性价比排序，**都未做**）

1. **给诊断族挂开关**：`[燃烧·诊断]` / `[燃烧·对账]` / `[燃烧·头步]` 挂到既有的 `DebugDetailedThrust` 家族
   （照 `[预对准·诊断]` 挂 `DebugDetailedSteering` 的先例，一行的事）⇒ 常态不打 = 不付 I/O；查燃烧账时打开。
2. **尖峰行加"本步日志行数 / 写盘耗时"**：包裹层**只在内存累加**（~50 ns/行，可忽略），**只在尖峰时印**
   ⇒ **平时零成本、出事正好有账**——这一刀直接破掉"想看见就得付钱"的两难，也是 §3 头号假设的**直接判据**。
3. **（可选、较大）内存环缓冲 + 按需 dump**：逐屏诊断攒在内存里（最近 N 千行），按键导出 / 窗口末 / 退出时落盘
   ⇒ 逐屏细节一行不少，而主线程几乎零 I/O。
4. **（仅当 1+2 之后仍要追）换页/内核时间读数**：`GetThreadTimes` 的**内核**部分（1 ms 粒度即可）+
   `PageFaultCount` 增量，用来分开"I/O 停顿"与"换页停顿"。

## 6. 下次接手怎么验证

- 跑一次**"地球·低推力"**场景（108 ms 出现过的那条），看 `[步耗时·尖峰]` 的 **`本步CPU` vs `墙钟−CPU`**；
- 做完 §5.1（挂开关）后：同一场景**开/关诊断各跑一遍**，比 apply / 引导尖峰的胖瘦 ⇒ 定"是不是日志"；
- 做完 §5.2 后：尖峰行会直接给出"这步日志 **N 行 / X ms**" ⇒ 一次坐实。
- ⚠ 纪律：**每轮至多一次运行请求**；读数先看口径（`本步CPU` 只测主线程；并行阶段不适用）。

## 7. 当前现场（2026-10-01 晚）

- 交付件 **`CBB3D70A71729FCB6DD0887880968088A08DCD3AAB7951E02DFD9E8D9212CC7C`**（第三轮仪器：
  本步 CPU 换 `QueryThreadCycleTime` + 头部圈时 + apply 块①三刀），**已部署**；闸门 11/11（539 警告 = 基线）。
- 复查点：`_backups/20261001-1410-instrument-round3-cycle-cpu-CBB3D70A71729FCB/`。
- **未提交**：`Base/Debug/PerfProbe.cs` / `Base/Game/SpaceGameComp.cs` 的仪器改动 + 重建的交付件 + 交接更新
  （等用户一句话；设计稿/本文件按约定不入库）。

---

## English Translation

# Performance Todo: Main-Thread "Stall-Type" Spikes (Log I/O Prime Suspect) · 2026-10-01

> **Status: Registered, unhandled.** (User 2026-10-01: "Put this problem aside, write an MD, and handle it later")
> **Not tracked in repository** (same treatment as other todo/plan drafts in this directory); only a one-line pointer in the handoff.
> On-site details (intermediate readings from the three rounds of instrumentation) are in `Source/PioneerFramework/DesignNotes/Handoff-20261001-Batch6-7-Done-Terminal-Rendezvous.md` §3.C final section.

---

## 0. One-Liner

In occasional physics-step spikes, **"waiting" (thread blocked) accounts for 2–4 ms per occurrence**, and the locations **all fall on main-thread paths where we are logging** (burn diagnostics / terminal law "correction burn start" / ladder); that **108 ms** spike is most likely the worst-case instance of the same mechanism.
**There is nothing to investigate on the algorithm side** (the thread CPU time of those steps only rose by 0.4 ms).

---

## 1. Symptoms (Readings)

- Spike family: `[步耗时·尖峰]` hits **5–7 ms**, plus one **108 ms** spike (daytime run on 2026-10-01); steady state is **34–58 µs/step**.
- The third round of instrumentation splits each spike into two categories (`本步CPU` vs `墙钟−CPU`):

| Type | Sample | Step Wall-Clock | Thread CPU | Interpretation |
|---|---|---|---|---|
| **Wait** | t=7334 (guidance) | 4688 µs | 411 µs | Wait ≈ 4.2 ms — that exact step was "terminal law correction burn start" |
| **Wait** | t=12736 (guidance) | 2850 µs | 408 µs | Wait ≈ 2.4 ms (same as above) |
| **Wait** | t=7826 (block ① diagnostic log) | 3916 µs | 455 µs | Wait ≈ 3.4 ms — that step logged 3–4 lines of `[燃烧·诊断]` |
| Compute | t=2548 (block ① diagnostic log) | 3739 µs | 3798 µs | Real compute: `BurnArc.TryPredictPartial` forward prediction (run inside burn diagnostics) |
| Compute | t=1960 / t=2538 (block ④ maneuver) | 2261 / 2978 µs | 2289 / 3035 µs | Real compute: maneuver block |
| Compute | t=412 (deployment step) | 21376 µs | 21767 µs | One-time setup (group physics 8.6 + guidance 9.5 + probe 2.8, all CPU) |

- Circumstantial evidence from the earlier two rounds (before splitting "compute/wait"): **6/6 of the 5–7 ms spikes occurred during periods when "some group was burning"**, and the **apply breakdown attributed all of them to block ① (burn/propellant)**; the 108 ms one occurred inside the "main loop apply" segment (not broken down to blocks in that round).

## 2. Already Ruled Out

- **GC**: `GC 本步=0/0/0` for the relevant steps (none of the three generations triggered).
- **Waiting on our own parallel worker threads**: all three "waits" take **single-threaded paths** (terminal law computation, burn diagnostics) — no parallel work was dispatched.
  ⚠ Metric caveat: **parallel phases** (group physics, parallel ladder search) naturally show "low CPU + high wall-clock", which is **different in origin from "stalls"** — this instrument's CPU column only measures the **main thread**, so do not conflate the two when reading.
- **Slow algorithm**: CPU did not rise; there is no compute volume to optimize.

## 3. Prime Hypothesis + Not Yet Ruled Out

- **Prime hypothesis**: occasional I/O stalls from `Verse.Log.Message` → **synchronous write to `Player.log`** (busy disk / Windows Defender real-time scanning / buffer flush). I/O latency is **heavy-tailed** — which cleanly explains the shape "usually ~20 µs, occasionally 2–4 ms, very rarely 100 ms".
  **Evidence**: the three "waits" correspond one-to-one with where we are logging (the terminal law burn-start line, the 3–4 burn diagnostic lines).
  **Unproven**: we have not yet directly measured "a specific `Log.Message` call took N ms" (see the instrument in §5.2).
- **Not yet ruled out**: page faults (working set paged out and read back), another process saturating the disk, time slice preempted by another thread.

## 4. Nature of the Problem: "Seeing" and "Cost" Are Currently Coupled

- **Free observations** (in-memory accumulation, nanosecond-level) — already in use:
  `[步耗时]` **window line** (one line every 300 steps) · **spike line** (only logged when >2 ms, event-driven) · **census counts** (>2 ms step count / total).
  ⇒ All three questions — "did capability change / which step had trouble / how many times did it happen in a window" — **are cheap**.
- **The expensive half**: **screen-by-screen diagnostic streams** (each line = one synchronous disk write on the main thread):
  `[燃烧·诊断]` / `[燃烧·对账]` / `[燃烧·头步]` (3,700+ lines in the previous round; 950 lines in this round) · `[终端律]` (one line every 10 s) ·
  already-gated `[预对准·诊断]` (4,570 lines = 38% of log before gating).
- Measured log composition: in the previous round's 11,903 lines, diagnostics were **≈87%**; in this round (after turning off `[预对准·诊断]`), the two burn families were **33%** of 2,905 lines.

## 5. Todo List (Ordered by ROI, **None Done Yet**)

1. **Gate the diagnostic families**: gate `[燃烧·诊断]` / `[燃烧·对账]` / `[燃烧·头步]` behind the existing `DebugDetailedThrust` family (following the precedent of gating `[预对准·诊断]` behind `DebugDetailedSteering`, a one-line change) ⇒ not logged in normal mode = no I/O paid; turn on when checking burn accounting.
2. **Add "log line count / write duration for this step" to the spike line**: the wrapper **only accumulates in memory** (~50 ns/line, negligible) and **only prints on spikes** ⇒ **zero cost normally, exact accounting when something goes wrong** — this directly breaks the "pay to see" dilemma and is the **direct criterion** for the §3 prime hypothesis.
3. **(Optional, larger) In-memory ring buffer + on-demand dump**: buffer screen-by-screen diagnostics in memory (last N thousand lines), flush to disk on hotkey export / end of window / exit ⇒ zero lines lost of detail, while the main thread does almost zero I/O.
4. **(Only if still chasing after 1+2) Page-fault / kernel-time readings**: the **kernel** component of `GetThreadTimes` (1 ms granularity is enough) + `PageFaultCount` delta, to separate "I/O stall" from "page-fault stall".

## 6. How to Verify Next Time You Pick This Up

- Run the **"Earth · low thrust"** scenario once (the one where 108 ms appeared) and inspect **`本步CPU` vs `墙钟−CPU`** on `[步耗时·尖峰]`;
- After §5.1 (gating): run the same scenario **once with diagnostics on and once with diagnostics off**, compare the fatness of apply / guidance spikes ⇒ determine "is it logging";
- After §5.2: the spike line will directly report "this step logged **N lines / X ms**" ⇒ nails it in one shot.
- ⚠ Discipline: **at most one run request per round**; check metric definitions first when reading (`本步CPU` only measures the main thread; not applicable to parallel phases).

## 7. Current State (Evening of 2026-10-01)

- Deliverable **`CBB3D70A71729FCB6DD0887880968088A08DCD3AAB7951E02DFD9E8D9212CC7C`** (third round of instrumentation: step CPU switched to `QueryThreadCycleTime` + header timing + three cuts inside apply block ①), **deployed**; gate 11/11 (539 warnings = baseline).
- Checkpoint: `_backups/20261001-1410-instrument-round3-cycle-cpu-CBB3D70A71729FCB/`.
- **Uncommitted**: instrumentation edits in `Base/Debug/PerfProbe.cs` / `Base/Game/SpaceGameComp.cs` + rebuilt deliverable + handoff update (waiting on a word from the user; design drafts / this file are untracked by convention).
