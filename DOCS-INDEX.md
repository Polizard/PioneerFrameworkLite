> [English Translation](#english-translation)

# 文档索引与路径迁移映射（DOCS-INDEX）

本仓库已完成非英文目录与文件名的英文化迁移，并为全部中文文档追加了英文译文（`## English Translation`）。
保留本索引以确保 Git 历史、上游 PR 及受 `BACKEND-LOCK.md` 保护的 C# 注释中的旧路径均可快速定位。

## 目录重命名（7 项）

| 旧路径（Legacy Chinese Path） | 新路径（English Path） |
| --- | --- |
| `PF完整版备料/Source/PioneerFramework/DesignNotes/已弃置/` | `archive/pf-full-edition-staging` (git tag) |
| `PF完整版备料/` | `archive/pf-full-edition-staging` (git tag; removed from working tree) |
| `1.6时代MD文档/` | `docs/archive/1.6/` |
| `1.7时代MD文档/` | `docs/guides/` |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/` | `Source/PioneerFramework/DesignNotes/FullEditionArchive/` |
| `Source/PioneerFramework/DesignNotes/已弃置/` | `Source/PioneerFramework/DesignNotes/Deprecated/` |
| `Source/已弃置/` | `Source/Deprecated/` |

## 文件重命名（73 项）

| 旧路径（Legacy Chinese Path） | 新路径（English Path） |
| --- | --- |
| `1.7迁移计划-20261013.md` | [1.7-Migration-Plan-20261013.md](docs/plans/1.7-Migration-Plan-20261013.md) |
| `数学核心NET10优化计划-20261013.md` | [MathCore-NET10-Optimization-Plan-20261013.md](docs/plans/MathCore-NET10-Optimization-Plan-20261013.md) |
| `项目现代化总纲-20261013.md` | [Project-Modernization-MasterPlan-20261013.md](docs/plans/Project-Modernization-MasterPlan-20261013.md) |
| `Source/TopologyLab/算法与推演.md` | [Algorithms-and-Derivations.md](Source/TopologyLab/Algorithms-and-Derivations.md) |
| `Source/已弃置/PFViewTiles-近档分格-20261010.cs` | [PFViewTiles-NearTierTiling-20261010.cs](Source/Deprecated/PFViewTiles-NearTierTiling-20261010.cs) |
| `1.6时代MD文档/MJ移植融合优化计划-20260926.md` | [MJ-Port-Integration-Optimization-Plan-20260926.md](docs/archive/1.6/MJ-Port-Integration-Optimization-Plan-20260926.md) |
| `1.6时代MD文档/PFView与视觉-修缮方案-20261002.md` | [PFView-and-Visuals-Remediation-Plan-20261002.md](docs/archive/1.6/PFView-and-Visuals-Remediation-Plan-20261002.md) |
| `1.6时代MD文档/代码审查-20260912-38a5b59.md` | [Code-Review-20260912-38a5b59.md](docs/archive/1.6/Code-Review-20260912-38a5b59.md) |
| `1.6时代MD文档/审查修复计划2026-09-14.md` | [Review-Remediation-Plan-20260914.md](docs/archive/1.6/Review-Remediation-Plan-20260914.md) |
| `1.6时代MD文档/性能优化待办2026-09-09.md` | [Performance-Optimization-Todo-20260909.md](docs/archive/1.6/Performance-Optimization-Todo-20260909.md) |
| `1.6时代MD文档/性能待办-主线程停顿-20261001.md` | [Performance-Todo-MainThread-Stalls-20261001.md](docs/archive/1.6/Performance-Todo-MainThread-Stalls-20261001.md) |
| `1.6时代MD文档/最终计划-20260926.md` | [Final-Plan-20260926.md](docs/archive/1.6/Final-Plan-20260926.md) |
| `1.6时代MD文档/玩家向-先驱框架Lite总览-20261006.md` | [Player-Guide-PioneerFrameworkLite-Overview-20261006.md](docs/archive/1.6/Player-Guide-PioneerFrameworkLite-Overview-20261006.md) |
| `1.6时代MD文档/航天器地面建设与发射流程设计v1.md` | [Spacecraft-Ground-Construction-and-Launch-Flow-v1.md](docs/archive/1.6/Spacecraft-Ground-Construction-and-Launch-Flow-v1.md) |
| `1.6时代MD文档/视觉与玩家交互-现状与开工-20261012.md` | [Visuals-and-Player-Interaction-Status-20261012.md](docs/archive/1.6/Visuals-and-Player-Interaction-Status-20261012.md) |
| `DesignNotes/NPC-AI-策划骨架-20261009.md` | [NPC-AI-Design-Skeleton-20261009.md](docs/plans/NPC-AI-Design-Skeleton-20261009.md) |
| `DesignNotes/【RUSH】后端补完计划202611021903.md` | [RUSH-Backend-Completion-Plan-202611021903.md](docs/plans/RUSH-Backend-Completion-Plan-202611021903.md) |
| `DesignNotes/【RUSH】性能优化计划202611021857.md` | [RUSH-Performance-Optimization-Plan-202611021857.md](docs/plans/RUSH-Performance-Optimization-Plan-202611021857.md) |
| `DesignNotes/多part优化计划-20261018.md` | [MultiPart-Optimization-Plan-20261018.md](docs/plans/MultiPart-Optimization-Plan-20261018.md) |
| `DesignNotes/碰撞性能对照-20261019.md` | [Collision-Performance-Comparison-20261019.md](docs/plans/Collision-Performance-Comparison-20261019.md) |
| `Source/PioneerFramework/DesignNotes/2026-08-21-发射入轨与存档完善归档.md` | [2026-08-21-Launch-Orbit-and-Save-Archive.md](Source/PioneerFramework/DesignNotes/2026-08-21-Launch-Orbit-and-Save-Archive.md) |
| `Source/PioneerFramework/DesignNotes/LA-14实施计划.md` | [LA-14-Implementation-Plan.md](Source/PioneerFramework/DesignNotes/LA-14-Implementation-Plan.md) |
| `Source/PioneerFramework/DesignNotes/Lite规划-20260808.md` | [Lite-Roadmap-20260808.md](Source/PioneerFramework/DesignNotes/Lite-Roadmap-20260808.md) |
| `Source/PioneerFramework/DesignNotes/PFL闭环规划-20260810.md` | [PFL-ClosedLoop-Plan-20260810.md](Source/PioneerFramework/DesignNotes/PFL-ClosedLoop-Plan-20260810.md) |
| `Source/PioneerFramework/DesignNotes/后端变更授权-20261111-曲面姿态与自转.md` | [backend-change-auth-20261111-surface-attitude-and-spin.md](Source/PioneerFramework/DesignNotes/backend-change-auth-20261111-surface-attitude-and-spin.md) |
| `Source/PioneerFramework/DesignNotes/定向能炮塔设计-20260829.md` | [Directed-Energy-Turret-Design-20260829.md](Source/PioneerFramework/DesignNotes/Directed-Energy-Turret-Design-20260829.md) |
| `Source/PioneerFramework/DesignNotes/导弹系统设计-20260830.md` | [Missile-System-Design-20260830.md](Source/PioneerFramework/DesignNotes/Missile-System-Design-20260830.md) |
| `Source/PioneerFramework/DesignNotes/操舵与推进朝向设计-20260829.md` | [Steering-and-Thrust-Orientation-Design-20260829.md](Source/PioneerFramework/DesignNotes/Steering-and-Thrust-Orientation-Design-20260829.md) |
| `Source/PioneerFramework/DesignNotes/星座组网系统设计-20260828.md` | [Constellation-Networking-Design-20260828.md](Source/PioneerFramework/DesignNotes/Constellation-Networking-Design-20260828.md) |
| `Source/PioneerFramework/DesignNotes/火箭发射设计-20260831.md` | [Rocket-Launch-Design-20260831.md](Source/PioneerFramework/DesignNotes/Rocket-Launch-Design-20260831.md) |
| `Source/PioneerFramework/DesignNotes/炮塔定位机设计-20260819.md` | [Turret-Positioner-Design-20260819.md](Source/PioneerFramework/DesignNotes/Turret-Positioner-Design-20260819.md) |
| `Source/PioneerFramework/DesignNotes/炮塔实现记录-20260819.md` | [Turret-Implementation-Log-20260819.md](Source/PioneerFramework/DesignNotes/Turret-Implementation-Log-20260819.md) |
| `Source/PioneerFramework/DesignNotes/统一发射方式管理规划.md` | [Unified-Launch-Method-Management-Plan.md](Source/PioneerFramework/DesignNotes/Unified-Launch-Method-Management-Plan.md) |
| `Source/PioneerFramework/DesignNotes/航天器管理界面-前端UI实现归档.md` | [Spacecraft-Management-UI-Frontend-Archive.md](Source/PioneerFramework/DesignNotes/Spacecraft-Management-UI-Frontend-Archive.md) |
| `Source/PioneerFramework/DesignNotes/航天器管理界面-视觉风格规划.md` | [Spacecraft-Management-UI-Visual-Style-Plan.md](Source/PioneerFramework/DesignNotes/Spacecraft-Management-UI-Visual-Style-Plan.md) |
| `Source/PioneerFramework/DesignNotes/航天器管理界面实施计划.md` | [Spacecraft-Management-UI-Implementation-Plan.md](Source/PioneerFramework/DesignNotes/Spacecraft-Management-UI-Implementation-Plan.md) |
| `Source/PioneerFramework/DesignNotes/航天器管理界面规划-brainstorm.md` | [Spacecraft-Management-UI-Brainstorm.md](Source/PioneerFramework/DesignNotes/Spacecraft-Management-UI-Brainstorm.md) |
| `Source/PioneerFramework/DesignNotes/跳帮系统设计-20260824.md` | [Boarding-System-Design-20260824.md](Source/PioneerFramework/DesignNotes/Boarding-System-Design-20260824.md) |
| `Source/PioneerFramework/DesignNotes/交接-P0开工前-20260918.md` | [Handoff-20260918-Pre-P0-Kickoff.md](Source/PioneerFramework/DesignNotes/Handoff-20260918-Pre-P0-Kickoff.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260921-交会回归与下一步.md` | [Handoff-20260921-Rendezvous-Regression-and-NextSteps.md](Source/PioneerFramework/DesignNotes/Handoff-20260921-Rendezvous-Regression-and-NextSteps.md) |
| `Source/PioneerFramework/DesignNotes/交接-MJ移植剩余工作-20260922.md` | [Handoff-20260922-MJ-Port-Remaining-Work.md](Source/PioneerFramework/DesignNotes/Handoff-20260922-MJ-Port-Remaining-Work.md) |
| `Source/PioneerFramework/DesignNotes/交接-Map飞船-对接降落起飞分离-20260926.md` | [Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md](Source/PioneerFramework/DesignNotes/Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260928-批4完成与批5开工.md` | [Handoff-20260928-Batch4-Done-Batch5-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20260928-Batch4-Done-Batch5-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260928-批5完成与批6开工.md` | [Handoff-20260928-Batch5-Done-Batch6-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20260928-Batch5-Done-Batch6-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260930-批6S1完成与S2开工.md` | [Handoff-20260930-Batch6-S1-Done-S2-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20260930-Batch6-S1-Done-S2-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260930-批6S2完成与S3开工.md` | [Handoff-20260930-Batch6-S2-Done-S3-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20260930-Batch6-S2-Done-S3-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261001-批6批7全完与终端交会落地.md` | [Handoff-20261001-Batch6-7-Done-Terminal-Rendezvous.md](Source/PioneerFramework/DesignNotes/Handoff-20261001-Batch6-7-Done-Terminal-Rendezvous.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261006-大气层定案与L1开工.md` | [Handoff-20261006-Atmosphere-Finalized-L1-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20261006-Atmosphere-Finalized-L1-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261008-大气层L1收官与控制台UI.md` | [Handoff-20261008-Atmosphere-L1-Done-Console-UI.md](Source/PioneerFramework/DesignNotes/Handoff-20261008-Atmosphere-L1-Done-Console-UI.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261012-渲染线-背景相机日月星与PFView烘焙统一.md` | [Handoff-20261012-Rendering-BgCamera-Celestials-PFViewBake.md](Source/PioneerFramework/DesignNotes/Handoff-20261012-Rendering-BgCamera-Celestials-PFViewBake.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261012-电子战全链收官与交互装门.md` | [Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md](Source/PioneerFramework/DesignNotes/Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261014-1.7主线切net10与现代化开工.md` | [Handoff-20261014-1.7-Mainline-NET10-Modernization-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20261014-1.7-Mainline-NET10-Modernization-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261016-现代化收官-反射清理与渲染合批.md` | [Handoff-20261016-Modernization-Done-Reflection-Batching.md](Source/PioneerFramework/DesignNotes/Handoff-20261016-Modernization-Done-Reflection-Batching.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261017-多part碰撞与角动量收官.md` | [Handoff-20261017-MultiPart-Collision-AngularMomentum-Done.md](Source/PioneerFramework/DesignNotes/Handoff-20261017-MultiPart-Collision-AngularMomentum-Done.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261021-多part碰撞性能与配对完备性.md` | [Handoff-20261021-MultiPart-Collision-Perf-PairCompleteness.md](Source/PioneerFramework/DesignNotes/Handoff-20261021-MultiPart-Collision-Perf-PairCompleteness.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261022-部件功能化数据层落地.md` | [Handoff-20261022-Part-Functional-DataLayer-Landed.md](Source/PioneerFramework/DesignNotes/Handoff-20261022-Part-Functional-DataLayer-Landed.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261028-控制层收敛与规划门面.md` | [Handoff-20261028-ControlLayer-Convergence-PlannerFacade.md](Source/PioneerFramework/DesignNotes/Handoff-20261028-ControlLayer-Convergence-PlannerFacade.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261029-并联引擎与设计门.md` | [Handoff-20261029-Parallel-Engines-and-DesignGate.md](Source/PioneerFramework/DesignNotes/Handoff-20261029-Parallel-Engines-and-DesignGate.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261030-问题登记.md` | [Handoff-20261030-Issue-Register.md](Source/PioneerFramework/DesignNotes/Handoff-20261030-Issue-Register.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261031-出生协议定案.md` | [Handoff-20261031-Birth-Protocol-Finalized.md](Source/PioneerFramework/DesignNotes/Handoff-20261031-Birth-Protocol-Finalized.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261031-合并落地.md` | [Handoff-20261031-Merge-Landed.md](Source/PioneerFramework/DesignNotes/Handoff-20261031-Merge-Landed.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261031-类重组批1.md` | [Handoff-20261031-Class-Reorg-Batch1.md](Source/PioneerFramework/DesignNotes/Handoff-20261031-Class-Reorg-Batch1.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261101-类重组现场.md` | [Handoff-20261101-Class-Reorg-InProgress.md](Source/PioneerFramework/DesignNotes/Handoff-20261101-Class-Reorg-InProgress.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261104-行星际SOI与换系落地.md` | [Handoff-20261104-Interplanetary-SOI-FrameSwitch-Landed.md](Source/PioneerFramework/DesignNotes/Handoff-20261104-Interplanetary-SOI-FrameSwitch-Landed.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261119-行星际转移未完善.md` | [Handoff-20261119-Interplanetary-Transfer-Incomplete.md](Source/PioneerFramework/DesignNotes/Handoff-20261119-Interplanetary-Transfer-Incomplete.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/3D飞船系统-技术思路.md` | [3D-Ship-System-Technical-Approach.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/3D-Ship-System-Technical-Approach.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/PioneerFramework设计与计划.md` | [PioneerFramework-Design-and-Plan.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/PioneerFramework-Design-and-Plan.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/全项目类图.md` | [Project-Wide-Class-Diagram.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Project-Wide-Class-Diagram.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/太空战斗性能优化-审计清单.md` | [Space-Combat-Perf-Optimization-Audit-Checklist.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Space-Combat-Perf-Optimization-Audit-Checklist.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/太空战斗系统-设计思路.md` | [Space-Combat-System-Design-Approach.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Space-Combat-System-Design-Approach.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/性能优化-脑洞与经验合集.md` | [Performance-Optimization-Ideas-and-Lessons.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Performance-Optimization-Ideas-and-Lessons.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/架构审计-20260726.md` | [Architecture-Audit-20260726.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Architecture-Audit-20260726.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/飞船部件数据结构-体系化设计.md` | [Ship-Part-DataStructures-Systematic-Design.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Ship-Part-DataStructures-Systematic-Design.md) |

## 已去重归档（13 项）

`PF-FullEdition-Staging/Source/PioneerFramework/DesignNotes/` 下原有的 13 份文档与主工程归档逐字节一致，已替换为指针索引：
`archive/pf-full-edition-staging` (git tag)。

## 双格式共存说明

- `tools/check-backend-lock.ps1` 同时接受 `backend-change-auth-*` 与 `后端变更授权-*`。
- `.gitignore` 同时允许 `Handoff-*.md` / `交接-*.md` 以及 `backend-change-auth-*.md` / `后端变更授权-*.md`。
- `tools/validate_config.py` 与 `tools/SwitchModernizer/Program.cs` 同时跳过 `Deprecated` 与 `已弃置`。

---

## English Translation

# Documentation Index & Path Migration Map (DOCS-INDEX)

All non-English directories and filenames in this repository have been migrated to English, and Chinese documentation files include appended English translations (`## English Translation`).
This index ensures legacy paths referenced in git history, upstream PRs, and `BACKEND-LOCK.md`-protected C# comments remain easy to resolve.

## Renamed Directories (7)

| Legacy Path | English Path |
| --- | --- |
| `PF完整版备料/Source/PioneerFramework/DesignNotes/已弃置/` | `archive/pf-full-edition-staging` (git tag) |
| `PF完整版备料/` | `archive/pf-full-edition-staging` (git tag; removed from working tree) |
| `1.6时代MD文档/` | `docs/archive/1.6/` |
| `1.7时代MD文档/` | `docs/guides/` |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/` | `Source/PioneerFramework/DesignNotes/FullEditionArchive/` |
| `Source/PioneerFramework/DesignNotes/已弃置/` | `Source/PioneerFramework/DesignNotes/Deprecated/` |
| `Source/已弃置/` | `Source/Deprecated/` |

## Renamed Files (73)

| Legacy Path | English Path |
| --- | --- |
| `1.7迁移计划-20261013.md` | [1.7-Migration-Plan-20261013.md](docs/plans/1.7-Migration-Plan-20261013.md) |
| `数学核心NET10优化计划-20261013.md` | [MathCore-NET10-Optimization-Plan-20261013.md](docs/plans/MathCore-NET10-Optimization-Plan-20261013.md) |
| `项目现代化总纲-20261013.md` | [Project-Modernization-MasterPlan-20261013.md](docs/plans/Project-Modernization-MasterPlan-20261013.md) |
| `Source/TopologyLab/算法与推演.md` | [Algorithms-and-Derivations.md](Source/TopologyLab/Algorithms-and-Derivations.md) |
| `Source/已弃置/PFViewTiles-近档分格-20261010.cs` | [PFViewTiles-NearTierTiling-20261010.cs](Source/Deprecated/PFViewTiles-NearTierTiling-20261010.cs) |
| `1.6时代MD文档/MJ移植融合优化计划-20260926.md` | [MJ-Port-Integration-Optimization-Plan-20260926.md](docs/archive/1.6/MJ-Port-Integration-Optimization-Plan-20260926.md) |
| `1.6时代MD文档/PFView与视觉-修缮方案-20261002.md` | [PFView-and-Visuals-Remediation-Plan-20261002.md](docs/archive/1.6/PFView-and-Visuals-Remediation-Plan-20261002.md) |
| `1.6时代MD文档/代码审查-20260912-38a5b59.md` | [Code-Review-20260912-38a5b59.md](docs/archive/1.6/Code-Review-20260912-38a5b59.md) |
| `1.6时代MD文档/审查修复计划2026-09-14.md` | [Review-Remediation-Plan-20260914.md](docs/archive/1.6/Review-Remediation-Plan-20260914.md) |
| `1.6时代MD文档/性能优化待办2026-09-09.md` | [Performance-Optimization-Todo-20260909.md](docs/archive/1.6/Performance-Optimization-Todo-20260909.md) |
| `1.6时代MD文档/性能待办-主线程停顿-20261001.md` | [Performance-Todo-MainThread-Stalls-20261001.md](docs/archive/1.6/Performance-Todo-MainThread-Stalls-20261001.md) |
| `1.6时代MD文档/最终计划-20260926.md` | [Final-Plan-20260926.md](docs/archive/1.6/Final-Plan-20260926.md) |
| `1.6时代MD文档/玩家向-先驱框架Lite总览-20261006.md` | [Player-Guide-PioneerFrameworkLite-Overview-20261006.md](docs/archive/1.6/Player-Guide-PioneerFrameworkLite-Overview-20261006.md) |
| `1.6时代MD文档/航天器地面建设与发射流程设计v1.md` | [Spacecraft-Ground-Construction-and-Launch-Flow-v1.md](docs/archive/1.6/Spacecraft-Ground-Construction-and-Launch-Flow-v1.md) |
| `1.6时代MD文档/视觉与玩家交互-现状与开工-20261012.md` | [Visuals-and-Player-Interaction-Status-20261012.md](docs/archive/1.6/Visuals-and-Player-Interaction-Status-20261012.md) |
| `DesignNotes/NPC-AI-策划骨架-20261009.md` | [NPC-AI-Design-Skeleton-20261009.md](docs/plans/NPC-AI-Design-Skeleton-20261009.md) |
| `DesignNotes/【RUSH】后端补完计划202611021903.md` | [RUSH-Backend-Completion-Plan-202611021903.md](docs/plans/RUSH-Backend-Completion-Plan-202611021903.md) |
| `DesignNotes/【RUSH】性能优化计划202611021857.md` | [RUSH-Performance-Optimization-Plan-202611021857.md](docs/plans/RUSH-Performance-Optimization-Plan-202611021857.md) |
| `DesignNotes/多part优化计划-20261018.md` | [MultiPart-Optimization-Plan-20261018.md](docs/plans/MultiPart-Optimization-Plan-20261018.md) |
| `DesignNotes/碰撞性能对照-20261019.md` | [Collision-Performance-Comparison-20261019.md](docs/plans/Collision-Performance-Comparison-20261019.md) |
| `Source/PioneerFramework/DesignNotes/2026-08-21-发射入轨与存档完善归档.md` | [2026-08-21-Launch-Orbit-and-Save-Archive.md](Source/PioneerFramework/DesignNotes/2026-08-21-Launch-Orbit-and-Save-Archive.md) |
| `Source/PioneerFramework/DesignNotes/LA-14实施计划.md` | [LA-14-Implementation-Plan.md](Source/PioneerFramework/DesignNotes/LA-14-Implementation-Plan.md) |
| `Source/PioneerFramework/DesignNotes/Lite规划-20260808.md` | [Lite-Roadmap-20260808.md](Source/PioneerFramework/DesignNotes/Lite-Roadmap-20260808.md) |
| `Source/PioneerFramework/DesignNotes/PFL闭环规划-20260810.md` | [PFL-ClosedLoop-Plan-20260810.md](Source/PioneerFramework/DesignNotes/PFL-ClosedLoop-Plan-20260810.md) |
| `Source/PioneerFramework/DesignNotes/后端变更授权-20261111-曲面姿态与自转.md` | [backend-change-auth-20261111-surface-attitude-and-spin.md](Source/PioneerFramework/DesignNotes/backend-change-auth-20261111-surface-attitude-and-spin.md) |
| `Source/PioneerFramework/DesignNotes/定向能炮塔设计-20260829.md` | [Directed-Energy-Turret-Design-20260829.md](Source/PioneerFramework/DesignNotes/Directed-Energy-Turret-Design-20260829.md) |
| `Source/PioneerFramework/DesignNotes/导弹系统设计-20260830.md` | [Missile-System-Design-20260830.md](Source/PioneerFramework/DesignNotes/Missile-System-Design-20260830.md) |
| `Source/PioneerFramework/DesignNotes/操舵与推进朝向设计-20260829.md` | [Steering-and-Thrust-Orientation-Design-20260829.md](Source/PioneerFramework/DesignNotes/Steering-and-Thrust-Orientation-Design-20260829.md) |
| `Source/PioneerFramework/DesignNotes/星座组网系统设计-20260828.md` | [Constellation-Networking-Design-20260828.md](Source/PioneerFramework/DesignNotes/Constellation-Networking-Design-20260828.md) |
| `Source/PioneerFramework/DesignNotes/火箭发射设计-20260831.md` | [Rocket-Launch-Design-20260831.md](Source/PioneerFramework/DesignNotes/Rocket-Launch-Design-20260831.md) |
| `Source/PioneerFramework/DesignNotes/炮塔定位机设计-20260819.md` | [Turret-Positioner-Design-20260819.md](Source/PioneerFramework/DesignNotes/Turret-Positioner-Design-20260819.md) |
| `Source/PioneerFramework/DesignNotes/炮塔实现记录-20260819.md` | [Turret-Implementation-Log-20260819.md](Source/PioneerFramework/DesignNotes/Turret-Implementation-Log-20260819.md) |
| `Source/PioneerFramework/DesignNotes/统一发射方式管理规划.md` | [Unified-Launch-Method-Management-Plan.md](Source/PioneerFramework/DesignNotes/Unified-Launch-Method-Management-Plan.md) |
| `Source/PioneerFramework/DesignNotes/航天器管理界面-前端UI实现归档.md` | [Spacecraft-Management-UI-Frontend-Archive.md](Source/PioneerFramework/DesignNotes/Spacecraft-Management-UI-Frontend-Archive.md) |
| `Source/PioneerFramework/DesignNotes/航天器管理界面-视觉风格规划.md` | [Spacecraft-Management-UI-Visual-Style-Plan.md](Source/PioneerFramework/DesignNotes/Spacecraft-Management-UI-Visual-Style-Plan.md) |
| `Source/PioneerFramework/DesignNotes/航天器管理界面实施计划.md` | [Spacecraft-Management-UI-Implementation-Plan.md](Source/PioneerFramework/DesignNotes/Spacecraft-Management-UI-Implementation-Plan.md) |
| `Source/PioneerFramework/DesignNotes/航天器管理界面规划-brainstorm.md` | [Spacecraft-Management-UI-Brainstorm.md](Source/PioneerFramework/DesignNotes/Spacecraft-Management-UI-Brainstorm.md) |
| `Source/PioneerFramework/DesignNotes/跳帮系统设计-20260824.md` | [Boarding-System-Design-20260824.md](Source/PioneerFramework/DesignNotes/Boarding-System-Design-20260824.md) |
| `Source/PioneerFramework/DesignNotes/交接-P0开工前-20260918.md` | [Handoff-20260918-Pre-P0-Kickoff.md](Source/PioneerFramework/DesignNotes/Handoff-20260918-Pre-P0-Kickoff.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260921-交会回归与下一步.md` | [Handoff-20260921-Rendezvous-Regression-and-NextSteps.md](Source/PioneerFramework/DesignNotes/Handoff-20260921-Rendezvous-Regression-and-NextSteps.md) |
| `Source/PioneerFramework/DesignNotes/交接-MJ移植剩余工作-20260922.md` | [Handoff-20260922-MJ-Port-Remaining-Work.md](Source/PioneerFramework/DesignNotes/Handoff-20260922-MJ-Port-Remaining-Work.md) |
| `Source/PioneerFramework/DesignNotes/交接-Map飞船-对接降落起飞分离-20260926.md` | [Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md](Source/PioneerFramework/DesignNotes/Handoff-20260926-MapShip-Docking-Landing-Launch-Separation.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260928-批4完成与批5开工.md` | [Handoff-20260928-Batch4-Done-Batch5-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20260928-Batch4-Done-Batch5-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260928-批5完成与批6开工.md` | [Handoff-20260928-Batch5-Done-Batch6-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20260928-Batch5-Done-Batch6-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260930-批6S1完成与S2开工.md` | [Handoff-20260930-Batch6-S1-Done-S2-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20260930-Batch6-S1-Done-S2-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20260930-批6S2完成与S3开工.md` | [Handoff-20260930-Batch6-S2-Done-S3-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20260930-Batch6-S2-Done-S3-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261001-批6批7全完与终端交会落地.md` | [Handoff-20261001-Batch6-7-Done-Terminal-Rendezvous.md](Source/PioneerFramework/DesignNotes/Handoff-20261001-Batch6-7-Done-Terminal-Rendezvous.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261006-大气层定案与L1开工.md` | [Handoff-20261006-Atmosphere-Finalized-L1-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20261006-Atmosphere-Finalized-L1-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261008-大气层L1收官与控制台UI.md` | [Handoff-20261008-Atmosphere-L1-Done-Console-UI.md](Source/PioneerFramework/DesignNotes/Handoff-20261008-Atmosphere-L1-Done-Console-UI.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261012-渲染线-背景相机日月星与PFView烘焙统一.md` | [Handoff-20261012-Rendering-BgCamera-Celestials-PFViewBake.md](Source/PioneerFramework/DesignNotes/Handoff-20261012-Rendering-BgCamera-Celestials-PFViewBake.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261012-电子战全链收官与交互装门.md` | [Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md](Source/PioneerFramework/DesignNotes/Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261014-1.7主线切net10与现代化开工.md` | [Handoff-20261014-1.7-Mainline-NET10-Modernization-Start.md](Source/PioneerFramework/DesignNotes/Handoff-20261014-1.7-Mainline-NET10-Modernization-Start.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261016-现代化收官-反射清理与渲染合批.md` | [Handoff-20261016-Modernization-Done-Reflection-Batching.md](Source/PioneerFramework/DesignNotes/Handoff-20261016-Modernization-Done-Reflection-Batching.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261017-多part碰撞与角动量收官.md` | [Handoff-20261017-MultiPart-Collision-AngularMomentum-Done.md](Source/PioneerFramework/DesignNotes/Handoff-20261017-MultiPart-Collision-AngularMomentum-Done.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261021-多part碰撞性能与配对完备性.md` | [Handoff-20261021-MultiPart-Collision-Perf-PairCompleteness.md](Source/PioneerFramework/DesignNotes/Handoff-20261021-MultiPart-Collision-Perf-PairCompleteness.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261022-部件功能化数据层落地.md` | [Handoff-20261022-Part-Functional-DataLayer-Landed.md](Source/PioneerFramework/DesignNotes/Handoff-20261022-Part-Functional-DataLayer-Landed.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261028-控制层收敛与规划门面.md` | [Handoff-20261028-ControlLayer-Convergence-PlannerFacade.md](Source/PioneerFramework/DesignNotes/Handoff-20261028-ControlLayer-Convergence-PlannerFacade.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261029-并联引擎与设计门.md` | [Handoff-20261029-Parallel-Engines-and-DesignGate.md](Source/PioneerFramework/DesignNotes/Handoff-20261029-Parallel-Engines-and-DesignGate.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261030-问题登记.md` | [Handoff-20261030-Issue-Register.md](Source/PioneerFramework/DesignNotes/Handoff-20261030-Issue-Register.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261031-出生协议定案.md` | [Handoff-20261031-Birth-Protocol-Finalized.md](Source/PioneerFramework/DesignNotes/Handoff-20261031-Birth-Protocol-Finalized.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261031-合并落地.md` | [Handoff-20261031-Merge-Landed.md](Source/PioneerFramework/DesignNotes/Handoff-20261031-Merge-Landed.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261031-类重组批1.md` | [Handoff-20261031-Class-Reorg-Batch1.md](Source/PioneerFramework/DesignNotes/Handoff-20261031-Class-Reorg-Batch1.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261101-类重组现场.md` | [Handoff-20261101-Class-Reorg-InProgress.md](Source/PioneerFramework/DesignNotes/Handoff-20261101-Class-Reorg-InProgress.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261104-行星际SOI与换系落地.md` | [Handoff-20261104-Interplanetary-SOI-FrameSwitch-Landed.md](Source/PioneerFramework/DesignNotes/Handoff-20261104-Interplanetary-SOI-FrameSwitch-Landed.md) |
| `Source/PioneerFramework/DesignNotes/交接-20261119-行星际转移未完善.md` | [Handoff-20261119-Interplanetary-Transfer-Incomplete.md](Source/PioneerFramework/DesignNotes/Handoff-20261119-Interplanetary-Transfer-Incomplete.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/3D飞船系统-技术思路.md` | [3D-Ship-System-Technical-Approach.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/3D-Ship-System-Technical-Approach.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/PioneerFramework设计与计划.md` | [PioneerFramework-Design-and-Plan.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/PioneerFramework-Design-and-Plan.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/全项目类图.md` | [Project-Wide-Class-Diagram.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Project-Wide-Class-Diagram.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/太空战斗性能优化-审计清单.md` | [Space-Combat-Perf-Optimization-Audit-Checklist.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Space-Combat-Perf-Optimization-Audit-Checklist.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/太空战斗系统-设计思路.md` | [Space-Combat-System-Design-Approach.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Space-Combat-System-Design-Approach.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/性能优化-脑洞与经验合集.md` | [Performance-Optimization-Ideas-and-Lessons.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Performance-Optimization-Ideas-and-Lessons.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/架构审计-20260726.md` | [Architecture-Audit-20260726.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Architecture-Audit-20260726.md) |
| `Source/PioneerFramework/DesignNotes/完整版归档_我们这是lite所以一般不用看/飞船部件数据结构-体系化设计.md` | [Ship-Part-DataStructures-Systematic-Design.md](Source/PioneerFramework/DesignNotes/FullEditionArchive/Ship-Part-DataStructures-Systematic-Design.md) |

## Deduplicated Archives (13)

The 13 documents previously duplicated under `PF-FullEdition-Staging/Source/PioneerFramework/DesignNotes/` were byte-for-byte identical to the canonical copies under `Source/PioneerFramework/DesignNotes/` and have been replaced by a pointer index:
`archive/pf-full-edition-staging` (git tag).

## Dual-Format Coexistence

- `tools/check-backend-lock.ps1` accepts both `backend-change-auth-*` and `后端变更授权-*`.
- `.gitignore` permits both `Handoff-*.md` / `交接-*.md` and `backend-change-auth-*.md` / `后端变更授权-*.md`.
- `tools/validate_config.py` and `tools/SwitchModernizer/Program.cs` skip both `Deprecated` and `已弃置`.
