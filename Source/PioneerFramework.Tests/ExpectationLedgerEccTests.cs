using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// ECC-5 诊断账本定向测试：生产钩子只在 PerfProbe.Enabled 时记录；
    /// 解析悬浮覆盖样本、悬浮切换计数、行星际 Goal 记录都必须写入，关闭时不写。
    /// </summary>
    public class ExpectationLedgerEccTests
    {
        private static bool SuppressPerfMismatch() => false;

        private static SpaceEntityGroup PoweredHoverShip(CelestialSurfaceConsumerTests.Fixture f, double tankMassKg)
        {
            var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + 100, 0.2, 0.7, 0, 0).pos;
            var local = DVector3.Rotate(fixedPoint, f.Orientation);
            var offset = f.Manager.BodyFrameOffset(f.Handle, 0.6);
            var group = new SpaceEntityGroup(f.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = f.Handle,
                IsActive = true,
                IsMovable = true,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)(offset.Position + local),
                    velocitySystem = (SystemVec3)(offset.Velocity + DVector3.Cross(f.AngularVelocity, local)),
                },
            };
            f.Space.RegisterGroup(group);
            var entity = new SpaceEntity(f.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId,
                IsMovable = true,
                IsAffectedByGravity = true,
            };
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ECC5_Hover",
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 2),
                hp = 100f,
            };
            var fuel = new PropellantDef { defName = "PF_ECC5_HoverFuel" };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            part.AddComponent(new EngineComponentData
            {
                exhaustVelocity = 3000f,
                massFlowRate = 1f,
                isVectoredRcs = true,
                thrustAxis = ThrustAxis.Back,
                propellantDefName = fuel.defName,
            });
            part.AddComponent(new PropellantTankComponentData
            {
                propellantDefName = fuel.defName,
                rcsSupply = true,
                massKg = tankMassKg,
                capacityKg = System.Math.Max(tankMassKg, 1.0),
            });
            entity.SetParts(new List<SpacePart> { part });
            PartPropulsionBuilder.BuildForMapless(entity, name => name == fuel.defName ? fuel : null);
            f.Space.RegisterEntity(entity);
            return group;
        }

        [Fact]
        public void InterplanetaryGoal_IsRecordedOnlyWhenPerfProbeEnabled()
        {
            bool previous = PerfProbe.Enabled;
            try
            {
                using (var host = new SpaceAiRuntimeTestHost())
                {
                    var group = host.AddShip();
                    group.interplanetaryPhase = SpaceGameComp.InterplanetaryPhaseCaptured;
                    PerfProbe.Enabled = true;
                    host.Space.VerifyInterplanetaryTransfers(100.0);
                    Assert.Equal(1, host.Space.EccLedger.GoalsMet);
                    Assert.Equal(0, host.Space.EccLedger.GoalsMissed);
                }

                using (var host = new SpaceAiRuntimeTestHost())
                {
                    var group = host.AddShip();
                    group.interplanetaryPhase = SpaceGameComp.InterplanetaryPhaseCaptured;
                    PerfProbe.Enabled = false;
                    host.Space.VerifyInterplanetaryTransfers(100.0);
                    Assert.Equal(0, host.Space.EccLedger.GoalsMet);
                    Assert.Equal(0, host.Space.EccLedger.GoalsMissed);
                }
            }
            finally
            {
                PerfProbe.Enabled = previous;
            }
        }

        [Fact]
        public void HoverTierSwitch_RecordsCountAndZeroImmediateJump()
        {
            bool previous = PerfProbe.Enabled;
            try
            {
                using var host = new SpaceAiRuntimeTestHost();
                var group = host.AddShip();
                group.hoverActive = true;
                group.hoverAnalytic = true;
                PerfProbe.Enabled = true;

                Assert.True(host.Space.SwitchHoverTier(group, analytic: false));

                Assert.Equal(1, host.Space.EccLedger.Switches);
                Assert.Equal(0.0, host.Space.EccLedger.SwitchJumpMax);
            }
            finally
            {
                PerfProbe.Enabled = previous;
            }
        }

        [Fact]
        public void AnalyticHoverCoverage_RecordsDemandDeliveryResidualSample()
        {
            bool previous = PerfProbe.Enabled;
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            var good = PoweredHoverShip(f, tankMassKg: 6000.0);
            var mismatchPatch = new Harmony("PFL.ECC5.PerfProbeMismatch");
            mismatchPatch.Patch(
                AccessTools.Method(typeof(PerfProbe), nameof(PerfProbe.Mismatch)),
                prefix: new HarmonyMethod(typeof(ExpectationLedgerEccTests), nameof(SuppressPerfMismatch)));
            try
            {
                PerfProbe.Enabled = true;
                Assert.True(f.Space.SetHover(good, true, analytic: true));
                var apply = AccessTools.Method(typeof(SpaceGameComp), "ApplyHover");
                Assert.NotNull(apply);
                apply!.Invoke(f.Space, new object[] { 0.1, 0.6, f.Manager });

                Assert.True(f.Space.EccLedger.Samples >= 1);
                Assert.Equal(1, f.Space.EccLedger.FullCount);
                Assert.True(f.Space.EccLedger.DemandTotal > 0.0);
                Assert.True(f.Space.EccLedger.DeliveredTotal > 0.0);
                Assert.Equal(0.0, f.Space.EccLedger.ResidualMax);
                Assert.Equal(1, f.Space.EccLedger.Switches);   // 进入悬浮也算一次切换
            }
            finally
            {
                f.Space.SetHover(good, false);
                PerfProbe.Enabled = previous;
                mismatchPatch.UnpatchAll(mismatchPatch.Id);
            }
        }
    }
}
