// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：d10d4c5
using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// **表达式 / 环境量的契约异常**（2026-11-28 S3 补：让 DATA 分区独立可编）。
    ///
    /// 为什么需要它：`World/Megastructures/Core` 是 DATA 分区（门禁
    /// `tools/check-stage-deps.ps1` 禁 Verse / UnityEngine / RimWorld 命名空间），而
    /// `PioneerFramework.Diagnostics` 在引擎层（`Diagnostics.cs` 引用 `Verse` / `Find`）⇒
    /// Core **不能**再靠 `Diagnostics.Error` 报错，否则纯层（`PioneerFramework.Pure.Tests`
    /// 只编 Core 子集）会把引擎依赖带进来，编不过。
    ///
    /// 分工：
    /// · Core 只抛本异常 + **稳定错误码**（`DuplicateEnvVar:&lt;name&gt;` / `MissingEnvVar:&lt;name&gt;`）；
    /// · "升级成游戏内错误"（`[PFL-ERROR]` 日志 + 子系统 Faulted + 抛聚合异常）由引擎侧边界
    ///   `Adapters/Environment/EnvProviderWiring.cs` 负责——那里是**唯一**允许 catch 本异常的地方。
    ///
    /// 错误码是机器可读的那一半，上层拿 <see cref="Code"/> 做 `Diagnostics.Error` 的 code 参数，
    /// 用户日志里的 code 与改造前逐字一致（`Message` 只是人读的细节）。
    /// </summary>
    public sealed class ExpressionException : Exception
    {
        /// <summary>稳定错误码（形如 `MissingEnvVar:face.sides`）。</summary>
        public string Code { get; }

        public ExpressionException(string code, string message) : base(message)
        {
            Code = code;
        }
    }
}
