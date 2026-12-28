> [English Translation](#english-translation)

# 独立飞船起飞过场接口

入口位于 `PioneerFramework.Launch.LaunchTransitService`。调用方需要准备好已有的 `SpacecraftMapParent` 和目标 `OrbitState`。

```csharp
bool started = LaunchTransitService.TryStart(
    groundMap: groundMap,
    spacecraft: spacecraft,
    bodyId: centralBodyId,
    factionId: ownerFactionId,
    targetOrbit: targetOrbit,
    durationTicks: 180,
    transit: out LaunchTransitWorldObject transit,
    reason: out string reason);
```

`targetOrbit.positionSystem` 的单位为米，`velocitySystem` 的单位为米/秒，采用框架已有的系统系。`rotation` 应提供有效姿态，例如 `Quaternion.identity`。`durationTicks` 使用游戏 tick；暂停会暂停过场。起点从地面地图的世界地块换算，中间路径随中心天体的位置移动。目标状态在到达时直接使用，不自动传播到其他轨道时刻。过场使用视觉路径，不消耗燃料。

启动时按当前物理速度检查预计到达位置。过场中若切换物理时间倍率，结束时还会重新校验；目标若已进入天体内部，过场会失败，图标停在天体表面外，调用方可以取消并选择新的目标。

调用成功后立即登记临时 `PF_LaunchTransit` WorldObject。期间飞船地图保持地面状态且没有 group。到达终点后创建并注册 entity 和 group，绑定原飞船地图，标记地图为 `InSpace`，随后删除临时对象。

可以通过 `LaunchTransitService.TryFindByMapId(mapId, out transit)` 查找尚未移除的过场，通过 `transit.Status`、`transit.FailureReason`、`transit.ProgressAt(tick)` 查询状态。完成后可以通过飞船地图的 `SpaceMapComp.ownerEntityId` 查询最终实体，再由实体的 `GroupId` 查询 group。保存并读取游戏时，过场继续使用保存的起点、目标和 tick 数据。

`LaunchTransitService.TryCancel(transit, out reason)` 支持取消进行中或失败的过场。失败对象会保留错误信息，并阻止同一地图再次启动；调用方可以取消后重新发起。

调用方负责生成飞船地图、准备推进数据及处理地面火箭和发射台状态。现有 `LaunchService`、`RocketLaunchManager`、`CompAssemblyPad` 调用点尚未接入此接口。

游戏内验收需要覆盖：世界图标从地块升起并到达目标；暂停与速度切换；过场途中存档读档；完成后原地图只绑定一个实体和 group；移除地图导致失败以及取消后重试。

---

## English Translation

# Standalone Spacecraft Launch Transit Interface

The entrypoint is `PioneerFramework.Launch.LaunchTransitService`. Callers need to prepare an existing `SpacecraftMapParent` and target `OrbitState`.

```csharp
bool started = LaunchTransitService.TryStart(
    groundMap: groundMap,
    spacecraft: spacecraft,
    bodyId: centralBodyId,
    factionId: ownerFactionId,
    targetOrbit: targetOrbit,
    durationTicks: 180,
    transit: out LaunchTransitWorldObject transit,
    reason: out string reason);
```

`targetOrbit.positionSystem` is in meters and `velocitySystem` is in meters/second, using the framework's existing system coordinate frame. `rotation` should provide a valid orientation, such as `Quaternion.identity`. `durationTicks` uses game ticks; pausing pauses the transit. The starting point is converted from the ground map's world tile, and the intermediate path moves with the central body's position. The target state is used directly on arrival and is not automatically propagated to another orbital epoch. The transit follows a visual path and consumes no fuel.

At startup, the projected arrival position is checked at the current physics speed. If the physics time multiplier is switched during transit, it is re-validated at the end; if the target has entered the interior of a celestial body, the transit fails, the icon stops outside the body's surface, and the caller can cancel and select a new target.

After a successful call, a temporary `PF_LaunchTransit` WorldObject is immediately registered. During transit, the spacecraft map remains in ground state with no group. Upon reaching the destination, the entity and group are created and registered, bound to the original spacecraft map, the map is marked `InSpace`, and the temporary object is then deleted.

You can use `LaunchTransitService.TryFindByMapId(mapId, out transit)` to look up an unremoved transit, and query state via `transit.Status`, `transit.FailureReason`, and `transit.ProgressAt(tick)`. After completion, you can query the final entity via `SpaceMapComp.ownerEntityId` on the spacecraft map, and then query the group from the entity's `GroupId`. When saving and loading the game, the transit continues using the saved start point, target, and tick data.

`LaunchTransitService.TryCancel(transit, out reason)` supports canceling an in-progress or failed transit. A failed object retains its error message and prevents the same map from starting again; the caller can cancel it and retry.

The caller is responsible for generating the spacecraft map, preparing propulsion data, and handling ground rocket and launchpad state. Existing `LaunchService`, `RocketLaunchManager`, and `CompAssemblyPad` call sites are not yet wired to this interface.

In-game acceptance testing must cover: the world icon rising from the tile and reaching the target; pausing and speed switching; saving and loading mid-transit; verifying the original map is bound to only one entity and group after completion; failure caused by removing the map, and retrying after cancellation.
