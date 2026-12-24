using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 把“改格子”包装成 PFL 的正式命令。
    ///
    /// 为什么要走命令而不是直接改 payload：
    /// - PFL 的命令带 OperationId，重复提交幂等（防止双击建两个）；
    /// - 命令是唯一经过校验与 Revision 检查的写入口；
    /// - 以后接入联机/回放时，命令流就是事实来源。
    ///
    /// 本类只造数据，不执行；执行由调用方交给 MegastructureRuntime.Execute。
    /// </summary>
    public static class GridCommands
    {
        /// <summary>
        /// 更新某个节点上的格子拓扑 payload。
        /// </summary>
        /// <param name="operationId">幂等 id；同一操作重试时必须复用同一个值。</param>
        public static StructureCommand UpdateTopology(string instanceId, string nodeId,
                                                      string capabilityId, string topologyPayload,
                                                      string operationId, int actorFactionId = -1)
        {
            if (string.IsNullOrEmpty(instanceId))
            {
                throw new ArgumentException("instanceId 不能为空", nameof(instanceId));
            }
            if (string.IsNullOrEmpty(nodeId))
            {
                throw new ArgumentException("nodeId 不能为空", nameof(nodeId));
            }
            if (string.IsNullOrEmpty(operationId))
            {
                throw new ArgumentException("operationId 不能为空", nameof(operationId));
            }
            return new StructureCommand
            {
                Kind = StructureCommandKind.UpdateCapability,
                InstanceId = instanceId,
                NodeId = nodeId,
                CapabilityId = capabilityId,
                OperationId = operationId,
                ActorFactionId = actorFactionId,
                Capability = new CapabilityState
                {
                    Id = capabilityId,
                    HandlerId = GridTopologyCapability.HandlerId,
                    Version = GridPayload.CurrentVersion,
                    Payload = topologyPayload ?? "",
                    Enabled = true
                }
            };
        }

        /// <summary>更新节点上的建造队列 payload（capability = pioneer.gridbuild）。</summary>
        public static StructureCommand UpdateBuildQueue(string instanceId, string nodeId,
                                                        string capabilityId, string buildPayload,
                                                        string operationId, int actorFactionId = -1)
        {
            StructureCommand command = UpdateTopology(instanceId, nodeId, capabilityId, buildPayload, operationId, actorFactionId);
            command.Capability!.HandlerId = GridBuildCapability.HandlerId;
            command.Capability.Version = GridBuildPayload.CurrentVersion;
            return command;
        }
    }

    /// <summary>建造 capability 的固定 id（与适配层的注册保持一致）。</summary>
    public static class GridBuildCapabilityIds
    {
        /// <summary>建造进度 capability 的 handler id（存档里按它引用，发布后不许改）。</summary>
        public const string HandlerId = "pioneer.gridbuild";
    }
}
