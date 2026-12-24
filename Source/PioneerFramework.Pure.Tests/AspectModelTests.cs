using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class AspectModelTests
    {
        private static MegaAspect Aspect(string name, bool overrideParent, params string[] pairs)
        {
            var a = new MegaAspect { Name = name, OverrideParent = overrideParent };
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                a.Values[pairs[i]] = pairs[i + 1];
            }
            return a;
        }

        private static AspectTree Tree(params AspectNode[] nodes)
        {
            var t = new AspectTree();
            foreach (AspectNode n in nodes)
            {
                Assert.True(t.Add(n), "节点登记失败：" + n.Id);
            }
            return t;
        }

        /// <summary>父声明 recipe+work，子只声明 work → recipe 继承，work 自用。</summary>
        [Fact]
        public void ChildInheritsMissingKeyAndKeepsOwn()
        {
            var t = Tree(
                new AspectNode { Id = "yard", Aspects = { Aspect("shipyard", false, "recipe", "nfexp", "work", "12000") } },
                new AspectNode { Id = "yard/machine", ParentId = "yard", Aspects = { Aspect("shipyard", false, "work", "8000") } });

            MegaAspect? resolved = t.Resolve("yard/machine", "shipyard");
            Assert.NotNull(resolved);
            Assert.Equal("nfexp", resolved!.Value("recipe"));
            Assert.Equal("8000", resolved.Value("work"));
        }

        /// <summary>OverrideParent = true 时丢弃父节点的继承，只保留自己的字段。</summary>
        [Fact]
        public void OverrideParentDiscardsInheritance()
        {
            var t = Tree(
                new AspectNode { Id = "yard", Aspects = { Aspect("shipyard", false, "recipe", "nfexp", "work", "12000") } },
                new AspectNode { Id = "yard/machine", ParentId = "yard", Aspects = { Aspect("shipyard", true, "work", "8000") } });

            MegaAspect? resolved = t.Resolve("yard/machine", "shipyard");
            Assert.NotNull(resolved);
            Assert.Null(resolved!.Value("recipe"));
            Assert.Equal("8000", resolved.Value("work"));
        }

        /// <summary>没有任何节点声明过的 aspect → null（未知不报错）。</summary>
        [Fact]
        public void UnknownAspectResolvesToNull()
        {
            var t = Tree(new AspectNode { Id = "ring" });
            Assert.Null(t.Resolve("ring", "shipyard"));
            Assert.Null(t.Value("ring", "shipyard", "recipe"));
        }

        /// <summary>聚合只统计“自己声明了该 aspect”的节点，合计其数值字段。</summary>
        [Fact]
        public void AggregateSumsDeclaredNodesInSubtree()
        {
            var t = Tree(
                new AspectNode { Id = "ring" },
                new AspectNode { Id = "ring/a", ParentId = "ring", Aspects = { Aspect("shipyard", false, "throughput", "3") } },
                new AspectNode { Id = "ring/b", ParentId = "ring", Aspects = { Aspect("shipyard", false, "throughput", "4.5") } });

            Assert.Equal(7.5, t.AggregateSum("ring", "shipyard", "throughput"));
            Assert.Equal(2, t.FindInSubtree("ring", "shipyard").Count);
        }

        /// <summary>父节点声明、子节点继承：聚合不把继承来的值重复计入。</summary>
        [Fact]
        public void AggregateDoesNotDoubleCountInheritedValues()
        {
            var t = Tree(
                new AspectNode { Id = "ring", Aspects = { Aspect("shipyard", false, "throughput", "10") } },
                new AspectNode { Id = "ring/a", ParentId = "ring", Aspects = { Aspect("storage", false, "capacity", "5") } });

            Assert.Equal(10.0, t.AggregateSum("ring", "shipyard", "throughput"));
            Assert.Single(t.FindInSubtree("ring", "shipyard"));
        }

        /// <summary>非数字字段被跳过，不会抛异常。</summary>
        [Fact]
        public void AggregateSkipsNonNumericValues()
        {
            var t = Tree(
                new AspectNode { Id = "ring", Aspects = { Aspect("shipyard", false, "recipe", "nfexp", "throughput", "6") } });

            Assert.Equal(6.0, t.AggregateSum("ring", "shipyard", "throughput"));
            Assert.Equal(0.0, t.AggregateSum("ring", "shipyard", "recipe"));
        }

        /// <summary>父链成环时解析返回 null，且不挂起（防御性）。</summary>
        [Fact]
        public void ParentCycleIsRejectedWithoutHanging()
        {
            var t = Tree(
                new AspectNode { Id = "a", ParentId = "b", Aspects = { Aspect("x", false, "k", "1") } },
                new AspectNode { Id = "b", ParentId = "a" });

            Assert.Null(t.Resolve("a", "x"));
        }
    }
}
