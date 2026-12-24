using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>
    /// C 阶段：证明“格子能通过 PFL 的命令写进运行时，并出现在快照里”。
    /// 这是存档接线的最小闭环——不涉及 UI、不涉及资源。
    /// </summary>
    public class GridCommandIntegrationTests
    {
        private static StructureDefinition Definition()
        {
            var def = new StructureDefinition { Id = "gridtest" };
            def.Nodes.Add(new NodeTemplate
            {
                Id = "hull",
                Spatial = new SpatialBinding { Mode = SpatialMode.FrameFixed },
                Capabilities =
                {
                    new CapabilityState
                    {
                        Id = "grid", HandlerId = GridTopologyCapability.HandlerId,
                        Version = GridPayload.CurrentVersion, Payload = "{}"
                    },
                    new CapabilityState
                    {
                        Id = "build", HandlerId = GridBuildCapability.HandlerId,
                        Version = GridBuildPayload.CurrentVersion, Payload = "{}"
                    }
                }
            });
            return def;
        }

        private static MegastructureRuntime NewRuntime()
        {
            var runtime = new MegastructureRuntime();
            // 与适配层一致：先挂守卫，坏 payload 在写入时就被拦下
            runtime.MutationGuard = GridGuards.ChainMutation(null);
            runtime.CapabilityGuard = GridGuards.ChainCapability(null);
            Assert.True(runtime.RegisterDefinition(Definition()).Success);
            Assert.True(runtime.Create(new CreateStructureRequest
            {
                OperationId = "create-1",
                InstanceId = "inst-1",
                DefinitionId = "gridtest"
            }).Success);
            return runtime;
        }

        private static GridTopology SampleTopology()
        {
            var t = new GridTopology();
            t.Groups.Add(new GridGroup { Id = 0 });
            t.Cells.Add(new GridCell { X = 0, Y = 0, Group = 0 });
            t.Cells.Add(new GridCell { X = 1, Y = 0, Group = 0 });
            Assert.True(t.Validate(out string? reason), reason);
            return t;
        }

        /// <summary>拓扑 payload 经命令写入后，快照里能读回完全相同的字节。</summary>
        [Fact]
        public void TopologyPayloadRoundTripsThroughCommand()
        {
            MegastructureRuntime runtime = NewRuntime();
            string payload = GridPayloadCodec.Encode(SampleTopology());

            StructureCommand command = GridCommands.UpdateTopology("inst-1", "hull", "grid", payload, "op-set-grid");
            FrameworkResult result = runtime.Execute(command);
            Assert.True(result.Success, result.Code + "：" + result.Detail);

            StructureState? snapshot = runtime.GetSnapshot("inst-1");
            Assert.NotNull(snapshot);
            CapabilityState? state = snapshot!.Nodes[0].Capabilities.FirstOrDefault(c => c.Id == "grid");
            Assert.NotNull(state);
            Assert.Equal(payload, state!.Payload);
            Assert.Equal(GridTopologyCapability.HandlerId, state.HandlerId);
        }

        /// <summary>建造队列 payload 同样能写进去。</summary>
        [Fact]
        public void BuildPayloadRoundTripsThroughCommand()
        {
            MegastructureRuntime runtime = NewRuntime();
            var build = new GridBuildPayload { Speed = 1.0 };
            Assert.True(GridBuildQueue.TryAdd(build, 3, 4, "store", 100, out _, out _));
            string payload = MegastructureCodec.Encode(build);

            StructureCommand command = GridCommands.UpdateBuildQueue("inst-1", "hull", "build", payload, "op-set-build");
            Assert.True(runtime.Execute(command).Success);

            StructureState? snapshot = runtime.GetSnapshot("inst-1");
            CapabilityState? state = snapshot!.Nodes[0].Capabilities.First(c => c.Id == "build");
            Assert.Equal(payload, state.Payload);

            Assert.True(GridBuildCapability.TryDecode(state.Payload, out GridBuildPayload? decoded, out string? error), error);
            Assert.Single(decoded!.Tasks);
            Assert.Equal(3, decoded.Tasks[0].X);
        }

        /// <summary>坏 payload 会被 capability 的校验拦截，不写进快照。</summary>
        [Fact]
        public void InvalidTopologyPayloadIsRejected()
        {
            MegastructureRuntime runtime = NewRuntime();
            string before = runtime.GetSnapshot("inst-1")!.Nodes[0].Capabilities.First(c => c.Id == "grid").Payload;

            StructureCommand command = GridCommands.UpdateTopology("inst-1", "hull", "grid", "{broken", "op-bad");
            FrameworkResult result = runtime.Execute(command);
            Assert.False(result.Success);

            string after = runtime.GetSnapshot("inst-1")!.Nodes[0].Capabilities.First(c => c.Id == "grid").Payload;
            Assert.Equal(before, after);
        }

        /// <summary>同一个 OperationId 重复提交是幂等的（双击不会建两遍）。</summary>
        [Fact]
        public void SameOperationIdIsIdempotent()
        {
            MegastructureRuntime runtime = NewRuntime();
            string payload = GridPayloadCodec.Encode(SampleTopology());
            StructureCommand command = GridCommands.UpdateTopology("inst-1", "hull", "grid", payload, "op-once");

            Assert.True(runtime.Execute(command).Success);
            Assert.True(runtime.Execute(command).Success);

            StructureState snapshot = runtime.GetSnapshot("inst-1")!;
            Assert.Single(snapshot.Nodes[0].Capabilities, c => c.Id == "grid");
        }
    }
}
