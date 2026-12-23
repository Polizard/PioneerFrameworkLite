// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：6db2e16
using System;
using System.Collections.Generic;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 三维点（float，位模式精确比较）。瓦片几何用它表示：
    /// <list type="bullet">
    /// <item><see cref="TileShape"/> 里的顶点单位是**米**（与 PFL <c>IArtificialSurfaceGeometry</c> 同单位）；</item>
    /// <item><see cref="PlanetLayerState"/> 里的顶点单位是**世界单位**（= 米 × unitsPerMeter，写层时由对账/写入方负责换算）。</item>
    /// </list>
    /// 纯值类型，零引擎依赖。
    /// </summary>
    public readonly record struct TileVec3(float X, float Y, float Z)
    {
        /// <summary>三个分量都是有限数（NaN / ±Inf 不算）。</summary>
        public bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);

        /// <summary>
        /// 规范化：把 -0 归一到 +0（其余位模式不动，NaN 原样保留）。
        /// 用途：几何点 key 的"精确位比较"必须让 -0 与 +0 视为同一个点。
        /// </summary>
        public TileVec3 Normalized()
            => new TileVec3(X == 0f ? 0f : X, Y == 0f ? 0f : Y, Z == 0f ? 0f : Z);
    }

    /// <summary>
    /// 规范化点 key：把 <see cref="TileVec3"/> 的三分量按位存成 int（-0 已归一到 +0），
    /// 用于"共享边推导"的精确比对（不做容差/焊接）。
    /// 可哈希、可全序排序（按三个 int 位模式排序，仅用于得到稳定 key，不表示几何大小关系）。
    /// </summary>
    public readonly struct TilePointKey : IEquatable<TilePointKey>, IComparable<TilePointKey>
    {
        private readonly int xBits;
        private readonly int yBits;
        private readonly int zBits;

        private TilePointKey(int xBits, int yBits, int zBits)
        {
            this.xBits = xBits;
            this.yBits = yBits;
            this.zBits = zBits;
        }

        /// <summary>点的规范化 key（-0 → +0 后取位模式；NaN 不拒绝，这里只编码）。</summary>
        public static TilePointKey Of(TileVec3 point)
        {
            TileVec3 normalized = point.Normalized();
            return new TilePointKey(
                BitConverter.SingleToInt32Bits(normalized.X),
                BitConverter.SingleToInt32Bits(normalized.Y),
                BitConverter.SingleToInt32Bits(normalized.Z));
        }

        public bool Equals(TilePointKey other)
            => xBits == other.xBits && yBits == other.yBits && zBits == other.zBits;

        public override bool Equals(object? obj) => obj is TilePointKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = xBits;
                hash = (hash * 397) ^ yBits;
                hash = (hash * 397) ^ zBits;
                return hash;
            }
        }

        public int CompareTo(TilePointKey other)
        {
            int compare = xBits.CompareTo(other.xBits);
            if (compare != 0)
            {
                return compare;
            }
            compare = yBits.CompareTo(other.yBits);
            return compare != 0 ? compare : zBits.CompareTo(other.zBits);
        }

        public override string ToString()
            => xBits.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)
             + ":" + yBits.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)
             + ":" + zBits.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 瓦片形状：任意 ≥3 顶点的异形多边形（**米制**，与 PFL <c>IArtificialSurfaceGeometry</c> 同单位）。
    /// 顶点顺序即多边形周界顺序：边 k = (顶点 k → 顶点 (k+1) % n)；邻接缺省按"共享边"推导，
    /// 推导时用 <see cref="PointKey"/>（位模式精确相等，-0 与 +0 同点）。
    ///
    /// 本类型只装数据、只做精确提取；"≥3 顶点 / 有限 / 首点扇形不退化"等判据在
    /// <see cref="PlanetTileRules"/> 与 <see cref="PlanetTileDraft"/> 里一次列全，构造不抛几何错误。
    /// </summary>
    public sealed class TileShape
    {
        private readonly TileVec3[] vertices;

        public TileShape(IReadOnlyList<TileVec3> vertices)
        {
            if (vertices == null)
            {
                throw new ArgumentNullException(nameof(vertices));
            }
            this.vertices = new TileVec3[vertices.Count];
            for (int i = 0; i < vertices.Count; i++)
            {
                this.vertices[i] = vertices[i];
            }
        }

        public int VertexCount => vertices.Length;

        public IReadOnlyList<TileVec3> Vertices => vertices;

        public TileVec3 Vertex(int index) => vertices[index];

        /// <summary>该顶点的规范化点 key（共享边推导用）。</summary>
        public TilePointKey PointKey(int index) => TilePointKey.Of(vertices[index]);

        /// <summary>
        /// 米 → 世界单位的换算（× unitsPerMeter，结果转 float）。返回新数组，不改本对象。
        /// unitsPerMeter 必须有限且 &gt; 0，否则抛（不兜底）。
        /// </summary>
        public TileVec3[] ToWorldVertices(double unitsPerMeter)
        {
            if (!(unitsPerMeter > 0.0) || double.IsNaN(unitsPerMeter) || double.IsInfinity(unitsPerMeter))
            {
                throw new ArgumentOutOfRangeException(nameof(unitsPerMeter), "unitsPerMeter 必须是有限正数");
            }
            TileVec3[] world = new TileVec3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                world[i] = new TileVec3(
                    (float)(vertices[i].X * unitsPerMeter),
                    (float)(vertices[i].Y * unitsPerMeter),
                    (float)(vertices[i].Z * unitsPerMeter));
            }
            return world;
        }
    }
}
