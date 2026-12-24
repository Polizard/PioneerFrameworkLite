using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 多格建筑的位姿解析：锚点格取世界帧，再叠加 90°×N 的旋转。
    /// 占地由 GridOccupancy 决定（旋转奇数象限时宽高互换）。
    /// </summary>
    public static class GridBuildingPlacement
    {
        /// <summary>
        /// 解析建筑的落位。
        /// 错误码：UnknownAnchor / MissingCell:组,x,y / InvalidFootprint / 以及帧源返回的错误。
        /// </summary>
        public static bool TryResolve(GridTopology topology, GridGroup group, IGridFrameSource source,
                                      GridBuilding building,
                                      out List<GridCell> cells, out DVector3 position,
                                      out RotationData rotation, out string? error)
        {
            cells = new List<GridCell>();
            position = new DVector3(0, 0, 0);
            rotation = RotationData.Identity;
            error = null;
            if (topology == null)
            {
                error = "NullTopology";
                return false;
            }
            if (group == null)
            {
                error = "NullGroup";
                return false;
            }
            if (source == null)
            {
                error = "NullFrameSource";
                return false;
            }
            if (building == null)
            {
                error = "NullBuilding";
                return false;
            }

            var index = new Dictionary<(int g, int x, int y), GridCell>();
            for (int i = 0; i < topology.Cells.Count; i++)
            {
                GridCell c = topology.Cells[i];
                index[(c.Group, c.X, c.Y)] = c;
            }

            var specCells = new List<GridCell>();
            if (!GridOccupancy.TryGetCells(building, specCells, out error))
            {
                return false;
            }
            foreach (GridCell s in specCells)
            {
                GridCell? real;
                if (!index.TryGetValue((s.Group, s.X, s.Y), out real) || real == null)
                {
                    error = "MissingCell:" + s.Group + "," + s.X + "," + s.Y;
                    return false;
                }
                cells.Add(real);
            }

            GridCell? anchor;
            if (!index.TryGetValue((building.Group, building.AnchorX, building.AnchorY), out anchor)
                || anchor == null)
            {
                error = "UnknownAnchor:" + building.Group + "," + building.AnchorX + "," + building.AnchorY;
                return false;
            }

            if (!GridPlacement.TryResolve(topology, group, anchor, source,
                    out position, out RotationData anchorRot, out error))
            {
                return false;
            }
            int quarters = building.Footprint != null ? building.Footprint.RotationQuarters : 0;
            quarters = ((quarters % 4) + 4) % 4;
            // 绕锚点局部 Z 轴（法线方向）旋转；90° 整数倍保证格子仍对齐
            rotation = quarters == 0
                ? anchorRot
                : anchorRot * RotationData.AxisAngle(new DVector3(0, 0, 1), quarters * Math.PI / 2.0);
            return true;
        }
    }
}
