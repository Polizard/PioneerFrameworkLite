using System;

namespace PioneerFramework
{
    /// <summary>
    /// 旋转桶（2026-11-27 定案，**可逆**）：
    ///   任意相对旋转 R → 立方体 24 重对称下的规范代表 → (轴面, 轴格, 角度档) → 桶号。
    ///
    /// 轴用**立方体图**（6 面 × 12×12 格）而不是八面体折叠：立方体图可逆，
    /// 生成器能由桶号反推代表旋转，建表与查询用同一个映射。
    ///
    /// 桶数 = 6 × 16 × 16 × 18 = **27,648**；每桶 512 B → 13.5 MB。
    /// </summary>
    public static class VoxelRotationBucket
    {
        public const int AxisGrid = 16;
        public const int AngleBins = 18;
        public const int BucketCount = 6 * AxisGrid * AxisGrid * AngleBins;   // 27,648

        private const double MaxResidualAngle = 1.0963;   // 立方体旋转群覆盖半径 ~62.8°

        public static readonly int[][] Sym = BuildSymmetry();

        /// <summary>R → 桶号；canonical 返回规范代表（3×3）。</summary>
        public static int BucketOf(double[,] r, out double[,] canonical)
        {
            canonical = r;
            if (r == null) return 0;

            double bestTrace = double.NegativeInfinity;
            Span<double> best = stackalloc double[9];
            Span<double> cand = stackalloc double[9];
            Span<double> tmp = stackalloc double[9];

            for (int sl = 0; sl < Sym.Length; sl++)
            {
                MulSym(Sym[sl], r, tmp);
                for (int sr = 0; sr < Sym.Length; sr++)
                {
                    MulSymRight(tmp, Sym[sr], cand);
                    double tr = cand[0] + cand[4] + cand[8];
                    if (tr > bestTrace + 1e-9) { bestTrace = tr; cand.CopyTo(best); }
                    else if (Math.Abs(tr - bestTrace) <= 1e-9 && LexLess(cand, best)) cand.CopyTo(best);
                }
            }

            var m = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) m[i, j] = best[i * 3 + j];
            canonical = m;

            double cos = (m[0, 0] + m[1, 1] + m[2, 2] - 1.0) * 0.5;
            if (cos > 1.0) cos = 1.0;
            if (cos < -1.0) cos = -1.0;
            double angle = Math.Acos(cos);
            if (angle < 0.01) return 0;

            double ax = m[2, 1] - m[1, 2], ay = m[0, 2] - m[2, 0], az = m[1, 0] - m[0, 1];
            double len = Math.Sqrt(ax * ax + ay * ay + az * az);
            if (len < 1e-12) return 0;
            ax /= len; ay /= len; az /= len;

            int cell = AxisCell(ax, ay, az);
            int ab = (int)(angle / MaxResidualAngle * AngleBins);
            if (ab < 0) ab = 0;
            if (ab >= AngleBins) ab = AngleBins - 1;
            return cell * AngleBins + ab;
        }

        /// <summary>桶号 → 代表旋转（3×3）。生成器与查询共用。</summary>
        public static double[,] BucketCenter(int bucket)
        {
            if (bucket < 0) bucket = 0;
            if (bucket >= BucketCount) bucket = BucketCount - 1;
            int ab = bucket % AngleBins;
            int cell = bucket / AngleBins;
            int face = cell / (AxisGrid * AxisGrid);
            int rem = cell % (AxisGrid * AxisGrid);
            int iu = rem % AxisGrid, iv = rem / AxisGrid;

            double u = (iu + 0.5) * 2.0 / AxisGrid - 1.0;
            double v = (iv + 0.5) * 2.0 / AxisGrid - 1.0;
            double angle = (ab + 0.5) * MaxResidualAngle / AngleBins;

            double ax, ay, az;
            switch (face)
            {
                case 0: ax = 1; ay = u; az = v; break;
                case 1: ax = -1; ay = u; az = v; break;
                case 2: ax = u; ay = 1; az = v; break;
                case 3: ax = u; ay = -1; az = v; break;
                case 4: ax = u; ay = v; az = 1; break;
                default: ax = u; ay = v; az = -1; break;
            }
            double l = Math.Sqrt(ax * ax + ay * ay + az * az);
            return AxisAngle(ax / l, ay / l, az / l, angle);
        }

        private static int AxisCell(double x, double y, double z)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            int face;
            double u, v;
            if (ax >= ay && ax >= az) { face = x > 0 ? 0 : 1; u = y / ax; v = z / ax; }
            else if (ay >= az) { face = y > 0 ? 2 : 3; u = x / ay; v = z / ay; }
            else { face = z > 0 ? 4 : 5; u = x / az; v = y / az; }

            int iu = (int)((u + 1) * 0.5 * AxisGrid);
            int iv = (int)((v + 1) * 0.5 * AxisGrid);
            if (iu < 0) iu = 0; if (iu >= AxisGrid) iu = AxisGrid - 1;
            if (iv < 0) iv = 0; if (iv >= AxisGrid) iv = AxisGrid - 1;
            return face * AxisGrid * AxisGrid + iv * AxisGrid + iu;
        }

        private static double[,] AxisAngle(double x, double y, double z, double ang)
        {
            double c = Math.Cos(ang), s = Math.Sin(ang), t = 1 - c;
            return new double[,]
            {
                { t*x*x + c,     t*x*y - s*z, t*x*z + s*y },
                { t*x*y + s*z,   t*y*y + c,   t*y*z - s*x },
                { t*x*z - s*y,   t*y*z + s*x, t*z*z + c },
            };
        }

        private static bool LexLess(Span<double> a, Span<double> b)
        {
            for (int i = 0; i < 9; i++)
            {
                if (a[i] < b[i] - 1e-9) return true;
                if (a[i] > b[i] + 1e-9) return false;
            }
            return false;
        }

        private static void MulSym(int[] s, double[,] r, Span<double> dst)
        {
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    dst[i * 3 + j] = s[i * 3] * r[0, j] + s[i * 3 + 1] * r[1, j] + s[i * 3 + 2] * r[2, j];
        }

        private static void MulSymRight(Span<double> t, int[] s, Span<double> dst)
        {
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    dst[i * 3 + j] = t[i * 3] * s[j] + t[i * 3 + 1] * s[3 + j] + t[i * 3 + 2] * s[6 + j];
        }

        private static int[][] BuildSymmetry()
        {
            var list = new System.Collections.Generic.List<int[]>();
            int[][] perms =
            {
                new[] { 0, 1, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 },
                new[] { 0, 2, 1 }, new[] { 2, 1, 0 }, new[] { 1, 0, 2 },
            };
            foreach (var p in perms)
                for (int s = 0; s < 8; s++)
                {
                    var m = new int[9];
                    for (int r = 0; r < 3; r++)
                    {
                        int c = p[r];
                        m[r * 3 + c] = ((s >> c) & 1) == 0 ? 1 : -1;
                    }
                    int det = m[0] * (m[4] * m[8] - m[5] * m[7])
                            - m[1] * (m[3] * m[8] - m[5] * m[6])
                            + m[2] * (m[3] * m[7] - m[4] * m[6]);
                    if (det == 1) list.Add(m);
                }
            return list.ToArray();
        }
    }
}
