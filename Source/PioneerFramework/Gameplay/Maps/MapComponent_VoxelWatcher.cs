using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **口袋地图的体素增量挂钩**（2026-11-30，Map 体素第一刀）。
    ///
    /// 事件源与原版 `MapEvents` 同点（与 `MapComponent_MapMassWatcher` 并列）：
    /// `ThingSpawned` / `ThingDespawned` / `TerrainChanged` / `RoofChanged`。
    /// 只更新**已存在**的体素块（首次查询会按现状建块），每个事件 O(格数)，**不整船重烘**。
    /// 非口袋图/未注册的地图：一次字典查后立即返回。
    /// </summary>
    public class MapComponent_VoxelWatcher : MapComponent
    {
        public MapComponent_VoxelWatcher(Map map) : base(map)
        {
            map.events.ThingSpawned += OnThingSpawned;
            map.events.ThingDespawned += OnThingDespawned;
            map.events.TerrainChanged += OnTerrainChanged;
            map.events.RoofChanged += OnRoofChanged;
        }

        private void OnThingSpawned(Thing thing) => MappartVoxelRegistry.NotifyThing(map, thing, true);
        private void OnThingDespawned(Thing thing) => MappartVoxelRegistry.NotifyThing(map, thing, false);
        private void OnTerrainChanged(IntVec3 cell) => MappartVoxelRegistry.NotifyTerrain(map, cell);
        private void OnRoofChanged(IntVec3 cell) => MappartVoxelRegistry.NotifyRoof(map, cell);
    }
}
