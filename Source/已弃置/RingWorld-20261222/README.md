# RingWorld 旧星环归档（W5，2026-12-22）

> 本目录任何文件都不参与编译、测试或 RimWorld 加载。原件按原相对路径保留，供对照/取回。

## 为什么归档

P5 巨构去层迁移的 **W5（切入口 + 旧星环归档，P5.2e）**：去层星环改由 RMS 的 `RMS_RingWorld_Node` / `rms.tilegen.ring` / `RmsRingInstances` / W4 实例驱动呈现负责。
旧 PFL 的 `PF_RingWorld` 专属层、`PF_RingTiles` 生成步、`PF_Megastructure_RingWorld`（backend `pfl.ring`）、`PF_RingWorld_Node`（`pfl.tilegen.ring`）及旧 AI 层桥/旧绘制层/旧调试入口随之退役，全部退出产品编译与加载路径。
旧档带 `PF_RingWorld` 层由 RMS 读档守卫红字拒绝（见 `RMS/Sources/RetiredPlanetLayerGuard.cs`），不静默丢对象。

## 归档清单（41 个 git mv 原件 + 2 个 Keyed 原件）

### 1. 产品源码 27 个（原 `Source/PioneerFramework/World/RingWorld/`，现存档 `World/RingWorld/`）

- 原根目录（21）：`RingFadeTuning.cs`、`RingGridAdapter.cs`、`RingSurfaceLayer.cs`、`RingWorldCamera.cs`、`RingWorldColonyService.cs`、`RingWorldDebugActions.cs`、`RingWorldEnvironment.cs`、`RingWorldFade.cs`、`RingWorldMotion.cs`、`RingWorldObjects.cs`、`RingWorldPatches.cs`、`RingWorldPathing.cs`、`RingWorldQueries.cs`、`RingWorldSaveData.cs`、`RingWorldService.cs`、`WorldDrawLayer_RingGlow.cs`、`WorldDrawLayer_RingHighlight.cs`、`WorldDrawLayer_RingOrnaments.cs`、`WorldDrawLayer_RingShell.cs`、`WorldDrawLayer_RingTerrain.cs`、`WorldGenStep_RingTiles.cs`。
- 原 `Adapters/`（6）：`RingBackendProvider.cs`、`RingFrameworkCompatibility.cs`、`RingSurfaceGeometryProvider.cs`、`RingTileGenerator.cs`、`RingViewGeometryAdapter.cs`、`RingWorldNativeBackend.cs`。
- 留在 PFL 的纯几何/材质/数据/取景库 16 个（未动）：`Core/` 12 个（`RingParameters`、`RingTopology`、`RingGeometry`、`RingPathSearch`、`RingViewFraming`、`RingSurfaceFrame`、`RingRotation`、`RingClimate`、`RingCameraFollow`、`RingIndustrialGeometry`、`RingOrnamentGeometry`、`RingTileDeclarationPayload`）+ `RingWorldMaterials`、`RingGlowMaterials`、`RingOrnamentMaterials`、`RingWorldVisualState`。贴图/着色器/材质未归档。
- **通用引擎改写保留**：`RingTileGenerator.cs` 里属于 `MegastructureManager` 的与领域无关的装配/对账部分（`DumpTileData`、`AssembleTiles`、`ReconcileTilesOnLoad` 与两个通用调试动作）重写在 `Source/PioneerFramework/World/Megastructures/Runtime/TileReconcileManager.cs`；旧 `RingTileGenerator` 类、旧环专用内建注册、旧 `UpgradeResolvedPayload`、`RingByDeclarationDefinition`/`CreateRingByDeclaration` 与旧环调试动作不再保留于产品代码。`RegisterBuiltinTileGenerators` 仅留 `TestTileDomain.TestTileGenerator`。

### 2. Defs 3 个（原 `1.7/Defs/`）

- `MegastructureDefs/ManagedRing.xml`（旧 `PF_Megastructure_RingWorld` / `pfl.ring`）
- `Megastructures/RingWorldByDeclaration.xml`（旧 `PF_RingWorld_Node` / `pfl.tilegen.ring`）
- `PlanetLayerDefs/PlanetLayers_RingWorld.xml`（旧 `PF_RingWorld` 层 Def + `PF_RingTiles` 生成步）

### 3. 语言 XML 6 个（原 `1.7/Languages/`）

- DefInjected 4 个：`ChineseSimplified/English` × `MegastructureDef/ManagedRing.xml`、`PlanetLayerDef/RingWorld.xml`。
- Keyed 原件 2 个：`ChineseSimplified/Keyed/RingWorld.xml`、`English/Keyed/RingWorld.xml`（含旧 7 个调试/提示键等全文）。
- 生效的新 `Keyed/RingWorld.xml` 只保留新路径仍在使用的 `PF_RingColonyName`（`RingParameters.DefaultColonyNameKey` / RMS `RMS_RingWorld.xml` payload 引用）；其余旧键已随原件归档。

### 4. 旧运行时测试 5 个（原 `Source/PioneerFramework.Tests/`）

- `RingWorldIntegrationTests.cs`、`RingWorldManagedLifecycleTests.cs`、`RingWorldManagedSaveTests.cs`、`RingWorldSaveTests.cs`、`RingWorldVisualAssetTests.cs`。
- `ArtificialSurfaceGridTests.cs` 仅移除旧 `RingSurfaceLayer` 专用用例，保留两条通用网格桥测试；`PioneerFramework.Pure.Tests` 的保留纯库测试全部更新后通过。

### 5. 关联接线改动（不在本归档目录）

- P-2：`SurfaceNativeBridge.Install(_ => { })` 的启动安装从旧 `RingWorldStartup` 迁到 `Source/PioneerFramework/World/Megastructures/Adapters/Surfaces/SurfaceNativeBootstrap.cs`（`[StaticConstructorOnStartup]`，非 RingWorld 目录）；环专用 3 个 shape hooks 随旧层退役。
- `Debug/DebugTabMenu_PFL.cs`：移除 7 个旧星环调试动作。
- `World/Megastructures/Core/TileGeneration.cs`：旧 `TileGenKind.RingSurface` 保留枚举值（兼容旧数值）但从 `TileGenRules` 桥接表移除（`Validate` 报 `MissingBridge`）。
- PFL 交付件 `1.7/Assemblies/PioneerFrameworkLite.dll` 已用 Release 重编。

## 取回代价

整体搬回原路径并恢复 `RingTileGenerator` 旧环部分/内建注册/Def/语言/调试入口即可对照；但 W5 已切到 RMS 新路径，取回旧环属于回退版本，不应与新路径同时作为默认入口。
