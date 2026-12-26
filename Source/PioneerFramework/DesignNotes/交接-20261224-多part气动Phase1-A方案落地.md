# 交接：多 part 气动 Phase 1 — A 方案落地（2026-12-24）

> 前件：`交接-20261224-控制面CD导数落地.md`（其 §3b 性能台架）；设计稿 = `设计-多part与Map气动裁定稿-20261224.md`
> （§7/§8 记录 C 方案与 A vs C 台架，用户裁定 C 先记录备选、先按 A 方案做 Phase 1）。
> 当前工作区：分支 `1221` @ `de38ada`（相对 `origin/1221` ahead 1，未推）+ **未提交多批改动**
> （P1-3a 手动推力包线/进气、ECC E_model/SAS Exit、控制面 CD 导数、气动性能台架、本批多 part A 方案）；
> 归档分支 `Aero_uncompleted` = `origin/Aero_uncompleted` = `de38ada`。
> 部署：**已部署 Release `8391EC00EA238DC36AA5E8845D1CDC93ADAA8F9BBB42C586C4272CBF97B45FA9`（4,358,656 B）**，
> 仓库 `1.7/Assemblies` = 游戏目录 1.7 DLL 同哈希（部署时游戏未运行）；`check-committed-dll`/`check-backend-lock` 过。
> **未跑 `test-all`/全量变异；未 commit/push；实机 `[UNVERIFIED]`。**

## 1. 本批改动（Phase 1 A 方案）

授权件：`后端变更授权-20261224-多part气动Phase1-A方案.md`。

- `SpaceGameComp.cs`：
  - 抽出 `TryAppendAeroSurfaces(part, aeroDef, baseOffset, wings, out failure)`：单 part 路径传 `baseOffset=zero`
    （逐位不变），多 part 路径传 `entity.Position`；
  - `SelectAeroTableMode(group)`（仅 `GeometryVersion` 变化时跑）：
    - 无 Map 单 part：原逻辑（有效 `aeroDef` 或 `aeroDefInvalid` ⇒ `useAeroTable=true`）；
    - 无 Map 多 part：部件总数（含已摧毁）≥2 且存在未摧毁 part 有效 `aeroDef` 或 `aeroDefInvalid` ⇒ `useAeroTable=true`；
      无 aeroDef 仍 T1；Map 组仍 T1（Phase 2）；
  - `BuildMultiPartAeroTable(group, out failure)`：
    - D1 整船包络盒：所有未摧毁 part 的旋转后 OBB 并集 AABB（`|R|` 投影半宽，含 `entity.Position` +
      `boundsCenterShip`；中心/轴 = 组体系；`Cd=0.35`）；
    - D2 全部未摧毁 part 的 `aeroDef.surfaces`（位置 `entity.Position + part.positionShip + Rotate(local)`；
      `(entityId, partId)` 升序）；`aeroDefInvalid` 任一未摧毁 part ⇒ 失败；
    - D3 不建模遮挡；全部摧毁 ⇒ 合法 `Empty`；总部件数（含已摧毁）<2 ⇒ 不是多 part 失败；Map 组 ⇒ 失败；
  - `PrepareGroupAeroTables`：按 `TryGetSinglePartNoMap` 分派单 part 构建 / 多 part 构建；构建失败走 E_model
    `ModelInvalid`（不退回 T1）；失败日志措辞改通用“无 Map 合法几何/数据缺失”。
- `AeroTableCacheTests.cs`：
  - 旧 `MultiPart_Flagged_FailsInsteadOfFallingBack` 的“多 part 置位必失败”属本批授权改变的旧边界 ⇒ 改为
    `MultiPart_Flagged_BuildsEnvelopeBoxInsteadOfFailing`（包络盒前向 CdA=5.6）；
  - 新增 7 例（多 part aeroDef 自动 T2/包络 8.6/升力 10、控制面启用飞行控制与速率 2.4、部件顺序无关同表、
    `entity.Position` 平移翼面力矩、摧毁件排除与全毁 Empty、aeroDefInvalid 失败不退回 T1、无 aeroDef 未置位仍 T1）。
- 未做（设计稿记录备选）：C 方案（1 m 体素暴露面 + 24 桶 + 增量/自适应格距；台架见设计稿 §7/§8）；
  Map/Mappart（Phase 2）、T1 退役（Phase 3）、`actuatorTorqueNm` 等。

## 2. 判据（实跑）

- Debug 构建 **0 error**；
- 定向子集（AeroTableCache/AircraftFlight/AircraftEngine/AircraftFreeFlightRepro/ProductionAircraftChain/
  P01ActuatorAllocation/AttitudeTorqueIntegration/SteeringRuntime/AeroData）：**93/93**；
- 纯测试全量 Debug：**1438/1438**；
- 扩大 aero/aircraft/attitude/steering/atmosphere/hover/surface/P01/TimeScale/Intake/Engine 子集：**387/387**；
- `check-backend-lock.ps1 -Fail -IncludeUntracked` 过（识别本批授权件）；
- 确定性 Release 双构建同字节 `8391EC00…`（4,358,656 B）；`check-committed-dll` 过；
- 已更新 `1.7/Assemblies` 并部署（游戏未运行；仓库=游戏同哈希）；未跑 `test-all`/变异；未 commit/push；实机 `[UNVERIFIED]`。

## 3. 回退

- 备份：`_backups/20261224-pre-multipart-aero-a/`（`SpaceGameComp.cs`、`AeroTableCacheTests.cs`、
  上一交付 DLL `EF516F9C…`、`rollback.md`）。
- 回退 = 还原上述文件重建（或 DLL 回退备份）；无 Def/XML/存档迁移。

## 4. 下一步

- Phase 2（单独 Mappart 体素，设计稿 D5 A，C 路线若你之后改主意可切 §8 升级版）或先实机冒烟 Phase 1 多 part 飞机
  （`[UNVERIFIED]`；无需新按钮，可复用现有多 part/调试生成或 B9 headless）。
- 若走 Phase 2，需你确认：
  - 单独 Mappart 的 24 桶（v1 全 tag `Cd=0.35`；无壳/无块/旋转件显式 `MapPartEnvelope` 盒 + 日志）与
    `MappartVoxel.Version` 触发；
  - 若改走 C 升级版：自适应格距预算/面元无自遮挡口径（设计稿 §8）。
- 其余候选：`actuatorTorqueNm` 进 P0-1（先裁铰链力矩口径）、再入热/动压/过载（先裁逐件 vs 整船）、T1 退役（先裁数值阈值）。
- 纪律：每批先立 `后端变更授权-*.md`、小闸门、确定性 Release、部署检查；B9/Launch/GroundAssembly 冻结。
