> [English Translation](#english-translation)

# 交接-20261021 —— 多part 碰撞性能复核 · 10 km/s 修复 · 配对完备性缺口

> 前件 = `Handoff-20261017-MultiPart-Collision-AngularMomentum-Done.md`（§1–§64 是 10-17/10-18 的转动/多part/碰撞底层线）。
> 本件覆盖 2026-10-18 晚 – 10-21 的**碰撞性能复核、10 km/s 漏撞修复、下一轮优化方向与正确性检验**。
> 文件名日期 = 最近一次编辑；本件是活文档，后续再改请按规矩改名。
> **2026-10-21 改名**（原 `交接-20261019-多part碰撞性能与配对完备性.md`）：追加 §11.34（OBB 窄相尾延迟修复 + 合并件冒烟）。

**状态一行**：`test-all` **11/11** 全绿 · 变异 **32/32**（CombatManager 九条本批已复跑）· 交付件 `1.7/Assemblies/PioneerFrameworkLite.dll` = **`61B7179EF7E07FC8…`**（2,238,976 B；仓库 + 游戏目录同哈希，**已部署**）· 测试 **813 纯数学 / 779 游戏 / 6253 移植面**（207 警告）· **✅ 合并件（`A2504E45…`）游戏内冒烟已过（多part 12/12、复杂碰撞 32/32、256 长条、10 km/s）** · **✅ 2026-10-21 碰撞窄相尾延迟收口**（`0D6FA963…`）· **✅ 交会引导 9–21 ms 归因 = tier0 分层编译，加载期预热已落（`61B7179E…`）**：①OBB 分支 AABB 前置排除（台架成立，256 长条场景无姿态件用不上）；②真凶 = `part盒重组` 每步三轴排序（18 KB/步垃圾）⇒ 轴序惰性化，游戏内 `最深对` 最慢 **1.5–2.1 ms → 0.10–0.16 ms**、`船对` 平均 83–90 → 66–71 µs · 分支 `master`，HEAD `3bb4aee`（本批未提交）。

> **2026-10-19 续轮**：§3.1 的配对完备性缺口已修（扫掠覆盖注册 + 停船收缩 + 传送保护），新增 4 条台架与游戏内「相邻格对穿」按钮；**游戏内已复验：相邻格对穿 `vRel=10000` 命中并爆炸，旧 10 km/s 仍爆炸，256 长条读数与旧件一致，多part 12/12 + 复杂碰撞 32/32 PASS**。
> **续轮第二批（尖峰优化，§4.5）**：调试/巡检调用点闸门 + 读档期预热（引力源表首次构建 2.6ms、两个未计时 apply 方法的 JIT）；AABB 平移复用因 1 ulp 不逐位一致已拒绝。**待下一次热态日志确认碰撞帧降幅**；下一步 = PerfProbe 子段计时（见 §5）。

---

## §0 现场速览

| 项 | 值 |
|---|---|
| 本线起点 | 用户 2026-10-19：「碰撞是不是优化又不行了」→ 性能复核；随后「10 km/s 能不能撞上」→ 漏撞修复；最后「先备份，写交接，下个对话开工」 |
| 当前交付件 | `9FB59A258ED9959DC24CB27580BE42848F2FA2C78C40811DAE4015831AE5BFB2`（1.7 仓库 + 游戏目录同哈希，已部署） |
| 闸门 | 11/11：Debug 构建 · 496 纯数学 · 576 游戏 · 6251 MJ · Def 校验 · 帧系审计 · 1.6 冻结线 · 确定性 Release 双构建同字节 · 交付件同步 |
| 变异 | 30/30（变异必红、还原逐字节同；新增 M27 扫掠覆盖并集、M28 part 轴序 EntityPosition、M29 256×256 护栏、M30 CCD 原位平移） |
| 备份 | 旧备份 `_backups/20261019-1236-多part碰撞性能与10km高速-源码快照/`（配对修复前快照）；本轮改动尚未重新备份 |
| 本轮游戏内（旧件） | 256 件长条对撞：`初始接触=8 末接触=0 位置迭代=2`；碰撞后 300 步 **平均 25.0µs / 最慢 55.9µs / >2000µs 尖峰 0**；10 km/s 命中并爆炸（半径 13,848 m / 2.5e10 J）；80 m/s 命中并爆炸（半径 8,234 m / 1.6e6 J） |
| 本轮游戏内（续轮 12:59） | **相邻格对穿**：`prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) vRel=10000 ⇒ 爆炸`（半径 13,848 m / 2.5e10 J / 损伤 Part=2）；旧 10 km/s 仍爆炸。**256 长条**：`1/1/8→0`、位置迭代 2、vRel 6.0/4.4/4.4（与旧件一致）；碰撞后 300 步 **平均 20.9–23.6µs / 最慢 37–51µs / 尖峰 0**（含碰撞的窗口 31.5µs / 最慢 1526µs / 尖峰 0）。多part 12/12 · 38 不变式 0 破坏 · 51 值判据 0 出界；复杂碰撞 32/32。唯一 ERROR = 原版 `cof.moretorture` packageId 重复 |
| 已知正确性缺口 | **已修并已游戏内复验 PASS**：`EnumerateShipPairs` 改为按「上一步当前格 ∪ 本步当前格」扫掠注册配对；4 条台架绿。详见 §3.1 |
| 未提交 | 全部工作区改动（含本交接件）未 commit/push；用户明确不要问提交/推送 |

### 0.1 开工第一步（下一对话）

1. 读本件 + 记忆里的 `live-handoff-pointer`（已指向本件）。
2. 核对身份证：`1.7/Assemblies/PioneerFrameworkLite.dll` 的 SHA256 是否为 `92FB9460…`；游戏目录是否同哈希（已部署）。
3. 跑一次 `tools/test-all.ps1`（必须用本仓本地 SDK，见 §7.1）。
4. ✅ **游戏内复验已过（2026-10-19 12:59）**：新按钮「相邻格对穿」爆炸；旧 10 km/s / 256 长条 / 32 复杂碰撞均无回归。
5. 下一步 = §5 第 2 项（PerfProbe 碰撞子段计时 → 按读数优化）。

---

## §1 本轮完成清单

### 1.1 碰撞宽相性能复核（2026-10-19 上午）

用户问“碰撞是不是优化又不行了”。先量后改：

- 旧读数：日志里 `碰撞=1106µs`（Debug + PerfProbe 探针步的整段值；含 part AABB 收集/组级判定，不等于纯碰撞）。
- 台架（Release，`CollisionContactBench`，256×256 长堆叠）：

| 项目 | 优化前 | 优化后 |
|---|---|---|
| `CollectPartContacts`（每轮位置投影都调） | 445 µs | **78–87 µs** |
| 最深 part 对（生产路径） | 420–429 µs（SAP 事件排序） | **70–71 µs**（有序双指针） |
| `CollisionSolver` 8 接触 × 6 迭代 | 8.2–9.4 µs | 不变 |

改动（都在 `CombatManager`，语义不变）：

1. **裁剪盒预过滤缓存**：`contactFilterA/B` 字段；`CollectPartContacts(..., filterA, filterB)` 先用组交集裁剪盒把 part 缩到少量，再窄相；逐对 `OverlapsClip` 从 n² 次降到 n 次。
2. **有序双指针接触收集**：`TryCollectContactsBySortedSweep`。part 列表沿扫掠轴本来有序（长堆叠按 Y 收集）时，双指针 O(n+k) 枚举区间相交对；不有序才退回 SAP。SAP 仍保留（`CollectContactsBySweepAndPrune`）。
3. **有序双指针最深对**：`DeepestBySortedSweep`。同样先试有序双指针；列表不单调才走原 SAP。结果仍交 `ConsiderPartPair`，并列深度按 `(A.Order,B.Order)` 裁决 ⇒ 与嵌套/SAP 逐位一致。
4. 抽出 `TryPartContact` / `AddContact`，供嵌套、SAP、有序三路共用。

对拍：`CollisionBroadphaseEquivalenceTests` **8 条全过**：有序命中、乱序回退、随机单调（升/降），最深对/接触集合与 `forceNested` 基线一致（深度、接触点、法线逐位同）。

### 1.2 10 km/s 漏撞修复（2026-10-19 中午）

**症状**：10 km/s 演示日志 `[碰撞枚举] t=484 距离=19200m`，之后 319200/619200/… 持续增大，没有 `[ShipCollision]`/`[爆炸]`——整场漏撞。

**根因（两条）**：

1. 新组第一次被 `SyncAllShipsToGrid` 看到时已经在本物理步末尾 ⇒ `shipPrevPositions` 为空，首步扫掠段退化成当前点；2 s × 10 km/s = 20 km，一步直接跨过 800 m 间距。
2. 组级球快筛只看**步末距离**（19.2 km ≫ 半径和 ~14 m）⇒ 在扫掠判定之前整对 `continue`。导弹对本来有豁免，普通船没有。

**修复**：

- `SpaceGameComp.RegisterGroup` 在确认入战斗网格后调 `CombatManager.NoteGroupSpawned(group)`：把**出生位置**记入 `shipLastPositions`（已有记录不覆盖），首步 `prev` 即出生点。
- 球快筛改为 `SegmentHitsSphere(relStart, relEnd, rr²)`：看相对路径线段到原点的最近距离，不再用步末点。导弹豁免保留。
- `OnGroupDestroyed` 顺手清 `shipPrevPositions` / `groupCollisionCache`（原来只清 `shipLastPositions`）。
- 纯函数台架 4 条：穿越原点命中、路径擦过半径内命中、半径外不命中、静止在外不命中。

**游戏内复验（交付件 `3088C056…`）**：

- 10 km/s：`[TOI诊断] prevRel=(800,0,0) curRel=(-19200,0,0) stopRel=(8.1,0,0) n=(1,0,0) vRel=10000 ⇒ 爆炸`；`[爆炸] 半径=13848m 能量=2.5e10J 损伤Part=2`。
- 80 m/s：`[爆炸] 半径=8234m 能量=1.6e6J`。
- 10 km/s 碰撞帧整步 12.8 ms，其中 `碰撞=1214µs`（含爆炸/伤害/AoE），其余为 Debug 探针的预取建表 2903µs + 残差 9231µs ⇒ 一次性事件，不是持续尖峰。
- 80 m/s 之后 300 步汇总：平均 17.9µs、最慢 37.9µs、>2000µs 尖峰 0 步。

### 1.3 256 件长条实机性能

`[ShipCollision] G7 vs G8` 三次接触：

- 第 1 次：`初始接触=1 末接触=1 位置迭代=1 接近速度=6.0`
- 第 2 次：`初始接触=1 末接触=1 位置迭代=1 接近速度=4.4`
- 第 3 次：`初始接触=8 末接触=0 位置迭代=2 接近速度=4.4`

之后 300 步滚动汇总：**平均 25.0µs/步、最慢 55.9µs、尖峰 0 步**。结论：当前宽相/窄相在 256 件场景已不是热点。

### 1.4 多part 其他场景读数（同一日志）

- 形状对撞 G5/G6：`初始接触=3 末接触=2 位置迭代=2 接近速度=4.0 e=0.20`——解析 Sphere/Box/Cylinder 接触生效。
- 多点对撞 G3/G4：零速后仍有一段约 1 秒的“每次只推一点”的分离尾巴（overlap 40→19 m, vRel=0），最终结束；不是性能尖峰，但体验上可再收。
- 无 PFL 异常；唯一 ERROR 是原版 mod 列表重复 packageId（`cof.moretorture`），与本线无关。

---

## §2 碰撞系统现状（代码级）

### 2.1 主入口与顺序

`SpaceGameComp.GameComponentTick` → `CombatManager.OnPhysicsStepCompleted`：

```
UpdateProjectiles()
UpdateWeapons(currentTick)
SyncAllShipsToGrid()          // 更新细网格/上一步位置
CheckShipCollisions()         // 船-船（CombatGrid.EnumerateShipPairs）
ManageProjectileTimeScale()   // 射弹在飞/导弹终末 → Combat 档
```

`SpaceGameComp.UpdateAllMovements` 的物理步长：

- `dtSeconds = UPDATE_INTERVAL_TICKS(2) × TimeScaleManager.PhysicsSpeedMultiplier`
- Normal = 2 s/步；Combat = 1/60 × 2 = 0.0333 s/步；Fast = 8 × 2 = 16 s/步（`SubSteps=8` 时每子步 2 s）。
- 物理步固定每 2 个真实 tick 跑一次 ⇒ **每秒 30 步**，不随流速变；降速只改 dt，不改步频。

### 2.2 CombatGrid（区块系统）

文件：`Source/PioneerFramework/SpatialIndexing/CombatGrid.cs`

- `FINE_CELL_SIZE = 20000.0`（20 km）。
- 每帧 `Dictionary<int frameId, SystemGrid>`；`SystemGrid.cells: Dictionary<(cx,cy,cz), FineCell>`。
- **Group 多格注册**：`CoverBoxOf(min,max)` 用 `floor(min/cell)`、`floor(max/cell)` 得到闭区间格盒；`AddShip` 把 Group 加进格盒覆盖的每一个 `FineCell`；`shipCoveredCells[ship]` 保存 6-int `CoverBox`。
- **扫掠覆盖（2026-10-19 续轮）**：`shipCurrentCells` 存上一步当前覆盖格；`UpdateShipPosition` 注册盒 = `Union(上一步当前格, 本步当前格)`，旧扫掠格不累积；`SettleSweptBox` 在停船后收缩回当前格；注册盒体积 >4096 视为传送、只注册当前格。
- `EnumerateShipPairs`：遍历 `shipCoveredCells`（每艘船一次）与其**扫掠覆盖格**内的船；`pairScratch` 按 GroupId 对去重。复杂度 O(Σ 船覆盖格 × 格内船数)，不是 `GetAllGroups()` 的两两循环。
- 射弹/射线：`WalkSegmentCells` 动态 DDA，沿线段走格，`maxSteps = 三轴格差 + 2`，不固定 3 步。

**当前多格事实**：

- 普通 40 m 船通常 1 格；560 m 长的 256 件船也还是 1 格（20 km 格），除非压边界。
- 超大站体/环段或 AABB 跨边界的船会占多格；`floor(max)` 包含边界格，所以 40 m 船压在边界上也可能注册两格。
- 格盒是矩形过覆盖：长条/L 形/斜放 Group 会圈进空格；下游球/扫掠/SAT 剪掉假候选。

### 2.3 船-船检测链

`CombatManager.CheckShipCollisions()`（`CombatManager.cs:864`）：

```
foreach (a,b) in combatGrid.EnumerateShipPairs()
  if (!active/collidable/same) continue
  ca = GetOrBuildCollisionCache(a); cb = ...
  prevPa = ca.hasPrev ? ca.prevPos : pa
  prevPb = cb.hasPrev ? cb.prevPos : pb
  relStart = prevPb - prevPa; relEnd = pb - pa
  if (!SegmentHitsSphere(relStart, relEnd, (ra+rb)²)) { 导弹豁免; continue }
  bMin/bMax = B 当前盒沿 -relDelta 扩展（相对扫掠盒）
  if (!AabbOverlap(aBox, sweptB)) continue
  导弹分支 / 跳帮分支
  if (当前盒不重叠) ResolveTunneled(...)
  else TryFindDeepestPartPair(...) → CollectPartContacts → ResolveContacts / ResolveImpact
```

关键常量（`CombatManager.cs:48–60`）：

- `CollisionExplosionSpeedThreshold = 50 m/s`：≥50 走真爆炸，<50 走撞击等效。
- `CollisionRestitution = 0.2`；`CollisionRestitutionMinSpeed = 1.0`（低于 1 完全非弹性）。
- `CollisionFriction = 0.25`（生产多接触；单接触旧路径不启用）。
- `CcdPartRefineMaxStepMeters = 2000`：一步相对位移 >2 km 跳过 part 级采样，直接组级停点/响应。
- 爆炸：`R = 8000 + 2·E^(1/3)`，`D0 = 0.005·√E`，`Δv = 500·√E·falloff/mass`；撞击爆炸只损伤，不再施加径向爆风（§10 裁）。

### 2.4 窄相 / 流形 / 求解

- `TryFindDeepestPartPair`：组 AABB 交集裁剪 → 嵌套（小列表）/ 有序双指针（大列表且单调）/ SAP（乱序大列表）/ BVH 仅 `forceBvh` 台架。
- `CollectPartContacts`：最多 8 个接触点，保留最深；形状解析（Sphere–Sphere、Sphere–Capsule、Capsule–Capsule、Sphere–Box、Cylinder–Box 五采样胶囊近似）→ OBB SAT → AABB；`TryPartContact` + `AddContact`。
- `CollisionSolver.Resolve`（`Base/Core/CollisionSolver.cs`）：顺序冲量，含 `ω×r` 接触速度、法向恢复、库仑摩擦、`stackalloc` 数组、无堆分配。
- `ResolveContacts`（`CombatManager.cs:2950`）：先 `CollisionSolver.Resolve(... iterations:6)`，再做最多 8 轮位置投影；每轮重新 `CollectPartAabbs` + `CollectPartContacts` + `SeparatePositions`；仍有接触则 `SeparateByGroupAabbAllAxes` 清残余。
- 位置分离 `SeparatePositions`（约 `:2780`）：只改 `CurrentOrbit.positionSystem`（质量反比），同时刷新 `shipPrevPositions/shipLastPositions`；**不改实体局部位置/姿态**。
- `ResolveTunneled`（`:1272`）：组扫掠 TOI → `RefineTunneledStopToParts`（<2 km 内自适应 8..64 采样 + 8 次二分）→ `ApplyTunneledStop` → 按 vRel 走爆炸/撞击。
- `ApplyTunneledStop`（`:1387`）：圆轨先 `ExitCircularOrbit`，写位置，刷新 prev/last。

### 2.5 射弹命中

`CheckProjectileCollision`（`:566`）→ `CombatGrid.GetShipsNearProjectile` DDA → `CheckSegmentGroupHit`（`:649`）：

- 转为目标参考系（目标上一步位置回退 dt），相对线段；
- 实体 AABB slab（`CombatGrid.RaySlabIntersection`）；
- part 级 `TryPickHitPart` 用 `PartGeometry.RayObb` 取最近 `tEntry`；
- 命中后结算弹头/伤害/拦截。

射弹的连续线段检测本身是精确的（与线段长度无关），不受 10 km/s 影响；问题只在船-船配对。

### 2.6 时间降速现状

- `ManageProjectileTimeScale`（`:321`）：任意在飞射弹，或 `AutonomousVehicleManager.HasActiveAttack`（导弹已进入终末接管）→ 请求 Combat 档。
- `HasActiveAttack` 条件：`mission == Attack && attackStartSurface > 0 && !fuelOutReported`；`attackStartSurface` 在导弹表面距 ≤ `homingEngageDistance` 终末接管时写入。
- 交会线：`TryForceTerminalPrecision` 距离 < `TerminalPrecisionDist = 2000 m` 自动降档。
- **没有船-船“即将碰撞”预判/降速**；导弹终末是空间门，不是 TTC。最近点/几何丢失只用于导弹中止/再捕获。

---

## §3 正确性现状与已知缺口

### 3.1 跨格高速对漏配对（**已修 · 2026-10-19 续轮**）

**修前缺口**：`EnumerateShipPairs` 只覆盖**当前 AABB 共享格**。两船当前 AABB 分处相邻的两个 20 km 格、一步相对位移 20 km 相撞时，当前覆盖格不共享 ⇒ `CheckShipCollisions` 根本拿不到这对；后面的 `SegmentHitsSphere`/扫掠 AABB/TOI 都没机会执行。10 km/s 演示能过是因为 A 的 AABB 在 x≈1e9 恰好跨格边界，属几何巧合。

**修法（`CombatGrid`，只改宽相注册，不改碰撞响应）**：

- 每船保存 `shipCurrentCells`（上一步当前位置的 AABB 覆盖格）与 `shipCoveredCells`（本步注册格）。
- `UpdateShipPosition`：新注册盒 = `Union(上一步当前盒, 本步当前盒)`；只与上一步**当前**盒求并（不与上一步扫掠盒求并）⇒ 旧路径格在下一步自然移除、不累积。
- `EnumerateShipPairs` 遍历注册盒（语义从"当前覆盖"升级为"扫掠覆盖"）。完备性证明：平移 AABB 的扫掠体包含在两端 AABB 的轴对齐凸包内 ⇒ 路径交点所在格必在两者注册盒中。
- 停船收缩：`SettleSweptBox` 在"本步位置未变"时把扫掠格缩回当前格；同步器每步对未移动的船调用一次，无待收缩状态时 O(1) 早退。不收缩的话停船会永久保留最后一步的跨格格。
- **传送保护**：单船注册盒体积 > `MAX_SWEPT_CELLS = 4096` 视为位置跳变（地图转移/调试传送/读档落位），只注册当前格。否则一次 1e9 m 传送会注册 ~5 万格，瞬间产出海量假候选（`CellCountLong` 用 long 防 int 溢出）。

**台架**（`CollisionPairEnumerationTests`，4 条，先红后绿）：

1. `AdjacentCell_SweptCrossing_IsPaired`：A 12k→22k、B 32k→12k（格 0/1 互换，相对位移 20 km = 10 km/s × 2 s）⇒ 必须配 1 对。
2. `SettledStationaryShip_DropsDepartureCells`：跨格后停下，离开格上的船不再配对。
3. `SweptRegistration_DoesNotAccumulateOldCells`：连续跨格，旧扫掠格不累积。
4. `Teleport_DoesNotRegisterIntermediateCells`：一步 100,000 km 的传送不注册路径中间格。

**变异**：M27 把 `Union(oldCurrentBox, newCurrentBox)` 退回 `newCurrentBox` ⇒ 1/2/3 三条台架必红（已入 27/27）。

**游戏内复验（2026-10-19 12:59，交付件 `92FB9460…`）**：

- 相邻格对穿：A 12:59:18.793 生成于 `pos=(1000015,-100000,0)km`，B 12:59:18.794 生成于 `pos=(1000025,-100000,0)km`；12:59:18.821 `[TOI诊断] G1→G2 prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) n=(1,0,0) vRel=10000 ⇒ 爆炸`；12:59:18.826 `[爆炸] 半径=13848m 能量=2.5e10J vRel=10000 损伤Part=2`。**修前这对根本不会进入候选，这条日志就是完备性修复的现场证据。**
- 旧极端高速（G3/G4）：13:00:28.993 仍爆炸（`prevRel=(800,0,0) curRel=(-19200,0,0) vRel=10000`）。
- 256 长条（G5/G6）：三次接触 `1/1/8→0`、位置迭代 2、`接近速度=6.0/4.4/4.4`、质量 25600/25600、e=0.20 —— 与修前读数逐项一致。
- 性能：碰撞后 300 步窗口平均 **20.9–23.6µs/步**、最慢 **37–51µs**、`>2000µs` 尖峰 **0**（含碰撞的窗口 31.5µs / 最慢 1526µs / 尖峰 0）；旧件是平均 25.0 / 最慢 55.9 / 尖峰 0 ⇒ **无回归**。
- 10 km/s 爆炸后的 300 步窗口平均 109.2µs，其中 3 步尖峰合计 26,672µs（爆炸/AoE/伤害 + Debug 预取探针）；扣除尖峰后稳态 ≈20.3µs/步，一次性事件，不是持续性能问题。
  - **尖峰分解（3 条 `[步耗时·尖峰]`）**：① **13,451µs** = 探针/进程启动后的**第一个物理步**（t=2、第1步；残差=13,451、所有子段 0 ⇒ 冷启动 JIT/静态初始化，非碰撞）；② **11,184µs** = 相邻格对穿**碰撞帧**（碰撞子段仅 **1,118µs**；预取建表 2,604µs + 块①c 探针/验收 2,779µs + 组物理 7,068µs + 主循环应用 3,969µs ⇒ 新组首次进入物理/引力源表首次构建的一次性冷路径）；③ **2,036µs** = 爆炸后第 97 步（阶段计时全≈0、残差 2,034、CPU 绑定、无日志活动 ⇒ 首次命中代码路径或分配/GC，待复现定位；注意 GC 列是"距上一次尖峰"的增量，不是单步）。
  - 真正的碰撞/爆炸成本 = **1,118µs**，与旧件 1,214µs 同量级；26,672µs 是 3 次一次性事件的和，不是单帧、也不是碰撞算法退化。
- 多part 一键验收：12/12 PASS、38 条不变式 0 破坏、51 条值判据 0 出界；复杂碰撞 32/32 PASS、4/4 组有撞击记录（S1–S4 记录数均 1）。唯一 ERROR = 原版 `cof.moretorture` packageId 重复，与本线无关。

**旧完整版 27 邻格**：`FullEditionArchive/Space-Combat-System-Design-Approach.md` 里的 3×3×3 邻格是**射弹检索**方案（10 km 格、炮弹 800 m/s、每 tick 飞 800 m），不是船-船配对；Lite 射弹已改动态 DDA。固定 27 格对 20 km 格、10 km/s、Fast 16 s 步都不够，不能直接照搬——本修法不依赖固定邻格半径。

### 3.2 其他已知边界

- `CcdPartRefineMaxStepMeters = 2000`：>2 km 一步位移只做组级停点/响应；10 km/s 的 part 级精度不在当前口径。
- `RefineTunneledStopToParts`：samples = ceil(step/(2·minHalf))，夹 8..64；>64 回退组级；件数乘积 >4096 直接回退。
- Cylinder 不是独立形状枚举：用胶囊近似；Cylinder–Box 是 5 点采样（近似）。
- `ResolveContacts` 位置投影最多 8 轮，每轮重收集 part AABB；这是性能优化候选，不是正确性缺陷。
- 无通用“未来 N 步碰撞”预判；无船-船临近自动降速。
- 多点对撞 G3/G4 零速后约 1 秒分离尾巴（每步推一点）；不是尖峰，体验可再收。

---

## §4 下一轮优化方向（§4.2 已实现；其余待做）

### 4.1 先做正确性台架（不改生产）

建议按顺序写只读台架/探针：

1. **相邻格 10 km/s 配对台架**：两船分处相邻 20 km 格，相对速度 10 km/s，一步跨过；当前实现应红。可加到 `CollisionBroadphaseEquivalenceTests` 或新的 `CollisionPairEnumerationTests`（需要 CombatGrid/游戏脚手架；若难以构造，先在游戏内用调试按钮把两船放到相邻格）。
2. **AABB 平移对拍**：同一多 part 组在 `P` 与 `P+δ` 收集 part 盒，逐字节比较 `box(P+δ) == box(P)+δ`；包含带姿态 part、多实体组、损毁残骸。
3. **CCD 采样对拍**：在采样 t 上比较“重新 `CollectPartAabbs(b, bp)`”与“缓存 `curB` 盒按 `bp-curB` 平移”的 `PartsOverlap`，必须逐位一致。
4. **密集格配对 oracle**：64/128/256 艘独立单 part 船同格；记录 `PairCandidates`、p99/最大步耗时；为后续格内 SAP 做基线。

现有 oracle：`CollisionBroadphaseEquivalenceTests`（8）、`CollisionManifoldTests`（11）、`CollisionSolverTests`（4）、`CollisionPartMathTests`、`CollisionSweptTests`、`CollisionToiTests`、32/32 复杂碰撞一键验收。

### 4.2 配对完备性修复（Phase 1，**已于 2026-10-19 续轮实现**）

> 实际实现 = 本节方案 + 两个必要补丁：**停船收缩 `SettleSweptBox`**（否则停船永久保留最后一步的跨格格）与 **传送体积上限 `MAX_SWEPT_CELLS=4096`**（否则位置跳变会注册数万格）。细节与台架见 §3.1；下面保留原始方案作设计记录。

**扫掠覆盖注册**，而不是固定 27 邻格：

- `CombatGrid` 每船保存 `currentBox` 与 `sweptBox`。
- `UpdateShipPosition`：
  - 新 `currentBox` = 当前组 AABB 的覆盖格；
  - 新 `sweptBox = union(旧 currentBox, 新 currentBox)`；
  - 注册差集：旧 `sweptBox` → 新 `sweptBox`；`currentBox` 更新为新盒。
- 下一步再用新的 current 重算 swept，旧路径格自然移除，不累积。
- `EnumerateShipPairs` 遍历 `sweptBox`；多格船、去重逻辑不变。
- 射弹仍走 DDA；旧路径格会多出“已离开”的假候选，`CheckSegmentGroupHit` 用当前实体 AABB 精确判，不会假命中。
- 成本：10 km/s、20 km 步约多 1–2 格；Fast 16 s 步约多 8 格；密集场景候选数上升，必须实测。
- 好处：不需要固定邻格半径；两船扫掠 AABB 有交集 ⇒ 必共享格 ⇒ 进入现有球/扫掠/TOI 链；响应/求解完全不动。

**不要**做“格内按当前 AABB 裁候选”——那会把扫掠跨步对（包括刚修好的 10 km/s）裁掉。格内裁剪必须用扫掠 AABB。

### 4.3 性能优化（Phase 2，先量后改）

按风险从低到高：

1. **位置迭代复用 part AABB**：`ResolveContacts` 进入投影前收集一次，之后按组位置平移；`SeparatePositions` 只改组位置，已静态确认不碰实体姿态/局部位置。预期减少多 part、迭代 2+ 轮的重复旋转/投影。
2. **CCD 采样复用**：B 侧 part 盒在 `curB` 收集一次，采样点按 `bp-curB` 平移；`RefineTunneledStopToParts` 只读状态，可证等价。
3. **密集格局部 SAP**：`EnumerateShipPairs` 每格内按扫掠 AABB 排序/扫掠，替代 ΣC(k,2) 两两产出；多格船仍按 GroupId 去重。注意必须用扫掠 AABB。
4. **Span/ref 微优化**：`PartAabb` 是大结构体，`List<T>` 索引器复制；接触收集/最深对改 `Span` + `ref readonly`；用 8 条宽相对拍 + 11 流形 + 32/32 验收做 oracle。
5. **暂不做**：位置投影 epsilon（留残余穿透，语义变化）、warm start（改冲量分配/物理结果）。要单独裁定。

### 4.4 已拒绝/降级

- 固定 3×3×3 邻格：旧射弹检索方案，不适合船-船多格/变速。
- 全组 `GetAllGroups()` 两两遍历：明确禁止；必须走 CombatGrid 查询。
- 10 km/s 精确 part TOI：当前口径“撞上就行”；若以后要做，用 segment–part 盒/OBB 精确 TOI，而不是 10k 子步。
- 10 km/s 爆炸帧 1214µs：主要是爆炸/AoE/伤害，不与宽相混在一起优化。

### 4.5 尖峰优化（2026-10-19 续轮实测）

- **26,672µs 的真实构成**（3 条 `[步耗时·尖峰]`）：13,451µs = 第一个物理步（残差占满、子段全 0 ⇒ JIT/冷启动）；11,184µs = 相邻格对穿碰撞帧（碰撞子段仅 1,118µs；预取建表 2,604 + 块①c 2,779 + 组物理 7,068 + 主循环应用 3,969）；2,036µs = 爆炸后第 97 步（阶段全≈0、残差 2,034）。**同一局第二次 10 km/s 碰撞（G3/G4）没有尖峰** ⇒ 冷路径实锤，不是碰撞算法退化。
- **已做（低风险，零语义变化）**：
  1. **每步调试/巡检闸门**：`LogNonRootRendezvousState` 只在 `group.HasRendezvousGuidance` 时调用、`MoonRendezvousAcceptanceRunner.Tick` 只在 `IsArmed` 时调用；方法内也把最便宜的闸门提到组件/天体查询之前。省掉每船每步的 `GetComponent`/`GetBodyById`，并避免无关编队首次触发这两条路径的 JIT。
  2. **读档期预热**：`SpaceGameComp.ExposeData(PostLoadInit)` 里调 `CelestialBodyManager.PrefetchSystemSources(1, tick)`（纯缓存）与 `ApplyAnalyticTransfer(0)` / `ApplyHover(0)`（dt=0 首行返回，只买 JIT）。把引力源表首次构建（2.6ms）和这两个未计时方法的 JIT 移出第一个游戏物理步。失败只 `Log.Warning`，不影响读档。
- **已试但拒绝**：位置投影 AABB 平移复用（§4.3 第 1 条）。逐位台架证明 `box(P)+δ` 与在新位置重收集在 `Center`/`Half` 上差 1 ulp（`Min/Max` 反推 `Half=(Max−Min)/2`、`Center=(Min+Max)/2` 时舍入不同）⇒ **不满足"逐位一致"**，已撤回。要做必须走"相对几何缓存"（缓存 `entity.Position + relMin/relMax` 与旋转后的局部中心，每轮按原算式 `groupPos + rel` 重建），不能直接平移世界盒。
- **第二次热态日志（2026-10-19 13:20，交付件 `0C0C9936…`）**：
  - 碰撞帧 **11,184 → 9,129µs**：块①c 探针/验收 2,779 → 1,329（调用点闸门生效），主循环应用 3,969 → 2,430；
  - **预取建表仍是 2,503µs** ⇒ `ExposeData(PostLoadInit)` 的预热被 `CelestialBodyManager.ExposeData` 的 `initialized=false` 重建吃掉；已把预热移到 **`FinalizeInit`**（所有组件的 PostLoadInit 之后）；
  - 第一个物理步 **13,451 → 12,444µs**（只降 ~1ms）；新增 `解析搬运`/`悬浮` 两个阶段钟归因未计时段，并用 early-return 预热 `UpdateAllMovements` 自身的 JIT（方法体在入口编译完即返回，不碰状态）；
  - 本次会话**没有**爆炸后的 2,036µs 尖峰 ⇒ 那条是首次命中路径；300 步窗口稳态仍 ~20.3µs/步（扣掉 9,129µs 尖峰）。
- **第三次热态日志（2026-10-19 13:32，交付件 `52C60A6E…`）——本轮目标达成**：
  - 第一个物理步 **12,444 → 4,307µs**（early-return 预热 `UpdateAllMovements` 自身 JIT 生效；官方 spike 行里的 `预取建表=3,015` 是 FinalizeInit 预热的累计计数被算进第一条尖峰，不是本步内成本——本步阶段合计 3,719µs，实际残差 ~0.6ms）；
  - 相邻格对穿碰撞帧 **9,129 → 6,864µs**；其中 `预取建表` **2,503 → 5.7µs**（FinalizeInit 预热真正生效），碰撞子段 1,123µs；剩余大头是首次组物理 **4,326µs**（残差 ~3.6ms，demo 先造组才触发）与 apply 2,532µs（块①c 1,402µs，首次无 Map 组 apply 路径）；
  - **256 件船对撞（G3/G4）复跑**：`1/1/8→0`、位置迭代 2、vRel 6.0/4.4/4.4，且该窗口没有 >2ms 尖峰 ⇒ 256 接触帧已是热态 <2ms；
  - 新暴露的 2,308µs 尖峰不是碰撞：`[交会引导·耗时] 整段 2.1 ms（t=4018）`，是交会引导重规划的一次性成本（新加的 `引导` 阶段钟直接指认）；与碰撞线分开处理；
  - 无预热失败警告；唯一 ERROR 仍是 `cof.moretorture` packageId 重复。
- **第四批（2026-10-19 13:4x，`9892749B…`）——合成组预热**：`FinalizeInit` 里建一个**不注册进 groups/细网格、不可碰撞、远场**的临时组，调一次 `ComputeGroupPhysics`（`new GravityScratch()`，dt=0，结果丢弃），把首次组物理路径的 JIT 移到加载期；目标是把碰撞帧的组物理 ~3.6ms 消掉。失败被既有 try/catch 兜住并告警。
- **⚠ 仪器口径更正（2026-10-19）**：`[步耗时]` 行里的 `碰撞=` 是 `ApplySubCollision` = **`CheckPlanetCollision`（行星表面碰撞）**，**不是船-船碰撞**；船-船链在 `CombatManager.OnPhysicsStepCompleted`，位于步钟之外、归 `ExtraClockCombat`（目前没有子段读数）。所以 6,864µs 是“发生碰撞的那一物理步”，不是船-船碰撞本身的成本；`碰撞=1,123µs` 也不是船-船。要看真实船-船成本，得给 `CheckShipCollisions` 加子钟/报告（下一步候选）。
- **第五次热态日志（2026-10-19 19:05，交付件 `9892749B…`）——合成组预热生效**：
  - 相邻格对穿物理步 **6,864 → 2,791µs**；组物理 **4,326 → 193µs**（首次 `ComputeGroupPhysics` JIT 被移到加载期，`预取建表=4.7µs`）；无预热失败警告；
  - 第一个物理步 4,549µs（≈上轮 4,307，稳定；`预取建表=3,063` 仍是 FinalizeInit 累计计数被算进第一条尖峰）；
  - 剩余 2,791µs 的主项 = **主循环应用 2,594µs**：燃烧/工质 1,469（块①c `探针/验收=1,466`，首次无 Map 组 apply 路径）+ `CheckPlanetCollision` 1,115µs；**仍不是船-船碰撞**；
  - 该会话只跑了相邻格对穿（未跑 256）；爆炸仍正常（vRel=10000）。
- **第六批（2026-10-19 19:1x，`CHAIN`）——真实船-船链读数**：`CombatManager.OnPhysicsStepCompleted` 新增 300 步窗口，DevMode 输出 `[碰撞链成本]`：总平均/最慢 + `射弹/武器/同步/船对` 四段的平均/最慢（µs）。船对= `CheckShipCollisions` 全过程（配对枚举/窄相/求解/投影/爆炸/伤害）；这是第一次能直接量到真实船-船成本（此前 `[步耗时]` 的 `碰撞` 是行星表面碰撞）。
- **第七次热态日志（2026-10-19 19:11，交付件 `B9228EA6…`）——真实船-船链首次可见**：
  - 空场稳态：`[碰撞链成本] 步数=300 总 平均=2.6µs 最慢=16.6µs`；`船对=0.8/4.2µs` ⇒ 常态配对/无接触链是亚微秒级；
  - 第一次物理步：`船对=10.7/2,587.0µs`（空场也有 2.6ms ⇒ `CheckShipCollisions` 自身及 callees 的首次 JIT）；
  - **相邻格对穿那一步：`船对=26.1/7,328.5µs`（第186步/t=1572）**，同时 `同步=13.5/1,241.5µs` ⇒ 真实船-船链是 **7.3ms**，之前 `[步耗时]` 的 2.47ms 只包含步内部分；两者合计 ≈ 原始 11ms 碰撞帧；
  - 结论：11ms 的真正大头在 `CheckShipCollisions`（7.3ms）与首次同步（1.24ms），不是步内 apply/行星碰撞。7.3ms 是首次命中爆炸/TOI 路径还是真实 AoE/伤害成本，需要**同局第二次点击**（不重启）来分离：第二次的 `船对` 最慢若掉到 ~1ms 或以下 ⇒ 首次 JIT；若仍 ms 级 ⇒ 真实成本。
- **第八次热态日志（2026-10-19 19:14，同局连点三次相邻格对穿）——首次 JIT 实锤**：
  - 第 1 次（G1/G2）：`船对 最慢=7,710.8µs`，`同步 最慢=1,350.5µs`（第67步/t=134）；`[步耗时]` 同一步 2,984µs（块①c 1,593 + 行星碰撞 1,103）；
  - 第 2 次（G3/G4）：`船对 最慢=418.5µs`，`同步 最慢=25.7µs`（第245步/t=1090）；
  - 第 3 次（G5/G6）：`船对 最慢=517.7µs`，`同步 最慢=21.5µs`（第238步/t=1676）；
  - ⇒ **7.3–7.7ms 是首次命中爆炸/TOI/伤害路径的 JIT，不是每次碰撞的真实成本**；热态真实船-船链 = **0.42–0.52ms**，同步 = **21–26µs**。第一次碰撞的总一次性成本 ≈ 7.7ms 船对 + 1.35ms 同步 + 1.6ms apply JIT ≈ 10.6ms，之后每次碰撞的链成本只有 ~0.5ms。
- **第九次热态日志（2026-10-19 19:24，多点对撞 G7/G8）——多点/侧靠路径的 24.5ms**：
  - `[碰撞链成本] 步数=300 总 平均=264.7µs 最慢=24,514.2µs（第251步/t=3502）｜同步=29.1/1,288.9 船对=227.6/24,479.1µs`；
  - G7/G8 是 3 件×2 侧的靠靠场景：首步 `初始接触=3 末接触=0 位置迭代=2 接近速度=4.0`，之后 **33 步 `初始接触=1 末接触=0 接近速度=0` 的侧靠分离尾巴**（每步约 35ms 墙钟 = 1 物理步，X 相对速度 ~-0.45 m/s 缓慢滑开）；
  - 与爆炸路径同样的模式：24.5ms 很可能是**首次多点/侧靠求解路径的 JIT**（该场景本局第一次跑）；尾巴本身是既有已知体验问题（§1.4），其真实每步成本需要同局第二次点击分离。
- **第十次热态日志（2026-10-19 19:27，同局连点多点对撞）——首次 JIT 再次实锤**：
  - 第一次多点（G1/G2）：`船对 最慢=14,440.4µs`（首步 `初始接触=3 末接触=0 位置迭代=2`）；随后同一尾巴的 300 步窗口 `船对 平均=3.0µs / 最慢=202.0µs`；
  - 后续一次多点（G5/G6）：`船对 最慢=4,542.7µs`，再下一次窗口 `平均=19.4µs / 最慢=298.8µs`；
  - ⇒ **多点的 14–24ms 是首步/首次分支 JIT（4.5ms 那次很可能是 tier-1 重编译或首个未预热分支）；热态侧靠尾巴每步 ≤~300µs，300 步平均只是 3–19µs/步**；
  - 加上 10 km/s 爆炸的 0.42–0.52ms，**热态碰撞链全部在亚毫秒级**；多毫秒尖峰只剩“每类碰撞路径每进程第一次执行”的 JIT。
- **剩余目标**：仅剩各类首次命中 JIT（可选的碰撞路径预热，需单独裁定；不做则接受一次性冷启动）、~1.4ms 首次无 Map 组 apply、引导 2.1ms（另案）。**热态碰撞性能线可以收口。**

### 4.6 交会引导 2.1ms（2026-10-19 晚，开工中）

- **来源**：`UpdateRendezvousGuidance` → `PrefetchLadderPlans` / 内联 `RendezvousLadder.MakePlan`；每组的 `ladderMinReplanSeconds = 30s` 到点才重算。`[交会引导·耗时] 整段 2.1 ms（t=4018）` 是一次到期重规划。
- **台架实测**（`LadderPlanCostTests`）：
  - 同轨 90°：**0.538 ms/次**；
  - 100 km 同轨拦截级：**0.371 ms/次**（诊断开）↔ **0.337 ms/次**（诊断关）⇒ 独立 Shepperd 复算只占 **0.034 ms（9%）**；
  - 代码注释实测大半径差、走霍曼搜索：**9–21 ms/次**。
- **第一刀（已落地）**：`RendezvousLadder.Params.IncludeDiagnostics`（默认 **false**）——拦截级的独立 Shepperd 复算只写 status、不参与决策，生产关掉；调试扫相位（`DebugShipSpawner`）显式置 true。**9% 的拦截级降幅，不是 2.1ms 的主因。**
- **新读数**：`PrefetchLadderPlans` 超过 2ms 时打 `[阶梯·预取] X ms｜N 份 G{id}/{rung}`，用来分辨“一份重几何”还是“多组同拍重规划”。
- **22:30 游戏内日志（`B17373BF…`）——真凶现身**：
  - `22:29:21 [交会引导·耗时] 整段 2.2 ms（t=2）`（加载首拍，轻量/JIT）；
  - `22:30:08 [阶梯·耗时] G2 MakePlan 9.2 ms（PhasingOrbit）` + `[交会引导·耗时] 整段 15.1 ms（t=498）`；
  - `22:30:29 [阶梯·耗时] G2 MakePlan 6.9 ms（Hohmann）` + `[交会引导·耗时] 整段 7.1 ms（t=3926）`；
  - **没有 `[阶梯·预取]`** ⇒ 这两份慢计划是**内联**（预取没接住，指纹/视图过滤），所以直接卡在物理步里；
  - 重头就是代码注释早就写过的 **霍曼/调相窗口搜索 9–21ms**，不是拦截级的诊断复算（0.034ms/9%）。
- **第二刀（已落地）**：Hohmann / PhasingOrbit 的重规划节流 **30s → 120s**（游戏侧 `ladderLastPlanTick += 90`；终端/拦截级仍 30s）。窗口以分钟计，4× 少算；单份 9ms 成本仍在，若要削单次尖峰需缓存窗口搜索或异步预取。
- **候选削量**（按证据选）：① 霍曼/调相 ⇒ **节流 120s 已落地**；下一步是窗口搜索缓存/复用（9–21ms 的单次成本）或异步预取；② 预取未接住慢组 ⇒ 查 `TryToOrbitView`/指纹过滤，至少让多组能并行、让 `[阶梯·预取]` 有读数；③ 单份重几何 ⇒ 降扫描分辨率（160 点/5 圈）并用 golden tests 钉住选级；④ 多组同拍仍需要每步预算/错峰。**拦截级诊断复算已确认不是主因（9% of 0.37ms）。**
- **备份**：开工前快照 `_backups/20261019-1935-碰撞优化收口-引导优化开工-源码快照/`（852 文件 / 36MB，DLL `B9228EA6…`）。

---

## §5 工作顺序（2026-10-19 续轮更新）

**已完成（本续轮）**：

1. ✅ 核对现场：旧哈希 `3088C056…`、闸门 11/11；读交接。
2. ✅ 写会红的台架：`CollisionPairEnumerationTests` 先红（相邻格对穿 0 对、无扫掠配对）。
3. ✅ 实现扫掠覆盖注册（§4.2 + 停船收缩 + 传送保护）；只改 `CombatGrid` 注册与同步器，碰撞响应未动。
4. ✅ 自动闸门：`test-all` 11/11（496/541/6250）、变异 27/27、交付件 `92FB9460…` 已部署。

**已完成（2026-10-19 12:59 游戏内）**：

5. ✅ **游戏内复验**：
   - ✅ 新按钮「相邻格对穿（相对 10 km/s）」⇒ `vRel=10000` 命中并 `[爆炸]`；
   - ✅ 旧 10 km/s 按钮仍爆炸；
   - ✅ 256 件长条仍 `初始接触=8 末接触=0 位置迭代=2`；碰撞后 300 步平均 20.9–23.6µs / 最慢 37–51µs / 尖峰 0（旧件 25.0/55.9/0，无回归）；
   - ✅ 多part 12/12、复杂碰撞 32/32。

**已完成（2026-10-19 续轮第二批：尖峰优化）**：

5b. ✅ 调试/巡检调用点闸门 + 读档期预热（§4.5）；AABB 平移复用因 1 ulp 不逐位一致已拒绝。
5c. ⏳ **待下一次热态复验**：重跑相邻格对穿 + 256 长条，确认碰撞帧从 11.2ms 降下来（预期去掉 2.6ms 预取 + 部分 2.8ms 巡检块），并记录第一个物理步/爆炸后尖峰是否仍在。

**下一步**：

6. **性能子段计时**：给 `CheckShipCollisions` 加 PerfProbe 子钟（配对枚举/缓存/球/扫掠/part 盒/窄相/求解/投影/CCD/爆炸），给 `UpdateAllMovements` 的未计时头/尾补阶段钟；跑：
   - 现有 256 长条；
   - 64/128/256 艘独立船同格；
   - 3 件多接触；
   - 500/1000 m/s CCD。
7. **按读数做 §4.3 优化**（AABB 复用要走相对几何缓存；CCD 采样复用同理），每步用现有 oracle + 32/32 验收。
8. 收尾：更新本交接、重新备份（当前备份早于本续轮）、部署；燃料/多图 UI 手动验仍挂账（见 §7.3）。

---

## §6 本会话改动文件

### 6.1 新增

- `Source/PioneerFramework/Base/Core/CollisionSolver.cs`
- `Source/PioneerFramework.Tests/CollisionSolverTests.cs`
- `Source/PioneerFramework.Tests/CollisionManifoldTests.cs`
- `Source/PioneerFramework.Tests/CollisionSpeedCoarseningBench.cs`
- `Source/PioneerFramework.Tests/CollisionContactBench.cs`
- `Source/PioneerFramework.Tests/CollisionBroadphaseEquivalenceTests.cs`
- `Source/PioneerFramework.Tests/CollisionPairEnumerationTests.cs`（2026-10-19 续轮：相邻格对穿 / 停船收缩 / 不累积 / 传送保护 4 条台架）

### 6.2 修改（本线相关）

- `Source/PioneerFramework/Combat/CombatManager.cs`
  - 多接触/流形/形状/CCD；
  - `CollectPartContacts` 预过滤 + 有序双指针 + SAP 回退；
  - `TryFindDeepestPartPair` 有序双指针优先；
  - `SegmentHitsSphere` 球快筛；
  - `NoteGroupSpawned`、`OnGroupDestroyed` 清缓存；
  - `CollisionSolver` 接入 `ResolveContacts`；
  - **续轮**：`SyncAllShipsToGrid` 对未移动的船调用 `CombatGrid.SettleSweptBox`。
- `Source/PioneerFramework/SpatialIndexing/CombatGrid.cs`（**续轮核心**）
  - `shipCurrentCells` / `shipCoveredCells`（扫掠语义）+ `sweepSettlePending`；
  - `UpdateShipPosition` = Union(上一步当前格, 本步当前格)，`SettleSweptBox` 停船收缩；
  - `MAX_SWEPT_CELLS=4096` 传送保护；`EnqueueEmpty` 改 `Find.TickManager?.`（headless 台架）；
  - 抽出 `AddShipToCells` / `RemoveShipFromCells` / `ReplaceShipCells`。
- `Source/PioneerFramework/Base/Game/SpaceGameComp.cs`
  - `RegisterGroup` 出生位置播种；
  - **续轮第二批（§4.5）**：`LogNonRootRendezvousState` 只在有交会引导时调用、`MoonRendezvousAcceptanceRunner.Tick` 只在 `IsArmed` 时调用；`ExposeData(PostLoadInit)` 读档期预热（`PrefetchSystemSources` + `ApplyAnalyticTransfer(0)` + `ApplyHover(0)`）。
- `Source/PioneerFramework/Base/Debug/MoonRendezvousAcceptanceRunner.cs`
  - **续轮第二批**：新增 `IsArmed`，供调用点零成本跳过。
- `Source/PioneerFramework/Base/Debug/DebugShipSpawner.cs`、`DebugTabMenu_PFL.cs`
  - **续轮**：「相邻格对穿」演示按钮（相对 10 km/s，一步 20 km 互换格位，场地 y=-1e8）。
- `Source/PioneerFramework/Base/Core/SpaceEntity.cs`、`SpaceEntityGroup.Inertia.cs`、`FuelPlan.cs`、`SpacePart.cs`、`SpaceMapComp.cs`
  - 只切罐口径、`mapLinkVersion`/`tankMassVersion` P0 缓存。
- `Source/PioneerFramework/Base/Debug/DebugShipSpawner.cs`、`DebugTabMenu_PFL.cs`
  - B8 按钮、256 飞行/对撞、多part 交会、多点、形状、10 km/s、清场。
- `tools/mutation-checks.json`、`tools/update-game-dependencies.ps1`、`Libs/dependencies.json`
  - M23–M26；新增 `Brutal.Core.Strings.dll` / `Microsoft.Extensions.ObjectPool.dll`。
- `1.7/Assemblies/PioneerFrameworkLite.dll`（重新 Release 构建，`3088C056…`）。
- 旧交接 §65–§67（性能复核、10 km/s 修复、实机复验）。

> 工作区还有大量 B6/B7/B8/P0 的历史未提交改动；不要误以为只有碰撞文件变了。`git status` 为准。

---

## §7 环境、命令、验收

### 7.1 本地 SDK（必须）

仓库 `global.json` 要求 **.NET SDK 10.0.402**，系统 PATH 里只有 10.0.401 / 9.0.200 / 8.0.100。本仓本地 SDK 在 `.zcode/dotnet10`：

```powershell
$env:PATH='D:\PioneerFrameworkLite\.zcode\dotnet10;' + $env:PATH
.\tools\test-all.ps1
```

直接跑 `tools/test-all.ps1` 会报 “Requested SDK version 10.0.402 … not found”。

### 7.2 闸门 / 变异 / 部署

```powershell
$env:PATH='D:\PioneerFrameworkLite\.zcode\dotnet10;' + $env:PATH
.\tools\test-all.ps1                 # 11/11，确定性 Release 双构建
.\tools\MutationCheck.ps1            # 27/27
.\tools\Deploy-LiteToGame.ps1 -Version 1.7
```

部署目标：`C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\PioneerFrameworkLite`。
改 DLL 后必须重启游戏才生效。

### 7.3 游戏内入口

- 开发者模式 → Debug 菜单 → `[PFL Test]` 标签 → `07 场景 · 多part`。
- 一键验收：`00 验收` → 「多part 一键验收」/「复杂碰撞一键验收」。
- 按钮：B8 表现、256 飞行、256 对撞（560m 长条、60m/6m/s）、多part 交会、多点对撞、形状对撞、10 km/s、**相邻格对穿（相对 10 km/s，续轮新增）**、清场。
- 日志：`C:\Users\minec\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`。

### 7.4 待手动验（历史挂账）

- 燃料/多图 UI：逐罐切出/优先级、两图入口、逐图封存/取档。
- 256 船飞行/PFView FPS/提交数（本轮只验了对撞/物理）。
- 移动端/其他平台无关；1.6 冻结线不动。

---

## §8 备份与恢复

- 备份目录：`_backups/20261019-1236-多part碰撞性能与10km高速-源码快照/`
- 内容：
  - `PioneerFramework/`（主工程源码，含 `DesignNotes/`）
  - `PioneerFramework.Tests/`、`PioneerFramework.Pure.Tests/`
  - `tools/`（test-all / mutation / deploy / update-deps）
  - `RootDesignNotes/`（仓库根 `DesignNotes/`，含 `MultiPart-Optimization-Plan-20261018.md`）
  - `Deliverable/PioneerFrameworkLite.dll`（SHA256 `3088C056A68572A2…`）
  - `global.json`
  - 约 762 文件 / 34.6 MB（含 README 与最新交接件）；排除 `bin/obj/.vs/__pycache__`
- 恢复源码：

```powershell
cp -r _backups/20261019-1236-多part碰撞性能与10km高速-源码快照/PioneerFramework/* Source/PioneerFramework/
# 同样恢复 Tests / Pure.Tests / tools / RootDesignNotes
```

- 恢复交付件：把 `Deliverable/PioneerFrameworkLite.dll` 拷回 `1.7/Assemblies/`，再跑 Deploy。
- `_backups/` 不入库（`.gitignore`）。
- ⚠ **该备份早于 2026-10-19 续轮**（配对完备性修复）。要回滚续轮，重点恢复：`Source/PioneerFramework/SpatialIndexing/CombatGrid.cs`、`Combat/CombatManager.cs`、`Base/Debug/DebugShipSpawner.cs`、`DebugTabMenu_PFL.cs`、`tools/mutation-checks.json`，并删除 `CollisionPairEnumerationTests.cs`；然后重建交付件（旧件 = `3088C056…`）。

---

## §9 明确未做的事

- 未提交、未推送；用户明确“不要问提交/推送”。
- ✅ 已实现扫掠覆盖注册 + 相邻格台架，且**游戏内复验 PASS**（§3.1：相邻格对穿 `vRel=10000` 爆炸；256/多part/复杂碰撞无回归）。
- 未做 PerfProbe 碰撞子段计时；密集格/多接触/CCD 的子段读数仍未量。
- 未做 AABB 平移对拍、CCD 采样对拍（§4.1 第 2/3 项）。
- 未做 TTC 预判 / 船-船临近降速。
- 未做 10 km/s 精确 part TOI / 子步。
- 未做位置投影 epsilon / warm start。
- 未改固定 27 邻格。
- 未重新备份本续轮改动（旧备份早于本续轮）。
- 未做燃料/多图 UI 手动验。

---

## §10 一句话给下一位

配对完备性已修并已游戏内验过：`CombatGrid` 的船格注册是“上一步当前格 ∪ 本步当前格”的扫掠覆盖（停船收缩、传送保护、4 条台架、变异 M27）；相邻格对穿 `vRel=10000` 命中爆炸，256 长条 20.9–23.6µs/步、尖峰 0，闸门 11/11、变异 27/27。**下一步 = 给 `CheckShipCollisions` 加子段计时，按读数砍 §4.3 的重复 part 盒/密集格**；不要先动碰撞响应语义。

---

## §11 2026-10-19 晚：P0 预热/子段钟 + P1 相对几何缓存（已部署，待游戏内复验）

### 11.1 P0

- `CombatManager.WarmupCollisionPaths()`：`FinalizeInit` 调用，纯静态预热 `CollectPartContacts` / `TryFindDeepestPartPair`（嵌套/有序/SAP/过滤/OBB/解析形状） / `CollisionSolver.Resolve`。
  - 隔离冷启动实测：2.3 ms / 0.66 ms / 5.6 ms；预热 200 次内无 tier-1 尖峰。
  - **不覆盖** `ResolveTunneled` / `RefineTunneledStopToParts` / `TriggerExplosion` / AoE 伤害（有副作用）；10 km/s 的 7.7 ms 首撞仍可能尖峰。
- `PerfProbe` 新增**船-船碰撞子段钟**（`CollisionStagesEnabled`，DevMode 自动开）：配对循环 / 组缓存 / 球快筛 / 扫掠盒 / 最深对 / 接触收集 / 解算 / 位置投影 / CCD / 爆炸；首次执行打 `[碰撞子段·首次]`，随后随 `[碰撞链成本]` 打一行平均/最慢。
  - 单独开关；10 段 × 2 次 Stopwatch ≈0.4 µs，会把 0.8 µs 的空场 `船对` 抬高 ~50%，生产默认关。
- `[步耗时]` 的 `碰撞=` 已改名 `行星碰撞=`，避免再和船-船链混淆。

### 11.2 P1 / P1.1

- `GroupCollisionCache.relParts` + `PartRelGeom`：在 `EnsurePartBoxes` 的同一次遍历里构建实体系相对几何；投影轮/CCD 采样只做 `groupPos + EntityPosition [+ CenterOffset]` 平移。
- `PartAabb` 新增“已缓存投影半尺寸”的 OBB 构造器；`CollectPartsAt(groupPos, into)` 按原运算次序重建世界 AABB。
- **P1.1 跨 epoch 复用已删除**：游戏内日志实锤 `相对缓存=复用0/重建368`——256 船撞击后持续旋转，`Rotation` 键每步拒掉复用。保留它只会多付 `CanReuseRel` 逐件校验；现在 `GetOrBuildCollisionCache` 每 epoch 清 `partsBuilt`，`EnsurePartBoxes` 走一次 hoisted 全量构建，同 epoch 内多对手复用。
- **P1.2a hoisted**：`CollectPartAabbs` 每实体只建一次旋转/投影矩阵；identity part 直接 `|R|·half`；与旧 `GetPartAabbSystem` 路径在 40 组随机姿态 × 64 件上逐位一致。
- **P4 CCD 采样复用（本批）**：`RefineTunneledStopToParts` 不再每采样 `CollectPartAabbs`，改用 `ca/cb.CollectPartsAt`；tunneling 分支先 `EnsurePartBoxes` 一次。采样位置平移与完整收集逐位对拍通过；`PartsOverlap` 的 O(n²) 仍保留，作为后续局部 SAP。
- 台架：`CollectPartsAt` 5 个随机位置 × 256 件与完整 hoisted 逐位一致；Release 平移约 24–25 µs/次 vs 完整 58.5–62.6 µs（多次运行，tier/顺序影响大）。
- **测量口径**：不要把旧的“缓存省 45.6%”当结论；跨 epoch 复用已删。hoisted 后完整重建仍是窄相主成本，下一步按稳态窗口再判。

### 11.3 状态与下一步

- 闸门 11/11（496 / 564 / 6251）、变异 27/27、交付件 `672F6AC0…` **已部署**。
- 新增验证台架 `Source/PioneerFramework.Tests/CollisionPlanValidationBench.cs`（只读诊断；游戏测试 541→559）。
- **游戏内已复验**：复杂碰撞 32/32 PASS；10 km/s 命中爆炸；256 对撞 `1/1/8→0`、位置迭代 2、vRel 6.0/4.4/4.4，与旧基线逐项一致；多part 12/12 在上一轮日志通过。
- 子段读数：10 km/s 热态 CCD **1.4 µs/次**（旧 349–441）、复杂 `最深对=18.5 µs/次`；256 稳态 `最深对=60–81 µs/次` 仍偏高——负结果帧每步全量收集两艘 256 件。
- 下一步：clip 负结果门实验失败已回退（§11.6）；256 稳态仍 60–81 µs，后续走 SoA/SIMD 或先修 sorted/SAP 与嵌套的等价性缺口。P5 同格配对（256 艘 9–16 ms）仍挂。P2 SAT 轴判过不接。

### 11.4 同批（2026-10-19 晚）：hoisted + solver 预计算 + 缓存计数

- **hoisted 矩阵**：`CollectPartAabbs` 每实体只建一次旋转/投影矩阵；identity part 直接算 `|R|·half`；OBB 分支复用同一实体旋转。对拍：40 组随机姿态 × 64 件与旧 `GetPartAabbSystem` 路径 Min/Max/Center/Half 逐位一致。
- **solver 预计算**：`CollisionSolver.Resolve` 每 body 只算一次世界逆惯量；`EffectiveMass`/`ApplyImpulse` 改矩阵-向量。旧实现参考（测试内 `ResolveLegacy`）Release：随机惯量 **22.93 → 1.94 µs（11.8×）**、单位惯量 1.85 → 1.21 µs（1.5×）；2000 随机例最大差 **1.6e-15**。`CollisionSolverTests` 全过。
- **缓存计数**：`[碰撞链成本]` 末尾新增 `相对缓存=复用N/重建M`（DevMode 子段窗口）。下一轮 256 场景若复用≈0，就确认 P1.1 对旋转船无效，按数据决定保留/回退。
- 交付件 `B1EC92CC…`，游戏目录同哈希。

### 11.5 同批（2026-10-20）：clip 负结果门

- 日志实测：256 稳态 `最深对=60–81 µs/次`，发生在**无接触**帧；每步仍把两艘 256 件全量收集后才发现没有 part 对。
- `CollectPartAabbsInClip`：用 part 半尺寸对角做**保守球预筛**，只对 clip 内候选构造世界 AABB；`Order` 仍按完整列表编号，保证并列裁决不变。
- `TryFindDeepestPartPair(group...)` 新流程：
  1. clip 内小列表用**嵌套穷举**判是否有 pair；
  2. 没有 ⇒ 直接返回 false（负结果帧不付全量收集）；
  3. 有 ⇒ `EnsurePartBoxes` 全量 + **原默认算法**，正碰结果与旧件逐位一致。
- 台架：20 组随机姿态/位置，clip 嵌套结果 == 全量嵌套结果；clip 判无 pair 时全量默认算法也必为 false（负结果门安全）。256 长条：完整收集 60.2 µs → clip 32.8 µs（候选 12 件，省 45.6%）。
- `usablePartCount` 只数件（不建几何），供“空角是否回退组级 AABB”使用。
- 交付件 `4C7FBCE7…` 曾构建；**该实验已回退**，见 §11.6。

### 11.6 2026-10-20：clip 负结果门实验失败并回退

- 目的：256 稳态 `最深对=60–81 µs/次` 发生在无接触帧；用 clip 内小列表嵌套穷举做负结果门，试图省掉全量收集。
- 台架：256 长条完整收集 60.2 → clip 32.8 µs（候选 12 件，省 45.6%）；20 组随机用例 clip 嵌套 == 全量嵌套。
- **游戏内实测反效果**：256 稳态 `最深对` 从 60–81 升到 **128–287 µs/步**。原因：clip 小列表嵌套判 true 后回退全量，而全量默认算法在同状态返回 false ⇒ 每步白付 clip + 全量两次收集。
- 这暴露一个**既有算法等价性缺口**：clip 嵌套 true 与全量默认（sorted/SAP）false 可同时出现；`SweepAndPrune_MatchesNested_OnRandomBoxes` 没覆盖该状态。未擅自改碰撞语义。
- 处理：`TryFindDeepestPartPair(group...)` 恢复原全量路径；`CollectPartAabbsInClip` 保留为诊断/未来快门工具；`usablePartCount` 保留。
- 交付件 `C814BB58…` 已构建，闸门 11/11、变异 27/27；**游戏运行中部署被锁，游戏目录仍是 `4C7FBCE7…`（慢版本），关游戏后必须重新部署**。

### 11.7 2026-10-20：sorted 双指针漏对修复（SAP 穷举 + 接触按 Order 排序）

- **病根**：`DeepestBySortedSweep` / `TryCollectContactsBySortedSweep` 的双指针在**区间包含**时会漏对
  （如 A0=[0,10], A1=[1,2], B0=[0,10], B1=[1,2]：A0/B1 永远不被考虑）。
  旧 256 稳态里 clip 嵌套 true 而全量 sorted false 的怪象即由此而来。
- **修复**：
  1. 大列表（product>512）不再走 sorted 双指针，统一走 `SweepAndPrune`（穷举）；
  2. SAP 接触候选先按 `(A.Order,B.Order)` 排序再结算，保证接触列表与嵌套穷举**同序**；
  3. 两份 sorted 方法与 `TryGetMonotonicDirection` 删除，防止再次误用。
- **回归**：
  - `SortedSweep_ContainmentCase_MatchesNested`：确定性包含用例，deepest + contacts 全对拍；
  - `Sap_MatchesNested_OnRandomContainment`：20 组随机长短/OBB/包含，default/SAP/nested 最深对与接触逐位一致；
  - 全部碰撞测试 89 条通过。
- **注意**：这是**行为修正**，不是纯性能改动——旧 sorted 路径漏掉的接触现在会被找到，256/复杂碰撞的接触数/位置迭代可能变化；必须游戏内重跑 32/32、256、10 km/s。
- 交付件 `A7A6D170…`，闸门 11/11、变异 27/27，已部署。

### 11.8 2026-10-20：SAP 修复后的日志读数 + 初始接触预过滤

- SAP 修复件 `A7A6D170…` 游戏内：256 第三次接触仍 `初始接触=8 末接触=0 位置迭代=2`，但首法线从旧 `(0,0,1)` 变为 `(1,0,0)` ⇒ **穷举后接触顺序/选择变化**，属行为修正；复杂 32/32、10 km/s 爆炸均 PASS。
- 256 稳态（00:50:48 窗口）：`船对=64.5µs/步`、`最深对=46.5µs/次`（旧 sorted 60–81）⇒ SAP 在该状态不慢，反而略好。
- 首撞接触收集窗口 `平均=739.7µs/最慢=1210.9` 偏高：根因是**初始 `CollectPartContacts` 没走已有 `contactFilterA/B`**，对 256 全表跑 SAP 再逐对 clip。
- 修复（`B8727D6D…`）：初始接触也传 `contactFilterA/B`；台架 256 长条 clip 候选 11/11，接触收集 **98.7 → 4.6 µs/次**。
- 交付件 `B8727D6D…` 已构建并**部署**，闸门 11/11、变异 27/27。

### 11.9 2026-10-20：同格配对全单格快速路径（P5 第一刀）

- 现状：`EnumerateShipPairs` 对每艘船遍历覆盖格再 `HashSet<long>` 去重，256 艘同格实测 9–16 ms。
- 快速路径：`AllShipsSingleCell()` 为真时，直接遍历非空格、格内 `i<j` 产出；单格船每对天然唯一，不需要 pair 哈希/按船格盒遍历。
- 有跨格扫掠船 ⇒ 自动回退原路径（10 km/s 相邻格对穿仍走旧逻辑，4 条台架全过）。
- 台架 Release：256 艘同格 **9–16 ms → 695 µs**（32,640 对，21.3 ns/对）；128 艘 178 µs；64 艘首测 897 µs（tier 抖动，重跑会低）。
- 新增 `DenseCell_SingleCellFastPath_IsUniqueAndComplete`：256 艘 32,640 对无重复、无自对、计数正确。
- 碰撞测试 91 条全过；闸门 11/11、变异 27/27。
- `D4267C32…` 游戏内复验：复杂 32/32 PASS、10 km/s 爆炸、256 第三次接触 `8→0`/位置迭代 2/首法线 `(1,0,0)` 均稳定；无 PFL 错误。
- **`0FAC0D14…` 已部署**：新增 `07 场景 · 多part` →「同格 256 艘（独立单part，500m 间距）」，按钮直接打印 `EnumerateShipPairs` 对数/耗时；等待游戏内读数。
- ⚠ 游戏内现有按钮没有“256 艘独立船同格”场景，P5 快速路径只被无头台架覆盖（695 µs）。要验顺序/多碰撞，需加一个调试场景：同格 256 艘独立单 part 船；否则不要把它当游戏内已验收。

### 11.10 2026-10-20：按格快速路径 + 混合回退（P5 第二刀）

- **游戏内实测推翻了 §11.9 的前提**：新开一局里 `SpawnDenseSameCellDemo` 读到 `多格船>0`（其它演示/编队的跨格扫掠船），全局 `AllShipsSingleCell()` 为假 ⇒ 直接落回旧路径，同格 256 艘仍是 **32,640 对 / 9,033.6 µs**。
- 修复分两层：
  1. **按格快速路径**：`AllShipsSingleCell()` 为假时，先扫一遍所有格；某格里**所有船都是单格船** ⇒ 该格直接 `i<j` 产出，不碰 pair 哈希。把“无关的多格船”限制在它自己的格里。
  2. **混合格回退**：含多格船的格仍走原逻辑，但单-单对只在 `indexA < i` 时发（按格内顺序天然去重），只有涉及多格船的对才用 `pairScratch`（`HashSet<long>`）。
- 正确性：`DenseCell_SingleCellFastPath_IsUniqueAndComplete`（全单格）与新增 `DenseCell_WithUnrelatedMultiCellShip_StillFast`（256 同格 + 1 艘独立多格船）均无重复、无自对、计数正确；10 km/s 相邻格对穿 4 条台架全过。
- 台架 Release（32,640 对）：全单格 **~695–733 µs**（21–22 ns/对）；**含 1 艘无关多格船 857.6 µs**（旧路径 9 ms ⇒ 约 10×）。混合格（多格船就在同格里）台架 32,896 对 / 4,213 µs，属于回退路径的预期代价。
- 闸门 11/11（496 / **564** / 6251）、变异 27/27；确定性 Release 双构建同字节。（后补距离台架后游戏测试为 **565**；只改了测试文件，生产 DLL 未变、无需重新部署。）
- **交付件 `672F6AC0…` 已部署**（仓库 + 游戏目录同哈希，已核 sha256）；调试按钮不变：`07 场景 · 多part` →「同格 256 艘（独立单part，500m 间距）」。
- 待游戏内读数：`[同格演示] 多格船=N … EnumerateShipPairs=32640 对 / X µs`；预期从 9 ms 降到 **<1 ms（无多格船）/ ~0.9 ms（有无关多格船）**。随后跑 256 长条、10 km/s、复杂 32/32 回归。
- **距离无关性已实测**（新增 `DenseCell_FarUnrelatedMultiCellShip_CostIndependentOfDistance`，同进程三组对照）：无多格船 **792.9 µs** · 无关多格船 50 km **913.8 µs** · 同一艘船挪到 **1e9 m**（约 100 万 km）**896.6 µs**。50 km 与 1e9 m 的差 17 µs 是噪声 ⇒ 成本只取决于该船自己覆盖的格数（此例 2 格），与离同格群多远无关；固定多出约 **0.10–0.12 ms** 是“按格扫描 + 混合回退跳过”的一次性开销。
- 真正的悬崖不是距离而是**重叠**：若多格船的扫掠格盒压到 256 艘所在的格，该格变成混合格，格内 32,640 对全部走回退路径（台架约 **4.2 ms**）。巨型多格船覆盖格数多，则按其自身覆盖格线性增长。

### 11.11 2026-10-20 01:34 游戏内读数：枚举不是瓶颈，逐对几何才是

- `672F6AC0…` 游戏内同格按钮：`多格船=0｜EnumerateShipPairs=32640 对 / 10,786.6 µs`。这是**冷启动首次调用**（含 JIT/tier0），不能当稳态；台架热态同场景 0.79–1.2 ms。
- 同一局随后 4 个 `[碰撞链成本]` 300 步窗口：
  - 船对/配对循环平均 **6.5–7.9 ms/步**（最慢 15–50 ms/步）；
  - 旧件 `0FAC0D14…` 同场景为 **4.4–9.2 ms/步**。
  ⇒ P5 的枚举快速路径**没有改变游戏内全链成本**；枚举只占小头。
- 根因：20 km 格内 256 艘 ⇒ `EnumerateShipPairs` 仍产出 32,640 对，`CombatManager` 对**每一对**都要做两个组缓存查找 + 球快筛 + 扫掠盒；~32,640 × ~200 ns ≈ 4–8 ms。问题不是哈希，是 O(k²) 的逐对几何过滤。
- 另：演示船 `circularOrbit:false`，256 艘在 01:34:11.876 全部 LANDED；此前窗口是下落段读数。该局没有跑 256 长条 / 10 km/s / 复杂碰撞。
- **修复（`52FE15D3…`）**：
  1. `CombatGrid` 每船存**精确上一步/本步世界 AABB**（Add/Update/Remove 同步；传送按 prev=cur，不扫掠）。
  2. 按格快速段不再输出全部格内对：船少（≤8）直接二重循环按扫掠 AABB 过滤；船多走**格内 SAP**（按 minX 排序 + 扫描），只输出精确相交对。
  3. 混合格回退路径也加同一 AABB 过滤（多格船对仍用 pair 哈希去重）。
- 台架：256 艘同格 **500 m 间距、互不重叠 ⇒ 0 候选 / 109.9 µs**（原始格内对 32,640）；全部同点（最坏情况）⇒ 仍 32,640 对 / 1.24 ms（C(256,2) 真相交，不可避免）；64/128/256 全重叠枚举 96/336/1,237 µs。
- 正确性：`AdjacentCell_SweptCrossing_IsPaired`、`SettledStationaryShip_DropsDepartureCells`、`Teleport_DoesNotRegisterIntermediateCells`、`SweptRegistration_DoesNotAccumulateOldCells` 全过；新增 `DenseCell_NonOverlappingShips_YieldNoPairs`。
- 闸门 11/11（496 / **566** / 6251）、变异 27/27、确定性 Release 双构建同字节；**`52FE15D3…` 已部署**（仓库 + 游戏目录同哈希）。
- 待游戏内复验（同一按钮）：预期 `格内原始对=32640｜SAP 候选=0 对 / ~百 µs`，且 `[碰撞链成本]` 配对循环从数千 µs 降到几十 µs。随后必须跑 256 长条、10 km/s 相邻格对穿、复杂 32/32（枚举顺序改为 SAP 顺序，接触顺序需回归）。

### 11.12 2026-10-20 01:48 游戏内首窗：SAP 过滤生效，但首窗仍在 tiering

- `52FE15D3…` 游戏内同格按钮：`多格船=0｜格内原始对=32640｜SAP 候选=0 对 / 4005.2 µs`（冷启动；旧件同处 10,786.6 µs）。
- 第一个 300 步窗口（01:48:47.7–52.7，演示船仍在下落、未 LANDED）：
  - `船对/配对循环` **平均 1,865.1/1,858.4 µs**，最慢 12,543.9 µs（第74步/t=148）；
  - 旧件同场景首窗 7,340.5/7,881.3 µs ⇒ **约 4× 改善**，但离台架 110 µs 还差一个数量级。
- 首窗含 tier/JIT：`组缓存` 首次 1,150.4 µs、`球快筛` 首次 106.5 µs；最慢点在第 74 步而非第 1 步，符合分层编译逐步升级。**仅一个窗口，不能判定稳态**；日志在 01:48:53 结束，256 长条/10 km/s/复杂碰撞均未跑。
- 为区分“真候选”与“tiering”，已在 `[碰撞链成本]` 末尾加 **`候选=本窗口进入逐对几何的对数`** 与 **`多格船=`**。构建 `7B22BB71…` 已产出，但游戏仍在运行（PID 12244）锁住 AssetBundle，**尚未部署**。
- 下一步：同局让演示再跑 10–15 s（第二个/第三个窗口）；若第二窗落到 ~110–200 µs 即收口；若仍 ~1.8 ms，则部署 `7B22BB71…` 用候选数定位。

### 11.13 2026-10-20 01:52 第二局：混合格回退才是剩下的 1.6 ms

- 同一局第二次点同格演示（热态）：`SAP 候选=0 对 / 59.2 µs`（枚举本身已经正常）。
- 随后两个 300 步窗口：`配对循环` **787.8 / 1,599.9 µs**、最慢 7,345 / 3,884 µs；候选计数当时不在部署件里（`52FE15D3…`）。
- 诊断：演示船一边下落一边跨 20km 格边界；只要有**一艘**船的扫掠注册变成多格，旧的“格内全单格”门就整格失效 ⇒ 该格 256 艘全部走混合回退 O(n²)，每步做 32,640 次 `SweptAabbOverlap`（0 输出，但每次仍两次字典查）。这解释了“出生时 59 µs、下落几秒后 1.6 ms”的跳变；不是 tiering。
- **修复（`3099C2AD…`）**：混合格也走同一格内 SAP，不再有 O(n²) 回退。
  - `SapEntry` 预计算 `singleCell`；单格-单格对天然唯一，不碰 pair 哈希；只有涉及跨格扫掠船的对才用哈希去重。
  - 枚举方向统一按 `GroupId` 小者在前（跨格对在多个格出现时方向一致）。
  - 新增台架 `DenseCell_NonOverlapping_WithMultiCellShipInSameCell_StaysFast`：256 艘不重叠 + **同格内**一艘跨格船 ⇒ **0 候选 / 51.5 µs**（旧混合回退在游戏内约 1.6 ms）。
  - 不重叠 256 艘：0 候选 / 51.7 µs；全重叠最坏：32,640 对 / 1.53 ms（无哈希；C(256,2) 真相交）。
- 闸门 11/11（496 / **567** / 6251）、变异 27/27、确定性 Release 双构建同字节；**`3099C2AD…` 已部署**（仓库 + 游戏目录同哈希）。`[碰撞链成本]` 现在带 `候选=/多格船=`。
- 待复验：同格按钮（预期整个下落段都 ~50–100 µs/步，不再跳 1.6 ms）+ 256 长条 / 10 km/s 相邻格对穿 / 复杂 32/32。

### 11.14 2026-10-20 02:02 第三局：候选数证明剩余成本是“真相交”，不是宽相悬崖

- `3099C2AD…` 游戏内同格按钮：冷启动 `SAP 候选=0 / 3,578.8 µs`（热态前一局 59.2 µs）。
- 下落段四个 300 步窗口：
  - 配对循环 **728.5 / 1,432.1 / 1,332.3 / 339.1 µs**；
  - `候选=` **188,704 / 498,576 / 547,200 / 448,937**（每步 629–1,824 对）；
  - `多格船=0`（报告时点）。
- 关键：候选不是 0，说明这些对**精确扫掠 AABB 真相交**。演示船是 `circularOrbit:false` + 零速自由落体，500 m 平面编队在潮汐收敛下逐渐靠拢；下落数秒后已不是“互不重叠”的稳定阵型。⇒ 剩余成本 = 每步上千个**真候选**的逐对几何（约 **0.7–1.2 µs/候选**），不是宽相把 0 候选做成 O(n²)。
- 落地后（约 02:02:11.6 全部 LANDED）两个窗口：**0 候选 / 1.4–2.3 µs 每步** ⇒ 无候选时的新路径已回到微秒级。
- 结论：统一 SAP 修掉了“有跨格船 ⇒ 整格 O(n²)”的悬崖（台架同格跨格船 51.5 µs），但**这个演示本身不适合测稳态宽相**——它会自由落体收缩。要测稳定 256 阵型，应改成圆轨（`circularOrbit:true`），让编队保持 500m 间距并整体跨格。
- 待办：① 同格演示改圆轨（演示件，下一构建）；② 游戏内补跑 256 长条 / 10 km/s 相邻格对穿 / 复杂 32/32。

### 11.15 2026-10-20 02:04–02:05 统一 SAP 的游戏内正确性回归：全过

- 多part 一键验收：**PASS**（B7 256 件 5/5：件数 256、质量 28000、包围盒 40×560×40、群惯量、图链；批3/批5/B5/B6 全过；唯一 UNCHECKED = PFView 盒体可见性视觉项）。
- 复杂碰撞：**32/32 PASS**（4/4 组有撞击记录；S1 正撞 Δω≈1.66e-13、S2/S3/S4 偏置 Δω 非零、角动量相对误差 1.71e-17 / 3.55e-16 / 1.28e-7 / 6.20e-7，记录数均 1）。
- 256 长条对撞：G269 vs G270 三次记录 `初始/末接触=1/1、1/1、8/0`，位置迭代 2，`首法线=(1,0,0)`，接近速度 6.0/4.4/4.4 m/s —— 与 SAP 前基线逐项一致。
- 10 km/s 相邻格对穿：`[TOI诊断] prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) ⇒ 爆炸`；半径 13,848 m、能量 2.5e10 J、损伤 Part=2，与旧件一致。
- 碰撞链读数：复杂场景 `配对循环=25.4µs`（候选 30）；256 长条 `=88.4/67.6µs`（候选 282–300，多格船 2）；10 km/s `=90.4/87.9µs`（候选 302，多格船 4）。首撞的 `接触收集/解算/位置投影/CCD/爆炸` 是各自路径的首次 JIT（0.6–3.5 ms），次窗口回落。
- 唯一 ERROR = 原版 `cof.moretorture` packageId 重复。
- 结论：`3099C2AD…` 的统一 SAP（精确扫掠 AABB + 混合格不回退）**性能与正确性均通过游戏内回归**；枚举顺序变化未改变 256/复杂/10 km/s 的结果。
- 剩余（演示件，非生产）：同格 256 演示是自由落体，会潮汐收缩成真重叠；下一构建改 `circularOrbit:true` 以测稳定阵型。

### 11.16 2026-10-20：part 级 CCD 的 O(nA×nB) 改成三轴预排序 SAP

- **口径订正**：旧记录的“64/128/256 件最坏 0.76/1.47/5.4 ms”是**64 次采样的合计**，不是单次。当前 Release 复测 brute 单次 = **10.7 / 23.6 / 83.9 µs**，64 采样合计 = **0.685 / 1.507 / 5.371 ms**，与旧总账吻合。
- 生产可达性：`RefineTunneledStopToParts` 有 `nA*nB > 4096 ⇒ 回退组级` 的护栏 ⇒ 256×256、128×128 **不会进逐 part 路径**；实际最坏是 64×64（4096）且采样上限 64，即旧账的 **0.685 ms**。
- 修法（`CCCB281E…`）：
  1. `GroupCollisionCache` 在 relParts 重建时按相对 AABB 的 X/Y/Z min 预排序三份下标（含 `EntityPosition`；平移不改变顺序 ⇒ 每 epoch 建一次，所有 CCD 采样复用）。
  2. `PartsOverlap` 先数三轴各自的一维区间候选数；任一轴为 0 ⇒ 必不相交，直接 false；否则在候选最少的轴上扫描，只对一维重叠对做完整 AABB。
  3. ≤8 件或缺排序时回退原全量；`nA*nB > 4096` 护栏保持不变（不改变现有 256/128 的行为）。
- Release 台架：64×64 最坏 **10.7 µs → 1.35 µs/次**；64 采样 **685 µs → 86.4 µs**（约 **7.9×**）。
- 正确性台架（新增 4 条）：三轴扫描 vs brute 随机 300 组等价；带 cache 的 `PartsOverlapCore` vs brute 随机 200 组（含 identity/OBB/EntityPosition/随机平移）；轴序必须含 EntityPosition；爆发量成本。变异 **M28** 钉住 EntityPosition 轴序（去掉即红）。
- 闸门 11/11（496 / **571** / 6251）、变异 **28/28**、确定性 Release 双哈希；**`CCCB281E…` 已部署**（仓库 + 游戏目录同哈希）。
- 现有游戏内场景不覆盖新分支：复杂碰撞 1–2 件 ⇒ ≤8 走 brute；256 长条 256×256 >4096 ⇒ 组级；10 km/s 1×1 ⇒ brute ⇒ 行为不变，无需为此重跑。
- 若以后要放开 >4096（让 128/256 件也做 part 级 TOI），三轴 SAP 已能承接；但这是语义增强（更精确的 CCD），需要单独验收，不在本次范围。

### 11.17 2026-10-20：放开 4096 护栏到 256×256（item 1）

- `CcdPartRefineMaxPartPairs = 256L*256L`（原硬编码 `>4096`）；三轴 SAP 承接。
- Release 台架（64 次采样合计）：
  - brute：64×64 **660 µs** / 128×128 **1,412 µs** / 256×256 **5,234 µs**；
  - 三轴 SAP：64×64 **91.3 µs** / 128×128 **38.1 µs** / 256×256 **76.3 µs**（单次 1.43/0.60/1.19 µs）。
- **端到端代价（重要）**：`PartsOverlap` 不再是瓶颈，`CollectPartsAt` 成了新大头：256 件 **25.2 µs/次**；CCD 最坏 1 次 A + 64 采样 + 8 二分 = 73 次 B 收集 ⇒ **约 1.8 ms**，加 overlap ~1.9 ms。64 件时约 0.45 ms；128 件约 0.9 ms。
- 对现有 256 长条（6 m/s、delta 小）：`samples=8` ⇒ 收集约 0.2 ms，**不再回退组级**；接触/位置迭代可能因此变化，必须游戏内重跑 256 长条。复杂碰撞（1–2 件）与 10 km/s（1×1）仍是 brute，不受影响。
- 新增测试：`CcdPartRefine_Allows256x256`、`PartsOverlapCore_256x256_NoOverlap_And_OneOverlap`；变异 **M29**（护栏退回 4096 即红）。
- 闸门 11/11（496 / **573** / 6251）、变异 **29/29**、确定性 Release 双字节；**`7949F371…` 已部署**（仓库 + 游戏目录同哈希）。
- 结论：**能做，且 overlap 扫描已压到微秒级；但 256×256 的端到端最坏 ~1.9 ms 由逐采样收集主导**。若不接受这个尖峰，下一刀是 CCD 采样内的原位平移（省 25 µs/次），或把采样上限从 64 降档；本次按用户“只看 item 1”未做。

### 11.18 2026-10-20 12:43 游戏内重跑 256 长条：读数不变，但该场景结构上碰不到新分支

- `7949F371…` 游戏内 256 长条：G1 vs G2 三次记录仍 `1/1、1/1、8→0`，位置迭代 1/1/2，`首法线=(1,0,0)`，接近速度 6.0/4.4/4.4，首接触坐标与旧件一致 ⇒ 护栏放开没有改变现有碰撞结果。
- 但 `[碰撞子段]` 从未出现 `CCD=` ⇒ 新 part 级路径**没有被这个场景执行**。原因是几何决定的：
  - 该 256 件船长 560 m、单件 minHalf≈1.1 m ⇒ `samples=ceil(delta/(2*minHalf))` 要 ≤64 只能 delta≤~141 m；
  - 要发生 tunneling，步末两船 AABB 必须不重叠 ⇒ 间距 > 560 m；而 delta≤141 m 时起点间距也 >419 m，路径不可能相交。
  - 所以 **560 m 长条的 256×256 part 级细化结构性不可达**；它永远走组级回退。护栏放开只对“紧凑 256 件”有意义。
- 性能读数（首窗含首撞 JIT）：`船对=166.3/13,895 µs`（候选 174、多格船 2）；`最深对=152.2/4,676`（首次 4,676 是 JIT，后续 74–86）；`接触收集=680.6/1,152`；`位置投影=1,783.3/3,755`。后两窗 `船对=100.7–103.1 µs`。唯一 ERROR = 原版 `cof.moretorture` packageId 重复。
- 结论：item 1 的“256×256 SAP”**台架已验收**（随机等价 + 成本 + 256 专项），但**现有游戏内场景无法验收**；要游戏内验，需要新增“紧凑 256 件高速近失”场景（约 40×40×40 件阵、相对速度 ~70 m/s），不是现有 560 m 长条。按用户“其他就算了”，本次不新增场景。

### 11.19 2026-10-20：新增「256 件紧凑高速近失」游戏内场景（part CCD 验收入口）

- 位置：`Debug → [PFL Test] → 07 场景 · 多part → 「256 件紧凑高速近失·一键」`（priority 93）。
- 船型：8×8×4=**256 件/艘**，2m 立方件、间距 2.2m（minHalf=1m）；第二艘 part 网格 Y/Z 各错开 2.2m ⇒ 两船 part 互不重叠。
- 几何：间距 60m、相对 45 m/s（2s 一步 90m）；起点/步末组 AABB 均不重叠、路径对穿 ⇒ 进入 `RefineTunneledStopToParts`。
- 期望：`nA*nB=65,536` 不被护栏挡回；`samples=ceil(90/2)=45` ⇒ 走满 256×256 三轴 SAP + 45 次收集；无爆炸（45<50）。日志看 `[碰撞子段] CCD=` 与 `[TOI诊断]`。
- 说明：现 560m 长条 256 件在几何上不可达 part 级 CCD（见 §11.18），所以才需要这个紧凑阵；本场景只加演示件，不改生产行为。
- 闸门 11/11（496/573/6251）、变异 29/29、确定性 Release 双字节；**`94893F68…` 已部署**（仓库 + 游戏目录同哈希）。

### 11.20 2026-10-20 12:50 紧凑 256 近失首跑：256×256 part 级 CCD 真的跑起来了（首跑 9.8ms 冷）

- `[TOI诊断] prevRel=(60,0,0) curRel=(-30,0,0) stopRel=(17.4,0,0) n=(1,0,0) vRel=45 ⇒ 撞击`；`[ShipCollision] G1 vs G2 tunneling 捕获：G2 停于接触点`。
- `[碰撞子段·首次] CCD=9806.0µs` —— **首次调用**，包含 JIT/tier0 + 256 件收集 45 次；同窗口 `[碰撞链成本]` 显示 `CCD=9806.0/9806.0`（该进程只发生一次 CCD）。
- 首窗其余：`船对=65.4/16,023.7`（最慢就是第154步/t=308 的碰撞步）、`配对循环=59.0`、`组缓存=543.4/1,072.3`、`球快筛=51.5`、`候选=2`、`多格船=2`；碰撞后各窗总链 **24–29 µs/步**。
- 结论：**item 1 的游戏内路径已确认可达**（65,536 对不被护栏挡回、45 采样确实执行）；9.8 ms 是冷启动，不是稳态。需要同进程**再点一次**同一按钮，看 `[碰撞链成本]` 里的 `CCD=` 热态读数（`[碰撞子段·首次]` 不会重复）。
- 注意：两船 part 网格 Y/Z 错开 2.2m（无 part 重叠），但最终仍按组级 AABB 回退记录了一次撞击等效（碰 3 裁 A 的既有语义）；这不是新分支的缺陷。

### 11.21 2026-10-20 12:52 同进程第二次点击：256×256 part CCD 热态 1.62ms

- 同一进程、同一按钮第二次：`[TOI诊断] G3→G4 ... vRel=45 ⇒ 撞击`；`[碰撞链成本]` 窗口里 **`CCD=1622.9/1622.9 µs`**。
- 同窗口：`船对=8.4/2,052.3`、`配对循环=8.0/2,052.0`、`组缓存=15.3`、`球快筛=0.6`、`扫掠盒=0.6`、`候选=2`、`多格船=2`；碰撞后窗口 `船对=1.7–1.8 µs`、总链 44–46 µs（其中同步 40 µs）。
- 对比首跑 `CCD=9806 µs`：**冷启动 9.8ms → 热态 1.62ms**；1.62ms 与台架估算（45 次 256 件收集 + 8 次二分 ≈1.5–1.9ms）吻合，主要由 `CollectPartsAt` 25µs/次 × 53–73 次支配，`PartsOverlap` 三轴 SAP 只占几十 µs。
- 结论：**item 1 完整收口**——65,536 对不被护栏挡回、256×256 三轴 SAP 在游戏内执行、热态 1.62ms/次；冷启动 9.8ms 是首次 JIT，若要压掉需另做预热（不在 item 1）。
- 注意：part 网格错开 2.2m（无 part 重叠）仍按组级 AABB 回退记录撞击等效——既有碰 3 裁 A 语义，不是新分支缺陷。
- 交付件 `94893F68…` 未变（本次只加演示件/文档）。

### 11.22 2026-10-20：CCD 采样改为原位平移（1.62ms 的下一刀）

- 根因确认：256 件热态 CCD=1622.9µs，其中 `PartsOverlap` 三轴 SAP 只有几十 µs；大头是 45+8 次 `CollectPartsAt`（25.2µs/次）重建世界 AABB。
- 修法：
  - `PartAabb.Translated(delta)`：只平移 `Min/Max/Center`，复制 `Half/Rotation/UseObb/Shape/Order`，不重算投影/旋转。
  - `CombatManager.TranslatePartsInPlace`：`CollectionsMarshal.AsSpan` 原位写回。
  - `RefineTunneledStopToParts` 采样循环用 `bp-lastBp` 平移；每 16 次重收集一次防 double 漂移；二分 8 次也平移。
- 台架（Release）：
  - 平移 vs 重收集 256 件最大坐标差 **2.605e-13 m**，`PartsOverlapCore` 布尔结果一致；
  - 256 件原位平移 **6.33 µs/次**；53 次 ≈ **336 µs**（原 25.2×53 ≈ 1,336 µs，约 4×）。
  - 预期热态 CCD 从 1.62ms 降到 **~0.5–0.7ms**（另加 overlap ~60µs、初始/重收集 ~75µs）。
- 新增测试 `PartAabb_Translated_MatchesFreshCollect_AndOverlap`、`TranslatePartsInPlace_256_Cost`；变异 **M30**。
- 闸门 11/11（496 / **575** / 6251）、变异 **30/30**、确定性 Release 双字节=**`0634DE4F…`**；**已部署**（仓库 + 游戏目录同哈希，已核）。
- 待游戏内：同进程点两次紧凑 256 按钮，第二次 `CCD=` 应落在 ~0.5–0.7ms（对比 1.62ms）。
- **不是每 tick 计算**：`RefineTunneledStopToParts` 只在“当前 AABB 不重叠但扫掠路径相交”的 tunneling 对上调一次；45 次平移 + 8 次二分都在这一次碰撞解析内部。`[碰撞链成本]` 的 `CCD=` 只在碰撞窗口出现一次，后续窗口无 `CCD`；若每 tick 跑，窗口内调用数会是 300 而不是 1。

### 11.23 2026-10-20 13:08：原位平移后 CCD 仍是 1626µs —— 场景本身没跑满采样

- 部署 `0634DE4F`（含平移）后，同进程第二次 `CCD=1626.3µs`，与平移前 1622.9 几乎相同 ⇒ 平移没有改变测量值。
- 复盘几何：第二艘 part 网格 Y/Z 偏移 **2.2m = 件间距**，只是把整个网格平移一整行；周期网格仍与第一艘的行对齐，`PartsOverlap` 在组停点就可能 true，45 次采样被短路。1.62ms 实际主要是组停点判定 + `ResolveImpact`/`SeparateByGroupAabb` + 4 条调试日志（含 stack），不是采样循环。
- 修正：
  1. 件间距改 **6m**（2m 件、4m 空隙），第二艘 Y/Z 偏移 **3m**（半个间距）⇒ 正好落在空隙里，part 真不接触；
  2. 间距 50m、相对 **49.5m/s**（一步 99m，低于 50 爆炸阈值），起点/步末组 AABB 均不重叠；`samples=ceil(99/2)=50`；
  3. 新增 `CCD细化` 子段钟（`ColStageCcdRefine`），把 part 细化从 `CCD` 总段（含日志/撞击响应）里拆出来。
- 台架不变：平移 vs 重收集最大差 2.6e-13m、布尔一致；平移 6.33µs×53≈336µs vs 收集 1336µs。
- 闸门 11/11（496/575/6251）、变异 30/30、确定性双字节；**`BDDC48D1…` 已部署**（仓库 + 游戏目录同哈希）。
- 期望：下一次同进程第二次点击，`CCD细化=` 应约 **0.4–0.6ms**（平移 50 次 + overlap），而 `CCD=` 总段可能仍含 ~1ms 日志；两者分开看才准。

### 11.24 2026-10-20 13:16 修正几何后：采样循环确实跑了，CCD细化首跑 4.71ms / 第二次 2.52ms

- 新几何日志：`[TOI诊断] prevRel=(50,0,0) curRel=(-49,0,0) stopRel=(44.1,0,0) vRel=49.50 ⇒ 撞击`；`[紧凑256·近失]` 显示间距 6m / Y/Z 错开 3m。
- 首跑窗口：`CCD=5629.1/11257.6`、`CCD细化=4707.8/4707.8`、`候选=2`、`多格船=2`。
- 同进程第二次：`CCD=1447.8/2894.8`、`CCD细化=2519.6/2519.6`；碰撞后各窗 1.8–2.5µs。
- 说明：这次 `CCD细化` 非零且占 CCD 总段的大部分 ⇒ **50 次采样循环真的执行了**（上一版被组停点短路）。但 2.52ms 仍高于台架估算 0.4–0.6ms：
  - 可能是 tiering（首跑 4.7 → 第二跑 2.5，第三次可能继续降）；
  - 也可能是 `PartsOverlapCore` 退回了 brute（50 次 × 256×256 全扫 ≈ 50×50µs ≈ 2.5ms），而不是三轴 SAP（≈1.2µs/次）。
- 下一步：同进程再点第三次。若 `CCD细化` 落到 ~0.5ms ⇒ tiering 收口；若仍 ~2.5ms ⇒ 在 `PartsOverlapCore` 加 brute/SAP 路径计数（或一次性日志）定位。
- 交付件 `BDDC48D1…` 未变；闸门 11/11（496/575/6251）、变异 30/30。

### 11.25 2026-10-20 13:19 第三次点击：碰撞发生了，但 300 步窗口还没打印

- 第三次点击（G5/G6）：`[TOI诊断] ... vRel=49.50 ⇒ 撞击`、`[ShipCollision] 撞击等效 ... e=0.20`、`[碰撞角速度] ...` 都有；但日志停在 13:19:56 的 `[帧耗时·GUI]`，**没有 `[碰撞链成本]` 窗口**（日志 15s 未更新，疑似游戏暂停/未推进 300 步）。
- 所以目前最新的完整窗口仍是第二次：`CCD细化=2519.6µs`（首跑 4707.8）。
- 待用户取消暂停、以 1× 跑约 6 秒（不要再点按钮），拿到第三次的 `CCD细化=` 再判定：
  - ~0.5ms ⇒ tiering 收口；
  - 仍 ~2.5ms ⇒ 加 brute/SAP 路径计数。
- 交付件 `BDDC48D1…` 未变；闸门 11/11（496/575/6251）、变异 30/30。

### 11.26 2026-10-20 13:21 第三窗 `CCD细化=4865µs`：不是 tiering，疑似 brute 回退

- 第三窗：`CCD=2638.3/5275.6`、`CCD细化=4865.2/4865.2`、候选 2、多格船 4。相比第二次 2519.6 反而升高 ⇒ 不是 tiering 收敛；量级接近 50 次 256×256 brute 全扫（50×~80µs ≈ 4ms）。
- 修法：
  1. `PartsOverlapCore` 发现轴序缺失/长度不符时，先 `ca.EnsureAxisOrders()/cb.EnsureAxisOrders()` 按需重建，再重读；仍不符才回退 brute。
  2. brute 回退加一次性日志 `[PartsOverlap] brute fallback：na/nb/relA/relB/ordA/ordB`。
  3. CCD 细化加一次性日志 `[CCD细化] nA/nB/samples/delta/minHalf/paRatio`。
  4. 台架新增“清空 orderX/Y/Z 后仍能重建并返回正确结果”的断言。
- 闸门 11/11（496/575/6251）、变异 30/30、双字节 = **`08007AA5…`**；**已部署**（仓库 + 游戏目录同哈希）。
- 下一次同进程点两次：若 `[PartsOverlap] brute fallback` 没出现且 `CCD细化` 落到 ~0.5ms ⇒ 就是轴序缺失，已修；若仍高且日志出现，日志会给出长度/relParts 的具体不一致。

### 11.27 2026-10-20 13:26：SAP 在走（无 brute 回退），但仍 3.3–5.25ms

- 日志：`[CCD细化] nA=256 nB=256 samples=50 delta=99.0m minHalf=1.00m paRatio=65536`；**没有 `[PartsOverlap] brute fallback`** ⇒ 轴序有效、走的是三轴 SAP。
- 窗口：首跑 `CCD=5922.4/11843.6`、`CCD细化=5253.0/5253.0`；第二次 `CCD=1858.8/3716.5`、`CCD细化=3326.2/3326.2`。仍不是 tiering 收敛（第二次反而高于上一版）。
- 结论：问题不在 brute；需要把 `CCD细化` 拆成 **平移 vs 重叠**，并打印三轴候选数。已加：
  - `ColStageCcdTranslate` / `ColStageCcdOverlap` 两个子段钟；
  - `[PartsOverlap] SAP na/nb 候选数 X/Y/Z` 一次性日志。
- 新交付件 **`E98DB72E…`**（闸门 11/11、496/575/6251、变异 30/30）；**游戏运行中（PID 3496）锁文件，尚未部署**。
- 待部署后同进程点两次：若 `CCD平移` 小、`CCD重叠` 大且 Y/Z 候选非 0 ⇒ 几何/轴序；若 `CCD平移` 大 ⇒ 原位复制的缓存成本。

### 11.28 2026-10-20 13:32：根因 = 为了打印候选数把长轴 O(n²) 数完了

- 日志：`[PartsOverlap] SAP na=256 nb=256 候选数 X=0 Y=0 Z=0`（组停点）；`CCD平移=446.3µs`（首次）/平均 22.3，`CCD重叠=60.9`（首次）/平均 72.5/最慢 825.8，`CCD细化=6476.7`。
- 矛盾解释：组停点 X=0，但采样位置 X 轴区间大量重叠；旧代码为了选最优轴，**先数 X 的候选数**，X 的 O(n²) 计数（可达数万对）把时间吃光，之后才发现 Y=0。
- 修法：三轴改为**布尔早退**（`HasAxisOverlap`），顺序 X→Y→Z：
  - X 有区间重叠通常立即返回（便宜）；Y=0 时扫一遍 O(n) 就 false，不再数 X；
  - 任一轴无区间重叠 ⇒ 必无 3D 重叠；
  - 三轴都有 ⇒ 用 X 轴扫描 + 完整 AABB；
  - 去掉全量候选计数，只保留一次性 `X/Y/Z` 布尔日志。
- 台架：随机等价/256 专项/扫描成本全过；Debug sweep 256×256 16.7µs（Release 1.19µs）。
- 闸门 11/11（496/575/6251）、变异 30/30、双字节 **`4CCDD298…`**；**已部署**。
- 预期：`CCD重叠` 从平均 72.5µs/最慢 825.8µs 塌到几 µs；`CCD细化` 剩下主要是平移（热态约 15µs×50≈0.75ms）。若还需再降，下一刀是只平移 Min/Max 的轻量 CCD 列表。

### 11.29 2026-10-20 13:42：布尔早退后仍 20µs/次 —— 加整段扫掠轴预检

- 13:41 日志：`[PartsOverlap] SAP ... 轴区间重叠 X=False Y=False Z=False`（组停点）；`CCD平移` 首次 888.4/平均 35.2，`CCD重叠` 首次 41.0/平均 19.3，`CCD细化=5928.7`；第二次 `CCD细化=1510.3`、`CCD平移=8.6/17.4`、`CCD重叠=20.3/31.2`。
- 拆分结论：布尔早退已把重叠从平均 72.5 降到 19.3–20.3µs，但 50 次采样仍在**反复证明同一个横向不相交**；每采样 20µs ×50 ≈1ms，加平移 ~0.5ms。
- 修法：`SweptAxisEarlyOut` —— 在进采样循环前，把 B 沿 `delta` 的整段扫掠区间与 A 比一次；任一轴（X/Y/Z）整段无区间重叠 ⇒ 不可能接触，直接返回组停点。`HasSweptAxisOverlap` 用扩展区间（`min+min(0,d)` / `max+max(0,d)`），B 按 min 排序不变。
- 新增台架 `HasSweptAxisOverlap_MatchesBruteForce`（300 组随机 vs 暴力）。
- 闸门 11/11（496/**576**/6251）、变异 30/30、双字节 **`9FB59A25…`**；**已部署**。
- 预期：紧凑 256 near-miss 的 Y 轴整段无重叠 ⇒ 采样循环完全不进，`CCD细化` 从 1.5ms 掉到 **~0.1ms**（两次收集 + 一次轴预检）；日志看 `[CCD细化] 扫掠轴预检 early-out 轴=Y`。

### 11.30 2026-10-20 13:50：整段扫掠轴预检生效，50 次采样被完全跳过

- 日志：`[CCD细化] 扫掠轴预检 early-out 轴=Y nA=256 nB=256 delta=(-99.0,0.0,0.0)`；`[碰撞子段·首次] CCD细化=2341.6µs`。
- **关键证据**：整份日志没有 `CCD平移` / `CCD重叠` 的 first-seen 行 ⇒ 采样循环一次都没进；1.5–6.5ms 的 50 次采样/重叠成本被完全消除。
- 2.34ms 是冷启动（JIT + 一次性日志），不是热态；但结构上已证明 near-miss 只剩两次 256 件收集 + 轴预检。
- 第二次点击发生了，但 300 步 `[碰撞链成本]` 窗口仍未打印（游戏再次停在暂停/未推进状态）。
- 待取消暂停跑 ~6s（不要再点）拿热态窗口；预期 `CCD细化` ~0.1ms、`CCD平移/CCD重叠` 不出现。
- 交付件 `9FB59A25…` 未变；闸门 11/11（496/576/6251）、变异 30/30。

### 11.31 2026-10-20 13:52 热态：`CCD细化` 平均 1207µs = 冷 2341.6 + 热 **72.4µs**

- 窗口：`CCD=2354.7/8916.6`、`CCD细化=1207.0/2341.6`、候选 4、多格船 4。`CCD细化` 的 2 次调用中，最慢 2341.6 是冷启动；另一次 = 2×1207.0 − 2341.6 = **72.4µs**。
- 之后所有窗口 `候选=0`、无 CCD，配对循环 1.7–2.3µs。
- 与改前对比：热态 3326–5253µs（50 次采样）→ **72.4µs**，约 **46–73×**；且 50 次采样/重叠完全不再执行。
- 72.4µs 的构成 = 两次 256 件收集（约 25µs×2）+ 轴预检（约 20µs），已是这条 near-miss 的合理下限。
- 冷启动 2.34ms 是一次性 JIT + 一次性日志；生产 `DebugDetailedCollision=false` 时还会更低。若要压冷启动，需单独预热（未做）。
- 交付件 `9FB59A25…` 未变；闸门 11/11（496/576/6251）、变异 30/30。**item 1 的 part CCD 优化到此收口。**

### 11.32 2026-10-20 13:53–13:54 收官正确性检查：全过

- **10 km/s 相邻格对穿**：`[TOI诊断] prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) n=(1,0,0) vRel=10000 ⇒ 爆炸`；两个 Part 被摧毁；`CCD细化=0.3µs`（1×1 件，立即返回），`爆炸` 首次 3133.4µs（一次性 JIT）。
- **256 长条**：G265/G266 三次 `1/1、1/1、8→0`，位置迭代 1/1/2，接近速度 6.0/4.4/4.4，首法线 (1,0,0) —— 与旧基线逐项一致。
- **复杂碰撞 32/32 PASS**：S1–S4 记录数均 1；角动量相对误差 5.95e-19 / 3.43e-16 / 1.28e-7 / 6.20e-7。
- **多part 一键验收 PASS**（总判定 PASS；B7 256 件 5/5、B5/B6/批3/批5 全过；唯一 UNCHECKED 仍是 PFView 盒体可见性视觉项）。
- **紧凑 256 part CCD**：`[CCD细化] 扫掠轴预检 early-out 轴=Y`；50 次采样跳过；热态 `CCD细化≈72.4µs`（2×1207.0−2341.6），冷 2341.6µs 为 JIT+日志。
- 碰撞链：256 长条 `配对循环=83–99µs`（候选 300）；`最深对=66–83µs`；10 km/s 窗口 `CCD=1638.7/3275.6`、`爆炸=3133.4`、`CCD细化=0.3`。
- 唯一 ERROR = 原版 `cof.moretorture` packageId 重复。
- 交付件 `9FB59A25…` 已部署（仓库 + 游戏目录同哈希）；闸门 11/11（496/576/6251）、变异 30/30。**收官通过。**

### 11.33 2026-10-20 合并 origin/master 并推送

- 推送前备份：本地分支 `backup/collision-perf-20261020-premerge` + tag `premerge-collision-20261020` + `_backups/20261020-1355-碰撞收官-合并前.bundle`（49MB，不入库）。
- 远端 `origin/master` 有 5 个 PFView/太空战 AI 提交（`8955a37..`）；直接推 master 被拒。合并冲突 9 个，解决：
  - `PFView GUI/Scene/MapRelief`：采用远端新版（本地多part PFView 改动保留在备份分支；`ShipModelRenderer` 另行合并）。
  - `ShipModelRenderer`：远端蒙皮 tint + 本地 B3 零件姿态 / B8 残骸色 / `PartColorFor` / `skipPartIds` 合并。
  - `Window_Steering`：远端滚动/本地化 UI + 本地惯量读数与 I 加权限速；新增 `PFV_Pilot_RateAxes` 中英翻译。
  - `SteeringController`：远端 `SteeringMath` 方向/精度 + 本地逐轴 I 加权限速。
  - `SpaceEntityGroup`：`IsCrippled` 检查 + 远端 `BurnCommandVersion++`。
  - `Pure.Tests.csproj`：`InertiaTensor` + `SpaceAI` 并集。
  - DQuaternion 与远端代码：`EncounterShipFactory`/`FollowCamera`/`Scene` 显式 `ToQuaternion()` 适配。
- 合并后闸门 11/11（**813 纯数学 / 771 游戏 / 6251 移植面**，207 warnings）、变异 30/30；Release 双字节 = **`A2504E4512ADA3C8…`**。
- 已推送：`origin/master` = **`a3b4cb5`**（合并提交 `3e10df2` + 交接文档）；本地 `master` 已 fast-forward 到同点。
- **合并件 `A2504E45…` 已部署**（仓库 + 游戏目录同哈希，已核）；待游戏内冒烟：PFView 操舵/蒙皮/云层/雷达 + 碰撞 32/32/256/10km/s。

### 11.34 2026-10-21：合并件冒烟通过 · OBB 窄相缺 AABB 前置排除（`最深对` 1–2.9 ms 尾延迟的根因）

**A. 合并件冒烟（`A2504E45…`，00:11–00:13 同一局）——通过**

- 多part 一键验收 **12/12 PASS**（不变式 38/38、值判据 51/51；唯一 UNCHECKED 仍是 PFView 盒体可见性视觉项）。
- 复杂碰撞一键（00:12:50）**32/32 PASS**，4/4 组有撞击记录。
- 256 长条：三次 `初始/末接触=1/1、1/1、8→0`、位置迭代 1/1/2、vRel 6.0/4.4/4.4、首法线 `(1,0,0)` —— 与基线逐项一致。
- 10 km/s 相邻格对穿：`[TOI诊断] prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) ⇒ 爆炸`；`半径=13848m 能量=2.5e10J vRel=10000 损伤Part=2`。
- 唯一 ERROR 仍是原版 `cof.moretorture` packageId 重复。PFView/操舵/蒙皮/云层/雷达无 PFL 异常。
- ⇒ **合并件（含 9 个冲突文件的解决）可以销账。**

**B. 同一日志暴露的新尾部（修复前）**

- 54 个 256 长条窗口：`最深对` **平均 73.8 µs**（与旧基线 66–83 一致），但 **24/54 窗最慢 >1 ms、13/54 >2 ms、max 2.9 ms**；尖峰全部落在 `最深对`，`组缓存/球快筛/扫掠盒` 全程 ≤0.2 µs。
- **先排除 GC**：`[步耗时·尖峰]` 全程只有 3 条且都能逐阶段归因（预取建表 3,092 / 首撞 apply 2,586（块①c 1,398）/ 机动 apply 2,617），没有"残差≈整步"的 GC 签名；移动段数万步里也没有。

**C. 根因（代码级）**

`ConsiderPartPair` / `TryPartContact` 的 **OBB 分支直接进 15 轴 SAT**，而便宜的 `AabbOverlap` 被留在 `else`（无姿态）分支 ⇒ 带姿态的船每个候选都付一次 SAT。而 SAP 只按**扫掠轴**出候选（另外两轴还没验），候选数随两船相对姿态摆动。

`PartAabb.Min/Max` = `center ∓ ProjectedHalfExtents`，是 OBB 的**投影包围盒** ⇒ AABB 不相交则 OBB 必不相交（SAT 完备）⇒ 前置排除**结果逐位不变**。

**D. 台架（`CollisionObbPreRejectTests`，Release）**

| 读数 | 值 |
|---|---|
| SAP 候选随转角摆动（256×256 长条，件 40×2.2×40、层距 2.2 m） | **493（0°/90°）→ 9,435（45°）** |
| OBB-SAT 单价（同轮中位） | **469–1,109 ns/对**（随 tier 波动） |
| 旧路径成本 = 候选 × 单价（45° 峰值） | **≈ 4.4 ms** |
| 加前置排除后同几何 | **0.37–0.91 ms**（含事件排序+遍历）；8,265 个候选**全部**被 AABB 拒掉、**0 进 SAT** |
| 与 oracle 对拍 | 200 组随机姿态（最深对）+120 组（接触集合），深度 1e-12 / 坐标 1e-9 逐位一致 |
| 计数守恒 | `拒 + 进SAT == SAP 候选数` |

⇒ 候选数随姿态摆动就是"游戏内尖峰间歇出现"的来源；2.9 ms ÷ 0.47–1.1 µs ≈ 2,600–6,200 个候选，与 256 长条在接触姿态下的裁剪盒件数同量级。

**E. 改动**

- `CombatManager.ConsiderPartPair` / `TryPartContact`：OBB 分支前加 `AabbOverlap` 前置排除（两处各 ~6 行，含计数）。
- `PerfProbe`：新增子段 `part盒重组`（`ColStagePartBuild`）与 `SAP枚举`（`ColStageSap`）——**都嵌套在 `最深对` 内，不要重复相加**；新增计数 `SAP对`（总/单次最大）、`OBB粗筛=拒N/进M`，随 `[碰撞链成本]` 行尾 `窄相计数：` 输出，窗口切换清零。
- 测试：`Source/PioneerFramework.Tests/CollisionObbPreRejectTests.cs`（4 条：随机姿态对拍 ×2 / 计数守恒 / 候选-转角台架）。
- 变异：新增 **M31**（撤掉前置排除 ⇒ 计数测试必红）。

**F. 闸门与交付**

- `test-all` **11/11**：813 纯数学 / **775 游戏**（+4）/ 6251 移植面 / 207 警告 / 确定性 Release 双构建同字节。
- 变异 **31/31**（M15/M28/M30 曾被 CRLF 假红，见 H）。
- 交付件 **`417ED28607E53C9B…`**（2,236,416 B），**已部署**（仓库 + 游戏目录同哈希，已核）。

**G. 待游戏内（下一步）**

同一局点「256 长条」→ 看 `[碰撞链成本]` 的 `最深对` 最慢（预期 1–2.9 ms → **0.1–0.3 ms**）、新增的 `part盒重组`、`SAP枚举` 与 `窄相计数：SAP对=… OBB粗筛=拒…/进…`（"拒"应占绝对多数）。随后照旧跑复杂 32/32、10 km/s 相邻格对穿。

**I. ⚠ 同日 00:42 游戏内日志：上面 C 的归因**错误**，真凶是 part 盒重建**

用户 00:40–00:42 一局（256 长条 + 复杂碰撞一键）：

- **行为零变化**：三次接触 `1/1、1/1、8→0`、迭代 1/1/2、vRel 6.0/4.4/4.4、首法线 (1,0,0) —— 与基线逐项一致；复杂碰撞 **32/32 PASS**（S1–S4 角动量守恒读数同前）。
- **OBB 前置排除在该场景一次都没触发**：`窄相计数` 里 `OBB粗筛` 整段缺席（=0）—— 因为 256 长条的零件**没有自身姿态**（`UseObb=false`），走的是本来就有 AABB 粗筛的那条路。⇒ 那一条是"台架上成立、这个场景用不上"，**不是**本次尾巴的解（对真正带姿态的船仍有效，台架 9,435 候选 → 4.4 ms 可避免）。
- **新仪器把尾巴指对了**：`part盒重组` 平均 **35–45 µs**、14 个窗口里 **5 个出现 1.5–2.1 ms**；而 `SAP枚举` 只有 **38 µs/次**、`SAP对` 恒 **768/步**（候选不随姿态爆炸）。
- **根因**：`EnsurePartBoxes` 每个 epoch（每步）重建 part 盒时**无条件跑三轴排序**——2 组 × 3 轴 × (`double[256]`+`int[256]`) = **18 KB/步纯垃圾**，而轴序只有 CCD 用。GC 正好落在重建里 ⇒ 偶发 1.5–2.1 ms（"自己产垃圾、自己挨"）。
- **修法（已部署）**：①轴序**惰性化**——重建只 `InvalidateAxisOrders()`（置 null），`PartsOverlapCore` / `SweptAxisEarlyOut` 按需 `EnsureAxisOrders()`（后者必须补，否则紧凑 256 近失的整段扫掠轴预检会悄悄失效）；②`BuildAxisOrder` 的 keys 暂存复用、三份下标写回 `orderX/Y/Z` 自身（只在长度不够时新分配）；③`[碰撞链成本]` 新增 **`GC回收=g0/g1/g2 暂停=X.Xms`**（窗口增量）直接验证 GC 假设。
- 判据：`CollisionAxisOrderLazyTests` 3 条（惰性为空 / 几何变更后顺序跟着变 / 惰性与急切重建逐位一致）；变异新增 **M32**（`InvalidateAxisOrders` 改空操作 ⇒ 必红）。
- 闸门 11/11（813 / **778** / 6251）、确定性 **`0D6FA96383EC0E28…`**、变异 9/9（CombatManager 相关九条：M5/M7/M12/M15/M28/M29/M30/M31/M32）、**已部署**（仓库 + 游戏目录同哈希，2,236,928 B）。
- **待游戏内复验**：同一按钮 → `part盒重组` 最慢应从 1.5–2.1 ms 掉到 <0.2 ms，`GC回收` 的回收次数/暂停量应明显下降（若两者都不降，则尖峰不是 GC，下一刀查 `CollectPartAabbs` 本身的慢路径）。

**J. ✅ 00:51–00:53 游戏内复验（`0D6FA963…`）：尾部消掉，行为零变化**

| 256 长条稳态窗口 | 修前（`417ED286…`） | 修后（`0D6FA963…`） |
|---|---|---|
| `part盒重组` 平均 | 35–45 µs | **21.7–22.5 µs** |
| `part盒重组` 最慢 | **1,499–2,089 µs**（14 窗里 5 窗） | **104–157 µs**（无 >0.3 ms） |
| `最深对` 最慢 | 1,544–2,134 µs | **155–165 µs** |
| `船对` 平均 | 83–90 µs | **66–71 µs** |
| `GC回收` | 无读数 | **5×gen0 / 300 步，暂停 8.6–9.7 ms/窗**（≈0.1% 墙钟） |

- 三次接触仍 `1/1、1/1、8→0`、迭代 1/1/2、vRel 6.0/4.4/4.4、首接触坐标与首法线 `(1,0,0)` 逐项一致；唯一 ERROR 仍是原版 packageId 重复。**⇒ 轴序惰性化 = 尾部 10–13×、平均 ~20%，行为零变化。**
- ⚠ **一个待观察**：本局碰撞发生在 t=94（上一局是 t=1568），最早两窗出现 **`SAP枚举` 7.4/7.7 ms 单次峰**、平均 215/176 µs；从第 3 窗起回落到平均 35–41 µs、最慢 ≤126 µs。判为**早期 tier/JIT**（只有最早两窗有，且该局热得更晚），`[UNVERIFIED]`；若以后在热态窗口再看到 >1 ms 的 `SAP枚举`，再按"事件排序/ArrayPool"查。
- **收口**：碰撞窄相尾延迟到此为止；本线剩下的已知毫秒级项只有**交会引导单次 9–21 ms**（§4.6，节流 120 s 已落，缓存/异步未做）。

**K. ✅ 2026-10-21：交会引导 9–21 ms 的真因 = .NET 10 分层编译（tier0），不是几何**

- **台架先证伪"几何慢"**（新文件 `Source/MechJebLibTest/LadderPlanCostSlowTests.cs`，net48 Release）：
  | 几何 | MakePlan | 说明 |
  |---|---|---|
  | 同轨 90° | 0.24–0.27 ms | 与旧台架一致 |
  | 7000→8100 km | 0.29–0.37 ms | 选 Hohmann；霍曼搜索 0.25–0.30 ms |
  | 7000→12000 km | 0.39 ms | 选 Hohmann |
  | 7500→7700 km | 0.50 ms | 选 **PhasingOrbit**（霍曼被圈数上限拒） |
  | 月球 2900→3300 km | 0.41 ms | 游戏「绕月交会·异轨」同几何 |
  → **全会话 0.2–0.5 ms，量不到 9–21 ms**；分解：`NextClosestApproachTime`（8×20=160 次双轨传播）0.066 ms、霍曼窗口搜索 0.2–0.3 ms。
- **关键差异**：net48 台架**没有分层编译**；游戏是 .NET 10（Waylith CLR）**开了 tiered JIT**，而 `MakePlan` 每组每 30–120 s 才调一次 ⇒ **可能永远停在 tier0（未优化）**。
- **判决性测量（net10，新用例 `LadderWarmupCurveTests`）**：同一进程内**首次** `MakePlan` = **11.9–15.0 ms**，24–32 次后中位 **0.7–0.8 ms**；PhasingOrbit 支稳态 **2.1–2.4 ms**。游戏读数 6.9–9.2 ms 正落在 **tier0 区间** ⇒ 假设成立。
- **修法（`RendezvousLadder.Warmup(reps)`，`FinalizeInit` 调 32 次）**：加载期用合成同面圆轨连调两条真实会走到的支（Hohmann 7000→8100；PhasingOrbit 逐相位试到真的落该支），结果全部丢弃、不碰状态；DevMode 打一行
  `[阶梯·预热] [Hohmann] 首/中位/末 ms｜[Phasing] 首/中位/末 ms`。
  与 `CombatManager.WarmupCollisionPaths` 同一手法。代价 = 加载期一次性 ~40–90 ms。
- **预期**：`[阶梯·耗时]`（阈值 2 ms）从 6.9–9.2 ms 降到 ~0.7–2.4 ms（4–10×），多数组不再打印。
- **✅ 01:04–01:07 游戏内复验（两轮交会 G2→G1、G4→G3，各 3 件 4000 kg、同轨 30°）**：
  - `[阶梯·预热] [Hohmann] 首 1.51／中位 1.03／末 0.83 ms｜[Phasing] 首 3.27／中位 2.63／末 3.01 ms（选中 PhasingOrbit）`
    —— ⚠ 游戏内**首调只有 1.51 ms**（net10 台架是 11.9–15 ms）⇒ Waylith CLR 的分层/预热行为与测试宿主不同，**in-game 收益不能全记在"tier0→tier1"账上**（机制标 `[部分未证]`）。
  - `[阶梯·耗时]`：**2.2 / 3.3 / 3.1 ms**（原 6.9–9.2）⇒ **2.8×**。
  - `[交会引导·耗时]` 整段：**7.4 ms（首拍）/ 3.5 / 3.4 / 3.0 ms**（原 15.1 / 7.1）⇒ 稳态 **2–3×**。
  - 两轮都正常走 `PhasingOrbit → Hohmann`（Δv 431.7 / 433.5 m/s），无 PFL 异常；`[Guidance] 已到位但残余相对速度 5.17 m/s 超过一步可给` 是既有"总修缮"现象，不是本批引入。
  - **残留（登记）**：稳态 **2.2–3.3 ms/次**仍是真算法成本（PhasingOrbit 支最贵）。再往下只有两条路：①不误拒的窗口早退界（无证据）；②**异步/延后消费**（现有 `ladderPrefetch` + `TryUseLadderPrefetch` 的指纹校验正好能承载"上一拍算好、本拍校验后消费"，属结构改动，未做）。
- **残留（登记，不接）**：PhasingOrbit 支稳态 2.4 ms 来自"霍曼窗口搜索跑完才发现超圈数"；要再削必须先有不误拒的早退界（§4.6 候选①/③），目前无证据。
- 闸门 11/11（813 / **779** / **6253**）、确定性 **`61B7179EF7E07FC8…`**（2,238,976 B）**已部署**（仓库 + 游戏目录同哈希）。

**K2. 2026-10-21 下午：把"冷启动会不会每次重付"钉死（`0C3481A437C63D5D…`）**

用户问"怎样才能不用每次都吃这个冷启动"。先给结论：**冷启动只吃一次**（已挪到加载期），剩下的 2–3 ms 是算法本身。证据链：
- 上一版游戏内预热曲线：`[Hohmann] 首 1.51／中位 1.03／末 0.83` —— **首调不是 12 ms**（真冷长啥样见 net10 台架 11.9 ms）；正式规划 2.2–3.3 ms 与预热里 Phasing 支稳态 **2.14–2.35 ms 同量级** ⇒ 不再有"越用越慢"的冷启动特征。
- 本批两件事让"遇到新分支"也不再冷：
  1. 预热几何**绑当前天体的 mu/安全半径**（旧版写死地球档 ⇒ 月球档的周期/传播路径其实没被走到）：`RendezvousLadder.Warmup(mu, bodyRadius, reps)`，半径取 1.40/1.54/1.62 倍；
  2. 覆盖 **PhasingOrbit 抬轨 / 压轨** 两支（`DeltaVToChangeApoapsis` vs `Periapsis` 是两段不同代码）。⚠ **压轨支实测造不出落 PhasingOrbit 的几何**（各种相位都先被霍曼接收）⇒ 该支未覆盖，登记为低风险（真遇到时只多一次 ~2–3 ms 冷启动，不会错）。
- 探针：`[阶梯·耗时]` 加了 **`#序号`**，且**前 12 次无论快慢都打印**（之后仍只在 >2 ms 时打）——下次日志直接看首末是否衰减，不用再猜。
- 台架曲线（net10，`LadderWarmupCurveTests`，绑地球 mu/半径）：`[Hohmann] 首 0.94／中位 0.80／末 0.64`、`[Phasing抬] 首 2.74／中位 2.14／末 2.35`、`[Phasing压] 0.84（选 Hohmann，未覆盖）`。
- 闸门 11/11（813 / 779 / 6253）、确定性 **`0C3481A437C63D5D…`**（2,238,976 B）已部署。

**H. 坑（第二次复现，已入记忆）**

仓库里的源码存的是 **LF**，而 Windows checkout（`core.autocrlf=true`）会把工作区写成 **CRLF** ⇒ 变异清单里**多行 `oldText`（按 LF 书写）命中 0 次**，M15/M28/M30 全假红。
- 判据：`git ls-files --eol <file>` 必须 `w/lf`；`CombatManager.cs` 实测 `w/crlf`。
- 已做两层：①把该文件转回 LF；②`MutationCheck.ps1` 匹配前统一按 LF（**还原仍走字节备份**，逐字节性质不变），并已用 CRLF 版文件实测 3 条全过。
- ⚠ 本次 `edit` 还剥掉了 `tools/MutationCheck.ps1` 的 **UTF-8 BOM**（PS 5.1 按 ANSI 读无 BOM 文件 ⇒ 中文注释乱码、解析失败）⇒ 已补回。**改 .ps1 后必须核 BOM**。

**L. 2026-10-21 下午：PhasingOrbit 支去掉"先算完再丢"的霍曼搜索（解析预判门，`438C879E…`）**

- **诊断**（新增 `HohmannSearch_OnPhasingGeometry_ReturnsWhat` 读数）：7500→7700 km、相位 90° 那档，霍曼搜索**成功收敛到 6.21 圈**（`dt1=56,651 s` / 周期 9,126 s），随后被"圈数 < 5"拒掉 ⇒ 那 ~2 ms 是**先算完再丢**，不是"搜不到"。
- **修法**：近圆共面两轨的窗口时刻有闭式解 `RendezvousLadder.EstimateHohmannWaitSeconds`：
  `tof = π√((a1+a2)³/(8μ))`、`φ_rel + (n2−n1)·t_b + n2·tof = π (mod 2π)` ⇒ 解最小非负 `t_b`。
  在昂贵搜索**之前**先判：`est/period > maxPhasing + 0.5` **且两轨 e < 0.005** ⇒ 直接建调相轨道、跳过搜索。
- **安全判据**（`Source/MechJebLibTest/HohmannAnalyticWindowTests.cs`，4 条）：
  - 336 组圆轨：搜索接受 251、被解析跳过 32、**违规 0**；接受档解析 vs 搜索**相对误差 0%**（同一圆模型）；
  - 192 组 e≤0.005：接受 134、跳过 16、**违规 0**；
  - **e=0.03 会误判**（2 例：搜索在 0.00/0.93 圈找到窗口，解析估 6.36/14.66 圈）⇒ 所以加 **e<0.005 适用门**；超门就退回搜索（行为不变）；
  - 端到端：已知 6.21 圈几何现在 `status=…跳过霍曼搜索`，`MakePlan` 中位 **0.108 ms**（原 ~2.0–2.7 ms，**~20×**）。
- **行为等价性**：跳过时旧路径本来也会拒掉那个远窗口 ⇒ 落到同一支（PhasingOrbit）；接受档 0 违规 ⇒ 选中级不动。
- 闸门 11/11（813 / 779 / **6258**）、确定性 **`438C879E8DEEDB06…`**（2,241,536 B）**已部署**。
- **待游戏内**：`07 场景 · 多part` →「交会·批量 20 组」+ `[阶梯·耗时]`；Phasing 档应从 2.2–3.3 ms 落到 ~0.1–0.3 ms。**未命中的几何仍走搜索**（est 落在 [上限, 上限+0.5] 或 e≥0.005），所以日志里两种都可能出现。
- **13:2x 首跑结论：演示本身验不到**。20 对是**严格同轨**（同半径、只差相位）⇒ `n2−n1=0` ⇒ 解析式按设计返回 NaN（同轨窗口无穷远），预判不触发；霍曼搜索也被 `T_syn > 200×t_Hohmann` 护栏立刻放弃 ⇒ 那 0.8–1.3 ms 是 **NCA 的 160 次传播 + 调相规划**（最便宜的一条路）。`跳过霍曼搜索` 只出现 1 次（G32 燃烧后半径变了、est=28.36 圈）。⇒ 演示已改成**异半径**（目标再高 200 km、相位 30°+15°·i，`75D1109828ADC9B2…` 已部署），下一次跑才能系统性验到。

**M. 2026-10-21 下午：闭式霍曼替掉"可接受窗口"的搜索（第二刀，`2705A740…`）**

- **先判**（`Source/MechJebLibTest/HohmannFastPathComparisonTests.cs`，240 组近圆共面）：
  - **Lambert 快路试过、否决**：霍曼是 **180° 转移**，固定时刻 Lambert 在该处近乎奇异 —— 某些相位解出 **17 km/s** 的另一支（搜索给 59.41），Δv 相对差中位 5,471%。⇒ 这一档不能用 Lambert。
  - **闭式霍曼**（`tof = π√((a1+a2)³/(8μ))`，两发沿当地速度方向的切向量）：与搜索对照 **Δv 相对差 中位 0.00% / 最大 0.01%**、点火时刻差 **中位 1 s / 最大 10 s**、240 例**全都不更贵**。
- **接线**（`RendezvousLadder`，同一道近圆门 `e < 0.005` + 共面）：
  - `est > 上限 + 0.5` ⇒ 跳过搜索、直接建调相轨道（上一批）；
  - **`est < 上限 − 0.5` ⇒ `TryBuildClosedFormHohmann` 闭式两发，不跑搜索**；
  - 边界带 `[上限−0.5, 上限+0.5]` ⇒ 仍跑原搜索（让"接不接受"的决定保持原样）。
- **端到端**：`MakePlan` 在可接受霍曼几何上 **0.050 ms**（原搜索 1.7–2.7 ms，**~34–54×**）；`status` 带「霍曼拦截（闭式）」。
- **这是行为改动**（Δv ≤0.01%、点火时刻 ≤10 s 的差异），已按判据钉住；`e ≥ 0.005` 或边界带仍走原搜索 ⇒ 那部分逐位不变。
- 小闸门：MJ 侧 Ladder/Hohmann 族 **32/32**、net10 侧 **2/2**；确定性双构建 **`2705A7404D50A65D…`**（2,242,560 B）**已部署**。
- **待游戏内**：批量 20 组按钮里，"霍曼被接受"的组应从 1.7–2.7 ms 掉到 **<0.1 ms**（低于阈值不再打印），`status` 出现「闭式」。

**N. 2026-10-21 收口（用户："暂时先这样，我怕正确性出问题"）**

**停在哪**：解析预判门 + 闭式霍曼已上线并部署（`2705A7404D50A65D…`），**边界带闭式化**与**异步延后消费**都**不接**（登记待触发）。

**全量闸门（收口跑）**：11/11；813 纯数学 / **779 游戏 / 6260 移植面**（+2 = 快路对照台架）；确定性双构建 = 部署件哈希；207 警告。

**已立的正确性判据**（本次两块改动）
- 适用范围：只在 `relInc < 0.05°`（霍曼分支原门）且**两轨 `e < 0.005`** 时才用解析式；
- 三档判据：`est > 上限+0.5` ⇒ 跳过搜索；`est < 上限−0.5` ⇒ 闭式；**边界带 [上限±0.5] 仍跑原搜索**；
- 语料①（`HohmannAnalyticWindowTests`）：336 组圆轨 + 192 组 e≤0.005，**"搜索接受却被解析跳过"= 0 例**；
- 语料②（`HohmannFastPathComparisonTests`，240 组）：闭式 vs 搜索 **Δv 中位 0.00% / 最大 0.01%**、点火时刻 **中位 1 s / 最大 10 s**、**240 例全不更贵**；
- 反向对照：**e=0.03 时闭式会误判**（2 例）⇒ 所以适用门是 0.005，超门一律退回搜索。

**残余风险（如实列出，未覆盖）**
1. 语料半径比只到 **1.35**、mu/bodyRadius 只用地球档；**月球档（g 小约 40×）**未进语料 —— 模型误差是否仍 <0.5 圈，未验。
2. `e` 在 **0.005 边界附近**（如 0.0049）未单独扩样；0.005–0.05 区间走原搜索（安全）。
3. 计划与旧版**不再逐位相同**（Δv ≤0.01%、UT ≤10 s）；若某条冻结验收隐含依赖旧窗口，只能靠游戏内长时间交会发现。
4. 引导闭环在窗口附近对 0.1% 时间偏移的表现未单独观测（物理自洽，但未实测）。

**回退路径**（单点，各自独立）
- 闭式：删 `RendezvousLadder` 里 `TryBuildClosedFormHohmann` 那个 `if` 分支 ⇒ 回到搜索；
- 跳过搜索：删 `estOrbits > maxPhasing + …` 那个 `if` ⇒ 回到"先算完再丢"；
- 交付件回退：`438C879E…`（只有预判门）/ `75D11098…`（只有演示改动）都在 git 历史里。

**若要加保险（登记，待触发）**
- **DevMode 影子对照**：走闭式时同时算一次搜索，把 Δv/UT 差打进日志（双倍成本，仅 DevMode）——这是最直接的"持续自证"，比再跑语料更强。
- 边界带闭式化（进一步改行为，暂不接）。
- 异步延后消费（结构改动，暂不接）。

**O. 2026-10-21：备份 + ①（窗口搜索 → 相位标量求根）原型台架**

- **备份**：`_backups/20261021-1354-引导闭式化收口-窗口1维求根开工-源码快照/`（948 文件 / 35.1 MB；DLL `2705A740…`）。
- **原型**（`Source/MechJebLibTest/HohmannPhaseRootFindPrototypeTests.cs`，只量不接）：把"霍曼窗口"写成相位残差
  `sin(θ(t))`（`θ` = 自船 t 时刻半径与目标 t+τ 时刻半径的夹角，`τ = π√((r1+r2)³/(8μ))`），
  粗扫 + 二分求根，再在根上用闭式两发算 Δv。**不用 Lambert**（霍曼 180° 是它的奇异点）。
- **288 组圆轨语料结果**：求根 288/288；**Δv 相对差 中位 0.06% / 最大 0.87%（100% ≤1%）**；
  **窗口时刻差 中位 7 s / 最大 156 s（96% ≤60 s）**。
- ⚠ **原型第一版被 atan2 分支切口骗了**（残差直接取 `θ−π` 并归一到 ±π ⇒ 把切口当根，窗口差出 4 圈）；
  改成 `sin(θ)` + `cos(θ)<0` 过滤后立刻对上了 —— 记下来：**"求根"类改动先验证残差连续**。
- **成本口径（重要）**：48 点粗扫 + 20 次二分 ≈ 270 次传播，**并不比原搜索便宜**；
  真正的快路必须是 **解析种子（`EstimateHohmannWaitSeconds`）+ 3–5 步牛顿**（≈8 次求值）。
- 下一步（未做）：把语料扩到 `e ≤ 0.05`、改用"解析种子 + 牛顿"，再决定要不要接线。
- 下一步（未做）：把语料扩到 `e ≤ 0.05`、改用"解析种子 + 牛顿"，再决定要不要接线。

**P. 2026-10-21：① 的结论 —— 近圆成立，偏心不成立（搜索不是浪费）**

按上一节做的两步（都是台架，未接线）：

1. **解析种子 + 牛顿**（`e≈±0.02 / ±0.05` 语料，144 组）：144/144 都收敛到"对面"根，
   平均 **12.6 次评估**（≈38 次传播），但 **Δv 相对差 中位 16.85% / 最大 83.68%（仅 72% 在 1% 内）**、
   窗口差 中位 **2959 s**。
2. **扫整个会合周期取"Δv 最小的那个根"**（排除"只取第一个根挑错"的解释，144 组）：
   **Δv 中位仍 16.41% / 最大 83.68%（71% 在 1% 内）**、窗口差 2714 s。

⇒ **根选择不是原因**。原因是：**搜索在偏心几何上会换转移时长 τ（非霍曼、非切向），Δv 比"切向霍曼族"低 ~17%**
（我们的闭式把 τ 锁成霍曼半时长、两发都沿当地速度）⇒ **1 维相位求根不能替掉偏心档的搜索**，
真替了就是**多烧约 17%（最坏 84%）的推进剂**。

**结论（登记，判过不接）**：
- ① 的适用面 = **近圆**（`e` 小到 Δv 与窗口无关的那一档，我们已用闭式覆盖到 `e<0.005`）；
- `e ∈ [0.005, 0.05)` 的 1.7–2.7 ms **是在买真实的优化**（更省的 τ），不是浪费 —— 不动；
- 这与 MJ 保留搜索的设计自洽：**偏心两冲量没有闭式，只有"优化"**。

至此"交会引导"这条线的数学空间已经摸到底：能闭式的都闭式了（圆–圆窗口/Δv、跳过门），
剩下的要么是**真优化**（偏心 τ），要么是 **Lambert 的超越性**（无闭式），要么是**结构问题**（异步/预取，已登记不接）。

---

### 11.37 2026-10-21 晚：交会引导"正确性保险"（语料扩到月球/小行星 · 偏心门边界 · DevMode 影子对照）

**背景**：用户 2026-10-21 晚「全身心投入后端」⇒ 选线 = §11.36-N 里**自己登记的两条"语料没覆盖"**的风险（①月球档未进语料、②`e≈0.005` 边界未扩样），外加同节「若要加保险」的第一条（DevMode 影子对照）。

**A. 先谓词化（行为不变，只为让边界可测）**
`RendezvousLadder.AnalyticGateApplies(selfEcc, targetEcc)`：把原来内联在 `MakePlan` 的两次 `e < 0.005` 抽成一个 internal 谓词。语义逐字不变 —— `0.005` 本身**不进**（严格 `<`）、`NaN` **不进**（退回搜索）。抽它的唯一理由：边界值过去只有"构造出刚好踩线的整条几何"才验得到 ⇒ 等于验不到。

**B. 语料（新 `Source/MechJebLibTest/HohmannGateCorpusTests.cs`，net48 台架，8 条用例）**

| 语料 | 用例 | 搜索接受 | 解析跳过 | 违规 | 接受档最大圈数误差 |
|---|---|---|---|---|---|
| 地球（正对照） | 672 | 492 | 164 | 0 | 0.001 |
| 月球（μ=4.9048695e12，R=1,737.4 km） | 672 | 492 | 164 | 0 | 0.001 |
| 小行星（μ=1e10，R=300 km） | 672 | 492 | 164 | 0 | 0.001 |
| 偏心边界（e∈{0, 0.002, 0.004, 0.0045, 0.0049} 两轨组合） | 288 | 168 | 108 | 0 | 0.069 |

- 三体读数**逐项相同** ⇒ 解析式与 μ / 天体半径无关（尺度不变性），交接风险①**关闭**。
- 边界档最大误差 0.069 圈 ≪ 0.5 圈余量 ⇒ 风险②（门内侧）**关闭**；门外侧本来就走原搜索，行为不变。
- 闭式 vs 搜索（月球 / 小行星各 240 组）：Δv 相对差 **中位 0.00% / 最大 0.01%**，240/240 **都不更贵**。
- 月球端到端：`1.5R → 1.54R、90°` ⇒ `跳过霍曼搜索`（6.20 圈，与地球档 6.21 同族）；`1.4R → 1.05R、30°` ⇒ `闭式`，与搜索 **Δv 34.218 vs 34.218、点火 UT 逐位相同**。

**C. 判据教训（写下来别再犯）**
首版把地球台架的 `点火时刻差 < 15 s` **绝对门**照搬到别的天体 ⇒ 小行星档 20 s 假红。真正尺度无关的是相对量：20 s / 11,922 s 与地球 10 s / 5,730 s **都是 0.11% 周期**。判据改为 **< 0.5% 周期**（日志仍打绝对秒）。
⇒ **凡是"秒"的门，换天体前先除以周期。**

**D. 生产改动：DevMode 影子对照**
`SpaceGameComp.ShadowCompareClosedFormHohmann`：走闭式时**再跑一次原搜索**，打一行
`[引导·影子对照] Gxx Δv 闭式 … / 搜索 …（相对差 …）｜点火 UT 差 …s（…周期）`。
- 只 `Prefs.DevMode`、只在该组计划确实是「闭式」时（该组下次重规划在 120 s 后）；
- 调用点挂在 `[阶梯·耗时]` 计时块**之后** ⇒ **不污染**规划成本读数；
- 结果只进日志、不参与决策；搜索侧无解 / 抛异常也只打一行。
这是 §11.36-N「若要加保险」的落地：**每一份真实计划都自证一次**，比再跑语料更强。

**E. 变异与工具**
- 新增 **M33**：`AnalyticGateApplies` 的 `<` 放宽成 `<=` ⇒ 边界判据必红。已单条自证：`PASS: 变异被 1 条测试抓到` + 还原逐字节同。
- `MutationCheck.ps1` 新增可选字段 **`project`**（缺省仍是 `Source/PioneerFramework.Tests`）：纯台架住在 net48 的 `MechJebLibTest`，不指定会跑错工程，现象是"没有测试匹配筛选器"（首跑就踩了，会被误读成"变异没被抓住"）。
- ⚠ 第二次验证：`edit` 会剥 `.ps1` 的 UTF-8 BOM ⇒ 改完必须补回（本批已补并核过）。

**F. 闸门与交付**
- `test-all` **11/11**：**813 纯数学 / 779 游戏 / 6271 移植面**（本批 +8 = 语料 8 条）/ Debug 唯一警告 **207**（Release 原始计数 208；把本批改动临时撤掉重建仍是 208 ⇒ **本批 0 新增警告**）。
- 确定性双构建 **`C4A904E5F932F66D…`**（2,243,584 B）= 仓库 = 游戏目录，**已部署**（23:0x，部署前确认游戏未运行）。
- 全量变异仍是 **32/32**（收口时跑）；本批新增 M33 只做了单条自证 —— 下一位若要提交，跑一次全量 33。

**G. 待游戏内（一次运行请求，按红线"不把用户当测试台"）**
DevMode 下跑一次「交会·批量 20 组」或任意异半径交会，日志应出现 `[引导·影子对照]` 行。
预期：Δv 相对差 ≤0.01%、点火 UT 差 ≤0.11% 周期。若出现 >0.1% 的 Δv 分歧，说明闭式与搜索在该几何上分家 ⇒ 先看下面的回退路径，再决定是否把该几何加进"边界带"。

**H. 残余（如实）**
- §11.36-N 风险③（计划与旧版不再逐位相同）：现在**每份计划都有影子读数**，但"游戏内长时间交会是否受影响"仍未观测；
- 风险④（0.1% 时间偏移下的引导闭环）仍未测 —— 需要长时间交会，不是台架能覆盖的；
- 小行星档只是尺度不变性的旁证（游戏里没有这种天体），真实的第二档是月球。

**回退路径（各自独立）**
- 影子对照：删 `SpaceGameComp` 里 `ShadowCompareClosedFormHohmann(...)` 那两行调用（方法留着不调用也无害）⇒ 回到无探针；
- 谓词化：把 `AnalyticGateApplies(...)` 换回两行内联比较 ⇒ 与 `2705A740…` 行为逐字同；
- 语料 / M33：新增文件与清单条目可单独删除，生产侧零影响；
- 交付件回退：`2705A740…`（本批之前）在 git 历史与 `_backups/20261021-1354-…` 里。

---

### 11.38 2026-10-21 23:4x：用户令「不允许增加性能消耗」→ 影子对照改默认关

**原话**：「我不允许增加性能消耗了。」（看完 §11.37-G 那份游戏内影子读数之后）

**据此作废的两条路**（都为修 143 s 而加算力，一律不接）：
1. 把闭式霍曼的偏心门从 0.005 收到 1e-3 ⇒ 那档回退搜索，**+1.7–2.7 ms/次**；
2. 让闭式用真实轨道解窗口（解析种子 + 牛顿）⇒ 每次规划 **+~8 次传播**。

**143 s 的处置 = 接受并登记**（零成本）：它是 `e→0.005` 档解析模型的固有代价（`δt = δφ/|Δn|`，δφ≈2e）；
跳过门的 0.5 圈余量保证的是**决策安全**，不是点火时刻精确；引导（120 s 重规划 + 终端律）能吸收 ——
游戏内 G18 从 11.28e6 m 收敛到 5.70e6 m，末段全队 18–35 km / 8–19 m/s 正常收尾。

**影子对照改默认关**（本批唯一自造运行时成本，实测 4 分钟触发 5 次 × ≈2 ms）：
- 新开关 `SpaceGameComp.DebugShadowCompareClosedForm`（**默认 false**），Debug 菜单
  「PFL 测试 → 80 调试日志 → 闭式霍曼·影子对照」切换；
- 调用点条件把开关放在**最前** ⇒ 关着时每次规划只多读一个 `static bool`，零成本；
- 方法体、日志格式、位置（计时块之后）都不变。

**零成本备选（只登记，未排期）**：方程中心改正 `ν − M ≈ 2e·sin M`（+`1.25e²·sin 2M` 可选），
把解析相位从平近点角换成真近点角 —— 每次规划多 3–4 次 `sin/cos`、**不加任何传播**，
预期能吃掉 143 s 的大头。要做先上台架语料，别直接接线。

**小闸门（本版）**：游戏集成 **779/779** 全过 · 确定性双构建 **`E3598DA7…`**（2,244,096 B）同字节 ·
交付件校验通过 · 208 警告（与上版同，无新增）· **已部署**（仓库 = 游戏目录同哈希，部署前确认游戏未运行）。
口径：全量 11/11 仍是上一版 `C4A904E5…`；本版只改了 `SpaceGameComp` 与调试菜单，纯数学/移植面未变 ⇒ 按小闸门协议跑受影响模块。

**记忆**：`AgentMemory/no-perf-cost-increase.md`（红线）+ `MEMORY.md` 施工纪律一行。

**全量变异（2026-10-21 23:4x–00:1x 跑完）**：**33/33 全过** —— 每条都"变异必红、还原逐字节同"
（M1–M33，含本批新增 M33）。至此本批的判据自证补齐，不再挂"只做过单条自证"。

---

### 11.39 2026-10-21 深夜：维修 R1/R2 落地（机制缺口第一阶段第一刀）

**先纠正一条会误导人的旧结论**：`AgentMemory/pfl-mechanism-gaps-audit.md`（2026-09-14）说"传感器/威胁/干扰全为零"
**已过期** —— 威胁遭遇（`Encounters.xml` 的 `<IncidentDef>PF_SpaceFleetEncounter` + 3 种舰船模板）、敌舰 AI
（`SpaceAI/` 20 个文件）、电子战全部已落地。真正仍为零的只剩**四条**：乘员/生命维持 · 维修打捞 · 研究 · 经济。
方案 = `DesignNotes/机制缺口-第一阶段开工方案-20261021.md`（推荐：维修/打捞 → 乘员 · 研究 · 经济）。

**用户令（同日）**：「日志的事情我们放下不管了，反正到时候发布都是要搞一个不带日志的版本的。」
⇒ 108 ms 停顿那条挂账**封存**；发布件 = 无日志构建；诊断 Log 今后必须**可整体切除**、不得驱动状态
（记忆 `release-build-no-log.md`）。

**本刀范围（R1/R2，加法式，不接任何 tick）**
- `SpacePart.MaxHp = 100f` 常量（`hp` 初值同源，不占存档字节）；
- `SpacePart.Repair(float amount)`：`isDestroyed` ⇒ **拒绝**（真摧毁是终态，维修 ≠ 复活）、
  `amount<=0`/满血 ⇒ 早退、否则夹在 `MaxHp` 内回涨 + 组件 `OnRepaired(实际量)` + `InvalidateStats`，返回实际回涨量；
- `PartComponentData.OnRepaired(float)` 虚回调（与 `OnDamaged/OnDestroyed` 对称）；
- 判据 `Source/PioneerFramework.Tests/PartRepairTests.cs` 4 条：回涨+通知 / **摧毁件拒绝** / 满血夹紧且不通知 / 走 InvalidateStats；
- 变异 **M34**（撤掉 `isDestroyed` 早退 ⇒ 拒绝判据必红），已单条自证 PASS。

**成本**：只在被调用时发生（事件/玩家指令），**每步 0**；符合"不允许增加性能消耗"。

**闸门**：Release **208 警告 / 0 错误**（与上版同）· 游戏集成 **783/783**（+4）· 确定性 **`842D7A9B…`**（2,244,096 B）·
交付件校验通过 · **已部署**（仓库 = 游戏目录同哈希）。

**下一步（待裁）**：R3 打捞（把已摧毁件变可回收物，摧毁那一刻结算，不每步扫）· 玩家入口（调试按钮先行）·
或先做乘员/生命维持那条大线。


---

## English Translation

# Handoff-20261021 — Multi-Part Collision Performance Review · 10 km/s Fix · Pair Completeness Gap

> Previous document = `Handoff-20261017-MultiPart-Collision-AngularMomentum-Done.md` (§1–§64 cover the 10-17/10-18 rotation/multi-part/collision foundation track).
> This document covers the **collision performance review, 10 km/s missed-collision fix, next-round optimization directions, and correctness verification** from the evening of 2026-10-18 to 10-21.
> Filename date = last edit; this is a live document—please rename according to convention on future edits.
> **Renamed 2026-10-21** (formerly `交接-20261019-多part碰撞性能与配对完备性.md`): appended §11.34 (OBB narrow-phase tail latency fix + merged build smoke test).

**Status in one line**: `test-all` **11/11** all green · Mutation **32/32** (nine CombatManager checks re-run this batch) · Deliverable `1.7/Assemblies/PioneerFrameworkLite.dll` = **`61B7179EF7E07FC8…`** (2,238,976 B; repo + game dir matching hash, **deployed**) · Tests **813 pure math / 779 game / 6253 port surface** (207 warnings) · **✅ Merged build (`A2504E45…`) in-game smoke test passed (multi-part 12/12, complex collision 32/32, 256-part bar, 10 km/s)** · **✅ 2026-10-21 collision narrow-phase tail latency closed** (`0D6FA963…`) · **✅ Rendezvous guidance 9–21 ms attribution = tier0 tiered compilation, load-time warmup landed (`61B7179E…`)**: ① OBB branch AABB pre-rejection (holds on bench, unused in 256-part bar scene without rotated parts); ② real culprit = `part box rebuild` sorting 3 axes every step (18 KB/step garbage) ⇒ lazy axis ordering, in-game `deepest pair` max **1.5–2.1 ms → 0.10–0.16 ms**, `ship pairs` avg 83–90 → 66–71 µs · Branch `master`, HEAD `3bb4aee` (this batch uncommitted).

> **2026-10-19 follow-up round**: Pair completeness gap in §3.1 fixed (swept coverage registration + stationary shrink + teleport guard), 4 new bench tests and in-game "Adjacent-Cell Head-On Crossing" button added; **in-game re-verified: adjacent-cell crossing `vRel=10000` hits and explodes, old 10 km/s still explodes, 256-part bar readings match old build, multi-part 12/12 + complex collision 32/32 PASS**.
> **Follow-up batch 2 (spike optimization, §4.5)**: Debug/patrol call-site gating + load-time warmup (gravity source table first build 2.6 ms, JIT of two untimed apply methods); AABB translation reuse rejected due to 1 ulp non-bitwise equivalence. **Awaiting next warm log to confirm collision-frame reduction**; next step = PerfProbe sub-stage timing (see §5).

---

## §0 Snapshot

| Item | Value |
|---|---|
| Track start | User 2026-10-19: "Is collision optimization broken again?" → performance review; then "Can 10 km/s actually hit?" → missed-collision fix; finally "Back up first, write handoff, start next conversation" |
| Current deliverable | `9FB59A258ED9959DC24CB27580BE42848F2FA2C78C40811DAE4015831AE5BFB2` (1.7 repo + game dir matching hash, deployed) |
| Gates | 11/11: Debug build · 496 pure math · 576 game · 6251 MJ · Def validation · frame audit · 1.6 frozen line · deterministic Release dual-build identical bytes · deliverable sync |
| Mutation | 30/30 (mutation must fail, restore byte-identical; added M27 swept coverage union, M28 part axis order EntityPosition, M29 256×256 guardrail, M30 CCD in-place translation) |
| Backup | Old backup `_backups/20261019-1236-多part碰撞性能与10km高速-源码快照/` (snapshot prior to pair fix); this round's changes not yet re-backed up |
| In-game this round (old build) | 256-part bar collision: `initial contacts=8 final contacts=0 position iters=2`; 300 steps post-collision **avg 25.0 µs / max 55.9 µs / >2000 µs spikes 0**; 10 km/s hit & explosion (radius 13,848 m / 2.5e10 J); 80 m/s hit & explosion (radius 8,234 m / 1.6e6 J) |
| In-game this round (follow-up 12:59) | **Adjacent-cell crossing**: `prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) vRel=10000 ⇒ explosion` (radius 13,848 m / 2.5e10 J / damaged Part=2); old 10 km/s still explodes. **256-part bar**: `1/1/8→0`, position iters 2, vRel 6.0/4.4/4.4 (matches old build); 300 steps post-collision **avg 20.9–23.6 µs / max 37–51 µs / spikes 0** (window containing collision: 31.5 µs / max 1526 µs / spikes 0). Multi-part 12/12 · 38 invariants 0 violations · 51 value criteria 0 out-of-bounds; complex collision 32/32. Only ERROR = vanilla `cof.moretorture` duplicate packageId |
| Known correctness gap | **Fixed and in-game re-verified PASS**: `EnumerateShipPairs` changed to swept coverage registration over `prev current cells ∪ this step current cells`; 4 bench tests green. See §3.1 |
| Uncommitted | All working-tree changes (including this handoff) are uncommitted/unpushed; user explicitly asked not to ask about commit/push |

### 0.1 First Steps (Next Conversation)

1. Read this document + `live-handoff-pointer` in memory (already points to this file).
2. Verify identity: check whether `1.7/Assemblies/PioneerFrameworkLite.dll` SHA256 is `92FB9460…` and game dir matches (deployed).
3. Run `tools/test-all.ps1` once (must use repo-local SDK, see §7.1).
4. ✅ **In-game re-verification passed (2026-10-19 12:59)**: new button "Adjacent-Cell Crossing" explodes; old 10 km/s / 256-part bar / 32 complex collisions show no regression.
5. Next step = §5 item 2 (PerfProbe collision sub-stage timing → optimize based on readings).

---

## §1 Completed Checklist This Round

### 1.1 Collision Broadphase Performance Review (2026-10-19 Morning)

User asked "Is collision optimization broken again?" Measure first, modify second:

- Old reading: log showed `碰撞=1106µs` (whole-stage value for Debug + PerfProbe step; includes part AABB collection/group-level checks, not pure collision).
- Bench (Release, `CollisionContactBench`, 256×256 long stack):

| Item | Before | After |
|---|---|---|
| `CollectPartContacts` (called every position projection round) | 445 µs | **78–87 µs** |
| Deepest part pair (production path) | 420–429 µs (SAP event sort) | **70–71 µs** (sorted two-pointer) |
| `CollisionSolver` 8 contacts × 6 iterations | 8.2–9.4 µs | Unchanged |

Changes (all in `CombatManager`, semantics unchanged):

1. **Clip-box pre-filter cache**: `contactFilterA/B` fields; `CollectPartContacts(..., filterA, filterB)` first narrows parts using the group-intersection clip box, then runs narrow phase; per-pair `OverlapsClip` drops from n² to n.
2. **Sorted two-pointer contact collection**: `TryCollectContactsBySortedSweep`. When part lists are already ordered along the sweep axis (long stack collects along Y), two-pointer enumerates interval-overlapping pairs in O(n+k); falls back to SAP only if unsorted. SAP retained (`CollectContactsBySweepAndPrune`).
3. **Sorted two-pointer deepest pair**: `DeepestBySortedSweep`. Same pattern: try sorted two-pointer first; fall back to original SAP if not monotonic. Results still go through `ConsiderPartPair` with tie-breaking by `(A.Order,B.Order)` ⇒ bitwise identical to nested/SAP.
4. Extracted `TryPartContact` / `AddContact`, shared by nested, SAP, and sorted paths.

Cross-check: `CollisionBroadphaseEquivalenceTests` **8/8 passed**: sorted hit, unsorted fallback, random monotonic (ascending/descending), deepest pair/contact set identical to `forceNested` baseline (depth, contact point, normal bitwise identical).

### 1.2 10 km/s Missed-Collision Fix (2026-10-19 Noon)

**Symptom**: 10 km/s demo log `[碰撞枚举] t=484 距离=19200m`, then 319200/619200/… kept growing with no `[ShipCollision]`/`[爆炸]` — complete missed collision.

**Root causes (two)**:

1. The first time a new group was seen by `SyncAllShipsToGrid` was at the end of the physics step ⇒ `shipPrevPositions` was empty, so the first step's swept segment degenerated to the current point; 2 s × 10 km/s = 20 km, stepping straight over the 800 m gap.
2. Group-level sphere quick reject checked only **end-of-step distance** (19.2 km ≫ sum of radii ~14 m) ⇒ skipped the entire pair with `continue` before swept testing. Missiles had an exemption; normal ships did not.

**Fix**:

- `SpaceGameComp.RegisterGroup` calls `CombatManager.NoteGroupSpawned(group)` after confirming combat grid registration: records the **spawn position** into `shipLastPositions` (does not overwrite existing records), so the first step's `prev` is the spawn point.
- Sphere quick reject changed to `SegmentHitsSphere(relStart, relEnd, rr²)`: checks closest distance from the relative path segment to the origin, instead of end-of-step point. Missile exemption kept.
- `OnGroupDestroyed` also clears `shipPrevPositions` / `groupCollisionCache` (previously cleared only `shipLastPositions`).
- 4 pure-function bench tests: passing through origin hits, grazing inside radius hits, outside radius misses, stationary outside misses.

**In-game re-verification (deliverable `3088C056…`)**:

- 10 km/s: `[TOI诊断] prevRel=(800,0,0) curRel=(-19200,0,0) stopRel=(8.1,0,0) n=(1,0,0) vRel=10000 ⇒ 爆炸`; `[爆炸] 半径=13848m 能量=2.5e10J 损伤Part=2`.
- 80 m/s: `[爆炸] 半径=8234m 能量=1.6e6J`.
- 10 km/s collision frame full step 12.8 ms, of which `碰撞=1214µs` (includes explosion/damage/AoE); remainder is Debug probe prefetch table build 2903 µs + residual 9231 µs ⇒ one-shot event, not sustained spike.
- 300-step summary after 80 m/s: avg 17.9 µs, max 37.9 µs, >2000 µs spikes 0 steps.

### 1.3 256-Part Bar Live Performance

`[ShipCollision] G7 vs G8` three contacts:

- 1st: `初始接触=1 末接触=1 位置迭代=1 接近速度=6.0`
- 2nd: `初始接触=1 末接触=1 位置迭代=1 接近速度=4.4`
- 3rd: `初始接触=8 末接触=0 位置迭代=2 接近速度=4.4`

Rolling 300-step summary afterward: **avg 25.0 µs/step, max 55.9 µs, spikes 0 steps**. Conclusion: current broadphase/narrowphase is no longer a hotspot in the 256-part scenario.

### 1.4 Other Multi-Part Scenario Readings (Same Log)

- Shape collision G5/G6: `初始接触=3 末接触=2 位置迭代=2 接近速度=4.0 e=0.20` — analytic Sphere/Box/Cylinder contacts active.
- Multi-point collision G3/G4: after zero velocity there is still a ~1 s "push a little each step" separation tail (overlap 40→19 m, vRel=0), which eventually finishes; not a perf spike, but UX could be tightened.
- No PFL exceptions; only ERROR is vanilla mod list duplicate packageId (`cof.moretorture`), unrelated to this track.

---

## §2 Current Collision System (Code Level)

### 2.1 Main Entry and Order

`SpaceGameComp.GameComponentTick` → `CombatManager.OnPhysicsStepCompleted`:

```
UpdateProjectiles()
UpdateWeapons(currentTick)
SyncAllShipsToGrid()          // update fine grid / previous positions
CheckShipCollisions()         // ship-ship (CombatGrid.EnumerateShipPairs)
ManageProjectileTimeScale()   // projectile in flight / missile terminal → Combat tier
```

`SpaceGameComp.UpdateAllMovements` physics step size:

- `dtSeconds = UPDATE_INTERVAL_TICKS(2) × TimeScaleManager.PhysicsSpeedMultiplier`
- Normal = 2 s/step; Combat = 1/60 × 2 = 0.0333 s/step; Fast = 8 × 2 = 16 s/step (2 s per substep when `SubSteps=8`).
- Physics step runs on a fixed cadence of every 2 real ticks ⇒ **30 steps/sec**, independent of time scale; slowing time changes only dt, not step frequency.

### 2.2 CombatGrid (Cell System)

File: `Source/PioneerFramework/SpatialIndexing/CombatGrid.cs`

- `FINE_CELL_SIZE = 20000.0` (20 km).
- Per frame: `Dictionary<int frameId, SystemGrid>`; `SystemGrid.cells: Dictionary<(cx,cy,cz), FineCell>`.
- **Multi-cell group registration**: `CoverBoxOf(min,max)` uses `floor(min/cell)` and `floor(max/cell)` for a closed cell box; `AddShip` adds the Group to every `FineCell` covered by the box; `shipCoveredCells[ship]` stores the 6-int `CoverBox`.
- **Swept coverage (2026-10-19 follow-up)**: `shipCurrentCells` stores the previous step's current covered cells; `UpdateShipPosition` registers `Union(prev current box, this step current box)` without accumulating old swept cells; `SettleSweptBox` shrinks back to current cells when stationary; boxes with volume >4096 are treated as teleports and register only current cells.
- `EnumerateShipPairs`: iterates `shipCoveredCells` (once per ship) and ships in its **swept covered cells**; `pairScratch` deduplicates by GroupId pair. Complexity O(Σ ship covered cells × ships per cell), not an `GetAllGroups()` all-pairs loop.
- Projectiles/rays: `WalkSegmentCells` dynamic DDA, marching cells along the segment with `maxSteps = sum of axis cell deltas + 2`, not a fixed 3 steps.

**Current multi-cell facts**:

- A normal 40 m ship usually occupies 1 cell; a 560 m 256-part bar is also still 1 cell (20 km cells) unless straddling a boundary.
- Huge stations/ring segments or AABBs crossing boundaries occupy multiple cells; `floor(max)` includes boundary cells, so a 40 m ship on a boundary can register 2 cells.
- Cell boxes are rectangular over-approximations: long/L-shaped/angled Groups include empty cells; downstream sphere/sweep/SAT prune false candidates.

### 2.3 Ship-Ship Detection Chain

`CombatManager.CheckShipCollisions()` (`CombatManager.cs:864`):

```
foreach (a,b) in combatGrid.EnumerateShipPairs()
  if (!active/collidable/same) continue
  ca = GetOrBuildCollisionCache(a); cb = ...
  prevPa = ca.hasPrev ? ca.prevPos : pa
  prevPb = cb.hasPrev ? cb.prevPos : pb
  relStart = prevPb - prevPa; relEnd = pb - pa
  if (!SegmentHitsSphere(relStart, relEnd, (ra+rb)²)) { missile exemption; continue }
  bMin/bMax = B current box expanded along -relDelta (relative swept box)
  if (!AabbOverlap(aBox, sweptB)) continue
  missile branch / boarding branch
  if (current boxes do not overlap) ResolveTunneled(...)
  else TryFindDeepestPartPair(...) → CollectPartContacts → ResolveContacts / ResolveImpact
```

Key constants (`CombatManager.cs:48–60`):

- `CollisionExplosionSpeedThreshold = 50 m/s`: ≥50 triggers real explosion, <50 triggers impact equivalent.
- `CollisionRestitution = 0.2`; `CollisionRestitutionMinSpeed = 1.0` (perfectly inelastic below 1).
- `CollisionFriction = 0.25` (production multi-contact; not enabled on old single-contact path).
- `CcdPartRefineMaxStepMeters = 2000`: relative displacement >2 km per step skips part-level sampling and uses group-level stop/response directly.
- Explosion: `R = 8000 + 2·E^(1/3)`, `D0 = 0.005·√E`, `Δv = 500·√E·falloff/mass`; impact explosions only deal damage and no longer apply radial blast (§10 ruling).

### 2.4 Narrowphase / Manifold / Solver

- `TryFindDeepestPartPair`: group AABB intersection clip → nested (small list) / sorted two-pointer (large monotonic list) / SAP (unsorted large list) / BVH only for `forceBvh` bench.
- `CollectPartContacts`: up to 8 contact points, keeping deepest; analytic shapes (Sphere–Sphere, Sphere–Capsule, Capsule–Capsule, Sphere–Box, Cylinder–Box 5-sample capsule approximation) → OBB SAT → AABB; `TryPartContact` + `AddContact`.
- `CollisionSolver.Resolve` (`Base/Core/CollisionSolver.cs`): sequential impulse with `ω×r` contact velocity, normal restitution, Coulomb friction, `stackalloc` arrays, zero heap allocation.
- `ResolveContacts` (`CombatManager.cs:2950`): runs `CollisionSolver.Resolve(... iterations:6)` first, then up to 8 rounds of position projection; each round re-runs `CollectPartAabbs` + `CollectPartContacts` + `SeparatePositions`; if contacts remain, `SeparateByGroupAabbAllAxes` clears the residual.
- Position separation `SeparatePositions` (approx `:2780`): modifies only `CurrentOrbit.positionSystem` (inverse mass weighted) and refreshes `shipPrevPositions/shipLastPositions`; **does not modify entity local positions/orientations**.
- `ResolveTunneled` (`:1272`): group swept TOI → `RefineTunneledStopToParts` (adaptive 8..64 samples within <2 km + 8 bisections) → `ApplyTunneledStop` → explosion/impact based on vRel.
- `ApplyTunneledStop` (`:1387`): exits circular orbit first (`ExitCircularOrbit`), writes position, refreshes prev/last.

### 2.5 Projectile Hit Detection

`CheckProjectileCollision` (`:566`) → `CombatGrid.GetShipsNearProjectile` DDA → `CheckSegmentGroupHit` (`:649`):

- Transforms into target reference frame (target previous position rewound by dt), relative segment;
- Entity AABB slab (`CombatGrid.RaySlabIntersection`);
- Part-level `TryPickHitPart` uses `PartGeometry.RayObb` to pick nearest `tEntry`;
- On hit, resolves warhead/damage/interception.

Projectile continuous segment detection is exact (independent of segment length) and unaffected by 10 km/s; the issue was only ship-ship pairing.

### 2.6 Current Time-Scale Slowdown

- `ManageProjectileTimeScale` (`:321`): any projectile in flight, or `AutonomousVehicleManager.HasActiveAttack` (missile in terminal takeover) → requests Combat tier.
- `HasActiveAttack` condition: `mission == Attack && attackStartSurface > 0 && !fuelOutReported`; `attackStartSurface` is written when missile surface distance ≤ `homingEngageDistance` at terminal takeover.
- Rendezvous track: `TryForceTerminalPrecision` drops tier automatically when distance < `TerminalPrecisionDist = 2000 m`.
- **No ship-ship "imminent collision" prediction/slowdown**; missile terminal is a spatial gate, not TTC. Closest-approach / geometry loss is used only for missile abort/re-acquire.

---

## §3 Correctness Status and Known Gaps

### 3.1 Cross-Cell High-Speed Pair Missed Pairing (**Fixed · 2026-10-19 Follow-Up**)

**Gap before fix**: `EnumerateShipPairs` covered only **current AABB shared cells**. When two ships' current AABBs sit in adjacent 20 km cells and swap/collide over a 20 km relative step, their current covered cells don't overlap ⇒ `CheckShipCollisions` never receives the pair, so `SegmentHitsSphere`/swept AABB/TOI never run. The old 10 km/s demo passed only because A's AABB happened to straddle a cell boundary at x≈1e9 by geometric coincidence.

**Fix (`CombatGrid`, broadphase registration only, collision response untouched)**:

- Each ship stores `shipCurrentCells` (AABB covered cells at previous step's current position) and `shipCoveredCells` (this step's registered cells).
- `UpdateShipPosition`: new registered box = `Union(prev current box, this step current box)`; unions only with previous **current** box (not previous swept box) ⇒ old path cells naturally drop next step without accumulating.
- `EnumerateShipPairs` iterates registered boxes (semantics upgraded from "current coverage" to "swept coverage"). Completeness proof: the swept volume of a translating AABB is contained in the axis-aligned convex hull of its two endpoint AABBs ⇒ any cell containing a path intersection must be in both ships' registered boxes.
- Stationary shrink: `SettleSweptBox` shrinks swept cells back to current cells when "position unchanged this step"; syncer calls it once per step for unmoved ships, with O(1) early exit when nothing is pending. Without shrinking, a stopped ship would keep its last cross-cell box forever.
- **Teleport guard**: single-ship registered box volume > `MAX_SWEPT_CELLS = 4096` is treated as a jump (map transfer/debug teleport/load placement) and registers only current cells. Otherwise a 1e9 m teleport would register ~50k cells and flood false candidates (`CellCountLong` uses `long` to avoid int overflow).

**Bench tests** (`CollisionPairEnumerationTests`, 4 tests, red-then-green):

1. `AdjacentCell_SweptCrossing_IsPaired`: A 12k→22k, B 32k→12k (cells 0/1 swap, 20 km relative step = 10 km/s × 2 s) ⇒ must yield 1 pair.
2. `SettledStationaryShip_DropsDepartureCells`: after crossing and stopping, ships in the departed cell are no longer paired.
3. `SweptRegistration_DoesNotAccumulateOldCells`: repeated cross-cell moves do not accumulate old swept cells.
4. `Teleport_DoesNotRegisterIntermediateCells`: a 100,000 km single-step teleport does not register intermediate cells.

**Mutation**: M27 reverts `Union(oldCurrentBox, newCurrentBox)` back to `newCurrentBox` ⇒ tests 1/2/3 must fail (included in 27/27).

**In-game re-verification (2026-10-19 12:59, deliverable `92FB9460…`)**:

- Adjacent-cell crossing: A spawned at 12:59:18.793 at `pos=(1000015,-100000,0)km`, B at 12:59:18.794 at `pos=(1000025,-100000,0)km`; 12:59:18.821 `[TOI诊断] G1→G2 prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) n=(1,0,0) vRel=10000 ⇒ 爆炸`; 12:59:18.826 `[爆炸] 半径=13848m 能量=2.5e10J vRel=10000 损伤Part=2`. **Before the fix this pair would never enter candidates; this log is live proof of the completeness fix.**
- Old extreme high-speed (G3/G4): 13:00:28.993 still explodes (`prevRel=(800,0,0) curRel=(-19200,0,0) vRel=10000`).
- 256-part bar (G5/G6): three contacts `1/1/8→0`, position iters 2, `接近速度=6.0/4.4/4.4`, mass 25600/25600, e=0.20 — matches pre-fix readings item for item.
- Performance: 300-step window post-collision avg **20.9–23.6 µs/step**, max **37–51 µs**, `>2000µs` spikes **0** (window with collision: 31.5 µs / max 1526 µs / spikes 0); old build was avg 25.0 / max 55.9 / spikes 0 ⇒ **no regression**.
- 300-step window after 10 km/s explosion averaged 109.2 µs, containing 3 spike steps totaling 26,672 µs (explosion/AoE/damage + Debug prefetch probe); steady-state excluding spikes ≈20.3 µs/step, one-shot events, not sustained perf issue.
  - **Spike breakdown (3 `[步耗时·尖峰]` lines)**: ① **13,451 µs** = **first physics step** after probe/process start (t=2, step 1; residual=13,451, all sub-stages 0 ⇒ cold-start JIT/static init, not collision); ② **11,184 µs** = adjacent-cell crossing **collision frame** (collision sub-stage only **1,118 µs**; prefetch table build 2,604 µs + block ①c probe/acceptance 2,779 µs + group physics 7,068 µs + main-loop apply 3,969 µs ⇒ one-shot cold path of new group entering physics / first gravity-source table build); ③ **2,036 µs** = step 97 after explosion (stage timers all ≈0, residual 2,034, CPU-bound, no log activity ⇒ first-hit code path or alloc/GC, TBD; note GC column is delta since previous spike, not single step).
  - True collision/explosion cost = **1,118 µs**, same order as old build's 1,214 µs; 26,672 µs is the sum of 3 one-shot events, not a single frame and not collision algorithm regression.
- Multi-part one-click acceptance: 12/12 PASS, 38 invariants 0 violations, 51 value criteria 0 out-of-bounds; complex collision 32/32 PASS, 4/4 groups recorded impacts (S1–S4 count=1 each). Only ERROR = vanilla `cof.moretorture` duplicate packageId, unrelated.

**Old full-edition 27-neighbor cells**: the 3×3×3 neighbor scheme in `FullEditionArchive/Space-Combat-System-Design-Approach.md` was for **projectile lookup** (10 km cells, 800 m/s shells, 800 m/tick), not ship-ship pairing; Lite projectiles already switched to dynamic DDA. Fixed 27 cells are insufficient for 20 km cells, 10 km/s, or Fast 16 s steps and cannot be copied directly—this fix does not depend on a fixed neighbor radius.

### 3.2 Other Known Boundaries

- `CcdPartRefineMaxStepMeters = 2000`: >2 km single-step displacement uses group-level stop/response only; part-level precision at 10 km/s is outside current scope.
- `RefineTunneledStopToParts`: samples = ceil(step/(2·minHalf)), clamped to 8..64; >64 falls back to group level; part-count product >4096 falls back directly.
- Cylinder is not a standalone shape enum: approximated as capsule; Cylinder–Box uses 5-point sampling (approximate).
- `ResolveContacts` position projection runs up to 8 rounds, re-collecting part AABBs each round; this is a performance candidate, not a correctness bug.
- No general "N-step lookahead collision" prediction; no ship-ship proximity auto-slowdown.
- Multi-point collision G3/G4 ~1 s separation tail after zero speed (pushes slightly each step); not a spike, UX could be tightened.

---

## §4 Next-Round Optimization Directions (§4.2 Implemented; Rest Pending)

### 4.1 Correctness Benches First (No Production Changes)

Suggested order for read-only benches/probes:

1. **Adjacent-cell 10 km/s pairing bench**: two ships in adjacent 20 km cells, 10 km/s relative velocity, crossing in one step; current implementation should fail. Add to `CollisionBroadphaseEquivalenceTests` or new `CollisionPairEnumerationTests` (needs CombatGrid/game scaffold; if hard to construct, start with an in-game debug button placing two ships in adjacent cells).
2. **AABB translation cross-check**: collect part boxes for the same multi-part group at `P` and `P+δ`, compare byte-for-byte `box(P+δ) == box(P)+δ`; cover rotated parts, multi-entity groups, damaged wrecks.
3. **CCD sample cross-check**: at sample t, compare fresh `CollectPartAabbs(b, bp)` vs cached `curB` boxes translated by `bp-curB` for `PartsOverlap`; must be bitwise identical.
4. **Dense-cell pairing oracle**: 64/128/256 independent single-part ships in one cell; record `PairCandidates`, p99/max step time; baseline for future per-cell SAP.

Existing oracles: `CollisionBroadphaseEquivalenceTests` (8), `CollisionManifoldTests` (11), `CollisionSolverTests` (4), `CollisionPartMathTests`, `CollisionSweptTests`, `CollisionToiTests`, 32/32 complex collision one-click acceptance.

### 4.2 Pair Completeness Fix (Phase 1, **Implemented in 2026-10-19 Follow-Up**)

> Actual implementation = this section's design + two necessary patches: **stationary shrink `SettleSweptBox`** (otherwise stopped ships keep their last cross-cell box forever) and **teleport volume cap `MAX_SWEPT_CELLS=4096`** (otherwise jumps register tens of thousands of cells). Details and benches in §3.1; original design retained below for record.

**Swept coverage registration**, instead of fixed 27-neighbor cells:

- `CombatGrid` stores `currentBox` and `sweptBox` per ship.
- `UpdateShipPosition`:
  - new `currentBox` = covered cells of current group AABB;
  - new `sweptBox = union(old currentBox, new currentBox)`;
  - register diff: old `sweptBox` → new `sweptBox`; update `currentBox` to new box.
- Next step recomputes swept from new current, so old path cells naturally drop without accumulating.
- `EnumerateShipPairs` iterates `sweptBox`; multi-cell ships and dedup logic unchanged.
- Projectiles still use DDA; old path cells yield extra "already left" false candidates, which `CheckSegmentGroupHit` rejects precisely with current entity AABB (no false hits).
- Cost: ~1–2 extra cells at 10 km/s, 20 km step; ~8 extra cells at Fast 16 s step; dense scenarios see more candidates and must be measured.
- Benefit: no fixed neighbor radius needed; overlapping swept AABBs ⇒ guaranteed shared cell ⇒ enters existing sphere/swept/TOI chain; response/solver completely untouched.

**Do NOT** prune candidates inside a cell by current AABB—that drops swept cross-step pairs (including the just-fixed 10 km/s). In-cell pruning must use swept AABB.

### 4.3 Performance Optimizations (Phase 2, Measure First)

Ordered from lowest to highest risk:

1. **Reuse part AABBs across position iterations**: in `ResolveContacts`, collect once before projection, then translate by group position; `SeparatePositions` modifies only group position (statically confirmed not to touch entity orientation/local position). Expected to cut repeated rotations/projections for multi-part, 2+ iteration collisions.
2. **CCD sample reuse**: collect B's part boxes once at `curB`, translate by `bp-curB` at each sample; `RefineTunneledStopToParts` only reads state, provably equivalent.
3. **Dense-cell local SAP**: sort/sweep by swept AABB inside each cell in `EnumerateShipPairs`, replacing ΣC(k,2) all-pairs emission; multi-cell ships still dedup by GroupId. Must use swept AABB.
4. **Span/ref micro-optimizations**: `PartAabb` is a large struct and `List<T>` indexer copies it; switch contact collection/deepest pair to `Span` + `ref readonly`; verify with 8 broadphase equivalence + 11 manifold + 32/32 acceptance oracles.
5. **Not doing yet**: position projection epsilon (leaves residual penetration, semantic change), warm start (alters impulse distribution/physics). Needs separate decision.

### 4.4 Rejected / Deprioritized

- Fixed 3×3×3 neighbor cells: old projectile lookup design, unsuitable for multi-cell / variable-speed ship-ship.
- All-groups `GetAllGroups()` pairwise loop: explicitly forbidden; must query via CombatGrid.
- Exact part-level TOI at 10 km/s: current contract is "just hit"; if needed later, use exact segment–part box/OBB TOI rather than 10k substeps.
- 10 km/s explosion frame 1214 µs: mostly explosion/AoE/damage; do not mix with broadphase optimization.

### 4.5 Spike Optimization (2026-10-19 Follow-Up Measurements)

- **Actual breakdown of 26,672 µs** (3 `[步耗时·尖峰]` lines): 13,451 µs = first physics step (residual dominates, all sub-stages 0 ⇒ JIT/cold start); 11,184 µs = adjacent-cell crossing collision frame (collision sub-stage only 1,118 µs; prefetch table build 2,604 + block ①c 2,779 + group physics 7,068 + main-loop apply 3,969); 2,036 µs = step 97 post-explosion (all stages ≈0, residual 2,034). **The second 10 km/s collision (G3/G4) in the same session had no spike** ⇒ cold path proven, not collision regression.
- **Done (low risk, zero semantic change)**:
  1. **Per-step debug/patrol call-site gating**: call `LogNonRootRendezvousState` only when `group.HasRendezvousGuidance`; call `MoonRendezvousAcceptanceRunner.Tick` only when `IsArmed`; inside each method, also hoist the cheapest gate before component/body lookups. Saves per-ship per-step `GetComponent`/`GetBodyById` and prevents unrelated formations from triggering JIT on these paths.
  2. **Load-time warmup**: in `SpaceGameComp.ExposeData(PostLoadInit)`, call `CelestialBodyManager.PrefetchSystemSources(1, tick)` (pure cache) and `ApplyAnalyticTransfer(0)` / `ApplyHover(0)` (dt=0 returns on line 1, buys JIT only). Moves first gravity-source table build (2.6 ms) and JIT of those two untimed methods out of the first physics step. Failures only `Log.Warning`, never break load.
- **Tried and rejected**: position projection AABB translation reuse (§4.3 item 1). Bitwise bench showed `box(P)+δ` vs fresh collect differed by 1 ulp on `Center`/`Half` (different rounding when deriving `Half=(Max−Min)/2`, `Center=(Min+Max)/2` from `Min/Max`) ⇒ **fails "bitwise identical"**, reverted. To do it properly, use a "relative geometry cache" (cache `entity.Position + relMin/relMax` and rotated local center, rebuild each round with original `groupPos + rel` formula) rather than translating world boxes directly.
- **2nd warm log (2026-10-19 13:20, deliverable `0C0C9936…`)**:
  - Collision frame **11,184 → 9,129 µs**: block ①c probe/acceptance 2,779 → 1,329 (call-site gating worked), main-loop apply 3,969 → 2,430;
  - **Prefetch table build still 2,503 µs** ⇒ warmup in `ExposeData(PostLoadInit)` was wiped by `CelestialBodyManager.ExposeData` setting `initialized=false`; moved warmup to **`FinalizeInit`** (after all components' PostLoadInit);
  - First physics step **13,451 → 12,444 µs** (only ~1 ms drop); added `解析搬运`/`悬浮` stage clocks to attribute untimed sections, and warmed `UpdateAllMovements`'s own JIT with an early return (method body compiled at entry and returns without touching state);
  - No post-explosion 2,036 µs spike this session ⇒ that was a first-hit path; 300-step steady state still ~20.3 µs/step (excluding the 9,129 µs spike).
- **3rd warm log (2026-10-19 13:32, deliverable `52C60A6E…`) — round goal achieved**:
  - First physics step **12,444 → 4,307 µs** (early-return warmup of `UpdateAllMovements` JIT worked; `预取建表=3,015` in the official spike line is the FinalizeInit warmup cumulative count folded into the first spike, not inside this step — stage sum 3,719 µs, actual residual ~0.6 ms);
  - Adjacent-cell collision frame **9,129 → 6,864 µs**; `预取建表` **2,503 → 5.7 µs** (FinalizeInit warmup truly took effect), collision sub-stage 1,123 µs; remaining bulk is first group physics **4,326 µs** (residual ~3.6 ms, triggered only after demo spawns group) and apply 2,532 µs (block ①c 1,402 µs, first no-Map group apply path);
  - **256-part bar (G3/G4) re-run**: `1/1/8→0`, position iters 2, vRel 6.0/4.4/4.4, and no >2 ms spike in that window ⇒ 256 contact frame is now warm <2 ms;
  - Newly visible 2,308 µs spike is not collision: `[交会引导·耗时] 整段 2.1 ms（t=4018）`, one-shot rendezvous guidance replan cost (directly identified by the newly added `引导` stage clock); handled separately from collision track;
  - No warmup failure warnings; only ERROR remains vanilla `cof.moretorture` duplicate packageId.
- **Batch 4 (2026-10-19 13:4x, `9892749B…`) — synthetic group warmup**: `FinalizeInit` creates a temporary group (**not registered in groups/fine grid, non-collidable, far field**) and calls `ComputeGroupPhysics` once (`new GravityScratch()`, dt=0, result discarded) to move first group-physics JIT to load time; goal is removing the ~3.6 ms group physics spike on collision frame. Failures caught by existing try/catch with warning.
- **⚠ Instrument definition correction (2026-10-19)**: `碰撞=` in `[步耗时]` is `ApplySubCollision` = **`CheckPlanetCollision` (planet surface collision)**, **NOT ship-ship collision**; the ship-ship chain lives in `CombatManager.OnPhysicsStepCompleted`, outside the step clock, under `ExtraClockCombat` (no sub-stage readings yet). So 6,864 µs is "the physics step during which collision happened," not ship-ship collision cost itself; `碰撞=1,123µs` is not ship-ship either. To see true ship-ship cost, add sub-clocks/reporting to `CheckShipCollisions` (next candidate).
- **5th warm log (2026-10-19 19:05, deliverable `9892749B…`) — synthetic group warmup worked**:
  - Adjacent-cell crossing physics step **6,864 → 2,791 µs**; group physics **4,326 → 193 µs** (first `ComputeGroupPhysics` JIT moved to load time, `预取建表=4.7µs`); no warmup failure warnings;
  - First physics step 4,549 µs (≈ last round's 4,307, stable; `预取建表=3,063` is still FinalizeInit cumulative count folded into first spike);
  - Main remainder of 2,791 µs = **main-loop apply 2,594 µs**: burn/propellant 1,469 (block ①c `探针/验收=1,466`, first no-Map group apply path) + `CheckPlanetCollision` 1,115 µs; **still not ship-ship collision**;
  - This session ran only adjacent-cell crossing (not 256); explosion still normal (vRel=10000).
- **Batch 6 (2026-10-19 19:1x, `CHAIN`) — real ship-ship chain readings**: `CombatManager.OnPhysicsStepCompleted` added a 300-step window; DevMode logs `[碰撞链成本]`: total avg/max + avg/max (µs) for four segments `射弹/武器/同步/船对`. `船对` = entire `CheckShipCollisions` (pair enum/narrowphase/solve/projection/explosion/damage); this is the first time true ship-ship cost is directly visible (previously `[步耗时]`'s `碰撞` was planet surface collision).
- **7th warm log (2026-10-19 19:11, deliverable `B9228EA6…`) — real ship-ship chain visible for first time**:
  - Empty-field steady state: `[碰撞链成本] 步数=300 总 平均=2.6µs 最慢=16.6µs`; `船对=0.8/4.2µs` ⇒ normal pairing/no-contact chain is sub-microsecond;
  - First physics step: `船对=10.7/2,587.0µs` (2.6 ms even on empty field ⇒ first JIT of `CheckShipCollisions` and callees);
  - **Adjacent-cell crossing step: `船对=26.1/7,328.5µs` (step 186/t=1572)**, with `同步=13.5/1,241.5µs` ⇒ real ship-ship chain is **7.3 ms**; previous `[步耗时]` 2.47 ms included only in-step work; together they ≈ the original 11 ms collision frame;
  - Conclusion: the real bulk of 11 ms is `CheckShipCollisions` (7.3 ms) and first sync (1.24 ms), not in-step apply/planet collision. To distinguish first-hit explosion/TOI JIT from true AoE/damage cost, click **a second time in the same session** (no restart): if 2nd `船对` max drops to ~1 ms or less ⇒ first JIT; if still ms-level ⇒ true cost.
- **8th warm log (2026-10-19 19:14, 3 clicks of adjacent-cell crossing in same session) — first JIT confirmed**:
  - 1st (G1/G2): `船对 最慢=7,710.8µs`, `同步 最慢=1,350.5µs` (step 67/t=134); `[步耗时]` same step 2,984 µs (block ①c 1,593 + planet collision 1,103);
  - 2nd (G3/G4): `船对 最慢=418.5µs`, `同步 最慢=25.7µs` (step 245/t=1090);
  - 3rd (G5/G6): `船对 最慢=517.7µs`, `同步 最慢=21.5µs` (step 238/t=1676);
  - ⇒ **7.3–7.7 ms is first-hit JIT of explosion/TOI/damage path, not per-collision cost**; warm real ship-ship chain = **0.42–0.52 ms**, sync = **21–26 µs**. Total one-shot cost of first collision ≈ 7.7 ms ship pairs + 1.35 ms sync + 1.6 ms apply JIT ≈ 10.6 ms; every collision after is only ~0.5 ms chain cost.
- **9th warm log (2026-10-19 19:24, multi-point collision G7/G8) — 24.5 ms on multi-point/side-contact path**:
  - `[碰撞链成本] 步数=300 总 平均=264.7µs 最慢=24,514.2µs（第251步/t=3502）｜同步=29.1/1,288.9 船对=227.6/24,479.1µs`;
  - G7/G8 is a 3-part×2 side-contact scenario: first step `初始接触=3 末接触=0 位置迭代=2 接近速度=4.0`, followed by **33 steps of `初始接触=1 末接触=0 接近速度=0` side-contact separation tail** (~35 ms wall clock = 1 physics step each, X relative velocity ~-0.45 m/s slowly sliding apart);
  - Same pattern as explosion path: 24.5 ms is likely **first JIT of multi-point/side-contact solver path** (first run this session); the tail itself is a known UX issue (§1.4), and its true per-step cost needs a 2nd click in the same session to separate.
- **10th warm log (2026-10-19 19:27, repeated multi-point collisions in same session) — first JIT confirmed again**:
  - First multi-point (G1/G2): `船对 最慢=14,440.4µs` (first step `初始接触=3 末接触=0 位置迭代=2`); subsequent 300-step window of the same tail: `船对 平均=3.0µs / 最慢=202.0µs`;
  - Later multi-point (G5/G6): `船对 最慢=4,542.7µs`, next window `平均=19.4µs / 最慢=298.8µs`;
  - ⇒ **multi-point 14–24 ms is first-step/first-branch JIT (the 4.5 ms one is likely tier-1 recompilation or first unwarmed branch); warm side-contact tail is ≤~300 µs/step, 300-step avg only 3–19 µs/step**;
  - Together with 0.42–0.52 ms for 10 km/s explosion, **all warm collision chains are sub-millisecond**; multi-ms spikes remain only on "first execution per process of each collision path class."
- **Remaining targets**: only per-path first-hit JIT (optional collision path warmup, needs separate ruling; otherwise accept one-shot cold start), ~1.4 ms first no-Map group apply, guidance 2.1 ms (separate track). **Warm collision performance track can be closed.**

### 4.6 Rendezvous Guidance 2.1 ms (2026-10-19 Evening, In Progress)

- **Source**: `UpdateRendezvousGuidance` → `PrefetchLadderPlans` / inline `RendezvousLadder.MakePlan`; each group replans only after `ladderMinReplanSeconds = 30s`. `[交会引导·耗时] 整段 2.1 ms（t=4018）` is one due replan.
- **Bench measurements** (`LadderPlanCostTests`):
  - Co-orbital 90°: **0.538 ms/call**;
  - 100 km co-orbital intercept rung: **0.371 ms/call** (diagnostics on) ↔ **0.337 ms/call** (diagnostics off) ⇒ independent Shepperd recompute is only **0.034 ms (9%)**;
  - Code comments note large radius difference using Hohmann search: **9–21 ms/call**.
- **Cut 1 (landed)**: `RendezvousLadder.Params.IncludeDiagnostics` (default **false**) — intercept rung's independent Shepperd recompute only writes `status` and does not affect decisions, disabled in production; debug phase sweep (`DebugShipSpawner`) explicitly sets `true`. **9% intercept-rung reduction, not the main cause of 2.1 ms.**
- **New reading**: when `PrefetchLadderPlans` exceeds 2 ms, logs `[阶梯·预取] X ms｜N 份 G{id}/{rung}` to distinguish "one heavy geometry" vs "many groups replanning on the same tick."
- **22:30 in-game log (`B17373BF…`) — real culprit found**:
  - `22:29:21 [交会引导·耗时] 整段 2.2 ms（t=2）` (load first tick, light/JIT);
  - `22:30:08 [阶梯·耗时] G2 MakePlan 9.2 ms（PhasingOrbit）` + `[交会引导·耗时] 整段 15.1 ms（t=498）`;
  - `22:30:29 [阶梯·耗时] G2 MakePlan 6.9 ms（Hohmann）` + `[交会引导·耗时] 整段 7.1 ms（t=3926）`;
  - **No `[阶梯·预取]`** ⇒ these two slow plans ran **inline** (prefetch missed them, fingerprint/view filter), directly blocking the physics step;
  - The bulk is indeed the **Hohmann/PhasingOrbit window search 9–21 ms** already noted in code comments, not the intercept diagnostic recompute (0.034 ms/9%).
- **Cut 2 (landed)**: Hohmann / PhasingOrbit replan throttle **30 s → 120 s** (game side `ladderLastPlanTick += 90`; terminal/intercept rungs stay 30 s). Windows are measured in minutes, so 4× fewer recomputes; single-call 9 ms cost remains—reducing it requires caching window search or async prefetch.
- **Reduction candidates** (by evidence): ① Hohmann/PhasingOrbit ⇒ **120 s throttle landed**; next is window-search cache/reuse (single-call 9–21 ms) or async prefetch; ② prefetch missing slow groups ⇒ inspect `TryToOrbitView`/fingerprint filter so at least multiple groups run in parallel and `[阶梯·预取]` reports readings; ③ heavy single geometry ⇒ lower scan resolution (160 pts/5 orbits) and pin rung selection with golden tests; ④ multiple groups same tick still needs per-step budget/staggering. **Intercept diagnostic recompute confirmed NOT main cause (9% of 0.37 ms).**
- **Backup**: pre-start snapshot `_backups/20261019-1935-碰撞优化收口-引导优化开工-源码快照/` (852 files / 36 MB, DLL `B9228EA6…`).

---

## §5 Work Order (Updated 2026-10-19 Follow-Up)

**Completed (this follow-up)**:

1. ✅ Verify state: old hash `3088C056…`, gates 11/11; read handoff.
2. ✅ Write failing bench first: `CollisionPairEnumerationTests` failed red first (adjacent-cell crossing 0 pairs, no swept pairing).
3. ✅ Implement swept coverage registration (§4.2 + stationary shrink + teleport guard); changed only `CombatGrid` registration and syncer, collision response untouched.
4. ✅ Automated gates: `test-all` 11/11 (496/541/6250), mutation 27/27, deliverable `92FB9460…` deployed.

**Completed (2026-10-19 12:59 in-game)**:

5. ✅ **In-game re-verification**:
   - ✅ New button "Adjacent-Cell Crossing (rel 10 km/s)" ⇒ `vRel=10000` hits and `[爆炸]`;
   - ✅ Old 10 km/s button still explodes;
   - ✅ 256-part bar still `初始接触=8 末接触=0 位置迭代=2`; 300 steps post-collision avg 20.9–23.6 µs / max 37–51 µs / spikes 0 (old 25.0/55.9/0, no regression);
   - ✅ Multi-part 12/12, complex collision 32/32.

**Completed (2026-10-19 follow-up batch 2: spike optimization)**:

5b. ✅ Debug/patrol call-site gating + load-time warmup (§4.5); AABB translation reuse rejected due to 1 ulp non-bitwise equivalence.
5c. ⏳ **Pending next warm verification**: rerun adjacent-cell crossing + 256-part bar to confirm collision frame dropped from 11.2 ms (expected minus 2.6 ms prefetch + part of 2.8 ms patrol block), and record whether first physics step / post-explosion spikes remain.

**Next steps**:

6. **Performance sub-stage timing**: add PerfProbe sub-clocks to `CheckShipCollisions` (pair enum/cache/sphere/sweep/part box/narrowphase/solve/projection/CCD/explosion) and stage clocks for untimed head/tail of `UpdateAllMovements`; run:
   - existing 256-part bar;
   - 64/128/256 independent ships in one cell;
   - 3-part multi-contact;
   - 500/1000 m/s CCD.
7. **Apply §4.3 optimizations based on readings** (AABB reuse must use relative geometry cache; same for CCD sample reuse), checking each step with existing oracles + 32/32 acceptance.
8. Wrap-up: update this handoff, re-backup (current backup predates this follow-up), deploy; fuel/multi-map UI manual verification still pending (see §7.3).

---

## §6 Files Modified This Session

### 6.1 Added

- `Source/PioneerFramework/Base/Core/CollisionSolver.cs`
- `Source/PioneerFramework.Tests/CollisionSolverTests.cs`
- `Source/PioneerFramework.Tests/CollisionManifoldTests.cs`
- `Source/PioneerFramework.Tests/CollisionSpeedCoarseningBench.cs`
- `Source/PioneerFramework.Tests/CollisionContactBench.cs`
- `Source/PioneerFramework.Tests/CollisionBroadphaseEquivalenceTests.cs`
- `Source/PioneerFramework.Tests/CollisionPairEnumerationTests.cs` (2026-10-19 follow-up: 4 bench tests for adjacent-cell crossing / stationary shrink / non-accumulation / teleport guard)

### 6.2 Modified (Related to This Track)

- `Source/PioneerFramework/Combat/CombatManager.cs`
  - Multi-contact/manifold/shapes/CCD;
  - `CollectPartContacts` pre-filter + sorted two-pointer + SAP fallback;
  - `TryFindDeepestPartPair` sorted two-pointer first;
  - `SegmentHitsSphere` sphere quick reject;
  - `NoteGroupSpawned`, `OnGroupDestroyed` cache cleanup;
  - `CollisionSolver` wired into `ResolveContacts`;
  - **Follow-up**: `SyncAllShipsToGrid` calls `CombatGrid.SettleSweptBox` for unmoved ships.
- `Source/PioneerFramework/SpatialIndexing/CombatGrid.cs` (**follow-up core**)
  - `shipCurrentCells` / `shipCoveredCells` (swept semantics) + `sweepSettlePending`;
  - `UpdateShipPosition` = Union(prev current cells, this step current cells), `SettleSweptBox` stationary shrink;
  - `MAX_SWEPT_CELLS=4096` teleport guard; `EnqueueEmpty` uses `Find.TickManager?.` (headless bench);
  - Extracted `AddShipToCells` / `RemoveShipFromCells` / `ReplaceShipCells`.
- `Source/PioneerFramework/Base/Game/SpaceGameComp.cs`
  - `RegisterGroup` spawn position seeding;
  - **Follow-up batch 2 (§4.5)**: `LogNonRootRendezvousState` called only with rendezvous guidance, `MoonRendezvousAcceptanceRunner.Tick` called only when `IsArmed`; `ExposeData(PostLoadInit)` load-time warmup (`PrefetchSystemSources` + `ApplyAnalyticTransfer(0)` + `ApplyHover(0)`).
- `Source/PioneerFramework/Base/Debug/MoonRendezvousAcceptanceRunner.cs`
  - **Follow-up batch 2**: added `IsArmed` for zero-cost call-site skipping.
- `Source/PioneerFramework/Base/Debug/DebugShipSpawner.cs`, `DebugTabMenu_PFL.cs`
  - **Follow-up**: "Adjacent-Cell Crossing" demo button (rel 10 km/s, swaps cells over 20 km in one step, arena y=-1e8).
- `Source/PioneerFramework/Base/Core/SpaceEntity.cs`, `SpaceEntityGroup.Inertia.cs`, `FuelPlan.cs`, `SpacePart.cs`, `SpaceMapComp.cs`
  - Tank-only switching rule, `mapLinkVersion`/`tankMassVersion` P0 caches.
- `Source/PioneerFramework/Base/Debug/DebugShipSpawner.cs`, `DebugTabMenu_PFL.cs`
  - B8 button, 256 flight/collision, multi-part rendezvous, multi-point, shapes, 10 km/s, clear arena.
- `tools/mutation-checks.json`, `tools/update-game-dependencies.ps1`, `Libs/dependencies.json`
  - M23–M26; added `Brutal.Core.Strings.dll` / `Microsoft.Extensions.ObjectPool.dll`.
- `1.7/Assemblies/PioneerFrameworkLite.dll` (rebuilt Release, `3088C056…`).
- Old handoff §65–§67 (perf review, 10 km/s fix, live re-verification).

> The working tree also contains many historical uncommitted B6/B7/B8/P0 changes; do not assume only collision files changed. Trust `git status`.

---

## §7 Environment, Commands, Acceptance

### 7.1 Local SDK (Required)

Repo `global.json` requires **.NET SDK 10.0.402**; system PATH has only 10.0.401 / 9.0.200 / 8.0.100. Repo-local SDK is in `.zcode/dotnet10`:

```powershell
$env:PATH='D:\PioneerFrameworkLite\.zcode\dotnet10;' + $env:PATH
.\tools\test-all.ps1
```

Running `tools/test-all.ps1` directly fails with "Requested SDK version 10.0.402 … not found".

### 7.2 Gates / Mutation / Deploy

```powershell
$env:PATH='D:\PioneerFrameworkLite\.zcode\dotnet10;' + $env:PATH
.\tools\test-all.ps1                 # 11/11, deterministic Release dual-build
.\tools\MutationCheck.ps1            # 27/27
.\tools\Deploy-LiteToGame.ps1 -Version 1.7
```

Deploy target: `C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\PioneerFrameworkLite`.
Restart the game after replacing DLLs for changes to take effect.

### 7.3 In-Game Entry Points

- Dev mode → Debug menu → `[PFL Test]` tab → `07 场景 · 多part`.
- One-click acceptance: `00 验收` → "Multi-Part One-Click Acceptance" / "Complex Collision One-Click Acceptance".
- Buttons: B8 display, 256 flight, 256 collision (560 m bar, 60 m / 6 m/s), multi-part rendezvous, multi-point collision, shape collision, 10 km/s, **Adjacent-Cell Crossing (rel 10 km/s, added in follow-up)**, clear arena.
- Log: `C:\Users\minec\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`.

### 7.4 Pending Manual Verification (Historical Backlog)

- Fuel/multi-map UI: per-tank switching/priority, two-map entry, per-map seal/load.
- 256-ship flight / PFView FPS / draw calls (this round verified only collision/physics).
- Mobile/other platforms N/A; 1.6 frozen line untouched.

---

## §8 Backup & Restore

- Backup dir: `_backups/20261019-1236-多part碰撞性能与10km高速-源码快照/`
- Contents:
  - `PioneerFramework/` (main project source, including `DesignNotes/`)
  - `PioneerFramework.Tests/`, `PioneerFramework.Pure.Tests/`
  - `tools/` (test-all / mutation / deploy / update-deps)
  - `RootDesignNotes/` (repo root `DesignNotes/`, including `MultiPart-Optimization-Plan-20261018.md`)
  - `Deliverable/PioneerFrameworkLite.dll` (SHA256 `3088C056A68572A2…`)
  - `global.json`
  - ~762 files / 34.6 MB (including README and latest handoff); excludes `bin/obj/.vs/__pycache__`
- Restore source:

```powershell
cp -r _backups/20261019-1236-多part碰撞性能与10km高速-源码快照/PioneerFramework/* Source/PioneerFramework/
# Similarly restore Tests / Pure.Tests / tools / RootDesignNotes
```

- Restore deliverable: copy `Deliverable/PioneerFrameworkLite.dll` back to `1.7/Assemblies/`, then run Deploy.
- `_backups/` is untracked (`.gitignore`).
- ⚠ **This backup predates the 2026-10-19 follow-up** (pair completeness fix). To roll back the follow-up, restore primarily: `Source/PioneerFramework/SpatialIndexing/CombatGrid.cs`, `Combat/CombatManager.cs`, `Base/Debug/DebugShipSpawner.cs`, `DebugTabMenu_PFL.cs`, `tools/mutation-checks.json`, delete `CollisionPairEnumerationTests.cs`, then rebuild deliverable (old hash = `3088C056…`).

---

## §9 Explicitly Not Done

- Uncommitted, unpushed; user explicitly said "do not ask about commit/push".
- ✅ Swept coverage registration + adjacent-cell bench implemented and **in-game verified PASS** (§3.1: adjacent-cell crossing `vRel=10000` explodes; 256/multi-part/complex collision no regression).
- PerfProbe collision sub-stage timing not yet done; dense-cell/multi-contact/CCD sub-stage readings unmeasured.
- AABB translation cross-check, CCD sample cross-check not done (§4.1 items 2/3).
- TTC prediction / ship-ship proximity slowdown not done.
- Exact 10 km/s part-level TOI / substeps not done.
- Position projection epsilon / warm start not done.
- Fixed 27-neighbor cells not modified.
- Follow-up changes not yet re-backed up (old backup predates follow-up).
- Fuel/multi-map UI manual verification not done.

---

## §10 One Sentence for the Next Person

Pair completeness is fixed and in-game verified: `CombatGrid` ship cell registration is swept coverage over `prev current cells ∪ this step current cells` (stationary shrink, teleport guard, 4 bench tests, mutation M27); adjacent-cell crossing `vRel=10000` hits and explodes, 256-part bar 20.9–23.6 µs/step with 0 spikes, gates 11/11, mutation 27/27. **Next step = add sub-stage timing to `CheckShipCollisions` and cut duplicate part-box / dense-cell work per §4.3 based on readings**; do not alter collision response semantics first.

---

## §11 2026-10-19 Evening: P0 Warmup/Sub-Stage Clocks + P1 Relative Geometry Cache (Deployed, Pending In-Game Check)

### 11.1 P0

- `CombatManager.WarmupCollisionPaths()`: called in `FinalizeInit`, pure static warmup of `CollectPartContacts` / `TryFindDeepestPartPair` (nested/sorted/SAP/filter/OBB/analytic shapes) / `CollisionSolver.Resolve`.
  - Isolated cold-start measurements: 2.3 ms / 0.66 ms / 5.6 ms; no tier-1 spikes within 200 warmup iterations.
  - **Does NOT cover** `ResolveTunneled` / `RefineTunneledStopToParts` / `TriggerExplosion` / AoE damage (side effects); 10 km/s 7.7 ms first hit may still spike.
- `PerfProbe` added **ship-ship collision sub-stage clocks** (`CollisionStagesEnabled`, auto-enabled in DevMode): pair loop / group cache / sphere reject / swept box / deepest pair / contact collect / solve / position projection / CCD / explosion; first execution prints `[碰撞子段·首次]`, then prints one avg/max line with `[碰撞链成本]`.
  - Separate toggle; 10 stages × 2 Stopwatch calls ≈0.4 µs, which raises empty-field 0.8 µs `船对` by ~50%, so off by default in production.
- `碰撞=` in `[步耗时]` renamed to `行星碰撞=` to avoid further confusion with the ship-ship chain.

### 11.2 P1 / P1.1

- `GroupCollisionCache.relParts` + `PartRelGeom`: built in the same traversal as `EnsurePartBoxes` for entity-space relative geometry; projection rounds / CCD samples do only `groupPos + EntityPosition [+ CenterOffset]` translation.
- `PartAabb` added OBB constructor accepting pre-cached projected half-extents; `CollectPartsAt(groupPos, into)` rebuilds world AABBs in the original operation order.
- **P1.1 cross-epoch reuse deleted**: in-game logs proved `相对缓存=复用0/重建368` — 256-part ships keep rotating after impact, so the `Rotation` key rejects reuse every step. Keeping it only pays extra per-part `CanReuseRel` checks; now `GetOrBuildCollisionCache` clears `partsBuilt` every epoch, `EnsurePartBoxes` runs one hoisted full build, and multiple opponents share it within the same epoch.
- **P1.2a hoisted**: `CollectPartAabbs` builds the rotation/projection matrix once per entity; identity parts compute `|R|·half` directly; bitwise identical to old `GetPartAabbSystem` path across 40 random poses × 64 parts.
- **P4 CCD sample reuse (this batch)**: `RefineTunneledStopToParts` no longer calls `CollectPartAabbs` per sample, using `ca/cb.CollectPartsAt` instead; tunneling branch calls `EnsurePartBoxes` once first. Sample-position translation passed bitwise comparison against full collection; `PartsOverlap` O(n²) remains for future local SAP.
- Bench: `CollectPartsAt` at 5 random positions × 256 parts matches full hoisted bitwise; Release translate ~24–25 µs/call vs full 58.5–62.6 µs (multiple runs; tier/order sensitive).
- **Measurement note**: do not treat the old "cache saves 45.6%" as conclusion; cross-epoch reuse is deleted. After hoisting, full rebuild remains the main narrowphase cost; decide next step from steady-state windows.

### 11.3 Status & Next Steps

- Gates 11/11 (496 / 564 / 6251), mutation 27/27, deliverable `672F6AC0…` **deployed**.
- Added read-only validation bench `Source/PioneerFramework.Tests/CollisionPlanValidationBench.cs` (game tests 541→559).
- **In-game re-verified**: complex collision 32/32 PASS; 10 km/s hit & explosion; 256-part collision `1/1/8→0`, position iters 2, vRel 6.0/4.4/4.4, matching old baseline; multi-part 12/12 passed in prior log.
- Sub-stage readings: 10 km/s warm CCD **1.4 µs/call** (old 349–441), complex `最深对=18.5 µs/call`; 256 steady state `最深对=60–81 µs/call` still high — negative-result frames still fully collect both 256-part ships every step.
- Next: clip negative-result gate experiment failed and reverted (§11.6); 256 steady state still 60–81 µs, next path is SoA/SIMD or fixing sorted/SAP vs nested equivalence gap first. P5 same-cell pairing (256 ships 9–16 ms) still pending. P2 SAT axis check rejected.

### 11.4 Same Batch (2026-10-19 Evening): Hoisted + Solver Precompute + Cache Counters

- **Hoisted matrix**: `CollectPartAabbs` builds rotation/projection matrix once per entity; identity parts compute `|R|·half` directly; OBB branch reuses the same entity rotation. Cross-check: 40 random poses × 64 parts match old `GetPartAabbSystem` path bitwise on Min/Max/Center/Half.
- **Solver precompute**: `CollisionSolver.Resolve` computes world inverse inertia once per body; `EffectiveMass`/`ApplyImpulse` switched to matrix-vector. Old reference (`ResolveLegacy` in test) Release: random inertia **22.93 → 1.94 µs (11.8×)**, identity inertia 1.85 → 1.21 µs (1.5×); max diff across 2000 random cases **1.6e-15**. `CollisionSolverTests` all pass.
- **Cache counter**: appended `相对缓存=复用N/重建M` to `[碰撞链成本]` (DevMode sub-stage window). If reuse ≈0 in next 256 run, confirms P1.1 is ineffective for rotating ships; decide keep/revert from data.
- Deliverable `B1EC92CC…`, game dir matching hash.

### 11.5 Same Batch (2026-10-20): Clip Negative-Result Gate

- Log measurement: 256 steady state `最深对=60–81 µs/call` occurs on **no-contact** frames; still collects all 256 parts on both ships before finding zero part pairs.
- `CollectPartAabbsInClip`: conservative sphere pre-filter using part half-extent diagonal; constructs world AABBs only for candidates inside clip; `Order` still indexed by full list to preserve tie-breaking.
- `TryFindDeepestPartPair(group...)` new flow:
  1. Run **nested exhaustive** check on the small clip list to test whether any pair exists;
  2. None ⇒ return false immediately (no full collection on negative frames);
  3. Exists ⇒ `EnsurePartBoxes` full + **original default algorithm**, so positive hits stay bitwise identical to old build.
- Bench: 20 random pose/position cases, clip nested == full nested; when clip says no pair, full default is also false (negative gate safe). 256-part bar: full collect 60.2 µs → clip 32.8 µs (12 candidates, 45.6% saved).
- `usablePartCount` counts parts only (no geometry built), for "fallback to group AABB when empty" logic.
- Deliverable `4C7FBCE7…` was built; **experiment reverted**, see §11.6.

### 11.6 2026-10-20: Clip Negative-Result Gate Experiment Failed & Reverted

- Goal: 256 steady state `最深对=60–81 µs/call` happens on no-contact frames; use small clip-list nested check as negative gate to skip full collection.
- Bench: 256-part bar full collect 60.2 → clip 32.8 µs (12 candidates, 45.6% saved); 20 random cases clip nested == full nested.
- **In-game backfire**: 256 steady state `最深对` rose from 60–81 to **128–287 µs/step**. Cause: small clip nested returned true and fell back to full, where full default returned false ⇒ paid both clip AND full collection every step.
- This exposed a **pre-existing algorithm equivalence gap**: clip nested true and full default (sorted/SAP) false could occur simultaneously; `SweepAndPrune_MatchesNested_OnRandomBoxes` did not cover that state. Did not alter collision semantics arbitrarily.
- Action: restored original full path in `TryFindDeepestPartPair(group...)`; kept `CollectPartAabbsInClip` for diagnostics/future gates; kept `usablePartCount`.
- Deliverable `C814BB58…` built, gates 11/11, mutation 27/27; **deploy locked while game running, game dir still held `4C7FBCE7…` (slow build), must redeploy after closing game**.

### 11.7 2026-10-20: Sorted Two-Pointer Missed-Pair Fix (Exhaustive SAP + Contacts Sorted by Order)

- **Root cause**: `DeepestBySortedSweep` / `TryCollectContactsBySortedSweep` two-pointer **misses pairs under interval containment** (e.g., A0=[0,10], A1=[1,2], B0=[0,10], B1=[1,2]: A0/B1 is never considered). This caused the weird 256 steady-state behavior where clip nested returned true while full sorted returned false.
- **Fix**:
  1. Large lists (product>512) no longer use sorted two-pointer; always use `SweepAndPrune` (exhaustive);
  2. SAP contact candidates are sorted by `(A.Order,B.Order)` before resolution, keeping contact list order identical to nested exhaustive;
  3. Deleted both sorted methods and `TryGetMonotonicDirection` to prevent accidental reuse.
- **Regression**:
  - `SortedSweep_ContainmentCase_MatchesNested`: deterministic containment case, full deepest + contacts cross-check;
  - `Sap_MatchesNested_OnRandomContainment`: 20 random long/short/OBB/containment cases, default/SAP/nested bitwise identical on deepest pair and contacts;
  - All 89 collision tests pass.
- **Note**: this is a **behavior fix**, not pure perf — contacts previously missed by sorted will now be found, so 256/complex collision contact counts/position iters may change; must re-run 32/32, 256, 10 km/s in-game.
- Deliverable `A7A6D170…`, gates 11/11, mutation 27/27, deployed.

### 11.8 2026-10-20: Post-SAP-Fix Log Readings + Initial Contact Pre-Filter

- SAP-fixed build `A7A6D170…` in-game: 256 3rd contact still `初始接触=8 末接触=0 位置迭代=2`, though first normal changed from old `(0,0,1)` to `(1,0,0)` ⇒ **contact order/selection changed after becoming exhaustive**, expected behavior fix; complex 32/32 and 10 km/s explosion both PASS.
- 256 steady state (00:50:48 window): `船对=64.5µs/步`, `最深对=46.5µs/次` (old sorted 60–81) ⇒ SAP is not slower here, slightly faster.
- First-hit contact collection window `平均=739.7µs/最慢=1210.9` was high: root cause = **initial `CollectPartContacts` did not pass existing `contactFilterA/B`**, running SAP over all 256 parts and clipping per pair.
- Fix (`B8727D6D…`): pass `contactFilterA/B` to initial contacts too; bench 256-part bar clip candidates 11/11, contact collection **98.7 → 4.6 µs/call**.
- Deliverable `B8727D6D…` built and **deployed**, gates 11/11, mutation 27/27.

### 11.9 2026-10-20: Same-Cell Pairing All-Single-Cell Fast Path (P5 Cut 1)

- Status: `EnumerateShipPairs` iterates covered cells per ship and deduplicates via `HashSet<long>`; 256 ships in one cell measured 9–16 ms.
- Fast path: when `AllShipsSingleCell()` is true, iterate non-empty cells directly and emit `i<j`; single-cell ship pairs are naturally unique with no pair hash or per-ship cell-box traversal.
- Any cross-cell swept ship ⇒ automatically falls back to old path (10 km/s adjacent-cell crossing still uses old logic, 4 bench tests pass).
- Bench Release: 256 ships same cell **9–16 ms → 695 µs** (32,640 pairs, 21.3 ns/pair); 128 ships 178 µs; 64 ships first run 897 µs (tier jitter, lower on rerun).
- Added `DenseCell_SingleCellFastPath_IsUniqueAndComplete`: 256 ships, 32,640 pairs, no duplicates, no self-pairs, exact count.
- All 91 collision tests pass; gates 11/11, mutation 27/27.
- `D4267C32…` in-game re-verification: complex 32/32 PASS, 10 km/s explosion, 256 3rd contact `8→0`/position iters 2/first normal `(1,0,0)` all stable; no PFL errors.
- **`0FAC0D14…` deployed**: added `07 场景 · 多part` → "Same-Cell 256 Ships (independent single-part, 500 m spacing)"; button logs `EnumerateShipPairs` pair count/time directly; awaiting in-game reading.
- ⚠ Existing buttons lacked an "independent 256 ships in one cell" scenario, so P5 fast path was covered only by headless bench (695 µs). To verify ordering/multi-collision, need the debug demo scene; otherwise do not treat as in-game accepted.

### 11.10 2026-10-20: Per-Cell Fast Path + Mixed Fallback (P5 Cut 2)

- **In-game measurement overturned §11.9's assumption**: in a fresh session, `SpawnDenseSameCellDemo` read `多格船>0` (other demos/formations with cross-cell swept ships), so global `AllShipsSingleCell()` was false ⇒ fell straight back to old path, leaving 256 ships in one cell at **32,640 pairs / 9,033.6 µs**.
- Two-layer fix:
  1. **Per-cell fast path**: when `AllShipsSingleCell()` is false, scan all cells first; if **every ship in a cell is single-cell**, emit `i<j` directly without pair hashing. Isolates unrelated multi-cell ships to their own cells.
  2. **Mixed-cell fallback**: cells containing multi-cell ships still use old logic, but single-single pairs emit only when `indexA < i` (naturally deduplicated by in-cell order); only pairs involving multi-cell ships use `pairScratch` (`HashSet<long>`).
- Correctness: `DenseCell_SingleCellFastPath_IsUniqueAndComplete` (all single-cell) and new `DenseCell_WithUnrelatedMultiCellShip_StillFast` (256 same-cell + 1 unrelated multi-cell ship) have no duplicates, no self-pairs, exact count; 10 km/s adjacent-cell crossing 4 bench tests pass.
- Bench Release (32,640 pairs): all single-cell **~695–733 µs** (21–22 ns/pair); **with 1 unrelated multi-cell ship 857.6 µs** (old path 9 ms ⇒ ~10×). Mixed cell (multi-cell ship in the same cell) bench 32,896 pairs / 4,213 µs, expected fallback cost.
- Gates 11/11 (496 / **564** / 6251), mutation 27/27; deterministic Release dual-build identical bytes. (After adding distance bench, game tests = **565**; test-file-only change, production DLL unchanged, no redeploy needed.)
- **Deliverable `672F6AC0…` deployed** (repo + game dir matching hash, sha256 verified); debug button unchanged: `07 场景 · 多part` → "Same-Cell 256 Ships (independent single-part, 500 m spacing)".
- Expected in-game reading: `[同格演示] 多格船=N … EnumerateShipPairs=32640 对 / X µs`; expect drop from 9 ms to **<1 ms (no multi-cell) / ~0.9 ms (unrelated multi-cell)**. Then run 256-part bar, 10 km/s, complex 32/32 regression.
- **Distance independence verified** (new `DenseCell_FarUnrelatedMultiCellShip_CostIndependentOfDistance`, 3 same-process controls): no multi-cell **792.9 µs** · unrelated multi-cell at 50 km **913.8 µs** · same ship moved to **1e9 m** (~1M km) **896.6 µs**. 17 µs diff between 50 km and 1e9 m is noise ⇒ cost depends only on that ship's own covered cell count (2 cells here), independent of distance from the dense cluster; fixed ~**0.10–0.12 ms** overhead is the one-shot cost of per-cell scanning + mixed-fallback skip.
- Real cliff is **overlap**, not distance: if a multi-cell ship's swept box enters the cell containing the 256 ships, that cell becomes mixed and all 32,640 pairs take the fallback (~**4.2 ms** on bench). Giant multi-cell ships scale linearly with their own covered cell count.

### 11.11 2026-10-20 01:34 In-Game Reading: Enumeration Is Not the Bottleneck — Per-Pair Geometry Is

- `672F6AC0…` in-game same-cell button: `多格船=0｜EnumerateShipPairs=32640 对 / 10,786.6 µs`. This is **cold-start first call** (includes JIT/tier0), not steady state; warm bench same scenario is 0.79–1.2 ms.
- Next 4 `[碰撞链成本]` 300-step windows in same session:
  - `船对/配对循环` avg **6.5–7.9 ms/step** (max 15–50 ms/step);
  - Old build `0FAC0D14…` same scenario was **4.4–9.2 ms/step**.
  ⇒ P5 enumeration fast path **did not change total in-game chain cost**; enumeration was only the small part.
- Root cause: 256 ships in a 20 km cell ⇒ `EnumerateShipPairs` still emits 32,640 pairs, and `CombatManager` runs two group-cache lookups + sphere reject + swept box **for every pair**; ~32,640 × ~200 ns ≈ 4–8 ms. The problem is not hashing, it is O(k²) per-pair geometry filtering.
- Note: demo ships had `circularOrbit:false`, so all 256 landed at 01:34:11.876; prior windows were during descent. This session did not run 256-part bar / 10 km/s / complex collision.
- **Fix (`52FE15D3…`)**:
  1. `CombatGrid` stores **exact prev/current world AABB** per ship (synced on Add/Update/Remove; teleport uses prev=cur, no sweep).
  2. Per-cell fast path no longer emits all pairs: small cells (≤8) double-loop with swept AABB filter; large cells use **in-cell SAP** (sorted by minX + sweep), emitting only exact overlapping pairs.
  3. Mixed-cell fallback adds the same AABB filter (multi-cell pairs still dedup by pair hash).
- Bench: 256 ships same cell **500 m spacing, non-overlapping ⇒ 0 candidates / 109.9 µs** (raw cell pairs 32,640); all at same point (worst case) ⇒ still 32,640 pairs / 1.24 ms (true C(256,2) overlap, unavoidable); 64/128/256 full-overlap enum 96/336/1,237 µs.
- Correctness: `AdjacentCell_SweptCrossing_IsPaired`, `SettledStationaryShip_DropsDepartureCells`, `Teleport_DoesNotRegisterIntermediateCells`, `SweptRegistration_DoesNotAccumulateOldCells` all pass; added `DenseCell_NonOverlappingShips_YieldNoPairs`.
- Gates 11/11 (496 / **566** / 6251), mutation 27/27, deterministic Release dual-build identical bytes; **`52FE15D3…` deployed** (repo + game dir matching hash).
- Pending in-game re-verification (same button): expect `格内原始对=32640｜SAP 候选=0 对 / ~100 µs`, and `[碰撞链成本]` pair loop dropping from several ms to tens of µs. Then run 256-part bar, 10 km/s adjacent-cell crossing, complex 32/32 (enumeration order changed to SAP order; contact order needs regression).

### 11.12 2026-10-20 01:48 In-Game First Window: SAP Filtering Works, First Window Still in Tiering

- `52FE15D3…` in-game same-cell button: `多格船=0｜格内原始对=32640｜SAP 候选=0 对 / 4005.2 µs` (cold start; old build same spot 10,786.6 µs).
- First 300-step window (01:48:47.7–52.7, demo ships still falling, not yet LANDED):
  - `船对/配对循环` **avg 1,865.1/1,858.4 µs**, max 12,543.9 µs (step 74/t=148);
  - Old build same scenario first window 7,340.5/7,881.3 µs ⇒ **~4× improvement**, still an order of magnitude above bench 110 µs.
- First window includes tier/JIT: `组缓存` first 1,150.4 µs, `球快筛` first 106.5 µs; slowest point at step 74 rather than step 1, consistent with tiered compilation upgrading. **Only one window — cannot judge steady state**; log ended at 01:48:53, 256-part bar/10 km/s/complex collision not run.
- To separate "real candidates" from "tiering," appended **`候选=pairs entering pairwise geometry this window`** and **`多格船=`** to `[碰撞链成本]`. Build `7B22BB71…` produced, but game still running (PID 12244) locking AssetBundle — **not yet deployed**.
- Next: let the demo run 10–15 s longer in same session (2nd/3rd window); if 2nd window drops to ~110–200 µs, close; if still ~1.8 ms, deploy `7B22BB71…` and diagnose with candidate count.

### 11.13 2026-10-20 01:52 Second Session: Mixed-Cell Fallback Was the Remaining 1.6 ms

- Second click of same-cell demo in same session (warm): `SAP 候选=0 对 / 59.2 µs` (enumeration itself already fast).
- Next two 300-step windows: `配对循环` **787.8 / 1,599.9 µs**, max 7,345 / 3,884 µs; candidate counter was not yet in deployed build (`52FE15D3…`).
- Diagnosis: demo ships cross 20 km cell boundaries while falling; the moment **even one** ship's swept registration becomes multi-cell, the old "all ships in cell are single-cell" gate fails for the entire cell ⇒ all 256 ships drop to mixed O(n²) fallback, doing 32,640 `SweptAabbOverlap` calls per step (0 output, still 2 dictionary lookups each). Explains the jump from 59 µs at spawn to 1.6 ms after falling a few seconds; not tiering.
- **Fix (`3099C2AD…`)**: mixed cells also use the same in-cell SAP; no more O(n²) fallback.
  - `SapEntry` precomputes `singleCell`; single-single pairs are naturally unique and skip pair hashing; only pairs involving a cross-cell swept ship touch the hash.
  - Emit order unified with smaller `GroupId` first (consistent across multiple cells for cross-cell pairs).
  - Added bench `DenseCell_NonOverlapping_WithMultiCellShipInSameCell_StaysFast`: 256 non-overlapping + **1 cross-cell ship in the same cell** ⇒ **0 candidates / 51.5 µs** (old mixed fallback ~1.6 ms in-game).
  - 256 non-overlapping: 0 candidates / 51.7 µs; full-overlap worst case: 32,640 pairs / 1.53 ms (no hash; true C(256,2) overlap).
- Gates 11/11 (496 / **567** / 6251), mutation 27/27, deterministic Release dual-build identical bytes; **`3099C2AD…` deployed** (repo + game dir matching hash). `[碰撞链成本]` now includes `候选=/多格船=`.
- Pending re-verification: same-cell button (expect ~50–100 µs/step throughout descent, no 1.6 ms jump) + 256-part bar / 10 km/s adjacent-cell crossing / complex 32/32.

### 11.14 2026-10-20 02:02 Third Session: Candidate Count Proves Remaining Cost Is True Overlap, Not Broadphase Cliff

- `3099C2AD…` in-game same-cell button: cold start `SAP 候选=0 / 3,578.8 µs` (previous session warm 59.2 µs).
- Four 300-step windows during descent:
  - Pair loop **728.5 / 1,432.1 / 1,332.3 / 339.1 µs**;
  - `候选=` **188,704 / 498,576 / 547,200 / 448,937** (629–1,824 pairs/step);
  - `多格船=0` (at report time).
- Key: candidates are non-zero, meaning these pairs' **exact swept AABBs truly overlap**. Demo ships use `circularOrbit:false` + zero-velocity free fall, so tidal convergence pulls the 500 m flat formation together after a few seconds of falling. ⇒ Remaining cost = ~thousands of **true candidates** per step (~**0.7–1.2 µs/candidate**), not broadphase turning 0 candidates into O(n²).
- After landing (~02:02:11.6 all LANDED), two windows: **0 candidates / 1.4–2.3 µs/step** ⇒ new path returns to microsecond scale when candidate-free.
- Conclusion: unified SAP eliminated the "one cross-cell ship ⇒ whole cell O(n²)" cliff (bench 51.5 µs), but **this demo is unsuitable for testing steady-state broadphase** because free fall contracts it. Switch to circular orbit (`circularOrbit:true`) to keep 500 m spacing across cell crossings.
- TODO: ① switch same-cell demo to circular orbit (demo only, next build); ② run 256-part bar / 10 km/s adjacent-cell crossing / complex 32/32 in-game.

### 11.15 2026-10-20 02:04–02:05 In-Game Correctness Regression for Unified SAP: All Passed

- Multi-part one-click acceptance: **PASS** (B7 256-part 5/5: 256 parts, mass 28000, bbox 40×560×40, group inertia, map chain; batch 3/batch 5/B5/B6 all pass; only UNCHECKED = PFView box visibility visual item).
- Complex collision: **32/32 PASS** (4/4 groups recorded impacts; S1 head-on Δω≈1.66e-13, S2/S3/S4 offset Δω non-zero, angular momentum rel err 1.71e-17 / 3.55e-16 / 1.28e-7 / 6.20e-7, count=1 each).
- 256-part bar collision: G269 vs G270 three records `初始/末接触=1/1、1/1、8/0`, position iters 2, `首法线=(1,0,0)`, approach velocity 6.0/4.4/4.4 m/s — matches pre-SAP baseline item for item.
- 10 km/s adjacent-cell crossing: `[TOI诊断] prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) ⇒ 爆炸`; radius 13,848 m, energy 2.5e10 J, damaged Part=2, matches old build.
- Collision chain readings: complex scene `配对循环=25.4µs` (candidates 30); 256-part bar `=88.4/67.6µs` (candidates 282–300, multi-cell 2); 10 km/s `=90.4/87.9µs` (candidates 302, multi-cell 4). First-hit `接触收集/解算/位置投影/CCD/爆炸` are each path's first JIT (0.6–3.5 ms), dropping in subsequent windows.
- Only ERROR = vanilla `cof.moretorture` duplicate packageId.
- Conclusion: `3099C2AD…` unified SAP (exact swept AABB + no mixed-cell fallback) **passed both performance and correctness regression in-game**; enumeration order change did not alter 256/complex/10 km/s results.
- Remaining (demo only, not production): same-cell 256 demo is free-fall and contracts into true overlap; switch to `circularOrbit:true` next build for steady-state formation testing.

### 11.16 2026-10-20: Part-Level CCD O(nA×nB) Replaced with 3-Axis Pre-Sorted SAP

- **Definition correction**: old notes saying "64/128/256-part worst case 0.76/1.47/5.4 ms" were **64-sample totals**, not single calls. Current Release re-measurement brute single call = **10.7 / 23.6 / 83.9 µs**, 64-sample total = **0.685 / 1.507 / 5.371 ms**, matching old totals.
- Production reachability: `RefineTunneledStopToParts` had an `nA*nB > 4096 ⇒ fallback to group level` guardrail ⇒ 256×256 and 128×128 **never entered the per-part path**; actual worst case was 64×64 (4096) at 64 samples, i.e., **0.685 ms**.
- Fix (`CCCB281E…`):
  1. When rebuilding `relParts`, `GroupCollisionCache` pre-sorts three index arrays by relative AABB X/Y/Z min (includes `EntityPosition`; translation preserves order ⇒ built once per epoch, reused across all CCD samples).
  2. `PartsOverlap` first counts 1D interval candidates on each of the three axes; if any axis is 0 ⇒ guaranteed disjoint, return false immediately; otherwise sweep the axis with the fewest candidates and check full AABB only for 1D overlapping pairs.
  3. ≤8 parts or missing sort falls back to full brute; `nA*nB > 4096` guardrail unchanged (no behavior change for existing 256/128).
- Release bench: 64×64 worst case **10.7 µs → 1.35 µs/call**; 64 samples **685 µs → 86.4 µs** (~**7.9×**).
- Correctness bench (4 new tests): 3-axis sweep vs brute across 300 random cases; cached `PartsOverlapCore` vs brute across 200 random cases (identity/OBB/EntityPosition/random translation); axis order must include EntityPosition; burst cost. Mutation **M28** pins EntityPosition axis order (fails when removed).
- Gates 11/11 (496 / **571** / 6251), mutation **28/28**, deterministic Release dual hash; **`CCCB281E…` deployed** (repo + game dir matching hash).
- Existing in-game scenes do not hit the new branch: complex collision 1–2 parts ⇒ ≤8 brute; 256-part bar 256×256 >4096 ⇒ group level; 10 km/s 1×1 ⇒ brute ⇒ behavior unchanged, no rerun needed for this.
- If >4096 is later lifted (allowing 128/256-part TOI), 3-axis SAP is ready to carry it; that is a semantic enhancement (more precise CCD) requiring separate acceptance, out of scope here.

### 11.17 2026-10-20: Lifting the 4096 Guardrail to 256×256 (item 1)

- `CcdPartRefineMaxPartPairs = 256L*256L` (formerly hardcoded `>4096`); backed by 3-axis SAP.
- Release bench (64-sample totals):
  - brute: 64×64 **660 µs** / 128×128 **1,412 µs** / 256×256 **5,234 µs**;
  - 3-axis SAP: 64×64 **91.3 µs** / 128×128 **38.1 µs** / 256×256 **76.3 µs** (single call 1.43/0.60/1.19 µs).
- **End-to-end cost (important)**: `PartsOverlap` is no longer the bottleneck; `CollectPartsAt` is the new bulk: 256 parts **25.2 µs/call**; CCD worst case 1× A + 64 samples + 8 bisections = 73 B collects ⇒ **~1.8 ms**, plus overlap ~1.9 ms. 64 parts ≈ 0.45 ms; 128 parts ≈ 0.9 ms.
- For existing 256-part bar (6 m/s, small delta): `samples=8` ⇒ collect ≈ 0.2 ms, **no longer falls back to group level**; contact/position iters might change, must rerun 256-part bar in-game. Complex collision (1–2 parts) and 10 km/s (1×1) stay brute, unaffected.
- Added tests: `CcdPartRefine_Allows256x256`, `PartsOverlapCore_256x256_NoOverlap_And_OneOverlap`; mutation **M29** (re-lowering guardrail to 4096 fails).
- Gates 11/11 (496 / **573** / 6251), mutation **29/29**, deterministic Release dual bytes; **`7949F371…` deployed** (repo + game dir matching hash).
- Conclusion: **feasible, and overlap scanning is microsecond-level; however 256×256 end-to-end worst case ~1.9 ms is dominated by per-sample collection**. If that spike is unacceptable, the next cut is in-place translation during CCD sampling (saves 25 µs/call) or lowering the 64-sample cap; not done here per user's "only item 1."

### 11.18 2026-10-20 12:43 In-Game Rerun of 256-Part Bar: Unchanged, Structurally Unreachable

- `7949F371…` in-game 256-part bar: G1 vs G2 three records still `1/1、1/1、8→0`, position iters 1/1/2, `首法线=(1,0,0)`, approach velocity 6.0/4.4/4.4, first contact coords match old build ⇒ lifting guardrail did not change existing collision results.
- However `[碰撞子段]` never showed `CCD=` ⇒ the new part-level path **was not executed by this scene**. Geometry explains why:
  - The 256-part ship is 560 m long with minHalf≈1.1 m ⇒ `samples=ceil(delta/(2*minHalf))` ≤64 requires delta≤~141 m;
  - For tunneling to occur, end-of-step ship AABBs must not overlap ⇒ gap >560 m; with delta≤141 m the start gap is also >419 m, so paths cannot intersect.
  - Thus **256×256 part-level refinement is structurally unreachable for the 560 m bar**; it always falls back to group level. Lifting the guardrail only matters for "compact 256-part" ships.
- Perf readings (first window includes first-hit JIT): `船对=166.3/13,895 µs` (candidates 174, multi-cell 2); `最深对=152.2/4,676` (first 4,676 is JIT, later 74–86); `接触收集=680.6/1,152`; `位置投影=1,783.3/3,755`. Next two windows `船对=100.7–103.1 µs`. Only ERROR = vanilla `cof.moretorture` duplicate packageId.
- Conclusion: item 1's "256×256 SAP" is **bench-accepted** (random equivalence + cost + 256 special cases), but **unverifiable by existing in-game scenes**; verifying in-game requires a new "compact 256-part high-speed near-miss" scene (~40×40×40 array, ~70 m/s rel velocity), not the 560 m bar. Per user "skip the rest," no scene added yet.

### 11.19 2026-10-20: Added "Compact 256-Part High-Speed Near-Miss" In-Game Scene (Part CCD Acceptance Entry)

- Location: `Debug → [PFL Test] → 07 场景 · 多part → 「256 件紧凑高速近失·一键」` (priority 93).
- Ship: 8×8×4=**256 parts/ship**, 2 m cubes, 2.2 m spacing (minHalf=1 m); ship 2 part grid offset by 2.2 m in Y/Z ⇒ parts intended not to overlap.
- Geometry: 60 m gap, 45 m/s rel velocity (90 m per 2 s step); start/end group AABBs disjoint, paths cross ⇒ enters `RefineTunneledStopToParts`.
- Expectation: `nA*nB=65,536` passes guardrail; `samples=ceil(90/2)=45` ⇒ executes full 256×256 3-axis SAP + 45 collects; no explosion (45<50). Check `[碰撞子段] CCD=` and `[TOI诊断]` in log.
- Note: existing 560 m 256-part bar cannot geometrically reach part-level CCD (§11.18), so this compact array is needed; demo only, no production behavior change.
- Gates 11/11 (496/573/6251), mutation 29/29, deterministic Release dual bytes; **`94893F68…` deployed** (repo + game dir matching hash).

### 11.20 2026-10-20 12:50 Compact 256 Near-Miss First Run: 256×256 Part-Level CCD Really Runs (First Run 9.8 ms Cold)

- `[TOI诊断] prevRel=(60,0,0) curRel=(-30,0,0) stopRel=(17.4,0,0) n=(1,0,0) vRel=45 ⇒ 撞击`; `[ShipCollision] G1 vs G2 tunneling 捕获：G2 停于接触点`.
- `[碰撞子段·首次] CCD=9806.0µs` — **first call**, includes JIT/tier0 + 45 collects of 256 parts; same-window `[碰撞链成本]` shows `CCD=9806.0/9806.0` (only one CCD in process).
- Rest of first window: `船对=65.4/16,023.7` (max is collision step 154/t=308), `配对循环=59.0`, `组缓存=543.4/1,072.3`, `球快筛=51.5`, `候选=2`, `多格船=2`; post-collision windows total chain **24–29 µs/step**.
- Conclusion: **item 1 in-game path confirmed reachable** (65,536 pairs pass guardrail, 45 samples execute); 9.8 ms is cold start, not steady state. Click the same button **a second time in the same process** to read warm `CCD=` in `[碰撞链成本]` (`[碰撞子段·首次]` will not repeat).
- Note: ship 2 part grid was offset by 2.2 m in Y/Z (no part overlap) yet still recorded an impact equivalent via group-level AABB fallback (existing rule); not a bug in the new branch.

### 11.21 2026-10-20 12:52 Second Click Same Process: 256×256 Part CCD Warm 1.62 ms

- Second click same process: `[TOI诊断] G3→G4 ... vRel=45 ⇒ 撞击`; `[碰撞链成本]` window shows **`CCD=1622.9/1622.9 µs`**.
- Same window: `船对=8.4/2,052.3`, `配对循环=8.0/2,052.0`, `组缓存=15.3`, `球快筛=0.6`, `扫掠盒=0.6`, `候选=2`, `多格船=2`; post-collision window `船对=1.7–1.8 µs`, total chain 44–46 µs (sync 40 µs).
- vs first run `CCD=9806 µs`: **cold start 9.8 ms → warm 1.62 ms**; matches bench estimate (45 collects + 8 bisections ≈1.5–1.9 ms), dominated by `CollectPartsAt` 25 µs × 53–73 calls, while 3-axis SAP `PartsOverlap` is tens of µs.
- Conclusion: **item 1 fully closed** — 65,536 pairs pass guardrail, 256×256 3-axis SAP executes in-game, warm 1.62 ms/call; cold 9.8 ms is first JIT (warmup out of scope for item 1).
- Note: 2.2 m offset grid still records impact equivalent via group-level AABB fallback (existing rule).
- Deliverable `94893F68…` unchanged (demo/docs only).

### 11.22 2026-10-20: CCD Sampling Switched to In-Place Translation (Next Cut After 1.62 ms)

- Root cause confirmed: 256-part warm CCD=1622.9 µs, where 3-axis SAP `PartsOverlap` is tens of µs; bulk is 45+8 calls to `CollectPartsAt` (25.2 µs/call) rebuilding world AABBs.
- Fix:
  - `PartAabb.Translated(delta)`: translates only `Min/Max/Center`, copies `Half/Rotation/UseObb/Shape/Order`, skips recomputing projection/rotation.
  - `CombatManager.TranslatePartsInPlace`: writes back in place via `CollectionsMarshal.AsSpan`.
  - `RefineTunneledStopToParts` sample loop translates by `bp-lastBp`; re-collects every 16 steps to prevent double drift; 8 bisections also translate.
- Bench (Release):
  - Translate vs fresh collect across 256 parts max coord diff **2.605e-13 m**, `PartsOverlapCore` bool matches;
  - 256-part in-place translate **6.33 µs/call**; 53 calls ≈ **336 µs** (vs 25.2×53 ≈ 1,336 µs, ~4×).
  - Expect warm CCD to drop from 1.62 ms to **~0.5–0.7 ms** (plus ~60 µs overlap, ~75 µs initial/re-collect).
- Added tests `PartAabb_Translated_MatchesFreshCollect_AndOverlap`, `TranslatePartsInPlace_256_Cost`; mutation **M30**.
- Gates 11/11 (496 / **575** / 6251), mutation **30/30**, deterministic Release dual bytes=**`0634DE4F…`**; **deployed** (repo + game dir matching hash, verified).
- Pending in-game: click compact 256 twice in same process; 2nd `CCD=` should land ~0.5–0.7 ms (vs 1.62 ms).
- **Not per-tick**: `RefineTunneledStopToParts` runs once per tunneling pair ("current AABBs disjoint, swept paths intersect"); all 45 translates + 8 bisections happen inside that single collision resolution. `CCD=` appears once per collision window, never in following windows.

### 11.23 2026-10-20 13:08: After In-Place Translation, CCD Still 1626 µs — Scene Short-Circuited Sampling

- After deploying `0634DE4F` (with translation), 2nd click same process gave `CCD=1626.3µs`, nearly identical to 1622.9 ⇒ translation did not change the measurement.
- Geometry postmortem: ship 2 part grid Y/Z offset **2.2 m = part spacing**, shifting the grid by one full row; the periodic grid stayed aligned with ship 1's rows, so `PartsOverlap` could return true right at the group stop point, short-circuiting all 45 samples. The 1.62 ms was actually group-stop check + `ResolveImpact`/`SeparateByGroupAabb` + 4 debug logs (with stack).
- Fix:
  1. Part spacing changed to **6 m** (2 m parts, 4 m gaps), ship 2 Y/Z offset **3 m** (half spacing) ⇒ lands cleanly in gaps, parts truly do not touch;
  2. Gap 50 m, rel velocity **49.5 m/s** (99 m/step, below 50 explosion threshold), start/end group AABBs disjoint; `samples=ceil(99/2)=50`;
  3. Added `CCD细化` sub-stage clock (`ColStageCcdRefine`) to split part refinement out of total `CCD` (which includes logs/impact response).
- Bench unchanged: translate vs fresh collect max diff 2.6e-13 m, bool match; 6.33 µs×53≈336 µs vs collect 1336 µs.
- Gates 11/11 (496/575/6251), mutation 30/30, deterministic dual bytes; **`BDDC48D1…` deployed** (repo + game dir matching hash).
- Expectation: next 2nd click same process should show `CCD细化=` ≈ **0.4–0.6 ms** (50 translates + overlap), while total `CCD=` may still carry ~1 ms logs; read separately.

### 11.24 2026-10-20 13:16 After Geometry Fix: Sampling Loop Executed; CCD Refine First 4.71 ms / 2nd 2.52 ms

- New geometry log: `[TOI诊断] prevRel=(50,0,0) curRel=(-49,0,0) stopRel=(44.1,0,0) vRel=49.50 ⇒ 撞击`; `[紧凑256·近失]` shows spacing 6 m / Y/Z offset 3 m.
- First-run window: `CCD=5629.1/11257.6`, `CCD细化=4707.8/4707.8`, `候选=2`, `多格船=2`.
- Second click same process: `CCD=1447.8/2894.8`, `CCD细化=2519.6/2519.6`; post-collision windows 1.8–2.5 µs.
- Shows `CCD细化` is non-zero and dominates total `CCD` ⇒ **50-sample loop really ran** (previously short-circuited at group stop). Still, 2.52 ms exceeds bench estimate 0.4–0.6 ms:
  - Could be tiering (4.7 → 2.5, 3rd may drop further);
  - Or `PartsOverlapCore` fell back to brute (50 × 256×256 ≈ 50×50 µs ≈ 2.5 ms) instead of 3-axis SAP (≈1.2 µs/call).
- Next: click a 3rd time same process. If `CCD细化` drops to ~0.5 ms ⇒ tiering closed; if still ~2.5 ms ⇒ add brute/SAP path counter (or one-shot log) in `PartsOverlapCore`.
- Deliverable `BDDC48D1…` unchanged; gates 11/11 (496/575/6251), mutation 30/30.

### 11.25 2026-10-20 13:19 Third Click: Collision Happened, 300-Step Window Not Yet Printed

- Third click (G5/G6): `[TOI诊断] ... vRel=49.50 ⇒ 撞击`, `[ShipCollision] 撞击等效 ... e=0.20`, `[碰撞角速度] ...` all present; log stopped at 13:19:56 `[帧耗时·GUI]` with **no `[碰撞链成本]` window** (log unchanged for 15 s, game likely paused/under 300 steps).
- Latest complete window remains 2nd click: `CCD细化=2519.6µs` (first 4707.8).
- Unpause and run 1× for ~6 s (do not click again) to capture 3rd `CCD细化=` before deciding.
- Deliverable `BDDC48D1…` unchanged; gates 11/11 (496/575/6251), mutation 30/30.

### 11.26 2026-10-20 13:21 Third Window `CCD细化=4865µs`: Not Tiering — Suspected Brute Fallback

- Third window: `CCD=2638.3/5275.6`, `CCD细化=4865.2/4865.2`, candidates 2, multi-cell 4. Higher than 2nd click's 2519.6 ⇒ not tiering convergence; magnitude close to 50 × 256×256 brute scan (50×~80 µs ≈ 4 ms).
- Fix:
  1. When `PartsOverlapCore` finds axis orders missing/mismatched, call `ca.EnsureAxisOrders()/cb.EnsureAxisOrders()` to rebuild on demand, then re-read; fall back to brute only if still mismatched.
  2. Added one-shot log `[PartsOverlap] brute fallback：na/nb/relA/relB/ordA/ordB`.
  3. Added one-shot log `[CCD细化] nA/nB/samples/delta/minHalf/paRatio`.
  4. Added bench assertion that clearing `orderX/Y/Z` still rebuilds and returns correct result.
- Gates 11/11 (496/575/6251), mutation 30/30, dual bytes = **`08007AA5…`**; **deployed** (repo + game dir matching hash).
- Next: click twice same process; if no `[PartsOverlap] brute fallback` and `CCD细化` drops to ~0.5 ms ⇒ missing axis order fixed; otherwise log exposes exact length/relParts mismatch.

### 11.27 2026-10-20 13:26: SAP Running (No Brute Fallback), Still 3.3–5.25 ms

- Log: `[CCD细化] nA=256 nB=256 samples=50 delta=99.0m minHalf=1.00m paRatio=65536`; **no `[PartsOverlap] brute fallback`** ⇒ axis orders valid, 3-axis SAP running.
- Windows: first `CCD=5922.4/11843.6`, `CCD细化=5253.0/5253.0`; second `CCD=1858.8/3716.5`, `CCD细化=3326.2/3326.2`. Still not converging.
- Conclusion: not brute; split `CCD细化` into **translate vs overlap**, and print 3-axis candidate counts. Added:
  - `ColStageCcdTranslate` / `ColStageCcdOverlap` sub-stage clocks;
  - `[PartsOverlap] SAP na/nb 候选数 X/Y/Z` one-shot log.
- New deliverable **`E98DB72E…`** (gates 11/11, 496/575/6251, mutation 30/30); **game running (PID 3496) locking file, not yet deployed**.
- After deploy, click twice same process: small `CCD平移` + large `CCD重叠` with non-zero Y/Z ⇒ geometry/axis order; large `CCD平移` ⇒ in-place copy cache cost.

### 11.28 2026-10-20 13:32: Root Cause = Counting O(n²) Candidates on the Long Axis Just to Pick Best Axis

- Log: `[PartsOverlap] SAP na=256 nb=256 候选数 X=0 Y=0 Z=0` (group stop point); `CCD平移=446.3µs` (first)/avg 22.3, `CCD重叠=60.9` (first)/avg 72.5/max 825.8, `CCD细化=6476.7`.
- Contradiction explained: X=0 at group stop, but X intervals heavily overlap at sample positions; old code **counted X candidates first** to pick the best axis, burning O(n²) (tens of thousands of pairs) before discovering Y=0.
- Fix: switch 3 axes to **boolean early-out** (`HasAxisOverlap`), order X→Y→Z:
  - X overlap usually returns immediately (cheap); Y=0 finishes in one O(n) pass returning false without counting X;
  - Any axis with zero interval overlap ⇒ guaranteed no 3D overlap;
  - All 3 axes overlap ⇒ X-axis sweep + full AABB;
  - Removed full candidate counting; kept one-shot `X/Y/Z` boolean log.
- Bench: random equivalence/256 special/sweep cost all pass; Debug sweep 256×256 16.7 µs (Release 1.19 µs).
- Gates 11/11 (496/575/6251), mutation 30/30, dual bytes **`4CCDD298…`**; **deployed**.
- Expectation: `CCD重叠` collapses from avg 72.5 µs / max 825.8 µs to a few µs; remaining `CCD细化` is mostly translate (~15 µs×50≈0.75 ms warm). If further reduction needed, next cut is lightweight Min/Max-only CCD list.

### 11.29 2026-10-20 13:42: Still 20 µs/Call After Boolean Early-Out — Added Full-Segment Swept Axis Pre-Check

- 13:41 log: `[PartsOverlap] SAP ... 轴区间重叠 X=False Y=False Z=False` (group stop); `CCD平移` first 888.4/avg 35.2, `CCD重叠` first 41.0/avg 19.3, `CCD细化=5928.7`; 2nd click `CCD细化=1510.3`, `CCD平移=8.6/17.4`, `CCD重叠=20.3/31.2`.
- Breakdown conclusion: boolean early-out cut overlap from avg 72.5 to 19.3–20.3 µs, yet 50 samples still **repeatedly proved the same lateral disjointness**; 20 µs×50 ≈1 ms + ~0.5 ms translate.
- Fix: `SweptAxisEarlyOut` — before entering the sample loop, test B's entire swept interval along `delta` against A once; if any axis (X/Y/Z) is disjoint over the entire sweep ⇒ contact impossible, return group stop directly. `HasSweptAxisOverlap` uses expanded intervals (`min+min(0,d)` / `max+max(0,d)`); B's min-sort order is preserved.
- Added bench `HasSweptAxisOverlap_MatchesBruteForce` (300 random cases vs brute).
- Gates 11/11 (496/**576**/6251), mutation 30/30, dual bytes **`9FB59A25…`**; **deployed**.
- Expectation: compact 256 near-miss Y axis is disjoint over whole sweep ⇒ sample loop never runs, `CCD细化` drops from 1.5 ms to **~0.1 ms** (2 collects + 1 axis pre-check); check log for `[CCD细化] 扫掠轴预检 early-out 轴=Y`.

### 11.30 2026-10-20 13:50: Full-Segment Swept Axis Pre-Check Worked — All 50 Samples Skipped

- Log: `[CCD细化] 扫掠轴预检 early-out 轴=Y nA=256 nB=256 delta=(-99.0,0.0,0.0)`; `[碰撞子段·首次] CCD细化=2341.6µs`.
- **Key evidence**: zero first-seen lines for `CCD平移` or `CCD重叠` in the entire log ⇒ sample loop never ran once; 1.5–6.5 ms of 50-sample/overlap cost completely eliminated.
- 2.34 ms is cold start (JIT + one-shot log), not warm; structurally proven near-miss pays only two 256-part collects + axis pre-check.
- Second click occurred, but 300-step `[碰撞链成本]` window not yet printed (game paused/unadvanced again).
- Unpause ~6 s (do not click) to capture warm window; expect `CCD细化` ~0.1 ms and no `CCD平移/CCD重叠`.
- Deliverable `9FB59A25…` unchanged; gates 11/11 (496/576/6251), mutation 30/30.

### 11.31 2026-10-20 13:52 Warm: `CCD细化` Avg 1207 µs = Cold 2341.6 + Warm **72.4 µs**

- Window: `CCD=2354.7/8916.6`, `CCD细化=1207.0/2341.6`, candidates 4, multi-cell 4. Out of 2 calls to `CCD细化`, max 2341.6 is cold; the other = 2×1207.0 − 2341.6 = **72.4 µs**.
- All subsequent windows: `候选=0`, no CCD, pair loop 1.7–2.3 µs.
- Before vs after: warm 3326–5253 µs (50 samples) → **72.4 µs**, ~**46–73×** faster; 50 samples/overlaps never execute.
- Breakdown of 72.4 µs = two 256-part collects (~25 µs×2) + axis pre-check (~20 µs), a reasonable floor for this near-miss.
- Cold 2.34 ms is one-shot JIT + one-shot log; lower in production with `DebugDetailedCollision=false`. Warmup not done.
- Deliverable `9FB59A25…` unchanged; gates 11/11 (496/576/6251), mutation 30/30. **Item 1 part CCD optimization closed here.**

### 11.32 2026-10-20 13:53–13:54 Closing Correctness Check: All Passed

- **10 km/s adjacent-cell crossing**: `[TOI诊断] prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) n=(1,0,0) vRel=10000 ⇒ 爆炸`; 2 parts destroyed; `CCD细化=0.3µs` (1×1, immediate return), `爆炸` first 3133.4 µs (one-shot JIT).
- **256-part bar**: G265/G266 three times `1/1、1/1、8→0`, position iters 1/1/2, approach velocity 6.0/4.4/4.4, first normal (1,0,0) — matches old baseline item for item.
- **Complex collision 32/32 PASS**: S1–S4 count=1 each; angular momentum rel err 5.95e-19 / 3.43e-16 / 1.28e-7 / 6.20e-7.
- **Multi-part one-click acceptance PASS** (overall PASS; B7 256-part 5/5, B5/B6/batch 3/batch 5 all pass; only UNCHECKED still PFView box visibility visual item).
- **Compact 256 part CCD**: `[CCD细化] 扫掠轴预检 early-out 轴=Y`; 50 samples skipped; warm `CCD细化≈72.4µs` (2×1207.0−2341.6), cold 2341.6 µs is JIT+log.
- Collision chain: 256-part bar `配对循环=83–99µs` (candidates 300); `最深对=66–83µs`; 10 km/s window `CCD=1638.7/3275.6`, `爆炸=3133.4`, `CCD细化=0.3`.
- Only ERROR = vanilla `cof.moretorture` duplicate packageId.
- Deliverable `9FB59A25…` deployed (repo + game dir matching hash); gates 11/11 (496/576/6251), mutation 30/30. **Closed and passed.**

### 11.33 2026-10-20 Merged `origin/master` and Pushed

- Pre-push backup: local branch `backup/collision-perf-20261020-premerge` + tag `premerge-collision-20261020` + `_backups/20261020-1355-碰撞收官-合并前.bundle` (49 MB, untracked).
- Remote `origin/master` had 5 PFView/space-combat AI commits (`8955a37..`); direct push rejected. 9 merge conflicts resolved:
  - `PFView GUI/Scene/MapRelief`: took remote newer version (local multi-part PFView edits kept on backup branch; `ShipModelRenderer` merged separately).
  - `ShipModelRenderer`: remote skin tint + local B3 part poses / B8 wreck color / `PartColorFor` / `skipPartIds`.
  - `Window_Steering`: remote scroll/localized UI + local inertia readout and I-weighted rate limiting; added `PFV_Pilot_RateAxes` zh/en translations.
  - `SteeringController`: remote `SteeringMath` direction/precision + local per-axis I-weighted rate limiting.
  - `SpaceEntityGroup`: `IsCrippled` check + remote `BurnCommandVersion++`.
  - `Pure.Tests.csproj`: union of `InertiaTensor` + `SpaceAI`.
  - DQuaternion vs remote code: explicit `ToQuaternion()` adapters in `EncounterShipFactory`/`FollowCamera`/`Scene`.
- Post-merge gates 11/11 (**813 pure math / 771 game / 6251 port surface**, 207 warnings), mutation 30/30; Release dual bytes = **`A2504E4512ADA3C8…`**.
- Pushed: `origin/master` = **`a3b4cb5`** (merge commit `3e10df2` + handoff doc); local `master` fast-forwarded.
- **Merged deliverable `A2504E45…` deployed** (repo + game dir matching hash, verified); pending in-game smoke test: PFView steering/skin/clouds/radar + collision 32/32/256/10 km/s.

### 11.34 2026-10-21: Merged Build Smoke Test Passed · OBB Narrowphase Missing AABB Pre-Reject (Root Cause of `最深对` 1–2.9 ms Tail Latency)

**A. Merged Build Smoke Test (`A2504E45…`, 00:11–00:13 Same Session) — Passed**

- Multi-part one-click acceptance **12/12 PASS** (invariants 38/38, value criteria 51/51; only UNCHECKED still PFView box visibility visual item).
- Complex collision one-click (00:12:50) **32/32 PASS**, 4/4 groups recorded impacts.
- 256-part bar: three `初始/末接触=1/1、1/1、8→0`, position iters 1/1/2, vRel 6.0/4.4/4.4, first normal `(1,0,0)` — matches baseline item for item.
- 10 km/s adjacent-cell crossing: `[TOI诊断] prevRel=(10000,0,0) curRel=(-10000,0,0) stopRel=(8.1,0,0) ⇒ 爆炸`; `半径=13848m 能量=2.5e10J vRel=10000 损伤Part=2`.
- Only ERROR remains vanilla `cof.moretorture` duplicate packageId. No PFL exceptions in PFView/steering/skin/clouds/radar.
- ⇒ **Merged build (including 9 conflict resolutions) can be signed off.**

**B. New Tail Exposed by Same Log (Before Fix)**

- 54 windows of 256-part bar: `最深对` **avg 73.8 µs** (matches old baseline 66–83), yet **24/54 windows max >1 ms, 13/54 >2 ms, max 2.9 ms**; all spikes landed in `最深对`, while `组缓存/球快筛/扫掠盒` stayed ≤0.2 µs throughout.
- **GC ruled out first**: only 3 `[步耗时·尖峰]` lines in the entire run, all stage-attributable (prefetch table 3,092 / first-hit apply 2,586 (block ①c 1,398) / maneuver apply 2,617), none with "residual≈full step" GC signature; none in tens of thousands of movement steps.

**C. Root Cause (Code Level)**

The **OBB branch** of `ConsiderPartPair` / `TryPartContact` went **straight into 15-axis SAT**, leaving the cheap `AabbOverlap` only in the `else` (unrotated) branch ⇒ every candidate on rotated ships paid SAT. Since SAP emits candidates only along the **sweep axis** (other two axes unchecked), candidate count fluctuates with relative orientation.

`PartAabb.Min/Max` = `center ∓ ProjectedHalfExtents` is the **projected bounding box** of the OBB ⇒ if AABBs are disjoint, OBBs are guaranteed disjoint (SAT complete) ⇒ pre-rejection is **bitwise identical**.

**D. Bench (`CollisionObbPreRejectTests`, Release)**

| Metric | Value |
|---|---|
| SAP candidates vs angle (256×256 bar, parts 40×2.2×40, layer gap 2.2 m) | **493 (0°/90°) → 9,435 (45°)** |
| OBB-SAT unit cost (median same run) | **469–1,109 ns/pair** (varies with tier) |
| Old path cost = candidates × unit cost (45° peak) | **≈ 4.4 ms** |
| With pre-rejection, same geometry | **0.37–0.91 ms** (incl. event sort + traversal); **all** 8,265 candidates rejected by AABB, **0 entered SAT** |
| Oracle cross-check | 200 random poses (deepest pair) + 120 (contact set), depth 1e-12 / coord 1e-9 bitwise identical |
| Count conservation | `rejected + entered SAT == SAP candidate count` |

⇒ Candidate swing with pose is what drives intermittent in-game spikes; 2.9 ms ÷ 0.47–1.1 µs ≈ 2,600–6,200 candidates, same order as clip-box part count in contact pose.

**E. Changes**

- `CombatManager.ConsiderPartPair` / `TryPartContact`: added `AabbOverlap` pre-reject before OBB branch (~6 lines each, with counters).
- `PerfProbe`: added sub-stages `part盒重组` (`ColStagePartBuild`) and `SAP枚举` (`ColStageSap`) — **both nested inside `最深对`, do not double-count**; added counters `SAP对` (total/single max), `OBB粗筛=拒N/进M`, printed at end of `[碰撞链成本]` under `窄相计数:`, cleared per window.
- Tests: `Source/PioneerFramework.Tests/CollisionObbPreRejectTests.cs` (4 tests: random pose cross-checks ×2 / count conservation / candidate-vs-angle bench).
- Mutation: added **M31** (removing pre-reject fails count test).

**F. Gates & Delivery**

- `test-all` **11/11**: 813 pure math / **775 game** (+4) / 6251 port surface / 207 warnings / deterministic Release dual-build identical bytes.
- Mutation **31/31** (M15/M28/M30 hit false CRLF reds, see H).
- Deliverable **`417ED28607E53C9B…`** (2,236,416 B), **deployed** (repo + game dir matching hash, verified).

**G. Pending In-Game (Next Step)**

Click "256-part bar" in same session → check `[碰撞链成本]` `最深对` max (expect 1–2.9 ms → **0.1–0.3 ms**), new `part盒重组`, `SAP枚举`, and `窄相计数：SAP对=… OBB粗筛=拒…/进…` ("rejected" should dominate). Then run complex 32/32, 10 km/s adjacent-cell crossing as usual.

**I. ⚠ Same Day 00:42 In-Game Log: Attribution in C Above Was **Wrong**; Real Culprit Is Part-Box Rebuild**

User 00:40–00:42 session (256-part bar + complex collision one-click):

- **Zero behavior change**: three contacts `1/1、1/1、8→0`, iters 1/1/2, vRel 6.0/4.4/4.4, first normal (1,0,0) — matches baseline; complex collision **32/32 PASS** (S1–S4 angular momentum conservation unchanged).
- **OBB pre-rejection never fired in this scene**: `OBB粗筛` completely absent (=0) in `窄相计数` — because the 256-part bar's parts have **no local rotation** (`UseObb=false`), taking the path that already had AABB coarse check. ⇒ That fix is "valid on bench, unused in this scene," **not** the cause of this tail (still effective for genuinely rotated ships, preventing 9,435 candidates → 4.4 ms).
- **New instrumentation pointed straight at the tail**: `part盒重组` avg **35–45 µs**, **5 of 14 windows spiked to 1.5–2.1 ms**; meanwhile `SAP枚举` was only **38 µs/call** and `SAP对` constant **768/step** (no pose explosion).
- **Root cause**: `EnsurePartBoxes` rebuilt part boxes every epoch (every step) and **unconditionally sorted all 3 axes** — 2 groups × 3 axes × (`double[256]`+`int[256]`) = **18 KB/step pure garbage**, even though axis orders are used only by CCD. GC landed right inside rebuild ⇒ occasional 1.5–2.1 ms ("producing own garbage, eating own pause").
- **Fix (deployed)**: ① **lazy axis ordering** — rebuild only calls `InvalidateAxisOrders()` (set null); `PartsOverlapCore` / `SweptAxisEarlyOut` call `EnsureAxisOrders()` on demand (the latter is essential, otherwise compact 256 near-miss swept-axis pre-check silently disables); ② `BuildAxisOrder` reuses keys scratch buffer and writes three index arrays back into `orderX/Y/Z` (allocates only when too short); ③ `[碰撞链成本]` added **`GC回收=g0/g1/g2 暂停=X.Xms`** (window delta) to verify the GC hypothesis directly.
- Criteria: `CollisionAxisOrderLazyTests` 3 tests (lazy null / updates after geometry change / lazy vs eager bitwise identical); mutation added **M32** (no-oping `InvalidateAxisOrders` fails).
- Gates 11/11 (813 / **778** / 6251), deterministic **`0D6FA96383EC0E28…`**, mutation 9/9 (nine CombatManager checks: M5/M7/M12/M15/M28/M29/M30/M31/M32), **deployed** (repo + game dir matching hash, 2,236,928 B).
- **Pending in-game re-check**: same button → `part盒重组` max should drop from 1.5–2.1 ms to <0.2 ms, and `GC回收` counts/pauses should drop noticeably (if neither drops, spike is not GC; inspect `CollectPartAabbs` slow path next).

**J. ✅ 00:51–00:53 In-Game Re-Verification (`0D6FA963…`): Tail Eliminated, Zero Behavior Change**

| 256-part bar steady-state window | Before (`417ED286…`) | After (`0D6FA963…`) |
|---|---|---|
| `part盒重组` avg | 35–45 µs | **21.7–22.5 µs** |
| `part盒重组` max | **1,499–2,089 µs** (5 of 14 windows) | **104–157 µs** (none >0.3 ms) |
| `最深对` max | 1,544–2,134 µs | **155–165 µs** |
| `船对` avg | 83–90 µs | **66–71 µs** |
| `GC回收` | no reading | **5×gen0 / 300 steps, pause 8.6–9.7 ms/window** (≈0.1% wall clock) |

- Three contacts still `1/1、1/1、8→0`, iters 1/1/2, vRel 6.0/4.4/4.4, first contact coords and normal `(1,0,0)` identical; only ERROR remains vanilla duplicate packageId. **⇒ Lazy axis ordering = 10–13× tail reduction, ~20% avg improvement, zero behavior change.**
- ⚠ **Observation**: collision occurred at t=94 (previous session t=1568); the earliest two windows showed **`SAP枚举` 7.4/7.7 ms single-call spikes**, avg 215/176 µs; from window 3 onward fell to avg 35–41 µs, max ≤126 µs. Classified as **early tier/JIT** (only earliest two windows, warmed later in this session), `[UNVERIFIED]`; if >1 ms `SAP枚举` ever reappears in warm windows, investigate event sort / ArrayPool.
- **Closed**: collision narrowphase tail latency ends here; the only remaining known millisecond-scale item on this track is **rendezvous guidance single-call 9–21 ms** (§4.6, 120 s throttle landed, cache/async not done).

**K. ✅ 2026-10-21: Real Cause of Rendezvous Guidance 9–21 ms = .NET 10 Tiered Compilation (tier0), Not Geometry**

- **Bench disproved "slow geometry"** (new `Source/MechJebLibTest/LadderPlanCostSlowTests.cs`, net48 Release):
  | Geometry | MakePlan | Notes |
  |---|---|---|
  | Co-orbital 90° | 0.24–0.27 ms | Matches old bench |
  | 7000→8100 km | 0.29–0.37 ms | Picks Hohmann; search 0.25–0.30 ms |
  | 7000→12000 km | 0.39 ms | Picks Hohmann |
  | 7500→7700 km | 0.50 ms | Picks **PhasingOrbit** (Hohmann rejected by orbit cap) |
  | Moon 2900→3300 km | 0.41 ms | Same geometry as in-game "Moon Rendezvous · Different Orbit" |
  → **Entire session 0.2–0.5 ms, never sees 9–21 ms**; breakdown: `NextClosestApproachTime` (8×20=160 two-body props) 0.066 ms, Hohmann window search 0.2–0.3 ms.
- **Key difference**: net48 bench has **no tiered compilation**; game runs .NET 10 (Waylith CLR) with **tiered JIT enabled**, and `MakePlan` runs only once every 30–120 s per group ⇒ **can stay stuck at tier0 (unoptimized) forever**.
- **Decisive measurement (net10, new `LadderWarmupCurveTests`)**: in the same process, **first** `MakePlan` = **11.9–15.0 ms**, dropping to median **0.7–0.8 ms** after 24–32 calls; PhasingOrbit branch steady state **2.1–2.4 ms**. Game readings 6.9–9.2 ms fall right in the **tier0 band** ⇒ hypothesis confirmed.
- **Fix (`RendezvousLadder.Warmup(reps)`, `FinalizeInit` calls 32 reps)**: at load time, call both real branches repeatedly on synthetic coplanar circular orbits (Hohmann 7000→8100; PhasingOrbit tries phases until it actually hits that branch), discarding all results without touching state; DevMode prints one line:
  `[阶梯·预热] [Hohmann] 首/中位/末 ms｜[Phasing] 首/中位/末 ms`.
  Same pattern as `CombatManager.WarmupCollisionPaths`. Cost = one-shot ~40–90 ms at load time.
- **Expectation**: `[阶梯·耗时]` (threshold 2 ms) drops from 6.9–9.2 ms to ~0.7–2.4 ms (4–10×); most groups stop logging.
- **✅ 01:04–01:07 in-game re-verification (two rendezvous rounds G2→G1, G4→G3, 3 parts 4000 kg each, co-orbital 30°)**:
  - `[阶梯·预热] [Hohmann] 首 1.51／中位 1.03／末 0.83 ms｜[Phasing] 首 3.27／中位 2.63／末 3.01 ms（选中 PhasingOrbit）`
    — ⚠ in-game **first call was only 1.51 ms** (net10 bench was 11.9–15 ms) ⇒ Waylith CLR tiering/warmup differs from test host, so **in-game gain cannot be credited solely to "tier0→tier1"** (mechanism marked `[partially unverified]`).
  - `[阶梯·耗时]`: **2.2 / 3.3 / 3.1 ms** (was 6.9–9.2) ⇒ **2.8×**.
  - `[交会引导·耗时]` full stage: **7.4 ms (first tick) / 3.5 / 3.4 / 3.0 ms** (was 15.1 / 7.1) ⇒ steady state **2–3×**.
  - Both rounds proceeded normally `PhasingOrbit → Hohmann` (Δv 431.7 / 433.5 m/s), no PFL exceptions; `[Guidance] 已到位但残余相对速度 5.17 m/s 超过一步可给` is existing final-trim behavior, not introduced here.
  - **Residual (logged)**: steady-state **2.2–3.3 ms/call** is true algorithm cost (PhasingOrbit branch most expensive). Only two paths left: ① provably safe early-exit bound on window search (no evidence yet); ② **async/deferred consumption** (existing `ladderPrefetch` + `TryUseLadderPrefetch` fingerprint check can hold "computed last tick, validated and consumed this tick"; structural change, not done).
- **Residual (logged, not taken)**: PhasingOrbit steady-state 2.4 ms comes from finishing Hohmann window search only to discover it exceeds the orbit cap; cutting it requires a non-false-rejecting early-exit bound (§4.6 candidates ①/③), currently no evidence.
- Gates 11/11 (813 / **779** / **6253**), deterministic **`61B7179EF7E07FC8…`** (2,238,976 B) **deployed** (repo + game dir matching hash).

**K2. 2026-10-21 Afternoon: Pinning Down Whether Cold Start Recurs (`0C3481A437C63D5D…`)**

User asked "How do we avoid eating this cold start every time?" Conclusion first: **cold start is paid only once** (already moved to load time); the remaining 2–3 ms is the algorithm itself. Evidence chain:
- Prior in-game warmup curve: `[Hohmann] 首 1.51／中位 1.03／末 0.83` — **first call is not 12 ms** (true cold looks like net10 bench 11.9 ms); real planning 2.2–3.3 ms matches Phasing steady state **2.14–2.35 ms** ⇒ no recurring cold-start signature.
- Two additions so newly hit branches aren't cold either:
  1. Warmup geometry **bound to current body's mu/safe radius** (old version hardcoded Earth values ⇒ Moon periods/prop paths weren't hit): `RendezvousLadder.Warmup(mu, bodyRadius, reps)`, radii at 1.40/1.54/1.62×;
  2. Covers **PhasingOrbit raise / lower** branches (`DeltaVToChangeApoapsis` vs `Periapsis` are distinct code paths). ⚠ **Lowering branch could not be forced into PhasingOrbit** (every tested phase was accepted by Hohmann first) ⇒ uncovered, logged low risk (at most one ~2–3 ms cold start if ever hit, never incorrect).
- Probe: `[阶梯·耗时]` added **`#index`** and **always prints the first 12 calls regardless of duration** (then >2 ms only) — next log directly shows whether first-to-last decays.
- Bench curve (net10, `LadderWarmupCurveTests`, Earth mu/radius): `[Hohmann] 首 0.94／中位 0.80／末 0.64`, `[Phasing抬] 首 2.74／中位 2.14／末 2.35`, `[Phasing压] 0.84 (selected Hohmann, uncovered)`.
- Gates 11/11 (813 / 779 / 6253), deterministic **`0C3481A437C63D5D…`** (2,238,976 B) deployed.

**H. Pitfall (2nd Occurrence, Recorded in Memory)**

Repo stores source as **LF**, while Windows checkout (`core.autocrlf=true`) writes **CRLF** to the working tree ⇒ multi-line `oldText` entries in the mutation manifest (written with LF) match **0 times**, turning M15/M28/M30 into false reds.
- Check: `git ls-files --eol <file>` must show `w/lf`; `CombatManager.cs` showed `w/crlf`.
- Two-layer fix: ① converted that file back to LF; ② `MutationCheck.ps1` normalizes to LF before matching (**restore still uses byte backup**, byte-identical preserved), verified with all 3 passing on a CRLF file.
- ⚠ That `edit` also stripped the **UTF-8 BOM** from `tools/MutationCheck.ps1` (PS 5.1 reads BOM-less files as ANSI ⇒ garbled Chinese comments, parse failure) ⇒ restored. **Always verify BOM after editing `.ps1` files.**

**L. 2026-10-21 Afternoon: Eliminated "Compute Then Discard" Hohmann Search on PhasingOrbit Branch (Analytic Pre-Check Gate, `438C879E…`)**

- **Diagnosis** (new `HohmannSearch_OnPhasingGeometry_ReturnsWhat`): on 7500→7700 km, 90° phase, Hohmann search **successfully converged at 6.21 orbits** (`dt1=56,651 s` / period 9,126 s), then was rejected by "orbits < 5" ⇒ those ~2 ms were **computed then discarded**, not "search failed."
- **Fix**: near-circular coplanar window time has closed-form solution `RendezvousLadder.EstimateHohmannWaitSeconds`:
  `tof = π√((a1+a2)³/(8μ))`, `φ_rel + (n2−n1)·t_b + n2·tof = π (mod 2π)` ⇒ solve for smallest non-negative `t_b`.
  Check **before** the expensive search: `est/period > maxPhasing + 0.5` **AND both orbits e < 0.005** ⇒ build phasing orbit directly, skip search.
- **Safety criteria** (`Source/MechJebLibTest/HohmannAnalyticWindowTests.cs`, 4 tests):
  - 336 circular cases: search accepted 251, analytic skipped 32, **violations 0**; accepted cases analytic vs search **rel err 0%** (same circular model);
  - 192 cases e≤0.005: accepted 134, skipped 16, **violations 0**;
  - **e=0.03 mispredicts** (2 cases: search found windows at 0.00/0.93 orbits, analytic estimated 6.36/14.66) ⇒ hence **e<0.005 applicability gate**; outside gate falls back to search (behavior unchanged);
  - End-to-end: known 6.21-orbit geometry now logs `status=…跳过霍曼搜索`, `MakePlan` median **0.108 ms** (was ~2.0–2.7 ms, **~20×**).
- **Behavioral equivalence**: when skipped, old path would have rejected that distant window anyway ⇒ lands in the same branch (PhasingOrbit); 0 violations on accepted cases ⇒ rung selection unchanged.
- Gates 11/11 (813 / 779 / **6258**), deterministic **`438C879E8DEEDB06…`** (2,241,536 B) **deployed**.
- **Pending in-game**: `07 场景 · 多part` → "Rendezvous · Batch 20 Groups" + `[阶梯·耗时]`; Phasing cases should drop from 2.2–3.3 ms to ~0.1–0.3 ms. **Non-matching geometries still run search** (est in [cap, cap+0.5] or e≥0.005), so both may appear in logs.
- **13:2x first-run conclusion: demo could not verify it**. All 20 pairs were **strictly co-orbital** (same radius, phase offset only) ⇒ `n2−n1=0` ⇒ analytic formula returns NaN by design (co-orbital window is infinite), pre-check does not fire; Hohmann search also aborts instantly via `T_syn > 200×t_Hohmann` guard ⇒ the 0.8–1.3 ms was **160 NCA props + phasing plan** (cheapest path). `跳过霍曼搜索` appeared only once (G32 after burn changed radius, est=28.36 orbits). ⇒ Demo updated to **different radii** (target +200 km, phase 30°+15°·i, `75D1109828ADC9B2…` deployed) so next run systematically exercises it.

**M. 2026-10-21 Afternoon: Closed-Form Hohmann Replaces Search on "Acceptable Window" (Cut 2, `2705A740…`)**

- **Evaluated first** (`Source/MechJebLibTest/HohmannFastPathComparisonTests.cs`, 240 near-circular coplanar cases):
  - **Lambert fast path tested and rejected**: Hohmann is a **180° transfer**, where fixed-time Lambert is near-singular — some phases solved to a **17 km/s** alternate branch (search gave 59.41), median Δv rel diff 5,471%. ⇒ Cannot use Lambert here.
  - **Closed-form Hohmann** (`tof = π√((a1+a2)³/(8μ))`, two tangential burns along local velocity): vs search **Δv rel diff median 0.00% / max 0.01%**, burn time diff **median 1 s / max 10 s**, **never more expensive across all 240 cases**.
- **Wiring** (`RendezvousLadder`, same near-circular gate `e < 0.005` + coplanar):
  - `est > cap + 0.5` ⇒ skip search, build phasing orbit directly (prior batch);
  - **`est < cap − 0.5` ⇒ `TryBuildClosedFormHohmann` closed-form two-burn, skip search**;
  - Boundary band `[cap−0.5, cap+0.5]` ⇒ still run original search (keeps accept/reject decision identical).
- **End-to-end**: `MakePlan` on acceptable Hohmann geometry **0.050 ms** (old search 1.7–2.7 ms, **~34–54×**); `status` includes "霍曼拦截（闭式）".
- **This is a behavior change** (Δv ≤0.01%, burn time ≤10 s diff), pinned by criteria; `e ≥ 0.005` or boundary band stays on original search ⇒ bitwise unchanged there.
- Small gate: MJ side Ladder/Hohmann family **32/32**, net10 side **2/2**; deterministic dual-build **`2705A7404D50A65D…`** (2,242,560 B) **deployed**.
- **Pending in-game**: in the batch 20-group button, "Hohmann accepted" groups should drop from 1.7–2.7 ms to **<0.1 ms** (below log threshold), `status` showing "闭式".

**N. 2026-10-21 Closeout (User: "Leave it here for now, worried about correctness")**

**Where it stops**: analytic pre-check gate + closed-form Hohmann are live and deployed (`2705A7404D50A65D…`); **boundary-band closed form** and **async deferred consumption** are **not wired** (logged as deferred).

**Full gate (closeout run)**: 11/11; 813 pure math / **779 game / 6260 port surface** (+2 = fast-path comparison bench); deterministic dual-build = deployed hash; 207 warnings.

**Correctness criteria established** (for these two changes)
- Scope: analytic formulas used only when `relInc < 0.05°` (existing Hohmann gate) AND **both orbits `e < 0.005`**;
- Three-band rule: `est > cap+0.5` ⇒ skip search; `est < cap−0.5` ⇒ closed form; **boundary band [cap±0.5] still runs original search**;
- Corpus ① (`HohmannAnalyticWindowTests`): 336 circular + 192 e≤0.005, **"search accepted yet analytic skipped" = 0 cases**;
- Corpus ② (`HohmannFastPathComparisonTests`, 240 cases): closed form vs search **Δv median 0.00% / max 0.01%**, burn time **median 1 s / max 10 s**, **240/240 never more expensive**;
- Negative control: **at e=0.03 closed form mispredicts** (2 cases) ⇒ gate is 0.005; anything outside falls back to search.

**Residual risks (listed honestly, uncovered)**
1. Corpus radius ratio reached only **1.35**, mu/bodyRadius used only Earth values; **Moon tier (g ~40× smaller)** not in corpus — unverified whether model error stays <0.5 orbits.
2. `e` near **0.005 boundary** (e.g., 0.0049) not separately oversampled; 0.005–0.05 runs original search (safe).
3. Plans are **no longer bitwise identical** to old build (Δv ≤0.01%, UT ≤10 s); if any frozen acceptance implicitly depended on the old window, only long in-game rendezvous will expose it.
4. Guidance closed-loop behavior near the window under 0.1% time offset not separately observed (physically consistent, unmeasured).

**Rollback paths** (single-point, independent)
- Closed form: remove the `if` branch calling `TryBuildClosedFormHohmann` in `RendezvousLadder` ⇒ back to search;
- Skip search: remove the `estOrbits > maxPhasing + …` `if` ⇒ back to "compute then discard";
- Deliverable rollback: `438C879E…` (pre-check gate only) / `75D11098…` (demo change only) both in git history.

**Optional extra insurance (logged, awaiting trigger)**
- **DevMode shadow compare**: when taking closed form, also run original search and log Δv/UT diff (2× cost, DevMode only) — most direct continuous self-proof, stronger than more corpus tests.
- Boundary-band closed form (further behavior change, not wired).
- Async deferred consumption (structural change, not wired).

**O. 2026-10-21: Backup + ① (Window Search → 1D Phase Root-Finding) Prototype Bench**

- **Backup**: `_backups/20261021-1354-引导闭式化收口-窗口1维求根开工-源码快照/` (948 files / 35.1 MB; DLL `2705A740…`).
- **Prototype** (`Source/MechJebLibTest/HohmannPhaseRootFindPrototypeTests.cs`, measure only, unwired): formulate "Hohmann window" as phase residual `sin(θ(t))` (`θ` = angle between self radius at `t` and target radius at `t+τ`, `τ = π√((r1+r2)³/(8μ))`), coarse scan + bisection, then closed-form two-burn Δv at root. **No Lambert** (180° Hohmann is singular).
- **288 circular corpus results**: root found 288/288; **Δv rel diff median 0.06% / max 0.87% (100% ≤1%)**; **window time diff median 7 s / max 156 s (96% ≤60 s)**.
- ⚠ **Prototype v1 was fooled by atan2 branch cut** (residual `θ−π` wrapped to ±π ⇒ treated branch cut as root, off by 4 orbits); switching to `sin(θ)` + `cos(θ)<0` filter fixed it immediately — note: **always verify residual continuity first for root-finding changes**.
- **Cost note (important)**: 48-point coarse scan + 20 bisections ≈ 270 propagations, **not cheaper than original search**; a real fast path must use **analytic seed (`EstimateHohmannWaitSeconds`) + 3–5 Newton steps** (≈8 evaluations).
- Next step (not done): expand corpus to `e ≤ 0.05`, switch to "analytic seed + Newton," then decide whether to wire.
- Next step (not done): expand corpus to `e ≤ 0.05`, switch to "analytic seed + Newton," then decide whether to wire.

**P. 2026-10-21: Conclusion for ① — Holds for Near-Circular, Fails for Eccentric (Search Is Not Wasted)**

Two bench steps from the previous section (unwired):

1. **Analytic seed + Newton** (`e≈±0.02 / ±0.05` corpus, 144 cases): 144/144 converged to opposite root, avg **12.6 evaluations** (≈38 propagations), yet **Δv rel diff median 16.85% / max 83.68% (only 72% within 1%)**, window diff median **2959 s**.
2. **Scan entire synodic period for lowest-Δv root** (rules out "picking the wrong first root," 144 cases): **Δv median still 16.41% / max 83.68% (71% within 1%)**, window diff 2714 s.

⇒ **Root selection is not the cause**. Reason: **on eccentric geometries the search changes transfer time τ (non-Hohmann, non-tangential), achieving ~17% lower Δv than the "tangential Hohmann family"** (our closed form locks τ to Hohmann half-period and both burns tangential) ⇒ **1D phase root-finding cannot replace eccentric search**; doing so would **burn ~17% (worst 84%) more propellant**.

**Conclusion (logged, evaluated and NOT wired)**:
- ① applies only to **near-circular** orbits (`e` small enough that Δv is window-insensitive, already covered by closed form up to `e<0.005`);
- The 1.7–2.7 ms for `e ∈ [0.005, 0.05)` is **buying real optimization** (cheaper τ), not waste — leave it alone;
- Consistent with MJ keeping search: **eccentric two-impulse has no closed form, only optimization**.

The mathematical space for rendezvous guidance has now been mapped to the bottom: everything closed-form is closed-form (circular–circular window/Δv, skip gate); what remains is either **real optimization** (eccentric τ), **Lambert transcendence** (no closed form), or **structure** (async/prefetch, logged unwired).

---

### 11.37 2026-10-21 Evening: Rendezvous Guidance "Correctness Insurance" (Corpus Extended to Moon/Asteroid · Eccentric Gate Boundary · DevMode Shadow Compare)

**Context**: User 2026-10-21 evening "all in on backend" ⇒ selected the two uncovered corpus risks logged in §11.36-N (① Moon tier not in corpus, ② `e≈0.005` boundary not oversampled), plus the first insurance item from the same section (DevMode shadow compare).

**A. Extract Predicate First (Behavior Unchanged, Only for Boundary Testability)**
`RendezvousLadder.AnalyticGateApplies(selfEcc, targetEcc)`: extracted the two inline `e < 0.005` checks in `MakePlan` into one internal predicate. Verbatim semantics — `0.005` itself **excluded** (strict `<`), `NaN` **excluded** (falls back to search). Only reason to extract: previously boundary values could only be verified by constructing geometry sitting exactly on the line ⇒ effectively untestable.

**B. Corpus (New `Source/MechJebLibTest/HohmannGateCorpusTests.cs`, net48 Bench, 8 Tests)**

| Corpus | Cases | Search Accepted | Analytic Skipped | Violations | Max Orbit Error (Accepted) |
|---|---|---|---|---|---|
| Earth (positive control) | 672 | 492 | 164 | 0 | 0.001 |
| Moon (μ=4.9048695e12, R=1,737.4 km) | 672 | 492 | 164 | 0 | 0.001 |
| Asteroid (μ=1e10, R=300 km) | 672 | 492 | 164 | 0 | 0.001 |
| Eccentric boundary (e∈{0, 0.002, 0.004, 0.0045, 0.0049} pairs) | 288 | 168 | 108 | 0 | 0.069 |

- All three bodies gave **identical counts** ⇒ analytic formula is independent of μ / body radius (scale invariance); handoff risk ① **closed**.
- Boundary max error 0.069 orbits ≪ 0.5-orbit margin ⇒ risk ② (inside gate) **closed**; outside gate runs original search, behavior unchanged.
- Closed form vs search (Moon / Asteroid 240 cases each): Δv rel diff **median 0.00% / max 0.01%**, 240/240 **never more expensive**.
- Moon end-to-end: `1.5R → 1.54R, 90°` ⇒ `跳过霍曼搜索` (6.20 orbits, same family as Earth's 6.21); `1.4R → 1.05R, 30°` ⇒ `闭式`, vs search **Δv 34.218 vs 34.218, burn UT bitwise identical**.

**C. Criterion Lesson (Write Down, Don't Repeat)**
First version copied Earth's **absolute** `burn time diff < 15 s` gate to other bodies ⇒ false red at 20 s on Asteroid. The scale-invariant quantity is relative: 20 s / 11,922 s and Earth's 10 s / 5,730 s are **both 0.11% period**. Changed gate to **< 0.5% period** (log still prints absolute seconds).
⇒ **For any gate measured in seconds, divide by period before changing bodies.**

**D. Production Change: DevMode Shadow Compare**
`SpaceGameComp.ShadowCompareClosedFormHohmann`: when taking closed form, **also runs original search once** and logs one line:
`[引导·影子对照] Gxx Δv 闭式 … / 搜索 …（相对差 …）｜点火 UT 差 …s（…周期）`.
- Only when `Prefs.DevMode`, only when that group's plan actually used "闭式" (next replan 120 s later);
- Call site placed **after** the `[阶梯·耗时]` timing block ⇒ **does not pollute** plan cost readings;
- Log only, never affects decisions; search failure/exception also logs one line.
This implements §11.36-N's "optional extra insurance": **every real plan proves itself**, stronger than more corpus tests.

**E. Mutation & Tooling**
- Added **M33**: relaxing `<` to `<=` in `AnalyticGateApplies` ⇒ boundary test must fail. Single-check self-proof: `PASS: 变异被 1 条测试抓到` + byte-identical restore.
- `MutationCheck.ps1` added optional **`project`** field (default still `Source/PioneerFramework.Tests`): pure benches live in net48 `MechJebLibTest`; omitting it runs the wrong project with "no test matched filter" (hit on first run; easily misread as "mutation survived").
- ⚠ Confirmed a second time: `edit` strips UTF-8 BOM from `.ps1` ⇒ must restore after editing (restored and verified here).

**F. Gates & Delivery**
- `test-all` **11/11**: **813 pure math / 779 game / 6271 port surface** (+8 = 8 corpus tests) / Debug unique warnings **207** (Release raw count 208; rebuilding with this batch temporarily reverted still gave 208 ⇒ **0 new warnings**).
- Deterministic dual-build **`C4A904E5F932F66D…`** (2,243,584 B) = repo = game dir, **deployed** (23:0x, verified game not running before deploy).
- Full mutation suite still **32/32** (run at closeout); new M33 only ran single-check self-proof — next committer should run full 33.

**G. Pending In-Game (Single Run Request, Respecting "Don't Use User as Test Harness")**
Under DevMode, run "Rendezvous · Batch 20 Groups" or any different-radius rendezvous; log should show `[引导·影子对照]` lines.
Expect: Δv rel diff ≤0.01%, burn UT diff ≤0.11% period. If >0.1% Δv divergence appears, closed form and search diverged on that geometry ⇒ check rollback paths below before widening the boundary band.

**H. Residual (Honest)**
- §11.36-N risk ③ (plan no longer bitwise identical to old build): now **every plan emits shadow readings**, though "long in-game rendezvous impact" remains unobserved;
- Risk ④ (closed-loop guidance under 0.1% time offset) still untested — requires long rendezvous, outside bench scope;
- Asteroid tier is only scale-invariance corroboration (no such body in-game); real second tier is Moon.

**Rollback paths (independent)**
- Shadow compare: delete the two lines calling `ShadowCompareClosedFormHohmann(...)` in `SpaceGameComp` (leaving unused method is harmless) ⇒ no probe;
- Predicate: replace `AnalyticGateApplies(...)` back with two inline comparisons ⇒ verbatim same behavior as `2705A740…`;
- Corpus / M33: new file and manifest entry can be deleted independently, zero production impact;
- Deliverable rollback: `2705A740…` (before this batch) is in git history and `_backups/20261021-1354-…`.

---

### 11.38 2026-10-21 23:4x: User Order "No Added Performance Cost" → Shadow Compare Default Off

**Exact quote**: "I do not allow adding performance cost anymore." (after reading the in-game shadow readings from §11.37-G)

**Two paths voided by this rule** (both add compute to fix 143 s, rejected):
1. Tightening closed-form Hohmann eccentric gate from 0.005 to 1e-3 ⇒ falls back to search, **+1.7–2.7 ms/call**;
2. Solving closed-form window on true orbit (analytic seed + Newton) ⇒ **+~8 propagations** per plan.

**Disposition of 143 s = accept and record** (zero cost): inherent error of the analytic model as `e→0.005` (`δt = δφ/|Δn|`, δφ≈2e); the skip gate's 0.5-orbit margin guarantees **decision safety**, not burn-time precision; guidance (120 s replan + terminal law) absorbs it — in-game G18 converged from 11.28e6 m to 5.70e6 m, entire fleet finished normally at 18–35 km / 8–19 m/s.

**Shadow compare switched to default off** (the only self-inflicted runtime cost in this batch, measured 5 triggers × ≈2 ms in 4 minutes):
- New toggle `SpaceGameComp.DebugShadowCompareClosedForm` (**default false**), toggled in Debug menu "PFL 测试 → 80 调试日志 → 闭式霍曼·影子对照";
- Call-site condition checks the flag **first** ⇒ when off, each plan reads one `static bool`, zero cost;
- Method body, log format, placement (after timing block) unchanged.

**Zero-cost option (logged only, unscheduled)**: equation-of-center correction `ν − M ≈ 2e·sin M` (optional +`1.25e²·sin 2M`) switching analytic phase from mean to true anomaly — 3–4 extra `sin/cos` per plan, **zero extra propagations**, expected to eat most of the 143 s. Test on corpus bench first; do not wire directly.

**Small gate (this build)**: game integration **779/779** pass · deterministic dual-build **`E3598DA7…`** (2,244,096 B) identical bytes · deliverable check passed · 208 warnings (same as prior, no new) · **deployed** (repo = game dir matching hash, verified game not running before deploy).
Note: full 11/11 still refers to prior build `C4A904E5…`; this build modified only `SpaceGameComp` and debug menu (pure math / port surface untouched) ⇒ small-gate protocol ran affected module.

**Memory**: `AgentMemory/no-perf-cost-increase.md` (red line) + one line in `MEMORY.md` discipline.

**Full mutation suite (finished 2026-10-21 23:4x–00:1x)**: **33/33 all pass** — every check "must fail when mutated, restore byte-identical" (M1–M33, including new M33). Criteria self-proof complete.

---

### 11.39 2026-10-21 Late Night: Repair R1/R2 Landed (First Cut of Mechanism Gap Phase 1)

**Correcting one misleading old conclusion first**: `AgentMemory/pfl-mechanism-gaps-audit.md` (2026-09-14) said "sensors/threats/jamming are all zero" — **outdated**. Threat encounters (`Encounters.xml` `<IncidentDef>PF_SpaceFleetEncounter` + 3 ship templates), enemy AI (`SpaceAI/`, 20 files), and electronic warfare are all already implemented. Only **four** remain at zero: crew/life support · repair/salvage · research · economy.
Plan = `DesignNotes/机制缺口-第一阶段开工方案-20261021.md` (recommended: repair/salvage → crew · research · economy).

**User order (same day)**: "Drop the logging stuff; we're shipping a logless release build anyway."
⇒ The 108 ms pause backlog item is **shelved**; release build = logless build; diagnostic logs must henceforth be **cleanly strippable** and never drive state (memory `release-build-no-log.md`).

**Scope of this cut (R1/R2, additive, zero tick wiring)**
- `SpacePart.MaxHp = 100f` constant (same source as initial `hp`, zero save bytes);
- `SpacePart.Repair(float amount)`: `isDestroyed` ⇒ **rejected** (true destruction is terminal; repair ≠ resurrection), `amount<=0`/full HP ⇒ early return, otherwise clamps to `MaxHp` + component callback `OnRepaired(actual)` + `InvalidateStats`, returns actual HP restored;
- `PartComponentData.OnRepaired(float)` virtual callback (symmetric with `OnDamaged/OnDestroyed`);
- Criteria `Source/PioneerFramework.Tests/PartRepairTests.cs` 4 tests: restore+notify / **destroyed part rejected** / clamp at max with no notify / triggers `InvalidateStats`;
- Mutation **M34** (removing `isDestroyed` early return fails rejection test), single-check self-proof PASS.

**Cost**: runs only when called (event/player command), **0 per step**; complies with "no added performance cost."

**Gates**: Release **208 warnings / 0 errors** (same as prior) · game integration **783/783** (+4) · deterministic **`842D7A9B…`** (2,244,096 B) · deliverable check passed · **deployed** (repo = game dir matching hash).

**Next step (pending decision)**: R3 salvage (turn destroyed parts into recoverable items, settled at destruction time, never scanned per step) · player entry (debug button first) · or start the larger crew/life-support track.
