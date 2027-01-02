using System;
using System.Linq;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using Verse;

namespace NFexp.Ground;

public static class FlightDesignCheck
{
    // 界面和下单共用一份只读检查。工位蓝图、材料、布局仍由 PFL 复核。
    public static string? Issue(RocketDesignSpec? design, bool simple, Func<string,ShipPartDef?>? lookup = null, bool requirePayloadBay = true)
    {
        if (design?.parts is not { Count: > 0 }) return "PartMissing";
        if (simple && !FirstFlightPreset.MatchesSoundingDesign(design)) return "SoundingOnly";
        if (!simple && FirstFlightPreset.MatchesSoundingDesign(design)) return "WrongPad";
        lookup ??= name => DefDatabase<ShipPartDef>.GetNamedSilentFail(name);
        bool bay = false, tank = false, engine = false, control = false;
        foreach (var entry in design.parts)
        {
            if (entry == null || string.IsNullOrEmpty(entry.defName) || lookup(entry.defName) is not { } part)
                return "PartMissing";
            if (entry.category != part.category) return "PartChanged";
            control |= PartCatalogTraits.ProvidesControlCore(part);
            bay |= part.category == "payload-bay" || part.presets?.Any(p=>p?.typeId=="PayloadBayComponentData") == true;
            if (PartCatalogTraits.ProvidesTank(part))
            {
                float capacity = FuelingBridge.ChemicalTankCapacityKgOf(part);
                if (!float.IsFinite(capacity) || capacity <= 0) return "ChemicalOnly";
                tank = true;
            }
            if (part.category == "thruster")
            {
                if (part.propellantDefName != FuelingBridge.ChemicalPropellant) return "ChemicalOnly";
                engine |= part.exhaustVelocity > 0 && part.massFlowRate > 0;
            }
        }
        if (!control) return "NeedCore";
        if (requirePayloadBay && !bay && !FirstFlightPreset.MatchesShuttle(design)) return "NeedBay";
        if (!tank) return "NoTanks";
        if (!engine) return "NeedEngine";
        return null;
    }
}
