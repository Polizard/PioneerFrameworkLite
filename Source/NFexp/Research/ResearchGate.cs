using System;
using System.Collections.Generic;
using NFexp.Content;
using RimWorld;
using Verse;

namespace NFexp.Research
{
    /// <summary>运行时把 Defs + 当前存档账本/研究进度组装成 ResearchGateInput。</summary>
    public static class ResearchGate
    {
        public const string NfResearchPrefix = "DMSNF_ASP_";

        public static AerospaceNodeDef? FindNode(string researchDefName)
        {
            if (string.IsNullOrEmpty(researchDefName)) return null;
            try
            {
                foreach (AerospaceNodeDef node in DefDatabase<AerospaceNodeDef>.AllDefsListForReading)
                    if (node != null && string.Equals(node.research, researchDefName, StringComparison.Ordinal)) return node;
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] 读取 AerospaceNodeDef 失败：" + e.Message, 0x4E464532);
            }
            return null;
        }

        public static IEnumerable<AerospaceNodeDef> AllNodes()
            => DefDatabase<AerospaceNodeDef>.AllDefsListForReading;

        /// <summary>是否由 NFexp 门控（存在节点定义，或命名属于 NF 研究前缀）。</summary>
        public static bool IsGated(ResearchProjectDef? proj)
        {
            if (proj == null) return false;
            if (proj.defName != null && proj.defName.StartsWith(NfResearchPrefix, StringComparison.Ordinal)) return true;
            return FindNode(proj.defName) != null;
        }

        public static ResearchGateInput BuildInput(ResearchProjectDef proj, AerospaceProgram? program)
        {
            if (proj == null) throw new ArgumentNullException(nameof(proj));
            AerospaceNodeDef? node = FindNode(proj.defName);
            var input = new ResearchGateInput
            {
                researchDefName = proj.defName,
                label = proj.LabelCap,
                finished = proj.IsFinished,
                nodeExists = node != null,
                requiredData = node?.requiredData ?? 0f,
                requiredRecord = node?.requiredRecord ?? "",
                requiredBenchDefName = proj.requiredResearchBuilding?.defName ?? "",
                requiredBenchLabel = proj.requiredResearchBuilding?.LabelCap ?? "",
                benchAvailable = proj.requiredResearchBuilding == null || proj.PlayerHasAnyAppropriateResearchBench,
                dataHave = program?.Data ?? 0.0
            };
            input.prerequisites = new List<PrerequisiteStatus>();
            if (proj.prerequisites != null)
            {
                for (int i = 0; i < proj.prerequisites.Count; i++)
                {
                    ResearchProjectDef p = proj.prerequisites[i];
                    if (p == null) continue;
                    input.prerequisites.Add(new PrerequisiteStatus
                    {
                        defName = p.defName, label = p.LabelCap, finished = p.IsFinished, hidden = false
                    });
                }
            }
            if (proj.hiddenPrerequisites != null)
            {
                for (int i = 0; i < proj.hiddenPrerequisites.Count; i++)
                {
                    ResearchProjectDef p = proj.hiddenPrerequisites[i];
                    if (p == null) continue;
                    input.prerequisites.Add(new PrerequisiteStatus
                    {
                        defName = p.defName, label = p.LabelCap, finished = p.IsFinished, hidden = true
                    });
                }
            }
            if (!string.IsNullOrEmpty(input.requiredRecord))
            {
                ActivityRule? rule = AerospaceProgram.RuleFor(input.requiredRecord);
                input.requiredRecordDefExists = rule != null;
                input.requiredRecordLabel = ActivityLabel(input.requiredRecord);
                input.recordHave = program != null && program.HasRecord(input.requiredRecord);
            }
            return input;
        }

        /// <summary>活动的显示名（AerospaceActivityDef.label；缺失时回退 defName 仅用于展示）。</summary>
        public static string ActivityLabel(string activityDefName)
        {
            AerospaceActivityDef? def = DefDatabase<AerospaceActivityDef>.GetNamedSilentFail(activityDefName);
            if (def != null && !string.IsNullOrEmpty(def.label)) return def.label;
            return activityDefName ?? "";
        }

        public static ResearchGateResult Evaluate(ResearchProjectDef proj, AerospaceProgram? program)
        {
            if (proj == null) throw new ArgumentNullException(nameof(proj));
            return ResearchGateCore.Evaluate(BuildInput(proj, program));
        }

        public static ResearchGateResult Evaluate(string researchDefName, AerospaceProgram? program)
        {
            ResearchProjectDef? proj = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(researchDefName);
            if (proj == null)
            {
                var missing = new ResearchGateInput { researchDefName = researchDefName ?? "", nodeExists = false };
                var result = ResearchGateCore.Evaluate(missing);
                result.Summary = $"找不到研究定义：{researchDefName}。";
                return result;
            }
            return Evaluate(proj, program);
        }

        /// <summary>调试/报告用：所有 NF 节点的逐条判断。</summary>
        public static List<ResearchGateResult> EvaluateAll(AerospaceProgram? program)
        {
            var list = new List<ResearchGateResult>();
            foreach (ResearchProjectDef proj in DefDatabase<ResearchProjectDef>.AllDefsListForReading)
            {
                if (!IsGated(proj)) continue;
                list.Add(Evaluate(proj, program));
            }
            return list;
        }
    }
}
