> [English Translation](#english-translation)

# 交接：Map 飞船 —— 对接 / 降落 / 起飞 / 分离（四条链的施工计划）

- 日期：2026-09-26
- 状态：**计划稿，未动工**（本文件是给接手者的施工依据，不是设计讨论记录）
- 配套研究：`DesignNotes/奥德赛飞船系统研究-20260924.md`（机制全貌 §0–§13、拓扑评审 §14、文献 §15、实验室结论 §16）
- 配套代码：`Source/TopologyLab/`（连通性算法实验室，**不参与 mod 编译**）+ 其对外文档 `Algorithms-and-Derivations.md`

---

## 0. 现场一句话

我们要在**不依赖 Odyssey DLC** 的前提下，自建一套"船就活在地图里"的飞船系统：
船在三种形态之间循环（**地面建筑群 → 搬运态 → 含图编队**），
**起飞 / 降落 / 对接 / 分离这四条链其实是同一个"搬运原语"的四个端点**；
"这艘船还是不是一艘船"由**连通分量数 = 1** 判定（拓扑算法已实测可行）。
现在的问题不是"能不能做"，而是**六个语义还没裁定**（§8）——它们不定，代码写出来就是猜。

---

## 1. 读文档顺序（照这个顺序读，别跳）

1. **本文件**（施工计划与红线）
2. `Algorithms-and-Derivations.md`（`Source/TopologyLab/`，连通判据的算法、推演与实测——**能给别人看的那份**）
3. `DesignNotes/奥德赛飞船系统研究-20260924.md` §12–§13（"不依赖 DLC"的依赖边界：能白拿什么、必须自写什么、四个雷）
4. 同文件 §14–§16（拓扑评审：为什么要互补配对、批量为什么必须按"正的部分之和"判、实验室实测）
5. 既有设计稿（了解现状，**但注意它们与本计划的口径差异**）：
   - `Spacecraft-Ground-Construction-and-Launch-Flow-v1.md`（仓库根）
   - `DesignNotes/Spacecraft-Management-UI-Implementation-Plan.md`（§9.2「落地生成持久乘员舱 + 重连口袋地图」= 我们降落链的前身，P5 未动工）
   - `DesignNotes/Boarding-System-Design-20260824.md`（§5.1 太空↔地面后置；§8 的接近阈值有先例）

---

## 2. 已经定了的（**不要再重辩**）

| # | 裁定 | 原话/依据 |
|---|---|---|
| D1 | **不介意重写一个奥德赛** | 用户 2026-09-24 |
| D2 | **不引入 Odyssey 依赖**（所以是重写） | 用户 2026-09-25。硬约束：既不 `MayRequire`、也不判 `ModsConfig.OdysseyActive`；Odyssey 提供的类/函数**一律不用** |
| D3 | 轨道上**含 Map 的 Group = 船**；**一张图只允许一条船**（对接在一起的多条船算一条） | 用户 R1 |
| D4 | 图上出现多条船时，**在机动之前**自动分裂（R2）。**不是"两个 Group 共图"**——"本来就不是两个 Group，实际上会销毁掉一个" | 用户 R2 + 2026-09-25 更正 |
| D5 | **对接 = 降落到目标图**（R3）：速度匹配且位置接近时"起飞"，销毁发起方 Group、信息转移到船上，在目标图选一个位置降落，**该位置必须让它与原有船连成一个连通区域** | 用户 R3 |
| D6 | **地表→轨道**（R4）：先产生飞船向上飞很短一段距离，再转化为 PFL Group | 用户 R4 |
| D7 | **轨道→地表**（R5）：轨道力学自动降落不做 ⇒ 轨道足够低时选一个与 Group 足够近的 tile 为降落点，Group 变成飞船飞向目标点降落 | 用户 R5 |
| D8 | `DestroyGroup` 不碰图 ⇒ 需要**健全的 Group ↔ 仿奥德赛飞船之间的转化**，并**开辟新的飞船储存方式** | 用户 2026-09-25 |
| D9 | 连通判据用**拓扑学手段**（绕数 = 连通块 − 孔洞）；**方案已给、已实测可行** | 用户提供 + 实验室全绿 |

---

## 3. 不要再重推的事实表

### 3.1 我们的现状（改代码前先认这些）

| 事实 | 位置 |
|---|---|
| 船/站/导弹都是 `SpaceEntity` + `SpaceEntityGroup`；**`HasMap`/`MapId` 挂在 Entity 上**（组里没有） | `Base/Core/SpaceEntity.cs:34,35,200` |
| **地图 ↔ 实体是严格 1:1**：`SpaceMapComp.ownerEntityId` 是**单个 int**，`LinkEntityToMap` 无占用守卫（静默覆盖） | `Base/MapComp/SpaceMapComp.cs:200`、`Base/MapComp/SpaceMapGenerator.cs:389-411` |
| 组级读图是 **first-wins**：`GetLinkedMapComp()` 取任一成员 ⇒ 若两编队共图，**第二个编队拿不到"引擎在图上"这份推进源** | `Base/Core/SpaceEntityGroup.cs:523-547` |
| **`DestroyGroup` 完全不碰地图**：不销毁、不封存、不处理 Pawn ⇒ 含图编队被销毁会留**孤儿图**（已存在的真实泄漏面：`CheckPlanetCollision` 与 `TryLandAtTile` 末尾都直呼它） | `Base/Game/SpaceGameComp.cs:593-629`、`:4790-4808`、`:4955` |
| 主动降落目前 = 扣工质 + 两条消息 + `DestroyGroup`，**不生成地图/建筑、不接发射台** | `Base/Game/SpaceGameComp.cs:4902-4955` |
| `SpaceMapComp.linkedPartId` 是**只写的死字段**（除调试日志零读者）——"这张图属于哪个船体"有现成槽位 | `Base/MapComp/SpaceMapComp.cs:203` |
| 天地桥一族已有：`SpacecraftBridge`(纯数据四 id) / `SpacecraftMapParent : MapParent` / `SpacecraftMapRegistry`(扫 `AllWorldObjects` 重建) / `CompUmbilicalTower`(`EnsureSpacecraftMap`+`RebindBridge`，双向绑原版 `MapPortal.exit ↔ PocketMapExit.entrance`) / `Building_RocketUmbilicalTower : MapPortal` / `Building_SpacecraftExit : PocketMapExit` | `Base/MapComp/`、`GroundAssembly/` |
| 口袋图绑定**全是 id，无跨层指针**；`SpaceMapGenerator.FindPocketMap(mapId)` = `Find.Maps.FirstOrDefault(uniqueID == mapId)` ⇒ **图一销毁立刻返回 null**（"有图但进不去"的病根） | `Base/MapComp/SpaceMapGenerator.cs:333` |
| 三张自建口袋图**尺寸写死 50×50**（`RocketDesignSpec.mapWidth/mapHeight = 50`）⇒ **大船起飞会丢件**，必须改成按包围盒自适应 | `GroundAssembly/RocketDesignSpec.cs:29,32`、`1.6/Defs/MapGeneration/MapGenerator_*.xml` |
| `MapArchiveManager`（最接近"整船打包"的已有件）：**拒绝有 Pawn 的图**、只存"建筑 + compressible 物 + 逐格地形"，**不存**自由物/区域/存储组/设计/气体/温度真空/电力连接/故事状态 | `Base/MapComp/MapArchiveManager.cs:137-186,249-272` |
| 全仓 `ThingOwner` / `TransferableUtility` **零命中**；`LaunchFromGround` **不搬任何 Thing/Pawn**（只有推进参数注入），且**要求已有舱内图**否则拒绝发射 | `Launch/LaunchService.cs:101-232` |
| `DockingPorts` 是**恒空占位**（三个字段 + 只序列化，零逻辑）；真正在用的停泊是 `CompShuttleDock`（图里 spawn 一个 Thing，无归属字段、可多个共存） | `Base/MapComp/DockingPort.cs`、`Base/Buildings/CompShuttleDock.cs` |
| 天地换算单一事实源 = `GetSurfaceState`（`SurfaceState`/`GroundStateAtLaunch`/`TileToEci`/`EciToTile`(星下点反查)/`EciToLongLat`/`GetLayerForBody`/`GetBodyForLayer`） | `Launch/GetSurfaceState.cs` |
| 落点报价口径：`Δv = \|v船 − v落点地表\|`（含天体平动 + 共转），距离门 `min(1000 km, 0.35R)`；**无 Δv 上界**，唯一游戏侧拒绝是**工质可行性** | `Base/Orbital/LandingQuote.cs:65,85-88`、`Base/Core/SpaceConstants.cs:45,51` |
| 我们自建层只有 `Moon`（`rangeDistanceFactor`/`isSpace`/`defaultMapWorldObject` 一个都没设） | `1.6/Defs/PlanetLayerDefs/PlanetLayers_Celestial.xml` |
| 接近阈值先例（跳帮）：`dist<400 && relv<15 → Land()`，每 2 tick 判一次 | `DesignNotes/Boarding-System-Design-20260824.md` §8.1 |

### 3.2 现有隐性 Odyssey 依赖（**D2 之后它们都是 bug**）

| # | 位置 | 问题 |
|---|---|---|
| 1 | `MapGenerator_SpacePocket.xml:17`、`MapGenerator_RoomPocket.xml:22`、`MapGenerator_RocketCabin.xml:22` | `<biome>Orbit</biome>` 是 **Odyssey 的 BiomeDef** ⇒ 没装 DLC 时这三张图能否生成**从未验证** |
| 2 | `Base/MapComp/SpaceMapGenerator.cs:54-61` | 兜底 `GetNamedSilentFail("SpacePocket")` 取的是 Odyssey 的生成器 |
| 3 | `Combat/CombatManager.cs:2689` `IsSpaceFloor` | 判据 `defName=="Space"`，而 `Space` 地形确认在 `Defs/Odyssey/TerrainDefs/Terrain_Natural.xml:5` ⇒ 没装 DLC 恒假；对自家太空图（铺 `MetalTile`）也基本恒假 ⇒ **疑似死判据，先核它保护什么** |
| 4 | 新建 Def 命名 | 一律 `PF_` 前缀；**别撞 Odyssey 的 defName**（尤其别叫 `Substructure`），玩家装了 DLC 时两套 defs 共存，重名直接报错 |
| 5 | `Base/Game/CelestialBodyLayerManager.cs` | 自建 `Moon` 层与 Odyssey `Orbit` 层互不理会（`PlanetLayer.Visible/Raycastable` 的白名单不含 `Orbit`） |

### 3.3 不装 DLC 时会"静默变哑/变 null"的东西（**碰了就踩**）

`TerrainDef.IsSubstructure` 硬要 `OdysseyActive` ⇒ **我们自己的地形打了 `Substructure` tag 也恒为 false**：
**不能复用原版对底架的判定，只能复用原版的基础设施**，必须自带 `IsMySubstructure(cell)`。
另有三处**核心声明但零守卫、却依赖 Odyssey Def** 的真雷：
`SubstructureGrid` 的绘制/`MarkDirty`（摸 null 的 `ThingDefOf.GravEngine`/`StatDefOf.SubstructureSupport`）、
`SectionLayer_GravshipMask.RegenerateGravshipShadowMask`（硬取 `TerrainDefOf.Space`）、
往 `extraGenStepDefs` 塞 null def（`orderby x.def.order` NRE）。
反向的雷：`GravshipCapturer`/`GravshipRenderer` 不装 DLC 是**静默失败（回调不触发 ⇒ 流程卡死等待）**，比抛异常难查。

### 3.4 连通判据已实测（**不要重做，也不要重辩**）

实验室 `Source/TopologyLab/`，四判据**每一步与暴力全量对拍**，完整套件 `exit=0`（864 例随机 × ≤1500 步 × 两配对 + 200 例批量 + 14 边界）。
250×250 = 62,500 格实测：全量重算 1.4–1.9 ms；**单格增删 4.6 µs（4/8 配对）/ 24.6 µs（8/4）**；
批量 1000 格 1.8 µs/格；最坏情况（砍断哑铃的桥）扫 31,125 格 = O(分量)，接回扫 0 格。
**两条必须继承的结论**：① 前景与背景必须**互补配对**（(4,8) 或 (8,4)，混用破坏 Jordan 定理）；
② 批量删除的修复闸门必须按**正的部分之和**判断，不能看净值。

---

## 4. 统一模型（全案的骨架）

```
形态 A：地面建筑群          在普通 Map 上的一堆建筑（玩家在地上的船）
形态 B：搬运态 ShipStorage   无图，只活在几个 tick 内（不是一种持久状态）
形态 C：含图编队             轨道上的船 = SpaceEntity/Group + HasMap/MapId（1 图 = 1 船）
```

**一个原语**：`搬运原语`——把一块**连通区域的全内容**从一张图搬到另一张图，或搬进搬运态：
逐格快照（地形/屋顶/气体/房间温度真空 + 每件 Thing 的相对格/朝向/HP + 区域/存储组/设计/电力连接/故事状态 + Pawn 的相对格/朝向/征召），
逐格还原，**单 tick 原子完成**。

**四条链 = 这个原语的四个端点**：

| 链 | 从 | 到 | 用户编号 |
|---|---|---|---|
| 起飞 | 地面图（A） | **新建**船内图 + Group（C） | R4 |
| 降落 | 船内图（C） | 目标地表图（既有图或新建） | R5 |
| 对接 | A 船内图（C） | B 船内图（C），落点须与 B 现有船连通 | R3 |
| 分离 | 一张图内的两块 | 两张图，各自"1 图 1 船" | R2 |

⇒ **写一次搬运原语，四条链都是它的调用方**。不要为任何一条链另写一套搬运。

---

## 5. 施工分期（一步一个机制；四件事缺一不算完成）

> 通用纪律（每期都适用）：① 写机制 ② **写探针**——"没法探"是合法结论但必须显式登记 ③ 跑测试（0 错误 + 新增警告 0 + 用例只增不减）④ **防回归**（开工前现测基线读数，收工逐项对照）。
> 红线：**不夹带第二机制**；不为凑探针**伪造可见行为**。

### P0 前置清理：隐性 Odyssey 依赖（与方案解耦，先做）

- 做什么：§3.2 的五条（重点：三张图换**自建空间 Biome**，`BiomeDef.inVacuum=true`；`SpacePocket` 兜底换成自建；核 `IsSpaceFloor` 到底在保护什么）。
- 判据：不装 Odyssey 时三张口袋图能生成（或显式降级并有日志）；`.cs` 里 `ModsConfig`/`Odyssey` 零命中（注释除外）。
- 探针：一条"口袋图生成自检"用例（`PflTestKit`）：断言图生成成功 + `map.Biome` 非 null + 关键 Def 解析成功。
- 为什么先做：它是 D2 的落地检查，**与四条链完全解耦**，可以独立验收。

### P1 搬运容器（`ShipStorage`）——D8 的"新的飞船储存方式"

- 必带清单（照 Odyssey `Gravship` 字段面推 + **我们额外要三样它没有的**）：
  - 通用：每件 Thing/Pawn 的相对格 + 朝向（Pawn 另带是否征召）/ 电力开关与 `connectParent` / 屋顶 / 地基 / 表层地形 + 地形色 / 地形上的设计 / 气体 / 区域 / 包围盒与占用矩形 / **房间温度与真空** / 推进器 / 外部门 / 场延伸器位置 / 故事状态 / 自动屠宰配置 / 目的地与出发 tile / 航程百分比 / 朝向
  - **额外① 伤害两套口径对齐**（地表 `Thing.hitPoints` ↔ 轨道 `SpacePart` HP，否则出现"轨道被打穿、落地完好"）
  - **额外② 对接端口状态**（`DockingPorts` 现在恒空，对接语义一成立它就得跟着船走）
  - **额外③ 地面桥换绑**（`SpacecraftBridge` 四 id：起飞解绑、落地重绑；注意 `RebindBridge` 是**无条件覆盖**，要防重入）
- 健壮性四条：**单 tick 原子** / **幂等**（同一转换触发两次不能搬两遍）/ **短命**（见下）/ **搬运中不外泄**（转换期间把图 owner 置成显式"搬运中"标记，让所有反查点统一看到"正在搬"而不是"没有"）。
- ★ **搬运态必须短命**：明确规定它只活几个 tick，**轨道飞行一律用形态 C（含图）** ⇒ Pawn 的需求/生长/事件继续跑在地图语义上，我们不必为"没有图的船"重写整套。
- 判据：**装箱—还原往返不变式**（逐项比对完全一致）+ 幂等 + 单 tick 原子。
- 探针：`PflTestKit.Kind.Invariant`（涉及 RimWorld 类型，纯核跑不了 ⇒ 游戏内挂；跑不了的子项**显式登记为 Unchecked**，不许折算成 PASS）。
- 红线：**本步不做拓扑、不做 UI、不做对接**。

### P2 连通判据接入（把实验室搬进来）

- 前置：**§8 的未裁定项①"砖是什么"必须先定**（它决定孔洞有没有物理意义）。
- 做什么：自建 `IsMySubstructure(cell)` + 分区/计数（复用实验室算法与判据）；**不复用** `TerrainDef.IsSubstructure`（§3.3）。
- 角相碰语义要与**寻路（4 邻域通行）/ 房间 region / 气密真空**三套系统对齐——同一个"两格只在角上相碰"，三者答案可能不同。
- 判据：变更序列逐步与暴力全量对拍（计数 / 恒等式 `w%4==0 && w/4==c−h` / 分区）。
- 探针：一条"地图上建拆序列回放"用例，每步对拍。

### P3 图生命周期（补 `DestroyGroup` 的洞）——**四条链的地基**

- 裁定语义：编队被销毁时它那张图怎么办（封存 / 销毁并处理船员 / 交给接任者）。
- 硬要求：**任意 tick 边界（含存档点）上，每张图恰有一个 owner，或处于显式"搬运中"**。
  `FindPocketMap`/`GetMapComp` 一销毁就返回 null ⇒ 中间态会被外部读成"有图但进不去"。
- 现状必须改：`CheckPlanetCollision` 与 `TryLandAtTile` 末尾直呼 `DestroyGroup`（现成的孤儿图泄漏面）。
- 判据：不产生孤儿图；**存档往返后不变式仍成立**（合并到既有 S11 读档口径）。
- 探针：读档后断言"每图恰一 owner 或显式搬运中"。
- 参考范式：`MapArchiveManager` 那套带 `Phase` 的可恢复阶段机（若不做单 tick 原子，就必须做成这种）。

### P4 降落（R5）

- 做什么：把 `TryLandAtTile` 从"扣料 + 销毁"改成"扣料 + **搬运到目标图**（既有图或新建）+ **接上地面桥**"。
- **前置裁定：Δv 账**（§8 未裁定项②）。
- 落点：`EciToTile` 星下点 + `LandingQuote` 距离门 + **时间窗口**（落点随自转/轨道移动）。
- 判据：落地后图存在且内容逐项一致（往返不变式）；桥有效；重复触发幂等。
- 探针：扩 `LandingAcceptanceRunner` 四条（图存在 / 内容一致 / 桥有效 / 幂等）。
- 保留可观测：现有 `lastLandingConsumedKg` / `lastLandingQuotedDeltaV` 两字段与消息（验收要从日志读数看，别只靠"看起来对"）。

### P5 起飞（R4）

- 现状分界：现有 `LaunchFromGround` 是**真爬升 + 圆轨化**，但它**不搬 Thing/Pawn**、且**要求已有舱内图** ⇒ 新链必须补"把地表集群搬进船内图"。
- 顺手必做：**船内图尺寸按船包围盒自适应**（现在写死 50×50 ⇒ 大船起飞丢件；Odyssey 的 `canResizeToGravship` 是先例，我们自己实现）。
- D2 允许保留的只有"基础设施"：`GenStepWithParams` + `MapGenerator.GenerateMap(extraGenStepDefs)` 注入通道、`SectionLayer` 反射自动注册、`LayerSubMesh`、`CameraDriver`/`CameraShaker`（过场自写时白拿）。
- 判据：起飞后地表不留残件（或明确登记留什么）；船内内容一致；Group 的 `HasMap`/`MapId` 正确。
- 探针：起→降**闭环往返不变式**。

### P6 对接（R3）

- 触发：速度匹配 + 位置接近（阈值先例 `dist<400 && relv<15`，见 §3.1）。
- 落点约束：**与目标图现有船连通**（用 P2 的判据）+ **放不下就拒绝**（**绝不用清场式降落**——那会删掉队友的反应堆）。
- 对接后：端口状态随船、编队合并、**"1 图 1 船"不变式成立**。
- 判据：不连通则拒绝（负向契约）；连通则合并后 `c == 1`；重复触发幂等；**存档落在确认中途可恢复**。
- 探针：一组几何用例（贴合 / 不贴合 / 只在角上相碰）+ 不变式。

### P7 分离（R2）

- 触发：机动前检查连通分量 > 1 ⇒ 分裂。
- **前置裁定："哪块保图"的规则**（§8 未裁定项⑥）——必须**确定性**且**玩家可见**（不许隐藏策略替玩家选）。
- 判据：分裂后每张图 1 船；两份内容各自完整（往返不变式分两边各查一次）；**确定性**（同输入多次跑结果一致，不依赖遍历顺序）。
- 探针：确定性用例（重复跑比对）。

### P8（可砍）表现与内容

- 表现：抓图 / 地形帘幕 / 音效 / 运镜（`CameraDriver.PanToMapLocAndSize`、`CameraShaker.DoShake`、`SectionLayer_IndoorMask.BakeGravshipIndoorMesh` 都是核心的，可白拿；要自写的只是"抓图 + 帘幕"几十行）。
- 内容：材料 / 研究 / 仪式与质量 / 落地事故 Def / 派系。
- **砍掉不影响机制成立** ⇒ 默认最后做或不做。

---

## 6. 每批的通用验收与基线读数

**验收命令（照抄即可）**：

```
# 一键验证（8 步：Debug 全量重建 → 纯测试 → 集成测试 → 移植测试 → Def/XML 校验
#           → 提交物存在 → Release 确定性构建（两次字节相同）→ 重建并入档 DLL → 校验 DLL 一致）
powershell -ExecutionPolicy Bypass -File tools/test-all.ps1
#   可选：-NoDllRebuild（不动入档 DLL）/ -WarningDiff（多列一张警告类别 diff）/ -SkipConfig / -SkipDeterminism
#   退出码：0 = 全过，1 = 有步骤失败

# 部署到游戏（游戏内测之前必做，否则测的是旧 DLL）
tools/rebuild-dll.ps1          # Release 构建
tools/Deploy-LiteToGame.ps1    # 拷到游戏目录
# 游戏内自证：PFL 测试页签会显示 DLL 构建时间——对不上就是没换上新 DLL
```

**游戏内验收面**：调试页签 `PFL 测试` → `00 验收`（自检进度窗口）/ 一键测试（全覆盖）；
`PflTestKit` 的判定纪律：0 条判据 ⇒ `UNCHECKED`，**绝不折算成 PASS**。

**基线读数**：**开工当天现测现记，不要抄历史数字**（历史读数跨了多次改造，抄了会误判回归）。
要记的形状：`0 错误 / N 警告（唯一类别数）/ 纯测试 N / 集成 N / 移植 N`，收工逐项对照。

---

## 7. 红线（六条，"不要做"）

1. **不要引入 Odyssey 依赖**：不 `MayRequire`、不判 `OdysseyActive`、不引用它的类/DefOf/Def（见 §3.2/§3.3）。
2. **不要复用 Odyssey 的判定**：`TerrainDef.IsSubstructure` 对我们自己的地形恒假；判定必须自带（§3.3）。
3. **不要"移植一份留一份"**（本仓 J1/J2/J3 纪律）：旧的落地路径（"扣料 + 销毁"）与新链**不许并存**——
   要么改要么删，每批收工 `git grep` 点名删除物必须零调用点。

另外三条同等重要：

4. **不要夹带第二机制**（一步一个机制）。
5. **不要把测试场景改软**（场景一经用于裁决就冻结；跑不完就如实说并让用户定）。
6. **不要为凑探针伪造可见行为**（"没法探"是合法结论，但必须显式登记）。

---

## 8. 六个未裁定项（**裁定前不要开工 P2 及以后**）

| # | 未裁定 | 影响 | 我的倾向与理由 |
|---|---|---|---|
| ① | **"砖是什么"**（连通判据的输入）：专用地板地形 / 任意建筑格 / 可通行地板 / 原版 Room | 直接决定"孔洞"有没有物理意义（砖是墙 ⇒ 所有房间都是洞；砖是地板 ⇒ 房间算前景） | 建议"建筑格八向相邻"或"对接口相邻"起步：**零成本**。若选"专用地板地形"，就要把整套底架系统（地形 + affordance + 建造链 + 渲染层 + PlaceWorker）补回来 |
| ② | **R5 的 Δv 账** | 低轨降落要退掉的是**轨道速度**不是距离：500 km 圆轨报价 **5506.6 m/s**、200 km 约 **5678 m/s**（与入轨同量级） | 三选一：**(a)** 照价收（物理诚实，报价链已现成、验收区间 [5000,6100] 已有）；**(b)** 宣布"重力驱动在低空免除轨道力学"，代价换成别的门槛（冷却/高度带/速度窗口）；**(c)** 要求玩家先自己反推减速到亚轨道 |
| ③ | **地表船 vs 船内图谁是权威** | 同一个东西两份表示；最危险的是**伤害**：地表 `Thing.hitPoints` 与轨道 `SpacePart` HP 转换时必须对齐，否则"轨道被打穿、落地完好" | 建议以**物（Thing）的 HP 为准**（它能跨形态携带），`SpacePart` HP 作为轨道期的派生视图 |
| ④ | **两条造船路径的关系**：发射台"产品式"（`RocketDesignSpec` 数据定义）vs "就地长出来"（地图几何派生） | 本仓 J1/J2/J3 要求先回答"分工并存还是取代其一"；**这是最大的架构风险，不是技术风险** | 建议先只保留**一条**（把另一条显式登记为"暂不支持"），避免两个权威 |
| ⑤ | **搬运的原子性做法**：单 tick 原子 vs 带 `Phase` 的可恢复阶段机 | 决定 P1/P3 的实现形态与存档正确性 | 建议**单 tick 原子**（船的规模有限，一次搬得完；省掉整套恢复路径）。若做不到，照 `MapArchiveManager` 的 `Phase` 范式 |
| ⑥ | **"哪块保图"的规则**（R2 分裂时） | 决定玩家体验与确定性 | 建议"**含驾驶台的那块保图**"（语义清楚、玩家可见、确定性），不要"最大块"这种隐形策略 |

另外一条小的：**P8 的表现与内容砍到哪**（砍掉不影响机制成立）。

---

## 9. 开放未知 / 风险登记

1. **不装 Odyssey 时三张口袋图的现状未验证**（§3.2 第 1 条）——P0 会实测；若发现已坏，先修再谈方案。
2. **`ownerEntityId` 单值与"搬运中"状态**：中间态必须对全部反查点可解释（`GetMyEntity`/操舵台/瞄准/相机/登船，共 4 个 owner 反查点 + 6 处 first-wins 读取点）。
3. **两套"层"**：Odyssey 的 `Orbit` 层（玩家装了 DLC 时）与我们的 `Moon` 层互不理会；天地往返我们走 ECI（`GetSurfaceState`），不走 PlanetLayer 的 tile 语义——**别把两套混起来用**。
4. **共存风险**：`canLaunchGravship=false` 只挡起飞**不挡建造** ⇒ 玩家装了 DLC 时仍能在我们船上盖重力引擎；要靠我们的判定不认它的引擎，或直接在我们的图上禁建。
5. **时间尺度**：任何"飞行时长"都要先和我们时间尺度对齐（游戏内一天 = 60000 s；我们在这上面栽过）。
6. **`Room.Vacuum` 的真空判定要自写**（`VacuumUtility.GetVacuum`/`IsRoomAirtight` 不装 DLC 恒 0/false；但 `BiomeDef.inVacuum`/`Room.Vacuum`/`ExposedToSpace`/房间更新器自动填值都是核心的，白拿）。
   顺带补上现在的弱占位：`RocketLaunchConditions.HasSealedRoom` 只是"存在一个不贴地图边缘的房间"。

---

## 10. 给未来自己的四条提醒

1. **先读 §1 的顺序**，别从代码开始读——四个形态/四条链的关系只有 §4 那三行。
2. **别重推机制**：§3 那张表里的每条都带 `文件:行号` 或实测数字；研究稿里有更细的口径。**要重推的是我标了"未验证"的那一条**。
3. **§8 的 ① ② ④ 没裁定之前不要开工 P2 及以后**——方案分叉全取决于这三条；可以先做 P0（与方案解耦）和 P1 的容器骨架（不依赖①②④）。
4. **每批收工做两轮反思**（先批判：只管过度声明/遗漏/自相矛盾/新引入的不完整；再反思这个批判：只管结论是否过度/论证是否算错/有没有漏掉更重要的）。**停止条件：第二轮不许开新议题、两遍为止。**

---

## 11. 文件地图（新增/改动落点）

**新增（建议）**：
- `Source/PioneerFramework/Base/Game/ShipStorage.cs` —— 搬运态容器（P1）
- `Source/PioneerFramework/Base/Game/ShipTransfer.cs` —— 搬运原语（P1）
- `Source/PioneerFramework/Base/Game/ShipTopology.cs` —— 连通判据接入（`IsMySubstructure` + 分区/计数，P2）
- `1.6/Defs/` 下自建**空间 Biome**（P0）；新建 Def 一律 `PF_` 前缀
- 实验室：`Source/TopologyLab/`（已完成，**不参与 mod 编译**）

**改动（落点）**：
- `Base/Game/SpaceGameComp.cs`：`DestroyGroup`（图处置，P3）、`TryLandAtTile`（P4）、`CheckPlanetCollision`（P3/P4）
- `Base/MapComp/SpaceMapGenerator.cs`：biome（P0）、图尺寸自适应（P5）、`FindPocketMap` 的空值语义（P3）
- `Launch/LaunchService.cs`：起飞新链（P5，注意它与旧链的分界：旧链不搬 Thing/Pawn 且要求已有舱内图）
- `GroundAssembly/`：与天地桥一族的换绑（P1/P4/P5）

---

## English Translation

# Handoff: Map Ship — Docking / Landing / Launch / Separation (Construction Plan for Four Chains)

- Date: 2026-09-26
- Status: **Plan draft, work not started** (this file is the construction basis for whoever picks it up, not a design discussion record)
- Companion research: `DesignNotes/奥德赛飞船系统研究-20260924.md` (mechanism overview §0–§13, topology review §14, literature §15, lab conclusions §16)
- Companion code: `Source/TopologyLab/` (connectivity algorithm lab, **excluded from mod compilation**) + its external doc `Algorithms-and-Derivations.md`

---

## 0. Current Status in One Sentence

We are building a "ship lives right inside the map" spacecraft system **without depending on the Odyssey DLC**:
ships cycle between three forms (**ground building cluster → transit state → map-bearing group**),
and **launch / landing / docking / separation are actually four endpoints of one single "transfer primitive"**;
"whether this ship is still one ship" is determined by **connected component count = 1** (topology algorithm verified by lab testing).
The issue now is not "can we do it," but **six semantics not yet decided** (§8) — until those are settled, writing code would be guessing.

---

## 1. Reading Order (follow this order, do not skip)

1. **This file** (construction plan and red lines)
2. `Algorithms-and-Derivations.md` (`Source/TopologyLab/`, connectivity criterion algorithm, derivation, and measurements — **the version suitable to share with others**)
3. `DesignNotes/奥德赛飞船系统研究-20260924.md` §12–§13 (dependency boundary for "no DLC dependency": what we get for free, what we must write ourselves, four landmines)
4. Same file §14–§16 (topology review: why complementary pairing is required, why batch deletion must check "sum of positive parts", lab measurements)
5. Existing design docs (to understand the current state, **but note scope differences from this plan**):
   - `Spacecraft-Ground-Construction-and-Launch-Flow-v1.md` (repo root)
   - `DesignNotes/Spacecraft-Management-UI-Implementation-Plan.md` (§9.2 "spawn persistent crew cabin on landing + reconnect pocket map" = predecessor of our landing chain; P5 not started)
   - `DesignNotes/Boarding-System-Design-20260824.md` (§5.1 space↔ground deferred; §8 has a precedent for approach thresholds)

---

## 2. Already Decided (**do not re-debate**)

| # | Ruling | Quote / Basis |
|---|---|---|
| D1 | **Do not mind rewriting an Odyssey** | User 2026-09-24 |
| D2 | **Do not introduce Odyssey dependency** (hence a rewrite) | User 2026-09-25. Hard constraint: neither `MayRequire` nor checking `ModsConfig.OdysseyActive`; **zero use** of Odyssey-provided classes/functions |
| D3 | In orbit, **a Group with a Map = a ship**; **only one ship allowed per map** (docked ships count as one) | User R1 |
| D4 | When multiple ships appear on a map, auto-split **before maneuvering** (R2). **Not "two Groups sharing a map"** — "it is not two Groups; one actually gets destroyed" | User R2 + 2026-09-25 correction |
| D5 | **Docking = landing on the target map** (R3): when velocity is matched and position is close, "take off", destroy initiator Group, transfer info to ship, choose a spot on the target map to land, and **that spot must connect it into one connected region with the existing ship** | User R3 |
| D6 | **Surface → orbit** (R4): first spawn a ship flying upward a very short distance, then convert to a PFL Group | User R4 |
| D7 | **Orbit → surface** (R5): no orbital-mechanics auto-landing ⇒ when orbit is low enough, pick a tile close enough to the Group as landing point; Group turns into a ship flying to target point to land | User R5 |
| D8 | `DestroyGroup` does not touch the map ⇒ need **sound Group ↔ Odyssey-like ship conversion**, and **a new ship storage mechanism** | User 2026-09-25 |
| D9 | Connectivity criterion uses **topological methods** (winding number = components − holes); **approach provided and lab-verified** | User-supplied + lab all green |

---

## 3. Facts Not to Re-Derive

### 3.1 Our Current State (know these before editing code)

| Fact | Location |
|---|---|
| Ships/stations/missiles are all `SpaceEntity` + `SpaceEntityGroup`; **`HasMap`/`MapId` live on Entity** (not on Group) | `Base/Core/SpaceEntity.cs:34,35,200` |
| **Map ↔ Entity is strictly 1:1**: `SpaceMapComp.ownerEntityId` is a **single int**, `LinkEntityToMap` has no occupancy guard (silent overwrite) | `Base/MapComp/SpaceMapComp.cs:200`, `Base/MapComp/SpaceMapGenerator.cs:389-411` |
| Group-level map lookup is **first-wins**: `GetLinkedMapComp()` takes any member ⇒ if two groups share a map, **the second group loses the "engines on map" propulsion source** | `Base/Core/SpaceEntityGroup.cs:523-547` |
| **`DestroyGroup` never touches the map**: does not destroy, archive, or handle Pawns ⇒ destroying a map-bearing group leaves an **orphan map** (existing real leak surface: `CheckPlanetCollision` and `TryLandAtTile` both call it directly at the end) | `Base/Game/SpaceGameComp.cs:593-629`, `:4790-4808`, `:4955` |
| Active landing currently = deduct propellant + two messages + `DestroyGroup`, **no map/buildings spawned, no launch pad connected** | `Base/Game/SpaceGameComp.cs:4902-4955` |
| `SpaceMapComp.linkedPartId` is a **write-only dead field** (zero readers except debug logs) — ready-made slot for "which hull owns this map" | `Base/MapComp/SpaceMapComp.cs:203` |
| Surface-space bridge family already exists: `SpacecraftBridge` (pure data, four ids) / `SpacecraftMapParent : MapParent` / `SpacecraftMapRegistry` (scans `AllWorldObjects` to rebuild) / `CompUmbilicalTower` (`EnsureSpacecraftMap`+`RebindBridge`, bidirectionally binds vanilla `MapPortal.exit ↔ PocketMapExit.entrance`) / `Building_RocketUmbilicalTower : MapPortal` / `Building_SpacecraftExit : PocketMapExit` | `Base/MapComp/`, `GroundAssembly/` |
| Pocket-map binding is **all ids, no cross-layer pointers**; `SpaceMapGenerator.FindPocketMap(mapId)` = `Find.Maps.FirstOrDefault(uniqueID == mapId)` ⇒ **once the map is destroyed it immediately returns null** (root cause of "map exists but cannot enter") | `Base/MapComp/SpaceMapGenerator.cs:333` |
| Three custom pocket maps have **hardcoded size 50×50** (`RocketDesignSpec.mapWidth/mapHeight = 50`) ⇒ **large ships lose parts on launch**; must switch to bounding-box adaptive sizing | `GroundAssembly/RocketDesignSpec.cs:29,32`, `1.6/Defs/MapGeneration/MapGenerator_*.xml` |
| `MapArchiveManager` (closest existing thing to "pack whole ship"): **refuses maps with Pawns**, stores only "buildings + compressible things + per-cell terrain", **does not store** loose items / zones / storage groups / designations / gas / temperature & vacuum / power connections / story state | `Base/MapComp/MapArchiveManager.cs:137-186,249-272` |
| Whole repo has **zero hits** for `ThingOwner` / `TransferableUtility`; `LaunchFromGround` **moves no Thing/Pawn** (only injects propulsion parameters), and **requires an existing cabin map** or rejects launch | `Launch/LaunchService.cs:101-232` |
| `DockingPorts` is an **always-empty placeholder** (three fields + serialize only, zero logic); the real parking in use is `CompShuttleDock` (spawns a Thing on map, no owner field, multiple can coexist) | `Base/MapComp/DockingPort.cs`, `Base/Buildings/CompShuttleDock.cs` |
| Single source of truth for surface↔space conversion = `GetSurfaceState` (`SurfaceState`/`GroundStateAtLaunch`/`TileToEci`/`EciToTile` (sub-satellite lookup)/`EciToLongLat`/`GetLayerForBody`/`GetBodyForLayer`) | `Launch/GetSurfaceState.cs` |
| Landing quote convention: `Δv = \|vShip − vTargetSurface\|` (includes body translation + co-rotation), distance gate `min(1000 km, 0.35R)`; **no Δv upper cap**, only game-side rejection is **propellant feasibility** | `Base/Orbital/LandingQuote.cs:65,85-88`, `Base/Core/SpaceConstants.cs:45,51` |
| Our only custom layer is `Moon` (`rangeDistanceFactor`/`isSpace`/`defaultMapWorldObject` none set) | `1.6/Defs/PlanetLayerDefs/PlanetLayers_Celestial.xml` |
| Approach threshold precedent (boarding): `dist<400 && relv<15 → Land()`, checked every 2 ticks | `DesignNotes/Boarding-System-Design-20260824.md` §8.1 |

### 3.2 Existing Implicit Odyssey Dependencies (**after D2 these are all bugs**)

| # | Location | Problem |
|---|---|---|
| 1 | `MapGenerator_SpacePocket.xml:17`, `MapGenerator_RoomPocket.xml:22`, `MapGenerator_RocketCabin.xml:22` | `<biome>Orbit</biome>` is an **Odyssey BiomeDef** ⇒ whether these three maps can generate without the DLC has **never been verified** |
| 2 | `Base/MapComp/SpaceMapGenerator.cs:54-61` | Fallback `GetNamedSilentFail("SpacePocket")` fetches Odyssey's generator |
| 3 | `Combat/CombatManager.cs:2689` `IsSpaceFloor` | Checks `defName=="Space"`, while `Space` terrain is confirmed in `Defs/Odyssey/TerrainDefs/Terrain_Natural.xml:5` ⇒ always false without DLC; also basically always false on our own space maps (which use `MetalTile`) ⇒ **suspected dead check; verify what it protects first** |
| 4 | New Def naming | Always `PF_` prefix; **do not collide with Odyssey defNames** (especially never `Substructure`); if a player has the DLC, both def sets coexist and name collisions throw errors |
| 5 | `Base/Game/CelestialBodyLayerManager.cs` | Custom `Moon` layer and Odyssey `Orbit` layer ignore each other (`PlanetLayer.Visible/Raycastable` whitelist omits `Orbit`) |

### 3.3 Things That Go "Silently Dumb / Null" Without the DLC (**will trip you if touched**)

`TerrainDef.IsSubstructure` hard-requires `OdysseyActive` ⇒ **even if our terrain carries the `Substructure` tag it is always false**:
**we cannot reuse vanilla substructure predicates, only vanilla infrastructure**; we must write our own `IsMySubstructure(cell)`.
Also three real landmines **declared in Core with zero guards yet depending on Odyssey Defs**:
`SubstructureGrid` draw/`MarkDirty` (touches null `ThingDefOf.GravEngine`/`StatDefOf.SubstructureSupport`),
`SectionLayer_GravshipMask.RegenerateGravshipShadowMask` (hard-fetches `TerrainDefOf.Space`),
putting a null def into `extraGenStepDefs` (`orderby x.def.order` NRE).
Reverse landmine: `GravshipCapturer`/`GravshipRenderer` **fail silently** without the DLC (callback never fires ⇒ flow hangs waiting), harder to debug than exceptions.

### 3.4 Connectivity Criterion Already Lab-Verified (**do not redo or re-debate**)

Lab `Source/TopologyLab/`, all four criteria **diff-checked at every step against brute-force full recompute**; full suite `exit=0` (864 random cases × ≤1500 steps × two pairings + 200 batch cases + 14 edge cases).
Measured on 250×250 = 62,500 cells: full recompute 1.4–1.9 ms; **single-cell add/remove 4.6 µs (4/8 pairing) / 24.6 µs (8/4)**;
batch 1000 cells 1.8 µs/cell; worst case (cutting the bridge of a dumbbell) scans 31,125 cells = O(component), reconnecting scans 0 cells.
**Two conclusions that must be inherited**: ① foreground and background must use **complementary pairing** ((4,8) or (8,4); mixing breaks Jordan curve theorem);
② batch-deletion repair gate must check the **sum of positive parts**, not net change.

---

## 4. Unified Model (backbone of the whole plan)

```
Form A: Ground building cluster   A bunch of buildings on a normal Map (player's ship on the ground)
Form B: Transit state ShipStorage No map, lives only a few ticks (not a persistent state)
Form C: Map-bearing group         Ship in orbit = SpaceEntity/Group + HasMap/MapId (1 map = 1 ship)
```

**One primitive**: `transfer primitive` — move the **entire contents of a connected region** from one map to another, or into transit state:
per-cell snapshot (terrain/roof/gas/room temperature & vacuum + each Thing's relative cell/rotation/HP + zones/storage groups/designations/power connections/story state + Pawn relative cell/rotation/drafted),
per-cell restore, **atomic in a single tick**.

**Four chains = four endpoints of this primitive**:

| Chain | From | To | User ID |
|---|---|---|---|
| Launch | Ground map (A) | **New** ship interior map + Group (C) | R4 |
| Landing | Ship interior map (C) | Target surface map (existing or new) | R5 |
| Docking | Ship A interior map (C) | Ship B interior map (C), landing spot must connect to B's existing ship | R3 |
| Separation | Two pieces on one map | Two maps, each "1 map 1 ship" | R2 |

⇒ **Write the transfer primitive once; all four chains are its callers.** Do not write a separate transfer for any chain.

---

## 5. Construction Phases (one mechanism per step; missing any of the four items means incomplete)

> Universal discipline (applies to every phase): ① write mechanism ② **write probe** — "cannot probe" is a legal conclusion but must be explicitly recorded ③ run tests (0 errors + 0 new warnings + test count non-decreasing) ④ **anti-regression** (measure baseline fresh before starting, compare item by item when done).
> Red lines: **never smuggle in a second mechanism**; never **fake visible behavior** just to satisfy a probe.

### P0 Prerequisite Cleanup: Implicit Odyssey Dependencies (decoupled from plan, do first)

- What: §3.2's five items (focus: switch the three maps to a **custom space Biome**, `BiomeDef.inVacuum=true`; replace `SpacePocket` fallback with custom; verify what `IsSpaceFloor` actually protects).
- Criteria: without Odyssey, the three pocket maps can generate (or degrade explicitly with logs); zero hits for `ModsConfig`/`Odyssey` in `.cs` (excluding comments).
- Probe: one "pocket map generation self-test" case (`PflTestKit`): assert map generated + `map.Biome` non-null + key Defs resolved.
- Why first: it is the concrete check for D2, **completely decoupled from the four chains**, and independently verifiable.

### P1 Transfer Container (`ShipStorage`) — D8's "new ship storage mechanism"

- Required checklist (modeled on Odyssey `Gravship`'s fields + **three extra things it does not have**):
  - Common: each Thing/Pawn relative cell + rotation (Pawn also drafted state) / power switch & `connectParent` / roof / foundation / surface terrain + terrain color / terrain designations / gas / zones / bounding box & occupied rect / **room temperature and vacuum** / thrusters / external doors / field-extender positions / story state / auto-slaughter config / destination & departure tile / journey percentage / facing
  - **Extra ① align the two damage scales** (surface `Thing.hitPoints` ↔ orbital `SpacePart` HP, otherwise "shot through in orbit, pristine on landing")
  - **Extra ② docking port state** (`DockingPorts` is always empty now; once docking semantics hold, it must travel with the ship)
  - **Extra ③ ground-bridge rebinding** (`SpacecraftBridge` four ids: unbind on launch, rebind on landing; note `RebindBridge` **overwrites unconditionally** — guard against re-entrancy)
- Robustness quartet: **single-tick atomic** / **idempotent** (triggering same transfer twice must not move twice) / **short-lived** (see below) / **no leak during transit** (set map owner to explicit "in transit" marker during conversion so every lookup uniformly sees "transferring" instead of "missing").
- ★ **Transit state must be short-lived**: explicitly mandate it only lives a few ticks; **orbital flight always uses Form C (with map)** ⇒ Pawn needs/growth/events keep running under map semantics; we don't have to rewrite everything for a "mapless ship."
- Criteria: **pack-restore round-trip invariant** (exact match item by item) + idempotent + single-tick atomic.
- Probe: `PflTestKit.Kind.Invariant` (involves RimWorld types, cannot run in pure core ⇒ attach in-game; unrunnable sub-items **explicitly registered as Unchecked**, never coerced to PASS).
- Red line: **no topology, no UI, no docking in this step**.

### P2 Connectivity Criterion Integration (bring the lab in)

- Prerequisite: **§8 undecided item ① "what is a tile/brick" must be settled first** (it decides whether holes have physical meaning).
- What: custom `IsMySubstructure(cell)` + region/count (reuse lab algorithm & criteria); **do not reuse** `TerrainDef.IsSubstructure` (§3.3).
- Corner-touching semantics must align with **pathfinding (4-neighbor walkability) / room regions / airtight vacuum** — for the same "two cells touching only at a corner," the three systems can give different answers.
- Criteria: change sequence diff-checked step-by-step against brute-force full recompute (counts / identity `w%4==0 && w/4==c−h` / regions).
- Probe: one "in-map build/demolish sequence replay" test, diff-checked every step.

### P3 Map Lifecycle (plug `DestroyGroup`'s hole) — **foundation of all four chains**

- Decide semantics: when a group is destroyed, what happens to its map (archive / destroy & handle crew / hand to successor).
- Hard requirement: **at every tick boundary (including save points), every map has exactly one owner, or is explicitly "in transit"**.
  `FindPocketMap`/`GetMapComp` immediately return null once destroyed ⇒ intermediate states would be read externally as "has map but cannot enter."
- Must change current code: `CheckPlanetCollision` and `TryLandAtTile` call `DestroyGroup` directly at the end (existing orphan-map leak surface).
- Criteria: no orphan maps created; **invariant still holds after save/load round-trip** (merge into existing S11 load criterion).
- Probe: after load, assert "every map has exactly one owner or explicit in-transit."
- Reference pattern: `MapArchiveManager`'s resumable phase machine with `Phase` (if not single-tick atomic, must be built that way).

### P4 Landing (R5)

- What: change `TryLandAtTile` from "deduct propellant + destroy" to "deduct propellant + **transfer to target map** (existing or new) + **connect ground bridge**."
- **Prerequisite ruling: Δv bill** (§8 undecided item ②).
- Landing spot: `EciToTile` sub-satellite point + `LandingQuote` distance gate + **time window** (spot moves with rotation/orbit).
- Criteria: after landing, map exists and contents match item-by-item (round-trip invariant); bridge valid; repeat trigger idempotent.
- Probe: extend `LandingAcceptanceRunner` by four items (map exists / content matches / bridge valid / idempotent).
- Keep observability: existing `lastLandingConsumedKg` / `lastLandingQuotedDeltaV` fields and messages (acceptance checks log readings, not "looks right").

### P5 Launch (R4)

- Current boundary: existing `LaunchFromGround` is **real ascent + circularization**, but it **moves no Thing/Pawn** and **requires an existing cabin map** ⇒ new chain must add "move ground cluster into ship interior map."
- Must also do: **adaptive ship interior map size from bounding box** (hardcoded 50×50 now ⇒ large ships lose parts on launch; Odyssey's `canResizeToGravship` is precedent, we implement our own).
- What D2 allows keeping is only "infrastructure": `GenStepWithParams` + `MapGenerator.GenerateMap(extraGenStepDefs)` injection channel, `SectionLayer` reflection auto-registration, `LayerSubMesh`, `CameraDriver`/`CameraShaker` (free when writing custom cutscenes).
- Criteria: no leftover junk on the ground after launch (or explicitly register what stays); interior contents match; Group's `HasMap`/`MapId` accurate.
- Probe: launch→land **closed-loop round-trip invariant**.

### P6 Docking (R3)

- Trigger: velocity matched + position close (threshold precedent `dist<400 && relv<15`, see §3.1).
- Placement constraint: **connected to existing ship on target map** (using P2's criterion) + **reject if it doesn't fit** (**never clear-land** — that would delete a teammate's reactor).
- After docking: port state travels with ship, groups merge, **"1 map 1 ship" invariant holds**.
- Criteria: reject when disconnected (negative contract); when connected, `c == 1` after merge; repeat trigger idempotent; **save mid-confirmation is recoverable**.
- Probe: geometric test suite (flush / non-flush / corner-touch only) + invariants.

### P7 Separation (R2)

- Trigger: before maneuvering, check connected components > 1 ⇒ split.
- **Prerequisite ruling: "which piece keeps the map"** (§8 undecided item ⑥) — must be **deterministic** and **player-visible** (no hidden heuristic choosing for the player).
- Criteria: after split, 1 ship per map; both contents intact (round-trip invariant checked separately on each side); **deterministic** (same input repeatedly gives same output, independent of traversal order).
- Probe: determinism test (repeat run & compare).

### P8 (cuttable) Presentation and Content

- Presentation: capture / terrain curtain / audio / camera (`CameraDriver.PanToMapLocAndSize`, `CameraShaker.DoShake`, `SectionLayer_IndoorMask.BakeGravshipIndoorMesh` are all in Core, free; only need ~tens of lines for "capture + curtain").
- Content: materials / research / rituals & quality / landing mishap Defs / factions.
- **Cutting this does not affect mechanism correctness** ⇒ default to last or skip.

---

## 6. Common Acceptance & Baseline Readings Per Batch

**Acceptance commands (copy-paste ready)**:

```
# One-click verification (8 steps: Debug full rebuild → pure tests → integration tests → port tests → Def/XML check
#   → deliverables exist → Release deterministic build (two runs byte-identical) → rebuild & archive DLL → verify DLL match)
powershell -ExecutionPolicy Bypass -File tools/test-all.ps1
#   Optional: -NoDllRebuild (leave archived DLL untouched) / -WarningDiff (extra warning category diff table) / -SkipConfig / -SkipDeterminism
#   Exit code: 0 = all pass, 1 = some step failed

# Deploy to game (mandatory before in-game testing, otherwise you test the old DLL)
tools/rebuild-dll.ps1          # Release build
tools/Deploy-LiteToGame.ps1    # copy to game directory
# In-game self-proof: PFL test tab shows DLL build time — mismatch means new DLL wasn't loaded
```

**In-game acceptance surface**: debug tab `PFL 测试` → `00 验收` (self-test progress window) / one-click test (full coverage);
`PflTestKit` verdict discipline: 0 criteria ⇒ `UNCHECKED`, **never coerced to PASS**.

**Baseline readings**: **measure and record fresh on the day work starts; never copy historical numbers** (historical numbers span multiple refactors and copying them causes false regression alarms).
Shape to record: `0 errors / N warnings (unique category count) / pure tests N / integration N / port N`; compare item by item at wrap-up.

---

## 7. Red Lines (six "Do Nots")

1. **Do not introduce Odyssey dependency**: no `MayRequire`, no `OdysseyActive` checks, no referencing its classes/DefOfs/Defs (see §3.2/§3.3).
2. **Do not reuse Odyssey predicates**: `TerrainDef.IsSubstructure` is always false for our terrain; write our own (§3.3).
3. **Do not "port one copy and leave the old one"** (repo J1/J2/J3 discipline): old landing path ("deduct propellant + destroy") and new chain **may not coexist** —
   either change or delete; at batch end every named deletion must have zero call sites under `git grep`.

Three equally important ones:

4. **Do not smuggle in a second mechanism** (one mechanism per step).
5. **Do not soften test scenarios** (once a scenario is used for verdicts it is frozen; if it can't finish, say so and let the user decide).
6. **Do not fake visible behavior to satisfy a probe** ("cannot probe" is a legal conclusion, but must be explicitly recorded).

---

## 8. Six Undecided Items (**do not start P2 or later before ruling on these**)

| # | Undecided | Impact | My leaning & reason |
|---|---|---|---|
| ① | **"What is a brick"** (input to connectivity criterion): dedicated floor terrain / any building cell / walkable floor / vanilla Room | Directly determines whether "holes" have physical meaning (if bricks are walls ⇒ all rooms are holes; if bricks are floors ⇒ rooms count as foreground) | Suggest starting with "8-neighbor building cells" or "docking-port adjacency": **zero cost**. Picking "dedicated floor terrain" means rebuilding the entire substructure stack (terrain + affordance + build chain + render layer + PlaceWorker) |
| ② | **R5 Δv bill** | De-orbiting from low orbit removes **orbital velocity**, not distance: 500 km circular quotes **5506.6 m/s**, 200 km ≈ **5678 m/s** (same order as launch) | Three options: **(a)** charge full price (physically honest, quote chain ready, acceptance band [5000,6100] exists); **(b)** declare "grav drive waives orbital mechanics at low altitude" and swap cost for another gate (cooldown/altitude band/velocity window); **(c)** require player to retro-burn to suborbital first |
| ③ | **Who is authoritative: ground ship vs interior map** | Two representations of the same object; most dangerous is **damage**: surface `Thing.hitPoints` and orbital `SpacePart` HP must align on conversion, else "shot through in orbit, intact on landing" | Suggest **Thing HP as source of truth** (travels across forms), `SpacePart` HP as derived orbital view |
| ④ | **Relationship between two shipbuilding paths**: launch-pad "product style" (`RocketDesignSpec` data def) vs "grown in place" (derived from map geometry) | Repo J1/J2/J3 requires answering "split roles and coexist, or replace one"; **biggest architectural risk, not technical risk** | Suggest keeping **only one** first (explicitly mark the other "unsupported for now") to avoid two authorities |
| ⑤ | **Transfer atomicity approach**: single-tick atomic vs resumable phase machine with `Phase` | Determines implementation shape and save correctness for P1/P3 | Suggest **single-tick atomic** (ship size is bounded, movable in one shot; avoids a whole recovery path). If infeasible, follow `MapArchiveManager`'s `Phase` pattern |
| ⑥ | **Rule for "which piece keeps the map"** (during R2 split) | Determines player experience and determinism | Suggest **"piece containing the cockpit keeps the map"** (clear semantics, player-visible, deterministic), not hidden heuristics like "largest piece" |

One small extra: **how far to cut P8 presentation/content** (cutting does not affect mechanism correctness).

---

## 9. Open Unknowns / Risk Register

1. **Current state of the three pocket maps without Odyssey is unverified** (§3.2 item 1) — P0 will test this; if already broken, fix before debating the plan.
2. **Single-valued `ownerEntityId` and "in transit" state**: intermediate state must be interpretable by all lookup points (`GetMyEntity`/helm/targeting/camera/boarding — 4 owner lookup points + 6 first-wins read sites).
3. **Two sets of "layers"**: Odyssey's `Orbit` layer (if player has DLC) and our `Moon` layer ignore each other; surface↔space goes via ECI (`GetSurfaceState`), not PlanetLayer tile semantics — **do not mix the two**.
4. **Coexistence risk**: `canLaunchGravship=false` only blocks launch, **not building** ⇒ players with the DLC can still build a grav engine on our ship; either our checks ignore its engine, or ban building it on our maps.
5. **Time scale**: any "flight duration" must first align with our time scale (1 in-game day = 60000 s; we have been bitten here before).
6. **`Room.Vacuum` check must be self-written** (`VacuumUtility.GetVacuum`/`IsRoomAirtight` always return 0/false without DLC; `BiomeDef.inVacuum`/`Room.Vacuum`/`ExposedToSpace`/room updater auto-fill are all in Core, free).
   Also replace the weak placeholder `RocketLaunchConditions.HasSealedRoom`, which only checks "there exists a room not touching map edge."

---

## 10. Four Reminders for Future Me

1. **Follow §1's reading order**, do not start by reading code — the relation among the four forms/four chains is only in those three lines of §4.
2. **Do not re-derive mechanisms**: every row in §3's table carries `file:line` or measured numbers; the research doc has finer detail. **Only re-derive items I marked "unverified".**
3. **Do not start P2 or later before §8 items ① ② ④ are ruled on** — all plan forks depend on those three; you may do P0 (decoupled) and P1's container skeleton (independent of ①②④).
4. **At the end of every batch, run two reflection passes** (first critique: only overclaiming / omissions / self-contradictions / newly introduced incompleteness; then reflect on the critique: only whether conclusions overreached / math errored / something more important was missed). **Stop condition: round 2 opens no new topics; stop after two passes.**

---

## 11. File Map (new / modified locations)

**New (suggested)**:
- `Source/PioneerFramework/Base/Game/ShipStorage.cs` — transit container (P1)
- `Source/PioneerFramework/Base/Game/ShipTransfer.cs` — transfer primitive (P1)
- `Source/PioneerFramework/Base/Game/ShipTopology.cs` — connectivity integration (`IsMySubstructure` + regions/counts, P2)
- Custom **space Biome** under `1.6/Defs/` (P0); all new Defs prefixed `PF_`
- Lab: `Source/TopologyLab/` (complete, **excluded from mod compilation**)

**Modified (locations)**:
- `Base/Game/SpaceGameComp.cs`: `DestroyGroup` (map disposal, P3), `TryLandAtTile` (P4), `CheckPlanetCollision` (P3/P4)
- `Base/MapComp/SpaceMapGenerator.cs`: biome (P0), adaptive map sizing (P5), `FindPocketMap` null semantics (P3)
- `Launch/LaunchService.cs`: new launch chain (P5; note boundary vs old chain: old chain moves no Thing/Pawn and requires existing cabin map)
- `GroundAssembly/`: rebinding with the surface-space bridge family (P1/P4/P5)
