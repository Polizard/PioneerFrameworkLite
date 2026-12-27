#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 工作项 E 的运行时适配层测试：不启动游戏、不创建 Map，只测 CraftPerformanceSourceBuilder 的
    /// 计划组装/键约定、可注入 facts 的贡献构建、已装 Part 替换设计、cancelled 排除、满罐假设、
    /// CraftPerformanceRegistry 扩展点与 ShipPartDef.presets 功率读取。
    /// 真实地图归属扫描（Blueprint_Build/Frame/Building/CompPropellantTank 存量）需游戏内人工验证，见交付说明。
    /// </summary>
    public sealed class ShipPerformanceTests
    {
        private sealed class FakeFacts : ICraftPerformanceFactProvider
        {
            public readonly Dictionary<string, CraftPerformanceBuildingFacts> Buildings = new(StringComparer.Ordinal);
            public readonly Dictionary<string, CraftPerformancePartFacts> Parts = new(StringComparer.Ordinal);

            public FakeFacts Building(string defName, string stuffDefName, CraftPerformanceBuildingFacts facts)
            {
                Buildings[defName + "|" + stuffDefName] = facts;
                return this;
            }

            public FakeFacts Part(string defName, CraftPerformancePartFacts facts)
            {
                Parts[defName] = facts;
                return this;
            }

            public bool TryReadBuilding(string defName, string stuffDefName, out CraftPerformanceBuildingFacts facts)
            {
                if (Buildings.TryGetValue((defName ?? "") + "|" + (stuffDefName ?? ""), out CraftPerformanceBuildingFacts? found))
                {
                    facts = found;
                    return true;
                }
                facts = new CraftPerformanceBuildingFacts();
                return false;
            }

            public bool TryReadPart(string defName, out CraftPerformancePartFacts facts)
            {
                if (Parts.TryGetValue(defName ?? "", out CraftPerformancePartFacts? found))
                {
                    facts = found;
                    return true;
                }
                facts = new CraftPerformancePartFacts();
                return false;
            }
        }

        private static CraftPerformanceCandidate MapBuilding(string defName, string stuff, int x, int z,
            PerformanceSourceKind kind, float actualPropellantKg = -1f, string? label = null)
            => new()
            {
                kind = kind,
                defName = defName,
                stuffDefName = stuff,
                label = label ?? (defName + "标签"),
                posX = x,
                posZ = z,
                thingId = 1000 + x * 31 + z,
                actualPropellantKg = actualPropellantKg
            };

        private static PartPlacement Placement(string instanceId, string defName, bool cancelled = false)
            => new() { instanceId = instanceId, defName = defName, cancelled = cancelled };

        [Fact]
        public void PlanKeysSeparateBuildingsFromExternalParts()
        {
            Assert.Equal("Wall@3,4", CraftPerformancePlanKeys.ForBuilding("Wall", 3, 4));
            Assert.Equal("Wall@-2,-7", CraftPerformancePlanKeys.ForBuilding("Wall", -2, -7));
            Assert.Equal("part:reactor-1", CraftPerformancePlanKeys.ForExternalPart("reactor-1"));
            Assert.NotEqual(CraftPerformancePlanKeys.ForBuilding("Wall", 3, 4), CraftPerformancePlanKeys.ForExternalPart("Wall@3,4"));
        }

        [Fact]
        public void BuildCandidatesPutsBlueprintFrameAndActualOnTheSamePlanKeyAndForecastCountsOnce()
        {
            var facts = new FakeFacts()
                .Building("Wall", "Steel", new CraftPerformanceBuildingFacts { label = "钢墙", dryMassKg = 100f, powerDrawWatts = 50f, crewCapacity = 2f })
                .Building("Lamp", "", new CraftPerformanceBuildingFacts { label = "灯", dryMassKg = 10f, powerDrawWatts = 20f });
            var mapCandidates = new List<CraftPerformanceCandidate>
            {
                MapBuilding("Wall", "Steel", 3, 4, PerformanceSourceKind.Blueprint, label: ""),
                MapBuilding("Wall", "Steel", 3, 4, PerformanceSourceKind.Frame, label: ""),
                MapBuilding("Wall", "Steel", 3, 4, PerformanceSourceKind.InstalledBuilding, label: ""),
                MapBuilding("Lamp", "", 5, 5, PerformanceSourceKind.Blueprint, label: "")
            };

            List<CraftPerformanceCandidate> candidates = CraftPerformanceSourceBuilder.BuildCandidates(mapCandidates, null, null);
            Assert.Equal(4, candidates.Count);
            Assert.Equal(3, candidates.Count(c => c.planKey == "Wall@3,4"));
            Assert.Equal(1, candidates.Count(c => c.planKey == "Lamp@5,5"));
            Assert.Contains(candidates, c => c.kind == PerformanceSourceKind.InstalledBuilding && c.stuffDefName == "Steel");

            List<PerformanceContribution> contributions = CraftPerformanceSourceBuilder.BuildContributions(candidates, facts);
            CraftPerformanceForecast forecast = CraftPerformanceService.BuildForecast(contributions);

            // 三态同键：current 只含实物墙，projected 的墙只计一次（100），另加蓝图灯 10。
            Assert.True(forecast.current.available);
            Assert.Equal(100f, forecast.current.dryMassKg);
            Assert.Equal(50f, forecast.current.powerDrawWatts);
            Assert.Equal(1, forecast.current.countedSources);
            Assert.True(forecast.projected.available);
            Assert.Equal(110f, forecast.projected.dryMassKg);
            Assert.Equal(70f, forecast.projected.powerDrawWatts);
            Assert.Equal(2, forecast.projected.countedSources);
            Assert.Equal(2, forecast.suppressed.Count);
            Assert.All(forecast.suppressed, c => Assert.Equal("Wall@3,4", c.planKey));
            Assert.Contains(forecast.selected, c => c.planKey == "Wall@3,4" && c.kind == PerformanceSourceKind.InstalledBuilding && c.label == "钢墙");
            Assert.Contains(forecast.selected, c => c.planKey == "Lamp@5,5" && c.kind == PerformanceSourceKind.Blueprint);
        }

        [Fact]
        public void InstalledPartsReplaceDesignEntriesAndCancelledDesignPartsAreExcluded()
        {
            var design = new CraftDesign
            {
                designId = "design-1",
                name = "测试船",
                kind = CraftKind.Ship,
                hull = new CraftHullSpec { instanceId = "hull", bounds = new System.Numerics.Vector3(10f, 4f, 10f) }
            };
            design.parts.Add(Placement("thruster", "Thruster"));
            design.parts.Add(Placement("cancelled-tank", "Tank", cancelled: true));
            design.parts.Add(Placement("planned-tank", "Tank"));
            design.parts.Add(Placement("radiator", "Radiator"));
            var installed = new List<PartPlacement>
            {
                Placement("thruster", "Thruster"), // 已安装：应替换设计里的同名 instanceId
                Placement("docked-extra", "Radiator")
            };
            List<string> notes = new();
            List<CraftPerformanceCandidate> candidates = CraftPerformanceSourceBuilder.BuildCandidates(null, installed, design, notes);

            Assert.DoesNotContain(candidates, c => c.instanceId == "cancelled-tank");
            Assert.Contains(candidates, c => c.instanceId == "thruster" && c.kind == PerformanceSourceKind.InstalledPart);
            Assert.DoesNotContain(candidates, c => c.instanceId == "thruster" && c.kind == PerformanceSourceKind.PlannedExternalPart);
            Assert.Contains(candidates, c => c.instanceId == "planned-tank" && c.kind == PerformanceSourceKind.PlannedExternalPart);
            Assert.Contains(candidates, c => c.instanceId == "docked-extra" && c.kind == PerformanceSourceKind.InstalledPart);
            Assert.Contains(candidates, c => c.instanceId == "radiator" && c.kind == PerformanceSourceKind.PlannedExternalPart);
            Assert.Equal(4, candidates.Count);
            Assert.All(candidates.Where(c => c.kind == PerformanceSourceKind.InstalledPart || c.kind == PerformanceSourceKind.PlannedExternalPart),
                c => Assert.Equal("part:" + c.instanceId, c.planKey));
            Assert.Contains(notes, n => n.Contains("已取消"));
            Assert.Contains(notes, n => n.Contains("已安装"));

            var facts = new FakeFacts()
                .Part("Thruster", new CraftPerformancePartFacts { label = "推力器", dryMassKg = 500f, thrustNewtons = 5000f, massFlowKgPerSecond = 1f, exhaustVelocity = 5000f })
                .Part("Tank", new CraftPerformancePartFacts { label = "储罐", dryMassKg = 200f, tankCapacityKg = 1000f })
                .Part("Radiator", new CraftPerformancePartFacts { label = "散热器", dryMassKg = 60f, powerDrawWatts = 40f });
            List<PerformanceContribution> contributions = CraftPerformanceSourceBuilder.BuildContributions(candidates, facts);
            CraftPerformanceForecast forecast = CraftPerformanceService.BuildForecast(contributions);

            // 已安装：推力器 500 + 已装散热器（docked-extra）60；设计中的散热器还没装，不计 current。
            Assert.Equal(560f, forecast.current.dryMassKg);
            Assert.Equal(2, forecast.current.countedSources);
            // 预计：已装推力器 500 + 已装散热器 60 + 计划罐 200（满罐 1000）+ 计划散热器 60（设计里的同名散热器）。
            Assert.Equal(820f, forecast.projected.dryMassKg);
            Assert.Equal(1000f, forecast.projected.propellantMassKg);
            Assert.Equal(1820f, forecast.projected.totalMassKg);
            Assert.Equal(4, forecast.projected.countedSources);
            Assert.Equal(5000f, forecast.projected.thrustNewtons);
            Assert.True(forecast.projected.deltaVAvailable);
            Assert.Equal(5000f * MathF.Log(1820f / 820f), forecast.projected.deltaV, 1);
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("满罐容量"));
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("输入不完整"));

            // 取消/移除安装项后的回落：去掉了坦克与散热器后，已装只有推力器；设计里只剩已装推力器（替换）与取消项。
            CraftDesign reduced = design.Clone();
            reduced.parts.RemoveAll(p => p.instanceId != "thruster" && p.instanceId != "cancelled-tank");
            List<CraftPerformanceCandidate> reducedCandidates = CraftPerformanceSourceBuilder.BuildCandidates(null, new[] { Placement("thruster", "Thruster") }, reduced);
            CraftPerformanceForecast reducedForecast = CraftPerformanceService.BuildForecast(
                CraftPerformanceSourceBuilder.BuildContributions(reducedCandidates, facts));
            Assert.Single(reducedCandidates);
            Assert.Equal(500f, reducedForecast.current.dryMassKg);
            Assert.Equal(500f, reducedForecast.projected.dryMassKg);
            Assert.Equal(0f, reducedForecast.projected.propellantMassKg);
            Assert.False(reducedForecast.projected.deltaVAvailable);
        }

        [Fact]
        public void MissingFactsProduceBlockersInsteadOfGuessedNumbers()
        {
            var facts = new FakeFacts()
                .Part("Known", new CraftPerformancePartFacts { label = "已知件", dryMassKg = 100f });
            var candidates = new List<CraftPerformanceCandidate>
            {
                new() { kind = PerformanceSourceKind.PlannedExternalPart, instanceId = "known", defName = "Known", planKey = "part:known" },
                new() { kind = PerformanceSourceKind.PlannedExternalPart, instanceId = "ghost", defName = "MissingPart", planKey = "part:ghost" },
                MapBuilding("MissingBuilding", "Steel", 1, 1, PerformanceSourceKind.Blueprint)
            };
            var notes = new List<string>();
            List<PerformanceContribution> contributions = CraftPerformanceSourceBuilder.BuildContributions(candidates, facts, notes);
            CraftPerformanceForecast forecast = CraftPerformanceService.BuildForecast(contributions);

            Assert.Equal(3, contributions.Count);
            PerformanceContribution ghost = contributions.First(c => c.planKey == "part:ghost");
            Assert.True(ghost.incomplete);
            Assert.Contains(ghost.blockers, b => b.Contains("MissingPart"));
            PerformanceContribution missingBuilding = contributions.First(c => c.planKey == "MissingBuilding@1,1");
            Assert.True(missingBuilding.incomplete);
            Assert.Contains(missingBuilding.blockers, b => b.Contains("MissingBuilding"));
            // 已知件仍计入；缺失项以 blocker 暴露，不伪造质量。
            Assert.True(forecast.projected.available);
            Assert.Equal(100f, forecast.projected.dryMassKg);
            Assert.Equal(3, forecast.projected.countedSources);
            Assert.Contains(forecast.projected.blockers, b => b.Contains("MissingPart"));
            Assert.Contains(forecast.projected.blockers, b => b.Contains("MissingBuilding"));
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("输入不完整"));
            Assert.Equal(2, notes.Count(n => n.Contains("未计入") || n.Contains("找不到")));
        }

        [Fact]
        public void ExternalPartTanksUseFullCapacityAssumptionsForInstalledAndPlannedParts()
        {
            var facts = new FakeFacts()
                .Part("Thruster", new CraftPerformancePartFacts { label = "推力器", dryMassKg = 500f, thrustNewtons = 1000f, massFlowKgPerSecond = 1f, exhaustVelocity = 1000f })
                .Part("Tank", new CraftPerformancePartFacts { label = "储罐", dryMassKg = 200f, tankCapacityKg = 1000f })
                .Part("ThrustOnly", new CraftPerformancePartFacts { label = "只有推力", dryMassKg = 100f, thrustNewtons = 500f });
            var installed = new List<PartPlacement> { Placement("t1", "Tank"), Placement("e1", "Thruster") };
            var design = new CraftDesign
            {
                designId = "d2",
                parts = { Placement("t2", "Tank"), Placement("weird", "ThrustOnly") }
            };
            List<CraftPerformanceCandidate> candidates = CraftPerformanceSourceBuilder.BuildCandidates(null, installed, design);
            List<PerformanceContribution> contributions = CraftPerformanceSourceBuilder.BuildContributions(candidates, facts);
            CraftPerformanceForecast forecast = CraftPerformanceService.BuildForecast(contributions);

            PerformanceContribution installedTank = contributions.First(c => c.planKey == "part:t1");
            PerformanceContribution plannedTank = contributions.First(c => c.planKey == "part:t2");
            Assert.True(installedTank.incomplete);
            Assert.True(plannedTank.incomplete);
            Assert.Equal(1000f, installedTank.propellantMassKg);
            Assert.Equal(1000f, plannedTank.propellantMassKg);
            Assert.Contains(installedTank.assumptions, a => a.Contains("已安装") && a.Contains("满罐容量"));
            Assert.Contains(plannedTank.assumptions, a => a.Contains("尚未安装") && a.Contains("满罐容量"));
            Assert.Contains(installedTank.assumptions, a => a.Contains("实际加注以船内储罐为准"));

            // 当前：只含已安装的推力器 500 + 已装罐 200 = 700 干重；已装罐满罐假设 1000 推进剂；总计 1700。
            Assert.Equal(700f, forecast.current.dryMassKg);
            Assert.Equal(1000f, forecast.current.propellantMassKg);
            Assert.Equal(1700f, forecast.current.totalMassKg);
            Assert.Equal(2, forecast.current.countedSources);
            Assert.True(forecast.current.deltaVAvailable);
            Assert.Equal(1000f * MathF.Log(1700f / 700f), forecast.current.deltaV, 1);
            // 预计：推力器 500 + 已装罐 200 + 计划罐 200 + 纯推力件 100 = 1000 干重；两罐各 1000 推进剂；总计 3000。
            Assert.Equal(2000f, forecast.projected.propellantMassKg);
            Assert.Equal(3000f, forecast.projected.totalMassKg);
            // 纯推力件缺喷速/流率：不能被当成正常引擎算 Δv（core 用总推力/总流率，会偏高 ⇒ 明确 blocker 标出）。
            PerformanceContribution thrustOnly = contributions.First(c => c.planKey == "part:weird");
            Assert.True(thrustOnly.incomplete);
            Assert.Contains(thrustOnly.blockers, b => b.Contains("只提供推力"));
            Assert.Contains(forecast.projected.blockers, b => b.Contains("只提供推力"));
            // 预计列同时含正常引擎与纯推力件：core 会按总推力/总流率给出偏高 Δv；服务层必须改判为不可算并说明原因。
            Assert.False(forecast.projected.deltaVAvailable);
            Assert.Equal(0f, forecast.projected.deltaV);
            Assert.Contains("缺喷速/质量流率", forecast.projected.deltaVAssumption);
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("Δv 暂不可算"));
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("输入不完整"));
        }

        [Fact]
        public void ActualTankReadsStoredMassWhileBlueprintAndFrameUseFullCapacity()
        {
            var facts = new FakeFacts()
                .Building("Tank", "Steel", new CraftPerformanceBuildingFacts { label = "钢储罐", dryMassKg = 200f, propellantCapacityKg = 1000f })
                .Building("Engine", "Steel", new CraftPerformanceBuildingFacts { label = "钢引擎", dryMassKg = 500f, thrustNewtons = 1000f, massFlowKgPerSecond = 1f, exhaustVelocity = 1000f });
            var candidates = new List<CraftPerformanceCandidate>
            {
                MapBuilding("Tank", "Steel", 1, 1, PerformanceSourceKind.InstalledBuilding, actualPropellantKg: 300f),
                MapBuilding("Tank", "Steel", 1, 1, PerformanceSourceKind.Blueprint),
                MapBuilding("Tank", "Steel", 1, 1, PerformanceSourceKind.Frame),
                MapBuilding("Engine", "Steel", 2, 2, PerformanceSourceKind.InstalledBuilding)
            };
            List<CraftPerformanceCandidate> resolved = CraftPerformanceSourceBuilder.BuildCandidates(candidates, null, null);
            List<PerformanceContribution> contributions = CraftPerformanceSourceBuilder.BuildContributions(resolved, facts);
            CraftPerformanceForecast forecast = CraftPerformanceService.BuildForecast(contributions);

            // 当前：已建成储罐只算实际存量 300 kg（不是容量 1000），蓝图/框架不进 current。
            Assert.Equal(700f, forecast.current.dryMassKg); // 储罐 200 + 引擎 500
            Assert.Equal(300f, forecast.current.propellantMassKg);
            Assert.Equal(1000f, forecast.current.totalMassKg);
            Assert.Equal(2, forecast.current.countedSources);
            Assert.True(forecast.current.deltaVAvailable);
            Assert.Equal(1000f * MathF.Log(1000f / 700f), forecast.current.deltaV, 1);
            // 预计：同一 planKey 取最确定项 = 已建成储罐 300 kg；另有蓝图/框架被替换，不按满罐叠加。
            Assert.Equal(700f, forecast.projected.dryMassKg);
            Assert.Equal(300f, forecast.projected.propellantMassKg);
            Assert.Equal(1000f, forecast.projected.totalMassKg);
            Assert.Equal(2, forecast.projected.countedSources);
            Assert.Equal(2, forecast.suppressed.Count);
            Assert.DoesNotContain(forecast.projected.assumptions, a => a.Contains("满罐容量"));
            // 已建成储罐未读到存量时，不能退回容量冒充：写 blocker 并按 0 计。
            var unknownCandidate = new List<CraftPerformanceCandidate>
            {
                MapBuilding("Tank", "Steel", 4, 4, PerformanceSourceKind.InstalledBuilding, actualPropellantKg: -1f)
            };
            PerformanceContribution unknown = CraftPerformanceSourceBuilder.BuildContributions(
                CraftPerformanceSourceBuilder.BuildCandidates(unknownCandidate, null, null), facts).Single();
            Assert.True(unknown.incomplete);
            Assert.Equal(0f, unknown.propellantMassKg);
            Assert.Contains(unknown.blockers, b => b.Contains("未读到实际存量"));
        }

        [Fact]
        public void BlueprintAndFrameWithoutActualStillAssumeFullTankAndMarkIncomplete()
        {
            var facts = new FakeFacts()
                .Building("Tank", "Steel", new CraftPerformanceBuildingFacts { label = "钢储罐", dryMassKg = 200f, propellantCapacityKg = 1000f });
            var candidates = new List<CraftPerformanceCandidate>
            {
                MapBuilding("Tank", "Steel", 1, 1, PerformanceSourceKind.Blueprint),
                MapBuilding("Tank", "Steel", 1, 1, PerformanceSourceKind.Frame)
            };
            List<PerformanceContribution> contributions = CraftPerformanceSourceBuilder.BuildContributions(
                CraftPerformanceSourceBuilder.BuildCandidates(candidates, null, null), facts);
            CraftPerformanceForecast forecast = CraftPerformanceService.BuildForecast(contributions);
            Assert.False(forecast.current.available);
            Assert.Equal(1, forecast.projected.countedSources);
            Assert.Equal(200f, forecast.projected.dryMassKg);
            Assert.Equal(1000f, forecast.projected.propellantMassKg);
            Assert.Equal(1200f, forecast.projected.totalMassKg);
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("满罐容量"));
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("输入不完整"));
            Assert.False(forecast.projected.deltaVAvailable);
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("缺少推进喷速/推力输入"));
        }

        [Fact]
        public void RegistryExtensionsAndProvidersApplyThroughBuildForecastAndProviderFaultsAreIsolated()
        {
            CraftPerformanceRegistry.Clear();
            try
            {
                int providerCalls = 0;
                int extensionCalls = 0;
                CraftPerformanceRegistry.RegisterExtension("derived", (snapshot, contributions) =>
                {
                    extensionCalls++;
                    snapshot.extraMetrics["derived"] = contributions.Count * 10.0;
                    // 依赖 order 10 的扩展先写入的 order，用于验证扩展按 order 顺序执行。
                    snapshot.extraMetrics["order"] = snapshot.extraMetrics.TryGetValue("order", out double o) ? o * 10 + 2 : -1;
                }, order: 20);
                CraftPerformanceRegistry.RegisterExtension("order-first", (snapshot, contributions) =>
                {
                    snapshot.extraMetrics["order"] = snapshot.extraMetrics.TryGetValue("order", out double v) ? v * 10 + 1 : 1;
                }, order: 10);
                CraftPerformanceRegistry.RegisterProvider("test-provider", (context, contributions) =>
                {
                    providerCalls++;
                    Assert.NotNull(context);
                    Assert.NotNull(context.candidates);
                    contributions.Add(new PerformanceContribution
                    {
                        planKey = "provider:test:radiator",
                        sourceId = "provider:test:radiator",
                        kind = PerformanceSourceKind.InstalledPart,
                        label = "提供者散热器",
                        dryMassKg = 50f,
                        extra = { ["heat"] = 7.5 }
                    });
                });
                CraftPerformanceRegistry.RegisterProvider("broken-provider", (context, contributions) =>
                    throw new InvalidOperationException("模拟子模组提供者异常"));

                var actual = new PerformanceContribution
                {
                    planKey = "part:engine",
                    sourceId = "part:engine",
                    kind = PerformanceSourceKind.InstalledPart,
                    label = "发动机",
                    dryMassKg = 100f,
                    extra = { ["heat"] = 2.5 }
                };
                var notes = new List<string>();
                var contributions = new List<PerformanceContribution> { actual };
                CraftPerformanceRegistry.CollectProviderContributions(
                    new CraftPerformanceContext { candidates = Array.Empty<CraftPerformanceCandidate>() }, contributions, notes);
                Assert.Equal(1, providerCalls);
                Assert.Equal(2, contributions.Count);
                Assert.Contains(notes, n => n.Contains("broken-provider") && n.Contains("已跳过"));

                CraftPerformanceForecast forecast = CraftPerformanceService.BuildForecast(contributions);
                // derived 扩展在当前/预计两个快照各调用一次（order-first 扩展不计数）；当前只含两个 InstalledPart。
                Assert.Equal(2, extensionCalls);
                Assert.Equal(150f, forecast.current.dryMassKg);
                Assert.Equal(150f, forecast.projected.dryMassKg);
                Assert.Equal(10.0, forecast.current.extraMetrics["heat"]); // 2.5 + 7.5
                Assert.Equal(20.0, forecast.current.extraMetrics["derived"]); // 2 contributions * 10
                Assert.Equal(20.0, forecast.projected.extraMetrics["derived"]);
                Assert.Equal(12.0, forecast.current.extraMetrics["order"]); // order 10 先写 1，order 20 再算 1*10+2

                // 注册表顺序：order 10 在 order 20 之前；extraExtensions 追加在注册表之后。
                var extraOrder = new List<string>();
                PerformanceExtension extra = (snapshot, contributions2) => extraOrder.Add("extra");
                IReadOnlyList<PerformanceExtension> resolved = CraftPerformanceRegistry.ResolveExtensions(new[] { extra });
                Assert.Equal(3, resolved.Count);
                resolved[2](new PerformanceSnapshot(), Array.Empty<PerformanceContribution>());
                Assert.Single(extraOrder);
                Assert.Equal("extra", extraOrder[0]);

                Assert.True(CraftPerformanceRegistry.UnregisterExtension("derived"));
                Assert.False(CraftPerformanceRegistry.UnregisterExtension("derived"));
                Assert.True(CraftPerformanceRegistry.UnregisterProvider("test-provider"));
                Assert.False(CraftPerformanceRegistry.UnregisterProvider("test-provider"));
                string autoId = CraftPerformanceRegistry.RegisterExtension((snapshot, contributions2) => snapshot.extraMetrics["auto"] = 1);
                Assert.Contains("auto-performance-extension-", autoId);
                Assert.Contains(CraftPerformanceRegistry.Extensions, e => e != null);
                // 扩展抛异常只记录，不打断预测；异常扩展的指标不写入。
                CraftPerformanceRegistry.RegisterExtension("throws", (snapshot, contributions2) => throw new InvalidOperationException("模拟扩展异常"));
                CraftPerformanceForecast afterFault = CraftPerformanceService.BuildForecast(new[] { actual });
                Assert.True(afterFault.projected.available);
                Assert.False(afterFault.current.extraMetrics.ContainsKey("derived"));
                Assert.Equal(1.0, afterFault.current.extraMetrics["auto"]);
            }
            finally
            {
                CraftPerformanceRegistry.Clear();
            }
        }

        [Fact]
        public void PresetPowerReadsReactorGenerationAndAllDrawChannels()
        {
            var def = new ShipPartDef
            {
                defName = "TestPart_Presets",
                label = "预设件",
                presets = new List<PartComponentPreset>
                {
                    new()
                    {
                        typeId = "ReactorComponentData",
                        parameters =
                        {
                            new PartComponentPresetParam { key = "powerGenWatts", value = "120000" },
                            new PartComponentPresetParam { key = "heatProductionWatts", value = "240000" }
                        }
                    },
                    new()
                    {
                        typeId = "WeaponMountComponentData",
                        parameters =
                        {
                            new PartComponentPresetParam { key = "powerDrawWatts", value = "50000" },
                            new PartComponentPresetParam { key = "heatProductionWatts", value = "60000" }
                        }
                    },
                    new()
                    {
                        typeId = "EngineComponentData",
                        parameters =
                        {
                            new PartComponentPresetParam { key = "powerDrawWatts", value = "100000" }
                        }
                    },
                    new()
                    {
                        typeId = "SensorArrayComponentData",
                        parameters =
                        {
                            new PartComponentPresetParam { key = "powerDrawWatts", value = "2500" }
                        }
                    },
                    new()
                    {
                        typeId = "Misc",
                        parameters =
                        {
                            new PartComponentPresetParam { key = "powerDrawWatts", value = "not-a-number" },
                            new PartComponentPresetParam { key = "powerGenWatts", value = "-5" },
                            new PartComponentPresetParam { key = "capacityKg", value = "9999" } // 非功率键：不猜
                        }
                    }
                }
            };
            RimWorldPerformanceFactProvider.ReadPresetPower(def, out float supply, out float draw);
            Assert.Equal(120000f, supply);
            Assert.Equal(152500f, draw);
            RimWorldPerformanceFactProvider.ReadPresetPower(null, out float noSupply, out float noDraw);
            Assert.Equal(0f, noSupply);
            Assert.Equal(0f, noDraw);
            var empty = new ShipPartDef { defName = "Empty" };
            RimWorldPerformanceFactProvider.ReadPresetPower(empty, out float emptySupply, out float emptyDraw);
            Assert.Equal(0f, emptySupply);
            Assert.Equal(0f, emptyDraw);
        }

        [Fact]
        public void SourceBuilderSkipsMalformedCandidatesWithNotes()
        {
            var map = new List<CraftPerformanceCandidate>
            {
                new() { kind = PerformanceSourceKind.Blueprint, defName = "", posX = 1, posZ = 1 },
                new() { kind = PerformanceSourceKind.InstalledPart, instanceId = "x", defName = "Weird", planKey = "part:x" }
            };
            var installed = new List<PartPlacement>
            {
                new() { instanceId = "", defName = "NoId" },
                new() { instanceId = "dup", defName = "A" },
                new() { instanceId = "dup", defName = "B" }
            };
            var design = new CraftDesign
            {
                designId = "d3",
                parts =
                {
                    new PartPlacement { instanceId = "dup", defName = "DesignA" },
                    new PartPlacement { instanceId = "empty", defName = "" }
                }
            };
            var notes = new List<string>();
            List<CraftPerformanceCandidate> candidates = CraftPerformanceSourceBuilder.BuildCandidates(map, installed, design, notes);
            Assert.Single(candidates);
            Assert.Equal("dup", candidates[0].instanceId);
            Assert.Equal(PerformanceSourceKind.InstalledPart, candidates[0].kind);
            Assert.Equal("part:dup", candidates[0].planKey);
            Assert.Contains(notes, n => n.Contains("非地图物件来源"));
            Assert.Contains(notes, n => n.Contains("缺少目标 DefName"));
            Assert.Contains(notes, n => n.Contains("已安装 Part 缺少 instanceId"));
            Assert.Contains(notes, n => n.Contains("instanceId 重复"));
            Assert.Contains(notes, n => n.Contains("缺少 defName"));
        }

        [Fact]
        public void ScanAndForecastWithoutMapAreSafeAndReadOnly()
        {
            // 不创建 Map、不触碰 Current.Game：空地图扫描返回空，不抛异常；null 输入给不可用原因。
            var notes = new List<string>();
            Assert.Empty(CraftPerformanceService.ScanCraftMapObjects(null, 1, notes));
            Assert.Empty(CraftPerformanceService.ScanCraftMapObjects(null, -1));
            CraftPerformanceForecast forecast = CraftPerformanceService.Forecast((Map?)null, (CraftRecord?)null);
            Assert.False(forecast.current.available);
            Assert.False(forecast.projected.available);
            Assert.Contains("找不到船籍记录", forecast.projected.unavailableReason);
            Assert.Empty(forecast.selected);
            Assert.Empty(forecast.suppressed);
        }
    }
}
