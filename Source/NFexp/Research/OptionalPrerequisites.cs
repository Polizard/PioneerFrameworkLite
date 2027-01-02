using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using Verse;

namespace NFexp.Research
{
    /// <summary>
    /// R11（DMSNF_ASP_OrbitalMissile）的可选前置规则（交接稿 §3.1 表）：
    ///   · 仅 Ballistic（DMSE_RadarBasis）→ 追加 DMSE_RadarBasis；
    ///   · 仅 Expedition（DMSE_LoiteringMunitions）→ 追加 DMSE_LoiteringMunitions；
    ///   · 两者都启用 → 只追加 DMSE_LoiteringMunitions（不叠加）；
    ///   · 都未启用 → 不追加任何外部前置。
    /// 判定只看实际加载的 ResearchProjectDef（按 defName，不读 packageId、不猜包名）。
    ///
    /// 运行时写入点（ResearchPatches 的 ResearchProjectDef.ResolveReferences postfix）：
    ///   · 首次加载与热重载时在 R11 的 ResolveReferences 后校正（此时所有 mod 的 ResearchProjectDef 已加入 DefDatabase）；
    ///   · [StaticConstructorOnStartup] bootstrap 启动期幂等重跑；
    ///   · R11 的 CanStartNow 门控前再跑一次（防止迟到的 Def）；
    ///   · 公开 EnsureOptionalPrerequisites() 供调试菜单/验证场景显式重跑。
    /// 只改 R11 的 prerequisites 列表中的两个可选前置项，其余前置保持原相对顺序；
    /// XML 条件补丁若已添加同名项会被去重；两者并存时多余的 Radar 会被移除（仅保留 Loitering）。
    /// </summary>
    public static class OptionalPrerequisites
    {
        public const string OrbitalMissileResearchDefName = AerospaceConstants.ResearchOrbitalMissile;
        public const string RadarBasisResearchDefName = "DMSE_RadarBasis";
        public const string LoiteringMunitionsResearchDefName = "DMSE_LoiteringMunitions";

        private static readonly object Gate = new object();

        /// <summary>ResearchProjectDef.ResolveReferences postfix 是否至少被调用过一次（游戏内诊断用，不伪造）。</summary>
        public static bool ResolveReferencesPostfixObserved { get; private set; }

        /// <summary>纯函数：返回应追加到 R11 的可选前置 defName（Loitering 优先于 Radar，且两者不并存；都无则空）。</summary>
        public static string[] Evaluate(bool hasRadarBasis, bool hasLoiteringMunitions)
        {
            if (hasLoiteringMunitions) return new[] { LoiteringMunitionsResearchDefName };
            if (hasRadarBasis) return new[] { RadarBasisResearchDefName };
            return Array.Empty<string>();
        }

        /// <summary>实际加载的 ResearchProjectDef 中是否存在该 defName（空名返回 false）。</summary>
        public static bool HasResearchDef(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return false;
            return DefDatabase<ResearchProjectDef>.GetNamedSilentFail(defName) != null;
        }

        public static bool HasRadarBasis => HasResearchDef(RadarBasisResearchDefName);
        public static bool HasLoiteringMunitions => HasResearchDef(LoiteringMunitionsResearchDefName);

        public static bool IsOptionalPrerequisiteName(string? defName)
            => string.Equals(defName, RadarBasisResearchDefName, StringComparison.Ordinal)
               || string.Equals(defName, LoiteringMunitionsResearchDefName, StringComparison.Ordinal);

        /// <summary>补丁内部调用：记录 ResearchProjectDef.ResolveReferences postfix 已触发。</summary>
        public static void NotifyResolveReferencesPostfixObserved()
        {
            ResolveReferencesPostfixObserved = true;
        }

        /// <summary>
        /// 幂等校正 R11 的可选前置：按当前实际加载的 Def 计算期望列表，只有与现有可选前置不一致时才改写。
        /// 返回是否改动了 prerequisites；R11 不存在时返回 false（不改任何东西，由调用方/报告诊断）。
        /// 期望项与现有项一致（名称、数量、顺序都相同）时不重排、不重复添加。
        /// </summary>
        public static bool EnsureOptionalPrerequisites()
        {
            lock (Gate)
            {
                ResearchProjectDef? target = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(OrbitalMissileResearchDefName);
                if (target == null) return false;

                string[] desired = Evaluate(HasRadarBasis, HasLoiteringMunitions);
                List<ResearchProjectDef> prereqs = target.prerequisites ??= new List<ResearchProjectDef>();

                // 现有可选前置序列（含重复项）；与期望完全一致时不改动。
                var currentOptional = new List<string>();
                for (int i = 0; i < prereqs.Count; i++)
                {
                    ResearchProjectDef? p = prereqs[i];
                    if (p != null && IsOptionalPrerequisiteName(p.defName)) currentOptional.Add(p.defName);
                }
                if (currentOptional.Count == desired.Length)
                {
                    bool same = true;
                    for (int i = 0; i < desired.Length; i++)
                    {
                        if (!string.Equals(currentOptional[i], desired[i], StringComparison.Ordinal))
                        {
                            same = false;
                            break;
                        }
                    }
                    if (same) return false;
                }

                // 期望项必须能解析成 ResearchProjectDef（Evaluate 只按 HasResearchDef 得出，不应缺失）；
                // 若判定后 Def 被移除/改名，按硬失败抛出，不静默跳过。
                var desiredDefs = new List<ResearchProjectDef>(desired.Length);
                for (int i = 0; i < desired.Length; i++)
                {
                    ResearchProjectDef? dep = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(desired[i]);
                    if (dep == null)
                        throw new InvalidOperationException("可选前置 " + desired[i] + " 判定为存在但无法解析为 ResearchProjectDef。");
                    desiredDefs.Add(dep);
                }

                // 先移除全部可选前置（含重复/并存/期望之外的旧项），再按期望顺序追加到末尾；其它前置保持原相对顺序。
                for (int i = prereqs.Count - 1; i >= 0; i--)
                {
                    ResearchProjectDef? p = prereqs[i];
                    if (p != null && IsOptionalPrerequisiteName(p.defName)) prereqs.RemoveAt(i);
                }
                for (int i = 0; i < desiredDefs.Count; i++) prereqs.Add(desiredDefs[i]);
                return true;
            }
        }

        /// <summary>
        /// 诊断：R11 是否加载、当前前置、两个可选 Def 是否加载、规则结果与 ResolveReferences postfix 观察状态。
        /// 单行 UTF-8 文本，供调试菜单/详情窗口/日志复制；只读，不改任何 Def。
        /// </summary>
        public static string OptionalDependencyReport()
        {
            var sb = new StringBuilder();
            bool hasRadar = HasRadarBasis;
            bool hasLoitering = HasLoiteringMunitions;
            string[] desired = Evaluate(hasRadar, hasLoitering);
            ResearchProjectDef? target = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(OrbitalMissileResearchDefName);

            sb.Append("R11 ").Append(OrbitalMissileResearchDefName).Append("：");
            if (target == null)
            {
                sb.Append("未找到 ResearchProjectDef（检查 NFexp/1.7/Defs/ResearchProjectDefs/Aerospace.xml 是否加载）");
            }
            else
            {
                var names = new List<string>();
                int nullCount = 0;
                if (target.prerequisites != null)
                {
                    for (int i = 0; i < target.prerequisites.Count; i++)
                    {
                        ResearchProjectDef? p = target.prerequisites[i];
                        if (p == null)
                        {
                            nullCount++;
                            names.Add("<null>");
                        }
                        else
                        {
                            names.Add(p.defName);
                        }
                    }
                }
                sb.Append("已加载；当前前置=[").Append(string.Join(", ", names)).Append(']');
                if (nullCount > 0)
                    sb.Append("（含 ").Append(nullCount).Append(" 个空引用：检查 XML 是否引用未加载 Def）");
            }

            sb.Append("；可选 Def：").Append(RadarBasisResearchDefName).Append('=').Append(hasRadar ? "存在" : "不存在")
              .Append("，").Append(LoiteringMunitionsResearchDefName).Append('=').Append(hasLoitering ? "存在" : "不存在");
            sb.Append("；规则结果=").Append(desired.Length == 0 ? "不追加外部前置" : "仅追加 " + string.Join("、", desired));
            sb.Append("（有 ").Append(LoiteringMunitionsResearchDefName).Append(" 时只保留它，不叠加 ").Append(RadarBasisResearchDefName)
              .Append("；按实际加载 Def 判定，不依赖 packageId）");
            sb.Append("；ResearchProjectDef.ResolveReferences postfix 观察=").Append(ResolveReferencesPostfixObserved ? "已触发" : "未触发");
            return sb.ToString();
        }

        /// <summary>交接稿叫法（OptionalPrerequisiteReport）的别名，内容同 OptionalDependencyReport()。</summary>
        public static string OptionalPrerequisiteReport() => OptionalDependencyReport();
    }
}
