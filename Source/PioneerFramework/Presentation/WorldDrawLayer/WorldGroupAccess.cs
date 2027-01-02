using System;
using System.Linq;
using RimWorld;
using Verse;

namespace PioneerFramework;

/// <summary>玩家 UI 的权限，与模拟、AI 和调试命令分开。子模组可以授予共享指挥权。</summary>
public static class WorldGroupAccess
{
    public static Func<SpaceEntityGroup, bool>? SharedCommand { get; set; }

    public static bool Allowed(bool active, bool controllable, bool owned, bool delegated) =>
        active && controllable && (owned || delegated);

    public static bool Authorized(SpaceEntityGroup group) =>
        Faction.OfPlayer is { } player && (group.FactionId == player.loadID || SharedCommand?.Invoke(group) == true);

    public static bool CanCommand(SpaceEntityGroup? group) =>
        group is { IsActive: true, IsSurfaceAnchor: false } && Faction.OfPlayer is { } player &&
        Allowed(group.IsActive, group.IsControllableNow(), group.FactionId == player.loadID,
            group.FactionId != player.loadID && SharedCommand?.Invoke(group) == true);

    public static bool CanCommand(int id) => CanCommand(SpaceGameComp.GetCached()?.GetGroupById(id));

    public static bool IsCurrent(SpaceEntityGroup group) =>
        ReferenceEquals(SpaceGameComp.GetCached()?.GetGroupById(group.GroupId), group) && CanCommand(group);

    public static bool Identified(SpaceEntityGroup? g) =>
        g is { IsActive: true, IsSurfaceAnchor: false } &&
        (Authorized(g) || !g.IsStealth || SensorManager.DebugShowGroundTruth);

    public static bool TargetAllowed(SpaceEntityGroup self, SpaceEntityGroup? target) =>
        target != null && target.GroupId != self.GroupId && Identified(target)
        && self.CelestialBodyId == target.CelestialBodyId;

    public static bool CanApproach(SpaceEntityGroup self, SpaceEntityGroup? target) =>
        TargetAllowed(self, target) &&
        (target!.positionBody - self.positionBody).magnitude < SpaceGameComp.ApproachMaxStartDistance;

    public static void Reject() =>
        Messages.Message("PFW_Unavailable".Translate(), MessageTypeDefOf.RejectInput, false);

    // Enter 和取消键均保留计划。可能丢失内容的操作只接受明确点击。
    public static void Confirm(string description, string action, Action commit, bool destructive = false)
    {
        Find.WindowStack.Add(new Dialog_MessageBox(description, action, commit, "CancelButton".Translate(),
            null, null, destructive, () => { }, () => { }));
    }

    public static void ConfirmClear(int id, Action? refresh = null) => ConfirmRemove(id, null, refresh);

    public static void ConfirmRemove(int id, int? from, Action? refresh = null)
    {
        var g = SpaceGameComp.GetCached()?.GetGroupById(id);
        if (g == null || !CanCommand(g)) { Reject(); return; }
        var expected = g.plannedManeuvers.ToArray();
        int target = g.rendezvousTargetId;
        bool guided = g.HasRendezvousGuidance;
        if (from.HasValue && (from.Value < 0 || from.Value >= expected.Length)) { Reject(); return; }
        string msg = from is > 0 ? "PFW_CancelTail".Translate(id, from.Value + 1, expected.Length - from.Value)
            : "PFW_ClearQuestion".Translate(id, expected.Length);
        if (guided) msg += "\n" + "PFW_EndGuidance".Translate(target);
        Confirm(msg, (from is > 0 ? "PFW_Remove" : "PFW_Clear").Translate(), () =>
        {
            if (!IsCurrent(g) || target != g.rendezvousTargetId || guided != g.HasRendezvousGuidance
                || !g.plannedManeuvers.SequenceEqual(expected)) { Reject(); return; }
            bool ok = from.HasValue ? PhysicsCommands.CancelManeuversFrom(id, from.Value) : PhysicsCommands.ClearManeuvers(id);
            if (ok) refresh?.Invoke();
            else Reject();
        }, true);
    }
}
