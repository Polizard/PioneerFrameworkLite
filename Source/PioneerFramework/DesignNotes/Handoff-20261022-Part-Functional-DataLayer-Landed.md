> [English Translation](#english-translation)

# 交接-20261022 — 部件功能化：数据层 + 电/热规则层

> 前件 = `Handoff-20261021-MultiPart-Collision-Perf-PairCompleteness.md`（§11.34–§11.38）。
> 本件覆盖 **2026-10-22 凌晨**的施工（两批）：设计稿 `部件功能化-设计与性能约束-20261022.md` 的
> **§8 步 1 / 步 2 / 步 3 / 步 4 / 步 5** + **§7 统一失效语义** + **§11.3–§11.6 双血条**。
> 文件名日期 = 最近一次编辑；本件是活文档，后续再改请按规矩改名。

**状态一行**：闸门 **11/11 全绿** · 交付件 `26693CF5A5C195BA…`（**2,284,032 B**）；
仓库 = 游戏目录**同哈希、已部署** · 测试 **813 纯数学 / 890 游戏 / 6271 移植面** · 警告 **207** ·
确定性双构建同字节 · **变异未跑**（待补 M35–M52，见 §2）。

> 本件已含**十三批**：①数据层 · ②电/热规则层 · ③装甲 · ④欠电拒绝点火 · ⑤控制核心 ·
> ⑥零件→推进合成 · ⑦载荷舱数据层 · ⑧载荷部署 + 调试入口 · ⑨载荷套娃跑批 · ⑩引擎热源 ·
> ⑪RCS 罐标签 + 动量轮（核心/状态/力矩/主线程步）· ⑫坎星魔法轮开关 · ⑬按级号抛级。
> 各批判据与回退互相独立；详细读数见 §1.13。

---

## §0 现场速览

| 项 | 值 |
|---|---|
| 起点 | HEAD `3bb4aee`（docs）；工作区里 10-21 那批未提交改动原样保留 |
| 两批形状 | 批① **只动数据层与聚合语义**；批② **只加一条每步 O(1) 的群级规则**。两批都无新 UI、无新 tick、无玩家可见新玩法 |
| 交付件 | `1.7/Assemblies/PioneerFrameworkLite.dll` = `CC89D724…`，2,260,480 B；游戏目录同哈希 |
| 闸门 | 11/11：Debug 构建（0 错 / 207 警告）· 813 纯数学 · 825 游戏 · 6271 MJ · Def 校验 · 冻结 1.6 · 帧系审计 · 确定性双构建 · 交付件重建/校验 |
| 新测试 | **+46**：批① 29（`PartConditionTests` 15、`PartRoleTableTests` 4、`PartComponentPresetTests` 6、`PartHotAccessBench` 1、其余既有）；批② 17（`PowerThermalCoreTests` 10、`PowerThermalIntegrationTests` 7）+ `PowerThermalBench` 1 |
| 事故 | `Source\PioneerFramework\obj\Debug` 写入被拒（缺 WRITE_OWNER）⇒ 已修，见 §4 |
| 未提交 | 全部改动未 commit/push（用户口径：不问提交/推送） |

---

## §1 本批完成清单（设计稿 §8 的步 1→2→3，外加 §7/§11）

### 1.1 步 1：热循环换 span（§2-A）✅

**改动**：`SpaceEntity.PartsList`（`internal List<SpacePart>`，只给本程序集热循环用）；
`CombatManager` 三处热循环（`CollectPartAabbs` / `CollectPartAabbsInClip` / `CountUsableParts`）
改 `CollectionsMarshal.AsSpan(entity.PartsList)`。对外仍是只读 `IReadOnlyList<Part>`。

**台架**（`PartHotAccessBench`，同进程同轮交错，256 件 × 64 遍 × 201 采样取中位数）：

| 路径 | ns/件 | µs/遍 | 分配 |
|---|---|---|---|
| `IReadOnlyList` 接口 | **3.25** | 0.83 | 0 B |
| `Span` | **2.66** | 0.68 | 0 B |
| Δ | **−18.4%** | | 校验和两侧逐位相等 |

口径：这是**取件微循环**，不含几何运算；生产 `part盒重组` ≈42 ns/件，故这一刀在整链里
约 **1.4%**（0.6 ns/件）。**不吹大**：它值的是"零风险、顺手拿"，不是性能拐点。

**回退**：三处 `span` 换回 `entity.Parts[i]`，删 `PartsList` 一行。

### 1.2 §11.3–11.6 双血条 + 效率 ✅

**改动**：
- `SpacePart.condition`（0–1，默认 1，进 `ExposeData`）+ `ConditionCap`（= `hp/MaxHp`，`hp≤0` ⇒ 0）
  + `Efficiency`（`clamp((min(cond,cap) − 0.2)/0.8, 0, 1)`）；
- `ApplyWear(float)`：**只由事件驱动**（命中/维护），夹 `[0, cap]`，返回实际扣量；
- `ApplyDamage`：结构伤顺带压维护上限；摧毁 ⇒ `condition = 0`；`MarkPartDestroyed` 同样归零；
- `PartComponentData.AccumulateStats(ref ShipStats s, float efficiency)` —— **签名全线改**，
  8 个既有组件逐个声明"哪些贡献乘效率"：推力/发电/产热/散热/传感/干扰/挂点功耗乘；
  **质量绝不乘**；货舱容量不乘（几何量）；
- `Repair` 语义不变（修结构 ≠ 保养）。

**判据**（`PartConditionTests`，13 条）：
新件 `Efficiency` **恰为 1.0f** 且 `sensorRange/jamStrength/mass` **逐位等于原值**（不是"差不多"）·
曲线 `1.0→1` / `0.6→0.5` / `0.2→0` / `0.19→0` · 结构 50 ⇒ 上限 0.5 ⇒ 效率 0.375 ·
摧毁两条路径 `condition` 都归零 · 读档把坏数据（cond 0.9 / hp 40）夹回 0.4 ·
磨损夹零且已摧毁件拒收。

⚠ **浮点事实（写进判据，别再惊讶）**：`condition=0.6` 时效率是 **0.50000006**（差 1 ULP，
浮点除法），所以"逐位不变"只承诺**未磨损快路径**（`c ≥ 1 ⇒ 1.0f`）。测试用相对容差，
只有新件那条用逐位相等。

**回退**：删 `condition/ConditionCap/Efficiency/ApplyWear`、`AccumulateStats` 改回单参、
`MarkPartDestroyed` 删 `condition = 0` 一行。⚠ 回退要连 `ExposeData` 的 `condition` 一起删
（否则旧代码读新档会报未知字段——开发期不做旧档兼容，但别留半截）。

### 1.3 §7 统一失效语义（角色表）✅

**改动**：
- `PartRole` 词表（12 个：None/Hull/Cabin/Thruster/Tank/Sensor/Jammer/Intake/Inertia/Reactor/Radiator/Cargo/Weapon）；
- `PartComponentData.Role`（虚属性，默认 None）+ 每个组件声明；
- `PartRoleTable`（`Components/PartRoleTable.cs`）：**角色 → 收口**的唯一表；
  `AggregationOnly` = 无需额外动作（损毁件功能项本来就被 `RecalculateShipStats` 跳过），
  只有 `Tank`（漏光）与 `Thruster`（该台 ve/ṁ 出局）有实体级副作用；
- `SpaceEntity.MarkPartDestroyed` 从"按组件类型写死"改成 **`PartRoleTable.ApplyFailure` 按角色分派**，
  并且**按组件实例**收口；
- `ComponentRegistry.RegisterBuiltIns()`（启动时把 12 个内置组件逐个触达注册——只被目录预置
  `typeId` 字符串引用的组件否则永远不会注册）+ `ValidateRoles()`；
- `PioneerFrameworkLiteMod` 构造时调 `RegisterBuiltIns + PartRoleTable.Validate()`：
  **缺行 / 注册组件没声明角色 ⇒ 启动期抛**（不是运行时静默）。

**判据**（`PartRoleTableTests`，4 条 + 既有 `DamagedPartSemanticsTests` 6 条）：
表完整 · 12 个角色都有组件认领（词表不悬空）· 新组件已注册 ·
**一件挂两台引擎被打坏 ⇒ 两台都出局**（旧实现按 `GetComponent` 只出局第一台；40→20 的读数钉住）。

**回退**：`MarkPartDestroyed` 两行换回 `LeakTankPart(part); DisableEnginePart(part);`；
删角色表与 `Role` 声明（组件行为零变化——角色只影响失效分派）。

### 1.4 步 3：四个哑组件（§5 的供给端）✅

| 组件 | 槽位 | 参数 |
|---|---|---|
| `ReactorComponentData` | `powerGen` / `heatProduction` | `powerGenWatts` / `heatProductionWatts`（**成对填**） |
| `RadiatorComponentData` | `heatDissipation` | `dissipationWatts` |
| `CargoComponentData` | `cargoCapacity` | `capacityKg`（**不乘效率**） |
| `WeaponMountComponentData` | `powerDraw` / `heatProduction` | `weaponDef` / `mountOffsetX/Y/Z` / `mountYawDegrees` / `ammoCapacity` / `powerDrawWatts` / `heatProductionWatts` |

四个都**不贡献质量**（结构件给）、都有 Role、都能 `ApplyPreset`、都走 `Write/Read` 单通道
（**不覆写 `Clone`** —— 故意的：默认 `Clone` 走 Write/Read，加字段只改一处，堵住
"ExposeData 加了、Clone 漏了"那类历史事故）。
另给 `EngineComponentData` 加了 `heatProductionWatts`（默认 0，零行为变化），供热闭环成对补入。

**判据**：四组件只写自己那几个槽、质量恒 0；`condition=0.6` 时除货舱容量外全部按效率缩。

### 1.5 步 2：目录预置（§4）✅

**改动**：
- `PartComponentPreset`（`typeId` + `List<PartComponentPresetParam>{key,value}`）+ `ApplyTo(part)`；
- `ShipPartDef.presets`（**通用**字段，不再加角色专用字段）；
- 8 个组件全部实现 `ApplyPreset(key,value)`（数值固定 `InvariantCulture`，不跟玩家区域走）；
- `DesignPartAssembler` 在"结构质量 + 类别组件"之后按 **XML 书写顺序**应用预置；
- `1.7/Defs/ShipParts/ShipParts.xml` 新增 4 条 debug 目录（反应堆/散热器/货舱/武器挂点），参数全走预置。

**判据**（`PartComponentPresetTests`，6 条）：
预置装配 vs 手写 `AddComponent` ⇒ `ShipStats` **17 个字段逐位相等** · XML 每个元素都绑得到字段 ·
每个 `typeId` 已注册 · 每个参数键都被组件认领（拼错会红，不静默留默认）·
反应堆"有发电必有产热"· 未知键/坏数字返回 false。

**回退**：删 `PartComponentPreset.cs` 与 `ShipPartDef.presets`、装配器去掉预置循环、
XML 删 4 条新目录 ⇒ 回到"手写组件"。

### 1.6 证据链（RS，按红线 11 先证据后改码）

`ShipPartDef.presets` 的 XML 形态（`<li>` **不写** `Class`）由两条加载器分别取证：
- `Verse.DirectXmlToObject.ClassTypeOf<T>(XmlNode)`：无 `Class` 属性 ⇒ 返回 `typeof(T)`；
- `Verse.DirectXmlToObjectNew.ResolveTypeForNode(Type, XmlNode)`：同上（返回 `defaultType`）。
⇒ 列表元素类型 = 字段声明类型，不需要 `Class`、不需要把类型注册进游戏程序集清单。
另：`ListFromXml<T>` 对每个 `<li>` 先 `ValidateListNode` 再 `ObjectFromXml<T>`（出错会 Log.Error 并跳过）。

### 1.7 第二批：步 4 电 + 步 5 热（规则层）✅

**形状**：纯函数内核 + 群级状态 + **每步 O(组数)/每组 O(1)**；物理步里**不遍历组件**（§0-1 红线）。

- `PowerThermalCore`（`Components/`）：`Step(in Inputs) → Outputs` 纯函数。分配顺序固定
  **推进 > 护盾 > 武器 > 传感器**；供给 = 发电 + 电池放电（受放电上限与存量约束）；
  剩余发电按充电上限回充；输出 4 个通道 brownout + 总 brownout + `overheat`。
  超温默认公式 `1 / (1 + max(0, 产热−散热) / max(散热, 1e-3))`：不超温**恰 1.0**。
- `ShipStats` **+6 槽**：`powerDrawPropulsion/Shield/Weapon/Sensor`（四通道，总 `powerDraw` 由它们求和）、
  `powerDischargeLimit`、`powerChargeLimit`（`powerStorage` 改为**容量**口径）。
- `BatteryComponentData`（新组件 + `PartRole.Battery`）：只给**容量/充放上限**三个静态量；
  **当前存量是群级** `SpaceEntityGroup.StoredEnergyJ`（持久化）。理由：存量每步都变，逐件存就得每步扫组件。
- 组件接线：引擎 `powerDrawWatts`（推进通道）、传感器 `powerDrawWatts`（传感通道）、
  武器挂点 `powerDrawWatts`（武器通道）、电池（容量/限值）。全部默认 0 ⇒ **老船零行为变化**。
- `SpaceEntityGroup`：`RecomputeDerived` 里把 Σ 聚合缓存成 10 个 float（`HasPowerOrHeat` 标记）；
  `UpdateAllMovements` 每步对标记群跑一次 `StepPowerThermal`（主线程，物理并行区之前）；
  新槽必须在 `SpaceEntity.RecalculateShipStats` 同步（已加）。
- 目录：新增 `PF_ShipPart_Battery_Debug`（5 MJ / 200 kW 充放）。

**判据**（`PowerThermalCoreTests` 10 条 + `PowerThermalIntegrationTests` 7 条）：
功率守恒（供给 0–1000 W 扫描，`used ≤ supply`）· 优先级（150 W 供给下 100/50/0/0）·
单调性（供给↑ brownout 不降，需求↑ 不升）· 电池放电受"上限 ∧ 存量/dt"双约束 ·
充电受"剩余 ∧ 充电上限 ∧ 剩余容量"三约束 · 无输入恰 1/1 · 同输入逐位同输出 ·
组件→部件→实体→群四层接线。

**读数**（`PowerThermalBench`，Debug 口径）：典型有电船 **134 ns/群/步**；无输入快路径 **51 ns/群/步**；
老船走 `HasPowerOrHeat=false` 分支，每群每步只付一次 bool 判断。

**本批的默认裁定**（用户 2026-10-22「不需要我测试就回到主线继续做」⇒ 按设计稿默认值落地，可改）：
1. **周期 = 每物理步**（Normal 2 s/步）。设计稿写"每秒"，但规则比步还细没有意义；这已是"最细节拍"。
2. **活动折算**：推进 = `HasActiveBurn`；护盾/武器/传感器**恒开**（护盾系统未落地；武器挂点无"正在开火"
   开关；被动阵列本来常开）——留了活动系数入口，等各自子系统给信号。
3. **消费端未接线**：`Brownout/Overheat` 已算出来并可读，但**没有任何系统乘它**（见 §2-1 的理由）。

**回退**：`UpdateAllMovements` 删 `StepAllGroupsPowerThermal` 一行 + 删 `SpaceEntityGroup` 的
`StepPowerThermal/BuildPowerInputs/缓存字段` + 删 `PowerThermalCore.cs`/`BatteryComponentData.cs` +
`ShipStats` 六槽与两处聚合行 ⇒ 回到数据层状态（组件保留也无害：它们只写槽）。

### 1.8 第三批：§11.1–11.2 装甲 ✅

**形状**：**只影响伤害计算**（不参与碰撞几何、不参与命中判定、不参与质量）；只在命中事件读 ⇒ 零每步成本。

- `ArmorMaterialDef`（新 Def）：`protectionPerMm`；三种 debug 材料 = 轧钢 1.0 / 陶瓷 1.8 / 复合 2.6。
- `SpacePart.armorMaterial`（Def 引用）+ `armorThicknessMm`；`ArmorValue = 厚度 × 每毫米防护`。
- `ArmorMath`（纯函数）：`StructuralFactor = clamp(pen/(pen+armor), 0.05, 1)`（**无装甲恰 1**）；
  `WearAmount = dmg × 0.3 / MaxHp`（**维护伤不吃装甲**，否则重甲件永不失修）。
- `SpacePart.ApplyProjectileDamage(damage, penetration)` = **战斗侧唯一入口**：结构走装甲、维护不吃装甲；
  `ApplyDamage` 仍是纯结构通道（旧调用点/调试直接杀件不变）。
- 三个命中入口全接：射弹（`proj.armorPenetration`，**该字段早就存在只是没人消费**）、激光
  （`weapon.def.armorPenetration`）、爆炸（常量 10，口径未定，见 §2）。
- 目录：6 条 debug 零件的装甲厚度/材料（推进器 10mm 钢 · 储罐 12mm 钢 · 反应堆 15mm 钢 ·
  电池 4mm 钢 · 散热器 4mm 钢 · 货舱 8mm 钢 · 武器挂点 25mm 复合）。
- **RS 证据**（Def 引用字段怎么加载）：`DirectXmlToObjectNew.EmitIlToCreateAndPopulateComplexType`
  对 `GenTypes.IsDef(type)` 的字段走 `RegisterObjectWantsCrossRef`（按 `InnerText` 的 defName 解析；
  空文本 ⇒ 置 null）。所以 `<armorMaterial>PF_Armor_Steel</armorMaterial>` 是合法形态。

**判据**（`ArmorTests` 11 条）：无装甲系数**恰 1**（旧行为逐位不变）· 曲线 `20/(20+20)=0.5`、
`5/25=0.2`、穿透 0 ⇒ 下界 0.05 · 穿透↑不降、装甲↑不增 · 装甲只减结构伤、维护伤两边扣一样多 ·
过杀仍摧毁且 `condition` 归零 · 不可毁件既不扣血也不磨损 · **装甲不改质量/几何** · 目录→零件拷贝。

**已知口径缺口**：爆炸的"弹头穿透"没有字段 ⇒ 先给常量 `ExplosionArmorPenetration = 10`（登记 §2-3）；
装甲**不加质量**是用户裁定（§11.1），"加厚变重"要显式 `armorMassKg` 字段，本批不做。

**回退**：三个命中入口换回 `ApplyDamage` + 删 `ApplyProjectileDamage`/`ArmorMath`/`ArmorMaterialDef`
+ 删 `SpacePart` 两字段与 Scribe + 删 `ShipPartDef` 两字段 + 删 `ArmorMaterials.xml` 与目录里的
`armorMaterial/armorThicknessMm` ⇒ 伤害回到旧口径（`condition` 仍会被结构伤压上限，那是 §11.3 的既有行为）。

### 1.9 第四批：推进消费端 —— **欠电 ⇒ 拒绝点火**（用户 2026-10-26 裁定）✅

**裁定**：不要"按比例降推力"，要**拒绝点火**。落成三条语义：

1. **全有或全无**：推进通道要么全额供给、要么本步完全不需求（`PowerThermalCore.CanSupplyChannel`：
   发电 + 电池可放 ≥ 需求）。**不再给"一半推力"**——那会变成"点了火却推不动"，还白烧电池；
2. **点火入口拒绝**：`SpaceEntityGroup.StartBurn` 先问 `CanSupplyPropulsionNow()`（用上一步电快照 +
   群级实时存量）；不够 ⇒ **直接返回、不置 `HasActiveBurn`**，置 `BurnIgnitionBlockedByPower`；
3. **燃烧中掉电**：`StepPowerThermal` 置 `PropulsionPowered=false`（并把本步推进需求收成 0），
   物理并行区只写 `result.BurnStarvedNoPower`（不碰 group），**主线程统一 `EndBurn()`** ——
   与"工质尽"同一条退场路径，不留僵尸燃烧。

**数据出处**：`ShipPartDef.powerDrawWatts`（点火功耗，默认 0）→ `EngineComponentData.powerDrawWatts`。
⚠ **默认 0 是刻意的**：`LaunchService` 的默认设计用调试推进器、不带反应堆；若给老推进器填功耗，
**既有发射会全部点不着火** ⇒ 新增一条独立目录 `PF_ShipPart_Thruster_Electric_Debug`（100 kW，
一台调试反应堆 120 kW 刚好够）作为该机制的验收件，老推进器保持 0。

**判据**（`PropulsionPowerGateTests` 11 条）：`CanSupplyChannel` 的发电/放电上限/存量/dt=0 四档 ·
无推进需求恒可点火（**零行为变化**）· 欠电 `StartBurn` 被拒（`HasActiveBurn=false` + 读数位）·
够电正常点火 · 电池补差（受"放电上限 ∧ 存量/dt"双约束）· 燃烧中欠电 ⇒ `PropulsionPowered=false`、
`BrownoutPropulsion` 仍为 1（需求被收掉）、`PowerDemandW=0` · 目录 `powerDrawWatts` → 引擎组件 → `ShipStats`。

⚠ **既有测试的一处语义更新**（不是软化）：`PowerThermalIntegrationTests.GroupStep_StoresBrownoutAndDrainsBattery`
原来用**推进**通道演示"比例分配 + 放电"，裁定后推进不再按比例 ⇒ 改用**武器**通道演示同一读数
（推进的全有全无另由 `PropulsionPowerGateTests` 钉住）。

**回退**：删 `StartBurn` 的电门 + `StepPowerThermal` 的 `effective` 改写 + `ComputeGroupPhysics` 的
`burnRunning` 门与 `BurnStarvedNoPower` 分支 + 三个读数位 + `CanSupplyChannel` + `ShipPartDef.powerDrawWatts`
与目录新推进器 ⇒ 回到"电只算不用"的状态（伤害/装甲/双血条不受影响）。

### 1.10 第五批：控制核心（用户 2026-10-26：火箭四件之一，KSP 命令舱语义）✅

**语义（v1，刻意最小）**：
1. **装过才要求**：没装过控制核心的舰（EVA/导弹/无人机/调试船）完全不受影响 —— 老内容零变化；
2. **装过就粘住**：`RequiresControlCore` 随实体落盘；失去核心 ⇒ **永久失控**，不因残骸被拆掉而复活；
3. **失控 = 不能点火/操舵**：`StartBurn` 拒绝（置 `BurnIgnitionBlockedNoControl`）；操舵台直接关闭；
   PFView 的 `CanOperateGroup` 也拒（复用通用不可操作文案，未新增翻译键）。

**落点**：`ControlCoreComponentData`（无字段的标记组件，`PartRole.Control`）· 角色表行 →
`SpaceEntity.HandleControlCoreLost()`（失控 + 走关键件失能）· `SpaceEntity.SyncControlCorePresence()`
在 `OnPartsChanged`/`SetParts`/读档时重算 · 组级 `RequiresControlCore/HasIntactControlCore/IsControllableNow()`
（`RecomputeDerived` 里从各实体 OR 上来）· 目录 `PF_ShipPart_ControlCore_Debug`（`category=control`）·
装配器 `control` 分支。

**判据**（`ControlCoreTests` 9 条）：注册/角色 · 装核心可操作 · 没装豁免 · 打坏后永久失控且拆残骸不复活 ·
运行期加装核心生效 · 组级有/无/失去核心三档点火 · 目录→组件→实体。

**未做**：载人/无人区分与耗电（KSP 探测器核心要 EC）——等有载人系统再给 `powerDrawWatts`；
"控制核心必须在设计里"目前**只靠目录/设计自觉**，没有装配期硬校（下一步可加）。

**回退**：删组件/角色行/目录行/装配分支 + `SpaceEntity` 三字段与两方法 + 组级三字段与点火门 +
操舵/PFView 两个 gate ⇒ 回到无控制权概念（其余系统不受影响）。

### 1.11 第六批：零件 → 推进合成（`PartPropulsionBuilder`；载荷舱的前置）✅

**用户 2026-10-26 裁定**："导弹/卫星就是一个 part 叠控制核心 + 工质罐 + 引擎"；"Group 生成时初始化一次"。

- 新类 `Base/Core/PartPropulsionBuilder.cs`：从 part 的 `Engine/Tank` 组件合成 `PropulsionData`
  （等效 ve = `Σ(ve·ṁ)/Σṁ`，同 `(工质,RCS)` 一组）；**只补空**（已有显式推进不覆盖）· **只管无图**（有图船在地图侧）·
  **生成一次 + 变更重建**。
- 钩子：`SpaceGameComp.RegisterGroup` 首次（仅 `!HasPropulsionData`）；`SpaceEntity.InvalidateStats`
  在 `PropulsionFromParts` 为真时重建（损毁/增删/换罐自动跟上；显式推进实体只付一次布尔判断）。
- `SpaceEntity.PropulsionFromParts` 落盘；读档后 `PostLoadInit` 的 `InvalidateStats` 自动重建。
- 判据 6 条（`PartPropulsionBuilderTests`）：单 part 引擎+罐出推进 · 混合引擎 ve 加权 · 显式推进不覆盖 ·
  罐容变更重建 · 损毁引擎出局 · 只有罐不产生网络。全量游戏 **863/863**。
- 未做：工质消耗后罐镜像质量与 `PropulsionData.mass` 的同步由既有 `SyncCombinedTankFuel` 管，本类只在
  结构变化时重建；RCS 罐归主网（RCS 专用罐未做）。

**回退**：删 `PartPropulsionBuilder.cs` + `SpaceEntity.PropulsionFromParts` 与两处钩子 +
`RegisterGroup` 合成循环 + Scribe 行 ⇒ 回到"推进只由生成点手写"。

### 1.12 第八批：载荷舱部署 + 调试入口（交付件 `241844BD…`，2,268,160 B）✅

- `SpaceGameComp.TryDeployPayload(parent, bayPart, out reason)`：注册表取设计 → `BuildParts(includeCabin:false)`
  → 新组（**逐字段拷贝父组位置/速度/姿态/角速度** + `CelestialBodyId`）→ `RegisterGroup` →
  `RegisterEntity`（同时触发零件→推进合成）→ 父舰 `RemovePart(舱)`；失败只回 reason、不改状态。
- `SpaceGameComp.RegisterEntity` 增加零件→推进合成钩子（载荷是"组先注册、实体后注册"，只挂 `RegisterGroup` 会漏）。
- 调试入口：`DebugTabMenu_PFL` →「07 场景 · 多part」→ **载荷舱·释放**：选中带 `payload-bay` 的舰，
  首次自动注册调试载荷（控制核心+罐+普通推进器，避开电推的欠电门）并绑定 `payloadDesignId`。
- 判据：数据层 2 条（`PayloadBayDataTests`）已绿；**部署本身 headless 测不了**（要 `SpaceGameComp`/Game）⇒
  **游戏内待验证**：新组位置/速度与父组逐位一致、父舰少一件、舱件消失、新组能点火。
- 回退：删 `TryDeployPayload` + `RegisterEntity` 钩子 + 调试入口（数据层保留无害）。

### 1.13 2026-10-26/27 后续各批（⑦–⑬）速查

| 批 | 内容 | 关键读数/判据 |
|---|---|---|
| ⑦ | 载荷舱数据层：`PayloadBayComponentData`（`payloadDesignId`、Role=Payload）+ `SpaceGameComp` 载荷注册表（深拷落盘）+ 装配器 `includeCabin:false` + 目录件 | `PayloadBayDataTests` 2 条 |
| ⑧ | `TryDeployPayload`：注册表 → 装配（无舱盒）→ 新组逐字段拷贝父组状态 → `RegisterGroup` → 父舰 `RemovePart`；`RegisterEntity` 增加零件→推进合成钩子 | 游戏内套娃跑批 |
| ⑨ | 载荷套娃跑批 + 自动点火：载荷设计自身含载荷舱，连放两级 | **13/13 PASS**（子/孙状态逐位一致、两级都能点火） |
| ⑩ | 引擎热源（裁定 A）：`ShipPartDef.heatProductionWatts` → 同一个 `EngineComponentData`；调试推进器 30 kW | `EngineHeatCatalogTests` 2 条 |
| ⑪ | RCS 罐标签（`rcsSupply`/`rcsEfficiency`）+ 动量轮：`WheelDesaturationCore`（纯函数）· `SpaceEntity.wheelMomentum/wheelCapacity` · `GetEngineTorqueAboutCom` · 主线程 `StepAllGroupsWheel`（O(1) 扣料） | 核心 7 条 · 状态 2 条 · 力矩 4 条；游戏内 **17/17 PASS**（对称 |τ|=0、偏置 L=500606 耗油 0.589 kg、RCS 空夹在容量） |
| ⑫ | 坎星魔法轮开关（`kerbinMagicWheel`，默认关）：只把引擎力矩从轮子入口掐掉，其余照旧 | 设置页可见、落盘 |
| ⑬ | 分级：`stageId`（0=上面级，设计逐条标定、不继承）+ `StagePartition`（纯函数）+ `TrySeparateStage`（抛最大级、父组留 0..max−1、新组无图、状态逐位拷贝） | `StagePartitionTests` 3 条 + 跑批 **13/13 PASS**（连抛两次、新组自动合成推进、母舰仍可点火、单级拒绝） |

**两条踩过的坑（写下来防复发）**
1. 跑批夹具的质量必须**关于 COM 对称**，否则"对称引擎"仍有力矩（罐放偏了就会 FAIL）；
2. 跑批夹具的工质名必须是**真实 `PropellantDef`**（`PF_Propellant_Chemical` 等），写成 `"P"` 会被 `PartPropulsionBuilder` 静默跳过（未知工质不合成）。

**已知简化/未做（见 §2）**：抛级时轮子角动量留在父组（未按惯量分）· 有图船的推进在地图侧，抛级后地图侧不重建 ·
载荷工质 = B 自带初装（裁定已记、代码未做）· 载荷注册表只增不删。

---

## §2 未做 / 挂账（下一批的入口）

| # | 项 | 状态 | 入口 |
|---|---|---|---|
| 0a | **控制核心**（火箭四件之一） | ✅ 已做 | 见 §1.10；载人/无人与耗电未做 |
| 0b | **载荷舱**（火箭四件之一） | ⬜ 已裁、待施工 | 用户 2026-10-26 裁定：**A 注册表 + 载荷无 Map**；且"导弹/卫星 = 一个 part 叠控制核心+罐+引擎" ⇒ **先做 part→推进合成**（引擎缺口 2），顺序见 §3.1 |
| 0c | 引擎：逐件推力作用点 | 未做 | `GetEngineThrustTorque` 只算不用（仅验收台架读）；物理仍是船级聚合推力 |
| 0d | 引擎：运行期增删不改推力 | 未做 | 推力来自设计期推进网络；`AddPart` 一个引擎只改主推轴/热/电，不出 Δv |
| 1 | **电/热消费端接线** | **推进 ✅ / 其余未接** | 推进：**欠电 ⇒ 拒绝点火**（用户 2026-10-26 裁定，见 §1.9）。仍未接：传感器有效距离（`DetectTech`）、武器（桥接层）、护盾（尚无组件）。`Overheat` 也还没有消费者 |
| 2 | `EngineComponentData.heatProductionWatts` 的**目录出处** | **缺口** | 引擎参数走 `ShipPartDef` 专用字段、不走 presets；再挂一条 presets 会造出**第二台引擎**。`powerDrawWatts` 已按同一路线加了专用字段，产热同理待补 |
| 3 | **§11.1/11.2 装甲** | ✅ 已做 | `ArmorMaterialDef` + `SpacePart.armorMaterial/armorThicknessMm` + `ArmorMath` + `ApplyProjectileDamage`；三个命中入口全接（射弹吃 `proj.armorPenetration`） |
| 3b | 爆炸的"弹头穿透" | **占位** | 没有字段 ⇒ 常量 `ExplosionArmorPenetration = 10`；将来按装药量/爆距算 |
| 3c | 装甲质量（"加厚变重"） | 未做 | 用户裁定装甲不推导质量（§11.1）；要重量得加**显式** `armorMassKg` 字段 |
| 4 | 步 6：热字段下沉台架（§2-B） | 未做 | 门槛 **ns/件 < 25**；现在 42，A 刀后 ≈41.4 |
| 5 | 武器 part 端到端（§6） | 未接线 | 数据已就位；开火仍必须走 `CompMapDesignator → CompMapTurret`，禁止在 part 层长第二套 |
| 6 | `ammoCapacity` 消费者 | 未定 | 设计稿 §10 未定项（`WeaponDef` 弹药 vs `CompMapTurret` 口径） |
| 7 | 电池**逐件储能** | 简化 | 现在存量只在群级（`StoredEnergyJ`）；击毁某件不会带走它那份电。要做"漏电/起火/分舱"时一起设计 |
| 8 | 护盾组件 | 未做 | `powerDrawShield` 通道已留；组件/机制都还没有 |
| 9 | 同件多组件消费者 | 已知限制 | `FuelPlan` / `GetTankCapacitySum` / `Inertia` / 引擎力矩仍 `GetComponent<T>()` 取第一件 ⇒ 一件两罐只认第一个（用户 2026-10-22 问过，列入后续） |
| 10 | **`cachedJamStrength` 每轮重算累加**（**新发现的旧缺陷**） | 未修 | `SpaceEntityGroup.RecomputeDerived` 里 `cachedJamStrength += …` **没有在重算前清零**（只有 `+=`，全库无 `= 0`）⇒ 每次派生量失效（部件变化/点火/开机）都把 Σ干扰再加一遍。证据：`grep cachedJamStrength` 仅 4 处（声明/返回/两处 `+=`）。修法 = 重算开头补一行 `cachedJamStrength = 0f;` + 一条"两次失效后读数不变"的测试；**属 EW 平衡改动，未擅自改** |
| 11 | 目录数值 | 全是 debug 占位 | 装甲 1.0/1.8/2.6、厚度 4–25mm、电推 100 kW 都是占位；等台架/玩法定标 |
| 12 | 变异条目 M35–M42 | 未加 | 建议：① 摧毁不归零 condition；② 未磨损效率 ≠ 1.0；③ 角色表缺行不报错；④ 预置坏参数静默通过；⑤ 分配不守优先级；⑥ 超温系数不单调；⑦ **装甲不参与结构伤害**；⑧ **欠电仍点火**（`StartBurn` 不查 `CanSupplyPropulsionNow`） |

⚠ 四批都**没有**跑变异（全量 ~10 min，按"收口/提交前跑一次"的纪律）；收口前补条目再跑。

---

## §3 下一批：**载荷舱**（火箭四件里最后一件）+ 剩余电/热消费端

### 3.1 载荷舱（用户 2026-10-26 已裁：**A 注册表** + **载荷无 Map**）

**用户裁定三条**：
1. **不区分舰种**：导弹/卫星就是"一个 part 叠上控制核心 + 工质罐 + 引擎"，与火箭同一套组件模型；
2. 载荷内容走 **A 注册表**（`SpaceGameComp` 里 id → `RocketDesignSpec` 深拷，载荷舱存 id）；
3. 载荷载荷**不带 Map**（无内景）。

**这条裁定把"引擎缺口 2"顶到了前置**：单 part 导弹若只在 part 上挂 `EngineComponentData`，
**推力不会自己出现**——现有推力来自设计期推进网络（`PartPropulsionResolver` 只在发射装配链里跑）。
所以载荷舱之前必须先有 **`PartPropulsionBuilder`：从一组 part 的 Engine/Tank 组件合成
`PropulsionData`/地图虚拟推进**（这也是 ENGINE-2 缺口）。顺序建议：
① part→推进合成（导弹/卫星/载荷共用）→ ② `PayloadRegistry`（id → design 深拷 + 落盘）→
③ `PayloadBayComponentData`（Role=Payload，存 id）→ ④ `TryDeployPayload`（装配 → 新组逐字段拷贝父组
轨道状态 → `RegisterGroup` → 父舰 `RemovePart`，正常分离不走摧毁善后）→ ⑤ 调试入口 + 判据。

**部署流程（已定）**：`DesignPartAssembler` 需加 `includeCabin:false` 分支（载荷无舱盒，沿 Y 从 0 起堆）；
新组 = `AllocGroupId` + `CurrentOrbit` 逐字段拷贝（位置/速度/姿态/角速度）+ `CelestialBodyId` 继承 +
`RegisterGroup`；父舰 `RemovePart(载荷舱)`。**载荷工质 = B 自带初装**（用户 2026-10-26 裁定：
不从父舰分账；初装默认满罐、设计可覆写）。

### 3.2 剩余电/热消费端

**电/热的形状已定**（§1.7），推进已按裁定接成"欠电拒绝点火"（§1.9）。剩下：
1. **传感器**：`DetectTech` 的 `sensitivityMeters` 乘 `BrownoutSensor`（`RecomputeDerived` 是事件缓存，
   每步读数变化会逼它重算 ⇒ 系数放**读取点**，别放进缓存）；
2. **武器**：桥接层（`CompMapTurret`）读 `BrownoutWeapon` 决定射速/伤害系数（等 §6 端到端）；
3. **`Overheat`**：还没有任何消费者；口径未定（降射速？降推力？还是只做损伤？）——**需要裁**；
4. 护盾：组件都还没有。

**仍待用户裁**：`Overheat` 的作用对象、装甲材料三种的数值、引擎产热的目录出处（§2-2）。

---

## §4 事故与修复：obj 目录写不进去（2026-10-22 00:47）

**现象**：`dotnet build` 报 `MSB3491 Could not write lines to file obj\Debug\… Access to the path … is denied`；
同一时刻 `dotnet test` 挂死，留下 31 个空闲 MSBuild 节点进程（已清）。

**诊断**（`diagnose-windows-sandbox-acl`）：`Source\PioneerFramework\obj\Debug` / `obj` /
`Source\PioneerFramework` 三个目录**缺 WRITE_OWNER**（`owner` 是当前用户、`WRITE_DAC` 有、
`WRITE_OWNER` 无）。Everyone 的 `DeleteSubdirectoriesAndFiles` deny 是**预期**条目，不是元凶。

**修复**：给这三个目录补当前用户 FullControl allow（保留 deny/owner/SACL），逐条复核 `writeOwner=true`。
报告与回滚件：`_acl-repair-20261022/`（已进 `.gitignore`；**别删**，回滚命令在里面）。
修复后原命令直接通过（Debug 构建 3.4 s）。

**教训**：遇到"工作区内被拒绝"先跑同一个诊断命令，**别**靠改输出目录/关并行绕——
绕过去的代价是每次构建都慢且症状漂移。

---

## §5 文件清单

**新增**
- `Source/PioneerFramework/Components/PartRole.cs` · `PartRoleTable.cs`
- `Source/PioneerFramework/Components/ReactorComponentData.cs` · `RadiatorComponentData.cs` ·
  `CargoComponentData.cs` · `WeaponMountComponentData.cs`
- `Source/PioneerFramework/Base/Core/PartComponentPreset.cs`
- `Source/PioneerFramework.Tests/PartConditionTests.cs` · `PartRoleTableTests.cs` ·
  `PartComponentPresetTests.cs` · `PartHotAccessBench.cs`

**改动**
- `Base/Core/SpacePart.cs`（condition / 效率 / ApplyWear / 聚合传效率）
- `Base/Core/SpaceEntity.cs`（`PartsList` / 角色分派 / condition 归零 / 两个 handler 收组件实例）
- `Base/Core/ShipPartDef.cs`（`presets`）
- `Base/Core/PioneerFrameworkLiteMod.cs`（启动期自检）
- `Components/PartComponentData.cs`（`Role` / `AccumulateStats(eff)` / `ApplyPreset` / 解析公件）
- `Components/{Engine,Tank,Sensor,Jammer,Intake,HullMass,Room,PartInertia}*.cs`（Role / 签名 / 效率 / 预置）
- `Components/ComponentRegistry.cs`（`RegisterBuiltIns` / `ValidateRoles`）
- `Combat/CombatManager.cs`（三处 span）
- `GroundAssembly/DesignPartAssembler.cs`（预置接线）
- `1.7/Defs/ShipParts/ShipParts.xml`（4 条 debug 目录）
- `1.7/Assemblies/PioneerFrameworkLite.dll`（`E882D07F…`）
- `.gitignore`（`_acl-repair-*/`）

**批② 新增**
- `Source/PioneerFramework/Components/PowerThermalCore.cs`（纯函数内核）
- `Source/PioneerFramework/Components/BatteryComponentData.cs`
- `Source/PioneerFramework.Tests/PowerThermalCoreTests.cs` · `PowerThermalIntegrationTests.cs` · `PowerThermalBench.cs`

**批② 改动**
- `Components/ShipStats.cs`（四通道 + 充放上限六槽；`powerDraw` 改为通道求和）
- `Components/PartRole.cs` · `PartRoleTable.cs`（`Battery` 角色 + 收口行）
- `Components/ComponentRegistry.cs`（内置注册加电池）
- `Components/EngineComponentData.cs`（`powerDrawWatts`）
- `Components/SensorArrayComponentData.cs`（`powerDrawWatts`）
- `Components/WeaponMountComponentData.cs`（功耗走武器通道）
- `Base/Core/SpacePart.cs`（总功耗 = 四通道求和）
- `Base/Core/SpaceEntity.cs`（六槽聚合）
- `Base/Core/SpaceEntityGroup.cs`（电/热快照缓存 + `StoredEnergyJ` + `StepPowerThermal` + 落盘）
- `Base/Game/SpaceGameComp.cs`（每步 `StepAllGroupsPowerThermal`）
- `1.7/Defs/ShipParts/ShipParts.xml`（`PF_ShipPart_Battery_Debug`）
- `1.7/Assemblies/PioneerFrameworkLite.dll`（`CC89D724…`）

**批③ 新增**
- `Source/PioneerFramework/Base/Core/ArmorMaterialDef.cs`
- `Source/PioneerFramework/Base/Core/ArmorMath.cs`
- `Source/PioneerFramework.Tests/ArmorTests.cs`
- `1.7/Defs/Armor/ArmorMaterials.xml`（轧钢 / 陶瓷 / 复合）

**批③ 改动**
- `Base/Core/SpacePart.cs`（`armorMaterial` / `armorThicknessMm` / `ArmorValue` / `ApplyProjectileDamage` / Scribe）
- `Base/Core/ShipPartDef.cs`（`armorMaterial` / `armorThicknessMm`）
- `GroundAssembly/DesignPartAssembler.cs`（装甲从目录抄到零件）
- `Combat/CombatManager.cs`（三个命中入口改 `ApplyProjectileDamage` + `ExplosionArmorPenetration` 常量）
- `1.7/Defs/ShipParts/ShipParts.xml`（7 条 debug 目录加装甲）
- `1.7/Assemblies/PioneerFrameworkLite.dll`（`598E0A94…`）

**批④ 新增**
- `Source/PioneerFramework.Tests/PropulsionPowerGateTests.cs`

**批④ 改动**
- `Components/PowerThermalCore.cs`（`CanSupplyChannel`：全有或全无的供给判断）
- `Base/Core/SpaceEntityGroup.cs`（`lastPowerInputs` / `PropulsionPowered` / `BurnIgnitionBlockedByPower` /
  `BurnEndedByPower` / `CanSupplyPropulsionNow` / `StartBurn` 电门 / `StepPowerThermal` 收推进需求）
- `Base/Game/SpaceGameComp.cs`（`BurnStarvedNoPower` + 物理区燃烧门 + 主线程 `EndBurn`）
- `Base/Core/ShipPartDef.cs`（`powerDrawWatts`）
- `GroundAssembly/DesignPartAssembler.cs`（点火功耗抄到引擎组件）
- `1.7/Defs/ShipParts/ShipParts.xml`（`PF_ShipPart_Thruster_Electric_Debug`，100 kW）
- `Tests/PowerThermalIntegrationTests.cs`（比例分配读数改用武器通道——推进已改为全有全无）
- `1.7/Assemblies/PioneerFrameworkLite.dll`（`63DCA27D…`）

**批⑤ 新增**
- `Source/PioneerFramework/Components/ControlCoreComponentData.cs`
- `Source/PioneerFramework.Tests/ControlCoreTests.cs`

**批⑤ 改动**
- `Components/PartRole.cs`（`Control`）· `PartRoleTable.cs`（Control → `HandleControlCoreLost`）·
  `ComponentRegistry.cs`（内置注册）
- `Base/Core/SpaceEntity.cs`（控制核心三字段 + `SyncControlCorePresence` + `HandleControlCoreLost` + 落盘）
- `Base/Core/SpaceEntityGroup.cs`（组级控制权 + `IsControllableNow` + `StartBurn` 控制门）
- `Base/Game/SpaceGameComp.cs`（操舵门）· `PFView/MainTabWindow_PFView.Context.cs`（操作门）
- `GroundAssembly/DesignPartAssembler.cs`（`control` 类别分支）
- `1.7/Defs/ShipParts/ShipParts.xml`（`PF_ShipPart_ControlCore_Debug`）
- `1.7/Assemblies/PioneerFrameworkLite.dll`（`F227D07F…`）

---

## English Translation

# Handoff-20261022 — Part Functionalization: Data Layer + Power/Thermal Rules Layer

> Previous doc = `Handoff-20261021-MultiPart-Collision-Perf-PairCompleteness.md` (§11.34–§11.38).
> This doc covers work from **early morning 2026-10-22** (two batches): design doc `部件功能化-设计与性能约束-20261022.md`
> **§8 Steps 1 / 2 / 3 / 4 / 5** + **§7 unified failure semantics** + **§11.3–§11.6 dual health bars**.
> Filename date = last edit; this is a living document, rename per convention on future edits.

**Status one-liner**: Gate **11/11 all green** · Deliverable `26693CF5A5C195BA…` (**2,284,032 B**);
repo = game dir **same hash, deployed** · Tests **813 pure math / 890 game / 6271 ported surface** · Warnings **207** ·
deterministic dual-build same bytes · **mutation not run** (pending M35–M52, see §2).

> This doc now includes **13 batches**: ① data layer · ② power/thermal rules · ③ armor · ④ underpower ignition reject · ⑤ control core ·
> ⑥ part→propulsion synthesis · ⑦ payload bay data layer · ⑧ payload deploy + debug entry · ⑨ nested payload batch run · ⑩ engine heat source ·
> ⑪ RCS tank tag + reaction wheel (core/state/torque/main-thread step) · ⑫ Kerbin magic wheel toggle · ⑬ stage separation by stage ID.
> Criteria and rollback per batch are independent; detailed readings see §1.13.

---

## §0 Live Snapshot

| Item | Value |
|---|---|
| Starting point | HEAD `3bb4aee` (docs); uncommitted 10-21 batch in workspace left intact |
| Two-batch shape | Batch ① **touches only data layer & aggregation semantics**; Batch ② **adds only one O(1)-per-step group-level rule**. Neither adds UI, new tick, or player-visible gameplay |
| Deliverable | `1.7/Assemblies/PioneerFrameworkLite.dll` = `CC89D724…`, 2,260,480 B; game dir same hash |
| Gate | 11/11: Debug build (0 errors / 207 warnings) · 813 pure math · 825 game · 6271 MJ · Def check · frozen 1.6 · frame audit · deterministic dual-build · deliverable rebuild/check |
| New tests | **+46**: Batch ① 29 (`PartConditionTests` 15, `PartRoleTableTests` 4, `PartComponentPresetTests` 6, `PartHotAccessBench` 1, rest existing); Batch ② 17 (`PowerThermalCoreTests` 10, `PowerThermalIntegrationTests` 7) + `PowerThermalBench` 1 |
| Incident | Write to `Source\PioneerFramework\obj\Debug` denied (missing WRITE_OWNER) ⇒ fixed, see §4 |
| Uncommitted | All changes uncommitted/unpushed (user rule: don't ask to commit/push) |

---

## §1 Completed Checklist for This Batch (Design Doc §8 Steps 1→2→3, plus §7/§11)

### 1.1 Step 1: Switch Hot Loops to Span (§2-A) ✅

**Change**: `SpaceEntity.PartsList` (`internal List<SpacePart>`, internal hot loops only);
three hot loops in `CombatManager` (`CollectPartAabbs` / `CollectPartAabbsInClip` / `CountUsableParts`)
switched to `CollectionsMarshal.AsSpan(entity.PartsList)`. External API stays read-only `IReadOnlyList<Part>`.

**Bench** (`PartHotAccessBench`, same process same-round interleaved, 256 parts × 64 passes × 201 samples median):

| Path | ns/part | µs/pass | Alloc |
|---|---|---|---|
| `IReadOnlyList` interface | **3.25** | 0.83 | 0 B |
| `Span` | **2.66** | 0.68 | 0 B |
| Δ | **−18.4%** | | checksum bit-identical both sides |

Basis: this is a **part-fetch micro-loop**, excluding geometry math; production `part盒重组` ≈42 ns/part, so this cut is
about **1.4%** of the full chain (0.6 ns/part). **Not over-claimed**: its value is "zero risk, free pickup", not a perf inflection point.

**Rollback**: revert 3 `span` sites back to `entity.Parts[i]`, delete 1 line `PartsList`.

### 1.2 §11.3–11.6 Dual Health Bars + Efficiency ✅

**Change**:
- `SpacePart.condition` (0–1, default 1, in `ExposeData`) + `ConditionCap` (= `hp/MaxHp`, `hp≤0` ⇒ 0)
  + `Efficiency` (`clamp((min(cond,cap) − 0.2)/0.8, 0, 1)`);
- `ApplyWear(float)`: **event-driven only** (hit/maintenance), clamped `[0, cap]`, returns actual deduction;
- `ApplyDamage`: structural damage also lowers maintenance cap; destruction ⇒ `condition = 0`; `MarkPartDestroyed` zeroes it too;
- `PartComponentData.AccumulateStats(ref ShipStats s, float efficiency)` — **signature changed everywhere**,
  8 existing components each declare "which contributions multiply efficiency": thrust/power-gen/heat-prod/heat-diss/sensor/jammer/mount-power-draw multiply;
  **mass never multiplies**; cargo capacity doesn't multiply (geometric quantity);
- `Repair` semantics unchanged (structural repair ≠ maintenance).

**Criteria** (`PartConditionTests`, 13 tests):
new part `Efficiency` **exactly 1.0f** and `sensorRange/jamStrength/mass` **bit-identical to original** (not "close enough") ·
curve `1.0→1` / `0.6→0.5` / `0.2→0` / `0.19→0` · structure 50 ⇒ cap 0.5 ⇒ efficiency 0.375 ·
both destroy paths zero `condition` · load clamps bad data (cond 0.9 / hp 40) back to 0.4 ·
wear clamps at zero and destroyed parts reject it.

⚠ **Float fact (written into criteria, don't be surprised again)**: at `condition=0.6`, efficiency is **0.50000006** (1 ULP off,
float division), so "bit-identical" is only promised on the **unworn fast path** (`c ≥ 1 ⇒ 1.0f`). Tests use relative tolerance;
only the new-part test uses bit equality.

**Rollback**: delete `condition/ConditionCap/Efficiency/ApplyWear`, revert `AccumulateStats` to 1 param,
delete `condition = 0` line in `MarkPartDestroyed`. ⚠ Rollback must also remove `condition` from `ExposeData`
(otherwise old code reading new saves reports unknown field — no legacy save compat during dev, but don't leave half-states).

### 1.3 §7 Unified Failure Semantics (Role Table) ✅

**Change**:
- `PartRole` enum (12: None/Hull/Cabin/Thruster/Tank/Sensor/Jammer/Intake/Inertia/Reactor/Radiator/Cargo/Weapon);
- `PartComponentData.Role` (virtual property, default None) + each component declares it;
- `PartRoleTable` (`Components/PartRoleTable.cs`): single source of truth for **role → resolution**;
  `AggregationOnly` = no extra action needed (destroyed part functional contributions are already skipped by `RecalculateShipStats`),
  only `Tank` (drain dry) and `Thruster` (that unit's ve/ṁ offline) have entity-level side effects;
- `SpaceEntity.MarkPartDestroyed` changed from "hardcoded by component type" to **`PartRoleTable.ApplyFailure` dispatch by role**,
  and resolves **per component instance**;
- `ComponentRegistry.RegisterBuiltIns()` (touches all 12 built-in components at startup to register them — components referenced only by catalog preset
  `typeId` strings would otherwise never register) + `ValidateRoles()`;
- `PioneerFrameworkLiteMod` ctor calls `RegisterBuiltIns + PartRoleTable.Validate()`:
  **missing row / registered component missing role ⇒ throw at startup** (not silent at runtime).

**Criteria** (`PartRoleTableTests`, 4 tests + existing `DamagedPartSemanticsTests` 6 tests):
table complete · all 12 roles claimed by components (no dangling enum values) · new components registered ·
**one part with two engines destroyed ⇒ both go offline** (old `GetComponent` only disabled the first; 40→20 reading pinned).

**Rollback**: revert 2 lines in `MarkPartDestroyed` to `LeakTankPart(part); DisableEnginePart(part);`;
delete role table and `Role` declarations (zero component behavior change — role only affects failure dispatch).

### 1.4 Step 3: Four Dumb Components (Supply Side of §5) ✅

| Component | Slot | Params |
|---|---|---|
| `ReactorComponentData` | `powerGen` / `heatProduction` | `powerGenWatts` / `heatProductionWatts` (**fill in pair**) |
| `RadiatorComponentData` | `heatDissipation` | `dissipationWatts` |
| `CargoComponentData` | `cargoCapacity` | `capacityKg` (**does not multiply efficiency**) |
| `WeaponMountComponentData` | `powerDraw` / `heatProduction` | `weaponDef` / `mountOffsetX/Y/Z` / `mountYawDegrees` / `ammoCapacity` / `powerDrawWatts` / `heatProductionWatts` |

All four **contribute zero mass** (structure part gives mass), have a Role, support `ApplyPreset`, and use the single `Write/Read` path
(**intentionally do not override `Clone`**: default `Clone` uses Write/Read, adding a field only edits one place, closing the
historical bug class "added to ExposeData, forgot Clone").
Also added `heatProductionWatts` (default 0, zero behavior change) to `EngineComponentData`, paired for thermal loop.

**Criteria**: the 4 components only write their own slots, mass always 0; at `condition=0.6`, everything except cargo capacity scales by efficiency.

### 1.5 Step 2: Catalog Presets (§4) ✅

**Change**:
- `PartComponentPreset` (`typeId` + `List<PartComponentPresetParam>{key,value}`) + `ApplyTo(part)`;
- `ShipPartDef.presets` (**generic** field, stop adding role-specific fields);
- All 8 components implement `ApplyPreset(key,value)` (numbers pinned to `InvariantCulture`, independent of player locale);
- `DesignPartAssembler` applies presets in **XML order** after "structural mass + category component";
- `1.7/Defs/ShipParts/ShipParts.xml` adds 4 debug catalog entries (reactor/radiator/cargo/weapon mount), all params via presets.

**Criteria** (`PartComponentPresetTests`, 6 tests):
preset assembly vs manual `AddComponent` ⇒ **all 17 `ShipStats` fields bit-identical** · every XML element binds to a field ·
every `typeId` registered · every param key claimed by component (typos go red, don't silently stay default) ·
reactor "power gen implies heat prod" · unknown key/bad number returns false.

**Rollback**: delete `PartComponentPreset.cs` and `ShipPartDef.presets`, remove preset loop from assembler,
delete 4 new catalog entries in XML ⇒ back to "manual components".

### 1.6 Evidence Chain (RS, evidence before code per red line 11)

XML shape for `ShipPartDef.presets` (`<li>` **without** `Class`) evidenced from both loaders separately:
- `Verse.DirectXmlToObject.ClassTypeOf<T>(XmlNode)`: no `Class` attribute ⇒ returns `typeof(T)`;
- `Verse.DirectXmlToObjectNew.ResolveTypeForNode(Type, XmlNode)`: same (returns `defaultType`).
⇒ List element type = field declared type, no `Class` needed, no need to register type into game assembly list.
Also: `ListFromXml<T>` runs `ValidateListNode` then `ObjectFromXml<T>` per `<li>` (errors Log.Error and skip).

### 1.7 Batch ②: Step 4 Power + Step 5 Thermal (Rules Layer) ✅

**Shape**: pure-function core + group-level state + **O(groups) per step / O(1) per group**; **never iterate components** in physics step (§0-1 red line).

- `PowerThermalCore` (`Components/`): `Step(in Inputs) → Outputs` pure function. Allocation priority fixed
  **Propulsion > Shield > Weapon > Sensor**; supply = generation + battery discharge (bounded by discharge limit and stored energy);
  surplus generation recharges up to charge limit; outputs 4 channel brownouts + total brownout + `overheat`.
  Default overheat formula `1 / (1 + max(0, heat−diss) / max(diss, 1e-3))`: not overheated **exactly 1.0**.
- `ShipStats` **+6 slots**: `powerDrawPropulsion/Shield/Weapon/Sensor` (4 channels, total `powerDraw` is their sum),
  `powerDischargeLimit`, `powerChargeLimit` (`powerStorage` changed to **capacity** basis).
- `BatteryComponentData` (new component + `PartRole.Battery`): supplies only 3 static quantities (**capacity/charge-discharge limits**);
  **current stored energy is group-level** `SpaceEntityGroup.StoredEnergyJ` (persisted). Reason: stored energy changes every step; per-part storage would require scanning components every step.
- Component wiring: engine `powerDrawWatts` (propulsion), sensor `powerDrawWatts` (sensor),
  weapon mount `powerDrawWatts` (weapon), battery (capacity/limits). All default 0 ⇒ **zero behavior change for old ships**.
- `SpaceEntityGroup`: `RecomputeDerived` caches Σ aggregates as 10 floats (`HasPowerOrHeat` flag);
  `UpdateAllMovements` calls `StepPowerThermal` once per step for flagged groups (main thread, before physics parallel region);
  new slots must be synced in `SpaceEntity.RecalculateShipStats` (added).
- Catalog: new `PF_ShipPart_Battery_Debug` (5 MJ / 200 kW charge/discharge).

**Criteria** (`PowerThermalCoreTests` 10 + `PowerThermalIntegrationTests` 7):
power conservation (supply 0–1000 W sweep, `used ≤ supply`) · priority (at 150 W supply: 100/50/0/0) ·
monotonicity (supply↑ brownout non-decreasing, demand↑ non-increasing) · battery discharge bounded by "limit ∧ stored/dt" ·
charge bounded by "surplus ∧ charge limit ∧ remaining capacity" · no input exactly 1/1 · same input bit-identical output ·
component→part→entity→group four-layer wiring.

**Readings** (`PowerThermalBench`, Debug baseline): typical powered ship **134 ns/group/step**; no-input fast path **51 ns/group/step**;
old ships take `HasPowerOrHeat=false` branch, paying only one bool check per group per step.

**Default rulings for this batch** (user 2026-10-22 "if you don't need me to test, return to mainline and keep going" ⇒ landed per design defaults, changeable):
1. **Period = every physics step** (Normal 2 s/step). Design doc wrote "per second", but rules finer than step make no sense; this is the "finest cadence".
2. **Activity scaling**: propulsion = `HasActiveBurn`; shield/weapon/sensor **always on** (shield system not landed; weapon mount has no "firing" toggle; passive arrays are always on) — activity coefficient inputs left ready for each subsystem's signal.
3. **Consumers not wired**: `Brownout/Overheat` are computed and readable, but **no system multiplies them yet** (reason see §2-1).

**Rollback**: remove `StepAllGroupsPowerThermal` line in `UpdateAllMovements` + delete `SpaceEntityGroup`'s
`StepPowerThermal/BuildPowerInputs/cached fields` + delete `PowerThermalCore.cs`/`BatteryComponentData.cs` +
6 `ShipStats` slots and two aggregation lines ⇒ back to data layer state (keeping components is harmless: they only write slots).

### 1.8 Batch ③: §11.1–11.2 Armor ✅

**Shape**: **only affects damage calculation** (no collision geometry, no hit check, no mass); read only on hit events ⇒ zero per-step cost.

- `ArmorMaterialDef` (new Def): `protectionPerMm`; 3 debug materials = rolled steel 1.0 / ceramic 1.8 / composite 2.6.
- `SpacePart.armorMaterial` (Def ref) + `armorThicknessMm`; `ArmorValue = thickness × protectionPerMm`.
- `ArmorMath` (pure function): `StructuralFactor = clamp(pen/(pen+armor), 0.05, 1)` (**no armor exactly 1**);
  `WearAmount = dmg × 0.3 / MaxHp` (**maintenance wear ignores armor**, else heavy armor never wears down).
- `SpacePart.ApplyProjectileDamage(damage, penetration)` = **sole combat-side entry point**: structure goes through armor, wear ignores armor;
  `ApplyDamage` stays pure-structure path (old call sites/debug instant-kill unchanged).
- All 3 hit entries wired: projectile (`proj.armorPenetration`, **field already existed, just unconsumed**), laser
  (`weapon.def.armorPenetration`), explosion (constant 10, basis undecided, see §2).
- Catalog: armor thickness/material on 6 debug parts (thruster 10mm steel · tank 12mm steel · reactor 15mm steel ·
  battery 4mm steel · radiator 4mm steel · cargo 8mm steel · weapon mount 25mm composite).
- **RS evidence** (how Def ref fields load): `DirectXmlToObjectNew.EmitIlToCreateAndPopulateComplexType`
  for `GenTypes.IsDef(type)` fields emits `RegisterObjectWantsCrossRef` (resolves by `InnerText` defName;
  empty text ⇒ null). So `<armorMaterial>PF_Armor_Steel</armorMaterial>` is valid.

**Criteria** (`ArmorTests`, 11 tests): no-armor factor **exactly 1** (old behavior bit-identical) · curve `20/(20+20)=0.5`,
`5/25=0.2`, pen 0 ⇒ floor 0.05 · pen↑ non-decreasing, armor↑ non-increasing · armor only reduces structural damage, wear identical both sides ·
overkill still destroys and zeroes `condition` · indestructible parts take neither HP nor wear · **armor does not alter mass/geometry** · catalog→part copy.

**Known gap**: explosion "warhead penetration" has no field ⇒ temporary constant `ExplosionArmorPenetration = 10` (logged §2-3);
armor **adding no mass** is user ruling (§11.1), "thicker = heavier" needs an explicit `armorMassKg` field, not done here.

**Rollback**: revert 3 hit entries to `ApplyDamage` + delete `ApplyProjectileDamage`/`ArmorMath`/`ArmorMaterialDef`
+ delete 2 `SpacePart` fields & Scribe + delete 2 `ShipPartDef` fields + delete `ArmorMaterials.xml` and catalog
`armorMaterial/armorThicknessMm` ⇒ damage reverts to old basis (`condition` still capped by structural damage, existing §11.3 behavior).

### 1.9 Batch ④: Propulsion Consumer — **Underpower ⇒ Reject Ignition** (user ruling 2026-10-26) ✅

**Ruling**: no "proportional thrust reduction" — **reject ignition**. Landed as 3 rules:

1. **All-or-nothing**: propulsion channel is either fully supplied or demands nothing this step (`PowerThermalCore.CanSupplyChannel`:
   generation + battery available ≥ demand). **No "half thrust"** — that would become "ignited but can't push", burning battery for nothing;
2. **Reject at ignition**: `SpaceEntityGroup.StartBurn` asks `CanSupplyPropulsionNow()` first (using last power snapshot +
   live group stored energy); insufficient ⇒ **return immediately without setting `HasActiveBurn`**, set `BurnIgnitionBlockedByPower`;
3. **Power loss mid-burn**: `StepPowerThermal` sets `PropulsionPowered=false` (and zeroes this step's propulsion demand),
   physics parallel region only writes `result.BurnStarvedNoPower` (doesn't touch group), **main thread uniformly calls `EndBurn()`** —
   same exit path as "propellant exhausted", no zombie burns.

**Data source**: `ShipPartDef.powerDrawWatts` (ignition power draw, default 0) → `EngineComponentData.powerDrawWatts`.
⚠ **Default 0 is intentional**: `LaunchService`'s default design uses debug thrusters without a reactor; giving old thrusters power draw
would make **all existing launches fail to ignite** ⇒ added separate catalog item `PF_ShipPart_Thruster_Electric_Debug` (100 kW,
one debug reactor 120 kW just covers it) as acceptance part for this mechanism; old thrusters stay 0.

**Criteria** (`PropulsionPowerGateTests`, 11 tests): `CanSupplyChannel` 4 tiers (gen/discharge limit/stored/dt=0) ·
no propulsion demand always ignites (**zero behavior change**) · underpower `StartBurn` rejected (`HasActiveBurn=false` + readout bit) ·
sufficient power ignites normally · battery bridges gap (bounded by "discharge limit ∧ stored/dt") · power loss mid-burn ⇒ `PropulsionPowered=false`,
`BrownoutPropulsion` stays 1 (demand retracted), `PowerDemandW=0` · catalog `powerDrawWatts` → engine component → `ShipStats`.

⚠ **One semantic update to existing test** (not softening): `PowerThermalIntegrationTests.GroupStep_StoresBrownoutAndDrainsBattery`
used **propulsion** channel to demonstrate "proportional allocation + discharge"; after ruling, propulsion is no longer proportional ⇒ switched to **weapon** channel to demonstrate same reading
(propulsion all-or-nothing is separately pinned by `PropulsionPowerGateTests`).

**Rollback**: remove power gate in `StartBurn` + `effective` rewrite in `StepPowerThermal` + `burnRunning` gate & `BurnStarvedNoPower` branch in `ComputeGroupPhysics` + 3 readout bits + `CanSupplyChannel` + `ShipPartDef.powerDrawWatts`
& new catalog thruster ⇒ back to "power computed but unused" (damage/armor/dual health bars unaffected).

### 1.10 Batch ⑤: Control Core (user 2026-10-26: 1 of the 4 rocket essentials, KSP command-pod semantics) ✅

**Semantics (v1, deliberately minimal)**:
1. **Only required if installed**: ships that never had a control core (EVA/missiles/drones/debug ships) are completely unaffected — zero change to old content;
2. **Sticky once installed**: `RequiresControlCore` persists on entity; losing core ⇒ **permanently uncontrollable**, does not revive if wreckage is removed;
3. **Uncontrollable = cannot ignite/helm**: `StartBurn` rejects (sets `BurnIgnitionBlockedNoControl`); helm closes directly;
   PFView `CanOperateGroup` also rejects (reuses generic non-operable text, no new translation keys).

**Landing**: `ControlCoreComponentData` (fieldless marker component, `PartRole.Control`) · role table row →
`SpaceEntity.HandleControlCoreLost()` (loses control + runs critical-part disable) · `SpaceEntity.SyncControlCorePresence()`
recomputes on `OnPartsChanged`/`SetParts`/load · group-level `RequiresControlCore/HasIntactControlCore/IsControllableNow()`
(OR'd across entities in `RecomputeDerived`) · catalog `PF_ShipPart_ControlCore_Debug` (`category=control`) ·
assembler `control` branch.

**Criteria** (`ControlCoreTests`, 9 tests): registration/role · installed core operable · without core exempt · destroyed core permanently uncontrollable & removing wreck doesn't revive ·
runtime core install takes effect · group-level ignition across with/without/lost tiers · catalog→component→entity.

**Not done**: crewed vs uncrewed distinction & power draw (KSP probe cores need EC) — wait for crew system before setting `powerDrawWatts`;
"control core must be in design" currently **relies only on catalog/designer discipline**, no hard assembly check (can add next).

**Rollback**: delete component/role row/catalog row/assembler branch + 3 fields & 2 methods on `SpaceEntity` + 3 fields & ignition gate on group +
helm/PFView gates ⇒ back to no control-authority concept (other systems unaffected).

### 1.11 Batch ⑥: Part → Propulsion Synthesis (`PartPropulsionBuilder`; prerequisite for payload bay) ✅

**User ruling 2026-10-26**: "a missile/satellite is just one part stacked with control core + propellant tank + engine"; "initialize once when Group spawns".

- New class `Base/Core/PartPropulsionBuilder.cs`: synthesizes `PropulsionData` from parts' `Engine/Tank` components
  (effective ve = `Σ(ve·ṁ)/Σṁ`, grouped by `(propellant, RCS)`); **only fills empty** (doesn't overwrite existing explicit propulsion) · **mapless only** (with-map ships live on map side) ·
  **once at spawn + rebuild on change**.
- Hooks: `SpaceGameComp.RegisterGroup` initial (only `!HasPropulsionData`); `SpaceEntity.InvalidateStats`
  rebuilds when `PropulsionFromParts` is true (destruction/add-remove/tank swap automatically follow; explicit-propulsion entities pay only one bool check).
- `SpaceEntity.PropulsionFromParts` persisted; `PostLoadInit`'s `InvalidateStats` auto-rebuilds on load.
- 6 criteria (`PartPropulsionBuilderTests`): single-part engine+tank yields propulsion · mixed engines weighted ve · explicit propulsion not overwritten ·
  tank capacity change rebuilds · destroyed engine goes offline · tank-only yields no network. Full game **863/863**.
- Not done: post-burn sync between tank mirror mass and `PropulsionData.mass` is handled by existing `SyncCombinedTankFuel`, this class only rebuilds on structural change; RCS tank goes to main network (RCS-only tank not done).

**Rollback**: delete `PartPropulsionBuilder.cs` + `SpaceEntity.PropulsionFromParts` & two hooks +
synthesis loop in `RegisterGroup` + Scribe line ⇒ back to "propulsion hand-written only at spawn sites".

### 1.12 Batch ⑧: Payload Bay Deploy + Debug Entry (deliverable `241844BD…`, 2,268,160 B) ✅

- `SpaceGameComp.TryDeployPayload(parent, bayPart, out reason)`: fetch design from registry → `BuildParts(includeCabin:false)`
  → new group (**field-by-field copy of parent position/velocity/attitude/angular velocity** + `CelestialBodyId`) → `RegisterGroup` →
  `RegisterEntity` (also triggers part→propulsion synthesis) → parent `RemovePart(bay)`; failure only returns reason, mutates nothing.
- `SpaceGameComp.RegisterEntity` adds part→propulsion synthesis hook (payload does "group registered first, entity later", hooking only `RegisterGroup` would miss it).
- Debug entry: `DebugTabMenu_PFL` →「07 场景 · 多part」→ **载荷舱·释放**: select a ship with `payload-bay`,
  first click auto-registers a debug payload (control core+tank+plain thruster, avoiding electric thruster's underpower gate) and binds `payloadDesignId`.
- Criteria: data layer 2 tests (`PayloadBayDataTests`) green; **deploy itself cannot run headless** (needs `SpaceGameComp`/Game) ⇒
  **pending in-game verification**: new group pos/vel bit-identical to parent, parent loses 1 part, bay disappears, new group can ignite.
- Rollback: delete `TryDeployPayload` + `RegisterEntity` hook + debug entry (data layer harmless to keep).

### 1.13 Quick Reference for Subsequent Batches (⑦–⑬) on 2026-10-26/27

| Batch | Content | Key Readings / Criteria |
|---|---|---|
| ⑦ | Payload bay data layer: `PayloadBayComponentData` (`payloadDesignId`, Role=Payload) + `SpaceGameComp` payload registry (deep-copy persisted) + assembler `includeCabin:false` + catalog item | `PayloadBayDataTests` 2 tests |
| ⑧ | `TryDeployPayload`: registry → assemble (no cabin box) → new group field-by-field copy of parent state → `RegisterGroup` → parent `RemovePart`; `RegisterEntity` adds part→propulsion synthesis hook | In-game nested batch run |
| ⑨ | Nested payload batch run + auto-ignition: payload design itself contains a payload bay, deploys 2 stages in a row | **13/13 PASS** (child/grandchild state bit-identical, both stages can ignite) |
| ⑩ | Engine heat source (ruling A): `ShipPartDef.heatProductionWatts` → same `EngineComponentData`; debug thruster 30 kW | `EngineHeatCatalogTests` 2 tests |
| ⑪ | RCS tank tags (`rcsSupply`/`rcsEfficiency`) + reaction wheel: `WheelDesaturationCore` (pure function) · `SpaceEntity.wheelMomentum/wheelCapacity` · `GetEngineTorqueAboutCom` · main-thread `StepAllGroupsWheel` (O(1) fuel deduction) | core 7 · state 2 · torque 4; in-game **17/17 PASS** (symmetric |τ|=0, offset L=500606 burned 0.589 kg, empty RCS clamped at capacity) |
| ⑫ | Kerbin magic wheel toggle (`kerbinMagicWheel`, default off): only cuts engine torque from wheel input, rest unchanged | Visible in settings page, persisted |
| ⑬ | Staging: `stageId` (0=upper stage, tagged per design line, not inherited) + `StagePartition` (pure function) + `TrySeparateStage` (jettison max stage, parent keeps 0..max−1, new group mapless, state field-by-field copy) | `StagePartitionTests` 3 tests + batch run **13/13 PASS** (two consecutive drops, new group auto-synthesizes propulsion, mothership still ignites, single-stage rejected) |

**Two pitfalls hit (written down to prevent recurrence)**
1. Batch-run fixture mass must be **symmetric about COM**, otherwise "symmetric engines" still produce torque (offset tank caused FAIL);
2. Batch-run fixture propellant name must be a **real `PropellantDef`** (`PF_Propellant_Chemical` etc.); writing `"P"` is silently skipped by `PartPropulsionBuilder` (unknown propellant doesn't synthesize).

**Known simplifications / not done (see §2)**: on stage drop, wheel angular momentum stays on parent (not split by inertia) · with-map ships' propulsion lives on map side, not rebuilt after stage drop ·
payload propellant = B self-loaded initial (ruling logged, code not done) · payload registry append-only.

---

## §2 Not Done / Open Ledger (Entry for Next Batch)

| # | Item | Status | Entry |
|---|---|---|---|
| 0a | **Control core** (1 of 4 rocket essentials) | ✅ Done | See §1.10; crewed/uncrewed & power draw not done |
| 0b | **Payload bay** (1 of 4 rocket essentials) | ⬜ Ruled, pending work | User ruling 2026-10-26: **A registry + mapless payload**; and "missile/sat = one part stacked with control+tank+engine" ⇒ **do part→propulsion synthesis first** (engine gap 2), order see §3.1 |
| 0c | Engine: per-part thrust line of action | Not done | `GetEngineThrustTorque` computed unused (read only by acceptance bench); physics stays ship-level aggregate thrust |
| 0d | Engine: runtime add/remove doesn't change thrust | Not done | Thrust comes from design-time propulsion network; `AddPart` on an engine only changes main axis/heat/power, no Δv |
| 1 | **Power/thermal consumer wiring** | **Propulsion ✅ / rest unwired** | Propulsion: **underpower ⇒ reject ignition** (user ruling 2026-10-26, see §1.9). Still unwired: sensor effective range (`DetectTech`), weapon (bridge layer), shield (no component yet). `Overheat` also has no consumer |
| 2 | Catalog source for `EngineComponentData.heatProductionWatts` | **Gap** | Engine params use dedicated `ShipPartDef` fields, not presets; adding a preset would create a **second engine**. `powerDrawWatts` added as dedicated field on same route; heat prod pending same |
| 3 | **§11.1/11.2 Armor** | ✅ Done | `ArmorMaterialDef` + `SpacePart.armorMaterial/armorThicknessMm` + `ArmorMath` + `ApplyProjectileDamage`; all 3 hit entries wired (projectiles eat `proj.armorPenetration`) |
| 3b | Explosion "warhead penetration" | **Placeholder** | No field ⇒ constant `ExplosionArmorPenetration = 10`; future: compute from charge/range |
| 3c | Armor mass ("thicker = heavier") | Not done | User ruled armor doesn't derive mass (§11.1); weight needs explicit `armorMassKg` field |
| 4 | Step 6: hot-field sinking bench (§2-B) | Not done | Threshold **ns/part < 25**; currently 42, ≈41.4 after cut A |
| 5 | Weapon part end-to-end (§6) | Unwired | Data ready; firing must still go through `CompMapDesignator → CompMapTurret`, forbid building a 2nd system in part layer |
| 6 | `ammoCapacity` consumer | Undecided | Design doc §10 open item (`WeaponDef` ammo vs `CompMapTurret` basis) |
| 7 | Battery **per-part energy storage** | Simplified | Currently stored only at group level (`StoredEnergyJ`); destroying a part doesn't take its charge. Design together with "leak/fire/compartments" |
| 8 | Shield component | Not done | `powerDrawShield` channel reserved; no component/mechanism yet |
| 9 | Multi-component-per-part consumers | Known limit | `FuelPlan` / `GetTankCapacitySum` / `Inertia` / engine torque still call `GetComponent<T>()` (first only) ⇒ 2 tanks on 1 part only sees first (user asked 2026-10-22, queued) |
| 10 | **`cachedJamStrength` accumulates every recompute** (**newly spotted old bug**) | Unfixed | `cachedJamStrength += …` in `SpaceEntityGroup.RecomputeDerived` **never zeroes before recomputing** (only `+=`, zero `= 0` repo-wide) ⇒ every derived invalidation (part change/ignition/power-on) adds Σjamming again. Evidence: `grep cachedJamStrength` only 4 hits (decl/return/two `+=`). Fix = add `cachedJamStrength = 0f;` at top of recompute + test "unchanged after two invalidations"; **EW balance change, not changed unilaterally** |
| 11 | Catalog numbers | All debug placeholders | Armor 1.0/1.8/2.6, thickness 4–25mm, electric thruster 100 kW all placeholders; calibrate via bench/gameplay |
| 12 | Mutation entries M35–M42 | Not added | Suggested: ① destroy doesn't zero condition; ② unworn efficiency ≠ 1.0; ③ missing role table row doesn't throw; ④ bad preset param silently passes; ⑤ allocation breaks priority; ⑥ overheat factor non-monotonic; ⑦ **armor doesn't affect structural damage**; ⑧ **underpower still ignites** (`StartBurn` skips `CanSupplyPropulsionNow`) |

⚠ None of the 4 batches **ran mutation** (full run ~10 min, per "run once before closing/committing" rule); add entries and run before wrap-up.

---

## §3 Next Batch: **Payload Bay** (last of the 4 rocket essentials) + Remaining Power/Thermal Consumers

### 3.1 Payload Bay (user ruling 2026-10-26: **A registry** + **mapless payload**)

**Three user rulings**:
1. **No ship-class distinction**: missile/satellite is just "one part stacked with control core + propellant tank + engine", same component model as rockets;
2. Payload content uses **A registry** (id → `RocketDesignSpec` deep copy in `SpaceGameComp`, payload bay stores id);
3. Payload **carries no Map** (no interior).

**This ruling promoted "engine gap 2" to prerequisite**: if a single-part missile only attaches `EngineComponentData` to its part,
**thrust won't appear by itself** — existing thrust comes from design-time propulsion networks (`PartPropulsionResolver` only runs in launch assembly chain).
So before payload bay we must have **`PartPropulsionBuilder`: synthesize `PropulsionData`/map virtual propulsion from Engine/Tank components on a set of parts** (also ENGINE-2 gap). Recommended order:
① part→propulsion synthesis (shared by missile/sat/payload) → ② `PayloadRegistry` (id → design deep copy + persist) →
③ `PayloadBayComponentData` (Role=Payload, stores id) → ④ `TryDeployPayload` (assemble → new group field-by-field copy of parent orbit state → `RegisterGroup` → parent `RemovePart`, clean separation not destruction cleanup) → ⑤ debug entry + criteria.

**Deploy flow (decided)**: `DesignPartAssembler` needs `includeCabin:false` branch (payload has no cabin box, stacks along Y from 0);
new group = `AllocGroupId` + `CurrentOrbit` field-by-field copy (pos/vel/attitude/angVel) + inherit `CelestialBodyId` +
`RegisterGroup`; parent `RemovePart(payload bay)`. **Payload propellant = B self-loaded initial** (user ruling 2026-10-26:
not split from parent; defaults to full tank, overridable by design).

### 3.2 Remaining Power/Thermal Consumers

**Power/thermal shape decided** (§1.7), propulsion already wired as "underpower rejects ignition" (§1.9). Remaining:
1. **Sensor**: `DetectTech`'s `sensitivityMeters` multiplied by `BrownoutSensor` (`RecomputeDerived` is an event cache,
   per-step changing reading would force recompute ⇒ apply factor at **read site**, not in cache);
2. **Weapon**: bridge layer (`CompMapTurret`) reads `BrownoutWeapon` for fire rate/damage factor (wait for §6 end-to-end);
3. **`Overheat`**: no consumer yet; effect undecided (lower fire rate? lower thrust? or damage only?) — **needs ruling**;
4. Shield: no component yet.

**Still awaiting user ruling**: target of `Overheat`, values of the 3 armor materials, catalog source of engine heat prod (§2-2).

---

## §4 Incident & Fix: obj Directory Unwritable (2026-10-22 00:47)

**Symptom**: `dotnet build` failed with `MSB3491 Could not write lines to file obj\Debug\… Access to the path … is denied`;
simultaneously `dotnet test` hung, leaving 31 idle MSBuild node processes (killed).

**Diagnosis** (`diagnose-windows-sandbox-acl`): 3 directories — `Source\PioneerFramework\obj\Debug` / `obj` /
`Source\PioneerFramework` — **missing WRITE_OWNER** (`owner` is current user, `WRITE_DAC` present,
`WRITE_OWNER` missing). Everyone's `DeleteSubdirectoriesAndFiles` deny is **expected**, not the culprit.

**Fix**: granted current user FullControl allow on those 3 directories (preserving deny/owner/SACL), re-verified `writeOwner=true` on each.
Report and rollback artifacts: `_acl-repair-20261022/` (in `.gitignore`; **do not delete**, rollback commands inside).
After fix, original command passed immediately (Debug build 3.4 s).

**Lesson**: when hitting "access denied inside workspace", run the same diagnostic command first; **do not** work around via changing output dir/disabling parallel —
workarounds slow every build and drift symptoms.

---

## §5 File List

**Added**
- `Source/PioneerFramework/Components/PartRole.cs` · `PartRoleTable.cs`
- `Source/PioneerFramework/Components/ReactorComponentData.cs` · `RadiatorComponentData.cs` ·
  `CargoComponentData.cs` · `WeaponMountComponentData.cs`
- `Source/PioneerFramework/Base/Core/PartComponentPreset.cs`
- `Source/PioneerFramework.Tests/PartConditionTests.cs` · `PartRoleTableTests.cs` ·
  `PartComponentPresetTests.cs` · `PartHotAccessBench.cs`

**Modified**
- `Base/Core/SpacePart.cs` (condition / efficiency / ApplyWear / pass efficiency to aggregate)
- `Base/Core/SpaceEntity.cs` (`PartsList` / role dispatch / zero condition / two handlers take component instance)
- `Base/Core/ShipPartDef.cs` (`presets`)
- `Base/Core/PioneerFrameworkLiteMod.cs` (startup self-check)
- `Components/PartComponentData.cs` (`Role` / `AccumulateStats(eff)` / `ApplyPreset` / parsing helpers)
- `Components/{Engine,Tank,Sensor,Jammer,Intake,HullMass,Room,PartInertia}*.cs` (Role / signature / efficiency / presets)
- `Components/ComponentRegistry.cs` (`RegisterBuiltIns` / `ValidateRoles`)
- `Combat/CombatManager.cs` (3 span sites)
- `GroundAssembly/DesignPartAssembler.cs` (preset wiring)
- `1.7/Defs/ShipParts/ShipParts.xml` (4 debug catalog entries)
- `1.7/Assemblies/PioneerFrameworkLite.dll` (`E882D07F…`)
- `.gitignore` (`_acl-repair-*/`)

**Batch ② Added**
- `Source/PioneerFramework/Components/PowerThermalCore.cs` (pure-function core)
- `Source/PioneerFramework/Components/BatteryComponentData.cs`
- `Source/PioneerFramework.Tests/PowerThermalCoreTests.cs` · `PowerThermalIntegrationTests.cs` · `PowerThermalBench.cs`

**Batch ② Modified**
- `Components/ShipStats.cs` (4 channels + charge/discharge limits 6 slots; `powerDraw` changed to channel sum)
- `Components/PartRole.cs` · `PartRoleTable.cs` (`Battery` role + resolution row)
- `Components/ComponentRegistry.cs` (built-in registration adds battery)
- `Components/EngineComponentData.cs` (`powerDrawWatts`)
- `Components/SensorArrayComponentData.cs` (`powerDrawWatts`)
- `Components/WeaponMountComponentData.cs` (power draw uses weapon channel)
- `Base/Core/SpacePart.cs` (total power draw = sum of 4 channels)
- `Base/Core/SpaceEntity.cs` (6-slot aggregation)
- `Base/Core/SpaceEntityGroup.cs` (power/thermal snapshot cache + `StoredEnergyJ` + `StepPowerThermal` + persist)
- `Base/Game/SpaceGameComp.cs` (per-step `StepAllGroupsPowerThermal`)
- `1.7/Defs/ShipParts/ShipParts.xml` (`PF_ShipPart_Battery_Debug`)
- `1.7/Assemblies/PioneerFrameworkLite.dll` (`CC89D724…`)

**Batch ③ Added**
- `Source/PioneerFramework/Base/Core/ArmorMaterialDef.cs`
- `Source/PioneerFramework/Base/Core/ArmorMath.cs`
- `Source/PioneerFramework.Tests/ArmorTests.cs`
- `1.7/Defs/Armor/ArmorMaterials.xml` (rolled steel / ceramic / composite)

**Batch ③ Modified**
- `Base/Core/SpacePart.cs` (`armorMaterial` / `armorThicknessMm` / `ArmorValue` / `ApplyProjectileDamage` / Scribe)
- `Base/Core/ShipPartDef.cs` (`armorMaterial` / `armorThicknessMm`)
- `GroundAssembly/DesignPartAssembler.cs` (copy armor from catalog to part)
- `Combat/CombatManager.cs` (3 hit entries switched to `ApplyProjectileDamage` + `ExplosionArmorPenetration` constant)
- `1.7/Defs/ShipParts/ShipParts.xml` (armor added to 7 debug catalog entries)
- `1.7/Assemblies/PioneerFrameworkLite.dll` (`598E0A94…`)

**Batch ④ Added**
- `Source/PioneerFramework.Tests/PropulsionPowerGateTests.cs`

**Batch ④ Modified**
- `Components/PowerThermalCore.cs` (`CanSupplyChannel`: all-or-nothing supply check)
- `Base/Core/SpaceEntityGroup.cs` (`lastPowerInputs` / `PropulsionPowered` / `BurnIgnitionBlockedByPower` /
  `BurnEndedByPower` / `CanSupplyPropulsionNow` / `StartBurn` power gate / `StepPowerThermal` retracts propulsion demand)
- `Base/Game/SpaceGameComp.cs` (`BurnStarvedNoPower` + physics burn gate + main-thread `EndBurn`)
- `Base/Core/ShipPartDef.cs` (`powerDrawWatts`)
- `GroundAssembly/DesignPartAssembler.cs` (copy ignition power draw to engine component)
- `1.7/Defs/ShipParts/ShipParts.xml` (`PF_ShipPart_Thruster_Electric_Debug`, 100 kW)
- `Tests/PowerThermalIntegrationTests.cs` (proportional allocation reading switched to weapon channel — propulsion is now all-or-nothing)
- `1.7/Assemblies/PioneerFrameworkLite.dll` (`63DCA27D…`)

**Batch ⑤ Added**
- `Source/PioneerFramework/Components/ControlCoreComponentData.cs`
- `Source/PioneerFramework.Tests/ControlCoreTests.cs`

**Batch ⑤ Modified**
- `Components/PartRole.cs` (`Control`) · `PartRoleTable.cs` (Control → `HandleControlCoreLost`) ·
  `ComponentRegistry.cs` (built-in registration)
- `Base/Core/SpaceEntity.cs` (3 control core fields + `SyncControlCorePresence` + `HandleControlCoreLost` + persist)
- `Base/Core/SpaceEntityGroup.cs` (group-level control + `IsControllableNow` + `StartBurn` control gate)
- `Base/Game/SpaceGameComp.cs` (helm gate) · `PFView/MainTabWindow_PFView.Context.cs` (operate gate)
- `GroundAssembly/DesignPartAssembler.cs` (`control` category branch)
- `1.7/Defs/ShipParts/ShipParts.xml` (`PF_ShipPart_ControlCore_Debug`)
- `1.7/Assemblies/PioneerFrameworkLite.dll` (`F227D07F…`)
