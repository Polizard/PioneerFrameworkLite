using UnityEngine;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **据点 Group 批 0（capture-replay）显示位姿的纯核心钉子**（2026-11-25）。
    ///
    /// 只钉三件运行时无法在 headless 复核的事：**缩放**（40 m 图 → 400 视图单位）、
    /// **中心对齐**（地图局部中心落在相机前方 `DisplayDistanceView` 处）、**30° 倾斜**。
    /// `Matrix4x4.TRS` 是 ECall（headless 一调即抛 `SecurityException`，见 `ShipModelRendererTests`），
    /// 所以矩阵本身不进测试；这里测的是喂给它的位姿。
    /// </summary>
    public class PFViewMapCaptureTests
    {
        const float M2V = 0.1f;   // PFView 的 MetersToView（1 m = 0.1 视图单位）

        [Fact]
        public void Pose_40x40_ScalesTo400ViewUnits()
        {
            var pose = PFViewMapCapture.ComputePose(
                new Vector3(10f, 20f, 30f), new Vector3(0f, 0f, 1f), new IntVec3(40, 1, 40));

            // 800 m 宽 ÷ 40 格 = 每格 20 m = 2 视图单位
            Assert.Equal(PFViewMapCapture.DisplaySizeMeters * M2V / 40f, pose.Scale, 4);
            Assert.Equal(2f, pose.Scale, 4);
            // 平面中心 = 相机前方 100 视图单位
            Assert.Equal(10f, pose.Position.x, 4);
            Assert.Equal(20f, pose.Position.y, 4);
            Assert.Equal(130f, pose.Position.z, 4);
            // 地图局部中心（缩放前平移回中心）
            Assert.Equal(20f, pose.MapCenter.x, 4);
            Assert.Equal(0f, pose.MapCenter.y, 4);
            Assert.Equal(20f, pose.MapCenter.z, 4);
            Assert.Equal(30f, pose.TiltDeg, 4);
        }

        [Fact]
        public void Pose_UsesLongestSide_40x60()
        {
            var pose = PFViewMapCapture.ComputePose(
                Vector3.zero, Vector3.forward, new IntVec3(40, 1, 60));

            // 长边 60 决定缩放，短边不被裁（整张图都进 80 单位）
            Assert.Equal(PFViewMapCapture.DisplaySizeMeters * M2V / 60f, pose.Scale, 4);
            Assert.True(pose.Scale * 60f <= PFViewMapCapture.DisplaySizeMeters * M2V + 1e-3f);
        }

        [Fact]
        public void Pose_ZeroSize_FallsBackToUnit()
        {
            var pose = PFViewMapCapture.ComputePose(
                Vector3.zero, Vector3.forward, new IntVec3(0, 1, 0));

            // 不除零：maxSide 兜底 1 ⇒ 800 m / 1 格
            Assert.Equal(PFViewMapCapture.DisplaySizeMeters * M2V, pose.Scale, 4);
            Assert.Equal(0f, pose.MapCenter.x, 4);
            Assert.Equal(0f, pose.MapCenter.z, 4);
        }

        [Fact]
        public void Pose_DistanceIs100ViewUnits()
        {
            var pose = PFViewMapCapture.ComputePose(
                new Vector3(5f, 6f, 7f), new Vector3(0f, 0f, 1f), new IntVec3(40, 1, 40));

            Assert.Equal(PFViewMapCapture.DisplayDistanceView, pose.Position.z - 7f, 4);
        }

        [Fact]
        public void Pose_EntireMapFitsCameraView()
        {
            var pose = PFViewMapCapture.ComputePose(
                Vector3.zero, Vector3.forward, new IntVec3(40, 1, 40));

            // PFView 相机 fov=45°：100 单位处的可见宽度 ≈ 82.8 单位 ⇒ 80 单位整图进画。
            float visible = 2f * PFViewMapCapture.DisplayDistanceView * Mathf.Tan(22.5f * Mathf.Deg2Rad);
            Assert.True(pose.Scale * 40f < visible, $"80 单位宽必须小于视场 {visible:F1}");
        }

        [Fact]
        public void Pose_TiltIsThirtyDegrees()
        {
            var pose = PFViewMapCapture.ComputePose(
                Vector3.zero, Vector3.forward, new IntVec3(40, 1, 40));

            Assert.Equal(30f, pose.TiltDeg, 4);
        }
    }
}
