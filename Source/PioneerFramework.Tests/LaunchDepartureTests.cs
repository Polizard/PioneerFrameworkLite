using System.Linq;
using System.Reflection;
using HarmonyLib;
using PioneerFramework.Launch;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

public sealed class LaunchDepartureTests
{
    [Fact]
    public void LeavingRocketDrawsTheBodyAndForwardsTheMissingPostDrawOnce()
    {
        // 若游戏升级后 Skyfaller 改为调用组件，需要重新检查自绘入口，避免双重喷焰。
        var vanilla = AccessTools.DeclaredMethod(typeof(Skyfaller), "DrawAt");
        var original = PatchProcessor.GetOriginalInstructions(vanilla);
        Assert.DoesNotContain(original, i => i.operand is MethodInfo m &&
            (m.Name == "Comps_PostDraw" || m.Name == nameof(ThingComp.PostDraw)));

        var leaving = AccessTools.DeclaredMethod(typeof(PF_Skyfaller_Leaving), "DrawAt");
        var calls = PatchProcessor.GetOriginalInstructions(leaving);
        Assert.Single(calls.Where(i => i.Calls(vanilla)));
        Assert.Single(calls.Where(i => i.operand is MethodInfo m && m.Name == nameof(ThingComp.PostDraw)));
        Assert.Contains(calls, i => i.operand is MethodInfo m && m.IsGenericMethod &&
            m.GetGenericArguments().Contains(typeof(CompRocketExhaustTrail)));

        var exhaust = AccessTools.DeclaredMethod(typeof(CompRocketExhaustTrail), nameof(ThingComp.PostDraw));
        var render = PatchProcessor.GetOriginalInstructions(exhaust);
        Assert.Contains(render, i => i.operand is MethodInfo m &&
            m.DeclaringType == typeof(UnityEngine.Graphics) && m.Name == "DrawMesh");
        Assert.DoesNotContain(render, i => i.operand is MethodInfo m && m.Name == "CreateFleck");
    }
}
