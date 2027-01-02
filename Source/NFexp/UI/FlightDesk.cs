using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Testing;
using RimWorld;
using RimWorld.Planet;
using PioneerFramework;
using PioneerFramework.Launch;
using UnityEngine;
using Verse;

namespace NFexp.UI;

public static class FlightDesk
{
    public static string T(string key) => ("NFexp_UI_" + key).Translate().ToString();
    public static string F(string key, params NamedArgument[] args) => ("NFexp_UI_"+key).Translate(args).ToString();

    public static string CargoNames(IEnumerable<Thing> things) =>
        string.Join(" · ",things.Select(t=>t.LabelCap.ToString()));

    public static string PayloadLabel(string name) =>
        string.IsNullOrWhiteSpace(name) ? T("UnknownItem") :
        DefDatabase<ThingDef>.GetNamedSilentFail(name)?.LabelCap.ToString() ?? T("UnknownItem");

    public static string Goal(FlightTask? task, bool docking = false)
    {
        if (task == null) return T("UnsupportedMission");
        if (task.Mission == StationPreset.MissionTransportCore) return T("TransportGoal");
        var requirement = task.RequiredPayload == null ? T("OptionalCargo") :
            F("RequiresItem",PayloadLabel(task.RequiredPayload));
        return T(docking ? "DockOrbitGoal" : task.GoalKey)+" · "+requirement;
    }

    public static string Name(Thing thing)
    {
        var map = thing.Map;
        if (map == null) return thing.LabelShort;
        var pos = thing.Position;
        string area = T(pos.z >= map.Size.z / 2 ? (pos.x < map.Size.x / 2 ? "NW" : "NE")
            : pos.x < map.Size.x / 2 ? "SW" : "SE");
        var others = map.listerThings.ThingsOfDef(thing.def);
        int index = 1;
        foreach (var t in others) if (t.thingIDNumber < thing.thingIDNumber) index++;
        return others.Count > 1 ? $"{thing.LabelShort} {index} · {area}" : thing.LabelShort;
    }

    public static string Stage(GroundOrderRecord? order) => order?.ServicePending == true ? T("Servicing") : T(order?.phase switch
    {
        GroundOrderPhase.Building or GroundOrderPhase.Ordered => "Building",
        GroundOrderPhase.Built => "Ready",
        GroundOrderPhase.Countdown when order.waitingForOperatorTicks > 0 || order.countdownTicksTotal == order.countdownTicksLeft => "Waiting",
        GroundOrderPhase.Countdown => "Countdown",
        GroundOrderPhase.Failed => "Failed",
        GroundOrderPhase.Cancelled => "Cancelled",
        GroundOrderPhase.Launched => "Launched",
        GroundOrderPhase.ProductReady => "ProductReady",
        _ => "Idle"
    });

    public static void NotifyPad(CompLaunchPad? pad, string message, MessageTypeDef type)
    {
        if (pad?.parent is { Spawned: true } target)
            Messages.Message(Name(target)+" · "+message,target,type,false);
        else Messages.Message(message,type,false);
    }

    public static PlanetTile? RemoteContact(LaunchRecord flight)
    {
        if (!flight.missedHome || flight.contactTileId < 0) return null;
        var layer = GetSurfaceState.GetLayerForBody(Current.Game?.GetComponent<CelestialBodyManager>(), flight.targetBodyId);
        if (layer == null || flight.contactTileId >= layer.TilesCount) return null;
        return new PlanetTile(flight.contactTileId, layer);
    }

    public static void NotifyResult(AerospaceGroundService service, LaunchRecord flight)
    {
        var order = service.GetOrder(flight.orderId);
        var pad = order == null ? null : service.PadOf(order);
        if (flight.missionKind == StationPreset.MissionTransportCore)
        {
            string transportStatus = T(flight.orbitSuccess ? "TransportSucceeded" : "Failed");
            NotifyPad(pad, transportStatus, flight.orbitSuccess ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.NegativeEvent);
            return;
        }
        var status = T(flight.orbitSuccess ? flight.IsOrbital ? "Orbit" : "SafeReturn" :
            flight.missedHome ? "MissedHome" : flight.safeReturn ? "ReturnedNoData" : flight.orbitConfirmed && flight.IsOrbital ? "NoReward" : "FlightFailed");
        if (flight.orbitSuccess && flight.dataGain > 0) status += $"  ·  {T("Data")} +{flight.dataGain:0.##}";
        if (flight.missedHome)
        {
            if (RemoteContact(flight) is { } tile) Messages.Message(status, new LookTargets(new GlobalTargetInfo(tile)), MessageTypeDefOf.NegativeEvent, false);
            else Messages.Message(status, MessageTypeDefOf.NegativeEvent, false);
            return;
        }
        NotifyPad(pad, status, flight.orbitSuccess ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.NegativeEvent);
    }

    public static void Open(Thing target, bool list = false)
    {
        var current = Find.WindowStack.WindowOfType<Window_NFexpLaunch>();
        if (current != null) current.Show(target, list);
        else Find.WindowStack.Add(new Window_NFexpLaunch(target, list));
    }

    public static IEnumerable<Gizmo> Commands(Thing target, string label)
    {
        if (!target.Spawned || target.Faction != Faction.OfPlayer) yield break;
        yield return new Command_Action
        {
            defaultLabel = T(label), defaultDesc = target.def.description, icon = target.def.uiIcon,
            action = () => Open(target)
        };
        yield return new Command_Action
        {
            defaultLabel = T("Projects"), defaultDesc = T("ViewAll"),
            icon = TexButton.Info, action = () => Open(target, true)
        };
    }

    public static void Ring(Thing parent, float radius)
    {
        if (parent.Spawned) PlaceWorker_Flight.Coverage(parent.def,parent.Position,radius,parent);
    }

    public static bool Valid(Thing? t) => t?.Spawned == true && t.Map == Find.CurrentMap && t.Faction == Faction.OfPlayer;
    public static void RejectReason(string key, string detail)
    {
        if (Prefs.DevMode && !string.IsNullOrWhiteSpace(detail)) Log.Message("[NFexp] "+detail);
        Reject(T(key));
    }

    public static void Reject(string why) => Messages.Message(why, MessageTypeDefOf.RejectInput, false);

    public static void Locate(Thing target)
    {
        if (!target.Spawned) { Reject(T("Gone")); return; }
        CameraJumper.TryJumpAndSelect(target);
    }

    public static int Distance(Thing a, Thing b) => (int)Math.Ceiling((a.Position - b.Position).LengthHorizontal);
    public static string Range(Thing a, Thing b) => Distance(a,b) + " " + T("Cells");
    public static string Power(bool on) => T(on ? "Powered" : "NoPower");
    public static string Fuel(float kg) => $"{kg / 1000f:0.##} t";
    public static string Units(float kg) => $"{ThingDefOf.Chemfuel.LabelCap} × {Math.Ceiling(kg / NfFuelingCore.ChemfuelKgPerUnit):0}";
    public static string Summary(CompLaunchPad pad)
    {
        var order = pad.CurrentOrder;
        var status = order != null ? Stage(order) :
            pad.Manifest?.Recovering == true ? T("Recover") :
            pad.ReturningFlight is { approachNotified:true } ? T("Landing") :
            pad.AwaitingFlight ? T("AwaitFlight") : T("Idle");
        return status + (pad.IsSimple ? " · " + T("Sounding") : " · " + Power(pad.Powered));
    }
    public static string StandState(CompEngineStand stand) => stand.IsBurning ? $"{T("Burning")} {stand.Progress01:P0}"
        : stand.HasProject ? T("Preparing") : stand.HasStock ? T("Unpack") : T("Idle");
}
