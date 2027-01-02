using System;
using HarmonyLib;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using Verse;

namespace NFexp.HarmonyPatches
{
    /// <summary>
    /// 只作用于 NFexp 建筑（装配中心 / 简易发射台 / 运载火箭发射工位）的 PFL 组装器补丁：
    /// · 装配中心只做设计，不能施工/一键完工/自带倒计时发射；
    /// · NF 发射工位不能用 PFL 窗口的一键直发（BeginLaunch/DoLaunch）或 DevMode 强制完工（ForceComplete/QuickAssembleDemoRocket）；
    ///   发射唯一入口 = NF LaunchCoordinator（值守/倒计时/检查/交接）。
    /// 对 PFL 自己的建筑完全不生效（不改变原版 PFL 行为）。
    /// 由于 StartBuild/BeginLaunch 有重载，这里用运行时 AccessTools.Method 显式注册，不使用 [HarmonyPatch] 特性。
    /// </summary>
    public static class NfBuildingRules
    {
        public const string CenterDefName = "DMSNF_AssemblyCenter";
        public const string SimplePadDefName = "DMSNF_SimpleLaunchPad";
        public const string OrbitalPadDefName = "DMSNF_LaunchPad";

        public static bool IsNfBuilding(CompRocketAssembler? comp)
        {
            string? defName = comp?.parent?.def?.defName;
            return defName == CenterDefName || defName == SimplePadDefName || defName == OrbitalPadDefName;
        }

        public static bool IsCenter(CompRocketAssembler? comp) => comp?.parent?.def?.defName == CenterDefName;
    }

    public static class NfGroundPatches
    {
        public const string HarmonyId = "NewFrontierTeam.NFexp.Ground";
        private static bool applied;

        public static void Apply(Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            if (applied) return;
            applied = true;

            Type t = typeof(CompRocketAssembler);
            Type byRefString = typeof(string).MakeByRefType();
            Type catalogLookup = typeof(Func<string, ShipPartDef>);

            PatchOrLog(harmony, AccessTools.Method(t, "StartBuild", new[] { byRefString }),
                prefix: nameof(Prefix_StartBuildCenter));
            PatchOrLog(harmony, AccessTools.Method(t, "StartBuild", new[] { byRefString, catalogLookup }),
                prefix: nameof(Prefix_StartBuildCenter));
            PatchOrLog(harmony, AccessTools.Method(t, "BeginLaunch", new[] { byRefString, catalogLookup }),
                prefix: nameof(Prefix_BeginLaunch));
            PatchOrLog(harmony, AccessTools.Method(t, "DoLaunch", Type.EmptyTypes),
                prefix: nameof(Prefix_DoLaunch));
            PatchOrLog(harmony, AccessTools.Method(t, "ForceComplete", Type.EmptyTypes),
                prefix: nameof(Prefix_ForceComplete));
            PatchOrLog(harmony, AccessTools.Method(t, "QuickAssembleDemoRocket", new[] { byRefString }),
                prefix: nameof(Prefix_QuickAssembleDemoRocket));
        }

        private static void PatchOrLog(Harmony harmony, System.Reflection.MethodInfo? target, string prefix)
        {
            if (target == null)
            {
                Log.Error("[NFexp] GroundPatches 找不到 PFL 目标方法（" + prefix + "）；NF 工位防绕过补丁未生效，请核对 PFL 版本。");
                return;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(NfGroundPatches), prefix));
        }

        // 装配中心：禁止 StartBuild（只做设计/下单）。
        public static bool Prefix_StartBuildCenter(CompRocketAssembler __instance, out string reason, ref bool __result)
        {
            reason = "";
            try
            {
                if (NfBuildingRules.IsNfBuilding(__instance) && __instance != NFexp.Ground.AerospaceGroundService.AuthorizedSite)
                {
                    reason = "NFexp_UI_UseCenter".Translate();
                    __result = false;
                    return false;
                }
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] GroundPatches.StartBuild prefix: " + e, 0x4E464533);
            }
            return true;
        }

        // NF 工位：禁止 PFL 一键直发（BeginLaunch）。
        public static bool Prefix_BeginLaunch(CompRocketAssembler __instance, out string reason, ref bool __result)
        {
            reason = "";
            try
            {
                if (NfBuildingRules.IsNfBuilding(__instance))
                {
                    reason = "NFexp 发射工位已禁用 PFL 一键直发：请由发射控制台/地面发射控制面板执行「准备并发射」（操作员值守、倒计时、检查与交接自动程序）。";
                    __result = false;
                    return false;
                }
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] GroundPatches.BeginLaunch prefix: " + e, 0x4E464535);
            }
            return true;
        }

        // 装配中心的 StartBuild 已拦；DoLaunch 为私有兜底（仅 NF 建筑）。
        public static bool Prefix_DoLaunch(CompRocketAssembler __instance)
        {
            try
            {
                if (NfBuildingRules.IsNfBuilding(__instance))
                {
                    Log.Warning("[NFexp] 拦截了 NF 建筑上的 PFL 直发 DoLaunch；发射必须走 LaunchCoordinator。");
                    return false;
                }
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] GroundPatches.DoLaunch prefix: " + e, 0x4E464536);
            }
            return true;
        }

        // 禁止 DevMode 强制完工绕过工时（仅 NF 建筑）。
        public static bool Prefix_ForceComplete(CompRocketAssembler __instance)
        {
            try
            {
                if (NfBuildingRules.IsNfBuilding(__instance))
                {
                    Log.Warning("[NFexp] 拦截了 NF 工位上的 PFL 强制完工（ForceComplete）；请由殖民者按原版施工/工时完成。");
                    return false;
                }
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] GroundPatches.ForceComplete prefix: " + e, 0x4E464537);
            }
            return true;
        }

        public static bool Prefix_QuickAssembleDemoRocket(CompRocketAssembler __instance, out string reason, ref bool __result)
        {
            reason = "";
            try
            {
                if (NfBuildingRules.IsNfBuilding(__instance))
                {
                    reason = "NFexp 工位不提供「一键装填并完工」；请由殖民者搬运/施工，或使用调试菜单的测试场流程。";
                    __result = false;
                    return false;
                }
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] GroundPatches.QuickAssembleDemoRocket prefix: " + e, 0x4E464538);
            }
            return true;
        }
    }

    /// <summary>启动期应用 NF 地面防绕过补丁（与 research-ui-dev 的研究补丁独立注册；幂等）。</summary>
    [StaticConstructorOnStartup]
    public static class NfGroundPatchesBootstrap
    {
        static NfGroundPatchesBootstrap()
        {
            try
            {
                NfGroundPatches.Apply(new Harmony(NfGroundPatches.HarmonyId));
            }
            catch (Exception e)
            {
                Log.Error("[NFexp] NfGroundPatches 初始化失败：" + e);
            }
        }
    }
}
