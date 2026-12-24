using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 位姿合成：把“节点位姿”和“组内局部位姿”合成为最终位姿。
    ///
    /// 语义固定为：先旋转/缩放局部，再叠加节点变换（右乘）：
    ///   position = nodePosition + nodeRotation × localPosition
    ///   rotation = nodeRotation × localRotation
    ///
    /// 单独抽出来是为了能在无 Unity 环境里测：
    /// 渲染端（PFView）与建造界面都必须用同一套合成规则，否则 3D 与 2D 会错位。
    /// </summary>
    public static class GridPoseComposer
    {
        /// <summary>合成位置与朝向。</summary>
        public static void Compose(DVector3 nodePosition, RotationData nodeRotation,
                                   DVector3 localPosition, RotationData localRotation,
                                   out DVector3 position, out RotationData rotation)
        {
            position = nodePosition + nodeRotation.Rotate(localPosition);
            rotation = nodeRotation * localRotation;
        }

        /// <summary>把朝向归一化（防止长链乘法累积误差导致非单位四元数）。</summary>
        public static RotationData Normalize(RotationData q)
        {
            double n = Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
            if (n <= 1e-12)
            {
                return RotationData.Identity;
            }
            return new RotationData(q.X / n, q.Y / n, q.Z / n, q.W / n);
        }
    }
}
