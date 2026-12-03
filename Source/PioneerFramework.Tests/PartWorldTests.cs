using System;
using System.Collections.Generic;
using PioneerFramework.Combat;
using PioneerFramework.Components;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **part 坐标收口（PartWorld）+ 渲染快照**（2026-11-29，判据见
    /// `DesignNotes/判据-20261129-次生影响收口.md` §0/§1 的 C0/P2a/P2c）。
    ///
    /// 判据：
    ///   · C0：`CollectLocalParts`（船-船窄相）与 `PartWorld.PartGroupLocalPos` **同一实现** ⇒ 逐位相等；
    ///   · P2a：`PhysicsApi` 快照的 `PositionGroup` = 组体系零件中心（含实体偏移），`RotationGroup` = 实体相对旋转 × 件姿态；
    ///   · P2c：`SpacePart.Roles` 一次算好、组件增删后失效重算；
    ///   · 单实体船（entity.Position = 0、实体姿态 = 组姿态）⇒ `PositionGroup` 与旧 `PositionShip` **逐位相同**
    ///     （渲染"逐位不变"的保底）。
    /// </summary>
    public class PartWorldTests
    {
        private static readonly DQuaternion Yaw90 =
            DQuaternion.AngleAxis(Math.PI / 2.0, new DVector3(0, 1, 0));

        private static (SpaceEntityGroup Group, SpaceEntity Entity, SpacePart Part) Ship(
            SpaceAiRuntimeTestHost host, DVector3 entityOffset, DQuaternion groupRot, DQuaternion entityRot,
            DVector3 partPos, DQuaternion partRot)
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
                rotation = groupRot,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(eid, 2) { GroupId = gid, IsCollidable = true, IsMovable = true };
            entity.SetPositionVelocity(entityOffset, DVector3.zero);
            entity.SetRotation(entityRot);
            var part = new SpacePart
            {
                partId = 1,
                positionShip = partPos,
                boundsSizeShip = new DVector3(10, 10, 10),
                rotationShip = partRot,
                hp = 100f,
            };
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            group.AddEntity(eid);
            return (group, entity, part);
        }

        // ── C0：物理窄相与收口同一实现 ──

        [Fact]
        public void C0_CollectLocalParts_MatchesPartWorld_Bitwise()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (group, entity, part) = Ship(host, new DVector3(40, 0, 0), Yaw90, Yaw90,
                new DVector3(10, 0, 0), DQuaternion.identity);

            var locals = new List<CombatManager.PartLocal>();
            CombatManager.CollectLocalParts(group, host.Space, Yaw90, locals);

            Assert.Single(locals);
            DVector3 expected = PartWorld.PartGroupLocalPos(entity, Yaw90, part);
            Assert.Equal(expected.x, locals[0].Center.x, 12);
            Assert.Equal(expected.y, locals[0].Center.y, 12);
            Assert.Equal(expected.z, locals[0].Center.z, 12);
            // 组体系中心 = entity.Position + 件偏移（实体相对旋转 = identity）⇒ (50,0,0)
            Assert.Equal(50.0, expected.x, 12);
            Assert.Equal(0.0, expected.z, 12);
        }

        // ── P2a：快照带组体系位姿 ──

        [Fact]
        public void P2a_Snapshot_ExposesGroupSpacePartPose()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (_, entity, part) = Ship(host, new DVector3(40, 0, 0), Yaw90, Yaw90,
                new DVector3(10, 0, 0), DQuaternion.identity);

            var buffer = new List<PartSnapshot>();
            Assert.True(PhysicsApi.TryCopyEntityParts(entity.EntityId, buffer));
            var snap = Assert.Single(buffer);

            // 组体系位置 = 实体偏移 + 件偏移 = (50,0,0)；世界位 = groupPos + R·(50,0,0) = (1000,0,-50)
            Assert.Equal(50.0, snap.PositionGroup.x, 12);
            Assert.Equal(0.0, snap.PositionGroup.y, 12);
            Assert.Equal(0.0, snap.PositionGroup.z, 12);
            Assert.True(snap.RotationGroup.Equals(DQuaternion.identity));

            DVector3 world = PartWorld.PartWorldPos(new DVector3(1000, 0, 0), Yaw90, entity, part);
            Assert.Equal(1000.0, world.x, 9);
            Assert.Equal(-50.0, world.z, 9);
            // 旧字段保持实体局部语义（外壳网格还在吃它）
            Assert.Equal(10.0, snap.PositionShip.x, 12);
        }

        [Fact]
        public void P2a_SingleEntityAtOrigin_KeepsPositionShipBitwise()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (_, entity, part) = Ship(host, DVector3.zero, Yaw90, Yaw90,
                new DVector3(10, 0, 0), DQuaternion.identity);

            var buffer = new List<PartSnapshot>();
            Assert.True(PhysicsApi.TryCopyEntityParts(entity.EntityId, buffer));
            var snap = Assert.Single(buffer);

            // 单实体船（实体偏移 0、实体姿态 = 组姿态）⇒ 组体系位置与旧字段逐位相同 ⇒ 渲染逐位不变
            Assert.Equal(part.positionShip.x, snap.PositionGroup.x, 12);
            Assert.Equal(part.positionShip.y, snap.PositionGroup.y, 12);
            Assert.Equal(part.positionShip.z, snap.PositionGroup.z, 12);
            Assert.True(snap.RotationGroup.Equals(DQuaternion.identity));
        }

        [Fact]
        public void P2a_EntityLocalRotation_IsAppliedToPartPose()
        {
            // 实体相对组转 180°（绕 Z）：件偏移 (10,0,0) 在组体系里变成 (−10,0,0)
            using var host = new SpaceAiRuntimeTestHost();
            DQuaternion entityAbs = Yaw90 * DQuaternion.AngleAxis(Math.PI, new DVector3(0, 0, 1));
            var (_, entity, part) = Ship(host, DVector3.zero, Yaw90, entityAbs,
                new DVector3(10, 0, 0), DQuaternion.identity);

            DVector3 local = PartWorld.PartGroupLocalPos(entity, Yaw90, part);
            Assert.Equal(-10.0, local.x, 9);
            Assert.Equal(0.0, local.z, 9);
        }

        // ── 世界 ↔ 实体局部 往返 ──

        [Fact]
        public void WorldToEntityLocal_IsTheInverseOfEntityLocalToWorld()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (_, entity, _) = Ship(host, new DVector3(40, 0, 0), Yaw90, Yaw90,
                new DVector3(10, 0, 0), DQuaternion.identity);

            var probe = new DVector3(3.5, -7.25, 11.125);
            DVector3 world = PartWorld.EntityLocalToWorld(probe, new DVector3(1000, 0, 0), Yaw90, entity);
            DVector3 back = PartWorld.WorldToEntityLocal(world, new DVector3(1000, 0, 0), Yaw90, entity);
            Assert.Equal(probe.x, back.x, 12);
            Assert.Equal(probe.y, back.y, 12);
            Assert.Equal(probe.z, back.z, 12);
        }

        // ── P2c：角色位缓存 ──

        [Fact]
        public void P2c_Roles_AreCached_AndInvalidatedByComponentChanges()
        {
            var part = new SpacePart { partId = 1 };
            Assert.Equal(PartRoleFlags.None, part.Roles);

            var engine = new EngineComponentData();
            part.AddComponent(engine);
            Assert.Equal(PartRoleFlags.Engine, part.Roles);

            var payload = new PayloadBayComponentData();
            part.AddComponent(payload);
            Assert.Equal(PartRoleFlags.Engine | PartRoleFlags.PayloadBay, part.Roles);

            var core = new ControlCoreComponentData();
            part.AddComponent(core);
            Assert.True(part.Roles.HasFlag(PartRoleFlags.ControlCore));

            Assert.True(part.RemoveComponent(engine));
            Assert.False(part.Roles.HasFlag(PartRoleFlags.Engine));
            Assert.True(part.Roles.HasFlag(PartRoleFlags.PayloadBay));

            Assert.True(part.RemoveComponents<PayloadBayComponentData>());
            Assert.False(part.Roles.HasFlag(PartRoleFlags.PayloadBay));
            Assert.True(part.Roles.HasFlag(PartRoleFlags.ControlCore));
        }

        [Fact]
        public void P2c_SnapshotRoleFlags_MatchComponents()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var (_, entity, part) = Ship(host, DVector3.zero, DQuaternion.identity, DQuaternion.identity,
                DVector3.zero, DQuaternion.identity);
            part.AddComponent(new EngineComponentData());

            var buffer = new List<PartSnapshot>();
            Assert.True(PhysicsApi.TryCopyEntityParts(entity.EntityId, buffer));
            var snap = Assert.Single(buffer);
            Assert.True(snap.IsEngine);
            Assert.False(snap.IsPayloadBay);
            Assert.False(snap.HasControlCore);
        }
    }
}
