using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

/// <summary>
/// 地图外显示 Harmony 接入的真实 IL 检查（不启动游戏）：
/// · 相机 transpiler 必须在 1.7 当前 Assembly-CSharp 的 CameraDriver.Update 上恰好替换 rootPos.x / rootPos.z 两处 clamp；
/// · 三个补丁类必须落在 PioneerFramework.Ships* 命名空间内，才能被 ShipsHarmony 的命名空间过滤自动安装；
/// · 无游戏/无地图时 WidenX/WidenZ 必须严格回退原版 clamp（不抛异常）。
/// 这些不替代游戏内镜头/鼠标实测，只证明补丁形状与失败回退符合预期。
/// </summary>
public sealed class ShipMapCameraPatchTests
{
    private static Type PatchType(string name)
    {
        var type = typeof(ShipMapViewService).Assembly.GetType("PioneerFramework.Ships.Presentation." + name);
        Assert.NotNull(type);
        return type!;
    }

    [Fact]
    public void CameraTranspilerReplacesBothRootPosClampsOnTheLiveGameMethod()
    {
        Type patchType = PatchType("ShipMapCameraUpdatePatch");
        MethodInfo transpiler = patchType.GetMethod("Transpiler", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.NotNull(transpiler);
        MethodInfo update = AccessTools.Method(typeof(CameraDriver), nameof(CameraDriver.Update));
        Assert.NotNull(update);

        var original = PatchProcessor.GetOriginalInstructions(update).ToList();
        MethodInfo clamp = AccessTools.Method(typeof(UnityEngine.Mathf), nameof(UnityEngine.Mathf.Clamp),
            new[] { typeof(float), typeof(float), typeof(float) })!;
        int originalClamps = original.Count(c => c.Calls(clamp));
        Assert.True(originalClamps >= 2, "CameraDriver.Update should contain at least the two rootPos clamps.");

        var patched = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, new object[] { original })!).ToList();
        int xHooks = patched.Count(c => c.operand is MethodInfo m && m.DeclaringType == typeof(ShipMapViewService) && m.Name == nameof(ShipMapViewService.WidenX));
        int zHooks = patched.Count(c => c.operand is MethodInfo m && m.DeclaringType == typeof(ShipMapViewService) && m.Name == nameof(ShipMapViewService.WidenZ));
        Assert.Equal(1, xHooks);
        Assert.Equal(1, zHooks);
        // 仅两处 clamp 被替换，其余 IL（缩放/平移/抖动/记忆镜头）原样保留。
        Assert.Equal(originalClamps - 2, patched.Count(c => c.Calls(clamp)));
        Assert.Equal(original.Count, patched.Count);
    }

    [Fact]
    public void PatchClassesLiveWhereShipsHarmonyInstallsThem()
    {
        var assembly = typeof(ShipMapViewService).Assembly;
        string[] expected =
        {
            "PioneerFramework.Ships.Presentation.ShipMapCameraUpdatePatch",
            "PioneerFramework.Ships.Presentation.ShipMapNotifySwitchedMapPatch",
            "PioneerFramework.Ships.Presentation.ShipMapLowPriorityInputPatch"
        };
        var installed = assembly.GetTypes()
            .Where(t => t.Namespace != null && t.Namespace.StartsWith("PioneerFramework.Ships", StringComparison.Ordinal))
            .Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0)
            .Select(t => t.FullName)
            .ToArray();
        foreach (string name in expected)
            Assert.Contains(name, installed);
        // 三个补丁都必须有实际处理函数（Transpiler / Prefix / Postfix），避免空挂。
        Assert.NotNull(PatchType("ShipMapCameraUpdatePatch").GetMethod("Transpiler", BindingFlags.NonPublic | BindingFlags.Static));
        Assert.NotNull(PatchType("ShipMapNotifySwitchedMapPatch").GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static));
        Assert.NotNull(PatchType("ShipMapLowPriorityInputPatch").GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static));
    }

    [Fact]
    public void ClassProcessorInstallsAllThreePatchesLikeShipsHarmony()
    {
        // 与 ShipsHarmony 相同的安装路径（CreateClassProcessor(...).Patch()），验证类级 [HarmonyPatch] + 方法属性
        // 能被 Harmony 正确识别；测试结束立刻卸载，避免影响其它测试。
        var harmony = new Harmony("PioneerFramework.Tests.ShipMapView");
        try
        {
            foreach (string name in new[] { "ShipMapCameraUpdatePatch", "ShipMapNotifySwitchedMapPatch", "ShipMapLowPriorityInputPatch" })
                harmony.CreateClassProcessor(PatchType(name)).Patch();

            var camera = Harmony.GetPatchInfo(AccessTools.Method(typeof(CameraDriver), nameof(CameraDriver.Update)));
            Assert.NotNull(camera);
            Assert.Contains(camera.Transpilers, p => p.PatchMethod == PatchType("ShipMapCameraUpdatePatch").GetMethod("Transpiler", BindingFlags.NonPublic | BindingFlags.Static));

            var input = Harmony.GetPatchInfo(AccessTools.Method(typeof(RimWorld.MapInterface), nameof(RimWorld.MapInterface.HandleLowPriorityInput)));
            Assert.NotNull(input);
            Assert.Contains(input.Prefixes, p => p.PatchMethod == PatchType("ShipMapLowPriorityInputPatch").GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static));

            var switched = Harmony.GetPatchInfo(AccessTools.Method(typeof(RimWorld.MapInterface), nameof(RimWorld.MapInterface.Notify_SwitchedMap)));
            Assert.NotNull(switched);
            Assert.Contains(switched.Postfixes, p => p.PatchMethod == PatchType("ShipMapNotifySwitchedMapPatch").GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static));
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
        }
    }

    [Fact]
    public void WidenHooksStrictlyFallBackToVanillaWithoutAGameOrMap()
    {
        // 测试进程没有 Current.Game / Find.CurrentMap：必须返回原版 clamp，而不是异常或放宽值。
        Assert.Equal(30f, ShipMapViewService.WidenX(50f, 2f, 30f));
        Assert.Equal(2f, ShipMapViewService.WidenX(-50f, 2f, 30f));
        Assert.Equal(2f, ShipMapViewService.WidenZ(-50f, 2f, 30f));
        Assert.Equal(30f, ShipMapViewService.WidenZ(50f, 2f, 30f));
        Assert.Equal(16f, ShipMapViewService.WidenX(16f, 2f, 30f));
        Assert.False(ShipMapViewService.GetCameraBounds().widened);
        Assert.Contains("ShipMapView", ShipMapViewService.DescribeState());
        // 这些 API 在无游戏时也必须安全。
        ShipMapViewService.OnFrameUpdate();
        ShipMapViewService.HandleLowPriorityInput();
        ShipMapViewService.ClearFocus();
        ShipMapViewService.ClearSelection();
        ShipMapViewService.Refresh();
        Assert.Null(ShipMapViewService.SelectedPart);
        Assert.Equal(ShipViewMode.Interior, ShipMapViewService.GetMode());
        ShipMapViewService.SetMode(ShipViewMode.Exterior);
        Assert.Equal(ShipViewMode.Exterior, ShipMapViewService.GetMode());
        ShipMapViewService.SetMode(ShipViewMode.Interior);
        Assert.False(ShipMapViewService.FocusCraft(1));
        Assert.False(ShipMapViewService.FocusOrderItem(1, "missing"));
    }
}
