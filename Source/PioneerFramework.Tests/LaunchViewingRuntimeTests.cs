using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>阶段二 S05 观看运行时测试：地面跟随→PFView 过渡/跟随、退出观看不中止任务且不切控制权、与真实任务推进共用物理时间。</summary>
    public sealed class LaunchViewingRuntimeTests
    {
        private sealed class TestDefs : IDisposable
        {
            private readonly ShipPartDef[] previousParts = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            private readonly PropellantDef[] previousProps = DefDatabase<PropellantDef>.AllDefsListForReading.ToArray();

            public TestDefs()
            {
                DefDatabase<ShipPartDef>.Add(new ShipPartDef { defName = "PF_Test_Part", label = "测试零件", category = "hull", massKg = 10f });
                DefDatabase<PropellantDef>.Add(new PropellantDef { defName = "PF_Propellant_Chemical", label = "化学工质" });
            }

            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previousParts);
                DefDatabase<PropellantDef>.Clear();
                DefDatabase<PropellantDef>.Add(previousProps);
            }
        }

        private sealed class FakeWorld : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly SpaceGameComp SpaceGame;
            public readonly CraftRegistry Registry;
            public readonly CraftDesignStore Designs;
            public readonly RocketLaunchController LaunchController;
            public readonly LaunchMissionService Missions;
            public readonly LaunchViewingService Viewing;

            public FakeWorld()
            {
                previous = Current.Game;
                Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
                SpaceGame = new SpaceGameComp(Game);
                Registry = new CraftRegistry(Game);
                Designs = new CraftDesignStore(Game);
                LaunchController = new RocketLaunchController(Game);
                Missions = new LaunchMissionService(Game);
                Viewing = new LaunchViewingService(Game);
                Game.components = new List<GameComponent> { SpaceGame, Registry, Designs, LaunchController, Missions, Viewing };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class FakeLauncher : ILaunchMissionLauncher
        {
            public int groupId = -1;
            public int entityId = -1;
            public int groundMapId = 1;
            public int cellX = 5;
            public int cellZ = 6;
            public LaunchMissionLaunchOutcome TryLaunch(LaunchMission mission, LaunchMissionStartRequest request) => new()
            {
                success = true, groupId = groupId, entityId = entityId, groundMapId = groundMapId,
                launchCellX = cellX, launchCellZ = cellZ, message = "模拟发射成功", evidence = "fake-launcher"
            };
        }

        private sealed class FakeReader : IFlightStateReader
        {
            public double altitude = 100.0;
            public double fuelFraction = 1.0;
            public int currentStageId = 1;
            public bool hasOrbit;
            public bool groupExists = true;
            public bool groupActive = true;

            public FlightProgramContext Read(FlightStateReadRequest request) => new()
            {
                groupId = request.groupId, physicsTick = request.physicsTick, altitudeMeters = altitude,
                radiusMeters = SpaceConstants.PlanetRadiusMeters + altitude, speedMetersPerSecond = 1000.0,
                fuelFraction = fuelFraction, currentStageId = currentStageId, hasOrbit = hasOrbit,
                groupExists = groupExists, groupActive = groupActive
            };
        }

        private sealed class FakeCamera : ILaunchViewingCameraAdapter
        {
            public readonly List<string> calls = new();
            public int lastGroundMapId = -1;
            public int lastGroupId = -1;
            public bool lastOpenTab;
            public bool lastRestore;
            public int missionIdAtGround = -1;

            public bool BeginGroundFollow(int missionId, int groundMapId, int cellX, int cellZ, out string note)
            {
                calls.Add("ground");
                missionIdAtGround = missionId;
                lastGroundMapId = groundMapId;
                note = "fake-ground-follow";
                return true;
            }

            public bool OpenPfViewAndFollow(int missionId, int groupId, bool openTab, out string note)
            {
                calls.Add("open");
                lastGroupId = groupId;
                lastOpenTab = openTab;
                note = "fake-open-pfview";
                return true;
            }

            public bool FollowGroup(int missionId, int groupId, out string note)
            {
                calls.Add("follow");
                lastGroupId = groupId;
                note = "fake-follow";
                return true;
            }

            public bool ExitViewing(int missionId, bool restorePreviousTab, out string note)
            {
                calls.Add("exit");
                lastRestore = restorePreviousTab;
                note = "fake-exit";
                return true;
            }

            public string DescribeCapabilities() => "fake-camera";
        }

        private static SpacePart Part(int id, int stage, DVector3 pos, float hull, double tankCap = 0.0, double fuel = 0.0, bool engine = false)
        {
            var p = new SpacePart
            {
                partId = id, defName = "PF_Test_Part", stageId = stage, blockId = 0,
                stageDisposition = StageDisposition.Jettison, positionShip = pos,
                boundsSizeShip = new DVector3(2, 2, 2), hp = 100f
            };
            p.AddComponent(new HullMassComponent { mass = hull });
            if (tankCap > 0.0)
                p.AddComponent(new PropellantTankComponentData { propellantDefName = "PF_Propellant_Chemical", capacityKg = tankCap, massKg = fuel });
            if (engine)
                p.AddComponent(new EngineComponentData { exhaustVelocity = 3500f, massFlowRate = 10f, propellantDefName = "PF_Propellant_Chemical", thrustAxis = ThrustAxis.Back });
            return p;
        }

        private static (FakeWorld world, CraftRecord craft, SpaceEntityGroup group, LaunchMission mission, FakeReader reader, FakeCamera camera) Setup()
        {
            var world = new FakeWorld();
            CraftDesign design = world.Designs.CreateDraft(CraftKind.LaunchVehicle, "观看测试火箭", 0, 0, false);
            design.parts.Add(new PartPlacement { instanceId = "p0", defName = "PF_Test_Part", stageId = 0 });
            design.parts.Add(new PartPlacement { instanceId = "p1", defName = "PF_Test_Part", stageId = 1 });
            design = world.Designs.SaveDraft(design);
            CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.LaunchVehicle, "观看演示运载器", factionId: 0);
            craft.state = CraftState.Ready;
            craft.designId = design.designId;
            craft.capabilities = CraftCapabilities.Launch | CraftCapabilities.Autonomous;

            double radius = SpaceConstants.PlanetRadiusMeters + 100000.0;
            var group = new SpaceEntityGroup(700)
            {
                IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 1,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)new DVector3(radius, 0.0, 0.0),
                    velocitySystem = (SystemVec3)new DVector3(0.0, 0.0, 520.0),
                    rotation = DQuaternion.identity
                }
            };
            var entity = new SpaceEntity(1700, 0) { GroupId = 700, HasMap = false, IsMovable = true, IsAffectedByGravity = false, CanInteract = false };
            entity.SetParts(new List<SpacePart>
            {
                Part(1, 1, new DVector3(0, 0, -4), 100f, tankCap: 100.0, fuel: 100.0, engine: true),
                Part(2, 0, new DVector3(0, 0, 0), 50f, tankCap: 50.0, fuel: 50.0, engine: true),
                Part(3, 0, new DVector3(0, 0, 2), 20f)
            });
            world.SpaceGame.RegisterGroup(group);
            world.SpaceGame.RegisterEntity(entity);
            Assert.True(world.LaunchController.RegisterLaunch(group, 1, LaunchGuidanceParams.CreateDefault(radius)));
            world.Missions.Launcher = new FakeLauncher { groupId = 700, entityId = 1700 };
            var reader = new FakeReader();
            world.Missions.StateReader = reader;
            var camera = new FakeCamera();
            world.Viewing.CameraAdapter = camera;

            var spec = new LaunchMissionSpec
            {
                missionName = "观看运行时测试", craftId = craft.craftId, designId = design.designId,
                target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Orbit, bodyId = 1, altitudeMeters = 200000.0 }
            };
            LaunchMissionCreateResult created = world.Missions.CreateMission(spec);
            Assert.True(created.success, created.reason);
            return (world, craft, group, created.mission!, reader, camera);
        }

        [Fact]
        public void GroundFollowTransitionsToPfViewAndExitDoesNotAbortMissionOrControl()
        {
            using var defs = new TestDefs();
            (FakeWorld world, CraftRecord _, SpaceEntityGroup _, LaunchMission mission, FakeReader reader, FakeCamera camera) = Setup();
            using (world)
            {
                Assert.False(world.Viewing.IsViewing(mission.missionId));
                Assert.False(world.Viewing.ExitViewing(mission.missionId)); // 尚未观看
                var request = new LaunchMissionStartRequest
                {
                    viewing = new LaunchViewingSettings { transitionAltitudeMeters = 1000.0, transitionSeconds = 2.0, autoOpenPfView = true }
                };
                Assert.True(world.Missions.StartMissionAt(mission.missionId, request, 0.0, out string startReason), startReason);
                Assert.True(world.Viewing.IsViewing(mission.missionId));
                LaunchViewingSessionCore session = world.Viewing.GetSession(mission.missionId)!;
                Assert.Equal(LaunchViewingStage.GroundAscent, session.stage);
                Assert.Equal(new[] { "ground" }, camera.calls);
                Assert.Equal(1, camera.lastGroundMapId);                          // 使用任务发射点（地面跟随入口被真实调用）
                Assert.Equal(mission.missionId, camera.missionIdAtGround);
                Assert.Equal(FlightMissionControlState.Autopilot, mission.runner.controlState);

                // 高度未到阈值：仍在地表跟随；任务照常推进点火
                world.Missions.UpdateAll(0.0);
                Assert.Equal(LaunchViewingStage.GroundAscent, session.stage);
                Assert.Equal(new[] { "ground" }, camera.calls);
                Assert.Equal(LaunchMissionStatus.Running, mission.status);

                // 到达过渡高度 → 过渡到 PFView（打开页签 + 聚焦主体编队）
                reader.altitude = 1500.0;
                world.Missions.UpdateAll(5.0);
                Assert.Equal(LaunchViewingStage.TransitionToPfView, session.stage);
                Assert.Equal(new[] { "ground", "open" }, camera.calls);
                Assert.Equal(700, camera.lastGroupId);
                Assert.True(camera.lastOpenTab);
                Assert.True(session.pfViewOpenedByViewing);

                // 过渡时长走完（只用任务物理时间 5.0→7.0 = 2.0s）→ PFView 跟随主体
                world.Missions.UpdateAll(7.0);
                Assert.Equal(LaunchViewingStage.PfViewFollow, session.stage);
                Assert.Equal(LaunchViewingStage.PfViewFollow, world.Viewing.GetSession(mission.missionId)!.stage);
                Assert.Equal(700, session.followedGroupId);

                // 退出观看：只改观看会话；任务仍在运行、控制权仍为 Autopilot、时间不被改动
                FlightMissionControlState controlBefore = mission.runner.controlState;
                double timeBefore = mission.runner.missionTimeSeconds;
                LaunchMissionStatus statusBefore = mission.status;
                Assert.True(world.Viewing.ExitViewing(mission.missionId, "测试退出"));
                Assert.Equal(LaunchViewingStage.Exited, session.stage);
                Assert.False(world.Viewing.IsViewing(mission.missionId));
                Assert.Equal(new[] { "ground", "open", "exit" }, camera.calls);
                Assert.True(camera.lastRestore);
                Assert.Equal(controlBefore, mission.runner.controlState);
                Assert.Equal(timeBefore, mission.runner.missionTimeSeconds);
                Assert.Equal(statusBefore, mission.status);
                Assert.Equal(LaunchMissionStatus.Running, mission.status);
                Assert.False(mission.runner.IsTerminal);
                Assert.Equal(0, mission.runner.takeOverCount);

                // 退出观看后任务继续：油尽仍会自动分离（真实 SpaceGameComp 分级），无人为中止
                reader.fuelFraction = 0.0;
                world.Missions.UpdateAll(10.0);
                Assert.Equal(1, mission.runner.stageSeparationCount);
                Assert.Single(mission.runner.bodies);
                Assert.Equal(LaunchMissionStatus.Running, mission.status);
                Assert.Equal(new[] { "ground", "open", "exit" }, camera.calls); // 退出后不再驱动相机

                // 入轨后任务完成，观看保持已退出
                reader.hasOrbit = true;
                world.Missions.UpdateAll(12.0);
                Assert.Equal(LaunchMissionStatus.Completed, mission.status);
                Assert.Equal(FlightOutcomeStatus.Succeeded, mission.runner.results.StatusOf(FlightOutcomeKind.ActualOrbit));
                Assert.Equal(LaunchViewingStage.Exited, session.stage);
            }
        }

        [Fact]
        public void ViewingIsOptionalAndRejectedBeforeMissionStarts()
        {
            using var defs = new TestDefs();
            (FakeWorld world, CraftRecord _, SpaceEntityGroup _, LaunchMission mission, FakeReader _, FakeCamera camera) = Setup();
            using (world)
            {
                Assert.False(world.Viewing.StartViewing(mission.missionId, null, out string plannedReason));
                Assert.Contains("尚未启动", plannedReason);

                Assert.True(world.Missions.StartMissionAt(mission.missionId, new LaunchMissionStartRequest(), 0.0, out string startReason), startReason);
                Assert.Empty(world.Viewing.Sessions);                    // 未请求观看 ⇒ 不创建观看会话、不动相机
                Assert.Empty(camera.calls);
                world.Missions.UpdateAll(1.0);
                Assert.Empty(world.Viewing.Sessions);
                Assert.Empty(camera.calls);
            }
        }
    }
}

