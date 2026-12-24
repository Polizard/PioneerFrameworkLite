using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 网格几何产物：纯数据，不依赖 Unity。
    /// 顶点是“图层局部坐标”（已叠加组变换），索引是三角形列表。
    /// 渲染层只需要把这两个数组塞进 Mesh 即可。
    /// </summary>
    public sealed class GridMeshData
    {
        /// <summary>顶点（图层局部坐标）。</summary>
        public List<DVector3> Vertices { get; } = new List<DVector3>();

        /// <summary>三角形索引（每 3 个一组）。</summary>
        public List<int> Indices { get; } = new List<int>();

        /// <summary>UV（与顶点一一对应，范围 0..1 表示格内坐标）。</summary>
        public List<(double U, double V)> Uvs { get; } = new List<(double, double)>();

        public int TriangleCount => Indices.Count / 3;
    }

    /// <summary>
    /// 把“拓扑 + 帧来源”变成可渲染的三角形。
    ///
    /// 约定：
    /// - 每个格子生成一个四边形（两个三角形），不共享顶点：格子之间本来就可能不共面，
    ///   共享顶点会强行平均朝向，反而扭曲曲面；
    /// - 四边形四角 = 格子中心 ± 半格（沿来源给出的朝向）；
    /// - 朝向由帧来源决定，所以平面、圆柱、球面、任意逐格帧都用同一段代码。
    ///
    /// 复杂度：O(n)（n = 格数），每次生成 4 顶点 / 6 索引 / 4 UV。
    /// 错误码：NullTopology / NullGroup / NullCell / NoFrame:x,y / NullFrameSource
    /// </summary>
    public static class GridMeshBuilder
    {
        /// <summary>
        /// 生成格子四边形。
        /// </summary>
        /// <param name="cellSize">格边在“组内局部单位”里的长度。</param>
        /// <param name="inset">向内收缩比例（0 = 格子正好填满；0.1 = 四边各缩 10%）。</param>
        public static bool TryBuild(GridTopology topology, GridGroup group, IGridFrameSource source,
                                    double cellSize, double inset,
                                    out GridMeshData? mesh, out string? error)
            => TryBuild(topology, group, source, cellSize, cellSize, inset, out mesh, out error);

        /// <summary>
        /// 生成矩形格子（宽 × 高可不同）。面板规划里格子是 RectW×RectH 的矩形，
        /// 方形近似会与旧格子对不齐，所以显式支持两个尺寸。
        /// </summary>
        /// <param name="cellWidth">格宽（组内局部单位）。</param>
        /// <param name="cellHeight">格高（组内局部单位）。</param>
        /// <param name="inset">向内收缩比例（0 = 正好填满，四边各缩 inset）。</param>
        public static bool TryBuild(GridTopology topology, GridGroup group, IGridFrameSource source,
                                    double cellWidth, double cellHeight, double inset,
                                    out GridMeshData? mesh, out string? error)
        {
            mesh = null;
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
            if (cellWidth <= 0 || cellHeight <= 0)
            {
                error = "InvalidCellSize";
                return false;
            }
            double shrink = 1.0 - Math.Clamp(inset, 0.0, 0.9);
            double halfW = cellWidth * 0.5 * shrink;
            double halfH = cellHeight * 0.5 * shrink;
            var data = new GridMeshData();

            foreach (int index in group.Cells)
            {
                GridCell? cell = topology.Cell(index);
                if (cell == null)
                {
                    error = "NullCell:" + index;
                    return false;
                }
                if (!source.TryGetLocalFrame(cell, out DVector3 local, out RotationData localRot, out error))
                {
                    return false;
                }
                // 组变换叠加：位置 = 偏移 + 旋转×(局部×缩放)；朝向 = 组旋转×局部旋转
                DVector3 center = group.Offset + group.Rotation.Rotate(local * group.Scale);
                RotationData rot = group.Rotation * localRot;

                // 格子自身的两个切向轴（局部 X / Y），长度按格边缩放
                DVector3 ax = rot.Rotate(new DVector3(halfW * group.Scale, 0, 0));
                DVector3 ay = rot.Rotate(new DVector3(0, halfH * group.Scale, 0));

                int baseIndex = data.Vertices.Count;
                data.Vertices.Add(center - ax - ay);
                data.Vertices.Add(center + ax - ay);
                data.Vertices.Add(center + ax + ay);
                data.Vertices.Add(center - ax + ay);

                data.Uvs.Add((0, 0));
                data.Uvs.Add((1, 0));
                data.Uvs.Add((1, 1));
                data.Uvs.Add((0, 1));

                data.Indices.Add(baseIndex + 0);
                data.Indices.Add(baseIndex + 1);
                data.Indices.Add(baseIndex + 2);
                data.Indices.Add(baseIndex + 0);
                data.Indices.Add(baseIndex + 2);
                data.Indices.Add(baseIndex + 3);
            }

            mesh = data;
            return true;
        }
    }
}
