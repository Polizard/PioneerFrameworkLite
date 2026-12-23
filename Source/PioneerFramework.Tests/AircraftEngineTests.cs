using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework.Components;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 无 Map 小飞机的手动主推路径：引擎消耗工质、沿机身 +Z 产生前向冲量、无工质时不加速。
    /// 纯物理测试（不依赖游戏时间档、当前场景或调试菜单）。
    /// </summary>
    public class AircraftEngineTests
    {
        private static (SpaceEntityGroup group, SpaceEntity entity) Aircraft(
            SpaceAiRuntimeTestHost host, double fuelKg)
        {
            var propellant = new PropellantDef { defName = "PF_Propellant_AircraftTest" };
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0,
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(0, 0, 0),
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId,
                IsMovable = true,
                IsAffectedByGravity = true,
            };
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Aircraft_Test",
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 6),
                hp = 100f,
            };
            part.AddComponent(new HullMassComponent { mass = 1200f });
            part.AddComponent(new EngineComponentData
            {
                exhaustVelocity = 1500f,
                massFlowRate = 5f,
                thrustAxis = ThrustAxis.Back,
                propellantDefName = propellant.defName,
            });
            part.AddComponent(new PropellantTankComponentData
            {
                propellantDefName = propellant.defName,
                capacityKg = 600.0,
                massKg = fuelKg,
            });
            entity.SetParts(new List<SpacePart> { part });
            Assert.True(PartPropulsionBuilder.BuildForMapless(
                entity, name => name == propellant.defName ? propellant : null));
            host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);
            return (group, entity);
        }

        private static void ApplyThrust(SpaceAiRuntimeTestHost host, SpaceEntityGroup group, double dt)
        {
            var thrust = AccessTools.Method(typeof(SpaceGameComp), "ApplyNoMapManualThrust");
            Assert.NotNull(thrust);
            thrust!.Invoke(host.Space, new object?[] { group, dt });
        }

        private static void ApplyPending(SpaceAiRuntimeTestHost host)
        {
            var apply = AccessTools.Method(typeof(SpaceGameComp), "ApplyPendingImpulses");
            Assert.NotNull(apply);
            apply!.Invoke(host.Space, new object[] { 0.0 });
        }

        [Fact]
        public void ManualThrust_ConsumesFuelAndAddsForwardImpulse()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity) = Aircraft(host, 600.0);

            ApplyThrust(host, group, 2.0);

            Assert.Equal(590.0, entity.TotalPropellantMass, 6);
            // 1500 m/s × (5 kg/s × 2 s) / (1200 kg 干质量 + 600 kg 燃料)
            Assert.Equal(1500.0 * 10.0 / 1800.0, group.pendingImpulse.z, 6);
            Assert.Equal(0.0, group.pendingImpulse.x, 9);
            Assert.Equal(0.0, group.pendingImpulse.y, 9);
        }

        [Fact]
        public void ManualThrust_WithNoFuel_DoesNotAccelerate()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity) = Aircraft(host, 0.0);

            ApplyThrust(host, group, 2.0);

            Assert.Equal(0.0, entity.TotalPropellantMass, 9);
            Assert.Equal(0.0, group.pendingImpulse.magnitude, 9);
        }

        [Fact]
        public void ManualThrust_FourTwoSecondSteps_ConsumesFortyKgAndClearsPending()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity) = Aircraft(host, 600.0);

            for (int i = 0; i < 4; i++)
            {
                ApplyThrust(host, group, 2.0);
                ApplyPending(host);
            }

            Assert.Equal(560.0, entity.TotalPropellantMass, 6);
            Assert.Equal(0.0, group.pendingImpulse.magnitude, 9);
            Assert.InRange(group.CurrentOrbit.velocitySystem.magnitude, 30.0, 40.0);
            Assert.True(group.CurrentOrbit.velocitySystem.z > 0.0);
        }
    }
}
