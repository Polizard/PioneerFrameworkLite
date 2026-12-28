> [English Translation](#english-translation)

# PioneerFramework 构建说明

本文说明如何在本机编译本模组。依赖都放在项目内的 `Libs` 里，不依赖每个人电脑上的 Steam 安装路径。

## 环境要求

- Visual Studio 2022（或带 MSBuild 的 Build Tools）
- .NET Framework 4.8 开发包（Target Framework）
- 本机已安装对应版本的 RimWorld（用于从游戏目录拷贝依赖 DLL）

打开工程请用：

- `Source/PioneerFramework/PioneerFramework.sln`

## 依赖放在哪里

编译引用统一走 `Libs`，路径写在 `PioneerFramework.csproj` 里，都是相对路径。

当前需要这些文件：

| 路径 | 用途 |
|---|---|
| `Libs/0Harmony/0Harmony.dll` | Harmony 补丁 |
| `Libs/RimWorld/Assembly-CSharp.dll` | 游戏主程序集 |
| `Libs/Unity/UnityEngine.dll` | Unity 基础 |
| `Libs/Unity/UnityEngine.CoreModule.dll` | Unity 核心 |
| `Libs/Unity/UnityEngine.IMGUIModule.dll` | IMGUI |
| `Libs/Unity/UnityEngine.TextRenderingModule.dll` | 文字渲染 |
| `Libs/Unity/UnityEngine.InputLegacyModule.dll` | 旧版输入模块 |
| `Libs/Unity/UnityEngine.PhysicsModule.dll` | 物理（碰撞体 / Raycast 等） |

游戏相关 DLL 从这里拷：

`\<你的 RimWorld 安装目录\>\RimWorldWin64_Data\Managed\`

`0Harmony.dll` 从 Harmony 模组的 `Assemblies` 目录拷，或沿用团队已准备好的那份。

注意：

- 游戏更新后，若编译或运行异常，优先用当前游戏的 Managed 重新覆盖 `Libs/RimWorld` 与 `Libs/Unity`。
- 以后要加新依赖，放在 `Libs/<包名>/` 下，并在 csproj 里用相对路径引用；不要写本机绝对路径。
- `Private=False`，编译产物不会把依赖 DLL 再复制进输出目录。

## 怎么编译

任选一种即可：

1. Visual Studio：打开 `PioneerFramework.sln`，选 Debug 或 Release，生成解决方案。
2. 命令行（示例）：

```bat
msbuild PioneerFramework.csproj /p:Configuration=Debug
```

Debug 与 Release 的输出目录相同：

- `1.6/Assemblies/PioneerFramework.dll`

也就是模组根目录下的 `1.6/Assemblies/`。编完一般不用再手动拷贝，游戏加载该模组时会直接读这里。

同目录可能生成 `PioneerFramework.pdb`（调试符号）。本地调试可以留着；以后建仓库时建议忽略 `*.pdb`，不要提交。

## 目录约定（和编译相关的部分）

```
Source/PioneerFramework/
├── Libs/                     编译依赖（不要删）
├── Base/ Combat/ Ships3D/ …  业务源码
├── DesignNotes/              设计文档与统筹计划（见「设计文档在哪」）
├── Properties/
├── PioneerFramework.csproj
├── PioneerFramework.sln
└── README_build.md           本说明
```

模组运行时内容在仓库/模组根的 `About/`、`1.6/` 等目录；本文件只覆盖「怎么把 C# 编成 DLL」。

## 设计文档在哪

设计与计划文档统一放在 `DesignNotes/` 目录下，按需阅读：

- [MasterPlan.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/MasterPlan.md) — **统筹计划，建议从这里开始**：项目进度的唯一入口，记录每项工作「做到哪一步、接下来做什么」，并链接到各篇设计文档
- [PioneerFramework-Design-and-Plan.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/PioneerFramework-Design-and-Plan.md) — 项目总设计：模块架构、Phase 规划、扩展接口、性能规范
- [Architecture-Audit-20260726.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/Architecture-Audit-20260726.md) — 架构审计问题清单与修复优先级
- [Space-Combat-System-Design-Approach.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/Space-Combat-System-Design-Approach.md) — 战斗系统详细设计
- [3D-Ship-System-Technical-Approach.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/3D-Ship-System-Technical-Approach.md) — 飞船装配系统技术思路
- [ToDoList.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/ToDoList.md) — 战斗系统改造专项执行清单

先读 MasterPlan.md 了解全貌，需要具体细节时再跳转到对应的设计文档。

## 常见问题

**Libs 缺文件或路径不对**  
先对照上面的表格检查文件是否齐全，再确认 csproj 里的 `HintPath` 仍指向 `Libs\...`。

**换了电脑 / 换了 RimWorld 安装盘符**  
只要 `Libs` 完整，一般不用改工程。不要再把引用改回 `C:\Program Files\...` 这类绝对路径。

**不该放进工程目录的东西**  
`bin/`、`obj/`、`.vs/`、散落在 `Source` 根目录的游戏 DLL、无关的 `package.json` 等都不需要。依赖只保留在 `Libs` 里。

---

## English Translation

# PioneerFramework Build Instructions

This document explains how to compile this mod locally. All dependencies are placed inside the project's `Libs` folder and do not depend on each developer's Steam installation path.

## Requirements

- Visual Studio 2022 (or Build Tools with MSBuild)
- .NET Framework 4.8 Developer Pack (Target Framework)
- A local installation of the corresponding RimWorld version (used to copy dependency DLLs from the game directory)

To open the project, use:

- `Source/PioneerFramework/PioneerFramework.sln`

## Where Dependencies Are Located

All compile references point to `Libs` using relative paths specified in `PioneerFramework.csproj`.

The following files are currently required:

| Path | Purpose |
|---|---|
| `Libs/0Harmony/0Harmony.dll` | Harmony patching |
| `Libs/RimWorld/Assembly-CSharp.dll` | Main game assembly |
| `Libs/Unity/UnityEngine.dll` | Unity base |
| `Libs/Unity/UnityEngine.CoreModule.dll` | Unity core |
| `Libs/Unity/UnityEngine.IMGUIModule.dll` | IMGUI |
| `Libs/Unity/UnityEngine.TextRenderingModule.dll` | Text rendering |
| `Libs/Unity/UnityEngine.InputLegacyModule.dll` | Legacy input module |
| `Libs/Unity/UnityEngine.PhysicsModule.dll` | Physics (colliders / Raycast, etc.) |

Copy game-related DLLs from:

`\<your RimWorld install directory\>\RimWorldWin64_Data\Managed\`

Copy `0Harmony.dll` from the Harmony mod's `Assemblies` directory, or reuse the copy already prepared by the team.

Notes:

- After a game update, if compilation or runtime errors occur, first overwrite `Libs/RimWorld` and `Libs/Unity` with the current game's `Managed` DLLs.
- When adding new dependencies in the future, place them under `Libs/<package-name>/` and reference them in the `.csproj` using relative paths; do not use local absolute paths.
- `Private=False` is set so build outputs do not copy dependency DLLs into the output directory.

## How to Build

Choose either method:

1. Visual Studio: open `PioneerFramework.sln`, select Debug or Release, and build the solution.
2. Command line (example):

```bat
msbuild PioneerFramework.csproj /p:Configuration=Debug
```

Debug and Release share the same output directory:

- `1.6/Assemblies/PioneerFramework.dll`

This is `1.6/Assemblies/` under the mod root directory. After building, you generally do not need to copy it manually; the game loads the mod directly from here.

`PioneerFramework.pdb` (debug symbols) may also be generated in the same directory. You can keep it for local debugging; when setting up a repository, it is recommended to ignore `*.pdb` and not commit it.

## Directory Conventions (Build-Related Parts)

```
Source/PioneerFramework/
├── Libs/                     编译依赖（不要删）
├── Base/ Combat/ Ships3D/ …  业务源码
├── DesignNotes/              设计文档与统筹计划（见「设计文档在哪」）
├── Properties/
├── PioneerFramework.csproj
├── PioneerFramework.sln
└── README_build.md           本说明
```

Runtime mod content lives in `About/`, `1.6/`, and other directories at the repository/mod root; this document only covers how to compile the C# code into a DLL.

## Where Design Documents Are Located

Design and planning documents are kept under the `DesignNotes/` directory; read them as needed:

- [MasterPlan.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/MasterPlan.md) — **Master plan, recommended starting point**: the single entry point for project progress, recording where each task currently stands and what comes next, with links to each design document
- [PioneerFramework-Design-and-Plan.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/PioneerFramework-Design-and-Plan.md) — Overall project design: module architecture, Phase planning, extension interfaces, performance guidelines
- [Architecture-Audit-20260726.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/Architecture-Audit-20260726.md) — Architecture audit issue list and fix priorities
- [Space-Combat-System-Design-Approach.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/Space-Combat-System-Design-Approach.md) — Detailed combat system design
- [3D-Ship-System-Technical-Approach.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/3D-Ship-System-Technical-Approach.md) — Technical approach for the ship assembly system
- [ToDoList.md](../../../Source/PioneerFramework/DesignNotes/FullEditionArchive/ToDoList.md) — Combat system overhaul action checklist

Read `MasterPlan.md` first for the big picture, then jump to the corresponding design document when you need specific details.

## FAQ

**Missing files or wrong paths in `Libs`**  
First check that all files exist against the table above, then confirm that the `HintPath` entries in the `.csproj` still point to `Libs\...`.

**Changed computer / changed RimWorld drive letter**  
As long as `Libs` is complete, you generally do not need to modify the project. Do not change references back to absolute paths like `C:\Program Files\...`.

**Things that should not be placed in the project directory**  
`bin/`, `obj/`, `.vs/`, game DLLs scattered in the `Source` root, unrelated `package.json` files, etc. are not needed. Keep dependencies only inside `Libs`.
