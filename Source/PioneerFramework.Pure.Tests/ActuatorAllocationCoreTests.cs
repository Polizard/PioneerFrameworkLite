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
        public void AllocateWheels_ProportionalToDirectionalHeadroom_AndRespectsCapacity()
        {
            double[] cap = { 100.0, 100.0 };
            DVector3[] momentum = { new DVector3(0, 0, 0), new DVector3(0, 0, 80) };
            DVector3[] alloc = new DVector3[2];
            // 沿 +X：轮1 α=100；轮2（h=80z）α=sqrt(100²−80²)=60；总 160。需求 80 → 按 100:60 分。
            DVector3 total = ActuatorAllocationCore.AllocateWheels(new DVector3(80, 0, 0), cap, momentum, alloc, 2);
            Assert.Equal(80.0, total.x, Tol);
            Assert.Equal(0.0, total.y, Tol);
            Assert.Equal(0.0, total.z, Tol);
            Assert.Equal(50.0, alloc[0].x, Tol);
            Assert.Equal(30.0, alloc[1].x, Tol);
            // 施加后每轮角动量不超容量。
            for (int i = 0; i < 2; i++)
                Assert.True((momentum[i] - alloc[i]).magnitude <= cap[i] + 1e-9);
        }

        [Fact]
        public void AllocateWheels_SaturatesAtSumOfDirectionalHeadroom()
        {
            double[] cap = { 100.0, 100.0 };
            DVector3[] momentum = { new DVector3(0, 0, 0), new DVector3(0, 0, 80) };
            DVector3[] alloc = new DVector3[2];
            DVector3 total = ActuatorAllocationCore.AllocateWheels(new DVector3(300, 0, 0), cap, momentum, alloc, 2);
            Assert.Equal(160.0, total.x, Tol);
            Assert.Equal(100.0, alloc[0].x, Tol);
            Assert.Equal(60.0, alloc[1].x, Tol);
            // 满载：轮1 动量 −100x（|h|=100），轮2 动量 80z−60x（mag=100）。
            Assert.Equal(100.0, (momentum[0] - alloc[0]).magnitude, 6);
            Assert.Equal(100.0, (momentum[1] - alloc[1]).magnitude, 6);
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

        // ── RCS 喷口 ───────────────────────────────────────────────────

        [Fact]
        public void RcsNozzle_OnlyMatchingDirectionFires()
        {
            DVector3[] tau = { new DVector3(0, 0, -1), new DVector3(0, 0, 1) };
            double[] maxImp = { 10.0, 10.0 };
            double[] ve = { 100.0, 100.0 };
            int[] group = { 0, 0 };
            double[] fuelAvail = { 1.0 };
            double[] fuelUsed = new double[1];
            double[] used = new double[2];
            // 只要 +Z：只有 2 号喷口（+Z）能出力。
            DVector3 total = ActuatorAllocationCore.AllocateRcsNozzles(new DVector3(0, 0, 8), 2, tau, maxImp, ve, group, fuelAvail, fuelUsed, used);
            Assert.Equal(8.0, total.z, Tol);
            Assert.Equal(0.0, used[0], Tol);
            Assert.Equal(8.0, used[1], Tol);
            Assert.Equal(0.08, fuelUsed[0], Tol);
        }

        [Fact]
        public void RcsNozzle_FuelShortageReallocatesToAnotherGroup()
        {
            // 两个同向 +Z 喷口，分属两个工质组；组0只有 0.02kg（2 N·s 当量），组1充足。
            DVector3[] tau = { new DVector3(0, 0, 1), new DVector3(0, 0, 1) };
            double[] maxImp = { 10.0, 10.0 };
            double[] ve = { 100.0, 100.0 };
            int[] group = { 0, 1 };
            double[] fuelAvail = { 0.02, 1.0 };
            double[] fuelUsed = new double[2];
            double[] used = new double[2];
            DVector3 total = ActuatorAllocationCore.AllocateRcsNozzles(new DVector3(0, 0, 8), 2, tau, maxImp, ve, group, fuelAvail, fuelUsed, used);
            Assert.Equal(8.0, total.z, Tol);
            Assert.Equal(2.0, used[0], Tol);
            Assert.Equal(6.0, used[1], Tol);
            Assert.Equal(0.02, fuelUsed[0], Tol);
            Assert.Equal(0.06, fuelUsed[1], Tol);
            Assert.True(fuelUsed[0] <= fuelAvail[0] + Tol);
            Assert.True(fuelUsed[1] <= fuelAvail[1] + Tol);
        }

        [Fact]
        public void RcsNozzle_PrefersHigherExhaustVelocityPerFuel()
        {
            // 同方向、同力矩；ve=400 的喷口每 kg 工质更省，应优先/独占。
            DVector3[] tau = { new DVector3(0, 0, 1), new DVector3(0, 0, 1) };
            double[] maxImp = { 10.0, 10.0 };
            double[] ve = { 100.0, 400.0 };
            int[] group = { 0, 1 };
            double[] fuelAvail = { 1.0, 1.0 };
            double[] fuelUsed = new double[2];
            double[] used = new double[2];
            DVector3 total = ActuatorAllocationCore.AllocateRcsNozzles(new DVector3(0, 0, 2), 2, tau, maxImp, ve, group, fuelAvail, fuelUsed, used);
            Assert.Equal(2.0, total.z, Tol);
            Assert.Equal(0.0, used[0], Tol);
            Assert.Equal(2.0, used[1], Tol);
            Assert.Equal(0.005, fuelUsed[1], Tol);
            Assert.Equal(0.0, fuelUsed[0], Tol);
        }

        [Fact]
        public void RcsNozzle_SaturatesAtNozzleImpulseLimit()
        {
            DVector3[] tau = { new DVector3(0, 0, 1) };
            double[] maxImp = { 3.0 };
            double[] ve = { 3000.0 };
            int[] group = { 0 };
            double[] fuelAvail = { 10.0 };
            double[] fuelUsed = new double[1];
            double[] used = new double[1];
            DVector3 total = ActuatorAllocationCore.AllocateRcsNozzles(new DVector3(0, 0, 10), 1, tau, maxImp, ve, group, fuelAvail, fuelUsed, used);
            Assert.Equal(3.0, total.z, Tol);
            Assert.Equal(3.0, used[0], Tol);
            Assert.Equal(0.001, fuelUsed[0], Tol);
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
