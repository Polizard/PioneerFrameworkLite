> [English Translation](#english-translation)

# 后端变更授权申请草稿：国际化 Phases 2–4（`PFLocale` 与 UI 字符串外置）

> **状态：草稿（待后端负责人 `@Polizard` 签字确认）**

## 1. 目标

在 Phase 1（纯 XML `DefInjected` 补全与多语言校验参数化，已完成、零 C#/DLL 改动）基础上，继续完成：
- **Phase 2**：新增 `Source/PioneerFramework/Platform/Localization/PFLocale.cs`，并在 `PioneerFrameworkLiteMod.cs` 中添加动态扫描 `1.7/Languages/*` 的语言选项下拉框（`Auto` 默认跟随 RimWorld + 可选单模组覆盖）。
- **Phase 3**：将非锁定的玩家向 UI 字符串（`Presentation/`、`Platform/`、非锁定 `Gameplay/`、`World/`，共约 626 条）外置到 `1.7/Languages/{English,ChineseSimplified}/Keyed/*.xml`。
- **Phase 4**：将锁定目录中的玩家向 UI 窗口字符串（如 `Window_SpacecraftManagement.cs`、`Window_RocketAssembler.cs`）外置到 `Keyed/*.xml`（不改动任何物理步、时间基或状态提交逻辑）。

## 2. 涉及的后端锁路径

- `1.7/Assemblies/PioneerFrameworkLite.dll`（须使用精确 `.NET SDK 10.0.402` 重建并提交）
- `Source/PioneerFramework/Gameplay/GroundAssembly/Window_SpacecraftManagement.cs`（Phase 4，142 条 UI 字符串）
- `Source/PioneerFramework/Gameplay/GroundAssembly/Window_RocketAssembler.cs`（Phase 4，130 条 UI 字符串）
- （可选）`Gameplay/Combat/` 与 `PhysicsEngine/` 中玩家可见的状态/Gizmo 字符串（内部调试日志保持不动）

## 3. 证据 / 判据 / 回退

- **证据**：运行 `python tools/check_hardcoded_i18n.py` 可复现各模块硬编码中文统计。
- **判据**：
  - `python tools/validate_config.py` 通过（0 重复/空/缺失/占位符不匹配）
  - `dotnet test Source/PioneerFramework.Pure.Tests/PioneerFramework.Pure.Tests.csproj`（含新增 `PFLocaleTests`）全绿
  - `dotnet test Source/PioneerFramework.Tests/PioneerFramework.Tests.csproj` 全绿
  - `powershell -ExecutionPolicy Bypass -File tools/check-committed-dll.ps1` 与 `verify-deterministic.ps1` 通过
- **回退**：每个 Phase 独立提交；若游戏内发现缺失键或布局问题，直接 `git revert` 对应提交并重建交付 DLL。

---

## English Translation

# Draft Backend Change Authorization: Internationalization Phases 2–4 (`PFLocale` & UI String Externalization)

> **Status: DRAFT (Pending sign-off by backend owner `@Polizard`)**

## 1. Goal

Building on Phase 1 (pure XML `DefInjected` coverage and parameterized multi-locale validation; completed with zero C#/DLL changes):
- **Phase 2**: Add `Source/PioneerFramework/Platform/Localization/PFLocale.cs` and add a dynamically discovered locale selector dropdown in `PioneerFrameworkLiteMod.cs` (`Auto` following RimWorld by default, plus optional per-mod Keyed override scanning `1.7/Languages/*`).
- **Phase 3**: Externalize unlocked player-facing UI strings (`Presentation/`, `Platform/`, unlocked `Gameplay/`, `World/`; ~626 strings) to `1.7/Languages/{English,ChineseSimplified}/Keyed/*.xml`.
- **Phase 4**: Externalize player-facing UI window strings in locked folders (e.g., `Window_SpacecraftManagement.cs`, `Window_RocketAssembler.cs`) to `Keyed/*.xml` without modifying any physics step, timebase, or state-commit logic.

## 2. Backend-Locked Paths Touched

- `1.7/Assemblies/PioneerFrameworkLite.dll` (must be rebuilt and committed with exact `.NET SDK 10.0.402`)
- `Source/PioneerFramework/Gameplay/GroundAssembly/Window_SpacecraftManagement.cs` (Phase 4, 142 UI strings)
- `Source/PioneerFramework/Gameplay/GroundAssembly/Window_RocketAssembler.cs` (Phase 4, 130 UI strings)
- (Optional) player-visible status/gizmo strings in `Gameplay/Combat/` and `PhysicsEngine/` (internal debug logs untouched)

## 3. Evidence / Criteria / Rollback

- **Evidence**: Run `python tools/check_hardcoded_i18n.py` to reproduce module-by-module hardcoded CJK counts.
- **Criteria**:
  - `python tools/validate_config.py` passes (0 duplicate, empty, missing, or placeholder-mismatched keys)
  - `dotnet test Source/PioneerFramework.Pure.Tests/PioneerFramework.Pure.Tests.csproj` (including new `PFLocaleTests`) passes
  - `dotnet test Source/PioneerFramework.Tests/PioneerFramework.Tests.csproj` passes
  - `powershell -ExecutionPolicy Bypass -File tools/check-committed-dll.ps1` and `verify-deterministic.ps1` pass
- **Rollback**: Commit each phase separately; if any missing key or layout regression appears in-game, `git revert` that commit and rebuild the deliverable DLL.
