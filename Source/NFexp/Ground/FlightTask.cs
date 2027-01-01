using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Payload;
using NFexp.Research;
using PioneerFramework.GroundAssembly;

namespace NFexp.Ground;

/// <summary>任务约束用于准备、发射复核及任务描述。活动记录仍按实际飞行事件独立审核。</summary>
public sealed record FlightTask(string Mission, string Event, string GoalKey, string? RequiredPayload)
{
    public static readonly FlightTask Orbital = new(FirstFlightPreset.MissionOrbital,
        AerospaceConstants.EventOrbitInsertion, "OrbitGoal", PayloadCatalog.ScienceDefName);
    public static readonly FlightTask Sounding = new(FirstFlightPreset.MissionSounding,
        AerospaceConstants.EventLaunchSuccess, "AboveAirGoal", PayloadCatalog.ScienceDefName);
    public static readonly FlightTask Reentry = new(FirstFlightPreset.MissionReentry,
        AerospaceConstants.EventReentrySuccess, "RoundTripGoal", PayloadCatalog.ScienceDefName);
    public static readonly FlightTask Shuttle = new(FirstFlightPreset.MissionShuttle,
        AerospaceConstants.EventShuttleFlight, "RoundTripGoal", null);
    /// <summary>运送已完工的独立航天器（首站核心舱）：不占科学载荷槽，不要求科学件。</summary>
    public static readonly FlightTask TransportCore = new(StationPreset.MissionTransportCore,
        "CoreTransport", "TransportGoal", null);

    public static FlightTask? For(string mission) => mission switch
    {
        FirstFlightPreset.MissionOrbital => Orbital,
        FirstFlightPreset.MissionSounding => Sounding,
        FirstFlightPreset.MissionReentry => Reentry,
        FirstFlightPreset.MissionShuttle => Shuttle,
        StationPreset.MissionTransportCore => TransportCore,
        _ => null
    };

    public static FlightTask ForDesign(RocketDesignSpec design) =>
        FirstFlightPreset.MatchesSoundingDesign(design) ? Sounding :
        FirstFlightPreset.MatchesReentry(design) ? Reentry :
        FirstFlightPreset.MatchesShuttle(design) ? Shuttle : Orbital;

    public bool CanServe(int capacity, IReadOnlyCollection<string> allowed, Func<string,bool> defined) =>
        capacity >= 0 && (RequiredPayload == null || capacity > 0 &&
            allowed.Contains(RequiredPayload, StringComparer.Ordinal) && defined(RequiredPayload));

    public bool CanServe(CompPayloadManifest manifest) =>
        CanServe(manifest.Props.maxItems,manifest.AllowedDefNames,
            name => Verse.DefDatabase<Verse.ThingDef>.GetNamedSilentFail(name) != null);

    public bool Satisfied(IEnumerable<string> cargo) =>
        RequiredPayload == null || cargo.Contains(RequiredPayload, StringComparer.Ordinal);

    // 优先保留必需件的位置，多余的空位才可用于选装。
    public bool Accepts(string name, int free, bool requirementMet) =>
        Mission != StationPreset.MissionTransportCore && free > 0 &&
        (RequiredPayload == null || requirementMet || free > 1 || name == RequiredPayload);

    public bool Accepts(CompPayloadManifest manifest, string name) =>
        CanServe(manifest) && Accepts(name, manifest.Props.maxItems - manifest.Count,
            RequiredPayload == null || manifest.HasDef(RequiredPayload));
}
