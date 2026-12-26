using System;

namespace PioneerFramework
{
    /// <summary>
    /// 单网格体素体（§8.2，2026-11-27）：1×1×1 均匀格，无层、无单元。
    ///
    /// 数据：
    ///   · 占用位图（ulong[]，按 z 切片行主序）
    ///   · 每格 tag（0 空 / 1 地板 / 2 墙 / 3 屋顶 / 4 设备）
    ///   · 表面格列表（6 邻域有空）
    ///   · 8×8 瓦片（每个 z 切片一张），供宽相裁剪
    ///
    /// 一致性：占用与 tag 即时更新；表面/瓦片索引标脏，查询前惰性重建
    ///         （60,000 格重建 ~0.3 ms，按批触发即可）。
    ///
    /// 边界：不含质量/惯性（在 VoxelPart 层）；不含请求/响应；不依赖 Map。
    /// </summary>
    public sealed class VoxelGrid
    {
        public const int FormatVersion = 1;
        public const byte TagEmpty = 0, TagFloor = 1, TagWall = 2, TagRoof = 3, TagEquipment = 4;

        public int Nx, Ny, Nz;
        public ulong Hash;

        private ulong[] _bits;
        private byte[] _tags;
        private byte[] _nb;                  // 每格 1 B：2×2×2 邻域占用位掩码（bit = dx+1 | (dy+1)<<1 | (dz+1)<<2）
        private bool _nbDirty = true;
        private int[] _surface = Array.Empty<int>();

        /// <summary>内容版本号：任何一格变化即 +1（盒集等派生数据靠它判断是否过期）。</summary>
        public int Version { get; private set; }

        /// <summary>自上次消费以来的脏格（一个物理步内的变化攒在一起，供盒集一次修复）。</summary>
        private readonly System.Collections.Generic.List<int> _dirtyCells = new System.Collections.Generic.List<int>();

        public int DirtyCount => _dirtyCells.Count;

        public System.ReadOnlySpan<int> DirtyCells => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dirtyCells);

        public void ConsumeDirty() => _dirtyCells.Clear();

        /// <summary>派生盒集缓存（由 VoxelBoxSet.Of 维护）。</summary>
        internal VoxelBoxSet CachedBoxes;
        internal int CachedBoxVersion = -1;
        /// <summary>2026-12-24 Phase2/2.5（Map/Mappart 气动）：占用或 tag 真变化后回调（旧/新值）。
        /// 仅单独 Mappart 共享地图网格会挂（AeroVoxelBuckets 增量桶）；订阅方一律用 `+=` 链式挂接，不覆盖既有观察者；
        /// ship 网格保持 null ⇒ 只多一次 null 检查。</summary>
        internal Action<VoxelGrid, int, int, int, bool, byte, bool, byte>? CellChanged;
        private int[] _tileStart = Array.Empty<int>();
        private int[] _tileItems = Array.Empty<int>();
        private bool _dirty = true;

        private VoxelGrid() { }

        public int CellCount => Nx * Ny * Nz;
        public int SurfaceCount { get { EnsureIndex(); return _surface.Length; } }

        public static VoxelGrid Build(bool[] cells, int nx, int ny, int nz, byte[] tags = null)
        {
            if (cells == null || nx <= 0 || ny <= 0 || nz <= 0) return null;
            if (cells.Length != nx * ny * nz) return null;

            var g = new VoxelGrid
            {
                Nx = nx, Ny = ny, Nz = nz,
                _bits = new ulong[(nx * ny * nz + 63) / 64],
                _tags = new byte[nx * ny * nz],
            };
            for (int i = 0; i < cells.Length; i++)
            {
                if (!cells[i]) continue;
                g._bits[i >> 6] |= 1UL << (i & 63);
                g._tags[i] = tags != null ? tags[i] : TagFloor;
            }
            g._dirty = true;
            return g;
        }

        public bool InRange(int x, int y, int z)
            => (uint)x < (uint)Nx && (uint)y < (uint)Ny && (uint)z < (uint)Nz;

        public int Index(int x, int y, int z) => (z * Ny + y) * Nx + x;

        public bool IsSolid(int x, int y, int z)
        {
            if (!InRange(x, y, z)) return false;
            int i = Index(x, y, z);
            return ((_bits[i >> 6] >> (i & 63)) & 1UL) != 0;
        }

        public byte TagAt(int x, int y, int z)
        {
            if (!InRange(x, y, z)) return TagEmpty;
            return _tags[Index(x, y, z)];
        }

        /// <summary>增量置/清一格；<paramref name="tag"/> 只对置位有意义。</summary>
        public void SetCell(int x, int y, int z, bool solid, byte tag = TagFloor)
        {
            if (!InRange(x, y, z)) return;
            int i = Index(x, y, z);
            bool was = ((_bits[i >> 6] >> (i & 63)) & 1UL) != 0;
            byte oldTag = _tags[i];
            if (was == solid)
            {
                if (solid && oldTag != tag)
                {
                    _tags[i] = tag;
                    CellChanged?.Invoke(this, x, y, z, true, oldTag, true, tag);
                }
                return;
            }

            if (solid) _bits[i >> 6] |= 1UL << (i & 63);
            else _bits[i >> 6] &= ~(1UL << (i & 63));
            _tags[i] = solid ? tag : TagEmpty;

            // 增量维护邻域掩码：只影响"包含该格的 2×2×2 窗口"的 8 个格
            if (_nb != null && !_nbDirty) UpdateMaskAround(x, y, z, solid);
            _dirty = true;
            Version++;
            _dirtyCells.Add(i);
            CellChanged?.Invoke(this, x, y, z, was, oldTag, solid, solid ? tag : TagEmpty);
        }

        /// <summary>每格 1 字节的 2×2×2 邻域占用掩码（含自身）。越界返回 0。</summary>
        public byte NeighborhoodMask(int x, int y, int z)
        {
            if (!InRange(x, y, z)) return 0;
            if (_nbDirty || _nb == null) BuildNeighborhood();
            return _nb[Index(x, y, z)];
        }

        private static int NbBit(int dx, int dy, int dz) => (dx + 1) | ((dy + 1) << 1) | ((dz + 1) << 2);

        /// <summary>重建全部掩码（O(8N)，只在装配/装载时发生）。</summary>
        private void BuildNeighborhood()
        {
            _nb = new byte[CellCount];
            int nx = Nx, ny = Ny;
            for (int z = 0; z < Nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        byte m = 0;
                        for (int dz = -1; dz <= 0; dz++)
                            for (int dy = -1; dy <= 0; dy++)
                                for (int dx = -1; dx <= 0; dx++)
                                    if (IsSolid(x + dx, y + dy, z + dz)) m |= (byte)(1 << NbBit(dx, dy, dz));
                        _nb[(z * ny + y) * nx + x] = m;
                    }
            _nbDirty = false;
        }

        /// <summary>(x,y,z) 占用状态改变后，更新包含它的 8 个格的掩码。</summary>
        private void UpdateMaskAround(int x, int y, int z, bool solid)
        {
            // 掩码 c 覆盖 c-1 与 c 两格 ⇒ 包含 (x,y,z) 的窗口是 c = (x,y,z) + e，e ∈ {0,1}
            for (int ez = 0; ez <= 1; ez++)
                for (int ey = 0; ey <= 1; ey++)
                    for (int ex = 0; ex <= 1; ex++)
                    {
                        int cx = x + ex, cy = y + ey, cz = z + ez;
                        if (!InRange(cx, cy, cz)) continue;
                        int bit = NbBit(x - cx, y - cy, z - cz);   // 取值 ∈ {0,1} → 合法
                        int idx = Index(cx, cy, cz);
                        if (solid) _nb[idx] |= (byte)(1 << bit);
                        else _nb[idx] &= (byte)~(1 << bit);
                    }
        }

        /// <summary>6 邻域全实 ⇒ 不是表面。</summary>
        public bool IsSurface(int x, int y, int z)
        {
            if (!IsSolid(x, y, z)) return false;
            return !IsSolid(x - 1, y, z) || !IsSolid(x + 1, y, z)
                || !IsSolid(x, y - 1, z) || !IsSolid(x, y + 1, z)
                || !IsSolid(x, y, z - 1) || !IsSolid(x, y, z + 1);
        }

        /// <summary>表面格（线性索引，升序）。</summary>
        public ReadOnlySpan<int> Surface { get { EnsureIndex(); return _surface; } }

        /// <summary>瓦片（8×8 格，每 z 切片一张）：TileStart 长度 = tn*tn*nz + 1。</summary>
        public ReadOnlySpan<int> TileStart { get { EnsureIndex(); return _tileStart; } }
        public ReadOnlySpan<int> TileItems { get { EnsureIndex(); return _tileItems; } }
        public int TileN => (Nx + 7) / 8;

        private void EnsureIndex()
        {
            if (!_dirty) return;

            var surf = new System.Collections.Generic.List<int>();
            for (int z = 0; z < Nz; z++)
                for (int y = 0; y < Ny; y++)
                    for (int x = 0; x < Nx; x++)
                        if (IsSurface(x, y, z)) surf.Add(Index(x, y, z));
            _surface = surf.ToArray();

            int tn = TileN;
            int tileCount = tn * tn * Nz;
            var start = new int[tileCount + 1];
            var buckets = new System.Collections.Generic.List<int>[tileCount];
            for (int i = 0; i < tileCount; i++) buckets[i] = new System.Collections.Generic.List<int>();

            foreach (int idx in _surface)
            {
                int z = idx / (Nx * Ny);
                int rem = idx % (Nx * Ny);
                int y = rem / Nx, x = rem % Nx;
                int t = z * tn * tn + (y / 8) * tn + (x / 8);
                buckets[t].Add(idx);
            }
            int total = 0;
            for (int t = 0; t < tileCount; t++) { start[t] = total; total += buckets[t].Count; }
            start[tileCount] = total;
            var items = new int[total];
            int q = 0;
            for (int t = 0; t < tileCount; t++) foreach (int v in buckets[t]) items[q++] = v;

            _tileStart = start;
            _tileItems = items;
            _dirty = false;
        }

        /// <summary>序列化：头 48 B + 位图 + tag + hash（表面/瓦片可重建，不入盘）。</summary>
        public byte[] Write()
        {
            int bitCount = CellCount;
            int bitBytes = (bitCount + 7) / 8;
            var data = new byte[48 + bitBytes + CellCount];
            data[0] = (byte)'S'; data[1] = (byte)'H'; data[2] = (byte)'G'; data[3] = (byte)'1';
            data[4] = FormatVersion;
            BitConverter.GetBytes(Nx).CopyTo(data, 8);
            BitConverter.GetBytes(Ny).CopyTo(data, 12);
            BitConverter.GetBytes(Nz).CopyTo(data, 16);

            for (int i = 0; i < bitCount; i++)
                if (((_bits[i >> 6] >> (i & 63)) & 1UL) != 0)
                    data[48 + (i >> 3)] |= (byte)(1 << (i & 7));

            Array.Copy(_tags, 0, data, 48 + bitBytes, CellCount);

            ulong h = Fnv(data, 48, data.Length - 48);   // 只覆盖数据体，避免把 hash 字段自己算进去
            BitConverter.GetBytes(h).CopyTo(data, 24);
            return data;
        }

        public static VoxelGrid Read(byte[] data, out bool hashOk)
        {
            hashOk = false;
            if (data == null || data.Length < 48) return null;
            if (data[0] != 'S' || data[1] != 'H' || data[2] != 'G' || data[3] != '1') return null;
            if (data[4] != FormatVersion) return null;

            int nx = BitConverter.ToInt32(data, 8);
            int ny = BitConverter.ToInt32(data, 12);
            int nz = BitConverter.ToInt32(data, 16);
            if (nx <= 0 || ny <= 0 || nz <= 0) return null;
            long n = (long)nx * ny * nz;
            int bitBytes = (int)((n + 7) / 8);
            if (data.Length < 48 + bitBytes + n) return null;

            var g = new VoxelGrid
            {
                Nx = nx, Ny = ny, Nz = nz,
                _bits = new ulong[(n + 63) / 64],
                _tags = new byte[n],
            };
            for (int i = 0; i < n; i++)
                if (((data[48 + (i >> 3)] >> (i & 7)) & 1) != 0)
                    g._bits[i >> 6] |= 1UL << (i & 63);
            Array.Copy(data, 48 + bitBytes, g._tags, 0, (int)n);

            ulong stored = BitConverter.ToUInt64(data, 24);
            ulong calc = Fnv(data, 48, data.Length - 48);
            hashOk = stored == calc;
            g.Hash = stored;
            g._dirty = true;
            g._nbDirty = true;      // 邻域掩码是派生数据，装载后惰性重建
            return g;
        }

        private static ulong Fnv(byte[] d, int start, int len)
        {
            ulong h = 1469598103934665603UL;
            for (int i = start; i < start + len; i++) { h ^= d[i]; h *= 1099511628211UL; }
            return h;
        }
    }
}
