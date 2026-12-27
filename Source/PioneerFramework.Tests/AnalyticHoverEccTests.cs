using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Celestial;
using PioneerFramework.Components;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// ECC-2 解析悬浮并行/主线程契约：交战退出在并行区只产生意图（不改持久档位、不写日志），
    /// 主线程 apply 阶段再提交降级；定点不重锁。
    /// </summary>
    public class AnalyticHoverEccTests
    {
        [ThreadStatic] private static bool s_forceCombat;

        private static bool ForceCombat(ref bool __result)
        {
            if (!s_forceCombat) return true;
            __result = true;
            return false;
        }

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
                defName = "PF_ECC2_Hover",
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 2),
                hp = 100f,
            };
            var fuel = new PropellantDef { defName = "PF_ECC2_HoverFuel" };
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
                capacityKg = Math.Max(tankMassKg, 1.0),
            });
            entity.SetParts(new List<SpacePart> { part });
            PartPropulsionBuilder.BuildForMapless(entity, name => name == fuel.defName ? fuel : null);
            f.Space.RegisterEntity(entity);
            return group;
        }

        [Fact]
        public void ApplyHover_Analytic_PaysFullStep_AndExitsOnPartialPayment()
        {
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            var good = PoweredHoverShip(f, tankMassKg: 6000.0);
            var poor = PoweredHoverShip(f, tankMassKg: 0.0001);
            try
            {
                Assert.True(f.Space.SetHover(good, true, analytic: true));
                var goodSrc = f.Space.GetGroupPropulsionSource(good);
                Assert.NotNull(goodSrc);
                double fuel0 = goodSrc!.TotalPropellantMass;

                var apply = AccessTools.Method(typeof(SpaceGameComp), "ApplyHover");
                Assert.NotNull(apply);
                apply!.Invoke(f.Space, new object[] { 0.1, 0.6, f.Manager });

                Assert.True(good.hoverActive);
                Assert.True(good.hoverAnalytic);
                Assert.True(goodSrc.TotalPropellantMass < fuel0, "解析档 Full 必须按 m·g·dt/ve 扣料");

                Assert.True(f.Space.SetHover(poor, true, analytic: true));
                apply.Invoke(f.Space, new object[] { 0.1, 0.6, f.Manager });
                Assert.False(poor.hoverActive, "解析档付不起整步时不得保留半付档");
            }
            finally
            {
                f.Space.SetHover(good, false);
                f.Space.SetHover(poor, false);
            }
        }

        [Fact]
        public void CanHover_UsesSharedValidation_AndKeepsPhysicalWarning()
        {
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + 100, 0.2, 0.7, 0, 0).pos;
            var local = DVector3.Rotate(fixedPoint, f.Orientation);
            var offset = f.Manager.BodyFrameOffset(f.Handle, 0.6);
            var ship = new SpaceEntityGroup(915)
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

            // 无全矢量网：解析档拒绝；物理档放行但给警告原因（原 CanHover 语义）。
            Assert.False(f.Space.CanHover(ship, analytic: true, out string? why));
            Assert.NotNull(why);
            Assert.Contains("全矢量", why);
            Assert.True(f.Space.CanHover(ship, analytic: false, out why));
            Assert.NotNull(why);
            Assert.Contains("全矢量", why);

            // 许可顺序与 CanHover 原顺序一致：搬运中先于能力，地表以下更先。
            ship.transferActive = true;
            Assert.False(f.Space.CanHover(ship, analytic: true, out why));
            Assert.Contains("搬运中", why);
            ship.transferActive = false;
            ship.CurrentOrbit.positionSystem = (SystemVec3)new DVector3(0, 0, 0);
            Assert.False(f.Space.CanHover(ship, analytic: true, out why));
            Assert.Contains("地表以下", why);
        }

        [Fact]
        public void AnalyticHoverCombat_ProducesIntentOnly_ThenMainThreadCommitsDowngrade()
        {
            using var f = new CelestialSurfaceConsumerTests.Fixture();
            var fixedPoint = SurfaceFrame.SurfaceState(f.Radius + 100, 0.2, 0.7, 0, 0).pos;
            var local = DVector3.Rotate(fixedPoint, f.Orientation);
            var offset = f.Manager.BodyFrameOffset(f.Handle, 0.6);
            var ship = new SpaceEntityGroup(914)
            {
                CelestialBodyId = f.Handle,
                IsActive = true,
                IsMovable = true,
                hoverActive = true,
                hoverAnalytic = true,
                hoverLatRad = 0.2,
                hoverLonRad0 = 0.7,
                hoverAltitudeMeters = 100.0,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)(offset.Position + local),
                    velocitySystem = (SystemVec3)(offset.Velocity + DVector3.Cross(f.AngularVelocity, local)),
                },
            };

            var patch = new Harmony("pfl.tests.ecc2.analytic-hover-combat");
            MethodInfo getter = AccessTools.PropertyGetter(typeof(SpaceGameComp), "CombatActionActive");
            Assert.NotNull(getter);
            patch.Patch(getter, prefix: new HarmonyMethod(typeof(AnalyticHoverEccTests), nameof(ForceCombat)));
            try
            {
                s_forceCombat = true;
                AccessTools.Method(typeof(SpaceGameComp), "EnsureGravityScratchCapacity")
                    .Invoke(f.Space, new object[] { 1 });
                object scratch = AccessTools.Method(typeof(SpaceGameComp), "GetGravityScratch")
                    .Invoke(f.Space, new object[] { 0 });
                object result = AccessTools.Method(typeof(SpaceGameComp), "ComputeGroupPhysics")
                    .Invoke(f.Space, new object[] { ship, 0.1, 0.6, f.Manager, scratch, 1, 0.6 });

                // 并行区只产生意图，持久档位仍保持解析档（没有在并行区 SwitchHoverTier）。
                Assert.True(ship.hoverActive);
                Assert.True(ship.hoverAnalytic);
                Type resultType = result.GetType();
                Assert.True((bool)resultType.GetField("HoverAnalyticExitIntent",
                    BindingFlags.Public | BindingFlags.Instance).GetValue(result));
                Assert.Equal(EccReason.NotAdmissible,
                    (EccReason)resultType.GetField("HoverAnalyticExitReason",
                        BindingFlags.Public | BindingFlags.Instance).GetValue(result));

                // 主线程提交（与 apply 阶段同一实现）：切物理档、悬停模式保留、定点逐位不变。
                AccessTools.Method(typeof(SpaceGameComp), "CommitHoverAnalyticExit")
                    .Invoke(f.Space, new object[] { ship, EccReason.NotAdmissible });
                Assert.True(ship.hoverActive);
                Assert.False(ship.hoverAnalytic);
                Assert.Equal(0.2, ship.hoverLatRad, 12);
                Assert.Equal(0.7, ship.hoverLonRad0, 12);
                Assert.Equal(100.0, ship.hoverAltitudeMeters, 8);
            }
            finally
            {
                s_forceCombat = false;
                patch.UnpatchAll(patch.Id);
                ship.hoverActive = false;
            }
        }
    }
}
