using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>阶段二 无图载人容纳 + 加注纯核：容量/拒绝条件/登舰路径；默认满/分阶段与载荷目标/实际燃料驱动性能/推荐值不自动应用/子模组规则拒绝。</summary>
    public sealed class CraftCrewFuelCoreTests
    {
        // ── 无图载人容纳 ─────────────────────────────────────────────────

        [Fact]
        public void CapacityAndBoardingPath_FollowCrewedCraftRules()
        {
            Assert.Equal(0, CrewContainmentRules.CapacityOf(0f));
            Assert.Equal(0, CrewContainmentRules.CapacityOf(-2f));
            Assert.Equal(0, CrewContainmentRules.CapacityOf(float.NaN));
            Assert.Equal(0, CrewContainmentRules.CapacityOf(0.5f));
            Assert.Equal(4, CrewContainmentRules.CapacityOf(4f));
            Assert.Equal(3, CrewContainmentRules.CapacityOf(3.9f));

            Assert.Equal(CrewBoardingPath.MaplessContainment, CrewContainmentRules.BoardingPath(false, 4f));
            Assert.Equal(CrewBoardingPath.IndependentMapBoarding, CrewContainmentRules.BoardingPath(true, 4f));
            Assert.Equal(CrewBoardingPath.None, CrewContainmentRules.BoardingPath(false, 0f));
            Assert.Equal(CrewBoardingPath.None, CrewContainmentRules.BoardingPath(true, 0f));
            Assert.Contains("运输舱式容纳", CrewContainmentRules.DescribeBoardingPath(false, 4f));
            Assert.Contains("本地 Map", CrewContainmentRules.DescribeBoardingPath(true, 4f));
        }

        [Fact]
        public void MaplessCrewedCanAdd_RejectsHasMap_NoCapacity_Full_CargoDisallowed_AndEmptyRemove()
        {
            Assert.True(CrewContainmentRules.EvaluateCraft(false, 4f).allowed);
            CrewContainmentDecision hasMap = CrewContainmentRules.EvaluateCraft(true, 4f);
            Assert.False(hasMap.allowed);
            Assert.Equal(CrewContainmentCodes.HasMap, hasMap.code);
            Assert.Contains("独立地图", hasMap.message);
            CrewContainmentDecision noCap = CrewContainmentRules.EvaluateCraft(false, 0f);
            Assert.False(noCap.allowed);
            Assert.Equal(CrewContainmentCodes.NoCrewCapacity, noCap.code);

            Assert.True(CrewContainmentRules.CanAdd(false, 4f, 3, 1, false).allowed);
            CrewContainmentDecision full = CrewContainmentRules.CanAdd(false, 4f, 4, 1, false);
            Assert.False(full.allowed);
            Assert.Equal(CrewContainmentCodes.Full, full.code);
            Assert.Contains("容量不足", full.message);
            Assert.Equal(4, full.capacity);

            Assert.True(CrewContainmentRules.CanAdd(false, 2f, 2, 0, true, allowCargo: true).allowed);
            CrewContainmentDecision cargoDenied = CrewContainmentRules.CanAdd(false, 2f, 0, 0, true, allowCargo: false);
            Assert.False(cargoDenied.allowed);
            Assert.Equal(CrewContainmentCodes.CargoNotAllowed, cargoDenied.code);
            Assert.Equal(CrewContainmentCodes.InvalidThing, CrewContainmentRules.CanAdd(false, 4f, 0, 0, false).code);
            Assert.Equal(CrewContainmentCodes.InvalidThing, CrewContainmentRules.CanAdd(false, 4f, -1, 1, false).code);

            CrewContainmentDecision empty = CrewContainmentRules.CanRemove(false, 4f, 0, 1);
            Assert.False(empty.allowed);
            Assert.Equal(CrewContainmentCodes.Empty, empty.code);
            CrewContainmentDecision tooMany = CrewContainmentRules.CanRemove(false, 4f, 1, 2);
            Assert.False(tooMany.allowed);
            Assert.Equal(CrewContainmentCodes.NotFound, tooMany.code);
            Assert.True(CrewContainmentRules.CanRemove(false, 4f, 2, 1).allowed);
        }

        [Fact]
        public void MissionBoarding_UsesRealMaplessContainer_NotNullForMappedCraft()
        {
            CrewContainmentDecision ok = CrewContainmentRules.EvaluateMissionBoarding(false, 4f, 2);
            Assert.True(ok.allowed);
            Assert.Contains("2 / 4", ok.message);
            CrewContainmentDecision over = CrewContainmentRules.EvaluateMissionBoarding(false, 4f, 5);
            Assert.False(over.allowed);
            CrewContainmentDecision mapped = CrewContainmentRules.EvaluateMissionBoarding(true, 4f, 2);
            Assert.False(mapped.allowed);
            Assert.Equal(CrewContainmentCodes.HasMap, mapped.code);
            CrewContainmentDecision uncrewed = CrewContainmentRules.EvaluateMissionBoarding(false, 0f, 0);
            Assert.False(uncrewed.allowed);
            Assert.Equal(CrewContainmentCodes.NoCrewCapacity, uncrewed.code);
        }

        // ── 加注纯核 ─────────────────────────────────────────────────────

        private static FuelCraftRecord SampleRecord()
        {
            var record = new FuelCraftRecord { craftId = 5 };
            record.tanks.Add(new FuelTankRecord { partId = "t1", partDefName = "TankA", propellantDefName = "Chem", stageId = 0, capacityKg = 1000f });
            record.tanks.Add(new FuelTankRecord { partId = "t2", partDefName = "TankB", propellantDefName = "Chem", stageId = 0, capacityKg = 1000f });
            record.tanks.Add(new FuelTankRecord { partId = "t3", partDefName = "TankC", propellantDefName = "Chem", stageId = 1, capacityKg = 500f });
            record.tanks.Add(new FuelTankRecord { partId = "payload", partDefName = "Cargo", propellantDefName = "Chem", stageId = -1, isPayload = true, capacityKg = 800f });
            return record;
        }

        [Fact]
        public void DefaultTargetIsFull_AndStagePayloadPartTargetsAreIndependent()
        {
            FuelCraftRecord record = SampleRecord();
            FuelSummary initial = FuelingRules.Summarize(record);
            Assert.Equal(3300f, initial.totalCapacityKg, 3);
            Assert.Equal(3300f, initial.totalTargetKg, 3);
            foreach (FuelTankRecord tank in record.tanks)
            {
                Assert.False(tank.targetOverridden);
                Assert.Equal(tank.capacityKg, FuelingRules.EffectiveTargetKg(tank), 3);
            }

            // 第 0 级合计 500 kg：按容量比例分给 t1/t2（各 250）。
            FuelingResult stage = FuelingRules.SetTarget(record, FuelTargetScope.Stage, 0, "", 500f);
            Assert.True(stage.success, stage.message);
            Assert.Equal(250f, FuelingRules.EffectiveTargetKg(record.FindTank(0, "t1")!), 2);
            Assert.Equal(250f, FuelingRules.EffectiveTargetKg(record.FindTank(0, "t2")!), 2);
            Assert.True(record.FindTank(0, "t1")!.targetOverridden);
            Assert.Equal(500f, FuelingRules.EffectiveTargetKg(record.FindTank(1, "t3")!), 2); // 未调整的级仍为满

            // 单独调整某个 Part（按 stageId/partId）；只影响该罐。
            FuelingResult part = FuelingRules.SetTarget(record, FuelTargetScope.Part, 0, "t1", 700f);
            Assert.True(part.success);
            Assert.Equal(700f, FuelingRules.EffectiveTargetKg(record.FindTank(0, "t1")!), 2);
            Assert.Equal(250f, FuelingRules.EffectiveTargetKg(record.FindTank(0, "t2")!), 2);

            // 载荷目标独立（isPayload）。
            FuelingResult payload = FuelingRules.SetTarget(record, FuelTargetScope.Payload, FuelingCore.Unstaged, "", 400f);
            Assert.True(payload.success);
            Assert.Equal(400f, FuelingRules.EffectiveTargetKg(record.FindTank(-1, "payload")!), 2);
            Assert.Equal(500f, FuelingRules.EffectiveTargetKg(record.FindTank(1, "t3")!), 2);

            // 目标超过范围容量 ⇒ 按满罐处理。
            Assert.True(FuelingRules.SetTarget(record, FuelTargetScope.Stage, 1, "", 99999f).success);
            Assert.False(record.FindTank(1, "t3")!.targetOverridden);
            Assert.Equal(500f, FuelingRules.EffectiveTargetKg(record.FindTank(1, "t3")!), 2);

            // 全部重置为满。
            FuelingRules.ResetTargetsToFull(record);
            Assert.Equal(3300f, FuelingRules.Summarize(record).totalTargetKg, 3);
            Assert.All(record.tanks, t => Assert.False(t.targetOverridden));
        }

        [Fact]
        public void SetTarget_RejectsNegative_AndMissingTank()
        {
            FuelCraftRecord record = SampleRecord();
            FuelingResult negative = FuelingRules.SetTarget(record, FuelTargetScope.All, FuelingCore.AllStages, "", -5f);
            Assert.False(negative.success);
            Assert.Equal(FuelingCodes.InvalidAmount, negative.code);
            FuelingResult missing = FuelingRules.SetTarget(record, FuelTargetScope.Part, FuelingCore.AllStages, "no-such-part", 10f);
            Assert.False(missing.success);
            Assert.Equal(FuelingCodes.NotFound, missing.code);
            Assert.Contains("没有匹配", missing.message);
        }

        [Fact]
        public void FillAndDrain_RespectTargetCapacity_AndActualFuelIsAuthoritative()
        {
            FuelCraftRecord record = SampleRecord();
            FuelTankRecord t1 = record.FindTank(0, "t1")!;
            // 默认目标满：加注到容量为止，不超容。
            Assert.Equal(600f, FuelingRules.Fill(t1, 600f), 3);
            Assert.Equal(600f, t1.actualKg, 3);
            Assert.Equal(400f, FuelingRules.Fill(t1, 9999f), 3);
            Assert.Equal(1000f, t1.actualKg, 3);
            Assert.Equal(0f, FuelingRules.Fill(t1, 100f), 3);

            // 降低目标后加注只到目标；已有实际值不倒退。
            FuelingRules.SetTarget(record, FuelTargetScope.Part, 0, "t1", 300f);
            Assert.Equal(300f, FuelingRules.EffectiveTargetKg(t1), 3);
            FuelTankRecord t2 = record.FindTank(0, "t2")!;
            FuelingRules.SetTarget(record, FuelTargetScope.Part, 0, "t2", 300f);
            Assert.Equal(300f, FuelingRules.Fill(t2, 1000f), 3);
            Assert.Equal(0f, FuelingRules.Fill(t2, 100f), 3);
            Assert.Equal(300f, t2.actualKg, 3);

            // 抽取按实际量截断。
            Assert.Equal(120f, FuelingRules.Drain(t2, 120f), 3);
            Assert.Equal(180f, t2.actualKg, 3);
            Assert.Equal(180f, FuelingRules.Drain(t2, 999f), 3);
            Assert.Equal(0f, FuelingRules.Drain(t2, 1f), 3);

            // 实际燃料总览不是容量：t1 仍 1000（实际高于新目标），t2 0，其余 0。
            FuelSummary summary = FuelingRules.Summarize(record);
            Assert.Equal(1000f, summary.totalActualKg, 3);
            Assert.Equal(3300f, summary.totalCapacityKg, 3);
            Assert.Equal(300f + 300f + 500f + 800f, summary.totalTargetKg, 2);
        }

        [Fact]
        public void ActualFuelDrivesPerformance_NotFullTankAssumption()
        {
            var tank = new FuelTankRecord { partId = "tank-1", partDefName = "TankA", propellantDefName = "Chem", stageId = 0, capacityKg = 1000f, actualKg = 400f };
            PerformanceContribution contribution = FuelingRules.BuildPerformanceContribution(tank);
            contribution.dryMassKg = 1000f;
            contribution.thrustNewtons = 10000f;
            contribution.massFlowKgPerSecond = 5f;
            contribution.exhaustVelocity = 2000f;
            FuelingRules.ApplyActualFuel(contribution, tank);

            Assert.Equal(400f, contribution.propellantMassKg, 3);
            Assert.Equal(1000f, contribution.propellantCapacityKg, 3);
            Assert.Contains(contribution.assumptions, a => a.Contains("实际"));

            CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(new[] { contribution });
            Assert.True(forecast.current.deltaVAvailable);
            Assert.Equal(1400f, forecast.current.totalMassKg, 3);
            Assert.Equal(400f, forecast.current.propellantMassKg, 3);
            double expectedActual = 2000.0 * Math.Log(1400.0 / 1000.0);
            Assert.InRange(forecast.current.deltaV, expectedActual - 0.05, expectedActual + 0.05);

            // 对照：同一储罐按满罐 1000 kg 时 Δv 更高；实际燃料下降应真实拉低性能。
            var fullTank = tank.Clone();
            fullTank.actualKg = 1000f;
            PerformanceContribution fullContribution = FuelingRules.BuildPerformanceContribution(fullTank);
            fullContribution.dryMassKg = 1000f; fullContribution.thrustNewtons = 10000f; fullContribution.massFlowKgPerSecond = 5f; fullContribution.exhaustVelocity = 2000f;
            FuelingRules.ApplyActualFuel(fullContribution, fullTank);
            CraftPerformanceForecast fullForecast = PerformanceForecastBuilder.Build(new[] { fullContribution });
            Assert.True(fullForecast.current.deltaV > forecast.current.deltaV);
            Assert.Equal(2000f, fullForecast.current.totalMassKg, 3);

            FuelPerformanceInput input = FuelingRules.ComputePerformanceInput(new FuelCraftRecord { craftId = 9, tanks = { tank } });
            Assert.True(input.hasTanks);
            Assert.Equal(400f, input.totalActualKg, 3);
            Assert.Equal(1000f, input.totalCapacityKg, 3);
            Assert.Equal(400f, input.tanks[0].actualKg, 3);
        }

        [Fact]
        public void ApplyActualFuel_ClampsActualToCapacity_AndIsNoOpOnNull()
        {
            var tank = new FuelTankRecord { capacityKg = 100f, actualKg = 500f };
            var contribution = new PerformanceContribution { label = "Tank", propellantCapacityKg = 100f, propellantMassKg = 100f };
            FuelingRules.ApplyActualFuel(contribution, tank);
            Assert.Equal(100f, contribution.propellantMassKg, 3);
            FuelingRules.ApplyActualFuel(null, tank);
            FuelingRules.ApplyActualFuel(contribution, null);
            Assert.Equal(100f, contribution.propellantMassKg, 3);
        }

        private sealed class RefuelCapabilityRule : ICraftFuelingRule
        {
            public string Id => "test.refuel-cap";
            public int Calls;
            public FuelingRuleDecision Evaluate(FuelingRuleContext context)
            {
                Calls++;
                if ((context.craftCapabilities & CraftCapabilities.Refuel) == CraftCapabilities.None)
                    return FuelingRuleDecision.Reject(FuelingCodes.RuleRejected, $"#{context.craftId} 缺少加注设备能力（Refuel）。");
                return FuelingRuleDecision.Allow();
            }
        }

        [Fact]
        public void SubmoduleFuelingRules_AreEvaluated_CanRejectWithReasons_AndExceptionsAreIsolated()
        {
            var rule = new RefuelCapabilityRule();
            try
            {
                Assert.True(CraftFuelingRegistry.RegisterRule(rule, out string error), error);
                var ctx = new FuelingRuleContext
                {
                    craftId = 3, operation = FuelingOperation.FillToTarget,
                    craftCapabilities = CraftCapabilities.None,
                    tank = new FuelTankRecord { partId = "t1", capacityKg = 100f, actualKg = 0f }, requestedKg = 100f
                };
                FuelingRuleDecision denied = FuelingRules.EvaluateRules(ctx);
                Assert.False(denied.allowed);
                Assert.Contains("缺少加注设备能力", denied.message);
                Assert.Contains("test.refuel-cap", denied.message);
                Assert.Equal(1, rule.Calls);

                ctx.craftCapabilities = CraftCapabilities.Refuel;
                FuelingRuleDecision allowed = FuelingRules.EvaluateRules(ctx);
                Assert.True(allowed.allowed, allowed.message);
                Assert.Equal(2, rule.Calls);

                string throwId = "test.throw-" + Guid.NewGuid().ToString("N");
                Assert.True(CraftFuelingRegistry.RegisterRule(new ThrowRule(throwId), out _));
                FuelingRuleDecision thrown = FuelingRules.EvaluateRules(ctx);
                Assert.False(thrown.allowed);
                Assert.Equal(FuelingCodes.RuleException, thrown.code);
                Assert.Contains("已隔离", thrown.message);
                CraftFuelingRegistry.UnregisterRule(throwId);

                CraftFuelingRegistry.UnregisterRule("test.refuel-cap");
                FuelingRuleDecision noRules = FuelingRules.EvaluateRules(ctx);
                Assert.True(noRules.allowed);
                Assert.Contains("未注册加注规则", noRules.message);
            }
            finally
            {
                CraftFuelingRegistry.ClearRules();
                CraftFuelingRegistry.Clear();
            }
        }

        private sealed class ThrowRule : ICraftFuelingRule
        {
            public string Id { get; }
            public ThrowRule(string id) { Id = id; }
            public FuelingRuleDecision Evaluate(FuelingRuleContext context) => throw new InvalidOperationException("fuel rule boom");
        }

        private sealed class FixedRecommendationProvider : IRecommendedFuelProvider
        {
            public string Id => "test.rec-provider";
            public int Calls;
            public FuelRecommendation? Recommend(FuelRecommendationContext context)
            {
                Calls++;
                return new FuelRecommendation
                {
                    totalKg = 123f,
                    reason = "按任务预算建议 123 kg",
                    entries = { new FuelRecommendationEntry { stageId = 0, partId = "t1", targetKg = 123f } }
                };
            }
        }

        [Fact]
        public void RecommendationProvider_IsReadOnly_NeverAutoApplied_AndExceptionsAreIsolated()
        {
            FuelCraftRecord record = SampleRecord();
            record.FindTank(0, "t1")!.actualKg = 100f;
            FuelingRules.SetTarget(record, FuelTargetScope.Part, 0, "t1", 700f);
            string before = string.Join("|", record.tanks.Select(t => $"{t.partId}:{t.actualKg}:{t.targetOverridden}:{t.targetKg}"));
            var provider = new FixedRecommendationProvider();
            try
            {
                Assert.True(CraftFuelingRegistry.RegisterRecommendedFuelProvider(provider, out string error), error);
                var notes = new List<string>();
                List<FuelRecommendation> recommendations = FuelingRules.CollectRecommendations(record, null, notes);
                Assert.Single(recommendations);
                Assert.Equal("test.rec-provider", recommendations[0].providerId);
                Assert.Equal(123f, recommendations[0].totalKg, 3);
                Assert.Contains("建议", recommendations[0].reason);
                Assert.Equal(123f, recommendations[0].entries[0].targetKg);
                Assert.Equal(1, provider.Calls);

                // 推荐值只读：账本实际/目标完全没变，不会自动加注或自动改目标。
                string after = string.Join("|", record.tanks.Select(t => $"{t.partId}:{t.actualKg}:{t.targetOverridden}:{t.targetKg}"));
                Assert.Equal(before, after);
                Assert.Equal(100f, record.FindTank(0, "t1")!.actualKg, 3);
                Assert.Equal(700f, FuelingRules.EffectiveTargetKg(record.FindTank(0, "t1")!), 3);
                Assert.Equal(0f, record.FindTank(0, "t2")!.actualKg, 3);

                // 提供者拿到的是副本：改快照也不影响账本。
                var mutating = new MutatingProvider();
                CraftFuelingRegistry.UnregisterRecommendedFuelProvider("test.rec-provider");
                Assert.True(CraftFuelingRegistry.RegisterRecommendedFuelProvider(mutating, out _));
                FuelingRules.CollectRecommendations(record, null, notes);
                Assert.Equal(before, string.Join("|", record.tanks.Select(t => $"{t.partId}:{t.actualKg}:{t.targetOverridden}:{t.targetKg}")));
                CraftFuelingRegistry.UnregisterRecommendedFuelProvider(mutating.Id);

                var throwProvider = new ThrowingProvider();
                Assert.True(CraftFuelingRegistry.RegisterRecommendedFuelProvider(throwProvider, out _));
                List<FuelRecommendation> afterThrow = FuelingRules.CollectRecommendations(record, null, notes);
                Assert.Empty(afterThrow);
                Assert.Contains(notes, n => n.Contains("已隔离"));
                Assert.Equal(before, string.Join("|", record.tanks.Select(t => $"{t.partId}:{t.actualKg}:{t.targetOverridden}:{t.targetKg}")));
            }
            finally
            {
                CraftFuelingRegistry.ClearRecommendedFuelProviders();
                CraftFuelingRegistry.Clear();
            }
        }

        private sealed class MutatingProvider : IRecommendedFuelProvider
        {
            public string Id => "test.mutating";
            public FuelRecommendation? Recommend(FuelRecommendationContext context)
            {
                foreach (FuelTankRecord t in context.tanks) { t.actualKg = 0f; t.targetOverridden = false; }
                return new FuelRecommendation { totalKg = 5f, reason = "试图改快照" };
            }
        }

        private sealed class ThrowingProvider : IRecommendedFuelProvider
        {
            public string Id => "test.throwing";
            public FuelRecommendation? Recommend(FuelRecommendationContext context) => throw new InvalidOperationException("rec boom");
        }
    }
}
