using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>T2：瓦片生成器注册表。T3：瓦片位姿换算。</summary>
    public class TileGeneratorRegistryTests
    {
        private sealed class FakeGenerator : ITileGenerator
        {
            public FakeGenerator(string id, bool valid = true)
            {
                Id = id;
                Valid = valid;
            }

            public string Id { get; }
            public bool Valid { get; }
            public int Created;

            public FrameworkResult Validate(NodeTileDeclaration declaration)
                => Valid ? FrameworkResult.Ok() : FrameworkResult.Reject("FakeReject");

            public FrameworkResult Create(NodeTileDeclaration declaration, NodeTileContext context,
                                          out TileGeneratorReceipt receipt)
            {
                Created++;
                receipt = new TileGeneratorReceipt(context.TileInstanceId, 1);
                return FrameworkResult.Ok();
            }

            public FrameworkResult Destroy(string instanceId, string operationId) => FrameworkResult.Ok();

            public bool IsAvailable(string instanceId) => true;
        }

        [Fact]
        public void Register_RejectsDuplicateAndEmptyIds()
        {
            var registry = new StructureTileGeneratorRegistry();
            Assert.True(registry.Register(new FakeGenerator("a")).Success);
            FrameworkResult again = registry.Register(new FakeGenerator("a"));
            Assert.False(again.Success);
            Assert.Equal(StructureTileGeneratorRegistry.InvalidGenerator, again.Code);
            Assert.False(registry.Register(new FakeGenerator("")).Success);
            Assert.False(registry.Register(null!).Success);
        }

        [Fact]
        public void Find_And_Validate_ReportStableCodes()
        {
            var registry = new StructureTileGeneratorRegistry();
            var ok = new FakeGenerator("test.tilegen.sample");
            registry.Register(ok);
            var bad = new FakeGenerator("bad", valid: false);
            registry.Register(bad);

            Assert.Same(ok, registry.Find("test.tilegen.sample"));
            Assert.Null(registry.Find("nope"));

            Assert.True(registry.Validate(new NodeTileDeclaration { GeneratorId = "test.tilegen.sample" }).Success);

            FrameworkResult unknown = registry.Validate(new NodeTileDeclaration { GeneratorId = "who.knows" });
            Assert.False(unknown.Success);
            Assert.Equal(StructureTileGeneratorRegistry.GeneratorMissing, unknown.Code);

            FrameworkResult rejected = registry.Validate(new NodeTileDeclaration { GeneratorId = "bad" });
            Assert.False(rejected.Success);
            Assert.Equal("FakeReject", rejected.Code);
        }

        [Fact]
        public void NodeTilePose_ZeroOffsetEqualsNodePose()
        {
            var node = new SpatialState(4, new DVector3(10, 20, 30), new DVector3(0, 0, 1),
                                        RotationData.AxisAngle(new DVector3(0, 1, 0), 0.7),
                                        new DVector3(0, 0.1, 0), 100);
            FrameworkResult result = NodeTilePose.Resolve(node,
                new NodeTileDeclaration { Distance = 0 },
                out SpatialState tile);
            Assert.True(result.Success);
            Assert.Equal(node.FrameId, tile.FrameId);
            Assert.Equal(node.PositionSystem.v.x, tile.PositionSystem.v.x, 9);
            Assert.Equal(node.PositionSystem.v.z, tile.PositionSystem.v.z, 9);
            Assert.Equal(node.Rotation.X, tile.Rotation.X, 9);
            Assert.Equal(node.Rotation.W, tile.Rotation.W, 9);
        }

        [Fact]
        public void NodeTilePose_DistanceAlongNodeNormal_AndRotationRightMultiplied()
        {
            // 节点绕 X 轴转 90°：局部 +Z 变成世界 -Y（右手系：Rotate(0,0,1) = (0,-1,0)）
            var node = new SpatialState(1, new DVector3(0, 0, 0), new DVector3(0, 0, 0),
                                        RotationData.AxisAngle(new DVector3(1, 0, 0), System.Math.PI / 2),
                                        new DVector3(0, 0, 0), 0);
            var decl = new NodeTileDeclaration
            {
                Distance = 5,
                RotationX = 0, RotationY = System.Math.Sin(System.Math.PI / 2),
                RotationZ = 0, RotationW = System.Math.Cos(System.Math.PI / 2)
            };
            Assert.True(NodeTilePose.Resolve(node, decl, out SpatialState tile).Success);
            Assert.Equal(0.0, tile.PositionSystem.v.x, 6);
            Assert.Equal(-5.0, tile.PositionSystem.v.y, 6);
            Assert.Equal(0.0, tile.PositionSystem.v.z, 6);

            // 朝向 = 节点朝向 × 声明朝向（右乘），且结果仍是单位四元数
            RotationData expected = node.Rotation * decl.ToRotation();
            Assert.Equal(expected.X, tile.Rotation.X, 6);
            Assert.Equal(expected.Y, tile.Rotation.Y, 6);
            Assert.Equal(expected.Z, tile.Rotation.Z, 6);
            double norm = System.Math.Sqrt(tile.Rotation.X * tile.Rotation.X + tile.Rotation.Y * tile.Rotation.Y
                                           + tile.Rotation.Z * tile.Rotation.Z + tile.Rotation.W * tile.Rotation.W);
            Assert.Equal(1.0, norm, 9);
        }
    }
}
