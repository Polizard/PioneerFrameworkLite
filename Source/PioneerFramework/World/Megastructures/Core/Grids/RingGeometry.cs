using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 从一组点拟合出的环形几何参数（模型单位或世界单位，由调用方决定）。
    /// 只做“统计描述”，不假设点是顶点还是采样点。
    /// </summary>
    public sealed class RingGeometry
    {
        /// <summary>环心（X/Z 取点的均值，Y 取范围中点）。</summary>
        public DVector3 Center { get; set; }

        /// <summary>环轴（单位向量）。默认 +Y。</summary>
        public DVector3 Axis { get; set; } = new DVector3(0, 1, 0);

        /// <summary>内半径（稳健分位数，默认 1% 分位）。</summary>
        public double InnerRadius { get; set; }

        /// <summary>外半径（稳健分位数，默认 99% 分位）。</summary>
        public double OuterRadius { get; set; }

        /// <summary>沿轴的下沿（1% 分位）。</summary>
        public double Bottom { get; set; }

        /// <summary>沿轴的上沿（99% 分位）。</summary>
        public double Top { get; set; }

        /// <summary>带宽 = Outer - Inner。</summary>
        public double Width => OuterRadius - InnerRadius;

        /// <summary>带高 = Top - Bottom。</summary>
        public double Height => Top - Bottom;

        /// <summary>中径 = (Inner + Outer) / 2。</summary>
        public double MidRadius => (InnerRadius + OuterRadius) * 0.5;
    }

    /// <summary>
    /// 环形几何拟合器：输入一批点，输出内/外半径与上下沿。
    ///
    /// 为什么用分位数而不是 min/max：
    /// 模型里常有装饰、接缝、零散顶点，直接取极值会被单个离群点带偏。
    /// 默认取 1%/99% 分位，可在参数里调；需要严格包络时传 percentile = 0。
    ///
    /// 约定：环轴为 +Y，点在 XZ 平面上的半径 = sqrt((x-cx)^2 + (z-cz)^2)；
    /// 高度 = y。若模型轴不是 Y，调用方先生成旋转后的点，或扩展本类的 axis 支持。
    ///
    /// 错误码：EmptyPoints / TooFewPoints / DegenerateRadius / InvalidPercentile
    /// </summary>
    public static class RingGeometryFitter
    {
        /// <summary>
        /// 拟合。要求至少 8 个点（少于这个数分位数没有意义）。
        /// </summary>
        public static bool TryFit(IReadOnlyList<DVector3> points, double percentile, out RingGeometry? geometry, out string? error)
        {
            geometry = null;
            error = null;
            if (points == null || points.Count == 0)
            {
                error = "EmptyPoints";
                return false;
            }
            if (points.Count < 8)
            {
                error = "TooFewPoints";
                return false;
            }
            if (percentile < 0 || percentile > 0.5)
            {
                error = "InvalidPercentile";
                return false;
            }

            double cx = 0, cz = 0;
            foreach (DVector3 p in points)
            {
                cx += p.x;
                cz += p.z;
            }
            cx /= points.Count;
            cz /= points.Count;

            var radii = new double[points.Count];
            var heights = new double[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                double dx = points[i].x - cx;
                double dz = points[i].z - cz;
                radii[i] = Math.Sqrt(dx * dx + dz * dz);
                heights[i] = points[i].y;
            }
            Array.Sort(radii);
            Array.Sort(heights);

            double inner = Quantile(radii, percentile);
            double outer = Quantile(radii, 1.0 - percentile);
            double bottom = Quantile(heights, percentile);
            double top = Quantile(heights, 1.0 - percentile);

            // 相对容差：浮点运算会让“完全相同的半径”产生 1e-15 级别的差，不能当作真实带宽
            if (outer - inner <= Math.Max(1e-9, outer * 1e-9))
            {
                error = "DegenerateRadius";
                return false;
            }

            geometry = new RingGeometry
            {
                Center = new DVector3(cx, (bottom + top) * 0.5, cz),
                InnerRadius = inner,
                OuterRadius = outer,
                Bottom = bottom,
                Top = top
            };
            return true;
        }

        /// <summary>线性插值分位数（q ∈ [0,1]）。</summary>
        private static double Quantile(double[] sorted, double q)
        {
            if (sorted.Length == 0)
            {
                return 0;
            }
            if (q <= 0)
            {
                return sorted[0];
            }
            if (q >= 1)
            {
                return sorted[sorted.Length - 1];
            }
            double pos = q * (sorted.Length - 1);
            int lo = (int)Math.Floor(pos);
            int hi = Math.Min(lo + 1, sorted.Length - 1);
            double t = pos - lo;
            return sorted[lo] * (1 - t) + sorted[hi] * t;
        }
    }
}
