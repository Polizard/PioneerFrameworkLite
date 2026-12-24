using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 多格建筑的占地（宽 × 高，单位：格），以及 90° 旋转的整数倍。
    /// 正方形格子下，旋转 90° 后占地宽高互换，格距不变——这正是"正方形格"的意义。
    /// </summary>
    public sealed class GridFootprint
    {
        public int Width { get; set; } = 1;
        public int Height { get; set; } = 1;

        /// <summary>旋转 90° 的次数，0..3；只允许 90° 整数倍，保证格子对齐。</summary>
        public int RotationQuarters { get; set; }

        /// <summary>旋转后实际占用的宽（奇数象限时与 Height 互换）。</summary>
        public int EffectiveWidth => RotationQuarters % 2 == 0 ? Width : Height;

        /// <summary>旋转后实际占用的高。</summary>
        public int EffectiveHeight => RotationQuarters % 2 == 0 ? Height : Width;
    }

    /// <summary>
    /// 一个多格建筑实例：锚点为旋转后占地的左上格，向 +X/+Y 铺开 EffectiveWidth × EffectiveHeight。
    /// </summary>
    public sealed class GridBuilding
    {
        public string Id { get; set; } = "";
        public string DefName { get; set; } = "";
        public int Group { get; set; } = -1;
        public int AnchorX { get; set; }
        public int AnchorY { get; set; }
        public GridFootprint Footprint { get; set; } = new GridFootprint();
    }

    /// <summary>
    /// 多格建筑的占地计算与占用校验（纯逻辑，不依赖 Unity/渲染）。
    /// 校验规则：
    ///   InvalidFootprint   宽或高 &lt;= 0，或旋转不是 0..3
    ///   MissingId          Id 为空或重复
    ///   UnknownGroup       组号不存在
    ///   MissingCell        占地内有格子不在该组（越界/跨组）
    ///   Overlap            两个建筑占用同一格
    /// </summary>
    public static class GridOccupancy
    {
        public static bool TryGetCells(GridBuilding building, List<GridCell> outCells, out string? error)
        {
            error = null;
            if (outCells == null)
            {
                error = "NullCells";
                return false;
            }
            outCells.Clear();
            if (building == null)
            {
                error = "NullBuilding";
                return false;
            }
            GridFootprint fp = building.Footprint;
            if (fp == null || fp.Width <= 0 || fp.Height <= 0)
            {
                error = "InvalidFootprint";
                return false;
            }
            if (fp.RotationQuarters < 0 || fp.RotationQuarters > 3)
            {
                error = "InvalidFootprint";
                return false;
            }
            int w = fp.EffectiveWidth;
            int h = fp.EffectiveHeight;
            for (int dx = 0; dx < w; dx++)
            {
                for (int dy = 0; dy < h; dy++)
                {
                    outCells.Add(new GridCell
                    {
                        X = building.AnchorX + dx,
                        Y = building.AnchorY + dy,
                        Group = building.Group
                    });
                }
            }
            return true;
        }

        public static bool Validate(GridTopology topology, IReadOnlyList<GridBuilding> buildings, out string? error)
        {
            error = null;
            if (topology == null)
            {
                error = "NullTopology";
                return false;
            }
            if (buildings == null || buildings.Count == 0)
            {
                return true;
            }
            // (group,x,y) → 拓扑中的格子索引
            var index = new Dictionary<(int g, int x, int y), int>();
            for (int i = 0; i < topology.Cells.Count; i++)
            {
                GridCell c = topology.Cells[i];
                index[(c.Group, c.X, c.Y)] = i;
            }
            var occupied = new Dictionary<int, string>(); // cellIndex → buildingId
            var ids = new HashSet<string>();
            foreach (GridBuilding b in buildings)
            {
                if (string.IsNullOrWhiteSpace(b.Id))
                {
                    error = "MissingId";
                    return false;
                }
                if (!ids.Add(b.Id))
                {
                    error = "DuplicateId:" + b.Id;
                    return false;
                }
                if (b.Group < 0 || topoGroup(topology, b.Group) == null)
                {
                    error = "UnknownGroup:" + b.Group;
                    return false;
                }
                var cells = new List<GridCell>();
                if (!TryGetCells(b, cells, out error))
                {
                    return false;
                }
                foreach (GridCell c in cells)
                {
                    int cellIndex;
                    if (!index.TryGetValue((c.Group, c.X, c.Y), out cellIndex))
                    {
                        error = "MissingCell:" + c.Group + "," + c.X + "," + c.Y;
                        return false;
                    }
                    string other;
                    if (occupied.TryGetValue(cellIndex, out other))
                    {
                        error = "Overlap:" + other + "/" + b.Id;
                        return false;
                    }
                    occupied[cellIndex] = b.Id;
                }
            }
            return true;
        }

        private static GridGroup? topoGroup(GridTopology topology, int id)
        {
            for (int i = 0; i < topology.Groups.Count; i++)
            {
                if (topology.Groups[i].Id == id)
                {
                    return topology.Groups[i];
                }
            }
            return null;
        }
    }
}
