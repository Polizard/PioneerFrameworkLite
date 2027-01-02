using System;
using System.Collections.Generic;
using NFexp.Ground;
using NFexp.Launch;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using Xunit;

namespace NFexp.Tests;

public sealed class StationCarrierTests
{
    [Fact]
    public void OldFinishedShuttleCanReleaseOnlyItsOwnParkedCoreBeforeCountdown()
    {
        var order = new GroundOrderRecord
        {
            orderId = 3, craftId = 5, payloadCraftId = 2, intent = GroundOrderIntent.TransportCraft,
            missionKind = StationPreset.MissionTransportCore, phase = GroundOrderPhase.Built, autoFuel = false
        };
        var product = new GroundCraftProductRecord
        {
            craftId = 2, reservedBy = AerospaceGroundService.ProductHolder(order), state = GroundCraftProductState.Parked
        };
        var d = FirstFlightPreset.BuildShuttle();
        Assert.True(StationCarrier.CanReleaseShuttle(order, d, product));
        Assert.False(StationCarrier.CanReleaseShuttle(order, StationPreset.BuildCarrier(), product));
        order.phase = GroundOrderPhase.Countdown;
        Assert.False(StationCarrier.CanReleaseShuttle(order, d, product));
        order.phase = GroundOrderPhase.Built;
        product.reservedBy = "other";
        Assert.False(StationCarrier.CanReleaseShuttle(order, d, product));
        product.reservedBy = AerospaceGroundService.ProductHolder(order);
        product.state = GroundCraftProductState.Consumed;
        Assert.False(StationCarrier.CanReleaseShuttle(order, d, product));
    }

    [Fact]
    public void ShuttleWithCoreCanLiftButCannotReachTargetEvenWithoutAscentLosses()
    {
        var catalog = AssemblyFlightTests.ReadCatalog();
        var shuttle = catalog[FirstFlightPreset.PartShuttleVehicle];
        var core = catalog[StationPreset.CorePartDefName];
        var mass = NfFuelingCore.Estimate(shuttle.massKg, core.massKg, shuttle.tankCapacityKg,
            shuttle.exhaustVelocity * shuttle.massFlowRate, shuttle.exhaustVelocity, 8);
        Assert.Equal(117800, mass.totalMassKg);
        Assert.InRange(mass.twr, 1.27, 1.28);
        Assert.InRange(mass.idealDeltaV, 5660, 5680);
        double floor = StationCarrier.MinimumDeltaV(2e14, 5010000, 5500000, 466.5);
        Assert.InRange(floor, 6100, 6150);
        Assert.False(StationCarrier.HasBudget(mass, floor));
        Assert.False(StationCarrier.HasBudget(mass, double.NaN));
        Assert.True(StationCarrier.MinimumDeltaV(2e14, 5010000, 5600000, 466.5) > floor);
    }

    [Fact]
    public void HeavyShuttleUsesRealChemicalPartsAndCountsBothParallelEngines()
    {
        var catalog = AssemblyFlightTests.ReadCatalog();
        var design = StationPreset.BuildCarrier();
        ShipPartDef? Lookup(string name) => catalog.GetValueOrDefault(name);
        Assert.Null(FlightDesignCheck.Issue(design, false, Lookup, requirePayloadBay: false));
        Assert.True(design.IsValid(out var reason, Lookup), reason);
        Assert.Empty(RocketDesignRules.EnginePlacementError(design));
        Assert.Empty(RocketDesignRules.StageContiguityError(design));
        Assert.False(FirstFlightPreset.MatchesShuttle(design));
        Assert.True(StationPreset.MatchesCarrier(design));
        Assert.Single(FirstFlightPreset.BuildShuttle().parts);
        Assert.True(FuelingBridge.TryGetDesignStats(design, out double dry, out double thrust,
            out double ve, out _, Lookup));
        Assert.Equal(36800, dry);
        Assert.Equal(8790000, thrust);
        double capacity = StationCarrier.CapacityKg(design, Lookup);
        Assert.Equal(500000, capacity);
        double floor = StationCarrier.MinimumDeltaV(2e14, 5010000, 5500000, 466.5);
        var full = NfFuelingCore.Estimate(dry, 12000, capacity, thrust, ve, 8);
        Assert.True(StationCarrier.HasBudget(full, floor));
        Assert.InRange(full.idealDeltaV, 7800, 7950);
        Assert.False(StationCarrier.HasBudget(NfFuelingCore.Estimate(dry, 12000, 100000, thrust, ve, 8), floor));
        var loaded = NfFuelingCore.Estimate(dry, 12000 + 20000, capacity, thrust, ve, 8);
        Assert.True(loaded.idealDeltaV < full.idealDeltaV);
        Assert.Equal(capacity, loaded.fuelMassKg);
    }

    [Fact]
    public void AutomaticSeparationRequiresTheSameConfirmedLiveTransportAndOnlyRunsOnce()
    {
        var order = new GroundOrderRecord { orderId = 3, launchId = 5, intent = GroundOrderIntent.TransportCraft };
        var flight = new LaunchRecord { launchId = 5, orderId = 3, missionKind = StationPreset.MissionTransportCore };
        Assert.False(FlightObserver.ShouldAutoSeparate(order, flight, true));
        order.autoDeploy = true;
        Assert.False(FlightObserver.ShouldAutoSeparate(order, flight, true));
        flight.orbitConfirmed = true;
        Assert.False(FlightObserver.ShouldAutoSeparate(order, flight, false));
        Assert.True(FlightObserver.ShouldAutoSeparate(order, flight, true));
        flight.autoSeparationAttempted = true;
        Assert.False(FlightObserver.ShouldAutoSeparate(order, flight, true));
        flight.autoSeparationAttempted = false;
        order.launchId++;
        Assert.False(FlightObserver.ShouldAutoSeparate(order, flight, true));
        order.launchId--;
        flight.coreSeparated = true;
        Assert.False(FlightObserver.ShouldAutoSeparate(order, flight, true));
        flight.coreSeparated = false;
        order.autoDeploy = false;
        Assert.False(FlightObserver.ShouldAutoSeparate(order, flight, true));
    }
}
