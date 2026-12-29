> [English Translation](#english-translation)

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

## 4. 目录结构

```
NFexp/
├── About/About.xml                    依赖 PFL、loadAfter PFL、仅 1.7
├── LoadFolders.xml                    只声明 v1.7 → 1.7/
└── 1.7/
    ├── Defs/
    │   ├── CelestialBodies/
    │   │   ├── CelestialBodies_SolarSystem.xml     Sun / Earth / Moon / ZheSha
    │   │   └── CelestialBodies_PlanetKinds.xml     6 种行星预设
    │   └── CelestialFramework/
    │       ├── CelestialSystems.xml                默认星系 PF_DefaultCelestialSystem
    │       ├── CelestialPopulation.xml             程序化星系策略（当前在系统 Def 里被注释停用）
    │       ├── CelestialProfiles.xml               地/月生态档
    │       ├── CelestialPlanetKindProfiles.xml     行星种类生态档
    │       ├── CelestialVisualProfiles.xml         地/月/赭砂/恒星视觉
    │       ├── CelestialPlanetKindVisuals.xml      行星种类视觉
    │       └── LocalMapRecipes.xml                 本地地图配方
    ├── Patches/                       （空）
    ├── Languages/{ChineseSimplified,English}/Keyed/   （空）
    └── Textures/                      （空）
```

暂无 `Assemblies/`：纯内容，不带 DLL。要写 C# 时再建 `Source/NFexp/` 工程并把产物落到 `1.7/Assemblies/`。

## 5. 加载顺序与依赖

```
Harmony → PioneerFrameworkLite → NFexp
```

**NFexp 现在是开局的必需品**：PFL 的 `CelestialWorldBootstrap.DefaultSystem` 仍指向 `PF_DefaultCelestialSystem`，而这个 Def 已经在本包里。

- 装了 NFexp：建世界时启用天体框架；
- 只装 PFL：`CelestialWorldBootstrapHooks.BeginFreshWorld` 找不到系统定义，会打一条警告并**跳过天体框架**（不再中断原版建世界）。

## 6. 部署

```powershell
# 先 PFL（构建 + 同步 1.7 包），再 NFexp
powershell -ExecutionPolicy Bypass -File tools/Deploy-LiteToGame.ps1 -Version 1.7
powershell -ExecutionPolicy Bypass -File tools/Deploy-NFexpToGame.ps1
```

目标目录：`Mods\PioneerFrameworkLite` 与 `Mods\NFexp`。两边都要在场，游戏里才有天体系统。

## 7. 测试与校验的路径约定

- C# 测试把两棵树的 Def XML 都拷进输出目录的 `Defs\`（`PioneerFramework.Tests.csproj` 里两条 `<None Include>`），所以测试代码继续按 `Defs\<相对路径>` 读；
- `CelestialDefaultContentTests.DataPath` 先找 `1.7/Defs`，找不到再找 `NFexp/1.7/Defs`；
- `tools/validate_config.py` 把 `NFexp/1.7/Defs` 加进了扫描列表（本体校验照做，About/Assemblies 这类包级项仍只对 PFL 的 1.6/1.7 生效）；
- Python 工具测试（`test_celestial_payload.py` / `test_map_generation_config.py`）用同样的「先 PFL 后 NFexp」查找。

## 8. 已知的临时状态

- `CelestialSystems.xml` 里的 `<populationPolicy>` 被注释掉了（2026-11-17，为测试方便只保留地月系与赭砂）；恢复 = 取消注释，`PF_DefaultCelestialPopulation` 定义仍在。

---

## English Translation

# NFexp — Content Add-on Pack for PFL

> 2026-11-17: Converted from an empty shell into the holder of **PFL's default celestial body content**. PFL's `1.7/Defs` no longer contains any star systems/celestial bodies.

## 1. One-Sentence Summary

PFL handles only mechanisms and skeletons, while NFexp holds the concrete filler that "should not be stuffed into the framework": star systems and celestial bodies, planet kinds, ecological/visual profiles, map recipes, and future payloads / parts / buildings / research / recipes.

## 2. Why It Is a Separate Mod

| Reason | Explanation |
|---|---|
| Framework carries no content | PFL's deliverables and determinism gates should not be perturbed by "adding a planet" |
| Debugging cost | DMS:NF is large and its mechanics are nearly unrelated to PFL; NFexp depends only on PFL and is minimally runnable |
| Future convergence | The target state is merging into DMS:NF as the content layer of the full version; for now, keep it independently evolvable |

## 3. Boundaries (Hard Constraints)

1. **Do not modify PFL's mechanisms or backend**—use only its public APIs and Defs; PFL's backend lock does not apply here, but "do not overstep boundaries" applies equally;
2. **Do not work around missing hooks here**—when a new API is needed on the PFL side, go through an authorization document in PFL first; NFexp must not invent shadow mechanisms;
3. **Independent packageId**: `NewFrontierTeam.NFexp`; save prefixes must not mix with PFL / DMS:NF.

## 4. Directory Structure

```
NFexp/
├── About/About.xml                    Depends on PFL, loadAfter PFL, 1.7 only
├── LoadFolders.xml                    Declares only v1.7 → 1.7/
└── 1.7/
    ├── Defs/
    │   ├── CelestialBodies/
    │   │   ├── CelestialBodies_SolarSystem.xml     Sun / Earth / Moon / ZheSha
    │   │   └── CelestialBodies_PlanetKinds.xml     6 planet kind presets
    │   └── CelestialFramework/
    │       ├── CelestialSystems.xml                Default star system PF_DefaultCelestialSystem
    │       ├── CelestialPopulation.xml             Procedural star system policy (currently commented out in the system Def)
    │       ├── CelestialProfiles.xml               Earth/Moon ecological profiles
    │       ├── CelestialPlanetKindProfiles.xml     Planet kind ecological profiles
    │       ├── CelestialVisualProfiles.xml         Earth/Moon/ZheSha/star visuals
    │       ├── CelestialPlanetKindVisuals.xml      Planet kind visuals
    │       └── LocalMapRecipes.xml                 Local map recipes
    ├── Patches/                       (empty)
    ├── Languages/{ChineseSimplified,English}/Keyed/   (empty)
    └── Textures/                      (empty)
```

No `Assemblies/` for now: pure content, no DLL. When C# code needs to be written, create a `Source/NFexp/` project and output its artifact to `1.7/Assemblies/`.

## 5. Load Order and Dependencies

```
Harmony → PioneerFrameworkLite → NFexp
```

**NFexp is now required at game start**: PFL's `CelestialWorldBootstrap.DefaultSystem` still points to `PF_DefaultCelestialSystem`, and that Def now lives in this pack.

- With NFexp installed: the celestial framework is enabled during world generation;
- With only PFL installed: `CelestialWorldBootstrapHooks.BeginFreshWorld` cannot find the system definition, logs a warning, and **skips the celestial framework** (no longer interrupts vanilla world generation).

## 6. Deployment

```powershell
# 先 PFL（构建 + 同步 1.7 包），再 NFexp
powershell -ExecutionPolicy Bypass -File tools/Deploy-LiteToGame.ps1 -Version 1.7
powershell -ExecutionPolicy Bypass -File tools/Deploy-NFexpToGame.ps1
```

Target directories: `Mods\PioneerFrameworkLite` and `Mods\NFexp`. Both must be present for the celestial system to appear in-game.

## 7. Path Conventions for Tests and Validation

- C# tests copy Def XMLs from both trees into `Defs\` in the output directory (two `<None Include>` entries in `PioneerFramework.Tests.csproj`), so test code continues reading from `Defs\<relative-path>`;
- `CelestialDefaultContentTests.DataPath` checks `1.7/Defs` first, then falls back to `NFexp/1.7/Defs`;
- `tools/validate_config.py` adds `NFexp/1.7/Defs` to its scan list (body validation still runs; package-level checks like About/Assemblies still apply only to PFL's 1.6/1.7);
- Python tool tests (`test_celestial_payload.py` / `test_map_generation_config.py`) use the same "PFL first, then NFexp" lookup.

## 8. Known Temporary State

- `<populationPolicy>` in `CelestialSystems.xml` is commented out (2026-11-17, keeping only Earth-Moon system and ZheSha for testing convenience); to restore, uncomment it—the `PF_DefaultCelestialPopulation` definition is still present.
