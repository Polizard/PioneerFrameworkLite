> [English Translation](#english-translation)

# 交接-20261104 行星际 SOI 与换系落地

> 授权：`DesignNotes/后端变更授权-20261104-行星际SOI与换系.md`（用户 GO 2026-11-03 23:59）
> 交付件：`03E097B8B3308912…`（3,248,128 B）· 仓库 = 游戏目录同哈希，已部署
> 闸门：`tools/test-all.ps1` → ALL GREEN（12/12，0 unchecked）；纯数学 1021 · 游戏 1563 · MJ 6271 · Python 27

## 1. 本批改了什么（后端，已授权）

1. `PhysicsEngine/Trajectory/SoiCheck.cs`：SOI 判定从球改**轴对齐立方体**（`max(|x|,|y|,|z|) ≤ R`）；`GuidanceInside` 仍按半径（用户裁定：引导 90% 是半径检查）。
2. `PhysicsEngine/Trajectory/FrameTransitionCore.cs`（新，纯核）：`FrameNode` / `Offset`(LCA) / `Transform` / `FindLca`。
3. `World/Ephemeris/CelestialBodyManager.cs`：
   - `GetFrameOffset(int,int,double)` + `BuildFramePath`（父链 LCA，不引入绝对帧）；
   - `CollectSystemSources` 改为以**中心天体本身**为根（修掉“帧根是恒星 ⇒ 行星帧只剩恒星”的真 bug）；恒星帧 = 该系统的所有恒星（含兄弟恒星），行星帧 = 行星 + 卫星 + 父恒星；
   - `GetSystemMembers` 不变（仍返回全部成员，供 SOI 候选/UI）。
4. `PhysicsEngine/Step/SpaceGameComp.FrameSwitch.cs`（新，partial）：
   - `CheckGroupSoi`：出 SOI 用 `positionBody + 1.01R`；进 SOI 用 `positionSystem + GetFrameOffset + 0.99R`；跳过 `IsCircularOrbit`/`landed`/`HasActiveBurn`；
   - `SwitchGroupFrame`：旧栅格 `Remove` → 设 `CelestialBodyId` → 复位 `physicsRenderPreviousPosition/Tick`、`OrbitDirty`、`IsSpatialDirty` → 新栅格 `SyncGroupToCoarseGrid`；
   - `SoiRadius` 加非有限值守卫（修多恒星 `SoiCheck` 崩溃）；`FrameStarId` 在帧根是恒星时返回该恒星 id（修临时抵消从不触发）。
5. `PhysicsEngine/Step/SpaceGameComp.cs`：`GravityScratch.transientIgnore`；`ComputeGroupFieldAccelJerk` 在 `HasActiveBurn` / `plannedManeuvers.Count>0` / `IsCircularOrbit` / `HasPendingCircularize` / `HasOrbitKeeping` 时临时抵消恒星（不写回 `ignoredGravityBodyIds`）；`CompleteMovementStep` 碰撞后接 SOI 检查。
6. `PhysicsEngine/Api/PhysicsCommands.cs`：`SwitchFrame(int groupId, int targetBodyId)`。
7. 测试：`CelestialFrameSwitchTests`（换系不改系统绝对位置/速度、渲染复位、精度模式抵消、`ignoredGravityBodyIds` opt-out 对照）、`CelestialGravitySourcesTests`（3-Planet 与 star-root 源计数）。

## 2. 判据（全绿）

- `tools/test-all.ps1` → ALL GREEN（12 steps, 0 unchecked）
- 关键读数：
  - 换系：`group=100 -> 0`，pos/vel 前后逐位相等，`physicsRenderPreviousPosition` 复位，`OrbitDirty=true`；
  - 恒星源：`star=0 sources=1:0`、`planet=1 sources=2:1,0`、3-Planet `root=0 members=3 sources=3:0,1,2`；
  - 精度抵消：`precision=2.000E-006`、`free=3.999E-006`、`diff=1.999E-006`；
  - opt-out：`keepStar=4.000E-006`、`ignoreStar=2.000E-006`、`diff=2.000E-006`；
- 确定性双构建同字节；交付件 `03E097B8…`；部署后仓库 = 游戏目录 `1.7/Assemblies/PioneerFrameworkLite.dll` 同哈希。

## 3. 回退路径

- 无 git 提交；回退 = 丢弃本批工作区改动，或按文件 `git checkout --`；新增文件可直接删：`FrameTransitionCore.cs`、`SpaceGameComp.FrameSwitch.cs`、两个测试文件。
- 数据 Def（`CelestialBodies_SolarSystem.xml` / `CelestialSystems.xml` / `CelestialVisualProfiles.xml`）的改名与赭砂条目按用户“未发布 mod 不背旧档”保留。

## 4. 未做 / 下一步

- **进游戏一键验收未跑**（用户操作）：dev mode → Debug menu → `[PFL Test]` → 一键验收。
- 多星只覆盖到 2 星兄弟源；跨星系换系（star→star）按计划 §2.4 延后。
- 90% 引导半径与立方体 SOI 的边界一致性只在台架验证；进游戏后看一次真实地月/金星转移。

## 5. 日志复查后的修复（2026-11-05 修订 · 交付 `BE0EA657…`）

首轮一键验收 FAIL（01:46 日志）：`[引力场根域]` 605 次 Δ=6.072E-002、A0 月球域 13.5%；随后 8/8 那局 A0 变成 **2959%**，由此定位真正约束（用户裁定：**所有 Group 都受恒星引力**）：

1. **位置基准**：源表必须以**帧根**（`GetReferenceFrameId`）为原点，与物理步读的 `CurrentOrbit.positionSystem` 同系；不是中心天体。（第一版改错方向，已撤销。）
2. **成员规则**：帧根 + 中心天体 + 中心的直接子 + 中心的**整条祖先链**（含父恒星）⇒ 地球表与月球表都是 `[Earth, Moon, Sun]`，所有组都含恒星。
3. **差分口径**：`ComputeFieldMinusPlan` 从“只减直接父体”改为**递归减整条父链**（月球：地球 + 太阳），太阳均匀项由此抵消；月球域回到潮汐 0.2847%（local=0.4525）。
4. **`FrameStarId`**：帧根=中心天体自身（行星）时父恒星取 `centerBody.ParentBodyId`，否则精度模式不抵消恒星。
5. **预取槽**按中心天体分（同帧根的地球/月球成员不同，不共槽）。
6. **自检电池**：地球系 3 源含太阳、影子子集加父恒星、月球域用 `CollectSystemSources(Moon)`（含太阳）+ 递归差分、地球域期望所有非白名单源之和；**闭式潮汐改为地球+太阳双项、轨道保持 `keptMoon` 累加整条父链**（2026-11-05 修，避免以后把太阳潮汐/太阳全量误报成失败）。
7. **专门回归**（`PlanetaryFrameSourceTests`）：`earth=[1,2,0]`、`moon=[1,2,0]`、`local=0.4525`、`ratio=0.2847%`（tidal=1.288E-003）。

判据：`test-all` 12/12（纯 1021 · 游戏 1568 · MJ 6271 · Python 27），确定性双构建同字节；交付件 `649E0DE0DF6BF119…`，已部署，仓库 = 游戏目录同哈希。**2026-11-05 19:15 游戏内 2/2 验收 PASS**：电池引力 35/0 + 机制 31/0；A0 子天体域 0.2813%；性能探针累计 1952 次 0.259%–0.297%（差分 0.0013–0.0019、局部 0.46–0.74）；根域影子 60/0。本批收口。

## 6. 2026-11-05 晚：帧系基准 / BOI 恒星 / 赭砂地表收口（交付 `2799E8F8…`）

1. **换系平移状态**（用户裁定：进 SOI 后在行星系参考系运算）：`SwitchGroupFrame` 把 `positionSystem/velocitySystem` 从旧帧根系搬到新帧根系（`pos += GetFrameOffset(oldFrame, newFrame)`）；`GetCentralBodyOffset` 回 `BodyFrameOffset` 帧根口径。实测换系 `|pos|` 1.33E10 → ~1.3E8。
2. **SOI 判据**：出 SOI `O(1)`（相对当前中心）；进 SOI 只在中心==帧根时遍历系统成员 `O(天体数)`；`CollectNearBandSources`：恒星帧盒外 `0<gap<0.5R` 提前计入该天体引力。
3. **BOI 内恒星引力=0**（非惯性/公转抵消）：`CollectSystemSources` 恒星祖先不再入表；`GravitySource.isUniform` 机制保留备用。地球/月球表 = 2 源（不含恒星）。
4. **赭砂地表**：`CelestialBodies_SolarSystem.xml` 加 `CompProperties_Surface`（Creation/subdiv 5）+ `CompProperties_BiomeGeneration`（`PF_MoonBiomes`）→ 世界视图层可注册；`CelestialDefaultContentTests` 对应断言更新。旧存档不补层，需新局。
5. **关键点探针**（`InterplanetaryRouteDemo.SpawnKeyPointProbes`）：7 点（Rimata 低轨/近旁/远处、日心中点、赭砂近旁/低轨/表面 10 km），日志 `[关键点]` 打印帧根/|posBody|/源表/gap。实测全部符合：A/F 小坐标、B/E gap 在带内、C/D 在带外；G7 撞击结算触发（玩家消息确认；Release 无 `[Collision]` 行因为 `PF_DIAG` 编译期切除）。

判据：子闸门（相关 52/52、内容 11/11、`validate_config.py` OK、frame-crossing PASS）；交付件 `2799E8F87B483C35…`，已部署 = 游戏同哈希。未做：世界视图旧存档补层/补建按钮未加；全量 `test-all` 本轮未跑（用户令只许子闸门）。坑：Release 的 `PF_DIAG` 会编译期切除 `[Collision]` 诊断日志——判“有没有撞”要看玩家可见消息，或用 `-p:EnableDiagnostics=true` 的诊断版留日志。

---

## English Translation

# Handoff 2026-11-04: Interplanetary SOI and Frame Switching Landed

> Authorization: `DesignNotes/后端变更授权-20261104-行星际SOI与换系.md` (user GO 2026-11-03 23:59)
> Deliverable: `03E097B8B3308912…` (3,248,128 B) · Repo = game directory same hash, deployed
> Gate: `tools/test-all.ps1` → ALL GREEN (12/12, 0 unchecked); pure math 1021 · game 1563 · MJ 6271 · Python 27

## 1. What Changed in This Batch (Backend, Authorized)

1. `PhysicsEngine/Trajectory/SoiCheck.cs`: Changed SOI check from sphere to **axis-aligned cube** (`max(|x|,|y|,|z|) ≤ R`); `GuidanceInside` remains radius-based (user decision: guidance 90% is a radius check).
2. `PhysicsEngine/Trajectory/FrameTransitionCore.cs` (new, pure core): `FrameNode` / `Offset` (LCA) / `Transform` / `FindLca`.
3. `World/Ephemeris/CelestialBodyManager.cs`:
   - `GetFrameOffset(int,int,double)` + `BuildFramePath` (parent-chain LCA, without introducing an absolute frame);
   - `CollectSystemSources` changed to root at the **central body itself** (fixed the real bug where "frame root is star ⇒ planetary frame only has star"); star frame = all stars in that system (including sibling stars), planetary frame = planet + moons + parent star;
   - `GetSystemMembers` unchanged (still returns all members, for SOI candidates/UI).
4. `PhysicsEngine/Step/SpaceGameComp.FrameSwitch.cs` (new, partial):
   - `CheckGroupSoi`: SOI exit uses `positionBody + 1.01R`; SOI entry uses `positionSystem + GetFrameOffset + 0.99R`; skips `IsCircularOrbit`/`landed`/`HasActiveBurn`;
   - `SwitchGroupFrame`: old grid `Remove` → set `CelestialBodyId` → reset `physicsRenderPreviousPosition/Tick`, `OrbitDirty`, `IsSpatialDirty` → new grid `SyncGroupToCoarseGrid`;
   - Added non-finite value guard to `SoiRadius` (fixed multi-star `SoiCheck` crash); `FrameStarId` returns the star id when the frame root is a star (fixed transient cancellation never triggering).
5. `PhysicsEngine/Step/SpaceGameComp.cs`: `GravityScratch.transientIgnore`; `ComputeGroupFieldAccelJerk` transiently cancels the star during `HasActiveBurn` / `plannedManeuvers.Count>0` / `IsCircularOrbit` / `HasPendingCircularize` / `HasOrbitKeeping` (does not write back to `ignoredGravityBodyIds`); `CompleteMovementStep` chains SOI check after collision.
6. `PhysicsEngine/Api/PhysicsCommands.cs`: `SwitchFrame(int groupId, int targetBodyId)`.
7. Tests: `CelestialFrameSwitchTests` (frame switch does not alter system absolute position/velocity, render reset, precision mode cancellation, `ignoredGravityBodyIds` opt-out control), `CelestialGravitySourcesTests` (3-Planet and star-root source counts).

## 2. Acceptance Criteria (All Green)

- `tools/test-all.ps1` → ALL GREEN (12 steps, 0 unchecked)
- Key readings:
  - Frame switch: `group=100 -> 0`, pos/vel bitwise identical before and after, `physicsRenderPreviousPosition` reset, `OrbitDirty=true`;
  - Star sources: `star=0 sources=1:0`, `planet=1 sources=2:1,0`, 3-Planet `root=0 members=3 sources=3:0,1,2`;
  - Precision cancellation: `precision=2.000E-006`, `free=3.999E-006`, `diff=1.999E-006`;
  - Opt-out: `keepStar=4.000E-006`, `ignoreStar=2.000E-006`, `diff=2.000E-006`;
- Deterministic dual-build byte-identical; deliverable `03E097B8…`; after deployment repo = game directory `1.7/Assemblies/PioneerFrameworkLite.dll` same hash.

## 3. Rollback Path

- No git commit; rollback = discard working tree changes from this batch, or per-file `git checkout --`; newly added files can be deleted directly: `FrameTransitionCore.cs`, `SpaceGameComp.FrameSwitch.cs`, and the two test files.
- Data Defs (`CelestialBodies_SolarSystem.xml` / `CelestialSystems.xml` / `CelestialVisualProfiles.xml`) renames and Ochre Sand entries are kept per user policy "unreleased mod does not carry old-save baggage".

## 4. Not Done / Next Steps

- **In-game one-click acceptance not run** (user action): dev mode → Debug menu → `[PFL Test]` → One-click acceptance.
- Multi-star only covered up to 2-star sibling sources; cross-star-system frame switching (star→star) deferred per plan §2.4.
- Boundary consistency between 90% guidance radius and cubic SOI is verified only on the bench; observe one real Earth–Moon / Venus transfer after entering the game.

## 5. Fixes After Log Review (2026-11-05 Revision · Deliverable `BE0EA657…`)

First one-click acceptance FAIL (01:46 log): `[引力场根域]` 605 times Δ=6.072E-002, A0 lunar domain 13.5%; subsequent 8/8 run saw A0 become **2959%**, which pinpointed the true constraint (user decision: **all Groups are subject to stellar gravity**):

1. **Position basis**: the source table must take the **frame root** (`GetReferenceFrameId`) as origin, same frame as `CurrentOrbit.positionSystem` read by the physics step — not the central body. (First version went the wrong way and has been reverted.)
2. **Membership rule**: frame root + central body + direct children of central body + **entire ancestor chain** of central body (including parent star) ⇒ both Earth table and Moon table are `[Earth, Moon, Sun]`, and all groups include the star.
3. **Differential basis**: `ComputeFieldMinusPlan` changed from "subtract only direct parent" to **recursively subtract entire parent chain** (Moon: Earth + Sun), so the uniform solar term cancels out; lunar domain returns to tidal 0.2847% (local=0.4525).
4. **`FrameStarId`**: when frame root = central body itself (planet), parent star takes `centerBody.ParentBodyId`; otherwise precision mode fails to cancel the star.
5. **Prefetch slots** are partitioned by central body (Earth/Moon under the same frame root have different members and do not share a slot).
6. **Self-test battery**: Earth system 3 sources including Sun, shadow subset adds parent star, lunar domain uses `CollectSystemSources(Moon)` (including Sun) + recursive differential, Earth domain expects sum of all non-whitelisted sources; **closed-form tide updated to dual Earth+Sun terms, orbit-keeping `keptMoon` accumulates entire parent chain** (fixed 2026-11-05 to prevent solar tide/full solar term from being falsely reported as failures later).
7. **Dedicated regression** (`PlanetaryFrameSourceTests`): `earth=[1,2,0]`, `moon=[1,2,0]`, `local=0.4525`, `ratio=0.2847%` (tidal=1.288E-003).

Criteria: `test-all` 12/12 (pure 1021 · game 1568 · MJ 6271 · Python 27), deterministic dual-build byte-identical; deliverable `649E0DE0DF6BF119…`, deployed, repo = game directory same hash. **2026-11-05 19:15 in-game 2/2 acceptance PASS**: battery gravity 35/0 + mechanics 31/0; A0 sub-body domain 0.2813%; perf probe cumulative 1952 times 0.259%–0.297% (diff 0.0013–0.0019, local 0.46–0.74); root-domain shadow 60/0. This batch is closed.

## 6. 2026-11-05 Evening: Frame Basis / BOI Star / Ochre Sand Surface Wrap-Up (Deliverable `2799E8F8…`)

1. **Frame-switch state translation** (user decision: compute in planetary reference frame after entering SOI): `SwitchGroupFrame` moves `positionSystem/velocitySystem` from old frame-root frame to new frame-root frame (`pos += GetFrameOffset(oldFrame, newFrame)`); `GetCentralBodyOffset` returns `BodyFrameOffset` frame-root basis. Measured frame switch `|pos|` 1.33E10 → ~1.3E8.
2. **SOI criteria**: SOI exit `O(1)` (relative to current center); SOI entry iterates system members `O(body count)` only when center == frame root; `CollectNearBandSources`: outside star-frame box with `0<gap<0.5R`, include that body's gravity early.
3. **Zero stellar gravity inside BOI** (non-inertial/orbital cancellation): stellar ancestors are no longer inserted into `CollectSystemSources`; `GravitySource.isUniform` mechanism retained in reserve. Earth/Moon tables = 2 sources (excluding star).
4. **Ochre Sand surface**: added `CompProperties_Surface` (Creation/subdiv 5) + `CompProperties_BiomeGeneration` (`PF_MoonBiomes`) to `CelestialBodies_SolarSystem.xml` → world view layer can register; corresponding assertions in `CelestialDefaultContentTests` updated. Old saves do not backfill layers; requires a new game.
5. **Key-point probes** (`InterplanetaryRouteDemo.SpawnKeyPointProbes`): 7 points (Rimata low orbit/near/far, heliocentric midpoint, Ochre Sand near/low orbit/surface 10 km), log `[关键点]` prints frame root/|posBody|/source table/gap. Measured results all match: A/F small coordinates, B/E gap inside band, C/D outside band; G7 impact resolution triggered (confirmed by player message; Release has no `[Collision]` line because `PF_DIAG` strips it at compile time).

Criteria: sub-gates (related 52/52, content 11/11, `validate_config.py` OK, frame-crossing PASS); deliverable `2799E8F87B483C35…`, deployed = game same hash. Not done: world-view old-save backfill layer/rebuild button not added; full `test-all` not run this round (user ordered sub-gates only). Pitfall: Release `PF_DIAG` compiles out `[Collision]` diagnostic logs — to judge "did it collide", check player-visible messages or use a diagnostic build with `-p:EnableDiagnostics=true` to keep logs.
