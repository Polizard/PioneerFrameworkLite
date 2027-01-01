using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>T3：世界地图编队面板动作扩展点（注册/排序/重复/清理/按钮与执行契约）。</summary>
    public sealed class SpaceGroupPanelActionTests
    {
        private sealed class ActionStub : ISpaceGroupPanelAction
        {
            public string Id { get; }
            public int Order { get; }
            public bool Visible = true;
            public string Label = "按钮";
            public string Tooltip = "提示";
            public int Executed;
            public string ResultMessage = "完成";
            public bool ResultSuccess = true;

            public ActionStub(string id, int order) { Id = id; Order = order; }

            public bool TryGetButton(SpaceGroupPanelActionContext context, out string label, out string tooltip)
            {
                label = Visible ? Label : "";
                tooltip = Tooltip;
                return Visible;
            }

            public SpaceGroupPanelActionResult Execute(SpaceGroupPanelActionContext context)
            {
                Executed++;
                return ResultSuccess ? SpaceGroupPanelActionResult.Ok(ResultMessage) : SpaceGroupPanelActionResult.Fail(ResultMessage);
            }
        }

        [Fact]
        public void ActionsAreSortedByOrderThenId_AndDuplicateIdsAreRejected()
        {
            SpaceGroupPanelActionRegistry.Clear();
            try
            {
                var late = new ActionStub("z.late", 100);
                var early = new ActionStub("b.early", 10);
                var sameEarly = new ActionStub("a.early", 10);
                Assert.True(SpaceGroupPanelActionRegistry.Register(late, out string e1), e1);
                Assert.True(SpaceGroupPanelActionRegistry.Register(early, out string e2), e2);
                Assert.True(SpaceGroupPanelActionRegistry.Register(sameEarly, out string e3), e3);
                Assert.False(SpaceGroupPanelActionRegistry.Register(new ActionStub("a.early", 999), out string duplicate), duplicate);
                Assert.Contains("已注册", duplicate);
                IReadOnlyList<ISpaceGroupPanelAction> actions = SpaceGroupPanelActionRegistry.Actions;
                Assert.Equal(new[] { "a.early", "b.early", "z.late" }, actions.Select(a => a.Id));
                Assert.Same(sameEarly, SpaceGroupPanelActionRegistry.Find("a.early"));
            }
            finally { SpaceGroupPanelActionRegistry.Clear(); }
        }

        [Fact]
        public void HiddenActionIsSkipped_AndExecuteResultIsReturned()
        {
            SpaceGroupPanelActionRegistry.Clear();
            try
            {
                var visible = new ActionStub("visible", 10);
                var hidden = new ActionStub("hidden", 20) { Visible = false };
                var failed = new ActionStub("failed", 30) { ResultSuccess = false, ResultMessage = "原因" };
                foreach (ISpaceGroupPanelAction a in new ISpaceGroupPanelAction[] { visible, hidden, failed })
                    Assert.True(SpaceGroupPanelActionRegistry.Register(a, out string error), error);

                var context = new SpaceGroupPanelActionContext { groupId = 7, entityIds = new[] { 11 }, mapIds = new[] { 3 } };
                var buttons = new List<ISpaceGroupPanelAction>();
                foreach (ISpaceGroupPanelAction action in SpaceGroupPanelActionRegistry.Actions)
                    if (action.TryGetButton(context, out string label, out _) && !string.IsNullOrWhiteSpace(label)) buttons.Add(action);
                Assert.Equal(new[] { "visible", "failed" }, buttons.Select(a => a.Id));
                Assert.Equal(0, hidden.Executed);
                SpaceGroupPanelActionResult ok = visible.Execute(context);
                Assert.True(ok.success);
                Assert.Equal("完成", ok.message);
                SpaceGroupPanelActionResult bad = failed.Execute(context);
                Assert.False(bad.success);
                Assert.Equal("原因", bad.message);
                Assert.True(SpaceGroupPanelActionRegistry.Unregister("visible"));
                Assert.Null(SpaceGroupPanelActionRegistry.Find("visible"));
                Assert.False(SpaceGroupPanelActionRegistry.Unregister("visible"));
            }
            finally { SpaceGroupPanelActionRegistry.Clear(); }
        }
    }
}
