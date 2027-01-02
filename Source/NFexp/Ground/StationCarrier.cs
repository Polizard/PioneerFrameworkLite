using System;
using System.Globalization;
using NFexp.UI;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using Verse;

namespace NFexp.Ground;

/// <summary>成品运送的入轨预算。设计阶段取满罐上限，发射时复核实际装量。只使用母箭推进剂。</summary>
public static class StationCarrier
{
    // 与 LaunchService.LaunchFromGround 的出生高度一致。
    public const double LaunchAltitudeMeters = 10000;

    // 用出发点瞬时顺行加速至目标圆轨的比能量估算乐观下限。尚未计入爬升、转向和气动损失。
    public static double MinimumDeltaV(double mu, double startRadius, double targetRadius, double initialSpeed)
    {
        if (!(mu > 0 && startRadius > 0 && targetRadius > 0 && initialSpeed >= 0)) return double.NaN;
        return Math.Max(0, Math.Sqrt(mu * (2 / startRadius - 1 / targetRadius)) - initialSpeed);
    }

    public static bool HasBudget(RocketMassEstimate mass, double minimum)
        => double.IsFinite(minimum) && double.IsFinite(mass.idealDeltaV) && mass.idealDeltaV >= minimum;

    public static double CapacityKg(RocketDesignSpec design, Func<string, ShipPartDef?> lookup)
    {
        double capacity = 0;
        foreach (var entry in design.parts)
            if (entry != null && lookup(entry.defName) is { } def)
                capacity += (double)FuelingBridge.ChemicalTankCapacityKgOf(def) * RocketDesignRules.PartCountOf(entry);
        return capacity;
    }

    public static double SiteMinimum(Map map, int bodyId, double g, double radius, double altitude)
    {
        var start = GetSurfaceState.GroundStateAtLaunch(map, LaunchAltitudeMeters, bodyId);
        double surface = radius - altitude;
        return MinimumDeltaV(g * surface * surface, start.pos.magnitude, radius, start.vel.magnitude);
    }

    public static string Shortfall(double available, double minimum, bool canRefuel)
        => FlightDesk.F(canRefuel ? "CarrierFuelShort" : "CarrierTooLight",
            available.ToString("0", CultureInfo.CurrentCulture), minimum.ToString("0", CultureInfo.CurrentCulture));

    // 旧档可能已造好无法运送核心舱的单件试验箭。只撤销本单的成品预留，保留原箭、实物与罐账。
    public static bool CanReleaseShuttle(GroundOrderRecord order, RocketDesignSpec? design, GroundCraftProductRecord? product)
        => order.intent == GroundOrderIntent.TransportCraft && order.missionKind == StationPreset.MissionTransportCore
            && order.phase == GroundOrderPhase.Built && order.launchId < 0 && order.craftId >= 0
            && product is { state: GroundCraftProductState.Parked } && product.craftId == order.payloadCraftId
            && product.reservedBy == AerospaceGroundService.ProductHolder(order) && FirstFlightPreset.MatchesShuttle(design);

    public static bool TryReleaseShuttle(CompLaunchPad pad, GroundOrderRecord order, out string reason)
    {
        reason = FlightDesk.T("Changed");
        if (pad.CurrentOrder != order || !pad.HasRocket || CraftMountService.Instance is not { } mounts
            || mounts.FindActiveForHost(order.craftId) != null || mounts.FindActiveForChild(order.payloadCraftId) != null
            || GroundCraftProductService.Instance is not { } products
            || !CanReleaseShuttle(order, pad.Assembler?.Design, products.FindByCraftId(order.payloadCraftId))) return false;
        if (!products.Release(order.payloadCraftId, AerospaceGroundService.ProductHolder(order), out reason)) return false;
        order.intent = GroundOrderIntent.Launch;
        order.payloadCraftId = -1;
        order.autoDeploy = false;
        order.missionKind = FirstFlightPreset.MissionShuttle;
        order.designId = FirstFlightPreset.ShuttleDesignId;
        order.designName = FlightDesk.T("Shuttle");
        order.lastReason = reason = FlightDesk.T("CoreReleased");
        return true;
    }

    public static bool CheckDesign(Map map, RocketDesignSpec carrier, CraftRecord core, out string reason)
    {
        if (!FuelingBridge.TryGetDesignStats(carrier, out double dry, out double thrust, out double ve, out reason)
            || !FuelingBridge.TryGetSurfaceGravity(map, out int bodyId, out double g, out double radius, out double altitude, out reason))
            return false;
        if (core.assemblyDesign == null || CraftFuelingService.Instance is not { } fuel)
        {
            reason = FlightDesk.T("NeedCraft");
            return false;
        }
        double coreMass = RocketSchematicBuilder.Build(core.assemblyDesign).dryMassKg + fuel.GetActualFuel(core.craftId).totalActualKg;
        double capacity = CapacityKg(carrier, name => DefDatabase<ShipPartDef>.GetNamedSilentFail(name));
        var full = NfFuelingCore.Estimate(dry, coreMass, capacity, thrust, ve, g);
        double minimum = SiteMinimum(map, bodyId, g, radius, altitude);
        if (!double.IsFinite(minimum)) { reason = FlightDesk.T("SiteBlocked"); return false; }
        if (HasBudget(full, minimum)) return true;
        reason = Shortfall(full.idealDeltaV, minimum, false);
        return false;
    }
}
