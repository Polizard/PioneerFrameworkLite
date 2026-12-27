using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>阶段二 S05 运行时测试：成品校验/默认编排、真实 SpaceGameComp 分级与入轨、手动接管/交还、分项独立、载荷部署接入。</summary>
    public sealed class FlightProgramRuntimeTests
    {
        private sealed class TestDefs : IDisposable
        {
            private readonly ShipPartDef[] previousParts = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            private readonly PropellantDef[] previousProps = DefDatabase<PropellantDef>.AllDefsListForReading.ToArray();

            public TestDefs()
            {
                DefDatabase<ShipPartDef>.Add(new ShipPartDef
                {
                    defName = "PF_Test_Part", label = "测试零件", category = "hull", massKg = 10f,
                    boundsX = 2f, boundsY = 2f, boundsZ = 2f
                });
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
            public int calls;
            public bool fail;
            public int groupId = -1;
            public int entityId = -1;
            public LaunchMissionLaunchOutcome TryLaunch(LaunchMission mission, LaunchMissionStartRequest request)
            {
                calls++;
                if (fail) return new LaunchMissionLaunchOutcome { message = "模拟发射被拒绝" };
                return new LaunchMissionLaunchOutcome
                {
                    success = true, groupId = groupId, entityId = entityId,
                    message = $"模拟发射成功：group={groupId}", evidence = "fake-launcher"
                };
            }
        }

        private static CraftDesign MakeDesign(FakeWorld world, params int[] stageIds)
        {
            CraftDesign design = world.Designs.CreateDraft(CraftKind.LaunchVehicle, "两级演示火箭", 0, 0, false);
            for (int i = 0; i < stageIds.Length; i++)
                design.parts.Add(new PartPlacement { instanceId = "part-" + i, defName = "PF_Test_Part", stageId = stageIds[i], blockId = 0 });
            return world.Designs.SaveDraft(design);
        }

        private static CraftRecord MakeCraft(FakeWorld world, string designId, CraftState state = CraftState.Ready)
        {
            CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.LaunchVehicle, "演示运载器", factionId: 0);
            craft.state = state;
            craft.designId = designId;
            craft.capabilities = CraftCapabilities.Launch | CraftCapabilities.Autonomous;
            return craft;
        }

        private static LaunchMissionSpec MakeSpec(int craftId, string designId) => new()
        {
            missionName = "S05 测试任务", craftId = craftId, designId = designId,
            target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Orbit, bodyId = 1, altitudeMeters = 200000.0 }
        };

        private static SpacePart Part(int id, int stage, int block, DVector3 pos, float hull, double tankCap = 0.0, double fuel = 0.0, bool engine = false)
        {
            var p = new SpacePart
            {
                partId = id, defName = "PF_Test_Part", stageId = stage, blockId = block,
                stageDisposition = StageDisposition.Jettison, positionShip = pos,
                boundsSizeShip = new DVector3(2, 2, 2), hp = 100f
            };
            p.AddComponent(new HullMassComponent { mass = hull });
            if (tankCap > 0.0)
                p.AddComponent(new PropellantTankComponentData
                {
                    propellantDefName = "PF_Propellant_Chemical", capacityKg = tankCap, massKg = fuel
                });
            if (engine)
                p.AddComponent(new EngineComponentData
                {
                    exhaustVelocity = 3500f, massFlowRate = 10f, propellantDefName = "PF_Propellant_Chemical",
                    thrustAxis = ThrustAxis.Back
                });
            return p;
        }

        private static SpaceEntityGroup RegisterRocket(FakeWorld world, int groupId, int entityId, params SpacePart[] parts)
        {
            double radius = SpaceConstants.PlanetRadiusMeters + 100000.0;
            var group = new SpaceEntityGroup(groupId)
            {
                IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 1,
                CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)new DVector3(radius, 0.0, 0.0),
                    velocitySystem = (SystemVec3)new DVector3(0.0, 0.0, 520.0),
                    rotation = DQuaternion.identity
                }
            };
            var entity = new SpaceEntity(entityId, 0)
            {
                GroupId = groupId, HasMap = false, IsMovable = true, IsAffectedByGravity = false, CanInteract = false
            };
            entity.SetParts(new List<SpacePart>(parts));
            world.SpaceGame.RegisterGroup(group);
            world.SpaceGame.RegisterEntity(entity);
            return group;
        }

        private static void RegisterLaunchGuidance(FakeWorld world, SpaceEntityGroup group)
        {
            LaunchGuidanceParams prms = LaunchGuidanceParams.CreateDefault(SpaceConstants.PlanetRadiusMeters + 200000.0);
            Assert.True(world.LaunchController.RegisterLaunch(group, 1, prms));
        }

        [Fact]
        public void CreateMissionRequiresFinishedCraftAndComposesDefaultProgram()
        {
            using var defs = new TestDefs();
            using var world = new FakeWorld();
            CraftDesign design = MakeDesign(world, 0, 1);
            CraftRecord unfinished = MakeCraft(world, design.designId, CraftState.UnderConstruction);
            LaunchMissionSpec unfinishedSpec = MakeSpec(unfinished.craftId, design.designId);
            LaunchMissionCreateResult unfinishedResult = world.Missions.CreateMission(unfinishedSpec);
            Assert.False(unfinishedResult.success);
            Assert.Contains("尚未完工", unfinishedResult.reason);
            Assert.NotEmpty(unfinishedResult.feasibility.suggestions);
            Assert.Empty(world.Missions.Missions);

            LaunchMissionSpec missingSpec = MakeSpec(9999, design.designId);
            LaunchMissionCreateResult missingResult = world.Missions.CreateMission(missingSpec);
            Assert.False(missingResult.success);
            Assert.Contains("不存在", missingResult.reason);

            CraftRecord finished = MakeCraft(world, design.designId, CraftState.Ready);
            LaunchMissionSpec spec = MakeSpec(finished.craftId, design.designId);
            FlightProgramFeasibility feasibility = world.Missions.PlanMission(spec);
            Assert.True(feasibility.feasible, feasibility.summary);

            LaunchMissionCreateResult created = world.Missions.CreateMission(spec);
            Assert.True(created.success, created.reason);
            LaunchMission mission = created.mission!;
            Assert.Equal(LaunchMissionStatus.Planned, mission.status);
            Assert.False(mission.runner.started);
            Assert.NotNull(mission.spec.program);
            Assert.Equal(2, mission.spec.program!.actions.Count); // 点火 + 1 级分离（无载荷）
            Assert.Equal(FlightProgramActionIds.Ignition, mission.spec.program.actions[0].actionId);
            Assert.Equal(FlightProgramActionIds.StageSeparation, mission.spec.program.actions[1].actionId);
            Assert.Equal(2, mission.spec.stagePlan.stages.Count);
            Assert.Equal(1, mission.spec.stagePlan.maxStageId);
            Assert.NotEmpty(mission.spec.stagePlan.stages[0].partIds);

            // 同一设计可复用：第二个任务独立绑定另一艘成品；改一个任务的程序不影响另一个。
            CraftRecord second = MakeCraft(world, design.designId, CraftState.Ready);
            LaunchMissionCreateResult created2 = world.Missions.CreateMission(MakeSpec(second.craftId, design.designId));
            Assert.True(created2.success, created2.reason);
            Assert.NotEqual(mission.missionId, created2.mission!.missionId);
            mission.spec.program.actions.RemoveAt(1);
            Assert.Equal(2, created2.mission!.spec.program!.actions.Count);

            // 启动失败（发射器拒绝）不产生伪造的 Launch 成功，任务保持 Planned 可重试
            var launcher = new FakeLauncher { fail = true };
            world.Missions.Launcher = launcher;
            Assert.False(world.Missions.StartMissionAt(mission.missionId, new LaunchMissionStartRequest(), 0.0, out string failReason));
            Assert.Contains("启动失败", failReason);
            Assert.Equal(LaunchMissionStatus.Planned, mission.status);
            Assert.Equal(FlightOutcomeStatus.Pending, mission.runner.results.StatusOf(FlightOutcomeKind.Launch));

            // 更换执行对象：未完工船拒绝，成品船接受
            CraftRecord replacement = MakeCraft(world, design.designId, CraftState.Designing);
            Assert.False(world.Missions.BindCraft(mission.missionId, replacement.craftId, out string badBind));
            Assert.NotEmpty(badBind);
            Assert.Contains("设计", badBind);
            Assert.True(world.Missions.BindCraft(mission.missionId, second.craftId, out string okBind), okBind);
            Assert.Equal(second.craftId, mission.spec.craftId);
        }

        [Fact]
        public void S05DefaultProgramFlowUsesRealStagingTakeOverReturnAndIndependentOutcomes()
        {
            using var defs = new TestDefs();
            using var world = new FakeWorld();
            CraftDesign design = MakeDesign(world, 0, 1);
            CraftRecord craft = MakeCraft(world, design.designId, CraftState.Ready);
            // 真实两级火箭：级 1（助推级：罐 100kg + 引擎）+ 级 0（上面级）
            SpaceEntityGroup group = RegisterRocket(world, 500, 1500,
                Part(1, 1, 0, new DVector3(0, 0, -4), 100f, tankCap: 100.0, fuel: 100.0, engine: true),
                Part(2, 0, 0, new DVector3(0, 0, 0), 50f, tankCap: 50.0, fuel: 50.0, engine: true),
                Part(3, 0, 0, new DVector3(0, 0, 2), 20f));
            RegisterLaunchGuidance(world, group);
            var launcher = new FakeLauncher { groupId = group.GroupId, entityId = 1500 };
            world.Missions.Launcher = launcher;

            LaunchMissionCreateResult created = world.Missions.CreateMission(MakeSpec(craft.craftId, design.designId));
            Assert.True(created.success, created.reason);
            LaunchMission mission = created.mission!;
            string ignitionId = mission.spec.program!.actions[0].id;
            string separationId = mission.spec.program.actions[1].id;

            Assert.True(world.Missions.StartMissionAt(mission.missionId, new LaunchMissionStartRequest(), 0.0, out string startReason), startReason);
            Assert.Equal(LaunchMissionStatus.Running, mission.status);
            Assert.Equal(group.GroupId, mission.mainGroupId);
            Assert.Equal(FlightOutcomeStatus.Succeeded, mission.runner.results.StatusOf(FlightOutcomeKind.Launch));

            world.Missions.UpdateAll(0.0);
            Assert.Equal(FlightActionState.Succeeded, mission.runner.StateOf(ignitionId));
            Assert.Equal(FlightActionState.Pending, mission.runner.StateOf(separationId));
            Assert.Equal(FlightControlStateOf(mission), FlightMissionControlState.Autopilot);

            // 手动接管：任意时刻可接管；自动分离暂停
            Assert.True(world.Missions.TakeOver(mission.missionId, out string takeReason));
            Assert.Contains("手动接管", takeReason);
            Assert.Equal(FlightMissionControlState.Manual, mission.runner.controlState);
            SpaceEntity boosterEntity = world.SpaceGame.GetEntityById(1500)!;
            PropellantTankComponentData boosterTank = boosterEntity.PartsList[0].GetComponent<PropellantTankComponentData>()!;
            boosterTank.massKg = 0.0;                                  // 级 1 油尽
            world.Missions.UpdateAll(10.0);
            Assert.Equal(FlightActionState.Pending, mission.runner.StateOf(separationId)); // 接管中不自动抛级
            Assert.Equal(3, boosterEntity.Parts.Count);
            Assert.Equal(10.0, mission.runner.missionTimeSeconds);

            // 交还：按真实当前状态继续，不重置时间/动作进度
            Assert.True(world.Missions.ReturnControl(mission.missionId, out string returnReason));
            Assert.Contains("交还", returnReason);
            Assert.Equal(FlightMissionControlState.Returned, mission.runner.controlState);
            world.Missions.UpdateAll(15.0);
            Assert.Equal(FlightActionState.Succeeded, mission.runner.StateOf(separationId));
            Assert.Equal(1, mission.runner.stageSeparationCount);
            Assert.Equal(15.0, mission.runner.missionTimeSeconds);
            Assert.Equal(1, world.Missions.Missions.Count);
            FlightSeparatedBodyState body = Assert.Single(mission.runner.bodies);
            Assert.Equal(NoOpSeparatedBodyProgram.Id, body.programId); // 无子模组回收程序 → 默认无操作
            Assert.True(body.programFinished);
            Assert.True(world.SpaceGame.GetGroupById(group.GroupId) != null);
            Assert.Equal(2, world.SpaceGame.GetEntityById(1500)!.Parts.Count); // 只剩级 0 两件

            // 实际入轨（真实 SpaceEntityGroup.IsCircularOrbit）→ ActualOrbit 成功、任务完成
            group.IsCircularOrbit = true;
            world.Missions.UpdateAll(20.0);
            Assert.Equal(FlightOutcomeStatus.Succeeded, mission.runner.results.StatusOf(FlightOutcomeKind.ActualOrbit));
            Assert.Equal(FlightOutcomeStatus.Succeeded, mission.runner.results.StatusOf(FlightOutcomeKind.Launch));
            Assert.Equal(LaunchMissionStatus.Completed, mission.status);
            Assert.Equal(FlightMissionControlState.Completed, mission.runner.controlState);

            // 只上报回收失败：入轨/发射成功不被抹去，任务保持 Completed
            Assert.True(world.Missions.RecordOutcome(mission.missionId, FlightOutcomeKind.Recovery, FlightOutcomeStatus.Failed,
                "一级回收失败（测试上报）", "回收设备失效", "test"));
            Assert.Equal(FlightOutcomeStatus.Failed, mission.runner.results.StatusOf(FlightOutcomeKind.Recovery));
            Assert.Equal(FlightOutcomeStatus.Succeeded, mission.runner.results.StatusOf(FlightOutcomeKind.ActualOrbit));
            Assert.Equal(FlightOutcomeStatus.Succeeded, mission.runner.results.StatusOf(FlightOutcomeKind.Launch));
            Assert.Equal(LaunchMissionStatus.Completed, mission.status);
            Assert.Contains("实际入轨=成功", LaunchMissionService.Describe(mission));
            Assert.Contains("回收=失败", LaunchMissionService.Describe(mission));
        }

        private static FlightMissionControlState FlightControlStateOf(LaunchMission mission) => mission.runner.controlState;

        [Fact]
        public void PayloadDeployActionUsesRealTryDeployPayload()
        {
            using var defs = new TestDefs();
            using var world = new FakeWorld();
            CraftDesign design = MakeDesign(world, 0);
            CraftRecord craft = MakeCraft(world, design.designId, CraftState.Ready);

            // 注册载荷设计（零件来自测试目录件），并把载荷舱部件绑上设计 id
            var payloadSpec = new RocketDesignSpec
            {
                rocketDefName = "PF_Test_Payload", frameSize = 1,
                parts = new List<DesignPartSpec>
                {
                    new() { defName = "PF_Test_Part", category = "hull", quantity = 1, installPosition = "" }
                }
            };
            int payloadDesignId = world.SpaceGame.RegisterPayloadDesign(payloadSpec);
            Assert.True(payloadDesignId > 0);
            SpacePart bay = Part(10, 0, 0, new DVector3(0, 0, 0), 40f);
            bay.AddComponent(new PayloadBayComponentData { payloadDesignId = payloadDesignId });
            SpacePart core = Part(11, 0, 0, new DVector3(0, 0, 2), 40f);
            SpaceEntityGroup group = RegisterRocket(world, 600, 1600, bay, core);
            world.Missions.Launcher = new FakeLauncher { groupId = 600, entityId = 1600 };

            var spec = new LaunchMissionSpec
            {
                missionName = "载荷部署测试", craftId = craft.craftId, designId = design.designId,
                target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Point, bodyId = 1 },
                payloads = new List<FlightPayloadSpec> { new() { payloadId = "payload-1", payloadBayPartId = 10 } },
                program = new FlightProgram
                {
                    programId = "payload-program", name = "载荷部署测试",
                    actions = new List<FlightProgramAction>
                    {
                        new() { id = "deploy-1", actionId = FlightProgramActionIds.PayloadDeploy, label = "部署载荷", target = "10" }
                    }
                }
            };
            LaunchMissionCreateResult created = world.Missions.CreateMission(spec);
            Assert.True(created.success, created.reason);
            LaunchMission mission = created.mission!;
            Assert.True(world.Missions.StartMissionAt(mission.missionId, new LaunchMissionStartRequest(), 0.0, out string startReason), startReason);
            int groupsBefore = world.SpaceGame.GetAllGroups().Count();
            world.Missions.UpdateAll(0.0);
            Assert.Equal(FlightActionState.Succeeded, mission.runner.StateOf("deploy-1"));
            Assert.Equal(FlightOutcomeStatus.Succeeded, mission.runner.results.StatusOf(FlightOutcomeKind.PayloadDeployment));
            Assert.Equal(groupsBefore + 1, world.SpaceGame.GetAllGroups().Count());
            Assert.Equal(1, world.SpaceGame.GetEntityById(1600)!.Parts.Count); // 载荷舱自己移除，只剩 core
            Assert.Null(world.SpaceGame.GetEntityById(1600)!.GetPartById(10));
            Assert.Equal(LaunchMissionStatus.Completed, mission.status);
        }

        [Fact]
        public void AttachMissionStartsFromExternalLaunchAndBackendAutoStageIsWired()
        {
            using var defs = new TestDefs();
            using var world = new FakeWorld();
            CraftDesign design = MakeDesign(world, 0);
            CraftRecord craft = MakeCraft(world, design.designId, CraftState.Ready);
            SpaceEntityGroup group = RegisterRocket(world, 710, 1710,
                Part(1, 0, 0, new DVector3(0, 0, 0), 100f, tankCap: 100.0, fuel: 100.0, engine: true));
            RegisterLaunchGuidance(world, group);

            LaunchMissionCreateResult created = world.Missions.CreateMission(MakeSpec(craft.craftId, design.designId));
            Assert.True(created.success, created.reason);
            LaunchMission mission = created.mission!;
            // 外部发射流程（如地面发射钩子）已创建编队：只挂接，不重复发射
            Assert.True(world.Missions.AttachMission(mission.missionId, group.GroupId, 1710, 0.0, out string attachReason), attachReason);
            Assert.Equal(LaunchMissionStatus.Running, mission.status);
            Assert.Equal(group.GroupId, mission.mainGroupId);
            Assert.Equal(FlightOutcomeStatus.Succeeded, mission.runner.results.StatusOf(FlightOutcomeKind.Launch));
            Assert.Contains("已挂接外部发射流程", mission.launcherNote);
            world.Missions.UpdateAll(0.0);
            Assert.Equal(FlightActionState.Succeeded, mission.runner.StateOf(mission.spec.program!.actions[0].id)); // 点火确认爬升制导在册

            // 后端自动抛级开关（SetAutoStage → autoStagePlans）在请求启用时被真实调用
            SpaceEntityGroup group2 = RegisterRocket(world, 711, 1711,
                Part(1, 0, 0, new DVector3(0, 0, 0), 100f, tankCap: 100.0, fuel: 100.0, engine: true));
            RegisterLaunchGuidance(world, group2);
            world.Missions.Launcher = new FakeLauncher { groupId = 711, entityId = 1711 };
            CraftRecord craft2 = MakeCraft(world, design.designId, CraftState.Ready);
            LaunchMissionCreateResult created2 = world.Missions.CreateMission(MakeSpec(craft2.craftId, design.designId));
            Assert.True(created2.success, created2.reason);
            Assert.True(world.Missions.StartMissionAt(created2.mission!.missionId,
                new LaunchMissionStartRequest { useBackendAutoStage = true, autoStageFuelFraction = 0.05, autoStageMinSeconds = 7.0 }, 0.0, out string startReason), startReason);
            Assert.True(group2.autoStageEnabled);
            Assert.Equal(0.05, group2.autoStageFuelFraction, 12);
            Assert.Equal(7.0, group2.autoStageMinSeconds, 12);
            Assert.Contains(world.SpaceGame.autoStagePlans, plan => plan.GroupId == 711);
        }

        [Fact]
        public void MissionAndProgramScribeRoundTripPersistsStagePlanProgramAndResults()
        {
            using var defs = new TestDefs();
            using var world = new FakeWorld();
            CraftDesign design = MakeDesign(world, 0, 1);
            CraftRecord craft = MakeCraft(world, design.designId, CraftState.Ready);
            LaunchMissionCreateResult created = world.Missions.CreateMission(MakeSpec(craft.craftId, design.designId));
            Assert.True(created.success, created.reason);
            LaunchMission src = created.mission!;
            src.spec.missionName = "存档往返";
            src.spec.payloads.Add(new FlightPayloadSpec { payloadId = "p1", description = "存档载荷", payloadBayPartId = 4 });
            src.status = LaunchMissionStatus.Running;
            src.mainGroupId = 42;
            src.runner.Start(42, 100.0);
            src.runner.results.Record(FlightOutcomeKind.Launch, FlightOutcomeStatus.Succeeded, "发射成功", 0.0, 100.0, 42, "roundtrip", "test");
            src.runner.results.Record(FlightOutcomeKind.ActualOrbit, FlightOutcomeStatus.Succeeded, "入轨成功", 1.0, 101.0, 42, "r=6571km", "main");
            src.runner.results.Record(FlightOutcomeKind.Recovery, FlightOutcomeStatus.Failed, "回收失败", 2.0, 102.0, 43, "回收设备失效", "body:43");
            src.runner.TakeOver(out _);
            src.runner.ReturnControl(out _);
            src.runner.TakeOver(out _); // 存盘时处于手动接管
            src.runner.bodies.Add(new FlightSeparatedBodyState
            {
                bodyId = 43, sourceGroupId = 42, stageId = 1, label = "一级",
                capabilities = CraftCapabilities.Autonomous, separatedAtSeconds = 1.5,
                programId = NoOpSeparatedBodyProgram.Id, programName = "默认无操作", noOpProgram = true, programFinished = true,
                statusMessage = "默认无操作"
            });

            string path = Path.Combine(Path.GetTempPath(), $"pfl_flightmission_{Guid.NewGuid():N}.xml");
            try
            {
                Scribe.saver.InitSaving(path, "launchMission");
                src.ExposeData();
                Scribe.saver.FinalizeSaving();

                var dst = new LaunchMission();
                Scribe.loader.InitLoading(path);
                dst.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.Equal(src.missionId, dst.missionId);
                Assert.Equal("存档往返", dst.spec.missionName);
                Assert.Equal(src.spec.craftId, dst.spec.craftId);
                Assert.Equal(2, dst.spec.stagePlan.stages.Count);
                Assert.Equal(1, dst.spec.stagePlan.maxStageId);
                Assert.NotNull(dst.spec.program);
                Assert.Equal(src.spec.program!.actions.Count, dst.spec.program!.actions.Count);
                Assert.Equal(FlightProgramActionIds.StageSeparation, dst.spec.program.actions[1].actionId);
                Assert.Equal(1, dst.spec.program.actions[1].stageId);
                Assert.Contains(dst.spec.program.actions[1].triggers, t => t.conditionId == FlightTriggerConditionIds.Fuel && t.compare == FlightComparison.LessOrEqual);
                Assert.Equal("存档载荷", dst.spec.payloads[^1].description);
                Assert.Equal(42, dst.mainGroupId);
                Assert.Equal(FlightMissionControlState.Manual, dst.runner.controlState);
                Assert.Equal(2, dst.runner.takeOverCount);
                Assert.Equal(1, dst.runner.returnCount);
                Assert.Equal(100.0, dst.runner.startedPhysicsTick, 6);
                Assert.Equal(FlightOutcomeStatus.Succeeded, dst.runner.results.StatusOf(FlightOutcomeKind.Launch));
                Assert.Equal(FlightOutcomeStatus.Succeeded, dst.runner.results.StatusOf(FlightOutcomeKind.ActualOrbit));
                Assert.Equal(FlightOutcomeStatus.Failed, dst.runner.results.StatusOf(FlightOutcomeKind.Recovery));
                FlightSeparatedBodyState body = Assert.Single(dst.runner.bodies);
                Assert.Equal(43, body.bodyId);
                Assert.True(body.programFinished);
                Assert.Equal(CraftCapabilities.Autonomous, body.capabilities);
            }
            finally
            {
                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}

