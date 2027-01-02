using System.Reflection;
using System;
using HarmonyLib;
using Verse;

namespace PioneerFramework.GroundAssembly
{
    [StaticConstructorOnStartup]
    public static class GroundAssemblyHarmony
    {
        static GroundAssemblyHarmony()
        {
            // 只安装 GroundAssembly 命名空间内的补丁；原先的 PatchAll(全程序集) 会连带安装
            // Ships/PFView 等其它分组的 [HarmonyPatch]，与各自安装器重复。
            var harmony = new Harmony("PioneerFramework.GroundAssembly");
            foreach (Type type in typeof(GroundAssemblyHarmony).Assembly.GetTypes())
            {
                if (type == null || type.Namespace == null) continue;
                if (!type.Namespace.StartsWith("PioneerFramework.GroundAssembly", StringComparison.Ordinal)) continue;
                if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                harmony.CreateClassProcessor(type).Patch();
            }
        }
    }
}
