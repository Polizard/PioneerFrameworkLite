using System;

namespace PioneerFramework.Ships
{
    /// <summary>航天器的载人形态：不载人 / 无图载人（运输舱式容纳） / 独立地图载人。</summary>
    public enum CraftCrewMode
    {
        Uncrewed = 0,
        MaplessCrewed = 1,
        MapCrewed = 2
    }

    /// <summary>
    /// 载人与制造能力规则（阶段二“先看本次范围”与 §2 载人）：
    /// · 有独立 Map 的载人飞船必须由具备船坞能力（CraftCapabilities.Shipyard）的设施建造；
    /// · 无 Map 小型载人飞船走运输舱式容纳，可由普通组装器制造；
    /// · 核心舱/扩建舱段在部署前是无 Map 载荷，不因带乘员容量就要求船坞。
    /// 这里不判断玩家是否真的登舰，也不生成乘员清单；船坞离坞继续按实际位置处理。
    /// </summary>
    public static class CrewedCraftRules
    {
        public const float CrewEpsilon = 0.01f;

        public static bool HasCrewCapacity(float crewCapacity) => crewCapacity > CrewEpsilon;

        public static CraftCrewMode Classify(bool hasMap, float crewCapacity)
        {
            if (!HasCrewCapacity(crewCapacity)) return CraftCrewMode.Uncrewed;
            return hasMap ? CraftCrewMode.MapCrewed : CraftCrewMode.MaplessCrewed;
        }

        /// <summary>
        /// 地表制造订单是否要求船坞能力。有独立 Map 的飞船/基地按船坞产品处理（载人容量只用于解释与展示）；
        /// 无 Map 的核心舱、无图载人艇、普通载荷不要求船坞。
        /// </summary>
        public static bool RequiresShipyardForManufacturing(CraftKind kind, bool hasMap, float crewCapacity = 0f)
        {
            if (!hasMap) return false;
            if (HasCrewCapacity(crewCapacity)) return true;
            // 未声明乘员容量的带图船/站仍视为船坞产品；带图纯载荷不在此列（阶段二不外推）。
            return kind == CraftKind.Ship || kind == CraftKind.Station;
        }

        /// <summary>无 Map 小型载人艇可沿用运输舱式容纳（部署前核心舱也走无图载荷，不预先生成居住图）。</summary>
        public static bool CanUseMaplessContainment(bool hasMap, float crewCapacity)
            => !hasMap && HasCrewCapacity(crewCapacity);

        /// <summary>独立 Map 载人飞船的登舰/装卸由子模组提供；此处只给基础判定（不能把无图容纳当作带图飞船）。</summary>
        public static bool RequiresIndependentMapBoarding(bool hasMap, float crewCapacity)
            => hasMap && HasCrewCapacity(crewCapacity);
    }
}