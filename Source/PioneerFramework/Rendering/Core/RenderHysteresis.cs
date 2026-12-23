// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：786f799
using System;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 距离桶的**滞回**（防抖）：相机连续移动时，面片的距离会连续抖动；
    /// 如果每帧都用原始距离排序，几片对称的瓦片会在"我远/你远"之间来回换序，
    /// 半透明叠在一起时就是肉眼可见的闪烁（E4）。
    ///
    /// 做法：给每个 draw 记一个桶号；只有当距离**越出本桶 ± 死区**时才换桶。
    /// 桶号是排序键，所以"同一桶内顺序由稳定 id 定死" ⇒ 跨帧稳定，且比较仍是传递的
    /// （不能用"距离差小于 eps 就视为相等"这种非传递比较，`List.Sort` 会乱序甚至抛异常）。
    /// </summary>
    public static class RenderHysteresis
    {
        /// <summary>还没有桶号（第一次见到这个 draw）。</summary>
        public const int UnknownBucket = int.MinValue;

        /// <summary>死区 = 桶宽的多少倍（0.25 ⇒ 每侧外扩四分之一桶）。</summary>
        public const float DefaultDeadbandRatio = 0.25f;

        /// <summary>不防抖时的桶宽：1 个单位（远小于世界尺度，等价于精确排序）。</summary>
        public const float ExactBucketWidth = 1f;

        /// <summary>
        /// 计算（或保持）桶号。<paramref name="bucketWidth"/> ≤ 0 视为精确模式。
        /// </summary>
        public static int Update(float distance, int previousBucket, float bucketWidth, float deadbandRatio = DefaultDeadbandRatio)
        {
            if (float.IsNaN(distance))
            {
                return int.MaxValue;
            }

            if (bucketWidth <= 0f)
            {
                bucketWidth = ExactBucketWidth;
            }

            if (previousBucket != UnknownBucket)
            {
                double deadband = bucketWidth * Math.Clamp(deadbandRatio, 0f, 0.5f);
                double lower = previousBucket * (double)bucketWidth - deadband;
                double upper = (previousBucket + 1) * (double)bucketWidth + deadband;
                if (distance >= lower && distance < upper)
                {
                    return previousBucket;
                }
            }

            return Quantize(distance, bucketWidth);
        }

        /// <summary>无滞回的直接量化（floor）。</summary>
        public static int Quantize(float distance, float bucketWidth)
        {
            if (bucketWidth <= 0f)
            {
                bucketWidth = ExactBucketWidth;
            }
            double bucket = Math.Floor(distance / bucketWidth);
            if (bucket >= int.MaxValue)
            {
                return int.MaxValue - 1;
            }
            if (bucket <= int.MinValue + 1)
            {
                return int.MinValue + 1;
            }
            return (int)bucket;
        }
    }
}
