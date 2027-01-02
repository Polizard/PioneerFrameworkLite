using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 盒宽相的回归：单盒对能过、多盒集也必须能过。
    /// 教训：去重戳记若按"每次调用"而不是"每个 A 盒"重置，
    /// 第一个 A 盒会把所有 B 盒标记完，后续 A 盒全部跳过（双盒集静默 0 接触）。
    /// </summary>
    public class VoxelBoxBroadphaseTests
    {
        private static VoxelBoxSet One(int x, int y, int z, int sx, int sy, int sz)
            => new VoxelBoxSet { Boxes = new[] { new VoxelBox { X = x, Y = y, Z = z, SX = sx, SY = sy, SZ = sz } } };

        private static readonly DQuaternion Rot = DQuaternion.AngleAxis(0.347, new DVector3(0, 0, 1));
        private static readonly DVector3 Pos = new DVector3(3.77, -2.87, 2.63);

        [Fact]
        public void SinglePairSatWorks()
        {
            var a = One(3, 3, 2, 2, 2, 2);      // 凸台
            var b = One(0, 0, 0, 8, 8, 2);      // 底座
            var outp = new CollisionContactPoint[8];

            int n = VoxelBoxCollision.Resolve(a, DVector3.zero, DQuaternion.identity, b, Pos, Rot, outp);
            Assert.True(n > 0, $"单盒对 SAT 结果 = {n}（应为 ≥1）");
        }

        [Fact]
        public void MultiBoxSetPairWorks()
        {
            // 同一形状拆成两个盒：底座 + 凸台。第二个 A 盒必须仍能命中 B 盒。
            var a = new VoxelBoxSet
            {
                Boxes = new[]
                {
                    new VoxelBox { X = 0, Y = 0, Z = 0, SX = 8, SY = 8, SZ = 2 },
                    new VoxelBox { X = 3, Y = 3, Z = 2, SX = 2, SY = 2, SZ = 2 },
                }
            };
            var b = new VoxelBoxSet
            {
                Boxes = new[]
                {
                    new VoxelBox { X = 0, Y = 0, Z = 0, SX = 8, SY = 8, SZ = 2 },
                    new VoxelBox { X = 3, Y = 3, Z = 2, SX = 2, SY = 2, SZ = 2 },
                }
            };
            var outp = new CollisionContactPoint[8];

            int n = VoxelBoxCollision.Resolve(a, DVector3.zero, DQuaternion.identity, b, Pos, Rot, outp);
            Assert.True(n > 0, $"双盒集 SAT 结果 = {n}（应为 ≥1）");
        }

        [Fact]
        public void FarSetsShortCircuit()
        {
            var a = One(0, 0, 0, 8, 8, 2);
            var b = One(0, 0, 0, 8, 8, 2);
            var outp = new CollisionContactPoint[8];

            int n = VoxelBoxCollision.Resolve(a, DVector3.zero, DQuaternion.identity,
                                              b, new DVector3(500, 0, 0), DQuaternion.identity, outp);
            Assert.Equal(0, n);
        }
    }
}
