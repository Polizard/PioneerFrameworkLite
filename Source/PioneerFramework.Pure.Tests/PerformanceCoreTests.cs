using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.ShipCoreTests
{
    /// <summary>
    /// 工作项 E 的性能纯核测试（core = PerformanceCore.cs）。
    /// 重点钉住 T08 的三态去重/替换、current 与 projected 分离、已装 Part 替换外部设计、cancelled 排除、
    /// Δv/质量流/满罐假设、按 craft 分组、扩展指标与回调、缺输入不可算。
    /// 运行时的 planKey/归属扫描/原版数值读取在 Source/PioneerFramework.Tests/ShipPerformanceTests.cs 另测。
    /// </summary>
    public sealed class PerformanceCoreTests
    {
        private static PerformanceContribution Make(string key, PerformanceSourceKind kind, float mass,
            float thrust = 0f, float flow = 0f, float prop = 0f, float cap = 0f,
            float supply = 0f, float draw = 0f, float crew = 0f, float ve = 0f)
            => new()
            {
                planKey = key,
                sourceId = key + ":" + kind,
                kind = kind,
                label = key,
                defName = key,
                dryMassKg = mass,
                thrustNewtons = thrust,
                massFlowKgPerSecond = flow,
                propellantMassKg = prop,
                propellantCapacityKg = cap,
                powerSupplyWatts = supply,
                powerDrawWatts = draw,
                crewCapacity = crew,
                exhaustVelocity = ve
            };

        private static PerformanceContribution Part(string instanceId, PerformanceSourceKind kind, float mass,
            float thrust = 0f, float flow = 0f, float prop = 0f, float cap = 0f,
            float supply = 0f, float draw = 0f, float crew = 0f, float ve = 0f)
            => Make("part:" + instanceId, kind, mass, thrust, flow, prop, cap, supply, draw, crew, ve);

        private static CraftPerformanceForecast Build(params PerformanceContribution[] contributions)
            => PerformanceForecastBuilder.Build(contributions);

        [Fact]
        public void SamePlanKey_BlueprintToFrameToActual_IsCountedOnceAndActualReplacesPrediction()
        {
            // 建筑计划键约定：defName@posX,posZ；蓝图、框架、实物的 Position 相同 ⇒ 同一个键。
            const string key = "Wall@3,4";
            PerformanceContribution blueprint = Make(key, PerformanceSourceKind.Blueprint, 100f, draw: 50f, crew: 2f);
            PerformanceContribution frame = Make(key, PerformanceSourceKind.Frame, 100f, draw: 50f, crew: 2f);
            PerformanceContribution actual = Make(key, PerformanceSourceKind.InstalledBuilding, 100f, draw: 50f, crew: 2f);

            // 只有蓝图：current 不可用、projected 计入一次。
            CraftPerformanceForecast stage1 = Build(blueprint);
            Assert.False(stage1.current.available);
            Assert.True(stage1.projected.available);
            Assert.Equal(100f, stage1.projected.dryMassKg);
            Assert.Equal(50f, stage1.projected.powerDrawWatts);
            Assert.Equal(1, stage1.projected.countedSources);
            Assert.Equal(PerformanceSourceKind.Blueprint, stage1.selected[0].kind);

            // 蓝图 + 框架：框架更确定，替换蓝图，不叠加成 200。
            CraftPerformanceForecast stage2 = Build(blueprint, frame);
            Assert.False(stage2.current.available);
            Assert.Equal(100f, stage2.projected.dryMassKg);
            Assert.Equal(1, stage2.projected.countedSources);
            Assert.Equal(PerformanceSourceKind.Frame, stage2.selected[0].kind);
            Assert.Single(stage2.suppressed);
            Assert.Equal(PerformanceSourceKind.Blueprint, stage2.suppressed[0].kind);

            // 蓝图 + 框架 + 实物：实物同时成为 current 与 projected，另外两个被替换。
            foreach (PerformanceContribution[] order in new[]
                     {
                         new[] { blueprint, frame, actual },
                         new[] { actual, frame, blueprint },
                         new[] { frame, blueprint, actual }
                     })
            {
                CraftPerformanceForecast stage3 = Build(order);
                Assert.True(stage3.current.available);
                Assert.True(stage3.projected.available);
                Assert.Equal(100f, stage3.current.dryMassKg);
                Assert.Equal(100f, stage3.projected.dryMassKg);
                Assert.Equal(50f, stage3.current.powerDrawWatts);
                Assert.Equal(50f, stage3.projected.powerDrawWatts);
                Assert.Equal(2f, stage3.current.crewCapacity);
                Assert.Equal(2f, stage3.projected.crewCapacity);
                Assert.Equal(1, stage3.projected.countedSources);
                Assert.Equal(1, stage3.current.countedSources);
                Assert.Equal(2, stage3.suppressed.Count);
                Assert.Equal(PerformanceSourceKind.InstalledBuilding, stage3.selected[0].kind);
            }
        }

        [Fact]
        public void BlueprintFrameActualAreDistinctFromExternalPartKeysSoBothCanCoexist()
        {
            PerformanceContribution building = Make("Reactor@10,12", PerformanceSourceKind.InstalledBuilding, 500f, supply: 1000f);
            PerformanceContribution part = Part("p1", PerformanceSourceKind.InstalledPart, 200f, crew: 1f);
            CraftPerformanceForecast forecast = Build(building, part);
            Assert.Equal(700f, forecast.current.dryMassKg);
            Assert.Equal(2, forecast.current.countedSources);
            Assert.Empty(forecast.suppressed);
            Assert.Equal(1000f, forecast.current.powerSupplyWatts);
            Assert.Equal(1f, forecast.current.crewCapacity);
        }

        [Fact]
        public void CurrentContainsOnlyActualWhileProjectedContainsActualAndPlans()
        {
            PerformanceContribution actualBuilding = Make("Bed@1,1", PerformanceSourceKind.InstalledBuilding, 500f, draw: 100f, crew: 2f);
            PerformanceContribution plannedBuilding = Make("Lamp@2,2", PerformanceSourceKind.Blueprint, 80f, draw: 20f);
            PerformanceContribution plannedPart = Part("tank", PerformanceSourceKind.PlannedExternalPart, 200f, cap: 100f, supply: 300f, crew: 1f);

            CraftPerformanceForecast forecast = Build(actualBuilding, plannedBuilding, plannedPart);
            // current 只含实物：没有蓝图、设计和自动满罐的推进剂。
            Assert.True(forecast.current.available);
            Assert.Equal(500f, forecast.current.dryMassKg);
            Assert.Equal(0f, forecast.current.propellantMassKg);
            Assert.Equal(500f, forecast.current.totalMassKg);
            Assert.Equal(100f, forecast.current.powerDrawWatts);
            Assert.Equal(0f, forecast.current.powerSupplyWatts);
            Assert.Equal(-100f, forecast.current.powerBalanceWatts);
            Assert.Equal(2f, forecast.current.crewCapacity);
            Assert.Equal(1, forecast.current.countedSources);
            Assert.False(forecast.current.deltaVAvailable);

            // projected 含实物 + 蓝图 + 未安装设计 Part；Part 的燃料按满罐自动计入。
            Assert.True(forecast.projected.available);
            Assert.Equal(780f, forecast.projected.dryMassKg);
            Assert.Equal(100f, forecast.projected.propellantMassKg);
            Assert.Equal(880f, forecast.projected.totalMassKg);
            Assert.Equal(300f, forecast.projected.powerSupplyWatts);
            Assert.Equal(120f, forecast.projected.powerDrawWatts);
            Assert.Equal(180f, forecast.projected.powerBalanceWatts);
            Assert.Equal(3f, forecast.projected.crewCapacity);
            Assert.Equal(3, forecast.projected.countedSources);
            // 没有推进器 ⇒ 即使有燃料，Δv 仍不可算，不能凭空给数。
            Assert.False(forecast.projected.deltaVAvailable);
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("缺少推进喷速/推力输入"));
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("满罐容量估算"));
            // 三张来源都在 selected；current 的 contributions 只保留实物。
            Assert.Equal(3, forecast.selected.Count);
            Assert.Single(forecast.current.contributions);
        }

        [Fact]
        public void InstalledPartReplacesUninstalledDesignPartWithSameInstanceId()
        {
            // 外部 Part 键约定：part:<instanceId>；已安装（InstalledPart=最确定）与设计计划（PlannedExternalPart）共用。
            PerformanceContribution installed = Part("reactor1", PerformanceSourceKind.InstalledPart, 800f, supply: 120000f, cap: 0f);
            PerformanceContribution planned = Part("reactor1", PerformanceSourceKind.PlannedExternalPart, 800f, supply: 120000f, cap: 0f);
            PerformanceContribution otherPlanned = Part("radar1", PerformanceSourceKind.PlannedExternalPart, 60f, draw: 500f);

            CraftPerformanceForecast forecast = Build(planned, installed, otherPlanned);
            Assert.Equal(2, forecast.projected.countedSources);
            Assert.Equal(860f, forecast.projected.dryMassKg);
            Assert.Equal(120000f, forecast.projected.powerSupplyWatts);
            Assert.Equal(500f, forecast.projected.powerDrawWatts);
            Assert.Equal(800f, forecast.current.dryMassKg);
            Assert.Equal(1, forecast.current.countedSources);
            Assert.Single(forecast.suppressed);
            Assert.Equal(PerformanceSourceKind.PlannedExternalPart, forecast.suppressed[0].kind);
            Assert.Contains(forecast.selected, c => c.planKey == "part:reactor1" && c.kind == PerformanceSourceKind.InstalledPart);
            Assert.DoesNotContain(forecast.selected, c => c.planKey == "part:reactor1" && c.kind == PerformanceSourceKind.PlannedExternalPart);

            // 只有设计（尚未安装）：current 不可用、projected 计入设计值；取消后 projected 回落。
            CraftPerformanceForecast onlyDesign = Build(planned);
            Assert.False(onlyDesign.current.available);
            Assert.True(onlyDesign.projected.available);
            Assert.Equal(800f, onlyDesign.projected.dryMassKg);
            CraftPerformanceForecast afterCancel = Build(Array.Empty<PerformanceContribution>());
            Assert.False(afterCancel.projected.available);
            Assert.Equal(0, afterCancel.projected.countedSources);
        }

        [Fact]
        public void CancelledDesignPartsAreExcludedFromProjected()
        {
            var design = new CraftDesign
            {
                designId = "d-cancel",
                name = "取消测试",
                kind = CraftKind.Ship,
                hull = new CraftHullSpec { instanceId = "hull", bounds = new System.Numerics.Vector3(10f, 4f, 10f) }
            };
            design.parts.Add(new PartPlacement { instanceId = "keep-thruster", defName = "Thruster", localPosition = new System.Numerics.Vector3(0f, 0f, 0f) });
            design.parts.Add(new PartPlacement { instanceId = "cancelled-tank", defName = "Tank", localPosition = new System.Numerics.Vector3(1f, 0f, 0f), cancelled = true });
            design.parts.Add(new PartPlacement { instanceId = "keep-tank", defName = "Tank", localPosition = new System.Numerics.Vector3(2f, 0f, 0f) });

            // 运行时 builder 只遍历 ActiveParts（过滤 cancelled）；这里用同一规则产出贡献，验证 projected 不包含取消项。
            var contributions = new List<PerformanceContribution>();
            foreach (PartPlacement part in design.ActiveParts)
            {
                if (part.defName == "Thruster")
                    contributions.Add(Part(part.instanceId, PerformanceSourceKind.PlannedExternalPart, 500f, thrust: 1000f, flow: 1f));
                else if (part.defName == "Tank")
                    contributions.Add(Part(part.instanceId, PerformanceSourceKind.PlannedExternalPart, 200f, cap: 1000f));
            }
            CraftPerformanceForecast forecast = Build(contributions.ToArray());
            Assert.Equal(2, forecast.projected.countedSources);
            Assert.Equal(700f, forecast.projected.dryMassKg);
            Assert.Equal(1000f, forecast.projected.propellantMassKg);
            Assert.DoesNotContain(forecast.selected, c => c.planKey == "part:cancelled-tank");
            Assert.Contains(forecast.selected, c => c.planKey == "part:keep-thruster");
            Assert.Contains(forecast.selected, c => c.planKey == "part:keep-tank");
            Assert.False(forecast.current.available);
            // 撤销其余设计后 projected 回落为不可用，而不是残留旧值。
            CraftPerformanceForecast afterAllCancelled = Build(Array.Empty<PerformanceContribution>());
            Assert.False(afterAllCancelled.projected.available);
            Assert.Equal(0f, afterAllCancelled.projected.dryMassKg);
        }

        [Fact]
        public void DeltaVUsesThrustOverMassFlowAndReportsAssumption()
        {
            // 单引擎：干重 1000 kg、推进剂 1000 kg、推力 1000 N、流率 1 kg/s ⇒ 等效喷速 1000 m/s。
            PerformanceContribution engine = Part("engine", PerformanceSourceKind.InstalledPart, 1000f, thrust: 1000f, flow: 1f, prop: 1000f, ve: 1000f);
            CraftPerformanceForecast forecast = Build(engine);
            Assert.True(forecast.projected.deltaVAvailable);
            Assert.Equal(1000f * MathF.Log(2f), forecast.projected.deltaV, 2);
            Assert.Equal(1000f / 2000f, forecast.projected.accelerationMps2, 4);
            Assert.Contains("等效喷速", forecast.projected.deltaVAssumption);
            Assert.Contains("总推力与总质量流率", forecast.projected.deltaVAssumption);

            // 多引擎：总推力/总流率折算；只要各引擎 ve 不同，core 不应乱用单一 ve。
            PerformanceContribution e1 = Part("e1", PerformanceSourceKind.InstalledPart, 100f, thrust: 1000f, flow: 1f, ve: 1000f);
            PerformanceContribution e2 = Part("e2", PerformanceSourceKind.InstalledPart, 100f, thrust: 3000f, flow: 1f, ve: 3000f);
            PerformanceContribution tank = Part("tank", PerformanceSourceKind.InstalledPart, 100f, prop: 1000f, cap: 1000f);
            CraftPerformanceForecast multi = Build(e1, e2, tank);
            Assert.True(multi.projected.deltaVAvailable);
            float ve = 4000f / 2f; // 总推力 4000 N / 总流率 2 kg/s = 2000 m/s（质量加权）
            Assert.Equal(300f, multi.projected.dryMassKg); // e1 100 + e2 100 + tank 100
            Assert.Equal(ve * MathF.Log((300f + 1000f) / 300f), multi.projected.deltaV, 2);
        }

        [Fact]
        public void MissingFuelOrThrustInputsAreUnavailableNotGuessed()
        {
            // 有推力/流率但没燃料：Δv 不可算，并给出缺燃料说明。
            PerformanceContribution dryEngine = Part("dry-engine", PerformanceSourceKind.InstalledPart, 1000f, thrust: 1000f, flow: 1f, ve: 1000f);
            CraftPerformanceForecast noFuel = Build(dryEngine);
            Assert.False(noFuel.projected.deltaVAvailable);
            Assert.Equal(0f, noFuel.projected.deltaV);
            Assert.Contains(noFuel.projected.assumptions, a => a.Contains("缺少燃料"));

            // 有燃料但没推进器：Δv 不可算（不能把化学燃料当成自带引擎）。
            PerformanceContribution tankOnly = Part("tank-only", PerformanceSourceKind.PlannedExternalPart, 200f, cap: 500f);
            CraftPerformanceForecast noThruster = Build(tankOnly);
            Assert.False(noThruster.projected.deltaVAvailable);
            Assert.Equal(500f, noThruster.projected.propellantMassKg);
            Assert.Contains(noThruster.projected.assumptions, a => a.Contains("满罐容量估算"));
            Assert.Contains(noThruster.projected.assumptions, a => a.Contains("缺少推进喷速/推力输入"));

            // 物理上为空罐的已建成储罐 + 已建成引擎：prop=0 ⇒ 仍不可算，不能自动补满。
            PerformanceContribution emptyTank = Make("Tank@1,1", PerformanceSourceKind.InstalledBuilding, 200f, prop: 0f, cap: 500f);
            PerformanceContribution engine = Make("Engine@2,2", PerformanceSourceKind.InstalledBuilding, 500f, thrust: 1000f, flow: 1f, ve: 1000f);
            CraftPerformanceForecast emptyActual = Build(emptyTank, engine);
            Assert.True(emptyActual.current.available);
            Assert.Equal(0f, emptyActual.current.propellantMassKg);
            Assert.Equal(700f, emptyActual.current.totalMassKg); // 空罐干重 200 + 引擎 500，推进剂 0
            Assert.False(emptyActual.current.deltaVAvailable);
            Assert.Contains(emptyActual.current.assumptions, a => a.Contains("缺少燃料"));
        }

        [Fact]
        public void IncompleteInputsAndBlockersAreExposedWithoutClaimingExactNumbers()
        {
            PerformanceContribution unknown = Make("Mystery@0,0", PerformanceSourceKind.PlannedExternalPart, 10f);
            unknown.incomplete = true;
            unknown.blockers.Add("载荷参数缺失");
            unknown.assumptions.Add("按最小质量估算");
            CraftPerformanceForecast forecast = Build(unknown);
            Assert.True(forecast.projected.available);
            Assert.Equal(10f, forecast.projected.dryMassKg);
            Assert.Contains(forecast.projected.blockers, b => b.Contains("载荷参数缺失"));
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("按最小质量估算"));
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("输入不完整"));
        }

        [Fact]
        public void ForecastsGroupByCraftSoStationDevicesDoNotLeakIntoTheShip()
        {
            var inputs = new List<(int craftId, PerformanceContribution contribution)>
            {
                (1, Make("station-wall@0,0", PerformanceSourceKind.InstalledBuilding, 5000f, draw: 400f, crew: 4f)),
                (1, Make("station-blueprint@1,0", PerformanceSourceKind.Blueprint, 700f, draw: 50f)),
                (2, Part("ship-engine", PerformanceSourceKind.InstalledPart, 800f, thrust: 50000f, flow: 20f, prop: 2000f, crew: 1f)),
                (2, Part("ship-tank", PerformanceSourceKind.PlannedExternalPart, 300f, cap: 4000f)),
                (3, Part("visitor-dock", PerformanceSourceKind.InstalledPart, 120f, draw: 60f))
            };
            Dictionary<int, CraftPerformanceForecast> grouped = PerformanceForecastBuilder.BuildByCraft(inputs);

            // 站：current 只含已建成站体建筑，不含蓝图/船体。
            Assert.Equal(5000f, grouped[1].current.dryMassKg);
            Assert.Equal(400f, grouped[1].current.powerDrawWatts);
            Assert.Equal(4f, grouped[1].current.crewCapacity);
            Assert.Equal(1, grouped[1].current.countedSources);
            // 站：projected 含站体 + 站内蓝图，仍不含船体 Part。
            Assert.Equal(5700f, grouped[1].projected.dryMassKg);
            Assert.Equal(450f, grouped[1].projected.powerDrawWatts);
            Assert.Equal(0f, grouped[1].projected.powerSupplyWatts);
            Assert.DoesNotContain(grouped[1].selected, c => c.planKey.StartsWith("part:", StringComparison.Ordinal));

            // 船：current 只含已装引擎自身的实物贡献（干重 800 + 其贡献里声明的推进剂 2000），不含计划罐。
            Assert.Equal(800f, grouped[2].current.dryMassKg);
            Assert.Equal(2000f, grouped[2].current.propellantMassKg);
            Assert.Equal(2800f, grouped[2].current.totalMassKg);
            Assert.Equal(1, grouped[2].current.countedSources);
            Assert.Equal(50000f, grouped[2].current.thrustNewtons);
            // 船：projected = 引擎干重 800 + 引擎推进剂 2000 + 计划罐干重 300 + 计划罐推进剂 4000。
            Assert.Equal(1100f, grouped[2].projected.dryMassKg);
            Assert.Equal(6000f, grouped[2].projected.propellantMassKg);
            Assert.Equal(7100f, grouped[2].projected.totalMassKg);
            Assert.Equal(2, grouped[2].projected.countedSources); // 已装引擎 + 计划罐
            Assert.Contains(grouped[2].selected, c => c.planKey == "part:ship-tank");
            Assert.DoesNotContain(grouped[2].selected, c => c.planKey.StartsWith("station-", StringComparison.Ordinal));

            // 来船（3）只含自己的已装件，不吞站或船 2 的任何东西。
            Assert.Equal(120f, grouped[3].current.dryMassKg);
            Assert.Equal(60f, grouped[3].current.powerDrawWatts);
            Assert.Equal(1, grouped[3].current.countedSources);
            Assert.False(grouped[3].projected.deltaVAvailable);
        }

        [Fact]
        public void ExtensionMetricsSumAndExtensionsRunForBothSnapshotsInOrder()
        {
            var actual = Make("a", PerformanceSourceKind.InstalledPart, 10f, supply: 500f, draw: 100f, crew: 2f);
            actual.extra["heat"] = 40;
            actual.extra["comfort"] = 1.5;
            var planned = Make("b", PerformanceSourceKind.PlannedExternalPart, 20f, supply: 100f, draw: 300f, crew: 1f);
            planned.extra["heat"] = 2.5;

            var calls = new List<(string name, int count)>();
            PerformanceExtension first = (snapshot, contributions) =>
            {
                calls.Add(("first", contributions.Count));
                snapshot.extraMetrics["derived"] = contributions.Count * 10.0;
                snapshot.extraMetrics["firstOrder"] = 1;
            };
            PerformanceExtension second = (snapshot, contributions) =>
            {
                calls.Add(("second", contributions.Count));
                // 后执行的扩展能看到前面扩展写入的指标，顺序稳定。
                snapshot.extraMetrics["firstOrder"] = snapshot.extraMetrics.TryGetValue("firstOrder", out double v) ? v + 1 : -1;
                snapshot.extraMetrics["lastApplied"] = 2;
            };
            CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(new[] { actual, planned }, new[] { first, second });

            // 每个快照各跑一次，先 current 后 projected；current 只收到 1 个实物贡献。
            Assert.Equal(4, calls.Count);
            Assert.Equal(("first", 1), calls[0]);
            Assert.Equal(("second", 1), calls[1]);
            Assert.Equal(("first", 2), calls[2]);
            Assert.Equal(("second", 2), calls[3]);

            Assert.Equal(40.0, forecast.current.extraMetrics["heat"]);
            Assert.Equal(42.5, forecast.projected.extraMetrics["heat"]);
            Assert.Equal(1.5, forecast.current.extraMetrics["comfort"]);
            Assert.Equal(1.5, forecast.projected.extraMetrics["comfort"]);
            Assert.Equal(10.0, forecast.current.extraMetrics["derived"]);
            Assert.Equal(20.0, forecast.projected.extraMetrics["derived"]);
            Assert.Equal(2.0, forecast.current.extraMetrics["firstOrder"]);
            Assert.Equal(2.0, forecast.projected.extraMetrics["firstOrder"]);
            Assert.Equal(2.0, forecast.current.extraMetrics["lastApplied"]);
            Assert.True(forecast.current.TryGetExtra("derived", out double derived));
            Assert.Equal(10.0, derived);

            // 核心指标不被扩展回调打乱。
            Assert.Equal(500f, forecast.current.powerSupplyWatts);
            Assert.Equal(100f, forecast.current.powerDrawWatts);
            Assert.Equal(200f, forecast.projected.powerBalanceWatts);
            Assert.Equal(2f, forecast.current.crewCapacity);
            Assert.Equal(3f, forecast.projected.crewCapacity);
        }

        [Fact]
        public void DuplicateSameKindPlanKeysDoNotDoubleCountAndTieKeepsFirst()
        {
            // 同一 planKey 的同确定性重复（例如重复候选/重复设计项）只计一次；确定性相同保留先到项，其余进入 suppressed。
            PerformanceContribution first = Make("Dup@5,5", PerformanceSourceKind.Blueprint, 100f, draw: 10f);
            PerformanceContribution second = Make("Dup@5,5", PerformanceSourceKind.Blueprint, 250f, draw: 99f);
            CraftPerformanceForecast forecast = Build(first, second);
            Assert.Equal(1, forecast.projected.countedSources);
            Assert.Equal(100f, forecast.projected.dryMassKg);
            Assert.Equal(10f, forecast.projected.powerDrawWatts);
            Assert.Single(forecast.suppressed);
            Assert.Same(second, forecast.suppressed[0]);
            Assert.Equal(1, forecast.projected.countedSources);
            Assert.False(forecast.current.available);
        }
    }
}
