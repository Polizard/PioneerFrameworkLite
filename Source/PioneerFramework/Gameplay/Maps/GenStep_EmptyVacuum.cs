using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 空口袋基底：整图铺 Odyssey 的 Space 真空、清 foundation/屋顶，不生成任何墙/建筑。
    /// 只用于 <c>PFL_EmptyVacuumPocket</c>；起飞搬运会再铺船格 PFL_ShipFloor。
    /// </summary>
    public sealed class GenStep_EmptyVacuum : GenStep
    {
        public override int SeedPart => 712367451;

        public override void Generate(Map map, GenStepParams parms)
        {
            TerrainDef space = DefDatabase<TerrainDef>.GetNamedSilentFail("Space");
            if (space == null)
                throw new System.InvalidOperationException("GenStep_EmptyVacuum requires Odyssey TerrainDef 'Space'.");
            foreach (IntVec3 cell in map.AllCells)
            {
                if (map.terrainGrid.FoundationAt(cell) != null)
                    map.terrainGrid.RemoveFoundation(cell, false);
                map.roofGrid.SetRoof(cell, null);
                map.terrainGrid.SetTerrain(cell, space);
            }
        }
    }
}
