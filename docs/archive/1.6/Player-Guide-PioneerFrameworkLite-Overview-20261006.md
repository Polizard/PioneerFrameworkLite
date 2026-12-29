> [English Translation](#english-translation)

# 先驱框架Lite · 项目介绍与实现总览

> 玩家向文档 · 2026-10-06 · 适用 RimWorld 1.6
> 开发向的施工细节与现场状态见 `Source/PioneerFramework/DesignNotes/Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md`。

---

## 一、这是什么

先驱框架Lite 是 RimWorld 1.6 太空框架 Mod 。它不添加自己的剧情或完整玩法流程，而是提供一整套机制：飞船怎么造、怎么发射上天、怎么在轨道上改变轨道、怎么追上另一艘船、怎么降落、怎么打，以及怎么发现敌人和被敌人发现。内容类 Mod 可以基于它搭建具体玩法。

它和多数太空 Mod 的区别，来自一组贯穿始终的设计主张——下一节逐条说明这些主张，以及它们在游戏里意味着什么。

范围与依赖：

- 范围是地月系：太阳、地球、月球三个天体。Lite 版不含跨行星航行，完整版另有规划。
- **Lite 的裁剪原则**：用形态简化换算法简化——飞船在太空中按"一艘船"整体参与物理与交战，内部由真实地图承载；活动范围定在地月系。裁掉的是"造大船"与"跨行星"，不是玩法本身（空间站对射被明确列为必须保留的核心玩法）。
- 需要 RimWorld 1.6 与 Harmony（唯一声明的依赖）。
- 使用独立存档前缀，请勿与完整版 PioneerFramework 混用。

---

## 二、设计精髓

以下九条主张贯穿整个框架。它们是设计时反复使用的判断标准，也直接决定了玩家在游戏里能做什么、不能做什么。

**1. 把太空层补进 RimWorld，而不是另做一个太空游戏。**
目标是让"殖民地建造 → 造火箭 → 发射入轨 → 轨道机动 → 太空交火 → 返回地表"连成一条完整的循环，而不是在殖民地旁边挂一排互不相干的窗口。最直接的体现是战斗没有"战场"这一层：没有进入战斗、离开战斗的切换，也没有单独的战斗地图——和原版里袭击意味着"敌人走过来了"一样，太空交战是世界连续模拟的一部分。

**2. 轨道和飞行是真的在算。**
天体位置由引力积分逐步算出，飞船轨道由速度与引力决定。发射不是传送：发射台的地面坐标会按行星自转换算成惯性空间中的位置与速度，火箭按俯仰程序爬升、完成圆轨化，燃料按实际消耗扣除；推力或燃料不满足条件时直接拒绝发射。

**3. 命中靠几何，不掷骰子。**
炮弹是否命中，取决于弹道与船体是否相交，没有命中概率表。导弹命中也只有一条判据——几何接触，不存在"飞到目标附近就算命中"的兜底。同一批齐射的导弹靠安全间距与错峰到达保证互不杀伤，其余一切（包括友军）照撞：误伤是玩法的一部分，站位和阵型有意义。

**4. 你看到的是你探测到的，不是真的。**
画面上的敌方目标，是己方传感器探测到并记住的结果。目标离开后不会立刻消失，而是变成"影子"（停在最后已知位置、不确定度随时间增长），直到超出记忆窗口转为失联。探测有对称的代价：主动雷达开机看得远，但自身信号暴涨、更容易被找到；被动侦听不暴露，但探测距离更近。"静默"因此是一个每场都能重新做的决定，而不是船的一种固定属性。

**5. 只加选择，不加参数。**
功能取舍有一条固定判据：它有没有给交战双方各增加一个可以反悔的选择？只增加参数、不增加决策的功能不做。这条判据砍掉了通信干扰完整版、双波段雷达、自动识别等级、波形细节等一串常规电子战功能。代价是信息层的很多内容只能靠界面表达——所以画面上有影子、假接触、波束锥和受扰读数。

**6. 玩家的选择优先于自动化。**
武器出厂不自动交战：给目标定位机和导弹指定目标是唯一入口，看不见的目标指定不了。导弹在目标甩锁时只会中止回待命并上报，不会自作主张换目标。手动操舵一经输入就接管飞船：机动队列会被清空（手动接管），接管之后，船一定按操作走。

**7. 飞船是一个能走进去的地方。**
飞船和空间站都有真实的内部地图，与轨道上的编队一一对应：可以进入、退出，也可以把地图封存成独立存档、需要时再取出；在 3D 视图里，船体结构按结构梁、舱室、装甲三档挤出为立体形状。更完整的设想是"地图即飞船"——地面上的建筑群、搬运途中的飞船、轨道上的编队是同一艘船的三种形态，起飞、降落、对接、分离共用同一条搬运流程。设计已完成，实现尚未开始（见"待完善"）。

**8. 框架只管机制，数值归内容。**
这个框架刻意不做正式配平：燃料换算、建筑配方、经济数值都留给基于它的内容 Mod，框架只定义数据通道并留出配置口。这也是当前版本里电子战建筑和武器没有研究门槛的原因——门槛属于内容层的决定。

**9. 界面是仪表盘，不是霓虹灯。**
界面视觉按"工业工程仪器"的方向设计：深色底、程序化绘制的装饰、严格的栅格对齐，明确拒绝霓虹科幻风格；3D 视图按需打开，关闭时不再占用渲染开销。

---

## 三、已经实现的系统

### 1. 地月系与轨道物理

- 天体表只有三个：太阳、地球、月球。地球是坐标原点，月球被潮汐锁定（始终同一面朝向地球）。
- 引力是连续计算的 N 体模型，不是"围绕单个天体的理想圆轨道"近似。因此近月轨道、地月转移、以及第三天体带来的摄动都能算出来。
- 日历、日照、天体自转和物理计算使用同一条时间轴；进入交战等特殊状态时会自动切换时间档位。
- 轨道线、机动节点、飞行器位置直接画在世界地图上，点选即可查看和操作。

### 2. 航天器结构与部件

飞船与空间站由可在殖民地建造的部件组成，整艘船在世界地图上表现为一个"编队"图标，参与物理、交战和感知。现已可建造：

- **推进器六类**：化学、核热、离子、横向、垂直、矢量 RCS。推力和工质各不相同：化学推力大但费燃料，离子推力小而省燃料适合精调，RCS 是小推力全向推进器，用于交会微调和不转向的平移。
- **储罐三类**：液氢、化学推进剂、氙，配有加注和排空操作。
- **操舵台**：船上装了完好的操舵台，才允许手动操舵；姿态对准提供顺行、逆行、法向、径向等预设方向。
- **部件完好度影响性能**：飞船的推力、探测灵敏度、干扰强度等统计数据由部件汇总而来，部件受损则相应能力下降，被摧毁则该项归零。

### 3. 地面总装与发射入轨

- 建造「小型总装发射台」后，打开**航天器管理**窗口，共六个页签：总览、设计、施工、舱内、发射、轨迹。
- 在设计页建立火箭设计（可回收与不可回收两类），在施工页生成框架，由殖民者施工建造。
- 用**脐带塔**让殖民者登船；舱门负责舱内与地面的往返。
- 发射前进行硬性检查：推进器与工质是否齐备、是否有完好的控制台、舱室条件是否满足；不满足会逐条列出原因。
- 点火后按向导爬升并完成圆轨化，燃料按实际消耗扣除。可回收第一级落地后，可以指派殖民者把它重建为新的火箭。

### 4. 轨道机动与交会

- **机动规划**：提供 12 种轨道操作（圆化、抬高或降低近地点/远地点、改变倾角、改变升交点、改变半长轴、静止轨道等），可以预览结果再确认。
- **机动队列**：确认的机动进入队列排队执行，显示 Δv 进度与工质消耗，可以逐节点取消，也可以紧急终止当前机动。
- **转移到圆轨**：用霍曼转移加平面变化的解析解法，一步算出从当前轨道到目标圆轨的转移方案。
- **交会**：接近另一个编队的完整流程。远距离用阶梯引导分段接近，末端改用"位置与速度联合收敛"的收口律，让距离和相对速度同时归零。游戏内实测收尾到 2.0 km / 4.9 m/s（成功判据为 2 km，未放宽）。
- **近距离接近**：对 1000 km 内的编队可以启动持续接近引导。

### 5. 主动降落

- 流程：选择天体 → 在星图上点选落点 → 查看报价（地表距离、需要付出的 Δv、工质消耗）→ 支付 Δv 完成降落。
- Δv 不够会直接拒绝，不会进入"降了一半"的状态。
- 月球地表是动态生成的，有水冰带、玄武岩平原、月壤带三类地貌。

### 6. 导弹系统

- **导弹发射器**配有导弹控制面板：逐枚导弹可以命令攻击、待命或自毁；齐射数量可在 1–8 枚之间设置，并有最小间距校验。
- 齐射的导弹以弹群形式飞行，到达一定距离后解离，各自进入终末制导；同一弹群的导弹不会互相杀伤。
- 导弹与认知层联动：看不见的目标无法发射；飞行途中目标接触丢失，导弹会追丢返回待命；对"影子"（最后已知位置）可以发射，命中与否取决于目标实际偏离了多少。

### 7. 空间站对射与 3D 战斗

- **炮塔**分动能和激光两类，需要搭配**目标定位机**使用。定位机是集中索敌的核心：把炮塔绑定到定位机上，由它统一分配目标、统一齐射与冷却，支持手动和自动开火，也支持指定精确炮击点。
- 命中判定是几何计算：弹道与船体做相交测试，考虑船体姿态和每步位置，不做命中率掷骰。炮弹可以打中具体建筑甚至人员，也有爆炸范围伤害和遮挡关系。
- 开火前同样经过认知层：只有看得见的目标才会出现在列表里，也才打得出去。

### 8. 视野与电子战

这一块分三层：谁看得见谁（能力面）、我知道什么（认知层）、以及对抗手段。

**能力面**

- **传感器阵列**：被动侦听设备。灵敏度 5000 km，被探测目标的记忆窗口 30 秒，效能随损坏下降。
- **主动雷达**：开机后看得更远，代价是自身信号大幅升高、更容易被发现。波束有扫掠、跟踪、手动三种指向模式；扫掠相位是时间的确定函数，可以被预测和推算。
- **干扰机**：压制式干扰设备。开机后抬高敌方传感器的探测阈值，作用强度随距离平方衰减——这意味着**烧穿**（接近到一定程度后目标重新可见）是自然结果，而不是特殊规则。干扰机开机时自身信号暴涨，会成为反辐射武器的靶子。

**认知层**

- 每个阵营维护独立态势，接触分三种状态：**实况**（正常跟踪）、**影子**（停止刷新，停在最后已知位置，不确定度随时间增长）、**失联**（超出记忆窗口）。画面上三种状态有不同呈现。
- **假目标（诱饵）**：模拟真实目标特征的欺骗手段，只对开机的主动探测器有效。抗欺骗能力足够的一方可以识破，识破后的标记是单调的——被识破就不会再变回未识破。
- **同阵营共享**：友军之间的接触信息直接共享，不需要中继设备，也不会因此暴露位置。
- **开火暴露**：开火的编队会在一段时间内暴露自己的位置（导弹不计入）。
- 验证口径：以上功能有一键全测覆盖，42 条判据未过 0；另有 4 条需要手动登记的校验项（存档往返、揭示窗口到期），尚未自动化。

### 9. 跳帮

- 用穿梭机的「布置跳帮」功能：选择 EVA 单兵或整艘穿梭机，选择目标空间站，在目标站的地图上逐个点选落点，然后出发。
- 跳帮单位在飞行途中可能被拦截击落，穿梭机被毁则乘员全部损失；抵达后进入目标站地图进行战斗。

### 10. Map 飞船（地图即飞船）

- 空间站和飞船的"内部"是真实的地图，与世界地图上的编队一一对应。可以进入和退出空间站，也可以把地图**封存**成独立存档文件、需要时再**取出**，封存和取出都是分批处理并显示进度。
- **地图浮雕**：在 3D 视图中，船体结构会按三档挤出为立体形状——结构梁（只有地板墙体、不成房间）、舱室（构成房间）、装甲（房间带屋顶），三档颜色不同、上下对称。墙体和地板增删后浮雕实时更新。
- 天地往返通过脐带塔和舱门完成。

### 11. PFView 3D 视图

- 游戏底部有独立的 **PF_View** 页签，打开为全屏 3D 视图，可以环绕、缩放和平移，切换星系和编队。
- 界面分五个区域：顶部工具条；左侧文字栏（编队列表、接触列表、选中编队的读数）；右侧雷达（以选中编队为中心显示周围接触，只显示不操作）；底部中间是类似 KSP 的姿态球，同时显示速度方向和记号图例；底部状态行。
- 在视图里可以直接操作：设为目标、逐个武器开火、全部开火、进入舱室、手动操舵。
- 世界地图上可以看到影子接触、假接触、雷达波束锥和受扰读数，与 PFView 相互对照。
- 渲染方面，三渲二（卡通描边）材质已按 Windows / Linux / macOS 三个平台打包，游戏启动时自动加载，加载失败时回退到默认材质。

### 12. 星座组网（机制层）

- 星座到成员编组的组织结构、以地表据点为原点的坐标系、编组销毁后的清理等机制已经实现，供部署载荷类内容使用。
- 这一块目前是接口层，玩家侧还没有操作入口（见"待完善"）。

### 13. 质量与测试

- 所有系统都以"判据"验收：可以离线跑的逻辑测试 220 余条、需要游戏环境的集成测试 123 余条、从 MechJeb 逐字移植的数值库回归 6248 条。
- 轨道机动的数值核心移植自 KSP 生态中成熟的 MechJeb（逐字移植并全量回归验证）。
- 构建流程有 11 步检查：包括两次构建结果逐字节一致、已提交的交付文件与构建产物一致、配置与资源白名单校验。

---

## 四、上手路径

1. 建造**小型总装发射台**，打开**航天器管理**窗口，在"设计"页建立火箭设计，在"施工"页生成并建造。
2. 用**脐带塔**让殖民者登船，在"发射"页通过条件检查后点火入轨。
3. 在世界地图上点选自己的编队，右侧面板提供：机动规划、转移到圆轨、机动队列、近距离接近、交会（选目标）、降落（选落点）。
4. 打开底部 **PF_View** 页签，查看 3D 态势和船体姿态。
5. 在空间站内建造炮塔、目标定位机、导弹发射器、传感器阵列、主动雷达、干扰机，形成作战与感知能力。
6. 尚未安装正式开关的系统（电子战开机、波束模式选择、星座自检、各类验收场景）目前集中在**「PFL 测试」调试页签**，需要开启 RimWorld 开发者模式才能看到。

---

## 五、待完善

> 以下是当前版本已知的未完成项与欠账，按性质分组。列出它们是范围说明，不是缺陷清单——多数机制已经实现并经过验收，缺的是操作入口、画面表现或后续收尾。

### A. 交互入口

这些功能已经做进系统，但还没有正式的按钮或界面，目前只能从开发者模式的调试页签操作：

- **雷达与干扰机的开机**、**波束三种模式的选择**。
- 三个电子战建筑（传感器阵列、主动雷达、干扰机）的**建造入口可达性尚未在游戏里确认**——建筑数据已备好，但是否出现在建造菜单中还没有实测。
- 目标列表还没有区分"实况"和"影子"两种状态。
- **星座组网**没有玩家入口，只有机制层和自检场景。
- **诱饵的投放方式**（由谁投放、携带数量、成本）以及命中后的消耗，暂缓实现。

### B. 尚未动工的机制

- **Map 飞船的对接、降落、起飞、分离**四条链路：设计稿已完成，尚未排入施工。
- **机制层仍为零**：研究树、维修打捞、生命维持、经济、威胁生成（随机事件）均未开始。
- 口袋地图尺寸固定为 50×50，超过这个尺寸的船体起飞会丢件；含地图的编队被摧毁后会残留无人认领的地图。

### C. 已知欠账（正确性 / 性能）

- **交会**：单圈交会尚未达成，当前需要 5.41 个轨道周期；小 Δv 工况存在 2.39 倍偏差；同轨目标"只肯抬轨"；倾角差工况没有游戏内验证。
- **性能**：主线程偶发停顿尚未定位（头号嫌疑是日志同步写盘）；世界地图的轨道绘制是常态帧率尖峰来源；极端密度战斗场景（数量刻意夸张）下碰撞检测占满物理步。
- **跳帮**有 5 项待验证：飞行中存档与读档、被击毁全灭、撤离升空复用、高速撞击应爆炸。
- **发射链**尾项待游戏内验证。

### D. 视觉

- 视觉改造（左文字栏、姿态球、雷达、世界层的影子/假接触/波束锥、受扰读数）已经落地，**游戏内验收尚未完成**。
- 三渲二描边的资源包已就绪，游戏内加载是否成功待确认；屏幕空间描边模块未接线（独立立项，本阶段不接）。
- **特殊飞船建筑**（引擎、电子战建筑、炮台等）还没有专门的外观，目前一律按方块形状挤出。

### E. 发布工程

- **仅支持中文**，没有本地化文件；没有 LoadFolders。
- 飞船内部地图实际引用了**《奥德赛》DLC** 的生物群系资源，但依赖没有声明；无 DLC 环境未做验证。
- 没有研究或配方门槛：电子战建筑和武器目前直接可造（是否要加门槛待定）。

---

## 六、范围说明（当前明确不包含）

- 跨行星航行与火星天体（完整版另有规划）。
- 通信电子战的完整版、双波段、ELINT。
- 旧的交会引导律（已作废，不再提供，也不作为兜底）。
- 屏幕空间描边模块（独立立项，本阶段不接）。

---

*相关文档：现场入口 `Source/PioneerFramework/DesignNotes/Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md`；施工清单 `Visuals-and-Player-Interaction-Status-20261012.md`；视觉方案 `PFView-and-Visuals-Remediation-Plan-20261002.md`。*
*"设计精髓"一节的依据：`Source/PioneerFramework/DesignNotes/` 下的各系统设计稿（视野与电子战、导弹、炮塔与定位机、操舵与推进、火箭发射、星座、跳帮、飞船形态、界面视觉）及「完整版归档」目录，逐条出处可按主题在该目录中查找。*

---

## English Translation

# PioneerFrameworkLite · Project Overview and Implementation Summary

> Player-facing documentation · 2026-10-06 · For RimWorld 1.6
> For developer-facing implementation details and current status, see `Source/PioneerFramework/DesignNotes/Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md`.

---

## 1. What This Is

PioneerFrameworkLite is a space framework mod for RimWorld 1.6. It does not add its own storyline or complete gameplay loop; instead, it provides a complete set of mechanics: how ships are built, launched into orbit, maneuvered onto new orbits, rendezvoused with other ships, landed, fought in combat, and how enemies are detected or detect you. Content mods can build concrete gameplay on top of it.

What distinguishes it from most space mods comes from a set of design principles that run throughout the project—the next section explains each principle and what it means in-game.

Scope and dependencies:

- The scope is the Earth–Moon system: three celestial bodies (Sun, Earth, Moon). The Lite edition does not include interplanetary travel; that is planned separately for the full edition.
- **Lite scoping principle**: trade shape complexity for algorithmic simplicity—ships participate in physics and combat in space as a single whole "ship" entity, backed internally by a real map; the operating range is fixed to the Earth–Moon system. What was cut is "building giant ships" and "interplanetary travel," not the gameplay itself (station-to-station broadside combat is explicitly kept as core gameplay).
- Requires RimWorld 1.6 and Harmony (the sole declared dependency).
- Uses an independent save prefix; do not mix it with the full PioneerFramework edition.

---

## 2. Core Design Principles

The following nine principles run throughout the framework. They serve as recurring decision criteria during design and directly determine what players can and cannot do in-game.

**1. Add a space layer into RimWorld instead of making a separate space game.**
The goal is to connect "colony building → building rockets → launching to orbit → orbital maneuvering → space combat → returning to the surface" into a single continuous loop, rather than hanging a row of disconnected windows next to the colony. The most direct manifestation is that combat has no separate "battlefield" layer: there is no entering/leaving combat transition and no dedicated combat map—just as a raid in vanilla means "enemies walked over," space combat is part of the world's continuous simulation.

**2. Orbits and flight are genuinely simulated.**
Celestial body positions are computed step by step via gravitational integration, and ship orbits are determined by velocity and gravity. Launching is not teleportation: the launch pad's ground coordinates are converted into inertial position and velocity using planetary rotation, the rocket climbs along a pitch program and circularizes, and propellant is consumed according to actual usage; if thrust or fuel requirements are not met, launch is rejected outright.

**3. Hits come from geometry, not dice rolls.**
Whether a projectile hits depends on whether its trajectory intersects the ship hull—there is no hit-chance table. Missile hits also have only one criterion: geometric contact, with no fallback like "close enough counts as a hit." Missiles in the same salvo avoid killing each other through safe spacing and staggered arrival; everything else (including friendlies) collides as usual: friendly fire is part of gameplay, making positioning and formation meaningful.

**4. What you see is what you detected, not ground truth.**
Enemy targets on screen are what your sensors have detected and remembered. After a target leaves view it does not vanish instantly; it becomes a "ghost" (frozen at its last known position with uncertainty growing over time) until it exceeds the memory window and becomes lost. Detection has a symmetric cost: turning on active radar lets you see farther, but spikes your own signature and makes you easier to find; passive listening does not expose you, but has shorter range. "Running silent" is therefore a decision you can make anew in every engagement, not a fixed property of a ship.

**5. Add choices, not parameters.**
Feature scoping follows one fixed criterion: does it give each combatant an additional reversible choice? Features that only add parameters without adding decisions are cut. This criterion removed the full communications-jamming suite, dual-band radar, automatic identification tiers, waveform details, and a string of other conventional EW features. The trade-off is that much of the information layer must be expressed through the UI—hence ghosts, false contacts, beam cones, and jammed readouts on screen.

**6. Player choice takes precedence over automation.**
Weapons do not auto-engage out of the box: assigning targets to the target designator and missiles is the sole entry point, and you cannot assign a target you cannot see. If a missile loses lock, it only aborts back to standby and reports—it never picks a new target on its own. Manual steering input immediately takes over the ship: the maneuver queue is cleared (manual override), and after takeover the ship strictly follows player input.

**7. A ship is a place you can walk into.**
Ships and stations have real interior maps corresponding one-to-one with orbital groups: you can enter and exit them, and seal a map into an independent save file to unpack later when needed. In the 3D view, hull structure is extruded into 3D shapes across three tiers: structural beams, compartments, and armor. The fuller vision is "map-as-ship"—buildings on the ground, a ship in transit, and a group in orbit are three states of the same vessel, sharing a single transfer pipeline for launch, landing, docking, and undocking. Design is complete; implementation has not started yet (see "Pending Improvements").

**8. The framework handles mechanics; content owns the numbers.**
The framework deliberately avoids formal balance tuning: fuel conversion ratios, building recipes, and economic numbers are left to content mods built on top of it, while the framework only defines data channels and configuration hooks. This is also why EW buildings and weapons currently have no research prerequisites—gating belongs to the content layer.

**9. The UI is an instrument panel, not neon.**
Visual design follows an "industrial engineering instrument" direction: dark backgrounds, procedurally drawn details, and strict grid alignment, explicitly rejecting neon sci-fi styling. The 3D view opens on demand and incurs no rendering cost when closed.

---

## 3. Implemented Systems

### 1. Earth–Moon System and Orbital Physics

- The celestial body table contains only three bodies: Sun, Earth, and Moon. Earth is the coordinate origin, and the Moon is tidally locked (always showing the same face to Earth).
- Gravity is a continuously computed N-body model, not an "ideal circular orbit around a single body" approximation. As a result, low lunar orbits, translunar transfers, and third-body perturbations all emerge naturally.
- Calendar, lighting, planetary rotation, and physics share the same timeline; entering combat or other special states automatically switches the time scale.
- Orbital lines, maneuver nodes, and vessel positions are drawn directly on the world map, where they can be clicked to inspect and operate.

### 2. Spacecraft Structure and Components

Ships and stations are built from components constructed in the colony; the whole ship appears on the world map as a single "group" icon participating in physics, combat, and sensing. Currently buildable:

- **Six thruster types**: chemical, nuclear thermal, ion, lateral, vertical, and vector RCS. Each differs in thrust and propellant: chemical offers high thrust at high fuel cost, ion offers low thrust with high efficiency for fine adjustments, and RCS provides low-thrust omnidirectional thrusters for rendezvous trimming and translation without turning.
- **Three tank types**: liquid hydrogen, chemical propellant, and xenon, with fill and drain actions.
- **Helm console**: manual steering is only allowed when an intact helm console is installed; attitude hold provides presets such as prograde, retrograde, normal, and radial.
- **Component health affects performance**: stats such as thrust, sensor sensitivity, and jamming strength are aggregated from components—damaged components degrade capability, and destroyed ones contribute zero.

### 3. Ground Assembly and Launch to Orbit

- After building a "Small Assembly Launch Pad," open the **Spacecraft Management** window with six tabs: Overview, Design, Construction, Interior, Launch, and Trajectory.
- Create rocket designs in the Design tab (reusable and expendable types), spawn frames in the Construction tab, and have colonists construct them.
- Use the **Umbilical Tower** to board colonists; hatches handle round-trips between interior and ground.
- Pre-launch performs hard checks: whether thrusters and propellants are ready, whether an intact console exists, and whether cabin conditions are met; any unmet item is listed individually.
- After ignition, the rocket climbs under guidance and circularizes, deducting propellant as actually consumed. After a reusable first stage lands, colonists can be assigned to rebuild it into a new rocket.

### 4. Orbital Maneuvers and Rendezvous

- **Maneuver Planner**: offers 12 orbital operations (circularize, raise/lower periapsis or apoapsis, change inclination, change ascending node, change semi-major axis, geostationary orbit, etc.), with preview before confirmation.
- **Maneuver Queue**: confirmed maneuvers enter the queue for sequential execution, showing Δv progress and propellant consumption, with per-node cancellation and emergency abort of the current burn.
- **Transfer to Circular Orbit**: uses an analytic Hohmann transfer plus plane change solver to compute a transfer plan from the current orbit to a target circular orbit in one step.
- **Rendezvous**: a full pipeline for approaching another group. Long range uses stepped guidance in segments, while terminal phase switches to a "joint position-and-velocity convergence" closing law that drives both range and relative velocity toward zero. In-game tests have closed down to 2.0 km / 4.9 m/s (success criterion is 2 km, not relaxed).
- **Close Approach**: continuous approach guidance can be initiated for groups within 1000 km.

### 5. Powered Landing

- Flow: select a celestial body → click a landing site on the map → review the quote (surface distance, required Δv, propellant cost) → pay Δv to complete the landing.
- Insufficient Δv rejects the request outright—you never end up in a "half-landed" state.
- The lunar surface is dynamically generated with three terrain types: water-ice belts, basalt plains, and regolith belts.

### 6. Missile System

- **Missile Launchers** provide a missile control panel: individual missiles can be ordered to attack, stand by, or self-destruct; salvo size can be set from 1 to 8 with minimum spacing validation.
- Salvo missiles fly as a merged group and dissociate upon reaching a threshold distance to enter terminal guidance individually; missiles from the same salvo do not kill each other.
- Missiles integrate with the awareness layer: unseen targets cannot be fired upon; if contact is lost mid-flight, missiles lose track and return to standby; you can fire at a "ghost" (last known position), and whether it hits depends on how far the target actually drifted.

### 7. Station-to-Station Combat and 3D Battles

- **Turrets** come in kinetic and laser types and require a **Target Designator**. The designator is the hub for centralized fire control: bind turrets to it so it centrally assigns targets, coordinates salvos and cooldowns, supports manual and auto-fire, and allows aiming at specific impact points.
- Hit detection is geometric: trajectories are intersected against ship hulls, accounting for hull attitude and per-step positions, with no hit-chance rolls. Shells can strike specific buildings or even pawns, with explosive AoE damage and occlusion.
- Firing also passes through the awareness layer: only visible targets appear in the list and can be engaged.

### 8. Vision and Electronic Warfare

This area has three layers: who can see whom (capability layer), what I know (awareness layer), and countermeasures.

**Capability Layer**

- **Sensor Array**: passive listening device. Sensitivity 5000 km, memory window 30 seconds for detected targets, performance degrades with damage.
- **Active Radar**: sees farther when powered on, at the cost of a huge spike in own signature making you easier to spot. The beam has three pointing modes: sweep, track, and manual; sweep phase is a deterministic function of time and can be predicted and computed.
- **Jammer**: barrage jamming device. When powered on, it raises enemy sensor detection thresholds, with effect falling off with distance squared—meaning **burn-through** (targets becoming visible again once close enough) is a natural outcome rather than a special rule. An active jammer spikes own signature and becomes a beacon for anti-radiation weapons.

**Awareness Layer**

- Each faction maintains independent situational awareness with three contact states: **Live** (actively tracked), **Ghost** (updates stopped, held at last known position with uncertainty growing over time), and **Lost** (beyond memory window). The UI renders each state differently.
- **False Targets (Decoys)**: deception that mimics real target signatures, effective only against powered-on active sensors. A side with sufficient counter-deception can see through them; once seen through, the mark is monotonic—it never reverts to unseen.
- **Same-Faction Sharing**: contact information among allies is shared directly without relay equipment and without exposing positions.
- **Firing Exposure**: a group that fires exposes its position for a period (missiles excluded).
- Verification status: the above features are covered by one-click full tests with 42 criteria and 0 failures; 4 additional checks (save/load round-trip, reveal-window expiration) require manual verification and are not yet automated.

### 9. Boarding

- Use the shuttle's "Deploy Boarding" feature: choose EVA individuals or the entire shuttle, pick a target station, click drop points on the target station's map one by one, and launch.
- Boarding units may be intercepted and shot down in transit; if a shuttle is destroyed, all occupants are lost. Upon arrival, units enter the target station's map to fight.

### 10. Map-as-Ship

- Station and ship "interiors" are real maps corresponding one-to-one with groups on the world map. You can enter and exit stations, or **seal** a map into a standalone save file and **unpack** it when needed; both sealing and unpacking run in batches with progress display.
- **Map Relief**: in the 3D view, hull structure is extruded into 3D shapes across three tiers—structural beams (floors/walls only, not enclosed rooms), compartments (enclosed rooms), and armor (rooms with roofs)—with distinct colors per tier and vertical symmetry. Adding or removing walls and floors updates the relief in real time.
- Ground-to-orbit transit runs through the Umbilical Tower and hatches.

### 11. PFView 3D View

- The bottom bar provides a dedicated **PF_View** tab that opens a full-screen 3D view with orbit, zoom, and pan controls, plus system and group switching.
- The layout has five regions: top toolbar; left text column (group list, contact list, selected group readouts); right radar (shows nearby contacts centered on the selected group, display-only); bottom-center KSP-style navball showing velocity vectors and marker legend; and bottom status line.
- Direct actions available inside the view: set target, fire individual weapons, fire all, enter interior, and manual steering.
- On the world map you can see ghost contacts, false contacts, radar beam cones, and jammed readouts cross-referenced with PFView.
- For rendering, cel-shaded (toon outline) materials are bundled for Windows / Linux / macOS, loaded automatically at startup, and fall back to default materials on failure.

### 12. Constellation Networking (Mechanics Layer)

- Organizational structure from constellation to member groups, coordinate frames anchored at ground sites, and cleanup after group destruction are implemented for payload deployment content.
- This is currently an interface layer with no player-facing entry point yet (see "Pending Improvements").

### 13. Quality and Testing

- Every system is accepted against concrete criteria: 220+ offline logic tests, 123+ in-game integration tests, and 6,248 regression tests ported verbatim from MechJeb.
- The orbital maneuver numerical core is ported from MechJeb in the KSP ecosystem (verbatim port with full regression verification).
- The build pipeline runs 11 checks: including byte-for-byte deterministic dual builds, matching committed deliverables against build outputs, and config/asset whitelist validation.

---

## 4. Getting Started

1. Build a **Small Assembly Launch Pad**, open the **Spacecraft Management** window, create a rocket design in the "Design" tab, then spawn and build it in the "Construction" tab.
2. Use the **Umbilical Tower** to board colonists, pass pre-launch checks in the "Launch" tab, and ignite to orbit.
3. Click your group on the world map; the right-hand panel offers: Maneuver Planner, Transfer to Circular Orbit, Maneuver Queue, Close Approach, Rendezvous (pick target), and Landing (pick site).
4. Open the bottom **PF_View** tab to inspect 3D situational awareness and ship attitude.
5. Inside a station, build turrets, target designators, missile launchers, sensor arrays, active radars, and jammers to establish combat and sensing capability.
6. Systems without formal switches yet (EW power toggles, beam mode selection, constellation self-check, and various acceptance scenarios) are currently collected in the **"PFL Test" debug tab**, visible only with RimWorld developer mode enabled.

---

## 5. Pending Improvements

> Below are known unfinished items and debts in the current version, grouped by nature. This is a scope statement, not a defect list—most mechanics are already implemented and accepted, lacking only player entry points, visuals, or final polish.

### A. Interaction Entry Points

These features are already built into the system but lack formal buttons or UI, currently accessible only from the developer-mode debug tab:

- **Power toggles for radar and jammer**, and **selection among the three beam modes**.
- **Build-menu reachability** for the three EW buildings (sensor array, active radar, jammer) has not yet been confirmed in-game—building defs exist, but whether they appear in the build menu is untested.
- Target lists do not yet distinguish between "Live" and "Ghost" contact states.
- **Constellation networking** has no player entry point, only the mechanics layer and self-check scenario.
- **Decoy deployment** (who deploys them, carry capacity, cost) and post-hit consumption are deferred.

### B. Unstarted Mechanics

- The four **Map-as-Ship pipelines (docking, landing, launch, undocking)**: design docs are done, not yet scheduled for implementation.
- **Mechanics layers still at zero**: tech tree, repair/salvage, life support, economy, and threat generation (random events) have not started.
- Pocket maps are fixed at 50×50; ships exceeding that size lose parts on launch, and destroying a group with a map leaves an orphaned map behind.

### C. Known Debt (Correctness / Performance)

- **Rendezvous**: single-orbit rendezvous is not yet achieved (currently requires 5.41 orbital periods); small-Δv cases show 2.39× deviation; co-orbital targets "only want to raise orbit"; inclination-difference cases lack in-game verification.
- **Performance**: occasional main-thread stalls are not yet root-caused (prime suspect is synchronous log flushing); world-map orbit rendering is a regular frame-rate spike source; extreme-density combat scenarios (deliberately exaggerated counts) saturate the physics step with collision detection.
- **Boarding** has 5 pending checks: mid-flight save/load, full loss on destruction, extraction/launch reuse, and high-speed impact explosion.
- Tail items in the **launch pipeline** await in-game verification.

### D. Visuals

- Visual rework (left text column, navball, radar, world-layer ghosts/false contacts/beam cones, jammed readouts) has landed, **in-game acceptance is not yet complete**.
- Cel-shaded outline asset bundles are ready; in-game load success awaits confirmation. The screen-space outline module is not wired up (separate project, excluded from this phase).
- **Special ship buildings** (engines, EW buildings, turrets, etc.) lack dedicated meshes and are currently extruded as plain boxes.

### E. Release Engineering

- **Chinese only**: no localization files and no `LoadFolders`.
- Ship interior maps actually reference **Odyssey DLC** biome assets, but the dependency is not declared; non-DLC environments are untested.
- No research or recipe gating: EW buildings and weapons are currently directly buildable (whether to gate them is undecided).

---

## 6. Out of Scope (Explicitly Excluded)

- Interplanetary travel and Mars (planned separately for the full edition).
- Full communications EW, dual-band radar, and ELINT.
- Legacy rendezvous guidance law (deprecated; neither provided nor kept as fallback).
- Screen-space outline module (separate project, excluded from this phase).

---

*Related docs: active handoff `Source/PioneerFramework/DesignNotes/Handoff-20261012-EW-Pipeline-Done-Interaction-Gate.md`; status checklist `Visuals-and-Player-Interaction-Status-20261012.md`; visual plan `PFView-and-Visuals-Remediation-Plan-20261002.md`.*
*Basis for the "Core Design Principles" section: per-system design notes under `Source/PioneerFramework/DesignNotes/` (vision & EW, missiles, turrets & designators, steering & propulsion, rocket launch, constellations, boarding, ship form, UI visuals) and the Full-Edition Archive directory; individual citations can be looked up there by topic.*
