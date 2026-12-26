# 交接：Map/Mappart 气动 Phase 2 落地（D5 A：体素暴露面 24 桶 + 增量更新）（2026-12-24）

> 前件：`交接-20261224-多part气动Phase1-A方案落地.md`；设计稿 = `设计-多part与Map气动裁定稿-20261224.md`
> （D4 Phase 2 / D5 A；§7/§8 记录 C 方案备选与台架）。
> 当前工作区：分支 `1221` @ `de38ada`（相对 `origin/1221` ahead 1，未推）+ **未提交多批改动**
> （P1-3a、ECC E_model/SAS Exit、控制面 CD 导数、气动性能台架、多 part Phase1 A、本批 Map/Mappart Phase2）；
> 归档分支 `Aero_uncompleted` = `origin/Aero_uncompleted` = `de38ada`。
> 部署：**已部署 Release `59AD3022345022A695193AFFC38F4CA3FF29AD6630EA0A231C571AD46CBE77F7`（4,364,800 B）**，
> 仓库 `1.7/Assemblies` = 游戏目录 1.7 DLL 同哈希（部署时游戏未运行）；`check-committed-dll`/`check-backend-lock` 过。
> **未跑 `test-all`/全量变异；未 commit/push；实机 `[UNVERIFIED]`。**

## 1. 本批改动（Phase 2，授权件 `后端变更授权-20261224-Map-Mappart气动Phase2.md`）

- 新增 `PhysicsEngine/Collision/Voxel/AeroVoxelBuckets.cs`：
  24 桶（tag 4 × 法向 6：+X,-X,+Y,-Y,+Z,-Z；整数面积计数 + 半格整数一阶矩，精确可加）；
  `Rebuild(VoxelGrid)` 全量扫；`ApplyCellChange(grid, x,y,z, oldSolid,oldTag, newSolid,newTag)` 单格 O(6) 增量
  （网格已写入新状态；邻居不变；同格改 tag 也迁移桶）。
- `VoxelGrid.cs`：新增 `internal Action<VoxelGrid,int,int,int,bool,byte,bool,byte>? CellChanged`；
  `SetCell` 在占用/tag 真变化后回调（旧/新值）；ship 网格为 null ⇒ 仅一次 null 检查；碰撞 `DirtyCells/VoxelBoxSet` 语义不变。
- `MappartVoxel.cs`：新增瞬态 `internal AeroVoxelBuckets? AeroBuckets`（不落盘；由气动首次建表时惰性建并挂 `Grid.CellChanged`）。
- `GroupAeroTable.cs`：新增 `TryBuildFromFaces(wings, area, hx, hy, hz, cellSize, origin, version, out table)`；
  面桶按 `AeroShape.DefaultDragCoefficient`（0.35，v1 全 tag 统一）烘入 drag + 力矩（面元模型，力沿 -u，力矩按面积加权面心）；
  `TryBuildCore` 支持 faces（faces=null 旧路径逐位不变）；全零面+无翼面 ⇒ `Empty`。
- `SpaceEntityGroup.cs`：新增瞬态 `aeroTableMapId`、`aeroTableMapVoxelVersion`、`aeroMapEnvelopeLogged`。
- `SpaceGameComp.cs`：
  - `SelectAeroTableMode`：Map 组（`GetLinkedMapComp()!=null` 且部件数 >0）选 T2；
  - `BuildMapAeroTable`：
    - 单独 Mappart（`VoxelShipSource.TryGetMapHullPart`：1 实体×1 part、`linkedMapId≥0`、未摧毁、件无旋转、有体素块）
      ⇒ 体素暴露面 24 桶建表（+ 可选 aeroDef 翼面）；首次建桶并挂 `CellChanged`；`origin = entity.Position + part.positionShip + voxel.LocalOffset`；
    - 多 part Map / 旋转件 / 无壳无块 / 无体素块 ⇒ **显式 `MapPartEnvelope` 包络盒**（D1）+ aeroDef 翼面 +
      一次 `PhysicsLogWarning` + `aeroMapEnvelopeLogged`；
  - `IsMapAeroTableCurrent`：GeometryVersion 匹配 + 单独 Mappart 额外比 `MappartVoxel.Version`（O(1)）；
    地图内容变化（Version++）只重烘表行（~µs 量级，桶已增量更新）；不 bump `GeometryVersion`、不碰碰撞宿主；
  - `BuildMultiPartAeroTable` 抽为 `BuildEnvelopeAeroTable(group, allowMap, out failure)`（Phase1 多 part 无 Map 与 Phase2
    显式包络盒共用）；`aeroDefInvalid`/几何非法/烘焙失败 ⇒ E_model `ModelInvalid`（不退回 T1）；全毁 ⇒ `Empty`。
- 测试：
  - 纯 `GroupAeroTableTests` +2（`TryBuildFromFaces` 实心盒 24 桶 vs 盒表投影阻力/零升力；空面+无翼面 Empty）；
  - 游戏新增 `AeroVoxelBucketsTests` 3 例（4×2×4 板 64 面/投影阻力；200 次随机改格增量桶逐位 == 全量重建；同格改 tag 桶迁移）；
  - 游戏新增 `MappartAeroTests` 5 例（单独 Mappart 体素表 2.8/5.6/2.8 + SetCell 改格 + Version++ 后增量重烘
    β 阻力 +0.35 且 GeometryVersion 不变、与全量重建一致；多 part Map 包络盒 17.15；旋转件显式包络盒；aeroDefInvalid 失败；
    全毁 Empty）。

## 2. 判据（实跑）

- Debug 构建 **0 error**；
- 纯测试全量 Debug **1440/1440**（1438 + 2）；
- 扩大子集（aero/aircraft/attitude/steering/atmosphere/hover/surface/P01/TimeScale/Intake/Engine/Map/AeroVoxel/Mappart/ECC）：**410/410**；
- `check-backend-lock.ps1 -Fail -IncludeUntracked` 过（识别本批授权件）；
- 确定性 Release 双构建同字节 `59AD3022…`（4,364,800 B）；`check-committed-dll` 过；
- 已更新 `1.7/Assemblies` 并部署（游戏未运行；仓库=游戏同哈希）；未跑 `test-all`/变异；未 commit/push；实机 `[UNVERIFIED]`。

## 3. 回退

- 备份：`_backups/20261224-pre-map-mappart-aero/`（`SpaceGameComp.cs`、`SpaceEntityGroup.cs`、`GroupAeroTable.cs`、
  `VoxelGrid.cs`、`MappartVoxel.cs`、`GroupAeroTableTests.cs`、`AeroTableCacheTests.cs`、上一交付 DLL `8391EC00…`、`rollback.md`）。
- 回退 = 还原上述文件 + 删除新增 `AeroVoxelBuckets.cs`/`AeroVoxelBucketsTests.cs`/`MappartAeroTests.cs` 重建
  （或 DLL 直接回退备份）；无 Def/XML/存档迁移（新增字段均瞬态）。

## 4. 已知边界 / caveat

- 面元模型按暴露面局部投影相加（**不做面间自遮挡**；L 形 45° 与包络巧合同值、顶视 0.36×）；v1 全 tagCd=0.35；
  面元力矩按面积加权面心累加（与盒模型盒心不同；对称盒有微力矩 artifact，实机待观察，若不可接受另行裁定）；
- 单独 Mappart 首次建桶 `Rebuild` 全量扫（250×250×7 约 2.7 ms 一次性，懒在首次建表/读档后；后续地图改格走增量 O(6)/格）；
- Map 组自动进 T2 后，在大气上下文内的 Map 组会触发 1/60× Combat（既有 `RequiresAeroPrecision` 规则）；
- 多 part 船里的 Mappart 仍按 D1 包络盒（不细化；设计稿 §5/§10）；无体素块/旋转件显式包络盒+日志；
- 未做：T1 退役/碎片边界（Phase 3）、C 方案（设计稿 §7/§8 备选）、自适应格距、`actuatorTorqueNm`、再入热/动压/过载。

## 5. 下一步

- 实机冒烟（用户方便时）：Phase1 多 part 飞机 / Phase2 Map 站体（`[UNVERIFIED]`）。
- 下一批候选：T1 退役（需先裁 T1→T2 数值阈值/对象类）；`actuatorTorqueNm`（先裁铰链力矩口径）；
  再入热/动压/过载（先裁逐件 vs 整船）；或按需回到 C 升级方案（设计稿 §8）。
- 纪律：每批先立 `后端变更授权-*.md`、小闸门、确定性 Release、部署检查；B9/Launch/GroundAssembly 冻结。
