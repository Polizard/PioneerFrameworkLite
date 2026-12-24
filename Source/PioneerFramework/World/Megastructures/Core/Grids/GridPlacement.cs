using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 格子到“组内局部坐标”的映射来源。
    ///
    /// 为什么做成接口而不是枚举：
    /// 巨构表面不一定是平面或圆环，可能是任意曲面（球冠、双曲面、拼接面），
    /// 甚至由外部 mod 用数据表直接给出每个格子的局部位置与朝向。
    /// 上层（渲染、建造窗口）只认这个接口，不需要知道具体是哪种面。
    ///
    /// 约定：
    /// - 返回的是**组内局部**位置与朝向，最终世界位姿由 <see cref="GridPlacement"/> 叠加组的变换；
    /// - 失败返回 false 并给稳定错误码（不抛异常）。
    /// </summary>
    public interface IGridFrameSource
    {
        string Name { get; }

        bool TryGetLocalFrame(GridCell cell, out DVector3 position, out RotationData rotation, out string? error);
    }

    /// <summary>平面：格子铺在 XY 平面上，X 向右、Y 向上（3D 里用“右/前”两个轴），法线为 +Z。</summary>
    public sealed class PlanarFrameSource : IGridFrameSource
    {
        public double CellSize { get; set; } = 1.0;

        public string Name => "Planar";

        public bool TryGetLocalFrame(GridCell cell, out DVector3 position, out RotationData rotation, out string? error)
        {
            position = default;
            rotation = RotationData.Identity;
            error = null;
            if (cell == null)
            {
                error = "NullCell";
                return false;
            }
            if (CellSize <= 0)
            {
                error = "InvalidCellSize";
                return false;
            }
            position = new DVector3(cell.X * CellSize, cell.Y * CellSize, 0);
            return true;
        }
    }

    /// <summary>
    /// 圆柱面：绕 Y 轴卷起，弧角 = 起始角 + 列 × 角步长；每列朝向不同（用旋转表达曲率）。
    /// 单元格的“上”方向 = 径向朝外，“前”方向 = 轴向 +Y。
    /// </summary>
    public sealed class CylindricalFrameSource : IGridFrameSource
    {
        public double Radius { get; set; } = 100.0;
        public double CellSize { get; set; } = 1.0;
        public double ArcStepDeg { get; set; } = 1.5;
        public double OriginArcDeg { get; set; }

        public string Name => "Cylindrical";

        public bool TryGetLocalFrame(GridCell cell, out DVector3 position, out RotationData rotation, out string? error)
        {
            position = default;
            rotation = RotationData.Identity;
            error = null;
            if (cell == null)
            {
                error = "NullCell";
                return false;
            }
            if (Radius <= 0 || CellSize <= 0)
            {
                error = "InvalidRadiusOrCellSize";
                return false;
            }
            double deg = OriginArcDeg + cell.X * ArcStepDeg;
            double rad = deg * Math.PI / 180.0;
            rotation = RotationData.AxisAngle(new DVector3(0, 1, 0), rad);
            // 基准点 (0, 0, Radius)：绕 Y 旋转后仍在圆柱面上；Y 方向叠加格点的行偏移
            DVector3 basePoint = rotation.Rotate(new DVector3(0, 0, Radius));
            position = basePoint + new DVector3(0, cell.Y * CellSize, 0);
            return true;
        }
    }

    /// <summary>
    /// 球面：先按列给经度（绕 Y），再按行给纬度（绕局部 X），位置落在半径 R 的球面上。
    /// 用于“球壳不是平板而是曲面”的情形，或任意球冠。
    /// </summary>
    public sealed class SphericalFrameSource : IGridFrameSource
    {
        public double Radius { get; set; } = 100.0;
        public double CellSize { get; set; } = 1.0;
        public double LongitudeStepDeg { get; set; } = 1.5;
        public double LatitudeStepDeg { get; set; } = 1.5;
        public double OriginLongitudeDeg { get; set; }
        public double OriginLatitudeDeg { get; set; }

        public string Name => "Spherical";

        public bool TryGetLocalFrame(GridCell cell, out DVector3 position, out RotationData rotation, out string? error)
        {
            position = default;
            rotation = RotationData.Identity;
            error = null;
            if (cell == null)
            {
                error = "NullCell";
                return false;
            }
            if (Radius <= 0)
            {
                error = "InvalidRadius";
                return false;
            }
            double lon = (OriginLongitudeDeg + cell.X * LongitudeStepDeg) * Math.PI / 180.0;
            double lat = (OriginLatitudeDeg + cell.Y * LatitudeStepDeg) * Math.PI / 180.0;
            rotation = RotationData.AxisAngle(new DVector3(0, 1, 0), lon)
                       * RotationData.AxisAngle(new DVector3(1, 0, 0), lat);
            position = rotation.Rotate(new DVector3(0, 0, Radius));
            return true;
        }
    }

    /// <summary>
    /// 显式表：由调用方（数据表/外部 mod）直接给出每个格子的局部位置与朝向。
    /// 用于无法用公式表达的任意曲面。
    /// </summary>
    public sealed class ExplicitFrameSource : IGridFrameSource
    {
        /// <summary>键 = (X,Y) 打包；值 = 局部位置 + 朝向。</summary>
        private readonly Dictionary<long, (DVector3 Position, RotationData Rotation)> frames =
            new Dictionary<long, (DVector3, RotationData)>();

        public string Name => "Explicit";

        /// <summary>登记一个格子的局部帧；重复登记会覆盖（调用方负责决定是否允许覆盖）。</summary>
        public void Set(int x, int y, DVector3 position, RotationData rotation)
        {
            frames[Key(x, y)] = (position, rotation);
        }

        public bool TryGetLocalFrame(GridCell cell, out DVector3 position, out RotationData rotation, out string? error)
        {
            position = default;
            rotation = RotationData.Identity;
            error = null;
            if (cell == null)
            {
                error = "NullCell";
                return false;
            }
            if (!frames.TryGetValue(Key(cell.X, cell.Y), out var frame))
            {
                error = "NoFrame:" + cell.X + "," + cell.Y;
                return false;
            }
            position = frame.Position;
            rotation = frame.Rotation;
            return true;
        }

        private static long Key(int x, int y) => ((long)x << 32) | (uint)y;
    }

    /// <summary>
    /// 把“组内局部帧”叠加成最终位姿：世界 = 组变换 ∘ 局部帧。
    ///
    /// 语义（与格子拓扑的设计一致）：
    /// - 平移：组偏移 + 组旋转 × (局部位置 × 组缩放)；
    /// - 朝向：组朝向 × 局部朝向；
    /// - 组缩放是整体的，格子不单独缩放。
    ///
    /// 错误码：NullGroup / NullCell / NoFrame:n,m / InvalidCellSize 等（由 frame source 提供）。
    /// </summary>
    public static class GridPlacement
    {
        public static bool TryResolve(GridTopology topology, GridGroup group, GridCell cell,
                                      IGridFrameSource source,
                                      out DVector3 position, out RotationData rotation, out string? error)
        {
            position = default;
            rotation = RotationData.Identity;
            error = null;
            if (group == null)
            {
                error = "NullGroup";
                return false;
            }
            if (cell == null)
            {
                error = "NullCell";
                return false;
            }
            if (source == null)
            {
                error = "NullFrameSource";
                return false;
            }
            if (!source.TryGetLocalFrame(cell, out DVector3 local, out RotationData localRot, out error))
            {
                return false;
            }
            position = group.Offset + group.Rotation.Rotate(local * group.Scale);
            rotation = group.Rotation * localRot;
            return true;
        }
    }
}
