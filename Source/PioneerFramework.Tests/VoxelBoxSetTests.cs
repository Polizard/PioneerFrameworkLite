using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    public class VoxelBoxSetTests
    {
        private static bool[] Slab(int nx, int ny, int nz)
        {
            var cells = new bool[nx * ny * nz];
            for (int i = 0; i < cells.Length; i++) cells[i] = true;
            return cells;
        }

        [Fact]
        public void SolidSlabCollapsesToSingleBox()
        {
            var g = VoxelGrid.Build(Slab(8, 8, 3), 8, 8, 3);
            Assert.NotNull(g);

            var set = VoxelBoxSet.Build(g);
            Assert.Single(set.Boxes);
            var b = set.Boxes[0];
            Assert.Equal(0, b.X); Assert.Equal(0, b.Y); Assert.Equal(0, b.Z);
            Assert.Equal(8, b.SX); Assert.Equal(8, b.SY); Assert.Equal(3, b.SZ);
        }

        [Fact]
        public void FloorAndWallDecomposeIntoFewBoxes()
        {
            // 8×8 地板（z=0）+ 沿 x=0 的 4 m 高墙（z=1..4）
            int nx = 8, ny = 8, nz = 6;
            var cells = new bool[nx * ny * nz];
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    cells[(0 * ny + y) * nx + x] = true;                  // 地板
                    if (x == 0)
                        for (int z = 1; z <= 4; z++) cells[(z * ny + y) * nx + x] = true;   // 墙
                }

            var g = VoxelGrid.Build(cells, nx, ny, nz);
            Assert.NotNull(g);
            var set = VoxelBoxSet.Build(g);

            // 地板 1 个 + 墙 1 个 = 2 个盒子
            Assert.Equal(2, set.Count);
        }

        [Fact]
        public void BoxesCoverExactlyTheSolidCells()
        {
            int nx = 7, ny = 6, nz = 4;
            var cells = new bool[nx * ny * nz];
            int solid = 0;
            for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        // 粗糙的球壳 + 随机块，保证形状不规则
                        double dx = x - 3, dy = y - 2.5, dz = z - 1.5;
                        bool on = dx * dx + dy * dy + dz * dz <= 9.0 && ((x + y + z) % 5 != 0);
                        cells[(z * ny + y) * nx + x] = on;
                        if (on) solid++;
                    }

            var g = VoxelGrid.Build(cells, nx, ny, nz);
            Assert.NotNull(g);
            var set = VoxelBoxSet.Build(g);

            // 覆盖数一致
            int covered = 0;
            var seen = new int[nx * ny * nz];
            foreach (var b in set.Boxes)
            {
                covered += b.CellCount;
                for (int z = b.Z; z < b.Z + b.SZ; z++)
                    for (int y = b.Y; y < b.Y + b.SY; y++)
                        for (int x = b.X; x < b.X + b.SX; x++)
                        {
                            Assert.True(cells[(z * ny + y) * nx + x], "盒子覆盖了空格");
                            seen[(z * ny + y) * nx + x]++;
                        }
            }
            Assert.Equal(solid, covered);
            for (int i = 0; i < seen.Length; i++)
                Assert.True(seen[i] <= 1, "盒子互相重叠");
        }

        [Fact]
        public void BoxCollisionMatchesCellPathDepth()
        {
            var cells = Slab(8, 8, 3);
            var a = VoxelGrid.Build(cells, 8, 8, 3);
            var b = VoxelGrid.Build(cells, 8, 8, 3);
            Assert.NotNull(a); Assert.NotNull(b);

            var ba = VoxelBoxSet.Build(a);
            var bb = VoxelBoxSet.Build(b);
            var outp = new CollisionContactPoint[8];

            // B 沿 x 顶进 0.5 m
            int n = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                              bb, new DVector3(7.5, 0, 0), DQuaternion.identity,
                                              outp);
            Assert.InRange(n, 1, 8);
            Assert.Equal(0.5, outp[0].Penetration, 6);
            Assert.Equal(1.0, Math.Abs(outp[0].Normal.x), 6);   // 法向在 x 轴
        }

        [Fact]
        public void LargeFlatContactProducesSpreadPoints()
        {
            // 大平面接触必须给出有跨度的多点，否则扭矩恒为 0
            int nx = 16, ny = 16, nz = 1;
            var cells = Slab(nx, ny, nz);
            var a = VoxelGrid.Build(cells, nx, ny, nz);
            var b = VoxelGrid.Build(cells, nx, ny, nz);
            var ba = VoxelBoxSet.Build(a);
            var bb = VoxelBoxSet.Build(b);

            var outp = new CollisionContactPoint[8];
            int n = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                              bb, new DVector3(nx - 0.5, 0, 0), DQuaternion.identity,
                                              outp);
            Assert.True(n >= 2, $"只有 {n} 个接触点");

            double maxDist = 0;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    var d = outp[i].Point - outp[j].Point;
                    double len = Math.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
                    if (len > maxDist) maxDist = len;
                }
            Assert.True(maxDist > 8.0, $"接触点跨度只有 {maxDist:F2} m");
        }

        [Fact]
        public void BoxAndCellPathsAgreeOnContactExistence()
        {
            // 形状：8×8×2 底座 + 中间 2×2×2 凸台（多盒）
            int nx = 8, ny = 8, nz = 4;
            var cells = new bool[nx * ny * nz];
            for (int z = 0; z < 2; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                        cells[(z * ny + y) * nx + x] = true;
            for (int z = 2; z < 4; z++)
                for (int y = 3; y < 5; y++)
                    for (int x = 3; x < 5; x++)
                        cells[(z * ny + y) * nx + x] = true;

            var a = VoxelGrid.Build(cells, nx, ny, nz);
            var b = VoxelGrid.Build(cells, nx, ny, nz);
            Assert.NotNull(a); Assert.NotNull(b);

            var ba = VoxelBoxSet.Build(a);
            var bb = VoxelBoxSet.Build(b);
            var table = BuildTable();
            Assert.NotNull(table);

            var outp = new CollisionContactPoint[8];
            var rnd = new Random(20261127);
            int agree = 0, disagree = 0;
            string log = "";

            for (int it = 0; it < 200; it++)
            {
                // 位姿范围覆盖：分离、擦碰、深穿透
                double dx = 2.0 + rnd.NextDouble() * 12.0;
                double dy = -3.0 + rnd.NextDouble() * 6.0;
                double dz = -3.0 + rnd.NextDouble() * 6.0;
                double ang = (rnd.NextDouble() * 2 - 1) * 0.4;
                var rot = DQuaternion.AngleAxis(ang, new DVector3(0, 0, 1));
                var pos = new DVector3(dx, dy, dz);

                int boxN = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                                     bb, pos, rot, outp);
                double boxDepth = boxN > 0 ? outp[0].Penetration : 0;

                var outp2 = new CollisionContactPoint[8];
                int cellN = VoxelGridCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                                       b, pos, rot, table, outp2);

                double cellDepth = cellN > 0 ? outp2[0].Penetration : 0;

                // 注意：逐格路径的表带膨胀（|t| ≤ 1+ε, ε≈0.45），会**误报**近距离但未接触的格子。
                // 所以只判两个可靠方向：
                //   ① 逐格路径给出明显穿透（>0.5）⇒ 盒路径绝不能漏
                //   ② 盒路径给出明显穿透（>1.0）⇒ 逐格路径也必须报
                bool ok;
                if (cellN > 0 && cellDepth > 0.5) ok = boxN > 0;
                else if (boxN > 0 && boxDepth > 1.0) ok = cellN > 0;
                else ok = true;                              // 近距离/临界带不判
                if (ok) agree++;
                else
                {
                    disagree++;
                    log += $"\n  pose#{it} pos=({dx:F2},{dy:F2},{dz:F2}) ang={ang:F3} boxN={boxN} boxD={boxDepth:F3} cellN={cellN}";
                }
            }

            Assert.True(disagree == 0, $"不一致 {disagree} 条；有效 {agree} 条" + log);
            Assert.True(agree >= 190, $"有效样本只有 {agree}");
        }

        /// <summary>单桶 identity 邻域表（|t|≤1 即相交）。</summary>
        private static VoxelTableAsset BuildTable()
        {
            const int n = 16, delta = 250;
            int bucketBytes = n * n * n / 8;
            const int buckets = 1;
            int dirOff = VoxelTableAsset.HeaderSize;
            int bodyStart = dirOff + buckets * 4;
            var data = new byte[bodyStart + buckets * bucketBytes];

            data[0] = (byte)'C'; data[1] = (byte)'X'; data[2] = (byte)'T'; data[3] = (byte)'1';
            data[4] = VoxelTableAsset.FormatVersion;
            data[6] = buckets; data[7] = 0;
            data[8] = n; data[9] = n; data[10] = n;
            data[12] = delta;

            for (int iz = 0; iz < n; iz++)
                for (int iy = 0; iy < n; iy++)
                    for (int ix = 0; ix < n; ix++)
                    {
                        double tx = (ix + 0.5) * 0.25 - 2.0;
                        double ty = (iy + 0.5) * 0.25 - 2.0;
                        double tz = (iz + 0.5) * 0.25 - 2.0;
                        if (Math.Abs(tx) > 1.0 || Math.Abs(ty) > 1.0 || Math.Abs(tz) > 1.0) continue;
                        int bit = (iz * n + iy) * n + ix;
                        data[bodyStart + (bit >> 3)] |= (byte)(1 << (bit & 7));
                    }

            ulong h = 1469598103934665603UL;
            for (int i = VoxelTableAsset.HeaderSize; i < data.Length; i++) { h ^= data[i]; h *= 1099511628211UL; }
            BitConverter.GetBytes(h).CopyTo(data, 16);

            return VoxelTableAsset.TryLoad(data, out _);
        }

        [Fact]
        public void CachedBoxSetInvalidatesOnCellChange()
        {
            int nx = 8, ny = 8, nz = 4;
            var cells = Slab(nx, ny, nz);
            var g = VoxelGrid.Build(cells, nx, ny, nz);
            Assert.NotNull(g);

            var first = VoxelBoxSet.Of(g);
            var again = VoxelBoxSet.Of(g);
            Assert.Same(first, again);                       // 未改动 ⇒ 命中缓存

            int before = first.Count;
            g.SetCell(3, 3, 1, false);                        // 挖一格
            var after = VoxelBoxSet.Of(g);
            Assert.NotSame(first, after);                     // 版本变了 ⇒ 重算
            Assert.True(after.Count >= before, $"重算后盒数 {after.Count} < {before}");

            // 挖掉的格子必须不再被任何盒覆盖
            foreach (var b in after.Boxes)
                Assert.False(b.X <= 3 && 3 < b.X + b.SX &&
                             b.Y <= 3 && 3 < b.Y + b.SY &&
                             b.Z <= 1 && 1 < b.Z + b.SZ, "被挖掉的格子仍被盒覆盖");
        }

        private static VoxelGrid MakeShip(int nx = 24, int ny = 24, int nz = 6)
        {
            var cells = new bool[nx * ny * nz];
            void Set(int x, int y, int z) { if (x >= 0 && x < nx && y >= 0 && y < ny && z >= 0 && z < nz) cells[(z * ny + y) * nx + x] = true; }
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++) { Set(x, y, 0); Set(x, y, 5); }
            for (int y = 0; y < ny; y++)
                for (int z = 0; z <= 5; z++) { Set(0, y, z); Set(nx - 1, y, z); }
            for (int x = 0; x < nx; x++)
                for (int z = 0; z <= 5; z++) { Set(x, 0, z); Set(x, ny - 1, z); }
            for (int z = 1; z <= 4; z++) { Set(8, 10, z); Set(16, 14, z); }
            return VoxelGrid.Build(cells, nx, ny, nz);
        }

        private static void AssertExactCover(VoxelGrid g, VoxelBoxSet set)
        {
            int nx = g.Nx, ny = g.Ny;
            var cnt = new int[nx * ny * g.Nz];
            foreach (var b in set.Boxes)
                for (int z = b.Z; z < b.Z + b.SZ; z++)
                    for (int y = b.Y; y < b.Y + b.SY; y++)
                        for (int x = b.X; x < b.X + b.SX; x++)
                            cnt[(z * ny + y) * nx + x]++;

            for (int z = 0; z < g.Nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        int c = cnt[(z * ny + y) * nx + x];
                        if (g.IsSolid(x, y, z)) Assert.Equal(1, c);
                        else Assert.Equal(0, c);
                    }
        }

        [Fact]
        public void LayeredBuildMergesVerticalWalls()
        {
            var g = MakeShip();
            var set = VoxelBoxSet.BuildLayered(g);
            AssertExactCover(g, set);

            int tall = 0;
            foreach (var b in set.Boxes) if (b.SZ >= 4) tall++;
            Assert.True(tall >= 4, $"竖向合并盒只有 {tall} 个（外墙应合成 SZ=4）");
        }

        [Fact]
        public void BatchRepairKeepsExactCover()
        {
            var g = MakeShip();
            var set = VoxelBoxSet.Of(g);
            var rnd = new Random(7);

            for (int tick = 0; tick < 20; tick++)
            {
                // 一个物理步内攒 8 次编辑
                for (int k = 0; k < 8; k++)
                {
                    int x = rnd.Next(1, g.Nx - 1), y = rnd.Next(1, g.Ny - 1), z = rnd.Next(1, g.Nz - 1);
                    g.SetCell(x, y, z, !g.IsSolid(x, y, z));
                }
                set = VoxelBoxSet.ApplyDirty(g);
                AssertExactCover(g, set);
            }
        }

        [Fact]
        public void BatchedRepairDoesNotDriftVsFullRebuild()
        {
            var g = MakeShip();
            var set = VoxelBoxSet.Of(g);

            // 同一格反复挖-补（攒批），末态必须与逐层全量重建的盒数一致
            for (int round = 0; round < 100; round++)
            {
                g.SetCell(12, 12, 0, false);
                set = VoxelBoxSet.ApplyDirty(g);
                g.SetCell(12, 12, 0, true);
                set = VoxelBoxSet.ApplyDirty(g);
            }
            AssertExactCover(g, set);

            var full = VoxelBoxSet.BuildLayered(g);
            Assert.True(Math.Abs(set.Count - full.Count) <= 1,
                $"攒批末态 {set.Count} 盒 vs 全量 {full.Count} 盒");
        }

        [Fact]
        public void LayeredBuildIsDeterministic()
        {
            var g1 = MakeShip();
            var g2 = MakeShip();
            var a = VoxelBoxSet.BuildLayered(g1);
            var b = VoxelBoxSet.BuildLayered(g2);
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a.Boxes[i].X, b.Boxes[i].X);
                Assert.Equal(a.Boxes[i].Y, b.Boxes[i].Y);
                Assert.Equal(a.Boxes[i].Z, b.Boxes[i].Z);
                Assert.Equal(a.Boxes[i].SX, b.Boxes[i].SX);
                Assert.Equal(a.Boxes[i].SY, b.Boxes[i].SY);
                Assert.Equal(a.Boxes[i].SZ, b.Boxes[i].SZ);
            }
        }

        [Fact]
        public void RegistryPreparesDirtyPartsOnly()
        {
            VoxelPartRegistry.Clear();
            try
            {
                var g1 = MakeShip();
                var g2 = MakeShip();
                var p1 = new VoxelPart { Grid = g1 };
                var p2 = new VoxelPart { Grid = g2 };
                VoxelPartRegistry.Attach(101, p1);
                VoxelPartRegistry.Attach(102, p2);
                Assert.Equal(2, VoxelPartRegistry.Count);

                Assert.True(VoxelPartRegistry.PrepareStep() >= 2);   // 首次全建
                Assert.Equal(0, VoxelPartRegistry.PrepareStep());    // 无改动 ⇒ 全命中缓存

                g1.SetCell(12, 12, 0, false);
                Assert.Equal(1, VoxelPartRegistry.PrepareStep());    // 只有 g1 脏

                VoxelPartRegistry.Detach(101);
                Assert.Equal(1, VoxelPartRegistry.Count);
                Assert.Null(VoxelPartRegistry.Get(101));
                Assert.NotNull(VoxelPartRegistry.Get(102));
            }
            finally { VoxelPartRegistry.Clear(); }
        }

        [Fact]
        public void BigBoxEditIsLocalAndReversible()
        {
            // 64×64×1 平板 = 1 个盒；改一格不应重扫体积，且补回去要复原
            int n = 64;
            var cells = Slab(n, n, 1);
            var g = VoxelGrid.Build(cells, n, n, 1);
            Assert.NotNull(g);

            var set = VoxelBoxSet.Of(g);
            Assert.Single(set.Boxes);

            int bx = n / 2, by = n / 2;
            g.SetCell(bx, by, 0, false);
            var s1 = VoxelBoxSet.ApplyDirty(g);
            AssertExactCover(g, s1);
            Assert.True(s1.Count <= 6, $"挖一格后盒数 {s1.Count}（应 ≤6）");

            g.SetCell(bx, by, 0, true);
            var s2 = VoxelBoxSet.ApplyDirty(g);
            AssertExactCover(g, s2);
            Assert.True(s2.Count <= 2, $"补回后盒数 {s2.Count}（应回到 1）");
        }

        [Fact]
        public void BoxCollisionSeparatedReturnsZero()
        {
            var cells = Slab(4, 4, 4);
            var a = VoxelGrid.Build(cells, 4, 4, 4);
            var b = VoxelGrid.Build(cells, 4, 4, 4);
            var ba = VoxelBoxSet.Build(a);
            var bb = VoxelBoxSet.Build(b);
            var outp = new CollisionContactPoint[8];

            int n = VoxelBoxCollision.Resolve(ba, DVector3.zero, DQuaternion.identity,
                                              bb, new DVector3(20, 0, 0), DQuaternion.identity,
                                              outp);
            Assert.Equal(0, n);
        }
    }
}
