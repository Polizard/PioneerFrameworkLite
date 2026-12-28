using System.Collections.Generic;
using NFexp.Ground;
using NFexp.UI;
using Verse;

namespace NFexp.HarmonyPatches;

/// <summary>保留外部模组的入口。预设、对接与补给统一在装配中心确认，避免为中心追加第二套命令。</summary>
public static class AssemblyCenterExtras
{
    public static IEnumerable<Gizmo> Build(CompAssemblyCenter center)
    {
        if (center?.parent is not { } parent) yield break;
        foreach (var command in FlightDesk.Commands(parent, "Design")) yield return command;
    }
}
