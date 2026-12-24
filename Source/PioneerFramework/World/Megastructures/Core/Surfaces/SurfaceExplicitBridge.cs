using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 单格的显式世界帧：位置、法线、切向、面内旋转角。
    /// 适用于任何曲面（壳面板、环带、环面），由调用方负责把格子摆到正确位置。
    /// </summary>
    public sealed class SurfaceExplicitCellSpec
    {
        public int Group { get; set; }

        /// <summary>格坐标（可选）：给定时拓扑用真实格坐标，"相邻"才有意义；
        /// 未给（int.MinValue）时退化为按组内序号排一条线。</summary>
        public int GridX { get; set; } = int.MinValue;
        public int GridY { get; set; } = int.MinValue;

        public bool HasGridCoords => GridX != int.MinValue && GridY != int.MinValue;

        public DVector3 Position { get; set; }
        public DVector3 Normal { get; set; }
        public DVector3 Tangent { get; set; }
        public double AngleDeg { get; set; }
    }

    /// <summary>
    /// 显式帧桥接：把"每格一个世界帧"的描述直接变成 拓扑 + 帧源。
    /// 与 SurfacePanelBridge 的关系：那个桥只支持平面面板（中心+法线+切向），
    /// 这个桥支持任意曲面，壳面板与环带可以共用同一套下游（网格/占用/持久化）。
    ///
    /// 拓扑约定与 SurfacePanelBridge 完全一致：
    ///   每个组占一行，X = 组内序号，Y = 组序号 × 2（行间留一格，避免跨组相邻）。
    /// </summary>
    public static class SurfaceExplicitBridge
    {
        public static bool TryBuild(IReadOnlyList<SurfacePanelSpec> panels,
                                    IReadOnlyList<SurfaceExplicitCellSpec> cells,
                                    out GridTopology? topology,
                                    out ExplicitFrameSource? frames,
                                    out Dictionary<int, int>? groupMap,
                                    out string? error)
        {
            topology = null;
            frames = null;
            groupMap = null;
            error = null;
            if (panels == null || panels.Count == 0)
            {
                error = "NoPanels";
                return false;
            }
            if (cells == null || cells.Count == 0)
            {
                error = "NoCells";
                return false;
            }

            var byGroup = new Dictionary<int, SurfacePanelSpec>();
            foreach (SurfacePanelSpec panel in panels)
            {
                if (byGroup.ContainsKey(panel.Group))
                {
                    error = "DuplicateGroup:" + panel.Group;
                    return false;
                }
                byGroup[panel.Group] = panel;
            }

            var topo = new GridTopology();
            var source = new ExplicitFrameSource();
            var map = new Dictionary<int, int>();
            var rowOfGroup = new Dictionary<int, int>();
            var localIndex = new Dictionary<int, int>();
            int row = 0;
            foreach (SurfacePanelSpec panel in panels)
            {
                int dense = topo.Groups.Count;
                map[panel.Group] = dense;
                topo.Groups.Add(new GridGroup { Id = dense });
                rowOfGroup[panel.Group] = row++;
                localIndex[panel.Group] = 0;
            }
            groupMap = map;

            // 真实格坐标模式：先算每组的坐标范围，再给组分配"起始行"，
            // 保证组内相邻关系正确、组与组之间不会误判相邻。
            var extentMinX = new Dictionary<int, int>();
            var extentMinY = new Dictionary<int, int>();
            var extentMaxY = new Dictionary<int, int>();
            bool anyGridCoords = false;
            foreach (SurfaceExplicitCellSpec cell in cells)
            {
                if (!cell.HasGridCoords)
                {
                    continue;
                }
                anyGridCoords = true;
                int g = cell.Group;
                int v;
                extentMinX[g] = extentMinX.TryGetValue(g, out v) ? Math.Min(v, cell.GridX) : cell.GridX;
                extentMinY[g] = extentMinY.TryGetValue(g, out v) ? Math.Min(v, cell.GridY) : cell.GridY;
                extentMaxY[g] = extentMaxY.TryGetValue(g, out v) ? Math.Max(v, cell.GridY) : cell.GridY;
            }
            var baseY = new Dictionary<int, int>();
            int nextRow = 0;
            foreach (SurfacePanelSpec panel in panels)
            {
                int g = panel.Group;
                baseY[g] = nextRow;
                if (anyGridCoords && extentMaxY.ContainsKey(g))
                {
                    nextRow += extentMaxY[g] - extentMinY[g] + 3; // +1 空格 + 上下各 1 的余量
                }
                else
                {
                    nextRow += 2;
                }
            }
            var usedCoords = new HashSet<(int, int)>();
            int skipped = 0;

            foreach (SurfaceExplicitCellSpec cell in cells)
            {
                if (!byGroup.ContainsKey(cell.Group))
                {
                    error = "UnknownGroup:" + cell.Group;
                    return false;
                }
                int x, y;
                if (cell.HasGridCoords)
                {
                    x = cell.GridX - extentMinX[cell.Group];
                    y = baseY[cell.Group] + cell.GridY - extentMinY[cell.Group];
                }
                else
                {
                    x = localIndex[cell.Group]++;
                    y = rowOfGroup[cell.Group] * 2;
                }
                if (!usedCoords.Add((cell.Group, (x << 16) ^ (y & 0xFFFF))))
                {
                    // 单格坐标冲突只跳过这一格，不毁整片网格
                    continue;
                }
                topo.Cells.Add(new GridCell { X = x, Y = y, Group = map[cell.Group] });

                double len = Length(cell.Normal);
                if (len < 1e-9)
                {
                    error = "InvalidNormal:" + cell.Group;
                    return false;
                }
                DVector3 normal = Normalize(cell.Normal);
                DVector3 tangent = cell.Tangent - normal * Dot(cell.Tangent, normal);
                if (Length(tangent) < 1e-9)
                {
                    error = "InvalidTangent:" + cell.Group;
                    return false;
                }
                tangent = Normalize(tangent);
                double rad = cell.AngleDeg * Math.PI / 180.0;
                DVector3 forward = tangent * Math.Cos(rad) + Cross(normal, tangent) * Math.Sin(rad);
                RotationData rotation = FromBasis(forward, Cross(normal, forward), normal);
                source.Set(x, y, cell.Position, rotation);
            }

            if (!topo.Validate(out string? reason))
            {
                error = reason;
                return false;
            }
            topology = topo;
            frames = source;
            return true;
        }

        private static double Length(DVector3 v) => Math.Sqrt(Dot(v, v));

        private static double Dot(DVector3 a, DVector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        private static DVector3 Cross(DVector3 a, DVector3 b)
            => new DVector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        private static DVector3 Normalize(DVector3 v)
        {
            double len = Length(v);
            return len < 1e-12 ? v : new DVector3(v.x / len, v.y / len, v.z / len);
        }

        // 由正交基构造旋转（列向量为 X/Y/Z 轴）；与 SurfacePanelBridge 的实现保持一致。
        private static RotationData FromBasis(DVector3 x, DVector3 y, DVector3 z)
        {
            double m00 = x.x, m01 = y.x, m02 = z.x;
            double m10 = x.y, m11 = y.y, m12 = z.y;
            double m20 = x.z, m21 = y.z, m22 = z.z;
            double trace = m00 + m11 + m22;
            double qx, qy, qz, qw;
            if (trace > 0)
            {
                double s = Math.Sqrt(trace + 1.0) * 2.0;
                qw = 0.25 * s;
                qx = (m21 - m12) / s;
                qy = (m02 - m20) / s;
                qz = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2.0;
                qw = (m21 - m12) / s;
                qx = 0.25 * s;
                qy = (m01 + m10) / s;
                qz = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                double s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2.0;
                qw = (m02 - m20) / s;
                qx = (m01 + m10) / s;
                qy = 0.25 * s;
                qz = (m12 + m21) / s;
            }
            else
            {
                double s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2.0;
                qw = (m10 - m01) / s;
                qx = (m02 + m20) / s;
                qy = (m12 + m21) / s;
                qz = 0.25 * s;
            }
            double n = Math.Sqrt(qw * qw + qx * qx + qy * qy + qz * qz);
            return n <= 1e-12 ? RotationData.Identity : new RotationData(qx / n, qy / n, qz / n, qw / n);
        }
    }
}
