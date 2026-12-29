> [English Translation](#english-translation)

---
design_type: design
created_at: 2026-08-30
revised_at: 2026-09-06
---

# 先驱框架Lite（PFL）导弹（自主武器平台）系统设计

> 创建日期：2026-08-30
> 定位：太空战斗的**自主制导武器**——导弹既是"制导炮弹"，也是"可在轨埋伏/交会的自主飞行器"。巡航段走轨道力学（可变轨静默待机），终末段火炬冲刺，与空间站对射（远程直瞄）、跳帮（近距夺取）构成完整攻防纵深。
> 参照：跳帮系统（BoardingManager 专属引导 + 无 Map 实体全链，同一套实体模型）、dV/工质链（`PropulsionData` + 群级 burn 扣料，[SpaceGameComp.ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813)）、轨道物理全链（`RendezvousPlanner` / `Gooding` / `ManeuverPlanner`）。
>
> **状态标记**：⬜ 待办 ｜ 🔵 进行中 ｜ 🟡 待验证 ｜ ✅ 已完成 ｜ ⚪ 已废弃

---

## 0. 施工状态（2026-08-30）

> **当前：设计冻结，未动工。本文档固化完整方案，待开工。**

**设计已对齐（本次讨论结论）**：
- ✅ 燃料模型 = 直接接 dV 体系（`PropulsionData` + 工质注入，烧完 `RemainingDeltaV` 归零）
- ✅ 制导模型 = 卫星巡航 + 火炬终末（单向火炬，可变轨埋伏/交会/静默待机）
- ✅ 导弹 = 无人机统一实体（`AutonomousVehicle` + 行为 profile 分层）
- ✅ 发射 = 继承母船状态向量，**无圆轨平台约束**（圆轨只是 Loiter 子状态）
- ✅ 弹群 Group（`entityIds` 多实体合并表示，复用现有能力）

**关键实现偏差记录**（相对早期设想）：
- ~~导弹不参与全局碰撞池（O(n²)→O(n)）~~ **否定**：误伤是玩法，物理一致性不让步。改为**弹群合并 Group**（共线弹共享质心/碰撞/制导），性能靠合并表示而非排除出系统。
- ~~导弹发射要求圆轨平台~~ **否定**：这是执行者自加的伪前提。发射 = 继承母船 group 的 pos/vel 状态向量（`CreateTransitVehicle` 已踩通的模式），自由飞/圆轨/战斗均可发射。
- ~~导弹 = 纯火炬弹道~~ **修正**：巡航段走轨道力学（可变轨埋伏/交会），终末段才是火炬——"兵者轨道也"的正统表达。

**对账修订（2026-09-06，只改文档不动代码）**：冻结一周后（8/30→9/6）将文档「已核实 API」与当前代码逐条对账，修正实质偏差，本稿重新作为设计冻结基准。修订结论：

- ❌ **`ConsumeGroupDeltaV` 不存在** → 全文档改写为真实 burn 链：群级 `StartBurn(dV)` + [SpaceGameComp.ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813) `HasActiveBurn` 分支按工质网络流率扣料 + 燃尽 `BurnExhausted`（§4/§5/§7/§12/§附）。
- ✅ **弹群 dV 模型定稿：单等效体 + 解离克隆**（§5.1）——巡航段整群按 1 枚标准弹跑（单源 burn，**物理核心零改动**），发射按 N 份结算成本；解离 = 以领弹当前状态快照克隆 N 个独立子 group，子弹 `PropulsionData.mass` = 领弹当前剩余（同步同率燃烧故余量一致，天然守恒）。~~共享 dV 池~~ / ~~均摊扣料制~~（同日早稿）作废。
- ✅ **`FireWeapon` Missile 分支两条硬性分叉**：不切 Combat 档、不做弹道提前量（§6）。
- ⚠️ **`SlowDownData` / `missileFuel` 秒数语义是陈旧名词**（代码无对应）→ 统一为 `PropulsionData`（`PropellantDef` + `ve` + `massFlow` + kg 存量）表述；`missileFuel` 保留但重定义为「单枚注入工质 kg」（§4/§附）。
- ⚠️ **前置梳理（2026-09-06 定稿后）**：M4 的 F1-2（机动消耗 dV 闭环验证）在 TODO 仍 ⬜，但导弹巡航 burn 走火箭发射已踩通的单源路径 → **不再是导弹硬前置**（仅 M4 收尾项）；F2/F3 炮塔→3D 射弹→爆炸代码就绪；开工顺序见 §14。
- ✅ **命中语义定稿（撞击式 + AABB 转化交接，同日续议）**：导弹攻击 = 物理撞向目标；导弹 group 被扫掠检测与碰撞体 AABB 相交 → **先生成"弹头射弹"（继承方向/速度/位置）再销毁导弹**，由射弹在最早接触点接管结算（连续 slab 精确 part 命中 + part HP 大额 + F3 Map 落点 + 弹头 AoE，§10）。有 Map 目标可在定位机处复用"精确炮击"给弹着偏置。
- ✅ **"不打地板当命中"已验证**：现有射弹（`ProjectileInstance`）无任何"地板/平面即命中"路径——唯一命中判据 = 连续 slab 撞上碰撞体，未命中只走寿命超时脱靶；Map 内 `PFProjectile3D` 是命中**后**生成的落点视觉弹（y=0 落点属表现层）。红线已记入 §10。
- ✅ **转换顺序补充（同日）**：**先生成弹头射弹、后销毁导弹**——方向/速度/位置直接从尚存导弹拷贝（含 3D y），无空窗。高度求证：RW 原版射弹恒在 `def.Altitude` 高度水平飞（两端 Yto0），**不在严格 y=0**；我们 3D 弹全程保留真实 y、无拍平，y=0 仅 Map 落点视觉层（§10）。
- ✅ **行为模型再定稿（同日二轮）：指挥模型（Mission 制）**——只有撞击自动，撞击前的部署/机动由玩家（或日后 AI）指挥；甩锁/目标失活 = 中止回 Standby + 上报。写码前 A/B 档待定点已逐条敲定，见 **§0.2 K1-K10**；§1-§3/§6-§9/§13/§14 已同步改写。
- 基础链状态（8/30 后已修毕，导弹依赖更干净）：跳帮泄漏/NRE、炮塔 `TurretMount`/`TurretBinding` 缺 `IExposable`、physicsTick 负数、圆轨最小半径校验——全部修复验证。
- 🔵 **开工进度（2026-09-06 夜，§14 待办第 1-2 项启动）**：① Def 层落地——`MissileDef.cs`（K2/K11 载体）+ `WeaponDefs.xml` 补 `missileDefName=PF_Missile_Standard` + `missileFuel 60→2000`（重定义口径）+ 新建 `MissileDefs.xml`（PF_Missile_Standard 实例）；② **FireWeapon Missile 分支已完成**（§14 待办第 2 项）——领弹弹群创建（单等效体）+ 出生点出膛外推避母船（K1 slab）+ 继承速度/不做提前量/不切档 + ammo 补扣 N + `AutonomousVehicleManager`（**最小骨架**：登记/编号/volleyId/Mission 数据/序列化/失效清理，**无制导**）+ 调试场景 `SpawnMissileLaunchTest`（DebugHub「导弹」区块）。③ **后置不变**：制导/解离克隆/转化交接/Map 范围爆炸/控制面板均未动工；`coneDegrees`/`maxAngularRateDegrees` 未落地（D15 底座为常量）。编译 0 错误（Release，新代码 0 警告）。
- 🔵 **转化交接已完成（2026-09-06 深夜，§14 待办第 3 项）**：撞击式命中语义全链落地——`CheckShipCollisions` 新增导弹识别分支（manager 反查，K9）：**导弹打谁都转为射弹**（§10「转化对任何碰撞体生效」落实：普通船 / 异 volley 导弹 / 友军一律走 `HandleMissileContact` 先生成弹头射弹后销毁；导弹-导弹互撞 = 双方各自转化、双双销毁，弹头互相无碰撞可继续命中第三方或脱靶）、同 volley 兄弟永久排除（K1）、分支位于 tunneling/跳帮分支**之前**（导弹参与的重叠先消费，不落 ResolveTunneled/跳帮/通用船-船语义）；销毁经 `destroyedMissiles` 收集延后到 pair 循环外——字典懒迭代器内 DestroyGroup 会抛异常；`CheckSegmentGroupHit` 两个挂点：目标 group 是导弹 = 拦截就地引爆（`ExplodeMissileAt`，射弹路径内销毁安全——「被打」不转射弹，§10 拦截语义）、弹头射弹命中 = `HandleWarheadImpact`（3D AoE 伤害/冲量/视觉，part 大额直扣与 F3 Map 落点复用现链）；`ProjectileInstance` 加 isWarhead/blast 参数字段；`VehicleRecord` 加 missileDefName/weaponDefName（弹头参数与 weaponDef 引用来源）；MissileDef 加 `blastImpulseEnergy`。调试场景 `SpawnMissileImpactTest`（1.5km 近距受控撞击，~5s 必中）已接入 DebugHub。编译 0 错误（Release，新代码 0 警告）。**游戏内日志已实证发射闭环**（18:58 会话：3 发齐射全部成功、出生外推 39m/9m、Mission=Attack、零碰撞零异常）。
- 🔵 **Attack 终末撞击已完成（2026-09-06 深夜，§14 待办第 5 项首拆）**：导弹会自己撞人了——`AutonomousVehicleManager.TickAttack`（每物理步）：目标失活 → 中止回 Standby + 上报（K6）；表面距（K4 口径 = 质心距 − 目标 AABB 半径）> `MissileDef.homingEngageDistance`（100km）→ 惯性巡航不点火（**远距交会/变轨 = 复用旧功能**：玩家 ManeuverPlanner/RendezvousPlanner UI、引导引擎 RegisterApproachGuidance/RegisterRendezvousGuidance——导弹群是普通 group 直接可用）；≤ 边界 → 终末**纯追踪火炬制导**（desired = 目标速度场 + 视线×terminalSpeed，不抵消轨道速度；每步 EndBurn→StartBurn，D15 物理自动转向-收心-主网点火）；燃尽预检（K5 惯性弹）。配套：`SpaceEntityGroup.maxAngularRate` per-group 覆盖（默认 5°/s → 导弹 20°/s，否则追导跟不上）+ 序列化；导弹出生姿态主推轴（-Z）对准出膛方向（省初始 90° 大转向）；**弹头出生点 = 导弹本步段与目标扫掠盒首交点**（高速步长 ~1.6km >> 目标盒，原"当前位置"出生会在盒后 miss——落实文档"最早接触点"）。DebugHub「详细导弹制导日志」开关。编译 0 错误（新代码 0 警告）。后置：解离、甩锁解健康度、aimOffsetLocal、一阶外推/比例导引优化、控制面板。
- 🔵 **终末制导收敛重写（2026-09-07，Attack 段）**：异轨靶 16 连发（36km 斜距 = 切向 20 + 径向 30）同一失败模式暴露制导缺陷——全部在 1.4-5km 处飞越擦过（接近率 +700~+1090 一个制导周期内翻成 −460~−780），随后 2-14km 振荡烧光 2000kg 工质。根因 = 旧"推力主导直扑 desired = tVel + 朝提前方向×900"（PN 视线率版，θ 饱和 20°）：① 横向修正带宽仅 900·sin20°≈308m/s，而异轨目标（真实交战形态）横差实测 1000-1800m/s，3-5km 处 tGo 只剩 3-7s 修不完；② aim 只允许偏视线 ≤20°（需要 70°+），近距离瞄准误差 = 距离×sin20° = 公里级。重写为**横向匹配 + 接近巡航**：每步 dv = −vPerp×0.8（相对速度场横向分量归零 → 与目标同步横移、视线锁定、无需提前角）+ 接近率 <300 时沿视线补冲刺至 ~450（只加不减——火炬倒推需 180° 掉头 9s+ 不可行；接近率偏高不刹车直接撞线，扫掠盒+时间对齐复核本就支持高速撞击）。收敛形态 = 速度指向目标、视线不再旋转 → 直线命中无过冲；几何不可达（同轨追尾/逃逸）仍由追丢中止兜底。删除 VehicleRecord.losPrev（PN 残留字段）。编译 0 错误。**19:53 纯径向命中轮次证明几何可达，本次是制导收敛缺陷而非轨道不可达**。
- 🔵 **碰撞漏检修复（2026-09-07 二轮，Attack 段）**：新制导收敛后仍打不中，日志实证更尖锐——V1 到达表面距 0.7km、横差 2m/s、接近 479m/s 的**完美直撞线**却零碰撞飞越，LOS 翻转后制导反复 180° 掉头追逐（每轮 ~250kg，8 轮烧光 2000kg）。根因在碰撞链的**球包围快筛**（CheckShipCollisions）：判据 = 步末质心距 > 半径和 → `continue`。物理步 2s × 相对接近率 479m/s = 单步相对位移 958m，大于目标球区跨度（±57m）——导弹整步从目标一侧穿到另一侧、步末已在另一侧 209m → 被误拒，扫掠并集检测与段级时间对齐复核（MissileSegmentHitsTarget，本为权威判定）永远没机会执行。此前 1.5km 撞击测试能中 = 接近率低（步末落在球内），掩盖了该采样孔。修复：含导弹的 pair 豁免球快筛（GetRecord 判定），交段级复核权威判定。编译 0 错误。**启示：球快筛"步末距离"判据对一切"单步相对位移 > 球区直径"的高速对有采样孔**（船-船 tunneling 同型风险，后续考虑用段级复核统一收口）。后续测试证明该修复本身正确（穿越步复核可达），但不足以命中——真正的总根因见下条（tick 顺序）。
- 🔵 **组件 tick 顺序根因修复（2026-09-07 三轮，总根因）**：碰撞豁免后仍不中，探针日志（制导行带 tick+双方 pos）揭穿真相——**制导与碰撞读到的导弹位置差 2s（一个物理步）**：t=366 制导弹pos 与 t=368 碰撞 prevG3 差 5506m；同 tick 制导报"表面距 0.7km 直撞线"、碰撞实测 2.6km，导弹真实航线从没穿过目标盒（碰撞检测一直是对的，制导数据也自洽——错在测量时刻）。根因 = **GameComponent tick 顺序无契约**（RimWorld `FillComponents` 反射收集 `AllSubclassesNonAbstract` = 并行 LINQ 无 OrderBy；实测该次运行序 = AutonomousVehicleManager → SpaceGameComp → CombatManager，不可依赖）：物理推进（SpaceGameComp）夹在两者之间，制导（AVM）读到推进前旧位置、碰撞（Combat）读到推进后新位置，同 tick 错位 2s。导弹 2753m/s × 2s ≈ 5.5km 位置误差 → 制导把导弹引向"旧位置看到的 0.7km"，实际导弹在 2.6km 外被下令掉头，永远打不中（解释此前所有轮次"到达 0.7-2km 就飞越"）。**修复：每物理步消费者统一由 SpaceGameComp 在物理推进完成后驱动**——`OnPhysicsStepCompleted()` internal 方法：SpaceGameComp 推进块末尾调 CombatManager（原 %2 物理步块：projectiles/weapons/sync/collision/时间缩放）与 AutonomousVehicleManager（prune+Mission 执行）——所有消费者同 tick 同位，顺序依赖消除。编译 0 错误。**启示：RimWorld GameComponent 无 tick 顺序保证（反射按全名字母序，且可能随程序集变化）——凡"同 tick 读物理位置"的消费者必须挂在推进后，禁止各自 %2 自行 tick。**
- 🔵 **Attack 终末强制 Combat 档 + 命中实证（2026-09-07 四轮）**：用户定稿——**"有导弹在终末段"与"射弹在飞"同级，成为强制 1/60 流速的 flag**（否则 60× 现实流速下玩家看不清导弹冲刺与撞击）。AVM 加 `HasActiveAttack`，接入三处既有机制：`CombatManager.ManageProjectileTimeScale`（主动降速请求，60 tick 限频）、`SpaceGameComp` 240-tick 流速检查（保持 Combat 不恢复期望档）、`TimeScaleManager.IsInCombatAction`（拦截回 Normal 命令）。未动 `IsBattleActive`（避免波及炮塔索敌 EngageGroups 语义）。**时间语义澄清：PFL 中 1 tick = 1 游戏秒（日志实证：引擎 60kg/s×2s=120kg/物理步、导弹 2tick 位移 5506m=2753×2s）；档位 = Normal 1×(1 tick=1 游戏秒=1/60 现实秒，即 60× 现实)、Combat 1/60×（1 游戏秒≈1 现实秒，交战自动切入）、Fast 8×。** ⚠️ flag 首版按"mission==Attack 且未燃尽"判定——V8 G10 错时机下 Attack（导弹已飞出 8 万 km 巡航）仍挂 Attack → 全场景锁死 1/60（09-07 日志实证）→ **收敛为"仅已进入终末段"（attackStartSurface>0）**：巡航 Attack 仍是普通航天器，不锁时间；中止/命中/燃尽自然清除。**游戏内实证（13 连发）**：6 发命中 G2（G3/G4/G8/G9/G11/G12）——全部 0.0-0.2km 表面距直撞线 → `[导弹撞击]` → slab HIT（tEntry=0.000、船壳入口局部坐标精确）→ `[弹头命中]` damaged 结算；命中时残余燃料 ~1996kg（收敛 coast 效率，2000kg 满罐对当前交战足够）；两观察：① G6-G7 同路径追尾互撞（连发间隔 ~50-90 tick 太密 + 异 volley 无排除）= 双方各自转化、弹头 120s 超时脱靶（飞行 327km）——物理正确，玩法提示拉开连发间隔/将来齐射散布；② 空间站目标（不可摧毁 Part + Map 载体）多次直扣 800 仅 damaged=1/2——弹头对空间站的伤害语义待玩法定。**日志收敛**：诊断期"导弹对无门控碰撞日志"在 Combat 档（现实 30Hz × 每对）刷屏 8725 行/次测试拖垮内存（日志尾部 Unity 内存 dump）→ 恢复全局 30 tick 门控并删除 `[导弹复核]` 探针（使命完成——制导行已带 tick+双方坐标，日常诊断够用）。编译 0 错误。**至此 Attack 全链闭环（发射→Following→Attack→异轨收敛→直撞→转化→弹头命中→AoE）已在 Combat 档下全程可视实证。**
- 🔵 **精确打击（弹着偏置）+ 弹头 Map 范围爆炸（2026-09-07 五轮，§14 收尾 A 项）**：① **aimOffsetLocal 落地**——`VehicleRecord.aimOffsetLocal`（目标局部米 y=0，序列化）+ 发射链透传（`FireFromMapBuilding`/`FireWeapon`/`FireMissileWeapon`/`RegisterMissileLeader` 可选参数，零默认零回归）+ 指令链语义（IssueCommand 带参写入/同目标保留/换目标清零；SyncFollowerTargets 跟随换目标同步清零）+ `TickAttack` 瞄准点 = 目标锚点 + `DVector3.Rotate(offset, e.Rotation)`（随目标运动/姿态保持贴格，制导收敛到船壳上该格上方 → 撞击与爆炸落于所选格）；② **发射器精确打击点 UI**——`CompMissileLauncher` 镜像定位机精确炮击：Gizmo「设置精确打击点」→ 带 Map 敌舰 FloatMenu → `CameraJumper` 跳图 + `Find.Targeter` 点选格 → 存 groupId/cell/局部偏移 + 红色标记 Mote（重设先销毁旧标记，修定位机小坑；CompTick 补标记/目标失活自动清除）；发射器运行状态（手动目标/精确点）补存档（此前不存盘）；③ **Map 范围爆炸自实现（§14 待办勾选）**——`CombatManager.SpawnMapWarheadBlast`：命中映射格为心、半径 blastRadius 米线性衰减（与 3D AoE 同口径），格上建筑/Pawn Bomb 伤害（先收集后结算防遍历中销毁）；**爆炸条件（用户定稿）：命中处地板不是"太空"**——奥德赛 DLC TerrainDef `Space`（`defName`/`HasTag("Space")` 判定），中心太空 → 整体跳过，半径内太空格跳过；视觉 = 纯 Fleck（中心爆闪 + 近场火光亮/火花抽样，GenExplosion NRE 规避）；④ 控制面板目标列表标注「[有图]」。编译 0 错误（Release，新代码 0 警告）。⚠️ 未做游戏内验证（本次为编码轮），且 Map 爆炸半径 1500m >> Pocket Map 尺寸 = 命中即近乎整图受损（米口径物理一致，数值待实测调优）；拦截/自毁 3D 爆炸波及 Map（ExplodeMissileAt）与解离克隆（N>1）仍后置。
- 🔵 **弹群治本（思路 A，2026-09-08 七轮）：每弹自带满罐 + 物理 N 源聚合（§5 落地）**。前一轮"油箱实体制"实现（N 倍工质集中在领弹 + 阵亡移交/解离平分记账）经用户评估后整体撤销——"领弹死亡即单点故障"的补丁本质是给"group = 单飞行体"的推进假设打的补丁。本轮治本：**每枚导弹自带标准满罐**，物理核心新增 `GroupPropulsionAggregator : IPropulsionSource`（Base/Core/ 新文件）：按 (工质, 主网/RCS) 合并组内全部实体引擎网络（同构 → ṁ×N、ve 不变）、`TryConsumePropellant` 沿实体分摊扣料、存量/容量 Σ——`ComputeGroupPhysics` 本体零改动（纯接口驱动）；仅 `GetGroupPropulsionSource` 加"无 Map 多推进实体 → 聚合器"分支（单实体/火箭/Map 热路径零变化）+ `GetMainThrustWorldAxis` 去 `as SpaceEntity` 强转改扫实体（弹群同构同姿态，单实体逐字节等价）。**记账全部消失**：实体阵亡 = 燃料/质量/推力随实体自动收缩（`RemoveMissileEntity` 退化为 remove + 计数）；解离 = 纯搬实体（`DissociateVolley` 无分账无补装）；合并期玩家排机动的群级 burn 天然精确。其余沿用用户四问拍板：发射 1 group N 实体 + 正方形阵列散布（格距 `safetySpacingMeters`=2km = AoE 致死带×裕量、边长 ≤`arraySideLimitMeters`=10km，超限压间距强建提醒一次）、**终末接管即解离**（克隆记录同 volleyId/偏置；拆出后各自从自身表面距起算、沿航向队列错峰到达——前弹 AoE 打不到后到兄弟）、发射器「齐射数量」滑杆 1..32（0 = 跟随武器 Def）。碰撞/拦截逐实体化：pair 并集盒只作粗筛 + `ResolveEntityContacts` 逐实体时间对齐复核（10km 阵列空当不误转化；真接触单枚独立转化离群、组空才销毁）；拦截命中弹群 = 只引爆被命中那枚（爆心 = 实体世界位，`ExplodeMissileEntityAt`）；群自毁逐枚爆心；AoE 打死实体周期清理（防幽灵盒）。面板行 ×N、燃料按单枚口径显示。编译 0 错误（Release，纯测试 21/21）。⚠️ 编码轮未游戏内验证；已知遗留：合并期玩家排机动后编队刚性转向语义（燃烧记账正确、队形不随转）、群并集大盒对非导弹船-船刚体语义（导弹分支先消费）。
- 🔵 **制导改良待办登记（2026-09-08，弹群场景暴露，未实施）**：弹群齐射验证中约半数成员末端滑脱（命中 5/16、中止 7/16）——根因不是弹群机制而是制导末端几何：①接近率"只加不减"在导弹速度已超目标（+325 m/s）时仍无脑补到 450 → 飞越目标瞬间 LOS 翻转、横向差突变（1→290 m/s）→ LOS 旋转率（~57°/s）超 20°/s 转向带宽 → 主网无法对准点火（7s 仅烧 18kg = RCS 微量）→ 滑脱；②追丢阈值（接管点+3km）对"近距滑脱后缓慢拉大"不敏感，中止不及时；③前排命中爆炸 AoE/冲量会扰动 1.5km 内接近中的后排。**待办（见 §14）**：接近率上限感知相对速度（超目标即不再加）、近距横向差再捕获/转向带宽升级、解散距离与交战距离的关系验证（60km+ 靶应高命中——解散 tGo 充裕 + 前排爆炸不扰后排）。
- 🔵 **阵列改深度队列（2026-09-08 七轮修正，用户定稿）**：设计弹群测试场景时发现**方形阵列同深度横排成员必然互杀**——同一深度行内横向成员都收敛到目标同一点撞击，横向偏移造成的到达时间差（x²/2R ≈ 0.7s@10km）离散于物理步（Combat 档 33ms），先转化者的弹头 AoE（致死带 ~1km）击杀后到兄弟（300m 分离 → 477 伤害 > 200 HP）；唯一安全条件是"同一物理步转化"，不现实。**修正 = 深度队列**：同深度仅 1 枚，深度间距 = min(安全格距 2km, 10km/(N−1))（N=8 → 1.43km > 致死带 + 裕量），横向仅 ±0.2·间距装饰性微偏；**齐射上限 8**（滑杆/EffectiveVolleyCount/MaxVolleyCount 同步）；解离后沿队列逐枚错峰撞击（前弹爆炸时后到兄弟距爆心 ≥ 间距 → 伤害 ≤30 可存活）。新增测试场景 ×2（DebugHub「导弹」区）：`SpawnVolleyImpactTest`（N=8 齐射 → 解离 → 8× 错峰撞击全链）与 `SpawnVolleyMergedHitTest`（弹群 Following 合并期被敌弹撞入编队 → 新路径逐实体解析：敌弹单枚转化 + 弹群被撞单枚离群 N−1、兄弟继续）。`ResolveEntityContacts` 补 [弹群接触] 空当放行门控日志。编译 0 错误（Release）。⚠️ 待游戏内验证：两场景预期日志链见方法注释。
- 🔵 **碰撞双路径统一（2026-09-08，机制验证通过后执行）**：弹群机制在日志中验证成功（解离实体带油/组内实体正确/5 次真实命中/无兄弟自伤/中止语义正常）→ 按用户门槛删除"单实体老路径"：pair 导弹分支不再分叉（`if multi … else 老路径` 删除），所有导弹对一律走 `ResolveEntityContacts` 逐实体解析（单实体组 = 1×1 退化，组盒=实体盒/组原点=实体原点，几何逐字节等价）；**`HandleMissileContact`（整组转化）整段删除**；拦截分支统一为"引爆被 slab 命中那枚实体（爆心=实体世界位）+ RemoveMissileEntity + 组空销毁"（单实体 = 原位引爆+整组销毁，与原语义一致）；`ExplodeMissileAt`（自毁）去掉单/多分叉恒逐枚爆心。N=1 单发命中链日志格式变为：`[导弹撞击] G.. E..→G.. 单枚转化弹头` + `[弹群] E.. 离群`（统一格式）。编译 0 错误（Release）。⚠️ 待游戏内回归 N=1 与弹群场景各一次。
- 🔵 **制导改良实施 + 纯核心抽取 + 弹群冲量根因修正（2026-09-08 八轮）**：把“制导只能进游戏迭代”变成“纯测试秒级迭代”。① **抽纯核心** `MissileGuidanceCore`（`Base/Game/`，零 Verse/UnityEngine 依赖，链入纯测试工程）：`ComputeStep(弹位/弹速, 瞄准点/目标速度, 目标半径, 参数, 状态)` → dv + 动作（Burn/Coast/Abort）+ 诊断量，无记忆（跨步状态只有“最近表面距”）；`AVM.TickAttack` 的全部硬编码常量（0.8/300/450/600/+3km）改为 `MissileDef` 字段（`guidanceLateralGain`/`guidanceClosingThreshold`/`guidanceTimeMargin`/`guidanceLostMarginMeters`；**`terminalSpeed` 重定义为“终末目标接近率”**，XML 800→450）。② **控制律修正（§14 registered ①②）**：接近率补量加“横差修正时间”门控——`接近率需求 ≤ 表面距·横向加速度/(裕度·横差)`，横差大/距离近时需求被压到极低、dv 方向自然退化为纯横向（主推全力修横差），不再“无脑补到 450”把 tGo 压到修不完；追丢判定从“接管点 +3km”改为**最近点 + lostMargin(30km)**（旧口径接管点常在 100km 外，近距滑脱 0.3→2.2km 根本触发不了）；远离（closing<0）= 掉头再捕获（允许沿视线反向补量），几何丢失才中止。**独立“横差门”（lateralGate）经仿真证伪弃用**——强制 90° 姿态摆动反而多耗 RCS 修正时间（主网步数/命中率无改善）。③ **弹群冲量根因（registered ③）量化修正**：迷你弹群仿真（含 AoE 冲量 `Δv = K·√E·(1−d/R)/mass`）复现——间距 1.43km（旧 `arraySideLimitMeters=10km` 挤压所得）< 爆炸半径 1.5km 时后弹被前弹爆炸**侧推 320 m/s**、错峰队形被打乱、命中 5-6/8；间距 2km（上限提到 16km，且 `MissileVolleyMath.ComputeSpacing` 以 `blastRadius×1.2` 为下限）→ **零冲量、8/8 命中**。即“前排爆炸扰动后排”的根因是**冲量可达 1.5km**，此前只按致死带 1km 算间距。④ **燃尽惯性弹寿命清理**（K5 承诺缺口补上）：新增 `MissileDef.bodyLifetimeSeconds`（默认 600s），燃尽后计时到期 `[导弹清理]` 从世界移除（此前惰性弹永久占碰撞池/登记簿/面板行）。⑤ **纯测试 34/34**：新增 `MissileGuidanceCoreTests` + `MissileFlightSim`/`VolleyFlightSim` 迷你飞行仿真（转向率限幅/主推 1.5° 点火门槛/RCS 兜底/质量耗减/**扫掠段-球命中判定**——点采样在 900m/步下必漏，同 §0.3-2 教训），覆盖可达包线收敛（385 组合）、再捕获、几何丢失中止、间距不变量。⑥ **新增场景** DebugHub「长距制导(60km)」（`SpawnMissileLongRangeTest`：N=4 → 60km 靶，验证 tGo 充裕高命中 + 零冲量扰动；~133 游戏秒）。⑦ 弹群场景靶距随队列变长调整（11.2→15.2km，队首仍距靶 ~1.2km）。编译 0 错误（Release）。⚠️ 待游戏内验收：长距 60km 场景 + 回归 1.5km/弹群/合并期被撞。
- 🔵 **弹群场景游戏内实测（2026-09-08 九轮，22:52 会话）**：7/8 命中，全链实证通过——`[导弹弹群]` 间距依据行、`[导弹制导] 终末接管` 参数快照、`[弹群解离]`、8× `[导弹撞击]→[命中详情] slab HIT→[贯穿生成]→[弹头Map爆炸]→[弹头命中]` 全部正常，零 `[导弹中止]`。**唯一失败 = 队首 V1 以 0.3km 擦过**，根因经日志+仿真对照锁定：**解离当步制导读的是解离前的组原点**（队首局部偏移 +7km，位置差半个队长），由此算出的首条指令方向 = 出膛轴方向，**与弹体姿态恰好对准 → 主网立刻满推力点火**（该步烧 120kg = 整步 158m/s，日志实证），接近率瞬间从 150 冲到 ~310，而队首 400m 横偏（旧 jitter ±0.2·间距）还没开始修 → 到靶仅剩 2s（转向需 1.35s + 修横差 0.85s）→ 擦过；随后 V1 掉头再捕获（机制正常工作，`[导弹再捕获]` 两条日志），回到距靶 166m 时被兄弟弹头爆炸 AoE 击杀（`[爆炸损伤] dist=166m`，600·(1−166/1500)=533 > 200 HP）。**四处修复**：①解离后重取几何（`pos/vel/surfaceDist` 重算，根因）；②接近率上限计入**转向时间**（`tNeed = 裕度×(速度与视线夹角/转向率 + 横差/横向加速度)`，新增 `MissileGuidanceParams.turnRateRad`，Def 取 `maxAngularRateDegrees`）；③队列横向 jitter 0.2→0.05·间距（队首 1km 处 400m 横偏 = 22° 视线偏角，来不及修）；④制导详细日志限频改**每车独立**（原管理器级共享窗口被列表首车吃光：V1 独占 122 行、其余 7 枚各 1 行，无法对照轨迹）。纯测试 36/36（新增队首几何回归 + 转向时间项用例）。编译 0 错误（Release，DLL 22:58 重建）。⚠️ 待复跑弹群场景验证 8/8。
- 🔵 **弹群场景第三轮实测（2026-09-08 十一轮，23:09 会话）→ slab 修复生效 + 暴露收敛聚堆误杀，错峰点火落地**：上一轮修复全部验证通过——正常 `[弹群] 合并态入界 → 解离`（队首接管 0.85km = 真实位置，陈旧位置 bug 消失）、8 枚错峰接管、无同 tick 全转化、每车独立制导日志（V1 46 行 / V3 77 行，可逐枚对照）。**6/8 命中全链、零异常零中止**。仍损 2 枚，两种新失效模式（日志+曲线对照定位）：① **收敛聚堆 → 兄弟爆炸误杀**：各弹收敛 closing 因主推对准 luck 不同而冻结在不同平台（E5=310 / E6=476——450 冲刺目标只在"轴已对准"时可达，对准期只有 RCS 微推），E6 以 166m/s 净追近把 2km 队列间隔在到达前坍缩——**E5 距靶 34m、差 0.1s 就自己命中时被 E6 的弹头 AoE 杀死**（dist=52m）；V1 同理在再捕获途中被 E4 于 796m 杀死。→ **修复 = 解离错峰点火**：解离时按队列深度给每枚 clone 一个点火时隙（`holdFireUntilTick = now + depth/cruise`，游戏秒→tick 按 PhysicsSpeedMultiplier 折算），时隙前 `ComputeStep(allowBoost:false)` 只修横向不补接近率——到达间隔由构造保证 ≥ 间距/巡航（2km/450 ≈ 7.4s，爆炸致死带 1km 恒够不到）；玩家重新下 Attack 清零时隙。② **队首收敛时间不足**：队首出生即在靶 ~1.2km 处（队列长 14km vs 靶 15.2km），0.85km 接管、~5.7s 收敛，横向 16→62 m/s 增长（对准带宽追不上）→ 以 ~50m 擦过（AABB 角部外，球半径 49m 内但盒 30×25×30 外）。→ **修复 = 场景靶距 15.2→25.3km**（前沿余量 1.2→11.3km）+ 发射时前沿余量警告（目标距 − 队列长 < 5km 时 `[导弹发射]` Warning 建议拉远目标或减齐射数）。（擦过 50m 未转化的兜底 = 近炸引信，仍为已登记待办——本轮不再扩。）纯测试 43/43（新增 allowBoost=false 用例）。编译 0 错误（Release，DLL 23:26 重建）。⚠️ 待第四轮复跑：25.3km 靶 + 错峰时隙 → 期望 8/8 无再捕获无误杀。
- 🔵 **弹群场景第四轮实测（2026-09-08 十二轮，23:29 会话）→ 验收通过（7/8，用户裁定：物理正确、丢 1-2 发可接受）**：**队首 V1 从 10.91km 接管直接命中**（前沿余量修复生效）；错峰点火生效（零 `[爆炸损伤]`，无一枚被兄弟爆炸**击杀**）；E3/E4/E6/E7/E8/E9/E10 七枚全链命中（slab HIT → Map 爆炸 → 弹头 AoE），零异常零误杀。唯一损失 E5：正常收敛接近至 ~1.4km 时恰逢 E4 弹头引爆，**损伤不死**（120 < 200 HP）但吃满爆炸**冲量**（falloff 0.087 × √1e9 / 弹质量 → 数 km/s 级踢飞，closing +305 → −5535）→ 掉头再捕获追不上 → `[导弹中止] 几何丢失` 干净回 Standby（中止链按设计工作）。物理注记（登记不改）：弹头 AoE 半径 1500m 内**冲量作用远超致死带 1km**——伤不死但会踢飞，穿过爆炸区的导弹被扔出是正确物理；错峰保证的是"不被击杀"，"不被扰动"需要更长的到达间隔或更小的 blastImpulseEnergy。**弹群齐射场景至此验收关闭**。
- 🔵 **合并期被撞场景实测（2026-09-08 十三轮，23:37 会话）→ 发现并修复"零偏置瞄质心=瞄空当"缺口**：探针敌弹追合并弹群 G3（N=4），收敛到群质心——**质心 = 队列中点的空当**（4 枚弹间距 2km），两次穿过编队、最近点 0.0km（到质心）但逐实体复核零接触（1324 条 `[弹群接触]` 空当放行日志 = 逐实体解析防误转化正确工作）；掉头再捕获后撞上自家发射站 G2（K1 不豁免发射方，正确），弹头爆炸波及漂到附近的 E5（367m，AoE 杀伤）→ `[弹群] G3 E5 离群（部件全毁清理）：剩 3 枚`——**单枚损失、兄弟继续合并，实体清理链验证通过**；发射时前沿余量警告正确触发（0.3km < 5km）。**修复（DLL 23:41）**：`TickAttack` 零偏置 + 目标多实体 → 随机锁定一枚实体（见下条）——导弹打合并弹群不再穿过空当打空；单实体目标（空间站/单弹）路径不变。纯测试 43/43 不变（改动在 AVM 游戏侧），编译 0 错误。⚠️ 待复跑验证探针弹命中编队成员。
- 🔵 **瞄准锁定改随机 + 缓存（2026-09-08 十四轮，用户定稿）**：多实体目标零偏置的锁定从"每步选最近实体"（逐实体距离比较，每步 O(n)）改为**随机锁定一枚、交战期缓存**（`VehicleRecord.aimEntityId` 瞬态字段）——每步只剩一次 O(1) `GetEntityById` 查询，零遍历开销（用户点名节约索敌性能）；每步重随机不可行（瞄准点会跳变）。锁定实体离群（`ContainsEntity` false）时自动重选；换目标时新 group 不含旧实体 id → 自动重选。随机附带玩法收益：多枚打弹群的导弹天然散布到不同成员。一次性 `[导弹瞄准]` 日志。编译 0 错误（Release，DLL 23:46 重建）。
- 🔵 **"被打即脱队，残组照飞"语义补全（2026-09-09 十五轮，用户定稿 A+B+C 全做）**：上一轮日志对照发现该语义只对"撞击转化"路径成立，三处豁口——①拦截路径**先引爆后摘除**（爆炸时成员还在组里）；②爆炸冲量按**群质心**施加于整组（刚体模型），被打成员在队列中间（N=4 时 ±1km）时爆点距质心 <1500m，残组全会吃 ~500m/s 侧踢（上轮 E6 在队尾距质心 3km 是侥幸）；③AoE 炸死成员滞后 120 tick 才脱队（周期清理）。**修复**：**A** 拦截路径换序——先 `RemoveMissileEntity` 摘除、后引爆（摘除前记录爆心与 def）；**B** 自家爆炸豁免自家组——`ApplyExplosionDamage`/`ApplyExplosionImpulse`/`ExplodeAtWorldPoint`/`ExplodeMissileEntityAt` 加 `excludeGroupId`，拦截引爆/自毁/本组成员弹头（`ProjectileInstance.sourceGroupId` 即来源组，零新字段）对自家残组跳过伤害与冲量，对外组照常；**C** AoE 击毁当场脱队——`ApplyExplosionDamage` 收集部件全毁的导弹实体（含遗留空壳），组迭代结束后统一 `RemoveMissileEntity`（不在集合迭代中修改），变空的组由调用方销毁（射弹路径当场销毁；`TriggerExplosion` 在 pair 迭代内 → 延后到 `destroyedMissiles` 统一销毁）；配套 `ApplyExplosionImpulse` 加空组守卫（组质量除零防 NaN，同爆内"先摘除后冲量"的新窗口）。AVM 120-tick 清理降级为非爆炸路径兜底。纯测试 43/43 不变（改动全在游戏侧），编译 0 错误（Release，DLL 00:13 重建）。⚠️ 待游戏内验证：拦截/合并期被撞场景看 `[弹群] 离群` 是否先于 `[导弹单枚引爆]`，且残组速度不受爆点扰动。
- 🔵 **拆站伤害语义定稿 + Map 爆炸半径改 5 格（2026-09-09 十六轮，用户拍板）**：① **拆站语义 = 现状实现即设计**：Map 无血条，弹头进图**拆建筑就是细化伤害**（站体 part 维持 `isIndestructible`；此前"直扣 800 仅 damaged=1/2"的疑案就此定性——不是 bug，是语义）；"某些建筑被毁 → 空间站毁灭"的关键建筑链设计后续再做（登记为后续项，暂不实现）。② **Map 爆炸半径与 3D AoE 分参数**：新增 `MissileDef.mapBlastRadiusCells`（**格**，1 格 = 1 m，用户定稿 5 格）经 `ProjectileInstance.mapBlastRadiusCells` 透传至 `SpawnMapWarheadBlast`（原 ceil(blastRadiusMeters) 即 1500 格近乎整图的过杀消除）；**3D AoE `blastRadius`=1500m 保持不变**——成员间距 2km / 冲量豁免 / 错峰点火等不变量全部以 3D 口径为基准（`MissileVolleyMath` 纯测试不变），两者勿混用。日志 `R={..}m` → `R={..}格`。纯测试 43/43 不变，编译 0 错误（Release，DLL 00:41 重建）。⚠️ 待游戏内观察：5 格爆炸的实际拆建筑观感（命中点在站体边缘格，5 格半径只波及近缘建筑）。
- 🔵 **弹群场景第二轮实测（2026-09-08 十轮，23:02 会话）→ 又抓出 slab 几何两个 bug**：本轮现象 = **无解离、8 枚在同一 tick 全部转化**（`[导弹撞击] G3 E3..E10` 连续 8 条，接触点两两相距 2010m = 队列间距，即各弹自身位置）。定位：①`RaySlabIntersection` 对**退化零长线段**（start==end）恒判命中——三轴 slab 全被跳过 → tNear/tFar 保持 ±∞ → 恒真；而 `ResolveEntityContacts` 在 `cx.hasPrev=false`（组刚创建的第一个物理步）时 `xStart = xEnd`，于是**每枚实体都被判接触**（接触点 = 自身位置，与日志完全吻合）。上一轮未触发只因当时首步步长小（目标尚未进入并集盒）；本轮首步 Normal 档 5.2km，队首整步跨过目标，并集盒首拍即覆盖 → 退化判定被消费。②单测又抓出第二个 slab bug：方向分量为 0 时旧版**跳过该轴 slab**（而非做板内检查）→ "平行且板外"的线段误判命中（如平行 x 轴但 z 偏 100m）。**修复**：`RaySlabIntersection` 抽为纯核心 `SlabMath`（Base/Core/，链入纯测试，CombatGrid 委托保留原 API）：退化段 = 点-盒包含判定；平行轴 = 板内检查（否则返回 false）。`ResolveEntityContacts` 首拍改用**速度回推一步**作段起点（`pos - vel·dt`，dt = UPDATE_INTERVAL_TICKS×流速，该常量改 internal 复用）——既消除零长段，也防"首拍整步穿过目标"漏检。新增 `SlabMathTests` 6 用例（退化内/外、穿越 tEntry 精度、平行板外、越过盒、5.2km 高速穿越）。纯测试 **42/42**，编译 0 错误（Release，DLL 23:05 重建）。⚠️ 待复跑弹群场景验证 8/8。

- 🔵 **弹头弹道改"系统系引力场 + 2 物理秒三阶泰勒段 + 段内插值"（2026-09-14，A0/A2 同批）**：原弹头走 `CombatGrid.ComputeProjectileGravity`——拿**行星系相对坐标**（`ProjectileInstance.position`）去减 `GetBodyWorldPosition` 的**绝对坐标**（递归到恒星，地球含 120,000km 绕日偏移），等于每步都给弹头叠了一个行星公转偏移。后果量级：太阳项被算成 **800 m/s²**（应 1.39）、地球项算成 **0.0139**（应 8）→ 净效果是"被一个 GM≈2e16（真实地球的 100 倍）的中心引力拽着，而真实引力几乎消失"。之所以长期没暴露：弹头在命中点出生、通常**一个物理步内**就 `HandleWarheadImpact` 结算，来不及积分；只有漏靶弹头（寿命 120s）会累积。
  **改法**：弹头改用**与飞船/导弹同一套引力场**（A0：`NBodyIntegrator.FieldAccelJerk`，系统系内该行星系全部天体全量求和，签名不含"环绕天体"参量），并**每 2 物理秒建一段三阶泰勒**（`TaylorSegment`；其插值多项式与 `ThirdOrderTaylorStep` 已合并为唯一算式 `TaylorInterpolate`），段内插值飞行——引力求值频率 1/物理步 → 1/120（Combat 档）。`ProjectileInstance.systemBodyId`（= 参考帧 = 系统标识）直接用于取场。
  **§10 设计意图自此才真正成立**："弹头随引力弯曲、脱靶自然衰减为轨道垃圾"此前是**假的**——参考系错让漏靶弹头被 100 倍引力拽向行星中心，而不是衰减入轨。
  🔴 **同批抓出并修掉一个真 bug（由新增的定量探针 ㉔ 抓到）**：段重建时 `baseTick` 写了 `physicsTickNow`，而段起点状态是**上一步**的 → 段内求值 `t=0`、那一步位置不推进 = **每段丢一步运动**。影响：Combat 档（2s 段 = 120 步）速度亏 **0.83%**、Normal 档（2 步）亏 **33%**。**全部"看着正常"的读数都掩盖了它**（`|pos|` 恒定、`|vel|` 恒定、`|a|` = μ/r² 精确、建段次数 61 ≈ 120s/2s 也对），只有把"与出生直线的实际偏移"对照 **½|a|t²** 才暴露（实测 3.99–5.16×，修后 1.00×）。修法 = 重建时传 `proj.prevUpdatePhysicsTick`（状态所在时刻）。
  **制导参数口径统一（A1）**：`MissileGuidanceParams.CreateDefault()` 原是 `MissileDef` 默认值的**手抄平行副本**且已漂两处（`deadband` 1.0 vs 游戏内 0.5、`lateralAccel` 硬编码 83.0 vs 由推力/湿质量推得 80.0826）→ 数值只在 `MissileGuidanceDefaults` 定义一次，`MissileDef` 只覆写可调项、`lateralAccel` 两侧共用同一算式。
  **游戏内验收（一键验收 PASS，8/8 阶段覆盖）**：弹头建段 `|a| = 0.178 m/s² = μ/r² 的 1.00×`（同步轨道 33,560km）、指向行星中心余弦 1.000；漏靶弹头自由飞行 `实际偏移 / ½|a|t² = 1.00×`（20.0m / 20.0m）；新增场景 `SpawnMissedWarheadTest`（同步轨道圆轨弹头、四周无目标、活满 120s）。回归守卫入纯测试：弯曲比钉 0.99–1.01、多段(200s)后与精确圆轨差 <1m。



---

## 0.2 开工前逐条敲定（2026-09-06，已拍板；§6-§9 已同步改写）

| # | 待定点 | 结论 |
|---|---|---|
| K1 | 发射瞬间/巡航自碰 | 出生点 = **发射器出膛点沿出膛方向外推到母船 AABB 外**（发射器侧职责）；同 volley 兄弟互碰**永久排除**（防齐射同点/编队自爆）；不做"永久豁免发射方"（撞母船 = 玩家失误，与 IFF 不硬拦一致） |
| K2 | 弹体/弹头参数载体 | 新增 **MissileDef**（extends Def）：弹体（Part 尺寸 / 干质量 / HP / PropellantDef / ve / massFlow / 满罐）+ 弹头（`missileDamage` / `blastRadius` …）；WeaponDef 仅保留发射/齐射/出膛语义 |
| K3 | 发射成本 | 扣 `WeaponInstance.ammo`（齐射 N 按弹药计数），领弹满罐工质直接注入；母船工质/燃料链后置（与 TODO F1 补给同批） |
| K4 | 距离口径 | 解离阈值 / DirectTorch-Rendezvous 边界 / 进窗统一用「质心距 − 目标 AABB 半径 = **表面距**」，Def 可配初值（解离 5-20km、DirectTorch 边界 100km） |
| K5 | miss | **不主动判 miss**：撞上即转化；追不到就烧到工质尽 → 惯性弹（Def 寿命后自动清理） |
| K6 | 目标失活 | 中止当前动作 → **回 Standby 等改派**（不自动自毁，面板上报状态） |
| K7 | 指挥模型 | **只有撞击自动**：Mission 制（Attack / Loiter / Standby / SelfDestruct），撞击发起前一切由玩家或日后 AI 指挥；导弹自身不做 Replan / Torch / 自主索敌决断（§6-§9 已改写） |
| K8 | Loiter 首版 | = 玩家/AI 部署到「与目标共圆、同向、落后相位 ΔL」轨道熄火待机；何时进撞击由玩家/AI 下 Attack 决定（无自主进窗） |
| K9 | 导弹识别 | 碰撞池内"是导弹吗" = AutonomousVehicleManager 按 groupId 反查（SpaceEntityGroup 无身份字段，不加字段）；运行时携带 volleyId / launcherGroupId 供排除集使用 |
| K10 | 导弹实体 | 无 Map 实体带 body Part（仿 [CreateTransitVehicle](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/BoardingManager.cs#L663-L715)：`localBoundsSize` 定 AABB / `HullMassComponent` 定干质量），参数来自 K2 MissileDef |
| K11 | 无 Map 推进分类 | 导弹（领弹+子弹）= **主推方向型 + 弱 RCS 副网**（主网沿 body 局部主推轴默认 -Z + 锥角 10° + **魔动量轮旋转对准**；RCS = `PropulsionData.isVectoredRcs=true` 全矢量小推力：未对准时修正出力、主网尽兜底——RCS 与主网**必须异工质**）。torch/变轨 = 转向+点火两相，转向期 RCS 仍可修正，转向时间计入收敛。穿梭机/EVA/无人机 = 全向（全矢量）。通用规则 + 落地状态见 [操舵与推进朝向设计 D15](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/DesignNotes/Steering-and-Thrust-Orientation-Design-20260829.md)。~~全矢量免对准~~（导弹侧作废） |

## 0.3 踩坑与经验教训（2026-09-07 实战沉淀，导弹闭环全链排障三天总结）

**"打不中"三层排障的最终顺序**：先验证**测量基准一致**（同 tick 同位），再怀疑控制律，最后才看几何——本次三个根因恰好按反序出现，每个都伪装成"制导缺陷"，各消耗多轮测试：

1. **RimWorld GameComponent tick 顺序无保证（最贵的一课）**：引擎 `Game.FillComponents` 反射收集全部 GameComponent 子类（`GenTypes.AllSubclassesNonAbstract` = `AllTypes.AsParallel().Where(...).ToList()`——**并行 LINQ 无 OrderBy，顺序无契约**，实测倾向全名字母序但不可依赖、可能随启动变化），物理推进（SpaceGameComp）恰好夹在制导（AVM）与碰撞（Combat）中间 → 同 tick 读到差一个物理步的位置（2s ≈ 5.5km @ 2753m/s），制导把导弹引向"旧位置看到的目标"而碰撞盒在别处——表现与"制导发疯/几何不可达"完全同形。**规则：凡"同 tick 读物理位置"的每物理步消费者，一律挂在 SpaceGameComp 推进完成后驱动（`OnPhysicsStepCompleted`），禁止各自 %2 自行 tick——修复不得依赖任何组件顺序假设。** 排查手段：制导日志带 tick+双方坐标，与碰撞日志同 tick 对照——一次定位"谁的位置旧"。
2. **离散采样孔（步末判据）**：碰撞链的球包围快筛用"步末质心距 > 半径和"拒绝——单步相对位移（958m @ 479m/s×2s）大于目标球区跨度（±57m）时整步穿越被漏掉；扫掠"并集盒"同理对端点间空洞无效。低速测试全过、高速必漏，最阴险。**规则：任何"离散端点判据"都要问一句"单步位移 vs 目标尺度"；高速对象用连续段检测（slab）+ 时间对齐复核，且复核必须在快筛**之前**或豁免快筛，否则永远没机会执行。**
3. **制导律的收敛带宽**：PN 视线率版（θ 饱和 20°）在横移目标（异轨交战常态）上横向修正带宽只有 900·sin20°≈308m/s < 实测横差 1000-1800m/s → 3-5km 处 tGo 3-7s 修不完必飞越。**规则：制导律要按"目标横移是常态"设计——横向相对速度直接归零（速度匹配）+ 接近率只加不减巡航，比"预测提前点"鲁棒；且转向率（20°/s）与指令周期（2s）的乘积决定了可收敛的视线旋转率上限，选型前先算带宽。**
4. **时间档位与调试日志的耦合**：Combat 档（1/60）下现实 tick 率不变（60/s），"无门控诊断日志 × 每物理步 × 每对"变成现实 30Hz 刷屏——8725 行/次测试直接拖垮内存。**规则：诊断日志必须带限频门控，使命完成即删；在慢动作档验证前先估算日志行数。**
5. **时间单位换算**：PFL 1 tick = 1 游戏秒（RimWorld 原版 1/60s 直觉不适用）；档位 Normal 1×（60× 现实）/ Combat 1/60×（1× 现实，交战自动切）/ Fast 8×。日志换算、常数标定、玩家观感三者要分开算——"制导周期 2s"在 Combat 档就是 2 现实秒（用户可见），在 Normal 档是 1/30 现实秒。
6. **导弹战斗的 flag 语义**：慢动作 flag 必须钉在"真正进入交战动作"（终末段 attackStartSurface>0），不能按 mission 判定——巡航段 Attack（玩家下命令太晚、导弹已飞出接管边界）会永久锁 1/60 档，把全场景拖进慢动作。
7. **同路径连发 = 追尾互撞**：异 volley 之间无排除（设计如此），同一发射器对同一目标快速连发时后弹沿前弹弹道追上即互撞转化（双双浪费）。**玩法规则：同目标连发要拉开间隔；将来齐射解离需给 N 子弹做散布/到达时间差，否则齐射自相消耗。**
8. **制导参数要与物理步长解耦地标定**：所有控制常数（冲刺 450、横向增益 0.8、接近阈值 300）按"游戏秒/物理步"语义成立即可——物理步细化为 1/30s（Combat）时每步增益自动缩放、行为不变（09-07 实测 G4 在 Combat 下逐 2.7m/s 正常完成冲刺），不要写死"每步 Δv"。
9. **离线仿真器的命中判定也必须扫掠**：导弹迷你仿真用"步末点距目标 < 半径"判命中，900m/步 × 57m 靶必然漏检穿靶步——表现成"全部失败样本都是近失后中止"的假象，与游戏侧 §0.3-2 扫掠盒同根源。**规则：任何离线复现物理的仿真器，命中/事件判定与游戏同口径（连续段检测），否则控制律迭代被假阴性带偏。**
10. **纯数学判据必须有单测**：`RaySlabIntersection` 两个 bug（退化零长线段恒真、"平行且板外"误判命中）都是无依赖纯几何——抽成 `SlabMath` 链入纯测试的**当轮**就被单测抓出（"首拍 8 枚全转化"与其共同暴露）。**规则：几何/数学判据写在游戏大文件里就永远没测试；凡被日志反常指认过的判据，抽出 + 单测固化。**
11. **组重构当步的陈旧几何**：解离/拆组会重定位"位置基准"（组原点移到领弹世界位、实体局部偏移清零）——同 tick 下游消费者若用重构前缓存的组原点，误差可达半队长（队首 +7km），首条指令方向恰与弹体姿态对准 → 主网满推力抢跑（09-08 队首擦过实证）。**规则：任何改变"位置基准"的重构操作，同 tick 内必须重取几何再算指令。**
12. **刚体组冲量模型的质心 loophole**：爆炸冲量 Δv = K·√E·falloff/**组质量** 加给整组、按爆点-**群质心**距离衰减——被打成员的爆点距质心可以很近（队列中间成员 ±1km），残组全体被踢数百 m/s。**规则：成员死亡时序 = 先脱队、后爆炸（A），自家爆炸豁免自家组（B），AoE 击毁当场脱队不留空壳窗口（C）；冲量模型按组质量除法，空组必须守卫（除零 NaN）。**
13. **日志限频必须按消费者分窗**：多实例共享一个限频窗口时被列表首车独占（弹群场景 V1 独占 122 行制导日志、其余 7 枚各 1 行，轨迹无法对照）。**规则：限频状态挂在被记录对象上（每车/每实体），不挂管理器。**

---

## 1. 背景（Problem）

PFL 的太空战斗已有远程直瞄（`CombatManager` 射弹 / Ray / 提前量）与近距夺取（跳帮），但缺少**会自己规划轨道、能伏击/追击的制导武器**。导弹的价值不在"更快的炮弹"，而在：

- **伏击**：预先部署到目标必经轨道面，熄火静默待机；目标进窗（玩家/AI 判断并下 Attack）后火炬冲刺——低 dV、隐蔽、博弈性强。
- **追击**：玩家/AI 下 Attack 后交会规划（Lambert/Gooding），按机动队列变轨逼近，近点火炬撞击。
- **指挥下的自主（撞击自动）**：给 Attack 即自主完成撞击（fire-and-forget 撞击段）；撞击前的部署/机动由玩家（或日后 AI）指挥；目标变轨触发"甩锁"上报，由玩家/AI 决定下一步（§8）。

同时无人机（Drone）与导弹物理上是同一类物体（无 Map 自主飞行器），只在行为 profile 上分层。本设计把两者统一为 `AutonomousVehicle`，避免两套并行系统。

---

## 2. 核心概念

| 概念 | 定义 |
|---|---|
| **AutonomousVehicle** | 无 Map 纯物理自主飞行器（`HasMap=false`），= 独立 group + 实体 + 编号，由 AutonomousVehicleManager 登记。导弹 / 无人机是它的两种**行为 profile** |
| **弹群（MissileGroup）** | 同批齐射 N 枚的逻辑单位：巡航只实体化 1 领弹 group + 实体（§5.1 单等效体），N-1 解离时以当前状态克隆为独立子 group。`entityIds` 多实体能力留作子群/marker 用 |
| **火炬（Torch）** | 恒定高加速 burn（`StartBurn` 缓释 dV 状态），导弹不减速、终末反而加速到 terminalSpeed → 单向火炬 |
| **卫星巡航** | 引力主导的轨道运动（圆轨解析 / N 体自由飞行），变轨走机动队列，静默待机 = 熄火圆轨（Standby/Loiter） |
| **作战半径** | = 导弹 `MaxDeltaV`（由注入工质 + ve 推导）。dV 余量即"还能追多远"，可读、可规划、可 UI |
| **甩锁（Lock Lost）** | 目标变轨使交会解失效。不是布尔事件，是连续劣化量，由"解健康度检查"量化；解死亡 → 导弹中止撞击回 Standby + 上报，处置由玩家/AI（§8） |
| **解健康度** | 按当前机动序列飞完，预测近点 vs 目标外推位置的偏差。> 阈值 → 解死亡 → 中止 + 上报 |

---

## 3. 架构总览

```
发射（FireWeapon Missile 分支，CompMapTurret 齐射）
  └─ 继承母船 group pos/vel（出生点 = 出膛点外、避开母船 AABB）→ 创建弹群（1 group + 1 领弹，N 逻辑，§5.1）
       → 默认 Mission = Attack(当前目标) 或 Standby（§6/§9）

AutonomousVehicleManager（GameComp，唯一管理器：弹群 + 成员全生命周期）
  ├─ 编号：独立递增序列（nextVechicleId），贯穿 Missile/Drone 两态（Drone 后置）
  ├─ Mission 执行：按玩家/AI 指令执行（Attack → 机动 → 撞击自动段；Loiter 熄火待机；Standby）
  │   ├─ 变动：机动队列（埋伏入轨 / 交会变轨，领弹共享解），只由指令触发
  │   └─ 解健康度检查（低频，约每 120 tick，Attack 段内）→ 解死亡 = 中止回 Standby + 上报（§8）
  ├─ 制导 tick：距离分档降频（巡航 60 / 中距 12 / 终末 2 tick）
  │   └─ 一阶外推重算 dv → 转向（魔动量轮对准主推轴）→ StartBurn（缓释 dV，主推型锥内出力，§7/D15）
  ├─ 终末段（Attack 自动段）：弹群解离 → 逐枚火炬冲刺 → ExitCircularOrbit
  │   ├─ 命中（撞击式 = AABB 转化交接）→ part HP 大额 + F3 Map 落点 + 弹头 AoE（§10）
  │   └─ 目标甩锁 / 失活 → 中止 → 回 Standby（§8/§0.2-K6）；工质尽 → 惯性弹
  └─ 指挥：玩家/AI 经 Window_MissileControl / IssueCommand 下 Mission（Attack/Loiter/Standby/SelfDestruct，§9）

物理 / 碰撞
  └─ 全程走通用管线（SpaceGameComp 积分 + CombatManager 碰撞），导弹 IsCollidable=true 全程参与
       → 误伤友军 / 被拦截 / 被炮塔近炸引信引爆，全部正常成立（同 volley 互碰排除，§0.2-K1）
```

**职责边界**：AutonomousVehicleManager **不做** —— 实体/group 创建（归发射链）、物理积分（归 `SpaceGameComp`）、碰撞判定（归 `CombatManager`，导弹只读位置做制导逻辑，与跳帮 BoardingManager 同构）。

---

## 4. 统一实体 AutonomousVehicle（Missile = Drone）

同一基座（无 Map `SpaceEntity` + group + 成员池）上的两种 profile：

| | Missile（首版） | Drone（后置，留位） |
|---|---|---|
| 语义 | 一次性自杀 | 可复用，带武器巡逻/盘旋 |
| 推进 | `PropulsionData`（强推进，独立机动）| 同左 |
| 工质/弹药 | 注入工质 = 作战半径 | 注入工质 + drone 武器弹药 |
| 终点 | 撞击爆炸 / miss 自爆 / 工质尽惯性弹 | 返航 / 燃尽坠毁（后置） |
| 成员 | N 枚（逻辑计数；巡航实体化 1 领弹，解离克隆 N 独立子群，§5.1）| 1 或 N |

- **导弹 = 无人机的自杀 profile**：实体、制导、碰撞、渲染、Serialization 全复用，profile 只切换"终点行为分支"。
- 文件规划：`Base/Game/AutonomousVehicleManager.cs`（管理器 + `AutonomousVehicle` 数据 + 制导状态机 + profile 分支）。
- **导弹携带 PropulsionData**（[SpaceEntity.PropulsionData](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Core/SpaceEntity.cs#L491-L516)）：`PropellantDef`（工质种类）+ `ve` + `massFlow` + `mass`/`capacity`（kg），发射时领弹按 Def 注入满罐（§5.1 单等效体模型）；`MaxDeltaV` = 作战半径（`ve·ln(wet/dry)` 显示口径）。真实燃烧 = 每步按质量流率扣工质、质量随烧下降 → `RemainingDeltaV` 自然下降 → 燃尽（`BurnExhausted`）火炬熄灭 → 惯性弹。（`WeaponDef.missileFuel` 字段**保留**，重定义为「单枚标准注入工质质量 kg」：既是领弹巡航满罐，也是解离子弹 `capacity` 上限与资源结算基数。）

---

## 5. 弹群 Group（合并表示，性能核心）

> 已确认真实能力：`SpaceEntityGroup.entityIds`（`HashSet<int>`）+ `AddEntity/RemoveEntity/GetEntityIds` 原生支持多实体；`GetGroupRadius/GetGroupMass` 已按 group 聚合。弹群**无需扩展架构**（巡航段仅领弹 1 实体即可；多实体能力留给解离子 group 与可选 marker，见下）。

```
齐射 N 枚（同炮塔、同初速、同制导律 → 弹道几乎共线）
├── 巡航段：整群 = 1 个 group、1 个物理实体（领弹），参与全局碰撞池
│   ├── 物理：整群按「1 枚标准弹」跑——质量/工质/推力全部单枚口径（§5.1，单源 burn 零改核心）
│   ├── 制导：对领弹重算 dv，群级一次 StartBurn、全体同 ΔV（N 枚轨迹本就一致，共线天然保持）
│   ├── 燃料：只烧领弹这份油；领弹当前剩余 = 每一枚的剩余（N 枚同步同率燃烧，§5.1）
│   └── 编队视觉（可选）：无推进源、质量可忽略的 offset marker 散布 50-200m，仅渲染 / 弹幕走廊 AABB
└── 终末段（dist < 解离阈值）：以领弹当前状态为种子，解离克隆 N 枚独立子 group（§5.1）
    ├── 此时只在目标附近，活跃独立弹 = N，成本可控
    └── 各子弹带瞄准偏置（弹幕覆盖目标船不同部位）
```

**弹群 dV 模型：单等效体 + 解离克隆（2026-09-06 用户定稿，替代早前"共享 dV 池"与同日"均摊扣料制"设想）**：

**巡航段整群按 1 枚标准弹跑**（质量 = 单枚干质量、工质 = 单枚满罐 `missileFuel`、推力 = 单引擎），走 `ComputeGroupPhysics` 现有的**单源 burn 路径，物理核心零改动**：

- **成立依据（单等效体精确性）**：N 枚同配置共线齐射，每枚轨迹由单枚参数（ṁ·ve/(m_dry+M)）决定，**任一时刻 N 枚的位置/速度/剩余 dv 完全相同** → 用 1 个代表体（领弹）即可精确表达全群运动与 dV 口径，不需要逐枚仿真、也不需要"并联引擎并集/N 份扣料"这套记账。
- **资源口径**：发射时按 N 份结算成本（弹药 + N×`missileFuel`）；巡航段实际只扣领弹那份。**逻辑上 N 枚同步同率燃烧 → 领弹的当前剩余就是每一枚的当前剩余**，天然守恒于发射的 N 份，无需均摊扣料。
- **实体构成**：物理实体巡航段只有 1 个（领弹）。N-1 枚在解离前不实例化；如需"编队视觉 / 弹幕走廊 AABB"，用**无推进源、质量可忽略**的 offset marker 装饰（不参与 burn、不影响 dV、不触发离群检测），首版可不做。
- **解离 = 克隆生成（你定的口径）**：到解离点（§待对齐 #2，倾向 5-20km）以领弹**当前状态快照**（pos/vel/姿态/所在天体/轨道参数）为种子，实例化 N 个独立子 group：
  - 每个子体 = 标准弹实体 + `PropulsionData`（`mass` = 领弹当前剩余值，`capacity` = Def `missileFuel` 满罐）+ 各自瞄准偏置；
  - 子弹自此为独立导弹（各自制导 / 碰撞 / 终末火炬），母群退役销毁。
- **相对早稿的差异（两版作废）**：~~共享 dV 池聚合~~（无此 API）与~~均摊扣料制~~（各枚独立等额罐 + ComputeGroupPhysics N 份分摊）均不采用——后者是过度建模，需改热路径扣料，且并不比单等效体更真实。

**为什么这比"排除出碰撞池"对**（决策修正记录）：
- 误伤是玩法（火力网 / 弹幕误杀友军），物理一致性不让步。
- 全程 `IsCollidable=true` → 导弹能被拦截、能误撞第三方、能被炮塔近炸引爆。
- 性能靠"共线弹合并表示"这个**数据结构优化**（同质实体批量表示），而非"排除出系统"（破坏语义）。

**待对齐细节**（#1 已于 2026-09-06 对齐，#2/#3 开工前定）：
1. ✅ ~~巡航段全群共享 dv（质心制导）~~ **已对齐**：单等效体下领弹即全群 → "质心制导"退化为单体制导，天然一致（§5.1）；offset marker 仅影响渲染与走廊 AABB，不影响物理与 dV。
2. 解离阈值：用 `engageDistance`（50m）太晚——多弹挤同一瞄准点互相浪费。倾向**解离点 = 目标附近一定距离（如 5-20km，Def 可配），成员分配不同瞄准偏置**。
3. 巡航段"弹幕走廊 AABB"（offset marker 装饰 + 扫掠）→ 撞友军/被拦截判定更"宽"，散布半径克制（50-200m）。若首版不做 marker，则巡航段碰撞体 = 单点领弹口径。

---

## 6. 发射链路（FireWeapon Missile 分支）

- 发射器 = 现有 `CompMapTurret` 挂 `weaponType=Missile` 的 `WeaponDef`，齐射复用 `FireVolley`——一次齐射 `missileCount` 枚 = 一个弹群，规模由 Def 控制。
- `CombatManager.FireWeapon` 新增 `WeaponType.Missile` 分支（现只有 Ray/Projectile 分支，[FireWeapon](../Gameplay/Combat/CombatManager.cs)）：
  - 出膛点 = `spawnPos`（炮口），**出生点 = 出膛点沿出膛方向外推到母船 AABB 外**（发射器侧计算，避开与母船初始重叠）；初速 = 母船 `groupVelocity` + 朝目标 × `missileSpeed`。
  - 创建弹群 group + **1 个领弹实体**（`linkedMapId=-1`，`HasMap=false`，`PropulsionData` 满罐注入），N 为逻辑计数（§5.1）；发射成本 = 扣 `WeaponInstance.ammo`（§0.2，燃料链后置）。
  - 默认携带 Mission = `Attack(定位机当前索敌目标)`（fire-and-forget 基线）或 Standby（玩家选择）→ 注册 AutonomousVehicleManager。

**Missile 分支与 Projectile 分支的两条硬性分叉**（2026-09-06 对账新增）：
1. **不得切 Combat 档**：Projectile 出膛即 [SetCombatModeImmediate](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L1438-L1440) 进子弹时间——那是炮射近距对射的节奏。导弹是慢兵器，发射绝不进 Combat 档，分支内不得调用。
2. **不做弹道提前量**：Projectile 用 `ComputeLeadAimPoint`（按 `projectileSpeed` 解二次方程）。导弹出膛速度量级远低于炮弹（`missileSpeed` 相对母船轨道速度 ~7.8km/s 可忽略）且靠制导收敛——出膛方向 = 指向**目标当前/外推位置**即可，提前量由 AutonomousVehicleManager 制导循环接管（§7），不在此处解算。

**发射入口（指令驱动模型，2026-09-06 用户定稿）**：

```
发射（继承母船 pos/vel；出生点 = 发射器出膛点沿出膛方向外侧、避开母船 AABB —— 发射器侧职责）
└── 初始 = Standby 待命（或携带 1 条已下发的 Mission）
    ├── Mission = Attack(target)：唯一"自动段"
    │   ├── 按到目标 AABB 表面距离（距离口径统一 = 表面距，§0.2）自动分派执行路径：
    │   │   ├── DirectTorch：已 ≤ DirectTorch 边界（如 100km，Def 可配）→ 不复轨，解离 → 火炬撞击
    │   │   └── Rendezvous：更远 → 交会变轨 → 近点 → 解离 → 火炬撞击
    │   └── 撞击一经开始自动完成（撞上 = 转化交接，§10）
    ├── Mission = Loiter(ΔL)：玩家/AI 部署 → 变轨入待机轨道 → 熄火静默
    │        （首版 = 与目标共圆、同向、落后相位 ΔL，见 §0.2）
    ├── Mission = Standby：保持当前轨道待命
    └── Mission = SelfDestruct
撞击发起之前的一切机动均由玩家（或日后 AI）指挥下发；只有"已下发的撞击段"自主执行。
新 Mission 直接覆盖旧 Mission。
```

**发射约束（无）**：任意状态平台均可发射（自由飞 / 圆轨 / 战斗），继承母船瞬时状态向量。圆轨不是发射前提。发射成本 = 扣 `WeaponInstance.ammo` 抽象计数（N 枚；燃料链后置，§0.2）。

---

## 7. 制导与状态机（卫星巡航 + 火炬终末）

```
Standby / Loiter（受指挥的引力主导轨道运动：圆轨解析 / N 体自由飞行；熄火静默）
   │  玩家/AI 下发 Mission
   ├── Attack(target)（自动段入口）
   │   ├── Maneuvering ── 按表面距分派：DirectTorch（≤边界，不复轨）/ Rendezvous（交会变轨）
   │   │       （复用 RendezvousPlanner/OrbitTransferPlanner；Rendezvous 近点前仍可被新 Mission 覆盖）
   │   └── Terminal ── 自主段（不可被覆盖的只有这一瞬之后的执行）── 解离弹群 → ExitCircularOrbit → 火炬冲刺
   │           ├── 命中（撞上即爆）→ part HP 大额 + F3 Map 落点 + 弹头 AoE
   │           ├── 目标甩锁 / 目标失活 → 中止撞击 → 回 Standby 等新 Mission（§8）
   │           └── 工质尽 → 惯性弹（不主动判 miss，§0.2）
   └── SelfDestruct
```

**制导降频（每物理步 ≈ 每 2 tick，距离分档）**：

| 段 | 距离 | 制导频率 | 说明 |
|---|---|---|---|
| 巡航 | > 50km | 每 60 tick | 轨道力学主导，方向误差影响小 |
| 中距 | 5-50km | 每 12 tick | 正常积分管线，一阶外推重算 dv |
| 终末 | < 5km | 每 2 tick | 全速冲刺 + 点-盒/扫掠命中检测每步 |

- **一阶外推**：`aim = targetPos + targetVel × t_go`，几个向量运算，不迭代求解。
- **主推方向型 burn（导弹已升格，2026-09-06）**：导弹**不再是全矢量免对准**——主网（主引擎）只沿 body 局部主推轴（默认 -Z，`mainAxisLocal` 可配）**锥角内**出力（锥角 Def 可配，默认 10°）；每物理步未对准 → **只转不推、不耗工质**（魔法动量轮直设角速度、限 `MaxAngularRate`，导弹可配更高转向率），对准后才出力。→ **制导 = 转向 + 点火两相，转向时间计入收敛**（不是"每拍 dv 即时烧出"）。导弹同时带**弱 RCS 副网**（`PropulsionData.isVectoredRcs=true`，全矢量小推力）：主推未对准的转向期 RCS 仍能出力修正、主网尽时兜底（选网规则见 [操舵与推进朝向设计 D15](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/DesignNotes/Steering-and-Thrust-Orientation-Design-20260829.md)）。
- **实现口径（2026-09-08）**：制导**每物理步**执行（上表降频档未实施——每步只有几个向量运算，成本可忽略；降频反而引入相位滞后，终末段致命）。控制律 = 横向相对速度归零 + 接近率补量双门控（阈值 + 横差修正时间约束）+ 几何丢失判定，参数全部 Def 可配、本体抽为纯核心 `MissileGuidanceCore`（纯测试迭代，见 §0 八轮注记）。
- **dV 消耗**：torch 模型下每步 ΔV = a·dt，消耗挂在群级 `StartBurn(dV)` 的 `remainingBurnDV` 缓释 + [ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813) `HasActiveBurn` 分支按工质网络流率扣料（无 Map 按 D15 分类：导弹主推型走"锥内轴向"子分支、未对准只转不推不耗料；全向类走现全矢量分支）；巡航段只扣领弹这份油（§5.1 单等效体）。燃尽（`BurnExhausted`）→ burn 终止 → 惯性弹（制导降级纯弹道）——"燃料尽后变得可预测、可被规避"是天然拦截窗口。

**性能结论**：巡航/埋伏段圆轨解析 O(1) 懒缓存（**低于任何积分方案**），变轨低频，制导降频，弹群合并 Group——100 枚稳态成本 ≈ 每步 1 份扫掠 + ~2 次制导重算 + 极少量终端积分，现有管线零感知，无需并行结构。

---

## 8. 甩锁语义

**判定 = "解还活着吗"——连续劣化量，非布尔。但决策源 = 玩家/AI，不是导弹**（2026-09-06 指挥模型定稿）：

- 解健康度检查（群级，约每 120 tick，仅 Attack 撞击段内有意义）：按当前机动序列外推，预测近点 vs 目标外推位置；近点 > 阈值（如 2× 解离距离）→ 解死亡。
- 解死亡时导弹**只做一件事：中止当前撞击 → 回 Standby，向玩家/AI 上报甩锁事件**（面板状态 + 可选 Message）。后续处置全由玩家/AI 以新 Mission 决定：
  - Replan（重新下 Attack）：需 dV 预算允许（新解 dV ≤ 剩余 × 0.8，留终末余量）；不足则只能 Torch 硬冲或放弃；
  - Return Loiter（改下 Loiter 部署）：省 dV，威胁仍在；
  - SelfDestruct / 换目标。
- **防抖（滞后闸门）**：目标 |Δv| < 5m/s 且位置偏差 < 1km 不判解死、不上报（防噪声刷屏）。dV 预算 = 玩家/AI 决策时可用的重攻次数上限。

**由指挥模型自然长出的博弈**：
1. **静默即安全 / 机动换生存**：目标圆轨熄火 → 位置可预测 → 解永不失效；目标一机动就破坏解 → 玩家被迫重下令 → 消耗导弹剩余 dV → 真实 dV 竞速。
2. **终末竞速**：解离火炬后目标变轨 → 导弹只剩终末修正能力，甩锁即中止回 Standby（此距离上基本只能看它跑掉或自毁）→ 双方 dV 正面比拼。

**探测模型首版全知**（导弹群 tick 直读目标 group 状态），不做"必须看到才更新"。探测链路（中继/导引头）留到星座组网一起做。

---

## 9. 指令链

**模型：指挥主导（Mission 制）——只有 Attack 的撞击段自动，其余全靠玩家/AI 指挥**（2026-09-06 定稿）。

```
发射（FireWeapon Missile 分支）
├── 领弹创建：默认 Mission = Attack(定位机当前目标) 或 Standby（玩家选择）
├── 巡航（Standby/Loiter/Attack 的机动段）：受指挥，不做自主决策
└── 玩家/AI 指挥（Window_MissileControl 或 AI，群级操作，新 Mission 覆盖旧 Mission）
    ├── Attack(targetGroupId, 可选 aimOffsetLocal)：重跑/按当前距离分派路径 → 进入撞击自动段
    ├── Loiter(ΔL)：部署到与目标共圆、同向、落后 ΔL 的待机轨道并熄火
    ├── Standby：中止当前动作，保持轨道待命
    └── SelfDestruct
面板信息：Mission / 状态 / 目标 / dV 余量 / 预测近点（解健康度可视化）/ 甩锁事件
```

**关键取舍**：
- **单活动 Mission**，新指令直接覆盖，不做队列——正确性靠 Mission 状态机保证，不靠指令顺序。
- **IFF 不硬拦**：玩家导弹可打友军（误伤是玩法），UI 警告即可；敌方 AI 导弹同一套 Mission 链，指挥源换成 AI（`IssueCommand` 同入口）。
- **统一入口 `IssueCommand(group, mission)`**：将来星座组网"无中继则指令延迟/失败"就在这一个函数口实现——接口留好，首版不加约束。
- **甩锁/目标失活 = 导弹自动中止回 Standby + 上报**，由玩家/AI 决定下一步（§8）；导弹自身不做 Replan/Torch 决断。
- **aimOffsetLocal**（§10）：Attack 时可选携带（来自定位机"精确炮击"偏置），存目标局部系、随目标旋转实时换算。

---

## 10. 命中与爆炸（撞击式命中语义，2026-09-06 定稿）

**导弹攻击 = 物理撞向目标，不是近炸引信**：终末子弹直接撞目标；与目标 AABB 接触的瞬间，导弹销毁并就地转化为"弹头射弹"，由后者在 1 物理步内 slab 精确命中目标完成结算（机制见下）。爆炸中心 = 弹头射弹的精确命中点（可被弹着偏置拉偏，见下）。

**命中判定（红线）**：
- 唯一命中判据 = **撞上碰撞体**（目标/第三方实体 AABB，走射弹同款连续 slab 判定防 tunneling）。
- ❌ **禁止"到达 / 落回目标地图地面（或任何平面/地板）= 命中"的分支**。
- ✅ **已验证**：现有射弹（`ProjectileInstance`）只有两种结局——[CheckSegmentGroupHit](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L416) slab 撞上碰撞体 → 结算；或寿命超时 → "超时脱靶"清理（[UpdateProjectiles](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L293-L358)）。代码中**不存在任何"地板/平面即命中"路径**，射弹飞到任意深度都不会命中地板。Map 内 [PFProjectile3D](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/PFProjectile3D.cs) 是命中**之后**才生成的落点视觉弹（落点 y=0 / 出膛 y 夹取属表现层设计，非命中判定）。**此保证必须原样带进导弹实现，不允许回退**。

**实现机制（2026-09-06 用户定稿）：AABB 接触 = 就地放置弹头射弹 + 销毁导弹（先生成、后销毁）**：

```
导弹（碰撞池里的 group）被扫掠盒检测到与某碰撞体 AABB 相交
└── 不走通用船-船碰撞（动量/弹开/动能爆炸全错）
    └── 转化交接（顺序：先生成 → 后销毁，用户定）：
        1. 先生成「弹头射弹」ProjectileInstance：位置/方向/速度**直接继承导弹**（从尚存的导弹对象拷贝状态，无空窗）
           └─ damage=missileDamage（大额）/ lifetime / 弹头爆炸参数（Def 配）
        2. 再销毁导弹（移除该 group/实体，弹群侧注销）——紧随其后、同一物理步内完成
        3. 之后一切交给射弹命中链：下一物理步连续 slab 精确命中 part → 结算（下）
```

- **顺序 = 先生成弹头射弹、后销毁导弹**（2026-09-06 用户补充）：方向/速度/位置直接从尚存导弹实体拷贝（含 3D y 高度），不留"导弹已消失、射弹未就位"的空窗；射弹生成瞬间其 `sourceGroupId` 指向的导弹 group 仍在，自伤过滤（跳过同源）即时生效，销毁后亦无残留引用问题。
- **命中判定仍只有射弹那一条**（撞上碰撞体，连续 slab 防 tunneling）——**不新增任何"平面/地板即命中"分支**，也不写自定义引爆逻辑。
- 交接点 = 导弹扫掠段与目标 AABB 的**首次接触点**（RayAabb 停点，非本步终点）：弹头射弹自该点**向内复扫整个进入段** → 命中点精确不偏深（本步终点已探入盒内，直接放会命中过深，只能靠"起点在盒内"兜底）。
- 交接点已在 AABB 面上且速度向内 → 弹头射弹**必然 1 物理步内 slab 命中**（"起点在盒内"已有防御，[CheckSegmentGroupHit](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L520-L524) 已处理）。
- 若目标在被接触瞬间变轨甩开（接触点已失效）→ 弹头射弹照常飞、超时脱靶自然销毁（等效 miss，无泄漏）。

**高度语义（求证，2026-09-06）**：RW 原版 `Projectile.ExactPosition` = `origin.Yto0() + xz 进度 + Vector3.up·def.Altitude`——两端 y 都被拍平，原版射弹**恒在固定 `def.Altitude` 高度水平飞行，不在严格 y=0**；命中只发生在"到达目标格 / 途中撞到目标物"时（落到地面格 ≠ 伤害命中，非爆弹打空无伤害）。对照我们：
- 3D 弹（`ProjectileInstance`，含弹头射弹）全程保留真实 3D 位置（含 y），**无 y=0 概念、无拍平**——命中几何与高度无关；
- 唯一的 y=0 是 Map 落点视觉弹（`PFProjectile3D`）的「爆炸层落点 / y≥0 防御夹取」——表现层，不会反向产生 3D"地板命中"判定；
- 若将来 Map 内视觉弹有"贴地/潜地"观感问题，参照原版给它补恒定飞行高度（`def.Altitude` 或入口高度），仅终点落到爆炸层——这是表现问题，不是命中判定问题。

**命中结算 = 射弹命中链 + 导弹弹头爆炸（由弹头射弹执行，复用 + 放大）**：
1. **part HP 大额直扣**：复用射弹命中后的 `part.ApplyDamage` 结算点，单发伤害 = 射弹 damage 的数十倍（Def 配 `missileDamage`）。
2. **F3 Map 落点视觉**：命中目标带 Map（空间站/带图载具）→ 走 [SpawnPenetrationMote](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L1505-L1577) 同款落点瞬爆/贯穿弹（落点建筑伤害 + Fleck 爆闪）。
3. **额外一次弹头 AoE（力度远大于射弹）**：
   - 3D 侧：以命中点为心 `ExplosionInstance` + `ApplyExplosionDamage/Impulse`（半径/中心伤害 Def 可配，量级 = "重弹头"而非射弹）；
   - Map 侧：目标带 Map → 以命中点映射格为心做**地图范围爆炸**。⚠️ 太空 Pocket Map 上 `GenExplosion` 会 NRE（既有注释）→ 需自实现：半径内格遍历 + 建筑/pawn 伤害 + Fleck 视觉（实现节点，见 §14）。

**有 Map 目标的弹着偏置（= 定位机"精确炮击"同源）**：
- 复用 [CompMapDesignator](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Buildings/CompMapDesignator.cs) 的 `preciseStrikeCell` 流程：格 → `MapCoordMapper` → 目标船体局部（y=0）→ 世界瞄准点（随目标旋转/运动，即现有 `GetAimTargetPosition`）。
- 发射/改派时把该"目标局部偏置点"写入导弹（`aimOffsetLocal`，目标局部系）；制导与终末撞点据此偏置，命中/爆炸中心落在指定格（≈ 炮击选择弹着部位）。无偏置 → 默认瞄目标质心。

**转化判据 / 拦截语义（实现节点）**：
- 触发点 = 通用船-船碰撞对枚举处：任一方是导弹 group → 走转化交接分支，**跳过**动量交换/弹开/动能爆炸/分离量逻辑（[CombatManager.CheckShipCollisions](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L617) 需加导弹识别）。转化对**任何**碰撞体生效（含友军，误伤是玩法）；不设 `CollisionExplosionSpeedThreshold` 低速下限（低速接触也转化）。
- **排除同齐射弹群互碰**：同一 volley 的兄弟子弹彼此 AABB 相邻 → 不转化不自爆（按 volleyId 归属判断），防止链式自毁。
- **被射弹先击中**（导弹作为目标被拦截/误击）：走普通射弹命中判定——导弹被击毁 = 在该位置就地引爆弹头 AoE（与接触同效；近炸引信本体后置）。
- 转化交接本身不再新增任何伤害/爆炸——爆炸全部来自弹头射弹命中后的结算，避免双算。

**非命中结局**：
- miss（弹头射弹超时脱靶 / 未撞上）→ 惯性飞完自毁（无爆炸或小爆，Def 可配）。
- 工质尽 → 惯性弹，被规避后成太空垃圾（可后续清理）。

---

## 11. 序列化

- 走跳帮已踩通的路：`AutonomousVehicle`（编号 + groupId + entityId + targetGroupId + profile 态 + 3D 快照），载入经 `SpaceGameComp` 懒解析，自驱引导自动恢复。
- 弹群 group 由 `SpaceEntityGroup` 原生序列化（`entityIds` + 圆轨参数 + burn 状态），无需额外落盘。

---

## 12. 已对齐决策（记录）

| # | 决策 | 结论 |
|---|---|---|
| 1 | 燃料模型 | 直接接真实工质链：领弹单份 `PropulsionData`（`PropellantDef`+`ve`+`massFlow`+kg），群级 `StartBurn` 燃烧、`ComputeGroupPhysics` 单源路径按流率扣料（零改核心）；`missileFuel`（WeaponDef）= 单枚标准注入量（领弹满罐 / 解离子弹 `capacity` 上限 / N 份成本结算基数）；燃尽（`BurnExhausted`）= 惯性弹 |
| 2 | 制导模型 | 卫星巡航（引力主导轨道，可变轨埋伏/交会/静默）+ 火炬终末（单向火炬，低频方向修正）；距离分档降频 60/12/2 |
| 3 | 统一实体 | 导弹 = 无人机（`AutonomousVehicle` + profile 分层）；首版只做 Missile profile，Drone 留位后置 |
| 4 | 发射模型 | 继承母船 pos/vel，无平台约束；圆轨只是 Loiter 子状态 |
| 5 | 发射入口 | DirectTorch（近）/ Rendezvous（中远）/ Loiter（预埋伏）三叉自动选择 |
| 6 | 弹群 | 巡航段 = 1 group + 1 领弹实体（N 为逻辑计数，§5.1 **单等效体**）；解离以当前状态克隆 N 独立子 group（工质继承领弹剩余），全程通用碰撞；`entityIds` 多实体能力保留作终端子群与 marker 用 |
| 7 | 甩锁 | 解健康度检查（近点 vs 外推）+ 决策树（Replan/Torch Commit/Return Loiter）+ 滞后防抖 |
| 8 | 指令链 | 发射即绑定 + 群级覆盖制（Attack/Loiter/SelfDestruct）+ 单活动指令 + `IssueCommand` 统一入口 |
| 9 | IFF | 不硬拦，误伤是玩法，UI 警告 |
| 10 | 探测 | 首版全知（直读 group 状态），探测/中继约束留星座组网 |
| 11 | 性能 | 圆轨 O(1) 懒缓存 + 弹群合并 + 制导降频 + 低频变轨；不破物理一致性 |
| 12 | 管理器 | AutonomousVehicleManager 一个管理器，profile 分层；Drone 有通用需求后再拆 |
| 13 | FireWeapon 分叉 | Missile 分支两条硬性分叉（2026-09-06 定）：**不切 Combat 档**、**不做弹道提前量**（提前量归制导循环接管）——见 §6 |
| 14 | 命中语义 | **撞击式 + AABB 转化交接**（2026-09-06 用户定稿）：导弹 group 接触 → **先生成"弹头射弹"（继承方向/速度/位置）再销毁导弹**，弹头射弹接管结算（连续 slab part 命中 + 结算）；命中判据仍只有射弹那一条（**无平面/地板即命中**）；结算 = part HP 大额 + F3 Map 落点 + 弹头 AoE（3D Explosion + Map 范围爆炸自实现，GenExplosion NRE）；有 Map 目标支持 `aimOffsetLocal` 弹着偏置；排除同齐射自碰——见 §10 |
| 15 | 开工前敲定 | 汇总见 **§0.2 K1-K10**：出生点偏移（发射器）+ 同 volley 永久排除、独立 MissileDef、ammo 抽象成本、表面距口径、不判 miss、目标失活回 Standby、**指挥模型（只有撞击自动，Mission 制）**、Loiter 相位部署、manager 按 groupId 反查识别、导弹实体带 body Part |

---

## 13. 首版不做清单（防范围膨胀）

- ❌ 指令队列、多段任务（伏击→转移→再伏击）
- ❌ 探测 / 通信中继约束（全知 + 留 `IssueCommand` 接口）
- ❌ Drone 完整行为（带武器盘旋交战）——实体框架/profile 位已留，行为节点后置
- ❌ 导弹作为星座成员（星座组网 D8 已明确排除深空自由飞行体/导弹）
- ❌ 太空↔地面导弹（地面发射后置）
- ❌ 导弹自主决策：自主索敌 / 自主 Replan / 自主 Loiter 进窗开火——决策源 = 玩家或日后 AI（§8 / §0.2-K7 / K8）

---

## 14. 验收 / 待办

**验收六条（Missile profile 闭环）——2026-09-09 对账**：
1. **发射** ✅ 炮塔齐射 → 弹群创建（出生避母船、继承速度、Mission 分派）场景实测多轮
2. **巡航** ✅ >接管边界惯性飞行实证；受指挥变轨 = 玩家 ManeuverPlanner/RendezvousPlanner 旧功能现成
3. **终末** ✅ N=1 全链（09-07）+ 弹群齐射 7/8（09-08 四轮迭代后**验收关闭**，用户裁定物理正确）；**⚠️ 空间站拆站语义待拍板**（见剩余待办）
4. **甩锁** ✅ 目标失活中止（K6）+ 几何丢失中止（最近点+30km）实测；⏳ 解健康度（连续劣化量）未做
5. **误伤/自碰** ✅ 出生避母船、同 volley 排除、异 volley 互撞、兄弟爆炸误杀防护（错峰点火 + 脱队豁免）全部实测；**近炸引信未做**
6. **存档** ⏳ 序列化字段齐备（byGroupId 重建），游戏内往返未验证

**已完成施工（2026-09-06 ~ 09-09，逐轮明细见 §0 十五轮注记）**：
- Def 层（MissileDef K2 + WeaponDef 收窄 + XML）· FireWeapon Missile 分支（K1 出生外推 / K3 ammo）· 转化交接（§10：打谁都转化 / 同 volley 排除 / 拦截引爆）· Map 范围爆炸（太空地板跳过）· AVM 全部核心（Attack 终末 / tick 顺序总根因 / Combat 档强制 / aimOffsetLocal）· 弹群思路 A（1 group N 实体 / 深度队列 / N 源聚合 / 解离纯搬实体）· 碰撞双路径统一（逐实体 ResolveEntityContacts）· 制导纯核心 MissileGuidanceCore（参数全 Def 化，纯测试 43/43 迭代回路）· 制导改良（接近率时间约束 / 最近点追丢 / 再捕获）· 错峰点火（到达间隔由构造保证）· 随机锁定多实体目标 · **"被打即脱队，残组照飞"语义**（A 先摘除后引爆 / B 自家爆炸豁免 / C AoE 击毁当场脱队）· 燃尽惯性弹寿命清理 · 发射前沿余量警告 · DebugHub 七场景

**剩余待办（2026-09-09 全面对账后）**：

**需拍板（玩法语义）**：
- [x] ~~空间站拆站伤害语义~~ — ✅ **2026-09-09 用户定稿**：Map 无血条，弹头进图**拆建筑即细化伤害**（站体 part 维持不可摧毁；"直扣 800 仅 damaged=1/2"定性为语义而非 bug）；"关键建筑被毁 → 空间站毁灭"链后续设计（§13 外新增后续项）
- [x] ~~弹头 Map 爆炸数值~~ — ✅ **2026-09-09 用户定稿 5 格**：新字段 `MissileDef.mapBlastRadiusCells`（与 3D AoE 1500m 分口径），`SpawnMapWarheadBlast` 改用格半径；过杀消除

**机制缺口（已登记未实施）**：
- [ ] **近炸引信**：命中/拦截需实体 AABB 接触（2×2×8m 弹体），数十米级擦过不转化（09-08 队首擦过实证）；近距引爆 + AoE 杀弹。09-07 评估建议优先项
- [ ] **拦截/自毁 3D 爆炸不波及 Map**：仅弹头命中链调 `SpawnMapWarheadBlast`；拦截引爆/自毁/成员弹头的 3D 爆炸不翻译到带 Map 目标
- [ ] **甩锁解健康度**（§8：连续劣化量 + 防抖滞后闸门）——当前中止 = 目标失活 / 几何丢失两个即时事件
- [ ] **Loiter 自主执行**（K8 首版 = 玩家机动部署 + 熄火待机已可用；自主占位轨道/进窗后置）
- [ ] **coneDegrees 未消费**：无 Map 主网点火门槛 = SpaceGameComp 常量（1.5° 对准 / 10° 锥）——D15 参数化（导弹+火箭共用底座）
- [ ] **弹群合并期编队刚性转向**：群级燃烧方向变化不重排队形（物理记账正确、队形语义怪）——待实战观察再定

**验证欠账（游戏内）**：
- [ ] **存档往返**：飞行中（含解离态/错峰时隙）保存/载入状态连续
- [ ] **长距制导(60km) 场景首跑**（`SpawnMissileLongRangeTest` 已建未跑）
- [ ] **撞击测试 N=1（1.5km）回归**：制导重写 + 脱队语义后未复跑
- [ ] **精确打击点（aimOffsetLocal）无专门测试场景**（发射器点选格 → 弹着偏置全链只在代码层验证）

**体验/后续（不阻塞）**：
- [ ] **关键建筑链拆站**（2026-09-09 用户登记）：某些建筑被毁 → 空间站毁灭的设计——后续再做
- [ ] 控制面板补全：Loiter 下发按钮、逐枚详情（弹着偏置/错峰时隙/锁定实体/volleyId）、指令失败回显
- [ ] 编队视觉 marker（可选，非首版必需）
- [ ] §13 首版不做清单维持不变（Drone 行为 / 自主决策 / 探测链路 / 指令队列等）

**流程**：
- [ ] **git 里程碑提交**：工作树 70+ 文件（导弹全链 + 纯测试 43/43 + DLL + 文档）——导弹系统首个完整闭环

---

## 附：真实 API 依据（2026-09-06 对账后）

- `SpaceEntityGroup.entityIds`（`HashSet<int>`）+ `AddEntity/RemoveEntity/GetEntityIds`、`GetGroupRadius/GetGroupMass` —— 弹群多实体原生支持
- `SpaceEntityGroup.StartBurn(dV)` / `EndBurn()` / `burnUseRcs` / `EnterCircularOrbit` / `ExitCircularOrbit`
- `SpaceEntity`：`HasMap` / `IsCollidable` / `RemainingDeltaV`（ve·ln(wet/dry) 显示口径）/ `MaxDeltaV` / `PropulsionData`（IPropulsionSource，`PropellantDef`+`ve`+`massFlow`+`mass`/`capacity` kg）/ `GetWorldAabb`
- ~~`ConsumeGroupDeltaV` —— 已就绪~~ ❌ **不存在**。实际 = 群级 `StartBurn` + [ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813) `HasActiveBurn` 分支按 ActiveSlices 流率扣料、燃尽 `BurnExhausted`；另有一次性结算 `ConsumeDeltaVOneShot`（SpaceGameComp）。§5.1 单等效体下巡航段只有 1 个推进源 → **此路径直接复用，零改动**
- `ApplyExplosionDamage` —— 已就绪（CombatManager private，命中爆炸链）
- `RendezvousPlanner` / `Gooding`（Lambert）/ `ManeuverPlanner` / `OrbitTransferPlanner` / `NBodyIntegrator`
- 无 Map 实体创建踩通模式：`BoardingManager.CreateTransitVehicle`（private，同文件工厂）与 `RocketLaunchController`（8/31，`EndBurn→StartBurn` 缓释模型）——导弹创建器照抄同构；⚠️ 火箭现为 `burnUseRcs=true` 全矢量实现，**D15 升格后发射控制器需改轴向语义**（导弹 burn 链以 D15 主推型为准，不照抄火箭当前全矢量路径）
- `CombatManager.FireWeapon(groupId, weapon, targetPos, spawnPos, targetVelocity)` —— 现只有 Projectile/Ray 分支；Missile 分支**不得调 `SetCombatModeImmediate`、不做 `ComputeLeadAimPoint` 提前量**（§6）
- `WeaponDef`：`weaponType`（Projectile/Ray/Missile/Drone）、`missileCount` / `missileSpeed` / `terminalSpeed` / `missileFuel`（重定义为单枚注入工质 kg）/ `engageDistance` / `droneWeaponDef`

---

## English Translation

# PioneerFrameworkLite (PFL) Missile (Autonomous Weapon Platform) System Design

> Created: 2026-08-30
> Positioning: **Autonomous guided weapons** for space combat — missiles are both "guided shells" and "autonomous craft capable of orbital ambush/rendezvous". Cruise follows orbital mechanics (plane/orbit-change silent loiter), terminal phase runs torch sprint, forming full offensive/defensive depth alongside station broadsides (ranged direct fire) and boarding (close-range capture).
> References: Boarding system (BoardingManager dedicated guidance + full Mapless entity chain, same entity model), dV/propellant chain (`PropulsionData` + group-level burn consumption, [SpaceGameComp.ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813)), full orbital physics chain (`RendezvousPlanner` / `Gooding` / `ManeuverPlanner`).
>
> **Status markers**: ⬜ Todo ｜ 🔵 In Progress ｜ 🟡 Pending Verification ｜ ✅ Completed ｜ ⚪ Deprecated

---

## 0. Construction Status (2026-08-30)

> **Current: Design frozen, not yet started. This doc locks the complete scheme, awaiting kickoff.**

**Aligned design (conclusions from this discussion)**:
- ✅ Fuel model = directly hooks into dV system (`PropulsionData` + propellant injection, `RemainingDeltaV` drops to zero on burnout)
- ✅ Guidance model = satellite cruise + torch terminal (one-way torch; capable of orbit-change ambush / rendezvous / silent standby)
- ✅ Missile = unified drone entity (`AutonomousVehicle` + layered behavior profile)
- ✅ Launch = inherits mothership state vector, **no circular-orbit platform constraint** (circular orbit is merely a Loiter sub-state)
- ✅ Volley Group (`entityIds` multi-entity merged representation, reusing existing capability)

**Key implementation deviations (relative to early assumptions)**:
- ~~Missiles excluded from global collision pool (O(n²)→O(n))~~ **Rejected**: friendly fire is gameplay; physics consistency does not yield. Replaced with **volley merged Group** (collinear missiles share centroid/collision/guidance); performance comes from merged representation rather than exclusion.
- ~~Missile launch requires circular-orbit platform~~ **Rejected**: pseudo-prerequisite invented by implementer. Launch = inherit mothership group pos/vel state vector (pattern already proven by `CreateTransitVehicle`); free flight / circular orbit / combat can all launch.
- ~~Missile = pure torch trajectory~~ **Revised**: cruise follows orbital mechanics (orbit-change ambush/rendezvous), terminal phase is torch — true orbital warfare.

**Reconciliation revision (2026-09-06, docs only, no code changes)**: After a 1-week freeze (8/30→9/6), reconciled all "verified APIs" against current code, fixed substantive discrepancies, and re-froze this doc as the baseline:

- ❌ **`ConsumeGroupDeltaV` does not exist** → Rewrote entire doc to real burn chain: group-level `StartBurn(dV)` + [SpaceGameComp.ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813) `HasActiveBurn` branch consuming via propellant network flow rate + burnout `BurnExhausted` (§4/§5/§7/§12/Appendix).
- ✅ **Volley dV model finalized: single equivalent body + dissociation clone** (§5.1) — during cruise the entire volley runs as 1 standard missile (single-source burn, **zero physics-core changes**); launch settles cost for N units; dissociation = clone N independent sub-groups from lead missile's current snapshot, child `PropulsionData.mass` = lead's remaining (synchronized equal-rate burn preserves conservation naturally). ~~Shared dV pool~~ / ~~equal-split consumption~~ (earlier draft same day) deprecated.
- ✅ **Two hard forks in `FireWeapon` Missile branch**: do not switch to Combat time scale, do not compute ballistic lead (§6).
- ⚠️ **`SlowDownData` / `missileFuel` seconds semantics are stale terms** (no code counterpart) → unified as `PropulsionData` (`PropellantDef` + `ve` + `massFlow` + kg stock); `missileFuel` kept but redefined as "injected propellant kg per missile" (§4/Appendix).
- ⚠️ **Prerequisite triage (post-2026-09-06 finalization)**: M4 F1-2 (maneuver dV consumption closed-loop check) is still ⬜ in TODO, but missile cruise burn reuses the single-source path proven by rocket launch → **no longer a hard missile prerequisite** (only M4 wrap-up); F2/F3 turret→3D projectile→explosion ready; kickoff order in §14.
- ✅ **Hit semantics finalized (impact-style + AABB conversion handoff, same day)**: missile attack = physically crash into target; swept detection finds missile group intersecting a collider AABB → **spawn "warhead projectile" first (inheriting dir/vel/pos), then destroy missile**; projectile handles resolution at earliest contact point (continuous slab exact part hit + heavy part HP + F3 Map impact + warhead AoE, §10). Map targets can reuse designator "precise strike" for impact offset.
- ✅ **"Floor is never a hit" verified**: existing projectiles (`ProjectileInstance`) have zero "floor/plane = hit" path — sole hit criterion = continuous slab hitting a collider; misses only expire on lifetime timeout. In-Map `PFProjectile3D` is a visual impact bolt spawned **after** hit (y=0 impact is presentation layer). Red line recorded in §10.
- ✅ **Conversion order supplement (same day)**: **spawn warhead projectile first, destroy missile second** — dir/vel/pos copied straight from the still-living missile (including 3D y), no gap window. Height check: RW vanilla projectiles fly horizontally at fixed `def.Altitude` (both ends Yto0), **not strictly y=0**; our 3D projectiles preserve full y without flattening, y=0 only on Map impact visuals (§10).
- ✅ **Behavior model re-finalized (same day round 2): command model (Mission-based)** — only impact is automatic; deployment/maneuvers before impact are commanded by player (or future AI); lock-lost / target inactive = abort back to Standby + report. Pre-coding A/B pending points locked one by one in **§0.2 K1–K10**; §1–§3/§6–§9/§13/§14 updated in sync.
- Base chain status (fixed after 8/30, cleaner dependencies): boarding leak/NRE, turret `TurretMount`/`TurretBinding` missing `IExposable`, negative physicsTick, circular orbit min-radius validation — all fixed and verified.
- 🔵 **Kickoff progress (2026-09-06 night, §14 todo #1–2 started)**: ① Def layer landed — `MissileDef.cs` (K2/K11 carrier) + `WeaponDefs.xml` adds `missileDefName=PF_Missile_Standard` + `missileFuel 60→2000` (redefined semantics) + new `MissileDefs.xml` (PF_Missile_Standard instance); ② **FireWeapon Missile branch done** (§14 todo #2) — lead volley creation (single equivalent body) + muzzle-extended spawn avoiding mothership (K1 slab) + inherit velocity / no lead / no time-scale drop + ammo deduction N + `AutonomousVehicleManager` (**minimal skeleton**: register/ID/volleyId/Mission data/serialization/invalidation cleanup, **no guidance**) + debug scenario `SpawnMissileLaunchTest` (DebugHub "Missiles" section). ③ **Still deferred**: guidance / dissociation clone / conversion handoff / Map AoE blast / control panel; `coneDegrees`/`maxAngularRateDegrees` unlanded (D15 base uses constants). Build 0 errors (Release, 0 new warnings).
- 🔵 **Conversion handoff done (2026-09-06 late night, §14 todo #3)**: full impact-hit chain landed — `CheckShipCollisions` adds missile recognition branch (manager reverse lookup, K9): **missile converts to projectile on hitting anything** (§10 "conversion applies to any collider": normal ships / other-volley missiles / friendlies all go through `HandleMissileContact`, spawn warhead then destroy; missile-vs-missile = both convert and both destroy, warheads do not collide with each other and can hit a third party or time out); same-volley siblings permanently excluded (K1); branch sits **before** tunneling/boarding branches (missile overlaps consumed first); destruction deferred via `destroyedMissiles` outside the pair loop (calling DestroyGroup inside dictionary lazy iterator throws); two hooks in `CheckSegmentGroupHit`: target group is missile = interception detonates in place (`ExplodeMissileAt`, safe inside projectile path — "being hit" does not convert, §10 interception semantics), warhead projectile hit = `HandleWarheadImpact` (3D AoE damage/impulse/visual, heavy part direct damage & F3 Map impact reuse existing chain); `ProjectileInstance` adds isWarhead/blast param fields; `VehicleRecord` adds missileDefName/weaponDefName; MissileDef adds `blastImpulseEnergy`. Debug scenario `SpawnMissileImpactTest` (1.5km controlled close impact, ~5s guaranteed hit) wired to DebugHub. Build 0 errors (Release, 0 new warnings). **In-game logs verified launch loop** (18:58 session: 3-shot salvo all succeeded, spawn offsets 39m/9m, Mission=Attack, zero collisions/exceptions).
- 🔵 **Attack terminal impact done (2026-09-06 late night, §14 todo #5 first slice)**: missiles can now home in and hit targets — `AutonomousVehicleManager.TickAttack` (every physics step): target inactive → abort back to Standby + report (K6); surface distance (K4 = centroid dist − target AABB radius) > `MissileDef.homingEngageDistance` (100km) → inertial coast without burning (**long-range rendezvous/orbit change = reuse existing features**: player ManeuverPlanner/RendezvousPlanner UI, guidance engine RegisterApproachGuidance/RegisterRendezvousGuidance — missile group is an ordinary group); ≤ boundary → terminal **pure-pursuit torch guidance** (desired = target vel field + LOS×terminalSpeed, does not cancel orbital velocity; EndBurn→StartBurn each step, D15 physics auto-steers/aligns/ignites main net); burnout pre-check (K5 inertial projectile). Supporting: `SpaceEntityGroup.maxAngularRate` per-group override (default 5°/s → missile 20°/s so pursuit keeps up) + serialization; missile spawn attitude aligns main thrust axis (-Z) with exit dir (saves initial 90° slew); **warhead spawn point = first intersection of missile's current step segment with target swept box** (high-speed step ~1.6km >> target box; spawning at "current pos" would land behind box and miss — implements doc's "earliest contact point"). DebugHub "Verbose missile guidance logging" toggle. Build 0 errors (0 new warnings). Deferred: dissociation, lock-lost health, aimOffsetLocal, 1st-order extrapolation/PN tuning, control panel.
- 🔵 **Terminal guidance convergence rewrite (2026-09-07, Attack segment)**: 16-shot salvo against cross-orbit target (36km slant = 20km tangential + 30km radial) exposed a guidance flaw via identical failure mode — all flew past at 1.4–5km (closing rate +700 to +1090 flipped to −460 to −780 within one guidance cycle), then oscillated at 2–14km burning out all 2000kg propellant. Root cause = old "thrust-led direct dive desired = tVel + leadDir×900" (PN LOS-rate variant, θ saturated at 20°): ① lateral correction bandwidth only 900·sin20°≈308m/s, while cross-orbit targets (real combat geometry) had measured lateral delta 1000–1800m/s, impossible to cancel in 3–7s tGo at 3–5km; ② aim limited to ≤20° off LOS (needed 70°+), producing kilometer-scale aim error at short range. Rewritten as **lateral matching + closing cruise**: each step dv = −vPerp×0.8 (zeros lateral component of relative velocity → matches target sideways motion, locks LOS, no lead angle needed) + if closing <300, boost along LOS toward ~450 (boost-only — reversing torch needs 180° flip taking 9s+, impractical; high closing does not brake, just drives straight through; swept box + time-aligned check already handles high-speed impacts). Converged shape = velocity points straight at target, LOS stops rotating → straight hit without overshoot; geometrically unreachable cases (tail chase/escape) fall back to lost-track abort. Deleted VehicleRecord.losPrev (PN leftover). Build 0 errors. **19:53 pure-radial hit round proved geometry was reachable; this was a guidance convergence defect, not orbital unreachability.**
- 🔵 **Collision miss fix (2026-09-07 round 2, Attack segment)**: after new guidance converged, still missed; logs proved even sharper — V1 reached surface dist 0.7km, lateral 2m/s, closing 479m/s on a **textbook collision course** yet passed through with zero collision; after LOS flipped, guidance repeatedly spun 180° chasing (~250kg per pass, 8 passes burned 2000kg). Root cause in **bounding-sphere quick reject** (CheckShipCollisions): rule = end-of-step centroid dist > sum of radii → `continue`. Physics step 2s × closing 479m/s = 958m relative displacement, larger than target sphere span (±57m) — missile jumped straight across the target in one step, ending 209m past it → falsely rejected before swept union detection and segment-level time-aligned check (`MissileSegmentHitsTarget`, the authoritative test) could ever run. Earlier 1.5km impact tests only hit because closing speed was low (end-of-step landed inside sphere), masking this sampling hole. Fix: pairs containing a missile bypass sphere quick reject (GetRecord check), going straight to authoritative segment-level check. Build 0 errors. **Lesson: sphere quick-reject "end-of-step distance" has a sampling hole for any fast pair with per-step displacement > sphere diameter** (same tunneling risk for ship-ship; consider consolidating into segment check later). Later tests proved this fix was correct (pass-through steps reached check), yet still missed — true root cause was next entry (tick order).
- 🔵 **Component tick-order root-cause fix (2026-09-07 round 3, root cause)**: after bypassing sphere reject, still missed; probe logs (guidance line with tick + both positions) exposed the truth — **guidance and collision read missile positions 2s (one physics step) apart**: t=366 guidance missile pos differed from t=368 collision prevG3 by 5506m; same tick guidance reported "0.7km direct hit course" while collision measured 2.6km — the missile's real path never crossed the target box (collision was right, guidance was self-consistent — measurement timestamps differed). Root cause = **GameComponent tick order has no contract** (RimWorld `FillComponents` collects via `AllSubclassesNonAbstract` = parallel LINQ with no OrderBy; measured runtime order was AutonomousVehicleManager → SpaceGameComp → CombatManager, unreliable): physics integration (SpaceGameComp) sat in between, so guidance (AVM) read pre-step old pos and collision (Combat) read post-step new pos — 2s skew on the same tick. At 2753m/s × 2s ≈ 5.5km error, guidance steered toward an old-pos "0.7km" while the real missile 2.6km out was told to flip around, never hitting. **Fix: all per-physics-step consumers driven centrally by SpaceGameComp after physics integration** — `OnPhysicsStepCompleted()` internal method: end of SpaceGameComp step block calls CombatManager (previous %2 physics step block: projectiles/weapons/sync/collision/time scale) and AutonomousVehicleManager (prune + Mission execution) — all consumers share the exact same tick and positions, eliminating order dependency. Build 0 errors. **Lesson: RimWorld GameComponent tick order is unguaranteed — any consumer reading physics positions on the same tick must hook after integration, never self-tick via `%2`.**
- 🔵 **Mandatory Combat time scale during terminal Attack + verified hits (2026-09-07 round 4)**: user decided — **"missile in terminal phase" is peer to "projectile in flight" as a flag forcing 1/60 speed** (otherwise at 60× real speed players cannot see the sprint and impact). AVM adds `HasActiveAttack`, wired into three existing sites: `CombatManager.ManageProjectileTimeScale` (active slow-down request, 60-tick throttle), `SpaceGameComp` 240-tick speed check (hold Combat instead of restoring target speed), `TimeScaleManager.IsInCombatAction` (intercept return-to-Normal commands). Left `IsBattleActive` untouched (avoids altering turret EngageGroups). **Time semantics clarified: in PFL, 1 tick = 1 game second (confirmed by logs: 60kg/s × 2s = 120kg/physics step; missile 2-tick displacement 5506m = 2753×2s); scales = Normal 1× (1 tick = 1 game s = 1/60 real s, i.e., 60× real), Combat 1/60× (1 game s ≈ 1 real s, auto on combat), Fast 8×.** ⚠️ First version of flag checked "mission==Attack and not burned out" — V8 G10 got Attack too late (already 80k km out cruising) and locked the whole scene at 1/60 (09-07 log) → **narrowed to "has entered terminal phase" (`attackStartSurface>0`)**: cruising Attack remains a normal spacecraft without locking time; abort/hit/burnout clears naturally. **In-game verification (13-shot salvo)**: 6 hits on G2 (G3/G4/G8/G9/G11/G12) — all 0.0–0.2km surface dist straight line → `[导弹撞击]` → slab HIT (tEntry=0.000, exact hull entry local coords) → `[弹头命中]` damaged resolution; ~1996kg fuel left on hit (efficient coast convergence, 2000kg tank ample for current engagement); two notes: ① G6-G7 tail-ended each other on same path (50–90 tick fire interval too tight + no cross-volley exclusion) = both converted, warheads timed out at 120s (327km flown) — correct physics, gameplay tip: space out salvos / future dispersion; ② station target (indestructible Part + Map carrier) took repeated 800 direct hits showing only damaged=1/2 — warhead-vs-station damage semantics pending gameplay call. **Log cleanup**: ungated diagnostic missile-pair collision logs hit 8725 lines/test at Combat speed (30Hz real × pairs), bloating memory (Unity memory dump at log tail) → restored global 30-tick gate and deleted `[导弹复核]` probe (mission done — guidance line already carries tick + both coords). Build 0 errors. **Attack full chain (launch→Following→Attack→cross-orbit convergence→direct hit→conversion→warhead hit→AoE) now visually verified in Combat mode.**
- 🔵 **Precise strike (impact offset) + warhead Map AoE blast (2026-09-07 round 5, §14 wrap-up item A)**: ① **`aimOffsetLocal` landed** — `VehicleRecord.aimOffsetLocal` (target local meters y=0, serialized) + launch chain passthrough (`FireFromMapBuilding`/`FireWeapon`/`FireMissileWeapon`/`RegisterMissileLeader` optional param, zero default zero regression) + command chain semantics (`IssueCommand` writes param / keeps on same target / clears on target switch; `SyncFollowerTargets` clears on switch) + `TickAttack` aim point = target anchor + `DVector3.Rotate(offset, e.Rotation)` (sticks to chosen cell as target moves/rotates → impact and blast land there); ② **Launcher precise-strike UI** — `CompMissileLauncher` mirrors designator precise strike: Gizmo "Set Precise Strike Point" → FloatMenu of enemy ships with Maps → `CameraJumper` jump + `Find.Targeter` click cell → store groupId/cell/localOffset + red marker Mote (destroys old marker on reset, fixing minor designator quirk; CompTick auto-clears on dead marker/target); launcher runtime state (manual target/precise point) now serialized (previously unsaved); ③ **Custom Map AoE blast (§14 todo checked)** — `CombatManager.SpawnMapWarheadBlast`: centered on mapped hit cell, linear falloff over `blastRadius` meters (matching 3D AoE), Bomb damage to buildings/Pawns (collect first, resolve after to avoid mutating during iteration); **blast condition (user-finalized): floor at hit cell is NOT "Space"** — Odyssey DLC TerrainDef `Space` (`defName`/`HasTag("Space")` check); if center is Space → skip entirely; individual Space cells in radius skipped; visuals = pure Fleck (center flash + near-field fire/spark sampling, avoids GenExplosion NRE); ④ control panel target list marks `[有图]`. Build 0 errors (Release, 0 new warnings). ⚠️ Not yet tested in-game (coding round); Map blast radius 1500m >> Pocket Map size = nearly whole-map damage (physically consistent in meters, values need tuning); interception/self-destruct 3D blast reaching Map (`ExplodeMissileAt`) and dissociation cloning (N>1) remain deferred.
- 🔵 **Volley root fix (Approach A, 2026-09-08 round 7): full tank per missile + physics N-source aggregator (§5 landed)**. Previous "fuel-tank entity" implementation (N× propellant concentrated in lead + handoff on death / split accounting on dissociation) was reverted after user review — patching "lead death = single point of failure" was just patching the "group = single flying body" propulsion assumption. Root fix: **each missile carries a standard full tank**, physics core adds `GroupPropulsionAggregator : IPropulsionSource` (new file in `Base/Core/`): merges all entity engine networks in the group by (propellant, main/RCS) (homogeneous → ṁ×N, ve unchanged), `TryConsumePropellant` distributes consumption across entities, stock/capacity summed — **zero changes to `ComputeGroupPhysics` itself** (purely interface-driven); only `GetGroupPropulsionSource` adds "Mapless multi-propulsion-entity → aggregator" branch (single entity/rocket/Map hot path unchanged) + `GetMainThrustWorldAxis` drops `as SpaceEntity` cast to scan entities (homogeneous same-attitude volley, byte-identical for single entity). **All accounting vanishes**: entity death = fuel/mass/thrust automatically shrink with entity (`RemoveMissileEntity` simplifies to remove + count); dissociation = pure entity move (`DissociateVolley`, no splitting or refilling); player-planned group burns during merge are naturally exact. Other four user decisions retained: launch 1 group N entities + square array spread (spacing `safetySpacingMeters`=2km = AoE lethal zone + margin, side ≤`arraySideLimitMeters`=10km, compress spacing with one warning if exceeded), **dissociate immediately on terminal takeover** (cloned records share volleyId/offset; after split each computes own surface distance and arrives staggered along heading queue — front AoE cannot reach trailing siblings), launcher "Volley Count" slider 1..32 (0 = follow weapon Def). Per-entity collision/interception: pair union box is broadphase only + `ResolveEntityContacts` per-entity time-aligned check (no false conversion through 10km array gaps; real contact converts and detaches single missile, destroy group only when empty); intercepting a volley = detonate only the hit entity (blast center = entity world pos, `ExplodeMissileEntityAt`); group self-destruct detonates each entity; periodic cleanup of AoE-killed entities (prevents ghost boxes). Panel shows ×N, fuel per single missile. Build 0 errors (Release, pure tests 21/21). ⚠️ Not yet tested in-game; known leftovers: rigid formation rotation semantics for player-planned burns while merged (fuel accounting right, formation doesn't rotate with group), union big-box semantics for non-missile ship-ship rigid collisions (missile branch consumes first).
- 🔵 **Guidance improvement todos logged (2026-09-08, exposed by volley scenario, unimplemented)**: during volley salvo verification roughly half of members slipped past at terminal phase (5/16 hit, 7/16 aborted) — root cause is terminal guidance geometry, not volley mechanics: ① "boost-only" closing speed still blindly boosted to 450 when missile already exceeded target speed (+325 m/s) → LOS flipped on flyby, lateral delta spiked (1→290 m/s) → LOS rotation rate (~57°/s) exceeded 20°/s turn bandwidth → main net couldn't align to fire (burned only 18kg in 7s = RCS trickle) → slipped past; ② lost-track threshold (takeover+3km) insensitive to "slowly opening after near miss", late abort; ③ front-row blast AoE/impulse disturbs trailing missiles within 1.5km. **Todo (see §14)**: closing cap aware of relative speed (stop boosting once faster than target), short-range lateral recapture / turn bandwidth upgrade, validate relationship between dissociation distance and engagement range (60km+ targets should achieve high hit rate — ample tGo + front blast doesn't disturb rear).
- 🔵 **Array changed to depth queue (2026-09-08 round 7 revision, user finalized)**: designing volley test scenarios revealed **square array same-depth lateral rows inevitably fratricide** — lateral members on the same depth row converge to the same target point; arrival time delta from lateral offset (x²/2R ≈ 0.7s@10km) discretizes at the physics step (Combat 33ms), so earlier warhead's AoE (~1km lethal zone) kills trailing siblings (300m separation → 477 damage > 200 HP); the only safe case is "convert on exact same physics step", unrealistic. **Revision = depth queue**: only 1 missile per depth, depth spacing = min(safety spacing 2km, 10km/(N−1)) (N=8 → 1.43km > lethal + margin), lateral only ±0.2·spacing decorative jitter; **volley cap 8** (slider/EffectiveVolleyCount/MaxVolleyCount synced); after dissociation missiles hit staggered down the queue (front explodes with trailing sibling ≥ spacing away → ≤30 damage, survivable). Added 2 test scenarios (DebugHub "Missiles"): `SpawnVolleyImpactTest` (N=8 salvo → dissociate → 8× staggered impacts full chain) and `SpawnVolleyMergedHitTest` (enemy missile hits volley during merged Following phase → new per-entity path: enemy converts singly + struck volley member detaches leaving N−1, siblings continue). `ResolveEntityContacts` adds gated `[弹群接触]` gap pass-through log. Build 0 errors (Release). ⚠️ Pending in-game verification: expected log chains in method comments.
- 🔵 **Collision dual-path unification (2026-09-08, executed after mechanism verified)**: volley mechanism verified in logs (dissociated entities carry fuel / correct group entities / 5 real hits / zero sibling fratricide / clean abort) → deleted "single-entity legacy path" per user gate: pair missile branch no longer forks (`if multi ... else legacy` deleted), all missile pairs use `ResolveEntityContacts` per-entity resolution (single-entity group = 1×1 degenerate, group box = entity box / origin = entity origin, byte-identical geometry); **`HandleMissileContact` (whole-group conversion) deleted entirely**; intercept branch unified to "detonate slab-hit entity (blast center = entity world pos) + RemoveMissileEntity + destroy if empty"; `ExplodeMissileAt` (self-destruct) drops single/multi fork and always detonates per entity. N=1 hit log format becomes: `[导弹撞击] G.. E..→G.. 单枚转化弹头` + `[弹群] E.. 离群` (unified format). Build 0 errors (Release). ⚠️ Pending one in-game regression each for N=1 and volley scenarios.
- 🔵 **Guidance improvements + pure core extraction + volley impulse root-cause fix (2026-09-08 round 8)**: turned "guidance can only be iterated in-game" into "second-level iteration via pure tests". ① **Extracted pure core** `MissileGuidanceCore` (`Base/Game/`, zero Verse/UnityEngine deps, linked into pure test project): `ComputeStep(pos/vel, aimPos/targetVel, targetRadius, params, state)` → dv + action (Burn/Coast/Abort) + diagnostics, stateless except "closest surface dist"; all hardcoded constants in `AVM.TickAttack` (0.8/300/450/600/+3km) moved to `MissileDef` fields (`guidanceLateralGain`/`guidanceClosingThreshold`/`guidanceTimeMargin`/`guidanceLostMarginMeters`; **`terminalSpeed` redefined as "terminal target closing rate"**, XML 800→450). ② **Control law fix (§14 registered ①②)**: closing boost gated by "lateral correction time" — `closingNeed ≤ surfaceDist·lateralAccel/(margin·lateralDelta)`, driving demand very low when lateral error is large or range short so dv naturally becomes pure lateral (main thrust fully corrects lateral delta) instead of blindly boosting to 450 and starving tGo; lost-track check changed from "takeover + 3km" to **closest point + lostMargin (30km)** (old takeover point was often 100km out, never triggering on near-miss 0.3→2.2km); receding (closing<0) = flip to recapture (allows reversing boost along LOS), abort only on geometric loss. **Standalone `lateralGate` disproved by simulation and dropped** — forcing 90° slews wasted extra RCS correction time (no improvement in main-net steps or hit rate). ③ **Quantified fix for volley impulse root cause (registered ③)**: mini volley sim (with AoE impulse `Δv = K·√E·(1−d/R)/mass`) reproduced — spacing 1.43km (squeezed by old `arraySideLimitMeters=10km`) < blast radius 1.5km kicked trailing missiles **320 m/s sideways**, scrambling staggered queue to 5–6/8 hits; spacing 2km (cap raised to 16km, `MissileVolleyMath.ComputeSpacing` floors at `blastRadius×1.2`) → **zero impulse, 8/8 hits**. Root cause of "front blast disturbs rear" was **impulse reaching 1.5km** while spacing had only sized for the 1km lethal zone. ④ **Burned-out inertial missile lifetime cleanup** (K5 gap closed): new `MissileDef.bodyLifetimeSeconds` (default 600s), removed from world on expiry with `[导弹清理]` (previously stayed in collision pool/registry/panel forever). ⑤ **Pure tests 34/34**: new `MissileGuidanceCoreTests` + `MissileFlightSim`/`VolleyFlightSim` mini flight sims (turn-rate cap / 1.5° main-net align gate / RCS fallback / mass depletion / **swept segment-sphere hit check** — point sampling misses at 900m/step, same lesson as §0.3-2), covering reachable envelope (385 combos), recapture, geometric-loss abort, spacing invariants. ⑥ **New scenario** DebugHub "Long-Range Guidance (60km)" (`SpawnMissileLongRangeTest`: N=4 → 60km target, verifying ample tGo high hit rate + zero impulse disturbance; ~133 game s). ⑦ Volley scenario target dist adjusted for longer queue (11.2→15.2km, front still ~1.2km out). Build 0 errors (Release). ⚠️ Pending in-game acceptance: 60km long-range + regressions for 1.5km/volley/merged-hit.
- 🔵 **Volley scenario in-game test (2026-09-08 round 9, 22:52 session)**: 7/8 hits, full chain verified — `[导弹弹群]` spacing rationale line, `[导弹制导] 终末接管` param snapshot, `[弹群解离]`, 8× `[导弹撞击]→[命中详情] slab HIT→[贯穿生成]→[弹头Map爆炸]→[弹头命中]` all clean, zero `[导弹中止]`. **Only miss = lead V1 grazing at 0.3km**, root cause pinned via logs + sim comparison: **on the dissociation step guidance read the pre-dissociation group origin** (lead local offset +7km, off by half the queue length), producing an initial command dir matching the exit axis — **exact match with missile attitude → main net fired immediately at full thrust** (120kg = 158m/s in one step per log), spiking closing from 150 to ~310 before lead's 400m lateral offset (old jitter ±0.2·spacing) was even started → only 2s left to target (slew needs 1.35s + lateral fix 0.85s) → grazed past; V1 then flipped to recapture (working as designed, two `[导弹再捕获]` logs), got back to 166m from target and was killed by sibling warhead AoE (`[爆炸损伤] dist=166m`, 600·(1−166/1500)=533 > 200 HP). **Four fixes**: ① re-fetch geometry after dissociation (`pos/vel/surfaceDist` recomputed, root cause); ② closing cap includes **turn time** (`tNeed = margin×(velToLosAngle/turnRate + lateral/lateralAccel)`, new `MissileGuidanceParams.turnRateRad` from Def `maxAngularRateDegrees`); ③ lateral jitter 0.2→0.05·spacing (400m offset at 1km = 22° LOS angle, too late to fix); ④ guidance verbose log throttle switched to **per-vehicle** (manager-wide shared window got monopolized by first vehicle: V1 took 122 lines, other 7 got 1 each, impossible to compare trajectories). Pure tests 36/36 (added lead-geometry regression + turn-time term tests). Build 0 errors (Release, DLL rebuilt 22:58). ⚠️ Pending re-run for 8/8.
- 🔵 **Volley scenario round 3 in-game test (2026-09-08 round 11, 23:09 session) → slab fix active + exposed convergence bunching fratricide, staggered ignition landed**: prior fixes all verified — clean `[弹群] 合并态入界 → 解离` (lead takeover 0.85km = real pos, stale pos bug gone), 8 staggered takeovers, no same-tick mass conversion, per-vehicle guidance logs (V1 46 lines / V3 77 lines, side-by-side comparable). **6/8 full-chain hits, zero exceptions/aborts**. Still lost 2 to two new failure modes (logs + curves): ① **Convergence bunching → sibling blast fratricide**: missiles converged at different closing plateaus depending on main-net alignment luck (E5=310 / E6=476 — 450 boost only reachable when aligned, RCS trickle while slewing), so E6 closed 166m/s net and collapsed the 2km gap before arrival — **E5 was killed by E6's warhead AoE at 34m from target, 0.1s shy of its own hit** (dist=52m); V1 similarly killed mid-recapture by E4 at 796m. → **Fix = staggered ignition on dissociation**: assign each clone a fire slot by queue depth (`holdFireUntilTick = now + depth/cruise`, game s→ticks scaled by PhysicsSpeedMultiplier); before its slot, `ComputeStep(allowBoost:false)` only fixes lateral error without boosting closing — arrival gap guaranteed by construction ≥ spacing/cruise (2km/450 ≈ 7.4s, beyond 1km lethal zone); issuing a new Attack clears the slot. ② **Insufficient lead convergence time**: lead spawned only ~1.2km from target (14km queue vs 15.2km target), took over at 0.85km, ~5.7s convergence, lateral grew 16→62 m/s (alignment bandwidth couldn't catch up) → grazed at ~50m (outside 30×25×30 box though inside 49m sphere). → **Fix = scenario target dist 15.2→25.3km** (front margin 1.2→11.3km) + launch front-margin warning (`[导弹发射]` Warning when targetDist − queueLen < 5km advising farther target or smaller salvo). (Fallback for 50m grazes = proximity fuze, still logged todo — not expanded this round.) Pure tests 43/43 (added allowBoost=false cases). Build 0 errors (Release, DLL rebuilt 23:26). ⚠️ Pending round 4 re-run: 25.3km target + staggered slots → expect 8/8, zero recapture/fratricide.
- 🔵 **Volley scenario round 4 in-game test (2026-09-08 round 12, 23:29 session) → ACCEPTED (7/8, user ruling: physics correct, 1–2 losses acceptable)**: **lead V1 took over at 10.91km and hit directly** (front-margin fix worked); staggered ignition worked (zero `[爆炸损伤]`, zero sibling **kills**); E3/E4/E6/E7/E8/E9/E10 all 7 hit full chain (slab HIT → Map blast → warhead AoE), zero exceptions/fratricide. Sole loss E5: converging normally at ~1.4km just as E4 detonated — **non-lethal damage** (120 < 200 HP) but ate the blast **impulse** (falloff 0.087 × √1e9 / missile mass → multi-km/s kick, closing +305 → −5535) → recapture couldn't catch up → `[导弹中止] 几何丢失` cleanly back to Standby (abort chain working as designed). Physics note (logged, unchanged): within 1500m warhead AoE, **impulse reaches far beyond the 1km lethal zone** — non-lethal hits still kick hard, throwing nearby missiles aside; that is correct physics. Staggering guarantees "no kills", while "no disturbance" needs longer arrival gaps or smaller blastImpulseEnergy. **Volley salvo scenario closed and accepted.**
- 🔵 **Merged-phase hit scenario in-game test (2026-09-08 round 13, 23:37 session) → found and fixed "zero-offset aims at centroid = aims at gap"**: probe enemy missile chased merged volley G3 (N=4), converged on group centroid — **centroid = empty gap at queue midpoint** (4 missiles spaced 2km apart), passed straight through formation twice with closest dist 0.0km (to centroid) but zero per-entity contact (1324 `[弹群接触]` gap pass-through logs = per-entity resolution properly preventing false conversion); recaptured and hit its own launcher station G2 (K1 doesn't exempt launcher, correct), warhead blast caught drifting E5 (367m, AoE kill) → `[弹群] G3 E5 离群（部件全毁清理）：剩 3 枚` — **single loss, siblings stayed merged, cleanup chain verified**; front-margin warning fired accurately (0.3km < 5km). **Fix (DLL 23:41)**: `TickAttack` zero-offset + multi-entity target → lock onto a random entity (see next entry) — missiles firing at merged volleys no longer pass through empty gaps; single-entity targets (stations/solos) unchanged. Pure tests 43/43 unchanged (AVM game-side edit), build 0 errors. ⚠️ Pending re-run to verify probe hits a formation member.
- 🔵 **Aim lock changed to random + cached (2026-09-08 round 14, user finalized)**: zero-offset lock on multi-entity targets changed from "pick closest entity each step" (O(n) per step) to **pick random entity once, cache for engagement** (`VehicleRecord.aimEntityId` transient field) — each step does one O(1) `GetEntityById` lookup, zero iteration overhead (user requested saving targeting perf); re-randomizing every step wouldn't work (aim point would jump). Automatically re-picks when locked entity leaves group (`ContainsEntity` false) or target switches (new group lacks old entity id). Bonus gameplay payoff: multiple missiles targeting a volley naturally spread across different members. One-time `[导弹瞄准]` log. Build 0 errors (Release, DLL rebuilt 23:46).
- 🔵 **"Hit = leave formation, remaining group flies on" semantics completed (2026-09-09 round 15, user chose A+B+C)**: log comparison revealed this semantic held only on "impact conversion" with three gaps — ① intercept path **detonated before removing** (member still inside group during blast); ② blast impulse applied at **group centroid** to whole rigid group, so a middle member hit (N=4, ±1km) detonated <1500m from centroid kicking survivors ~500m/s sideways (previous E6 at queue tail 3km away was just lucky); ③ AoE-killed members lagged 120 ticks before detachment (periodic cleanup). **Fixes**: **A** reorder intercept path — `RemoveMissileEntity` first, then detonate (capture blast center & def beforehand); **B** own blasts exempt own group — `ApplyExplosionDamage`/`ApplyExplosionImpulse`/`ExplodeAtWorldPoint`/`ExplodeMissileEntityAt` add `excludeGroupId`; intercepts/self-destruct/member warheads (`ProjectileInstance.sourceGroupId` is already source group, zero new fields) skip damage/impulse on own surviving group while affecting others normally; **C** immediate detachment on AoE kill — `ApplyExplosionDamage` collects destroyed missile entities (including lingering shells) and calls `RemoveMissileEntity` after group iteration ends (avoids mutating during iteration); caller destroys empty groups (projectile path immediately; `TriggerExplosion` inside pair loop → deferred to `destroyedMissiles`); paired with empty-group guard in `ApplyExplosionImpulse` (prevents mass div-by-zero NaN). AVM 120-tick cleanup demoted to non-blast fallback. Pure tests 43/43 unchanged (game-side only), build 0 errors (Release, DLL rebuilt 00:13). ⚠️ Pending in-game check: verify `[弹群] 离群` precedes `[导弹单枚引爆]` and surviving group velocity stays undisturbed.
- 🔵 **Station destruction semantics finalized + Map blast radius changed to 5 cells (2026-09-09 round 16, user decided)**: ① **Station destruction semantics = current implementation IS the design**: Maps have no HP bar; warheads entering the Map **destroying buildings IS the granular damage** (station part remains `isIndestructible`; earlier "800 direct damage shows only damaged=1/2" mystery resolved — semantics, not bug); "key buildings destroyed → station destroyed" chain deferred as follow-up. ② **Separate Map blast radius from 3D AoE**: new `MissileDef.mapBlastRadiusCells` (**cells**, 1 cell = 1 m, user set to 5 cells) passed via `ProjectileInstance.mapBlastRadiusCells` to `SpawnMapWarheadBlast` (eliminates overkill of old ceil(blastRadiusMeters)=1500 cells flattening whole map); **3D AoE `blastRadius`=1500m stays unchanged** — spacing 2km / impulse exemption / staggered ignition invariants all remain based on 3D radius (`MissileVolleyMath` pure tests unchanged), never confuse the two. Log changed `R={..}m` → `R={..}格`. Pure tests 43/43 unchanged, build 0 errors (Release, DLL rebuilt 00:41). ⚠️ Pending in-game observation: visual feel of 5-cell blast (impact at hull edge damages nearby structures).
- 🔵 **Volley scenario round 2 in-game test (2026-09-08 round 10, 23:02 session) → caught 2 more slab geometry bugs**: symptom = **no dissociation, all 8 converted on exact same tick** (`[导弹撞击] G3 E3..E10` back-to-back, contact points 2010m apart = queue spacing = each missile's own pos). Diagnosis: ① `RaySlabIntersection` always returned hit on **degenerate zero-length segments** (start==end) — all three axis slabs skipped → tNear/tFar stayed ±∞ → always true; and `ResolveEntityContacts` used `xStart = xEnd` when `cx.hasPrev=false` (first physics step of newly created group), so **every entity registered contact** at its own position. Round 1 missed this only because step 1 was short (target hadn't entered union box); round 2 step 1 at Normal speed was 5.2km, jumping straight across target so union box covered on tick 1 → degenerate hit consumed. ② Unit tests caught a second slab bug: when dir component is 0, old version **skipped the axis slab** (instead of checking inside-slab bounds) → segments "parallel and outside slab" falsely hit (e.g. parallel to X axis but Z off by 100m). **Fix**: extracted `RaySlabIntersection` into pure core `SlabMath` (`Base/Core/`, linked into pure tests; CombatGrid delegates preserving old API): degenerate segment = point-in-box check; parallel axis = inside-slab check (else false). `ResolveEntityContacts` first step back-projects one step by velocity (`pos - vel·dt`, `dt = UPDATE_INTERVAL_TICKS×speed`, constant made internal for reuse) — removes zero-length segment and prevents first-step tunneling. Added 6 `SlabMathTests` cases (degenerate in/out, pass-through tEntry accuracy, parallel outside, past box, 5.2km high-speed crossing). Pure tests **42/42**, build 0 errors (Release, DLL rebuilt 23:05). ⚠️ Pending re-run for 8/8.

- 🔵 **Warhead trajectory switched to "system-frame gravity field + 2-physics-sec 3rd-order Taylor segments + intra-segment interpolation" (2026-09-14, A0/A2 same batch)**: old warheads used `CombatGrid.ComputeProjectileGravity`, subtracting `GetBodyWorldPosition` **absolute coords** (recursive to star, Earth includes 120,000km solar offset) from **planet-frame relative coords** (`ProjectileInstance.position`), injecting a planetary orbital offset every step. Magnitude: solar term became **800 m/s²** (should be 1.39), Earth term **0.0139** (should be 8) — net effect: pulled by a central gravity GM≈2e16 (100× real Earth) while real gravity vanished. Hidden long-term because warheads spawn at impact and usually resolve `HandleWarheadImpact` within **one physics step**; only missed warheads (120s lifetime) accumulated it.
  **Fix**: warheads switch to **same gravity field as ships/missiles** (A0: `NBodyIntegrator.FieldAccelJerk`, summing all bodies in the planet system in system frame, signature free of "orbiting body" param), building a **3rd-order Taylor segment every 2 physics seconds** (`TaylorSegment`; interpolation polynomial and `ThirdOrderTaylorStep` merged into sole formula `TaylorInterpolate`), flying by interpolation inside each segment — gravity eval rate drops 1/physics-step → 1/120 (Combat mode). `ProjectileInstance.systemBodyId` (= reference frame = system ID) selects the field directly.
  **§10 design intent is now actually true**: "warhead curves under gravity, misses naturally decay into orbital debris" was **false** before — the frame bug sucked missed warheads toward planet center under 100× gravity instead of decaying into orbit.
  🔴 **Same batch caught & fixed a real bug (via new quantitative probe ㉔)**: segment rebuild wrote `baseTick = physicsTickNow` while segment start state was from the **previous step** → evaluated `t=0`, skipped advancing that step = **lost 1 step per segment**. Impact: Combat mode (2s = 120 steps) lost **0.83%** velocity, Normal mode (2 steps) lost **33%**. **All "looks fine" readouts hid it** (`|pos|` constant, `|vel|` constant, `|a|` = μ/r² exact, 61 segments ≈ 120s/2s exact); only comparing actual offset from spawn line against **½|a|t²** exposed it (measured 3.99–5.16×, fixed 1.00×). Fix = pass `proj.prevUpdatePhysicsTick` (timestamp of the state) on rebuild.
  **Guidance param unification (A1)**: `MissileGuidanceParams.CreateDefault()` was a **hand-copied parallel duplicate** of `MissileDef` defaults and had already drifted in 2 places (`deadband` 1.0 vs 0.5 in-game, `lateralAccel` hardcoded 83.0 vs 80.0826 derived from thrust/wet mass) → numbers now defined once in `MissileGuidanceDefaults`, `MissileDef` only overrides tunables, `lateralAccel` shares one formula on both sides.
  **In-game acceptance (one-click PASS, 8/8 phases covered)**: warhead segment `|a| = 0.178 m/s² = 1.00× μ/r²` (GEO 33,560km), cosine toward planet center 1.000; missed warhead free flight `actual offset / ½|a|t² = 1.00×` (20.0m / 20.0m); new scenario `SpawnMissedWarheadTest` (GEO circular warhead, no nearby targets, lives full 120s). Regression guards in pure tests: curvature ratio pinned 0.99–1.01, multi-segment (200s) error vs exact circular orbit <1m.

---

## 0.2 Pre-Kickoff Finalized Decisions (2026-09-06, Locked; §6–§9 Updated)

| # | Pending Item | Decision |
|---|---|---|
| K1 | Launch instant / cruise self-collision | Spawn point = **launcher muzzle extended outward along exit dir beyond mothership AABB** (launcher responsibility); same-volley sibling collisions **permanently excluded** (prevents salvo/formation self-destruct); no "permanent launcher exemption" (hitting mothership = player mistake, consistent with non-blocking IFF) |
| K2 | Body/warhead param carrier | New **MissileDef** (extends Def): body (Part size / dry mass / HP / PropellantDef / ve / massFlow / full tank) + warhead (`missileDamage` / `blastRadius` …); WeaponDef keeps only launch/salvo/muzzle semantics |
| K3 | Launch cost | Deduct `WeaponInstance.ammo` (salvo N counts against ammo), full propellant tank injected directly into lead missile; mothership propellant/fuel chain deferred (same batch as TODO F1 resupply) |
| K4 | Distance convention | Dissociation threshold / DirectTorch-Rendezvous boundary / window entry all use "centroid dist − target AABB radius = **surface distance**", Def-configurable defaults (dissociation 5–20km, DirectTorch boundary 100km) |
| K5 | Miss | **Never actively declare miss**: contact = conversion; unreachable = burn dry → inertial projectile (auto-cleaned after Def lifetime) |
| K6 | Target inactive | Abort current action → **return to Standby awaiting reassignment** (no auto self-destruct; status reported on panel) |
| K7 | Command model | **Only impact is automatic**: Mission-based (Attack / Loiter / Standby / SelfDestruct), everything prior to impact is commanded by player or future AI; missiles never run autonomous Replan / Torch / target acquisition (§6–§9 updated) |
| K8 | Loiter v1 | = player/AI deploys to "co-circular, same-direction, trailing phase ΔL" orbit with engines off; when to attack is decided by player/AI issuing Attack (no autonomous window entry) |
| K9 | Missile recognition | In collision pool, "is this a missile?" = AutonomousVehicleManager reverse lookup by groupId (no identity field added to SpaceEntityGroup); runtime carries volleyId / launcherGroupId for exclusion set |
| K10 | Missile entity | Mapless entity with body Part (modeled on [CreateTransitVehicle](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/BoardingManager.cs#L663-L715): `localBoundsSize` sets AABB / `HullMassComponent` sets dry mass), params from K2 MissileDef |
| K11 | Mapless propulsion class | Missiles (lead + child) = **axial main drive + weak RCS secondary net** (main net along local axis default -Z + 10° cone + **magic reaction wheel slew alignment**; RCS = `PropulsionData.isVectoredRcs=true` full-vector low thrust: corrects during slew, backs up after main burns out — RCS and main **must use different propellants**). Torch/orbit change = two-phase slew + burn, RCS corrects during slew, slew time included in convergence. Shuttle/EVA/drone = omnidirectional (full vector). General rules & status in [Steering and Thrust Orientation Design D15](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/DesignNotes/Steering-and-Thrust-Orientation-Design-20260829.md). ~~Full-vector no-alignment~~ (deprecated for missiles) |

## 0.3 Pitfalls and Lessons Learned (2026-09-07 Field Notes, Three-Day Closed-Loop Debug Summary)

**Final debug order for "cannot hit"**: first verify **measurement baseline consistency** (same tick, same position), then suspect control law, and only last inspect geometry — the three root causes appeared in exact reverse order, each disguised as a "guidance defect" and burning multiple test rounds:

1. **RimWorld GameComponent tick order is unguaranteed (most expensive lesson)**: `Game.FillComponents` collects all GameComponent subclasses via reflection (`GenTypes.AllSubclassesNonAbstract` = `AllTypes.AsParallel().Where(...).ToList()` — **parallel LINQ with no OrderBy, no contract**; empirically leans alphabetical but unreliable and may shift across startups). Physics integration (SpaceGameComp) sat between guidance (AVM) and collision (Combat) → same tick read positions one physics step apart (2s ≈ 5.5km @ 2753m/s), steering toward an old-pos target while the collision box sat elsewhere — visually indistinguishable from "crazy guidance / unreachable geometry". **Rule: any per-physics-step consumer reading physics positions on the same tick MUST run after SpaceGameComp integration (`OnPhysicsStepCompleted`), never self-tick via `%2` — fixes must never rely on component order assumptions.** Diagnostic: log tick + both coords in guidance and compare against collision on the same tick to immediately see "whose position is stale".
2. **Discrete sampling hole (end-of-step criterion)**: collision bounding-sphere quick reject checked "end-of-step centroid dist > sum of radii" — when single-step relative displacement (958m @ 479m/s×2s) exceeded target sphere span (±57m), pass-through steps were skipped; swept "union box" similarly misses gaps between endpoints. Low-speed tests all pass, high-speed always fails — most insidious. **Rule: for any discrete endpoint check, ask "single-step displacement vs. target scale"; use continuous segment detection (slab) + time-aligned check for fast objects, placed *before* or bypassing quick reject.**
3. **Guidance convergence bandwidth**: PN LOS-rate (θ saturated 20°) gave only 900·sin20°≈308m/s lateral correction bandwidth vs. measured 1000–1800m/s on cross-orbit targets → impossible to cancel in 3–7s tGo at 3–5km. **Rule: design guidance assuming cross-orbit target motion is the norm — zeroing lateral relative velocity (velocity matching) + boost-only closing cruise is far more robust than predicting lead; check turn-rate (20°/s) × guidance period (2s) bandwidth limit before choosing a law.**
4. **Time scale vs. debug logging coupling**: in Combat mode (1/60), real tick rate stays 60/s, turning "ungated log × physics step × pairs" into 30Hz spam — 8725 lines/test OOM'd memory. **Rule: diagnostic logs must be throttled and removed once done; estimate line count before running in slow-mo.**
5. **Time unit conversion**: PFL 1 tick = 1 game second (vanilla RimWorld 1/60s intuition does not apply); Normal 1× (60× real) / Combat 1/60× (1× real, auto on combat) / Fast 8×. Calculate log conversions, constant calibration, and player feel separately — "2s guidance period" is 2 real seconds in Combat mode and 1/30 real second in Normal.
6. **Combat slow-mo flag semantics**: slow-mo flag must pin to "actually engaged in terminal action" (`attackStartSurface>0`), not mission type — cruising Attack (commanded too late, outside takeover boundary) permanently locked the whole scene at 1/60.
7. **Same-path rapid fire = tail-end collision**: no cross-volley exclusion (by design); firing rapidly from the same launcher at the same target causes trailing missiles to catch leading ones and convert mutually (both wasted). **Gameplay rule: space out salvos on the same target; future salvo dissociation needs spread/arrival stagger to prevent fratricide.**
8. **Calibrate guidance params decoupled from physics step size**: keep all control constants (boost 450, lateral gain 0.8, closing threshold 300) in "game s / physics step" semantics — when physics step shrinks to 1/30s (Combat), per-step gains auto-scale with identical behavior (verified 09-07 on G4 completing boost cleanly in 2.7m/s steps). Never hardcode "per-step Δv".
9. **Offline simulator hit detection must also be swept**: mini missile sim checked "end-of-step point dist < radius", guaranteeing misses at 900m/step vs. 57m target — showing fake "all failures near-missed then aborted", same root cause as §0.3-2. **Rule: any offline physics repro sim must match game hit/event semantics (continuous segment check) or false negatives corrupt control-law tuning.**
10. **Pure math checks must have unit tests**: two `RaySlabIntersection` bugs (degenerate zero-length always true, "parallel outside slab" false hit) were dependency-free pure geometry — caught the very round it was extracted into `SlabMath` and unit-tested. **Rule: geometry/math inside huge game files never gets tested; any criterion implicated by weird logs gets extracted + unit-tested.**
11. **Stale geometry on group-restructure tick**: dissociation/splitting shifts the "position baseline" (group origin moves to lead world pos, entity local offset zeros) — downstream consumers reading cached pre-restructure origin that tick suffer up to half-queue error (+7km at lead), causing initial command to match attitude and fire main net immediately (09-08 lead graze). **Rule: any restructure shifting position baseline requires re-fetching geometry same tick before computing commands.**
12. **Centroid loophole in rigid-group impulse model**: blast impulse Δv = K·√E·falloff/**groupMass** applied to whole group using blast-to-**group-centroid** distance — hitting a middle member (±1km) puts the blast right next to centroid, kicking survivors hundreds of m/s. **Rule: member death ordering = detach first, detonate second (A), own blast exempts own group (B), AoE kill detaches immediately leaving no shell window (C); guard empty groups against div-by-zero NaN.**
13. **Log throttling must be per consumer**: sharing one throttle window across multiple instances lets the first vehicle monopolize it (V1 took 122 lines, other 7 got 1 each). **Rule: keep throttle state on the logged object (per vehicle/entity), never on the manager.**

---

## 1. Background (Problem)

PFL space combat already has ranged direct fire (`CombatManager` projectiles / Ray / lead) and close capture (boarding), but lacks **guided weapons that plan orbits, ambush, and pursue**. A missile's value is not "a faster shell", but:

- **Ambush**: pre-deploy onto a target's expected orbital plane, engines off in silent standby; when the target enters the window (player/AI judges and orders Attack), torch sprint — low dV, stealthy, tactical.
- **Pursuit**: after player/AI orders Attack, rendezvous planning (Lambert/Gooding), maneuver queue orbit changes to close in, terminal torch impact.
- **Commanded autonomy (automatic impact)**: issuing Attack completes the impact autonomously (fire-and-forget impact segment); pre-impact deployment/maneuvers are commanded by player (or future AI); target maneuvering triggers "lock lost" reporting for player/AI disposition (§8).

Physically, Drones and Missiles are the same class of object (Mapless autonomous craft), differing only in behavior profile. This design unifies both as `AutonomousVehicle` to avoid two parallel systems.

---

## 2. Core Concepts

| Concept | Definition |
|---|---|
| **AutonomousVehicle** | Mapless pure-physics autonomous craft (`HasMap=false`) = independent group + entity + ID, registered in AutonomousVehicleManager. Missile / Drone are its two **behavior profiles** |
| **Volley Group (MissileGroup)** | Logical unit for a salvo of N missiles: cruise materializes 1 lead group + entity (§5.1 single equivalent body); N−1 clone into independent sub-groups on dissociation. `entityIds` multi-entity support reserved for sub-groups/markers |
| **Torch** | Constant high-acceleration burn (`StartBurn` ramped dV state); missiles don't brake, instead accelerating to terminalSpeed → one-way torch |
| **Satellite Cruise** | Gravity-dominated orbital motion (circular orbit analytics / N-body free flight); orbit changes via maneuver queue; silent standby = engines-off circular orbit (Standby/Loiter) |
| **Combat Radius** | = missile `MaxDeltaV` (derived from injected propellant + ve). Remaining dV = "how far can it still chase" — readable, plannable, UI-ready |
| **Lock Lost** | Target maneuver invalidating rendezvous solution. Not a boolean event, but a continuous degradation quantified by "solution health check"; dead solution → abort impact back to Standby + report; player/AI decides next step (§8) |
| **Solution Health** | Predicted closest approach vs. extrapolated target position after completing current maneuver sequence. > threshold → solution dead → abort + report |

---

## 3. Architecture Overview

```
Launch (FireWeapon Missile branch, CompMapTurret salvo)
  └─ Inherit mothership group pos/vel (spawn outside muzzle, clear of mothership AABB) → create volley (1 group + 1 lead, N logical, §5.1)
       → Default Mission = Attack(current target) or Standby (§6/§9)

AutonomousVehicleManager (GameComp, sole manager: volley + full member lifecycle)
  ├─ IDs: independent incrementing sequence (nextVechicleId), shared across Missile/Drone states (Drone deferred)
  ├─ Mission execution: execute player/AI commands (Attack → maneuver → auto impact; Loiter silent standby; Standby)
  │   ├─ Changes: maneuver queue (ambush insertion / rendezvous transfer, shared by lead), triggered only by command
  │   └─ Solution health check (low freq, ~every 120 ticks, inside Attack) → dead solution = abort to Standby + report (§8)
  ├─ Guidance tick: distance-tiered rate reduction (cruise 60 / mid 12 / terminal 2 ticks)
  │   └─ 1st-order extrapolate dv → slew (magic reaction wheel aligns main axis) → StartBurn (ramped dV, axial cone thrust, §7/D15)
  ├─ Terminal phase (Attack auto segment): dissociate volley → per-missile torch sprint → ExitCircularOrbit
  │   ├─ Hit (impact-style = AABB conversion handoff) → heavy part HP + F3 Map impact + warhead AoE (§10)
  │   └─ Lock lost / target inactive → abort → Standby (§8/§0.2-K6); propellant dry → inertial projectile
  └─ Command: player/AI issues Mission via Window_MissileControl / IssueCommand (Attack/Loiter/Standby/SelfDestruct, §9)

Physics / Collision
  └─ Uses standard pipeline end-to-end (SpaceGameComp integration + CombatManager collision), IsCollidable=true throughout
       → Friendly fire / interception / proximity fuze detonation all work naturally (same-volley self-collision excluded, §0.2-K1)
```

**Responsibility boundaries**: AutonomousVehicleManager **does NOT** do — entity/group creation (launch chain), physics integration (`SpaceGameComp`), collision checks (`CombatManager`; missiles only read positions for guidance, isomorphic to BoardingManager).

---

## 4. Unified Entity AutonomousVehicle (Missile = Drone)

Two profiles on the same base (Mapless `SpaceEntity` + group + member pool):

| | Missile (v1) | Drone (deferred, placeholder) |
|---|---|---|
| Semantics | One-way expendable | Reusable, armed patrol/loiter |
| Propulsion | `PropulsionData` (strong propulsion, independent maneuvering) | Same |
| Propellant / Ammo | Injected propellant = combat radius | Injected propellant + drone weapon ammo |
| End state | Impact blast / miss self-destruct / dry inertial projectile | Return to base / burn dry crash (deferred) |
| Members | N (logical count; cruise materializes 1 lead, dissociation clones N independent sub-groups, §5.1) | 1 or N |

- **Missile = expendable profile of Drone**: entity, guidance, collision, rendering, serialization all reused; profile only switches "end-state behavior branch".
- File plan: `Base/Game/AutonomousVehicleManager.cs` (manager + `AutonomousVehicle` data + guidance state machine + profile branch).
- **Missiles carry PropulsionData** ([SpaceEntity.PropulsionData](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Core/SpaceEntity.cs#L491-L516)): `PropellantDef` + `ve` + `massFlow` + `mass`/`capacity` (kg); lead injected full at launch (§5.1 single equivalent body); `MaxDeltaV` = combat radius (`ve·ln(wet/dry)` display). Real burn consumes propellant per mass flow rate each step, reducing mass → `RemainingDeltaV` drops naturally → burnout (`BurnExhausted`) extinguishes torch → inertial projectile. (`WeaponDef.missileFuel` **kept**, redefined as "standard injected propellant kg per missile": lead full tank, child `capacity` cap, and resource settlement base.)

---

## 5. Volley Group (Merged Representation, Performance Core)

> Confirmed existing capability: `SpaceEntityGroup.entityIds` (`HashSet<int>`) + `AddEntity/RemoveEntity/GetEntityIds` natively support multiple entities; `GetGroupRadius/GetGroupMass` already aggregate by group. Volleys **need no architecture extension** (cruise only needs 1 lead entity; multi-entity support reserved for dissociated sub-groups and optional markers, see below).

```
Salvo of N (same turret, same muzzle vel, same guidance → near-collinear trajectories)
├── Cruise phase: whole volley = 1 group, 1 physics entity (lead), inside global collision pool
│   ├── Physics: whole volley runs as "1 standard missile" — mass/propellant/thrust all single-missile scale (§5.1, zero core changes)
│   ├── Guidance: recompute dv on lead, one group-level StartBurn applies same ΔV to all (collinearity preserved naturally)
│   ├── Fuel: burns only lead's tank; lead's remaining = each missile's remaining (N burn in lockstep, §5.1)
│   └── Formation visual (optional): unpowered, negligible-mass offset markers spread 50–200m, rendering / corridor AABB only
└── Terminal phase (dist < dissociation threshold): seed from lead's current state, clone N independent sub-groups (§5.1)
    ├── Now only near target, active independent missiles = N, cost controllable
    └── Each child carries an aim offset (salvo covers different hull sections)
```

**Volley dV model: single equivalent body + dissociation clone (finalized 2026-09-06, replacing earlier "shared dV pool" and same-day "equal-split consumption")**:

**During cruise the entire volley runs as 1 standard missile** (dry mass of 1, full tank `missileFuel` of 1, thrust of 1 engine), taking `ComputeGroupPhysics`'s existing **single-source burn path with zero physics-core changes**:

- **Basis (exactness of single equivalent body)**: N identical collinear missiles follow identical trajectories governed by single-missile params (ṁ·ve/(m_dry+M)) — **at every instant all N share exact position/velocity/remaining dV**, so 1 representative (lead) models full motion and dV exactly without per-missile sim or parallel-engine accounting.
- **Resource accounting**: launch settles cost for N units (ammo + N×`missileFuel`); cruise actually deducts only lead's tank. **Logically all N burn at identical rate → lead's remaining IS every missile's remaining**, conserving the N paid units with zero split math.
- **Entity makeup**: only 1 physics entity in cruise (lead). N−1 don't instantiate until dissociation; optional **unpowered negligible-mass** offset markers for visuals/corridor AABB (excluded from burn/dV/detachment), skippable in v1.
- **Dissociation = cloning**: at dissociation point (§pending #2, favoring 5–20km), seed from lead's **current snapshot** (pos/vel/attitude/body/orbit params) and spawn N independent sub-groups:
  - Each child = standard missile entity + `PropulsionData` (`mass` = lead's current remaining, `capacity` = Def `missileFuel` full tank) + individual aim offset;
  - Children become independent missiles (own guidance / collision / terminal torch); parent group retires.
- **Differences from earlier drafts (both dropped)**: ~~shared dV pool aggregation~~ (API doesn't exist) and ~~equal-split consumption~~ (separate equal tanks + N-way split in ComputeGroupPhysics) are not used — the latter over-models hot-path math without added realism.

**Why this beats "exclude from collision pool"** (decision revision log):
- Friendly fire is gameplay (crossfire / salvo hitting allies); physics consistency never yields.
- `IsCollidable=true` end-to-end → interceptable, can hit third parties, triggerable by proximity fuzes.
- Performance comes from **data-structure optimization** (merged collinear representation), not breaking semantics by excluding from the system.

**Pending alignment details** (#1 aligned 2026-09-06; #2/#3 pre-kickoff):
1. ✅ ~~Cruise group shares dv (centroid guidance)~~ **Aligned**: under single equivalent body lead IS the whole volley → "centroid guidance" reduces to single-body guidance (§5.1); offset markers affect only visuals & corridor AABB.
2. Dissociation threshold: `engageDistance` (50m) is too late — missiles stack on one point wasting themselves. Favor **a set distance near target (e.g. 5–20km, Def-configurable), assigning distinct aim offsets per member**.
3. Cruise "corridor AABB" (offset marker + sweep) → wider friendly-fire/intercept box, keep spread modest (50–200m). Without markers in v1, cruise collider = single lead size.

---

## 6. Launch Chain (FireWeapon Missile Branch)

- Launcher = existing `CompMapTurret` with `weaponType=Missile` `WeaponDef`, salvo reuses `FireVolley` — one salvo of `missileCount` = one volley group, size controlled by Def.
- `CombatManager.FireWeapon` adds `WeaponType.Missile` branch (currently only Ray/Projectile, [FireWeapon](../Gameplay/Combat/CombatManager.cs)):
  - Muzzle = `spawnPos`, **spawn = muzzle extended outward along exit dir beyond mothership AABB** (computed by launcher to avoid initial overlap); initial vel = mothership `groupVelocity` + toward target × `missileSpeed`.
  - Create volley group + **1 lead entity** (`linkedMapId=-1`, `HasMap=false`, `PropulsionData` filled full), N logical (§5.1); launch cost deducts `WeaponInstance.ammo` (§0.2, fuel chain deferred).
  - Default Mission = `Attack(current designator target)` (fire-and-forget baseline) or Standby (player choice) → register in AutonomousVehicleManager.

**Two hard forks between Missile and Projectile branches** (added 2026-09-06 reconciliation):
1. **Must NOT enter Combat time scale**: Projectile immediately calls [SetCombatModeImmediate](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L1438-L1440) for bullet time — paced for cannon duels. Missiles are slow weapons; launch never enters Combat mode, branch must never call it.
2. **No ballistic lead calculation**: Projectile uses `ComputeLeadAimPoint` (quadratic on `projectileSpeed`). Missile muzzle speed is tiny vs. orbital velocity (~7.8km/s) and guidance converges dynamically — exit dir points at **target current/extrapolated pos**; lead is owned by AutonomousVehicleManager's guidance loop (§7).

**Launch entry (command-driven model, finalized 2026-09-06)**:

```
Launch (inherit mothership pos/vel; spawn = outside launcher muzzle, clear of mothership AABB — launcher responsibility)
└── Initial = Standby (or carrying 1 pre-issued Mission)
    ├── Mission = Attack(target): sole "auto segment"
    │   ├── Dispatch path by surface dist to target AABB (unified distance = surface dist, §0.2):
    │   │   ├── DirectTorch: already ≤ DirectTorch boundary (e.g. 100km, Def-configurable) → no re-orbit, dissociate → torch impact
    │   │   └── Rendezvous: farther → rendezvous transfer → close approach → dissociate → torch impact
    │   └── Once started, impact completes automatically (contact = conversion handoff, §10)
    ├── Mission = Loiter(ΔL): player/AI deploys → maneuver into standby orbit → engines off silent
    │        (v1 = co-circular with target, same dir, trailing phase ΔL, see §0.2)
    ├── Mission = Standby: hold current orbit
    └── Mission = SelfDestruct
All maneuvers before impact starts are commanded by player (or future AI); only the issued impact segment runs autonomously.
A new Mission immediately overwrites the old Mission.
```

**Launch constraints (none)**: any platform state can launch (free flight / circular orbit / combat), inheriting instantaneous state vector. Circular orbit is not a launch prerequisite. Launch cost deducts abstract `WeaponInstance.ammo` count (N missiles; fuel chain deferred, §0.2).

---

## 7. Guidance and State Machine (Satellite Cruise + Torch Terminal)

```
Standby / Loiter (commanded gravity-dominated orbit: circular analytics / N-body free flight; silent engines off)
   │  player/AI issues Mission
   ├── Attack(target) (auto-segment entry)
   │   ├── Maneuvering ── dispatch by surface dist: DirectTorch (≤ boundary, no re-orbit) / Rendezvous (transfer)
   │   │       (reuses RendezvousPlanner/OrbitTransferPlanner; Rendezvous still overridable before close approach)
   │   └── Terminal ── autonomous segment (only execution past this instant is non-overridable) ── dissociate → ExitCircularOrbit → torch sprint
   │           ├── Hit (contact = boom) → heavy part HP + F3 Map impact + warhead AoE
   │           ├── Lock lost / target inactive → abort impact → Standby awaiting new Mission (§8)
   │           └── Propellant dry → inertial projectile (never actively declare miss, §0.2)
   └── SelfDestruct
```

**Guidance rate reduction (per physics step ≈ every 2 ticks, tiered by distance)**:

| Phase | Distance | Guidance Rate | Notes |
|---|---|---|---|
| Cruise | > 50km | Every 60 ticks | Gravity-dominated; small effect of heading error |
| Midcourse | 5–50km | Every 12 ticks | Standard integration, 1st-order extrapolation dv |
| Terminal | < 5km | Every 2 ticks | Full sprint + point-box / swept hit checks every step |

- **1st-order extrapolation**: `aim = targetPos + targetVel × t_go`, a few vector ops, no iterative solver.
- **Axial main-drive burn (missiles upgraded 2026-09-06)**: missiles are **no longer full-vector alignment-free** — main net fires only inside **cone angle** around local main axis (default -Z, `mainAxisLocal` configurable; cone default 10° Def-configurable); when misaligned on a step → **slew only, zero thrust, zero fuel** (magic reaction wheel sets angular velocity capped at `MaxAngularRate`, missiles may configure higher turn rate), firing only once aligned. → **Guidance = two-phase slew + burn, slew time included in convergence**. Missiles also carry a **weak RCS secondary net** (`PropulsionData.isVectoredRcs=true`, full-vector low thrust): corrects during slew and backs up after main burns out (net selection rules in [Steering and Thrust Orientation Design D15](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/DesignNotes/Steering-and-Thrust-Orientation-Design-20260829.md)).
- **Implementation baseline (2026-09-08)**: guidance runs **every physics step** (tiered throttling table above not implemented — only a few vector ops, negligible cost; throttling introduced phase lag lethal in terminal phase). Control law = zero lateral relative velocity + dual-gated closing boost (threshold + lateral-correction-time cap) + geometric loss check; all params Def-configurable, extracted to pure core `MissileGuidanceCore` (pure-test iteration, see §0 round 8 note).
- **dV consumption**: under torch model ΔV = a·dt per step, hooked into group `StartBurn(dV)` `remainingBurnDV` ramp + [ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813) `HasActiveBurn` branch consuming by network flow rate (Mapless follows D15 classification: missile main-drive uses "in-cone axial" sub-branch, slew-only burns zero fuel when misaligned; omnidirectional uses full-vector branch); cruise deducts only lead's tank (§5.1 single equivalent body). Burnout (`BurnExhausted`) terminates burn → inertial projectile (pure ballistic) — "predictable and dodgeable after burnout" is a natural intercept window.

**Performance conclusion**: cruise/ambush circular analytics O(1) lazy cache (**cheaper than any integrator**), low-freq orbit changes, throttled guidance, merged volley Groups — steady-state cost for 100 missiles ≈ 1 sweep + ~2 guidance recalcs + minimal terminal integration per step, zero impact on existing pipeline, no parallel structures needed.

---

## 8. Lock-Lost Semantics

**Check = "is the solution still alive?" — continuous degradation, not boolean. Decision maker = player/AI, NOT the missile** (command model finalized 2026-09-06):

- Solution health check (group-level, ~every 120 ticks, meaningful only inside Attack segment): extrapolate current maneuver sequence, compare predicted closest approach vs. extrapolated target pos; miss > threshold (e.g. 2× dissociation distance) → solution dead.
- When dead, the missile **does only one thing: abort current impact → return to Standby, report lock-lost event to player/AI** (panel status + optional Message). Follow-up is decided via new Mission by player/AI:
  - Replan (re-issue Attack): requires dV budget (new solution dV ≤ remaining × 0.8, keeping terminal reserve); otherwise Torch commit or give up;
  - Return Loiter (issue Loiter): saves dV, preserves threat;
  - SelfDestruct / switch target.
- **Debounce (hysteresis gate)**: target |Δv| < 5m/s and position error < 1km does not kill solution or report (prevents noise spam). dV budget = cap on player/AI re-attack attempts.

**Emergent gameplay from command model**:
1. **Silence = safety / maneuver = survival**: target circular orbit engines-off → predictable → solution never dies; maneuvering breaks the solution → forces player to re-issue → drains missile dV → true dV race.
2. **Terminal race**: target burns after dissociation torch → missile only has terminal corrections; lock-lost aborts to Standby (at this range basically escapes or self-destructs) → direct head-to-head dV contest.

**Detection model is omniscient in v1** (missile group tick reads target group state directly), no "must see to update". Detection links (relays/seekers) wait for constellation networking.

---

## 9. Command Chain

**Model: command-led (Mission-based) — only Attack's impact segment is automatic; everything else commanded by player/AI** (finalized 2026-09-06).

```
Launch (FireWeapon Missile branch)
├── Lead creation: default Mission = Attack(current designator target) or Standby (player choice)
├── Cruise (Standby/Loiter/Attack maneuver segment): commanded, zero autonomous decisions
└── Player/AI command (Window_MissileControl or AI, group-level, new Mission overwrites old)
    ├── Attack(targetGroupId, optional aimOffsetLocal): rerun / dispatch path by current dist → enter auto impact
    ├── Loiter(ΔL): deploy to co-circular, same-dir, trailing ΔL standby orbit, engines off
    ├── Standby: abort current action, hold orbit
    └── SelfDestruct
Panel info: Mission / status / target / dV remaining / predicted closest approach (solution health visual) / lock-lost events
```

**Key trade-offs**:
- **Single active Mission**, new command overwrites directly, no queue — correctness comes from Mission state machine, not command order.
- **Non-blocking IFF**: player missiles can hit friendlies (friendly fire is gameplay), UI warning suffices; enemy AI missiles use the exact same Mission chain with AI as command source (same `IssueCommand` entry).
- **Unified entry `IssueCommand(group, mission)`**: future constellation networking ("no relay = delayed/failed command") hooks into this single function — interface reserved, unrestricted in v1.
- **Lock-lost / target inactive = missile auto-aborts to Standby + reports**, player/AI decides next move (§8); missile never decides Replan/Torch.
- **`aimOffsetLocal`** (§10): optionally carried by Attack (from designator "precise strike" offset), stored in target local frame, transformed live with target rotation.

---

## 10. Hit and Explosion (Impact-Style Hit Semantics, Finalized 2026-09-06)

**Missile attack = physical crash into target, NOT proximity fuze**: terminal child hits target directly; the instant it contacts target AABB, missile destroys and converts in place into a "warhead projectile", which resolves exact slab hit within 1 physics step (mechanism below). Blast center = exact warhead hit point (offsettable by precise strike, see below).

**Hit criterion (red line)**:
- Sole hit criterion = **hitting a collider** (target/third-party entity AABB, continuous slab check preventing tunneling, identical to projectiles).
- ❌ **Prohibited: any "reach / fall onto target map floor (or any plane/floor) = hit" branch**.
- ✅ **Verified**: existing projectiles (`ProjectileInstance`) have only two outcomes — [CheckSegmentGroupHit](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L416) slab hits collider → resolve; or lifetime expires → "timeout miss" cleanup ([UpdateProjectiles](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L293-L358)). Code contains **zero "floor/plane = hit" path**; projectiles flying to any depth never hit a floor. In-Map [PFProjectile3D](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/PFProjectile3D.cs) is a visual impact bolt spawned **after** hit (y=0 impact / muzzle y clamp are presentation-layer, not hit checks). **This guarantee must carry verbatim into missile implementation, never regressed.**

**Mechanism (finalized 2026-09-06): AABB contact = spawn warhead projectile in place + destroy missile (spawn first, destroy second)**:

```
Missile (group in collision pool) detected by swept box intersecting some collider AABB
└── Bypasses generic ship-ship collision (momentum/bounce/kinetic blast all wrong)
    └── Conversion handoff (order: spawn first → destroy second, user-decided):
        1. Spawn "warhead projectile" ProjectileInstance first: pos/dir/vel **inherited directly from missile** (copied from still-living missile, zero gap)
           └─ damage=missileDamage (heavy) / lifetime / warhead blast params (from Def)
        2. Destroy missile second (remove group/entity, unregister from volley) — immediately after, same physics step
        3. Everything thereafter goes to projectile hit chain: next physics step continuous slab hits exact part → resolve (below)
```

- **Order = spawn warhead projectile first, destroy missile second** (user supplement 2026-09-06): dir/vel/pos copied from still-living entity (including 3D y), leaving zero "missile gone, projectile missing" gap; at spawn instant `sourceGroupId` still points to missile group so self-hit exclusion works immediately, with no dangling refs after destruction.
- **Hit criterion remains strictly the projectile one** (hit collider, continuous slab anti-tunneling) — **no new "plane/floor = hit" branch**, no custom detonation logic.
- Handoff point = **first contact point** of missile swept segment with target AABB (RayAabb entry, not end-of-step): warhead projectile **re-sweeps inward across entry segment** → exact hit point without sinking deep (end-of-step is already inside box, forcing fallback to "start inside box").
- Handoff point sits on AABB face with inward velocity → warhead **guaranteed slab hit within 1 physics step** ("start inside box" guard already handled in [CheckSegmentGroupHit](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L520-L524)).
- If target maneuvers away at contact instant (contact invalidated) → warhead keeps flying and expires on timeout (equivalent miss, zero leak).

**Height semantics (verified 2026-09-06)**: RW vanilla `Projectile.ExactPosition` = `origin.Yto0() + xz progress + Vector3.up·def.Altitude` — both ends flattened, vanilla projectiles **fly horizontally at constant `def.Altitude`, not strictly y=0**; hits occur only on reaching target cell / hitting target mid-flight (hitting empty ground ≠ damage hit). Compared with us:
- 3D projectiles (`ProjectileInstance`, including warheads) keep full 3D position (with y), **zero y=0 concept, zero flattening** — hit geometry independent of height;
- Only y=0 is Map impact visual bolt (`PFProjectile3D`) "blast layer landing / y≥0 clamp" — presentation layer, never feeds back into 3D "floor hit";
- If in-Map visual bolts ever look like they burrow/skim ground, add constant flight height like vanilla (`def.Altitude` or entry height), dropping only at impact — visual polish, not hit logic.

**Hit resolution = projectile hit chain + warhead blast (executed by warhead projectile, reused + amplified)**:
1. **Heavy direct part HP damage**: reuses post-hit `part.ApplyDamage` hook, single-shot damage = dozens of times projectile damage (Def `missileDamage`).
2. **F3 Map impact visual**: target has Map (station/mapped craft) → uses [SpawnPenetrationMote](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L1505-L1577) instant burst / penetrating bolt (impact building damage + Fleck flash).
3. **Extra warhead AoE (much stronger than projectiles)**:
   - 3D side: `ExplosionInstance` + `ApplyExplosionDamage/Impulse` centered at hit point (radius/center damage Def-configurable, "heavy warhead" scale);
   - Map side: target has Map → **Map AoE blast** centered at mapped hit cell. ⚠️ Vanilla `GenExplosion` throws NRE on space Pocket Maps (known note) → custom implementation: iterate cells in radius + building/pawn damage + Fleck visuals (see §14).

**Impact offset for Map targets (same source as designator "precise strike")**:
- Reuses `preciseStrikeCell` flow in [CompMapDesignator](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Buildings/CompMapDesignator.cs): cell → `MapCoordMapper` → target hull local (y=0) → world aim point (rotates/moves with target, existing `GetAimTargetPosition`).
- On launch/reassign write local offset into missile (`aimOffsetLocal`, target local frame); guidance and terminal impact bias accordingly so blast centers on the chosen cell. No offset → default centroid.

**Conversion trigger / interception semantics (implementation notes)**:
- Hook point = generic ship-ship pair loop: if either side is a missile group → take conversion branch, **skip** momentum exchange / bounce / kinetic blast / separation ([CombatManager.CheckShipCollisions](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Combat/CombatManager.cs#L617) adds missile recognition). Applies to **any** collider (including friendlies; friendly fire is gameplay); no `CollisionExplosionSpeedThreshold` lower speed limit (low-speed contact converts too).
- **Exclude same-volley self-collision**: sibling missiles in same volley sit AABB-adjacent → do not convert or self-destruct (checked by volleyId), preventing chain self-destruct.
- **Hit by projectile first** (missile intercepted/accidentally shot): normal projectile hit check — destroying missile detonates warhead AoE in place (same effect as contact; dedicated proximity fuze deferred).
- Conversion itself adds zero extra damage/blast — all damage comes from warhead projectile's post-hit resolution, preventing double counting.

**Non-hit outcomes**:
- Miss (warhead timeout / no collision) → expires inertially (no blast or small blast, Def-configurable).
- Propellant dry → inertial projectile, becomes space debris if dodged (cleanable later).

---

## 11. Serialization

- Follows boarding's proven path: `AutonomousVehicle` (ID + groupId + entityId + targetGroupId + profile state + 3D snapshot), lazily resolved via `SpaceGameComp` on load, self-driven guidance resumes automatically.
- Volley group serialized natively by `SpaceEntityGroup` (`entityIds` + circular orbit params + burn state), no extra persistence needed.

---

## 12. Aligned Decisions (Log)

| # | Decision | Conclusion |
|---|---|---|
| 1 | Fuel model | Directly hooks real propellant chain: lead single `PropulsionData` (`PropellantDef`+`ve`+`massFlow`+kg), group `StartBurn`, `ComputeGroupPhysics` single-source flow consumption (zero core changes); `missileFuel` (WeaponDef) = standard per-missile inject mass (lead full / child `capacity` cap / N-unit cost base); burnout (`BurnExhausted`) = inertial projectile |
| 2 | Guidance model | Satellite cruise (gravity-dominated orbit, ambush/rendezvous/silent) + torch terminal (one-way torch, low-freq steering); tiered throttling 60/12/2 |
| 3 | Unified entity | Missile = Drone (`AutonomousVehicle` + layered profile); v1 only Missile profile, Drone deferred placeholder |
| 4 | Launch model | Inherit mothership pos/vel, no platform constraints; circular orbit is just Loiter sub-state |
| 5 | Launch entry | DirectTorch (near) / Rendezvous (mid-far) / Loiter (pre-ambush) three-way auto select |
| 6 | Volley group | Cruise = 1 group + 1 lead entity (N logical, §5.1 **single equivalent body**); dissociation clones N independent sub-groups (inheriting lead remaining propellant), global collision throughout; `entityIds` multi-entity kept for terminal sub-groups & markers |
| 7 | Lock lost | Solution health check (closest approach vs. extrapolation) + decision tree (Replan/Torch Commit/Return Loiter) + hysteresis debounce |
| 8 | Command chain | Bind on launch + group overwrite (Attack/Loiter/SelfDestruct) + single active command + unified `IssueCommand` entry |
| 9 | IFF | Non-blocking, friendly fire is gameplay, UI warning |
| 10 | Detection | Omniscient in v1 (direct group state read); detection/relay constraints deferred to constellation networking |
| 11 | Performance | Circular orbit O(1) lazy cache + volley merging + throttled guidance + low-freq orbit changes; never breaks physics consistency |
| 12 | Manager | Single AutonomousVehicleManager, layered profile; split Drone only when generic needs arise |
| 13 | FireWeapon forks | Two hard forks in Missile branch (decided 2026-09-06): **no Combat time scale drop**, **no ballistic lead** (lead owned by guidance loop) — see §6 |
| 14 | Hit semantics | **Impact-style + AABB conversion handoff** (finalized 2026-09-06): missile contact → **spawn "warhead projectile" first (inherit dir/vel/pos), then destroy missile**, warhead resolves (continuous slab part hit + resolution); sole hit criterion stays projectile one (**no plane/floor = hit**); resolution = heavy part HP + F3 Map impact + warhead AoE (3D Explosion + custom Map blast, GenExplosion NRE); Map targets support `aimOffsetLocal`; same-volley self-collision excluded — see §10 |
| 15 | Pre-kickoff locks | Summarized in **§0.2 K1–K10**: spawn offset (launcher) + permanent same-volley exclusion, standalone MissileDef, ammo abstract cost, surface-dist convention, never declare miss, target inactive → Standby, **command model (only impact auto, Mission-based)**, Loiter phase deploy, manager groupId reverse lookup, body Part on missile entity |

---

## 13. v1 Non-Goals (Scope Guard)

- ❌ Command queues, multi-leg missions (ambush → transfer → re-ambush)
- ❌ Detection / comms relay constraints (omniscient + reserved `IssueCommand` hook)
- ❌ Full Drone behavior (armed patrol/combat) — framework/profile slot ready, behavior nodes deferred
- ❌ Missiles as constellation members (constellation D8 explicitly excludes deep-space free flyers/missiles)
- ❌ Space ↔ Surface missiles (surface launch deferred)
- ❌ Autonomous missile decisions: auto targeting / auto Replan / auto Loiter window fire — decision maker = player or future AI (§8 / §0.2-K7 / K8)

---

## 14. Acceptance / Todo

**Six acceptance criteria (Missile profile loop) — reconciled 2026-09-09**:
1. **Launch** ✅ Turret salvo → volley creation (clear of mothership, inherits vel, Mission dispatch) verified across multiple rounds
2. **Cruise** ✅ Inertial flight past takeover boundary verified; commanded orbit changes reuse player ManeuverPlanner/RendezvousPlanner
3. **Terminal** ✅ N=1 full chain (09-07) + volley salvo 7/8 (09-08 after 4 rounds, **accepted & closed**, user ruled physics correct); **⚠️ station destruction semantics finalized** (see remaining)
4. **Lock lost** ✅ Target inactive abort (K6) + geometric-loss abort (closest+30km) verified; ⏳ continuous solution health check not yet built
5. **Friendly fire / self-collision** ✅ Clear-of-mothership spawn, same-volley exclusion, cross-volley mutual collision, sibling blast protection (staggered ignition + detach exemption) all verified; **proximity fuze not yet built**
6. **Save/load** ⏳ Serialization fields ready (byGroupId rebuilt), in-game round-trip not yet verified

**Completed work (2026-09-06 ~ 09-09, round-by-round details in §0)**:
- Def layer (MissileDef K2 + WeaponDef narrowing + XML) · FireWeapon Missile branch (K1 muzzle extend / K3 ammo) · Conversion handoff (§10: converts on anything / same-volley exclude / intercept detonation) · Map AoE blast (skips Space floor) · Full AVM core (Attack terminal / tick-order root cause / mandatory Combat mode / aimOffsetLocal) · Volley Approach A (1 group N entities / depth queue / N-source aggregator / pure-move dissociation) · Unified collision path (per-entity ResolveEntityContacts) · Pure guidance core MissileGuidanceCore (Def params, 43/43 pure-test loop) · Guidance fixes (closing time constraint / closest-point lost-track / recapture) · Staggered ignition (arrival gap guaranteed by construction) · Random lock on multi-entity targets · **"Hit = detach, remaining group flies on" semantics** (A detach before blast / B own blast exemption / C immediate AoE detach) · Burned-out inertial lifetime cleanup · Launch front-margin warning · 7 DebugHub scenarios

**Remaining todo (after 2026-09-09 full reconciliation)**:

**Gameplay semantics decisions**:
- [x] ~~Station destruction damage semantics~~ — ✅ **Finalized 2026-09-09**: Maps have no HP bar; warheads entering Map **destroying buildings IS granular damage** (station part stays indestructible; "800 direct damage shows damaged=1/2" is semantics, not bug); "key buildings destroyed → station destroyed" chain deferred as follow-up (added outside §13)
- [x] ~~Warhead Map blast value~~ — ✅ **Finalized 2026-09-09: 5 cells**: new `MissileDef.mapBlastRadiusCells` (separate from 3D AoE 1500m), `SpawnMapWarheadBlast` uses cell radius; overkill eliminated

**Mechanism gaps (logged, unimplemented)**:
- [ ] **Proximity fuze**: hit/intercept requires entity AABB contact (2×2×8m body), dozens-of-meters grazes don't convert (09-08 lead graze); close-range detonation + AoE kill. Recommended priority from 09-07 review
- [ ] **Intercept/self-destruct 3D blasts don't reach Map**: only warhead hit chain calls `SpawnMapWarheadBlast`; intercept/self-destruct/member warhead 3D blasts aren't projected onto Mapped targets
- [ ] **Solution health check** (§8: continuous degradation + hysteresis debounce) — current aborts are two instant events (target inactive / geometric loss)
- [ ] **Autonomous Loiter execution** (K8 v1 = player maneuver deploy + engines-off standby works; autonomous slot orbit / window entry deferred)
- [ ] **`coneDegrees` not consumed**: Mapless main-net align gate uses SpaceGameComp constants (1.5° align / 10° cone) — D15 parameterization (shared missile + rocket base)
- [ ] **Merged-phase rigid formation rotation**: group burn direction changes don't reorient formation (physics accounting right, formation visual odd) — evaluate after live play

**Verification debt (in-game)**:
- [ ] **Save/load round-trip**: mid-flight (incl. dissociated state / stagger slots) save/load state continuity
- [ ] **Long-range guidance (60km) first run** (`SpawnMissileLongRangeTest` built, unrun)
- [ ] **Impact test N=1 (1.5km) regression**: not re-run since guidance rewrite + detach semantics
- [ ] **No dedicated test scenario for precise strike (`aimOffsetLocal`)** (launcher cell click → impact offset verified only in code)

**QoL / follow-up (non-blocking)**:
- [ ] **Key-building station destruction chain** (logged 2026-09-09): design for certain buildings destroyed → station destroyed — deferred
- [ ] Control panel completion: Loiter button, per-missile details (offset/stagger slot/locked entity/volleyId), command failure feedback
- [ ] Formation visual markers (optional, not required for v1)
- [ ] §13 v1 non-goals unchanged (Drone behavior / autonomous decisions / detection link / command queues etc.)

**Process**:
- [ ] **git milestone commit**: 70+ dirty files (full missile chain + 43/43 pure tests + DLL + docs) — first complete closed loop of missile system

---

## Appendix: Real API Basis (Post-2026-09-06 Reconciliation)

- `SpaceEntityGroup.entityIds` (`HashSet<int>`) + `AddEntity/RemoveEntity/GetEntityIds`, `GetGroupRadius/GetGroupMass` — native multi-entity volley support
- `SpaceEntityGroup.StartBurn(dV)` / `EndBurn()` / `burnUseRcs` / `EnterCircularOrbit` / `ExitCircularOrbit`
- `SpaceEntity`: `HasMap` / `IsCollidable` / `RemainingDeltaV` (`ve·ln(wet/dry)` display) / `MaxDeltaV` / `PropulsionData` (`IPropulsionSource`, `PropellantDef`+`ve`+`massFlow`+`mass`/`capacity` kg) / `GetWorldAabb`
- ~~`ConsumeGroupDeltaV` — ready~~ ❌ **Does not exist**. Actual = group `StartBurn` + [ComputeGroupPhysics](file:///d:/PioneerFrameworkLite/Source/PioneerFramework/Base/Game/SpaceGameComp.cs#L709-L813) `HasActiveBurn` branch consuming via ActiveSlices flow rate, `BurnExhausted` on empty; plus one-shot `ConsumeDeltaVOneShot` (SpaceGameComp). Under §5.1 single equivalent body cruise has 1 propulsion source → **reused directly, zero changes**
- `ApplyExplosionDamage` — ready (CombatManager private, hit blast chain)
- `RendezvousPlanner` / `Gooding` (Lambert) / `ManeuverPlanner` / `OrbitTransferPlanner` / `NBodyIntegrator`
- Proven Mapless entity creation patterns: `BoardingManager.CreateTransitVehicle` (private same-file factory) and `RocketLaunchController` (8/31, `EndBurn→StartBurn` ramp model) — missile creator mirrors same shape; ⚠️ rocket currently uses `burnUseRcs=true` full-vector, **post-D15 upgrade launch controller needs axial semantics** (missile burn chain follows D15 main-drive, do not copy rocket's current full-vector path)
- `CombatManager.FireWeapon(groupId, weapon, targetPos, spawnPos, targetVelocity)` — currently only Projectile/Ray branches; Missile branch **must NOT call `SetCombatModeImmediate` or `ComputeLeadAimPoint`** (§6)
- `WeaponDef`: `weaponType` (Projectile/Ray/Missile/Drone), `missileCount` / `missileSpeed` / `terminalSpeed` / `missileFuel` (redefined as injected propellant kg per missile) / `engageDistance` / `droneWeaponDef`