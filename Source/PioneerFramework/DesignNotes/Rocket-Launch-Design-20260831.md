> [English Translation](#english-translation)

---
design_type: design
created_at: 2026-08-31
---

# 先驱框架Lite（PFL）火箭发射与爬升段制导设计

> 创建日期：2026-08-31
> 定位：**天地往返的第一环**——火箭从地面发射台升空、爬升、入轨的完整链路。解决两个此前被"瞬移入轨"回避的问题：① 天地坐标系映射（发射台在地表，空间物理在惯性系）；② 行星自转（地表不是静止的，自转白送初速）。爬升段采用"持续引导 + 目标轨道收敛"控制律，重力转弯是涌现行为。
> 参照：跳帮系统（BoardingManager 专属持续引导 + 无 Map 实体全链）、F1 dV 体系（`IPropulsionSource` / `PropulsionData` / burn 缓释）、轨道物理全链（`BeginCircularize` 两段式圆轨化 / N 体自由飞行）。
>
> **状态标记**：⬜ 待办 ｜ 🔵 进行中 ｜ 🟡 待验证 ｜ ✅ 已完成 ｜ ⚪ 已废弃

---

## 0. 施工状态（2026-09-03 修订）

> **当前：经度方向全链已锚定并修复（2026-09-05，待游戏内验证）。RW 经度 0 = 世界 −z（正午太阳直射线），自转 = ECI 中 Ry(−ωt)，渲染互逆已对齐，控制律加 progradeSign=−1 顺行发射。入轨问题（高纬控制律 ~1900m/s 浪费）仍未解决。**

**✅ 本会话已修：经度方向全链锚定（2026-09-05 问题①续2，用户"经度还是没对上"→ 先搞清楚两边 0 朝哪）**：

**方向对照表（全部源码/严格数学锚定，冻结）**：
| 环节 | 方向 | 依据 |
|---|---|---|
| RW 经度 0 | 世界 **−z** | `PlanetLayer.LongLatOf: λ=Atan2(x,−z)` ⟹ λ=0 ⟺ x=0, z<0 |
| RW 的"东"（λ 增） | −z → **+x** | 同上 |
| RW λ=0 物理意义 | 时区 0 的**正午太阳直射线** | `GenCelestial.CurSunPositionInWorldSpace: 正午太阳=(0,0,−1)`，`AngleAxis((dayPercent−0.5)·360, +y)` |
| RW 太阳运动 | 固连系中星下点经度随时间**减少**（西移，东升西落） | 同上 + `TimeZoneAt(lon)=lon/15`（东边先正午） |
| RW 球渲染 | `GetTileCenter`=渲染网格顶点，球心原点，**无 root 旋转** | `WorldRendererUtility` 全部裸世界坐标 |
| 引擎手性 | `DVector3.Cross`=标准右手叉积；Unity `AngleAxis(+θ,up)`=Ry_right(+θ)（+x→−z） | DVector3.cs L93 / 四元数数学（Euler(0,90,0)·forward=right 验证） |
| 引擎圆轨 | θ 递增 = Ry_right(+ωt)；法向=**从入轨速度推导**（`Cross(pos,vel)`，方向无关机制） | SpaceEntityGroup.cs L673/L815 |
| **行星自转（冻结结论）** | ECI 中 **p_eci(t)=Ry(−ωt)·p_fix**（惯性系太阳固定 + 固连系太阳西移 ⇒ 唯一解）；表面点 λ_eci(t)=λ0**+ωt**；速度 **v=ω·(p×up)**（≠ω×p，差负号！） | 本次推导（两次独立验证） |
| 渲染互逆 | `ApplyVisualRotation=AngleAxis(+ωt)=Ry(+ωt)` ⟺ 与 Ry(−ωt) 自转互逆 ✓ **现有代码正确未动** | SpaceGroupVisualManager.cs L460 |

**历史 bug 链（为何反复修不对）**：
- 旧版：位置 λ0+ωt（对）+ 旧轴向 90° 偏 + **速度 ω×p（反向，物理错）** + 渲染 Ry(+ωt)（对）→ 图标钉住但偏 90°、初速方向错
- 09-03 版：轴向对齐 ✓ 但把演化改成 λ0−ωt（=Ry(+ωt) 自转，**与太阳矛盾**）→ 渲染 Ry(+ωt) 同向叠加 → 世界视图图标偏 2ω·t_launch（用户"还是没对上"的观察）
- 09-05 版（本次）：轴向 ✓ + λ0+ωt（回到对的）+ v=ω(p×up)（速度修正）→ 全链自洽

**连带修复（progradeSign，必要非可选）**：真实自转切向 = radial×up，与引擎旧 prograde（up×radial）**反向**。若不改控制律，发射后控制律会先把自转初速刹掉再反向加速（赤道白烧 ~2×524=1048 m/s）。
- `LaunchGuidanceParams` 新增 `progradeSign`（+1=旧约定 up×radial；**−1=radial×up 与真实自转同向**，`CreateDefault` 默认 −1）；`ComputeStep` tangent 乘 progradeSign
- `RocketLaunchController.RocketLaunchState` 同步字段+序列化（默认 −1）
- 单测 `EquatorialLaunchState/SurfaceLaunchState` 初速改 `Cross(pos, up·ω)`（真实自转方向）→ 21/21 绿（控制律对称，方向翻转不影响收敛）
- 引擎圆轨机制方向无关（法向从入轨速度推导）→ 东向发射自动入 normal=−up 圆轨，无需改圆轨代码

**验证路径（部署 DLL 后）**：① 世界视图看飞船图标 vs 殖民地贴图 → 出生瞬间应零偏移；② 发射入轨后星下点应周期扫过殖民地；③ 3D 视图黄标记 vs 火箭（ECI 自洽）；④ [ColonyMarker] 日志打印 ECI km + 距火箭距离。

**↕️ 本会话对 09-03 问题②的处理（纯数学仿真实证，诚实结论）**：
- ✅ **已改（按决策「降 50t」）**：`LaunchTestScenarios` `TestFuelKg 70000→50000`、`TestCapacityKg`、`TestDryMass=4000`、推力 1.05MN 不变（TWR 1.77→2.43）；`LaunchGuidanceCore.CreateDefault.altPitchEnd 250km→450km`、`RocketLaunchState` 默认 400km→450km（消除 250/400/450 不一致）。
- ❌ **未解决（关键）**：把规格改 50t **不解决真实发射**——游戏从高纬殖民地(tile φ=28.9°)起飞，50t 纯数学仿真 `totalDv=9023`（可用 9110）**耗尽全部燃料**，仅靠到达窗口余量侥幸到 5493km（差 7km）。
- 📊 **高纬固有浪费 = ~1900 m/s**：赤道 50t 只烧 ~7100、余 >2000kg；高纬 29.2° 同配置烧 9023。真实物理纬度差仅 ~66 m/s（v_surface cosφ），故 ~1900 m/s 是**控制律在高纬的几何浪费**（`tangent=Cross(up,radial)` 恒为水平、径向含经度分量，导致高纬轨迹低效），不是燃料不够。
- ⚠️ 尝试 vis-viva 能量最优切向目标：对 70t 无改善且让赤道回归失败，已回滚（控制律未改，仍是原「竖直起飞→倾倒→追踪 vC」）。
- **下会话首要任务**：修高纬控制律浪费（如重力转弯含面外项、按起始方位角设目标轨道面、或改用本月经度线上各向同性的切向投影），使 50t 高纬也能带 >2000kg 余量入轨。参考：设计 §4.2/§4.6「已知取舍-纬度/倾角未处理」。

**✅ 本会话已修：physicsTick 负值 = 「自转相位/经度错」根因（2026-09-03 问题①）**：
- **根因**（查 RimWorld 源码 + 数值反推锁定）：`TicksAbs = ticksGameInt + gameStartAbsTick`（TickManager.cs L34），`gameStartAbsTick` 在 `Game.InitNewGame`（Game.cs L507）才由 `GenTicks.ConfiguredTicksAbsAtGameStart`（≈300000·twelfth 量级）赋值。Mod 首次调用 `GetPhysicsTick()` 可能早于此（gSAT==0）→ 旧代码 `calendarBaseTick = TicksGame + 0`，此后每次用**全新读取**的真实 gSAT 相减 → `physicsTick = Tick=120 - 372500 = -372380`（负且大），锁定在基线上污染自转相位/经度。
- **修复**：`TimeScaleManager` 新增字段 `gameStartAbsTickCapture`，`EnsureCalendarBaseline()` 在首次初始化时**捕获一次并固定** gSAT，两个 `GetPhysicsTick()` 与 `GetDisplayTicksAbs()` 的减号与基线共用同一锚点 → 自洽非负、跨存档连续（规模切换连续性守恒）。`ExposeData` 持久化 `gameStartAbsTickCapture`。
  - 施工中 mod **不兼容旧档**：不做任何 legacy 判断（不给 capture 加"为 0 强制重锚"的分支），直接持久化新字段即可。

**❌ 已查明未修：入轨不漂亮（2026-09-03 问题②，纯数学仿真实证）**：
- 复现：`RunAscent` 加高纬 29.2° + 70000kg（游戏真实配置 tile57899 φ=28.9°）→ **擦线入轨、燃料归零**：LAT29/F70000/450km `totalDv=10138 fuelRem=0`，250km 同（10135），**altPitchEnd 250 vs 450 几乎无影响** → 印证根因不在倾倒高度，而是重力损失。
- 轨迹实锤：t=300s 已烧掉 64190/70000kg、alt=123km 时 **vTan=6025≈vC**（r 只 5123km，距目标 5500 仍远）；t=1200s(alt=424km) 燃料耗尽，之后绕 5194↔5593km **大幅惯性振荡**，最后仅是"碰巧穿过"到达窗口而非受控圆轨化。
- 能量核算：目标圆轨能量理想 ΔV ≈ 6600 m/s，实际烧 10135 → **重力损失 ≈3500 m/s 全被吃掉**。
- **尝试过但无效（已回滚）**：把倾倒段/高处切向目标从常数 vC 改为**当前半径处 vis-viva 转移速度** `v_vis(r)=sqrt(GM(2/r - 1/rTarget))`（低空≈6600 建立能量）。实测对 70t 无改善（总耗仍 10113/10129、余量 0），还让赤道 50t 的 5 个方位角测试全回归失败（7 失败）。
- **结论**：70t 低 TWR（F=1.05MN / 74000kg·8m/s² = 1.77）下，制导目标常数根本到不了理想值就被质量比/推力拖死——**瓶颈在火箭规格，不在控制律**。与 09-02 自结论"单级化学是死锁、TWR 2.2→2.5 也省不了"一致。下一步需在「提高 TWR（减重/增推/分级）」与「保留 70t 妥协」间定夺（见下）。

**2026-09-03 新 DLL 日志诊断（当前 Player.log，70000kg 版已部署，未修改任何代码）**：
- ❌ **physicsTick = -372380（负值且量级巨大）**：`[网格状态]` Tick=120 即显示 physicsTick=-372380。这是「自转相位原点/经度错」的根因候选：`GetSurfaceState.SurfaceState` 经度 `λ = λ0 + ω·physicsTick`，负 physicsTick 整体偏移出生 ECI 经度。tile57899 实证：出生 `位=(2652,2419,-3495)km` → 反推 ECI λ≈-52.8°，vs λ0=17.9° → **偏移 -70.7°**（与上次 tile111261 的 -100.15° 同一规律：负且大）。
  - 代码推演：`GetPhysicsTick()` 正常初始化路径 `physicsTick = TicksGame_init + deltaReal·scale ≥ 0`，**静态读码推不出负值**（见 TimeScaleManager.cs L102-117）→ 高度怀疑 [TimeScaleManager.ExposeData](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/TimeScaleManager.cs#L379-L386) 持久化的 `calendarBaseTick`/`switchStartTick` 在存档/读档后与当前 `gameStartAbsTick` 不一致。
  - **下个会话排查方向**：运行时打印 `gameStartAbsTick / calendarBaseTick / switchStartTick / currentLevel` 四值 + 首次初始化 tick 定位负值来源；候选修正 A：ExposeData 不持久化 calendarBaseTick（每次会话/读档后强制重初始化）；候选修正 B：查 `TickManager.gameStartAbsTick` 使用语义。
- ❌ **入轨不漂亮（爬升控制律低效）**：本日志火箭 5010→5477km（目标 5500）后转坠（Tick=2760 峰值 5477km，之后 5473/5465 回落），全程未达 5500 也未触发入轨。结合上一窗口 70000kg 日志：主燃烧达 v≈6037（≈vC）时 alt 仅 87km，之后 coast 小烧烧光 6800kg 仍差 ΔR=124km，**整个爬升烧 ~10200 m/s 仍不够** → 倾倒段把 tanTarget 过早拉向 vC，火箭在低空就把速度烧到圆轨速，重力损失吃掉全部余量。
  - **单测假绿**：`LaunchGuidanceCoreTests`（赤道/50000kg/即时冲量）掩盖了「高纬 29.2° + 70000kg + 有限推力」失效。
  - **下个会话第一步**：给 `RunAscent` 加 lat 参数（29.2°）+ fuel=70000 组合复现；若失败 → 在单测内迭代制导律（如：倾倒段 tanTarget 不直接拉满 vC，改按「到达时恰好圆轨」的能量最优倾角曲线；或 vAscent/倾倒时序再调）；若单测通过 → 集成 bug（pendingImpulse 1 步滞后 / Controller 读 velocity 不含 pendingImpulse，见 SpaceGameComp L1102-1106 vs RocketLaunchController L236）。
- 🟡 **本日志缺诊断数据**：无 `[RocketLaunch探针]`（ProbeInterval=0）、无 `[RocketLaunch]` 详细（DebugDetailedLaunch=off）、无 `[ColonyMarker]`（3D 视图未开）→ 无法核对标记/火箭位置。**下轮验证必须**：开 3D 视图看黄色标记 vs 火箭 → ProbeInterval=60 → DebugDetailedLaunch on。
- ✅ **出生日志确认已用 70000kg**（ΔV余=10212 = ve3500·ln(74000/4000)），出生=当前 Map tile57899（φ=28.9° λ0=17.9°），自转初速 458.5m/s（=524·cos28.9°，正确）。
- 🟢 **SyncColonyMarker 已实现但本日志未触发**：`Window_SpaceBattleView3D.SyncColonyMarker`（亮黄 40km 发光球标记殖民地地表 ECI 位置，GetSurfaceState 同构变换，首次打印 `[ColonyMarker]` 含 ECI km + 距火箭距离）——3D 视图打开即激活，用于量化经度/相位误差。

**2026-09-02 夜间日志实证（旧 DLL）+ 修正（重要）**：
- ❌ **两枚火箭都燃料耗尽未入轨**：日志 `[RocketLaunch探针]` 显示燃=0kg 时 group1 r=5188km、group2 r=5212km，距目标 5500km 仍差 ~287-311km，随后 vRad 转负坠落。**注意：本次日志跑的是旧 DLL**——出生日志「ΔV余=9109m/s」对应 50000kg 燃料版，说明「燃料 50000→70000kg + altPitchEnd 250→450km」修正**必须重新编译部署后才生效**。
- ✅ **出生点 = 当前地面地图 tile（Find.CurrentMap）**：`RunAscentTest(map=Find.CurrentMap)` 直接从当前打开的地图 tile 起飞（tile → 经纬度 → ECI），取代上一版错误的「玩家殖民地 settlement」语义；出生日志新增打印「出生=当前Map(uid, tile) φ/λ0 度数 + ECI 位置」，按钮改名为「爬升测试（当前 Map）」，便于核对起飞点。
- ✅ 已重新编译（0 错误）并复制 DLL 到游戏 Mods `PioneerFrameworkLite\1.6\Assemblies\`。

**2026-09-02 游戏内验证失败根因 + 修正（重要）**：
- ❌ **游戏内实测火箭没爬起来**：日志 `[RocketLaunch]` r=5010km→4969km（坠落）、v=435→4436（水平加速）、燃料烧掉 2/3。
- 🎯 **根因 A（测试失真）**：旧 `LaunchGuidanceCoreTests` 每步 `vel += step.dv`（一步施加完整 5600 m/s 理想冲量），掩盖了有限推力（每步仅 a=F/m·dt≈36 m/s）下的真实行为 → 测试假绿。
- 🎯 **根因 B（控制律缺陷）**：纯追踪 vC 时 `dv=(vC·tan+300·out)-vel`，vC=6030≫v=435 → dv 方向 96% 切向，径向推力分量 ≈1 m/s² < 重力 8 m/s² → 火箭永远无法竖直爬升，只能贴地表水平坠落。**TWR 越低越致命**（设计 §4.6"略多 dV"低估）。
- 🎯 **根因 C（澄清，非缺陷）**：出生自转初速 524 m/s 是**正确的**——渲染 Group 时已有"行星参考系自转修正项"（ECI→固连系转换），表面在渲染中不动与物理自转自洽。**天地映射不用改**。
- ✅ **修正 1（控制律）**：`LaunchGuidanceCore.ComputeStep` 改显式俯仰程序（重力转弯近似）：① 低空竖直起飞段 `desiredVel = 径向·vAscent + 切向·当前vTan`（全量对抗重力）→ ② 倾倒段随高度线性把 竖直目标 渐变到 追踪 vC → ③ 高空纯追踪 vC。
- ✅ **修正 2（测试模型）**：`LaunchGuidanceCoreTests` 改**有限推力闭环**（每步施加 a=F/m·dt 沿 dv 方向、质量递减、工质约束），与 `ComputeGroupPhysics` 一致；新增断言"到达时工质余量 >1000kg"（5 方位角都过）。
- ✅ **修正 3（测试火箭燃料）**：`LaunchTestScenarios` 燃料 18000→24000kg（capacity 26000），实测 ΔV≈7165 m/s、到达时余量 ~1000kg+（18000 时只剩 523kg，游戏内物理微差会耗尽）。
- ✅ **2026-09-02 追加「强力大火箭」重载规格**：实测表明**单级化学直入 500km 的 ΔV≈7100 是硬约束**（切向增量 vC-v_surface=5506 固定 + 爬升 500km 势能/重力损耗 ~1600，倾倒时序 250km vs 400km 只差 35 m/s，TWR 2.2→2.5 也省不了）——因为 vAscent=500 的 clamp 锁死了竖直加速收益，且质量比惩罚指数级（ve=3500 下剩余比例永远 ≈13%）。因此测试火箭最终规格：**干重 4t + 燃料 50t（质量比 13.5）+ F=1.05MN（ṁ=300, TWR≈2.43）**，实测 ΔV=7099、到达后仍剩 ~2.9t 燃料供后续轨道机动，入轨从容。若想进一步省燃料 → 只有分级或更高比冲（ve），单级化学是死锁。

**已落码（2026-08-31 基线 + 2026-09-02 修正）**：
- ✅ `LaunchGuidanceCore`（纯数学核心，竖直起飞+倾倒控制律）+ `LaunchGuidanceCoreTests`（有限推力闭环，21/21）
- ✅ `GetSurfaceState`（天地映射单一事实源）：tile→经纬度→ECI 状态，physicsTick 基准，`GroundStateAtLaunch` / `SurfaceStateAbove` 派生
- ✅ `SpaceEntityGroup.exemptPlanetCollision`（爬升段碰撞豁免 + 序列化）：出生 R+10km < 安全半径 R+100km 且初速 524 > 着陆阈值 10，否则首步即被 `CheckPlanetCollision` 误毁
- ✅ `RocketLaunchController`（GameComponent）：`RegisterLaunch` 置豁免 → 每物理步 `EndBurn → ComputeStep → StartBurn(dv)` 持续引导 → 到达窗口清豁免 + `BeginCircularize` 入轨；新参数序列化（planetRadius/vAscent/altPitchStart/altPitchEnd）
- ✅ `LaunchFromGround` 改造：出生状态 = 天地映射（取代随机角度瞬移）+ TWR>1 硬校验（F=ΣNetworks.Thrust，W=m·g，g=GM/R²）+ 注册控制器（取代直接 `BeginCircularize`）
- ✅ **测试入口/日志**：`LaunchTestScenarios.RunAscentTest`（无 Map 纯物理测试火箭带大储罐 24000kg）+ `Window_LaunchTest`（测试面板：赤道/高纬 45° 一键部署、自动开 3D 视角、`DebugDetailedLaunch` 详细日志、`[RocketLaunch探针]` 状态探针间隔、活动爬升实时表、结算历史 + 入轨验证）+ Gizmo「打开火箭发射测试面板」（`CompDebugShipSpawner`）
- ✅ `RocketLaunchController.ProbeState` / `LaunchProbe` / `LaunchLogEntry`（结算历史 Orbited/Destroyed/CircularizeFailed，序列化最多 20 条）
- 🔵 **待再次游戏内验证**：爬升全链（起飞→竖直爬升→倾倒→入轨，用面板一键部署 24000kg 火箭，看 `[RocketLaunch]` r 单调上升）、存档/读档（`activeLaunches` / `recentLog` 序列化）、TWR 拒绝路径、debug 小罐因燃料不足失败路径

**已知修正/限制（须知晓）**：
- ⚠️ **§3.2 公式符号修正**：文档 `v(t)=rω·cosφ·(−sinλ,0,cosλ)` 与 §2「v_surface=ω×p」及 §4.2 控制切向 `Cross(up,radial)` 符号相反。**实现以"与现有 `LaunchService.tangentDir` 同向"为准**：`v_surface = ω×p = rω·cosφ·(sinλ,0,−cosλ)`（`ω_vec=up·ω`，`Cross(up,p)=(z,0,−x)`）。文档公式未改，仅此记录
- ⚠️ **纬度/倾角未处理（设计缺口）**：控制律无面外项，高纬度发射会入倾斜圆轨。实现按冻结设计，测试只用赤道经度方位角
- ⚠️ **debug spec 燃料 1000kg 不够爬升**（§4.1）：TWR 校验可能直接拒绝默认调试火箭，游戏内验证需先用大储罐测试规格（分级为后置工作）

**设计已对齐（本次讨论结论）**：
- ✅ 参考系 = **地心惯性系（ECI）**：原点 = 行星中心，Group 位置已维护在此系（`SpaceGameComp` N 体分支 Planet 时 `relPos = position`）；忽略公转 → 系不动，是真正的惯性系
- ✅ 自转 = 行星在系内绕 +y 自转，方向与现有 prograde 切向 `Cross(up, radial)` 天然一致；`ω = 2π/dayLengthTicks`
- ✅ 发射初速 = 地表自转速度 `v_surface = ω × p`（赤道 ≈ 524 m/s），非零、点火时刻现算
- ✅ 爬升段 = 专属 `RocketLaunchController`（GameComponent）+ 纯数学 `LaunchGuidanceCore.ComputeStep`（无记忆、可单测）
- ✅ 控制律 = "目标圆轨速度 + 径向收拢"，重力转弯涌现，不显式编俯仰程序
- ✅ 到达窗口内交接 `BeginCircularize`（复用两段式圆轨化）
- ✅ 大气层暂不做（纯真空弹道）；撞地不做保护（测试参数阶段自由落体穿透无妨）

**首版不做（显式排除）**：
- ❌ 大气阻力 / 加热
- ❌ 撞地坠毁判定
- ❌ 火箭分级（分级是"燃料谁供"的问题，与制导解耦；见 §6）
- ❌ 月球表面映射（函数按 bodyId 参数化留位，月球潮汐锁定日后再接）

---

## 1. 背景（Problem）

当前 [LaunchFromGround](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Launch/LaunchService.cs#L101-L210) 的入轨是**瞬移**：直接把火箭放到 500km 轨道半径、速度给到圆轨 92%，靠 `BeginCircularize` 补 8% 的真实 dV。地面"火箭飞走"只是一层 Skyfaller 视觉演出。

这回避了两个真实问题：

1. **天地映射**：发射台在 RimWorld 地面地图上（有经纬度），空间物理在惯性系里，两者之间没有坐标换算。现在靠"随机角度"绕过了它。
2. **行星自转**：地面不是静止的。天体 `dayLengthTicks` 目前只被光照/日历消费（`CelestialBodyLayerManager`），从未进入轨道物理。自转带来的地表速度是"免费的初速"，也是日后顺行/逆行发射选址博弈的来源。

本设计的价值：把"从地面真实爬升入轨"做出来，让发射是**过程**而非**传送**，同时为后续天地往返（降落瞄准移动地表点）铺好单一事实源。

---

## 2. 核心概念

| 概念 | 定义 |
|---|---|
| **地心惯性系（ECI）** | 原点 = 行星中心，坐标轴固定于惯性空间。Group 位置就维护在此系（现有代码已如此）。忽略公转 → 系不动，牛顿定律直接成立 |
| **行星自转** | 行星在此惯性系内绕 +y 自转，角速度 `ω = 2π/dayLengthTicks`（rad/s，1 tick = 1 秒）。原点不动，只转地表点 |
| **地表点惯性状态** | 纬度 φ、经度 λ₀ 的地表点在惯性系里的时变 `(p, v)`：`λ(t) = λ₀ + ωt`，`v = ω × p`。**非惯性效应（科里奥利/离心）自动消除**——因为物理在惯性系算，无需人为建模 |
| **自转初速** | 火箭停在发射台就带着 `v_surface = ω × p`（赤道 ≈ 524 m/s），而 5500km 圆轨 ≈ 6030 m/s → 白送约 8% 入轨速度 |
| **爬升段** | 出生 `(r≈R, v≈524)` 到目标圆轨 `(r=R+500km, v≈6030)` 的持续燃烧段。起点不在任何可解析轨道上，只能持续推进 + TWR>1 |
| **持续引导** | 每物理步重算期望速度差的闭环控制（跳帮 BoardingManager 同构），无节流、无死区振荡 |
| **重力转弯（涌现）** | 爬升初期径向收拢项大 → 燃烧偏上；接近目标时切向 vC 主导 → 燃烧自动倒向水平。**不显式编俯仰程序** |
| **目标轨道收敛** | 期望速度 = 目标圆轨速度 + 朝目标半径的收拢项，距离衰减自动减速，不会过冲 |

---

## 3. 天地映射契约（单一事实源）

### 3.1 参考系与自转约定（冻结）

1. **轴与面**：自转轴 = +y（北极），赤道面 = xz（与现有轨道面一致，XML `orbitNormal=(0,1,0)`）。
2. **方向**：`ω = 2π/dayLengthTicks`，绕 +y 正方向；东向 = `Cross(up, radial)`，即自转切向。已核实与现有 `LaunchService` 的 `tangentDir` 同向，**无需改任何坐标系约定**。
3. **time**：自转相位用 **physicsTick**（与轨道物理同源，不能用 realTick——近月参考系漂移的教训）。
4. **不缓存**：点火时刻用当前 physicsTick 现算 `p(t)/v(t)`（发射台随自转在动）。

### 3.2 单一事实源函数（待落码）

```
GetSurfaceState(bodyId, φ, λ₀, t) → (p, v)
  ω = 2π / dayLengthTicks(bodyId)
  λ(t) = λ₀ + ω·t
  p(t) = r·( cosφ·cosλ,  sinφ,  cosφ·sinλ )
  v(t) = r·cosφ·ω·( -sinλ,  0,  cosλ )

派生：
  GroundStateAtLaunch(pad, t)   // 发射台 → (φ, λ) → 惯性状态，点火现算
  SurfaceStateAbove(p, alt)     // 出生点 = p + radial·alt，速度继承 v_surface
```

- **tile → 经纬度**：`Find.WorldGrid.LongLatOf(tile)` → `(经度 x, 纬度 y)`；冻结"世界经度 0° = 空间 +x"（可含任意常数相位，自洽即可）。
- **忽略 Map 内偏移**：发射台经纬度 = 所在 tile 中心（几米偏移对 5000km 半径可忽略）。
- **按 bodyId 参数化**：月球（潮汐锁定，dayLengthTicks=160000）日后做月面基地/对月发射直接复用；月球表面在惯性系是"公转 + 自转"叠合，先留参数位。

### 3.3 出生状态

```
pos_rocket = SurfaceStateAbove(p_surface, alt)   // alt 极小，如 10km
vel_rocket = v_surface                            // 继承地表速度，尚未被推力改变
```

---

## 4. 爬升段制导（核心）

### 4.1 现实约束（决定可行性的前提）

- **TWR > 1**：地表 `g = GM/R² = 8 m/s²`。化学引擎 `F = ve·ṁ = 3500×20 = 70kN`，对 2t 全重 TWR≈4.4，够。**这是爬升起点的硬校验**。
- **燃料预算真相**：到 5500km 圆轨总 ΔV ≈ **7000-9000 m/s**（切向 6030-524 + 势能 ~2700 + 重力损失 ~1500+）。化学 ve=3500 → 质量比 e^2.4≈11，燃料 = 干质量 10 倍。现有 debug spec（fuel 1000kg）远不够。
  → 结论：**分级不是后加的锦上添花，是让爬升可行的前提**。但制导与分级在代码上**完全解耦**（控制器只认 `IPropulsionSource`，将来切到当前级），先写制导，分级后接。

### 4.2 控制律（纯数学核心，脱离 RimWorld 可单测）

```
// LaunchGuidanceCore.ComputeStep(pos, vel, GM, params) → (dv 指令, 到达标记)
vC        = sqrt(GM / r_target)                       // 目标圆轨速度（常数）
radialOut = pos.normalized
tangent   = Cross(up, radialOut).normalized           // 当前点顺向（与自转同向）
deltaR    = r_target - |pos|
vTan      = vel·tangent                               // 当前切向速度
alt       = r - planetRadius                          // 相对表面高度
radialSpeed = clamp(deltaR / τ, -vRadMax, +vRadMax)   // 径向收拢（仅倾倒段/高空用）

// 显式俯仰程序（重力转弯近似，2026-09-02 修正）：
//   ① alt < altPitchStart（竖直起飞段）：
//        radialTarget = vAscent           全量竖直爬升，对抗重力
//        tanTarget    = vTan              切向保持现状（防突变）
//   ② altPitchStart ≤ alt < altPitchEnd（倾倒段）：
//        t = (alt - altPitchStart)/(altPitchEnd - altPitchStart)
//        radialTarget = vAscent·(1-t) + radialSpeed·t    竖直 → 收拢
//        tanTarget    = vTan·(1-t)     + vC·t            当前 → vC
//   ③ alt ≥ altPitchEnd（高空）：radialTarget = radialSpeed, tanTarget = vC
desiredVel = radialOut·radialTarget + tangent·tanTarget
dv = desiredVel - vel
if |dv| < deadband:  return (zero, arrived=false)     // 不烧
else:               return (dv,  arrived=…)

到达判定（窗口内才切给入轨）：
arrived = |deltaR| < tolR 且  ||vel| - vC| < tolV
```

**为什么不能纯追踪 vC（2026-09-02 教训）**：`dv=(vC·tan+300·out)-vel` 在低空 v≪vC 时方向 ≈96% 切向，径向推力分量（≈1 m/s²）压不住重力（8 m/s²）→ 火箭贴地表水平加速坠落，永不竖直爬升。必须显式先竖直起飞、再渐进倾倒。

**控制器无记忆**：无积分器、无历史，每步只由 `(pos, vel, 参数)` 决定。纯函数化 → 可单测、载入存档不漂移。

### 4.3 物理侧复用

控制器每步对 group：`EndBurn()`（清残余）→ `StartBurn(dv)`（`burnUseRcs=true` 全矢量免对准）。实际推力 / 工质消耗 / 质量变化仍在 [ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813) 的 `HasActiveBurn` 分支处理——**非圆轨起点正好能跑，不需要新物理**。

### 4.4 冻结参数（初值，单测内可调）

| 参数 | 值 | 说明 |
|---|---|---|
| `r_target` | R + 500 km | 与现有入轨高度一致 |
| `τ` | 600 s | 径向收拢时间常数 |
| `vRadMax` | 300 m/s | 径向收拢速度上限（控重力损失） |
| `deadband` | 0.5 m/s | 与 `nodeDV` 阈值同量级 |
| `tolR` / `tolV` | 10 km / 10 m/s | 到达窗口（复用 `CircularizeDvThreshold`） |
| `vAscent` | 500 m/s | 竖直起飞段目标爬升速度（2026-09-02 新增） |
| `altPitchStart` | 20 km | 倾倒开始高度（相对表面）（2026-09-02 新增） |
| `altPitchEnd` | 250 km | 倾倒完成高度（相对表面）（2026-09-02 新增；实测 250km vs 400km 仅差 ~35 m/s，时序几乎不影响 ΔV） |

### 4.5 交接

`arrived` 为真 → 控制器清 burn → 调 [BeginCircularize](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L1962)。它自带工质可行性检查 + 两段式真实圆轨化：引导已近圆轨就免费完成（nodeDV < 0.5），差一点就补一次真实 burn。**交接安全，无需新逻辑**。

### 4.6 已知取舍（先声明，不修）

分段俯仰（竖直起飞→倾倒→追踪 vC）比能量最优重力转弯略费 dV，但对游戏够用且极其稳健。**旧版纯追踪 vC 在低 TWR 下会坠地（2026-09-02 实证），已废弃**。将来想更省：第一阶段先爬到转移弧远地点、第二阶段再圆轨化——需要额外规划一层，现在不做。

---

## 5. 架构总览

```
LaunchFromGround（改造）
  └─ GroundStateAtLaunch(pad, t) → 出生 (p+alt, v_surface)    // 天地映射，取代随机角度瞬移
       → 创建 group/entity/口袋地图（现有）
       → TWR 校验（F > m·g）
       → RocketLaunchController.RegisterLaunch(groupId, r_target)
            ↓ 每物理步
RocketLaunchController（GameComponent，跟随 BoardingManager 同构）
  ├─ Dictionary<int, LaunchGuidance> activeLaunches   // groupId → 运行态（可序列化）
  └─ 对每个 activeLaunch：
       LaunchGuidanceCore.ComputeStep(pos, vel, GM, params) → dv / arrived
       │  ├─ arrived → 清 burn → BeginCircularize → 移除 activeLaunch
       │  └─ 未到达 → EndBurn → StartBurn(dv)（全矢量，物理在 ComputeGroupPhysics 执行）
物理 / 工质
  └─ 全程现有管线：N 体自由飞行 + burn 缓释 + IPropulsionSource 工质消耗
```

**职责边界**：RocketLaunchController **不做** —— 实体/group 创建（归发射链 `LaunchService`）、物理积分（归 `SpaceGameComp`）、坐标映射（归单一事实源 `GetSurfaceState`）、入轨结算（归 `BeginCircularize`）。控制器只做"发 burn / 清 burn / 判到达"。

---

## 6. 与分级的解耦（明确边界）

- 制导控制器只认 `IPropulsionSource`（现在是 `SpaceMapComp` 虚拟推进 / 实体 `PropulsionData`，将来切到当前级的推进源）。**分级 = 切换推进源 + 干质量跳变**，不影响控制律。
- 分级方案（后置）：方案 A 逻辑分级（Part 内 `StageData[]`，分离 = 干质量 -= 该级 + ve/ṁ 切换，回调 `IRocketStageHooks.StageSeparate` 做回收）vs 方案 B 物理分级（group 挂多 stage entity）。除非要"抛掉助推级成为可撞击残骸"，否则方案 A 足够。
- **分级设计已定稿（2026-10-12）：《运载火箭分级与回收设计-20261012.md》**。要点：分级结构 = 玩家设计数据的一个字段（`RocketPartSpec.stageIndex`，每级参数从零件推导，不新建级表）；分离 = 换网 + 干质量跳变 + 盒体**对称收缩**（`positionShip` 恒 0）；回收链触发从"发射时"搬到"该级任务结束时刻"（分级 = 分离时，单级 = 入轨时）；触发 = 料尽自动（手动后置）。
- 燃料预算的现实（§4.1）是分级的第一驱动力：第一级化学出大气（ΔV~4500, 质量比 3.7），上面级核热/离子（Defs 已有 ve=9000 / ve=30000）圆轨化（ΔV~3000, 质量比 1.4）。

---

## 7. 验证（决定"写码完成"的标准）

纯数学单测模拟控制闭环（`LaunchGuidanceCoreTests`，仿 `BurnCoreTests` / `NBodyTests`）：

1. **收敛性**：跑 0~数万秒，断言 `r → r_target`、`|v| → vC` 收敛
2. **稳定性**：不振荡 / 不过冲（径向速度单调衰减）
3. **预算**：总工质消耗 ≤ 预算（用 `BurnCore` 估算）
4. **多方位角**：不同发射方位角都收敛

游戏内验证（后置）：发射台 → 火箭真实爬升 → 入轨，日志断言 `LaunchGuidanceCore` 到达窗口被触发。

---

## 8. 待办（施工顺序）

- [ ] `LaunchGuidanceCore` 纯数学核心 + `LaunchGuidanceCoreTests`（最小可验证单元，先落）
- [ ] `RocketLaunchController`（GameComponent，注册/每物理步/序列化/移除）
- [ ] 天地映射单一事实源 `GetSurfaceState`（含 tile → 经纬度映射、physicsTick 基准）
- [ ] `LaunchFromGround` 改造：出生状态替换随机角度瞬移 + TWR 校验
- [ ] 游戏内验证：爬升 → 入轨 → 存档/读档
- [ ] （后置）分级方案 A：**设计定稿 →《运载火箭分级与回收设计-20261012.md》（未开工）**
- [ ] （后置）月球表面映射复用

---

## 9. 设计决策记录（Discussion Log）

| # | 决策 | 结论 | 理由 |
|---|---|---|---|
| 1 | 参考系 | **地心惯性系（ECI）**，原点行星中心，忽略公转 | 与现有 Group 位置维护一致；惯性系下牛顿定律直接成立，非惯性效应自动消除 |
| 2 | 自转建模 | 行星绕 +y 自转，ω = 2π/dayLengthTicks | 地表点惯性状态时变 `(p, v)`，初速 = v_surface；与现有 prograde 切向天然同向 |
| 3 | 自转相位时间基准 | **physicsTick** | 与轨道物理同源，避免 realTick 在 Fast/Combat 档漂移（近月参考系教训） |
| 4 | 点火时刻 | 现算 `p(t)/v(t)`，不缓存 | 发射台随自转在动 |
| 5 | 爬升段制导 | 专属 RocketLaunchController + 纯数学 ComputeStep | 跳帮持续引导推广：目标从"点"换成"轨道状态"；无节流、无振荡、可单测 |
| 6 | 重力转弯 | 涌现（径向收拢 + 切向 vC 收敛） | 不显式编俯仰程序，鲁棒 |
| 7 | 交接 | 到达窗口内 `BeginCircularize` | 自带可行性检查 + 两段式圆轨化，无需新逻辑 |
| 8 | 大气层 | 暂不做（纯真空弹道） | 阻力/加热是独立模型，避免爬升复杂度翻倍 |
| 9 | 撞地保护 | 不做 | 测试参数阶段，自由落体穿透无妨 |
| 10 | 分级 | 与制导解耦，后置；**设计定稿见《运载火箭分级与回收设计-20261012.md》** | 制导只认 IPropulsionSource；分级 = 切换推进源 + 干质量跳变；方案 A 优先 |
| 11 | 控制器归属 | GameComponent（跟随 BoardingManager） | 一致的生命周期 / 序列化心智 |
| 12 | 到达窗口 | 复用 `CircularizeDvThreshold = 10` | 参数一致，减少心智负担 |

---

## English Translation

# PioneerFrameworkLite (PFL) Rocket Launch and Ascent-Phase Guidance Design

> Created: 2026-08-31
> Positioning: **First link of ground-to-orbit round trip** — the complete chain of a rocket lifting off from a ground launch pad, ascending, and entering orbit. Solves two problems previously bypassed by "teleport-to-orbit": (1) ground-to-space coordinate mapping (launch pad is on the surface, space physics runs in an inertial frame); (2) planetary rotation (the surface is not stationary; rotation gives free initial velocity). The ascent phase uses a "continuous guidance + target orbit convergence" control law, where the gravity turn is an emergent behavior.
> References: Boarding system (BoardingManager dedicated continuous guidance + full mapless entity chain), F1 dV system (`IPropulsionSource` / `PropulsionData` / burn gradual release), full orbital physics chain (`BeginCircularize` two-stage circularization / N-body free flight).
>
> **Status markers**: ⬜ Todo ｜ 🔵 In Progress ｜ 🟡 Pending Verification ｜ ✅ Completed ｜ ⚪ Deprecated

---

## 0. Implementation Status (2026-09-03 Revision)

> **Current: Full longitude direction chain has been anchored and fixed (2026-09-05, pending in-game verification). RW longitude 0 = world −z (noon sun direct ray), rotation = Ry(−ωt) in ECI, rendering inverse is aligned, and control law adds progradeSign=−1 for prograde launch. The orbit insertion issue (~1900 m/s waste in high-latitude control law) remains unresolved.**

**✅ Fixed in this session: Full longitude direction chain anchoring (2026-09-05 issue #1 cont. 2, user reported "longitude still misaligned" → first determine which way 0 points on both sides)**:

**Direction reference table (all anchored to source code / strict math, frozen)**:
| Stage | Direction | Basis |
|---|---|---|
| RW longitude 0 | World **−z** | `PlanetLayer.LongLatOf: λ=Atan2(x,−z)` ⟹ λ=0 ⟺ x=0, z<0 |
| RW "East" (λ increasing) | −z → **+x** | Same as above |
| Physical meaning of RW λ=0 | **Noon sun direct ray** at timezone 0 | `GenCelestial.CurSunPositionInWorldSpace: noon sun=(0,0,−1)`, `AngleAxis((dayPercent−0.5)·360, +y)` |
| RW sun motion | Subsolar longitude in body-fixed frame **decreases** over time (moves west; rises east, sets west) | Same as above + `TimeZoneAt(lon)=lon/15` (east reaches noon first) |
| RW sphere rendering | `GetTileCenter`=rendered mesh vertex, sphere center at origin, **no root rotation** | `WorldRendererUtility` uses raw world coordinates everywhere |
| Engine handedness | `DVector3.Cross`=standard right-handed cross product; Unity `AngleAxis(+θ,up)`=Ry_right(+θ) (+x→−z) | DVector3.cs L93 / quaternion math (verified by Euler(0,90,0)·forward=right) |
| Engine circular orbit | Increasing θ = Ry_right(+ωt); normal=**derived from orbital insertion velocity** (`Cross(pos,vel)`, direction-agnostic mechanism) | SpaceEntityGroup.cs L673/L815 |
| **Planetary rotation (frozen conclusion)** | In ECI, **p_eci(t)=Ry(−ωt)·p_fix** (fixed sun in inertial frame + westward sun in body-fixed frame ⇒ unique solution); surface point λ_eci(t)=λ0**+ωt**; velocity **v=ω·(p×up)** (≠ω×p, opposite sign!) | Derived this session (two independent verifications) |
| Render inverse | `ApplyVisualRotation=AngleAxis(+ωt)=Ry(+ωt)` ⟺ inverse of Ry(−ωt) rotation ✓ **Existing code is correct and unchanged** | SpaceGroupVisualManager.cs L460 |

**Historical bug chain (why repeated fixes failed)**:
- Old version: position λ0+ωt (right) + old axis 90° offset + **velocity ω×p (reversed, physically wrong)** + render Ry(+ωt) (right) → icon pinned but 90° offset, initial velocity direction wrong
- 09-03 version: axis aligned ✓ but changed evolution to λ0−ωt (=Ry(+ωt) rotation, **contradicts sun**) → render Ry(+ωt) stacked in same direction → world view icon off by 2ω·t_launch (user's "still misaligned" observation)
- 09-05 version (this): axis ✓ + λ0+ωt (back to right) + v=ω(p×up) (velocity fixed) → full chain self-consistent

**Follow-up fix (progradeSign, required not optional)**: True rotation tangent = radial×up, **opposite** to the engine's old prograde (up×radial). Without updating the control law, after launch the control law would first brake away the rotation initial velocity and then accelerate backwards (wasting ~2×524=1048 m/s at the equator).
- `LaunchGuidanceParams` adds `progradeSign` (+1=old convention up×radial; **−1=radial×up aligned with true rotation**, `CreateDefault` defaults to −1); `ComputeStep` multiplies tangent by progradeSign
- `RocketLaunchController.RocketLaunchState` syncs field + serialization (default −1)
- Unit tests `EquatorialLaunchState/SurfaceLaunchState` initial velocity changed to `Cross(pos, up·ω)` (true rotation direction) → 21/21 green (control law is symmetric; flipping direction does not affect convergence)
- Engine circular orbit mechanism is direction-agnostic (normal derived from insertion velocity) → eastward launch automatically enters a normal=−up circular orbit, no circular-orbit code changes needed

**Verification path (after deploying DLL)**: (1) World view: inspect ship icon vs colony texture → should have zero offset at spawn instant; (2) After launch and insertion, subsolar/ground track should periodically sweep over the colony; (3) 3D view: yellow marker vs rocket (ECI self-consistent); (4) `[ColonyMarker]` log prints ECI km + distance to rocket.

**↕️ Handling of 09-03 issue #2 in this session (pure math simulation evidence, honest conclusion)**:
- ✅ **Changed (per decision "drop to 50t")**: `LaunchTestScenarios` `TestFuelKg 70000→50000`, `TestCapacityKg`, `TestDryMass=4000`, thrust 1.05MN unchanged (TWR 1.77→2.43); `LaunchGuidanceCore.CreateDefault.altPitchEnd 250km→450km`, `RocketLaunchState` default 400km→450km (eliminates 250/400/450 inconsistency).
- ❌ **Unresolved (critical)**: Changing spec to 50t **does not fix real launches** — in-game takeoff is from a high-latitude colony (tile φ=28.9°), and 50t pure math simulation gives `totalDv=9023` (9110 available), **exhausting all fuel** and only barely reaching 5493km (7km short) via the arrival window margin.
- 📊 **Inherent high-latitude waste = ~1900 m/s**: At equator 50t only burns ~7100 with >2000kg remaining; at latitude 29.2° the same config burns 9023. The real physical latitude difference is only ~66 m/s (v_surface cosφ), so ~1900 m/s is **geometric waste of the control law at high latitude** (`tangent=Cross(up,radial)` is always horizontal, radial has a longitude component, causing inefficient high-latitude trajectories), not insufficient fuel.
- ⚠️ Tried vis-viva energy-optimal tangent target: no improvement for 70t and broke equatorial regressions; reverted (control law unchanged, still "vertical takeoff → pitch-over → track vC").
- **Top priority for next session**: Fix high-latitude control law waste (e.g., gravity turn with out-of-plane term, target orbital plane set by launch azimuth, or isotropic tangent projection along local meridian), so 50t at high latitude can also orbit with >2000kg remaining. Ref: Design §4.2/§4.6 "Known trade-offs — latitude/inclination unhandled".

**✅ Fixed in this session: Negative physicsTick = root cause of "rotation phase/longitude mismatch" (2026-09-03 issue #1)**:
- **Root cause** (pinned by RimWorld source + numerical back-calculation): `TicksAbs = ticksGameInt + gameStartAbsTick` (TickManager.cs L34); `gameStartAbsTick` is only assigned in `Game.InitNewGame` (Game.cs L507) from `GenTicks.ConfiguredTicksAbsAtGameStart` (≈300000·twelfth scale). The mod's first call to `GetPhysicsTick()` may run before this (`gSAT==0`) → old code set `calendarBaseTick = TicksGame + 0`, then subtracted a **freshly read** real gSAT every time → `physicsTick = Tick=120 - 372500 = -372380` (large negative), locked into the baseline and corrupting rotation phase/longitude.
- **Fix**: `TimeScaleManager` adds field `gameStartAbsTickCapture`; `EnsureCalendarBaseline()` captures and fixes gSAT **once** on initial setup, so both `GetPhysicsTick()` and `GetDisplayTicksAbs()` share the same anchor for subtraction and baseline → self-consistent non-negative, continuous across saves (preserves continuity across time-scale switches). `ExposeData` persists `gameStartAbsTickCapture`.
  - Mod is in development and **does not maintain legacy save compatibility**: no legacy branch (no "if 0 force re-anchor" branch for capture); just persist the new field directly.

**❌ Diagnosed, unfixed: Ugly orbit insertion (2026-09-03 issue #2, pure math simulation evidence)**:
- Reproduction: `RunAscent` with high latitude 29.2° + 70000kg (real game config tile57899 φ=28.9°) → **barely scrapes orbit, zero fuel left**: LAT29/F70000/450km `totalDv=10138 fuelRem=0`, 250km same (10135), **`altPitchEnd` 250 vs 450 has almost no effect** → confirms root cause is gravity loss, not pitch-over altitude.
- Trajectory proof: At t=300s already burned 64190/70000kg, at alt=123km **vTan=6025≈vC** (r is only 5123km, still far from target 5500); at t=1200s (alt=424km) fuel runs out, followed by **large inertial oscillation** between 5194↔5593km, finally only "happening to pass through" the arrival window rather than controlled circularization.
- Energy accounting: Ideal ΔV for target circular orbit energy ≈ 6600 m/s, actual burn 10135 → **gravity loss ≈3500 m/s eaten entirely**.
- **Tried but ineffective (reverted)**: Changed tangent target during pitch-over/high altitude from constant vC to **vis-viva transfer velocity at current radius** `v_vis(r)=sqrt(GM(2/r - 1/rTarget))` (builds energy at ≈6600 at low altitude). Tested: no improvement for 70t (still burned 10113/10129, 0 remaining), and caused all 5 equatorial 50t azimuth tests to regress (7 failures).
- **Conclusion**: With 70t low TWR (F=1.05MN / 74000kg·8m/s² = 1.77), the constant guidance target can never be reached before mass ratio / thrust kills it — **the bottleneck is the rocket spec, not the control law**. Consistent with 09-02 conclusion "single-stage chemical is a deadlock; TWR 2.2→2.5 saves nothing". Next step requires deciding between "raise TWR (lighten/more thrust/staging)" and "keep 70t compromise" (see below).

**2026-09-03 new DLL log diagnosis (current Player.log, 70000kg build deployed, no code modified)**:
- ❌ **physicsTick = -372380 (negative and huge)**: `[网格状态]` Tick=120 already shows physicsTick=-372380. This is the root-cause candidate for "rotation phase origin / longitude wrong": `GetSurfaceState.SurfaceState` longitude `λ = λ0 + ω·physicsTick`, negative physicsTick shifts spawn ECI longitude as a whole. tile57899 evidence: spawn `位=(2652,2419,-3495)km` → back-calculated ECI λ≈-52.8°, vs λ0=17.9° → **offset -70.7°** (same pattern as previous tile111261's -100.15°: large negative).
  - Code trace: Normal initialization path of `GetPhysicsTick()` gives `physicsTick = TicksGame_init + deltaReal·scale ≥ 0`; **static code reading cannot produce negative values** (see TimeScaleManager.cs L102-117) → strongly suspect `calendarBaseTick`/`switchStartTick` persisted by [TimeScaleManager.ExposeData](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/TimeScaleManager.cs#L379-L386) mismatches current `gameStartAbsTick` after save/load.
  - **Next-session investigation**: Print all 4 values `gameStartAbsTick / calendarBaseTick / switchStartTick / currentLevel` at runtime + first init tick to locate negative source; candidate fix A: don't persist calendarBaseTick in ExposeData (force re-init on every session/load); candidate fix B: check `TickManager.gameStartAbsTick` semantics.
- ❌ **Ugly orbit insertion (inefficient ascent control law)**: In this log the rocket rose 5010→5477km (target 5500) then fell back (peak 5477km at Tick=2760, then 5473/5465), never reaching 5500 or triggering orbit insertion. Combined with previous 70000kg log: main burn reached v≈6037 (≈vC) at alt only 87km, then coast small-burns drained 6800kg and still missed by ΔR=124km; **total ascent burned ~10200 m/s and still fell short** → pitch-over pulls tanTarget toward vC too early, burning to circular velocity at low altitude so gravity loss eats all margin.
  - **False green unit tests**: `LaunchGuidanceCoreTests` (equator / 50000kg / instant impulse) masked the "high latitude 29.2° + 70000kg + finite thrust" failure.
  - **Next-session first step**: Add lat param (29.2°) + fuel=70000 to `RunAscent` to reproduce; if it fails → iterate guidance law in unit tests (e.g., during pitch-over don't pull tanTarget straight to vC, use an energy-optimal pitch curve to arrive circular; or tune vAscent/pitch-over timing); if unit tests pass → integration bug (1-step pendingImpulse lag / Controller reading velocity without pendingImpulse, see SpaceGameComp L1102-1106 vs RocketLaunchController L236).
- 🟡 **Missing diagnostic data in this log**: No `[RocketLaunch探针]` (ProbeInterval=0), no `[RocketLaunch]` detail (DebugDetailedLaunch=off), no `[ColonyMarker]` (3D view closed) → cannot verify marker/rocket positions. **Next verification round must**: open 3D view to compare yellow marker vs rocket → ProbeInterval=60 → DebugDetailedLaunch on.
- ✅ **Spawn log confirms 70000kg used** (ΔV rem=10212 = ve3500·ln(74000/4000)), spawn = current Map tile57899 (φ=28.9° λ0=17.9°), rotation initial velocity 458.5m/s (=524·cos28.9°, correct).
- 🟢 **`SyncColonyMarker` implemented but not triggered in this log**: `Window_SpaceBattleView3D.SyncColonyMarker` (bright yellow 40km glowing sphere marking colony surface ECI position, isomorphic transform with GetSurfaceState, first call prints `[ColonyMarker]` with ECI km + distance to rocket) — activates as soon as 3D view opens, used to quantify longitude/phase error.

**2026-09-02 nightly log evidence (old DLL) + fixes (important)**:
- ❌ **Both rockets exhausted fuel without orbiting**: Log `[RocketLaunch探针]` shows at fuel=0kg group1 r=5188km, group2 r=5212km, still ~287-311km short of target 5500km, then vRad turns negative and falls. **Note: this log ran the old DLL** — spawn log "ΔV余=9109m/s" corresponds to the 50000kg fuel build, meaning the "fuel 50000→70000kg + altPitchEnd 250→450km" fix **must be rebuilt and deployed to take effect**.
- ✅ **Spawn point = current ground map tile (`Find.CurrentMap`)**: `RunAscentTest(map=Find.CurrentMap)` launches directly from the currently open map tile (tile → lat/lon → ECI), replacing the previous wrong "player colony settlement" semantics; spawn log now prints "spawn=currentMap(uid, tile) φ/λ0 deg + ECI pos", button renamed to "爬升测试（当前 Map）" ("Ascent Test (Current Map)") for easy verification of takeoff point.
- ✅ Rebuilt (0 errors) and copied DLL to game Mods `PioneerFrameworkLite\1.6\Assemblies\`.

**2026-09-02 in-game verification failure root cause + fixes (important)**:
- ❌ **In-game test rocket failed to climb**: Log `[RocketLaunch]` r=5010km→4969km (falling), v=435→4436 (horizontal acceleration), 2/3 fuel burned.
- 🎯 **Root cause A (test distortion)**: Old `LaunchGuidanceCoreTests` did `vel += step.dv` per step (applying the full 5600 m/s ideal impulse in one step), masking real behavior under finite thrust (only a=F/m·dt≈36 m/s per step) → false green tests.
- 🎯 **Root cause B (control law flaw)**: When purely tracking vC, `dv=(vC·tan+300·out)-vel`; with vC=6030≫v=435 → dv direction is 96% tangential, radial thrust component ≈1 m/s² < gravity 8 m/s² → rocket can never climb vertically, only accelerates horizontally along the surface and falls. **Lower TWR is even more fatal** (Design §4.6 "slightly more dV" underestimated this).
- 🎯 **Root cause C (clarification, not a bug)**: Initial rotation velocity 524 m/s at spawn is **correct** — Group rendering already applies the "planetary frame rotation correction term" (ECI→body-fixed transform), so the surface appearing stationary in rendering is consistent with physical rotation. **Ground-to-space mapping does not need changes**.
- ✅ **Fix 1 (control law)**: `LaunchGuidanceCore.ComputeStep` changed to an explicit pitch program (gravity turn approximation): (1) low-altitude vertical takeoff `desiredVel = radial·vAscent + tangent·currentVTan` (full thrust against gravity) → (2) pitch-over linearly blends vertical target toward tracking vC with altitude → (3) high-altitude pure vC tracking.
- ✅ **Fix 2 (test model)**: `LaunchGuidanceCoreTests` changed to **finite-thrust closed loop** (each step applies a=F/m·dt along dv direction, decreasing mass, propellant constraint), matching `ComputeGroupPhysics`; added assertion "propellant remaining at arrival >1000kg" (passes all 5 azimuths).
- ✅ **Fix 3 (test rocket fuel)**: `LaunchTestScenarios` fuel 18000→24000kg (capacity 26000), measured ΔV≈7165 m/s, ~1000kg+ remaining at arrival (at 18000 only 523kg left, minor in-game physics differences would drain it).
- ✅ **2026-09-02 added "heavy rocket" spec**: Testing showed **single-stage chemical direct-to-500km ΔV≈7100 is a hard constraint** (tangential increment vC-v_surface=5506 fixed + 500km climb potential/gravity loss ~1600; pitch-over timing 250km vs 400km differs by only 35 m/s, TWR 2.2→2.5 saves nothing) — because `vAscent=500` clamp caps vertical acceleration gains, and the mass ratio penalty is exponential (at ve=3500 remaining fraction is always ≈13%). Final test rocket spec: **dry mass 4t + fuel 50t (mass ratio 13.5) + F=1.05MN (ṁ=300, TWR≈2.43)**, measured ΔV=7099 with ~2.9t fuel left after arrival for orbital maneuvers, comfortable orbit insertion. To save further fuel → only staging or higher specific impulse (ve); single-stage chemical is a deadlock.

**Implemented (2026-08-31 baseline + 2026-09-02 fixes)**:
- ✅ `LaunchGuidanceCore` (pure math core, vertical takeoff + pitch-over control law) + `LaunchGuidanceCoreTests` (finite-thrust closed loop, 21/21)
- ✅ `GetSurfaceState` (single source of truth for ground-to-space mapping): tile→lat/lon→ECI state, physicsTick basis, derived `GroundStateAtLaunch` / `SurfaceStateAbove`
- ✅ `SpaceEntityGroup.exemptPlanetCollision` (ascent-phase collision exemption + serialization): spawns at R+10km < safe radius R+100km with initial velocity 524 > landing threshold 10; otherwise step 1 is wrongly destroyed by `CheckPlanetCollision`
- ✅ `RocketLaunchController` (GameComponent): `RegisterLaunch` sets exemption → every physics step `EndBurn → ComputeStep → StartBurn(dv)` continuous guidance → inside arrival window clears exemption + `BeginCircularize` for orbit insertion; new params serialized (planetRadius/vAscent/altPitchStart/altPitchEnd)
- ✅ `LaunchFromGround` refactor: spawn state = ground-to-space mapping (replaces random-angle teleport) + TWR>1 hard check (F=ΣNetworks.Thrust, W=m·g, g=GM/R²) + registers controller (replaces direct `BeginCircularize`)
- ✅ **Test entry / logging**: `LaunchTestScenarios.RunAscentTest` (mapless pure-physics test rocket with 24000kg large tank) + `Window_LaunchTest` (test panel: one-click equator/high-lat 45° deploy, auto-open 3D view, `DebugDetailedLaunch` verbose log, `[RocketLaunch探针]` state probe interval, live active-ascent table, settlement history + orbit verification) + Gizmo "打开火箭发射测试面板" (`CompDebugShipSpawner`)
- ✅ `RocketLaunchController.ProbeState` / `LaunchProbe` / `LaunchLogEntry` (settlement history Orbited/Destroyed/CircularizeFailed, serialized max 20 entries)
- 🔵 **Pending re-verification in game**: full ascent chain (liftoff→vertical climb→pitch-over→orbit insertion, use panel one-click deploy for 24000kg rocket, verify `[RocketLaunch]` r monotonically increases), save/load (`activeLaunches` / `recentLog` serialization), TWR rejection path, debug small-tank failure path due to insufficient fuel

**Known fixes / limitations (must know)**:
- ⚠️ **§3.2 formula sign correction**: The doc formula `v(t)=rω·cosφ·(−sinλ,0,cosλ)` has the opposite sign from §2 `v_surface=ω×p` and §4.2 control tangent `Cross(up,radial)`. **Implementation follows "same direction as existing `LaunchService.tangentDir`"**: `v_surface = ω×p = rω·cosφ·(sinλ,0,−cosλ)` (`ω_vec=up·ω`, `Cross(up,p)=(z,0,−x)`). Doc formula left unchanged, noted here only.
- ⚠️ **Latitude/inclination unhandled (design gap)**: Control law has no out-of-plane term; high-latitude launches enter inclined circular orbits. Implementation follows frozen design; tests only use equatorial longitude azimuths.
- ⚠️ **Debug spec fuel 1000kg insufficient for ascent** (§4.1): TWR check may outright reject default debug rocket; in-game verification requires the large-tank test spec first (staging is deferred).

**Design aligned (conclusions of this discussion)**:
- ✅ Reference frame = **Earth-Centered Inertial (ECI)**: origin = planet center; Group position is already maintained in this frame (`SpaceGameComp` N-body branch when Planet gives `relPos = position`); ignoring revolution → frame does not move, a true inertial frame
- ✅ Rotation = planet rotates around +y inside this frame, direction naturally matches existing prograde tangent `Cross(up, radial)`; `ω = 2π/dayLengthTicks`
- ✅ Initial launch velocity = surface rotation velocity `v_surface = ω × p` (equator ≈ 524 m/s), non-zero, computed live at ignition
- ✅ Ascent phase = dedicated `RocketLaunchController` (GameComponent) + pure math `LaunchGuidanceCore.ComputeStep` (stateless, unit-testable)
- ✅ Control law = "target circular orbit velocity + radial convergence", gravity turn emerges, no explicit pitch program
- ✅ Hand off to `BeginCircularize` inside arrival window (reuses two-stage circularization)
- ✅ Atmosphere deferred (pure vacuum ballistics); ground-impact protection deferred (free-fall pass-through is fine during parameter testing)

**Out of scope for v1 (explicit exclusions)**:
- ❌ Atmospheric drag / heating
- ❌ Ground-impact crash detection
- ❌ Rocket staging (staging is a "who supplies fuel" problem, decoupled from guidance; see §6)
- ❌ Lunar surface mapping (function parameterized by `bodyId` for future use; lunar tidal locking wired later)

---

## 1. Background (Problem)

Current [LaunchFromGround](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Launch/LaunchService.cs#L101-L210) insertion is a **teleport**: it drops the rocket straight onto a 500km orbital radius at 92% circular velocity, using `BeginCircularize` to make up the remaining 8% real dV. The ground "rocket flying away" is just a Skyfaller visual effect.

This bypasses two real problems:

1. **Ground-to-space mapping**: The launch pad is on a RimWorld ground map (with lat/lon), while space physics is in an inertial frame, with no coordinate conversion between them. Currently bypassed with a "random angle".
2. **Planetary rotation**: The ground is not stationary. Body `dayLengthTicks` is currently only consumed by lighting/calendar (`CelestialBodyLayerManager`) and never enters orbital physics. Surface velocity from rotation is "free initial velocity" and the basis for future prograde/retrograde launch-site selection strategy.

Value of this design: implement real ground-to-orbit ascent so launching is a **process**, not a **teleport**, while laying down a single source of truth for future ground-to-orbit round trips (landings targeting a moving surface point).

---

## 2. Core Concepts

| Concept | Definition |
|---|---|
| **Earth-Centered Inertial (ECI)** | Origin = planet center, axes fixed in inertial space. Group positions are already maintained in this frame (existing code). Ignoring revolution → frame is stationary, Newton's laws hold directly |
| **Planetary rotation** | Planet rotates around +y inside this inertial frame at angular velocity `ω = 2π/dayLengthTicks` (rad/s, 1 tick = 1 second). Origin stays fixed; only surface points rotate |
| **Surface point inertial state** | Time-varying `(p, v)` in inertial frame for a surface point at latitude φ, longitude λ₀: `λ(t) = λ₀ + ωt`, `v = ω × p`. **Non-inertial effects (Coriolis/centrifugal) vanish automatically** — because physics runs in the inertial frame, no artificial modeling needed |
| **Rotational initial velocity** | A rocket sitting on the launch pad already carries `v_surface = ω × p` (equator ≈ 524 m/s), while 5500km circular orbit ≈ 6030 m/s → ~8% of insertion velocity for free |
| **Ascent phase** | Continuous burn from spawn `(r≈R, v≈524)` to target circular orbit `(r=R+500km, v≈6030)`. Starting point is not on any analytical orbit; requires continuous thrust + TWR>1 |
| **Continuous guidance** | Closed-loop control recomputing desired velocity delta every physics step (isomorphic to boarding BoardingManager), no throttling, no deadband oscillation |
| **Gravity turn (emergent)** | Early climb has large radial convergence term → burn pitches up; approaching target, tangential vC dominates → burn automatically tips horizontal. **No explicit pitch program** |
| **Target orbit convergence** | Desired velocity = target circular velocity + convergence term toward target radius; decays with distance to decelerate automatically without overshoot |

---

## 3. Ground-to-Space Mapping Contract (Single Source of Truth)

### 3.1 Reference Frame and Rotation Conventions (Frozen)

1. **Axes and plane**: Rotation axis = +y (north pole), equatorial plane = xz (matches existing orbital plane, XML `orbitNormal=(0,1,0)`).
2. **Direction**: `ω = 2π/dayLengthTicks`, positive around +y; East = `Cross(up, radial)`, i.e. rotation tangent. Verified same direction as existing `LaunchService` `tangentDir`; **no coordinate convention changes needed**.
3. **Time**: Rotation phase uses **physicsTick** (same source as orbital physics; cannot use realTick — lesson from near-Moon reference frame drift).
4. **No caching**: At ignition time, compute `p(t)/v(t)` live using current physicsTick (launch pad moves with rotation).

### 3.2 Single-Source-of-Truth Function (To Be Implemented)

```
GetSurfaceState(bodyId, φ, λ₀, t) → (p, v)
  ω = 2π / dayLengthTicks(bodyId)
  λ(t) = λ₀ + ω·t
  p(t) = r·( cosφ·cosλ,  sinφ,  cosφ·sinλ )
  v(t) = r·cosφ·ω·( -sinλ,  0,  cosλ )

Derived:
  GroundStateAtLaunch(pad, t)   // launch pad → (φ, λ) → inertial state, computed live at ignition
  SurfaceStateAbove(p, alt)     // spawn point = p + radial·alt, inherits v_surface
```

- **tile → lat/lon**: `Find.WorldGrid.LongLatOf(tile)` → `(longitude x, latitude y)`; frozen "world longitude 0° = space +x" (may include an arbitrary constant phase as long as self-consistent).
- **Ignore in-map offset**: Launch pad lat/lon = containing tile center (a few meters offset is negligible against a 5000km radius).
- **Parameterized by `bodyId`**: Moon (tidally locked, dayLengthTicks=160000) can reuse directly for future lunar base / lunar launch; lunar surface in inertial frame is "revolution + rotation" combined, parameter slot reserved now.

### 3.3 Spawn State

```
pos_rocket = SurfaceStateAbove(p_surface, alt)   // alt very small, e.g. 10km
vel_rocket = v_surface                            // inherits surface velocity, not yet altered by thrust
```

---

## 4. Ascent-Phase Guidance (Core)

### 4.1 Real-World Constraints (Feasibility Prerequisites)

- **TWR > 1**: Surface `g = GM/R² = 8 m/s²`. Chemical engine `F = ve·ṁ = 3500×20 = 70kN`; for 2t total mass TWR≈4.4, sufficient. **This is a hard check at ascent start**.
- **Fuel budget reality**: Total ΔV to 5500km circular orbit ≈ **7000-9000 m/s** (tangential 6030-524 + potential ~2700 + gravity loss ~1500+). Chemical ve=3500 → mass ratio e^2.4≈11, fuel = 10× dry mass. Current debug spec (fuel 1000kg) is nowhere near enough.
  → Conclusion: **Staging is not a nice-to-have added later; it is the prerequisite that makes ascent feasible**. However, guidance and staging are **completely decoupled** in code (controller only knows `IPropulsionSource`, switching to active stage in the future). Write guidance first, add staging later.

### 4.2 Control Law (Pure Math Core, Decoupled from RimWorld, Unit-Testable)

```
// LaunchGuidanceCore.ComputeStep(pos, vel, GM, params) → (dv command, arrived flag)
vC        = sqrt(GM / r_target)                       // target circular velocity (constant)
radialOut = pos.normalized
tangent   = Cross(up, radialOut).normalized           // local prograde (same direction as rotation)
deltaR    = r_target - |pos|
vTan      = vel·tangent                               // current tangential velocity
alt       = r - planetRadius                          // altitude above surface
radialSpeed = clamp(deltaR / τ, -vRadMax, +vRadMax)   // radial convergence (pitch-over / high-alt only)

// Explicit pitch program (gravity turn approximation, 2026-09-02 fix):
//   ① alt < altPitchStart (vertical takeoff phase):
//        radialTarget = vAscent           full vertical climb, fighting gravity
//        tanTarget    = vTan              keep tangential velocity (prevent sudden jump)
//   ② altPitchStart ≤ alt < altPitchEnd (pitch-over phase):
//        t = (alt - altPitchStart)/(altPitchEnd - altPitchStart)
//        radialTarget = vAscent·(1-t) + radialSpeed·t    vertical → convergence
//        tanTarget    = vTan·(1-t)     + vC·t            current → vC
//   ③ alt ≥ altPitchEnd (high altitude): radialTarget = radialSpeed, tanTarget = vC
desiredVel = radialOut·radialTarget + tangent·tanTarget
dv = desiredVel - vel
if |dv| < deadband:  return (zero, arrived=false)     // do not burn
else:               return (dv,  arrived=…)

Arrival check (hand off to orbit insertion only inside window):
arrived = |deltaR| < tolR and ||vel| - vC| < tolV
```

**Why pure vC tracking fails (2026-09-02 lesson)**: `dv=(vC·tan+300·out)-vel` at low altitude where v≪vC points ≈96% tangentially; radial thrust component (≈1 m/s²) cannot overcome gravity (8 m/s²) → rocket accelerates horizontally along the surface and falls, never climbing vertically. Must explicitly take off vertically first, then pitch over gradually.

**Stateless controller**: No integrator, no history; each step depends only on `(pos, vel, params)`. Pure function → unit-testable, no drift on save/load.

### 4.3 Physics-Side Reuse

Each step, the controller runs on the group: `EndBurn()` (clear residual) → `StartBurn(dv)` (`burnUseRcs=true` full-vector, no alignment). Actual thrust / propellant consumption / mass change still run in the `HasActiveBurn` branch of [ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813) — **non-circular starting points already work; no new physics needed**.

### 4.4 Frozen Parameters (Initial Values, Tunable in Unit Tests)

| Parameter | Value | Description |
|---|---|---|
| `r_target` | R + 500 km | Matches existing insertion altitude |
| `τ` | 600 s | Radial convergence time constant |
| `vRadMax` | 300 m/s | Radial convergence speed cap (controls gravity loss) |
| `deadband` | 0.5 m/s | Same order of magnitude as `nodeDV` threshold |
| `tolR` / `tolV` | 10 km / 10 m/s | Arrival window (reuses `CircularizeDvThreshold`) |
| `vAscent` | 500 m/s | Target climb velocity during vertical takeoff (added 2026-09-02) |
| `altPitchStart` | 20 km | Pitch-over start altitude above surface (added 2026-09-02) |
| `altPitchEnd` | 250 km | Pitch-over completion altitude above surface (added 2026-09-02; measured 250km vs 400km differs by only ~35 m/s, timing barely affects ΔV) |

### 4.5 Handoff

When `arrived` is true → controller clears burn → calls [BeginCircularize](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L1962). It has built-in propellant feasibility check + two-stage real circularization: if guidance is already near-circular it completes for free (`nodeDV < 0.5`), if slightly off it adds one real burn. **Safe handoff, no new logic needed**.

### 4.6 Known Trade-offs (Declared Upfront, Not Fixed Now)

Piecewise pitch (vertical takeoff → pitch-over → track vC) costs slightly more dV than an energy-optimal gravity turn, but is good enough for gameplay and extremely robust. **The old pure vC tracking crashes at low TWR (2026-09-02 proven) and is deprecated.** For higher efficiency in the future: phase 1 climbs to a transfer-arc apoapsis, phase 2 circularizes — requires an extra planning layer, not done now.

---

## 5. Architecture Overview

```
LaunchFromGround (refactored)
  └─ GroundStateAtLaunch(pad, t) → spawn (p+alt, v_surface)    // ground-to-space mapping, replaces random-angle teleport
       → create group/entity/pocket map (existing)
       → TWR check (F > m·g)
       → RocketLaunchController.RegisterLaunch(groupId, r_target)
            ↓ every physics step
RocketLaunchController (GameComponent, isomorphic to BoardingManager)
  ├─ Dictionary<int, LaunchGuidance> activeLaunches   // groupId → runtime state (serializable)
  └─ For each activeLaunch:
       LaunchGuidanceCore.ComputeStep(pos, vel, GM, params) → dv / arrived
       │  ├─ arrived → clear burn → BeginCircularize → remove activeLaunch
       │  └─ not arrived → EndBurn → StartBurn(dv) (full-vector, physics runs in ComputeGroupPhysics)
Physics / Propellant
  └─ Existing pipeline throughout: N-body free flight + burn gradual release + IPropulsionSource propellant consumption
```

**Responsibility boundaries**: `RocketLaunchController` does **NOT** do — entity/group creation (belongs to launch chain `LaunchService`), physics integration (belongs to `SpaceGameComp`), coordinate mapping (belongs to single source of truth `GetSurfaceState`), orbit insertion settlement (belongs to `BeginCircularize`). The controller only does "issue burn / clear burn / check arrival".

---

## 6. Decoupling from Staging (Clear Boundaries)

- Guidance controller only knows `IPropulsionSource` (currently `SpaceMapComp` virtual propulsion / entity `PropulsionData`; in future switches to active stage's propulsion source). **Staging = switch propulsion source + dry mass step jump**, with no impact on control law.
- Staging options (deferred): Option A logical staging (`StageData[]` inside Part, separation = dry mass -= stage + ve/ṁ switch, callback `IRocketStageHooks.StageSeparate` for recovery) vs Option B physical staging (group holds multiple stage entities). Unless we need "jettisoned boosters become collidable debris", Option A is sufficient.
- **Staging design finalized (2026-10-12): `运载火箭分级与回收设计-20261012.md`.** Key points: staging structure = one field in player design data (`RocketPartSpec.stageIndex`, per-stage params derived from parts, no new stage table); separation = switch network + dry mass jump + **symmetric** box shrinkage (`positionShip` always 0); recovery chain trigger moved from "at launch" to "at end of that stage's mission" (staged = at separation, single-stage = at orbit insertion); trigger = automatic on propellant depletion (manual deferred).
- Fuel budget reality (§4.1) is the primary driver for staging: first stage chemical exits atmosphere (ΔV~4500, mass ratio 3.7), upper stage nuclear thermal / ion (Defs already have ve=9000 / ve=30000) circularizes (ΔV~3000, mass ratio 1.4).

---

## 7. Verification (Criteria for "Code Complete")

Pure math unit tests simulating the closed control loop (`LaunchGuidanceCoreTests`, modeled after `BurnCoreTests` / `NBodyTests`):

1. **Convergence**: run 0~tens of thousands of seconds, assert `r → r_target`, `|v| → vC` converge
2. **Stability**: no oscillation / no overshoot (radial velocity decays monotonically)
3. **Budget**: total propellant consumption ≤ budget (estimated with `BurnCore`)
4. **Multiple azimuths**: converges across different launch azimuths

In-game verification (deferred): launch pad → rocket actually climbs → enters orbit, log asserts `LaunchGuidanceCore` arrival window triggered.

---

## 8. Todo (Implementation Order)

- [ ] `LaunchGuidanceCore` pure math core + `LaunchGuidanceCoreTests` (smallest verifiable unit, land first)
- [ ] `RocketLaunchController` (GameComponent, register / per-physics-step / serialize / remove)
- [ ] Single source of truth for ground-to-space mapping `GetSurfaceState` (including tile → lat/lon mapping, physicsTick basis)
- [ ] `LaunchFromGround` refactor: spawn state replaces random-angle teleport + TWR check
- [ ] In-game verification: climb → orbit insertion → save/load
- [ ] (Deferred) Staging Option A: **design finalized → `运载火箭分级与回收设计-20261012.md` (not started)**
- [ ] (Deferred) Reuse lunar surface mapping

---

## 9. Design Decision Log (Discussion Log)

| # | Decision | Conclusion | Rationale |
|---|---|---|---|
| 1 | Reference frame | **Earth-Centered Inertial (ECI)**, origin at planet center, ignore revolution | Consistent with existing Group position maintenance; Newton's laws hold directly in inertial frame, non-inertial effects vanish |
| 2 | Rotation modeling | Planet rotates around +y, ω = 2π/dayLengthTicks | Surface point inertial state is time-varying `(p, v)`, initial vel = v_surface; naturally aligned with existing prograde tangent |
| 3 | Rotation phase time basis | **physicsTick** | Same source as orbital physics, avoids realTick drift in Fast/Combat modes (near-Moon frame lesson) |
| 4 | Ignition time | Compute `p(t)/v(t)` live, no caching | Launch pad moves with rotation |
| 5 | Ascent guidance | Dedicated `RocketLaunchController` + pure math `ComputeStep` | Generalization of boarding continuous guidance: target changed from "point" to "orbital state"; no throttle, no oscillation, unit-testable |
| 6 | Gravity turn | Emergent (radial convergence + tangential vC convergence) | No explicit pitch program, robust |
| 7 | Handoff | `BeginCircularize` inside arrival window | Built-in feasibility check + two-stage circularization, no new logic |
| 8 | Atmosphere | Deferred (pure vacuum ballistics) | Drag/heating is an independent model; avoid doubling ascent complexity |
| 9 | Ground impact protection | Not done | During parameter testing, free-fall pass-through is fine |
| 10 | Staging | Decoupled from guidance, deferred; **design finalized in `运载火箭分级与回收设计-20261012.md`** | Guidance only knows `IPropulsionSource`; staging = switch propulsion source + dry mass step jump; Option A preferred |
| 11 | Controller ownership | GameComponent (following BoardingManager) | Consistent lifecycle / serialization mental model |
| 12 | Arrival window | Reuse `CircularizeDvThreshold = 10` | Consistent parameters, reduced cognitive load |
