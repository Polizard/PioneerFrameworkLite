using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class GridLifecycleLogicTests
    {
        /// <summary>进入 Active：无论来自 Created 还是 Suspended，都应恢复节点。</summary>
        [Theory]
        [InlineData(StructureLifecycle.Created)]
        [InlineData(StructureLifecycle.Suspended)]
        public void EnteringActiveResumesNodes(StructureLifecycle from)
        {
            Assert.Equal(GridLifecycleAction.ResumeNodes,
                         GridLifecycleLogic.OnChanged(from, StructureLifecycle.Active));
        }

        /// <summary>Active → Suspended：冻结节点，但不清状态。</summary>
        [Fact]
        public void SuspendingFreezesNodes()
        {
            Assert.Equal(GridLifecycleAction.FreezeNodes,
                         GridLifecycleLogic.OnChanged(StructureLifecycle.Active, StructureLifecycle.Suspended));
        }

        /// <summary>进入退役流程或已退役：节点按退役处理。</summary>
        [Theory]
        [InlineData(StructureLifecycle.Active)]
        [InlineData(StructureLifecycle.Suspended)]
        public void RetiringRetiresNodes(StructureLifecycle from)
        {
            Assert.Equal(GridLifecycleAction.RetireNodes,
                         GridLifecycleLogic.OnChanged(from, StructureLifecycle.Decommissioning));
            Assert.Equal(GridLifecycleAction.RetireNodes,
                         GridLifecycleLogic.OnChanged(from, StructureLifecycle.Retired));
        }

        /// <summary>同状态切换不产生动作（避免重复推进或重复恢复）。</summary>
        [Fact]
        public void SameStateDoesNothing()
        {
            foreach (StructureLifecycle s in new[]
                     {
                         StructureLifecycle.Created, StructureLifecycle.Active,
                         StructureLifecycle.Suspended, StructureLifecycle.Decommissioning,
                         StructureLifecycle.Retired
                     })
            {
                Assert.Equal(GridLifecycleAction.None, GridLifecycleLogic.OnChanged(s, s));
            }
        }

        /// <summary>回到 Created 不是合法前进方向：不主动改节点。</summary>
        [Fact]
        public void BackToCreatedDoesNothing()
        {
            Assert.Equal(GridLifecycleAction.None,
                         GridLifecycleLogic.OnChanged(StructureLifecycle.Active, StructureLifecycle.Created));
        }

        /// <summary>只有 Active 允许节点推进（暂停/退役/未建都不行）。</summary>
        [Fact]
        public void OnlyActiveLetsNodesRun()
        {
            Assert.True(GridLifecycleLogic.NodesCanRun(StructureLifecycle.Active));
            Assert.False(GridLifecycleLogic.NodesCanRun(StructureLifecycle.Created));
            Assert.False(GridLifecycleLogic.NodesCanRun(StructureLifecycle.Suspended));
            Assert.False(GridLifecycleLogic.NodesCanRun(StructureLifecycle.Decommissioning));
            Assert.False(GridLifecycleLogic.NodesCanRun(StructureLifecycle.Retired));
        }
    }
}
