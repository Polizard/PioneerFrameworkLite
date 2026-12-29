> [English Translation](#english-translation)

# 性能审查与优化待办（2026-09-09）

> 审查范围：`Source/` 全部 160 个 C# 文件（约 4.2 万行），重点为每物理步热路径
> （SpaceGameComp / CombatManager / CombatGrid / MissileGuidanceCore / AVM）、
> 每 tick 地图组件、以及每帧 UI（世界视图 / PFView 主页签）。
> 两轮审查：
> **① 语句级**——定位每 tick/每帧入口 → 逐个通读热路径实现 → 全库 grep 分配型 LINQ /
> 每步容器分配 / GetComponent / 字符串 / 反射等反模式（第 1-14 条）；
> **② 算法/设计级**——成本随什么变量增长、当前规模是否构成问题、规模化演进路线
> （第 15-23 条，含需玩法拍板的取舍项）。
> **两轮均只审查未改动代码。** 行号为 2026-09-09 快照，后续提交可能漂移，以方法名为准。

## 施工进度（2026-09-10）

**已完成**：第 1、2、3、4、5、14、15、16、19 条——即"语句级"全部高优先级 + 第 15/16/19 条算法级。
编译 0 错误（警告 570 → 565，无新增）；纯测试 43/43、集成测试 80/80 绿；
已按 CONTRIBUTING 用 `tools/rebuild-dll.ps1` 重建 `1.6/Assemblies/PioneerFrameworkLite.dll`
并 `check-committed-dll.ps1` 校验一致。

实现口径与原计划的两处偏差（均为加强，非削弱）：

- **第 1 条**：失效判据改为「实体集版本 ⊕ 各推进实体 `PropulsionVersion`」指纹，在既有实体计数
  循环里顺带算出，而非在 `AddEntity`/`RemoveEntity` 处回调置脏。好处是连"运行期 `AddPropulsion`
  注入推进"（LaunchService 火箭注入）与"实体已销毁但未出组"也一并覆盖，不存在漏置脏的调用点。
  新增 `SpaceEntityGroup.entitySetVersion`、`SpaceEntity.PropulsionVersion`、
  `Base/Core/GameComponentRef.cs`（第 5 条的通用组件引用缓存，带 Game 身份校验，跨局自动失效）。
- **第 15 条**：cube 半边长取 **R 本身**，不加原 100km 球筛余量——部件世界位必落在本船注册 AABB 内
  （`GetWorldAabb` 遍历全部 part），而网格注册覆盖 AABB 的全部格，故 `cube(R)` 已是精确保守超集；
  细网格 20km/格 ⇒ R≈1.5km 时只需 1~8 格（原实现是全场组扫描 + 100km 球筛，比它还慢）。
  帧号由新增的 `CombatGrid.ResolveFrameId` 提供（与 `AddShip` 注册同源），避免直接用
  `SpaceGameComp.ResolveReferenceFrameId` 在 CelestialBodyManager 缺失时返回 -1 导致注册/查询错位。
  三个调用点（碰撞爆炸 / 弹头命中 / 导弹自毁）分别取 `a.CelestialBodyId`、`proj.systemBodyId`、
  `missileGroup.CelestialBodyId`。

**首轮游戏内实测（2026-09-10，从 Player.log 挖出的证据）**：

- ✅ **第 15 条实测通过**（这是"改网格会不会漏伤"的直接答案）：
  `[爆炸网格] AoE损伤 frame=1 R=1500m 立方体覆盖格数≤8 网格候选=18` +
  `[爆炸影子] 旧扫候选=40 仅旧扫有=22 漏伤=0 ✓`——网格只查 ≤8 格、18 个候选；旧算法因 100km 余量会看 40 个
  （多出的 22 个实际无部件在半径内）。**漏伤 0**，且 `[弹头命中] ... AoE R=1500m damaged=1` 证明伤害正常结算。
- ✅ **第 5 条实测正常**：`组件缓存 命中=9 实查=3 换局=3 影子=6 不一致=0`。
- ⚠️ **探针误报已修**：首轮出现 10 条红字 `每步scratch 容器身份变化：list=True array=False`。
  查清是**合法扩容**（组数增长）被我当成了不变式破坏——现在扩容记 `扩容=N`（信息量），
  只有"容量够却仍重新分配"才判失效。
- ⚠️ **优化退化已修**：同一条红字暴露了真问题——`physicsResultsScratch` 原来按**精确尺寸**扩容，
  于是组数每涨一个（弹群解离出 7 组、后续场景不断加船）就重分配一次。改为**翻倍留余量**。
- ⚠️ **验收器阶段判据已修**：首轮卡在 1/5 不出结论。原因是我把 ⑯（逆四元数）写进了弹群阶段的判据，
  而 ⑯ 只在**射弹/激光命中几何**里调用，导弹场景根本不走这条路径 → 判据永不可满足。
  现改为各阶段只要求该场景**真能走到**的计数，并加了每 600 tick 的"进行中"进度日志
  （此前运行期抑制了探针周期汇总，导致不跑完就什么都看不到）。

**首次完整跑完的一键验收（2026-09-10，5/5 阶段覆盖）**：

```
PASS ⑮ 弹群命中 → 弹头 AoE 走细网格 +2 次
PASS ① 合并态弹群（多实体组 N=8）群级燃烧走聚合器缓存 reused+1
PASS ⑤⑯ 对射：组件缓存命中+212，命中几何走逆四元数缓存 +12
PASS ②④ 接触解算 +1 次
PASS ②③ 燃烧路径走到组级 scratch 复用检查 +11 次
覆盖度 5/5 ✓   生效证据：①聚合器 reused=153 / rebuilt=1；⑤组件缓存 命中=122229 / 实查=6；
⑯逆四元数 命中=4101 / 未命中=10158；⑮网格=4 vs 旧扫=94 仅旧扫有=90 漏伤=0
```

- ⑮再一次 `漏伤=0` ✓；① 的 `reused=153 / rebuilt=1` 证明缓存真的命中而不是退化成每次重建 ✓；
  ⑤ `命中=122229 / 实查=6` 说明组件表线性扫描被省掉 12 万次 ✓。
- ⑯ 命中 4101 / 未命中 10158：命中数是净省下的四元数逆运算次数（每次命中省一次），真实收益比计划估计保守
  （同一实体同一 tick 内通常只被查 1~2 次），但恒为正、且影子校验证明不陈旧。
- ⚠️ 该轮总判定被判 FAIL，唯一失败项是 `④待检查集合填而未消费：928 次`——**探针判据写反了**：
  每步顺序是「查遗留 → 清空 → 填充 → 消费」，检查点看到的是上一步的项而它已被消费，
  非零遗留是正常稳态（928/929 步有遗留，正好对应 929 次物理步）。已改为校验真正有意义的那条：
  **消费数 ≤ 本步结果数**（能抓到"清空失效/残留陈旧 id 被重复消费"）。

**第二批：6-13 条（2026-09-10）**

已完成 **第 7、8、10、12、13 条 + 第 11 条的两处**（编译 0 错误、警告 565 无新增；纯 45/45、集成 80/80；DLL 已重建校验）：

- **第 7 条**：`GetGroupWeapons` 未注册时返回共享 `EmptyWeaponList`（此前每步每组 new 一个空 List 再扔）。两个调用方
  （TargetingSystem 索引 / PFView 读 Count）已核实**只读**——共享实例契约写在字段注释里。
- **第 8 条**：`CelestialBodyManager.GetBodyWorldPosition/GetBodyWorldVelocity` 按 `(bodyId, tick)` 记忆化。
  它是纯函数（递归父链 + 每级 Cos/Sin），而热消费方是弹道"每弹每步 × 每个引力源"（`ComputeProjectileGravity`）。
  探针加了命中/未命中计数。
- **第 10 条**：`recA/recB` 移到扫掠判定之后——`if (!sweptHit) continue` 早退时每对省 2 次 `GetRecord`。
  已核实 `pairHasMissile` 只在早退之后使用（原计划担心的依赖不成立），调试日志用的是 `a.GroupId/b.GroupId` 而非 recA/recB。
- **第 11 条（两处）**：世界视图 `GetAllGroups().ToList()` → 直接遍历字典视图；选中组**非圆轨**路径按「组 id + pos + vel」记忆化。
  **圆轨路径刻意不缓存**：其采样点数随相机高度变化，缓存会把缩放分辨率冻死。
- **第 12 条**：PFView `GetLocalSystemBodyIds` 按所属天体 id 记忆化；三处内联 `{currentSystemBodyId}+卫星` 合并为
  `GetCurrentSystemBodyIds`（同样记忆化）。天体/卫星开局后不可变 ⇒ 按 id 记忆化是**精确**的，不是近似。
- **第 13 条**：`CelestialBodyLayerManager` 的注册/填充失败路径限频（前 120 次每帧 ≈2s，之后每 600 tick 一次，且只警告一次）。
  此前若某存档永不注册成功，就是每帧反射 + 多条日志刷屏。这条本质是**健壮性**修复，不是性能。

**按玩法决策跳过**：第 6 条（`TickAttack` 重复查询）——它动 `GroupRadius`/导弹制导那条链，而**自动索敌之后要大改**，
现在优化会白做（2026-09-10 用户决定）。
**仍挂账**：第 9 条（`TickDifferenceSync` O(T²)）——成本只在单图储罐数很大（T≈100+）时显现，且是本批里唯一
需要额外维护"注册/销毁失效状态"的，风险/收益比最差。

**游戏内验证结果（2026-09-10 完整一轮，总判定 PASS）**：

```
硬指标（不变式）：全部为 0 ✓    覆盖度 5/5 ✓    零 [性能探针][不一致]
①聚合器 reused=174 / rebuilt=1；⑤组件缓存 命中=88457 / 实查=6；⑯逆四元数 命中=894 / 未命中=159
⑮爆炸网格=2 vs 旧扫=82，漏伤=0；②物理步校验=810、扩宕=4、陈旧尾跳过=661
⑩扫掠早退省下 GetRecord=402280 次   ← 这批里最大的实测收益
⑧天体位置记忆化 命中=1106 / 未命中=33（97% 命中率，省掉递归父链 + 每级 Cos/Sin）
⑦共享空武器表命中=0               ← 见下
```

- **第 10 条是这批的真正赢家**：单轮省下 40 万次字典查找，且是纯顺序调整、零语义风险。
- **第 8 条**命中率 97%（天体位置是同 tick 内的重复查询，符合预期），收益=省下的三角函数链。
- ⚠️ **第 7 条实测 0 次命中**：全程 `[锁定]` 日志 0 条 ⇒ `TargetingSystem` 在这几个场景里从未锁定目标，
  而 `GetGroupWeapons` 的空分支只有那条链会走到。故该修复**正确但实测收益为 0**——属"顺手消除理论分配"，
  不要当成已量化的优化。若将来 `TargetingSystem` 真正参与战斗（M4 后），再回来量。
- 第 11/12/13 条是 UI/健壮性改动，无游戏内探针，证据在代码层（13 条若触发会少掉每帧反射 + 日志刷屏）。

**尚未做**：第 17/18 条（降频类）、第 20②③/21/22/23 条（挂账项）。

⚠️ **未做游戏内回归**：第 1、4、15、16 条动了战斗/推进语义，仍需按本文末的回归要求跑
撞击测试（1.5km N=1）、弹群齐射→解离 N=8、炮塔对射三类场景，确认命中链与日志口径不变。
——**已备好验收探针，照下节跑即可**。

## 验收探针（2026-09-10）

**自动部分 = 一条命令**：

```powershell
powershell -ExecutionPolicy Bypass -File tools/test-all.ps1
```

镜像 CI 全流程 8 步：Debug 构建（报警告数）→ 纯数学测试 → 游戏集成测试 → Def/XML 校验 →
已提交资源存在性 → Release 确定性构建（两次构建字节一致）→ 重建已提交 DLL → 校验 DLL 与新构建一致。
全绿退出码 0，任一步 `[FAIL]` 即返回 1。可选：`-SkipConfig`、`-SkipDeterminism`、`-NoDllRebuild`、
`-WarningDiff`（额外用 HEAD 临时 worktree 比对警告类别，确认没引入新警告）。耗时约 20 秒。

> ✅ 脚本把 DLL 重建与校验放在**最后**，以确保结束时是"测试通过 + DLL 正确"的一致状态。
> （**2026-09-14 起**主工程 `OutputPath` 已按配置分离：Release → `1.6/Assemblies/`、Debug → 项目内 `bin/`，
> 故"任何 Debug 构建（含 `dotnet test`）都会覆盖已提交 DLL"这个老坑已从结构上消除；
> 跳过这些步骤时脚本会标 WARN 而非 PASS，且 CI 已改为调用 `tools/` 下同一套脚本。）

### 游戏内一键验收（推荐）

入口：**dev mode → Debug 菜单（顶部工具栏）→「PFL 测试」页签 →「一键验收」**
（2026-09-10 入口规范化：原先要建 PF 调试台建筑再用 Gizmo 开面板，现在收进游戏自带 Debug 菜单）。
点下去之后不用管；想提前停就点同页签的「**中止验收（立即打印结论与计数）**」。
日志里每 600 tick 会打一行进度（含累计计数），所以中途关游戏也能看到数据。

**不想等满 5 阶段？随时点「■ 中止验收」——它会立即打印结论与全部计数**（保留已跑到的证据）。
尤其阶段 4（无Map碰撞）要等三条船从 200m 以 25~30 m/s 漂到接触，约需 1 分钟；阶段进度行每 600 tick
打印一次并带**累计计数**，所以即使直接关游戏也能从日志看到各条是否真被走到。

它会：开探针（影子校验全开、计数清零）→ 切 1x → 依次自动部署 5 个场景 → 每阶段用"计数增量"确认该条
**真的走到了**（否则记"未覆盖"，**不算通过**——没有证据的通过等于没测）→ 最后在日志打印
`[验收] ═══════════ 性能优化验收结论 ═══════════` 区块（含硬指标、覆盖度、生效证据、完整探针汇总）。

| 阶段 | 场景 | 判据（增量 > 0 才算覆盖） | 覆盖条目 |
|---|---|---|---|
| 1/5 | 弹群齐射→解离 N=8 | ⑮爆炸网格查询（导弹命中必然触发弹头 AoE） | 15、2、3 |
| 2/5 | **合并态弹群燃烧**（场景生成后**同一 tick 内**下 Loiter 覆盖场景自带的 Attack + 排 ΔV=10 切向机动） | ①聚合器 reused（8 实体组群级燃烧） | 1 |
| 3/5 | 炮塔对射 | ⑤组件缓存命中 + ⑯逆四元数命中 | 5、14、16 |
| 4/5 | 无Map碰撞 | 接触解算次数（碰撞链真的解算到接触） | 2、4 |
| 5/5 | 主推轴向+RCS 燃烧 | ③组级燃烧切片 scratch 复用检查 | 1、2、3 |

> 第 2 阶段为什么要"下 Loiter"：聚合器缓存只在**多实体组燃烧/攻击**时被查（碰撞质量口径不走它），
> 而弹群一旦进入 homing 100km 就会在**下一个物理步**解离——合并期只剩几 tick，手动根本来不及干预。
> 所以验收器在同一 tick 内用 Loiter 覆盖场景自带的 Attack 保住合并态，再给这个 8 实体组排一次小机动，
> 让群级燃烧必然查 `GetGroupPropulsionSource(n=8)`。找不到合并态登记时会记"未覆盖"，不会误报通过。

结论三种：**PASS**（硬指标全 0 且 5/5 覆盖）／**PARTIAL**（硬指标全 0 但有阶段超时未取到证据，
通常是场景还没打完，重跑即可）／**FAIL**（有硬指标非 0，即探针报过 `[不一致]` 红字）。
每阶段上限约 90 秒（1x），取到证据立即进下一阶段，全程通常 2~5 分钟。
⑲Gooding 不在游戏内触发退化几何（那需要 NaN/极端几何输入），由纯测试强制覆盖：
`GoodingTests` 180 组几何扫描确认上限不误杀 + NaN 必抛不挂死。

### 手动模式（想自己控制节奏时）

**开关**（2026-09-10 起入口已迁移）：dev mode → **Debug 菜单 →「PFL 测试」页签 →「性能优化验收探针」复选框**。
（旧入口：Debug 组件 Gizmo / PF 调试台建筑 / Window_DebugHub ——均已弃用删除；建筑 Def 仅存档兼容。）
开启即清零计数，
之后每 300 tick 打印一行 `[性能探针]` 汇总；再点一次关闭。探针代码在 Release DLL 中同样存在、
默认关闭，所以游戏内直接用已提交的 DLL 即可验收。

**原理**：不靠"看着像对"，而是**影子校验**——走缓存/复用路径的同时，用**旧的未缓存算法**再算一遍、
逐字段比对，不一致立即 `[性能探针][不一致][…]` **红字**（前 10 次全打，之后每 100 次一条）。
因此判据极简：**没有红字 + 汇总里那些计数为 0 = 通过**。

**演练顺序**（各条改动对应的场景）：

| 步骤 | 场景 | 覆盖条目 |
|---|---|---|
| ① | 弹群齐射 → 终末解离 N=8 → 命中/被拦截 | 1、2、3、16（多实体组聚合器 / 每步 scratch / 命中几何逆四元数） |
| ② | 炮塔对射（含贯穿弹、大目标群） | 5、15、16（组件缓存 / 爆炸走网格 / 激光命中几何） |
| ③ | 撞击测试（1.5km N=1）+ 导弹自毁引爆 | 4、15（待销毁集合 / AoE 走网格） |
| ④ | 机动规划器算一次交会（顺带试退化几何：共面、极扁轨道） | 19（Gooding 迭代上限；另可在纯测试里跑） |
| ⑤ | 建造导弹发射器并打一轮 | 14（每建筑每 tick 的组件查找） |

**判据：汇总行里这些必须全 0**

- ①`无变更重建`、①`影子不一致` —— 缓存没陈旧
- ②`身份变化`、③`切片共用`、③`别名错`、④`重复销毁` —— 复用没串味
- ⑤`不一致` —— 组件引用没失配
- ⑮`漏伤` —— 爆炸走网格没漏掉该受伤的船
- ⑯`不一致` —— 逆四元数缓存没陈旧
- ⑲`迭代上限命中` —— Gooding 没有触发硬上限（正常输入应恒为 0）

**可以不为 0（正常，属信息量，用来确认优化真的生效）**

- ②`陈旧尾跳过`：复用数组尾部留下的上一步结果槽（正因如此才改成按 Count 上界遍历）
- ④`待销毁遗留`：上一步在该集合里留下的项数（>0 即证明字段复用生效）
- ⑮`仅旧扫有`：旧实现 100km 球筛余量带来的保守差异——这些组实际**没有**部件在半径内
- `待检查遗留`：groupsToCheck 上一步遗留项数

**确认"优化确实生效"（而不是退化成每次都重建）**

- ①`reused` 应远大于 `rebuilt(...)`；`无变更重建` 恒为 0 说明指纹判据稳定
- ⑯`命中` 应远大于 `未命中`（战斗期每弹每实体各一次 → 命中数应快速上涨）
- ⑤`命中` 持续增长 = 每步/每事件都在省组件表线性扫描；`实查` 应只在首帧或换局后出现
- ⑮`网格候选` 应明显小于 `旧扫候选`（R≈1.5km 时立方体只覆盖 1~8 格）

**第 19 条已有自动化护栏（无需手动跑）**：`PioneerFramework.Pure.Tests/GoodingTests.cs` 新增两条，
`dotnet test` 即验：
- `TlambSeries_StaysWithinIterationCap_AcrossGeometrySweep`——180 组几何（6 个飞行时间 × 5×5 半径 × 2 方向）
  扫描，要求"确实进了 TLAMB 级数路径"+"一次都不触顶"+"实测最大迭代 < 上限 200"（上限过低会误杀正常解）。
- `Solve_NaNGarbageInput_TerminatesWithException`——**已验证上限分支是承重的**：`tof=NaN` 会真的走到级数
  循环并触顶（测试断言 `DebugSeriesCapHits` 递增后才通过）。换言之，**没有这个上限，`NaN != NaN` 恒真 →
  死循环挂死 UI 线程**，这就是第 19 条要防的原始缺陷，现在有可复现的回归用例了。

**探针自身的已知边界（读数字时要记得）**

- 探针开启时有额外开销（影子校验会重跑旧算法、建字典与字符串），**只在验收时开**；长时间开着建议
  点一次关再开以重置内部字典（`destroyedSeen`/`sliceBuffer` 会随销毁过的组缓慢增长）。
- ⑮影子校验的逐部件距离用**实时位置**（与新旧两版同口径），所以它测的正是"候选枚举本身会不会漏"。
- 第 15 条弹头路径（`UpdateProjectiles`）跑在 `SyncAllShipsToGrid` **之前**，网格是上一步快照；
  这一"一步延迟"是否造成实际漏伤，就是 ⑮`漏伤` 计数的直接度量（预期为 0，若不为 0 则需要把
  网格同步提到射弹更新之前，或给弹头路径加一步位移余量）。

## 总体结论

性能基础良好：细网格碰撞、圆轨解析、AABB 均有缓存体系；日志全面门控限频；
性能探针 `#if DEBUG` 隔离；无 LINQ 热循环、无热路径字符串拼接。

- **语句级**：剩余优化空间集中在**每物理步（每 2 tick）的小对象分配**与
  **GetComponent 重复查找**上，属"单次便宜 × 高频 = 稳定 GC 压力"类型。
  第 1/2/4 条收益最大、改动局部、且有现成 scratch/缓存模式可照搬。
- **算法级**：当前所有成本良性（8 枚弹群在 Combat 档下每秒几百对碰撞快筛、
  几十次制导纯函数，离瓶颈很远）。现在就值得做的只有 3 条增量（15/16/17，
  均为现有架构的自然延伸）；第 20-23 条是规模化（弹雨 N≥32、多 volley 空战、
  Fast 档掉帧）才咬人的**挂账项**，先记录演进路线、等触发条件出现再动。

---

## 高优先级：每物理步热路径

### 1. `GetGroupPropulsionSource` 每次调用现建聚合器 ⭐ 建议首个处理

- **位置**：`SpaceGameComp.cs:2479`（`new GroupPropulsionAggregator(group, this)`）
- **问题**：多实体组（合并弹群 / 多实体船）每次调用都新建聚合器；新实例首次访问
  `Networks` 必然触发 `BuildNetworks()`（`GroupPropulsionAggregator.cs:44`，
  双重循环 + 列表分配）。
- **调用频率**：
  - 每个燃烧组每步 1 次：`ComputeGroupPhysics`，`SpaceGameComp.cs:738`
  - 主线程**每个工质切片再 1 次**：`ConsumeGroupPropellant`（`SpaceGameComp.cs:2428`），
    由 `UpdateAllMovements` 逐切片调用（`SpaceGameComp.cs:1307`）
  - 每枚导弹每步 1 次：`TickAttack` 燃尽预检（`AutonomousVehicleManager.cs:630`）
  - 燃尽评估 `EffectiveVe`（`SpaceGameComp.cs:1319`，低频）
- **量级**：N=8 弹群齐射时每秒数百次分配 + 网络重建。
- **方向**：聚合器实例缓存到 group 字段，实体增删（`AddEntity`/`RemoveEntity`）时置脏
  ——聚合器已有 `dirty` 模式，语义可直接衔接。注释中"每次现建"是为并行只读安全，
  缓存后需保证物理并行区只读 Networks（现纪律已如此，`SpaceGameComp.cs:2463` 注释）。
- **风险**：中低。需确认并行区不会写聚合器内部状态。

### 2. `UpdateAllMovements` 每步固定容器分配

- **位置**：`SpaceGameComp.cs:1262`（`new List<SpaceEntityGroup>(groups.Count)`）、
  `:1269`（`new GroupPhysicsResult[]`）、`:1284`（`new List<int>()`）
- **问题**：每物理步新建三个容器。PERF-5 已做并行降级（<32 组走顺序循环），
  但顺序路径的 buffer 仍每步新建。
- **方向**：字段级 scratch 复用（保留容量，每步 `Clear()`）。
- **风险**：低。

### 3. 每燃烧组每步 `new List<ThrustSlice>`

- **位置**：`SpaceGameComp.cs:741`（`ComputeGroupPhysics`，物理区）、
  `SpaceGameComp.cs:1154`（`ApplySteering`）
- **问题**：slice 列表只在本步消费（`:1301-1311` 逐切片扣料），却每步新建。
- **方向**：group 级复用或由调用方传入缓冲。注意并行区各 group 独占一份即可
  （`GroupPhysicsResult.ActiveSlices` 引用传递，主线程消费后无需保留）。
- **风险**：低。

### 4. `CheckShipCollisions` 每步 `new HashSet<int>` ⭐ 顺手修

- **位置**：`CombatManager.cs:693`（`destroyedMissiles`）
- **问题**：即使场上没有导弹，每物理步也分配一个空 HashSet。
- **方向**：照搬同文件已有先例 `pairScratch`（`CombatManager.cs:26`）——
  字段级复用，步首 `Clear()`。
- **风险**：极低。

### 5. GetComponent 重复查找遍布每步路径

RimWorld 的 `GetComponent<T>` 是组件表线性扫描。组件在游戏生命周期内不增减，
应缓存为字段（懒初始化，`LoadedGame` 后刷新）。

| 调用点 | 频率 |
|---|---|
| `CombatManager.cs:387` `CheckProjectileCollision` → `GetCombatGrid()` | 每弹每步 |
| `CombatManager.cs:443` `CheckSegmentGroupHit` → `GetSpaceGameComp()` | 每候选组每步 |
| `CombatGrid.cs:113` `GetFrameId` → `GetComponent<CelestialBodyManager>` | 每船每同步每步 |
| `CombatGrid.cs:237` `GetGroupWorldBounds` → `GetComponent<SpaceGameComp>` | 每移动船每步 |
| `CombatManager.cs:222-228` `ManageProjectileTimeScale` | 每步 2 次 |
| `SpaceGameComp.cs:663, 674, 675` `GameComponentTick` | 每步 3 次 |
| `TargetingSystem.cs:19` `Update` | 战斗期每步 1 次 |
| `CombatManager.cs:821` 重叠对循环内 → `BoardingManager` | 每重叠对 |
| `CombatManager.cs:520` AABB 命中后 → `AutonomousVehicleManager` | 每 AABB 命中 |

- **方向**：各组件内缓存互引用（`SpaceGameComp` ↔ `CombatManager` ↔ `CombatGrid` ↔
  `AVM` ↔ `BoardingManager`）。`CombatGrid.GetFrameId` 可缓存
  `CelestialBodyManager` 于实例字段（构造后不变）。
- **风险**：低，注意 `Current.Game` 换档（新游戏/读档）时失效重建。

---

## 中优先级：导弹路径与低频热点

### 6. `TickAttack` 每枚导弹每步的重复查询

- **位置**：`AutonomousVehicleManager.cs`
- **问题**：
  - `DefDatabase<MissileDef>.GetNamedSilentFail(rec.missileDefName)`（`:492`）
    每步按字符串查 Def——可缓存进 `VehicleRecord`（字段 + 发射时填好）。
  - `GroupRadius(target)` 每步最多 3 次（`:549, :589, :651`），每次遍历目标全部实体
    + `GetWorldAabb`（实体侧已有 per-tick 缓存，但遍历与半对角线计算每步重做）。
    多枚来袭 × 大目标群时 O(弹×3×实体)/步。
- **方向**：`GroupRadius` 结果按 tick 缓存到 group（与 `SpaceEntity.GetWorldAabb`
  的 `cachedAabbTick` 同款懒缓存，姿态/实体变动时失效）。
- **风险**：低。

### 7. `GetGroupWeapons` 未注册时每步 new 空列表

- **位置**：`CombatManager.cs:1497`；调用方 `TargetingSystem.cs:89`（每组每步）
- **问题**：Lite 期 `groupWeapons` 恒为空容器（§5.5 裁剪），战斗激活时
  `EngageTarget` 每组每步拿到一个新分配的空 List。
- **方向**：返回共享静态只读空实例。
- **风险**：极低（调用方只读遍历）。

### 8. 天体位置无按 tick 缓存

- **位置**：`CelestialBodyManager.cs:276-302`（`GetBodyWorldPosition` 递归父链，
  每次重算 Cos/Sin）；消费方 `ComputeProjectileGravity`（`CombatGrid.cs:507-533`）
  每弹每步 × 每引力源调用。
- **现状**：引力源列表已按 tick 缓存（`CombatGrid.cs:513`），位置没有。
- **方向**：按 (bodyId, tick) 或整表按 tick 缓存世界位置/速度，
  与引力源缓存同节奏刷新。
- **风险**：低。

### 9. `TickDifferenceSync` O(T²)

- **位置**：`CompPropellantTank.cs:114`（leader 判定内层循环 `:130-135`，
  外加两遍 O(T) 汇总/分摊），每 tick 每空间站地图执行。
- **量级**：T 个储罐 → 每 tick ~T²/2 次比较；T=200 时每 tick 数万次、60 tick/s 下可观。
- **方向**：按 `PropellantDef` 分组缓存（`RegisterToMap`/销毁时刷新），
  leader 选取变 O(种数)。
- **风险**：低。

### 10. `recA/recB` 在扫掠判定前取

- **位置**：`CombatManager.cs:756-757`（`GetRecord` × 2），位于 `sweptHit` 判定
  （`:752` → `:774` continue）之前；而快筛 `:727` 已经查过一次。
- **量级**：大多数 pair 在扫掠盒未命中处结束，白做 2 次字典查询/对/步。
- **方向**：移到 `sweptHit` 通过之后；快筛处的 `anyMissile` 查询结果可复用。
- **风险**：极低（纯顺序调整，注意 `pairHasMissile` 依赖）。

---

## 低优先级：UI 每帧与健壮性

### 11. 世界视图每帧分配

- **位置**：`SpaceGroupVisualManager.cs`（`WorldRenderer_DrawWorldLayers_Postfix`，
  每帧渲染世界时执行；OnGUI postfix 每帧 ≥2 次）
- **问题**：
  - `GetAllGroups().ToList()`（`:143`）每帧复制一份列表（仅遍历用，可直接 foreach）。
  - `new HashSet<int>` 地球系统集合（`:147`）每帧重建。
  - 选中组轨道路径每帧重建：`OrbitMath.GetOrbitPoints(pos, vel, 60)` + `ConvertAll`
    双 60 点列表（`:210-214`；圆轨 `GetCircularOrbitPointsUnity` `:201` 同理）。
  - 信息面板 string.Format（`:898` 起）每帧 × OnGUI 多次。
- **方向**：轨道点按 (group, orbit 状态指纹) 缓存；其余改直接遍历 / 复用集合。
- **风险**：低。

### 12. PFView 主页签每帧 `new HashSet<int>`

- **位置**：`MainTabWindow_PFView.cs:623`（`GetLocalSystemBodyIds`，经 `:667`
  每帧调用）；`:793, :1065, :1206` 同模式。
- **方向**：字段复用 + 每帧 `Clear()`。
- **风险**：极低。

### 13. `CelestialBodyLayerManager` 每帧重试风险

- **位置**：`CelestialBodyLayerManager.cs:112-120`（`GameComponentUpdate`）
- **问题**：`!layersRegistered` 时每帧执行 `TryRegisterExistingLayers`
  （内含多条 `Log.Message` 与反射 `AccessTools.Field`）。若某些存档永远注册不成立，
  会变成每帧日志刷屏 + 反射开销。
- **方向**：失败路径也计数限频（如每 600 tick 一次）或 N 次后置位放弃。
- **风险**：极低。

### 14. 每建筑每 tick GetComponent

- **位置**：`CompMissileLauncher.cs:117`（每发射器建筑每 tick 查 `SpaceGameComp`）、
  `CompPropellantTank.cs:122`（每图每 tick 查 `SpaceMapComp`）。
- **量级**：小，但与第 5 条同模式，可顺手统一处理。
- **风险**：极低。

---

# 算法/设计级（第二轮审查，2026-09-09）

## 复杂度结构总览

每物理步（Normal 档 30 步/s；Combat 档实时 30 步/s、dt=1/30s 单子步；Fast 档
30 步/s × 8 子步、每步推进 16s）的固定成本：

```
O(S·同步 + M·制导 + P·弹道 + M²/2·碰撞对)     S=船组数 M=导弹数 P=射弹数
 + O(燃烧组 × 网络×6轴) 推力枚举              网络级聚合已做（GetThrustAlong），
                                             仅 GetManualThrustAlong 逐引擎
 + O(非圆轨组 × 8子步 × B) N体积分            B=引力源数（<10）
```

规模判断基准：M≤16、S≤几十、E（单组实体数）≤50 时全部无感；
**N≥32 弹雨 / 多 volley 空战交叉 / 大舰队编队互撞**时第三节开始可见。

## 现在就做（均为现有架构的自然延伸）

### 15. 爆炸 AoE 全场扫描 → 走网格 ⭐ 算法级性价比最高

- **位置**：`CombatManager.cs:1195`（`ApplyExplosionDamage` 遍历 `GetAllGroups()`
  全场 + 球快筛余量 100km + 命中组内实体×部件双重循环）；爆炸冲量同模式（`:1256` 起）
- **问题**：每次弹头引爆 O(全场组×实体×部件)；齐射打同一目标连环爆时每爆一次全场扫。
  100km 快筛余量使远距离组也进入候选。
- **方向**：改走 `CombatGrid.CollectShipsInCube(R+margin)`——网格已存在，
  定向能已在用（`CombatManager.cs:2811`），这是对既有架构的补全而非新设计。
  把成本从 O(船队总量) 收敛为 O(爆炸半径内)，与爆炸次数解耦于船总数。
- **风险**：低。需保证覆盖语义与球筛一致（cube 是保守超集，调用方做球过滤）。

### 16. 参考系变换缓存（每实体每 tick 一次）

- **位置**：`CombatManager.cs:496-498`——每弹每候选实体做
  `DQuaternion.Inverse(FromQuaternion(Rotation))` + 2 次四元数旋转；
  `ResolveEntityContacts` 每对每实体 `GetWorldAabb`（实体侧已有 per-tick 缓存，
  但遍历与半对角线计算每对重做）。
- **方向**：沿 `SpaceEntity.cachedAabbTick` 既有模式扩展：逆四元数 +
  旋转后 AABB 按 tick 懒缓存，姿态变更时失效（`SetRotation` 已有失效点）。
  弹雨 vs 大舰队时把"每弹每实体"的旋转开销压成"每实体每 tick"。
- **风险**：低（同款模式先例多）。

### 17. 制导控制律降频（参数级改动，大益）

- **位置**：`MissileGuidanceCore.ComputeStep`（每步每弹）；
  调用方 `AutonomousVehicleManager.TickAttack`（`:650`）
- **依据**：导弹机动时间常数是秒级（转向 ~1.35s、横差修正 ~0.85s，代码注释自己的
  数字），控制频率远高于机动带宽。每 2-4 物理步算一次、中间步沿用上次 dv 方向，
  命中语义不变；`minSurfaceDist` 跨步状态不受影响。
- **附带收益**：是第 20 条演进路线（巡航段轻量化）的第一步，单独可交付。
- **风险**：中低——几何丢失判定（lostMargin 基于每步 minSurfaceDist 更新）粒度变粗，
  需用 33 用例纯测试飞行仿真重标定（验证资产现成）。

### 18. 目标选择降频

- **位置**：`TargetingSystem.Update`（`TargetingSystem.cs:22-59`）——战斗期每步每组
  粗网格邻域查询 + 评分。
- **依据**：目标切换节奏由武器冷却决定，索敌 0.5Hz（每 30-60 tick）足够。
  S 组同格互战 S×k/步 → 除以 10-30。
- **风险**：极低。

### 19. Gooding 收敛循环无界 / NaN 挂死（健壮性）⭐ 几行的事

- **位置**：`Gooding.cs:344-350`——`do {...} while (T != TOLD)` **无迭代上限**；
  `:384-404` 同模式但有 `I < N` 兜底。
- **问题**：double 精确相等做终止条件是对 Gooding 1990 Fortran 的忠实移植，正常输入
  会到达定点；但 **NaN 传播时 `NaN != NaN` 恒真 → 死循环挂死 UI 线程**（规划器
  事件驱动，冻结整个游戏）。退化几何（共面/零角动量/极端半长轴）恰是玩家会在
  规划器里试出来的输入。
- **方向**：两处循环加迭代上限（如 100）+ NaN 检查，超限走失败分支
  （规划器已有 BLOCKED 消息路径可复用）。
- **风险**：极低。

## 规模化挂账（先记录路线，等触发条件再动）

> 触发条件：弹雨 N≥32 / 多 volley 空战交叉 / Fast 档掉帧 / 大舰队（E≥50）互撞。
> 到位前**不要动**——当前规模下收益为零，且都动语义。

### 20. 导弹 = 独立 group 的建模成本（最大的结构性杠杆）

终末接管即解离成 N 个单实体 group（`AutonomousVehicleManager.cs:577` DissociateVolley），
每枚导弹进入**所有** per-group 系统清单：并行物理积分、每步 StartBurn/EndBurn
状态机、SyncAllShipsToGrid（粗网格同步 + 细网格多格注册）、EnumerateShipPairs 候选、
TickAttack 每步的 Def 反查 / GroupRadius 全实体遍历 / 聚合器现建。每枚每步常数项高
（十几次字典操作 + 若干分配），M 线性放大、M² 进碰撞对。

演进方向按侵入性排序（①已拆出为第 17 条可独立交付）：

| 方案 | 内容 | 侵入性 | 备注 |
|---|---|---|---|
| ① 控制律降频 | 见第 17 条 | 参数级 | 33 用例仿真重标定 |
| ② 巡航段轻量化 | > homing 边界时降为弹道粒子（ProjectileInstance 同款积分 + 每 N 步一次制导检查），进终末才升级为 group | 中（双表示切换） | 巡航段本就不点火，只省 per-group 系统成本 |
| ③ 编队不解离 | 保留 1 group N 实体（聚合器已支持），只给"逐实体独立制导激活半径" | 大（玩法架构） | **需玩法拍板**：错峰/几何丢失语义的实现位置要重新设计；队列成员几乎同轨，group 级控制律 + 逐实体偏置可覆盖大部分场景 |

### 21. 导弹对豁免球筛 → 段-球快筛

- **位置**：`CombatManager.cs:725-730`——球包围快筛对导弹对豁免（理由成立：
  步末距离判据对单步穿越失效，09-07 日志实证）。后果：同格 M 枚导弹 M²/2 对全走
  扫掠盒 + `ResolveEntityContacts` O(E_x×E_y) 段测（`:2124-2148`）。
- **方向**：不是恢复球筛，而是**换快筛几何**——段-球测试（线段 vs 目标扫掠球，
  capsule 简化）解析可靠、无步末误拒；通过后才进 AABB 级复核。保留"时间对齐
  复核权威"语义，把"豁免"变成"更便宜的必要条件"。
- **风险**：中。快筛几何替换需测试护栏（SlabMath 单测文化正好覆盖）。

### 22. 并行区零分配原则

- **位置**：`Parallel.For`（`SpaceGameComp.cs:1278`，≥32 组触发）体内现建聚合器
  （第 1 条）+ ThrustSlice 列表（第 3 条）+ 逐切片再建。
- **原则**：并行区体内零堆分配——PERF-5 已在走这个方向，聚合器缓存是最后一块
  分配源。建议把该原则写进代码注释约定，新代码遵循。

### 23. Fast 档 = 物理成本 ×8（观察项）

- **位置**：`TimeScaleManager.cs:91`（SubSteps=8）→ 非圆轨组每步 8 次
  `MultiBodyAccelJerk` + `ThirdOrderTaylorStep`（`SpaceGameComp.cs:962-996`），
  轨道保持 dvRate（`:1023`）同乘。
- **判断**：设计合理（精度需要）。但注意：玩家 Fast 航行时是全 mod 物理最重时刻
  （Combat 档反而轻：dt=1/30s 单子步）。若将来 Fast 下帧，优先把轨道保持计算
  降到每 8 子步一次（缓变量）。
- **动作**：仅记录，不动。

---

## 已达标项（后续审查无需重复标记）

- **细网格（CombatGrid.cs）**：`CoverBox` 零分配盒比较（`:180`）、`pairScratch`
  船对去重复用（`:297`）、空格 TTL 队列去重 + 20% 斩杀 + 600t 全量兜底
  （`DrainEmptyCells :542`）、DDA 走格动态 maxSteps（`:416`）。
- **缓存体系**：`SpaceEntity.GetWorldAabb` per-tick 懒缓存（`SpaceEntity.cs:103`）、
  `SpaceEntityGroup` 圆轨解析位置/速度 per-tick 懒缓存
  （`SpaceEntityGroup.cs:180-186`，带命中/未命中统计）、
  `CelestialBodyDef.GetOrbitFrame` 缓存（`CelestialBodyDef.cs:79`）、
  引力源列表 per-tick 缓存（`CombatGrid.cs:513`）。
- **物理并行**：`GroupPhysicsResult` 为 struct（并行区零堆分配）+ PERF-5 小规模
  顺序降级（`SpaceGameComp.cs:1262-1282`）；冲量累积-主线程施加消除顺序依赖。
- **碰撞链路**：球包围 `sqrMagnitude` 快筛 → 扫掠膨胀盒（当前∪上一步）→ 组级
  碰撞缓存 `GetOrBuildCollisionCache` → 导弹对豁免快筛，层次清晰、早退充分。
- **制导纯核心**：`MissileGuidanceCore` 全 struct 零分配；`DQuaternion` 纯 struct
  数学（`DVector3.cs:241`）。
- **渲染**：射弹小球池化（`Window_SpaceBattleView3D.cs:386-404`）；
  PFView 网格/材质静态资源一次构建。
- **日志纪律**：全部调试日志门控（`DebugDetailed*`）+ 限频；探针默认关闭
  （`DebugProjectileProbeInterval = 0`）；性能计时 `#if DEBUG` 隔离。
- **Harmony 补丁**：均打在发射流程相关方法，未触碰 vanilla 每帧热方法。

算法/设计口径：

- **架构级决策正确**：每物理步消费者统一挂物理推进完成后（消除 2s ≈ 5km 同 tick
  错位）、弹群思路 A（燃料随实体，把 O(N) 记账整个消掉）、圆轨解析函数 +
  per-tick 懒缓存（最频繁查询 O(1)）、物理/渲染状态分离 + Combat 插值缓存。
- **复杂度与规模解耦**：粗细两级网格 + DDA 走格——碰撞成本不随空格数、船队总量增长；
  推力枚举网络级预聚合（`GetThrustAlong` 只扫网络×6 轴，不逐引擎）。
- **验证资产**：`MissileGuidanceCore` 33 用例纯测试飞行仿真——控制律任何重标定
  （第 17 条）都有现成回归护栏。

---

## 追加登记（2026-09-14，来自"修复之后优化是否变差"的核查）

### 24. `GetBodyLocalPosition/Velocity` 无按 (bodyId, tick) 缓存 ⭐ 与第 8 条同族

- **背景**：第 8 条修的是**世界系**变体（`GetBodyWorldPosition`，⑧探针计数命中）。**局部系**变体
  `GetBodyLocalPosition/Velocity`（`CelestialBodyManager.cs`）**没有缓存** —— 而 A0 之后的群组引力场
  （`CollectSystemSources`）是**每个群组每步**都对每颗子天体调它一次。
- **现状**：同一 tick 内**同一颗月球被每个群组各重算一遍**（N 组 × 天体数 × 2 次三角/位置 + 2 次/速度）。
  实测规模 21 组 × 2 天体 × 60 步/秒 ≈ 2500 次三角/秒 —— **绝对量很小**，且旧实现
  （`MultiBodyAccelJerk` → 同样每步每组查一次）也有同样的重复，**非本次引入**。
- **方向**：照第 8 条/⑧ 的现成模式加 `(bodyId, tick)` 缓存（`GetBodyLocalPosition` 是 (bodyId,tick) 的纯函数，
  轨道参数来自静态 Def，缓存安全）；预计把该部分降到 1/N。约 10 行。
- **风险**：低（与第 8 条同型；`GetOrbitFrame` 已由 PERF-2 缓存，故此处省下的是 2 次 sin/cos + 数次乘加）。
- **触发条件**：群组数上量（>100）或需要抠每步热路径时。

**✅ 已落地（2026-09-14）**：
- `CelestialBodyManager`：`GetBodyLocalPosition/Velocity` 外面套 `bodyLocalPosCache/bodyLocalVelCache`
  （`Dictionary<int,(double tick, DVector3)>`，与第 8 条的世界系缓存同型）；缓存实例随本 GameComponent
  （每局一个），并在 `EnsureInitialized()` 里连同世界系缓存一并 Clear——读档会把 `initialized` 置回 false，
  而缓存按"tick 相等"命中，读旧档会让 tick 回退到曾经用过的值，故必须一并作废。
- **顺手把重复算式收敛了**：世界系递归的私有 `GetBodyWorldPosition/Velocity(CelestialBodyDef,tick)`
  此前**内联了同一份相位算式**（第 4 份副本）。现在抽出 `GetBodyLocalPositionCore/VelocityCore` 作为
  **唯一一份**，世界系递归改调它——改一处即改全部调用方（与 A1 同一条"单一来源"原则）。
- **新的观测**：探针 ㉔（`BodyLocalHits/Misses` + 影子比对）。判据：**未命中 ≈ 子天体数 × 步数**
  （缓存前是 ×组数），即命中/未命中 ≈ 同一系统内同时要场的组数 − 1；影子在**命中时**用无缓存算式复算并
  逐位比对（容差 0，同一份 Double 算式必然逐位相同 → 不一致只可能是缓存陈旧）。验收结论块单列一行，
  进度日志也带读数。
- **一处刻意的例外**：局部缓存**不**按 tick 空间分桶。`realTick` 与 `physicsTick` 两套时间轴的调用点共用
  同一缓存 → 交替调用时**命中率下降但值不可能错**（命中要求 tick 逐位相等）。热路径（物理步里的群组
  引力场）全部用同一个 `physicsTick` 值，故该路径命中率不受影响。

**⚠️ 落地当轮就抓到一个真 bug（2026-09-14，值得单独记）**：第一版缓存写成
`Dictionary<int,(double tick, DVector3 v)>` —— **值类型元组是 32 字节、字段逐个拷贝，写入不是原子的**，
而群组物理跑在 `Parallel.For` 里（`PARALLEL_PHYSICS_MIN_GROUPS=32` 起）。后果：读者会拿到
"tick 是新写入的、位置分量还是上一次的"**撕裂值**。游戏内实测 3 次（天体 2 = 月球，t=509.033 /
525.100 / 526.800，Δ=5.3 / 15.8 / 31.5 m），全部由探针 ㉔ 的影子比对报出。
- **为什么能断定是撕裂而不是算式出错**：命中条件是 `tick` **逐位相等**，而 `GetBodyLocalPosition` 是
  (bodyId, tick) 的**纯函数** —— 同一 tick 必然同一结果。所以"命中却值不同"在数学上只可能来自
  写入方式，不可能来自算法。
- **离线复现（纯测试，同一负载）**：旧写法 `Dictionary` + 值类型元组 → **656 万命中 / 1585 次撕裂**；
  新写法 → **1.687 亿命中 / 0 次撕裂**。
- **修法**：把缓存抽成纯类型 `Base/Orbital/BodySampleCache.cs`，两条硬规矩 ——
  ①**值体是不可变引用对象**，槽位只做一次**引用赋值**（.NET 保证原子）⇒ 读者永远拿到完整的
  "某一次写入的 (tick, pos, vel)"；②**槽位是数组下标而不是字典键**（bodyId→槽位映射在初始化时定死、
  之后只读）⇒ 并发期**不发生任何字典写入**（并发写 `Dictionary` 不止撕裂，还会丢更新、破坏桶链）。
  四处缓存（世界/局部 × 位置/速度）全部换成它，顺带把"位置与速度两个缓存"合成一份采样
  （热路径本来就成对查询，省掉一半 miss）。
- **同批修掉的另一处同类竞争（PERF-3 遗留）**：`CelestialBodyDef.EnsureOrbitFrame()` 原本
  **先置 `orbitFrameCached = true` 再算 refX/refY** —— 并发首用的一方可能看到"标志已置、基向量还是零"，
  拿到 (0,0,0) 的 refX 把位置算成 0 或错方向。改为**先写值、最后置标志**，标志加 `volatile`。
- **游戏内已确认修复（2026-09-14 重跑，8/8 PASS）**：㉔ **影子比对 182796 次、不一致 0**（上一轮同机器同流程是 3 次撕裂）；
  命中/未命中从修前的 **8.0:1** 升到 **13.9:1**（位置与速度共用一次 miss 的结构性签名，也证明跑的是新版 DLL）。
- **测试资产**：`BodySampleCacheTests`（3 例，纯测试直接压这个生产类型）——多写者反复写同一 tick（模拟
  一个物理步内 N 个群组查同一 tick）+ 多读者校验"命中即值属于该 tick"：**1.687 亿命中、0 撕裂**。

### 25. 缺"每物理步墙钟"探针 —— 性能回归只能靠计数佐证，不能证伪

- **背景**：本次（A0/A1/A2/A5a/A5b）改完后核验"是否变差"时发现：日志与探针里**全是计数**
  （reused/命中/不一致…），**没有任何逐步耗时**，因此"帧时间没变"只能按代码结构推断 + 缓存读数佐证，
  无法给出前后对比。
- **现状判定（按结构推断，非实测）**：**无回归** —— 只有 A0（群组物理）与 A2（射弹）碰热路径：
  A0 的每步三角次数与改前**相同**（对同一天体集合调同样两个方法）；A2 把弹头引力从**每物理步**降到
  **每 2 物理秒**（Combat 档 1/120，引力求值本就是这里最贵的一段）→ **明显改善**；A5a 的 `Alloc*`
  O(n) 扫描 → O(1)；A5b 只在导弹死亡时多做一次注销；新增探针全部在 `PerfProbe.Enabled` 之后
  （正常游玩仅一次静态 bool 读，**零开销**）。圆轨且无轨道保持的群组仍然**不做任何引力计算**
  （成本画像已刻意保住）。
- **方向**：加一个轻量探针——平均 µs/步，并单列"群组引力场"那一段的占比；用**固定场景各跑一次**做前后对比。
- **触发条件**：下次怀疑性能回归，或做第 17/18 条（控制律/索敌降频）需要基线时。

**✅ 已落地（2026-09-14）**：探针 ㉖（`PerfProbe.StepClock*` / `GravityClock*`）
- **口径**：①**整步** = `SpaceGameComp.Tick` 里一次 `UpdateAllMovements`（操舵 + 冲量 + 群组物理 + 耗散）；
  ②**引力场段** = `CollectSystemSources + FieldAccelJerk`，**只在物理步的调用点计时**
  （`ComputeGroupFieldAccelJerk(..., timeSegment: true)`）——`RebuildCombatCache` 走同一方法但不在物理步
  节奏上，计入会污染"µs/步"口径。报告：步数 / 平均 µs/步 / **最慢一步**（尖峰的唯一读数来源）/ 引力场段
  µs/步 / 占整步比 / 采样段数每步（= 平均组数）。
- **实现要点**：累加按 **Stopwatch 原始时间戳差**做（报告时才换算 µs，避免每次整除的误差累积）；
  引力段用 `Interlocked`（群组物理在 `Parallel.For` 里，普通 `++` 会丢计数）；起止按步首的 `Enabled`
  快照配对（Gizmo 中途切换不会留下"有起点没终点"的样本）；`Reset()` 里清零，故验收结论里的数字属于本次。
- **读数注意**：并行档（组数 ≥ 阈值）下"引力场段"是**各组分段之和**，可超过整步墙钟——那是并行不是 bug，
  故报告里同时给"段/步"让人知道平均组数。Windows 上 `Stopwatch.Frequency=1e7`（100ns 分辨率），
  单组引力段可能只有数 µs，读数时对分辨率有数。
- **怎么做前后对比**：**同一个固定场景各跑一次**（勾选同一个阶段组合，1x 档），比 ㉖ 那行的值。
  可用的旧 DLL 在 git 里：`git show <旧提交>:1.6/Assemblies/PioneerFrameworkLite.dll` 导出来替换即可。
  注意口径——`38a5b59` 是本批（A0/A1/A2/A5a/A5b）**之前**的最后一版，所以拿它比得到的是**整批**的前后差；
  24/25 本身叠在未提交的工作区之上，**单独隔离它需要另留一份落地前的 DLL**（本轮没留，下一次要先拷一份
  再改）。另外别拿这个数当"绝对性能"：它随机器、场景、组数变，只有**同场景同机器**的比才有意义。
- **本行不是判据**：㉖ 只做观测，不进 PASS/FAIL 条件（它的用途是"能看见"而不是"卡门槛"）。

**📊 首次读数（2026-09-14 游戏内，一键验收 8/8 那轮的结论块）—— 之后的性能改动都拿这行当基线**：
- 结论块：`步数=1405 平均=199.2µs/步 最慢=6859.7µs｜引力场段=17.0µs/步 占整步=8.5%（采样 14.8 段/步）`
- 全程最后一次汇总（跑到 3805 步、组数更多时）：`平均=288.1µs/步 最慢=7091.0µs｜引力场段=29.1µs/步 占 10.1%（采样 25.5 段/步）`
- **怎么读这两组数**：随组数增长而增长（步数 1405→3805 时平均 199→288 µs、引力段 17→29 µs），
  所以**必须记同一场景同一个组数量级才算可比**；引力段占比稳定在 **8–10%**（其余是操舵/冲量/耗散/写回）。
- **最慢一步 ≈ 6.9–7.1 ms（是均值的 ~29×）**：尖峰的唯一来源，一次就够 —— 这类毛刺多半来自
  场景部署/GC/首次触发的懒初始化。**看均值不能发现它**，这正是要"最慢一步"这个字段的原因。
- **首次读数 ≠ 前后对比**：这轮只拿到"改后"的值；要对比得按上面那条导出旧 DLL 重跑同一固定场景。
- **第二轮读数（同日、同 8/8 流程、同机器）**：结论块 `步数=1518 平均=213.4µs/步 最慢=10794.2µs｜引力段=20.3µs/步 占 9.5%（16.6 段/步）`；
  跑到 3768 步时 `平均=289.4µs/步 最慢=10794.2µs｜引力段 29.4µs/步 占 10.2%（24.8 段/步）`。
  两轮对比：**均值几乎复现**（199/288 vs 213/289 µs，差异在组数与场景时序噪声内），**峰值不复现**（6.86–7.09 ms vs 10.79 ms）
  —— 峰值本来就不稳定（GC / 场景部署 / 懒初始化），这正是把它单列的原因。
- **峰值现在可定位**：`最慢` 字段已带 **第几步 + 对应真实 tick**（`StepTicksMaxAtStep/AtTick`），
  下一轮读数就能直接说"那个 10.8 ms 是场景部署那一步还是稳态里的某一步"，不用再猜。

---

## 建议施工顺序

1. **语句级 1**（聚合器缓存）——收益最大，弹群/燃烧热路径
2. **语句级 2、3、4**（每步 scratch 复用）——同一批改，模式统一
3. **语句级 5、14**（GetComponent 字段缓存）——一次清理全部调用点
4. **算法级 15、16**（AoE 走网格、参考系缓存）——现有架构延伸，收益直接
5. **算法级 19**（Gooding 迭代上限 + NaN 防御）——几行的事，独立小修
6. **语句级 6、7、10**（导弹路径小改）——改动小、语义局部
7. **算法级 17、18**（控制律/索敌降频）——17 需 33 用例仿真重标定，18 独立
8. **语句级 8、9**（天体位置缓存、储罐分组）——独立特性，各自验证
9. **语句级 11-13**（UI/健壮性）——有空再做
10. **挂账不排期**：算法级 20②③、21、22、23——等触发条件
    （弹雨 N≥32 / 多 volley 空战 / Fast 掉帧 / 大舰队互撞）出现再启动；
    20③ 需先做玩法取舍。

每条改完跑既有回归：撞击测试（1.5km N=1 新日志格式）、弹群齐射→解离 N=8、
炮塔对射，确认命中链与日志口径不变。第 17 条另跑导弹制导纯测试仿真
（33 用例）确认收敛形态不变。


---

## 新增挂账（2026-09-19，燃烧执行器改造的代价）

**背景**：为治"模型 ≠ 执行器"，本轮把燃烧执行器改成
① **每步**重取燃烧方向（原按 2° 节拍刷新）② **命令恒定加速度**（`a_cmd = Δv/t_b`，油门按 `a_cmd/(F/m)` 比例适配）
③ 前向模型的**点火相位扫描**。物理都对上了（模型 ≡ 执行器，实测全程 |v| 差 0.25%），但代价是：

| 编号 | 位置 | 代价 | 何时该修 |
|---|---|---|---|
| P26 | `SpaceGameComp` 燃烧方向刷新（每步） | **每个正在燃烧的群、每个物理步**一次 `OrbitAdapter.TryToOrbitView` + `StateAtUT`（= 建一个 `OrbitView` + 一次 `Shepperd` 求解）。原先每 ~40 s 一次 ⇒ 现在约 20× 频次。**从未实测**（估算 µs 级）。 | 同时燃烧的群数上量（弹雨/多 volley）时先量 `PerfProbe` 的物理段占比 |
| P27 | 点火相位扫描（每机动一次） | 7 档 × `BurnArc.TryPredict`（每档 400 步 RK4）≈ 1–2 ms，**每次机动一次**。 | 除非机动数量激增（蜂群），否则可不动 |
| P28 | 燃烧期诊断（10 s 一次） | 每条含一次适配层调用 + 多次 `GetGroupMass`；调试期值得，长期应可关 | 与 P26 同批 |

**判据（与既有停止判据同源）**：物理步墙钟里"感知/诊断 + 燃烧方向刷新"占比 < 1%，且断路器不触发。
**注意**：P26 是**为正确性买的时间**（方向量化会吃掉不变量 1%、e 数倍），不要为了省它把节拍改回去 ✗ ——
真要省，应改成"**只在方向变化超过阈值时重算**"（保正确性、降频次），而不是退回固定节拍。

---

## 续篇（2026-09-26）：MJ 移植融合优化 = P26 / P28 的落地与 P29–P34

**本文件的 P26/P27/P28 之后，下一批接着排在这里 ⇒ 施工依据 = 仓库根 `MJ-Port-Integration-Optimization-Plan-20260926.md`。**

现场一句话：**移植进来的 MJ 库本体不是成本中心，接缝才是**——活路径上的 MJ 代码全是纯结构体纯函数、零分配；
花钱的是 ①P28 那个本可关掉的观测仪器常驻生产（1x 6 Hz / Fast ~24 Hz，每次 ≤400 步 RK4 + 5–7 次迭代解 + 3 次文件 I/O）
②`MakePlan` 尖峰（≤4320 次 Lambert 求解，含"每次不可行都抛/接异常"，实测 5.4–8.3 ms）
③宿主适配层把已有的东西算第二遍（每次调用重建 `OrbitView`、背靠背查两遍 `GetComponent`）。

**三条冻结约束**（该计划 §0.2）：F1 `ThirdParty/MechJebLib/**` 与上游 `diff` 必须为空 ⇒ **一切优化只落在宿主侧**；
F2 `ODE/` 是验收层数值参照、不许接生产；F3 移植面只能 net48。
**唯一例外**：`Base/Orbital/TwoImpulseTransfer.cs`（命名空间是 MJ 的、位置是我们的，可改）。
**另有一条既有裁定沿用**：P26 的刷新节拍**不许退回去**（"为正确性买的时间"）。

**接排条目**：P29 `MakePlan` 先量后改 · P30 每帧 UI 记忆化 · P31 `OrbitMath` 传播去 `OrbitView` 构造（先写逐位差分）
· P32 `CelestialBodyManager` 每帧 LINQ 列表 · P33 阶梯重试退避 · P34 `OrbitView` 内部重复传播。
**只登记不动**：两个 Lambert 并存 · 四份霍曼时长 · `BurnArcCompensation` 归档 · `period` 用 `_sma`（改末位）等偏离项。

---

## 续篇（2026-10-02）：P35 —— 来袭规模下**碰撞对枚举**的二次增长（来袭性能场景量出来的）

**读数**（`SwarmAttackPerfRunner` 三档，Release 游戏内，块/消费者钟）：

| 档 | 组数 | 物理步 `UpdateAllMovements` | **碰撞·战斗** `CombatManager.OnPhysicsStepCompleted` | 整步块 | 整 tick |
|---|---|---|---|---|---|
| 小 | 210 | 905 µs | **1 370 µs** | 2 302 µs | 1 163 µs |
| 中 | 1040 | 3 838 µs | **52 621 µs** | 55 846 µs | 27 927 µs |
| 全 | 2040 | 7 660 µs | **388 423 µs** | 390 741 µs | 195 375 µs |

⇒ 2040 组时**碰撞一项 = 整步块的 99%**；组数 ×4.95 时碰撞 ×38、组数 ×1.96 时 ×7.4 ⇒ **超线性（指数 ~2.3–2.9）**。
AVM 段 0.4 µs（该场景无制导，符合预期）；物理步只占 2%。

**机制**（读码确认，`SpatialIndexing/CombatGrid.cs`）：`EnumerateShipPairs` 对每艘船遍历它覆盖的 20 km 细格，
**把该格里的每艘其他船都枚举出来**（`HashSet<long>` 去重）⇒ 对数 = `Σ_格 C(k,2)`，**对每格船数二次**。
我方场景 50 枚弹/舰、散布 5 km ⇒ 全部落进同一 20 km 格（k≈51）⇒ 约 5 万对/步；再乘每对成本
（两次 `GetOrBuildCollisionCache` 字典查 + 球包围快筛；**导弹参与的对豁免球快筛**、走
2026-09-07 那个"段级时间对齐复核"，每条约几 µs）⇒ 388 ms / 5 万对 ≈ **7.6 µs/对**。

**⚠ 用户裁定（2026-10-02）：不当"必修债"。** 用户原话："我设置的场景本来就是极端夸张的场景，即便是最小的也比较难遇到"
⇒ 本场景（每侧 1000 弹）连**最小档**（每侧 5 舰 + 100 弹 = 210 组）都超出真实交战量级；P35 降级为**"极端密度下的天花板 + 机制记录在案"**，
**修它的触发条件 = 真实交战中真的出现密弹群**，且届时的密度要用真实交战数据（不是我这份"贴母舰 5 km"的生成法）复核。
（保留记录的理由：机制是真的、位置是准的，将来若威胁线落地真出蜂群，这里能省一次排查。）

**何时该修（原判断，已被上面裁定覆盖）**：任何"密弹群"场景（用户想定 = 每侧 1000 弹就是这个）——它是**既有债、与视野线无关**：
物理步说"2040 组没问题"（7.7 ms），碰撞说"这个密度不行"。
⚠ **本场景的密度可能高于真实来袭**（真实 volley 沿弹道展开；我方弹是"贴着母舰 5 km 内"生成的）
⇒ 绝对数随密度走，**机制**才是结论。（将来真要量"真实密度"：给场景加一个"疏散档"、让弹沿弹道铺开即可——**当前不做**。）

**候选修法（未裁定，别直接动手）**：① **导弹-导弹对是否该参与碰撞**（玩法裁定；若不该，直接砍掉绝大多数对）
② 给导弹对加**保守的**相对运动预筛（接近率 × dt vs 距离 + 半径和 ⇒ O(1) 拒掉绝大多数），把段级复核留给幸存对。
**判据（修的时候用）**：碰撞段 < 整步块 10%（当前极端场景下 99%）。

---

## English Translation

# Performance Audit and Optimization Todo (2026-09-09)

> Audit scope: all 160 C# files in `Source/` (~42,000 lines), focusing on per-physics-step hot paths
> (SpaceGameComp / CombatManager / CombatGrid / MissileGuidanceCore / AVM),
> per-tick map components, and per-frame UI (world view / PFView main tab).
> Two audit rounds:
> **① Statement-level** — locate per-tick/per-frame entry points → read hot-path implementations line by line → repo-wide grep for allocating LINQ /
> per-step container allocations / GetComponent / strings / reflection and other anti-patterns (items 1–14);
> **② Algorithm/design-level** — what variables cost scales with, whether current scale is a problem, and scaling evolution paths
> (items 15–23, including trade-offs requiring gameplay sign-off).
> **Both rounds were audit-only; no code was changed.** Line numbers are a 2026-09-09 snapshot and may drift in later commits; use method names as anchors.

## Implementation Progress (2026-09-10)

**Completed**: Items 1, 2, 3, 4, 5, 14, 15, 16, 19 — all high-priority "statement-level" items plus algorithm-level items 15/16/19.
Build: 0 errors (warnings 570 → 565, none added); pure tests 43/43, integration tests 80/80 green;
rebuilt `1.6/Assemblies/PioneerFrameworkLite.dll` via `tools/rebuild-dll.ps1` per CONTRIBUTING
and verified consistency with `check-committed-dll.ps1`.

Two deviations from the original plan (both strengthen rather than weaken the fix):

- **Item 1**: Changed invalidation criterion to the fingerprint `entitySetVersion ⊕ each propulsion entity's PropulsionVersion`,
  computed inline during the existing entity-counting loop instead of dirtying via callbacks in `AddEntity`/`RemoveEntity`.
  Benefit: this also covers "runtime `AddPropulsion` injection" (LaunchService rocket injection) and "entity destroyed but still in group," leaving no missed dirtying call sites.
  Added `SpaceEntityGroup.entitySetVersion`, `SpaceEntity.PropulsionVersion`, and
  `Base/Core/GameComponentRef.cs` (shared component-reference cache for item 5, with Game identity validation for automatic cross-save invalidation).
- **Item 15**: Cube half-extent is set to **R itself**, dropping the old 100 km sphere-filter margin — a part's world position must lie inside its ship's registered AABB
  (`GetWorldAabb` iterates all parts), and grid registration covers every cell overlapped by that AABB, so `cube(R)` is already an exact conservative superset;
  with 20 km/cell fine grid, R≈1.5 km only needs 1–8 cells (the old implementation scanned all groups + 100 km sphere filter, which was even slower).
  Frame ID is provided by the new `CombatGrid.ResolveFrameId` (same source as `AddShip` registration), avoiding direct use of
  `SpaceGameComp.ResolveReferenceFrameId`, which returns -1 when CelestialBodyManager is missing and causes registration/query mismatch.
  The three call sites (collision explosion / warhead hit / missile self-destruct) take `a.CelestialBodyId`, `proj.systemBodyId`, and
  `missileGroup.CelestialBodyId` respectively.

**First in-game test (2026-09-10, evidence extracted from Player.log)**:

- ✅ **Item 15 passed in-game** (direct answer to "will switching to the grid miss damage?"):
  `[爆炸网格] AoE损伤 frame=1 R=1500m 立方体覆盖格数≤8 网格候选=18` +
  `[爆炸影子] 旧扫候选=40 仅旧扫有=22 漏伤=0 ✓` — the grid checks only ≤8 cells and 18 candidates; the old algorithm saw 40 because of the 100 km margin
  (the extra 22 actually had no parts within radius). **Missed damage = 0**, and `[弹头命中] ... AoE R=1500m damaged=1` confirms damage resolves normally.
- ✅ **Item 5 working in-game**: `组件缓存 命中=9 实查=3 换局=3 影子=6 不一致=0`.
- ⚠️ **Probe false positive fixed**: The first run showed 10 red lines `每步scratch 容器身份变化：list=True array=False`.
  Root cause: **legitimate capacity growth** (group count increased) was treated as an invariant violation — growth is now logged as `扩容=N` (informational),
  and only "reallocated despite sufficient capacity" counts as a failure.
- ⚠️ **Optimization regression fixed**: That same red line exposed a real bug — `physicsResultsScratch` was resizing to the **exact size**,
  so every time group count increased by 1 (salvo dissociating into 7 groups, later scenarios adding ships) it reallocated. Changed to **doubling with headroom**.
- ⚠️ **Verifier phase criteria fixed**: The first run stalled at 1/5 with no verdict. Cause: ⑯ (inverse quaternion) was put in the salvo phase's criterion,
  even though ⑯ is only called in **projectile/laser hit geometry**, which the missile scenario never hits → criterion was unsatisfiable.
  Each phase now requires only counts that its scenario can **actually reach**, and a progress log line was added every 600 ticks
  (previously periodic probe summaries were suppressed during runs, leaving zero visibility until completion).

**First complete one-click acceptance run (2026-09-10, 5/5 phase coverage)**:

```
PASS ⑮ 弹群命中 → 弹头 AoE 走细网格 +2 次
PASS ① 合并态弹群（多实体组 N=8）群级燃烧走聚合器缓存 reused+1
PASS ⑤⑯ 对射：组件缓存命中+212，命中几何走逆四元数缓存 +12
PASS ②④ 接触解算 +1 次
PASS ②③ 燃烧路径走到组级 scratch 复用检查 +11 次
覆盖度 5/5 ✓   生效证据：①聚合器 reused=153 / rebuilt=1；⑤组件缓存 命中=122229 / 实查=6；
⑯逆四元数 命中=4101 / 未命中=10158；⑮网格=4 vs 旧扫=94 仅旧扫有=90 漏伤=0
```

- ⑮ again showed `漏伤=0` ✓; ① `reused=153 / rebuilt=1` proves the cache truly hits instead of degrading to rebuild-every-time ✓;
  ⑤ `命中=122229 / 实查=6` shows 120k linear component-table scans were saved ✓.
- ⑯ 4,101 hits / 10,158 misses: hits are net saved quaternion inversions (one saved per hit), more conservative than originally estimated
  (the same entity is usually queried only 1–2 times per tick), but strictly positive and shadow-verified non-stale.
- ⚠️ That run's overall verdict was FAIL; the only failing item was `④待检查集合填而未消费：928 次` — **the probe criterion was backwards**:
  the per-step order is "check leftover → clear → fill → consume," so the checkpoint saw items from the previous step that had already been consumed;
  non-zero leftover is the normal steady state (928/929 steps had leftovers, matching the 929 physics steps). Changed to check the meaningful invariant:
  **consumed count ≤ current step result count** (catches "clear failed / stale IDs double-consumed").

**Batch 2: Items 6–13 (2026-09-10)**

Completed **items 7, 8, 10, 12, 13 + two sites of item 11** (0 build errors, 565 warnings unchanged; pure 45/45, integration 80/80; DLL rebuilt and verified):

- **Item 7**: `GetGroupWeapons` returns shared `EmptyWeaponList` when unregistered (previously allocated and discarded an empty List per group per step). Both callers
  (TargetingSystem indexing / PFView reading Count) were verified **read-only** — the shared-instance contract is documented in the field comment.
- **Item 8**: `CelestialBodyManager.GetBodyWorldPosition/GetBodyWorldVelocity` memoized by `(bodyId, tick)`.
  They are pure functions (recursive parent chain + Cos/Sin per level), and the hot consumer is ballistic gravity "per projectile per step × per attractor" (`ComputeProjectileGravity`).
  Added hit/miss counters to the probe.
- **Item 10**: Moved `recA/recB` lookup after the swept check — early-exiting on `if (!sweptHit) continue` saves 2 `GetRecord` calls per pair.
  Verified `pairHasMissile` is only used after the early exit (the concern in the original plan does not apply), and debug logs use `a.GroupId/b.GroupId` instead of recA/recB.
- **Item 11 (two sites)**: World view `GetAllGroups().ToList()` → iterate dictionary view directly; selected group's **non-circular orbit** path memoized by `group id + pos + vel`.
  **Circular orbit path deliberately left uncached**: its sample count varies with camera altitude, and caching would freeze zoom resolution.
- **Item 12**: PFView `GetLocalSystemBodyIds` memoized by owning celestial body ID; merged three inline `{currentSystemBodyId} + moons` sites into
  `GetCurrentSystemBodyIds` (also memoized). Bodies/moons are immutable after game start ⇒ memoizing by ID is **exact**, not approximate.
- **Item 13**: Rate-limited `CelestialBodyLayerManager` registration/population failure paths (every frame for first 120 attempts ≈2 s, then once every 600 ticks, warning only once).
  Previously, if a save never registered successfully, it spammed reflection + multiple log lines every frame. This is essentially a **robustness** fix, not a performance one.

**Skipped by gameplay decision**: Item 6 (`TickAttack` duplicate queries) — it touches `GroupRadius`/missile guidance, and **auto-targeting will be heavily reworked later**,
so optimizing it now would be wasted effort (2026-09-10 user decision).
**Still deferred**: Item 9 (`TickDifferenceSync` O(T²)) — cost only shows up with huge tank counts per map (T≈100+), and it is the only item in this batch
requiring extra "register/destroy invalidation state," giving the worst risk/reward ratio.

**In-game verification results (2026-09-10 full run, overall verdict PASS)**:

```
硬指标（不变式）：全部为 0 ✓    覆盖度 5/5 ✓    零 [性能探针][不一致]
①聚合器 reused=174 / rebuilt=1；⑤组件缓存 命中=88457 / 实查=6；⑯逆四元数 命中=894 / 未命中=159
⑮爆炸网格=2 vs 旧扫=82，漏伤=0；②物理步校验=810、扩宕=4、陈旧尾跳过=661
⑩扫掠早退省下 GetRecord=402280 次   ← 这批里最大的实测收益
⑧天体位置记忆化 命中=1106 / 未命中=33（97% 命中率，省掉递归父链 + 每级 Cos/Sin）
⑦共享空武器表命中=0               ← 见下
```

- **Item 10 is the real winner of this batch**: saved 400k dictionary lookups in a single run, pure reordering with zero semantic risk.
- **Item 8** hit rate 97% (body positions are queried repeatedly within the same tick, as expected), saving the trig chain.
- ⚠️ **Item 7 measured 0 hits**: 0 `[锁定]` log lines during the entire run ⇒ `TargetingSystem` never locked onto a target in these scenarios,
  and the empty branch of `GetGroupWeapons` is only reached along that chain. So the fix is **correct but measured gain is 0** — classify as "opportunistic removal of theoretical allocation,"
  not a quantified optimization. Re-measure once `TargetingSystem` actively participates in combat (post-M4).
- Items 11/12/13 are UI/robustness changes with no in-game probe; evidence is at the code level (item 13 eliminates per-frame reflection + log spam if triggered).

**Not yet done**: Items 17/18 (rate reduction), items 20②③/21/22/23 (deferred backlog).

⚠️ **In-game regression not yet run**: Items 1, 4, 15, and 16 touch combat/propulsion semantics and still need the regression suite at the end of this doc:
ramming test (1.5 km N=1), salvo volley → dissociation N=8, and turret duel, verifying hit chains and log formats are unchanged.
— **Acceptance probes are ready; run them as described in the next section.**

## Acceptance Probes (2026-09-10)

**Automated part = one command**:

```powershell
powershell -ExecutionPolicy Bypass -File tools/test-all.ps1
```

Mirrors the full 8-step CI pipeline: Debug build (reports warning count) → pure math tests → game integration tests → Def/XML validation →
committed-asset existence → Release deterministic build (two builds byte-identical) → rebuild committed DLL → verify DLL matches new build.
All green exits 0; any `[FAIL]` step returns 1. Optional flags: `-SkipConfig`, `-SkipDeterminism`, `-NoDllRebuild`,
`-WarningDiff` (additionally compares warning categories against a temporary HEAD worktree to ensure no new warnings were introduced). Runtime ~20 s.

> ✅ The script puts DLL rebuild and verification **last**, ensuring it finishes in a consistent "tests passed + DLL correct" state.
> (**Since 2026-09-14**, the main project's `OutputPath` is separated by configuration: Release → `1.6/Assemblies/`, Debug → project-local `bin/`,
> structurally eliminating the old trap where "any Debug build (including `dotnet test`) overwrites the committed DLL."
> When those steps are skipped the script marks them WARN instead of PASS, and CI now invokes the same scripts under `tools/`.)

### In-Game One-Click Acceptance (Recommended)

Entry point: **dev mode → Debug menu (top toolbar) → "PFL Test" tab → "One-Click Acceptance"**
(2026-09-10 entry normalization: previously required building a PF Debug Console and opening the panel via Gizmo; now housed in the game's built-in Debug menu).
Click it and leave it alone; to stop early, click **"Abort Acceptance (Print Verdict & Counters Now)"** in the same tab.
A progress line with cumulative counters is logged every 600 ticks, so you still get data if you close the game mid-run.

**Don't want to wait through all 5 phases? Click "■ Abort Acceptance" anytime — it immediately prints the verdict and all counters** (keeping evidence collected so far).
Phase 4 (mapless collision) in particular waits for three ships to drift from 200 m at 25–30 m/s until contact (~1 minute); progress lines print every 600 ticks
with **cumulative counters**, so even closing the game directly reveals which items were actually exercised.

What it does: enables probes (shadow checks all on, counters reset) → switches to 1x → auto-deploys 5 scenarios sequentially → confirms each item was
**actually exercised** via counter deltas (otherwise marked "Uncovered," **not passed** — a pass without evidence is untested) → finally logs the
`[验收] ═══════════ 性能优化验收结论 ═══════════` block (hard invariants, coverage, effectiveness evidence, full probe summary).

| Phase | Scenario | Criterion (delta > 0 counts as covered) | Items Covered |
|---|---|---|---|
| 1/5 | Salvo volley → dissociation N=8 | ⑮ explosion grid query (missile hit necessarily triggers warhead AoE) | 15, 2, 3 |
| 2/5 | **Merged-salvo burn** (on the **same tick** after scenario spawn, issue Loiter to override default Attack + queue ΔV=10 tangential maneuver) | ① aggregator reused (group-level burn on 8-entity group) | 1 |
| 3/5 | Turret duel | ⑤ component cache hits + ⑯ inverse quaternion hits | 5, 14, 16 |
| 4/5 | Mapless collision | contact resolution count (collision chain genuinely resolves contact) | 2, 4 |
| 5/5 | Main-thrust axial + RCS burn | ③ group-level burn slice scratch reuse checks | 1, 2, 3 |

> Why phase 2 issues Loiter: the aggregator cache is only queried during **multi-entity group burn/attack** (collision mass doesn't use it),
> and once a salvo enters the 100 km homing envelope it dissociates on the **next physics step** — leaving only a few ticks in the merged state, impossible to intervene manually.
> So the verifier overrides the scenario's Attack with Loiter on the same tick to keep the merged state alive, then queues a small maneuver on that 8-entity group
> so group-level burn necessarily calls `GetGroupPropulsionSource(n=8)`. If no merged group is registered it reports "Uncovered" rather than false-passing.

Three possible verdicts: **PASS** (all hard invariants 0 and 5/5 covered) / **PARTIAL** (all hard invariants 0 but some phase timed out without evidence —
usually the scenario didn't finish; rerun) / **FAIL** (some hard invariant non-zero, i.e. the probe logged red `[不一致]`).
Each phase is capped at ~90 s (1x), advancing immediately once evidence is captured; total runtime is typically 2–5 min.
⑲ Gooding degenerate geometry is not triggered in-game (requires NaN/extreme geometric inputs), and is forcibly covered by pure tests:
`GoodingTests` sweeps 180 geometries confirming the cap never false-triggers + NaN always throws without hanging.

### Manual Mode (When You Want to Control Pacing)

**Toggle** (entry migrated 2026-09-10): dev mode → **Debug menu → "PFL Test" tab → "Performance Optimization Acceptance Probe" checkbox**.
(Old entry points: Debug component Gizmo / PF Debug Console building / Window_DebugHub — all deprecated and removed; building Def retained solely for save compatibility.)
Turning it on resets counters,
then prints a `[性能探针]` summary line every 300 ticks; click again to turn off. Probe code also exists in the Release DLL,
disabled by default, so you can verify directly against the committed DLL in-game.

**Principle**: Instead of "looks right," use **shadow verification** — while running the cached/reused path, also recompute via the **old uncached algorithm**,
compare field by field, and immediately log red `[性能探针][不一致][…]` on any mismatch (first 10 logged in full, then 1 per 100).
The criterion is therefore dead simple: **zero red lines + all target counters in the summary equal to 0 = pass**.

**Walkthrough order** (scenarios mapped to items):

| Step | Scenario | Items Covered |
|---|---|---|
| ① | Salvo volley → terminal dissociation N=8 → hit/intercept | 1, 2, 3, 16 (multi-entity aggregator / per-step scratch / hit-geometry inverse quaternion) |
| ② | Turret duel (incl. penetrating rounds, large target group) | 5, 15, 16 (component cache / grid explosions / laser hit geometry) |
| ③ | Ramming test (1.5 km N=1) + missile self-destruct | 4, 15 (to-destroy set / grid AoE) |
| ④ | Maneuver planner computes a rendezvous (try degenerate geometries: coplanar, extreme eccentricity) | 19 (Gooding iteration cap; also runnable in pure tests) |
| ⑤ | Build a missile launcher and fire a salvo | 14 (per-building per-tick component lookup) |

**Criteria: all of these must be 0 in the summary line**

- ①`无变更重建`, ①`影子不一致` — cache is never stale
- ②`身份变化`, ③`切片共用`, ③`别名错`, ④`重复销毁` — reuse never cross-contaminates
- ⑤`不一致` — component reference never mismatches
- ⑮`漏伤` — grid explosion never misses a ship that should take damage
- ⑯`不一致` — inverse quaternion cache is never stale
- ⑲`迭代上限命中` — Gooding never hits the hard cap (must always be 0 on normal inputs)

**Allowed to be non-zero (normal, informational, confirms optimization is active)**

- ②`陈旧尾跳过`: leftover slots from the previous step at the tail of reused arrays (which is why iteration is bounded by Count)
- ④`待销毁遗留`: leftover items in the set from the previous step (>0 proves field reuse is working)
- ⑮`仅旧扫有`: conservative difference from the old 100 km sphere margin — those groups actually had **no** parts inside the radius
- `待检查遗留`: leftover item count in `groupsToCheck` from the previous step

**Confirming "the optimization actually took effect" (rather than degrading to rebuilding every time)**

- ①`reused` should be much larger than `rebuilt(...)`; `无变更重建` staying 0 confirms the fingerprint criterion is stable
- ⑯`命中` should be much larger than `未命中` (during combat, once per projectile per entity → hits should climb quickly)
- ⑤`命中` growing continuously = saving linear component-table scans every step/event; `实查` should appear only on first frame or after save load
- ⑮`网格候选` should be clearly smaller than `旧扫候选` (at R≈1.5 km the cube covers only 1–8 cells)

**Item 19 already has automated guardrails (no manual run needed)**: two new tests in `PioneerFramework.Pure.Tests/GoodingTests.cs`,
verified by `dotnet test`:
- `TlambSeries_StaysWithinIterationCap_AcrossGeometrySweep` — sweeps 180 geometries (6 times of flight × 5×5 radii × 2 directions),
  requiring "actually entered TLAMB series path" + "never hit cap" + "observed max iterations < cap 200" (too low a cap would kill valid solutions).
- `Solve_NaNGarbageInput_TerminatesWithException` — **proves the cap branch is load-bearing**: `tof=NaN` actually enters the series
  loop and hits the cap (test asserts `DebugSeriesCapHits` increments before passing). In other words, **without this cap, `NaN != NaN` is always true →
  infinite loop freezing the UI thread** — the exact original bug item 19 guards against, now backed by a reproducible regression test.

**Known boundaries of the probe itself (keep in mind when reading numbers)**

- Enabling the probe adds overhead (shadow checks rerun old algorithms and build dictionaries/strings), so **turn it on only during acceptance**; for long sessions,
  toggle off and back on to reset internal dictionaries (`destroyedSeen`/`sliceBuffer` grow slowly with destroyed groups).
- ⑮ shadow checks compute per-part distances using **live positions** (same basis for old and new), so it tests strictly whether candidate enumeration misses anything.
- Item 15's warhead path (`UpdateProjectiles`) runs **before** `SyncAllShipsToGrid`, so the grid is a one-step-old snapshot;
  whether this one-step lag causes actual missed damage is directly measured by ⑮`漏伤` (expected 0; if non-zero, either
  move grid sync before projectile update or add a one-step displacement margin on the warhead path).

## Overall Conclusion

The performance foundation is solid: fine-grid collision, circular-orbit analytic evaluation, and AABBs all have caching systems; logging is gated and rate-limited throughout;
performance probes are isolated behind `#if DEBUG`; no LINQ hot loops and no hot-path string concatenation.

- **Statement-level**: Remaining headroom is concentrated in **small object allocations per physics step (every 2 ticks)** and
  **repeated GetComponent lookups** — the "cheap individually × high frequency = steady GC pressure" class.
  Items 1/2/4 give the biggest payoff, are localized changes, and can copy existing scratch/cache patterns directly.
- **Algorithm-level**: All current costs are benign (an 8-missile salvo at Combat speed is a few hundred pair broadphases per second
  and a few dozen pure guidance calls, nowhere near a bottleneck). Only 3 incremental items are worth doing now (15/16/17,
  all natural extensions of existing architecture); items 20–23 are **deferred backlog** that only bite at scale (N≥32 swarms, multi-volley engagements,
  Fast-speed frame drops) — record their evolution paths now and act when triggers appear.

---

## High Priority: Per-Physics-Step Hot Paths

### 1. `GetGroupPropulsionSource` Creates a Fresh Aggregator on Every Call ⭐ Recommended First Fix

- **Location**: `SpaceGameComp.cs:2479` (`new GroupPropulsionAggregator(group, this)`)
- **Problem**: Multi-entity groups (merged salvos / multi-entity ships) allocate a new aggregator on every call; first access to
  `Networks` on the new instance inevitably triggers `BuildNetworks()` (`GroupPropulsionAggregator.cs:44`,
  nested loops + list allocations).
- **Call frequency**:
  - Once per burning group per step: `ComputeGroupPhysics`, `SpaceGameComp.cs:738`
  - **Once more per propellant slice** on the main thread: `ConsumeGroupPropellant` (`SpaceGameComp.cs:2428`),
    called per slice by `UpdateAllMovements` (`SpaceGameComp.cs:1307`)
  - Once per missile per step: `TickAttack` burnout pre-check (`AutonomousVehicleManager.cs:630`)
  - Burnout evaluation `EffectiveVe` (`SpaceGameComp.cs:1319`, low frequency)
- **Scale**: Hundreds of allocations + network rebuilds per second during an N=8 salvo.
- **Direction**: Cache the aggregator instance on a group field and dirty it on entity add/remove (`AddEntity`/`RemoveEntity`)
  — the aggregator already has a `dirty` pattern, so semantics align directly. The comment saying "create fresh each time" was for parallel read-only safety;
  once cached, ensure the parallel physics section only reads `Networks` (already the enforced discipline per `SpaceGameComp.cs:2463` comment).
- **Risk**: Low-medium. Must confirm the parallel section never mutates internal aggregator state.

### 2. Fixed Per-Step Container Allocations in `UpdateAllMovements`

- **Location**: `SpaceGameComp.cs:1262` (`new List<SpaceEntityGroup>(groups.Count)`),
  `:1269` (`new GroupPhysicsResult[]`), `:1284` (`new List<int>()`)
- **Problem**: Allocates three containers every physics step. PERF-5 already added sequential fallback (<32 groups run sequentially),
  but the sequential path's buffers are still reallocated every step.
- **Direction**: Field-level scratch reuse (retain capacity, call `Clear()` each step).
- **Risk**: Low.

### 3. `new List<ThrustSlice>` Per Burning Group Per Step

- **Location**: `SpaceGameComp.cs:741` (`ComputeGroupPhysics`, physics section),
  `SpaceGameComp.cs:1154` (`ApplySteering`)
- **Problem**: Slice lists are consumed only within the current step (`:1301-1311` per-slice deduction) yet newly allocated every step.
- **Direction**: Group-level reuse or caller-supplied buffer. Each group in the parallel section just needs its own exclusive list
  (`GroupPhysicsResult.ActiveSlices` passed by reference; no need to retain after main-thread consumption).
- **Risk**: Low.

### 4. `new HashSet<int>` Every Step in `CheckShipCollisions` ⭐ Easy Win

- **Location**: `CombatManager.cs:693` (`destroyedMissiles`)
- **Problem**: Allocates an empty HashSet every physics step even with zero missiles in play.
- **Direction**: Mirror the existing precedent in the same file, `pairScratch` (`CombatManager.cs:26`) —
  field-level reuse, `Clear()` at step start.
- **Risk**: Very low.

### 5. Repeated `GetComponent` Lookups Across Per-Step Paths

RimWorld's `GetComponent<T>` is a linear scan over the component table. Components do not change during a game's lifetime,
so cache them in fields (lazy init, refreshed after `LoadedGame`).

| Call Site | Frequency |
|---|---|
| `CombatManager.cs:387` `CheckProjectileCollision` → `GetCombatGrid()` | per projectile per step |
| `CombatManager.cs:443` `CheckSegmentGroupHit` → `GetSpaceGameComp()` | per candidate group per step |
| `CombatGrid.cs:113` `GetFrameId` → `GetComponent<CelestialBodyManager>` | per ship per sync per step |
| `CombatGrid.cs:237` `GetGroupWorldBounds` → `GetComponent<SpaceGameComp>` | per moving ship per step |
| `CombatManager.cs:222-228` `ManageProjectileTimeScale` | 2× per step |
| `SpaceGameComp.cs:663, 674, 675` `GameComponentTick` | 3× per step |
| `TargetingSystem.cs:19` `Update` | 1× per step in combat |
| `CombatManager.cs:821` inside overlap pair loop → `BoardingManager` | per overlapping pair |
| `CombatManager.cs:520` after AABB hit → `AutonomousVehicleManager` | per AABB hit |

- **Direction**: Cache cross-references inside each component (`SpaceGameComp` ↔ `CombatManager` ↔ `CombatGrid` ↔
  `AVM` ↔ `BoardingManager`). `CombatGrid.GetFrameId` can cache
  `CelestialBodyManager` in an instance field (immutable after construction).
- **Risk**: Low; invalidate and rebuild when `Current.Game` changes (new game / load save).

---

## Medium Priority: Missile Paths and Lower-Frequency Hotspots

### 6. Duplicate Queries Per Missile Per Step in `TickAttack`

- **Location**: `AutonomousVehicleManager.cs`
- **Problem**:
  - `DefDatabase<MissileDef>.GetNamedSilentFail(rec.missileDefName)` (`:492`)
    looks up the Def by string every step — cache in `VehicleRecord` (field populated at launch).
  - `GroupRadius(target)` called up to 3× per step (`:549, :589, :651`), iterating all target entities each time
    + `GetWorldAabb` (entity side has per-tick caching, but iteration and half-diagonal math repeat every step).
    Scales as O(missiles × 3 × entities)/step with multiple incoming missiles vs large target groups.
- **Direction**: Cache `GroupRadius` per tick on the group (same lazy-cache pattern as `SpaceEntity.GetWorldAabb`'s
  `cachedAabbTick`, invalidated on attitude/entity changes).
- **Risk**: Low.

### 7. `GetGroupWeapons` Allocates a New Empty List When Unregistered

- **Location**: `CombatManager.cs:1497`; caller `TargetingSystem.cs:89` (per group per step)
- **Problem**: In Lite, `groupWeapons` is always empty (§5.5 cut); when combat is active,
  `EngageTarget` receives a freshly allocated empty List per group per step.
- **Direction**: Return a shared static read-only empty instance.
- **Risk**: Very low (callers iterate read-only).

### 8. Celestial Body Positions Lack Per-Tick Caching

- **Location**: `CelestialBodyManager.cs:276-302` (`GetBodyWorldPosition` recurses parent chain,
  recomputing Cos/Sin each time); consumer `ComputeProjectileGravity` (`CombatGrid.cs:507-533`)
  calls it per projectile per step × per attractor.
- **Current state**: Attractor list is already cached per tick (`CombatGrid.cs:513`), positions are not.
- **Direction**: Cache world position/velocity by `(bodyId, tick)` or full table per tick,
  refreshed at the same cadence as the attractor cache.
- **Risk**: Low.

### 9. `TickDifferenceSync` Is O(T²)

- **Location**: `CompPropellantTank.cs:114` (inner leader-selection loop `:130-135`,
  plus two O(T) sum/distribute passes), running every tick on every station map.
- **Scale**: T tanks → ~T²/2 comparisons per tick; at T=200 that is tens of thousands per tick at 60 ticks/s.
- **Direction**: Group-cache by `PropellantDef` (refreshed on `RegisterToMap`/destroy),
  making leader selection O(def count).
- **Risk**: Low.

### 10. `recA/recB` Fetched Before Swept-Box Rejection

- **Location**: `CombatManager.cs:756-757` (`GetRecord` × 2), placed before `sweptHit` check
  (`:752` → `:774` continue); broadphase at `:727` already queried once.
- **Scale**: Most pairs exit on swept-box miss, wasting 2 dictionary lookups per pair per step.
- **Direction**: Move after `sweptHit` passes; reuse the `anyMissile` result from broadphase.
- **Risk**: Very low (pure reordering; check `pairHasMissile` dependency).

---

## Low Priority: Per-Frame UI and Robustness

### 11. World View Per-Frame Allocations

- **Location**: `SpaceGroupVisualManager.cs` (`WorldRenderer_DrawWorldLayers_Postfix`,
  every frame rendering the world; OnGUI postfix ≥2× per frame)
- **Problem**:
  - `GetAllGroups().ToList()` (`:143`) copies the list every frame (iteration-only; can foreach directly).
  - `new HashSet<int>` Earth-system set (`:147`) rebuilt every frame.
  - Selected group's orbit path rebuilt every frame: `OrbitMath.GetOrbitPoints(pos, vel, 60)` + `ConvertAll`
    dual 60-point lists (`:210-214`; same for circular `GetCircularOrbitPointsUnity` `:201`).
  - Info panel `string.Format` (starting `:898`) multiple times per frame in OnGUI.
- **Direction**: Cache orbit points by `(group, orbit state fingerprint)`; iterate directly / reuse collections for the rest.
- **Risk**: Low.

### 12. PFView Main Tab Per-Frame `new HashSet<int>`

- **Location**: `MainTabWindow_PFView.cs:623` (`GetLocalSystemBodyIds`, called every frame via `:667`);
  same pattern at `:793, :1065, :1206`.
- **Direction**: Field reuse + per-frame `Clear()`.
- **Risk**: Very low.

### 13. `CelestialBodyLayerManager` Per-Frame Retry Risk

- **Location**: `CelestialBodyLayerManager.cs:112-120` (`GameComponentUpdate`)
- **Problem**: While `!layersRegistered`, calls `TryRegisterExistingLayers` every frame
  (contains multiple `Log.Message` calls and reflection `AccessTools.Field`). If a save never succeeds,
  this becomes per-frame log spam + reflection overhead.
- **Direction**: Rate-limit the failure path (e.g., once per 600 ticks) or give up after N attempts.
- **Risk**: Very low.

### 14. Per-Building Per-Tick `GetComponent`

- **Location**: `CompMissileLauncher.cs:117` (queries `SpaceGameComp` per launcher building per tick),
  `CompPropellantTank.cs:122` (queries `SpaceMapComp` per map per tick).
- **Scale**: Small, but same pattern as item 5 — clean up together.
- **Risk**: Very low.

---

# Algorithm / Design-Level (Round 2 Audit, 2026-09-09)

## Complexity Structure Overview

Fixed cost per physics step (Normal: 30 steps/s; Combat: real-time 30 steps/s, dt=1/30 s single substep; Fast:
30 steps/s × 8 substeps, advancing 16 s per step):

```
O(S·同步 + M·制导 + P·弹道 + M²/2·碰撞对)     S=船组数 M=导弹数 P=射弹数
 + O(燃烧组 × 网络×6轴) 推力枚举              网络级聚合已做（GetThrustAlong），
                                             仅 GetManualThrustAlong 逐引擎
 + O(非圆轨组 × 8子步 × B) N体积分            B=引力源数（<10）
```

Scale baseline: when M≤16, S≤a few dozen, and E (entities per group)≤50, everything is imperceptible;
section 3 starts becoming visible at **N≥32 swarms / multi-volley crossfire / large-fleet collisions**.

## Do Now (All Natural Extensions of Existing Architecture)

### 15. Explosion AoE Full-Scene Scan → Use Grid ⭐ Highest Algorithm-Level ROI

- **Location**: `CombatManager.cs:1195` (`ApplyExplosionDamage` iterates `GetAllGroups()`
  across the entire scene + 100 km sphere broadphase margin + nested entity×part loop inside hit groups); same pattern for explosion impulse (starting `:1256`).
- **Problem**: Every warhead detonation is O(all groups × entities × parts); chain detonations on the same target rescan the whole scene each time.
  The 100 km margin also pulls distant groups into candidates.
- **Direction**: Switch to `CombatGrid.CollectShipsInCube(R+margin)` — the grid already exists and
  directed energy already uses it (`CombatManager.cs:2811`), completing existing architecture rather than inventing a new design.
  Collapses cost from O(total fleet) to O(within blast radius), decoupling detonation count from fleet size.
- **Risk**: Low. Ensure coverage matches sphere filtering (cube is a conservative superset; caller performs sphere filter).

### 16. Reference-Frame Transform Caching (Once Per Entity Per Tick)

- **Location**: `CombatManager.cs:496-498` — computes
  `DQuaternion.Inverse(FromQuaternion(Rotation))` + 2 quaternion rotations per projectile per candidate entity;
  `ResolveEntityContacts` calls `GetWorldAabb` per entity per pair (entity side has per-tick caching,
  but iteration and half-diagonal math repeat per pair).
- **Direction**: Extend `SpaceEntity.cachedAabbTick`: lazily cache inverse quaternion +
  rotated AABB per tick, invalidated on attitude change (`SetRotation` already has an invalidation hook).
  Against large fleets under swarm fire, collapses "per projectile per entity" rotations into "per entity per tick."
- **Risk**: Low (multiple precedents for the same pattern).

### 17. Guidance Control-Law Rate Reduction (Parameter-Level Change, High Gain)

- **Location**: `MissileGuidanceCore.ComputeStep` (per missile per step);
  caller `AutonomousVehicleManager.TickAttack` (`:650`).
- **Rationale**: Missile maneuver time constants are on the order of seconds (turn ~1.35 s, cross-track correction ~0.85 s, per code comments),
  so control frequency far exceeds maneuver bandwidth. Recomputing every 2–4 physics steps and holding the previous dv direction in between
  preserves hit semantics; cross-step `minSurfaceDist` state is unaffected.
- **Bonus**: First step of item 20's evolution path (lightweight cruise phase), independently deliverable.
- **Risk**: Low-medium — geometric-miss check (`lostMargin` based on per-step `minSurfaceDist` updates) becomes coarser;
  recalibrate using the 33-case pure-test flight sim (validation asset already exists).

### 18. Target Selection Rate Reduction

- **Location**: `TargetingSystem.Update` (`TargetingSystem.cs:22-59`) — during combat, runs coarse-grid neighborhood query + scoring
  for every group every step.
- **Rationale**: Target-switching cadence is governed by weapon cooldowns; 0.5 Hz (every 30–60 ticks) is ample.
  Divides S-group same-cell brawls by 10–30×.
- **Risk**: Very low.

### 19. Unbounded Gooding Convergence Loop / NaN Hang (Robustness) ⭐ A Few Lines

- **Location**: `Gooding.cs:344-350` — `do {...} while (T != TOLD)` has **no iteration cap**;
  `:384-404` uses the same pattern but has an `I < N` fallback.
- **Problem**: Exact double-equality termination faithfully ports Gooding's 1990 Fortran, reaching a fixed point on normal inputs;
  however, **when NaN propagates, `NaN != NaN` is always true → infinite loop hanging the UI thread** (planner is
  event-driven, freezing the whole game). Degenerate geometry (coplanar / zero angular momentum / extreme semi-major axis) is precisely what players test in the planner.
- **Direction**: Add an iteration cap (e.g., 100) + NaN check to both loops, taking the failure branch on overflow
  (reusing the planner's existing BLOCKED message path).
- **Risk**: Very low.

## Scaling Backlog (Record Path Now, Act Only When Triggered)

> Trigger conditions: swarms N≥32 / multi-volley crossfire / Fast-speed frame drops / large-fleet (E≥50) collisions.
> **Do not touch before triggers hit** — zero payoff at current scale and all touch semantics.

### 20. Modeling Cost of Missile = Standalone Group (Largest Structural Lever)

Entering terminal control dissociates into N single-entity groups (`AutonomousVehicleManager.cs:577` DissociateVolley),
enrolling every missile in **all** per-group systems: parallel physics integration, per-step StartBurn/EndBurn
state machine, SyncAllShipsToGrid (coarse sync + fine multi-cell registration), EnumerateShipPairs candidates,
and TickAttack's per-step Def lookup / GroupRadius full-entity loop / fresh aggregator. High constant cost per missile per step
(dozens of dict ops + several allocations), scaling linearly in M and quadratically (M²) into collision pairs.

Evolution paths ordered by invasiveness (① split out as item 17, independently deliverable):

| Option | Content | Invasiveness | Notes |
|---|---|---|---|
| ① Control-law rate reduction | See item 17 | Parameter-level | Recalibrate with 33-case sim |
| ② Lightweight cruise phase | Beyond homing boundary, demote to ballistic particle (ProjectileInstance-style integration + guidance check every N steps); promote to group only in terminal phase | Medium (dual-representation transition) | Cruise phase doesn't ignite anyway; saves only per-group system overhead |
| ③ Keep formation intact | Retain 1 group with N entities (aggregator already supports it), adding only per-entity terminal-activation radius | Large (gameplay architecture) | **Requires gameplay sign-off**: stagger/geometric-miss semantics need redesign; members share nearly identical orbits, so group-level guidance + per-entity offset covers most cases |

### 21. Sphere-Filter Exemption for Missile Pairs → Segment–Sphere Broadphase

- **Location**: `CombatManager.cs:725-730` — sphere bounding broadphase exempts missile pairs (valid reason:
  end-of-step distance fails for single-step pass-through, confirmed by 09-07 logs). Consequence: M²/2 pairs among M same-cell missiles all run
  swept boxes + `ResolveEntityContacts` O(E_x×E_y) segment checks (`:2124-2148`).
- **Direction**: Don't restore the sphere filter; **swap the broadphase geometry** — segment–sphere test (segment vs target swept sphere,
  capsule simplification) is analytically sound with no end-of-step false rejection; only survivors proceed to AABB verification.
  Preserves "time-aligned verification is authoritative" while turning "exemption" into a "cheaper necessary condition."
- **Risk**: Medium. Broadphase geometry replacement needs test guardrails (SlabMath unit-test culture fits cleanly).

### 22. Zero-Allocation Discipline in Parallel Sections

- **Location**: `Parallel.For` (`SpaceGameComp.cs:1278`, triggers at ≥32 groups) body currently allocates aggregators
  (item 1) + ThrustSlice lists (item 3) + per-slice rebuilds.
- **Principle**: Zero heap allocations inside parallel loop bodies — PERF-5 is already moving this way; aggregator caching is the last remaining
  allocation source. Document this convention in code comments so new code follows it.

### 23. Fast Speed = 8× Physics Cost (Observation Only)

- **Location**: `TimeScaleManager.cs:91` (SubSteps=8) → non-circular groups run 8×
  `MultiBodyAccelJerk` + `ThirdOrderTaylorStep` per step (`SpaceGameComp.cs:962-996`),
  and station-keeping `dvRate` (`:1023`) is multiplied identically.
- **Assessment**: Sound design (required for accuracy). Note that Fast travel is the mod's heaviest physics moment
  (Combat speed is actually lighter: dt=1/30 s single substep). If Fast ever drops frames, first lower station-keeping updates
  to once per 8 substeps (slow-varying quantity).
- **Action**: Record only; do not touch.

---

## Already Meeting Standards (No Need to Re-Flag in Future Audits)

- **Fine grid (`CombatGrid.cs`)**: zero-alloc box comparison in `CoverBox` (`:180`), `pairScratch`
  ship-pair dedup reuse (`:297`), empty-cell TTL queue dedup + 20% trim + 600t full sweep
  (`DrainEmptyCells :542`), dynamic `maxSteps` DDA traversal (`:416`).
- **Caching architecture**: `SpaceEntity.GetWorldAabb` per-tick lazy cache (`SpaceEntity.cs:103`),
  `SpaceEntityGroup` circular-orbit analytic position/velocity per-tick lazy cache
  (`SpaceEntityGroup.cs:180-186`, with hit/miss counters),
  `CelestialBodyDef.GetOrbitFrame` cache (`CelestialBodyDef.cs:79`),
  attractor list per-tick cache (`CombatGrid.cs:513`).
- **Parallel physics**: `GroupPhysicsResult` is a struct (zero heap alloc in parallel region) + PERF-5 small-scale
  sequential fallback (`SpaceGameComp.cs:1262-1282`); impulse accumulate-then-apply on main thread removes order dependence.
- **Collision chain**: sphere-bound `sqrMagnitude` broadphase → swept inflated box (current ∪ previous step) → group-level
  collision cache `GetOrBuildCollisionCache` → missile-pair exemption; clear hierarchy and ample early exits.
- **Pure guidance core**: `MissileGuidanceCore` is all structs, zero allocation; `DQuaternion` pure struct
  math (`DVector3.cs:241`).
- **Rendering**: pooled projectile spheres (`Window_SpaceBattleView3D.cs:386-404`);
  PFView meshes/materials built once as static assets.
- **Logging discipline**: all debug logs gated (`DebugDetailed*`) + rate-limited; probes off by default
  (`DebugProjectileProbeInterval = 0`); perf timers isolated behind `#if DEBUG`.
- **Harmony patches**: all target launch-pipeline methods; no vanilla per-frame hot methods touched.

Algorithm/design assessment:

- **Sound architectural decisions**: all per-physics-step consumers run after physics advances (eliminating 2 s ≈ 5 km same-tick
  desync), salvo approach A (fuel lives on entities, eliminating O(N) bookkeeping entirely), circular-orbit analytic function +
  per-tick lazy cache (most frequent query O(1)), physics/render state separation + Combat interpolation cache.
- **Complexity decoupled from scale**: two-level coarse/fine grid + DDA traversal — collision cost does not grow with empty cells or fleet size;
  thrust enumeration pre-aggregated at network level (`GetThrustAlong` scans only networks × 6 axes, not individual engines).
- **Validation asset**: `MissileGuidanceCore` 33-case pure-test flight sim — any control-law recalibration
  (item 17) already has a regression guardrail.

---

## Addendum (2026-09-14, From Checking "Did Fixes Make Optimization Worse?")

### 24. `GetBodyLocalPosition/Velocity` Lacks `(bodyId, tick)` Cache ⭐ Same Family as Item 8

- **Background**: Item 8 fixed the **world-frame** variant (`GetBodyWorldPosition`, counted by probe ⑧). The **local-frame** variant
  `GetBodyLocalPosition/Velocity` (`CelestialBodyManager.cs`) **had no cache** — yet post-A0 group gravity fields
  (`CollectSystemSources`) call it once per child body for **every group every step**.
- **Current state**: Within the same tick, **the same Moon is recomputed once per group** (N groups × bodies × 2 trig/pos + 2/vel).
  Observed scale: 21 groups × 2 bodies × 60 steps/s ≈ 2,500 trig calls/s — **very small in absolute terms**, and the old implementation
  (`MultiBodyAccelJerk` → also queried per group per step) had the same duplication — **not introduced by this batch**.
- **Direction**: Mirror item 8 / probe ⑧ with a `(bodyId, tick)` cache (`GetBodyLocalPosition` is a pure function of `(bodyId, tick)` with
  orbital parameters from static Defs, safe to cache); cuts that work to 1/N. ~10 lines.
- **Risk**: Low (same shape as item 8; `GetOrbitFrame` is already cached by PERF-2, so this saves 2 sin/cos + a few multiply-adds).
- **Trigger**: When group count scales up (>100) or squeezing per-step hot paths.

**✅ Implemented (2026-09-14)**:
- `CelestialBodyManager`: Wrapped `GetBodyLocalPosition/Velocity` in `bodyLocalPosCache/bodyLocalVelCache`
  (`Dictionary<int,(double tick, DVector3)>`, matching item 8's world-frame cache); cache lives on this GameComponent
  (one per save) and is cleared alongside the world-frame cache in `EnsureInitialized()` — loading a save resets `initialized` to false,
  and because cache hits use exact tick equality, loading an older save can rewind ticks to previously cached values, so clearing is mandatory.
- **Opportunistic formula consolidation**: The private world-frame recursive `GetBodyWorldPosition/Velocity(CelestialBodyDef,tick)`
  previously **inlined the same phase formula** (4th copy). Extracted `GetBodyLocalPositionCore/VelocityCore` as the
  **single source of truth**, and had world recursion call it (same single-source principle as A1).
- **New observability**: Probe ㉔ (`BodyLocalHits/Misses` + shadow compare). Criterion: **misses ≈ child bodies × steps**
  (previously × groups), so hit/miss ≈ groups requesting the field in the same system − 1; shadow recomputes without cache on **hits** and
  compares bit-for-bit (tolerance 0, identical Double formula must match bit-for-bit → mismatch can only mean stale cache). Dedicated line in acceptance verdict block
  and included in progress logs.
- **One deliberate exception**: The local cache does **not** bucket by tick domain. Callers on `realTick` and `physicsTick` share
  the same cache → alternating calls **lower hit rate but cannot return wrong values** (hit requires bitwise tick equality). Hot paths (group
  gravity in physics steps) all share the same `physicsTick`, so hot-path hit rate is unaffected.

**⚠️ Caught a real bug on the very first run (2026-09-14, worth recording separately)**: v1 wrote the cache as
`Dictionary<int,(double tick, DVector3 v)>` — **a 32-byte value-type tuple copied field by field; writes are not atomic**,
while group physics runs in `Parallel.For` (from `PARALLEL_PHYSICS_MIN_GROUPS=32`). Consequence: readers could observe
**torn reads** with "new tick, previous position components." Observed 3 times in-game (body 2 = Moon, t=509.033 /
525.100 / 526.800, Δ=5.3 / 15.8 / 31.5 m), all caught by probe ㉔'s shadow compare.
- **Why tearing rather than formula error is certain**: Hit condition is **bitwise-equal** `tick`, and `GetBodyLocalPosition` is a
  **pure function** of `(bodyId, tick)` — same tick must yield the same result. So "hit yet different value" can mathematically only come from
  the write mechanism, not the algorithm.
- **Offline repro (pure test, same workload)**: Old `Dictionary` + value-type tuple → **6.56M hits / 1,585 torn reads**;
  new design → **168.7M hits / 0 torn reads**.
- **Fix**: Extracted cache into pure type `Base/Orbital/BodySampleCache.cs` with two hard rules —
  ① **Value payload is an immutable reference object**, and slots perform a single **reference assignment** (guaranteed atomic by .NET) ⇒ readers always see a complete
  "(tick, pos, vel) from one write"; ② **Slots are array indices, not dictionary keys** (bodyId→slot map fixed at init,
  read-only thereafter) ⇒ **zero dictionary writes during concurrency** (concurrent `Dictionary` writes don't just tear; they lose updates and corrupt bucket chains).
  Switched all four caches (world/local × pos/vel) to it, merging pos and vel into one sample
  (hot path queries them in pairs anyway, halving misses).
- **Fixed a sibling race in the same batch (PERF-3 leftover)**: `CelestialBodyDef.EnsureOrbitFrame()` previously
  **set `orbitFrameCached = true` before computing refX/refY** — a racing first caller could see "flag set, basis vectors still zero"
  and get `(0,0,0)` refX, producing zero or misdirected positions. Changed to **write values first, set flag last**, marking the flag `volatile`.
- **Verified fixed in-game (2026-09-14 rerun, 8/8 PASS)**: ㉔ **182,796 shadow checks, 0 mismatches** (previous run on same machine/flow had 3 torn reads);
  hit/miss jumped from **8.0:1** before fix to **13.9:1** (structural signature of pos+vel sharing one miss, also proving the new DLL ran).
- **Test asset**: `BodySampleCacheTests` (3 cases, pure tests hammering the production type directly) — multiple writers repeatedly writing the same tick (simulating
  N groups querying one tick in a physics step) + multiple readers asserting "hit ⇒ value belongs to that tick": **168.7M hits, 0 torn reads**.

### 25. Missing "Per-Physics-Step Wall-Clock" Probe — Regressions Can Only Be Corroborated by Counts, Not Falsified

- **Background**: After finishing this batch (A0/A1/A2/A5a/A5b), checking "did anything get worse?" revealed that logs and probes contained **only counts**
  (reused/hits/mismatches…), with **no per-step timings** — so "frame time didn't change" could only be inferred from code structure + cache readings,
  not demonstrated before/after.
- **Current assessment (structural inference, not measured)**: **No regression** — only A0 (group physics) and A2 (projectiles) touch hot paths:
  A0 does the **same** trig count per step (calling the same two methods on the same body set); A2 lowers warhead gravity from **every physics step** to
  **every 2 physics seconds** (1/120 at Combat speed; gravity eval was the priciest part there) → **clear win**; A5a turns `Alloc*`
  O(n) scan → O(1); A5b only adds one unregister on missile death; new probes all sit behind `PerfProbe.Enabled`
  (single static bool read during normal play, **zero overhead**). Circular groups without station-keeping still do **no gravity computation**
  (cost profile deliberately preserved).
- **Direction**: Add a lightweight probe — average µs/step, plus share of the "group gravity field" segment; run **fixed scenarios once each** for before/after comparison.
- **Trigger**: Next time performance regression is suspected, or when items 17/18 (control-law / targeting rate reduction) need a baseline.

**✅ Implemented (2026-09-14)**: Probe ㉖ (`PerfProbe.StepClock*` / `GravityClock*`)
- **Definitions**: ① **Full step** = one `UpdateAllMovements` inside `SpaceGameComp.Tick` (steering + impulse + group physics + dissipation);
  ② **Gravity segment** = `CollectSystemSources + FieldAccelJerk`, **timed only at the physics-step call site**
  (`ComputeGroupFieldAccelJerk(..., timeSegment: true)`) — `RebuildCombatCache` calls the same method outside the physics-step
  cadence and would pollute "µs/step." Reports: steps / avg µs/step / **slowest single step** (sole source for spikes) / gravity segment
  µs/step / % of full step / sample segments per step (= avg group count).
- **Implementation notes**: Accumulate **raw Stopwatch timestamp deltas** (convert to µs only at report time to avoid integer-division rounding drift);
  use `Interlocked` for the gravity segment (group physics runs in `Parallel.For`, plain `++` drops counts); pair start/stop off a step-start `Enabled`
  snapshot (mid-step Gizmo toggle won't leave unmatched samples); cleared in `Reset()` so acceptance verdict numbers belong strictly to that run.
- **Reading caveat**: In parallel mode (groups ≥ threshold), the "gravity segment" is the **sum of per-group segments** and can exceed wall-clock step time — that's parallelism, not a bug,
  which is why "segments/step" is reported alongside it to show average group count. On Windows `Stopwatch.Frequency=1e7` (100 ns resolution);
  a single group's gravity segment may be only a few µs, so keep resolution in mind.
- **How to compare before/after**: **Run the exact same fixed scenario once each** (same phase selection, 1x speed) and compare line ㉖.
  Older DLLs are available in git: export with `git show <old-commit>:1.6/Assemblies/PioneerFrameworkLite.dll` and swap in.
  Note scope — `38a5b59` is the last commit **before** this batch (A0/A1/A2/A5a/A5b), so comparing against it yields the **whole-batch** delta;
  isolating 24/25 alone requires keeping a pre-landing DLL copy (not saved this time; copy first next time).
  Also don't treat this number as "absolute performance": it varies by machine, scenario, and group count — only **same-scenario, same-machine** comparisons are meaningful.
- **Not a gate**: ㉖ is observational only and excluded from PASS/FAIL conditions (its job is "visibility," not "gating").

**📊 First readings (2026-09-14 in-game, verdict block of the 8/8 one-click run) — use this line as baseline for future perf work**:
- Verdict block: `步数=1405 平均=199.2µs/步 最慢=6859.7µs｜引力场段=17.0µs/步 占整步=8.5%（采样 14.8 段/步）`
- Final periodic summary (at 3,805 steps, more groups): `平均=288.1µs/步 最慢=7091.0µs｜引力场段=29.1µs/步 占 10.1%（采样 25.5 段/步）`
- **How to read these two pairs**: They grow with group count (steps 1405→3805: avg 199→288 µs, gravity 17→29 µs),
  so **comparisons must match the same scenario and group-count scale**; gravity share stayed stable at **8–10%** (remainder is steering/impulse/dissipation/writeback).
- **Slowest single step ≈ 6.9–7.1 ms (~29× average)**: sole source of spikes, and one is enough — usually caused by
  scenario deployment / GC / first-hit lazy init. **Looking at averages hides it**, which is why the "slowest step" field exists.
- **First reading ≠ before/after comparison**: this run only gave the "after" value; to compare, export the old DLL as above and rerun the same fixed scenario.
- **Second run readings (same day, same 8/8 flow, same machine)**: Verdict block `步数=1518 平均=213.4µs/步 最慢=10794.2µs｜引力场段=20.3µs/步 占 9.5%（16.6 段/步）`;
  at 3,768 steps: `平均=289.4µs/步 最慢=10794.2µs｜引力场段 29.4µs/步 占 10.2%（24.8 段/步）`.
  Comparison: **averages closely reproduce** (199/288 vs 213/289 µs, within group-count and timing noise), **peaks do not** (6.86–7.09 ms vs 10.79 ms)
  — peaks are inherently noisy (GC / scenario spawn / lazy init), which is why they are reported separately.
- **Peaks are now pinpointed**: the `最慢` field now includes **step index + real tick** (`StepTicksMaxAtStep/AtTick`),
  so the next run can immediately tell whether a 10.8 ms spike was scenario spawn or a steady-state step, no more guessing.

---

## Recommended Implementation Order

1. **Statement-level 1** (aggregator cache) — highest payoff, salvo/burn hot path
2. **Statement-level 2, 3, 4** (per-step scratch reuse) — change in one batch, unified pattern
3. **Statement-level 5, 14** (`GetComponent` field caching) — clean all call sites in one sweep
4. **Algorithm-level 15, 16** (grid AoE, reference-frame cache) — extend existing architecture, direct payoff
5. **Algorithm-level 19** (Gooding iteration cap + NaN guard) — a few lines, standalone small fix
6. **Statement-level 6, 7, 10** (small missile-path tweaks) — tiny diffs, local semantics
7. **Algorithm-level 17, 18** (control-law / targeting rate reduction) — 17 needs 33-case sim recalibration, 18 is standalone
8. **Statement-level 8, 9** (body position cache, tank grouping) — independent features, verify separately
9. **Statement-level 11–13** (UI / robustness) — do when free
10. **Unscheduled backlog**: Algorithm-level 20②③, 21, 22, 23 — wait for trigger conditions
    (swarms N≥32 / multi-volley engagements / Fast frame drops / large-fleet collisions);
    20③ needs gameplay sign-off first.

After each fix run the existing regressions: ramming test (1.5 km N=1 new log format), salvo volley → dissociation N=8,
and turret duel, confirming hit chains and log formats are unchanged. For item 17 also run the missile guidance pure-test sim
(33 cases) to confirm convergence shape is unchanged.

---

## New Backlog (2026-09-19, Cost of Burn-Executor Rework)

**Background**: To fix "model ≠ executor," this round changed the burn executor to:
① recompute burn direction **every step** (previously refreshed on a 2° cadence); ② **command constant acceleration** (`a_cmd = Δv/t_b`, throttle scaled by `a_cmd/(F/m)`);
③ **ignition phase sweep** in the forward model. Physics now aligns (model ≡ executor, measured |v| diff 0.25% end-to-end), at the following costs:

| ID | Location | Cost | When to Fix |
|---|---|---|---|
| P26 | `SpaceGameComp` burn-direction refresh (per step) | Once per **burning group per physics step**: `OrbitAdapter.TryToOrbitView` + `StateAtUT` (= construct one `OrbitView` + one `Shepperd` solve). Previously once per ~40 s ⇒ now ~20× frequency. **Never measured** (estimated µs-scale). | When simultaneous burning groups scale up (swarms/multi-volley), measure `PerfProbe` physics share first |
| P27 | Ignition phase sweep (per maneuver) | 7 steps × `BurnArc.TryPredict` (400-step RK4 each) ≈ 1–2 ms, **once per maneuver**. | Can leave untouched unless maneuver count explodes (swarms) |
| P28 | Burn-phase diagnostics (every 10 s) | Each line invokes an adapter call + multiple `GetGroupMass`; worth it during debug, should be toggleable long-term | Same batch as P26 |

**Criterion (same source as existing stop criteria)**: "sensing/diagnostics + burn-direction refresh" < 1% of physics-step wall clock, and circuit breaker never trips.
**Note**: P26 is **time bought for correctness** (direction quantization eats 1% of invariants and multiples of eccentricity) — do NOT revert the cadence to save time ✗ —
if it truly needs optimization, change it to "**recompute only when direction changes past a threshold**" (preserving correctness while cutting frequency), not back to a fixed cadence.

---

## Sequel (2026-09-26): MJ Port Integration Optimization = Landing P26 / P28 & P29–P34

**Following P26/P27/P28 above, the next batch slots in here ⇒ implementation basis = repo-root `MJ-Port-Integration-Optimization-Plan-20260926.md`.**

One-line status: **the ported MJ library itself is not the cost center — the seam is** — MJ code on the live path is all pure structs, pure functions, zero allocations;
what actually costs time is ① P28, a diagnostic instrument that could be turned off staying live in production (6 Hz at 1x / ~24 Hz at Fast, each ≤400 RK4 steps + 5–7 iterative solves + 3 file I/O ops),
② `MakePlan` spikes (≤4,320 Lambert solves, including throwing/catching exceptions on every infeasible case, measured 5.4–8.3 ms),
③ host adapter layer computing what already exists a second time (rebuilding `OrbitView` on every call, back-to-back duplicate `GetComponent` lookups).

**Three frozen constraints** (§0.2 of that plan): F1 `ThirdParty/MechJebLib/**` must have an empty `diff` vs upstream ⇒ **all optimizations live strictly on the host side**;
F2 `ODE/` is an acceptance-layer numerical reference, not allowed in production; F3 port surface is net48-only.
**Sole exception**: `Base/Orbital/TwoImpulseTransfer.cs` (MJ namespace, our directory, editable).
**Existing ruling carried over**: P26 refresh cadence **must not be reverted** ("time bought for correctness").

**Queued items**: P29 measure `MakePlan` before editing · P30 per-frame UI memoization · P31 drop `OrbitView` construction from `OrbitMath` propagation (write bitwise diff test first)
· P32 per-frame LINQ lists in `CelestialBodyManager` · P33 stepped retry backoff · P34 duplicate propagation inside `OrbitView`.
**Recorded only, do not touch**: two coexisting Lamberts · four copies of Hohmann duration · `BurnArcCompensation` archive · `period` using `_sma` (changes last digit) and other deviations.

---

## Sequel (2026-10-02): P35 — Quadratic Growth of **Collision Pair Enumeration** at Attack Scale (Measured by Attack Perf Scenario)

**Readings** (`SwarmAttackPerfRunner` three tiers, in-game Release, block/consumer clocks):

| Tier | Groups | Physics Step `UpdateAllMovements` | **Collision & Combat** `CombatManager.OnPhysicsStepCompleted` | Full Step Block | Full Tick |
|---|---|---|---|---|---|
| Small | 210 | 905 µs | **1 370 µs** | 2 302 µs | 1 163 µs |
| Medium | 1040 | 3 838 µs | **52 621 µs** | 55 846 µs | 27 927 µs |
| Full | 2040 | 7 660 µs | **388 423 µs** | 390 741 µs | 195 375 µs |

⇒ At 2,040 groups, **collision alone = 99% of the full step block**; ×4.95 groups gave ×38 collision, ×1.96 groups gave ×7.4 ⇒ **super-linear (exponent ~2.3–2.9)**.
AVM segment 0.4 µs (no guidance in this scenario, as expected); physics step only 2%.

**Mechanism** (confirmed by code inspection, `SpatialIndexing/CombatGrid.cs`): `EnumerateShipPairs` walks the 20 km fine cells covered by each ship
and **enumerates every other ship in each cell** (`HashSet<long>` dedup) ⇒ pair count = `Σ_cell C(k,2)`, **quadratic in ships per cell**.
Our scenario spawns 50 missiles/ship within a 5 km spread ⇒ all fall into the same 20 km cell (k≈51) ⇒ ~50k pairs/step; multiplied by per-pair cost
(two `GetOrBuildCollisionCache` dict lookups + sphere broadphase; **missile-involving pairs are exempt from sphere broadphase** and take the
2026-09-07 "segment-level time-aligned verification," a few µs each) ⇒ 388 ms / 50k pairs ≈ **7.6 µs/pair**.

**⚠ User ruling (2026-10-02): NOT a "must-fix debt."** User's exact words: "The scenario I set up is already an extreme, exaggerated scenario; even the smallest tier is hard to encounter in practice"
⇒ This scenario (1,000 missiles/side) exceeds realistic engagement scale even at its **smallest tier** (5 ships + 100 missiles per side = 210 groups); P35 is downgraded to **"extreme-density ceiling + mechanism recorded on file,"**
and **trigger to fix = dense swarms genuinely appearing in real combat**, at which point density must be re-measured with real combat data (not our "5 km hugged to mothership" spawner).
(Reason for keeping on record: the mechanism is real and the location is exact; if the threat line later spawns real swarms, this saves a debugging pass.)

**When to fix (original assessment, superseded by ruling above)**: any "dense swarm" scenario (user scenario = 1,000 missiles/side is this) — **pre-existing debt, unrelated to the vision line**:
physics says "2,040 groups is fine" (7.7 ms), collision says "this density is not."
⚠ **This scenario's density may exceed real attacks** (real volleys spread along their trajectory; our missiles spawned "within 5 km of the mothership")
⇒ absolute numbers move with density, while the **mechanism** is the takeaway. (If real density ever needs measuring: add a "dispersed tier" to the scenario spreading missiles along the trajectory — **not done now**.)

**Candidate fixes (undecided, do not start editing)**: ① **Should missile–missile pairs even participate in collision** (gameplay decision; if not, cuts the vast majority of pairs directly)
② Add a **conservative** relative-motion pre-filter for missile pairs (closing rate × dt vs distance + sum of radii ⇒ O(1) rejection for most), leaving segment-level verification for survivors.
**Criterion (when fixing)**: collision segment < 10% of full step block (currently 99% under the extreme scenario).
