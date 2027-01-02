using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 阶段二 S07 运行时（FakeGame，不启动游戏/不建真实 Map）：载人船 + 无人卫星同时失联、子模组限制遥控 ⇒
    /// 本地可进入/指挥/操船、远程按策略；恢复联系与不同自主策略；失联不删船；联系状态存读档；能力检查来自 CraftCapabilityService。
    /// 实际地图权限/PFView/真实存读档联动为游戏内 UNCHECKED。
    /// </summary>
    public sealed class CraftControlTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftControlService Control;
            public readonly CraftPresenceService Presence;
            public readonly CraftDesignStore Designs;
            public readonly ProgramManagementService Management;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Control = new CraftControlService(Game);
                Presence = new CraftPresenceService(Game);
                Designs = new CraftDesignStore(Game);
                Management = new ProgramManagementService(Game);
                Game.components = new List<GameComponent> { Registry, Control, Presence, Designs, Management };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestControlPolicy : ICraftControlPolicy
        {
            public string Id { get; set; } = "test.control";
            public string Label => Id;
            public Func<CraftControlRequest, CraftControlPolicyDecision>? evaluate;
            public Func<CraftControlRequest, CraftCapabilities>? required;
            public Func<CraftControlRequest, bool>? providesLocalSteering;
            public bool throwError;
            public CraftControlPolicyDecision Evaluate(CraftControlRequest request)
            {
                if (throwError) throw new InvalidOperationException("control policy boom");
                return evaluate?.Invoke(request) ?? CraftControlPolicyDecision.Allow();
            }
            public CraftCapabilities RequiredCapabilities(CraftControlRequest request) => required?.Invoke(request) ?? CraftCapabilities.None;
            public bool ProvidesLocalSteering(CraftControlRequest request) => providesLocalSteering?.Invoke(request) ?? false;
        }

        private sealed class TestCommunicationPolicy : ICraftCommunicationPolicy
        {
            public string Id { get; set; } = "test.comm";
            public string Label => Id;
            public Func<CraftControlRequest, CraftControlPolicyDecision>? evaluate;
            public Func<CraftControlRequest, CraftCapabilities>? required;
            public bool throwError;
            public string mechanism = "测试激光链路";
            public CraftControlPolicyDecision Evaluate(CraftControlRequest request)
            {
                if (throwError) throw new InvalidOperationException("comm policy boom");
                return evaluate?.Invoke(request) ?? CraftControlPolicyDecision.Allow();
            }
            public CraftCapabilities RequiredCapabilities(CraftControlRequest request) => required?.Invoke(request) ?? CraftCapabilities.None;
            public string DescribeMechanism(CraftControlRequest request) => mechanism;
        }

        private static CraftRecord MakeCraft(FakeGame world, string name, CraftCapabilities caps, int mapId = -1,
            CraftKind kind = CraftKind.Ship, CraftState state = CraftState.Ready)
        {
            CraftRecord craft = world.Registry.CreateCraft(null, kind, name, factionId: 0);
            craft.capabilities = caps;
            craft.state = state;
            craft.mapId = mapId;
            return craft;
        }

        private static void CleanupPolicies()
        {
            CraftControlPolicyRegistry.Clear();
            CraftCapabilityService.ClearProviders();
        }

        [Fact]
        public void S07_CrewedShipAndUnmannedSatelliteBothLost_RestrictedRemote_KeepsLocalActivitiesAndCraftAlive()
        {
            CraftControlPolicyRegistry.Clear();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "载人船",
                CraftCapabilities.Mobility | CraftCapabilities.Crew | CraftCapabilities.Communication | CraftCapabilities.RemoteControl, mapId: 7);
            CraftRecord satellite = MakeCraft(world, "无人卫星",
                CraftCapabilities.Communication | CraftCapabilities.RemoteControl | CraftCapabilities.Autonomous, mapId: -1);

            var restrict = new TestControlPolicy { Id = "submodule.restrict-remote" };
            restrict.evaluate = req => req.aspect == CraftControlAspects.RemoteCommand
                ? CraftControlPolicyDecision.Deny("restricted", "子模组限制远程遥控（本地不受影响）。")
                : CraftControlPolicyDecision.Allow();
            Assert.True(CraftControlPolicyRegistry.Register(restrict));
            try
            {
                Assert.True(world.Control.MarkLost(ship.craftId, "S07 失联").success);
                Assert.True(world.Control.MarkLost(satellite.craftId, "S07 失联").success);
                Assert.Equal(CraftContactState.Lost, world.Control.GetContactState(ship.craftId));
                Assert.Equal(CraftContactState.Lost, world.Control.GetContactState(satellite.craftId));

                // 载人船：本地活动/指挥/操船全部可用，不依赖外部信号与远程策略。
                CraftControlAuthority shipAuth = world.Control.GetAuthority(ship.craftId);
                Assert.True(shipAuth.CanAccessLocalMap);
                Assert.True(shipAuth.CanCommandLocal);
                Assert.True(shipAuth.CanSteerLocal);
                Assert.True(shipAuth.localManipulation.allowed);
                Assert.True(world.Control.CanAccessLocalMap(ship.craftId, out string mapReason));
                Assert.Contains("不依赖外部通信", mapReason);
                Assert.False(world.Control.CanIssueRemote(ship.craftId, out string remoteReason));
                Assert.Contains("失联", remoteReason);
                Assert.Contains("子模组限制远程遥控", remoteReason);
                Assert.True(world.Control.CommandLocal(ship.craftId).allowed);
                Assert.True(world.Control.SteerLocal(ship.craftId).allowed);

                // 无人卫星：无本地 Map/无本地操船；远程拒绝；追踪与自主不随失联消失。
                CraftControlAuthority satAuth = world.Control.GetAuthority(satellite.craftId);
                Assert.False(satAuth.CanAccessLocalMap);
                Assert.Contains(satAuth.localMapAccess.reasons, r => r.Contains("没有独立 Map"));
                Assert.False(satAuth.CanSteerLocal);
                Assert.False(satAuth.CanIssueRemote);
                Assert.Contains(satAuth.remoteCommand.reasons, r => r.Contains("失联"));
                Assert.Contains(satAuth.remoteCommand.reasons, r => r.Contains("子模组限制远程遥控"));
                Assert.True(satAuth.CanTrack); // 失联不自动移除追踪
                Assert.True(satAuth.CanExecuteAutonomous); // 失联不阻止船载自主程序

                // 失联不删除/不停用航天器。
                Assert.NotNull(world.Registry.Get(ship.craftId));
                Assert.NotNull(world.Registry.Get(satellite.craftId));
                Assert.Equal(CraftState.Ready, world.Registry.Get(satellite.craftId)!.state);
                Assert.Equal(2, world.Registry.Crafts.Count);

                // 恢复联系：限制策略仍在 → 远程仍被策略拒绝；解除策略 → 远程恢复。
                Assert.True(world.Control.MarkInContact(satellite.craftId, "恢复").success);
                Assert.False(world.Control.CanIssueRemote(satellite.craftId, out string restoredReason));
                Assert.Contains("子模组限制远程遥控", restoredReason);
                Assert.True(CraftControlPolicyRegistry.Unregister(restrict));
                Assert.True(world.Control.CanIssueRemote(satellite.craftId, out string unrestrictedReason));
                Assert.Contains("可下达远程指令", unrestrictedReason);
                Assert.True(world.Control.GetAuthority(satellite.craftId).CanIssueRemote);
            }
            finally
            {
                CleanupPolicies();
            }
        }

        [Fact]
        public void S07_RestoredContactAndDifferentPolicies_ToggleRemoteAndAutonomous()
        {
            CraftControlPolicyRegistry.Clear();
            using var world = new FakeGame();
            CraftRecord satellite = MakeCraft(world, "卫星",
                CraftCapabilities.Communication | CraftCapabilities.RemoteControl | CraftCapabilities.Autonomous);

            // 默认 Unknown 不确认在联 → 远程拒绝；恢复在联后允许。
            Assert.False(world.Control.CanIssueRemote(satellite.craftId, out string unknownReason));
            Assert.Contains("未知", unknownReason);
            Assert.True(world.Control.MarkInContact(satellite.craftId).success);
            Assert.True(world.Control.CanIssueRemote(satellite.craftId));
            Assert.True(world.Control.MarkLost(satellite.craftId).success);
            Assert.False(world.Control.CanIssueRemote(satellite.craftId));
            Assert.True(world.Control.MarkInContact(satellite.craftId).success);
            Assert.True(world.Control.CanIssueRemote(satellite.craftId));

            // 阶段要求：子模组只在对接阶段禁止远程指令；其它阶段仍允许（注意联系状态为在联）。
            var phasePolicy = new TestControlPolicy { Id = "submodule.docking-no-remote" };
            phasePolicy.evaluate = req => req.aspect == CraftControlAspects.RemoteCommand && req.phase == CraftControlPhase.Docking
                ? CraftControlPolicyDecision.Deny("docking-no-remote", "对接阶段禁止远程指令。")
                : CraftControlPolicyDecision.Allow();
            Assert.True(CraftControlPolicyRegistry.Register(phasePolicy));
            try
            {
                Assert.True(world.Control.CanIssueRemote(satellite.craftId, CraftControlPhase.General));
                Assert.False(world.Control.CanIssueRemote(satellite.craftId, CraftControlPhase.Docking, out string dockingReason));
                Assert.Contains("对接阶段禁止远程指令", dockingReason);
                Assert.True(world.Control.GetAuthority(satellite.craftId, CraftControlPhase.General).CanIssueRemote);
                Assert.False(world.Control.GetAuthority(satellite.craftId, CraftControlPhase.Docking).CanIssueRemote);
                Assert.True(world.Control.GetAuthority(satellite.craftId, CraftControlPhase.Docking).CanExecuteAutonomous);
            }
            finally
            {
                CleanupPolicies();
            }

            // 自主策略：失联时允许/不允许由策略决定。
            Assert.True(world.Control.MarkLost(satellite.craftId).success);
            CraftControlAuthority allowed = world.Control.GetAuthority(satellite.craftId);
            Assert.True(allowed.CanExecuteAutonomous);
            Assert.Contains("失联不影响", allowed.autonomousExecution.summary);

            var denyAutonomous = new TestControlPolicy { Id = "submodule.no-autonomous" };
            denyAutonomous.evaluate = req => req.aspect == CraftControlAspects.AutonomousExecution
                ? CraftControlPolicyDecision.Deny("no-autonomous", "子模组不允许自主执行。")
                : CraftControlPolicyDecision.Allow();
            Assert.True(CraftControlPolicyRegistry.Register(denyAutonomous));
            try
            {
                CraftControlAuthority denied = world.Control.GetAuthority(satellite.craftId);
                Assert.False(denied.CanExecuteAutonomous);
                Assert.Contains(denied.autonomousExecution.reasons, r => r.Contains("子模组不允许自主执行"));
                Assert.False(denied.CanIssueRemote); // 远程仍因失联拒绝
            }
            finally
            {
                CleanupPolicies();
            }
        }

        [Fact]
        public void S07_CapabilityChecksComeFromCraftCapabilityService()
        {
            CraftControlPolicyRegistry.Clear();
            using var world = new FakeGame();
            CraftRecord craft = MakeCraft(world, "仅通信船", CraftCapabilities.Communication);
            Assert.True(world.Control.MarkInContact(craft.craftId).success);

            // 缺 RemoteControl：拒绝原因指向 CraftCapabilityService 的缺失能力说明。
            Assert.False(world.Control.CanIssueRemote(craft.craftId, out string missingReason));
            Assert.Contains("远程控制", missingReason);
            Assert.True(world.Control.GetAuthority(craft.craftId).CanTrack);

            // 经 CraftCapabilityService 追加能力后，同一判权立即通过（管理/UI/PFView 共用同一规则）。
            CraftCapabilityService.Grant(craft, CraftCapabilities.RemoteControl);
            Assert.True(world.Control.CanIssueRemote(craft.craftId));
            CraftCapabilityService.Revoke(craft, CraftCapabilities.RemoteControl);
            Assert.False(world.Control.CanIssueRemote(craft.craftId));

            // 子模组能力提供者授予的能力也会进入判权（不读 CraftKind 猜测）。
            var provider = new RemoteCapabilityProvider();
            CraftCapabilityService.RegisterProvider(provider);
            try
            {
                CraftRecord noExplicit = MakeCraft(world, "提供者船", CraftCapabilities.None);
                world.Control.MarkInContact(noExplicit.craftId);
                Assert.False(world.Control.CanIssueRemote(noExplicit.craftId));
                provider.enabled = true;
                Assert.True(world.Control.CanIssueRemote(noExplicit.craftId));
            }
            finally
            {
                CraftCapabilityService.ClearProviders();
                CleanupPolicies();
            }
            Assert.Empty(CraftCapabilityService.Providers);
        }

        private sealed class RemoteCapabilityProvider : ICraftCapabilityProvider
        {
            public bool enabled;
            public IEnumerable<CraftCapabilityGrant> GetGrants(CraftRecord craft)
            {
                if (!enabled) yield break;
                yield return new CraftCapabilityGrant(CraftCapabilitySource.Submodule,
                    CraftCapabilities.RemoteControl | CraftCapabilities.Communication, "测试远程包");
            }
        }

        [Fact]
        public void S07_PolicyFaultsAreIsolated_LocalNeverLocked_SubmoduleCanProvideLocalSteering()
        {
            CraftControlPolicyRegistry.Clear();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "载人船",
                CraftCapabilities.Mobility | CraftCapabilities.Crew | CraftCapabilities.Communication | CraftCapabilities.RemoteControl, mapId: 11);
            world.Control.MarkInContact(ship.craftId);

            var throwing = new TestControlPolicy { Id = "submodule.throwing", throwError = true };
            var throwingComm = new TestCommunicationPolicy { Id = "submodule.throwing-comm", throwError = true };
            CraftControlPolicyRegistry.Register(throwing);
            CraftControlPolicyRegistry.Register(throwingComm);
            try
            {
                CraftControlAuthority auth = world.Control.GetAuthority(ship.craftId);
                Assert.True(auth.CanAccessLocalMap);
                Assert.True(auth.CanCommandLocal);
                Assert.True(auth.CanSteerLocal); // 本地操船来自实际机动能力，不因策略异常丢失
                Assert.False(auth.CanIssueRemote);
                Assert.Contains(auth.remoteCommand.reasons, r => r.Contains("control policy boom"));
                Assert.Contains(auth.remoteCommand.reasons, r => r.Contains("已隔离"));
                Assert.False(auth.CanTrack);
                Assert.Contains(auth.tracking.reasons, r => r.Contains("comm policy boom"));
            }
            finally
            {
                CleanupPolicies();
            }

            // 无实际推进/操舵台时本地操船拒绝；子模组可声明本地操船手段（只增不减）。
            CraftRecord deckOnly = MakeCraft(world, "无推进船", CraftCapabilities.Crew, mapId: 12);
            CraftControlDecision noEquipment = world.Control.SteerLocal(deckOnly.craftId);
            Assert.False(noEquipment.allowed);
            Assert.Contains(noEquipment.reasons, r => r.Contains("操船设备"));
            Assert.True(world.Control.CommandLocal(deckOnly.craftId).allowed);

            var providerPolicy = new TestControlPolicy { Id = "submodule.local-steering" };
            providerPolicy.evaluate = _ => CraftControlPolicyDecision.Deny("never", "全面拒绝（但不得锁本地）。");
            providerPolicy.required = _ => CraftCapabilities.Shipyard;
            providerPolicy.providesLocalSteering = req => req != null && req.aspect == CraftControlAspects.LocalManipulation;
            CraftControlPolicyRegistry.Register(providerPolicy);
            try
            {
                CraftControlAuthority provided = world.Control.GetAuthority(deckOnly.craftId);
                Assert.True(provided.CanAccessLocalMap);
                Assert.True(provided.CanCommandLocal);
                Assert.True(provided.CanSteerLocal); // 子模组声明本地操船手段
                Assert.False(provided.CanIssueRemote); // 远程被策略/缺能力拒绝
                Assert.Contains(provided.remoteCommand.reasons, r => r.Contains("全面拒绝"));
                Assert.Contains(provided.remoteCommand.reasons, r => r.Contains("额外能力"));
            }
            finally
            {
                CleanupPolicies();
            }

            // 通信策略可声明通信机制说明（只读，不改变判权）。
            var comm = new TestCommunicationPolicy { Id = "submodule.laser", mechanism = "激光链路（需视距）" };
            comm.evaluate = req => req.aspect == CraftControlAspects.RemoteCommand && req.phase == CraftControlPhase.Docking
                ? CraftControlPolicyDecision.Deny("los", "激光链路在对接阶段被遮挡。")
                : CraftControlPolicyDecision.Allow();
            CraftControlPolicyRegistry.Register(comm);
            try
            {
                List<string> mechanisms = world.Control.DescribeCommunicationMechanisms(ship);
                Assert.Contains(mechanisms, m => m.Contains("激光链路（需视距）"));
                Assert.True(world.Control.GetAuthority(ship.craftId, CraftControlPhase.General).CanIssueRemote);
                Assert.False(world.Control.GetAuthority(ship.craftId, CraftControlPhase.Docking).CanIssueRemote);
            }
            finally
            {
                CleanupPolicies();
            }
            Assert.Empty(CraftControlPolicyRegistry.ControlPolicies);
            Assert.Empty(CraftControlPolicyRegistry.CommunicationPolicies);
        }

        [Fact]
        public void S07_ContactStatePersistsAcrossScribeRoundTrip_AndCraftRemains()
        {
            CraftControlPolicyRegistry.Clear();
            using var world = new FakeGame();
            CraftRecord ship = MakeCraft(world, "存档船", CraftCapabilities.Communication | CraftCapabilities.RemoteControl, mapId: 3);
            CraftRecord satellite = MakeCraft(world, "存档卫星", CraftCapabilities.Communication | CraftCapabilities.RemoteControl);
            Assert.True(world.Control.SetContactState(ship.craftId, CraftContactState.Lost, "存档往返").success);
            Assert.True(world.Control.SetContactState(satellite.craftId, CraftContactState.InContact, "在联").success);
            int historyCount = world.Control.History.Count;
            Assert.True(historyCount >= 2);

            string path = Path.Combine(Path.GetTempPath(), "pfl-control-" + Guid.NewGuid().ToString("N") + ".rws");
            try
            {
                Scribe.saver.InitSaving(path, "craftControl");
                world.Control.ExposeData();
                Scribe.saver.FinalizeSaving();
                Assert.True(File.Exists(path));

                var loaded = new CraftControlService(world.Game);
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                Assert.Equal(CraftContactState.Lost, loaded.GetContactState(ship.craftId));
                Assert.Equal(CraftContactState.InContact, loaded.GetContactState(satellite.craftId));
                Assert.Equal(CraftContactState.Unknown, loaded.GetContactState(9999));
                Assert.Equal(historyCount, loaded.History.Count);
                Assert.Contains(loaded.History, h => h.craftId == ship.craftId && h.message.Contains("失联"));
                // 读档后的服务同样判权：失联船远程拒绝、卫星远程允许（联系状态已恢复）。
                Current.Game = world.Game;
                // 用临时加载服务通过 Game.components 替换以验证判权读取的是持久状态
                world.Game.components[1] = loaded;
                Assert.False(loaded.CanIssueRemote(ship.craftId, out string r));
                Assert.Contains("失联", r);
                Assert.True(loaded.CanIssueRemote(satellite.craftId));
                world.Game.components[1] = world.Control;
            }
            finally
            {
                Scribe.ForceStop();
                if (File.Exists(path)) File.Delete(path);
                CleanupPolicies();
            }

            // 失联不删除船籍：设置失联后两船仍在。
            Assert.NotNull(world.Registry.Get(ship.craftId));
            Assert.NotNull(world.Registry.Get(satellite.craftId));
            Assert.Equal(CraftState.Ready, world.Registry.Get(ship.craftId)!.state);
            Assert.False(world.Control.MarkInContact(424242).success);
        }
    }
}