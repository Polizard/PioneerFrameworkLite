using HarmonyLib;
using RimWorld;
using System;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 原版事件 → 自动归属的 Harmony 接入点。每个补丁只做转发，不含规则；
    /// 规则在纯核 CraftOwnershipRules，运行时动作在 CraftOwnershipService。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class ShipsHarmony
    {
        private static readonly AccessTools.FieldRef<TerrainGrid, Map> TerrainGridMap =
            AccessTools.FieldRefAccess<TerrainGrid, Map>("map");

        static ShipsHarmony()
        {
            var harmony = new Harmony("PioneerFramework.Ships");
            // 只安装 Ships 命名空间内的补丁，避免与 GroundAssemblyHarmony 的全程序集 PatchAll 双重安装。
            foreach (Type type in typeof(ShipsHarmony).Assembly.GetTypes())
            {
                if (type == null || type.Namespace == null) continue;
                if (!type.Namespace.StartsWith("PioneerFramework.Ships", StringComparison.Ordinal)) continue;
                if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                harmony.CreateClassProcessor(type).Patch();
            }
        }

        internal static Map? MapOf(TerrainGrid grid) => grid == null ? null : TerrainGridMap(grid);
    }

    [HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.SetTerrain))]
    internal static class TerrainGridSetTerrainPatch
    {
        private static void Prefix(TerrainGrid __instance, IntVec3 c, ref TerrainDef __state)
        {
            __state = __instance.TerrainAt(c);
        }

        private static void Postfix(TerrainGrid __instance, IntVec3 c, TerrainDef newTerr, TerrainDef __state)
        {
            CraftOwnershipService.OnTerrainChanged(ShipsHarmony.MapOf(__instance), c, __state, newTerr);
        }
    }

    [HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.RemoveTopLayer))]
    internal static class TerrainGridRemoveTopLayerPatch
    {
        private static void Prefix(TerrainGrid __instance, IntVec3 c, ref TerrainDef __state)
        {
            __state = __instance.TerrainAt(c);
        }

        private static void Postfix(TerrainGrid __instance, IntVec3 c, TerrainDef __state)
        {
            CraftOwnershipService.OnTerrainChanged(ShipsHarmony.MapOf(__instance), c, __state, __instance.TerrainAt(c));
        }
    }

    [HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.PlaceBlueprintForBuild))]
    internal static class GenConstructPlaceBlueprintPatch
    {
        private static void Postfix(Blueprint_Build __result)
        {
            CraftOwnershipService.OnBlueprintPlaced(__result);
        }
    }

    [HarmonyPatch(typeof(Blueprint), nameof(Blueprint.TryReplaceWithSolidThing))]
    internal static class BlueprintTryReplacePatch
    {
        private static void Prefix(Blueprint __instance)
        {
            CraftOwnershipService.MarkBlueprintConverting(__instance);
        }

        private static void Postfix(Blueprint __instance)
        {
            CraftOwnershipService.ClearBlueprintConverting(__instance);
        }
    }

    [HarmonyPatch(typeof(Blueprint), nameof(Blueprint.DeSpawn))]
    internal static class BlueprintDeSpawnPatch
    {
        private static void Prefix(Blueprint __instance)
        {
            CraftOwnershipService.OnBlueprintDespawning(__instance);
        }

        private static void Postfix(Blueprint __instance)
        {
            CraftOwnershipService.ClearBlueprintConverting(__instance);
        }
    }

    [HarmonyPatch(typeof(Frame), nameof(Frame.CompleteConstruction))]
    internal static class FrameCompleteConstructionPatch
    {
        private static void Prefix(Frame __instance)
        {
            CraftOwnershipService.MarkFrameCompleting(__instance);
        }

        private static void Postfix(Frame __instance)
        {
            CraftOwnershipService.ClearFrameCompleting(__instance);
        }
    }

    [HarmonyPatch(typeof(Frame), nameof(Frame.Destroy))]
    internal static class FrameDestroyPatch
    {
        private static void Prefix(Frame __instance)
        {
            CraftOwnershipService.OnFrameDespawning(__instance);
        }
    }
}
