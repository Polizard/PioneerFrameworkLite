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
    /// 阶段二 S08 运行时（FakeGame）：默认无策略全部保留；示例策略保留废弃卫星并可追踪、简化/清理整流罩；
    /// 关闭管理不自毁；失联不触发清理；清理只针对明确 eligible + 策略许可；策略异常隔离；记录持久化。
    /// </summary>
    public sealed class CraftPresenceTests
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

        private sealed class CleanAllPolicy : ICraftPresencePolicy
        {
            public string Id => "test.clean-all";
            public string Label => "测试：一律清理";
            public CraftPresenceDecision? Evaluate(CraftPresenceFacts facts) => CraftPresenceDecision.Clean("测试策略：清理");
        }

        private sealed class ThrowingPolicy : ICraftPresencePolicy
        {
            public string Id => "test.throwing";
            public string Label => "测试：抛异常策略";
            public CraftPresenceDecision? Evaluate(CraftPresenceFacts facts) => throw new InvalidOperationException("presence policy boom");
        }

        private sealed class FixedPolicy : ICraftPresencePolicy
        {
            public string Id { get; set; } = "test.fixed";
            public string Label => Id;
            public CraftPresenceDecision? Decision { get; set; }
            public CraftPresenceDecision? Evaluate(CraftPresenceFacts facts) => Decision;
        }

        private static CraftRecord MakeCraft(FakeGame world, string name, CraftKind kind, CraftCapabilities caps, int mapId = -1)
        {
            CraftRecord craft = world.Registry.CreateCraft(null, kind, name, factionId: 0);
            craft.capabilities = caps;
            craft.state = CraftState.Ready;
            craft.mapId = mapId;
            return craft;
        }

        private static void CleanupPolicies() => CraftPresencePolicyRegistry.Clear();

        [Fact]
        public void S08_AbandonedSatellitePreservedAndTrackable_FairingSimplifiedThenCleaned()
        {
            CleanupPolicies();
            using var world = new FakeGame();
            CraftPresenceCategoryPolicy satPolicy = CraftPresenceSamplePolicies.AbandonedSatellite();
            CraftPresenceCategoryPolicy fairingPolicy = CraftPresenceSamplePolicies.Fairing();
            Assert.True(CraftPresencePolicyRegistry.Register(satPolicy));
            Assert.True(CraftPresencePolicyRegistry.Register(fairingPolicy));
            try
            {
                CraftRecord satellite = MakeCraft(world, "废弃卫星", CraftKind.Ship, CraftCapabilities.Communication);
                CraftRecord fairing = MakeCraft(world, "整流罩", CraftKind.Payload, CraftCapabilities.None);
                CraftRecord ordinary = MakeCraft(world, "普通船", CraftKind.Ship, CraftCapabilities.Communication);
                world.Presence.SetCategory(satellite.craftId, CraftPresenceCategories.AbandonedSatellite, new[] { "demo-satellite" });
                world.Presence.SetRecoverable(satellite.craftId, true, "有回收价值");
                world.Presence.SetCategory(fairing.craftId, CraftPresenceCategories.Fairing, new[] { "low-value" });
                world.Presence.SetCleanupEligible(fairing.craftId, true, "低价值整流罩");
                world.Control.MarkLost(satellite.craftId, "S08 失联");
                world.Control.MarkLost(fairing.craftId, "S08 失联");

                // 仅建议：不执行任何清理/简化；废弃卫星保留且可追踪；整流罩仍存在。
                CraftPresenceApplyReport suggestions = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.None, "测试-建议");
                Assert.Equal(0, suggestions.simplified);
                Assert.Equal(0, suggestions.cleaned);
                Assert.Equal(1, suggestions.suggestedSimplify);
                Assert.Equal(1, suggestions.suggestedClean);
                Assert.Contains("建议简化 1", suggestions.Describe());
                Assert.NotNull(world.Registry.Get(satellite.craftId));
                Assert.NotNull(world.Registry.Get(fairing.craftId));
                Assert.Equal(CraftPresenceState.Present, world.Presence.GetRecord(satellite.craftId)!.state);
                Assert.True(world.Presence.IsTrackable(satellite.craftId));
                Assert.False(world.Presence.IsTrackable(fairing.craftId)); // 整流罩示例策略 trackable=false（仍在实体中，尚未清理）
                Assert.True(satellite.craftId > 0 && world.Presence.GetRecord(satellite.craftId)!.recoverable);

                // 仅简化：整流罩状态 Simplified、实体仍在；不自动清理；废弃卫星仍保留可追踪。
                CraftPresenceApplyReport simplified = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.Simplify, "测试-简化");
                Assert.Equal(1, simplified.simplified);
                Assert.Equal(0, simplified.cleaned);
                Assert.NotNull(world.Registry.Get(fairing.craftId));
                Assert.Equal(CraftPresenceState.Simplified, world.Presence.GetRecord(fairing.craftId)!.state);
                Assert.Equal(CraftPresenceState.Present, world.Presence.GetRecord(satellite.craftId)!.state);
                Assert.NotNull(world.Registry.Get(satellite.craftId));
                Assert.True(world.Presence.IsTrackable(satellite.craftId));
                Assert.NotNull(world.Registry.Get(ordinary.craftId));
                Assert.Equal(CraftPresenceState.Present, world.Presence.GetRecord(ordinary.craftId)!.state);

                // 仅清理：整流罩按策略清理（RemoveCraft + 记录 Cleaned 保留）；废弃卫星/普通船不动。
                CraftPresenceApplyReport cleaned = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.Cleanup, "测试-清理");
                Assert.Equal(1, cleaned.cleaned);
                Assert.Equal(0, cleaned.failed);
                Assert.Null(world.Registry.Get(fairing.craftId));
                CraftPresenceRecord? fairingRecord = world.Presence.GetRecord(fairing.craftId);
                Assert.NotNull(fairingRecord);
                Assert.Equal(CraftPresenceState.Cleaned, fairingRecord!.state);
                Assert.False(world.Presence.IsTrackable(fairing.craftId));
                CraftPresenceApplyEntry? fairingEntry = cleaned.Find(fairing.craftId);
                Assert.NotNull(fairingEntry);
                Assert.Equal("cleaned", fairingEntry!.action);
                Assert.True(fairingEntry.success);
                Assert.Equal(CraftPresenceState.Simplified, fairingEntry.stateBefore);
                Assert.Equal(CraftPresenceState.Cleaned, fairingEntry.stateAfter);

                Assert.NotNull(world.Registry.Get(satellite.craftId));
                Assert.Equal(CraftPresenceState.Present, world.Presence.GetRecord(satellite.craftId)!.state);
                Assert.True(world.Presence.IsTrackable(satellite.craftId));
                Assert.True(world.Presence.GetRecord(satellite.craftId)!.preserved);
                Assert.True(world.Presence.GetRecord(satellite.craftId)!.recoverable);
                Assert.Equal(CraftContactState.Lost, world.Control.GetContactState(satellite.craftId)); // 失联状态未阻止保留
                Assert.NotNull(world.Registry.Get(ordinary.craftId));
                Assert.Equal(3 - 1, world.Registry.Crafts.Count);

                // 再次应用幂等：不再重复清理。
                CraftPresenceApplyReport again = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.All, "测试-重复");
                Assert.Equal(0, again.cleaned);
                Assert.Equal(0, again.simplified);
                Assert.Equal(3, again.kept + again.skipped); // 卫星/普通船保留 + 整流罩已清理记录跳过
                Assert.NotNull(world.Registry.Get(satellite.craftId));
            }
            finally
            {
                CraftPresencePolicyRegistry.Unregister(satPolicy);
                CraftPresencePolicyRegistry.Unregister(fairingPolicy);
                CleanupPolicies();
            }
        }

        [Fact]
        public void S08_NoPolicyKeepsEverything_AndUnmanagedOrLostNeverSelfDestructs()
        {
            CleanupPolicies();
            using var world = new FakeGame();
            CraftRecord fairing = MakeCraft(world, "整流罩", CraftKind.Payload, CraftCapabilities.None);
            CraftRecord satellite = MakeCraft(world, "废弃卫星", CraftKind.Ship, CraftCapabilities.Communication);
            CraftRecord ordinary = MakeCraft(world, "普通船", CraftKind.Ship, CraftCapabilities.Communication);
            world.Presence.SetCategory(fairing.craftId, CraftPresenceCategories.Fairing);
            world.Presence.SetCleanupEligible(fairing.craftId, true, "即使 eligible 但无策略也不清理");
            world.Presence.SetCategory(satellite.craftId, CraftPresenceCategories.AbandonedSatellite);

            // 关闭日常管理：只停管理，不简化、不清理、不销毁。
            Assert.True(world.Presence.SetManaged(ordinary.craftId, false).success);
            Assert.True(world.Presence.SetManaged(fairing.craftId, false).success);
            Assert.True(world.Presence.SetManaged(satellite.craftId, false).success);
            Assert.False(world.Presence.GetRecord(ordinary.craftId)!.managed);
            Assert.Equal(CraftPresenceState.Present, world.Presence.GetRecord(ordinary.craftId)!.state);
            Assert.NotNull(world.Registry.Get(ordinary.craftId));
            Assert.NotNull(world.Registry.Get(fairing.craftId));

            // 失联：只改联系状态；不触发清理、不改管理/存在状态。
            foreach (CraftRecord c in new[] { fairing, satellite, ordinary })
            {
                Assert.True(world.Control.MarkLost(c.craftId, "S08 失联").success);
                CraftPresenceRecord? rec = world.Presence.GetRecord(c.craftId);
                Assert.NotNull(rec);
                Assert.Equal(CraftPresenceState.Present, rec!.state);
                Assert.False(rec.managed);
                Assert.NotNull(world.Registry.Get(c.craftId));
            }

            // 无策略：即使 options=All、失联、关管理、整流罩 eligible，也全部保留、不简化、不清理。
            Assert.Empty(CraftPresencePolicyRegistry.Policies);
            CraftPresenceApplyReport report = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.All, "测试-无策略");
            Assert.Equal(0, report.simplified);
            Assert.Equal(0, report.cleaned);
            Assert.Equal(0, report.failed);
            Assert.Equal(0, report.suggestedSimplify);
            Assert.Equal(0, report.suggestedClean);
            Assert.Equal(3, report.kept);
            Assert.Equal(3, world.Registry.Crafts.Count);
            foreach (CraftRecord c in new[] { fairing, satellite, ordinary })
            {
                CraftPresenceRecord? rec = world.Presence.GetRecord(c.craftId);
                Assert.Equal(CraftPresenceState.Present, rec!.state);
                Assert.NotNull(world.Registry.Get(c.craftId));
                Assert.False(rec.managed);
            }
            Assert.True(world.Presence.IsTrackable(satellite.craftId));
            Assert.Contains("保留 3", report.Describe());

            // 先无策略、后注册策略：整流罩是在策略许可后才被清理；普通船/卫星不受影响。
            CraftPresenceCategoryPolicy fairingPolicy = CraftPresenceSamplePolicies.Fairing();
            CraftPresencePolicyRegistry.Register(fairingPolicy);
            try
            {
                CraftPresenceApplyReport permitted = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.All, "测试-策略许可");
                Assert.Equal(1, permitted.cleaned);
                Assert.Null(world.Registry.Get(fairing.craftId));
                Assert.NotNull(world.Registry.Get(ordinary.craftId));
                Assert.NotNull(world.Registry.Get(satellite.craftId));
                Assert.False(world.Presence.GetRecord(ordinary.craftId)!.managed); // 清理不连带改管理开关
            }
            finally
            {
                CraftPresencePolicyRegistry.Unregister(fairingPolicy);
                CleanupPolicies();
            }
        }

        [Fact]
        public void S08_CleanupSafetyGatesBlockPreservedRecoverableBaseKeeperAndIneligible()
        {
            CleanupPolicies();
            using var world = new FakeGame();
            var cleanAll = new CleanAllPolicy();
            CraftPresencePolicyRegistry.Register(cleanAll);
            try
            {
                CraftRecord ineligible = MakeCraft(world, "未声明可清理", CraftKind.Ship, CraftCapabilities.None);
                CraftRecord preserved = MakeCraft(world, "保留对象", CraftKind.Ship, CraftCapabilities.None);
                CraftRecord recoverable = MakeCraft(world, "可回收对象", CraftKind.Ship, CraftCapabilities.None);
                CraftRecord baseCraft = MakeCraft(world, "基准船", CraftKind.Station, CraftCapabilities.None);
                baseCraft.isBaseCraft = true;
                CraftRecord keeper = MakeCraft(world, "主图保护", CraftKind.Station, CraftCapabilities.PrimaryMapKeeper);
                CraftRecord eligible = MakeCraft(world, "可清理对象", CraftKind.Payload, CraftCapabilities.None);

                world.Presence.SetPreserved(preserved.craftId, true, "显式保留");
                world.Presence.SetRecoverable(recoverable.craftId, true, "有回收价值");
                foreach (CraftRecord c in new[] { preserved, recoverable, baseCraft, keeper, eligible })
                    world.Presence.SetCleanupEligible(c.craftId, true, "测试声明 eligible");

                CraftPresenceApplyReport report = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.Cleanup, "测试-安全门槛");
                Assert.Equal(1, report.cleaned);
                Assert.Equal(0, report.failed);
                Assert.Equal(5, report.kept);

                Assert.Null(world.Registry.Get(eligible.craftId));
                Assert.Equal(CraftPresenceState.Cleaned, world.Presence.GetRecord(eligible.craftId)!.state);

                foreach (CraftRecord kept in new[] { ineligible, preserved, recoverable, baseCraft, keeper })
                {
                    Assert.NotNull(world.Registry.Get(kept.craftId));
                    Assert.Equal(CraftPresenceState.Present, world.Presence.GetRecord(kept.craftId)!.state);
                    CraftPresenceApplyEntry? entry = report.Find(kept.craftId);
                    Assert.NotNull(entry);
                    Assert.Equal("kept", entry!.action);
                    Assert.False(entry.canClean);
                }

                Assert.True(report.Find(ineligible.craftId)!.cleanBlocked);
                Assert.Contains("cleanupEligible", report.Find(ineligible.craftId)!.cleanBlockedReason);
                Assert.Contains("preserved", report.Find(preserved.craftId)!.cleanBlockedReason);
                Assert.Contains("回收价值", report.Find(recoverable.craftId)!.cleanBlockedReason);
                Assert.Contains("基准船", report.Find(baseCraft.craftId)!.cleanBlockedReason);
                Assert.Contains("PrimaryMapKeeper", report.Find(keeper.craftId)!.cleanBlockedReason);
            }
            finally
            {
                CleanupPolicies();
            }
        }

        [Fact]
        public void S08_PolicyExceptionIsIsolatedAndDoesNotPermitCleanup()
        {
            CleanupPolicies();
            using var world = new FakeGame();
            CraftRecord fairing = MakeCraft(world, "整流罩", CraftKind.Payload, CraftCapabilities.None);
            world.Presence.SetCategory(fairing.craftId, CraftPresenceCategories.Fairing);
            world.Presence.SetCleanupEligible(fairing.craftId, true);

            var throwing = new ThrowingPolicy();
            CraftPresencePolicyRegistry.Register(throwing);
            try
            {
                CraftPresencePlan plan = world.Presence.Evaluate(fairing.craftId);
                Assert.False(plan.canClean);
                Assert.False(plan.shouldSimplify);
                Assert.True(plan.trackable);
                Assert.Contains(plan.notes, n => n.Contains("presence policy boom"));

                CraftPresenceApplyReport report = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.All, "测试-异常策略");
                Assert.Equal(0, report.cleaned);
                Assert.Equal(0, report.simplified);
                Assert.NotNull(world.Registry.Get(fairing.craftId));
                Assert.Equal(CraftPresenceState.Present, world.Presence.GetRecord(fairing.craftId)!.state);
                Assert.Contains(report.notes, n => n.Contains("policy boom"));
            }
            finally
            {
                CraftPresencePolicyRegistry.Unregister(throwing);
            }

            // 正常策略加入后仍可清理（异常策略已被隔离，不影响其它策略）。
            CraftPresenceCategoryPolicy fairingPolicy = CraftPresenceSamplePolicies.Fairing();
            CraftPresencePolicyRegistry.Register(throwing);
            CraftPresencePolicyRegistry.Register(fairingPolicy);
            try
            {
                CraftPresenceApplyReport report = world.Presence.ApplyPolicies(CraftPresenceApplyOptions.All, "测试-异常+正常");
                Assert.Equal(1, report.cleaned);
                Assert.Null(world.Registry.Get(fairing.craftId));
            }
            finally
            {
                CleanupPolicies();
            }
        }

        [Fact]
        public void S08_TrackableAndRecordPersistAcrossScribeRoundTrip()
        {
            CleanupPolicies();
            using var world = new FakeGame();
            CraftRecord satellite = MakeCraft(world, "废弃卫星", CraftKind.Ship, CraftCapabilities.Communication);
            CraftRecord fairing = MakeCraft(world, "整流罩", CraftKind.Payload, CraftCapabilities.None);
            world.Presence.SetCategory(satellite.craftId, CraftPresenceCategories.AbandonedSatellite, new[] { "t1", "t2" });
            world.Presence.SetRecoverable(satellite.craftId, true, "有回收价值");
            world.Presence.SetPreserved(satellite.craftId, true, "显式保留");
            world.Presence.SetManaged(satellite.craftId, false);
            world.Presence.SetCategory(fairing.craftId, CraftPresenceCategories.Fairing);
            world.Presence.SetCleanupEligible(fairing.craftId, true, "可清理");

            // 即使策略说不可追踪，保留对象仍可追踪。
            var untrackable = new FixedPolicy { Id = "test.untrackable", Decision = new CraftPresenceDecision { trackable = false } };
            CraftPresencePolicyRegistry.Register(untrackable);
            try
            {
                Assert.True(world.Presence.IsTrackable(satellite.craftId));
                Assert.False(world.Presence.IsTrackable(fairing.craftId));
            }
            finally
            {
                CraftPresencePolicyRegistry.Unregister(untrackable);
            }

            // 简化整流罩后存档往返：记录字段/状态/历史保留。
            CraftPresenceCategoryPolicy fairingPolicy = CraftPresenceSamplePolicies.Fairing();
            CraftPresencePolicyRegistry.Register(fairingPolicy);
            try
            {
                Assert.Equal(0, world.Presence.ApplyPolicies(CraftPresenceApplyOptions.Simplify, "存档前").cleaned);
            }
            finally
            {
                CraftPresencePolicyRegistry.Unregister(fairingPolicy);
            }
            int historyCount = world.Presence.History.Count;
            Assert.True(historyCount >= 3);

            string path = Path.Combine(Path.GetTempPath(), "pfl-presence-" + Guid.NewGuid().ToString("N") + ".rws");
            try
            {
                Scribe.saver.InitSaving(path, "craftPresence");
                world.Presence.ExposeData();
                Scribe.saver.FinalizeSaving();
                Assert.True(File.Exists(path));

                var loaded = new CraftPresenceService(world.Game);
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;

                CraftPresenceRecord? satLoaded = loaded.GetRecord(satellite.craftId);
                Assert.NotNull(satLoaded);
                Assert.Equal(CraftPresenceCategories.AbandonedSatellite, satLoaded!.category);
                Assert.Equal(new[] { "t1", "t2" }, satLoaded.tags.ToArray());
                Assert.False(satLoaded.managed);
                Assert.True(satLoaded.preserved);
                Assert.True(satLoaded.recoverable);
                Assert.Equal(CraftPresenceState.Present, satLoaded.state);
                CraftPresenceRecord? fairingLoaded = loaded.GetRecord(fairing.craftId);
                Assert.NotNull(fairingLoaded);
                Assert.Equal(CraftPresenceCategories.Fairing, fairingLoaded!.category);
                Assert.True(fairingLoaded.cleanupEligible);
                Assert.Equal(CraftPresenceState.Simplified, fairingLoaded.state);
                Assert.Equal(historyCount, loaded.History.Count);
                Assert.Contains(loaded.History, h => h.action == "simplified" && h.craftId == fairing.craftId);
            }
            finally
            {
                Scribe.ForceStop();
                if (File.Exists(path)) File.Delete(path);
                CleanupPolicies();
            }

            Assert.False(world.Presence.SetManaged(424242, false).success);
            Assert.False(world.Presence.SetCategory(424242, "x").success);
            Assert.False(world.Presence.SetCleanupEligible(424242, true).success);
        }
    }
}