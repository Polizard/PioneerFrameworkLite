using System;
using UnityEngine;

namespace PioneerFramework;

/// <summary>窗口、命中、标签避让与子模组扩展统一使用 UI 单位。</summary>
public readonly record struct WorldPanelLayout(Rect Toolbar, Rect Panel, Rect BodyInfo)
{
    public static WorldPanelLayout For(float width, float height)
    {
        float w = Math.Min(366f, (width - 48f) * .5f);
        // 原版世界指令与主按钮栏在底部，保留整行高度。
        float h = Math.Min(548f, height - 158f - Math.Clamp(height - 490f, 44f, 128f));
        return new(new(16, 90, Math.Min(510, width - 32), 32), new(16, 158, w, h),
            new(width - w - 16, 158, w, Math.Min(h, 426)));
    }

    public bool HasStop { get; init; } = true;

    public WorldPanelLayout FitGroup(bool owned, bool hasStop, float contentHeight)
    {
        var panel = Panel;
        float desired = !owned ? Command(0, 0, 3).yMax - panel.y + 12 :
            (hasStop ? 256 : 231) + Math.Max(74, contentHeight);
        panel.height = Math.Min(panel.height, desired);
        return this with { Panel = panel, HasStop = hasStop };
    }

    public Rect FitBody(float contentHeight)
    {
        var info = BodyInfo;
        if (contentHeight > 0) info.height = Math.Min(info.height, contentHeight + 55);
        return info;
    }

    public Rect Command(int row, int column, int count)
    {
        float w = (Panel.width - 24 - (count - 1) * 6) / count;
        return new(Panel.x + 12 + column * (w + 6), Panel.y + 102 + row * 36, w, 30);
    }

    public Rect Stop => new(Panel.x + 12, Panel.y + 210, Panel.width - 24, HasStop ? 32 : 7);
    public Rect Scroll => new(Panel.x + 8, Stop.yMax + 6, Panel.width - 16, Panel.yMax - Stop.yMax - 14);
    public static Rect QueueFooter(Rect bounds, bool close)
    {
        float w = (bounds.width - 24) / 2;
        return new(bounds.x + 4 + (close ? w + 16 : 0), bounds.yMax - 34, w, 34);
    }
    public static Rect QueueList(Rect bounds, float top) =>
        new(bounds.x + 4, top, bounds.width - 8, Math.Max(0, QueueFooter(bounds, false).y - top - 12));
}

public sealed class WorldGroupSelection
{
    public int Selected { get; private set; } = -1;
    public int Followed { get; private set; } = -1;
    public void Select(int id) => Selected = id;
    public void ToggleFollow(int id) => Followed = Followed == id ? -1 : id;
    public void StopFollowing() => Followed = -1;
    public void Reset() => Selected = Followed = -1;
}
