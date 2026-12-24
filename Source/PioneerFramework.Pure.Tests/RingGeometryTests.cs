using System;
using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class RingGeometryTests
    {
        private static void Near(double expected, double actual, double eps)
        {
            Assert.True(Math.Abs(expected - actual) <= eps,
                $"期望 {expected}，实际 {actual}（差 {Math.Abs(expected - actual)}）");
        }

        /// <summary>合成一个“环”：中径 Rm、径向半宽 W、纵向半高 H 的点云（确定性，无随机）。</summary>
        private static List<DVector3> Torus(double rm, double w, double h, int n = 4000,
                                           double cx = 0, double cy = 0, double cz = 0)
        {
            var pts = new List<DVector3>(n);
            for (int i = 0; i < n; i++)
            {
                double a = (i * 0.6180339887) * Math.PI * 2.0;      // 黄金角，均匀铺开
                double u = Math.Sin(i * 1.7) * w;                    // 径向
                double v = Math.Cos(i * 2.3) * h;                    // 纵向
                double r = rm + u;
                pts.Add(new DVector3(cx + Math.Cos(a) * r, cy + v, cz + Math.Sin(a) * r));
            }
            return pts;
        }

        /// <summary>已知环参数必须被还原（内/外半径、上下沿、中径）。</summary>
        [Fact]
        public void FitsKnownTorus()
        {
            List<DVector3> pts = Torus(150, 10, 6);
            Assert.True(RingGeometryFitter.TryFit(pts, 0.01, out RingGeometry? g, out string? error), error);

            Near(140.0, g!.InnerRadius, 1.5);
            Near(160.0, g.OuterRadius, 1.5);
            Near(-6.0, g.Bottom, 0.5);
            Near(6.0, g.Top, 0.5);
            Near(150.0, g.MidRadius, 0.8);
        }

        /// <summary>少量离群点不应破坏拟合（分位数稳健性）。</summary>
        [Fact]
        public void FitsDespiteOutliers()
        {
            List<DVector3> pts = Torus(150, 10, 6, 4000);
            for (int i = 0; i < 60; i++)                            // 1.5% 离群
            {
                pts.Add(new DVector3(400, 80, 0));
            }
            Assert.True(RingGeometryFitter.TryFit(pts, 0.03, out RingGeometry? g, out string? error), error);

            Near(150.0, g!.MidRadius, 3.0);
            Near(6.0, g.Top, 1.5);
        }

        /// <summary>环心偏移：X/Z 用均值修回，Y 用上下沿中点修回。</summary>
        [Fact]
        public void FitsOffsetRingCenter()
        {
            List<DVector3> pts = Torus(100, 5, 3, 4000, 120, 40, -75);
            Assert.True(RingGeometryFitter.TryFit(pts, 0.01, out RingGeometry? g, out string? error), error);

            Near(120.0, g!.Center.x, 1.0);
            Near(40.0, g.Center.y, 1.0);
            Near(-75.0, g.Center.z, 1.0);
            Near(100.0, g.MidRadius, 1.0);
        }

        /// <summary>percentile = 0 时退化为严格包络（min/max），用于“必须包住所有点”的场景。</summary>
        [Fact]
        public void ZeroPercentileUsesStrictEnvelope()
        {
            List<DVector3> pts = Torus(50, 4, 2, 2000);
            Assert.True(RingGeometryFitter.TryFit(pts, 0.0, out RingGeometry? g, out string? error), error);

            Assert.True(g!.InnerRadius <= 50 - 3.9);
            Assert.True(g.OuterRadius >= 50 + 3.9);
        }

        /// <summary>点太少直接拒绝，避免用 3 个点算出“几何参数”。</summary>
        [Fact]
        public void RejectsTooFewPoints()
        {
            var pts = new List<DVector3> { new DVector3(1, 0, 0), new DVector3(2, 0, 0) };
            Assert.False(RingGeometryFitter.TryFit(pts, 0.01, out _, out string? error));
            Assert.Equal("TooFewPoints", error);
        }

        /// <summary>所有点半径相同（退化环）→ 拒绝，避免带宽为 0 的“环”。</summary>
        [Fact]
        public void RejectsDegenerateRadius()
        {
            var pts = new List<DVector3>();
            for (int i = 0; i < 32; i++)
            {
                double a = i * Math.PI / 16.0;
                pts.Add(new DVector3(Math.Cos(a) * 10, 0, Math.Sin(a) * 10));
            }
            Assert.False(RingGeometryFitter.TryFit(pts, 0.01, out _, out string? error));
            Assert.Equal("DegenerateRadius", error);
        }

        /// <summary>同样的输入必须得到同样的输出（确定性，便于对拍）。</summary>
        [Fact]
        public void FitIsDeterministic()
        {
            List<DVector3> pts = Torus(80, 6, 4, 1500);
            Assert.True(RingGeometryFitter.TryFit(pts, 0.01, out RingGeometry? a, out _));
            Assert.True(RingGeometryFitter.TryFit(pts, 0.01, out RingGeometry? b, out _));

            Assert.Equal(a!.InnerRadius, b!.InnerRadius);
            Assert.Equal(a.OuterRadius, b.OuterRadius);
            Assert.Equal(a.Top, b.Top);
        }
    }
}
