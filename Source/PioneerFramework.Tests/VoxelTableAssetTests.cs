using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>静态表资产（单表版）：加载、查询、米制映射、容错。</summary>
    public class VoxelTableAssetTests
    {
        private const int Buckets = 4, N = 16, Delta = 250;

        /// <summary>构造最小合法资产，只在 (bucket,ix,iy,iz) 置一位。</summary>
        private static byte[] Build(int setBucket, int setIx, int setIy, int setIz)
        {
            int bucketBytes = (N * N * N + 7) / 8;          // 512
            int dirOff = VoxelTableAsset.HeaderSize;
            int bodyStart = dirOff + Buckets * 4;
            var data = new byte[bodyStart + Buckets * bucketBytes];

            data[0] = (byte)'C'; data[1] = (byte)'X'; data[2] = (byte)'T'; data[3] = (byte)'1';
            data[4] = VoxelTableAsset.FormatVersion; data[5] = 0;
            data[6] = (byte)(Buckets & 0xFF); data[7] = (byte)(Buckets >> 8);
            data[8] = N; data[9] = N; data[10] = N;
            data[12] = (byte)(Delta & 0xFF); data[13] = (byte)(Delta >> 8);

            for (int b = 0; b < Buckets; b++)
                BitConverter.GetBytes((uint)(b * bucketBytes)).CopyTo(data, dirOff + b * 4);

            long bit = ((long)setIz * N + setIy) * N + setIx;
            int at = bodyStart + setBucket * bucketBytes + (int)(bit >> 3);
            data[at] |= (byte)(1 << (int)(bit & 7));

            ulong h = Fnv(data, VoxelTableAsset.HeaderSize, data.Length - VoxelTableAsset.HeaderSize);
            BitConverter.GetBytes(h).CopyTo(data, 16);
            return data;
        }

        private static ulong Fnv(byte[] d, int start, int len)
        {
            ulong h = 1469598103934665603UL;
            for (int i = start; i < start + len; i++) { h ^= d[i]; h *= 1099511628211UL; }
            return h;
        }

        [Fact]
        public void LoadsAndFindsTheSetBit()
        {
            var t = VoxelTableAsset.TryLoad(Build(2, 5, 6, 7), out string err);
            Assert.True(t != null, err);
            Assert.Equal(Buckets, t.BucketCount);
            Assert.Equal(N, t.Nx);
            Assert.True(t.TryLookup(2, 5, 6, 7));
            Assert.False(t.TryLookup(2, 6, 6, 7));
            Assert.False(t.TryLookup(1, 5, 6, 7));
        }

        [Fact]
        public void OutOfRangeIsFalse()
        {
            var t = VoxelTableAsset.TryLoad(Build(2, 5, 6, 7), out _);
            Assert.NotNull(t);
            Assert.False(t.TryLookup(2, 16, 0, 0));
            Assert.False(t.TryLookup(2, 0, 16, 0));
            Assert.False(t.TryLookup(2, 0, 0, 16));
            Assert.False(t.TryLookup(4, 0, 0, 0));
        }

        [Fact]
        public void MetersMapToTheSameCell()
        {
            var t = VoxelTableAsset.TryLoad(Build(2, 5, 6, 7), out _);
            Assert.NotNull(t);
            // cell (5,6,7) 的中心：x = -2 + (5+0.5)*0.25 = -0.625；y = -2 + 6.5*0.25 = -0.375；z = -2 + 7.5*0.25 = -0.125
            Assert.True(t.TryLookupMeters(2, -0.625, -0.375, -0.125, out bool hit) && hit);
            Assert.True(t.TryLookupMeters(2, -0.6, -0.4, -0.1, out hit) && hit);
            Assert.False(t.TryLookupMeters(2, 3.0, 0, 0, out _));   // 出域
        }

        [Fact]
        public void CorruptHashRejected()
        {
            var data = Build(2, 5, 6, 7);
            data[data.Length - 1] ^= 0xFF;
            Assert.Null(VoxelTableAsset.TryLoad(data, out string err));
            Assert.Equal("hash mismatch", err);
        }

        [Fact]
        public void BadMagicRejected()
        {
            var data = Build(2, 5, 6, 7);
            data[0] = (byte)'X';
            Assert.Null(VoxelTableAsset.TryLoad(data, out _));
        }
    }
}
