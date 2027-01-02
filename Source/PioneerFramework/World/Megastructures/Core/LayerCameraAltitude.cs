// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：fd0a230
using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 换层（<c>PlanetLayer.Selected</c>）时的相机高度归一——纯规则，零引擎引用。
    ///
    /// 背景（2026-11-27）：相机高度 <c>WorldCameraDriver.altitude</c> 是**相对当前层球面**的量，
    /// 但它是全局共享的。同一高度在半径 320 的环层与半径 100 的地球层代表完全不同的视距：
    /// 环里调好的高度直接带回地球 = 超远视角（天体导航把原版逐格地形整层短路，只剩低模球）。
    /// 因此换层时必须按层半径比率缩放到新层的尺度，并夹回该层的合法区间。
    ///
    /// 通用规则（不认任何具体层/def）：
    ///   newAltitude = clamp(oldAltitude * newLayerRadius / oldLayerRadius, minimum, maximum)
    /// </summary>
    public static class LayerCameraAltitude
    {
        /// <summary>
        /// 按层半径比率换算相机高度。
        /// 旧/新层半径为 null、≤0 或非有限值，或旧高度非有限值 ⇒ 返回 false 且
        /// <paramref name="newAltitude"/> = <paramref name="oldAltitude"/>（宽容：调用方保持高度不动）。
        /// <paramref name="maximum"/> 若不是有限值或小于 <paramref name="minimum"/>，则退化为只保下限。
        /// </summary>
        public static bool TryNormalizeAltitude(float oldAltitude, double? oldLayerRadius, double? newLayerRadius,
            float minimum, float maximum, out float newAltitude)
        {
            newAltitude = oldAltitude;
            if (!float.IsFinite(oldAltitude)) return false;
            if (!IsUsableRadius(oldLayerRadius) || !IsUsableRadius(newLayerRadius)) return false;

            double scaled = oldAltitude * (newLayerRadius!.Value / oldLayerRadius!.Value);
            if (!double.IsFinite(scaled)) return false;

            float low = float.IsFinite(minimum) ? minimum : 0f;
            float high = float.IsFinite(maximum) ? Math.Max(low, maximum) : low;
            newAltitude = (float)Math.Clamp(scaled, low, high);
            return true;
        }

        private static bool IsUsableRadius(double? radius) =>
            radius is { } value && double.IsFinite(value) && value > 0;
    }
}
