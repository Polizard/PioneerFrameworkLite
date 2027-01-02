using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace PioneerFramework;

public static partial class SpaceGroupVisualManager
{
    private static Game? panelGame;
    private static World? panelWorld;
    private static int lastPanelId = -1;
    private static bool expanded;
    private static Vector2 scroll;
    private static float measuredHeight;
    private static readonly List<MapEntry> entries = new();

    public static WorldPanelLayout Layout => WorldPanelLayout.For(UI.screenWidth, UI.screenHeight);

    public static WorldPanelLayout GroupLayout
    {
        get
        {
            var layout = Layout;
            if (selectedGroupId < 0) return layout;
            var g = SpaceGameComp.GetCached()?.GetGroupById(selectedGroupId);
            return layout.FitGroup(CanFocus(g) && WorldGroupAccess.Authorized(g!),
                g != null && (g.HasActiveBurn || g.HasRendezvousGuidance),
                lastPanelId == selectedGroupId ? measuredHeight : 0);
        }
    }

    public static void EnsureWorldContext()
    {
        if (ReferenceEquals(panelGame, Current.Game) && ReferenceEquals(panelWorld, Find.World)) return;
        panelGame = Current.Game;
        panelWorld = Find.World;
        Selection.Reset();
        lastPanelId = -1;
        entries.Clear();
    }

    private static bool CanFocus(SpaceEntityGroup? g) => WorldGroupAccess.Identified(g) && Observable(g);

    private static bool Observable(SpaceEntityGroup? g)
    {
        if (g is not { IsActive: true, IsSurfaceAnchor: false } ||
            (!SensorManager.DebugShowGroundTruth && sensorMgrRef.Get()?.PlayerCanSee(g) == false)) return false;
        var manager = Current.Game?.GetComponent<CelestialBodyManager>();
        return InViewedFrame(g, manager, manager?.GetReferenceFrameId(ViewFrame.ViewedBodyId) ?? -1);
    }

    private static void CenterNative(SpaceEntityGroup group, float blend)
    {
        var driver = Find.WorldCameraDriver;
        if (driver == null) return;
        var direction = (GetDisplayedGroupPosition(group, sensorMgrRef.Get()) - GetOrbitOrigin()).normalized;
        if (direction == Vector3.zero) return;
        var target = Quaternion.Inverse(Quaternion.LookRotation(-direction));
        driver.sphereRotation = Quaternion.Slerp(driver.sphereRotation, target, blend);
    }

    private static void FocusOnce(SpaceEntityGroup g)
    {
        if (!CanFocus(g)) return;
        Selection.StopFollowing();
        if (overlayNavigation != null) overlayNavigation.CenterOnGroup(GetDisplayedGroupPosition(g, sensorMgrRef.Get()));
        else CenterNative(g, 1);
    }

    private static void PickGroup(int id, SpaceGameComp space)
    {
        var e = Event.current;
        WorldCelestialHost.CaptureGroupClick();
        if (e.shift) WorldGroupLabels.TogglePinned(id);
        else
        {
            Find.WorldSelector.ClearSelection();
            Selection.Select(id);
            if (e.clickCount >= 2 && space.GetGroupById(id) is { } g) FocusOnce(g);
        }
        e.Use();
    }

    public static bool PointerOverControls(Vector2 pos)
    {
        var layout = GroupLayout;
        return layout.Toolbar.Contains(pos) || (selectedGroupId >= 0 && layout.Panel.Contains(pos))
            || (Selection.Followed >= 0 && FollowNotice(layout).Contains(pos));
    }

    private static Rect FollowNotice(WorldPanelLayout layout) =>
        new(layout.Panel.x, layout.Toolbar.yMax + 3, layout.Panel.width, 29);

    private static void DrawWorldControls(SpaceGameComp space, WorldCelestialNavigation? nav)
    {
        var e = Event.current;
        if (nav != null) Selection.StopFollowing();
        bool input = !WorldCelestialHost.OverMainButtonBar() && !Find.WindowStack.WindowsPreventCameraMotion &&
            Find.WindowStack.GetWindowAt(UI.MousePositionOnUIInverted) == null && !Find.WindowStack.IsOpen<FloatMenu>();
        bool over = PointerOverControls(e.mousePosition);
        if (input && !over) HandleInput(space);
        var g = selectedGroupId < 0 ? null : space.GetGroupById(selectedGroupId);
        if (selectedGroupId >= 0 && !Observable(g) && WorldGroupLabels.Last(selectedGroupId) == null)
            Selection.Select(-1);
        if (selectedGroupId != lastPanelId)
        {
            lastPanelId = selectedGroupId;
            expanded = false;
            measuredHeight = 0;
            scroll = default;
        }

        if (e.type == EventType.KeyDown && (selectedGroupId >= 0 || Selection.Followed >= 0))
        {
            if (WorldViewKeys.HasFocus() && KeyBindingDefOf.Cancel.KeyDownEvent)
            {
                if (selectedGroupId >= 0) Selection.Select(-1);
                else Selection.StopFollowing();
                e.Use();
            }
            else if (selectedGroupId >= 0 && g != null && CanFocus(g) && WorldViewKeys.TryRead(e, out var command)
                && Execute(command, g)) e.Use();
        }

        var layout = GroupLayout;
        WorldGroupLabels.Draw(space, selectedGroupId, nav, selectedGroupId < 0 ? null : layout.Panel);
        var oldColor = GUI.color;
        var oldFont = Text.Font;
        var oldAnchor = Text.Anchor;
        var oldWrap = Text.WordWrap;
        bool oldEnabled = GUI.enabled;
        try
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            Text.WordWrap = false;
            GUI.color = Color.white;
            GUI.enabled = oldEnabled && (input || e.type is EventType.Layout or EventType.Repaint);
            if (Selection.Followed >= 0 && Widgets.ButtonText(FollowNotice(layout),
                "PFW_FollowNotice".Translate(Selection.Followed))) Selection.StopFollowing();
            if (selectedGroupId >= 0) DrawSelection(layout, space, g);
        }
        finally
        {
            GUI.enabled = oldEnabled;
            GUI.color = oldColor;
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
        }
        // 两个 Harmony 后置钩子的执行顺序不固定，导航栏由其自己的绘制函数消费事件。
        if (input && over && !layout.Toolbar.Contains(e.mousePosition) &&
            e.type is EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag or EventType.ScrollWheel)
            e.Use();
    }

    private static bool Execute(WorldGroupCommand action, SpaceEntityGroup g)
    {
        if (action == WorldGroupCommand.Follow)
        {
            if (overlayNavigation != null || !CanFocus(g)) return false;
            Selection.ToggleFollow(g.GroupId);
            return true;
        }
        if (!WorldGroupAccess.IsCurrent(g)) return false;
        switch (action)
        {
            case WorldGroupCommand.Plan: return ManeuverPlanner.TryOpen(g.GroupId);
            case WorldGroupCommand.Queue: Find.WindowStack.Add(new ManeuverQueueWindow(g.GroupId)); break;
            case WorldGroupCommand.Rendezvous: Find.WindowStack.Add(new Window_Rendezvous(g.GroupId)); break;
            default: return false;
        }
        return true;
    }

    private static bool ActionButton(Rect r, string label, bool enabled = true, string tip = "",
        WorldGroupCommand? command = null)
    {
        string hint = command.HasValue && enabled ? WorldViewKeys.Hint(command.Value) : "";
        string full = hint.Length == 0 ? label : label + "  [" + hint + "]";
        bool prev = GUI.enabled;
        bool clicked;
        try
        {
            GUI.enabled = prev && enabled;
            clicked = Widgets.ButtonText(r, full.Truncate(r.width - 10));
        }
        finally { GUI.enabled = prev; }
        TooltipHandler.TipRegion(r, tip.Length > 0 ? full + "\n" + tip : full);
        return clicked && enabled && prev;
    }

    private static void Line(Rect rect, string text, Color color)
    {
        GUI.color = color;
        string fit = text.Truncate(rect.width);
        Widgets.Label(rect, fit);
        if (fit != text) TooltipHandler.TipRegion(rect, text);
        GUI.color = Color.white;
    }

    private static void DrawSelection(WorldPanelLayout l, SpaceGameComp space, SpaceEntityGroup? group)
    {
        Rect p = l.Panel;
        float x = p.x + 12, y = p.y + 7, width = p.width - 24;
        var observed = WorldGroupLabels.Last(selectedGroupId);
        bool known = CanFocus(group);
        bool owned = known && WorldGroupAccess.Authorized(group!);
        bool control = owned && WorldGroupAccess.CanCommand(group);
        bool stale = !Observable(group) || observed?.Stale == true;
        DrawPanelBackground(p, false);
        if (ActionButton(new Rect(p.xMax - 41, y, 30, 26), "×", true, "PFW_Close".Translate()))
        {
            Selection.Select(-1);
            return;
        }
        string title = observed?.Title ?? (known ? "G" + group!.GroupId : "PFW_Unknown".Translate().ToString());
        Line(new Rect(x, y, width - 34, 26), title, CyanColor);
        string task = stale ? "PF_WorldGroup_Stale".Translate() : !known ? "PFW_Unknown".Translate() : !owned ? "PFW_ReadOnly".Translate()
            : !control ? "PFW_NoControl".Translate()
            : group!.HasActiveBurn ? "PFW_Burning".Translate(group.remainingBurnDV.ToString("F1"))
            : group.HasApproachGuidance ? "PFW_Approaching".Translate(group.ApproachTargetId)
            : group.HasRendezvousGuidance ? "PFW_Guiding".Translate(group.rendezvousTargetId)
            : group.plannedManeuvers.Count > 0 ? "PFW_Pending".Translate(group.plannedManeuvers.Count)
            : "PFW_Idle".Translate();
        if (stale && observed is { ObservedAt: >= 0 } seen)
            task += "  ·  " + "PFW_Age".Translate(Math.Max(0, (long)(PhysicsTickNow() - seen.ObservedAt)));
        string body = Current.Game.GetComponent<CelestialBodyManager>()?.GetBodyName(ViewFrame.ViewedBodyId) ?? "";
        Line(new Rect(x, y + 25, width, 22), body + "  ·  " + task, stale || !control ? WarnColor : OkColor);
        Text.Font = GameFont.Tiny;
        string stats = "PF_WorldGroup_Height".Translate(observed?.Height ?? "—") + "   " +
            "PF_WorldGroup_Speed".Translate(observed?.Speed ?? "—");
        Line(new Rect(x, y + 47, width, 21), stats, Color.white);
        if (owned)
        {
            var (dv, max, mass, capacity) = space.GetGroupDeltaV(group!);
            Rect fuel = new(x, y + 67, width, 21);
            Line(fuel, "PFW_Fuel".Translate(dv.ToString("F0"), max.ToString("F0"), mass.ToString("F0")), Color.white);
            TooltipHandler.TipRegion(fuel, "PFW_DvTip".Translate(capacity.ToString("F0")));
        }
        Text.Font = GameFont.Small;
        Rect First(int col) => l.Command(0, col, 3);
        if (ActionButton(First(0), "PFW_Focus".Translate(), known, "PFW_FocusTip".Translate())) FocusOnce(group!);
        if (ActionButton(First(1), (Selection.Followed == selectedGroupId ? "PFW_StopFollow" : "PFW_Follow").Translate(),
            known && overlayNavigation == null, overlayNavigation != null ? "PFW_NativeOnly".Translate() : "PFW_FollowTip".Translate(),
            WorldGroupCommand.Follow)) Execute(WorldGroupCommand.Follow, group!);
        if (ActionButton(First(2), (WorldGroupLabels.Pinned(selectedGroupId) ? "PFW_Unpin" : "PFW_Pin").Translate(),
            true, "PFW_PinTip".Translate())) WorldGroupLabels.TogglePinned(selectedGroupId);
        if (!owned) return;
        var g = group!;
        string why = control ? "" : "PFW_NoControl".Translate();
        if (ActionButton(l.Command(1, 0, 2), "PFW_Plan".Translate(), control, why, WorldGroupCommand.Plan))
            Execute(WorldGroupCommand.Plan, g);
        if (ActionButton(l.Command(1, 1, 2), "PFW_Queue".Translate(g.plannedManeuvers.Count), control, why, WorldGroupCommand.Queue))
            Execute(WorldGroupCommand.Queue, g);
        if (ActionButton(l.Command(2, 0, 2), "PFW_Rendezvous".Translate(), control, why, WorldGroupCommand.Rendezvous))
            Execute(WorldGroupCommand.Rendezvous, g);
        if (ActionButton(l.Command(2, 1, 2), "PFW_Approach".Translate(), control, control ? "PFW_ApproachTip".Translate() : why))
            ChooseApproach(g, space);
        DrawStop(l.Stop, g, space, control);
        DrawScrollable(l.Scroll, g, space, control);
    }

    private static void DrawStop(Rect area, SpaceEntityGroup g, SpaceGameComp space, bool control)
    {
        if (!g.HasActiveBurn && !g.HasRendezvousGuidance)
        {
            Widgets.DrawLineHorizontal(area.x, area.center.y, area.width);
            return;
        }
        Rect stop = area;
        if (g.HasActiveBurn && g.HasRendezvousGuidance) stop.width = (area.width - 6) / 2;
        if (g.HasActiveBurn)
        {
            GUI.color = new Color(1f, .55f, .48f);
            if (ActionButton(stop, "PFW_Abort".Translate(), control, "PFW_AbortTip".Translate())
                && WorldGroupAccess.IsCurrent(g)) space.EmergencyStopBurn(g);
            GUI.color = Color.white;
            stop.x += stop.width + 6;
        }
        if (g.HasRendezvousGuidance &&
            ActionButton(stop, (g.HasApproachGuidance ? "PFW_StopApproach" : "PFW_StopGuide").Translate(), control)
            && WorldGroupAccess.IsCurrent(g)) g.ClearRendezvousGuidance();
    }

    private static void DrawScrollable(Rect outer, SpaceEntityGroup g, SpaceGameComp space, bool control)
    {
        bool needsBar = measuredHeight > outer.height;
        Rect view = new(0, 0, outer.width - (needsBar ? 18 : 0), Math.Max(outer.height, measuredHeight));
        Widgets.BeginScrollView(outer, ref scroll, view);
        float y = 0;
        try
        {
            float w = view.width - 8;
            if (ActionButton(new Rect(4, y, (w - 6) / 2, 29), "PFW_Orbit".Translate(), control))
                ChooseOrbit(g, space);
            if (ActionButton(new Rect(4 + (w + 6) / 2, y, (w - 6) / 2, 29), "PFL_LandingOpen".Translate(), control))
                Find.WindowStack.Add(new Window_LandingTarget(g.GroupId));
            y += 35;
            var carrier = GetMapEntityForGroup(g, entries);
            if (carrier != null && entries.Count > 0)
            {
                if (ActionButton(new Rect(4, y, (w - 6) / 2, 29), "PFW_Enter".Translate(), true))
                    OpenMapEntryMenu(g, entries, space);
                string manage = "PFW_Manage".Translate();
                if (space.ActiveRestoreOperation is { } restore && restore.TargetEntity == carrier)
                    manage = "PFW_Restoring".Translate(restore.Progress.ToString("P0"));
                else if (space.ActiveArchiveOperation is { } archive && archive.TargetEntity == carrier)
                    manage = "PFW_Archiving".Translate(archive.Progress.ToString("P0"));
                if (ActionButton(new Rect(4 + (w + 6) / 2, y, (w - 6) / 2, 29), manage,
                    control && space.ActiveArchiveOperation == null && space.ActiveRestoreOperation == null))
                    ManageMap(g, carrier, space);
                y += 35;
            }
            if (control && SpaceGroupPanelActionRegistry.Actions.Count > 0)
            {
                var context = BuildGroupActionContext(g, space);
                var actions = VisibleGroupActions(context);
                if (actions.Count > 0) DrawPanelGroupActions(view, ref y, context, actions, space);
            }
            if (ActionButton(new Rect(4, y, w, 29), (expanded ? "PFW_Collapse" : "PFW_Details").Translate()))
                expanded = !expanded;
            y += 35;
            if (expanded) DrawDetails(g, space, w, ref y);
        }
        finally
        {
            Widgets.EndScrollView();
            measuredHeight = y + 4;
            scroll.y = Mathf.Clamp(scroll.y, 0, Math.Max(0, measuredHeight - outer.height));
        }
    }
}
