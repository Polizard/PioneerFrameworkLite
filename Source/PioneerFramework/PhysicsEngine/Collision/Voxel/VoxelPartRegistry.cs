using System;
using System.Collections.Generic;

namespace PioneerFramework
{
    /// <summary>
    /// 体素宿主注册表：group → VoxelPart 的映射。
    ///
    /// 作用：物理步的碰撞分派要知道"这条船有没有体素、是哪一张网格"。
    /// 由装配/拆解那条线 <see cref="Attach"/>/<see cref="Detach"/>；
    /// 物理步末尾调一次 <see cref="PrepareStep"/> 把所有脏盒集刷新（攒批，一步一次）。
    ///
    /// 约定：只在物理步线程使用（当前物理是单线程；若将来并行，需要按 group 分片）。
    /// </summary>
    public static class VoxelPartRegistry
    {
        private static readonly Dictionary<int, VoxelPart> ByGroup = new Dictionary<int, VoxelPart>(64);
        private static readonly List<VoxelPart> All = new List<VoxelPart>(64);

        public static int Count => All.Count;

        public static void Attach(int groupId, VoxelPart part)
        {
            if (part == null) { Detach(groupId); return; }
            if (ByGroup.TryGetValue(groupId, out var old))
            {
                if (ReferenceEquals(old, part)) return;
                All.Remove(old);
            }
            ByGroup[groupId] = part;
            All.Add(part);
        }

        public static void Detach(int groupId)
        {
            if (!ByGroup.TryGetValue(groupId, out var part)) return;
            ByGroup.Remove(groupId);
            All.Remove(part);
        }

        public static VoxelPart Get(int groupId) => ByGroup.TryGetValue(groupId, out var p) ? p : null;

        public static void Clear()
        {
            ByGroup.Clear();
            All.Clear();
        }

        /// <summary>
        /// 物理步末尾调用：把所有脏网格的盒集刷新一次。
        /// 未变化的网格因为 <see cref="VoxelGrid.Version"/> 未变而直接命中缓存，几乎零成本。
        /// </summary>
        public static int PrepareStep()
        {
            int repaired = 0;
            for (int i = 0; i < All.Count; i++)
            {
                var part = All[i];
                var grid = part?.Grid;
                if (grid == null) continue;
                if (grid.CachedBoxVersion == grid.Version && grid.CachedBoxes != null) continue;
                VoxelBoxSet.Of(grid);
                repaired++;
            }
            return repaired;
        }
    }
}
