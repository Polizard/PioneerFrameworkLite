using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 空间站口袋地图的**壳**（2026-11-30 Map 体素：`PF_SpacePocket` 原来没有壳）。
    ///
    /// 与 `GenStep_RoomShell` 同构，但只补**边界墙 + 屋顶**：地板由地图生成器的
    /// `defaultUnderGridTerrain = Concrete` 提供（不覆盖场景件楼层）。
    /// 放在 `ScenParts` **之前** ⇒ 场景内容落在壳内。
    /// </summary>
    public class GenStep_SpacePocketShell : GenStep
    {
        public override int SeedPart => 812342;

        public override void Generate(Map map, GenStepParams parms)
        {
            // 1. 边界墙：一圈钢制墙
            var steel = ThingDefOf.Steel;
            foreach (var cell in CellRect.WholeMap(map).EdgeCells)
            {
                var wall = ThingMaker.MakeThing(ThingDefOf.Wall, steel);
                GenSpawn.Spawn(wall, cell, map, Rot4.North);
            }

            // 2. 屋顶：构造屋顶铺满全图（层 7 有效；站内变 indoor）
            var roof = RoofDefOf.RoofConstructed;
            foreach (var cell in map.AllCells)
                map.roofGrid.SetRoof(cell, roof);
        }
    }
}
