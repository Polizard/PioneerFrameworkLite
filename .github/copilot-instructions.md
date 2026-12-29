> [English Translation](#english-translation)

# GitHub Copilot 指令

## ⛔【NOSTEPANYMORE】后端锁（最高优先）

**后端** = 物理步 / 时间基 / 状态提交所在的代码：
`Source/PioneerFramework/PhysicsEngine/**`、`Gameplay/Combat/**`、`Gameplay/Launch/**`、
`Gameplay/Landing/**`、`Gameplay/GroundAssembly/**`、`World/Celestial/Adapters/Physics/**`、`1.7/Assemblies/**`。

**你要动后端 ⇒ 立刻停机，不许写任何文件：**

1. 停止一切写操作；
2. 输出 **`【NOSTEPANYMORE】`**；
3. 贴「我准备修改后端文件 <路径>，这需要后端负责人授权，请确认」；
4. 等用户回答。

禁止：先改再报告、"只改一行"、绕过检查、自己写授权文件、把后端改动藏进重命名。
拿不准是否属于后端 ⇒ 按后端处理，停下问。全文见 `BACKEND-LOCK.md`。

---

## English Translation

# GitHub Copilot Instructions

## ⛔【NOSTEPANYMORE】Backend Lock (Highest Priority)

**Backend** = code where physics step / timebase / state commit reside:
`Source/PioneerFramework/PhysicsEngine/**`, `Gameplay/Combat/**`, `Gameplay/Launch/**`,
`Gameplay/Landing/**`, `Gameplay/GroundAssembly/**`, `World/Celestial/Adapters/Physics/**`, `1.7/Assemblies/**`.

**If you need to touch the backend ⇒ stop immediately and do not write any files:**

1. Stop all write operations;
2. Output **`【NOSTEPANYMORE】`**;
3. Paste: "I am about to modify backend file `<path>`. This requires backend owner authorization. Please confirm.";
4. Wait for the user's answer.

Forbidden: edit first and report later, "just one line", bypassing checks, writing authorization files yourself, hiding backend changes inside renames.
Unsure whether something belongs to the backend ⇒ treat it as backend, stop and ask. See `BACKEND-LOCK.md` for the full text.
