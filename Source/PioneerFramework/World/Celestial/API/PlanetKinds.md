> [English Translation](#english-translation)

# 通用行星种类

适用 RimWorld 1.7 / 天体框架存档 v4（v1/v2/v3 旧档明确拒绝为 UnsupportedSaveVersion，不迁移，需新建世界）。六类均为可以反复实例化的 `CelestialBodyDef`，已随主 Mod 加载。默认 `PF_DefaultCelestialSystem` 仍只生成太阳、地球和月球。

| DefName | 种类 | 覆盖示例 | 默认地表 |
| --- | --- | --- | --- |
| `PF_BarrenPlanet` | 荒芜行星 | 水星、火星一类荒芜地表；也适用于月球 | 岩原、尘原、极区冰，默认真空 |
| `PF_TemperatePlanet` | 温带行星 | 地球一类具有多种气候带的岩质天体 | 原版地形、生态与殖民地地图 |
| `PF_GreenhousePlanet` | 温室行星 | 金星一类浓厚大气天体 | 灼热干燥地表，代表温度 460°C |
| `PF_FrozenPlanet` | 冰封行星 | 冰卫星、外太阳系冰质小天体 | 冰原与岩石露头，默认真空，代表温度 -160°C |
| `PF_GasGiant` | 气态巨行星 | 木星、土星一类天体 | 无常规可登陆地表 |
| `PF_IceGiant` | 冰巨行星 | 天王星、海王星一类天体 | 无常规可登陆地表 |

表中是宽泛的游戏内容分类。“温带”模板同时包含热带、沙漠与极地；`IceGiant` 描述组分，不表示可以登陆冰面。太阳、卫星、矮行星等轨道或天文学身份独立于这组环境分类。卫星可复用荒芜或冰封模板，提供者的 `bodyType` 与父子关系由作者明确配置。

## 使用入口

### 开发者菜单测试

重新启动游戏加载本次 DLL，开启开发者模式，在调试菜单的 **PFL 测试 → 77 场景 · 行星种类** 中使用：

- **行星种类测试面板**：单独选择一种模板创建，显示测试实例的地表、地图、大气能力和请求结果。
- **创建六类测试天体**：打开面板并一次创建六类。测试实例绕**主光源恒星**（默认地月系 = 太阳）布置在分离的开普勒圆轨上，轨道带从根天体轨道外缘之外开始（默认在地球轨道之外），重复创建会继续向外扩展；原模板和默认天体保持不变。
  - 2026-11-09 起的行为变更：旧版把测试实例挂到**根天体**（默认地月系 = 地球）下，六颗相对地球各有不同周期（246,389–3,884,436 s），但绝对状态 = Earth(t) + 局部轨道，Earth 绕日的 12,910.7 m/s 是公共项（局部速度仅 686–1,721 m/s）⇒ PFView 里六颗看起来都以地球角速度绕恒星转。现在父体改为恒星，六颗各自按恒星 GM（默认 2e16）公转，角速度互不相同。旧版创建的实例仍留在原父体下，可用 **清理测试天体** 后重新创建。
- **天体实例**：原有通用检查窗口，可以查看整个世界的实例。

创建后若游戏暂停，点击 **在当前时刻处理挂起请求**。此操作提交请求，物理时间保持不变。每个实例可使用 **在 PFView 中查看**、**生成地表**、**生成地面地图** 和 **移除天体**。生成地表后会切到世界视图；先选中该地表上的一个地块，再重新打开面板生成 250×250 地图。两种巨行星显示“无可登陆地表”，地表和地图按钮禁用。

测试面板会显示实际 **PlanetLayer #编号**；世界地图的 **查看天体** 菜单也使用同一编号。菜单在每次点击时重新读取当前已生成的层，已存在的层可直接选择。若生成失败，面板保留错误代码与完整原因，并写入游戏日志，避免旧创建回执的 Applied 掩盖后续失败。PFView 中显示实例与实际生成地表仍是两个明确步骤。

**清理测试天体** 只处理本面板创建并带有专用标记的实例，仍执行框架的引用保护。存在地图、飞船或其他引用的实例会保留并显示原因。关闭后重新打开同一世界的面板可继续观察等待请求，不会自动重新创建；完成的请求释放其专用代次。测试天体会进入正常存档，建议使用测试世界。

本入口提供人工验收操作；真实 UI、外观和实际地图/存档行为仍需游戏内核对。

### XML 与 API

游戏开发者天体窗口的创建菜单会列出这六个 Def。创建只产生天体实例；四种固体天体通过显式请求按需生成地表，殖民地地图仍需另行请求。两种巨行星没有 surface、biomes、map.generation 能力，地表请求会被拒绝。

第三方系统可直接使用 `<bodyDef>PF_BarrenPlanet</bodyDef>` 等模板。每个系统条目可用 `compOverrides` 按稳定组件 key 替换或增加组件，并显式填写父条目与初始化引用。创建多个条目时应分别配置轨道，避免共用预设相位而重叠。完整系统结构见 [公开 API](README.md) 与实际 `1.7/Defs/CelestialFramework/CelestialSystems.xml`。

动态创建使用现有数据 API，例如：

```csharp
public static CelestialOperation CreateBarrenPlanet(
    string operationId, long epoch, CelestialInstanceId parent,
    CelestialInstanceId frameOrigin, CelestialInstanceId primaryLight)
{
    var services = CelestialWorldServices.TryGetCurrent()
        ?? throw new InvalidOperationException("Celestial services unavailable.");
    var query = services.Query;
    var scope = new CelestialOperationScope(operationId, query.WorldSessionId,
        query.CaptureCatalog().Revision, epoch);
    // ⚠ 必须显式给轨道：模板默认运动是"地球日心轨道"（r=120,000,000 m / T=58,400 s / φ=0）。
    //   不覆盖 motion 的 radius/period/phase ⇒ 多个实例轨道完全相同、角速度相同，甚至彼此重合。
    //   下面的圆轨按父体 GM 自洽：T = 2π√(r³/GM)。真实系统里 r、T、φ 应由系统编排器决定。
    const double orbitRadius = 150000000.0;
    const double parentGm = 2e16;                       // 例：太阳 GM；绕行星时换成该行星的 GM
    double orbitPeriod = 2 * Math.PI * Math.Sqrt(orbitRadius * orbitRadius * orbitRadius / parentGm);
    return services.Bodies.Create(new(scope, "PF_BarrenPlanet", "barren",
        ParentId: parent,
        InitializationReferences: new Dictionary<string, CelestialInstanceId> {
            ["frameOrigin"] = frameOrigin, ["primaryLight"] = primaryLight },
        ParameterOverrides: new[] {
            new CelestialParameterOverride("shape", "radiusMeters", Value: 2500000),
            new CelestialParameterOverride("motion", "gravitationalParameter", Value: 4e12),
            new CelestialParameterOverride("motion", "motion.orbitRadiusMeters", Value: orbitRadius),
            new CelestialParameterOverride("motion", "motion.orbitPeriodSeconds", Value: orbitPeriod),
            new CelestialParameterOverride("motion", "motion.orbitPhaseRadians", Value: 0.0) }));
}
```

调用方先 `Bodies.OpenEpoch` 获取开放代次；保留回执 ID 并查询到终态，在该代次没有 pending 后再显式关闭。`frameOrigin` 应与当前系统的既有提供者配置一致；`primaryLight` 必须指向有 light.source 能力的实例。不要根据界面名称猜测身份或在结果未明确时更换代次重放。

## 代表性参数与覆盖

| 模板 | 半径 m | GM m³/s² | 自转周期（motion `rotation.periodSeconds`） |
| --- | ---: | ---: | ---: |
| 荒芜 | 2,500,000 | 4e12 | 60,000 |
| 温带 | 5,000,000 | 2e14 | 60,000 |
| 温室 | 5,000,000 | 2e14 | 1,200,000 |
| 冰封 | 1,200,000 | 8e11 | 60,000 |
| 气态巨行星 | 12,000,000 | 2e15 | 25,000 |
| 冰巨行星 | 8,000,000 | 5e14 | 40,000 |

这些是框架尺度下的代表预设。精确制作某个真实天体时需覆盖其物理参数与运动初始化。默认圆轨道半径为 120,000,000 m、周期 58,400 s、相位 0；没有按太阳系八颗行星的真实轨道排列，也没有自动加入默认世界。六个可选模板现使用同一提供者的 readable motion v2，并保留旧圆轨道提供者兼容。

⚠ 这组默认运动是从**地球绕太阳的日心轨道**复制的（反推中心 GM≈2.00022e16≈太阳 2e16；若按地球 GM=2e14 算，同一半径的正确周期是 584,032 s）。因此**任何不覆盖 motion 的实例化入口**（通用窗口「从模板创建天体」、数据 API 只改 radius/GM、XML 系统条目只写 `<bodyDef>`）都会得到完全相同的轨道：作为根行星的子体会落在根行星外侧同一圆并与根天体径向锁定，作为恒星子体则与地球共轨；多个实例会彼此重合、角速度相同。**行星种类测试面板会按父体 GM 逐实例重算开普勒轨道，不在此列。** 用 API/XML 创建多个天体时必须显式覆盖 `motion.orbitRadiusMeters` / `motion.orbitPeriodSeconds` / `motion.orbitPhaseRadians`（见下方示例），否则请改用测试面板。

表中的**自转周期以 motion 的 `rotation.periodSeconds` 为权威**（物理实例表、视觉缓存与投影共用同一解析）；`environment` profile 的 `dayLengthTicks` 只是没有物理绑定的天体才使用的兼容 fallback，不是第二真源。已发货模板同时声明两者时保持一致（内容一致性测试只锁模板 XML）；运行期以 motion 为准，程序化生成会按规则改写 spin，生成实例不要求与模板环境值相等。制作新模板改自转请改 motion。大气同理拆成两个字段：**物理大气顶** `air.topAltitude`（阻力/天空 α/高度阈值/大气顶判定）与**视觉壳高度** `atmosphereVisual.shellHeightMeters`（壳半径 = R + 壳高度，壳厚度 = 高度 × 2），两者独立、可不等。逐字段域与覆盖路径见 [作者表](PlanetAuthoring.md)。

组件 key：`shape`、`motion`、`surface`、`biomes`、`maps`、`environment`、`air`、`visual`、`atmosphereVisual`、`clouds`。只有实际具备的能力才提供对应组件。`ParameterOverrides` 可修改组件显式支持的数值参数；readable motion 数字支持 `motion.FIELD` / `motion.rotation.FIELD` 参数范围与覆盖；字符串/布尔/引用通过完整 typed motion 组件替换。精确字段、单位、有效区间与codec版本见 [作者表](PlanetAuthoring.md)。

每个模板同时提供 `Name="PF_<种类Def后缀>Base"` 作为 XML 继承名，例如 `PF_BarrenPlanetBase`、`PF_IceGiantBase`。派生 Def 可覆盖 label、category、tags；替换 XML `comps` 列表使用 `Inherit="False"` 并提供完整列表，列表不按 key 自动合并。系统条目的 `compOverrides` 则由框架按 key 处理。派生新 Def 需增加自己的中英文 DefInjected 文本。

## 环境能力与边界

- 荒芜和冰封预设使用专用真空群落。制作有稀薄大气的荒芜行星时，需要同时选择合适的群落/环境 profile，并加入大气组件；只添加空气阻力参数不会改变原生真空规则。
- 温室预设提供固定高温地表、指数大气阻力和云层。本模板显式配置 pressure/composition 与 exposure，具有高压、缺氧和 CO2 毒性危险；云图本身只提供外观。
- 四种新增专用群落均 `generatesNaturally=false`，原版地球不会自然选中它们。地图配置过滤植物、动物、河流及部分人造遗迹步骤，替换土壤和砂砾；矿物与岩体继续使用既有地图生成规则。
- `category`/`tags` 只作开放元数据，能力以组件为准。真空、寒冷、浓厚大气等标签描述当前预设；覆盖组件后需同步调整标签。火山、地下海洋、行星环、潮汐锁定可由扩展组合，不会因标签自动产生效果。
- 外观使用已有颜色、大气壳与原版云图；两巨行星显式选择程序条带，不生成专用贴图。真实游戏中的视觉、登陆和存档重载需另行验收。

## 文件

- `1.7/Defs/CelestialBodies/CelestialBodies_PlanetKinds.xml`：六种可创建、可继承的模板。
- `1.7/Defs/CelestialFramework/CelestialPlanetKindProfiles.xml`：四个外星地表/地图/环境组合（荒芜、冰封、温室、温带）。
- `1.7/Defs/CelestialFramework/CelestialPlanetKindVisuals.xml`：地表、大气和云层外观。
- `1.7/Defs/BiomesDefs/Biome_PlanetKinds.xml`：专用群落与原生 XML 继承基类。
- `1.7/Languages/{ChineseSimplified,English}/DefInjected/*/PlanetKinds.xml`：完整配套本地化。

## 参数化内容与实际调试变体

六个 Def 身份保持不变，默认系统仍只创建太阳、地球、月球。四固体模板显式启用冻结的climate/exposure、Parameterized地形与map diversity；温带使用独立profile，原Earth profile保持原样。温带海洋覆盖率范围0.45–0.7；起伏与矿物丰度各实例独立解析。温室压强9.2MPa、温度733K、CO2比例0.965；温带101325Pa、288K、O2比例0.21。两巨行星有pressure/composition与v2条带/云外观，始终没有常规surface/biomes/maps能力。

创建菜单在既有窗口中提供 Default、ThinAir（荒芜600Pa氮气）、Synchronous（荒芜对父体同步）、Ocean（温带0.8海洋/1500mm雨量）、Arid（温带0.02海洋/100mm雨量）、Atmospheric（冰封150kPa氮气）选项。气态/冰巨行星及温室有各自Default。改变大气存在性的变体通过显式组件组合，同时选择非真空原生群落；不修改共享Def。氮气并不提供氧气。同步变体显式带上目标初始化引用，真实提供者保留v2北轴、相位和方向设置。

面板在原有请求/地表导航下显示当前实例半径、密度、GM、重力、逃逸速度、运动、组分、冻结气候、地形、地图候选、视觉与未防护每日风险；查询样本显示坐标、群落、显示tick和物理时刻。缺能力明确标未知。当前Def半径范围仅作作者参考，修改XML不能更改已保存实例的展示值。查询只读取ready能力与现有层；不自动建层或地图。

详细的全部字段、固定/范围/权重语法、ParameterOverrides、完整列表/组件替换、DLC条件、滤毒室内模型和人工验收清单见 [PlanetAuthoring.md](PlanetAuthoring.md)。GPU画面、完整地图、设备手感和真实存读档仍为UNCHECKED。

---

## English Translation

# Generic Planet Kinds

Applies to RimWorld 1.7 / celestial framework save format v4 (old v1/v2/v3 saves are explicitly rejected as `UnsupportedSaveVersion` without migration and require a new world). All six kinds are repeatedly instantiable `CelestialBodyDef`s loaded with the main mod. The default `PF_DefaultCelestialSystem` still generates only the Sun, Earth, and Moon.

| DefName | Kind | Coverage Examples | Default Surface |
| --- | --- | --- | --- |
| `PF_BarrenPlanet` | Barren planet | Mercury-, Mars-like barren surfaces; also suitable for moons | Rock plains, dust plains, polar ice; vacuum by default |
| `PF_TemperatePlanet` | Temperate planet | Earth-like rocky bodies with multiple climate zones | Vanilla terrain, ecology, and colony maps |
| `PF_GreenhousePlanet` | Greenhouse planet | Venus-like thick-atmosphere bodies | Scorching arid surface, representative temperature 460 °C |
| `PF_FrozenPlanet` | Frozen planet | Icy moons and outer-system small icy bodies | Ice sheets and rocky outcrops, vacuum by default, representative temperature -160 °C |
| `PF_GasGiant` | Gas giant | Jupiter-, Saturn-like bodies | No ordinary landable surface |
| `PF_IceGiant` | Ice giant | Uranus-, Neptune-like bodies | No ordinary landable surface |

The table shows broad gameplay content categories. The "temperate" template includes tropical, desert, and polar zones; `IceGiant` describes composition, not a landable ice surface. Orbital or astronomical identities such as star, moon, or dwarf planet are independent of these environment categories. Moons can reuse the barren or frozen templates; `bodyType` and parent-child relationships are configured explicitly by authors.

## Entry Points

### Dev Menu Testing

Restart the game to load the current DLL, enable Dev Mode, and use **PFL 测试 → 77 场景 · 行星种类** in the debug menu:

- **行星种类测试面板** (Planet Kind Test Panel): pick a single template to create and inspect its surface, map, atmosphere capabilities, and request outcomes.
- **创建六类测试天体** (Create Six Test Bodies): opens the panel and creates all six kinds at once. Test instances are placed on separated Keplerian circular orbits around the **primary light star** (default Earth-Moon system = Sun), starting outside the root body's orbital edge (outside Earth's orbit by default) and extending outward on repeated creation; original templates and default bodies remain unchanged.
  - Behavioral change since 2026-11-09: older builds parented test instances to the **root body** (default Earth-Moon system = Earth), so although the six had distinct periods relative to Earth (246,389–3,884,436 s), their absolute state was `Earth(t) + local orbit`, where Earth's 12,910.7 m/s around the Sun dominated (local speed only 686–1,721 m/s)—making all six appear to orbit the star at Earth's angular rate in PFView. Now the parent is the star, so each orbits under the star's GM (default 2e16) at its own angular velocity. Instances created by older builds remain under their old parent; use **清理测试天体** (Clean Up Test Bodies) and recreate.
- **天体实例** (Celestial Instances): the existing generic inspector window showing all instances in the world.

If the game is paused after creation, click **在当前时刻处理挂起请求** (Process Pending Requests at Current Time). This commits requests without advancing physics time. Each instance supports **在 PFView 中查看** (View in PFView), **生成地表** (Generate Surface), **生成地面地图** (Generate Surface Map), and **移除天体** (Remove Body). Generating a surface switches to the world view; select a tile on that surface, then reopen the panel to generate a 250×250 map. Both giant planet kinds display "无可登陆地表" (No landable surface) with the surface and map buttons disabled.

The test panel displays the actual **PlanetLayer #ID**; the world map's **查看天体** (View Body) menu uses the same number. The menu refreshes the currently generated layers on every click, allowing direct selection of existing layers. If generation fails, the panel keeps the error code and full reason and writes them to the game log so an older creation receipt's `Applied` does not mask the subsequent failure. Showing an instance in PFView and actually generating its surface remain two separate explicit steps.

**清理测试天体** handles only instances created by this panel with its dedicated marker, while still enforcing framework reference protection. Instances holding maps, ships, or other references are kept with the reason displayed. Closing and reopening the panel in the same world continues observing pending requests without automatically recreating anything; completed requests release their dedicated epochs. Test bodies enter normal saves, so use a test world.

This entry point provides manual acceptance actions; actual UI, appearance, and live map/save behavior must still be verified in-game.

### XML and API

The dev celestial window's create menu lists all six Defs. Creation produces only the celestial instance; the four solid kinds generate surfaces on demand via explicit requests, and colony maps require a separate request. The two giant planet kinds lack `surface`, `biomes`, and `map.generation` capabilities, so surface requests are rejected.

Third-party systems can reference templates like `<bodyDef>PF_BarrenPlanet</bodyDef>` directly. Each system entry can use `compOverrides` to replace or add components by stable component key, specifying parent entries and initialization references explicitly. When creating multiple entries, configure distinct orbits so they do not share the preset phase and overlap. For the full system structure, see [Public API](README.md) and the live `1.7/Defs/CelestialFramework/CelestialSystems.xml`.

Dynamic creation uses the existing data API, for example:

```csharp
public static CelestialOperation CreateBarrenPlanet(
    string operationId, long epoch, CelestialInstanceId parent,
    CelestialInstanceId frameOrigin, CelestialInstanceId primaryLight)
{
    var services = CelestialWorldServices.TryGetCurrent()
        ?? throw new InvalidOperationException("Celestial services unavailable.");
    var query = services.Query;
    var scope = new CelestialOperationScope(operationId, query.WorldSessionId,
        query.CaptureCatalog().Revision, epoch);
    // ⚠ 必须显式给轨道：模板默认运动是"地球日心轨道"（r=120,000,000 m / T=58,400 s / φ=0）。
    //   不覆盖 motion 的 radius/period/phase ⇒ 多个实例轨道完全相同、角速度相同，甚至彼此重合。
    //   下面的圆轨按父体 GM 自洽：T = 2π√(r³/GM)。真实系统里 r、T、φ 应由系统编排器决定。
    const double orbitRadius = 150000000.0;
    const double parentGm = 2e16;                       // 例：太阳 GM；绕行星时换成该行星的 GM
    double orbitPeriod = 2 * Math.PI * Math.Sqrt(orbitRadius * orbitRadius * orbitRadius / parentGm);
    return services.Bodies.Create(new(scope, "PF_BarrenPlanet", "barren",
        ParentId: parent,
        InitializationReferences: new Dictionary<string, CelestialInstanceId> {
            ["frameOrigin"] = frameOrigin, ["primaryLight"] = primaryLight },
        ParameterOverrides: new[] {
            new CelestialParameterOverride("shape", "radiusMeters", Value: 2500000),
            new CelestialParameterOverride("motion", "gravitationalParameter", Value: 4e12),
            new CelestialParameterOverride("motion", "motion.orbitRadiusMeters", Value: orbitRadius),
            new CelestialParameterOverride("motion", "motion.orbitPeriodSeconds", Value: orbitPeriod),
            new CelestialParameterOverride("motion", "motion.orbitPhaseRadians", Value: 0.0) }));
}
```

Callers first call `Bodies.OpenEpoch` to obtain an open epoch, retain the receipt ID and poll until terminal state, and explicitly close the epoch only after it has no pending operations. `frameOrigin` must match the current system's existing provider configuration; `primaryLight` must point to an instance with `light.source` capability. Do not guess identity from display labels or replay under a new epoch when the outcome is ambiguous.

## Representative Parameters and Overrides

| Template | Radius m | GM m³/s² | Rotation Period (motion `rotation.periodSeconds`) |
| --- | ---: | ---: | ---: |
| Barren | 2,500,000 | 4e12 | 60,000 |
| Temperate | 5,000,000 | 2e14 | 60,000 |
| Greenhouse | 5,000,000 | 2e14 | 1,200,000 |
| Frozen | 1,200,000 | 8e11 | 60,000 |
| Gas giant | 12,000,000 | 2e15 | 25,000 |
| Ice giant | 8,000,000 | 5e14 | 40,000 |

These are representative presets at framework scale. To model a specific real-world body accurately, override its physical parameters and motion initialization. The default circular orbit has radius 120,000,000 m, period 58,400 s, and phase 0; the eight solar-system planets are not placed on real orbits, nor are they added to the default world automatically. All six optional templates now use readable motion v2 on the same provider while retaining legacy circular-orbit compatibility.

Note: this default motion was copied from **Earth's heliocentric orbit around the Sun** (back-solving central GM ≈ 2.00022e16 ≈ Sun 2e16; under Earth's GM = 2e14, the proper period at the same radius is 584,032 s). Therefore, **any instantiation path that omits motion overrides** (the generic window's "Create Body from Template", data API overriding only radius/GM, or XML system entries specifying only `<bodyDef>`) produces the exact same orbit: as a child of the root planet it sits on the same circle outside the root planet and stays radially locked to it; as a child of the star it co-orbits with Earth; multiple instances overlap at the same angular speed. **The Planet Kind Test Panel recomputes Keplerian orbits per instance from parent GM and is exempt from this.** When creating multiple bodies via API/XML, explicitly override `motion.orbitRadiusMeters` / `motion.orbitPeriodSeconds` / `motion.orbitPhaseRadians` (see example above), or use the test panel instead.

In the table above, **rotation period takes motion's `rotation.periodSeconds` as authoritative** (shared by physics instance table, visual cache, and projection); the `environment` profile's `dayLengthTicks` is only a compatibility fallback for bodies without a physics binding, not a second source of truth. Shipped templates keep the two consistent when both are declared (content-consistency tests only lock template XML); at runtime `motion` wins, and procedural generation may rewrite spin, so generated instances do not need to match the template's environment value. Change `motion` to change rotation period on new templates. Likewise, atmosphere splits into two fields: **physical atmosphere top** `air.topAltitude` (drag, sky alpha, altitude thresholds, top-of-atmosphere checks) and **visual shell height** `atmosphereVisual.shellHeightMeters` (shell radius = R + shell height, shell thickness = height × 2); the two are independent and may differ. See [Authoring Table](PlanetAuthoring.md) for per-field domains and override paths.

Component keys: `shape`, `motion`, `surface`, `biomes`, `maps`, `environment`, `air`, `visual`, `atmosphereVisual`, `clouds`. Only capabilities actually possessed get corresponding components. `ParameterOverrides` can modify explicitly supported numeric parameters; readable motion numbers support `motion.FIELD` / `motion.rotation.FIELD` ranges and overrides; strings, booleans, and references are replaced via a full typed motion component. See [Authoring Table](PlanetAuthoring.md) for exact fields, units, valid intervals, and codec versions.

Each template also defines `Name="PF_<KindDefSuffix>Base"` as an XML inheritance base, such as `PF_BarrenPlanetBase` and `PF_IceGiantBase`. Derived Defs may override `label`, `category`, and `tags`; to replace the XML `comps` list, use `Inherit="False"` and supply the full list (lists are not auto-merged by key). System-entry `compOverrides` are processed by key by the framework. Derived Defs must add their own Chinese/English `DefInjected` text.

## Environment Capabilities and Boundaries

- Barren and frozen presets use dedicated vacuum biomes. To create a barren planet with a thin atmosphere, pick an appropriate biome/environment profile and add an atmosphere component; adding air-drag parameters alone does not change native vacuum rules.
- The greenhouse preset provides a fixed hot surface, exponential atmospheric drag, and cloud layers. This template explicitly configures pressure/composition and exposure for high-pressure, hypoxic, and CO2-toxicity hazards; the cloud map itself is purely visual.
- All four new dedicated biomes set `generatesNaturally=false`, so vanilla Earth never selects them naturally. Map configs filter plants, animals, rivers, and selected artificial ruin steps, replacing soil and gravel; minerals and rock continue to follow existing map generation rules.
- `category`/`tags` are open metadata only; capabilities come from components. Tags like vacuum, cold, and thick atmosphere describe the current preset—update tags when overriding components. Volcanism, subsurface oceans, planetary rings, and tidal locking can be composed by extensions and do not activate from tags alone.
- Visuals reuse existing colors, atmosphere shells, and vanilla cloud maps; both giant planets explicitly select procedural banding without generating dedicated textures. Real in-game visuals, landings, and save/reload still require separate acceptance.

## Files

- `1.7/Defs/CelestialBodies/CelestialBodies_PlanetKinds.xml`: six creatable, inheritable templates.
- `1.7/Defs/CelestialFramework/CelestialPlanetKindProfiles.xml`: four alien surface/map/environment bundles (barren, frozen, greenhouse, temperate).
- `1.7/Defs/CelestialFramework/CelestialPlanetKindVisuals.xml`: surface, atmosphere, and cloud visuals.
- `1.7/Defs/BiomesDefs/Biome_PlanetKinds.xml`: dedicated biomes and native XML inheritance bases.
- `1.7/Languages/{ChineseSimplified,English}/DefInjected/*/PlanetKinds.xml`: matching localization.

## Parameterized Content and Live Debug Variants

All six Def identities are unchanged, and the default system still creates only Sun, Earth, and Moon. The four solid templates explicitly enable frozen `climate`/`exposure`, Parameterized terrain, and map diversity; Temperate uses its own profile while leaving the original Earth profile untouched. Temperate ocean coverage spans 0.45–0.7, with roughness and mineral abundance resolved independently per instance. Greenhouse is at 9.2 MPa, 733 K, 0.965 CO2; Temperate is at 101325 Pa, 288 K, 0.21 O2. Both giant planets carry pressure/composition and v2 banded/cloud visuals, and never gain ordinary `surface`/`biomes`/`maps` capabilities.

The create menu in the existing window provides `Default`, `ThinAir` (Barren 600 Pa nitrogen), `Synchronous` (Barren tidally locked to parent), `Ocean` (Temperate 0.8 ocean / 1500 mm rainfall), `Arid` (Temperate 0.02 ocean / 100 mm rainfall), and `Atmospheric` (Frozen 150 kPa nitrogen). Gas/ice giants and Greenhouse each have their own `Default`. Variants that change atmosphere presence explicitly compose components and select a non-vacuum native biome without modifying shared Defs. Nitrogen does not supply oxygen. The synchronous variant explicitly carries its target initialization reference, and the real provider preserves v2 north-axis, phase, and direction settings.

Under the existing request/surface navigation, the panel shows the current instance's radius, density, GM, gravity, escape velocity, motion, composition, frozen climate, terrain, map candidates, visuals, and unprotected daily risks; sample queries display coordinates, biome, display tick, and physics time. Missing capabilities are explicitly labeled unknown. The current Def radius range is shown for author reference only—editing XML cannot change displayed values of saved instances. Queries read only ready capabilities and existing layers and never auto-create layers or maps.

For all fields, fixed/range/weight syntax, `ParameterOverrides`, full list/component replacement, DLC conditions, indoor filtration model, and manual acceptance checklist, see [PlanetAuthoring.md](PlanetAuthoring.md). GPU visuals, full maps, device feel, and real save/reload remain UNCHECKED.
