# 交接：气动 ECC E_model 正式化 + 手动/SAS 目标级 Exit（2026-12-24）

> 前件：`交接-20261224-无Map手动推力包线进气落地.md`（P1-3a；本批 = 候选 5「ECC E_model + SAS Exit」，仅手动+SAS）。
> 当前工作区：分支 `1221` @ `de38ada`（相对 `origin/1221` ahead 1，未推）+ **未提交两批改动**
> （P1-3a 手动推力包线/进气 + 本批 E_model/SAS Exit）；归档分支 `Aero_uncompleted` = `origin/Aero_uncompleted` = `de38ada`。
> 部署：**已部署 Release `0B32295FFDE0B01BD7ADE005E8C5D157743679FBDD05CA4CBF1C0F76F5620FF4`（4,354,048 B）**，
> 仓库 `1.7/Assemblies` = 游戏目录 1.7 DLL 同哈希（部署时游戏未运行）；`check-committed-dll`/`check-backend-lock` 过。
> **未跑 `test-all`/全量变异；未 commit/push；实机 `[UNVERIFIED]`。**

## 1. 本批证据与改动

- 证据：`ComputeGroupAeroAccelWithContext` 的 T2 失效分支（表缺失/版本过期/`TryEvaluate` 失败）此前仅用进程内
  一次性静态 `aeroTableWarned` 日志 + 返回零；`ComputeGroupAeroAccelAt` 在 `aeroSample.hasMedium && !hasThermodynamics`
  时也静默零；`AttitudeTorqueClosure.Result` 不带需求/交付/残差标量、`eccLedger` 无姿态/气动目标残差样本。
- 改动（授权件 `后端变更授权-20261224-气动ECC-E_model与手动SAS-Exit.md`）：
  - 新增纯内核 `PhysicsEngine/Systems/AeroExpectationCore.cs`：`AeroModelFailure`、`AeroModelInput`、
    `AeroModelKernel : IEccKernel<...>`（表/版本/热力学/质量/音速/Mach 表界失败 ⇒ `ModelInvalid`；
    合法 ⇒ `Full`；`Ecc.Resolve` 按 `Hold` 映射 `Exit`/`Reject`）；
  - `SpaceEntityGroup` 新增瞬态：`aeroModelFailure` + 失败快照（mass/sound/airSpeed/rho）、`aeroModelInvalidReported`、
    `aeroGoalHeldThisStep`、姿态 ECC 样本字段（evaluated/outcome/reason/demand/delivered/residual）；
  - `AttitudeTorqueClosure.Result` 新增 `DemandMagnitude/DeliveredMagnitude/ResidualMagnitude`
    （快路径 demand=delivered、residual=0；饱和 demand/实际夹紧/差）；物理数值不变；
  - `SpaceGameComp`：
    - 并行物理区在 T2 失败时 `MarkAeroModelFailure`（TableMissing/TableStale/MassInvalid/SoundInvalid/
      MachOutOfRange/AtmosphereNoThermo/Unknown + 快照；`Interlocked` 计数）；
    - 主线程 `ProcessAeroExpectations`（物理步后、轮/RCS 落账前）：`Ecc.Resolve<AeroModelKernel>`；
      本步持有手动/SAS 目标（`aeroGoalHeldThisStep` 或 `flightControlCommand` 非零/来自分配）⇒ Exit，否则 Reject；
      非 Full 用 `ReleaseAeroControlGoal` 清目标/命令；进入无效状态每群每转换一条 `PhysicsLogError`
      （失败类别 + mass/sound/|vAir|/Mach/rho + Outcome/Reason）；`PerfProbe.Enabled` 时 E_model 与姿态 ECC 样本入
      `eccLedger`；无失败且未开探针时直接早退（零逐群扫描）；
    - `PrepareAeroPrecisionPlan` 每步复位上述瞬态；并行成功路径清 `aeroModelInvalidReported`（恢复下次失效重新报告）；
    - `ApplyAttitudeClosure` 在清目标前记录 `aeroGoalHeldThisStep`；`ApplyAttitudeClosurePrepared` 把 `Result`
      标量写入本组瞬态。
- 测试：纯新增 `AeroExpectationCoreTests`（11 例：合法/边界/9 类无效×Reject/Exit）；
  `AttitudeTorqueClosureTests` 新增 2 例（快路径/饱和需求-交付-残差）；游戏 `AircraftFreeFlightReproTests` 新增 3 例
  （Mach 表外 Exit+恢复保留命令、表缺失 Exit、姿态饱和残差入账）。
- 不在本批：多 part/Map/T1、T2+/T3、`actuatorTorqueNm`、控制面 CD 导数、再入热/动压、导航/着陆/航点/自动油门、
  Def/XML、表网格/公式、RCS、Launch/GroundAssembly。

## 2. 判据（本批实跑，小闸门）

- Debug 构建：**0 error**。
- 纯测试全量 Debug：**1432/1432**（原 1419 + 新增 13）；
- `AircraftFreeFlightReproTests`+`ExpectationLedgerEccTests`+`AttitudeTorqueIntegrationTests`：**36/36**；
- 扩大 aero/aircraft/attitude/steering/atmosphere/hover/surface/P01/TimeScale/Intake/Engine 子集：**377/377**；
- `check-backend-lock.ps1 -Fail -IncludeUntracked`：过（识别本批授权件）；确定性 Release 双构建同字节
  `0B32295F…`（4,354,048 B）；`check-committed-dll` 过；已更新 `1.7/Assemblies` 并部署（游戏未运行；仓库=游戏同哈希）。

## 3. 回退

- 备份：`_backups/20261224-pre-aero-e-model/`（`SpaceGameComp.cs`、`SpaceEntityGroup.cs`、`AttitudeTorqueClosure.cs`、
  Pure.Tests csproj、两个测试文件、上一交付 DLL `A7B47936…`、`rollback.md`）。
- 回退 = 还原上述文件 + 删除 `AeroExpectationCore.cs`/`AeroExpectationCoreTests.cs` 重建，或 DLL 直接回退备份；
  无 Def/存档迁移。

## 4. 当前状态与下一步

- 现场：`1221` @ `de38ada` + 未提交两批（P1-3a 手动推力包线/进气 + 本批 ECC E_model/SAS Exit）；部署 `0B32295F…`；
  两批均 headless 验收，游戏内 `[UNVERIFIED]`；P0 三实机按钮（真实飞行/P0-1 一键/B9 链）仍待用户方便时点。
- 下一批候选（按交接 §4 原清单）：
  1. **多 part/Map/Mappart/体素气动 + T1 退役**：建议先出设计裁定稿（逐件盒/翼面 vs 包围盒、遮挡口径、固定桶、
     Map 体素暴露面、T1 边界）；
  2. **T2+/T3 / 操纵面 `actuatorTorqueNm` / 控制面 CD 导数**：`actuatorTorqueNm` 需先裁铰链力矩/效能口径；
     控制面 CD 导数需定数据字段模型（当前 `TryControlForcePerQ` 只改升力，ΔCD 恒零）；
  3. 再入热/动压/过载（先裁逐件 vs 整船标量）；
  4. 性能台架（1/60× Combat 气动段）；
  5. 地图/小飞机相机默认聚焦 UX（表现层另批）。
- 纪律：每批先立 `后端变更授权-*.md`、小闸门、确定性 Release、部署检查；B9/Launch/GroundAssembly 冻结。
