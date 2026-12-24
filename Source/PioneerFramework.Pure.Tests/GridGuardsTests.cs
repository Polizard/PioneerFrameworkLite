using System;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridGuardsTests
    {
        private static StructureCommand UpdateCommand(string handlerId, string payload)
        {
            return new StructureCommand
            {
                Kind = StructureCommandKind.UpdateCapability,
                InstanceId = "i",
                NodeId = "n",
                CapabilityId = "c",
                OperationId = "op",
                Capability = new CapabilityState
                {
                    Id = "c", HandlerId = handlerId, Version = 1, Payload = payload
                }
            };
        }

        /// <summary>合法拓扑写入放行。</summary>
        [Fact]
        public void ValidTopologyPasses()
        {
            var t = new GridTopology();
            t.Groups.Add(new GridGroup { Id = 0 });
            t.Cells.Add(new GridCell { X = 0, Y = 0, Group = 0 });
            Assert.True(t.Validate(out string? reason), reason);
            string payload = GridPayloadCodec.Encode(t);

            Assert.Null(GridGuards.ValidateCommand(UpdateCommand(GridTopologyCapability.HandlerId, payload)));
        }

        /// <summary>坏拓扑被拦，错误码来自编码器。</summary>
        [Fact]
        public void InvalidTopologyIsRejectedWithCode()
        {
            string? error = GridGuards.ValidateCommand(
                UpdateCommand(GridTopologyCapability.HandlerId, "{broken"));
            Assert.Equal("MalformedPayload", error);
        }

        /// <summary>坏建造 payload 同样被拦。</summary>
        [Fact]
        public void InvalidBuildPayloadIsRejected()
        {
            string? error = GridGuards.ValidateCommand(
                UpdateCommand(GridBuildCapability.HandlerId, "{\"v\":1,\"s\":0}"));
            Assert.Equal("NegativeSpeed", error);
        }

        /// <summary>别人的 capability 不归我们管，必须放行。</summary>
        [Fact]
        public void ForeignCapabilityIsNotOurBusiness()
        {
            Assert.Null(GridGuards.ValidateCommand(UpdateCommand("pfl.construction", "not-json-at-all")));
        }

        /// <summary>链式包装：原有守卫拒绝时，不进入我们的校验（也不放行）。</summary>
        [Fact]
        public void ChainRespectsExistingRejection()
        {
            var existing = new Func<StructureState, StructureCommand, string?>((s, c) => "HostRejected");
            Func<StructureState, StructureCommand, string?> chained = GridGuards.ChainMutation(existing)!;

            Assert.Equal("HostRejected", chained(null!, UpdateCommand(GridTopologyCapability.HandlerId, "{x")));
        }

        /// <summary>链式包装：原有守卫放行时，我们的校验仍然生效。</summary>
        [Fact]
        public void ChainStillValidatesAfterPassingHost()
        {
            var existing = new Func<StructureState, StructureCommand, string?>((s, c) => null);
            Func<StructureState, StructureCommand, string?> chained = GridGuards.ChainMutation(existing)!;

            Assert.Equal("MalformedPayload", chained(null!, UpdateCommand(GridTopologyCapability.HandlerId, "{x")));
        }

        /// <summary>能力守卫：坏 payload → Reject；好 payload → Ok；未知 handler → Ok。</summary>
        [Fact]
        public void CapabilityGuardDistributesByHandler()
        {
            var bad = new CapabilityState { HandlerId = GridTopologyCapability.HandlerId, Payload = "{x" };
            Assert.False(GridGuards.ValidateCapability(bad).Success);

            var topo = new GridTopology();
            topo.Groups.Add(new GridGroup { Id = 0 });
            topo.Cells.Add(new GridCell { X = 0, Y = 0, Group = 0 });
            Assert.True(topo.Validate(out string? why), why);
            var good = new CapabilityState
            {
                HandlerId = GridTopologyCapability.HandlerId,
                Payload = GridPayloadCodec.Encode(topo)
            };
            Assert.True(GridGuards.ValidateCapability(good).Success);

            var foreign = new CapabilityState { HandlerId = "pfl.spatial", Payload = "{x" };
            Assert.True(GridGuards.ValidateCapability(foreign).Success);
        }
    }
}
