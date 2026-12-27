using System.Reflection;
using HarmonyLib;
using PioneerFramework.Landing;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Presentation
{
    /// <summary>
    /// 让「区域」管理对话框（<see cref="Dialog_ManageAreas"/>）能进入飞船区域管理：
    /// · 原版 DoAreaRow 对 <see cref="Area_Ship"/> 会走 Expand/Shrink/Invert/Delete，全部绕过
    ///   <see cref="GameComponent_ShipRegistry"/>（Invert 直接改 innerGrid、Delete 留 dangling ShipRecord）⇒ 必须拦掉；
    /// · 这里给 Area_Ship 画一行自己的“管理”入口，并在对话框底部加“飞船区域…”按钮（没有船时也能新建）。
    /// 只改表现层，不改 Area_Ship/ShipRegistry 的规则。
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class ShipAreasAreaTabPatch
    {
        static ShipAreasAreaTabPatch()
        {
            var harmony = new Harmony("PioneerFramework.ShipAreasAreaTab");
            MethodInfo? row = AccessTools.Method(typeof(Dialog_ManageAreas), "DoAreaRow");
            if (row == null)
            {
                Log.Error("[PFL ShipArea] Dialog_ManageAreas.DoAreaRow not found; area-tab entry disabled.");
                return;
            }
            harmony.Patch(row, prefix: new HarmonyMethod(typeof(ShipAreasAreaTabPatch), nameof(AreaRowPrefix)));

            MethodInfo? contents = AccessTools.Method(typeof(Dialog_ManageAreas),
                nameof(Dialog_ManageAreas.DoWindowContents));
            if (contents == null)
            {
                Log.Error("[PFL ShipArea] Dialog_ManageAreas.DoWindowContents not found; bottom button disabled.");
                return;
            }
            harmony.Patch(contents, postfix: new HarmonyMethod(typeof(ShipAreasAreaTabPatch), nameof(ContentsPostfix)));
        }

        private static bool AreaRowPrefix(Rect rect, Area area)
        {
            if (area is not Area_Ship ship) return true;

            if (Mouse.IsOver(rect)) ship.MarkForDraw();   // 与活动区行一样：悬停即在地图上看格
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.y + 2f, 20f, 20f), ship.Color);
            Widgets.Label(new Rect(rect.x + 26f, rect.y, 240f, 24f), $"{ship.Label} [{ship.TrueCount}]");
            if (Widgets.ButtonText(new Rect(rect.x + 280f, rect.y, 80f, 24f), "PFL_ShipAreaManage".Translate()))
                Find.WindowStack.Add(new Window_ShipRegistry());
            return false;   // 原版 Expand/Shrink/Invert/Delete 一律不跑
        }

        private static void ContentsPostfix(Rect inRect)
        {
            if (Widgets.ButtonText(new Rect(0f, inRect.height - 34f, 250f, 30f),
                    "PFL_ShipAreasButton".Translate()))
                Find.WindowStack.Add(new Window_ShipRegistry());
        }
    }
}
