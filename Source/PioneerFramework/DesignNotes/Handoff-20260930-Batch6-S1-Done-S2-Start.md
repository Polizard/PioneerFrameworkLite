> [English Translation](#english-translation)

# 交接 · 2026-09-30：批6 S1（命名）**完成** + **S2 / 批7 待开工**

> ⚠ **本份的"下一步"已被 `Handoff-20260930-Batch6-S2-Done-S3-Start.md` 取代**（S2「封边界」已于同日完成、闸门 10/10、已部署）。
> 本份的 S1 部分（§2 完成项 / §3 经验 / §6 登记项）仍然有效。
>
> 上一份是 `Handoff-20260928-Batch5-Done-Batch6-Start.md`（**1214 行**，本会话全程的现场；本份接它并**取代它的"下一步"**）。
> 那份里的 **C.1–C.39** 是 S1 每一屏的完整记录（含读数、依据、教训）——**要看细节去翻它**，本份只给"现在在哪、接着做什么"。
> 施工入口仍是仓库根 `Final-Plan-20260926.md`（八批 + 判据 + 红线）；证据在 `MJ-Port-Integration-Optimization-Plan-20260926.md`（§11.3 是 S1/S2/S3 的规格）。

---

## 0. 现场一句话

**批6 S1（命名）按其自定范围收尾，验收三件全绿；下一步 = S2「封边界」。**
⚠ **工作区 156 个改动仍未提交**（最近提交 `0f41681` = 09-24）⇒ 见 §4，这是本份最急的一件。

---

## 1. 身份证（下一会话先核对这几行，别测错版本）

| 项 | 值 |
|---|---|
| 交付 DLL | `C204BDDFE4C6B3AEfd346ec8ce6b6dbb2fb76e8a66f45a9b56acbdeea09b214f`，**已部署**到游戏目录 |
| 日志自证行 | `[PFL] 构建自证：MVID=…｜DLL 构建时间=…｜交会引导=阶梯(开)`（进游戏先看这一行 ✓） |
| 闸门 | `tools/test-all.ps1` **10 步全绿**（= 原 9 步 + 本会话新增的第 10 步 Def/Patch 退役名检查）· 0 错 · **539 唯一警告 = 基线** · 纯 **202** · 集成 **120** · 移植 **6212** · 配置 · 资源 7 · 两次字节一致 Release · 交付 DLL 哈希一致 |
| 还原点（**S1 开工前**，要整批撤掉用这个） | `_backups/20260929-1332-pre-batch6-S1-2900a82b7e5a3726/`（`Source/` 全树 + DLL + `DLL.sha256` + `说明.md` + 两份计划稿） |
| 还原点（批5 完成后） | `_backups/20260928-post-batch5-type-merge-459f7e2b1fc681fa/` |

---

## 2. 本会话做完的（S1 = 批6 第一阶段）

**规格**（§11.3 S1）：6 个系名收敛成 1 个 · 加系标记 · 禁用词清零 · 改 3 条错注释 + 标废过期表。
**结果**：全部完成 ✓（第 4 件批1 的 D9 已做，本会话核实过 —— **别再做第二遍**，见旧交接 C.12）。
**规模**：约 **40 个标识符 / 270+ 处**改名（含成员名、局部名、形参名、日志标签、Def XML 元素）。
**量化（同一把尺 `tools/list-frame-identifiers.ps1`）**：唯一标识符 **221 → 175**、出现次数 **1482 → 1210**（−46 / −272）。

### 2.1 S1 收尾验收三件（**都可重跑，都 PASS**）
| # | 判据 | 读数 |
|---|---|---|
| ① | `tools/check-frame-names.ps1`（A2：一个系一个名字） | 5 个禁用系名在 **366** 个 `.cs` 里 **0** 次 |
| ② | `tools/check-def-fields.ps1`（退役名不许出现在 Def/Patch XML） | **37** 个 XML 里 0 处（= 闸门第 10 步） |
| ③ | `tools/check-rename-only-diff.ps1`（**改名专用 diff 审计**） | `identical=316 modified=58 (whitelisted=1) new=0 removed=0` —— **57 个只差标识符/注释**，唯一真实代码增行 = `OrbitViewProbe.cs`（oracle，白名单+理由）· 无遗留 Scribe 键 |

### 2.2 本会话新增的四台仪器（都在 `tools/`）
| 工具 | 判什么 | 怎么跑 |
|---|---|---|
| `check-frame-names.ps1` | A2 系名统一（**中文按 UTF-8 读**，因为本机 bash 的中文计数不可信 ✗） | 仓库根直接跑，退出码 0/1 |
| `check-def-fields.ps1` | 退役名不许出现在 `1.6/**/*.xml`（**已有真实战绩**：抓到 `MissileDefs.xml` 漏改 ✓） | 同上（**已进闸门第 10 步**） |
| `list-frame-identifiers.ps1` | **枚举**我们自己的带 world/unity/local 的标识符（**大小写不敏感子串** ⇒ 手搓正则漏过三次的教训） | `-Top N` |
| `check-rename-only-diff.ps1` | **改名专用 diff 审计**（基线 = S1 开工前快照；只允许"纯改名/纯注释/纯新增(白名单)"） | 同上（**有意不进闸门**：基线过期且反累积） |

---

## 3. 经验（本会话踩到的，按"下次会犯"排序）

1. **仪器必须自证"能判错"，且负向自检要先验证"注入真的落下去"** —— 我的 `sed` 两次打错行（= 没注入）却当成"工具通过" ✗；
   更严重的一次：归一化函数用 `List+return` 写法**返回 0 项** ⇒ 审计器**静默全绿**（注入一行真代码也 PASS）✗。**细则见旧交接 C.38。**
2. **判据的比对逻辑不要手搓**（手搓的比较有洞时不报错、只静默放过 ⇒ 用内建 `Compare-Object`/`diff`）。
3. **纯 ASCII 的 PowerShell 脚本里写中文注释会直接坏解析**（PS 5.1 按 ANSI 读）——本库 `test-all.ps1` 头部写着这条，我**这个会话犯了 5 次** ✗。
4. **改名要"连坐"的对象不止编译器看得见的**：①编译器（成员名）②旧名 grep（局部/形参/字符串）③**Def/Patch XML 元素名**（本会话补的第 10 步）④**Scribe 键**（会改旧档可读性）。
5. **兄弟名要成对检查**：`GetBodyWorldOffset` 与 `GetBodyWorldVelOffset` 同族，我只改了前一个 ✗。
6. **统计时不要用 `head` 截断**（本会话又踩：`head -2` 让我把"真实成员 `TileToWorldEci`"误判成"只在注释里" ✗）。
7. **判系要读两处**——"声明处的文档"＋"它喂给谁"；只按词义猜**必然**会错（`MapCellToPos3D` 我判错过一次，被后续证据推翻 ✗）。
8. **判据要判，但归因要分**：两条独立判据共用一个 `failures` ⇒ 收尾结论必然误导（`F1 换系 FAIL` 曾把"滞后副本"说成"换系坏了" ✗）。
9. **判据必须量纲化**：`positionBody` 那条死等号 `1e-12` **必红** ⇒ 改成"滞后是否超过一步"才可用。

---

## 4. ⚠ 最急的未了事：提交/推送（**要用户开口**）

- 工作区 **156 个改动**（127 M / 22 未跟踪 / 2 删 / 5 重命名类）× 最近提交 `0f41681`（09-24）
  ⇒ **批3 + 批4 + 批5 + 昨天的交会/月球工作 + 整个 S1 全悬着**，唯一回退手段是 §1 的 `_backups/` 快照。
- 规矩：**设计思路稿不入库**（`最终计划-*.md` / `MJ移植融合优化计划-*.md` / `DesignNotes/` 设计稿）· **Todo/交接性质可入库** · `_backups/` 不入库 · **提交要等用户明确开口**。

---

## 5. 下一步（按顺序，别跳）

### A. **S2「封边界」**（§11.3，代价"中"）
- `GameWorldToAdapter` / `AdapterToGameWorld` **降为 `private`**；
- 生产侧只留两个口：**进** = `OrbitView.FromGameStateVectors`，**出** = **新增** `ov.GameFrameStateAtUT`；
- 判据：**编译器逐点列出直调点** · `git grep AdapterToGameWorld` 在 `Base/` 下**零调用点** · 闸门全绿。
- 现状规模：`AdapterToGameWorld` 28 处 + `GameWorldToAdapter` 22 处（含注释；计划稿估"~10 个生产调用点"）。
- ⚠ §11.3 原文里 S2 还要"删 `ToV3`/`ToD`"——**那条批5 已做完**，别再找。

### B. **S3「类型承载系」**（大工程，**用户已授权"哪怕要动很多"**）
- 系统系 / 天体局部系各一个**薄 struct 包 `DVector3`**；`OrbitMath` 提供"旋转不变量"入口；
- **两处"一个变量跨两系"必须拆**（`SpaceEntityGroup` 圆轨位置那一带 `localPos`；`CelestialBodyManager:630/670` 的 `localPos`/`localVel`）；
- 可选参数改非可选 · 零矢量哨兵改 `Try*` · 删 `positionBody/velocityBody` 这类滞后副本；
- 判据：① 编译器逐点列出 ② 闸门全绿 ③ **逐位差分**（证明"只是类型变了"）。
- 顺序约束：**S3 必须在 §10 的删除之后**（别给马上要删的代码重新标类型）。

### C. **批7 多核扩展**（统一调度原语 `ThreadSafety/` → §17.4 的 #1–#6）· 依赖批2+批5 ✓ 已满足。

### D. 旁路（可任意插入）：性能去重与开关（P26+N2 · P28–P44 · P53 · P54）+ 渲染批绘制（§18.5）。

---

## 6. 登记在案、**不属 S1/S2/S3** 的开放项（别当成新发现）

| 项 | 状态 / 下一步 |
|---|---|
| **`*Unity` 族（~120 处）要不要一并收敛** | **待用户一句话**：我判它是**类型/单位提示、不是系标记** ⇒ 按 §11.2 规则 2 **不违规**；收敛纯属一致性 |
| **6 个 Scribe 键随 S1 改名**（`plannedDvSystem` / `mainAxisShip` / `aimOffsetShip` / `landingOffsetShip` / `preciseAimOffsetShip` / `boundsSizeShip`） | 按裁定**不写迁移** ⇒ **读旧档会读默认值**（前 4 个优雅降级；`mainAxisShip`/`boundsSizeShip` 会改变行为）⇒ **下一轮测试请重新铺场景** |
| **`positionBody`/`velocityBody` 是步量化副本** | 实测滞后 ≤ **一步**（月球 Normal 档 ≈ **1.8 km** / 0.03 m/s）⇒ **与交会门同阶** ⚠；R5 处方 = 构造点改从 `CurrentOrbit` 推（或删副本现算）· **已有判据 + 量级** ⇒ 单独一步做，带逐位差分 |
| **间歇性移植用例红**（`ManeuversTests.Simple.DeltaVToEllipticizeTest`，约 2/10） | **三个阴性实验已做**（别重做）：单独跑过 · 与我的台架配对跑过 · `SpaceConstants` 写法普查过 ⇒ 下一步诊断：关测试并行连跑 10 次 / 按 `--filter` 二分会话 |
| **交会/月球那条线的"总修缮"清单** | 末端极限环（用户已裁"先这样"）· 小 Δv 失配 2.39× · **倾角差/平面匹配级游戏内零覆盖** · 同轨"只肯抬轨"（MJ 固有，创新归总修缮） |
| **`TileToEciAbs`（原 `TileToWorldEci`）零调用者** | 归 §10 死活清单（S1 只改名字，没动死活） |

---

## 7. 回退（若 S1/S2 改坏了）

1. `cp -r _backups/20260929-1332-pre-batch6-S1-2900a82b7e5a3726/Source/. Source/`
2. 把该快照的 `PioneerFrameworkLite.dll` 放回 `1.6/Assemblies/`，用 `DLL.sha256` 核对；
3. `tools/test-all.ps1` 对照 §1 的读数 → 需要则 `tools/Deploy-LiteToGame.ps1`。

---

## 8. 建议的读取顺序（下一会话）

1. 本文件 → 2. 仓库根 `Final-Plan-20260926.md`（八批 + 判据 + 红线）→ 3. `MJ-Port-Integration-Optimization-Plan-20260926.md` **§11.3**（S1/S2/S3 规格）+ **§14.1**（统一轴清单与判据）→ 4. 旧交接 `Handoff-20260928-Batch5-Done-Batch6-Start.md` 的 **C.1–C.39**（需要某屏的细节时才翻）。

---

## English Translation

# Handoff · 2026-09-30: Batch 6 S1 (Naming) **Complete** + **S2 / Batch 7 Ready to Start**

> ⚠ **The "Next Steps" of this document have been superseded by `Handoff-20260930-Batch6-S2-Done-S3-Start.md`** (S2 "Sealing Boundaries" was completed on the same day, gate 10/10, deployed).
> The S1 sections of this document (§2 Completed Items / §3 Lessons / §6 Registered Items) remain valid.
>
> The previous document is `Handoff-20260928-Batch5-Done-Batch6-Start.md` (**1,214 lines**, full session log; this document continues it and **supersedes its "Next Steps"**).
> **C.1–C.39** in that file is the complete record of every screen of S1 (including readings, rationale, and lessons) — **refer to it for details**; this document only gives "where we are now and what to do next."
> The execution entry point remains repo root `Final-Plan-20260926.md` (eight batches + criteria + red lines); evidence is in `MJ-Port-Integration-Optimization-Plan-20260926.md` (§11.3 is the spec for S1/S2/S3).

---

## 0. Current State in One Sentence

**Batch 6 S1 (Naming) is wrapped up within its self-defined scope with all three acceptance checks green; next step = S2 "Sealing Boundaries".**
⚠ **156 uncommitted changes remain in the working tree** (latest commit `0f41681` = 09-24) ⇒ see §4, this is the most urgent item in this document.

---

## 1. Identity Card (Verify These Rows First in the Next Session; Do Not Test the Wrong Version)

| Item | Value |
|---|---|
| Delivered DLL | `C204BDDFE4C6B3AEfd346ec8ce6b6dbb2fb76e8a66f45a9b56acbdeea09b214f`, **deployed** to the game directory |
| Log self-verification line | `[PFL] 构建自证：MVID=…｜DLL 构建时间=…｜交会引导=阶梯(开)` (check this line first when launching the game ✓) |
| Gate | `tools/test-all.ps1` **10 steps all green** (= original 9 steps + step 10 added this session: Def/Patch retired-name check) · 0 errors · **539 unique warnings = baseline** · Pure **202** · Integration **120** · Ported **6212** · Config · Assets 7 · two byte-identical Release builds · delivered DLL hash matches |
| Restore point (**before S1 started**; use this to revert the whole batch) | `_backups/20260929-1332-pre-batch6-S1-2900a82b7e5a3726/` (full `Source/` tree + DLL + `DLL.sha256` + `说明.md` + both plan drafts) |
| Restore point (after Batch 5 completed) | `_backups/20260928-post-batch5-type-merge-459f7e2b1fc681fa/` |

---

## 2. Completed This Session (S1 = Batch 6 Phase 1)

**Spec** (§11.3 S1): Converge 6 frame names into 1 · add frame suffixes · eliminate banned words · fix 3 wrong comments + mark obsolete tables deprecated.
**Result**: All completed ✓ (item 4 was already done in Batch 1 D9 and verified this session — **do not do it a second time**, see old handoff C.12).
**Scale**: About **40 identifiers / 270+ occurrences** renamed (including member names, local names, parameter names, log tags, and Def XML elements).
**Quantification (same ruler `tools/list-frame-identifiers.ps1`)**: unique identifiers **221 → 175**, occurrences **1482 → 1210** (−46 / −272).

### 2.1 S1 Wrap-up Acceptance Trio (**all rerunnable, all PASS**)
| # | Criterion | Reading |
|---|---|---|
| ① | `tools/check-frame-names.ps1` (A2: one frame, one name) | 5 banned frame names appear **0** times across **366** `.cs` files |
| ② | `tools/check-def-fields.ps1` (retired names forbidden in Def/Patch XML) | 0 occurrences across **37** XML files (= gate step 10) |
| ③ | `tools/check-rename-only-diff.ps1` (**rename-only diff audit**) | `identical=316 modified=58 (whitelisted=1) new=0 removed=0` — **57 differ only in identifiers/comments**, sole real code addition = `OrbitViewProbe.cs` (oracle, whitelisted + rationale) · no orphaned Scribe keys |

### 2.2 Four New Instruments Added This Session (All in `tools/`)
| Tool | What It Checks | How to Run |
|---|---|---|
| `check-frame-names.ps1` | A2 frame-name unification (**reads Chinese as UTF-8**, because local bash Chinese counting is unreliable ✗) | Run directly from repo root, exit code 0/1 |
| `check-def-fields.ps1` | Retired names forbidden in `1.6/**/*.xml` (**proven track record**: caught missed rename in `MissileDefs.xml` ✓) | Same (**added to gate step 10**) |
| `list-frame-identifiers.ps1` | **Enumerates** our own identifiers containing world/unity/local (**case-insensitive substring** ⇒ lesson from hand-rolled regex missing three times) | `-Top N` |
| `check-rename-only-diff.ps1` | **Rename-only diff audit** (baseline = pre-S1 snapshot; allows only "rename-only / comment-only / addition-only (whitelisted)") | Same (**intentionally excluded from gate**: baseline expires and is anti-cumulative) |

---

## 3. Lessons Learned (Hit This Session, Ordered by "Likely to Repeat Next Time")

1. **An instrument must prove it "can fail", and negative self-tests must first verify that "the injection actually landed"** — my `sed` hit the wrong line twice (= no injection) yet I treated it as "tool passed" ✗;
   a more severe case: the normalization function using `List+return` syntax **returned 0 items** ⇒ the auditor **silently turned all green** (even injecting a line of real code PASSed) ✗. **Details in old handoff C.38.**
2. **Do not hand-roll comparison logic for criteria** (hand-rolled comparisons with holes do not error, they silently pass ⇒ use built-in `Compare-Object`/`diff`).
3. **Writing Chinese comments inside a pure-ASCII PowerShell script breaks parsing directly** (PS 5.1 reads as ANSI) — the header of `test-all.ps1` documents this rule, and I **violated it 5 times this session** ✗.
4. **Renames must cascade beyond what the compiler sees**: ① compiler (member names) ② old-name grep (locals/parameters/strings) ③ **Def/Patch XML element names** (step 10 added this session) ④ **Scribe keys** (affects old-save readability).
5. **Check sibling names in pairs**: `GetBodyWorldOffset` and `GetBodyWorldVelOffset` belong to the same family, and I only renamed the first one ✗.
6. **Do not truncate with `head` when counting** (hit again this session: `head -2` caused me to misjudge the "real member `TileToWorldEci`" as "comment-only" ✗).
7. **Check two places when determining a frame** — "docs at the declaration" + "what it feeds into"; guessing from word meaning alone is **guaranteed** to fail (I misjudged `MapCellToPos3D` once and later evidence overturned it ✗).
8. **Criteria must judge, but attribution must be separate**: two independent criteria sharing one `failures` counter ⇒ the closing verdict will inevitably mislead (`F1 换系 FAIL` once blamed "frame conversion is broken" for a "stale copy" ✗).
9. **Criteria must be dimensionally scaled**: the hard equality `1e-12` on `positionBody` is **guaranteed red** ⇒ change to "whether lag exceeds one step" to make it usable.

---

## 4. ⚠ Most Urgent Unfinished Item: Commit / Push (**Needs User Approval**)

- **156 uncommitted changes** in the working tree (127 M / 22 untracked / 2 deleted / 5 rename-like) × latest commit `0f41681` (09-24)
  ⇒ **Batches 3 + 4 + 5 + yesterday's rendezvous/Moon work + all of S1 are all dangling**, and the only rollback mechanism is the `_backups/` snapshots in §1.
- Rules: **Design-thinking drafts are not committed** (`最终计划-*.md` / `MJ移植融合优化计划-*.md` / `DesignNotes/` design drafts) · **Todo/handoff docs may be committed** · `_backups/` is not committed · **commits require explicit user approval**.

---

## 5. Next Steps (In Order, Do Not Skip)

### A. **S2 "Sealing Boundaries"** (§11.3, cost "medium")
- Demote `GameWorldToAdapter` / `AdapterToGameWorld` to **`private`**;
- Keep only two entry/exit ports on the production side: **in** = `OrbitView.FromGameStateVectors`, **out** = **new** `ov.GameFrameStateAtUT`;
- Criteria: **compiler lists every direct caller** · `git grep AdapterToGameWorld` under `Base/` has **zero call sites** · gate all green.
- Current scale: `AdapterToGameWorld` 28 occurrences + `GameWorldToAdapter` 22 occurrences (including comments; plan draft estimated "~10 production call sites").
- ⚠ Original §11.3 text also listed "delete `ToV3`/`ToD`" under S2 — **that was already done in Batch 5**, do not look for it again.

### B. **S3 "Type-Carrying Frames"** (large project, **user authorized "even if it touches a lot"**)
- One **thin struct wrapping `DVector3`** each for system frame and body-local frame; `OrbitMath` provides "rotation-invariant" entry points;
- **Must split the two "one variable spanning two frames" sites** (`localPos` around `SpaceEntityGroup` circular orbit position; `localPos`/`localVel` at `CelestialBodyManager:630/670`);
- Change optional parameters to required · change zero-vector sentinels to `Try*` · delete stale copies like `positionBody/velocityBody`;
- Criteria: ① compiler lists every site ② gate all green ③ **bit-for-bit diff** (proving "only types changed").
- Ordering constraint: **S3 must come after §10 deletions** (do not re-type code about to be deleted).

### C. **Batch 7 Multi-Core Scaling** (unified scheduling primitive `ThreadSafety/` → §17.4 #1–#6) · depends on Batch 2 + Batch 5 ✓ already satisfied.

### D. Side tracks (can be inserted anytime): performance deduplication and toggles (P26+N2 · P28–P44 · P53 · P54) + batched rendering (§18.5).

---

## 6. Registered Open Items **Outside S1/S2/S3** (Do Not Treat as New Findings)

| Item | Status / Next Step |
|---|---|
| **Whether to converge the `*Unity` family (~120 occurrences) as well** | **Awaiting a word from the user**: I judged it a **type/unit hint, not a frame marker** ⇒ under §11.2 rule 2 it is **not a violation**; converging it is purely for consistency |
| **6 Scribe keys renamed during S1** (`plannedDvSystem` / `mainAxisShip` / `aimOffsetShip` / `landingOffsetShip` / `preciseAimOffsetShip` / `boundsSizeShip`) | Per ruling, **no migration written** ⇒ **loading old saves reads defaults** (first 4 degrade gracefully; `mainAxisShip`/`boundsSizeShip` alter behavior) ⇒ **please recreate test scenarios for the next round** |
| **`positionBody`/`velocityBody` are step-quantized copies** | Measured lag ≤ **one step** (Moon Normal speed ≈ **1.8 km** / 0.03 m/s) ⇒ **same order as rendezvous gate** ⚠; R5 prescription = derive at construction site from `CurrentOrbit` (or delete copies and compute on the fly) · **criterion + magnitude already exist** ⇒ do as a standalone step with bit-for-bit diff |
| **Intermittent ported test failure** (`ManeuversTests.Simple.DeltaVToEllipticizeTest`, ~2/10) | **Three negative experiments already done** (do not redo): run alone · paired with my bench · audited `SpaceConstants` writes ⇒ next diagnosis: disable test parallelism and run 10× / bisect session with `--filter` |
| **"Grand Overhaul" list for rendezvous/Moon line** | Terminal limit cycle (user ruled "leave as is for now") · small-Δv mismatch 2.39× · **inclination difference / plane-matching stage has zero in-game coverage** · co-orbital "only willing to raise orbit" (inherent to MJ; innovation belongs in grand overhaul) |
| **`TileToEciAbs` (formerly `TileToWorldEci`) has zero callers** | Belongs in §10 dead/alive inventory (S1 only renamed it, did not change liveness) |

---

## 7. Rollback (If S1/S2 Broke Something)

1. `cp -r _backups/20260929-1332-pre-batch6-S1-2900a82b7e5a3726/Source/. Source/`
2. Copy that snapshot's `PioneerFrameworkLite.dll` back to `1.6/Assemblies/`, verify against `DLL.sha256`;
3. Run `tools/test-all.ps1` and compare against §1 readings → run `tools/Deploy-LiteToGame.ps1` if needed.

---

## 8. Recommended Reading Order (Next Session)

1. This file → 2. Repo root `Final-Plan-20260926.md` (eight batches + criteria + red lines) → 3. `MJ-Port-Integration-Optimization-Plan-20260926.md` **§11.3** (S1/S2/S3 spec) + **§14.1** (unification axis list & criteria) → 4. Old handoff `Handoff-20260928-Batch5-Done-Batch6-Start.md` **C.1–C.39** (only when you need details from a specific screen).
