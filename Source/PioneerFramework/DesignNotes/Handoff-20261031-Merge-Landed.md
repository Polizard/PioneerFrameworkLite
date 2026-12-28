> [English Translation](#english-translation)

# 交接 2026-10-31：origin/master 合并落地（雷霆天体 / 恒星视图 / PFView 编队）

> 前置件：`Handoff-20261031-Birth-Protocol-Finalized.md`（同日，出生协议契约批）。
> 用户授权：「你看着怎么合并最好就怎么做」。

## 1. 提交链

```
8941b63  merge: 合并 origin/master（9c78adb）到十三批基线   ← 本次结果
  ├ 3b09f6a  wip: 十三批 + 出生契约批（合并前快照）
  └ 9c78adb  origin/master（6 提交，YiFeng-Coder）
```

- 快照分支：`backup/master-pre-celestial-20261031`（= 3b09f6a，出事可整批回退）。
- 合并冲突：**5 文件 / 24 块**，全部手工判定（逐块理由见 8941b63 的提交信息）。
- 合并方式：直接在主工作区合并（不是旁路 worktree）——因为**验证需要未跟踪源码**（90 个新 .cs 未入库），
  旁路 worktree 里编不过。安全网 = 3b09f6a 快照 + `git merge --abort`。

## 2. 判据（全部实测）

| 项 | 结果 |
|---|---|
| Debug 构建 | 0 error / **214** warning |
| Release 构建 | 0 error / **215** warning |
| 交付件 | `049664C4C11EA9E6…` / 3,268,096 B（未部署；仓库与游戏目录暂时不同哈希） |
| 确定性 | Release 双构建同字节，且与交付件一致 ✅ |
| 纯数学 | **1010 / 1010 通过**（合并前 881 + 远端 129） |
| 游戏集成 | **1513 / 1522 通过，9 红** |

## 3. 9 条红（已逐条归因，不是"合并没解干净"）

### A. 7 条 = 字段副本契约（批 D 的活，**预期内**）

`CelestialShipFieldCoverageTests`（SpaceGameComp / SpaceEntity / SpaceEntityGroup / SpacePart + Group 发布策略）
与 `CelestialShipStepBufferTests`（2 条）。
根因：十三批给这 6 个类型加的字段（电/热/装甲/载荷/控制核心…）不在 `CelestialShipInputCopy.g.cs`
的 `CelestialInputFieldSchema` 里，也不在 `CopyCelestialInputFieldsTo` / `PublishCelestialStep` 里。
**这些测试在干净的 origin/master 上全绿**（已实测）⇒ 是两条线合流后必然出现的新债，按定案 R7 在批 D 补。

### B. 1 条 = 语义裁定冲突（需用户拍板）

`SpaceAiPlanetImpactTests.PlanetImpact_UsesMissileExplosionOnlyForRegisteredMissiles`
（`isMissile=false, speed=0, altitude=-1`）。
- 远端测试期望：非导弹安全接地 ⇒ **销毁**（`Assert.Null(GetGroupById(20))`）。
- 我们的实现：2026-10-28 用户裁定「安全接地 ⇒ 进 Landed 解析档保船」⇒ 组存活。
- 该测试在干净 origin/master 上通过（已实测）⇒ 红是我们这条线带来的。
- **待定**：AI 无图探针安全接地后是"保船"还是"销毁"？（玩家船保船已裁定；AI 未裁定。）

### C. 1 条 = 预演物理 × 燃料，根因未定

`CelestialRealPhysicsAcceptanceTests.PreparedMappedBurnPreservesTankPriorityClosedFuelGroupAndNativeObjectIdentity`
第 295 行 `Assert.True(map.TotalPropellantMass < 200)`：prepared 步 Publish 后**燃料没被消耗**。
- 干净 origin/master 上通过（已实测）⇒ 与本线代码有关。
- 已排除：电门（`CanSupplyPropulsionNow` 在 `nominalPropulsion<=0` 时放行，该船无电件）、
  `BeginBurn`（测试直接调 `StartBurn`）。
- 待查方向：`RecomputeDerived` 的 §5 清零块是否让 prepared 副本的多处派生缓存被重置后
  影响了燃料计划；或 `PropellantTankComponentData` / `FuelPlan` 的本地改动与副本发布路径的交互。

## 4. 现场

- 工作区仅剩**未跟踪**文件（十三批新源码 90 个 + `PF-FullEdition-Staging/` 126 个 + 设计稿等）。
- 交付件已重建但**未提交**：`1.7/Assemblies/PioneerFrameworkLite.dll` 相对 8941b63 是 modified。
- **未部署**（游戏目录仍是 `AC383055…`）。

## 4b. 批 D 已落地（71e6411）

字段契约补齐，A 类 7 条红全清：

- `CelestialShipInputCopy.g.cs`：6 个 schema 全量清单按**反射实测**重算（DEBUG / Release 两版；
  `burnEnabledNetworks` 已成属性 ⇒ 记 `<burnEnabledNetworks>k__BackingField`）；copy 方法补
  SpacePart(3) / SpaceEntity(5) / SpaceEntityGroup(47) 条。
- `SpaceEntityGroup.CelestialStep.cs`：`PublishCelestialStep` 补 31 条**物理输出**回写。
- 策略写进测试的显式排除表（不是静默漏）：输入/结构量单向下发；mask* 属副本内部；
  计划表/设计表/调试计数不入物理。

判据：契约测试 13/13；游戏集成 **1521/1523**；纯数学 1010/1010；
Release 双构建同字节 `43784554EFAE0D04…`（3,271,680 B）= 交付件（未部署）。

剩余 2 红即下方 B、C 两项。

## 4c. B / C 已清（b2b6c9b / c41e32d）——全绿

**B 落地语义**（用户 2026-10-31 裁定「一律保船」）：安全接地 ⇒ 进 Landed 解析档，
玩家船与 AI 探针同规则；只有超速坠毁、导弹爆炸才销毁。改的是远端测试的期望（旧前提已作废）。

**C 根因 = 本线真 bug**：2026-10-27「选中谁烧谁，不跨类回退」的选网规则没处理
**"船只有 RCS 网络"** 的情形——`burnUseRcs` 未置位时落到 `mainAligned ⇒ useMain=hasMainFuel(false)`
分支 ⇒ `useMain=useRcs=false` ⇒ 一个 ThrustSlice 都不建、`fTotal=0`、整步静默跳过。
症状：燃烧标志亮着、网络在、燃料在，一步不推、一滴不耗，**无任何日志**。
影响面：所有只装 RCS 的船（探针/卫星/部分弹药）点火都烧不动——合并之前就存在。
修法：选网阶段补「无主网但有 RCS 料 ⇒ 烧 RCS」（与"不跨类回退"不冲突）。

**判据**：游戏集成 **1522/1522**、纯数学 **1010/1010**、契约测试 13/13、
Release 双构建同字节 `9519D1FC6DB93A41…`（3,271,680 B）= 交付件（**未部署**）。

## 5. 下一步（建议顺序）

1. **批 D**（字段契约）：补 `CelestialShipInputCopy.g.cs` + 发布策略 ⇒ 消掉 7 条红。
2. **定 B**：AI 探针落地语义（保船 / 销毁 / 按阵营分）。
3. **查 C**：prepared 步燃料不消耗。
4. 三条清完再跑全量 `test-all`（远端已改成 12 步，含 Python unittest）、变异、部署。

---

## 6. 收口状态（2026-10-31 02:0x，**当前权威**）

### 6.1 判据：全绿

| 闸门 | 结果 |
|---|---|
| 全量 `test-all`（12 步） | ✅ **ALL GREEN**，143.8 s，0 unchecked |
| ├ 纯数学 | 1010 / 1010 |
| ├ 游戏集成 | **1522 / 1522** |
| ├ 移植面（MJ） | 6271 / 6271 |
| ├ Python 工具回归 | 27 / 27 |
| ├ Def / 帧系 / 1.6 冻结 | PASS |
| └ 确定性 + 交付件 | 双构建同字节 `9519D1FC6DB93A41…`，与交付件一致 |
| 变异自检 | **34 / 34** 全部自证（33 条全量 + M22 单独复跑） |
| 部署 | ✅ 已部署，仓库 = 游戏目录 = `9519D1FC…`（3,271,680 B，73 个 Def XML） |

> 变异那一轮的"1 项 FAIL"是**操作事故**：中途 `job_kill` 强杀进程绕过 finally 还原，
> `FuelPlan.cs` 留着反转循环 ⇒ M22 找不到 oldText。干净树上单跑即 PASS。
> 教训：**别强杀变异进程**，要停就用 `-Only` 跑子集。

### 6.2 本轮顺手修的两个工具/构建缺陷

1. **`Examples/CelestialCompSample/CelestialCompSample.csproj`**：原先用 `AdditionalProperties`
   给被引用的 mod 工程塞另一套 `OutputPath` ⇒ 同一张构建图里 mod 被**编两遍**、抢写同一个
   `obj\Debug\PioneerFrameworkLite.dll` ⇒ 间歇性 `CSC : error CS2012 … 文件被占用`
   （变异自检最多 18/34 项拿不到 TRX）。已删该重定向（`Private="false"` 本就不拷贝）。
2. **`tools/MutationCheck.ps1`**：新增 `-Only M22,M8`（按名字前缀挑子集）。
   实测 **7.2 s/条**；全量 34 条 ≈ 4.2 min。日常改一个模块跑 4–6 条 ≈ 30–45 s。
   ⚠ 该 .ps1 必须带 **UTF-8 BOM**（PS 5.1 读无 BOM 会乱码并报语法错，本轮实撞）。

### 6.3 未提交（等指令）

- `Examples/CelestialCompSample/CelestialCompSample.csproj`（构建竞态修复）
- `tools/MutationCheck.ps1`（`-Only` + BOM）

### 6.4 提测（用户 2026-10-31 进游戏看，未回报）

建议观察顺序：世界生成（天体框架默认开）→ 发射链（组装/倒计时/点火/上升/**抛级**/圆轨）→
**只装 RCS 的船点火**（C 的现场）→ PFView（恒星盘/星空/编队蒙皮）。
报告三件套：在做什么 → 看到什么 → 日志那行（`[PFL` / `[抛级` / `[燃烧` / `[阶梯`）。

### 6.5 性能：结论与待办（**未测，先给路径**）

拆分四层：① 编译期（拆 partial / 改名）= **零成本**；② 每物理步（**预演副本复制 + 发布**）；
③ 每帧（新恒星渲染，GPU）；④ 日志（`PhysicsLogMessage` 多一层间接）。

②的量级（按反射实测字段数估）：`SpaceEntityGroup` 253 · `SpaceMapComp` 44 · `SpaceEntity` 51 ·
`SpacePart` 27 · `PropulsionData` 9 ⇒ 一艘"1 实体 + 20 零件"的船每步抄 ≈ **900 字段**、回写 ≈100+。
100 艘 × Normal(2 s) ⇒ ~9 万次/步；Combat(1/30 s) ⇒ 0.3–0.6% CPU。[**估算，未实测**]
另：`AdvancePhysics` 是 `runtime == null ? UpdateAllMovements : 天体路径` —— **不是双跑**（已核）。

优化候选（按收益/风险排，**都还没做**）：

| 优先级 | 内容 | 预计 | 风险 |
|---|---|---|---|
| P0-1 | 31 个纯诊断字段移出 copy/publish（`burnDbg*`/`burnDiag*`/`hoverLog*`/`debugPosCache*`/`*Logged`/`*Audit`） | 组复制量 −12% | 零（契约允许"显式排除+理由"） |
| P0-2 | `GetPhysicsTick()` 的 epoch 回溯改缓存索引 | 热路径少一次线性扫 | 零 |
| P0-3 | `preparedPhysicsHost ?? …` 上提为每步一次的 bool 缓存 | 每组每步数次分支→1 | 零 |
| P1-1 | `PhysicsLog*` 用编译期开关切掉（现在是**无条件**插值 + ConcurrentQueue + I/O） | Release 纯收益 | 低，但会丢 Release 日志 ⇒ 建议做"诊断版/发布版"两档 |
| P1-2 | 回收副本只重置"步输出"字段 | 再降一档 | 中 |
| P2 | 253 字段拆「步输入/步输出/只读」三张表 | 结构收益 | 高（契约测试要重写） |

**前置**：先做 A/B 实测（基线 `3b09f6a` 的 DLL 仍在 git 里 vs 现在 `c4adc4d`），
同场景同轮交错，看 `CelestialCostCounters`（Advances / StateCaptures / ConfigurationSerializations）
+ `PerfProbe` step clock + 我们的 `PartHotAccessBench` / `PowerThermalBench`。**量完再决定做哪几条。**

### 6.6 红线提醒

用户 2026-10-21 令「不允许增加性能消耗」——预演副本是**结构性**增加（不管快慢，每步都多做一遍活）。
所以这条要么被实测证明可忽略并明确接受，要么按 P0/P1 优化到净中性。**这是待裁项，不是技术细节。**

---

## English Translation

# Handoff 2026-10-31: `origin/master` Merge Landed (Thunder Celestial / Star View / PFView Formation)

> Prerequisite: `Handoff-20261031-Birth-Protocol-Finalized.md` (same day, birth protocol contract batch).
> User authorization: "Merge it however you think is best."

## 1. Commit Chain

```
8941b63  merge: 合并 origin/master（9c78adb）到十三批基线   ← 本次结果
  ├ 3b09f6a  wip: 十三批 + 出生契约批（合并前快照）
  └ 9c78adb  origin/master（6 提交，YiFeng-Coder）
```

- Snapshot branch: `backup/master-pre-celestial-20261031` (= 3b09f6a, full batch rollback if anything goes wrong).
- Merge conflicts: **5 files / 24 hunks**, all resolved manually (hunk-by-hunk rationale in 8941b63's commit message).
- Merge method: merged directly in the main working tree (not a side worktree) — because **verification needs untracked sources** (90 new `.cs` files not yet in git), which will not compile in a side worktree. Safety net = 3b09f6a snapshot + `git merge --abort`.

## 2. Verification (All Measured)

| Item | Result |
|---|---|
| Debug build | 0 error / **214** warning |
| Release build | 0 error / **215** warning |
| Artifact | `049664C4C11EA9E6…` / 3,268,096 B (not deployed; repo and game directory temporarily have different hashes) |
| Determinism | Release double build byte-identical and matches artifact ✅ |
| Pure math | **1010 / 1010 passed** (881 pre-merge + 129 remote) |
| Game integration | **1513 / 1522 passed, 9 red** |

## 3. The 9 Reds (Attributed One by One; Not "Incomplete Merge")

### A. 7 Reds = Field Copy Contract (Batch D's Work, **Expected**)

`CelestialShipFieldCoverageTests` (SpaceGameComp / SpaceEntity / SpaceEntityGroup / SpacePart + Group publish policy)
and `CelestialShipStepBufferTests` (2 tests).
Root cause: fields added to these 6 types by the 13 batches (power/thermal/armor/payload/control core…) are not in
`CelestialInputFieldSchema` of `CelestialShipInputCopy.g.cs`, nor in `CopyCelestialInputFieldsTo` / `PublishCelestialStep`.
**These tests are all green on clean `origin/master`** (verified) ⇒ inevitable debt after merging the two lines, to be filled in Batch D per ruling R7.

### B. 1 Red = Semantic Ruling Conflict (Needs User Decision)

`SpaceAiPlanetImpactTests.PlanetImpact_UsesMissileExplosionOnlyForRegisteredMissiles`
(`isMissile=false, speed=0, altitude=-1`).
- Remote test expectation: non-missile safe touchdown ⇒ **destroy** (`Assert.Null(GetGroupById(20))`).
- Our implementation: 2026-10-28 user ruling "safe touchdown ⇒ enter Landed analytic mode and preserve ship" ⇒ group survives.
- This test passes on clean `origin/master` (verified) ⇒ red comes from our line.
- **Pending decision**: after safe touchdown, should an AI mapless probe be "preserved" or "destroyed"? (Player ship preservation is ruled; AI is not.)

### C. 1 Red = Prepared Physics × Fuel, Root Cause Pending

`CelestialRealPhysicsAcceptanceTests.PreparedMappedBurnPreservesTankPriorityClosedFuelGroupAndNativeObjectIdentity`
line 295 `Assert.True(map.TotalPropellantMass < 200)`: after prepared step Publish, **fuel was not consumed**.
- Passes on clean `origin/master` (verified) ⇒ related to this line's code.
- Ruled out: power gate (`CanSupplyPropulsionNow` allows through when `nominalPropulsion<=0`; this ship has no power parts),
  `BeginBurn` (test calls `StartBurn` directly).
- Directions to check: whether `RecomputeDerived`'s §5 zeroing block resets multiple derived caches on the prepared copy and affects the fuel plan;
  or interaction between local changes in `PropellantTankComponentData` / `FuelPlan` and the copy publish path.

## 4. Working Tree

- Only **untracked** files remain (90 new `.cs` from the 13 batches + 126 in `PF-FullEdition-Staging/` + design notes, etc.).
- Artifact rebuilt but **uncommitted**: `1.7/Assemblies/PioneerFrameworkLite.dll` is modified relative to 8941b63.
- **Not deployed** (game directory is still `AC383055…`).

## 4b. Batch D Landed (`71e6411`)

Field contract completed; all 7 Class A reds cleared:

- `CelestialShipInputCopy.g.cs`: all 6 schemas recomputed from **actual reflection** (both DEBUG / Release variants;
  `burnEnabledNetworks` is now a property ⇒ recorded as `<burnEnabledNetworks>k__BackingField`); copy methods added
  SpacePart (3) / SpaceEntity (5) / SpaceEntityGroup (47) entries.
- `SpaceEntityGroup.CelestialStep.cs`: `PublishCelestialStep` added 31 **physics output** write-backs.
- Policies written into the test's explicit exclusion table (not silent omissions): input/structural quantities flow one-way down; `mask*` belongs to copy internals;
  plan tables / design tables / debug counters do not enter physics.

Verification: contract tests 13/13; game integration **1521/1523**; pure math 1010/1010;
Release double build byte-identical `43784554EFAE0D04…` (3,271,680 B) = artifact (not deployed).

Remaining 2 reds are B and C below.

## 4c. B / C Cleared (`b2b6c9b` / `c41e32d`) — All Green

**B landing semantics** (user 2026-10-31 ruled "always preserve ship"): safe touchdown ⇒ enter Landed analytic mode;
player ships and AI probes follow the same rule; only overspeed crash and missile explosion destroy. Updated the remote test's expectation (old premise obsolete).

**C root cause = real bug in this line**: the 2026-10-27 "burn whichever network is selected, never fall back across classes" selection rule did not handle
**"ship has only an RCS network"** — when `burnUseRcs` was unset, it fell into the `mainAligned ⇒ useMain=hasMainFuel(false)`
branch ⇒ `useMain=useRcs=false` ⇒ built zero ThrustSlices, `fTotal=0`, silently skipped the whole step.
Symptom: burn flag lit, network present, fuel present, zero thrust, zero fuel consumed, **no log output at all**.
Blast radius: every RCS-only ship (probes/satellites/some munitions) could not ignite — existed before the merge.
Fix: during network selection, add "no main network but has RCS propellant ⇒ burn RCS" (does not conflict with "no cross-class fallback").

**Verification**: game integration **1522/1522**, pure math **1010/1010**, contract tests 13/13,
Release double build byte-identical `9519D1FC6DB93A41…` (3,271,680 B) = artifact (**not deployed**).

## 5. Next Steps (Suggested Order)

1. **Batch D** (field contract): fill `CelestialShipInputCopy.g.cs` + publish policy ⇒ eliminate 7 reds.
2. **Decide B**: AI probe landing semantics (preserve / destroy / split by faction).
3. **Investigate C**: prepared step does not consume fuel.
4. Once all three are clear, run full `test-all` (remote updated it to 12 steps including Python unittest), mutations, deploy.

---

## 6. Closeout Status (2026-10-31 02:0x, **Current Authority**)

### 6.1 Verification: All Green

| Gate | Result |
|---|---|
| Full `test-all` (12 steps) | ✅ **ALL GREEN**, 143.8 s, 0 unchecked |
| ├ Pure math | 1010 / 1010 |
| ├ Game integration | **1522 / 1522** |
| ├ Porting surface (MJ) | 6271 / 6271 |
| ├ Python tool regression | 27 / 27 |
| ├ Def / frame / 1.6 freeze | PASS |
| └ Determinism + artifact | Double build byte-identical `9519D1FC6DB93A41…`, matches artifact |
| Mutation self-check | **34 / 34** all self-verified (33 full run + M22 rerun solo) |
| Deployment | ✅ Deployed, repo = game directory = `9519D1FC…` (3,271,680 B, 73 Def XMLs) |

> The "1 FAIL" in that mutation run was an **operator incident**: killing the process mid-run with `job_kill` bypassed the `finally` restore,
> leaving `FuelPlan.cs` with an inverted loop ⇒ M22 could not find `oldText`. Running it solo on a clean tree passed immediately.
> Lesson: **never force-kill the mutation process**; use `-Only` to run a subset.

### 6.2 Two Tool/Build Defects Fixed Along the Way

1. **`Examples/CelestialCompSample/CelestialCompSample.csproj`**: previously used `AdditionalProperties`
   to pass a different `OutputPath` to the referenced mod project ⇒ the mod was **built twice** in the same build graph, racing on the same
   `obj\Debug\PioneerFrameworkLite.dll` ⇒ intermittent `CSC : error CS2012 … file in use`
   (up to 18/34 mutation checks lost their TRX). Removed that redirect (`Private="false"` never copies it anyway).
2. **`tools/MutationCheck.ps1`**: added `-Only M22,M8` (select subset by name prefix).
   Measured **7.2 s/check**; full 34 checks ≈ 4.2 min. Daily changes to one module run 4–6 checks ≈ 30–45 s.
   ⚠ This `.ps1` must have a **UTF-8 BOM** (PS 5.1 mangles no-BOM UTF-8 and throws syntax errors; actually hit in this round).

### 6.3 Uncommitted (Awaiting Instruction)

- `Examples/CelestialCompSample/CelestialCompSample.csproj` (build race fix)
- `tools/MutationCheck.ps1` (`-Only` + BOM)

### 6.4 Ready for Playtest (User Going In-Game 2026-10-31, No Report Yet)

Suggested observation order: world generation (celestial framework on by default) → launch chain (assembly/countdown/ignition/ascent/**staging**/circularize) →
**RCS-only ship ignition** (C's scenario) → PFView (star disk/starfield/formation skin).
Report trio: what you were doing → what you saw → the log line (`[PFL` / `[抛级` / `[燃烧` / `[阶梯`).

### 6.5 Performance: Conclusions and TODOs (**Not Measured Yet; Path Provided First**)

Four layers: ① compile time (partial split / rename) = **zero cost**; ② per physics step (**prepared copy + publish**);
③ per frame (new star rendering, GPU); ④ logging (`PhysicsLogMessage` adds one level of indirection).

Order of magnitude for ② (estimated from reflected field counts): `SpaceEntityGroup` 253 · `SpaceMapComp` 44 · `SpaceEntity` 51 ·
`SpacePart` 27 · `PropulsionData` 9 ⇒ one "1 entity + 20 parts" ship copies ≈ **900 fields** and writes back ≈100+ per step.
100 ships × Normal (2 s) ⇒ ~90k copies/step; Combat (1/30 s) ⇒ 0.3–0.6% CPU. [**Estimate, unmeasured**]
Also: `AdvancePhysics` is `runtime == null ? UpdateAllMovements : celestial path` — **not double-executed** (verified).

Optimization candidates (ordered by benefit/risk, **none done yet**):

| Priority | Item | Est. | Risk |
|---|---|---|---|
| P0-1 | Remove 31 pure diagnostic fields from copy/publish (`burnDbg*`/`burnDiag*`/`hoverLog*`/`debugPosCache*`/`*Logged`/`*Audit`) | Group copy −12% | Zero (contract allows "explicit exclusion + reason") |
| P0-2 | Cache index for `GetPhysicsTick()` epoch backtracking | One fewer linear scan on hot path | Zero |
| P0-3 | Hoist `preparedPhysicsHost ?? …` to a once-per-step bool cache | Several branches → 1 per group per step | Zero |
| P1-1 | Gate `PhysicsLog*` with a compile-time switch (currently **unconditional** interpolation + ConcurrentQueue + I/O) | Pure Release gain | Low, but drops Release logs ⇒ suggest "diagnostic/release" two tiers |
| P1-2 | Reset only "step output" fields when recycling copies | Another notch down | Medium |
| P2 | Split 253 fields into "step input / step output / read-only" three tables | Structural gain | High (contract tests must be rewritten) |

**Prerequisite**: run an A/B measurement first (baseline `3b09f6a` DLL still in git vs current `c4adc4d`),
same scene, interleaved rounds, inspecting `CelestialCostCounters` (Advances / StateCaptures / ConfigurationSerializations)
+ `PerfProbe` step clock + our `PartHotAccessBench` / `PowerThermalBench`. **Measure first, then decide which items to do.**

### 6.6 Red-Line Reminder

User 2026-10-21 ruling: "no increase in performance cost allowed" — prepared copies are a **structural** addition (fast or slow, extra work runs every step).
So this must either be proven negligible by measurement and explicitly accepted, or optimized via P0/P1 back to net-neutral. **This is a decision item, not a technical detail.**

