using System;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridPoseComposerTests
    {
        private static void Near(double expected, double actual, double eps = 1e-9)
        {
            Assert.True(Math.Abs(expected - actual) <= eps,
                $"期望 {expected}，实际 {actual}（差 {Math.Abs(expected - actual)}）");
        }

        /// <summary>全为恒等时，结果就是局部位姿。</summary>
        [Fact]
        public void IdentityNodeKeepsLocalPose()
        {
            GridPoseComposer.Compose(new DVector3(0, 0, 0), RotationData.Identity,
                                     new DVector3(3, 4, 5), RotationData.Identity,
                                     out DVector3 pos, out RotationData rot);
            Near(3, pos.x);
            Near(4, pos.y);
            Near(5, pos.z);
            Near(1, rot.W);
        }

        /// <summary>节点绕 Y 转 90°：局部 +X 应映射到节点空间的 -Z。</summary>
        [Fact]
        public void NodeRotationRotatesLocalPosition()
        {
            RotationData yaw90 = RotationData.AxisAngle(new DVector3(0, 1, 0), Math.PI / 2);
            GridPoseComposer.Compose(new DVector3(10, 0, 0), yaw90,
                                     new DVector3(2, 0, 0), RotationData.Identity,
                                     out DVector3 pos, out _);
            Near(10, pos.x);
            Near(0, pos.y);
            Near(-2, pos.z);
        }

        /// <summary>朝向必须相乘（先局部再节点），不是相加、也不是替换。</summary>
        [Fact]
        public void RotationsComposeMultiplicatively()
        {
            RotationData yaw90 = RotationData.AxisAngle(new DVector3(0, 1, 0), Math.PI / 2);
            RotationData pitch90 = RotationData.AxisAngle(new DVector3(1, 0, 0), Math.PI / 2);

            GridPoseComposer.Compose(new DVector3(0, 0, 0), yaw90,
                                     new DVector3(0, 0, 0), pitch90,
                                     out _, out RotationData rot);

            // 组合后，局部 +Y 应先被 pitch 转到 +Z，再被 yaw 转到 +X
            DVector3 mapped = rot.Rotate(new DVector3(0, 1, 0));
            Near(1, mapped.x, 1e-9);
            Near(0, mapped.y, 1e-9);
            Near(0, mapped.z, 1e-9);
        }

        /// <summary>长链乘法后归一化，避免非单位四元数带来的缩放漂移。</summary>
        [Fact]
        public void NormalizeKeepsUnitLength()
        {
            RotationData q = new RotationData(1.0, 1.0, 1.0, 1.0);
            RotationData n = GridPoseComposer.Normalize(q);
            double len = Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z + n.W * n.W);
            Near(1.0, len);
        }

        /// <summary>零四元数归一化 → 单位四元数（防御，不让 NaN 传下去）。</summary>
        [Fact]
        public void NormalizeZeroFallsBackToIdentity()
        {
            RotationData n = GridPoseComposer.Normalize(new RotationData(0, 0, 0, 0));
            Near(1.0, n.W);
            Near(0.0, n.X);
        }
    }
}
