using System;
using RimWorld;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P0-6：新生成地图的中心降落场保证（生成后清场）。
    /// **只对新生成的 map 调用**；已有 map 由 D7 原样复用，绝不能走这里。
    /// </summary>
    public static class LandingFieldService
    {
        public const int Margin = 4;

        /// <summary>清场区 = footprint + 每边 margin，居中于 center，clamp 到 mapSize。</summary>
        public static CellRect PlanClearRect(IntVec2 mapSize, IntVec2 footprint, IntVec3 center)
        {
            int footprintX = Math.Max(1, footprint.x);
            int footprintZ = Math.Max(1, footprint.z);
            int width = Math.Min(mapSize.x, Math.Max(1, footprintX + Margin * 2));
            int height = Math.Min(mapSize.z, Math.Max(1, footprintZ + Margin * 2));
            int x = center.x - width / 2;
            int z = center.z - height / 2;
            x = Math.Max(0, Math.Min(mapSize.x - width, x));
            z = Math.Max(0, Math.Min(mapSize.z - height, z));
            return new CellRect(x, z, width, height);
        }

        public static void Prepare(Map map, IntVec2 footprint)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            CellRect rect = PlanClearRect(new IntVec2(map.Size.x, map.Size.z), footprint, map.Center);
            TerrainDef pad = TerrainDefOf.Gravel;
            if (pad == null) throw new InvalidOperationException("TerrainDefOf.Gravel is missing.");

            int removedPawns = 0;
            foreach (IntVec3 cell in rect.Cells)
            {
                var things = cell.GetThingList(map);
                for (int i = things.Count - 1; i >= 0; i--)
                {
                    Thing thing = things[i];
                    if (thing == null || thing.Destroyed) continue;
                    if (thing is Pawn) removedPawns++;
                    thing.Destroy(DestroyMode.Vanish);
                }
                map.roofGrid.SetRoof(cell, null);
                map.terrainGrid.SetTerrain(cell, pad);
                map.fogGrid.Unfog(cell);
            }

            if (removedPawns > 0)
                Log.Warning($"[PFL LandingField] cleared {removedPawns} pawn(s) in the new landing field.");
        }
    }
}
