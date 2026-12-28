> [English Translation](#english-translation)

# 交接 2026-10-31：出生/消亡协议定案（后端裁定）

> 来源：用户 2026-10-31「我在后端拥有最高的权限，我改动后端部分不需要和任何人商量」。
> ⇒ 后端（物理步宿主 / 出生协议 / 字段契约）由本线拍板，不再存在"先跟远端作者商量"这一环；需要协调的只剩合并机制（谁解哪个文件），不是设计。
> 前置件：`Handoff-20261030-Issue-Register.md`；合并调查结论见同日对话（远端 6 提交 / 486 文件 / 5 冲突文件 23 块）。

---

## 0. 一句话背景

远端那条线（`origin/master` 9c78adb）**没改我们的算式**（`Base/Orbital` 只有两处注释改名 + 一个 gated 分支），改的是**物理步宿主**：时间基（`PhysicsTimeLine`）、步进宿主（`SpaceGameComp` 拆 partial）、以及"出生对账"（`AnchorGroupBirth` / `PrepareProjectileBirth` / `preparedPhysicsHost`）。

他这套"出生对账"在**规则上是对的**（防步间出生的一帧瞬移与速度双计），但落地有四个缺口，本文按后端裁定收口。

---

## 1. 现状四个缺口（已核，非推测）

| # | 缺口 | 证据 |
|---|---|---|
| G1 | 同一规则两份实现 | `SpaceGameComp.AnchorGroupBirth`（组）与 `CombatManager.PrepareProjectileBirth`（弹丸）：同一 guard、同一 `MarkPhysicsEvent`、同一局部偏移写法 |
| G2 | 策略写在调用点 | `RegisterGroup(` 全仓 20+ 处，只有 `CombatManager` 两处额外调 `AnchorGroupBirth`；漏一次编译器不报 |
| G3 | 未对账的体只挡了渲染 | `GroupIsVisibleAt` / `ProjectileInstance.IsVisibleAt` 的调用点只有 `MainTabWindow_PFView.Scene.cs:406,603`；碰撞/探测/制导/AVM 照读 `groups` |
| G4 | 出生切区间、消亡不切 | `RegisterGroup` 调 `MarkPhysicsEvent()`（`SpaceGameComp.cs:508`），`UnregisterGroup`(:545) / `DestroyGroup`(:651) 都不调 |

---

## 2. 裁定（后端，定案，不再讨论）

**R1 · 一个入口。**
```csharp
internal enum GroupBirthKind { Instantiated, Continuation, Emitted }
public void RegisterGroup(SpaceEntityGroup group, GroupBirthKind kind, SpaceEntityGroup? source = null);
```
**删除单参重载**。20+ 调用点由编译器逼着表态——这是"统一性"最便宜的实现方式。

**R2 · 三个种类，语义只有这三行。**

| kind | 谁 | 状态来源 | 入 `groups` | 上屏 | 对账 |
|---|---|---|---|---|---|
| `Instantiated` | 发射、空间站、调试、AI 遭遇 | 自持（已提交时刻） | 立即 | 立即 | 无 |
| `Continuation` | 抛级、载荷舱释放 | 由 `source` 的已提交态切出 | 立即 | 立即 | 无 |
| `Emitted` | 导弹、弹丸（从运动平台发射） | 母体局部系偏移 + 相对速度 | **对账后** | 对账后 | 有 |

**R3 · `Emitted` 不进 `groups`，进 `pendingBirths`。**
理由：正确性靠构造，不靠"记得在每个消费者里加过滤"。`groups` 永远只含状态已提交的体 ⇒ 碰撞/探测/制导/AVM **一行都不用改**，也不存在"下一处新消费者又漏了"。
代价：存档要跟着改——`pendingBirths` 单独 Scribe，`RestorePhysicsClockAnchor` 从它重算 pending 计数（语义不变，只换容器）。存档格式变化必须带向后兼容读取。

**R4 · 消亡对称。**
`UnregisterGroup` / `DestroyGroup` 同样调 `MarkPhysicsEvent()`；批次内（`IsPhysicsBatchActive`）延后到批次结束，与出生侧同一 guard。
不变量：**任何成员变化（生或死）= 一个提交边界**。

**R5 · 对账有限时。**
最多等 **2 个物理区间**（1× 档 4 s / 8× 档 32 s / 1÷60 档 0.067 s）；超时 → `DestroyGroup` + `PhysicsLogWarning`（带 groupId、birthTick、sourceId）。不允许"永久隐形但仍在物理里"。

**R6 · 抛级与载荷释放是 `Continuation`，明确不套对账。**
子体与母体来自同一份提交态（质量/位置/速度是切分恒等式），没有外部参照要等。给它们套 `Emitted` 会白等一整个区间并制造一帧空窗 ⇒ **禁止**。

**R7 · 字段契约按"是否改变物理状态"分类。**
我们的新字段进 `CelestialShipInputCopy.g.cs` 时二选一：
- 改变物理状态（储能、温度、装药/工质、装甲、部件集、控制核心状态…）⇒ **复制 + 发布**；
- 纯派生/可重建（各类缓存、聚合戳、调试计数）⇒ **显式排除条目 + 一句理由**。
分类由 `CelestialShipFieldCoverageTests` 的失败清单驱动，不靠人肉记。

---

## 3. 判据（可执行，收口时逐条验）

1. **抛级零位移**：分离同一物理步内，子组 `positionSystem` 与"母组按级号切分算出的位姿"**逐位相等**（0 误差），且当帧 `GroupIsVisibleAt == true`。
2. **Emitted 不进视图**：对账前断言 `pendingBirths.Count > 0 && groups.ContainsKey(id) == false`，且 `CollectPartContacts` 的候选计数不含它；对账后位置复原误差 < 1e-6。
3. **拓扑对称**：分离帧与销毁帧各多一个 `PhysicsTimeLine.Epochs` 项；`Commit` 不跨 epoch（复用 `PhysicsTimeLine.Commit` 的既有断言）。
4. **存档往返**：pending 组重载后仍 pending、对账 tick 不变；已提交组不受影响；旧档（无 `pendingBirths` 字段）能正常读。
5. **编译器门**：全仓 `RegisterGroup(` 只剩入口 1 处（+ `pendingBirths` 对账处），单参重载不存在。

---

## 4. 顺序与回退

| 批 | 内容 | 回退 |
|---|---|---|
| A（合并当次） | 只解 5 个文件 23 块冲突，**零语义改动**；`RegisterGroup` 保持远端单参版 | `git merge --abort` / 丢弃合并提交 |
| B（合并后第一件） | R1/R2/R3：kind 枚举 + `pendingBirths` + 删重载 + 20 个调用点表态 | 单提交回退（不动存档格式） |
| C | R4 消亡对称 + R5 超时 + 存档 v+1（R3 的落地） | 单提交回退（需保留旧档读取路径一个版本） |
| D | R7 字段契约补齐（`.g.cs` + 覆盖测试过） | 单提交回退 |

批 B/C/D **各自独立提交**，不夹带物理算式改动；同一提交里同时出现"解冲突"和"改语义"一律打回。

---

## 5. 不做什么

- ❌ 不改 `GroupIsVisibleAt` 去顺手挡碰撞（挡不全，且把渲染语义和物理语义搅在一起）。
- ❌ 不在 `CollectPartContacts` / 传感器里散点加 pending 过滤（必漏；R3 已从根上消掉问题）。
- ❌ 不给抛级/载荷套 `Emitted`。
- ❌ 不在合并批次里顺手改物理算式。
- ❌ 不为了统一而把弹丸那条也立刻并进来——`PrepareProjectileBirth` 留到批 C 之后单独做，先保证组这条。

---

## 6. 本线出生点清单（批 B 要逐点表态）

| 调用点 | 现方法 | kind |
|---|---|---|
| `SpaceGameComp.cs:963` | `TryDeployPayload` | `Continuation` |
| `SpaceGameComp.cs:1076` | `TrySeparateStage` | `Continuation` |
| `SpaceGameComp.cs:1187` | `CreateStation` | `Instantiated` |
| `LaunchService.cs:167` | 发射建组 | `Instantiated` |
| `LaunchTransitService.cs:240` | 转运建组 | `Instantiated` |
| `CombatManager.cs`（导弹/弹丸两处） | 弹群/拦截 | `Emitted` |

本线**没有** `Emitted` 的载荷/抛级用例——这是设计判断，不是遗漏。

---

## 7. 批 B-pre 已落地（2026-10-31，契约批，零行为变化）

**改了什么**

| 文件 | 内容 |
|---|---|
| `Base/Core/GroupBirth.cs`（新） | `GroupBirthKind`（Instantiated / Continuation / Emitted）+ `GroupBirthPolicy` 策略表（纯函数，无 Verse/Unity） |
| `Base/Game/SpaceGameComp.cs` | 新增 `RegisterGroup(group, kind, source = null)` 重载：Debug 期自检后**委托**给原单参版；自检用 `#if DEBUG` ⇒ Release 字节不受影响 |
| `Base/Game/SpaceGameComp.cs` | 三个出生点表态：`TryDeployPayload` / `TrySeparateStage` → `Continuation`（带 parent）；`CreateStation` → `Instantiated` |
| `Launch/LaunchService.cs`、`Launch/LaunchTransitService.cs` | 各一处 → `Instantiated` |
| `PioneerFramework.Pure.Tests` | 链入 `GroupBirth.cs` + 新增 `GroupBirthPolicyTests.cs`（15 条：种类合法性、要不要母体、要不要对账、当帧可否入世界、未知值拒绝） |

**判据（实测）**

- Debug 构建：**0 error / 209 warning**（= 既有基线，无新增告警），9.6 s。
- 纯数学：**881/881 通过**（基线 866 + 本批 15），3.3 s。
- 游戏集成（分离/载荷/推进子集）：**18/18 通过**，5.1 s。
- 确定性：Release 双构建到临时目录 **同字节** `A00D64786290FB45…`（2,377,216 B，较上版 +512 B）。
- 交付件 `1.7/Assemblies/PioneerFrameworkLite.dll` **未被本次构建触碰**（仍 `AC383055…`）⇒ 仓库与游戏目录仍同哈希。

**没做什么（有意）**

- `Emitted` 的对账实现：**必须等合并后的分段时钟**（`PhysicsTimeLine` / `MarkPhysicsEvent`）。在没有那个时钟的树上写对账 = 拿假时钟自证绿灯。
- 单参重载**未删**：编译器门留到批 B（合并后），届时 20+ 调用点一次性表态。
- 其余出生点未标注：`CombatManager.cs:4648/4784` → 待定 `Emitted`；`ConstellationGameComp.cs:512`、`BoardingManager.cs:695`、`EncounterShipFactory.cs:36` 与 11 处 Debug/验收场景 → 待定 `Instantiated`。

---

## English Translation

# Handoff 2026-10-31: Birth/Death Protocol Finalized (Backend Ruling)

> Source: User 2026-10-31: "I hold the highest authority on the backend; my changes to the backend do not need to be negotiated with anyone."
> ⇒ The backend (physics step host / birth protocol / field contract) is decided by this line; there is no longer a "consult the remote author first" step. The only remaining coordination is the merge mechanism (who resolves which file), not design.
> Prerequisite: `Handoff-20261030-Issue-Register.md`; merge investigation conclusions are in the same-day conversation (remote 6 commits / 486 files / 5 conflicting files, 23 hunks).

---

## 0. One-Sentence Background

The remote line (`origin/master` 9c78adb) **did not change our formulas** (`Base/Orbital` has only two comment renames + one gated branch); what it changed is the **physics step host**: the timeline (`PhysicsTimeLine`), the stepping host (`SpaceGameComp` split into partials), and "birth reconciliation" (`AnchorGroupBirth` / `PrepareProjectileBirth` / `preparedPhysicsHost`).

Its "birth reconciliation" is **right in principle** (prevents one-frame teleportation and velocity double-counting for mid-step births), but the implementation has four gaps. This document closes them by backend ruling.

---

## 1. Four Current Gaps (Verified, Not Speculative)

| # | Gap | Evidence |
|---|---|---|
| G1 | Same rule, two implementations | `SpaceGameComp.AnchorGroupBirth` (groups) and `CombatManager.PrepareProjectileBirth` (projectiles): same guard, same `MarkPhysicsEvent`, same local-offset pattern |
| G2 | Policy lives at call sites | `RegisterGroup(` has 20+ call sites across the repo, and only two in `CombatManager` additionally call `AnchorGroupBirth`; missing one produces no compiler error |
| G3 | Unreconciled bodies are only hidden from rendering | `GroupIsVisibleAt` / `ProjectileInstance.IsVisibleAt` are only called at `MainTabWindow_PFView.Scene.cs:406,603`; collision/detection/guidance/AVM still read `groups` |
| G4 | Birth splits an epoch, death does not | `RegisterGroup` calls `MarkPhysicsEvent()` (`SpaceGameComp.cs:508`), while `UnregisterGroup` (:545) / `DestroyGroup` (:651) do not |

---

## 2. Rulings (Backend, Finalized, No Further Debate)

**R1 · One entry point.**
```csharp
internal enum GroupBirthKind { Instantiated, Continuation, Emitted }
public void RegisterGroup(SpaceEntityGroup group, GroupBirthKind kind, SpaceEntityGroup? source = null);
```
**Delete the single-parameter overload.** The 20+ call sites are forced by the compiler to declare their intent — the cheapest possible enforcement of consistency.

**R2 · Three kinds, semantics in just these three rows.**

| kind | Who | State source | Enters `groups` | Visible | Reconciled |
|---|---|---|---|---|---|
| `Instantiated` | Launch, station, debug, AI encounter | Self-owned (committed instant) | Immediately | Immediately | No |
| `Continuation` | Stage separation, payload release | Split from `source`'s committed state | Immediately | Immediately | No |
| `Emitted` | Missiles, projectiles (fired from moving platform) | Parent local-frame offset + relative velocity | **After reconciliation** | After reconciliation | Yes |

**R3 · `Emitted` does not enter `groups`; it enters `pendingBirths`.**
Rationale: correctness by construction, not by "remembering to add a filter in every consumer." `groups` only ever contains bodies whose state is committed ⇒ collision/detection/guidance/AVM **need zero line changes**, and there is no risk of "the next new consumer forgetting again."
Cost: saves must follow — `pendingBirths` is Scribed separately, and `RestorePhysicsClockAnchor` recomputes the pending count from it (same semantics, just a different container). Save format changes must retain backward-compatible reading.

**R4 · Death symmetry.**
`UnregisterGroup` / `DestroyGroup` also call `MarkPhysicsEvent()`; inside a batch (`IsPhysicsBatchActive`), defer until batch end, using the same guard as birth.
Invariant: **any membership change (birth or death) = one commit boundary.**

**R5 · Reconciliation is time-bounded.**
Wait at most **2 physics intervals** (4 s at 1× / 32 s at 8× / 0.067 s at 1÷60); on timeout → `DestroyGroup` + `PhysicsLogWarning` (with groupId, birthTick, sourceId). "Permanently invisible yet still in physics" is forbidden.

**R6 · Stage separation and payload release are `Continuation` and are explicitly exempt from reconciliation.**
Child and parent come from the same committed state (mass/position/velocity are split identities), with no external reference to wait for. Applying `Emitted` to them would waste a full interval and create a one-frame gap ⇒ **forbidden**.

**R7 · Field contract classified by "whether it changes physics state."**
When our new fields enter `CelestialShipInputCopy.g.cs`, choose one of two:
- Changes physics state (energy storage, temperature, propellant/ammo, armor, part set, control core state…) ⇒ **copy + publish**;
- Purely derived/rebuildable (caches, aggregate stamps, debug counters) ⇒ **explicit exclusion entry + one-sentence reason**.
Classification is driven by `CelestialShipFieldCoverageTests`'s failure list, not manual memory.

---

## 3. Acceptance Criteria (Executable, Verified Item by Item at Closeout)

1. **Zero displacement on stage separation**: within the same physics step as separation, the child group's `positionSystem` is **bitwise equal** (0 error) to the pose computed by splitting the parent group by stage ID, and `GroupIsVisibleAt == true` on that frame.
2. **`Emitted` never enters the view**: before reconciliation, assert `pendingBirths.Count > 0 && groups.ContainsKey(id) == false`, and that `CollectPartContacts`'s candidate count excludes it; after reconciliation, position recovery error < 1e-6.
3. **Topology symmetry**: separation frame and destruction frame each add one `PhysicsTimeLine.Epochs` entry; `Commit` never crosses an epoch (reuse the existing assertion in `PhysicsTimeLine.Commit`).
4. **Save round-trip**: a pending group remains pending after reload with the same reconciliation tick; committed groups are unaffected; old saves (without `pendingBirths` field) load cleanly.
5. **Compiler gate**: across the whole repo, `RegisterGroup(` has only 1 entry point (+ the `pendingBirths` reconciliation site), and the single-parameter overload does not exist.

---

## 4. Sequence and Rollback

| Batch | Contents | Rollback |
|---|---|---|
| A (merge itself) | Only resolve 5 files / 23 conflict hunks, **zero semantic changes**; keep `RegisterGroup` at the remote single-parameter signature | `git merge --abort` / discard merge commit |
| B (first thing post-merge) | R1/R2/R3: kind enum + `pendingBirths` + delete overload + annotate 20 call sites | Single-commit revert (no save format change) |
| C | R4 death symmetry + R5 timeout + save v+1 (landing R3) | Single-commit revert (keep old-save read path for one version) |
| D | R7 field contract completion (`.g.cs` + coverage tests green) | Single-commit revert |

Batches B/C/D are **each separate commits**, never bundling physics formula changes; any commit that mixes "conflict resolution" and "semantic change" is rejected.

---

## 5. Non-Goals

- ❌ Do not modify `GroupIsVisibleAt` to also block collision (incomplete coverage, and mixes rendering semantics with physics semantics).
- ❌ Do not scatter pending filters into `CollectPartContacts` / sensors (guaranteed to miss sites; R3 eliminates the problem at the root).
- ❌ Do not apply `Emitted` to stage separation / payload release.
- ❌ Do not tweak physics formulas during the merge batch.
- ❌ Do not force projectile birth into the same batch just for uniformity — leave `PrepareProjectileBirth` for after Batch C; finish groups first.

---

## 6. This Line's Birth-Site Inventory (To Be Annotated in Batch B)

| Call site | Current method | kind |
|---|---|---|
| `SpaceGameComp.cs:963` | `TryDeployPayload` | `Continuation` |
| `SpaceGameComp.cs:1076` | `TrySeparateStage` | `Continuation` |
| `SpaceGameComp.cs:1187` | `CreateStation` | `Instantiated` |
| `LaunchService.cs:167` | Launch group creation | `Instantiated` |
| `LaunchTransitService.cs:240` | Transit group creation | `Instantiated` |
| `CombatManager.cs` (missile/projectile, 2 sites) | Salvo/intercept | `Emitted` |

This line has **no** `Emitted` payload/stage-separation cases — that is a design judgment, not an omission.

---

## 7. Batch B-pre Landed (2026-10-31, Contract Batch, Zero Behavior Change)

**What changed**

| File | Contents |
|---|---|
| `Base/Core/GroupBirth.cs` (new) | `GroupBirthKind` (Instantiated / Continuation / Emitted) + `GroupBirthPolicy` policy table (pure functions, no Verse/Unity) |
| `Base/Game/SpaceGameComp.cs` | Added `RegisterGroup(group, kind, source = null)` overload: after Debug self-check, **delegates** to the original single-parameter overload; self-check uses `#if DEBUG` ⇒ Release bytes unaffected |
| `Base/Game/SpaceGameComp.cs` | Three birth sites annotated: `TryDeployPayload` / `TrySeparateStage` → `Continuation` (with parent); `CreateStation` → `Instantiated` |
| `Launch/LaunchService.cs`, `Launch/LaunchTransitService.cs` | One site each → `Instantiated` |
| `PioneerFramework.Pure.Tests` | Linked `GroupBirth.cs` + added `GroupBirthPolicyTests.cs` (15 tests: kind validity, whether parent is required, whether reconciliation is required, whether same-frame world entry is allowed, rejection of unknown values) |

**Verification (measured)**

- Debug build: **0 error / 209 warning** (= existing baseline, no new warnings), 9.6 s.
- Pure math: **881/881 passed** (baseline 866 + 15 in this batch), 3.3 s.
- Game integration (separation/payload/propulsion subset): **18/18 passed**, 5.1 s.
- Determinism: Release double build to temp directory **byte-identical** `A00D64786290FB45…` (2,377,216 B, +512 B vs previous).
- Artifact `1.7/Assemblies/PioneerFrameworkLite.dll` was **not touched by this build** (still `AC383055…`) ⇒ repo and game directory still share the same hash.

**What was NOT done (intentionally)**

- `Emitted` reconciliation implementation: **must wait for the post-merge segmented clock** (`PhysicsTimeLine` / `MarkPhysicsEvent`). Writing reconciliation on a tree without that clock = self-certifying green against a fake clock.
- Single-parameter overload **not deleted**: the compiler gate is deferred to Batch B (post-merge), where all 20+ call sites will be annotated in one pass.
- Remaining birth sites unannotated: `CombatManager.cs:4648/4784` → pending `Emitted`; `ConstellationGameComp.cs:512`, `BoardingManager.cs:695`, `EncounterShipFactory.cs:36`, and 11 Debug/acceptance scenes → pending `Instantiated`.
