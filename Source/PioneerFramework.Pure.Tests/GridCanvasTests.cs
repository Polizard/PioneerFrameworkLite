using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridCanvasTests
    {
        private static GridCanvas Canvas()
        {
            return new GridCanvas { CellPixels = 20, Columns = 5, Rows = 4 };
        }

        /// <summary>格心 → 命中同一格（往返一致）。</summary>
        [Fact]
        public void CellCenterRoundTripsToSameCell()
        {
            GridCanvas c = Canvas();
            for (int x = 0; x < c.Columns; x++)
            {
                for (int y = 0; y < c.Rows; y++)
                {
                    c.CellCenter(x, y, out double px, out double py);
                    Assert.True(c.TryHit(px, py, out int hx, out int hy));
                    Assert.Equal(x, hx);
                    Assert.Equal(y, hy);
                }
            }
        }

        /// <summary>画布外（负坐标、超宽高）一律未命中，不返回负格号。</summary>
        [Fact]
        public void OutsideCanvasIsNotHit()
        {
            GridCanvas c = Canvas();
            Assert.False(c.TryHit(-1, 5, out int x1, out int y1));
            Assert.Equal(-1, x1);
            Assert.Equal(-1, y1);
            Assert.False(c.TryHit(5, -1, out _, out _));
            Assert.False(c.TryHit(c.WidthPixels, 0, out _, out _));
            Assert.False(c.TryHit(0, c.HeightPixels, out _, out _));
        }

        /// <summary>边界归属：恰好落在分界线上属于右侧/下侧那格（半开区间）。</summary>
        [Fact]
        public void BoundaryBelongsToNextCell()
        {
            GridCanvas c = Canvas();
            Assert.True(c.TryHit(20, 0, out int x, out int y));
            Assert.Equal(1, x);
            Assert.Equal(0, y);
            Assert.True(c.TryHit(0, 40, out int x2, out int y2));
            Assert.Equal(0, x2);
            Assert.Equal(2, y2);   // 40 / 20 = 2
        }

        /// <summary>平移后命中随之偏移（拖动窗口/画布不会点错）。</summary>
        [Fact]
        public void PanShiftsHitMapping()
        {
            GridCanvas c = Canvas();
            c.PanX = 100;
            c.PanY = 50;

            c.CellCenter(2, 3, out double px, out double py);
            Assert.Equal(100 + 2 * 20 + 10, px);
            Assert.Equal(50 + 3 * 20 + 10, py);

            Assert.True(c.TryHit(px, py, out int hx, out int hy));
            Assert.Equal(2, hx);
            Assert.Equal(3, hy);

            // 平移后画布左上角之前的位置不再命中
            Assert.False(c.TryHit(10, 10, out _, out _));
        }

        /// <summary>矩形尺寸必须等于格边，且左上角与 CellOrigin 一致。</summary>
        [Fact]
        public void CellRectMatchesOriginAndSize()
        {
            GridCanvas c = Canvas();
            c.CellRect(4, 1, out double x, out double y, out double w, out double h);
            Assert.Equal(80, x);
            Assert.Equal(20, y);
            Assert.Equal(20, w);
            Assert.Equal(20, h);
        }

        /// <summary>格边为 0 或负数时拒绝命中（避免除零/无限循环）。</summary>
        [Fact]
        public void NonPositiveCellSizeRefusesHit()
        {
            var c = new GridCanvas { CellPixels = 0 };
            Assert.False(c.TryHit(5, 5, out _, out _));
        }
    }
}
