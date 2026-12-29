> [English Translation](#english-translation)

# 交接 · MJ 移植剩余工作总表（2026-09-22）

> **这一页是下一个会话的入口。** 用户要求"把现在移植 MJ 还剩下哪些任务详详细细记下来"。
> 写法：**先给可运行的判据（现场状态 / 怎么验），再给任务清单**。每条都标了**依据与验收**，
> 因为本会话反复出现同一个病：**结论对但仪器坏**（见 §5）。

---

## ★★★ 暂停点：2026-09-24（用户转去研究另一个技术问题，本线就此挂起）

**停在哪**：提交 `86b1e79`（EW [V7] 首片）是最后一条；**工作区干净**；闸门 10/10 绿
（0 错 / **544 警告 = 基线** / 纯 **231** / 集成 **119** / 移植 **6193** / 确定性字节一致）；**已部署**。
本地 **22 个提交未推送**（`origin/master` 之后）。

**最近 6 条提交（一条一句，按时间）**：

| 提交 | 是什么 |
|---|---|
| `4d98569` | S3 首片：降落/撞击从"只有部署、人读日志"变成机器判据 |
| `c5a7773` | 首跑修复：三个仪器 bug（取数时机 / 假绿的对跖点 / 枚举面）+ `GetPlanets()` 恒为空 |
| `e6fe92c` | 第二跑修复：判据不再依赖"网格反查"那座桥（用户判断正确：手操可用、问题在我的仪器） |
| `f8f9bdc` | 第三跑：**判据全绿**（14 用例 0 失败）+ 登记两件未定性观察 |
| `fe2df7c` | S2 收尾：三个同步跑批器收进一键入口 + 三个"永久静默"的异步件补超时 |
| `86b1e79` | **[V7] 首片**：传感器组件落地 + `DetectTech` 改成派生量（不再落盘） |

**挂起时谁在等谁**：
1. **等用户进游戏验的**：[V7] 的验收（摆空间站/验收船 ⇒ 面板与「传感器读数（[V7]…）」应显示非 0 灵敏度；
   「一键测试（全覆盖）」里 DetectTech 两条判据应 PASS）；以及 S3 新增用例下一跑是否仍全绿。
2. **两件已登记、未定性的观察**（不影响任何已通过的判据）：
   ① **地表网格方向分布异常**（`|Σû|/n ≈ 0.80`、方向只覆盖 ~54° 半角球冠）⇒ 若成立，
   `TileToFixedPosition` 的"地表距离"不是真大圆距离 ⇒ **距离门不是真 1000/525 km**（玩家侧同口径）；
   ② **"需要多少工质"两个数**（报价 52331 kg vs 实际按 54277 kg 扣，差 3.7%）⇒ 两份权威。
3. **回来时按此继续**：
   · **EW**：[V7] 剩建筑级投影（[N7]：pocket map 隐藏时 `Thing.CompTick` 不可靠那条通道）→ 然后 **[V3] 认知层**（P2）。
   · **测试面**：S3 剩余判据（交会阶梯 / 炮塔六场景 / 发射爬升）· S5 裁汰（**等"阶梯端到端台架"顶上才动**）·
     S6 卫生（资产清单三份收一份 / CI 警告门禁 / `DisableTestParallelization`）。
   · **另两条线（都没动）**：MJ 的 B2 剩余（接近段 √(2ad) / 90° 终止 / B2.5 / B2.6）· 性能待办第 26 条之后。

---

## 1. 现场状态（先对这几个数，再动手）

> ### ❌ **本节数据已于 2026-09-26 实测作废，不要用它当现场状态**
> 表里的 DLL 哈希 `98569BEA0DCA0513`、警告 557、纯 207、集成 80、移植 6179 **全部与实测不符**
> （sha256/sha1/md5 前 16 位都对不上；四个测试数也都不对）。本文档**顶部"暂停点"栏**的数据
> （544 / 231 / 119 / 6193）才与当时实测一致 —— 当时作者只更新了顶部。
> **现行现场状态以 `Final-Plan-20260926.md` 与它指向的读数为准。本节保留作证据，不要删。**

| 项 | 值 |
|---|---|
| DLL（仓库 = 游戏目录） | `98569BEA0DCA0513`（**含一个心跳探针，见 §4-⓪**） |
| 闸门 | **0 错 / 557 警告 = 基线** / 纯 **207** / 集成 80 / 移植 **6179** / 确定性字节相同 |
| 移植面（`ThirdParty/MechJebLib/`） | **35 个文件**（上游 `MechJebLib/` 的自包含闭包） |
| 上游参考克隆 | `D:\tmp\MechJeb2`（dev `c5a6d8f`）· 许可证析取 ⇒ 本项目取 **MIT** |
| 还原点 | `_backups/` 下三个（各有 `说明.md` + DLL + 全量 diff） |

**还原点**：⚠ **2026-09-22 起源码已入库**（`b7245a6 初步接入MechJeb`，216 文件，已推送 `origin/master`）
⇒ **现在可以用 `git show` / `git revert` / `git checkout <sha> -- <path>`**；下表的 `_backups/` 三个快照
**不再是唯一回退手段**，但它们记的是"那一夜那一刻"的可用状态与全量 diff，仍作对照保留
（各目录内 `说明.md` 写有覆盖回去的方法）：

```
_backups/20260921-2344-working-6E8327D75FD48BFA              ← "能交会"那一刻
_backups/20260922-0018-goal+shortcut-FDE2A212F0E504AC        ← 目的可配 + 捷径
_backups/20260922-0040-relaxed-goal+floor1-2ECEBF1E0D15CAF5  ← 判据放宽（1 km/10 m/s）
```

---

## 2. 已经做完的（**别重复劳动**）

### 2.1 数值底座 `ThirdParty/MechJebLib/`（35 文件，6179 条上游用例全绿）

`Primitives`(V3/M3/Q3/Dual/DualV3/Scale/Vec/VecOps) · `Utils`(Statics/Check/Logger/Exception/ObjectPool) ·
`Rootfinding`(Bisection/BrentRoot/Newton) · `Minimization`(BrentMin) · `TwoBody`(Shepperd/Farnocchia) ·
`Functions`(Angles/Astro/SingleImpulseHyperbolicBurn) · `Maneuvers/Simple` ·
`FunctionImpls/RealDeltaVToChangeApoapsisPrograde` · `ODE`(BS3/DP5/DP8/Tsit5/Event/Dense*) · `Interpolants`。

⚠ **两条不能碰的纪律**（README 里写得很清楚）：
- **`ODE/` 是"验收层的数值参照"，不是生产传播器**。生产权威是 `NBodyIntegrator.ThirdOrderTaylorStep`。
  **不要把移植的积分器接进物理步或规划路径**（那是"一个概念两个权威"）。
- **这些文件只能在 net48 编译**（`Functions/Angles.cs` 靠 net48 没有 `Math.Asinh` 才通得过）⇒
  **不许链进 net8 工程**；移植面的测试宿主一律是 `Source/MechJebLibTest/`。

### 2.2 计划层 / 执行器（B1 + B3 的主体）

| 已做 | 在哪 |
|---|---|
| 归属规则（`PlanOwner` + `PlanOwnerRules`） | `SpaceEntityGroup` / `PlanOwnerRules.cs` |
| 节点语义：**参考轨道**（`PlanNode.refOrbit` / `PlannedManeuver.resolvedRefOrbit`） | 本轮新增 |
| **两冲量都提交**（`Intercept` 现在排两发：起飞 + 到达刹车） | `RendezvousLadder` |
| 交会**阶梯**（九级 + 上游顺序与常数） | `RendezvousLadder.cs` |
| 12 个 `Operation*` + `TwoImpulseTransfer` + `OrbitalManeuverCalculator` 全动作 + `PhaseWindow` | `Base/Orbital/` |
| **`RendezvousGoal`（交会目的可配）**：`Precise`(1 km/10 m/s 默认) / `Combat` / `Loose` / **`PhaseSynced`** | 本轮新增 |
| **收尾捷径**（`a_full·dt ≥ 残余` ⇒ 直接抹平、退出交会） | `SpaceGameComp` |
| **~~反推着陆制导纯核~~**（`LandingGuidanceCore`）**＋ 着陆驱动（`LandingController`）** | ⛔ **已于 2026-09-22 删除**（见本文档 §1.5） |

### 1.5 ⛔ 2026-09-22 当日更正：主动自动降落**被取消**，改成"选 tile 付费降落"
用户裁定（原话）："**把主动的自动降落导航取消掉**……离天体足够接近时可以选择一个 tile 主动降落，
消耗一定的 dV，瞬间完成降落。这个 Tile 不能离 Group 太远。然后坠毁……就按坠毁来。"

- **删除**：`LandingController.cs` / `LandingGuidanceCore.cs` / 它的 6 条纯测试 / `SpawnLandingTest` + 调试动作
  （`git grep LandingController|LandingGuidanceCore|BeginLanding` **零命中**；要看旧实现从 `b7245a6` 取）。
  连带：`SpaceGameComp.GetGroupMass` 从 `internal` **收回 `private`**（当年就是为它放宽的）。
- **新增**：`Base/Orbital/LandingQuote.cs`（纯核：`Δv = |v 船 − v 落点地表|` + 距离门
  `min(1000 km, 0.35R)`）· `SpaceGameComp.TryQuoteLanding / TryLandAtTile`（校验链 → 扣料 → 消息 → 销毁）
  · `Window_LandingTarget`（选天体 + 原版点 tile + 报价）+ 编队面板「降落（选落点）」
  · 调试页签两条探针（报价 / 执行）。
- ⇒ 本文档 §3 的 ⓪（着陆控制器从未 tick）与 **N2**（着陆接助推器回收）**讨论对象已变**：
  N2 仍然有效（回收段是另一个问题），但不要再去找 `LandingController`。
- ⇒ 本文档 §3「明确不做」里"着陆我们已自写闭式"那句**仅对已成历史的闭式成立**；现在的着陆是**付费瞬间降落**。

---

## 3. 剩余任务清单（按"该不该做"排）

### ★ 2026-09-23 游戏内读数：**交会成功**（异面异轨 +800 km / 3° / 45°，`Player.log` 01:22）

```
[Guidance] Group 2 rendezvous complete (new law): dist=327m relVel=0.48 m/s｜目的=Precise(≤1000 m, ≤10 m/s)
```

15 发燃烧、总计 **1604 m/s**（平面匹配 315.7 + 霍曼 396.1 是两笔大账）；**0 异常 / 0 BLOCKED**；
DLL 自证 `构建时间=2026-09-23 01:11:59`（B5-1/3/4 的活路径改动都在里面）。
**B5 的合并无回归**：点火偏移 −23/−13/−12/−6 s，与"居中应为"差 ≤2 s（= 一个物理步的粒度）。

**⚠ 但暴露三件待修（用户 2026-09-23："先记着，不着急修"）**：

| # | 现象（日志原文） | 定性 | 修法 |
|---|---|---|---|
| **F1** | `a_cmd=8.0850 ⇒ **预计时长 0.8 s**` 而 `第1步 … **fTotal=30000**（RCS 30 kN）` ⇒ 实烧 ~14 s | ⭐ **B5-5 的"政策域泄漏"在真机上复现**：规划按主网估、执行走 RCS；而 `Δv=6.11` 正落在差域 (0.87, 6.52) 内，按 `:1690` 注释声明的一步判据**本该走主推** | 二选一：① 把 `UseRcsWithinOneStep` 实现进无 Map 选网；② 让规划器的燃时估计走"实际会用的那条网"（**MJ 的做法是只用主网**）。改完必须游戏内复验 |
| **F2** | `[燃烧·收尾] 差额只剩 0.32/0.98/0.97/0.81/0.65 m/s（< 1.0 地板）⇒ 不再发指令` ×5 | 地板**每次都砍真活儿**（残差留在轨道上累积，这轮靠 15 发才收） | 即 **N1**：判据改成"差额 < 本步可给（`a_full·dt`）"，不再依赖常数地板 |
| **F3** | `[Maneuver] G2 带角度点火：残留 8.7°/9.4°/5.4°/9.8°/9.9°` ×5 | **不是回归**：全部在 10° 主推锥**之内**（按"主推带矢量角"的设计，锥内出力方向 = 指令方向）。是**日志措辞过时**（按旧 2° 门报警） | 改成"锥内点火（正常）"，只在**锥外**才告警。⚠ 交接旧验收线"残留应 ≤2°"早于"主推带矢量角"的裁定，**已作废** |

**另外两条读数口径**（不是缺陷，记下来免得下次误读）：
· 三笔小燃烧的 `实际时长=14s appliedDv=14.6（比值 1.1358）` 里那个比值**不是交付误差** —— 同行的
  `veBurn=2846/3444/3559` ≠ 主网 4000 ⇒ 是**混网反推**；大燃烧（占预算绝大多数）的比值是 **1.0019–1.0026（0.2%）** ✓；
· 中段的 `Intercept` 环（78.7 km→…→1.4 km，`独立积分到达偏差 1.2–12.9 km`）最终收敛了，但暴露
  "计划到达点 vs 执行能到的点"不一致 与 `MatchAtClosestApproach` 的 CA ≤ 100 m 门不可达（= **N5**）。

### ★★ 2026-09-23 测试体检 + "全覆盖一键测试"路线（用户要求：裁汰冗余 / 补全框架 / 一个全覆盖入口）

**体检读数**：`Pure.Tests` 226 例 · `MechJebLibTest` **6184** 例（其中 ~5008 例是上游 `MemberData` 随机种子扫描）·
`PioneerFramework.Tests` 80 例 · 门禁 `test-all.ps1` 9 步（与 CI 的 9 条一一对应）· 游戏内跑批器 **9 个**（+ 探针若干）。

**A. 冗余（要裁的，按体量排序；⚠ 每条的"风险"要一起看）**
1. **退休连续律台架一族**（~31 例）：`RendezvousGuidanceCoreTests` 的 T1/T2/T7/T8/T9 + `TerminalCommitComparison` +
   `LadderVsLawComparison.A4_PlanLevel_CostTable`（**T8/T9/三档终端/CostTable 连断言都没有**，只有打印）。
   `Compose` 游戏侧**零调用者**；`CwRendezvousCore` / `PhaseRateFromElements` / `MaxClosablePhase` / `SelectActuator` /
   `MinFuelCostReference` 也全零调用者。
   ⚠ **风险**：T3（中推力=低推力区唯一验收）/ T5（终端仪器基准）要**改 `Skip` + 登记**而不是删；
   **T11/T12/T13/T14/T16 覆盖的是仍在玩家路径上的需求**（一圈交会 / LEO→GEO / GTO 异轨 / 死区）⇒ **必须先有替代**（见 B①）。
2. **零生产调用者的两族**：`CwRendezvousCore`（+`RendezvousGuidanceCore` 的退休函数）+ `BurnArcCompensation`
   （唯一调用者是它自己的测试）⇒ 删测试要连带决定生产文件去留（`CwRendezvousCore` 是否留作"终端温柔解"需用户裁定）。
3. **同题第二份**：`BurnRegimeTests`(5) vs `ManeuverRegimeTests`(5)（同一条 Θ 判据；`BurnRegime` 唯一调用者是 PlanEditor 的 UI 显示）；
   `NBodyTests`(2) ⊂ `GravityFieldTests`；`BurnLagHypothesisTests`(1)（负结果已被 `BurnArcExecutorBench` 三档覆盖）。
4. **纯残骸**：`Assert.True(true)` 的探针（`A4_StageBreakdown`）、`LadderVsLawComparison` 里零调用的私有 `RunLaw/RunLadder`、
   **两个死旋钮**（`TerminalUseExactLambert` 从未被任何用例设置；`MainOnly` 只经从未置真的 `MainOnlyFarField`）。

**B. 缺口（要补的，六条可执行）**
① **阶梯端到端台架**（**裁汰的前提**）：现成零件半齐（`LadderPilot` + 带队列的 `QueueBurnBench`），缺"LEO→GEO / 一圈 60° /
   GTO 异轨 / 90° 同轨"四条几何在**有界时间**内达到 **300 m / 2 m/s** 的断言 —— 有了它才能删退休台架族。
② 纯测试补 —— **✅ 已做完（2026-09-23，见下方 S4 结果与两条边界更正）**：
   `ViewFrame` 换系不变量（`ViewFrameTests` 18 例）· `CheckPlanetCollision` 接地速度分界（`IsSafeLandingSpeed` + 7 例）·
   `ShouldDropRemoteNodes` 直接断言 · `FactionResolver` 限频判据（纯谓词）· 其余两条**改为游戏内**（原因见 S4）。
③ **P1 四字段的失效点结构性测试** —— **✅ 已做完（2026-09-23，`SignalInvalidationTests` 9 例）**：
   实测**不需要反射**：无游戏时 `SignalStrength` 恰好退化为 `SignalModel.Total(burning, activePing)`
   ⇒ 读数精确可预期（静默 0 / 开机 10 / 点火 20）⇒ 直接**行为断言**"四个写入点有没有置脏"，
   比 IL 字节扫描结实（本仓 `WorldGenStepMoonTilesTests` 那种扫法已被元数据 RID 漂移咬过一次）。
   ⚠ **第四个驱动点 `SpaceEntity.InvalidateStats` 仍未覆盖**（它经 `Current.Game` 找群组，headless 是空操作
   ⇒ **观测不到，不是通过**）⇒ 归 S3/B⑥ 游戏内判据。
④ **资产清单三份收一份**（`validate_config.py` / `test-all.ps1` / `ci.yml`）+ CI 补警告门禁（当前只有本地 `-WarningDiff`）。
⑤ **测试隔离与可重复性**：`Pure.Tests`/`MechJebLibTest` 补 `DisableTestParallelization`（台架共用 `%TEMP%` 文件 + 可变静态态）；
   3 条墙钟断言（`A4_CostProbe` / `LadderVsLawComparison`）改"量级护栏 + 报告读数"防 CI 抖动假红。
⑥ **游戏内**：把现在"只有部署、没有判定"的场景接进统一框架并给判据 —— 撞击事件（接地速度分界）· 降落报价/执行
   （可落/被拒/扣料/销毁）· 交会阶梯（有界时间到达）· 炮塔六场景（命中）· 发射爬升（入轨）· 阵营解析（阈值而非纯打印）。
   **⤵ 2026-09-23 从 S4 转来三条（纯测试不可达，配方已定，别再去写替身）**：
   · **`TryQuoteLanding` 三条判据**：① **跨层错配** —— 拿月球层的 `LayerDef` 配一个地球 tile id
     （tile 索引在错层上"看起来合法"⇒ 越界检查会放行，落点会静默落到**另一个天体**上）；
     ② **tile 越界** —— `tileId = layer.TilesCount` 与 `-1`；③ **缺表面** —— 目标天体 `hasSurface=false`。
     三条都要断言"**拒绝且原因对**"（不是只看返回 false），并对同一天体断言"可落"作对照。
   · **`SpaceEntity.InvalidateStats` 那第四个失效驱动点**：游戏里真的改一次部件集，再读群组 `SignalStrength`
     看它跟不跟着变（headless 下 `Current.Game` 为空 ⇒ 那条链是空操作，**观测不到**）。
   · **`FactionResolver` 的警告真的打印**：游戏里 `Log.Messages` 可读 ⇒ 故意喂一对不存在的 id 调 `IsHostile`，
     断言日志里出现"阵营解析失败"（"限频警告 ≠ 计数"的第二条证据；注意它会让自检日志多一行）。

**C. 一键测试入口的路线（S1–S6，每阶段单独一批、各自闸门绿）**
- **S1 框架层**：新建统一判定壳——`Check(kind, label, detail)`（kind ∈ 硬指标不变量 / 值判据 / 覆盖度证据 / 负向契约）+
  `timeoutTicks` + `abortAtAnyTime` + **统一清场**（抽 `PerfAcceptanceRunner.CleanupSinceLastStageEntry`）+
  **统一日志开关保存/恢复**（现在 13+ 处场景把 `DebugDetailed*` 打开不关 ⇒ 框架层收口，顺带删无调用者的 `ToggleDetailedCombat`）
  + 结论块固定打"硬指标全 0？值判据全过？覆盖 x/y / UNCHECKED 清单"。
- **S2 统一入口**：调试页签「00 验收」加**「一键测试（全覆盖）」**：即时段同步跑完 + 异步段登记进状态机；
  `Window_PFLSelfTest` 改读框架登记表（不再硬接 `PerfAcceptanceRunner` 一份静态量）。
  ⚠ **判定词表统一**：现在四套并存（`PASS/FAIL/未覆盖/PARTIAL` ｜ `PASS/FAIL/UNCHECKED` ｜ `PASS/FAIL/SKIP` ｜ `通过/失败`），
  统一为 `PASS/FAIL/UNCOVERED/UNCHECKED/SKIP`，且**0 样本一律 UNCHECKED，绝不折算成 PASS**。
- **S3 补游戏内判据**（B⑥ 逐条接进框架）。**✅ 首片（着陆/撞击）2026-09-23 完成、⏳ 待游戏内首跑**：
  新增 `Base/Debug/LandingAcceptanceRunner.cs`（判据本体）+ 调试页签「降落/撞击·判据」（也接进「一键测试（全覆盖）」）。
  · **同步用例 8 条**：报价（近地 5000–6100 / 绕月 1050–1300 m/s，量级区间来自 `LandingQuote` 注释口径 ±10%）·
    距离门拒（对跖点，且断言**拒因是距离**）· 跨层错配拒 **+ 同层对照可落** · tile 越界拒（`TilesCount` 与 `-1`）**+ 对照** ·
    缺表面拒（本存档若没有无地表天体 ⇒ **UNCHECKED**，不折算通过）· 执行三件事（消息 + 扣料 + 销毁）。
  · **异步用例 1 条**：撞击事件（两颗探针落地后断言"着陆/坠毁各一次 + **落点经纬度那一段不同**"）。
  · **生产侧只动了三处最小件**：`ConsumeDeltaVOneShot` 返回实扣工质（原来 void ⇒ 编队一销毁"扣了多少"就无从观测）·
    `SpaceGameComp.lastLandingQuotedDeltaV/lastLandingConsumedKg` 两个读数 · `TrySpawnLandingProbeShips`/`LastImpactProbeGroups`
    给判据复用（**两处各写一份 = 两套权威**，所以是复用不是复制）。
  · ⚠ **这一片的判据自己还没被验证过**（游戏内首跑才知道：归档消息能不能查到、`[Collision]` 行格式对不对、
    Δv 区间给得准不准）⇒ 首跑若红，**先怀疑判据仪器**再怀疑产品（本库已有 6 例"失败全在仪器"的先例）。
  · ⭐ **框架侧新发现（已修 + 已防）**：`PflTestKit` 登记表**只有一个 `current` 槽位** ⇒ 异步段开着时再 `Begin`
    别的用例，异步段落地会把判据写进**别人的用例**并把它提前结算（**静默串味**）。三处处置：
    `Begin` 顶掉未结算用例时打警告 · 新增 `IsCurrent(name)` 让异步驱动方写判据前先自认 ·
    **`FullTestRunner` 把异步段挪到最后登记**。另：`PrintVerdict` 现在把未结算的异步用例标 `WAITING`（不再混进 UNCHECKED 清单）。
  · **下一步仍在本阶段**：撞击阈值边界（100 m/s 两侧已由落地速度覆盖，但"刚好 100"没造过）· 交会阶梯 · 炮塔六场景 · 发射爬升。

  ### ⭐ [V7] 首片（2026-09-24）：传感器组件落地 —— `DetectTech` 从"恒 0"变成派生量
**已提交（见下条提交记录）**，闸门 10/10 绿、已部署。做的事：
- 新增 `Components/SensorArrayComponentData.cs`（照 `HullMassComponent`/`RoomComponentData` 模板）：
  `passiveRangeMeters` / `ecmResist` / `eccmResist` → `AccumulateStats` 累加进 `ShipStats` 三个槽。
  ⚠ **刻意不声明** `activeRangeFactor`/`activeRadiation`（计划稿示例里有）：`ShipStats` 没有对应槽位，
  现在声明就是"声明了没人读"的空字段 ⇒ 主动增益归 [E2]（"看得远的代价"）那一步，到那时连槽位一起加。
- **安装点 4 处**：空间站（2000 km／抗性 1.0）· 交会验收船（1000 km／0.5）· 发射火箭（500 km）· 跳帮载具（300 km）。
  **导弹刻意不装**（导引头灵敏度是 [V3]/[E6] 的事，且弹体默认匿踪、当前不需要自己"看"）—— 显式决定，不是漏。
- ⭐ **`DetectTech` 由"序列化字段"改成"派生量"**：由各实体 `AggregatedStats` 求和，
  与 `SignalStrength` **共用同一个缓存与同一批失效点**（`derivedDirty`；四处驱动点已存在：
  `ActivePingEnabled` setter / `StartBurn` / `EndBurn` / `SpaceEntity.InvalidateStats` ⇒
  **不需要新失效点**，而且 `SignalInvalidationTests` 顺手就覆盖了它的过期风险）。
  同时**删掉它的序列化**：派生量落盘只会在读档时带出一份陈旧副本（本库反复踩的那类坑）。
  ⇒ 原登记项"`DetectTech` 往返判据空洞（无写入者）"**就此消解**：它不再需要往返（不落盘），
  改由"派生量 = 实体级求和"这条**一致性判据**守（`FrameworkSelfTest`）。
- 判据/测试：`SensorArrayComponentTests` 5 例（组件→部件→实体聚合链 · 两台阵列求和 · 纯传感器部件不被质量兜底吃掉 ·
  注册时序 · `Clone` 二进制往返）+ `FrameworkSelfTest` 的 DetectTech 项从 UNCHECKED 升级为真判据
  （一致性 = 不变量；"装了传感器 ⇒ 灵敏度 > 0"那条**从部件事实推期望**，样本是导弹时不会假红）。
- 探针：调试页签「80 调试日志」→「传感器读数（[V7]…）」：部件组件 / 实体聚合 / 编队派生 三档一屏。
- **记账**：`DetectTech` 的字段名仍不叫 `SensorTech`（同名会让类内引用类型变成字段引用 CS0119）✓ 保留那条坑记录。
- ⏳ **待游戏内验收**：摆空间站或验收船 → 看面板/探针的"灵 X km"非 0；按「一键测试（全覆盖）」应看到
  DetectTech 那两条判据 PASS（样本是导弹时只验一致性那一半，并打一行 Note 说明）。

### ⭐ 首跑（2026-09-24 用户跑「一键测试（全覆盖）」）——**异步段过了，四个仪器 bug 现形**
  日志读数：撞击事件 6/6 PASS（**G3 着陆 67.7 m/s@北纬0.0东经0.0、G4 坠毁 315.9 m/s@北纬30东经120**）
  ⇒ 归档消息可读、`[Collision]` 行格式、"落点那一段"的抠取**一次对上**；构建自证 MVID/时间对得上；0 异常。
  红色全在**我的仪器**（不是产品）——三个当场修（提交 `0a4145a`）：
  · **① 取数时机**：摆船与检查在同一拍，而 `group.localPosition` 是**每物理步**算的缓存 ⇒ 还是零向量
    ⇒ `EciToTile(0) = -1` ⇒ 报价/执行/两个对照全红成"尚未选中落点"。改用
    `CurrentOrbit.position − GetBodyWorldOffset`（**与 `TryQuoteLanding` 同一约定**，不是第二份换系）。
  · **② 假绿**：距离门两例的 PASS 是假的 —— 零向量让 `AntipodeTile` 的 argmin 退化成 tile 0，
    而 tile 0 同样"离得远"同样被拒 ⇒ 判据绿了但**没测对跖点**。现在 `AntipodeTile` 出 dot 出参，
    用例断言 **dot < −0.9**。
  · **③ 枚举面**：`GetPlanets()` 恒为空 ⇒ 缺表面用例假报"0 个天体都有地表"。改用 `GetAllBodies`
    （太阳 `hasSurface=false` 本来就在）。
  · **④ 顺手修的既有缺陷**：`GetPlanets()` 的 `ParentBodyId == -1` 过滤器与数据矛盾（地球父天体 = 太阳）
    ⇒ **永远返回空**；唯一调用者 `ViewFrame.RootPlanetId` 的兜底 `: 1` 把症状盖成了"根行星写死为 1"。
  ⭐ **两条纪律被这次首跑验证**：**(a) 每个拒绝用例配对照组** —— 若没有那两条对照，"跨层错配被拒=True"
    会被当成通过（其实那次被拒是因为 tile=-1，跟层一点关系都没有）；**(b) 读数必须无条件** ——
    PASS 的两条用例原本一个数都没留下，已让 `Announce` 连**通过判据的读数**一起打。
  **⚠ 复跑待做**：修完要再跑一次同一按钮；预期近地报价 Δv ≈ **5506 m/s**、绕月 ≈ **1172 m/s**。

  ### ⭐⭐ 第二跑（2026-09-24）：换掉"反查 tile"这条腿 —— 判据不再依赖有疑问的链路
  用户第二跑读数：撞击段仍 6/6 PASS；报价/执行 4 例红，**根因在我这边**（用户判断正确："手操可以"）。
  · **手操为什么行**：UI 的落点来自**鼠标**（`Find.WorldSelector.SelectedTile`）⇒ 只需要"网格内部自洽"，
    这条永远成立；而我的判据要"船的物理位置 ↔ 网格 tile"这条桥，**桥有问题**。
  · **桥的证据（两条）**：① 月球那次**对跖点搜索**的最小点积是 **+1.19**（全为正）—— 对"以原点为心的球面网格"
    不可能（min 应 ≈ −|c|）；地球那次是 −79.0（正常）。② 地球"船正对处"的报价距离 34.3°、而**对跖点**那次 142.2°，
    **两者之和 ≈176°≈180°** ⇒ 这是"tile 方向几乎恒定"的特征，不是"选错了格"。⇒ 两张网格至少月球那张
    **不是以原点为心**，而 `EciToTile` / `TileToFixedPosition` / RimWorld 自己的 `LongLatOf` 都隐含假设它是以原点为心。
  · **处置（判据侧）**：探针不再"事后反查"，改成**把船直接摆在指定 tile 的正上方**（tile 由
    **RimWorld 自己的 `LongLatOf` 纬度**挑赤道附近、位置走生产的 `TileToEci`）⇒ 船↔格关系由构造给出，
    报价/距离门/跨层/越界/执行五类判据**不再依赖那座桥**。老的两个手操探针按钮也一并改成"正对 tile"，
    它们原先打印的"星下点 tile="是反查来的（同样可疑）⇒ 现在是构造事实。
  · **新增判据**「星下点反查·地球/月球」：把这座桥单列，并**无条件打印网格诊断**
    （`|Σû|/n` ≈0 才是球心在原点 / `|c|` 区间 / `layer.Radius`）⇒ 红也要红得能读出原因。
  · **自己的量纲错也修了**：`AntipodeTile` 原用**未归一化**顶点做 argmin（网格尺度地球 79、月球 1.19 不同）
    ⇒ 已改为按方向归一化；"是否真选到对跖点"降为读数，异常统一由上面那条用例判定。

  ### ✅ 第三跑（2026-09-24）：**判据全绿**（14 用例：通过 11 / 失败 0 / 未覆盖 2 / UNCHECKED 1）
  · 报价：近地 **Δv=5506.6 m/s**、绕月 **1172.0 m/s**、地表距离 **0.00 m**、门 1000/525 与纯核同值 ✓
  · 距离门（对跖点拒 + 拒因是距离）· 跨层错配拒 **+ 同层对照可落** · tile 越界/未选点拒 **+ 对照可落** ·
    无地表（太阳）拒 ✓ · 执行三件事（归档消息 + 实扣 51492.4 kg ≤ 需 52331.3 + 编队销毁 + 读数=本次报价）✓
  · 撞击段 **6/6 PASS**（G3 着陆 67.7 m/s@北纬0东经0、G4 坠毁 315.9 m/s@北纬30东经120）✓
  · "未覆盖 2" 是设计使然：一条是"未覆盖项登记"用例本身，一条是 `可见性四字段`（**场景里没有活动编队**
    ⇒ 0 样本 ⇒ UNCHECKED，不是通过）。想让后者不再 UNCHECKED：先摆一条船再按这个按钮。
  **⚠ 两件已登记、未定性的观察**（都不是这条链上的失败）：
  ① **网格方向分布异常**：`|Σû|/n = 0.7955（地球）/ 0.7980（月球）`（球心在原点应 ≈0）、
     `dot(û,û₀)` 只到 0.53（≈58°）⇒ 两张网格的 tile 方向都只覆盖一个 **~54° 半角的球冠**，
     且两层的帽半角几乎一样（54° vs 53°）⇒ 系统性、共享的成因。**含义**：若成立，`TileToFixedPosition`
     的"地表距离"就不是真大圆距离 ⇒ **距离门不是真 1000 km / 525 km**（玩家侧也会被同一个口径影响）。
     但**所有已通过的自洽判据不受影响**（船与格用的是同一套口径 ✓）。已加三行读数判性质：
     "近 û₀ 的 tile 数"（退化成同方向 vs 帽状分布）+ "游戏自己的纬度覆盖范围" + 帽轴方向 ⇒ 下一跑可定性。
  ② **"需要多少工质"有两个数**：`TryQuoteLanding` 的 `est.RequiredPropellant` = 52331.3 kg（火箭估算），
     而 `ConsumeDeltaVOneShot` 实算的 `dm` = 54277.0 kg（`m0(1−e^(−Δv/ve_eff))`）—— 差 3.7%。
     两个都是"需"，玩家消息用前者、扣除按后者 ⇒ **两份权威**。已登记（本次不动）。
- **S4 补纯测试**（B②③）。**✅ 2026-09-23 完成**：新增 `ViewFrameTests`(18) · `SignalInvalidationTests`(9) ·
  `FactionResolverTests`(3) · `LandingSpeedBoundaryTests`(7) · `ShouldDropRemoteNodes`(1)，集成 80 → **110**、纯 223 → **231**。
  **两条边界与两处更正（都必须带走）**：
  · **①测试宿主边界：`Verse.Log` 不可写、`Find.FactionManager` 不可读** —— `Log.Warning` 必抛 ECall
    （`UnityEngine.StackTraceUtility.ExtractStackTrace`），`Find.FactionManager` 无游戏时**自己抛 NRE**
    （不是返回 null ⇒ `Find.FactionManager?.X` 这种 `?.` 写法在无游戏下**不成立**）。
    ⇒ **判定：凡是要打日志 / 要 `Find` 的生产路径一律不可 headless 驱动**，走游戏内判据，不许自造替身。
  · **②我原先那句"`TryQuoteLanding` 的三条纯判据"是过度声明**：tile 越界要 `layer.TilesCount`、
    缺表面要 `body.hasSurface`，值只存在于游戏对象上 —— "纯化"只能靠自造替身，**那测的是副本不是生产件**
    ⇒ 三条整体改为**游戏内**（配方见下 S3）。
  · **顺带真 bug（已修）**：`FactionResolver` 的限频哨兵 `int.MinValue` 参与减法 ⇒ **整型溢出** ⇒
    判据恒假 ⇒ **那条"限频 Log.Warning"从第一次调用起就没打印过**（`UnresolvedCount` 照常累计、
    `LogProbe` 照常显示，只有日志行是空的 ⇒ **单看日志会得"没有解析失败"的结论**）。
    修法 = 哨兵显式判（`ShouldWarn`，纯谓词，已被 3 例钉住）。
  · **③`ViewFrame` 的旋转从 `Quaternion.AngleAxis` 改调 `SurfaceFrame.EciToFixed`**：两者算式逐项相同，
    但原来"视图旋转"与"固连↔ECI 冻结约定"是**两份实现**（本类注释里那句"互逆"只能靠巧合成立）
    ⇒ 改后互逆是**结构性事实**，且免掉一处 ECall（这正是它此前零覆盖的原因）。
- **S2 剩余（2026-09-24 完成）**：统一入口再收三件 ——
  · **三个同步跑批器收进「一键测试（全覆盖）」**：适配层一键验收 / 计划编辑器验收（**会顺手打开规划器窗口**）/
    星座自检。做法 = 薄壳 `SyncBattery`：**不复制判据**，只读各自新增的 `LastChecks/LastFailures` 计数；
    **0 判据 ⇒ UNCHECKED**（跑批器没起来不许冒充通过）；适配层那段**收工清场**（它铺 4 个编队且自己不清），
    星座自检自带清场 ⇒ 不重复收。
  · **给三个会"永久静默"的异步件补了超时**（`LiveBurn` / 燃烧 A-B / 相位三点）：原来"等一个永不到来的条件"
    没有任何出口 ⇒ 点火没发生或燃烧被中止时**一个字都不打**。现在等满 60,000 真实 tick（1× ≈17 分钟、
    3× ≈5.6 分钟）就出 **UNCOVERED** 一行并写清在等什么（燃烧 A/B 还会按**已捕获**的手臂照常出汇总矩阵）✓
    （`BurnArchitectureTest` 本来就有阶段超时 ✓）。
  · **四个长耗时燃烧场景不进一键流程**（要等真实燃烧几分钟）⇒ 在"未覆盖项登记"里点名 + 提示按各自按钮，
    并注明"它们现在都有超时、不会再永久静默"。
  ⚠ 判定词表与 `Case`/`Kind` 不变；单槽位纪律（异步段最后登记）继续有效。
- **S5 裁汰 = 归档而非删除**（**用户 2026-09-23 裁定**："不用的代码放到一个文件夹里"）：
  **`Source/Deprecated/`**（+ 其 `README.md` 是章程与台账）。机制：`Source/` 下**没有任何工程做跨目录通配**
  ⇒ 在 `Source/` 直建目录就**等于"留盘不编译"**，不用改任何 csproj；恢复 = 搬回原目录。
  **铁律：先有替代再搬**（尤其 T11/T12/T13/T14/T16 覆盖的仍是玩家路径需求 ⇒ 等"阶梯端到端台架"顶上再搬）。
  ⚠ 两条边界：别搬**被显式 `<Compile Include>` 链接的生产文件**（会断链）；别搬**还有活调用者**的（判据 = 零生产调用者）。
  **已搬（2026-09-23）**：`NBodyTests.cs`（2 例全被 `GravityFieldTests` 覆盖）·
  `A4_StageBreakdown.cs`（只 `Assert.True(true)` 的探针）· `TerminalCommitComparison.cs`（测已退休的终端三档，
  唯一断言是仪器自证）⇒ 用例数 **纯 226→223、移植 6194→6193**，闸门 9/9 全绿 ✓
- **S6 卫生**（B④⑤ + 修 `PerfAcceptanceRunner` 的 1/7 文案漂移与两段重复 if、`性能优化待办` 的 5 阶段表）。

**当前进度**：体检完成（本页）；**下一步 = S1**。

---

### ★★★ B5 — 台架补建模（§2.6 的 17 项）**→ 已完成（见下节进度）**

> **2026-09-23 进度：B5-1 ✅ / B5-3 ✅ / B5-4 ✅（提交 `dcee32c` / `8851d66` / 待记）**
> **① B5-1**：新增 `Base/Orbital/BurnExecutorPolicy.cs`（执行器政策的唯一权威）：执行器选择（阈值唯一常量
>   `RcsFineDvWindowSeconds`，此前**三份口径**）· 原子烧门 · 燃时口径 · **收尾偏移 `ΔT/2`（级联的量级）**
>   · `实交/指令` 的**读数口径**（并把"比值<1 的非物理来路"钉进测试）。
>   量化游戏实测：`dv=6.09 / aMain=8.0849 / aRcs=0.4356` ⇒ 计划 **0.75 s** vs 实烧 **13.98 s**（**18.6×**）、
>   收尾偏离节点 **+6.6 s**。收敛一份：`RendezvousGuidanceCore.SelectActuator` **转发**到它（不另立枚举）。
> **② B5-3 队列整体**：四条队列判据收进政策件（引导让位 / 预点火窗 / **居中点火** / MJ 反打转 /
>   撤回旧计划）并把游戏侧**四处内联算式改调它**（`SpaceGameComp:2717/2607/3775/3207`，逐位同算式）；
>   台架新增 `QueueBurnBenchTests`（**真的带队列**：队列状态在台架、判据全调政策件、冲量下一步首才并入）
>   —— 7 条用例：顺序且**永不重叠**（原子）· 居中点火 · **过期节点不超时照点** · 反打转只在停下尺度内删 ·
>   撤回过期计划 · 让位 · 预点火窗两侧。
> **③ B5-4 三个 dt**：政策件给出"周期到点 = `now − 上次 ≥ 周期`（不是取模）"与"一个控制周期有几个物理步"
>   （Normal 2 s/10 s ⇒ 5、Fast 16 s/10 s ⇒ **1**、Combat 1÷30 s ⇒ 300）。
>   ⭐ **实测否掉了一条计划稿里的假设**（登记）：台架 `ClockGranularityBenchTests` 量出
>   **单发燃烧的收手残差对物理步不敏感**——活差额律每拍重测差额、按比例油门恰好交到它，四档
>   （1÷30 / 2 / 5 / 16 s）的收手残差**都落在地板 1e-3 上**、交付量都 ≈ 计划（±5%）
>   ⇒ **dt 的影响不在"一发烧得准不准"，而在外环**：① 执行延迟占控制周期的比例 =
>   `dt / 控制周期` = Combat **0.33%** / Normal **20%** / Fast **160%**（>100% ⇒ 外环永远在追一拍前的
>   状态）；② 一步的粒度 `a·dt`（Fast 是 Normal 的 8 倍）。⇒ 别再拿 dt 去解释单发精度。
>
> **仍剩（B5-5 已全部落地，见下）**：
>
> ---
> ### ✅ 2026-09-23 B5-5 收尾（四项全落地）
> **① 台架独有旋钮裁决**：裁决表钉在 `RendezvousFlightSim.InPlaneRendezvousPilot` 的字段区
> （逐旋钮：域 / 裁定）。结论：`TerminalHandoff` / `TerminalSlide*` / `TerminalUseExactLambert` /
> `AdaptiveCap*` / `ShapeFirstLadder` / `ModelSafetyClip` / `ActuatorDeadband` 等**游戏永不采用**
> （属于已退休的连续律）⇒ **不建模进游戏**，台架侧只作"重跑历史读数"用、**不得当作游戏行为的参照**；
> `MainOnly` 是探针不是政策（保留）；`TerminalStallFraction` **已删**（只声明、无任何使用 = 死字段）。
> **② 两份逐字重复的 plant 收敛**：新增 `TestPlants`（唯一一份中推力船）；
> `RendezvousGuidanceCoreTests.MidThrustShip` 与 `TerminalCommitComparison.T5Ship` 改为**转发** ⇒ 零行为变化。
> **③ 选网规则的裁决 —— ⚠ 更正我上一轮的登记**（原写"两处内联选网规则改调政策件"）：**查清了，它们不是同一政策**，
> 不能合并：`SpaceGameComp:3611` 是**引导修正分发**（`aRcs×15 s`，服务"免对准 + 冻结时间可控"），
> 而 `:1690-1694` 的注释声明的是**逐步执行**判据（`aRcs·dt`，理由是"RCS 一步只给 `aRcs·dt`，
> 大活交给它会烧很多步、错过节点"——注释自己就写着*"不能用旧制导那句 aRcs×15s"*）。
> **⭐ 并查出一处注释↔代码不一致**：`:1675-1708` 的实现里**根本没有 `dv` 比较**（只有燃料/对准分支）
> ⇒ 那条一步判据**没实现**。政策件已给出它的可测形式 `UseRcsWithinOneStep`，并把**差域**量出来：
> `(aRcs·dt, aRcs·15 s)` = **(0.87, 6.52) m/s**（m≈69 t、dt=2 s）——**实测那组 `Δv=6.09` 正落在差域里**：
> 按一步判据本该走**主推**（燃时 = 估算 0.75 s）⇒ **18.6 倍失配与随后的级联根本不会发生**。
> ⇒ **"小 Δv 失配"是一条政策域泄漏（分发规则漏进了逐步执行），不是物理**。
> ⚠ 修它 = 动活路径（烧的执行）⇒ **未动**，留给有游戏内复验条件的一轮。
> **④ `0.481` 的复现 —— 结论是"边界"而不是"复现"**（诚实登记）：把已建模的政策全摆上，
> `实交/指令` 只可能落在 **收尾窗 `(n−1)/n` = 0.8**（dt=2 s / 控制 10 s ⇒ 窗内 5 步）与 **内部窗 1.0** 之间
> ⇒ **游戏读数 0.481 落在这个范围之外** ⇒ 它**不可能由这条链单独产生**，仍有未建模来路
> （候选：活差额靶路径的逐拍重发 × `burnThrottleCap` 的"差额即计数"、或诊断口径与重发的交互）。
> 该包络已写成**护栏用例**（`SmallDvMismatchBenchTests`）：将来谁把下界压到 0.8 以下，它会红。
> **本轮还更正了自己两处错**：`BurnEndOffsetFromNode` 第一版写成 `ΔT/2`（**错**：点火按估的燃时居中、
> 燃烧按真的燃时走 ⇒ **整个 ΔT 堆在收尾**）；以及台架里拿"瞬时速度 vs 靶"当误差（律控制的是
> "把当前状态推进到 UT 时的速度"）。两处都由"把数字推过一遍"逮住。

**动机**：本会话所有"治了又回"的坑，**根因都是台架没建游戏侧的执行器政策**：
地面板的模型比真代码"干净"，于是台架上收敛、游戏里不收敛，而我每次都只能靠"看日志猜"。

**优先级最高的四项**（计划稿 §B5 原定）：
1. **原子烧**（游戏侧 `StartBurn` 是原子脉冲，台架是每步节流）；
2. **三个 dt**（物理步 / 控制周期 / 重规划周期，现在是同一个数）；
3. **一步延迟**（冲量在**下一物理步首**才并入速度 —— 本会话反复撞到的那个半拍）；
4. **队列整体**（多条目 / 抢占 / 撤回）。

**纪律（已有，重申）**：

> **落地段里凡是在律之外改写指令的环节（死区 / 安全裁剪 / 执行器选择 / 圆轨退出 / 队列让位），台架必须有对应建模。**

**验收**：台架的读数与游戏内**同场景**读数在同一个量级内（本会话的"实交/指令 = 0.481"这类
口径分歧**必须先在台架上复现**，否则永远分不清是模型错还是实现错）。

---

### ★★ B2 — 执行器区制化（**部分已做，剩下这几条**）

| # | 事项 | 现状 | 依据 / 验收 |
|---|---|---|---|
| **B2.1** | 显式区制判据入计划层（Θ、α） | ✅ **已做**（`ManeuverRegime`） | — |
| **B2.2** | 准脉冲执行器 = 居中点火 + **MJ 节点语义** + **90° 终止** | 居中 ✅ / 节点语义（参考轨道）✅ 本轮 / **90° 终止** ❌ **仍是地板+反向** | 上游 `ShouldTerminateStock`：`AngleFromNode() ≥ π/2` |
| **B2.3** | 连续执行器 = "提交的解 + 按时间取方向" | 部分（`burnThrottleCap` 是需求推油门） | 显式化为**燃烧弧**概念后，Θ>0.2 时方向律才正确 |
| **B2.4** | 大半径差走**两冲量转移**（霍曼 + **相位窗口**） | 阶梯的 `Hohmann` 级已做 | 缺口只在**相位窗口**（§B2.4 详述） |
| **B2.5** | η 限权改为**燃烧扫过角**限 | ❌ | 判据 = T9 脉冲集中度 ≥95% 且低推力区不回归 |
| **B2.6** | **面外：大 Δi 走脉冲平面改变**，并与转移远地点合并 | ❌ | 我们面外通道是谐波式 `~2v_c·Δi`，脉冲式 `v·Δi` ⇒ **约 2 倍**；MJ 因 `relInc<0.05°` 门与 `nrev=0` **从不合并**（LEO→GTO 差 **4.8×**） |
| **B2.7** | **接近模式改逐轴 `√(2·a_可用·d)` 滑翔律** | ❌ | 我们现在是 `tof = max(dist/50,1)` —— **与 MJ 轨道段那个 `Distance/100` 是同一种非物理固定时间常数**；而 MJ 的**对接段**反而做对了。**我们抄了它的缺陷、漏了它做对的那段** |

---

### ★ B4 — 认知层接线（视野/电子战 P2）

**硬约束**：**planner 的输入类型不得是真值**（设计稿 C4 探针"决策不读真值"的意义所在）。
MJ 是对着 `Vessel.patchedConicSolver` **直读真值**的 —— **这一条我们与 MJ 分道扬镳**。
输入类型定成 `Contact`（`Base/Game/ContactCore.cs` 已存在，P1 已落地）。

⚠ **`Contact` 是玩家可见真值**（`IsStealth=false` 的组）。⇒ 电子战一上，**阶梯的输入必须整体换成 `Contact`**，
否则匿踪对它**静默无效**（它会照旧看见真值）。**这是接线时的第一件事。**

---

### ★ 本轮新产生的、还没做的（**不在原计划里**）

| # | 事项 | 为什么 | 验收 / 备注 |
|---|---|---|---|
| **N1** | **`[燃烧·收尾]` 判据改成"这一步能不能烧掉"** | 现在是"差额 < 地板（1.0）就停手"。地板**已经改过两次**（5.0 砍真活儿 → 1.0 绕过）。**形式上仍不对**：只要地板是常数，它总会在某个推力档砍到真活儿 | 改成 `差额 < 本步可给(a_full·dt)` ⇒ **不再依赖推力档**；低推力/高推力同一套判据 |
| **N2** | **着陆接助推器回收** | `RocketBoosterReturnUtility` 现在只**生成 skyfaller**（定时落下，**无任何着陆计算**）；`LandingController` 的载体是**空间编队**（有轨道/引擎/工质）——**两者不是同一个对象**，硬接会把那条**能用的**回收路径弄坏 | 正确做法：返回段**保持为空间实体**走反推，落进大气/贴地后**再转成 skyfaller 交接**。属**结构改动** |
| **N3** | **`EstimateMainAcceleration` 的 NoMap 坑** | 它名义上减 RCS，但底下走 `GetLinkedMapComp()`，而**无 Map 船返回 null ⇒ 减不掉** ⇒ 口径名义/实际不符 | 要么修实现（走 `IPropulsionSource`），要么改名。⚠ 别在需要"全推力"处误用它 |
| **N4** | **`PhaseSynced` 只落了接口** | 判据已实现（Δa + 相对速度 + 相位差）且**缺参保守返回 false**；但**没有场景/UI 去设它** | 要真正用起来需：一条设置路径（UI 或场景）+ 一个验收场景 |
| **N5** | **`MatchAtClosestApproach` 的行为边界** | 本会话它从未被选中过（门要 `CA ≤ 100 m`，而实测最小 4–11 km） | 要么改门、要么承认它在 PFL 几何下不可达并登记 |

---

### ⛔ 明确**不做**的（省得下一个会话再想）

| 不取 | 原因 |
|---|---|
| `Maneuvers/` 除 `Simple.cs`、`PSG/`、`Utils/AutoDiff.cs` | 依赖 vendored **alglib**（另有许可证）；计划是用"网格扫描 + Brent"换掉 `minbleic` |
| `HoverslamSimulation/`、`FuelFlowSimulation/`、`Control/` | 宿主/着陆/上升相关，**且着陆我们已自写闭式**（`LandingGuidanceCore`） |
| `OrbitPool` / `PatchedConics` / `SOI_intercept` | 上游全库**零调用者**的死代码 |
| `Primitives/H1 H3 HBase Hn` | 只被 `FuelFlowSimulation` 与彼此引用 |
| MJ 的 **1° 硬对准门 + 无超时** | MJ 会停在节点上**永不点火、永不中止**；我们按主推锥窗分级（本会话已定） |
| MJ 的 **90° 旋转终止**用在**长燃烧区** | Θ≫1 时是最坏选择；短燃烧区可保留（见 B2.2） |
| 每帧全量 `VesselState` 重析 | 我们有更便宜的聚合 + `statsDirty` 失效 |

---

## 4. 挂起中的具体现场（下一个会话接手时先看这些）

### ⓪ **着陆控制器从未 tick（本轮最新状态，未解答）**

证据链（**三条都在日志里**）：
```
[着陆] LandingController 已实例化（GameComponent 注册成功）   ← 组件在
[着陆] 开始反推着陆：group=1 body=1（任务队列长度=1）          ← 任务入队了
（然后：没有任何 [着陆·诊断] / [着陆·心跳] / [着陆] 控制器异常）
```

⇒ 已部署一个**心跳**（`[着陆·心跳] tick=N 任务数=n 组件在=…`，每 120 tick 无条件），
但**还没跑过**。三种可能，各有硬判据：

| 心跳 | 任务数 | 结论 | 下一步 |
|---|---|---|---|
| 有 | 恒 1 | tick 在跑，某个 exit 拦住 | 逐个 exit 加原因（现在只剩 4 个静默出口） |
| 有 | 恒 **0** | **两个实例**：`BeginLanding` 加到 A、tick 跑在 B | 查 RimWorld 组件重复实例化 |
| **无** | — | tick 真没被调 | 回到组件注册（那时有"构造打了、tick 没打"的硬证据） |

**⚠ 我此前的推断是错的**（我写"组件没注册"，而它明明注册了）——**"没日志"不能反过来当证据**。
这就是本会话咬了我两次的那个形状。

### ① 交会收尾（**本会话最后状态**）

- **高推力档**：`[Guidance·捷径]` 已生效（曾报 `dist=6972 m`，**那是漏了条件①**，已补 ⇒ 现在应 ≤1 km）；
- **低推力档**：船到 **1199–1271 m / 12 m/s**，被 `[燃烧·收尾]` 地板（当时 5.0）拦住；地板已降到 1.0，**未复测**；
- **待验**：`Done` 是否出现、`完成日志里的 dist/relVel` 是多少。

### ② 机动手册里那两条"未生效"的改动

- `MaxClosingSpeed`：**已还原上游 100**（30 会把拦截飞时推过一整个周期 ⇒ Lambert 绕圈解 ⇒ `到达冲量 7699 m/s` ⇒ `BLOCKED`）；
- 平面迟滞 `PlaneSettledDeg`：**已撤**（我把条件写反了，两条用例当场变红）。

---

## 5. 纪律（本会话被咬出来的，按重要度排）

1. **「没日志」不是证据**。要么给无条件读数，要么别下结论。本会话两次被它咬（组件注册、探针被条件包着）。
2. **别在基干之外改阈值/加门**。本会话 `MaxClosingSpeed=30` 一次就把**远场拦截**弄坏了。
   判定法：改动分「修」（有实测失败逼出来）与「偏离」（在上游口径之外动阈值）——**偏离默认不做**。
3. **读数必须无条件**。把探针放在 `if (成功) {}` 里，失败时就**完全沉默**，而沉默会被读成"没问题"。
4. **判据要可判定，不要"看起来合理"**。`v²/(2·aMax)` 看着合理，**错了**（差 2 倍）；`v²/(2·(aMax−g))` 才是对的。
5. **闭环状态必须显式**（`LandingGuidanceCore.State`）。把它做成"每步重算的无状态函数"时，
   "已经点火"这件事会被下一步重新判掉（实测：引擎自己关、速度冻住、一路降到 −210 km）。
6. **改一处记得改它的所有消费点**。本轮 `RendezvousGoal` 加相位后，"完成判据"必须走**统一求值口**，
   否则相位差在完成判据与捷径里各拼一次 ⇒ 两套口径。

---

## English Translation

# Handoff · MJ Port Remaining Work Master List (2026-09-22)

> **This page is the entry point for the next session.** User asked to "record in full detail every task remaining in the MJ port."
> Style: **runnable criteria first (live state / how to verify), then the task list**. Every item notes **basis and acceptance**,
> because this session repeatedly suffered the same disease: **right conclusion, broken instrument** (see §5).

---

## ★★★ Pause Point: 2026-09-24 (user moved to research another technical problem; this line is paused here)

**Where it stopped**: commit `86b1e79` (EW [V7] first slice) is latest; **working tree clean**; gate 10/10 green
(0 errors / **544 warnings = baseline** / pure **231** / integration **119** / port **6193** / deterministic byte-identical); **deployed**.
**22 local commits unpushed** (ahead of `origin/master`).

**Last 6 commits (one sentence each, chronological)**:

| Commit | What it is |
|---|---|
| `4d98569` | S3 first slice: landing/impact turned from "deploy only, human reads log" into machine criteria |
| `c5a7773` | First-run fix: three instrument bugs (read timing / false-green antipode / enumeration surface) + `GetPlanets()` always empty |
| `e6fe92c` | Second-run fix: criteria no longer depend on the "grid reverse-lookup" bridge (user was right: manual control worked, bug was in my instrument) |
| `f8f9bdc` | Third run: **all criteria green** (14 cases, 0 failures) + registered two uncharacterized observations |
| `fe2df7c` | S2 wrap-up: three sync runners merged into one-click entry + timeouts added to three "silently forever" async runners |
| `86b1e79` | **[V7] first slice**: sensor component landed + `DetectTech` turned into derived quantity (no longer serialized) |

**Who is waiting on whom at pause**:
1. **Waiting on user in-game verification**: [V7] acceptance (place station/acceptance ship ⇒ panel and「传感器读数（[V7]…）」should show non-zero sensitivity;
   both DetectTech criteria in「一键测试（全覆盖）」should PASS); and whether new S3 cases stay green next run.
2. **Two registered, uncharacterized observations** (affect no passing criteria):
   ① **Surface grid direction distribution anomaly** (`|Σû|/n ≈ 0.80`, directions cover only ~54° half-angle spherical cap) ⇒ if true,
   `TileToFixedPosition`'s "surface distance" isn't true great-circle distance ⇒ **distance gate isn't true 1000/525 km** (same convention player-side);
   ② **Two numbers for "propellant needed"** (quote 52331 kg vs actual deducted from 54277 kg, 3.7% diff) ⇒ two authorities.
3. **Resume order on return**:
   · **EW**: [V7] remaining building-level projection ([N7]: channel where `Thing.CompTick` is unreliable while pocket map is hidden) → then **[V3] perception layer** (P2).
   · **Test surface**: remaining S3 criteria (rendezvous ladder / turret six scenarios / launch ascent) · S5 retirement (**wait until "ladder end-to-end bench" covers it**) ·
     S6 hygiene (merge three asset lists into one / CI warning gate / `DisableTestParallelization`).
   · **Two other untouched lines**: remaining MJ B2 (approach √(2ad) / 90° cutoff / B2.5 / B2.6) · perf todo item 26 onward.

---

## 1. Live State (check these numbers before touching anything)

> ### ❌ **This section's data was measured obsolete on 2026-09-26; do not use it as live state**
> Table values DLL hash `98569BEA0DCA0513`, warnings 557, pure 207, integration 80, port 6179 **all mismatch actual readings**
> (sha256/sha1/md5 first 16 chars don't match; all four test counts wrong too). The **top "Pause Point" banner** numbers
> (544 / 231 / 119 / 6193) matched actual readings back then — the author only updated the top.
> **Current live state defers to `Final-Plan-20260926.md` and its referenced readings. Kept as evidence; do not delete.**

| Item | Value |
|---|---|
| DLL (repo = game dir) | `98569BEA0DCA0513` (**contains a heartbeat probe, see §4-⓪**) |
| Gate | **0 errors / 557 warnings = baseline** / pure **207** / integration 80 / port **6179** / deterministic byte-identical |
| Ported surface (`ThirdParty/MechJebLib/`) | **35 files** (self-contained closure of upstream `MechJebLib/`) |
| Upstream reference clone | `D:\tmp\MechJeb2` (dev `c5a6d8f`) · license disjunction ⇒ this project takes **MIT** |
| Restore points | Three under `_backups/` (each has `说明.md` + DLL + full diff) |

**Restore points**: ⚠ **Since 2026-09-22 source is in git** (`b7245a6 初步接入MechJeb`, 216 files, pushed to `origin/master`)
⇒ **can now use `git show` / `git revert` / `git checkout <sha> -- <path>`**; the three `_backups/` snapshots below
**are no longer the only rollback**, but record the working state and full diff of "that night, that moment" and are kept for comparison
(each directory's `说明.md` documents how to copy back):

```
_backups/20260921-2344-working-6E8327D75FD48BFA              ← "能交会"那一刻
_backups/20260922-0018-goal+shortcut-FDE2A212F0E504AC        ← 目的可配 + 捷径
_backups/20260922-0040-relaxed-goal+floor1-2ECEBF1E0D15CAF5  ← 判据放宽（1 km/10 m/s）
```

---

## 2. Already Done (**do not duplicate work**)

### 2.1 Numerical Foundation `ThirdParty/MechJebLib/` (35 files, 6179 upstream cases green)

`Primitives`(V3/M3/Q3/Dual/DualV3/Scale/Vec/VecOps) · `Utils`(Statics/Check/Logger/Exception/ObjectPool) ·
`Rootfinding`(Bisection/BrentRoot/Newton) · `Minimization`(BrentMin) · `TwoBody`(Shepperd/Farnocchia) ·
`Functions`(Angles/Astro/SingleImpulseHyperbolicBurn) · `Maneuvers/Simple` ·
`FunctionImpls/RealDeltaVToChangeApoapsisPrograde` · `ODE`(BS3/DP5/DP8/Tsit5/Event/Dense*) · `Interpolants`.

⚠ **Two untouchable rules** (clearly stated in README):
- **`ODE/` is "numerical reference for the acceptance layer," not the production propagator**. Production authority is `NBodyIntegrator.ThirdOrderTaylorStep`.
  **Do not wire ported integrators into the physics step or planning path** (that would be "two authorities for one concept").
- **These files only compile on net48** (`Functions/Angles.cs` relies on net48 lacking `Math.Asinh`) ⇒
  **never link into net8 projects**; test host for the ported surface is always `Source/MechJebLibTest/`.

### 2.2 Planning Layer / Executor (bulk of B1 + B3)

| Done | Where |
|---|---|
| Ownership rules (`PlanOwner` + `PlanOwnerRules`) | `SpaceEntityGroup` / `PlanOwnerRules.cs` |
| Node semantics: **reference orbit** (`PlanNode.refOrbit` / `PlannedManeuver.resolvedRefOrbit`) | Added this round |
| **Submit both impulses** (`Intercept` now queues two: departure + arrival braking) | `RendezvousLadder` |
| Rendezvous **ladder** (nine rungs + upstream order & constants) | `RendezvousLadder.cs` |
| 12 `Operation*` + `TwoImpulseTransfer` + full `OrbitalManeuverCalculator` actions + `PhaseWindow` | `Base/Orbital/` |
| **`RendezvousGoal` (configurable rendezvous goal)**: `Precise`(1 km/10 m/s default) / `Combat` / `Loose` / **`PhaseSynced`** | Added this round |
| **Terminal shortcut** (`a_full·dt ≥ residual` ⇒ zero out directly and exit rendezvous) | `SpaceGameComp` |
| **~~Retro-landing guidance pure core~~** (`LandingGuidanceCore`) **+ landing driver (`LandingController`)** | ⛔ **Deleted 2026-09-22** (see §1.5) |

### 1.5 ⛔ Same-Day Correction 2026-09-22: Active Auto-Landing **Cancelled**, Replaced by "Pick Tile & Pay to Land"
User ruling (verbatim): "**Cancel active auto-landing navigation**… when close enough to a body, pick a tile to actively land,
spend some dV, finish landing instantly. The Tile cannot be too far from the Group. And crashing… just treat it as a crash."

- **Deleted**: `LandingController.cs` / `LandingGuidanceCore.cs` / its 6 pure tests / `SpawnLandingTest` + debug actions
  (`git grep LandingController|LandingGuidanceCore|BeginLanding` **zero hits**; retrieve old implementation from `b7245a6`).
  Related: `SpaceGameComp.GetGroupMass` reverted from `internal` **back to `private`** (was widened solely for it).
- **Added**: `Base/Orbital/LandingQuote.cs` (pure core: `Δv = |vShip − vTargetSurface|` + distance gate
  `min(1000 km, 0.35R)`) · `SpaceGameComp.TryQuoteLanding / TryLandAtTile` (validation chain → deduct propellant → message → destroy)
  · `Window_LandingTarget` (pick body + vanilla click tile + quote) + group panel「降落（选落点）」
  · Two debug-tab probes (quote / execute).
- ⇒ §3's ⓪ (landing controller never ticked) and **N2** (wire landing to booster recovery) **now refer to a changed target**:
  N2 still applies (return leg is a separate problem), just don't look for `LandingController`.
- ⇒ In §3 "Explicitly Not Doing", "we already wrote our own closed-form landing" **only applied to the now-historical closed-form**; landing today is **paid instant landing**.

---

## 3. Remaining Tasks List (ordered by "should we do it")

### ★ 2026-09-23 In-Game Reading: **Rendezvous Succeeded** (non-coplanar different orbit +800 km / 3° / 45°, `Player.log` 01:22)

```
[Guidance] Group 2 rendezvous complete (new law): dist=327m relVel=0.48 m/s｜目的=Precise(≤1000 m, ≤10 m/s)
```

15 burns, **1604 m/s** total (plane match 315.7 + Hohmann 396.1 were the two big bills); **0 exceptions / 0 BLOCKED**;
DLL self-proof `构建时间=2026-09-23 01:11:59` (live-path changes from B5-1/3/4 are in it).
**No regression from B5 merge**: ignition offsets −23/−13/−12/−6 s, within ≤2 s of "centered expected" (= 1 physics-step granularity).

**⚠ Exposed three pending fixes (user 2026-09-23: "record them, no rush")**:

| # | Symptom (verbatim log) | Characterization | Fix |
|---|---|---|---|
| **F1** | `a_cmd=8.0850 ⇒ **预计时长 0.8 s**` while `第1步 … **fTotal=30000**（RCS 30 kN）` ⇒ actually burned ~14 s | ⭐ **B5-5's "policy-domain leak" reproduced on real hardware**: planner estimates on main, executor burns on RCS; `Δv=6.11` lands inside the gap (0.87, 6.52), where `:1690`'s commented one-step rule says **use main** | Pick one: ① implement `UseRcsWithinOneStep` in Map-less network selection; ② make planner burn-time estimate use "the actual network" (**MJ uses main only**). Must re-verify in-game |
| **F2** | `[燃烧·收尾] 差额只剩 0.32/0.98/0.97/0.81/0.65 m/s（< 1.0 地板）⇒ 不再发指令` ×5 | Floor **cuts real work every time** (residuals pile up on orbit; took 15 burns to converge) | Same as **N1**: change criterion to "deficit < deliverable this step (`a_full·dt`)", stop relying on constant floor |
| **F3** | `[Maneuver] G2 带角度点火：残留 8.7°/9.4°/5.4°/9.8°/9.9°` ×5 | **Not a regression**: all inside the 10° main-thrust cone (per "main thrust has cone angle," thrust direction = command direction inside cone). Just **stale log wording** (alarming against old 2° gate) | Change to "in-cone ignition (normal)"; warn only **outside cone**. ⚠ Old handoff criterion "residual ≤2°" predates the cone ruling and is **void** |

**Two other readout conventions** (not bugs, recorded to prevent misreading next time):
· On three small burns, `实际时长=14s appliedDv=14.6（比值 1.1358）` — that ratio is **not delivery error** — same line shows
  `veBurn=2846/3444/3559` ≠ main 4000 ⇒ **mixed-network back-solve**; large burns (bulk of budget) have ratio **1.0019–1.0026 (0.2%)** ✓;
· Mid-segment `Intercept` loop (78.7 km→…→1.4 km, `独立积分到达偏差 1.2–12.9 km`) eventually converged, but exposed
  mismatch between "planned arrival point vs point execution reaches" and unreachability of `MatchAtClosestApproach`'s CA ≤ 100 m gate (= **N5**).

### ★★ 2026-09-23 Test Physical + "All-Coverage One-Click Test" Roadmap (user asked: prune redundancy / complete framework / single full-coverage entry)

**Checkup numbers**: `Pure.Tests` 226 cases · `MechJebLibTest` **6184** cases (~5008 are upstream `MemberData` random seed sweeps) ·
`PioneerFramework.Tests` 80 cases · gate `test-all.ps1` 9 steps (1:1 with CI's 9 steps) · **9** in-game runners (+ several probes).

**A. Redundancy (to prune, ordered by size; ⚠ check each "risk")**
1. **Retired continuous-law bench family** (~31 cases): `RendezvousGuidanceCoreTests` T1/T2/T7/T8/T9 + `TerminalCommitComparison` +
   `LadderVsLawComparison.A4_PlanLevel_CostTable` (**T8/T9/three-tier terminal/CostTable don't even have assertions**, print only).
   `Compose` has **zero callers** game-side; `CwRendezvousCore` / `PhaseRateFromElements` / `MaxClosablePhase` / `SelectActuator` /
   `MinFuelCostReference` also have zero callers.
   ⚠ **Risk**: T3 (mid-thrust = only acceptance for low-thrust band) / T5 (terminal instrument baseline) must be **`Skip` + registered**, not deleted;
   **T11/T12/T13/T14/T16 cover requirements still on the player path** (single-orbit rendezvous / LEO→GEO / GTO non-coplanar / deadband) ⇒ **must have replacement first** (see B①).
2. **Two zero-production-caller families**: `CwRendezvousCore` (+ retired functions in `RendezvousGuidanceCore`) + `BurnArcCompensation`
   (only caller is its own test) ⇒ deleting tests requires deciding production-file fate (`CwRendezvousCore` kept as "gentle terminal"? needs user ruling).
3. **Second copy of same question**: `BurnRegimeTests`(5) vs `ManeuverRegimeTests`(5) (same Θ criterion; `BurnRegime`'s only caller is PlanEditor UI display);
   `NBodyTests`(2) ⊂ `GravityFieldTests`; `BurnLagHypothesisTests`(1) (negative result already covered by `BurnArcExecutorBench`'s three tiers).
4. **Pure debris**: `Assert.True(true)` probe (`A4_StageBreakdown`), zero-caller private `RunLaw/RunLadder` in `LadderVsLawComparison`,
   **two dead knobs** (`TerminalUseExactLambert` never set by any test; `MainOnly` only via never-set `MainOnlyFarField`).

**B. Gaps (to fill, six actionable items)**
① **Ladder end-to-end bench** (**prerequisite for pruning**): parts half-ready (`LadderPilot` + queued `QueueBurnBench`), missing assertions that "LEO→GEO / 1-orbit 60° /
   GTO non-coplanar / 90° co-orbital" reach **300 m / 2 m/s** in **bounded time** — once built, retired bench family can be removed.
② Pure-test additions — **✅ done (2026-09-23, see S4 results and two boundary corrections below)**:
   `ViewFrame` frame-transform invariants (`ViewFrameTests` 18 cases) · `CheckPlanetCollision` touchdown speed boundary (`IsSafeLandingSpeed` + 7 cases) ·
   direct `ShouldDropRemoteNodes` assertion · `FactionResolver` rate-limit predicate (pure predicate) · remaining two **moved in-game** (reasons in S4).
③ **Structural tests for P1's four-field invalidation points** — **✅ done (2026-09-23, `SignalInvalidationTests` 9 cases)**:
   turns out **no reflection needed**: without game, `SignalStrength` cleanly degrades to `SignalModel.Total(burning, activePing)`
   ⇒ exact predictable readings (silent 0 / ping 10 / burn 20) ⇒ directly **behavior-assert** "did the four write sites dirty it,"
   sturdier than IL byte scanning (this repo's `WorldGenStepMoonTilesTests` scan already got bitten by metadata RID drift).
   ⚠ **Fourth driver `SpaceEntity.InvalidateStats` still uncovered** (looks up group via `Current.Game`, no-op headless
   ⇒ **unobservable, not passing**) ⇒ assigned to S3/B⑥ in-game criterion.
④ **Consolidate 3 asset lists into 1** (`validate_config.py` / `test-all.ps1` / `ci.yml`) + add CI warning gate (currently local `-WarningDiff` only).
⑤ **Test isolation & reproducibility**: add `DisableTestParallelization` to `Pure.Tests`/`MechJebLibTest` (benches share `%TEMP%` files + mutable statics);
   change 3 wall-clock assertions (`A4_CostProbe` / `LadderVsLawComparison`) to "order-of-magnitude guard + report reading" against CI jitter.
⑥ **In-game**: wire existing "deploy only, no verdict" scenarios into unified framework with criteria — collision event (touchdown speed boundary) · landing quote/execute
   (landable/rejected/deduct/destroy) · rendezvous ladder (bounded-time arrival) · turret 6 scenarios (hit) · launch ascent (orbit insertion) · faction resolve (threshold not print-only).
   **⤵ Three moved from S4 on 2026-09-23 (unreachable in pure tests; recipe set, don't write fakes)**:
   · **Three `TryQuoteLanding` criteria**: ① **cross-layer mismatch** — pair Moon layer's `LayerDef` with an Earth tile id
     (tile index "looks valid" on wrong layer ⇒ bounds check passes, landing silently hits **another body**);
     ② **tile out of bounds** — `tileId = layer.TilesCount` and `-1`; ③ **no surface** — target body `hasSurface=false`.
     All three must assert **"rejected AND right reason"** (not just returning false), with a "landable" control on the same body.
   · **Fourth invalidation driver `SpaceEntity.InvalidateStats`**: actually modify part set in-game, then read group `SignalStrength`
     to verify it updates (`Current.Game` is null headless ⇒ no-op, **unobservable**).
   · **`FactionResolver` warning actually prints**: `Log.Messages` is readable in-game ⇒ intentionally feed non-existent ids to `IsHostile`,
     assert log contains "阵营解析失败" (second piece of evidence for "rate-limited warning ≠ counter"; note it adds one line to self-test log).

**C. One-Click Test Entry Roadmap (S1–S6, one batch per phase, each green at gate)**
- **S1 Framework layer**: new unified verdict shell — `Check(kind, label, detail)` (kind ∈ hard invariant / value criterion / coverage evidence / negative contract) +
  `timeoutTicks` + `abortAtAnyTime` + **unified cleanup** (extract `PerfAcceptanceRunner.CleanupSinceLastStageEntry`) +
  **unified log-switch save/restore** (13+ scenarios turn `DebugDetailed*` on and never off ⇒ framework handles it, delete unused `ToggleDetailedCombat`)
  + summary block always prints "all hard metrics 0? all value criteria pass? coverage x/y / UNCHECKED list."
- **S2 Unified entry**: debug tab「00 验收」adds **「一键测试（全覆盖）」**: sync segment runs immediately + async segment registers into state machine;
  `Window_PFLSelfTest` reads framework registry (stops hard-wiring one static in `PerfAcceptanceRunner`).
  ⚠ **Unify verdict vocabulary**: four sets coexist (`PASS/FAIL/未覆盖/PARTIAL` | `PASS/FAIL/UNCHECKED` | `PASS/FAIL/SKIP` | `通过/失败`),
  unify to `PASS/FAIL/UNCOVERED/UNCHECKED/SKIP`, and **0 samples is always UNCHECKED, never coerced to PASS**.
- **S3 Add in-game criteria** (wire B⑥ one by one). **✅ First slice (landing/impact) done 2026-09-23, ⏳ awaiting first in-game run**:
  new `Base/Debug/LandingAcceptanceRunner.cs` (criteria body) + debug tab「降落/撞击·判据」(also wired into「一键测试（全覆盖）」).
  · **8 sync cases**: quotes (LEO 5000–6100 / LLO 1050–1300 m/s, band from `LandingQuote` comment ±10%) ·
    distance-gate reject (antipode, asserts **reason is distance**) · cross-layer mismatch reject **+ same-layer landable control** · tile OOB reject (`TilesCount` and `-1`) **+ control** ·
    no-surface reject (if save has no surfaceless body ⇒ **UNCHECKED**, never coerced to pass) · execution trio (message + deduct + destroy).
  · **1 async case**: impact event (after two probes land, asserts "1 landing + 1 crash + **different lat/lon segment**").
  · **Only 3 minimal production touches**: `ConsumeDeltaVOneShot` returns actual propellant deducted (was void ⇒ once group destroyed, unobservable) ·
    `SpaceGameComp.lastLandingQuotedDeltaV/lastLandingConsumedKg` two readouts · `TrySpawnLandingProbeShips`/`LastImpactProbeGroups`
    reused by criteria (**two copies = two authorities**, so reuse not duplicate).
  · ⚠ **This slice's criteria are themselves unverified** (first in-game run will show whether archive messages are queryable, `[Collision]` line format,
    Δv band accuracy) ⇒ if first run is red, **suspect the instrument first**, then product (6 prior cases in this repo where "failure was all in the instrument").
  · ⭐ **New framework finding (fixed + guarded)**: `PflTestKit` registry **has only one `current` slot** ⇒ calling `Begin` on another case while async is open
    causes async completion to write criteria into **someone else's case** and settle it early (**silent cross-contamination**). Three fixes:
    warn when `Begin` overwrites an unsettled case · new `IsCurrent(name)` so async drivers verify before writing ·
    **`FullTestRunner` registers async segment last**. Also: `PrintVerdict` now marks unsettled async cases `WAITING` (no longer mixed into UNCHECKED).
  · **Remaining in this phase**: impact threshold boundary (both sides of 100 m/s covered by landing speeds, never built "exactly 100") · rendezvous ladder · turret 6 scenarios · launch ascent.

  ### ⭐ [V7] First Slice (2026-09-24): Sensor Component Landed — `DetectTech` Changed From "Always 0" to Derived
**Committed (see commit table below)**, gate 10/10 green, deployed. What was done:
- New `Components/SensorArrayComponentData.cs` (follows `HullMassComponent`/`RoomComponentData` template):
  `passiveRangeMeters` / `ecmResist` / `eccmResist` → `AccumulateStats` accumulates into three `ShipStats` slots.
  ⚠ **Deliberately omitted** `activeRangeFactor`/`activeRadiation` (in plan draft example): `ShipStats` has no matching slots;
  declaring them now would be unread empty fields ⇒ active gain belongs to [E2] ("cost of seeing far"), add slots together then.
- **4 install sites**: space station (2000 km / resist 1.0) · rendezvous acceptance ship (1000 km / 0.5) · launch rocket (500 km) · boarding craft (300 km).
  **Missiles deliberately excluded** (seeker sensitivity is [V3]/[E6], missiles default stealth and don't need to "see" yet) — explicit decision, not omission.
- ⭐ **`DetectTech` changed from "serialized field" to "derived quantity"**: summed from each entity's `AggregatedStats`,
  **shares cache and invalidation points** with `SignalStrength` (`derivedDirty`; four drivers already exist:
  `ActivePingEnabled` setter / `StartBurn` / `EndBurn` / `SpaceEntity.InvalidateStats` ⇒
  **no new invalidation points needed**, and `SignalInvalidationTests` automatically covers staleness risk).
  Also **removed its serialization**: persisting derived values only loads stale copies (classic repo pitfall).
  ⇒ Resolves old registered item "`DetectTech` round-trip criterion hollow (no writer)": no longer needs round-trip (not persisted),
  guarded instead by **consistency criterion** "derived = sum of entity-level" (`FrameworkSelfTest`).
- Criteria/tests: `SensorArrayComponentTests` 5 cases (component→part→entity aggregation chain · two arrays sum · pure-sensor part not eaten by mass fallback ·
  registration timing · `Clone` binary round-trip) + `FrameworkSelfTest` DetectTech upgraded from UNCHECKED to real criterion
  (consistency = invariant; "has sensor ⇒ sensitivity > 0" **derives expectation from part facts**, so missile samples don't false-red).
- Probe: debug tab「80 调试日志」→「传感器读数（[V7]…）」: component / entity-aggregate / group-derived all on one screen.
- **Bookkeeping**: `DetectTech` field is still not named `SensorTech` (same name turns in-class type references into field references CS0119) ✓ pitfall note kept.
- ⏳ **Awaiting in-game acceptance**: place station or acceptance ship → verify panel/probe shows non-zero "灵 X km"; press「一键测试（全覆盖）」and verify
  both DetectTech criteria PASS (if sample is a missile, only verifies consistency half and prints a Note).

### ⭐ First Run (2026-09-24 user ran「一键测试（全覆盖）」) — **Async Passed, Four Instrument Bugs Surfaced**
  Log readings: impact event 6/6 PASS (**G3 landed 67.7 m/s@0.0N 0.0E, G4 crashed 315.9 m/s@30N 120E**)
  ⇒ archive messages readable, `[Collision]` format, "extract landing segment" **matched first try**; build self-proof MVID/time match; 0 exceptions.
  Reds were all **my instrument** (not product) — three fixed immediately (commit `0a4145a`):
  · **① Read timing**: spawning and checking happened same tick, while `group.localPosition` is a **per-physics-step** cache ⇒ still zero vector
    ⇒ `EciToTile(0) = -1` ⇒ quote/execute/both controls all red as "尚未选中落点". Switched to
    `CurrentOrbit.position − GetBodyWorldOffset` (**same convention as `TryQuoteLanding`**, not a second conversion).
  · **② False green**: both distance-gate PASSes were fake — zero vector degenerated `AntipodeTile` argmin to tile 0,
    and tile 0 was also "far" and rejected ⇒ green without **testing the antipode**. Now `AntipodeTile` outputs `dot`,
    and the test asserts **dot < −0.9**.
  · **③ Enumeration surface**: `GetPlanets()` always empty ⇒ no-surface test falsely reported "0 bodies have no surface." Switched to `GetAllBodies`
    (Sun `hasSurface=false` was there all along).
  · **④ Pre-existing bug fixed in passing**: `GetPlanets()`'s `ParentBodyId == -1` filter contradicts the data (Earth's parent = Sun)
    ⇒ **always returns empty**; its only caller `ViewFrame.RootPlanetId`'s fallback `: 1` masked it as "root planet hardcoded to 1."
  ⭐ **Two disciplines validated by this first run**: **(a) pair every reject test with a control** — without those two controls, "cross-layer mismatch rejected=True"
    would have passed (actually rejected because tile=-1, nothing to do with layers); **(b) readouts must be unconditional** —
    the two PASSing cases originally left zero numbers; made `Announce` print **readings even on PASS**.
  **⚠ Re-run pending**: run same button again; expect LEO quote Δv ≈ **5506 m/s**, LLO ≈ **1172 m/s**.

  ### ⭐⭐ Second Run (2026-09-24): Replaced the "Reverse-Lookup Tile" Leg — Criteria No Longer Depend on the Suspect Link
  User's second-run reading: impact still 6/6 PASS; 4 quote/execute cases red, **root cause on my side** (user right: "manual control works").
  · **Why manual works**: UI's tile comes from the **mouse** (`Find.WorldSelector.SelectedTile`) ⇒ only needs "internal grid self-consistency,"
    which always holds; my criteria needed the "ship physics position ↔ grid tile" bridge, and **the bridge has an issue**.
  · **Bridge evidence (two pieces)**: ① on Moon, **antipode search** min dot product was **+1.19** (all positive) — impossible for an "origin-centered spherical grid"
    (min should be ≈ −|c|); Earth was −79.0 (normal). ② Earth "directly beneath ship" quoted distance 34.3° while **antipode** quoted 142.2°,
    **sum ≈176°≈180°** ⇒ signature of "tile directions nearly constant," not "wrong tile picked." ⇒ At least the Moon grid
    **is not origin-centered**, while `EciToTile` / `TileToFixedPosition` / RimWorld's own `LongLatOf` all implicitly assume origin-centered.
  · **Action (criteria side)**: probe stopped "reverse-looking up after placing" and instead **places the ship directly above a chosen tile** (tile picked near equator via
    **RimWorld's own `LongLatOf` latitude**, position via production `TileToEci`) ⇒ ship↔tile relation holds by construction;
    quote/distance-gate/cross-layer/OOB/execute criteria **no longer depend on that bridge**. Both old manual probe buttons also switched to "directly over tile"
    (their printed "sub-satellite tile=" was reverse-looked up and equally suspect; now constructive fact).
  · **New criterion**「星下点反查·地球/月球」: isolates that bridge and **unconditionally prints grid diagnostics**
    (`|Σû|/n` ≈0 for origin-centered / `|c|` range / `layer.Radius`) ⇒ even red reveals why.
  · **Also fixed my own dimensional error**: `AntipodeTile` originally took argmin on **unnormalized** vertices (scales differ: Earth 79, Moon 1.19)
    ⇒ switched to normalized direction; "really picked antipode" demoted to readout, anomaly judged by the criterion above.

  ### ✅ Third Run (2026-09-24): **All Criteria Green** (14 cases: 11 pass / 0 fail / 2 uncovered / 1 UNCHECKED)
  · Quotes: LEO **Δv=5506.6 m/s**, LLO **1172.0 m/s**, surface distance **0.00 m**, gates 1000/525 match pure core ✓
  · Distance gate (antipode rejected + reason is distance) · cross-layer mismatch rejected **+ same-layer control landable** · tile OOB/unselected rejected **+ control landable** ·
    no surface (Sun) rejected ✓ · execution trio (archive message + deducted 51492.4 kg ≤ needed 52331.3 + group destroyed + readout=quote) ✓
  · Impact segment **6/6 PASS** (G3 landed 67.7 m/s@0N 0E, G4 crashed 315.9 m/s@30N 120E) ✓
  · "2 uncovered" is by design: one is the "uncovered items register" case itself, one is `可见性四字段` (**no active group in scene**
    ⇒ 0 samples ⇒ UNCHECKED, not pass). To clear the latter: spawn a ship before pressing the button.
  **⚠ Two registered, uncharacterized observations** (neither breaks this chain):
  ① **Grid direction distribution anomaly**: `|Σû|/n = 0.7955 (Earth) / 0.7980 (Moon)` (origin-centered should be ≈0),
     `dot(û,û₀)` only reaches 0.53 (≈58°) ⇒ both grids cover only a **~54° half-angle spherical cap**,
     nearly identical caps (54° vs 53°) ⇒ systematic shared cause. **Meaning**: if true, `TileToFixedPosition`'s
     "surface distance" isn't true great-circle distance ⇒ **distance gate isn't true 1000 km / 525 km** (affects player side too).
     **All passing self-consistency criteria remain unaffected** (ship and tile share the same convention ✓). Added three readout lines to diagnose:
     "count of tiles near û₀" (collapsed to one direction vs cap distribution) + "game's own latitude coverage" + cap axis direction ⇒ next run characterizes it.
  ② **Two numbers for "propellant needed"**: `TryQuoteLanding`'s `est.RequiredPropellant` = 52331.3 kg (rocket estimate),
     while `ConsumeDeltaVOneShot`'s actual `dm` = 54277.0 kg (`m0(1−e^(−Δv/ve_eff))`) — 3.7% diff.
     Both mean "needed"; player message uses former, deduction uses latter ⇒ **two authorities**. Registered (untouched).
- **S4 Add pure tests** (B②③). **✅ Done 2026-09-23**: added `ViewFrameTests`(18) · `SignalInvalidationTests`(9) ·
  `FactionResolverTests`(3) · `LandingSpeedBoundaryTests`(7) · `ShouldDropRemoteNodes`(1); integration 80 → **110**, pure 223 → **231**.
  **Two boundaries and two corrections (must carry forward)**:
  · **① Test-host boundary: `Verse.Log` unwritable, `Find.FactionManager` unreadable** — `Log.Warning` always throws ECall
    (`UnityEngine.StackTraceUtility.ExtractStackTrace`); `Find.FactionManager` **throws NRE itself** without game
    (not null ⇒ `Find.FactionManager?.X` does **not** hold headless).
    ⇒ **Rule: any production path that logs or touches `Find` cannot run headless**; use in-game criteria, do not invent fakes.
  · **② My prior claim "`TryQuoteLanding`'s three pure criteria" was overclaimed**: tile OOB needs `layer.TilesCount`,
    no-surface needs `body.hasSurface`, values that only exist on game objects — "purifying" would test a fake copy, **not the production object**
    ⇒ all three moved **in-game** (recipe in S3).
  · **Real bug caught & fixed**: `FactionResolver` rate-limit sentinel `int.MinValue` used in subtraction ⇒ **integer overflow** ⇒
    condition always false ⇒ **that "rate-limited Log.Warning" never printed once** (`UnresolvedCount` kept counting,
    `LogProbe` kept showing, only log lines were empty ⇒ **reading logs alone gave "zero resolve failures"**).
    Fix = explicit sentinel check (`ShouldWarn`, pure predicate, pinned by 3 tests).
  · **③ `ViewFrame` rotation switched from `Quaternion.AngleAxis` to `SurfaceFrame.EciToFixed`**: same math term-by-term,
    but previously "view rotation" and "fixed↔ECI freeze convention" were **two implementations** (its comment claiming "inverses" held only by coincidence)
    ⇒ now inverse by **construction**, and removes one ECall (exact reason it previously had zero coverage).
- **S2 Remaining (done 2026-09-24)**: unified entry pulled in three more items —
  · **Three sync runners pulled into「一键测试（全覆盖）」**: adapter one-click acceptance / plan editor acceptance (**also opens planner window**) /
    constellation self-test. Approach = thin `SyncBattery` wrapper: **copies no criteria**, only reads each runner's new `LastChecks/LastFailures` counters;
    **0 checks ⇒ UNCHECKED** (runner failing to start can't fake pass); adapter segment **cleans up on exit** (spawns 4 groups and doesn't clean),
    constellation self-test cleans itself ⇒ no double cleanup.
  · **Added timeouts to three async items that could "stay silent forever"** (`LiveBurn` / burn A-B / phase 3-point): previously "wait for condition that never arrives"
    had no exit ⇒ if ignition didn't happen or burn aborted, **zero words printed**. Now after 60,000 real ticks (1× ≈17 min,
    3× ≈5.6 min) it emits **UNCOVERED** stating what it waited for (burn A/B still prints summary matrix for **captured** arms) ✓
    (`BurnArchitectureTest` already had stage timeouts ✓).
  · **Four long-running burn scenarios stay out of one-click** (wait minutes of real burn) ⇒ named in "uncovered register" with button hints,
    noting "they all have timeouts now and won't stay silent forever."
  ⚠ Verdict vocabulary and `Case`/`Kind` unchanged; single-slot discipline (register async last) still applies.
- **S5 Pruning = archive, not delete** (**user ruling 2026-09-23**: "put unused code into a folder"):
  **`Source/Deprecated/`** (+ its `README.md` is charter and ledger). Mechanism: **no project under `Source/` globs across directories**
  ⇒ placing a folder straight under `Source/` **equals "kept on disk, not compiled"** without editing any csproj; restore = move back.
  **Iron rule: replace before moving** (especially T11/T12/T13/T14/T16 which still cover player-path requirements ⇒ wait for "ladder end-to-end bench").
  ⚠ Two boundaries: don't move production files linked via explicit `<Compile Include>` (breaks links); don't move anything with **live callers** (criterion = zero production callers).
  **Moved (2026-09-23)**: `NBodyTests.cs` (2 cases fully covered by `GravityFieldTests`) ·
  `A4_StageBreakdown.cs` (only `Assert.True(true)`) · `TerminalCommitComparison.cs` (tested retired 3-tier terminal,
  only assertion was instrument self-proof) ⇒ test count **pure 226→223, port 6194→6193**, gate 9/9 green ✓
- **S6 Hygiene** (B④⑤ + fix `PerfAcceptanceRunner`'s 1/7 text drift and two duplicate ifs, `性能优化待办` 5-phase table).

**Current progress**: checkup done (this page); **next step = S1**.

---

### ★★★ B5 — Bench Modeling Additions (§2.6's 17 items) **→ Complete (see progress below)**

> **2026-09-23 progress: B5-1 ✅ / B5-3 ✅ / B5-4 ✅ (commits `dcee32c` / `8851d66` / pending note)**
> **① B5-1**: new `Base/Orbital/BurnExecutorPolicy.cs` (single authority for executor policy): actuator selection (unique constant
>   `RcsFineDvWindowSeconds`, previously **three conventions**) · atomic burn gate · burn-time convention · **tail offset `ΔT/2` (cascade magnitude)**
>   · **`实交/指令` readout convention** (pins "non-physical causes of ratio <1" in tests).
>   Quantifies live reading: `dv=6.09 / aMain=8.0849 / aRcs=0.4356` ⇒ planned **0.75 s** vs actual **13.98 s** (**18.6×**),
>   tail shifted past node by **+6.6 s**. Converged to one copy: `RendezvousGuidanceCore.SelectActuator` **forwards** to it (no second enum).
> **② B5-3 Whole queue**: four queue criteria moved into policy (guidance yield / pre-ignition window / **centered ignition** / MJ anti-spin /
>   cancel stale plan) and **four inline game formulas switched to call it** (`SpaceGameComp:2717/2607/3775/3207`, bit-identical math);
>   new `QueueBurnBenchTests` (**actually has a queue**: queue state in bench, all criteria call policy, impulse merges next step start)
>   — 7 cases: sequential and **never overlapping** (atomic) · centered ignition · **expired node still fires without timeout** · anti-spin only deletes within stop scale ·
>   cancel stale plan · yield · both sides of pre-ignition window.
> **③ B5-4 Three dts**: policy gives "period due = `now − last ≥ period` (not modulo)" and "physics steps per control cycle"
>   (Normal 2 s/10 s ⇒ 5, Fast 16 s/10 s ⇒ **1**, Combat 1÷30 s ⇒ 300).
>   ⭐ **Disproved a plan-draft assumption** (registered): `ClockGranularityBenchTests` measured
>   **single-burn cutoff residual is insensitive to physics step** — live-deficit re-measures each tick and proportional throttle hits it exactly; all four tiers
>   (1÷30 / 2 / 5 / 16 s) land on the 1e-3 floor with delivery ≈ planned (±5%)
>   ⇒ **dt's impact isn't "single-burn accuracy," it's the outer loop**: ① execution delay as fraction of control cycle =
>   `dt / controlPeriod` = Combat **0.33%** / Normal **20%** / Fast **160%** (>100% ⇒ outer loop always chases a 1-tick-old
>   state); ② step granularity `a·dt` (Fast is 8× Normal). ⇒ Stop using dt to explain single-burn precision.
>
> **Remaining (B5-5 all landed, see below)**:
>
> ---
> ### ✅ 2026-09-23 B5-5 Wrap-Up (all four items landed)
> **① Bench-only knob verdicts**: verdict table pinned in `RendezvousFlightSim.InPlaneRendezvousPilot` field region
> (per knob: domain / ruling). Conclusion: `TerminalHandoff` / `TerminalSlide*` / `TerminalUseExactLambert` /
> `AdaptiveCap*` / `ShapeFirstLadder` / `ModelSafetyClip` / `ActuatorDeadband` etc. **will never be adopted in-game**
> (belong to retired continuous law) ⇒ **do not model into game**; bench side only "re-runs historical readings," **never reference for game behavior**;
> `MainOnly` is a probe, not policy (kept); `TerminalStallFraction` **deleted** (declared, zero uses = dead field).
> **② Converged two verbatim-duplicate plants**: new `TestPlants` (single mid-thrust ship);
> `RendezvousGuidanceCoreTests.MidThrustShip` and `TerminalCommitComparison.T5Ship` **forward** to it ⇒ zero behavior change.
> **③ Network-selection rule ruling — ⚠ corrects my previous round's entry** (wrote "two inline selection rules switched to call policy"): **investigated, they are NOT the same policy**,
> cannot be merged: `SpaceGameComp:3611` is **guidance-correction dispatch** (`aRcs×15 s`, serving "no slew + bounded freeze time"),
> whereas `:1690-1694`'s comment declares a **per-step execution** rule (`aRcs·dt`, reason "RCS only gives `aRcs·dt` per step;
> giving it a big job burns many steps and misses the node" — comment explicitly says *"cannot use the old guidance `aRcs×15s`"*).
> **⭐ Also caught a comment↔code mismatch**: `:1675-1708` has **no `dv` comparison at all** (only fuel/alignment branches)
> ⇒ that one-step rule **isn't implemented**. Policy now exposes its testable form `UseRcsWithinOneStep` and quantifies the **gap**:
> `(aRcs·dt, aRcs·15 s)` = **(0.87, 6.52) m/s** (m≈69 t, dt=2 s) — **measured `Δv=6.09` sits right in the gap**:
> under the one-step rule it should have used **main** (burn time = estimate 0.75 s) ⇒ **the 18.6× mismatch and cascade wouldn't happen at all**.
> ⇒ **"Small-Δv mismatch" is a policy-domain leak (dispatch rule leaked into per-step execution), not physics**.
> ⚠ Fixing it = touching live burn execution ⇒ **untouched**, left for a round with in-game re-verification.
> **④ Reproduction of `0.481` — conclusion is "boundary," not "reproduction"** (honestly recorded): with all modeled policies on,
> `实交/指令` can only lie between **tail window `(n−1)/n` = 0.8** (dt=2 s / control 10 s ⇒ 5 steps in window) and **interior window 1.0**
> ⇒ **game reading 0.481 falls outside that range** ⇒ it **cannot be produced by this chain alone**; unmodeled cause remains
> (candidates: live-deficit target re-issue per tick × `burnThrottleCap` "deficit as count," or interaction between diagnostic convention and re-issue).
> That envelope is now a **guardrail test** (`SmallDvMismatchBenchTests`): turns red if anyone pushes the lower bound below 0.8.
> **Also corrected two mistakes of my own this round**: `BurnEndOffsetFromNode` v1 wrote `ΔT/2` (**wrong**: ignition centers on estimated burn time,
> burn runs real burn time ⇒ **the entire ΔT piles onto the tail**); and bench treated "instantaneous velocity vs target" as error (law controls
> "velocity when advancing current state to UT"). Both caught by "working the numbers through."

**Motivation**: every "fixed then came back" bug this session had the **same root cause: the bench didn't model game-side executor policies**:
ground model is "cleaner" than real code, so the bench converges while the game doesn't, leaving me guessing from logs.

**Top four priorities** (originally set in plan draft §B5):
1. **Atomic burn** (game `StartBurn` is atomic impulse, bench is per-step throttle);
2. **Three dts** (physics step / control period / replan period, currently one number);
3. **One-step delay** (impulse merges into velocity at **start of next physics step** — the half-tick repeatedly hit this session);
4. **Whole queue** (multiple entries / preemption / cancellation).

**Discipline (existing, restated)**:

> **Every step in the landing segment that rewrites commands outside the law (deadband / safety clip / actuator selection / circular-orbit exit / queue yield) must have corresponding modeling in the bench.**

**Acceptance**: bench readings match game-side **same-scenario** readings in order of magnitude (this session's "`实交/指令 = 0.481`"
type divergences **must reproduce on the bench first**, otherwise you can never tell model bug from implementation bug).

---

### ★★ B2 — Actuator Regime-ization (**partially done, remaining items below**)

| # | Item | Status | Basis / Acceptance |
|---|---|---|---|
| **B2.1** | Explicit regime criterion in planning layer (Θ, α) | ✅ **Done** (`ManeuverRegime`) | — |
| **B2.2** | Quasi-impulsive executor = centered ignition + **MJ node semantics** + **90° cutoff** | Centered ✅ / node semantics (ref orbit) ✅ this round / **90° cutoff** ❌ **still floor+reversal** | Upstream `ShouldTerminateStock`: `AngleFromNode() ≥ π/2` |
| **B2.3** | Continuous executor = "committed solution + sample direction by time" | Partial (`burnThrottleCap` is demand throttle) | After making **burn arc** explicit, direction law is right when Θ>0.2 |
| **B2.4** | Large radius gap uses **two-impulse transfer** (Hohmann + **phase window**) | Ladder `Hohmann` rung done | Gap only in **phase window** (detailed in §B2.4) |
| **B2.5** | Change η cap to **burn sweep-angle** cap | ❌ | Criterion = T9 impulse concentration ≥95% with no low-thrust regression |
| **B2.6** | **Out-of-plane: large Δi uses impulsive plane change**, merged with transfer apoapsis | ❌ | Our out-of-plane channel is harmonic `~2v_c·Δi`, impulsive is `v·Δi` ⇒ **~2×**; MJ never merges due to `relInc<0.05°` gate & `nrev=0` (LEO→GTO **4.8×** diff) |
| **B2.7** | **Approach mode switches to per-axis `√(2·a_avail·d)` glide law** | ❌ | Currently `tof = max(dist/50,1)` — **same non-physical fixed time constant as MJ orbital `Distance/100`**; MJ's **docking** leg got it right. **We copied its flaw and missed its good leg** |

---

### ★ B4 — Perception Layer Wiring (Vision/EW P2)

**Hard constraint**: **planner's input type must not be ground truth** (that's the point of design doc C4 probe "decisions don't read ground truth").
MJ reads **ground truth directly** from `Vessel.patchedConicSolver` — **here we diverge from MJ**.
Input type is `Contact` (`Base/Game/ContactCore.cs` exists, P1 landed).

⚠ **`Contact` is player-visible ground truth** (for `IsStealth=false` groups). ⇒ Once EW lands, **ladder input must switch wholesale to `Contact`**,
otherwise stealth is **silently ignored** by it (still sees ground truth). **First task when wiring.**

---

### ★ Newly Generated This Round, Not Yet Done (**not in original plan**)

| # | Item | Why | Acceptance / Notes |
|---|---|---|---|
| **N1** | **Change `[燃烧·收尾]` criterion to "can this step burn it off"** | Currently "deficit < floor (1.0) ⇒ stop." Floor **already changed twice** (5.0 killed real work → 1.0 workaround). **Still wrong in form**: any constant floor cuts real work at some thrust tier | Change to `deficit < deliverable this step (a_full·dt)` ⇒ **independent of thrust tier**; one criterion for low & high thrust |
| **N2** | **Wire landing to booster recovery** | `RocketBoosterReturnUtility` only **spawns a skyfaller** (timed drop, **zero landing math**); `LandingController` operates on a **space group** (orbit/engines/propellant) — **not the same object**, hard-wiring breaks the working recovery path | Proper way: return leg **stays a space entity** doing retro-burn, **hands off to skyfaller** after entering atmosphere/near ground. **Structural change** |
| **N3** | **`EstimateMainAcceleration` NoMap pitfall** | Nominally subtracts RCS, but calls `GetLinkedMapComp()`, which **returns null for Map-less ships ⇒ cannot subtract** ⇒ name ≠ behavior | Either fix implementation (via `IPropulsionSource`) or rename. ⚠ Don't misuse where "full thrust" is needed |
| **N4** | **`PhaseSynced` only landed the interface** | Criterion implemented (Δa + rel vel + phase error) and **missing param conservatively returns false**; **no scenario/UI sets it yet** | To use for real: one setting path (UI or scenario) + one acceptance scenario |
| **N5** | **`MatchAtClosestApproach` behavior boundary** | Never selected this session (gate needs `CA ≤ 100 m`, measured min 4–11 km) | Either adjust gate or admit unreachable under PFL geometry and register |

---

### ⛔ Explicitly **Not** Doing (save next session the thought)

| Skip | Reason |
|---|---|
| `Maneuvers/` except `Simple.cs`, `PSG/`, `Utils/AutoDiff.cs` | Depends on vendored **alglib** (separate license); plan replaces `minbleic` with "grid sweep + Brent" |
| `HoverslamSimulation/`, `FuelFlowSimulation/`, `Control/` | Host/landing/ascent specific, **and we already wrote closed-form landing** (`LandingGuidanceCore`) |
| `OrbitPool` / `PatchedConics` / `SOI_intercept` | Upstream **zero-caller** dead code across the whole repo |
| `Primitives/H1 H3 HBase Hn` | Only referenced by `FuelFlowSimulation` and each other |
| MJ's **1° hard alignment gate + no timeout** | MJ sits at the node **never igniting, never aborting**; we grade by main-thrust cone (decided this session) |
| MJ's **90° rotation cutoff** in **long-burn regime** | Worst choice when Θ≫1; keep for short-burn regime (see B2.2) |
| Full per-frame `VesselState` re-analysis | We have cheaper aggregation + `statsDirty` invalidation |

---

## 4. Suspended Live Scenes (check these first when picking up)

### ⓪ **Landing Controller Never Ticked (latest state this round, unresolved)**

Evidence chain (**all three in logs**):
```
[着陆] LandingController 已实例化（GameComponent 注册成功）   ← 组件在
[着陆] 开始反推着陆：group=1 body=1（任务队列长度=1）          ← 任务入队了
（然后：没有任何 [着陆·诊断] / [着陆·心跳] / [着陆] 控制器异常）
```

⇒ A **heartbeat** is deployed (`[着陆·心跳] tick=N 任务数=n 组件在=…`, unconditionally every 120 ticks),
**not yet run**. Three possibilities, each with a hard criterion:

| Heartbeat | Task count | Conclusion | Next step |
|---|---|---|---|
| Present | Always 1 | tick runs, some exit blocks | Add reason to each exit (4 silent exits left) |
| Present | Always **0** | **Two instances**: `BeginLanding` adds to A, tick runs on B | Investigate RimWorld duplicate component instantiation |
| **Absent** | — | tick truly never called | Back to component registration (hard evidence: constructor printed, tick didn't) |

**⚠ My prior inference was wrong** (I wrote "component not registered," when it clearly was) — **"no log" cannot be flipped into evidence**.
Same shape that bit me twice this session.

### ① Rendezvous Terminal (**final state this session**)

- **High-thrust tier**: `[Guidance·捷径]` triggered (once reported `dist=6972 m`, **missed condition ①**, now added ⇒ should be ≤1 km);
- **Low-thrust tier**: ship reached **1199–1271 m / 12 m/s**, stopped by `[燃烧·收尾]` floor (was 5.0); floor lowered to 1.0, **not re-tested**;
- **Pending check**: whether `Done` appears, and what `dist/relVel` are in the completion log.

### ② Two "Ineffective" Edits in the Maneuver Handbook

- `MaxClosingSpeed`: **reverted to upstream 100** (30 pushed intercept TOF past a full orbit ⇒ Lambert multi-rev solution ⇒ `到达冲量 7699 m/s` ⇒ `BLOCKED`);
- Plane hysteresis `PlaneSettledDeg`: **removed** (I wrote the condition backwards; two tests turned red immediately).

---

## 5. Discipline (hard-won this session, ordered by importance)

1. **"No log" is not evidence**. Either emit an unconditional readout or don't conclude. Bit me twice this session (component registration, probe wrapped in `if`).
2. **Don't alter thresholds / add gates outside the backbone**. `MaxClosingSpeed=30` broke **far-field intercept** in one shot.
   Test: classify edits as "fix" (forced by measured failure) vs "deviation" (moving thresholds beyond upstream) — **default to not deviating**.
3. **Readouts must be unconditional**. Putting a probe inside `if (success) {}` leaves **total silence** on failure, which gets misread as "no problem."
4. **Criteria must be decidable, not "looks plausible"**. `v²/(2·aMax)` looked plausible and was **wrong** (2× off); `v²/(2·(aMax−g))` is right.
5. **Closed-loop state must be explicit** (`LandingGuidanceCore.State`). Making it a "stateless per-step recompute" caused
   "already ignited" to be un-decided on the next step (measured: engine shut off, velocity froze, fell to −210 km).
6. **When changing one place, update all its consumers**. After adding phase to `RendezvousGoal`, "completion criterion" must go through the **unified evaluator**,
   otherwise phase error is assembled separately in completion check and shortcut ⇒ two conventions.
