using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NFexp.Research;
using NFexp.UI;
using RimWorld;
using UnityEngine;
using Verse;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// research-ui-dev 的托管验收（不启动游戏、不真正 PatchAll）：
    ///   · OptionalPrerequisites.Evaluate 四种组合（无 / 仅 Radar / 仅 Loitering / 两者）；
    ///   · ResearchGateCore 边界（空输入、缺节点、已完成不再要数据/记录/前置/研究台、数据 epsilon、记录定义缺失、原因顺序与只读）；
    ///   · 用 TestDefs 解析真实 XML，复核 R2/R3 的数据/记录/研究台与 R11 无硬编码可选前置；
    ///   · 研究文案（锁定 tooltip / 主面板详情 / 12 节点详情）逐项断言；
    ///   · 反射断言 Harmony 补丁类、目标方法签名、bootstrap 与唯一 Mod 入口存在。
    /// </summary>
    public sealed class ResearchDetailTests
    {
        private static readonly Assembly Nfexp = Assembly.Load("NFexp");

        // ───────────────────────── OptionalPrerequisites（R11）─────────────────────────

        [Fact]
        public void OptionalPrerequisites_FourCombinations()
        {
            Assert.Equal(new[] { OptionalPrerequisites.LoiteringMunitionsResearchDefName },
                OptionalPrerequisites.Evaluate(hasRadarBasis: true, hasLoiteringMunitions: true));
            Assert.Equal(new[] { OptionalPrerequisites.LoiteringMunitionsResearchDefName },
                OptionalPrerequisites.Evaluate(hasRadarBasis: false, hasLoiteringMunitions: true));
            Assert.Equal(new[] { OptionalPrerequisites.RadarBasisResearchDefName },
                OptionalPrerequisites.Evaluate(hasRadarBasis: true, hasLoiteringMunitions: false));
            Assert.Empty(OptionalPrerequisites.Evaluate(hasRadarBasis: false, hasLoiteringMunitions: false));
        }

        [Fact]
        public void OptionalPrerequisites_DefNamesAndRuntimeApi()
        {
            Assert.Equal("DMSNF_ASP_OrbitalMissile", OptionalPrerequisites.OrbitalMissileResearchDefName);
            Assert.Equal(AerospaceConstants.ResearchOrbitalMissile, OptionalPrerequisites.OrbitalMissileResearchDefName);
            Assert.Equal("DMSE_RadarBasis", OptionalPrerequisites.RadarBasisResearchDefName);
            Assert.Equal("DMSE_LoiteringMunitions", OptionalPrerequisites.LoiteringMunitionsResearchDefName);
            Assert.True(OptionalPrerequisites.IsOptionalPrerequisiteName(OptionalPrerequisites.RadarBasisResearchDefName));
            Assert.True(OptionalPrerequisites.IsOptionalPrerequisiteName(OptionalPrerequisites.LoiteringMunitionsResearchDefName));
            Assert.False(OptionalPrerequisites.IsOptionalPrerequisiteName(AerospaceConstants.ResearchSatellitePlatform));

            const BindingFlags PubStatic = BindingFlags.Public | BindingFlags.Static;
            Assert.NotNull(typeof(OptionalPrerequisites).GetMethod(nameof(OptionalPrerequisites.EnsureOptionalPrerequisites), PubStatic, null, Type.EmptyTypes, null));
            Assert.NotNull(typeof(OptionalPrerequisites).GetMethod(nameof(OptionalPrerequisites.OptionalDependencyReport), PubStatic, null, Type.EmptyTypes, null));
            Assert.NotNull(typeof(OptionalPrerequisites).GetMethod(nameof(OptionalPrerequisites.OptionalPrerequisiteReport), PubStatic, null, Type.EmptyTypes, null));
            Assert.NotNull(typeof(OptionalPrerequisites).GetProperty(nameof(OptionalPrerequisites.ResolveReferencesPostfixObserved), PubStatic));
        }

        // ───────────────────────── ResearchGateCore 边界 ─────────────────────────

        [Fact]
        public void GateCore_EmptyInput_IsOpenAndCanStart()
        {
            ResearchGateResult r = ResearchGateCore.Evaluate(new ResearchGateInput());
            Assert.True(r.open);
            Assert.True(r.CanStart);
            Assert.False(r.finished);
            Assert.Empty(r.reasons);
            Assert.Equal("全部条件满足，可以开始研究。", r.Summary);
        }

        [Fact]
        public void GateCore_NullInput_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => ResearchGateCore.Evaluate(null!));
        }

        [Fact]
        public void GateCore_MissingNode_IsHardFailureWithGuidance()
        {
            ResearchGateResult r = ResearchGateCore.Evaluate(new ResearchGateInput
            {
                researchDefName = "DMSNF_ASP_DoesNotExist",
                nodeExists = false,
            });
            Assert.False(r.open);
            Assert.False(r.CanStart);
            ResearchGateReason reason = Assert.Single(r.reasons);
            Assert.True(r.HasReason("config-missing"));
            Assert.Contains("缺少航天研究节点定义", r.Summary);
            Assert.Contains("AerospaceNodeDef", reason.message);
            Assert.False(string.IsNullOrWhiteSpace(reason.guidance));
        }

        [Fact]
        public void GateCore_Finished_NoLongerRequiresDataRecordBenchOrPrerequisites()
        {
            var input = new ResearchGateInput
            {
                researchDefName = "DMSNF_ASP_OrbitalLaunch",
                label = "轨道运载",
                nodeExists = true,
                finished = true,
                requiredData = 150,
                dataHave = 0,
                requiredRecord = AerospaceConstants.ActivitySoundingRocketLaunch,
                requiredRecordLabel = "探空火箭飞行试验",
                requiredRecordDefExists = true,
                recordHave = false,
                requiredBenchDefName = "HiTechResearchBench",
                requiredBenchLabel = "高科技研究台",
                benchAvailable = false,
            };
            input.prerequisites.Add(new PrerequisiteStatus { defName = "DMSNF_ASP_SuborbitalSounding", label = "亚轨道飞行系统", finished = false });

            ResearchGateResult r = ResearchGateCore.Evaluate(input);
            Assert.True(r.finished);
            Assert.True(r.open);
            Assert.False(r.CanStart);
            Assert.Empty(r.reasons);
            Assert.Equal("研究已完成。", r.Summary);
        }

        [Fact]
        public void GateCore_DataBoundary_ExactAndEpsilon()
        {
            Assert.False(ResearchGateCore.Evaluate(new ResearchGateInput { requiredData = 60, dataHave = 60 }).HasReason("data"));
            Assert.False(ResearchGateCore.Evaluate(new ResearchGateInput { requiredData = 60, dataHave = 60 - 1e-7 }).HasReason("data"));

            ResearchGateResult shortBy = ResearchGateCore.Evaluate(new ResearchGateInput { requiredData = 60, dataHave = 59.999 });
            Assert.True(shortBy.HasReason("data"));
            ResearchGateReason reason = shortBy.reasons.Single(x => x.code == "data");
            Assert.Equal(59.999, reason.have, 9);
            Assert.Equal(60, reason.need, 9);
            Assert.Contains("差 0.001", reason.message);
            Assert.False(string.IsNullOrWhiteSpace(reason.guidance));
        }

        [Fact]
        public void GateCore_RecordDefMissing_ReportsConfigErrorNotRecordGap()
        {
            ResearchGateResult r = ResearchGateCore.Evaluate(new ResearchGateInput
            {
                requiredRecord = "DMSNF_Activity_Missing",
                requiredRecordDefExists = false,
                recordHave = false,
            });
            Assert.True(r.HasReason("record-def-missing"));
            Assert.False(r.HasReason("record"));
            ResearchGateReason reason = Assert.Single(r.reasons);
            Assert.Equal("DMSNF_Activity_Missing", reason.defName);
            Assert.Contains("缺少必需记录的活动定义", reason.message);
            Assert.False(string.IsNullOrWhiteSpace(reason.guidance));
        }

        [Fact]
        public void GateCore_CollectsAllReasonsInOrder_WithGuidance_AndDoesNotMutateInput()
        {
            var input = new ResearchGateInput
            {
                researchDefName = "DMSNF_ASP_OrbitalLogisticsHabitation",
                requiredData = 120,
                dataHave = 100,
                requiredRecord = AerospaceConstants.ActivityRendezvousDocking,
                requiredRecordLabel = "空间交会与对接",
                requiredRecordDefExists = true,
                recordHave = false,
                requiredBenchDefName = "HiTechResearchBench",
                requiredBenchLabel = "高科技研究台",
                benchAvailable = false,
            };
            input.prerequisites.Add(new PrerequisiteStatus { defName = "A", label = "甲", finished = false });
            input.prerequisites.Add(new PrerequisiteStatus { defName = "B", label = "乙", finished = true });
            input.prerequisites.Add(new PrerequisiteStatus { defName = "C", label = "丙", finished = false, hidden = true });

            ResearchGateResult r = ResearchGateCore.Evaluate(input);
            Assert.False(r.open);
            Assert.False(r.CanStart);
            Assert.Equal("prerequisite,hidden-prerequisite,bench,data,record", string.Join(",", r.reasons.Select(x => x.code)));
            Assert.All(r.reasons, x =>
            {
                Assert.False(string.IsNullOrWhiteSpace(x.message));
                Assert.False(string.IsNullOrWhiteSpace(x.guidance));
            });
            Assert.Equal("A", r.reasons[0].defName);
            Assert.Equal("C", r.reasons[1].defName);
            ResearchGateReason dataReason = r.reasons.Single(x => x.code == "data");
            Assert.Equal(100, dataReason.have, 9);
            Assert.Equal(120, dataReason.need, 9);

            // 只读：输入对象不被评估改写
            Assert.Equal(100, input.dataHave, 9);
            Assert.Equal(3, input.prerequisites.Count);
            Assert.False(input.prerequisites[0].finished);
            Assert.True(input.prerequisites[1].finished);
            Assert.False(input.prerequisites[2].finished);
        }

        [Fact]
        public void GateCore_DataOnlyOrRecordOnly_StillBlocks()
        {
            ResearchGateResult dataOnly = ResearchGateCore.Evaluate(new ResearchGateInput
            {
                requiredData = 60,
                dataHave = 60,
                requiredRecord = AerospaceConstants.ActivityChemicalEngineTest,
                requiredRecordLabel = "化学发动机全系统热试车",
                requiredRecordDefExists = true,
                recordHave = false,
            });
            Assert.False(dataOnly.CanStart);
            Assert.Equal("record", string.Join(",", dataOnly.reasons.Select(x => x.code)));

            ResearchGateResult recordOnly = ResearchGateCore.Evaluate(new ResearchGateInput
            {
                requiredData = 60,
                dataHave = 0,
                requiredRecord = AerospaceConstants.ActivityChemicalEngineTest,
                requiredRecordLabel = "化学发动机全系统热试车",
                requiredRecordDefExists = true,
                recordHave = true,
            });
            Assert.False(recordOnly.CanStart);
            Assert.Equal("data", string.Join(",", recordOnly.reasons.Select(x => x.code)));
        }

        // ───────────────────────── 真实 XML（TestDefs）─────────────────────────

        private static ResearchGateInput XmlInput(TestDefs.ResearchInfo research, TestDefs.NodeInfo node,
            double data, bool record, bool bench, bool finished = false)
        {
            var input = new ResearchGateInput
            {
                researchDefName = research.DefName,
                label = research.DefName,
                nodeExists = true,
                finished = finished,
                requiredData = node.RequiredData,
                dataHave = data,
                requiredRecord = node.RequiredRecord,
                requiredRecordLabel = node.RequiredRecord,
                requiredRecordDefExists = string.IsNullOrEmpty(node.RequiredRecord)
                    || TestDefs.Activities().Any(a => a.DefName == node.RequiredRecord),
                recordHave = record,
                requiredBenchDefName = research.Bench,
                requiredBenchLabel = research.Bench,
                benchAvailable = research.Bench.Length == 0 || bench,
            };
            foreach (string p in research.Prereqs.Concat(research.HiddenPrereqs))
                input.prerequisites.Add(new PrerequisiteStatus { defName = p, label = p, finished = true });
            return input;
        }

        [Fact]
        public void RealXml_R2AndR3_GateUsesActualDefs()
        {
            var research = TestDefs.Research();
            var nodes = TestDefs.Nodes();

            TestDefs.ResearchInfo r2 = research.Single(r => r.DefName == AerospaceConstants.ResearchSuborbitalSounding);
            TestDefs.NodeInfo n2 = nodes.Single(n => n.Research == r2.DefName);
            ResearchGateResult blocked = ResearchGateCore.Evaluate(XmlInput(r2, n2, data: 60, record: false, bench: true));
            Assert.False(blocked.CanStart);
            Assert.True(blocked.HasReason("record"));
            Assert.False(blocked.HasReason("data"));
            Assert.Equal(AerospaceConstants.ActivityChemicalEngineTest, blocked.reasons.Single(x => x.code == "record").defName);
            Assert.True(ResearchGateCore.Evaluate(XmlInput(r2, n2, data: 60, record: true, bench: true)).CanStart);

            ResearchGateResult finished = ResearchGateCore.Evaluate(XmlInput(r2, n2, data: 0, record: false, bench: false, finished: true));
            Assert.True(finished.open);
            Assert.False(finished.CanStart);
            Assert.Empty(finished.reasons);

            TestDefs.ResearchInfo r3 = research.Single(r => r.DefName == AerospaceConstants.ResearchOrbitalLaunch);
            TestDefs.NodeInfo n3 = nodes.Single(n => n.Research == r3.DefName);
            Assert.Equal("HiTechResearchBench", r3.Bench);
            ResearchGateResult noBench = ResearchGateCore.Evaluate(XmlInput(r3, n3, data: 150, record: true, bench: false));
            Assert.True(noBench.HasReason("bench"));
            Assert.False(noBench.HasReason("data"));
            Assert.True(ResearchGateCore.Evaluate(XmlInput(r3, n3, data: 150, record: true, bench: true)).CanStart);
        }

        [Fact]
        public void RealXml_R11_BasePrereqsDoNotHardcodeOptionalMods()
        {
            TestDefs.ResearchInfo r11 = TestDefs.Research().Single(r => r.DefName == AerospaceConstants.ResearchOrbitalMissile);
            Assert.Equal(new[] { AerospaceConstants.ResearchSatellitePlatform }, r11.Prereqs.ToArray());
            Assert.DoesNotContain(r11.Prereqs, p => OptionalPrerequisites.IsOptionalPrerequisiteName(p));
            Assert.DoesNotContain(r11.HiddenPrereqs, p => OptionalPrerequisites.IsOptionalPrerequisiteName(p));
        }

        [Fact]
        public void RealXml_AllTwelveNodes_DetailTextNeverThrows_AndShowsCoreSections()
        {
            var research = TestDefs.Research();
            var nodes = TestDefs.Nodes();
            Assert.Equal(12, research.Count);
            foreach (TestDefs.ResearchInfo r in research)
            {
                TestDefs.NodeInfo? node = nodes.SingleOrDefault(n => n.Research == r.DefName);
                Assert.NotNull(node);
                ResearchGateResult gate = ResearchGateCore.Evaluate(XmlInput(r, node!, data: 0, record: false, bench: false));
                string detail = ResearchDetailText.BuildDetail(gate, isCurrent: false);
                foreach (string section in new[] { "状态：", "航天数据：", "专项记录：", "研究台：", "前置研究：" })
                    Assert.Contains(section, detail);
                Assert.False(string.IsNullOrWhiteSpace(ResearchDetailText.BuildPrimaryInfo(gate, isCurrent: false)));
                string tip = ResearchDetailText.BuildLockTooltip(gate);
                Assert.StartsWith("Locked", tip);
                if (gate.reasons.Count > 0)
                {
                    Assert.Contains("缺口与取得办法：", detail);
                    Assert.Contains("取得办法：", tip);
                }
                else if (!gate.finished)
                {
                    Assert.Contains("缺口：无（全部条件满足）", detail);
                }
            }
        }

        // ───────────────────────── 研究文案（锁定/详情/主面板）─────────────────────────

        private static ResearchGateResult LockedOrbitalLaunch()
        {
            var input = new ResearchGateInput
            {
                researchDefName = AerospaceConstants.ResearchOrbitalLaunch,
                label = "轨道运载",
                nodeExists = true,
                requiredData = 150,
                dataHave = 60,
                requiredRecord = AerospaceConstants.ActivitySoundingRocketLaunch,
                requiredRecordLabel = "探空火箭飞行试验",
                requiredRecordDefExists = true,
                recordHave = false,
                requiredBenchDefName = "HiTechResearchBench",
                requiredBenchLabel = "高科技研究台",
                benchAvailable = false,
            };
            input.prerequisites.Add(new PrerequisiteStatus
            {
                defName = AerospaceConstants.ResearchSuborbitalSounding,
                label = "亚轨道飞行系统",
                finished = false,
            });
            return ResearchGateCore.Evaluate(input);
        }

        [Fact]
        public void DetailText_Locked_ListsAllGapsAndGuidance()
        {
            ResearchGateResult r = LockedOrbitalLaunch();
            Assert.False(r.CanStart);
            Assert.Equal("prerequisite,bench,data,record", string.Join(",", r.reasons.Select(x => x.code)));

            string detail = ResearchDetailText.BuildDetail(r, isCurrent: false);
            Assert.Contains("状态：锁定", detail);
            Assert.Contains("航天数据：60 / 150（差 90）", detail);
            Assert.Contains("专项记录：探空火箭飞行试验（缺少）", detail);
            Assert.Contains("研究台：高科技研究台（缺少可用研究台）", detail);
            Assert.Contains("前置研究：缺少 1/1", detail);
            Assert.Contains("亚轨道飞行系统", detail);
            Assert.Contains("缺口与取得办法：", detail);
            Assert.Contains("取得办法：", detail);

            string primary = ResearchDetailText.BuildPrimaryInfo(r, isCurrent: false);
            Assert.Contains("【NFexp 航天研究】锁定", primary);
            Assert.Contains("航天数据：60 / 150（差 90）", primary);
            Assert.Contains("专项记录：探空火箭飞行试验（缺少）", primary);
            Assert.Contains("研究台：高科技研究台（缺少可用研究台）", primary);
            Assert.Contains("前置研究：缺少 1/1", primary);
            Assert.Contains("取得办法：", primary);

            string tip = ResearchDetailText.BuildLockTooltip(r);
            Assert.StartsWith("Locked", tip);
            Assert.Contains("取得办法：", tip);
            Assert.Contains("点击查看全部 12 个航天研究节点", tip);
            Assert.Equal("Locked", ResearchDetailText.BuildLockButtonText(r).Split('\n')[0]);
            Assert.StartsWith("锁定", ResearchDetailText.BuildLockButtonText(r, "锁定"));
        }

        [Fact]
        public void DetailText_StatusAndFinished()
        {
            ResearchGateResult locked = LockedOrbitalLaunch();
            Assert.Equal("锁定", ResearchDetailText.StatusText(locked, isCurrent: false));
            Assert.Equal("研究中（进行中）", ResearchDetailText.StatusText(locked, isCurrent: true));

            ResearchGateResult open = ResearchGateCore.Evaluate(new ResearchGateInput());
            Assert.Equal("可研究", ResearchDetailText.StatusText(open, isCurrent: false));

            ResearchGateResult finished = ResearchGateCore.Evaluate(new ResearchGateInput
            {
                finished = true,
                requiredData = 60,
                dataHave = 0,
                requiredRecord = AerospaceConstants.ActivityChemicalEngineTest,
                requiredRecordDefExists = true,
                recordHave = false,
                requiredBenchDefName = "HiTechResearchBench",
                benchAvailable = false,
            });
            Assert.Equal("已完成", ResearchDetailText.StatusText(finished, isCurrent: true));
            string finishedDetail = ResearchDetailText.BuildDetail(finished, isCurrent: true);
            Assert.Contains("状态：已完成", finishedDetail);
            Assert.Contains("研究已完成，不再要求", finishedDetail);
            Assert.DoesNotContain("差 ", finishedDetail);
            Assert.DoesNotContain("缺少", finishedDetail);
        }

        [Fact]
        public void DetailText_OpenNode_NoGapsAndShowsAllFields()
        {
            ResearchGateResult open = ResearchGateCore.Evaluate(new ResearchGateInput
            {
                researchDefName = AerospaceConstants.ResearchRocketPropulsion,
                label = "发射工位与发射复合系统",
                requiredData = 0,
                dataHave = 0,
                requiredBenchDefName = "",
                benchAvailable = true,
            });
            Assert.True(open.CanStart);
            string detail = ResearchDetailText.BuildDetail(open, isCurrent: false);
            Assert.Contains("状态：可研究", detail);
            Assert.Contains("航天数据：无需门槛", detail);
            Assert.Contains("专项记录：无要求", detail);
            Assert.Contains("研究台：不要求指定研究台", detail);
            Assert.Contains("前置研究：无", detail);
            Assert.Contains("缺口：无（全部条件满足）", detail);
            Assert.DoesNotContain("取得办法：", detail);
        }

        // ───────────────────────── EnsureOptionalPrerequisites（真实 DefDatabase + 最小假 Def；不 PatchAll）─────────────────────────

        private static ResearchProjectDef FakeResearch(string defName, params ResearchProjectDef[] prereqs)
        {
            return new ResearchProjectDef
            {
                defName = defName,
                label = defName,
                prerequisites = prereqs.Length == 0
                    ? new List<ResearchProjectDef>()
                    : new List<ResearchProjectDef>(prereqs),
            };
        }

        [Fact]
        public void EnsureOptionalPrerequisites_ReconcilesLoadedDefs_AndIsIdempotent()
        {
            DefDatabase<ResearchProjectDef>.Clear();
            try
            {
                ResearchProjectDef satellite = FakeResearch(AerospaceConstants.ResearchSatellitePlatform);
                ResearchProjectDef radar = FakeResearch(OptionalPrerequisites.RadarBasisResearchDefName);
                ResearchProjectDef loitering = FakeResearch(OptionalPrerequisites.LoiteringMunitionsResearchDefName);
                ResearchProjectDef r11 = FakeResearch(OptionalPrerequisites.OrbitalMissileResearchDefName, satellite);
                DefDatabase<ResearchProjectDef>.Add(satellite);
                DefDatabase<ResearchProjectDef>.Add(r11);
                DefDatabase<ResearchProjectDef>.Add(radar);

                // 仅 Radar 加载 → 追加 Radar
                Assert.True(OptionalPrerequisites.EnsureOptionalPrerequisites());
                Assert.Equal(new[] { AerospaceConstants.ResearchSatellitePlatform, OptionalPrerequisites.RadarBasisResearchDefName },
                    r11.prerequisites.Select(p => p.defName).ToArray());
                // 幂等：第二次不改写、不重复
                Assert.False(OptionalPrerequisites.EnsureOptionalPrerequisites());
                Assert.Equal(2, r11.prerequisites.Count);

                // 再加入 Loitering（两者都加载）→ 移除 Radar，仅保留 Loitering
                DefDatabase<ResearchProjectDef>.Add(loitering);
                Assert.True(OptionalPrerequisites.EnsureOptionalPrerequisites());
                Assert.Equal(new[] { AerospaceConstants.ResearchSatellitePlatform, OptionalPrerequisites.LoiteringMunitionsResearchDefName },
                    r11.prerequisites.Select(p => p.defName).ToArray());
                Assert.False(OptionalPrerequisites.EnsureOptionalPrerequisites());
                Assert.Equal(2, r11.prerequisites.Count);
            }
            finally
            {
                DefDatabase<ResearchProjectDef>.Clear();
            }
        }

        [Fact]
        public void EnsureOptionalPrerequisites_RemovesDuplicatesAndUndesiredWhenBothLoaded()
        {
            DefDatabase<ResearchProjectDef>.Clear();
            try
            {
                ResearchProjectDef satellite = FakeResearch(AerospaceConstants.ResearchSatellitePlatform);
                ResearchProjectDef radar = FakeResearch(OptionalPrerequisites.RadarBasisResearchDefName);
                ResearchProjectDef loitering = FakeResearch(OptionalPrerequisites.LoiteringMunitionsResearchDefName);
                // 模拟 XML 补丁 / 两种加载顺序把 Radar、Loitering 都塞进来且重复：结果必须仅保留一个 Loitering。
                ResearchProjectDef r11 = FakeResearch(OptionalPrerequisites.OrbitalMissileResearchDefName, satellite, radar, loitering, loitering);
                DefDatabase<ResearchProjectDef>.Add(satellite);
                DefDatabase<ResearchProjectDef>.Add(radar);
                DefDatabase<ResearchProjectDef>.Add(loitering);
                DefDatabase<ResearchProjectDef>.Add(r11);

                Assert.True(OptionalPrerequisites.EnsureOptionalPrerequisites());
                Assert.Equal(new[] { AerospaceConstants.ResearchSatellitePlatform, OptionalPrerequisites.LoiteringMunitionsResearchDefName },
                    r11.prerequisites.Select(p => p.defName).ToArray());
                Assert.False(OptionalPrerequisites.EnsureOptionalPrerequisites());
            }
            finally
            {
                DefDatabase<ResearchProjectDef>.Clear();
            }
        }

        [Fact]
        public void EnsureOptionalPrerequisites_NoOptionalDefsOrMissingR11_IsSafe()
        {
            DefDatabase<ResearchProjectDef>.Clear();
            try
            {
                ResearchProjectDef satellite = FakeResearch(AerospaceConstants.ResearchSatellitePlatform);
                ResearchProjectDef r11 = FakeResearch(OptionalPrerequisites.OrbitalMissileResearchDefName, satellite);
                DefDatabase<ResearchProjectDef>.Add(satellite);
                DefDatabase<ResearchProjectDef>.Add(r11);

                Assert.False(OptionalPrerequisites.EnsureOptionalPrerequisites());
                Assert.Equal(new[] { AerospaceConstants.ResearchSatellitePlatform }, r11.prerequisites.Select(p => p.defName).ToArray());

                // R11 不存在：不抛、不改
                DefDatabase<ResearchProjectDef>.Clear();
                DefDatabase<ResearchProjectDef>.Add(FakeResearch(OptionalPrerequisites.RadarBasisResearchDefName));
                Assert.False(OptionalPrerequisites.EnsureOptionalPrerequisites());
            }
            finally
            {
                DefDatabase<ResearchProjectDef>.Clear();
            }
        }

        [Fact]
        public void OptionalDependencyReport_DescribesLoadedOptionalDefs_AndAlias()
        {
            DefDatabase<ResearchProjectDef>.Clear();
            try
            {
                ResearchProjectDef satellite = FakeResearch(AerospaceConstants.ResearchSatellitePlatform);
                ResearchProjectDef radar = FakeResearch(OptionalPrerequisites.RadarBasisResearchDefName);
                ResearchProjectDef loitering = FakeResearch(OptionalPrerequisites.LoiteringMunitionsResearchDefName);
                ResearchProjectDef r11 = FakeResearch(OptionalPrerequisites.OrbitalMissileResearchDefName, satellite);
                DefDatabase<ResearchProjectDef>.Add(satellite);
                DefDatabase<ResearchProjectDef>.Add(radar);
                DefDatabase<ResearchProjectDef>.Add(loitering);
                DefDatabase<ResearchProjectDef>.Add(r11);

                Assert.True(OptionalPrerequisites.EnsureOptionalPrerequisites());
                OptionalPrerequisites.NotifyResolveReferencesPostfixObserved();
                string report = OptionalPrerequisites.OptionalDependencyReport();
                Assert.Contains("R11 " + OptionalPrerequisites.OrbitalMissileResearchDefName, report);
                Assert.Contains("当前前置=[" + AerospaceConstants.ResearchSatellitePlatform + ", " + OptionalPrerequisites.LoiteringMunitionsResearchDefName + "]", report);
                Assert.Contains(OptionalPrerequisites.RadarBasisResearchDefName + "=存在", report);
                Assert.Contains(OptionalPrerequisites.LoiteringMunitionsResearchDefName + "=存在", report);
                Assert.Contains("仅追加 " + OptionalPrerequisites.LoiteringMunitionsResearchDefName, report);
                Assert.Contains("ResolveReferences postfix 观察=已触发", report);
                Assert.Equal(report, OptionalPrerequisites.OptionalPrerequisiteReport());
            }
            finally
            {
                DefDatabase<ResearchProjectDef>.Clear();
            }
        }

        // ───────────────────────── Harmony 补丁 / bootstrap / 窗口 反射契约 ─────────────────────────

        private sealed record PatchInfo(Type Type, HarmonyPatch Attribute, MethodInfo? Prefix, MethodInfo? Postfix);

        private static List<PatchInfo> FindNfexpPatches()
        {
            var list = new List<PatchInfo>();
            foreach (Type type in Nfexp.GetTypes())
            {
                if (type == null) continue;
                HarmonyPatch? attr = type.GetCustomAttribute<HarmonyPatch>(inherit: false);
                if (attr == null) continue;
                MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo? prefix = methods.FirstOrDefault(m => m.GetCustomAttribute<HarmonyPrefix>(inherit: false) != null);
                MethodInfo? postfix = methods.FirstOrDefault(m => m.GetCustomAttribute<HarmonyPostfix>(inherit: false) != null);
                list.Add(new PatchInfo(type, attr, prefix, postfix));
            }
            return list;
        }

        private static void AssertParameterTypes(MethodInfo method, params Type[] expected)
        {
            Assert.True(method.IsStatic, "Harmony 补丁方法必须是 static：" + method.DeclaringType?.FullName + "." + method.Name);
            Assert.Equal(expected, method.GetParameters().Select(p => p.ParameterType).ToArray());
        }

        [Fact]
        public void HarmonyPatchClasses_TargetTheContractMethods()
        {
            List<PatchInfo> patches = FindNfexpPatches();

            PatchInfo canStart = Assert.Single(patches, p =>
                p.Attribute.info.declaringType == typeof(ResearchProjectDef) &&
                p.Attribute.info.methodName == nameof(ResearchProjectDef.CanStartNow) &&
                p.Attribute.info.methodType == MethodType.Getter);
            Assert.NotNull(canStart.Postfix);
            Assert.NotNull(typeof(ResearchProjectDef).GetProperty(nameof(ResearchProjectDef.CanStartNow))!.GetGetMethod(nonPublic: true));
            AssertParameterTypes(canStart.Postfix!, typeof(ResearchProjectDef), typeof(bool).MakeByRefType());

            PatchInfo setCurrent = Assert.Single(patches, p =>
                p.Attribute.info.declaringType == typeof(ResearchManager) &&
                p.Attribute.info.methodName == nameof(ResearchManager.SetCurrentProject));
            Assert.NotNull(setCurrent.Prefix);
            Assert.NotNull(typeof(ResearchManager).GetMethod(nameof(ResearchManager.SetCurrentProject),
                BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(ResearchProjectDef) }, null));
            AssertParameterTypes(setCurrent.Prefix!, typeof(ResearchProjectDef));

            PatchInfo startButton = Assert.Single(patches, p =>
                p.Attribute.info.declaringType == typeof(MainTabWindow_Research) &&
                p.Attribute.info.methodName == "DrawStartButton");
            Assert.NotNull(startButton.Prefix);
            MethodInfo? startTarget = typeof(MainTabWindow_Research).GetMethod("DrawStartButton",
                BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(Rect) }, null);
            Assert.NotNull(startTarget);
            Assert.Equal(typeof(void), startTarget!.ReturnType);
            AssertParameterTypes(startButton.Prefix!, typeof(MainTabWindow_Research), typeof(Rect));

            PatchInfo primary = Assert.Single(patches, p =>
                p.Attribute.info.declaringType == typeof(MainTabWindow_Research) &&
                p.Attribute.info.methodName == "DrawProjectPrimaryInfo");
            Assert.NotNull(primary.Postfix);
            MethodInfo? primaryTarget = typeof(MainTabWindow_Research).GetMethod("DrawProjectPrimaryInfo",
                BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(Rect), typeof(float).MakeByRefType() }, null);
            Assert.NotNull(primaryTarget);
            Assert.Equal(typeof(void), primaryTarget!.ReturnType);
            AssertParameterTypes(primary.Postfix!,
                typeof(MainTabWindow_Research), typeof(Rect), typeof(float).MakeByRefType());

            PatchInfo resolve = Assert.Single(patches, p =>
                p.Attribute.info.declaringType == typeof(ResearchProjectDef) &&
                p.Attribute.info.methodName == nameof(ResearchProjectDef.ResolveReferences));
            Assert.NotNull(resolve.Postfix);
            Assert.NotNull(typeof(ResearchProjectDef).GetMethod(nameof(ResearchProjectDef.ResolveReferences),
                BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null));
            AssertParameterTypes(resolve.Postfix!, typeof(ResearchProjectDef));
        }

        [Fact]
        public void HarmonyBootstrap_AndSoleModEntry_Exist()
        {
            Type bootstrap = Nfexp.GetType("NFexp.HarmonyPatches.NFexpHarmonyBootstrap", throwOnError: false)!;
            Assert.NotNull(bootstrap);
            Assert.True(bootstrap!.IsAbstract && bootstrap.IsSealed, "NFexpHarmonyBootstrap 应为 static class");
            Assert.Contains(bootstrap.GetCustomAttributes(false), a => a.GetType().FullName == "Verse.StaticConstructorOnStartup");
            Assert.NotNull(bootstrap.TypeInitializer);
            FieldInfo? bootstrapId = bootstrap.GetField("HarmonyId", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(bootstrapId);
            Assert.True(bootstrapId!.IsLiteral);
            Assert.Equal("NewFrontierTeam.NFexp", bootstrapId.GetRawConstantValue());

            Type installer = Nfexp.GetType("NFexp.HarmonyPatches.NFexpPatchInstaller", throwOnError: false)!;
            Assert.NotNull(installer);
            Assert.True(installer!.IsAbstract && installer.IsSealed, "NFexpPatchInstaller 应为 static class");
            MethodInfo? ensure = installer.GetMethod("EnsurePatched", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            Assert.NotNull(ensure);
            Assert.Equal(typeof(bool), ensure!.ReturnType);
            FieldInfo? installerId = installer.GetField("HarmonyId", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(installerId);
            Assert.True(installerId!.IsLiteral);
            Assert.Equal("NewFrontierTeam.NFexp", installerId.GetRawConstantValue());

            Type[] mods = Nfexp.GetTypes().Where(t => !t.IsAbstract && typeof(Mod).IsAssignableFrom(t)).ToArray();
            Type mod = Assert.Single(mods);
            Assert.Equal("NFexp.HarmonyPatches.NFexpMod", mod.FullName);
            Assert.NotNull(mod.GetConstructor(new[] { typeof(ModContentPack) }));
        }

        [Fact]
        public void DetailWindow_ExposesOpen_AndAllTwelveCanonicalNodes()
        {
            Type window = Nfexp.GetType("NFexp.UI.ResearchDetailWindow", throwOnError: false)!;
            Assert.NotNull(window);
            Assert.True(typeof(Window).IsAssignableFrom(window), "ResearchDetailWindow 必须继承 Verse.Window");
            MethodInfo? open = window!.GetMethod("Open", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            Assert.NotNull(open);
            Assert.Equal(typeof(void), open!.ReturnType);
            Assert.NotNull(window.GetMethod("Refresh", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null));
            MethodInfo? evaluateAll = window.GetMethod("EvaluateAllNodes", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(AerospaceProgram) }, null);
            Assert.NotNull(evaluateAll);
            Assert.Equal(typeof(List<ResearchGateResult>), evaluateAll!.ReturnType);

            FieldInfo? namesField = window.GetField("NodeDefNames", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(namesField);
            string[] names = (string[]?)namesField!.GetValue(null) ?? Array.Empty<string>();
            Assert.Equal(12, names.Length);
            Assert.Equal(12, names.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(new[]
            {
                AerospaceConstants.ResearchRocketPropulsion,
                AerospaceConstants.ResearchSuborbitalSounding,
                AerospaceConstants.ResearchOrbitalLaunch,
                AerospaceConstants.ResearchReentryThermal,
                AerospaceConstants.ResearchSatellitePlatform,
                AerospaceConstants.ResearchCommsNavigation,
                AerospaceConstants.ResearchSensingScience,
                AerospaceConstants.ResearchLogisticsHabitation,
                AerospaceConstants.ResearchElectricPropulsion,
                AerospaceConstants.ResearchKineticWeapons,
                AerospaceConstants.ResearchOrbitalMissile,
                AerospaceConstants.ResearchDirectedEnergy,
            }, names);
        }

        [Fact]
        public void DetailWindow_EvaluateAllNodes_ReturnsTwelveCanonicalRows_EvenWhenDefsMissing()
        {
            DefDatabase<ResearchProjectDef>.Clear();
            try
            {
                List<ResearchGateResult> rows = ResearchDetailWindow.EvaluateAllNodes(program: null);
                Assert.Equal(12, rows.Count);
                Assert.Equal(ResearchDetailWindow.NodeDefNames, rows.Select(x => x.input.researchDefName).ToArray());
                Assert.All(rows, x =>
                {
                    Assert.False(x.open);
                    Assert.False(x.CanStart);
                    Assert.True(x.HasReason("config-missing"));
                });
            }
            finally
            {
                DefDatabase<ResearchProjectDef>.Clear();
            }
        }
    }
}
