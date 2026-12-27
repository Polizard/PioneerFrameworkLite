using System;

namespace PioneerFramework
{
    /// <summary>
    /// 静态碰撞表资产（单表版，2026-11-27 定案）：
    ///   1 m 格 × 1 m 格，平移域 ±2 m，Δ=0.25 → 16×16×16 = 4,096 bit = **512 B/桶**。
    ///   6,336 桶（5°）→ **3.09 MB**；实测 FN=0、FP=15.2%（`Arena.CellTable`）。
    ///
    /// 布局：
    ///   头 64 B：magic "CXT1" / version / bucketCount / nx / nz / deltaMM / hash / reserved
    ///   目录：bucketCount × u32（字节偏移，相对体起点）
    ///   体  ：bucketCount × (nx·ny·nz / 8) 字节，小端打包，bit = (iz·ny + iy)·nx + ix
    ///
    /// 边界：只读；不做建表；校验失败返回 null。
    /// </summary>
    public sealed class VoxelTableAsset
    {
        public const int FormatVersion = 1;
        public const int HeaderSize = 64;
        public const int DefaultNx = 16;
        public const int DefaultNz = 16;
        public const int DefaultDeltaMM = 250;

        public int BucketCount;
        public int Nx;
        public int Ny;
        public int Nz;
        public int DeltaMM;
        public ulong Hash;

        private byte[] _data;
        private uint[] _dir;
        private int _bodyStart;
        private int _bodyEnd;
        private int _bucketBytes;

        private VoxelTableAsset() { }

        public static VoxelTableAsset TryLoad(byte[] data, out string error)
        {
            error = null;
            if (data == null) { error = "null"; return null; }
            if (data.Length < HeaderSize) { error = "too short"; return null; }
            if (data[0] != 'C' || data[1] != 'X' || data[2] != 'T' || data[3] != '1') { error = "bad magic"; return null; }
            int version = data[4] | (data[5] << 8);
            if (version != FormatVersion) { error = "bad version " + version; return null; }

            var a = new VoxelTableAsset
            {
                BucketCount = data[6] | (data[7] << 8),
                Nx = data[8],
                Ny = data[9],
                Nz = data[10],
                DeltaMM = data[12] | (data[13] << 8),
                Hash = BitConverter.ToUInt64(data, 16),
            };
            if (a.BucketCount <= 0 || a.Nx <= 0 || a.Ny <= 0 || a.Nz <= 0 || a.DeltaMM <= 0)
            { error = "bad header"; return null; }
            if (a.Nx > 64 || a.Ny > 64 || a.Nz > 64) { error = "dims too large"; return null; }
            // 契约闸门：域必须 ≥ 2×盒（盒 = 1 m 格），否则拒绝加载
            if (!VoxelTableContract.ValidateGeometry(a.Nx, a.Nz, a.DeltaMM, 1.0, out string geo))
            { error = geo; return null; }

            a._bucketBytes = (a.Nx * a.Ny * a.Nz + 7) / 8;
            long need = HeaderSize + (long)a.BucketCount * 4 + (long)a.BucketCount * a._bucketBytes;
            if (data.Length < need) { error = "truncated"; return null; }

            int dirOff = HeaderSize;
            a._dir = new uint[a.BucketCount];
            for (int i = 0; i < a.BucketCount; i++) a._dir[i] = BitConverter.ToUInt32(data, dirOff + i * 4);
            a._bodyStart = dirOff + a.BucketCount * 4;
            a._bodyEnd = data.Length;

            ulong calc = Fnv(data, HeaderSize, data.Length - HeaderSize);   // 目录 + 体
            if (calc != a.Hash) { error = "hash mismatch"; return null; }

            a._data = data;
            return a;
        }

        /// <summary>按桶与格索引查询；越界或未加载一律 false。</summary>
        public bool TryLookup(int bucket, int ix, int iy, int iz)
        {
            if (_data == null) return false;
            // 单表模式：只有一张表（与旋转无关）时忽略桶号
            if (BucketCount == 1) bucket = 0;
            else if ((uint)bucket >= (uint)BucketCount) return false;
            if ((uint)ix >= (uint)Nx || (uint)iy >= (uint)Ny || (uint)iz >= (uint)Nz) return false;

            long bit = ((long)iz * Ny + iy) * Nx + ix;
            long at = _bodyStart + _dir[bucket] + (bit >> 3);
            if (at < _bodyStart || at >= _bodyEnd) return false;
            return ((_data[at] >> (int)(bit & 7)) & 1) != 0;
        }

        /// <summary>米制位移（被查体相对参考体）→ 格索引；超出域返回 false。</summary>
        public bool TryLookupMeters(int bucket, double dx, double dy, double dz, out bool hit)
        {
            hit = false;
            double inv = 1000.0 / DeltaMM;
            int ix = (int)Math.Floor((dx + Nx * DeltaMM / 2000.0) * inv);
            int iy = (int)Math.Floor((dy + Ny * DeltaMM / 2000.0) * inv);
            int iz = (int)Math.Floor((dz + Nz * DeltaMM / 2000.0) * inv);
            if ((uint)ix >= (uint)Nx || (uint)iy >= (uint)Ny || (uint)iz >= (uint)Nz) return false;
            hit = TryLookup(bucket, ix, iy, iz);
            return true;
        }

        private static ulong Fnv(byte[] data, int start, int len)
        {
            ulong h = 1469598103934665603UL;
            for (int i = start; i < start + len; i++) { h ^= data[i]; h *= 1099511628211UL; }
            return h;
        }
    }
}
