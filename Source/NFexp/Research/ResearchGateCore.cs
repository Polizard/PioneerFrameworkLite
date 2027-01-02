using System;
using System.Collections.Generic;
using System.Linq;

namespace NFexp.Research
{
    /// <summary>研究前置项状态（用于显示与判断）。</summary>
    public sealed class PrerequisiteStatus
    {
        public string defName = "";
        public string label = "";
        public bool finished;
        public bool hidden;
    }

    /// <summary>研究门控输入（纯数据；运行时由 ResearchGate 从 Defs 组装，测试可直接构造）。</summary>
    public sealed class ResearchGateInput
    {
        public string researchDefName = "";
        public string label = "";
        public bool finished;
        public bool nodeExists = true;
        public double requiredData;
        public double dataHave;
        public string requiredRecord = "";
        public string requiredRecordLabel = "";
        public bool requiredRecordDefExists = true;
        public bool recordHave;
        public List<PrerequisiteStatus> prerequisites = new();
        public string requiredBenchDefName = "";
        public string requiredBenchLabel = "";
        public bool benchAvailable = true;
    }

    /// <summary>一条门控缺口及取得办法。</summary>
    public sealed class ResearchGateReason
    {
        public string code = "";
        public string defName = "";
        public string message = "";
        public string guidance = "";
        public double have;
        public double need;
    }

    public sealed class ResearchGateResult
    {
        public bool open;
        public bool finished;
        public bool gated;
        public ResearchGateInput input = new();
        public List<ResearchGateReason> reasons = new();
        public string Summary = "";

        /// <summary>可以开始/切换研究：未完成且全部门槛满足。</summary>
        public bool CanStart => open && !finished;

        public bool HasReason(string code)
        {
            for (int i = 0; i < reasons.Count; i++)
                if (string.Equals(reasons[i].code, code, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    /// <summary>
    /// 研究门控纯核：原版前置（可见/隐藏）+ 研究台 + 航天数据累计 + 专项记录，四类缺口逐条给出原因与取得办法。
    /// 选择、切换、排队与实际开工都复用本判断；数据按全局累计值判断，不扣除。
    /// </summary>
    public static class ResearchGateCore
    {
        public const double DataEpsilon = 1e-6;

        public static ResearchGateResult Evaluate(ResearchGateInput input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var result = new ResearchGateResult { input = input, gated = true, finished = input.finished };
            if (!input.nodeExists)
            {
                result.reasons.Add(new ResearchGateReason
                {
                    code = "config-missing", defName = input.researchDefName,
                    message = $"缺少航天研究节点定义（AerospaceNodeDef）：{input.researchDefName}。",
                    guidance = "检查 NFexp 的 1.7/Defs/AerospaceNodeDefs 是否完整加载（配置错误，不按放宽处理）。"
                });
                result.open = false;
                result.Summary = result.reasons[0].message;
                return result;
            }
            if (input.finished)
            {
                result.open = true;
                result.Summary = "研究已完成。";
                return result;
            }

            foreach (PrerequisiteStatus p in input.prerequisites ?? new List<PrerequisiteStatus>())
            {
                if (p == null || p.finished) continue;
                result.reasons.Add(new ResearchGateReason
                {
                    code = p.hidden ? "hidden-prerequisite" : "prerequisite",
                    defName = p.defName,
                    message = $"{(p.hidden ? "隐藏前置" : "前置")}研究未完成：{p.label}（{p.defName}）。",
                    guidance = $"先完成研究「{(string.IsNullOrEmpty(p.label) ? p.defName : p.label)}」。"
                });
            }

            if (!string.IsNullOrEmpty(input.requiredBenchDefName) && !input.benchAvailable)
            {
                result.reasons.Add(new ResearchGateReason
                {
                    code = "bench", defName = input.requiredBenchDefName,
                    message = $"缺少可用研究台：{input.requiredBenchLabel}（{input.requiredBenchDefName}）。",
                    guidance = $"建造并保证「{input.requiredBenchLabel}」可用（通电、未被禁用）。"
                });
            }

            if (input.requiredData > DataEpsilon && input.dataHave + DataEpsilon < input.requiredData)
            {
                double missing = input.requiredData - input.dataHave;
                result.reasons.Add(new ResearchGateReason
                {
                    code = "data", defName = input.researchDefName,
                    have = input.dataHave, need = input.requiredData,
                    message = $"航天数据不足：需要 {input.requiredData:0.###}，当前 {input.dataHave:0.###}（差 {missing:0.###}）。",
                    guidance = "完成可结算的航天活动（试车/探空/入轨/再入/对接/业务/穿梭）累积数据；数据为全局累计值，研究不扣除。"
                });
            }

            if (!string.IsNullOrEmpty(input.requiredRecord))
            {
                if (!input.requiredRecordDefExists)
                {
                    result.reasons.Add(new ResearchGateReason
                    {
                        code = "record-def-missing", defName = input.requiredRecord,
                        message = $"缺少必需记录的活动定义：{input.requiredRecord}。",
                        guidance = "检查 NFexp 的 1.7/Defs/AerospaceActivityDefs 是否完整加载（配置错误）。"
                    });
                }
                else if (!input.recordHave)
                {
                    string label = string.IsNullOrEmpty(input.requiredRecordLabel) ? input.requiredRecord : input.requiredRecordLabel;
                    result.reasons.Add(new ResearchGateReason
                    {
                        code = "record", defName = input.requiredRecord,
                        message = $"缺少必需专项记录：{label}（{input.requiredRecord}）。",
                        guidance = $"完成一次「{label}」并成功结算；专项记录只在首次成功时生成（失败/事故/重放不生成）。"
                    });
                }
            }

            result.open = result.reasons.Count == 0;
            if (result.open)
            {
                result.Summary = "全部条件满足，可以开始研究。";
            }
            else
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("暂不可研究：");
                for (int i = 0; i < result.reasons.Count; i++)
                {
                    if (i > 0) sb.Append("；");
                    sb.Append(result.reasons[i].message);
                }
                result.Summary = sb.ToString();
            }
            return result;
        }
    }
}
