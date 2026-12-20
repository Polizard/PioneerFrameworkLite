using System.Collections.Generic;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>G-02：操舵入口在地面 / 已绑定 pocket / 未绑定 pocket 三种位置的显式行为。</summary>
    public class SteeringConsoleEntryTests
    {
        [Fact]
        public void ResolveSteeringGroup_DistinguishesGroundBoundAndUnboundMaps()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var group = new SpaceEntityGroup(10, 9) { CelestialBodyId = -1 };
            host.Space.RegisterGroup(group);
            var entity = new SpaceEntity(42, 9) { GroupId = group.GroupId };
            host.Space.RegisterEntity(entity);

            var ground = new Map
            {
                info = new MapInfo { Size = new IntVec3(8, 1, 8) },
                uniqueID = 1,
                components = new List<MapComponent>()
            };
            Assert.False(CompSteeringConsole.TryResolveSteeringGroup(ground, out int groundGroup, out string groundReason));
            Assert.Equal(-1, groundGroup);
            Assert.Contains("未起飞", groundReason);

            // 落地会给殖民地地图加 SpaceMapComp（LandingMapTransferService.TryPlace）：
            // 地面判定必须先看 IsPocketMap，不能被存在 SpaceMapComp 骗成船内景。
            var groundComp = new SpaceMapComp(ground) { ownerEntityId = -1, ownerPartId = -1 };
            ground.components.Add(groundComp);
            Assert.False(CompSteeringConsole.TryResolveSteeringGroup(ground, out _, out groundReason));
            Assert.Contains("未起飞", groundReason);
            groundComp.ownerEntityId = entity.EntityId;
            groundComp.ownerPartId = 1;
            Assert.False(CompSteeringConsole.TryResolveSteeringGroup(ground, out _, out groundReason));
            Assert.Contains("未起飞", groundReason);

            var pocket = new Map
            {
                info = new MapInfo { Size = new IntVec3(8, 1, 8), isPocketMap = true },
                uniqueID = 2,
                components = new List<MapComponent>()
            };
            var boundComp = new SpaceMapComp(pocket) { ownerEntityId = entity.EntityId, ownerPartId = 1 };
            pocket.components.Add(boundComp);
            Assert.True(CompSteeringConsole.TryResolveSteeringGroup(pocket, out int boundGroup, out string boundReason));
            Assert.Equal(group.GroupId, boundGroup);
            Assert.Equal("", boundReason);

            boundComp.ownerEntityId = -1;
            Assert.False(CompSteeringConsole.TryResolveSteeringGroup(pocket, out int unboundGroup, out string unboundReason));
            Assert.Equal(-1, unboundGroup);
            Assert.Contains("ownerEntityId", unboundReason);
        }
    }
}
