using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships.Presentation
{
    /// <summary>
    /// 放宽地图镜头：只替换 CameraDriver.Update 里 rootPos.x / rootPos.z 两处 Mathf.Clamp，其余平移/缩放/抖动/记忆原样保留。
    ///
    /// 匹配依据是 1.7 实际 IL 形状（不是行号）：
    ///   ldflda CameraDriver::rootPos … ldarg.0; ldflda rootPos; ldfld Vector3::x|z; ldc.r4 2; … Find.CurrentMap … call Mathf::Clamp; stfld Vector3::x|z
    /// 即 Clamp(float,float,float) 调用后紧跟 stfld Vector3.x 或 Vector3.z，且前窗口内出现 rootPos 字段与 Find.get_CurrentMap。
    /// 两条都在 → 分别替换为 WidenX / WidenZ（由 Service 按当前地图外部件包围盒决定是否放宽，否则严格原版 Clamp）。
    /// 若未来游戏更新改了形状：记录错误并返回未修改的 IL（镜头退回原版），不抛异常拖垮 ShipsHarmony 的其它补丁。
    /// </summary>
    [HarmonyPatch(typeof(CameraDriver), nameof(CameraDriver.Update))]
    internal static class ShipMapCameraUpdatePatch
    {
        private const int LookbackWindow = 18;

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = instructions.ToList();
            MethodInfo? clamp = AccessTools.Method(typeof(Mathf), nameof(Mathf.Clamp), new[] { typeof(float), typeof(float), typeof(float) });
            FieldInfo? rootField = AccessTools.Field(typeof(CameraDriver), "rootPos");
            FieldInfo? xField = AccessTools.Field(typeof(Vector3), nameof(Vector3.x));
            FieldInfo? zField = AccessTools.Field(typeof(Vector3), nameof(Vector3.z));
            MethodInfo? widenX = AccessTools.Method(typeof(ShipMapViewService), nameof(ShipMapViewService.WidenX));
            MethodInfo? widenZ = AccessTools.Method(typeof(ShipMapViewService), nameof(ShipMapViewService.WidenZ));
            if (clamp == null || rootField == null || xField == null || zField == null || widenX == null || widenZ == null)
            {
                Log.Error("[PFL Ships] CameraDriver.Update clamp symbols missing; camera widening disabled (vanilla clamps kept).");
                return list;
            }

            var matches = new List<(int index, bool isX)>();
            for (int i = 0; i < list.Count; i++)
            {
                if (!list[i].Calls(clamp)) continue;
                if (i + 1 >= list.Count || list[i + 1].opcode != OpCodes.Stfld) continue;
                FieldInfo? stored = list[i + 1].operand as FieldInfo;
                bool isX = Equals(stored, xField);
                bool isZ = Equals(stored, zField);
                if (!isX && !isZ) continue;
                if (!PrecededByRootPosAndMap(list, i, rootField)) continue;
                matches.Add((i, isX));
            }
            int xCount = 0, zCount = 0;
            foreach ((int index, bool isX) in matches)
            {
                _ = index;
                if (isX) xCount++; else zCount++;
            }
            if (xCount != 1 || zCount != 1)
            {
                Log.Error("[PFL Ships] CameraDriver.Update clamp layout changed (rootPos.x=" + xCount + ", rootPos.z=" + zCount
                    + "); camera widening disabled, vanilla clamps kept.");
                return list;
            }
            foreach ((int index, bool isX) in matches)
            {
                list[index].opcode = OpCodes.Call;
                list[index].operand = isX ? widenX : widenZ;
            }
            return list;
        }

        private static bool PrecededByRootPosAndMap(List<CodeInstruction> list, int clampIndex, FieldInfo rootField)
        {
            int start = Math.Max(0, clampIndex - LookbackWindow);
            bool sawRoot = false;
            bool sawMap = false;
            for (int i = start; i < clampIndex; i++)
            {
                CodeInstruction ins = list[i];
                if ((ins.opcode == OpCodes.Ldfld || ins.opcode == OpCodes.Ldflda) && Equals(ins.operand, rootField)) sawRoot = true;
                if (ins.operand is MethodInfo mi && mi.Name == "get_CurrentMap" && mi.DeclaringType == typeof(Find)) sawMap = true;
            }
            return sawRoot && sawMap;
        }
    }

    /// <summary>
    /// 切图后立即重同步：原版 Notify_SwitchedMap 会恢复新图自己的 rememberedCameraPos（postfix 时已设置好），
    /// 若新图不放宽镜头（无可见外部件/关闭显示），把越界 rootPos 夹回地图内，避免把舰外视角带到殖民地。
    /// </summary>
    [HarmonyPatch(typeof(MapInterface), nameof(MapInterface.Notify_SwitchedMap))]
    internal static class ShipMapNotifySwitchedMapPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            ShipMapViewService.OnMapSwitched();
        }
    }
}
