// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：f2dd8cb
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>**问题本身的严重性**（由报错方判定，不随设置变化）。</summary>
    public enum DiagnosticSeverity
    {
        /// <summary>提示：可疑/不完美，但数据仍可用（典型：过去会被"兜底"静默处理的那类）。</summary>
        Warn = 0,

        /// <summary>契约违反：数据不对，必须让人看见；只停掉出问题的子系统，游戏继续。</summary>
        Error = 1,

        /// <summary>游戏无法继续：记录后终止进程。</summary>
        Fatal = 2,
    }

    /// <summary>**全局敏感度**（mod 设置，决定"报不报"，不改问题的严重性）。</summary>
    public enum DiagnosticStrictness
    {
        /// <summary>宽松：只报契约违反（ERROR / FATAL）；"本该兜底"的提示一律不提。</summary>
        Lenient = 0,

        /// <summary>严格（默认）：连"本该被兜底"的情况也报出来，按各自的严重性显示。</summary>
        Strict = 1,
    }

    /// <summary>
    /// 契约错误的聚合异常：**一次把全部问题带出去**（对"编译器只报第一个错"的回应）。
    /// </summary>
    public sealed class DiagnosticException : Exception
    {
        public DiagnosticException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// 巨构数据体/契约的统一错误出口（2026-11-28 用户定稿，见
    /// `文档\巨构_格数据体_声明schema草案.txt` §10）。
    ///
    /// 两条轴，别混：
    /// 1. **严重性**（<see cref="DiagnosticSeverity"/>）**由报错方判定**：
    ///    Warn = 可疑但可用（过去会被兜底吞掉的那类）；Error = 契约违反；Fatal = 玩不下去。
    /// 2. **敏感度**（<see cref="DiagnosticStrictness"/>，mod 设置）**只决定报不报**：
    ///    宽松 ⇒ 只报 Error/Fatal（Warn 一类干脆不提）；严格 ⇒ Warn 也报。
    ///    **敏感度不改变严重性**：Warn 永远按 Warn 显示，Error 永远按 Error 处理。
    ///
    /// 纪律：
    /// · 不兜底 —— 代码里不再有"静默用默认值"的路径；过去兜底的位置改成**这里报 Warn**；
    /// · 批量 —— 同一个子系统的问题攒齐再抛，不要"改一个跑一次"；
    /// · Error 只停该子系统（`Faulted`），游戏继续；Fatal 才终止。
    /// 例外：诊断自身（打日志/暂停/退出）允许 catch；数据处理路径不许吞异常（门禁会扫）。
    /// </summary>
    public static class Diagnostics
    {
        private static readonly HashSet<string> faulted = new HashSet<string>();
        private static readonly Dictionary<string, int> lastReportedTick = new Dictionary<string, int>();

        /// <summary>当前敏感度（读 mod 设置；设置未就绪按 严格 —— 让问题暴露，不掩盖）。</summary>
        public static DiagnosticStrictness Strictness
        {
            get
            {
                PioneerFrameworkLiteSettings settings = PioneerFrameworkLiteMod.Settings;
                if (settings == null)
                {
                    return DiagnosticStrictness.Strict;
                }
                return settings.diagStrictness == 0 ? DiagnosticStrictness.Lenient : DiagnosticStrictness.Strict;
            }
        }

        public static bool PauseOnError
        {
            get
            {
                PioneerFrameworkLiteSettings settings = PioneerFrameworkLiteMod.Settings;
                return settings != null && settings.pauseOnDataError;
            }
        }

        public static bool IsFaulted(string subsystem)
        {
            return subsystem != null && faulted.Contains(subsystem);
        }

        public static void MarkFaulted(string subsystem)
        {
            if (!string.IsNullOrEmpty(subsystem))
            {
                faulted.Add(subsystem);
            }
        }

        /// <summary>换世界/重建时清空（新世界允许子系统重新开始）。</summary>
        public static void Reset()
        {
            faulted.Clear();
            lastReportedTick.Clear();
        }

        /// <summary>提示（可疑但可用）。宽松档不显示。</summary>
        public static void Warn(string subsystem, string code, string message)
        {
            Report(subsystem, code, DiagnosticSeverity.Warn, new[] { message });
        }

        /// <summary>
        /// 一行**事实日志**（不是问题）：注册摘要、统计等。不受敏感度过滤，不进 Faulted，不抛。
        /// 存在的意义是让不碰引擎的分区（如 `Megastructures/Core`）也有统一的日志出口
        /// （门禁禁止 Core 直接 `using Verse`）。
        /// </summary>
        public static void Message(string line)
        {
            if (!string.IsNullOrEmpty(line))
            {
                Log.Message(line);
            }
        }

        /// <summary>契约违反（停子系统 + 抛聚合异常）。任何档位都报。</summary>
        public static void Error(string subsystem, string code, IReadOnlyList<string> issues)
        {
            Report(subsystem, code, DiagnosticSeverity.Error, issues);
        }

        /// <summary>玩不下去（记录后终止）。</summary>
        public static void Fatal(string subsystem, string code, IReadOnlyList<string> issues)
        {
            Report(subsystem, code, DiagnosticSeverity.Fatal, issues);
        }

        /// <summary>
        /// 统一入口：严重性由调用方给，敏感度只做"报不报"的过滤。
        /// </summary>
        public static void Report(string subsystem, string code, DiagnosticSeverity severity, IReadOnlyList<string> issues)
        {
            if (issues == null || issues.Count == 0)
            {
                return;
            }
            string text = Build(subsystem, code, severity, issues);

            if (severity == DiagnosticSeverity.Fatal)
            {
                MarkFaulted(subsystem);
                Log.Error(text);
                TryQuit();
                return;
            }

            if (severity == DiagnosticSeverity.Warn)
            {
                // 敏感度：宽松档对"本该被兜底吞掉"的提示一律不提；严格档按 Warn 报出来
                if (Strictness == DiagnosticStrictness.Lenient)
                {
                    return;
                }
                if (Throttled(subsystem, code))
                {
                    return;
                }
                Log.Warning(text);
                return;
            }

            // Error：契约违反，任何档位都报；停掉该子系统后抛聚合异常
            MarkFaulted(subsystem);
            Log.Error(text);
            TryPause();
            throw new DiagnosticException(text);
        }

        private static string Build(string subsystem, string code, DiagnosticSeverity severity, IReadOnlyList<string> issues)
        {
            string tag = severity == DiagnosticSeverity.Warn ? "[PFL-WARN]"
                       : severity == DiagnosticSeverity.Error ? "[PFL-ERROR]"
                       : "[PFL-FATAL]";
            var sb = new StringBuilder();
            sb.Append(tag).Append(' ').Append(code)
              .Append("｜子系统=").Append(subsystem)
              .Append("（").Append(issues.Count).Append(" 个问题）");
            for (int i = 0; i < issues.Count; i++)
            {
                sb.Append('\n').Append("  ").Append(i + 1).Append(") ").Append(issues[i]);
            }
            if (severity == DiagnosticSeverity.Error)
            {
                sb.Append('\n').Append("  → 已停止「").Append(subsystem).Append("」子系统；其余游戏继续");
            }
            return sb.ToString();
        }

        private static bool Throttled(string subsystem, string code)
        {
            string key = subsystem + "/" + code;
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            int last;
            if (lastReportedTick.TryGetValue(key, out last) && last == tick)
            {
                return true;
            }
            lastReportedTick[key] = tick;
            return false;
        }

        /// <summary>诊断自身：允许 catch（见类注释的例外条款）。</summary>
        private static void TryPause()
        {
            if (!PauseOnError)
            {
                return;
            }
            try
            {
                if (Find.TickManager != null)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                }
            }
            catch (Exception)
            {
                // 暂停失败不影响错误已经抛出
            }
        }

        private static void TryQuit()
        {
            try
            {
                Verse.Root.Shutdown();
            }
            catch (Exception)
            {
                // Root 不可用（headless/自检）时继续走硬退出
            }
            try
            {
                Application.Quit();
            }
            catch (Exception)
            {
                // 最后一道：已经没得可做
            }
        }
    }
}
