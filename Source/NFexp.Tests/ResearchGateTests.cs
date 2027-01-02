using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Research;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// §3.1 研究门控验收：12 节点表、原版前置/研究台/数据/记录逐项缺口、缺 A2/A5/A6/A7 的阻塞数（10/2/1/1）、
    /// A8/A9 不阻塞、数据不扣除、59/60 边界。全部用 NFexp 实际 XML + 纯核，不启动游戏。
    /// </summary>
    public sealed class ResearchGateTests
    {
        private static readonly string[] ExternalSatisfied =
        {
            "Electricity", "Machining", "TransportPod", "Batteries", "MicroelectronicsBasics",
            "HeavyTurrets", "MultibarrelWeapons", "GunTurrets", "GasOperation"
        };

        private sealed class World
        {
            public readonly HashSet<string> Finished = new(StringComparer.Ordinal);
            public readonly HashSet<string> Records = new(StringComparer.Ordinal);
            public readonly List<string> DoneActivities = new();
            public double Data;
            public bool Bench = true;
            public readonly HashSet<string> MissingExternal = new(StringComparer.Ordinal);

            public void AddActivity(string defName)
            {
                var a = TestDefs.Activity(defName);
                if (DoneActivities.Contains(defName)) return;
                DoneActivities.Add(defName);
                if (a.GrantsRecord) Records.Add(defName);
                Data += a.BaseData;
            }
        }

        private static List<ResearchGateResult> EvaluateAll(World world)
        {
            var nodes = TestDefs.Nodes();
            var research = TestDefs.Research();
            var results = new List<ResearchGateResult>();
            foreach (var r in research)
            {
                var node = nodes.SingleOrDefault(n => n.Research == r.DefName);
                var input = new ResearchGateInput
                {
                    researchDefName = r.DefName,
                    label = r.DefName,
                    finished = world.Finished.Contains(r.DefName),
                    nodeExists = node != null,
                    requiredData = node?.RequiredData ?? 0,
                    requiredRecord = node?.RequiredRecord ?? "",
                    requiredRecordLabel = node?.RequiredRecord ?? "",
                    requiredRecordDefExists = string.IsNullOrEmpty(node?.RequiredRecord) || TestDefs.Activities().Any(a => a.DefName == node.RequiredRecord),
                    recordHave = !string.IsNullOrEmpty(node?.RequiredRecord) && world.Records.Contains(node!.RequiredRecord),
                    dataHave = world.Data,
                    requiredBenchDefName = r.Bench,
                    requiredBenchLabel = r.Bench,
                    benchAvailable = r.Bench.Length == 0 || world.Bench
                };
                foreach (string p in r.Prereqs.Concat(r.HiddenPrereqs))
                {
                    bool ext = ExternalSatisfied.Contains(p);
                    bool finished = ext ? !world.MissingExternal.Contains(p) : world.Finished.Contains(p);
                    if (!ext && !TestDefs.Research().Any(x => x.DefName == p))
                        throw new Xunit.Sdk.XunitException($"研究 {r.DefName} 的前置 {p} 既不是已知 NF 节点也不是测试认可的原版/外部前置。");
                    input.prerequisites.Add(new PrerequisiteStatus { defName = p, label = p, finished = finished });
                }
                results.Add(ResearchGateCore.Evaluate(input));
            }
            return results;
        }

        /// <summary>
        /// 可达性推演：活动在其开放研究完成后可执行（假设世界具备执行条件）；研究在门控通过后完成。
        /// 反复扫描直到不动点。返回未完成节点列表。
        /// </summary>
        private static List<string> Simulate(World world, IReadOnlyCollection<string> excludedActivities)
        {
            var activities = TestDefs.Activities();
            var research = TestDefs.Research();
            bool progressed = true;
            while (progressed)
            {
                progressed = false;
                foreach (var a in activities.OrderBy(a => a.Order))
                {
                    if (excludedActivities.Contains(a.DefName)) continue;
                    if (world.DoneActivities.Contains(a.DefName)) continue;
                    if (string.IsNullOrEmpty(a.OpensResearch) || world.Finished.Contains(a.OpensResearch))
                    {
                        world.AddActivity(a.DefName);
                        progressed = true;
                    }
                }
                foreach (ResearchGateResult g in EvaluateAll(world))
                {
                    if (g.finished || !g.CanStart) continue;
                    world.Finished.Add(g.input.researchDefName);
                    progressed = true;
                }
            }
            return research.Select(r => r.DefName).Where(d => !world.Finished.Contains(d)).ToList();
        }

        [Fact]
        public void ResearchTable_MatchesHandoffSpec()
        {
            var research = TestDefs.Research();
            Assert.Equal(12, research.Count);
            Assert.Equal(12, research.Select(r => r.DefName).Distinct().Count());
            Assert.All(research, r => Assert.Equal(AerospaceConstants.TabAerospaceProgram, r.Tab));
            Assert.All(research, r => Assert.Equal("Industrial", r.TechLevel));

            var expected = new Dictionary<string, (float cost, string[] prereqs, string bench)>
            {
                [AerospaceConstants.ResearchRocketPropulsion] = (600, new[] { "Electricity", "Machining", "TransportPod" }, ""),
                [AerospaceConstants.ResearchSuborbitalSounding] = (1200, new[] { AerospaceConstants.ResearchRocketPropulsion, "Batteries" }, ""),
                [AerospaceConstants.ResearchOrbitalLaunch] = (2000, new[] { AerospaceConstants.ResearchSuborbitalSounding, "MicroelectronicsBasics", "TransportPod" }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchReentryThermal] = (2400, new[] { AerospaceConstants.ResearchOrbitalLaunch }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchSatellitePlatform] = (2200, new[] { AerospaceConstants.ResearchOrbitalLaunch, "MicroelectronicsBasics" }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchCommsNavigation] = (2200, new[] { AerospaceConstants.ResearchSatellitePlatform }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchSensingScience] = (2400, new[] { AerospaceConstants.ResearchSatellitePlatform }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchLogisticsHabitation] = (3000, new[] { AerospaceConstants.ResearchSatellitePlatform, AerospaceConstants.ResearchCommsNavigation, AerospaceConstants.ResearchReentryThermal }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchElectricPropulsion] = (2600, new[] { AerospaceConstants.ResearchCommsNavigation }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchKineticWeapons] = (2200, new[] { AerospaceConstants.ResearchSatellitePlatform, "HeavyTurrets", "MultibarrelWeapons" }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchOrbitalMissile] = (2200, new[] { AerospaceConstants.ResearchSatellitePlatform }, "HiTechResearchBench"),
                [AerospaceConstants.ResearchDirectedEnergy] = (2200, new[] { AerospaceConstants.ResearchSatellitePlatform }, "HiTechResearchBench"),
            };
            foreach (var r in research)
            {
                Assert.True(expected.TryGetValue(r.DefName, out var exp), "未知研究 defName：" + r.DefName);
                Assert.Equal(exp.cost, r.BaseCost);
                Assert.Equal(exp.bench, r.Bench);
                Assert.Equal(exp.prereqs.OrderBy(x => x), r.Prereqs.OrderBy(x => x));
            }

            var nodes = TestDefs.Nodes();
            Assert.Equal(12, nodes.Count);
            var expectedNodes = new Dictionary<string, (double data, string record)>
            {
                [AerospaceConstants.ResearchRocketPropulsion] = (0, ""),
                [AerospaceConstants.ResearchSuborbitalSounding] = (60, AerospaceConstants.ActivityChemicalEngineTest),
                [AerospaceConstants.ResearchOrbitalLaunch] = (150, AerospaceConstants.ActivitySoundingRocketLaunch),
                [AerospaceConstants.ResearchReentryThermal] = (180, AerospaceConstants.ActivityReentryThermalProtectionTest),
                [AerospaceConstants.ResearchSatellitePlatform] = (100, AerospaceConstants.ActivityOrbitalInsertionDeployment),
                [AerospaceConstants.ResearchCommsNavigation] = (80, AerospaceConstants.ActivityOrbitalInsertionDeployment),
                [AerospaceConstants.ResearchSensingScience] = (100, AerospaceConstants.ActivityOrbitalPayloadCalibration),
                [AerospaceConstants.ResearchLogisticsHabitation] = (120, AerospaceConstants.ActivityRendezvousDocking),
                [AerospaceConstants.ResearchElectricPropulsion] = (180, AerospaceConstants.ActivityElectricPropulsionTest),
                [AerospaceConstants.ResearchKineticWeapons] = (100, ""),
                [AerospaceConstants.ResearchOrbitalMissile] = (100, ""),
                [AerospaceConstants.ResearchDirectedEnergy] = (100, ""),
            };
            foreach (var n in nodes)
            {
                Assert.True(expectedNodes.TryGetValue(n.Research, out var exp), "节点引用未知研究：" + n.Research);
                Assert.Equal(exp.data, n.RequiredData);
                Assert.Equal(exp.record, n.RequiredRecord);
            }
        }

        [Fact]
        public void ActivityTable_MatchesHandoffSpec()
        {
            var activities = TestDefs.Activities();
            // T9 轨道科研 A 新增第 10 项活动（A10 在轨科学实验）；原 9 项不变。
            Assert.Equal(10, activities.Count);
            Assert.Equal(10, activities.Select(a => a.DefName).Distinct().Count());
            var expected = new Dictionary<string, (string evt, string mission, string test, bool sci, double data, bool rec, string open)>
            {
                [AerospaceConstants.ActivityChemicalEngineTest] = ("EngineTestComplete", "EngineTest", "Chemical", false, 60, true, AerospaceConstants.ResearchRocketPropulsion),
                [AerospaceConstants.ActivitySoundingRocketLaunch] = ("LaunchSuccess", "Sounding", "", true, 150, true, AerospaceConstants.ResearchSuborbitalSounding),
                [AerospaceConstants.ActivityOrbitalInsertionDeployment] = ("OrbitInsertion", "Orbital", "", true, 100, true, AerospaceConstants.ResearchOrbitalLaunch),
                [AerospaceConstants.ActivityOrbitalPayloadCalibration] = ("OrbitInsertion", "Orbital", "", true, 100, true, AerospaceConstants.ResearchOrbitalLaunch),
                [AerospaceConstants.ActivityReentryThermalProtectionTest] = ("ReentrySuccess", "Reentry", "", true, 180, true, AerospaceConstants.ResearchOrbitalLaunch),
                [AerospaceConstants.ActivityRendezvousDocking] = ("RendezvousDockingComplete", "Docking", "", false, 120, true, AerospaceConstants.ResearchSatellitePlatform),
                [AerospaceConstants.ActivityElectricPropulsionTest] = ("EngineTestComplete", "EngineTest", "Electric", false, 180, true, AerospaceConstants.ResearchCommsNavigation),
                [AerospaceConstants.ActivityRoutineSpaceOperation] = ("RoutineSpaceOperation", "Routine", "", false, 20, false, AerospaceConstants.ResearchOrbitalLaunch),
                [AerospaceConstants.ActivityShuttleFlight] = ("ShuttleFlight", "Shuttle", "", false, 30, false, AerospaceConstants.ResearchSuborbitalSounding),
                [AerospaceConstants.ActivityOrbitalExperiment] = ("OrbitalExperiment", "OrbitalExperiment", "", false, 40, false, AerospaceConstants.ResearchLogisticsHabitation),
            };
            foreach (var a in activities)
            {
                Assert.True(expected.TryGetValue(a.DefName, out var exp), "未知活动 defName：" + a.DefName);
                Assert.Equal(exp.evt, a.EventId);
                Assert.Equal(exp.mission, a.MissionKind);
                Assert.Equal(exp.test, a.TestKind);
                Assert.Equal(exp.sci, a.RequiresScience);
                Assert.Equal(exp.data, a.BaseData);
                Assert.Equal(exp.rec, a.GrantsRecord);
                Assert.Equal(exp.open, a.OpensResearch);
            }
        }

        [Fact]
        public void NaturalProgression_AllTwelveNodesReachable()
        {
            var world = new World();
            List<string> blocked = Simulate(world, Array.Empty<string>());
            Assert.Empty(blocked);
            // 全活动一次：60+150+100+100+180+120+180+20+30+40 = 980（T9 新增 A10 轨道实验 +40，不生成专项记录）
            Assert.Equal(980.0, world.Data, 9);
            Assert.Equal(10, world.DoneActivities.Count);
            Assert.Equal(7, world.Records.Count);
            Assert.All(new[] { AerospaceConstants.ActivityRoutineSpaceOperation, AerospaceConstants.ActivityShuttleFlight },
                a => Assert.DoesNotContain(a, world.Records));
        }

        [Theory]
        [InlineData("DMSNF_Activity_SoundingRocketLaunch", 10)]
        [InlineData("DMSNF_Activity_ReentryThermalProtectionTest", 2)]
        [InlineData("DMSNF_Activity_RendezvousDocking", 1)]
        [InlineData("DMSNF_Activity_ElectricPropulsionTest", 1)]
        [InlineData("DMSNF_Activity_RoutineSpaceOperation", 0)]
        [InlineData("DMSNF_Activity_ShuttleFlight", 0)]
        [InlineData("DMSNF_Activity_OrbitalExperiment", 0)]
        public void RemovingOneActivity_BlocksExpectedResearchCount(string activity, int expectedBlocked)
        {
            var world = new World();
            List<string> blocked = Simulate(world, new[] { activity });
            Assert.Equal(expectedBlocked, blocked.Count);
            if (expectedBlocked == 0)
            {
                Assert.Empty(blocked);
            }
        }

        [Fact]
        public void RemovingA2_BlocksR3ThroughR12_ButR2StillReachable()
        {
            var world = new World();
            List<string> blocked = Simulate(world, new[] { AerospaceConstants.ActivitySoundingRocketLaunch });
            Assert.Equal(10, blocked.Count);
            Assert.Contains(AerospaceConstants.ResearchOrbitalLaunch, blocked);
            Assert.Contains(AerospaceConstants.ResearchSatellitePlatform, blocked);
            Assert.DoesNotContain(AerospaceConstants.ResearchRocketPropulsion, blocked);
            Assert.DoesNotContain(AerospaceConstants.ResearchSuborbitalSounding, blocked);
        }

        [Fact]
        public void Data59WithRecord_BlocksR2_Data60_OpensR2()
        {
            var world = new World();
            world.Finished.Add(AerospaceConstants.ResearchRocketPropulsion);
            world.Data = 59;
            world.Records.Add(AerospaceConstants.ActivityChemicalEngineTest);
            ResearchGateResult r2 = EvaluateAll(world).Single(g => g.input.researchDefName == AerospaceConstants.ResearchSuborbitalSounding);
            Assert.False(r2.CanStart);
            Assert.True(r2.HasReason("data"));
            Assert.Contains("差 1", r2.Summary);

            world.Data = 60;
            r2 = EvaluateAll(world).Single(g => g.input.researchDefName == AerospaceConstants.ResearchSuborbitalSounding);
            Assert.True(r2.CanStart);
            Assert.Empty(r2.reasons);
        }

        [Fact]
        public void Data60WithoutA1Record_StillBlocksR2_WithRecordGuidance()
        {
            var world = new World();
            world.Finished.Add(AerospaceConstants.ResearchRocketPropulsion);
            world.Data = 60;
            ResearchGateResult r2 = EvaluateAll(world).Single(g => g.input.researchDefName == AerospaceConstants.ResearchSuborbitalSounding);
            Assert.False(r2.CanStart);
            Assert.True(r2.HasReason("record"));
            Assert.False(r2.HasReason("data"));
            ResearchGateReason reason = r2.reasons.Single(r => r.code == "record");
            Assert.Equal(AerospaceConstants.ActivityChemicalEngineTest, reason.defName);
            Assert.False(string.IsNullOrEmpty(reason.guidance));
        }

        [Fact]
        public void MissingBench_BlocksR3ButNotR1OrR2()
        {
            var world = new World();
            world.Finished.Add(AerospaceConstants.ResearchRocketPropulsion);
            world.Finished.Add(AerospaceConstants.ResearchSuborbitalSounding);
            world.Finished.Add(AerospaceConstants.ResearchOrbitalLaunch);
            world.Bench = false;
            var results = EvaluateAll(world);
            ResearchGateResult r5 = results.Single(g => g.input.researchDefName == AerospaceConstants.ResearchSatellitePlatform);
            Assert.False(r5.CanStart);
            Assert.True(r5.HasReason("bench"));
            // R1/R2 无指定研究台，不受影响
            Assert.DoesNotContain(results.Single(g => g.input.researchDefName == AerospaceConstants.ResearchRocketPropulsion).reasons, r => r.code == "bench");
            Assert.DoesNotContain(results.Single(g => g.input.researchDefName == AerospaceConstants.ResearchSuborbitalSounding).reasons, r => r.code == "bench");
        }

        [Fact]
        public void MissingExternalPrerequisite_BlocksOnlyItsDependentNode()
        {
            var world = new World();
            world.Finished.Add(AerospaceConstants.ResearchRocketPropulsion);
            world.Finished.Add(AerospaceConstants.ResearchSuborbitalSounding);
            world.Finished.Add(AerospaceConstants.ResearchOrbitalLaunch);
            world.Finished.Add(AerospaceConstants.ResearchSatellitePlatform);
            world.Data = 940;
            foreach (var a in TestDefs.Activities()) world.Records.Add(a.DefName);
            world.MissingExternal.Add("HeavyTurrets");
            var results = EvaluateAll(world);
            ResearchGateResult r10 = results.Single(g => g.input.researchDefName == AerospaceConstants.ResearchKineticWeapons);
            Assert.False(r10.CanStart);
            Assert.True(r10.HasReason("prerequisite"));
            Assert.Contains(r10.reasons, r => r.defName == "HeavyTurrets");
            Assert.True(results.Single(g => g.input.researchDefName == AerospaceConstants.ResearchDirectedEnergy).CanStart);
            Assert.True(results.Single(g => g.input.researchDefName == AerospaceConstants.ResearchOrbitalMissile).CanStart);
        }

        [Fact]
        public void GateIsReadOnly_DataNotDeducted_ProgressPreserved()
        {
            var world = new World();
            world.Finished.Add(AerospaceConstants.ResearchRocketPropulsion);
            world.Data = 200;
            world.Records.Add(AerospaceConstants.ActivityChemicalEngineTest);
            var before = (world.Data, world.Finished.Count, world.Records.Count);
            EvaluateAll(world);
            EvaluateAll(world);
            Assert.Equal(before, (world.Data, world.Finished.Count, world.Records.Count));
            // 已有进度（研究台外部的 partial progress）不影响门控判断：门控只看数据/记录/前置/台子
            ResearchGateResult r2 = EvaluateAll(world).Single(g => g.input.researchDefName == AerospaceConstants.ResearchSuborbitalSounding);
            Assert.True(r2.CanStart);
        }

        [Fact]
        public void MissingNodeDefinition_IsHardFailure_NotAllowed()
        {
            var input = new ResearchGateInput { researchDefName = "DMSNF_ASP_DoesNotExist", nodeExists = false };
            ResearchGateResult result = ResearchGateCore.Evaluate(input);
            Assert.False(result.CanStart);
            Assert.True(result.HasReason("config-missing"));
        }
    }
}
