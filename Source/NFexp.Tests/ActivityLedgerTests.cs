using System.Collections.Generic;
using System.Linq;
using NFexp.Research;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// §3.2 活动账本纯核验收：衰减、去重、记录、载荷限定、研究开放、调试隔离、410→410→540 基准。
    /// 规则直接来自 NFexp/1.7/Defs/AerospaceActivityDefs/Activities.xml（内容与逻辑一起钉住）。
    /// </summary>
    public sealed class ActivityLedgerTests
    {
        private const string Science = AerospaceConstants.SciencePayloadDefName;
        private const string Src = "launch:test";

        private static bool AllOpen(string _) => true;

        private static AerospaceEvent Evt(string eventType, string missionKind, string sourceId, string occurrenceId,
            bool success = true, string testKind = "", IEnumerable<string> payloads = null, double multiplier = 1.0, bool debug = false)
            => new()
            {
                sourceInstanceId = sourceId, occurrenceId = occurrenceId, eventType = eventType, missionKind = missionKind,
                testKind = testKind, success = success, payloadDefNames = payloads?.ToList() ?? new List<string>(),
                multiplier = multiplier, debug = debug
            };

        private static ActivitySettlement EngineTest(LedgerState state, string kind, string sourceId, double mult = 1.0, bool debug = false)
            => ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventEngineTestComplete, AerospaceConstants.MissionEngineTest, sourceId, "engine-test",
                    testKind: kind, multiplier: mult, debug: debug));

        private static ActivitySettlement Sounding(LedgerState state, string sourceId, bool science = true)
            => ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventLaunchSuccess, AerospaceConstants.MissionSounding, sourceId, "sounding-return",
                    payloads: science ? new[] { Science } : new string[0]));

        private static ActivitySettlement Orbit(LedgerState state, string sourceId, bool science = true)
            => ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventOrbitInsertion, AerospaceConstants.MissionOrbital, sourceId, "orbit-insertion",
                    payloads: science ? new[] { Science } : new string[0]));

        [Fact]
        public void Baseline_60_210_410_replay_410_secondRocket_540()
        {
            var state = new LedgerState();
            ActivitySettlement a1 = EngineTest(state, AerospaceConstants.TestKindChemical, "stand:1");
            Assert.True(a1.accepted);
            Assert.Equal(60.0, state.data, 9);
            Assert.True(state.HasRecord(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(1, state.records.Count);

            ActivitySettlement a2 = Sounding(state, "sounding:1");
            Assert.True(a2.accepted);
            Assert.Equal(210.0, state.data, 9);
            Assert.Equal(2, state.records.Count);

            ActivitySettlement a3 = Orbit(state, "launch:1");
            Assert.True(a3.accepted);
            Assert.Equal(2, a3.grants.Count);              // A3 + A4 同一入轨事件
            Assert.Contains(a3.grants, g => g.activityDefName == AerospaceConstants.ActivityOrbitalInsertionDeployment && g.recordCreated);
            Assert.Contains(a3.grants, g => g.activityDefName == AerospaceConstants.ActivityOrbitalPayloadCalibration && g.recordCreated);
            Assert.Equal(410.0, state.data, 9);
            Assert.Equal(4, state.records.Count);

            // 重放同一来源同一发生项：什么都不变
            ActivitySettlement replay = Orbit(state, "launch:1");
            Assert.False(replay.accepted);
            Assert.True(replay.duplicate);
            Assert.Equal(410.0, state.data, 9);
            Assert.Equal(4, state.records.Count);
            Assert.Equal(0, replay.grants.Count);

            // 第二枚新箭：A3/A4 各按 0.65 衰减 → 65 + 65 = 130
            ActivitySettlement second = Orbit(state, "launch:2");
            Assert.True(second.accepted);
            Assert.Equal(2, second.grants.Count);
            Assert.All(second.grants, g => Assert.Equal(65.0, g.dataGain, 9));
            Assert.All(second.grants, g => Assert.False(g.recordCreated));
            Assert.Equal(540.0, state.data, 9);
            Assert.Equal(4, state.records.Count);
        }

        [Fact]
        public void Failed_Cancelled_EmptyEventsDoNotConsumeCountsOrData()
        {
            var state = new LedgerState();
            ActivitySettlement fail = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventEngineTestComplete, AerospaceConstants.MissionEngineTest, "stand:1", "engine-test",
                    success: false, testKind: AerospaceConstants.TestKindChemical));
            Assert.False(fail.accepted);
            Assert.Equal(0.0, state.data);
            Assert.Empty(state.consumedKeys);
            Assert.Equal(0, state.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));

            // 成功一次后，再来一次失败/取消不占次数、不衰减
            Assert.True(EngineTest(state, AerospaceConstants.TestKindChemical, "stand:2").accepted);
            Assert.Equal(60.0, state.data, 9);
            ActivitySettlement fail2 = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventEngineTestComplete, AerospaceConstants.MissionEngineTest, "stand:3", "engine-test",
                    success: false, testKind: AerospaceConstants.TestKindChemical));
            Assert.False(fail2.accepted);
            Assert.Equal(60.0, state.data, 9);
            Assert.Equal(1, state.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
        }

        [Fact]
        public void MissingOrEmptySourceAndOccurrenceKeysAreRejected_NoTickFallback()
        {
            var state = new LedgerState();
            ActivitySettlement noSource = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventEngineTestComplete, AerospaceConstants.MissionEngineTest, "", "engine-test", testKind: AerospaceConstants.TestKindChemical));
            Assert.False(noSource.accepted);
            Assert.Contains(noSource.rejections, r => r.code == "missing-source-id");
            ActivitySettlement noOccurrence = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventEngineTestComplete, AerospaceConstants.MissionEngineTest, "stand:9", "", testKind: AerospaceConstants.TestKindChemical));
            Assert.False(noOccurrence.accepted);
            Assert.Contains(noOccurrence.rejections, r => r.code == "missing-occurrence-id");
            Assert.Equal(0.0, state.data);
            Assert.Empty(state.consumedKeys);
        }

        [Fact]
        public void EngineTestMultiplierScalesDataOnly_AndDecayApplies()
        {
            var state = new LedgerState();
            ActivitySettlement first = EngineTest(state, AerospaceConstants.TestKindChemical, "stand:1", 2.0);
            Assert.True(first.accepted);
            Assert.Equal(120.0, state.data, 9);
            ActivitySettlement second = EngineTest(state, AerospaceConstants.TestKindChemical, "stand:2", 2.0);
            Assert.True(second.accepted);
            Assert.Equal(120.0 * 0.65, second.grants.Single().dataGain, 9);
            Assert.Equal(120.0 + 120.0 * 0.65, state.data, 9);

            ActivitySettlement bad = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventEngineTestComplete, AerospaceConstants.MissionEngineTest, "stand:3", "engine-test",
                    testKind: AerospaceConstants.TestKindChemical, multiplier: double.NaN));
            Assert.False(bad.accepted);
            Assert.Contains(bad.rejections, r => r.code == "invalid-multiplier");

            // 非试车事件忽略倍率
            ActivitySettlement sounding = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventLaunchSuccess, AerospaceConstants.MissionSounding, "sounding:1", "sounding-return",
                    payloads: new[] { Science }, multiplier: 5.0));
            Assert.True(sounding.accepted);
            Assert.Equal(150.0, sounding.grants.Single().dataGain, 9);
        }

        [Fact]
        public void DecaySeries_NeverExceedsBaseOverOneMinusFactor_AndNeverRoundsToMinimum()
        {
            var state = new LedgerState();
            double sum = 0;
            for (int i = 1; i <= 50; i++)
            {
                ActivitySettlement s = EngineTest(state, AerospaceConstants.TestKindChemical, "stand:decay:" + i);
                Assert.True(s.accepted);
                double expected = 60.0 * System.Math.Pow(0.65, i - 1);
                Assert.Equal(expected, s.grants.Single().dataGain, 9);
                sum += s.grants.Single().dataGain;
            }
            Assert.True(sum < 60.0 / 0.35);
            Assert.Equal(60.0 / 0.35, sum, 6);
            // 第 50 次仍 > 0（不设最低 1 点、不截断）
            ActivitySettlement late = EngineTest(state, AerospaceConstants.TestKindChemical, "stand:decay:51");
            Assert.True(late.grants.Single().dataGain > 0.0);
        }

        [Fact]
        public void SciencePayloadRequired_ForA2_A3_A4_A5_MismatchGivesNoReward()
        {
            var state = new LedgerState();
            ActivitySettlement wrongSounding = Sounding(state, "sounding:wrong", science: false);
            Assert.False(wrongSounding.accepted);
            Assert.Contains(wrongSounding.rejections, r => r.code == "payload-mismatch");

            ActivitySettlement wrongOrbit = Orbit(state, "launch:wrong", science: false);
            Assert.False(wrongOrbit.accepted);
            Assert.Equal(0.0, state.data);

            ActivitySettlement reentryWrong = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventReentrySuccess, AerospaceConstants.MissionReentry, "reentry:1", "reentry",
                    payloads: new[] { AerospaceConstants.CommsNavPayloadDefName }));
            Assert.False(reentryWrong.accepted);
            Assert.Contains(reentryWrong.rejections, r => r.code == "payload-mismatch");

            // 携带科学件 + 其它件：仍应命中
            ActivitySettlement mixed = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventReentrySuccess, AerospaceConstants.MissionReentry, "reentry:2", "reentry",
                    payloads: new[] { AerospaceConstants.CommsNavPayloadDefName, Science }));
            Assert.True(mixed.accepted);
            Assert.Single(mixed.grants);
            Assert.Equal(180.0, state.data, 9);
            Assert.True(state.HasRecord(AerospaceConstants.ActivityReentryThermalProtectionTest));
        }

        [Fact]
        public void ResearchMustBeOpen_AtSettlementTime()
        {
            var state = new LedgerState();
            // 仅 R1 开放
            System.Func<string, bool> open = r => r == AerospaceConstants.ResearchRocketPropulsion;
            ActivitySettlement lockedSounding = ActivityLedgerCore.Settle(state, TestDefs.Rules(), open,
                Evt(AerospaceConstants.EventLaunchSuccess, AerospaceConstants.MissionSounding, "sounding:locked", "sounding-return",
                    payloads: new[] { Science }));
            Assert.False(lockedSounding.accepted);
            Assert.Contains(lockedSounding.rejections, r => r.code == "research-locked");
            Assert.Empty(state.consumedKeys);
            Assert.Equal(0.0, state.data);

            // 同一事件/键在开放后仍可结算（被拒事件不占键）
            System.Func<string, bool> allOpen = _ => true;
            ActivitySettlement later = ActivityLedgerCore.Settle(state, TestDefs.Rules(), allOpen,
                Evt(AerospaceConstants.EventLaunchSuccess, AerospaceConstants.MissionSounding, "sounding:locked", "sounding-return",
                    payloads: new[] { Science }));
            Assert.True(later.accepted);
            Assert.Equal(150.0, state.data, 9);
        }

        [Fact]
        public void ReplayAfterPartialSettlement_OnlyFillsMissingItems()
        {
            var state = new LedgerState();
            var rules = TestDefs.Rules();
            // 人为只记 A3（模拟已写 A3 未写 A4）
            var a3Only = rules.Where(r => r.defName == AerospaceConstants.ActivityOrbitalInsertionDeployment).ToList();
            ActivitySettlement first = ActivityLedgerCore.Settle(state, a3Only, AllOpen,
                Evt(AerospaceConstants.EventOrbitInsertion, AerospaceConstants.MissionOrbital, "launch:partial", "orbit-insertion",
                    payloads: new[] { Science }));
            Assert.True(first.accepted);
            Assert.Equal(100.0, state.data, 9);
            Assert.False(state.HasRecord(AerospaceConstants.ActivityOrbitalPayloadCalibration));

            ActivitySettlement replayAll = Orbit(state, "launch:partial");
            Assert.True(replayAll.accepted);
            Assert.Single(replayAll.grants);
            Assert.Equal(AerospaceConstants.ActivityOrbitalPayloadCalibration, replayAll.grants[0].activityDefName);
            Assert.True(replayAll.grants[0].recordCreated);
            Assert.Equal(200.0, state.data, 9);
            Assert.Equal(2, state.records.Count);
        }

        [Fact]
        public void RebuildFromReceipts_IsStable_AndReplayStillDeduped()
        {
            var original = new LedgerState();
            EngineTest(original, AerospaceConstants.TestKindChemical, "stand:1");
            EngineTest(original, AerospaceConstants.TestKindElectric, "stand:2");
            Orbit(original, "launch:1");
            // 模拟读档：只保留收据，重新建索引
            var loaded = new LedgerState { receipts = original.receipts };
            ActivityLedgerCore.Rebuild(loaded);
            Assert.Equal(original.data, loaded.data, 9);
            Assert.Equal(original.successCounts.Count, loaded.successCounts.Count);
            Assert.Equal(original.records.Count, loaded.records.Count);
            Assert.Equal(original.consumedKeys.Count, loaded.consumedKeys.Count);
            Assert.True(loaded.HasRecord(AerospaceConstants.ActivityOrbitalInsertionDeployment));

            ActivitySettlement replay = Orbit(loaded, "launch:1");
            Assert.False(replay.accepted);
            Assert.True(replay.duplicate);
            Assert.Equal(original.data, loaded.data, 9);
        }

        [Fact]
        public void DebugEvents_GoToSeparateState_NeverFormal()
        {
            var formal = new LedgerState();
            var debug = new LedgerState();
            ActivitySettlement sim = ActivityLedgerCore.Settle(debug, TestDefs.Rules(), AllOpen,
                Evt(AerospaceConstants.EventEngineTestComplete, AerospaceConstants.MissionEngineTest, "debug-sim:1", "engine-test",
                    testKind: AerospaceConstants.TestKindChemical, debug: true));
            Assert.True(sim.accepted);
            Assert.Equal(60.0, debug.data, 9);
            Assert.Equal(0.0, formal.data);
            Assert.Empty(formal.receipts);
            Assert.True(debug.receipts.All(r => r.debug));
        }

        [Fact]
        public void NoRuleMatched_IsRejectedAndDoesNotTouchState()
        {
            var state = new LedgerState();
            ActivitySettlement s = ActivityLedgerCore.Settle(state, TestDefs.Rules(), AllOpen,
                Evt("UnknownEvent", AerospaceConstants.MissionOrbital, "x:1", "y"));
            Assert.False(s.accepted);
            Assert.Contains(s.rejections, r => r.code == "no-rule");
            Assert.Empty(state.consumedKeys);
        }
    }
}
