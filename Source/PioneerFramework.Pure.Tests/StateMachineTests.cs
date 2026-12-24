using System.Collections.Generic;
using PioneerFramework.Megastructures;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public class StateMachineTests
    {
        private static MegaAspect Aspect(string name, params string[] pairs)
        {
            var a = new MegaAspect { Name = name };
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                a.Values[pairs[i]] = pairs[i + 1];
            }
            return a;
        }

        private static StateMachineDef ShipyardTemplate()
        {
            var def = new StateMachineDef { InitialState = "intact" };
            def.States.Add(new StateDef
            {
                Id = "intact",
                AssetPath = "yard.obj",
                Aspects = { Aspect("shipyard", "throughput", "6") },
                ActiveChildren = null   // 全部子节点激活
            });
            def.States.Add(new StateDef
            {
                Id = "ruined",
                AssetPath = "yard_ruin.obj",
                Aspects = { Aspect("shipyard", "throughput", "0") },
                ActiveChildren = new List<string>()   // 全部关闭
            });
            return def;
        }

        /// <summary>未定义状态被拒绝，且实例字段原样不动。</summary>
        [Fact]
        public void UndefinedStateIsRejectedAndInstanceStaysUnchanged()
        {
            StateMachineDef def = ShipyardTemplate();
            var inst = new NodeStateInstance();
            Assert.True(NodeStateLogic.TryMarkBuilt(def, inst));

            Assert.False(NodeStateLogic.TrySetState(def, inst, "exploded", out string? error));
            Assert.Equal("UnknownNodeState:exploded", error);
            Assert.Equal("intact", inst.CurrentState);
        }

        /// <summary>切换时记录来源状态，便于“切回去恢复原样”。</summary>
        [Fact]
        public void SwitchingRecordsFromState()
        {
            StateMachineDef def = ShipyardTemplate();
            var inst = new NodeStateInstance();
            NodeStateLogic.TryMarkBuilt(def, inst);

            Assert.True(NodeStateLogic.TrySetState(def, inst, "ruined", out _));
            Assert.Equal("ruined", inst.CurrentState);
            Assert.Equal("intact", inst.FromState);
        }

        /// <summary>各状态的数据各自保存：切走再切回，运行时改过的值仍在。</summary>
        [Fact]
        public void PerStateDataIsPreservedAcrossSwitches()
        {
            StateMachineDef def = ShipyardTemplate();
            var inst = new NodeStateInstance();
            NodeStateLogic.TryMarkBuilt(def, inst);

            // 运行期间修改 intact 状态的数据
            inst.DataByState["intact"][0].Values["throughput"] = "9";

            Assert.True(NodeStateLogic.TrySetState(def, inst, "ruined", out _));
            Assert.Equal("0", inst.DataByState["ruined"][0].Values["throughput"]);

            Assert.True(NodeStateLogic.TrySetState(def, inst, "intact", out _));
            Assert.Equal("9", inst.DataByState["intact"][0].Values["throughput"]);
        }

        /// <summary>首次进入某状态时，从模板播种一份数据（且与模板不共享引用）。</summary>
        [Fact]
        public void FirstEntrySeedsDataFromTemplate()
        {
            StateMachineDef def = ShipyardTemplate();
            var inst = new NodeStateInstance();

            Assert.True(NodeStateLogic.TrySetState(def, inst, "ruined", out _));
            Assert.Equal("0", inst.DataByState["ruined"][0].Values["throughput"]);

            inst.DataByState["ruined"][0].Values["throughput"] = "5";
            Assert.Equal("0", def.Find("ruined")!.Aspect("shipyard")!.Values["throughput"]);
        }

        /// <summary>建造进度与状态独立：切换状态不改变进度。</summary>
        [Fact]
        public void BuildProgressIsIndependentOfState()
        {
            StateMachineDef def = ShipyardTemplate();
            var inst = new NodeStateInstance { BuildProgress = 0.42 };
            Assert.True(NodeStateLogic.TrySetState(def, inst, "ruined", out _));

            Assert.Equal(0.42, inst.BuildProgress);
        }

        /// <summary>建造完成 → 存在 + 进度 1 + 初始状态。</summary>
        [Fact]
        public void MarkBuiltEntersInitialState()
        {
            StateMachineDef def = ShipyardTemplate();
            var inst = new NodeStateInstance();

            Assert.True(NodeStateLogic.TryMarkBuilt(def, inst));
            Assert.True(inst.Exists);
            Assert.Equal(1.0, inst.BuildProgress);
            Assert.Equal("intact", inst.CurrentState);
        }

        /// <summary>子节点激活表跟随状态：intact = 全部（null），ruined = 全部关闭（空表）。</summary>
        [Fact]
        public void ActiveChildrenFollowsStateDefinition()
        {
            StateMachineDef def = ShipyardTemplate();
            var inst = new NodeStateInstance();
            NodeStateLogic.TryMarkBuilt(def, inst);

            Assert.Null(NodeStateLogic.ActiveChildren(def, inst));

            Assert.True(NodeStateLogic.TrySetState(def, inst, "ruined", out _));
            List<string>? active = NodeStateLogic.ActiveChildren(def, inst);
            Assert.NotNull(active);
            Assert.Empty(active!);
        }

        /// <summary>没有任何状态定义的节点：可存在，但拒绝切换状态。</summary>
        [Fact]
        public void TemplateWithoutStatesCannotSwitch()
        {
            var def = new StateMachineDef();
            var inst = new NodeStateInstance();

            Assert.False(NodeStateLogic.TrySetState(def, inst, "any", out string? error));
            Assert.Equal("NoStates", error);
        }

        /// <summary>模板校验：空状态表、重复 id、未知初始状态都要被拒绝。</summary>
        [Fact]
        public void TemplateValidationRejectsBadDefinitions()
        {
            var empty = new StateMachineDef();
            Assert.False(empty.Validate(out string? r1));
            Assert.Equal("NoStates", r1);

            var dup = new StateMachineDef { InitialState = "a" };
            dup.States.Add(new StateDef { Id = "a" });
            dup.States.Add(new StateDef { Id = "a" });
            Assert.False(dup.Validate(out string? r2));
            Assert.Equal("DuplicateState:a", r2);

            var badInit = new StateMachineDef { InitialState = "x" };
            badInit.States.Add(new StateDef { Id = "a" });
            Assert.False(badInit.Validate(out string? r3));
            Assert.Equal("UnknownInitialState:x", r3);
        }
    }
}
