using System;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 2026-12-28 通用返回/对接接口的契约测试（不启动游戏）：
    /// · GroupLandingEvent / GroupLandingOutcome / GroupSafelyLanded / GroupCrashed 为新增公开面，默认状态不影响旧档；
    /// · CraftDockingService.AddDockingInterface 让无图 CraftRecord 仅靠 hullBounds + 接口即可被 DockPlanner 合成机械对接候选；
    /// 真实接地事件触发顺序/物理阈值在游戏内 LandingAcceptanceRunner 与 NFexp 实机验收覆盖。
    /// </summary>
    public class GroupLandingContractTests
    {
        [Fact]
        public void GroupLandingContract_DefaultsAndPublicSurface()
        {
            var g = new SpaceEntityGroup(1, 0);
            Assert.Equal(0.0, g.flightMaxAltitudeMeters);
            Assert.False(g.flightHasExitedAtmosphere);
            Assert.Equal(GroupLandingOutcome.None, g.lastLandingOutcome);
            Assert.Equal(-1.0, g.lastLandingGroundSpeedMps);
            Assert.Equal(-1.0, g.lastLandingPhysicsTick);
            Assert.Equal(-1, g.lastLandingBodyId);

            var evt = new GroupLandingEvent
            {
                groupId = 7, bodyId = 3, groundSpeedMps = 11.5, physicsTick = 99.0,
                positionBody = new DVector3(1, 2, 3), latitudeRad = 0.1, longitudeRad = 0.2,
                maxAltitudeMeters = 123456.0, hasExitedAtmosphere = true,
                outcome = GroupLandingOutcome.SafelyLanded, reason = "test"
            };
            Assert.Equal(GroupLandingOutcome.SafelyLanded, evt.outcome);
            Assert.True(evt.hasExitedAtmosphere);
            Assert.Equal(123456.0, evt.maxAltitudeMeters);
            // 新事件不取代 GroupLanded：两个事件都必须存在且独立声明。
            Assert.NotNull(typeof(SpaceGameComp).GetEvent("GroupLanded"));
            Assert.NotNull(typeof(SpaceGameComp).GetEvent("GroupSafelyLanded"));
            Assert.NotNull(typeof(SpaceGameComp).GetEvent("GroupCrashed"));
            Assert.NotEqual(typeof(SpaceGameComp).GetEvent("GroupLanded")!.EventHandlerType,
                typeof(SpaceGameComp).GetEvent("GroupSafelyLanded")!.EventHandlerType);
            Assert.Equal(typeof(Action<GroupLandingEvent>), typeof(SpaceGameComp).GetEvent("GroupSafelyLanded")!.EventHandlerType);
            Assert.Equal(typeof(Action<GroupLandingEvent>), typeof(SpaceGameComp).GetEvent("GroupCrashed")!.EventHandlerType);
        }

        [Fact]
        public void MaplessCraftRecords_WithDockingInterfaces_FindMechanicalCandidate()
        {
            var host = new CraftRecord { craftId = 11, name = "NF host", kind = CraftKind.RocketStack, hullBounds = new Vector3(8, 8, 8), mapId = -1 };
            var visitor = new CraftRecord { craftId = 12, name = "NF visitor", kind = CraftKind.RocketStack, hullBounds = new Vector3(8, 8, 8), mapId = -1 };
            var h = CraftDockingService.AddDockingInterface(host, "dock-east",
                new Vector3(4, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1),
                width: 2, height: 2, channelMinLength: 0.5f, channelMaxLength: 4f,
                supportsTraversable: false, supportsMechanical: true, sharePower: true, shareFuel: true, shareCargo: true);
            var v = CraftDockingService.AddDockingInterface(visitor, "dock-west",
                new Vector3(-4, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 0, 1),
                width: 2, height: 2, channelMinLength: 0.5f, channelMaxLength: 4f,
                supportsTraversable: false, supportsMechanical: true, sharePower: true, shareFuel: true, shareCargo: true);
            Assert.NotNull(h); Assert.NotNull(v);
            Assert.Single(host.dockingInterfaces);
            Assert.Equal(CraftMountKind.Docking, host.dockingInterfaces[0].kind);

            // 同 id 覆盖，不重复堆叠。
            CraftDockingService.AddDockingInterface(host, "dock-east",
                new Vector3(4, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1),
                supportsTraversable: false, supportsMechanical: true, sharePower: true, shareFuel: true, shareCargo: true);
            Assert.Single(host.dockingInterfaces);

            CraftDockingSearchResult search = CraftDockingService.Search(host, visitor, new DockRequest { mode = DockMode.Mechanical });
            Assert.True(search.success, search.message + " | " + search.designNote + " | failures=" + string.Join(";", search.failures.Select(f => f.code + ":" + f.message)));
            Assert.NotNull(search.best);
            DockTransferCapabilities caps = CraftDockingService.GetTransferCapabilities(search.best);
            Assert.True((caps & DockTransferCapabilities.Power) != 0, caps.ToString());
            Assert.True((caps & DockTransferCapabilities.Fuel) != 0, caps.ToString());
            Assert.True((caps & DockTransferCapabilities.Cargo) != 0, caps.ToString());
            Assert.True((caps & DockTransferCapabilities.Crew) == 0, caps.ToString());
            // 可通行模式在只有机械接口时不得给出候选（不静默降级）。
            CraftDockingSearchResult trav = CraftDockingService.Search(host, visitor, new DockRequest { mode = DockMode.Traversable });
            Assert.NotNull(trav.search);
            Assert.True(trav.search.candidates.Count == 0);
            Assert.True(trav.search.mechanicalAlternativeAvailable, "机械可行应通过 mechanicalAlternativeAvailable 暴露，供调用方明确选择");
        }
    }
}
