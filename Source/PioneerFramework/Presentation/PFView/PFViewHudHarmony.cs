using System;
using HarmonyLib;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 安装 PFView 宿主 HUD/键盘屏蔽补丁。此前由 GroundAssemblyHarmony 的全程序集 PatchAll 顺带安装；
    /// 各分组改为只装自身命名空间后，这里显式接管这 4 个补丁，保持行为不变。
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class PFViewHudHarmony
    {
        static PFViewHudHarmony()
        {
            var harmony = new Harmony("PioneerFramework.PFViewHud");
            harmony.CreateClassProcessor(typeof(Patch_PFView_HideMapHud)).Patch();
            harmony.CreateClassProcessor(typeof(Patch_PFView_HideMapHudAfterTabs)).Patch();
            harmony.CreateClassProcessor(typeof(Patch_PFView_HideAlerts)).Patch();
            harmony.CreateClassProcessor(typeof(Patch_PFView_BlockHostKeyboard)).Patch();
        }
    }
}
