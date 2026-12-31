using System;
using System.Reflection;
using HarmonyLib;
using NFexp.Research;
using NFexp.UI;
using RimWorld;
using UnityEngine;
using Verse;

namespace NFexp.HarmonyPatches
{
    /// <summary>
    /// 研究门控/研究窗口补丁（只作用于 NFexp 航天节点）：
    ///   · ResearchProjectDef.CanStartNow getter postfix：门控未满足时把原版可用判定压成 false；
    ///   · ResearchManager.SetCurrentProject prefix：任何来源真正切换研究前再验一次，拒绝并提示缺口；
    ///   · MainTabWindow_Research.DrawStartButton prefix：锁定态显示 Locked + 缺口/取得办法（tooltip），点击打开 12 节点详情窗；
    ///   · MainTabWindow_Research.DrawProjectPrimaryInfo postfix：追加数据/记录/研究台/前置/缺口与取得办法；
    ///   · ResearchProjectDef.ResolveReferences postfix：R11 可选前置按实际加载 Def 幂等校正（不依赖 packageId）。
    /// 规则在 ResearchGate/ResearchGateCore；补丁只做入口/UI 适配。异常一律 Log.ErrorOnce 并回退原版行为。
    /// </summary>
    internal static class ResearchWindowAccess
    {
        private static FieldInfo? selectedProjectField;

        /// <summary>读取 MainTabWindow_Research.selectedProject（protected 字段）；字段缺失按硬失败抛出。</summary>
        public static ResearchProjectDef? SelectedProject(MainTabWindow_Research? window)
        {
            if (window == null) return null;
            FieldInfo? field = selectedProjectField;
            if (field == null)
            {
                field = AccessTools.Field(typeof(MainTabWindow_Research), "selectedProject");
                if (field == null)
                    throw new MissingFieldException(typeof(MainTabWindow_Research).FullName, "selectedProject");
                selectedProjectField = field;
            }
            return field.GetValue(window) as ResearchProjectDef;
        }
    }

    /// <summary>原版 CanStartNow 的 postfix：NF 节点且原版判定为可开始时，改用研究门控复核；不满足则压成 false。</summary>
    [HarmonyPatch(typeof(ResearchProjectDef), nameof(ResearchProjectDef.CanStartNow), MethodType.Getter)]
    internal static class ResearchProjectDefCanStartNowPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ResearchProjectDef __instance, ref bool __result)
        {
            if (__instance == null || !__result) return;
            try
            {
                if (!ResearchGate.IsGated(__instance)) return;
                if (string.Equals(__instance.defName, OptionalPrerequisites.OrbitalMissileResearchDefName, StringComparison.Ordinal))
                    OptionalPrerequisites.EnsureOptionalPrerequisites();
                ResearchGateResult gate = ResearchGate.Evaluate(__instance, AerospaceProgram.Instance);
                if (!gate.CanStart) __result = false;
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] ResearchProjectDef.CanStartNow 门控异常（保留原版判定）：" + e, 0x4E465201);
            }
        }
    }

    /// <summary>原版 SetCurrentProject 的 prefix：NF 节点未完成且门控不通过时提示缺口并拒绝切换；停止研究/其它项目/已完成放行。</summary>
    [HarmonyPatch(typeof(ResearchManager), nameof(ResearchManager.SetCurrentProject))]
    internal static class ResearchManagerSetCurrentProjectPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ResearchProjectDef proj)
        {
            if (proj == null) return true;
            try
            {
                if (!ResearchGate.IsGated(proj)) return true;
                if (string.Equals(proj.defName, OptionalPrerequisites.OrbitalMissileResearchDefName, StringComparison.Ordinal))
                    OptionalPrerequisites.EnsureOptionalPrerequisites();
                if (proj.IsFinished) return true;
                ResearchGateResult gate = ResearchGate.Evaluate(proj, AerospaceProgram.Instance);
                if (gate.CanStart) return true;
                Messages.Message(ResearchDetailWindow.Brief(gate), MessageTypeDefOf.RejectInput, false);
                return false;
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] ResearchManager.SetCurrentProject 门控异常（放行原版）：" + e, 0x4E465202);
                return true;
            }
        }
    }

    /// <summary>
    /// 原版 DrawStartButton 的 prefix：非 NF/未选中/已完成/当前项目/原版可开始 → 走原版；
    /// 否则自己画锁定框（Locked + 缺口/取得办法；tooltip 与点击详情），返回 false 且保存恢复 Text/GUI 状态。
    /// </summary>
    [HarmonyPatch(typeof(MainTabWindow_Research), "DrawStartButton")]
    internal static class MainTabWindowResearchDrawStartButtonPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(MainTabWindow_Research __instance, Rect startButRect)
        {
            try
            {
                ResearchProjectDef? proj = ResearchWindowAccess.SelectedProject(__instance);
                if (proj == null || !ResearchGate.IsGated(proj)) return true;
                if (proj.IsFinished) return true;
                if (Find.ResearchManager != null && Find.ResearchManager.IsCurrentProject(proj)) return true;
                // 原版可开始（我们的 CanStartNow postfix 已复核过门控）→ 原版按钮
                if (proj.CanStartNow) return true;

                ResearchGateResult gate = ResearchGate.Evaluate(proj, AerospaceProgram.Instance);
                // 门控本身全过、但原版还有其它锁定条件（如隐藏/科技蓝图/机械师）→ 交给原版列出原因
                if (gate.CanStart) return true;

                DrawLockedButton(startButRect, gate);
                return false;
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] MainTabWindow_Research.DrawStartButton 锁定按钮异常（回退原版）：" + e, 0x4E465203);
                return true;
            }
        }

        private static void DrawLockedButton(Rect startButRect, ResearchGateResult gate)
        {
            if (Widgets.ButtonText(startButRect, FlightDesk.T("Missing") + "  ·  " + gate.reasons.Count))
                ResearchDetailWindow.Focus(gate.input.researchDefName);
            TooltipHandler.TipRegion(startButRect, ResearchDetailWindow.Brief(gate));
        }

    }

    /// <summary>
    /// 原版 DrawProjectPrimaryInfo 的 postfix：在标题/描述/前置线之后追加 NF 详情
    /// （数据进度、专项记录、研究台、前置、缺口与取得办法），并提供打开 12 节点详情窗的入口。
    /// </summary>
    [HarmonyPatch(typeof(MainTabWindow_Research), "DrawProjectPrimaryInfo")]
    internal static class MainTabWindowResearchDrawProjectPrimaryInfoPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MainTabWindow_Research __instance, Rect rect, ref float y)
        {
            try
            {
                ResearchProjectDef? proj = ResearchWindowAccess.SelectedProject(__instance);
                if (proj == null || !ResearchGate.IsGated(proj)) return;
                ResearchGateResult gate = ResearchGate.Evaluate(proj, AerospaceProgram.Instance);
                AppendPrimaryInfo(rect, ref y, ResearchDetailWindow.Brief(gate), proj.defName);
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] MainTabWindow_Research.DrawProjectPrimaryInfo 详情追加异常（保持原版）：" + e, 0x4E465204);
            }
        }

        private static void AppendPrimaryInfo(Rect rect, ref float y, string text, string name)
        {
            TextAnchor anchor = Text.Anchor;
            GameFont font = Text.Font;
            bool wordWrap = Text.WordWrap;
            Color color = GUI.color;
            try
            {
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.WordWrap = true;
                GUI.color = Color.white;

                Widgets.DrawLineHorizontal(0f, y, rect.width, Color.gray);
                y += 6f;
                Widgets.Label(0f, ref y, rect.width, text);
                y += 4f;

                Text.Font = GameFont.Small;
                if (Widgets.ButtonText(new Rect(0f, y, rect.width, 24f), FlightDesk.T("ResearchInfo")))
                    ResearchDetailWindow.Focus(name);
                y += 28f;
            }
            finally
            {
                Text.Anchor = anchor;
                Text.Font = font;
                Text.WordWrap = wordWrap;
                GUI.color = color;
            }
        }
    }

    /// <summary>
    /// ResearchProjectDef.ResolveReferences 的 postfix：记录 postfix 已生效；R11 解析完成后按当前实际加载的
    /// ResearchProjectDef 幂等校正可选前置（首次加载与热重载都会走到；所有 mod 的 Def 此时已加入 DefDatabase）。
    /// </summary>
    [HarmonyPatch(typeof(ResearchProjectDef), nameof(ResearchProjectDef.ResolveReferences))]
    internal static class ResearchProjectDefResolveReferencesPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ResearchProjectDef __instance)
        {
            try
            {
                if (__instance == null) return;
                OptionalPrerequisites.NotifyResolveReferencesPostfixObserved();
                if (!string.Equals(__instance.defName, OptionalPrerequisites.OrbitalMissileResearchDefName, StringComparison.Ordinal)) return;
                OptionalPrerequisites.EnsureOptionalPrerequisites();
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] ResearchProjectDef.ResolveReferences 可选前置补丁异常：" + e, 0x4E465205);
            }
        }
    }
}
