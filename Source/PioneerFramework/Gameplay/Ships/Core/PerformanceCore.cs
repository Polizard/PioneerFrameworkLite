using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    public enum PerformanceSourceKind
    {
        PlannedExternalPart = 0,
        Blueprint = 1,
        Frame = 2,
        InstalledBuilding = 3,
        InstalledPart = 4
    }

    /// <summary>
    /// 一项性能输入。质量/推力/电力/乘员等为单件贡献；运行时从蓝图/框架/实物/设计分别产出，
    /// planKey 相同的项只取“最确定”的一条（实物 &gt; 框架 &gt; 蓝图 &gt; 设计外部件），避免重复统计。
    /// </summary>
    public sealed class PerformanceContribution
    {
        public string planKey = "";
        public string sourceId = "";
        public PerformanceSourceKind kind = PerformanceSourceKind.PlannedExternalPart;
        public string label = "";
        public string defName = "";

        public float dryMassKg;
        public float propellantMassKg;
        public float propellantCapacityKg;
        public float thrustNewtons;
        public float massFlowKgPerSecond;
        public float exhaustVelocity;
        public float powerSupplyWatts;
        public float powerDrawWatts;
        public float crewCapacity;

        /// <summary>子模组扩展指标的贡献值（求和）。</summary>
        public Dictionary<string, double> extra = new();

        /// <summary>输入不完整（缺燃料/载荷/材料信息）；仍给出可用下限并标明假设。</summary>
        public bool incomplete;
        public List<string> assumptions = new();
        public List<string> blockers = new();

        public bool IsActual => kind == PerformanceSourceKind.InstalledPart || kind == PerformanceSourceKind.InstalledBuilding;

        public int Certainty => kind switch
        {
            PerformanceSourceKind.InstalledPart => 5,
            PerformanceSourceKind.InstalledBuilding => 4,
            PerformanceSourceKind.Frame => 3,
            PerformanceSourceKind.Blueprint => 2,
            _ => 1
        };
    }

    /// <summary>某艘船在当前/预计完工时的读数快照。current 与 projected 分开，不混用。</summary>
    public sealed class PerformanceSnapshot
    {
        public bool available;
        public string unavailableReason = "";
        public float dryMassKg;
        public float propellantMassKg;
        public float totalMassKg;
        public float thrustNewtons;
        public float accelerationMps2;
        public float powerSupplyWatts;
        public float powerDrawWatts;
        public float powerBalanceWatts;
        public float crewCapacity;
        public float deltaV;
        public bool deltaVAvailable;
        public string deltaVAssumption = "";
        public Dictionary<string, double> extraMetrics = new();
        public List<string> assumptions = new();
        public List<string> blockers = new();
        public int countedSources;
        public IReadOnlyList<PerformanceContribution> contributions = Array.Empty<PerformanceContribution>();

        public bool TryGetExtra(string key, out double value) => extraMetrics.TryGetValue(key, out value);
    }

    /// <summary>当前值与预计完工值成对输出；只在有真实差异时 UI 才需要强调预计值。</summary>
    public sealed class CraftPerformanceForecast
    {
        public PerformanceSnapshot current = new();
        public PerformanceSnapshot projected = new();
        public IReadOnlyList<PerformanceContribution> selected = Array.Empty<PerformanceContribution>();
        public IReadOnlyList<PerformanceContribution> suppressed = Array.Empty<PerformanceContribution>();
    }

    public delegate void PerformanceExtension(PerformanceSnapshot snapshot, IReadOnlyList<PerformanceContribution> contributions);

    /// <summary>
    /// 预计完工性能纯核（交接稿 §3.3）。只读输入，不消耗材料、不激活设备、不放蓝图、不替玩家做原版放置校验。
    /// 同一 planKey 只取最确定的一条；蓝图/框架/实物三态切换不会重复计数。
    /// </summary>
    public static class PerformanceForecastBuilder
    {
        public static CraftPerformanceForecast Build(IEnumerable<PerformanceContribution> contributions,
            IReadOnlyList<PerformanceExtension>? extensions = null)
        {
            var selected = new List<PerformanceContribution>();
            var suppressed = new List<PerformanceContribution>();
            var byKey = new Dictionary<string, PerformanceContribution>(StringComparer.Ordinal);
            if (contributions != null)
            {
                foreach (PerformanceContribution c in contributions)
                {
                    if (c == null) continue;
                    string key = !string.IsNullOrEmpty(c.planKey) ? c.planKey
                        : !string.IsNullOrEmpty(c.sourceId) ? c.sourceId : c.label + "@" + c.defName;
                    if (!byKey.TryGetValue(key, out PerformanceContribution? existing))
                    {
                        byKey[key] = c;
                        continue;
                    }
                    if (c.Certainty > existing.Certainty)
                    {
                        suppressed.Add(existing);
                        byKey[key] = c;
                    }
                    else suppressed.Add(c);
                }
            }
            selected.AddRange(byKey.Values);
            selected.Sort((a, b) =>
            {
                int k = string.CompareOrdinal(a.planKey ?? "", b.planKey ?? "");
                return k != 0 ? k : string.CompareOrdinal(a.sourceId ?? "", b.sourceId ?? "");
            });
            var actual = new List<PerformanceContribution>();
            foreach (PerformanceContribution c in selected)
                if (c.IsActual) actual.Add(c);

            var forecast = new CraftPerformanceForecast
            {
                selected = selected.AsReadOnly(),
                suppressed = suppressed.AsReadOnly(),
                current = Aggregate(actual, extensions),
                projected = Aggregate(selected, extensions)
            };
            return forecast;
        }

        public static PerformanceSnapshot Aggregate(IReadOnlyList<PerformanceContribution> contributions,
            IReadOnlyList<PerformanceExtension>? extensions = null)
        {
            var snapshot = new PerformanceSnapshot
            {
                available = true,
                contributions = contributions ?? Array.Empty<PerformanceContribution>()
            };
            if (contributions == null || contributions.Count == 0)
            {
                snapshot.available = false;
                snapshot.unavailableReason = "还没有可汇总的实物、蓝图或设计输入。";
                return snapshot;
            }
            var assumptions = new HashSet<string>(StringComparer.Ordinal);
            var blockers = new HashSet<string>(StringComparer.Ordinal);
            float dry = 0f, prop = 0f, thrust = 0f, flow = 0f, supply = 0f, draw = 0f, crew = 0f;
            bool anyIncomplete = false;
            var veValues = new HashSet<float>();
            for (int i = 0; i < contributions.Count; i++)
            {
                PerformanceContribution c = contributions[i];
                if (c == null) continue;
                dry += Math.Max(0f, c.dryMassKg);
                float contributionProp = Math.Max(0f, c.propellantMassKg);
                if (c.kind == PerformanceSourceKind.Blueprint || c.kind == PerformanceSourceKind.Frame ||
                    c.kind == PerformanceSourceKind.PlannedExternalPart)
                {
                    if (contributionProp <= 0f && c.propellantCapacityKg > 0f)
                    {
                        contributionProp = c.propellantCapacityKg;
                        assumptions.Add($"{(string.IsNullOrEmpty(c.label) ? c.defName : c.label)} 的燃料按满罐容量估算");
                    }
                }
                prop += contributionProp;
                thrust += Math.Max(0f, c.thrustNewtons);
                flow += Math.Max(0f, c.massFlowKgPerSecond);
                supply += Math.Max(0f, c.powerSupplyWatts);
                draw += Math.Max(0f, c.powerDrawWatts);
                crew += Math.Max(0f, c.crewCapacity);
                if (c.exhaustVelocity > 0f) veValues.Add(c.exhaustVelocity);
                if (c.incomplete) anyIncomplete = true;
                if (c.assumptions != null) foreach (string a in c.assumptions) if (!string.IsNullOrEmpty(a)) assumptions.Add(a);
                if (c.blockers != null) foreach (string b in c.blockers) if (!string.IsNullOrEmpty(b)) blockers.Add(b);
                if (c.extra != null)
                    foreach (KeyValuePair<string, double> kv in c.extra)
                    {
                        snapshot.extraMetrics.TryGetValue(kv.Key, out double old);
                        snapshot.extraMetrics[kv.Key] = old + kv.Value;
                    }
            }
            snapshot.dryMassKg = dry;
            snapshot.propellantMassKg = prop;
            snapshot.totalMassKg = dry + prop;
            snapshot.thrustNewtons = thrust;
            snapshot.accelerationMps2 = snapshot.totalMassKg > 1e-4f ? thrust / snapshot.totalMassKg : 0f;
            snapshot.powerSupplyWatts = supply;
            snapshot.powerDrawWatts = draw;
            snapshot.powerBalanceWatts = supply - draw;
            snapshot.crewCapacity = crew;
            snapshot.countedSources = contributions.Count;

            // Δv：有质量流率时用总推力/总流率得到等效 v_e；否则若所有引擎 v_e 一致则直接使用。
            float ve = 0f;
            if (flow > 1e-6f && thrust > 1e-3f)
            {
                ve = thrust / flow;
                snapshot.deltaVAssumption = "按总推力与总质量流率折算等效喷速，按当前总质量/总工质估算";
            }
            else if (veValues.Count == 1)
            {
                foreach (float v in veValues) ve = v;
                snapshot.deltaVAssumption = "按设计喷速与当前总质量/总工质估算";
            }
            if (dry > 1e-4f && prop > 1e-4f && ve > 1e-4f)
            {
                snapshot.deltaV = ve * MathF.Log((dry + prop) / dry);
                snapshot.deltaVAvailable = true;
            }
            else
            {
                snapshot.deltaVAvailable = false;
                snapshot.deltaVAssumption = prop <= 1e-4f ? "缺少燃料输入，Δv 暂不可算" : "缺少推进喷速/推力输入，Δv 暂不可算";
                assumptions.Add(snapshot.deltaVAssumption);
            }
            if (snapshot.totalMassKg <= 1e-4f)
            {
                snapshot.available = false;
                snapshot.unavailableReason = "输入质量为零，性能不可用。";
            }
            if (anyIncomplete || blockers.Count > 0)
                assumptions.Add("部分输入不完整，读数为当前可用数据的下限/假设值。");
            snapshot.assumptions = new List<string>(assumptions);
            snapshot.blockers = new List<string>(blockers);

            if (extensions != null)
                for (int i = 0; i < extensions.Count; i++)
                    extensions[i]?.Invoke(snapshot, contributions);
            return snapshot;
        }

        /// <summary>按船号分组构建预测；供多船共享地图使用，避免把站体建筑算给来船。</summary>
        public static Dictionary<int, CraftPerformanceForecast> BuildByCraft(
            IEnumerable<(int craftId, PerformanceContribution contribution)> inputs,
            IReadOnlyList<PerformanceExtension>? extensions = null)
        {
            var result = new Dictionary<int, CraftPerformanceForecast>();
            var grouped = new Dictionary<int, List<PerformanceContribution>>();
            if (inputs != null)
            {
                foreach (var (craftId, contribution) in inputs)
                {
                    if (contribution == null) continue;
                    if (!grouped.TryGetValue(craftId, out List<PerformanceContribution>? list))
                    {
                        list = new List<PerformanceContribution>();
                        grouped[craftId] = list;
                    }
                    list.Add(contribution);
                }
            }
            foreach (KeyValuePair<int, List<PerformanceContribution>> kv in grouped)
                result[kv.Key] = Build(kv.Value, extensions);
            return result;
        }
    }
}
