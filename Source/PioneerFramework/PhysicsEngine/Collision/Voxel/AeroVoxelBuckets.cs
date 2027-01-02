using System;

namespace PioneerFramework
{
    /// <summary>
    /// **单独 Mappart 体素气动的 24 桶**（2026-12-24，Phase 2 D5 A）：
    /// 桶 = tag(4) × 法向(6)（法向顺序 +X,-X,+Y,-Y,+Z,-Z）；每桶存**整数**暴露面面积计数与
    /// 半格整数一阶矩（Σ 2x+1 等，精确可加、与遍历序无关）。
    /// 体素格 1 m（`MappartVoxel.Grid`）；v1 所有 tag 统一 `Cd = AeroShape.DefaultDragCoefficient`（烘焙时用）。
    /// 更新：
    ///   · `Rebuild(grid)` 首次全量扫实心格；
    ///   · `ApplyCellChange(grid, x,y,z, oldSolid,oldTag, newSolid,newTag)` 由 `VoxelGrid.CellChanged`
    ///     在一次 `SetCell` 真变化后调用（只更新变化格 6 个面的暴露状态；O(6)）。
    /// 纯：只 using System；不依赖 Verse/Unity。
    /// </summary>
    internal sealed class AeroVoxelBuckets
    {
        internal const int BucketCount = 24;
        internal const int TagCount = 4;
        internal const int NormalCount = 6;

        internal readonly int[] Area = new int[BucketCount];
        internal readonly long[] Hx = new long[BucketCount];
        internal readonly long[] Hy = new long[BucketCount];
        internal readonly long[] Hz = new long[BucketCount];

        private static readonly int[] DirX = { 1, -1, 0, 0, 0, 0 };
        private static readonly int[] DirY = { 0, 0, 1, -1, 0, 0 };
        private static readonly int[] DirZ = { 0, 0, 0, 0, 1, -1 };
        private static readonly int[] Opp = { 1, 0, 3, 2, 5, 4 };

        internal int TotalFaces
        {
            get
            {
                int total = 0;
                for (int i = 0; i < BucketCount; i++) total += Area[i];
                return total;
            }
        }

        internal void Clear()
        {
            Array.Clear(Area, 0, BucketCount);
            Array.Clear(Hx, 0, BucketCount);
            Array.Clear(Hy, 0, BucketCount);
            Array.Clear(Hz, 0, BucketCount);
        }

        internal void Rebuild(VoxelGrid grid)
        {
            Clear();
            int nx = grid.Nx, ny = grid.Ny, nz = grid.Nz;
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                if (!grid.IsSolid(x, y, z)) continue;
                byte tag = grid.TagAt(x, y, z);
                if (tag < 1 || tag > 4)
                    throw new InvalidOperationException($"VoxelGrid solid cell ({x},{y},{z}) has invalid tag {tag}");
                int tagI = tag - 1;
                for (int d = 0; d < NormalCount; d++)
                {
                    if (grid.IsSolid(x + DirX[d], y + DirY[d], z + DirZ[d])) continue;
                    FaceCenterHalf(x, y, z, d, out long hx, out long hy, out long hz);
                    AddFace(tagI, d, hx, hy, hz, +1);
                }
            }
        }

        /// <summary>由 `VoxelGrid.CellChanged` 回调：网格已写入新状态；邻居未变；old/new 由调用方给。
        /// 只更新该格 6 个面的暴露状态（若 tag 变化且两面仍暴露，则旧 tag 移除、新 tag 加入）。</summary>
        internal void ApplyCellChange(VoxelGrid grid, int x, int y, int z,
            bool oldSolid, byte oldTag, bool newSolid, byte newTag)
        {
            if (oldSolid == newSolid && (!newSolid || oldTag == newTag)) return;
            for (int d = 0; d < NormalCount; d++)
            {
                int nxx = x + DirX[d], nyy = y + DirY[d], nzz = z + DirZ[d];
                bool nSolid = grid.IsSolid(nxx, nyy, nzz);
                byte nTag = nSolid ? grid.TagAt(nxx, nyy, nzz) : (byte)0;
                bool oldFace = oldSolid != nSolid;
                bool newFace = newSolid != nSolid;
                if (oldFace == newFace && (!oldFace || (oldSolid && newSolid && oldTag == newTag)))
                    continue;
                FaceCenterHalf(x, y, z, d, out long hx, out long hy, out long hz);
                if (oldFace)
                {
                    if (oldSolid) RemoveFace(oldTag - 1, d, hx, hy, hz);
                    else RemoveFace(nTag - 1, Opp[d], hx, hy, hz);
                }
                if (newFace)
                {
                    if (newSolid) AddFace(newTag - 1, d, hx, hy, hz, +1);
                    else AddFace(nTag - 1, Opp[d], hx, hy, hz, +1);
                }
            }
        }

        private void AddFace(int tagIndex, int normal, long hx, long hy, long hz, int delta)
        {
            int bi = tagIndex * NormalCount + normal;
            Area[bi] += delta;
            Hx[bi] += delta * hx;
            Hy[bi] += delta * hy;
            Hz[bi] += delta * hz;
        }

        private void RemoveFace(int tagIndex, int normal, long hx, long hy, long hz)
            => AddFace(tagIndex, normal, hx, hy, hz, -1);

        private static void FaceCenterHalf(int x, int y, int z, int dir,
            out long hx, out long hy, out long hz)
        {
            switch (dir)
            {
                case 0: hx = 2L * x + 2; hy = 2L * y + 1; hz = 2L * z + 1; break; // +X 面
                case 1: hx = 2L * x; hy = 2L * y + 1; hz = 2L * z + 1; break;     // -X 面
                case 2: hx = 2L * x + 1; hy = 2L * y + 2; hz = 2L * z + 1; break; // +Y 面
                case 3: hx = 2L * x + 1; hy = 2L * y; hz = 2L * z + 1; break;     // -Y 面
                case 4: hx = 2L * x + 1; hy = 2L * y + 1; hz = 2L * z + 2; break; // +Z 面
                default: hx = 2L * x + 1; hy = 2L * y + 1; hz = 2L * z; break;    // -Z 面
            }
        }
    }
}
