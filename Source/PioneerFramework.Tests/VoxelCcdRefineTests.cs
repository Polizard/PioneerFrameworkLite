using System;
using PioneerFramework.Combat;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// P3（2026-11-28）：CCD 体素细化的纯采样/二分。
    /// 1D 命中函数 + 真实 `VoxelBoxCollision` 两个用例；不碰组/实体/地图。
    /// </summary>
    public class VoxelCcdRefineTests
    {
        [Fact]
        public void Sampling_FindsFirstHit_AndBinaryRefines()
        {
            var prevRel = new DVector3(100, 0, 0);
            var delta = new DVector3(-100, 0, 0);
            var groupStop = new DVector3(80, 0, 0);   // t0=0.2，尚未命中
            DVector3 stop = CombatManager.RefineStopBySampling(
                t => 100.0 - 100.0 * t <= 40.0,       // x<=40 命中 ⇒ firstYes≈0.6
                prevRel, delta, groupStop, samples: 8);
            Assert.InRange(stop.x, 39.0, 41.0);
        }

        [Fact]
        public void Sampling_NoHit_ReturnsGroupStop()
        {
            var prevRel = new DVector3(100, 0, 0);
            var delta = new DVector3(-100, 0, 0);
            var groupStop = new DVector3(80, 0, 0);
            DVector3 stop = CombatManager.RefineStopBySampling(
                _ => false, prevRel, delta, groupStop, samples: 8);
            AssertVec(groupStop, stop);
        }

        [Fact]
        public void Sampling_AlreadyHitAtGroupStop_ReturnsGroupStop()
        {
            var prevRel = new DVector3(100, 0, 0);
            var delta = new DVector3(-100, 0, 0);
            var groupStop = new DVector3(30, 0, 0);   // t0=0.7，已命中
            DVector3 stop = CombatManager.RefineStopBySampling(
                t => 100.0 - 100.0 * t <= 40.0, prevRel, delta, groupStop, samples: 8);
            AssertVec(groupStop, stop);
        }

        [Fact]
        public void VoxelBoxes_FirstOverlapAlongTranslation()
        {
            var grid = VoxelGrid.Build(Filled(1000), 10, 10, 10);
            var set = VoxelBoxSet.Of(grid);
            var prevRel = new DVector3(100, 0, 0);
            var delta = new DVector3(-100, 0, 0);
            var groupStop = new DVector3(20, 0, 0);   // t0=0.8，B 在 [20,30]，尚未接触
            var buf = new CollisionContactPoint[VoxelBoxCollision.MaxContacts];
            DVector3 stop = CombatManager.RefineStopBySampling(t =>
            {
                DVector3 rel = prevRel + delta * t;
                int n = VoxelBoxCollision.Resolve(set, DVector3.zero, DQuaternion.identity,
                    set, rel, DQuaternion.identity, buf);
                return n > 0;
            }, prevRel, delta, groupStop, samples: 32);
            // A=[0,10]；B 在 [rel, rel+10]；首次重叠 rel<10 ⇒ stop.x≈10
            Assert.InRange(stop.x, 9.0, 10.5);
        }

        private static bool[] Filled(int n)
        {
            var cells = new bool[n];
            Array.Fill(cells, true);
            return cells;
        }

        private static void AssertVec(DVector3 expected, DVector3 actual)
        {
            Assert.Equal(expected.x, actual.x);
            Assert.Equal(expected.y, actual.y);
            Assert.Equal(expected.z, actual.z);
        }
    }
}
