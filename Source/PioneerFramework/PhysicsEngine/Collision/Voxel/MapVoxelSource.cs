using System;
using Verse;
using RimWorld;

namespace PioneerFramework
{
    /// <summary>
    /// Map → 体素列（§8.4 薄后端层）：唯一读 Verse.Map 的地方。
    ///
    /// 每格三要素（证据：`rw17` 反编译）：
    ///   墙   = map.edificeGrid[c] 且 def.IsWall
    ///   屋顶 = map.roofGrid.RoofAt(c) != null
    ///   地板 = map.terrainGrid.TerrainAt(c) != null（地形恒有，作为底板）
    ///
    /// 填充本身交给纯函数 VoxelColumnTemplate（已单测）；本类只做翻译。
    /// </summary>
    public static class MapVoxelSource
    {
        /// <summary>读整张 Map 的列三要素；<paramref name="map"/> 为空返回 null。</summary>
        public static VoxelColumnTemplate.Column[] ReadColumns(Map map)
        {
            if (map == null) return null;
            int nx = map.Size.x, nz = map.Size.z;
            if (nx <= 0 || nz <= 0) return null;

            var cols = new VoxelColumnTemplate.Column[nx * nz];
            for (int z = 0; z < nz; z++)
                for (int x = 0; x < nx; x++)
                {
                    var c = new IntVec3(x, 0, z);
                    Building edifice = map.edificeGrid[c];
                    bool wall = edifice != null && edifice.def != null && edifice.def.IsWall;
                    bool roof = map.roofGrid.RoofAt(c) != null;
                    bool floor = map.terrainGrid.TerrainAt(c) != null;
                    cols[z * nx + x] = new VoxelColumnTemplate.Column(floor, wall, roof);
                }
            return cols;
        }

        /// <summary>整张 Map → 体素网格（6 m 高）。</summary>
        public static VoxelGrid Build(Map map)
        {
            if (map == null) return null;
            var cols = ReadColumns(map);
            if (cols == null) return null;
            return VoxelColumnTemplate.Build(map.Size.x, map.Size.z, cols);
        }
    }
}
