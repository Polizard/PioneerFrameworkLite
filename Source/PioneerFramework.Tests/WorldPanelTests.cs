using System;
using System.Linq;
using UnityEngine;
using Xunit;

namespace PioneerFramework.Tests;

public sealed class WorldPanelTests
{
    [Theory]
    [InlineData(960, 600)]
    [InlineData(1280, 720)]
    [InlineData(1366, 768)]
    [InlineData(1600, 900)]
    [InlineData(1920, 1080)]
    public void ToolbarCommandsAndScrollableBodyDoNotOverlap(int width, int height)
    {
        var l = WorldPanelLayout.For(width, height);
        Assert.True(l.Toolbar.yMax <= l.Panel.yMin);
        Assert.True(l.Panel.yMax <= height - 35);
        if (height >= 620) Assert.True(l.Panel.yMax <= height - 128);
        var readOnly = l.FitGroup(false, false, 0);
        var idle = l.FitGroup(true, false, 74);
        var busy = l.FitGroup(true, true, 1200);
        Assert.True(readOnly.Panel.yMax < idle.Panel.yMax);
        Assert.True(readOnly.Command(0, 2, 3).yMax < readOnly.Panel.yMax);
        Assert.Equal(idle.Command(2, 1, 2), busy.Command(2, 1, 2));
        Assert.True(idle.Scroll.height >= 1 && busy.Scroll.height >= 1);
        Assert.True(idle.Scroll.yMax < idle.Panel.yMax && busy.Scroll.yMax < busy.Panel.yMax);
        Assert.True(l.FitBody(100).height < l.BodyInfo.height);
        Assert.Equal(l.BodyInfo, l.FitBody(1000));
        Assert.True(l.Panel.xMax < l.BodyInfo.xMin);
        Assert.True(l.BodyInfo.yMax <= height - 35);
        Assert.True(l.Scroll.height > 0 && l.Scroll.yMax <= l.Panel.yMax);
        Assert.True(l.Stop.yMax <= l.Scroll.yMin);
        Assert.True(l.Command(2, 1, 2).yMax <= l.Stop.yMin);
        for (int row = 0; row < 3; row++)
        {
            int count = row == 0 ? 3 : 2;
            for (int i = 0; i < count; i++)
            {
                Rect button = l.Command(row, i, count);
                Assert.True(l.Panel.Contains(button.center));
                Assert.True(button.height >= 28 && button.width >= 88);
                if (i > 0) Assert.False(button.Overlaps(l.Command(row, i-1, count)));
            }
        }
    }

    [Fact]
    public void InspectingAndClearingDoesNotRedirectFollow()
    {
        var selection = new WorldGroupSelection();
        selection.Select(13);
        selection.ToggleFollow(13);
        selection.Select(2);
        Assert.Equal(13, selection.Followed);
        selection.Select(-1);
        Assert.Equal(13, selection.Followed);
        selection.Reset();
        Assert.Equal(-1, selection.Followed);
        Assert.Equal(-1, selection.Selected);
    }

    [Fact]
    public void CommandsRequireAuthorityAndWorkingControls()
    {
        Assert.True(WorldGroupAccess.Allowed(true, true, true, false));
        Assert.False(WorldGroupAccess.Allowed(true, true, false, false));
        Assert.False(WorldGroupAccess.Allowed(true, false, true, true));
        Assert.False(WorldGroupAccess.Allowed(false, true, true, true));
        Assert.True(WorldGroupAccess.Allowed(true, true, false, true));
    }

    [Fact]
    public void WorldKeysDoNotStealOriginalOrModifiedBindings()
    {
        var native = new[] { KeyCode.F, KeyCode.Q, KeyCode.R, KeyCode.M, KeyCode.Alpha5 };
        Assert.All(native, k => Assert.False(WorldViewKeys.Usable(k, true, false, true)));
        Assert.False(WorldViewKeys.Usable(KeyCode.Alpha6, false, false, false));
        Assert.False(WorldViewKeys.Usable(KeyCode.Alpha6, true, true, false));
        Assert.False(WorldViewKeys.Usable(KeyCode.None, true, false, false));
        Assert.True(WorldViewKeys.Usable(KeyCode.Alpha6, true, false, false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e500")]
    public void InvalidParametersCannotReuseAnOldCalculation(string input)
    {
        Assert.False(PlanEditorView.TryNumber(input, out _));
        Assert.True(PlanEditorView.TryNumber("-15", out double result));
        Assert.Equal(-15, result);
    }

    [Fact]
    public void QueueFooterIsReservedWhetherEmptyOrFull()
    {
        var bounds = new Rect(0, 0, 600, 490);
        Rect clear = WorldPanelLayout.QueueFooter(bounds, false);
        Rect close = WorldPanelLayout.QueueFooter(bounds, true);
        Assert.True(clear.xMax < close.x && clear.y == close.y);
        Assert.True(close.yMax <= bounds.yMax && close.xMax <= bounds.xMax);
        Assert.True(WorldPanelLayout.QueueList(bounds, 356).yMax < clear.yMin);
    }
}
