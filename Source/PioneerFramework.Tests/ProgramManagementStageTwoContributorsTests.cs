using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>阶段二内置管理贡献者：任务与回收级接入统一管理快照/追溯（真实服务读取，不复制规则）。</summary>
    public sealed class ProgramManagementStageTwoContributorsTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly MissionManager Missions;
            public readonly LaunchMissionService Flight;
            public readonly RecoveredStageService Recovery;
            public readonly ProgramManagementService Management;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Missions = new MissionManager(Game);
                Flight = new LaunchMissionService(Game);
                Recovery = new RecoveredStageService(Game);
                Management = new ProgramManagementService(Game);
                Game.components = new List<GameComponent> { Registry, Missions, Flight, Recovery, Management };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestAction : IMissionAction
        {
            public string Id => "contributor.test-noop";
            public string Label => "空动作";
            public string Description => "管理接入测试";
            public CraftCapabilities RequiredCapabilities => CraftCapabilities.None;
            public MissionCheckResult Check(MissionActionContext context) => MissionCheckResult.Ok();
            public MissionActionResult Execute(MissionActionContext context) => MissionActionResult.Success("ok");
        }

        [Fact]
        public void BuiltInContributorsExposeMissionRecoveryItems_AndTraceFindsMissionByCraft()
        {
            using var world = new FakeGame();
            try
            {
                ProgramManagementStageTwoContributors.RegisterBuiltIns();
                var action = new TestAction();
                Assert.True(MissionActionRegistry.Register(action, out string regError), regError);
                try
                {
                    var template = new MissionTemplate { id = "pm-test", name = "管理接入测试任务", description = "测试" };
                    template.actionIds.Add(action.Id);
                    MissionTemplate? saved = world.Missions.SaveTemplate(template, out string saveError);
                    Assert.NotNull(saved);
                    CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.Ship, "管理测试船", factionId: 0);
                    craft.state = CraftState.Ready;
                    MissionCreateResult created = world.Missions.CreateMission(saved!.id, craft.craftId);
                    Assert.True(created.success, created.reason);
                    MissionRecord mission = created.mission!;

                    var design = new CraftDesign
                    {
                        designId = "pm-recovered-design", name = "回收一级测试", kind = CraftKind.LaunchVehicle,
                        hull = new CraftHullSpec { instanceId = "hull", bounds = new Vector3(4f, 4f, 8f) }
                    };
                    design.parts.Add(new PartPlacement { instanceId = "engine-1", defName = "PF_ShipPart_Thruster_Debug", stageId = 0 });
                    RecoveredStageRecord stage = world.Recovery.RegisterFromDesign(design, "管理测试回收一级", remainingFuelKg: 120f);
                    Assert.NotNull(stage);

                    ProgramManagementSnapshot snapshot = world.Management.BuildSnapshot();
                    ProgramManagementSection? missionSection = snapshot.sections.FirstOrDefault(s => s.id == ProgramManagementSections.Missions);
                    ProgramManagementSection? recoverySection = snapshot.sections.FirstOrDefault(s => s.id == ProgramManagementSections.Recovery);
                    Assert.NotNull(missionSection);
                    Assert.NotNull(recoverySection);
                    Assert.Contains(missionSection!.items, i => i.id == "mission:" + mission.missionId && i.craftId == craft.craftId);
                    Assert.Contains(recoverySection!.items, i => i.id == "recovered:" + stage.stageId && i.kind == "recovered-stage");

                    // 追溯：从航天器找到关联任务与受阻原因（此处任务未受阻，验证关联与命令可用性）。
                    ProgramManagementTrace trace = world.Management.Trace(craft.craftId);
                    Assert.Contains(trace.relatedItems, i => i.id == "mission:" + mission.missionId);
                    ProgramManagementItem missionItem = missionSection.items.First(i => i.id == "mission:" + mission.missionId);
                    Assert.Contains(missionItem.commands, c => c.id == "mission.pause" && c.available);
                    ProgramManagementCommand? pause = world.Management.ListCommands().FirstOrDefault(c => c.id == "mission.pause" && c.targetId == mission.missionId);
                    Assert.NotNull(pause);
                    Assert.True(pause!.available, pause.reason);
                    ProgramManagementCommandResult pauseResult = world.Management.ExecuteCommand(pause.id, pause.targetId, pause.craftId);
                    Assert.True(pauseResult.success, pauseResult.message);
                    Assert.Equal(MissionStatus.Paused, mission.status);
                }
                finally
                {
                    MissionActionRegistry.Unregister(action.Id);
                }
            }
            finally
            {
                ProgramManagementStageTwoContributors.UnregisterBuiltIns();
            }
        }
    }
}
