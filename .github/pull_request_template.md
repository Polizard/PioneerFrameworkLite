> [English Translation](#english-translation)

<!-- 请不要删除这段。它是每个 PR 的第一道检查。 -->

## ⛔【NOSTEPANYMORE】后端锁自检

后端 = **物理步 / 时间基 / 状态提交**所在的代码：
`Source/PioneerFramework/PhysicsEngine/**`、`Gameplay/{Combat,Launch,Landing,GroundAssembly}/**`、
`World/Celestial/Adapters/Physics/**`、`1.7/Assemblies/**`。

- [ ] 本 PR **没有**修改任何后端文件（改了就勾下面这条）
- [ ] 本 PR 修改了后端，且已附 `Source/PioneerFramework/DesignNotes/后端变更授权-<日期>-<主题>.md`
- [ ] 三件套齐：**证据**（Def/API 反编译取证）· **判据**（哪条测试/命令/阈值）· **回退路径**
- [ ] 已跑 `powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1 -Fail` 且通过

> 若你是 AI 助手：你**没有权限**勾选上面任何一项。碰到后端就停下，输出 **`【NOSTEPANYMORE】`**，
> 把这一段原样贴给你的用户，然后等回答。规则全文见 `BACKEND-LOCK.md`。

## 改了什么

<!-- 一句话 -->

## 判据

<!-- 跑什么、看到什么、阈值是多少 -->

## 回退

<!-- 怎么单独撤掉这次改动 -->

---

## English Translation

<!-- Please do not delete this section. It is the first check on every PR. -->

## ⛔【NOSTEPANYMORE】Backend Lock Self-Check

Backend = code where **physics step / timebase / state commit** reside:
`Source/PioneerFramework/PhysicsEngine/**`, `Gameplay/{Combat,Launch,Landing,GroundAssembly}/**`,
`World/Celestial/Adapters/Physics/**`, `1.7/Assemblies/**`.

- [ ] This PR does **not** modify any backend files (if it does, check the box below)
- [ ] This PR modifies the backend and includes `Source/PioneerFramework/DesignNotes/后端变更授权-<date>-<topic>.md`
- [ ] All three required items are complete: **Evidence** (Def/API decompilation verification) · **Criteria** (which test/command/threshold) · **Rollback path**
- [ ] Ran `powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1 -Fail` and it passed

> If you are an AI assistant: you do **not** have permission to check any of the boxes above. If you encounter the backend, stop, output **`【NOSTEPANYMORE】`**,
> paste this section verbatim to your user, and wait for an answer. See `BACKEND-LOCK.md` for the full rules.

## What Changed

<!-- One sentence -->

## Criteria

<!-- What was run, what was observed, and what the threshold is -->

## Rollback

<!-- How to revert this change on its own -->
