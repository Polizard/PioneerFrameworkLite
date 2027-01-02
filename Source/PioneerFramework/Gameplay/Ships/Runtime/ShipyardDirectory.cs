using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 船坞施工区域查询扩展点：船坞组件（模块/一体式预制）在初始化后注册一个查询器。
    /// 甲板归属只问“这格是否落在某个已开工船坞的建造区域内、目标船号是什么”，不依赖具体船坞实现。
    /// </summary>
    public interface IShipyardRegionLookup
    {
        bool TryFindActiveShipyardAt(Map map, IntVec3 cell, out int shipyardId, out int craftId);
    }

    public static class ShipyardDirectory
    {
        private static IShipyardRegionLookup? lookup;
        private static Game? boundGame;

        public static IShipyardRegionLookup? Lookup
        {
            get
            {
                if (!ReferenceEquals(boundGame, Current.Game))
                {
                    lookup = null;
                    boundGame = Current.Game;
                }
                return lookup;
            }
            set
            {
                lookup = value;
                boundGame = Current.Game;
            }
        }

        public static bool TryFindActiveShipyardAt(Map map, IntVec3 cell, out int shipyardId, out int craftId)
        {
            shipyardId = -1;
            craftId = -1;
            IShipyardRegionLookup? current = Lookup;
            return current != null && current.TryFindActiveShipyardAt(map, cell, out shipyardId, out craftId);
        }

        public static void Clear()
        {
            lookup = null;
            boundGame = null;
        }
    }

    /// <summary>纯核 ShipyardRegion 不引用 Verse；运行时提供 IntVec3 便捷重载，避免各调用点重复写 x/z。</summary>
    public static class ShipyardRegionVerseExtensions
    {
        public static bool Contains(this ShipyardRegion region, IntVec3 cell)
            => region != null && region.Contains(cell.x, cell.z);
    }
}
