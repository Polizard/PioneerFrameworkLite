using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>加注/调整操作类型（规则可按操作分别判定；目标配置本身不消耗/注入燃料）。</summary>
    public enum FuelingOperation
    {
        SetTarget = 0,
        AddFuel = 1,
        FillToTarget = 2,
        Drain = 3
    }

    /// <summary>目标调整范围：整船 / 某一级 / 载荷 / 单个 Part（按 stageId / partId）。</summary>
    public enum FuelTargetScope
    {
        All = 0,
        Stage = 1,
        Payload = 2,
        Part = 3
    }

    /// <summary>加注结果代码。</summary>
    public static class FuelingCodes
    {
        public const string Ok = "ok";
        public const string InvalidRequest = "invalid-request";
        public const string CraftMissing = "craft-missing";
        public const string NoTanks = "no-tanks";
        public const string NotFound = "not-found";
        public const string InvalidAmount = "invalid-amount";
        public const string RuleRejected = "rule-rejected";
        public const string RuleException = "rule-exception";
        public const string NothingToDo = "nothing-to-do";
        public const string WorldError = "world-error";
    }

    /// <summary>
    /// 一个实际/计划燃料储罐记录。stageId = -1 表示未分级/载荷级；partId 可为已安装 Part 的 instanceId、
    /// 地图储罐的 "bld:&lt;thingId&gt;" 或载荷级 "payload"。targetKg 只是目标，actualKg 是记录的实际燃料。
    /// </summary>
    public sealed class FuelTankRecord
    {
        public string partId = "";
        public string partDefName = "";
        public string propellantDefName = "";
        public int stageId = -1;
        public bool isPayload;
        public float capacityKg;
        public float actualKg;
        /// <summary>true = 玩家/规则显式改过目标；false = 默认目标 = 加满（capacityKg）。</summary>
        public bool targetOverridden;
        public float targetKg;
        /// <summary>true = 子模组/调试显式登记的手动储罐（自动同步不会删除或覆盖其容量/实际值，只保留目标）。</summary>
        public bool isManual;

        public string Key => (isPayload ? "payload:" : "stage" + stageId + ":") + (string.IsNullOrEmpty(partId) ? partDefName : partId);

        public FuelTankRecord Clone() => new()
        {
            partId = partId ?? "", partDefName = partDefName ?? "", propellantDefName = propellantDefName ?? "",
            stageId = stageId, isPayload = isPayload, capacityKg = capacityKg, actualKg = actualKg,
            targetOverridden = targetOverridden, targetKg = targetKg, isManual = isManual
        };

        public override string ToString() => $"{Key} 目标 {FuelingRules.EffectiveTargetKg(this):0.#} / 实际 {actualKg:0.#} / 容量 {capacityKg:0.#} kg";
    }

    /// <summary>一艘航天器的燃料账本（纯数据；运行时由 CraftFuelingService 持久化并同步真实储罐）。</summary>
    public sealed class FuelCraftRecord
    {
        public int craftId = -1;
        public List<FuelTankRecord> tanks = new();

        public FuelTankRecord? FindTank(int stageId, string partId)
        {
            for (int i = 0; i < tanks.Count; i++)
            {
                FuelTankRecord t = tanks[i];
                if (t == null) continue;
                if (stageId != FuelingCore.AllStages && t.stageId != stageId) continue;
                if (!string.IsNullOrEmpty(partId) && t.partId != partId) continue;
                return t;
            }
            return null;
        }

        public FuelCraftRecord Clone()
        {
            var copy = new FuelCraftRecord { craftId = craftId };
            foreach (FuelTankRecord t in tanks) if (t != null) copy.tanks.Add(t.Clone());
            return copy;
        }
    }

    /// <summary>燃料总览（只读快照；tanks 为副本，修改不影响账本）。</summary>
    public sealed class FuelSummary
    {
        public int craftId = -1;
        public float totalActualKg;
        public float totalCapacityKg;
        public float totalTargetKg;
        public float actualFraction => totalCapacityKg > FuelingRules.Epsilon ? totalActualKg / totalCapacityKg : 0f;
        public List<FuelTankRecord> tanks = new();
    }

    /// <summary>性能输入：实际燃料驱动性能的纯数据接口（GetActualFuel / ComputePerformanceInput 的返回）。</summary>
    public sealed class FuelPerformanceInput
    {
        public int craftId = -1;
        public bool hasTanks;
        public float totalActualKg;
        public float totalCapacityKg;
        public float totalTargetKg;
        public List<FuelTankRecord> tanks = new();
    }

    /// <summary>子模组加注规则上下文（只读快照）：工质/设施/能力/作业判定都从这里取，不硬编码。
    /// facilityDefNames 来自宿主实际建筑/设备（拆除即消失）；craftCapabilities 来自 CraftCapabilityService。</summary>
    public sealed class FuelingRuleContext
    {
        public int craftId = -1;
        public FuelingOperation operation;
        public bool hasMap;
        public CraftCapabilities craftCapabilities;
        public List<string> facilityDefNames = new();
        public List<string> installedPartDefNames = new();
        public List<FuelTankRecord> tanks = new();
        /// <summary>本次操作针对的储罐（副本）；整船操作可能为 null。</summary>
        public FuelTankRecord? tank;
        public float requestedKg;
        public string propellantDefName => tank?.propellantDefName ?? "";
        public List<string> notes = new();
    }

    /// <summary>规则判定结果：允许/拒绝 + 可读原因。</summary>
    public sealed class FuelingRuleDecision
    {
        public bool allowed;
        public string code = FuelingCodes.Ok;
        public string message = "";
        public List<string> reasons = new();

        public static FuelingRuleDecision Allow(string message = "")
            => new() { allowed = true, code = FuelingCodes.Ok, message = message ?? "" };

        public static FuelingRuleDecision Reject(string code, string reason)
        {
            var d = new FuelingRuleDecision { allowed = false, code = string.IsNullOrEmpty(code) ? FuelingCodes.RuleRejected : code };
            if (!string.IsNullOrWhiteSpace(reason)) d.reasons.Add(reason!);
            d.message = d.reasons.Count > 0 ? string.Join("；", d.reasons) : "加注条件不满足。";
            return d;
        }
    }

    /// <summary>子模组加注规则：工质/设施/作业由子模组提供；全部规则都允许才执行实际加注。
    /// 规则应检查 context.craftCapabilities（如 Refuel）与 context.facilityDefNames（实际建筑），不要读 CraftKind。</summary>
    public interface ICraftFuelingRule
    {
        string Id { get; }
        FuelingRuleDecision Evaluate(FuelingRuleContext context);
    }

    /// <summary>推荐加注量接口上下文（只读快照；供任务/轨道规划类子模组参考）。</summary>
    public sealed class FuelRecommendationContext
    {
        public int craftId = -1;
        public CraftKind craftKind = CraftKind.Ship;
        public bool hasMap;
        public CraftCapabilities craftCapabilities;
        public List<FuelTankRecord> tanks = new();
        public float totalActualKg;
        public float totalCapacityKg;
        /// <summary>可选：关联任务/目标轨道等，由调用方传入；框架不据此自动改目标。</summary>
        public string missionId = "";
        public string targetOrbit = "";
        public string notes = "";
    }

    /// <summary>推荐加注量条目（kg，对应某个 stageId/partId）。</summary>
    public sealed class FuelRecommendationEntry
    {
        public int stageId = -1;
        public string partId = "";
        public bool isPayload;
        public float targetKg;
    }

    /// <summary>推荐加注量（仅建议，不自动应用；基础玩法绝不按任务自动规划加注量）。</summary>
    public sealed class FuelRecommendation
    {
        public string providerId = "";
        public float totalKg;
        public List<FuelRecommendationEntry> entries = new();
        public string reason = "";
        public bool complete = true;
        public List<string> notes = new();
    }

    /// <summary>加注/目标调整/排空结果（成功给出实际变化量与总览；失败给出代码+可读原因）。</summary>
    public sealed class FuelingResult
    {
        public bool success;
        public string code = "";
        public string message = "";
        public float requestedKg;
        public float addedKg;
        public float removedKg;
        public float totalActualKg;
        public float totalCapacityKg;
        public float totalTargetKg;
        public int affectedTanks;
        public List<string> reasons = new();
        public List<string> notes = new();

        public static FuelingResult Fail(string code, string message)
            => new() { success = false, code = string.IsNullOrEmpty(code) ? FuelingCodes.InvalidRequest : code, message = message ?? "", reasons = { message ?? "" } };

        public static FuelingResult Ok(string message, int affectedTanks = 0)
            => new() { success = true, code = FuelingCodes.Ok, message = message ?? "", affectedTanks = affectedTanks };
    }

    /// <summary>加注扩展点注册表：加注规则 + 推荐加注量提供者（按 Id 稳定排序；测试/重载必须清理）。</summary>
    public static class CraftFuelingRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, ICraftFuelingRule> rules = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, IRecommendedFuelProvider> providers = new(StringComparer.Ordinal);

        public static IReadOnlyList<ICraftFuelingRule> Rules
        {
            get
            {
                lock (sync)
                {
                    var list = new List<ICraftFuelingRule>(rules.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                    return list;
                }
            }
        }

        public static IReadOnlyList<IRecommendedFuelProvider> RecommendedFuelProviders
        {
            get
            {
                lock (sync)
                {
                    var list = new List<IRecommendedFuelProvider>(providers.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                    return list;
                }
            }
        }

        public static bool RegisterRule(ICraftFuelingRule rule, out string error)
        {
            error = "";
            if (rule == null) { error = "加注规则不能为空。"; return false; }
            string id = rule.Id ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "加注规则必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (rules.ContainsKey(id)) { error = $"加注规则 Id `{id}` 已注册。"; return false; }
                rules[id] = rule;
            }
            return true;
        }

        public static bool UnregisterRule(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return rules.Remove(id!);
        }

        public static void ClearRules() { lock (sync) rules.Clear(); }

        public static ICraftFuelingRule? FindRule(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (sync) return rules.TryGetValue(id!, out ICraftFuelingRule? rule) ? rule : null;
        }

        public static bool RegisterRecommendedFuelProvider(IRecommendedFuelProvider provider, out string error)
        {
            error = "";
            if (provider == null) { error = "推荐加注量提供者不能为空。"; return false; }
            string id = provider.Id ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "推荐加注量提供者必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (providers.ContainsKey(id)) { error = $"推荐加注量提供者 Id `{id}` 已注册。"; return false; }
                providers[id] = provider;
            }
            return true;
        }

        public static bool UnregisterRecommendedFuelProvider(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return providers.Remove(id!);
        }

        public static void ClearRecommendedFuelProviders() { lock (sync) providers.Clear(); }

        public static void Clear()
        {
            lock (sync) { rules.Clear(); providers.Clear(); }
        }
    }

    /// <summary>推荐加注量接口（仅预留）：子模组按任务/轨道给出建议；基础玩法不调用它自动改目标/自动加注。</summary>
    public interface IRecommendedFuelProvider
    {
        string Id { get; }
        /// <summary>返回建议加注量；null = 本提供者不给出建议。不得修改传入快照或执行加注。</summary>
        FuelRecommendation? Recommend(FuelRecommendationContext context);
    }

    /// <summary>
    /// 加注纯规则（与制造分开；默认目标=加满；可按 stageId/part 调整目标；实际燃料是权威；
    /// 推荐值只读不强加；规则由子模组提供）。
    /// </summary>
    public static class FuelingCore
    {
        /// <summary>所有分级的通配符（用于 FindTank/SetTarget 的 stageId）。</summary>
        public const int AllStages = int.MinValue;
        /// <summary>未分级/载荷级的 stageId。</summary>
        public const int Unstaged = -1;
    }

    /// <summary>加注纯规则实现（可被 Pure 测试直接链接）。</summary>
    public static class FuelingRules
    {
        public const float Epsilon = 1e-3f;

        public static bool IsValidNumber(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        public static float EffectiveTargetKg(FuelTankRecord? tank)
        {
            if (tank == null) return 0f;
            float cap = Math.Max(0f, tank.capacityKg);
            if (!tank.targetOverridden) return cap;
            if (!IsValidNumber(tank.targetKg)) return cap;
            return Math.Clamp(tank.targetKg, 0f, cap);
        }

        public static float ClampTargetKg(FuelTankRecord tank, float targetKg)
        {
            float cap = Math.Max(0f, tank?.capacityKg ?? 0f);
            if (!IsValidNumber(targetKg)) return cap;
            return Math.Clamp(targetKg, 0f, cap);
        }

        /// <summary>设置单罐目标；等于容量视为默认“加满”（不清除玩家意图的可读性，targetOverridden=false）。</summary>
        public static void SetTankTarget(FuelTankRecord tank, float targetKg)
        {
            if (tank == null) return;
            float cap = Math.Max(0f, tank.capacityKg);
            float clamped = IsValidNumber(targetKg) ? Math.Clamp(targetKg, 0f, cap) : cap;
            tank.targetOverridden = clamped < cap - Epsilon;
            tank.targetKg = clamped;
        }

        public static void ResetTargetsToFull(FuelCraftRecord record)
        {
            if (record?.tanks == null) return;
            foreach (FuelTankRecord tank in record.tanks)
            {
                if (tank == null) continue;
                tank.targetOverridden = false;
                tank.targetKg = Math.Max(0f, tank.capacityKg);
            }
        }

        /// <summary>按范围找目标储罐（返回真实引用；仅内部用于改目标）。</summary>
        public static List<FuelTankRecord> FindTargets(FuelCraftRecord? record, FuelTargetScope scope, int stageId, string partId)
        {
            var result = new List<FuelTankRecord>();
            if (record?.tanks == null) return result;
            string pid = partId ?? "";
            foreach (FuelTankRecord tank in record.tanks)
            {
                if (tank == null) continue;
                switch (scope)
                {
                    case FuelTargetScope.All:
                        result.Add(tank);
                        break;
                    case FuelTargetScope.Stage:
                        if (!tank.isPayload && tank.stageId == stageId) result.Add(tank);
                        break;
                    case FuelTargetScope.Payload:
                        if (tank.isPayload) result.Add(tank);
                        break;
                    case FuelTargetScope.Part:
                        if (tank.partId != pid) break;
                        if (stageId != FuelingCore.AllStages && tank.stageId != stageId) break;
                        result.Add(tank);
                        break;
                }
            }
            return result;
        }

        private static void Distribute(List<FuelTankRecord> tanks, float totalTargetKg)
        {
            float totalCap = 0f;
            for (int i = 0; i < tanks.Count; i++) totalCap += Math.Max(0f, tanks[i].capacityKg);
            if (tanks.Count == 0) return;
            if (totalCap <= Epsilon)
            {
                foreach (FuelTankRecord t in tanks) SetTankTarget(t, 0f);
                return;
            }
            float target = totalTargetKg >= totalCap - Epsilon ? totalCap : Math.Max(0f, totalTargetKg);
            if (target >= totalCap - Epsilon)
            {
                foreach (FuelTankRecord t in tanks) SetTankTarget(t, t.capacityKg);
                return;
            }
            float allocated = 0f;
            for (int i = 0; i < tanks.Count; i++)
            {
                FuelTankRecord t = tanks[i];
                float cap = Math.Max(0f, t.capacityKg);
                float share = i == tanks.Count - 1 ? target - allocated : target * (cap / totalCap);
                if (share < 0f) share = 0f;
                SetTankTarget(t, share);
                allocated += EffectiveTargetKg(t);
            }
        }

        /// <summary>调整目标（不实际加注/消耗燃料）。targetKg 超出所选范围总容量时按满罐处理。</summary>
        public static FuelingResult SetTarget(FuelCraftRecord? record, FuelTargetScope scope, int stageId, string partId, float targetKg)
        {
            if (record == null) return FuelingResult.Fail(FuelingCodes.InvalidRequest, "缺少燃料记录。");
            if (!IsValidNumber(targetKg) || targetKg < 0f)
                return FuelingResult.Fail(FuelingCodes.InvalidAmount, $"目标加注量无效：{targetKg}（必须 ≥ 0）。");
            List<FuelTankRecord> targets = FindTargets(record, scope, stageId, partId);
            if (targets.Count == 0)
                return FuelingResult.Fail(FuelingCodes.NotFound, ScopeDescription(scope, stageId, partId) + " 没有匹配的燃料储罐。");
            if (scope == FuelTargetScope.Part)
            {
                SetTankTarget(targets[0], targetKg);
            }
            else
            {
                float totalCap = 0f;
                for (int i = 0; i < targets.Count; i++) totalCap += Math.Max(0f, targets[i].capacityKg);
                if (totalCap <= Epsilon)
                    return FuelingResult.Fail(FuelingCodes.NoTanks, "匹配的储罐容量为 0，无法设定目标。");
                Distribute(targets, targetKg);
            }
            FuelSummary summary = Summarize(record);
            var result = FuelingResult.Ok($"已调整 {ScopeDescription(scope, stageId, partId)} 的加注目标：{targets.Count} 个储罐，目标合计 {summary.totalTargetKg:0.#} kg（容量 {summary.totalCapacityKg:0.#} kg）。", targets.Count);
            FillTotals(result, summary);
            return result;
        }

        private static string ScopeDescription(FuelTargetScope scope, int stageId, string partId) => scope switch
        {
            FuelTargetScope.All => "整船",
            FuelTargetScope.Stage => $"第 {stageId} 级",
            FuelTargetScope.Payload => "载荷",
            FuelTargetScope.Part => $"Part `{partId}`",
            _ => scope.ToString()
        };

        public static float RemainingToTarget(FuelTankRecord? tank)
        {
            if (tank == null) return 0f;
            return Math.Max(0f, EffectiveTargetKg(tank) - Math.Max(0f, tank.actualKg));
        }

        /// <summary>向单罐加入燃料（不超过目标与容量）。返回实际加入 kg。</summary>
        public static float Fill(FuelTankRecord? tank, float maxKg, bool respectTarget = true)
        {
            if (tank == null || !IsValidNumber(maxKg) || maxKg <= 0f) return 0f;
            float cap = Math.Max(0f, tank.capacityKg);
            float actual = Math.Max(0f, tank.actualKg);
            float limit = respectTarget ? Math.Min(EffectiveTargetKg(tank), cap) : cap;
            float room = Math.Max(0f, limit - actual);
            if (room <= 0f) return 0f;
            float add = Math.Min(maxKg, room);
            tank.actualKg = Math.Clamp(actual + add, 0f, cap);
            return tank.actualKg - actual;
        }

        /// <summary>从单罐抽取燃料。返回实际消耗 kg。</summary>
        public static float Drain(FuelTankRecord? tank, float kg)
        {
            if (tank == null || !IsValidNumber(kg) || kg <= 0f) return 0f;
            float actual = Math.Max(0f, tank.actualKg);
            float remove = Math.Min(kg, actual);
            tank.actualKg = actual - remove;
            return remove;
        }

        public static FuelSummary Summarize(FuelCraftRecord? record)
        {
            var summary = new FuelSummary { craftId = record?.craftId ?? -1 };
            if (record?.tanks == null) return summary;
            foreach (FuelTankRecord tank in record.tanks)
            {
                if (tank == null) continue;
                summary.tanks.Add(tank.Clone());
                summary.totalActualKg += Math.Max(0f, tank.actualKg);
                summary.totalCapacityKg += Math.Max(0f, tank.capacityKg);
                summary.totalTargetKg += EffectiveTargetKg(tank);
            }
            return summary;
        }

        /// <summary>实际燃料驱动性能的输入：按账本实际记录（不是容量/满罐假设）。</summary>
        public static FuelPerformanceInput ComputePerformanceInput(FuelCraftRecord? record)
        {
            var input = new FuelPerformanceInput { craftId = record?.craftId ?? -1 };
            if (record?.tanks != null)
            {
                foreach (FuelTankRecord tank in record.tanks)
                {
                    if (tank == null) continue;
                    input.tanks.Add(tank.Clone());
                    input.totalActualKg += Math.Max(0f, tank.actualKg);
                    input.totalCapacityKg += Math.Max(0f, tank.capacityKg);
                    input.totalTargetKg += EffectiveTargetKg(tank);
                }
            }
            input.hasTanks = input.tanks.Count > 0;
            return input;
        }

        /// <summary>由单罐生成性能贡献（仅燃料部分；质量/推力等真实指标需与对应 Part/建筑贡献合并）。</summary>
        public static PerformanceContribution BuildPerformanceContribution(FuelTankRecord tank, string? label = null, string? defName = null)
        {
            ArgumentNullException.ThrowIfNull(tank);
            string key = "fuel:" + tank.Key;
            return new PerformanceContribution
            {
                planKey = key,
                sourceId = key,
                kind = PerformanceSourceKind.InstalledPart,
                defName = defName ?? tank.partDefName ?? "",
                label = label ?? (string.IsNullOrEmpty(tank.partDefName) ? tank.partId : tank.partDefName),
                propellantCapacityKg = Math.Max(0f, tank.capacityKg),
                propellantMassKg = Math.Max(0f, tank.actualKg),
                incomplete = false
            };
        }

        /// <summary>
        /// 把实际燃料应用到一条已有性能贡献（用于替换“按满罐容量估算”的假设）：
        /// propellantMassKg = 实际记录值；容量取两者较大者。不修改其他质量/推力/电力字段。
        /// </summary>
        public static void ApplyActualFuel(PerformanceContribution? contribution, FuelTankRecord? tank)
        {
            if (contribution == null || tank == null) return;
            float capacity = Math.Max(Math.Max(0f, contribution.propellantCapacityKg), Math.Max(0f, tank.capacityKg));
            float actual = Math.Clamp(tank.actualKg, 0f, capacity);
            contribution.propellantMassKg = actual;
            contribution.propellantCapacityKg = capacity;
            string name = string.IsNullOrEmpty(contribution.label) ? (string.IsNullOrEmpty(tank.partId) ? tank.partDefName : tank.partId) : contribution.label;
            if (capacity > Epsilon)
            {
                contribution.assumptions.Add(actual >= capacity - Epsilon
                    ? $"{name}：按实际燃料记录 {actual:0.#} kg（满罐 {capacity:0.#} kg）计算。"
                    : $"{name}：按实际加注量 {actual:0.#} / {capacity:0.#} kg 计算（不再按满罐容量估算）。");
            }
        }

        /// <summary>评估子模组加注规则：全部规则都允许才通过；异常隔离成失败结果。没有规则时按默认允许并说明。</summary>
        public static FuelingRuleDecision EvaluateRules(FuelingRuleContext context)
        {
            if (context == null) return FuelingRuleDecision.Reject(FuelingCodes.InvalidRequest, "缺少加注规则上下文。");
            IReadOnlyList<ICraftFuelingRule> rules = CraftFuelingRegistry.Rules;
            if (rules.Count == 0)
                return FuelingRuleDecision.Allow("未注册加注规则：框架未做设施/工质/能力限制（由子模组提供）；本次加注按显式请求执行。");
            var reasons = new List<string>();
            string code = "";
            foreach (ICraftFuelingRule rule in rules)
            {
                FuelingRuleDecision? decision;
                try { decision = rule.Evaluate(context); }
                catch (Exception e)
                {
                    if (string.IsNullOrEmpty(code)) code = FuelingCodes.RuleException;
                    reasons.Add($"加注规则 `{rule.Id}` 评估异常，已隔离：{e.Message}");
                    continue;
                }
                if (decision == null || decision.allowed) continue;
                if (string.IsNullOrEmpty(code)) code = string.IsNullOrEmpty(decision.code) ? FuelingCodes.RuleRejected : decision.code;
                string body = decision.reasons.Count > 0 ? string.Join("；", decision.reasons) : decision.message;
                reasons.Add($"[规则 {rule.Id}] {(string.IsNullOrWhiteSpace(body) ? "加注条件不满足。" : body)}");
            }
            if (reasons.Count > 0) return FuelingRuleDecision.Reject(code, string.Join("；", reasons));
            return FuelingRuleDecision.Allow($"加注规则通过（{rules.Count} 条）。");
        }

        /// <summary>
        /// 收集推荐加注量（只读、不修改账本；基础玩法绝不自动应用）。
        /// 每个提供者拿到的是储罐副本快照，异常隔离到 notes。
        /// </summary>
        public static List<FuelRecommendation> CollectRecommendations(FuelCraftRecord? record, FuelRecommendationContext? context,
            List<string>? notes = null)
        {
            var result = new List<FuelRecommendation>();
            IReadOnlyList<IRecommendedFuelProvider> providers = CraftFuelingRegistry.RecommendedFuelProviders;
            if (providers.Count == 0) return result;
            FuelSummary summary = Summarize(record);
            foreach (IRecommendedFuelProvider provider in providers)
            {
                var snapshot = new FuelRecommendationContext
                {
                    craftId = context?.craftId ?? record?.craftId ?? -1,
                    craftKind = context?.craftKind ?? CraftKind.Ship,
                    hasMap = context?.hasMap ?? false,
                    craftCapabilities = context?.craftCapabilities ?? CraftCapabilities.None,
                    totalActualKg = summary.totalActualKg,
                    totalCapacityKg = summary.totalCapacityKg,
                    missionId = context?.missionId ?? "",
                    targetOrbit = context?.targetOrbit ?? "",
                    notes = context?.notes ?? ""
                };
                foreach (FuelTankRecord tank in summary.tanks) snapshot.tanks.Add(tank.Clone());
                FuelRecommendation? recommendation;
                try { recommendation = provider.Recommend(snapshot); }
                catch (Exception e)
                {
                    notes?.Add($"推荐加注量提供者 `{provider.Id}` 异常，已隔离：{e.Message}");
                    continue;
                }
                if (recommendation == null) continue;
                if (string.IsNullOrEmpty(recommendation.providerId)) recommendation.providerId = provider.Id;
                if (!IsValidNumber(recommendation.totalKg) || recommendation.totalKg < 0f)
                {
                    notes?.Add($"推荐加注量提供者 `{provider.Id}` 返回了无效总量 {recommendation.totalKg}，已忽略。");
                    continue;
                }
                result.Add(recommendation);
            }
            return result;
        }

        internal static void FillTotals(FuelingResult result, FuelSummary summary)
        {
            result.totalActualKg = summary.totalActualKg;
            result.totalCapacityKg = summary.totalCapacityKg;
            result.totalTargetKg = summary.totalTargetKg;
        }
    }
}
