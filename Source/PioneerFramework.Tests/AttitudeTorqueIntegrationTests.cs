using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Components;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// P0-1 游戏内集成判据（2026-12-20）：直接走真实 `SpaceGameComp.ComputeGroupPhysics` 的
    /// `ApplyAttitudeClosure` 闸门（不是只测纯数学），钉住快路径/饱和两段在实际群惯量上的行为。
    /// </summary>
    public class AttitudeTorqueIntegrationTests
    {
        private static (SpaceAiRuntimeTestHost Host, SpaceEntityGroup Group) Ship(float targetOmega)
        {
            var host = new SpaceAiRuntimeTestHost();
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0, IsActive = true, IsMovable = true, IsCollidable = true,
                maxAngularRate = 0.5f,   // def 覆盖：能力 0.5 rad/s（测试可控，避免依赖 τ_ref 具体数值）
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(7_000_000, 0, 0),
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = true,
            };
            var part = new SpacePart
            {
                partId = 1, defName = "PF_P01_Test", positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            group.SetControlTargetOmega(new DVector3(targetOmega, 0, 0));
            return (host, group);
        }

        private static void RunPhysics(SpaceAiRuntimeTestHost host, SpaceEntityGroup group)
        {
            var method = AccessTools.Method(typeof(SpaceGameComp), "ComputeGroupPhysics");
            Assert.NotNull(method);
            var scratchType = typeof(SpaceGameComp).GetNestedType("GravityScratch", BindingFlags.NonPublic);
            Assert.NotNull(scratchType);
            object scratch = Activator.CreateInstance(scratchType!, true)!;
            var mgr = Current.Game.GetComponent<CelestialBodyManager>();
            Assert.NotNull(mgr);
            method!.Invoke(host.Space, new object?[] { group, 2.0, 0.0, mgr, scratch, 1, (double?)null });
        }

        [Fact]
        public void FastPath_WithinCapability_SetsTargetExactly()
        {
            var (host, group) = Ship(0.25f);
            using (host)
            {
                RunPhysics(host, group);
                Assert.False(group.controlTargetValid);
                Assert.Equal(0.25, group.angularVelocity.x, 12);
                Assert.Equal(0.0, group.angularVelocity.y, 12);
                Assert.Equal(0.0, group.angularVelocity.z, 12);
            }
        }

        [Fact]
        public void Saturated_NoActualActuators_ClampsToZero()
        {
            var (host, group) = Ship(1.0f);
            using (host)
            {
                RunPhysics(host, group);
                Assert.False(group.controlTargetValid);
                Assert.Equal(0.0, group.angularVelocity.x, 12);
                Assert.Equal(0.0, group.angularVelocity.y, 12);
                Assert.Equal(0.0, group.angularVelocity.z, 12);
            }
        }

        [Fact]
        public void Saturated_SurfaceAllocation_WritesNormalizedChannelCommand()
        {
            var (host, group) = Ship(1.0f);
            using (host)
            {
                group.actualActuatorImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                group.controlTorqueColumnPitch = new DVector3(100.0, 0.0, 0.0);
                group.controlTorqueColumnRoll = DVector3.zero;
                group.controlTorqueColumnYaw = DVector3.zero;
                group.controlTorqueColumnsValid = true;
                RunPhysics(host, group);
                Assert.False(group.controlTargetValid);
                Assert.Equal(0.5, group.flightControlCommand.x, 12);
                Assert.Equal(0.0, group.flightControlCommand.y, 12);
                Assert.Equal(0.0, group.flightControlCommand.z, 12);
                Assert.Equal(0.0, group.angularVelocity.x, 12);   // 本步不叠抽象 h_ctrl
            }
        }

        [Fact]
        public void Saturated_SurfaceShortfall_AllocatesWheelImmediate()
        {
            var (host, group) = Ship(1.0f);
            using (host)
            {
                group.actualActuatorImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                group.controlTorqueColumnPitch = DVector3.zero;
                group.controlTorqueColumnRoll = DVector3.zero;
                group.controlTorqueColumnYaw = DVector3.zero;
                group.controlTorqueColumnsValid = true;
                group.wheelImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                RunPhysics(host, group);
                Assert.Equal(0.15, group.angularVelocity.x, 12);   // 轮份额即时
                Assert.Equal(100.0, group.pendingWheelImpulseBody.x, 9);
            }
        }

        [Fact]
        public void RcsCapacity_IsClippedByAvailableFuel()
        {
            var (host, group) = Ship(0.25f);
            using (host)
            {
                SpaceEntity? entity = null;
                foreach (int eid in group.GetEntityIds())
                {
                    entity = host.Space.GetEntityById(eid);
                    if (entity != null) break;
                }
                Assert.NotNull(entity);
                var part = entity!.Parts[0];
                part.positionShip = new DVector3(1, 0, 0);
                part.AddComponent(new EngineComponentData
                {
                    exhaustVelocity = 3000f, massFlowRate = 1f, isVectoredRcs = true,
                    thrustAxis = ThrustAxis.Back,
                });
                part.AddComponent(new PropellantTankComponentData
                {
                    rcsSupply = true, massKg = 0.5, capacityKg = 10.0,
                });
                var ballast = new SpacePart
                {
                    partId = 2, defName = "PF_P01_Ballast", positionShip = DVector3.zero,
                    boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
                };
                ballast.AddComponent(new HullMassComponent { mass = 1000f });
                entity.SetParts(new List<SpacePart> { part, ballast });
                var prepare = AccessTools.Method(typeof(SpaceGameComp), "PrepareActualActuatorCapacities");
                Assert.NotNull(prepare);
                prepare!.Invoke(host.Space, new object?[] { 2.0 });
                Assert.True(group.rcsArmMeters > 0.0);
                Assert.Equal(1, group.rcsUnitCount);
                double arm = group.rcsUnitArmMeters![0];
                Assert.True(arm > 0.0);
                // 0.5kg 工质上限：0.5 kg × 3000 m/s × arm = 1500·arm（小于推力上限 6000·arm）。
                Assert.Equal(1500.0 * arm, group.rcsIsotropicImpulseCapacity, 6);
                Assert.Equal(group.rcsIsotropicImpulseCapacity, group.rcsImpulseCapacityBody.x, 6);
                Assert.Equal(group.rcsIsotropicImpulseCapacity, group.rcsImpulseCapacityBody.y, 6);
                Assert.Equal(group.rcsIsotropicImpulseCapacity, group.rcsImpulseCapacityBody.z, 6);
            }
        }

        [Fact]
        public void WheelCapacity_UsesCurrentMomentumHeadroom()
        {
            var (host, group) = Ship(0.25f);
            using (host)
            {
                SpaceEntity? entity = null;
                foreach (int eid in group.GetEntityIds())
                {
                    entity = host.Space.GetEntityById(eid);
                    if (entity != null) break;
                }
                Assert.NotNull(entity);
                entity!.wheelCapacity = 100.0;
                entity.wheelMomentum = new DVector3(40.0, 0.0, 0.0);
                var prepare = AccessTools.Method(typeof(SpaceGameComp), "PrepareActualActuatorCapacities");
                Assert.NotNull(prepare);
                prepare!.Invoke(host.Space, new object?[] { 2.0 });
                Assert.Equal(60.0, group.wheelImpulseCapacityBody.x, 9);
            }
        }

        [Fact]
        public void Saturated_SurfaceShortfall_AllocatesRcsImmediate()
        {
            var (host, group) = Ship(1.0f);
            using (host)
            {
                group.actualActuatorImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                group.controlTorqueColumnsValid = true;
                group.rcsImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                RunPhysics(host, group);
                Assert.Equal(0.15, group.angularVelocity.x, 12);
                Assert.Equal(100.0, group.pendingRcsImpulseBody.x, 9);
            }
        }

        [Fact]
        public void WheelAllocation_MainThreadCreditsMomentum()
        {
            var (host, group) = Ship(1.0f);
            using (host)
            {
                group.actualActuatorImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                group.controlTorqueColumnsValid = true;
                group.wheelImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                SpaceEntity? entity = null;
                foreach (int eid in group.GetEntityIds())
                {
                    entity = host.Space.GetEntityById(eid);
                    if (entity != null) break;
                }
                Assert.NotNull(entity);
                entity!.wheelCapacity = 100.0;
                RunPhysics(host, group);
                Assert.Equal(100.0, group.pendingWheelImpulseBody.x, 9);
                var apply = AccessTools.Method(typeof(SpaceGameComp), "ApplyActualControlAllocations");
                Assert.NotNull(apply);
                apply!.Invoke(host.Space, null);
                Assert.Equal(-100.0, entity.wheelMomentum.x, 9);
                Assert.True(group.WheelHasMomentum);
            }
        }

        [Fact]
        public void Saturated_ActualActuatorCap_ClampsToActual()
        {
            var (host, group) = Ship(1.0f);
            using (host)
            {
                // B7a：本步实际执行器只给 100 N·m·s；额定能力 0.5 rad/s 不再作为饱和限幅。
                group.actualActuatorImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                RunPhysics(host, group);
                Assert.False(group.controlTargetValid);
                Assert.Equal(0.15, group.angularVelocity.x, 12);
                Assert.Equal(0.0, group.angularVelocity.y, 12);
                Assert.Equal(0.0, group.angularVelocity.z, 12);
            }
        }

        [Fact]
        public void FastPath_ActualActuatorGate_RoutesSurfaceAllocation()
        {
            var (host, group) = Ship(0.25f);   // rated 0.5 以内，但实际执行器只够 100 N·m·s
            using (host)
            {
                group.controlTorqueColumnsValid = true;
                group.controlTorqueColumnPitch = new DVector3(100.0, 0.0, 0.0);
                group.actualActuatorImpulseCapacityBody = new DVector3(100.0, 0.0, 0.0);
                RunPhysics(host, group);
                Assert.False(group.controlTargetValid);
                Assert.Equal(0.0, group.angularVelocity.x, 12);     // 饱和分配本步不叠抽象 h_ctrl
                Assert.Equal(0.5, group.flightControlCommand.x, 12); // 100/(100×2)=0.5，实际门控接管
            }
        }
    }
}
