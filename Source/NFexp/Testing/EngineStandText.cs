using System.Globalization;
using RimWorld;
using Verse;

namespace NFexp.Testing
{
    /// <summary>试车台玩家可见文本（统一走 Keyed 本地化；中英键集合同步）。</summary>
    public static class EngineStandText
    {
        public static string ProjectLabel(EngineTestProjectKind kind)
        {
            switch (kind)
            {
                case EngineTestProjectKind.Chemical: return "NFexp_EngineTest_Project_Chemical".Translate().ToString();
                case EngineTestProjectKind.Electric: return "NFexp_EngineTest_Project_Electric".Translate().ToString();
                default: return kind.ToString();
            }
        }

        public static string MaterialLabel(EngineTestMaterialKind kind)
        {
            switch (kind)
            {
                case EngineTestMaterialKind.Chemfuel: return "NFexp_EngineTest_Material_Chemfuel".Translate().ToString();
                case EngineTestMaterialKind.Steel: return "NFexp_EngineTest_Material_Steel".Translate().ToString();
                case EngineTestMaterialKind.Components: return "NFexp_EngineTest_Material_Components".Translate().ToString();
                default: return kind.ToString();
            }
        }

        public static string OutcomeLabel(EngineTestOutcome outcome)
        {
            switch (outcome)
            {
                case EngineTestOutcome.None: return "NFexp_EngineTest_Outcome_None".Translate().ToString();
                case EngineTestOutcome.Success: return "NFexp_EngineTest_Outcome_Success".Translate().ToString();
                case EngineTestOutcome.Fire: return "NFexp_EngineTest_Outcome_Fire".Translate().ToString();
                case EngineTestOutcome.Explosion: return "NFexp_EngineTest_Outcome_Explosion".Translate().ToString();
                case EngineTestOutcome.Detach: return "NFexp_EngineTest_Outcome_Detach".Translate().ToString();
                default: return outcome.ToString();
            }
        }

        /// <summary>把纯核阻塞原因翻译成玩家可读文本；detail 用于研究 defName / 配置错误 / 活动 defName，required/have 用于材料缺口。</summary>
        public static string BlockerText(EngineStandBlocker blocker, string detail = "", int required = 0, int have = 0)
        {
            switch (blocker)
            {
                case EngineStandBlocker.None: return "";
                case EngineStandBlocker.NoProject: return "NFexp_EngineTest_Block_NoProject".Translate().ToString();
                case EngineStandBlocker.InvalidConfig: return "NFexp_EngineTest_Block_InvalidConfig".Translate(detail).ToString();
                case EngineStandBlocker.InvalidMultiplier: return "NFexp_EngineTest_Block_InvalidMultiplier".Translate().ToString();
                case EngineStandBlocker.InvalidState: return "NFexp_EngineTest_Block_InvalidState".Translate().ToString();
                case EngineStandBlocker.ResearchLocked: return "NFexp_EngineTest_Block_ResearchLocked".Translate(detail).ToString();
                case EngineStandBlocker.MissingFuel: return "NFexp_EngineTest_Block_MissingFuel".Translate(required, have).ToString();
                case EngineStandBlocker.MissingSteel: return "NFexp_EngineTest_Block_MissingSteel".Translate(required, have).ToString();
                case EngineStandBlocker.MissingComponents: return "NFexp_EngineTest_Block_MissingComponents".Translate(required, have).ToString();
                case EngineStandBlocker.InventoryUnavailable: return "NFexp_EngineTest_Block_InventoryUnavailable".Translate().ToString();
                case EngineStandBlocker.StockNotEmpty: return "NFexp_EngineTest_Block_StockNotEmpty".Translate().ToString();
                case EngineStandBlocker.RuleMissing: return "NFexp_EngineTest_Block_RuleMissing".Translate(detail).ToString();
                case EngineStandBlocker.NoProgram: return "NFexp_EngineTest_Block_NoProgram".Translate().ToString();
                case EngineStandBlocker.NotWorking: return "NFexp_EngineTest_Block_NotWorking".Translate().ToString();
                default: return blocker.ToString();
            }
        }

        public static string CheckText(EngineStandCheck check)
        {
            if (check == null) return "";
            if (!check.Ok)
            {
                string detail = check.blocker == EngineStandBlocker.ResearchLocked ? check.detail : check.detail;
                return BlockerText(check.blocker, detail, check.required, check.have);
            }
            return "";
        }

        public static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        public static string Mul(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
