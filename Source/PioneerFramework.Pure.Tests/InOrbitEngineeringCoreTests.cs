using System.Collections.Generic;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public sealed class InOrbitEngineeringCoreTests
    {
        private sealed class FakeOperation : IInOrbitEngineeringOperation
        {
            public string Id { get; set; } = "test.op";
            public string Label => "测试操作";
            public string Description => "纯核测试";
            public CraftCapabilities RequiredExecutorCapabilities => CraftCapabilities.OrbitalEngineering;
            public bool AppliesTo(InOrbitEngineeringRequest request) => request.targetExists;
            public EngineeringAvailability CheckAvailability(InOrbitEngineeringRequest request) => EngineeringAvailability.Ok();
            public InOrbitEngineeringOperationResult Execute(InOrbitEngineeringRequest request) => InOrbitEngineeringOperationResult.Ok("ok");
        }

        [Fact]
        public void RegistryIsEmptyByDefaultAndRejectsDuplicateIds()
        {
            InOrbitEngineeringRegistry.Clear();
            try
            {
                Assert.Empty(InOrbitEngineeringRegistry.Operations);
                var op = new FakeOperation();
                Assert.True(InOrbitEngineeringRegistry.Register(op, out string error), error);
                Assert.False(InOrbitEngineeringRegistry.Register(new FakeOperation(), out string dup));
                Assert.Contains("已注册", dup);
                Assert.Same(op, InOrbitEngineeringRegistry.Find("test.op"));
                Assert.True(InOrbitEngineeringRegistry.Unregister("test.op"));
                Assert.Empty(InOrbitEngineeringRegistry.Operations);
            }
            finally
            {
                InOrbitEngineeringRegistry.Clear();
            }
        }

        [Fact]
        public void AvailabilityObjectsAggregateReasonsAndResultKeepsEvidence()
        {
            EngineeringAvailability no = EngineeringAvailability.No("a", "b");
            Assert.False(no.available);
            Assert.Equal(2, no.reasons.Count);
            Assert.Contains("a", no.summary);
            EngineeringAvailability ok = EngineeringAvailability.Ok("ready");
            Assert.True(ok.available);
            Assert.Empty(ok.reasons);
            InOrbitEngineeringOperationResult fail = InOrbitEngineeringOperationResult.Fail("x", "bad", "e1");
            Assert.False(fail.success);
            Assert.Equal("x", fail.code);
            Assert.Single(fail.evidence);
            InOrbitEngineeringOperationResult okr = InOrbitEngineeringOperationResult.Ok("done", "e2");
            Assert.True(okr.success);
            Assert.Equal("done", okr.message);
        }
    }
}
