using System;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// P0-1 执行器精确分配纯核（批 B8，2026-12-21）：
    /// 轮方向余量/多轮比例、RCS 喷口贪心（方向/工质组再分配/效率）、操纵面耦合盒约束 LSQ。
    /// </summary>
    public class ActuatorAllocationCoreTests
    {
        private const double Tol = 1e-9;

        // ── 轮 ─────────────────────────────────────────────────────────

        [Fact]
        public void WheelDirectionalHeadroom_IsExactNotConservativeScalar()
        {
            var momentum = new DVector3(40, 0, 0);
            // 沿当前动量方向：h 可被反向抵消 ⇒ α = h·u + sqrt(C²−|h|²+(h·u)²) = 40+100 = 140。
            Assert.Equal(140.0, ActuatorAllocationCore.WheelDirectionalHeadroom(100.0, momentum, DVector3.right), Tol);
            // 反方向：必须先把 h 推到 0 再顶满 ⇒ 100−40 = 60（旧保守标量）。
            Assert.Equal(60.0, ActuatorAllocationCore.WheelDirectionalHeadroom(100.0, momentum, DVector3.left), Tol);
            // 垂直方向：sqrt(100²−40²)=91.6515139…
            Assert.Equal(Math.Sqrt(100.0 * 100.0 - 40.0 * 40.0),
                ActuatorAllocationCore.WheelDirectionalHeadroom(100.0, momentum, DVector3.up), Tol);
            // 空轮恒为 C。
            Assert.Equal(100.0, ActuatorAllocationCore.WheelDirectionalHeadroom(100.0, DVector3.zero, DVector3.right), Tol);
        }

        [Fact]
        public void WheelAxisUpperEnvelope_IsComponentwiseUpperBound()
        {
            var env = ActuatorAllocationCore.WheelAxisUpperEnvelope(100.0, new DVector3(40, 0, 0));
            Assert.Equal(140.0, env.x, Tol);
            Assert.Equal(Math.Sqrt(10000.0 - 1600.0), env.y, Tol);
            Assert.Equal(Math.Sqrt(10000.0 - 1600.0), env.z, Tol);
            var zero = ActuatorAllocationCore.WheelAxisUpperEnvelope(100.0, DVector3.zero);
            Assert.Equal(100.0, zero.x, Tol);
            Assert.Equal(100.0, zero.y, Tol);
            Assert.Equal(100.0, zero.z, Tol);
        }

        [Fact]
        public void AllocateWheels_DesiredInsideBall_ReachesExactAndRespectsCapacity()
        {
            // B6b-3：可行集球 H=(0,0,80), R=200；需求 80x 在球内 ⇒ 精确可达（残差 0）。
            // 分摊 a_i = h_i + (C_i/R)(target − H)：a0=(40,0,−40)、a1=(40,0,40)，和=(80,0,0)。
            double[] cap = { 100.0, 100.0 };
            DVector3[] momentum = { new DVector3(0, 0, 0), new DVector3(0, 0, 80) };
            DVector3[] alloc = new DVector3[2];
            var desired = new DVector3(80, 0, 0);
            DVector3 total = ActuatorAllocationCore.AllocateWheels(desired, cap, momentum, alloc, 2);
            Assert.Equal(80.0, total.x, Tol);
            Assert.Equal(0.0, total.y, Tol);
            Assert.Equal(0.0, total.z, Tol);
            Assert.Equal(0.0, (desired - total).magnitude, Tol);
            Assert.Equal(40.0, alloc[0].x, Tol);
            Assert.Equal(-40.0, alloc[0].z, Tol);
            Assert.Equal(40.0, alloc[1].x, Tol);
            Assert.Equal(40.0, alloc[1].z, Tol);
            Assert.Equal(total.x, alloc[0].x + alloc[1].x, Tol);
            for (int i = 0; i < 2; i++)
                Assert.True((momentum[i] - alloc[i]).magnitude <= cap[i] + 1e-9);
        }

        [Fact]
        public void AllocateWheels_DemandOutsideBall_ProjectsToBoundary()
        {
            // 需求 300x 超出球(center=(0,0,80), R=200)：最近点在球面，残差 = |d−H| − R = √96400 − 200。
            double[] cap = { 100.0, 100.0 };
            DVector3[] momentum = { new DVector3(0, 0, 0), new DVector3(0, 0, 80) };
            DVector3[] alloc = new DVector3[2];
            var desired = new DVector3(300, 0, 0);
            DVector3 total = ActuatorAllocationCore.AllocateWheels(desired, cap, momentum, alloc, 2);
            double expectedResidual = Math.Sqrt(96400.0) - 200.0;
            Assert.Equal(expectedResidual, (desired - total).magnitude, 9);
            (DVector3 optTotal, double optResidual) = ExactWheelClosestPoint(desired, cap, momentum);
            Assert.Equal(optTotal.x, total.x, Tol);
            Assert.Equal(optTotal.z, total.z, Tol);
            Assert.Equal(optResidual, expectedResidual, 9);
            // 边界投影：两轮都用满容量，alloc 和 = total。
            for (int i = 0; i < 2; i++)
                Assert.Equal(100.0, (momentum[i] - alloc[i]).magnitude, 6);
            Assert.Equal(total.x, alloc[0].x + alloc[1].x, Tol);
            Assert.Equal(total.z, alloc[0].z + alloc[1].z, Tol);
        }

        [Fact]
        public void AllocateWheels_ZeroDemandOrNoUnits_ReturnsZero()
        {
            double[] cap = { 100.0 };
            DVector3[] momentum = { DVector3.zero };
            DVector3[] alloc = new DVector3[] { new DVector3(7, 7, 7) };
            Assert.Equal(0.0, ActuatorAllocationCore.AllocateWheels(DVector3.zero, cap, momentum, alloc, 1).magnitude, Tol);
            Assert.Equal(0.0, alloc[0].magnitude, Tol);
            Assert.Equal(0.0, ActuatorAllocationCore.AllocateWheels(new DVector3(1, 0, 0), cap, momentum, alloc, 0).magnitude, Tol);
        }

        [Fact]
        public void AllocateWheels_Accumulate_AccumulatesAndMutatesMomentumSnapshot()
        {
            // B6b-2：子步循环用 accumulate=true——分配累加到 allocations，并扣减 momenta 快照收紧下一子步余量。
            double[] cap = { 100.0 };
            DVector3[] momentum = { DVector3.zero };
            DVector3[] alloc = new DVector3[1];
            DVector3 t1 = ActuatorAllocationCore.AllocateWheels(new DVector3(30, 0, 0), cap, momentum, alloc, 1,
                accumulate: true);
            Assert.Equal(30.0, t1.x, Tol);
            Assert.Equal(30.0, alloc[0].x, Tol);
            Assert.Equal(-30.0, momentum[0].x, Tol);
            DVector3 t2 = ActuatorAllocationCore.AllocateWheels(new DVector3(30, 0, 0), cap, momentum, alloc, 1,
                accumulate: true);
            Assert.Equal(30.0, t2.x, Tol);
            Assert.Equal(60.0, alloc[0].x, Tol);
            Assert.Equal(-60.0, momentum[0].x, Tol);
            // 余量只剩 100−60=40：第三次需求 300 只能再给 40。
            DVector3 t3 = ActuatorAllocationCore.AllocateWheels(new DVector3(300, 0, 0), cap, momentum, alloc, 1,
                accumulate: true);
            Assert.Equal(40.0, t3.x, Tol);
            Assert.Equal(100.0, alloc[0].x, Tol);
            Assert.Equal(-100.0, momentum[0].x, Tol);
        }

        [Fact]
        public void WheelAllocation_OpposingMomentum_ReachesFullFeasibleBall()
        {
            // B6b-3 最优投影：h=(±80z)、C=100/100，和集球 H=0,R=200，需求 200x 恰在球面 ⇒ 精确 200x、残差 0
            // （旧沿需求方向实现只能给 120x、残差 80）。
            double[] cap = { 100.0, 100.0 };
            DVector3[] momentum = { new(0, 0, 80), new(0, 0, -80) };
            DVector3[] alloc = new DVector3[2];
            var desired = new DVector3(200, 0, 0);
            DVector3 total = ActuatorAllocationCore.AllocateWheels(desired, cap, momentum, alloc, 2);
            Assert.Equal(200.0, total.x, Tol);
            Assert.Equal(0.0, (desired - total).magnitude, Tol);
            // 分摊结果：两轮各用满容量（横向分量相消）。
            Assert.Equal(100.0, (momentum[0] - alloc[0]).magnitude, 6);
            Assert.Equal(100.0, (momentum[1] - alloc[1]).magnitude, 6);
            Assert.Equal(200.0, alloc[0].x + alloc[1].x, Tol);
            Assert.Equal(0.0, alloc[0].z + alloc[1].z, Tol);
        }

        [Fact]
        public void WheelAllocation_OffAxisDemand_ProjectsToOptimalBoundary()
        {
            // B6b-3 最优投影：h1=0、h2=80z，C=100/100，需求 200x。
            // 可行集球(center=(0,0,80), R=200) 投影残差 = √46400 − 200 ≈ 15.4066，总冲量 ≈(185.695,0,5.722)
            // （旧沿需求方向实现给 160x、残差 40）。
            double[] cap = { 100.0, 100.0 };
            DVector3[] momentum = { DVector3.zero, new(0, 0, 80) };
            DVector3[] alloc = new DVector3[2];
            var desired = new DVector3(200, 0, 0);
            DVector3 total = ActuatorAllocationCore.AllocateWheels(desired, cap, momentum, alloc, 2);
            double expected = Math.Sqrt(46400.0) - 200.0;
            Assert.Equal(expected, (desired - total).magnitude, 9);
            (DVector3 optTotal, double optResidual) = ExactWheelClosestPoint(desired, cap, momentum);
            Assert.Equal(optTotal.x, total.x, 9);
            Assert.Equal(optTotal.z, total.z, 9);
            Assert.Equal(optResidual, expected, 9);
            Assert.True(total.x > 185.0, $"应利用可行球横向分量，实际 total.x={total.x}");
            for (int i = 0; i < 2; i++)
                Assert.True((momentum[i] - alloc[i]).magnitude <= cap[i] + 1e-9);
        }

        private static (DVector3 total, double residual) ExactWheelClosestPoint(
            in DVector3 desired, double[] capacities, DVector3[] momenta)
        {
            // 可行集 = Minkowski 和球(H=Σh_i, R=ΣC_i)；最优点 = 球上离 desired 最近的点（零分配预算）。
            DVector3 h = DVector3.zero;
            double r = 0.0;
            for (int i = 0; i < capacities.Length; i++)
            {
                h += momenta[i];
                r += capacities[i];
            }
            DVector3 delta = desired - h;
            double dist = delta.magnitude;
            if (dist <= r) return (desired, 0.0);
            DVector3 total = h + delta * (r / dist);
            return (total, dist - r);
        }

        // ── RCS 各向同性角动量部件（2026-12-24 用户裁定：忽略喷口方向） ──

        [Fact]
        public void RcsIsotropic_BothEnginesContributeRegardlessOfPlacement()
        {
            double[] arms = { 1.0, 1.0 };
            double[] maxForce = { 6000.0, 6000.0 };
            double[] ve = { 3000.0, 3000.0 };
            int[] group = { 0, 0 };
            double[] fuelAvail = { 10.0 };
            double[] fuelUsed = new double[1];
            double[] used = new double[2];
            var desired = new DVector3(0, 0, 10000);
            DVector3 total = ActuatorAllocationCore.AllocateRcsIsotropic(desired, 2, arms, maxForce, ve,
                group, fuelAvail, fuelUsed, used);
            Assert.Equal(10000.0, total.z, Tol);
            Assert.Equal(0.0, total.x, Tol);
            Assert.Equal(6000.0, used[0], Tol);     // 同效率按索引顺序填满
            Assert.Equal(4000.0, used[1], Tol);
            Assert.Equal(10000.0 / 3000.0, fuelUsed[0], Tol);
        }

        [Fact]
        public void RcsIsotropic_FuelShortageReallocatesToAnotherGroup()
        {
            double[] arms = { 1.0, 1.0 };
            double[] maxForce = { 10.0, 10.0 };
            double[] ve = { 100.0, 100.0 };
            int[] group = { 0, 1 };
            double[] fuelAvail = { 0.02, 1.0 };
            double[] fuelUsed = new double[2];
            double[] used = new double[2];
            DVector3 total = ActuatorAllocationCore.AllocateRcsIsotropic(new DVector3(0, 0, 8), 2,
                arms, maxForce, ve, group, fuelAvail, fuelUsed, used);
            Assert.Equal(8.0, total.z, Tol);
            Assert.Equal(2.0, used[0], Tol);
            Assert.Equal(6.0, used[1], Tol);
            Assert.Equal(0.02, fuelUsed[0], Tol);
            Assert.Equal(0.06, fuelUsed[1], Tol);
            Assert.True(fuelUsed[0] <= fuelAvail[0] + Tol);
            Assert.True(fuelUsed[1] <= fuelAvail[1] + Tol);
        }

        [Fact]
        public void RcsIsotropic_PrefersHigherExhaustVelocityPerFuel()
        {
            double[] arms = { 1.0, 1.0 };
            double[] maxForce = { 10.0, 10.0 };
            double[] ve = { 100.0, 400.0 };
            int[] group = { 0, 1 };
            double[] fuelAvail = { 1.0, 1.0 };
            double[] fuelUsed = new double[2];
            double[] used = new double[2];
            DVector3 total = ActuatorAllocationCore.AllocateRcsIsotropic(new DVector3(0, 0, 2), 2,
                arms, maxForce, ve, group, fuelAvail, fuelUsed, used);
            Assert.Equal(2.0, total.z, Tol);
            Assert.Equal(0.0, used[0], Tol);
            Assert.Equal(2.0, used[1], Tol);
            Assert.Equal(0.005, fuelUsed[1], Tol);
            Assert.Equal(0.0, fuelUsed[0], Tol);
        }

        [Fact]
        public void RcsIsotropic_SaturatesAtEngineImpulseLimit()
        {
            double[] arms = { 1.0 };
            double[] maxForce = { 3.0 };
            double[] ve = { 3000.0 };
            int[] group = { 0 };
            double[] fuelAvail = { 10.0 };
            double[] fuelUsed = new double[1];
            double[] used = new double[1];
            DVector3 total = ActuatorAllocationCore.AllocateRcsIsotropic(new DVector3(0, 0, 10), 1,
                arms, maxForce, ve, group, fuelAvail, fuelUsed, used);
            Assert.Equal(3.0, total.z, Tol);
            Assert.Equal(3.0, used[0], Tol);
            Assert.Equal(0.001, fuelUsed[0], Tol);
        }

        [Fact]
        public void AllocateRcsIsotropic_Accumulate_RespectsCumulativeEngineLimitAndFuel()
        {
            // 子步累加：保留 usedForceImpulse/fuelUsedKg 累加；整步引擎上限与工质预算按累计量收紧。
            double[] arms = { 1.0 };
            double[] maxForce = { 10.0 };
            double[] ve = { 3000.0 };
            int[] group = { 0 };
            double[] fuelAvail = { 1.0 };
            double[] fuelUsed = new double[1];
            double[] used = new double[1];
            DVector3 t1 = ActuatorAllocationCore.AllocateRcsIsotropic(new DVector3(0, 0, 8), 1,
                arms, maxForce, ve, group, fuelAvail, fuelUsed, used, accumulate: true);
            Assert.Equal(8.0, t1.z, Tol);
            Assert.Equal(8.0, used[0], Tol);
            DVector3 t2 = ActuatorAllocationCore.AllocateRcsIsotropic(new DVector3(0, 0, 5), 1,
                arms, maxForce, ve, group, fuelAvail, fuelUsed, used, accumulate: true);
            Assert.Equal(2.0, t2.z, Tol);
            Assert.Equal(10.0, used[0], Tol);
            Assert.Equal(10.0 / 3000.0, fuelUsed[0], Tol);
        }

        [Fact]
        public void RcsIsotropic_ArmScalesCapacityAndEfficiency()
        {
            // 引擎0: arm=1，效率 1*100=100；引擎1: arm=2，效率 2*100=200（先选它）。
            double[] arms = { 1.0, 2.0 };
            double[] maxForce = { 10.0, 10.0 };
            double[] ve = { 100.0, 100.0 };
            int[] group = { 0, 1 };
            double[] fuelAvail = { 10.0, 10.0 };
            double[] fuelUsed = new double[2];
            double[] used = new double[2];
            DVector3 total = ActuatorAllocationCore.AllocateRcsIsotropic(new DVector3(0, 0, 100), 2,
                arms, maxForce, ve, group, fuelAvail, fuelUsed, used);
            // 引擎1 满：arm2 * force10 = 20 角冲量；引擎0 满：1*10=10；合计 30。
            Assert.Equal(30.0, total.magnitude, Tol);
            Assert.Equal(10.0, used[1], Tol);
            Assert.Equal(10.0, used[0], Tol);
            Assert.Equal(0.1, fuelUsed[1], Tol);     // 10 N·s / 100 m/s
            Assert.Equal(0.1, fuelUsed[0], Tol);
        }

        [Fact]
        public void RcsIsotropic_DemandDirectionDoesNotChangeDeliveredMagnitude()
        {
            double[] arms = { 1.0, 2.0 };
            double[] maxForce = { 10.0, 10.0 };
            double[] ve = { 100.0, 100.0 };
            int[] group = { 0, 1 };
            double[] fuelAvail = { 10.0, 10.0 };
            double[] fuelUsed = new double[2];
            double[] used = new double[2];
            var dirA = new DVector3(30.0, 0.0, 0.0);
            var unitB = new DVector3(1.0, 2.0, 2.0).normalized;
            var dirB = unitB * 30.0;
            DVector3 totalA = ActuatorAllocationCore.AllocateRcsIsotropic(dirA, 2, arms, maxForce, ve,
                group, fuelAvail, fuelUsed, used);
            DVector3 totalB = ActuatorAllocationCore.AllocateRcsIsotropic(dirB, 2, arms, maxForce, ve,
                group, fuelAvail, fuelUsed, used);
            Assert.Equal(30.0, totalA.magnitude, Tol);
            Assert.Equal(totalA.magnitude, totalB.magnitude, Tol);
            Assert.Equal(0.0, (totalB - dirB).magnitude, Tol);   // 方向不被改变/对准
            Assert.Equal(30.0, totalA.magnitude, Tol);
        }

        // ── 操纵面 ─────────────────────────────────────────────────────

        [Fact]
        public void SurfaceChannels_Decoupled_MatchIndependentProjection()
        {
            var cp = new DVector3(100, 0, 0);
            var desired = new DVector3(100, 0, 0);
            DVector3 applied = ActuatorAllocationCore.AllocateSurfaceChannels(desired, cp, DVector3.zero, DVector3.zero,
                2.0, out DVector3 cmd);
            Assert.Equal(0.5, cmd.x, 12);
            Assert.Equal(0.0, cmd.y, 12);
            Assert.Equal(0.0, cmd.z, 12);
            Assert.Equal(100.0, applied.x, 9);
        }

        [Fact]
        public void SurfaceChannels_ClampAtBoxBound()
        {
            var cp = new DVector3(10, 0, 0);
            DVector3 applied = ActuatorAllocationCore.AllocateSurfaceChannels(new DVector3(20, 0, 0), cp,
                DVector3.zero, DVector3.zero, 1.0, out DVector3 cmd);
            Assert.Equal(1.0, cmd.x, 12);
            Assert.Equal(10.0, applied.x, 9);
        }

        [Fact]
        public void SurfaceChannels_CoupledColumns_UseBoxConstrainedLeastSquares()
        {
            // 列非正交：P=(1,1,0)、R=(0,1,1)（Yaw 列置零）。b=desired=(0.75,1.5,0)。
            // 旧逐通道投影：uP = dot(b,P)/2 = 1.125→夹 1；uR = dot(b,R)/2 = 0.75；
            //   ⇒ 应用 (1,1.75,0.75)，误差 (−0.25,−0.25,−0.75)，误差²=0.6875。
            // 新盒约束 LSQ：uP=1.0，uR=0.25（均在盒内）；应用 (1,1.25,0.25)，误差²=0.1875。
            var cp = new DVector3(1, 1, 0);
            var cr = new DVector3(0, 1, 1);
            var desired = new DVector3(0.75, 1.5, 0.0);
            DVector3 applied = ActuatorAllocationCore.AllocateSurfaceChannels(desired, cp, cr,
                DVector3.zero, 1.0, out DVector3 cmd);
            Assert.Equal(1.0, cmd.x, 9);
            Assert.Equal(0.25, cmd.y, 9);
            Assert.Equal(0.0, cmd.z, 12);
            Assert.Equal(1.0, applied.x, 9);
            Assert.Equal(1.25, applied.y, 9);
            Assert.Equal(0.25, applied.z, 9);
            // 误差² 必须严格小于旧逐通道投影。
            double cost = (desired - applied).sqrMagnitude;
            Assert.Equal(0.1875, cost, 9);
            Assert.True(cost < 0.6875 - 1e-9, "coupled LSQ should beat independent projection");
        }

        [Fact]
        public void SurfaceChannels_CoupledWithBound_StaysFeasibleAndBeatsNaive()
        {
            // P=(1,1,0), R=(0,1,1)；b=(0,2,2) → 无约束解 uP=0、uR=2 越界；
            // 盒约束最优：uR 夹 1，自由 uP=(rhsP − G_PR·1)/G_PP=(2−1)/2=0.5。
            // 应用 (0.5,1.5,1)，误差²=1.5；逐通道投影夹紧给 uP=uR=1 ⇒ 应用 (1,2,1)，误差²=2。
            var cp = new DVector3(1, 1, 0);
            var cr = new DVector3(0, 1, 1);
            var desired = new DVector3(0, 2, 2);
            DVector3 applied = ActuatorAllocationCore.AllocateSurfaceChannels(desired, cp, cr,
                DVector3.zero, 1.0, out DVector3 cmd);
            Assert.InRange(cmd.x, -1.0, 1.0);
            Assert.InRange(cmd.y, -1.0, 1.0);
            Assert.InRange(cmd.z, -1.0, 1.0);
            Assert.Equal(0.5, cmd.x, 9);
            Assert.Equal(1.0, cmd.y, 9);
            Assert.Equal(0.0, cmd.z, 12);
            double cost = (desired - applied).sqrMagnitude;
            double naiveCost = (desired - new DVector3(1, 2, 1)).sqrMagnitude;
            Assert.Equal(1.5, cost, 9);
            Assert.True(cost < naiveCost - 1e-9, $"LSQ cost {cost} should beat naive {naiveCost}");
        }

        [Fact]
        public void SurfaceChannels_ZeroDemand_ReturnsZeroCommand()
        {
            DVector3 applied = ActuatorAllocationCore.AllocateSurfaceChannels(DVector3.zero,
                new DVector3(1, 0, 0), new DVector3(0, 1, 0), new DVector3(0, 0, 1), 1.0, out DVector3 cmd);
            Assert.Equal(DVector3.zero, cmd);
            Assert.Equal(DVector3.zero, applied);
        }
    }
}
