using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 性能计划键约定（交接稿 §3.3 / T08）。蓝图、施工框架、已建成建筑必须落在同一个键上，
    /// 这样切换施工阶段时由 PerformanceForecastBuilder 按“最确定项”替换，而不是叠加成两份。
    /// 外部 Part 用设计/已安装记录里的 instanceId，与地图建筑键天然不冲突。
    /// </summary>
    public static class CraftPerformancePlanKeys
    {
        /// <summary>建筑类计划项：defName@posX,posZ（蓝图 Position / 框架 Position / 建筑 Position 一致）。</summary>
        public static string ForBuilding(string defName, int posX, int posZ)
            => (defName ?? "") + "@" + posX.ToString(CultureInfo.InvariantCulture) + "," + posZ.ToString(CultureInfo.InvariantCulture);

        /// <summary>外部 Part 计划项：part:&lt;instanceId&gt;（已安装 Part 与未安装设计项共用）。</summary>
        public static string ForExternalPart(string instanceId) => "part:" + (instanceId ?? "");
    }

    /// <summary>
    /// 一个候选性能来源的“事实描述”（不含已解读的原版数值）。
    /// 地图扫描器、设计适配与测试都产出这一形态，再由 CraftPerformanceSourceBuilder 统一配键/合并，
    /// 因此“同一 planKey 只计一次”的规则不需要各消费者各写一遍。
    /// </summary>
    public sealed class CraftPerformanceCandidate
    {
        public PerformanceSourceKind kind = PerformanceSourceKind.Blueprint;
        public string planKey = "";
        public string defName = "";
        public string stuffDefName = "";
        public string label = "";
        public string instanceId = "";
        public int posX;
        public int posZ;
        /// <summary>地图实物的 thingIDNumber（调试/来源追踪用）；-1 = 非地图物件。</summary>
        public int thingId = -1;
        /// <summary>已建成储罐的实际存量（kg）；&lt;0 = 不适用（蓝图/框架/外部 Part 或未读到）。</summary>
        public float actualPropellantKg = -1f;

        public CraftPerformanceCandidate Clone() => (CraftPerformanceCandidate)MemberwiseClone();
    }

    /// <summary>
    /// 建筑/蓝图/框架完工时对性能的贡献（原版数据的只读快照）。
    /// 运行时由 RimWorldPerformanceFactProvider 从 ThingDef + 选材 + comps 读取；测试/子模组可注入自己的实现，
    /// 但同一建筑在蓝图/框架/实物三态必须给出同一份数值，否则 stage 切换会出现假差值。
    /// </summary>
    public sealed class CraftPerformanceBuildingFacts
    {
        public string label = "";
        public float dryMassKg;
        public float propellantCapacityKg;
        public float thrustNewtons;
        public float massFlowKgPerSecond;
        public float exhaustVelocity;
        public float powerSupplyWatts;
        public float powerDrawWatts;
        public float crewCapacity;
        public bool incomplete;
        public List<string> assumptions = new();
        public List<string> blockers = new();
    }

    /// <summary>外部 Part 按当前目录/设计值的只读快照（ShipPartDef + CraftPartCatalog + 目录 presets）。</summary>
    public sealed class CraftPerformancePartFacts
    {
        public string label = "";
        public float dryMassKg;
        public float tankCapacityKg;
        public float thrustNewtons;
        public float massFlowKgPerSecond;
        public float exhaustVelocity;
        public float powerSupplyWatts;
        public float powerDrawWatts;
        public float crewCapacity;
        public bool incomplete;
        public List<string> assumptions = new();
        public List<string> blockers = new();
    }

    /// <summary>
    /// 性能数值来源的可注入口。默认实现 RimWorldPerformanceFactProvider 读原版 Def/Comps；
    /// 测试可以传入纯字典实现，子模组也可以替换以解释自己的 Def 字段（不要用反射硬读他人组件）。
    /// </summary>
    public interface ICraftPerformanceFactProvider
    {
        bool TryReadBuilding(string defName, string stuffDefName, out CraftPerformanceBuildingFacts facts);
        bool TryReadPart(string defName, out CraftPerformancePartFacts facts);
    }

    /// <summary>
    /// 原版/PFL 数据的只读解释器：
    /// · 质量 = ThingDef.GetStatValueAbstract(StatDefOf.Mass, stuff)；
    /// · 电力 = ThingDef.comps 里的 CompProperties_Power.PowerConsumption（正=耗电、负=发电；CompPowerPlant 等即负值）；
    /// · 推力 = CompProperties_Thruster.exhaustVelocity × massFlowRate（PFL 地图推进器）；
    /// · 储罐 = CompProperties_PropellantTank.capacity（实物存量由地图扫描另读 CompPropellantTank.StoredMass）；
    /// · 乘员 = 原版人形床的 BedUtility.GetSleepingSlotsCount（不把控制核心等无数据设备硬折算成人）；
    /// · 外部 Part = CraftPartCatalog + ShipPartDef 的 presets 里显式声明的 powerGenWatts/powerDrawWatts。
    /// 只读，不构造 Thing、不触发施工/放置/设备激活。
    /// </summary>
    public sealed class RimWorldPerformanceFactProvider : ICraftPerformanceFactProvider
    {
        public static readonly RimWorldPerformanceFactProvider Instance = new();

        public bool TryReadBuilding(string defName, string stuffDefName, out CraftPerformanceBuildingFacts facts)
        {
            facts = new CraftPerformanceBuildingFacts();
            if (string.IsNullOrEmpty(defName)) return false;
            ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (def == null) return false;
            facts.label = !string.IsNullOrEmpty(def.label) ? def.label : defName;

            ThingDef? stuff = null;
            if (!string.IsNullOrEmpty(stuffDefName))
            {
                stuff = DefDatabase<ThingDef>.GetNamedSilentFail(stuffDefName);
                if (stuff == null)
                    facts.assumptions.Add("选材 Def 未找到（" + stuffDefName + "），质量等按无选材口径估算。");
            }
            if (def.MadeFromStuff && stuff == null)
                facts.blockers.Add("该建筑需要选材，但未提供/找不到选材 Def；质量与选材相关数值可能不准确。");

            try
            {
                facts.dryMassKg = Math.Max(0f, def.GetStatValueAbstract(StatDefOf.Mass, stuff));
            }
            catch (Exception ex)
            {
                facts.blockers.Add("读取质量 Stat（StatDefOf.Mass）失败：" + ex.GetType().Name + ": " + ex.Message);
            }
            if (facts.dryMassKg <= 0f)
            {
                // 原版不少建筑（如太阳能板）没有声明 Mass；0 kg 会让总质量偏低，必须当作缺失输入标明，不能静默当成真实重量。
                facts.incomplete = true;
                facts.assumptions.Add("该建筑未声明 Mass（或 Mass 为 0），按 0 kg 计；实际质量可能缺失。");
            }

            float supply = 0f, draw = 0f, thrust = 0f, flow = 0f, ve = 0f;
            int thrusterCount = 0;
            if (def.comps != null)
            {
                for (int i = 0; i < def.comps.Count; i++)
                {
                    CompProperties? comp = def.comps[i];
                    if (comp == null) continue;
                    if (comp is CompProperties_Power power)
                    {
                        // 原版口径：PowerConsumption 正数 = 耗电，负数 = 发电（CompPowerPlant.DesiredPowerOutput = -PowerConsumption）。
                        // 不读取实物的 PowerOn/BrokenDown/日照：当前与预计要用同一套额定口径对照，瞬时状态不属于设计预估。
                        try
                        {
                            float consumption = power.PowerConsumption;
                            if (consumption > 0f) draw += consumption;
                            else if (consumption < 0f) supply += -consumption;
                        }
                        catch (Exception ex)
                        {
                            facts.blockers.Add("读取 CompProperties_Power 功率失败：" + ex.GetType().Name + ": " + ex.Message);
                        }
                    }
                    else if (comp is CompProperties_Thruster thruster)
                    {
                        float v = Math.Max(0f, thruster.exhaustVelocity);
                        float m = Math.Max(0f, thruster.massFlowRate);
                        thrusterCount++;
                        thrust += v * m;
                        flow += m;
                        // 多台喷速不同时不能塞单一 ve；有质量流率时由 core 用总推力/总流率折算等效喷速。
                        if (thrusterCount == 1) ve = v;
                        else if (Math.Abs(ve - v) > 1e-3f) ve = 0f;
                    }
                    else if (comp is CompProperties_PropellantTank tank)
                    {
                        facts.propellantCapacityKg += Math.Max(0f, tank.capacity);
                    }
                }
            }
            facts.thrustNewtons = thrust;
            facts.massFlowKgPerSecond = flow;
            facts.exhaustVelocity = thrusterCount == 1 ? ve : (ve > 0f ? ve : 0f);
            facts.powerSupplyWatts = supply;
            facts.powerDrawWatts = draw;

            // 乘员容量：只认人形床（Building_Bed，且非婴儿床）。原版控制核心/控制台没有乘员容量字段，不硬算。
            if (typeof(Building_Bed).IsAssignableFrom(def.thingClass) && def.building != null &&
                def.building.bed_humanlike && !def.building.bed_crib)
            {
                facts.crewCapacity = Math.Max(0, BedUtility.GetSleepingSlotsCount(def.size));
            }
            return true;
        }

        public bool TryReadPart(string defName, out CraftPerformancePartFacts facts)
        {
            facts = new CraftPerformancePartFacts();
            if (string.IsNullOrEmpty(defName)) return false;
            if (!CraftPartCatalog.TryLookup(defName, out CraftPartShape shape)) return false;
            ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(defName);
            facts.label = def != null && !string.IsNullOrEmpty(def.label) ? def.label : defName;
            facts.dryMassKg = Math.Max(0f, shape.massKg);
            if (facts.dryMassKg <= 0f)
            {
                facts.incomplete = true;
                facts.assumptions.Add("零件目录未声明 massKg（或为 0），按 0 kg 计；实际质量可能缺失。");
            }
            facts.tankCapacityKg = Math.Max(0f, shape.tankCapacityKg);
            facts.massFlowKgPerSecond = Math.Max(0f, shape.massFlowRate);
            facts.exhaustVelocity = Math.Max(0f, shape.exhaustVelocity);
            facts.thrustNewtons = Math.Max(0f, shape.thrustNewtons);
            if (facts.thrustNewtons <= 0f && facts.exhaustVelocity > 0f && facts.massFlowKgPerSecond > 0f)
                facts.thrustNewtons = facts.exhaustVelocity * facts.massFlowKgPerSecond;
            facts.powerSupplyWatts = Math.Max(0f, shape.powerSupplyWatts);
            facts.powerDrawWatts = Math.Max(0f, shape.powerDrawWatts);
            facts.crewCapacity = Math.Max(0f, shape.crewCapacity);
            if (def != null)
            {
                ReadPresetPower(def, out float presetSupply, out float presetDraw);
                facts.powerSupplyWatts += presetSupply;
                facts.powerDrawWatts += presetDraw;
            }
            return true;
        }

        /// <summary>
        /// 目录 presets 里的功率（ReactorComponentData.powerGenWatts / 引擎/武器/传感器/护盾的 powerDrawWatts）。
        /// 现有调试反应堆把发电写在 presets 而非 powerSupplyWatts 字段；不读它会把电推的供电算成 0。
        /// 只认这两个显式键，不猜其他参数；非数字/负值忽略（配置错误由目录本身报红）。
        /// </summary>
        public static void ReadPresetPower(ShipPartDef? def, out float supplyWatts, out float drawWatts)
        {
            supplyWatts = 0f;
            drawWatts = 0f;
            if (def?.presets == null) return;
            for (int i = 0; i < def.presets.Count; i++)
            {
                PartComponentPreset? preset = def.presets[i];
                if (preset?.parameters == null) continue;
                for (int j = 0; j < preset.parameters.Count; j++)
                {
                    PartComponentPresetParam? param = preset.parameters[j];
                    if (param == null || string.IsNullOrEmpty(param.key)) continue;
                    if (param.key != "powerGenWatts" && param.key != "powerDrawWatts") continue;
                    if (!float.TryParse(param.value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)) continue;
                    if (value <= 0f) continue;
                    if (param.key == "powerGenWatts") supplyWatts += value;
                    else drawWatts += value;
                }
            }
        }
    }

    /// <summary>
    /// 性能汇总的运行时适配层：把“地图物件候选 / 已安装 Part / 设计 Part”统一成 PerformanceContribution。
    /// 这里的计划组装（BuildCandidates）与数值解释（BuildContributions）不读写地图、不消费材料、不生成物品、
    /// 不调用原版放置规则；数值来源通过 ICraftPerformanceFactProvider 注入，便于测试与子模组替换。
    /// </summary>
    public static class CraftPerformanceSourceBuilder
    {
        public static bool IsMapObjectKind(PerformanceSourceKind kind)
            => kind == PerformanceSourceKind.Blueprint || kind == PerformanceSourceKind.Frame || kind == PerformanceSourceKind.InstalledBuilding;

        /// <summary>
        /// 组装 §3.3 的四类输入：地图候选（扫描器已经按归属过滤）+ 已安装 Part（CraftRecord.installedParts）
        /// + 设计里尚未安装的外部 Part（CraftDesignStore 当前设计，过滤 cancelled 与已安装同 instanceId）。
        /// 同一 planKey 的候选会全部保留，由 PerformanceForecastBuilder 按确定性替换（实体 &gt; 框架 &gt; 蓝图 &gt; 设计）。
        /// </summary>
        public static List<CraftPerformanceCandidate> BuildCandidates(
            IReadOnlyList<CraftPerformanceCandidate>? mapCandidates,
            IReadOnlyList<PartPlacement>? installedParts,
            CraftDesign? design,
            List<string>? notes = null)
        {
            var result = new List<CraftPerformanceCandidate>();
            if (mapCandidates != null)
            {
                for (int i = 0; i < mapCandidates.Count; i++)
                {
                    CraftPerformanceCandidate? candidate = mapCandidates[i];
                    if (candidate == null) continue;
                    if (!IsMapObjectKind(candidate.kind))
                    {
                        notes?.Add("忽略非地图物件来源：" + candidate.kind + "（地图扫描只产出蓝图/框架/已建成建筑）。");
                        continue;
                    }
                    if (string.IsNullOrEmpty(candidate.defName))
                    {
                        notes?.Add("地图物件缺少目标 DefName，已跳过（" + candidate.kind + " @" + candidate.posX + "," + candidate.posZ + "）。");
                        continue;
                    }
                    CraftPerformanceCandidate copy = candidate.Clone();
                    copy.planKey = CraftPerformancePlanKeys.ForBuilding(copy.defName, copy.posX, copy.posZ);
                    result.Add(copy);
                }
            }

            var installedIds = new HashSet<string>(StringComparer.Ordinal);
            if (installedParts != null)
            {
                for (int i = 0; i < installedParts.Count; i++)
                {
                    PartPlacement? part = installedParts[i];
                    if (part == null) continue;
                    if (string.IsNullOrEmpty(part.instanceId))
                    {
                        notes?.Add("已安装 Part 缺少 instanceId（defName=" + part.defName + "），无法与设计计划项对应，已跳过。");
                        continue;
                    }
                    if (!installedIds.Add(part.instanceId))
                    {
                        notes?.Add("已安装 Part 的 instanceId 重复：" + part.instanceId + "；仅计入第一条。");
                        continue;
                    }
                    if (string.IsNullOrEmpty(part.defName))
                    {
                        notes?.Add("已安装 Part " + part.instanceId + " 缺少 defName，已跳过。");
                        continue;
                    }
                    result.Add(new CraftPerformanceCandidate
                    {
                        kind = PerformanceSourceKind.InstalledPart,
                        planKey = CraftPerformancePlanKeys.ForExternalPart(part.instanceId),
                        defName = part.defName,
                        instanceId = part.instanceId
                    });
                }
            }

            if (design?.parts != null)
            {
                var designIds = new HashSet<string>(StringComparer.Ordinal);
                int cancelledCount = 0;
                int installedSkipCount = 0;
                for (int i = 0; i < design.parts.Count; i++)
                {
                    PartPlacement? part = design.parts[i];
                    if (part == null) continue;
                    if (part.cancelled) { cancelledCount++; continue; }
                    if (string.IsNullOrEmpty(part.instanceId))
                    {
                        notes?.Add("设计 Part 缺少 instanceId（defName=" + part.defName + "），预计值无法稳定对应，已跳过。");
                        continue;
                    }
                    if (installedIds.Contains(part.instanceId)) { installedSkipCount++; continue; }
                    if (!designIds.Add(part.instanceId))
                    {
                        notes?.Add("设计 Part 的 instanceId 重复：" + part.instanceId + "；仅计入第一条。");
                        continue;
                    }
                    if (string.IsNullOrEmpty(part.defName))
                    {
                        notes?.Add("设计 Part " + part.instanceId + " 缺少 defName，已跳过。");
                        continue;
                    }
                    result.Add(new CraftPerformanceCandidate
                    {
                        kind = PerformanceSourceKind.PlannedExternalPart,
                        planKey = CraftPerformancePlanKeys.ForExternalPart(part.instanceId),
                        defName = part.defName,
                        instanceId = part.instanceId
                    });
                }
                if (cancelledCount > 0) notes?.Add("已按设计排除 " + cancelledCount + " 个已取消（cancelled）的计划 Part。");
                if (installedSkipCount > 0) notes?.Add("设计中有 " + installedSkipCount + " 个 Part 已安装（同 instanceId），预计值改用 CraftRecord.installedParts 的实物记录。");
            }
            return result;
        }

        public static List<PerformanceContribution> BuildContributions(
            IReadOnlyList<CraftPerformanceCandidate>? candidates,
            ICraftPerformanceFactProvider? factProvider = null,
            List<string>? notes = null)
        {
            var result = new List<PerformanceContribution>();
            if (candidates == null) return result;
            ICraftPerformanceFactProvider provider = factProvider ?? RimWorldPerformanceFactProvider.Instance;
            for (int i = 0; i < candidates.Count; i++)
            {
                CraftPerformanceCandidate? candidate = candidates[i];
                if (candidate == null) continue;
                if (candidate.kind == PerformanceSourceKind.InstalledPart || candidate.kind == PerformanceSourceKind.PlannedExternalPart)
                    result.Add(BuildPartContribution(candidate, provider, notes));
                else
                    result.Add(BuildBuildingContribution(candidate, provider, notes));
            }
            return result;
        }

        public static PerformanceContribution BuildBuildingContribution(
            CraftPerformanceCandidate candidate,
            ICraftPerformanceFactProvider? factProvider = null,
            List<string>? notes = null)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            ICraftPerformanceFactProvider provider = factProvider ?? RimWorldPerformanceFactProvider.Instance;
            string planKey = !string.IsNullOrEmpty(candidate.planKey)
                ? candidate.planKey
                : CraftPerformancePlanKeys.ForBuilding(candidate.defName, candidate.posX, candidate.posZ);
            var contribution = new PerformanceContribution
            {
                planKey = planKey,
                sourceId = planKey + ":" + candidate.kind,
                kind = candidate.kind,
                defName = candidate.defName ?? "",
                label = candidate.label ?? ""
            };
            if (!provider.TryReadBuilding(contribution.defName, candidate.stuffDefName, out CraftPerformanceBuildingFacts? facts) || facts == null)
            {
                string msg = "找不到目标建筑 Def 或无法读取原版数值：" + (string.IsNullOrEmpty(candidate.defName) ? "(空)" : candidate.defName)
                    + (string.IsNullOrEmpty(candidate.stuffDefName) ? "" : "（选材 " + candidate.stuffDefName + "）")
                    + "；该计划项的质量/推力/电力未计入。";
                contribution.incomplete = true;
                contribution.blockers.Add(msg);
                notes?.Add(msg);
                if (string.IsNullOrEmpty(contribution.label)) contribution.label = string.IsNullOrEmpty(contribution.defName) ? "(未知建筑)" : contribution.defName;
                return contribution;
            }
            if (string.IsNullOrEmpty(contribution.label))
                contribution.label = !string.IsNullOrEmpty(facts.label) ? facts.label : (string.IsNullOrEmpty(contribution.defName) ? "(未知建筑)" : contribution.defName);
            contribution.dryMassKg = Math.Max(0f, facts.dryMassKg);
            contribution.propellantCapacityKg = Math.Max(0f, facts.propellantCapacityKg);
            contribution.massFlowKgPerSecond = Math.Max(0f, facts.massFlowKgPerSecond);
            contribution.exhaustVelocity = Math.Max(0f, facts.exhaustVelocity);
            contribution.thrustNewtons = facts.thrustNewtons > 0f
                ? facts.thrustNewtons
                : contribution.exhaustVelocity * contribution.massFlowKgPerSecond;
            contribution.powerSupplyWatts = Math.Max(0f, facts.powerSupplyWatts);
            contribution.powerDrawWatts = Math.Max(0f, facts.powerDrawWatts);
            contribution.crewCapacity = Math.Max(0f, facts.crewCapacity);
            if (facts.incomplete) contribution.incomplete = true;
            CopyNotes(facts.assumptions, facts.blockers, contribution);

            if (candidate.kind == PerformanceSourceKind.InstalledBuilding)
            {
                if (contribution.propellantCapacityKg > 0f)
                {
                    if (candidate.actualPropellantKg >= 0f)
                    {
                        // 已建成储罐：读 CompPropellantTank.StoredMass（实物），不用容量代替。
                        contribution.propellantMassKg = Math.Max(0f, candidate.actualPropellantKg);
                    }
                    else
                    {
                        contribution.incomplete = true;
                        contribution.blockers.Add(contribution.label + " 是已建成储罐，但未读到实际存量；燃料按 0 kg 计，Δv 可能偏低。");
                    }
                }
            }
            else if (contribution.propellantCapacityKg > 0f)
            {
                // 蓝图/框架尚未加注：按满罐容量估算并显式标记（交接稿：缺燃料输入要写 assumptions，incomplete=true）。
                contribution.propellantMassKg = contribution.propellantCapacityKg;
                contribution.incomplete = true;
                contribution.assumptions.Add(contribution.label + " 尚未完工/加注，燃料按满罐容量 " +
                    contribution.propellantCapacityKg.ToString("0.#", CultureInfo.InvariantCulture) + " kg 估算（实际加注量可能不同）。");
            }
            return contribution;
        }

        public static PerformanceContribution BuildPartContribution(
            CraftPerformanceCandidate candidate,
            ICraftPerformanceFactProvider? factProvider = null,
            List<string>? notes = null)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            ICraftPerformanceFactProvider provider = factProvider ?? RimWorldPerformanceFactProvider.Instance;
            string planKey = !string.IsNullOrEmpty(candidate.planKey)
                ? candidate.planKey
                : CraftPerformancePlanKeys.ForExternalPart(candidate.instanceId);
            var contribution = new PerformanceContribution
            {
                planKey = planKey,
                sourceId = planKey,
                kind = candidate.kind,
                defName = candidate.defName ?? "",
                label = candidate.label ?? ""
            };
            if (!provider.TryReadPart(contribution.defName, out CraftPerformancePartFacts? facts) || facts == null)
            {
                string msg = "找不到零件目录/ShipPartDef：" + (string.IsNullOrEmpty(candidate.defName) ? "(空)" : candidate.defName)
                    + (string.IsNullOrEmpty(candidate.instanceId) ? "" : "（instanceId=" + candidate.instanceId + "）")
                    + "；该 Part 的质量/推力/电力未计入。";
                contribution.incomplete = true;
                contribution.blockers.Add(msg);
                notes?.Add(msg);
                if (string.IsNullOrEmpty(contribution.label)) contribution.label = string.IsNullOrEmpty(contribution.defName) ? "(未知零件)" : contribution.defName;
                return contribution;
            }
            if (string.IsNullOrEmpty(contribution.label))
                contribution.label = !string.IsNullOrEmpty(facts.label) ? facts.label : (string.IsNullOrEmpty(contribution.defName) ? "(未知零件)" : contribution.defName);
            contribution.dryMassKg = Math.Max(0f, facts.dryMassKg);
            contribution.propellantCapacityKg = Math.Max(0f, facts.tankCapacityKg);
            contribution.massFlowKgPerSecond = Math.Max(0f, facts.massFlowKgPerSecond);
            contribution.exhaustVelocity = Math.Max(0f, facts.exhaustVelocity);
            contribution.thrustNewtons = facts.thrustNewtons > 0f
                ? facts.thrustNewtons
                : contribution.exhaustVelocity * contribution.massFlowKgPerSecond;
            contribution.powerSupplyWatts = Math.Max(0f, facts.powerSupplyWatts);
            contribution.powerDrawWatts = Math.Max(0f, facts.powerDrawWatts);
            contribution.crewCapacity = Math.Max(0f, facts.crewCapacity);
            if (facts.incomplete) contribution.incomplete = true;
            CopyNotes(facts.assumptions, facts.blockers, contribution);

            if (contribution.propellantCapacityKg > 0f)
            {
                // PartPlacement 不保存加注量：设计/已安装都只知道容量 ⇒ 按满罐估算并写明假设（incomplete=true）。
                contribution.propellantMassKg = contribution.propellantCapacityKg;
                contribution.incomplete = true;
                string cap = contribution.propellantCapacityKg.ToString("0.#", CultureInfo.InvariantCulture);
                contribution.assumptions.Add(candidate.kind == PerformanceSourceKind.InstalledPart
                    ? contribution.label + " 已安装，但装配记录未保存实际加注量；燃料按满罐容量 " + cap + " kg 估算（实际加注以船内储罐为准）。"
                    : contribution.label + " 尚未安装，燃料按满罐容量 " + cap + " kg 估算（实际加注以施工完成为准）。");
            }
            if (contribution.thrustNewtons > 0f && contribution.massFlowKgPerSecond <= 0f && contribution.exhaustVelocity <= 0f)
            {
                contribution.incomplete = true;
                contribution.blockers.Add(contribution.label + " 只提供推力、缺喷速/质量流率；Δv 不可算（同船若另有引擎，按总推力/总流率折算也会偏高）。");
            }
            return contribution;
        }

        /// <summary>子模组 provider 的便捷入口：过滤 null 后追加；planKey 去重仍由 PerformanceForecastBuilder 统一做。</summary>
        public static bool TryAddContribution(List<PerformanceContribution>? contributions, PerformanceContribution? contribution)
        {
            if (contributions == null || contribution == null) return false;
            contributions.Add(contribution);
            return true;
        }

        private static void CopyNotes(List<string>? assumptions, List<string>? blockers, PerformanceContribution target)
        {
            if (assumptions != null)
                for (int i = 0; i < assumptions.Count; i++)
                    if (!string.IsNullOrEmpty(assumptions[i])) target.assumptions.Add(assumptions[i]!);
            if (blockers != null)
                for (int i = 0; i < blockers.Count; i++)
                    if (!string.IsNullOrEmpty(blockers[i])) target.blockers.Add(blockers[i]!);
        }
    }

    /// <summary>性能贡献提供者拿到的只读上下文（地图/船籍/设计/已收集候选）。</summary>
    public sealed class CraftPerformanceContext
    {
        public Map? map;
        public CraftRecord? craft;
        public CraftDesign? design;
        public IReadOnlyList<CraftPerformanceCandidate> candidates = Array.Empty<CraftPerformanceCandidate>();
        public int craftId => craft?.craftId ?? -1;
        public int mapId => map?.uniqueID ?? -1;
    }

    /// <summary>
    /// 子模组追加性能贡献的入口（自定义部件/额外指标来源）。
    /// 只读约定：不得消耗材料、生成物品、激活设备、修改地图/设计/船籍；需要额外指标时写入 contribution.extra。
    /// </summary>
    public interface ICraftPerformanceContributionProvider
    {
        string Id { get; }
        void CollectContributions(CraftPerformanceContext context, List<PerformanceContribution> contributions);
    }

    /// <summary>委托形态的贡献提供者注册入口（便于子模组用 lambda 注册）。</summary>
    public delegate void CraftPerformanceContributionProvider(CraftPerformanceContext context, List<PerformanceContribution> contributions);

    /// <summary>
    /// 性能扩展注册表（public 子模组扩展点）：
    /// · RegisterExtension：在 current/projected 聚合完成后追加派生指标（core 的 PerformanceExtension）；
    /// · RegisterProvider：向某艘 craft 追加额外贡献/自定义计算（可在 contribution.extra 写扩展指标）。
    /// 注册表是全局的（子模组启动时注册即可）；按 order 再按注册顺序稳定执行，便于复现。
    /// </summary>
    public static class CraftPerformanceRegistry
    {
        private sealed class ExtensionEntry
        {
            public string id = "";
            public int order;
            public long sequence;
            public PerformanceExtension? callback;
        }

        private sealed class DelegateProvider : ICraftPerformanceContributionProvider
        {
            public string Id { get; }
            private readonly CraftPerformanceContributionProvider callback;
            public DelegateProvider(string id, CraftPerformanceContributionProvider callback) { Id = id; this.callback = callback; }
            public void CollectContributions(CraftPerformanceContext context, List<PerformanceContribution> contributions)
                => callback(context, contributions);
        }

        private static readonly List<ExtensionEntry> extensionEntries = new();
        private static readonly List<ICraftPerformanceContributionProvider> providerEntries = new();
        private static long nextSequence;

        /// <summary>已注册的扩展（按 order、注册顺序排列的安全包装；单个扩展异常不会打断整次汇总）。</summary>
        public static IReadOnlyList<PerformanceExtension> Extensions
        {
            get
            {
                if (extensionEntries.Count == 0) return Array.Empty<PerformanceExtension>();
                var list = new List<PerformanceExtension>(extensionEntries.Count);
                for (int i = 0; i < extensionEntries.Count; i++)
                    if (extensionEntries[i]?.callback != null) list.Add(extensionEntries[i]!.callback!);
                return list;
            }
        }

        /// <summary>已注册的贡献提供者（按注册顺序）。</summary>
        public static IReadOnlyList<ICraftPerformanceContributionProvider> Providers
            => providerEntries.Count == 0 ? Array.Empty<ICraftPerformanceContributionProvider>() : new List<ICraftPerformanceContributionProvider>(providerEntries);

        /// <summary>注册扩展（自动生成 id，返回该 id 便于 Unregister）。重复注册同 id = 原位替换。</summary>
        public static string RegisterExtension(PerformanceExtension extension, int order = 100)
        {
            string id = "auto-performance-extension-" + (++nextSequence).ToString(CultureInfo.InvariantCulture);
            RegisterExtension(id, extension, order);
            return id;
        }

        /// <summary>注册扩展；同 id 再次注册会替换回调与排序（便于读档/重载后刷新），返回 true = 新增，false = 替换。</summary>
        public static bool RegisterExtension(string id, PerformanceExtension extension, int order = 100)
        {
            ArgumentNullException.ThrowIfNull(extension);
            string key = string.IsNullOrEmpty(id) ? "auto-performance-extension-" + (++nextSequence).ToString(CultureInfo.InvariantCulture) : id;
            PerformanceExtension safe = (snapshot, contributions) =>
            {
                try { extension(snapshot, contributions); }
                catch (Exception ex) { Log.Error("[PFL][Performance] 扩展「" + key + "」执行失败，已忽略该扩展：\n" + ex); }
            };
            int index = extensionEntries.FindIndex(e => e.id == key);
            bool added = index < 0;
            if (added) extensionEntries.Add(new ExtensionEntry { id = key, order = order, sequence = ++nextSequence, callback = safe });
            else { extensionEntries[index].order = order; extensionEntries[index].callback = safe; }
            extensionEntries.Sort((a, b) =>
            {
                int c = a.order.CompareTo(b.order);
                return c != 0 ? c : a.sequence.CompareTo(b.sequence);
            });
            return added;
        }

        public static bool UnregisterExtension(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            int index = extensionEntries.FindIndex(e => e.id == id);
            if (index < 0) return false;
            extensionEntries.RemoveAt(index);
            return true;
        }

        /// <summary>注册贡献提供者；同 Id 替换。Id 必须非空（供 Unregister 与错误提示定位）。</summary>
        public static void RegisterProvider(ICraftPerformanceContributionProvider provider)
        {
            ArgumentNullException.ThrowIfNull(provider);
            if (string.IsNullOrEmpty(provider.Id)) throw new ArgumentException("性能贡献提供者必须提供非空 Id。", nameof(provider));
            int index = providerEntries.FindIndex(p => p != null && p.Id == provider.Id);
            if (index >= 0) providerEntries[index] = provider;
            else providerEntries.Add(provider);
        }

        /// <summary>委托形态注册（等价于 RegisterProvider(new DelegateProvider(...))）。</summary>
        public static void RegisterProvider(string id, CraftPerformanceContributionProvider provider)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("性能贡献提供者必须提供非空 Id。", nameof(id));
            ArgumentNullException.ThrowIfNull(provider);
            RegisterProvider(new DelegateProvider(id, provider));
        }

        public static bool UnregisterProvider(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            int index = providerEntries.FindIndex(p => p != null && p.Id == id);
            if (index < 0) return false;
            providerEntries.RemoveAt(index);
            return true;
        }

        /// <summary>清空全部扩展/提供者（测试隔离或整套子模组卸载时用）。</summary>
        public static void Clear()
        {
            extensionEntries.Clear();
            providerEntries.Clear();
            nextSequence = 0;
        }

        /// <summary>把注册表扩展与本次调用额外传入的扩展合并成 core 可用的列表（注册表在前、extra 在后）。</summary>
        public static IReadOnlyList<PerformanceExtension> ResolveExtensions(IReadOnlyList<PerformanceExtension>? extra = null)
        {
            int extraCount = extra?.Count ?? 0;
            if (extensionEntries.Count == 0 && extraCount == 0) return Array.Empty<PerformanceExtension>();
            var list = new List<PerformanceExtension>(extensionEntries.Count + extraCount);
            for (int i = 0; i < extensionEntries.Count; i++)
                if (extensionEntries[i]?.callback != null) list.Add(extensionEntries[i]!.callback!);
            if (extra != null)
                for (int i = 0; i < extra.Count; i++)
                    if (extra[i] != null) list.Add(extra[i]!);
            return list;
        }

        /// <summary>执行全部提供者；单个提供者异常只记录并跳过，不打断其他来源与窗口。注意：不在这里捕获 core 的扩展异常（已包装）。</summary>
        public static void CollectProviderContributions(CraftPerformanceContext? context, List<PerformanceContribution>? contributions, List<string>? notes = null)
        {
            if (context == null || contributions == null || providerEntries.Count == 0) return;
            for (int i = 0; i < providerEntries.Count; i++)
            {
                ICraftPerformanceContributionProvider provider = providerEntries[i];
                if (provider == null) continue;
                try { provider.CollectContributions(context, contributions); }
                catch (Exception ex)
                {
                    string msg = "性能扩展提供者「" + provider.Id + "」读取失败，已跳过：" + ex.GetType().Name + ": " + ex.Message;
                    notes?.Add(msg);
                    Log.Error("[PFL][Performance] " + msg + "\n" + ex);
                }
            }
        }
    }

    /// <summary>
    /// 工作项 E：预计完工性能的只读汇总入口。
    /// 输入严格按交接稿 §3.3：地图上的 Blueprint_Build / Frame / 已建成建筑（只计完全落在本 craft 归属格上的物件）、
    /// CraftRecord.installedParts、CraftDesignStore 当前设计里未安装且未取消的外部 Part；再叠加子模组 provider 与扩展。
    /// 不消耗材料、不生成蓝图/物品、不激活设备、不修改地图/设计/船籍，也不调用原版放置规则（未承重处仍由原版拒放）。
    /// 甲板/地形（非 ThingDef 蓝图）与船体本身的质量不在 §3.3 输入内：本服务不自行补规则；若需要，应由子模组 provider 或后续设计补充。
    /// </summary>
    public static class CraftPerformanceService
    {
        /// <summary>解析某船号对应的船籍与地图；失败时 reason 给出可直接展示的中文原因。只读。</summary>
        public static bool TryResolveCraft(int craftId, out CraftRecord? craft, out Map? map, out string reason)
        {
            craft = null;
            map = null;
            reason = "";
            if (craftId <= 0) { reason = "无效的船号 #" + craftId + "。"; return false; }
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) { reason = "船籍表不可用（当前没有进行中的游戏）。"; return false; }
            CraftRecord? found = registry.Get(craftId);
            if (found == null) { reason = "找不到船号 #" + craftId + "（可能已被移除或尚未创建）。"; return false; }
            if (found.mapId < 0)
            {
                reason = "舰船「" + DisplayName(found) + "」#" + craftId + " 尚未绑定地图（设计中或未入图），无法读取地图施工数据。";
                return false;
            }
            Map? foundMap = CraftRegistry.FindMap(found.mapId);
            if (foundMap == null)
            {
                reason = "舰船「" + DisplayName(found) + "」#" + craftId + " 所在地图 #" + found.mapId + " 不存在或未加载。";
                return false;
            }
            craft = found;
            map = foundMap;
            return true;
        }

        /// <summary>按船号汇总（地图自动取 CraftRecord.mapId 对应的已加载地图）。</summary>
        public static CraftPerformanceForecast Forecast(int craftId, IReadOnlyList<PerformanceExtension>? extraExtensions = null, List<string>? notes = null)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft == null) return Unavailable("找不到船号 #" + craftId + "。");
            Map? map = craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
            if (map == null)
                return Unavailable("舰船「" + DisplayName(craft) + "」#" + craftId + " 当前不在任何已加载地图上，无法汇总地图施工数据。");
            return Forecast(map, craft, extraExtensions, notes);
        }

        /// <summary>对某地图上某艘 craft 做只读汇总；map 与 craft 均需有效（UI 先用 TryResolveCraft 校验）。</summary>
        public static CraftPerformanceForecast Forecast(Map? map, int craftId, IReadOnlyList<PerformanceExtension>? extraExtensions = null, List<string>? notes = null)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft == null) return Unavailable("找不到船号 #" + craftId + "。");
            return Forecast(map, craft, extraExtensions, notes);
        }

        /// <summary>
        /// 核心只读汇总。notes（可选）会收集“哪里读不到/为何跳过”的说明，并追加到两张快照的 assumptions，
        /// 让 UI 与其他消费者无需另接诊断通道也能看到假设与不可算原因。
        /// </summary>
        public static CraftPerformanceForecast Forecast(Map? map, CraftRecord? craft, IReadOnlyList<PerformanceExtension>? extraExtensions = null, List<string>? notes = null)
        {
            if (craft == null) return Unavailable("找不到船籍记录。");
            if (map == null) return Unavailable("舰船「" + DisplayName(craft) + "」#" + craft.craftId + " 当前不在已加载的地图上，无法读取地图施工数据。");
            List<string> localNotes = notes ?? new List<string>();
            if (craft.mapId >= 0 && craft.mapId != map.uniqueID)
                localNotes.Add("传入地图 #" + map.uniqueID + " 与船籍记录 mapId #" + craft.mapId + " 不一致；本次按传入地图读取。");

            List<CraftPerformanceCandidate> mapCandidates = ScanCraftMapObjects(map, craft.craftId, localNotes);

            CraftDesign? design = null;
            if (!string.IsNullOrEmpty(craft.designId))
            {
                design = CraftDesignStore.Instance?.Peek(craft.designId);
                if (design == null)
                    localNotes.Add("找不到装配设计「" + craft.designId + "」；未安装的外部 Part 无法计入预计值（已安装 Part 与地图现场不受影响）。");
            }

            List<CraftPerformanceCandidate> candidates = CraftPerformanceSourceBuilder.BuildCandidates(
                mapCandidates, craft.installedParts, design, localNotes);
            List<PerformanceContribution> contributions = CraftPerformanceSourceBuilder.BuildContributions(
                candidates, RimWorldPerformanceFactProvider.Instance, localNotes);

            var context = new CraftPerformanceContext { map = map, craft = craft, design = design, candidates = candidates };
            CraftPerformanceRegistry.CollectProviderContributions(context, contributions, localNotes);

            CraftPerformanceForecast forecast = BuildForecast(contributions, extraExtensions);
            AppendNotes(forecast, localNotes);
            AppendGeneralAssumptions(forecast);
            return forecast;
        }

        /// <summary>按地图汇总全部已登记 craft（共享地图里站体/来船按归属格各自成组，互不混入）。只读。</summary>
        public static Dictionary<int, CraftPerformanceForecast> ForecastMap(Map? map, IReadOnlyList<PerformanceExtension>? extraExtensions = null)
        {
            var result = new Dictionary<int, CraftPerformanceForecast>();
            if (map == null) return result;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return result;
            List<CraftRecord> crafts = registry.GetOnMap(map);
            for (int i = 0; i < crafts.Count; i++)
            {
                CraftRecord? craft = crafts[i];
                if (craft == null) continue;
                result[craft.craftId] = Forecast(map, craft, extraExtensions, null);
            }
            return result;
        }

        /// <summary>
        /// 直接对一组 contribution 构建预测（合并注册表扩展 + extraExtensions）。
        /// 子模组/tests 可先自行收集贡献，再经此入口得到与其他路径一致的 current/projected 与扩展回调。
        /// </summary>
        public static CraftPerformanceForecast BuildForecast(IEnumerable<PerformanceContribution>? contributions, IReadOnlyList<PerformanceExtension>? extraExtensions = null)
        {
            IReadOnlyList<PerformanceExtension> extensions = CraftPerformanceRegistry.ResolveExtensions(extraExtensions);
            CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(contributions ?? Array.Empty<PerformanceContribution>(), extensions);
            GuardDeltaVAgainstFlowlessThrust(forecast);
            ClarifyUnavailableReasons(forecast);
            return forecast;
        }

        /// <summary>按地图格归属扫描 craft 名下的蓝图/框架/建筑；只计“整个占用矩形都属于本 craft”的物件，避免站内/他船设备混入。</summary>
        public static List<CraftPerformanceCandidate> ScanCraftMapObjects(Map? map, int craftId, List<string>? notes = null)
        {
            var result = new List<CraftPerformanceCandidate>();
            if (map == null || craftId <= 0) return result;
            MapComponent_CraftOwnership? ownership = map.GetComponent<MapComponent_CraftOwnership>();
            if (ownership == null)
            {
                // 刻意不调用 CraftOwnershipService.GetOrAdd：预测必须只读，不能顺手创建归属组件/改写甲板归属。
                notes?.Add("该地图尚未初始化甲板归属（或不是太空站/航天器地图），未读取地图上的建筑/蓝图/框架。");
                return result;
            }
            IntVec3[] cells = ownership.GetCells(craftId);
            if (cells.Length == 0) return result;
            var seen = new HashSet<Thing>();
            for (int i = 0; i < cells.Length; i++)
            {
                List<Thing> things = cells[i].GetThingList(map);
                if (things == null) continue;
                for (int j = 0; j < things.Count; j++)
                {
                    Thing? thing = things[j];
                    if (thing == null || thing.Destroyed) continue;
                    if (!(thing is Blueprint_Build) && !(thing is Frame) && !(thing is Building)) continue;
                    if (!seen.Add(thing)) continue;
                    CraftPerformanceCandidate? candidate = DescribeMapThing(thing, ownership, craftId, notes);
                    if (candidate != null) result.Add(candidate);
                }
            }
            return result;
        }

        private static CraftPerformanceCandidate? DescribeMapThing(Thing thing, MapComponent_CraftOwnership ownership, int craftId, List<string>? notes)
        {
            PerformanceSourceKind kind;
            ThingDef? targetDef;
            ThingDef? stuff;
            float actualPropellantKg = -1f;
            if (thing is Blueprint_Build blueprint)
            {
                if (blueprint.def?.entityDefToBuild is not ThingDef target) return null; // 地形/非 ThingDef 蓝图不计（甲板不是 §3.3 的性能输入）
                kind = PerformanceSourceKind.Blueprint;
                targetDef = target;
                stuff = blueprint.stuffToUse;
            }
            else if (thing is Frame frame)
            {
                if (frame.def?.entityDefToBuild is not ThingDef target) return null;
                kind = PerformanceSourceKind.Frame;
                targetDef = target;
                stuff = frame.Stuff;
            }
            else if (thing is Building building)
            {
                kind = PerformanceSourceKind.InstalledBuilding;
                targetDef = building.def;
                stuff = building.Stuff;
                CompPropellantTank? tank = building.GetComp<CompPropellantTank>();
                if (tank != null) actualPropellantKg = Math.Max(0f, tank.StoredMass);
            }
            else return null;
            if (targetDef == null || string.IsNullOrEmpty(targetDef.defName)) return null;

            CellRect rect = thing.OccupiedRect();
            bool fullyOwned = true;
            foreach (IntVec3 cell in rect.Cells)
            {
                if (ownership.GetOwnerCraftId(cell) != craftId) { fullyOwned = false; break; }
            }
            if (!fullyOwned)
            {
                notes?.Add(targetDef.defName + "@" + thing.Position.x + "," + thing.Position.z + " 跨船体/站体边界（占 " + rect.Width + "×" + rect.Height +
                    " 格），未计入本船，避免把站内或他船设备混入。");
                return null;
            }
            return new CraftPerformanceCandidate
            {
                kind = kind,
                defName = targetDef.defName,
                stuffDefName = stuff?.defName ?? "",
                label = !string.IsNullOrEmpty(targetDef.label) ? targetDef.label : targetDef.defName,
                posX = thing.Position.x,
                posZ = thing.Position.z,
                thingId = thing.thingIDNumber,
                actualPropellantKg = actualPropellantKg
            };
        }

        private static CraftPerformanceForecast Unavailable(string reason)
        {
            CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(
                Array.Empty<PerformanceContribution>(), Array.Empty<PerformanceExtension>());
            string text = string.IsNullOrEmpty(reason) ? "没有可汇总的输入。" : reason;
            forecast.current.available = false;
            forecast.current.unavailableReason = text;
            forecast.projected.available = false;
            forecast.projected.unavailableReason = text;
            return forecast;
        }

        private static void AppendNotes(CraftPerformanceForecast forecast, List<string> notes)
        {
            if (forecast == null || notes == null) return;
            for (int i = 0; i < notes.Count; i++)
            {
                string note = notes[i];
                if (string.IsNullOrEmpty(note)) continue;
                AddUnique(forecast.current.assumptions, note);
                AddUnique(forecast.projected.assumptions, note);
            }
        }

        /// <summary>
        /// 把 core 对空输入的通用提示细化成面向玩家的“当前列只含实物 / 预计列含蓝图与设计”，
        /// 避免当前列把蓝图/设计写进不可用原因造成误解；只替换与 core 默认文案完全相同的项，不覆盖“质量为零”等真实失败原因。
        /// </summary>
        private static void ClarifyUnavailableReasons(CraftPerformanceForecast forecast)
        {
            if (forecast == null) return;
            const string generic = "还没有可汇总的实物、蓝图或设计输入。";
            if (!forecast.current.available && forecast.current.unavailableReason == generic)
                forecast.current.unavailableReason = "当前列只统计已完工的实物（建筑/已安装 Part）；目前还没有实物输入，预计值请看「预计完工」列。";
            if (!forecast.projected.available && forecast.projected.unavailableReason == generic)
                forecast.projected.unavailableReason = "还没有可汇总的蓝图、施工框架、外部 Part 设计或实物输入。";
        }

        /// <summary>
        /// 缺输入保护：core 在总质量流率 &gt; 0 时用“总推力/总流率”折算等效喷速；若同快照里还有只有推力、
        /// 没有喷速/流率的推进项，总推力会把该项算进去而总流率不会 ⇒ 等效喷速偏高、Δv 失真的“看似精确的错误数字”。
        /// core 无法按贡献区分，所以这里在服务层逐快照检查并改判为不可算（只影响该快照，不误伤只含正常引擎的另一列）。
        /// </summary>
        private static void GuardDeltaVAgainstFlowlessThrust(CraftPerformanceForecast forecast)
        {
            if (forecast == null) return;
            GuardDeltaVAgainstFlowlessThrust(forecast.current);
            GuardDeltaVAgainstFlowlessThrust(forecast.projected);
        }

        private static void GuardDeltaVAgainstFlowlessThrust(PerformanceSnapshot? snapshot)
        {
            if (snapshot?.contributions == null) return;
            bool hasFlowlessThrust = false;
            for (int i = 0; i < snapshot.contributions.Count; i++)
            {
                PerformanceContribution? c = snapshot.contributions[i];
                if (c != null && c.thrustNewtons > 0f && c.massFlowKgPerSecond <= 0f && c.exhaustVelocity <= 0f)
                {
                    hasFlowlessThrust = true;
                    break;
                }
            }
            if (!hasFlowlessThrust) return;
            const string reason = "存在只有推力、缺喷速/质量流率的推进项；按总推力/总流率折算的等效喷速会偏高，Δv 暂不可算。";
            AddUnique(snapshot.assumptions, reason);
            if (snapshot.deltaVAvailable)
            {
                snapshot.deltaVAvailable = false;
                snapshot.deltaV = 0f;
                snapshot.deltaVAssumption = reason;
            }
        }

        private static void AppendGeneralAssumptions(CraftPerformanceForecast forecast)
        {
            if (forecast == null || (!forecast.current.available && !forecast.projected.available)) return;
            float crew = Math.Max(forecast.current.crewCapacity, forecast.projected.crewCapacity);
            if (crew <= 0f)
            {
                const string crewNote = "乘员容量只统计原版人形床位（Building_Bed 的睡眠位）与 ShipPartDef.crewCapacity；其他建筑/控制核心等未声明乘员容量时按 0 计。";
                AddUnique(forecast.current.assumptions, crewNote);
                AddUnique(forecast.projected.assumptions, crewNote);
            }
            float supply = Math.Max(forecast.current.powerSupplyWatts, forecast.projected.powerSupplyWatts);
            float draw = Math.Max(forecast.current.powerDrawWatts, forecast.projected.powerDrawWatts);
            if (supply > 0f || draw > 0f)
            {
                const string powerNote = "电力按额定值汇总（建筑取 CompProperties_Power.PowerConsumption：正=耗电/负=发电；Part 取目录字段与 presets 的 powerGenWatts/powerDrawWatts），不代表设备启停、开火、日照等瞬时值。";
                AddUnique(forecast.current.assumptions, powerNote);
                AddUnique(forecast.projected.assumptions, powerNote);
            }
        }

        private static void AddUnique(List<string>? list, string text)
        {
            if (list == null || string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < list.Count; i++)
                if (list[i] == text) return;
            list.Add(text);
        }

        private static string DisplayName(CraftRecord craft)
            => string.IsNullOrEmpty(craft.name) ? "未命名舰船" : craft.name;
    }
}
