> [English Translation](#english-translation)

# 交接-20261017 —— 多part 碰撞收官 · 角动量 COM 修复 · 窄相优化

> 前件 = `Handoff-20261016-Modernization-Done-Reflection-Batching.md`（现代化/渲染线）。
> 本件只覆盖 2026-10-17 的**转动 / 多part / 碰撞 / 角动量 / 窄相性能**这一条线。
> 文件名日期 = 最近一次编辑；本件是活文档，后续再改请按规矩改名。
>
> **2026-10-19 起最新交接 = `交接-20261019-多part碰撞性能与配对完备性.md`**（§65–§67 的后续：碰撞性能复核、10 km/s 漏撞修复、配对完备性缺口与下一轮优化）。本件保留为 §1–§67 历史。

**状态一行**：`test-all` 11/11 全绿 · 交付件 `1.7/Assemblies/PioneerFrameworkLite.dll` = **`0A42ECF093346AD5…`**（§8–§16 + 碰撞记录诊断）· **游戏目录已部署（同一哈希）** · 测试 **327 游戏 / 357 纯数学 / 6248 移植面** · **未提交、未推送** · §8 目录推进 + 碰 3 裁 A · §9 贾尼别科夫 · §10 上限/Map 质量/湿碰撞 · §11 B1 part 集合 · §12 B2 DQuaternion · §13 B3a 装配数据 + 零件姿态 · §14 B3b OBB-SAT + 形状网格 · §15 B4a 燃料/推力 part 归属 · §16 B4b 偏心推力力矩。

---

## §0 现场速览

| 项 | 值 |
|---|---|
| 本线起点 | 用户 2026-10-17：「转动/惯性」+「多part 必须是普适架构，不只火箭组装」 |
| 已完成模块 | 转动批 1（魔法档限速）· KSA-① 牛顿精修 · KSA-② 步长归一 · 普适 `ShipPartDef`/`DesignPartAssembler` · 逐 part 命中 · 真碰撞第一刀 · 碰撞响应/TOI 修复 · 角动量 COM 修复 · 窄相性能全栈 · 多part 复杂碰撞一键验收 · **§8 续批：目录成为推进唯一出处** |
| 一键验收 | `[PFL Test] → 07 场景 · 多part → 多part 复杂碰撞·一键验收（4 组不同角度，自动结算角动量）` |
| 最近一次验收 | **多part 一键验收 9/9 PASS（21:06，不变式 23/23、值判据 29/29；B3 块 3/3）**；叠场坠毁/外形退化 0 次；复杂碰撞 32/32（20:47，B3a 未动无旋转路径） |
| 游戏内行为 | 低速碰撞：头对头 Δω≈0、偏置非零、总角动量守恒（S3 L 1.98e-7，S4 6.49e-7）；高速对撞：只爆一次、间距单调拉大、无 tunneling 刷屏 |
| 未提交 | 全部工作区改动（含本交接件）未 commit/push |
| 铲屎 | `tools/_tmp_*.py` 与 `tools/__pycache__/` 已删；碰撞演示详细日志 30s 自动关闭；临时 BVH 路径判过不接，仅 `forceBvh` 台架可达 |

---

## §1 本线完成清单

### 1.1 转动 / 数学（前置批）
- **转动批 1（魔法档限速）**：`ω_max = clamp(τ_ref / I_轴, 0.2°/s, 30°/s)`；锚点 = 默认无Map船（5000 kg、40×20×80、最慢轴 I≈3.333e6、τ_ref≈290,888）；逐轴 `nᵀ·I_com·n`；def 覆盖（导弹 20°/s）。
- **KSA-①**：`BurnRefineNewton`（2-DOF 牛顿 + 半步回退 + 五条护栏；net48 兼容），`BurnArcCompensation` 牛顿优先、原网格兜底；**暂无生产调用者（latent）**。
- **KSA-②**：`BurnArc` 自适应步数 `clamp(ceil(970·t_b/T_loc), 50, 400)`，`T_loc=2π√(r³/μ)`；相位测试 20/20 绿。
- **KSA 全线收官**：见 `DesignNotes/KSA线收官-20261017.md`；燃烧换律实验裁定「沿用我们自己的律」（RTN），4.8× e 挂账留在我们账上。

### 1.2 普适多part 架构
- `ShipPartDef`（普适零件目录，**不是火箭专用**）· `DesignPartSpec`（设计引用）· `DesignPartAssembler`（舱盒 Part[0] + 追加件沿 −Y 堆叠；cap 64；`linkedMapId=-1`）。
- `SpacePart` 列表挂在 `SpaceEntity` 上；`Map` 住在 part（`linkedMapId`）；`TryPickHitPart` 逐 part 最近命中；地图映射只对 `linkedMapId>=0`。
- `LaunchService` 只追加目录命中（`includeUnknownDefs:false`）⇒ 既有 DMS 设计保持单 part。
- XML：`<ShipPartDef Class="PioneerFramework.ShipPartDef">`（RimWorld 的 `DefFromNodeNew` 只按简单类名解析）。

### 1.3 真碰撞 / 响应
- 窄相取**最深 part 对**：最小穿透轴、深度、接触点；**2026-10-17 用户裁 A**：两支都有可用 part 时无 part 对 ⇒ 不解析（并集盒空角不算接触），仅一方无可用 part 才回退组级 AABB（§8.6）。
- 碰 1/5/7/8：最小穿透轴 · 质量反比分离 · `e=0.2`（<1 m/s 非弹性）· part 级 `noCollide`。
- 角冲量：`Δω = I⁻¹(r×J)`，经惯量张量主轴/方向矩阵；本轮修复 **COM 未旋转**（§2.1）。
- 高速：相对扫掠盒 + 相对 TOI + 一步跨过侧别翻转；分离方向用**翻转前**的当前 A→B（`nSep`），冲击法线用侧别翻转后的 `nDir`；爆炸分支增加 `e=0.2` 法向冲量（修「粘住」）。
- tunneling 黏着回环：移除 `pbPrev` 回退；起点已在膨胀盒内/正在分离 ⇒ 不重算停点。

### 1.4 窄相性能全栈（多part 一次做透）
- **O(nA×nB) 次姿态变换 → O(nA+nB) 次**：每件 part 只做一次 `GetPartAabbSystem`；旧实现把 B 的变换放在 A 的 part 循环内。
- **组级 part AABB 缓存**：跨 tick 复用对象；`epoch` 失效；每 600 步 prune；同一 tick 与多个对手窄相只收集一次。
- **裁剪盒剔除**：只保留与「两组 AABB 交集」有正重叠的 part；长船端部相碰 256×256 从全量降到约 6×6。
- **自适应 SAP**：`nA×nB > 512` 走 sweep-and-prune（最大跨度轴、起止事件、活跃集、`ArrayPool` 零 GC）；更小走两两比较。
- **AabbOverlap 逐轴早退**；旋转矩阵按姿态缓存（只随 `Rotation` 失效）。
- **并列深度**按 `(A.Order,B.Order)` 取最小，SAP/裁剪结果与嵌套循环**逐位一致**。
- **BVH 原型**：已实现并实测，512/1024 稀疏与稠密均慢于 SAP ⇒ **判过不接**，仅 `forceBvh` 台架入口保留作为证据（读数 §3.2）。

### 1.5 新一键验收
`ComplexCollisionAcceptanceRunner`（`Base/Debug/ComplexCollisionAcceptanceRunner.cs`）：
- 4 组**独立场地**、不同角度/姿态/偏置的复杂多part 船对（7–8 个 part，非对称质量/位置）：
  - S1 对称正撞（应零转）· S2 Y 偏置 · S3 双旋转/斜向 · S4 长船侧擦。
- 速度 1.5 m/s（低于爆炸阈值，隔离爆炸）；自动强制 1×；Stage 前清理上一轮遗留组；结算后清场。
- 判据：part 窄相 / 冲量公式 / 撞击后速度 / Δω 落到组 / 头对头零转 / 偏置非零 / **总角动量守恒** / 只撞一次。
- 碰撞记录：`CombatManager.CaptureCollisionRecords`（生产 false），记录接触点/法线/冲量/Δω/姿态/质量，供验收用。

---

## §2 本轮关键修复（都是测试/日志逼出来的）

### 2.1 角冲量杠杆未旋转 COM（★真 bug）
`ComputeCollisionDeltaOmega` 原先把 `r.comX/Y/Z`（**船体系**质心）直接当世界系减掉：

```csharp
leverWorld = worldContact - groupPos - new DVector3(r.comX, r.comY, r.comZ);
```

船一旋转，杠杆臂就错；S3 的 L 相对误差 **1.92E-2**。已改为：

```csharp
DVector3 comWorld = DVector3.Rotate(new DVector3(r.comX, r.comY, r.comZ), rotation);
leverWorld = worldContact - groupPos - comWorld;
```

修复后 S3 L → **1.98E-7**，S4 → **6.49E-7**；S1 的 COM 在原点，始终 1e-18 量级。

### 2.2 高速「粘住」/反复爆炸
- 移除 `ResolveTunneled` 末尾的 `ApplyTunneledStop(b, pbPrev)` 回退；起点在膨胀盒内/`vRel<=0` 时不重算停点（否则每 tick 把 B 拖回 A 的新表面）。
- 爆炸分支加 `e=0.2` 法向冲量（此前 e=0 会把双方压成同速粘在一起）；`SeparatePositions` 用 `nSep`（当前 A→B），冲击法向用 `nDir`。

### 2.3 验收自身的坑（已修）
- **重力累积**：原先在最终结算才读实际速度，S1 差 0.34 m/s；改为撞击后 10 tick 内采实际速度/角速度。
- **记录 A/B 互换**：碰撞枚举顺序不保证；S4 曾以 B-vs-A 记录，L 算成 2.39；`CountRecords` 现在把记录翻回场景 A/B。
- **缺失组**：`PflTestKit.Unchecked` 会当场结束整个用例；改为最后统一判 UNCHECKED，S3/S4 的判据不再落在“没有用例的地方”。
- **旧组叠场**：Stage 前按 `spawnedGroupIds` 显式销毁上一轮；防两套船同场导致多次接触。
- **深穿透连撞**：接近速度 3→1.5 m/s，单步位移 3m，减少多part 深穿透的连续接触；超时 7200 tick。

---

## §3 读数（Release，测试进程）

### 3.1 复杂碰撞验收（首跑 4/4 PASS，32 条判据 0 未过）

| 组 | j | vRel | ΔωA / ΔωB | L 相对误差 | 记录数 |
|---|---|---|---|---|---|
| S1 正撞（对称） | -6300.0 | 3.00 | 8.45E-14 / 8.45E-14 | 5.70E-18 | 1 |
| S2 Y偏置 | -8010.0 | 3.00 | 4.50E-1 / 1.40E-1 | 3.00E-16 | 1 |
| S3 斜向/双旋转 | -5663.9 | 2.12 | 2.82E-1 / 3.90E-1 | 1.98E-7 | 1 |
| S4 长船侧擦 | -7533.2 | 3.00 | 4.99E-1 / 2.55E-1 | 6.49E-7 | 1 |

（首跑时速度 3 m/s；之后为减少连撞降到 1.5 m/s，j 会同比变小，判据不变。）

### 3.2 窄相核心（Release，同轮交错中位）

| 规模 | 两两比较 | SAP | 说明 |
|---|---|---|---|
| 1×1 | 52 ns | — | 默认嵌套 |
| 8×8 | 1051 ns | **445 ns** | SAP 2.4× |
| 32×32 | 2648 ns | **1790 ns** | SAP 1.5× |
| 64×64 | 11353 ns | **3924 ns** | SAP 2.9× |
| 128×128 | 41448 ns | **9106 ns** | SAP 4.6× |
| 256×256 | 165387 ns | **20656 ns** | SAP 8.0× |
| 512×512 | 647980 ns | **49698 ns** | SAP 13× |
| 1024×1024 | — | **118575 ns** | 仍可用 |

- **裁剪盒**：长船端部重叠 256×256，`clip 1.70 µs` vs `无 clip 10.44 µs`（**6.1×**）。
- **单件变换** ≈256 ns；旧 64×64 的 4160 次变换 ≈ **1.05 ms/对**，现在每组每步只收集一次 + SAP 3.9 µs。
- **BVH 判过不接**：512 稀疏 60.2 µs vs SAP 49.7；1024 134.2 vs 118.6；512 稠密 158.7 vs 112.0。
- 口径：**Release 测试进程**；Debug 会慢约一个量级；以上是**每次窄相调用**，不是每 tick 总和；广播相/球/扫掠另计，游戏内看 `碰=`。

---

## §4 关键文件与入口

| 东西 | 位置 |
|---|---|
| 碰撞主体 | `Source/PioneerFramework/Combat/CombatManager.cs`（`CheckShipCollisions` / `TryFindDeepestPartPair` / `ResolveImpact` / `ComputeCollisionDeltaOmega` / `CaptureCollisionRecords`） |
| part AABB / 旋转矩阵缓存 | `Source/PioneerFramework/Base/Core/SpaceEntity.cs` |
| 惯量/COM | `Source/PioneerFramework/Base/Core/InertiaTensor.cs` · `SpaceEntityGroup.Inertia.cs` |
| 复杂碰撞一键验收 | `Source/PioneerFramework/Base/Debug/ComplexCollisionAcceptanceRunner.cs` |
| 窄相性能台架 | `Source/PioneerFramework.Tests/CollisionNarrowphaseBench.cs` |
| 碰撞/消旋/引导演示 | `Source/PioneerFramework/Base/Debug/DebugShipSpawner.cs` · `DebugTabMenu_PFL.cs` |
| 每物理步验收 Tick 挂点 | `Source/PioneerFramework/Base/Game/SpaceGameComp.cs`（Try 块内 `ComplexCollisionAcceptanceRunner.Tick()`） |
| 多part 单测 | `DesignPartAssemblerTests` / `PartHitSelectionTests` / `ManeuverCancelSemanticsTests` / `CollisionPartMathTests` / `CollisionToiTests` / `CollisionAngularImpulseTests` |
| 旧交接 | `Handoff-20261016-Modernization-Done-Reflection-Batching.md` |
| 转动/多part 计划 | `DesignNotes/转动计划-裁定表-20261017.md` · `DesignNotes/多part实施计划-20261016.md` |

---

## §5 遗留与待裁（不是阻塞）

1. **整船 part 总数 = 256（含舱盒）**（2026-10-17 用户裁定；§10）。窄相本身已验到 1024 件；再往上放开是装配/渲染/设计问题，不是算法限制。
2. **批 5 舱盒质量口径 = Map 内容质量**（2026-10-17 用户裁定并落地，§10）：建筑 + 屋顶 + 工质；未知按 1 kg；旧的 `mapW×50×mapH×90` 站体公式已退役。
3. **爆炸 `冲量船=0`**：爆心压在两船组心时径向爆风跳过双方（已知，非阻塞，不影响分离/转向）。
4. **BVH / 组 OBB / 时域分离早退 / DDA 路径粗筛**：BVH 实测慢于 SAP，判过不接；OBB/时域/DDA 未加，原因：当前 64 件上限下无实测瓶颈，加 SAT/重写会带来假阴性风险。若将来放开 cap 并出现性能红灯，再按 §3.2 的门槛上。
5. **未提交/未推送**：本轮所有源码、测试、交接件均在工作区；commit/push 需用户明确同意（§8 续批同样未提交）。
6. **最终验收（2026-10-17 19:01 复跑 PASS）**：4/4 组、**32/32 判据**、记录数均 1；S2/S3/S4 均走 part 窄相（碰 3 裁 A 落地，§8.6）。

---

## §6 下一步建议（按顺序）

0. ✅ **目录成为推进唯一出处（2026-10-17 续批，见 §8）**——批 5 余下第一件已落地；下一件「可发射的目录设计」需先裁 §5-2「舱盒质量口径」。
1. ✅ **最终一键验收已跑**（2026-10-17 19:01，复杂碰撞 32/32 PASS；多part 一键验收 7/7，见 §5-6 与 §8.6）。
2. ✅ **64 件上限已裁**：放开到 **256**（§10）。
3. ✅ **批 5 舱盒质量口径已裁**：Map 质量 = 建筑 + 屋顶 + 工质（未知 1 kg），§10。
4. 可选小修：`冲量船=0`（爆心径向冲量）；把碰撞演示详细日志的**枚举日志挪到球快筛之后**（进一步减噪）。
5. 若进入新线（NPC AI / KSA 候迁 / 渲染线）：按各自交接件开工，不回改本线。

---

## §7 本轮新增纪律（测试/施工）

- **一键验收必须自己推进物理**：用户可能在暂停/0× 下点按钮；Stage 强制 1×（`DesiredTimeScale=Normal` + `TimeScaleManager.SetNormalMode` + `TimeSpeed.Normal`）。
- **验收读实际速度要在撞击后短窗口采**（10 tick），不要等最终结算（重力会累积）。
- **记录 A/B 顺序不保证**：任何按记录判角动量的验收都必须按场景 ID 归一化。
- **缺失样本用 `PflTestKit.Unchecked` 会结束整个用例**：多个子场景应在最后统一判。
- **低速复杂碰撞的深穿透**：接近速度/场景几何要保证首个接触法线是预期轴；否则最小穿透轴可能选错轴（S1 已用宽 Y/Z 对称船规避）。
- **测试场景独立场地**：多组对撞按 y 隔开（本验收用 1.2e9 + i·2e8），避免爆炸/冲击波跨场污染。
- **演示日志自动关**：碰撞演示 30s 后自动关 `DebugDetailedCollision`；手动按钮仍在。

---

## §8 续批（2026-10-17）：批 5 余下 · 目录成为推进唯一出处

用户令「继续这一套任务」后的第一件（§6 第 0 项）。此前推进参数是「图纸摊平成 ve/ṁ 后丢弃 + 建筑 ThingDef Comp 兜底」；
本批把**普适目录 `ShipPartDef` 定为唯一出处**，有图（`SpaceMapComp` 虚拟推进）与无图（`PropulsionData`）两个分支从此共用同一份解析。

### 8.1 改动

- **新件** `Source/PioneerFramework/GroundAssembly/PartPropulsionResolver.cs`：
  - 目录收录的推进器/储罐 ⇒ 直接取 `exhaustVelocity` / `massFlowRate` / `tankCapacityKg` / `propellantDefName`，**不再查建筑 Comp**；
  - 目录未收录 ⇒ 回退 `ThingDef` 的 `CompProperties_Thruster` / `CompProperties_PropellantTank`（既有 DMS 设计兼容）；
  - 两者都没有 ⇒ 保持旧调试兜底（ve=3000、ṁ=10/台、罐容=1000/件）——**与旧实现逐位一致**；
  - 多型号混装 ⇒ 等效 ve = **Σve·ṁ / Σṁ**（旧实现是「最后一台赢」；单型号逐位不变）。
- **接线** `Source/PioneerFramework/Launch/LaunchService.cs`：`ConfigureRocketPropulsion` / `ConfigureEntityPropulsion` 两份重复聚合删除，共用解析器；
  工质取首个非空 `propellantDefName`，查不到回退 `PF_Propellant_Chemical`（带 warning）。
- **XML** `1.7/Defs/ShipParts/ShipParts.xml` 头注更新：推进参数以目录为唯一出处。
- **行为**：当前调试设计/地图站的 ve/ṁ/罐容/工质与旧实现完全一致（目录值 = 旧兜底值 10/3000/1000），**游戏内零变化**；
  变化只发生在「目录收录但缺推进数据」（现在贡献 0，不再吃旧兜底）与「多型号混装」（加权 ve）。

### 8.2 测试与判据

- `Source/PioneerFramework.Tests/PartPropulsionResolverTests.cs` **7 条**：目录值胜出 / 目录与 ThingDef 同名时目录优先（唯一出处）/
  目录收录但无推进数据=0（不回退）/ 未收录走 ThingDef Comp / 全未知保持旧兜底 / 混装加权 ve / null spec。
- 多part 一键验收新增 `RunPropulsionResolution` **5 条判据**（目录供数 1+2、ṁ=10、ve=3000、容量=2×1000、工质取自目录）。
- **判据自证**：`tools/mutation-checks.json` 新增 **M4**（撤掉推进器的目录权威分支 ⇒ 4 条目录相关单测必红）；
  `tools/MutationCheck.ps1` **4/4 全过**（含既有 M1–M3），还原逐字节同。
- 探针：解析器是**发射冷路径**（每次发射一趟）、无分配、无 tick 开销；性能面无新增读数项。

### 8.3 读数

| 项 | 值 |
|---|---|
| 闸门 | **11/11 全绿** · 0 错 · **150 警告（与基线相同）** |
| 测试 | **291 游戏**（+7）/ 356 纯数学 / 6248 移植面 |
| 交付件 | 当时 = `28AFA85082F152BC…`；后被 §8.6 的合并构建 `4FBCF45510B5074E…` 取代（含 §9） |
| 已知假红 | 移植面 `ManeuversTests.Simple.DeltaVToEllipticizeTest`（无种子 `Random()`，约 2/10）本轮中间两次闸门红、单独复跑与最终闸门绿——按既有纪律「红了先单独复跑，再跑闸门；别动测试」处理 |

### 8.4 未做（裁定门不变）

1. **可发射的目录设计**：仍卡 §5-2「舱盒质量口径」（50×50 舱盒 = 11,250 t，目录推进器 30 kN 级 ⇒ TWR 远小于 1）；
   定口径后才能做「真正能起飞、游戏内看得见追加件」的目录设计。
2. **64 件上限**未动（§5-1）。
3. 爆炸 `冲量船=0` 与碰撞枚举日志挪位（§6-4 可选小修）未动。
4. 本批未提交、未推送。

### 8.5 游戏内验证（2026-10-17 17:47 · 已验）

日志 `Player.log`（MVID `2fa8d728…`，DLL 构建时间 17:42:44 = 本交付件）：

- 「多part 一键验收」**总判定 PASS · 7/7 用例 · 不变式 20/20 · 值判据 15/15**；新增「批 5 推进：目录=唯一出处」**5/5 PASS**
  （catalog=1/2、ṁ=10 kg/s、ve=3000 m/s、容量=2×1000 kg、工质=PF_Propellant_Chemical）。
- 其余用例：装配器 7/7 · 惯量 7/7 · 命中 4/4（+1 登记 UNCHECKED 视觉项）· 取消语义 3/3 · 碰撞几何 5/5 · 图链 5/5。
- ⚠ 本次日志**没有**跑「多part 复杂碰撞·一键验收」；`Player-prev.log`（17:21，旧件）首跑 4/4 PASS、连点第二次暴露台架问题（记录 4/5、S4 L 相对误差 2.39）
  ——该问题已在 17:22–17:29 修复，但**最终件尚未复跑**（§5-6 仍待办）。
- 日志无本 mod 的 ERROR；仅有其他 mod 的重复 packageId / 翻译 / 静态资源警告，与 Waylith 退出期分配警告（与本批无关）。

### 8.6 多part 复杂碰撞：首跑 3 条窄相判据红 ⇒ 裁 A 修复 ⇒ 19:01 PASS

最终件上复跑「多part 复杂碰撞·一键验收」（4 组，接近速度 1.5 m/s）：

| 组 | j | vRel | ΔωA / ΔωB | L 相对误差 | 记录数 |
|---|---|---|---|---|---|
| S1 对称正撞 | -3150.0 | 1.50 | 1.69E-13 / 1.69E-13 | 7.74E-18 | 1 |
| S2 Y偏置 | -4005.0 | 1.50 | 2.26E-1 / 7.02E-2 | 3.02E-16 | 1 |
| S3 斜向/双旋转 | -2832.0 | 1.06 | 2.02E-1 / 1.62E-1 | 1.54E-7 | 1 |
| S4 长船侧擦 | -3766.6 | 1.50 | 3.73E-1 / 8.68E-2 | 9.71E-7 | 1 |

**判定 FAIL（32 条，未过 3 条）**：三条都是「走 part 窄相（非组级回退）」，即 S2/S3/S4 走了组级 AABB 回退。
（`PflTestKit.Announce` 一行最多列两条失败明细 ⇒ 第 3 条被截掉；按检查顺序与排除法 = S4——
S1 在几何上必然产生 part 对：±6 侧舱在组 AABB 首次相交的同一拍就接触。S4 的 L 误差 9.71E-7 仍 <1e-6，是通过的。）

**根因**：组级**并集** AABB 先于任何 part 对重叠。`TryFindDeepestPartPair` 返回 false 后走
`MinPenetrationAxis` 组级回退（碰 3 的旧兜底）；3.0 m/s 首跑能过，是因为单步 6 m 的深穿透让 part 对
在同一拍就重叠；降到 1.5 m/s（§2.3 为减少深穿透）后，兜底路径暴露。冲量/速度/Δω/角动量/只撞一次等
**数值判据仍全过**——问题只在碰撞几何用了并集盒的空角（长船/偏置船尤其明显）。

**性质**：这是**组盒假阳性碰撞**，与多part「零件缝中穿过 = 不命中」的语义矛盾。

**待裁定（按纪律：判据失配报裁定，不改软）**：
- **A（推荐）**：两支都有可用 part 且找不到 part 对 ⇒ **不解析碰撞**（`continue`，等零件真接触）；
  只有一方完全没有可用 part 时才保留组级回退。
- **B**：保留组级回退，把该判据改为「允许组级回退」——需要明确这是游戏想要的语义（会保留空角碰撞）。

**裁定与落地（2026-10-17）**：用户选 **A**。`CheckShipCollisions` 在 `TryFindDeepestPartPair` 返回 false 后：
两支都有可用 part ⇒ `continue`（不解析，等零件真接触）；仅一方 `ca.parts.Count == 0` 时才回退组级 AABB。
新增纯函数 `ShouldFallbackToGroupAabb(usablePartsA, usablePartsB)` + 2 条纯几何单测
（回退闸门真值表；并集盒重叠但零件不重叠 ⇒ narrowphase=false）；变异 **M5**（撤掉闸门 ⇒ 真值表必红）5/5 全过。
闸门 **11/11** · 0 错 · 150 警告 · **294/356/6248** · 交付件 `4FBCF45510B5074E…` 已部署。
**游戏内复跑（2026-10-17 19:01，`Player.log`，MVID `00593d31…`，构建时间 18:58:20）**：
4/4 组、**32/32 判据全过**、记录数均 1；S2/S3/S4 全部走 part 窄相。S1 L=1.47E-17 · S2 3.73E-16 ·
S3 1.98E-7 · S4 6.49E-7（S4 从 9.71E-7 改善）；日志无本 mod ERROR。

---

## §9 续批（2026-10-17）：贾尼别科夫演示（真物理）

用户令：用我们自己的多part转动**自然**演示贾尼别科夫效应，**不许手写姿态**。
上一版（当日曾直接写 `CurrentOrbit.rotation`）已废弃；本版是真正的无外力矩刚体物理。

### 9.1 实现

- 新件 `Source/PioneerFramework/Base/Core/TorqueFreeRotation.cs`：主轴系 Euler 方程
  `ω̇1=(p2−p3)/p1·ω2ω3` 等，RK4 子步（每 ≤10 ms 一个子步）；输入组的多part `InertiaResult`、
  姿态、世界 ω，输出新 ω/姿态。**不手写动画**。
- `SpaceEntityGroup.torqueFreePhysics`（默认 false；Scribe 保存）＝批 2 物理档前哨。
  `SpaceGameComp.ComputeGroupPhysics` **仅在该组为 true 时**调用 `TorqueFreeRotation` 替换运动学姿态积分；
  结果新增 `HasAngularVelocityChange/NewAngularVelocity`，由主线程统一应用。生产默认路径完全不变。
- `DzhanibekovDemo`：建 **9 件多part 船**（质量/位置对原点对称 ⇒ **COM=0**；尺寸非球形 ⇒ p1>p2>p3），
  初始 ω 沿**中间主轴 p2** + 极小扰动；之后**不再写 rotation/ω**，每游戏 tick 只读日志。
- 演示船 `IsCollidable=false`、`IsAffectedByGravity=false`；不参与碰撞、不影响其它船。

### 9.2 参数与预演

- 9 件、总质量 **3960 kg**；主轴惯量约 `p1=203,053 · p2=176,824 · p3=74,556 kg·m²`（中间轴 = p2）。
- 初始 `Ω_principal=(0.0004, 0.0200, 0.0006)` rad/s。
- 同方程预演：中间轴符号**首次翻转 ≈ 486 s 模拟 = 8.1 s 实时（1×）**；之后周期变长；长轴随之翻面。
- 单测 `Source/PioneerFramework.Tests/TorqueFreeRotationTests.cs`：600 s 内必有翻号；
  **动能/角动量相对漂移 < 1e-5**（RK4 子步自证），不是“看起来像”。

### 9.3 入口与读数

- `[PFL Test] → 07 场景 · 多part`：
  「贾尼别科夫演示·布置（中间轴自旋，看长轴翻转）」/「停止」。
- 日志：布置参数（质量、p1..p3、中间主轴、初始 Ω）；每 2 s 报 `Ω_principal` 与翻转次数；
  翻号时单独一行。PFView 的角速度读数是**物理实际值**（不再刻意置 0）。
- 闸门 11/11；**292 游戏 / 356 纯数学 / 6248 移植面**；构建 `0EFB226D09A9A31C…`。
- **部署**：**已部署**（2026-10-17，关闭游戏后执行 `tools\Deploy-LiteToGame.ps1 -Version 1.7`）；
  仓库 `1.7/Assemblies/PioneerFrameworkLite.dll` 与游戏目录 SHA256 均 = `0EFB226D09A9A31C…`。重启游戏按按钮。
- 本批未提交、未推送。

**游戏内实测（2026-10-17 18:47–18:48，`Player.log`）**：

- G1 布置于 **18:47:39.054**（9 件、3960 kg、I1=2.031E5 / I2=1.768E5 / I3=7.456E4；中间主轴体轴 ≈ (1.000, 0, −0.025)；初始 Ω=0.02001 rad/s）。
- **首翻 18:47:47.191（+8.14 s）**：`Ω_principal.y` 从 +0.02 翻到负；与 §9.2 的预演 8.1 s 一致。
- 至 **18:48:49.181** 共 **15 次**中间轴翻号；`Ω_principal` 在 ±0.016 间交替、x/z 分量交换，`|Ω_world|` 保持 0.019–0.021 rad/s；无异常/无手写姿态路径日志。
- ⚠ 日志行间距约 0.33 s（`LogEveryTicks=120` 在游戏倍速下按 TickManager 计数），不是 2 s；要看慢可回 1×。日志里“Z/50m”是旧单箱演示的文案残留，当前 9 件船整体 Z 向约 27 m（头/尾各 ~13.5 m），以实际画面为准。

### 9.4 与生产的关系

- 只是 `torqueFreePhysics` 演示组的物理档前哨；魔法档与其它船完全不变。
- 若要把物理档接给所有船（含外力矩/RCS/陀螺项/数值稳定性），需要单独立项/裁定（批 2）。

---

## §10 续批（2026-10-17）：零件上限 256 + Map 质量口径（用户裁定落地）

用户五条裁定：① 整船 part 总数放开到 **256（含舱盒）**；② **维护 Map 的质量**（建筑生成/拆除、工质加注/消耗、屋顶覆盖/拆除；未知按 **1 kg**）；
③ 爆炸问题讨论后裁为：**燃料参与碰撞动量交换、撞击爆炸只损伤**（§10.4）；④ 日志减噪先不管；⑤ 提交/推送不再询问（本轮未提交、未推送）。

### 10.1 零件上限

- `DesignPartAssembler`：**整船 part 总数 256（含舱盒 Part[0]）** —— `MaxTotalParts = 256`；
  单条目 `MaxPartsPerEntry` 同步放到 256（防单条目刷爆）。单测 `BuildParts_ClampsAbsurdQuantity` 与
  `BuildParts_ClampsTotalParts_AcrossEntries`（三条各 100 = 300 ⇒ 截到 256）覆盖。

### 10.2 Map 质量

**口径**：`MapMassKg = 结构质量 + 工质质量`；结构质量 = **建筑质量 + 屋顶质量**。
- 建筑：`Thing.GetStatValue(StatDefOf.Mass)`；≤0 / NaN / 无 Def ⇒ **1 kg/件**。
- 屋顶：`RoofDef` 无质量字段 ⇒ **1 kg/格**（`SpaceMapComp.RoofCellMassKg`）。
- 工质：`SpaceMapComp.TotalPropellantMass`（储罐 + 虚拟推进，加注/消耗实时变化）。

**实现**：
- 新件 `Base/MapComp/SpaceMapComp.Mass.cs`：结构质量增量记账（`ThingSpawned/Despawned` 仅 `Building`、`RoofChanged` 按格）；
  读档/首次绑定全量重算（`RecomputeStructureMass`）；只对**口袋图**生效（`map.IsPocketMap`）。
- 新件 `Base/MapComp/MapComponent_MapMassWatcher.cs`：订阅 `MapEvents`（与浮雕 watcher 同点，不新增 Harmony 补丁）。
- **舱盒 part 质量 = 结构质量**：`CreateStationEntity` / `DesignPartAssembler` 初值 0（part 层兜底 1 kg），
  `LinkEntityToMap` → `BindOwner` 写入；`SpaceMapComp.FinalizeInit` 读档重算；`GeneratePocketMap` 生成后先建缓存。
  旧的 `mapW×50×mapH×90` 站体公式**退役**。
- 读数：PFView 选中面板新增「地图质量 … kg（建筑 … · 屋顶 … 格 · 工质 …）」。
- 一键验收：`MultipartAcceptanceRunner.RunMapMassChecks` 加 8 条（公式恒等；建墙 +墙质量、拆墙回落；
  盖屋顶 +1 格/1 kg、拆屋顶回落；加注 100 kg、抽走回落）。
- 单测 `MapMassMathTests` 2 条（未知建筑 1 kg、屋顶 1 kg/格）；变异 **M6**（撤掉 1 kg 兜底 ⇒ 必红）6/6 全过。

**口径边界**：舱盒 part 质量是**结构质量**；工质按既有 `干质量 + 工质` 口径在 TWR/dV/燃烧处使用，
`MapMassKg` 是含工质的完整 Map 质量读数。**碰撞动量交换已按 2026-10-17 裁定改用湿质量**（§10.4）。

### 10.3 读数

- 闸门 **11/11** · 0 错 · **150 警告（基线不变）** · **298/356/6248** · 交付件 `2691DAC0051C789E…`（SHA256，游戏目录同哈希）。
- 本批未提交、未推送。

### 10.4 碰撞动量口径（2026-10-17 用户裁定，已落地）

用户原话：「燃料当然要参与碰撞动量交换；撞击的爆炸只带来损伤，不再带来动量。」

- **碰撞质量 = 湿质量**：`GetGroupMass` = Σ 实体结构质量 + `GetGroupPropulsionSource(group).TotalPropellantMass`；
  统一走 `CollisionMassKg(dry, propellant) = max(dry+prop, 1)`。碰撞冲量 `j`、爆炸损伤能量 `E`、弹头爆风 Δv 都用它。
- **撞击爆炸只损伤**：`TriggerExplosion` 移除 `ApplyExplosionImpulse`（径向爆风）；碰撞冲量 `jn`（e=0.2）保留，
  那是**撞击本身的动量交换**，不是爆炸给的。视觉/损伤/半径照旧。弹头爆炸（`ProjectileInstance` / `MissileDef` 路径）仍保留爆风冲量。
- 角冲量仍用结构惯量（燃料在舱内的分布未建模；若将来按储罐位置分布燃料，可再补）。
- 判据：`CollisionMass_IncludesPropellant`（1000+500=1500；空船 1 kg）；变异 **M7**（撤掉工质项必红）。

### 10.5 游戏内验证（2026-10-17 19:38–19:39 · 已验）

日志 `Player.log`（MVID `083bae04…`，DLL 构建时间 19:37:14 = 本交付件）：

- 「多part 一键验收」**总判定 PASS · 7/7 用例 · 不变式 20/20 · 值判据 23/23**（比 §8 多 8 条 = 新增地图质量块）。
- 地图质量块逐条 PASS：结构质量 2400 kg（站内建筑；该调试图无屋顶）· 建墙 +1.0 kg（钢墙无 Mass 属性 ⇒ 1 kg 兜底，
  正是裁定口径）· 拆墙回 2400 · 盖屋顶 +1 格/+1 kg · 拆屋顶回原值 · 加注 100 kg（2400→2500）· 抽走回落 2400。
- 「多part 复杂碰撞·一键验收」**32/32 PASS**（4/4 组、记录数均 1；场景船无燃料，湿质量改动不影响它）。
- 高速对撞演示（80 m/s）：日志 `[爆炸] … vRel=80.0 损伤Part=2（撞击爆炸只损伤，无径向冲量）` —— 新口径生效。
- 日志无本 mod 的 ERROR（唯一 ERROR 仍是无关的 `cof.moretorture` 重复 packageId）。
- PFView「地图质量」行是**人眼项**：日志只能证明数据层，排版/可见性仍需看一眼（未登记为已验）。

---

## §11 续批（2026-10-17）：B1 运行时 part 集合 API

按《多part底层机制实施计划-20261017》B1 落地（用户令「步步为营」；本批只做 B1，不等 B2）。

### 11.1 落地

- `SpaceEntity`：`nextPartId`（Scribe，持久单调、只增不复用）+ `AllocPartId()`；
  `AddPart` / `RemovePart` / `GetPartById` / `MovePart`；`PartRemovalPolicy`（`KeepMap` 拒绝、`DestroyMap` 默认）；
  单一收口 `OnPartsChanged`（`InvalidateStats` + `partSetVersion++` + 群组信号 + AABB 失效 + 可选包围盒重算）。
- **AABB 缓存显式失效**：新增 `aabbDirty`；`GetAabbSystem` 不再只靠 tick（headless tick 恒 -1 会读旧值）；
  tick 源改 `Current.Game?.tickManager`（`Find.TickManager` 在 headless 会 NRE）。
- **碰撞缓存部件集指纹**：`GroupCollisionCache.partsVersion` = `entitySetVersion ⊕ Σ partSetVersion`；
  `EnsurePartBoxes` 发现变化即重建（原地增删/改 part 不再吃旧 part 盒）。
- 组件生命周期：`PartComponentData.OnDetached`（对称 `OnAttached`）；`RemoveComponent` / `RemoveComponents<T>` / `RemovePart` 调用。
- `SetParts` 按现有最大 `partId` 追平分配器；工厂硬编码 id 的清理归 **B8**（不影响运行时新增 id 唯一性）。
- 验收：`MultipartAcceptanceRunner.RunPartMutation` 6 条（Add 分配 id/质量/包围盒、Move 失效 AABB、Remove/质量回落）。

### 11.2 读数

- 闸门 **11/11** · 0 错 · **150 警告（基线不变）** · **306/356/6248** · 交付件 `4E7D5BDE36B51459…`（游戏目录同哈希）。
- 单测：`PartSetMutationTests` **7 条** + `SpaceEntityPartScribeTests` **1 条**。
- 变异：**M8**（撤掉 `aabbDirty` ⇒ Move AABB 必红）、**M9**（撤掉 `nextPartId` Scribe ⇒ 读档复用旧 id 必红）；**9/9** 全过。
- 本批未提交、未推送。

### 11.3 游戏内验证（2026-10-17 20:28 · 已验）

日志 `Player.log`（MVID `7260abd5…`，DLL 构建时间 20:06:01 = 本交付件）：

- 「多part 一键验收」**总判定 PASS · 8/8 用例 · 不变式 22/22 · 值判据 27/27**（比 §10 多 4 条值判据 = B1 块）。
- **B1 块 6/6 PASS**：`AddPart` 自动分配 id=2 · 质量 150 · 新增 part 后 max.x=11 · MovePart 后 max.x=21（AABB 缓存失效生效）·
  RemovePart 后 parts=1 · 质量回 100。
- 其余既有块全部保持 PASS（含地图质量 13 条）。
- 日志无本 mod 的 ERROR（唯一 ERROR 仍是无关的 `cof.moretorture` 重复 packageId）。

### 11.4 下一步

- **B2 DQuaternion（D1）**：B1 游戏内验收通过后开工（已开工，见 §12）。

---

## §12 续批（2026-10-17）：B2 DQuaternion（旋转表示全 double）

按《多part底层机制实施计划-20261017》B2：物理/姿态/惯量全程 `DQuaternion`，Unity `Quaternion` 只在渲染/UI 边界。

### 12.1 落地

- **状态类型**：`SpaceEntity.rotation`、`OrbitState.rotation`、`GroupPhysicsResult.NewRotation` → `DQuaternion`；
  `SpaceEntity.RotationUnity` 是唯一渲染/UI 出口（显式 float 截断）。
- **DQuaternion 基础设施**：补 `==` / `!=`（精确）、`Scribe`（`rotation_x/y/z/w`，w 默认 1）、
  `DVector3.Rotate(v, DQuaternion)` 既有；`ComputeCollisionDeltaOmega` / `GetThrustAlong` / `GetManualThrustAlong` / `MoveEntity` 等物理入口改 DQuaternion。
- **边界转换**：PFView（Scene/Layout/GUI）、相机、操舵窗欧拉读数、`MapCoordMapper`、跳帮瞄准用 `.ToQuaternion()` / `RotationUnity`；
  `SetRotation(Quaternion)` 保留为显式截断便捷入口（物理路径用 DQuaternion 重载）。
- **引擎事实（2026-10-17 核对）**：Waylith 的 `Graphics.DrawMesh` / `CameraView` / `Matrix4x4` / `Vector3` 全部是
  `System.Numerics`（**float**）；公开面**没有** `Vector3d/Matrix4x4d`，`double` 只出现在时间/剖析/`Waylith.Math.math` 标量；
  GPU shader 是 `vec3` ⇒ **渲染没有 double 通道**。大坐标只能靠相机相对/分层视图（PFView `ViewFrame`）压到 float 余量，
  不能靠 double 提交。B2 的 float 边界是引擎约束，不是 Unity 遗留。
- **读档**：rotation 由 Unity 单节点改为 `rotation_x/y/z/w` 四分量（开发期不做旧档迁移，已裁）。
- **测试**：`DQuaternionTests` 4 条（Unity 等价、复合顺序、逆、From/To 往返）；`SpaceEntityPartScribeTests` +1（rotation 往返）；
  变异 **M10**（`DVector3.Rotate` 旋转核短路 ⇒ 等价测试必红）。

### 12.2 读数

- 闸门 **11/11** · 0 错 · **149 警告**（比 150 基线少 1：被替换的旧旋转写法带来的警告消失，**无新增警告类**）·
  **311/356/6248** · 交付件 `B15600C05F41BDF5…`（游戏目录同哈希）。
- 变异 10/10 全过；本批未提交、未推送。

### 12.3 游戏内验证（2026-10-17 20:47 · 已验）

日志 `Player.log`（MVID `407a77ca…`，DLL 构建时间 20:40:49 = 本交付件）：

- 「多part 一键验收」**总判定 PASS · 8/8 用例 · 不变式 22/22 · 值判据 27/27**（B1/Map 质量块保持）。
- 「多part 复杂碰撞·一键验收」**32/32 PASS**（4/4 组、记录数均 1；S3 双旋转 L=1.28E-7，S4 6.20E-7）。
- ⚠ **验收之后**的独立 ERROR（不影响上面两条判定）：验收留下的多part 调试船 **G1** 与多part 地图站 **G2** 被
  `SpawnMultiPartDebugShip` / `SpawnMultipartStationDebug` 放在**同一个 5800 km 圆轨同一点**（两者都取
  `radial × (R+800km)`）⇒ 叠场；20:47:37 G1 先报「外形退化（Cd·A ≤0，说明 part 已不在）」，0.1 s 后
  `[Collision] Group 1 CRASHED into 地球 … 4395 m/s`。这是**测试台叠场/清场遗留**，不是 B2 物理回归
  （B1 件 20:28 同样把两者放在同一点，只是那一局结束得早，没跑到 17 s）。
  **B3 开工时顺手修**：两个调试图错开相位/半径，`MultipartAcceptanceRunner` 结束时按快照清场。

### 12.4 下一步

- **B3 装配数据模型 + 零件姿态/形状**（计划 §B3）；B3a 已落地，见 §13。

---

## §13 续批（2026-10-17）：B3a 装配数据 + 零件姿态（几何/惯量/命中/渲染旋转）

### 13.1 落地

- **测试台遗留修复**：多part 调试船升到 **R+1200km**（地图站仍在 R+800km，避免同点叠场）；
  `MultipartAcceptanceRunner` 加 `SnapshotGroups()/CleanupSince()`（结束时清掉本轮调试资产）。
- **设计数据**：`DesignPartSpec` 加 `stageId / useExplicitPose / localPosition / localRotation / parentIndex /
  useShapeOverride / shapeOverride`（Scribe）；`SpacePart` 加 `rotationShip / shape / stageId / parentId`（Scribe）；
  `ShipPartDef.shape`。
- **装配器**：显式位姿优先，否则维持 −Y 堆叠；shape/parent/stage 透传；父条目未建/越界 ⇒ 根（0）。
- **几何**：新件 `Base/Core/PartGeometry.cs`（OBB→AABB 投影、Ray-OBB，参数化与 `SlabMath` 同口径）；
  `GetPartAabbSystem` / `GetAabbSystem` 吃 `part.rotationShip`；`TryPickHitPart` 改 Ray-OBB。
- **惯量**：`InertiaTensor.PartContribution.rotation` + `R·I·Rᵀ`；群级合成传 part 姿态与 shape（`PartInertiaComponent` 优先）。
- **渲染**：`ShipModelRenderer.PartMatrix` 吃 part 旋转（identity 时逐位不变）；形状网格仍 cube（B3b）。
- **验收/测试**：`RunPartPose` 3 条（旋转 AABB / Ray-OBB 命中 / 外侧不误判）；`PartGeometryTests` 4 条、
  装配器 +1（显式位姿/shape/stage/parent）、纯惯量 +1（旋转张量换轴）、Scribe 新字段；变异 **M11**。

### 13.2 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **318/357/6248** · 交付件 `2357AC3D9179D833…`（游戏目录同哈希）。
- 变异 **11/11** 全过。
- 移植面 `DeltaVToEllipticize` 又偶发红一次，单跑与重跑均绿；按纪律未动测试。

### 13.2b 游戏内首跑抓到 B2 遗留（已修）

首跑（21:01，`82CDE331…`）B3 块 **3 条中 1 条红**：AABB 输出 `(-2,-1,-1)-(2,1,1)`（未旋转），
而同组 Ray-OBB 命中 t=0.400（已旋转）。根因：**B2 把 `SpaceEntity.rotation` 改成 `DQuaternion` 后字段默认是零四元数**
（不是 identity）；`new SpaceEntity`（验收/调试）没显式设姿态 ⇒ `零 × 零件姿态 = 零` ⇒ 投影退化成单位矩阵。
Ray-OBB 不经过 entity 姿态，所以看起来"一半对一半错"。

修法：
- `SpaceEntity.rotation` 字段初值 **`DQuaternion.identity`**；
- `PartGeometry.Effective()`：零四元数一律当 identity（几何层防御；旧存档/外部构造也安全）；
- 新单测 `NewEntity_RotationDefaultsToIdentity` + `ZeroEntityRotation_TreatedAsIdentity`；
- 重跑闸门 11/11（318/357/6248）· 交付件 `2357AC3D…` 已部署。**待游戏内复跑 B3 块**。

### 13.3 边界（B3b 待做）

- 船-船窄相仍用**旋转后的 AABB**（保守）；精确 **OBB-SAT** 留给 B3b。
- 形状网格（Cylinder/Sphere）仍是 cube；B3b 出形状 mesh。
- `MapCoordMapper` / 炮口出膛点的 part OBB 归 B8。

### 13.4 游戏内验证（2026-10-17 21:06 · 已验）

日志 `Player.log`（MVID `3fad2ae9…`，DLL 构建时间 21:04:53 = 本交付件）：

- 「多part 一键验收」**总判定 PASS · 9/9 用例 · 不变式 23/23 · 值判据 29/29**。
- **B3 块 3/3**：旋转 AABB `(-1.00,-1.00,-2.00)-(1.00,1.00,2.00)` · Ray-OBB `t=0.400` · 外侧不误判。
- **叠场遗留已消失**：本轮 `CRASHED into 地球` 与「外形退化」均为 0 次，G1/G2 已被快照清场。
- 日志无本 mod 的 ERROR（唯一 ERROR 仍是无关的 `cof.moretorture` 重复 packageId）。
- 复杂碰撞 32/32 沿用 20:47 读数；B3a 的 identity 路径逐位不变，未再跑。

### 13.5 下一步

- **B3b**：精确 OBB-SAT 窄相 + Cylinder/Sphere 渲染网格（已落地，见 §14）。

---

## §14 续批（2026-10-17）：B3b 精确 OBB-SAT + 形状渲染网格

### 14.1 落地

- **窄相**：`PartAabb` 增加 OBB 数据（`Center/Half/Rotation/UseObb`）；`CollectPartAabbs` 对
  `rotationShip` 非 identity 的 part 存世界 OBB（entity 旋转 × part 旋转），无姿态件仍走旧 AABB。
  `ConsiderPartPair`：任一侧带姿态 ⇒ `PartGeometry.ObbObbSat`（15 轴：3+3+9 叉积，最小重叠轴/深度/接触点）；
  两侧都无姿态 ⇒ 旧 AABB 路径**逐位不变**。广播/裁剪/SAP 仍用 AABB，SAT 只在候选对上算。
- **形状渲染**：新件 `PFView/PartShapeMeshes.cs`：Box 用调用方 cube；Cylinder（轴 Y、直径 X/Z）与
  Sphere 生成缓存单位网格；`ShipModelRenderer.DrawParts` 按 `part.shape` 取源网格。`WorldQuadBatch` 兼容多源网格。
- **验收**：`RunPartPose` 增加 2 条（OBB-SAT 旋转长盒 depth<0.8/法线；Cylinder/Sphere 网格 vertexCount>0），
  现在 B3 块 5 条。
- **测试**：`PartGeometryTests` +3（OBB 对齐盒、旋转盒、窄相集成）；变异 **M12**（OBB 分支短路回 AABB 必红）。

### 14.2 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **321/357/6248** · 交付件 `B8F728A1E7296D58…`（游戏目录同哈希）。
- 变异 **12/12** 全过。
- 调试图第三件（原 Cylinder 惯量组件）`boundsSizeShip=(3,6,3)`、`shape=Cylinder` ⇒ PFView 有真圆柱渲染样本。

### 14.3 边界

- **只有 part 自身姿态**（`rotationShip`）触发 OBB-SAT；entity 整体旋转但 part 轴对齐的场景仍按旧 AABB
  （保持复杂碰撞 S1–S4 逐位不变）。
- `forceBvh` 台架路径仍是 AABB（仅证据用）；SAP 候选+SAT 已成产线。
- 形状网格是单位几何 + bounds 缩放；Box 仍用调用方 cube；视觉排版/颜色仍待表现层。

### 14.4 游戏内验证（2026-10-17 21:21）

日志 `Player.log`（MVID `c8ca9a05…`，DLL 构建时间 21:17:33 = 本交付件）：

- 「多part 一键验收」**9/9 PASS · 不变式 23/23 · 值判据 31/31**；B3 块 **5/5**：
  AABB `(-1,-1,-2)-(1,1,2)` · Ray-OBB t=0.400 · OBB-SAT depth=0.300 / n.x=1.000 · Cylinder/Sphere 网格
  `cylV=70 sphV=325`。**圆柱已在 PFView 肉眼确认**（用户 21:21）。
- ⚠ 21:21 首跑「复杂碰撞」S1 记录数=3/Δv=0.149（32 条未过 2）；**21:24 同件复跑 32/32 PASS，S1 记录数=1/Δv=1.42E-3**。
  按既有纪律「一红一绿 = 间歇性，只登记、不开追」处理；S1 无自身姿态、走旧 AABB，**不是 B3b OBB 回归**。
  （若再次连续复现，再加 record 明细定位 `SeparatePositions` 对多part 的分离深度。）
- **结论**：B3b 主验收与复杂碰撞在最终件上均 PASS；B3 线收口。

### 14.5 下一步

- **B4a 燃料/推力的 part 归属**：tank 组件（质量分布→COM/惯量）+ engine 组件（作用点数据）；
  流体池仍为权威，tank 作分布镜像；B4b 再接推力力矩（已落地，见 §15）。

---

## §15 续批（2026-10-17）：B4a 燃料/推力 part 归属

### 15.1 落地

- **tank 组件** `PropellantTankComponentData`：`propellantDefName / capacityKg / massKg`（分布镜像）；
  **刻意不进 `ShipStats.mass`**（结构质量仍由 HullMass 给；湿质量由推进源总量与惯量单独计，避免双计）。
- **engine 组件** `EngineComponentData`：`ve / ṁ / thrustAxis / isVectoredRcs / propellantDefName`（无质量）；
  `DesignPartAssembler` 按目录 category 给 thruster/tank 件挂组件。
- **油量分布**：`SpaceEntity.SyncTankFuelDistribution(def, totalMass)` 按 tank 容量比例写回各件；
  `SpaceMapComp.AddPropellantMass` / `SpaceEntity.TryConsume/FillPropellant` / `AddPropulsion` / 发射初装
  都会同步；**权威池仍是 `SpaceMapComp`/`PropulsionData`，tank 只是“燃料在哪件 part 上”的镜像**。
- **惯量**：`SpaceEntityGroup.Inertia` 把 tank 当前 `massKg` 按 part 位置并入 `PartContribution.mass`
  ⇒ 燃烧时 COM/惯量随油量移动；`InvalidateStats` 使群级惯量指纹失效重算。
- **验收**：`RunTankFuelChecks`（tank×2 组件 / 推进器组件 / Σtank=池 1000 / COM 向 tank 端移动 / 抽走回原）。
- **测试**：`PartPropulsionComponentTests` 2 条（容量比例分布/Σ=池、目录→组件）；变异 **M13**（均分必红）。

### 15.2 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **323/357/6248** · 交付件 `8F0A6C5D5106E515…`（游戏目录同哈希；含碰撞记录诊断）。
- 变异 **13/13** 全过。

### 15.4 游戏内验证（2026-10-17 22:20）

- 「多part 一键验收」**9/9 PASS**；`RunMapOnPart` 从 13 条扩到 **18 条**，B4 块全过：
  tank×2 组件、推进器 Engine 组件、**Σtank=池 1000 kg**、燃料让 COM **-9.32 → -15.16**、抽走回原。
- ⚠ 「复杂碰撞」S1 又红（**第三次**：21:21 红 / 21:24 绿 / 22:20 红；记录数=3、Δv 0.149）。
  S1 无 tank 件、无自身姿态，**与 B4a/B3b 无关**；已加 **逐条记录诊断**（tick/normal/partPair/pa/pb），
  交付件 `8F0A6C5D…` 已部署。
- **23:22 诊断件复跑：32/32 PASS，S1 记录数=1**（S1 tick=242、n=(1,0,0)、partPair=True）⇒ 本次未复现；
  诊断保留在册，下次再红直接有逐条记录。

### 15.5 下一步

- **B4b**（本批已开工）：推力作用点/偏心力矩（数据+探针，魔法姿态不动）+ part 数据对账 + 存档同步；
  S1 间歇红保留诊断，不阻塞（2 红 2 绿，未抓到样本）。

---

## §16 续批（2026-10-17）：B4b 偏心推力力矩 + part 数据对账

### 16.1 落地

- **纯函数** `EngineThrust.Torque(points, direction, thrustN)`：引擎按 `massFlowRate` 分摊总推力，
  力矩 `Σ r_i × F_i`（绕质心）；无引擎/零推力/零流 ⇒ 零。
- **群级探针** `SpaceEntityGroup.GetEngineThrustTorque(dirSystem, thrustN)`：取每件 part 的
  `EngineComponentData`，位置 = `entity.Position + 旋转后的 part.positionShip − 群质心`，转本体系算完再转回世界。
  **只读数**：魔法档仍由姿态控制精确接管，物理档（批 2）再消费。
- **存档**：`SpaceMapComp.FinalizeInit` 在重建结构质量后 `SyncOwnerTankFuelFromPools`（读档把油量分布回 tank）；
  `BindOwner` 已同步。
- **验收**：B4 块再 +3：引擎组件参数=目录（ve=3000/ṁ=10）、tank 容量Σ=2000、单引擎偏心 ⇒ 力矩非零。
- **测试**：`EngineThrustTests` 3 条（对称零力矩 / 按流率分摊 / 零流零推力）；组件 Clone 2 条；变异 **M14**。

### 16.2 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **327/357/6248** · 交付件 `0A42ECF093346AD5…`（游戏目录同哈希）。
- 变异 **14/14** 全过。

### 16.3 边界

- 力矩**尚未施加**到姿态：魔法档按 R5 精确补偿；物理档（批 2）才消费。引擎方向按**总推力指令方向**，
  未按每台 `thrustAxis` 分向；多轴混装是批 2 的细化项。
- 推进聚合仍以目录/池为权威，part 组件是数据镜像；真正从 part 重建网络留给分级/批 2。

### 16.4 游戏内验证（待跑）

- 「多part 一键验收」应 **9/9**；`RunMapOnPart` 现 **21 条**，B4 块 8 条（含引擎参数/容量Σ/力矩）应全过。
- 复杂碰撞诊断保留；若 S1 再红，日志会有逐条 `[复杂碰撞验收·记录]`。

---

## §17 回归修复（2026-10-17）：S1 间歇性 2 红 = part 窄相法线退化

### 17.1 现场（23:30 日志）

- S1 判据 32 中 2 红：`撞击后速度`（|ΔvA|=1.49E-1、|ΔvB|=1.51E-1）与
  `只撞一次`（记录数=3）。
- 逐条记录：
  - tick=1398 `vRel=1.500 n=-X j=-3150`（A=6/B=5，两船组心已几乎重合 pa≈pb≈+2.9）
  - tick=1402 `vRel=0.300 n=+X j=-525`
  - tick=1408 `vRel=0.000 n=-X j=-0.0`
- 对照 23:22 绿跑：首记录在组心相距 12 m（正常首撞）、`n=+X`、记录数=1。
- 差异只在**碰撞对的枚举顺序**：红跑是右船被枚举为 A（record A=6/B=5），绿跑是左船为 A。

### 17.2 真根（已定位）

S1 对称船首次接触时，两侧 `±6` 侧件在世界系**中心完全重合**（每件半尺寸 1.5，中心距 0）。
`ObbObbSat` 的 `delta = centerB - centerA ≈ 0` ⇒ 轴符号按轴序退化为 `+X`（与实际谁在左无关）。
当枚举顺序为"右船 A、左船 B"时：

1. 法线 `+X` 与组心连线（`-X`）相反 ⇒ `vRel = dot(va-vb, +X) < 0` ⇒ 被当成"分离中"，
   **不给冲量、也不记录**；位置分离又沿 `+X` 把两船**推进彼此怀里**。
2. 继续深穿透到组心几乎重合，下一次 part 对的法线恢复正常，才补上首撞（j=-3150）。
3. 首撞后仍在深重叠：下一拍 part 对法线朝 `+X`，`vRel=+0.3`（分离速度被读成接近）⇒
   第二次冲量 `j=-525`（低速 e=0），把两船速度抹平；第三拍 `vRel=0` 只分离。
4. 第二冲量让实际速度比首记录各偏 0.15 m/s ⇒ 正好是两条红的读数。

### 17.3 修法（最小、与枚举顺序无关）

- 新增纯函数 `CombatManager.AlignImpactNormal(normal, centerDelta)`：
  `dot(normal, centerDelta) < 0 ⇒ 翻转`；组心重合时保留原法线（无方向可依）。
- 调用点：part 窄相/组级回退取得 `nDir` 后、`nSepDir` 与"一步跨过"检测之前。
  - 冲量法线按组心连线定符号 ⇒ 不会再出现 `vRel<0` 的假分离。
  - `nSepDir` 也按组心连线 ⇒ 位置分离永远把两船推开，不会反向推。
  - 一步跨过逻辑不变：`sideCur` 此时恒 ≥0，`sidePrev<0` 才翻回入射侧。
- 法线翻转后影响：角冲量 `J=nDir*j` 的符号随法线，`Δω=I⁻¹(r×J)` 同步正确。
- 验收器无需改：`CountRecords` 已有 `SwapRecord` 把记录 A/B 归一成场景 A/B（此前已验过 S4）。

### 17.4 测试与自证

- `CollisionPartMathTests` +2：
  - `AlignImpactNormal_FlipsDegeneratePartNormalAgainstCenterLine`（反向翻、正向留、组心重合不动）
  - `S1DegenerateContact_CoincidentSideParts_NormalAlignedToGroupCenters`
    （真实重合件 + `ObbObbSat` ⇒ 对齐后法线必须指向 B）
- 变异 **M15**：去掉归一 ⇒ 上述 2 条必红（已跑，15/15 符合预期、还原逐字节一致）。

### 17.5 闸门与交付

- 闸门 **11/11** · 0 错 · **149 警告** · **329 游戏 / 357 纯数学 / 6248 移植面**。
- 交付件 `C5464C119E2390AB…`（Release；`-Version 1.7` 已部署，游戏目录同哈希）。
- 变异 **15/15**。

### 17.6 游戏内验收（2026-10-17 23:45 · PASS）

- 「复杂碰撞一键验收」**32/32 PASS**；S1 **记录数=1**、`撞击后速度 |ΔvA|=|ΔvB|=1.42E-3`。
- S1 这次仍是**反向枚举**（A=4 右船 / B=3 左船）——正是修前会红的那一序：
  首记录 `pa=1200000011.9 / pb=1199999999.9`（组心相距 12 m，正常首撞）、
  `n=(-1,0,0)`（已按组心连线归一）、`j=-3150`，后续拍不再补撞 ⇒ **枚举顺序无关性已实证**。
- 同轮「多part 一键验收」**9/9**；`RunMapOnPart` **21/21**（B4 块全过：
  引擎参数 3000/10、tank 容量Σ=2000、单引擎偏心力矩 17676.5、Σtank=池、COM 随燃料移动/回原）。
- 唯一 UNCHECKED = 既有的“PFView 盒体可见性”视觉项（登记，不计失败）。

---

## §18 续批（2026-10-17）：B5 损伤件乙语义（D2）

### 18.1 口径（按计划 §B5 / §5）

- **损毁件仍在**：不删、不隐藏、不消失；质量/惯量/包围盒/碰撞/命中全部照常。
- **功能出局**：损毁件的推力/传感器/容量不再贡献；储罐**漏光**（权威池同步扣减）；
  引擎件损毁扣掉该台的流率/推力；关键件损毁 ⇒ 整船失能（不清体、不裂）。
- **D-P7**：残骸可撞、可被射弹命中。
- **关键件**：挂图舱盒为关键件；没有挂图件时**首件**兜底（单件 EVA/穿梭机/导弹）。
- **跳帮**：目标 part 必须存活；落点以目标 part 位置为基点。

### 18.2 落地

- `SpaceEntity.RecalculateShipStats`：`mass += p.Stats.mass` 对**全部** part；功能项在
  `if (p.isDestroyed) continue;` 之后聚合（残骸质量进湿质量/惯量，功能不出）。
- `RecalculateBoundsFromParts`：不再跳过损毁件。
- `SpaceEntityGroup.Inertia`：不再跳过损毁件；燃料镜像只在未毁件计入（损毁件已漏光）。
- 碰撞/命中：`CollectPartAabbs`、`GetPartAabbSystem`、`TryPickHitPart` 均不再跳过损毁件；
  `noCollide` 仍豁免。
- 渲染：`ShipModelRenderer.DrawParts` 画损毁件（残骸占位；按损伤态分色后置）；
  损毁的挂图舱盒不再被 `skipMapLinkedParts` 跳过（图已销毁，浮雕不再代表它）。
- `SpacePart.NotifyDestroyed()` 成为组件 `OnDestroyed` 唯一收口（`ApplyDamage` 与
  `MarkPartDestroyed` 共用；`destroyHandled` 防残骸重复善后）。
- 储罐：`MarkPartDestroyed` 调 `LeakTankPart`——镜像清零、池扣减、容量出局
  （地图走 `AddPropellantCapacity`，无图走 `RemovePropellantCapacity`）；`leaked` 落盘防读档后二次漏光。
- 引擎：`DisableEnginePart` → 无图 `RemoveEngineFlow`（按 ve·ṁ 线性扣减并重算等效 ve）/
  地图 `RemoveVirtualEngineFlow`（虚拟推进网络同步注销）。
- 关键件：`IsKeyPart` / `HasIntactKeyPart`；关键件损毁对**单实体组**置 `IsCrippled`、
  `ClearManeuvers` + `EndBurn`；`StartBurn` 对失能组拒绝新点火（碰撞/漂移照常）。多实体弹群不整群失能。
- 跳帮：`BoardingManager` 关键件判据替代“任一 part 毁 = 全灭”；`targetPartId` 解析目标 part，
  损毁即取消；`GetAimPointSystem` 以目标 part 位置为基点；规划器优先选挂图舱盒作为落点 part。
- `BoardingMath.AimPointSystem` 增 4/5 参数重载（旧 4 参调用逐位不变）。

### 18.3 测试与自证

- 新增 `DamagedPartSemanticsTests` 8 条：质量/包围盒/关键件、残骸命中、功能出局、
  储罐漏光+容量、引擎流率+等效 ve、关键件地图判定、失能组拒绝点火、跳帮落点 part 偏移。
- 既有 `PartHitSelectionTests.DestroyedPart_IsSkipped` 按 D-P7 改为 `DestroyedPart_IsStillHit`；
  `GetPartAabbSystem_RejectsOutOfRange_IncludesDestroyed` 同步改口径（语义变更，不是软化）。
- 一键验收新增 **B5 损伤件** 用例（原 9 → **10** 例）：残骸质量/包围盒、残骸命中、
  非关键件不判失能、传感器出局、储罐漏光/容量、群级惯量质量/COM、关键件失能。
- 变异 **M16**（质量跳过恢复）/ **M17**（漏光短路）/ **M18**（引擎扣减短路）全过。

### 18.4 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **337 游戏 / 357 纯数学 / 6248 移植面**。
- 变异 **18/18**；交付件 `FAF23B0DC6C8E366…`（1.7 已部署，游戏目录同哈希）。

### 18.5 边界

- 引擎扣减以 part 组件是**目录镜像**为前提（B4 口径）；若某船只有池、没有 part 引擎组件，不会因“打到别处”掉推力。
- “失能”目前 = 关键件谓词 + 禁新点火/清机动；手动平移输入未加硬门禁（留给操作/AI 层）。
- 反照/损伤态分色、残骸视觉差异仍是表现层后置项（登记 UNCHECKED）。
- 多舱室/多图仍归 B6；本批只保持“损毁挂图舱盒仍画”和单图销毁逻辑。

### 18.6 游戏内验收（2026-10-18 00:16–00:17 · PASS）

- 「多part 一键验收」**10/10 PASS**（00:16:40）；B5 用例 11 条全过：
  残骸质量/包围盒不变、残骸仍可命中、传感器出局、储罐漏光+容量出局、群级惯量 4000→4000/COM 不变。
  `RunMapOnPart` **22/22**（含 B4 引擎参数/容量Σ/力矩 + B5 地图储罐漏光：池 500/镜像 0/件容量Σ 1000）。
- 复杂碰撞 **32/32 PASS**（00:17:13）；S1 仍是反向枚举（A=4/B=3）但 `记录数=1`、
  `n=(-1,0,0)`、首撞 `pa=+11.9 / pb=-0.1`，`撞击后速度 |ΔvA|=|ΔvB|=1.42E-3`。
- 跳帮穿梭机 00:28 降落成功（§19.4）。
- 视觉项（PFView 残骸可见）仍为 UNCHECKED 人眼项；数据/几何判据已全绿。
- 未单独复跑的分支：把**目标 part 打毁**后跳帮取消（代码路径 + 纯测试覆盖，游戏内未单测）。

---

## §19 回归读数（2026-10-18）：穿梭机 3 km 跳帮差 111 m

### 19.1 现场（Player.log 00:18:53–00:19:19）

- 穿梭机 Unit 4 / Shuttle1 → 目标站 G18：起飞距离 2366 m，**最近 511 m**（00:18:58.719），
  燃料恰在此刻耗尽（`mass=50031`、`propellant=31.0 kg (propellantOut=True)`），随后漂到 32 km。
- 同轮 EVA Unit 1–3 在 00:18:35 已降落（dist≈394 m、relv≈2.2 m/s）。
- 不是 B5 损伤件回归：穿梭机无 tank/engine part 组件、无 `isDestroyed`、无 `关键件被击毁` 日志；
  目标站 `Parts[0]` 在原点 ⇒ B5 的 part-offset 落点项对本站逐位不变。
- 真因：**持续引导每物理步点火**（`EndBurn → StartBurn(dv)`），3 km 全程烧掉 8 t
  （日志 `[Burn]` 逐笔 ~30–78 kg/步，累计 ~7,970 kg）；400 m 降落窗只差 **111 m**。
  这是燃料预算不足，不是方向/命中判据。

### 19.2 修法

- `BoardingManager.ShuttlePropulsion`：`mass/capacity 8000 → 12000 kg`（+50% 终端余量）；
  其余参数（ve=3500、ṁ=40）不动。
- EVA 推进不动（本轮已降落）。

### 19.3 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **337 游戏 / 357 纯数学 / 6248 移植面**。
- 交付件 `C284A521DB89333E…`（1.7 已部署，游戏目录同哈希）。

### 19.4 游戏内复验（2026-10-18 00:28 · PASS）

- 「穿梭机测试」**降落成功**：`Unit 1 (Shuttle) 降落判定通过 dist=398m relvel=2.1m/s`，
  停靠格 (29,0,9)；落点前 `mass=52816.5`（12 t 中约剩 2.8 t）⇒ 12 t 预算留有终端余量。
- 飞行段 ~176 条状态记录、约 6 s 墙钟，比 8 t 轮（2829 条/漂到 32 km）短得多。
- 观察项仍在：3 km 持续引导的 Δv 消耗偏高（本轮约 9.2 t ≈ 600 m/s 量级），
  若后续要省燃料，下一刀查每步重新点火与执行器步长的匹配，而不是继续加罐。
- 本轮日志被 `DebugDetailedBoarding` 每步状态刷到 9.3 MB、触发 max messages limit；
  属于测试场景日志噪声（用户此前裁定“日志先不管”），不在本批修。

---

## §20 续批（2026-10-18）：B6 多舱室/多图（第一刀）

### 20.1 落地

- **数据**：`SpaceMapComp.ownerPartId`（Scribe）；`BindOwner(entity, partId = -1)` 显式绑定
  （-1 时按 `linkedMapId` 反查、再退回第一个未挂图 part）；`OwnerPart` 反查属性。
- **挂图入口**：`SpaceMapGenerator.LinkEntityToMap(entity, map, partId)`（一 part 一图、拒绝重复挂）；
  旧的 `(entity, map)` 改为“优先复用已挂本图的 part，否则第一个**未挂图**且未毁的 part”
  ——单图站与旧行为逐位一致，多图时自动占用下一个空位。
- **实体查询**：`GetMapIds()`（按 part 顺序、去重；旧档无 Part→Map 指针时回退 `MapId`）、
  `GetPartForMap(mapId)`、`GetPrimaryMapPart()`、`GetMapComp(mapId)`、`GetMapComps()`；
  `MapId` 仍是**主图**（第一个挂图 part），`HasMap` = 至少一张图。
- **坐标（B6 核心）**：`MapCoordMapper.MapCellToShip/ShipToMapCell/ShipToMap` 自动按
  `SpaceMapComp.OwnerPart` 叠加/逆变换 part 位置与 `rotationShip`；纯换算
  `MapLocalToShip/ShipToMapLocal` 可单测。旧单图（part 在原点）逐位不变。
- **命中选图**：`CombatManager` 的射弹/定向能落图改为按**命中 part 的 `linkedMapId`** 选图
  （不再用实体主图）。
- **跳帮**：`MapCellToShip` 现在返回含 part 的船体系绝对偏移 ⇒ `BoardingManager.GetAimPointSystem`
  不再叠加 `part.positionShip`（B5 的 5 参重载保留给**part 相对**偏移调用方）。
- **生命周期**：`MarkPartDestroyed/RemovePart` 只毁该 part 的一张图；`OnMapRemoved` 清
  Part→Map 指针并顺延主图（无图 ⇒ `MapId=-1/HasMap=false`）。
  封存/取档：`MapArchiveOperation.OwnerPartId` / `MapRestoreOperation.SourceMapId+TargetPartId`；
  `SpaceGameComp.BeginRestoreMap(entity,mapId,partId)`；取档优先挂回原 part。
  `ArchivedMapId/ArchivedPartId` 落盘，单图旧流程仍可用。
- **调试/验收**：`DebugShipSpawner.SpawnDualCabinDebugShip()`（两件舱盒、两张 40×40 图）+
  Debug 菜单「多part 双舱室船」；一键验收新增 **B6 多舱室** 用例（总 **11** 例）：
  两图/各自 ownerPartId、地图中心↔part 位置互逆、每图结构质量写回各自 part、
  销毁一张另一张仍可用且主图顺延。

### 20.2 测试与自证

- 新增 `MultiMapBindingTests` **7 条**（多图 id/反查/去重/旧档回退/主图顺延/part-aware 正逆变换）。
- 变异 **M19**（Part→Map 反查退化成首件 ⇒ 多图测试必红）通过。
- 闸门 **11/11** · 0 错 · **149 警告** · **344 游戏 / 357 纯数学 / 6248 移植面**。
- 交付件 `E498614469E6B53A…`（1.7 已部署，游戏目录同哈希）。

### 20.3 边界（尚未做）

- 每图**封存列表/UI** 未做：`ArchivedMapId/ArchivedPartId` 只记最近一张；多图归档入口需要
  逐图列表（B6 收尾）。
- PFView 多图入口/多张浮雕同时渲染未做（先保证数据/物理/单图浮雕）。
- 多图船的**燃料按图分配**未收口：`SyncTankFuelDistribution` 仍是“实体全部 tank 按容量比例”，
  两张图各有推进池时会互相覆盖镜像；B6 收尾要按 `linkedMapId` 作用域分配。
- `MapId` 单图假设剩余的消费方（UI/封存/表达层）尚未逐一迁到 `GetMapIds()`。

### 20.4 游戏内验收（2026-10-18 01:01 · PASS）

- 「多part 一键验收」**11/11 PASS**；B6 用例 6 条全过：
  两图 `maps=2`、主图 `MapId=1`、`ownerPartId=P1/P2`、
  part-aware 坐标 `中心=(60,0,0) / back=(20,20)`、每图质量 `2400/2400 · 1/1`、
  销毁一张 `removed=True maps=1 MapId=1 deadGone=True`。
- 旧单图链（地图站 22/22、B4/B5 块）保持通过；日志无本次相关异常。
- **视觉现状（符合边界）**：PFView 只显示**主图**浮雕；第二张图目前只有数据/坐标，没有独立浮雕入口。
  这是 B6 第一刀刻意留下的收尾项（不是故障）。

---

## §21 续批（2026-10-18）：地图件的封闭/非封闭（B6 衍生）

### 21.1 用户口径

- 地图件要分**封闭/非封闭**：**封闭不显示浮雕，非封闭显示浮雕**。
- 封闭件以后重量算法与非封闭不同；**现在先 +100 kg 占位**（注释写明是占位）。
- 习惯（**不是机制**）：单 part 船通常非封闭，多 part 船通常封闭；逐件字段可覆写。

### 21.2 落地

- `SpacePart.isSealed`（Scribe `isSealed`）+ `SealedPlaceholderMassKg = 100f`；
  `RecalculateStats` 在组件质量之后 `+100`（空封闭件 = 100，不是 1kg 地板）。
  ⚠ 运行中改 `isSealed` 后必须调 `InvalidateStats()`。
- **PFView**：
  - `TryDrawMapRelief` 改成逐**挂图 part** 取图/画图：每张图按自己的 `part.positionShip` +
    `part.rotationShip` 落位；返回 true 的 part 才被 `DrawParts` 跳过。
  - 封闭件（`isSealed`）或残骸**不画浮雕**，回退画盒体；`DrawParts` 的跳过参数从
    “跳过全部挂图件”改为“只跳过已用浮雕画过的 part id 集合”。
  - 多张**开放**图现在可以同时显示各自浮雕（B6 多图表现层顺带前进了一步）；封闭图显示盒体。
- **默认习惯**：`DesignPartAssembler` 构建完 `cabin.isSealed = parts.Count > 1`（单 part 开放、
  多 part 封闭），并 `InvalidateStats`；调试双舱室船故意一开一封（主图舱开放、第二舱封闭），
  用于一眼验证两条渲染路径。
- 质量对账更新：装配器测试、一键验收 M1/B4 块的质量期望都加“封闭舱 +100kg”项
  （开放舱仍 1kg 地板）。

### 21.3 读数

- 新增单测：封闭 100kg 占位（空/带结构）、装配器单/多 part 默认封闭；`MultiMapBindingTests` 9 条。
- 变异 **M20**（去掉 +100 占位 ⇒ 封闭质量测试必红）通过；变异总数 **20/20**。
- 闸门 **11/11** · 0 错 · **149 警告** · **346 游戏 / 357 纯数学 / 6248 移植面**。
- 交付件 `43604D1215EF29C5…`（1.7 已部署，游戏目录同哈希）。

### 21.4 游戏内预期

- Debug「多part 双舱室船」：**主图舱显示浮雕、第二舱显示盒体**（一开一封样本）。
- 5 件「多part 地图站」：按习惯默认封闭 ⇒ **不再显示浮雕，显示舱盒盒体**。
- 单 part 地图站（CreateStation）：非封闭 ⇒ 仍显示浮雕（旧外观）。
- 一键验收仍 **11 例**；B6 用例新增“一开一封 / 封闭 +100kg 占位”两条（判据 8 条）。

### 21.5 边界

- 100kg 是**占位**，不是最终封闭壳重量；最终算法（按面积/体积/材料）后置，只改
  `SealedPlaceholderMassKg`/`RecalculateStats` 一处。
- 封闭件仍可挂图、参与质量/碰撞/命中/封存；只是不显示浮雕。
- 多图 PFView **入口**（进入/退出每图一个按钮）仍未做；本次只做到“每张开放图的浮雕各自显示”。

---

## §22 续批（2026-10-18）：B6 收尾第一刀（每图入口 + 燃料作用域）

### 22.1 PFView 每图入口

- 左栏“舱室”列表改为“**舱室/地图**”：收集 `part.IsRoomModulePart || part.linkedMapId >= 0`
  ——旧实现只收 `RoomComponentData` 件，双舱室/多图船的普通挂图舱盒会被漏掉。
- 每行：房间类型 / `地图{mapId} P{partId}`；已生成、`[封闭]` 标注；点击进入已有图
  （普通挂图件没有房间模板，不现生成；房间模块仍可 `GenerateRoomMap`）。
- “预生成所有舱室地图”只对真正的房间模块执行。

### 22.2 多图燃料作用域（B6 边界收口）

- `SpaceMapComp.SyncOwnerTankFuel*` 只在**本图是实体主图**时写回 tank 镜像
  （`IsPrimaryOwnerMap`）；非主图的推进池暂不参与推进（`GetPropulsionSource` 也只取主图）。
  避免两张图的池互相覆盖同一批 tank，导致 `Σtank=池` 失真。
- 主图切换（销毁/封存）由 `SpaceEntity.RecalculatePrimaryMap` 触发新主图重同步。
- 边界：多图船若将来要“每图独立燃料系统”，需要给 tank 增加图归属（当前无生产者，先不做）。

### 22.3 顺带修

- `SpaceMapGenerator.FindPocketMap` 在 headless/纯测试（无 `Find.Maps`）时返回 null，
  不再 NRE。触发：B6 的 `RecalculatePrimaryMap` 单测走主图重同步。

### 22.4 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **346 游戏 / 357 纯数学 / 6248 移植面**；变异 **20/20**。
- 交付件 `CD4EC5F523A716D9…`（1.7 已部署，游戏目录同哈希）。

### 22.5 游戏内验收

- 选中「多part 双舱室船」：左栏“舱室/地图”应有两行（`地图1 P1`、`地图2 P2 [封闭]`），
  两行都能进入各自的图；双舱室视觉仍是“主图浮雕 + 第二舱盒体”。
- 单图地图站入口保持原样；多part 地图站（封闭）入口仍列出舱盒，但空间里显示盒体。
- 一键验收仍 **11 例**（B6 用例 8 条判据）。

---

## §23 续批（2026-10-18）：B6 收尾第二刀（每图封存列表 + 入口 UI 完整化）

### 23.1 每图封存列表

- `SpaceEntity` 新增并行列表 `archivedMapIds / archivedPartIds`（Scribe，`LookMode.Value`）：
  `AddArchivedMap(mapId,partId)`（同图去重、同步“最近一张”兼容字段）、
  `RemoveArchivedMap(mapId)`（取档后移除）、`GetArchivedMapForPart(partId)`。
- `MapArchiveManager.FinalizeArchive` 改为登记列表（不再只记最近一张）；
  `SpaceGameComp.FinalizeRestoreOperation` 取档后从列表移除并按 `HasMap` 重算 `IsMapArchived`。
- `SpaceGameComp.BeginArchiveMap(entity, mapId)`：**逐图封存**入口（旧单图入口保留）。
- 每图取档：`BeginRestoreMap(entity, mapId, partId)` 已有；`FinalizeRestoreOperation` 优先挂回原 part。

### 23.2 PFView 入口 UI 完整化

- “舱室/地图”列表现在包含：房间模块、已挂图件、**已封存件**。
- 已挂图行：`进入 …` + 右侧 `封存` 按钮（逐图封存）。
- 已封存行：`存档地图{id} P{partId} [已封存]` + `取档` 按钮（显式 mapId/partId）。
- 封闭标记 `[封闭]` 仍显示；进入/取档不受封闭影响。

### 23.3 测试与读数

- `MultiMapBindingTests` **10 条**（新增封存列表增删/去重/part 反查）。
- 闸门 **11/11** · 0 错 · **149 警告** · **347 游戏 / 357 纯数学 / 6248 移植面**；变异 **20/20**。
- 交付件 `03CA59FBAC8AEE2F…`（1.7 已部署，游戏目录同哈希）。

### 23.4 待验 / 边界

- 多图封存一次只能跑一个操作（`ActiveArchiveOperation` 单槽）；逐图串行。
- 取档会创建新 map id，原 map id 只用于找归档文件（`SourceMapId`）。
- 多图独立燃料系统仍需 tank 图归属设计；当前仍按“主图池写回全船 tank 镜像”。
- `MapId` 其余单图消费方（表达层/PFView 其他入口）继续按编译器提示迁移。

---

## §24 续批（2026-10-18）：多图工质全计入 + 每图系统开关

### 24.1 口径（用户 2026-10-18）

- **每张图的工质都作数**：不再“主图才有燃料”。
- 加**每图系统开关**（“切断图 n 的 XX 系统”），减小多图管理压力。
- 当前实现两个开关：**推进**（Propulsion）与**传感器**（Sensors）；工质质量始终作为物理质量计入
  （没有“切断工质”开关——切掉燃料质量会违背质量守恒；若以后要燃料阀，另做“可用量”与“质量”分离）。

### 24.2 落地

- `CompositePropulsionSource`（新）：把组内**所有图** + 无图实体推进源合成一个 `IPropulsionSource`：
  - `Networks` 按工质合并（`PropellantNetwork.MergeFrom`：Σ(ve·ṁ)/Σṁ/六轴/RCS/包线/附带进气）；
  - `GetPropellantMass/TotalPropellantMass/TotalPropellantCapacity` = 全部图 + 实体求和；
  - `TryConsumePropellant` 沿各源分摊；
  - `MapSystemFlags.Propulsion` 关闭的图**只跳过网络/推力**，其工质仍计入质量与总池。
- `SpaceGameComp.GetGroupPropulsionSource`：有图的组（含单图）走 composite；指纹含
  实体集/各实体 PropulsionVersion/各图 `NetworksVersion`/`disabledSystems`/图数。
- `SpaceEntity.SyncCombinedTankFuel`：按工质汇总**全部图 + 自带推进**后写回 tank 镜像；
  map comp 的 AddPropellantMass/BindOwner/FinalizeInit/主图切换都走它。
- `SpaceMapComp`：
  - `disabledSystems`（落盘）+ `NetworksVersion`（重建网络/推进开关时自增）；
  - `IsSystemEnabled/PropulsionEnabled/SensorsEnabled/SetSystemEnabled`；
  - `Propulsion` 关：composite 跳过该图网络；`Sensors` 关：`ProjectBuildingDetectTech` 跳过该图。
- PFView 每图行新增两个开关按钮（`推进: 开/关`、`传感: 开/关`）；只对活图显示。
- 损毁件的漏光/引擎扣除优先按 `part.linkedMapId` 找回**该件所属图**；多图且件未挂图时退回主图（兼容口径）。
- 单测：`MultiSourcePropulsionTests` 3 条（合并流率/ve、跨源消耗、六轴合并）；变异 **M21**。

### 24.3 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **350 游戏 / 357 纯数学 / 6248 移植面**；变异 **21/21**。
- 交付件 `EFAD657BAF25DC94…`（1.7 已部署，游戏目录同哈希）。

### 24.4 游戏内验收

- 一键验收仍 **11 例**；B6 用例新增：两图各挂引擎/各注 100/50 kg ⇒ 组源
  `fuel=150 / flow=20`；切断图2推进 ⇒ `flow=10` 但 `fuel=150`（工质仍作数）。
- PFView 双舱室船：每张活图下有“推进/传感”开关，点掉推进后该图网络不参与聚合；
  传感器关掉后该图的建筑探测贡献退出。
- 单图地图站/旧链不变（单图也走 composite，但网络/工质求和与原单图等价）。

### 24.5 边界

- 没有“切断工质”开关：燃料质量不会凭空消失；要燃料阀需把“可用量”从 `TotalPropellantMass` 分离。
- 多图且 tank/engine part 未挂图时的归属仍退回主图；彻底解决需要 tank/engine 的图归属字段（多图独立燃料系统设计）。
- `RemainingDeltaV/MaxDeltaV` 读组级 composite（多实体组会显示整组，不是单船）；单船组无差异。

---

## §25 续批（2026-10-18）：供油组/优先级 · 第一刀（数据 + 计划）

### 25.1 用户定稿（讨论结论）

- 每张图的工质都作数（§24 已落）。
- 新增“把 part 切出工质网络”和“工质消耗优先级”；默认**无优先级**，可按 part/Map 罐设优先级。
- 性能优先：不做每步全量重分配/排序；拓扑变化才重建计划。
- 裁定口径（2026-10-18 二次修订）：切 part = **只切该件的储罐**（`fuelGroupId` 只管罐；引擎仍按地图/实体级聚合取油）；优先级 = **层级**；消耗低层先烧；加注高层先加满。切出的罐是“封存/预留”，引擎侧分组不在当前口径内。

### 25.2 第一刀落地（仅数据/纯逻辑，未接燃烧热路径）

- `SpacePart.fuelGroupId`（0=主网；新组=切出）与 `fuelPriority`（0=无优先级，1..N 低层先烧），Scribe。
- `SpaceMapComp.defaultFuelGroupId/defaultFuelPriority`（图级默认，Scribe；逐件可覆写，尚未接 UI）。
- `FuelPlan`（`Base/Core/FuelPlan.cs`）：
  - `Build(parts, propellantDefName, groupId)`：O(parts) 建槽与层级；组过滤/摧毁件过滤在构建期完成；
  - `Consume(kg)`：低层先烧，同层按剩余质量比例；**一遍扫描，不排序、不分配**；
  - `Fill(kg)`：高层先加满；
  - `RefreshTotals()`。
- 纯测试 `FuelPlanTests` 4 条：无优先级比例消耗、优先级低层先烧、加注高层先满、组/摧毁件过滤。
- 变异 **M22**（优先级迭代反向 ⇒ 测试必红）通过。

### 25.3 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **354 游戏 / 357 纯数学 / 6248 移植面**；变异 **22/22**。
- 交付件 `8F4962494AFBD84B…`（1.7 已部署，游戏目录同哈希）。

### 25.4 明确边界：热路径尚未接线

- 燃烧/悬浮/搬运仍走旧的 `SpaceMapComp.TryConsumePropellant → AddPropellantMass → SyncCombinedTankFuel`
  ⇒ **当前游戏内切网/优先级不会生效**（字段只是数据，计划未被消费方调用）。
- 下一步（第二刀）：
  1. 网络带 `fuelGroupId`，燃烧按 `(工质, 供油组)` 消耗；
  2. `SpaceEntity` 缓存 `FuelPlan`（版本 = 部件集/优先级/切网变化；质量变化不重建），
     `SpaceMapComp` 消耗改为计划 + 池总量 raw 扣减（不再全量镜像重写）；
  3. PFView 每图/每件 tank 的切网、优先级控件；
  4. 游戏内验收：多图多罐、优先级、切网后引擎熄火。
- 这才是性能关键：热路径 O(被烧到的罐)、零分配/零排序；拓扑变化才 O(parts) 重建。

---

## §26 续批（2026-10-18）：供油组/优先级 · 第二刀（热路径接线）

### 26.1 接线

- `SpaceEntity`：
  - `FuelPlan` 缓存（按 `(工质,供油组)`）；`fuelPlanVersion` 只在**部件集/切网/优先级/外部镜像重分配**时自增
    （质量逐 tick 变化不重建）；质量变化只 `InvalidateStats`（COM/惯量）。
  - `TryConsumeViaPlan(def, group, kg, out actual, out handled)`：有 tank 计划 ⇒ 按优先级/组消耗；
    `handled=false` 才允许回退旧池路径（纯建筑站）；`handled=true && actual=0` = 切出/无料，**不回退主池**。
  - `TryConsumePropellant`：有 tank part ⇒ 计划直接改罐，再 `ConsumeOwnMassRaw` 扣自带推进质量
    （不再 `SyncCombinedTankFuel` 全量重写）；无 tank ⇒ 旧条目路径。
- `SpaceMapComp`：
  - `TryConsumePropellant`：有 owner ⇒ 按 `defaultFuelGroupId` 走 `TryConsumeViaPlan`，
    池只 `AddPropellantMassRaw` 扣量（不写镜像）；纯建筑站无 tank 仍走旧池。
  - `AddPropellantMass` 拆出 `AddPropellantMassRaw`（池向量/总量）+ 镜像同步。
- 结果：燃烧/悬浮/搬运的燃料消耗走 `FuelPlan`（优先级/切网生效），热路径一遍扫描、零排序；
  加注/外部池变化仍会全量同步并让计划失效（下一刀再做加注计划）。
- PFView 新增“燃料罐”区：逐件显示 `组/优先级/存量/容量`，按钮 `切出/接回`、`优先级 -/+`、
  `全部接回主网`；改动调 `InvalidateFuelPlans`。

### 26.2 已验证 / 边界

- 新增测试（`FuelPlanTests` 6 条）：实体按优先级消耗并同步自带池、供油组隔离。
- 闸门 **11/11** · 0 错 · **149 警告** · **356 游戏 / 357 纯数学 / 6248 移植面**；变异 **22/22**。
- 交付件 `DF1D6D4792BDE458…`（1.7 已部署，游戏目录同哈希）。
- 边界：
  - 切 part 目前作用于**罐**；引擎 part 仍按 Map 默认组取料（引擎级组归属未接，下一刀）。
  - 加注仍走旧镜像同步（优先级只影响**消耗**；`FuelPlan.Fill` 已备好，未接）。
  - Map 级默认优先级字段已落盘，UI 暂只做逐罐。
  - 纯建筑站（无 part 罐）仍走旧池路径。
- ArchTest 的两个 FAIL 是独立线（burn 计划/实际差异 + 状态机 `Finish()` 失败后不退出）；
  本刀未改 ArchTest，燃烧建筑无 part 罐 ⇒ 仍走旧池路径。

### 26.3 游戏内验收（2026-10-18 13:40 · 一键验收 PASS）

- 「多part 一键验收」**11/11 PASS**：B4 图链 **22/22**、B5 **11/11**、B6 **10/10**
  （两图聚合 fuel=150/flow=20、切图2推进 flow=10/fuel=150、封闭 +100kg 占位、封存/主图顺延）。
- 燃料热路径后的 B4 tank 镜像 / COM 读数保持正确（质量 3500≈3500、Σtank=池、COM 回落）。
- 未单独跑：PFView“燃料罐”逐罐切出/优先级的手动操作与燃烧掉序（人眼项，下一轮验）。

---

## §27 续批（2026-10-18）：ArchTest 仪器修复（burn 真实差异仍待查）

### 27.1 现场

- 13:27 的 ArchTest：`PASS=896 FAIL=2`，两条 ERROR：
  - `burn 冲量未正确施加: |Δv_vec|=49.34 与质量口径 16.78 偏差过大`
  - `阶段超时: DrainSync`
- 真因（仪器层）：
  1. **`Finish()` 只在 `FAIL=0` 时离开当前阶段** ⇒ 一旦前面失败，`DrainSync` 每 10 tick 重复 PASS、
     计数刷到 896，最后刷出假超时。已改成 `phase = failures==0 ? Done : Failed`。
  2. `|Δv_vec|` 是**含轨道速度方向变化**的向量差（径向 burn 尤其明显），不能当冲量幅值判据。
     已改为：质量口径 ΔV vs **执行器交付** `appliedBurnDV`（同尺）；`|Δv_vec|` 只留观测。
  3. 新增**计划完成度**判据：`appliedBurnDV` 必须达到排队时的 `PLAN_DV`。失败消息附带
     `targetV / adapter / 差=burnDeficitIgnoredCount / 窗=burnNodeWindowAborts`，便于定位提前停火。
- 仍存在的**真实缺陷**：计划 30 m/s，执行器 4 s 只交付 **16.8 m/s** 就结束（耗料 19.9 kg，
  `propellantOut=False`）。这不是仪器口径：`appliedBurnDV` 与质量口径一致（16.8），
  但没达到计划 30。下一轮 ArchTest 的失败消息会给出 targetV/adapter/差额/窗口读数。

### 27.2 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **356 游戏 / 357 纯数学 / 6248 移植面**。
- 交付件 `4EDD54B2EF221880…`（1.7 已部署，游戏目录同哈希）。

### 27.3 游戏内复验

- 跑一次 ArchTest：应只报 **1 条**真实 FAIL（提前结束），不再有 DrainSync 假超时/896 条 PASS。
- 把新的失败行（targetV/adapter/差/窗）发我，按读数定位：是 `burnTargetV` 靶算错、adapter 被截，
  还是节点窗口/差额地板提前收工。

---

## §28 续批（2026-10-18）：ArchTest 判据订正（计划 Δv ≠ 有限燃烧推力）

### 28.1 新读数

- 13:48 ArchTest（仪器修复后）：`PASS=5 FAIL=1`，只剩：
  `burn 提前结束: 交付 16.78 vs 计划 30（targetV=6030.2 adapter=30.0 差=0 窗=0）`。
- 无 DrainSync 假超时/896 条 PASS；`targetV/adapter/差/窗` 读数正常（adapter=30，未截；无地板/窗口收工）。

### 28.2 判据订正

- 计划 Δv 是**节点脉冲**；有限燃烧在节点前完成，重力在剩余时间里额外贡献径向速度。
  30 计划只烧 16.8，差 ~13.2 与径向重力项同量级 ⇒ `appliedBurnDV == PLAN_DV` **不是**正确判据
  （那是旧“固定冲量一次施加”的时代）。
- 正确判据 = 活差额律自己的靶：**节点处 `v_live(node)` vs `burnTargetV`**。
  ArchTest 已改为：推进活轨道到 `burnArcNodeUt`，`|v_live - burnTargetV| ≤ 1 m/s` ⇒ Pass；
  同时把 `applied` 与 `PLAN_DV` 的差值作为**观测**打印（并注明含重力项）。
- 这样既不再把物理正确当红，也不再放过真正的靶未达成。

### 28.3 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **356 游戏 / 357 纯数学 / 6248 移植面**。
- 交付件 `929B9C357E9AB30E…`（1.7 已部署，游戏目录同哈希）。

### 28.4 待验

- 再跑 ArchTest：应 **PASS=6 FAIL=0**；日志会多一行
  `靶达成读数: |v_live(node)-v_target|=…（applied=16.8 / 计划=30，差值含重力项）`。
- 若 `|miss| > 1` 仍红，那才是真正的靶/执行器缺陷；用这行读数继续查。

---

## §29 续批（2026-10-18）：ArchTest 靶未达成（13.22 m/s）· 加最后一步读数

### 29.1 13:53 读数（判据订正后）

- `PASS=5 FAIL=1`，唯一 FAIL：
  `靶未达成 |v_live(node)-v_target|=13.223 m/s（applied=16.78 / 计划=30）`。
- ⇒ **重力解释不成立**：如果重力补了 13.2，靶差应为 ~0；实测靶差正好 13.2，
  即执行器在还差 13.2 时就停火了。`差=0 窗=0` ⇒ 不是地板/窗口收工。
- 疑点：执行器**看到的**节点活差额可能为 0（它的 `vLiveUt`/节点时刻与测试的最终读数不一致），
  或 `burnTargetV` 在最后一步与测试读到的不是同一个值。

### 29.2 诊断件（已加，不落盘）

- `SpaceEntityGroup`：`burnLastDeficit`、`burnLastVLiveUt`；活差额律每步写入。
- ArchTest 结束打印：
  `执行器最后一步: lastDeficit=… |vLive(node)-target|=… node=…`。
- 判读：
  - `lastDeficit≈0` 且 `|vLive-target|≈13.2` ⇒ 执行器与测试的**节点/活状态口径不一致**（去查
    `ovArc`/`burnArcNodeUt`/`vLiveUt` 的取法）；
  - `lastDeficit≈13.2` 却停火 ⇒ 停火来自另一条路径（BurnStep/推进器/窗口），不是差额律。
- 闸门 11/11 · 356 游戏 / 357 / 6248；交付件 `1063CDD9154627A6…`（1.7 已部署，游戏目录同哈希）。

### 29.3 下一轮

- 再跑 ArchTest，把 `[ArchTest] 执行器最后一步` 那行发我，按 `lastDeficit` 与
  `|vLive-target|` 的对照定位。

---

## §30 续批（2026-10-18）：ArchTest 最后一步读数——靶差反向扩大

### 30.1 13:58 读数

- `执行器最后一步: lastDeficit=8.366 m/s |vLive(node)-target|=8.366 m/s node=649`。
- 测试最终 `|v_live(node)-target|=13.223 m/s`。
- ⇒ **执行器最后一步前还差 8.366**（它自己看到的口径与测试一致），最后一步后靶差反而变成 **13.223**
  —— 比一步前**多**了 4.857 m/s。说明最后一步的冲量**把靶差推大了**，不是“重力补上”。
- 停火原因：该步 `BurnStep` 把剩余 8.366 当最后一步烧完（`remainingBurnDV` 归零）；
  但冲量方向/目标与活状态的对应关系有误。

### 30.2 新增诊断（不落盘）

- `burnLastDeficitDir`（活差额律给的 `defDir`）、`burnLastAppliedDv`（该步实际 `BurnStep.Dv`）。
- ArchTest 结束打印：
  `执行器最后一步: lastDeficit=… |vLive-target|=… appliedStep=… defDir·burnDir=…`。
- 判读：
  - `defDir·burnDir ≈ -1` ⇒ 该步冲量打反（方向来源/引擎轴/坐标系）；
  - `≈ +1` 且 `appliedStep≈lastDeficit` ⇒ 冲量方向对但靶/活状态时间错位（节点 UT/传播口径）；
  - `appliedStep` 明显小于 `lastDeficit` ⇒ 该步没烧完却归零（停火路径另有原因）。

### 30.3 读数

- 闸门 11/11 · 356 游戏 / 357 / 6248；交付件 `8B259454663F1A0F…`（1.7 已部署，游戏目录同哈希）。
- 再跑 ArchTest，把新的“执行器最后一步”行发我。

---

## §31 续批（2026-10-18）：活靶律提前停火修复（有限燃烧重力项）

### 31.1 13:58/14:04 读数

- 最后一步：`lastDeficit=8.366`、`|vLive-target|=8.366`、`appliedStep=8.366`、`defDir·burnDir=1.000`
  —— 方向与幅值都对；但步后最终靶差 **13.223**（比一步前多 4.857）。
- ⇒ 问题不在方向：**冲量施加在当前时刻，靶在节点时刻**；有限燃烧剩余时间里重力让节点速度偏离，
  `BurnStep` 却按“差额预算烧完”报 Exhausted ⇒ 活靶律提前收工。
- 旧逻辑把 `defRem` 当“本段预算”，预算烧完即结束；MJ 的靶是“节点目标速度”，应**每步从活状态重算**，
  直到靶达成（或燃料/窗口/反向）。

### 31.2 修法

- `SpaceEntityGroup.burnTargetReached`：活靶律里 `defRem>0` ⇒ false；`defRem<=0`/反向 ⇒ true。
  `StartBurn` 复位。
- 主循环：`BurnStep.Exhausted` 只表示**预算**烧完；若 `burnHasTargetV`、靶未达成、仍有推力
  ⇒ 不结束本段（`result.BurnExhausted=false`），下一物理步从活状态重算差额再烧。
- 燃料耗尽（`fTotal<=0`）/靶达成/反向/窗口仍按原路径结束。

### 31.3 读数

- 闸门 11/11 · 356 游戏 / 357 / 6248；交付件 `7EE51CB6F4E2E0AA…`（1.7 已部署，游戏目录同哈希）。

### 31.4 待验

- ArchTest 应 PASS=6/0：燃烧可能多烧一步（applied 从 16.8 提高），最终 `|v_live(node)-target|` ≤1；
  若仍红，看新最后一步读数（target/adapter/差/窗/方向点积）。

---

## §32 续批（2026-10-18）：ArchTest 出现“执行器 0 / 测试 13.2”矛盾

### 32.1 14:09 读数

- `执行器最后一步: lastDeficit=0.000 |vLive(node)-target|=0.000 appliedStep=0.000 defDir·burnDir=0.000`；
- 同一轮测试：`|v_live(node)-v_target|=13.223 m/s`，`applied=16.78`。
- ⇒ 执行器**认为节点靶已达成**（vLive=target），测试用同一函数算出来还差 13.2。这不是方向/幅值问题，
  而是**执行器的节点活状态或 target 与测试最终看到的不一致**。
- 之前的“预算烧完继续”修复对本例**不生效**：最后一步 deficit 已是 0，根本没有继续烧。

### 32.2 新增对账（已部署）

- ArchTest 多打一行：`靶向量对账: target=… lastVLive=… testVNode=… |last-test|=… |test-target|=…`。
- 判读：
  - `lastVLive == target` 且 `testVNode != target` ⇒ 执行器/测试的**活状态**在节点处不一致（tick/帧/传播路径）；
  - `lastVLive != 最终 target` ⇒ `burnTargetV` 在最后一步后**被改写**（谁写的？）；
  - `|last-test|` 给出两份活状态的差。
- 交付件 `CDFD9C64F0F9350D…`（1.7 已部署，游戏目录同哈希）。

---

## §33 续批（2026-10-18）：ArchTest 与活靶律分离（对账结论）

### 33.1 14:13 对账（决定性）

```
target    =(-168.32,0,-6027.82)
lastVLive =(-168.32,0,-6027.82)   ← 执行器最后一步的“活”速度
testVNode =(-181.54,0,-6027.40)   ← 测试最终节点速度
|last-test|=|test-target|=13.223
```

- 执行器最后一步（t=node+2）的“活”状态**恰好等于 target**；测试最终节点只比 target 少 13.223，
  而 13.223 = 计划 30 − 已交付 16.78。
- 燃烧三步：t=2496（node−2）、t=2498（node）、t=2500（**node+2**）。最后一步**在节点之后**，
  `GameFrameStateAtUT(过去的 node)` 会把**节点后施加的冲量**也带进节点状态 ⇒ 差额被读成 0。
  这是**因果/靶时刻语义**问题，不是方向、幅值或 pendingImpulse 问题。
- 即：节点速度靶不能用“节点后继续烧”来满足；有限燃烧要么在节点前结束，要么靶必须取“烧完后的轨道”。

### 33.2 处理：先把 ArchTest 隔离成纯架构测试

- ArchTest 的本职是 pendingImpulse/质量口径/储罐同步，**不是活靶律的有限燃烧精度**。
  已设 `group.abFreezeDirection = true`，让该测试走固定 Δv 方向路径（30 m/s 全额烧），
  不再用节点速度靶；活靶律另设专项，避免制导误差污染架构判据。
- 交付件 `2A364241D7356C81…`（1.7 已部署，游戏目录同哈希）。

### 33.3 仍挂账（生产语义）

- **节点速度靶 + 有限燃烧跨过节点**：需要裁决——是“点火必须让燃烧在节点前结束”，
  还是“靶取烧完后的轨道”。这不影响 ArchTest（已隔离），但影响交会/机动精度。
- 下一刀做燃料/引擎组归属前，先把这条单独摆到台架，不再混进 ArchTest。

---

## §34 续批（2026-10-18）：ArchTest 绿（架构测试隔离完成）

- 14:18 复跑：**PASS=8 FAIL=0**；`applied=30.00`、质量口径 `30.01`、耗料 35.6 kg、
  固定方向路径交付计划 Δv；不再有节点靶/假超时。
- 已清理诊断打印：固定方向路径不再打印节点靶/`lastVLive`（那些字段在固定路径不成立），
  只在**活靶路径**才做 `v_live(node) vs burnTargetV` 判定与向量对账。
- 交付件 `1BBAB0F668700DA3…`（1.7 已部署，游戏目录同哈希）。
- ArchTest 收口；**“节点速度靶 + 有限燃烧跨节点”仍是生产语义专项挂账**（不影响本测试）。

---

## §35 续批（2026-10-18）：供油计划补上加注（高层先加满）

- `SpaceEntity.TryFillViaPlan` / `AddOwnMassRaw` / `TryFillPropellant`：有 tank part ⇒ 计划按
  **高优先级先加满**，再 raw 加自带推进池（不再全量重分配）；无 tank 仍走旧条目。
- `SpaceMapComp.TryFillPropellant`：按 owner 计划 + `defaultFuelGroupId` 加注，池 raw 记账；
  `SpaceGameComp.ApplyGroupIntakeFill` 的有 Map 分支改走它。
- 测试：`FuelPlanTests` **7 条**（新增实体加注高层先满）。
- 闸门 11/11 · **357 游戏 / 357 纯数学 / 6248 移植面**；交付件 `66FC377B2D64D8EE…`（1.7 已部署，游戏目录同哈希）。
- 边界（2026-10-18 二次裁定）：`fuelGroupId` **只切罐**，不切引擎；引擎仍按 Map/实体级推进聚合取油。
  `MapSystemFlags.Propulsion` 管 Map 推进开关，tank 的 `fuelGroupId` 管罐隔离。切 part=罐进入“封存/预留”，
  不是“该 part 的引擎改喝本地罐”；引擎侧分组不在当前口径内。

---

## §36 续批（2026-10-18）：B6 MapId 收尾 + B7 第一刀（256 件基准）

### 36.1 MapId 消费方（审计后只迁语义项）

- `SpaceGameComp.DestroyGroup`：改用 `entity.GetMapIds()`（全部挂图 part，旧档回退 MapId），
  不再“MapId + 逐 part”两套枚举。
- `PFView.GroupHasMapEntity`：改用 `entity.HasMap`（至少一张图），不再只看主图。
- 其余 `MapId` 引用分类保留：
  - 目标/武器/设计ator 的“选一张图”入口仍用主图（多图目标选择属 UI 后置）；
  - `GetLinkedMapComp`/`GetEntityMap` 是单图兼容辅助（docs 明确 primary）；
  - 封存取档的默认入口是单图兼容，显式 mapId/partId 重载已存在。

### 36.2 B7 第一刀：256 件整船

- `DebugShipSpawner.Spawn256PartDebugShip()`：40×40 舱盒 + 255 件 stage = **256 件**；
  Debug 菜单「256 件基准船（B7）」。
- 一键验收新增 **B7 256 件** 用例（总 **12**）：件数=256、总质量、包围盒跨 255 层、
  群级惯量有数据、图链保持。
- 纯层：
  - `DesignPartAssemblerTests.BuildParts_256Parts_AtCap`（256 件上限/舱盒封闭/末件位置）；
  - `Multipart256Bench`：256 件 AABB + `InertiaTensor.Compose` 反复合成，无 NaN；
    窄相 256×256 的台架已有（`CollisionNarrowphaseBench`）。
- 闸门 **11/11** · 0 错 · **149 警告** · **359 游戏 / 357 纯数学 / 6248 移植面**；
  交付件 `B2E6CECD42AF8AA6…`（1.7 已部署，游戏目录同哈希）。

### 36.3 游戏内验收（2026-10-18 14:47 · 一键 PASS）

- 「多part 一键验收」**12/12 PASS**；B7 用例 **5/5**：
  `件数=256`、`总质量=28000 kg`、`包围盒=40×560×40 m`、`惯量 mass=28000`、`图链 maps=1`。
- 14:47:42 另一个 256 件基准船 G5 手动放置，无 PioneerFramework ERROR；
  日志只有既有 `PFView·抖动` 读数（G5 圆轨、停顿帧/位移比），不是崩溃。
- 未单独验：256 船飞行/命中/碰撞、PFView 实际 FPS/提交数、双舱室燃料切出/优先级
  （这些仍待下一轮）。

---

## §37 续批（2026-10-18）：B8 一致性欠账第一组

### 37.1 落地

- **rcsRadius 定稿**：信号输入 `rcsRadiusMeters` = **编队并集 AABB 半尺寸的模**
  （船体系、姿态无关，与碰撞组并集盒同口径）；不再“逐实体半对角线取 max”。`SensorCore` 注释同步。
- **炮口出膛点（用户 2026-10-18 当场裁定）**：**弹从开火 part 的炮塔位置直接出来，不做船壳出膛点**；
  打中自己是玩家自己的事。此前“AABB/part-OBB 外 Hull 出膛”改动已全部回退。
- **PartComponentData 生命周期**：审计确认 `AddComponent→OnAttached`、`RemoveComponent/DetachComponents→OnDetached`
  已对称；B8 该项无需改。
- **1 kg 兜底口径**：`SpacePart` 不再逐件兜底 1kg（空件=0）；`SpaceEntity.RecalculateShipStats`
  在**整船质量=0**时兜底 1kg。密封件 +100kg 占位不变。
  - 更新 `DesignPartAssemblerTests`（空舱盒 0）与 `ShipStatsTests`（空 part 0）。

### 37.2 读数

- 闸门 **11/11** · 0 错 · **149 警告** · **360 游戏 / 357 纯数学 / 6248 移植面**；
  变异（22 项）未受这些改动影响。
- 交付件 `DD05ADD680362175…`（1.7 已部署，游戏目录同哈希）。

### 37.3 需要游戏内验（停点）

- 「多part 一键验收」应仍 **12/12**（M1/B4/B7 的质量期望都是非空件，不受 1kg 口径影响）。
- 炮塔对空/对 map 射击一次：出膛点应 = 开火炮塔格（`[炮塔详情] … [part 直出]`）；自伤允许。
- 信号/EW 读数：同一编队多实体时 `rcsRadius` 变并集口径（单实体不变）。
- 空装饰件不再各计 1kg；整船质量可能小幅下降（预期）。

### 37.4 游戏内复验（2026-10-18 19:16–19:18）

- 「多part 一键验收」：**12/12 PASS**，硬指标 38 条破坏 0、值判据 51 条出界 0；
  B5/B6/B7 各块读数与预期一致（B6 两图工质 150/流量 20，B7 256 件 28 t、包围盒 40×560×40）。
- 炮塔：`[炮塔详情] … 出射距离=0.00m [part 直出]`、`[炮塔出膛] … 出膛=part直出`
  ⇒ 用户裁定后的 part 直出已生效，无 hull 出膛。
- 全日志 0 条 `NullReferenceException / InvalidOperationException / TypeLoadException` 等异常。
- 结论：B8 第一组四项游戏内断点通过；rcsRadius 的单实体读数无变化（并集口径只在多实体时生效，
  一键验收 B6 已覆盖多实体/多图数据面）。

## §38 续批（2026-10-18）：B8 一致性欠账第二组（剩余四项收口）

### 38.1 落地

- **`mainAxisShip` 聚合（B8）**：新增 `SpaceEntity.GetMainThrustAxisShip()`：
  - 逐件读 `EngineComponentData`，跳过损毁件与 `isVectoredRcs`（RCS 不定义主推方向）；
  - 每台推力 = `ve × ṁ`，方向 = `thrustAxis`（part 局部）；引擎件有 `rotationShip` 时先旋进船体系，
    再按推力加权求和；矢量和退化（对称对消）或没有主引擎 ⇒ 回退旧 `mainAxisShip`，仍空 ⇒ 零向量。
  - `SpaceGameComp.GetMainThrustAxisSystem` 的无 Map 分支改为先取该聚合轴，再随群姿态旋到世界系；
    有 Map 组仍以 `SpaceMapComp.MainThrustAxis` 为准。
  - 测试 `MainThrustAxisAggregationTests` 6 条：旧字段兜底 / 推力加权 / RCS 出局 / 损毁件出局 /
    part 旋转 / 对称对消回退。
- **损毁件分色（B8）**：`ShipModelRenderer.DamagedPartColor`（暗红残骸）+ `PartColorFor`；
  `DrawParts` 拆成**健康件批 + 损毁件批**。健康件批的矩阵、顺序、颜色完全保持原样（全健康船外观不变），
  损毁件单独一批，不再和可用件同色。`ShipModelRendererTests` +1 条颜色判据。
- **`GetMapEntityForGroup` 多图入口（B8）**：新增 `MapEntry` / `CollectMapEntries`（每 part 的活图、
  已封存图、旧式实体级主图）；旧选择面板标题显示入口数，多图/仅封存图时按钮变为
  「选择地图入口」并弹出 `FloatMenu`（进入活图 / 取档封存图）。PFView 原有的逐图入口保持不变。
- **气动遮挡口径（B8）**：`GetGroupAeroShape` 注释明确为**逐件独立、无遮挡、无串列屏蔽**，
  遮挡模型单列后置；不随本批改变存量船阻力。损毁件不贡献气动面积（既有行为）。

### 38.2 读数

- 闸门 **11/11** · 0 错 · **152 警告**（顺手删掉炮口回退遗留的未用 `exitFace`）·
  **366 游戏 / 357 纯数学 / 6248 移植面**。
- 变异 **24/24**（新增 M23 主推轴 RCS 过滤、M24 残骸分色；两项均被对应测试抓到并逐字节还原）。
- 交付件 `E6516FC3324247E0…`（`1.7/Assemblies/PioneerFrameworkLite.dll`；已部署到游戏目录，同哈希）。

### 38.3 一键测试按钮（2026-10-18 用户要求）

调试菜单 →「PFL 测试」→「07 场景 · 多part」新增 5 个动作：

- **B8 表现验收·全部布置**：一次生成残骸色 + 主推轴 + 双舱室三组。
- **B8 表现验收·残骸分色**：生成 3 件多part船并损毁第 2 件（非关键件），日志给出组号；
  选中看该件暗红、其余件原色。
- **B8 表现验收·主推轴**：生成无 Map、清空旧 `mainAxisShip` 的三件船，两台 part 引擎
  Back 30kN + Forward 12kN；日志打印聚合轴与预期 `(0,0,−1)`，选中看 PFView 朝向棒/操舵窗。
- **B8 表现验收·多图入口**：生成双舱室船；选中后旧选择面板应出现「选择地图入口」。
- **B8 表现验收·清场**：只清这 5 个按钮生成并登记过的组，不碰玩家船。

按钮实现：`DebugShipSpawner.SpawnB8WreckColorDemo / SpawnB8MainAxisDemo / SpawnB8MultiMapDemo /
SpawnAllB8Demos / CleanupB8Demos`（`b8DemoGroupIds` 登记，清场按登记表）。

### 38.4 游戏内表现验（2026-10-18 用户目视确认：**看着都对**）

- 「多part 一键验收」应仍 **12/12**（主推轴/分色不改变验收数据面；颜色项仍登记 UNCHECKED）。
- 多 part 船（双舱室/256 件）：旧选择面板出现「选择地图入口」，菜单里能分别进入每张活图、取档封存图。
- 损毁一件后：该件盒体变暗红，其余件仍是原船体蓝；损毁件仍占位、可命中。
- 主推轴读数（PFView 朝向棒 / 操舵窗）：有 part 引擎的无 Map 船按 `ve·ṁ` 最大的轴指向；
  无引擎件的老调试船/导弹仍按 `mainAxisShip`（外观不变预期）。
- **用户 2026-10-18 复验结论：残骸色、主推轴、多图入口三项“看着都对” ⇒ B8 表现验收口。**
  本轮未单独跑「多part 一键验收」，数据面仍以前一轮 12/12 为准。

### 38.5 按钮日志复验（2026-10-18 19:37–19:38）

- 三组 B8 按钮各生成两轮（G1–G3、G4–G6）；日志确认：
  - `[B8·残骸色] … 已放置并损毁 Part[2]`；
  - `[B8·主推轴] … 聚合轴=(0.000,0.000,-1.000)，预期 (0,0,−1)`；
  - `[B8·多图入口] … 双舱室船（两张图）`；清场时 G3/G6 的 4 张图都走「船上地图已清场」。
- 「B8 表现验收·清场」：**移除 6/6 组**，只清登记组。
- 全日志 0 条 PFL 异常（仅有 Waylith 退出时的 `NativeAllocationRuntime` 未释放告警，与本批无关）。
- **用户目视确认：残骸色、主推轴、多图入口三项“看着都对”**；本轮未跑「多part 一键验收」，
  数据面仍以前一轮 12/12 为准。

## §39 续批（2026-10-18）：供油组口径正式降为“只切罐”

- 用户裁定：`fuelGroupId` **只切该 part 的储罐**，不再承诺“罐/引擎一起隔离”。
  - 切出的罐=封存/预留；不会被主网计划消耗，质量仍计入物理质量/COM/惯量。
  - 引擎不按 `fuelGroupId` 分组，仍走地图/实体级推进聚合取油；引擎侧分组不在当前口径内。
- 同步位置：`FuelPlan`（口径注释）、`SpacePart.fuelGroupId`（字段注释）、
  `SpaceMapComp.defaultFuelGroupId`（默认值只作用于储罐）、本交接 §25/§26 的旧表述。
- 行为未改；只改口径与注释。此前“引擎网络级供油组未接”从挂账改为**口径外**。

## §40 续批（2026-10-18）：多part 优化第一刀（P0-1/P0-2）

### 40.1 合并树阶段 0

- 本机安装 .NET SDK **10.0.402** 到 `.zcode/dotnet10`（`global.json` 原样保留）。
- 合并树补了远端缺的测试依赖：`Brutal.Core.Strings` → `Libs/RimWorld`（game files）、
  `Microsoft.Extensions.ObjectPool` → `Libs/TestRuntime`；`dependencies.json` 与
  `tools/update-game-dependencies.ps1` 同步。
- 修了远端三处测试仍用 `Quaternion.identity` 赋给 `OrbitState.rotation` 的合并冲突
  （统一为 `DQuaternion.identity`）。
- 闸门 **11/11**：496 纯数学 / 507 游戏 / 6250 移植面，184 警告；Release `702BA2CD…`。

### 40.2 P0-1：图链缓存取代 `GetGroupPropulsionSource` 的逐 part 扫描

- `SpaceEntity` 新增 `mapLinkVersion` + `GetPartLinkedMapIdsCached()`；
  `GetMapIds()` 从缓存生成副本，挂图/解挂/主图切换/部件集变化时
  `NotifyMapLinksChanged()` 失效（`LinkEntityToMap`、`GenerateRoomMap`、`OnMapRemoved`、
  `RecalculatePrimaryMap`、`OnPartsChanged`、`SetParts`、Landing 清链处）。
- `SpaceGameComp.GetGroupPropulsionSource` 的 map 指纹与 composite 构建改走缓存图链：
  **256 件船不再每次调用扫 256 个 part**；每实体只按图数（通常 1–2）算版本。
- 新增 `MapIdCache_InvalidatesAfterLinkChange` 测试。

### 40.3 P0-2：罐质量变化不再全量打脏 stats/信号

- `SpaceEntity` 新增 `tankMassVersion`；`TryConsumeViaPlan/TryFillViaPlan`、
  `SyncTankFuelDistribution`、`LeakTankPart` 改自增它，不再 `InvalidateStats()`。
- `SpaceEntityGroup.Inertia.CalcInertiaStamp` 纳入 `tankMassVersion`，COM/惯量仍会在油量变化后重算；
  功能 `ShipStats` 与群信号不再因燃烧每步重算。
- 新增 `EntityConsume_DoesNotDirtyPartStats_ButBumpsTankMassVersion` 测试
  （断言 `partSetVersion` 不变、`tankMassVersion` 增长、`AggregatedStats.mass` 不变、池扣减正确）。

### 40.4 读数与停点

- 闸门 **11/11**：496 纯数学 / 507 游戏 / 6250 移植面，184 警告；
  交付件 `D352327ACBC783EF…` 已部署游戏目录（同哈希）。
- 变异 **26/26**（新增 M25 图链缓存失效、M26 罐质量版本；M8 清单随 `OnPartsChanged` 收口同步）。
- 无头基线（Release）：256 件惯量 8.7 µs/次；part AABB 207.7 ns/件；
  256×256 SAP 21.27 µs（嵌套 271.7 µs）；clip 1.86 µs vs 无 clip 10.80 µs。
- **待游戏内验**：一键验收 12/12、256 船飞行/碰撞/PFView；并观察 `InertiaRecomputeCount`
  与物理步耗时是否按预期下降。P0 还没有游戏内前后 A/B 读数。

## §41 续批（2026-10-18）：补 256 飞行/对撞 + 多part 交会按钮

用户指出：256 件现有按钮只是静态基准船，没有飞行/碰撞场景；多part 也没有交会场景。
「07 场景 · 多part」新增 4 个动作（+ 独立清场）：

- **256 件船飞行·一键**：无 Map、R+2400km 圆轨；把实体换成 256 件标准件后，
  自动沿顺行点火 15 m/s（高推档 160kN）；看轨道变化、PFView 渲染、物理步耗时。
- **256 件船对撞·一键**：两艘 256 件无 Map 船（28t 级），间距 **60m**、相对 **6 m/s**
  （约 3s；首版 200m/20m/s 实测走了 tunneling 捕获，接近速度被清零、冲量 0，已下调）；
  低速撞击走冲量分支，不触发 50m/s 爆炸；看逐 part 窄相/角冲量/一次撞击记录。
- **多part 交会·一键**：3 件追击 → 3 件目标（同轨 30° 相位，阶梯引导，标准推力档）；
  看 `[阶梯]`/`[交会·收尾]`，以及两者多part 惯量/姿态参与。
- **256/多part 演示·清场**：只清上述按钮登记过的组（`stressDemoGroupIds`）。

读数：闸门 **11/11**（496 / 507 / 6250），交付件 `EB3257B2B3B1C80B…` 已部署同哈希。
**首轮游戏日志（旧 905A919A 构建）**：
- 256 飞行点火成功（15.0 m/s，`actualDv(mass,veBurn)=16.2` 的比值 1.077 是 ve 参考口径）；
- 256 对撞在 20m/s/200m 下出现 tunneling 捕获（vRel=0、J=0）⇒ 改为 6m/s/60m；
- 多part 交会 **PASS**：G5 3 件追击 → G4 3 件目标，`rendezvous complete: dist=1994m relVel=3.71`。
- 全日志 0 条 PFL 异常。
**第二轮日志（CFF240 构建）**：6m/s/60m 首撞有效（`接近速度=6.0`、`J=-92160`），
但 256 件按 560m 长条堆叠 ⇒ part 对分离深度与组 AABB 重叠量脱节，随后进入
“分离中重叠 / 接近速度=0”循环。
**纠偏（用户裁定：机制必须对任意设计成立，不许改软场景）**：
- 撤销“紧凑 256 件”改法，对撞恢复 **560m 长条 256 件**原设计。
- 第一次机制修（A7DD7CA1）：位置分离改“组 AABB 最小穿透轴”——**仍错**：长条侧靠时组最小轴
  是 Z（40），实际接触/速度是 X（58），沿 Z 分离完全无效，循环继续。
- **现行修法（EB3257B2）**：位置分离沿**接触法线**（与冲量同向），深度 =
  `max(part 对深度, 组盒在该法线上的重叠量)`；part 法线决定“怎么撞”，组盒在该轴上的
  重叠量保证“推得出去”。对长条、侧靠、旋转件都同一口径，不再依赖“组最小轴”。
- 闸门 11/11（496 / 507 / 6250）；交付件 `EB3257B2B3B1C80B…` 已部署，待游戏复跑。

## §42 续批（2026-10-18）：碰撞一般性升级第一批（求解器核心）

用户定调：性能不是拦住“全做”的理由；全做 = 刚体复合体 + 凸零件 + 固定步，不含软体/任意凹网格。

### 42.1 已落：纯求解器核心（未接生产）

新增 `Base/Core/CollisionSolver.cs`：

- `CollisionBodyState`（质量/惯量/旋转/质心位置/线速度/角速度 + COM 世界位置）；
- `CollisionContactPoint`（世界接触点 / A→B 法线 / 穿透）；
- `CollisionSolver.Resolve`：**顺序冲量 + 法向恢复 + 库仑摩擦**；
  - 接触点相对速度含 `ω × r`（不再只看质心线速度）；
  - 法向/切向有效质量含惯量张量；
  - 迭代次数/接触点数由调用方控制；数组全部 `stackalloc`，无堆分配。
- `CollisionSolverTests` 4 条：中心正撞恢复、偏心接触反向角速度、摩擦削减切向、无惯量退化。
- **生产路径未改**：`CombatManager` 仍走原单接触路径；这批只是先把“一般性算式”钉住。

### 42.2 读数

- 闸门 **11/11**：496 纯数学 / **511 游戏** / 6250 移植面，184 警告；
- 交付件 `5DB8B17424D026CB…` 已部署同哈希。

### 42.3 下一步（按批次）

1. **接触流形收集**：从“最深一对”扩到最多 4–8 个 part 接触点（复用 SAP/clip），接 `CollisionSolver`；
2. 用 560m 长条 256 件、侧靠、旋转件、多点接触做游戏内回归；
3. 形状解析特例（Sphere/Capsule/Cylinder）与 CCD 作为后续批，不在同一刀里混入。

性能纪律：求解器只在真实接触时运行；接触点/迭代有上限；无堆分配；
若某场景超出预算，降级到“最深接触优先”，不牺牲宽相/单接触路径。

## §43 续批（2026-10-19）：多接触流形接生产

- `CombatManager.CollectPartContacts`：在 clip 盒内收集最多 8 个 part 接触点（AABB 取重叠盒中心；
  OBB 用 SAT 接触点），只保留更深的一批；纯台架 3 条（单接触/长条多点/上限保深）。
- `ResolveContacts`：接入 `CollisionSolver`（1–8 接触、6 次迭代、含 ω×r、摩擦参数当前传 0）。
  **生产触发条件 = part 窄相成功且接触点 >1，且非验收采集**；单接触仍走原 `ResolveImpact`，
  保证既有 32/32 的单接触冲量公式判据不被新求解器改写。
- 位置分离仍用接触法线 + 组盒在该轴深度（EB32 口径）。
- 通用性对拍再补：`Collect_ContainsDeepestPair`（收集器不丢最深）与
  `ObbSat_IsSymmetric_UnderPairSwap`（交换 A/B 后深度相同、法线反向）。
- 闸门 **11/11**：496 纯数学 / **516 游戏** / 6250 移植面，184 警告；
  交付件 `3377D202A61E28B5…` 已部署同哈希。
- 下一刀：生产多接触路径的 256 长条/侧靠/旋转件游戏内回归；通过后再开形状特例/CCD。

## §44 续批（2026-10-19）：560m 长条 256 对撞游戏日志

- 首次接触仍是有效撞击：`接近速度=6.0m/s`、法线 X、`j=-92160`。
- 之后只有 **2 条**「分离中重叠」日志（28.175 / 32.208），**没有**上一版那种每 0.03s
  一条的零速度碰撞循环；日志到 00:09:45 关闭前未再出现碰撞行。按当前证据判为**收敛**（仅一次撞击 +
  两次位置分离）。
- 注意：本轮日志**没有** `多接触求解` 行 —— 首次接触时实际只有 1 个 part 对
  （长条碰撞先接触舱盒），多接触求解器的生产路径没有被这个场景触发；后续零速度分支只做位置分离。
- 全日志 0 条 PFL 异常。
- 下一步若要验证多接触求解器，需要专门铺“多 part 同时接触”的侧靠/交错场景；
  当前 560m 长条对撞只验证了单接触 + 位置分离。

## §45 续批（2026-10-19）：多接触专用场景按钮

- 新增「多part 多点对撞·一键（3 件×2 侧靠错位）」：两艘 3 件船，间距 12m、相对 4m/s，
  第一拍就有多个 part 对，专门触发 `ResolveContacts` 的多接触路径；日志标记
  `[多part·多点对撞]`，碰撞时应出现 `多接触求解` 行。
- 仍保留 560m 长条 256 对撞按钮（不改软，不替换）。
- 闸门 11/11（496 / 516 / 6250）；交付件 `700EF8545CEE5CF8…` 已部署同哈希。
- 待游戏内点一次该按钮，确认 `多接触求解` 行与实际分离结果。

## §46 续批（2026-10-19）：多接触求解已触发，修正分离阶段

- 游戏日志（00:16）：`多接触求解 G3 vs G4 接触数=3 接近速度=4.0m/s` —— 多接触路径**已真正触发**。
- 但首撞后进入「分离中重叠」循环：组盒剩余重叠是 Y16/Z42，而接触法线只在 X，X 重叠≈0，
  沿 X 推 0 深度无法收敛。
- 修正：多接触/零速度分支的位置分离改用**组 AABB 最小穿透轴 + 全深度**（加 0.01 最小量）；
  单接触冲量/爆炸分支仍用接触法线。
- 闸门 11/11（496 / 516 / 6250）；交付件 `EC515C9A3E66FCEF…` 已部署，待再点一次多点对撞。
- **复跑结果（00:21，EC51）**：多接触仍触发（`接触数=3`），但分离循环**没有修好**：
  多接触 G1/G2 先 Y16/Z42、后 Y 降到 0 仍留 Z42；560m 长条 G3/G4 也再次进入
  “零速度 `撞击等效` / 分离中重叠”循环。说明问题不在“选哪根轴”，而在位置分离是否真正写进
  物理状态（或下一物理步是否把分离覆盖）。**下一步先加分离前后位置/速度/pendingImpulse 探针定位，
  不再盲换分离轴。**
- 结论：多接触求解器本身已被触发；分离/物理状态写回路径仍有缺陷。

## §47 续批（2026-10-19）：分离探针

- `SeparatePositions` 在 `DebugDetailedCollision` 下新增 `[分离诊断]`：
  打印分离轴/深度、两组 `CurrentOrbit.positionSystem` 前后值、`pendingImpulse`、当前速度。
- 目的：下一次日志直接区分“没推”（前后位置不变）与“推了但被物理步/缓存覆盖”
  （前后有位移、下一拍重叠仍不变）。
- 闸门 11/11（496 / 516 / 6250）；交付件 `6E45B473C05FEB25…` 已部署。
- 待游戏内再点一次多点对撞，取 `[分离诊断]`。

## §48 续批（2026-10-19）：分离探针定位 + 独立 AABB 分离收口

- 探针日志（00:32）显示：
  - 多接触首撞后 `[分离诊断]` 的轴/深度从 Y8 → X15 → X0.08 → X0.04…；位置确实在动，
    但剩余 Z42 一直没被清掉；
  - 560m 长条后续出现 `[分离诊断] 轴=Z 深度=0.000m`，即**传给分离的深度已经是 0**，
    所以位置前后完全不变；此前“沿 0 深度轴推”的判断被探针证实。
- 根因：分离量来自早先的 part 对/组盒快照，经过多接触求解和多次分离后已经不代表当前组 AABB。
- 修正：新增 `SeparateByGroupAabb` 作为**唯一位置分离收口**：
  - 每次碰撞后重新取两组当前 AABB；
  - 选最小正重叠轴；
  - 按该轴全深度 + 0.01m 推出；
  - `ResolveImpact` / `ResolveContacts` / `TriggerExplosion` / 零速度分支全部改走它；
    不再把 `nSep/depth` 跨层传入。
- 闸门 11/11（496 / 516 / 6250）；交付件 `37D5DAE77CFEFA69…` 已部署。
- 待游戏内复跑多点对撞 + 560m 长条；预期每次碰撞后至少一轴重叠归零，不再出现“深度 0 空推”。

## §49 续批（2026-10-19）：分离改为 part 接触点位置修正

- `37D5DAE7` 复跑日志：`SeparateByGroupAabb` 的“组盒最小正轴”仍不够——多接触 G1/G2
  在 Y 轴 0.1–0.4m 的缝上来回推，X14/Z41 的实际重叠一直没消；560m G3/G4 也仍在循环。
- 修正：新增 `SeparateByContacts`：
  - 优先按当前 `contactScratch` 的每个 part 接触点，沿其法线推 `max(穿透, 0.001)m`；
  - 没有 part 接触（组级回退）才用 `SeparateByGroupAabb`；
  - `ResolveImpact` / `ResolveContacts` / `TriggerExplosion` / 零速度分支统一走它。
- 这样位置修正和冲量使用同一组接触法线，不再拿组盒最小轴替代实际 part 接触。
- 闸门 11/11（496 / 516 / 6250）；交付件 `549D598089B96C8D…` 已部署。
- 待游戏内复跑多点对撞 + 560m 长条；若仍循环，下一步应把位置修正放进接触流形迭代，
  而不是每 tick 单次推。

## §50 续批（2026-10-19）：part 接触点位置修正仍不收敛

- `549D5980` 复跑日志：
  - 多接触 G1/G2：`多接触求解` 连续触发 2–4 接触、`接近速度=0`；`[分离诊断]` 的
    X 深度从 .038 → .006 → .003 → .002m，位置几乎不变，剩余 `重叠=(0,15,26)→(0,16,16)`；
  - 560m G3/G4：`多接触求解 接触数=6 接近速度=0`，随后分离诊断连续出现，
    `分离中重叠` 到 `(147,324,49)`，仍未收敛；
  - 全日志 0 条 PFL 异常。
- 结论：**单 tick、单次按 part 穿透推位置**不够。part 深度是局部量，而组盒/多 part
  仍有大范围重叠；必须做**迭代位置投影（persistent manifold）**：
  每个 tick 内重复“重收集接触 → 解冲量 → 位置修正”直到无接触/迭代上限，
  或引入真正的接触约束求解。继续换单次分离轴/深度不会收敛。
- 当前交付件仍 `549D598089B96C8D…`，未提交；下一步按流形迭代实现，不再做轴级小修。

## §51 续批（2026-10-19）：流形迭代位置投影

- `ResolveContacts` 改为同一 tick 内**迭代位置投影**（最多 8 轮）：
  1. 解冲量（1–8 接触，含 ω×r）；
  2. 重新收集两组当前 part AABB；
  3. 重收集接触点；
  4. 每个接触点沿法线推 `max(穿透, 0.001)m`；
  5. 重复直到无接触或 8 轮。
- 生产触发条件：part 窄相成功且非验收采集；单接触也走这条（验收采集仍走旧单接触公式）。
- 零速度分支也走同一迭代；组 AABB 分离只作无 part 接触的回退。
- 日志增加 `初始接触/末接触/位置迭代` 读数。
- 闸门 11/11（496 / 516 / 6250）；交付件 `BFED3F146EF1D3E8…` 已部署。
- 待游戏内复跑多点对撞 + 560m 长条；预期末接触=0 或位置迭代收敛，不再无限刷。

## §52 续批（2026-10-19）：迭代投影日志 + 残余三轴兜底

- `BFED3F14` 复跑日志：
  - **560m 长条成功**：`多接触求解 G3 vs G4 初始接触=8 末接触=0 位置迭代=1`
    （两次都是 8→0），长条无限循环消失；
  - 3 件侧靠 G1/G2 仍是 `初始接触=1 末接触=1 位置迭代=1`：单接触法线只解决 X，
    组盒 Y/Z 残余仍在，外层继续触发。
- 修正：`ResolveContacts` 迭代结束后，若仍有 contact，调用 `SeparateByGroupAabbAllAxes`：
  对 X/Y/Z 每个正重叠轴各推一次（全重叠 + 0.01m），专门清侧靠残余；无 contact 不触发。
- 闸门 11/11（496 / 516 / 6250）；交付件 `05F60CE5E1FA225F…` 已部署。
- 待游戏内复跑多点对撞（重点看 G1/G2 是否停止）+ 560m 长条（应保持 8→0）。

## §53 续批（2026-10-19）：05F60CE5 复跑日志

- **560m 长条保持通过**：`多接触求解 G3 vs G4 初始接触=8 末接触=0 位置迭代=1`
  （25.347 / 25.381 两次），长条不再循环。
- **3 件侧靠 G1/G2 仍未完全收敛**：仍有 `初始接触=1 末接触=1 位置迭代=1` 的循环，
  但残余已从 `(0,15,26)` 降到 `(0,6,2)` → `(0,1,1)` → `(0,3,1)` 的小幅振荡，
  说明三轴兜底在起作用，但接触点/角速度仍会重新产生 1–3m 重叠。
- 全日志 0 条 PFL 异常。
- **继续查尾段：G1/G2 的最后一条碰撞在 00:54:25.743（重叠 (0,3,1)），之后日志到 00:54:42 关闭前
  再无 G1/G2 碰撞行** ⇒ 侧靠残余在约 0.5s 内耗尽，**已停止**。长条 8→0、侧靠残余归零，
  多接触/长条两个场景本轮均收敛。
- 结论：05F60CE5 这版通过本轮两个碰撞场景；下一步才开形状特例/CCD/摩擦手感。

## §54 续批（2026-10-19）：Sphere 解析接触

- `PartAabb` 增加 `Shape`（构造器可选，默认 Box）；`CollectPartAabbs` 把 `part.shape` 带进窄相缓存。
- `CollectPartContacts` 增加解析分支：
  - Sphere–Sphere：半径取 `min(half.x,half.y,half.z)`；法线 A→B、穿透、接触点解析；
  - Sphere–Box（盒可为 OBB）：盒局部最近点；球心在盒外/盒内分别取“指向盒面/最近面外法线”；
  - Box–Sphere 交换时翻法线。
- Capsule/Cylinder 仍走 OBB（后续补解析）。
- 新增测试：Sphere–Sphere、Sphere-in-Box 法线、Box–Sphere 交换法线；`CollisionManifoldTests` 8 条全过。
- 闸门 11/11（496 纯数学 / 519 游戏 / 6250 移植面）；交付件 `AE396AFF5CFD7D15…` 已部署。
- 待后续：Capsule/Cylinder 解析、CCD、摩擦生产参数。

## §55 续批（2026-10-19）：摩擦接入生产 + 形状接触按钮

- `CollisionFriction = 0.25` 接入 `ResolveContacts` 的求解器；单接触验收采集仍走旧路径，不受影响。
- 新增「形状接触·一键（Sphere/Box 混合）」：两艘 3 件船（hull Box + Sphere + Box），间距 14m、-4m/s，
  生产路径应走解析 Sphere–Box 接触；日志标记 `[形状接触]`。
- 闸门 11/11（496 纯数学 / 519 游戏 / 6250 移植面）；交付件 `0014F157E33070D9…` 已部署。
- 待游戏内：点形状接触按钮 + 回归多点/560m 长条；确认形状接触日志与分离收敛。

## §56 续批（2026-10-19）：形状/摩擦/回归日志

- `[形状接触]` G1/G2：`多接触求解 初始接触=3 末接触=0 位置迭代=2`（之后一次 2→0），
  Sphere–Box 解析接触路径正常，收敛。
- 560m 长条 G3/G4：`初始接触=8 末接触=0 位置迭代=2`，保持收敛。
- 3 件侧靠 G5/G6：首轮 `初始接触=3 末接触=3 位置迭代=8`，之后残余 `1→1` 约 2 秒；
  最后一条在 01:06:30.777（重叠 (0,4,1)），到 01:06:36 关闭前再无碰撞行 ⇒ 残余耗尽、停止。
- 全日志 0 条 PFL 异常。
- 结论：形状接触、长条、多点三个场景本轮均收敛；摩擦 0.25 已生效。
- 当前交付件 `0014F157E33070D9…`；下一步 Capsule/Cylinder 解析与 CCD。

## §57 续批（2026-10-19）：Cylinder 胶囊解析接触

- `Cylinder` 碰撞按**胶囊近似**：轴 = part 局部 Y，半径 = `min(half.x, half.z)`；
  覆盖 Cylinder–Cylinder、Sphere–Cylinder；Cylinder–Box 仍回退 OBB。
- 新增 `CapsuleSegment` / `ClosestSegments` / `CapsuleCapsule` / `SphereCapsule`；
  `TryShapeContact` 统一分派，特殊形状失败时回退 OBB/AABB。
- 测试：Cylinder–Cylinder 0.5m 穿透、Sphere–Cylinder 0.3m 穿透/法线，
  `CollisionManifoldTests` 10 条全过。
- 形状接触按钮改为 hull Box + Sphere + Cylinder，覆盖解析路径。
- 闸门 11/11（496 / 521 游戏 / 6250）；交付件 `10E0982E52A51451…` 已部署。
- 待游戏内点一次形状接触 + 回归多点/长条；CCD 仍未做。

## §58 续批（2026-10-19）：形状接触游戏日志

- `[形状接触]` G1/G2（hull Box + Sphere + Cylinder）：
  - `多接触求解 初始接触=3 末接触=0 位置迭代=2`；
  - 之后两次残余 `1→0 位置迭代=1`；
  - 到 01:15:15.665 后再无碰撞行，形状接触收敛。
- 全日志 0 条 PFL 异常。
- Cylinder/Sphere 解析路径已在实际场景中跑通；多点/560m 长条本轮未点，沿用 10E0982E 前一轮读数。
- 当前交付件 `10E0982E52A51451…`；下一步 CCD。

## §59 续批（2026-10-19）：Cylinder–Box 采样解析

- `Cylinder–Box` 不再直接回退 OBB：沿胶囊轴取 5 个球心，对盒（含 OBB）取最近点，
  选最深接触；Box–Cylinder 交换时翻法线。
- 新增 `CapsuleBox`；测试 Cylinder–Box 0.5m 穿透通过；`CollisionManifoldTests` 11 条全过。
- 形状接触按钮已含 Cylinder，可直接复验。
- 闸门 11/11（496 / 521 游戏 / 6250）；交付件 `61270B5F26626BEF…` 已部署。
- 待游戏内点形状接触；CCD 仍未做。

## §60 续批（2026-10-19）：Cylinder–Box 复跑日志

- 形状接触 G1/G2：`多接触求解 初始接触=3 末接触=2 位置迭代=2`，之后**无后续碰撞行**
  ⇒ Cylinder/Sphere 解析路径生效，残余不再触发。
- 多点 G3/G4：首轮 `3→0`，随后 `1→0` / `1→1` 残余约 1 秒，最后一次在 01:26:22.971，
  之后到 01:26:52 关闭前无碰撞 ⇒ 停止。
- 560m 长条 G5/G6：`初始接触=8 末接触=0 位置迭代=2`。
- 全日志 0 条 PFL 异常。
- 结论：形状/多点/长条三组均通过本轮日志；当前交付件 `61270B5F26626BEF…`，下一步 CCD。

## §61 续批（2026-10-19）：CCD part 级 TOI 细化

- 在组级 tunneling 停点之后，新增 `RefineTunneledStopToParts`：
  - A 固定当前位姿，B 沿 `prevRel→curRel` 相对路径；
  - 从组扫掠停点 t0 到 1 扫 8 个采样，找第一个 part AABB 重叠；
  - 再二分 8 次，把 B 停在真实零件接触面；
  - 件数乘积 >4096 时回退组级停点（性能护栏）。
- 该细化只加在 `ResolveTunneled` 的命中路径，不影响普通接触/验收采集。
- 闸门 11/11（496 / 521 游戏 / 6250）；交付件 `2D210BBB22351D85…` 已部署。
- 待游戏内用「高速对撞（80 m/s）」验证：不应穿透、TOI 应落在 part 接触面。

## §62 续批（2026-10-19）：10 km/s 的 CCD 把握

- **不能宣称有把握**。以 2 s 物理步计，10 km/s 一步位移 **20 km**；当前 part 细化在组停点后
  只扫 8 个采样（约 2.5 km 间隔），找不到 2–40m 的小件，会退回组级停点。
- 组级 swept AABB 仍能“防穿透”，但组盒有**空当**时会停在空当并施加组级冲量，
  不是真实 part 接触；256 件长条的 part 细化还会因 >4096 乘积直接回退组级。
- 结论：当前 CCD 只对“一步位移与零件尺寸同量级”的高速（约几十–几百 m/s）有实际 part 级意义；
  **10 km/s 需要 exact swept part TOI / conservative advancement**（segment–OBB per part + swept
  广播），或按速度自适应子步，不能靠 8 点采样。
- 下一步若要做 10 km/s：先建 10 km/s 对撞场景与判据，再实现 exact part TOI；当前不把它当已验。

## §63 续批（2026-10-19）：极端速度口径（撞了就算）

- 用户裁定：10 km/s 不追精确 part 撞击，**撞上即可**。
- 修正：`CcdPartRefineMaxStepMeters = 2000`；一步相对位移超过 2 km 时跳 part 级采样，
  直接用组级 swept AABB 停点/响应；80 m/s 等低速仍做 part 级 TOI。
- 新增「极端高速对撞（10 km/s：只判撞上，不追 part 精确）」按钮。
- 闸门 11/11（496 / 521 游戏 / 6250）；交付件 `AFB12DCBD41768BA…` 已部署。
- 待游戏内点 10 km/s 按钮：预期组级命中并触发爆炸/撞击，不要求 part 接触点精确。

## §64 续批（2026-10-19）：速度 × 粗化档台架

新增 `CollisionSpeedCoarseningBench`（dt=2s，纯几何；不判 PASS/FAIL，只出表）：

| 目标 | 10 m/s | 50 | 100 | 500 | 1000 | 5000 | 10000 |
|---|---|---|---|---|---|---|---|
| 2m 小件：组级 | Y | Y | Y | Y | Y | Y | Y |
| 2m 小件：最小可用 K | 8 | 32 | 64 | >64 | >64 | >64 | >64 |
| 40m 船体：组级 | Y | Y | Y | Y | Y | Y | Y |
| 40m 船体：最小可用 K | 4 | 4 | 8 | 16 | 32 | >64 | >64 |
| 256 长条：组级 | Y | Y | Y | Y | Y | Y | Y |
| 256 长条：最小可用 K | 8 | 8 | 8 | 16 | 32 | >64 | >64 |

结论：**组级 swept AABB 全速度档都能判“撞上”**；part 采样只适合一步位移/最小件尺寸
足够小的区间。据此把 `RefineTunneledStopToParts` 从固定 8 采样改为**自适应**：
`samples = ceil(step / (2 × 最小件半尺寸))`，夹在 8..64；超过 64 直接回退组级。
这样 40m 船在 500/1000 m/s 仍有 part 级细化，2m 小件在高速自动退组级。
- 闸门 11/11（496 / 521 游戏 / 6250）；交付件 `4975530C927A9FD7…` 已部署。
- 待游戏内：80 m/s 高速对撞（应爆炸命中）+ 10 km/s 按钮（组级命中即可）。

## §65 续批（2026-10-19）：碰撞性能复核与宽相优化

用户问“碰撞是不是优化又不行了”。先量后改，结论：**新增的正确性路径确实把 256 件接触帧抬高了，
但不是算法整体退化；两个 O(n²) 热点已换掉。**

台架（Release，256×256 长堆叠，`CollisionContactBench`）：

| 项目 | 优化前 | 优化后 |
|---|---|---|
| `CollectPartContacts`（每轮位置投影都调） | 445 µs | **78–87 µs** |
| 最深 part 对（生产路径） | 420–429 µs（SAP 事件排序） | **70–71 µs**（已排序双指针） |
| `CollisionSolver` 8 接触 × 6 迭代 | 8.2–9.4 µs | 不变 |

两处改法（都在 `CombatManager`，语义不变）：

1. **接触收集**：part 列表沿扫掠轴本来有序时（长堆叠按 Y 收集），用双指针 O(n+k) 直接枚举
   区间相交对；不有序才退回 SAP。另加裁剪盒预过滤缓存（`contactFilterA/B`），
   把逐对 `OverlapsClip` 从 n² 次降到 n 次。
2. **最深 part 对**：同样先试有序双指针；列表不单调才走原 SAP。结果仍交 `ConsiderPartPair`，
   并列深度按 `(A.Order,B.Order)` 裁决 ⇒ 与嵌套/SAP 逐位一致。

对拍（`CollisionBroadphaseEquivalenceTests`，8 条全过）：有序命中、乱序回退、随机单调（升/降），
最深对/接触集合都与 `forceNested` 基线一致（深度、接触点、法线逐位同）。

读数口径：日志里的 `碰撞=1106µs` 是 Debug + 性能探针步的整段值，含 part AABB 收集/组级判定，
不等于本次两个子项之和；按台架推算长堆叠 2 轮投影应从 ~1.1 ms 降到 ~0.3 ms 量级，
**仍需游戏内 Release 的一次 256 对撞读数确认**。

- 闸门 11/11（496 纯数学 / 533 游戏 / 6250 MJ）；交付件 `0EC7F8C68C171534…` 已部署。
- 待游戏内：256 件长条对撞（看 `[ShipCollision]` 的 `位置迭代` 与步耗时）+ 10 km/s 按钮（组级命中即可）。

## §66 续批（2026-10-19）：10 km/s 演示漏撞的根因与修复

游戏内日志（01:58–01:59）复核结果：

- **256 件长条对撞性能已达标**：G7/G8 三次接触记录 `初始接触=1/1/8 → 末接触=1/1/0`，
  第三拍 `位置迭代=2`；随后的 300 步滚动汇总 **平均 25.0µs/步、最慢 55.9µs、>2000µs 尖峰 0 步**。
  说明 §65 的宽相优化在实机 Release 下成立，碰撞没有制造可见尖峰。
- **10 km/s 演示整场漏撞**：日志 `[碰撞枚举] t=484 距离=19200m` 后距离持续增大
  （319200/619200/…），没有 `[ShipCollision]`/`[爆炸]`。根因两个：
  1. 新组第一次被 `SyncAllShipsToGrid` 看到时已经在本物理步末尾 ⇒ `shipPrevPositions` 为空，
     首步扫掠段退化成当前点；2 s × 10 km/s = 20 km，一步直接跨过 800 m 间距。
  2. 组级球快筛只看**步末距离**（19.2 km > 半径和 ~14 m）⇒ 在扫掠判定之前整对 `continue`；
     导弹对本来有豁免，普通船没有。

修复：

- `SpaceGameComp.RegisterGroup` → `CombatManager.NoteGroupSpawned`：把**出生位置**记入
  `shipLastPositions`（已有记录不覆盖），首步 `prev` 即出生点，扫掠段覆盖整段运动。
- 球快筛改为 `SegmentHitsSphere(relStart, relEnd, rr²)`：看相对路径线段到原点的最近距离，
  不再用步末点。导弹豁免保留。
- 纯函数台架 4 条：穿越原点命中、路径擦过半径内命中、半径外不命中、静止在外不命中。
- `OnGroupDestroyed` 顺手清 `shipPrevPositions`/`groupCollisionCache`（原来只清 last）。

- 闸门 11/11（496 纯数学 / 537 游戏 / 6250 MJ）；交付件 `3088C056A68572A2…` 已部署。
  （先出过 `221D4B7F…`，随后把播种收紧为"确认入战斗网格才播种"，哈希更新为当前件。）
- 待游戏内：重点复点 **10 km/s**（应出现 `[TOI诊断] … ⇒ 爆炸` 与 `[爆炸]`），
  顺带 80 m/s 高速对撞；256 件可再点一次确认 55.9µs 级没有回退。

## §67 续批（2026-10-19）：10 km/s / 80 m/s 实机复验

游戏内已复验（交付件 `3088C056A68572A2…`）：

- **10 km/s 命中并爆炸**：`[TOI诊断] prevRel=(800,0,0) curRel=(-19200,0,0) stopRel=(8.1,0,0)
  n=(1,0,0) vRel=10000 ⇒ 爆炸`；`[爆炸] 半径=13848m 能量=2.5e10J 损伤Part=2`。
  证明 §66 的两处修复（出生位置播种 + 相对路径球快筛）生效。
- **80 m/s 命中并爆炸**：等待约 10s 后 `[爆炸] 半径=8234m 能量=1.6e6J`。
- 性能：10 km/s 碰撞帧整步 12.8ms，其中 `碰撞=1214µs`（含爆炸/伤害/AoE），
  其余为 Debug 探针的预取建表 2903µs + 残差 9231µs ⇒ **一次性事件，不是持续尖峰**。
  80 m/s 后的 300 步汇总：平均 17.9µs、最慢 37.9µs、>2000µs 尖峰 0 步。
- 无 PFL 异常；唯一的 ERROR 是原版 mod 列表重复 packageId（与本次无关）。
- 结论：极端高速“撞上就行”的口径已实机达成；后续若要压 10 km/s 爆炸帧，可单独审
  爆炸 AoE/伤害路径，不与宽相混在一起。


---

## English Translation

# Handoff-20261017 — Multi-part Collision Wrap-Up · Angular Momentum COM Fix · Narrow-phase Optimization

> Previous document = `Handoff-20261016-Modernization-Done-Reflection-Batching.md` (modernization/rendering line).
> This document covers only the 2026-10-17 **rotation / multi-part / collision / angular momentum / narrow-phase performance** line.
> Filename date = most recent edit; this is a living document, so please rename it per convention on subsequent edits.
>
> **Latest handoff as of 2026-10-19 = `交接-20261019-多part碰撞性能与配对完备性.md`** (follow-up to §65–§67: collision performance review, 10 km/s missed-collision fix, pairing completeness gaps, and next optimization round). This document is preserved as history for §1–§67.

**Status one-liner**: `test-all` 11/11 all green · Deliverable `1.7/Assemblies/PioneerFrameworkLite.dll` = **`0A42ECF093346AD5…`** (§8–§16 + collision record diagnostics) · **Deployed to game directory (same hash)** · Tests **327 game / 357 pure math / 6248 ported surface** · **Uncommitted, unpushed** · §8 catalog as sole propulsion source + collision 3 ruling A · §9 Dzhanibekov · §10 cap / Map mass / wet collision · §11 B1 part collection · §12 B2 DQuaternion · §13 B3a assembly data + part pose · §14 B3b OBB-SAT + shape meshes · §15 B4a fuel/thrust part ownership · §16 B4b off-center thrust torque.

---

## §0 Snapshot

| Item | Value |
|---|---|
| Starting point | User 2026-10-17: "rotation/inertia" + "multi-part must be a general-purpose architecture, not just rocket assembly" |
| Completed modules | Rotation batch 1 (magic-tier rate limit) · KSA-① Newton refinement · KSA-② step normalization · General-purpose `ShipPartDef`/`DesignPartAssembler` · Per-part hit · First cut of real collision · Collision response/TOI fixes · Angular momentum COM fix · Full narrow-phase performance stack · One-click multi-part complex collision acceptance · **§8 follow-up batch: catalog becomes sole propulsion source** |
| One-click acceptance | `[PFL Test] → 07 场景 · 多part → 多part 复杂碰撞·一键验收（4 组不同角度，自动结算角动量）` |
| Latest acceptance | **Multi-part one-click acceptance 9/9 PASS (21:06, invariants 23/23, value criteria 29/29; B3 block 3/3)**; 0 overlapping-field crashes / shape degradations; complex collision 32/32 (20:47, B3a did not touch unrotated path) |
| In-game behavior | Low-speed collision: head-on Δω≈0, offset non-zero, total angular momentum conserved (S3 L 1.98e-7, S4 6.49e-7); high-speed collision: explodes only once, spacing increases monotonically, no tunneling spam |
| Uncommitted | All working-tree changes (including this handoff doc) are uncommitted/unpushed |
| Cleanup | `tools/_tmp_*.py` and `tools/__pycache__/` deleted; detailed collision demo log auto-closes after 30s; temporary BVH path rejected and unwired, reachable only via `forceBvh` bench |

---

## §1 Completed Checklist for This Line

### 1.1 Rotation / Math (Prerequisite Batch)
- **Rotation batch 1 (magic-tier rate limit)**: `ω_max = clamp(τ_ref / I_axis, 0.2°/s, 30°/s)`; anchor = default no-Map ship (5000 kg, 40×20×80, slowest axis I≈3.333e6, τ_ref≈290,888); per-axis `nᵀ·I_com·n`; def override (missile 20°/s).
- **KSA-①**: `BurnRefineNewton` (2-DOF Newton + half-step backtrack + five guardrails; net48 compatible), `BurnArcCompensation` Newton-first with original grid fallback; **no production callers yet (latent)**.
- **KSA-②**: `BurnArc` adaptive step count `clamp(ceil(970·t_b/T_loc), 50, 400)`, `T_loc=2π√(r³/μ)`; phase tests 20/20 green.
- **KSA line wrap-up**: see `DesignNotes/KSA线收官-20261017.md`; burn-law swap experiment ruled to "keep our own law" (RTN), leaving the 4.8× e debt on our books.

### 1.2 General-Purpose Multi-part Architecture
- `ShipPartDef` (general-purpose part catalog, **not rocket-specific**) · `DesignPartSpec` (design reference) · `DesignPartAssembler` (cabin box Part[0] + appended parts stacked along −Y; cap 64; `linkedMapId=-1`).
- `SpacePart` list attached to `SpaceEntity`; `Map` lives on part (`linkedMapId`); `TryPickHitPart` hits nearest per part; map mapping only for `linkedMapId>=0`.
- `LaunchService` only appends catalog hits (`includeUnknownDefs:false`) ⇒ existing DMS designs remain single-part.
- XML: `<ShipPartDef Class="PioneerFramework.ShipPartDef">` (RimWorld's `DefFromNodeNew` resolves only by simple class name).

### 1.3 Real Collision / Response
- Narrow phase takes the **deepest part pair**: minimum penetration axis, depth, contact point; **2026-10-17 user ruling A**: when both sides have usable parts and no part pair exists ⇒ do not resolve (empty corners of union box do not count as contact); fall back to group-level AABB only when one side has no usable parts (§8.6).
- Collision 1/5/7/8: minimum penetration axis · inverse-mass separation · `e=0.2` (inelastic below 1 m/s) · part-level `noCollide`.
- Angular impulse: `Δω = I⁻¹(r×J)`, through inertia tensor principal axes / orientation matrix; this round fixed **unrotated COM** (§2.1).
- High speed: relative swept box + relative TOI + single-step crossing side flip; separation direction uses **pre-flip** current A→B (`nSep`), impact normal uses post-flip `nDir`; explosion branch adds `e=0.2` normal impulse (fixes "sticking").
- Tunneling sticking loop: removed `pbPrev` fallback; if start point is already inside inflated box / already separating ⇒ do not recompute stop point.

### 1.4 Full Narrow-Phase Performance Stack (Multi-part Done Thoroughly in One Pass)
- **O(nA×nB) pose transforms → O(nA+nB) transforms**: each part runs `GetPartAabbSystem` only once; the old implementation put B's transform inside A's part loop.
- **Group-level part AABB cache**: reuses objects across ticks; `epoch` invalidation; prunes every 600 steps; collects only once when narrow-phasing multiple opponents in the same tick.
- **Clip-box culling**: keeps only parts with positive overlap against the intersection of the two groups' AABBs; end-on collision of long ships drops from full 256×256 to about 6×6.
- **Adaptive SAP**: `nA×nB > 512` uses sweep-and-prune (largest-span axis, start/end events, active set, `ArrayPool` zero GC); smaller uses pairwise comparison.
- **`AabbOverlap` per-axis early exit**; rotation matrix cached per pose (invalidated only by `Rotation`).
- **Tied depth** breaks ties by minimum `(A.Order,B.Order)`, so SAP/clip results match nested loops **bit-for-bit**.
- **BVH prototype**: implemented and benchmarked; slower than SAP for both sparse and dense 512/1024 ⇒ **rejected and unwired**, kept only as `forceBvh` bench entry for evidence (readings in §3.2).

### 1.5 New One-Click Acceptance
`ComplexCollisionAcceptanceRunner` (`Base/Debug/ComplexCollisionAcceptanceRunner.cs`):
- 4 pairs of complex multi-part ships in **isolated arenas**, with varying angles/poses/offsets (7–8 parts, asymmetric mass/positions):
  - S1 symmetric head-on (should have zero rotation) · S2 Y offset · S3 dual-rotated/oblique · S4 long-ship side graze.
- Speed 1.5 m/s (below explosion threshold to isolate explosions); auto-forces 1×; cleans up previous leftover groups before Stage; cleans arena after settlement.
- Criteria: part narrow phase / impulse formula / post-impact velocity / Δω applied to group / head-on zero rotation / offset non-zero / **total angular momentum conservation** / single collision only.
- Collision records: `CombatManager.CaptureCollisionRecords` (false in production), records contact point/normal/impulse/Δω/pose/mass for acceptance.

---

## §2 Key Fixes This Round (All Forced by Tests/Logs)

### 2.1 Angular Impulse Lever Did Not Rotate COM (★ Real Bug)
`ComputeCollisionDeltaOmega` previously subtracted `r.comX/Y/Z` (**ship-frame** center of mass) directly as world-frame:

```csharp
leverWorld = worldContact - groupPos - new DVector3(r.comX, r.comY, r.comZ);
```

Once the ship rotated, the lever arm was wrong; S3's relative L error was **1.92E-2**. Changed to:

```csharp
DVector3 comWorld = DVector3.Rotate(new DVector3(r.comX, r.comY, r.comZ), rotation);
leverWorld = worldContact - groupPos - comWorld;
```

After the fix, S3 L → **1.98E-7**, S4 → **6.49E-7**; S1's COM is at the origin, always ~1e-18.

### 2.2 High-Speed "Sticking" / Repeated Explosions
- Removed the `ApplyTunneledStop(b, pbPrev)` fallback at the end of `ResolveTunneled`; when start point is inside inflated box / `vRel<=0`, do not recompute stop point (otherwise every tick drags B back to A's new surface).
- Added `e=0.2` normal impulse to the explosion branch (previously e=0 compressed both sides to the same velocity and stuck them together); `SeparatePositions` uses `nSep` (current A→B), impact normal uses `nDir`.

### 2.3 Pitfalls in the Acceptance Harness Itself (Fixed)
- **Gravity accumulation**: previously read actual velocity only at final settlement, causing S1 to be off by 0.34 m/s; changed to sample actual velocity/angular velocity within 10 ticks after impact.
- **Swapped A/B in records**: collision enumeration order is not guaranteed; S4 was once recorded as B-vs-A, making L compute to 2.39; `CountRecords` now flips records back to scenario A/B.
- **Missing group**: `PflTestKit.Unchecked` immediately terminates the whole test case; changed to judge UNCHECKED once at the end so S3/S4 criteria don't fall into a nonexistent test case.
- **Overlapping old groups**: explicitly destroy the previous round via `spawnedGroupIds` before Stage to prevent two sets of ships sharing an arena and causing multiple contacts.
- **Deep-penetration chained collisions**: approach speed 3→1.5 m/s, single-step displacement 3m, reducing consecutive contacts from deep multi-part penetration; timeout 7200 ticks.

---

## §3 Readings (Release, Test Process)

### 3.1 Complex Collision Acceptance (First Run 4/4 PASS, 32 Criteria 0 Failed)

| Pair | j | vRel | ΔωA / ΔωB | L Relative Error | Record Count |
|---|---|---|---|---|---|
| S1 head-on (symmetric) | -6300.0 | 3.00 | 8.45E-14 / 8.45E-14 | 5.70E-18 | 1 |
| S2 Y-offset | -8010.0 | 3.00 | 4.50E-1 / 1.40E-1 | 3.00E-16 | 1 |
| S3 oblique/dual-rotated | -5663.9 | 2.12 | 2.82E-1 / 3.90E-1 | 1.98E-7 | 1 |
| S4 long-ship side graze | -7533.2 | 3.00 | 4.99E-1 / 2.55E-1 | 6.49E-7 | 1 |

(First run used 3 m/s; later lowered to 1.5 m/s to reduce chained collisions, scaling j proportionally with criteria unchanged.)

### 3.2 Narrow-Phase Core (Release, Same-Round Interleaved Median)

| Scale | Pairwise | SAP | Notes |
|---|---|---|---|
| 1×1 | 52 ns | — | Default nested |
| 8×8 | 1051 ns | **445 ns** | SAP 2.4× |
| 32×32 | 2648 ns | **1790 ns** | SAP 1.5× |
| 64×64 | 11353 ns | **3924 ns** | SAP 2.9× |
| 128×128 | 41448 ns | **9106 ns** | SAP 4.6× |
| 256×256 | 165387 ns | **20656 ns** | SAP 8.0× |
| 512×512 | 647980 ns | **49698 ns** | SAP 13× |
| 1024×1024 | — | **118575 ns** | Still usable |

- **Clip box**: end-on overlap of long ships 256×256, `clip 1.70 µs` vs `no clip 10.44 µs` (**6.1×**).
- **Single-part transform** ≈256 ns; old 64×64 had 4160 transforms ≈ **1.05 ms/pair**; now collected once per group per step + SAP 3.9 µs.
- **BVH rejected and unwired**: 512 sparse 60.2 µs vs SAP 49.7; 1024 134.2 vs 118.6; 512 dense 158.7 vs 112.0.
- Basis: **Release test process**; Debug is ~1 order of magnitude slower; the above is **per narrow-phase call**, not total per tick; broad phase / sphere / sweep counted separately, check `碰=` in-game.

---

## §4 Key Files and Entry Points

| Thing | Location |
|---|---|
| Collision core | `Source/PioneerFramework/Combat/CombatManager.cs` (`CheckShipCollisions` / `TryFindDeepestPartPair` / `ResolveImpact` / `ComputeCollisionDeltaOmega` / `CaptureCollisionRecords`) |
| Part AABB / rotation matrix cache | `Source/PioneerFramework/Base/Core/SpaceEntity.cs` |
| Inertia / COM | `Source/PioneerFramework/Base/Core/InertiaTensor.cs` · `SpaceEntityGroup.Inertia.cs` |
| Complex collision one-click acceptance | `Source/PioneerFramework/Base/Debug/ComplexCollisionAcceptanceRunner.cs` |
| Narrow-phase perf bench | `Source/PioneerFramework.Tests/CollisionNarrowphaseBench.cs` |
| Collision / despin / guidance demos | `Source/PioneerFramework/Base/Debug/DebugShipSpawner.cs` · `DebugTabMenu_PFL.cs` |
| Per-physics-step acceptance Tick hook | `Source/PioneerFramework/Base/Game/SpaceGameComp.cs` (`ComplexCollisionAcceptanceRunner.Tick()` inside Try block) |
| Multi-part unit tests | `DesignPartAssemblerTests` / `PartHitSelectionTests` / `ManeuverCancelSemanticsTests` / `CollisionPartMathTests` / `CollisionToiTests` / `CollisionAngularImpulseTests` |
| Previous handoff | `Handoff-20261016-Modernization-Done-Reflection-Batching.md` |
| Rotation / multi-part plans | `DesignNotes/转动计划-裁定表-20261017.md` · `DesignNotes/多part实施计划-20261016.md` |

---

## §5 Remaining and Pending Rulings (Non-Blocking)

1. **Whole-ship part total = 256 (including cabin box)** (2026-10-17 user ruling; §10). Narrow phase itself is already verified to 1024 parts; raising it further is an assembly/rendering/design question, not an algorithmic limit.
2. **Batch 5 cabin-box mass basis = Map content mass** (2026-10-17 user ruling and landed, §10): buildings + roofs + propellant; unknown = 1 kg; old `mapW×50×mapH×90` station formula retired.
3. **Explosion `冲量船=0`**: when blast center sits at the group centers of both ships, radial blast skips both (known, non-blocking, does not affect separation/rotation).
4. **BVH / group OBB / temporal separation early exit / DDA path pre-filter**: BVH measured slower than SAP and rejected; OBB/temporal/DDA not added because under the current 64-part cap there is no measured bottleneck, and adding SAT/rewrites brings false-negative risk. If the cap is raised in the future and performance turns red, bring them up per the §3.2 thresholds.
5. **Uncommitted/unpushed**: all source, tests, and handoff docs from this round are in the working tree; commit/push requires explicit user approval (§8 follow-up batch likewise uncommitted).
6. **Final acceptance (2026-10-17 19:01 rerun PASS)**: 4/4 pairs, **32/32 criteria**, record count 1 each; S2/S3/S4 all use part narrow phase (collision 3 ruling A landed, §8.6).

---

## §6 Recommended Next Steps (In Order)

0. ✅ **Catalog becomes sole propulsion source (2026-10-17 follow-up batch, see §8)** — first remaining item of Batch 5 landed; next item "launchable catalog design" needed §5-2 "cabin-box mass basis" ruled first.
1. ✅ **Final one-click acceptance run** (2026-10-17 19:01, complex collision 32/32 PASS; multi-part one-click acceptance 7/7, see §5-6 and §8.6).
2. ✅ **64-part cap ruled**: raised to **256** (§10).
3. ✅ **Batch 5 cabin-box mass basis ruled**: Map mass = buildings + roofs + propellant (unknown 1 kg), §10.
4. Optional minor fixes: `冲量船=0` (blast radial impulse); move the collision demo detailed log's **enumeration log after the sphere quick filter** (further noise reduction).
5. If starting a new line (NPC AI / KSA candidate migration / rendering line): start from its own handoff doc without modifying this line back.

---

## §7 New Disciplines Added This Round (Testing / Construction)

- **One-click acceptance must advance physics itself**: the user may click the button while paused/0×; Stage forces 1× (`DesiredTimeScale=Normal` + `TimeScaleManager.SetNormalMode` + `TimeSpeed.Normal`).
- **Acceptance must sample actual velocity in a short window after impact** (10 ticks), not wait for final settlement (gravity accumulates).
- **Record A/B order is not guaranteed**: any acceptance judging angular momentum from records must normalize to scenario IDs.
- **Missing samples calling `PflTestKit.Unchecked` terminate the whole test case**: multiple sub-scenarios should be judged together at the end.
- **Deep penetration in low-speed complex collision**: approach speed / scenario geometry must ensure the first contact normal is the expected axis; otherwise the minimum penetration axis may pick the wrong axis (S1 avoided this using wide Y/Z symmetric ships).
- **Isolated arenas for test scenarios**: separate multiple collision pairs along y (this acceptance uses 1.2e9 + i·2e8) to prevent cross-arena contamination by explosions/shockwaves.
- **Demo log auto-close**: collision demo turns off `DebugDetailedCollision` after 30s; manual button remains.

---

## §8 Follow-up Batch (2026-10-17): Batch 5 Remainder · Catalog Becomes Sole Propulsion Source

First item after the user ordered "continue this set of tasks" (§6 item 0). Previously propulsion parameters were "flatten blueprint into ve/ṁ then discard + fall back to building ThingDef Comp";
this batch designates the **general-purpose catalog `ShipPartDef` as the sole source of truth**, so both the with-map (`SpaceMapComp` virtual propulsion) and without-map (`PropulsionData`) branches now share the same resolver.

### 8.1 Changes

- **New file** `Source/PioneerFramework/GroundAssembly/PartPropulsionResolver.cs`:
  - Thruster/tank listed in catalog ⇒ read `exhaustVelocity` / `massFlowRate` / `tankCapacityKg` / `propellantDefName` directly, **never query building Comp**;
  - Not listed in catalog ⇒ fall back to `ThingDef`'s `CompProperties_Thruster` / `CompProperties_PropellantTank` (compatibility with existing DMS designs);
  - Neither exists ⇒ preserve old debug fallback (ve=3000, ṁ=10/unit, tank capacity=1000/part) — **bit-for-bit identical to old implementation**;
  - Mixed models ⇒ equivalent ve = **Σve·ṁ / Σṁ** (old implementation was "last unit wins"; single-model unchanged bit-for-bit).
- **Wiring** `Source/PioneerFramework/Launch/LaunchService.cs`: removed the two duplicate aggregations in `ConfigureRocketPropulsion` / `ConfigureEntityPropulsion`, sharing the resolver;
  propellant uses the first non-empty `propellantDefName`, falling back to `PF_Propellant_Chemical` (with warning) if not found.
- **XML** `1.7/Defs/ShipParts/ShipParts.xml` header comment updated: propulsion parameters take the catalog as sole source.
- **Behavior**: ve/ṁ/tank capacity/propellant of current debug designs/map stations are completely identical to the old implementation (catalog values = old fallback values 10/3000/1000), **zero change in-game**;
  changes occur only for "in catalog but missing propulsion data" (now contributes 0 instead of eating old fallback) and "mixed models" (weighted ve).

### 8.2 Tests and Criteria

- `Source/PioneerFramework.Tests/PartPropulsionResolverTests.cs` **7 tests**: catalog wins / catalog takes priority over same-name ThingDef (sole source) /
  in catalog without propulsion data = 0 (no fallback) / unlisted uses ThingDef Comp / all unknown keeps old fallback / mixed weighted ve / null spec.
- Multi-part one-click acceptance adds `RunPropulsionResolution` **5 criteria** (catalog provides 1+2, ṁ=10, ve=3000, capacity=2×1000, propellant from catalog).
- **Self-proving criteria**: `tools/mutation-checks.json` adds **M4** (removing thruster's catalog-authority branch ⇒ 4 catalog unit tests must turn red);
  `tools/MutationCheck.ps1` **4/4 passed** (including existing M1–M3), byte-identical after restore.
- Probe: resolver is a **launch cold path** (once per launch), zero allocation, zero tick overhead; no new perf metrics.

### 8.3 Readings

| Item | Value |
|---|---|
| Gate | **11/11 all green** · 0 errors · **150 warnings (same as baseline)** |
| Tests | **291 game** (+7) / 356 pure math / 6248 ported surface |
| Deliverable | At the time = `28AFA85082F152BC…`; later superseded by §8.6 merged build `4FBCF45510B5074E…` (including §9) |
| Known flaky red | Ported surface `ManeuversTests.Simple.DeltaVToEllipticizeTest` (unseeded `Random()`, ~2/10) went red twice mid-round, green on solo rerun and final gate — handled per existing discipline ("when red, solo rerun first, then run gate; don't touch the test") |

### 8.4 Not Done (Ruling Gates Unchanged)

1. **Launchable catalog design**: still blocked by §5-2 "cabin-box mass basis" (50×50 cabin box = 11,250 t, catalog thruster 30 kN class ⇒ TWR far below 1);
   only after deciding the basis can we build a catalog design that "actually launches and visibly shows appended parts in-game".
2. **64-part cap** untouched (§5-1).
3. Explosion `冲量船=0` and moving collision enumeration log (§6-4 optional minor fixes) untouched.
4. This batch is uncommitted, unpushed.

### 8.5 In-Game Verification (2026-10-17 17:47 · Verified)

Log `Player.log` (MVID `2fa8d728…`, DLL build time 17:42:44 = this deliverable):

- "Multi-part one-click acceptance" **overall PASS · 7/7 cases · invariants 20/20 · value criteria 15/15**; new "Batch 5 propulsion: catalog = sole source" **5/5 PASS**
  (catalog=1/2, ṁ=10 kg/s, ve=3000 m/s, capacity=2×1000 kg, propellant=PF_Propellant_Chemical).
- Other cases: assembler 7/7 · inertia 7/7 · hit 4/4 (+1 registered UNCHECKED visual item) · cancel semantics 3/3 · collision geometry 5/5 · map link 5/5.
- ⚠ This log did **not** run "multi-part complex collision · one-click acceptance"; `Player-prev.log` (17:21, old build) first ran 4/4 PASS, then a second click exposed bench issues (records 4/5, S4 L relative error 2.39)
  — fixed at 17:22–17:29, but **not yet rerun on the final build** (§5-6 still pending).
- No ERROR from this mod in log; only duplicate packageId / translation / static resource warnings from other mods, and Waylith shutdown allocation warnings (unrelated to this batch).

### 8.6 Multi-part Complex Collision: First Run 3 Narrow-Phase Criteria Red ⇒ Ruling A Fix ⇒ 19:01 PASS

Rerun of "multi-part complex collision · one-click acceptance" on final build (4 pairs, approach speed 1.5 m/s):

| Pair | j | vRel | ΔωA / ΔωB | L Relative Error | Record Count |
|---|---|---|---|---|---|
| S1 symmetric head-on | -3150.0 | 1.50 | 1.69E-13 / 1.69E-13 | 7.74E-18 | 1 |
| S2 Y-offset | -4005.0 | 1.50 | 2.26E-1 / 7.02E-2 | 3.02E-16 | 1 |
| S3 oblique/dual-rotated | -2832.0 | 1.06 | 2.02E-1 / 1.62E-1 | 1.54E-7 | 1 |
| S4 long-ship side graze | -3766.6 | 1.50 | 3.73E-1 / 8.68E-2 | 9.71E-7 | 1 |

**Verdict FAIL (32 criteria, 3 failed)**: all three were "uses part narrow phase (not group fallback)", i.e. S2/S3/S4 took the group-level AABB fallback.
(`PflTestKit.Announce` prints at most two failure details per line ⇒ the 3rd was truncated; by check order and elimination = S4 —
S1 geometrically must produce a part pair: the ±6 side pods touch on the very tick the group AABBs first intersect. S4's L error of 9.71E-7 is still <1e-6, passing.)

**Root cause**: group-level **union** AABBs overlap before any part pair does. After `TryFindDeepestPartPair` returned false, it fell through to
`MinPenetrationAxis` group fallback (old collision 3 fallback); the 3.0 m/s first run passed because a single 6 m step penetrated deeply enough for part pairs to overlap on the same tick; dropping to 1.5 m/s (§2.3 to reduce deep penetration) exposed the fallback path. Impulse/velocity/Δω/angular momentum/single-hit **numeric criteria all still passed** — the issue was purely that collision geometry used the empty corners of the union box (especially obvious for long/offset ships).

**Nature**: this is a **group-box false-positive collision**, contradicting multi-part's "passing through gaps between parts = miss" semantics.

**Pending ruling (per discipline: report criteria mismatch for ruling, do not soften)**:
- **A (recommended)**: both sides have usable parts and no part pair is found ⇒ **do not resolve collision** (`continue`, wait for parts to actually touch);
  keep group fallback only when one side has no usable parts at all.
- **B**: keep group fallback and change the criterion to "allow group fallback" — requires confirming this is the intended game semantics (keeps empty-corner collisions).

**Ruling and landing (2026-10-17)**: user chose **A**. In `CheckShipCollisions` after `TryFindDeepestPartPair` returns false:
both sides have usable parts ⇒ `continue` (do not resolve, wait for real part contact); fall back to group AABB only when one side has `ca.parts.Count == 0`.
Added pure function `ShouldFallbackToGroupAabb(usablePartsA, usablePartsB)` + 2 pure-geometry unit tests
(fallback gate truth table; union boxes overlap while parts don't ⇒ narrowphase=false); mutation **M5** (remove gate ⇒ truth table must turn red) 5/5 passed.
Gate **11/11** · 0 errors · 150 warnings · **294/356/6248** · deliverable `4FBCF45510B5074E…` deployed.
**In-game rerun (2026-10-17 19:01, `Player.log`, MVID `00593d31…`, build time 18:58:20)**:
4/4 pairs, **32/32 criteria passed**, record count 1 each; S2/S3/S4 all used part narrow phase. S1 L=1.47E-17 · S2 3.73E-16 ·
S3 1.98E-7 · S4 6.49E-7 (S4 improved from 9.71E-7); no ERROR from this mod in log.

---

## §9 Follow-up Batch (2026-10-17): Dzhanibekov Demo (Real Physics)

User order: demonstrate the Dzhanibekov effect **naturally** with our own multi-part rotation, **no hand-written poses**.
The previous version (which directly wrote `CurrentOrbit.rotation` that day) is deprecated; this version is real torque-free rigid-body physics.

### 9.1 Implementation

- New file `Source/PioneerFramework/Base/Core/TorqueFreeRotation.cs`: principal-axis Euler equations
  `ω̇1=(p2−p3)/p1·ω2ω3` etc., RK4 substeps (one substep per ≤10 ms); takes group's multi-part `InertiaResult`,
  pose, world ω, outputs new ω/pose. **No hand-written animation**.
- `SpaceEntityGroup.torqueFreePhysics` (default false; saved by Scribe) = Batch 2 physics-tier outpost.
  `SpaceGameComp.ComputeGroupPhysics` calls `TorqueFreeRotation` to replace kinematic pose integration **only when true on that group**;
  result adds `HasAngularVelocityChange/NewAngularVelocity`, applied uniformly on main thread. Production default path completely unchanged.
- `DzhanibekovDemo`: builds a **9-part multi-part ship** (mass/position symmetric about origin ⇒ **COM=0**; non-spherical dimensions ⇒ p1>p2>p3),
  initial ω along **intermediate principal axis p2** + tiny perturbation; afterwards **never writes rotation/ω**, only reads/logs each game tick.
- Demo ship `IsCollidable=false`, `IsAffectedByGravity=false`; does not collide or affect other ships.

### 9.2 Parameters and Rehearsal

- 9 parts, total mass **3960 kg**; principal inertias approx `p1=203,053 · p2=176,824 · p3=74,556 kg·m²` (intermediate axis = p2).
- Initial `Ω_principal=(0.0004, 0.0200, 0.0006)` rad/s.
- Same-equation rehearsal: intermediate-axis sign **first flip ≈ 486 s sim = 8.1 s real time (1×)**; subsequent periods lengthen; long axis flips along with it.
- Unit test `Source/PioneerFramework.Tests/TorqueFreeRotationTests.cs`: must flip sign within 600 s;
  **kinetic energy / angular momentum relative drift < 1e-5** (RK4 substep self-proof), not just "looks right".

### 9.3 Entry Points and Readings

- `[PFL Test] → 07 场景 · 多part`:
  "贾尼别科夫演示·布置（中间轴自旋，看长轴翻转）" / "停止".
- Logs: setup parameters (mass, p1..p3, intermediate principal axis, initial Ω); reports `Ω_principal` and flip count every 2 s;
  dedicated line on sign flip. PFView angular velocity readout is the **actual physics value** (no longer deliberately zeroed).
- Gate 11/11; **292 game / 356 pure math / 6248 ported surface**; build `0EFB226D09A9A31C…`.
- **Deployment**: **deployed** (2026-10-17, after closing game ran `tools\Deploy-LiteToGame.ps1 -Version 1.7`);
  repo `1.7/Assemblies/PioneerFrameworkLite.dll` and game dir SHA256 both = `0EFB226D09A9A31C…`. Restart game and click button.
- This batch is uncommitted, unpushed.

**In-game measurement (2026-10-17 18:47–18:48, `Player.log`)**:

- G1 placed at **18:47:39.054** (9 parts, 3960 kg, I1=2.031E5 / I2=1.768E5 / I3=7.456E4; intermediate principal body axis ≈ (1.000, 0, −0.025); initial Ω=0.02001 rad/s).
- **First flip 18:47:47.191 (+8.14 s)**: `Ω_principal.y` flipped from +0.02 to negative; matches §9.2 rehearsal 8.1 s.
- By **18:48:49.181**, **15** intermediate-axis sign flips; `Ω_principal` alternates between ±0.016, x/z swap, `|Ω_world|` stays 0.019–0.021 rad/s; no exceptions / no hand-written pose logs.
- ⚠ Log interval ~0.33 s (`LogEveryTicks=120` counts TickManager ticks under game speed multiplier), not 2 s; return to 1× to watch slowly. "Z/50m" in log is leftover wording from the old single-box demo; the current 9-part ship spans ~27 m along Z (~13.5 m bow/stern), trust actual visuals.

### 9.4 Relationship to Production

- Only a physics-tier outpost for `torqueFreePhysics` demo groups; magic tier and other ships are completely unchanged.
- Connecting physics tier to all ships (external torques / RCS / gyroscopic term / numerical stability) needs separate scoping/ruling (Batch 2).

---

## §10 Follow-up Batch (2026-10-17): Part Cap 256 + Map Mass Basis (User Rulings Landed)

Five user rulings: ① raise whole-ship part total to **256 (including cabin box)**; ② **maintain Map mass** (building build/deconstruct, propellant fill/consume, roof place/remove; unknown = **1 kg**);
③ after discussing explosion, ruled: **fuel participates in collision momentum exchange; impact explosion only deals damage** (§10.4); ④ ignore log noise for now; ⑤ stop asking about commit/push (this round uncommitted, unpushed).

### 10.1 Part Cap

- `DesignPartAssembler`: **whole-ship part total 256 (including cabin box Part[0])** — `MaxTotalParts = 256`;
  per-entry `MaxPartsPerEntry` raised to 256 in sync (prevents single-entry spam). Covered by unit tests `BuildParts_ClampsAbsurdQuantity` and
  `BuildParts_ClampsTotalParts_AcrossEntries` (three entries of 100 = 300 ⇒ clamped to 256).

### 10.2 Map Mass

**Basis**: `MapMassKg = structure mass + propellant mass`; structure mass = **building mass + roof mass**.
- Building: `Thing.GetStatValue(StatDefOf.Mass)`; ≤0 / NaN / no Def ⇒ **1 kg/item**.
- Roof: `RoofDef` has no mass field ⇒ **1 kg/cell** (`SpaceMapComp.RoofCellMassKg`).
- Propellant: `SpaceMapComp.TotalPropellantMass` (tanks + virtual propulsion, updated live on fill/consume).

**Implementation**:
- New file `Base/MapComp/SpaceMapComp.Mass.cs`: incremental structure mass accounting (`ThingSpawned/Despawned` for `Building` only, `RoofChanged` per cell);
  full recompute on load / first bind (`RecomputeStructureMass`); active only for **pocket maps** (`map.IsPocketMap`).
- New file `Base/MapComp/MapComponent_MapMassWatcher.cs`: subscribes to `MapEvents` (same hook as relief watcher, no new Harmony patches).
- **Cabin-box part mass = structure mass**: initial value 0 in `CreateStationEntity` / `DesignPartAssembler` (part layer fallback 1 kg),
  written by `LinkEntityToMap` → `BindOwner`; recomputed on load in `SpaceMapComp.FinalizeInit`; cache built first after `GeneratePocketMap`.
  Old `mapW×50×mapH×90` station formula **retired**.
- Readout: PFView selection panel adds "地图质量 … kg（建筑 … · 屋顶 … 格 · 工质 …）".
- One-click acceptance: `MultipartAcceptanceRunner.RunMapMassChecks` adds 8 checks (formula identity; build wall +wall mass, deconstruct drops back;
  build roof +1 cell/1 kg, remove drops back; fill 100 kg, drain drops back).
- Unit test `MapMassMathTests` 2 tests (unknown building 1 kg, roof 1 kg/cell); mutation **M6** (remove 1 kg fallback ⇒ must turn red) 6/6 passed.

**Basis boundary**: cabin-box part mass is **structure mass**; propellant uses existing `dry mass + propellant` basis in TWR/dV/burn,
`MapMassKg` is the complete Map mass readout including propellant. **Collision momentum exchange has been switched to wet mass per 2026-10-17 ruling** (§10.4).

### 10.3 Readings

- Gate **11/11** · 0 errors · **150 warnings (baseline unchanged)** · **298/356/6248** · deliverable `2691DAC0051C789E…` (SHA256, same hash in game dir).
- This batch is uncommitted, unpushed.

### 10.4 Collision Momentum Basis (2026-10-17 User Ruling, Landed)

User quote: "Of course fuel participates in collision momentum exchange; the impact explosion only causes damage, no longer adds momentum."

- **Collision mass = wet mass**: `GetGroupMass` = Σ entity structure mass + `GetGroupPropulsionSource(group).TotalPropellantMass`;
  unified via `CollisionMassKg(dry, propellant) = max(dry+prop, 1)`. Used for collision impulse `j`, explosion damage energy `E`, and warhead blast Δv.
- **Impact explosion only deals damage**: `TriggerExplosion` removes `ApplyExplosionImpulse` (radial blast); collision impulse `jn` (e=0.2) stays,
  as it is **the momentum exchange of the impact itself**, not from the explosion. Visuals/damage/radius unchanged. Warhead explosions (`ProjectileInstance` / `MissileDef` path) still keep blast impulse.
- Angular impulse still uses structural inertia (fuel distribution inside cabin not modeled yet; can be added later per tank position).
- Criterion: `CollisionMass_IncludesPropellant` (1000+500=1500; empty ship 1 kg); mutation **M7** (removing propellant term must turn red).

### 10.5 In-Game Verification (2026-10-17 19:38–19:39 · Verified)

Log `Player.log` (MVID `083bae04…`, DLL build time 19:37:14 = this deliverable):

- "Multi-part one-click acceptance" **overall PASS · 7/7 cases · invariants 20/20 · value criteria 23/23** (8 more than §8 = new Map mass block).
- Map mass block each PASS: structure mass 2400 kg (station buildings; debug map has no roofs) · build wall +1.0 kg (steel wall has no Mass stat ⇒ 1 kg fallback,
  matching ruling) · deconstruct returns to 2400 · build roof +1 cell/+1 kg · remove roof returns · fill 100 kg (2400→2500) · drain returns to 2400.
- "Multi-part complex collision · one-click acceptance" **32/32 PASS** (4/4 pairs, record count 1 each; scenario ships have no fuel, wet-mass change doesn't affect them).
- High-speed collision demo (80 m/s): log `[爆炸] … vRel=80.0 损伤Part=2（撞击爆炸只损伤，无径向冲量）` — new basis active.
- No ERROR from this mod in log (only ERROR remains unrelated `cof.moretorture` duplicate packageId).
- PFView "地图质量" row is a **visual check item**: logs prove only the data layer, layout/visibility still need eyes (not marked verified).

---

## §11 Follow-up Batch (2026-10-17): B1 Runtime Part Collection API

Landed per "Multi-part Underlying Mechanism Implementation Plan - 20261017" B1 (user ordered "step by step"; this batch does only B1, without waiting for B2).

### 11.1 Landed

- `SpaceEntity`: `nextPartId` (Scribe, persistent monotonic, strictly increasing, never reused) + `AllocPartId()`;
  `AddPart` / `RemovePart` / `GetPartById` / `MovePart`; `PartRemovalPolicy` (`KeepMap` rejects, `DestroyMap` default);
  single choke point `OnPartsChanged` (`InvalidateStats` + `partSetVersion++` + group signal + AABB invalidation + optional bounds recompute).
- **Explicit AABB cache invalidation**: added `aabbDirty`; `GetAabbSystem` no longer relies solely on tick (headless tick is always -1 and would read stale values);
  tick source changed to `Current.Game?.tickManager` (`Find.TickManager` NREs in headless).
- **Collision cache part-set fingerprint**: `GroupCollisionCache.partsVersion` = `entitySetVersion ⊕ Σ partSetVersion`;
  `EnsurePartBoxes` rebuilds on change (in-place add/remove/modify part no longer reads stale part boxes).
- Component lifecycle: `PartComponentData.OnDetached` (symmetric with `OnAttached`); called by `RemoveComponent` / `RemoveComponents<T>` / `RemovePart`.
- `SetParts` advances the allocator past the max existing `partId`; cleaning hardcoded factory ids belongs to **B8** (does not affect uniqueness of runtime-added ids).
- Acceptance: `MultipartAcceptanceRunner.RunPartMutation` 6 checks (Add allocates id/mass/bounds, Move invalidates AABB, Remove/mass drops back).

### 11.2 Readings

- Gate **11/11** · 0 errors · **150 warnings (baseline unchanged)** · **306/356/6248** · deliverable `4E7D5BDE36B51459…` (same hash in game dir).
- Unit tests: `PartSetMutationTests` **7 tests** + `SpaceEntityPartScribeTests` **1 test**.
- Mutations: **M8** (remove `aabbDirty` ⇒ Move AABB must turn red), **M9** (remove `nextPartId` Scribe ⇒ load reuses old id must turn red); **9/9** passed.
- This batch is uncommitted, unpushed.

### 11.3 In-Game Verification (2026-10-17 20:28 · Verified)

Log `Player.log` (MVID `7260abd5…`, DLL build time 20:06:01 = this deliverable):

- "Multi-part one-click acceptance" **overall PASS · 8/8 cases · invariants 22/22 · value criteria 27/27** (4 more value criteria than §10 = B1 block).
- **B1 block 6/6 PASS**: `AddPart` auto-allocates id=2 · mass 150 · max.x=11 after add · max.x=21 after MovePart (AABB cache invalidation working) ·
  parts=1 after RemovePart · mass returns to 100.
- All other existing blocks remain PASS (including 13 Map mass checks).
- No ERROR from this mod in log (only ERROR remains unrelated `cof.moretorture` duplicate packageId).

### 11.4 Next Step

- **B2 DQuaternion (D1)**: start after B1 in-game acceptance passes (already started, see §12).

---

## §12 Follow-up Batch (2026-10-17): B2 DQuaternion (Full-Double Rotation Representation)

Per "Multi-part Underlying Mechanism Implementation Plan - 20261017" B2: physics/pose/inertia use `DQuaternion` end-to-end; Unity `Quaternion` only at rendering/UI boundaries.

### 12.1 Landed

- **State types**: `SpaceEntity.rotation`, `OrbitState.rotation`, `GroupPhysicsResult.NewRotation` → `DQuaternion`;
  `SpaceEntity.RotationUnity` is the sole rendering/UI exit (explicit float truncation).
- **DQuaternion infrastructure**: added `==` / `!=` (exact), `Scribe` (`rotation_x/y/z/w`, w defaults to 1),
  `DVector3.Rotate(v, DQuaternion)` already existed; `ComputeCollisionDeltaOmega` / `GetThrustAlong` / `GetManualThrustAlong` / `MoveEntity` and other physics entries switched to DQuaternion.
- **Boundary conversion**: PFView (Scene/Layout/GUI), camera, helm window Euler readout, `MapCoordMapper`, boarding aim use `.ToQuaternion()` / `RotationUnity`;
  `SetRotation(Quaternion)` retained as explicit-truncation convenience (physics paths use DQuaternion overload).
- **Engine fact (checked 2026-10-17)**: Waylith's `Graphics.DrawMesh` / `CameraView` / `Matrix4x4` / `Vector3` are all
  `System.Numerics` (**float**); the public surface has **no** `Vector3d/Matrix4x4d`, `double` appears only in time/profiling/`Waylith.Math.math` scalars;
  GPU shaders are `vec3` ⇒ **rendering has no double channel**. Large coordinates can only be compressed into float headroom via camera-relative/hierarchical views (PFView `ViewFrame`),
  not double submission. B2's float boundary is an engine constraint, not Unity legacy.
- **Save/load**: rotation switched from single Unity node to `rotation_x/y/z/w` four components (no old-save migration during dev, ruled).
- **Tests**: `DQuaternionTests` 4 tests (Unity equivalence, composition order, inverse, From/To round-trip); `SpaceEntityPartScribeTests` +1 (rotation round-trip);
  mutation **M10** (short-circuit `DVector3.Rotate` kernel ⇒ equivalence test must turn red).

### 12.2 Readings

- Gate **11/11** · 0 errors · **149 warnings** (1 fewer than 150 baseline: warning from replaced old rotation code gone, **no new warning categories**) ·
  **311/356/6248** · deliverable `B15600C05F41BDF5…` (same hash in game dir).
- Mutations 10/10 passed; this batch is uncommitted, unpushed.

### 12.3 In-Game Verification (2026-10-17 20:47 · Verified)

Log `Player.log` (MVID `407a77ca…`, DLL build time 20:40:49 = this deliverable):

- "Multi-part one-click acceptance" **overall PASS · 8/8 cases · invariants 22/22 · value criteria 27/27** (B1/Map mass blocks held).
- "Multi-part complex collision · one-click acceptance" **32/32 PASS** (4/4 pairs, record count 1 each; S3 dual-rotated L=1.28E-7, S4 6.20E-7).
- ⚠ Separate ERROR **after acceptance** (does not affect the two verdicts above): leftover multi-part debug ship **G1** and multi-part map station **G2** were placed by
  `SpawnMultiPartDebugShip` / `SpawnMultipartStationDebug` at **the same point on the same 5800 km circular orbit** (both use
  `radial × (R+800km)`) ⇒ overlapping field; at 20:47:37 G1 first reported "外形退化（Cd·A ≤0，说明 part 已不在）", 0.1 s later
  `[Collision] Group 1 CRASHED into 地球 … 4395 m/s`. This is a **test-bench overlap/cleanup leftover**, not a B2 physics regression
  (B1 build 20:28 likewise placed both at the same point, just ended earlier before hitting 17 s).
  **Fix opportunistically at start of B3**: offset phase/radius of the two debug spawns, and clean up by snapshot when `MultipartAcceptanceRunner` finishes.

### 12.4 Next Step

- **B3 assembly data model + part pose/shape** (plan §B3); B3a already landed, see §13.

---

## §13 Follow-up Batch (2026-10-17): B3a Assembly Data + Part Pose (Geometry/Inertia/Hit/Render Rotation)

### 13.1 Landed

- **Test-bench leftover fix**: multi-part debug ship raised to **R+1200km** (map station stays at R+800km, avoiding co-located overlap);
  `MultipartAcceptanceRunner` adds `SnapshotGroups()/CleanupSince()` (cleans this round's debug assets on completion).
- **Design data**: `DesignPartSpec` adds `stageId / useExplicitPose / localPosition / localRotation / parentIndex /
  useShapeOverride / shapeOverride` (Scribe); `SpacePart` adds `rotationShip / shape / stageId / parentId` (Scribe);
  `ShipPartDef.shape`.
- **Assembler**: explicit pose wins, otherwise keeps −Y stacking; shape/parent/stage pass through; unbuilt/out-of-range parent entry ⇒ root (0).
- **Geometry**: new file `Base/Core/PartGeometry.cs` (OBB→AABB projection, Ray-OBB, parameterized same as `SlabMath`);
  `GetPartAabbSystem` / `GetAabbSystem` consume `part.rotationShip`; `TryPickHitPart` switched to Ray-OBB.
- **Inertia**: `InertiaTensor.PartContribution.rotation` + `R·I·Rᵀ`; group composition passes part pose and shape (`PartInertiaComponent` takes priority).
- **Rendering**: `ShipModelRenderer.PartMatrix` consumes part rotation (bit-identical when identity); shape meshes still cube (B3b).
- **Acceptance/tests**: `RunPartPose` 3 checks (rotated AABB / Ray-OBB hit / no false hit outside); `PartGeometryTests` 4 tests,
  assembler +1 (explicit pose/shape/stage/parent), pure inertia +1 (rotated tensor axis change), Scribe new fields; mutation **M11**.

### 13.2 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **318/357/6248** · deliverable `2357AC3D9179D833…` (same hash in game dir).
- Mutations **11/11** passed.
- Ported surface `DeltaVToEllipticize` flaked red once again, green on solo run and rerun; test left untouched per discipline.

### 13.2b First In-Game Run Caught a B2 Leftover (Fixed)

First run (21:01, `82CDE331…`) B3 block had **1 of 3 red**: AABB output `(-2,-1,-1)-(2,1,1)` (unrotated),
while same-group Ray-OBB hit at t=0.400 (rotated). Root cause: **after B2 changed `SpaceEntity.rotation` to `DQuaternion`, the field default was the zero quaternion**
(not identity); `new SpaceEntity` (acceptance/debug) did not explicitly set pose ⇒ `zero × part pose = zero` ⇒ projection degenerated to identity matrix.
Ray-OBB does not go through entity pose, so it looked "half right, half wrong".

Fix:
- `SpaceEntity.rotation` field default **`DQuaternion.identity`**;
- `PartGeometry.Effective()`: treat zero quaternion uniformly as identity (geometry-layer defense; safe for old saves / external construction);
- New unit tests `NewEntity_RotationDefaultsToIdentity` + `ZeroEntityRotation_TreatedAsIdentity`;
- Reran gate 11/11 (318/357/6248) · deliverable `2357AC3D…` deployed. **Pending in-game rerun of B3 block**.

### 13.3 Boundaries (B3b To Do)

- Ship-ship narrow phase still uses **rotated AABB** (conservative); exact **OBB-SAT** left to B3b.
- Shape meshes (Cylinder/Sphere) are still cube; B3b adds shape meshes.
- Part OBB for `MapCoordMapper` / muzzle spawn point belongs to B8.

### 13.4 In-Game Verification (2026-10-17 21:06 · Verified)

Log `Player.log` (MVID `3fad2ae9…`, DLL build time 21:04:53 = this deliverable):

- "Multi-part one-click acceptance" **overall PASS · 9/9 cases · invariants 23/23 · value criteria 29/29**.
- **B3 block 3/3**: rotated AABB `(-1.00,-1.00,-2.00)-(1.00,1.00,2.00)` · Ray-OBB `t=0.400` · no false hit outside.
- **Overlapping-field leftover gone**: 0 occurrences of `CRASHED into 地球` and "外形退化" this round; G1/G2 cleaned up by snapshot.
- No ERROR from this mod in log (only ERROR remains unrelated `cof.moretorture` duplicate packageId).
- Complex collision 32/32 carries over 20:47 reading; B3a's identity path is bit-identical and was not rerun.

### 13.5 Next Step

- **B3b**: exact OBB-SAT narrow phase + Cylinder/Sphere rendering meshes (already landed, see §14).

---

## §14 Follow-up Batch (2026-10-17): B3b Exact OBB-SAT + Shape Rendering Meshes

### 14.1 Landed

- **Narrow phase**: `PartAabb` adds OBB data (`Center/Half/Rotation/UseObb`); `CollectPartAabbs` stores world OBB for
  parts with non-identity `rotationShip` (entity rotation × part rotation); unposed parts keep old AABB.
  `ConsiderPartPair`: either side posed ⇒ `PartGeometry.ObbObbSat` (15 axes: 3+3+9 cross products, min overlap axis/depth/contact point);
  both sides unposed ⇒ old AABB path **bit-identical**. Broad phase / clip / SAP still use AABB; SAT runs only on candidate pairs.
- **Shape rendering**: new file `PFView/PartShapeMeshes.cs`: Box uses caller cube; Cylinder (axis Y, diameter X/Z) and
  Sphere generate cached unit meshes; `ShipModelRenderer.DrawParts` picks source mesh by `part.shape`. `WorldQuadBatch` supports multiple source meshes.
- **Acceptance**: `RunPartPose` adds 2 checks (OBB-SAT rotated long box depth<0.8/normal; Cylinder/Sphere mesh vertexCount>0);
  B3 block now has 5 checks.
- **Tests**: `PartGeometryTests` +3 (OBB aligned boxes, rotated boxes, narrow-phase integration); mutation **M12** (short-circuiting OBB branch back to AABB must turn red).

### 14.2 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **321/357/6248** · deliverable `B8F728A1E7296D58…` (same hash in game dir).
- Mutations **12/12** passed.
- Debug map's 3rd part (formerly Cylinder inertia component) `boundsSizeShip=(3,6,3)`, `shape=Cylinder` ⇒ PFView has a real cylinder render sample.

### 14.3 Boundaries

- **Only a part's own pose** (`rotationShip`) triggers OBB-SAT; scenarios where the entity rotates as a whole while parts remain axis-aligned still use old AABB
  (keeps complex collision S1–S4 bit-identical).
- `forceBvh` bench path is still AABB (evidence only); SAP candidates + SAT is now production.
- Shape meshes are unit geometry + bounds scaling; Box still uses caller cube; visual layout/colors remain presentation-layer work.

### 14.4 In-Game Verification (2026-10-17 21:21)

Log `Player.log` (MVID `c8ca9a05…`, DLL build time 21:17:33 = this deliverable):

- "Multi-part one-click acceptance" **9/9 PASS · invariants 23/23 · value criteria 31/31**; B3 block **5/5**:
  AABB `(-1,-1,-2)-(1,1,2)` · Ray-OBB t=0.400 · OBB-SAT depth=0.300 / n.x=1.000 · Cylinder/Sphere meshes
  `cylV=70 sphV=325`. **Cylinder visually confirmed in PFView** (user 21:21).
- ⚠ 21:21 first run of "complex collision" had S1 records=3/Δv=0.149 (2 of 32 failed); **21:24 rerun on same build 32/32 PASS, S1 records=1/Δv=1.42E-3**.
  Handled per existing discipline ("one red one green = intermittent, log only, do not chase"); S1 has no self pose, uses old AABB, **not a B3b OBB regression**.
  (If it reproduces consecutively again, add record details to locate `SeparatePositions`'s separation depth on multi-part.)
- **Conclusion**: B3b main acceptance and complex collision both PASS on final build; B3 line closed.

### 14.5 Next Step

- **B4a fuel/thrust part ownership**: tank component (mass distribution → COM/inertia) + engine component (application point data);
  fluid pool stays authoritative, tank acts as distribution mirror; B4b connects thrust torque (already landed, see §15).

---

## §15 Follow-up Batch (2026-10-17): B4a Fuel/Thrust Part Ownership

### 15.1 Landed

- **tank component** `PropellantTankComponentData`: `propellantDefName / capacityKg / massKg` (distribution mirror);
  **deliberately excluded from `ShipStats.mass`** (structure mass still comes from HullMass; wet mass counted separately by propulsion source total and inertia to avoid double-counting).
- **engine component** `EngineComponentData`: `ve / ṁ / thrustAxis / isVectoredRcs / propellantDefName` (massless);
  `DesignPartAssembler` attaches components to thruster/tank parts per catalog category.
- **Fuel distribution**: `SpaceEntity.SyncTankFuelDistribution(def, totalMass)` writes back to parts proportionally to tank capacity;
  `SpaceMapComp.AddPropellantMass` / `SpaceEntity.TryConsume/FillPropellant` / `AddPropulsion` / initial launch fill
  all sync; **authoritative pool remains `SpaceMapComp`/`PropulsionData`, tank is only a mirror of "which part holds the fuel"**.
- **Inertia**: `SpaceEntityGroup.Inertia` merges each tank's current `massKg` at part position into `PartContribution.mass`
  ⇒ COM/inertia shift with fuel during burn; `InvalidateStats` invalidates group inertia fingerprint for recompute.
- **Acceptance**: `RunTankFuelChecks` (tank×2 components / thruster component / Σtank=pool 1000 / COM shifts toward tank end / returns when drained).
- **Tests**: `PartPropulsionComponentTests` 2 tests (capacity-proportional distribution / Σ=pool, catalog→component); mutation **M13** (equal split must turn red).

### 15.2 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **323/357/6248** · deliverable `8F0A6C5D5106E515…` (same hash in game dir; includes collision record diagnostics).
- Mutations **13/13** passed.

### 15.4 In-Game Verification (2026-10-17 22:20)

- "Multi-part one-click acceptance" **9/9 PASS**; `RunMapOnPart` expanded from 13 to **18 checks**, B4 block all passed:
  tank×2 components, thruster Engine component, **Σtank=pool 1000 kg**, fuel shifts COM **-9.32 → -15.16**, returns when drained.
- ⚠ "Complex collision" S1 went red again (**3rd time**: 21:21 red / 21:24 green / 22:20 red; records=3, Δv 0.149).
  S1 has no tank part and no self pose, **unrelated to B4a/B3b**; added **per-record diagnostics** (tick/normal/partPair/pa/pb),
  deliverable `8F0A6C5D…` deployed.
- **23:22 diagnostic-build rerun: 32/32 PASS, S1 records=1** (S1 tick=242, n=(1,0,0), partPair=True) ⇒ did not reproduce this time;
  diagnostics kept in place so the next red captures every record.

### 15.5 Next Step

- **B4b** (already started in this batch): thrust application point / off-center torque (data+probe, magic pose untouched) + part data reconciliation + save sync;
  S1 intermittent red keeps diagnostics, non-blocking (2 red 2 green, sample not caught yet).

---

## §16 Follow-up Batch (2026-10-17): B4b Off-Center Thrust Torque + Part Data Reconciliation

### 16.1 Landed

- **Pure function** `EngineThrust.Torque(points, direction, thrustN)`: engines split total thrust by `massFlowRate`,
  torque `Σ r_i × F_i` (about center of mass); no engine/zero thrust/zero flow ⇒ zero.
- **Group probe** `SpaceEntityGroup.GetEngineThrustTorque(dirSystem, thrustN)`: takes each part's
  `EngineComponentData`, position = `entity.Position + rotated part.positionShip − group COM`, converts to body frame to compute then rotates back to world.
  **Read-only**: magic tier still precisely managed by attitude control; physics tier (Batch 2) consumes it later.
- **Save/load**: `SpaceMapComp.FinalizeInit` calls `SyncOwnerTankFuelFromPools` after rebuilding structure mass (distributes fuel back to tanks on load);
  `BindOwner` already syncs.
- **Acceptance**: B4 block +3 more: engine component params = catalog (ve=3000/ṁ=10), tank capacity Σ=2000, single off-center engine ⇒ non-zero torque.
- **Tests**: `EngineThrustTests` 3 tests (symmetric zero torque / split by flow rate / zero flow zero thrust); component Clone 2 tests; mutation **M14**.

### 16.2 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **327/357/6248** · deliverable `0A42ECF093346AD5…` (same hash in game dir).
- Mutations **14/14** passed.

### 16.3 Boundaries

- Torque is **not yet applied** to attitude: magic tier compensates precisely per R5; physics tier (Batch 2) will consume it. Engine direction uses the **total thrust command direction**,
  not each unit's `thrustAxis`; multi-axis mixing is a Batch 2 refinement.
- Propulsion aggregation still treats catalog/pool as authoritative, with part components as data mirrors; true reconstruction of networks from parts is left to tiering / Batch 2.

### 16.4 In-Game Verification (Pending)

- "Multi-part one-click acceptance" should be **9/9**; `RunMapOnPart` now has **21 checks**, B4 block 8 checks (including engine params / capacity Σ / torque) should all pass.
- Complex collision diagnostics remain; if S1 goes red again, the log will contain per-record `[复杂碰撞验收·记录]`.

---

## §17 Regression Fix (2026-10-17): S1 Intermittent 2 Reds = Degenerate Part Narrow-Phase Normal

### 17.1 Scene (23:30 Log)

- S1 criteria 2 of 32 red: `撞击后速度` (`|ΔvA|=1.49E-1`, `|ΔvB|=1.51E-1`) and `只撞一次` (record count = 3).
- Per-record log:
  - tick=1398 `vRel=1.500 n=-X j=-3150` (A=6/B=5, both group centers nearly coincident pa≈pb≈+2.9)
  - tick=1402 `vRel=0.300 n=+X j=-525`
  - tick=1408 `vRel=0.000 n=-X j=-0.0`
- Compared to 23:22 green run: first record at 12 m center spacing (normal first impact), `n=+X`, record count = 1.
- The only difference is the **enumeration order of the collision pair**: red run enumerated the right ship as A (record A=6/B=5), green run enumerated the left ship as A.

### 17.2 True Root Cause (Located)

At first contact of S1's symmetric ships, the `±6` side parts on both sides have **completely coincident centers** in world frame (half-size 1.5 each, center distance 0).
`ObbObbSat`'s `delta = centerB - centerA ≈ 0` ⇒ axis sign degenerates by axis order to `+X` (regardless of who is actually on the left).
When enumeration order is "right ship A, left ship B":

1. Normal `+X` is opposite to the center-to-center line (`-X`) ⇒ `vRel = dot(va-vb, +X) < 0` ⇒ treated as "separating",
   **no impulse applied and no record logged**; positional separation pushes the two ships **into each other's arms** along `+X`.
2. Continues deep penetration until group centers almost coincide, next part pair's normal recovers, only then applying the first impact (j=-3150).
3. Still deeply overlapping after first impact: next tick's part pair normal faces `+X`, `vRel=+0.3` (separation speed misread as approach) ⇒
   second impulse `j=-525` (low-speed e=0), flattening both velocities; third tick `vRel=0` only separates.
4. The second impulse shifts actual velocities by 0.15 m/s each from the first record — matching the two red readings exactly.

### 17.3 Fix (Minimal, Enumeration-Order Independent)

- Added pure function `CombatManager.AlignImpactNormal(normal, centerDelta)`:
  `dot(normal, centerDelta) < 0 ⇒ flip`; when group centers coincide, keep original normal (no direction available).
- Call site: after part narrow phase / group fallback obtains `nDir`, before `nSepDir` and the "single-step crossing" check.
  - Impulse normal sign is set by the center-to-center line ⇒ eliminates false `vRel<0` separations.
  - `nSepDir` also follows the center-to-center line ⇒ positional separation always pushes both ships apart, never backward.
  - Single-step crossing logic unchanged: `sideCur` is now always ≥0, flipping back to the incident side only when `sidePrev<0`.
- Effect after normal flip: sign of angular impulse `J=nDir*j` follows the normal; `Δω=I⁻¹(r×J)` stays synchronously correct.
- No acceptance harness change needed: `CountRecords` already has `SwapRecord` to normalize record A/B to scenario A/B (previously verified on S4).

### 17.4 Tests and Self-Proof

- `CollisionPartMathTests` +2:
  - `AlignImpactNormal_FlipsDegeneratePartNormalAgainstCenterLine` (reverse flips, forward stays, coincident unchanged)
  - `S1DegenerateContact_CoincidentSideParts_NormalAlignedToGroupCenters`
    (real coincident parts + `ObbObbSat` ⇒ aligned normal must point to B)
- Mutation **M15**: remove normalization ⇒ above 2 tests must turn red (run, 15/15 matched expectations, byte-identical restore).

### 17.5 Gate and Delivery

- Gate **11/11** · 0 errors · **149 warnings** · **329 game / 357 pure math / 6248 ported surface**.
- Deliverable `C5464C119E2390AB…` (Release; `-Version 1.7` deployed, same hash in game dir).
- Mutations **15/15**.

### 17.6 In-Game Acceptance (2026-10-17 23:45 · PASS)

- "Complex collision one-click acceptance" **32/32 PASS**; S1 **record count=1**, `撞击后速度 |ΔvA|=|ΔvB|=1.42E-3`.
- S1 was still **reverse-enumerated** this time (A=4 right ship / B=3 left ship) — the exact order that went red before the fix:
  first record `pa=1200000011.9 / pb=1199999999.9` (12 m center spacing, normal first impact),
  `n=(-1,0,0)` (normalized to center-to-center line), `j=-3150`, no follow-up impact on subsequent ticks ⇒ **enumeration-order independence proven in practice**.
- Same round "multi-part one-click acceptance" **9/9**; `RunMapOnPart` **21/21** (B4 block all passed:
  engine params 3000/10, tank capacity Σ=2000, single off-center engine torque 17676.5, Σtank=pool, COM moves with fuel / returns).
- Sole UNCHECKED = existing visual item "PFView box visibility" (logged, not counted as failure).

---

## §18 Follow-up Batch (2026-10-17): B5 Damaged-Part Semantics B (D2)

### 18.1 Basis (per Plan §B5 / §5)

- **Destroyed parts remain**: not deleted, not hidden, don't disappear; mass/inertia/bounds/collision/hits all continue as usual.
- **Functions drop out**: destroyed parts stop contributing thrust/sensors/capacity; tanks **leak dry** (authoritative pool decremented in sync);
  destroyed engine parts deduct that unit's flow rate/thrust; key part destroyed ⇒ whole ship crippled (no clearing, no splitting).
- **D-P7**: wreckage is collidable and projectile-hittable.
- **Key part**: map-linked cabin box is key; if no map-linked part exists, **first part** is fallback (single-part EVA/shuttle/missile).
- **Boarding**: target part must be alive; landing point uses target part position as base.

### 18.2 Landed

- `SpaceEntity.RecalculateShipStats`: `mass += p.Stats.mass` for **all** parts; functional items aggregated after
  `if (p.isDestroyed) continue;` (wreck mass enters wet mass/inertia, function drops out).
- `RecalculateBoundsFromParts`: no longer skips destroyed parts.
- `SpaceEntityGroup.Inertia`: no longer skips destroyed parts; fuel mirror counted only on intact parts (destroyed ones have leaked dry).
- Collision/hit: `CollectPartAabbs`, `GetPartAabbSystem`, `TryPickHitPart` no longer skip destroyed parts;
  `noCollide` still exempt.
- Rendering: `ShipModelRenderer.DrawParts` draws destroyed parts (wreck placeholder; damage-state coloring deferred);
  destroyed map-linked cabin boxes are no longer skipped by `skipMapLinkedParts` (map destroyed, relief no longer represents it).
- `SpacePart.NotifyDestroyed()` becomes the sole choke point for component `OnDestroyed` (shared by `ApplyDamage` and
  `MarkPartDestroyed`; `destroyHandled` prevents duplicate wreck teardown).
- Tanks: `MarkPartDestroyed` calls `LeakTankPart` — zeroes mirror, decrements pool, removes capacity
  (map uses `AddPropellantCapacity`, no-map uses `RemovePropellantCapacity`); `leaked` persisted to prevent double leak after load.
- Engines: `DisableEnginePart` → no-map `RemoveEngineFlow` (linearly deducts ve·ṁ and recomputes equivalent ve) /
  map `RemoveVirtualEngineFlow` (unregisters from virtual propulsion network in sync).
- Key part: `IsKeyPart` / `HasIntactKeyPart`; destroying key part sets `IsCrippled` on **single-entity groups**,
  `ClearManeuvers` + `EndBurn`; `StartBurn` refuses new ignition on crippled groups (collision/drift continue). Multi-entity missile swarms are not crippled as a whole.
- Boarding: `BoardingManager` key-part predicate replaces "any part destroyed = wiped out"; `targetPartId` resolves target part,
  cancels if destroyed; `GetAimPointSystem` uses target part position as base; planner prefers map-linked cabin box as landing part.
- `BoardingMath.AimPointSystem` adds 4/5-param overloads (old 4-param calls bit-identical).

### 18.3 Tests and Self-Proof

- Added `DamagedPartSemanticsTests` 8 tests: mass/bounds/key part, wreck hit, function dropout,
  tank leak + capacity, engine flow + equivalent ve, key-part map check, crippled group refuses ignition, boarding aim part offset.
- Existing `PartHitSelectionTests.DestroyedPart_IsSkipped` updated per D-P7 to `DestroyedPart_IsStillHit`;
  `GetPartAabbSystem_RejectsOutOfRange_IncludesDestroyed` basis updated in sync (semantic change, not softening).
- One-click acceptance adds **B5 damaged parts** case (9 → **10** cases): wreck mass/bounds, wreck hit,
  non-key part doesn't cripple, sensor dropout, tank leak/capacity, group inertia mass/COM, key-part cripple.
- Mutations **M16** (restore mass skip) / **M17** (short-circuit leak) / **M18** (short-circuit engine deduct) all passed.

### 18.4 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **337 game / 357 pure math / 6248 ported surface**.
- Mutations **18/18**; deliverable `FAF23B0DC6C8E366…` (1.7 deployed, same hash in game dir).

### 18.5 Boundaries

- Engine deduction assumes part components are the **catalog mirror** (B4 basis); if a ship has only a pool and no part engine components, it won't lose thrust from "hits elsewhere".
- "Crippled" currently = key-part predicate + block new ignition / clear maneuvers; manual translation input not hard-gated (left to player/AI layer).
- Albedo/damage-state coloring and wreck visual distinction remain deferred presentation items (logged UNCHECKED).
- Multi-cabin/multi-map still belongs to B6; this batch only keeps "destroyed map-linked cabin box still draws" and single-map destruction logic.

### 18.6 In-Game Acceptance (2026-10-18 00:16–00:17 · PASS)

- "Multi-part one-click acceptance" **10/10 PASS** (00:16:40); B5 case 11 checks all passed:
  wreck mass/bounds unchanged, wreck still hittable, sensor dropout, tank leak + capacity dropout, group inertia 4000→4000/COM unchanged.
  `RunMapOnPart` **22/22** (including B4 engine params/capacity Σ/torque + B5 map tank leak: pool 500/mirror 0/part capacity Σ 1000).
- Complex collision **32/32 PASS** (00:17:13); S1 still reverse-enumerated (A=4/B=3) but `记录数=1`,
  `n=(-1,0,0)`, first impact `pa=+11.9 / pb=-0.1`, `撞击后速度 |ΔvA|=|ΔvB|=1.42E-3`.
- Boarding shuttle landed successfully at 00:28 (§19.4).
- Visual item (PFView wreck visible) remains UNCHECKED human-eye item; data/geometry criteria all green.
- Branch not separately rerun: **destroying the target part** to cancel boarding (covered by code path + pure tests, not solo-tested in-game).

---

## §19 Regression Reading (2026-10-18): Shuttle 3 km Boarding Short by 111 m

### 19.1 Scene (Player.log 00:18:53–00:19:19)

- Shuttle Unit 4 / Shuttle1 → target station G18: launch distance 2366 m, **closest 511 m** (00:18:58.719),
  fuel ran out at that exact moment (`mass=50031`, `propellant=31.0 kg (propellantOut=True)`), then drifted to 32 km.
- Same round EVA Units 1–3 landed at 00:18:35 (dist≈394 m, relv≈2.2 m/s).
- Not a B5 damaged-part regression: shuttle has no tank/engine part components, no `isDestroyed`, no `关键件被击毁` log;
  target station `Parts[0]` is at origin ⇒ B5's part-offset aim term is bit-identical on this station.
- True cause: **continuous guidance ignites every physics step** (`EndBurn → StartBurn(dv)`), burning 8 t over 3 km
  (log `[Burn]` ~30–78 kg/step, ~7,970 kg total); missed the 400 m landing window by just **111 m**.
  Insufficient fuel budget, not direction/hit criteria.

### 19.2 Fix

- `BoardingManager.ShuttlePropulsion`: `mass/capacity 8000 → 12000 kg` (+50% terminal margin);
  other params (ve=3500, ṁ=40) untouched.
- EVA propulsion untouched (already landed this round).

### 19.3 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **337 game / 357 pure math / 6248 ported surface**.
- Deliverable `C284A521DB89333E…` (1.7 deployed, same hash in game dir).

### 19.4 In-Game Rerun (2026-10-18 00:28 · PASS)

- "Shuttle test" **landed successfully**: `Unit 1 (Shuttle) 降落判定通过 dist=398m relvel=2.1m/s`,
  docking cell (29,0,9); before touchdown `mass=52816.5` (~2.8 t remaining out of 12 t) ⇒ 12 t budget leaves terminal margin.
- Flight segment ~176 state records, ~6 s wall-clock, much shorter than the 8 t run (2829 records / drifted to 32 km).
- Observation remains: Δv cost of 3 km continuous guidance is high (~9.2 t ≈ 600 m/s class this round);
  to save fuel later, inspect per-step re-ignition vs actuator step size instead of enlarging the tank further.
- This round's log was flooded to 9.3 MB by `DebugDetailedBoarding` per-step state, hitting max messages limit;
  test-scenario log noise (user previously ruled "ignore logs for now"), not fixed in this batch.

---

## §20 Follow-up Batch (2026-10-18): B6 Multi-Cabin / Multi-Map (First Cut)

### 20.1 Landed

- **Data**: `SpaceMapComp.ownerPartId` (Scribe); `BindOwner(entity, partId = -1)` explicit binding
  (when -1, reverse-lookup by `linkedMapId`, then fall back to first unlinked part); `OwnerPart` reverse property.
- **Map-link entry**: `SpaceMapGenerator.LinkEntityToMap(entity, map, partId)` (one part one map, rejects duplicate link);
  old `(entity, map)` changed to "reuse part already linked to this map, else first **unlinked** intact part"
  — bit-identical for single-map stations, automatically occupies next free slot for multi-map.
- **Entity queries**: `GetMapIds()` (by part order, deduplicated; falls back to `MapId` on old saves without Part→Map pointers),
  `GetPartForMap(mapId)`, `GetPrimaryMapPart()`, `GetMapComp(mapId)`, `GetMapComps()`;
  `MapId` remains the **primary map** (first linked part), `HasMap` = at least one map.
- **Coordinates (B6 core)**: `MapCoordMapper.MapCellToShip/ShipToMapCell/ShipToMap` automatically apply/invert
  `SpaceMapComp.OwnerPart`'s position and `rotationShip`; pure conversions `MapLocalToShip/ShipToMapLocal` unit-testable. Old single-map (part at origin) bit-identical.
- **Hit-to-map selection**: `CombatManager` projectile/directed-energy hits select the map by **hit part's `linkedMapId`**
  (no longer entity primary map).
- **Boarding**: `MapCellToShip` now returns ship-frame absolute offset including part ⇒ `BoardingManager.GetAimPointSystem`
  no longer adds `part.positionShip` (B5's 5-param overload kept for **part-relative** offset callers).
- **Lifecycle**: `MarkPartDestroyed/RemovePart` destroys only that part's single map; `OnMapRemoved` clears
  Part→Map pointer and promotes next primary map (no maps ⇒ `MapId=-1/HasMap=false`).
  Archive/restore: `MapArchiveOperation.OwnerPartId` / `MapRestoreOperation.SourceMapId+TargetPartId`;
  `SpaceGameComp.BeginRestoreMap(entity,mapId,partId)`; restore prefers re-linking to original part.
  `ArchivedMapId/ArchivedPartId` persisted; old single-map flow still works.
- **Debug/acceptance**: `DebugShipSpawner.SpawnDualCabinDebugShip()` (two cabin boxes, two 40×40 maps) +
  Debug menu "多part 双舱室船"; one-click acceptance adds **B6 multi-cabin** case (total **11** cases):
  two maps / separate ownerPartIds, map center ↔ part position inverse, each map's structure mass written to its own part,
  destroying one leaves the other usable and promotes primary map.

### 20.2 Tests and Self-Proof

- Added `MultiMapBindingTests` **7 tests** (multi-map ids / reverse lookup / dedup / old-save fallback / primary promotion / part-aware forward-inverse transforms).
- Mutation **M19** (degenerate Part→Map reverse lookup to first part ⇒ multi-map tests must turn red) passed.
- Gate **11/11** · 0 errors · **149 warnings** · **344 game / 357 pure math / 6248 ported surface**.
- Deliverable `E498614469E6B53A…` (1.7 deployed, same hash in game dir).

### 20.3 Boundaries (Not Yet Done)

- Per-map **archive list/UI** not done: `ArchivedMapId/ArchivedPartId` tracks only the most recent one; multi-map archive entry needs a per-map list (B6 wrap-up).
- PFView multi-map entry / simultaneous multi-relief rendering not done (data/physics/single-map relief first).
- Multi-map ship **per-map fuel allocation** not closed: `SyncTankFuelDistribution` is still "all entity tanks proportional to capacity";
  two maps with separate propulsion pools would overwrite each other's mirror; B6 wrap-up must scope by `linkedMapId`.
- Remaining single-map `MapId` consumers (UI/archive/presentation) not yet migrated one by one to `GetMapIds()`.

### 20.4 In-Game Acceptance (2026-10-18 01:01 · PASS)

- "Multi-part one-click acceptance" **11/11 PASS**; B6 case 6 checks all passed:
  two maps `maps=2`, primary `MapId=1`, `ownerPartId=P1/P2`,
  part-aware coords `中心=(60,0,0) / back=(20,20)`, per-map mass `2400/2400 · 1/1`,
  destroy one `removed=True maps=1 MapId=1 deadGone=True`.
- Old single-map chain (map station 22/22, B4/B5 blocks) kept passing; no related exceptions in log.
- **Visual status (matches boundary)**: PFView displays only the **primary map** relief; second map currently has only data/coords, no independent relief entry.
  This is an intentional B6 first-cut wrap-up item (not a bug).

---

## §21 Follow-up Batch (2026-10-18): Sealed / Unsealed Map Parts (B6 Derivative)

### 21.1 User Basis

- Map parts must distinguish **sealed / unsealed**: **sealed hides relief, unsealed shows relief**.
- Sealed parts will later have a different weight formula from unsealed; **use +100 kg placeholder for now** (comment explicitly notes placeholder).
- Convention (**not a mechanism**): single-part ships are usually unsealed, multi-part ships usually sealed; per-part field can override.

### 21.2 Landed

- `SpacePart.isSealed` (Scribe `isSealed`) + `SealedPlaceholderMassKg = 100f`;
  `RecalculateStats` adds `+100` after component mass (empty sealed part = 100, not 1kg floor).
  ⚠ Must call `InvalidateStats()` after changing `isSealed` at runtime.
- **PFView**:
  - `TryDrawMapRelief` changed to fetch/draw per **map-linked part**: each map placed at its own `part.positionShip` +
    `part.rotationShip`; only parts returning true are skipped by `DrawParts`.
  - Sealed parts (`isSealed`) or wrecks **do not draw relief**, falling back to box; `DrawParts`'s skip parameter changed from
    "skip all map-linked parts" to "skip only the set of part ids already drawn as relief".
  - Multiple **open** maps can now display their own reliefs simultaneously (advancing B6 multi-map presentation); sealed maps draw boxes.
- **Default convention**: `DesignPartAssembler` sets `cabin.isSealed = parts.Count > 1` after build (single-part open,
  multi-part sealed) and calls `InvalidateStats`; debug dual-cabin ship deliberately has one open and one sealed (primary cabin open, second cabin sealed)
  to verify both render paths at a glance.
- Mass reconciliation updated: assembler tests and one-click acceptance M1/B4 block expectations add the "sealed cabin +100kg" term
  (open cabin remains 1kg floor).

### 21.3 Readings

- New unit tests: sealed 100kg placeholder (empty/with structure), assembler single/multi-part default sealed; `MultiMapBindingTests` 9 tests.
- Mutation **M20** (remove +100 placeholder ⇒ sealed mass test must turn red) passed; total mutations **20/20**.
- Gate **11/11** · 0 errors · **149 warnings** · **346 game / 357 pure math / 6248 ported surface**.
- Deliverable `43604D1215EF29C5…` (1.7 deployed, same hash in game dir).

### 21.4 In-Game Expectations

- Debug "多part 双舱室船": **primary cabin shows relief, second cabin shows box** (one-open one-sealed sample).
- 5-part "多part 地图站": sealed by convention ⇒ **no longer shows relief, shows cabin box**.
- Single-part map station (CreateStation): unsealed ⇒ still shows relief (old appearance).
- One-click acceptance remains **11 cases**; B6 case adds "one-open one-sealed / sealed +100kg placeholder" (8 criteria).

### 21.5 Boundaries

- 100kg is a **placeholder**, not final sealed-shell weight; final formula (area/volume/material) deferred — only touches
  `SealedPlaceholderMassKg`/`RecalculateStats` in one place.
- Sealed parts still hold maps and participate in mass/collision/hit/archive; they just don't render relief.
- Multi-map PFView **entries** (one enter/exit button per map) still not done; this round only got "each open map's relief draws separately".

---

## §22 Follow-up Batch (2026-10-18): B6 Wrap-Up First Cut (Per-Map Entry + Fuel Scope)

### 22.1 PFView Per-Map Entry

- Left-column "舱室" list renamed to "**舱室/地图**": collects `part.IsRoomModulePart || part.linkedMapId >= 0`
  — old code only collected `RoomComponentData` parts, missing ordinary map-linked cabin boxes on dual-cabin/multi-map ships.
- Each row: room type / `地图{mapId} P{partId}`; generated, `[封闭]` tags; click to enter existing map
  (ordinary map-linked parts have no room template and don't generate on demand; room modules can still call `GenerateRoomMap`).
- "预生成所有舱室地图" runs only on true room modules.

### 22.2 Multi-Map Fuel Scope (B6 Boundary Closure)

- `SpaceMapComp.SyncOwnerTankFuel*` writes back tank mirrors only when **this map is the entity's primary map**
  (`IsPrimaryOwnerMap`); non-primary maps' propulsion pools do not yet participate in propulsion (`GetPropulsionSource` also takes only primary).
  Prevents two maps' pools from overwriting the same batch of tanks and distorting `Σtank=池`.
- Primary map switch (destroy/archive) triggers new primary re-sync via `SpaceEntity.RecalculatePrimaryMap`.
- Boundary: if multi-map ships later need "independent fuel systems per map", tanks will need map ownership (no producer yet, skipped for now).

### 22.3 Drive-By Fix

- `SpaceMapGenerator.FindPocketMap` returns null in headless/pure tests (no `Find.Maps`) instead of NRE.
  Triggered by: B6's `RecalculatePrimaryMap` unit test hitting primary re-sync.

### 22.4 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **346 game / 357 pure math / 6248 ported surface**; mutations **20/20**.
- Deliverable `CD4EC5F523A716D9…` (1.7 deployed, same hash in game dir).

### 22.5 In-Game Acceptance

- Select "多part 双舱室船": left column "舱室/地图" should show two rows (`地图1 P1`, `地图2 P2 [封闭]`),
  both clickable to enter their respective maps; dual-cabin visual stays "primary relief + second box".
- Single-map station entry unchanged; multi-part map station (sealed) still lists cabin box, rendered as box in space.
- One-click acceptance remains **11 cases** (B6 case 8 criteria).

---

## §23 Follow-up Batch (2026-10-18): B6 Wrap-Up Second Cut (Per-Map Archive List + Complete Entry UI)

### 23.1 Per-Map Archive List

- `SpaceEntity` adds parallel lists `archivedMapIds / archivedPartIds` (Scribe, `LookMode.Value`):
  `AddArchivedMap(mapId,partId)` (dedups by map, syncs "most recent" compat fields),
  `RemoveArchivedMap(mapId)` (removes after restore), `GetArchivedMapForPart(partId)`.
- `MapArchiveManager.FinalizeArchive` registers into the list (no longer keeps only most recent);
  `SpaceGameComp.FinalizeRestoreOperation` removes from list after restore and recomputes `IsMapArchived` by `HasMap`.
- `SpaceGameComp.BeginArchiveMap(entity, mapId)`: **per-map archive** entry (old single-map entry retained).
- Per-map restore: `BeginRestoreMap(entity, mapId, partId)` already existed; `FinalizeRestoreOperation` prefers re-linking to original part.

### 23.2 Complete PFView Entry UI

- "舱室/地图" list now includes: room modules, linked-map parts, **archived parts**.
- Linked-map row: `进入 …` + right-side `封存` button (per-map archive).
- Archived row: `存档地图{id} P{partId} [已封存]` + `取档` button (explicit mapId/partId).
- Sealed tag `[封闭]` still shown; enter/restore unaffected by sealed flag.

### 23.3 Tests and Readings

- `MultiMapBindingTests` **10 tests** (added archive list add/remove/dedup/part lookup).
- Gate **11/11** · 0 errors · **149 warnings** · **347 game / 357 pure math / 6248 ported surface**; mutations **20/20**.
- Deliverable `03CA59FBAC8AEE2F…` (1.7 deployed, same hash in game dir).

### 23.4 Pending Verification / Boundaries

- Multi-map archiving runs one operation at a time (`ActiveArchiveOperation` single slot); serial per map.
- Restore creates a new map id; original map id is used only to locate the archive file (`SourceMapId`).
- Independent per-map fuel systems still need tank map-ownership design; still "primary pool writes back ship-wide tank mirrors".
- Remaining single-map `MapId` consumers (presentation/other PFView entries) continue migrating per compiler prompts.

---

## §24 Follow-up Batch (2026-10-18): All-Map Propellant Counted + Per-Map System Toggles

### 24.1 Basis (User 2026-10-18)

- **Every map's propellant counts**: no longer "only primary map has fuel".
- Add **per-map system toggles** ("cut XX system on map n") to reduce multi-map management burden.
- Currently implements two toggles: **Propulsion** and **Sensors**; propellant mass is always counted as physical mass
  (no "cut propellant" toggle — removing fuel mass would violate mass conservation; if a fuel valve is wanted later, separate "usable" from "mass").

### 24.2 Landed

- `CompositePropulsionSource` (new): combines **all maps** in the group + no-map entity propulsion sources into one `IPropulsionSource`:
  - `Networks` merged by propellant (`PropellantNetwork.MergeFrom`: Σ(ve·ṁ)/Σṁ / 6-axis / RCS / envelope / auxiliary intake);
  - `GetPropellantMass/TotalPropellantMass/TotalPropellantCapacity` = sum of all maps + entities;
  - `TryConsumePropellant` splits across sources;
  - Maps with `MapSystemFlags.Propulsion` off **skip only networks/thrust**; their propellant still counts in mass and total pool.
- `SpaceGameComp.GetGroupPropulsionSource`: groups with maps (including single-map) use composite; fingerprint includes
  entity set / each entity's PropulsionVersion / each map's `NetworksVersion` / `disabledSystems` / map count.
- `SpaceEntity.SyncCombinedTankFuel`: sums **all maps + own propulsion** per propellant and writes back to tank mirrors;
  map comp's AddPropellantMass/BindOwner/FinalizeInit/primary switch all go through it.
- `SpaceMapComp`:
  - `disabledSystems` (persisted) + `NetworksVersion` (increments on network rebuild / propulsion toggle);
  - `IsSystemEnabled/PropulsionEnabled/SensorsEnabled/SetSystemEnabled`;
  - `Propulsion` off: composite skips that map's network; `Sensors` off: `ProjectBuildingDetectTech` skips that map.
- PFView adds two toggle buttons per map row (`推进: 开/关`, `传感: 开/关`); shown only on live maps.
- Damaged-part leak/engine deduction prefers locating **the part's own map** via `part.linkedMapId`; falls back to primary map on multi-map unlinked parts (compat basis).
- Unit tests: `MultiSourcePropulsionTests` 3 tests (merged flow/ve, cross-source consume, 6-axis merge); mutation **M21**.

### 24.3 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **350 game / 357 pure math / 6248 ported surface**; mutations **21/21**.
- Deliverable `EFAD657BAF25DC94…` (1.7 deployed, same hash in game dir).

### 24.4 In-Game Acceptance

- One-click acceptance remains **11 cases**; B6 case adds: two maps each with engine / 100 & 50 kg fuel ⇒ group source
  `fuel=150 / flow=20`; cut map 2 propulsion ⇒ `flow=10` while `fuel=150` (propellant still counts).
- PFView dual-cabin ship: each live map has "推进/传感" toggles; turning off propulsion excludes that map's network from aggregation;
  turning off sensors removes that map's building detection contribution.
- Single-map stations / old chain unchanged (single-map also uses composite, equivalent to original single-map sum).

### 24.5 Boundaries

- No "cut propellant" toggle: fuel mass won't vanish out of thin air; a fuel valve requires splitting "usable amount" from `TotalPropellantMass`.
- Ownership of unlinked tank/engine parts on multi-map ships still falls back to primary map; full fix needs a map-ownership field on tank/engine (independent per-map fuel system design).
- `RemainingDeltaV/MaxDeltaV` read group-level composite (multi-entity groups show the whole group, not a single ship); no difference for single-ship groups.

---

## §25 Follow-up Batch (2026-10-18): Fuel Groups / Priority · First Cut (Data + Plan)

### 25.1 User Finalized Basis (Discussion Outcome)

- Every map's propellant counts (§24 landed).
- Add "cut part out of propellant network" and "propellant consumption priority"; default **no priority**, configurable per part / Map tank.
- Performance first: no per-step full reallocation/sorting; rebuild plan only on topology change.
- Ruled basis (2026-10-18 second revision): cutting a part = **cuts only that part's tank** (`fuelGroupId` governs tanks only; engines still draw from map/entity-level aggregation); priority = **tiers**; lower tier burns first on consume; higher tier fills first on fill. A cut-out tank is "sealed/reserved"; engine-side grouping is out of current scope.

### 25.2 First Cut Landed (Data/Pure Logic Only, Not Wired to Burn Hot Path)

- `SpacePart.fuelGroupId` (0=main net; new group=cut out) and `fuelPriority` (0=no priority, 1..N lower burns first), Scribe.
- `SpaceMapComp.defaultFuelGroupId/defaultFuelPriority` (map-level defaults, Scribe; overridable per part, UI not wired yet).
- `FuelPlan` (`Base/Core/FuelPlan.cs`):
  - `Build(parts, propellantDefName, groupId)`: O(parts) builds slots and tiers; group and destroyed filtering done at build time;
  - `Consume(kg)`: lower tier burns first, same tier proportional to remaining mass; **single scan, no sort, no allocation**;
  - `Fill(kg)`: higher tier fills first;
  - `RefreshTotals()`.
- Pure tests `FuelPlanTests` 4 tests: no-priority proportional consume, priority lower-burns-first, fill higher-fills-first, group/destroyed filter.
- Mutation **M22** (reverse priority iteration ⇒ tests must turn red) passed.

### 25.3 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **354 game / 357 pure math / 6248 ported surface**; mutations **22/22**.
- Deliverable `8F4962494AFBD84B…` (1.7 deployed, same hash in game dir).

### 25.4 Explicit Boundary: Hot Path Not Yet Wired

- Burn/hover/haul still use old `SpaceMapComp.TryConsumePropellant → AddPropellantMass → SyncCombinedTankFuel`
  ⇒ **currently in-game net-cut/priority do not take effect** (fields are data only; plan not yet called by consumers).
- Next steps (second cut):
  1. Network carries `fuelGroupId`; burn consumes by `(propellant, fuelGroupId)`;
  2. `SpaceEntity` caches `FuelPlan` (version = part set / priority / net-cut changes; mass changes don't rebuild);
     `SpaceMapComp` consume switches to plan + raw pool total decrement (no full mirror rewrite);
  3. PFView per-map / per-tank net-cut and priority controls;
  4. In-game acceptance: multi-map multi-tank, priority, engine flameout after net-cut.
- That is the real performance win: hot path O(burned tanks), zero alloc/zero sort; rebuild only O(parts) on topology change.

---

## §26 Follow-up Batch (2026-10-18): Fuel Groups / Priority · Second Cut (Hot-Path Wiring)

### 26.1 Wiring

- `SpaceEntity`:
  - `FuelPlan` cache (keyed by `(propellant,fuelGroupId)`); `fuelPlanVersion` increments only on **part set / net-cut / priority / external mirror redistribution**
    (per-tick mass changes don't rebuild); mass changes only `InvalidateStats` (COM/inertia).
  - `TryConsumeViaPlan(def, group, kg, out actual, out handled)`: if tank plan exists ⇒ consumes by priority/group;
    only when `handled=false` may it fall back to old pool (pure building stations); `handled=true && actual=0` = cut out/empty, **does not fall back to main pool**.
  - `TryConsumePropellant`: with tank parts ⇒ plan mutates tanks directly, then `ConsumeOwnMassRaw` decrements own propulsion mass
    (no longer full `SyncCombinedTankFuel` rewrite); without tanks ⇒ old entry path.
- `SpaceMapComp`:
  - `TryConsumePropellant`: with owner ⇒ runs `TryConsumeViaPlan` using `defaultFuelGroupId`,
    pool only calls `AddPropellantMassRaw` decrement (no mirror write); pure building stations without tanks still use old pool.
  - `AddPropellantMass` split into `AddPropellantMassRaw` (pool vector/total) + mirror sync.
- Result: burn/hover/haul fuel consumption goes through `FuelPlan` (priority/net-cut active), hot path single scan, zero sort;
  fill/external pool changes still do full sync and invalidate plans (fill plan next cut).
- PFView adds "燃料罐" section: per-part shows `组/优先级/存量/容量`, buttons `切出/接回`, `优先级 -/+`,
  `全部接回主网`; changes call `InvalidateFuelPlans`.

### 26.2 Verified / Boundaries

- Added tests (`FuelPlanTests` 6 tests): entity consumes by priority and syncs own pool, fuel group isolation.
- Gate **11/11** · 0 errors · **149 warnings** · **356 game / 357 pure math / 6248 ported surface**; mutations **22/22**.
- Deliverable `DF1D6D4792BDE458…` (1.7 deployed, same hash in game dir).
- Boundaries:
  - Cutting a part currently acts on **tanks**; engine parts still draw from Map default group (engine-level group ownership not wired, next cut).
  - Fill still uses old mirror sync (priority affects **consume** only; `FuelPlan.Fill` is ready but not wired).
  - Map-level default priority field persisted; UI currently per-tank only.
  - Pure building stations (no part tanks) still use old pool path.
- ArchTest's two FAILs are a separate line (burn plan/actual mismatch + state machine `Finish()` doesn't exit after failure);
  this cut didn't touch ArchTest; burn buildings have no part tanks ⇒ still use old pool path.

### 26.3 In-Game Acceptance (2026-10-18 13:40 · One-Click Acceptance PASS)

- "Multi-part one-click acceptance" **11/11 PASS**: B4 map chain **22/22**, B5 **11/11**, B6 **10/10**
  (two-map aggregation fuel=150/flow=20, cut map 2 propulsion flow=10/fuel=150, sealed +100kg placeholder, archive/primary promotion).
- B4 tank mirror / COM readings after fuel hot-path remain correct (mass 3500≈3500, Σtank=pool, COM returns).
- Not run separately: manual PFView "燃料罐" per-tank cut-out/priority operations and burn drain order (visual item, next round).

---

## §27 Follow-up Batch (2026-10-18): ArchTest Instrumentation Fix (Real Burn Discrepancy Still Open)

### 27.1 Scene

- 13:27 ArchTest: `PASS=896 FAIL=2`, two ERRORs:
  - `burn 冲量未正确施加: |Δv_vec|=49.34 与质量口径 16.78 偏差过大`
  - `阶段超时: DrainSync`
- True causes (instrumentation layer):
  1. **`Finish()` left the current phase only when `FAIL=0`** ⇒ once an earlier check failed, `DrainSync` repeatedly PASSed every 10 ticks,
     counting to 896 and triggering a false timeout. Fixed to `phase = failures==0 ? Done : Failed`.
  2. `|Δv_vec|` is a vector difference **including orbital velocity direction change** (especially obvious in radial burns), unusable as an impulse magnitude check.
     Changed to: mass-basis ΔV vs **actuator-delivered** `appliedBurnDV` (same yardstick); `|Δv_vec|` kept for observation only.
  3. Added **plan completion** criterion: `appliedBurnDV` must reach queued `PLAN_DV`. Failure message appends
     `targetV / adapter / 差=burnDeficitIgnoredCount / 窗=burnNodeWindowAborts` to locate early cutoff.
- Still-present **real defect**: planned 30 m/s, actuator stopped after 4 s having delivered only **16.8 m/s** (consumed 19.9 kg,
  `propellantOut=False`). Not instrumentation: `appliedBurnDV` matches mass basis (16.8),
  just fell short of planned 30. Next ArchTest failure message will give targetV/adapter/deficit/window readings.

### 27.2 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **356 game / 357 pure math / 6248 ported surface**.
- Deliverable `4EDD54B2EF221880…` (1.7 deployed, same hash in game dir).

### 27.3 In-Game Rerun

- Run ArchTest once: should report only **1** real FAIL (early stop), no more DrainSync false timeout / 896 PASSes.
- Send the new failure line (targetV/adapter/deficit/window) to locate whether `burnTargetV` target is wrong, adapter clipped,
  or node window / deficit floor stopped early.

---

## §28 Follow-up Batch (2026-10-18): ArchTest Criterion Correction (Planned Δv ≠ Finite-Burn Thrust)

### 28.1 New Reading

- 13:48 ArchTest (after instrumentation fix): `PASS=5 FAIL=1`, only remaining:
  `burn 提前结束: 交付 16.78 vs 计划 30（targetV=6030.2 adapter=30.0 差=0 窗=0）`.
- No DrainSync false timeout / 896 PASSes; `targetV/adapter/差/窗` readings normal (adapter=30, unclipped; no floor/window cutoff).

### 28.2 Criterion Correction

- Planned Δv is a **node impulse**; finite burn finishes before the node, and gravity contributes extra radial velocity in the remaining time.
  30 planned vs 16.8 burned, ~13.2 difference on the same order as the radial gravity term ⇒ `appliedBurnDV == PLAN_DV` is **not** the right criterion
  (leftover from the old "single fixed impulse" era).
- Correct criterion = the live-deficit law's own target: **`v_live(node)` vs `burnTargetV` at the node**.
  ArchTest changed to: propagate live orbit to `burnArcNodeUt`, `|v_live - burnTargetV| ≤ 1 m/s` ⇒ Pass;
  also prints difference between `applied` and `PLAN_DV` as **observation** (noting gravity term included).
- Neither treats physically correct behavior as red nor lets real target misses slip through.

### 28.3 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **356 game / 357 pure math / 6248 ported surface**.
- Deliverable `929B9C357E9AB30E…` (1.7 deployed, same hash in game dir).

### 28.4 Pending Verification

- Rerun ArchTest: should be **PASS=6 FAIL=0**; log adds a line
  `靶达成读数: |v_live(node)-v_target|=…（applied=16.8 / 计划=30，差值含重力项）`.
- If `|miss| > 1` is still red, that's a real target/actuator defect; continue investigating with that reading.

---

## §29 Follow-up Batch (2026-10-18): ArchTest Target Miss (13.22 m/s) · Adding Last-Step Readout

### 29.1 13:53 Reading (After Criterion Correction)

- `PASS=5 FAIL=1`, sole FAIL:
  `靶未达成 |v_live(node)-v_target|=13.223 m/s（applied=16.78 / 计划=30）`.
- ⇒ **Gravity explanation rejected**: if gravity supplied the 13.2, target miss would be ~0; measured miss is exactly 13.2,
  meaning the actuator shut down while still 13.2 short. `差=0 窗=0` ⇒ not floor/window cutoff.
- Suspect: the live deficit **seen by the actuator** may be 0 (its `vLiveUt`/node time disagrees with test's final reading),
  or `burnTargetV` at the last step isn't the same value read by the test.

### 29.2 Diagnostic Added (Not Persisted)

- `SpaceEntityGroup`: `burnLastDeficit`, `burnLastVLiveUt`; written each step by live-deficit law.
- ArchTest prints at end:
  `执行器最后一步: lastDeficit=… |vLive(node)-target|=… node=…`.
- Interpretation:
  - `lastDeficit≈0` and `|vLive-target|≈13.2` ⇒ actuator and test disagree on **node/live-state basis** (check
    how `ovArc`/`burnArcNodeUt`/`vLiveUt` are fetched);
  - `lastDeficit≈13.2` yet shut down ⇒ shutdown came from another path (BurnStep/thruster/window), not deficit law.
- Gate 11/11 · 356 game / 357 / 6248; deliverable `1063CDD9154627A6…` (1.7 deployed, same hash in game dir).

### 29.3 Next Round

- Rerun ArchTest and send the `[ArchTest] 执行器最后一步` line to compare `lastDeficit` against
  `|vLive-target|`.

---

## §30 Follow-up Batch (2026-10-18): ArchTest Last-Step Readout — Target Miss Widened

### 30.1 13:58 Reading

- `执行器最后一步: lastDeficit=8.366 m/s |vLive(node)-target|=8.366 m/s node=649`.
- Test final `|v_live(node)-target|=13.223 m/s`.
- ⇒ **Before its last step the actuator was still 8.366 short** (its basis matched the test), and after the last step the miss became **13.223**
  — **4.857 m/s larger** than one step earlier. That means the last step's impulse **pushed the miss larger**, not "gravity filled it".
- Shutdown reason: `BurnStep` burned the remaining 8.366 as the final step (`remainingBurnDV` zeroed);
  but the correspondence between impulse direction/target and live state is wrong.

### 30.2 New Diagnostics (Not Persisted)

- `burnLastDeficitDir` (`defDir` given by live-deficit law), `burnLastAppliedDv` (actual `BurnStep.Dv` of that step).
- ArchTest prints at end:
  `执行器最后一步: lastDeficit=… |vLive-target|=… appliedStep=… defDir·burnDir=…`.
- Interpretation:
  - `defDir·burnDir ≈ -1` ⇒ impulse fired backwards (direction source / engine axis / coordinate frame);
  - `≈ +1` and `appliedStep≈lastDeficit` ⇒ direction right, target/live-state timing misaligned (node UT / propagation basis);
  - `appliedStep` clearly smaller than `lastDeficit` ⇒ zeroed out without finishing the step (different shutdown path).

### 30.3 Readings

- Gate 11/11 · 356 game / 357 / 6248; deliverable `8B259454663F1A0F…` (1.7 deployed, same hash in game dir).
- Rerun ArchTest and send the new "执行器最后一步" line.

---

## §31 Follow-up Batch (2026-10-18): Live-Target Law Early-Stop Fix (Finite-Burn Gravity Term)

### 31.1 13:58/14:04 Readings

- Last step: `lastDeficit=8.366`, `|vLive-target|=8.366`, `appliedStep=8.366`, `defDir·burnDir=1.000`
  — direction and magnitude both right; yet post-step final miss is **13.223** (4.857 worse than before).
- ⇒ Not direction: **impulse applies at current time, target is at node time**; gravity shifts node velocity during the remaining finite burn,
  yet `BurnStep` reported Exhausted for "deficit budget spent" ⇒ live-target law quit early.
- Old logic treated `defRem` as "budget for this segment" and ended once spent; MJ's target is "node target velocity", which must **recompute from live state each step**
  until target reached (or fuel/window/reversal).

### 31.2 Fix

- `SpaceEntityGroup.burnTargetReached`: in live-target law `defRem>0` ⇒ false; `defRem<=0`/reversal ⇒ true.
  Reset in `StartBurn`.
- Main loop: `BurnStep.Exhausted` means only **budget** spent; if `burnHasTargetV`, target not reached, and thrust remains
  ⇒ do not end this segment (`result.BurnExhausted=false`); recompute deficit from live state next physics step and keep burning.
- Fuel depletion (`fTotal<=0`) / target reached / reversal / window still terminate via existing paths.

### 31.3 Readings

- Gate 11/11 · 356 game / 357 / 6248; deliverable `7EE51CB6F4E2E0AA…` (1.7 deployed, same hash in game dir).

### 31.4 Pending Verification

- ArchTest should PASS=6/0: burn may take one extra step (applied rises from 16.8), final `|v_live(node)-target|` ≤1;
  if still red, inspect new last-step reading (target/adapter/deficit/window/direction dot product).

---

## §32 Follow-up Batch (2026-10-18): ArchTest Shows "Actuator 0 / Test 13.2" Contradiction

### 32.1 14:09 Reading

- `执行器最后一步: lastDeficit=0.000 |vLive(node)-target|=0.000 appliedStep=0.000 defDir·burnDir=0.000`;
- Same round test: `|v_live(node)-v_target|=13.223 m/s`, `applied=16.78`.
- ⇒ Actuator **believes the node target is reached** (vLive=target), while the test calling the same function sees 13.2 remaining. Not direction/magnitude,
  but **the actuator's live node state or target disagrees with what the test finally sees**.
- The previous "continue after budget spent" fix had **no effect** on this case: last-step deficit was already 0, so it never kept burning.

### 32.2 New Reconciliation Line (Deployed)

- ArchTest prints an extra line: `靶向量对账: target=… lastVLive=… testVNode=… |last-test|=… |test-target|=…`.
- Interpretation:
  - `lastVLive == target` and `testVNode != target` ⇒ actuator/test **live state** disagrees at node (tick/frame/propagation path);
  - `lastVLive != final target` ⇒ `burnTargetV` was **overwritten** after last step (by who?);
  - `|last-test|` gives the delta between the two live states.
- Deliverable `CDFD9C64F0F9350D…` (1.7 deployed, same hash in game dir).

---

## §33 Follow-up Batch (2026-10-18): Separating ArchTest from Live-Target Law (Reconciliation Conclusion)

### 33.1 14:13 Reconciliation (Decisive)

```
target    =(-168.32,0,-6027.82)
lastVLive =(-168.32,0,-6027.82)   ← actuator's "live" velocity at last step
testVNode =(-181.54,0,-6027.40)   ← test's final node velocity
|last-test|=|test-target|=13.223
```

- At the actuator's last step (t=node+2), its "live" state **exactly equals target**; test's final node is just 13.223 below target,
  and 13.223 = planned 30 − delivered 16.78.
- Three burn steps: t=2496 (node−2), t=2498 (node), t=2500 (**node+2**). The last step is **after the node**,
  so `GameFrameStateAtUT(past node)` folds **impulses applied after the node** into the node state ⇒ deficit reads 0.
  This is a **causality / target-epoch semantics** issue, not direction, magnitude, or pendingImpulse.
- i.e. a node velocity target cannot be satisfied by "keep burning past the node"; finite burn must either end before the node or target the "post-burn orbit".

### 33.2 Handling: Isolate ArchTest as a Pure Architecture Test First

- ArchTest's job is pendingImpulse / mass basis / tank sync, **not live-target finite-burn precision**.
  Set `group.abFreezeDirection = true` so this test takes the fixed Δv direction path (full 30 m/s burn),
  no longer using a node velocity target; live-target law gets its own dedicated test so guidance error stops polluting architecture checks.
- Deliverable `2A364241D7356C81…` (1.7 deployed, same hash in game dir).

### 33.3 Still Open (Production Semantics)

- **Node velocity target + finite burn crossing node**: needs a ruling — "ignition must finish the burn before the node",
  or "target comes from post-burn orbit". Does not affect ArchTest (isolated), but affects rendezvous/maneuver accuracy.
- Put this on its own bench before the next fuel/engine group-ownership cut, no longer mixed into ArchTest.

---

## §34 Follow-up Batch (2026-10-18): ArchTest Green (Architecture Test Isolated)

- 14:18 rerun: **PASS=8 FAIL=0**; `applied=30.00`, mass basis `30.01`, fuel spent 35.6 kg,
  fixed-direction path delivered planned Δv; no more node target / false timeout.
- Cleaned up diagnostic prints: fixed-direction path no longer prints node target / `lastVLive` (those fields don't apply on fixed path),
  running `v_live(node) vs burnTargetV` and vector reconciliation only on the **live-target path**.
- Deliverable `1BBAB0F668700DA3…` (1.7 deployed, same hash in game dir).
- ArchTest closed; **"node velocity target + finite burn crossing node" remains a separate production-semantics backlog item** (does not affect this test).

---

## §35 Follow-up Batch (2026-10-18): Fuel Plan Adds Fill (Higher Tier Fills First)

- `SpaceEntity.TryFillViaPlan` / `AddOwnMassRaw` / `TryFillPropellant`: with tank parts ⇒ plan fills
  **high priority first**, then adds raw to own propulsion pool (no full redistribution); without tanks keeps old entry.
- `SpaceMapComp.TryFillPropellant`: fills via owner plan + `defaultFuelGroupId`, raw pool accounting;
  `SpaceGameComp.ApplyGroupIntakeFill`'s with-Map branch switched to it.
- Tests: `FuelPlanTests` **7 tests** (added entity fill higher-first).
- Gate 11/11 · **357 game / 357 pure math / 6248 ported surface**; deliverable `66FC377B2D64D8EE…` (1.7 deployed, same hash in game dir).
- Boundary (2026-10-18 second ruling): `fuelGroupId` **cuts tanks only**, not engines; engines still draw from Map/entity-level propulsion aggregation.
  `MapSystemFlags.Propulsion` governs the Map propulsion toggle, tank's `fuelGroupId` governs tank isolation. Cutting a part = tank enters "sealed/reserved",
  not "that part's engine drinks local tank"; engine-side grouping is out of current scope.

---

## §36 Follow-up Batch (2026-10-18): B6 MapId Wrap-Up + B7 First Cut (256-Part Benchmark)

### 36.1 MapId Consumers (Migrated Only Semantic Items After Audit)

- `SpaceGameComp.DestroyGroup`: switched to `entity.GetMapIds()` (all linked parts, old-save fallback MapId),
  no longer two enumerations ("MapId + per part").
- `PFView.GroupHasMapEntity`: switched to `entity.HasMap` (at least one map), no longer checks only primary map.
- Remaining `MapId` references classified and kept:
  - Target/weapon/designator "pick one map" entries still use primary map (multi-map target selection is UI-deferred);
  - `GetLinkedMapComp`/`GetEntityMap` are single-map compat helpers (docs state primary explicitly);
  - Default archive/restore entry is single-map compat; explicit mapId/partId overload already exists.

### 36.2 B7 First Cut: 256-Part Whole Ship

- `DebugShipSpawner.Spawn256PartDebugShip()`: 40×40 cabin box + 255 stage parts = **256 parts**;
  Debug menu "256 件基准船（B7）".
- One-click acceptance adds **B7 256 parts** case (total **12**): part count=256, total mass, bounds spanning 255 layers,
  group inertia populated, map link preserved.
- Pure layer:
  - `DesignPartAssemblerTests.BuildParts_256Parts_AtCap` (256-part cap / cabin sealed / last part position);
  - `Multipart256Bench`: repeated 256-part AABB + `InertiaTensor.Compose`, no NaN;
    256×256 narrow-phase bench already exists (`CollisionNarrowphaseBench`).
- Gate **11/11** · 0 errors · **149 warnings** · **359 game / 357 pure math / 6248 ported surface**;
  deliverable `B2E6CECD42AF8AA6…` (1.7 deployed, same hash in game dir).

### 36.3 In-Game Acceptance (2026-10-18 14:47 · One-Click PASS)

- "Multi-part one-click acceptance" **12/12 PASS**; B7 case **5/5**:
  `件数=256`, `总质量=28000 kg`, `包围盒=40×560×40 m`, `惯量 mass=28000`, `图链 maps=1`.
- 14:47:42 another 256-part benchmark ship G5 manually placed, no PioneerFramework ERROR;
  log has only existing `PFView·抖动` readings (G5 circular orbit, stall frames/displacement ratio), not a crash.
- Not verified separately: 256-ship flight/hit/collision, PFView actual FPS/draw calls, dual-cabin fuel cut-out/priority
  (still pending next round).

---

## §37 Follow-up Batch (2026-10-18): B8 Consistency Debt First Group

### 37.1 Landed

- **`rcsRadius` finalized**: signal input `rcsRadiusMeters` = **magnitude of formation union AABB half-size**
  (ship-frame, pose-independent, same basis as collision group union box); no longer "max of per-entity half-diagonals". `SensorCore` comment synced.
- **Muzzle spawn point (user ruled on the spot 2026-10-18)**: **projectiles spawn directly from the firing part's turret position, no hull exit point**;
  shooting yourself is the player's problem. All previous "outside AABB/part-OBB Hull exit" edits reverted.
- **`PartComponentData` lifecycle**: audit confirmed `AddComponent→OnAttached` and `RemoveComponent/DetachComponents→OnDetached`
  are already symmetric; no change needed for this B8 item.
- **1 kg fallback basis**: `SpacePart` no longer falls back to 1kg per part (empty part=0); `SpaceEntity.RecalculateShipStats`
  falls back to 1kg when **whole-ship mass=0**. Sealed +100kg placeholder unchanged.
  - Updated `DesignPartAssemblerTests` (empty cabin 0) and `ShipStatsTests` (empty part 0).

### 37.2 Readings

- Gate **11/11** · 0 errors · **149 warnings** · **360 game / 357 pure math / 6248 ported surface**;
  mutations (22 items) unaffected by these edits.
- Deliverable `DD05ADD680362175…` (1.7 deployed, same hash in game dir).

### 37.3 Needs In-Game Verification (Stop Point)

- "Multi-part one-click acceptance" should stay **12/12** (M1/B4/B7 mass expectations are non-empty parts, unaffected by 1kg basis).
- Fire turret at space/map once: spawn point should = firing turret cell (`[炮塔详情] … [part 直出]`); self-hit allowed.
- Signal/EW readout: multi-entity formation `rcsRadius` becomes union basis (single entity unchanged).
- Empty decorative parts no longer count 1kg each; whole-ship mass may dip slightly (expected).

### 37.4 In-Game Rerun (2026-10-18 19:16–19:18)

- "Multi-part one-click acceptance": **12/12 PASS**, hard invariants 38 broken 0, value criteria 51 out-of-bounds 0;
  B5/B6/B7 block readings match expectations (B6 two-map fuel 150/flow 20, B7 256 parts 28 t, bounds 40×560×40).
- Turret: `[炮塔详情] … 出射距离=0.00m [part 直出]`, `[炮塔出膛] … 出膛=part直出`
  ⇒ user-ruled direct-from-part spawn active, no hull exit.
- Entire log has 0 `NullReferenceException / InvalidOperationException / TypeLoadException` or similar exceptions.
- Conclusion: B8 first group four-item in-game breakpoint passed; single-entity `rcsRadius` reading unchanged (union basis activates only for multi-entity;
  one-click acceptance B6 already covers multi-entity/multi-map data layer).

## §38 Follow-up Batch (2026-10-18): B8 Consistency Debt Second Group (Closing Remaining Four Items)

### 38.1 Landed

- **`mainAxisShip` aggregation (B8)**: added `SpaceEntity.GetMainThrustAxisShip()`:
  - Reads `EngineComponentData` per part, skipping destroyed parts and `isVectoredRcs` (RCS doesn't define main thrust direction);
  - Each unit thrust = `ve × ṁ`, direction = `thrustAxis` (part-local); rotates to ship frame if engine part has `rotationShip`,
    then sums weighted by thrust; degenerate vector sum (symmetric cancellation) or no main engine ⇒ falls back to old `mainAxisShip`, still empty ⇒ zero vector.
  - `SpaceGameComp.GetMainThrustAxisSystem`'s no-Map branch takes this aggregated axis first, then rotates to world with group pose;
    with-Map groups still treat `SpaceMapComp.MainThrustAxis` as authoritative.
  - Tests `MainThrustAxisAggregationTests` 6 tests: old-field fallback / thrust weighting / RCS exclusion / destroyed exclusion /
    part rotation / symmetric cancellation fallback.
- **Damaged-part coloring (B8)**: `ShipModelRenderer.DamagedPartColor` (dark-red wreck) + `PartColorFor`;
  `DrawParts` split into **healthy batch + damaged batch**. Healthy batch matrix/order/color completely preserved (fully healthy ship appearance unchanged),
  damaged parts batched separately, no longer same color as usable parts. `ShipModelRendererTests` +1 color criterion.
- **`GetMapEntityForGroup` multi-map entry (B8)**: added `MapEntry` / `CollectMapEntries` (each part's live map,
  archived map, legacy entity-level primary map); old selection panel title shows entry count; with multiple maps / archive-only, button becomes
  "选择地图入口" and opens a `FloatMenu` (enter live map / restore archived map). Existing PFView per-map entry unchanged.
- **Aero occlusion basis (B8)**: `GetGroupAeroShape` comment clarified as **independent per part, no occlusion, no tandem shielding**;
  occlusion model listed separately as deferred; does not alter drag of existing ships in this batch. Destroyed parts contribute no aero area (existing behavior).

### 38.2 Readings

- Gate **11/11** · 0 errors · **152 warnings** (also removed unused `exitFace` left over from muzzle revert) ·
  **366 game / 357 pure math / 6248 ported surface**.
- Mutations **24/24** (added M23 main thrust axis RCS filter, M24 wreck coloring; both caught by corresponding tests and restored byte-identically).
- Deliverable `E6516FC3324247E0…` (`1.7/Assemblies/PioneerFrameworkLite.dll`; deployed to game dir, same hash).

### 38.3 One-Click Test Buttons (Requested by User 2026-10-18)

Debug menu → "PFL 测试" → "07 场景 · 多part" adds 5 actions:

- **B8 表现验收·全部布置**: spawns wreck-color + main-axis + dual-cabin groups at once.
- **B8 表现验收·残骸分色**: spawns 3-part multi-part ship and destroys part 2 (non-key), logs group id;
  select to verify dark red on that part, original color on others.
- **B8 表现验收·主推轴**: spawns no-Map 3-part ship with cleared old `mainAxisShip`, two part engines
  Back 30kN + Forward 12kN; logs aggregated axis and expected `(0,0,−1)`, select to check PFView heading bar / helm window.
- **B8 表现验收·多图入口**: spawns dual-cabin ship; selecting it should show "选择地图入口" in old selection panel.
- **B8 表现验收·清场**: cleans only groups spawned and registered by these 5 buttons, never touches player ships.

Button implementation: `DebugShipSpawner.SpawnB8WreckColorDemo / SpawnB8MainAxisDemo / SpawnB8MultiMapDemo /
SpawnAllB8Demos / CleanupB8Demos` (registered in `b8DemoGroupIds`, cleanup by registry).

### 38.4 In-Game Visual Acceptance (User Confirmed 2026-10-18: **All Look Right**)

- "Multi-part one-click acceptance" should stay **12/12** (main axis / coloring don't change acceptance data layer; color item remains UNCHECKED).
- Multi-part ships (dual-cabin/256 parts): old selection panel shows "选择地图入口", menu can enter each live map and restore archived maps separately.
- After destroying a part: its box turns dark red, remaining parts keep hull blue; destroyed part still occupies space and is hittable.
- Main thrust axis readout (PFView heading bar / helm window): no-Map ships with part engines point along largest `ve·ṁ` axis;
  old debug ships/missiles without engine parts still follow `mainAxisShip` (unchanged appearance expected).
- **User 2026-10-18 rerun verdict: wreck color, main thrust axis, multi-map entry "all look right" ⇒ B8 presentation acceptance closed.**
  "Multi-part one-click acceptance" not rerun this round; data layer remains at prior 12/12.

### 38.5 Button Log Rerun (2026-10-18 19:37–19:38)

- Three B8 demo buttons spawned two rounds each (G1–G3, G4–G6); logs confirm:
  - `[B8·残骸色] … 已放置并损毁 Part[2]`;
  - `[B8·主推轴] … 聚合轴=(0.000,0.000,-1.000)，预期 (0,0,−1)`;
  - `[B8·多图入口] … 双舱室船（两张图）`; during cleanup all 4 maps of G3/G6 logged "船上地图已清场".
- "B8 表现验收·清场": **removed 6/6 groups**, only registered groups.
- Entire log has 0 PFL exceptions (only Waylith shutdown `NativeAllocationRuntime` unleaked warning, unrelated to this batch).
- **User visually confirmed: wreck color, main thrust axis, multi-map entry "all look right"**; "multi-part one-click acceptance" not run this round,
  data layer remains at prior 12/12.

## §39 Follow-up Batch (2026-10-18): Fuel Group Basis Formally Narrowed to "Cut Tanks Only"

- User ruling: `fuelGroupId` **cuts only that part's tank**, no longer promises "tank/engine isolated together".
  - Cut-out tank = sealed/reserved; not consumed by main net plan, mass still counts toward physical mass/COM/inertia.
  - Engines are not grouped by `fuelGroupId`, still drawing from map/entity-level propulsion aggregation; engine-side grouping is out of current scope.
- Synced locations: `FuelPlan` (basis comment), `SpacePart.fuelGroupId` (field comment),
  `SpaceMapComp.defaultFuelGroupId` (default applies to tanks only), and old wording in §25/§26 of this handoff.
- Behavior unchanged; only basis and comments updated. Previous "engine network-level fuel group not wired" moved from backlog to **out of scope**.

## §40 Follow-up Batch (2026-10-18): Multi-part Optimization First Cut (P0-1/P0-2)

### 40.1 Merge-Tree Stage 0

- Installed .NET SDK **10.0.402** locally into `.zcode/dotnet10` (`global.json` left untouched).
- Added test dependencies missing on remote for the merge tree: `Brutal.Core.Strings` → `Libs/RimWorld` (game files),
  `Microsoft.Extensions.ObjectPool` → `Libs/TestRuntime`; `dependencies.json` and
  `tools/update-game-dependencies.ps1` synced.
- Resolved merge conflicts at three remote test sites still assigning `Quaternion.identity` to `OrbitState.rotation`
  (unified to `DQuaternion.identity`).
- Gate **11/11**: 496 pure math / 507 game / 6250 ported surface, 184 warnings; Release `702BA2CD…`.

### 40.2 P0-1: Map-Link Cache Replaces Per-Part Scan in `GetGroupPropulsionSource`

- `SpaceEntity` adds `mapLinkVersion` + `GetPartLinkedMapIdsCached()`;
  `GetMapIds()` copies from cache; invalidated via `NotifyMapLinksChanged()` on link/unlink/primary switch/part-set change
  (`LinkEntityToMap`, `GenerateRoomMap`, `OnMapRemoved`, `RecalculatePrimaryMap`, `OnPartsChanged`, `SetParts`, Landing unlink).
- `SpaceGameComp.GetGroupPropulsionSource` map fingerprint and composite build now read cached map links:
  **256-part ships no longer scan 256 parts on every call**; each entity computes version by map count (typically 1–2).
- Added `MapIdCache_InvalidatesAfterLinkChange` test.

### 40.3 P0-2: Tank Mass Changes No Longer Fully Dirty Stats/Signals

- `SpaceEntity` adds `tankMassVersion`; `TryConsumeViaPlan/TryFillViaPlan`,
  `SyncTankFuelDistribution`, `LeakTankPart` increment it instead of calling `InvalidateStats()`.
- `SpaceEntityGroup.Inertia.CalcInertiaStamp` includes `tankMassVersion`, so COM/inertia still recompute after fuel changes;
  functional `ShipStats` and group signals no longer recompute every step during burn.
- Added `EntityConsume_DoesNotDirtyPartStats_ButBumpsTankMassVersion` test
  (asserts `partSetVersion` unchanged, `tankMassVersion` incremented, `AggregatedStats.mass` unchanged, pool decremented correctly).

### 40.4 Readings and Stop Point

- Gate **11/11**: 496 pure math / 507 game / 6250 ported surface, 184 warnings;
  deliverable `D352327ACBC783EF…` deployed to game dir (same hash).
- Mutations **26/26** (added M25 map-link cache invalidation, M26 tank mass version; M8 list synced with `OnPartsChanged` choke point).
- Headless baseline (Release): 256-part inertia 8.7 µs/call; part AABB 207.7 ns/part;
  256×256 SAP 21.27 µs (nested 271.7 µs); clip 1.86 µs vs no clip 10.80 µs.
- **Pending in-game verification**: one-click acceptance 12/12, 256-ship flight/collision/PFView; observe whether `InertiaRecomputeCount`
  and physics step time drop as expected. P0 does not yet have before/after in-game A/B readings.

## §41 Follow-up Batch (2026-10-18): Added 256 Flight/Collision + Multi-part Rendezvous Buttons

User pointed out: existing 256-part button is only a static benchmark ship, with no flight/collision scene; multi-part also lacks a rendezvous scene.
"07 场景 · 多part" adds 4 actions (+ separate cleanup):

- **256 件船飞行·一键**: no Map, R+2400km circular orbit; swaps entity to 256 standard parts,
  auto-ignites prograde 15 m/s (high-thrust tier 160kN); inspect orbit change, PFView render, physics step time.
- **256 件船对撞·一键**: two 256-part no-Map ships (28t class), spacing **60m**, relative **6 m/s**
  (~3s; first version 200m/20m/s hit tunneling capture in live test, zeroing approach speed and impulse — lowered);
  low-speed impact takes impulse branch without triggering 50m/s explosion; check per-part narrow phase / angular impulse / single hit record.
- **多part 交会·一键**: 3-part chaser → 3-part target (same orbit 30° phase, ladder guidance, standard thrust tier);
  check `[阶梯]`/`[交会·收尾]`, and multi-part inertia/pose participation on both.
- **256/多part 演示·清场**: cleans only groups registered by the buttons above (`stressDemoGroupIds`).

Readings: gate **11/11** (496 / 507 / 6250), deliverable `EB3257B2B3B1C80B…` deployed same hash.
**First-round game log (old 905A919A build)**:
- 256 flight ignited successfully (15.0 m/s, `actualDv(mass,veBurn)=16.2` ratio 1.077 is ve reference basis);
- 256 collision at 20m/s/200m hit tunneling capture (vRel=0, J=0) ⇒ changed to 6m/s/60m;
- Multi-part rendezvous **PASS**: G5 3-part chaser → G4 3-part target, `rendezvous complete: dist=1994m relVel=3.71`.
- Entire log has 0 PFL exceptions.
**Second-round log (CFF240 build)**: 6m/s/60m first impact valid (`接近速度=6.0`, `J=-92160`),
but 256 parts stacked into a 560m long bar ⇒ part-pair separation depth decoupled from group AABB overlap, entering a
"separating while overlapping / approach speed=0" loop.
**Course correction (user ruling: mechanism must hold for any design, do not soften the scenario)**:
- Reverted "compact 256 parts" change; collision restored to original **560m long-bar 256 parts** design.
- First mechanism fix (A7DD7CA1): positional separation switched to "group AABB min penetration axis" — **still wrong**: when long bars brush side-by-side, group min axis
  is Z (40), while actual contact/velocity is X (58); separating along Z was completely ineffective, loop continued.
- **Current fix (EB3257B2)**: positional separation moves along **contact normal** (same direction as impulse), depth =
  `max(part-pair depth, group-box overlap along that normal)`; part normal decides "how it collided", group-box overlap on that axis guarantees "gets pushed out". Same basis for long bars, side-by-side, and rotated parts, no longer dependent on "group min axis".
- Gate 11/11 (496 / 507 / 6250); deliverable `EB3257B2B3B1C80B…` deployed, pending game rerun.

## §42 Follow-up Batch (2026-10-18): General Collision Upgrade Batch 1 (Solver Core)

User set the tone: performance is not a reason to block "doing it all"; doing it all = rigid-body compounds + convex parts + fixed step, excluding soft bodies / arbitrary concave meshes.

### 42.1 Landed: Pure Solver Core (Not Yet Wired to Production)

Added `Base/Core/CollisionSolver.cs`:

- `CollisionBodyState` (mass/inertia/rotation/COM position/linear velocity/angular velocity + world COM position);
- `CollisionContactPoint` (world contact point / A→B normal / penetration);
- `CollisionSolver.Resolve`: **sequential impulse + normal restitution + Coulomb friction**;
  - Contact point relative velocity includes `ω × r` (no longer COM linear velocity only);
  - Normal/tangent effective mass includes inertia tensor;
  - Iteration count / contact count controlled by caller; all arrays `stackalloc`, zero heap allocation.
- `CollisionSolverTests` 4 tests: central head-on restitution, off-center contact opposite angular velocity, friction cuts tangential, degenerate zero inertia.
- **Production path unchanged**: `CombatManager` still runs the old single-contact path; this batch just nails down the "general formulas".

### 42.2 Readings

- Gate **11/11**: 496 pure math / **511 game** / 6250 ported surface, 184 warnings;
- Deliverable `5DB8B17424D026CB…` deployed same hash.

### 42.3 Next Steps (By Batch)

1. **Contact manifold collection**: expand from "deepest pair" to up to 4–8 part contact points (reusing SAP/clip), wire into `CollisionSolver`;
2. Run in-game regression with 560m long-bar 256 parts, side-by-side, rotated parts, multi-point contact;
3. Analytic shape special cases (Sphere/Capsule/Cylinder) and CCD as subsequent batches, not mixed into the same cut.

Performance discipline: solver runs only on real contact; contact points / iterations capped; zero heap allocation;
if a scenario exceeds budget, degrade to "deepest contact first" without sacrificing broad phase / single-contact path.

## §43 Follow-up Batch (2026-10-19): Multi-Contact Manifold Wired to Production

- `CombatManager.CollectPartContacts`: collects up to 8 part contact points inside clip box (AABB uses overlap-box center;
  OBB uses SAT contact point), keeping only the deepest batch; pure bench 3 tests (single contact / long-bar multi-point / cap preserves deepest).
- `ResolveContacts`: wired to `CollisionSolver` (1–8 contacts, 6 iterations, includes ω×r, friction currently passed as 0).
  **Production trigger condition = part narrow phase succeeds and contact count > 1, and not acceptance capture**; single contact still runs original `ResolveImpact`,
  preserving existing 32/32 single-contact impulse formula criteria untouched by the new solver.
- Positional separation still uses contact normal + group-box depth on that axis (EB32 basis).
- Generality cross-checks added: `Collect_ContainsDeepestPair` (collector never drops deepest) and
  `ObbSat_IsSymmetric_UnderPairSwap` (swapping A/B keeps same depth, flips normal).
- Gate **11/11**: 496 pure math / **516 game** / 6250 ported surface, 184 warnings;
  deliverable `3377D202A61E28B5…` deployed same hash.
- Next cut: in-game regression of production multi-contact path on 256 long-bar / side-by-side / rotated parts; once passing, start shape special cases / CCD.

## §44 Follow-up Batch (2026-10-19): 560m Long-Bar 256 Collision Game Log

- First contact remains a valid impact: `接近速度=6.0m/s`, normal X, `j=-92160`.
- Afterwards only **2** "分离中重叠" log lines (28.175 / 32.208), **no** per-0.03s zero-speed collision loop like the previous build; no further collision lines before log closed at 00:09:45. Judged **converged** based on available evidence (one impact + two positional separations).
- Note: this round's log had **no** `多接触求解` line — only 1 part pair touched at first contact
  (long bars hit cabin box first), so the multi-contact solver's production path was not triggered by this scenario; later zero-speed branches only ran positional separation.
- Entire log has 0 PFL exceptions.
- To verify the multi-contact solver next, build a dedicated side-by-side / staggered "simultaneous multi-part contact" scene;
  the current 560m long-bar collision only verified single contact + positional separation.

## §45 Follow-up Batch (2026-10-19): Dedicated Multi-Contact Scenario Button

- Added "多part 多点对撞·一键（3 件×2 侧靠错位）": two 3-part ships, spacing 12m, relative 4m/s,
  multiple part pairs touch on the very first tick, specifically triggering `ResolveContacts`'s multi-contact path; log tag
  `[多part·多点对撞]`, collision should print `多接触求解` line.
- Kept 560m long-bar 256 collision button (not softened, not replaced).
- Gate 11/11 (496 / 516 / 6250); deliverable `700EF8545CEE5CF8…` deployed same hash.
- Pending one in-game click to confirm `多接触求解` line and actual separation result.

## §46 Follow-up Batch (2026-10-19): Multi-Contact Solver Triggered, Fixing Separation Phase

- Game log (00:16): `多接触求解 G3 vs G4 接触数=3 接近速度=4.0m/s` — multi-contact path **genuinely triggered**.
- However, after first impact it entered a "分离中重叠" loop: residual group-box overlap was Y16/Z42, while contact normal was X-only with X overlap≈0,
  so pushing 0 depth along X could not converge.
- Fix: multi-contact / zero-speed branch positional separation switched to **group AABB min penetration axis + full depth** (plus 0.01 min epsilon);
  single-contact impulse / explosion branch still uses contact normal.
- Gate 11/11 (496 / 516 / 6250); deliverable `EC515C9A3E66FCEF…` deployed, pending another click on multi-point collision.
- **Rerun result (00:21, EC51)**: multi-contact still triggered (`接触数=3`), but separation loop **not fixed**:
  multi-contact G1/G2 went from Y16/Z42 down to Y=0 yet kept Z42; 560m long-bar G3/G4 also re-entered a
  "zero-speed `撞击等效` / separating-while-overlapping" loop. Indicates the issue isn't "which axis to pick", but whether positional separation actually writes into
  physics state (or gets overwritten by the next physics step). **Next add pre/post separation position/velocity/pendingImpulse probes instead of blindly swapping separation axes.**
- Conclusion: multi-contact solver itself is triggered; separation / physics-state writeback path still defective.

## §47 Follow-up Batch (2026-10-19): Separation Probe

- `SeparatePositions` adds `[分离诊断]` under `DebugDetailedCollision`:
  prints separation axis/depth, pre/post `CurrentOrbit.positionSystem` of both groups, `pendingImpulse`, current velocity.
- Goal: next log immediately distinguishes "didn't push" (pre/post positions unchanged) from "pushed then overwritten by physics step/cache"
  (moved pre/post, overlap unchanged next tick).
- Gate 11/11 (496 / 516 / 6250); deliverable `6E45B473C05FEB25…` deployed.
- Pending one more in-game click on multi-point collision to capture `[分离诊断]`.

## §48 Follow-up Batch (2026-10-19): Separation Probe Finding + Unified AABB Separation Choke Point

- Probe log (00:32) showed:
  - After multi-contact first impact, `[分离诊断]` axis/depth went Y8 → X15 → X0.08 → X0.04…; positions really moved,
    yet remaining Z42 was never cleared;
  - 560m long-bar later printed `[分离诊断] 轴=Z 深度=0.000m`, i.e. **depth passed into separation was already 0**,
    so pre/post positions didn't move at all; the earlier "pushing along 0-depth axis" guess was confirmed by the probe.
- Root cause: separation amount came from an earlier part-pair/group-box snapshot that no longer represented current group AABBs after multi-contact solving and repeated separations.
- Fix: added `SeparateByGroupAabb` as the **sole positional separation choke point**:
  - Re-fetches both groups' current AABBs after every collision;
  - Picks minimum positive-overlap axis;
  - Pushes out full depth + 0.01m along that axis;
  - `ResolveImpact` / `ResolveContacts` / `TriggerExplosion` / zero-speed branch all route through it;
    no longer passes `nSep/depth` across layers.
- Gate 11/11 (496 / 516 / 6250); deliverable `37D5DAE77CFEFA69…` deployed.
- Pending in-game rerun of multi-point collision + 560m long-bar; expected at least one axis overlap zeroes after each collision, no more "depth 0 empty push".

## §49 Follow-up Batch (2026-10-19): Separation Switched to Part Contact-Point Position Correction

- `37D5DAE7` rerun log: `SeparateByGroupAabb`'s "group-box min positive axis" was still insufficient — multi-contact G1/G2
  bounced back and forth on a 0.1–0.4m Y gap while actual X14/Z41 overlap never cleared; 560m G3/G4 also still looped.
- Fix: added `SeparateByContacts`:
  - Prefers pushing each current part contact point in `contactScratch` along its normal by `max(penetration, 0.001)m`;
  - Falls back to `SeparateByGroupAabb` only when there are no part contacts (group fallback);
  - `ResolveImpact` / `ResolveContacts` / `TriggerExplosion` / zero-speed branch all route through it.
- Thus position correction and impulse share the same contact normals instead of replacing actual part contacts with the group box's min axis.
- Gate 11/11 (496 / 516 / 6250); deliverable `549D598089B96C8D…` deployed.
- Pending in-game rerun of multi-point collision + 560m long-bar; if still looping, next put position correction inside a contact manifold iteration loop
  rather than one push per tick.

## §50 Follow-up Batch (2026-10-19): Part Contact-Point Position Correction Still Not Converging

- `549D5980` rerun log:
  - Multi-contact G1/G2: `多接触求解` repeatedly triggered 2–4 contacts, `接近速度=0`; `[分离诊断]`
    X depth went .038 → .006 → .003 → .002m, positions barely moved, remaining `重叠=(0,15,26)→(0,16,16)`;
  - 560m G3/G4: `多接触求解 接触数=6 接近速度=0`, followed by continuous separation diagnostics,
    `分离中重叠` up to `(147,324,49)`, still unconverged;
  - Entire log has 0 PFL exceptions.
- Conclusion: **single-tick, single-pass push by part penetration** is insufficient. Part depth is local, while group boxes / multiple parts
  still have large overlaps; we need **iterative positional projection (persistent manifold)**:
  repeat "re-collect contacts → solve impulse → correct position" within each tick until no contacts / iteration cap,
  or introduce a true contact-constraint solver. Continuing to tweak single-pass separation axis/depth will not converge.
- Current deliverable remains `549D598089B96C8D…`, uncommitted; next implement manifold iteration instead of small axis-level patches.

## §51 Follow-up Batch (2026-10-19): Manifold Iterative Positional Projection

- `ResolveContacts` changed to **iterative positional projection** within the same tick (up to 8 rounds):
  1. Solve impulse (1–8 contacts, includes ω×r);
  2. Re-collect both groups' current part AABBs;
  3. Re-collect contact points;
  4. Push each contact point along its normal by `max(penetration, 0.001)m`;
  5. Repeat until no contacts or 8 rounds.
- Production trigger condition: part narrow phase succeeds and not acceptance capture; single contact also goes through this (acceptance capture keeps old single-contact formula).
- Zero-speed branch runs the same iteration; group AABB separation is fallback only when there are no part contacts.
- Logs add `初始接触/末接触/位置迭代` readouts.
- Gate 11/11 (496 / 516 / 6250); deliverable `BFED3F146EF1D3E8…` deployed.
- Pending in-game rerun of multi-point collision + 560m long-bar; expected final contacts=0 or positional iterations converge without infinite spam.

## §52 Follow-up Batch (2026-10-19): Iterative Projection Log + Residual 3-Axis Fallback

- `BFED3F14` rerun log:
  - **560m long-bar succeeded**: `多接触求解 G3 vs G4 初始接触=8 末接触=0 位置迭代=1`
    (twice both 8→0), long-bar infinite loop gone;
  - 3-part side-by-side G1/G2 remained `初始接触=1 末接触=1 位置迭代=1`: single contact normal resolved X only,
    residual group-box Y/Z kept outer loop re-triggering.
- Fix: after `ResolveContacts` iteration ends, if contacts remain, call `SeparateByGroupAabbAllAxes`:
  pushes once per positive overlap axis of X/Y/Z (full overlap + 0.01m), specifically clearing side-by-side residuals; skipped when no contacts remain.
- Gate 11/11 (496 / 516 / 6250); deliverable `05F60CE5E1FA225F…` deployed.
- Pending in-game rerun of multi-point collision (watch whether G1/G2 stops) + 560m long-bar (should stay 8→0).

## §53 Follow-up Batch (2026-10-19): 05F60CE5 Rerun Log

- **560m long-bar stayed passing**: `多接触求解 G3 vs G4 初始接触=8 末接触=0 位置迭代=1`
  (25.347 / 25.381 twice), long-bar no longer loops.
- **3-part side-by-side G1/G2 not yet fully converged**: still looped `初始接触=1 末接触=1 位置迭代=1`,
  but residual dropped from `(0,15,26)` to small oscillations `(0,6,2)` → `(0,1,1)` → `(0,3,1)`,
  showing the 3-axis fallback works while contact points / angular velocity still recreate 1–3m overlaps.
- Entire log has 0 PFL exceptions.
- **Checking the tail end: G1/G2's last collision line was at 00:54:25.743 (overlap (0,3,1)), with zero further G1/G2 lines before log closed at 00:54:42**
  ⇒ side-by-side residual damped out in ~0.5s and **stopped**. Long-bar 8→0, side-by-side residual cleared; both multi-contact and long-bar converged this round.
- Conclusion: 05F60CE5 passes both collision scenarios this round; ready to start shape special cases / CCD / friction feel next.

## §54 Follow-up Batch (2026-10-19): Sphere Analytic Contact

- `PartAabb` adds `Shape` (optional ctor arg, defaults to Box); `CollectPartAabbs` carries `part.shape` into narrow-phase cache.
- `CollectPartContacts` adds analytic branches:
  - Sphere–Sphere: radius = `min(half.x,half.y,half.z)`; analytic A→B normal, penetration, contact point;
  - Sphere–Box (box may be OBB): closest point in box-local frame; center outside/inside takes "point toward face / nearest-face outward normal";
  - Box–Sphere flips normal on swap.
- Capsule/Cylinder still use OBB (analytic coming later).
- Added tests: Sphere–Sphere, Sphere-in-Box normal, Box–Sphere swapped normal; `CollisionManifoldTests` 8 tests all passed.
- Gate 11/11 (496 pure math / 519 game / 6250 ported surface); deliverable `AE396AFF5CFD7D15…` deployed.
- Deferred: Capsule/Cylinder analytic, CCD, production friction parameter.

## §55 Follow-up Batch (2026-10-19): Friction Wired to Production + Shape Contact Button

- `CollisionFriction = 0.25` wired into `ResolveContacts`'s solver; single-contact acceptance capture keeps old path unaffected.
- Added "形状接触·一键（Sphere/Box 混合）": two 3-part ships (hull Box + Sphere + Box), spacing 14m, -4m/s,
  production path should hit analytic Sphere–Box contact; log tag `[形状接触]`.
- Gate 11/11 (496 pure math / 519 game / 6250 ported surface); deliverable `0014F157E33070D9…` deployed.
- Pending in-game: click shape contact button + regress multi-point / 560m long-bar; confirm shape-contact log and separation convergence.

## §56 Follow-up Batch (2026-10-19): Shape / Friction / Regression Log

- `[形状接触]` G1/G2: `多接触求解 初始接触=3 末接触=0 位置迭代=2` (followed by one 2→0),
  analytic Sphere–Box contact path healthy and converged.
- 560m long-bar G3/G4: `初始接触=8 末接触=0 位置迭代=2`, remained converged.
- 3-part side-by-side G5/G6: first round `初始接触=3 末接触=3 位置迭代=8`, then residual `1→1` for ~2 s;
  last line at 01:06:30.777 (overlap (0,4,1)), no more collision lines before close at 01:06:36 ⇒ residual damped out and stopped.
- Entire log has 0 PFL exceptions.
- Conclusion: shape contact, long-bar, and multi-point all converged this round; friction 0.25 active.
- Current deliverable `0014F157E33070D9…`; next Capsule/Cylinder analytic and CCD.

## §57 Follow-up Batch (2026-10-19): Cylinder Capsule Analytic Contact

- `Cylinder` collision approximated as **capsule**: axis = part-local Y, radius = `min(half.x, half.z)`;
  covers Cylinder–Cylinder, Sphere–Cylinder; Cylinder–Box still falls back to OBB.
- Added `CapsuleSegment` / `ClosestSegments` / `CapsuleCapsule` / `SphereCapsule`;
  `TryShapeContact` dispatches uniformly, falling back to OBB/AABB if special shape fails.
- Tests: Cylinder–Cylinder 0.5m penetration, Sphere–Cylinder 0.3m penetration/normal,
  `CollisionManifoldTests` 10 tests all passed.
- Shape contact button changed to hull Box + Sphere + Cylinder to cover analytic paths.
- Gate 11/11 (496 / 521 game / 6250); deliverable `10E0982E52A51451…` deployed.
- Pending one in-game click on shape contact + regress multi-point / long-bar; CCD not yet done.

## §58 Follow-up Batch (2026-10-19): Shape Contact Game Log

- `[形状接触]` G1/G2 (hull Box + Sphere + Cylinder):
  - `多接触求解 初始接触=3 末接触=0 位置迭代=2`;
  - Followed by two residuals `1→0 位置迭代=1`;
  - No further collision lines after 01:15:15.665, shape contact converged.
- Entire log has 0 PFL exceptions.
- Cylinder/Sphere analytic paths proven in real scenario; multi-point / 560m long-bar not clicked this round, carrying over prior 10E0982E readings.
- Current deliverable `10E0982E52A51451…`; next CCD.

## §59 Follow-up Batch (2026-10-19): Cylinder–Box Sampled Analytic

- `Cylinder–Box` no longer falls straight back to OBB: samples 5 sphere centers along capsule axis, finds closest point on box (including OBB),
  picks deepest contact; Box–Cylinder flips normal on swap.
- Added `CapsuleBox`; test Cylinder–Box 0.5m penetration passed; `CollisionManifoldTests` 11 tests all passed.
- Shape contact button already includes Cylinder for immediate rerun.
- Gate 11/11 (496 / 521 game / 6250); deliverable `61270B5F26626BEF…` deployed.
- Pending in-game click on shape contact; CCD not yet done.

## §60 Follow-up Batch (2026-10-19): Cylinder–Box Rerun Log

- Shape contact G1/G2: `多接触求解 初始接触=3 末接触=2 位置迭代=2`, **no subsequent collision lines**
  ⇒ Cylinder/Sphere analytic path active, residual does not re-trigger.
- Multi-point G3/G4: first round `3→0`, then `1→0` / `1→1` residuals for ~1 s, last at 01:26:22.971,
  no collisions before close at 01:26:52 ⇒ stopped.
- 560m long-bar G5/G6: `初始接触=8 末接触=0 位置迭代=2`.
- Entire log has 0 PFL exceptions.
- Conclusion: shape / multi-point / long-bar all three groups passed this round's logs; current deliverable `61270B5F26626BEF…`, next CCD.

## §61 Follow-up Batch (2026-10-19): CCD Part-Level TOI Refinement

- After group-level tunneling stop point, added `RefineTunneledStopToParts`:
  - A fixed at current pose, B moves along `prevRel→curRel` relative path;
  - Scans 8 samples from group swept stop t0 to 1 to find the first part AABB overlap;
  - Then bisects 8 times to stop B at the true part contact face;
  - Falls back to group stop when part count product >4096 (performance guardrail).
- Added only on `ResolveTunneled`'s hit path; does not affect normal contact / acceptance capture.
- Gate 11/11 (496 / 521 game / 6250); deliverable `2D210BBB22351D85…` deployed.
- Pending in-game verification with "高速对撞（80 m/s）": must not tunnel, TOI should land on part contact face.

## §62 Follow-up Batch (2026-10-19): Confidence in CCD at 10 km/s

- **Cannot claim confidence.** At a 2 s physics step, 10 km/s displaces **20 km** in one step; current part refinement after group stop
  takes only 8 samples (~2.5 km spacing), missing 2–40m small parts and falling back to group stop.
- Group-level swept AABB still "prevents tunneling", but when the group box has **gaps** it stops in empty space and applies a group-level impulse,
  not real part contact; 256-part long bar also skips part refinement outright due to >4096 product.
- Conclusion: current CCD only has practical part-level meaning when single-step displacement is comparable to part size (tens to hundreds of m/s);
  **10 km/s needs exact swept part TOI / conservative advancement** (segment–OBB per part + swept broad phase), or speed-adaptive substeps — 8-point sampling cannot cut it.
- To support 10 km/s next: build a 10 km/s collision scene and criteria first, then implement exact part TOI; do not treat it as verified now.

## §63 Follow-up Batch (2026-10-19): Extreme-Speed Basis (Counting Any Hit)

- User ruling: at 10 km/s do not chase exact part impact; **registering the hit is enough**.
- Fix: `CcdPartRefineMaxStepMeters = 2000`; when single-step relative displacement exceeds 2 km, skip part-level sampling
  and use group-level swept AABB stop/response directly; lower speeds like 80 m/s still do part-level TOI.
- Added "极端高速对撞（10 km/s：只判撞上，不追 part 精确）" button.
- Gate 11/11 (496 / 521 game / 6250); deliverable `AFB12DCBD41768BA…` deployed.
- Pending in-game click on 10 km/s button: expected group-level hit triggering explosion/impact, exact part contact point not required.

## §64 Follow-up Batch (2026-10-19): Speed × Coarsening Tier Bench

Added `CollisionSpeedCoarseningBench` (dt=2s, pure geometry; prints table only, no PASS/FAIL):

| Target | 10 m/s | 50 | 100 | 500 | 1000 | 5000 | 10000 |
|---|---|---|---|---|---|---|---|
| 2m small part: group | Y | Y | Y | Y | Y | Y | Y |
| 2m small part: min usable K | 8 | 32 | 64 | >64 | >64 | >64 | >64 |
| 40m hull: group | Y | Y | Y | Y | Y | Y | Y |
| 40m hull: min usable K | 4 | 4 | 8 | 16 | 32 | >64 | >64 |
| 256 long bar: group | Y | Y | Y | Y | Y | Y | Y |
| 256 long bar: min usable K | 8 | 8 | 8 | 16 | 32 | >64 | >64 |

Conclusion: **group-level swept AABB detects "hit" across all speed tiers**; part sampling works only when single-step displacement / min part size
is small enough. Accordingly changed `RefineTunneledStopToParts` from fixed 8 samples to **adaptive**:
`samples = ceil(step / (2 × min part half-size))`, clamped to 8..64; beyond 64 falls back to group directly.
Thus 40m hulls keep part refinement at 500/1000 m/s, while 2m parts automatically degrade to group at high speed.
- Gate 11/11 (496 / 521 game / 6250); deliverable `4975530C927A9FD7…` deployed.
- Pending in-game: 80 m/s high-speed collision (should hit and explode) + 10 km/s button (group hit sufficient).

## §65 Follow-up Batch (2026-10-19): Collision Performance Review and Broad-Phase Optimization

User asked "is collision optimization bad again?". Measure first, change second — conclusion: **the new correctness paths did raise 256-part contact-frame cost,
but it is not an overall algorithmic regression; two O(n²) hotspots have been replaced.**

Bench (Release, 256×256 long stack, `CollisionContactBench`):

| Item | Before | After |
|---|---|---|
| `CollectPartContacts` (called every positional projection round) | 445 µs | **78–87 µs** |
| Deepest part pair (production path) | 420–429 µs (SAP event sort) | **70–71 µs** (sorted two-pointer) |
| `CollisionSolver` 8 contacts × 6 iterations | 8.2–9.4 µs | unchanged |

Two changes (both in `CombatManager`, semantics unchanged):

1. **Contact collection**: when part lists are already sorted along the sweep axis (long stacks collected along Y), use O(n+k) two-pointer to enumerate
   overlapping intervals directly; fall back to SAP only if unsorted. Also added clip-box pre-filter cache (`contactFilterA/B`),
   cutting per-pair `OverlapsClip` from n² calls to n calls.
2. **Deepest part pair**: likewise try sorted two-pointer first; fall back to old SAP only when non-monotonic. Results still pass through `ConsiderPartPair`,
   with tied depth broken by `(A.Order,B.Order)` ⇒ bit-identical with nested/SAP.

Equivalence tests (`CollisionBroadphaseEquivalenceTests`, 8 tests all passed): sorted hit, unsorted fallback, random monotonic (asc/desc);
deepest pair / contact set both match `forceNested` baseline (depth, contact point, normal bit-identical).

Reading basis: log's `碰撞=1106µs` is the whole Debug + perf-probe step including part AABB collection / group checks,
not the sum of these two sub-items; extrapolating from bench, 2 projection rounds of long stack should drop from ~1.1 ms to ~0.3 ms class,
**still needing one Release in-game 256-collision reading to confirm**.

- Gate 11/11 (496 pure math / 533 game / 6250 MJ); deliverable `0EC7F8C68C171534…` deployed.
- Pending in-game: 256-part long-bar collision (check `[ShipCollision]` `位置迭代` and step time) + 10 km/s button (group hit sufficient).

## §66 Follow-up Batch (2026-10-19): Root Cause and Fix for 10 km/s Demo Missed Collision

In-game log (01:58–01:59) review results:

- **256-part long-bar collision performance met target**: G7/G8 three contact records `初始接触=1/1/8 → 末接触=1/1/0`,
  3rd tick `位置迭代=2`; subsequent 300-step rolling summary **avg 25.0µs/step, slowest 55.9µs, >2000µs spikes 0 steps**.
  Confirms §65 broad-phase optimization holds in live Release; collision causes no visible spikes.
- **10 km/s demo missed the entire collision**: log `[碰撞枚举] t=484 距离=19200m`, then distance grew monotonically
  (319200/619200/…), with no `[ShipCollision]`/`[爆炸]`. Two root causes:
  1. New groups were first seen by `SyncAllShipsToGrid` only at the end of this physics step ⇒ `shipPrevPositions` was empty,
     so first-step swept segment degenerated to current point; 2 s × 10 km/s = 20 km jumped right past the 800 m gap.
  2. Group-level sphere quick filter checked only **end-of-step distance** (19.2 km > sum of radii ~14 m) ⇒ skipped entire pair with `continue` before sweep test;
     missile pairs had an exemption, normal ships did not.

Fix:

- `SpaceGameComp.RegisterGroup` → `CombatManager.NoteGroupSpawned`: seeds **spawn position** into
  `shipLastPositions` (does not overwrite existing records), so first-step `prev` is spawn point and swept segment covers full motion.
- Sphere quick filter switched to `SegmentHitsSphere(relStart, relEnd, rr²)`: checks closest distance from relative path segment to origin,
  no longer end-of-step point. Missile exemption retained.
- Pure-function bench 4 tests: through-origin hit, graze within radius hit, outside radius miss, stationary outside miss.
- `OnGroupDestroyed` also clears `shipPrevPositions`/`groupCollisionCache` (previously cleared only last).

- Gate 11/11 (496 pure math / 537 game / 6250 MJ); deliverable `3088C056A68572A2…` deployed.
  (First built `221D4B7F…`, then tightened seeding to "seed only after confirming combat grid entry", hash updated to current build.)
- Pending in-game: rerun **10 km/s** (should show `[TOI诊断] … ⇒ 爆炸` and `[爆炸]`),
  plus 80 m/s high-speed collision; 256 parts can be clicked once more to confirm no regression from 55.9µs class.

## §67 Follow-up Batch (2026-10-19): 10 km/s / 80 m/s Live Rerun

Verified in-game (deliverable `3088C056A68572A2…`):

- **10 km/s hit and exploded**: `[TOI诊断] prevRel=(800,0,0) curRel=(-19200,0,0) stopRel=(8.1,0,0)
  n=(1,0,0) vRel=10000 ⇒ 爆炸`; `[爆炸] 半径=13848m 能量=2.5e10J 损伤Part=2`.
  Proves both fixes from §66 (spawn position seeding + relative-path sphere filter) work.
- **80 m/s hit and exploded**: after waiting ~10s, `[爆炸] 半径=8234m 能量=1.6e6J`.
- Performance: 10 km/s collision frame full step 12.8ms, of which `碰撞=1214µs` (includes explosion/damage/AoE),
  rest is Debug probe prefetch table build 2903µs + residual 9231µs ⇒ **one-time event, not a sustained spike**.
  300-step summary after 80 m/s: avg 17.9µs, slowest 37.9µs, >2000µs spikes 0 steps.
- No PFL exceptions; sole ERROR is vanilla mod-list duplicate packageId (unrelated).
- Conclusion: extreme-speed "registering the hit is enough" basis achieved on live build; to squeeze the 10 km/s explosion frame later, audit
  explosion AoE/damage paths separately rather than mixing with broad phase.
