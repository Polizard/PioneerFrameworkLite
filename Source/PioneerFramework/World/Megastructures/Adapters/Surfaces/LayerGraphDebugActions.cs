// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：d76cb84
using LudeonTK;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 图层图导航的**通用**调试入口（不针对任何具体巨构）：
    /// 沿 `zoomInToLayer / zoomOutToLayer` 走一步。
    ///
    /// 存在理由：原版换层靠"缩到最远高度"触发（`num2 &gt; 1100`），一旦那条输入路径因为
    /// 窗口/渲染状态没触发，就分不清"图没接好"还是"输入没到"。这两个动作**只做图这一半**，
    /// 所以能一眼判定：动作能换层 = 图对；不能换 = 图错。
    /// </summary>
    internal static class LayerGraphDebugActions
    {
        [DebugAction("PFL", "层图·缩出（跟随 zoomOutToLayer）",
            allowedGameStates = AllowedGameStates.Playing)]
        private static void DebugStepOutward()
        {
            Step(outward: true);
        }

        [DebugAction("PFL", "层图·缩进（跟随 zoomInToLayer）",
            allowedGameStates = AllowedGameStates.Playing)]
        private static void DebugStepInward()
        {
            Step(outward: false);
        }

        private static void Step(bool outward)
        {
            PlanetLayer? layer = Find.WorldSelector?.SelectedLayer;
            if (layer == null)
            {
                Log.Warning("[PFL LayerGraph] 没有选中层");
                return;
            }
            PlanetLayer? next = outward ? layer.zoomOutToLayer : layer.zoomInToLayer;
            if (next == null)
            {
                Log.Message("[PFL LayerGraph] #" + layer.LayerID + " 没有" + (outward ? "外层" : "内层")
                            + "（zoomIn=#" + Describe(layer.zoomInToLayer) + " zoomOut=#" + Describe(layer.zoomOutToLayer) + "）");
                return;
            }
            PlanetLayer.Selected = next;
            WorldNativeCamera.NormalizeAltitudeForLayerSwitch(Find.WorldCameraDriver, layer, next);
            Log.Message("[PFL LayerGraph] #" + layer.LayerID + " → #" + next.LayerID
                        + " def=" + (next.Def?.defName ?? "?") + " r=" + next.Radius.ToString("F0")
                        + "（已沿 " + (outward ? "zoomOutToLayer" : "zoomInToLayer") + " 切换）");
        }

        private static string Describe(PlanetLayer? layer)
            => layer == null ? "无" : layer.LayerID.ToString();
    }
}
