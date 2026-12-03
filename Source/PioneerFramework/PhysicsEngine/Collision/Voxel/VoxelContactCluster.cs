using System;

namespace PioneerFramework
{
    /// <summary>
    /// 体素接触聚类（纯函数，P1）：把 cell 级接触压缩成 ≤maxOut 个接触点。
    ///
    /// 规则（v2 G-排序）：
    ///   · 空间格：`cellSize` 米（默认 8 m，接触面片尺度）
    ///   · 法向档：按 ny/nz 阈值分 2 档（不用 atan2，避免每样本三角函数）
    ///   · 每 (格, 法向档) 保留穿透最深的一个
    ///   · 单趟 top-K 插入；同深度按 key 升序（确定性）
    ///
    /// 边界：
    ///   · 只做选择，不做求交；输入接触点由几何层给出
    ///   · 不分配（定长静态数组 + epoch 标记），可被每一步调用
    ///   · 输出点保持输入点的 Point/Normal/Penetration，不做插值
    /// </summary>
    public static class VoxelContactCluster
    {
        private const int GridDim = 32;              // 32×32 个空间格
        private const int NormalBins = 2;            // 2 个法向档
        private const int Slots = GridDim * GridDim * NormalBins;

        private static readonly CollisionContactPoint[] _best = new CollisionContactPoint[Slots];
        private static readonly int[] _stamp = new int[Slots];
        private static readonly int[] _keys = new int[Slots];
        private static readonly int[] _keysSorted = new int[MaxOutCap];
        private const int MaxOutCap = 8;
        private static int _epoch;

        /// <summary>
        /// 聚类。<paramref name="origin"/> 是接触带的参考点（世界系），用于把坐标折到小格网。
        /// 返回写入 <paramref name="output"/> 的点数（≤ maxOut，上限 8）。
        /// </summary>
        public static int Cluster(
            ReadOnlySpan<CollisionContactPoint> input,
            Span<CollisionContactPoint> output,
            DVector3 origin,
            double cellSize = 8.0,
            int maxOut = 8)
        {
            if (maxOut <= 0 || output.Length < maxOut || input.Length == 0) return 0;
            if (maxOut > MaxOutCap) maxOut = MaxOutCap;
            if (cellSize <= 0.0) cellSize = 8.0;

            _epoch++;
            int epoch = _epoch;
            int nk = 0;
            double inv = 1.0 / cellSize;

            for (int i = 0; i < input.Length; i++)
            {
                CollisionContactPoint c = input[i];
                int ix = (int)((c.Point.x - origin.x) * inv) + GridDim / 2;
                int iy = (int)((c.Point.y - origin.y) * inv) + GridDim / 2;
                if ((uint)ix >= GridDim || (uint)iy >= GridDim) continue;

                // 法向档：按 y 分量符号分 2 档（接触带内法向近似同向）
                int nb = c.Normal.y >= 0.0 ? 0 : 1;

                int key = (iy * GridDim + ix) * NormalBins + nb;
                if (_stamp[key] != epoch)
                {
                    _stamp[key] = epoch;
                    _best[key] = c;
                    _keys[nk++] = key;
                }
                else if (c.Penetration > _best[key].Penetration)
                {
                    _best[key] = c;
                }
            }

            // 单趟 top-K 插入（深度降序，同深度按 key 升序）
            int count = 0;
            for (int k = 0; k < nk; k++)
            {
                int key = _keys[k];
                double d = _best[key].Penetration;
                int pos = count;
                while (pos > 0 &&
                       (_best[_keysSorted[pos - 1]].Penetration < d ||
                        (_best[_keysSorted[pos - 1]].Penetration == d && _keysSorted[pos - 1] > key)))
                    pos--;
                if (pos >= maxOut) continue;
                int end = count < maxOut - 1 ? count : maxOut - 1;
                for (int j = end; j > pos; j--) _keysSorted[j] = _keysSorted[j - 1];
                _keysSorted[pos] = key;
                if (count < maxOut) count++;
            }

            for (int i = 0; i < count; i++) output[i] = _best[_keysSorted[i]];
            return count;
        }
    }
}
