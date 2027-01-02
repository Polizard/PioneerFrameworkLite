using System.Collections.Generic;
using PioneerFramework.Combat;
using PioneerFramework.GroundAssembly;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **50 m AABB 改 MapPart 尺寸**（2026-12-20，授权件
    /// `后端变更授权-20261220-50mAABB改MapPart尺寸.md`）。
    ///
    /// 判据：MapPart 物理包络 = 地图足迹 × 7 m 体素带（y ∈ [-1, 6)，中心 +2.5）；
    /// 站体 / 组装舱盒 / 起飞挂图件都走同一份 <see cref="MapPartEnvelope"/>；
    /// 旧的 50 m 厚盒（y ∈ [-25, 25)）不再进入 AABB / 命中粗筛。
    /// </summary>
    public class MapPartEnvelopeTests
    {
        [Fact]
        public void Envelope_EqualsVoxelBand()
        {
            Assert.Equal(7, MapPartEnvelope.ThicknessMeters);
            Assert.Equal(VoxelMapSource.LayerCount, MapPartEnvelope.ThicknessMeters);
            Assert.Equal(VoxelMapSource.BandOriginY, MapPartEnvelope.BottomY);
            Assert.Equal(-1.0, MapPartEnvelope.BottomY);
            Assert.Equal(6.0, MapPartEnvelope.TopY);
            Assert.Equal(2.5, MapPartEnvelope.CenterY);
            Assert.Equal(new DVector3(0.0, 2.5, 0.0), MapPartEnvelope.CenterOffset);
            Assert.Equal(new DVector3(60, 7, 40), MapPartEnvelope.Size(60, 40));
        }

        [Fact]
        public void StationPart_EnvelopeMatchesMapFootprint()
        {
            var entity = SpaceMapGenerator.CreateStationEntity(1, 0, DVector3.zero, 60, 40);
            var part = entity.Parts[0];

            Assert.Equal(new DVector3(60, 7, 40), part.boundsSizeShip);
            Assert.Equal(new DVector3(0, 2.5, 0), part.boundsCenterShip);
            Assert.Equal(DVector3.zero, part.positionShip);

            Assert.True(entity.TryGetLocalBounds(out DVector3 min, out DVector3 max));
            Assert.Equal(new DVector3(-30, -1, -20), min);
            Assert.Equal(new DVector3(30, 6, 20), max);

            entity.GetAabbSystem(out DVector3 aMin, out DVector3 aMax);
            Assert.Equal(min, aMin);
            Assert.Equal(max, aMax);
            Assert.True(entity.GetPartAabbSystem(0, out DVector3 pMin, out DVector3 pMax));
            Assert.Equal(min, pMin);
            Assert.Equal(max, pMax);
        }

        [Fact]
        public void Cabin_EnvelopeAndStackOrigin_FollowMapHeight()
        {
            var spec = new RocketDesignSpec
            {
                parts = new List<DesignPartSpec>
                {
                    new() { defName = "PF_ShipPart_Tank_Debug", category = "tank", quantity = 1 },
                },
            };
            var parts = DesignPartAssembler.BuildParts(spec, 10, 12, out SpacePart cabin, _ => null);

            Assert.Equal(new DVector3(10, 7, 12), cabin.boundsSizeShip);
            Assert.Equal(new DVector3(0, 2.5, 0), cabin.boundsCenterShip);
            // 兜底 tank 2×6×2（stack 6）；堆叠起点 = 舱盒后面 = -mapHeight/2 = -6；首件中心 -6-3 = -9。
            Assert.Equal(-9.0, parts[1].positionShip.z, 9);
        }

        [Fact]
        public void VoxelAabb_AndPartHit_UseEnvelopeCenter()
        {
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Cube",
                boundsSizeShip = new DVector3(10, 7, 8),
                boundsCenterShip = new DVector3(0, 2.5, 0),
                linkedMapId = 7,
            };

            VoxelShipSource.PartAabbLocal(part, out DVector3 min, out DVector3 max);
            Assert.Equal(new DVector3(-5, -1, -4), min);
            Assert.Equal(new DVector3(5, 6, 4), max);

            var entity = new SpaceEntity(1, 0);
            entity.SetParts(new List<SpacePart> { part });
            // y=5 在体素带 [-1,6) 内 ⇒ 命中；y=10 在旧 50 m 盒 [-25,25) 内、但已在新包络外 ⇒ 不命中。
            Assert.True(CombatManager.TryIntersectPart(entity, part, 0,
                new DVector3(0, 5, -20), new DVector3(0, 5, 20), out _));
            Assert.False(CombatManager.TryIntersectPart(entity, part, 0,
                new DVector3(0, 10, -20), new DVector3(0, 10, 20), out _));
        }

        [Fact]
        public void EnvelopeCenter_RotatesOffsetWithPart()
        {
            // 绕 +X 转 180°：(0, 2.5, 0) → (0, -2.5, 0)；零偏移时逐位返回 positionShip。
            var rot = DQuaternion.AngleAxis(System.Math.PI, DVector3.right);
            var center = PartGeometry.EnvelopeCenterLocal(new DVector3(1, 2, 3), new DVector3(0, 2.5, 0), rot);
            Assert.Equal(1.0, center.x, 12);
            Assert.Equal(-0.5, center.y, 12);
            Assert.Equal(3.0, center.z, 12);

            var zero = PartGeometry.EnvelopeCenterLocal(new DVector3(1, 2, 3), DVector3.zero, rot);
            Assert.Equal(new DVector3(1, 2, 3), zero);
        }
    }
}
