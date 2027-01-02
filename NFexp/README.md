# NFexp — PFL 的内容附属包

> 2026-11-17：从空壳转为 **PFL 默认天体内容** 的持有者。PFL 的 `1.7/Defs` 已不再包含任何星系/天体。

## 1. 一句话

PFL 只做机制与骨架，NFexp 收那些「不该塞进框架」的具体填料：星系与天体、行星种类、生态/视觉档案、地图配方，以及后续的载荷 / 部件 / 建筑 / 研究 / 配方。

## 2. 为什么单独成一个 mod

| 理由 | 说明 |
|---|---|
| 框架不背内容 | PFL 的交付件与确定性闸门不应该被「加了一颗行星」牵动 |
| 调试代价 | DMS:NF 体量大、机制与 PFL 几乎无关；NFexp 只依赖 PFL，最小可跑 |
| 未来合流 | 目标形态是并进 DMS:NF，成为完整版的内容层；现在保持可独立演进 |

## 3. 边界（硬约束）

1. **不修改 PFL 的机制与后端**——只用它公开的 API 与 Def；PFL 的后端锁对这里不适用，但「不越界」同样适用；
2. **缺钩子不在这里绕**——需要 PFL 侧新 API 时，先在 PFL 走授权件，NFexp 不发明影子机制；
3. **独立 packageId**：`NewFrontierTeam.NFexp`，存档前缀不与 PFL / DMS:NF 混用。

## 4. 目录结构（2026-12-27 航天原型更新）

```
NFexp/
├── About/About.xml                    依赖 PFL + Harmony、loadAfter PFL/Harmony、仅 1.7
├── LoadFolders.xml                    只声明 v1.7 → 1.7/
└── 1.7/
    ├── Assemblies/NFexp.dll (+ deps.json)  由 Source/NFexp（Release）构建产出；不随包重复发布 PFL DLL
    ├── Defs/
    │   ├── CelestialBodies/ …           原有天体内容（未改动）
    │   ├── CelestialFramework/ …        原有天体内容（未改动）
    │   ├── AerospaceActivityDefs/       A1–A9 归一化活动（自定义 Def）
    │   ├── AerospaceNodeDefs/           12 研究节点的数据/记录门槛
    │   ├── ResearchTabDefs/             DMSNF_AerospaceProgramTab
    │   ├── ResearchProjectDefs/         R1–R12（DMSNF_ASP_*）
    │   ├── ThingDefs/                   7 类设施 + 3 类载荷
    │   ├── RecipeDefs/                  3 个载荷配方（TableMachining）
    │   ├── JobDefs/                     试车/送料/值守发射作业
    │   ├── WorkGiverDefs/               试车/送料工作
    │   └── DebugTabMenuDefs/            「NFexp 测试」开发者页签
    ├── Patches/                         DMSNF_ShipyardResearchGate.xml（船坞工程研究门；R11 可选前置仍由运行时按实际 Def 校正）
    ├── Languages/{ChineseSimplified,English}/{Keyed,DefInjected}/  中英成对
    └── Textures/                        （空；占位贴图直接复用 PFL 1.7/Textures 或 PFL 白名单原版路径）
```

C# 工程：`Source/NFexp/`（程序集 `NFexp`，net10.0，只引用 PFL 交付 DLL 的 HintPath，不用 ProjectReference 以免重建 PFL）与 `Source/NFexp.Tests/`（xUnit，托管测试，不启动游戏）。

### 4.1 构建 / 测试 / 部署

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
. .zcode\nfexp-env.ps1                      # 便携 SDK 10.0.402 + 隔离 TEMP/CLI home
dotnet build Source\NFexp\NFexp.csproj -c Debug
dotnet test  Source\NFexp.Tests\NFexp.Tests.csproj -c Debug
dotnet build Source\NFexp\NFexp.csproj -c Release   # → NFexp/1.7/Assemblies/NFexp.dll
powershell -ExecutionPolicy Bypass -File .zcode\deploy-nfexp.ps1   # 增量同步到同级游戏目录（保留游戏侧 SolarSystem 天体配置）
```

说明：
- `NFexp/1.7/Assemblies/NFexp.dll` 为 Release 产物（Debug 只写 `Source/NFexp/bin/Debug/`），Release 不生成 pdb。
- 不要运行旧 `tools/Deploy-NFexpToGame.ps1`（默认盘符不符且会先删除目标子目录）；用上面的增量脚本，或按文件清单人工同步。
- 部署时**保留游戏目录现有 `1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml`**（与仓内版本大气配置不同：游戏侧为密度/标高形式）；其余新/变更文件增量覆盖。

### 4.2 航天原型内容（交接稿 §2–§4）

- 研究：12 节点（R1–R12），数据/记录门槛 + 原版前置/研究台；Harmony 门控在 `CanStartNow` / `SetCurrentProject` 与研究窗口详情处复用同一判断。
- 船坞工程（2026-12-27 追加）：独立页签 `DMSNF_ShipyardProgramTab` 下的 `DMSNF_ShipyardEngineering`（前置 Electricity / Machining / MicroelectronicsBasics）通过 `NFexp/1.7/Patches/DMSNF_ShipyardResearchGate.xml` 挂到 PFL 的船坞（`PF_Shipyard_*`）、地表飞船装配（`PF_GroundCraft_*`）、整箭总装与旧火箭测试资产、预制舱设备共 20 个 ThingDef；未完成研究前这些建筑不出现在建造菜单。
- 活动账本：`AerospaceProgram`（GameComponent，随存档）；唯一结算入口 `Submit(AerospaceEvent)`；衰减 `0.65`、重放键、记录、隔离模拟账、`testMarker`。
- 设施：发动机试车台 + 测控控制台（A1/A7）、简易组装发射台（探空，待 PFL 返回接口）、装配中心 + 运载火箭发射工位 + 推进剂储罐 + 发射控制台（首飞）。
- 载荷：科学实验载荷 / 通导 / 遥感三类实物 + 配方；`CompPayloadManifest` 真实容器与唯一归属（装入/卸下/起飞/丢失/回收）。
- 发射：`LaunchCoordinator` 值守/倒计时/检查/唯一入口（`LaunchMissionService.CreateMission+StartMission, debug=false`）；`FlightObserver` 只在真实圆轨+目标匹配+实体/载荷舱在舱+实装科学载荷时提交 A3/A4。
- 开发者工具：Debug 页签「NFexp 测试」（分组 00–90 + DEV）、建场（7 类设施 + 两座轨道工位 + 供电/资源/人员）、统一诊断窗、FlightTrace、报告导出、清理。

### 4.3 已知 PFL 缺口（NFexp 不绕过；详见 Docs/NFexp-航天原型-实现与交付说明-2026-12-27.md）

1. 飞行实体燃料/载荷保真：`LaunchService.LaunchFromGround` 按 Def 初装量重建满罐、`DesignPartAssembler` 不读逐罐实存；实装载荷 100 kg 与物品身份不进飞行质量。
2. 无图探空/再入返回：PFL 无无图弹道发射/出大气层/返回回收结果接口，`LandingTransitService.TryStart` 拒绝无源地图编队；A2/A5 与 R3 自然推进被阻塞。
3. 业务（A8）/穿梭（A9）无任务来源；对接（A6）已按真实 `CraftDockingLedger` + 双方在轨 + 交会距离 ≤10 km 观察，但 PFL 对接本身不校验轨道接近。
4. R11 可选依赖（Ballistic/Expedition）本机未安装，无法核对 packageId；当前用运行时 Def 存在性判定（不猜包名）。

## 5. 加载顺序与依赖

```
Harmony → PioneerFrameworkLite → NFexp
```

**NFexp 现在是开局的必需品**：PFL 的 `CelestialWorldBootstrap.DefaultSystem` 仍指向 `PF_DefaultCelestialSystem`，而这个 Def 已经在本包里。

- 装了 NFexp：建世界时启用天体框架；
- 只装 PFL：`CelestialWorldBootstrapHooks.BeginFreshWorld` 找不到系统定义，会打一条警告并**跳过天体框架**（不再中断原版建世界）。

## 6. 部署

见 §4.1：先构建 NFexp Release，再运行 `.zcode\deploy-nfexp.ps1`（增量同步、不删目标目录、保留游戏侧 SolarSystem 天体配置）。PFL 交付 DLL 不由 NFexp 工程重建；如需更新 PFL，按 PFL 自己的固定 SDK Release 流程处理。

## 7. 测试与校验的路径约定

- C# 测试把两棵树的 Def XML 都拷进输出目录的 `Defs\`（`PioneerFramework.Tests.csproj` 里两条 `<None Include>`），所以测试代码继续按 `Defs\<相对路径>` 读；
- `CelestialDefaultContentTests.DataPath` 先找 `1.7/Defs`，找不到再找 `NFexp/1.7/Defs`；
- `tools/validate_config.py` 把 `NFexp/1.7/Defs` 加进了扫描列表（本体校验照做，About/Assemblies 这类包级项仍只对 PFL 的 1.6/1.7 生效）；
- Python 工具测试（`test_celestial_payload.py` / `test_map_generation_config.py`）用同样的「先 PFL 后 NFexp」查找。

## 8. 已知的临时状态

- `CelestialSystems.xml` 里的 `<populationPolicy>` 被注释掉了（2026-11-17，为测试方便只保留地月系与赭砂）；恢复 = 取消注释，`PF_DefaultCelestialPopulation` 定义仍在。
- 航天原型临时参数（100 kg 科学件、50 钢铁/5 零部件/3000 工作量、1 单位化合燃料=100 kg、R10–R12 试测成本等）集中在 `Source/NFexp/Research/AerospaceConstants.cs` 与 Def XML；待试玩确认。
- 动态提示/部分 UI 文案目前为中文硬编码；Def 标签/描述已提供中英 DefInjected。
## 9. 2026-12-28 更新：载荷自动装载、简易台直接加料、真实探空（A2）

- **载荷**：准备发射时自动装入工位 30 格内最近科学件（忽略玩家禁用、保留唯一归属）；工位附近手动按钮同口径；飞行终结后清单归档/复位，同一工位可再次发射。`CompPayloadManifest` 新增 `TryAutoLoadScienceForLaunch`、`TryResetForNextFlight`、`ArchiveAfterFlightSettled`。
- **简易台直接加料**：Simple 工位从 30 格内松散 `Chemfuel` 按整单位搬入（1 单位=100 kg，逐罐账本守恒，不经过储罐/控制台）；自动加注、手动 `LoadNearbyFuelNow`/回输 `ReturnNearbyFuelNow`、状态 `NearbyFuelStatus`；Orbital 仍走储罐。`CompPropellantStore.intakeEnabled` 默认 true。
- **探空**：`NFexp/1.7/Defs/ShipParts/NFexp_Sounding.xml` 新增单件 `DMSNF_SoundingVehicle`（600 kN 引擎+10 t 罐+载荷舱+控制核心，沿用 Engine_Lifter_Small 参数）；`Source/NFexp/Launch/SoundingFlightService.cs` 用 PFL 公开物理建无图编队、垂直上升→出大气层→弹道返回→动力着陆（PFL `LandGroup` 安全接地）→回收载荷→提交 A2；不修改 PFL。为什么必须单件：PFL 对多 part 无图编队触地一律残骸。
- **校验**：`SoundingTests` 6 条；当前 130/130 通过；validate 314 defs。
- **仍未接通**：A5 再入（R4/R8 仍锁）、A6 对接接口、A8/A9 来源；探空实机未验。

## 10. 2026-12-28 追加：PFL 通用接口与 A5/A6/A8/A9

- **授权**：用户明确同意补 PFL 通用接口；授权件 `Source/PioneerFramework/DesignNotes/后端变更授权-20261228-PFL通用返回与对接接口.md`。PFL DLL 用 `tools/rebuild-dll.ps1`（SDK 10.0.402 Release）重建。
- **PFL 新增**：`SpaceGameComp.GroupSafelyLanded/GroupCrashed` + `GroupLandingEvent` + 每组 `flightMaxAltitudeMeters/flightHasExitedAtmosphere/lastLanding*`（`GroupLanded` 语义不变）；`CraftDockingService.AddDockingInterface/DockMechanical`；并行代理的 `GroundLaunchLoad`（实际燃料/载荷）。
- **A5 再入**：单件 `DMSNF_ReentryVehicle`（100 t 罐/1.2 MN/5.8 t 干重）+ `ReentryFlightService`：PFL 正常入轨→220 m/s 离轨→气动再入→20 km 以下按地表相对速度反推着陆→PFL 安全接地→回收载荷→`ReentrySuccess/Reentry`。
- **A6 对接**：`DMSNF_DockingModule` + 对接试验预设；CraftRecord 登记 PFL 对接接口；两枚入轨交会 ≤10 km 后 `DockMechanical` → A6。
- **A8 补给**：`DockingSupplyService` 在已对接的两枚 NF 试验箭间转移 5 t 推进剂（质量守恒）→ `RoutineSpaceOperation/Routine`。
- **A9 穿梭**：`DMSNF_ShuttleVehicle` + 穿梭预设；复用再入服务（missionKind=Shuttle）→ `ShuttleFlight/Shuttle`，不要求载荷。
- **测试**：PFL Pure 1704/1704、Integration 2552/2552、PFL 后端/DLL/1.6 门禁通过；NFexp 142/142；validate 318 defs。
- **未实机验证**：A5/A6/A8/A9 全部需要游戏内验收（尤其 A5 入轨余量与再入气动、A6 Dock 实际写入、A8 转移后轨道、A9 往返）。
