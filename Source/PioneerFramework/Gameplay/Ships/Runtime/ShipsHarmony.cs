using HarmonyLib;
using RimWorld;
using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 原版事件 → 自动归属/甲板邻接施工的 Harmony 接入点。每个补丁只做转发，不含规则；
    /// 规则在纯核 CraftOwnershipRules / StationDeckExpansionCore，运行时动作在
    /// CraftOwnershipService / StationDeckExpansionService。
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
            // T7：基座地形（isFoundation）在 SetTerrain 内会转交 SetFoundation；由 SetFoundation 补丁统一转发，避免双触发。
            if (newTerr != null && newTerr.isFoundation) return;
            TerrainDef? now = __instance.TerrainAt(c);
            if (ReferenceEquals(now, __state)) return;
            CraftOwnershipService.OnTerrainChanged(ShipsHarmony.MapOf(__instance), c, __state, now);
        }
    }

    [HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.SetFoundation))]
    internal static class TerrainGridSetFoundationPatch
    {
        private static void Prefix(TerrainGrid __instance, IntVec3 c, ref TerrainDef __state)
        {
            __state = __instance.TerrainAt(c);
        }

        private static void Postfix(TerrainGrid __instance, IntVec3 c, TerrainDef newTerr, TerrainDef __state)
        {
            // T7：原版 Frame.CompleteConstruction 对基座地形直接调用 SetFoundation（不经过 SetTerrain），
            // 原本没有任何事件转发 ⇒ 新甲板完工/归属永远不落账。仅当实际生效时转发。
            TerrainDef? now = __instance.TerrainAt(c);
            if (!ReferenceEquals(now, newTerr)) return;
            CraftOwnershipService.OnTerrainChanged(ShipsHarmony.MapOf(__instance), c, __state, now);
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
            // 基座地形会转交 RemoveFoundation；由 RemoveFoundation 补丁统一转发。
            if (__state != null && __state.isFoundation) return;
            TerrainDef? now = __instance.TerrainAt(c);
            if (ReferenceEquals(now, __state)) return;
            CraftOwnershipService.OnTerrainChanged(ShipsHarmony.MapOf(__instance), c, __state, now);
        }
    }

    [HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.RemoveFoundation))]
    internal static class TerrainGridRemoveFoundationPatch
    {
        private static void Prefix(TerrainGrid __instance, IntVec3 c, ref TerrainDef __state)
        {
            __state = __instance.TerrainAt(c);
        }

        private static void Postfix(TerrainGrid __instance, IntVec3 c, TerrainDef __state)
        {
            // T7：拆基座甲板恢复下层（Space）后必须清归属格；原版 JobDriver_RemoveFoundation 直调 RemoveFoundation。
            TerrainDef? now = __instance.TerrainAt(c);
            if (ReferenceEquals(now, __state)) return;
            CraftOwnershipService.OnTerrainChanged(ShipsHarmony.MapOf(__instance), c, __state, now);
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

    // ── T7：站用甲板整片拖出 / 逐格放置的邻接与待施工清单接线 ─────────────

    [HarmonyPatch(typeof(Designator), nameof(Designator.DesignateMultiCell))]
    internal static class DesignatorDesignateMultiCellPatch
    {
        private static void Prefix(Designator __instance, IEnumerable<IntVec3> cells)
        {
            if (__instance is Designator_Build build)
                StationDeckExpansionService.BeginDesignationBatch(build, cells);
        }

        private static void Postfix(Designator __instance)
        {
            StationDeckExpansionService.EndDesignationBatch(__instance as Designator_Build);
        }
    }

    [HarmonyPatch(typeof(Designator_Build), nameof(Designator_Build.DesignateSingleCell))]
    internal static class DesignatorBuildDesignateSingleCellPatch
    {
        private static bool Prefix(Designator_Build __instance, IntVec3 c)
            => StationDeckExpansionService.AllowDesignateSingleCell(__instance, c);
    }
}
