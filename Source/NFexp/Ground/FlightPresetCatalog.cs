using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using Verse;

namespace NFexp.Ground;

/// <summary>装配中心的设计入口。子模组可以登记使用现有飞行程序的构型及其完整本地化键。</summary>
public sealed record FlightPreset(string Id, string LabelKey, Func<RocketDesignSpec> Build,
    Func<RocketDesignSpec?,bool> Matches, Func<bool> Available)
{
    public string Label => LabelKey.Translate().ToString();

    public static readonly FlightPreset Starter = new(FirstFlightPreset.DesignId, "NFexp_UI_Twin",
        FirstFlightPreset.BuildFirstFlight,FirstFlightPreset.MatchesFirstFlight,()=>true);
    public static readonly FlightPreset HeavyShuttle = new(StationPreset.CarrierDesignId, "NFexp_UI_HeavyShuttle",
        StationPreset.BuildCarrier, StationPreset.MatchesCarrier,
        () => HasTransportParts(FirstFlightPreset.PartShuttleVehicle, StationPreset.HeavyTank, StationPreset.HeavyEngine));
    public static FlightPreset? FindCarrier(RocketDesignSpec design) => HeavyShuttle.Matches(design) ? HeavyShuttle : Find(design);
    public static bool DockingOpen() => AerospaceProgram.Instance?.IsActivityOpen(AerospaceConstants.ActivityRendezvousDocking)==true;
    public static bool HasPart(string name) => DefDatabase<ShipPartDef>.GetNamedSilentFail(name) != null;

    static readonly List<FlightPreset> entries = new()
    {
        Starter,
        new(FirstFlightPreset.ReentryDesignId,"NFexp_UI_Reentry",FirstFlightPreset.BuildReentry,
            FirstFlightPreset.MatchesReentry,()=>HasPart(FirstFlightPreset.PartReentryVehicle)),
        new(FirstFlightPreset.ShuttleDesignId,"NFexp_UI_Shuttle",FirstFlightPreset.BuildShuttle,
            FirstFlightPreset.MatchesShuttle,()=>HasPart(FirstFlightPreset.PartShuttleVehicle)),
        new(FirstFlightPreset.DockingDesignId,"NFexp_UI_DockTest",FirstFlightPreset.BuildDockingTester,
            FirstFlightPreset.MatchesDockingTester,()=>HasPart(FirstFlightPreset.PartDockingModule) && DockingOpen())
    };

    public static IReadOnlyList<FlightPreset> Entries => entries;

    // T4 运输船预设（小型载人/客货混合/无人货运/返回货运）：独立于科学任务 Entries，避免科学路径回归。
    static readonly List<FlightPreset> transportEntries = new()
    {
        new(TransportPreset.SmallCrewedDesignId, TransportPreset.LabelKeySmallCrewed, TransportPreset.BuildSmallCrewed, TransportPreset.MatchesSmallCrewed,
            () => HasTransportParts(TransportPreset.PartServiceModule, TransportPreset.PartCrewCabin, TransportPreset.PartDockingModule, TransportPreset.PartReturnModule)),
        new(TransportPreset.MixedCargoDesignId, TransportPreset.LabelKeyMixedCargo, TransportPreset.BuildMixedCargo, TransportPreset.MatchesMixedCargo,
            () => HasTransportParts(TransportPreset.PartServiceModule, TransportPreset.PartCrewCabin, TransportPreset.PartCargoBay, TransportPreset.PartDockingModule, TransportPreset.PartReturnModule)),
        new(TransportPreset.UncrewedCargoDesignId, TransportPreset.LabelKeyUncrewedCargo, TransportPreset.BuildUncrewedCargo, TransportPreset.MatchesUncrewedCargo,
            () => HasTransportParts(TransportPreset.PartServiceModule, TransportPreset.PartCargoBay, TransportPreset.PartDockingModule)),
        new(TransportPreset.ReturnCargoDesignId, TransportPreset.LabelKeyReturnCargo, TransportPreset.BuildReturnCargo, TransportPreset.MatchesReturnCargo,
            () => HasTransportParts(TransportPreset.PartServiceModule, TransportPreset.PartCargoBay, TransportPreset.PartDockingModule, TransportPreset.PartReturnModule))
    };

    /// <summary>T4 运输船预设（与科学任务 Entries 分表；旧科学路径不读此列表）。</summary>
    public static IReadOnlyList<FlightPreset> TransportEntries => transportEntries;

    public static bool Register(FlightPreset preset)
    {
        if (string.IsNullOrWhiteSpace(preset.Id) || string.IsNullOrWhiteSpace(preset.LabelKey) ||
            entries.Any(p => p.Id == preset.Id)) return false;
        entries.Add(preset);
        return true;
    }

    public static FlightPreset? Find(RocketDesignSpec design) => entries.FirstOrDefault(p => p.Matches(design));
    public static FlightPreset? FindTransport(RocketDesignSpec design) => transportEntries.FirstOrDefault(p => p.Matches(design));
    private static bool HasTransportParts(params string[] defNames)
    {
        for (int i = 0; i < defNames.Length; i++) if (!HasPart(defNames[i])) return false;
        return true;
    }
    public static bool HasDock(RocketDesignSpec design) => design.parts?.Any(p => p?.defName == FirstFlightPreset.PartDockingModule) == true;
}
