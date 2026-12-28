> [English Translation](#english-translation)

# 最终计划与审议 · 2026-09-26

> **这是施工入口。** 证据、推演、以及每一条"为什么这么判"，在 `MJ-Port-Integration-Optimization-Plan-20260926.md`（§0–§18）。
> 本文件只放**能执行的东西**：目标与判据 · 八批工序 · 条目总表 · 裁决表 · 红线 · 审议。
> 上游台账仍是 `Performance-Optimization-Todo-20260909.md`（P26–P28 在那里）；本文件是它的 P29 之后的最终编排。

---

## 一、三级目标与各自的判据（**不能混用同一把尺**）

| 级 | 目标 | 判据 | 完成态 |
|---|---|---|---|
| **1** | **正确性** | ≥32 组场景下反复跑：无异常 · 无不确定行为 · 并行区守卫不触发 | 5 条竞态（R1–R5）归零 |
| **2** | **极致性能**（未知 N） | **随 N 的斜率**：每群每步成本有上界且不随 N 上升；**每群每步分配不随 N 上升** | 批 3/7 之后重测 |
| **3** | **完美统一** | §14.1 的 **12 条统一轴**（U-11 已撤回）全绿，U-13 除外 | 只剩 **U-4** 一条待裁定 |

### ⚠ 一个必须先补上的缺口：**目标 N 未定义 ⇒ 判据不可判定**

§15.1 的判据是"在目标 N 上每群每步成本有上界"，但**目标 N 至今没人定**。这正是本库禁止的"不可判定判据"。
**本文档给出默认值，可否决**：

- **目标 N = 256 组**（依据：一次齐射解离 = M 个 group，是本库主要的编队爆炸方式；20 艘舰队 + 几轮 16–32 枚齐射 ≈ 100–300）　✅ **2026-09-26 按默认执行**（用户未否决）；验收场景先铺 **64 组**作为采样点
- **验收线：256 组下每物理步 ≤ 2 ms（含引导），最慢步 ≤ 8 ms**
- 参照：今天实测约 **11 µs/群/步**（串行含引导）⇒ 256 组串行约 2.8 ms。并行后应显著低于验收线。

如果你心里的数不是 256，说一声；这个数一变，"极致性能"判据与批 3/7 的优先级都要跟着变。

---

## 二、八批工序（**每批 2–6 项、一个判据、做完停一次**）

| 批 | 内容 | 判据 | 依赖 |
|---|---|---|---|
| **0 准备** ✅ **已完成 2026-09-26**（含一次仪器返工，见 §六 审议） | 记基线 · ~~补 U-2 的 3 处静默窄化亲验~~ ✅（**实为 2 处**，§14.5b） · 定目标 N ✅（按默认 256） · **建 ≥32 组验收场景** ✅（`Base/Debug/SwarmScaleAcceptanceRunner.cs`） | 闸门 9 步全绿 · **544 警告 = 基线** · 纯 231 · 集成 119 · 移植 6193 · DLL 经两次仪器修正：`AA56D1AB…` → `A373E55B…` → **`07DD35320B1FF886…`** · 已部署 · ✅ **游戏内 PASS**（见下行） | — |
| **1 减法** ✅ **已完成（D1–D9；D10 改判为登记）** | **D1–D4 ✅** 删空目录 · 删 `OrbitView.CircularOrbitSpeed/CircularOrbitPeriod`（第二份周期权威）· 删 `OrbitMath.GetPeriapsisPosition/GetApoapsisPosition` · 删 `SpaceMapComp.linkedPartId`（只写字段）　**D9 ✅** 改 3 条错注释（`OrbitAdapter:139-140` 过期的「传播有问题」 · `:290` 指向零调用者的 `CwRendezvousCore` · `已弃置/README.md` 的假命题）+ 交接 §1 过期表**标废**（不删，留证据）+ 移植面 README 的『逐字不变式』**改写为 T-A/T-B/T-C 三档 + 已改清单**　**D6 ✅** `OrbitMath` 7 个 `mu` 改非可选 ⇒ **编译器列出 4 处漏传**，全是活缺陷：`SVM:258`（绕月编队**轨道线**用地球 GM）· `SVM:786`（绕月编队 **Pe/Ap 标记**用地球 GM）· `SpaceGameComp:2858/2859`（BLOCKED 诊断两处）　**D7 ✅** 传播族**薄化**（**不是删除**）· **D8 ✅** 系锚点与 3 处手搓收口　**D5 ✅** 16 文件摘出 mod 编译 ⇒ **DLL 1,078,784 → 1,034,752 字节（−44,032，−4.1%）**、移植面 6201 仍全绿 · **D10 ⛔ 改判**：四个候选**全都有调用者** ⇒ **不满足 V1（零调用点）** ⇒ 移到登记（S5 裁汰 + `RendezvousPlanner` 窗口能力决策） | **判据**：D1–D4 V1 五项 grep 全零；D6 编译器**零残留**；**闸门 9 步全绿 · 544 警告 = 基线 · 231/119/6201** · 已部署 · ✅ **游戏内 PASS**（D5 的**决定性证据**：`TypeLoadException`/`MissingMethodException` **零次** + 游戏正常退出） | 批 0 |
| **0+1 游戏内回归** ✅ **PASS（2026-09-26 21:41 会话）** | 用户游戏内跑完清单后读日志 | 自证 `DLL 构建时间=21:33:10` ⇒ **被测代码确是新构建** · **零 `TypeLoadException`/`MissingMethodException`** · 无崩溃标记 · **规模验收 PASS**（判据 11 / 未过 3 = 三条 UNCHECKED 登记）· **R1 直接判据 = 0** · 步数自检 30/30/30 · 三轮 64/64/64 · **一键测试（全覆盖）总 17 / 失败 0** · **一键验收 8 阶段：硬指标全 0 + 影子校验 mismatch/miss 共 0** · 适配层/计划编辑器/星座/撞击/降落全 PASS · `[步耗时] 平均=347.7µs/步 最慢=771.3µs`（24 组）⇒ **无性能回归** · ⚠ 两条**既有的排期事项**：**详细日志开关被刷到 2.4MB**（`[炮塔出膛]`116 行 + `[弹群接触]`反复刷 ⇒ 损坏**唯一的人读取证通道** ⇒ 应提 S6 优先级）· 退出时 `Failed Allocations` dump **是既有现象**（与 `Player-prev.log` 对照：同量级而那个会话没跑重场景）· ⏳ **可视项 C/D 待用户眼睛**（D6 绕月轨道线形状 / D8 切月球视图） | — |
| **2 正确性** ✅ **收口（09-27）· 已部署 `D5249054…`（09:24）· 四条主判据全绿 + 一条登记不再追** | **2a** 判据面 · **2b** 守卫 · **2c** R3+R4 · **2d** R2 · **2e** R7/R8 · **2f** R5 · **2g** R6 · 读数诚实性 3 处 · 组件引用预热（首跑假红已消） | **✅ 四条主判据（均游戏内实测）**：① `AggregateException` **90 → 0**（栈名 `PerfProbe.SliceBuffer`；其后果是**整个物理步被放弃**，不只是"探针记不准"）；② 每 10 s 窗口被诊断的燃烧组 **1/64 → 64/64**（R3 的真身是**逻辑错**：全局节流判据写在每组循环里，第一个组把它推走 ⇒ 其余静默跳过）；③ `共享写增量 = 0`（R2/R3/R7/R8 全清）；④ `全局查找增量` 稳态 **0**（R5 三条路径收口，缓存命中率 `514965:54`）· **⏳ 登记一条（按裁定不再追）**：变体 B 偶发**指纹不一致** ⇒ 逐步指纹定位到**某一步某一个组的 `remainingBurnDV` 差 3.3312e-6 m/s**（双峰、出现后持续）。**离线量化**：Δ(aFull) 相对 **2.12e-7** ⇒ 若源于质量则 **Δm ≈ 0.0159 kg = 2.04 个 float ULP @ 75 t**；**最终位置影响 1.7e-5 m / 5.5e6 m = 相对 3.09e-12（物理上无意义）**。**已排除（逐行读码）**：绝对量进哈希（已换无量纲 `burnDiagRuns`）· 时间档/子步（三轮相同）· `CollectSystemSources`/`kept` 残留（每次 `Clear`）· `BodySampleCache`（不可变样本 + 单次引用赋值 + `tick` 逐位命中）· 实体惰性 stats 缓存（运行期不置脏）· `InvalidatePropulsion`（只有构造期/读档调用）· 单实体组的 HashSet 求和顺序（无影响）。**仪器已就位**：逐步指纹（每个物理时刻变化点一采样 + 第 0 号铺场样本）· 定位报**该组全部不同列**（含 `ΣF`/`Σṁ`/`mass`/`burnLastCmdDv`）· 猎捕模式（连跑到抓到为止，抓到即停）⇒ **下次任何人跑这个场景，红了会自动点名到输入**。**⚠ 纪律（已入记忆）**：为这条连让用户跑了 6 轮（其中 2 轮被中途关游戏）⇒ **每轮至多一次运行请求且须说明为何能定案 · 连续 2 轮未定案即转"登记 + 离线" · 追根因前先量化相对量级（< 1e-9 且不改物理结论者登记不追）** · **✅ 用户裁定（2026-09-27）四条已办**：① 判据**改有界容差**（`FingerprintRelTol = 1e-9`；逐位相同降为**登记读数**）——界的论证：实测最大偏差 3.1e-12，界有 ≥5 个数量级余量；而 R1 那类故障（整步没算）是**公里级** ⇒ **不是放水**；② 批 0–2 **暂不提交、已备份** ⇒ `_backups/20260927-0940-pre-batch3-D5249054886F9D4E/`（Source + tools + DLL + SHA256 + 说明）；③ `RendezvousPlanner` **不留**：归档到 `Source/Deprecated/`（文件头写明解锁前提）+ 删调试页签入口 + 删渲染侧预览块（5 处引用）⇒ **警告 544 → 538**（正是那个 751 行文件带的 6 条）⇒ 闸门全绿；④ `SVM:689` 已解释（发射点标记"画在哪个天体上"的判断：拿 `ViewFrame.RootPlanetId` 比，而发射点可在非根天体 ⇒ 显示层面）；⚠ 并纠正一处旧记载：`UseNewRendezvousLaw` 复选框**不是"死代码复活开关"** —— 关掉它是回退到**另一条仍在用的路径**（`rendezvousIsApproach` 与跨天体默认就走它）⇒ 属**行为选择**，**本次未动**，留待裁 | 批 1 |
| **3 快赢** ✅ **完工（3a–3h）· 已部署 `CA15B9C6…`（09-28 00:02）** | **3a `E1■`**（两个窄化算子改 explicit；**清单只有 5 处** ⇒ 批 5 风险下调）· **3b `P45`**（`GetEntityIds()` 具体类型 ⇒ 60 处调用零改动）· **3c `P51`**（`TickDifferenceSync` 保序分组 O(T²)→O(T)）· **3d `P32`**（`GetAllBodies`/`GetPlanets` 建一次）· **3e `P52`**（三处每帧分配）· **3f `P49`**（对筛漏斗三读数已装，**修法待探针开着的重场景一次跑**）· **3g `S-b` 划掉**（`FULL_SWEEP_INTERVAL=600` 早已实现）· **3h ⭐ `S-a`（两次交付：先消 N×，再消拷贝）** —— ① 预取：每 (系统,tick) 建一次（实测 `3840 用上 / 30 预取 = 128/张` = 组数 ✓）；② 收尾：**把共享表当只读入参传下去（零拷贝）**，而非别名进 `scratch.own`（后者会让退回路径写坏共享表 ✗）；`GravityScratch.all` → `own`（语义收窄为"退回落地处"）· **`N 扫描`仪表**（用户提议：8/16/32/64/128 组 ⇒ 斜率才是"N 未知"要的答案；跨 32 = 顺序/并行天然 A/B）　**划掉的（各有据）**：`P46`（前提不成立）· `P47`（已被 R5 覆盖）· `P48`（量化后不做） | **⭐ 前后对照（同场景、探针关、生产口径）**：`解析源表` **6.58 → 1.72µs/步**（占整步 10% → **2.7%**，×3.8）· `建表段`@N128 **65.83 → 17.19µs/步**（×3.8）· `引力段每群`@N128 **0.76 → 0.20µs**（×3.8）· `预取建表` 0.37 → 0.36µs/步（30 段，与 N 无关 ✓）· **正对照 `用上 3840 / 退回 0` 两轮不变** ✓ ⇒ **`引力段每群` 在 N=16..128 间几乎不动（0.20–0.22µs）= 每群每步的引力开销与 N 无关** ✓✓ · **N 扫描判据 PASS**：`N32→N128 每群每步比值 0.64×（≤1.5）`（实测 N8=53.04 / N16=7.51 / N32=7.46 / N64=5.50 / N128=4.75µs）· `Gen0` 0–1 · **本轮补**：N 扫描原先**没报 G1 不变量**（≥32 组档走进并行区却只说斜率 ✗ 实测发现）⇒ 已加"零共享写 / 零全局查找"两条判据 | 批 2 |
| **⚠ 事故与补丁（2026-09-27 10:26，静态初始化顺序）** | 批 2 收尾装「有界容差」时，我把 `SwarmScaleAcceptanceRunner.FieldExact = FieldNames.Select(...)` 写在了 `FieldNames` **之前** ⇒ 静态字段初值化按**文本顺序**执行 ⇒ 轮到它时 `FieldNames` 仍是 null ⇒ `ArgumentNullException` ⇒ **整个类型的静态构造抛 `TypeInitializationException`** ⇒ **一进游戏满屏红字**（调试页签每建一次节点再抛一次，日志 200 个错误块）。**带病期 = 09:33 → 10:28 共 6 次部署**（用户 09:33 后第一次进游戏才撞上）· **修复**：`FieldNames` 移到前面（179 行 → `FieldExact` 212 行），已部署 `AD2AEFA2…` | **⭐ 闸门盲区（已补仪器）**：编译器管不了静态序（运行期语义）· 既有测试**不碰这些调试跑批器** ⇒ **9 步全绿 + 警告 = 基线也照样漏** ⇒ 新增 `Source/PioneerFramework.Tests/StaticInitTouchTests.cs`：按名字筛「调试/探针一族」，用 `RuntimeHelpers.RunClassConstructor` **强制跑一遍静态构造** ⇒ 谁在里面抛，测试当场红（集成用例 119 → **120**）。⚠ 该测试第一版自己就抛 NRE（有些类型 `Namespace == null`）——**被它自己的失败抓住**，正说明这类自检有效；边界写明：只证明「静态初始化不抛」，不证明逻辑对 | — |
| **4 极轴统一 +Y** 🔄 **进行中：P1 ✅（2026-09-28）** | **方案 = 证据文档 §13**（`MJ-Port-Integration-Optimization-Plan-20260926.md`：13.2 施工清单 A/B/C 类 · 13.3 测试迁移成本实测 · 13.4 逐步判据 · 13.5 翻转修不了的那处 · 13.6 与 §12 的先后）· **还原点**：`_backups/20260928-0010-pre-P1-pole-flip-…/`（含回撤说明）· **开工前核实**：`MechJebLib` 与上游 `D:\tmp\MechJeb2\MechJebLib` **逐文件 diff 一致**（README 的"已改清单"为空 ✓）、文档给的**行号逐条命中原位** ✓ **P1 ✅** = `V3.northpole` `(0,0,1)→(0,1,0)` + `Astro` **A 类 8 处**换元（`HunitFromKeplerian`/`EvecFromKeplerian`/`IncFromStateVectors`/`RhatFromLatLng`/`LatitudeFromBCI`/`ECIToENU`/`ENUToECI`；`Maneuvers\Simple.cs:135` 用 `northpole` ⇒ 自动跟随 ✓）· **B 类四处与那 6 个 NED 常量一律未碰** ✓ | **P1 判据（形状）✅**：编译 0 错 · **移植 145 失败 / 6201**（6056 过）⇒ 与 §13 预测**逐条对上**：`LambertTests` **127**（= §13.3 点名 `IzzoTests.cs:56` 的 `prograde = Cross.z≥0`，「不改则 250 种子约一半失败」⇒ 实测 **127/250 = 50.8%** ✓✓ **定量吻合**）· `MathsTests` 4 · `ManeuversTests` 3 · `Primitives` **1 = `ConstantDirectionalVectorTests.NorthPoleVector`**（§13.6 点名的那个 ✓）· **P2 的金丝雀仍绿** ✓（`KeplerianFromStateVectorsTests` 501 条未出现在失败里 ⇒ 正确，B1 还没动）· **⚠⚠ 本步发现一个判据缺口（已登记）**：**P1 之后宿主侧 `纯 231/231` + `集成 120/120` 全绿** ⇒ 但那**不代表宿主是对的**——两个自研套件都**不覆盖"绝对极轴语义"**（它们查的是往返/数值口径，而 `AdapterToGameWorld(GameWorldToAdapter(x)) = x` 是自逆的 ⇒ 转一圈照样对 ✗）⇒ **P4 之后宿主侧的正确性没有自动判据** ⇒ P4 必须靠 ①`GameWorldToAdapter` 恒等的**结构判据**（读码/编译期）②**游戏内那几项**（绕月轨道线 / 切月球视图 / 落点换算 / 交会），并写进 P4 的判据栏（原表只写了"上游用例不减"，那只管移植面 ✗）· **部署：未变**（repo = game = `CA15B9C6…` ✓ P1 按计划是红的 ⇒ 不许部署 ✓）　**P2 ✅（2026-09-28）= B1 春分点块**（`KeplerianFromStateVectors` 的 5 处，按 §13.2 的明确指令：`i`/`d` 极轴分量 2→1 · `q` **变号换分量** `-hhat[1] → +hhat[2]` · `fhat`/`ghat` 按 `(F0,F1,F2)→(F0,F2,−F1)` 重排）　**⭐⭐ P2 的判据被我换掉了（记录偏离）**：文档写的"501 条往返回绿"**实测不可达** ✗ —— 那 501 条是**往返**（`elements→state→elements`），而反向 `StateVectorsFromKeplerian` 走 **B2（还没修）** ⇒ 翻一半必然红；**而且往返对"配对错误"本来就盲**（实测：P1 后它照样绿 ✓）。⇒ 换成**更强的判据**：`MechJebLibTest/FunctionsTests/PoleFlipDiscriminatorTests.cs`（新文件）取 §13.2 点名的**非退化判别例**`lan=0, inc=30°, argp=0`（赤道轨道判不了——`i=0/180°` 时 `lan` 本来就没定义，π/2/0 都只是约定），几何**手推成常量**、**不调用任何未修的帮手** ⇒ 与实现独立（自检不得与实现同错）。　**⭐⭐ 并且验证了"这台仪器能判错"**：把文档说的**"裸换分量"错版**打进去 ⇒ 金丝雀**当场报错**（`ecc` 0.5 → 0.4744 ✗）⇒ 还原后 PASS ✓✓ 所以 B1 是**被验证过**的，不是"测试恰好通过"。⚠ 与文档的细节出入（记录）：文档预告签名 `lan=π`，实测**第一处失败是 `ecc`** ⇒ 裸换分量错得更多（几何量就散了）。　**当前整体套件红 = 1683 失败 / 6201**（P1 时 145）⇒ 这是"翻了一半"的**必然**（B2/B3/B4 + 宿主侧 + 测试字面量都在后面）⇒ **未部署**（repo = game = `CA15B9C6…` 未变 ✓ 按计划批内不许部署）。　**P3 = B2**（`PerifocalToECIMatrix`：新轴下 3-1-3 乘积**再右乘 `M⁻¹`**）**· B3**（`LongitudeFromBCI`：`Atan2(r.y,r.x) → Atan2(-r.z,r.x)`）**· B4**（`cart2sph/sph2cart` 死代码可删）**+ 测试字面量换元（~57 条，期望值原样保留）****+ `IzzoTests.cs:56` 的 `prograde` 判向改用 `northpole`**（不改则 ~一半种子失败 ⇒ 实测 P1 后正是 127/250 ✓）　**P3 🔄 代码侧三处已落（2026-09-28）**：**B3 ✅**（`LongitudeFromBCI`：`Atan2(r.y,r.x) → Atan2(-r.z,r.x)` —— 方位基准 `+ŷ → −ẑ`）· **Izzo 判向 ✅**（`Cross(r0,v0).z >= 0` → `V3.Dot(Cross(r0,v0), V3.northpole) >= 0`，不写死分量）· **B2 ✅（换掉了文档的形态，有实测依据）**：文档给的是"新轴 3-1-3 再右乘 `M⁻¹`" —— **实测差一个符号**（第一列恰好取负：`Expected [-0.76,+0.48,-0.44] vs Actual [+0.76,-0.48,+0.44]`）⇒ **改由"按基矢构造"**（`ẑ→ĥ` 的 `FromToRotation`，再绕 `ĥ` 把 `x̂` 旋到 `ê` ⇒ `ŷ` 自动落到 `q̂ = ĥ×ê`）—— 即"**矩阵就是基**"的唯一定义式，纯几何、不猜符号 ✓ **B4 ⛔ 改判为"登记"**（文档说 `cart2sph/sph2cart` 是死代码可删 —— 实测**只被它们自己的测试用**⇒ 删就**掉移植条数** ✗ 违反批判据 ⇒ 保留 + 登记：它们是**唯二还带旧极轴语义**的自洽孤岛（零生产调用者））· **P3 的仪器（新增 6 条，条数 6201 → 6207 ✓ 不减）**：`PoleFlipDiscriminatorTests.cs` = **B1 的 2 条判别例**（`lan=0/60°, inc=30°`，非退化才判得了；赤道轨道 `i=0/180°` 时 `lan` 本无定义）+ **B2 的 4 条基矢比对**（初等几何手推 `ĥ/ê/q̂`，**不碰实现任何公式**，含 `argp≠0`/`lan≠0`/一般位置）· **⭐ 且验证了仪器能判错**：B1 打入"裸换分量"错版 ⇒ 当场报错（`ecc` 0.5→0.4744）· B2 用文档形态 ⇒ 第一列取负被抓 ✓ **读数**：失败 **1683 → 39**（`501 条要素往返 = B1+B2 的集成判据，现 501/501 全绿** ✓✓）；剩余 39 条 = **测试字面量换元**那类（`MathsTests.FunctionsTests` 4 + `ManeuversTests.Simple` 3 + …）　⏭ **下一步 = 把剩余 39 条的输入字面量按 `(x,y,z)→(x,z,−y)` 换元**（期望值原样保留；**赤道退化那几条**的 `lan` 期望属"约定"，要单独判 + 注明）⇒ 三个工程全绿 ⇒ **P4** | 批 3 |
| **5 类型统一** ✅ **完工（2026-09-28）· 已部署 `459F7E2B…`** | **U1′**：6 个 **NED 船体常量**改名 `up/down/…` → **`bodyUp/bodyDown/bodyLeft/bodyRight/bodyForward/bodyBack`**（**值一个都没动**；**139 处 / 10 文件** = 9 个上游测试 + `Q3.cs`）—— §13.6 的原判（改我们的世界轴常量）**已作废**：极轴翻完 `DVector3.up=(0,1,0)` 本来就对，改的是"名字在说谎"的那一边。**U2+U3 合并为一步**（见下"偏离"）：删 `ThirdParty/MechJebLib/Primitives/V3.cs`，其 ~55 成员**逐字并入** `Base/Core/DVector3.cs`，**4 个分歧成员采用上游语义**（`Equals` 的 NaN 判相等 · `ToString` 的 `[G17]`+`IFormattable`+不变文化 · `normalized` 的 NaN→zero · `Normalize()` 的 NaN→zero+赋值 `this`）；新增 `_PFL/GlobalAlias.cs`（`global using V3 = PioneerFramework.DVector3;`，**本目录唯一非上游文件**）；`MechJebLibTest` LangVersion **8 → 12**（`global using` 要 C# ≥ 10）。**U4**：两个**恒等转换函数**（`OrbitView` 那一对 + `OrbitAdapter` 两个转发）连同**全部调用点**删除 —— 宿主 39 处 + 两个测试工程 27 处 + 本地助手 8 处；**顺带退役** `DVector3Extensions.cs`（零调用者、成员已被类型覆盖 ⇒ J2 第二份权威）到 `Source/Deprecated/`。**登记**：三份 README（移植面已改清单 / `MechJebLibTest` / `已弃置` 台账）+ 4 处过期注释（`OrbitView` 头、`OrbitAdapter`、`PlanNode`、`OrbitMath` 的 using 注释） | **闸门 9 步全绿**：0 错 · **540 警告 = 基线**（无新增）· 纯 **231** · 集成 **120** · 移植 **6207 全绿（用例不减）** · 配置 · 资源 7 · 两次字节一致 · 交付 DLL 哈希一致 · **已部署**。**机械判据**：① `git grep -nE "\bToV3\b\|\\bToD\b" -- '*.cs'` = **0**（含归档）② 双精度三矢量**类型定义只剩 1 处**（`DVector3`）③ `V3.(up\|down\|…)` 残留 **0** / 新名 **139** ④ `V3.cs` 已不存在。**还原点**：`_backups/20260928-post-batch5-type-merge-459f7e2b1fc681fa/`（含 `Source/` 全树 + DLL + 哈希 + `说明.md`） | 批 4 |
| ⚠ **批5 两处偏离（登记）** | ① **U2 与 U3 合并成一步**：`M3`/`Q3` 的构造与运算符**以 `V3` 为形参类型**，而搬进来的 `Slerp`/`Outer` 要调它们 ⇒ **半步不可编译**（§12.2 分两步只为判据粒度）⇒ 合步执行、一次闸门。② **顺带退役 `DVector3Extensions.cs`**（计划稿未列）：它是"DVector3 ↔ V3"补齐件，统一后 5 个成员全由 `DVector3` 提供 ⇒ 第二份权威且零调用者 | 两处都是"合并的自然推论"，**无数值变化**；已在快照 `说明.md` 与移植面 README 登记 | — |
| **6 歧义消除** ✅ **S1 完成（09-30）· S2 完成（09-30）· S3 完成（09-30）** | S1 命名 ✅（221→175 个标识符 / 1482→1210 处；审计三件全绿）→ S2 封边界 ✅（**跨系只经两个口**：进 `FromGameStateVectors` / 出 `GameFrameStateAtUT`；25 处直调改写；`OrbitAdapter.StateAtUT` 删除）→ S3 类型承载 ✅（**系载体** `SystemVec3`/`BodyVec3`/`FrameConvert`；`ProjectileInstance` 五字段 + `OrbitState.positionSystem/velocitySystem` **迁移 109→0 后拆桥**；`positionBody/velocityBody` **滞后副本删除**（现算属性，改值 ≤ 一步、游戏内绕月档复核 PASS）；S3 期间**零新警告**、每次收工闸门全绿） | §14.1 各轴逐条 grep 到零 / 编译器报错；**新增闸门第 11 步 `check-frame-crossing.ps1`**（手写换系 0 · 未迁移读点棘轮 0 · 绝对系只准显示层 · 载体登记表）；DLL `49357A09…` · 纯 207 / 集成 120 / 移植 6214 | 批 5 |
| **7 多核扩展** ✅ **完成（09-30）：#1–#6 全做** | 统一调度原语 ✅ → **#1 ✅ 4.03×**（TwoImpulse 12 起点）· **#2 ✅ 4.24×**（阶梯规划本拍预取，指纹校验+可回退）· **#3 ✅**（`BurnArc` 7 档扫描 **6.389 ms** ⇒ 并行；**不嵌套**：外层并行时串行）· **#4 ✅ 3.85×**（θ 粗扫 180 方向）· **#5 ✅ 1.77×**（360 格恢复网格；委托只在串行相位调）· **#6 ✅**（战斗插值缓存批量化 + 清死代码） | 每条的**确定性归约**判据 + 尖峰读数下降；六项统一 = **并行/串行逐位相同**（+ 加速比/成本读数）· 闸门 11/11 · 纯 213 / 移植 **6221** | 批 2 + 批 5 |
| **旁路** | **性能去重与开关**（P26+N2 · P28 · P29 · P30 · P31 · P33 · P34 · P35 · P36 · P37 · P38 · P39 · P40 · P41 · P42 · P43 · P44 · P53 · P54）+ **渲染批绘制（§18.5）** | 逐条：逐位差分 + 同场景读数；渲染侧：**draw call 计数** + `[帧耗时]` | 不与上面冲突，可任意插入 |

**为什么"减法"最先**：删掉的每一份都是后面改动要绕开的东西；"先删干净再改"是本库既有纪律。
**为什么"正确性"先于"统一/扩展"**：R1–R5 便宜、独立，而且**不修它们，≥32 组场景的读数就不可信**。
**为什么"极轴"先于"类型"**：翻完之后 `GameWorldToAdapter` 是恒等 ⇒ 类型统一不再需要保住"换系语义"（§13.6）。

---

## 三、条目总表（去重后的唯一清单）

### 正确性（**只在 ≥32 组时暴露**——这是"未知 N"会踩的雷）

> ⭐⭐ **2026-09-26 开工审计（本批真正的第一步）**：原表只列了 R2/R3/R4/R5 四处，**逐行读 `ComputeGroupPhysics`
> 的调用树 + 一个独立子代理各自枚举，结果一致**：并行区内可达的**共享写有 9 类**。分档判据（这一分档就是修法的选择依据）：
> **① 聚合量（可交换／可结合）⇒ 原子化；② 决策量（读-改-写当节流/开关）⇒ 判据去共享或搬出；③ 共享容器 ⇒ 搬出并行区。**
> 另有两处**子代理报成共享而我复查后否掉**的（记下来，免得下次再"发现"一次）：`PerfProbe.Agg*` 与
> `CelestialBodyManager` 的体位置采样 —— 它们只被 `UpdateCombatInterpolation`/`RebuildAllCombatCaches` 调用，
> **都在主线程**（`RebuildCombatCache` 零个并行调用者）。

**2a（判据面）✅ 2026-09-26**：`SwarmScaleAcceptanceRunner` 从 1 个变体扩成 2 个，**默认那个的物理半张指纹
被查出是"tick 的函数"**（`EnterCircularOrbit` ⇒ 位置由 `GetCircularPositionAtTick` 解析给出 ⇒ 按构造必然逐轮相同）
⇒ 新变体 B「非圆轨（三阶泰勒真积分）+ 全群同时点火」补上两样：
**① 位置/速度依赖积分结果 ⇒ 丢掉一步 = 永久位置差 ⇒ 判据从"偶尔抓得到"变成"必然抓得到"**；
**② `HasActiveBurn` 每步为真 ⇒ R3/R4/R7/R8 的判据面真的被走到**。
两个变体各自一条验收结论（名字里带变体），**都带正对照**（"燃烧路径被走到"+"真的出了推力"两条，
**拿不到证据就 `Unchecked` 并 `return`，不宣称 PASS** —— `Kind.Coverage` 的失败不进 `HasFailure`，
写成 coverage 等于正对照不设防，已在码里注明）。

| ID | 动作 | 判据 |
|---|---|---|
| ~~**R1**~~ ✅ **已复现并已修（2026-09-26）** | **预暖**（进并行区前、单线程，对每个可动组的 `CelestialBodyId` 调一次 `GetSystemMembers`）——刻意**不加「已预暖集合」**（那会多一个「缓存清了它没清」的失效点） | **§15.2 的读数**：并行区内**零未命中**（`CelestialBodyManager.DebugSystemMembersMisses` 增量 = 0，已接进「规模验收」判定）。⚠ **指纹判据对这类竞态只是偶尔抓得到，直接判据才是必须的** |
| **R2** | `PerfProbe.SliceBuffer`（**2 个静态 Dictionary + 3 个计数**）与 `SliceAlias`（计数）的记账**挪到并行区之外**——它是"group→buffer 映射"的不变式，**与并行无关**，故放在**进并行区之前**单线程扫一遍（失败在破坏发生之前） | `SliceBufferShared`/`Mismatch("切片缓冲")` = 0；**且 `SliceBufferChecks` 增量与改前逐位相同**（语义不许漂） |
| **R3** | `BurnDiagNextTick` 的**读-改-写**（静态节流）移出并行体（随 R4 一起搬 ⇒ 主线程独占读写） | 静态节流单线程；**同一个燃烧窗口里"哪些组被诊断"逐轮相同**（变体 B 指纹的 `burnDiagTick` 字段显形） |
| **R4** | **`[燃烧·诊断]` 整块搬到主线程结果应用循环的顶部**（采样点不变：并行体不写 `CurrentOrbit`，主循环在它之后才写 `group.*` ⇒ 读到的值与并行体当时逐位相同）⇒ 并行体内 **8 处 `Log.Message`** 全部回主线程 | `git grep "Log\\."` 在并行体区间归零；诊断读数与改前逐字一致 |
| **R5** | `GetBodyWorldOffset`/`GetBodyWorldVelOffset` 加 `CelestialBodyManager` 形参（**引用本来就在手上**）**——审计发现同一病还有两条**：`SpaceEntity.GetLinkedMapComp`（`Current.Game.GetComponent<SpaceGameComp>()`，每组每步 1 次 + `Find.Maps` 线性扫）与 `GetCentralBodyOffset/Velocity`（`GetComponent<CelestialBodyManager>()`，每组每步 2 次） | 并行区内 `GetComponent<...>` 归零；`CompRefHit` 上升 |
| **R6** | `Gooding` 三个 public static 计数器改原子（当前**不可达**并行区 ⇒ 为批 7 的并行规划预留）**——审计证实这一点**：`Gooding.Solve` 只有两处调用者（`SpaceGameComp:3129/3457`，制导、主线程） | 纯测试 `GoodingTests` 的三处计数断言仍绿；`DebugSeriesCapHits` 恒 0 |
| **R7** ⭐ 新增 | **引力探针**（审计查出，原表没有）：`PerfProbe.ShouldProbeGravity` 是**决策量**（`(++counter & 63)==0`，多线程下"哪组被采样"不确定 ⇒ 采样集逐轮漂）⇒ 改成**确定性判据**（不依赖共享计数）；`GravityRootDomain`/`GravitySubBodyDomain` 的计数与 **6 个静态 double（含 min/max）** 是**聚合量** ⇒ 原子化（min/max 用 CAS，本身就是可交换的） | 变体 B 三轮指纹逐位相同；`[验收] 引力场` 读数与改前同量级；`Mismatch("引力场…")` = 0 |
| **R8** ⭐ 新增 | **体位置探针**（审计查出）：`NoteBodyPosHit/Miss`、`NoteBodyLocalPosHit/Miss` 计数 + `BodyLocalShadow`（计数 + 真不一致时才 `Log.Error`）——可达路径是 `GetBodyLocalPosition ← AccumulateToRoot ← CollectSystemSources`，**确在并行体内** | 同上（计数原子化；真异常时的日志错序**接受**，登记为已知） |
| **R9** ⭐ 新增 | `BodySampleCache.Store` 的槽位写**按设计是"引用赋值 + 同 tick 幂等"**（2026-09-14 已因值类型元组撕裂而改成引用语义）⇒ **不修**，但**登记**：它只在"同一个 body 槽被两组同时写同一 tick"时发生，值相同 ⇒ 无害；**前提是 `EnsureCapacity`/`Reset` 不在并行区内跑**（那两条只在 `EnsureInitialized` 里，已由 R1 的预暖拉到主线程） | 登记 + 由 G1 守卫兜住（若 `Store` 走了 `EnsureCapacity` 就炸） |
| **G1** | **并行区守卫**（原语复用既有 `SpaceGameComp.ParallelPhysicsInProgress`，不再另立 `[ThreadStatic]`）：在所有已知共享写路径断言"不在并行区相位里"，**并配一个正对照自检按钮**（故意在并行区内写一次 ⇒ 守卫必须报出来）。**没有正对照的守卫 = 无法区分"守卫正常"与"守卫根本不生效"** | 变体 B 期间守卫计数 = 0；**正对照必须 > 0**（同一次游戏内会话里两句一起看） |
| **G2** | 台账第 22 条**扩写**为"并行区零分配 **+ 零共享写**"，并把上面的**三分档**写进去（不写分档，下次还会把聚合量当决策量修） | 文档改动 |

### 减法（删除 / 摘出交付物 / 编译器强制）

| ID | 动作 | 判据 |
|---|---|---|
| **D1** | 删空目录 `Base/MechJebLib/` | 目录消失 |
| **D2** | 删 `OrbitView.CircularOrbitSpeed/CircularOrbitPeriod`（**第二份周期权威**、0 调用者） | grep 到零 |
| **D3** | 删 `OrbitMath.GetPeriapsisPosition/GetApoapsisPosition`（0 调用者） | grep 到零 |
| **D4** | 删 `SpaceMapComp.linkedPartId`（**只写字段**，唯一读者是一行调试日志） | grep 到零 |
| **D5** | **16 个"游戏里从不执行"的文件从 mod 编译摘除**（`ODE/`×9 + `IInterpolant` + `Farnocchia` + `Bisection` + `Newton` + `Vec` + `VecOps` + `ObjectPool`）——仓库保留、两个测试工程各自独立重编 | 三个工程全编过 + **6193 全绿**；⚠ **同批重生成提交的 DLL + 同步 CI 哈希** |
| **D6** | `OrbitMath` 的 `mu` **改非可选**（编译器逐一列出漏传点） | 编译器把每个漏传点列出来；其中 **`SVM:258` 绕月画轨道线用了地球 GM** 是活缺陷 |
| **D7** | 删 `OrbitMath` 的传播族，22 个调用点改调 `OrbitView` | `git grep` 归零；逐位差分 |
| **D8** | `ViewFrame.RootPlanetId` 收口到 `CelestialBodyManager.GetRootPlanetId` | 5 份根行星解析 → 1 |
| **D9** | 改 3 条**已确认写错**的注释 + 给过期交接表**标废止** + 改写移植面 README 的『逐字不变式』 | grep 到零处引用旧说法 |
| **D10** | 删零调用者：`RendezvousGuidanceLaw.Compose` · `CwRendezvousCore` · `RendezvousGuidanceCore` 的 13 个退休成员 · `RendezvousPlanner` 窗口链 | ⚠ **先确认整段没人调**（approach 路径是活的，`Gooding` 不许删） |

### 性能快赢（**逐位可证 / 降斜率**）

| ID | 动作 | 为什么在这里 |
|---|---|---|
| **P45** | `GetEntityIds()` 返回**具体类型** ⇒ 消灭约 25 处热循环的 `HashSet<int>.Enumerator` 装箱（**3 处在并行体内**） | **一处改动、零语义变化、全批最便宜** |
| **P47** | `GetComponent` 缓存（用现成 `GameComponentRef<T>`）+ 把两处移到**几何早退之后** | 每群每步 6 次线性扫描 → 0 |
| **P46** | `BodySampleCache` 按 **(body, 子步)** 或把 `CollectSystemSources` 提出子步循环 | Fast 档 `new Sample` 从 `S×8×B` 降下来 |
| **P48** | `activeProjectiles.Remove` ⇒ **swap-remove** | 归零一个 `O(P²)` |
| **P49** | 导弹对快筛换**段-球**（= 台账第 21 条，其触发条件现视为满足） | 同格导弹对的平方项归零 |
| **P51** | `TickDifferenceSync` **`O(T²)` → 按推进剂分组一次 `O(T)`**（= 台账第 9 条） | 60 Hz 真实 tick，T 玩家可建 |
| **S-a** | `CollectSystemSources` **按 `(system, tick)` 缓存** | **消灭 `N_group × N_body`，不需要线程** |
| **S-b** | `CombatGrid` 全量清扫**摊到 600 tick** | 把 0.1 ms 尖峰摊平（比并行一个 0.1 ms 的活值） |
| **P32** | `GetAllBodies` 一族每帧 `ToList()` → 初始化时缓存 | 每帧 GC |
| **P52** | 每帧分配清单（`SVM:194/641/326/333` · `PFView`） | `[帧耗时]` + 分配归零 |

### 性能去重与开关（**旁路，逐条独立**）

`P26`+`N2` 每步边界去重（**不许动节拍**）· `P28` 诊断块落开关（默认关）· `P29` `MakePlan` 先量后改 ·
`P30` 每帧 UI 记忆化（键 = `groupId,pos,vel,tick`）· `P31`/`D7` 传播去 `OrbitView` 构造 · `P33` 阶梯重试退避 ·
`P34` `OrbitView` 内部重复传播 · `P35` 诊断块内同一次传播算 4 遍 · **`P36` 诊断行 5 占位符配 8 实参**（缺陷，先修）·
`P37` 阶梯诊断复算循环（218 km ⇒ 437 次 `Shepperd`）· `P38` 霍曼/Lambert 链去重 · `P39` `Radius(ut)` 重复 ·
`P40` 交点族与最近点 · `P41` `in` 参数 + 只加 `_hhat`/`_m0` 两个字段 · `P42` 分配清单 · `P43` 重复三角 ·
**`P44` `ChangeOrbitalElement` 用当前最优值剪枝**（算法级最大一笔、逐位可证、不依赖测量）· `P53` 串行阶段去重（Amdahl）· `P54` `movableGroups` 增量维护。

**每条的判据统一**：离线**逐位差分**（先写测试再改）+ `test-all` 闸门 + 同场景同机器前后读数。

### ⭐ D5 记录：把 16 个文件从**交付物**里摘掉（2026-09-26）

**做了什么**：`PioneerFramework.csproj` 加 8 条 `<Compile Remove>`（SDK 隐式通配 ⇒ 可用），
摘掉 `ODE/`×9 + `Interpolants/` + `TwoBody/Farnocchia` + `Rootfinding/Bisection` + `Rootfinding/Newton`
+ `Primitives/Vec` + `Primitives/VecOps` + `Utils/ObjectPool`。**仓库保留**、两个测试工程各自独立重编整份 MJ ⇒ 验收照跑。

**核查（这是本步的重点，不是形式）**：三层过滤后才敢动——
**①** 移植面内部：那 16 个文件声明的全部类型，**没有任何保留文件引用**（唯一命中是 `BrentRoot.cs:173` 的一句**注释** `// Bisection`）；
**②** 宿主侧：`\bType\b`（**尾边界**）⇒ 全为 0；`Event` 那 18 处是 Unity 的 `Event.current`，无关；
**③** CI：`tools/` 与 `.github/` 里**没有任何硬编码哈希** ⇒ 所谓"同步 CI 哈希断言"是**算出来的**，不是要改的数。

**正向对照（证明摘除真的生效）**：DLL 里那 7 个类型的字符串出现次数 **全部 0**、保留类型全部 >0；
**Release DLL `1,078,784 → 1,034,752` 字节（−44,032，−4.1%）**。
**闸门**：9 步全绿 · 0 错 · **544 警告 = 基线** · 231 / 119 / **6201**。
**还原点**：`_backups/20260926-2131-pre-D5-compile-exclusion-ea9b68846b635913/`（**含源码** —— 批次 0/1 的改动都还没提交，所以快照是唯一回退手段）。
**新 DLL**：`659D5D8719227C76…`，已部署。

**本步我犯了 4 次仪器错（都当场逮住，记下来因为它们是同一族）**：路径分隔符假设（`grep -v "ThirdParty/"` 在 Windows 上匹配不到 `ThirdParty\…`）·
**循环里 `\b$t` 漏了尾边界**（`Vec` 于是匹配到 428 个 `Vector3`）· `grep -v "///"` 被 `ugrep` 当成选项串 ⇒ **报错的产物被我读成了"0 命中"** · Python 普通字符串把 `..\PioneerFramework\…` 的 `\N` 当 Unicode 转义。
⇒ **纪律：核查脚本的每一层过滤都要有正向对照**（"我知道它在里面有，让我看它报出来"），否则**空输出无法区分"真的是 0"与"我的过滤/pattern 坏了"**。

### ⛔ D10 改判：它不是「减法」，不满足 V1（2026-09-26）

按 D10 自己的判据（**V1：点名物零调用点**）核了四个候选 —— **全都有调用者**：

| 候选 | 调用者 | 性质 ⇒ 该走哪条线 |
|---|---|---|
| `RendezvousGuidanceLaw.Compose` | `Pure.Tests/RendezvousFlightSim.cs:564` | **台架**（A4 对照）⇒ 测试面（S5 裁汰） |
| `CwRendezvousCore` | `Pure.Tests/RendezvousFlightSim.cs:670,685` + `RendezvousGuidanceCoreTests.cs` | **台架 + 测试** ⇒ S5 |
| 退休成员 `InPlaneTangentialControl` / `AdaptiveThrustCap` | **`RendezvousGuidanceLaw.cs:273/285`**（在 `Compose` 体内） | 只在死路径可达 ✓，但**删除单元 = `{Compose + 这些成员 + 台架的用法}`** ⇒ 仍是测试面 |
| `RendezvousPlanner` 窗口链 | **`DebugTabMenu_PFL.cs:244`** | **dev 菜单窗口**（可达能力）⇒ **能力决策，要用户拍板** |

⇒ **D10 从「批 1 减法」移除**，拆成两件：
**（a）测试面**：`{Compose, CwRendezvousCore, 那批退休成员}` + 台架里的用法 —— 属 **S5 裁汰**，按它的铁律「**先有替代再搬**」；
⚠ 注意 `RendezvousFlightSim` 是**对照/仿真台架**，不是可随手删的测试；
**（b）能力决策**：`RendezvousPlanner` 那个 dev-only 规划窗口——留着还是删掉，问用户。
⇒ **批 1 至此结束（D1–D9 完成；D10 改判为登记）**。

### ⭐ D7 记录：传播族**薄化**（不是删除）——计划里那一行自相矛盾，已裁定（2026-09-26）

**矛盾**：总表 D7 写「**删**传播族、22 个调用点改调 `OrbitView`」，而 P31 写「**去掉构造、直调 `Shepperd`**」。
**裁定取 P31 那条**，理由是"删"其实是**反方向**：那会把 `Shepperd`/`V3` 推进 22 个宿主调用点，
而 **`V3` 只许出现在 `OrbitView` 及其构造工厂里是用户 2026-09-18 的裁定**（`OrbitView.cs:19-20`）。

**做法**：在 `OrbitView` 上开一个"原始状态传播"的 `DVector3` 入口
`OrbitView.Propagate(DVector3 r, DVector3 v, double mu, double dt) → (DVector3 pos, DVector3 vel)`
（唯一实现仍是 `Shepperd`），两个转发改成**一行薄转发** ⇒ **不再建那个只用来取一次 `Shepperd` 的 `OrbitView`**（省掉整段要素提取 + 近圆分支）。
**边界因此更强**：宿主层彻底看不到 `V3`/`Shepperd`。

**逐位钉住**：新增 `MechJebLibTest/PropagationEquivalenceTests.cs` —— 对**旧路线**（建 `OrbitView` 再取）与**新路线**（`Propagate` + 两个薄转发）
在 7 个 regime（近圆 `e<1e-6` · 椭圆 · 椭圆+倾角 · 近抛物 · 双曲 · 大半径+大倾角 · **负 Δt**）上做 `DoubleToInt64Bits` **逐位**比较，
外加一条负向对照（`mu = NaN` 的哨兵语义仍是"默认 GM"）。
⇒ **移植用例 6193 → 6201**（+8，只增不减 ✓）、**6201 全绿**。

**顺带关闭 D6 的登记例外**：那两个转发的 `mu` 也改成必需 ⇒ **宿主侧零 CS7036** ⇒ **22 个调用点本来就都传了 `mu`**，
哨兵默认值从未被使用（与 D6 那 4 处**真的在用**哨兵的情形形成对照）。10 处测试调用点补 `Mu`（`Mu == OrbitMath.GM` ⇒ 语义不变 ✓）。

### ⭐ D8 记录：那 5 处「根行星解析」**回答的是三个不同问题**（2026-09-26）

原以为是一份重复，读下来不是——**盲并会改语义**：

| 问题 | 权威 | 说明 |
|---|---|---|
| ① **系统系的锚点是谁** | `CelestialBodyManager.GetReferenceFrameId`（沿父链遇到的第一个**行星或恒星**） | 与坐标系约定同源（"系统系 = 根行星/**恒星**为中心、根钉住"）；物理侧建网格/判域 8 处都用它 |
| ② **这东西属于哪个行星** | `GetRootPlanetId`（第一个**行星**） | 显示分组用 |
| ③ **被查看的体是不是发射点所在那颗** | ——（**没有权威**） | `SVM:689` 现在用"是不是第一个行星"**近似** |

**做了的**：
- **① 真收敛**：`ViewFrame.BodySystemPosition` 的锚点从 `RootPlanetId(mgr)`（取第一个行星 + **硬编码兜底 `1`**）改为
  `mgr.GetReferenceFrameId(bodyId)` ⇒ **渲染帧与物理同一条规则**。当前天体集下逐值相同；对恒星/多行星系统旧写法是**错的**
  （恒星视图会算出"恒星 − 地球"）。`RootPlanetId` 保留但**重新文档化**为"只给手上没有被查询的体时用的兜底"。
  ⚠ 那个硬编码 `1` 曾把 `GetPlanets()` 长期返回空这个 bug **盖了几个月**——这条也写进了注释。
- **② 三处手搓收口**：`PFView` 里"行星→自身 / 卫星→父体"的三段手搓（`:506-514` / `:636-643` / `:703-718`）全部改调 `GetRootPlanetId`
  ⇒ 三段变一条；当前 1 层天体层级下**逐值相同**，对更深的父链还更正确。

**登记（未做）**：**③ `SVM:689`** —— 它的比较真正想问的是"被查看的体是不是**发射点所在地**那颗"，
现在拿"第一个行星"当代理。要修得**对比发射点的天体**（显示-only，另一步）。

### ⭐ D6 记录：让编译器列点，一次逮到 4 处「静默用错 GM」（2026-09-26）

**做法**：把 `OrbitMath` 的 7 个 `mu = double.NaN`（哨兵默认值）改成**非可选** ⇒ 编译器把漏传点逐个报出来。

**结果：4 处，全是活缺陷**（都发生在**绕月编队**上，因为 `ResolveGM(NaN)` 静默取默认 GM = 地球）：
- `SpaceGroupVisualManager.cs:258` —— **轨道线**按地球 GM 算；
- `SpaceGroupVisualManager.cs:786` —— **Pe/Ap 标记**按地球 GM 算；
- `SpaceGameComp.cs:2858/2859` —— BLOCKED 诊断里的取 SMA / 取偏心率（这两处 `mu` **两行之前就算好了**，却没用）。

**两条可复用的**：
1. **「可选参数 + 哨兵默认值」本身就是一类静默缺陷源**：漏传不报错、值却变成另一个东西。
   **改成必需参数 = 让编译器替你列清单**（§10.3 的样板，与 `implicit→explicit` 同一手法）。
2. **C# 语言约束**：可选参数必须在必需参数之后 ⇒ `(…, int numPoints = 60, double mu)` 里把 `mu` 改必需会 **CS1737**。
   处置：**把 `numPoints` 也改必需**；⚠ **不要**改成「交换两个参数的位置」——那会让既有位置实参**静默传错位**。

**未做（有日期的登记例外，不是漏改）**：`GetPositionAtTimeDelta` / `GetVelocityAtTimeDelta` 的 `mu` **仍保留可选** ——
它们正是 **D7 要删掉的薄转发**，现在改等于白干。

### ⭐ 实战记录：≥32 组场景第一次出动就抓到 R1（2026-09-26）

**这是批 0-4 存在的理由，也是"判据不覆盖 ⇒ 假绿"的反面例证。**

**现象**：游戏内跑「规模验收」，**结论块是 PASS**（三次指纹逐位相同 `09BC39972F0DD5E1` ×3），
**但同一份日志里有 277 次 `IndexOutOfRangeException` + 90 次 `AggregateException`** ⇒ **PASS 是运气**。

**栈（决定性）**：
```
IndexOutOfRangeException at Dictionary.TryInsert
  ← Dictionary.set_Item ← CelestialBodyManager.GetSystemMembers      ← 写 systemMembersCache[rootId]
  ← CollectSystemSources ← ComputeGroupFieldAccelJerk ← ComputeGroupPhysics
  ← SpaceGameComp.<UpdateAllMovements>b__0 ← Parallel.ForWorker      ← **并行体内**
```

**机制**：`EnsureInitialized` 有门（`if (initialized) return;`）⇒ 缓存只清一次、之后按 root 惰性填。
⇒ **第一个需要引力场的物理步上，64 个组同时首次触碰空缓存** ⇒ 64 个线程并发 `set_Item` 同一个 `Dictionary`
⇒ **必炸**（不是"可能炸"）。而炸在并行体里 ⇒ 那些迭代的 `physicsResults[i]` **没被赋值** ⇒ 该步结果被丢弃
⇒ 那些组的 `CurrentOrbit.position` **少更新一步**。这正是「不同轮指纹不同」的机制之一。

**⇒ 两条由此确立的纪律**：
- **症状判据抓到竞态是运气，必须补直接判据**：指纹（症状）只有当"被丢结果的那一步正好落在指纹窗口里"才显形；
  R1 的**直接判据 = 并行区内零未命中**（已实现）。**这一类"直接判据"应作为 R2–R5 的标配。**
- **"日志里有红字但判据全绿"必须当成 FAIL 处理**——本次就是；判据绿而红字 277 条，说明判据粒度不够。

**修复**：预暖 + 直接判据（DLL `39144BEBBC5D12FB…`）。
⚠ **未验证项**：修复后的游戏内读数（应：**零异常** + 零未命中 + 三次指纹相同）待用户跑。

### 枚举动作（**零行为变化；它不修东西，它生产待办清单**）

| ID | 动作 | 产出 |
|---|---|---|
| **E1■** | **`implicit operator Vector3(DVector3)` 改 `explicit`**（`DVector3.cs:84`） | 编译器把**每一处隐式窄化**逐个报出来（已亲验的 2 处：`BoardingManager.cs:474` · `SpaceGroupVisualManager.cs:636` + `:638`）。**改完必须一次把报出来的全修掉再提交**，否则构建是红的。⚠ 显式 `(Vector3)x` cast 不受影响 ⇒ **运行时行为零变化** |

> ⚠ **本文档此前漏掉了这一条**（证据文件 §11.6 把它标为「唯一的先决动作、零行为变化、可以最先做」，我在合并时没搬过来）。2026-09-26 批 0 核对时发现并补回。

### 统一

**极轴（P1–P5）**：改移植面 +Y（12 个干净换元 / **4 处要小心，最险是 `Astro.cs:707-760` 春分点块**，裸换 `[2]→[1]` **能编译、数看着对、实际错** ⇒ **用 501 条种子往返当金丝雀**）+ 测试字面量换元（~57 条）+ 宿主 `GameWorldToAdapter` 改恒等。
🔴 **不许碰 `V3.up/down/left/right/forward/back`**（NED 船体约定，不是世界极轴；且今天与 `zaxis`/`northpole` **同值**⇒ 盲替换会静默改错）。

**类型（U1–U4）**：U1 `worldUp` 改名（**极轴翻完就不再需要**，见 §13.6）→ U2 把 `V3` 的 ~55 成员搬进 `DVector3` 并**采用 `V3` 的语义**（`Equals` 的 NaN / `ToString` 的 `[G17]`）→ U3 删 `V3.cs` + `global using` 别名 + `MechJebLibTest` LangVersion 8→12 → U4 清 62 个 `ToV3`/`ToD`。

**歧义消除（S1–S3）**：命名（一个系一个名字；**禁用 `World`/`Unity`/`Local` 做系标记**）→ 封边界（换系降 `private`，生产只留两个口）→ **类型承载系**（每个系一个薄 struct 包同一个 `DVector3`）。

### 多核扩展（批 7）

**统一调度原语**（`ThreadSafety/` 已存在且为空）：`For<T>(count, body, results)` + **`ShouldParallelize(count, costPerItem)`**
（现有 `PARALLEL_PHYSICS_MIN_GROUPS = 32` **只看条数，两端都错**）· `MinIndex`（**唯一允许的聚合器**）· Snapshot/Commit 约定 · 并行区守卫。
**候选**：#1 `TwoImpulseTransfer` 12 种子（≤4320 Lambert，**不需 R6**）· #2 **三处规划调用批并行**（`MakePlan`/相位扫描/`PlanRecovery`）·
#3 7 档相位扫描 · #4 180 方向 θ 粗扫 · #5 360 格 Lambert 网格（**需 R6**）· #6 批量 `RebuildCombatCache` 引力采样。
**渲染侧（§18.5）**：`DrawOrbitPath` 每点一次 `DrawMesh`（≤180/轨道/帧）⇒ **程序化 mesh / 实例化**，判据 = draw call 计数 + `[帧耗时]`。

---

## 四、裁决表（**已判定，不是待定**——防再提）

| 项 | 裁定 | 理由 |
|---|---|---|
| **GPU 加速机动规划** | ❌ 不做 | 元素数 10¹–10³（差 2–3 个数量级）· **数据相关收敛 = 最坏分歧形态** · 全库 double 而消费卡 FP64 常为 FP32 的 1/32–1/64 · **GPU 归约不定序 ⇒ 本库整套验收仪器失效** · 必须写两套且 headless 测试覆盖不到 |
| **GPU 用在别处** | ✅ 只投渲染侧 | 均匀 per-vertex、无分支、单次提交、无 readback、不进确定性判据；有 shader 管线先例 |
| 极轴翻转 | ✅ 做，方向 **+Y** | +Y 让 RimWorld 边界**零转换**；选 +z 要在 tile/渲染永远转 |
| U-11 单位尺度 | ❌ **撤回，不是债** | 两个独立视口各自的缩放（PFView 自备相机与 SceneLayer，`UnitsPerMeter` 在 PFView 出现 0 次） |
| 台账 20②③（巡航轻量化 / 编队不解离） | ❌ 不做 | 改**玩法语义**，不是性能技术问题 |
| `NextClosestApproachTime` 就地并行 | ❌ 不做 | 160 次 `Separation`≈10–20 µs，**低于任何有用的并行粒度** |
| 碰撞消解并行 | ❌ **绝不做** | **顺序相关 ⇒ 并行化会改物理结果**，不是提速问题 |
| 浮点并行归约 | ❌ 绝不做 | 归约顺序不定 ⇒ 结果不定 ⇒ 同场景对比整套验收失效 |
| `[ThreadStatic]` 修共享缓存 | ❌ 绝不做 | 让每线程各写一份，**读到的还是错的**；它只许当守卫标记 |
| `GetEntityIds()` 改每步快照数组 | ❌ 不做 | 用每步分配换并行安全，吃掉 P45 的收益 |
| `Log.Message` 换并发队列排空 | ❌ 不做 | 只把乱序与开销换地方；正确形态 = 装进已有 `GameProgressResult` |
| F3 装箱 / F4 移植面零执行 | ❌ 不做 | F3 不在热路径且与 U1 冲突；**F4 活路径执行次数为 0** |
| 缩批条件（旧） | ❌ **已撤回** | 判据从"当前占比"换成"随 N 的斜率"（§15.1） |

### 挂账（**要做，靠后**——与「判定不做」是两种东西）

#### E1 两个 Lambert 求解器合并（**用户 2026-09-26 裁定：放到之后做**）

**⚠ 更正我原来的理由。** 我原先写「两者都在活路径上，合并要重跑两条基线」——那是弱的、而且不是真障碍。
**真障碍是：它们的并存本身就是一台验证仪器。**

**证据（本轮读到的）**：`Source/MechJebLibTest/LambertTests/GoodingShim.cs` —— 它**只存在于测试程序集**，
把上游逐字移植的 `IzzoTests` 里那 6 处 `Gooding.Solve` 调用**转发到我们自己的 `PioneerFramework.Gooding`**。
它的文件头自己写着：*「于是上游那条『**两个独立 Lambert 求解器互证**』的判据照样成立」*，
并说明它**不是影子类型**（不实现任何数学，只做类型转换，且与生产代码不共存）。

**量化**：`IzzoTests.cs` 有 **4 个 `[Theory, MemberData]` × 250 种子 = 1000 用例**；其中
**`RandomPositionsComparedToGooding`（`:165`）就是交叉验证那一支 —— 250 用例 × 每次 6 种几何（`:181/186/191/196/209/214`）**。
⇒ 合并会**消灭这 250 条**，直接违反「用例只增不减」（231/119/6193）。

**⇒ 前置条件（这才是这件活的第一步）**：
**先把那台 oracle 换成不依赖第二个求解器的形态**——对幸存求解器给出的 `(vi, vf)`，
用 **`ODE/` 的 `DP5` 把 `(r0, vi)` 正向传播 `dt`**，断言落点命中 `rf`。
（K1 已规定 `ODE/` 是「**验收层的数值参照**」，这正好是它的用途。）
这比「两个实现互相 agree」**更强**：它检查的是**定义方程本身**，而不是两个实现是否犯了同一个错。

**幸存者选谁（届时只需做这一个决定，不必重新论证）**：

| 方案 | 要改的调用点 | 保住的 | 代价 |
|---|---|---|---|
| **留 `Gooding`**（建议） | **1 处**（`TwoImpulseTransfer.cs:79`） | 我们那 **2 个护栏**（`MAX_SERIES_ITER=200` · `MIN_VALID_SPEED`） | `IzzoTests` 需再走一个反向 shim（那一支的 750 条变成「更多 Gooding 测试」，不算白费）⇒ **用例数可保** |
| 留 `Izzo` | **5 处**（含**阶梯 Intercept 级默认路径**与 approach 模式） | — | 丢掉 2 个护栏 ⇒ **必须在 5 处补异常处理**（`Izzo` 靠 `throw` 报不收敛，`Izzo.cs:291`）；且要重跑两条基线 + **游戏内重新验收** |

**触发条件（满足任一再启动）**：① 第三处调用点出现；② `R6`（`Gooding` 静态计数器改原子）做完后顺路；
③ 某次改动碰到 `TwoImpulseTransfer` 的搜索结构（如 §17.4 #1 并行化）而必须动它。

**F 组改判（**做**，付实测 + 回撤点 + 就地标注）**：F1 `period` 用 `_sma` · F2 4 份 sma/ecc 收敛到 `Astro` · F6–F12。
它们不是"偏离"，是 **U-7 意义上的统一**；F 组里**没有一条能拿出"有测试钉住那些末位"**。
例外：**F5**（`Math.Pow(x,2)→x*x`）的不确定性在**运行时 `pow` 实现**，仍须先离线钉住。

---

## 五、红线与纪律（合并版）

1. **一步 = 一个机制**。四件事缺一不算完成：写机制 / 写探针（"没法探"是合法结论但必须显式登记）/ 跑测试（0 错 + 新增警告 0 + **用例只增不减**）/ 防回归（开工前记基线、收工逐项对照）。
2. **先写差分测试，再改**。逐位差分在**实输入域**上跑，覆盖历史上坏过的 regime（近圆 `e<1e-6` · 抛物 · 双曲 · 大半径差 · 异面）。
3. **验证仪器本身要被验证**。红字先怀疑仪器（本库 11 次仪器事故）。
4. **一旦"以前能、现在不能"** ⇒ **先撤偏离、还原基干**，不许拿新补丁盖旧补丁。
5. **迭代次数不是收敛判据**；每批做完**停一次**看读数。
6. **不许新增灰色地带**：要么做完、要么判定不做带理由，**不许"待定/登记不动"**。
7. **判据必须机械可查**（grep 到零 / 编译器报错 / 一份权威），不许"看起来统一了"。
8. **每条统一轴/每个判断必须引用"实际读过的行"**；只凭转述的必须标"未亲自核实"。
9. **凡"这会弄红很多测试"这类判断，先数出具体条数**（本会话两次把代价估高，两次都是没数）。
10. **探针不进 PASS/FAIL**；**部署不是自动的**（`test-all.ps1` 只写仓库，游戏目录要 `Deploy-LiteToGame.ps1`）。
11. **测前确认是 Release DLL**（`Check.Finite` 一族在 Debug 下是活的）并**关详细日志**。
12. **会改 DLL 哈希的批次完成后，另开还原点**。已发生的哈希变更：**批 0（2026-09-26，`AA56D1AB…` → `A373E55B…`）**；待发生：**D5（csproj 摘除）** 与 **批 4（极轴）**。批 0 的回退点仍是 `_backups/20260926-1451-pre-ambiguity-sweep-AA56D1AB064DE8D2/`（它的 DLL 就是批 0 之前的那份 ⇒ 回退是单一选择、不需二选一）；**D5 之前必须另开一个点**。
13. **写异步验收跑批器时，「轮」必须与物理节拍对齐**——**不要按真实 tick 数等**，要**按物理步计数**（观察 `TimeScaleManager.GetPhysicsTick()` 的变化），且**计数基准要落在被测对象的起点**（本库那次落在「铺场之后又等 4 tick」，仍然是错的）。理由（2026-09-26 实测）：物理步每 2 tick 一拍，而 `轮周期 = 等待 + 推进 + 1` 很容易凑成**奇数 tick** ⇒ 步节拍相位逐轮翻转 ⇒ **交替轮次里物理步数差一步** ⇒ 指纹假红，**看起来像生产代码不可复现**。配套两条：① **必须有一条「各轮步数逐轮相同」的自检判据**；② **把每轮的步数与物理时刻记进读数**（这样从日志就能诊断，不必再跑一轮）。 **13b／13c／13d（同日又补三条，都是本会话自己踩的）**：**13b 绝对时钟值不许进哈希**——`circularStartTick` 这类「铺场那一刻的物理 tick」按构造逐轮不同（77/107/137），放进指纹会让每一轮永远「不可复现」。⇒ 口径：**绝对量进读数、协变量进哈希**。**13c 仪器的名字必须等于它实际量的东西**——数 `GetPhysicsTick()` 的变化次数得到的是 **tick 跨度**（它每真实 tick 都变），不是物理步数；名字写错就是仪器说谎。若用 tick 跨度代理步数，必须写明代理关系（定档下 `步数 = floor(跨度 / UPDATE_INTERVAL_TICKS)`）。**13e（2026-09-26，我自己弄坏过生产文件）脚本改代码时，每个锚点必须先断言唯一**——「取第一处」的切片会命中同名调用的**别处**：我用 `Log.Error(string.Format(` 当锚点，它命中的是 `EnsureInitialized` 里那句，结果把守卫搬进了错的方法、真写路径反而没了守卫。⇒ 纪律：`assert s.count(anchor) == 1`，且**优先用「只可能出现一次」的上下文当锚点**。（本次是编译器抓住的；若它恰好也能编过，就是静默改错。）**13d 定位要一次到位**——哈希与留档**共用同一张字段表**，这样「指纹不同」必然能报出具体字段名；只留 pos/vel 会让结论停在「差异在没留档的字段上」这种含糊结局。

---

## 六、审议（**本计划的自我批判，按 §0.3 的两轮反思走**）

### 6.1 第一轮：批判（只管过度声明 / 遗漏 / 自相矛盾 / 新引入的不完整）

1. **计划本身正在变成它要铲的那种东西。** 1682 行、18 节、五套编号（P/R/U/A/C/F/B/S/D/K/T）、十几处"已撤回/已改判"。
   ⇒ **这是本轮最重要的一条**：一份读不完的计划等于没有计划。**处置：本文件就是"唯一的可执行面"，原文件降级为证据。**
2. **"目标 N"未定义 ⇒ §15.1 的判据不可判定。** 而本库明令禁止不可判定的判据。**处置：本文档给出默认 256 组 + 两条验收线，可否决。**
3. **R1–R5 的判据在现有闸门里是空的。** 它们**只在 ≥32 组时暴露**，而 `test-all` 与游戏内验收场景大概都不是 ≥32 组
   ⇒ **修完没有判据能证明修对了**。这正是本库反复栽的"判据不覆盖 ⇒ 假绿"。**处置：批 0 必须建"≥32 组验收场景"，否则批 2 不许开工。**
4. **回滚点只有一次，而计划里至少两批会改 DLL 哈希。** **处置：红线 12。**
5. **U-2 的 3 处静默窄化我还没亲验**（只凭转述），却已经把它写进判据。**处置：批 0 补验。**
6. **顺序冲突**：原文件里"§13 极轴先于 §12 类型"定了，但 §11 命名 / §16 正确性 / §10 减法三者的相对顺序只在散文里，没进表。
   **处置：本文档的八批表把它定死，并写明三条理由。**
7. **批 7 的候选清单里，#1（TwoImpulse 12 种子）与 #2（批并行三处规划调用）有重叠**：#2 会把 #1 的工作也包进去。
   **处置：分层——#2 是外层（跨群），#1 是内层（跨种子）；先做 #1（不需 R6、独立），#2 再包。**

### 6.2 第二轮：反思这个批判（只管结论是否过度 / 论证是否算错 / 有没有漏掉更重要的）

- **第 1 条是否过度？** —— 部分过度。"行数多"本身不是罪；但**"同一件事有两个说法（原文件 + 本文档）"是真风险**（两个权威）。
  ⇒ **必须有一条硬规矩**：**任何后续改动只写进本文档的条目表；原文件不再新增结论，只作为证据被引用。** 若无此规矩，第 1 条会复发。
- **第 3 条是否算错？** —— 不算错，但**它比我写的更严重**：R1–R5 里有两条（R3 的静态竞态、R4 的 8 处跨线程日志）后果是**不确定行为**，
  而"不确定"意味着**"同场景同机器前后对比"这个本库所有性能判据的地基都不成立**。
  ⇒ **它不只是"缺判据"，是"缺判据的判据"**：≥32 组场景的**首要验收不是性能，是可复现性**（同一场景连跑 N 次读数一致）。这一条我原来没写，**现在补进批 0**。
- **漏掉更重要的？** —— 有两条：
  1. **批 1（减法）里的 D5 与 D6/D7 会改 DLL 哈希**，而**批 4 极轴翻转也会**。若 D5 与批 4 之间只留一个还原点，回退会变成二选一。
     ⇒ **处置：改成"每一批改哈希的步骤各自留还原点"，而不是"一个还原点覆盖全程"。**
  2. **审议本身没有"谁来审"**。本库的既有做法是**两轮反思由同一个会话做、结论写进文档**，但**两个大改动（极轴、类型）的判据是上游用例全绿**——
     而这两批都会**改上游测试文件**（~57 条输入字面量换元、LangVersion）。**改测试的人与写实现的人是同一个** ⇒ 这正是"自检与实现同错"的形状。
     ⇒ **处置：批 4/5 必须额外加一条"独立复核"**：改完上游测试后，**用一份未改过的上游副本**（`D:\tmp\MechJeb2`）重新生成那 ~57 条的期望值做交叉比对，
     而不是只看"改完是绿的"。**这一条是本轮审议唯一新增的硬要求。**

### 6.3 因审议而改了什么（**清单，便于核对**）

| # | 改动 |
|---|---|
| 1 | 另起本文件作为**唯一可执行面**；原文件降级为证据，**后续结论只写本文件**（防两个权威） |
| 2 | **目标 N 默认 256 + 两条验收线**（可否决）——把不可判定判据变成可判定 |
| 3 | 批 0 新增 **"≥32 组验收场景"**，且其**首要验收是可复现性**（同场景连跑 N 次读数一致），不是性能 |
| 4 | 红线 12 改成**"每个改哈希的步骤各自留还原点"**（不是一个点覆盖全程） |
| 5 | 批 4/5 新增**独立复核**：用 `D:\tmp\MechJeb2` 的未改上游副本交叉比对那 ~57 条期望值（防"自检与实现同错"） |
| 6 | 批 7 分层：#1 内层（种子）先做，#2 外层（跨群）后包 |
| 7 | 批 0 补 U-2 的 3 处静默窄化亲验 |

---

## 七、当前状态一句话

**地基清点已完成、判据已闭合（除 U-4 方位方向待你裁定）、没有一行代码被改动。**
**批 0 已完成**（2026-09-26）：基线入档 · U-2 亲验（3 处 → 实为 2 处）· 目标 N 按默认 256 · **≥32 组验收场景已建并过闸门**（`SwarmScaleAcceptanceRunner`，64 组 × 3 轮 × 30 物理步，判「三次物理指纹逐位相同」）。
**⚠ 当前 DLL `A373E55B8F144941…`**（批 0 改的；`AA56D1AB…` 是批 0 之前的）。已部署到游戏目录（两处逐字节一致）。
**⏳ 待用户做的一件**：进游戏跑一次「规模验收」并回报结论块（调试页签 `PFL 测试` → `00 验收` → 「规模验收」）。
**挂账 1 项**：E1 两个 Lambert 合并（用户裁定「之后做」；**前置 = 先把那台 250 用例的交叉验证 oracle 换成 `DP5` 传播残差**，届时只需决定「留哪一个」）。
还原点：`_backups/20260926-1451-pre-ambiguity-sweep-AA56D1AB064DE8D2/`（闸门 9 步全绿 · DLL `AA56D1AB064DE8D2…` · 确定性构建自证）。
**下一个动作 = 批 0**（记基线 · 补亲验 · 定目标 N · 建 ≥32 组场景）。

---

## 状态更新（2026-10-01，按交接与记忆回填；只更新状态，不动任何判据/裁决）

**批程序：0–7 全部完成**（本文档表格里这几行已过时，实际状态如下）：
| 批 | 文档写的 | **实际**（证据在交接） |
|---|---|---|
| 4 极轴统一 +Y | 🔄 进行中：P1 ✅ | ✅ **P1–P5 全完（2026-09-28）**（`GameWorldToAdapter` 已恒等；宿主侧正确性靠 P4 的结构判据 + 游戏内四项） |
| 5 类型统一 | ✅ | ✅ 完工（`V3` 并入 `DVector3`；`DVector3Extensions` 退役） |
| 6 歧义消除 | S1 ✅ | ✅ **S1 + S2 封边界 + S3 类型承载 全完（2026-09-30）**（跨系只经两个口；`OrbitState` 带系载体；滞后副本删除） |
| 7 多核扩展 | #1–#6 ✅（#1 写 4.03×） | ✅ 六项全完；**#1 更正为 6.07×**（旧基线读数）· 另加 **① 外层重试并行（倍增批）** + `ParallelOps` 判据 |
| 闸门 | 9 步 | **11 步**（新增 `check-def-fields.ps1` 与系跨界审计 `check-frame-crossing.ps1`） |
| 三级目标「完美统一」 | 只剩 **U-4** 待裁定 | ⏳ **仍是唯一真待裁定项**（U-4 方位方向）——其余 11 轴全绿、U-11 撤回、U-13 除外 |

**本文档之外、2026-09-30 → 10-01 的新账**（不在原八批里，详见 `DesignNotes/交接-20260930-*.md` §10.x）：
1. **性能口径更正**：批7 报出的绝对耗时全是 **Debug**，游戏（Release）快 2–6×；
2. **`BurnArc.Steps` 400 → 100**（单次相位扫描 1.07 → 0.31 ms，**3.6×**），并补了此前**完全空缺**的数值判据 `BurnArcPhaseChoiceTests`；
3. **② warm start**：蒙特卡洛实测快 1.65–2.95×，但**端到端判据红**（首猜把窗口推后最多 2 圈）⇒ **判不接、整树回退**；③ 渲染批量化按读数**判定不做**（65 次绘制→6.3 ms，点数×单价不成立）；
4. **交会终端（新主线）**：新写"位置+速度联合"终端律 `TerminalRendezvousLaw` + **进场门/斩杀线 = 减速距离 `2v²/(2a)`**，
   走**既有**修正烧通道与 10 s 终端节拍 ⇒ **地球低推力那条从"58 次 BLOCKED、烧干"变成"2.0 km / 4.9 m/s 收敛、BLOCKED=0"**（判据仍是 2 km，未放宽）；
5. 仪器：帧/物理步**尖峰归因**（GC 排除、指认引导）· `[交会·轨迹]` 成对读数 · 修掉一处**假红仪器**（独立复算的 5 s 量化）。

---

## English Translation

# Final Plan & Deliberation · 2026-09-26

> **This is the execution entry point.** Evidence, derivations, and every "why we ruled this way" live in `MJ-Port-Integration-Optimization-Plan-20260926.md` (§0–§18).
> This document contains only **actionable items**: goals & criteria · eight-batch sequence · master item table · ruling table · red lines · deliberation.
> The upstream ledger remains `Performance-Optimization-Todo-20260909.md` (P26–P28 are there); this document is the final orchestration after P29.

---

## 1. Three-Tier Goals & Their Own Criteria (**Do Not Mix Rulers**)

| Tier | Goal | Criterion | Done State |
| --- | --- | --- | --- |
| **1** | **Correctness** | Repeated runs at ≥32 groups: no exceptions · no nondeterministic behavior · parallel-region guard never fires | All 5 races (R1–R5) reduced to zero |
| **2** | **Extreme Performance** (unknown N) | **Slope vs N**: per-group per-step cost is bounded and does not grow with N; **per-group per-step allocation does not grow with N** | Re-measure after batches 3/7 |
| **3** | **Full Unification** | All **12 unification axes** of §14.1 (U-11 withdrawn) green, excluding U-13 | Only **U-4** remains pending ruling |

### ⚠ One Gap That Must Be Closed First: **Target N Undefined ⇒ Criterion Undecidable**

§15.1's criterion is "at target N, per-group per-step cost is bounded", yet **nobody has defined target N**. That violates this repo's ban on "undecidable criteria".
**This document proposes a default (vetoable)**:

- **Target N = 256 groups** (rationale: one salvo dissociation = M groups, the primary formation-explosion mechanism in this repo; 20-ship fleet + several 16–32 missile salvos ≈ 100–300) ✅ **2026-09-26 proceeding on default** (not vetoed by user); acceptance scenario starts at **64 groups** as a sample point
- **Acceptance bar: ≤ 2 ms per physics step at 256 groups (including guidance), slowest step ≤ 8 ms**
- Reference: today's measured rate is ~**11 µs/group/step** (serial with guidance) ⇒ 256 groups serial ≈ 2.8 ms. Parallel should land well below the bar.

If the number in your head isn't 256, say so; changing it shifts both the "extreme performance" criterion and the priority of batches 3/7.

---

## 2. Eight-Batch Sequence (**2–6 Items/Batch, One Criterion, Pause After Each**)

| Batch | Contents | Criterion | Dep. |
| --- | --- | --- | --- |
| **0 Prep** ✅ **Done 2026-09-26** (incl. 1 instrument rework, see §6) | Record baseline · ~~verify U-2's 3 silent narrowings~~ ✅ (**actually 2**, §14.5b) · set target N ✅ (default 256) · **build ≥32-group acceptance scenario** ✅ (`Base/Debug/SwarmScaleAcceptanceRunner.cs`) | Gate 9/9 green · **544 warnings = baseline** · Pure 231 · Integration 119 · Port 6193 · DLL after 2 instrument fixes: `AA56D1AB…` → `A373E55B…` → **`07DD35320B1FF886…`** · deployed · ✅ **in-game PASS** (see next row) | — |
| **1 Subtraction** ✅ **Done (D1–D9; D10 reclassified to logged)** | **D1–D4 ✅** delete empty dir · delete `OrbitView.CircularOrbitSpeed/CircularOrbitPeriod` (2nd period authority) · delete `OrbitMath.GetPeriapsisPosition/GetApoapsisPosition` · delete `SpaceMapComp.linkedPartId` (write-only field) **D9 ✅** fix 3 wrong comments (`OrbitAdapter:139-140` stale "propagation broken" · `:290` pointing to zero-caller `CwRendezvousCore` · false claim in `已弃置/README.md`) + mark handoff §1 stale table **obsolete** (kept as evidence) + rewrite port README's "verbatim invariant" into **T-A/T-B/T-C tiers + modified list** **D6 ✅** make 7 `OrbitMath` `mu` params required ⇒ **compiler flagged 4 missing sites**, all live bugs: `SVM:258` (lunar-orbit **line** using Earth GM) · `SVM:786` (lunar **Pe/Ap markers** using Earth GM) · `SpaceGameComp:2858/2859` (2 BLOCKED diagnostics) **D7 ✅** **thin** propagation family (**not delete**) · **D8 ✅** anchor & 3 hand-rolled sites consolidated · **D5 ✅** exclude 16 files from mod compile ⇒ **DLL 1,078,784 → 1,034,752 bytes (−44,032, −4.1%)**, port suite 6201 still green · **D10 ⛔ reclassified**: all 4 candidates **have callers** ⇒ **fails V1 (zero callers)** ⇒ moved to logged (S5 culling + `RendezvousPlanner` window decision) | **Criterion**: D1–D4 V1 five greps all zero; D6 compiler **zero leftovers**; **gate 9/9 green · 544 warnings = baseline · 231/119/6201** · deployed · ✅ **in-game PASS** (**decisive evidence** for D5: **zero** `TypeLoadException`/`MissingMethodException` + clean exit) | Batch 0 |
| **0+1 In-Game Regression** ✅ **PASS (2026-09-26 21:41 session)** | User ran checklist in-game, then read logs | Self-proof `DLL 构建时间=21:33:10` ⇒ **tested code is the new build** · **zero `TypeLoadException`/`MissingMethodException`** · no crash markers · **scale acceptance PASS** (criteria 11 / failed 3 = three logged UNCHECKED) · **R1 direct criterion = 0** · step-count self-check 30/30/30 · three rounds 64/64/64 · **one-click full test total 17 / fail 0** · **one-click acceptance 8 stages: hard metrics all 0 + shadow mismatch/miss total 0** · adapter/planner/constellation/impact/landing all PASS · `[步耗时] avg=347.7µs/step slowest=771.3µs` (24 groups) ⇒ **no perf regression** · ⚠ two **pre-existing queued items**: **detailed log toggle flooded log to 2.4MB** (`[炮塔出膛]` 116 lines + `[弹群接触]` spam ⇒ degrades **the only human-readable evidence channel** ⇒ promote S6 priority) · `Failed Allocations` dump on exit **is pre-existing** (compared with `Player-prev.log`: same order of magnitude without running heavy scenarios) · ⏳ **visual items C/D awaiting user eyes** (D6 lunar orbit line shape / D8 switch moon view) | — |
| **2 Correctness** ✅ **Closed (09-27) · deployed `D5249054…` (09:24) · 4 main criteria green + 1 logged, no longer chased** | **2a** criterion surface · **2b** guard · **2c** R3+R4 · **2d** R2 · **2e** R7/R8 · **2f** R5 · **2g** R6 · 3 readout-honesty fixes · component-ref warmup (eliminated first-run false red) | **✅ 4 main criteria (all measured in-game)**: ① `AggregateException` **90 → 0** (stack `PerfProbe.SliceBuffer`; consequence was **entire physics step aborted**, not just "probe miscounted"); ② burned groups diagnosed per 10 s window **1/64 → 64/64** (R3's true cause was a **logic bug**: global throttle check sat inside per-group loop, so first group pushed it forward ⇒ rest silently skipped); ③ `共享写增量 = 0` (R2/R3/R7/R8 all cleared); ④ `全局查找增量` steady state **0** (R5 three paths closed, cache hit ratio `514965:54`) · **⏳ 1 item logged (per ruling, stop chasing)**: Variant B occasional **fingerprint mismatch** ⇒ per-step fingerprint pinpointed **`remainingBurnDV` differing by 3.3312e-6 m/s on one group at one step** (bimodal, persists once appeared). **Offline quantification**: Δ(aFull) relative **2.12e-7** ⇒ if from mass then **Δm ≈ 0.0159 kg = 2.04 float ULPs @ 75 t**; **final position impact 1.7e-5 m / 5.5e6 m = relative 3.09e-12 (physically meaningless)**. **Ruled out (line-by-line read)**: absolute time in hash (switched to dimensionless `burnDiagRuns`) · timescale/substeps (identical across 3 rounds) · `CollectSystemSources`/`kept` residue (`Clear` every call) · `BodySampleCache` (immutable sample + single ref assign + bitwise `tick` hit) · entity lazy stats cache (never dirtied at runtime) · `InvalidatePropulsion` (ctor/load only) · single-entity HashSet sum order (no effect). **Instrumentation ready**: per-step fingerprint (samples every physics-time transition + #0 setup) · prints **all differing columns for that group** (incl. `ΣF`/`Σṁ`/`mass`/`burnLastCmdDv`) · hunt mode (repeats until caught, stops on catch) ⇒ **next time anyone runs it, a red result names the input**. **⚠ Discipline (saved to memory)**: asked user for 6 rounds chasing this (2 closed mid-run) ⇒ **max 1 run request per round with rationale for why it settles the question · after 2 inconclusive rounds move to "logged + offline" · quantify relative magnitude before chasing root cause (< 1e-9 with unchanged physics verdict = log and drop)** · **✅ User rulings (2026-09-27), all 4 done**: ① criterion **switched to bounded tolerance** (`FingerprintRelTol = 1e-9`; bitwise equality demoted to **logged readout**) — rationale: measured max delta 3.1e-12 gives ≥5 orders of magnitude headroom, whereas R1-class bugs (dropped step) are **kilometer-scale** ⇒ **not loosening**; ② batches 0–2 **not yet committed, backed up** ⇒ `_backups/20260927-0940-pre-batch3-D5249054886F9D4E/` (Source + tools + DLL + SHA256 + notes); ③ `RendezvousPlanner` **removed**: archived to `Source/Deprecated/` (header states unlock prereq) + deleted debug tab entry + deleted renderer preview block (5 refs) ⇒ **warnings 544 → 538** (exact 6 from that 751-line file) ⇒ gate green; ④ `SVM:689` explained (launch-site marker "which body to draw on" compares against `ViewFrame.RootPlanetId`, while launch site can be on non-root body ⇒ display-only); ⚠ also corrected an old note: `UseNewRendezvousLaw` checkbox is **not a "dead-code resurrection switch"** — turning it off falls back to **another still-active path** (used by `rendezvousIsApproach` and cross-body defaults) ⇒ **behavior choice, untouched**, pending ruling | Batch 1 |
| **3 Quick Wins** ✅ **Done (3a–3h) · deployed `CA15B9C6…` (09-28 00:02)** | **3a `E1■`** (two narrowing operators made `explicit`; **only 5 sites** ⇒ Batch 5 risk lowered) · **3b `P45`** (`GetEntityIds()` concrete type ⇒ 60 call sites zero edits) · **3c `P51`** (`TickDifferenceSync` order-preserving grouping O(T²)→O(T)) · **3d `P32`** (`GetAllBodies`/`GetPlanets` built once) · **3e `P52`** (3 per-frame allocations) · **3f `P49`** (3 pair-filter funnel readouts installed, **fix awaits one heavy-scene run with probe on**) · **3g `S-b` crossed off** (`FULL_SWEEP_INTERVAL=600` already implemented) · **3h ⭐ `S-a` (two deliveries: eliminate N× first, then eliminate copy)** — ① prefetch: built once per `(system, tick)` (measured `3840 hits / 30 prefetches = 128/table` = group count ✓); ② finish: **pass shared table as read-only input (zero copy)** instead of aliasing into `scratch.own` (which would let fallback corrupt shared table ✗); `GravityScratch.all` → `own` (semantics narrowed to "fallback landing buffer") · **`N sweep` instrument** (user-suggested: 8/16/32/64/128 groups ⇒ slope is the answer "unknown N" needs; crossing 32 = natural serial/parallel A/B) **Crossed off (with evidence)**: `P46` (premise false) · `P47` (covered by R5) · `P48` (skipped after quantifying) | **⭐ Before/after (same scenario, probe off, production convention)**: `解析源表` **6.58 → 1.72µs/step** (10% → **2.7%** of step, ×3.8) · `建表段`@N128 **65.83 → 17.19µs/step** (×3.8) · `引力段每群`@N128 **0.76 → 0.20µs** (×3.8) · `预取建表` 0.37 → 0.36µs/step (30 segments, independent of N ✓) · **positive control `用上 3840 / 退回 0` unchanged across both rounds** ✓ ⇒ **`引力段每群` nearly flat across N=16..128 (0.20–0.22µs) = per-group per-step gravity cost is independent of N** ✓✓ · **N-sweep criterion PASS**: `N32→N128 per-group per-step ratio 0.64× (≤1.5)` (measured N8=53.04 / N16=7.51 / N32=7.46 / N64=5.50 / N128=4.75µs) · `Gen0` 0–1 · **Added this round**: N sweep previously **did not report G1 invariants** (≥32 groups entered parallel region yet only reported slope ✗ caught empirically) ⇒ added "zero shared writes / zero global lookups" criteria | Batch 2 |
| **⚠ Incident & Patch (2026-09-27 10:26, static init order)** | While installing "bounded tolerance" at end of Batch 2, I placed `SwarmScaleAcceptanceRunner.FieldExact = FieldNames.Select(...)` **before** `FieldNames` ⇒ static field initializers run in **textual order** ⇒ `FieldNames` was still `null` ⇒ `ArgumentNullException` ⇒ **static ctor threw `TypeInitializationException`** ⇒ **screen full of red errors on game load** (re-threw each time debug tab built nodes, 200 error blocks in log). **Exposure window = 09:33 → 10:28, 6 deployments** (user hit it first time entering game after 09:33) · **Fix**: moved `FieldNames` before `FieldExact` (line 179 → `FieldExact` 212), deployed `AD2AEFA2…` | **⭐ Gate blind spot (instrument added)**: compiler can't catch static init order (runtime semantics) · existing tests **never touched these debug runners** ⇒ **9/9 green + baseline warnings still missed it** ⇒ added `Source/PioneerFramework.Tests/StaticInitTouchTests.cs`: filters "debug/probe family" by name and forces static ctor via `RuntimeHelpers.RunClassConstructor` ⇒ anyone throwing there fails the test immediately (integration cases 119 → **120**). ⚠ First version of that test threw NRE itself (some types have `Namespace == null`) — **caught by its own failure**, proving the check works; boundary documented: proves only "static init does not throw", not logic correctness | — |
| **4 Pole Unification +Y** 🔄 **In Progress: P1 ✅ (2026-09-28)** | **Plan = evidence doc §13** (`MJ-Port-Integration-Optimization-Plan-20260926.md`: 13.2 checklist A/B/C · 13.3 measured test migration cost · 13.4 step criteria · 13.5 the one spot flipping can't fix · 13.6 ordering vs §12) · **Restore point**: `_backups/20260928-0010-pre-P1-pole-flip-…/` (with rollback notes) · **Pre-start check**: `MechJebLib` matches upstream `D:\tmp\MechJeb2\MechJebLib` **file-by-file** (README "modified list" empty ✓), doc **line numbers hit verbatim** ✓ **P1 ✅** = `V3.northpole` `(0,0,1)→(0,1,0)` + `Astro` **class-A 8 sites** transformed (`HunitFromKeplerian`/`EvecFromKeplerian`/`IncFromStateVectors`/`RhatFromLatLng`/`LatitudeFromBCI`/`ECIToENU`/`ENUToECI`; `Maneuvers\Simple.cs:135` uses `northpole` ⇒ follows automatically ✓) · **4 class-B sites and the 6 NED constants untouched** ✓ | **P1 criterion (shape) ✅**: build 0 errors · **port 145 failed / 6201** (6056 passed) ⇒ matches §13 prediction **item for item**: `LambertTests` **127** (= §13.3 named `IzzoTests.cs:56` `prograde = Cross.z≥0`, "half of 250 seeds fail if unchanged" ⇒ actual **127/250 = 50.8%** ✓✓ **quantitative match**) · `MathsTests` 4 · `ManeuversTests` 3 · `Primitives` **1 = `ConstantDirectionalVectorTests.NorthPoleVector`** (named in §13.6 ✓) · **P2 canary still green** ✓ (`KeplerianFromStateVectorsTests` 501 items did not fail ⇒ expected since B1 untouched) · **⚠⚠ Criterion gap discovered (logged)**: **after P1, host `pure 231/231` + `integration 120/120` stay green** ⇒ that **does NOT prove the host is right** — neither self-written suite **covers "absolute pole semantics"** (they test round-trip/numeric convention, and `AdapterToGameWorld(GameWorldToAdapter(x)) = x` is self-inverse ⇒ passes regardless ✗) ⇒ **after P4, host correctness has no automated criterion** ⇒ P4 must rely on ① **structural criterion** of `GameWorldToAdapter` being identity (code review/compile-time) ② **the in-game checks** (lunar orbit line / moon view / landing-site transform / rendezvous), recorded in P4's criterion column (original table only wrote "upstream cases non-decreasing", which covers only the port ✗) · **Deploy: unchanged** (repo = game = `CA15B9C6…` ✓ P1 is red by plan ⇒ deployment forbidden ✓) **P2 ✅ (2026-09-28) = B1 equinox block** (5 sites in `KeplerianFromStateVectors`, per §13.2 explicit instruction: `i`/`d` pole component 2→1 · `q` **sign-flip swap** `-hhat[1] → +hhat[2]` · `fhat`/`ghat` reordered as `(F0,F1,F2)→(F0,F2,−F1)`) **⭐⭐ P2 criterion replaced (deviation logged)**: doc's "501 round-trips return green" is **empirically unreachable** ✗ — those 501 are **round-trips** (`elements→state→elements`), and the reverse `StateVectorsFromKeplerian` uses **B2 (not yet fixed)** ⇒ half-flipped must be red; **moreover round-trips are blind to "paired errors"** (indeed stayed green after P1 ✓). ⇒ Replaced with **stronger criterion**: `MechJebLibTest/FunctionsTests/PoleFlipDiscriminatorTests.cs` (new file) uses §13.2's **non-degenerate discriminator** `lan=0, inc=30°, argp=0` (equatorial orbits can't discriminate — at `i=0/180°` `lan` is undefined; π/2/0 are conventions), geometry **hand-derived into constants**, **calls no unfixed helpers** ⇒ independent of implementation (self-check must not share bugs with impl). **⭐⭐ And verified the instrument catches errors**: injected the doc's **"bare component swap" wrong version** ⇒ canary **caught it immediately** (`ecc` 0.5 → 0.4744 ✗) ⇒ PASS after revert ✓✓ so B1 is **verified**, not "passed by luck". ⚠ Minor detail vs doc (logged): doc predicted signature `lan=π`, actual **first failure is `ecc`** ⇒ bare swap breaks even more (geometry itself scatters). **Current full suite = 1683 failed / 6201** (was 145 at P1) ⇒ **inevitable** half-flipped state (B2/B3/B4 + host + test literals still ahead) ⇒ **not deployed** (repo = game = `CA15B9C6…` unchanged ✓ no deploy mid-batch). **P3 = B2** (`PerifocalToECIMatrix`: new-axis 3-1-3 product **right-multiplied by `M⁻¹`**) **· B3** (`LongitudeFromBCI`: `Atan2(r.y,r.x) → Atan2(-r.z,r.x)`) **· B4** (`cart2sph/sph2cart` dead code deletable) **+ test literal transform (~57 items, expected values preserved)** **+ `IzzoTests.cs:56` `prograde` check switched to `northpole`** (else ~half fail ⇒ P1 saw 127/250 ✓) **P3 🔄 three code sites landed (2026-09-28)**: **B3 ✅** (`LongitudeFromBCI`: `Atan2(r.y,r.x) → Atan2(-r.z,r.x)` — azimuth ref `+ŷ → −ẑ`) · **Izzo heading check ✅** (`Cross(r0,v0).z >= 0` → `V3.Dot(Cross(r0,v0), V3.northpole) >= 0`, no hardcoded component) · **B2 ✅ (replaced doc form, backed by measurement)**: doc gave "new-axis 3-1-3 right-multiplied by `M⁻¹`" — **measured off by a sign** (first column negated: `Expected [-0.76,+0.48,-0.44] vs Actual [+0.76,-0.48,+0.44]`) ⇒ **switched to basis construction** (`FromToRotation` taking `ẑ→ĥ`, then rotate `x̂` to `ê` around `ĥ` ⇒ `ŷ` lands on `q̂ = ĥ×ê`) — the sole definition "matrix is the basis", pure geometry, no sign guessing ✓ **B4 ⛔ reclassified as "logged"** (doc said `cart2sph/sph2cart` are dead and deletable — actually **used only by their own tests** ⇒ deleting **drops port case count** ✗ violates batch criterion ⇒ kept + logged: they are the **only two** self-consistent islands retaining old pole semantics, zero production callers) · **P3 instrumentation (+6 cases, 6201 → 6207 ✓ non-decreasing)**: `PoleFlipDiscriminatorTests.cs` = **2 B1 discriminators** (`lan=0/60°, inc=30°`, non-degenerate so it can discriminate; equatorial `i=0/180°` leaves `lan` undefined) + **4 B2 basis checks** (hand-derived `ĥ/ê/q̂` from elementary geometry, **no impl formulas**, covers `argp≠0`/`lan≠0`/general) · **⭐ And verified instruments catch bugs**: B1 bare swap ⇒ caught (`ecc` 0.5→0.4744) · B2 doc form ⇒ first-column negation caught ✓ **Reading**: failures **1683 → 39** (`501 element round-trips = integrated B1+B2 criterion, now 501/501 green` ✓✓); remaining 39 = **test literal transform** items (`MathsTests.FunctionsTests` 4 + `ManeuversTests.Simple` 3 + …) ⏭ **Next = transform remaining 39 input literals by `(x,y,z)→(x,z,−y)`** (preserve expected values; flag and judge **equatorial degenerate** `lan` expectations separately as conventions) ⇒ all 3 projects green ⇒ **P4** | Batch 3 |
| **5 Type Unification** ✅ **Done (2026-09-28) · deployed `459F7E2B…`** | **U1′**: renamed 6 **NED body constants** `up/down/…` → **`bodyUp/bodyDown/bodyLeft/bodyRight/bodyForward/bodyBack`** (**values untouched**; **139 sites / 10 files** = 9 upstream tests + `Q3.cs`) — §13.6's original ruling (change our world-axis constants) is **superseded**: after the pole flip `DVector3.up=(0,1,0)` is already right; rename the side whose name lied. **U2+U3 merged into one step** (see deviations below): deleted `ThirdParty/MechJebLib/Primitives/V3.cs`, merged its ~55 members **verbatim** into `Base/Core/DVector3.cs`, **adopting upstream semantics on 4 divergent members** (`Equals` NaN equality · `ToString` `[G17]`+`IFormattable`+invariant culture · `normalized` NaN→zero · `Normalize()` NaN→zero+assign `this`); added `_PFL/GlobalAlias.cs` (`global using V3 = PioneerFramework.DVector3;`, **only non-upstream file in that dir**); bumped `MechJebLibTest` LangVersion **8 → 12** (`global using` needs C# ≥ 10). **U4**: deleted both **identity conversion functions** (`OrbitView` pair + 2 `OrbitAdapter` forwards) and **all call sites** — host 39 + two test projects 27 + local helpers 8; **also retired** `DVector3Extensions.cs` (zero callers, members covered by type ⇒ J2 second authority) to `Source/Deprecated/`. **Logged**: 3 READMEs (port modified list / `MechJebLibTest` / `已弃置` ledger) + 4 stale comments (`OrbitView` header, `OrbitAdapter`, `PlanNode`, `OrbitMath` using comment) | **Gate 9/9 green**: 0 errors · **540 warnings = baseline** (no new) · Pure **231** · Integration **120** · Port **6207 green (non-decreasing)** · config · assets 7 · two-build byte-identical · deliverable DLL hash match · **deployed**. **Mechanical criteria**: ① `git grep -nE "\bToV3\b\|\\bToD\b" -- '*.cs'` = **0** (incl. archive) ② double-precision 3-vector **type definition count = 1** (`DVector3`) ③ `V3.(up\|down\|…)` leftover **0** / new name **139** ④ `V3.cs` gone. **Restore point**: `_backups/20260928-post-batch5-type-merge-459f7e2b1fc681fa/` (`Source/` tree + DLL + hash + `说明.md`) | Batch 4 |
| ⚠ **Two Batch-5 Deviations (Logged)** | ① **Merged U2 & U3 into one step**: `M3`/`Q3` ctors/operators **take `V3` params**, and moved `Slerp`/`Outer` call them ⇒ **half-step doesn't compile** (§12.2 split only for criterion granularity) ⇒ merged, single gate. ② **Also retired `DVector3Extensions.cs`** (unlisted in plan): it was a "DVector3 ↔ V3" shim; after merge all 5 members live on `DVector3` ⇒ second authority, zero callers | Both are natural corollaries of the merge, **zero numeric change**; recorded in snapshot `说明.md` and port README | — |
| **6 Ambiguity Removal** ✅ **S1 done (09-30) · S2 done (09-30) · S3 done (09-30)** | S1 naming ✅ (221→175 identifiers / 1482→1210 sites; audit trio green) → S2 seal boundary ✅ (**cross-frame only via 2 doors**: in `FromGameStateVectors` / out `GameFrameStateAtUT`; 25 direct calls rewritten; `OrbitAdapter.StateAtUT` deleted) → S3 type-carried frames ✅ (**frame carriers** `SystemVec3`/`BodyVec3`/`FrameConvert`; 5 `ProjectileInstance` fields + `OrbitState.positionSystem/velocitySystem` **migrated 109→0 then bridge removed**; `positionBody/velocityBody` **lagging copies deleted** (computed properties, change ≤ 1 step, lunar save re-verified PASS)); **zero new warnings** during S3, gate green at every close | §14.1 axes grepped to zero / compiler errors; **new gate step 11 `check-frame-crossing.ps1`** (hand-rolled frame converts 0 · unmigrated read ratchet 0 · absolute frame display-only · carrier registry); DLL `49357A09…` · Pure 207 / Integration 120 / Port 6214 | Batch 5 |
| **7 Multi-Core Scaling** ✅ **Done (09-30): #1–#6 all done** | Unified scheduling primitive ✅ → **#1 ✅ 4.03×** (`TwoImpulse` 12 starts) · **#2 ✅ 4.24×** (ladder planning same-beat prefetch, fingerprint-verified + fallback) · **#3 ✅** (`BurnArc` 7-step scan **6.389 ms** ⇒ parallel; **no nesting**: serial when outer is parallel) · **#4 ✅ 3.85×** (θ coarse sweep 180 dirs) · **#5 ✅ 1.77×** (360-cell recovery grid; delegates run only in serial phase) · **#6 ✅** (combat interpolation cache batching + dead-code cleanup) | Each item's **deterministic reduction** criterion + spike readings down; unified across all 6 = **parallel/serial bitwise identical** (+ speedup/cost readouts) · gate 11/11 · Pure 213 / Port **6221** | Batch 2 + Batch 5 |
| **Side Track** | **Perf dedup & toggles** (P26+N2 · P28 · P29 · P30 · P31 · P33 · P34 · P35 · P36 · P37 · P38 · P39 · P40 · P41 · P42 · P43 · P44 · P53 · P54) + **Render batching (§18.5)** | Per item: bitwise diff + same-scenario reading; render side: **draw call count** + `[帧耗时]` | Non-conflicting with above, insert anywhere |

**Why "Subtraction" goes first**: everything deleted is one less thing later changes have to dodge; "delete clean before editing" is established repo discipline.
**Why "Correctness" precedes "Unification/Scaling"**: R1–R5 are cheap, independent, and **without fixing them, ≥32-group readings are untrustworthy**.
**Why "Pole" precedes "Type"**: once flipped, `GameWorldToAdapter` is identity ⇒ type unification no longer has to preserve frame-conversion semantics (§13.6).

---

## 3. Master Item Table (Deduplicated Single List)

### Correctness (**Exposed only at ≥32 groups** — the mines "unknown N" will step on)

> ⭐⭐ **2026-09-26 Kickoff Audit (the real first step of this batch)**: original table listed only R2/R3/R4/R5; **line-by-line read of `ComputeGroupPhysics`'s call tree + an independent sub-agent enumeration agreed**: there are **9 classes of shared writes** reachable inside the parallel region. Triage criterion (this triage chooses the fix):
> **① Aggregate quantities (commutative/associative) ⇒ atomicize; ② Decision quantities (read-modify-write throttles/toggles) ⇒ remove sharing or move out; ③ Shared containers ⇒ move outside parallel region.**
> Two more items **flagged by sub-agent and rejected on re-check** (recorded so nobody "rediscovers" them): `PerfProbe.Agg*` and `CelestialBodyManager` body-position sampling — called only by `UpdateCombatInterpolation`/`RebuildAllCombatCaches`, **both on main thread** (`RebuildCombatCache` has zero parallel callers).

**2a (Criterion surface) ✅ 2026-09-26**: `SwarmScaleAcceptanceRunner` expanded from 1 variant to 2; the default variant's physics half-fingerprint turned out to be a **"function of tick"** (`EnterCircularOrbit` ⇒ position given analytically by `GetCircularPositionAtTick` ⇒ identical across rounds by construction)
⇒ New Variant B "non-circular (3rd-order Taylor true integration) + simultaneous all-group burn" adds two things:
**① Position/velocity depend on integration ⇒ dropping one step = permanent position error ⇒ criterion shifts from "catches by luck" to "catches reliably";**
**② `HasActiveBurn` is true every step ⇒ R3/R4/R7/R8 criterion surface is actually exercised.**
Both variants produce their own acceptance verdict (variant named in title), **both with positive controls** ("burn path reached" + "thrust actually produced"; **missing evidence marks `Unchecked` and returns, never claims PASS** — `Kind.Coverage` failures don't set `HasFailure`, so using coverage leaves the positive control unguarded, noted in code).

| ID | Action | Criterion |
| --- | --- | --- |
| ~~**R1**~~ ✅ **Reproduced & fixed (2026-09-26)** | **Warmup** (before entering parallel region, single-threaded, call `GetSystemMembers` once per movable group's `CelestialBodyId`) — intentionally **no "warmed set"** (avoids adding a "cache cleared but set wasn't" invalidation point) | **§15.2 reading**: **zero misses** inside parallel region (`CelestialBodyManager.DebugSystemMembersMisses` delta = 0, wired into scale acceptance). ⚠ **Fingerprint criterion catches such races only by luck; direct criterion is mandatory** |
| **R2** | Move bookkeeping of `PerfProbe.SliceBuffer` (**2 static Dictionaries + 3 counters**) and `SliceAlias` (counter) **outside the parallel region** — it's a "group→buffer mapping" invariant **independent of parallelism**, so scan single-threaded **before** entering parallel region (fails before corruption happens) | `SliceBufferShared`/`Mismatch("切片缓冲")` = 0; **and `SliceBufferChecks` delta bitwise identical to before** (semantics must not drift) |
| **R3** | Move read-modify-write of `BurnDiagNextTick` (static throttle) out of parallel body (moved with R4 ⇒ main-thread exclusive) | Static throttle single-threaded; **"which groups get diagnosed" in the same burn window is identical across rounds** (visible via `burnDiagTick` field in Variant B fingerprint) |
| **R4** | **Move entire `[燃烧·诊断]` block to the top of the main-thread result-apply loop** (sample point unchanged: parallel body doesn't write `CurrentOrbit`, main loop writes `group.*` afterward ⇒ reads bitwise-identical values) ⇒ all **8 `Log.Message` calls** in parallel body return to main thread | `git grep "Log\\."` in parallel body returns zero; diagnostic readouts verbatim identical to before |
| **R5** | Add `CelestialBodyManager` parameter to `GetBodyWorldOffset`/`GetBodyWorldVelOffset` (**ref already in hand**) **— audit found 2 more of the same bug**: `SpaceEntity.GetLinkedMapComp` (`Current.Game.GetComponent<SpaceGameComp>()`, 1×/group/step + linear `Find.Maps` scan) and `GetCentralBodyOffset/Velocity` (`GetComponent<CelestialBodyManager>()`, 2×/group/step) | `GetComponent<...>` inside parallel region hits zero; `CompRefHit` rises |
| **R6** | Make `Gooding`'s three public static counters atomic (currently **unreachable** from parallel region ⇒ reserved for Batch 7 parallel planning) **— confirmed by audit**: `Gooding.Solve` has only 2 callers (`SpaceGameComp:3129/3457`, guidance, main thread) | Pure test `GoodingTests` 3 counter assertions remain green; `DebugSeriesCapHits` stays 0 |
| **R7** ⭐ New | **Gravity probe** (found by audit, missing from original table): `PerfProbe.ShouldProbeGravity` is a **decision quantity** (`(++counter & 63)==0`, under threads "which group gets sampled" is nondeterministic ⇒ sample set drifts across rounds) ⇒ switch to **deterministic predicate** (no shared counter); `GravityRootDomain`/`GravitySubBodyDomain` counts and **6 static doubles (incl. min/max)** are **aggregate quantities** ⇒ atomicize (CAS for min/max, commutative by nature) | Variant B 3-round fingerprints bitwise identical; `[验收] 引力场` readings same order as before; `Mismatch("引力场…")` = 0 |
| **R8** ⭐ New | **Body-position probe** (found by audit): `NoteBodyPosHit/Miss`, `NoteBodyLocalPosHit/Miss` counts + `BodyLocalShadow` (count + `Log.Error` only on real mismatch) — reachable via `GetBodyLocalPosition ← AccumulateToRoot ← CollectSystemSources`, **genuinely inside parallel body** | Same (atomic counts; out-of-order logging on real error **accepted**, logged as known) |
| **R9** ⭐ New | `BodySampleCache.Store` slot write is **by design "ref assignment + same-tick idempotent"** (switched from value-type tuple on 2026-09-14 due to tearing) ⇒ **no fix**, **logged**: occurs only when two groups write the same body slot on the same tick with identical value ⇒ harmless; **prerequisite: `EnsureCapacity`/`Reset` never run inside parallel region** (only in `EnsureInitialized`, already pulled to main thread by R1 warmup) | Logged + caught by G1 guard (trips if `Store` ever enters `EnsureCapacity`) |
| **G1** | **Parallel-region guard** (reuses existing `SpaceGameComp.ParallelPhysicsInProgress`, no new `[ThreadStatic]`): assert "not in parallel phase" on all known shared-write paths, **with a positive-control self-test button** (intentionally write once inside parallel region ⇒ guard must fire). **A guard without a positive control cannot distinguish "working" from "never fires"** | Guard count = 0 during Variant B; **positive control must be > 0** (verify both lines in the same game session) |
| **G2** | Expand ledger #22 to "zero allocations **+ zero shared writes** in parallel region" and document the **3-way triage** above (otherwise aggregates keep getting fixed as decisions) | Doc edit |

### Subtraction (Delete / Exclude from Deliverable / Compiler-Enforced)

| ID | Action | Criterion |
| --- | --- | --- |
| **D1** | Delete empty dir `Base/MechJebLib/` | Directory gone |
| **D2** | Delete `OrbitView.CircularOrbitSpeed/CircularOrbitPeriod` (**2nd period authority**, 0 callers) | grep to zero |
| **D3** | Delete `OrbitMath.GetPeriapsisPosition/GetApoapsisPosition` (0 callers) | grep to zero |
| **D4** | Delete `SpaceMapComp.linkedPartId` (**write-only field**, sole reader is a debug log line) | grep to zero |
| **D5** | **Exclude 16 "never executed in-game" files from mod compile** (`ODE/`×9 + `IInterpolant` + `Farnocchia` + `Bisection` + `Newton` + `Vec` + `VecOps` + `ObjectPool`) — kept in repo, recompiled independently by both test projects | All 3 projects build + **6193 green**; ⚠ **regenerate committed DLL + sync CI hash in same batch** |
| **D6** | Make `OrbitMath` `mu` **required** (compiler lists every missing site) | Compiler flags each missing site; **`SVM:258` lunar orbit line using Earth GM** is a live bug |
| **D7** | Delete `OrbitMath` propagation family, move 22 call sites to `OrbitView` | `git grep` to zero; bitwise diff |
| **D8** | Consolidate `ViewFrame.RootPlanetId` into `CelestialBodyManager.GetRootPlanetId` | 5 root-planet resolvers → 1 |
| **D9** | Fix 3 **confirmed-wrong** comments + mark stale handoff table **obsolete** + rewrite port README's "verbatim invariant" | grep zero refs to old claims |
| **D10** | Delete zero-caller code: `RendezvousGuidanceLaw.Compose` · `CwRendezvousCore` · 13 retired `RendezvousGuidanceCore` members · `RendezvousPlanner` window chain | ⚠ **Confirm whole chain has no callers first** (approach path is live, `Gooding` must not be deleted) |

### Performance Quick Wins (**Bitwise Provable / Lower Slope**)

| ID | Action | Why Here |
| --- | --- | --- |
| **P45** | `GetEntityIds()` returns **concrete type** ⇒ eliminates ~25 hot-loop `HashSet<int>.Enumerator` boxings (**3 inside parallel body**) | **One edit, zero semantic change, cheapest in batch** |
| **P47** | Cache `GetComponent` (use existing `GameComponentRef<T>`) + move 2 calls **after geometry early-out** | 6 linear scans/group/step → 0 |
| **P46** | Key `BodySampleCache` by **(body, substep)** or hoist `CollectSystemSources` out of substep loop | Lower Fast-tier `new Sample` from `S×8×B` |
| **P48** | `activeProjectiles.Remove` ⇒ **swap-remove** | Zeroes an `O(P²)` |
| **P49** | Missile-pair broadphase switched to **segment-sphere** (= ledger #21, trigger now considered met) | Zeroes quadratic term for co-cell missile pairs |
| **P51** | `TickDifferenceSync` **`O(T²)` → group once by propellant `O(T)`** (= ledger #9) | Real 60 Hz tick, T player-buildable |
| **S-a** | Cache `CollectSystemSources` **per `(system, tick)`** | **Eliminates `N_group × N_body`, no threads needed** |
| **S-b** | Spread `CombatGrid` full sweep **across 600 ticks** | Smooths 0.1 ms spike (worth more than parallelizing 0.1 ms work) |
| **P32** | Cache `GetAllBodies` family (per-frame `ToList()` → built once at init) | Per-frame GC |
| **P52** | Per-frame allocation list (`SVM:194/641/326/333` · `PFView`) | `[帧耗时]` + zero allocations |

### Performance Dedup & Toggles (**Side Track, Individually Independent**)

`P26`+`N2` per-step boundary dedup (**must not alter cadence**) · `P28` put diagnostics behind toggle (default off) · `P29` measure `MakePlan` before editing ·
`P30` per-frame UI memoization (key = `groupId,pos,vel,tick`) · `P31`/`D7` propagation without `OrbitView` construction · `P33` ladder retry backoff ·
`P34` duplicate propagation inside `OrbitView` · `P35` same propagation computed 4× in diag block · **`P36` diagnostic line has 5 placeholders for 8 args** (bug, fix first) ·
`P37` ladder diagnostic recompute loop (218 km ⇒ 437 `Shepperd` calls) · `P38` Hohmann/Lambert chain dedup · `P39` duplicate `Radius(ut)` ·
`P40` node family & closest approach · `P41` `in` params + add only `_hhat`/`_m0` fields · `P42` allocation list · `P43` duplicate trig ·
**`P44` prune `ChangeOrbitalElement` with current best** (largest algorithmic win, bitwise provable, measurement-free) · `P53` serial-phase dedup (Amdahl) · `P54` incremental `movableGroups` maintenance.

**Uniform criterion**: offline **bitwise diff** (write test before edit) + `test-all` gate + before/after readings on same scenario and machine.

### ⭐ D5 Record: Excluding 16 Files from the **Deliverable** (2026-09-26)

**What was done**: Added 8 `<Compile Remove>` entries to `PioneerFramework.csproj` (SDK implicit glob ⇒ works),
excluding `ODE/`×9 + `Interpolants/` + `TwoBody/Farnocchia` + `Rootfinding/Bisection` + `Rootfinding/Newton`
+ `Primitives/Vec` + `Primitives/VecOps` + `Utils/ObjectPool`. **Kept in repo**; both test projects independently recompile full MJ ⇒ verification still runs.

**Verification (the real point of this step, not formality)**: Passed 3 filter layers before editing —
**①** Inside port: zero retained files reference any type declared in those 16 files (sole hit is a **comment** `// Bisection` at `BrentRoot.cs:173`);
**②** Host side: `\bType\b` (**trailing word boundary**) ⇒ all 0; the 18 `Event` hits are Unity's `Event.current`, unrelated;
**③** CI: **no hardcoded hashes** in `tools/` or `.github/` ⇒ "sync CI hash assertion" is **computed**, nothing to edit.

**Positive control (proves exclusion actually took effect)**: string occurrences of those 7 types in the DLL are **all 0**, while retained types are all >0;
**Release DLL `1,078,784 → 1,034,752` bytes (−44,032, −4.1%)**.
**Gate**: 9/9 green · 0 errors · **544 warnings = baseline** · 231 / 119 / **6201**.
**Restore point**: `_backups/20260926-2131-pre-D5-compile-exclusion-ea9b68846b635913/` (**includes source** — Batch 0/1 edits were uncommitted, so snapshot is the only rollback).
**New DLL**: `659D5D8719227C76…`, deployed.

**Four instrument mistakes I made in this step (all caught immediately, logged as one family)**: path-separator assumption (`grep -v "ThirdParty/"` misses `ThirdParty\…` on Windows) ·
**missing trailing boundary in `\b$t` loop** (`Vec` matched 428 `Vector3`s) · `grep -v "///"` parsed as options by `ugrep` ⇒ **error output read as "0 hits"** · Python non-raw string parsed `\N` in `..\PioneerFramework\…` as Unicode escape.
⇒ **Discipline: every filter layer in a check script needs a positive control** ("I know it's in there, show me it matches"), else **empty output cannot distinguish "really 0" from "my filter/pattern broke"**.

### ⛔ D10 Reclassified: Not "Subtraction", Fails V1 (2026-09-26)

Checked all 4 candidates against D10's own criterion (**V1: zero callers**) — **all have callers**:

| Candidate | Caller | Nature ⇒ Track |
| --- | --- | --- |
| `RendezvousGuidanceLaw.Compose` | `Pure.Tests/RendezvousFlightSim.cs:564` | **Testbench** (A4 control) ⇒ test surface (S5 culling) |
| `CwRendezvousCore` | `Pure.Tests/RendezvousFlightSim.cs:670,685` + `RendezvousGuidanceCoreTests.cs` | **Testbench + tests** ⇒ S5 |
| Retired members `InPlaneTangentialControl` / `AdaptiveThrustCap` | **`RendezvousGuidanceLaw.cs:273/285`** (inside `Compose`) | Reachable only via dead path ✓, but **deletion unit = `{Compose + these members + testbench usages}`** ⇒ still test surface |
| `RendezvousPlanner` window chain | **`DebugTabMenu_PFL.cs:244`** | **Dev menu window** (reachable feature) ⇒ **capability decision, needs user call** |

⇒ **D10 removed from Batch 1 subtraction**, split in two:
**(a) Test surface**: `{Compose, CwRendezvousCore, retired members}` + testbench usages — belongs to **S5 culling**, obeying its iron rule "**replacement before removal**";
⚠ note `RendezvousFlightSim` is a **comparison/simulation testbench**, not a disposable test;
**(b) Capability decision**: the dev-only `RendezvousPlanner` window — keep or delete, ask user.
⇒ **Batch 1 ends here (D1–D9 done; D10 reclassified to logged)**.

### ⭐ D7 Record: **Thinning** Propagation Family (Not Deletion) — Contradiction Resolved (2026-09-26)

**Contradiction**: master table D7 wrote "**delete** propagation family, 22 callers use `OrbitView`", while P31 wrote "**remove construction, call `Shepperd` directly**".
**Ruling: follow P31**, because "delete" goes the **wrong way**: it would push `Shepperd`/`V3` into 22 host call sites,
whereas **restricting `V3` to `OrbitView` and its factories was the user's 2026-09-18 ruling** (`OrbitView.cs:19-20`).

**Approach**: expose a `DVector3` raw-state propagation entry point on `OrbitView`:
`OrbitView.Propagate(DVector3 r, DVector3 v, double mu, double dt) → (DVector3 pos, DVector3 vel)`
(sole implementation remains `Shepperd`), turning both forwarders into **one-line thin forwards** ⇒ **no longer constructs an `OrbitView` just to call `Shepperd` once** (skips full element extraction + near-circular branching).
**Boundary gets stronger**: host layer never sees `V3`/`Shepperd`.

**Pinned bitwise**: added `MechJebLibTest/PropagationEquivalenceTests.cs` — compares **old path** (build `OrbitView` then fetch) vs **new path** (`Propagate` + 2 thin forwards)
across 7 regimes (near-circular `e<1e-6` · elliptic · inclined elliptic · near-parabolic · hyperbolic · large radius + high inclination · **negative Δt**) with `DoubleToInt64Bits` **bitwise** equality,
plus one negative control (`mu = NaN` sentinel still means "default GM").
⇒ **Port cases 6193 → 6201** (+8, non-decreasing ✓), **6201 all green**.

**Also closed D6's logged exception**: both forwarders' `mu` made required ⇒ **zero host CS7036** ⇒ **all 22 call sites were already passing `mu`**,
sentinel default was never used (contrasting with D6's 4 sites that **actually hit** the sentinel). Updated 10 test call sites to pass `Mu` (`Mu == OrbitMath.GM` ⇒ unchanged semantics ✓).

### ⭐ D8 Record: Those 5 "Root-Planet Resolvers" **Answer Three Different Questions** (2026-09-26)

Initially thought to be one duplication; reading showed otherwise — **blindly merging would change semantics**:

| Question | Authority | Notes |
| --- | --- | --- |
| ① **Who is the anchor of the system frame?** | `CelestialBodyManager.GetReferenceFrameId` (first **planet or star** along parent chain) | Matches coordinate convention ("system frame = root planet/**star**-centered, root pinned"); used by 8 physics grid/domain sites |
| ② **Which planet does this belong to?** | `GetRootPlanetId` (first **planet**) | Display grouping |
| ③ **Is the viewed body the launch site's body?** | — (**no authority**) | `SVM:689` currently approximates with "is it the first planet" |

**Done**:
- **① Real convergence**: changed `ViewFrame.BodySystemPosition` anchor from `RootPlanetId(mgr)` (first planet + **hardcoded fallback `1`**) to `mgr.GetReferenceFrameId(bodyId)` ⇒ **render frame and physics share one rule**. Identical values on current body set; old code was **wrong** for star/multi-planet systems (star view would compute "star − Earth"). `RootPlanetId` kept but **re-documented** as "fallback only when no queried body is in hand". ⚠ That hardcoded `1` masked the `GetPlanets()` returning-empty bug for months — noted in comment.
- **② Three hand-rolled sites consolidated**: three "planet→self / moon→parent" snippets in `PFView` (`:506-514` / `:636-643` / `:703-718`) now call `GetRootPlanetId` ⇒ three snippets become one; identical on 1-level hierarchy and more correct for deeper parent chains.

**Logged (undone)**: **③ `SVM:689`** — truly asks "is the viewed body the **launch site's body**", currently proxying with "first planet". Fixing requires **comparing against the launch site's body** (display-only, separate step).

### ⭐ D6 Record: Let the Compiler List Sites — Caught 4 "Silently Wrong GM" Bugs (2026-09-26)

**Approach**: made 7 `OrbitMath` `mu = double.NaN` (sentinel default) parameters **required** ⇒ compiler flagged every missing site.

**Result: 4 sites, all live bugs** (all on **lunar-orbit formations**, since `ResolveGM(NaN)` silently picked default GM = Earth):
- `SpaceGroupVisualManager.cs:258` — **orbit line** computed with Earth GM;
- `SpaceGroupVisualManager.cs:786` — **Pe/Ap markers** computed with Earth GM;
- `SpaceGameComp.cs:2858/2859` — SMA/eccentricity in BLOCKED diagnostics (`mu` was **already computed two lines earlier**, unused).

**Two reusable lessons**:
1. **"Optional parameter + sentinel default" is itself a class of silent bugs**: omitting it doesn't error, it substitutes a different value. **Making it required = letting the compiler build your checklist** (§10.3 pattern, same tactic as `implicit→explicit`).
2. **C# language rule**: optional params must trail required params ⇒ making `mu` required in `(…, int numPoints = 60, double mu)` triggers **CS1737**. Fix: **make `numPoints` required too**; ⚠ **do not** swap parameter order — that silently mis-binds existing positional args.

**Undone (dated logged exception, not overlooked)**: `mu` on `GetPositionAtTimeDelta` / `GetVelocityAtTimeDelta` **stayed optional** — those are the thin forwards **D7 deletes/thins**, changing them then would be wasted work.

### ⭐ Field Record: First Run at ≥32 Groups Caught R1 (2026-09-26)

**This is why Batch 0-4 exists, and a textbook example of "uncovered criterion ⇒ false green".**

**Symptom**: Running "scale acceptance" in-game printed **PASS** (3 fingerprints bitwise identical `09BC39972F0DD5E1` ×3),
**yet the same log contained 277 `IndexOutOfRangeException`s + 90 `AggregateException`s** ⇒ **PASS was pure luck**.

**Stack (decisive)**:
```
IndexOutOfRangeException at Dictionary.TryInsert
  ← Dictionary.set_Item ← CelestialBodyManager.GetSystemMembers      ← writes systemMembersCache[rootId]
  ← CollectSystemSources ← ComputeGroupFieldAccelJerk ← ComputeGroupPhysics
  ← SpaceGameComp.<UpdateAllMovements>b__0 ← Parallel.ForWorker      ← **inside parallel body**
```

**Mechanism**: `EnsureInitialized` is gated (`if (initialized) return;`) ⇒ cache clears once, then fills lazily per root.
⇒ **On the first physics step needing gravity, 64 groups hit the empty cache simultaneously** ⇒ 64 threads call `set_Item` on the same `Dictionary` ⇒ **guaranteed crash** (not "maybe"). Because it crashed in the parallel body, those iterations left `physicsResults[i]` **unassigned** ⇒ step results dropped ⇒ those groups' `CurrentOrbit.position` **skipped one update**. That is one mechanism behind "different fingerprints across rounds".

**⇒ Two resulting disciplines**:
- **Symptom criteria catch races only by luck; add direct criteria**: fingerprint (symptom) shows up only when the dropped step lands in the window; R1's **direct criterion = zero misses in parallel region** (implemented). **Direct criteria should be standard for R2–R5.**
- **"Red errors in log with all criteria green" must be treated as FAIL** — exactly this case; green criteria alongside 277 errors means criterion granularity is too coarse.

**Fix**: warmup + direct criterion (DLL `39144BEBBC5D12FB…`).
⚠ **Unverified item**: post-fix in-game reading (expected: **zero exceptions** + zero misses + 3 identical fingerprints) awaiting user run.

### Enumeration Action (**Zero behavior change; fixes nothing, produces a todo list**)

| ID | Action | Output |
| --- | --- | --- |
| **E1■** | **Change `implicit operator Vector3(DVector3)` to `explicit`** (`DVector3.cs:84`) | Compiler flags **every implicit narrowing** (2 verified: `BoardingManager.cs:474` · `SpaceGroupVisualManager.cs:636` + `:638`). **Must fix all flagged sites before committing**, else build is red. ⚠ Explicit `(Vector3)x` casts unaffected ⇒ **zero runtime behavior change** |

> ⚠ **Previously omitted from this doc** (evidence file §11.6 marked it "the only prerequisite action, zero behavior change, can be done first", missed when merging). Spotted and restored during 2026-09-26 Batch 0 check.

### Unification

**Pole (P1–P5)**: flip port to +Y (12 clean transforms / **4 delicate sites, riskiest is `Astro.cs:707-760` equinox block** — bare `[2]→[1]` swap **compiles, looks plausible, is wrong** ⇒ **use 501-seed round-trip as canary**) + ~57 test literal transforms + host `GameWorldToAdapter` becomes identity.
🔴 **Do NOT touch `V3.up/down/left/right/forward/back`** (NED body conventions, not world pole; currently **same value** as `zaxis`/`northpole` ⇒ blind replace silently breaks things).

**Types (U1–U4)**: U1 rename `worldUp` (**no longer needed after pole flip**, see §13.6) → U2 move `V3`'s ~55 members into `DVector3` **adopting `V3` semantics** (`Equals` NaN / `ToString` `[G17]`) → U3 delete `V3.cs` + `global using` alias + `MechJebLibTest` LangVersion 8→12 → U4 clear 62 `ToV3`/`ToD`.

**Ambiguity Removal (S1–S3)**: naming (one name per frame; **ban `World`/`Unity`/`Local` as frame tags**) → seal boundary (demote converters to `private`, keep only 2 production doors) → **type-carried frames** (thin struct per frame wrapping the same `DVector3`).

### Multi-Core Scaling (Batch 7)

**Unified scheduling primitive** (`ThreadSafety/` already exists, empty): `For<T>(count, body, results)` + **`ShouldParallelize(count, costPerItem)`**
(existing `PARALLEL_PHYSICS_MIN_GROUPS = 32` **checks count only, wrong at both ends**) · `MinIndex` (**only allowed aggregator**) · Snapshot/Commit convention · parallel-region guard.
**Candidates**: #1 `TwoImpulseTransfer` 12 seeds (≤4320 Lamberts, **no R6 needed**) · #2 **batch-parallelize 3 planner calls** (`MakePlan`/phase sweep/`PlanRecovery`) ·
#3 7-step phase sweep · #4 180-dir θ coarse sweep · #5 360-cell Lambert grid (**needs R6**) · #6 batch `RebuildCombatCache` gravity sampling.
**Render side (§18.5)**: `DrawOrbitPath` calls `DrawMesh` per point (≤180/orbit/frame) ⇒ **procedural mesh / instancing**, criterion = draw call count + `[帧耗时]`.

---

## 4. Ruling Table (**Decided, Not Pending** — Prevent Re-litigating)

| Item | Ruling | Reason |
| --- | --- | --- |
| **GPU-accelerated maneuver planning** | ❌ No | Element count 10¹–10³ (off by 2–3 orders) · **data-dependent convergence = worst divergence shape** · whole repo is `double`, consumer GPUs have FP64 at 1/32–1/64 of FP32 · **nondeterministic GPU reduction breaks our entire test harness** · requires two implementations, uncovered by headless tests |
| **GPU elsewhere** | ✅ Render side only | Uniform per-vertex, branchless, single submit, no readback, outside determinism criteria; existing shader pipeline precedent |
| Pole flip | ✅ Yes, toward **+Y** | +Y makes the RimWorld boundary **zero-conversion**; +z forces permanent conversion at tile/render |
| U-11 unit scale | ❌ **Withdrawn, not debt** | Two independent viewports with their own scaling (`PFView` has its own camera & `SceneLayer`; `UnitsPerMeter` appears 0× in `PFView`) |
| Ledger 20②③ (lightweight cruise / no formation dissociation) | ❌ No | Changes **gameplay semantics**, not a performance issue |
| In-place parallel `NextClosestApproachTime` | ❌ No | 160 `Separation` calls ≈ 10–20 µs, **below any useful parallel grain** |
| Parallel collision resolution | ❌ **Never** | **Order-dependent ⇒ parallelizing alters physics** |
| Parallel floating-point reduction | ❌ Never | Nondeterministic reduction order ⇒ nondeterministic results ⇒ breaks same-scenario comparison |
| `[ThreadStatic]` to fix shared cache | ❌ Never | Gives each thread its own copy, **still reads wrong values**; allowed only as guard flag |
| `GetEntityIds()` returning per-step snapshot array | ❌ No | Trades per-step allocation for safety, eating P45's gain |
| Concurrent queue drain for `Log.Message` | ❌ No | Only moves reordering and overhead elsewhere; right shape = put into existing `GameProgressResult` |
| F3 boxing / F4 zero-execution port code | ❌ No | F3 not hot and conflicts with U1; **F4 executes 0× on live paths** |
| Batch-shrinking condition (old) | ❌ **Withdrawn** | Criterion changed from "current share" to "slope vs N" (§15.1) |

### Deferred (**To Do, Later** — Distinct from "Decided Against")

#### E1 Merging the Two Lambert Solvers (**User 2026-09-26 ruling: defer**)

**⚠ Correcting my original rationale.** I previously wrote "both are live, merging means re-running two baselines" — weak, and not the real blocker.
**The real blocker: their coexistence is itself a verification instrument.**

**Evidence (read this round)**: `Source/MechJebLibTest/LambertTests/GoodingShim.cs` — exists **only in the test assembly**,
forwarding the 6 `Gooding.Solve` calls in verbatim-ported `IzzoTests` **to our own `PioneerFramework.Gooding`**.
Its header says: *"so upstream's criterion of **two independent Lambert solvers cross-checking each other** still holds"*,
and clarifies it is **not a shadow type** (implements no math, only converts types, never coexists with production code).

**Quantified**: `IzzoTests.cs` has **4 `[Theory, MemberData]` × 250 seeds = 1000 cases**;
**`RandomPositionsComparedToGooding` (`:165`) is the cross-check — 250 cases × 6 geometries (`:181/186/191/196/209/214`)**.
⇒ Merging would **eliminate those 250 cases**, violating "cases non-decreasing" (231/119/6193).

**⇒ Prerequisite (the actual first step of this task)**:
**Replace that oracle with one that doesn't need a second solver** — given `(vi, vf)` from the surviving solver,
**forward-propagate `(r0, vi)` by `dt` with `ODE/`'s `DP5`** and assert landing hits `rf`.
(K1 already designates `ODE/` as the **numerical reference of the verification layer**.)
This is **stronger** than "two implementations agree": it checks the **defining equation itself**, not whether two implementations share the same bug.

**Which survivor (only decision needed when time comes)**:

| Option | Call sites to change | Preserved | Cost |
| --- | --- | --- | --- |
| **Keep `Gooding`** (rec.) | **1 site** (`TwoImpulseTransfer.cs:79`) | Our **2 guardrails** (`MAX_SERIES_ITER=200` · `MIN_VALID_SPEED`) | `IzzoTests` needs a reverse shim (those 750 cases become "more Gooding tests", not wasted) ⇒ **case count preserved** |
| Keep `Izzo` | **5 sites** (incl. **ladder Intercept default** & approach mode) | — | Loses 2 guardrails ⇒ **must add exception handling at 5 sites** (`Izzo` throws on non-convergence, `Izzo.cs:291`); plus rerun 2 baselines + **in-game re-acceptance** |

**Triggers (start when any hits)**: ① a 3rd call site appears; ② right after `R6` (atomicizing `Gooding` static counters);
③ a change touching `TwoImpulseTransfer`'s search structure (e.g., §17.4 #1 parallelization).

**F-group reclassified (**do it**, with measurement + rollback point + inline notes)**: F1 `period` uses `_sma` · F2 consolidate 4 sma/ecc into `Astro` · F6–F12.
They are not "deviations", they are **unification in the U-7 sense**; **none in F-group has a test pinning the trailing bits**.
Exception: **F5** (`Math.Pow(x,2)→x*x`) depends on runtime `pow`, still must be pinned offline first.

---

## 5. Red Lines & Discipline (Consolidated)

1. **One step = one mechanism**. Incomplete without all four: write mechanism / write probe ("unprobeable" is legal if explicitly logged) / run tests (0 errors + 0 new warnings + **cases non-decreasing**) / regression check (record baseline before, compare after).
2. **Write the diff test before editing**. Run bitwise diffs on the **real input domain**, covering historically fragile regimes (near-circular `e<1e-6` · parabolic · hyperbolic · large radius ratio · out-of-plane).
3. **Verify the verification instrument itself**. On red, suspect the instrument first (11 instrument incidents in this repo).
4. **Whenever "used to work, now doesn't"** ⇒ **revert deviation and restore trunk first**, never layer new patches over old ones.
5. **Iteration count is not a convergence criterion**; **pause after every batch** to review readings.
6. **No new gray zones**: either finish it or rule it out with reasons — **no "TBD / logged idle"**.
7. **Criteria must be mechanically checkable** (grep to zero / compiler error / single authority), not "looks unified".
8. **Every axis/judgment must cite lines actually read**; hearsay must be tagged "not personally verified".
9. **Before claiming "this will break many tests", count the exact number** (twice overestimated this session, both times without counting).
10. **Probes never enter PASS/FAIL**; **deployment is not automatic** (`test-all.ps1` writes repo only; game dir needs `Deploy-LiteToGame.ps1`).
11. **Confirm Release DLL before measuring** (`Check.Finite` family is active in Debug) and **disable detailed logging**.
12. **Create a new restore point after batches that change the DLL hash**. Already happened: **Batch 0 (2026-09-26, `AA56D1AB…` → `A373E55B…`)**; upcoming: **D5 (csproj exclusion)** and **Batch 4 (pole)**. Batch 0 rollback remains `_backups/20260926-1451-pre-ambiguity-sweep-AA56D1AB064DE8D2/` (its DLL is pre-Batch-0 ⇒ single unambiguous choice); **must create a separate point before D5**.
13. **In async acceptance runners, align "rounds" to the physics beat** — **never wait by real tick count**, wait by **physics-step count** (observe changes in `TimeScaleManager.GetPhysicsTick()`), anchored at the **object's start** (waiting 4 ticks after setup was still wrong). Reason (2026-09-26 measured): physics steps fire every 2 ticks, so `round period = wait + run + 1` easily hits an **odd tick** ⇒ phase flips every round ⇒ **alternating rounds differ by 1 step** ⇒ false-red fingerprint that **looks like non-reproducible production code**. Two companion rules: ① **must include a "step count identical across rounds" self-check**; ② **log each round's step count and physics tick** (diagnosable from log without rerunning). **13b/13c/13d (3 more, all hit by myself same day)**: **13b never hash absolute clock values** — `circularStartTick` ("tick at setup") differs across rounds by construction (77/107/137), making every round "unreproducible". ⇒ Convention: **absolutes go in readouts, covariates go in hashes**. **13c instrument name must match what it actually measures** — counting `GetPhysicsTick()` changes measures **tick span** (changes every real tick), not physics steps; misnaming lies. If proxying steps via tick span, document the ratio (`steps = floor(span / UPDATE_INTERVAL_TICKS)`). **13e (2026-09-26, broke a production file myself) when editing via script, assert every anchor is unique** — "take first match" slices hit **other** calls with the same name: anchoring on `Log.Error(string.Format(` hit the line inside `EnsureInitialized`, moving the guard into the wrong method and leaving the real write unguarded. ⇒ Discipline: `assert s.count(anchor) == 1`, **prefer unique surrounding context as anchor**. (Compiler caught it this time; if it had compiled, it would have been a silent mis-edit.) **13d pinpoint in one shot** — hash and dump **share the same field table**, so "fingerprint differs" always names the exact field; dumping only pos/vel leaves vague conclusions ("diff in an undumped field").

---

## 6. Deliberation (**Self-Critique of This Plan, Two-Round Reflection per §0.3**)

### 6.1 Round 1: Critique (Over-claiming / Omissions / Contradictions / New Gaps)

1. **The plan itself is turning into what it wants to eliminate.** 1682 lines, 18 sections, five numbering schemes (P/R/U/A/C/F/B/S/D/K/T), a dozen "withdrawn/reclassified". ⇒ **Most important finding**: an unreadable plan equals no plan. **Fix: this file is the sole executable surface; original file demoted to evidence.**
2. **"Target N" undefined ⇒ §15.1 criterion undecidable.** Violates repo ban. **Fix: default 256 groups + 2 acceptance bars, vetoable.**
3. **R1–R5 criteria are empty in current gate.** They fire **only at ≥32 groups**, which `test-all` and existing scenarios aren't ⇒ **no criterion can prove the fix worked**. **Fix: Batch 0 must build a ≥32-group scenario before Batch 2 starts.**
4. **Only one restore point while ≥2 batches change DLL hash.** **Fix: Red Line 12.**
5. **Haven't personally verified U-2's 3 silent narrowings** (relied on hearsay) yet put them in criteria. **Fix: verify in Batch 0.**
6. **Ordering conflict**: original doc fixed "§13 pole before §12 types", but relative order of §11 naming / §16 correctness / §10 subtraction lived only in prose. **Fix: locked in the eight-batch table with 3 reasons.**
7. **Batch 7 overlap between #1 (`TwoImpulse` 12 seeds) and #2 (batch-parallelize 3 planner calls)**: #2 wraps #1's work. **Fix: layer them — #2 outer (cross-group), #1 inner (cross-seed); do #1 first (no R6, independent), then wrap with #2.**

### 6.2 Round 2: Reflecting on the Critique (Overstated? Miscalculated? Missed Worse?)

- **Is #1 overstated?** — Partly. "Line count" isn't a sin; **"two statements of the same thing (original + this doc)" is the real risk** (two authorities). ⇒ **Hard rule**: **all future edits go only into this file's table; original file takes no new conclusions, cited only as evidence.** Without this rule, #1 recurs.
- **Is #3 wrong?** — No, it's **worse than stated**: two of R1–R5 (R3 static race, R4 8 cross-thread logs) cause **nondeterminism**, which destroys the foundation of **"same-scenario same-machine before/after"** across the whole repo. ⇒ **It's not just "missing a criterion", it's "missing the criterion's criterion"**: the **primary acceptance of the ≥32-group scenario is reproducibility** (identical readings over N runs), not performance. Added to Batch 0.
- **Missed anything bigger?** — Two items:
  1. **Both Batch 1 (D5, D6/D7) and Batch 4 (pole) change the DLL hash.** One restore point forces an either/or rollback. ⇒ **Fix: separate restore point per hash-changing step.**
  2. **Nobody reviews the reviewer.** Both big changes (pole, types) judge themselves by upstream tests green — yet both **edit upstream test files** (~57 literal transforms, LangVersion). **Same author edits tests and impl** ⇒ classic "self-check shares impl bugs". ⇒ **Fix: Batch 4/5 require an independent cross-check** — regenerate expected values for those ~57 cases using an **unmodified upstream copy** (`D:\tmp\MechJeb2`), not just "turns green after edit". **Sole new hard requirement from this deliberation.**

### 6.3 What Changed Due to Deliberation (**Checklist**)

| # | Change |
| --- | --- |
| 1 | Split out this file as **sole executable surface**; original demoted to evidence, **new conclusions only go here** |
| 2 | **Target N default 256 + 2 acceptance bars** (vetoable) — turns undecidable criterion into decidable |
| 3 | Batch 0 adds **"≥32-group acceptance scenario"**, primary criterion = **reproducibility**, not performance |
| 4 | Red Line 12 changed to **"separate restore point per hash-changing step"** |
| 5 | Batch 4/5 add **independent cross-check** against unmodified `D:\tmp\MechJeb2` for the ~57 expected values |
| 6 | Batch 7 layered: #1 inner (seeds) first, #2 outer (cross-group) wraps it |
| 7 | Batch 0 verifies U-2's 3 silent narrowings firsthand |

---

## 7. Current Status in One Sentence

**Inventory done, criteria closed (except U-4 azimuth awaiting ruling), zero lines of code edited.**
**Batch 0 done** (2026-09-26): baseline logged · U-2 verified (3 → actually 2) · target N default 256 · **≥32-group scenario built & passed gate** (`SwarmScaleAcceptanceRunner`, 64 groups × 3 rounds × 30 steps, checks "3 physics fingerprints bitwise identical").
**⚠ Current DLL `A373E55B8F144941…`** (changed by Batch 0; `AA56D1AB…` is pre-Batch-0). Deployed to game directory (byte-identical).
**⏳ Pending user action**: run "规模验收" in-game and report verdict block (debug tab `PFL 测试` → `00 验收` → "规模验收").
**Deferred 1 item**: E1 merging the two Lambert solvers (user ruling "later"; **prereq = replace the 250-case cross-check oracle with `DP5` propagation residual**, then just pick which survives).
Restore point: `_backups/20260926-1451-pre-ambiguity-sweep-AA56D1AB064DE8D2/` (gate 9/9 green · DLL `AA56D1AB064DE8D2…` · deterministic build verified).
**Next action = Batch 0** (log baseline · verify narrowings · set target N · build ≥32-group scenario).

---

## Status Update (2026-10-01, Backfilled from Handoffs & Memory; Status Only, No Criteria/Rulings Altered)

**Batches 0–7 all complete** (rows in the table above are outdated; actual state below):

| Batch | Doc Said | **Actual** (evidence in handoffs) |
| --- | --- | --- |
| 4 Pole Unification +Y | 🔄 In progress: P1 ✅ | ✅ **P1–P5 all done (2026-09-28)** (`GameWorldToAdapter` now identity; host correctness backed by P4 structural criterion + 4 in-game checks) |
| 5 Type Unification | ✅ | ✅ Done (`V3` merged into `DVector3`; `DVector3Extensions` retired) |
| 6 Ambiguity Removal | S1 ✅ | ✅ **S1 + S2 boundary sealed + S3 type-carried frames all done (2026-09-30)** (cross-frame only via 2 doors; `OrbitState` carries frame types; lagging copies deleted) |
| 7 Multi-Core Scaling | #1–#6 ✅ (#1 said 4.03×) | ✅ All 6 done; **#1 corrected to 6.07×** (old baseline reading) · plus **① outer retry parallel (doubling batches)** + `ParallelOps` criterion |
| Gate | 9 steps | **11 steps** (added `check-def-fields.ps1` and frame-crossing audit `check-frame-crossing.ps1`) |
| Tier-3 goal "Full Unification" | Only **U-4** pending | ⏳ **Still the only truly pending ruling** (U-4 azimuth direction) — other 11 axes green, U-11 withdrawn, U-13 excluded |

**New items outside this doc, 2026-09-30 → 10-01** (not in original 8 batches; see `DesignNotes/交接-20260930-*.md` §10.x):
1. **Perf baseline correction**: all Batch 7 absolute timings were **Debug**; game (Release) is 2–6× faster;
2. **`BurnArc.Steps` 400 → 100** (single phase sweep 1.07 → 0.31 ms, **3.6×**), plus added the previously **missing** numerical test `BurnArcPhaseChoiceTests`;
3. **② warm start**: Monte Carlo measured 1.65–2.95× faster, but **end-to-end criterion red** (initial guess pushed window back up to 2 orbits) ⇒ **rejected & reverted whole tree**; ③ render batching **rejected on readings** (65 draws → 6.3 ms, count × unit cost doesn't hold);
4. **Rendezvous terminal (new main line)**: new "position+velocity joint" law `TerminalRendezvousLaw` + **entry gate/kill line = braking distance `2v²/(2a)`**, using the **existing** correction-burn channel & 10 s terminal cadence ⇒ **Earth low-thrust went from "58 BLOCKEDs, burned dry" to "2.0 km / 4.9 m/s converged, BLOCKED=0"** (criterion still 2 km, unrelaxed);
5. Instrumentation: frame/physics-step **spike attribution** (GC ruled out, blamed guidance) · `[交会·轨迹]` paired readouts · fixed one **false-red instrument** (5 s quantization in independent recompute).
