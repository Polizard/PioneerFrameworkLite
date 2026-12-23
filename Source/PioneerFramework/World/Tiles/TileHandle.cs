// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：3056e7f
using System;
using System.Globalization;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 草稿/批量 API 里的不透明瓦片句柄。
    /// <list type="bullet">
    /// <item>已有格：<see cref="Existing"/>(tileId) —— 句柄值 = 原 tileId（对同一份源状态稳定）；</item>
    /// <item>本批新增格：由 <see cref="PlanetTileBatch.AddTile"/> 返回（内部为负序号，只在本批内有意义）。</item>
    /// </list>
    /// 句柄只会被 <see cref="PlanetTileBatch"/> 的操作与 <see cref="TileIdRemap"/> 解释；调用方不解析它。
    /// 等值按值比较（可作字典键）。
    /// </summary>
    public readonly struct TileHandle : IEquatable<TileHandle>
    {
        /// <summary>内部值：≥ 0 = 已有格的 tileId；&lt; 0 = 本批新增句柄（-1 - 序号）。</summary>
        internal readonly int Value;

        private TileHandle(int value)
        {
            Value = value;
        }

        /// <summary>已有格的句柄（值 = 原 tileId；tileId 必须 ≥ 0）。</summary>
        public static TileHandle Existing(int tileId)
        {
            if (tileId < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(tileId), "已有格句柄的 tileId 必须 ≥ 0");
            }
            return new TileHandle(tileId);
        }

        /// <summary>本批新增句柄（序号 0,1,2… 对应内部值 -1,-2,-3…）。</summary>
        internal static TileHandle Added(int sequence) => new TileHandle(-(sequence + 1));

        public bool IsExisting => Value >= 0;

        internal bool IsAdded => Value < 0;

        internal int AddedSequence => -Value - 1;

        public bool Equals(TileHandle other) => Value == other.Value;

        public override bool Equals(object? obj) => obj is TileHandle other && Equals(other);

        public override int GetHashCode() => Value;

        public static bool operator ==(TileHandle left, TileHandle right) => left.Value == right.Value;

        public static bool operator !=(TileHandle left, TileHandle right) => left.Value != right.Value;

        public override string ToString()
            => Value >= 0
                ? "tile#" + Value.ToString(CultureInfo.InvariantCulture)
                : "new#" + AddedSequence.ToString(CultureInfo.InvariantCulture);
    }
}
