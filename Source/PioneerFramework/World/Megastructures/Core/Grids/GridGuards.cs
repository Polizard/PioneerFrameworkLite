using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 把我们的 payload 校验挂到 PFL 的写入路径上。
    ///
    /// 背景：PFL 的 UpdateCapability 命令只检查 handler id 与长度，**不校验 payload 内容**；
    /// 坏数据会先写进存档，直到调度器推进时才被标记阻塞。那太晚——存档已经脏了。
    ///
    /// 做法：链式包住既有的 MutationGuard / CapabilityGuard：
    /// - 先让原有守卫判断（保留 PFL 自己的规则）；
    /// - 若命令写的是我们的 capability，再解码一次 payload，失败就拒绝写入。
    ///
    /// 本类不依赖 Unity，因此可以纯测试。
    /// </summary>
    public static class GridGuards
    {
        /// <summary>包装写入守卫（MutationGuard 的签名：返回 null 表示放行）。</summary>
        public static Func<StructureState, StructureCommand, string?>? ChainMutation(
            Func<StructureState, StructureCommand, string?>? existing)
        {
            return (state, command) =>
            {
                string? prior = existing?.Invoke(state, command);
                if (prior != null)
                {
                    return prior;
                }
                return ValidateCommand(command);
            };
        }

        /// <summary>包装能力守卫（CapabilityGuard 的签名：返回 Ok/Reject）。</summary>
        public static Func<StructureState, string, CapabilityState, FrameworkResult>? ChainCapability(
            Func<StructureState, string, CapabilityState, FrameworkResult>? existing)
        {
            return (state, nodeId, capability) =>
            {
                FrameworkResult prior = existing?.Invoke(state, nodeId, capability) ?? FrameworkResult.Ok();
                if (!prior.Success)
                {
                    return prior;
                }
                return ValidateCapability(capability);
            };
        }

        /// <summary>只校验“写我们的 capability”这一种命令；其它命令一律放行。</summary>
        public static string? ValidateCommand(StructureCommand? command)
        {
            if (command == null || command.Kind != StructureCommandKind.UpdateCapability)
            {
                return null;
            }
            CapabilityState? capability = command.Capability;
            if (capability == null)
            {
                return null;
            }
            return ValidatePayload(capability.HandlerId, capability.Payload);
        }

        /// <summary>推进前的兜底校验（防止旧存档里已有坏数据）。</summary>
        public static FrameworkResult ValidateCapability(CapabilityState? capability)
        {
            if (capability == null)
            {
                return FrameworkResult.Ok();
            }
            string? error = ValidatePayload(capability.HandlerId, capability.Payload);
            return error == null ? FrameworkResult.Ok() : FrameworkResult.Reject(error);
        }

        /// <summary>按 handler 分发解码；未知 handler 放行（别人的 capability 不归我们管）。</summary>
        private static string? ValidatePayload(string? handlerId, string? payload)
        {
            if (handlerId == GridTopologyCapability.HandlerId)
            {
                return GridPayloadCodec.TryDecode(payload ?? "", out _, out string? error) ? null : error;
            }
            if (handlerId == GridBuildCapability.HandlerId)
            {
                return GridBuildCapability.TryDecode(payload ?? "", out _, out string? error) ? null : error;
            }
            return null;
        }
    }
}
