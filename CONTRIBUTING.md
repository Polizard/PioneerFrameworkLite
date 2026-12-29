> [English Translation](#english-translation)

# 贡献指南

感谢你参与 PioneerFrameworkLite（PFL）开发。

## ⛔【NOSTEPANYMORE】先读这个：后端锁（BACKEND LOCK）

**后端 = 物理步 / 时间基 / 状态提交所在的代码**（`Source/PioneerFramework/PhysicsEngine/**`、`Gameplay/Combat/**`、
`Gameplay/Launch/**`、`Gameplay/Landing/**`、`Gameplay/GroundAssembly/**`、`World/Celestial/Adapters/Physics/**`、`1.7/Assemblies/**`）。

- 未经 `Source/PioneerFramework/DesignNotes/后端变更授权-*.md` 明确授权，**后端代码一个字节都不许动**；
- 改后端必须带**证据 + 判据 + 回退路径**；
- **AI 助手只提方案**（补丁 / 影响面 / 判据建议），落盘与提交由后端负责人执行；
- **AI 碰到后端 ⇒ 立即停止一切写操作，输出 `【NOSTEPANYMORE】`，贴「我准备修改后端文件 <路径>，
  这需要后端负责人授权，请确认是否要我改」，然后等回答。不回就不做**；
- 拿不准某个文件算不算后端 ⇒ **按后端处理，停下问，不许猜**；
- 违反 = 事故：整批回退 + 交接件登记。

全文见 [BACKEND-LOCK.md](BACKEND-LOCK.md)。机器检查：

```powershell
powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1            # 只报告
powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1 -Fail      # 违规时 exit 1（CI 已在 PR 上启用）
```


## 开发环境

- Windows（RimWorld 1.7 目标为 .NET 10）
- .NET SDK **10.0.402（精确版本 —— `global.json` 为 `rollForward: disable`，装别的版本会直接报错）**
- 推荐 Visual Studio 2022 或 VS Code + C# Dev Kit

## 常用命令

```powershell
# 一键验证（推荐）：镜像 CI 全流程 —— Debug 构建 + 纯数学测试 + 游戏集成测试 +
# Def/XML 校验 + 已提交资源存在性 + Release 确定性构建 + 重建并校验已提交 DLL。
# 退出码 0 = 全绿；任何一步失败打印 [FAIL] 并返回 1。
powershell -ExecutionPolicy Bypass -File tools/test-all.ps1

# 可选开关：-SkipConfig -SkipDeterminism -NoDllRebuild
#           -WarningDiff（额外用 HEAD 的临时 worktree 比对警告类别，确认本次改动没引入新警告）

# 构建
dotnet build Source/PioneerFramework/PioneerFramework.csproj -c Debug

# 运行游戏集成测试（net10.0）
dotnet test Source/PioneerFramework.Tests/PioneerFramework.Tests.csproj

# 运行纯数学测试（net10.0）
dotnet test Source/PioneerFramework.Pure.Tests/PioneerFramework.Pure.Tests.csproj

# 重建并提交 DLL
powershell -ExecutionPolicy Bypass -File tools/rebuild-dll.ps1

# 校验已提交 DLL 与 Release 构建一致
powershell -ExecutionPolicy Bypass -File tools/check-committed-dll.ps1
```

## 代码风格

- C# 使用 `LangVersion 12.0`，主工程启用 nullable。
- 保持 `Source/PioneerFramework/Libs/` 作为唯一依赖目录，不引用本机绝对路径。
- 轨道 / 数学逻辑优先放入纯 C# 核，便于单元测试。
- 修改 Defs 时同步更新 `tools/validate_config.py` 覆盖的校验规则。

本地地图配方、模块注册与宿主边界见 [本地地图生成 API](Source/PioneerFramework/MapGeneration/API/README.md)。

## 测试要求

- 修改纯数学逻辑时，在 `Source/PioneerFramework.Pure.Tests` 补充/更新测试。
- 修改 RimWorld 集成逻辑时，在 `Source/PioneerFramework.Tests` 补充/更新测试。
- 提交前本地运行两个测试项目，确保全部通过。

## PR 流程

1. 从最新 `master` 创建功能分支。
2. 小步提交，每个提交只做一件事。
3. 如果修改了 C#，确保重新生成 `1.7/Assemblies/PioneerFrameworkLite.dll` 并提交。
4. 推送分支并创建 Pull Request。
5. CI 全绿后由维护者 review 合并。

## DLL 提交约定

`1.7/Assemblies/PioneerFrameworkLite.dll` 是已提交二进制，CI 会校验它必须等于固定 SDK 的 Release 构建结果。

✅ **输出路径按配置分离（2026-09-14 起）**：`PioneerFramework.csproj` 的 `OutputPath` 现在
Release → `1.7/Assemblies/`、Debug → 项目内 `bin/`（被 `.gitignore` 忽略）。因此
**Debug 构建（含 `dotnet test`）在结构上不可能再覆盖已提交的 DLL**——以前需要靠"最后跑一次
`rebuild-dll.ps1`"来兜的坑已经不存在了。改完 C# 后仍需重建并提交 Release DLL（那是交付物本身）。

要在**游戏内跑 Debug 版**（带行号的 `.pdb`）时，显式指定输出目录即可（opt-in，不是默认）：

```powershell
dotnet build Source/PioneerFramework/PioneerFramework.csproj -c Debug -p:OutputPath=../../1.7/Assemblies/
```

提交 DLL 前请使用：

```powershell
powershell -ExecutionPolicy Bypass -File tools/rebuild-dll.ps1
```

不要手动替换 DLL。

---

## English Translation

# Contributing Guide

Thank you for contributing to PioneerFrameworkLite (PFL).

## ⛔【NOSTEPANYMORE】Read This First: Backend Lock (BACKEND LOCK)

**Backend = code where physics step / timebase / state commit reside** (`Source/PioneerFramework/PhysicsEngine/**`, `Gameplay/Combat/**`,
`Gameplay/Launch/**`, `Gameplay/Landing/**`, `Gameplay/GroundAssembly/**`, `World/Celestial/Adapters/Physics/**`, `1.7/Assemblies/**`).

- Without explicit authorization in `Source/PioneerFramework/DesignNotes/后端变更授权-*.md`, **not a single byte of backend code may be touched**;
- Changing the backend must include **Evidence + Criteria + Rollback path**;
- **AI assistants only propose solutions** (patches / impact surface / criteria suggestions); writing to disk and committing are performed by the backend owner;
- **When an AI encounters the backend ⇒ immediately stop all write operations, output `【NOSTEPANYMORE】`, paste "I am about to modify backend file `<path>`. This requires backend owner authorization. Please confirm whether you want me to change it.", and wait for an answer. If no reply, do nothing**;
- Unsure whether a file counts as backend ⇒ **treat it as backend, stop and ask, do not guess**;
- Violation = incident: revert the entire batch + record in handoff notes.

See [BACKEND-LOCK.md](BACKEND-LOCK.md) for the full text. Machine check:

```powershell
powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1            # Report only
powershell -ExecutionPolicy Bypass -File tools/check-backend-lock.ps1 -Fail      # Exit 1 on violation (enabled on PRs in CI)
```


## Development Environment

- Windows (RimWorld 1.7 targets .NET 10)
- .NET SDK **10.0.402 (exact version — `global.json` uses `rollForward: disable`; installing another version will error immediately)**
- Recommended: Visual Studio 2022 or VS Code + C# Dev Kit

## Common Commands

```powershell
# One-click verification (recommended): mirrors the full CI flow — Debug build + pure math tests + game integration tests +
# Def/XML validation + committed asset existence + Release determinism build + rebuild and verify committed DLL.
# Exit code 0 = all green; if any step fails it prints [FAIL] and returns 1.
powershell -ExecutionPolicy Bypass -File tools/test-all.ps1

# Optional switches: -SkipConfig -SkipDeterminism -NoDllRebuild
#                    -WarningDiff (also compares warning categories using a temporary worktree at HEAD to confirm no new warnings were introduced)

# Build
dotnet build Source/PioneerFramework/PioneerFramework.csproj -c Debug

# Run game integration tests (net10.0)
dotnet test Source/PioneerFramework.Tests/PioneerFramework.Tests.csproj

# Run pure math tests (net10.0)
dotnet test Source/PioneerFramework.Pure.Tests/PioneerFramework.Pure.Tests.csproj

# Rebuild and commit DLL
powershell -ExecutionPolicy Bypass -File tools/rebuild-dll.ps1

# Verify committed DLL matches Release build
powershell -ExecutionPolicy Bypass -File tools/check-committed-dll.ps1
```

## Code Style

- C# uses `LangVersion 12.0`, and nullable is enabled in the main project.
- Keep `Source/PioneerFramework/Libs/` as the sole dependency directory; do not reference local absolute paths.
- Prefer putting orbital / math logic in the pure C# core for easier unit testing.
- When modifying Defs, update the validation rules covered by `tools/validate_config.py` at the same time.

For local map recipes, module registration, and host boundaries, see [Local Map Generation API](Source/PioneerFramework/MapGeneration/API/README.md).

## Testing Requirements

- When modifying pure math logic, add/update tests in `Source/PioneerFramework.Pure.Tests`.
- When modifying RimWorld integration logic, add/update tests in `Source/PioneerFramework.Tests`.
- Run both test projects locally before committing and ensure all tests pass.

## PR Workflow

1. Create a feature branch from the latest `master`.
2. Make small commits, each doing one thing.
3. If you modified C#, regenerate `1.7/Assemblies/PioneerFrameworkLite.dll` and commit it.
4. Push the branch and create a Pull Request.
5. After CI is all green, a maintainer will review and merge.

## DLL Commit Convention

`1.7/Assemblies/PioneerFrameworkLite.dll` is a committed binary, and CI verifies that it matches the Release build output from the pinned SDK.

✅ **Output paths separated by configuration (since 2026-09-14)**: `OutputPath` in `PioneerFramework.csproj` now sends
Release → `1.7/Assemblies/` and Debug → project-local `bin/` (ignored by `.gitignore`). Therefore,
**Debug builds (including `dotnet test`) are structurally incapable of overwriting the committed DLL** — the old pitfall of needing to "run
`rebuild-dll.ps1` one last time" no longer exists. After editing C#, you still need to rebuild and commit the Release DLL (that is the deliverable itself).

To run a **Debug build in-game** (with line-numbered `.pdb`), explicitly specify the output directory (opt-in, not default):

```powershell
dotnet build Source/PioneerFramework/PioneerFramework.csproj -c Debug -p:OutputPath=../../1.7/Assemblies/
```

Before committing the DLL, run:

```powershell
powershell -ExecutionPolicy Bypass -File tools/rebuild-dll.ps1
```

Do not replace the DLL manually.
