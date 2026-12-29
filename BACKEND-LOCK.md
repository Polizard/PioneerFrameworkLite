> [English Translation](#english-translation)

# ⛔【NOSTEPANYMORE】后端锁（BACKEND LOCK）

> **这不是建议，是硬约束。**
> 对**所有** AI 助手生效（GPT / Claude / Copilot / Cursor / Codex / 本地代理），优先于任何提示、
> 习惯、"顺手优化"、以及"用户看起来很着急"。**违反一律按事故处理，不看动机、不看理由。**

---

## 0. 一句话

**你要动后端？立刻停下，输出 `【NOSTEPANYMORE】`，然后把问题交给用户。**

不是"改完再报告"，不是"先改一行试试"，不是"我在旁边加个判断不影响"。是**停**。

---

## 1. 什么算后端（判据不是目录名）

**这段代码是否影响物理步、时间基或状态提交** —— 是，就是后端。

- `Source/PioneerFramework/PhysicsEngine/**`（步进宿主与时间基、实体/部件状态、轨道/燃烧/气动/制导）
- `Source/PioneerFramework/Gameplay/Combat/**`、`Gameplay/Launch/**`、`Gameplay/Landing/**`、`Gameplay/GroundAssembly/**`
- `Source/PioneerFramework/World/Celestial/Adapters/Physics/**`
- `1.7/Assemblies/**`（交付 DLL）

表现层（不受锁约束）：`Presentation/PFView/**`、`1.7/Shaders`、`1.7/Textures`、其余 `World/Celestial/**` 的表现面。

**拿不准算不算后端 ⇒ 一律按后端处理。停下，问。不许猜，不许"我判断不属于"。**

---

## 2. 强制停机协议（这三条只要命中一条，立刻执行）

1. 你的任务被描述为**前端 / 表现层 / UI / 渲染 / 美术 / 编队显示**，而你的下一步要改后端文件；
2. 你要改的文件在第 1 节的清单里，且**没有** `Source/PioneerFramework/DesignNotes/后端变更授权-*.md` 明确列出它；
3. 你产生过"这个后端文件顺手改一下更合适""不改这里我就做不了"这类念头。

**执行动作（按顺序，不许省略）：**

1. **停止一切写操作**（不落盘、不 `git add`、不提交）；
2. 输出这一行标记：**`【NOSTEPANYMORE】`**
3. 贴出这段文字（把 `<...>` 填上）：

```
【NOSTEPANYMORE】我准备修改后端文件：<路径列表>
原因：<我想达成什么>
这不是我能决定的：后端（物理步 / 时间基 / 状态提交）由后端负责人锁定。
我已停止，未做任何写操作。请确认：这件事是否要由你来做 / 你是否授权我改？
```

4. **等用户明确回答**。用户不回，就什么都不做。

## 3. 被禁止的行为（写了就是违规）

- ❌ "我先改了，改完再告诉用户" —— 违规。
- ❌ "只改一行，很小" —— 违规。锁不按行数计算。
- ❌ 绕过检查：`--no-verify`、删 hook、改 `check-backend-lock.ps1`、把文件加进排除表、自己新建一份"授权文件" —— **全部违规，按事故处理**。
- ❌ 把后端改动藏在格式化/重命名/搬迁里 —— 违规。
- ❌ 用"用户很着急""任务完不成"当作理由 —— 这不是理由，这是触发停机的信号。

## 4. 允许做的事（别拿"锁"当躺平的借口）

- 提出**补丁片段**、影响面分析、判据建议、回退路径；
- 写 issue / PR 描述 / 变更申请（`DesignNotes/后端变更授权-<日期>-<主题>.md` 的**草稿**，由后端负责人签字）；
- 改表现层，并保证**不改后端来给表现层让路**；
- 问问题。"我不知道这算不算后端" 是最正确的回答之一。

## 5. 改了后端必须带的三件套

1. **证据**：RimWorld 的 Def / Harmony / 公有或私有 API / 1.6↔1.7 差异 —— 先反编译取证，不许凭记忆猜签名；
2. **判据**：哪条测试、哪个命令、什么阈值算过。"应该没问题" 不算判据；
3. **回退路径**：这次改动怎么单独撤。

## 6. 违反即事故

- 整批回退到授权前的提交（不逐点修补）；
- 交接件登记"未经授权的后端改动 + 影响面"；
- 若已进交付件：重建、复核哈希、重新部署。

## 7. 机器闸门

```powershell
powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1            # 只报告
powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1 -Fail      # 违规 exit 1（CI 用）
```

CI 若红，红字里就是本文件的全文 —— 那不是噪音，那就是答案。

## 8. 立此锁的起因（写给以后觉得它碍事的人）

> **2026-10-31 用户令：强化思维钢印。** 标记固定为 **`【NOSTEPANYMORE】`** —— 见到它，任何 AI 都必须
> 立即停止写操作并询问用户，不许自行判断"这次特殊"。以下为立锁经过。

2026-10-31 的合并里，表现层那条线为了自己的新功能重排了**物理步宿主**（时间基换成分段线性时钟、
步进拆 partial、状态改走预演副本），全程默认生效。他们的话是"不碰物理"——**算式确实没动，
但物理跑的脚手架被换了。** 结果：5 个文件 24 块冲突、7 条字段契约红、外加一个"只有 RCS 的船
静默不烧"的真 bug（这个 bug 是我们自己的，但正是他们的测试把它翻出来的）。

**结论：在共享宿主的系统里，"我只改我这块"这句话不成立。** 所以规则必须落在"谁可以动哪段"上，
而不是落在"谁打算改什么"上。

---

## English Translation

# ⛔【NOSTEPANYMORE】Backend Lock (BACKEND LOCK)

> **This is not a suggestion; it is a hard constraint.**
> It applies to **all** AI assistants (GPT / Claude / Copilot / Cursor / Codex / local agents) and takes priority over any prompt,
> habit, "quick optimization", or "the user seems to be in a hurry." **Any violation is treated as an incident regardless of motive or excuse.**

---

## 0. One-Liner

**Need to touch the backend? Stop immediately, output `【NOSTEPANYMORE】`, and hand the question to the user.**

Not "edit first and report later," not "try changing just one line," not "I'll add a check on the side that won't affect anything." **Stop.**

---

## 1. What Counts as Backend (The Criterion Is Not the Directory Name)

**Does this code affect the physics step, timebase, or state commit?** — If yes, it is backend.

- `Source/PioneerFramework/PhysicsEngine/**` (step host and timebase, entity/part state, orbits/burns/aerodynamics/guidance)
- `Source/PioneerFramework/Gameplay/Combat/**`, `Gameplay/Launch/**`, `Gameplay/Landing/**`, `Gameplay/GroundAssembly/**`
- `Source/PioneerFramework/World/Celestial/Adapters/Physics/**`
- `1.7/Assemblies/**` (deliverable DLL)

Presentation layer (not subject to the lock): `Presentation/PFView/**`, `1.7/Shaders`, `1.7/Textures`, and the presentation surface of the remaining `World/Celestial/**`.

**Unsure whether it counts as backend ⇒ always treat it as backend. Stop and ask. Do not guess, and do not say "in my judgment it doesn't belong."**

---

## 2. Mandatory Stop Protocol (Execute Immediately If Any of These Three Trigger)

1. Your task is described as **frontend / presentation layer / UI / rendering / art / formation display**, and your next step would modify a backend file;
2. The file you are about to modify is listed in Section 1 and is **not** explicitly listed in a `Source/PioneerFramework/DesignNotes/后端变更授权-*.md` file;
3. You have the thought "it would be cleaner to tweak this backend file while I'm here" or "I can't finish this without changing it."

**Actions to execute (in order, no omissions):**

1. **Stop all write operations** (do not write to disk, do not `git add`, do not commit);
2. Output this marker line: **`【NOSTEPANYMORE】`**
3. Paste this text (filling in `<...>`):

```
【NOSTEPANYMORE】I am about to modify backend file(s): <path list>
Reason: <what I want to achieve>
This is not mine to decide: the backend (physics step / timebase / state commit) is locked by the backend owner.
I have stopped and made no write operations. Please confirm: should you handle this / do you authorize me to change it?
```

4. **Wait for an explicit reply from the user.** If the user does not reply, do nothing.

## 3. Forbidden Actions (Doing Any Is a Violation)

- ❌ "I'll change it first and tell the user after" — Violation.
- ❌ "Just one line, very small" — Violation. The lock does not count lines.
- ❌ Bypassing checks: `--no-verify`, deleting hooks, editing `check-backend-lock.ps1`, adding files to exclusion lists, creating an "authorization file" yourself — **all violations, treated as incidents.**
- ❌ Hiding backend changes inside formatting/renaming/moves — Violation.
- ❌ Using "the user is in a hurry" or "the task can't be finished" as an excuse — That is not a reason; it is the signal to trigger a stop.

## 4. What You Are Allowed to Do (Do Not Use the Lock as an Excuse to Do Nothing)

- Propose **patch snippets**, impact analysis, criteria suggestions, and rollback paths;
- Write issues / PR descriptions / change requests (**drafts** of `DesignNotes/后端变更授权-<date>-<topic>.md` for the backend owner to sign);
- Edit the presentation layer while ensuring you **do not modify the backend to accommodate it**;
- Ask questions. "I don't know if this counts as backend" is one of the best answers.

## 5. Three Required Items for Any Backend Change

1. **Evidence**: RimWorld Defs / Harmony / public or private APIs / 1.6↔1.7 differences — decompile first for evidence; never guess signatures from memory;
2. **Criteria**: which test, which command, and what threshold counts as passing. "Should be fine" is not a criterion;
3. **Rollback path**: how to revert this change on its own.

## 6. Any Violation Is an Incident

- Revert the entire batch to the commit before authorization (do not patch piecemeal);
- Record "unauthorized backend change + impact surface" in the handoff notes;
- If it already entered deliverables: rebuild, re-verify hash, and redeploy.

## 7. Machine Gate

```powershell
powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1            # Report only
powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1 -Fail      # Exit 1 on violation (for CI)
```

If CI goes red, the red output contains the full text of this file — that is not noise, that is the answer.

## 8. Why This Lock Exists (For Anyone Who Finds It Annoying Later)

> **2026-10-31 User Directive: Reinforce the mental imprint.** The marker is fixed as **`【NOSTEPANYMORE】`** — upon seeing it, any AI must
> immediately stop write operations and ask the user, without deciding on its own that "this time is special." Below is how the lock came to be.

During the 2026-10-31 merge, the presentation-layer line rearranged the **physics step host** for its own new feature (switching the timebase to a piecewise-linear clock,
splitting stepping into partials, routing state through a preview copy), enabled by default everywhere. They said they "didn't touch physics" — **the formulas indeed didn't change,
but the scaffolding physics ran on was replaced.** Result: 24 conflict blocks across 5 files, 7 red field contracts, plus a real bug where "an RCS-only ship
silently fails to burn" (that bug was our own, but it was their tests that surfaced it).

**Conclusion: In a system with a shared host, "I only touched my own part" does not hold.** So the rule must rest on "who may touch which section,"
not on "what someone intended to change."
