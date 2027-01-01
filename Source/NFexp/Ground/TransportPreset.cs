using System;
using System.Collections.Generic;
using System.Globalization;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using Verse;

namespace NFexp.Ground
{
    /// <summary>
    /// T4 运输船预设汇总（只读）：席位、货舱 kg、干重/满罐总质量、化学推力、实际能力与不足原因。
    /// 供装配中心运输模式/任务准备展示；数据来自真实 ShipPartDef 与当前设计。
    /// </summary>
    public sealed class TransportPresetSummary
    {
        public string designId = "";
        public string designName = "";
        public float crewSeats;
        public float cargoCapacityKg;
        public float dryMassKg;
        public float fuelCapacityKg;
        public float wetMassKg;
        public float thrustNewtons;
        public CraftCapabilities capabilities;
        /// <summary>FlightDesignCheck 的不足原因键（如 PartMissing/NeedCore/NoTanks/ChemicalOnly）；空 = 合法。</summary>
        public string issue = "";
        public bool ok => string.IsNullOrEmpty(issue);
    }

    /// <summary>
    /// T4 四套可编辑运输船预设：小型载人、客货混合、无人货运、返回货运。
    /// · 预设只是起始设计；玩家可在三维编辑器中改造，能力/席位/货舱按实际部件重算。
    /// · 科学任务预设（FlightPresetCatalog.Entries）不包含这些构型；运输预设走独立 TransportEntries。
    /// · 纯数据 + 只读汇总；Def 存在性/材料报价/质量/化学推进/控制核心由 PFL 目录与 FlightDesignCheck 校验。
    /// </summary>
    public static class TransportPreset
    {
        public const string SmallCrewedDesignId = "DMSNF_Transport_SmallCrewed";
        public const string SmallCrewedDesignName = "小型载人运输船";
        public const string MixedCargoDesignId = "DMSNF_Transport_MixedCargo";
        public const string MixedCargoDesignName = "客货混合运输船";
        public const string UncrewedCargoDesignId = "DMSNF_Transport_UncrewedCargo";
        public const string UncrewedCargoDesignName = "无人货运船";
        public const string ReturnCargoDesignId = "DMSNF_Transport_ReturnCargo";
        public const string ReturnCargoDesignName = "返回货运船";

        public const string PartServiceModule = "DMSNF_TransportServiceModule";
        public const string PartCrewCabin = "DMSNF_TransportCrewCabin";
        public const string PartCargoBay = "DMSNF_TransportCargoBay";
        public const string PartReturnModule = "DMSNF_TransportReturnModule";
        /// <summary>通用对接口部件：沿用既有 DMSNF_DockingModule（与 FlightPreset.HasDock 同口径）。</summary>
        public const string PartDockingModule = FirstFlightPreset.PartDockingModule;

        public const string LabelKeySection = "NFexp_UI_Transport_Section";
        public const string LabelKeySmallCrewed = "NFexp_UI_Transport_SmallCrewed";
        public const string LabelKeyMixedCargo = "NFexp_UI_Transport_MixedCargo";
        public const string LabelKeyUncrewedCargo = "NFexp_UI_Transport_UncrewedCargo";
        public const string LabelKeyReturnCargo = "NFexp_UI_Transport_ReturnCargo";

        public static readonly string[] DesignIds =
        {
            SmallCrewedDesignId, MixedCargoDesignId, UncrewedCargoDesignId, ReturnCargoDesignId
        };

        /// <summary>小型载人：2 席、可控化学推进、通信、通用口、返场设备；无货舱。一名乘员进站后船可留站待命。</summary>
        public static RocketDesignSpec BuildSmallCrewed() => Build(
            (PartCrewCabin, "cabin"),
            (PartDockingModule, "misc"),
            (PartReturnModule, "hull"),
            (PartServiceModule, "thruster")); // 引擎必须在级末（喷口朝下）

        /// <summary>客货混合：2 席与 30000 kg 货舱共存；同一航次可送人、钢材与食品。</summary>
        public static RocketDesignSpec BuildMixedCargo() => Build(
            (PartCrewCabin, "cabin"),
            (PartCargoBay, "cargo"),
            (PartDockingModule, "misc"),
            (PartReturnModule, "hull"),
            (PartServiceModule, "thruster"));

        /// <summary>无人货运：零乘员席、30000 kg 货舱、无人控制核心；可独立运建材，不能装人。</summary>
        public static RocketDesignSpec BuildUncrewedCargo() => Build(
            (PartCargoBay, "cargo"),
            (PartDockingModule, "misc"),
            (PartServiceModule, "thruster"));

        /// <summary>返回货运：零乘员席、30000 kg 货舱与返场设备；可从站上接货带回（返场在 T9 验收）。</summary>
        public static RocketDesignSpec BuildReturnCargo() => Build(
            (PartCargoBay, "cargo"),
            (PartDockingModule, "misc"),
            (PartReturnModule, "hull"),
            (PartServiceModule, "thruster"));

        public static bool MatchesSmallCrewed(RocketDesignSpec? design) => MatchesLayout(design, BuildSmallCrewed());
        public static bool MatchesMixedCargo(RocketDesignSpec? design) => MatchesLayout(design, BuildMixedCargo());
        public static bool MatchesUncrewedCargo(RocketDesignSpec? design) => MatchesLayout(design, BuildUncrewedCargo());
        public static bool MatchesReturnCargo(RocketDesignSpec? design) => MatchesLayout(design, BuildReturnCargo());

        /// <summary>按设计 ID 构建设计；未知 ID 显式抛异常（不返回空设计/默认预设）。</summary>
        public static RocketDesignSpec Build(string designId) => designId switch
        {
            SmallCrewedDesignId => BuildSmallCrewed(),
            MixedCargoDesignId => BuildMixedCargo(),
            UncrewedCargoDesignId => BuildUncrewedCargo(),
            ReturnCargoDesignId => BuildReturnCargo(),
            _ => throw new ArgumentException($"未知运输船预设：{designId}", nameof(designId))
        };

        public static bool Matches(string designId, RocketDesignSpec? design) => designId switch
        {
            SmallCrewedDesignId => MatchesSmallCrewed(design),
            MixedCargoDesignId => MatchesMixedCargo(design),
            UncrewedCargoDesignId => MatchesUncrewedCargo(design),
            ReturnCargoDesignId => MatchesReturnCargo(design),
            _ => throw new ArgumentException($"未知运输船预设：{designId}", nameof(designId))
        };

        public static bool MatchesAny(RocketDesignSpec? design)
            => MatchesSmallCrewed(design) || MatchesMixedCargo(design) || MatchesUncrewedCargo(design) || MatchesReturnCargo(design);

        /// <summary>按构型反查预设 ID；不匹配任何运输预设返回 null（不改名依赖）。</summary>
        public static string? FindId(RocketDesignSpec? design)
            => MatchesSmallCrewed(design) ? SmallCrewedDesignId
             : MatchesMixedCargo(design) ? MixedCargoDesignId
             : MatchesUncrewedCargo(design) ? UncrewedCargoDesignId
             : MatchesReturnCargo(design) ? ReturnCargoDesignId
             : null;

        public static string DesignNameOf(string designId) => designId switch
        {
            SmallCrewedDesignId => SmallCrewedDesignName,
            MixedCargoDesignId => MixedCargoDesignName,
            UncrewedCargoDesignId => UncrewedCargoDesignName,
            ReturnCargoDesignId => ReturnCargoDesignName,
            _ => throw new ArgumentException($"未知运输船预设：{designId}", nameof(designId))
        };

        public static string LabelKeyOf(string designId) => designId switch
        {
            SmallCrewedDesignId => LabelKeySmallCrewed,
            MixedCargoDesignId => LabelKeyMixedCargo,
            UncrewedCargoDesignId => LabelKeyUncrewedCargo,
            ReturnCargoDesignId => LabelKeyReturnCargo,
            _ => throw new ArgumentException($"未知运输船预设：{designId}", nameof(designId))
        };

        /// <summary>按构型比较（忽略运行时 fuelAmount 与设计名；与 FirstFlightPreset.MatchesLayout 同口径）。</summary>
        public static bool MatchesLayout(RocketDesignSpec? design, RocketDesignSpec preset)
        {
            if (design?.parts == null || design.payloads == null || design.keepStageIds == null ||
                design.recoverableStageIds == null || design.parallelIgnitionStageIds == null || design.dockingPorts == null)
                return false;
            if (design.parts.Count != preset.parts.Count || design.payloads.Count > 0 ||
                design.frameSize != preset.frameSize || design.CabinType != preset.CabinType ||
                design.keepStageIds.Count != 0 || design.recoverableStageIds.Count != 0 ||
                design.parallelIgnitionStageIds.Count != 0 || design.dockingPorts.Count != 0) return false;
            for (int i = 0; i < preset.parts.Count; ++i)
            {
                var a = design.parts[i];
                var b = preset.parts[i];
                if (a == null || a.defName != b.defName || a.category != b.category || a.parallelCount != b.parallelCount || a.quantity != b.quantity ||
                    a.stageId != b.stageId || a.parentIndex != b.parentIndex || a.useExplicitPose || a.useShapeOverride ||
                    a.blockId != b.blockId || !Equals(a.installPosition, b.installPosition)) return false;
            }
            return true;
        }

        /// <summary>目录件货舱容量（kg）：只读 ShipPartDef.presets 中 CargoComponentData 的 capacityKg（非法/≤0 不计）。</summary>
        public static float CargoCapacityKgOf(ShipPartDef? def)
        {
            if (def?.presets == null) return 0f;
            double sum = 0.0;
            for (int i = 0; i < def.presets.Count; i++)
            {
                PartComponentPreset? preset = def.presets[i];
                if (preset == null || preset.typeId != "CargoComponentData" || preset.parameters == null) continue;
                for (int p = 0; p < preset.parameters.Count; p++)
                {
                    PartComponentPresetParam? param = preset.parameters[p];
                    if (param == null || param.key != "capacityKg") continue;
                    if (float.TryParse(param.value, NumberStyles.Float, CultureInfo.InvariantCulture, out float cap) && float.IsFinite(cap) && cap > 0f) sum += cap;
                    break;
                }
            }
            return sum > 0.0 && sum <= float.MaxValue ? (float)sum : 0f;
        }

        /// <summary>目录件在运行时会授予的能力（与 CraftCapabilityService 对已装件同口径：标签 + 席位→Crew + 推进类别→Mobility）。</summary>
        public static CraftCapabilities CapabilitiesOfDefinition(ShipPartDef? def)
        {
            if (def == null) return CraftCapabilities.None;
            CraftCapabilities caps = CraftCapabilityRules.ParseTags(def.capabilityTags, null);
            if (def.crewCapacity > 0f) caps |= CraftCapabilities.Crew;
            if (string.Equals(def.category, "thruster", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(def.category, "rcs", StringComparison.OrdinalIgnoreCase))
                caps |= CraftCapabilities.Mobility;
            return caps;
        }

        /// <summary>汇总当前设计的席位/货舱 kg/干重/满罐总质量/化学推力/能力/不足原因（只读；不缓存）。</summary>
        public static TransportPresetSummary Summarize(RocketDesignSpec? design, Func<string, ShipPartDef?>? lookup = null)
        {
            lookup ??= name => string.IsNullOrEmpty(name) ? null : DefDatabase<ShipPartDef>.GetNamedSilentFail(name);
            string? id = FindId(design);
            var summary = new TransportPresetSummary
            {
                designId = id ?? "",
                designName = id != null ? DesignNameOf(id) : "",
                issue = FlightDesignCheck.Issue(design, false, lookup, requirePayloadBay: false) ?? ""
            };
            if (design?.parts == null) return summary;
            double dry = 0, fuel = 0, thrust = 0, crew = 0, cargo = 0;
            CraftCapabilities caps = CraftCapabilities.None;
            foreach (DesignPartSpec? entry in design.parts)
            {
                if (entry == null || string.IsNullOrEmpty(entry.defName)) continue;
                ShipPartDef? def = lookup(entry.defName);
                if (def == null) continue;
                int count = Math.Max(1, RocketDesignRules.PartCountOf(entry));
                dry += (double)Math.Max(0f, def.massKg) * count;
                fuel += (double)FuelingBridge.ChemicalTankCapacityKgOf(def) * count;
                if (def.category == "thruster" && def.propellantDefName == FuelingBridge.ChemicalPropellant && def.exhaustVelocity > 0f && def.massFlowRate > 0f)
                    thrust += (double)def.exhaustVelocity * def.massFlowRate * count;
                if (def.crewCapacity > 0f) crew += (double)def.crewCapacity * count;
                cargo += (double)CargoCapacityKgOf(def) * count;
                caps |= CapabilitiesOfDefinition(def);
            }
            summary.crewSeats = (float)crew;
            summary.cargoCapacityKg = (float)cargo;
            summary.dryMassKg = (float)dry;
            summary.fuelCapacityKg = (float)fuel;
            summary.wetMassKg = (float)(dry + fuel);
            summary.thrustNewtons = (float)thrust;
            summary.capabilities = caps;
            return summary;
        }

        public static TransportPresetSummary Summarize(string designId, Func<string, ShipPartDef?>? lookup = null)
            => Summarize(Build(designId), lookup);

        private static RocketDesignSpec Build(params (string defName, string category)[] parts)
        {
            var spec = new RocketDesignSpec
            {
                rocketDefName = FirstFlightPreset.FinishedRocketDef,
                CabinType = RocketCabinType.None,
                frameSize = 3,
                mapWidth = 50,
                mapHeight = 50,
                fuelAmount = 0f,
                parts = new List<DesignPartSpec>(),
                payloads = new List<RocketPayloadSpec>(),
                keepStageIds = new List<int>(),
                recoverableStageIds = new List<int>(),
                parallelIgnitionStageIds = new List<int>(),
                dockingPorts = new List<string>()
            };
            foreach ((string defName, string category) in parts) spec.parts.Add(Part(defName, category));
            return spec;
        }

        private static DesignPartSpec Part(string defName, string category) => new()
        {
            defName = defName,
            category = category,
            quantity = 1,
            parallelCount = 1,
            installPosition = "",
            stageId = 0,
            blockId = 0,
            useExplicitPose = false,
            parentIndex = -1
        };
    }
}
