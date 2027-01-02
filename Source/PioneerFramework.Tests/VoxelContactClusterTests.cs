using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>体素接触聚类（P1）的纯台架：上限、确定性、深度捕获。</summary>
    public class VoxelContactClusterTests
    {
        private static CollisionContactPoint C(double x, double y, double depth)
            => new()
            {
                Point = new DVector3(x, y, 0),
                Normal = new DVector3(0, 0, 1),
                Penetration = depth,
            };

        [Fact]
        public void EmptyInputReturnsZero()
        {
            var input = Array.Empty<CollisionContactPoint>();
            var output = new CollisionContactPoint[8];
            int n = VoxelContactCluster.Cluster(input, output, DVector3.zero);
            Assert.Equal(0, n);
        }

        [Fact]
        public void SameCellKeepsDeepest()
        {
            var input = new CollisionContactPoint[200];
            for (int i = 0; i < input.Length; i++) input[i] = C(3.0, 3.0, 0.01 * (i + 1));
            var output = new CollisionContactPoint[8];
            int n = VoxelContactCluster.Cluster(input, output, DVector3.zero);
            Assert.Equal(1, n);
            Assert.Equal(0.01 * 200, output[0].Penetration, 12);
        }

        [Fact]
        public void SeparateCellsProduceSeparatePoints()
        {
            // 5 个不同的 8 m 格：x = 2, 12, 22, 32, 42（格 0..5）
            var input = new CollisionContactPoint[5];
            for (int i = 0; i < 5; i++) input[i] = C(2 + i * 10, 2, 0.05 + 0.01 * i);
            var output = new CollisionContactPoint[8];
            int n = VoxelContactCluster.Cluster(input, output, DVector3.zero);
            Assert.Equal(5, n);
            Assert.Equal(0.09, output[0].Penetration, 12);
        }

        [Fact]
        public void MaxOutIsRespected()
        {
            var input = new CollisionContactPoint[100];
            for (int i = 0; i < input.Length; i++) input[i] = C(i % 10 * 8 + 1, i / 10 * 8 + 1, 0.01);
            var output = new CollisionContactPoint[8];
            int n = VoxelContactCluster.Cluster(input, output, DVector3.zero, 8.0, 4);
            Assert.InRange(n, 0, 4);
        }

        [Fact]
        public void DeterministicAcrossCalls()
        {
            var rnd = new Random(7);
            var input = new CollisionContactPoint[500];
            for (int i = 0; i < input.Length; i++)
                input[i] = C(rnd.NextDouble() * 40, rnd.NextDouble() * 40, 0.005 + rnd.NextDouble() * 0.1);
            var a = new CollisionContactPoint[8];
            var b = new CollisionContactPoint[8];
            int na = VoxelContactCluster.Cluster(input, a, DVector3.zero);
            int nb = VoxelContactCluster.Cluster(input, b, DVector3.zero);
            Assert.Equal(na, nb);
            for (int i = 0; i < na; i++)
            {
                Assert.Equal(a[i].Point.x, b[i].Point.x, 12);
                Assert.Equal(a[i].Point.y, b[i].Point.y, 12);
                Assert.Equal(a[i].Penetration, b[i].Penetration, 12);
            }
        }

        [Fact]
        public void CapturesMostOfOracleDepth()
        {
            var rnd = new Random(3);
            var input = new CollisionContactPoint[2000];
            for (int i = 0; i < input.Length; i++)
                input[i] = C(rnd.NextDouble() * 40, rnd.NextDouble() * 40, 0.005 + rnd.NextDouble() * 0.15);

            var sorted = (CollisionContactPoint[])input.Clone();
            Array.Sort(sorted, (x, y) => y.Penetration.CompareTo(x.Penetration));
            double oracle = 0;
            for (int i = 0; i < Math.Min(8, sorted.Length); i++) oracle += sorted[i].Penetration;

            var output = new CollisionContactPoint[8];
            int n = VoxelContactCluster.Cluster(input, output, DVector3.zero);
            double got = 0;
            for (int i = 0; i < n; i++) got += output[i].Penetration;

            Assert.True(oracle > 0);
            Assert.True(got / oracle >= 0.95, $"深度捕获 {got / oracle:P1} < 95%");
        }
    }
}
