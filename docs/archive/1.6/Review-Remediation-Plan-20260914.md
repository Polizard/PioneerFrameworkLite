> [English Translation](#english-translation)

# 审查修复计划 2026-09-14

> 来源：《Code-Review-20260912-38a5b59.md》（21 WARN / 33 NOTE，覆盖 `ae1d4b7..38a5b59`）
> 基线：提交 `38a5b59`，工作区无代码改动。审查报告的行号已逐条核对，在本提交上**零漂移**。
> 方法：4 域并行事实核验（导弹 / 星座 / 战斗 / 性能-Debug-发射），逐条读码取证 + 二进制级交叉验证。
> 本文件是**改动清单**，不含代码。所有"证据"栏的行号均已实测。

---

## 📍 阶段快照（2026-09-14 收尾时更新）

**批次 A 已全部完成并通过游戏内验收。** 一键验收：**总判定 PASS**（硬指标全 0、覆盖度 **8/8**、值判据全过、探针不一致 0）；纯测试 **88/88**、主工程 0 错误、警告 565 = 与改动前基线一致。

| 批 | 项 | 状态 | 游戏内验证读数 |
| --- | --- | --- | --- |
| A | A0 引力场去"环绕天体"参量 | ✅ | ㉑ 月球域差分/局部引力 = **0.2890%**（理论切向 0.285%；三档可分辨：0=旧行为 / 0.1–0.6%=潮汐 / ~7%=全量和）｜根域影子 334 次 **不一致 0** |
| A | A1 制导参数单一来源 | ✅ | 电池 34/34（含 `GuidanceParams` 与单一来源**逐字段一致**、死区 == 发射制导约定 == 0.5） |
| A | A2 弹头段传播 + **修 baseTick 真 bug** | ✅ | ㉒ 建段 \|a\| = **μ/r² 的 1.00×**、方向余弦 1.000｜㉔ 漏靶自由飞行 **实际偏移/½\|a\|t² = 1.00×**（20.0m/20.0m） |
| A | A5a id 持久单调计数器 + 删三副本 | ✅ | ㉓ **id 复用 = 0 次**（修前 1–21 次/轮） |
| A | A5b 实体注册表泄漏 | ✅ | ㉕ **泄漏 = 0**（本轮 6 次导弹离群为触发源，修前即 6 个僵尸实体） |
| A | A3 UI 间距 / A4 齐射上限 / A6 坐标约定 | ✅ | A3：n=8 显示 2000m（旧 1429m，且那是被废弃的旧几何数字）｜无需回归（不改玩法行为） |
| — | 4/8「无 Map 碰撞」 | ✅ **首次通过** | 此前长期卡住；阶段间清场（销毁上阶段残留组）后通过 |

**新增的验收基建（本次一并交付）**：
- `GravityFieldSelfTest`——**33 项即时断言**（数据路径 16 / 场数学 8 / 轨道保持 3 / A1 参数 6），纯 API 只读、不造景；
- 一键验收扩到 **8 阶段**（新增 6/8 月球系引力场、7/8 弹头建段、8/8 漏靶弹头）+ 新场景 `SpawnMissedWarheadTest`；
- **自检进度窗口** `Window_PFLSelfTest`（总进度条 / 逐阶段状态与判据 / 引力读数 / 失败清单 / 直接启停）+ **测试项勾选**（含"只跑引力相关"预设）；结论分三档：**硬指标 / 值判据 / 覆盖度**；
- 探针新增 **㉑–㉕**：根域影子、子天体域差分、弹头引力、自由飞行弯曲、id 复用、注册表一致性。

**本轮迭代的元教训（值得沿用到后续批次）**：被判错的**几乎全是验证代码而非生产代码**——① 月球差分口径写成"场 − 中心天体单独在场"（实为全量，误报 6.86%）② A1 容差 1e-9 对 float 路径过敏 ③ 全局段频率判据在"1 段/1 步"首步必误报 ④ 8/8 判据 2 秒就满足导致弯曲断言从未跑过 ⑤ 曾口头声称"已恢复全局计数"但实际漏做编辑。而唯一的**生产代码真 bug**（段 `baseTick` 取错 → 每段丢一步运动，Normal 档 33%）**正是定量探针 ㉔ 抓出来的**。两条纪律：**判定逻辑只允许一份实现**；**统计型判据必须有最小样本门槛**。

**批次 B 也已完成（2026-09-14）**：B1 拦截引爆移出 foreach（零分配，行为等价）、B2 Harmony 补丁包 try/catch、B3 缺 Def 改报错（爆炸仍继续但不再静默）、B4 导弹控制窗口每帧缓存 `cm`。纯测试 89/89、主工程 0 错误、警告 564（比基线少 1）。A3/A4 亦已确认未扰动行为（游戏内 PASS 8/8）。

**批次 C 也已完成（2026-09-14）**：C1 负测试（**改用燃料硬约束**——审查建议的"包线外必 miss"按原样写不出来，实测那条判据只是保守跳过过滤器，见下）、C2 `closingDemand` 对抗性对照（关掉转向项后需求应更高，证明转向项承重）、C3 退化几何（`pos==aimPoint` 不产生 NaN、`targetRadius=0`、贴面后远离的历史保持）**并顺带修掉 `minSurfaceDist` 哨兵 NOTE**、C4 星座（Remove→Add 往返、大 N=100 索引、`radius=0` 退化）。纯测试 **95/95**。
**C1 的实测更正（值得记）**：审查建议"断言 `l > 0.8·(r/c)·lateralAccel` 的组合必 miss/abort"——**不可实现**。实测 `r=1500 c=100 l=1600` 被该判据判为包线外却真实命中（minSD=−57）：目标静止时导弹减速修横差会把 tGo 拉长，故那条判据只是可达测试里的**保守跳过过滤器**，不是可达性上界。负测试必须建立在**物理硬约束**（燃料/能量）上。

**批次 D 也已完成（2026-09-14）**：
- **D2（最高价值）**：`PioneerFramework.csproj` 的 `OutputPath` **按配置分离**——Release → `1.6/Assemblies/`、Debug → 项目内 `bin/`。以前两配置共用同一路径，**任何 Debug 构建（含 `dotnet test`）都会覆盖已提交的 Release DLL**；只能靠"脚本把重建步骤放最后"+ 三处文档警告来兜（本次实测：一次普通 Debug 构建就把已提交 DLL 的哈希改掉了）。现在**结构上不可能**发生：Debug 构建前后已提交 DLL 逐字节相同（实测哈希不变）。三处陈旧警告（`test-all.ps1` WHY 块、`CONTRIBUTING.md`、`性能优化待办`）已改写，并给出"游戏内跑 Debug 版"的显式 opt-in 命令。
- **D3**：CI 原先把 `verify-deterministic.ps1` / `check-committed-dll.ps1` 的**逻辑内联重写了一遍**（两份并行实现，会漂移：CI 没有警告计数与 `-WarningDiff`）。改为 CI 直接 `pwsh -File tools/...` 调同一套脚本 ✅ 本地以 CI 式调用验证两者退出码 0 且哈希一致。
- **D4**：`test-all.ps1` 的两处温和假绿改掉——新增 **WARN 三态**（无法校验的步骤不再记 PASS，汇总单列 `N unchecked`，退出码不受影响）；警告计数取不到时返回 **-1** 而非静默 0。顺带：该脚本顶部明确要求 **ASCII-only**（PS 5.1 按 ANSI 读无 BOM 文件），我一度写入中文文案，已全部改回英文并复查非 ASCII 行数为 0。
- **D5（结论：不改，写清理由）**：`Base/Debug/`（16 文件）刻意**不加** `#if DEBUG`——验收工具必须在**发布 DLL** 里可用（游戏内回归就是跑发布 DLL 的 dev-mode 菜单），且全部是运行时门控（`Enabled` 默认 false / dev-mode 菜单）。这条边界要守的是另一侧：**玩家可达的正式 UI 不放此目录**。
- **D1**：`Window_MissileControl` / `Window_Steering` 从 `Base/Debug/` 迁至 `Base/Buildings/`（与开它们的 Comp 同目录，同惯例：`Window_VolleyCountSlider` 就在 `CompMissileLauncher.cs` 内），文件头写明原因——它们是**玩家可达**的正式 UI（可建造建筑 Gizmo，非 dev-only），放在 Debug 目录会让人低估其开销与回归面。
- **验收**：`tools/test-all.ps1` **ALL GREEN 8/8、0 unchecked**（纯测试 95/95、集成 80/80、确定性构建一致、已提交 DLL 与 Release 构建哈希一致）。

**批次 E 也已完成（2026-09-14）**：
- **E1/E3 换了个修法**：原始条目是"把文档里的'24 例'改成 22 例"、"把 AVM 注释里的'33 用例'改成实际数"。但这两个数字**已经各漂过两轮**（星座 24→22→25；导弹 33→16→20）——**记数必然漂**。所以改成**不再记数**（文档与注释只描述覆盖内容，数字交给测试输出），从根上消掉这类漂移。这与"单一来源"同一条原则。
- E5：`DebugShipSpawner` 那句"旧建筑 `PF_ShipDeployer` 保留一个 Gizmo 作兼容入口"与代码/XML 均不符（该 Def 已无 Comp、无 Gizmo）→ 更正。
- E6：验收器阶段表与 `Spawn*` 调用逐条核对一致（8 阶段 v2 已随批次 A 重写）。
- E7：`OnPhysicsStepCompleted` 注释里"组件 tick 顺序 = AVM → SpaceGameComp → CombatManager"与类型全名字母序不符（C 在 S 前）→ 改为陈述事实（不依赖顺序、由 SpaceGameComp 显式驱动），并注明旧说法为何错。
- E8：`MissileFlightSim` 里 `target + DVector3.zero * dt` 恒零死代码 → 清理。
- E11：两处调试场景用 `DateTime.Now.Millisecond` 造初始相位（DebugShipSpawner + BoardingTestScenarios）→ 改用 physicsTick 推导，**同一场景几何可复现**（否则"这次没覆盖/超时"无法与上次对照）。
- E12：`CombatManager` 里 `if (missileMgr != null && pairHasMissile)` 的闭合括号缩进错位（20 空格，应 16）→ 修正。
- **E2/E4 已由批次 A 顺带解决**（"1..32" 文案、TODO 里 `ComputeProjectileGravity` 的错误记录）。
- **E9（孤儿 WeaponDef）已执行（2026-09-14，用户裁定：删）**：`1.6/Defs/Combat/WeaponDefs.xml` 删除 `PF_Weapon_Cannon`（唯一声明 `affectedByGravity=true` 的武器，却是孤儿——建筑 `PF_Building_Turret_Cannon` 实际指向 `PF_Weapon_ProjectileCannon`）与 `PF_Weapon_Default`（零引用；其"部件未指定武器时的默认武器"描述也已无对应代码）。删前逐一确认：全库（含 .cs/.xml/.ps1/.py 与测试工程）除自身 defName 外零引用，且代码里没有指向它的兜底字符串。武器 Def 8 → 6，`validate_config.py` 通过（78 defs）。
- **E10（`MissileFlightSim` 可见性）不改**：实际隔离并未被打破（生产程序集对本项目无 `ProjectReference`、生产代码 0 处引用），改 `internal` + `InternalsVisibleTo` 只有形式价值。
- **E13/E14 是对审查文档自身的更正**（Gooding 常量在 L32、第二环在 L414-447；CelestialBodyManager 同批还有正交基缓存搬迁）→ 已记录在本计划，**不改历史文档**（审查原文是当时的快照，改它等于篡改记录）。

**计划剩余**：批次 F（登记不做）。另有两条已登记缺口：A0-7 轨道保持实现路径无独立游戏内断言；单弹段节奏只有探针"未报警"作证。

**批次外追加：性能挂账第 24/25 条已落地（2026-09-14）**——这两条来自《Performance-Optimization-Todo-20260909.md》的"追加登记"，不在本次审查的 A–F 批次里，用户在本轮收尾时点掉：
- **第 24 条（局部系天体位置/速度无缓存）**：`GetBodyLocalPosition/Velocity` 加 `(bodyId,tick)` 缓存（与第 8 条的世界系缓存同型），并在 `EnsureInitialized()` 里随读档一并作废。顺手把世界系递归里内联的**同一份相位算式**并进 `...Core`（副本 4 → 1）。新探针 **㉔**：命中/未命中 + 命中时用无缓存算式复算的影子比对（容差 0）。
- **第 25 条（缺每物理步墙钟）**：新探针 **㉖** —— 整步（`UpdateAllMovements`）平均/最慢 µs/步，并单列"群组引力场"段（`CollectSystemSources + FieldAccelJerk`，**只在物理步调用点**计时，`timeSegment:true`）。这是本轮"是否变差"核查里唯一给不出前后对比的短板，现已补上；读数为**观测项，不进 PASS/FAIL**。
- 落地后：`tools/test-all.ps1` ALL GREEN 8/8（纯测试 95/95、集成 80/80、已提交 DLL 随脚本重建 → `DEE19494…`）。**游戏内读数待跑**（㉔ 命中/未命中应 ≈ 组数−1；㉖ 给 µs/步值）。

**⚠️ 同轮后续：㉔ 抓到一个真竞争，已修（2026-09-14）** —— 第一版局部缓存用 `Dictionary<int,(double tick, DVector3 v)>`，**值类型元组 32 字节、字段逐个拷贝 ⇒ 写入不原子**，而群组物理在 `Parallel.For` 里跑，读者会拿到"新 tick + 旧位置分量"的**撕裂值**。游戏内 3 次（月球，t=509.033/525.100/526.800，Δ=5.3/15.8/31.5 m），全部由 ㉔ 影子比对报出；**验收判定 PASS 是在它们之前打印的**，而 `TotalMismatches` 属硬指标 —— 若判定晚打印就会 FAIL。断定是撕裂（而非算错）的依据：命中要求 tick **逐位相等**，而算式是 (bodyId, tick) 的纯函数。**离线复现**：同一负载压旧写法 = 656 万命中 / **1585 次撕裂**；新写法 = **1.687 亿命中 / 0**。
修法：抽纯类型 `Base/Orbital/BodySampleCache.cs`（**不可变引用采样 + 原子槽位写入**；槽位用数组下标而非字典键 ⇒ 并发期**零字典写入**），四处缓存（世界/局部 × 位置/速度）全换掉、位置与速度合成一份采样；同批修掉 `CelestialBodyDef.EnsureOrbitFrame` 的"先置标志后算值"竞争（PERF-3 遗留：并发首用会拿到 (0,0,0) 基向量）。新增纯测试 `BodySampleCacheTests`（3 例，直接压生产类型）。
全绿：纯测试 **98/98**、集成 80/80、警告 561 = 基线。**游戏内已确认（同日重跑）：㉔ 影子比对 182796 次、不一致 0**（修前同流程 3 次撕裂），命中/未命中 8.0:1 → **13.9:1**。最终 DLL `40B2AD61…`（又补了峰值定位：最慢一步带第几步 + 真实 tick）。
㉖ 的**首次读数**（游戏内，8/8 那轮）：结论块 `平均=199.2µs/步 最慢=6859.7µs｜引力场段=17.0µs/步 占 8.5%（14.8 段/步）`；跑到 3805 步/更多组时 `平均=288.1µs/步 最慢=7091.0µs｜引力段 29.1µs/步 占 10.1%`。最慢步 ≈ 均值的 29×（毛刺，看均值发现不了）—— 细节与读法见《性能优化待办》第 25 条。

---

> **工程约束（2026-09-14 用户明确）**：本 mod 处于**开发中，完全不考虑旧档兼容**。因此：
> ① Scribed 字段可自由增删/改名/改语义，**不需要播种(migration)、不需要旧格式回读、不需要修复扫描**；
> ② 序列化表示可以整体替换（如把"扫 max+1"换成持久计数器时，不必写"计数器缺失则播种"的兜底）；
> ③ 遇到"为兼容旧档而加的逻辑"一律删除——`SpaceEntityGroup.ExposeData:965-979` 那类载入期修复、`ConstellationGameComp.cs:268` "不序列化计数器"的理由，都属于可简化的对象；
> ④ 相应地，审查 §4「未覆盖项」里的"存档兼容性"**从此不在关注范围内**。

---

## 0. 核验结论摘要

审查报告整体质量高：精确数字（424 行、12 处 `#if DEBUG`、7 个 Harmony 补丁、2974 行/68 方法、18+1 测试方法）全部对上。但按"能不能照着改"的标准，需分三类处理：

- **判错、不要照改：4 条**（见 §11）
- **判轻、应升级：3 条**（弹头引力是活调用点、调试窗口玩家可达、`#if DEBUG` 其实有效）
- **审查漏掉、本次新增：6 条**（见 §12）

**两个此前未记录的事实，直接改变了修复方案：**

1. `CombatGrid.ComputeProjectileGravity` **有活调用点**（`CombatManager.cs:358`），而 `DesignNotes/TODO.md` 记的是"无调用点/死代码"——该记录是错的。
2. `SpaceGameComp.entities` 注册表**存在泄漏**：导弹离群只 `group.RemoveEntity`、从不 `UnregisterEntity`（`AutonomousVehicleManager.cs:752` vs `SpaceGameComp.cs:277`，后者只有 `DestroyGroup:381` 一个调用点）。

---

## 1. 三条贯穿原则

本轮所有争执最终收敛到三条，后续 PR 应据此裁决：

**原则一：每个事实只允许有一个来源，需要展示的地方去引用它，绝不复制它。**
`deadband` 的 0.5/1.0 漂移就是这条的反面教材——`MissileGuidanceParams.CreateDefault()` 本质是 Def 默认值的平行副本，副本必然漂。该原则一次覆盖 A1/A3/A4/A5/E1 五项。

**原则二：引力只能有 `NBodyIntegrator` 一个实现。**
现在预览（`ManeuverPlanner`）与物理步（`ComputeGroupPhysics`）对同一件事给出两个不同答案，正是"同一事实多份副本"的又一次发作。A0 之后二者同源。

**原则三：物理先于回归。**
会改变弹道的改动必须先落地，再跑一次完整的游戏内回归。已确认：A0（月球群组弹道）与 A2（弹头弹道）改物理；A1 按"测试跟随 Def"方向修则**不动物理**；A5（扣料分摊）**组级弹道不变**（`GetPropellantMass` 全实体求和、`BuildNetworks` 只看 `massFlow` 不看存量），差异仅在解离后各枚余料分布。

---

## 2. 批次 A：引力与口径根治

### A0 — 引力积分去掉"环绕天体"参量（2026-09-14 已完成；其余 A 项的前置）

**目标形态**：统一在**系统系**（根行星/恒星为中心、钉住）传播，对系统内**所有天体**做全量求和；积分函数签名不含 primaryBody。

**为什么可行且更优**（已推导）：系统系里全量求和与"以子天体为中心 + 显式加潮汐项"**数学等价**。因为月球的开普勒运动是给定的（`r_m″ = −μ_e·r_m/r_m³`），代入 `ρ = r − r_m` 即自动产生那个间接项：

```
ρ″ = −μ_m·ρ/ρ³ + μ_e·[ r_m/r_m³ − (r_m+ρ)/|r_m+ρ|³ ]
```

所以月球系那 0.56% 的地球潮汐缺失**自动补上，不需要任何特殊代码**。

| 项 | 内容 |
| --- | --- |
| A0-1 | 积分核心改吃纯数据：`(pos, vel, bodies, out acc, out jerk)`，`bodies` = 该系统的 (位置, 速度, μ) 列表。删 `primaryBody` 与依附它的 whitelist 结构 |
| A0-2 | **附带架构收益**：核心可脱离 `#if !PURE_MATH`（现状 `NBodyIntegrator.cs:77` 是因为直接吃 `CelestialBodyDef`/`CelestialBodyManager`）→ **多体引力首次可进纯测试** |
| A0-3 | `CelestialBodyManager` 新增"该系统全部天体在系统系内的位置/速度"（嵌套卫星沿父链累加；`GetBodyLocalPosition` 是相对父天体的；复用 `GetChildrenOf`） |
| A0-4 | `ComputeGroupPhysics`（`SpaceGameComp.cs:995-1072`）删 `bodyType != Planet` 分支（`:1001`）与 primaryBody 查找，坐标一律系统系 |
| A0-5 | `ManeuverPlanner.cs:475-497` 删手工父天体摄动，改调同一个场 → 消除预览/物理步分歧（那个 ~224 km 量级的天真全量和） |
| A0-6 | `TimeScaleManager.cs:349` 同名调用一并跟进 |
| A0-7 | `orbitKeepingWhitelist`：**目标语义不变**（"不抵消的天体 ID 白名单"，`SpaceEntityGroup.cs:114`），只把实现接到新场上。**独立条目，不要混进 A0-4**。见下方"轨道保持的语义落地" |
| A0-8 | 补纯测试：参考系等价性、月球轨道"系统系传播 ≡ 月球系+潮汐"、能量/动量守恒 |

**验收**：地球心群组的数字**应与改动前完全一致**（今天算的就是 Earth+Moon 全量）；月球心群组的轨道按正确物理修正；预览与物理步轨迹重合。

**边界（不要过度延伸）**：
- `IsCircularOrbit` 的解析解天生需要一个中心（`circularCentralBodyId`）——"不要环绕天体参量"只适用于**引力积分**，不适用于圆轨解析。
- `CelestialBodyId = -1` 的深空群组仍拿不到引力场（与今天一致，非本次引入）。
- 恒星项（太阳潮汐，地球周围 1.4%）：**PFL 阶段不做**（2026-09-14 用户裁定，见 §10）。

**轨道保持的语义落地（A0-7，语义不变但实现要当心）**

白名单语义保持"**不**抵消的天体"不变（`SpaceEntityGroup.cs:114`；`MultiBodyAccelJerk` 按"包含"读、`ComputeOrbitKeepingDvRate` 按"要抵消的量"读，两者**本来就不矛盾**，保持原样即可）。但场变大之后有一处会变，且实现上有个坑：

- **会变的一处**：月心系群组的场现在含地球，而白名单通常只写 `{自己的中心天体}`（`OrbitTransferPlanner.cs:340`、`RendezvousPlanner.cs:625,670`）→ 地球会落入"非白名单"，于是**轨道保持的 dV 消耗在月心系从 0 变成非 0**。这是新模型下的正确行为（保住月球二体轨道本来就该抵消地球摄动），但会影响月球任务的燃料预算。
- **坑**：要抵消的不是"那一项本身"，而是 **(场的总和 − 计划轨道的二体加速度)**。旧模型里二者恰好等价（场 = 参考天体 + 子天体，且参考天体在根域不加速）；新模型里月心系不等价——天真地抵消地球的**全量**贡献，会在系统系里留下一个 0.031 m/s² 的均匀项，正是 §5 N5 那个 224 km 陷阱的镜像。等价说法：该抵消的是地球贡献的**潮汐部分**。
- **验收探针**：见 §8.4 第 12 项（对开着轨道保持的群组断言"与计划轨道的偏差有界"，能分辨这两种实现）。

### A1 — 制导参数收敛成单一来源（2026-09-14 已完成）

**问题**：`MissileGuidanceParams.CreateDefault()` 是 Def 默认值的平行副本，已漂两处。
**证据**：`MissileDef.cs:131` deadband=0.5 / `MissileGuidanceCore.cs:45` deadband=1.0；`MissileDef.cs:132` lateralAccel=`thrust/wetMass`（≈80.08） / `MissileGuidanceCore.cs:46` lateralAccel=83.0（硬编码）。`boostMax` 两处均 600 ✅。
**裁定值**：**0.5 是意图值，1.0 是漂移残留**——同项目发射制导 `LaunchGuidanceCore.cs:46` 与 `RocketLaunchController.cs:17,63` 都是 0.5 且为单一来源、自洽；只有导弹这边分裂。
**改动**：纯核心持有一份 `Defaults`，`MissileDef.GuidanceParams` 只覆写真正不同的字段；删掉 `CreateDefault()` 这份副本。
**验收**：`MissileGuidanceCoreTests` 全绿且参数来源唯一。
**是否改物理**：**否**（让测试跟随 Def，不改 Def）。这不作废待做的游戏内回归。

### A2 — 弹头接入 A0 之后的积分场（2026-09-14 已完成，含修掉段 baseTick 真 bug）

**问题**：`CombatGrid.ComputeProjectileGravity`（`CombatGrid.cs:520-546`）拿行星系相对的 `posMeters` 去减绝对坐标 `GetBodyWorldPosition`。`r` 里凭空多一个行星自身的绝对位置矢量（地球 = 1.2e8 m）。该方法 `systemBodyId` 形参在函数体内**完全未使用**——结构上就没有参考系概念。
**决定性旁证**：`PFView/MainTabWindow_PFView.cs:935` 渲染代码自带注释"射弹位置是行星系相对坐标，渲染需转绝对（加所属行星世界偏移）"，与该方法的假设直接矛盾。
**量化**（距地心 5e6 m）：太阳项算成 800 m/s²（应 1.39）、地球项算成 0.0139 m/s²（应 8）——净效果 ≈ 被一个 GM=2e16（真实地球的 100 倍）的中心引力拽着，且真实引力几乎消失。
**为什么至今没炸**：弹头在命中点出生、通常同一步内 `HandleWarheadImpact` 销毁，来不及积分；只有**漏靶**弹头（寿命 120 s）会累积。
**改动**：
- 弹头用 `systemBodyId` 查 A0 的场（`systemBodyId` = `GetReferenceFrameId` = 根行星/恒星 = **系统标识**，本来就是对的用法，无需换字段）。
- 固定 **2 物理秒**传播段 + 段内三阶泰勒多项式插值（保留 pos/vel/acc/jerk + 段起点时刻；`activeProjectiles` 不序列化 → 零存档负担）。
- **段长必须与档位无关**：`ComputeGroupPhysics` 的 `dtSeconds` 是物理步长（Combat 1/60、Normal 1、Fast 8），直接沿用会让弹道随档位变——项目已有前车之鉴（`UpdateProjectiles` 关于 `physicsTick` 差值的那段注释）。
- 删掉 `ComputeProjectileGravity`。
**验收**：新增"漏靶弹头"观察场景（打偏、活过寿命），确认它真实地绕着地球弯成衰减轨迹。**现状无任何场景覆盖该路径**——这是该 bug 藏这么久的根本原因。
**是否改物理**：**是**，进回归批次。

### A3 — UI 间距改调同一函数（2026-09-14 已完成）

**问题**：UI 写死 `Mathf.Min(2000f, 10000f / (n-1))`（`CompMissileLauncher.cs:640-641`），与真实发射走的 `MissileVolleyMath.ComputeSpacing`（`MissileGuidanceCore.cs:219-226`，经 `CombatManager.cs:2038-2040` 传 Def 的 `arraySideLimitMeters`=16000）解耦。
**后果**：n=8 时真实间距 2000 m，UI 显示 1429 m；文案"（≤10km）"也与 16km 上限矛盾（2026-09-08 几何修订前残留）。
**改动（已完成）**：`Window_VolleyCountSlider` 改为调 `MissileVolleyMath.ComputeSpacing`，并且**参数由武器 Def 解析出的 `MissileDef` 提供**（不再是 UI 自己抄数）；删掉写死值。
**补充发现**：UI 里那个 `min(2000, 10000/(n−1))` 不是"随手写死"，它**正是被废弃的旧几何（10km 队长上限）**——纯测试 `Volley_SpacingBeyondBlastRadius_NoKicks_AllHit` 已证明该几何会把间距压到爆炸半径内、导致后弹被兄弟炸飞。即 UI 显示的是 **bug 修复前的数字**，比"误导"更糟。
**验收**：n=8 现显示 2000 m（实际值），旧 UI 显示 1429 m。

### A4 — 齐射上限单一来源（2026-09-14 已完成）

**问题**：字面量 `8` 在 4 处（`CompMissileLauncher.cs:66,74,610` + `CombatManager.cs:19`），`MaxVolleyCount` 是 `private const` 外部不可引用；`CompMissileLauncher.cs:41,604` 的陈旧文档写"1..32"而实现是 1..8。
**注**：审查骂的是 `:63` 那句交叉指路注释说"注释撒谎"，措辞偏重——真正与代码不符的是那两处"1..32"。
**改动（已完成）**：`CombatManager.MaxVolleyCount` 改 `public const`（带"单一来源"文档）；`CompMissileLauncher` 的两处 `Min/Clamp(…, 8)` 与 `Window_VolleyCountSlider.MaxN` 全部引用它；"1..32"陈旧文档（两处）与 Gizmo 文案一并更正。

### A5 — id 分配器换机制 + 补齐实体注销路径（2026-09-14 已完成）

**A5a｜分配器**（原审查项）
**事实裁定**（原设计意图已无从回忆，由代码裁定）：`entities` 是权威超集——`RegisterEntity` 同时写 `entities` 和 group（`SpaceGameComp.cs:258-261`），而 `AVM.RemoveMissileEntity` 只 `group.RemoveEntity`（`AutonomousVehicleManager.cs:752`）。所以：
- `AllocEntityId`（扫 `entities.Keys`，`SpaceGameComp.cs:426`）**是两者中对的那个**；
- 三份 `GetNextEntityId` 副本（`LaunchService.cs:527`、`DebugShipSpawner.cs:175`、`MainTabWindow_PFView.cs:1549`）扫"组内 entityIds"会**低估**，可能返回与滞留僵尸实体相同的 id → `RegisterEntity` 被拒（"already registered"）→ 新实体只在组里、不在注册表 → `GetEntityById` 取回僵尸（质量/燃料/推进全错）。
**根治（2026-09-14 已完成）**：不"挑一个实现"——换掉"扫 max+1"这种**派生状态**，引入**持久化单调计数器**（`Scribe_Values`），统一 group/entity 分配入口。**无旧档兼容负担 → 不需要"计数器缺失则播种"的迁移逻辑**（见顶部工程约束），直接改。**顺带消掉"销毁最大 id 后 id 复用"隐患**（会影响弹头的 `sourceGroupId` 免疫判定与 AVM 的 `targetGroupId` 追踪）。删掉三份副本。
**顺带统一（已完成）**：`ConstellationGameComp` 的星座 id 原为"扫 max+1（不序列化计数器）"——同族，已收编为持久单调计数器。全项目现在只有一条 id 分配规则。
**三份副本已删**：`DebugShipSpawner` / `LaunchService` / `MainTabWindow_PFView` 的 `GetNextGroupId/GetNextEntityId`（共 54 行）全部改调 `Alloc*`。
**验收**：重启验收后 ㉓`id 复用观察` 应从 1–21 次降为 **0**（探针已内建）。

**A5b｜实体注册表泄漏**（**审查未覆盖，本次新增**）
**证据链**：`RegisterEntity:261` 写入 → 全库 `UnregisterEntity` 只有 `DestroyGroup:381` 一个调用点（`:277` 是唯一删除处）→ 但导弹死亡走 `RemoveMissileEntity`（只移出组）+ 随后 `DestroyGroup`，而后者遍历的是**剩余** entityIds（`:378`）→ 被移出的实体**永不注销**。无任何清理扫描；`entities` 是 `LookMode.Deep` 序列化（`:2679`）→ 泄漏实体累积。
**为什么至今没炸**：AVM 的 `aimEntityId`（`AutonomousVehicleManager.cs:81-85`）用 `group.ContainsEntity` 而非 `GetEntityById == null` 判定存活——作者知道实体会滞留。所以这是**无回收策略的保留**，不是立刻崩溃。
**改动（2026-09-14 已完成）**：`AVM.RemoveMissileEntity` 离群时改为 `spaceGame.UnregisterEntity(deadEntity)`（解离路径是"搬组"不是"死亡"，未动 ✅）。
**验收（新增探针 ㉕）**：`SpaceGameComp.ProbeEntityRegistryConsistency` 每 600 tick 断言 `entities` == 各存活组 entityIds 的并集，多出来的即泄漏 → `Mismatch` → 进硬指标（`EntityRegistryLeaks`）。**独立限频**：验收期间日志汇总是静默的，不能挂在汇总钩子上。
**无旧档兼容负担 → 不做"修复历史存档僵尸实体"的扫描**，只修产生端。
**验收**：每 N tick 断言 `entities.Count` == 各 group `entityIds` 去重并集（§8.4 第 8 项，永久守卫）。
**是否改物理**：否。

### A6 — 坐标系约定收敛成一处出处（2026-09-14 已完成）

**落地方式**：唯一出处放在**最容易被误用的那个 API** 上——`CelestialBodyManager.GetBodyWorldPosition` 的文档块，写清三系（系统系 / 天体局部系 / 绝对系）各自由哪些 API 提供、各用于什么、以及"跨系必须显式换算"，并点名两次事故（2026-09-10 星座锚点、2026-09-14 弹头引力）。
三处散落警告（`ConstellationGameComp`、`ConstellationCore`、`ConstellationSelfTest`）改为**交叉引用**该文档块；顺带修掉该文件里"`ComputeProjectileGravity`"的陈旧提及（A2 已删该方法）。

---

## 3. 批次 B：真实缺陷止血（不改架构）（2026-09-14 已完成）

| # | 问题 | 证据 | 改动 |
| --- | --- | --- | --- |
| B1 | `foreach (int entityId in group.GetEntityIds())` 内改底层 HashSet，安全性仅靠紧接的 `return true` | `CombatManager.cs:542-549`；`GetEntityIds` 返回底层引用（`SpaceEntityGroup.cs:310`） | 先取快照，或拦截分支前 `break`。**注**：`AVM:386` 已用 `new List<int>(...)` 快照，说明这模式项目里已有先例 |
| B2 | 7 个 Harmony 补丁在静态构造里无 try/catch | `SpaceGroupVisualManager.cs:13,104,106-123`（7 个 Patch，2 transpiler） | 包 try/catch + `Log.Error`。**审查的后果判断是错的**：RimWorld `StaticConstructorOnStartupUtility.CallAll()` 对每类型独立 try/catch，真实后果是**其后的补丁静默跳过 + 类型毒化**，`LaunchService.cs:129` 调用点会抛 `TypeInitializationException` |
| B3 | Def 缺失时静默兜底 | `CompMissileLauncher.cs:161`（`100000f`）、`CombatManager.cs:2413-2415`（`1000/500/1e9`） | 改 `Log.Error` + 中止，不掩盖配置错误 |
| B4 | 玩家可达路径上的每帧重复求值 | `Window_MissileControl.cs:235`（`cm` 每次访问重新 `GetComponent`）、`:100` 恒真判空 | 缓存 `cm`，删冗余判空。**注**：该窗口**非 dev-only**——由可建造建筑 `PF_Building_MissileLauncher` 的 Gizmo 打开（`CompMissileLauncher.cs:535-541`），`Buildings_Turrets.xml:112-145` 钢铁 800、无研发前置。`CompSteeringConsole.cs:43-49` 同理 |

---

## 4. 批次 C：测试补强（2026-09-14 已完成，纯测试 89→95）

**依赖 A1**（参数口径统一后才补测试，否则补的测试仍跑在错参数上）。

| # | 内容 | 证据 |
| --- | --- | --- |
| C1 | **包线外负测试**（最值钱）：现在"永远命中"的错误实现也能过 | `MissileGuidanceCoreTests.cs:109-125` 主动跳过 `l > 0.8·(r/c)·lateralAccel` 的组合，既不断言 hit 也不断言 miss/abort；全仓无 unreachable 负测试 |
| C2 | `closingDemand` 加**下界** | `:54-57` 只有 `Assert.True(step.closingDemand < 200.0)`；0 或负值都能过（注释里的预期 ~130 未被断言） |
| C3 | 边界用例：`targetRadius==0`、`pos==aimPoint`（`dist < 1e-9` 早退分支） | `MissileGuidanceCore.cs:137`；`lateral==0` **已被两个用例实际执行**（`:76-89`、`:92-102`），不必补 |
| C4 | 星座：`radius=0`、大 N（100）索引回归、`Remove→Add` 往返 | `ConstellationCoreTests.cs`；索引为 `(groupId, cid)` 成对键、`Add` 并存不覆盖（`ConstellationCore.cs:85-101`），风险低但回归网有缝 |
| C5 | A0 的多体引力纯测试（随 A0-8） | 见 A0-8 |

---

## 5. 批次 D：产物与工作流（2026-09-14 已完成）

| # | 问题 | 证据 | 改动 |
| --- | --- | --- | --- |
| D1 | `Window_MissileControl` / `Window_Steering` 是玩家 UI，却放在 `Base/Debug/` | 见 B4 | 迁出 `Base/Debug/`，或显式接受其玩家 UI 身份并调整约定 |
| D2 | **`test-all.ps1` 中途会把 Debug DLL 覆盖进已跟踪的 `1.6/Assemblies/`** | csproj `OutputPath` 两配置共用；脚本 `:13-17`、`:192-197` | Debug 构建走独立输出目录。中断即污染仓库并让 CI 哈希断言变红 |
| D3 | `test-all.ps1` 未被 `ci.yml` 调用（两份并行实现，会漂移） | `ci.yml` 内联重复（`:37-92`），缺 warning 计数与 `-WarningDiff` | 让 CI 调用脚本，或明确二者分工 |
| D4 | `test-all.ps1` 两处温和假绿 | `:152-162`（python 缺失以 PASS 记录）、`:105-107`（警告计数静默回 0） | 低优先 |
| D5 | Debug/探针代码无编译隔离 | `PerfProbe.cs`（424 行，`:27` `Enabled=false`）、`PerfAcceptanceRunner.cs`（406 行，`:38` `stage=Idle`）、`ConstellationSelfTest.cs` | **低优先，且性质需修正**：`#if DEBUG` 在本仓库**是有效隔离**（Release 不定义 DEBUG，已提交 DLL 里 DEBUG 独占字面量命中数为 0），真相是 `Base/Debug/` 那 16 个文件**从来没被隔离过**。`PerfProbe` 的调用点已被 `if (PerfProbe.Enabled)` 包住，**开销不存在**，加隔离只有产物体积/攻击面价值 |

---

## 6. 批次 E：文档与陈旧注释清理（2026-09-14 已完成）

| # | 位置 | 内容 |
| --- | --- | --- |
| E1 | `DesignNotes/Constellation-Networking-Design-20260828.md:33,245` | 声称"24 例"，实测 18 `[Fact]` + 1 `[Theory]`（4 `[InlineData]`）= 19 方法 / **22 执行例** |
| E2 | `CompMissileLauncher.cs:41,604` | "1..32 连续可调"→ 1..8（见 A4） |
| E3 | `AutonomousVehicleManager.cs:649` | 写"纯测试里用迷你飞行仿真迭代（33 用例）"，实际 16 个 `[Fact]` |
| E4 | `DesignNotes/TODO.md`（2026-09-10 条目） | `ComputeProjectileGravity` 记成"无调用点/死代码"——**是错的**，`CombatManager.cs:358` 是活调用点；方法名 `ComputeGravityAccel` 在全库不存在 |
| E5 | `DebugShipSpawner.cs:13` | 说 `PF_ShipDeployer` 保留一个 Gizmo 作兼容入口——`PFdebug.xml` 里 `comps` 出现 0 次，该入口**已不存在** |
| E6 | `PerfAcceptanceRunner.cs:18-22` | 阶段 doc 称阶段 2 为 `SpawnMissileImpactTest`，实际 `EnterStage(Stage.MergedBurn)` 调 `SpawnVolleyImpactTest`（`:142`） |
| E7 | `CombatManager.cs:149-150`、`SpaceGameComp.cs:701-702` | 注释写"组件 tick 顺序 = AVM → SpaceGameComp → CombatManager"，按全名字母序 `CombatManager` 应在 `SpaceGameComp` **前**，括注写反了 |
| E8 | `MissileFlightSim.cs:282` | `DVector3.zero * dt` 死代码（tVel 抽走后残留）；对照 `:203` 的正确写法 |
| E9 | 孤儿 WeaponDef | `PF_Weapon_Cannon`（XML 里唯一 `affectedByGravity=true` 的武器，**零引用**——建筑 `PF_Building_Turret_Cannon` 实际挂 `PF_Weapon_ProjectileCannon`，`Buildings_Turrets.xml:35`）、`PF_Weapon_Default`（零引用）。留着会误导下一个人 grep `affectedByGravity` 时以为有活的引力射弹 |
| E10 | `MissileFlightSim.cs` 类型可见性 | 三个类型全 public；但生产 csproj 无 `ProjectReference`、生产代码 0 处引用 → 隔离**未被实际打破**，仅假设性风险 |
| E11 | `DebugShipSpawner.cs:202` + `BoardingTestScenarios.cs:206` | `DateTime.Now.Millisecond` 造初始相位，不可复现（**两处**，审查只提了一处）；不影响自动化测试确定性 |
| E12 | `CombatManager.cs:820` | 闭合花括号缩进错位（`{` 在 807 行 16 空格、`}` 在 820 行 20 空格），掩盖 `if (missileGroup...)` 块边界 |
| E13 | `Gooding.cs` §2.1 定位 | 审查的 `:362-380` 区间漏了：`MAX_SERIES_ITER=200` 在 `:32`、第二个环的限频/抛异常在 `:414-447`。正文的 `:373,439` 是准的 |
| E14 | `CelestialBodyManager` §2.1 描述 | "仅改缓存查询方式"不完整：同批 diff 还有正交基缓存化（5 处改调 `body.GetOrbitFrame()`、删本文件私有 `GetOrbitFrame`）——即审查自己的 PERF-2 |
| E15 | **为兼容旧档而存在的逻辑 → 删除**（依顶部工程约束③） | `SpaceEntityGroup.ExposeData:965-979` 的载入期 whitelist 修复分支（`LoadingVars && HasOrbitKeeping && whitelist == null` 时补 new HashSet）；`ConstellationGameComp.cs:268` "不序列化计数器"的设计理由。二者都建立在"要能读旧档"之上，现已无此约束 |

---

## 7. 批次 F：登记不做（附理由）

| # | 内容 | 不做的理由 |
| --- | --- | --- |
| F1 | `DVector3` 类型级 frame 标签 | 成本高（改上百个签名）。全库 4 个非渲染 `GetBodyWorldPosition` 调用点里 3 个正确（`ManeuverPlanner.cs:478-480`、`GetSurfaceState.cs:176`），纪律基本成立，只有 `CombatGrid.cs:537` 一个违规点。A0/A2/A6 之后正确写法会有两个范本 |
| F2 | `CombatManager` 上帝类拆分 | 量化：2974 行 / 68 方法 / 6 职责块（11.1%、12.3%、23.3%、13.8%、24.6%、15.0%），无单块过半。E 块（导弹 732 行/24.6%）是可抽边界，但**等本轮回归完再动** |
| F3 | `AutonomousVehicleManager` 改名 | 类 doc（`:11-17`）已显式声明"导弹/无人机"且"Drone profile 后置"，属命名前置而非隐藏债 |
| F4 | `GameComponentRef` 未命中不写缓存 | 类注释 `:10` 明示为**有意设计**，与既有 `Get*` 助手同语义。仅在"组件于该 Game 内永久缺失"这一配置错误场景退化为无缓存 |
| F5 | `ConstellationGameComp` 的 O(n)/O(k²) | `GetConstellation:201-207` 线性、`affected.Contains:245` O(k²) 属实。设计文档的"<50 成员"约束的是**每星座成员数**（=删除路径的 k），星座总数无上界但现实规模极小。规模 >100 再改 |
| F6 | 平衡参数 Def 化 | 审查列了 10 个魔法数，逐处核对后**只有 4 个真正值得**：`MaxVolleyCount`（见 A4）、`blastRadius*1.2f` 间距下限（`CombatManager.cs:2040`）、`0.05f` 齐射 jitter（`:2080`）、`5.0` 出膛点外推（`:2163`）。其余：`:1188-1189` 的 60 是纯视觉、`:1859` 的 1.2 是 `:2040` 的重复副本（诊断用）、`:2413-2415` 是错误路径兜底（见 B3）、`:2562` 的 0.5 是量级截断 |
| F7 | `LaunchService`/`DebugShipSpawner` 的手写 id 分配"完全重复" | 三份副本属实（审查漏了 `MainTabWindow_PFView.cs:1541`），但**不是 drop-in 等价**（扫组内实体 vs 扫实体表）——并入 A5a 统一处理 |
| F8 | 恒星潮汐项（地球周围 1.4%） | **PFL 阶段不做**（2026-09-14 用户裁定，见 §10）。物理意义清楚、实现位置唯一（`NBodyIntegrator`），留给 PF 完整版 |
| F9 | 星座私有 `AnchorWorldPosition` 与纯函数同名 | 语义同源（私有版解析 layer/tile/半径/帧偏移后委托纯版，`ConstellationGameComp.cs:531-534`），仅可读性问题 |

---

## 8. 探针布置思路

### 8.1 为什么必须布探针，而不是"进游戏看一眼"

本轮改动有两种性质完全不同的问题，**眼睛都看不出来**：

- **等价性类**（A0 地球域、A5 扣料）：断言的是"数字不能变"。变了 0.1% 你不可能发现——必须机器逐位比。
- **行为变更类**（A0 月球域、A2 漏靶弹道）：断言的是"应该按某个量级修正"。光看到"它动了"没有意义，必须有一个**能分辨三种实现**的量。

项目里已经有两套对症的机制，**不要新造轮子**：

| 机制 | 现成范本 | 适合 |
| --- | --- | --- |
| **影子校验**（`PerfProbe`） | 5 个实例：`GameComponentRef.cs:37`（缓存 vs 实查）、`SpaceEntity.cs:122`（旋转求逆）、`SpaceGameComp.cs:2572`（聚合器复用 vs 重建）、`CombatManager.cs:1231,1365`（网格候选 vs 旧全场扫描） | 新旧两条实现同时存在、比结果、计 mismatch |
| **自检断言**（`ConstellationSelfTest`） | 造场景 + `Check(cond, label)` + 末尾打印 N/N（现成 32/32） | 只有新行为、无可比对照 |

注意影子机制的既有惯例：**旧实现是作为参照被永久保留在探针开关之后的**（如 `ExplOldScanCandidates` 至今保留着全场扫描做对照）。这不是死代码，是本项目的验收基础设施。

### 8.2 三条布点规则

1. **能差分的用影子，不能差分的用断言。** 改动前后都有实现的 → 影子；只有新行为的 → 断言。
2. **影子必须分域，而且必须允许"该不等的地方不等"**（见 8.3 的陷阱）。
3. **探针只计数、限频打印、绝不改被测行为。** 沿用 `ShouldShadowXxx()` 节流（每 64/256 次取一次）+ `Mismatch`/`Note` + 300 tick 汇总（`SummaryIntervalTicks`）；全部挂在 `PerfProbe.Enabled` / `ShadowChecks` 之后，关闭时零开销零副作用。

### 8.3 陷阱：A0 的影子不能写成"处处相等"

A0 的断言是**分域**的，两域方向相反：

- `CelestialBodyId == 根行星`（地球域）→ 新旧**必须逐位相等**（同样的天体、同样的数学，只是少了参量）。这条 mismatch 必须恒为 0。
- `CelestialBodyId == 子天体`（月球域）→ 新旧**必须不等**，且差值落在预测量级。

**如果影子写成"处处相等"，A0 在月球域会看起来全绿而实际没生效**——这正是审查在测试里批评过的那种假阳性（C1 的包线外负测试同源）。所以月球域必须显式断言 `!equal` 并记录一个差值样本。

### 8.4 布点清单

| # | 项 | 类型 | 位置 | 断言的量 | 期望值 / 报警条件 |
| --- | --- | --- | --- | --- | --- |
| 1 | A0 地球域 | 影子 | `ComputeGroupPhysics` 积分处（`SpaceGameComp.cs:995-1072`） | acc/jerk 新旧相等 | **mismatch == 0**；≠0 报警。**永久保留**（断言的是不变量） |
| 2 | A0 月球域 | 影子·反断言 | 同上 | 新旧**不等** + 差值模长 | \|Δa\| ≈ **2.6e-3 m/s²** @1800km（占月球 0.459 的 0.56%）。**过渡期保留**，验证完即可撤 |
| 3 | A0 轨迹判据 | 自检断言 | 月球系场景 | 实际轨迹 vs `ManeuverPlanner` 预览 | **三者可分辨**：偏差 ~19 km 级径向振荡 = 仍是"只算月球"（A0 没生效）；偏差 ~224 km 级 = 走了"月球系+地球全量"的错路；**重合 = 正确** |
| 4 | A2 过渡影子 | 影子 | 弹头引力求值点（接场之后） | 新场 vs 旧 `ComputeProjectileGravity` | 旧 ≈ **800 m/s² 指向行星中心**、新 ≈ **8 m/s²**。这两个数打印一次就足以把 bug 与修复可视化。删除旧方法时一并撤 |
| 5 | A2 频率 | 计数 | 传播段重建点 | 段重建次数 / 物理步数 | ≈ **1/120**（Combat 档）。明显偏高 = 段长没生效（"算得太勤"） |
| 6 | A2 漏靶弹道 | 自检断言 | 新增漏靶场景 | 存活时长；与"无引力直线外推"的偏差 | 存活 ≥ N 秒；偏差**单调增长**且**指向行星中心**；偏差量级与场的积分吻合。偏差指向恒星/原点 = 参考系仍错 |
| 7 | A5 组级守恒 | 影子 | `TryConsumePropellant` | 顺序扣料 vs 比例分摊的**组级总量** | 总量**恒等**（这是 A5 的核心 claim）；单体分布差异数 > 0 属信息量、不是错误 |
| 8 | A5b 实体一致性 | 自检断言 | 每 N tick | `entities.Count` vs 各 group `entityIds` 去重并集 | 稳态必须**相等**；不等 = 泄漏。**永久守卫**，比眼看计数强得多 |
| 9 | A5a 分配不变量 | 自检断言 | `Alloc*` 内 | 返回 id 不在 `entities`/`groups`；计数器单调不回退 | 违反即撞号——这是 A5a 的直接验收 |
| 10 | A1 参数一致 | **纯测试**（不进游戏） | `GuidanceParams` | Def 派生 vs 单一来源逐字段相等 | A1 之后副本被删，守卫应落在纯测试里 |
| 11 | A0 多体引力 | **纯测试** | A0-1 之后的纯核心 | 参考系等价性；"系统系传播 ≡ 月球系+潮汐"；能量/动量守恒 | 随 A0-8。这是 A0-1 脱离 `#if !PURE_MATH` 之后的直接收益 |
| 12 | A0-7 轨道保持 | 自检断言 | 开着轨道保持的群组（月心系） | 实际位置与**计划轨道**的偏差 | 应保持**有界**（漂移率 ~0）。若残余均匀漂移呈 0.031 m/s² 量级 → 说明抵消按了"那一项"而非"场 − 计划"（§2 的坑）。**注：目前只有电池里的同构公式等价性，实现路径无独立游戏内断言（缺口，见 §9）** |
| 13 | A2 段节奏 | 计数·按弹按时间 | 漏靶弹头场景（`SpawnMissedWarheadTest`） | 每弹段重建数 vs 飞行秒/段长 | ≈1×；>1.5×+4 = "算得太勤"（段长没生效）。**按步数判会因档位翻 60 倍，故必须按物理时间** |
| 14 | A2 引力弯曲量 | 值判据 | 同上 | 实际偏移 / ½·\|a\|·t² | 应 ≈1×（0.6–1.7）：<1 = 引力没真加上 / >>1 = 参考系错（旧实现 ~100× 主导项）。这条把"我要受真实应力的弹头"变成可判定的数 |

### 8.5 哪些不需要探针

- **A3/A4**（UI 间距、字面量）、**E 类**（文档）：可见或可读，探针没有意义。
- **B1**（foreach 快照）：改成快照后行为等价；真有 bug 会直接抛 `InvalidOperationException`，异常本身就是探针。
- **B3**（Def 缺失改 `Log.Error`）：错误路径，日志即探针。
- **D2/D3**（构建与 CI）：属工程验证，不进游戏。

### 8.6 入口与落地方式

- **影子与计数 → 加进 `PerfProbe`**：新计数器（标注 `✗` 异常 / `正常，信息量`）+ `ShouldShadowXxx()` 节流 + 汇总行，随现有"性能探针"复选框开合。
- **场景型断言 → 学 `ConstellationSelfTest` 新建一个"引力自检"类**：造月球系群组 + 漏靶弹头 + 分配不变量 + 实体一致性，末尾打印 N/N；在 `DebugTabMenu_PFL` 加一个动作，沿用 `AddAction(label, "00 验收", priority, action, labelGetter)` 的写法（官方扩展点，不需要 Harmony 补丁）。
- **两个机制各司其职，不要混**：影子是"连续运行、抓到才报警"，自检是"造场景、一次性给结论"。把断言塞进影子会让它每 tick 打印，把计数塞进自检则失去连续观测能力。
- **编译隔离跟随 D5 的结论**：不要把新探针做成"只在 Debug 才能编译"，否则每次验收都得在 Release 重跑一遍（而 Release 不定义 DEBUG，这正是 `#if DEBUG` 的有效隔离前提）。
- **进度窗口 + 测试项勾选（2026-09-14 已实现）**：`Window_PFLSelfTest`（`00 验收 → 自检进度窗口`）实时显示总进度条、电池与 7 阶段逐行状态（未开始/进行中/通过/未覆盖/值判据失败/跳过）、㉑㉒引力读数、失败与未覆盖清单，并能直接启动/中止。
  每行左侧有**勾选框**（运行中置灰），另有预设「全选」/「只跑引力相关（电池+6/7+7/7）」/「跳过慢阶段（4/7 等）」——阶段 4「无 Map 碰撞」要等船漂到接触，是最慢的一项。
  勾选改动在**下一次运行**生效；结论的覆盖度分母取"勾选阶段数"，未勾选的阶段记为"已跳过"（既不算通过也不算未覆盖）。

---

## 9. 游戏内回归清单

A0/A2 落地后跑**一次**，覆盖：

1. 地球终端交战（含齐射弹群）——**预期与改动前一致**，用来验证 A0 未扰动根行星系群组
2. 漏靶弹头行为——**2026-09-14 已实现**：场景 `SpawnMissedWarheadTest`（同步轨道圆轨弹头、四周无目标、活满 120 s），
   验收阶段 8/8；判据 = 段重建 > 0（段内插值飞行被走到）+ ㉔ 弯曲量 实际/½\|a\|t² ≈ 1×。菜单：`05 场景 · 引力场(A0) → 漏靶弹头`
3. 1800 km 绕月轨道入轨（XML 里已注明的测试场景）+ 月球群组的实际轨迹 vs `ManeuverPlanner` 预览是否重合（A0-5 的验收点）
4. 原有四个待做场景：长距 60km / 1.5km / 弹群 / 合并期被撞
5. 大仗前后 `entities` 数量对比（A5b 的验收点）
6. 发射流程（`LaunchService`）——验证 A5a 的 id 分配器改动 + B2 的静态构造保护
7. 月心系开着**轨道保持**的群组：观察与计划轨道的偏差是否有界、以及 dV 消耗量（A0-7 的实测定标——预期月心系的 dV 从 0 变成非 0，需要确认量级合理、燃料预算可接受）

---

## 10. 决策记录（本轮全部已裁定，无待定项）

**已裁定**
- 拦截路径 `excludeGroupId` 不对称（`CombatManager.cs:543` vs `:2341-2343`）：**不改逻辑，只把不对称与理由写进注释**（"无阵营过滤、误伤是玩法"）
- 锚点不进空间索引（`SpaceGameComp.cs:144`）：**确认正确**——`ConstellationSelfTest.cs:148` 本身就断言锚点不在索引里，`CompMissileLauncher.cs:160` 也显式跳过。深空组（`CelestialBodyId=-1`）目前只在 `ConstellationSelfTest.cs:200` 构造，无需额外处理（见 A0 边界）
- 制导参数方向：**测试跟随 Def（保留 0.5）**，不动物理
- 弹头引力：**保留**，且按 A2 接入多体引力场
- 引力积分：**去 primaryBody 参量，统一系统系全量求和**（A0）
- PFL 阶段不为船对船武器预留接口（`GetGroupWeapons` 恒空、`InitializeGroupWeapons:1576` 零调用者；航天器在 PFL 只有一个 part）
- **不考虑旧档兼容**（见顶部工程约束）：凡"为兼容旧档"而存在的逻辑都属于**可删除**，不是可保留
- **`orbitKeepingWhitelist` 语义保持不变**（"不抵消的天体 ID 白名单"）：只把实现接到新场上，不重新定义语义。注意场变大带来的两处后果（月心系 dV 消耗从 0 变非 0；抵消对象应是"场 − 计划"而非"那一项"），见 §2 A0-7
- **恒星潮汐项 PFL 阶段不做**（地球周围 1.4%）：场只覆盖该行星系内的天体，留给 PF 完整版
- 探针布置遵循 §8（影子分域、自检给结论、编译隔离跟随 D5）

**已修真 bug（2026-09-14，由 ㉔ 探针抓到）**：A2 段传播**每段丢一步运动** ——
段重建时 `baseTick` 取了 `physicsTickNow`，而段起点状态是"上一步"的，求值时 t=0 → 那一步位置不推进。
影响：Combat 档（2 s 段 = 120 步）速度亏 0.83%、Normal 档（2 步）亏 **33%**。
修法：重建时 `baseTick = proj.prevUpdatePhysicsTick`（状态所在时刻）。
回归守卫：纯测试 `MissedWarhead_FreeFlightBend_MatchesHalfAtSquared`（比值钉在 0.99–1.01、与精确圆轨差 <1 m）
+ `TaylorSegment_MultiSegment_KeepsCircularOrbitExact`（200 s 多段后仍重合）。

**已知缺口（2026-09-14 收尾时登记）**：
1. **A0-7 轨道保持的实现路径**（`ComputeOrbitKeepingCorrection` 的白名单分解）只有电池里的同构公式等价性，无独立游戏内断言；该路径仅自动驾驶机动会走（`OrbitTransferPlanner`/`RendezvousPlanner`）。
2. **A2 的"2 秒段节奏"已由 8/8 阶段覆盖**（漏靶弹头），但只有一处场景；若将来改段长，记得同步 `ProjectileGravitySegmentSeconds` 与验收里的预期。

**无待定项**。A0-7 的"场 − 计划"实现与月心系 dV 预算变化，按 §8.4 第 12 项探针 + §9 第 7 项回归实测定标。

---

## 11. 附录一：审查中判定**不成立**的条目（不要照改）

| # | 审查原文 | 实测结论 |
| --- | --- | --- |
| 1 | 导弹 WARN#3：`GetMyEntity()` 缺 parent null 检查 → 建筑销毁瞬间点 Gizmo 会 NRE | **不成立**。`ThingComp.parent` 只在 `ThingWithComps.InitializeComps()` 赋值一次，全库无置 null 路径；最坏是 `parent.Map == null`，而这正是 `GetMyEntity` 首句守卫（返回 null → `TryFire` 早退）。无可达 NRE。它建议的两处守卫也不必加 |
| 2 | 导弹 NOTE：`MissileFlightSim.cs:7-12` 注释自称"与 `SpaceGameComp` 无 Map burn 分支同口径"是简化镜像（暗示文档失真） | **不成立**。逐条比对：姿态率 `min(MaxAngularRate, error/dt)`、点火门槛 `DefaultThrustAlignCos`(=cos1.5°)、未对准仅 RCS、质量口径（干质量=`HullMassComponent`）、`a·dt` 受剩余 dv 截断——全部与生产一致。未涵盖的只有生产特有的网络切片耗尽预判/`SuppressAutoBurnEnd`/`pendingImpulse`，属**已声明的简化** |
| 3 | 性能 WARN：`SpaceGroupVisualManager` 静态构造失败会致**整个 mod 加载失败** | **后果判错**。`StaticConstructorOnStartupUtility.CallAll()` 对每个类型独立 try/catch 只 `Log.Error`，不 rethrow。真实后果是**其后的补丁静默跳过 + 类型毒化**，`LaunchService.cs:129` 调用点抛 `TypeInitializationException`。修复动作仍需要（见 B2），但理由不同 |
| 4 | 星座 WARN：`ConstellationCore.cs:63` 的 `sqrMagnitude < 1e-18` 分支"已处理但无测试覆盖" | **不成立，且与同段自相矛盾**。该分支判据是 `tileCenterDir` 退化，`ConstellationCoreTests.cs:126` 的 `AnchorWorldPosition_DegenerateDirection_FallsBackToBodyCenter` 就是它的专测。另：`radius=0` 根本不走该分支 |

**判轻、应升级的 3 条**（已并入 A2/B4/D5）：弹头引力（判为无害 NOTE，实为活调用点且量级达 100 倍）；`Window_MissileControl`（默认"dev-only 故危害小"，实为可建造建筑 Gizmo 玩家可达）；"发行 DLL 含不可移除调试代码"（`#if DEBUG` 实测**有效隔离**，真相是 `Base/Debug/` 从未被隔离）。

---

## 12. 附录二：审查未覆盖、本次新增的发现

| # | 发现 | 位置 |
| --- | --- | --- |
| N1 | 实体注册表泄漏（导弹离群从不注销） | `AutonomousVehicleManager.cs:752` vs `SpaceGameComp.cs:277,381` → **A5b** |
| N2 | `GuidanceParams` 口径不止 `deadband`，`lateralAccel` 也不同（80.08 vs 83.0） | `MissileDef.cs:132` vs `MissileGuidanceCore.cs:46` → **A1** |
| N3 | `GetNextGroupId/GetNextEntityId` 有**三**份副本，且 entity 版与 `AllocEntityId` 数据源不同、**不等价**（审查建议"改调 Alloc* 删手写实现"是错的，需先统一语义） | `LaunchService.cs:518-537`、`DebugShipSpawner.cs:167-184`、`MainTabWindow_PFView.cs:1541-1556` → **A5a** |
| N4 | `tools/test-all.ps1` 未被 `ci.yml` 调用（两份并行实现），且中途会把 Debug DLL 覆盖进已跟踪目录 | `tools/test-all.ps1`、`.github/workflows/ci.yml` → **D2/D3** |
| N5 | 多体引力模型不对称：月心系群组实际只算月球，而 `ManeuverPlanner` 预览额外加了地球**全量**引力（~224 km 量级偏差）；且严格说局部系应只加潮汐项 | `SpaceGameComp.cs:1001` vs `ManeuverPlanner.cs:475-497` → **A0-4/A0-5** |
| N6 | 陈旧文档模式性漂移（除 E1-E7 外）：`AutonomousVehicleManager.cs:649` 的"33 用例"、`DebugShipSpawner.cs:13` 的失效兼容入口、`PerfAcceptanceRunner` 的阶段表 | 见 §6 |

---

## English Translation

### Review Remediation Plan 2026-09-14

> Source: `Code-Review-20260912-38a5b59.md` (21 WARN / 33 NOTE, covering `ae1d4b7..38a5b59`)
> Baseline: Commit `38a5b59`, clean working tree with no code changes. All line numbers from the review report were checked one by one and have **zero drift** on this commit.
> Method: 4-domain parallel fact verification (Missiles / Constellations / Combat / Performance-Debug-Launch), with per-item code reading evidence + binary-level cross-validation.
> This document is a **change checklist**, containing no code. All line numbers in the "Evidence" column were measured directly.

---

#### 📍 Stage Snapshot (updated at wrap-up on 2026-09-14)

**Batch A is completely done and passed in-game acceptance.** One-click acceptance: **overall verdict PASS** (all hard metrics 0, coverage **8/8**, value criteria all passed, probe mismatches 0); pure tests **88/88**, main project 0 errors, warnings 565 = identical to pre-change baseline.

| Batch | Item | Status | In-Game Verification Reading |
| --- | --- | --- | --- |
| A | A0 Remove "orbiting body" param from gravity field | ✅ | ㉑ Lunar-domain diff / local gravity = **0.2890%** (theoretical tangential 0.285%; 3 distinguishable tiers: 0=old behavior / 0.1–0.6%=tidal / ~7%=full sum) \| Root-domain shadow 334 checks, **0 mismatches** |
| A | A1 Single source of truth for guidance params | ✅ | Battery 34/34 (incl. `GuidanceParams` **field-by-field identical** to single source, deadband == launch guidance convention == 0.5) |
| A | A2 Warhead segment propagation + **fix real `baseTick` bug** | ✅ | ㉒ Segment creation \|a\| = **1.00× μ/r²**, direction cosine 1.000 \| ㉔ Missed-warhead free flight **actual deflection / ½\|a\|t² = 1.00×** (20.0m / 20.0m) |
| A | A5a Persistent monotonic ID counter + delete 3 duplicates | ✅ | ㉓ **ID reuse = 0** (was 1–21 per round before fix) |
| A | A5b Entity registry leak | ✅ | ㉕ **Leaks = 0** (6 missile departures triggered in this round; would have been 6 zombie entities before fix) |
| A | A3 UI spacing / A4 volley cap / A6 coordinate convention | ✅ | A3: n=8 shows 2000m (was 1429m, which was the deprecated old geometry number) \| No regression needed (does not alter gameplay behavior) |
| — | 4/8 "No-Map Collision" | ✅ **First pass ever** | Previously stuck long-term; passed after clearing leftover groups between stages |

**New acceptance infrastructure (delivered alongside)**:
- `GravityFieldSelfTest` — **33 immediate assertions** (data path 16 / field math 8 / orbit keeping 3 / A1 params 6), pure read-only API, spawns no scene;
- One-click acceptance expanded to **8 stages** (added 6/8 lunar gravity field, 7/8 warhead segment creation, 8/8 missed warhead) + new scenario `SpawnMissedWarheadTest`;
- **Self-test progress window** `Window_PFLSelfTest` (overall progress bar / per-stage status & criteria / gravity readings / failure list / direct start-stop) + **test item checkboxes** (including a "gravity-only" preset); verdict split into 3 tiers: **hard metrics / value criteria / coverage**;
- New probes **㉑–㉕**: root-domain shadow, child-body-domain diff, warhead gravity, free-flight curvature, ID reuse, registry consistency.

**Meta-lesson from this iteration (worth carrying into later batches)**: What got flagged wrong was **almost always verification code rather than production code** — ① lunar diff metric was written as "field − central body alone" (actually the full sum, false positive 6.86%); ② A1 tolerance 1e-9 was overly sensitive to float paths; ③ global segment frequency criterion guaranteed false positive on the first step under "1 seg / 1 step"; ④ 8/8 criterion satisfied after 2 s so the curvature assertion never ran; ⑤ verbally claimed "global counter restored" when the edit had actually been missed. The only **real production code bug** (wrong segment `baseTick` → losing 1 step of motion per segment, 33% in Normal tier) was **caught precisely by quantitative probe ㉔**. Two disciplines: **only one implementation of judgment logic is allowed**; **statistical criteria must have a minimum sample threshold**.

**Batch B is also done (2026-09-14)**: B1 moved intercept detonation out of foreach (zero allocation, equivalent behavior), B2 wrapped Harmony patches in try/catch, B3 changed missing Def to log error (explosion still proceeds, no longer silent), B4 cached `cm` per frame in missile control window. Pure tests 89/89, main project 0 errors, warnings 564 (1 fewer than baseline). A3/A4 also confirmed non-perturbing behavior (in-game PASS 8/8).

**Batch C is also done (2026-09-14)**: C1 negative test (**switched to hard fuel constraint** — the review's suggested "must miss outside envelope" could not be written as specified; measured that the criterion is just a conservative skip filter, see below), C2 `closingDemand` adversarial control (turning off steering term should raise demand, proving steering term is load-bearing), C3 degenerate geometry (`pos==aimPoint` produces no NaN, `targetRadius=0`, history retention when moving away after grazing surface) **plus fixed `minSurfaceDist` sentinel NOTE**, C4 constellations (Remove→Add round-trip, large N=100 indexing, `radius=0` degeneration). Pure tests **95/95**.
**Measured correction on C1 (worth recording)**: The review suggested "asserting combinations with `l > 0.8·(r/c)·lateralAccel` must miss/abort" — **impossible**. Measured `r=1500 c=100 l=1600`, which that criterion rejects as out-of-envelope, actually hits (minSD=−57): when the target is stationary, slowing down to correct lateral error extends `tGo`, so that criterion is only a **conservative skip filter** in reachability tests, not an upper bound on reachability. Negative tests must be anchored on **hard physical constraints** (fuel/energy).

**Batch D is also done (2026-09-14)**:
- **D2 (highest value)**: `PioneerFramework.csproj` `OutputPath` **split per configuration** — Release → `1.6/Assemblies/`, Debug → project-local `bin/`. Previously both configs shared one path, so **any Debug build (including `dotnet test`) overwrote the committed Release DLL**; safety relied only on "put rebuild last in the script" + 3 doc warnings (measured this session: a single ordinary Debug build changed the committed DLL hash). Now **structurally impossible**: committed DLL is byte-for-byte identical before and after a Debug build (hash verified unchanged). Three stale warnings (`test-all.ps1` WHY block, `CONTRIBUTING.md`, `Performance-Optimization-Todo`) rewritten, with an explicit opt-in command for "running Debug build in-game".
- **D3**: CI previously **inlined and rewrote** the logic of `verify-deterministic.ps1` / `check-committed-dll.ps1` (two parallel implementations that drift: CI lacked warning counts and `-WarningDiff`). Switched CI to invoke `pwsh -File tools/...` directly ✅ Verified locally with CI-style calls: both exited 0 with matching hashes.
- **D4**: Fixed two mild false-green spots in `test-all.ps1` — added **WARN tri-state** (unverifiable steps no longer record PASS; summary lists `N unchecked` separately; exit code unaffected); missing warning count returns **-1** instead of silently returning 0. Also: the script header explicitly requires **ASCII-only** (PS 5.1 reads BOM-less files as ANSI); Chinese text I briefly introduced was reverted to English and verified 0 non-ASCII lines.
- **D5 (conclusion: do not change, rationale documented)**: `Base/Debug/` (16 files) intentionally does **not** use `#if DEBUG` — acceptance tools must be usable in the **Release DLL** (in-game regression runs from the Release DLL's dev-mode menu), and all are runtime-gated (`Enabled` defaults false / dev-mode menu). The boundary to guard is the opposite side: **player-reachable production UI must not live in this directory**.
- **D1**: Moved `Window_MissileControl` / `Window_Steering` from `Base/Debug/` to `Base/Buildings/` (same directory as the Comps that open them, matching convention: `Window_VolleyCountSlider` lives inside `CompMissileLauncher.cs`), with file headers documenting why — they are **player-reachable** production UI (buildable building Gizmos, not dev-only); keeping them under Debug leads people to underestimate their overhead and regression surface.
- **Verification**: `tools/test-all.ps1` **ALL GREEN 8/8, 0 unchecked** (pure tests 95/95, integration 80/80, deterministic build matches, committed DLL matches Release build hash).

**Batch E is also done (2026-09-14)**:
- **E1/E3 fixed with a better approach**: Original items said "change '24 cases' in docs to 22" and "change '33 test cases' in AVM comment to actual count". Both numbers had **already drifted twice** (constellations 24→22→25; missiles 33→16→20) — **hard-coded counts inevitably drift**. Changed to **stop recording counts** (docs and comments describe coverage scope only; exact counts come from test output), eliminating that drift class at the root. Same "single source of truth" principle.
- E5: `DebugShipSpawner` claimed "old building `PF_ShipDeployer` keeps a Gizmo as a compatibility entry", contradicting both code and XML (that Def has no Comp and no Gizmo) → corrected.
- E6: Acceptance runner stage table verified item-by-item against `Spawn*` calls (8-stage v2 was rewritten in Batch A).
- E7: `OnPhysicsStepCompleted` comment claiming "component tick order = AVM → SpaceGameComp → CombatManager" contradicted alphabetical order of full type names (`C` precedes `S`) → rewritten to state fact (order-independent; explicitly driven by `SpaceGameComp`) and noted why the old claim was wrong.
- E8: `MissileFlightSim` had always-zero dead code `target + DVector3.zero * dt` → cleaned up.
- E11: Two debug scenarios used `DateTime.Now.Millisecond` for initial phase (`DebugShipSpawner` + `BoardingTestScenarios`) → switched to derive from `physicsTick`, making **same-scenario geometry reproducible** (otherwise "missed/timed out this time" cannot be compared against previous runs).
- E12: Misaligned closing brace in `CombatManager` for `if (missileMgr != null && pairHasMissile)` (20 spaces, should be 16) → fixed.
- **E2/E4 resolved incidentally by Batch A** ("1..32" text, wrong `ComputeProjectileGravity` note in TODO).
- **E9 (orphan WeaponDefs) executed (2026-09-14, user ruling: delete)**: Deleted `PF_Weapon_Cannon` (the only weapon declaring `affectedByGravity=true`, yet orphaned — building `PF_Building_Turret_Cannon` actually points to `PF_Weapon_ProjectileCannon`) and `PF_Weapon_Default` (zero references; its "default weapon when part omits one" description has no corresponding code) from `1.6/Defs/Combat/WeaponDefs.xml`. Confirmed before deletion: zero references across the whole repo (`.cs`/`.xml`/`.ps1`/`.py` and test projects) except own defName, and no fallback string pointing to them in code. Weapon Defs 8 → 6, `validate_config.py` passed (78 defs).
- **E10 (`MissileFlightSim` visibility) left unchanged**: Actual isolation is unbroken (production assembly has no `ProjectReference` to it, 0 references in production code); changing to `internal` + `InternalsVisibleTo` has only formal value.
- **E13/E14 are corrections to the review doc itself** (Gooding constant is at L32, second loop at L414–447; `CelestialBodyManager` also relocated the orthonormal basis cache in the same batch) → recorded in this plan, **historical doc left untouched** (review original is a point-in-time snapshot; editing it tampers with the record).

**Remaining in plan**: Batch F (logged as won't-do). Two registered gaps: A0-7 orbit-keeping implementation path has no standalone in-game assertion; single-warhead segment cadence is only backed by probe "no alarm".

**Out-of-batch addition: performance backlog items 24/25 landed (2026-09-14)** — these two came from "Additional entries" in `Performance-Optimization-Todo-20260909.md`, outside batches A–F of this review, picked off by the user at wrap-up:
- **Item 24 (local-frame body position/velocity uncached)**: Added `(bodyId,tick)` cache to `GetBodyLocalPosition/Velocity` (matching item 8's world-frame cache), invalidated alongside save loads in `EnsureInitialized()`. Also folded the inline **duplicate phase formula** in world-frame recursion into `...Core` (copies 4 → 1). New probe **㉔**: hit/miss + shadow comparison recomputing without cache on hits (tolerance 0).
- **Item 25 (missing per-physics-step wall clock)**: New probe **㉖** — whole step (`UpdateAllMovements`) average/slowest µs/step, plus standalone "group gravity field" segment (`CollectSystemSources + FieldAccelJerk`, timed **only at physics-step call sites**, `timeSegment:true`). This was the only blind spot preventing before/after comparison in the "did it regress" check; readings are **observational only, excluded from PASS/FAIL**.
- Post-landing: `tools/test-all.ps1` ALL GREEN 8/8 (pure tests 95/95, integration 80/80, committed DLL rebuilt by script → `DEE19494…`). **In-game readings pending** (㉔ hit/miss should be ≈ groupCount−1; ㉖ will report µs/step).

**⚠️ Same-round follow-up: ㉔ caught a real race condition, fixed (2026-09-14)** — The first version of the local cache used `Dictionary<int,(double tick, DVector3 v)>`; **a 32-byte value-type tuple copies field-by-field ⇒ non-atomic writes**, and group physics runs in `Parallel.For`, so readers could see a **torn value** with "new tick + old position components". Occurred 3 times in-game (Moon, t=509.033/525.100/526.800, Δ=5.3/15.8/31.5 m), all caught by ㉔ shadow comparison; **the PASS verdict had printed before they occurred**, while `TotalMismatches` is a hard metric — if printed later it would have been FAIL. Proof it was tearing (not wrong math): a cache hit requires **bitwise-equal** tick, and the formula is a pure function of `(bodyId, tick)`. **Offline repro**: same load against old code = 6.56M hits / **1585 tears**; new code = **168.7M hits / 0**.
Fix: extracted pure type `Base/Orbital/BodySampleCache.cs` (**immutable reference sample + atomic slot write**; slots indexed by array rather than dictionary key ⇒ **zero dictionary writes** during concurrency), replaced all 4 caches (world/local × pos/vel), combined position and velocity into one sample; simultaneously fixed `CelestialBodyDef.EnsureOrbitFrame`'s "set flag before computing values" race (PERF-3 leftover: concurrent first use could read `(0,0,0)` basis vectors). Added pure tests `BodySampleCacheTests` (3 cases hammering the production type directly).
All green: pure tests **98/98**, integration 80/80, warnings 561 = baseline. **Confirmed in-game (same-day rerun): ㉔ shadow comparison 182,796 checks, 0 mismatches** (was 3 tears on the same flow), hit/miss 8.0:1 → **13.9:1**. Final DLL `40B2AD61…` (also added spike locator: slowest step logs step index + real tick).
First **in-game readings** for ㉖ (8/8 round): summary `avg=199.2µs/step slowest=6859.7µs | gravity field segment=17.0µs/step 8.5% (14.8 segs/step)`; at 3805 steps / more groups `avg=288.1µs/step slowest=7091.0µs | gravity segment 29.1µs/step 10.1%`. Slowest step ≈ 29× average (spike hidden by average) — see Item 25 of `Performance-Optimization-Todo` for details and interpretation.

---

> **Engineering constraint (clarified by user 2026-09-14)**: This mod is **in active development; old-save compatibility is completely out of scope**. Therefore:
> ① Scribed fields may be freely added/removed/renamed/re-semantized — **no seeding (migration), no legacy-format fallback reads, no repair scans**;
> ② Serialization representations may be wholly replaced (e.g., swapping "scan max+1" for a persistent counter needs no "seed if counter missing" fallback);
> ③ Any logic added solely for old-save compatibility is to be deleted — `SpaceEntityGroup.ExposeData:965-979` load-time repair and the `ConstellationGameComp.cs:268` "don't serialize counter" rationale are both eligible for simplification;
> ④ Accordingly, "save compatibility" in review §4 "Uncovered Items" is **no longer in scope**.

---

#### 0. Verification Conclusion Summary

The review report is high quality overall: exact counts (424 lines, 12 `#if DEBUG`, 7 Harmony patches, 2974 lines / 68 methods, 18+1 test methods) all match. However, judged by "can we act on it as written?", items split into three buckets:

- **Wrong — do not apply as written: 4 items** (see §11)
- **Under-rated — upgrade severity: 3 items** (warhead gravity is a live call site, debug window is player-reachable, `#if DEBUG` actually works)
- **Missed by review — newly added here: 6 items** (see §12)

**Two previously undocumented facts directly changed the remediation plan:**

1. `CombatGrid.ComputeProjectileGravity` **has a live call site** (`CombatManager.cs:358`), while `DesignNotes/TODO.md` logged it as "no call sites / dead code" — that record is wrong.
2. `SpaceGameComp.entities` registry **leaks**: when a missile leaves a group, it only calls `group.RemoveEntity` and never `UnregisterEntity` (`AutonomousVehicleManager.cs:752` vs `SpaceGameComp.cs:277`, where the latter has only one call site, `DestroyGroup:381`).

---

#### 1. Three Overarching Principles

All debates in this round converged on three principles that future PRs should use as tie-breakers:

**Principle 1: Each fact may have only one source; display sites reference it and never copy it.**
The `deadband` 0.5/1.0 drift is the cautionary tale — `MissileGuidanceParams.CreateDefault()` was a parallel copy of Def defaults, and copies inevitably drift. This principle covers A1/A3/A4/A5/E1 at once.

**Principle 2: Gravity may only have one implementation: `NBodyIntegrator`.**
Right now preview (`ManeuverPlanner`) and physics step (`ComputeGroupPhysics`) give two different answers to the same question — another instance of "multiple copies of one fact". After A0, both share one source.

**Principle 3: Physics before regression.**
Changes that alter trajectories must land first, followed by one full in-game regression pass. Confirmed: A0 (lunar group trajectories) and A2 (warhead trajectories) change physics; A1 fixed by "tests follow Def" **does not change physics**; A5 (propellant deduction split) **leaves group-level trajectory unchanged** (`GetPropellantMass` sums across all entities, `BuildNetworks` reads `massFlow` not reserves), affecting only per-unit leftover distribution after separation.

---

#### 2. Batch A: Root Fix for Gravity and Conventions

##### A0 — Remove "orbiting body" parameter from gravity integration (done 2026-09-14; prerequisite for other A items)

**Target shape**: Propagate uniformly in the **system frame** (centered/pinned on the root planet/star), summing over **all bodies** in the system; integration function signature has no `primaryBody`.

**Why this is viable and better** (derived): Full summation in the system frame is **mathematically equivalent** to "child-body frame + explicit tidal term". Because the Moon's Keplerian motion is given (`r_m″ = −μ_e·r_m/r_m³`), substituting `ρ = r − r_m` automatically yields the indirect term:

```
ρ″ = −μ_m·ρ/ρ³ + μ_e·[ r_m/r_m³ − (r_m+ρ)/|r_m+ρ|³ ]
```

So the missing 0.56% Earth tidal term in the lunar frame is **automatically restored with zero special-case code**.

| Item | Content |
| --- | --- |
| A0-1 | Core integrator takes pure data: `(pos, vel, bodies, out acc, out jerk)`, where `bodies` = list of `(pos, vel, μ)` for the system. Remove `primaryBody` and the whitelist tied to it |
| A0-2 | **Bonus architectural payoff**: Core can leave `#if !PURE_MATH` (currently forced at `NBodyIntegrator.cs:77` because it consumes `CelestialBodyDef`/`CelestialBodyManager` directly) → **multi-body gravity enters pure unit tests for the first time** |
| A0-3 | Add "system-frame position/velocity of all bodies in this system" to `CelestialBodyManager` (nested moons accumulate along parent chain; `GetBodyLocalPosition` is relative to parent; reuse `GetChildrenOf`) |
| A0-4 | `ComputeGroupPhysics` (`SpaceGameComp.cs:995-1072`) removes `bodyType != Planet` branch (`:1001`) and `primaryBody` lookup; coordinates are always system frame |
| A0-5 | `ManeuverPlanner.cs:475-497` removes manual parent perturbation and calls the same field → eliminates preview/physics divergence (that ~224 km naive full-sum error) |
| A0-6 | Update matching call site in `TimeScaleManager.cs:349` |
| A0-7 | `orbitKeepingWhitelist`: **target semantics unchanged** ("whitelist of body IDs NOT canceled", `SpaceEntityGroup.cs:114`), just wire implementation to the new field. **Keep separate; do not mix into A0-4**. See "Orbit-Keeping Semantics" below |
| A0-8 | Add pure tests: frame equivalence, lunar orbit "system-frame propagation ≡ lunar-frame + tide", energy/momentum conservation |

**Acceptance**: Numbers for Earth-centered groups **must match pre-change exactly** (already computes Earth+Moon full sum); lunar-centered group orbits update to correct physics; preview matches physics trajectory.

**Boundaries (do not over-extend)**:
- `IsCircularOrbit`'s analytical solution inherently needs a center (`circularCentralBodyId`) — "no orbiting-body param" applies only to **gravity integration**, not circular-orbit analytics.
- Deep-space groups with `CelestialBodyId = -1` still receive no gravity field (same as today, not introduced here).
- Solar term (solar tide, 1.4% near Earth): **out of scope for PFL** (user ruling 2026-09-14, see §10).

**Orbit-Keeping Semantics (A0-7, unchanged semantics, watch the implementation trap)**

Whitelist semantics remain "bodies **not** canceled" (`SpaceEntityGroup.cs:114`; `MultiBodyAccelJerk` reads it as "include" and `ComputeOrbitKeepingDvRate` reads it as "amount to cancel" — they were **never contradictory**). Two things change once the field grows, with one subtle pitfall:

- **What changes**: A lunar-frame group's field now includes Earth, while the whitelist typically contains only `{its central body}` (`OrbitTransferPlanner.cs:340`, `RendezvousPlanner.cs:625,670`) → Earth falls outside the whitelist, so **orbit-keeping dV cost in lunar orbit goes from 0 to non-zero**. That is correct physics under the new model (maintaining a pure two-body lunar orbit requires canceling Earth's perturbation), though it affects lunar mission fuel budgets.
- **Pitfall**: What must be canceled is not "that term itself", but **(total field − planned two-body acceleration)**. In the old model the two were coincidentally equivalent (field = reference body + children, and the reference body didn't accelerate in the root domain); in the new model lunar frame they are NOT — naively canceling Earth's **full** contribution leaves a uniform 0.031 m/s² residual in the system frame, mirroring the 224 km trap in §5 N5. Equivalently: cancel only the **tidal part** of Earth's contribution.
- **Acceptance probe**: See §8.4 item 12 (assert "bounded deviation from planned orbit" on a group with orbit keeping enabled; distinguishes both implementations).

##### A1 — Consolidate guidance params to a single source (done 2026-09-14)

**Problem**: `MissileGuidanceParams.CreateDefault()` is a parallel copy of Def defaults and already drifted in two places.
**Evidence**: `MissileDef.cs:131` deadband=0.5 / `MissileGuidanceCore.cs:45` deadband=1.0; `MissileDef.cs:132` lateralAccel=`thrust/wetMass` (≈80.08) / `MissileGuidanceCore.cs:46` lateralAccel=83.0 (hard-coded). `boostMax` is 600 in both ✅.
**Ruling**: **0.5 is the intended value; 1.0 is drift residue** — sibling launch guidance `LaunchGuidanceCore.cs:46` and `RocketLaunchController.cs:17,63` both use 0.5 from a single self-consistent source; only missiles split.
**Change**: Pure core holds one `Defaults`; `MissileDef.GuidanceParams` overrides only fields that genuinely differ; delete `CreateDefault()`.
**Acceptance**: `MissileGuidanceCoreTests` all green with a single parameter source.
**Changes physics?**: **No** (tests follow Def, Def untouched). Does not invalidate pending in-game regression.

##### A2 — Wire warheads into the post-A0 gravity field (done 2026-09-14, incl. segment `baseTick` bug fix)

**Problem**: `CombatGrid.ComputeProjectileGravity` (`CombatGrid.cs:520-546`) subtracts absolute `GetBodyWorldPosition` from planet-relative `posMeters`. `r` gains a spurious absolute planet position vector (Earth = 1.2e8 m). The `systemBodyId` parameter is **completely unused** in the function body — no frame concept exists structurally.
**Decisive corroboration**: `PFView/MainTabWindow_PFView.cs:935` rendering code notes "projectile position is planet-relative; rendering converts to absolute (add parent planet world offset)", directly contradicting the method's assumption.
**Quantified** (at 5e6 m from Earth center): solar term computes as 800 m/s² (should be 1.39), Earth term as 0.0139 m/s² (should be 8) — net effect ≈ pulled by a central gravity with GM=2e16 (100× real Earth) while real gravity virtually vanishes.
**Why it didn't blow up sooner**: Warheads spawn at the impact point and usually get destroyed by `HandleWarheadImpact` in the same step before integrating; only **missed** warheads (120 s lifetime) accumulate it.
**Change**:
- Warheads query A0's field via `systemBodyId` (`systemBodyId` = `GetReferenceFrameId` = root planet/star = **system identifier**, already the right usage, no field swap needed).
- Fixed **2 physics-second** propagation segment + intra-segment cubic Taylor polynomial interpolation (stores pos/vel/acc/jerk + segment start time; `activeProjectiles` is not serialized → zero save burden).
- **Segment length must be time-scale independent**: `ComputeGroupPhysics`'s `dtSeconds` is the physics step (Combat 1/60, Normal 1, Fast 8); reusing it would vary trajectories by speed tier — project already learned this lesson (see `UpdateProjectiles` comment on `physicsTick` delta).
- Delete `ComputeProjectileGravity`.
**Acceptance**: Add a "missed warhead" observation scenario (misses, lives out lifetime) and verify it genuinely curves around Earth into a decaying trajectory. **Currently zero scenarios cover this path** — the root reason this bug hid so long.
**Changes physics?**: **Yes**, goes into regression batch.

##### A3 — UI spacing calls the same function (done 2026-09-14)

**Problem**: UI hard-coded `Mathf.Min(2000f, 10000f / (n-1))` (`CompMissileLauncher.cs:640-641`), decoupled from real launches calling `MissileVolleyMath.ComputeSpacing` (`MissileGuidanceCore.cs:219-226`, passed Def's `arraySideLimitMeters`=16000 via `CombatManager.cs:2038-2040`).
**Impact**: At n=8, real spacing is 2000 m while UI showed 1429 m; text "(≤10km)" also contradicted the 16km cap (leftover from before the 2026-09-08 geometry revision).
**Change (done)**: `Window_VolleyCountSlider` now calls `MissileVolleyMath.ComputeSpacing`, with **parameters supplied by the `MissileDef` resolved from the weapon Def** (no longer copied into UI); deleted hard-coded values.
**Extra finding**: `min(2000, 10000/(n−1))` was not a casual hard-code — it **was the deprecated old geometry (10km leader cap)**; pure test `Volley_SpacingBeyondBlastRadius_NoKicks_AllHit` already proved that geometry crushes spacing inside blast radius and causes trailing missiles to get blown up by siblings. The UI was displaying the **pre-bugfix number**, worse than merely misleading.
**Acceptance**: n=8 now shows 2000 m (actual), old UI showed 1429 m.

##### A4 — Single source of truth for volley cap (done 2026-09-14)

**Problem**: Literal `8` appeared in 4 places (`CompMissileLauncher.cs:66,74,610` + `CombatManager.cs:19`); `MaxVolleyCount` was `private const` and unusable externally; stale docs at `CompMissileLauncher.cs:41,604` said "1..32" while implementation is 1..8.
**Note**: Review criticized `:63`'s cross-reference comment as "lying", which was overstated — what actually contradicted code were the two "1..32" docs.
**Change (done)**: Made `CombatManager.MaxVolleyCount` `public const` (with "single source" doc); both `Min/Clamp(…, 8)` in `CompMissileLauncher` and `Window_VolleyCountSlider.MaxN` reference it; updated both stale "1..32" docs and Gizmo text.

##### A5 — Replace ID allocator mechanism + close entity unregister path (done 2026-09-14)

**A5a | Allocator** (original review item)
**Fact ruling** (original intent unrecoverable, adjudicated from code): `entities` is the authoritative superset — `RegisterEntity` writes both `entities` and group (`SpaceGameComp.cs:258-261`), whereas `AVM.RemoveMissileEntity` only calls `group.RemoveEntity` (`AutonomousVehicleManager.cs:752`). Therefore:
- `AllocEntityId` (scans `entities.Keys`, `SpaceGameComp.cs:426`) is **the correct one of the two**;
- The three `GetNextEntityId` copies (`LaunchService.cs:527`, `DebugShipSpawner.cs:175`, `MainTabWindow_PFView.cs:1549`) scan "entityIds inside groups", **under-estimating** and potentially returning the same ID as a lingering zombie entity → `RegisterEntity` rejected ("already registered") → new entity sits in group but not registry → `GetEntityById` returns the zombie (wrong mass/fuel/propulsion).
**Root fix (done 2026-09-14)**: Don't "pick one implementation" — replace the **derived state** "scan max+1" with **persistent monotonic counters** (`Scribe_Values`) and unify group/entity allocation entry points. **No old-save compatibility burden → no "seed if counter missing" migration logic** (see top engineering constraint). **Also eliminates "ID reuse after deleting max ID"** (which could affect warhead `sourceGroupId` immunity and AVM `targetGroupId` tracking). Deleted all three copies.
**Unified alongside (done)**: `ConstellationGameComp`'s constellation ID was also "scan max+1 (unserialized counter)" — converted to persistent monotonic counter. The whole project now has one ID allocation rule.
**Three copies deleted**: `GetNextGroupId/GetNextEntityId` in `DebugShipSpawner` / `LaunchService` / `MainTabWindow_PFView` (54 lines total) all redirected to `Alloc*`.
**Acceptance**: After rerunning acceptance, ㉓ `ID reuse observation` should drop from 1–21 to **0** (probe built in).

**A5b | Entity registry leak** (**missed by review, newly added here**)
**Evidence chain**: `RegisterEntity:261` writes → `UnregisterEntity` has only one call site repo-wide, `DestroyGroup:381` (`:277` is the sole deletion) → missile death goes through `RemoveMissileEntity` (removes from group only) + later `DestroyGroup`, which iterates **remaining** entityIds (`:378`) → removed entities are **never unregistered**. No cleanup scan exists; `entities` is serialized with `LookMode.Deep` (`:2679`) → leaked entities accumulate.
**Why it didn't blow up sooner**: AVM's `aimEntityId` (`AutonomousVehicleManager.cs:81-85`) checks liveness via `group.ContainsEntity` rather than `GetEntityById == null` — the author knew entities linger. So this is **unreclaimed retention**, not an immediate crash.
**Change (done 2026-09-14)**: `AVM.RemoveMissileEntity` now calls `spaceGame.UnregisterEntity(deadEntity)` on group departure (separation path "moves groups" rather than "dies", left untouched ✅).
**Acceptance (new probe ㉕)**: `SpaceGameComp.ProbeEntityRegistryConsistency` asserts every 600 ticks that `entities` == union of entityIds across all live groups; extras are leaks → `Mismatch` → counted in hard metrics (`EntityRegistryLeaks`). **Independently rate-limited**: log summaries are silenced during acceptance, so it cannot hang off the summary hook.
**No old-save compatibility burden → no "repair zombie entities in historical saves" scan**; only fix the producer.
**Acceptance**: Every N ticks assert `entities.Count` == deduplicated union of group `entityIds` (§8.4 item 8, permanent guard).
**Changes physics?**: No.

##### A6 — Consolidate coordinate-frame convention to one authoritative doc (done 2026-09-14)

**Approach**: Put the single authoritative source on the **most frequently misused API** — the doc block of `CelestialBodyManager.GetBodyWorldPosition`, spelling out which APIs supply each of the three frames (system / body-local / absolute), what each is used for, and "cross-frame operations require explicit conversion", citing both prior incidents (2026-09-10 constellation anchor, 2026-09-14 warhead gravity).
Three scattered warnings (`ConstellationGameComp`, `ConstellationCore`, `ConstellationSelfTest`) were converted to **cross-references** to that doc block; also fixed a stale mention of `ComputeProjectileGravity` in that file (deleted by A2).

---

#### 3. Batch B: Stop-the-Bleeding Real Defects (No Arch Changes) (done 2026-09-14)

| # | Problem | Evidence | Change |
| --- | --- | --- | --- |
| B1 | Mutating underlying HashSet inside `foreach (int entityId in group.GetEntityIds())`, safe only because `return true` follows immediately | `CombatManager.cs:542-549`; `GetEntityIds` returns backing reference (`SpaceEntityGroup.cs:310`) | Snapshot first, or `break` before intercept branch. **Note**: `AVM:386` already snapshots with `new List<int>(...)` — established pattern |
| B2 | 7 Harmony patches in static constructor with no try/catch | `SpaceGroupVisualManager.cs:13,104,106-123` (7 Patches, 2 transpilers) | Wrap in try/catch + `Log.Error`. **Review's impact claim is wrong**: RimWorld's `StaticConstructorOnStartupUtility.CallAll()` catches per type independently; real impact is **subsequent patches silently skipped + poisoned type**, causing `LaunchService.cs:129` call site to throw `TypeInitializationException` |
| B3 | Silent fallback on missing Def | `CompMissileLauncher.cs:161` (`100000f`), `CombatManager.cs:2413-2415` (`1000/500/1e9`) | Log `Log.Error` + abort instead of masking config errors |
| B4 | Redundant per-frame evaluation on player-reachable path | `Window_MissileControl.cs:235` (`cm` re-calls `GetComponent` every access), `:100` always-true null check | Cache `cm`, delete redundant null check. **Note**: this window is **not dev-only** — opened by buildable building `PF_Building_MissileLauncher` Gizmo (`CompMissileLauncher.cs:535-541`), `Buildings_Turrets.xml:112-145` steel 800, no research prerequisite. Same for `CompSteeringConsole.cs:43-49` |

---

#### 4. Batch C: Test Strengthening (done 2026-09-14, pure tests 89→95)

**Depends on A1** (only add tests after parameter conventions align, otherwise tests still run on wrong params).

| # | Content | Evidence |
| --- | --- | --- |
| C1 | **Out-of-envelope negative test** (highest value): currently an "always hits" bug would still pass | `MissileGuidanceCoreTests.cs:109-125` actively skips `l > 0.8·(r/c)·lateralAccel` combinations, asserting neither hit nor miss/abort; no unreachable negative test anywhere in repo |
| C2 | Add **lower bound** on `closingDemand` | `:54-57` only checks `Assert.True(step.closingDemand < 200.0)`; 0 or negative passes (comment's expected ~130 isn't asserted) |
| C3 | Edge cases: `targetRadius==0`, `pos==aimPoint` (`dist < 1e-9` early-exit branch) | `MissileGuidanceCore.cs:137`; `lateral==0` is **already exercised by two cases** (`:76-89`, `:92-102`), no need to add |
| C4 | Constellations: `radius=0`, large N (100) indexing regression, `Remove→Add` round-trip | `ConstellationCoreTests.cs`; index is `(groupId, cid)` pair key and `Add` coexists without overwrite (`ConstellationCore.cs:85-101`), low risk but regression net has gaps |
| C5 | Pure multi-body gravity tests for A0 (per A0-8) | See A0-8 |

---

#### 5. Batch D: Artifacts & Workflows (done 2026-09-14)

| # | Problem | Evidence | Change |
| --- | --- | --- | --- |
| D1 | `Window_MissileControl` / `Window_Steering` are player UI but live in `Base/Debug/` | See B4 | Move out of `Base/Debug/`, or explicitly accept player-UI status and adjust convention |
| D2 | **`test-all.ps1` overwrites Debug DLL into tracked `1.6/Assemblies/` mid-run** | csproj `OutputPath` shared by both configs; script `:13-17`, `:192-197` | Put Debug build in a separate output dir. Interruption dirties the repo and turns CI hash check red |
| D3 | `test-all.ps1` is not invoked by `ci.yml` (two parallel implementations that drift) | `ci.yml` duplicates inline (`:37-92`), lacks warning count & `-WarningDiff` | Have CI invoke the script, or clarify division of responsibility |
| D4 | Two mild false greens in `test-all.ps1` | `:152-162` (missing python logged as PASS), `:105-107` (warning count silently falls back to 0) | Low priority |
| D5 | No compile isolation for Debug/probe code | `PerfProbe.cs` (424 lines, `:27` `Enabled=false`), `PerfAcceptanceRunner.cs` (406 lines, `:38` `stage=Idle`), `ConstellationSelfTest.cs` | **Low priority, and characterization needs correction**: `#if DEBUG` **is effective isolation** in this repo (Release does not define DEBUG; 0 hits for DEBUG-only literals in committed DLL). The truth is the 16 files under `Base/Debug/` **were never isolated**. `PerfProbe` call sites are wrapped in `if (PerfProbe.Enabled)`, so **overhead is zero**; isolation only helps artifact size / attack surface |

---

#### 6. Batch E: Docs & Stale Comment Cleanup (done 2026-09-14)

| # | Location | Content |
| --- | --- | --- |
| E1 | `DesignNotes/Constellation-Networking-Design-20260828.md:33,245` | Claims "24 cases", actual is 18 `[Fact]` + 1 `[Theory]` (4 `[InlineData]`) = 19 methods / **22 execution cases** |
| E2 | `CompMissileLauncher.cs:41,604` | "1..32 continuously adjustable" → 1..8 (see A4) |
| E3 | `AutonomousVehicleManager.cs:649` | Says "mini flight sim iteration in pure tests (33 cases)", actual is 16 `[Fact]` |
| E4 | `DesignNotes/TODO.md` (2026-09-10 entry) | Logs `ComputeProjectileGravity` as "no call sites / dead code" — **wrong**, `CombatManager.cs:358` is a live call site; method name `ComputeGravityAccel` does not exist anywhere in repo |
| E5 | `DebugShipSpawner.cs:13` | Claims `PF_ShipDeployer` retains a Gizmo as compatibility entry — `comps` appears 0 times in `PFdebug.xml`; entry **no longer exists** |
| E6 | `PerfAcceptanceRunner.cs:18-22` | Stage doc calls stage 2 `SpawnMissileImpactTest`, whereas `EnterStage(Stage.MergedBurn)` actually calls `SpawnVolleyImpactTest` (`:142`) |
| E7 | `CombatManager.cs:149-150`, `SpaceGameComp.cs:701-702` | Comment says "component tick order = AVM → SpaceGameComp → CombatManager"; alphabetically by full name `CombatManager` precedes `SpaceGameComp`, parenthetical was reversed |
| E8 | `MissileFlightSim.cs:282` | `DVector3.zero * dt` dead code (leftover after extracting `tVel`); compare correct code at `:203` |
| E9 | Orphan WeaponDefs | `PF_Weapon_Cannon` (only weapon in XML with `affectedByGravity=true`, **zero references** — building `PF_Building_Turret_Cannon` actually mounts `PF_Weapon_ProjectileCannon`, `Buildings_Turrets.xml:35`), `PF_Weapon_Default` (zero references). Leaving them misleads the next person grepping `affectedByGravity` into thinking gravity projectiles are active |
| E10 | `MissileFlightSim.cs` type visibility | All three types are public; production csproj has no `ProjectReference` and 0 refs in production code → isolation is **not actually broken**, only theoretical risk |
| E11 | `DebugShipSpawner.cs:202` + `BoardingTestScenarios.cs:206` | `DateTime.Now.Millisecond` seeds initial phase, non-reproducible (**two sites**; review only noted one); does not affect automated test determinism |
| E12 | `CombatManager.cs:820` | Misaligned closing brace (`{` at line 807 has 16 spaces, `}` at line 820 has 20 spaces), obscuring `if (missileGroup...)` block boundary |
| E13 | `Gooding.cs` §2.1 location | Review's `:362-380` range missed: `MAX_SERIES_ITER=200` is at `:32`, second loop's rate-limit/throw is at `:414-447`. Body citations `:373,439` are accurate |
| E14 | `CelestialBodyManager` §2.1 description | "Only changed cache query style" is incomplete: same diff batch also cached orthonormal basis (5 sites switched to `body.GetOrbitFrame()`, deleted private `GetOrbitFrame`) — i.e., the review's own PERF-2 |
| E15 | **Logic existing solely for old-save compatibility → delete** (per top engineering constraint ③) | Load-time whitelist repair branch in `SpaceEntityGroup.ExposeData:965-979` (`LoadingVars && HasOrbitKeeping && whitelist == null` → `new HashSet`); rationale "don't serialize counter" at `ConstellationGameComp.cs:268`. Both assumed reading old saves, which is no longer a constraint |

---

#### 7. Batch F: Logged as Won't-Do (with Rationale)

| # | Content | Reason for Not Doing |
| --- | --- | --- |
| F1 | Type-level frame tag for `DVector3` | High cost (changes hundreds of signatures). Of 4 non-rendering `GetBodyWorldPosition` call sites repo-wide, 3 are correct (`ManeuverPlanner.cs:478-480`, `GetSurfaceState.cs:176`); discipline largely holds, with only `CombatGrid.cs:537` violating. After A0/A2/A6 there are two good templates |
| F2 | Split `CombatManager` god class | Quantified: 2974 lines / 68 methods / 6 responsibility blocks (11.1%, 12.3%, 23.3%, 13.8%, 24.6%, 15.0%); no single block exceeds half. Block E (missiles, 732 lines / 24.6%) is a clean extraction boundary, but **wait until this regression round completes** |
| F3 | Rename `AutonomousVehicleManager` | Class doc (`:11-17`) explicitly declares "missiles/drones" and "Drone profile deferred" — deliberate naming-ahead, not hidden debt |
| F4 | `GameComponentRef` doesn't cache misses | Class comment `:10` states this is **intentional design**, matching existing `Get*` helpers. Only degrades to uncached in the config-error case where a component is permanently absent from the `Game` |
| F5 | O(n)/O(k²) in `ConstellationGameComp` | `GetConstellation:201-207` is linear and `affected.Contains:245` is O(k²). Design doc's "<50 members" limits **members per constellation** (= k on deletion); total constellation count is unbounded but tiny in practice. Revisit if >100 |
| F6 | Move balance params into Defs | Review listed 10 magic numbers; checking each leaves **only 4 genuinely worthwhile**: `MaxVolleyCount` (see A4), `blastRadius*1.2f` min spacing (`CombatManager.cs:2040`), `0.05f` volley jitter (`:2080`), `5.0` muzzle offset (`:2163`). Others: 60 at `:1188-1189` is pure visual, 1.2 at `:1859` duplicates `:2040` (diagnostics), `:2413-2415` is error fallback (see B3), 0.5 at `:2562` is magnitude clamp |
| F7 | "Exact duplicate" manual ID allocators in `LaunchService`/`DebugShipSpawner` | Three copies exist (review missed `MainTabWindow_PFView.cs:1541`), but they are **not drop-in equivalent** (scan in-group entities vs entity table) — unified under A5a |
| F8 | Solar tidal term (1.4% near Earth) | **Out of scope for PFL** (user ruling 2026-09-14, see §10). Physics is clear and implementation site is unique (`NBodyIntegrator`); deferred to full PF |
| F9 | Constellation private `AnchorWorldPosition` shares name with pure function | Same semantics (private version resolves layer/tile/radius/frame offset then delegates to pure version, `ConstellationGameComp.cs:531-534`); readability only |

---

#### 8. Probe Placement Strategy

##### 8.1 Why Probes Are Required Instead of "Eyeballing In-Game"

This batch contains two fundamentally different kinds of changes, neither visible to the naked eye:

- **Equivalence** (A0 Earth domain, A5 propellant): asserts "numbers must not change". A 0.1% shift cannot be spotted visually — requires machine bitwise comparison.
- **Behavior change** (A0 lunar domain, A2 missed warhead): asserts "must shift by a specific order of magnitude". Seeing "it moved" is meaningless; needs a metric that **distinguishes three implementations**.

The project already has two matching mechanisms — **don't reinvent the wheel**:

| Mechanism | Existing Template | Best For |
| --- | --- | --- |
| **Shadow check** (`PerfProbe`) | 5 instances: `GameComponentRef.cs:37` (cache vs lookup), `SpaceEntity.cs:122` (rotation inverse), `SpaceGameComp.cs:2572` (aggregator reuse vs rebuild), `CombatManager.cs:1231,1365` (grid candidates vs old full scan) | Old & new implementations coexist; compare results, count mismatches |
| **Self-test assertions** (`ConstellationSelfTest`) | Build scenario + `Check(cond, label)` + print N/N at end (currently 32/32) | Only new behavior exists; no comparable baseline |

Note existing convention for shadow checks: **the old implementation is kept permanently behind a probe toggle as reference** (e.g., `ExplOldScanCandidates` still retains the full-field scan for comparison). This is not dead code; it is acceptance infrastructure.

##### 8.2 Three Placement Rules

1. **Use shadows where diffing is possible, assertions where not.** Both old & new exist → shadow; only new → assertion.
2. **Shadows must be domain-partitioned and allow "unequal where it should be unequal"** (see trap in 8.3).
3. **Probes only count, rate-limit prints, and never alter tested behavior.** Follow `ShouldShadowXxx()` throttling (every 64/256 calls) + `Mismatch`/`Note` + 300-tick summary (`SummaryIntervalTicks`); all gated behind `PerfProbe.Enabled` / `ShadowChecks` for zero overhead and zero side effects when off.

##### 8.3 Trap: A0's Shadow Cannot Assert "Equal Everywhere"

A0's assertion is **domain-split**, with opposite expectations:

- `CelestialBodyId == root planet` (Earth domain) → old & new **must be bitwise equal** (same bodies, same math, just fewer params). This mismatch must stay 0.
- `CelestialBodyId == child body` (lunar domain) → old & new **must differ**, with difference matching predicted magnitude.

**Writing the shadow as "equal everywhere" would make A0 look green in the lunar domain when it isn't actually working** — the same class of false positive the review criticized in tests (like C1's out-of-envelope negative test). Lunar domain must explicitly assert `!equal` and log a sample delta.

##### 8.4 Placement List

| # | Item | Type | Location | Asserted Quantity | Expected / Alarm Condition |
| --- | --- | --- | --- | --- | --- |
| 1 | A0 Earth domain | Shadow | `ComputeGroupPhysics` integration (`SpaceGameComp.cs:995-1072`) | acc/jerk old == new | **mismatch == 0**; alarm if ≠0. **Keep permanently** (invariant) |
| 2 | A0 Lunar domain | Shadow · inverse assertion | Same | old ≠ new + delta magnitude | \|Δa\| ≈ **2.6e-3 m/s²** @1800km (0.56% of Moon's 0.459). **Keep during transition**, remove after verification |
| 3 | A0 trajectory criterion | Self-test assertion | Lunar-frame scenario | Actual trajectory vs `ManeuverPlanner` preview | **Three distinguishable states**: ~19 km radial oscillation = still "Moon only" (A0 inactive); ~224 km = wrong "lunar frame + full Earth"; **overlap = correct** |
| 4 | A2 transition shadow | Shadow | Warhead gravity eval site (after wiring field) | New field vs old `ComputeProjectileGravity` | Old ≈ **800 m/s² toward planet center**, new ≈ **8 m/s²**. Printing these two once visualizes both bug and fix. Remove when deleting old method |
| 5 | A2 frequency | Counter | Propagation segment rebuild site | Segment rebuilds / physics steps | ≈ **1/120** (Combat tier). Notably higher = segment length inactive ("recomputing too often") |
| 6 | A2 missed trajectory | Self-test assertion | New missed-warhead scenario | Lifetime; deviation from "gravity-free straight extrapolation" | Lifetime ≥ N s; deviation **monotonically grows** and **points toward planet center**; magnitude matches field integral. Pointing toward star/origin = frame still wrong |
| 7 | A5 group-level conservation | Shadow | `TryConsumePropellant` | **Group total** of sequential vs proportional deduction | Total **identically equal** (core claim of A5); per-unit distribution diff count > 0 is informational, not error |
| 8 | A5b entity consistency | Self-test assertion | Every N ticks | `entities.Count` vs deduplicated union of group `entityIds` | Must be **equal** in steady state; unequal = leak. **Permanent guard**, stronger than eyeballing counts |
| 9 | A5a allocator invariant | Self-test assertion | Inside `Alloc*` | Returned ID not in `entities`/`groups`; counter monotonically non-decreasing | Violation = ID collision — direct acceptance for A5a |
| 10 | A1 param consistency | **Pure test** (not in-game) | `GuidanceParams` | Def-derived vs single source field-by-field equal | After A1 deletes the copy, guard lives in pure tests |
| 11 | A0 multi-body gravity | **Pure test** | Pure core after A0-1 | Frame equivalence; "system-frame propagation ≡ lunar-frame + tide"; energy/momentum conservation | Per A0-8. Direct payoff of moving A0-1 out of `#if !PURE_MATH` |
| 12 | A0-7 orbit keeping | Self-test assertion | Group with orbit keeping on (lunar frame) | Deviation between actual position and **planned orbit** | Should stay **bounded** (drift rate ~0). Residual uniform drift at ~0.031 m/s² → canceling "that term" rather than "field − planned" (§2 pitfall). **Note: currently only isomorphic formula equivalence in battery; no standalone in-game assertion on implementation path (gap, see §9)** |
| 13 | A2 segment cadence | Counter · per-projectile per-time | Missed-warhead scenario (`SpawnMissedWarheadTest`) | Segment rebuilds per projectile vs flight seconds / segment length | ≈1×; >1.5×+4 = "recomputing too often" (segment length inactive). **Counting by steps varies 60× across speed tiers, so must measure in physics time** |
| 14 | A2 gravity curvature | Value criterion | Same | Actual deflection / ½·\|a\|·t² | Should be ≈1× (0.6–1.7): <1 = gravity not really applied / >>1 = wrong frame (old impl ~100× dominant term). Turns "warhead under real gravity" into a decidable number |

##### 8.5 What Does NOT Need Probes

- **A3/A4** (UI spacing, literals), **E items** (docs): visible or readable; probes add no value.
- **B1** (foreach snapshot): equivalent behavior after snapshotting; any bug throws `InvalidOperationException`, which is its own probe.
- **B3** (missing Def logs `Log.Error`): error path; log is the probe.
- **D2/D3** (build & CI): engineering verification, not in-game.

##### 8.6 Entry Points & Delivery

- **Shadows & counters → add to `PerfProbe`**: new counters (labeled `✗` anomaly / `normal, informational`) + `ShouldShadowXxx()` throttling + summary lines, toggled with the existing "Performance Probe" checkbox.
- **Scenario assertions → follow `ConstellationSelfTest` with a new "gravity self-test" class**: spawn lunar-frame group + missed warhead + allocator invariants + entity consistency, print N/N at end; add an action in `DebugTabMenu_PFL` using `AddAction(label, "00 验收", priority, action, labelGetter)` (official extension point, no Harmony patch needed).
- **Keep both mechanisms distinct**: shadows "run continuously, alarm when caught"; self-tests "spawn a scenario, emit one-shot verdict". Stuffing assertions into shadows spams every tick; stuffing counters into self-tests loses continuous visibility.
- **Compile isolation follows D5 conclusion**: do not make new probes "Debug-only to compile", otherwise every acceptance run would have to be repeated in Release (and Release doesn't define `DEBUG`, which is the very premise of `#if DEBUG` isolation).
- **Progress window + test item checkboxes (implemented 2026-09-14)**: `Window_PFLSelfTest` (`00 验收 → 自检进度窗口`) shows live overall progress bar, battery and per-stage status (not started / running / passed / uncovered / value-criterion failed / skipped), ㉑㉒ gravity readings, failure & uncovered lists, with direct start/abort buttons.
  Each row has a **checkbox** on the left (disabled while running), plus presets "Select All" / "Gravity-Only (battery + 6/7 + 7/7)" / "Skip Slow Stages (4/7 etc.)" — stage 4 "No-Map Collision" waits for ships to drift into contact and is the slowest.
  Checkbox changes take effect on the **next run**; coverage denominator equals "number of checked stages", unchecked stages count as "skipped" (neither passed nor uncovered).

---

#### 9. In-Game Regression Checklist

Run **once** after A0/A2 land, covering:

1. Earth terminal engagement (incl. volley swarm) — **expected identical to before**, confirming A0 did not perturb root-planet groups
2. Missed warhead behavior — **implemented 2026-09-14**: scenario `SpawnMissedWarheadTest` (geosynchronous circular-orbit warhead, no nearby targets, lives full 120 s), acceptance stage 8/8; criteria = segment rebuilds > 0 (interpolated segment flight exercised) + ㉔ curvature actual / ½\|a\|t² ≈ 1×. Menu: `05 场景 · 引力场(A0) → 漏靶弹头`
3. 1800 km lunar orbit insertion (test scenario noted in XML) + whether lunar group's actual trajectory matches `ManeuverPlanner` preview (A0-5 acceptance point)
4. Four existing pending scenarios: long-range 60km / 1.5km / swarm / collision during merge
5. `entities` count comparison before and after a large battle (A5b acceptance point)
6. Launch flow (`LaunchService`) — verify A5a ID allocator change + B2 static ctor guard
7. Group in lunar frame with **orbit keeping** enabled: verify deviation from planned orbit is bounded, plus dV consumption (A0-7 empirical calibration — expected lunar dV goes from 0 to non-zero; confirm magnitude and fuel budget are acceptable)

---

#### 10. Decision Log (All Decided, No Open Items)

**Decided**
- Intercept path `excludeGroupId` asymmetry (`CombatManager.cs:543` vs `:2341-2343`): **keep logic unchanged, document asymmetry and rationale in comment** ("no faction filter; friendly fire is gameplay")
- Anchor excluded from spatial index (`SpaceGameComp.cs:144`): **confirmed correct** — `ConstellationSelfTest.cs:148` itself asserts anchors are absent from the index, and `CompMissileLauncher.cs:160` explicitly skips them. Deep-space groups (`CelestialBodyId=-1`) are currently only constructed in `ConstellationSelfTest.cs:200`; no extra handling needed (see A0 boundaries)
- Guidance params direction: **tests follow Def (keep 0.5)**, physics unchanged
- Warhead gravity: **keep**, wired into multi-body gravity field per A2
- Gravity integration: **remove `primaryBody` param, unify on system-frame full summation** (A0)
- Do not reserve ship-to-ship weapon interfaces in PFL (`GetGroupWeapons` always empty, `InitializeGroupWeapons:1576` zero callers; spacecraft in PFL have only one part)
- **No old-save compatibility** (see top engineering constraint): logic existing solely for old saves is **eligible for deletion**, not preservation
- **`orbitKeepingWhitelist` semantics unchanged** ("whitelist of body IDs not canceled"): only rewire implementation to new field without redefining semantics. Watch two consequences of the larger field (lunar dV goes from 0 to non-zero; cancel target must be "field − planned", not "that term"), see §2 A0-7
- **Solar tidal term out of scope for PFL** (1.4% near Earth): field covers only bodies within the planet system; deferred to full PF
- Probe placement follows §8 (domain-split shadows, self-tests for verdicts, compile isolation follows D5)

**Real bug fixed (2026-09-14, caught by probe ㉔)**: A2 segment propagation **lost one step of motion per segment** —
at segment rebuild, `baseTick` used `physicsTickNow` while segment start state came from the "previous step", evaluating t=0 → position failed to advance for that step.
Impact: Combat tier (2 s seg = 120 steps) lost 0.83% speed; Normal tier (2 steps) lost **33%**.
Fix: on rebuild, `baseTick = proj.prevUpdatePhysicsTick` (the time the state actually belongs to).
Regression guards: pure tests `MissedWarhead_FreeFlightBend_MatchesHalfAtSquared` (ratio pinned to 0.99–1.01, <1 m diff vs exact circular orbit) + `TaylorSegment_MultiSegment_KeepsCircularOrbitExact` (still coincides after 200 s multi-segment).

**Known gaps (logged at 2026-09-14 wrap-up)**:
1. **A0-7 orbit-keeping implementation path** (whitelist decomposition in `ComputeOrbitKeepingCorrection`) only has isomorphic formula equivalence in the battery, no standalone in-game assertion; that path only runs during autopilot maneuvers (`OrbitTransferPlanner`/`RendezvousPlanner`).
2. **A2 "2-second segment cadence"** is covered by stage 8/8 (missed warhead), but only by one scenario; if segment length ever changes, sync `ProjectileGravitySegmentSeconds` and acceptance expectations.

**No open items**. A0-7's "field − planned" implementation and lunar dV budget shift are calibrated empirically via §8.4 item 12 probe + §9 item 7 regression.

---

#### 11. Appendix A: Review Items Ruled **Invalid** (Do Not Apply as Written)

| # | Original Review Item | Measured Verdict |
| --- | --- | --- |
| 1 | Missile WARN#3: `GetMyEntity()` lacks parent null check → clicking Gizmo when building is destroyed throws NRE | **Invalid**. `ThingComp.parent` is assigned once in `ThingWithComps.InitializeComps()`; no path in repo sets it null. Worst case is `parent.Map == null`, which is the very first guard in `GetMyEntity` (returns null → `TryFire` exits early). No reachable NRE. Suggested guards are unnecessary |
| 2 | Missile NOTE: `MissileFlightSim.cs:7-12` comment claiming "same convention as `SpaceGameComp` no-Map burn branch" is a simplified mirror (implying inaccurate docs) | **Invalid**. Line-by-line check: attitude rate `min(MaxAngularRate, error/dt)`, ignition threshold `DefaultThrustAlignCos` (=cos1.5°), RCS-only when misaligned, mass basis (dry mass = `HullMassComponent`), `a·dt` clamped by remaining dV — all match production. Only omitted items are production-specific network slice exhaustion prediction / `SuppressAutoBurnEnd` / `pendingImpulse`, which are **declared simplifications** |
| 3 | Perf WARN: `SpaceGroupVisualManager` static ctor failure would cause **entire mod to fail loading** | **Impact misjudged**. `StaticConstructorOnStartupUtility.CallAll()` catches per type independently and only calls `Log.Error` without rethrowing. Real impact is **subsequent patches silently skipped + poisoned type**, causing `LaunchService.cs:129` call site to throw `TypeInitializationException`. Fix is still needed (see B2), for a different reason |
| 4 | Constellation WARN: `sqrMagnitude < 1e-18` branch at `ConstellationCore.cs:63` is "handled but untested" | **Invalid and self-contradictory**. That branch checks degenerate `tileCenterDir`, and `ConstellationCoreTests.cs:126` (`AnchorWorldPosition_DegenerateDirection_FallsBackToBodyCenter`) tests it directly. Also: `radius=0` never enters that branch |

**3 under-rated items upgraded** (merged into A2/B4/D5): warhead gravity (rated harmless NOTE, actually live call site with 100× error); `Window_MissileControl` (assumed "dev-only, low risk", actually reachable via buildable building Gizmo); "release DLL contains unremovable debug code" (`#if DEBUG` verified **effectively isolating**; truth is `Base/Debug/` was never isolated).

---

#### 12. Appendix B: Findings Missed by Review, Added Here

| # | Finding | Location |
| --- | --- | --- |
| N1 | Entity registry leak (missiles leaving group never unregistered) | `AutonomousVehicleManager.cs:752` vs `SpaceGameComp.cs:277,381` → **A5b** |
| N2 | `GuidanceParams` divergence isn't just `deadband`; `lateralAccel` differs too (80.08 vs 83.0) | `MissileDef.cs:132` vs `MissileGuidanceCore.cs:46` → **A1** |
| N3 | `GetNextGroupId/GetNextEntityId` has **three** copies, and entity version uses a different data source from `AllocEntityId` (**not equivalent**; review's "switch to `Alloc*` and delete manual code" was wrong without first unifying semantics) | `LaunchService.cs:518-537`, `DebugShipSpawner.cs:167-184`, `MainTabWindow_PFView.cs:1541-1556` → **A5a** |
| N4 | `tools/test-all.ps1` isn't called by `ci.yml` (two parallel implementations) and overwrites Debug DLL into tracked dir mid-run | `tools/test-all.ps1`, `.github/workflows/ci.yml` → **D2/D3** |
| N5 | Asymmetric multi-body gravity model: lunar-frame groups only compute Moon while `ManeuverPlanner` preview adds Earth's **full** gravity (~224 km error); strictly, local frame should only add the tidal term | `SpaceGameComp.cs:1001` vs `ManeuverPlanner.cs:475-497` → **A0-4/A0-5** |
| N6 | Systemic stale-doc drift (beyond E1–E7): "33 cases" in `AutonomousVehicleManager.cs:649`, dead compat entry in `DebugShipSpawner.cs:13`, stage table in `PerfAcceptanceRunner` | See §6 |
