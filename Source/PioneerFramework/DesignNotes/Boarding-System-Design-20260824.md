> [English Translation](#english-translation)

---
design_type: design
created_at: 2026-08-24
---

# 先驱框架Lite（PFL）跳帮（登舰突击）系统设计

> 创建日期：2026-08-24
> 定位：太空战斗的近距夺取玩法——单兵 EVA 突击 + 穿梭机运兵登陆，与空间站对射（远程）互补成完整攻防链。
> 参照：RimWorld 远行队（Caravan）"Map pawn ⇄ 世界层对象"二象性范式；RW 原版降落选位交互。
>
> **状态标记**：⬜ 待办 ｜ 🔵 进行中 ｜ 🟡 待验证 ｜ ✅ 已完成 ｜ ⚪ 已废弃

---

## 0. 施工状态（2026-08-25）

> **当前：主体实现完成，游戏内全链已验证 ✅，余留 4 项验收待游戏内验证 🟡（存档 / UI 实操 / 击毁全灭 / 撤离升空）。**

**已完成并验证（游戏日志实证）**：
- ✅ 单兵 EVA 全链：起飞 → 专属持续引导 → 降落判定（dist 393m / relv 2.2）→ pawn Spawn 进目标站 Map
- ✅ 3 兵多点突入：Y 轴隔离互不干扰，3 个分散落点全部降落
- ✅ 穿梭机：Thing→3D 起飞 → 降落（dist 378m / relv 11）→ 停靠 Thing + 乘客下船
- ✅ 测试基建：BoardingTestScenarios（4 场景）+ Window_BoardingTest（面板）+ 探针/详细日志/结算历史/着陆验证
- ✅ 71/71 单测通过（BoardingMath 9 + MapCoordMapper 6 + 既有）

**已实现待游戏内验证 🟡**：
- 🟡 飞行中存档/读档（BoardingUnit 重建 + 懒解析 + 自驱引导自动恢复）
- 🟡 布置跳帮 UI 实操（Window_BoardingPlanner：选单位→进目标站→点落点→出发）
- 🟡 穿梭机飞行中被击毁 = 乘客全灭（代码已实现：TickFlying part 击毁判定）
- 🟡 穿梭机撤离升空（ShuttleId 贯穿两态再起飞）
- 🟡 高速撞击测试（应爆炸，接舷分支不误消费）

**关键实现偏差（相对 §12 决策）**：
- 决策 #12「复用近距离接近引导」**实测否定**，改为 BoardingManager **专属持续引导**（见 §12 修正 + §8.1 新节）。
- 决策 #5 落点机制沿用；坐标映射走 MapCoordMapper 纯重载（新增单测）。

---

## 1. 背景（Problem）

PFL 的太空战斗已有完整远程链路（`CombatManager` 射弹 / 命中 / 提前量，空间站对射是核心玩法），但缺少**近距离夺取**手段：突破了护盾/装甲之后，船体内部没有攻防入口。跳帮 = 直接向目标空间站内部 Map 投送战斗人员，与对射互补。

核心需求：
- 两种投送形态：**单兵 EVA**（小而脆、难命中、可多点突入）与**穿梭机**（大而韧、载人多、可反复往返）。
- 统一架构：一个飞行物体 = 一个物理 group + 一个实体 + 一个编号。
- 士兵本体 = 母船内部 Map 的 pawn，跳帮期间转"未生成"抽象状态，登陆后以原生 pawn 战斗。
- 穿梭机定位 = **通用运输工具**（Map ⇄ 3D 太空 ⇄ Map），跳帮只是其中一种用途；运输模式矩阵见 §5.1。

## 2. 核心概念

| 概念 | 定义 |
|---|---|
| **BoardingUnit** | 跳帮飞行单位。一个在太空中飞行的物体 = 独立 group + 临时 3D 实体 + 编号，由 BoardingManager 登记管理 |
| **落点** | 出发前在目标空间站内部 Map 选定的可站立格，存为目标空间站**局部系 3D 偏移**；空间站在轨道上动，世界目标点每步重算 = `targetGroupPos + 落点偏移` |
| **BoardingMember** | 成员 = 母船 Map pawn 的引用（`LookMode.Reference`）。飞行中 pawn 为未生成（DeSpawn）状态，登陆时 Spawn 进目标 Map |
| **ShuttleId** | 穿梭机稳定身份，贯穿"停泊 Map Thing ⇄ 飞行 3D 实体"两态，撤离升空时用同一 id 重建飞行态 |
| **运输模式** | 穿梭机 = Map ⇄ 3D 太空 ⇄ Map 通用运输。起降端两种类型：普通 Map（RW 原版交互）/ 空间站口袋 Map（PFL 落点机制）。2×2 矩阵四种模式，**第一版只做口袋 ⇄ 口袋**（含跳帮），见 §5.1 |
| **布置跳帮界面** | 起跳前专门 UI：选单位 → 进目标空间站内部 Map → 每单位选落点（可站立格过滤）→ 出发 |

## 3. 架构总览

```
布置跳帮界面（起跳前）
  └─ 选单位（穿梭机 / 单兵 pawn）→ 目标空间站内部 Map 选落点 → 确认出发

BoardingManager（GameComp，唯一管理器：跳帮单位 + 穿梭机全生命周期）
  ├─ 编号：独立递增序列 nextBoardingId，一个飞行物体一个编号，跨 3D/Map 两态身份
  ├─ 起飞：乘客上船(DeSpawn) → 穿梭机销毁 Map Thing / 单兵建实体
  │        → 注册 BoardingUnit → 建临时 3D 实体
  ├─ 飞行：目标 = targetGroupPos + 落点偏移（移动目标点，复用接近引导）
  ├─ 降落：距移动落点 < 阈值 + 相对速度 < 阈值 → 单兵 pawn Spawn 落点 /
  │        穿梭机生成停靠 Thing（继承 ShuttleId）→ 乘客下船 → 注销
  └─ 序列化：nextBoardingId + List<BoardingUnit>（3D 状态快照，载入重建实体）

CombatManager（唯一耦合点）
  └─ 碰撞分派识别分支：跳帮单位低速 → 转降落判定；高速 → 正常船-船碰撞爆炸
```

**职责边界**：BoardingManager **不做**——实体/group 创建（归 SpaceGameComp / 调用方）、Map/pawn 生成（归 SpaceMapGenerator / 跳帮流程）、物理积分（归 SpaceGameComp，BoardingManager 只读位置做逻辑）。

## 4. BoardingManager 设计

文件：`Base/Game/BoardingManager.cs`（`GameComponent`，挂 `Current.Game`，与 SpaceGameComp / CombatManager 平级）

```csharp
public class BoardingUnit : IExposable
{
    public int id;                        // BoardingManager 独立递增编号（跨 3D/Map 两态身份）
    public VesselType type;               // 单兵 / 穿梭机
    public int groupId;                   // 所属物理 group（临时 3D 实体）
    public int entityId;                  // 单兵=该兵实体；穿梭机=穿梭机实体
    public List<BoardingMember> members;  // 乘客池（穿梭机 N / 单兵 1）；BoardingMember 持 Pawn 引用
    public int targetGroupId;             // 目标空间站 group
    public int targetPartId;              // 目标 Part（落点局部系基准）
    public DVector3 landingLocalOffset;   // 落点 = 目标空间站局部系 3D 偏移
    public BoardingState state;           // Flying → Landing → Landed / Done / Destroyed
    // 3D 状态快照（飞行中存档用）：位置/速度/旋转
}
```

- **编号**：`nextBoardingId` 独立递增（与 groupId/entityId 分离——现有 id 是"扫 max+1"式分配，见 `CompDebugShipSpawner.GetNextGroupId`，BoardingManager 用自己的序列避免冲突与扫描）。
- **驱动节奏**：每 2 tick（与 `CombatManager.GameComponentTick` 碰撞同节奏，即物理步），不需要每 tick。
- **存 id 不存对象引用**：groupId/entityId 载入后经 SpaceGameComp 懒解析；BoardingMember 的 Pawn 用 `LookMode.Reference`（RimWorld 原生）。

## 5. 跳帮单位形态

同一基座（无 Map 纯物理 `SpaceEntity` + group + 成员池）的两个配置：

| | 单兵（EVA） | 奥德赛穿梭机 |
|---|---|---|
| 实体 | 无 Map SpaceEntity，2~5m | 无 Map SpaceEntity，50~100m |
| 推进 | `PropulsionData`（EVA 背包，小 ve/ṁ） | `PropulsionData`（强推进，独立机动） |
| 成员 | 1（BoardingMember） | N（乘客池） |
| 耐久 | **小型命中盒 + 少量 HP**：炮火可擦伤，小目标仍难命中 | part HP 装甲；**被击毁 = 乘客全灭** |
| 落点 | 各选一点（可分散多点突入） | 一个停机落点，全体乘客落附近 |

- 每单位**独立 group**（单兵罕见，N 个独立 group 的 `Parallel.ForEach` 积分开销可接受）。
- 接舷/降落判定 = **逐单位独立判定**（group 级），单兵与穿梭机同构。

### 5.1 穿梭机运输模式（2×2 矩阵）

穿梭机是通用运输工具，起降端有两种类型，交互各不同：

| 起端 ↘ 终端 | 普通 Map（地面） | 空间站口袋 Map（太空） |
|---|---|---|
| **普通 Map（地面）** | RW 原版穿梭机（原版已有） | 地面 → 太空（后置） |
| **空间站口袋 Map（太空）** | 太空 → 地面（后置） | 太空 → 太空（**第一版**） |

- **飞行段完全统一**：无 Map 3D 实体 + 移动目标点引导，与起降端类型无关。
- **普通 Map 端**：RW 原版穿梭机交互（地面降落选位，原版已有能力）。
- **口袋 Map 端**：本设计落点机制（可站立格 + 局部系偏移）。
- **第一版范围**：只实现**空间站口袋 ⇄ 空间站口袋**（含跳帮）。太空 ↔ 地面（涉及普通 Map 端）全部后置。
- **后置依赖**：普通 Map 在 3D 太空无现成锚点（RW 普通 Map 无经纬度概念，需先定行星表面方位映射方案），见决策 #16。

## 6. 士兵来源与成员迁移

```
母船内部 Map pawn（Spawn，玩家可操作）
  → 上船/出发：DeSpawn（未生成状态，RimWorld 原生支持长期存在）→ BoardingMember 持有引用
  → 飞行中：不存在于任何 Map，由 BoardingManager 持有
  → 降落：Spawn 到目标空间站 Map 落点（登舱口）→ RimWorld 原生战斗
  → 撤离：存活 pawn 回停靠点 → DeSpawn → 穿梭机升空
```

- **不销毁不重建 pawn**——装备/技能/名字全保留，"转抽象" = 未生成状态。
- 穿梭机被击毁 → 乘客全部杀死（陪葬，本期不做出生/待救援）。
- 空间站守军与入侵者 = RimWorld 原生 pawn 战斗，mod 只负责"转移 + 落点定位"。

## 7. 布置跳帮界面

- 起跳前**专门界面**（非查看模式内标点）：选参与单位 → 进入目标空间站内部 Map 视图 → 每单位选落点 → 确认出发。
- **落点 = 可站立格**：用 `cell.Walkable(map)` 过滤（隐藏 map 同样有格数据），高亮可行走格选区（参考 RW 降落选位交互：`MapInterface` 高亮 + `ClickedCell`）。
- 落点存为目标空间站局部系 3D 偏移（格子 → 局部系，现成 1:1 映射：Part 尺寸 = mapWidth×50m×mapHeight）。
- **UI 前置依赖**：出发前能打开/操作目标空间站内部 Map（Lite 已有 `EnterHiddenMap`，"跨船远程进入内部 Map"需确认/补入口）。

## 8. 飞行 / 降落机制

- **飞行目标 = 移动目标点**：`targetGroupPos + 落点偏移`（空间站在轨道上转，世界坐标每步重算）。~~复用现有"近距离接近引导"（`RegisterApproachGuidance`：动态重算目标点 + 终端消速）~~ → **实现改为 BoardingManager 专属持续引导**（见 §8.1，决策 #12 修正）。
- **降落判定**（替代原始"接触即跳帮"）：距移动落点 < 阈值 且 相对速度 < 阈值（低速，如 20m/s 级）→ 降落成功。
- 简化收益：触发语义从"碰到空间站外壳"变成"到达预定落点"，**边界清晰**：

```
对准落点 + 低速到达 → 降落成功（单兵 Spawn pawn / 穿梭机生成停靠 Thing 在选定格）
没对准 + 高速接触   → 船-船碰撞爆炸（失败：没对准就是撞船）
没对准 + 低速接触   → 动量交换/弹开（失败，可重新机动对准）
飞行中被炮火拦截    → 击毁（单兵死亡 / 穿梭机乘客全灭）
```

### 8.1 专属持续引导（实现，替代通用接近引导）

> 实测（2026-08-25 游戏日志）否定"复用接近引导"：通用引导 `UpdateRendezvousGuidance` 有 **30 tick 检查节流 + 60 tick burn 冷却**，单位大部分时间自由漂移；且 dist>3km 走**巡航 Lambert 转移**，对 3-8km 近距离算出 60+ m/s 大 dv，烧完轨道打乱 → relv 拉到 50 → 反弹 → 单位卡在 5km 巡航边缘反复振荡（20 分钟只收拢 2km）。另有目标站 OrbitKeeping 耗尽后的持续漂移（relv 10-16）。
>
> **BoardingManager 自驱持续引导**（每 2 tick = 物理步，在 `TickFlying` 内）：
> ```
> if (dist < 400 && relv < 15) → Land()          // 降落判定优先
> group.EndBurn()                                  // 清上一物理步残余 burn
> 收拢速度 = min(25 m/s, dist / 200)              // 远距离快进，接近时按 dist/τ 减速
> 期望速度 = 目标站速度 + 朝落点方向 × 收拢速度
> dv = 期望速度 - 当前速度
> if (|dv| > 0.5) group.StartBurn(dv)             // 缓释 dV，物理积分逐步施加
> ```
> - **目标站速度项**持续消速（含轨道保持漂移）→ relv 压到个位数；**朝落点项**按 `dist/200` 减速保证贴附前自然减速。
> - 移动落点每物理步重算：`targetGroupPos + entity.Position + 姿态旋转(落点偏移)`（`BoardingMath.WorldAimPoint`，纯函数可单测）。
> - 验证（游戏日志）：单兵 dist 2355→393m（~5 分钟，relv 2.2）降落；3 兵各自降落；穿梭机 dist 378m / relv 11 降落。

## 9. 碰撞拦截（CombatManager 分支）

- 跳帮单位 `IsCollidable = true` → 进 CombatGrid（`SyncAllShipsToGrid`）→ 射弹可命中（被拦截是玩法张力）。
- [CheckShipCollisions](../Gameplay/Combat/CombatManager.cs) 碰撞分派处加**识别分支**：一方是 BoardingManager 注册的单位且 `vRel < 接舷阈值` → 转降落判定（不弹飞、不爆炸）；高速 → 正常爆炸。
- 单兵命中盒：小型（比视觉略大，避免"永远擦过"无敌）+ 少量 HP（炮火可擦伤）。

## 10. 穿梭机生命周期（Map Thing ⇄ 3D 实体二象性）

```
停泊态（持久）                      飞行态（临时）
  Map 建筑 Thing                      BoardingUnit + 临时 SpaceEntity/group
  ShuttleId 字段                      ShuttleId（不变）
  乘客 pawn Spawn 在旁               乘客 pawn DeSpawn（成员引用）
     │ 起飞：上船(DeSpawn) → 销毁 Thing → 建飞行记录 + 3D 实体
     │      初始位置 = 停泊点对应 3D 坐标，速度 = 母船 group 速度（同步）
     ▼
  飞行：BoardingManager 驱动降落判定/任务；SpaceGameComp 驱动物理
     │ 降落：接舷判定通过 → 目标 Map 生成停靠 Thing（继承 ShuttleId）
     │      → 乘客下船(Spawn) → 销毁 3D 实体 → 注销飞行记录
     ▼
停泊态（目标 Map，持久）——ShuttleId 贯穿，撤离时用它再起飞
```

- **采用"飞行态临时实体"而非"3D 实体常驻休眠"**。关键依据：物理积分循环 `Parallel.ForEach(groups.Values)` **只检查 `IsMovable`、不检查 `IsActive`**（[SpaceGameComp.cs](../PhysicsEngine/Step/SpaceGameComp.cs)）——"停泊休眠"会让穿梭机 group 继续被积分，必须 `IsMovable=false` 才能跳过，且停泊态还得另做表示物。临时实体方案：停泊态 = 原生 Thing（序列化/渲染/交互全免费），飞行态 = BoardingUnit 承载 3D 状态快照（载入后重建），穿梭机数量稀少，临时创建 GC 成本可忽略。
- **序列化分工**：停泊态靠 Thing 原生序列化；飞行态靠 BoardingManager 序列化 `BoardingUnit`（完整 3D 状态快照 + 乘客引用 + 落点 + 目标），载入后重建临时实体。

## 11. 坐标映射

- 落点格子 → 目标空间站局部系偏移：`MapCoordMapper`（P1-3 已有设计）的格 → 局部米映射，1:1（Part 尺寸 = mapWidth×50m×mapHeight）。
- 世界目标点：`groupPos + entity.Position + 落点偏移`（含 `entity.Rotation` 姿态换算，与 F2 炮塔/命中链路同一套换算约定）。

## 12. 已对齐决策（记录）

| # | 决策 | 结论 |
|---|---|---|
| 1 | 跳帮单位身份 | 一个飞行物体 = 独立 group + 临时 3D 实体 + BoardingUnit 编号 |
| 2 | 编号 | BoardingManager 独立递增序列，一个飞行物体一个编号（单兵逐兵编号 / 穿梭机整机编号），跨 3D/Map 两态身份 |
| 3 | 士兵来源 | 母船 Map pawn → DeSpawn 转抽象（BoardingMember 持 Pawn 引用，不销毁不重建） |
| 4 | 触发判定 | 低速 + 到达预定落点（非接触即触发）；每单位独立判定 |
| 5 | 落点 | 出发前在目标空间站内部 Map 选**可站立格**（Walkable 过滤），存局部系偏移 |
| 6 | 选位入口 | 起跳前专门"布置跳帮"界面 |
| 7 | 穿梭机形态 | 独立 group + 乘客池 + part HP；被击毁乘客全灭 |
| 8 | 单兵形态 | 独立 group + 1 成员；小型命中盒 + 少量 HP（炮火可擦伤） |
| 9 | 穿梭机生命周期 | 停泊 = Map Thing(ShuttleId) ⇄ 飞行 = BoardingUnit + 临时 3D 实体（临时创建，非常驻休眠） |
| 10 | 管理器 | BoardingManager 一个管理器管跳帮单位 + 穿梭机全生命周期；有通用运输需求后再拆 ShuttleManager |
| 11 | 碰撞 | 跳帮单位 IsCollidable=true 进网格（可被拦截）；CombatManager 加低速→降落判定分支 |
| 12 | 飞行引导 | ~~复用"近距离接近引导"~~ → **BoardingManager 专属持续引导**（每物理步算 dv 立即烧：目标速度匹配 + 朝落点按 dist/τ 减速）。实测通用引导节流+巡航 Lambert 对近距离极慢，见 §8.1 |
| 13 | 驱动节奏 | 每 2 tick（与碰撞同节奏 = 物理步） |
| 14 | 类比参照 | 太空版远行队（Caravan 二象性）；RW 原版降落选位交互 |
| 15 | 运输模式 | 2×2 矩阵（普通 Map / 口袋 Map 两端），飞行段统一；**第一版只做口袋 ⇄ 口袋**（含跳帮），地面相关模式后置 |
| 16 | 普通 Map 锚点 | 后置：RW 普通 Map 无经纬度概念，3D 太空锚点（行星表面方位映射）未定，太空↔地面延后实现 |

## 13. 验收 / 待办

> 状态更新于 2026-08-25（主体已实现并游戏内验证，见 §0 施工状态）。

- **验收**（第一版范围 = 空间站口袋 ⇄ 空间站口袋）：
  1. 布置跳帮界面：选母船 pawn → 进目标空间站内部 Map → 选可站立格落点 → 出发；🟡 已实现（Window_BoardingPlanner + 落点高亮），UI 实操待游戏内验证
  2. 单兵：EVA 飞行（可被炮火擦伤）→ 到达落点 → pawn Spawn 进空间站 Map → 与守军战斗；✅ 全链已验证（dist 393m / relv 2.2 降落；守军战斗为 RW 原生，未专门验证）
  3. 穿梭机：起飞（Thing→3D）→ 飞行（被拦截击毁=乘客全灭）→ 降落（3D→Thing，乘客下船）→ 撤离升空（ShuttleId 贯穿）；🟡 起飞/降落/下船已验证；击毁全灭与撤离升空待验证
  4. 存档：飞行中保存/载入 → BoardingUnit 重建临时 3D 实体，状态连续。🟡 序列化已实现（BoardingUnit.ExposeData + SpaceGameComp 实体序列化 + 懒解析 + 自驱引导自动恢复），存读档待游戏内验证
- **待办**：
  - [x] UI 前置：出发前打开/操作目标空间站内部 Map 的入口（EnterHiddenMap 既有，直接复用）
  - [x] 布置跳帮界面（单位选择 + 落点高亮选格 + Walkable 过滤）
  - [x] BoardingManager（编号 / 登记注销 / 每 2 tick 驱动 / 序列化）
  - [x] 单兵与穿梭机的无 Map 实体创建 + PropulsionData 配置
  - [x] CombatManager 跳帮识别分支（低速→降落判定）
  - [x] 落点移动目标点引导（~~复用接近引导~~ → 专属持续引导，见 §8.1）
  - [x] 降落：单兵 Spawn pawn / 穿梭机停靠 Thing + 乘客下船
  - [ ] 穿梭机击毁乘客全灭 / 单兵擦伤判定参数定值 —— 🟡 击毁全灭代码已实现（TickFlying part 击毁判定），游戏内验证待做
  - [ ] （后置）太空↔地面：普通 Map 3D 锚点方案（行星表面方位映射）+ RW 原版降落交互接入，见决策 #16。

---

## English Translation

# PioneerFrameworkLite (PFL) Boarding (Ship Assault) System Design

> Created: 2026-08-24
> Positioning: Close-range capture gameplay for space combat — solo EVA assaults + shuttle troop landings, complementing station-to-station broadsides (ranged) to form a complete offensive/defensive chain.
> Reference: RimWorld Caravan "Map pawn ⇄ world-layer object" duality paradigm; RW vanilla landing cell selection interaction.
>
> **Status markers**: ⬜ Todo ｜ 🔵 In Progress ｜ 🟡 Pending Verification ｜ ✅ Completed ｜ ⚪ Deprecated

---

## 0. Construction Status (2026-08-25)

> **Current: Core implementation complete, full in-game chain verified ✅, 4 acceptance items remaining pending in-game verification 🟡 (save/load / UI hands-on / destruction wipeout / extraction liftoff).**

**Completed and verified (confirmed by game logs)**:
- ✅ Solo EVA full chain: launch → dedicated continuous guidance → landing check (dist 393m / relv 2.2) → pawn Spawn into target station Map
- ✅ 3-soldier multi-point insertion: Y-axis isolation without interference, all 3 scattered landing points landed
- ✅ Shuttle: Thing→3D launch → landing (dist 378m / relv 11) → parked Thing + passengers disembark
- ✅ Test infrastructure: BoardingTestScenarios (4 scenarios) + Window_BoardingTest (panel) + probes / verbose logging / resolution history / landing verification
- ✅ 71/71 unit tests passing (BoardingMath 9 + MapCoordMapper 6 + existing)

**Implemented, pending in-game verification 🟡**:
- 🟡 Mid-flight save/load (BoardingUnit reconstruction + lazy resolution + self-driven guidance auto-resume)
- 🟡 Boarding planner UI hands-on (Window_BoardingPlanner: pick units → enter target station → click landing cells → launch)
- 🟡 Shuttle destroyed mid-flight = total passenger wipeout (code implemented: TickFlying part destruction check)
- 🟡 Shuttle extraction liftoff (ShuttleId persists across both states for relaunch)
- 🟡 High-speed collision test (should explode; boarding branch must not mis-consume)

**Key implementation deviations (relative to §12 decisions)**:
- Decision #12 "reuse close-range approach guidance" was **disproved in testing**, changed to BoardingManager **dedicated continuous guidance** (see §12 revision + new §8.1).
- Decision #5 landing point mechanism retained; coordinate mapping goes through MapCoordMapper pure overload (new unit tests added).

---

## 1. Background (Problem)

PFL space combat already has a complete ranged chain (`CombatManager` projectiles / hits / lead calculation; station-to-station broadsides are the core gameplay), but lacks a **close-range capture** capability: after breaching shields/armor, there is no offensive/defensive entry point inside the hull. Boarding = directly delivering combat personnel into the target station's interior Map, complementing ranged firefights.

Core requirements:
- Two delivery forms: **solo EVA** (small and fragile, hard to hit, supports multi-point insertion) and **shuttle** (large and tough, carries many troops, reusable round-trips).
- Unified architecture: one flying object = one physics group + one entity + one ID.
- Soldier body = pawn on the mothership's interior Map, transitioning to an "unspawned" abstract state during boarding, fighting as a native pawn after landing.
- Shuttle positioning = **general-purpose transport vehicle** (Map ⇄ 3D space ⇄ Map), with boarding being just one use case; see §5.1 for the transport mode matrix.

## 2. Core Concepts

| Concept | Definition |
|---|---|
| **BoardingUnit** | Boarding flight unit. One object flying in space = independent group + temporary 3D entity + ID, registered and managed by BoardingManager |
| **Landing point** | A walkable cell selected on the target station's interior Map before departure, stored as a **local-frame 3D offset** relative to the target station; as the station moves in orbit, the world target point is recomputed each step = `targetGroupPos + landingOffset` |
| **BoardingMember** | Member = reference to a mothership Map pawn (`LookMode.Reference`). During flight the pawn is unspawned (DeSpawn); on landing it is Spawned into the target Map |
| **ShuttleId** | Stable shuttle identity persisting across both states ("parked Map Thing ⇄ flying 3D entity"); the same ID is used to reconstruct the flight state during extraction liftoff |
| **Transport mode** | Shuttle = Map ⇄ 3D space ⇄ Map general transport. Two endpoint types: regular Map (RW vanilla interaction) / station pocket Map (PFL landing point mechanism). 2×2 matrix gives four modes; **v1 only implements pocket ⇄ pocket** (including boarding), see §5.1 |
| **Boarding planner UI** | Dedicated pre-launch UI: select units → enter target station interior Map → pick landing point per unit (filtered to walkable cells) → launch |

## 3. Architecture Overview

```
Boarding planner UI (pre-launch)
  └─ Select units (shuttle / solo pawns) → pick landing points on target station interior Map → confirm launch

BoardingManager (GameComp, sole manager: boarding units + full shuttle lifecycle)
  ├─ IDs: independent incrementing sequence nextBoardingId, one ID per flying object, identity across 3D/Map states
  ├─ Launch: passengers board (DeSpawn) → shuttle destroys Map Thing / solo creates entity
  │        → register BoardingUnit → create temporary 3D entity
  ├─ Flight: target = targetGroupPos + landingOffset (moving target point, reuses approach guidance)
  ├─ Landing: dist to moving landing point < threshold + relative speed < threshold → solo pawn Spawns at landing point /
  │        shuttle spawns parked Thing (inherits ShuttleId) → passengers disembark → unregister
  └─ Serialization: nextBoardingId + List<BoardingUnit> (3D state snapshot, entity reconstructed on load)

CombatManager (sole coupling point)
  └─ Collision dispatch branch: boarding unit at low speed → route to landing check; high speed → normal ship-ship collision explosion
```

**Responsibility boundaries**: BoardingManager **does NOT** do — entity/group creation (belongs to SpaceGameComp / caller), Map/pawn generation (belongs to SpaceMapGenerator / boarding flow), physics integration (belongs to SpaceGameComp; BoardingManager only reads positions for logic).

## 4. BoardingManager Design

File: `Base/Game/BoardingManager.cs` (`GameComponent`, attached to `Current.Game`, peer to SpaceGameComp / CombatManager)

```csharp
public class BoardingUnit : IExposable
{
    public int id;                        // BoardingManager independent incrementing ID (identity across 3D/Map states)
    public VesselType type;               // Solo / Shuttle
    public int groupId;                   // Owning physics group (temporary 3D entity)
    public int entityId;                  // Solo = that soldier's entity; Shuttle = shuttle entity
    public List<BoardingMember> members;  // Passenger pool (shuttle N / solo 1); BoardingMember holds Pawn reference
    public int targetGroupId;             // Target station group
    public int targetPartId;              // Target Part (local-frame reference for landing point)
    public DVector3 landingLocalOffset;   // Landing point = target station local-frame 3D offset
    public BoardingState state;           // Flying → Landing → Landed / Done / Destroyed
    // 3D state snapshot (for mid-flight save/load): position/velocity/rotation
}
```

- **IDs**: `nextBoardingId` increments independently (separate from groupId/entityId — existing IDs use "scan max+1" allocation, see `CompDebugShipSpawner.GetNextGroupId`; BoardingManager uses its own sequence to avoid conflicts and scanning).
- **Tick cadence**: every 2 ticks (same cadence as `CombatManager.GameComponentTick` collisions, i.e., physics step); does not need every tick.
- **Store IDs, not object references**: groupId/entityId are lazily resolved via SpaceGameComp after load; BoardingMember's Pawn uses `LookMode.Reference` (native RimWorld).

## 5. Boarding Unit Forms

Two configurations on the same foundation (Mapless pure-physics `SpaceEntity` + group + member pool):

| | Solo (EVA) | Odyssey Shuttle |
|---|---|---|
| Entity | Mapless SpaceEntity, 2–5m | Mapless SpaceEntity, 50–100m |
| Propulsion | `PropulsionData` (EVA pack, low ve/ṁ) | `PropulsionData` (strong propulsion, independent maneuvering) |
| Members | 1 (BoardingMember) | N (passenger pool) |
| Durability | **Small hitbox + low HP**: gunfire can graze, small target still hard to hit | Part HP armor; **destroyed = total passenger wipeout** |
| Landing point | One chosen per soldier (supports scattered multi-point insertion) | One parking landing point; all passengers drop nearby |

- Each unit gets an **independent group** (solo units are rare; `Parallel.ForEach` integration overhead for N independent groups is acceptable).
- Docking/landing check = **independent per-unit check** (group level), isomorphic for solo and shuttle.

### 5.1 Shuttle Transport Modes (2×2 Matrix)

The shuttle is a general-purpose transport vehicle with two endpoint types and distinct interactions:

| Origin ↘ Destination | Regular Map (Surface) | Station Pocket Map (Space) |
|---|---|---|
| **Regular Map (Surface)** | RW vanilla shuttle (already exists in vanilla) | Surface → Space (deferred) |
| **Station Pocket Map (Space)** | Space → Surface (deferred) | Space → Space (**v1**) |

- **Flight segment is fully unified**: Mapless 3D entity + moving target point guidance, independent of endpoint types.
- **Regular Map endpoint**: RW vanilla shuttle interaction (surface landing selection, existing vanilla capability).
- **Pocket Map endpoint**: this design's landing point mechanism (walkable cells + local-frame offset).
- **v1 scope**: only implement **station pocket ⇄ station pocket** (including boarding). All space ↔ surface modes (involving regular Map endpoints) are deferred.
- **Deferred dependency**: regular Maps have no ready-made anchor in 3D space (RW regular Maps lack lat/lon concepts; requires a planetary surface orientation mapping scheme first), see decision #16.

## 6. Soldier Source and Member Migration

```
Mothership interior Map pawn (Spawned, player-controllable)
  → Board / depart: DeSpawn (unspawned state, natively supported long-term by RimWorld) → BoardingMember holds reference
  → In flight: does not exist on any Map, held by BoardingManager
  → Land: Spawn at target station Map landing point (boarding hatch) → native RimWorld combat
  → Extract: surviving pawns return to parking point → DeSpawn → shuttle lifts off
```

- **Never destroy or recreate pawns** — gear/skills/names are all preserved; "converting to abstract" = unspawned state.
- Shuttle destroyed → all passengers killed (go down with the ship; no ejection/rescue in this phase).
- Station defenders vs. invaders = native RimWorld pawn combat; the mod only handles "transfer + landing point positioning".

## 7. Boarding Planner UI

- Pre-launch **dedicated UI** (not placing markers inside viewer mode): select participating units → enter target station interior Map view → pick landing point per unit → confirm launch.
- **Landing point = walkable cell**: filtered via `cell.Walkable(map)` (hidden maps also have cell data), highlighting valid walkable cell regions (modeled after RW landing selection interaction: `MapInterface` highlight + `ClickedCell`).
- Landing point stored as target station local-frame 3D offset (cell → local frame, existing 1:1 mapping: Part size = mapWidth×50m×mapHeight).
- **UI prerequisite**: ability to open/interact with the target station's interior Map before departure (Lite already has `EnterHiddenMap`; "remotely entering another ship's interior Map" needs verification/entry point).

## 8. Flight / Landing Mechanics

- **Flight target = moving target point**: `targetGroupPos + landingOffset` (station rotates in orbit; world coordinates recomputed every step). ~~Reuse existing "close-range approach guidance" (`RegisterApproachGuidance`: dynamic target recomputation + terminal deceleration)~~ → **Implementation changed to BoardingManager dedicated continuous guidance** (see §8.1, decision #12 revision).
- **Landing check** (replaces original "contact = instant boarding"): distance to moving landing point < threshold AND relative speed < threshold (low speed, e.g. ~20m/s) → landing succeeded.
- Simplification payoff: trigger semantics shift from "touching station hull" to "reaching designated landing point", with **clean boundaries**:

```
Aligned with landing point + low-speed arrival → landing success (solo Spawns pawn / shuttle spawns parked Thing at chosen cell)
Misaligned + high-speed contact                → ship-ship collision explosion (fail: missing the point means crashing)
Misaligned + low-speed contact                 → momentum exchange/bounce (fail, can re-maneuver to align)
Intercepted by gunfire mid-flight              → destroyed (solo dies / shuttle passenger wipeout)
```

### 8.1 Dedicated Continuous Guidance (Implementation, Replacing Generic Approach Guidance)

> In-game testing (2026-08-25 logs) disproved "reuse approach guidance": generic guidance `UpdateRendezvousGuidance` has a **30-tick check throttle + 60-tick burn cooldown**, leaving units free-drifting most of the time; and dist > 3km triggers **cruise Lambert transfer**, which computes huge 60+ m/s dv values for 3–8km short range, scrambling the orbit after burning → relv spiked to 50 → rebound → units got stuck oscillating at the 5km cruise edge (closing only 2km in 20 minutes). On top of that, target stations drift continuously after OrbitKeeping runs out (relv 10–16).
>
> **BoardingManager self-driven continuous guidance** (every 2 ticks = physics step, inside `TickFlying`):
> ```
> if (dist < 400 && relv < 15) → Land()          // Landing check takes priority
> group.EndBurn()                                  // Clear residual burn from previous physics step
> closingSpeed = min(25 m/s, dist / 200)           // Fast closure at range, dist/τ decel on approach
> desiredVel = targetStationVel + dirToLanding * closingSpeed
> dv = desiredVel - currentVel
> if (|dv| > 0.5) group.StartBurn(dv)              // Ramp dV, applied gradually by physics integration
> ```
> - **Target station velocity term** continuously matches speed (including orbit-keeping drift) → drives relv into single digits; **toward-landing term** decelerates via `dist/200` to ensure natural braking before attachment.
> - Moving landing point recomputed every physics step: `targetGroupPos + entity.Position + rotateByAttitude(landingOffset)` (`BoardingMath.WorldAimPoint`, pure function, unit-testable).
> - Verified (game logs): solo dist 2355→393m (~5 min, relv 2.2) landed; 3 soldiers each landed independently; shuttle dist 378m / relv 11 landed.

## 9. Collision Interception (CombatManager Branch)

- Boarding units have `IsCollidable = true` → enter CombatGrid (`SyncAllShipsToGrid`) → projectiles can hit them (interception is gameplay tension).
- [CheckShipCollisions](../Gameplay/Combat/CombatManager.cs) collision dispatch adds an **identification branch**: if one side is a unit registered in BoardingManager and `vRel < dockingThreshold` → route to landing check (no bounce, no explosion); high speed → normal explosion.
- Solo hitbox: small (slightly larger than visual to avoid "always grazed past" invulnerability) + low HP (gunfire can graze/kill).

## 10. Shuttle Lifecycle (Map Thing ⇄ 3D Entity Duality)

```
Parked state (persistent)           Flight state (temporary)
  Map building Thing                  BoardingUnit + temporary SpaceEntity/group
  ShuttleId field                     ShuttleId (unchanged)
  Passenger pawns Spawned nearby      Passenger pawns DeSpawned (member references)
     │ Launch: board (DeSpawn) → destroy Thing → create flight record + 3D entity
     │      initial pos = 3D coord matching parked spot, vel = mothership group vel (synced)
     ▼
  Flight: BoardingManager drives landing check/mission; SpaceGameComp drives physics
     │ Landing: docking check passes → target Map spawns parked Thing (inherits ShuttleId)
     │      → passengers disembark (Spawn) → destroy 3D entity → unregister flight record
     ▼
Parked state (target Map, persistent) — ShuttleId persists for relaunch on extraction
```

- **Uses "temporary flight-state entity" instead of "persistent dormant 3D entity"**. Key reason: physics integration loop `Parallel.ForEach(groups.Values)` **only checks `IsMovable`, not `IsActive`** ([SpaceGameComp.cs](../PhysicsEngine/Step/SpaceGameComp.cs)) — a "dormant parked" shuttle group would keep getting integrated unless `IsMovable=false`, and would still need a separate parked representation. Temporary entity approach: parked state = native Thing (serialization/rendering/interaction all free); flight state = BoardingUnit carries 3D state snapshot (reconstructed on load); shuttles are few, so temporary creation GC cost is negligible.
- **Serialization split**: parked state relies on native Thing serialization; flight state relies on BoardingManager serializing `BoardingUnit` (full 3D state snapshot + passenger references + landing point + target), reconstructing the temporary entity on load.

## 11. Coordinate Mapping

- Landing cell → target station local-frame offset: `MapCoordMapper` (existing P1-3 design) cell → local meters mapping, 1:1 (Part size = mapWidth×50m×mapHeight).
- World target point: `groupPos + entity.Position + landingOffset` (including `entity.Rotation` attitude transform, same convention as the F2 turret/hit chain).

## 12. Aligned Decisions (Log)

| # | Decision | Conclusion |
|---|---|---|
| 1 | Boarding unit identity | One flying object = independent group + temporary 3D entity + BoardingUnit ID |
| 2 | IDs | BoardingManager independent incrementing sequence, one ID per flying object (per-soldier for solo / per-craft for shuttle), identity across 3D/Map states |
| 3 | Soldier source | Mothership Map pawn → DeSpawn to abstract (BoardingMember holds Pawn ref, never destroyed/recreated) |
| 4 | Trigger check | Low speed + reaching designated landing point (not contact-instant trigger); independent check per unit |
| 5 | Landing point | Pick **walkable cell** on target station interior Map pre-launch (Walkable filter), stored as local-frame offset |
| 6 | Selection entry | Dedicated pre-launch "boarding planner" UI |
| 7 | Shuttle form | Independent group + passenger pool + part HP; destroyed = passenger wipeout |
| 8 | Solo form | Independent group + 1 member; small hitbox + low HP (gunfire can graze) |
| 9 | Shuttle lifecycle | Parked = Map Thing(ShuttleId) ⇄ Flight = BoardingUnit + temporary 3D entity (temp-created, not persistent dormant) |
| 10 | Manager | Single BoardingManager for boarding units + full shuttle lifecycle; split out ShuttleManager only if generic transport demands arise |
| 11 | Collision | Boarding units IsCollidable=true enter grid (interceptable); CombatManager adds low-speed → landing check branch |
| 12 | Flight guidance | ~~Reuse "close-range approach guidance"~~ → **BoardingManager dedicated continuous guidance** (compute dv and burn immediately each physics step: match target vel + dist/τ decel toward landing). Generic guidance throttling + cruise Lambert proved extremely slow at short range, see §8.1 |
| 13 | Tick cadence | Every 2 ticks (same cadence as collisions = physics step) |
| 14 | Analogy reference | Space Caravan (duality); RW vanilla landing cell selection interaction |
| 15 | Transport modes | 2×2 matrix (regular Map / pocket Map endpoints), unified flight segment; **v1 only pocket ⇄ pocket** (including boarding), surface modes deferred |
| 16 | Regular Map anchor | Deferred: RW regular Maps have no lat/lon; 3D space anchor (planetary surface orientation mapping) undecided, space↔surface deferred |

## 13. Acceptance / Todo

> Status updated 2026-08-25 (core implemented and verified in-game, see §0 construction status).

- **Acceptance** (v1 scope = station pocket ⇄ station pocket):
  1. Boarding planner UI: pick mothership pawns → enter target station interior Map → pick walkable landing cell → launch; 🟡 Implemented (Window_BoardingPlanner + landing highlight), UI hands-on pending in-game verification
  2. Solo: EVA flight (grazeable by gunfire) → reach landing point → pawn Spawns into station Map → combat with defenders; ✅ Full chain verified (dist 393m / relv 2.2 landing; defender combat is native RW, not specifically tested)
  3. Shuttle: launch (Thing→3D) → flight (intercepted/destroyed = passenger wipeout) → landing (3D→Thing, passengers disembark) → extraction liftoff (ShuttleId persists); 🟡 Launch/landing/disembark verified; destruction wipeout and extraction liftoff pending verification
  4. Save/load: mid-flight save/load → BoardingUnit reconstructs temporary 3D entity with continuous state. 🟡 Serialization implemented (BoardingUnit.ExposeData + SpaceGameComp entity serialization + lazy resolution + self-driven guidance auto-resume), save/load pending in-game verification
- **Todo**:
  - [x] UI prerequisite: entry to open/operate target station interior Map pre-launch (EnterHiddenMap already exists, reused directly)
  - [x] Boarding planner UI (unit selection + landing highlight cell pick + Walkable filter)
  - [x] BoardingManager (IDs / register-unregister / every-2-tick driver / serialization)
  - [x] Mapless entity creation for solo and shuttle + PropulsionData config
  - [x] CombatManager boarding recognition branch (low speed → landing check)
  - [x] Moving landing point guidance (~~reuse approach guidance~~ → dedicated continuous guidance, see §8.1)
  - [x] Landing: solo pawn Spawn / shuttle parked Thing + passenger disembark
  - [ ] Shuttle destruction passenger wipeout / solo graze damage parameter tuning — 🟡 wipeout code implemented (TickFlying part destruction check), in-game verification pending
  - [ ] (Deferred) Space↔Surface: regular Map 3D anchor scheme (planetary surface orientation mapping) + RW vanilla landing interaction hookup, see decision #16.
