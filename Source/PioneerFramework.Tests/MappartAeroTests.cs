using System;
using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework.Components;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 2026-12-24 Phase2（Map/Mappart 气动 D5 A）：
    ///   · 单独 Mappart（无旋转、有体素块）⇒ 体素暴露面 24 桶建表；`SetCell` 改格 ⇒ 增量桶 + 版本重烘；
    ///   · 多 part Map / 旋转件 ⇒ 显式 `MapPartEnvelope` 包络盒（D1）+ 日志状态；
    ///   · `aeroDefInvalid` ⇒ 失败（不退回 T1）；全毁 ⇒ Empty。
    /// </summary>
    public class MappartAeroTests
    {
        private static readonly System.Reflection.MethodInfo PrepareMi =
            AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables")!;

        private static void Prepare(SpaceAiRuntimeTestHost host) => PrepareMi.Invoke(host.Space, null);

        private static VoxelGrid SlabGrid(out int[] solidCells)
        {
            const int nx = 4, ny = 7, nz = 4;
            var cells = new bool[nx * ny * nz];
            var tags = new byte[nx * ny * nz];
            for (int z = 0; z < 4; z++)
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 4; x++)
            {
                int idx = (z * ny + y) * nx + x;
                cells[idx] = true;
                tags[idx] = VoxelGrid.TagFloor;
            }
            solidCells = new int[4 * 7 * 4];
            return VoxelGrid.Build(cells, nx, ny, nz, tags)!;
        }

        private static (SpaceAiRuntimeTestHost host, SpaceEntityGroup group, SpaceEntity entity, SpacePart part,
            MappartVoxel voxel, int mapId) MapStation(bool withVoxel, bool rotated = false)
        {
            var host = new SpaceAiRuntimeTestHost();
            int mapId = 4100 + host.Space.AllocGroupId();
            host.Space.RegisterMapComponent(mapId, new SpaceMapComp(null!));
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0, IsActive = true, IsMovable = true, IsCollidable = false,
                useAeroTable = false, aeroDefCheckVersion = -1, aeroInMediumThisStep = true,
            };
            host.Space.RegisterGroup(group);
            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false, MapId = mapId,
            };
            var part = new SpacePart
            {
                partId = 1, defName = "PF_MapAeroPart", positionShip = DVector3.zero,
                boundsSizeShip = MapPartEnvelope.Size(4, 4), boundsCenterShip = MapPartEnvelope.CenterOffset,
                hp = 100f, linkedMapId = mapId,
                rotationShip = rotated ? DQuaternion.AngleAxis(0.6, DVector3.up) : DQuaternion.identity,
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            group.AddEntity(entity.EntityId);

            MappartVoxel voxel = null!;
            if (withVoxel)
            {
                voxel = new MappartVoxel
                {
                    MapId = mapId, PartId = part.partId, EntityId = entity.EntityId,
                    Grid = SlabGrid(out _), LocalOffset = DVector3.zero, Version = 1,
                };
                MappartVoxelRegistry.SetForTest(voxel);
            }
            return (host, group, entity, part, voxel, mapId);
        }

        [Fact]
        public void StandaloneMappart_VoxelFaces_BuildsTable_AndIncrementalEditRebakes()
        {
            var (host, group, _, _, voxel, mapId) = MapStation(withVoxel: true);
            try
            {
                using (host)
                {
                    Prepare(host);
                    Assert.True(group.useAeroTable);
                    Assert.NotNull(group.aeroTable);
                    // 4×2×4 实心体素板：前向 CdA = 0.35·4·2 = 2.8；顶向 = 0.35·4·4 = 5.6；侧向 = 0.35·2·4 = 2.8。
                    Assert.Equal(0.35 * 4 * 2, group.aeroTable!.DragAlphaValue(6, 0), 9);
                    Assert.Equal(0.35 * 4 * 4, group.aeroTable.DragAlphaValue(12, 0), 9);
                    Assert.Equal(0.35 * 2 * 4, group.aeroTable.DragBetaValue(5, 0), 9);
                    Assert.Equal(AeroTableSourceKind.VoxelFaces, group.aeroTableSourceKind);
                    Assert.Equal(mapId, group.aeroTableSourceId);
                    Assert.Equal(1, group.aeroTableSourceVersion);
                    int geomV = group.GeometryVersion;

                    // 来源与版本都没变 ⇒ 复用同一张表（统一缓存键命中，不重烘）。
                    var firstTable = group.aeroTable;
                    Prepare(host);
                    Assert.Same(firstTable, group.aeroTable);

                    // 地图改格：在 (1,2,1) 加一格墙（watcher 路径 = Grid.SetCell 回调 + Version++）。
                    voxel.Grid.SetCell(1, 2, 1, true, VoxelGrid.TagWall);
                    voxel.Version = 2;
                    Assert.Equal(geomV, group.GeometryVersion);   // 地图内容变化不 bump GeometryVersion
                    Prepare(host);
                    Assert.Equal(2, group.aeroTableSourceVersion);
                    Assert.Equal(AeroTableSourceKind.VoxelFaces, group.aeroTableSourceKind);
                    Assert.Equal(geomV, group.aeroTableGeometryVersion);
                    // 侧向（+X）投影面积 +1 m² ⇒ +0.35。
                    Assert.Equal(0.35 * 2 * 4 + 0.35, group.aeroTable!.DragBetaValue(5, 0), 9);

                    // 增量桶 == 全量重建桶且烘出的表一致。
                    var fresh = new AeroVoxelBuckets();
                    fresh.Rebuild(voxel.Grid);
                    Assert.True(GroupAeroTable.TryBuildFromFaces(null, fresh.Area, fresh.Hx, fresh.Hy, fresh.Hz,
                        1.0, DVector3.zero, group.GeometryVersion, out var freshTable));
                    Assert.Equal(freshTable!.DragAlphaValue(6, 0), group.aeroTable.DragAlphaValue(6, 0), 12);
                    Assert.Equal(freshTable.DragBetaValue(5, 0), group.aeroTable.DragBetaValue(5, 0), 12);
                }
            }
            finally { MappartVoxelRegistry.Drop(mapId); }
        }

        [Fact]
        public void MultiPartMap_EnvelopeBox_UsesMapPartEnvelopeAndOtherParts()
        {
            var (host, group, entity, part, _, mapId) = MapStation(withVoxel: false);
            try
            {
                using (host)
                {
                    var extra = new SpacePart
                    {
                        partId = 2, defName = "PF_Extra", positionShip = new DVector3(4, 0, 0),
                        boundsSizeShip = new DVector3(2, 2, 2), hp = 100f,
                    };
                    extra.AddComponent(new HullMassComponent { mass = 10f });
                    Assert.True(entity.AddPart(extra));
                    Prepare(host);
                    Assert.True(group.useAeroTable);
                    Assert.NotNull(group.aeroTable);
                    // MapPartEnvelope(4,4)=x[-2,2]×y[-1,6]×z[-2,2]；extra x[3,5]×y[-1,1]×z[-1,1]
                    // ⇒ 包络 x[-2,5](7)×y[-1,6](7)×z[-2,2](4)：前向 CdA = 0.35·7·7 = 17.15。
                    Assert.Equal(0.35 * 7 * 7, group.aeroTable!.DragAlphaValue(6, 0), 9);
                    Assert.Equal(AeroTableSourceKind.EnvelopeBox, group.aeroTableSourceKind);
                    Assert.Equal(-1, group.aeroTableSourceId);
                    Assert.Equal(-1, group.aeroTableSourceVersion);
                    Assert.True(group.aeroMapEnvelopeLogged);
                    Assert.Equal(mapId, part.linkedMapId);
                }
            }
            finally { MappartVoxelRegistry.Drop(mapId); }
        }

        [Fact]
        public void RotatedStandaloneMappart_ExplicitEnvelopeBoxPath()
        {
            var (host, group, _, _, _, mapId) = MapStation(withVoxel: true, rotated: true);
            try
            {
                using (host)
                {
                    Prepare(host);
                    Assert.True(group.useAeroTable);
                    Assert.NotNull(group.aeroTable);
                    Assert.True(group.aeroMapEnvelopeLogged);
                    Assert.Equal(AeroTableSourceKind.EnvelopeBox, group.aeroTableSourceKind);
                    Assert.Equal(-1, group.aeroTableSourceId);
                    Assert.Equal(-1, group.aeroTableSourceVersion);
                    Assert.True(group.aeroTable!.hasGeometry);
                }
            }
            finally { MappartVoxelRegistry.Drop(mapId); }
        }

        [Fact]
        public void StandaloneMappart_AeroDefInvalid_FailsInsteadOfFallingBack()
        {
            var (host, group, _, part, _, mapId) = MapStation(withVoxel: true);
            try
            {
                using (host)
                {
                    part.aeroDefResolved = true;
                    part.aeroDefInvalid = true;
                    Prepare(host);
                    Assert.True(group.useAeroTable);
                    Assert.Null(group.aeroTable);
                    Assert.Equal(group.GeometryVersion, group.aeroTableGeometryVersion);
                }
            }
            finally { MappartVoxelRegistry.Drop(mapId); }
        }

        [Fact]
        public void StandaloneMappart_AllDestroyed_GivesEmptyTable()
        {
            var (host, group, entity, part, _, mapId) = MapStation(withVoxel: true);
            try
            {
                using (host)
                {
                    Prepare(host);
                    Assert.NotNull(group.aeroTable);
                    entity.MarkPartDestroyed(part.partId);
                    Prepare(host);
                    Assert.NotNull(group.aeroTable);
                    Assert.False(group.aeroTable!.hasGeometry);
                    // 件摧毁后组不再挂图（GetLinkedMapComp=null）⇒ 统一解析归入 SinglePartBox（全毁仍 Empty）。
                    Assert.Equal(AeroTableSourceKind.SinglePartBox, group.aeroTableSourceKind);
                }
            }
            finally { MappartVoxelRegistry.Drop(mapId); }
        }

        [Fact]
        public void MappartSource_Changes_WhenRotationToggles_RebuildsWithNewKind()
        {
            var (host, group, _, part, _, mapId) = MapStation(withVoxel: true, rotated: true);
            try
            {
                using (host)
                {
                    Prepare(host);
                    Assert.Equal(AeroTableSourceKind.EnvelopeBox, group.aeroTableSourceKind);
                    Assert.Equal(-1, group.aeroTableSourceId);
                    Assert.Equal(-1, group.aeroTableSourceVersion);

                    // 旋转件解除旋转 ⇒ 来源切换为体素面（GeometryVersion 变 ⇒ 重烘）。
                    part.rotationShip = DQuaternion.identity;
                    part.NotifyGeometryChanged();
                    Prepare(host);
                    Assert.Equal(AeroTableSourceKind.VoxelFaces, group.aeroTableSourceKind);
                    Assert.Equal(mapId, group.aeroTableSourceId);
                    Assert.Equal(1, group.aeroTableSourceVersion);
                    Assert.NotNull(group.aeroTable);
                    Assert.Equal(0.35 * 4 * 2, group.aeroTable!.DragAlphaValue(6, 0), 9);

                    // 再旋转回去 ⇒ 来源切回包络盒（键切换，不沿用旧体素表）。
                    part.rotationShip = DQuaternion.AngleAxis(0.6, DVector3.up);
                    part.NotifyGeometryChanged();
                    Prepare(host);
                    Assert.Equal(AeroTableSourceKind.EnvelopeBox, group.aeroTableSourceKind);
                    Assert.Equal(-1, group.aeroTableSourceId);
                    Assert.Equal(-1, group.aeroTableSourceVersion);
                    Assert.NotNull(group.aeroTable);
                }
            }
            finally { MappartVoxelRegistry.Drop(mapId); }
        }

        [Fact]
        public void MappartVoxel_ExistingCellChangedObserver_IsPreservedAfterAeroAttach()
        {
            var (host, group, _, _, voxel, mapId) = MapStation(withVoxel: true);
            try
            {
                using (host)
                {
                    int observed = 0;
                    voxel.Grid.CellChanged += (g, x, y, z, os, ot, ns, nt) => observed++;
                    Prepare(host);
                    Assert.Equal(0, observed);

                    // 气动建桶挂载后（`+=`），既有观察者仍收到回调，且桶增量仍生效。
                    voxel.Grid.SetCell(1, 2, 1, true, VoxelGrid.TagWall);
                    voxel.Version = 2;
                    Assert.Equal(1, observed);
                    Prepare(host);
                    Assert.Equal(2, group.aeroTableSourceVersion);
                    Assert.Equal(0.35 * 2 * 4 + 0.35, group.aeroTable!.DragBetaValue(5, 0), 9);
                }
            }
            finally { MappartVoxelRegistry.Drop(mapId); }
        }
    }
}
