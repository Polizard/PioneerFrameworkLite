> [English Translation](#english-translation)

# 【RUSH】性能优化计划（2026-11-02 18:57）

> 状态：**当前后端/物理性能线**。上一份 `MultiPart-Optimization-Plan-20261018.md` 只覆盖多 part；
> 两份的 P0/P1 编号**不通用**，引用时必须带文件名。
> 现场：交付件 **`5AB14E34DE73C87A…`（3,223,040 B）**，仓库 = 游戏目录，已部署 2026-11-02 13:15。
> 口径：Release；同轮交错 A/B；每项带判据 + 回退；一项收口才进下一项。
> 交接现场 = `../Source/PioneerFramework/DesignNotes/Handoff-20261101-Class-Reorg-InProgress.md` §11–§14。

---

## 0. 这轮已完成（2026-10-31 ～ 11-02）

| 项 | 结果 | 证据 |
|---|---|---|
| **P0-2** `PhysicsTimeLine.EpochIndex` | **判过不加缓存**：epoch 只有 2–3 项，当前 tick 从末项直接命中 | 教训 `L46bhe1k7`；交接 §11 |
| **P0-3** `GameComponentRef<SpaceGameComp>` | 7 处 `GetCached()` + `AdvancePhysics` 首行预热，避开并行区首次实查告警 | 教训 `L46bhnwb2`；交接 §11 |
| **P1-1** `PF_DIAG` Message 级切除 | Debug 开、Release 关；`ReleaseDiag` 优化版诊断构建 + 防覆盖守卫；体积 −27,136 B | 交接 §12；`PioneerFramework.csproj` 的 `EnableDiagnostics`/`GuardDiagnosticRelease` |
| **2PC P1-2** 只读零件共享 | copy 147.36→73.31 µs/步（−50%） | **已被 B 取代**；交接 §13 |
| **B 解耦**（2026-11-02） | 船退出天体事务；天体先提交、船在已提交区间跑；**copy/commit = 0**；台架状态哈希 `CF9EF37B…` 与 pre-B 逐位同 | 交接 §14；`2PC复制替代-架构对比-20261102.md` §10；`_backups/20261102-1305…/b-final-probe.log` |
| **B 判据** | 1533/1533 · `test-all` 12/12 · 变异 34/34 · 确定性 `5AB14E34…` · 已部署 | 交接 §14.2；`test-all-final.log`/`mutation-final.log` |
| 早前：`RendezvousCore.PlanRecovery` | 1.46×、分配 −98.6%、逐位哈希同 | 交接 §10（2026-11-01） |
| 多 part P0-1/P0-2（旧编号） | 2026-10-18 已落地 | `MultiPart-Optimization-Plan-20261018.md` |

**结论**：copy 问题已从架构上关闭；不要再为 2PC 字段/容器/零件共享立项。

---

## 1. 待办（按优先级）

### P1-1b 日志第二刀（open）

- 目标：物理目录里直接 `Log.Message` 的调用点（上次统计 **114 处，待复核**）+
  `PerfProbe.StepClockMaybeAutoLog`。
- 做法：能进 `PF_DIAG` 的进；验收/玩家可见的走 `PhysicsMessage`；`PerfProbe` 自动日志改成
  `[Conditional("PF_DIAG")]` 或显式开关，不改变诊断构建的可观测性。
- 判据：Release 无日志；Debug/`ReleaseDiag` 日志齐全；`test-all` 12/12；确定性同字节；
  每步 0 新分配。
- 风险：验收脚本/用户依赖某些 Log 行；先列清单再改。

### P1-3 `cachedJamStrength` 累加 bug（open，**待 EW 裁定**）

- 上次登记：`cachedJamStrength` 跨步只加不减/累积口径不对（1 行 + 回归测试）。
- 判据：先写一个能复现累加的场景测试，再改；EW 规则（是否应衰减/重置）先定，不能凭感觉。
- 这是正确性问题，优先级高于继续抠性能。

### P2-1 出生协议 B/C（**已裁定，未施工**）

- `Emitted` → `pendingBirths`、单入口、死亡对称、超时、存档 v+1。
- 判据：出生/死亡回归、存档/读档 v+1、确定性、`test-all`。
- 属于功能线，不是纯性能；排期时单独开。

### P2-2 B 的残项（open）

- `celestialShipStepFaulted` 不落盘：读档后清零，可能从半更新状态继续（fault 是 bug 路径，已登记）。
- `PublicationConflict` 仍 Abort 天体区间（船未跑，无回滚需求）；若要彻底边界化，再做命令排队。
- **游戏内冒烟 / 一键验收**：动态天体创建/注销、燃烧、操舵、悬浮、存档/读档。

### P2-3 多 part 接触 / 256 基线（旧计划负责）

- 仍归 `MultiPart-Optimization-Plan-20261018.md` 的 P0-1/P0-2/P1-1/P1-2；本文不重编号。
- 待测：游戏内 256 飞行/碰撞/PFView 基线；复杂碰撞 32/32；命中/PFView 按读数决定。

### C 状态块/SoA（deferred）

- 只有 copy/2PC 重新出现才值得做；当前 copy=0，优先级低于上面所有项。

---

## 2. 验收口径

- 每项：同轮交错 Release A/B（不是两次不同时刻）；目标指标 + 回归 + 是否回退。
- 数值：物理状态逐位或既定容差；缓存路径必须有影子校验。
- 质量：0 新 ERROR；warning 不增加；每步分配不增加。
- 收口：`test-all` 12/12、变异、确定性双构建、部署；报哈希与体积。

## 3. 回退

- 当前：`5AB14E34…`（B 解耦 + 死代码清理）。
- pre-B：`AB44494C…`；回退件 = `_backups/20261102-1250-pre-b-decouple-AB44494C/`、
  `_backups/20261102-1305-pre-b-deadcode-cleanup/PRE_STATE.md`。
- 各项独立回退；不要拿新补丁盖旧补丁。

## 4. 下一刀顺序

1. **游戏内冒烟 / 一键验收**（B 解耦，先确认没有行为回归）；
2. **P1-1b 日志第二刀**（Release 体积/日志 I/O，低风险）；
3. **P1-3 `cachedJamStrength`**（EW 裁定后修正确性）；
4. **P2-1 出生协议 B/C**；
5. **P2-3 多 part 256 基线/接触**（旧计划）。

---

## English Translation

# [RUSH] Performance Optimization Plan (2026-11-02 18:57)

> Status: **Current backend/physics performance line**. The previous `MultiPart-Optimization-Plan-20261018.md` covers only multi-part;
> the P0/P1 numbering of the two files is **not interchangeable** — always include the filename when citing.
> Live state: delivery artifact **`5AB14E34DE73C87A…` (3,223,040 B)**, repo = game directory, deployed 2026-11-02 13:15.
> Standard: Release; same-round interleaved A/B; every item carries criteria + rollback; close one item before starting the next.
> Handoff state = `../Source/PioneerFramework/DesignNotes/Handoff-20261101-Class-Reorg-InProgress.md` §11–§14.

---

## 0. Completed This Round (2026-10-31 ~ 11-02)

| Item | Result | Evidence |
|---|---|---|
| **P0-2** `PhysicsTimeLine.EpochIndex` | **Evaluated, no cache added**: epoch has only 2–3 entries; current tick hits immediately from the last entry | Lesson `L46bhe1k7`; handoff §11 |
| **P0-3** `GameComponentRef<SpaceGameComp>` | 7 `GetCached()` call sites + warmup on first line of `AdvancePhysics`, avoiding first-lookup warning inside parallel region | Lesson `L46bhnwb2`; handoff §11 |
| **P1-1** `PF_DIAG` Message-level stripping | On in Debug, off in Release; `ReleaseDiag` optimized diagnostic build + anti-overwrite guard; size −27,136 B | Handoff §12; `EnableDiagnostics`/`GuardDiagnosticRelease` in `PioneerFramework.csproj` |
| **2PC P1-2** read-only part sharing | copy 147.36→73.31 µs/step (−50%) | **Superseded by B**; handoff §13 |
| **B decoupling** (2026-11-02) | Ships exited celestial transaction; celestials commit first, ships run in committed interval; **copy/commit = 0**; bench state hash `CF9EF37B…` bit-identical to pre-B | Handoff §14; `2PC复制替代-架构对比-20261102.md` §10; `_backups/20261102-1305…/b-final-probe.log` |
| **B criteria** | 1533/1533 · `test-all` 12/12 · mutation 34/34 · deterministic `5AB14E34…` · deployed | Handoff §14.2; `test-all-final.log`/`mutation-final.log` |
| Earlier: `RendezvousCore.PlanRecovery` | 1.46×, allocations −98.6%, bit-identical hash | Handoff §10 (2026-11-01) |
| Multi-part P0-1/P0-2 (old numbering) | Landed 2026-10-18 | `MultiPart-Optimization-Plan-20261018.md` |

**Conclusion**: the copy problem is architecturally closed; do not open new items for 2PC fields / containers / part sharing.

---

## 1. Backlog (by Priority)

### P1-1b Logging Second Cut (open)

- Target: direct `Log.Message` call sites in the physics directory (last counted **114 sites, pending re-verification**) + `PerfProbe.StepClockMaybeAutoLog`.
- Approach: move what can go into `PF_DIAG` there; route acceptance/player-visible lines through `PhysicsMessage`; make `PerfProbe` auto-logging `[Conditional("PF_DIAG")]` or explicitly gated without reducing diagnostic-build observability.
- Criteria: Release produces no logs; Debug/`ReleaseDiag` keep full logs; `test-all` 12/12; deterministic byte-for-byte; 0 new allocations per step.
- Risk: acceptance scripts or users may depend on certain Log lines; list them all before editing.

### P1-3 `cachedJamStrength` Accumulation Bug (open, **pending EW adjudication**)

- Previously logged: `cachedJamStrength` only increases / accumulates incorrectly across steps (1 line + regression test).
- Criteria: write a scenario test reproducing accumulation first, then fix; EW rule (decay vs reset) must be decided first — do not guess.
- This is a correctness bug, higher priority than squeezing further performance.

### P2-1 Birth Protocol B/C (**adjudicated, not implemented**)

- `Emitted` → `pendingBirths`, single entry, death symmetry, timeout, save v+1.
- Criteria: birth/death regressions, save/load v+1, determinism, `test-all`.
- Functional track, not pure performance; schedule separately.

### P2-2 B Residuals (open)

- `celestialShipStepFaulted` is not persisted: clears on load, possibly resuming from a half-updated state (fault is a bug path, already logged).
- `PublicationConflict` still aborts the celestial interval (ships haven't run, so no rollback needed); if full boundary-isolation is wanted later, add command queuing.
- **In-game smoke / one-click acceptance**: dynamic celestial creation/removal, burns, helm, hover, save/load.

### P2-3 Multi-Part Contact / 256 Baseline (Owned by Old Plan)

- Still belongs to `MultiPart-Optimization-Plan-20261018.md` P0-1/P0-2/P1-1/P1-2; not renumbered here.
- Pending: in-game 256 flight / collision / PFView baseline; complex collision 32/32; hit/PFView decided by readings.

### C State Block / SoA (deferred)

- Worth doing only if copy/2PC returns; currently copy = 0, lower priority than everything above.

---

## 2. Acceptance Criteria

- Per item: same-round interleaved Release A/B (not two different timestamps); target metric + regressions + whether rolled back.
- Numerics: physics state bit-identical or within established tolerances; cached paths must carry shadow verification.
- Quality: 0 new ERRORs; warning count does not increase; per-step allocations do not increase.
- Closeout: `test-all` 12/12, mutation, deterministic dual-build, deployment; report hash and size.

## 3. Rollback

- Current: `5AB14E34…` (B decoupling + dead-code cleanup).
- pre-B: `AB44494C…`; rollback artifacts = `_backups/20261102-1250-pre-b-decouple-AB44494C/`, `_backups/20261102-1305-pre-b-deadcode-cleanup/PRE_STATE.md`.
- Each item rolls back independently; do not stack new patches over old patches.

## 4. Next-Cut Order

1. **In-game smoke / one-click acceptance** (B decoupling; confirm no behavior regressions first);
2. **P1-1b logging second cut** (Release size / log I/O, low risk);
3. **P1-3 `cachedJamStrength`** (fix correctness after EW adjudication);
4. **P2-1 birth protocol B/C**;
5. **P2-3 multi-part 256 baseline / contact** (old plan).
