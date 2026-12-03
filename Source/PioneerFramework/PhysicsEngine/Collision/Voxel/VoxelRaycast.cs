using System;

namespace PioneerFramework
{
    /// <summary>
    /// **体素线段求交（3D DDA，Amanatides–Woo）** —— 2026-11-30，Map 体素第一刀。
    ///
    /// 口径（与 `计划-MapPart体素映射与命中-20261130.md` §4 一致）：
    /// - 输入 = **块局部**线段（调用方已把世界/件局部点减去 `MappartVoxel.LocalOffset`）。
    /// - 输出 = **第一个实心格** `(x,y,z)` + 沿线段的归一化 `tEntry`；不求法线、不返回精确点。
    /// - 打一堵墙就停（v1 不做贯穿）。
    /// - 起点在实心格 ⇒ `tEntry = 0`（含线段被裁剪到体素盒内的情况）。
    /// - 逐格走，1 m 分辨率下不隧穿；网格外/空走 ⇒ false。
    ///
    /// 性能：成本 = 穿过的格数；格内只做一次位图查 + 几次加法，零分配。
    /// </summary>
    public static class VoxelRaycast
    {
        /// <summary>线段 vs 体素网格，返回第一个实心格。</summary>
        public static bool TryFirstSolid(VoxelGrid? grid, in DVector3 start, in DVector3 end,
            out int x, out int y, out int z, out double tEntry)
        {
            x = 0; y = 0; z = 0;
            tEntry = 0.0;
            if (grid == null) return false;

            DVector3 dir = end - start;

            // 线段裁剪到体素盒 [0,N]×[0,N]×[0,N]
            double t0 = 0.0, t1 = 1.0;
            if (!ClipAxis(start.x, dir.x, grid.Nx, ref t0, ref t1)) return false;
            if (!ClipAxis(start.y, dir.y, grid.Ny, ref t0, ref t1)) return false;
            if (!ClipAxis(start.z, dir.z, grid.Nz, ref t0, ref t1)) return false;
            if (t0 > t1) return false;

            double tStart = Math.Max(0.0, t0);
            if (tStart > 1.0) return false;

            DVector3 p = start + dir * tStart;
            int cx = CellOf(p.x, grid.Nx);
            int cy = CellOf(p.y, grid.Ny);
            int cz = CellOf(p.z, grid.Nz);
            // 负向且恰好贴在格边界：取左侧/下侧格（否则会从"下一格"开始，漏掉第一格）
            if (dir.x < 0.0 && p.x == Math.Floor(p.x)) cx--;
            if (dir.y < 0.0 && p.y == Math.Floor(p.y)) cy--;
            if (dir.z < 0.0 && p.z == Math.Floor(p.z)) cz--;
            if (!grid.InRange(cx, cy, cz)) return false;

            if (grid.IsSolid(cx, cy, cz))
            {
                x = cx; y = cy; z = cz;
                tEntry = tStart;
                return true;
            }

            int stepX = dir.x > 0.0 ? 1 : dir.x < 0.0 ? -1 : 0;
            int stepY = dir.y > 0.0 ? 1 : dir.y < 0.0 ? -1 : 0;
            int stepZ = dir.z > 0.0 ? 1 : dir.z < 0.0 ? -1 : 0;

            double tMaxX = stepX == 0 ? double.PositiveInfinity : ((stepX > 0 ? cx + 1 : cx) - start.x) / dir.x;
            double tMaxY = stepY == 0 ? double.PositiveInfinity : ((stepY > 0 ? cy + 1 : cy) - start.y) / dir.y;
            double tMaxZ = stepZ == 0 ? double.PositiveInfinity : ((stepZ > 0 ? cz + 1 : cz) - start.z) / dir.z;
            double tDeltaX = stepX == 0 ? double.PositiveInfinity : Math.Abs(1.0 / dir.x);
            double tDeltaY = stepY == 0 ? double.PositiveInfinity : Math.Abs(1.0 / dir.y);
            double tDeltaZ = stepZ == 0 ? double.PositiveInfinity : Math.Abs(1.0 / dir.z);
            if (double.IsInfinity(tMaxX) && double.IsInfinity(tMaxY) && double.IsInfinity(tMaxZ))
                return false;   // 零长度线段

            // 上界：裁剪后的出口（t1）与线段终点（1.0）
            double tLimit = Math.Min(t1, 1.0)
                + 1e-9;   // ε：允许正好落在出口边界上的最后一格被检查（不会越界，InRange 兜底）
            while (true)
            {
                double tNext;
                if (tMaxX <= tMaxY && tMaxX <= tMaxZ)
                {
                    cx += stepX;
                    tNext = tMaxX;
                    tMaxX += tDeltaX;
                }
                else if (tMaxY <= tMaxZ)
                {
                    cy += stepY;
                    tNext = tMaxY;
                    tMaxY += tDeltaY;
                }
                else
                {
                    cz += stepZ;
                    tNext = tMaxZ;
                    tMaxZ += tDeltaZ;
                }

                if (tNext > tLimit) return false;
                if (!grid.InRange(cx, cy, cz)) return false;
                if (grid.IsSolid(cx, cy, cz))
                {
                    x = cx; y = cy; z = cz;
                    tEntry = Math.Max(0.0, tNext);
                    return true;
                }
            }
        }

        private static bool ClipAxis(double origin, double dir, int size, ref double t0, ref double t1)
        {
            if (Math.Abs(dir) < 1e-12)
                return origin >= 0.0 && origin <= size;

            double ta = (0.0 - origin) / dir;
            double tb = (size - origin) / dir;
            if (ta > tb)
            {
                double tmp = ta;
                ta = tb;
                tb = tmp;
            }
            if (ta > t0) t0 = ta;
            if (tb < t1) t1 = tb;
            return t0 <= t1;
        }

        private static int CellOf(double value, int size)
        {
            int c = (int)Math.Floor(value);
            if (c < 0) c = 0;
            if (c >= size) c = size - 1;
            return c;
        }
    }
}
