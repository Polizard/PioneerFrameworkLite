// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：8a28c7f
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 环境量取值来源（2026-11-28 S3，用户定稿见 `文档\巨构_格数据体_声明schema草案.txt` §九.1）。
    ///
    /// **前缀命名空间由 provider 自己给**，框架不内置"允许的变量名"清单：
    /// 注册一个 `Prefix = "face."` 的 provider 后，所有 `face.*` 名字都归它解释；
    /// 它按自己的语义对 key（去掉前缀后的部分）返回 true/false。
    /// </summary>
    public interface IEnvironmentProvider
    {
        /// <summary>命名空间前缀（如 `face.` / `world.` / `def.`）。非空；不需要以 '.' 结尾。</summary>
        string Prefix { get; }

        /// <summary>读取去掉前缀后的 key。取不到返回 false（**不要**返回 0 冒充有值）。</summary>
        bool TryGet(string key, out double value);
    }

    /// <summary>
    /// **环境量注册表**：常量 + 前缀 provider，名字解析顺序 = 常量表 → 按**最长前缀**匹配 provider。
    ///
    /// 纪律（§九.1 / §十）：
    /// · 引用未注册的名字 ⇒ 实例化失败，稳定错误码 `MissingEnvVar:&lt;name&gt;`，**不静默给 0**；
    /// · 同一个名字被两个来源命中（常量与 provider、或两个 provider）⇒ `DuplicateEnvVar:&lt;name&gt;`，**不猜**；
    /// · 所有契约错误抛 <see cref="ExpressionException"/>（纯异常 + 稳定错误码），**不兜底、不返回默认值**。
    ///   升级成游戏内诊断错误（日志 + Faulted + 聚合异常）由引擎侧边界 `EnvProviderWiring` 做——
    ///   Core 不认识引擎层（`Diagnostics` 引用 Verse/Find），本文件**不许**再出现它。
    ///
    /// 生命周期：换世界/读档时 <see cref="Reset"/> 清空（常量与前缀都清）；内置 provider 由
    /// `EnvProviderWiring.EnsureRegistered()` 在 `MegastructureManager.StartedNewGame/LoadedGame`
    /// 与 Mod 构造里重新挂回（同一实例重复注册是幂等的，不算"两个 provider"）。
    /// </summary>
    public static class EnvironmentValues
    {
        /// <summary>
        /// **日志出口**（一行事实日志用）。Core 只认委托：默认 null = 不输出（纯测试场景），
        /// 引擎侧由 `EnvProviderWiring.EnsureRegistered()` 接到 `Diagnostics.Message`。
        /// 不设也不影响任何契约行为（<see cref="ReportOnce"/> 是摘要，不是错误通道）。
        /// </summary>
        public static Action<string>? MessageSink { get; set; }

        private static readonly object gate = new object();
        private static readonly Dictionary<string, double> constants = new Dictionary<string, double>(StringComparer.Ordinal);
        private static readonly List<IEnvironmentProvider> providers = new List<IEnvironmentProvider>();
        private static bool reported;

        /// <summary>已注册 provider 数（注意：是前缀来源的个数，不是变量名个数）。</summary>
        public static int ProviderCount
        {
            get { lock (gate) { return providers.Count; } }
        }

        /// <summary>已注册常量数。</summary>
        public static int ValueCount
        {
            get { lock (gate) { return constants.Count; } }
        }

        /// <summary>
        /// 注册一个**常量**（世界数据里固定下来的值）。
        /// 同名重复注册、或该名字同时能被已注册 provider 解析 ⇒ `DuplicateEnvVar:&lt;name&gt;`。
        /// </summary>
        public static void Set(string name, double value)
        {
            RequireName(name, nameof(name));
            lock (gate)
            {
                if (constants.ContainsKey(name))
                {
                    Duplicate(name, "常量重复注册：" + name);
                }
                foreach (IEnvironmentProvider provider in providers)
                {
                    if (Matches(provider.Prefix, name) && provider.TryGet(KeyFor(provider.Prefix, name), out _))
                    {
                        Duplicate(name, "常量与 provider「" + provider.Prefix + "」同时提供该名字");
                    }
                }
                constants.Add(name, value);
            }
        }

        /// <summary>
        /// 注册一个前缀 provider。前缀重复（两个不同 provider 抢同一前缀）⇒ `DuplicateEnvVar:&lt;prefix&gt;`；
        /// 新 provider 能解析的已有常量同名 ⇒ `DuplicateEnvVar:&lt;name&gt;`。
        /// **同一实例重复注册是幂等的**（换世界后重新挂回内置 provider 靠这条，不算冲突）。
        /// </summary>
        public static void RegisterProvider(IEnvironmentProvider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }
            string prefix = provider.Prefix;
            if (string.IsNullOrEmpty(prefix))
            {
                throw new ArgumentException("环境 provider 的前缀不能为空", nameof(provider));
            }
            lock (gate)
            {
                foreach (IEnvironmentProvider existing in providers)
                {
                    if (ReferenceEquals(existing, provider))
                    {
                        return; // 同一实例 = 幂等，不是"两个提供者"
                    }
                    if (string.Equals(existing.Prefix, prefix, StringComparison.Ordinal))
                    {
                        Duplicate(prefix, "provider 前缀重复：两个 provider 都注册了「" + prefix + "」");
                    }
                }
                foreach (string name in constants.Keys)
                {
                    if (Matches(prefix, name) && provider.TryGet(KeyFor(prefix, name), out _))
                    {
                        Duplicate(name, "provider「" + prefix + "」与已有常量同名");
                    }
                }
                providers.Add(provider);
            }
        }

        /// <summary>
        /// 探测式取值：缺失返回 false（**不报错**）；但"同名命中两个来源"是契约错误，仍抛。
        /// </summary>
        public static bool TryGet(string name, out double value)
        {
            value = 0;
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            bool hasConstant;
            double constantValue;
            IEnvironmentProvider[] snapshot;
            lock (gate)
            {
                hasConstant = constants.TryGetValue(name, out constantValue);
                snapshot = providers.ToArray();
            }

            var candidates = new List<IEnvironmentProvider>();
            foreach (IEnvironmentProvider provider in snapshot)
            {
                if (Matches(provider.Prefix, name))
                {
                    candidates.Add(provider);
                }
            }
            if (candidates.Count == 0)
            {
                value = constantValue;
                return hasConstant;
            }

            // 最长前缀先解析；但若另有一个 provider 也能解析同一个名字 ⇒ 不猜，报重复。
            candidates.Sort((a, b) => b.Prefix.Length.CompareTo(a.Prefix.Length));
            bool found = false;
            double foundValue = 0;
            IEnvironmentProvider? foundBy = null;
            foreach (IEnvironmentProvider provider in candidates)
            {
                if (!provider.TryGet(KeyFor(provider.Prefix, name), out double candidate))
                {
                    continue;
                }
                if (!found)
                {
                    found = true;
                    foundValue = candidate;
                    foundBy = provider;
                    continue;
                }
                Duplicate(name, "两个 provider 都能解析该名字：「" + foundBy!.Prefix + "」与「" + provider.Prefix + "」");
            }

            if (hasConstant)
            {
                if (found)
                {
                    Duplicate(name, "常量与 provider「" + foundBy!.Prefix + "」都能解析该名字");
                }
                value = constantValue;
                return true;
            }
            if (!found)
            {
                return false;
            }
            value = foundValue;
            return true;
        }

        /// <summary>
        /// 必须取到：缺失 ⇒ 抛 <see cref="ExpressionException"/>（`MissingEnvVar:&lt;name&gt;`）。
        /// 这里**不会**返回默认值。
        ///
        /// 引擎侧不要直接调它：走 `EnvProviderWiring.Require(name)` —— 那个边界把本异常
        /// 立刻升级成 `Diagnostics.Error`（打日志 + 标「环境变量」Faulted + 抛聚合异常）。
        /// </summary>
        public static double Require(string name)
        {
            if (TryGet(name, out double value))
            {
                return value;
            }
            throw new ExpressionException(
                "MissingEnvVar:" + name,
                "环境变量未注册：" + (string.IsNullOrEmpty(name) ? "(空名字)" : name));
        }

        /// <summary>换世界/读档清理：常量与前缀 provider 全清，并允许下一次 <see cref="ReportOnce"/> 再打一行。</summary>
        public static void Reset()
        {
            lock (gate)
            {
                constants.Clear();
                providers.Clear();
                reported = false;
            }
        }

        /// <summary>一行注册摘要（自检日志）：`[PFL-ENV] 环境注册：provider=N 常量=M`。每个生命周期只打一次。</summary>
        public static void ReportOnce()
        {
            string line;
            lock (gate)
            {
                if (reported)
                {
                    return;
                }
                reported = true;
                line = "[PFL-ENV] 环境注册：provider=" + providers.Count + " 常量=" + constants.Count;
            }
            // Core 不直接 Log：真实出口（Diagnostics.Message ⇒ Verse.Log.Message）由引擎侧接上。
            Action<string>? sink = MessageSink;
            if (sink != null)
            {
                sink(line);
            }
        }

        private static bool Matches(string prefix, string name)
        {
            return !string.IsNullOrEmpty(prefix)
                && name.Length > prefix.Length
                && name.StartsWith(prefix, StringComparison.Ordinal);
        }

        private static string KeyFor(string prefix, string name)
        {
            return name.Substring(prefix.Length);
        }

        private static void RequireName(string name, string parameter)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("环境变量名不能为空", parameter);
            }
        }

        /// <summary>重复注册/多处来源命中：抛纯异常 + `DuplicateEnvVar:&lt;name&gt;`（不猜、不覆盖）。</summary>
        private static void Duplicate(string name, string detail)
        {
            throw new ExpressionException("DuplicateEnvVar:" + name, detail);
        }
    }
}
