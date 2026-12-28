using System.Collections.Generic;
using HarmonyLib;
using NFexp.Debugging;
using RimWorld;
using Verse;

namespace NFexp.HarmonyPatches
{
    /// <summary>
    /// DEV 检查 Gizmo（交接稿 §4.1）：仅在 DevMode 且选中对象是 NF 对象（defName 以 DMSNF_ 开头或成品火箭 PF_FinishedAssemblyRocket）
    /// 时，在 Thing.GetGizmos 末尾追加一个「DEV 检查」按钮，打开统一诊断窗（Window_NFexpDiagnostics.OpenFor）。
    /// 由 NFexpPatchInstaller 对整个 NFexp 程序集 PatchAll 自动安装；不改 PFL 文件；关闭 DevMode 后不产出该 Gizmo。
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.GetGizmos))]
    public static class DebugInspectGizmoPatch
    {
        private static Command_Action? cachedCommand;
        private static Thing? cachedThing;

        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Thing __instance)
        {
            if (__result != null)
                foreach (Gizmo g in __result) yield return g;
            if (__instance == null || Current.Game == null) yield break;
            if ((__instance is Blueprint or Frame || __instance.def?.defName == Ground.FirstFlightPreset.FinishedRocketDef)
                && PioneerFramework.GroundAssembly.CompRocketAssembler.ForConstructionSite(__instance)?.parent?.TryGetComp<Ground.CompLaunchPad>() is { } pad)
                foreach (var command in UI.FlightDesk.Commands(pad.parent, "Project")) yield return command;
            if (!Prefs.DevMode) yield break;
            if (!NFexpDiagnostics.IsNfInspectable(__instance)) yield break;
            if (!ReferenceEquals(cachedThing, __instance) || cachedCommand == null)
            {
                Thing target = __instance;
                cachedThing = __instance;
                cachedCommand = new Command_Action
                {
                    defaultLabel = "DEV 检查",
                    defaultDesc = "NFexp 开发者检查：打开统一诊断窗（跟踪选中对象；按订单/箭/任务反查前后步骤；内部 ID/注入/重算仅 DevMode 显示）。",
                    icon = TexCommand.DesirePower,
                    action = () =>
                    {
                        if (!Prefs.DevMode) { Messages.Message("DEV 检查仅在开发者模式可用。", MessageTypeDefOf.RejectInput, false); return; }
                        Window_NFexpDiagnostics.OpenFor(target);
                    }
                };
            }
            yield return cachedCommand;
        }
    }
}
