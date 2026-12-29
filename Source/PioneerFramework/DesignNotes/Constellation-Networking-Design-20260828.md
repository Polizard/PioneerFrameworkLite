> [English Translation](#english-translation)

---
design_type: design
created_at: 2026-08-28
---

# 先驱框架Lite（PFL）星座组网系统设计

> 创建日期：2026-08-28
> 定位：轨道实体/地表据点的「命名编组」组织层——维护"星座列表 → Group 成员"（卫星 group 或据点锚点 group）的归属关系，为 DMS:NF 载荷部署后的卫星管理提供机制层接口。
> 形态：GameComp 类型应用组件（独立 GameComponent），零 Tick、纯事件驱动、纯 API。
>
> **状态标记**：⬜ 待办 ｜ 🔵 进行中 ｜ 🟡 待验证 ｜ ✅ 已完成 ｜ ⚪ 已废弃

---

## 0. 施工状态（2026-09-10）

> **当前：首版已落地 ✅ 编译 0 错误 / 纯测试 67 全绿 / DLL 已重建；⬜ 待游戏内自检。**

**已定决策（见 §10）**：薄层定位 ｜ 多归属 ｜ 元数据字段保留不启用 ｜ 纯运行时无 Def ｜ 零 Tick + 2 结构触发器 ｜ 纯 API 无 UI ｜ 准入：圆轨或锚点 group + 资格保留 ｜ 地表据点 = 锚点 group（成员单类型）。

### 0.1 首版实现落点（2026-09-10）

| 项 | 落点 |
|---|---|
| 组件 | `Base/Game/ConstellationGameComp.cs`（组件 + `Constellation` + `ConstellationMember` 同文件，BoardingManager 风格） |
| 纯核心 | `Base/Game/ConstellationCore.cs`：准入判定 / 锚点位置解析 / 多归属索引容器（`ConstellationIndex`）；链入纯测试项目（net8） |
| 收尸事件 | `SpaceGameComp.GroupDestroyed`（`DestroyGroup` 第 2.7 步 fire——早于实体注销与 UnregisterGroup，订阅者能读到 group 身份字段） |
| 锚点字段 | `SpaceEntityGroup.IsSurfaceAnchor` / `anchorWorldObjectId`（含序列化，旧存档默认非锚点） |
| 空间索引隔离 | `SpaceGameComp.GetGridForGroup` 对 `IsSurfaceAnchor` 直接返回 null（Register / Sync / Destroy 三处调用点一并覆盖） |
| 渲染隔离 | `SpaceGroupVisualManager` 主绘制循环补 `!IsSurfaceAnchor` |
| 游戏内自检 | `Base/Debug/ConstellationSelfTest.cs` + 调试页签「90 场景 · 星座 → 星座自检（API 全链）」 |
| 单测 | `PioneerFramework.Pure.Tests/ConstellationCoreTests.cs`（准入真值表 / 结果码优先级 / 锚点位置 / 索引增删对称；**不在此处记用例数**——数字必漂，2026-09-14 已漂过两轮） |

### 0.2 实现期新增决策（设计稿未写、编码时定）

| # | 决策 | 结论 | 理由 |
|---|---|---|---|
| I1 | 锚点 group 的 `IsActive` | **false**（设计只写了 `IsMovable`/`IsCollidable` = false） | 全库「遍历 groups 的飞船消费方」（渲染 / 索敌 / 目标列表 / 战斗网格 / 交会候选，约 30 处）几乎都以 `IsActive` 为首道门——置 false 一次覆盖全部站点，无需逐处补 `IsSurfaceAnchor`；另在 `GetGridForGroup` 与绘制循环各留一道**显式**过滤作双保险。语义也成立：锚点不是"在活动"的实体 |
| I2 | 锚点天体归属 | `ResolveBodyIdForTile`：按 PlanetLayer 反查天体，无匹配退回地球（bodyId 1） | §12 把"世界 tile → 天体归属映射"列为后续项；此处做了最小版（遍历天体比对 layer），月球据点可直接归属月球，不阻塞后续精确化 |
| I3 | 锚点位置口径 | **群组坐标系**（根行星 = 原点）：`bodyPosInGroupFrame + 固连方向 × R_body`，**不含自转相位**。天体位置取 `SpaceEntityGroup.GetCentralBodyOffset` 口径（行星 → 零；卫星 → 绕行星偏移） | 群组系是碰撞检查（`SpaceGameComp.GetBodyWorldOffset`）、圆轨解析（`GetCircularPositionAtTick`）、N 体积分器（`NBodyIntegrator` 用 `GetBodyLocalPosition`）共用的口径，锚点必须同系。⚠ **初版误用 `CelestialBodyManager.GetBodyWorldPosition`**（递归到恒星的绝对位置，地球绕日 `orbitRadius` = 120,000 km）→ 2026-09-10 游戏内日志 `pos=(116920,3284,-3453)km` 暴露：地球锚点被甩到 12 万 km 外，且该值随地球公转时变（连"静态初始化"都站不住） |
| I6 | 自检里"锚点位置"的校验口径 | 用 `group.GetCentralBodyOffset` **独立反推**，不重算被测实现的输入 | 初版自检与实现同错（两边都调 `GetBodyWorldPosition`）→ 12 万 km 的帧错误被判 PASS。**教训：自检不得复用被测代码的中间量，否则验的是自洽性而不是正确性**；现另加"根行星锚点 `|pos| == R_body`"这条与天体绝对位置无关的硬校验 |
| I4 | 读档重建范围 | 反查索引与锚点登记表**均不序列化**，读档后惰性重建 | 派生数据不落盘 = 不存在第二事实源；`indexesReady=false` 时首次调用重建（悬挂引用校验 + 同星座内去重 + 重建索引与登记表） |
| I5 | 锚点释放时机 | 成员摘除后「无星座引用」即 `DestroyGroup`（`MaybeReleaseAnchor`） | 落实 §5 注释里的"最后引用移除 → DestroyGroup"；据点被摧毁的惰性回收复用同一路径 |

### 0.3 测试覆盖口径（诚实说明）

- **纯测试覆盖**：`ConstellationCore` / `ConstellationIndex` 的全部纯逻辑（准入、结果码、锚点位置、索引增删）。
- **组件编排未做单测**（读 groups / Scribe 存档 / 事件收尸都离不开 RimWorld 运行时，与 `BoardingMathTests` 同口径）→ 改由**游戏内自检**覆盖：CRUD、准入拒绝（含"活跃但不在圆轨"）、圆轨成员入编/去重/多归属、锚点创建与防重复、锚点不入空间索引、锚点位置（**独立口径**校验，见 §0.2 I6）、圆轨与锚点**双向收尸**、删星座释放锚点。
  自检**不依赖场景**：圆轨 / 非圆轨两类成员样本由自检**自造探针 group**（无实体 / 非碰撞 / 非移动），唯一外部依赖是"世界里有一个存活据点"（锚点段）。全程不碰真飞船，结束自清理，不残留存档。

---


## 1. 背景（Problem）

PFL 的轨道实体管理集中在 `SpaceGameComp`（`groups` 字典），但缺少**组织/命名层**：

1. **卫星没有"归属编组"概念**：DMS:NF 载荷部署（`IPayloadDeployer`，R10 约束部署实体必须入独立 Group）会产生大量卫星，玩家/阵营无法按用途把它们组织起来（如"通信星座""侦察星座"）。
2. **已有枚举规划只按属性**：PFL 闭环规划中的 `OrbitalEntityCatalog` 按 defName/类型/阵营枚举——是"属性查询"维度；**缺"归属/用途分组"**这一维度（星座正是补位）。
3. **星座不等于 Group**：`SpaceEntityGroup` 是最小轨道单元（1 颗卫星 = 1 Group），星座是"群的群"——跨 Group 的逻辑集合，语义层级高于既有群组概念。

## 2. 定位与设计原则

一句话定位：**薄层组织组件**——在 `SpaceGameComp` 之上维护"星座列表 → Group 成员"的编组关系，不碰物理/轨道/燃烧；轨道能力全部复用 Group 既有 API。

| 原则 | 内容 |
|---|---|
| **零 Tick** | 不覆盖 `GameComponentTick`。星座只在「成员加入 / 被销毁」时做维护，其余时刻零开销 |
| **纯事件驱动** | 维护动作由事件触发，**同步完成于事件当帧**，不排队不攒批 |
| **实时查询** | 星座功能被调用时才起作用；查询实时读 `SpaceGameComp.groups`，无派生缓存 → 零漂移风险 |
| **纯运行时** | 星座实例运行时动态创建，无 Def、无注册（GameComponent 子类自动实例化） |
| **纯 API** | 本期不写 UI，仅对外提供 API 与单测 |

## 3. 核心概念

| 概念 | 定义 |
|---|---|
| **星座（Constellation）** | 命名编组实例：`ConstellationId + Name + 成员列表`。纯运行时创建，玩家可重命名 |
| **成员（ConstellationMember）** | 一个轨道 Group 的引用（groupId），卫星/空间站或**锚点 group** 统一；带可选元数据（role/slotIndex/deployedBy，本期不启用） |
| **锚点 group（AnchorGroup）** | 为地表据点合成的不动 Group：`IsMovable=false` / `IsCollidable=false` / `IsSurfaceAnchor=true`，位置 = `bodyCenter + R_body × dir(tile)`；据点入编 = 懒创建锚点 group 后按普通 group 加入 |
| **多归属** | 一个 Group 可同时属于多个星座（如一颗星既在通信星座又在对月链路星座） |
| **反查索引（reverseIndex）** | `groupId → 星座Id集` 的派生索引，单表，由触发器增量维护，读档重建 |
| **触发器（Trigger）** | 星座维护的唯二入口：成员加入、成员被销毁 |
| **准入条件** | 圆轨（`IsCircularOrbit == true`）**或**锚点 group（`IsSurfaceAnchor == true`）；深空自由飞行体 / 导弹 / 机动中飞船不能入编 |
| **资格保留** | 成员资格 = 组织身份，与轨道状态解耦：退出圆轨 / 变轨不踢出，状态查询实时读；"有效成员"口径由查询层实时过滤圆轨成员实现 |
| **成员失效统一** | 全部成员（卫星 + 锚点）走 `GroupDestroyed` 事件收尸；锚点 group 的"据点被摧毁"无原版事件 → 星座查询侧**惰性校验**（`anchorWorldObjectId` 对应 `Settlement.Destroyed` → 移除 + DestroyGroup 锚点） |

## 4. 整体架构

```
ConstellationGameComp : GameComponent            ← 独立组件，不覆盖 GameComponentTick
├── List<Constellation> constellations           ← 核心数据（IExposable，单一事实源）
├── Dictionary<int, HashSet<int>> reverseIndex   ← 派生索引：groupId → 星座Id集（多归属）
├── Dictionary<int, int> settlementToAnchor      ← 据点 → 锚点 group 登记表（防重复创建 + 惰性回收）
├── ConstellationId 分配器（扫 max+1，与 AllocGroupId 同规则）
└── 惰性事件订阅（首次使用时才 subscribe，避开 GameComponent 构造顺序问题）

     读取 groups             订阅 GroupDestroyed
SpaceGameComp.groups  ←  DestroyGroup 内新增事件（唯一侵入点）
```

- 组件构造器/首次使用时对 `SpaceGameComp` 惰性订阅销毁事件（RimWorld 不保证 GameComponent 构造顺序，构造期取组件可能为 null）。
- 唯一对既有代码的侵入：`SpaceGameComp.DestroyGroup` 内新增 `public event Action<int> GroupDestroyed;`，与现有 `OnGroupDestroyed → CombatManager` 同位置 fire。

## 5. 数据结构设计

```csharp
/// 成员：星座内的一个轨道 Group（groupId），卫星/空间站或锚点 group 统一；带可选元数据
public struct ConstellationMember : IExposable
{
    public int groupId;                   // 唯一键：同一星座内不重复
    public string role;                   // 角色标签（"comms"/"nav"/"relay"…）——本期不启用，全空
    public int slotIndex;                 // 槽位号，-1 = 未分配（Walker 相位布局预留）——本期不启用
    public string deployedBy;             // 部署来源载荷 Def 名（追溯用）——本期不启用
}

public class Constellation : IExposable
{
    public int ConstellationId;              // 独立分配器（扫 max+1）
    public string Name;                      // 可重命名
    public List<ConstellationMember> Members;   // 单一事实源（truth）
}

// ── 锚点 group：地表据点的合成 group（借 SpaceGameComp 的 group 通道，星座成员类型保持单一）──
// SpaceEntityGroup 新增字段：public bool IsSurfaceAnchor = false;  public int anchorWorldObjectId = -1;
// 位置 = bodyPosInGroupFrame + R_body × dir(tile)：
//   · 坐标系 = **群组坐标系（根行星 = 原点）**，与碰撞/圆轨解析/N 体积分同系；
//   · bodyPosInGroupFrame 取 SpaceEntityGroup.GetCentralBodyOffset 口径（行星 → 零；卫星 → 绕行星偏移），
//     ⚠ 不是 GetBodyWorldPosition（那是递归到恒星的绝对位置，地球绕日 120,000 km —— 见 §0.2 I3 的踩坑）；
//   · dir(tile) = 该天体 PlanetLayer 的 Find.WorldGrid.GetTileCenter(tile).normalized（固连系，不含自转相位）
// 天体自转未建模 → 地球锚点位置恒定；月球锚点随公转平移（本期静态初始化，不刷新，见 §12）
// 物理层对 IsMovable=false 已有系统性跳过（ApplyPendingImpulses L823 / UpdateAllMovements L859）
// 渲染/可视化管理器须按 IsSurfaceAnchor 过滤，不得当飞船绘制

public class ConstellationGameComp : GameComponent
{
    private List<Constellation> constellations;
    private Dictionary<int, HashSet<int>> reverseIndex;       // groupId → 星座Id集（多归属）
    private Dictionary<int, int> settlementToAnchor;          // WorldObject.ID → 锚点 groupId
    // EnsureAnchorGroup(woId)：查 Settlement → tile → 天体 → 建锚点 group（懒创建，防重复）
    // ReleaseAnchorGroup(groupId)：最后引用移除 / 据点销毁 → DestroyGroup（复用收尸链路）
}
```

设计要点：

- **单一事实源**：成员元数据只存星座侧；reverseIndex 是派生物，任何时刻可由 `constellations` 全量重建 → 杜绝双写不一致。
- **多归属**：reverseIndex 用 `HashSet<int>`，天然支持一颗星属于多个星座。
- **无派生缓存**：聚合查询（成员数/在轨数/按中心天体分布）不做常驻缓存——星座规模小（典型 <50 成员），查询时遍历即可；后续仅在确成热路径后再加脏标记缓存。

## 6. 触发器设计（仅 2 个）

| 触发器 | 挂点 | 维护动作 |
|---|---|---|
| **加入** | `AddMember(groupId)`（组件自身，统一）；`AddSettlementMember(cid, woId)` 便捷入口（内部 `EnsureAnchorGroup` → `AddMember`） | 校验（圆轨 或 锚点）+ reverseIndex 同步 |
| **被销毁** | 订阅 `SpaceGameComp.GroupDestroyed`（[DestroyGroup](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L266-L297) 内 fire）——卫星与锚点 group **统一**走此事件 | 按 reverseIndex 从**全部**所属星座移除成员 + 索引同步；锚点 group 额外清理 `settlementToAnchor` |

**锚点惰性回收**：据点被摧毁（原版无事件）→ 星座查询 `GetMembersWithState` 时对锚点成员反查 `Settlement.Destroyed` → 移除成员 + `ReleaseAnchorGroup`（DestroyGroup）→ 星座收尸链路自动完成剩余清理。

**被否决的触发器**（早期方案有 4 个，讨论后砍掉 2 个）：

| 触发器 | 否决原因 |
|---|---|
| 退出圆轨 | 资格保留语义下不触发任何结构维护；在轨状态由查询实时读 `group.IsCircularOrbit` |
| 改变归属（阵营归属） | 查询实时读 `group.FactionId`，同理无需维护 |

> 术语确认：「改变归属」指**阵营归属**（FactionId 变化），非中心天体。A 路线（薄到底）下它不需要触发器。

**审计结论（供实现参考）**：销毁路径的调用点分散（BoardingManager/战斗均调用 `DestroyGroup`），但 `DestroyGroup` 是**唯一收束点**，加一个事件即可覆盖全部路径，与 `OnGroupDestroyed → CombatManager` 先例一致。

## 7. 核心功能模块

| 模块 | 职责 |
|---|---|
| M1 星座 CRUD | Create/Delete/Rename/FindByName；ConstellationId 扫 max+1 |
| M2 成员管理 | AddMember（含校验）/ RemoveMember / MoveMember（跨星座 = remove + add，多归属下天然支持） |
| M3 生命周期联动 | 订阅 GroupDestroyed → 收尸清理（全部所属星座 + 索引同步 + settlementToAnchor）；锚点惰性回收（查询侧反查 Settlement.Destroyed） |
| M4 查询/枚举 | 实时合并组状态，见 API 清单 |
| M5 序列化 | ExposeData 全链 + 读档重建 reverseIndex / settlementToAnchor + 悬挂引用校验 |

**API 清单**：

```csharp
// M1 星座
Constellation GetConstellation(int id);
Constellation FindByName(string name);
int CreateConstellation(string name);
void DeleteConstellation(int id);
// M2 成员（统一 group 语义）
bool AddMember(int cid, int groupId);        // 校验：group 存在 / 圆轨或锚点 / 星座内去重
bool AddSettlementMember(int cid, int worldObjectId);  // 便捷：EnsureAnchorGroup → AddMember
bool RemoveMember(int cid, int groupId);
// 多归属反查
IReadOnlyCollection<int> GetConstellationIdsOfGroup(int groupId);
// M4 查询（实时读）
IEnumerable<(ConstellationMember m, SpaceEntityGroup g)> GetMembersWithState(int cid);
```

## 8. 组件交互

| 组件 | 交互 | 方向 |
|---|---|---|
| SpaceGameComp | 读 `groups` 取成员轨道状态；新增 `GroupDestroyed` 事件（唯一侵入点） | 读 + 订阅 |
| CelestialBodyManager | 成员组 `CelestialBodyId` 用于按中心天体聚合（查询侧只读） | 只读 |
| CombatManager | 击毁走 `DestroyGroup` 统一路径，星座侧自动收尸 | 间接 |
| WorldObjectsHolder（原版） | 锚点 group 创建：读 `Settlement`（tile/Faction/Destroyed）+ `Find.WorldGrid.GetTileCenter(tile)` 定位；据点销毁走星座查询侧惰性校验 | 只读 |
| 3D 渲染 / SpaceGroupVisualManager | 锚点 group 按 `IsSurfaceAnchor` 过滤，不当飞船绘制 | 只读 |
| IPayloadDeployer（未来） | 部署卫星入轨后调 `AddMember` → 自动触发「加入」 | 写 |
| OrbitalEntityCatalog（未来） | 属性枚举（Catalog）与归属分组（星座）两层互补，互不依赖 | 独立 |

## 9. 序列化要点

- `Constellation` / `ConstellationMember` 全 `IExposable`；成员列表 `Scribe_Collections(LookMode.Deep)`。
- 读档顺序：`LoadGameComponentNow` → 重建 reverseIndex + settlementToAnchor（由 `constellations` 全量推导，锚点成员经 `IsSurfaceAnchor` 识别）→ 校验悬挂引用（groupId 不在 `SpaceGameComp.groups` → 移除成员 + Log.Warning）。若此刻 groups 未就绪，**惰性延后到首次查询**。
- ConstellationId 分配器读档后重新扫 max+1（与 AllocGroupId 行为一致，防 id 复用冲突）。

## 10. 设计决策记录

| # | 决策 | 结论 | 理由 |
|---|---|---|---|
| D1 | 系统定位边界 | **薄层**：只做组织/列表维护 | 轨道保持等能力复用 Group 既有 API；符合 PFL 机制层分工，不过度设计 |
| D2 | Group 归属语义 | **允许多归属** | 一颗中继星可同时属多个星座（通信 + 对月链路）；用反查索引实现 |
| D3 | 成员引用粒度 | **带元数据成员**（结构保留） | 为未来 Walker 星座/补网预留，但本期不赋值（role 空 / slot=-1） |
| D4 | 星座实例来源 | **纯运行时动态创建** | 无 Def 体系膨胀，符合机制层定位 |
| D5 | 维护模式 | **零 Tick + 纯事件驱动** | 星座只在变化时维护、调用时起作用；同步完成不攒批 |
| D6 | 触发器数量 | **2 个**（加入/被销毁） | 退出圆轨/阵营归属变化实时读即可，无派生缓存可失效 |
| D7 | UI 范围 | **纯 API** | 本期不写窗口，DMS:NF 侧需要时再提供 |
| D8 | 成员准入与离轨语义 | **仅圆轨可加入 + 资格保留** | 圆轨是准入门槛（排除深空自由飞行体/导弹）；退出圆轨不踢出（资格 = 组织身份）。依据：任何机动（规划/燃烧/修正烧）都触发 `ExitCircularOrbit`（ManeuverPlanner L648、SpaceGameComp ApplyPendingImpulses），踢出会让星座成员形同虚设；"有效成员"由查询层实时过滤 |
| D9 | 成员类型泛化 | **⚪ 已废弃**（被 D11 锚点方案替代） | 曾拟 Orbital + GroundSettlement 双 kind + 双表 reverseIndex；Settlement 是原版类无法实现接口，复杂度高，弃用 |
| D10 | 成员统一视图 | **⚪ 已废弃**（被 D11 锚点方案替代） | 曾拟 `IConstellationMember` 视图接口 + 双 adapter；锚点方案打回单类型后不再需要 |
| D11 | 地表据点入编 | **锚点 group（`IsSurfaceAnchor` 合成不动 Group）** | 每个据点懒创建锚点 group 入 `SpaceGameComp.groups`（`IsMovable=false` / `IsCollidable=false`，物理层已有系统跳过 ApplyPendingImpulses L823 / UpdateAllMovements L859）；成员类型统一为 groupId，星座核心最薄；位置 = `bodyCenter + R_body × dir(tile)`（天体自转未建模 → 解析简单，`GetTileCenter` 现成）；为未来天地统一位置（组网通信）铺路 |

## 11. 施工待办（2026-09-10 首版：全部 ✅，游戏内自检 ⬜）

- [x] 新建 `Base/Game/ConstellationGameComp.cs`（组件 + Constellation + ConstellationMember 同文件，参考 BoardingManager 风格）
- [x] `SpaceGameComp.DestroyGroup` 新增 `event Action<int> GroupDestroyed` 并 fire（第 2.7 步，早于实体注销）
- [x] 惰性订阅：首次使用时 subscribe GroupDestroyed（避开构造顺序问题）；`FinalizeInit` 再补一次
- [x] `SpaceEntityGroup` 新增 `IsSurfaceAnchor` / `anchorWorldObjectId` 字段 + 锚点位置初始化（`bodyCenter + R_body × dir(tile)`）
- [x] `EnsureAnchorGroup` / `ReleaseAnchorGroup` + `settlementToAnchor` 登记表（懒创建防重复）
- [x] `AddMember`（准入：圆轨 或 锚点）+ `AddSettlementMember` 便捷入口
- [x] 锚点惰性回收：查询 `GetMembersWithState` 时反查 `Settlement` 存活 → 移除 + DestroyGroup 锚点
- [x] 渲染/可视化管理器按 `IsSurfaceAnchor` 过滤锚点 group
- [x] 读档：重建 reverseIndex + settlementToAnchor + 悬挂引用校验（必要时惰性延后到首次查询）
- [x] 单测：准入判定 / 结果码优先级 / 锚点位置 / 多归属反查索引（`ConstellationCoreTests`，净核心；不记数，见上）
- [x] 编译 + 既有单测全绿（`tools/test-all.ps1` 9 步全绿）
- [ ] **游戏内自检**：dev mode → Debug 菜单 → 「PFL 测试」→「90 场景 · 星座」→「星座自检（API 全链）」（**不依赖场景**：圆轨/非圆轨样本自造探针 group；仅锚点段需要一个存活据点，正常存档必有）
- [ ] **组件级行为验证**（上述自检 PASS 即视为覆盖）：CRUD / 销毁收尸 / 悬挂校验 / 序列化往返 —— 组件编排离不开 RimWorld 运行时，按 `BoardingMathTests` 同口径不做脱离游戏的单测


## 12. 后续扩展点（本期不做）

- **元数据启用**：role / slotIndex / deployedBy 字段赋值，支持 Walker 槽位布局、按角色调度。
- **锚点位置精度**：锚点 group 本期静态初始化（编组用途，不参与碰撞/战斗）；未来组网通信需精确位置时挂解析刷新（复用圆轨懒缓存机制），并落实"世界 tile → 天体归属"映射（月球 tile 链：WorldGenStep_MoonTiles / RuntimePlanetLayerService）。
- **UI**：星座列表窗口 + 成员状态总览（复用 ManeuverQueueWindow 风格）。
- **厚层能力**（若 DMS:NF 需要）：星座级轨道保持指令统一下发、缺员检测补网提示——届时再评估是否引入脏标记缓存。
- **IPayloadDeployer 接入**：部署参数携带 constellationId → 入轨后自动 AddMember。

---

## English Translation

# PioneerFrameworkLite (PFL) Constellation Networking System Design

> Created: 2026-08-28
> Positioning: A "named grouping" organization layer for orbital entities / surface outposts — maintains "constellation list → Group members" (satellite groups or outpost anchor groups) membership relations, providing the mechanism-layer interface for managing satellites after DMS:NF payload deployment.
> Form: GameComp-type application component (standalone GameComponent), zero-Tick, purely event-driven, pure API.
>
> **Status markers**: ⬜ Todo ｜ 🔵 In Progress ｜ 🟡 Pending Verification ｜ ✅ Completed ｜ ⚪ Deprecated

---

## 0. Construction Status (2026-09-10)

> **Current: v1 landed ✅ 0 compile errors / 67 pure tests green / DLL rebuilt; ⬜ pending in-game self-test.**

**Finalized decisions (see §10)**: thin-layer positioning ｜ multi-membership ｜ metadata fields reserved but inactive ｜ pure runtime without Defs ｜ zero-Tick + 2 structural triggers ｜ pure API without UI ｜ admission: circular orbit or anchor group + eligibility retained ｜ surface outpost = anchor group (single member type).

### 0.1 v1 Implementation Landing Points (2026-09-10)

| Item | Location |
|---|---|
| Component | `Base/Game/ConstellationGameComp.cs` (component + `Constellation` + `ConstellationMember` in same file, BoardingManager style) |
| Pure core | `Base/Game/ConstellationCore.cs`: admission check / anchor position resolution / multi-membership index container (`ConstellationIndex`); linked into pure test project (net8) |
| Cleanup event | `SpaceGameComp.GroupDestroyed` (fired at `DestroyGroup` step 2.7 — before entity unregistration and UnregisterGroup, so subscribers can still read group identity fields) |
| Anchor fields | `SpaceEntityGroup.IsSurfaceAnchor` / `anchorWorldObjectId` (serialized; old saves default to non-anchor) |
| Spatial index isolation | `SpaceGameComp.GetGridForGroup` returns null directly for `IsSurfaceAnchor` (covers Register / Sync / Destroy call sites at once) |
| Render isolation | `SpaceGroupVisualManager` main draw loop adds `!IsSurfaceAnchor` |
| In-game self-test | `Base/Debug/ConstellationSelfTest.cs` + debug tab "90 Scenarios · Constellation → Constellation Self-Test (Full API Chain)" |
| Unit tests | `PioneerFramework.Pure.Tests/ConstellationCoreTests.cs` (admission truth table / result code priority / anchor position / index add-remove symmetry; **test counts intentionally omitted here** — numbers drift, drifted twice on 2026-09-14) |

### 0.2 New Decisions Made During Implementation (Not in Original Draft)

| # | Decision | Conclusion | Rationale |
|---|---|---|---|
| I1 | Anchor group `IsActive` | **false** (design only wrote `IsMovable`/`IsCollidable` = false) | Nearly all ship consumers iterating `groups` across the codebase (rendering / targeting / target lists / combat grid / rendezvous candidates, ~30 places) gate on `IsActive` first — setting false covers all sites at once without patching `IsSurfaceAnchor` everywhere; explicit filters also kept in `GetGridForGroup` and draw loop as double insurance. Semantically accurate too: an anchor is not an "active" entity |
| I2 | Anchor celestial body ownership | `ResolveBodyIdForTile`: reverse-lookup body by PlanetLayer, fall back to Earth (bodyId 1) if unmatched | §12 lists "world tile → celestial body mapping" as a follow-up item; minimal version added here (iterates bodies matching layer) so Moon outposts directly map to Moon without blocking future refinement |
| I3 | Anchor position frame | **Group coordinate frame** (root planet = origin): `bodyPosInGroupFrame + bodyFixedDir × R_body`, **excluding rotation phase**. Body position uses `SpaceEntityGroup.GetCentralBodyOffset` convention (planet → zero; moon → offset around planet) | Group frame is the shared convention for collision checks (`SpaceGameComp.GetBodyWorldOffset`), circular orbit resolution (`GetCircularPositionAtTick`), and N-body integration (`NBodyIntegrator` uses `GetBodyLocalPosition`); anchors must match. ⚠ **Initial version mistakenly used `CelestialBodyManager.GetBodyWorldPosition`** (recursive to star absolute position, Earth solar `orbitRadius` = 120,000 km) → exposed by 2026-09-10 game log `pos=(116920,3284,-3453)km`: Earth anchor flung 120k km away and time-varying with Earth's orbit (invalidating even "static initialization") |
| I6 | Self-test verification frame for "anchor position" | Independently back-derive using `group.GetCentralBodyOffset`, without recomputing inputs from the implementation under test | Initial self-test shared the same bug as the implementation (both called `GetBodyWorldPosition`) → the 120k km frame error passed. **Lesson: self-tests must not reuse intermediate values of the code under test, or they only verify self-consistency instead of correctness**; now also adds the hard check "root planet anchor `|pos| == R_body`" independent of absolute body position |
| I4 | Post-load rebuild scope | Reverse index and anchor registry **are not serialized**, lazily rebuilt after load | Derived data not persisted = no second source of truth; first call when `indexesReady=false` rebuilds (dangling ref validation + intra-constellation dedup + rebuild index and registry) |
| I5 | Anchor release timing | Once member removal leaves "zero constellation references", immediately `DestroyGroup` (`MaybeReleaseAnchor`) | Implements §5 comment "last reference removed → DestroyGroup"; destroyed-outpost lazy reclamation reuses the same path |

### 0.3 Test Coverage Honesty Statement

- **Pure tests cover**: all pure logic in `ConstellationCore` / `ConstellationIndex` (admission, result codes, anchor position, index add/remove).
- **Component orchestration has no unit tests** (reading groups / Scribe saves / event cleanup all require the RimWorld runtime, same policy as `BoardingMathTests`) → covered instead by **in-game self-test**: CRUD, admission rejection (including "active but not circular orbit"), circular member enrollment/dedup/multi-membership, anchor creation and dedup, anchor excluded from spatial index, anchor position (**independent convention** check, see §0.2 I6), **bidirectional cleanup** for circular and anchor members, anchor release on constellation deletion.
  Self-test is **scenario-independent**: circular / non-circular member samples are **self-created probe groups** (no entity / non-collidable / non-movable); the only external dependency is "one living outpost exists in the world" (anchor section). Never touches real ships; cleans up after itself leaving no save residue.

---

## 1. Background (Problem)

PFL orbital entity management is centralized in `SpaceGameComp` (`groups` dictionary), but lacks an **organization/naming layer**:

1. **Satellites have no "group membership" concept**: DMS:NF payload deployment (`IPayloadDeployer`, R10 mandates deployed entities enter independent Groups) will generate many satellites, and players/factions cannot organize them by purpose (e.g., "Comms Constellation", "Recon Constellation").
2. **Existing enumeration plans are attribute-only**: `OrbitalEntityCatalog` in the PFL closed-loop plan enumerates by defName/type/faction — an "attribute query" dimension; it **lacks the "ownership/purpose grouping"** dimension (constellations fill this gap).
3. **Constellation ≠ Group**: `SpaceEntityGroup` is the smallest orbital unit (1 satellite = 1 Group); a constellation is a "group of groups" — a cross-Group logical collection, semantically above existing group concepts.

## 2. Positioning and Design Principles

One-line positioning: **thin-layer organizational component** — maintains "constellation list → Group members" grouping relations above `SpaceGameComp`, without touching physics/orbits/burns; all orbital capabilities reuse existing Group APIs.

| Principle | Details |
|---|---|
| **Zero-Tick** | Does not override `GameComponentTick`. Constellations only perform maintenance when members join or are destroyed; zero overhead otherwise |
| **Pure event-driven** | Maintenance actions are triggered by events and **complete synchronously in the same frame**, no queuing or batching |
| **Real-time queries** | Constellations only do work when called; queries read `SpaceGameComp.groups` live with no derived cache → zero drift risk |
| **Pure runtime** | Constellation instances are created dynamically at runtime, no Defs, no registration (GameComponent subclasses auto-instantiate) |
| **Pure API** | No UI in this phase; provides only external API and unit tests |

## 3. Core Concepts

| Concept | Definition |
|---|---|
| **Constellation** | Named grouping instance: `ConstellationId + Name + member list`. Created purely at runtime, player-renamable |
| **Member (ConstellationMember)** | Reference to an orbital Group (`groupId`), unifying satellite/station or **anchor group**; carries optional metadata (role/slotIndex/deployedBy, inactive in this phase) |
| **Anchor group (AnchorGroup)** | Synthetic immobile Group for a surface outpost: `IsMovable=false` / `IsCollidable=false` / `IsSurfaceAnchor=true`, position = `bodyCenter + R_body × dir(tile)`; outpost enrollment = lazily create anchor group then add as normal group |
| **Multi-membership** | One Group may belong to multiple constellations simultaneously (e.g., a satellite in both comms and Earth-Moon relay constellations) |
| **Reverse index (reverseIndex)** | Derived index `groupId → set of constellation IDs`, single table, incrementally maintained by triggers, rebuilt on load |
| **Trigger** | The only two entry points for constellation maintenance: member added, member destroyed |
| **Admission criteria** | Circular orbit (`IsCircularOrbit == true`) **or** anchor group (`IsSurfaceAnchor == true`); free-flying deep-space objects / missiles / maneuvering ships cannot join |
| **Eligibility retention** | Membership = organizational identity, decoupled from orbital state: exiting circular orbit / maneuvering does not kick members out; state queries read live; "effective members" filtering happens at query layer |
| **Unified member invalidation** | All members (satellites + anchors) clean up via `GroupDestroyed` event; anchor group's "outpost destroyed" has no vanilla event → constellation query side performs **lazy validation** (`anchorWorldObjectId` maps to `Settlement.Destroyed` → remove + DestroyGroup anchor) |

## 4. Overall Architecture

```
ConstellationGameComp : GameComponent            ← standalone component, no GameComponentTick override
├── List<Constellation> constellations           ← core data (IExposable, single source of truth)
├── Dictionary<int, HashSet<int>> reverseIndex   ← derived index: groupId → constellation ID set (multi-membership)
├── Dictionary<int, int> settlementToAnchor      ← outpost → anchor group registry (prevents dupes + lazy reclamation)
├── ConstellationId allocator (scan max+1, same rule as AllocGroupId)
└── Lazy event subscription (subscribes on first use, avoids GameComponent construction order issues)

     reads groups             subscribes GroupDestroyed
SpaceGameComp.groups  ←  new event inside DestroyGroup (sole intrusion point)
```

- Constructor / first use lazily subscribes to the destroy event on `SpaceGameComp` (RimWorld does not guarantee GameComponent construction order, so fetching the component during construction may return null).
- Sole intrusion into existing code: add `public event Action<int> GroupDestroyed;` inside `SpaceGameComp.DestroyGroup`, fired at the same spot as existing `OnGroupDestroyed → CombatManager`.

## 5. Data Structure Design

```csharp
/// Member: an orbital Group (groupId) inside a constellation, unifying satellite/station or anchor group; optional metadata
public struct ConstellationMember : IExposable
{
    public int groupId;                   // Unique key: no duplicates within the same constellation
    public string role;                   // Role tag ("comms"/"nav"/"relay"…) — inactive in this phase, empty
    public int slotIndex;                 // Slot number, -1 = unassigned (reserved for Walker phase layout) — inactive in this phase
    public string deployedBy;             // Deployment source payload Def name (for traceability) — inactive in this phase
}

public class Constellation : IExposable
{
    public int ConstellationId;              // Independent allocator (scan max+1)
    public string Name;                      // Renamable
    public List<ConstellationMember> Members;   // Single source of truth
}

// ── Anchor group: synthetic group for surface outposts (borrows SpaceGameComp group channel, keeping single member type) ──
// New fields on SpaceEntityGroup: public bool IsSurfaceAnchor = false;  public int anchorWorldObjectId = -1;
// Position = bodyPosInGroupFrame + R_body × dir(tile):
//   · Frame = **group coordinate frame (root planet = origin)**, same as collision / circular orbit / N-body integration;
//   · bodyPosInGroupFrame uses SpaceEntityGroup.GetCentralBodyOffset (planet → zero; moon → offset around planet),
//     ⚠ NOT GetBodyWorldPosition (recursive to star absolute pos, Earth solar 120,000 km — see §0.2 I3 pitfall);
//   · dir(tile) = Find.WorldGrid.GetTileCenter(tile).normalized for that body's PlanetLayer (body-fixed, no rotation phase)
// Body rotation not modeled → Earth anchor position constant; Moon anchor translates with orbit (static init in this phase, no refresh, see §12)
// Physics layer systematically skips IsMovable=false (ApplyPendingImpulses L823 / UpdateAllMovements L859)
// Rendering/visual manager must filter by IsSurfaceAnchor and never draw as a ship

public class ConstellationGameComp : GameComponent
{
    private List<Constellation> constellations;
    private Dictionary<int, HashSet<int>> reverseIndex;       // groupId → constellation ID set (multi-membership)
    private Dictionary<int, int> settlementToAnchor;          // WorldObject.ID → anchor groupId
    // EnsureAnchorGroup(woId): lookup Settlement → tile → body → create anchor group (lazy creation, deduped)
    // ReleaseAnchorGroup(groupId): last ref removed / outpost destroyed → DestroyGroup (reuses cleanup chain)
}
```

Key design points:

- **Single source of truth**: member metadata lives only on the constellation side; reverseIndex is derived and can be fully rebuilt from `constellations` at any time → eliminates dual-write inconsistency.
- **Multi-membership**: reverseIndex uses `HashSet<int>`, natively supporting one satellite in multiple constellations.
- **No derived cache**: aggregate queries (member count / in-orbit count / distribution by central body) avoid persistent caches — constellations are small (typically <50 members), so iterating on query suffices; add dirty-flag caching later only if it becomes a hot path.

## 6. Trigger Design (Only 2)

| Trigger | Hook Point | Maintenance Action |
|---|---|---|
| **Add** | `AddMember(groupId)` (component itself, unified); `AddSettlementMember(cid, woId)` convenience entry (internally `EnsureAnchorGroup` → `AddMember`) | Validate (circular orbit or anchor) + sync reverseIndex |
| **Destroyed** | Subscribe `SpaceGameComp.GroupDestroyed` (fired inside [DestroyGroup](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L266-L297)) — satellites and anchor groups **share** this event | Remove member from **all** owning constellations via reverseIndex + sync index; anchor groups also clean `settlementToAnchor` |

**Anchor lazy reclamation**: outpost destroyed (no vanilla event) → constellation query `GetMembersWithState` checks `Settlement.Destroyed` for anchor members → remove member + `ReleaseAnchorGroup` (DestroyGroup) → constellation cleanup chain automatically finishes the rest.

**Rejected triggers** (early proposal had 4; 2 cut after discussion):

| Trigger | Rejection Reason |
|---|---|
| Exit circular orbit | Under eligibility-retention semantics, no structural maintenance fires; orbital status read live from `group.IsCircularOrbit` |
| Change ownership (faction) | Read live from `group.FactionId`, same reasoning — no maintenance needed |

> Terminology note: "change ownership" means **faction ownership** (FactionId change), not central body. Under Route A (thin to the core) it needs no trigger.

**Audit conclusion (for implementation reference)**: destroy call sites are scattered (BoardingManager / combat all call `DestroyGroup`), but `DestroyGroup` is the **sole convergence point**; adding one event there covers all paths, matching the `OnGroupDestroyed → CombatManager` precedent.

## 7. Core Functional Modules

| Module | Responsibility |
|---|---|
| M1 Constellation CRUD | Create/Delete/Rename/FindByName; ConstellationId scans max+1 |
| M2 Member management | AddMember (with validation) / RemoveMember / MoveMember (cross-constellation = remove + add, natively supported under multi-membership) |
| M3 Lifecycle linkage | Subscribe GroupDestroyed → cleanup (all owning constellations + index sync + settlementToAnchor); anchor lazy reclamation (query-side check of Settlement.Destroyed) |
| M4 Query / enumeration | Live merge of group states, see API list |
| M5 Serialization | Full ExposeData chain + post-load rebuild of reverseIndex / settlementToAnchor + dangling reference validation |

**API List**:

```csharp
// M1 Constellation
Constellation GetConstellation(int id);
Constellation FindByName(string name);
int CreateConstellation(string name);
void DeleteConstellation(int id);
// M2 Members (unified group semantics)
bool AddMember(int cid, int groupId);        // Validation: group exists / circular orbit or anchor / dedup within constellation
bool AddSettlementMember(int cid, int worldObjectId);  // Convenience: EnsureAnchorGroup → AddMember
bool RemoveMember(int cid, int groupId);
// Multi-membership reverse lookup
IReadOnlyCollection<int> GetConstellationIdsOfGroup(int groupId);
// M4 Queries (live reads)
IEnumerable<(ConstellationMember m, SpaceEntityGroup g)> GetMembersWithState(int cid);
```

## 8. Component Interactions

| Component | Interaction | Direction |
|---|---|---|
| SpaceGameComp | Read `groups` for member orbital state; new `GroupDestroyed` event (sole intrusion point) | Read + Subscribe |
| CelestialBodyManager | Member group `CelestialBodyId` used for aggregation by central body (read-only query side) | Read-only |
| CombatManager | Destruction goes through unified `DestroyGroup` path; constellation side auto-cleans | Indirect |
| WorldObjectsHolder (vanilla) | Anchor group creation: read `Settlement` (tile/Faction/Destroyed) + `Find.WorldGrid.GetTileCenter(tile)` for positioning; outpost destruction handled by query-side lazy check | Read-only |
| 3D rendering / SpaceGroupVisualManager | Filter anchor groups by `IsSurfaceAnchor`, never draw as ships | Read-only |
| IPayloadDeployer (future) | After deploying satellite to orbit, call `AddMember` → auto-triggers "Add" | Write |
| OrbitalEntityCatalog (future) | Attribute enumeration (Catalog) and ownership grouping (Constellation) are complementary, independent layers | Independent |

## 9. Serialization Highlights

- `Constellation` / `ConstellationMember` are fully `IExposable`; member list uses `Scribe_Collections(LookMode.Deep)`.
- Load order: `LoadGameComponentNow` → rebuild reverseIndex + settlementToAnchor (fully derived from `constellations`, anchor members identified via `IsSurfaceAnchor`) → validate dangling references (groupId not in `SpaceGameComp.groups` → remove member + Log.Warning). If groups are not ready yet, **lazily defer to first query**.
- ConstellationId allocator rescans max+1 after load (matches AllocGroupId behavior, prevents ID reuse conflicts).

## 10. Design Decision Log

| # | Decision | Conclusion | Rationale |
|---|---|---|---|
| D1 | System boundary | **Thin layer**: only org/list maintenance | Orbit keeping etc. reuse existing Group APIs; matches PFL mechanism-layer split, avoids over-engineering |
| D2 | Group membership semantics | **Allow multi-membership** | One relay satellite can belong to multiple constellations (comms + Earth-Moon relay); implemented via reverse index |
| D3 | Member ref granularity | **Member with metadata** (struct reserved) | Reserved for future Walker constellations/replenishment, unassigned in this phase (role empty / slot=-1) |
| D4 | Constellation instance source | **Pure runtime dynamic creation** | No Def bloat, matches mechanism-layer positioning |
| D5 | Maintenance mode | **Zero-Tick + pure event-driven** | Constellations maintain only on change, act only on call; synchronous completion without batching |
| D6 | Trigger count | **2** (add / destroyed) | Orbit exit / faction change are read live; no derived cache to invalidate |
| D7 | UI scope | **Pure API** | No window in this phase; add when DMS:NF side needs it |
| D8 | Admission & orbit-exit semantics | **Circular orbit only on join + eligibility retained** | Circular orbit is the admission gate (excludes free-flying deep-space objects / missiles); exiting circular orbit does not kick (eligibility = organizational identity). Reason: any maneuver (plan/burn/correction) calls `ExitCircularOrbit` (ManeuverPlanner L648, SpaceGameComp ApplyPendingImpulses), so kicking would cripple constellations; "effective members" filtered live at query layer |
| D9 | Member type generalization | **⚪ Deprecated** (replaced by D11 anchor scheme) | Considered Orbital + GroundSettlement dual kind + dual reverseIndex tables; Settlement is a vanilla class unable to implement interfaces, high complexity, dropped |
| D10 | Unified member view | **⚪ Deprecated** (replaced by D11 anchor scheme) | Considered `IConstellationMember` view interface + dual adapters; unnecessary once anchor scheme collapsed back to single type |
| D11 | Surface outpost enrollment | **Anchor group (`IsSurfaceAnchor` synthetic immobile Group)** | Lazily create anchor group per outpost in `SpaceGameComp.groups` (`IsMovable=false` / `IsCollidable=false`; physics systematically skips ApplyPendingImpulses L823 / UpdateAllMovements L859); member type stays unified as groupId, constellation core stays thinnest; pos = `bodyCenter + R_body × dir(tile)` (body rotation unmodeled → simple analytics, `GetTileCenter` ready-made); paves way for unified space-ground positioning (comms networking) |

## 11. Construction Todo (2026-09-10 v1: all ✅, in-game self-test ⬜)

- [x] Create `Base/Game/ConstellationGameComp.cs` (component + Constellation + ConstellationMember in same file, BoardingManager style)
- [x] Add `event Action<int> GroupDestroyed` to `SpaceGameComp.DestroyGroup` and fire it (step 2.7, before entity unregistration)
- [x] Lazy subscription: subscribe GroupDestroyed on first use (avoid construction order issues); supplement in `FinalizeInit`
- [x] Add `IsSurfaceAnchor` / `anchorWorldObjectId` fields to `SpaceEntityGroup` + anchor position initialization (`bodyCenter + R_body × dir(tile)`)
- [x] `EnsureAnchorGroup` / `ReleaseAnchorGroup` + `settlementToAnchor` registry (lazy creation, deduped)
- [x] `AddMember` (admission: circular orbit or anchor) + `AddSettlementMember` convenience entry
- [x] Anchor lazy reclamation: query `GetMembersWithState` checks `Settlement` liveness → remove + DestroyGroup anchor
- [x] Rendering/visual manager filters anchor groups by `IsSurfaceAnchor`
- [x] Post-load: rebuild reverseIndex + settlementToAnchor + dangling reference validation (lazily deferred to first query if needed)
- [x] Unit tests: admission check / result code priority / anchor position / multi-membership reverse index (`ConstellationCoreTests`, pure core; count omitted, see above)
- [x] Build + existing unit tests all green (`tools/test-all.ps1` 9 steps green)
- [ ] **In-game self-test**: dev mode → Debug menu → "PFL Tests" → "90 Scenarios · Constellation" → "Constellation Self-Test (Full API Chain)" (**scenario-independent**: circular/non-circular samples use self-created probe groups; only the anchor section needs one living outpost, present in any normal save)
- [ ] **Component-level behavior verification** (covered once above self-test PASSes): CRUD / destroy cleanup / dangling check / serialization round-trip — component orchestration depends on RimWorld runtime, so per `BoardingMathTests` policy no headless unit tests

## 12. Future Extension Points (Not in This Phase)

- **Metadata activation**: assign role / slotIndex / deployedBy fields to support Walker slot layouts and role-based dispatch.
- **Anchor position accuracy**: anchor groups are statically initialized in this phase (grouping only, no collision/combat); when future comms networking needs exact positions, attach analytical refresh (reusing circular orbit lazy cache) and implement "world tile → celestial body" mapping (Moon tile chain: WorldGenStep_MoonTiles / RuntimePlanetLayerService).
- **UI**: constellation list window + member status overview (reusing ManeuverQueueWindow style).
- **Thick-layer capabilities** (if DMS:NF needs them): constellation-wide orbit-keeping command dispatch, gap detection/replenishment alerts — evaluate dirty-flag caching then.
- **IPayloadDeployer integration**: deployment params carry constellationId → auto `AddMember` on orbital insertion.
