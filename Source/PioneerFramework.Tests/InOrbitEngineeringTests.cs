using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>阶段二 S09：在轨工程只提供通用接口；测试操作验证可发现/可拒绝/可执行/可报告结果。</summary>
    public sealed class InOrbitEngineeringTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly InOrbitEngineeringService Engineering;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Engineering = new InOrbitEngineeringService(Game);
                Game.components = new List<GameComponent> { Registry, Engineering };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestEngineeringOperation : IInOrbitEngineeringOperation
        {
            public static bool ConditionMet = true;
            public int executed;
            public bool longRunning;
            public string Id => "test.engineering";
            public string Label => "测试在轨工程操作";
            public string Description => "仅用于验证框架发现/复核/结果回报。";
            public CraftCapabilities RequiredExecutorCapabilities => CraftCapabilities.OrbitalEngineering;
            public bool AppliesTo(InOrbitEngineeringRequest request) => request.targetExists;
            public EngineeringAvailability CheckAvailability(InOrbitEngineeringRequest request)
                => ConditionMet ? EngineeringAvailability.Ok("测试条件满足。")
                    : EngineeringAvailability.No("测试条件已撤销：目标锁定。");
            public InOrbitEngineeringOperationResult Execute(InOrbitEngineeringRequest request)
            {
                executed++;
                if (!ConditionMet)
                    return InOrbitEngineeringOperationResult.Fail("condition-revoked", "执行时条件已撤销。");
                InOrbitEngineeringOperationResult result = InOrbitEngineeringOperationResult.Ok(
                    $"测试工程操作完成：目标 #{request.target.craftId} {request.targetName}",
                    $"执行者能力：{CraftCapabilityRules.Describe(request.executorCapabilities)}");
                result.longRunning = longRunning;
                result.trackingId = longRunning ? "track:" + executed : "";
                return result;
            }
        }

        private static CraftRecord MakeCraft(FakeGame world, string name, CraftCapabilities caps)
        {
            CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.Ship, name, factionId: 0);
            craft.capabilities = caps;
            craft.state = CraftState.Ready;
            return craft;
        }

        private static (FakeGame world, CraftRecord executor, CraftRecord target, TestEngineeringOperation op) Setup()
        {
            InOrbitEngineeringRegistry.Clear();
            var world = new FakeGame();
            CraftRecord executor = MakeCraft(world, "工程船", CraftCapabilities.OrbitalEngineering | CraftCapabilities.DockHost);
            CraftRecord target = MakeCraft(world, "废弃卫星", CraftCapabilities.None);
            var op = new TestEngineeringOperation();
            Assert.True(InOrbitEngineeringRegistry.Register(op, out string error), error);
            return (world, executor, target, op);
        }

        private static void Cleanup(FakeGame world)
        {
            InOrbitEngineeringRegistry.Clear();
            world.Dispose();
            TestEngineeringOperation.ConditionMet = true;
        }

        [Fact]
        public void WithoutOperationSubmodule_NoEngineeringCapabilityAppears()
        {
            InOrbitEngineeringRegistry.Clear();
            using var world = new FakeGame();
            CraftRecord executor = MakeCraft(world, "工程船", CraftCapabilities.OrbitalEngineering);
            CraftRecord target = MakeCraft(world, "目标", CraftCapabilities.None);
            var targetRef = new InOrbitEngineeringTargetRef(target.craftId);
            Assert.Empty(world.Engineering.Discover(executor.craftId, targetRef));
            EngineeringAvailability q = world.Engineering.Query(executor.craftId, targetRef, "test.engineering");
            Assert.False(q.available);
            Assert.Contains("未注册", q.summary);
            InOrbitEngineeringOperationResult r = world.Engineering.Execute(executor.craftId, targetRef, "test.engineering");
            Assert.False(r.success);
            Assert.Equal("operation-not-registered", r.code);
        }

        [Fact]
        public void OperationIsDiscoverableAndQueryable_WithSpecificReasonsWhenRevoked()
        {
            (FakeGame world, CraftRecord executor, CraftRecord target, TestEngineeringOperation op) = Setup();
            try
            {
                var targetRef = new InOrbitEngineeringTargetRef(target.craftId);
                List<InOrbitEngineeringOption> options = world.Engineering.Discover(executor.craftId, targetRef);
                InOrbitEngineeringOption option = Assert.Single(options);
                Assert.Equal(op.Id, option.operationId);
                Assert.True(option.applicable);
                Assert.True(option.availability.available);

                TestEngineeringOperation.ConditionMet = false;
                EngineeringAvailability revoked = world.Engineering.Query(executor.craftId, targetRef, op.Id);
                Assert.False(revoked.available);
                Assert.Contains("测试条件已撤销", revoked.summary);
                InOrbitEngineeringOperationResult rejected = world.Engineering.Execute(executor.craftId, targetRef, op.Id);
                Assert.False(rejected.success);
                Assert.Equal("unavailable", rejected.code);
                Assert.Contains("测试条件已撤销", rejected.message);
                Assert.Equal(0, op.executed);

                TestEngineeringOperation.ConditionMet = true;
                Assert.True(world.Engineering.Query(executor.craftId, targetRef, op.Id).available);
            }
            finally { Cleanup(world); }
        }

        [Fact]
        public void ConditionRevokedBetweenQueryAndExecute_SafelyRechecksAndCanRetryAfterRestore()
        {
            (FakeGame world, CraftRecord executor, CraftRecord target, TestEngineeringOperation op) = Setup();
            try
            {
                var targetRef = new InOrbitEngineeringTargetRef(target.craftId);
                Assert.True(world.Engineering.Query(executor.craftId, targetRef, op.Id).available);
                TestEngineeringOperation.ConditionMet = false;
                InOrbitEngineeringOperationResult failed = world.Engineering.Execute(executor.craftId, targetRef, op.Id);
                Assert.False(failed.success);
                Assert.Equal("unavailable", failed.code);
                Assert.Equal(0, op.executed);
                TestEngineeringOperation.ConditionMet = true;
                InOrbitEngineeringOperationResult ok = world.Engineering.Execute(executor.craftId, targetRef, op.Id);
                Assert.True(ok.success, ok.message);
                Assert.Equal(1, op.executed);
                Assert.Contains("目标 #" + target.craftId, ok.message);
                Assert.NotEmpty(ok.evidence);
                Assert.Equal(2, world.Engineering.History.Count);
                Assert.False(world.Engineering.History[0].success);
                Assert.True(world.Engineering.History[1].success);
            }
            finally { Cleanup(world); }
        }

        [Fact]
        public void TargetDisappearsBeforeExecute_ReturnsFailureWithoutCallingOperation()
        {
            (FakeGame world, CraftRecord executor, CraftRecord target, TestEngineeringOperation op) = Setup();
            try
            {
                var targetRef = new InOrbitEngineeringTargetRef(target.craftId);
                Assert.True(world.Engineering.Query(executor.craftId, targetRef, op.Id).available);
                Assert.True(world.Registry.RemoveCraft(target.craftId));
                InOrbitEngineeringOperationResult result = world.Engineering.Execute(executor.craftId, targetRef, op.Id);
                Assert.False(result.success);
                Assert.Equal("unavailable", result.code);
                Assert.Contains("目标航天器", result.message);
                Assert.Equal(0, op.executed);
                Assert.False(world.Engineering.Query(executor.craftId, targetRef, op.Id).available);
            }
            finally { Cleanup(world); }
        }

        [Fact]
        public void ExecutorNeedsRequiredCapability_AndPartTargetMustExist()
        {
            (FakeGame world, CraftRecord executor, CraftRecord target, TestEngineeringOperation op) = Setup();
            try
            {
                CraftRecord noCap = MakeCraft(world, "无工程能力船", CraftCapabilities.Mobility);
                var targetRef = new InOrbitEngineeringTargetRef(target.craftId);
                EngineeringAvailability lacks = world.Engineering.Query(noCap.craftId, targetRef, op.Id);
                Assert.False(lacks.available);
                Assert.Contains("在轨工程", lacks.summary);
                InOrbitEngineeringOperationResult noCapResult = world.Engineering.Execute(noCap.craftId, targetRef, op.Id);
                Assert.False(noCapResult.success);
                Assert.Equal(0, op.executed);

                target.InstallPart(new PartPlacement { instanceId = "sensor-1", defName = "PF_ShipPart_Debug" });
                var partRef = new InOrbitEngineeringTargetRef(target.craftId, "sensor-1", "device-7");
                Assert.True(world.Engineering.Query(executor.craftId, partRef, op.Id).available);
                var missingPartRef = new InOrbitEngineeringTargetRef(target.craftId, "missing-part");
                EngineeringAvailability missing = world.Engineering.Query(executor.craftId, missingPartRef, op.Id);
                Assert.False(missing.available);
                Assert.Contains("目标 Part", missing.summary);
                InOrbitEngineeringOperationResult result = world.Engineering.Execute(executor.craftId, partRef, op.Id);
                Assert.True(result.success, result.message);
                Assert.Equal(1, op.executed);
            }
            finally { Cleanup(world); }
        }

        [Fact]
        public void LongRunningOperationReturnsTrackingHandleAndHistory()
        {
            (FakeGame world, CraftRecord executor, CraftRecord target, TestEngineeringOperation op) = Setup();
            try
            {
                op.longRunning = true;
                var targetRef = new InOrbitEngineeringTargetRef(target.craftId);
                InOrbitEngineeringOperationResult result = world.Engineering.Execute(executor.craftId, targetRef, op.Id);
                Assert.True(result.success, result.message);
                Assert.True(result.longRunning);
                Assert.Equal("track:1", result.trackingId);
                InOrbitEngineeringRecord record = Assert.Single(world.Engineering.History);
                Assert.True(record.longRunning);
                Assert.Equal(result.trackingId, record.trackingId);
                Assert.Equal(op.Id, record.operationId);
            }
            finally { Cleanup(world); }
        }

        [Fact]
        public void NormalDockingDoesNotRegisterEngineeringOperations()
        {
            InOrbitEngineeringRegistry.Clear();
            using var world = new FakeGame();
            CraftRecord host = world.Registry.CreateCraft(null, CraftKind.Station, "主站", factionId: 0, isBaseCraft: true);
            host.hullBounds = new Vector3(6, 4, 6);
            host.dockingInterfaces.Add(new CraftPartInterfaceDef
            {
                id = "port", kind = CraftMountKind.Docking, x = 3, y = 0, z = 0,
                normalX = 1, normalY = 0, normalZ = 0, upX = 0, upY = 0, upZ = 1,
                width = 2, height = 2, channelMinLength = 1, channelMaxLength = 2,
                supportsTraversable = false, supportsMechanical = true
            });
            CraftRecord visitor = world.Registry.CreateCraft(null, CraftKind.Ship, "来船", factionId: 0);
            visitor.hullBounds = new Vector3(4, 4, 4);
            visitor.dockingInterfaces.Add(new CraftPartInterfaceDef
            {
                id = "port", kind = CraftMountKind.Docking, x = -2, y = 0, z = 0,
                normalX = -1, normalY = 0, normalZ = 0, upX = 0, upY = 0, upZ = 1,
                width = 2, height = 2, channelMinLength = 1, channelMaxLength = 2,
                supportsTraversable = false, supportsMechanical = true
            });
            CraftDockResult dock = CraftDockingService.Dock(host.craftId, visitor.craftId,
                new DockRequest { mode = DockMode.Mechanical, gapStep = 0.25f, maxGapSteps = 8f, maxApproachDistance = 8f });
            Assert.True(dock.success, dock.message);
            Assert.Empty(InOrbitEngineeringRegistry.Operations);
        }
    }
}
