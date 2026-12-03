using System;
using System.Collections.Generic;
using PioneerFramework;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// `VoxelShipSource`（船体 → 1 m 体素）的烘焙契约（2026-11-28）：
    /// 格框取 floor/ceil、并集不重不漏、旋转件保守放大、退化件返回 null、同输入逐位同输出。
    /// </summary>
    public class VoxelShipSourceTests
    {
        private static SpacePart Box(double x, double y, double z,
            double sx, double sy, double sz, DQuaternion? rot = null)
            => new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Cube",
                positionShip = new DVector3(x, y, z),
                boundsSizeShip = new DVector3(sx, sy, sz),
                rotationShip = rot ?? DQuaternion.identity,
            };

        private static int SolidCount(VoxelGrid g)
        {
            int n = 0;
            for (int z = 0; z < g.Nz; z++)
                for (int y = 0; y < g.Ny; y++)
                    for (int x = 0; x < g.Nx; x++)
                        if (g.IsSolid(x, y, z)) n++;
            return n;
        }

        [Fact]
        public void EmptyOrNullParts_ReturnsNull()
        {
            Assert.Null(VoxelShipSource.Build((IReadOnlyList<SpacePart>)null, out _));
            Assert.Null(VoxelShipSource.Build(new List<SpacePart>(), out _));
        }

        [Fact]
        public void SingleBox_CoversExactCells()
        {
            var parts = new List<SpacePart> { Box(0, 0, 0, 4, 6, 8) };
            var g = VoxelShipSource.Build(parts, out var off);

            Assert.NotNull(g);
            Assert.Equal(4, g.Nx);
            Assert.Equal(6, g.Ny);
            Assert.Equal(8, g.Nz);
            Assert.Equal(-2.0, off.x, 9);
            Assert.Equal(-3.0, off.y, 9);
            Assert.Equal(-4.0, off.z, 9);
            Assert.Equal(4 * 6 * 8, SolidCount(g));
        }

        [Fact]
        public void TwoDisjointBoxes_UnionWithoutOverlap()
        {
            var parts = new List<SpacePart> { Box(0, 0, 0, 2, 2, 2), Box(10, 0, 0, 2, 2, 2) };
            var g = VoxelShipSource.Build(parts, out var off);

            Assert.NotNull(g);
            Assert.Equal(-1.0, off.x, 9);
            Assert.Equal(12, g.Nx);      // [-1, 11)
            Assert.Equal(2, g.Ny);
            Assert.Equal(2, g.Nz);
            Assert.Equal(8 + 8, SolidCount(g));
        }

        [Fact]
        public void OverlappingBoxes_CountOnce()
        {
            var parts = new List<SpacePart> { Box(0, 0, 0, 2, 2, 2), Box(1, 0, 0, 2, 2, 2) };
            var g = VoxelShipSource.Build(parts, out _);

            Assert.NotNull(g);
            // 并集 x 覆盖 [-1,2) = 3 格，y/z 各 2 格
            Assert.Equal(3, g.Nx);
            Assert.Equal(12, SolidCount(g));
        }

        [Fact]
        public void Rotated45_IsConservativeAabb()
        {
            var rot = DQuaternion.AngleAxis(Math.PI / 4.0, new DVector3(0, 0, 1));
            var parts = new List<SpacePart> { Box(0, 0, 0, 4, 4, 4, rot) };
            var g = VoxelShipSource.Build(parts, out var off);

            Assert.NotNull(g);
            // 半长 = 2·(|cos|+|sin|) = 2.8284 ⇒ floor −3 / ceil 3
            Assert.Equal(6, g.Nx);
            Assert.Equal(6, g.Ny);
            Assert.Equal(4, g.Nz);
            Assert.Equal(-3.0, off.x, 9);
            Assert.Equal(-3.0, off.y, 9);
            Assert.Equal(6 * 6 * 4, SolidCount(g));
        }

        [Fact]
        public void FractionalPosition_GridCoversPartAabb()
        {
            var parts = new List<SpacePart> { Box(-7.3, 2.1, 12.4, 3, 3, 6) };
            var g = VoxelShipSource.Build(parts, out var off);

            Assert.NotNull(g);
            Assert.Equal(-9.0, off.x, 9);   // floor(−8.8)
            Assert.Equal(0.0, off.y, 9);     // floor(0.6)
            Assert.Equal(9.0, off.z, 9);     // floor(9.4)
            Assert.Equal(4, g.Nx);           // ⌈−5.8⌉ − (−9)
            Assert.Equal(4, g.Ny);
            Assert.Equal(7, g.Nz);

            // 网格连续区间必须包住零件 AABB
            double gx0 = off.x, gy0 = off.y, gz0 = off.z;
            double gx1 = off.x + g.Nx, gy1 = off.y + g.Ny, gz1 = off.z + g.Nz;
            Assert.True(gx0 <= -8.8 && gx1 >= -5.8);
            Assert.True(gy0 <= 0.6 && gy1 >= 3.6);
            Assert.True(gz0 <= 9.4 && gz1 >= 15.4);
        }

        [Fact]
        public void NoCollidePart_IsExcludedFromGrid()
        {
            var solid = Box(0, 0, 0, 2, 2, 2);
            var skipped = Box(10, 0, 0, 2, 2, 2);
            skipped.noCollide = true;
            var g = VoxelShipSource.Build(new List<SpacePart> { solid, skipped }, out var off);

            Assert.NotNull(g);
            Assert.Equal(-1.0, off.x, 9);
            Assert.Equal(2, g.Nx);       // 只包住 solid，10 处的 noCollide 不进网格
            Assert.Equal(8, SolidCount(g));
        }

        [Fact]
        public void NonCollidableEntity_ReturnsNull()
        {
            var e = new SpaceEntity(1, 0) { IsCollidable = false };
            e.SetParts(new List<SpacePart> { Box(0, 0, 0, 2, 2, 2) }, false);

            Assert.Null(VoxelShipSource.Build(e, out _));
        }

        [Fact]
        public void SameInput_IsBitIdentical()
        {
            var parts = new List<SpacePart>
            {
                Box(0, 0, 0, 4, 6, 8),
                Box(8, 2, -12, 3, 3, 3, DQuaternion.AngleAxis(0.3, new DVector3(1, 0, 0))),
            };
            var a = VoxelShipSource.Build(parts, out var oa);
            var b = VoxelShipSource.Build(parts, out var ob);

            Assert.NotNull(a);
            Assert.NotNull(b);
            Assert.Equal(a.Nx, b.Nx);
            Assert.Equal(a.Ny, b.Ny);
            Assert.Equal(a.Nz, b.Nz);
            Assert.Equal(oa.x, ob.x, 12);
            Assert.Equal(oa.y, ob.y, 12);
            Assert.Equal(oa.z, ob.z, 12);
            for (int z = 0; z < a.Nz; z++)
                for (int y = 0; y < a.Ny; y++)
                    for (int x = 0; x < a.Nx; x++)
                        Assert.Equal(a.IsSolid(x, y, z), b.IsSolid(x, y, z));
        }

        [Fact]
        public void DegenerateParts_ReturnNull()
        {
            // 零尺寸：一个格都不该标
            Assert.Null(VoxelShipSource.Build(new List<SpacePart> { Box(0, 0, 0, 0, 0, 0) }, out _));
            // 病态大件：超 MaxCells，宁可不挂宿主
            Assert.Null(VoxelShipSource.Build(new List<SpacePart> { Box(0, 0, 0, 3000, 3000, 3000) }, out _));
        }

        [Fact]
        public void PartAabbLocal_RotatedHalfExtents()
        {
            var rot = DQuaternion.AngleAxis(Math.PI / 4.0, new DVector3(0, 0, 1));
            VoxelShipSource.PartAabbLocal(Box(0, 0, 0, 4, 4, 4, rot), out var lo, out var hi);

            double expected = 2.0 * (Math.Cos(Math.PI / 4.0) + Math.Sin(Math.PI / 4.0));
            Assert.Equal(-expected, lo.x, 9);
            Assert.Equal(expected, hi.x, 9);
            Assert.Equal(-2.0, lo.z, 9);   // z 轴未动
            Assert.Equal(2.0, hi.z, 9);
        }
    }
}
