using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 格子拓扑的 capability：只校验、不自推进。
    ///
    /// 为什么 Advance 原样返回：
    /// 拓扑是“静态资产”（哪面墙、哪些格子、怎么分组），不随时间变化；
    /// 变化只能通过命令（UpdateCapability）发生，这样每次改动都有 OperationId，可回放、可审计。
    /// 如果让它自动推进，保存与网络对拍都会失去确定性。
    ///
    /// 错误码（Validate 透传）：EmptyPayload / MalformedPayload / PayloadTooLarge / CellGroupOutOfRange 等。
    /// </summary>
    public sealed class GridTopologyCapability : IStructureCapability
    {
        /// <summary>capability id；写进存档，发布后不要改。</summary>
        public const string HandlerId = "pioneer.grid";

        public FrameworkResult Validate(string payload)
        {
            if (!GridPayloadCodec.TryDecode(payload, out GridTopology? topology, out string? error))
            {
                return FrameworkResult.Reject(error ?? "InvalidPayload");
            }
            if (topology == null)
            {
                return FrameworkResult.Reject("EmptyTopology");
            }
            return FrameworkResult.Ok();
        }

        public string Advance(CapabilityContext context, string payload, long elapsedTicks)
        {
            // 拓扑不推进；返回原 payload（调度器会把它写回，字节不变，保证对拍稳定）
            return payload;
        }
    }
}
