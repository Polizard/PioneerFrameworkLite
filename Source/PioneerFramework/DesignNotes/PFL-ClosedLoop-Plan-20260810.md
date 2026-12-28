> [English Translation](#english-translation)

---
design_type: initiative
created_at: 2026-08-10
---

# 先驱框架Lite（PFL）闭环规划

> 创建日期：2026-08-10
> 定位：PFL 作为 DMS:NF（The Deadman's Switch: New Frontier）前置框架的完整闭环规划。
> 上下文：DMS:NF 是 The Deadman's Switch（基于 RimWorld 的 mod）的 submod；PFL 是 DMS:NF 的纯前置框架。
>
> **状态标记**：⬜ 待办 ｜ 🔵 进行中 ｜ 🟡 待验证 ｜ ✅ 已完成 ｜ ⚪ 已废弃
>
> **优先级**：P0 影响正确性 ｜ P1 架构/功能 ｜ P2 清理简化 ｜ P3 文档

---

## 1. 问题（Problem）

PFL 已完成 M2 裁剪（地月系 + 单 part 船 + 空间站对射底子），但想支撑 DMS:NF 把玩法闭环跑起来，还差四块：

1. **天地往返**：玩家现在没法从地面正经进太空（目前只能靠 `CompDebugShipSpawner` 调试部署），也没法从太空回地面。归档 MasterPlan 把「航天器发射系统」标为 Phase 1 遗漏项。**DMS:NF 额外约束**：发射的不是抽象飞船，而是 5 款型号火箭（CV-1、CV-3、CV-8、CV-10、CV-12），支持分级释放载荷、一级回收、定点返回。目前只有 CV-1、CV-3 两款可用，其余三款暂缓（半废弃状态）。燃料统一用「化合燃料（Chemfuel）」，但消耗量还没定——入轨、变轨耗的 dV 跟原版指标大概率对不上（低轨道/大气层内烧得更狠，以后还会引入更多燃料种类），具体数值待 DMS:NF 确认。PFL 这边先按接口预留，不锁死数值。
2. **对接**：`RendezvousPlanner` 能算交会，但没有对接状态机，也没有人员/物资转移 API。归档 MasterPlan 把「空间站对接系统」标为 Phase 2.2 待办。**DMS:NF 对得上的场景**：上行物资模块（DMSNF_UpboundCargoModulePayload）的「补给轨道设施」，本质就是对接 → 转移物资。
3. **补给循环**：已删 Engine/Propellant/Cargo 组件，`SpaceEntity.RemainingDeltaV` 没有补给路径（测试里硬编码 1e7）。F1 dV 补给、F2 炮塔弹药都依赖这套。**DMS:NF 额外约束**：dV 的燃料来源是 RW 化合燃料（Chemfuel），抽象 float dV 得能跟 RW 的物品类资源对上、能流转。
4. **轨道实体控制/敌对派系**：PFL 只有 `SpaceGameComp` 内部的群组生命周期，缺两样：一是地面统一查询/控制轨道实体的 API（DMS:NF 有「轨道设施控制终端」3×2 建筑）；二是敌对轨道派系的实体生成与事件钩子（DMS:NF 有反卫星袭击、敌方舰船破坏、舰队战、心灵低语轨道放大器）。

已登记的 F1-F3（见 [TODO.md](./TODO.md) §2）是本规划的子集，放进 Phase 1。

---

## 2. 愿景（Vision）

PFL 把「天地往返 + 轨道活动 + 对接 + 补给循环」做成一套完整的**机制层 + 调试级示例**，让 DMS:NF 能在上面搭正式内容（建筑 Def、资源配方、阵营剧情等）。PFL 自己不碰正式 Def/配方/经济数值——这是 PFL 和 DMS:NF 的分工线。

**P1 做完玩家就能端到端跑一遍**：地面造船 → 发射入轨 → 变轨机动 → 空间站对射 → 挨打反馈（Map 内爆炸）→ 着陆返回。这条线先用调试级补给打通，P2 再把资源流转正式化。

---

## 3. 非目标（Non-goals）

| 非目标 | 原因 |
|--------|------|
| 正式玩法 Def（建筑配方/资源数值/阵营） | 归 DMS:NF 内容层 |
| 跨行星系 | Lite 锁死地月系（[Lite规划 §3.2](./Lite-Roadmap-20260808.md)） |
| 地表探索/经济外交 | 归 DMS:NF 或更后续 Phase |
| 多部件飞船装配 | Lite 已砍（[Lite规划 §5.2](./Lite-Roadmap-20260808.md)） |
| 发射动画/影视化表现 | PFL 只提供机制框架，表现层归 DMS:NF |
| **DMS:NF 火箭型号 Def（CV-1、CV-3、CV-8、CV-10、CV-12 共 5 款，目前只有 CV-1、CV-3 可用，其余暂缓）、分级配置、回收策略、燃料消耗定额（数值待议）** | 内容层数值，归 DMS:NF；PFL 只给火箭分级/回收的 API 钩子 |
| **DMS:NF 任务载荷 Def（数据中继/监视/空间站模块/处理阵列/太阳能电站/轨道装配/上行物资 + 4 军用载荷）** | 内容层定义，归 DMS:NF；PFL 仅提供「载荷承载与入轨部署」机制层接口 |
| **数据中继卫星容量边际递减机制** | DMS:NF 设计文档已废弃此机制，PFL 不实现 |
| **轨道设施控制终端 3×2 建筑 UI、军用打击框架交互、弹道导弹（EMP/HE/核弹头）再入表现** | 内容层 UI/数值/剧情，归 DMS:NF；PFL 提供再入路径 API 与敌对轨道实体注册机制 |

---

## 4. 利益相关方（Stakeholders）

| 角色 | 职责 | 关注点 |
|------|------|--------|
| PFL | 机制层 + 调试示例 | API 稳定性、机制完整性、不破坏裁剪架构 |
| DMS:NF | 正式内容层 | 接入点文档清晰、组件可继承扩展、Def 可定义 |
| DMS（base mod） | 基础玩法 | PFL/DMS:NF 不破坏 DMS 核心循环 |

---

## 5. 架构（Architecture）

### 5.1 机制层划分

```
PFL 机制层
├── 天地往返层（SpaceLaunchService）          ← 新增
│   ├── 发射：地面 Map → SpaceEntity 创建 → 轨道注入
│   ├── 着陆：SpaceEntity → 地面 Map 生成 → 着陆
│   ├── 坐标映射：3D 实体坐标 ↔ Map 内坐标（与 F3 共享）
│   ├── 火箭分级钩子：IRocketStageHooks（StageSeparate/StageRecover/StageReturnHome）  ← DMS:NF 火箭型号接入点（CV-1/CV-3 可用，其余暂缓）
│   ├── 载荷承载与部署接口：IPayloadCarrier / IPayloadDeployer（DMS:NF 7 民用 + 4 军用载荷）
│   └── 再入路径 API：ReentryTrajectory（供 DMS:NF 弹道导弹/返回舱复用）
├── 轨道活动层（已有）
│   ├── 轨道物理（NBody/Maneuver/Lambert/Rendezvous）
│   ├── 战斗（CombatManager/ProjectileInstance/TargetingSystem）
│   ├── F2 炮塔桥接（CombatManager.FireFromMapBuilding）  ← 新增
│   ├── 轨道实体查询 API：OrbitalEntityCatalog（按 defName/类型/阵营枚举+状态查询）← DMS:NF 轨道设施控制终端接入点
│   └── 敌对轨道实体注册层：HostileOrbitalRegistry + IOrbitalIncidentEvent（反卫星袭击/敌方舰船/轨道放大器）
├── 对接层（DockingSystem）                    ← 新增（P2）
│   ├── 交会判定（复用 RendezvousPlanner）
│   ├── 对接状态机（Docked 状态）
│   ├── 转移 API（人员/物资）
│   └── 匹配 DMS:NF 场景：上行物资模块 = 对接 → Transfer(物资) → 解对接
└── 补给循环层（ResourceComponentData 基类）   ← 新增（P2 正式化）
    ├── 通用资源组件基类（DMS:NF 继承扩展）
    ├── 流转 API（Map 资源 ↔ 太空使用）
    ├── 燃料映射层：ChemfuelToDeltaVMapper（RW ThingDef Chemfuel ↔ float dV 定量换算，消耗指标待 DMS:NF 定）← DMS:NF 燃料接入
    └── dV 补给正式化（替代 P1 调试补给）
```

### 5.2 与已有代码的衔接

| 新机制 | 衔接点 | 复用/扩展方式 |
|--------|--------|---------------|
| 发射系统 | `SpaceMapGenerator.CreateStationEntity` | 复用单 part 船创建逻辑，加「地面入口」 |
| 着陆系统 | `MoonSurfaceMapGeneration` | 复用地表生成，加「飞船着陆映射」 |
| F3 命中爆炸 | `CombatManager.CheckSegmentGroupHit` 的 `hitEntryPoint` | 新增 3D→Map 坐标映射 |
| 对接 | `RendezvousPlanner` | 复用交会算法，加对接状态机 |
| 资源组件 | `PartComponentData` 基类 | 新增 `ResourceComponentData` 抽象子类 |
| dV 补给 | `SpaceEntity.RefillDeltaV` | P1 调试入口，P2 资源流转正式化 |
| 炮塔开火 | `CombatManager.FireWeapon` | 新增 `FireFromMapBuilding` 方法 |
| 火箭分级钩子 | `SpaceEntity` 生命周期（初始化/推进/销毁） | 新增 `IRocketStageHooks` 接口，`SpaceLaunchService` 在关键节点回调；DMS:NF 各型号（当前 CV-1/CV-3 可用）实现此接口 |
| 载荷承载/部署 | `SpaceEntity` 附加子实体 / 组群（Group） | 新增 `IPayloadCarrier` / `IPayloadDeployer`；部署时 `CreateStationEntity` 创建对应轨道卫星/模块实体 |
| 再入路径 API | 坐标映射（P1-3）+ `SpaceLaunchService` 着陆 | 新增 `ReentryTrajectory`（位置→时间→预计落点），供 DMS:NF 弹道导弹/返回舱计算再入窗口 |
| 燃料映射 | `SpaceEntity.RefillDeltaV` + RW ThingDef `Chemfuel` | 新增 `ChemfuelToDeltaVMapper`：输入 `ThingDef.Chemfuel` 数量 → 输出 dV 值；换算定额由 DMS:NF 配（初稿 1 格=2 单位，待议，且低轨/大气层内消耗会更大） |
| 轨道实体查询 | `SpaceGameComp` 内部 Groups/Entities | 新增 `OrbitalEntityCatalog`：枚举/按 defName 查/按阵营查/按类型查 → DMS:NF 轨道设施控制终端调用 |
| 敌对轨道实体/事件 | `CombatManager` 目标选择 + `SpaceGameComp` 生命周期 | 新增 `HostileOrbitalRegistry`（注册敌对实体 def+生成时机）+ `IOrbitalIncidentEvent`（反卫星袭击/敌方舰船/轨道放大器触发钩子） |

### 5.3 资源模型（组件基类 + DMS:NF 继承扩展）

```
PartComponentData（已有基类）
└── ResourceComponentData（新增，抽象）        ← P2
    ├── DebugResourceComp（PFL 调试示例）       ← P1 临时用，P2 替代
    ├── [DMS:NF] DMS_FuelComp                  ← DMS:NF 继承
    ├── [DMS:NF] DMS_AmmoComp                  ← DMS:NF 继承
    └── [DMS:NF] DMS_CrewComp                  ← DMS:NF 继承

燃料 ↔ dV 映射（平行于组件链）：           ← P2
  ChemfuelToDeltaVMapper
  ├── 输入：RW Thing.Chemfuel 数量（stackCount）
  ├── 换算：燃料数量 → 定量 dV（定额由 DMS:NF 配置；初稿 1 格=2 单位仅作参考，消耗指标待定）
  └── 输出：调用 SpaceEntity.RefillDeltaV(deltaV)
```

- PFL 提供 `ResourceComponentData` 抽象基类（定义 `Amount`/`Capacity`/`TransferTo` 等通用接口）
- PFL 提供 `DebugResourceComp`（调试补给示例，P1 临时用）
- PFL 提供 `ChemfuelToDeltaVMapper`（燃料数量 → float dV 的定量换算，接 RefillDeltaV；换算系数不写死）
- DMS:NF 继承定义具体资源类型，注册到 `ComponentRegistry`；火箭燃料走 `ChemfuelToDeltaVMapper` 路径

---

## 6. 阶段划分（Phase Breakdown）

### Phase 1：核心闭环（天地往返最小 + F1-F3）

**目标**：打通「地面造船→发射→变轨→对射→挨打反馈→着陆返回」这条线。顺手把 P2/P3 要用的 API 形状（接口签名、回调时机）冻结下来，DMS:NF 那边可以并行开干。

| # | 优先级 | 任务 | 机制 | 衔接 |
|---|--------|------|------|------|
| P1-1 | P0 | 发射系统（瞬间生成版） | `SpaceLaunchService.LaunchFromGround(groundMap, launchPos, shipDef)` → 创建 `SpaceEntity` + 注入轨道 | 复用 `CreateStationEntity` |
| P1-2 | P0 | 着陆系统 | `SpaceLaunchService.LandToGround(entity, targetTile)` → 生成/加载地表 Map + 飞船着陆 | 复用 `MoonSurfaceMapGeneration` |
| P1-3 | P0 | 坐标映射基础设施 | 3D 实体坐标 ↔ part 关联 Map 内坐标映射（F3 与着陆共享） | 新增 `MapCoordMapper` ✅（含 `RayExitAabb` 六面出膛 + 单元测试） |
| P1-4 | P0 | F1 dV 补给（调试级） | 调试按钮 `RefillDeltaV`（方法已有，补调试入口） | `SpaceEntity.RefillDeltaV` |
| P1-5 | P0 | F2 Map 炮塔开火 | `CombatManager.FireFromMapBuilding(groupId, weaponDef, spawnPos, targetPos)` + `BuildingComp` 基类 | 复用 `FireWeapon` 语义 ✅（2026-08-29：整体式炮塔 360° + 出膛点生成 + 精确炮击） |
| P1-6 | P0 | F3 命中→Map 爆炸 | `CheckSegmentGroupHit` 命中后：`hitEntryPoint` → `MapCoordMapper` → Map 内生成爆炸 | 复用 P1-3 ✅ 基本版（贯穿弹 + 落点建筑伤害；范围爆炸后置 P3） |
| P1-7 | P1 | 调试入口整合 | `CompDebugShipSpawner` 扩展：发射/着陆/dV 补给/炮塔测试 | 扩展现有调试组件 |
| P1-8 | P1 | 火箭分级钩子**接口**（无实现） | 定义 `IRocketStageHooks`：`StageSeparate(stageIndex)`/`StageRecover(stageIndex, recoverPos)`/`StageReturnHome(stageIndex, homeTile)`；发射/推进/销毁节点回调空实现 | 供 DMS:NF 各型号（CV-1/CV-3）后续接入，P3 正式化实现 |
| P1-9 | P1 | 载荷承载/**部署接口**（无实现） | 定义 `IPayloadCarrier`（承载列表/容量）+ `IPayloadDeployer`（`Deploy(payloadDef, targetOrbit) → SpaceEntity`）；调试入口返回占位实体 | 供 DMS:NF 7 民用 + 4 军用载荷后续接入 |

**P1 验收**：进游戏，调试按钮触发：地面发射 → 变轨 → 对射 → 命中后 Map 内爆炸 → 着陆返回，全程不报错。P1-8/9 的接口能被 DMS:NF 空实现一把编过。

### Phase 2：对接 + 补给循环正式化

**目标**：把资源流转正式化（替掉 P1 的调试补给），加上对接转移。DMS:NF 依赖的查询 API、燃料映射、再入/敌对事件的最小实现也在这阶段做。

| # | 优先级 | 任务 | 机制 | 衔接 |
|---|--------|------|------|------|
| P2-1 | P0 | 通用资源组件基类 | `ResourceComponentData : PartComponentData`（抽象，`Amount`/`Capacity`/`TransferTo`） | 继承已有基类 |
| P2-2 | P0 | dV 补给正式化 | Map 资源（`ResourceComponentData`）→ 流转到 `SpaceEntity.RemainingDeltaV`，替代 P1-4 调试按钮 | 替代 P1-4 |
| P2-3 | P1 | 对接状态机 | `DockingSystem`：交会判定（复用 `RendezvousPlanner`）→ Docked 状态 → 解对接 | 新增状态机 |
| P2-4 | P1 | 转移 API | 人员/物资在对接实体间转移（`DockingSystem.Transfer(from, to, resource)`） | 依赖 P2-1 |
| P2-5 | P2 | 调试示例 | `DebugResourceComp`（PFL 调试补给示例）+ 对接调试按钮 | P2-1 的示例实现 |
| P2-6 | P1 | **燃料映射实现** | `ChemfuelToDeltaVMapper`：RW `Thing.Chemfuel` stackCount → 定量 dV → `RefillDeltaV`；换算系数做成可配置，初稿 1 格=2 单位仅供参考（指标待 DMS:NF 定） | 依赖 P2-2 |
| P2-7 | P1 | **轨道实体查询 API 实现** | `OrbitalEntityCatalog`：枚举/按 defName/类型/阵营/轨道参数查询 `SpaceEntity`；返回快照对象（含位置/速度/健康/剩余 dV） | `SpaceGameComp`  Groups/Entities 只读投影 |
| P2-8 | P1 | **再入路径 API 最小实现** | `ReentryTrajectory.Calculate(entity, targetPos)` → 返回预计落点 + 时间；供 DMS:NF 弹道导弹/返回舱调用 | 复用 P1-3 坐标映射 |
| P2-9 | P1 | **敌对轨道实体注册 + 事件钩子（最小实现）** | `HostileOrbitalRegistry.Register(factionDef, entityDef, triggerConditions)`；`IOrbitalIncidentEvent.Fire(incidentDef)` → 生成 `SpaceEntity` 加入战斗系统目标选择 | 接 `CombatManager` 目标池 |

**P2 验收**：对接状态机能正常进出 Docked；资源组件能流转补给 dV；调试资源组件可以替代 P1 的硬编码补给。燃料能定量转 dV；`OrbitalEntityCatalog` 查询结果正确；敌对轨道注册实体能被战斗系统锁定。

### Phase 3：DMS:NF 接入点 + 打包

**目标**：把 API 契约写成文档，验证存档完整性，发射台建筑机制正式化，再补上火箭分级和载荷部署的实现，跟 DMS:NF 内容层正式对接。

| # | 优先级 | 任务 | 说明 | 衔接 |
|---|--------|------|------|------|
| P3-1 | P1 | DMS:NF 接入点文档 | 发射/着陆 API 契约、资源组件继承指南、炮塔建筑 Def 规范、对接转移 API、**火箭分级钩子/载荷接口/燃料映射/轨道实体查询/敌对事件钩子** 共 9 类接入文档 | 文档化 P1/P2 机制 |
| P3-2 | P1 | 发射台建筑机制 | 发射台 `BuildingComp`（建筑→发射流程，含倒计时/资源消耗钩子），DMS:NF 填正式 Def（小/大型发射台） | P1-1 瞬间生成的正式化 |
| P3-3 | P1 | 存档完整性验证 | 长期战役存档/读档，跨版本兼容性；新增注册类（HostileOrbitalRegistry/OrbitalEntityCatalog）的 Scribe 验证 | 全机制 |
| P3-4 | P2 | Toon Shader 资产管线确认 | 从 [TODO.md](./TODO.md) M5-2 移入 | 归档 MasterPlan 遗留 |
| P3-5 | P2 | 发布包结构 | 按 [Lite规划 §6.1](./Lite-Roadmap-20260808.md) 打包 | M5 |
| P3-6 | P1 | **火箭分级钩子正式化实现** | `IRocketStageHooks` 在发射/推进/销毁关键节点的默认实现 + 回调时机文档化；对接 DMS:NF 各型号（CV-1/CV-3）分级配置 | P1-8 升级 |
| P3-7 | P1 | **载荷部署正式化实现** | `IPayloadCarrier`/`IPayloadDeployer` 部署时创建卫星/模块实体并正确入轨；对接 DMS:NF 11 款载荷（7 民用 + 4 军用） | P1-9 升级 |

**P3 验收**：DMS:NF 能照着接入点文档独立开发；长期存档稳定；发布包结构完整；DMS:NF 的火箭/载荷/查询/敌对事件 4 大接入点能跑通最小 Demo。

---

## 7. HOTL 契约

### 7.1 Intent Contract

```yaml
intent: PFL 提供天地往返+轨道活动+对接+补给循环的完整机制层，支撑 DMS:NF 玩法闭环
constraints:
  - 不破坏 M2 裁剪架构（单 part 化/无装配/无 Morton）
  - 不引入 full 版装配/跨行星系/地表探索
  - PFL 不含正式 Def/配方/经济数值（归 DMS:NF）
  - 资源类型可由 DMS:NF 继承扩展（不硬编码枚举）
  # —— 2026-08-10 同步 DMS:NF 设计文档的约束 ——
  - 发射系统必须预留「火箭分级/一级回收/定点返回」回调钩子（DMS:NF 各型号已设计，当前 CV-1/CV-3 可用，其余暂缓）
  - 发射载荷必须通过「承载-部署」机制层接口，不直接硬编码 DMS:NF 11 款载荷
  - dV 补给必须提供「RW 化合燃料(Chemfuel) 数量 → float dV」定量换算通道；换算系数可配置，初稿 1 格=2 单位仅供参考，消耗指标待 DMS:NF 定（低轨/大气层内消耗会更大）
  - 提供「轨道实体只读查询 API」，供 DMS:NF 轨道设施控制终端消费
  - 提供「敌对轨道实体注册 + 轨道事件触发钩子」，供 DMS:NF 反卫星/敌方舰船/轨道放大器等复用
  - 不实现「数据中继卫星容量边际递减机制」（DMS:NF 文档已废弃）
success_criteria:
  - P1: 调试入口可端到端体验「地面→太空→对射→返回」完整闭环；火箭分级/载荷接口可被 DMS:NF 空实现编译通过
  - P2: 对接状态机+资源流转可替代调试补给；燃料→dV 定量换算通过；轨道查询/敌对事件最小实现可被锁定/查询
  - P3: DMS:NF 可基于接入点文档独立开发正式内容；火箭/载荷/查询/敌对事件 4 大接入点最小 Demo 跑通
risk_level: medium
```

### 7.2 Verification Contract

```yaml
verify_steps:
  - P1:
    - run: msbuild PioneerFramework.csproj /p:Configuration=Debug（编译 0 错误）
    - run: Tests/*.ps1（5 个回归测试通过）
    - check: 进游戏调试按钮触发发射→变轨→对射→命中爆炸→着陆返回
    - confirm: 全链路无报错，[命中] 日志出现，Map 内爆炸可见
    - check: IRocketStageHooks / IPayloadCarrier / IPayloadDeployer 3 接口签名可被 DMS:NF 空实现类引用编译通过
  - P2:
    - check: 对接状态机正确进入/退出 Docked
    - check: ResourceComponentData 子类可流转补给 dV
    - confirm: 调试资源组件替代 P1 硬编码补给
    - check: ChemfuelToDeltaVMapper：输入 N 个化合燃料 → 按配置系数转 dV → RefillDeltaV 调用成功（系数可配，初稿 1 格=2 仅供参考）
    - check: OrbitalEntityCatalog.Enumerate/ByDefName/ByFaction/ByType 4 查询返回值与 SpaceGameComp 内部一致
    - check: HostileOrbitalRegistry.Register 注册的敌对实体，可被 CombatManager 目标选择锁定；IOrbitalIncidentEvent.Fire 可触发生成
  - P3:
    - check: 长期战役存档/读档稳定（含 HostileOrbitalRegistry/OrbitalEntityCatalog 状态 Scribe 验证）
    - check: DMS:NF 接入点文档（9 类）可独立理解；DMS:NF 参考文档能找到一一对应机制
    - check: 发射台 BuildingComp 倒计时/资源消耗钩子，触发 LaunchFromGround 全流程成功
    - confirm: 发布包结构完整；DMS:NF 火箭/载荷/查询/敌对事件 4 大接入点最小 Demo 跑通
```

### 7.3 Governance Contract

```yaml
approval_gates:
  - 每个 Phase 结束需用户游戏内验证确认
  - 资源组件基类设计（P2-1）需用户确认接口契约
  - 发射台建筑机制（P3-2）需用户确认正式化范围
  # —— 2026-08-10 DMS:NF 同步 ——
  - IRocketStageHooks 回调时机与默认行为（P1-8 → P3-6）需 DMS:NF 侧确认
  - ChemfuelToDeltaVMapper 的燃料消耗指标（初稿 1 格=2 单位）与 dV 折算需 DMS:NF 侧确认后定
  - HostileOrbitalRegistry 触发条件（反卫星/敌方舰船/轨道放大器）的事件粒度需 DMS:NF 侧确认
rollback: 按 Phase 独立 commit，可单独回滚
ownership: PFL 团队
```

---

## 8. 风险与开放问题（Risks & Open Questions）

| # | 风险/问题 | 影响 | 对策/待决 |
|---|----------|------|-----------|
| R1 | 坐标映射精度（3D hitPoint → Map 内坐标） | F3 命中爆炸位置偏差 | 验证单 part 船局部坐标系一致性；P1-3 优先验证 |
| R2 | 对接状态机与 `SpaceEntityGroup` 的关系 | 单 part 船对接是临时编组还是合并？ | P2-3 设计阶段确认：倾向临时编组（不合并 Group） |
| R3 | 资源组件继承链的序列化 | DMS:NF 继承类的存档兼容 | `PartComponentData` 已支持 Scribe，P2-1 验证子类序列化 |
| R4 | 发射台建筑机制复杂度 | P3 正式化时可能重构 P1 瞬间生成 | P1 设计为可扩展（`LaunchFromGround` 内部预留建筑钩子） |
| R5 | 着陆与月球地表生成的耦合 | 非月球天体着陆如何处理？ | PFL 锁死地月系，P1 只支持月球着陆；地球着陆归 DMS:NF |
| R6 | dV 补给的资源类型抽象 | `ResourceComponentData` 如何映射到 `RemainingDeltaV`（float）？ | P2-2 设计：资源组件提供 `ConvertToDeltaV()` 接口或 DMS:NF 显式调用 `RefillDeltaV` |
| R7 | **DMS:NF 火箭分级/回收的状态一致性** | 分级分离后实体残留/回收位置回地面 Map 的错误 | P1-8 接口先冻结签名；P3-6 与 DMS:NF 型号联调；回收集成用 StageRecover 回调写入地面事件 |
| R8 | **燃料 ↔ dV 换算系数与消耗指标** | 入轨/变轨的 dV 消耗和原版指标对不上，系数定错会导致 dV 超量或不足 | `ChemfuelToDeltaVMapper` 换算系数做成可配置，初稿 1 格=2 单位仅供参考；低轨/大气层内消耗更大、后续会引入更多燃料种类，指标待 DMS:NF 确认后在 P3-1 接入文档里定公式 |
| R9 | **敌对轨道实体战斗系统兼容** | 非船型卫星/放大器目标无法被 TargetingSystem 锁定 | P2-9 统一实体元数据（最小 part 船包装），HostileOrbitalRegistry 注册时强制补齐 combat 必要字段 |
| R10 | **载荷部署后的父子关系** | 卫星/模块部署后组群关系/指挥链错误导致战斗不识别 | P1-9 接口约束 Deploy 返回实体必须加入独立 Group；P3-7 正式化时提供 ParentRef 元数据字段 |

---

## 9. 与 DMS:NF 设计文档的机制映射（2026-08-10 同步）

> 把 DMS:NF 参考文档（https://docs.qq.com/doc/DSFBHbUpyTWd1SnR5）里的正式内容条目跟 PFL 机制层一一对上，方便 DMS:NF 那边照着找接入点。

### 9.1 航空航天拓展 → PFL 映射

| DMS:NF 文档条目（内容层） | PFL 机制层（本规划） | 对应 Phase |
|---------------------------|---------------------|-----------|
| 小型发射台（DMSNF_LaunchpadS，7×7）/ 大型发射台（DMSNF_LaunchpadL，15×8） | P3-2 发射台 `BuildingComp`（建筑→发射流程钩子） | P3 |
| 火箭型号 CV-1 / CV-3 / CV-8 / CV-10 / CV-12（5 款，目前只有 CV-1、CV-3 可用，其余暂缓） | `IRocketStageHooks` 分级/回收/返回接口（P1-8 冻结；P3-6 实现）；`LaunchFromGround(shipDef)` shipDef 区分型号 | P1 → P3 |
| 火箭分级释放载荷 | `IRocketStageHooks.StageSeparate(stageIndex)` 回调 + `IPayloadDeployer.Deploy` | P3 |
| 一级回收 / 定点返回 | `IRocketStageHooks.StageRecover` / `StageReturnHome` 回调；回收位置写入地面 Map 事件 | P3 |
| 燃料消耗（初稿：1 格=2 单位化合燃料 + 入轨按型号消耗；**数值待议，低轨/大气层内消耗会更大，后续引入更多燃料种类**） | `ChemfuelToDeltaVMapper`（P2-6，系数可配）；发射前消耗在 P3-2 `BuildingComp` 的资源消耗钩子中由 DMS:NF 实现 | P2 → P3 |
| 任务载荷定制界面（7 民用 + 4 军用 = 11 款 defName 已列） | `IPayloadCarrier`（承载/容量）+ `IPayloadDeployer`（部署成新 `SpaceEntity`）；具体 11 款 Def 归 DMS:NF | P1 → P3 |
| 载荷部署入轨 | `IPayloadDeployer.Deploy(payloadDef, targetOrbit) → SpaceEntity`（内部调 `CreateStationEntity`） | P3 |

### 9.2 轨道设施控制终端 → PFL 映射

| DMS:NF 文档条目（内容层） | PFL 机制层（本规划） | 对应 Phase |
|---------------------------|---------------------|-----------|
| 3×2 地面建筑「轨道设施控制终端」 UI | 建筑与 UI 归 DMS:NF；数据层走 `OrbitalEntityCatalog` 只读查询 API | P2 |
| 按 defName / 类型 / 阵营 枚举卫星/设施 | `OrbitalEntityCatalog.Enumerate / ByDefName / ByFaction / ByType`（P2-7） | P2 |
| 显示位置/速度/健康/剩余 dV | Catalog 返回快照对象（含上述字段） | P2 |
| 发送控制指令（打击/变轨/召回） | PFL 调 `CombatManager` / `NBody` 现有 API；终端 UI 归 DMS:NF | P2 → P3 |

### 9.3 敌对轨道派系与事件 → PFL 映射

| DMS:NF 文档条目（内容层） | PFL 机制层（本规划） | 对应 Phase |
|---------------------------|---------------------|-----------|
| 反卫星袭击事件 | `IOrbitalIncidentEvent.Fire(AntiSatelliteStrike)` → `HostileOrbitalRegistry` 生成敌对 `SpaceEntity` 并进入目标池 | P2 |
| 敌方舰船破坏 | 同上，incidentDef = EnemyShipRaid | P2 |
| 舰队战（太空战程序员需求） | 战斗基础由已有 `CombatManager/ProjectileInstance/TargetingSystem` 提供；PFL 战斗系统是 DMS:NF 舰队战底层 | 已有 + P2 敌对接入 |
| 心灵低语轨道放大器（敌对设施） | `HostileOrbitalRegistry.Register` 注册为轨道敌对设施；战斗系统可锁定；心灵效果触发归 DMS:NF | P2 |
| 弹道导弹（EMP/HE/核弹头）再入攻击 | `ReentryTrajectory.Calculate(entity, targetMapPos)`（P2-8）算落点+时间；爆炸效果归 DMS:NF | P2 |

### 9.4 补给与对接 → PFL 映射

| DMS:NF 文档条目（内容层） | PFL 机制层（本规划） | 对应 Phase |
|---------------------------|---------------------|-----------|
| 上行物资模块（DMSNF_UpboundCargoModulePayload） = 补给轨道设施 | DockingSystem：交会 → Docked → Transfer(物资) → 解对接（P2-3/4） | P2 |
| 空间站模块对接组装 | DockingSystem Docked 状态 + 资源/人员转移 API（P2-3/4） | P2 |
| 燃料补给（dV） | `ResourceComponentData` + `ChemfuelToDeltaVMapper`（系数可配）+ `RefillDeltaV`（P2-2/6） | P2 |

### 9.5 DMS:NF 文档中的 PFL 待完成清单（原文「PF 待完成」）→ PFL 状态

| DMS:NF 文档原文列出的 PF 待办 | PFL 闭环规划对应 | 状态 |
|------------------------------|-----------------|------|
| 与现有天地往返对接 | P1 天地往返（P1-1/2）；P2 对接系统（P2-3） | ⬜ 规划中 |
| 棋子群交互（太空战/接舷） | 战斗系统（已有）+ 对接（P2-3/4 Transfer 支持人员） | ⬜ 规划中 |
| 集成 SOS2but2D | 非目标；未计划（PFL 自实现地月系，不依赖 SOS2） | ⚪ Non-goals |
| 有限多体自动规划 | `NBody/Maneuver/Lambert/RendezvousPlanner` 已实现 | ✅ 已有（M2） |
| 更齐造舰 | 非目标；Lite 已砍多部件装配（见 [Lite规划 §5.2](./Lite-Roadmap-20260808.md)） | ⚪ Non-goals |
| 地图冻结解冻 | 非目标；Lite 裁剪项，不实现 | ⚪ Non-goals |
| 棋子与天体交互 | 天体定义由 `SolarSystemInitializer` / `BodiesDefOf` 提供；实体相对位置由 `NBody` 计算 | ✅ 已有（M2） |

---

## 10. 与既有文档的关系

| 文档 | 关系 |
|------|------|
| [Lite-Roadmap-20260808.md](./Lite-Roadmap-20260808.md) | 立项/边界/裁剪决策（M1-M2 已完成）；本规划扩展其 M3-M5 为三 Phase |
| [TODO.md](./TODO.md) | 粒度任务清单；本规划的 F1-F3（TODO §2）纳入 P1；M3 验证（TODO §1）纳入各 Phase 验收；M5 打包（TODO §3）纳入 P3 |
| [完整版归档/MasterPlan.md](./FullEditionArchive/MasterPlan.md) | full 版统筹（归档只读）；本规划的「航天器发射」「对接」源自其 Phase 1/2 遗漏项 |
| [完整版归档/Architecture-Audit-20260726.md](./FullEditionArchive/Architecture-Audit-20260726.md) | 16 项审计（归档只读）；TODO §4 遗留项（审计#1/#9）仍待办 |
| DMS:NF 设计文档（https://docs.qq.com/doc/DSFBHbUpyTWd1SnR5） | 正式内容层参考（只读外部文档）；本规划 §9 给了 4 大类映射表（航空航天/控制终端/敌对事件/补给对接）+ PF 待完成清单对应状态 |

> 本规划做完后，[TODO.md](./TODO.md) 要跟着更新：F1-F3 标「纳入 P1」、M3 验证标「纳入各 Phase 验收」、M5 打包标「纳入 P3」。

---

## 11. 变更日志

| 日期 | 变更 |
|------|------|
| 2026-08-10 | 创建：initiative 级闭环规划；定了方案 3（核心闭环优先）+ 发射分阶段（先瞬间生成后建筑）+ 资源模型（组件基类 + DMS:NF 继承扩展）；拆成 P1（天地往返+F1-F3）/ P2（对接+补给正式化）/ P3（接入点+打包）三阶段；写了 HOTL 三契约；登记 6 项风险 |
| 2026-08-10（同日同步 DMS:NF 文档） | 大补了一版：Problem 从 3 类缺口扩到 4 类；Non-goals 加了 4 条 DMS:NF 的内容边界；架构图多出 7 个新子系统（分级钩子/载荷/再入/燃料映射/查询 API/敌对注册/上行物资对接）；P1 加了 2 个接口冻结项、P2 加了 4 个实现项、P3 加了 2 个正式化项；HOTL 契约和验证步骤都跟着更新；新增 4 项风险（R7-R10）；新增 §9 的 DMS:NF↔PFL 映射表（5 个子表） |
| 2026-08-11 | 按 DMS:NF 的最新口径修了两处：①火箭型号确认是 CV-1、CV-3、CV-8、CV-10、CV-12 五款，目前只有 CV-1、CV-3 可用，其余三款暂缓（半废弃）——全文的型号表述和 §9.1 发射台描述都改了；②燃料消耗指标明确待议——入轨/变轨的 dV 消耗跟原版大概率对不上（低轨/大气层内烧得更狠，后续还会引入更多燃料种类），全文把「1 格=2 单位」降级为参考初稿，换算系数做成可配置，等 DMS:NF 定。顺手把整篇文档的语言过了一遍，去掉了以前那种生硬的书面腔 |

---

## English Translation

# PioneerFramework Lite (PFL) Closed-Loop Plan

> Created: 2026-08-10
> Purpose: Complete closed-loop plan for PFL as the prerequisite framework of DMS:NF (The Deadman's Switch: New Frontier).
> Context: DMS:NF is a submod of The Deadman's Switch (a RimWorld mod); PFL is the pure prerequisite framework for DMS:NF.
>
> **Status markers**: ⬜ Pending ｜ 🔵 In Progress ｜ 🟡 Pending Verification ｜ ✅ Completed ｜ ⚪ Deprecated
>
> **Priority**: P0 Correctness ｜ P1 Architecture/Feature ｜ P2 Cleanup/Simplification ｜ P3 Documentation

---

## 1. Problem

PFL has completed the M2 trim (Earth–Moon system + single-part ships + station combat foundation), but four pieces are still missing to support DMS:NF running a full gameplay loop:

1. **Ground-to-orbit round trip**: Players currently cannot enter space from the ground properly (only via `CompDebugShipSpawner` debug deployment), nor return from space to the ground. The archived MasterPlan marks the "spacecraft launch system" as an omitted Phase 1 item. **Extra DMS:NF constraint**: What launches is not an abstract ship, but 5 rocket models (CV-1, CV-3, CV-8, CV-10, CV-12) supporting staged payload release, first-stage recovery, and pinpoint return. Currently only CV-1 and CV-3 are usable; the other three are deferred (semi-deprecated). Fuel is standardized on "Chemfuel", but consumption rates are not yet finalized — orbit insertion and maneuver dV costs likely will not match vanilla metrics (burns are heavier in low orbit / atmosphere, and more fuel types will be introduced later), with exact values pending confirmation from DMS:NF. PFL reserves the interfaces first without hardcoding numbers.
2. **Docking**: `RendezvousPlanner` can compute rendezvous, but there is no docking state machine or personnel/cargo transfer API. The archived MasterPlan marks the "space station docking system" as a Phase 2.2 TODO. **Matching DMS:NF scenario**: The upbound cargo module (`DMSNF_UpboundCargoModulePayload`)'s "resupply orbital facility" is essentially dock → transfer cargo.
3. **Resupply loop**: Engine/Propellant/Cargo components were deleted, so `SpaceEntity.RemainingDeltaV` has no refuel path (tests hardcode 1e7). Both F1 dV resupply and F2 turret ammo depend on this. **Extra DMS:NF constraint**: dV fuel comes from RW Chemfuel, so abstract float dV must map to and flow from RW item-based resources.
4. **Orbital entity control / hostile factions**: PFL only has group lifecycle inside `SpaceGameComp` and lacks two things: first, a unified ground API to query/control orbital entities (DMS:NF has a 3×2 "Orbital Facility Control Terminal" building); second, hostile orbital faction entity spawning and event hooks (DMS:NF has anti-satellite strikes, enemy ship raids, fleet battles, and psychic whisper orbital amplifiers).

The already-logged F1–F3 (see [TODO.md](./TODO.md) §2) are a subset of this plan and are placed in Phase 1.

---

## 2. Vision

PFL builds "ground-to-orbit round trip + orbital operations + docking + resupply loop" as a complete **mechanics layer + debug-level examples**, so DMS:NF can build formal content on top (building Defs, resource recipes, faction storylines, etc.). PFL itself does not touch formal Defs/recipes/economy values — that is the boundary line between PFL and DMS:NF.

**Once P1 is done, players can run end-to-end**: build ship on ground → launch to orbit → maneuver → station combat → hit feedback (in-Map explosion) → land and return. This loop is connected with debug-level resupply first; P2 formalizes resource flow.

---

## 3. Non-goals

| Non-goal | Reason |
|----------|--------|
| Formal gameplay Defs (building recipes / resource values / factions) | Belongs to DMS:NF content layer |
| Interplanetary travel | Lite is locked to the Earth–Moon system ([Lite Roadmap §3.2](./Lite-Roadmap-20260808.md)) |
| Surface exploration / economy & diplomacy | Belongs to DMS:NF or later Phases |
| Multi-part ship assembly | Cut in Lite ([Lite Roadmap §5.2](./Lite-Roadmap-20260808.md)) |
| Launch animations / cinematic presentation | PFL provides mechanics only; presentation belongs to DMS:NF |
| **DMS:NF rocket model Defs (CV-1, CV-3, CV-8, CV-10, CV-12 — 5 total, only CV-1/CV-3 currently usable, rest deferred), staging configs, recovery policies, fuel consumption quotas (numbers TBD)** | Content-layer values belonging to DMS:NF; PFL provides only staging/recovery API hooks |
| **DMS:NF mission payload Defs (data relay / surveillance / station module / processing array / solar power station / orbital assembly / upbound cargo + 4 military payloads)** | Content-layer definitions belonging to DMS:NF; PFL provides only "payload carrying & orbital deployment" mechanics interfaces |
| **Data relay satellite diminishing-returns capacity mechanism** | Deprecated in DMS:NF design docs; PFL will not implement it |
| **Orbital Facility Control Terminal 3×2 building UI, military strike framework interaction, ballistic missile (EMP/HE/nuclear warhead) reentry presentation** | Content-layer UI/values/story belonging to DMS:NF; PFL provides reentry trajectory API and hostile orbital entity registration |

---

## 4. Stakeholders

| Role | Responsibility | Focus |
|------|----------------|-------|
| PFL | Mechanics layer + debug examples | API stability, mechanics completeness, preserving trimmed architecture |
| DMS:NF | Formal content layer | Clear integration-point docs, extensible base components, definable Defs |
| DMS (base mod) | Core gameplay | PFL/DMS:NF must not break DMS core loop |

---

## 5. Architecture

### 5.1 Mechanics Layer Breakdown

```
PFL Mechanics Layer
├── Ground-to-Orbit Layer (SpaceLaunchService)        ← New
│   ├── Launch: ground Map → SpaceEntity creation → orbital insertion
│   ├── Landing: SpaceEntity → ground Map generation → landing
│   ├── Coordinate mapping: 3D entity coords ↔ in-Map coords (shared with F3)
│   ├── Rocket staging hooks: IRocketStageHooks (StageSeparate/StageRecover/StageReturnHome)  ← DMS:NF rocket model integration point (CV-1/CV-3 usable, rest deferred)
│   ├── Payload carrier & deployer interfaces: IPayloadCarrier / IPayloadDeployer (DMS:NF 7 civilian + 4 military payloads)
│   └── Reentry trajectory API: ReentryTrajectory (reusable by DMS:NF ballistic missiles / return capsules)
├── Orbital Operations Layer (Existing)
│   ├── Orbital physics (NBody/Maneuver/Lambert/Rendezvous)
│   ├── Combat (CombatManager/ProjectileInstance/TargetingSystem)
│   ├── F2 turret bridge (CombatManager.FireFromMapBuilding)  ← New
│   ├── Orbital entity query API: OrbitalEntityCatalog (enumerate + status query by defName/type/faction) ← DMS:NF orbital control terminal integration point
│   └── Hostile orbital entity registry: HostileOrbitalRegistry + IOrbitalIncidentEvent (ASAT strike / enemy ships / orbital amplifier)
├── Docking Layer (DockingSystem)                     ← New (P2)
│   ├── Rendezvous check (reuses RendezvousPlanner)
│   ├── Docking state machine (Docked state)
│   ├── Transfer API (personnel/cargo)
│   └── Matches DMS:NF scenario: upbound cargo module = dock → Transfer(cargo) → undock
└── Resupply Loop Layer (ResourceComponentData base)  ← New (P2 formalization)
    ├── Generic resource component base class (DMS:NF subclasses)
    ├── Flow API (Map resources ↔ space consumption)
    ├── Fuel mapping layer: ChemfuelToDeltaVMapper (RW ThingDef Chemfuel ↔ float dV quantitative conversion, rate TBD by DMS:NF) ← DMS:NF fuel integration
    └── Formalized dV resupply (replaces P1 debug resupply)
```

### 5.2 Integration with Existing Code

| New Mechanism | Integration Point | Reuse / Extension Approach |
|---------------|-------------------|----------------------------|
| Launch system | `SpaceMapGenerator.CreateStationEntity` | Reuse single-part ship creation logic, add "ground entry" |
| Landing system | `MoonSurfaceMapGeneration` | Reuse surface generation, add "ship landing mapping" |
| F3 hit explosion | `hitEntryPoint` in `CombatManager.CheckSegmentGroupHit` | Add 3D→Map coordinate mapping |
| Docking | `RendezvousPlanner` | Reuse rendezvous math, add docking state machine |
| Resource component | `PartComponentData` base class | Add abstract subclass `ResourceComponentData` |
| dV resupply | `SpaceEntity.RefillDeltaV` | P1 debug entry, P2 formalized resource flow |
| Turret fire | `CombatManager.FireWeapon` | Add `FireFromMapBuilding` method |
| Rocket staging hooks | `SpaceEntity` lifecycle (init/thrust/destroy) | Add `IRocketStageHooks` interface; `SpaceLaunchService` invokes callbacks at key milestones; DMS:NF models (currently CV-1/CV-3 usable) implement it |
| Payload carrier/deployer | `SpaceEntity` attached child entities / Groups | Add `IPayloadCarrier` / `IPayloadDeployer`; deployment calls `CreateStationEntity` to spawn the orbital satellite/module entity |
| Reentry trajectory API | Coordinate mapping (P1-3) + `SpaceLaunchService` landing | Add `ReentryTrajectory` (position → time → predicted impact point) for DMS:NF ballistic missiles / return capsules |
| Fuel mapping | `SpaceEntity.RefillDeltaV` + RW ThingDef `Chemfuel` | Add `ChemfuelToDeltaVMapper`: input `ThingDef.Chemfuel` count → output dV value; conversion rate configured by DMS:NF (draft 1 cell = 2 units, TBD, higher consumption in low orbit / atmosphere) |
| Orbital entity query | `SpaceGameComp` internal Groups/Entities | Add `OrbitalEntityCatalog`: enumerate / lookup by defName / faction / type → called by DMS:NF Orbital Facility Control Terminal |
| Hostile orbital entity/events | `CombatManager` targeting + `SpaceGameComp` lifecycle | Add `HostileOrbitalRegistry` (register hostile entity def + trigger conditions) + `IOrbitalIncidentEvent` (trigger hooks for ASAT strike / enemy ships / orbital amplifier) |

### 5.3 Resource Model (Base Component + DMS:NF Subclasses)

```
PartComponentData (existing base class)
└── ResourceComponentData (new, abstract)        ← P2
    ├── DebugResourceComp (PFL debug example)    ← temporary in P1, replaced in P2
    ├── [DMS:NF] DMS_FuelComp                    ← DMS:NF subclass
    ├── [DMS:NF] DMS_AmmoComp                    ← DMS:NF subclass
    └── [DMS:NF] DMS_CrewComp                    ← DMS:NF subclass

Fuel ↔ dV mapping (parallel to component chain): ← P2
  ChemfuelToDeltaVMapper
  ├── Input: RW Thing.Chemfuel count (stackCount)
  ├── Convert: fuel count → quantitative dV (rate configured by DMS:NF; draft 1 cell = 2 units for reference only, consumption metrics TBD)
  └── Output: call SpaceEntity.RefillDeltaV(deltaV)
```

- PFL provides the abstract base class `ResourceComponentData` (defining generic interfaces such as `Amount`/`Capacity`/`TransferTo`)
- PFL provides `DebugResourceComp` (debug resupply example, temporary in P1)
- PFL provides `ChemfuelToDeltaVMapper` (fuel count → float dV quantitative conversion calling RefillDeltaV; conversion factor not hardcoded)
- DMS:NF subclasses to define concrete resource types and registers them in `ComponentRegistry`; rocket fuel goes through `ChemfuelToDeltaVMapper`

---

## 6. Phase Breakdown

### Phase 1: Core Loop (Minimal Ground-to-Orbit + F1–F3)

**Goal**: Connect the "build ship on ground → launch → maneuver → combat → hit feedback → land and return" loop. At the same time, freeze the API shape (interface signatures, callback timings) needed by P2/P3 so DMS:NF can start in parallel.

| # | Priority | Task | Mechanism | Integration |
|---|----------|------|-----------|-------------|
| P1-1 | P0 | Launch system (instant-spawn version) | `SpaceLaunchService.LaunchFromGround(groundMap, launchPos, shipDef)` → create `SpaceEntity` + inject orbit | Reuse `CreateStationEntity` |
| P1-2 | P0 | Landing system | `SpaceLaunchService.LandToGround(entity, targetTile)` → generate/load surface Map + land ship | Reuse `MoonSurfaceMapGeneration` |
| P1-3 | P0 | Coordinate mapping infrastructure | 3D entity coords ↔ part-linked in-Map coords (shared by F3 and landing) | Add `MapCoordMapper` ✅ (incl. `RayExitAabb` 6-face muzzle exit + unit tests) |
| P1-4 | P0 | F1 dV resupply (debug level) | Debug button `RefillDeltaV` (method exists, add debug entry) | `SpaceEntity.RefillDeltaV` |
| P1-5 | P0 | F2 Map turret fire | `CombatManager.FireFromMapBuilding(groupId, weaponDef, spawnPos, targetPos)` + `BuildingComp` base | Reuse `FireWeapon` semantics ✅ (2026-08-29: integrated turret 360° + muzzle exit spawn + precision artillery) |
| P1-6 | P0 | F3 hit → Map explosion | After `CheckSegmentGroupHit` hit: `hitEntryPoint` → `MapCoordMapper` → spawn explosion in Map | Reuse P1-3 ✅ basic version (penetration round + impact building damage; AoE blast deferred to P3) |
| P1-7 | P1 | Debug entry consolidation | Extend `CompDebugShipSpawner`: launch/landing/dV resupply/turret tests | Extend existing debug component |
| P1-8 | P1 | Rocket staging hooks **interfaces** (no impl) | Define `IRocketStageHooks`: `StageSeparate(stageIndex)`/`StageRecover(stageIndex, recoverPos)`/`StageReturnHome(stageIndex, homeTile)`; empty callbacks at launch/thrust/destroy milestones | For future DMS:NF models (CV-1/CV-3), formalized in P3 |
| P1-9 | P1 | Payload carrier / **deployer interfaces** (no impl) | Define `IPayloadCarrier` (carried list/capacity) + `IPayloadDeployer` (`Deploy(payloadDef, targetOrbit) → SpaceEntity`); debug entry returns placeholder entity | For future DMS:NF 7 civilian + 4 military payloads |

**P1 Acceptance**: In game, trigger via debug buttons: ground launch → maneuver → combat → in-Map explosion on hit → land and return, zero errors. P1-8/9 interfaces compile cleanly when empty-implemented by DMS:NF.

### Phase 2: Docking + Formalized Resupply Loop

**Goal**: Formalize resource flow (replacing P1 debug resupply) and add docking transfers. Minimal implementations of the query API, fuel mapping, and reentry/hostile events required by DMS:NF are also done here.

| # | Priority | Task | Mechanism | Integration |
|---|----------|------|-----------|-------------|
| P2-1 | P0 | Generic resource component base class | `ResourceComponentData : PartComponentData` (abstract, `Amount`/`Capacity`/`TransferTo`) | Extend existing base class |
| P2-2 | P0 | Formalized dV resupply | Map resources (`ResourceComponentData`) → flow into `SpaceEntity.RemainingDeltaV`, replacing P1-4 debug button | Replaces P1-4 |
| P2-3 | P1 | Docking state machine | `DockingSystem`: rendezvous check (reuses `RendezvousPlanner`) → Docked state → undock | New state machine |
| P2-4 | P1 | Transfer API | Transfer personnel/cargo between docked entities (`DockingSystem.Transfer(from, to, resource)`) | Depends on P2-1 |
| P2-5 | P2 | Debug example | `DebugResourceComp` (PFL debug resupply example) + docking debug button | Example implementation of P2-1 |
| P2-6 | P1 | **Fuel mapping implementation** | `ChemfuelToDeltaVMapper`: RW `Thing.Chemfuel` stackCount → quantitative dV → `RefillDeltaV`; configurable factor, draft 1 cell = 2 units for reference only (metrics TBD by DMS:NF) | Depends on P2-2 |
| P2-7 | P1 | **Orbital entity query API implementation** | `OrbitalEntityCatalog`: enumerate / query `SpaceEntity` by defName/type/faction/orbital params; returns snapshot objects (position/velocity/health/remaining dV) | Read-only projection of `SpaceGameComp` Groups/Entities |
| P2-8 | P1 | **Minimal reentry trajectory API implementation** | `ReentryTrajectory.Calculate(entity, targetPos)` → returns predicted impact point + time; called by DMS:NF ballistic missiles / return capsules | Reuses P1-3 coordinate mapping |
| P2-9 | P1 | **Hostile orbital entity registry + event hooks (minimal impl)** | `HostileOrbitalRegistry.Register(factionDef, entityDef, triggerConditions)`; `IOrbitalIncidentEvent.Fire(incidentDef)` → spawns `SpaceEntity` into combat target pool | Hooks into `CombatManager` target pool |

**P2 Acceptance**: Docking state machine enters/exits Docked cleanly; resource components transfer and refill dV; debug resource component replaces P1 hardcoded resupply. Fuel converts quantitatively to dV; `OrbitalEntityCatalog` queries return accurate results; registered hostile orbital entities can be locked onto by combat.

### Phase 3: DMS:NF Integration Points + Packaging

**Goal**: Document API contracts, verify save integrity, formalize launch pad building mechanics, and implement rocket staging and payload deployment to formally integrate with DMS:NF content.

| # | Priority | Task | Description | Integration |
|---|----------|------|-------------|-------------|
| P3-1 | P1 | DMS:NF integration-point docs | Launch/landing API contract, resource component inheritance guide, turret building Def spec, docking transfer API, **rocket staging hooks / payload interfaces / fuel mapping / orbital entity query / hostile event hooks** — 9 categories total | Document P1/P2 mechanics |
| P3-2 | P1 | Launch pad building mechanics | Launch pad `BuildingComp` (building → launch flow, incl. countdown / resource consumption hooks); DMS:NF supplies formal Defs (small/large pads) | Formalizes P1-1 instant spawn |
| P3-3 | P1 | Save integrity verification | Long-campaign save/load, cross-version compatibility; Scribe verification for new registries (`HostileOrbitalRegistry`/`OrbitalEntityCatalog`) | All mechanics |
| P3-4 | P2 | Toon Shader asset pipeline verification | Moved from [TODO.md](./TODO.md) M5-2 | Archived MasterPlan carryover |
| P3-5 | P2 | Release package structure | Package per [Lite Roadmap §6.1](./Lite-Roadmap-20260808.md) | M5 |
| P3-6 | P1 | **Formal rocket staging hooks implementation** | Default `IRocketStageHooks` implementation at launch/thrust/destroy milestones + callback timing docs; integrates with DMS:NF models (CV-1/CV-3) staging configs | Upgrades P1-8 |
| P3-7 | P1 | **Formal payload deployment implementation** | `IPayloadCarrier`/`IPayloadDeployer` create satellite/module entities on deploy and insert into orbit properly; integrates with DMS:NF 11 payloads (7 civilian + 4 military) | Upgrades P1-9 |

**P3 Acceptance**: DMS:NF can develop independently following the integration-point docs; long-term saves remain stable; release package structure is complete; DMS:NF's 4 major integration points (rockets/payloads/queries/hostile events) pass minimal demos.

---

## 7. HOTL Contracts

### 7.1 Intent Contract

```yaml
intent: PFL provides a complete mechanics layer for ground-to-orbit round trip + orbital operations + docking + resupply loop to support DMS:NF's gameplay loop
constraints:
  - Do not break the M2 trimmed architecture (single-part / no assembly / no Morton)
  - Do not introduce full-edition assembly / interplanetary travel / surface exploration
  - PFL contains no formal Defs / recipes / economy numbers (belong to DMS:NF)
  - Resource types are extensible by DMS:NF subclasses (no hardcoded enums)
  # —— Constraints synced from DMS:NF design docs on 2026-08-10 ——
  - Launch system must reserve callback hooks for "rocket staging / first-stage recovery / pinpoint return" (DMS:NF models designed; CV-1/CV-3 usable now, rest deferred)
  - Launch payloads must go through "carrier-deployer" mechanics interfaces; do not hardcode DMS:NF's 11 payloads
  - dV resupply must provide a "RW Chemfuel count → float dV" quantitative conversion channel; conversion factor configurable, draft 1 cell = 2 units for reference only, consumption metrics TBD by DMS:NF (higher in low orbit / atmosphere)
  - Provide a "read-only orbital entity query API" consumed by DMS:NF's Orbital Facility Control Terminal
  - Provide "hostile orbital entity registry + orbital event trigger hooks" reused by DMS:NF ASAT / enemy ships / orbital amplifier, etc.
  - Do not implement "data relay satellite diminishing-returns capacity mechanism" (deprecated in DMS:NF docs)
success_criteria:
  - P1: Debug entry enables end-to-end "ground → space → combat → return" loop; rocket staging/payload interfaces compile with empty DMS:NF implementations
  - P2: Docking state machine + resource flow replace debug resupply; fuel→dV quantitative conversion passes; minimal orbital query/hostile events can be queried/locked
  - P3: DMS:NF can independently develop formal content using integration-point docs; minimal demos pass for all 4 major integration points (rockets/payloads/queries/hostile events)
risk_level: medium
```

### 7.2 Verification Contract

```yaml
verify_steps:
  - P1:
    - run: msbuild PioneerFramework.csproj /p:Configuration=Debug (0 compile errors)
    - run: Tests/*.ps1 (5 regression tests pass)
    - check: In-game debug buttons trigger launch → maneuver → combat → hit explosion → land return
    - confirm: No errors end-to-end, [命中] log appears, in-Map explosion visible
    - check: IRocketStageHooks / IPayloadCarrier / IPayloadDeployer 3 interface signatures compile when referenced by empty DMS:NF implementations
  - P2:
    - check: Docking state machine enters/exits Docked properly
    - check: ResourceComponentData subclasses transfer and refill dV
    - confirm: Debug resource component replaces P1 hardcoded resupply
    - check: ChemfuelToDeltaVMapper: input N Chemfuel → convert to dV by configured factor → RefillDeltaV called successfully (factor configurable, draft 1 cell = 2 reference only)
    - check: OrbitalEntityCatalog.Enumerate/ByDefName/ByFaction/ByType 4 queries match SpaceGameComp internal state
    - check: Hostile entities registered via HostileOrbitalRegistry.Register can be locked by CombatManager targeting; IOrbitalIncidentEvent.Fire triggers spawn
  - P3:
    - check: Long-campaign save/load stable (incl. Scribe verification for HostileOrbitalRegistry/OrbitalEntityCatalog state)
    - check: DMS:NF integration-point docs (9 categories) are self-contained; DMS:NF reference doc maps 1-to-1 to mechanisms
    - check: Launch pad BuildingComp countdown/resource hooks complete LaunchFromGround end-to-end
    - confirm: Release package complete; minimal demos pass for DMS:NF's 4 major integration points (rockets/payloads/queries/hostile events)
```

### 7.3 Governance Contract

```yaml
approval_gates:
  - User in-game verification & sign-off required at the end of each Phase
  - Resource component base class design (P2-1) requires user confirmation of interface contract
  - Launch pad building mechanics (P3-2) require user confirmation of formalization scope
  # —— 2026-08-10 DMS:NF sync ——
  - IRocketStageHooks callback timing and default behavior (P1-8 → P3-6) require DMS:NF confirmation
  - ChemfuelToDeltaVMapper fuel consumption metrics (draft 1 cell = 2 units) and dV conversion require DMS:NF confirmation
  - HostileOrbitalRegistry trigger conditions (ASAT / enemy ships / orbital amplifier) event granularity requires DMS:NF confirmation
rollback: Independent commit per Phase, individually revertible
ownership: PFL Team
```

---

## 8. Risks & Open Questions

| # | Risk / Question | Impact | Mitigation / TBD |
|---|-----------------|--------|------------------|
| R1 | Coordinate mapping precision (3D hitPoint → in-Map coords) | F3 explosion offset error | Verify local coordinate consistency of single-part ships; prioritize P1-3 verification |
| R2 | Relationship between docking state machine and `SpaceEntityGroup` | Are docked single-part ships a temporary formation or merged? | Confirm in P2-3 design: lean toward temporary formation (no Group merge) |
| R3 | Serialization of resource component inheritance chain | Save compatibility for DMS:NF subclasses | `PartComponentData` already supports Scribe; verify subclass serialization in P2-1 |
| R4 | Complexity of launch pad building mechanics | P3 formalization might refactor P1 instant spawn | Design P1 to be extensible (reserve building hooks inside `LaunchFromGround`) |
| R5 | Coupling between landing and lunar surface generation | How to handle non-lunar landings? | PFL is locked to Earth–Moon; P1 supports Moon landing only; Earth landing belongs to DMS:NF |
| R6 | Resource type abstraction for dV resupply | How does `ResourceComponentData` map to `RemainingDeltaV` (float)? | P2-2 design: resource component provides `ConvertToDeltaV()` interface or DMS:NF calls `RefillDeltaV` explicitly |
| R7 | **State consistency of DMS:NF rocket staging/recovery** | Leftover entities after staging / wrong return-to-ground Map recovery position | Freeze signatures in P1-8; joint-test with DMS:NF models in P3-6; write recovery events to ground Map via `StageRecover` callback |
| R8 | **Fuel ↔ dV conversion factor and consumption metrics** | Orbit insertion/maneuver dV costs mismatch vanilla metrics; wrong factor causes excessive or insufficient dV | Make `ChemfuelToDeltaVMapper` factor configurable; draft 1 cell = 2 units reference only; higher cost in low orbit / atmosphere and more fuel types later; finalize formula in P3-1 integration docs after DMS:NF confirms |
| R9 | **Combat system compatibility of hostile orbital entities** | Non-ship targets (satellites/amplifiers) cannot be locked by `TargetingSystem` | P2-9 standardizes entity metadata (minimal part-ship wrapper); `HostileOrbitalRegistry` registration enforces required combat fields |
| R10 | **Parent–child relationships after payload deployment** | Broken group relationships/chain of command after satellite/module deployment prevent combat recognition | P1-9 interface requires `Deploy` return entity to join an independent Group; P3-7 adds `ParentRef` metadata field |

---

## 9. Mechanism Mapping to DMS:NF Design Doc (2026-08-10 Sync)

> Maps formal content items in the DMS:NF reference doc (https://docs.qq.com/doc/DSFBHbUpyTWd1SnR5) 1-to-1 to PFL's mechanics layer, making it easy for DMS:NF to locate integration points.

### 9.1 Aerospace Expansion → PFL Mapping

| DMS:NF Doc Item (Content Layer) | PFL Mechanics Layer (This Plan) | Phase |
|---------------------------------|---------------------------------|-------|
| Small Launch Pad (`DMSNF_LaunchpadS`, 7×7) / Large Launch Pad (`DMSNF_LaunchpadL`, 15×8) | P3-2 launch pad `BuildingComp` (building → launch flow hooks) | P3 |
| Rocket models CV-1 / CV-3 / CV-8 / CV-10 / CV-12 (5 total; only CV-1/CV-3 currently usable, rest deferred) | `IRocketStageHooks` staging/recovery/return interface (P1-8 freeze; P3-6 impl); `LaunchFromGround(shipDef)` distinguishes models by `shipDef` | P1 → P3 |
| Staged payload release | `IRocketStageHooks.StageSeparate(stageIndex)` callback + `IPayloadDeployer.Deploy` | P3 |
| First-stage recovery / pinpoint return | `IRocketStageHooks.StageRecover` / `StageReturnHome` callbacks; recovery location written to ground Map event | P3 |
| Fuel consumption (draft: 1 cell = 2 units Chemfuel + per-model orbit insertion cost; **numbers TBD, higher in low orbit / atmosphere, more fuel types later**) | `ChemfuelToDeltaVMapper` (P2-6, configurable factor); pre-launch consumption implemented by DMS:NF in P3-2 `BuildingComp` resource consumption hook | P2 → P3 |
| Mission payload customization UI (7 civilian + 4 military = 11 defNames listed) | `IPayloadCarrier` (carrying/capacity) + `IPayloadDeployer` (deploy into new `SpaceEntity`); concrete 11 Defs belong to DMS:NF | P1 → P3 |
| Payload orbital deployment | `IPayloadDeployer.Deploy(payloadDef, targetOrbit) → SpaceEntity` (internally calls `CreateStationEntity`) | P3 |

### 9.2 Orbital Facility Control Terminal → PFL Mapping

| DMS:NF Doc Item (Content Layer) | PFL Mechanics Layer (This Plan) | Phase |
|---------------------------------|---------------------------------|-------|
| 3×2 ground building "Orbital Facility Control Terminal" UI | Building & UI belong to DMS:NF; data layer uses `OrbitalEntityCatalog` read-only query API | P2 |
| Enumerate satellites/facilities by defName / type / faction | `OrbitalEntityCatalog.Enumerate / ByDefName / ByFaction / ByType` (P2-7) | P2 |
| Display position / velocity / health / remaining dV | Catalog returns snapshot objects (containing the fields above) | P2 |
| Issue control commands (strike / maneuver / recall) | PFL calls existing `CombatManager` / `NBody` APIs; terminal UI belongs to DMS:NF | P2 → P3 |

### 9.3 Hostile Orbital Factions & Events → PFL Mapping

| DMS:NF Doc Item (Content Layer) | PFL Mechanics Layer (This Plan) | Phase |
|---------------------------------|---------------------------------|-------|
| Anti-satellite strike incident | `IOrbitalIncidentEvent.Fire(AntiSatelliteStrike)` → `HostileOrbitalRegistry` spawns hostile `SpaceEntity` into target pool | P2 |
| Enemy ship raid | Same as above, `incidentDef = EnemyShipRaid` | P2 |
| Fleet battles (space combat programmer requirement) | Combat foundation provided by existing `CombatManager/ProjectileInstance/TargetingSystem`; PFL combat is the backend for DMS:NF fleet battles | Existing + P2 hostile integration |
| Psychic whisper orbital amplifier (hostile facility) | Registered as hostile orbital facility via `HostileOrbitalRegistry.Register`; targetable by combat; psychic effects belong to DMS:NF | P2 |
| Ballistic missile (EMP/HE/nuclear warhead) reentry strike | `ReentryTrajectory.Calculate(entity, targetMapPos)` (P2-8) calculates impact point + time; explosion effects belong to DMS:NF | P2 |

### 9.4 Resupply & Docking → PFL Mapping

| DMS:NF Doc Item (Content Layer) | PFL Mechanics Layer (This Plan) | Phase |
|---------------------------------|---------------------------------|-------|
| Upbound cargo module (`DMSNF_UpboundCargoModulePayload`) = resupply orbital facility | DockingSystem: rendezvous → Docked → Transfer(cargo) → undock (P2-3/4) | P2 |
| Space station module docking assembly | DockingSystem Docked state + resource/personnel transfer API (P2-3/4) | P2 |
| Fuel resupply (dV) | `ResourceComponentData` + `ChemfuelToDeltaVMapper` (configurable factor) + `RefillDeltaV` (P2-2/6) | P2 |

### 9.5 PFL Pending List from DMS:NF Doc (Original "PF 待完成") → PFL Status

| Original PF TODO Listed in DMS:NF Doc | Corresponding PFL Closed-Loop Plan Item | Status |
|---------------------------------------|-----------------------------------------|--------|
| Integrate with existing ground-to-orbit round trip | P1 ground-to-orbit (P1-1/2); P2 docking system (P2-3) | ⬜ Planned |
| Pawn-group interaction (space combat / boarding) | Combat system (existing) + docking (P2-3/4 Transfer supports personnel) | ⬜ Planned |
| Integrate SOS2but2D | Non-goal; not planned (PFL implements Earth–Moon itself, no SOS2 dependency) | ⚪ Non-goals |
| Limited N-body auto-planning | `NBody/Maneuver/Lambert/RendezvousPlanner` already implemented | ✅ Existing (M2) |
| Fuller shipbuilding | Non-goal; Lite cut multi-part assembly (see [Lite Roadmap §5.2](./Lite-Roadmap-20260808.md)) | ⚪ Non-goals |
| Map freeze/unfreeze | Non-goal; Lite trimmed item, will not implement | ⚪ Non-goals |
| Pawn–celestial body interaction | Celestial body defs provided by `SolarSystemInitializer` / `BodiesDefOf`; entity relative positions computed by `NBody` | ✅ Existing (M2) |

---

## 10. Relationship to Existing Documents

| Document | Relationship |
|----------|--------------|
| [Lite-Roadmap-20260808.md](./Lite-Roadmap-20260808.md) | Charter / boundaries / trimming decisions (M1–M2 done); this plan expands M3–M5 into three Phases |
| [TODO.md](./TODO.md) | Granular task list; F1–F3 (TODO §2) folded into P1; M3 verification (TODO §1) folded into Phase acceptances; M5 packaging (TODO §3) folded into P3 |
| [完整版归档/MasterPlan.md](./FullEditionArchive/MasterPlan.md) | Full-edition master plan (archived read-only); "spacecraft launch" and "docking" originate from its omitted Phase 1/2 items |
| [完整版归档/Architecture-Audit-20260726.md](./FullEditionArchive/Architecture-Audit-20260726.md) | 16-item audit (archived read-only); TODO §4 legacy items (Audit #1/#9) still pending |
| DMS:NF design doc (https://docs.qq.com/doc/DSFBHbUpyTWd1SnR5) | Formal content-layer reference (read-only external doc); §9 provides 4 major mapping tables (aerospace / control terminal / hostile events / resupply & docking) + PF TODO status table |

> Once this plan is finalized, [TODO.md](./TODO.md) should be updated accordingly: mark F1–F3 as "included in P1", M3 verification as "included in Phase acceptances", and M5 packaging as "included in P3".

---

## 11. Changelog

| Date | Change |
|------|--------|
| 2026-08-10 | Created: initiative-level closed-loop plan; chose Option 3 (core loop first) + staged launch (instant spawn first, building later) + resource model (base component + DMS:NF subclasses); broke into P1 (ground-to-orbit + F1–F3) / P2 (docking + formalized resupply) / P3 (integration points + packaging); wrote 3 HOTL contracts; logged 6 risks |
| 2026-08-10 (same-day DMS:NF doc sync) | Major expansion: Problem grew from 3 to 4 gap categories; Non-goals added 4 DMS:NF content boundaries; architecture diagram gained 7 new subsystems (staging hooks / payloads / reentry / fuel mapping / query API / hostile registry / upbound cargo docking); P1 added 2 interface freeze items, P2 added 4 implementation items, P3 added 2 formalization items; HOTL contracts and verification steps updated; added 4 risks (R7–R10); added §9 DMS:NF↔PFL mapping tables (5 sub-tables) |
| 2026-08-11 | Updated two points per latest DMS:NF guidance: ① Confirmed 5 rocket models CV-1, CV-3, CV-8, CV-10, CV-12, with only CV-1 and CV-3 usable now and the other three deferred (semi-deprecated) — updated model references throughout and §9.1 launch pad descriptions; ② Explicitly marked fuel consumption metrics as TBD — orbit insertion/maneuver dV costs likely mismatch vanilla (heavier burn in low orbit / atmosphere, more fuel types later), downgraded "1 cell = 2 units" to a reference draft with configurable conversion factor pending DMS:NF confirmation. Also smoothed the tone across the entire document to remove stiff bureaucratic phrasing |
