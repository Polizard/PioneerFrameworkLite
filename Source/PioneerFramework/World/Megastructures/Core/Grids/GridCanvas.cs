using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 建设画布的坐标换算：屏幕像素（窗口内局部坐标）⇄ 格子坐标。
    ///
    /// 为什么单独抽出来：
    /// 命中判定错了，玩家就会“点 A 建 B”，而这属于最容易写错、又最适合纯测试的部分；
    /// 窗口层只负责把鼠标位置喂进来、把矩形画出来。
    ///
    /// 约定：
    /// - 像素坐标原点在画布左上角，x 向右、y 向下（IMGUI 习惯）；
    /// - 格子 (cx, cy) 覆盖 [pan + cx*size, pan + (cx+1)*size)；
    /// - 画布外的点判定为未命中，不返回负格号。
    ///
    /// 复杂度：命中/求矩形都是 O(1)，没有循环。
    /// </summary>
    public sealed class GridCanvas
    {
        /// <summary>每格边长（像素）。必须 &gt; 0。</summary>
        public double CellPixels { get; set; } = 24.0;

        /// <summary>画布左上角相对窗口的偏移（像素；拖动/平移用）。</summary>
        public double PanX { get; set; }

        public double PanY { get; set; }

        /// <summary>横向格数。</summary>
        public int Columns { get; set; } = 24;

        /// <summary>纵向格数。</summary>
        public int Rows { get; set; } = 14;

        /// <summary>画布总像素宽高。</summary>
        public double WidthPixels => Columns * CellPixels;
        public double HeightPixels => Rows * CellPixels;

        /// <summary>
        /// 命中测试：像素点落在哪个格子。
        /// 返回 false 表示落在画布外（含左右上下边界之外）。
        /// </summary>
        public bool TryHit(double px, double py, out int cellX, out int cellY)
        {
            cellX = -1;
            cellY = -1;
            if (!(CellPixels > 0))
            {
                return false;
            }
            double lx = px - PanX;
            double ly = py - PanY;
            if (lx < 0 || ly < 0 || lx >= WidthPixels || ly >= HeightPixels)
            {
                return false;
            }
            cellX = (int)Math.Floor(lx / CellPixels);
            cellY = (int)Math.Floor(ly / CellPixels);
            return true;
        }

        /// <summary>格子左上角像素坐标。</summary>
        public void CellOrigin(int cellX, int cellY, out double px, out double py)
        {
            px = PanX + cellX * CellPixels;
            py = PanY + cellY * CellPixels;
        }

        /// <summary>格子中心像素坐标。</summary>
        public void CellCenter(int cellX, int cellY, out double px, out double py)
        {
            px = PanX + (cellX + 0.5) * CellPixels;
            py = PanY + (cellY + 0.5) * CellPixels;
        }

        /// <summary>格子矩形（x, y, w, h），供绘制用。</summary>
        public void CellRect(int cellX, int cellY, out double x, out double y, out double w, out double h)
        {
            CellOrigin(cellX, cellY, out x, out y);
            w = CellPixels;
            h = CellPixels;
        }

        /// <summary>把平移限制在“至少留一格在画布内”，避免整块被拖出视野。</summary>
        public void ClampPan(double minPanX, double minPanY, double maxPanX, double maxPanY)
        {
            PanX = Math.Clamp(PanX, minPanX, maxPanX);
            PanY = Math.Clamp(PanY, minPanY, maxPanY);
        }
    }
}
