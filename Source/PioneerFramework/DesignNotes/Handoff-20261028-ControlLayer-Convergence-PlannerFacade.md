> [English Translation](#english-translation)

# 交接 2026-10-28：控制层收敛 + 规划门面（未提交）

> 前件 = `Handoff-20261022-Part-Functional-DataLayer-Landed.md`（十三批）。
> 本件覆盖 2026-10-27/28 的**控制层/规划层**一批；跨会话现场以本件 + git 为准。

## 1. 现状

- HEAD 未变（工作区脏，**未提交**；用户会在合适时点自己提交）。
- **已部署** `F50696DB…`（2,312,192 B，2026-10-28 02:0x 二批收口后重部署；
  上一件 `5954515B…` 同尺寸——差异仅 3 处 `private`→`internal`，见 §8）；仓库 `1.7/Assemblies/PioneerFrameworkLite.dll` 同哈希。
- 闸门：全量见 §6；控制层小闸门 纯 18/18 · 游戏 14/14。
- 备份：`_backups/pre-closure-20261028/`（tracked.patch + untracked + DLL + RESTORE.md）。

## 2. 控制层（已落地）

### 2.1 点火唯一入口

- `ManeuverPlan`（`Base/Orbital/ManeuverPlan.cs`）：
  - `dv` = 执行方向唯一权威（体心/世界只差平移 ⇒ 同向）；
  - R/T/N 分量只作方向锚点/诊断（`hasSolution`）；
  - 选网三态 `InheritPlayer | All | Explicit`；
  - `burnSeconds > 0` ⇒ 命令加速度 `|dv|/秒`，否则 `commandAccel`。
- `SpaceEntityGroup.BeginBurn(in ManeuverPlan)`：**生产 `StartBurn` 调用点 8 → 0**（只剩 Debug 台架直接调）。
- 迁移：机动执行器、圆轨化、交会修正、自动抛级再点火、导弹、登船、太空 AI、巨构适配。

### 2.2 选网

- `burnEnabledNetworks` 为 `{ get; private set; }`，只有
  `ApplyNetworkSelection` / `SetBurnNetworkOverride` / `RestorePlayerNetworkSelection` 能写。
- `EndBurn` 恢复玩家选网（原硬置 `burnUseRcs=false` ⇒ 选 RCS 后下一次点火点不着）。
- `GetNetworkMask(IPropulsionSource)`：缓存 `(源, 选择版本)`，执行层不再每步 `HashSet.Contains`；
  维持轨道共用同一掩码与类属。
- PFView 检视面板新增"推进网络：全部/某工质"选择（持久化 `enabledNetworkDefName`）。

### 2.3 姿态

- `AttitudeAxis { MainThrust, Forward, Up }` + `RequestAttitude(target, priority)`；
  每步清请求 → 各子系统只提交意图 → **一次** `AlignShipAxis`。
- 优先级：悬浮 50 > 燃烧 30 > 顺气流 25 > 预对准 20；玩家操舵/SAS 打开时解析器让位。

### 2.4 不跨类回退（裁决）

- 选中谁烧谁：RCS 段干了 ⇒ `BurnExhausted`；主网干了结束；不再 RCS 续烧主发的活。
- `BurnExecutorPolicy.UseRcs` 收敛为 `|Δv| ≤ aRcs × 15 s`，删"未对准/主网尽 ⇒ RCS 兜底"
  （500 m/s 交 RCS 要 ~19 分钟）。

### 2.5 帧系

- 发射：体心 → 世界走 `FrameConvert` + `GetCentralBodyOffset/Velocity`；
  制导/失败判据/高度全用 `positionBody/velocityBody`。
- 自动抛级：`AutoStageCore`（油比到位 **且熄火/已空** 才切；`positionBody` 帧修正）；
  **删掉母舰 `up×1500` 占位再点火**（2026-10-28 实测：入轨后抛级会触发 1500 m/s 径向大烧，把船打出目标轨道）；
  遥测 r/v 改体心、日志 1 s → 10 s（避免打爆 max messages）。
- **抛级开关 / 手动抛级（2026-10-28，落到组上）**：
  `SpaceEntityGroup.autoStageEnabled / autoStageFuelFraction / autoStageMinSeconds` 均 Scribe（**默认关**）；
  `SpaceGameComp.SetAutoStage(group,bool)` 开⇒建计划、关⇒撤计划；读档 `PostLoadInit` 按组重建计划；
  PFView 检视面板新增「自动抛级：开/关」与「立即抛级」（`TrySeparateStage`）两个按钮。
- `plannedDvSystem` 改名 **`plannedDvBody`**（38 处/8 文件），注释改为"体心 Δv，平移不变"。

## 3. 规划层（已落地）

- **唯一入队口 = `OrbitAdapter.TryQueuePlan`**（此前只有 PlanEditor/Operation/台架在用）：
  - 手排 `ManeuverPlanner` 已迁入（`PlanNode(Manual)` + preview 回调）；
  - 霍曼 `OrbitTransferPlanner` 已迁入：第二发带**转移轨道 `OrbitView`**（`PlanNode.refOrbit`），
    不再在"点火前轨道"上分解。
- **`HohmannCore` 纯核**（`Base/Orbital/HohmannCore.cs`）：输入 `(r1,v1,mu,r2,normal)`，
  输出两发 Δv/到达状态/Δi/T；窗口只做取状态、显示、入队。
  顺手修边界：`targetNormal≈0` 旧代码 Δi=90°，现在退化为不改变平面。
- 区制：`ManeuverRegime` 为**唯一公式/阈值权威**，`BurnRegime.Classify` 转发；
  删死常量 `LadderExitTheta`；阶梯日志按真实 `Kind` 打（Θ>0.2 不再写"准脉冲"）。
  **区制仍是忠告、不是分派**（连续律 2026-09-21 已切除）。

## 4. 上面级 RCS（A 路线）

- `rcsSupply=true` 的罐进 RCS 网络；RCS 用独立工质 `PF_Propellant_Hydrazine`。
- 目录件：`PF_ShipPart_RcsThruster_Debug`、`PF_ShipPart_RcsTank_Debug`（200 kg 初装，`tankInitialKg`）。
- 演示上面级已带 RCS（主网化学 + 肼 RCS 两条网络）。

## 5. 游戏内验收（同一会话）

| 场景 | 结果 |
|---|---|
| 月球自动发射 | 9/9 PASS；`body=2 r=1638 km 残差 3.0 m/s` |
| 地球三级火箭 | `body=1 r=5490 km 残差 0.3 m/s` |
| 逐笔对账 | `命令=实收`（2.08613/2.08613、1.19080/1.19080） |
| 手排机动 | 计划 52.70 → a_cmd 0.4929 → 实烧 107 s；主推轴 0.1° |

~~已知观察（未修）：自动抛级在 `池=2%`、主发仍在烧时就切级（判据只看油比，偏激进）。~~
**订正（2026-10-28 复核）：已修。** 判据现在 = 油比到位 **且**（熄火 或 已空）：
`AutoStageCore.ShouldStageByFuel` 第 28 行 `return !burning || pool <= 0.0;`，
接入点 `SpaceGameComp.StepAutoStagePlans`（抛级前不再看油比单独放行）。
原"未修"是修复前记的现场，留档不删。

## 6. 测试与闸门

- 新增：`ManeuverPlanTests(4)`、`AttitudeRequestTests(2)`、`RcsPropulsionTests(4)`、
  `BurnCommandTests(4)`、`HohmannCoreTests(4)`、`HohmannTransferViewTests(1)`；
  `BurnExecutorPolicyTests` 按新语义改判 1 条（未对准大 Δv ⇒ 主网）。
- 小闸门：纯 18/18、游戏 14/14；确定性 `9726C5D7…`；交付件匹配。
- **全量 11 步：已跑，ALL GREEN（2026-10-28 00:43，`tools/_gate_final3.txt`）** ——
  827 纯 · 918 游戏 · 6271 移植；211 warning；确定性 `351D78C0…`。
  （原文写"见本轮收口记录"但当天没回填，属记录滞后，不是没跑。）
- **变异：已跑，34/34（2026-10-28 00:26，`tools/_mutation_close3.txt`）**。
  M35–M52 不是"欠跑"，是**新判据还没编号入表**（`tools/mutation-checks.json` 实为 M1–M34 共 34 条）
  ⇒ 归"覆盖面缺口"，见 §8。

## 7. 下一步队列

1. ✅ **已搬回（2026-10-28）**：只恢复现役 API 的 4 条判据（`ApproachTimeSeconds` / `SelectActuator` 新语义 / `HasRendezvoused`），
   旧律的相位/形状/全交会仿真仍留 `Source/Deprecated/`（2026-09-22 已裁定作废，不搬）。
2. ✅ **门面已落（2026-10-28）**：`OrbitPlanner`（`PlanHohmann`/`PlanPhasing`/`PlanRecovery`）为唯一规划入口名，
   霍曼窗口与交会重规划已改用。
   ⚠ **Lambert 不是"漏接"**：它没有独立公共解入口，只作为 `RendezvousCore`/阶梯内部的求解器使用；
   要把它变成 `OrbitPlanner.PlanLambert` 属**新功能**（需定义单解 API 与调用方），不是清理项。
   连续律按用户 2026-09-21 裁定不接回。
3. ✅ **已做（2026-10-28）**：`AutoStageCore`（纯核）——油比到位 **且（熄火 或 已空）** 才切级，
   不再在主发燃烧中丢本级最后一段 Δv；5 条纯测试。
4. ✅ 变异 **34/34**（2026-10-28 收口；修复 M8/M18/M34 三条锚点漂移，均验证"变异必红、还原逐字节同"）。
5. ✅ **已清（2026-10-28）**：`useLadder=true` 死开关与不可达 `else if` 已删（连续律切除后只剩阶梯一条路）；剩余：阶梯/机动诊断日志仍可能刷屏。
6. **MJ 功能对标（2026-10-28 记录，未开工）**：清单在 `AgentMemory/mj-capability-map.md`。
   已能用 = 上升/自动抛级/节点执行/霍曼/圆化/交会阶梯/SAS/Δv/任意天体发射；
   可做（S–M）= 平面变化·节点编辑器·Target SAS·倾角方位·组合转移；
   缺核心（M–L）= 闭环上升·行星际（Lambert/porkchop/SOI）·物理降落·对接。

## 8. 二批收口（2026-10-28 02:0x）：抛级开关覆盖 + 交接口径订正

**起因**：核对时发现 01:09 落的"抛级开关/手动抛级/PFView 按钮"那一小批**落在 00:43 全量闸门之后**，
之后只过了确定性双构建 + 交付件 + 部署，没有任何测试引用 `SetAutoStage`（功能是 10-28 早就做好的，缺的是覆盖）。

**改动（生产行为零变化）**：

- `SpaceGameComp.cs` 三处 `private` → `internal`：`AutoStagePlan` 类型、`autoStagePlans` 列表、
  `RebuildAutoStagePlans()`。只为让 `PioneerFramework.Tests`（已有 `InternalsVisibleTo`）能直接断言计划表；
  运行时零成本、不进公开 API。
- 新增 `Source/PioneerFramework.Tests/AutoStageSwitchTests.cs`（8 条）：
  默认关 + 阈值 0.02/20 s · 开⇒恰一条计划且参数取自组 · 关⇒计划清空 · 重复开不叠加 · 传 null 安全 ·
  读档重建只给"开"的组补计划 · 三字段 Scribe 往返 · 手动抛级拒绝理由（`invalid-args` / `single-stage`）。

**判据（全量 11 步，2026-10-28 02:0x，`tools/_gate_autostage.txt`）**：

| 步 | 读数 |
|---|---|
| Debug 全量重建 | 0 error / 211 warning |
| 纯数学 | 827 / 827 |
| 游戏集成 | **926 / 926**（918 + 新增 8） |
| MJ 移植面 | 6271 / 6271 |
| Def·field·帧系·1.6 冻结 | 4/4 PASS |
| 确定性双构建 | 同字节 `F50696DB…` |
| 交付件 / 部署 | 仓库 = 游戏目录 `F50696DB…`（2,312,192 B） |

**回退路径**：把 `SpaceGameComp.cs` 三处 `internal` 改回 `private`（只这三处）+ 删
`Source/PioneerFramework.Tests/AutoStageSwitchTests.cs` + 重跑全量（会回到 `5954515B…` 同源字节）。
⚠ **不要** `git checkout -- Source/PioneerFramework/Base/Game/SpaceGameComp.cs`：该文件自 10-21 起
的控制层改动全未提交，整文件还原会把控制层那批一起冲掉。
`_backups/pre-closure-20261028/` 里的 DLL 是 00:11 的 `9726C5D7…`（2,310,656 B，更早一件），
不是本件的上一版 `5954515B…`。

**遗留**：M35–M52（部件功能化十三批 + 控制层新判据）仍未编号入 `tools/mutation-checks.json`；
现表 34 条，全绿但覆盖面停在 10-21 那批。

## 9. 两件新东西（2026-10-28 下午）：现实数据零件 + 火箭组装器第一刀

### 9.1 现实数据零件（8 条，纯数据）

- 文件：`1.7/Defs/ShipParts/ShipParts_Realistic.xml`。引擎 4（Merlin 1D Vac 600 kN / RD-180 3795 kN /
  RL10 108 kN / RS-25 2288 kN）+ 工质箱 4（400 t / 100 t / 20 t / 5 t）。
- 口径写在文件头：ve = Isp×9.81 取整到 10；推力取整到 10 kN 反推 ṁ；产热 1 kW/kN、散热 1/3；
  `powerDrawWatts` 一律 0（否则过不了欠电拒绝点火门）；工质只映射现有四条，不新增 PropellantDef。
- 自洽样例：一级 9×小机 + 400 t 罐 ⇒ TWR ≈ 1.50、理论 Δv 6.5 km/s（未扣损失）。
- 闸门：`validate_config.py` OK（142 defs）、`check-def-fields.ps1` OK、已部署。
- ⚠ 现状：这 8 条**只能被 spec / DMS:NF 引用**——旧设计页没有目录选择器（§9.2 的新窗口补上了）。

### 9.2 火箭组装器第一刀（一个 comp 管设计 + 建造，窗口一侧画火箭）

用户令："自己写一个火箭组装器窗口；第一步简化 = 一个建筑 Comp 承担设计与建造；窗口一侧显示火箭的样子。"

- `GroundAssembly/CompRocketAssembler.cs`：`AssemblerState{Idle,Designing,Building,Complete}`。
  设计 = `AddPart`（同 def 合并）/ `RemovePartAt` / `ClearDesign` / `StartNewRocket`（完工后出口）；
  建造 = `WorkFor`（纯函数：Σ 件数×(40+干重/100+罐容/1000)，夹 60…12000）、`StartBuild`、
  `CompTick`（**12 格内要有殖民者**，否则停工；1 工时/秒）。全部 Scribe 在**本体**上——
  这是与旧链（台存设计 + 框架存 spec + 完工通知回写）最关键的区别：只有一个所有者。
- `GroundAssembly/RocketSchematic.cs`：设计 → 侧视图纯核（`stackLengthMeters`/`boundsY`、`boundsX`、
  干重、推进剂；目录未收录按 2 m 占位并置 `hasPlaceholder`）。
- `GroundAssembly/Window_RocketAssembler.cs`：**左 50% = 火箭侧视图**（引擎橙 + 喷口、罐蓝、其他灰、
  阶梯整流罩、色标、比例尺、总高/直径/质量），右侧 = 状态条 + 目录（点 + 加件）+ 设计清单（点 − 减件）+ 建造按钮。
- `1.7/Defs/Things/GroundAssembly/PF_Building_RocketAssembler.xml`：
  `PF_Building_RocketAssembler`（9×9，贴图沿用小型总装台，Misc 分类，Steel 250 + 元件 8）。
- `Source/PioneerFramework.Tests/RocketAssemblerTests.cs`：11 条（几何堆叠/占位/质量、工时口径与夹取、
  增删合并、必需件校验、建造中禁改、`StartNewRocket` 出口）。

**第一步的刻意简化**：不消耗材料、无科技门槛、不生成蓝图/框架中间物、不接发射。
窗口底部写明"第一步：不消耗材料、无科技门槛"，免得被当成白送 bug。

**判据**：

| 口径 | 读数 |
|---|---|
| 全量 11 步（补 `StartNewRocket` **之前**） | ALL GREEN：827 / **936**（926+10）/ 6271，212 warning，确定性 `B65928A7…` |
| 补 `StartNewRocket` 之后 | 小闸门 11/11 + 确定性双构建 + 交付件 `3625C756…` |
| 确定性 / 交付件 / 部署 | 三者一致 `3625C756…`，仓库 = 游戏目录 |
| ⚠ 未做 | **游戏内目视没做**（窗口/建筑都没点过） |

**回退**：全部是新增文件，删掉即可（3 C# + 1 测试 + 2 XML），无既有文件被改。

**第二步候选**（按 §9 断点表顺序）：接发射（从 comp 的 Design 走 `LaunchFromGround`）、材料/科技门槛、
完工件实物化、窗口显示级号/载荷、目录选择器做分类页签。

### 9.3 接发射（2026-10-28 傍晚）：完工 → 10 **游戏秒**倒计时 → 真实入轨制导

用户令："接发射：在一段时间（默认 10s 后）发射设计的火箭。注意，这里的 10s 不是物理秒。"

- 状态机加 `Launching`：`BeginLaunch`（只有 Complete 能开）→ 倒计时 → `DoLaunch`；`CancelLaunch` 可中断。
- **时间基（用户明确的那一条）**：倒计时按 **game tick（60 tick = 1 秒）** 递减，
  `TicksForGameSeconds(10) == 600`；**不读 `TimeScaleManager` 的物理/日历倍率** ⇒ 暂停即停、
  3 倍速按 3 倍走完；窗口与检视条一律写"游戏秒"。
- 发射走既有链：`LaunchService.LaunchFromGround(map, center, Design, debug:true)`。
  发射前 `fuelAmount = FuelForLaunch(Design)`（Σ 罐容量 = 满罐），`CabinType` 固定 `None`（第一步无舱内地图）。
- 结果：成功 ⇒ 回 `Idle`（设计保留，可"下一枚"）；被拒（TWR/站点/燃料）⇒ 留 `Complete` + 提示，可改再发。
- 窗口：Complete 显示 `[发射][下一枚]`；Launching 显示倒计时条 + `[取消发射]`；
  侧视图底部新增 `推力 kN · TWR≈x.xx`（按 8 m/s² 标称地表重力，TWR≤1 变红）。
- 测试 +4（tick 换算 / 满罐燃料 / 只有 Complete 能发射 / 推力只算 thruster）⇒ 本模块共 **15 条**。

| 口径 | 读数 |
|---|---|
| 全量 11 步（null 安全修正**之前**） | ALL GREEN：827 / **941**（926+15）/ 6271，214 warning，`20D85F77…` |
| 修正后 | 模块 15/15 · 警告回 **211**（与基线同）· 确定性 `4AF14521…` · 交付件同哈希 · 已部署 |
| ⚠ 未做 | **游戏内没跑过**："点发射 → 10 游戏秒 → 真的入轨"整条未目视验证 |

**已知副作用/口径**：`TryTriggerLaunchFx`（爆炸特效）与 `TryTriggerBoosterRecovery`（助推器回收）
都要求中心格是**总装发射台**（`LaunchPadUtility.IsAssemblyPad`）；组装器不是 ⇒ 这两项不会触发。
离港 Skyfaller 仍会在组装器中心生成（纯视觉）。

**下一步候选**：游戏内目视这一条链 → 材料/科技门槛 → 完工件实物化（发射读实物）→ 级号/载荷显示。

### 9.4 UI 第一轮反馈修正（2026-10-28 晚）

用户已经在游戏里点过窗口（v1 目视完成），提了四条意见 → 对应改法：

| 意见 | 改法 |
|---|---|
| 太窄、右边显示不全 | 窗口 1000×660 → **1180×720**，`resizeable = true`；左栏 50% → 46%，右栏加宽 |
| 滚动条拉不到主引擎，只看到"引擎"两字 | **真因**：`DrawCatalog` 的滚动内容高度漏算**分类头**（每个 18 px）⇒ 内容被裁在底部且滚不动。改为 `CatalogContentHeight()` 实算（行 + 分类头） |
| 左边从上面级开始，"有意思，保留" | 不动：spec 顺序 = 自上而下；标题栏写明"上面级 → 主引擎" |
| 零件名贴在色块上 | 改为**左侧标注栏 136 px + 引导线**，按竖直间距去重防叠字；零件上挂 tooltip（尺寸/干重/推进剂） |
| 左图要能拖动（超级大火箭） | 面板内 **左键拖动平移 + 滚轮缩放 0.25×–8× + 重置视图**；`Widgets.BeginGroup` 裁剪，图不会溢出到右栏 |

判据：编译 0 error / **211 warning（= 基线）**；模块 15/15；确定性 + 交付件 `3A5DAC71…`；已部署（仓库 = 游戏目录）。

⚠ **这轮改完还没目视**（v2 未看）。发射链本身也仍未在游戏里跑过——v1 的目视只到窗口为止。

### 9.5 分级与加注（2026-10-28 晚，用户追问"你加注工质了吗 / 你这切分怎么全扎堆"）

**加注（用户问的第一件）**：`FinishBuild()` 里**完工即按满罐加注** `fuelAmount = Σ 罐容量`；
检视条/窗口都显示"加注 X t"；发射时若为 0 再兜底一次（老档）。

**旧链的单池毛病（这轮修掉）**：`LaunchService.ConfigureEntityPropulsion` 原来只认**第一个工质**、
把全部燃料塞进那一池 ⇒ "液氧煤油一级 + 液氢上面级" 的**第二级罐永远是 0**，抛级后点不着；
而且只写**一个** `PropulsionData` = **全级合烧**，抛级后母舰推力不降。
新写法 = **按罐加注（容量 × 加注率）+ 交给 `PartPropulsionBuilder` 按 (工质, RCS) 分组、只算活动级**，
再置 `PropulsionFromParts` ⇒ 抛级/零件损毁后 `InvalidateStats` 自动重建。

**分级（"全扎堆"的真因，设计侧新增）**：`DesignPartSpec.stageId` 一直存在，但组装器**没有入口**、
`AddPart` 也不写 ⇒ 全设计恒为 0 级。现在：
- `AddPart(def, qty, stageId?)` 带级号，**同级号才合并**（同 def 不同级原来会被并成一行，抛级时整行一起走）；
- `SetCurrentStage`（窗口"加入级"选择器 0…4）+ `SetPartStage` / `ShiftPartStage`（每行 `+级/−级` 徽标）；
- `StageCount` 读数；侧视图按级画分隔线 + "级 N"；
- 底部推力/TWR 改成**活动级**口径（原来把上面级的引擎也算进去了）。

**测试**：模块 18 条（+3：分级分行、级号夹取、活动级推力）。

| 口径 | 读数 |
|---|---|
| 全量 11 步 | ALL GREEN：827 / **944** / 6271，**211 warning**（= 基线） |
| 确定性 / 交付件 / 部署 | `882BCC7F…`，仓库 = 游戏目录 |
| ⚠ 未验 | **分级飞行没在游戏里跑过**；跨级异工质"两条网络同时供料"只在代码路径上成立 |

### 9.6 "发射告我推力 0 kN"（2026-10-28 晚，用户实报）

**结论**：不是推进链坏了，是**活动级（最大 stageId）里没有能点火的那一套**。
级号语义 = `0 = 上面级（最后烧）`、数字越大越先烧；发射只算活动级。
常见踩法：引擎全在 0 级、罐加到了 1 级 ⇒ 活动级 1 只有罐 ⇒ 推力 0。

**修法（四件）**：

1. `ActiveStageReady` = 活动级**同时**有引擎和罐（只有引擎 = 有推力没油；只有罐 = 推力 0）；
   `StartBuild` 与 `BeginLaunch` 都在前面拦，拒绝原因带**逐级清单** `0:1机/1罐 · 1:0机/2罐`（`StageDiagnosis()`）。
2. 窗口：活动级不完整 ⇒ 侧视图底部红字、`发射` 按钮置灰并按 tooltip 说明；已完工(Complete)状态
   另给红字"点「下一枚」改设计重建"（Complete 不能改设计）。
3. 级选择器 tooltip 写"本级：X 引擎 / Y 工质箱"；新增 **「反转」** 一键把整份设计级号翻转（0 ↔ 最大）。
4. ⚠ 反转只翻号：**引擎和罐如果本来分在不同级，翻完还是分开** —— 必须人工放到同一级。

**判据**：模块 **20 条**（+2：活动级缺件被拦、反转修正）；全量 11 步 ALL GREEN
（827 / **946** / 6271，**211 warning**，确定性/交付件/部署 `3DB0A2D5…`，仓库 = 游戏目录）。
⚠ 分级飞行仍未在游戏内验证。

### 9.7 "一级既有引擎又有工质仍然 0 kN" —— 真因与 §9.6 无关（2026-10-28 深夜）

**不是级号问题。** 真因：上一批把发射推进改成"从零件合成"时，撞上
`PartPropulsionBuilder.BuildForMapless` 的守卫 `if (entity.HasMap) return false;` ——
而 `SpaceMapGenerator.CreateStationEntity` 给**无舱**发射的实体也置 `HasMap = true`（舱盒 part 是地图载体），
于是零件合成直接返回 false ⇒ **一条 `PropulsionData` 都没注册** ⇒ 发射门 `GetGroupPropulsionSource` 为 null
⇒ `F=0 kN`。**与用户怎么分配级号、引擎/罐放哪无关。**

修法：`BuildForMapless(entity, defLookup, bool allowMapCarrier = false)`；
`LaunchService.ConfigureEntityPropulsion` 与 `RebuildMapless` 传 `true`（这两条路径的推进本来就由零件权威），
默认路径仍守旧守卫（真·有图船的推进在地图侧）。

判据：`PartPropulsionBuilderTests` **8/8**（+2 条 `HasMap` 回归：默认拒绝 / 显式放行 / 重建放行）；
**按用户要求本轮不跑全量闸门**；交付件 + 部署 `4B82200D…`（仓库 = 游戏目录）。
⚠ 全量 11 步最后一次全绿是 `3DB0A2D5…`（本修之前）；本修只过了该模块 8 条 + 交付件校验。

### 9.8 纯零件无图发射（2026-10-28 夜，用户令："发射的火箭都是没有 map 的" + "怎么发射纯零件火箭"）

**硬约束（用户原话）**：发射的火箭**一律没有地图**。落成代码：

- `LaunchFromGround` 入口强制 `spec.CabinType = None`；
- **整条舱内地图分支删除**：`CabinType == Spacecraft` 那段（找不到已生成地图就拒绝）、
  `ConfigureRocketPropulsion`（往 `SpaceMapComp` 写虚拟推进）、`FindExistingRocketMap` 全部删除（无调用者）；
- `RocketLaunchConditions.Validate(spec, Map? rocketMap, debug)`：发射链一律传 `null`。

**发射链现在只有一条**（与"能飞"的验收 `MoonLaunchAcceptanceRunner` 同口径）：

```
BuildParts(includeCabin: false)  ← 纯零件，不造舱盒
→ new SpaceEntity{HasMap=false}  → SetParts
→ PartPropulsionBuilder.BuildForMapless(entity)   ← 每 (工质,RCS) 一条网络、只算活动级；PropulsionFromParts 保持 true
→ RegisterEntity → RocketLaunchController 每步 SetBurnCommand
```

- **燃料**：`spec.fuelAmount = Σ 罐件 massKg`（零件权威）；`DesignPartAssembler` 里**未指定初装量按满罐**
  （`tankInitialKg <= 0` ⇒ `tankCapacityKg`），否则老调试罐一上发射台就是空罐。
- **控制核心强制**（用户令，KSP 命令舱语义）：组装器 `StartBuild` / `BeginLaunch` 都要求 `control` 件 ≥1，
  缺则拒绝并说明。`CompRocketAssembler.ControlCount` / `CountInDesign(category)` 提供读数。
- 删掉的死代码：`ConfigureEntityPropulsion` / `ResolvePropellant` / `LogPropulsion`。

**判据**：编译 0 error / **209 warning**（比基线少 2，死代码带走两条可空警告）；
模块 **28/28**（`RocketAssemblerTests` + `PartPropulsionBuilderTests`，含"缺控制核心被拦"）；
交付件 + 部署 `E09D2D41…`（仓库 = 游戏目录）。
⚠ **未跑全量闸门**（用户令）；**游戏内未试**。

**下一步**：首次纯零件发射（设计需含 1 个 `control` 件）→ 看 `|v|` 是否随 Δv 增长。

**用户登记的未来计划（2026-10-28）**：**一个无 map 的 part 展开形成空间站核心舱**（即"零件 → 空间站"，
与"零件 → 火箭"共用同一套 `ShipPartDef`/装配器；地图在展开时生成，不是发射时）。

### 9.9 气动改投影轮廓 + 装配轴对齐机头（2026-10-28 深夜，用户"空气阻力是不是比地球大很多"）

**诊断**：大气参数本来就对（ρ₀=1.2 / H=8000 / 厚 100 km ≈ 地球），但
`GetGroupAeroShape` 把**每件的 CdA 逐轴相加**（4×40 罐 + 12 台引擎 ⇒ 233 m² 迎风面，真值 16 m²），
且 `DefaultDragCoefficient = 1.0`（钝板口径；火箭 0.3–0.5）⇒ 阻力虚高约一个数量级。

**更深一层**：`DesignPartAssembler` 沿 **−Y** 堆零件，而机头/主推轴是 **+Z**
（`ThrustAxis.Back` 默认 ⇒ 推力 +Z），发射又把 +Z 转到当地竖直 ⇒ **组装出的火箭横着飞**，
迎面走 160 m² 的大面。验收 runner 是沿 Z 堆的，所以它能飞、组装器不能。

**改法（三处）**：

1. `AeroShape.DefaultDragCoefficient` 1.0 → **0.35**；
2. `AeroDrag.EffectiveArea` 二次范数 → **盒子解析投影** `Σ|n·轴|·CdA`（对单个盒子精确；
   旧口径斜向低估 42%）。**这是对 D13 旧裁定的反转**：D13 禁的是"**力**逐轴相加"，
   面积投影加权本来就是盒模型正解，前提从"逐件求和"变成"整船包围盒"。
3. `GetGroupAeroShape` → **整船机体包围盒**（`positionShip ± bounds/2` 的并集），一次盒模型；
   O(零件数) 但每件只 6 次 min/max，比原来更省；异形船会被包围盒高估（用户已确认接受）。
4. `DesignPartAssembler`：零件沿 **−Z** 堆、长度落 Z（`boundsY` → ship Z），舱盒厚度也移到 Z；
   `MultipartAcceptanceRunner` 判据 y→z。

**净效果**：迎风 CdA 233 → **5.6 m²**（42×），侧向 160 → 160（不变）。

**判据**：编译 0 error / 209 warning；纯数学气动 **30/30**（+默认 Cd、体对角 √3a²、盒子投影、堆叠不求和）；
游戏模块 **33/33**（+2 条轴向测试）；确定性 `0F93C695…`；交付件 = 部署（仓库 = 游戏目录）。
⚠ 未跑全量闸门；**游戏内未试**。

**下一步**：首飞看爬升剖面——若仍"竖直爬升吃满 Δv"，再谈重力转弯（引导律，需用户先批）。

### 9.10 **首次纯零件无图入轨成功**（2026-10-28 23:06，用户实报"很棒！"）

```
23:05:14  [组装器发射] 网络=1 推力=7200kN 干重=31.80t 工质=400.00t TWR≈2.08
23:05:32  [抛级·重建] G1 池 100000.0 → 100000.0 kg｜活动级罐Σ=100000.0 kg
23:05:32  [发射] 抛级 → G2
23:06:08  [Circularize] 圆轨机动开始 r=5490km 节点ΔV=17.6 m/s
23:06:08  [Circularize] 进入圆轨 r=5490km 残差ΔV=0.2 m/s（≤阈值 10）
```

**入轨前最后一轮修复（本会话）**：

1. **抛级后强制重建推进池**（`TrySeparateStage` 末尾）：母舰每个实体 `PropulsionFromParts=true` +
   `RebuildMapless`，并打 `[抛级·重建] G1 池 X → Y｜活动级罐Σ=Z` 对账。
   修的是"池 2028 kg vs 罐 102028 kg"分叉（上面级满油却只肯烧 2 t）。
2. **点火锥 10° → 25°**（`NoMapIgnitionConeCos`，只给**无图主推**点火门；有图出锥仍 10°）。
3. **点火前预对准**（`RocketLaunchController`）：`主推轴 vs 计划 > 25°` 时只设 `pendingAlignDir` + `EndBurn`，
   不发点火命令；进锥后才 `SetBurnCommand`。日志 `[RocketLaunch] … 预对准中：…°`（需 `DebugDetailedLaunch`）。
4. **发射段姿态角速度 3×**（`group.attitudeRateScale`，`AlignShipAxis` 里乘）。
   起因：一级燃烧期间 `主推轴 vs 指令` 稳在 24.3–24.9°，正贴着 25° 锥上限 ⇒ 随时可能熄火。
   出段（到达/失败/失联）立刻复位 1.0。
5. **审计行修正**：`实交 |Δv|=…（指令 0.000，比值 NaN）` —— `dvCmd` 在"每步重开燃烧"的发射链上恒为 0；
   改为退回 `burnLastAppliedDv`、无值时打"—"。

**判据**：33/33 模块；确定性 `4ACA82BB…`；交付件 = 部署（仓库 = 游戏目录）；0 error / 209 warning。

**已知遗留（不影响入轨）**：入轨那一帧 `[PFView·抖动] 最大帧间位移 549029 单位`（一次，之后 0）；
`[发射] 抛级失败：single-stage` 是两级火箭的正常收尾；日志尾部 `Persistent allocation … not freed`
是 Waylith 关闭告警，与本 mod 无关。

### 9.11 竖直段"只许加速"（2026-10-28 深夜，用户裁定 A）

**症状**：同样的 TWR 2.08 一发在 **17.2 km 掉回来**（峰值 r=5017.2 km），日志：

```
aCmd=8.13 可用a=22.20 份额=0.366          ← 制导把油门压到 37%
[R/T/N] 实测 203.69/-0.11/-0.00 vs 指令 52.89/-0.00/-0.00   ← 指令**纯径向**，切向恒 0
```

**根因**：`LaunchGuidanceCore` 竖直段 `radialTarget = vAscent(500)` 是**上限语义**。径向速度顶到 500
而高度还没到 `altPitchStart`(20 km) ⇒ 制导主动减速 ⇒ 重力压过 ⇒ 到不了 20 km ⇒ **永远进不了转平段**。

**改法（一行）**：

```csharp
double vRadNow = DVector3.Dot(vel, radialOut);
radialTarget = Math.Max(p.vAscent, vRadNow);   // 只许加速、不许减速
```

**判据**：`LaunchGuidanceCoreTests` **14/14**（+1 条回归：`VerticalPhase_DoesNotCommandSlowerClimb_WhenAboveVAscent`，
10 km / 径向 700 m/s 时 `dvRad ≥ 0`；旧口径会给 ≈ −200）；模块 33/33；确定性 `41D386F9…`；交付件 = 部署。
0 error / 209 warning。⚠ 游戏内未试。

### 9.12 照 MechJeb 改上升律 + **发射点 10 km 的坑**（2026-10-28 深夜）

**MechJeb 骨架**（`D:\tmp\MechJeb2\MechJeb2\MechJebModuleAscentClassicAutopilot.cs`）：
① 竖直段 **恒满油门**，结束 = 高度到 **OR** 速度到（先到者，`_actualTurnStart` 锁存）；
② 转平 = **开环俯仰剖面** `FPA = 90° − t^TurnShape × (90° − TurnEndAngle)`（默认 `TurnShapeExponent=0.4`、
`TurnEndAltitude=0.85×大气`、`TurnEndAngle=0`），油门 **闭环到远地点**（`ThrottleToRaiseApoapsis`）；
③ 滑行到远地点 → maneuver node 圆化。

**试过的与结论**：整段照抄 ②③（FPA 剖面 + 远地点油门）⇒ 台架 **10/16 红**：MJ 到远地点就收油门、
圆化靠后续节点；而台架判据是"半径窗口内 `|v|≈vC`" ⇒ 口径不同，硬改判据 = 软化测试（红线）。
⇒ **只借 ①+段切换**，②③ 保留已验证的速度目标律，MJ 参数（0.4 / 0.85×大气）先标定好待用。

**栽的坑（本轮第三摔）**：把 `altPitchStart` 设成 0.05×大气 = **5 km**，而**火箭在 10 km 高度生成**
⇒ 一出生就在"转平段"，首条指令偏离铅垂 35° ⇒ 预对准门（25°）**把点火挡了 6 s**（日志
`[抛级判据] 燃烧=False` 连续 8 条、`[冲量落地] |imp|=33.3` 却 `|v| 513→501 差 −12`）
⇒ 自由下落 5.6 km；随后自动抛级在 2% 触发（没燃烧也算），二级 600 kN / 105.8 t（**TWR 0.72**）托不住。

**修正**：`altPitchStart` **回到 0.2×大气 = 20 km（必须高于发射点）**；竖直段恒满油门后，
转平由"高度 OR 速度（500）先到者"触发——满油门时约 14 km 速度就过 500，比 20 km 更早转平。

**判据**：制导 **16/16**、模块 33/33、确定性 `C3621FC2…`、交付件 = 部署；0 error / 209 warning。
⚠ 游戏内未试。

---

## English Translation

# Handoff 2026-10-28: Control Layer Convergence + Planner Facade (Uncommitted)

> Previous doc = `Handoff-20261022-Part-Functional-DataLayer-Landed.md` (13 batches).
> This doc covers the 2026-10-27/28 **control layer / planning layer** batch; cross-session live state follows this doc + git.

## 1. Current State

- HEAD unchanged (working tree dirty, **uncommitted**; user will commit when appropriate).
- **Deployed** `F50696DB…` (2,312,192 B, redeployed 2026-10-28 02:0x after batch 2 wrap-up;
  previous `5954515B…` same size — diff is only 3 `private`→`internal`, see §8); repo `1.7/Assemblies/PioneerFrameworkLite.dll` same hash.
- Gate: full run see §6; control layer mini-gate pure 18/18 · game 14/14.
- Backup: `_backups/pre-closure-20261028/` (tracked.patch + untracked + DLL + RESTORE.md).

## 2. Control Layer (Landed)

### 2.1 Single Ignition Entry Point

- `ManeuverPlan` (`Base/Orbital/ManeuverPlan.cs`):
  - `dv` = sole authority for execution direction (body-centered/world differ only by translation ⇒ same direction);
  - R/T/N components only as direction anchor/diagnostics (`hasSolution`);
  - Network selection tri-state `InheritPlayer | All | Explicit`;
  - `burnSeconds > 0` ⇒ commanded accel `|dv|/s`, else `commandAccel`.
- `SpaceEntityGroup.BeginBurn(in ManeuverPlan)`: **production `StartBurn` call sites 8 → 0** (only Debug bench calls it directly).
- Migrated: maneuver executor, circularization, rendezvous correction, auto-stage re-ignition, missiles, boarding, space AI, megastructure adapter.

### 2.2 Network Selection

- `burnEnabledNetworks` is `{ get; private set; }`, writable only by
  `ApplyNetworkSelection` / `SetBurnNetworkOverride` / `RestorePlayerNetworkSelection`.
- `EndBurn` restores player network selection (old hardcoded `burnUseRcs=false` ⇒ after selecting RCS, next ignition wouldn't light).
- `GetNetworkMask(IPropulsionSource)`: caches `(source, selection version)`, execution layer no longer calls `HashSet.Contains` every step;
  station-keeping shares the same mask and class.
- PFView inspector panel added "推进网络：全部/某工质" selector (persisted `enabledNetworkDefName`).

### 2.3 Attitude

- `AttitudeAxis { MainThrust, Forward, Up }` + `RequestAttitude(target, priority)`;
  clear requests each step → subsystems only submit intents → **one** `AlignShipAxis`.
- Priority: hover 50 > burn 30 > airflow 25 > pre-align 20; resolver yields when player helm/SAS is active.

### 2.4 No Cross-Class Fallback (Ruling)

- Burn whatever is selected: RCS tank dry ⇒ `BurnExhausted`; main network dry ends; no more RCS continuing main engine's job.
- `BurnExecutorPolicy.UseRcs` tightened to `|Δv| ≤ aRcs × 15 s`, removed "unaligned/main dry ⇒ RCS fallback"
  (500 m/s on RCS took ~19 minutes).

### 2.5 Frame Conventions

- Launch: body-centered → world uses `FrameConvert` + `GetCentralBodyOffset/Velocity`;
  guidance/failure criteria/altitude all use `positionBody/velocityBody`.
- Auto-staging: `AutoStageCore` (cuts only when fuel ratio reached **AND flameout/empty**; `positionBody` frame fix);
  **removed mothership `up×1500` placeholder re-ignition** (2026-10-28 observed: dropping stage post-orbit triggered 1500 m/s radial burn, ejecting ship from target orbit);
  telemetry r/v changed to body-centered, log 1 s → 10 s (avoid blowing max messages).
- **Auto-stage toggle / manual stage (2026-10-28, moved onto group)**:
  `SpaceEntityGroup.autoStageEnabled / autoStageFuelFraction / autoStageMinSeconds` all Scribe'd (**default off**);
  `SpaceGameComp.SetAutoStage(group,bool)` on⇒create plan, off⇒remove plan; load `PostLoadInit` rebuilds plans per group;
  PFView inspector panel adds「自动抛级：开/关」and「立即抛级」(`TrySeparateStage`) buttons.
- `plannedDvSystem` renamed **`plannedDvBody`** (38 sites/8 files), comments updated to "体心 Δv，平移不变".

## 3. Planning Layer (Landed)

- **Single queue entry = `OrbitAdapter.TryQueuePlan`** (previously only used by PlanEditor/Operation/bench):
  - Manual `ManeuverPlanner` migrated (`PlanNode(Manual)` + preview callback);
  - Hohmann `OrbitTransferPlanner` migrated: 2nd burn carries **transfer `OrbitView`** (`PlanNode.refOrbit`),
    no longer decomposes on the "pre-ignition orbit".
- **`HohmannCore` pure core** (`Base/Orbital/HohmannCore.cs`): input `(r1,v1,mu,r2,normal)`,
  outputs two-burn Δv/arrival state/Δi/T; window only reads state, displays, and queues.
  Fixed edge case in passing: `targetNormal≈0` gave Δi=90° in old code, now degenerates to no plane change.
- Regime: `ManeuverRegime` is the **sole formula/threshold authority**, `BurnRegime.Classify` forwards;
  deleted dead constant `LadderExitTheta`; ladder log prints actual `Kind` (Θ>0.2 no longer prints "准脉冲").
  **Regime remains advisory, not dispatch** (continuous law removed 2026-09-21).

## 4. Upper-Stage RCS (Route A)

- Tanks with `rcsSupply=true` join RCS network; RCS uses dedicated propellant `PF_Propellant_Hydrazine`.
- Catalog items: `PF_ShipPart_RcsThruster_Debug`, `PF_ShipPart_RcsTank_Debug` (200 kg initial, `tankInitialKg`).
- Demo upper stage now carries RCS (two networks: chemical main + hydrazine RCS).

## 5. In-Game Acceptance (Same Session)

| Scenario | Result |
|---|---|
| Moon auto-launch | 9/9 PASS; `body=2 r=1638 km 残差 3.0 m/s` |
| Earth 3-stage rocket | `body=1 r=5490 km 残差 0.3 m/s` |
| Per-tick reconciliation | `命令=实收` (2.08613/2.08613, 1.19080/1.19080) |
| Manual maneuver | planned 52.70 → a_cmd 0.4929 → actual burn 107 s; main thrust axis 0.1° |

~~Known observation (unfixed): auto-stage dropped stage at `池=2%` while main engine still burning (criterion checked only fuel ratio, too aggressive).~~
**Correction (2026-10-28 re-check): fixed.** Criterion now = fuel ratio reached **AND** (flameout OR empty):
`AutoStageCore.ShouldStageByFuel` line 28 `return !burning || pool <= 0.0;`,
hooked at `SpaceGameComp.StepAutoStagePlans` (no longer drops on fuel ratio alone).
Original "unfixed" was logged before the fix; kept for record.

## 6. Tests & Gate

- Added: `ManeuverPlanTests(4)`, `AttitudeRequestTests(2)`, `RcsPropulsionTests(4)`,
  `BurnCommandTests(4)`, `HohmannCoreTests(4)`, `HohmannTransferViewTests(1)`;
  `BurnExecutorPolicyTests` re-ruled 1 test to new semantics (unaligned large Δv ⇒ main network).
- Mini-gate: pure 18/18, game 14/14; determinism `9726C5D7…`; deliverable match.
- **Full 11 steps: run, ALL GREEN (2026-10-28 00:43, `tools/_gate_final3.txt`)** —
  827 pure · 918 game · 6271 ported; 211 warnings; determinism `351D78C0…`.
  (Original text wrote "see this round's wrap-up record" without backfilling same day — record lag, not skipped.)
- **Mutation: run, 34/34 (2026-10-28 00:26, `tools/_mutation_close3.txt`)**.
  M35–M52 aren't "unrun", they are **new criteria not yet numbered into the table** (`tools/mutation-checks.json` currently M1–M34, 34 entries)
  ⇒ classified as "coverage gap", see §8.

## 7. Next-Step Queue

1. ✅ **Moved back (2026-10-28)**: restored only 4 criteria on active APIs (`ApproachTimeSeconds` / `SelectActuator` new semantics / `HasRendezvoused`);
   old-law phase/shape/full-rendezvous sims remain in `Source/Deprecated/` (ruled obsolete 2026-09-22, not restored).
2. ✅ **Facade landed (2026-10-28)**: `OrbitPlanner` (`PlanHohmann`/`PlanPhasing`/`PlanRecovery`) is the sole planning entry name;
   Hohmann window and rendezvous replanner migrated.
   ⚠ **Lambert is not "missed wiring"**: it has no standalone public solver entry, only used internally by `RendezvousCore`/ladder;
   exposing `OrbitPlanner.PlanLambert` is a **new feature** (requires defining single-solution API and callers), not cleanup.
   Continuous law not reconnected per user ruling 2026-09-21.
3. ✅ **Done (2026-10-28)**: `AutoStageCore` (pure core) — drops stage only when fuel ratio reached **AND (flameout OR empty)**,
   no longer discards the stage's last Δv mid-burn; 5 pure tests.
4. ✅ Mutation **34/34** (2026-10-28 wrap-up; fixed anchor drift on M8/M18/M34, all verified "mutated red, restored byte-identical").
5. ✅ **Cleared (2026-10-28)**: dead toggle `useLadder=true` and unreachable `else if` deleted (only ladder path left after removing continuous law); remaining: ladder/maneuver diagnostic logs may still spam.
6. **MJ feature parity (logged 2026-10-28, not started)**: list in `AgentMemory/mj-capability-map.md`.
   Usable = ascent/auto-stage/node exec/Hohmann/circularize/rendezvous ladder/SAS/Δv/any-body launch;
   doable (S–M) = plane change·node editor·Target SAS·inclination azimuth·compound transfer;
   missing core (M–L) = closed-loop ascent·interplanetary (Lambert/porkchop/SOI)·powered landing·docking.

## 8. Batch 2 Wrap-Up (2026-10-28 02:0x): Auto-Stage Toggle Coverage + Handoff Basis Correction

**Cause**: during check, noticed the small 01:09 batch ("auto-stage toggle/manual stage/PFView buttons") **landed after the 00:43 full gate**,
and afterwards only ran deterministic dual-build + deliverable + deploy, with zero tests referencing `SetAutoStage` (feature was done 10-28; coverage was missing).

**Changes (zero production behavior change)**:

- 3 `private` → `internal` in `SpaceGameComp.cs`: `AutoStagePlan` type, `autoStagePlans` list,
  `RebuildAutoStagePlans()`. Solely so `PioneerFramework.Tests` (already has `InternalsVisibleTo`) can assert on the plan table directly;
  zero runtime cost, not in public API.
- New `Source/PioneerFramework.Tests/AutoStageSwitchTests.cs` (8 tests):
  default off + thresholds 0.02/20 s · on⇒exactly 1 plan with params from group · off⇒plan cleared · duplicate on doesn't stack · null-safe ·
  load rebuild only adds plans for "on" groups · 3-field Scribe roundtrip · manual stage reject reasons (`invalid-args` / `single-stage`).

**Criteria (full 11 steps, 2026-10-28 02:0x, `tools/_gate_autostage.txt`)**:

| Step | Reading |
|---|---|
| Debug full rebuild | 0 error / 211 warning |
| Pure math | 827 / 827 |
| Game integration | **926 / 926** (918 + 8 new) |
| MJ ported surface | 6271 / 6271 |
| Def·field·frame·1.6 freeze | 4/4 PASS |
| Deterministic dual-build | same bytes `F50696DB…` |
| Deliverable / deploy | repo = game dir `F50696DB…` (2,312,192 B) |

**Rollback path**: revert those 3 `internal` in `SpaceGameComp.cs` back to `private` (only those 3) + delete
`Source/PioneerFramework.Tests/AutoStageSwitchTests.cs` + rerun full gate (returns to `5954515B…` source bytes).
⚠ **Do not** run `git checkout -- Source/PioneerFramework/Base/Game/SpaceGameComp.cs`: control-layer changes since 10-21 in that file are all uncommitted; full-file revert would wipe them out.
DLL inside `_backups/pre-closure-20261028/` is 00:11's `9726C5D7…` (2,310,656 B, earlier),
not this artifact's predecessor `5954515B…`.

**Open**: M35–M52 (13 part-functionalization batches + new control-layer criteria) still unnumbered in `tools/mutation-checks.json`;
current table 34 items, all green, coverage stops at 10-21 batch.

## 9. Two New Things (2026-10-28 Afternoon): Realistic-Data Parts + Rocket Assembler Cut 1

### 9.1 Realistic-Data Parts (8 items, pure data)

- File: `1.7/Defs/ShipParts/ShipParts_Realistic.xml`. 4 engines (Merlin 1D Vac 600 kN / RD-180 3795 kN /
  RL10 108 kN / RS-25 2288 kN) + 4 propellant tanks (400 t / 100 t / 20 t / 5 t).
- Basis documented in file header: ve = Isp×9.81 rounded to 10; thrust rounded to 10 kN back-computing ṁ; heat prod 1 kW/kN, dissipation 1/3;
  `powerDrawWatts` all 0 (else blocked by underpower ignition gate); propellants only map to existing 4, no new PropellantDefs.
- Self-consistent sample: stage 1 9×small engine + 400 t tank ⇒ TWR ≈ 1.50, theoretical Δv 6.5 km/s (before losses).
- Gate: `validate_config.py` OK (142 defs), `check-def-fields.ps1` OK, deployed.
- ⚠ Status: these 8 items **can only be referenced by spec / DMS:NF** — old design page had no catalog picker (new window in §9.2 added one).

### 9.2 Rocket Assembler Cut 1 (one comp handles design + build, rocket drawn on window side)

User directive: "write our own rocket assembler window; step 1 simplification = one building Comp owns both design and build; show rocket silhouette on one side of window."

- `GroundAssembly/CompRocketAssembler.cs`: `AssemblerState{Idle,Designing,Building,Complete}`.
  Design = `AddPart` (merges same def) / `RemovePartAt` / `ClearDesign` / `StartNewRocket` (exit after completion);
  Build = `WorkFor` (pure function: Σ count×(40+dry/100+tankCap/1000), clamped 60…12000), `StartBuild`,
  `CompTick` (**colonist required within 12 cells**, else pauses; 1 work/s). All Scribe'd on **self** —
  key difference from old chain (pad holds design + frame holds spec + completion notifies back): single owner.
- `GroundAssembly/RocketSchematic.cs`: design → side-view pure core (`stackLengthMeters`/`boundsY`, `boundsX`,
  dry mass, propellant; missing catalog entry uses 2 m placeholder and sets `hasPlaceholder`).
- `GroundAssembly/Window_RocketAssembler.cs`: **left 50% = rocket side view** (engine orange + nozzle, tank blue, other gray,
  stepped fairing, color legend, scale bar, total height/diameter/mass), right = status bar + catalog (click + add) + design list (click − remove) + build button.
- `1.7/Defs/Things/GroundAssembly/PF_Building_RocketAssembler.xml`:
  `PF_Building_RocketAssembler` (9×9, reuses small assembly pad texture, Misc category, Steel 250 + 8 components).
- `Source/PioneerFramework.Tests/RocketAssemblerTests.cs`: 11 tests (geometry stacking/placeholder/mass, work formula & clamping,
  add/remove/merge, required-part validation, edit lock during build, `StartNewRocket` exit).

**Deliberate step-1 simplifications**: consumes no materials, no tech gate, no blueprint/frame intermediates, no launch wiring.
Bottom of window states "第一步：不消耗材料、无科技门槛" so it isn't mistaken for a freebie bug.

**Criteria**:

| Basis | Reading |
|---|---|
| Full 11 steps (**before** adding `StartNewRocket`) | ALL GREEN: 827 / **936** (926+10) / 6271, 212 warnings, determinism `B65928A7…` |
| After adding `StartNewRocket` | Mini-gate 11/11 + deterministic dual-build + deliverable `3625C756…` |
| Determinism / deliverable / deploy | All match `3625C756…`, repo = game dir |
| ⚠ Not done | **No in-game visual check** (neither window nor building clicked yet) |

**Rollback**: all newly added files; delete them (3 C# + 1 test + 2 XML), zero existing files touched.

**Step-2 candidates** (in §9 breakpoint order): wire launch (from comp Design via `LaunchFromGround`), material/tech gate,
materialize completed artifact, show stage ID/payload in window, category tabs in catalog picker.

### 9.3 Launch Wired (2026-10-28 Evening): Complete → 10 **Game-Second** Countdown → Real Orbit Guidance

User directive: "wire launch: launch designed rocket after a delay (default 10s). Note: these 10s are not physics seconds."

- State machine adds `Launching`: `BeginLaunch` (only from Complete) → countdown → `DoLaunch`; `CancelLaunch` aborts.
- **Time base (explicitly specified by user)**: countdown decrements in **game ticks (60 ticks = 1 s)**,
  `TicksForGameSeconds(10) == 600`; **ignores `TimeScaleManager` physics/calendar multipliers** ⇒ pauses on pause,
  runs 3× at 3× speed; window and inspector consistently write "游戏秒".
- Launch uses existing chain: `LaunchService.LaunchFromGround(map, center, Design, debug:true)`.
  Before launch `fuelAmount = FuelForLaunch(Design)` (Σ tank capacity = full), `CabinType` fixed `None` (no cabin map in step 1).
- Result: success ⇒ back to `Idle` (design kept for "next rocket"); rejected (TWR/site/fuel) ⇒ stay `Complete` + message, editable & relaunchable.
- Window: Complete shows `[发射][下一枚]`; Launching shows countdown bar + `[取消发射]`;
  bottom of side view adds `推力 kN · TWR≈x.xx` (8 m/s² nominal surface gravity, red if TWR≤1).
- Tests +4 (tick conversion / full-tank fuel / only Complete can launch / thrust counts thrusters only) ⇒ **15 tests** in module.

| Basis | Reading |
|---|---|
| Full 11 steps (**before** null-safety fix) | ALL GREEN: 827 / **941** (926+15) / 6271, 214 warnings, `20D85F77…` |
| After fix | Module 15/15 · warnings back to **211** (matches baseline) · determinism `4AF14521…` · deliverable same hash · deployed |
| ⚠ Not done | **Never run in-game**: "click Launch → 10 game seconds → actually orbits" unverified visually |

**Known side effects / basis**: `TryTriggerLaunchFx` (blast FX) and `TryTriggerBoosterRecovery` (booster recovery)
both require center cell to be an **assembly pad** (`LaunchPadUtility.IsAssemblyPad`); assembler isn't ⇒ neither fires.
Leaving Skyfaller still spawns at assembler center (purely visual).

**Next candidates**: verify this chain visually in-game → material/tech gate → materialize completed artifact (launch reads physical object) → stage/payload display.

### 9.4 UI Round-1 Feedback Fixes (2026-10-28 Evening)

User clicked through the window in-game (v1 visual check done) and raised 4 points → corresponding fixes:

| Feedback | Fix |
|---|---|
| Too narrow, right side clipped | Window 1000×660 → **1180×720**, `resizeable = true`; left column 50% → 46%, right column widened |
| Scrollbar can't reach main engines, only sees "引擎" text | **Root cause**: `DrawCatalog` scroll content height omitted **category headers** (18 px each) ⇒ bottom clipped and unscrollable. Fixed via `CatalogContentHeight()` (rows + headers) |
| Left side starts from upper stage, "interesting, keep it" | Untouched: spec order = top-to-bottom; title clarifies "上面级 → 主引擎" |
| Part names overlap color blocks | Switched to **left 136 px label rail + leader lines**, vertically deduplicated to avoid overlap; tooltip on parts (dims/dry mass/propellant) |
| Left drawing needs pan (giant rockets) | Inside panel: **left-drag pan + scroll-wheel zoom 0.25×–8× + reset view**; `Widgets.BeginGroup` clips so drawing never bleeds into right column |

Criteria: build 0 error / **211 warning (= baseline)**; module 15/15; determinism + deliverable `3A5DAC71…`; deployed (repo = game dir).

⚠ **Not yet visually checked after this round** (v2 unseen). Launch chain itself also still unrun in-game — v1 visual check stopped at the window.

### 9.5 Staging & Fueling (2026-10-28 Evening, user asked "did you fill propellant / why are they all bunched up")

**Fueling (first question)**: `FinishBuild()` **loads full tanks on completion** `fuelAmount = Σ tank capacity`;
inspector/window both show "加注 X t"; launch falls back once more if 0 (old saves).

**Old chain single-pool bug (fixed this round)**: `LaunchService.ConfigureEntityPropulsion` previously only recognized the **first propellant**
and dumped all fuel into that one pool ⇒ in "kerolox stage 1 + hydrolox upper stage", **stage 2 tanks were always 0**, unignitable after drop;
and it wrote only **one** `PropulsionData` = **all stages burn together**, mothership thrust didn't drop after staging.
New code = **fill per tank (capacity × fill ratio) + delegate to `PartPropulsionBuilder` grouped by (propellant, RCS), active stage only**,
then set `PropulsionFromParts` ⇒ `InvalidateStats` auto-rebuilds on drop/destruction.

**Staging (root cause of "all bunched up", added on design side)**: `DesignPartSpec.stageId` always existed, but assembler had **no entry**
and `AddPart` didn't write it ⇒ entire design stayed stage 0. Now:
- `AddPart(def, qty, stageId?)` takes stage ID, **merges only on same stage** (same def across different stages used to merge into one row, dropping together);
- `SetCurrentStage` (window "加入级" selector 0…4) + `SetPartStage` / `ShiftPartStage` (per-row `+级/−级` badges);
- `StageCount` readout; side view draws divider lines + "级 N" per stage;
- bottom thrust/TWR switched to **active stage** basis (previously included upper-stage engines).

**Tests**: module 18 tests (+3: split rows by stage, stage clamping, active-stage thrust).

| Basis | Reading |
|---|---|
| Full 11 steps | ALL GREEN: 827 / **944** / 6271, **211 warning** (= baseline) |
| Determinism / deliverable / deploy | `882BCC7F…`, repo = game dir |
| ⚠ Unverified | **Staged flight not run in-game**; cross-stage mixed propellants "two networks feeding simultaneously" only proven on code path |

### 9.6 "Launch Tells Me Thrust 0 kN" (2026-10-28 Evening, user report)

**Conclusion**: propulsion chain isn't broken — the **active stage (max stageId) lacks an ignitable set**.
Stage semantics = `0 = upper stage (burns last)`, higher numbers burn earlier; launch only counts active stage.
Common mistake: all engines in stage 0, tanks placed in stage 1 ⇒ active stage 1 has only tanks ⇒ thrust 0.

**Fix (4 pieces)**:

1. `ActiveStageReady` = active stage has **both** engines and tanks (engines only = thrust no fuel; tanks only = thrust 0);
   both `StartBuild` and `BeginLaunch` block upfront, reject reason includes **per-stage breakdown** `0:1机/1罐 · 1:0机/2罐` (`StageDiagnosis()`).
2. Window: incomplete active stage ⇒ red text at bottom of side view, `发射` button disabled with tooltip explanation; Complete state
   shows extra red hint "点「下一枚」改设计重建" (Complete cannot edit design).
3. Stage selector tooltip prints "本级：X 引擎 / Y 工质箱"; added **「反转」** button to flip all stage IDs (0 ↔ max) in one click.
4. ⚠ Reverse only flips numbers: **if engines and tanks started in different stages, they stay split after flipping** — must manually put them in the same stage.

**Criteria**: module **20 tests** (+2: incomplete active stage blocked, reverse fixes); full 11 steps ALL GREEN
(827 / **946** / 6271, **211 warning**, determinism/deliverable/deploy `3DB0A2D5…`, repo = game dir).
⚠ Staged flight still unverified in-game.

### 9.7 "Stage 1 Has Both Engines and Tanks and Still 0 kN" — Root Cause Unrelated to §9.6 (2026-10-28 Late Night)

**Not a stage-number issue.** Root cause: when previous batch switched launch propulsion to "synthesize from parts", it hit
`PartPropulsionBuilder.BuildForMapless`'s guard `if (entity.HasMap) return false;` —
and `SpaceMapGenerator.CreateStationEntity` also sets `HasMap = true` on **cabinless** launched entities (cabin box part is map carrier),
so part synthesis returned false ⇒ **zero `PropulsionData` registered** ⇒ launch gate `GetGroupPropulsionSource` was null
⇒ `F=0 kN`. **Unrelated to how the user assigned stage IDs or placed engines/tanks.**

Fix: `BuildForMapless(entity, defLookup, bool allowMapCarrier = false)`;
`LaunchService.ConfigureEntityPropulsion` and `RebuildMapless` pass `true` (those two paths have parts as propulsion authority);
default path keeps old guard (true with-map ships have propulsion on map side).

Criteria: `PartPropulsionBuilderTests` **8/8** (+2 `HasMap` regressions: default reject / explicit allow / rebuild allow);
**skipped full gate per user request**; deliverable + deploy `4B82200D…` (repo = game dir).
⚠ Last full 11-step green was `3DB0A2D5…` (before this fix); this fix only ran that module's 8 tests + deliverable check.

### 9.8 Pure-Part Mapless Launch (2026-10-28 Night, user directive: "launched rockets never have a map" + "how to launch pure-part rocket")

**Hard constraint (user verbatim)**: launched rockets **never have a map**. Landed in code:

- `LaunchFromGround` entry forces `spec.CabinType = None`;
- **Entire cabin-map branch deleted**: `CabinType == Spacecraft` block (rejected when pre-generated map missing),
  `ConfigureRocketPropulsion` (wrote virtual propulsion into `SpaceMapComp`), `FindExistingRocketMap` all deleted (no callers);
- `RocketLaunchConditions.Validate(spec, Map? rocketMap, debug)`: launch chain always passes `null`.

**Launch chain now has only one path** (same basis as working `MoonLaunchAcceptanceRunner`):

```
BuildParts(includeCabin: false)  ← 纯零件，不造舱盒
→ new SpaceEntity{HasMap=false}  → SetParts
→ PartPropulsionBuilder.BuildForMapless(entity)   ← 每 (工质,RCS) 一条网络、只算活动级；PropulsionFromParts 保持 true
→ RegisterEntity → RocketLaunchController 每步 SetBurnCommand
```

- **Fuel**: `spec.fuelAmount = Σ tank massKg` (parts authoritative); in `DesignPartAssembler`, **unspecified initial fill defaults to full**
  (`tankInitialKg <= 0` ⇒ `tankCapacityKg`), else old debug tanks spawn empty on the pad.
- **Control core mandatory** (user directive, KSP command-pod semantics): assembler `StartBuild` / `BeginLaunch` both require `control` parts ≥1,
  reject with message if missing. `CompRocketAssembler.ControlCount` / `CountInDesign(category)` expose counts.
- Dead code deleted: `ConfigureEntityPropulsion` / `ResolvePropellant` / `LogPropulsion`.

**Criteria**: build 0 error / **209 warning** (2 fewer than baseline, dead code took 2 nullable warnings with it);
module **28/28** (`RocketAssemblerTests` + `PartPropulsionBuilderTests`, incl. "missing control core blocked");
deliverable + deploy `E09D2D41…` (repo = game dir).
⚠ **Full gate not run** (user directive); **not tried in-game**.

**Next**: first pure-part launch (design needs 1 `control` part) → watch if `|v|` grows with Δv.

**Future plan logged by user (2026-10-28)**: **a mapless part deploys into a space station core module** (i.e., "part → space station",
sharing the same `ShipPartDef`/assembler as "part → rocket"; map spawns on deploy, not launch).

### 9.9 Aero Switched to Projected Profile + Assembly Axis Aligned to Nose (2026-10-28 Late Night, user "is air drag way higher than Earth?")

**Diagnosis**: atmosphere params were already right (ρ₀=1.2 / H=8000 / height 100 km ≈ Earth), but
`GetGroupAeroShape` **summed every part's CdA per axis** (4×40 tanks + 12 engines ⇒ 233 m² frontal area, true value 16 m²),
and `DefaultDragCoefficient = 1.0` (blunt plate; rockets 0.3–0.5) ⇒ drag inflated ~1 order of magnitude.

**Deeper**: `DesignPartAssembler` stacked parts along **−Y**, while nose/main thrust axis is **+Z**
(`ThrustAxis.Back` default ⇒ thrust +Z), and launch rotates +Z to local vertical ⇒ **assembled rockets flew sideways**,
presenting the 160 m² broadside. Acceptance runner stacked along Z, so it flew while the assembler couldn't.

**Fixes (3 sites)**:

1. `AeroShape.DefaultDragCoefficient` 1.0 → **0.35**;
2. `AeroDrag.EffectiveArea` quadratic norm → **analytic box projection** `Σ|n·axis|·CdA` (exact for a single box;
   old basis underestimated oblique by 42%). **This reverses old ruling D13**: D13 forbade "summing **forces** per axis";
   projected-area weighting is the right box model, premise changed from "per-part sum" to "whole-ship bounding box".
3. `GetGroupAeroShape` → **whole-ship body bounding box** (union of `positionShip ± bounds/2`), single box model;
   O(parts) but only 6 min/max per part, cheaper than before; irregular ships overestimated by AABB (user accepted).
4. `DesignPartAssembler`: stack parts along **−Z**, length maps to Z (`boundsY` → ship Z), cabin box thickness moved to Z too;
   `MultipartAcceptanceRunner` criterion y→z.

**Net effect**: frontal CdA 233 → **5.6 m²** (42×), lateral 160 → 160 (unchanged).

**Criteria**: build 0 error / 209 warning; pure math aero **30/30** (+default Cd, space diagonal √3a², box projection, stacking doesn't sum);
game module **33/33** (+2 axis tests); determinism `0F93C695…`; deliverable = deploy (repo = game dir).
⚠ Full gate not run; **not tried in-game**.

**Next**: first flight watch climb profile — if still "vertical climb eats full Δv", then discuss gravity turn (guidance law, needs user approval).

### 9.10 **First Pure-Part Mapless Orbit Achieved** (2026-10-28 23:06, user reported "awesome!")

```
23:05:14  [组装器发射] 网络=1 推力=7200kN 干重=31.80t 工质=400.00t TWR≈2.08
23:05:32  [抛级·重建] G1 池 100000.0 → 100000.0 kg｜活动级罐Σ=100000.0 kg
23:05:32  [发射] 抛级 → G2
23:06:08  [Circularize] 圆轨机动开始 r=5490km 节点ΔV=17.6 m/s
23:06:08  [Circularize] 进入圆轨 r=5490km 残差ΔV=0.2 m/s（≤阈值 10）
```

**Final pre-orbit fix round (this session)**:

1. **Force-rebuild propulsion pool after stage drop** (end of `TrySeparateStage`): each mothership entity sets `PropulsionFromParts=true` +
   `RebuildMapless`, logging `[抛级·重建] G1 池 X → Y｜活动级罐Σ=Z` reconciliation.
   Fixes "pool 2028 kg vs tank 102028 kg" divergence (upper stage full but only willing to burn 2 t).
2. **Ignition cone 10° → 25°** (`NoMapIgnitionConeCos`, only for **mapless main thrust** ignition gate; with-map exit cone stays 10°).
3. **Pre-ignition alignment** (`RocketLaunchController`): when `main thrust axis vs plan > 25°`, only set `pendingAlignDir` + `EndBurn`,
   do not send burn command; send `SetBurnCommand` once inside cone. Log `[RocketLaunch] … 预对准中：…°` (requires `DebugDetailedLaunch`).
4. **Launch-phase attitude rate 3×** (`group.attitudeRateScale`, multiplied in `AlignShipAxis`).
   Cause: during stage 1 burn, `main thrust axis vs command` hovered at 24.3–24.9°, hugging the 25° cone cap ⇒ risked cutting out anytime.
   Immediately resets to 1.0 when leaving phase (arrived/failed/lost).
5. **Audit line fix**: `实交 |Δv|=…（指令 0.000，比值 NaN）` — `dvCmd` is always 0 on launch chains that "restart burn every step";
   changed to fall back to `burnLastAppliedDv`, printing "—" when empty.

**Criteria**: 33/33 module; determinism `4ACA82BB…`; deliverable = deploy (repo = game dir); 0 error / 209 warning.

**Known leftovers (don't affect orbit)**: on the orbit-insertion frame, `[PFView·抖动] 最大帧间位移 549029 单位` (once, 0 thereafter);
`[发射] 抛级失败：single-stage` is the normal end of a 2-stage rocket; log tail `Persistent allocation … not freed`
is a Waylith shutdown warning, unrelated to this mod.

### 9.11 Vertical Phase "Accelerate Only" (2026-10-28 Late Night, user ruling A)

**Symptom**: same TWR 2.08 launch **fell back from 17.2 km** (peak r=5017.2 km), log:

```
aCmd=8.13 可用a=22.20 份额=0.366          ← 制导把油门压到 37%
[R/T/N] 实测 203.69/-0.11/-0.00 vs 指令 52.89/-0.00/-0.00   ← 指令**纯径向**，切向恒 0
```

**Root cause**: `LaunchGuidanceCore` vertical phase `radialTarget = vAscent(500)` had **cap semantics**. Radial velocity hit 500
while altitude hadn't reached `altPitchStart`(20 km) ⇒ guidance actively decelerated ⇒ gravity won ⇒ never reached 20 km ⇒ **never entered pitch-over**.

**Fix (1 line)**:

```csharp
double vRadNow = DVector3.Dot(vel, radialOut);
radialTarget = Math.Max(p.vAscent, vRadNow);   // 只许加速、不许减速
```

**Criteria**: `LaunchGuidanceCoreTests` **14/14** (+1 regression: `VerticalPhase_DoesNotCommandSlowerClimb_WhenAboveVAscent`,
at 10 km / radial 700 m/s `dvRad ≥ 0`; old code gave ≈ −200); module 33/33; determinism `41D386F9…`; deliverable = deploy.
0 error / 209 warning. ⚠ Not tried in-game.

### 9.12 Adapted Ascent Law from MechJeb + **The 10 km Spawn-Point Pitfall** (2026-10-28 Late Night)

**MechJeb skeleton** (`D:\tmp\MechJeb2\MechJeb2\MechJebModuleAscentClassicAutopilot.cs`):
① vertical phase **constant full throttle**, exit = altitude reached **OR** velocity reached (whichever first, `_actualTurnStart` latched);
② pitch-over = **open-loop pitch profile** `FPA = 90° − t^TurnShape × (90° − TurnEndAngle)` (defaults `TurnShapeExponent=0.4`,
`TurnEndAltitude=0.85×atmo`, `TurnEndAngle=0`), throttle **closed-loop to apoapsis** (`ThrottleToRaiseApoapsis`);
③ coast to apoapsis → maneuver node circularize.

**Tried & conclusion**: copying ②③ wholesale (FPA profile + apoapsis throttle) ⇒ bench **10/16 red**: MJ cuts throttle at apoapsis
and circularizes via follow-up node; bench criterion is "`|v|≈vC` within radius window" ⇒ different basis, forcing criteria change = softening tests (red line).
⇒ **Borrowed only ① + phase switch**; ②③ keep the verified velocity-target law, MJ params (0.4 / 0.85×atmo) calibrated & reserved.

**Pitfall hit (3rd fall this round)**: set `altPitchStart` to 0.05×atmo = **5 km**, while **rocket spawns at 10 km altitude**
⇒ born already inside "pitch-over", first command 35° off vertical ⇒ pre-align gate (25°) **blocked ignition for 6 s** (log
`[抛级判据] 燃烧=False` 8× in a row, `[冲量落地] |imp|=33.3` yet `|v| 513→501 差 −12`)
⇒ free-fell 5.6 km; then auto-stage triggered at 2% (counts even unburned), stage 2 600 kN / 105.8 t (**TWR 0.72**) couldn't hold.

**Fix**: `altPitchStart` **back to 0.2×atmo = 20 km (must be above spawn point)**; with vertical phase always full throttle,
pitch-over triggers on "altitude OR velocity (500) whichever first" — at full throttle, speed crosses 500 around 14 km, pitching over earlier than 20 km.

**Criteria**: guidance **16/16**, module 33/33, determinism `C3621FC2…`, deliverable = deploy; 0 error / 209 warning.
⚠ Not tried in-game.
