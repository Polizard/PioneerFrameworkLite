using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>一个面板（面规划的最小单位）：中心、法线、面内 X 轴。</summary>
    public sealed class SurfacePanelSpec
    {
        /// <summary>组 id：同一面板的格子共用一个组，彼此刚性。</summary>
        public int Group { get; set; }

        /// <summary>面板中心（图层局部坐标）。</summary>
        public DVector3 Center { get; set; }

        /// <summary>面板法线（单位向量，朝外）。</summary>
        public DVector3 Normal { get; set; } = new DVector3(0, 0, 1);

        /// <summary>面内切向 X（单位向量，与法线垂直）。</summary>
        public DVector3 Tangent { get; set; } = new DVector3(1, 0, 0);

        /// <summary>面板左上角显示用名称（可选）。</summary>
        public string Label { get; set; } = "";
    }

    /// <summary>面板内的一个格子：面内坐标 + 绕法线的旋转角。</summary>
    public sealed class SurfacePanelCellSpec
    {
        public int Group { get; set; }

        /// <summary>面内 X（沿 Tangent）。</summary>
        public double X { get; set; }

        /// <summary>面内 Y（沿 Normal × Tangent）。</summary>
        public double Y { get; set; }

        /// <summary>格子绕法线的旋转角（度）。</summary>
        public double AngleDeg { get; set; }
    }

    /// <summary>
    /// 把“面板 + 面板内格子”转成 PFL 的通用层：
    /// <see cref="GridTopology"/>（拓扑身份）+ <see cref="ExplicitFrameSource"/>（真实几何）。
    ///
    /// 关键取舍：格子坐标只用整数格子**当身份**（同组内唯一即可），
    /// 真实位置/朝向由 ExplicitFrameSource 给出。这样：
    /// - 不必把任意形状的面板硬塞进方格邻接规则；
    /// - 面板内部任意行列/扇形/交错布点都能表达；
    /// - 渲染与建造仍走同一套 GridMeshBuilder / GridBuildQueue。
    ///
    /// 错误码：NoPanels / DuplicateGroup:id / InvalidNormal:group / InvalidTangent:group /
    ///         NoCells / UnknownGroup:id / InvalidCellSize
    /// </summary>
    public static class SurfacePanelBridge
    {
        public static bool TryBuild(IReadOnlyList<SurfacePanelSpec>? panels,
                                    IReadOnlyList<SurfacePanelCellSpec>? cells,
                                    double cellSize,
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
            if (cellSize <= 0)
            {
                error = "InvalidCellSize";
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
                if (Length(panel.Normal) < 1e-9)
                {
                    error = "InvalidNormal:" + panel.Group;
                    return false;
                }
                DVector3 normal = Normalize(panel.Normal);
                DVector3 tangent = panel.Tangent - normal * Dot(panel.Tangent, normal);
                if (Length(tangent) < 1e-9)
                {
                    error = "InvalidTangent:" + panel.Group;
                    return false;
                }
                // 存归一化后的法线与切向，后续几何计算不再重复处理
                panel.Normal = normal;
                panel.Tangent = Normalize(tangent);
                byGroup[panel.Group] = panel;
            }

            var topo = new GridTopology();
            var source = new ExplicitFrameSource();
            var rowOfGroup = new Dictionary<int, int>();
            var localIndex = new Dictionary<int, int>();
            var map = new Dictionary<int, int>();
            int row = 0;
            foreach (SurfacePanelSpec panel in panels)
            {
                // 组 id 必须是稠密的 0..n-1：拓扑会按 maxGroup 补齐中间的空组
                int dense = topo.Groups.Count;
                map[panel.Group] = dense;
                topo.Groups.Add(new GridGroup { Id = dense });
                rowOfGroup[panel.Group] = row++;
                localIndex[panel.Group] = 0;
            }
            groupMap = map;

            foreach (SurfacePanelCellSpec cell in cells)
            {
                if (!byGroup.TryGetValue(cell.Group, out SurfacePanelSpec? panel))
                {
                    error = "UnknownGroup:" + cell.Group;
                    return false;
                }
                // 每个面板占一行、行间留一格空隙：X 为组内序号、Y = 面板序号 × 2。
                // 这样不同面板之间永远不会出现"格子在格子上相邻却不同组"（AdjacentSplit）。
                int index = localIndex[cell.Group]++;
                topo.Cells.Add(new GridCell { X = index, Y = rowOfGroup[cell.Group] * 2, Group = map[cell.Group] });

                DVector3 binormal = Cross(panel.Normal, panel.Tangent);
                DVector3 position = panel.Center
                                    + panel.Tangent * cell.X
                                    + binormal * cell.Y;
                double rad = cell.AngleDeg * Math.PI / 180.0;
                DVector3 forward = panel.Tangent * Math.Cos(rad) + binormal * Math.Sin(rad);
                RotationData rotation = FromBasis(forward, Cross(panel.Normal, forward), panel.Normal);
                source.Set(index, rowOfGroup[cell.Group] * 2, position, rotation);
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
            return len <= 1e-12 ? v : new DVector3(v.x / len, v.y / len, v.z / len);
        }

        /// <summary>由正交基（X/Y/Z 三轴）构造四元数；基必须是单位正交的。</summary>
        private static RotationData FromBasis(DVector3 x, DVector3 y, DVector3 z)
        {
            double m00 = x.x, m01 = y.x, m02 = z.x;
            double m10 = x.y, m11 = y.y, m12 = z.y;
            double m20 = x.z, m21 = y.z, m22 = z.z;
            double trace = m00 + m11 + m22;
            double qw, qx, qy, qz;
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
