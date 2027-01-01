using System;
using HarmonyLib;
using NFexp.Research;
using Verse;

namespace NFexp.HarmonyPatches
{
    /// <summary>
    /// NFexp 的 Harmony 安装器（id 固定 "NewFrontierTeam.NFexp"）。
    /// 为什么需要它：游戏加载时序为
    ///   LoadAllActiveMods → CreateModClasses（实例化 Mod 子类）→ LoadModXML/ParseAndProcessXML（造 Def）
    ///   → AddAllInMods → ResolveAllReferences → … → StaticConstructorOnStartupUtility.CallAll()。
    /// 只在 [StaticConstructorOnStartup] 里装补丁会错过 ResearchProjectDef.ResolveReferences（R11 可选前置依赖它），
    /// 所以由 NFexpMod 构造时先调用 EnsurePatched()，[StaticConstructorOnStartup] 再幂等兜底。
    /// 安装等价于 Harmony.PatchAll(NFexp 程序集) 且只执行一次，覆盖程序集里全部 [HarmonyPatch] 类（含后续新增类）；
    /// 逐类隔离异常：失败只记 Log.ErrorOnce、不抛出，保证研究界面/游戏启动不因补丁失败崩溃（另见 GroundPatches 自行注册的显式补丁）。
    /// </summary>
    public static class NFexpPatchInstaller
    {
        public const string HarmonyId = "NewFrontierTeam.NFexp";

        private static readonly object Gate = new object();
        private static bool attempted;

        /// <summary>全部补丁类成功安装后为 true；有失败或尚未安装为 false。</summary>
        public static bool Patched { get; private set; }

        /// <summary>成功安装的补丁类数量。</summary>
        public static int InstalledPatchClasses { get; private set; }

        /// <summary>安装失败的补丁类数量。</summary>
        public static int FailedPatchClasses { get; private set; }

        /// <summary>最近一次安装失败的异常文本（成功时为空串），供调试/报告。</summary>
        public static string LastError { get; private set; } = "";

        /// <summary>
        /// 安装 NFexp 程序集内全部 [HarmonyPatch] 类；只尝试一次，重复调用直接返回当前状态，不会重复打补丁。
        /// 等价于 Harmony.PatchAll(assembly)，但逐类隔离异常：某个补丁类失败只记 Log.ErrorOnce 并继续安装其余类，
        /// 避免 lead 后续新增的 [HarmonyPatch] 类因一个坏补丁连带阻断研究门控补丁。
        /// </summary>
        public static bool EnsurePatched()
        {
            lock (Gate)
            {
                if (attempted) return Patched;
                attempted = true;
                InstalledPatchClasses = 0;
                FailedPatchClasses = 0;
                LastError = "";
                try
                {
                    var harmony = new Harmony(HarmonyId);
                    foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(NFexpPatchInstaller).Assembly))
                    {
                        if (type == null || type.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                        try
                        {
                            harmony.CreateClassProcessor(type).Patch();
                            InstalledPatchClasses++;
                        }
                        catch (Exception e)
                        {
                            FailedPatchClasses++;
                            LastError = type.FullName + ": " + e;
                            Log.ErrorOnce("[NFexp] Harmony 补丁类安装失败 " + type.FullName + "（其余补丁继续安装）：" + e,
                                0x4E464500 + (type.FullName?.GetHashCode() ?? 0));
                        }
                    }
                    Patched = FailedPatchClasses == 0;
                    Log.Message("[NFexp] Harmony 补丁安装完成（" + HarmonyId + "；成功 " + InstalledPatchClasses
                        + " 类 / 失败 " + FailedPatchClasses + " 类；仅安装一次）。");
                }
                catch (Exception e)
                {
                    Patched = false;
                    LastError = e.ToString();
                    Log.ErrorOnce("[NFexp] Harmony 补丁安装异常（" + HarmonyId + "；研究门控/可选前置可能未生效）：" + e, 0x4E4645FF);
                }
                return Patched;
            }
        }

        /// <summary>诊断：安装状态、成功/失败类数、Harmony id 与最后错误；只读。</summary>
        public static string StatusReport()
        {
            lock (Gate)
            {
                string state = !attempted
                    ? "尚未尝试安装"
                    : (Patched ? "已安装（成功 " + InstalledPatchClasses + " 类）" : "安装失败（成功 " + InstalledPatchClasses + " 类 / 失败 " + FailedPatchClasses + " 类）");
                return "Harmony（" + HarmonyId + "）：" + state
                    + (string.IsNullOrEmpty(LastError) ? "" : "；最后错误：" + LastError);
            }
        }
    }

    /// <summary>
    /// [StaticConstructorOnStartup] 幂等兜底：Def 全部加载并 Resolve 之后由游戏调用。
    /// 若 NFexpMod 已装过补丁则 EnsurePatched() 直接返回；随后做启动期 R11 可选前置校正
    /// （ResolveReferences postfix 正常时已做过；这里覆盖补丁安装前已解析/异常回退等情形）。
    /// 注意：NFexpMod 不得引用本类（否则会提前触发本静态构造，在 Def 加载前访问 DefDatabase）。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class NFexpHarmonyBootstrap
    {
        public const string HarmonyId = NFexpPatchInstaller.HarmonyId;

        static NFexpHarmonyBootstrap()
        {
            NFexpPatchInstaller.EnsurePatched();
            try { NFexp.Ground.StationDeploymentRules.EnsureRegistered(); }
            catch (Exception e) { Log.ErrorOnce("[NFexp] 首站部署规则启动期注册失败：" + e, 0x4E464534); }
            try { NFexp.UI.StationOperationsRules.EnsureRegistered(); }
            catch (Exception e) { Log.ErrorOnce("[NFexp] 站点运行入口启动期注册失败：" + e, 0x4E46543A); }
            try
            {
                OptionalPrerequisites.EnsureOptionalPrerequisites();
            }
            catch (Exception e)
            {
                Log.ErrorOnce("[NFexp] 启动期可选前置校正失败：" + e, 0x4E464511);
            }
        }
    }
}
