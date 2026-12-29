> [English Translation](#english-translation)

# PFView 舰船建筑外观 API v1

在舰船地图上建成炮塔、主动雷达或传感器阵列后，拉近 PFView 即可看到对应模型。通过 PFView 工具栏的显示菜单可以切换「舰船建筑模型」。炮塔读取船体系的水平转向，主动雷达的扫描条读取编队当前波束，相同编队的雷达共用该波束。

扩展方通过 `ThingDef.modExtensions` 添加 `PioneerFramework.PFView.ShipBuildingVisuals.ShipBuildingVisualExtension`，再在其 `mounts` 列表里引用一个 `ShipBuildingVisualDef`。一栋建筑可以拥有多个不同 `id` 的挂载。可以从 [扩展示例](../../../../../../Examples/ShipBuildingVisualSample/README.md) 复制完整 XML 和 C# 片段。

| 挂载字段 | 含义 |
| --- | --- |
| `id` | 单个扩展内唯一的稳定名称，默认 `main` |
| `visual` | 必填，引用外观 Def |
| `surface` | `Top` 或 `Bottom` 从本次绘制的浮雕或舱盒确定表面。 `Explicit` 使用船体系坐标 |
| `surfaceOffset` | 沿表面向外的间隙，默认 0.03 米 |
| `offset` | 按安装方向旋转的本地位移，单位米 |
| `explicitPositionShip` | `Explicit` 的船体系米坐标 |
| `rotation` | 本地欧拉角，按 X/Y/Z 填俯仰、偏航、滚转，单位度 |
| `followBuildingRotation` | 默认沿用建筑 Rot4 |
| `stateProvider` | 状态提供者 ID，默认 `PFL.Static.v1` |

浮雕位置从建筑占地中心开始计算，偶数占地保留半格偏移，然后应用当前地图所属舱段的位置与旋转。封闭舱在 PFView 使用舱盒。若当前船壳无法提供可验证的表面，自动挂载会跳过该实例，可用 `Explicit` 指定位置。封存地图的模型随地图退出视图，解封后按当前建筑重建。

外观 Def 的 `formatVersion` 目前为 1，最多 32 个节点。每个节点用唯一的 `id` 和可选的 `parentId` 构成层级。局部轴为 +Y 朝外、+Z 朝前。网格原点为本地原点，`position`、`pivot` 用米，`rotation` 用度，`scale` 三轴均为正数。空 `mesh` 用作关节或坐标节点。子节点继承父节点的变换，包括缩放。

| 节点字段 | 含义 |
| --- | --- |
| `meshProvider` 和 `mesh` | 默认 `PFL.Primitives.v1` 提供 `box`、`cylinder`、`dish` |
| `color` | 节点 RGBA 色，分量范围 0 到 1 |
| `bindYaw` 和 `bindPitch` | 将安装局部角度应用于节点，偏航绕 +Y，俯仰绕 +X |
| `bindDeploy` 和 `bindScan` | 用 0 到 1 的比例乘节点平移，两者均存在时扫描通道优先 |
| `activeOnly` | 节点及其子树仅在存在 Active 通道且为 true 时可见 |
| `detailedOnly` | 节点及其子树仅在详细档可见 |

`detailedPixels` 和 `hiddenPixels` 默认分别为 8 和 2。渲染器按各挂载的相机深度估计屏幕尺寸，并在阈值附近留有滞回。简化档省去详细节点，偏航和俯仰使用默认姿态。 `factionTint` 可将节点颜色乘阵营色，损伤色按 16 个区间变化。

注册扩展代码时，在 `[StaticConstructorOnStartup]` 中调用 `ShipBuildingVisualRegistry.Default.RegisterStateProvider` 或 `RegisterMeshProvider`，ID 使用带命名空间和版本的名称。第一次解析外观配置时注册表封闭。状态提供者用 `VisualState.Channels` 标记本次实际返回的值。 `RenderTick` 来自 PFView 渲染时间，暂停时保留最后一帧的相位。提供者可以读取传入的建筑和编队，也应遵守只读契约，避免改变武器、雷达、地图或物理状态。

`PFL.AssetBundle.v1` 可用 `packageId::assets/models/antenna.asset#0` 形式读取已加载的 Mod AssetBundle。末尾数字是可选的子网格编号，默认 0。导出未压缩的三角网格，位置限制在以原点为中心的单位立方体内，附带每个顶点的法线和 UV。多个子网格可分别绑定节点和颜色。运行时复制 CPU 网格数据，游戏继续管理原 AssetBundle 和 Mesh 的生命周期。其他来源可实现 `IShipBuildingVisualMeshProvider`。静态分析已核对 1.7 的 Mesh 读取接口，第三方实际 AssetBundle 显示仍待游戏验收。

游戏内验收可使用已有的战斗测试舰与双舱舰。检查不同朝向及奇偶尺寸占地、开放与封闭舱、船体滚转、炮塔转向、雷达启动和暂停，以及建筑拆除、地图封存和存档重载。性能验收仍需固定相机与场景，统计 500 与 1000 个设备时的提交耗时、批次和资源回收。

---

## English Translation

# PFView Ship Building Visual API v1

After building a turret, active radar, or sensor array on a ship map, zoom in on PFView to see the corresponding model. Toggle "Ship Building Models" (`舰船建筑模型`) from the Display menu on the PFView toolbar. Turrets read horizontal rotation in the ship frame; active radar sweep bars read the formation's current beam, and radars in the same formation share that beam.

Extension authors add `PioneerFramework.PFView.ShipBuildingVisuals.ShipBuildingVisualExtension` via `ThingDef.modExtensions`, then reference a `ShipBuildingVisualDef` in its `mounts` list. A building can have multiple mounts with distinct `id` values. Complete XML and C# snippets can be copied from the [extension sample](../../../../../../Examples/ShipBuildingVisualSample/README.md).

| Mount Field | Meaning |
| --- | --- |
| `id` | Stable name unique within a single extension; defaults to `main` |
| `visual` | Required; references the visual Def |
| `surface` | `Top` or `Bottom` determines the surface from the currently drawn relief or compartment box. `Explicit` uses ship-frame coordinates |
| `surfaceOffset` | Outward clearance along the surface; defaults to 0.03 meters |
| `offset` | Local displacement rotated by the mounting orientation, in meters |
| `explicitPositionShip` | Ship-frame meter coordinates for `Explicit` |
| `rotation` | Local Euler angles in degrees: X/Y/Z for pitch, yaw, roll |
| `followBuildingRotation` | Follows the building's `Rot4` by default |
| `stateProvider` | State provider ID; defaults to `PFL.Static.v1` |

Relief positions are calculated starting from the center of the building's footprint, preserving the half-cell offset for even footprints, then applying the position and rotation of the compartment owning the current map. Enclosed compartments use compartment boxes in PFView. If the current hull cannot provide a verifiable surface, automatic mounting skips that instance; use `Explicit` to specify a position. Models on sealed maps exit the view with the map and are rebuilt from current buildings upon unsealing.

The visual Def's `formatVersion` is currently 1, with up to 32 nodes. Each node uses a unique `id` and optional `parentId` to form a hierarchy. Local axes are +Y outward and +Z forward. Mesh origin is the local origin; `position` and `pivot` are in meters, `rotation` is in degrees, and all three axes of `scale` are positive. An empty `mesh` acts as a joint or coordinate node. Child nodes inherit parent transforms, including scale.

| Node Field | Meaning |
| --- | --- |
| `meshProvider` and `mesh` | Default `PFL.Primitives.v1` provides `box`, `cylinder`, and `dish` |
| `color` | Node RGBA color, with components in the range 0 to 1 |
| `bindYaw` and `bindPitch` | Apply mounting-local angles to the node: yaw around +Y, pitch around +X |
| `bindDeploy` and `bindScan` | Multiply node translation by a 0-to-1 ratio; when both are present, the scan channel takes priority |
| `activeOnly` | The node and its subtree are visible only when the `Active` channel is present and true |
| `detailedOnly` | The node and its subtree are visible only at the detailed LOD tier |

`detailedPixels` and `hiddenPixels` default to 8 and 2 respectively. The renderer estimates screen size from each mount's camera depth with hysteresis around the thresholds. The simplified tier omits detailed nodes and uses the default pose for yaw and pitch. `factionTint` multiplies node color by faction color, and damage tint shifts across 16 steps.

When registering extension code, call `ShipBuildingVisualRegistry.Default.RegisterStateProvider` or `RegisterMeshProvider` in `[StaticConstructorOnStartup]`, using namespaced, versioned IDs. The registry seals upon the first resolution of visual configuration. State providers mark the values actually returned in this call via `VisualState.Channels`. `RenderTick` comes from PFView render time and retains the last frame's phase when paused. Providers may read the supplied building and formation, and should obey the read-only contract by avoiding mutations to weapons, radars, maps, or physics state.

`PFL.AssetBundle.v1` can load from already-loaded Mod AssetBundles using the form `packageId::assets/models/antenna.asset#0`. The trailing number is an optional submesh index, defaulting to 0. Export an uncompressed triangle mesh with positions constrained inside a unit cube centered at the origin, including per-vertex normals and UVs. Multiple submeshes can be bound to separate nodes and colors. At runtime, CPU mesh data is copied while the game continues managing the lifecycle of the original AssetBundle and Mesh. Other sources can implement `IShipBuildingVisualMeshProvider`. Static analysis has verified the 1.7 Mesh reading interfaces; actual third-party AssetBundle display remains pending in-game acceptance.

In-game acceptance can use the existing combat test ship and dual-compartment ship. Check different orientations and odd/even footprint sizes, open and enclosed compartments, hull roll, turret rotation, radar activation and pausing, as well as building deconstruction, map sealing, and save reloading. Performance acceptance still needs fixed cameras and scenes to measure submission time, batch counts, and resource reclamation for 500 and 1000 devices.
