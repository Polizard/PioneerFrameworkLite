using System;
using System.Collections.Generic;
using PioneerFramework.Components;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **P0-4 几何版本/事件源**（2026-12-20，批 A）：
    /// 只有形状事件推进 `SpaceEntity/SpaceEntityGroup.GeometryVersion`；
    /// HP/condition/维修/stats/纯速度/组姿态同步不推进；part→entity→group 事件链与 owner 生效。
    /// </summary>
    public class GeometryVersionTests
    {
        private static (SpaceEntityGroup Group, SpaceEntity Entity, SpacePart Part) Ship(SpaceAiRuntimeTestHost host)
        {
            int gid = host.Space.AllocGroupId();
            int eid = host.Space.AllocEntityId();
            var group = new SpaceEntityGroup(gid, 2)
            {
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
                CelestialBodyId = 0,
                exemptPlanetCollision = true,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(1000, 0, 0),
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(eid, 2) { GroupId = gid, IsCollidable = true, IsMovable = true };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetRotation(DQuaternion.identity);
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Cube",
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2, 2, 2),
                hp = 100f,
            };
            part.AddComponent(new HullMassComponent { mass = 100f });
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            return (group, entity, part);
        }

        private static void ExpectGeometryEvent(SpaceEntityGroup group, SpaceEntity entity, Action action)
        {
            int g = group.GeometryVersion;
            int e = entity.GeometryVersion;
            action();
            Assert.True(group.GeometryVersion > g, "group GeometryVersion should bump");
            Assert.True(entity.GeometryVersion > e, "entity GeometryVersion should bump");
        }

        private static void ExpectNoGeometryEvent(SpaceEntityGroup group, SpaceEntity entity, Action action)
        {
            int g = group.GeometryVersion;
            int e = entity.GeometryVersion;
            action();
            Assert.Equal(g, group.GeometryVersion);
            Assert.Equal(e, entity.GeometryVersion);
        }

        [Fact]
        public void GeometryEvents_Bump_NonGeometryDoesNot()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity, part) = Ship(host);
            Assert.Same(entity, part.owner);

            // 非几何事件：stats / HP / 维修 / 纯速度 / 组姿态同步。
            ExpectNoGeometryEvent(group, entity, () => part.InvalidateStats());
            ExpectNoGeometryEvent(group, entity, () => entity.InvalidateStats());
            ExpectNoGeometryEvent(group, entity, () => part.ApplyDamage(1f));
            ExpectNoGeometryEvent(group, entity, () => part.Repair(1f));
            ExpectNoGeometryEvent(group, entity, () => entity.SetPositionVelocity(entity.Position, new DVector3(0, 1, 0)));
            ExpectNoGeometryEvent(group, entity, () => entity.SetRotationFromGroup(DQuaternion.AngleAxis(0.4, DVector3.up)));

            // 几何事件：实体相对位置/姿态、件移动、重定原点、改包络、件增删。
            ExpectGeometryEvent(group, entity, () => entity.SetPositionVelocity(entity.Position + new DVector3(1, 0, 0), entity.Velocity));
            ExpectGeometryEvent(group, entity, () => entity.SetRotation(DQuaternion.AngleAxis(0.7, DVector3.up)));
            ExpectGeometryEvent(group, entity, () => Assert.True(entity.MovePart(part.partId, new DVector3(5, 0, 0))));
            ExpectGeometryEvent(group, entity, () => entity.RecenterParts(new DVector3(0.5, 0, 0)));
            ExpectGeometryEvent(group, entity, () => MapPartEnvelope.Apply(part, 10, 10));

            var added = new SpacePart
            {
                partId = 0,
                defName = "PF_ShipPart_Cube",
                boundsSizeShip = new DVector3(2, 2, 2),
                hp = 100f,
            };
            ExpectGeometryEvent(group, entity, () => Assert.True(entity.AddPart(added)));
            Assert.Same(entity, added.owner);
            ExpectGeometryEvent(group, entity, () => Assert.True(entity.RemovePart(added.partId)));
            Assert.Null(added.owner);

            // 实体集增删：只推 group 版本（实体本身不在该链上）。
            int g = group.GeometryVersion;
            group.AddEntity(999);
            Assert.True(group.GeometryVersion > g, "group add should bump group geometry version");
            g = group.GeometryVersion;
            group.RemoveEntity(999);
            Assert.True(group.GeometryVersion > g, "group remove should bump group geometry version");
        }

        [Fact]
        public void LethalDamage_BumpsGeometry_ViaOwner()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity, part) = Ship(host);
            int g = group.GeometryVersion;
            int e = entity.GeometryVersion;

            part.ApplyDamage(1000f);

            Assert.True(part.isDestroyed);
            Assert.True(group.GeometryVersion > g);
            Assert.True(entity.GeometryVersion > e);
        }

        [Fact]
        public void MarkPartDestroyed_BumpsGeometry()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity, part) = Ship(host);
            int g = group.GeometryVersion;
            int e = entity.GeometryVersion;

            entity.MarkPartDestroyed(part.partId);

            Assert.True(part.isDestroyed);
            Assert.True(group.GeometryVersion > g);
            Assert.True(entity.GeometryVersion > e);
        }
    }
}
