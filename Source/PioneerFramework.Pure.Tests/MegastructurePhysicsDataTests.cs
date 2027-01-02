using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Megastructures;
using Xunit;

public class MegastructurePhysicsDataTests
{
    [Fact]
    public void OldNodeJsonDefaultsToLegacyNonPhysics()
    {
        NodeState node = MegastructureCodec.Read<NodeState>("{\"Id\":\"old\"}");
        Assert.NotNull(node.Physics);
        Assert.False(node.Physics.IsPhysicsBody);
        Assert.Empty(node.Physics.HardLinks);
        Assert.Equal(-1, node.Physics.GroupId);
    }

    [Fact]
    public void PhysicsBlockRoundtripsThroughCodec()
    {
        NodeState node = new NodeState { Id = "shell.node.1" };
        node.Physics.IsPhysicsBody = true;
        node.Physics.MassKg = 1200000.0;
        node.Physics.HardLinks.Add("shell.node.2");
        node.Physics.PositionSystem = new DVector3(1, 2, 3);
        node.Physics.VelocitySystem = new DVector3(4, 5, 6);
        node.Physics.AngularVelocity = new DVector3(0.1, 0.2, 0.3);
        node.Physics.Rotation = RotationData.AxisAngle(new DVector3(0, 1, 0), 0.5);
        node.Physics.PhysicsTick = 42.0;
        node.Physics.GroupId = 7;
        node.Physics.BodyId = 1;
        node.Physics.ControlRef = "ctrl-a";
        node.Physics.Collider.HalfExtents = new DVector3(2, 3, 4);
        node.Physics.Collider.Layer = "mega";
        node.Physics.Thrusters.Add(new PhysicsThrusterData { Id = "t1", LocalPosition = new DVector3(1, 0, 0), ThrustAxis = new DVector3(0, 0, 1), MaxThrustN = 5e6, PropellantDefName = "chem", Throttle = 0.25 });
        node.Physics.Material.DensityKgM3 = 3000; node.Physics.Material.TensileStrengthPa = 1e8; node.Physics.Damage = 0.4;
        string json = MegastructureCodec.Encode(node);
        NodeState back = MegastructureCodec.Read<NodeState>(json);
        Assert.True(back.Physics.IsPhysicsBody);
        Assert.Equal(1200000.0, back.Physics.MassKg);
        Assert.Equal(new List<string> { "shell.node.2" }, back.Physics.HardLinks);
        Assert.Equal(7, back.Physics.GroupId); Assert.Equal(1, back.Physics.BodyId);
        Assert.Equal(2, back.Physics.Collider.HalfExtents.x); Assert.Equal("mega", back.Physics.Collider.Layer);
        Assert.Single(back.Physics.Thrusters); Assert.Equal(5e6, back.Physics.Thrusters[0].MaxThrustN); Assert.Equal(0.25, back.Physics.Thrusters[0].Throttle);
        Assert.Equal(3000, back.Physics.Material.DensityKgM3); Assert.Equal(0.4, back.Physics.Damage);
        Assert.Equal("ctrl-a", back.Physics.ControlRef);
    }

    [Fact]
    public void NewNodeHasDefaults()
    {
        NodeState node = new NodeState { Id = "n" };
        Assert.False(node.Physics.IsPhysicsBody);
        Assert.Equal(-1, node.Physics.GroupId);
        Assert.Equal("Box", node.Physics.Collider.Shape);
        Assert.True(node.Physics.Material.YoungModulusPa > 0);
    }
}
