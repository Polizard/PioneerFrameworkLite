using HarmonyLib;
using RimWorld;

namespace PioneerFramework.Ships.Presentation
{
    /// <summary>
    /// 外部件拾取入口：MapInterface.HandleLowPriorityInput 的 prefix。
    /// 时机（原版 UIRoot_Play.UIRootOnGUI）：设计ator/targeter 已在 HandleMapClicks/SelectedProcessInput 处理，
    /// Selector 在本方法内部稍后才处理 → prefix 命中外部件时 Event.Use() 即可阻止地面选择；未命中不消费，原版照常。
    /// 规则在 ShipMapViewService / ShipViewCore；这里只转发。
    /// </summary>
    [HarmonyPatch(typeof(MapInterface), nameof(MapInterface.HandleLowPriorityInput))]
    internal static class ShipMapLowPriorityInputPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            ShipMapViewService.HandleLowPriorityInput();
        }
    }
}
