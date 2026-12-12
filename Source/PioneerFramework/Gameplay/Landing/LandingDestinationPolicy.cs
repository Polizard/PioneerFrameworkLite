using System.Collections.Generic;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P0-2 的纯策略：只回答「能不能按『放不下』」与「要不要外扩」。
    /// 不引用 Verse / RimWorld；输入是状态枚举，headless 可测。
    /// </summary>
    public static class LandingDestinationPolicy
    {
        /// <summary>
        /// D9：「放不下」只允许在**所有源图仍 Pending** 且当前处于 AwaitingPlacement 时按。
        /// 空源图（无图组）不适用。
        /// </summary>
        public static bool CanAbandon(LandingTransitStatus status, IReadOnlyList<LandingMapStatus> sourceMaps)
        {
            if (status != LandingTransitStatus.AwaitingPlacement) return false;
            if (sourceMaps == null || sourceMaps.Count == 0) return false;
            for (int i = 0; i < sourceMaps.Count; i++)
                if (sourceMaps[i] != LandingMapStatus.Pending) return false;
            return true;
        }

        /// <summary>D7：有可用已有图 ⇒ 先落已有图；没有 ⇒ 才外扩找新图。</summary>
        public static bool RequiresExpandedSearch(bool hasUsableExistingMap) => !hasUsableExistingMap;
    }
}
