using System;

namespace PioneerFramework
{
    /// <summary>
    /// 盒对盒窄相：两个**体素合并盒集合**之间的碰撞（15 轴 SAT）。
    ///
    /// 宽相：用 A 的**三维空间索引**（8 m 格 + 大盒表，随盒集缓存）按 B 盒的 AABB 取候选；
    /// 窄相：AABB 预筛 + 15 轴 SAT + 四点流形（A 面 4 角 → 钳进 B → 钳回 A）。
    /// </summary>
    public static class VoxelBoxCollision
    {
        /// <summary>最多输出的接触点数。</summary>
        public const int MaxContacts = 8;

        /// <summary>接触点去重半径（m）：同一个接触斑只留一个点。</summary>
        private const double SpreadMin = 2.0;

        // 候选索引暂存（静态复用）
        private static int[] _cand = new int[1024];
        private static int[] _stamp = new int[1024];
        private static int _epoch;

        public static int Resolve(
            VoxelBoxSet a, DVector3 posA, DQuaternion rotA,
            VoxelBoxSet b, DVector3 posB, DQuaternion rotB,
            Span<CollisionContactPoint> outp, int maxOut = MaxContacts)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0) return 0;
            if (maxOut <= 0 || outp.Length == 0) return 0;
            if (maxOut > outp.Length) maxOut = outp.Length;
            if (maxOut > MaxContacts) maxOut = MaxContacts;

            var invA = DQuaternion.Inverse(rotA);
            var relRot = invA * rotB;
            var tB = DVector3.Rotate(posB - posA, invA);
            var R = Matrix9(relRot);                 // B 系 → A 系

            int nb = b.Count;
            a.EnsureIndex();
            EnsureCapacity(a.Count);

            // B 盒在 A 系的中心与 AABB 半长
            var bcx = new double[nb]; var bcy = new double[nb]; var bcz = new double[nb];
            var bhx = new double[nb]; var bhy = new double[nb]; var bhz = new double[nb];

            for (int i = 0; i < nb; i++)
            {
                var bx = b.Boxes[i];
                double cx = bx.Cx, cy = bx.Cy, cz = bx.Cz;
                bcx[i] = R[0] * cx + R[1] * cy + R[2] * cz + tB.x;
                bcy[i] = R[3] * cx + R[4] * cy + R[5] * cz + tB.y;
                bcz[i] = R[6] * cx + R[7] * cy + R[8] * cz + tB.z;
                bhx[i] = Math.Abs(R[0]) * bx.Hx + Math.Abs(R[1]) * bx.Hy + Math.Abs(R[2]) * bx.Hz;
                bhy[i] = Math.Abs(R[3]) * bx.Hx + Math.Abs(R[4]) * bx.Hy + Math.Abs(R[5]) * bx.Hz;
                bhz[i] = Math.Abs(R[6]) * bx.Hx + Math.Abs(R[7]) * bx.Hy + Math.Abs(R[8]) * bx.Hz;
            }

            // B 的三条轴（A 系）
            double b0x = R[0], b0y = R[3], b0z = R[6];
            double b1x = R[1], b1y = R[4], b1z = R[7];
            double b2x = R[2], b2y = R[5], b2z = R[8];

            Span<double> depth = stackalloc double[MaxContacts];
            Span<double> px = stackalloc double[MaxContacts];
            Span<double> py = stackalloc double[MaxContacts];
            Span<double> pz = stackalloc double[MaxContacts];
            Span<double> nx = stackalloc double[MaxContacts];
            Span<double> ny = stackalloc double[MaxContacts];
            Span<double> nz = stackalloc double[MaxContacts];
            int chosen = 0;

            for (int j = 0; j < nb; j++)
            {
                // 每个 B 盒单独一轮候选（戳记必须按 B 盒重置）
                int epoch = ++_epoch;
                int nc = 0;

                double qloX = bcx[j] - bhx[j], qhiX = bcx[j] + bhx[j];
                double qloY = bcy[j] - bhy[j], qhiY = bcy[j] + bhy[j];
                double qloZ = bcz[j] - bhz[j], qhiZ = bcz[j] + bhz[j];

                a.GetRange(qloX, qloY, qloZ, qhiX, qhiY, qhiZ,
                           out int cx0, out int cx1, out int cy0, out int cy1, out int cz0, out int cz1);

                for (int cz = cz0; cz <= cz1; cz++)
                    for (int cy = cy0; cy <= cy1; cy++)
                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            int cell = a.CellIndex(cx, cy, cz);
                            int lo = a.CellStart[cell], hi = a.CellStart[cell + 1];
                            for (int k = lo; k < hi; k++)
                            {
                                int i = a.CellItems[k];
                                if (_stamp[i] == epoch) continue;
                                _stamp[i] = epoch;
                                _cand[nc++] = i;
                            }
                        }

                for (int k = 0; k < a.LargeBoxes.Length; k++)
                {
                    int i = a.LargeBoxes[k];
                    if (_stamp[i] == epoch) continue;
                    _stamp[i] = epoch;
                    _cand[nc++] = i;
                }

                for (int q = 0; q < nc; q++)
                {
                    int i = _cand[q];
                    var ab = a.Boxes[i];
                    double ahx = ab.Hx, ahy = ab.Hy, ahz = ab.Hz;
                    double acx = ab.Cx, acy = ab.Cy, acz = ab.Cz;

                    double dx = bcx[j] - acx, dy = bcy[j] - acy, dz = bcz[j] - acz;
                    double rx = ahx + bhx[j], ry = ahy + bhy[j], rz = ahz + bhz[j];
                    if (Math.Abs(dx) > rx || Math.Abs(dy) > ry || Math.Abs(dz) > rz) continue;

                    if (!Sat(ahx, ahy, ahz, bhx[j], bhy[j], bhz[j],
                             b0x, b0y, b0z, b1x, b1y, b1z, b2x, b2y, b2z,
                             dx, dy, dz, out double d, out double ax, out double ay, out double az))
                        continue;

                    double loX = Math.Max(ab.MinX, bcx[j] - bhx[j]), hiX = Math.Min(ab.MaxX, bcx[j] + bhx[j]);
                    double loY = Math.Max(ab.MinY, bcy[j] - bhy[j]), hiY = Math.Min(ab.MaxY, bcy[j] + bhy[j]);
                    double loZ = Math.Max(ab.MinZ, bcz[j] - bhz[j]), hiZ = Math.Min(ab.MaxZ, bcz[j] + bhz[j]);
                    if (loX > hiX || loY > hiY || loZ > hiZ) continue;

                    double sgn = (ax * dx + ay * dy + az * dz) >= 0 ? 1.0 : -1.0;
                    double nX = ax * sgn, nY = ay * sgn, nZ = az * sgn;

                    double anx = Math.Abs(nX), any = Math.Abs(nY), anz = Math.Abs(nZ);
                    int major = anx >= any && anx >= anz ? 0 : (any >= anz ? 1 : 2);

                    for (int q4 = 0; q4 < 4; q4++)
                    {
                        double px1, py1, pz1;
                        if (major == 0)
                        {
                            px1 = (loX + hiX) * 0.5;
                            py1 = (q4 & 1) == 0 ? loY : hiY;
                            pz1 = (q4 & 2) == 0 ? loZ : hiZ;
                        }
                        else if (major == 1)
                        {
                            py1 = (loY + hiY) * 0.5;
                            px1 = (q4 & 1) == 0 ? loX : hiX;
                            pz1 = (q4 & 2) == 0 ? loZ : hiZ;
                        }
                        else
                        {
                            pz1 = (loZ + hiZ) * 0.5;
                            px1 = (q4 & 1) == 0 ? loX : hiX;
                            py1 = (q4 & 2) == 0 ? loY : hiY;
                        }

                        // 钳进 B（B 系局部）
                        double qx2 = px1 - bcx[j], qy2 = py1 - bcy[j], qz2 = pz1 - bcz[j];
                        double l0 = qx2 * b0x + qy2 * b0y + qz2 * b0z;
                        double l1 = qx2 * b1x + qy2 * b1y + qz2 * b1z;
                        double l2 = qx2 * b2x + qy2 * b2y + qz2 * b2z;
                        l0 = Math.Clamp(l0, -bhx[j], bhx[j]);
                        l1 = Math.Clamp(l1, -bhy[j], bhy[j]);
                        l2 = Math.Clamp(l2, -bhz[j], bhz[j]);
                        double fx = bcx[j] + b0x * l0 + b1x * l1 + b2x * l2;
                        double fy = bcy[j] + b0y * l0 + b1y * l1 + b2y * l2;
                        double fz = bcz[j] + b0z * l0 + b1z * l1 + b2z * l2;

                        // 再钳回 A
                        fx = Math.Clamp(fx, ab.MinX, ab.MaxX);
                        fy = Math.Clamp(fy, ab.MinY, ab.MaxY);
                        fz = Math.Clamp(fz, ab.MinZ, ab.MaxZ);

                        AddPoint(depth, px, py, pz, nx, ny, nz, ref chosen, maxOut,
                                 d, fx, fy, fz, nX, nY, nZ);
                    }
                }
            }

            for (int k = 0; k < chosen; k++)
            {
                outp[k] = new CollisionContactPoint
                {
                    Point = new DVector3(px[k], py[k], pz[k]),
                    Normal = Dominant(nx[k], ny[k], nz[k]),
                    Penetration = depth[k],
                };
            }
            return chosen;
        }

        private static void EnsureCapacity(int na)
        {
            if (_stamp.Length < na)
            {
                int n = _stamp.Length;
                while (n < na) n *= 2;
                _stamp = new int[n];
                _cand = new int[n];
            }
        }

        /// <summary>插入一个接触点：与已有点保持间距，按深度降序取前 maxOut 个。</summary>
        private static void AddPoint(
            Span<double> depth, Span<double> px, Span<double> py, Span<double> pz,
            Span<double> nx, Span<double> ny, Span<double> nz,
            ref int chosen, int maxOut,
            double d, double cxp, double cyp, double czp,
            double nX, double nY, double nZ)
        {
            for (int k = 0; k < chosen; k++)
            {
                double ex = px[k] - cxp, ey = py[k] - cyp, ez = pz[k] - czp;
                if (ex * ex + ey * ey + ez * ez < SpreadMin * SpreadMin) return;
            }

            int pos = chosen;
            while (pos > 0 && depth[pos - 1] < d) pos--;
            if (pos >= maxOut) return;

            int end = chosen < maxOut - 1 ? chosen : maxOut - 1;
            for (int k = end; k > pos; k--)
            {
                depth[k] = depth[k - 1]; px[k] = px[k - 1]; py[k] = py[k - 1]; pz[k] = pz[k - 1];
                nx[k] = nx[k - 1]; ny[k] = ny[k - 1]; nz[k] = nz[k - 1];
            }
            depth[pos] = d; px[pos] = cxp; py[pos] = cyp; pz[pos] = czp;
            nx[pos] = nX; ny[pos] = nY; nz[pos] = nZ;
            if (chosen < maxOut) chosen++;
        }

        /// <summary>15 轴 SAT；返回是否相交，并给出最小穿透轴与深度。</summary>
        private static bool Sat(
            double ahx, double ahy, double ahz,
            double bhx, double bhy, double bhz,
            double b0x, double b0y, double b0z,
            double b1x, double b1y, double b1z,
            double b2x, double b2y, double b2z,
            double dx, double dy, double dz,
            out double depth, out double nx, out double ny, out double nz)
        {
            double best = double.MaxValue, bnx = 0, bny = 0, bnz = 0;

            if (!Axis(1, 0, 0)) { depth = 0; nx = ny = nz = 0; return false; }
            if (!Axis(0, 1, 0)) { depth = 0; nx = ny = nz = 0; return false; }
            if (!Axis(0, 0, 1)) { depth = 0; nx = ny = nz = 0; return false; }
            if (!Axis(b0x, b0y, b0z)) { depth = 0; nx = ny = nz = 0; return false; }
            if (!Axis(b1x, b1y, b1z)) { depth = 0; nx = ny = nz = 0; return false; }
            if (!Axis(b2x, b2y, b2z)) { depth = 0; nx = ny = nz = 0; return false; }

            for (int a = 0; a < 3; a++)
                for (int c = 0; c < 3; c++)
                {
                    double ax1 = a == 0 ? 1 : 0, ay1 = a == 1 ? 1 : 0, az1 = a == 2 ? 1 : 0;
                    double bx1 = c == 0 ? b0x : c == 1 ? b1x : b2x;
                    double by1 = c == 0 ? b0y : c == 1 ? b1y : b2y;
                    double bz1 = c == 0 ? b0z : c == 1 ? b1z : b2z;
                    double cx = ay1 * bz1 - az1 * by1;
                    double cy = az1 * bx1 - ax1 * bz1;
                    double cz = ax1 * by1 - ay1 * bx1;
                    double len = Math.Sqrt(cx * cx + cy * cy + cz * cz);
                    if (len < 1e-9) continue;
                    if (!Axis(cx / len, cy / len, cz / len)) { depth = 0; nx = ny = nz = 0; return false; }
                }

            depth = best; nx = bnx; ny = bny; nz = bnz;
            return true;

            bool Axis(double ax, double ay, double az)
            {
                double ra = ahx * Math.Abs(ax) + ahy * Math.Abs(ay) + ahz * Math.Abs(az);
                double rb = bhx * Math.Abs(b0x * ax + b0y * ay + b0z * az)
                          + bhy * Math.Abs(b1x * ax + b1y * ay + b1z * az)
                          + bhz * Math.Abs(b2x * ax + b2y * ay + b2z * az);
                double d = dx * ax + dy * ay + dz * az;
                double overlap = ra + rb - Math.Abs(d);
                if (overlap < 0) return false;
                if (overlap < best) { best = overlap; bnx = ax; bny = ay; bnz = az; }
                return true;
            }
        }

        private static DVector3 Dominant(double x, double y, double z)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            if (ax >= ay && ax >= az) return new DVector3(x >= 0 ? 1 : -1, 0, 0);
            if (ay >= az) return new DVector3(0, y >= 0 ? 1 : -1, 0);
            return new DVector3(0, 0, z >= 0 ? 1 : -1);
        }

        private static double[] Matrix9(DQuaternion q)
        {
            double x = q.x, y = q.y, z = q.z, w = q.w;
            double xx = x * x, yy = y * y, zz = z * z;
            double xy = x * y, xz = x * z, yz = y * z;
            double wx = w * x, wy = w * y, wz = w * z;
            return new[]
            {
                1 - 2 * (yy + zz), 2 * (xy - wz),     2 * (xz + wy),
                2 * (xy + wz),     1 - 2 * (xx + zz), 2 * (yz - wx),
                2 * (xz - wy),     2 * (yz + wx),     1 - 2 * (xx + yy),
            };
        }
    }
}
