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

    public static bool Register(FlightPreset preset)
    {
        if (string.IsNullOrWhiteSpace(preset.Id) || string.IsNullOrWhiteSpace(preset.LabelKey) ||
            entries.Any(p => p.Id == preset.Id)) return false;
        entries.Add(preset);
        return true;
    }

    public static FlightPreset? Find(RocketDesignSpec design) => entries.FirstOrDefault(p => p.Matches(design));
    public static bool HasDock(RocketDesignSpec design) => design.parts?.Any(p => p?.defName == FirstFlightPreset.PartDockingModule) == true;
}