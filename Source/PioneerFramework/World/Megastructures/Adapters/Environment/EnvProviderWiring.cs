// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：8a28c7f
using System;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 把引擎侧的真实来源接到环境注册表（2026-11-28 S3）。
    ///
    /// 为什么分两层：`World/Megastructures/Core` 是 DATA 分区，门禁
    /// （`tools/check-stage-deps.ps1`）要求它 **不出现 `using Verse/UnityEngine/RimWorld`**。
    /// 所以 `WorldEnvProvider` / `DefEnvProvider` 只认委托；`Find.World`、`Find.TickManager`、
    /// `DefDatabase` 的读取全部留在这里（Adapters）。
    ///
    /// 幂等：provider 是静态实例，重复 <see cref="EnsureRegistered"/> 不算"两个 provider"
    /// （换世界 Reset 之后靠它挂回）。
    ///
    /// **契约错误边界**（2026-11-28）：Core 只抛纯异常 <see cref="ExpressionException"/>，
    /// 这里把它**立刻**升级成 <see cref="Diagnostics.Error"/>（`[PFL-ERROR]` 日志 +
    /// 标「环境变量」Faulted + 抛 <see cref="DiagnosticException"/>）。本文件是**唯一**
    /// 允许 catch `ExpressionException` 的地方（政策里的"诊断/边界"catch）；数据路径不许吞。
    /// </summary>
    internal static class EnvProviderWiring
    {
        /// <summary>诊断子系统名（<see cref="Diagnostics.Error"/> 的第一参数）。</summary>
        internal const string Subsystem = "环境变量";

        private static readonly WorldEnvProvider world = new WorldEnvProvider(ReadWorldSeed, ReadWorldTick);
        private static readonly DefEnvProvider defs = new DefEnvProvider(FindDefObject);

        private static readonly object indexGate = new object();
        private static readonly HashSet<string> rebuiltFor = new HashSet<string>(StringComparer.Ordinal);
        private static Dictionary<string, Def>? defIndex;

        internal static void EnsureRegistered()
        {
            // Core 的日志出口是委托：在这里接上真实出口（Core 不认识 Verse）。
            EnvironmentValues.MessageSink = Diagnostics.Message;
            try
            {
                EnvironmentValues.RegisterProvider(world);
                EnvironmentValues.RegisterProvider(defs);
            }
            catch (ExpressionException ex)
            {
                // 边界转换：稳定错误码原样作为 Diagnostics 的 code，用户日志里的 code 不变。
                // Diagnostics.Error 会抛（走不出去），所以这里**不会**把错误吞成"注册失败但继续"。
                Diagnostics.Error(Subsystem, ex.Code, new[] { ex.Message });
            }
        }

        /// <summary>
        /// 取值边界：引擎侧取环境量一律走这里，不要直接调 <see cref="EnvironmentValues.Require"/>。
        /// 缺失 ⇒ Core 抛纯异常 ⇒ 这里立刻升级成 <see cref="Diagnostics.Error"/>（不返回默认值、不吞）。
        /// </summary>
        internal static double Require(string name)
        {
            try
            {
                return EnvironmentValues.Require(name);
            }
            catch (ExpressionException ex)
            {
                Diagnostics.Error(Subsystem, ex.Code, new[] { ex.Message });
                throw; // Diagnostics.Error 必定抛出；这一行只让编译器知道不会正常返回。
            }
        }

        private static double? ReadWorldSeed()
        {
            World? current = Find.World;
            string? seedString = current?.info?.seedString;
            if (seedString == null)
            {
                return null;
            }
            // 1.7 的 WorldInfo 没有 int seed；seed = seedString 的无符号稳定哈希，
            // 与 CelestialWorldBootstrapHooks.BeginFreshWorld 的推导逐位一致。
            return unchecked((uint)GenText.StableStringHash(seedString));
        }

        private static double? ReadWorldTick()
        {
            if (Current.Game == null)
            {
                return null;
            }
            TickManager? manager = Find.TickManager;
            return manager == null ? null : manager.TicksGame;
        }

        private static object? FindDefObject(string defName)
        {
            if (string.IsNullOrEmpty(defName))
            {
                return null;
            }
            // 用户定稿的入口：DefDatabase<Def>（1.7 里按具体 Def 类型分库，基类库通常为空，
            // 所以下面再用"全部带数据库的 Def 类型"建一次索引兜底；不是静默兜底，是同一语义的查询路径）。
            Def? direct = DefDatabase<Def>.GetNamedSilentFail(defName);
            if (direct != null)
            {
                return direct;
            }

            lock (indexGate)
            {
                Dictionary<string, Def> index = defIndex ??= BuildDefIndex();
                if (index.TryGetValue(defName, out Def found))
                {
                    return found;
                }
                // 第一次查不到：可能 Def 刚在开发期重载过 —— 重建一次索引再判；仍没有就记负缓存，不再反复扫。
                if (!rebuiltFor.Add(defName))
                {
                    return null;
                }
                defIndex = index = BuildDefIndex();
                return index.TryGetValue(defName, out found) ? found : null;
            }
        }

        private static Dictionary<string, Def> BuildDefIndex()
        {
            var index = new Dictionary<string, Def>(StringComparer.Ordinal);
            try
            {
                foreach (Type defType in GenDefDatabase.AllDefTypesWithDatabases())
                {
                    try
                    {
                        foreach (Def def in GenDefDatabase.GetAllDefsInDatabaseForDef(defType))
                        {
                            if (def != null && !string.IsNullOrEmpty(def.defName))
                            {
                                index[def.defName] = def;
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // 单个 Def 数据库不可读：跳过（探测语义，不抛）
                    }
                }
            }
            catch (Exception)
            {
                // 反射失败不抛（同上）
            }
            return index;
        }
    }
}
