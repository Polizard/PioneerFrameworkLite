using System.Collections.Generic;
using PioneerFramework.Combat;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **Map 体素第二刀**（2026-11-30）：命中链对 Mappart 改走体素块（DDA），其余件仍走 OBB。
    /// 判据（headless）：
    ///   · 有块的 Mappart → 命中格 + t 正确；
    ///   · 穿过 part OBB、但体素里是空的 → **不命中**（证明没有再退回外 box）；
    ///   · 无块的 Mappart（无壳/未建）→ 回退 OBB；
    ///   · 非 Mappart → OBB 不变；
    ///   · 命中格中心 → 实体局部换算正确。
    /// </summary>
    public class MappartHitTests
    {
        private static VoxelGrid GridWithWallAt(int w, int h, int d, int x, int y, int z)
        {
            var cells = new bool[w * h * d];
            var tags = new byte[w * h * d];
            int idx = (z * h + y) * w + x;
            cells[idx] = true;
            tags[idx] = VoxelGrid.TagWall;
            return VoxelGrid.Build(cells, w, h, d, tags)!;
        }

        private static SpaceEntity EntityWithMappart(int mapId, double size = 10.0)
        {
            var entity = new SpaceEntity(1, 0);
            entity.SetParts(new List<SpacePart>
            {
                new()
                {
                    partId = 1,
                    defName = "PF_ShipPart_Cube",
                    boundsSizeShip = new DVector3(size, size, size),
                    linkedMapId = mapId,
                },
            });
            return entity;
        }

        private static void RegisterVoxel(int mapId, VoxelGrid grid, DVector3 offset)
        {
            MappartVoxelRegistry.SetForTest(new MappartVoxel
            {
                MapId = mapId,
                PartId = 1,
                EntityId = 1,
                Grid = grid,
                LocalOffset = offset,
            });
        }

        [Fact]
        public void MappartWithVoxelBlock_HitsVoxelCell()
        {
            MappartVoxelRegistry.Clear();
            RegisterVoxel(42, GridWithWallAt(5, 7, 5, 2, 2, 0), DVector3.zero);
            var entity = EntityWithMappart(42);

            bool hit = CombatManager.TryFindNearestPart(entity,
                new DVector3(0.5, 2.5, 0.5), new DVector3(4.5, 2.5, 0.5),
                skipDestroyed: true, out var nearest);

            Assert.True(hit);
            Assert.True(nearest.IsVoxel);
            Assert.Equal(42, nearest.MapId);
            Assert.Equal((2, 2, 0), (nearest.VoxelX, nearest.VoxelY, nearest.VoxelZ));
            Assert.Equal(0.375, nearest.TEntry, 9);
        }

        [Fact]
        public void MappartWithVoxelBlock_DoesNotFallBackToOuterBox_WhenVoxelMisses()
        {
            MappartVoxelRegistry.Clear();
            // 墙在 y=2；射线走 y=4.5 —— 仍在 part OBB（10³，中心 0）内，但体素层是空的。
            RegisterVoxel(43, GridWithWallAt(5, 7, 5, 2, 2, 0), DVector3.zero);
            var entity = EntityWithMappart(43);

            bool hit = CombatManager.TryFindNearestPart(entity,
                new DVector3(0.5, 4.5, 0.5), new DVector3(4.5, 4.5, 0.5),
                skipDestroyed: true, out _);

            Assert.False(hit);   // 外 box 会命中；体素不命中 ⇒ 证明没有回退
        }

        [Fact]
        public void MappartWithoutVoxelBlock_FallsBackToOuterBox()
        {
            MappartVoxelRegistry.Clear();   // 不注册块
            var entity = EntityWithMappart(44);

            bool hit = CombatManager.TryFindNearestPart(entity,
                new DVector3(0.5, 4.5, 0.5), new DVector3(4.5, 4.5, 0.5),
                skipDestroyed: true, out var nearest);

            Assert.True(hit);
            Assert.False(nearest.IsVoxel);
        }

        [Fact]
        public void PlainPart_StillUsesObb()
        {
            MappartVoxelRegistry.Clear();
            var entity = new SpaceEntity(2, 0);
            entity.SetParts(new List<SpacePart>
            {
                new() { partId = 1, defName = "PF_ShipPart_Cube", boundsSizeShip = new DVector3(10, 10, 10) },
            });

            bool hit = CombatManager.TryFindNearestPart(entity,
                new DVector3(0.5, 4.5, 0.5), new DVector3(4.5, 4.5, 0.5),
                skipDestroyed: true, out var nearest);

            Assert.True(hit);
            Assert.False(nearest.IsVoxel);
        }

        [Fact]
        public void TraceEntityParts_ReturnsVoxelHit_ForMappart()
        {
            MappartVoxelRegistry.Clear();
            RegisterVoxel(45, GridWithWallAt(5, 7, 5, 2, 2, 0), DVector3.zero);
            var entity = EntityWithMappart(45);

            var hits = new List<CombatManager.PartRayHit>();
            CombatManager.TraceEntityParts(entity,
                new DVector3(0.5, 2.5, 0.5), new DVector3(4.5, 2.5, 0.5), hits, skipDestroyed: false);

            var hit = Assert.Single(hits);
            Assert.True(hit.IsVoxel);
            Assert.Equal((2, 2, 0), (hit.VoxelX, hit.VoxelY, hit.VoxelZ));
        }

        [Fact]
        public void VoxelCellCenter_ConvertsToEntityLocal()
        {
            MappartVoxelRegistry.Clear();
            var voxel = new MappartVoxel
            {
                MapId = 46,
                Grid = GridWithWallAt(5, 7, 5, 2, 2, 0),
                LocalOffset = new DVector3(-2, -1, -2),
            };
            MappartVoxelRegistry.SetForTest(voxel);

            var part = new SpacePart
            {
                partId = 1,
                positionShip = new DVector3(1, 2, 3),
                rotationShip = DQuaternion.identity,
                linkedMapId = 46,
            };

            DVector3 center = MappartVoxelRegistry.CellCenterEntityLocal(part, 46, 2, 2, 0);
            // 块局部 (2.5, 2.5, 0.5) + offset(-2,-1,-2) = (0.5,1.5,-1.5)；+ positionShip = (1.5,3.5,1.5)
            Assert.Equal(1.5, center.x, 9);
            Assert.Equal(3.5, center.y, 9);
            Assert.Equal(1.5, center.z, 9);
        }

        // ── 2b：单 Mappart 船的宿主选择 ──

        private static (SpaceAiRuntimeTestHost Host, SpaceEntityGroup Group, SpaceEntity Entity, SpacePart Part)
            SingleMappartShip(int mapId, int extraParts = 0, DQuaternion? partRotation = null)
        {
            var host = new SpaceAiRuntimeTestHost();
            int gid = host.Space.AllocGroupId();
            int eid = host.Space.AllocEntityId();
            var group = new SpaceEntityGroup(gid, 2) { IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 0 };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)new DVector3(1000, 0, 0),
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
                boundsSizeShip = new DVector3(10, 10, 10),
                linkedMapId = mapId,
                rotationShip = partRotation ?? DQuaternion.identity,
            };
            var parts = new List<SpacePart> { part };
            for (int i = 0; i < extraParts; i++)
                parts.Add(new SpacePart { partId = i + 2, defName = "PF_ShipPart_Cube", boundsSizeShip = new DVector3(2, 2, 2) });
            entity.SetParts(parts);
            host.Space.RegisterEntity(entity);
            group.AddEntity(eid);
            return (host, group, entity, part);
        }

        [Fact]
        public void MapHull_SharedBlock_IsUsedAsShipHost()
        {
            MappartVoxelRegistry.Clear();
            var (host, group, entity, part) = SingleMappartShip(47);
            try
            {
                var grid = GridWithWallAt(5, 7, 5, 2, 2, 0);
                RegisterVoxel(47, grid, new DVector3(-2, -1, -2));

                Assert.True(VoxelShipSource.TryBuildMapHull(group, host.Space, out var built, out var offset));
                Assert.Same(grid, built);
                Assert.Equal(entity.Position + part.positionShip + new DVector3(-2, -1, -2), offset);
                Assert.True(VoxelShipSource.IsMapHullGroup(group, host.Space));
            }
            finally { host.Dispose(); }
        }

        [Fact]
        public void MapHull_RequiresExactlyOnePart_AndIdentityPartRotation()
        {
            MappartVoxelRegistry.Clear();
            var multi = SingleMappartShip(48, extraParts: 1);
            try
            {
                RegisterVoxel(48, GridWithWallAt(5, 7, 5, 2, 2, 0), DVector3.zero);
                Assert.False(VoxelShipSource.TryBuildMapHull(multi.Group, multi.Host.Space, out _, out _));
            }
            finally { multi.Host.Dispose(); }

            MappartVoxelRegistry.Clear();
            var rotated = SingleMappartShip(49, partRotation: DQuaternion.AngleAxis(0.3, new DVector3(0, 1, 0)));
            try
            {
                RegisterVoxel(49, GridWithWallAt(5, 7, 5, 2, 2, 0), DVector3.zero);
                Assert.False(VoxelShipSource.TryBuildMapHull(rotated.Group, rotated.Host.Space, out _, out _));
            }
            finally { rotated.Host.Dispose(); }
        }

        [Fact]
        public void MapHull_WithoutBlock_IsNotAHull()
        {
            MappartVoxelRegistry.Clear();
            var (host, group, _, _) = SingleMappartShip(50);
            try
            {
                Assert.False(VoxelShipSource.IsMapHullGroup(group, host.Space));
                Assert.False(VoxelShipSource.TryBuildMapHull(group, host.Space, out _, out _));
            }
            finally { host.Dispose(); }
        }
    }
}
