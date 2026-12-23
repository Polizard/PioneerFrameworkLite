using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// T1：节点瓦片声明（纯数据层）。
    /// 设计：一个节点可声明多组瓦片；每组只有"距离 + 旋转 + 生成器 id + 附加数据"，
    /// 庞大数据（格子/邻接/顶点）放 Payload，由专业逻辑块解释。
    /// </summary>
    public class NodeTileDeclarationTests
    {
        [Fact]
        public void NodeState_DefaultsToNoTiles()
        {
            var node = new NodeState { Id = "hull" };
            Assert.NotNull(node.Tiles);
            Assert.Empty(node.Tiles);
        }

        [Fact]
        public void Tiles_RoundTripThroughCodec()
        {
            var node = new NodeState
            {
                Id = "hull",
                Tiles = new List<NodeTileDeclaration>
                {
                    new NodeTileDeclaration
                    {
                        Id = "deck",
                        GeneratorId = "test.tilegen.sample",
                        Distance = 1200.5,
                        RotationX = 0, RotationY = System.Math.Sin(0.125), RotationZ = 0, RotationW = System.Math.Cos(0.125),
                        Payload = "{\"columns\":256,\"rows\":3}",
                        Enabled = true
                    },
                    new NodeTileDeclaration
                    {
                        Id = "surface-2",
                        GeneratorId = "pfl.tilegen.planet",
                        Distance = -40,
                        Enabled = false
                    }
                }
            };
            NodeState back = MegastructureCodec.Clone(node);
            Assert.Equal(2, back.Tiles.Count);
            Assert.Equal("deck", back.Tiles[0].Id);
            Assert.Equal("test.tilegen.sample", back.Tiles[0].GeneratorId);
            Assert.Equal(1200.5, back.Tiles[0].Distance, 6);
            Assert.Equal(node.Tiles[0].RotationY, back.Tiles[0].RotationY, 9);
            Assert.Equal(node.Tiles[0].RotationW, back.Tiles[0].RotationW, 9);
            Assert.Equal("{\"columns\":256,\"rows\":3}", back.Tiles[0].Payload);
            Assert.False(back.Tiles[1].Enabled);
        }

        [Fact]
        public void UnknownGenerator_DoesNotBlockReading()
        {
            // 声明里写了框架不认识的生成器：数据层必须照读，不能抛也不能丢（运行时才查注册表）
            const string json = "{\"Id\":\"n\",\"Tiles\":[{\"Id\":\"t\",\"GeneratorId\":\"who.knows\",\"Distance\":3,\"Rotation\":{\"X\":0,\"Y\":0,\"Z\":0,\"W\":1},\"Payload\":\"{}\",\"Enabled\":true}]}";
            NodeState node = MegastructureCodec.Read<NodeState>(json);
            Assert.Single(node.Tiles);
            Assert.Equal("who.knows", node.Tiles[0].GeneratorId);
        }

        [Fact]
        public void Copy_NormalizesNonUnitRotation()
        {
            var source = new List<NodeTileDeclaration>
            {
                new NodeTileDeclaration
                {
                    Id = "deck",
                    GeneratorId = "test.tilegen.sample",
                    RotationX = 0, RotationY = 2, RotationZ = 0, RotationW = 0   // 长度 2，非单位
                },
                null!,                                        // 脏数据：跳过
                new NodeTileDeclaration
                {
                    Id = "zero",
                    GeneratorId = "pfl.tilegen.planet",
                    RotationX = 0, RotationY = 0, RotationZ = 0, RotationW = 0   // 零四元数 → 单位朝向
                }
            };
            List<NodeTileDeclaration> copy = NodeTileDeclarations.Copy(source);
            Assert.Equal(2, copy.Count);
            RotationData q = copy[0].ToRotation();
            double norm = System.Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
            Assert.Equal(1.0, norm, 9);
            Assert.Equal(1.0, q.Y, 9);
            Assert.Equal(1.0, copy[1].RotationW, 9);
            // 不得改动原对象
            Assert.Equal(2.0, source[0].RotationY, 9);
        }

        [Fact]
        public void MaterializationFields_RoundTripAndOldDeclarationsUseDefaults()
        {
            // 2026-12-23 自包含数据体：宿主层/tileIds/tag/物化指纹是追加字段，旧档缺省 = 未物化。
            var decl = new NodeTileDeclaration
            {
                Id = "ring",
                GeneratorId = "test.tilegen.sample",
                HostLayerId = 0,
                HostLayerDefName = "Surface",
                TileIds = new List<int> { 119904, 119905, 120671 },
                Tag = "mega:rms-ring-1/facility",
                Materialization = "ringlayout-v1:abc"
            };
            NodeTileDeclaration back = MegastructureCodec.Read<NodeTileDeclaration>(MegastructureCodec.Encode(decl));
            Assert.Equal(0, back.HostLayerId);
            Assert.Equal("Surface", back.HostLayerDefName);
            Assert.Equal(new List<int> { 119904, 119905, 120671 }, back.TileIds);
            Assert.Equal("mega:rms-ring-1/facility", back.Tag);
            Assert.Equal("ringlayout-v1:abc", back.Materialization);
            NodeTileDeclaration legacy = MegastructureCodec.Read<NodeTileDeclaration>("{\"Id\":\"old\",\"GeneratorId\":\"g\"}");
            Assert.Equal(-1, legacy.HostLayerId);
            Assert.Empty(legacy.TileIds);
            Assert.Equal("", legacy.Tag);
            Assert.Equal("", legacy.Materialization);
            List<NodeTileDeclaration> copy = NodeTileDeclarations.Copy(new[] { decl });
            Assert.Equal(0, copy[0].HostLayerId);
            Assert.Equal(3, copy[0].TileIds.Count);
            Assert.Equal("mega:rms-ring-1/facility", copy[0].Tag);
        }
    }
}
