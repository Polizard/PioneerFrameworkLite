using System;

namespace PioneerFramework
{
    /// <summary>
    /// 体素×Box 窄相（单网格版，§8.2）：Box 的 AABB → 范围内实心格 → 15 轴 SAT → 聚类。
    ///
    /// 参数都在**世界系**；内部把 Box 变换到体素体的局部系再判定。
    /// 边界：不查表（交叉对不查表）；法向/深度来自精确 SAT。
    /// </summary>
    public static class VoxelGridBoxQuery
    {
        public static int Resolve(
            VoxelGrid grid, DVector3 gridPos, DQuaternion gridRot,
            DVector3 boxCenter, DQuaternion boxRot, DVector3 boxHalf,
            Span<CollisionContactPoint> contacts, int maxOut = 8)
        {
            if (grid == null) return 0;
            if (maxOut <= 0 || contacts.Length == 0) return 0;
            if (maxOut > contacts.Length) maxOut = contacts.Length;
            if (maxOut > 8) maxOut = 8;

            var invRot = DQuaternion.Inverse(gridRot);
            var c = DVector3.Rotate(boxCenter - gridPos, invRot);      // Box 中心（体素体系）
            var relRot = invRot * boxRot;                              // Box 朝向（体素体系）
            double[,] m = ToMatrix(relRot);

            double ex = Math.Abs(m[0, 0]) * boxHalf.x + Math.Abs(m[0, 1]) * boxHalf.y + Math.Abs(m[0, 2]) * boxHalf.z;
            double ey = Math.Abs(m[1, 0]) * boxHalf.x + Math.Abs(m[1, 1]) * boxHalf.y + Math.Abs(m[1, 2]) * boxHalf.z;
            double ez = Math.Abs(m[2, 0]) * boxHalf.x + Math.Abs(m[2, 1]) * boxHalf.y + Math.Abs(m[2, 2]) * boxHalf.z;

            int x0 = Math.Max(0, (int)Math.Floor(c.x - ex)), x1 = Math.Min(grid.Nx - 1, (int)Math.Floor(c.x + ex));
            int y0 = Math.Max(0, (int)Math.Floor(c.y - ey)), y1 = Math.Min(grid.Ny - 1, (int)Math.Floor(c.y + ey));
            int z0 = Math.Max(0, (int)Math.Floor(c.z - ez)), z1 = Math.Min(grid.Nz - 1, (int)Math.Floor(c.z + ez));
            if (x0 > x1 || y0 > y1 || z0 > z1) return 0;

            Span<CollisionContactPoint> tmp = stackalloc CollisionContactPoint[64];
            int nt = 0;
            var cellHalf = new DVector3(0.5, 0.5, 0.5);
            var normal = DVector3.zero;
            double depth;

            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        if (!grid.IsSolid(x, y, z)) continue;
                        var cellCenter = new DVector3(x + 0.5, y + 0.5, z + 0.5);
                        var d = c - cellCenter;
                        if (!Sat(m, d, cellHalf, boxHalf, out depth, out var n)) continue;
                        if (nt < tmp.Length) tmp[nt++] = new CollisionContactPoint
                        {
                            Point = cellCenter + n * 0.5,
                            Normal = n,
                            Penetration = depth
                        };
                    }

            if (nt == 0) return 0;

            var span = new CollisionContactPoint[nt];
            for (int i = 0; i < nt; i++) span[i] = tmp[i];
            return VoxelContactCluster.Cluster(span, contacts, new DVector3(0, 0, 0), 8.0, maxOut);
        }

        /// <summary>15 轴 SAT：A = 轴对齐格（half ha），B = 旋转盒（m, half hb），中心差 d。</summary>
        private static bool Sat(double[,] m, DVector3 d, DVector3 ha, DVector3 hb, out double depth, out DVector3 normal)
        {
            depth = 0;
            normal = new DVector3(0, 0, 1);
            var b0 = new DVector3(m[0, 0], m[1, 0], m[2, 0]);
            var b1 = new DVector3(m[0, 1], m[1, 1], m[2, 1]);
            var b2 = new DVector3(m[0, 2], m[1, 2], m[2, 2]);

            double best = double.MaxValue;
            DVector3 bestAxis = normal;

            bool Test(DVector3 a)
            {
                double ra = ha.x * Math.Abs(a.x) + ha.y * Math.Abs(a.y) + ha.z * Math.Abs(a.z);
                double rb = hb.x * Math.Abs(Dot(b0, a)) + hb.y * Math.Abs(Dot(b1, a)) + hb.z * Math.Abs(Dot(b2, a));
                double dist = Dot(d, a);
                double ov = ra + rb - Math.Abs(dist);
                if (ov <= 0) return false;
                if (ov < best) { best = ov; bestAxis = dist >= 0 ? a * -1.0 : a; }
                return true;
            }

            var ex = new DVector3(1, 0, 0);
            var ey = new DVector3(0, 1, 0);
            var ez = new DVector3(0, 0, 1);
            if (!Test(ex) || !Test(ey) || !Test(ez)) return false;
            if (!Test(b0) || !Test(b1) || !Test(b2)) return false;

            var axes = new[] { ex, ey, ez, b0, b1, b2 };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    var cr = Cross(axes[i], axes[3 + j]);
                    double len = Math.Sqrt(Dot(cr, cr));
                    if (len < 1e-9) continue;
                    if (!Test(cr * (1.0 / len))) return false;
                }

            depth = best;
            normal = bestAxis;
            return true;
        }

        private static double Dot(DVector3 a, DVector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        private static DVector3 Cross(DVector3 a, DVector3 b)
            => new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        private static double[,] ToMatrix(DQuaternion q)
        {
            double x = q.x, y = q.y, z = q.z, w = q.w;
            double xx = x * x, yy = y * y, zz = z * z;
            double xy = x * y, xz = x * z, yz = y * z;
            double wx = w * x, wy = w * y, wz = w * z;
            return new double[,]
            {
                { 1 - 2 * (yy + zz), 2 * (xy - wz), 2 * (xz + wy) },
                { 2 * (xy + wz), 1 - 2 * (xx + zz), 2 * (yz - wx) },
                { 2 * (xz - wy), 2 * (yz + wx), 1 - 2 * (xx + yy) },
            };
        }
    }
}
