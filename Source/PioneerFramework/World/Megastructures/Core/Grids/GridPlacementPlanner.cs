using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 一个组在“展示空间”里的摆放方案：位置 + 朝向 + 统一尺寸（米）。
    ///
    /// 为什么按组而不是按格：
    /// - 渲染端（PFView）拿到的是一个 Mesh + 一个 TRS 变换，再按 SizeMeters 统一缩放；
    /// - 格子之间的相对位置已经在 Mesh 顶点里，不需要逐格再出条目；
    /// - 逐格出条目会让拾取与剔除变复杂，收益为零。
    /// </summary>
    public sealed class GridPlacementPlan
    {
        public int GroupId { get; set; }

        /// <summary>组中心（图层局部坐标）。</summary>
        public DVector3 Position { get; set; }

        /// <summary>组朝向。</summary>
        public RotationData Rotation { get; set; } = RotationData.Identity;

        /// <summary>网格的包围半径（米）：渲染端用它作为统一缩放，保证格子边长为 1 单位时的视觉尺寸。</summary>
        public double SizeMeters { get; set; }

        /// <summary>参与计算的有效格数（供日志与测试断言）。</summary>
        public int CellCount { get; set; }
    }

    /// <summary>
    /// 把“拓扑 + 帧来源”规划成展示条目。纯函数，不依赖 Unity。
    ///
    /// 计算规则：
    /// - 位置 = 组的偏移（组的旋转已经体现在帧里的朝向上，这里不再重复旋转）；
    /// - 朝向 = 组朝向 × 第一格的局部朝向（组内本来应当刚性，取首格即可）；
    /// - SizeMeters = 2 × 该组所有格子“到组中心的最大切向距离”，再乘以格边与组缩放；
    ///   这样渲染端用 UnifomScale = SizeMeters 时，格子的实际边长 = cellSize × 组缩放。
    ///
    /// 错误码：NullTopology / NullGroup / NullFrameSource / NullCell / NoLeftCells / InvalidCellSize
    /// </summary>
    public static class GridPlacementPlanner
    {
        public static bool TryPlan(GridTopology topology, GridGroup group, IGridFrameSource source,
                                   double cellSize, out List<GridPlacementPlan>? plan, out string? error)
        {
            plan = null;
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
            if (cellSize <= 0)
            {
                error = "InvalidCellSize";
                return false;
            }
            if (group.Cells.Count == 0)
            {
                error = "NoLeftCells";
                return false;
            }

            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;
            RotationData firstRotation = RotationData.Identity;
            bool first = true;
            foreach (int index in group.Cells)
            {
                GridCell? cell = topology.Cell(index);
                if (cell == null)
                {
                    error = "NullCell:" + index;
                    return false;
                }
                if (!source.TryGetLocalFrame(cell, out DVector3 local, out RotationData rot, out error))
                {
                    return false;
                }
                if (first)
                {
                    firstRotation = rot;
                    first = false;
                }
                // 组内局部坐标 → 组坐标：位置按组缩放，朝向不参与（缩放是整体的）
                DVector3 p = group.Offset + group.Rotation.Rotate(local * group.Scale);
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y;
                if (p.y > maxY) maxY = p.y;
            }

            double dx = (maxX - minX) * 0.5 + cellSize * 0.5;
            double dy = (maxY - minY) * 0.5 + cellSize * 0.5;
            double size = 2.0 * Math.Max(dx, dy);

            plan = new List<GridPlacementPlan>
            {
                new GridPlacementPlan
                {
                    GroupId = group.Id,
                    Position = group.Offset,
                    Rotation = group.Rotation * firstRotation,
                    SizeMeters = size,
                    CellCount = group.Cells.Count
                }
            };
            return true;
        }
    }
}
