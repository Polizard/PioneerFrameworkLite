using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NFexp.UI;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using Verse;

namespace NFexp.HarmonyPatches;

// 只调整编辑器的显示分类，保留原目录和零件的真实 category。
[HarmonyPatch(typeof(Window_RocketAssemblerC), "DrawWorkbenchCatalog")]
public static class AssemblyCatalog
{
    public static string[] Labels() => labels ??= new[] { "All", "Engines", "Tanks", "Structure",
        "Control", "Bays", "Systems", "Weapons", "Other" }.Select(k => FlightDesk.T("Shelf"+k)).ToArray();
    static string[]? labels;

    public static int Shelf(string? category) => category switch
    {
        "thruster" or "rcs" => 1,
        "tank" or "rcs-tank" => 2,
        "stage" or "hull" => 3,
        "control" => 4,
        "cargo" or "payload-bay" => 5,
        "cabin" or "reactor" or "battery" or "radiator" => 6,
        "weapon" => 7,
        _ => 8
    };

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var field = AccessTools.Field(typeof(Window_RocketAssemblerC), "ShelfCategories");
        var labelsMethod = AccessTools.Method(typeof(AssemblyCatalog),nameof(Labels));
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Ldsfld && instruction.operand is FieldInfo f && f == field)
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = labelsMethod;
            }
            yield return instruction;
        }
    }
}

[HarmonyPatch(typeof(Window_RocketAssemblerC), "FilteredCatalog")]
public static class AssemblyCategoryFilter
{
    public static void Postfix(int ___shelfCategory, List<ShipPartDef> ___catalogCache, ref List<ShipPartDef> __result)
    {
        if (___shelfCategory >= 5 && ___shelfCategory < AssemblyCatalog.Labels().Length)
            __result = ___catalogCache.Where(part => AssemblyCatalog.Shelf(part.category)==___shelfCategory).ToList();
    }
}