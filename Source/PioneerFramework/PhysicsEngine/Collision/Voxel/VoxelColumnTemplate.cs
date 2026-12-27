namespace PioneerFramework
{
    /// <summary>
    /// Map → 体素列的模板（§8.4，纯函数，不引用 Verse 类型）。
    ///
    /// 每一列（一个 Map 格）按三件事填充：
    ///   地板 → z = 0（1 m）
    ///   墙   → z = 1..4（4 m）
    ///   屋顶 → z = 5（1 m）
    /// 总高 6 m，固定在模板里（§8.7：z 暂不独立成参数）。
    ///
    /// 调用方（后端）只负责把 Map 格翻译成三个 bool；
    /// 这一段没有 Map、没有 part、没有 Verse 依赖，可直接单测。
    /// </summary>
    public static class VoxelColumnTemplate
    {
        public const int FloorHeight = 1;
        public const int WallHeight = 4;
        public const int RoofHeight = 1;
        public const int TotalHeight = FloorHeight + WallHeight + RoofHeight;   // 6

        public const int WallStart = FloorHeight;                    // 1
        public const int RoofZ = FloorHeight + WallHeight;           // 5

        /// <summary>一列的三要素。</summary>
        public readonly struct Column
        {
            public readonly bool Floor, Wall, Roof;
            public Column(bool floor, bool wall, bool roof) { Floor = floor; Wall = wall; Roof = roof; }
        }

        /// <summary>把一列写进网格（<paramref name="x"/>, <paramref name="y"/> 是网格列坐标）。</summary>
        public static void Fill(VoxelGrid grid, int x, int y, Column column)
        {
            if (grid == null) return;

            if (column.Floor) grid.SetCell(x, y, 0, true, VoxelGrid.TagFloor);

            if (column.Wall)
                for (int dz = 0; dz < WallHeight; dz++)
                    grid.SetCell(x, y, WallStart + dz, true, VoxelGrid.TagWall);

            if (column.Roof) grid.SetCell(x, y, RoofZ, true, VoxelGrid.TagRoof);
        }

        /// <summary>整张网格按列填充（<paramref name="columns"/> 长度必须 = nx*ny，索引 y*nx+x）。</summary>
        public static VoxelGrid Build(int nx, int ny, Column[] columns)
        {
            if (nx <= 0 || ny <= 0 || columns == null || columns.Length != nx * ny) return null;
            var grid = VoxelGrid.Build(new bool[nx * ny * TotalHeight], nx, ny, TotalHeight);
            if (grid == null) return null;
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    Fill(grid, x, y, columns[y * nx + x]);
            return grid;
        }
    }
}
