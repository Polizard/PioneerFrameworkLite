using System;

namespace PioneerFramework
{
    /// <summary>
    /// 体素×体素窄相（单网格 + 相交区裁剪 + **就地聚类**，§8.2）。
    ///
    /// 流程：
    ///   1) B 的 8 角 → A 系 AABB，与 A 求交
    ///   2) 只遍历交集覆盖的瓦片（8×8×1）
    ///   3) 逐格 8 邻格判定（矩阵变换，不用四元数旋转）
    ///   4) **命中时就地按「8 m 聚类格 + 法向档」保留最深的一个**——与
    ///      `VoxelContactCluster` 的规则完全一致，只是省掉了候选 List
    ///   5) 对保留项做单趟 top-K 插入
    ///
    /// 物理等价性：聚类规则是"每格每档留最深"，与先收集全部再聚类结果相同；
    /// 唯一区别是判定过程没有中间副本。
    /// </summary>
    public static class VoxelGridCollision
    {
        private const double ClusterCell = 8.0;
        private const int MaxOut = 8;
        /// <summary>1 m 格对可能接触的最大位移（盒 1 m + 建表膨胀余量，取保守值）。</summary>
        private const double MaxOffset = 1.4;

        /// <summary>
        /// 邻格剪枝阈值：A 格中心在 B 格内的分数偏移 f，只有 f ≤ ε 时
        /// 该轴上的 −1 邻格才可能命中（位移 1+f ≤ 1+ε）。取 0.45 覆盖到 ~17° 的表膨胀。
        /// </summary>
        private const double Eps = 0.45;

        /// <summary>「对齐」判据：相对旋转 ≤ 2°（位并行快路径的必要条件）。</summary>
        private static readonly double AlignTrace = 1.0 + 2.0 * Math.Cos(2.0 * Math.PI / 180.0);

        /// <summary>探针：累计调用次数与其中"对齐"的次数（位并行适用面）。</summary>
        public static int ProbeCalls, ProbeAligned;
        public static void ResetProbe() { ProbeCalls = 0; ProbeAligned = 0; }

        // 就地聚类的暂存（静态复用 + epoch，避免每次分配）
        private static double[] _bestDepth = new double[4096];
        private static double[] _bestPx = new double[4096];
        private static double[] _bestPy = new double[4096];
        private static double[] _bestPz = new double[4096];
        private static double[] _bestNx = new double[4096];
        private static double[] _bestNy = new double[4096];
        private static double[] _bestNz = new double[4096];
        private static int[] _stamp = new int[4096];
        private static int[] _keys = new int[4096];
        private static int _epoch;

        public static int Resolve(
            VoxelGrid a, DVector3 posA, DQuaternion rotA,
            VoxelGrid b, DVector3 posB, DQuaternion rotB,
            VoxelTableAsset table,
            Span<CollisionContactPoint> contacts, int maxOut = 8)
        {
            if (a == null || b == null || table == null) return 0;
            if (maxOut <= 0 || contacts.Length == 0) return 0;
            if (maxOut > contacts.Length) maxOut = contacts.Length;
            if (maxOut > MaxOut) maxOut = MaxOut;

            var invA = DQuaternion.Inverse(rotA);
            var relRot = invA * rotB;
            var tB = DVector3.Rotate(posB - posA, invA);
            int bucket = VoxelRotationBucket.BucketOf(ToMatrix(relRot), out _);

            var invB = DQuaternion.Inverse(rotB);
            var rc = Matrix9(invB * rotA);          // A 格 → B 系
            var tc = DVector3.Rotate(posA - posB, invB);
            var rm = Matrix9(relRot);               // B 格 → A 系

            // 探针：对齐比例（位并行只在"相对旋转 ≈ 0"时可用）
            ProbeCalls++;
            if (rm[0] + rm[4] + rm[8] >= AlignTrace) ProbeAligned++;

            if (!OverlapBox(a, b, rm, tB, out int tx0, out int tx1, out int ty0, out int ty1,
                            out int tz0, out int tz1,
                            out double ox0, out double oy0, out double oz0,
                            out double ox1, out double oy1, out double oz1,
                            out double bMinX, out double bMinY, out double bMinZ,
                            out double bMaxX, out double bMaxY, out double bMaxZ))
                return 0;

            _ = ox0; _ = oy0; _ = oz0;
            _ = bMinX; _ = bMinY; _ = bMinZ; _ = bMaxX; _ = bMaxY; _ = bMaxZ;

            // 聚类网格：按**交集的实际三维尺寸**分配（8 m 一格），不能用某一边的瓦片数去估
            int cx0 = (int)Math.Floor(ox0 / ClusterCell);
            int cy0 = (int)Math.Floor(oy0 / ClusterCell);
            int cz0 = (int)Math.Floor(oz0 / ClusterCell);
            int sizeX = Math.Max(1, (int)Math.Floor(ox1 / ClusterCell) - cx0 + 1);
            int sizeY = Math.Max(1, (int)Math.Floor(oy1 / ClusterCell) - cy0 + 1);
            int sizeZ = Math.Max(1, (int)Math.Floor(oz1 / ClusterCell) - cz0 + 1);
            int need = sizeX * sizeY * sizeZ * 2;
            EnsureCapacity(need);

            int epoch = ++_epoch;
            int nk = 0;

            int nx = a.Nx, ny = a.Ny;
            int tn = a.TileN;
            var tileStart = a.TileStart;
            var tileItems = a.TileItems;

            // 候选格暂存：必须**在循环外**分配。stackalloc 在方法返回前不释放，
            // 写进逐格循环会按 32 B/格 累积（35,840 格 ≈ 3.4 MB）→ 栈溢出崩溃。
            // 每轴最多 3 格 ⇒ 27 个候选。
            Span<int> cxs = stackalloc int[27];
            Span<int> cys = stackalloc int[27];
            Span<int> czs = stackalloc int[27];

            for (int tz = tz0; tz <= tz1; tz++)
                for (int ty = ty0; ty <= ty1; ty++)
                    for (int tx = tx0; tx <= tx1; tx++)
                    {
                        int t = tz * tn * tn + ty * tn + tx;
                        int lo = tileStart[t], hi = tileStart[t + 1];
                        if (lo == hi) continue;

                        for (int q = lo; q < hi; q++)
                        {
                            int idx = tileItems[q];
                            int az = idx / (nx * ny);
                            int r2 = idx % (nx * ny);
                            int ay = r2 / nx, ax = r2 % nx;

                            double axc = ax + 0.5, ayc = ay + 0.5, azc = az + 0.5;

                            double pbx = rc[0] * axc + rc[1] * ayc + rc[2] * azc + tc.x;
                            double pby = rc[3] * axc + rc[4] * ayc + rc[5] * azc + tc.y;
                            double pbz = rc[6] * axc + rc[7] * ayc + rc[8] * azc + tc.z;

                            // 格级早退：用 **B 自己的盒子（OBB）**，比 A 系 AABB 紧；
                            // pb 本来就要算，所以这次早退不额外收费。
                            if (pbx < -MaxOffset || pbx > b.Nx + MaxOffset) continue;
                            if (pby < -MaxOffset || pby > b.Ny + MaxOffset) continue;
                            if (pbz < -MaxOffset || pbz > b.Nz + MaxOffset) continue;

                            int bx = (int)Math.Floor(pbx), by = (int)Math.Floor(pby), bz = (int)Math.Floor(pbz);

                            // 候选 B 格：中心距 |pb − (b+0.5)| ≤ 1+ε
                            //   ⇒ b ∈ [pb − 1.5 − ε, pb + 0.5 + ε]（每轴 2–3 格）
                            // 注意：不能只用 {floor-1, floor}；f ≥ 0.5 时真正接触的是 floor+1。
                            int loX = Math.Max(0, (int)Math.Ceiling(pbx - 1.5 - Eps));
                            int hiX = Math.Min(b.Nx - 1, (int)Math.Floor(pbx + 0.5 + Eps));
                            int loY = Math.Max(0, (int)Math.Ceiling(pby - 1.5 - Eps));
                            int hiY = Math.Min(b.Ny - 1, (int)Math.Floor(pby + 0.5 + Eps));
                            int loZ = Math.Max(0, (int)Math.Ceiling(pbz - 1.5 - Eps));
                            int hiZ = Math.Min(b.Nz - 1, (int)Math.Floor(pbz + 0.5 + Eps));
                            if (loX > hiX || loY > hiY || loZ > hiZ) continue;

                            int nc = 0;
                            for (int cz = loZ; cz <= hiZ; cz++)
                                for (int cy = loY; cy <= hiY; cy++)
                                    for (int cx = loX; cx <= hiX; cx++)
                                    {
                                        if (!b.IsSolid(cx, cy, cz)) continue;
                                        cxs[nc] = cx; cys[nc] = cy; czs[nc] = cz;
                                        nc++;
                                    }

                            if (nc == 0) continue;

                            // 基址：包住该点的那一格的格心在 A 系的位置（只在该格有候选时才算）
                            double c0x = bx + 0.5, c0y = by + 0.5, c0z = bz + 0.5;
                            double baseX = rm[0] * c0x + rm[1] * c0y + rm[2] * c0z + tB.x;
                            double baseY = rm[3] * c0x + rm[4] * c0y + rm[5] * c0z + tB.y;
                            double baseZ = rm[6] * c0x + rm[7] * c0y + rm[8] * c0z + tB.z;

                            for (int k = 0; k < nc; k++)
                            {
                                int cx = cxs[k], cy = cys[k], cz = czs[k];

                                // 邻格位移 = 基址 + R·d（d ∈ {-1,0} 每轴 ⇒ 3 乘，不是 9 乘）
                                double dx2 = cx - bx, dy2 = cy - by, dz2 = cz - bz;
                                double pax = baseX + dx2 * rm[0] + dy2 * rm[1] + dz2 * rm[2];
                                double pay = baseY + dx2 * rm[3] + dy2 * rm[4] + dz2 * rm[5];
                                double paz = baseZ + dx2 * rm[6] + dy2 * rm[7] + dz2 * rm[8];

                                double ddx = axc - pax, ddy = ayc - pay, ddz = azc - paz;

                                if (!table.TryLookupMeters(bucket, ddx, ddy, ddz, out bool hit) || !hit) continue;

                                double depth = 1.0 - Math.Max(Math.Abs(ddx), Math.Max(Math.Abs(ddy), Math.Abs(ddz)));
                                if (depth <= 0) continue;

                                double px = (axc + pax) * 0.5, py = (ayc + pay) * 0.5, pz = (azc + paz) * 0.5;
                                double nX = ddx, nY = ddy, nZ = ddz;

                                // 聚类键：8 m 格 + 法向档（ny 符号，与 VoxelContactCluster 同规则）
                                int gx = (int)Math.Floor(px / ClusterCell) - cx0;
                                int gy = (int)Math.Floor(py / ClusterCell) - cy0;
                                int gz = (int)Math.Floor(pz / ClusterCell) - cz0;
                                if ((uint)gx >= (uint)sizeX || (uint)gy >= (uint)sizeY || (uint)gz >= (uint)sizeZ) continue;
                                int bin = (nY >= 0) ? 0 : 1;
                                int key = ((gz * sizeY + gy) * sizeX + gx) * 2 + bin;
                                if ((uint)key >= (uint)_bestDepth.Length) continue;

                                if (_stamp[key] != epoch)
                                {
                                    _stamp[key] = epoch;
                                    _bestDepth[key] = depth;
                                    _bestPx[key] = px; _bestPy[key] = py; _bestPz[key] = pz;
                                    _bestNx[key] = nX; _bestNy[key] = nY; _bestNz[key] = nZ;
                                    _keys[nk++] = key;
                                }
                                else if (depth > _bestDepth[key])
                                {
                                    _bestDepth[key] = depth;
                                    _bestPx[key] = px; _bestPy[key] = py; _bestPz[key] = pz;
                                    _bestNx[key] = nX; _bestNy[key] = nY; _bestNz[key] = nZ;
                                }
                            }
                        }
                    }

            if (nk == 0) return 0;

            // 单趟 top-K（深度降序，同深度按 key 升序 ⇒ 确定性）
            Span<int> chosen = stackalloc int[MaxOut];
            Span<double> chosenDepth = stackalloc double[MaxOut];
            int count = 0;
            for (int k = 0; k < nk; k++)
            {
                int key = _keys[k];
                double d = _bestDepth[key];
                int pos = count;
                while (pos > 0 && (chosenDepth[pos - 1] < d || (chosenDepth[pos - 1] == d && chosen[pos - 1] > key)))
                    pos--;
                if (pos >= maxOut) continue;
                int end = count < maxOut - 1 ? count : maxOut - 1;
                for (int j = end; j > pos; j--) { chosenDepth[j] = chosenDepth[j - 1]; chosen[j] = chosen[j - 1]; }
                chosenDepth[pos] = d;
                chosen[pos] = key;
                if (count < maxOut) count++;
            }

            for (int i = 0; i < count; i++)
            {
                int key = chosen[i];
                contacts[i] = new CollisionContactPoint
                {
                    Point = new DVector3(_bestPx[key], _bestPy[key], _bestPz[key]),
                    Normal = DominantAxis(_bestNx[key], _bestNy[key], _bestNz[key]),
                    Penetration = _bestDepth[key],
                };
            }
            return count;
        }

        private static void EnsureCapacity(int need)
        {
            if (_bestDepth.Length >= need) return;
            int n = _bestDepth.Length;
            while (n < need) n *= 2;
            _bestDepth = new double[n]; _bestPx = new double[n]; _bestPy = new double[n]; _bestPz = new double[n];
            _bestNx = new double[n]; _bestNy = new double[n]; _bestNz = new double[n];
            _stamp = new int[n]; _keys = new int[n];
        }

        /// <summary>求 B 在 A 系的 AABB 与 A 的交集，返回瓦片区间、交集左下角与 B 的 AABB。</summary>
        private static bool OverlapBox(VoxelGrid a, VoxelGrid b, double[] rm, DVector3 tB,
            out int tx0, out int tx1, out int ty0, out int ty1, out int tz0, out int tz1,
            out double ox0, out double oy0, out double oz0,
            out double ox1, out double oy1, out double oz1,
            out double bMinX, out double bMinY, out double bMinZ,
            out double bMaxX, out double bMaxY, out double bMaxZ)
        {
            double minx = double.MaxValue, miny = double.MaxValue, minz = double.MaxValue;
            double maxx = double.MinValue, maxy = double.MinValue, maxz = double.MinValue;

            for (int i = 0; i < 8; i++)
            {
                double px = (i & 1) == 0 ? 0 : b.Nx;
                double py = (i & 2) == 0 ? 0 : b.Ny;
                double pz = (i & 4) == 0 ? 0 : b.Nz;
                double x = rm[0] * px + rm[1] * py + rm[2] * pz + tB.x;
                double y = rm[3] * px + rm[4] * py + rm[5] * pz + tB.y;
                double z = rm[6] * px + rm[7] * py + rm[8] * pz + tB.z;
                if (x < minx) minx = x; if (x > maxx) maxx = x;
                if (y < miny) miny = y; if (y > maxy) maxy = y;
                if (z < minz) minz = z; if (z > maxz) maxz = z;
            }

            bMinX = minx; bMinY = miny; bMinZ = minz;
            bMaxX = maxx; bMaxY = maxy; bMaxZ = maxz;

            ox0 = Math.Max(0, minx - 1);
            ox1 = Math.Min(a.Nx, maxx + 1);
            oy0 = Math.Max(0, miny - 1);
            oy1 = Math.Min(a.Ny, maxy + 1);
            oz0 = Math.Max(0, minz - 1);
            oz1 = Math.Min(a.Nz, maxz + 1);

            tx0 = tx1 = ty0 = ty1 = tz0 = tz1 = -1;
            if (ox0 > ox1 || oy0 > oy1 || oz0 > oz1) return false;

            int tn = a.TileN;
            tx0 = Math.Max(0, (int)Math.Floor(ox0 / 8));
            tx1 = Math.Min(tn - 1, (int)Math.Floor(ox1 / 8));
            ty0 = Math.Max(0, (int)Math.Floor(oy0 / 8));
            ty1 = Math.Min(tn - 1, (int)Math.Floor(oy1 / 8));
            tz0 = Math.Max(0, (int)Math.Floor(oz0));
            tz1 = Math.Min(a.Nz - 1, (int)Math.Floor(oz1));
            return tx0 <= tx1 && ty0 <= ty1 && tz0 <= tz1;
        }

        private static DVector3 DominantAxis(double x, double y, double z)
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

        private static double[,] ToMatrix(DQuaternion q)
        {
            var m = Matrix9(q);
            return new double[3, 3] { { m[0], m[1], m[2] }, { m[3], m[4], m[5] }, { m[6], m[7], m[8] } };
        }
    }
}
