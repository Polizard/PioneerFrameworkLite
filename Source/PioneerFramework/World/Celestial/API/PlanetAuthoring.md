> [English Translation](#english-translation)

# 行星参数作者契约

适用 RimWorld 1.7，框架外层存档 v4（v1/v2/v3 旧档明确拒绝，不迁移，需要新世界）。入口见 [API](README.md)、[六类模板与测试面板](PlanetKinds.md)。本页对应实际组件消费者；category/tags/bodyType 是开放元数据，能力来自显式组件。省略 atmosphere、environment、surface、biomes、maps 不会补出类地环境、地图或伤害。视觉球体可以存在于无 surface 能力的巨行星。

## 解析、范围和替换

`CelestialDoubleParameterXml` 的固定值为 `<value>123</value>`，范围为 `<min>100</min><max>200</max>`；二者互斥，端点必须有限且 min≤max。整数规格还要求 Int32 整数端点。解析复用原有种子 `(worldSeed, generationPath, compKey, parameterKey)` 与采样器，同输入稳定；每实例只解析一次。实例保存解析后的值、原始配置字节与版本。修改 XML 不重采样旧实例。原始抽样区间属于本次解析元数据，不写入存档；检查窗口的当前 Def 参考与实例解析值分别标明。

原生数字规格字段直接填写 value/min/max。其他新增数字通过所在对象的 `parameters` 列表填写；列表 key 相对于所在对象。创建请求的 `ParameterOverrides` 使用下表完整路径，`CompKey` 选择该组件，如 `motion`、`environment`、`biomes`、`maps`、`clouds`。参数覆盖不提供字符串、布尔、枚举、引用或列表修改。完整有效区间在覆盖后校验；任一端点无效、全区间关系冲突、未知/重复 key 或未消费的覆盖均拒绝。

```xml
<li Class="PioneerFramework.Celestial.CompProperties_ExternalPhysicsBinding">
  <key>motion</key><providerId>PFL.ExistingEphemeris</providerId>
  <meanDensityKilogramsPerCubicMeter><min>4000</min><max>6000</max></meanDensityKilogramsPerCubicMeter>
  <motion>
    <orbitRadiusMeters>120000000</orbitRadiusMeters><orbitPeriodSeconds>58400</orbitPeriodSeconds>
    <frameOriginReference>frameOrigin</frameOriginReference>
    <rotation><periodSeconds>60000</periodSeconds></rotation>
    <parameters><li><key>rotation.phaseRadians</key><value><min>0</min><max>6.28</max></value></li></parameters>
  </motion>
</li>
```

保留无参数的 `CelestialMotionXml.Compile()`；新增 `Compile(CelestialGenerationContext? context)` 在所属物理组件作用域解析，输出相同 `existing.circular.v2` 提供者载荷。固定 v2 字段保持原有结果；v1 不经过新解析。参数列表位于 `motion.parameters`，旋转数字用 `rotation.FIELD` key，覆盖路径用 `motion.rotation.FIELD`。

```csharp
new CelestialParameterOverride("motion", "motion.rotation.phaseRadians", Value: .7);
new CelestialParameterOverride("biomes", "terrain.oceanCoverage", Min: .45, Max: .7);
new CelestialParameterOverride("maps", "diversity.weather.Clear.weight", Value: 3);
```

XML 继承的列表用 `Inherit="False"` 完整替换，例如 `<weather Inherit="False"><li><def>Clear</def><weight>3</weight></li><li><def>Rain</def><weight>1</weight></li></weather>`。系统条目的 `compOverrides` 以及 `CelestialBodyTemplate.WithOverrides` 按稳定组件 key 作类型完整替换，未知 key 仍拒绝，不按列表内容合并。改变可选模块的存在性时显式构造组合：

```csharp
var air = new CompProperties_Atmosphere {
    key = "air", pressurePascals = new() { value = 600 },
    temperatureKelvin = new() { value = 230 }, topAltitude = new() { value = 100000 },
    composition = new() { new() { gas = "Nitrogen", moleFraction = 1 } } };
var composed = CelestialBodyTemplate.Create(template.DefinitionId, template.Label,
    template.Category, template.Tags,
    template.Components.Where(c => c.Descriptor.Key != "air").Append(air.ToDefinition()));
```

调用者仍需同步群落与环境的真空声明。只加物理大气不会修改原生真空群落；只加云图不会获得大气能力。创建、地表请求和地图请求是分别显式执行的步骤。

## 输入与派生物理量

`固定/范围` 表示原生数字规格；`参数` 表示 parameters 与 ParameterOverrides 均可用。表中 shape./air. 表示组件 key，直接规格的 ParameterKey 为裸字段名，如 `radiusMeters`、`gravitationalParameter`、`pressurePascals`。readable运动的 `motion.` 属于 ParameterKey 本身，其 CompKey 通常也叫motion。所有数字都要求有限值。

| 字段/路径 | 默认、单位和有效域 | 角色与实际消费者 | 配置版本 |
| --- | --- | --- | --- |
| shape.radiusMeters，固定/范围 | 5e6 m，>0 | 物理球半径、球面坐标、原生层头；原生显示半径独立 | shape v1 |
| motion.gravitationalParameter，固定/范围 | 省略=null，m³/s²，≥0，沿用旧契约 | 物理绑定/轨道和重力 | binding v1 |
| motion.meanDensityKilogramsPerCubicMeter，固定/范围 | 省略；kg/m³，>0；与直接 GM 互斥 | 用同次 geometry 半径计算 GM；半径/密度区间所有极值组合的 GM 必须有限且>0 | binding v1 |
| 派生 GM、重力、逃逸速度 | G=6.67430e-11；GM=G·4πr³ρ/3；g=GM/r²；v=√(2GM/r) | 物理、气压大气、可选重力属性；检查窗口展示派生量；GM 未知则显示未知 | 不单独新增配置 |
| motion.orbitRadiusMeters / orbitPeriodSeconds，参数 | 0 m / 0 s；≥0，任何正半径要求完整周期区间>0 | 现有圆轨道初始化；覆盖的 ParameterKey 为 `motion.orbitRadiusMeters` / `motion.orbitPeriodSeconds` | initialization v2 |
| motion.orbitPhaseRadians，参数 | 0 rad，有限 | 同提供者轨道相位 | initialization v2 |
| motion.orbitNormalX/Y/Z，参数 | (0,1,0)；完整笛卡尔区间不含零向量，最大平方模有限 | 轨道平面归一化轴 | initialization v2 |
| motion.bodyType / frameOriginReference | Unclassified / 空串，typed string | 开放元数据 / 显式初始化引用 key | initialization v2 |
| motion.rotation.axisX/Y/Z，参数 | (0,1,0)，同轨道轴完整区间规则 | 权威北轴 | initialization v2 |
| motion.rotation.periodSeconds，参数 | 省略；自由自转必须>0 s | 现有提供者的权威自转；物理秒沿用现有每物理 tick 一秒约定 | initialization v2 |
| motion.rotation.phaseRadians，参数 | 0 rad，有限 | 本初子午线相位 | initialization v2 |
| motion.rotation.retrograde / synchronousTargetReference | false / 空串，typed bool/string | 顺逆转或锁定目标；同步模式禁止周期字段/参数/覆盖与 retrograde。目标须在创建引用字典中存在，不能重合或与北轴共线 | initialization v2 |
| air.rho0 / scaleHeight / topAltitude，固定/范围 | 省略0 / 省略0 / 0；kg/m³ / m / m，≥0 | 旧指数阻力 profile；未知组分，保留原模式契约 | air v1 |
| air.pressurePascals / temperatureKelvin / topAltitude，固定/范围 | 无默认 pressure/T；Pa≥0，K>0，top m>0 | 显式 pressure 模式；要求 geometry+physics.binding，正有限重力；完整有效区间角点计算的密度/尺度高度必须有限且H>0 | air v2 |
| air.composition/li.gas / moleFraction | typed 已注册字符串 / 固定[0,1]，gas唯一；总和误差≤1e-12 | 冻结摩尔质量，ρ=PM/RT、H=RT/Mg，指数气压/O2/CO2；不自动归一化。pressure 模式禁止 rho0/scaleHeight | air v2 |

内建气体：Nitrogen、Oxygen、CarbonDioxide、Argon、Hydrogen、Helium、Methane、WaterVapor。扩展在新实例解析前调用 `CelestialAtmosphereGasRegistry.Global.Register(stableId, molarMassKilogramsPerMole)`；重复/非法 ID、非正或非有限质量拒绝。旧实例从冻结质量恢复，不依赖当前注册表。高度<0取海平面，高度≥top为零压力/密度；没有大气、仅有 v1 密度大气时组分保持未知。

## 环境、暴露与室内保护

`CelestialEnvironmentProfileDef` 的 `dayLengthTicks=60000`、`primaryLightReference="primaryLight"`、`vacuumBiomes=[]` 保留原字段；dayLength 必须能表示为正有限 float。添加 climate 或 exposure 显式启用 environment 配置 v2，省略两者保留 v1 字节和原生日历。下列数字通过 `climate.FIELD` / `exposure.FIELD` 参数路径覆盖；曲线、模式和布尔保持 typed。

**自转周期只有一个优先级**（2026-11-03 P2 数据源单一化，2026-11-07 B-2 补齐环境采样）：**物理 motion 的 `rotation.periodSeconds`（权威）→ environment 的 `dayLengthTicks`（无物理绑定的兼容 fallback）→ 0**。物理实例表、视觉描述缓存、视图投影**以及环境采样**（`CompExistingEnvironment.DayLength` 经可选能力 `ICelestialDayLengthSource` 读取物理绑定解析出的权威日长）走同一优先级；物理绑定解析失败或外部 provider 时退回 `environment.dayLengthTicks`。模板同时声明两者时**建议相等**（内容一致性测试只锁模板 XML）；运行期以 motion 为准，`environment.dayLengthTicks` 只在没有物理绑定时生效。程序化生成会按规则改写 spin，因此生成实例不要求与模板环境值相等；修改自转周期应改 motion，不要把它当第二真源。

| climate 字段 | 默认；支持域/单位 | 消费者 |
| --- | --- | --- |
| mode | Authored；Authored / CommittedIllumination | 温度模式选择。存在物理绑定的显式 climate 在两模式下均以同一已提交快照取得光照；Authored 的日相位在有物理绑定时由物理太阳的实际小时角驱动（0 = 本地正午），无物理绑定时退回显示 tick 的日历相位（2026-11-07 P1-1）。加载期会对被当前 mode 忽略的字段给出诊断（`AuthoredIgnoresIlluminationTemperature` / `CommittedIlluminationIgnoresDiurnalAmplitude`），仅为日志、不拒绝加载 |
| meanTemperatureCelsius | 15；[-273.15,10000] °C | 原生当前地表/季节温度 |
| latitudeCurve/li.latitudeDegrees / offsetCelsius | (0,0),(90,-40)；严格递增[0,90]绝对纬度，偏移[-10000,10000] °C；至少2点 | 纬度插值与端点夹取 |
| lapseCelsiusPerMeter | .0065；[-1,1] °C/m | 海拔偏移 |
| diurnalAmplitudeCelsius / seasonalAmplitudeCelsius | 0 / 0；[0,10000] °C | 日/季节周期，有限解析热响应 |
| yearLengthTicks | 3600000；[1e-6,1e20] | Authored用显示tick，CommittedIllumination用已提交物理秒的既有周期口径 |
| thermalResponseSeconds | 0；[0,1e12] s | 有界解析相位响应；零响应直接取谐波，大频率用稳定倒数表达式 |
| illuminationTemperatureCelsius | 50；[0,10000] °C | 已提交方向光加热 |
| lightMultiplier | 1；[0,1e12] | 光强/加热；原生光照输出夹到[0,1] |
| windSpeed | 1；[0,1e6]原生强度 | 活跃大气才有风；进入原生WindManager基准，天气/条件/风源修正仍保留 |
| rainfallMillimeters / humidity | 1000 / .5；[0,1e6/1.5] mm / [0,1] | 地表降雨/湿度由 `CelestialPlanetTerrain.SurfaceMoisture` 唯一派生（见下文）；地形湿度乘(.5+moisture)，原生雨量写入保持有限 |

查询 `SampleSurface(new CelestialSurfaceEnvironmentQuery(displayTicks, longitudeDegrees, latitudeDegrees, altitudeMeters, biomeId))` 的全部数值必须有限，纬度[-90,90]；暴露单独开启、没有气候/大气的实例也检查这些条件。原生桥按实际层头的 instanceId 查询，查询不会创建地表或地图。结果的 nullable 压强/O2/温度/重力表示未知；不得填入类地默认值。坐标、群落、显示时间和已提交物理时刻应与样本一起记录。

**`SunGlow` 两套语义**（2026-11-07 记录，不承诺跨版本一致）：v1 兼容路径沿用原版 `PF_SunMath` 的饱和曲线 `clamp01(InverseLerp(0, 0.7, dot))`；v2 物理路径输出 `max(0, SunUp) · intensity · lightMultiplier` 的线性值。同一太阳高度下两者不同（例如 30°：约 0.714 vs 0.5），因此 v2 天体的白天亮度/太阳能输出通常低于 v1 天体。

生成 tile 与运行时 `SampleSurface` 共用唯一降雨/湿度公式 `CelestialPlanetTerrain.SurfaceMoisture(terrain, fallbackRainfallMillimeters, fallbackSwampiness, moisture)`：`rain = (terrain.Climate?.RainfallMillimeters ?? fallbackRainfallMillimeters) * (.5+moisture)`，`humidity = Clamp((terrain.Climate?.Humidity ?? fallbackSwampiness) * (.5+moisture), 0, 1)`。fallback 分别取 biomes profile 的 `rainfall` / `swampiness`；terrain 无显式 climate 时仍应用同一湿度场。三个参数必须有限且处于各自域内。

| exposure 字段 | 默认；支持域 | 消费者 |
| --- | --- | --- |
| minimumOxygenPascals | 16000；(0,1e12] Pa | 缺氧阈值 |
| minimumPressurePascals / maximumPressurePascals | 20000 / 300000；[0,1e12] / (0,1e12] Pa；整个低阈值区间严格低于高阈值区间 | 低/高压独立剂量 |
| hypoxiaPerDay / pressurePerDay | 2 / 2；[0,1e12]严重度/60000游戏tick | 原生缺氧/压力健康效果 |
| toxicityPerDay / radiationPerDay | 0 / 0；[0,1e12]严重度/60000游戏tick | ToxicBuildup / 辐射效果；CO2 增量 = `max(0, CO2分压 / carbonDioxideThresholdPascals - 1) * toxicityPerDay`（与毒性速率相加，不饱和；温室 9.2MPa×0.965 时约 8878 倍有毒气体毒性，属极端环境设计） |
| carbonDioxideThresholdPascals | 1000；(0,1e12] Pa | CO2毒性比例阈值 |
| gravityStats | false；bool，开启要求物理绑定 | MoveSpeed/CarryingCapacity，各有界且只应用一次 |

生物/机械体分支、供氧、低压、高压、毒性与辐射抗性独立。原生 StatWorker 聚合装备/基因；VacuumResistance 不提供高压/毒性/辐射抗性。真实 Odyssey 真空的缺氧/低压伤害与免疫归原生系统，补充模型不重复施加。无 Odyssey 时走补充模型。房间温度、热设备与室内真空仍由原生维护。宿主读取入口（温度/季节温度/光照/风/安全目的地/重力属性/室内判定）在采样失败时按 fail-open 返回「无样本」让原版逻辑继续，首个失败原因以 `Log.ErrorOnce` 记录，不会每帧刷日志（2026-11-07 P1-2）。

现有 `PF_AtmosphereRegulator` 使用原生电力/开关/故障，供氧/调压渐近到21200/101325 Pa；屋顶本身不提供安全空气。原生房间成员在分裂合并时按格子体积重映射；开放房间2秒交换、失能封闭房间120秒交换。滤毒采用有界游戏近似：每秒移除 `ToxinConditioningPerSecond` 个 toxicityPerDay 单位，负值截到精确0，速率按设备与房间大小折算。足额工作的密封过滤可到达严格安全；不足能力、断电或破口重新危险。没有数值 epsilon、安全阈值放宽或额外室内状态。辐射不由设备过滤。原生安全目的地与警报复用同一 `IsDangerous`；间隔先认领再伤害，重试不重复剂量。

**房间状态的持久化边界**（2026-11-07 C-1）：只有**封闭组**进入房间状态与存档；贴地图边缘、露天或开门的开放组不持久化、不参与化学推进——它们的空气本来就按室外样本处理，新封闭的房间下次结算时从室外继承，语义等价且避免整图数万格进入存档。宿主查询（警报/安全目的地）每次现算连通组，只有一次 60-tick 结算内的 pawn 循环复用同 tick 缓存，因此同一 tick 内拆顶/开门/合并不会读到失效的封闭分组。结算异常不再冲进宿主 tick：整方法兜底后按 `Log.ErrorOnce` 停用该图的环境结算（不锁存档，`RoomEnvironmentUpdateFailed` 只在伤害循环内仍走既有 Block 契约）。存档里的 `LastGameTick` 超前于当前 tick（调试回拨/改 tick）时夹到当前值并只记录一次 `Log.WarningOnce`，不再永久暂停太空或拒绝保存。

## 地形、地图、候选与外观

`CelestialBiomeProfileDef.mode=Parameterized` 需要显式 terrain 与一个无条件 fallback；组件设置 `useEnvironmentClimate=true`，绑定同次冻结的 environment climate。唯一纬度带做法是 Parameterized 的 `minimum/maximumAbsoluteLatitude` 规则配合每条规则的显式 `hilliness`（见下表）；LatitudeBands 生成模式已移除。Parameterized 的原生步骤只有 `worldGenSteps` 一个通道：其中禁止 `Terrain`（原生地形会重选 biome、覆盖参数化结果），Rivers/Lakes 步骤必须与 `terrain.allowRivers/allowLakes` 成对出现（错误码 `ParameterizedNativeTerrainForbidden` / `RiverStepMismatch` / `LakeStepMismatch`）。`terrain` 启用 biomes v2，`diversity` 的旧配置使用 maps v2，显式 `localRecipe` 使用 maps v3；surface 配置仍v1，环境/空气/视觉组件状态schema均保持原版本1。

**真空声明必须与 Parameterized 生成集合一致**（2026-11-03 P4 跨组件校验）：Parameterized terrain 能生成的 biome 集合（`terrain.biomeRules/li/biome` 加非空 `terrain.oceanBiome`）必须与同一天体 `environment.vacuumBiomes` 的声明一致——`BiomeDef.inVacuum=true` 的生成群落必须被声明，`inVacuum=false` 的生成群落不得被声明，否则 `CelestialBodyDef.ToTemplate()` 在逐组件 `ConfigErrors()` 全部通过后拒绝并给出错误码 `VacuumContractMismatch`（CompKey 指向应修正的 biomes/environment 组件，Detail 为 `defName inVacuum=...`）。声明集合允许包含未生成的群落（跨天体复用同一 environment profile），只校验“生成 ⇒ 声明”方向；`terrain` 省略的 VanillaSurface 不参与该跨校验。该检查需要原生 `BiomeDef`，因此位于 XML Def 层（`CelestialBodyContentValidation`），而非纯 API 的配置校验器。

| 字段组 | 默认、域、覆盖路径 | 实际消费者 |
| --- | --- | --- |
| terrain.continentScale | 2，[.01,64] | 球面连续方向场 |
| terrain.elevationAmplitudeMeters / elevationOffsetMeters | 3000 / 0，[0,100000] / [-100000,100000] m | 原生tile物理高度与地形 |
| terrain.roughness / mountainWeight | .35 / .5，[0,1] | 起伏/原生hilliness |
| terrain.fieldKind | 省略 = Waves；可选 `Waves` / `Rock` | 场种类。Waves = 既有 6 通道正弦场（旧语义，逐字节不变）；Rock = 岩质场地貌（陨坑/山脊/干河谷/**水系**），只由上面几个既有旋钮驱动，**不新增参数**。Rock 内部每天体预计算一张 4096 点流域图（缓存、确定性），采样按最近网格点刻河道/湖盆；改 Rock 数值语义必须让 `AlgorithmVersion` +1。Rock 的实例把 kind 冻结进配置；旧 payload 缺该字段 ⇒ 读回 Waves |
| terrain.seaLevelMeters 或 oceanCoverage | 均省略；[-200000,200000] m 或[0,1]；二者互斥 | 海平面或稳定高度排名选海洋；覆盖率按tile数取整 |
| terrain.allowRivers / allowLakes / oceanBiome | false / false / Ocean，typed | 开启水步骤要求原生Ocean；`allowRivers`/`allowLakes` 必须与 `worldGenSteps` 中的 Rivers/Lakes 步骤一致；河流另要求整个温度/海拔区间处于[-100,100]°C，不能仅检查抽样值 |
| terrain.biomeRules/li.minimumMoisture / maximumMoisture | 可选，0..1；省略/ null = 不约束（不进冻结 JSON） | 按地形湿度选 biome（Rock 场用它识别干河床/湖盆，避免把整片低地染成河床） |
| terrain.biomeRules/li.key / biome / priority / fallback / weight / hilliness | 必需稳定key/原生BiomeDef，0/false/1；权重(0,1e6]；hilliness=Undefined(缺省,null)或Flat..Impassable(1..5) | 同优先级可用群落加权；一个fallback；显式 hilliness 覆盖海拔/起伏推导（海洋仍为Flat）；weight与以下条件均用`terrain.biomeRules.KEY.FIELD` |
| minimum/maximumTemperatureCelsius | -273.15 /10000，[-273.15,10000] °C | 包含边界的筛选 |
| minimum/maximumRainfallMillimeters | 0 /1e6，[0,1e6] mm | 同上 |
| minimum/maximumElevationMeters | -200000 /200000，[-200000,200000] m | 同上 |
| minimum/maximumAbsoluteLatitude | 0 /90，[0,90]度 | 同上 |
| minimum/maximumRoughness | 0 /1，[0,1] | 同上；完整min/max区间保持有序；fallback条件须完整无条件 |
| terrain.landmarks/li.mutator / weight | typed现有TileMutatorDef+worker /1，(0,1e6]；`terrain.landmarks.DEFNAME.weight` | 原生Mutators/Landmarks步骤；DLC专用引用需MayRequire |
| diversity.mineralAbundance / soilFertility / plantDensity / animalDensity | 1，[0,10]；`diversity.FIELD` | 原生矿物数量/有效土壤肥力/野生植物与动物生成 |
| diversity.geologyVariation / allowCaves | 0，[0,1] / true bool | 共同地质场因子`1+variation*(2*Geology-1)`；洞穴许可本身不产生洞穴 |
| diversity.rocks / minerals / plants | 空列表；typed ThingDef+weight | 非资源天然岩 / 可开采建筑 / Plant；原生岩体、矿物、植物候选 |
| diversity.soils / animals | 空列表；typed TerrainDef / PawnKindDef+weight | 非水非岩有限肥力土壤 / 原生Animal种族候选 |
| diversity.weather / conditions / incidents | 空列表；typed WeatherDef / GameConditionDef / IncidentDef+weight | 原生天气与事件候选；条件事件、海岸事件的原生适用性仍检查；无适用项保留原生回退规则 |

本地地图配方和初始输入投影见 [本地地图生成 API](../../../MapGeneration/API/README.md)。各候选列表的 ID 唯一、默认weight=1，权重(0,1e6]，覆盖`diversity.GROUP.DEFNAME.weight`；空列表保留原生候选。共同字段来自同一冻结实例与tile上下文，不按共享Def或tile号共用状态。不新增资源、植物、动物或事件Def。

外观 profile 的 `visualVersion=2` 与 `appearance` 必须成对。v1和原11参数公开构造函数保留。每个视觉组件独立以 `appearance.FIELD` 覆盖数字，列表位于profile的appearance.parameters；style是typed枚举。

| 字段 | 默认/支持域 | 消费者 |
| --- | --- | --- |
| appearance.style | Descriptive；GasBands仅Surface slot | 既有PFView球体材质；不授予surface能力 |
| red/green/blue / alpha | profile.color对应通道，通常1；[0,1] | RGB调色；alpha仅Clouds/Atmosphere，Surface须不透明1 |
| shellHeightMeters | 0，[0,1e9] m | Clouds/Atmosphere 的**视觉壳高度**（Atmosphere 壳厚度 = 高度 × 2，壳半径 = R + 高度）；与物理大气顶 `air.topAltitude` 独立，见下段 |
| fadeRangeMeters | 5000，[1e-6,1e9] m | 仅Clouds高度淡出 |
| driftPeriodTicks / distortionPeriodTicks | 600000 /6000，[1,1e15] | 仅Clouds漂移/噪声时间 |
| cloudCoverage | 1，[0,1] | 仅Clouds程序云图贡献乘数，非保证地理面积比例 |
| bandFrequency / bandContrast | 12 /.25，[1,128]纬度周期 /[0,1] | 仅GasBands；原生shader参数 |

以上 appearance 数字无前缀的XML标量 fallback 位于appearance或profile原字段；非活跃参数列表/覆盖拒绝，即使与默认相同。Surface不支持v2 texture/biome，Atmosphere不支持texture/biome，Clouds可用原World/CloudMap；v2 backgroundBiome拒绝。Stellar保留v1。已生成地表patch优先，远景无patch时用描述/条带球体。缓存按世界会话/实例/描述修订/层/配置与patch修订失效；不连带其他实例，不隐式建层。

**物理大气顶与视觉壳厚度是两个字段，语义边界不可互换**（2026-11-03 P2）：

- **物理大气顶** = `air.topAltitude`（宿主投影字段 `CelestialBodyInfo.atmosphereThickness`）：阻力/包线/准入、**天空 α、低空高度阈值、大气顶判定**都读它。改它 = 改物理大气线。
- **视觉壳厚度** = `atmosphereVisual.shellHeightMeters × 2`（宿主投影字段 `CelestialBodyInfo.atmosphereVisualThickness`）：**画壳、壳半径（R + 壳高度）、壳网格、壳偏移**读它。改它 = 只改外观壳大小。
- 两者可以不等（例如浓厚大气行星的视觉壳比物理大气顶更大或更小）；作者不能假设它们同步，也不能用壳大小去暗示物理大气高度。没有 atmosphere 视觉组件时视觉壳厚度为 0（不画壳），与物理大气是否存在无关。

## 兼容与人工验收

默认太阳/地球的定义与共享profile输入保持原样；默认月球自 2026-11-07 起显式启用 `climate`/`exposure`（环境配置 v2）并把 Parameterized 地形绑定到同一次冻结的 climate（`useEnvironmentClimate=true`），因此月面具有约 -170..+120°C 的极端昼夜温差与真空缺氧/低压暴露。六个可选模板显式升级；历史实例从原字节恢复，地图配置只接受当前 maps 配置版本 4（旧 v4 档中的 v1/v2/v3 maps 载荷显式拒绝，不迁移）。外层存档为 v4，v1/v2/v3 旧档明确拒绝。旧v1 motion/air/visual/environment/biomes解码和旧公开签名保留；不修改冻结fixtures。所有DLC专有Def用MayRequire/原生条件patch；没有Odyssey不阻止加载。仅原生支持的温度、天气、候选、群落和地图生成行为承接结果。

以下各项当前均 **UNCHECKED（需要真实游戏观察）**：

- [ ] 荒芜无气与ThinAir：真空分支、缺氧、风、可登陆地图。
- [ ] 温带Ocean/Arid：海陆比例、生态/矿物/天气差异，同Def双实例及同号tile隔离。
- [ ] 温室：高温/高压/CO2危险，防护装备/机械体和原生伤害各通道。
- [ ] 冰封无气/Atmospheric：冰原与露岩、非真空氮气仍缺氧。
- [ ] Synchronous：朝向目标、倾轴/逆转、光照与太阳能、暂停/快进。
- [ ] 两巨行星：实际条带/云/大气壳；地表/地图按钮不可用。
- [ ] 原生调节器密封滤毒房间安全、失能/开门/破顶危险，警报与避险目的地；Odyssey真空无重复伤害。
- [ ] 面板文字/滚动/关闭重开、pending继续、GUI状态；检查不生成层/地图。
- [ ] 保存重载与XML修改后旧实例不变；移除/缓存重开不影响其他实例。
- [ ] GPU外观/资源释放、完整地图生成、实际设备感受及有/无Odyssey整程。扩展性能矩阵与新benchmark本轮未做。

---

## English Translation

# Planet Parameter Authoring Contract

Applies to RimWorld 1.7 and framework outer save format v4 (old v1/v2/v3 saves are explicitly rejected without migration and require a new world). Entry points: [API](README.md), [Six Templates and Test Panel](PlanetKinds.md). This page maps to the actual component consumers; `category`/`tags`/`bodyType` are open metadata, and capabilities come from explicit components. Omitting `atmosphere`, `environment`, `surface`, `biomes`, or `maps` does not synthesize Earth-like environments, maps, or hazards. Visual spheres can exist on giant planets that lack `surface` capability.

## Resolution, Ranges, and Overrides

`CelestialDoubleParameterXml` takes a fixed value `<value>123</value>` or a range `<min>100</min><max>200</max>`; the two are mutually exclusive, endpoints must be finite, and `min <= max`. Integer specs additionally require `Int32` integer endpoints. Resolution reuses the original seed `(worldSeed, generationPath, compKey, parameterKey)` and sampler, remaining stable for identical inputs; each instance resolves only once. The instance persists the resolved value, raw config bytes, and version. Editing XML does not resample old instances. Raw sampling intervals are resolution metadata only and are not written to saves; the inspector window distinguishes current Def references from resolved instance values.

Native numeric spec fields take `value`/`min`/`max` directly. Other newly added numbers are provided through the owning object's `parameters` list, where list keys are relative to that object. Creation-request `ParameterOverrides` use the full paths in the table below, with `CompKey` selecting the component (e.g., `motion`, `environment`, `biomes`, `maps`, `clouds`). Parameter overrides do not modify strings, booleans, enums, references, or lists. Complete effective ranges are validated after overrides; any invalid endpoint, full-range relational conflict, unknown/duplicate key, or unconsumed override is rejected.

```xml
<li Class="PioneerFramework.Celestial.CompProperties_ExternalPhysicsBinding">
  <key>motion</key><providerId>PFL.ExistingEphemeris</providerId>
  <meanDensityKilogramsPerCubicMeter><min>4000</min><max>6000</max></meanDensityKilogramsPerCubicMeter>
  <motion>
    <orbitRadiusMeters>120000000</orbitRadiusMeters><orbitPeriodSeconds>58400</orbitPeriodSeconds>
    <frameOriginReference>frameOrigin</frameOriginReference>
    <rotation><periodSeconds>60000</periodSeconds></rotation>
    <parameters><li><key>rotation.phaseRadians</key><value><min>0</min><max>6.28</max></value></li></parameters>
  </motion>
</li>
```

Parameterless `CelestialMotionXml.Compile()` is preserved; the new `Compile(CelestialGenerationContext? context)` resolves within the owning physics component scope and emits the same `existing.circular.v2` provider payload. Fixed v2 fields preserve their existing results; v1 does not go through the new resolver. The parameter list lives at `motion.parameters`, rotation numbers use `rotation.FIELD` keys, and override paths use `motion.rotation.FIELD`.

```csharp
new CelestialParameterOverride("motion", "motion.rotation.phaseRadians", Value: .7);
new CelestialParameterOverride("biomes", "terrain.oceanCoverage", Min: .45, Max: .7);
new CelestialParameterOverride("maps", "diversity.weather.Clear.weight", Value: 3);
```

Replace inherited XML lists completely using `Inherit="False"`, for example `<weather Inherit="False"><li><def>Clear</def><weight>3</weight></li><li><def>Rain</def><weight>1</weight></li></weather>`. System-entry `compOverrides` and `CelestialBodyTemplate.WithOverrides` perform full typed replacement by stable component key; unknown keys are still rejected and lists are not merged by content. To change whether an optional module exists, construct the composition explicitly:

```csharp
var air = new CompProperties_Atmosphere {
    key = "air", pressurePascals = new() { value = 600 },
    temperatureKelvin = new() { value = 230 }, topAltitude = new() { value = 100000 },
    composition = new() { new() { gas = "Nitrogen", moleFraction = 1 } } };
var composed = CelestialBodyTemplate.Create(template.DefinitionId, template.Label,
    template.Category, template.Tags,
    template.Components.Where(c => c.Descriptor.Key != "air").Append(air.ToDefinition()));
```

Callers must still keep biome and environment vacuum declarations in sync. Adding a physical atmosphere alone does not change a native vacuum biome; adding clouds alone does not grant atmosphere capability. Creation, surface requests, and map requests remain separate explicit steps.

## Inputs and Derived Physical Quantities

`Fixed/Range` denotes a native numeric spec; `Parameter` denotes support for both `parameters` and `ParameterOverrides`. In the table, `shape.`/`air.` indicate component keys; for direct specs, `ParameterKey` is the bare field name (such as `radiusMeters`, `gravitationalParameter`, `pressurePascals`). In readable motion, `motion.` is part of `ParameterKey` itself, and its `CompKey` is usually also `motion`. All numbers must be finite.

| Field/Path | Default, Unit, and Valid Domain | Role and Actual Consumer | Config Version |
| --- | --- | --- | --- |
| `shape.radiusMeters`, Fixed/Range | 5e6 m, `>0` | Physical sphere radius, spherical coordinates, native layer header; native display radius is independent | shape v1 |
| `motion.gravitationalParameter`, Fixed/Range | omitted = null, m³/s², `≥0`, preserves legacy contract | Physics binding / orbit and gravity | binding v1 |
| `motion.meanDensityKilogramsPerCubicMeter`, Fixed/Range | omitted; kg/m³, `>0`; mutually exclusive with direct GM | Computes GM from the same geometry radius; GM across all extreme combinations of radius/density ranges must be finite and `>0` | binding v1 |
| Derived GM, gravity, escape velocity | `G=6.67430e-11`; `GM=G·4πr³ρ/3`; `g=GM/r²`; `v=√(2GM/r)` | Physics, pressure atmosphere, optional gravity stats; inspector displays derived values; unknown GM displays as unknown | no separate config version |
| `motion.orbitRadiusMeters` / `orbitPeriodSeconds`, Parameter | 0 m / 0 s; `≥0`, any positive radius requires entire period range `>0` | Existing circular orbit initialization; override `ParameterKey` is `motion.orbitRadiusMeters` / `motion.orbitPeriodSeconds` | initialization v2 |
| `motion.orbitPhaseRadians`, Parameter | 0 rad, finite | Same provider's orbital phase | initialization v2 |
| `motion.orbitNormalX/Y/Z`, Parameter | `(0,1,0)`; entire Cartesian box must exclude zero vector and have finite max squared norm | Normalized orbital plane axis | initialization v2 |
| `motion.bodyType` / `frameOriginReference` | `Unclassified` / empty string, typed string | Open metadata / explicit initialization reference key | initialization v2 |
| `motion.rotation.axisX/Y/Z`, Parameter | `(0,1,0)`, same full-box rules as orbit axis | Authoritative north axis | initialization v2 |
| `motion.rotation.periodSeconds`, Parameter | omitted; free rotation must be `>0` s | Authoritative rotation for existing provider; physics seconds keep the existing 1-second-per-physics-tick convention | initialization v2 |
| `motion.rotation.phaseRadians`, Parameter | 0 rad, finite | Prime meridian phase | initialization v2 |
| `motion.rotation.retrograde` / `synchronousTargetReference` | `false` / empty string, typed bool/string | Prograde/retrograde or tidal lock target; synchronous mode forbids period field/param/override and `retrograde`. Target must exist in creation reference dictionary, cannot coincide with the body, and cannot be collinear with the north axis | initialization v2 |
| `air.rho0` / `scaleHeight` / `topAltitude`, Fixed/Range | omitted 0 / omitted 0 / 0; kg/m³ / m / m, `≥0` | Legacy exponential drag profile; unknown composition, preserves original mode contract | air v1 |
| `air.pressurePascals` / `temperatureKelvin` / `topAltitude`, Fixed/Range | no default pressure/T; Pa `≥0`, K `>0`, top m `>0` | Explicit pressure mode; requires `geometry` + `physics.binding` and positive finite gravity; density/scale height across all full effective interval corners must be finite with `H>0` | air v2 |
| `air.composition/li.gas` / `moleFraction` | typed registered string / fixed `[0,1]`, unique gas; sum error `≤1e-12` | Freezes molar mass, `ρ=PM/RT`, `H=RT/Mg`, exponential pressure/O2/CO2; no auto-normalization. Pressure mode forbids `rho0`/`scaleHeight` | air v2 |

Built-in gases: `Nitrogen`, `Oxygen`, `CarbonDioxide`, `Argon`, `Hydrogen`, `Helium`, `Methane`, `WaterVapor`. Extensions call `CelestialAtmosphereGasRegistry.Global.Register(stableId, molarMassKilogramsPerMole)` before resolving new instances; duplicate/invalid IDs and non-positive or non-finite masses are rejected. Old instances restore from frozen molar masses without depending on the current registry. Altitudes `<0` clamp to sea level, and altitudes `≥top` yield zero pressure/density; without an atmosphere or with only a v1 density atmosphere, composition remains unknown.

## Environment, Exposure, and Indoor Protection

`CelestialEnvironmentProfileDef` retains its original fields `dayLengthTicks=60000`, `primaryLightReference="primaryLight"`, and `vacuumBiomes=[]`; `dayLength` must be representable as a positive finite float. Adding `climate` or `exposure` explicitly enables environment config v2; omitting both preserves v1 bytes and the vanilla calendar. The numbers below are overridden via `climate.FIELD` / `exposure.FIELD` parameter paths; curves, modes, and booleans remain typed.

**Rotation period has a single priority chain** (2026-11-03 P2 data-source unification; 2026-11-07 B-2 completed environment sampling): **physics motion's `rotation.periodSeconds` (authoritative) → environment's `dayLengthTicks` (compatibility fallback with no physics binding) → 0**. The physics instance table, visual descriptor cache, view projection, **and environment sampling** (`CompExistingEnvironment.DayLength` reading the authoritative day length resolved by the physics binding via optional capability `ICelestialDayLengthSource`) share this single priority; if physics binding resolution fails or an external provider is used, it falls back to `environment.dayLengthTicks`. When a template declares both, keeping them **equal is recommended** (content-consistency tests only lock template XML); at runtime `motion` wins, and `environment.dayLengthTicks` applies only when no physics binding exists. Procedural generation may rewrite spin by rule, so generated instances do not need to match the template's environment value; edit `motion` to change rotation period rather than treating `environment` as a second source of truth.

| `climate` Field | Default; Supported Domain / Unit | Consumer |
| --- | --- | --- |
| `mode` | `Authored`; `Authored` / `CommittedIllumination` | Temperature mode selector. With a physics binding, explicit climate obtains illumination from the same committed snapshot in both modes; in `Authored`, diurnal phase is driven by the actual hour angle of the physical sun when a physics binding is present (`0` = local solar noon), and falls back to the display-tick calendar phase when no physics binding exists (2026-11-07 P1-1). Load-time diagnostics flag fields ignored by the current mode (`AuthoredIgnoresIlluminationTemperature` / `CommittedIlluminationIgnoresDiurnalAmplitude`) as logs only, without rejecting load |
| `meanTemperatureCelsius` | 15; `[-273.15,10000]` °C | Native current surface/seasonal temperature |
| `latitudeCurve/li.latitudeDegrees` / `offsetCelsius` | `(0,0),(90,-40)`; strictly increasing `[0,90]` abs latitude, offset `[-10000,10000]` °C; at least 2 points | Latitude interpolation with endpoint clamping |
| `lapseCelsiusPerMeter` | .0065; `[-1,1]` °C/m | Altitude offset |
| `diurnalAmplitudeCelsius` / `seasonalAmplitudeCelsius` | 0 / 0; `[0,10000]` °C | Diurnal/seasonal cycles with bounded analytic thermal response |
| `yearLengthTicks` | 3600000; `[1e-6,1e20]` | `Authored` uses display ticks; `CommittedIllumination` uses committed physics seconds per the existing cycle convention |
| `thermalResponseSeconds` | 0; `[0,1e12]` s | Bounded analytic phase response; zero response uses harmonics directly, high frequencies use a stable reciprocal expression |
| `illuminationTemperatureCelsius` | 50; `[0,10000]` °C | Committed directional-light heating |
| `lightMultiplier` | 1; `[0,1e12]` | Light intensity/heating; native light output clamps to `[0,1]` |
| `windSpeed` | 1; `[0,1e6]` native intensity | Wind exists only with an active atmosphere; feeds native `WindManager` baseline while preserving weather/condition/wind-source modifiers |
| `rainfallMillimeters` / `humidity` | 1000 / .5; `[0,1e6/1.5]` mm / `[0,1]` | Surface rainfall/humidity are uniquely derived by `CelestialPlanetTerrain.SurfaceMoisture` (see below); terrain moisture multiplies by `(.5+moisture)`, and native rainfall writes remain finite |

All numeric inputs to `SampleSurface(new CelestialSurfaceEnvironmentQuery(displayTicks, longitudeDegrees, latitudeDegrees, altitudeMeters, biomeId))` must be finite, with latitude in `[-90,90]`; instances with exposure enabled alone (without climate/atmosphere) check these same constraints. The native bridge queries by the actual layer header's `instanceId`, and querying never creates surfaces or maps. Nullable pressure/O2/temperature/gravity in the result denote unknown and must not be filled with Earth-like defaults. Coordinates, biome, display time, and committed physics time should be recorded alongside the sample.

**Two `SunGlow` semantics** (recorded 2026-11-07; cross-version equivalence not guaranteed): the v1 compatibility path retains the original `PF_SunMath` saturated curve `clamp01(InverseLerp(0, 0.7, dot))`; the v2 physics path outputs the linear value `max(0, SunUp) · intensity · lightMultiplier`. At the same solar elevation the two differ (e.g., 30°: ~0.714 vs 0.5), so v2 celestial bodies generally have lower daytime brightness and solar power output than v1 bodies.

Generated tiles and runtime `SampleSurface` share the single rainfall/humidity formula `CelestialPlanetTerrain.SurfaceMoisture(terrain, fallbackRainfallMillimeters, fallbackSwampiness, moisture)`: `rain = (terrain.Climate?.RainfallMillimeters ?? fallbackRainfallMillimeters) * (.5+moisture)`, `humidity = Clamp((terrain.Climate?.Humidity ?? fallbackSwampiness) * (.5+moisture), 0, 1)`. Fallbacks come from the biomes profile's `rainfall` / `swampiness`; the same moisture field still applies when `terrain` omits an explicit `climate`. All three arguments must be finite and within their respective domains.

| `exposure` Field | Default; Supported Domain | Consumer |
| --- | --- | --- |
| `minimumOxygenPascals` | 16000; `(0,1e12]` Pa | Hypoxia threshold |
| `minimumPressurePascals` / `maximumPressurePascals` | 20000 / 300000; `[0,1e12]` / `(0,1e12]` Pa; entire low-threshold range strictly below high-threshold range | Independent low/high pressure doses |
| `hypoxiaPerDay` / `pressurePerDay` | 2 / 2; `[0,1e12]` severity / 60000 game ticks | Native hypoxia/pressure hediffs |
| `toxicityPerDay` / `radiationPerDay` | 0 / 0; `[0,1e12]` severity / 60000 game ticks | `ToxicBuildup` / radiation hediffs; CO2 increment = `max(0, CO2 partial pressure / carbonDioxideThresholdPascals - 1) * toxicityPerDay` (additive with toxicity rate, uncapped; at Greenhouse 9.2 MPa × 0.965 this is ~8878× toxic gas toxicity, by design for extreme environments) |
| `carbonDioxideThresholdPascals` | 1000; `(0,1e12]` Pa | CO2 toxicity ratio threshold |
| `gravityStats` | `false`; bool, requires physics binding when enabled | `MoveSpeed`/`CarryingCapacity`, each bounded and applied once |

Biological/mechanoid branches, oxygen supply, low pressure, high pressure, toxicity, and radiation resistances are independent. Native `StatWorker` aggregates apparel/genes; `VacuumResistance` does not grant high-pressure, toxicity, or radiation resistance. True Odyssey vacuum hypoxia/low-pressure damage and immunity belong to the native system, and the supplemental model does not double-apply them. Without Odyssey, the supplemental model handles them. Room temperature, thermal devices, and indoor vacuum remain managed by native systems. Host read entry points (temperature, seasonal temperature, light, wind, safe destination, gravity stats, indoor checks) fail open on sampling errors by returning "no sample" so vanilla logic continues, logging the first failure reason via `Log.ErrorOnce` without spamming every frame (2026-11-07 P1-2).

The existing `PF_AtmosphereRegulator` uses native power/flick/breakdown and asymptotically drives oxygen/pressure toward 21200/101325 Pa; a roof alone does not provide safe air. Native room membership remaps by cell volume during splits/merges; open rooms exchange in 2 seconds, unpowered sealed rooms in 120 seconds. Filtration uses a bounded game approximation: removing `ToxinConditioningPerSecond` units of `toxicityPerDay` per second, clamped at exact 0, with rate scaled by device count and room size. Sufficiently powered sealed filtration can reach strictly safe levels; insufficient capacity, power loss, or breaches become dangerous again. There is no numerical epsilon, relaxed safety threshold, or extra indoor state. Radiation is not filtered by regulators. Native safe-destination and alert checks reuse the same `IsDangerous`; intervals claim before applying damage so retries do not duplicate doses.

**Persistence boundary for room state** (2026-11-07 C-1): only **enclosed groups** enter room state and save files; open groups touching the map edge, unroofed, or behind open doors are neither persisted nor stepped chemically—their air is already treated as outdoor samples, and newly enclosed rooms inherit from outdoors on the next tick, semantically equivalent while keeping tens of thousands of cells out of saves. Host queries (alerts/safe destinations) recompute connected groups live, and only the pawn loop within a single 60-tick settlement reuses the same-tick cache, so unroofing, opening doors, or merging within a tick never reads stale enclosed groupings. Settlement exceptions no longer escape into host ticks: a top-level catch disables environment settlement for that map via `Log.ErrorOnce` (without locking saves; `RoomEnvironmentUpdateFailed` still follows the existing `Block` contract inside the damage loop). If a saved `LastGameTick` is ahead of the current tick (debug rollback/tick edit), it clamps to current and logs `Log.WarningOnce` once, rather than permanently pausing space or blocking saves.

## Terrain, Maps, Candidates, and Appearance

`CelestialBiomeProfileDef.mode=Parameterized` requires an explicit `terrain` and one unconditional fallback; the component sets `useEnvironmentClimate=true` to bind to the same frozen environment climate. The sole latitude-band mechanism is `Parameterized`'s `minimum/maximumAbsoluteLatitude` rules paired with explicit per-rule `hilliness` (see table below); the `LatitudeBands` generation mode has been removed. `Parameterized` has only the single `worldGenSteps` channel for native steps: `Terrain` is forbidden there (native terrain re-selects biomes and overwrites parameterized results), and `Rivers`/`Lakes` steps must match `terrain.allowRivers`/`allowLakes` (error codes `ParameterizedNativeTerrainForbidden` / `RiverStepMismatch` / `LakeStepMismatch`). `terrain` enables biomes v2, legacy `diversity` uses maps v2, and explicit `localRecipe` uses maps v3; surface config stays v1, and environment/air/visual component state schemas all remain at version 1.

**Vacuum declarations must match the Parameterized generation set** (2026-11-03 P4 cross-component check): the set of biomes that Parameterized terrain can generate (`terrain.biomeRules/li/biome` plus non-empty `terrain.oceanBiome`) must match the `environment.vacuumBiomes` declaration on the same celestial body—generated biomes with `BiomeDef.inVacuum=true` must be declared, and generated biomes with `inVacuum=false` must not be declared; otherwise `CelestialBodyDef.ToTemplate()` rejects after all per-component `ConfigErrors()` pass, reporting error code `VacuumContractMismatch` (`CompKey` points to the biomes/environment component to fix; `Detail` is `defName inVacuum=...`). The declared set may include biomes that are never generated (for sharing an environment profile across bodies); only the "generated ⇒ declared" direction is checked. `VanillaSurface` (omitting `terrain`) skips this cross-check. Because it requires native `BiomeDef`, the check lives in the XML Def layer (`CelestialBodyContentValidation`) rather than the pure API config validator.

| Field Group | Default, Domain, Override Path | Actual Consumer |
| --- | --- | --- |
| `terrain.continentScale` | 2, `[.01,64]` | Spherical continuous directional field |
| `terrain.elevationAmplitudeMeters` / `elevationOffsetMeters` | 3000 / 0, `[0,100000]` / `[-100000,100000]` m | Native tile physical elevation and terrain |
| `terrain.roughness` / `mountainWeight` | .35 / .5, `[0,1]` | Relief / native hilliness |
| `terrain.fieldKind` | omitted = `Waves`; optional `Waves` / `Rock` | Field kind. `Waves` = existing 6-channel sinusoidal field (legacy semantics, byte-identical); `Rock` = rocky landforms (craters, ridges, dry channels, **drainage networks**) driven solely by the existing knobs above with **no new parameters**. `Rock` precomputes one deterministic cached 4096-point watershed map per body and carves channels/basins by nearest grid point; changing `Rock` numerical semantics requires `AlgorithmVersion` +1. Instances freeze `kind` into config; legacy payloads missing the field read back as `Waves` |
| `terrain.seaLevelMeters` or `oceanCoverage` | both omitted; `[-200000,200000]` m or `[0,1]`; mutually exclusive | Sea level or stable elevation-rank ocean selection; coverage rounds by tile count |
| `terrain.allowRivers` / `allowLakes` / `oceanBiome` | `false` / `false` / `Ocean`, typed | Enabling water steps requires native `Ocean`; `allowRivers`/`allowLakes` must match `Rivers`/`Lakes` steps in `worldGenSteps`; rivers also require the entire temperature/elevation interval to sit inside `[-100,100]` °C rather than checking only the sampled value |
| `terrain.biomeRules/li.minimumMoisture` / `maximumMoisture` | optional, `0..1`; omitted/null = unconstrained (omitted from frozen JSON) | Selects biomes by terrain moisture (`Rock` field uses this to identify dry riverbeds/lake basins instead of painting entire lowlands as channels) |
| `terrain.biomeRules/li.key` / `biome` / `priority` / `fallback` / `weight` / `hilliness` | required stable key / native `BiomeDef`, 0 / false / 1; weight `(0,1e6]`; `hilliness=Undefined` (default, null) or `Flat..Impassable` (1..5) | Weighted choice among same-priority eligible biomes; one fallback; explicit `hilliness` overrides elevation/roughness derivation (oceans remain `Flat`); weight and the conditions below use `terrain.biomeRules.KEY.FIELD` |
| `minimum`/`maximumTemperatureCelsius` | -273.15 / 10000, `[-273.15,10000]` °C | Inclusive filter |
| `minimum`/`maximumRainfallMillimeters` | 0 / 1e6, `[0,1e6]` mm | Same |
| `minimum`/`maximumElevationMeters` | -200000 / 200000, `[-200000,200000]` m | Same |
| `minimum`/`maximumAbsoluteLatitude` | 0 / 90, `[0,90]` degrees | Same |
| `minimum`/`maximumRoughness` | 0 / 1, `[0,1]` | Same; full min/max intervals must remain ordered; fallback conditions must be completely unconstrained |
| `terrain.landmarks/li.mutator` / `weight` | typed existing `TileMutatorDef`+worker / 1, `(0,1e6]`; `terrain.landmarks.DEFNAME.weight` | Native `Mutators`/`Landmarks` step; DLC-specific references need `MayRequire` |
| `diversity.mineralAbundance` / `soilFertility` / `plantDensity` / `animalDensity` | 1, `[0,10]`; `diversity.FIELD` | Native mineral count / effective soil fertility / wild plant and animal spawning |
| `diversity.geologyVariation` / `allowCaves` | 0, `[0,1]` / `true` bool | Shared geology factor `1+variation*(2*Geology-1)`; cave allowance alone does not generate caves |
| `diversity.rocks` / `minerals` / `plants` | empty list; typed `ThingDef`+weight | Non-resource natural rock / mineable building / `Plant`; native rock, mineral, and plant candidates |
| `diversity.soils` / `animals` | empty list; typed `TerrainDef` / `PawnKindDef`+weight | Non-water, non-rock finite-fertility soil / native Animal race candidates |
| `diversity.weather` / `conditions` / `incidents` | empty list; typed `WeatherDef` / `GameConditionDef` / `IncidentDef`+weight | Native weather and incident candidates; native eligibility checks for conditional/coastal events still run; empty eligibility keeps vanilla fallback rules |

See [Local Map Generation API](../../../MapGeneration/API/README.md) for local map recipes and initial-input projection. Candidate lists require unique IDs, default `weight=1`, weight in `(0,1e6]`, and override path `diversity.GROUP.DEFNAME.weight`; empty lists keep native candidates. Shared fields come from the same frozen instance and tile context, never from shared Defs or tile-index state. No new resource, plant, animal, or incident Defs are added.

For appearance profiles, `visualVersion=2` and `appearance` must be paired. v1 and the original 11-parameter public constructor are preserved. Each visual component independently overrides numbers via `appearance.FIELD`, with its list at `appearance.parameters`; `style` is a typed enum.

| Field | Default / Supported Domain | Consumer |
| --- | --- | --- |
| `appearance.style` | `Descriptive`; `GasBands` is `Surface` slot only | Existing PFView sphere shader; does not grant `surface` capability |
| `red`/`green`/`blue` / `alpha` | corresponding channel of `profile.color`, typically 1; `[0,1]` | RGB tint; `alpha` applies only to `Clouds`/`Atmosphere`, `Surface` must be opaque 1 |
| `shellHeightMeters` | 0, `[0,1e9]` m | **Visual shell height** for `Clouds`/`Atmosphere` (`Atmosphere` shell thickness = height × 2, shell radius = R + height); independent of physical atmosphere top `air.topAltitude`, see below |
| `fadeRangeMeters` | 5000, `[1e-6,1e9]` m | Altitude fade for `Clouds` only |
| `driftPeriodTicks` / `distortionPeriodTicks` | 600000 / 6000, `[1,1e15]` | Drift/noise timing for `Clouds` only |
| `cloudCoverage` | 1, `[0,1]` | Procedural cloud-map contribution multiplier for `Clouds` only; not a guaranteed geographic area ratio |
| `bandFrequency` / `bandContrast` | 12 / .25, `[1,128]` latitude cycles / `[0,1]` | `GasBands` only; native shader parameters |

The unprefixed XML scalar fallback for the `appearance` numbers above lives in `appearance` or the original `profile` fields; inactive parameter lists/overrides are rejected even when equal to defaults. `Surface` does not support v2 texture/biome, `Atmosphere` does not support texture/biome, `Clouds` may use original `World/CloudMap`, and v2 rejects `backgroundBiome`. `Stellar` remains v1. Generated surface patches take priority; distant views without patches use descriptive/banded spheres. Caches invalidate by world session, instance, descriptor revision, layer, config, and patch revision, without affecting other instances or implicitly creating layers.

**Physical atmosphere top and visual shell thickness are two separate fields whose semantic boundaries are not interchangeable** (2026-11-03 P2):

- **Physical atmosphere top** = `air.topAltitude` (host projection field `CelestialBodyInfo.atmosphereThickness`): read by drag, flight envelope, entry clearance, **sky alpha, low-altitude threshold, and top-of-atmosphere checks**. Changing it moves the physical atmospheric boundary.
- **Visual shell thickness** = `atmosphereVisual.shellHeightMeters × 2` (host projection field `CelestialBodyInfo.atmosphereVisualThickness`): read by **shell rendering, shell radius (R + shell height), shell mesh, and shell offset**. Changing it changes only the appearance shell size.
- The two may differ (for example, a thick-atmosphere planet may have a visual shell larger or smaller than its physical atmosphere top); authors must not assume they stay in sync or use shell size to imply physical atmosphere height. Without an atmosphere visual component, visual shell thickness is 0 (no shell rendered), regardless of whether a physical atmosphere exists.

## Compatibility and Manual Acceptance

Default Sun and Earth definitions and shared profile inputs remain unchanged; since 2026-11-07 the default Moon explicitly enables `climate`/`exposure` (environment config v2) and binds its Parameterized terrain to that same frozen climate (`useEnvironmentClimate=true`), giving the lunar surface extreme day/night swings of roughly -170..+120 °C plus vacuum hypoxia/low-pressure exposure. The six optional templates are explicitly upgraded; historical instances restore from original bytes, and map configuration accepts only the current maps config version 4 (v1/v2/v3 maps payloads inside older v4 saves are explicitly rejected without migration). The outer save format is v4, and old v1/v2/v3 saves are explicitly rejected. Legacy v1 motion/air/visual/environment/biomes decoding and old public signatures are preserved; frozen fixtures are untouched. All DLC-specific Defs use `MayRequire`/native conditional patches; lacking Odyssey does not block loading. Only natively supported temperature, weather, candidate, biome, and map generation behaviors carry the results.

All items below are currently **UNCHECKED (require live in-game observation)**:

- [ ] Barren airless & ThinAir: vacuum branch, hypoxia, wind, landable map.
- [ ] Temperate Ocean/Arid: land/sea ratio, ecology/mineral/weather differences, dual instances of the same Def, and same-tile-index isolation.
- [ ] Greenhouse: high-temperature/high-pressure/CO2 hazards, protective gear/mechanoids, and each native damage channel.
- [ ] Frozen airless/Atmospheric: ice sheets and exposed rock; non-vacuum nitrogen still causes hypoxia.
- [ ] Synchronous: target facing, axial tilt/retrograde, illumination and solar power, pause/fast-forward.
- [ ] Both gas/ice giants: actual bands/clouds/atmosphere shells; surface/map buttons disabled.
- [ ] Native regulator sealed/filtered rooms safe; unpowered/open-door/unroofed rooms dangerous; alerts and safe destinations; no double damage with Odyssey vacuum.
- [ ] Panel text/scrolling/close-reopen, pending continuation, GUI state; inspecting does not create layers/maps.
- [ ] Old instances unchanged after save/reload and XML edits; removal/cache reopen does not affect other instances.
- [ ] GPU visuals/resource disposal, full map generation, actual device feel, and full playthroughs with/without Odyssey. Extended performance matrices and new benchmarks were not run this round.
