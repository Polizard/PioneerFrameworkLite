// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：786f799
using System;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 一条待绘制项的**纯排序视图**：带次 + 带内手序 + 距离桶 + 稳定 id。
    ///
    /// 它刻意不持有 Mesh/Material（那是适配层的事，见 <c>Rendering/Adapters</c>）：
    /// 这样 <see cref="RenderSorter"/> 是纯函数，能在 Pure.Tests 里单测，
    /// 也符合"数据不许引用引擎"的分区铁律。
    ///
    /// <see cref="DistanceBucket"/> 不是原始距离，而是**带滞回的距离桶**（见 <see cref="RenderHysteresis"/>）：
    /// 相机连续移动时，只要没越过桶边界 ± 死区，桶号就不变 ⇒ 顺序不变 ⇒ 不闪烁。
    /// </summary>
    public readonly struct RenderItem : IEquatable<RenderItem>
    {
        /// <summary>稳定 id（同一几何跨帧不变；只用来定死序，不影响观感）。</summary>
        public readonly int StableId;

        /// <summary>调用方自己的索引（本类型不解释，只原样带回）。</summary>
        public readonly int Payload;

        /// <summary>队列带。</summary>
        public readonly RenderBand Band;

        /// <summary>带内手序：小的先画。</summary>
        public readonly int Priority;

        /// <summary>质心到相机的原始距离（世界单位，仅供诊断）。</summary>
        public readonly float Distance;

        /// <summary>带滞回的距离桶：排序只看它，不看原始距离。</summary>
        public readonly int DistanceBucket;

        public RenderItem(int stableId, int payload, RenderBand band, int priority, float distance, int distanceBucket)
        {
            StableId = stableId;
            Payload = payload;
            Band = band;
            Priority = priority;
            Distance = distance;
            DistanceBucket = distanceBucket;
        }

        public bool Equals(RenderItem other)
            => StableId == other.StableId
               && Payload == other.Payload
               && Band == other.Band
               && Priority == other.Priority
               && Distance.Equals(other.Distance)
               && DistanceBucket == other.DistanceBucket;

        public override bool Equals(object? obj) => obj is RenderItem other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(StableId, Payload, Band, Priority, Distance, DistanceBucket);

        public static bool operator ==(RenderItem left, RenderItem right) => left.Equals(right);

        public static bool operator !=(RenderItem left, RenderItem right) => !left.Equals(right);

        public override string ToString()
            => $"{Band}#{StableId} p={Priority} d={Distance:F3} b={DistanceBucket}";
    }
}
