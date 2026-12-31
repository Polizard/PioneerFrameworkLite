using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Testing;
using RimWorld;
using UnityEngine;
using Verse;

namespace NFexp.UI;

public static class FlightDesk
{
    public static string T(string key) => ("NFexp_UI_" + key).Translate().ToString();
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

    public static string Stage(GroundOrderRecord? order) => T(order?.phase switch
    {
        GroundOrderPhase.Building or GroundOrderPhase.Ordered => "Building",
        GroundOrderPhase.Built => "Ready",
        GroundOrderPhase.Countdown when order.waitingForOperatorTicks > 0 || order.countdownTicksTotal == order.countdownTicksLeft => "Waiting",
        GroundOrderPhase.Countdown => "Countdown",
        GroundOrderPhase.Failed => "Failed",
        GroundOrderPhase.Cancelled => "Cancelled",
        GroundOrderPhase.Launched => "Launched",
        _ => "Idle"
    });

    public static void NotifyPad(CompLaunchPad? pad, string message, MessageTypeDef type)
    {
        if (pad?.parent is { Spawned: true } target)
            Messages.Message(Name(target)+" · "+message,target,type,false);
        else Messages.Message(message,type,false);
    }

    public static void NotifyResult(AerospaceGroundService service, LaunchRecord flight)
    {
        var order = service.GetOrder(flight.orderId);
        var pad = order == null ? null : service.PadOf(order);
        var status = T(flight.orbitSuccess ? flight.IsOrbital ? "Orbit" : "SafeReturn" :
            flight.safeReturn ? "ReturnedNoData" : flight.orbitConfirmed && flight.IsOrbital ? "NoReward" : "FlightFailed");
        if (flight.orbitSuccess && flight.dataGain > 0) status += $"  ·  {T("Data")} +{flight.dataGain:0.##}";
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
    public static string Units(float kg) => $"{ThingDefOf.Chemfuel.LabelCap} × {Math.Ceiling(kg / 100f):0}";
    public static string Summary(CompLaunchPad pad) => Stage(pad.CurrentOrder) + (pad.IsSimple ? " · " + T("Sounding") : " · " + Power(pad.Powered));
    public static string StandState(CompEngineStand stand) => stand.IsBurning ? $"{T("Burning")} {stand.Progress01:P0}"
        : stand.HasProject ? T("Preparing") : T("Idle");
}
