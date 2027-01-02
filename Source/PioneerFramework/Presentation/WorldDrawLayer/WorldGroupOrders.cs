using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework;

public static partial class SpaceGroupVisualManager
{
    private static void DrawDetails(SpaceEntityGroup g, SpaceGameComp space, float width, ref float y)
    {
        float top = y;
        void Row(string text)
        {
            Line(new Rect(6, top, width - 4, 23), text, Color.white);
            top += 23;
        }
        Text.Font = GameFont.Tiny;
        Row("PFW_Center".Translate(Current.Game.GetComponent<CelestialBodyManager>().GetBodyName(g.CelestialBodyId),
            (g.positionBody.magnitude / 1000).ToString("N0")));
        Row("PFW_Velocity".Translate(PFViewUiObjectListCore.FormatSpeed(g.velocityBody.magnitude),
            (g.IsCircularOrbit ? "PFW_Circular" : "PFW_Free").Translate()));
        if (g.HasActiveBurn)
        {
            double total = g.remainingBurnDV + g.appliedBurnDV;
            Row("PFW_Progress".Translate(g.appliedBurnDV.ToString("F1"), total.ToString("F1"),
                g.burnConsumedPropellant.ToString("F1")));
        }
        if (g.HasRendezvousGuidance)
        {
            var target = space.GetGroupById(g.rendezvousTargetId);
            if (WorldGroupAccess.TargetAllowed(g, target) &&
                space.TryGetRendezvousReadout(g, target!, out double phase, out double dist, out double rel))
            {
                Row("PFW_Relative".Translate(target!.GroupId, PFViewUiObjectListCore.FormatDistance(dist),
                    PFViewUiObjectListCore.FormatSpeed(rel)));
                double mu = space.GetBodyGM(g.CelestialBodyId);
                double radiusDelta = OrbitMath.SemiMajorAxis(target.positionBody, target.velocityBody, mu) -
                    OrbitMath.SemiMajorAxis(g.positionBody, g.velocityBody, mu);
                if (!g.HasApproachGuidance && double.IsFinite(radiusDelta))
                    Row("PFW_Phase".Translate(phase.ToString("F1"), (radiusDelta / 1000).ToString("F1")));
            }
            else Row("PFW_Unknown".Translate());
        }
        Row("PFW_Sensor".Translate((g.ActivePingEnabled ? "PFW_Active" : "PFW_Passive").Translate(),
            (g.DetectTech.sensitivityMeters / 1000).ToString("N0"), g.SignalStrength.ToString("F3")));
        Row("PFW_Resistance".Translate(g.DetectTech.ecmResist.ToString("F1"), g.DetectTech.eccmResist.ToString("F1")));
        if (g.RadarCap.beamHalfAngleDeg > 0)
            Row("PFW_Beam".Translate(g.RadarCap.beamHalfAngleDeg.ToString("F1"),
                (g.RadarCap.beamRangeMeters / 1000).ToString("N0")));
        if (sensorMgrRef.Get() is { } sensor && sensor.TryGetJamInfo(g.GroupId, out var jam) && jam.jam > 0)
            Row("PFW_Jam".Translate(jam.jam.ToString("F2")));
        Text.Font = GameFont.Small;
        y = top;
    }

    private static void ChooseApproach(SpaceEntityGroup self, SpaceGameComp space)
    {
        var options = new List<FloatMenuOption>();
        foreach (var g in space.GetAllGroups().Where(t => WorldGroupAccess.CanApproach(self, t))
            .OrderBy(t => (t.positionBody - self.positionBody).magnitude))
        {
            string range = PFViewUiObjectListCore.FormatDistance((g.positionBody - self.positionBody).magnitude);
            options.Add(new FloatMenuOption($"G{g.GroupId}   ·   {range}", () =>
            {
                if (!CanStart()) { WorldGroupAccess.Reject(); return; }
                int previous = self.rendezvousTargetId;
                string msg = "PFW_ApproachQuestion".Translate(self.GroupId, g.GroupId, range);
                if (self.HasRendezvousGuidance) msg += "\n" + "PFW_EndGuidance".Translate(previous);
                WorldGroupAccess.Confirm(msg, "PFW_StartApproach".Translate(), () =>
                {
                    if (!CanStart() || self.rendezvousTargetId != previous) { WorldGroupAccess.Reject(); return; }
                    self.RegisterApproachGuidance(g.GroupId,
                        self.currentNetwork == null ? null : new HashSet<PropellantDef> { self.currentNetwork });
                });
            }));
            bool CanStart() => WorldGroupAccess.IsCurrent(self) && ReferenceEquals(space.GetGroupById(g.GroupId), g)
                && WorldGroupAccess.CanApproach(self, g);
        }
        if (options.Count == 0) Messages.Message("PFW_NoApproach".Translate(), MessageTypeDefOf.RejectInput, false);
        else Find.WindowStack.Add(new FloatMenu(options));
    }

    private static void ChooseOrbit(SpaceEntityGroup g, SpaceGameComp space)
    {
        var options = new List<FloatMenuOption>();
        if (g.IsCircularOrbit)
            options.Add(new("PFW_ExitCircular".Translate(), () =>
            {
                if (WorldGroupAccess.IsCurrent(g) && g.IsCircularOrbit) g.RequirePhysics("UI exit circular");
            }));
        else
            options.Add(new("PFW_Circularize".Translate(), () =>
            {
                if (!WorldGroupAccess.IsCurrent(g)) { WorldGroupAccess.Reject(); return; }
                var bodies = Current.Game.GetComponent<CelestialBodyManager>().GetGravitySources();
                var targets = new List<FloatMenuOption>();
                foreach (var body in bodies.OrderByDescending(b => b.bodyId == g.CelestialBodyId))
                {
                    string name = body.label;
                    int id = body.bodyId;
                    string label = id == g.CelestialBodyId ? "PFW_CurrentBody".Translate(name).ToString() : name;
                    targets.Add(new FloatMenuOption(label, () =>
                        WorldGroupAccess.Confirm("PFW_CircularQuestion".Translate(g.GroupId, name),
                            "PFW_Circularize".Translate(), () =>
                            {
                                if (!WorldGroupAccess.IsCurrent(g)) { WorldGroupAccess.Reject(); return; }
                                space.BeginCircularize(g, id);
                            })));
                }
                if (targets.Count > 0) Find.WindowStack.Add(new FloatMenu(targets));
                else WorldGroupAccess.Reject();
            }));
        options.Add(new("PFW_Transfer".Translate(), () =>
        {
            if (WorldGroupAccess.IsCurrent(g)) Find.WindowStack.Add(new OrbitTransferPlanner(g, space));
            else WorldGroupAccess.Reject();
        }));
        Find.WindowStack.Add(new FloatMenu(options));
    }

    private static bool CurrentEntry(SpaceEntityGroup owner, MapEntry wanted, SpaceGameComp space)
    {
        if (!ReferenceEquals(space.GetGroupById(owner.GroupId), owner) || !WorldGroupAccess.Authorized(owner)
            || !owner.IsActive || (wanted.archived && !WorldGroupAccess.IsCurrent(owner))) return false;
        var live = new List<MapEntry>();
        CollectMapEntries(owner, space, live);
        return live.Exists(e => e.entity == wanted.entity && e.mapId == wanted.mapId &&
            e.partId == wanted.partId && e.archived == wanted.archived);
    }

    private static void ManageMap(SpaceEntityGroup g, SpaceEntity entity, SpaceGameComp space)
    {
        var choices = new List<FloatMenuOption>();
        foreach (var item in entries.Where(entry => entry.archived))
            choices.Add(new FloatMenuOption("PFW_Restore".Translate() + " " + item.mapId, () =>
            {
                if (CurrentEntry(g, item, space)) space.BeginRestoreMap(item.entity, item.mapId, item.partId);
                else WorldGroupAccess.Reject();
            }));
        if (entity.HasMap && !entity.IsMapArchived)
        {
            int mapId = entity.MapId;
            choices.Add(new FloatMenuOption("PFW_Archive".Translate() + " " + mapId, () =>
                WorldGroupAccess.Confirm("PFW_ArchiveQuestion".Translate(g.GroupId, mapId), "PFW_Archive".Translate(), () =>
                {
                    if (!WorldGroupAccess.IsCurrent(g) || entity.MapId != mapId ||
                        GetMapEntityForGroup(g) != entity) { WorldGroupAccess.Reject(); return; }
                    var map = SpaceMapGenerator.FindPocketMap(mapId);
                    if (map == null) { WorldGroupAccess.Reject(); return; }
                    if (map.mapPawns.AllPawns.Any())
                        Messages.Message("PFW_Occupied".Translate(), MessageTypeDefOf.RejectInput, false);
                    else space.BeginArchiveMap(entity);
                }, true)));
        }
        if (choices.Count > 0) Find.WindowStack.Add(new FloatMenu(choices));
        else WorldGroupAccess.Reject();
    }
}
