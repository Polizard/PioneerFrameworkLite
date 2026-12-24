using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 把「建造进度」能力注册进 PFL 的能力注册表。
    ///
    /// 约定：
    /// - handlerId 必须全局唯一，且带命名空间前缀（pioneer.gridbuild）；
    /// - 必须在首个管理器构造前完成注册，所以用 [StaticConstructorOnStartup]；
    /// - 注册失败不抛异常，只打日志（重复注册/注册表已封存都不会让游戏崩）。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class GridCapabilityRegistration
    {
        /// <summary>建造进度的 capability id。存档里按它引用，发布后不许改。</summary>
        public const string BuildHandlerId = GridBuildCapability.HandlerId;

        static GridCapabilityRegistration()
        {
            FrameworkResult result = MegastructureRegistry.RegisterCapability(
                new CapabilityDescriptor(BuildHandlerId, () => new GridBuildCapability(),
                                         GridBuildPayload.CurrentVersion));
            if (result.Success)
            {
                GridLog.Info("capability 已注册：" + BuildHandlerId
                             + "（v" + GridBuildPayload.CurrentVersion + "）");
            }
            else
            {
                GridLog.Failure("capability 注册失败：" + BuildHandlerId, result.Code);
            }

            FrameworkResult topology = MegastructureRegistry.RegisterCapability(
                new CapabilityDescriptor(GridTopologyCapability.HandlerId,
                                         () => new GridTopologyCapability(),
                                         GridPayload.CurrentVersion));
            if (topology.Success)
            {
                GridLog.Info("capability 已注册：" + GridTopologyCapability.HandlerId
                             + "（v" + GridPayload.CurrentVersion + "）");
            }
            else
            {
                GridLog.Failure("capability 注册失败：" + GridTopologyCapability.HandlerId, topology.Code);
            }
        }

        /// <summary>
        /// 把我们的 payload 校验挂到运行时守卫上。
        /// 必须在该管理器初始化完毕、宿主守卫就位之后调用；多次调用行为仍正确（多包一层校验）。
        /// </summary>
        public static void InstallGuards(MegastructureRuntime runtime)
        {
            if (runtime == null)
            {
                return;
            }
            runtime.MutationGuard = GridGuards.ChainMutation(runtime.MutationGuard);
            runtime.CapabilityGuard = GridGuards.ChainCapability(runtime.CapabilityGuard);
            GridLog.Info("payload 守卫已挂载（" + GridTopologyCapability.HandlerId
                         + " / " + GridBuildCapability.HandlerId + "）");
        }
    }

    /// <summary>
    /// 网格子系统的日志出口。
    ///
    /// Core 层只返回稳定错误码（因为 Core 不能引用 Verse）；所有日志集中在这里，
    /// 方便统一前缀检索、也方便以后接入 PFL 的日志开关。
    /// </summary>
    public static class GridLog
    {
        private const string Prefix = "[PFL Megastructures/Grid] ";

        /// <summary>正常信息。</summary>
        public static void Info(string message)
        {
            Log.Message(Prefix + message);
        }

        /// <summary>可恢复的问题：功能降级但不中断（例如解码失败后跳过该网格）。</summary>
        public static void Warn(string message)
        {
            Log.Warning(Prefix + message);
        }

        /// <summary>失败：带错误码，便于按码检索。</summary>
        public static void Failure(string what, string? code)
        {
            Log.Error(Prefix + what + "：" + (code ?? "Unknown"));
        }
    }
}
