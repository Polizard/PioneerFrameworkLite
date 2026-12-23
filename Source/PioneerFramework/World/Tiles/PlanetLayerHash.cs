// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：6db2e16
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 层状态指纹（计划 §5.1）：**规范化二进制编码 + FNV-1a 64 位**（16 位小写十六进制）。
    ///
    /// 编码规则（与机器/区域设置无关，逐字节确定）：
    /// <list type="bullet">
    /// <item>int：4 字节小端；</item>
    /// <item>float：<c>BitConverter.SingleToInt32Bits</c> 取位模式后按 int 写；**-0 先归一到 +0**；</item>
    /// <item>字符串：UTF-8 字节长度（int）+ 字节本身；</item>
    /// <item>列表：元素个数（int）+ 逐元素；定序列表不排序（顺序本身就是状态）。</item>
    /// </list>
    /// NaN / ±Inf **不在这里拒绝**——由 <see cref="PlanetTileRules"/> 先拒（哈希只负责确定性编码）。
    ///
    /// 两枚指纹：
    /// <list type="bullet">
    /// <item><see cref="GeometryHash"/>：顶点（x,y,z）+ 顶点偏移 + 邻居偏移 + 邻居值（tileId,layerId）+ averageTileSize；</item>
    /// <item><see cref="StateHash"/>：几何 + 身份（LayerId / DefName / Radius / Origin / ViewCenter / ViewAngle）+ 逐格数据。</item>
    /// </list>
    /// 两枚用不同首字节（'G' / 'S'）做域分隔，互不可比。
    /// </summary>
    public static class PlanetLayerHash
    {
        /// <summary>几何指纹（16 位小写十六进制）。</summary>
        public static string GeometryHash(PlanetLayerState state)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            Fnv1a64 hash = Fnv1a64.Create();
            hash.WriteByte((byte)'G');
            WriteGeometry(ref hash, state);
            return hash.ToHex();
        }

        /// <summary>状态指纹（16 位小写十六进制）：几何 + 身份 + 逐格数据。</summary>
        public static string StateHash(PlanetLayerState state)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }
            Fnv1a64 hash = Fnv1a64.Create();
            hash.WriteByte((byte)'S');
            WriteGeometry(ref hash, state);
            hash.WriteInt(state.LayerId);
            hash.WriteString(state.DefName ?? string.Empty);
            hash.WriteFloat(state.Radius);
            hash.WritePoint(state.Origin);
            hash.WritePoint(state.ViewCenter);
            hash.WriteFloat(state.ViewAngle);
            IReadOnlyList<TileCellState> cells = state.Cells ?? Array.Empty<TileCellState>();
            hash.WriteInt(cells.Count);
            for (int i = 0; i < cells.Count; i++)
            {
                WriteCell(ref hash, cells[i]);
            }
            return hash.ToHex();
        }

        private static void WriteGeometry(ref Fnv1a64 hash, PlanetLayerState state)
        {
            IReadOnlyList<TileVec3> vertices = state.Vertices ?? Array.Empty<TileVec3>();
            hash.WriteInt(vertices.Count);
            for (int i = 0; i < vertices.Count; i++)
            {
                hash.WritePoint(vertices[i]);
            }
            IReadOnlyList<int> vertexOffsets = state.VertexOffsets ?? Array.Empty<int>();
            hash.WriteInt(vertexOffsets.Count);
            for (int i = 0; i < vertexOffsets.Count; i++)
            {
                hash.WriteInt(vertexOffsets[i]);
            }
            IReadOnlyList<int> neighborOffsets = state.NeighborOffsets ?? Array.Empty<int>();
            hash.WriteInt(neighborOffsets.Count);
            for (int i = 0; i < neighborOffsets.Count; i++)
            {
                hash.WriteInt(neighborOffsets[i]);
            }
            IReadOnlyList<PlanetTileRef> neighbors = state.Neighbors ?? Array.Empty<PlanetTileRef>();
            hash.WriteInt(neighbors.Count);
            for (int i = 0; i < neighbors.Count; i++)
            {
                hash.WriteInt(neighbors[i].TileId);
                hash.WriteInt(neighbors[i].LayerId);
            }
            hash.WriteFloat(state.AverageTileSize);
            WriteTagSection(ref hash, state);
        }

        /// <summary>
        /// P-3 tag 段（GeometryHash 与 StateHash 共用；在 avg 之后**按需追加**）：
        /// 全部格都是默认 tag ⇒ 一个字节都不写（旧层/旧档的 GeometryHash/StateHash 与旧算法逐位相同）；
        /// 只要存在非默认 tag ⇒ 写 'T' + 逐格 tag 串（按 tile 顺序）+ 各 tag 的 avg 表（tag Ordinal 排序、float 位模式）。
        /// 因此任意 Tag 变化（含改为另一非默认 tag）与 tag 分组变化都会改变两枚指纹；默认/非默认互换同样改变。
        /// </summary>
        private static void WriteTagSection(ref Fnv1a64 hash, PlanetLayerState state)
        {
            IReadOnlyList<TileCellState> cells = state.Cells ?? Array.Empty<TileCellState>();
            bool anyNonDefault = false;
            for (int i = 0; i < cells.Count; i++)
            {
                TileCellState? cell = cells[i];
                if (cell != null && !PlanetTileTags.IsDefault(cell.Tag))
                {
                    anyNonDefault = true;
                    break;
                }
            }
            if (!anyNonDefault)
            {
                return;
            }
            hash.WriteByte((byte)'T');
            hash.WriteInt(cells.Count);
            for (int i = 0; i < cells.Count; i++)
            {
                TileCellState? cell = cells[i];
                hash.WriteString(cell == null ? string.Empty : (cell.Tag ?? string.Empty));
            }
            IReadOnlyDictionary<string, float> byTag = PlanetTileGeometry.AverageTileSizeByTag(state);
            System.Collections.Generic.List<string> keys = PlanetTileTags.SortedKeys(byTag);
            hash.WriteInt(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                hash.WriteString(keys[i]);
                hash.WriteFloat(byTag[keys[i]]);
            }
        }

        private static void WriteCell(ref Fnv1a64 hash, TileCellState? cell)
        {
            if (cell == null)
            {
                hash.WriteByte((byte)'n');
                return;
            }
            hash.WriteByte((byte)'c');
            hash.WriteInt(cell.TileId);
            hash.WriteInt(cell.LayerId);
            hash.WriteInt(cell.BiomeShortHash);
            hash.WriteFloat(cell.Elevation);
            hash.WriteInt(cell.Hilliness);
            hash.WriteFloat(cell.Temperature);
            hash.WriteFloat(cell.Rainfall);
            hash.WriteFloat(cell.Swampiness);
            hash.WriteFloat(cell.Pollution);
            hash.WriteInt(cell.FeatureUniqueId);
            IReadOnlyList<int> mutators = cell.Mutators ?? Array.Empty<int>();
            hash.WriteInt(mutators.Count);
            for (int i = 0; i < mutators.Count; i++)
            {
                hash.WriteInt(mutators[i]);
            }
            hash.WriteInt(cell.RiverDist);
            WriteLinks(ref hash, cell.PotentialRoads);
            WriteLinks(ref hash, cell.PotentialRivers);
        }

        private static void WriteLinks(ref Fnv1a64 hash, IReadOnlyList<TileLink>? links)
        {
            IReadOnlyList<TileLink> list = links ?? Array.Empty<TileLink>();
            hash.WriteInt(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                hash.WriteInt(list[i].NeighborId);
                hash.WriteInt(list[i].DefShortHash);
            }
        }

        /// <summary>FNV-1a 64 位（offset basis 14695981039346656037；prime 1099511628211）。</summary>
        private struct Fnv1a64
        {
            private ulong hash;

            public static Fnv1a64 Create()
            {
                Fnv1a64 instance = default;
                instance.hash = 14695981039346656037UL;
                return instance;
            }

            public void WriteByte(byte value)
            {
                hash ^= value;
                hash *= 1099511628211UL;
            }

            /// <summary>int：4 字节小端。</summary>
            public void WriteInt(int value)
            {
                uint unsigned = unchecked((uint)value);
                WriteByte((byte)unsigned);
                WriteByte((byte)(unsigned >> 8));
                WriteByte((byte)(unsigned >> 16));
                WriteByte((byte)(unsigned >> 24));
            }

            /// <summary>float：位模式按 int 写；-0 归一到 +0（NaN 位模式原样保留，由校验器先拒）。</summary>
            public void WriteFloat(float value)
            {
                float normalized = value == 0f ? 0f : value;
                WriteInt(BitConverter.SingleToInt32Bits(normalized));
            }

            public void WritePoint(TileVec3 point)
            {
                WriteFloat(point.X);
                WriteFloat(point.Y);
                WriteFloat(point.Z);
            }

            public void WriteString(string value)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                WriteInt(bytes.Length);
                for (int i = 0; i < bytes.Length; i++)
                {
                    WriteByte(bytes[i]);
                }
            }

            public string ToHex() => hash.ToString("x16", CultureInfo.InvariantCulture);
        }
    }
}
