using System;
using System.Collections.Generic;
using NFexp.Research;

namespace NFexp.Testing
{
    /// <summary>试车项目类型（A1 化学热试车 / A7 电推进试车）。</summary>
    public enum EngineTestProjectKind
    {
        Chemical = 0,
        Electric = 1
    }

    /// <summary>一次试车的结果（None 仅用于“未定/清空”；事故三种均不结算）。</summary>
    public enum EngineTestOutcome
    {
        None = 0,
        Success = 1,
        Fire = 2,
        Explosion = 3,
        Detach = 4
    }

    /// <summary>台体阶段：Idle 未选项目；Preparing 已选项目、等待/正在装料与试车（未点火）；Burning 已点火、材料已扣、批次已分配。</summary>
    public enum EngineStandPhase
    {
        Idle = 0,
        Preparing = 1,
        Burning = 2
    }

    public enum EngineTestMaterialKind
    {
        Chemfuel = 0,
        Steel = 1,
        Components = 2
    }

    /// <summary>试车开始/继续/配置的阻塞原因（纯核判据；运行时映射为本地化文本）。</summary>
    public enum EngineStandBlocker
    {
        None = 0,
        NoProject,
        InvalidConfig,
        InvalidMultiplier,
        InvalidState,
        ResearchLocked,
        MissingFuel,
        MissingSteel,
        MissingComponents,
        InventoryUnavailable,
        StockNotEmpty,
        RuleMissing,
        NoProgram,
        NotWorking
    }

    public enum EngineStandWorkStatus
    {
        Blocked = 0,
        InProgress = 1,
        Success = 2,
        Accident = 3,
        CompletionRejected = 4
    }

    /// <summary>一次试车项目的固定配方（A1/A7）。唯一数值来源；倍率只线性改化合燃料与数据奖励，不改钢铁/零部件/工作量。</summary>
    public sealed class EngineTestRecipe
    {
        public EngineTestProjectKind kind { get; }
        public string testKind { get; }
        public string activityDefName { get; }
        public string opensResearch { get; }
        public int baseFuelUnits { get; }
        public float workRequired { get; }
        public int steelRequired { get; }
        public int componentsRequired { get; }

        public EngineTestRecipe(EngineTestProjectKind kind, string testKind, string activityDefName, string opensResearch,
            int baseFuelUnits, float workRequired, int steelRequired, int componentsRequired)
        {
            this.kind = kind;
            this.testKind = testKind;
            this.activityDefName = activityDefName;
            this.opensResearch = opensResearch;
            this.baseFuelUnits = baseFuelUnits;
            this.workRequired = workRequired;
            this.steelRequired = steelRequired;
            this.componentsRequired = componentsRequired;
        }
    }

    /// <summary>试车台可配置参数（从 CompProperties_EngineStand 拷贝；纯核不读 XML）。</summary>
    public sealed class EngineStandConfig
    {
        public List<float> allowedMultipliers = new List<float> { 0.5f, 1f, 1.5f, 2f };
        public float defaultMultiplier = 1f;
        public float workPerSecond = 5f;
        public float fireChance = 0.05f;
        public float explosionChance = 0.02f;
        public float detachChance = 0.01f;
        public float riskExponent = 1f;
        public float maxAccidentChance = 0.9f;
        public int wreckSteelChemical = 6;
        public int wreckSteelElectric = 8;

        public static EngineStandConfig Default() => new EngineStandConfig();
    }

    public readonly struct EngineStandCost
    {
        public readonly int fuelUnits;
        public readonly int steel;
        public readonly int components;
        public readonly float work;

        public EngineStandCost(int fuelUnits, int steel, int components, float work)
        {
            this.fuelUnits = fuelUnits;
            this.steel = steel;
            this.components = components;
            this.work = work;
        }

        public int TotalItems => fuelUnits + steel + components;
    }

    public sealed class EngineStandRisk
    {
        public double fireChance;
        public double explosionChance;
        public double detachChance;
        public double totalChance;

        public override string ToString()
            => $"火灾 {fireChance:P2} / 爆炸 {explosionChance:P2} / 脱落 {detachChance:P2}";
    }

    public readonly struct EngineStandMaterialAmount
    {
        public readonly EngineTestMaterialKind kind;
        public readonly int amount;

        public EngineStandMaterialAmount(EngineTestMaterialKind kind, int amount)
        {
            this.kind = kind;
            this.amount = amount;
        }
    }

    /// <summary>
    /// 试车台材料库存抽象：运行期由 CompEngineStand 的 ThingOwner 容器实现；纯核测试用内存实现。
    /// TryConsume 必须“全成或全不成”（原子），避免点火中途只剩半份材料被扣掉。
    /// </summary>
    public interface IEngineStandInventory
    {
        int Count(EngineTestMaterialKind kind);
        bool TryConsume(IReadOnlyList<EngineStandMaterialAmount> amounts);
    }

    public sealed class EngineStandCheck
    {
        public EngineStandBlocker blocker;
        public int required;
        public int have;
        public string detail = "";

        public bool Ok => blocker == EngineStandBlocker.None;
    }

    public sealed class EngineStandWorkUpdate
    {
        public EngineStandWorkStatus status;
        public EngineStandBlocker blocker;
        public bool ignitedNow;
        public int batchSerial;
        public EngineTestProjectKind projectKind;
        public double multiplier = 1.0;
        public double workDone;
        public float workRequired;
        public EngineTestOutcome outcome = EngineTestOutcome.None;
        public int wreckSteel;
    }

    public sealed class EngineStandCancelInfo
    {
        public bool wasBurning;
        public EngineStandPhase previousPhase;
        public int previousBatchSerial;
        public EngineTestOutcome previousPlannedOutcome;
    }

    /// <summary>
    /// 试车台规则表与纯函数（A1/A7 配料、倍率消耗、风险、奖励、事件构造）。无 Verse/Unity 依赖。
    /// 数值口径：A1 200 燃料 / 7500 工作 / 20 钢铁 / 1 零部件；A7 200 / 10000 / 25 / 1。
    /// 倍率只线性影响化合燃料（按整单位向上取整，防止少收）与数据奖励（base × 0.65^(n−1) × 倍率）；
    /// 钢铁、工业零部件、工作量不随倍率变化；事故风险随倍率升高（base × 倍率^riskExponent）。
    /// </summary>
    public static class EngineStandRules
    {
        public const string SourceKind = "engine-test";
        public const string OccurrenceId = "engine-test";
        public const string FuelDefName = "Chemfuel";
        public const string SteelDefName = "Steel";
        public const string ComponentsDefName = "ComponentIndustrial";

        private static readonly EngineTestRecipe ChemicalRecipe = new EngineTestRecipe(
            EngineTestProjectKind.Chemical,
            AerospaceConstants.TestKindChemical,
            AerospaceConstants.ActivityChemicalEngineTest,
            AerospaceConstants.ResearchRocketPropulsion,
            200, 7500f, 20, 1);

        private static readonly EngineTestRecipe ElectricRecipe = new EngineTestRecipe(
            EngineTestProjectKind.Electric,
            AerospaceConstants.TestKindElectric,
            AerospaceConstants.ActivityElectricPropulsionTest,
            AerospaceConstants.ResearchCommsNavigation,
            200, 10000f, 25, 1);

        public static readonly IReadOnlyList<EngineTestProjectKind> Projects =
            new[] { EngineTestProjectKind.Chemical, EngineTestProjectKind.Electric };

        public static EngineTestRecipe Recipe(EngineTestProjectKind kind)
        {
            switch (kind)
            {
                case EngineTestProjectKind.Chemical: return ChemicalRecipe;
                case EngineTestProjectKind.Electric: return ElectricRecipe;
                default: throw new ArgumentOutOfRangeException(nameof(kind), "未知试车项目类型：" + kind);
            }
        }

        public static string ActivityDefName(EngineTestProjectKind kind) => Recipe(kind).activityDefName;
        public static string OpensResearch(EngineTestProjectKind kind) => Recipe(kind).opensResearch;
        public static string TestKind(EngineTestProjectKind kind) => Recipe(kind).testKind;

        public static string MaterialDefName(EngineTestMaterialKind kind)
        {
            switch (kind)
            {
                case EngineTestMaterialKind.Chemfuel: return FuelDefName;
                case EngineTestMaterialKind.Steel: return SteelDefName;
                case EngineTestMaterialKind.Components: return ComponentsDefName;
                default: throw new ArgumentOutOfRangeException(nameof(kind), "未知试车材料种类：" + kind);
            }
        }

        public static bool IsValidProject(EngineTestProjectKind kind)
            => kind == EngineTestProjectKind.Chemical || kind == EngineTestProjectKind.Electric;

        public static bool IsValidOutcome(EngineTestOutcome outcome)
            => outcome == EngineTestOutcome.None || outcome == EngineTestOutcome.Success
               || outcome == EngineTestOutcome.Fire || outcome == EngineTestOutcome.Explosion
               || outcome == EngineTestOutcome.Detach;

        /// <summary>某项目在给定装药倍率下的消耗。燃料向上取整（整单位），其余不变。</summary>
        public static EngineStandCost Cost(EngineTestProjectKind kind, double multiplier)
        {
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(multiplier), "装药倍率必须为有限正数。");
            EngineTestRecipe recipe = Recipe(kind);
            int fuel = (int)Math.Ceiling(recipe.baseFuelUnits * multiplier - 1e-9);
            if (fuel < 1) fuel = 1;
            return new EngineStandCost(fuel, recipe.steelRequired, recipe.componentsRequired, recipe.workRequired);
        }

        /// <summary>预计数据奖励 = base × 0.65^(priorCount) × 倍率（无下限、不取整）。</summary>
        public static double ExpectedData(double baseData, int priorCount, double multiplier)
        {
            if (double.IsNaN(baseData) || double.IsInfinity(baseData) || baseData < 0.0)
                throw new ArgumentOutOfRangeException(nameof(baseData), "基础数据必须为有限非负数。");
            if (priorCount < 0) throw new ArgumentOutOfRangeException(nameof(priorCount), "既往成功次数不能为负。");
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(multiplier), "装药倍率必须为有限正数。");
            return baseData * ActivityLedgerCore.DecayFor(priorCount) * multiplier;
        }

        private static bool IsChance(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f && value <= 1f;

        /// <summary>配置自检；空串 = 有效。显式失败，不用默认值掩盖坏配置。</summary>
        public static string ConfigError(EngineStandConfig? config)
        {
            if (config == null) return "试车台配置为空。";
            if (config.allowedMultipliers == null || config.allowedMultipliers.Count == 0)
                return "未配置允许的装药倍率（allowedMultipliers）。";
            for (int i = 0; i < config.allowedMultipliers.Count; i++)
            {
                float m = config.allowedMultipliers[i];
                if (float.IsNaN(m) || float.IsInfinity(m) || m <= 0f)
                    return "允许的装药倍率必须为有限正数；第 " + i + " 项为 " + m + "。";
            }
            if (float.IsNaN(config.workPerSecond) || float.IsInfinity(config.workPerSecond) || config.workPerSecond <= 0f)
                return "workPerSecond 必须为有限正数。";
            if (!IsChance(config.fireChance)) return "fireChance 必须为 [0,1] 内的有限数。";
            if (!IsChance(config.explosionChance)) return "explosionChance 必须为 [0,1] 内的有限数。";
            if (!IsChance(config.detachChance)) return "detachChance 必须为 [0,1] 内的有限数。";
            if (float.IsNaN(config.riskExponent) || float.IsInfinity(config.riskExponent) || config.riskExponent < 0f)
                return "riskExponent 必须为有限非负数。";
            if (float.IsNaN(config.maxAccidentChance) || float.IsInfinity(config.maxAccidentChance)
                || config.maxAccidentChance <= 0f || config.maxAccidentChance > 1f)
                return "maxAccidentChance 必须在 (0,1] 内。";
            if (config.wreckSteelChemical < 0 || config.wreckSteelElectric < 0)
                return "残骸钢铁数不能为负。";
            return "";
        }

        public static bool IsAllowedMultiplier(EngineStandConfig config, double multiplier)
        {
            if (config?.allowedMultipliers == null) return false;
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier <= 0.0) return false;
            for (int i = 0; i < config.allowedMultipliers.Count; i++)
            {
                float allowed = config.allowedMultipliers[i];
                if (float.IsNaN(allowed) || float.IsInfinity(allowed) || allowed <= 0f) continue;
                if (Math.Abs(allowed - multiplier) <= 1e-6) return true;
            }
            return false;
        }

        public static double DefaultMultiplier(EngineStandConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (IsAllowedMultiplier(config, config.defaultMultiplier)) return config.defaultMultiplier;
            if (config.allowedMultipliers != null)
                for (int i = 0; i < config.allowedMultipliers.Count; i++)
                {
                    float m = config.allowedMultipliers[i];
                    if (!float.IsNaN(m) && !float.IsInfinity(m) && m > 0f) return m;
                }
            return config.defaultMultiplier;
        }

        /// <summary>按装药倍率计算事故概率：base × 倍率^riskExponent，总事故率不超过 maxAccidentChance。</summary>
        public static EngineStandRisk Risk(EngineStandConfig config, double multiplier)
        {
            string error = ConfigError(config);
            if (!string.IsNullOrEmpty(error)) throw new ArgumentException(error, nameof(config));
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(multiplier), "装药倍率必须为有限正数。");
            double scale = Math.Pow(multiplier, (double)config.riskExponent);
            double fire = Math.Max(0.0, (double)config.fireChance) * scale;
            double explosion = Math.Max(0.0, (double)config.explosionChance) * scale;
            double detach = Math.Max(0.0, (double)config.detachChance) * scale;
            double total = fire + explosion + detach;
            double max = (double)config.maxAccidentChance;
            if (total > max && total > 0.0)
            {
                double k = max / total;
                fire *= k;
                explosion *= k;
                detach *= k;
                total = max;
            }
            return new EngineStandRisk
            {
                fireChance = fire,
                explosionChance = explosion,
                detachChance = detach,
                totalChance = total
            };
        }

        /// <summary>用 [0,1) 的 roll 掷出结果；roll &lt; 累计概率依次为火灾/爆炸/脱落，否则成功。</summary>
        public static EngineTestOutcome RollOutcome(EngineStandRisk risk, double roll)
        {
            if (risk == null) throw new ArgumentNullException(nameof(risk));
            if (double.IsNaN(roll) || double.IsInfinity(roll) || roll < 0.0 || roll >= 1.0)
                throw new ArgumentOutOfRangeException(nameof(roll), "事故判定 roll 必须在 [0,1) 内。");
            if (roll < risk.fireChance) return EngineTestOutcome.Fire;
            if (roll < risk.fireChance + risk.explosionChance) return EngineTestOutcome.Explosion;
            if (roll < risk.totalChance) return EngineTestOutcome.Detach;
            return EngineTestOutcome.Success;
        }

        /// <summary>发动机脱落时可在台体附近拆出的钢渣/钢铁量（少量；不可能是全额退还）。</summary>
        public static int WreckSteel(EngineStandConfig config, EngineTestProjectKind kind)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            switch (kind)
            {
                case EngineTestProjectKind.Chemical: return Math.Max(0, config.wreckSteelChemical);
                case EngineTestProjectKind.Electric: return Math.Max(0, config.wreckSteelElectric);
                default: throw new ArgumentOutOfRangeException(nameof(kind), "未知试车项目类型：" + kind);
            }
        }

        /// <summary>成功试车的唯一结算事件（sourceKind=engine-test, sourceInstanceId=stand:+批次号, occurrenceId=engine-test）。</summary>
        public static AerospaceEvent BuildSuccessEvent(EngineTestProjectKind kind, int batchSerial, double multiplier,
            int relatedThingId, double gameTick = 0.0, string note = "")
        {
            if (batchSerial <= 0) throw new ArgumentOutOfRangeException(nameof(batchSerial), "试车批次号必须为正整数。");
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(multiplier), "装药倍率必须为有限正数。");
            EngineTestRecipe recipe = Recipe(kind);
            return new AerospaceEvent
            {
                sourceKind = SourceKind,
                sourceInstanceId = "stand:" + batchSerial,
                occurrenceId = OccurrenceId,
                eventType = AerospaceConstants.EventEngineTestComplete,
                missionKind = AerospaceConstants.MissionEngineTest,
                testKind = recipe.testKind,
                success = true,
                payloadDefNames = new List<string>(),
                multiplier = multiplier,
                debug = false,
                relatedId = relatedThingId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                note = note ?? "",
                gameTick = gameTick
            };
        }
    }

    /// <summary>
    /// 试车台纯核状态机：选项目/倍率、配料核对、点火扣料（分配批次号）、工作推进、完成掷结果、
    /// 成功/事故/研究关闭/取消的终态处理。只做状态与判定；实际物品容器、Job、地图特效、账本 Submit 在运行时层。
    /// 关键纪律：
    /// · 点火前不扣料；点火时一次性扣清（燃料/钢铁/零部件），分配批次号，之后不得重复扣料/退已耗物料；
    /// · 点火前取消：材料留在库存，由运行时放回地面；点火后取消：已耗不退，只退尚未用的余料；
    /// · 成功时再核对活动开放；未开放不结算、不给数据、不占次数（材料已耗）；
    /// · 事故（火灾/爆炸/脱落）不结算、不占次数；脱落可拆少量钢渣（WreckSteel）；
    /// · 强制下一次结果是一次性内存开关：使用时清除；取消/读档/离岗时由运行时清除未使用强制；
    /// · 批次号只在点火时通过 allocateBatchSerial 分配，不使用 tick/随机数/界面次数。
    /// </summary>
    public sealed class EngineStandCore
    {
        public EngineStandConfig config;
        public bool oneShot;
        public EngineStandPhase phase = EngineStandPhase.Idle;
        public EngineTestProjectKind projectKind = EngineTestProjectKind.Chemical;
        public double multiplier = 1.0;
        public int orderVersion;
        public double workDone;
        public float workRequired;
        public int batchSerial;
        public EngineTestOutcome plannedOutcome = EngineTestOutcome.None;
        public EngineTestOutcome forcedOutcome = EngineTestOutcome.None;
        public EngineTestOutcome lastOutcome = EngineTestOutcome.None;
        public EngineStandBlocker lastBlocker = EngineStandBlocker.None;
        public int lastBatchSerial;
        public double lastMultiplier = 1.0;
        public int lastConsumedFuel;
        public int lastConsumedSteel;
        public int lastConsumedComponents;

        public EngineStandCore(EngineStandConfig config)
        {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            multiplier = EngineStandRules.DefaultMultiplier(config);
        }

        public bool HasProject => phase != EngineStandPhase.Idle;
        public bool IsBurning => phase == EngineStandPhase.Burning;
        public EngineTestRecipe Recipe => EngineStandRules.Recipe(projectKind);

        public double Progress01
            => phase == EngineStandPhase.Burning && workRequired > 1e-4f
                ? Math.Clamp(workDone / workRequired, 0.0, 1.0)
                : 0.0;

        public bool IsOpenOrder(int version)
            => version == orderVersion && phase != EngineStandPhase.Idle;

        public static int NextOrderVersion(int current)
        {
            int next = current + 1;
            if (next <= 0) next = 1;
            return next;
        }

        /// <summary>切换项目（Idle→Preparing，或 Preparing 内换成另一项目）。已装料且换项目时拒绝（先取消并取回材料）。</summary>
        public bool SelectProject(EngineTestProjectKind kind, IEngineStandInventory inventory, out EngineStandBlocker blocker)
        {
            blocker = EngineStandBlocker.None;
            if (!EngineStandRules.IsValidProject(kind))
            {
                blocker = EngineStandBlocker.InvalidState;
                return false;
            }
            if (phase == EngineStandPhase.Burning)
            {
                blocker = EngineStandBlocker.InvalidState;
                return false;
            }
            if (inventory == null)
            {
                blocker = EngineStandBlocker.InventoryUnavailable;
                return false;
            }
            if (phase == EngineStandPhase.Preparing && projectKind != kind && TotalStock(inventory) > 0)
            {
                blocker = EngineStandBlocker.StockNotEmpty;
                return false;
            }
            if (!EngineStandRules.IsAllowedMultiplier(config, multiplier))
                multiplier = EngineStandRules.DefaultMultiplier(config);
            projectKind = kind;
            phase = EngineStandPhase.Preparing;
            workRequired = EngineStandRules.Recipe(kind).workRequired;
            workDone = 0.0;
            batchSerial = 0;
            plannedOutcome = EngineTestOutcome.None;
            lastOutcome = EngineTestOutcome.None;
            lastBlocker = EngineStandBlocker.None;
            orderVersion = NextOrderVersion(orderVersion);
            return true;
        }

        /// <summary>切换装药倍率（只允许配置档位；点火后不可改）。</summary>
        public bool SetMultiplier(double value, out EngineStandBlocker blocker)
        {
            blocker = EngineStandBlocker.None;
            string error = EngineStandRules.ConfigError(config);
            if (!string.IsNullOrEmpty(error))
            {
                blocker = EngineStandBlocker.InvalidConfig;
                return false;
            }
            if (!EngineStandRules.IsAllowedMultiplier(config, value))
            {
                blocker = EngineStandBlocker.InvalidMultiplier;
                return false;
            }
            if (phase == EngineStandPhase.Burning)
            {
                blocker = EngineStandBlocker.InvalidState;
                return false;
            }
            if (Math.Abs(multiplier - value) <= 1e-9) return true;
            multiplier = value;
            orderVersion = NextOrderVersion(orderVersion);
            return true;
        }

        /// <summary>强制下一次结果（None 清除）。只设置一次性开关；真正生效/清除在完成结算或取消/离岗/读档时。</summary>
        public bool ForceOutcome(EngineTestOutcome outcome)
        {
            if (!EngineStandRules.IsValidOutcome(outcome)) return false;
            forcedOutcome = outcome;
            return true;
        }

        public void ClearForcedOutcome() => forcedOutcome = EngineTestOutcome.None;

        public static int TotalStock(IEngineStandInventory inventory)
        {
            if (inventory == null) return 0;
            return inventory.Count(EngineTestMaterialKind.Chemfuel)
                   + inventory.Count(EngineTestMaterialKind.Steel)
                   + inventory.Count(EngineTestMaterialKind.Components);
        }

        /// <summary>开始/继续试车的核对：项目、配置、倍率、研究开放（仅未点火时）、材料齐备（仅未点火时）。</summary>
        public EngineStandCheck Check(IEngineStandInventory inventory, bool activityOpen)
        {
            var check = new EngineStandCheck();
            if (phase == EngineStandPhase.Idle)
            {
                check.blocker = EngineStandBlocker.NoProject;
                return check;
            }
            string error = EngineStandRules.ConfigError(config);
            if (!string.IsNullOrEmpty(error))
            {
                check.blocker = EngineStandBlocker.InvalidConfig;
                check.detail = error;
                return check;
            }
            if (!EngineStandRules.IsAllowedMultiplier(config, multiplier))
            {
                check.blocker = EngineStandBlocker.InvalidMultiplier;
                return check;
            }
            if (phase == EngineStandPhase.Preparing && !activityOpen)
            {
                check.blocker = EngineStandBlocker.ResearchLocked;
                check.detail = Recipe.opensResearch;
                return check;
            }
            if (inventory == null)
            {
                check.blocker = EngineStandBlocker.InventoryUnavailable;
                return check;
            }
            if (phase == EngineStandPhase.Burning)
            {
                check.blocker = EngineStandBlocker.None;
                return check;
            }

            EngineTestRecipe recipe = Recipe;
            EngineStandCost cost = EngineStandRules.Cost(projectKind, multiplier);
            check.required = cost.fuelUnits;
            check.have = inventory.Count(EngineTestMaterialKind.Chemfuel);
            if (check.have < check.required)
            {
                check.blocker = EngineStandBlocker.MissingFuel;
                return check;
            }
            check.required = cost.steel;
            check.have = inventory.Count(EngineTestMaterialKind.Steel);
            if (check.have < check.required)
            {
                check.blocker = EngineStandBlocker.MissingSteel;
                return check;
            }
            check.required = cost.components;
            check.have = inventory.Count(EngineTestMaterialKind.Components);
            if (check.have < check.required)
            {
                check.blocker = EngineStandBlocker.MissingComponents;
                return check;
            }
            check.required = 0;
            check.have = 0;
            check.blocker = EngineStandBlocker.None;
            return check;
        }

        /// <summary>
        /// 点火：核对通过后一次性扣除当前倍率所需燃料/钢铁/零部件，分配并记录批次号，掷出预定结果。
        /// 只允许 Preparing → Burning；失败不改变状态、不扣料、不分配批次号。
        /// </summary>
        public EngineStandBlocker Ignite(IEngineStandInventory inventory, bool activityOpen, int allocatedBatchSerial, double roll)
        {
            if (phase != EngineStandPhase.Preparing) return EngineStandBlocker.InvalidState;
            if (allocatedBatchSerial <= 0)
                throw new ArgumentOutOfRangeException(nameof(allocatedBatchSerial), "试车批次号必须为正整数。");
            if (double.IsNaN(roll) || double.IsInfinity(roll) || roll < 0.0 || roll >= 1.0)
                throw new ArgumentOutOfRangeException(nameof(roll), "事故判定 roll 必须在 [0,1) 内。");
            EngineStandCheck check = Check(inventory, activityOpen);
            if (!check.Ok) return check.blocker;

            EngineStandCost cost = EngineStandRules.Cost(projectKind, multiplier);
            var amounts = new List<EngineStandMaterialAmount>(3);
            if (cost.fuelUnits > 0) amounts.Add(new EngineStandMaterialAmount(EngineTestMaterialKind.Chemfuel, cost.fuelUnits));
            if (cost.steel > 0) amounts.Add(new EngineStandMaterialAmount(EngineTestMaterialKind.Steel, cost.steel));
            if (cost.components > 0) amounts.Add(new EngineStandMaterialAmount(EngineTestMaterialKind.Components, cost.components));
            if (!inventory!.TryConsume(amounts))
            {
                EngineStandCheck again = Check(inventory, activityOpen);
                return again.Ok ? EngineStandBlocker.InventoryUnavailable : again.blocker;
            }

            EngineStandRisk risk = EngineStandRules.Risk(config, multiplier);
            phase = EngineStandPhase.Burning;
            batchSerial = allocatedBatchSerial;
            workDone = 0.0;
            workRequired = cost.work;
            lastMultiplier = multiplier;
            lastBatchSerial = allocatedBatchSerial;
            lastConsumedFuel = cost.fuelUnits;
            lastConsumedSteel = cost.steel;
            lastConsumedComponents = cost.components;
            lastOutcome = EngineTestOutcome.None;
            lastBlocker = EngineStandBlocker.None;
            plannedOutcome = EngineStandRules.RollOutcome(risk, roll);
            return EngineStandBlocker.None;
        }

        /// <summary>
        /// 推进一个工作步：未点火则先点火（扣料/分配批次号/掷结果），再累加工作量；
        /// 完工时按强制结果（若有，一次性）或预定结果结算。成功/事故/研究关闭后回到 Preparing（保留项目与倍率，等待下一次装料）。
        /// </summary>
        public EngineStandWorkUpdate ApplyWork(IEngineStandInventory inventory, bool activityOpen, Func<int> allocateBatchSerial,
            double deltaWork, double roll)
        {
            if (allocateBatchSerial == null) throw new ArgumentNullException(nameof(allocateBatchSerial));
            if (double.IsNaN(deltaWork) || double.IsInfinity(deltaWork) || deltaWork <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(deltaWork), "工作推进量必须为有限正数。");
            if (double.IsNaN(roll) || double.IsInfinity(roll) || roll < 0.0 || roll >= 1.0)
                throw new ArgumentOutOfRangeException(nameof(roll), "事故判定 roll 必须在 [0,1) 内。");

            var update = new EngineStandWorkUpdate
            {
                projectKind = projectKind,
                multiplier = multiplier,
                batchSerial = batchSerial,
                workRequired = workRequired,
                workDone = workDone
            };

            if (phase == EngineStandPhase.Idle)
            {
                update.status = EngineStandWorkStatus.Blocked;
                update.blocker = EngineStandBlocker.NoProject;
                return update;
            }

            if (phase == EngineStandPhase.Preparing)
            {
                EngineStandCheck check = Check(inventory, activityOpen);
                if (!check.Ok)
                {
                    update.status = EngineStandWorkStatus.Blocked;
                    update.blocker = check.blocker;
                    return update;
                }
                int serial = allocateBatchSerial();
                EngineStandBlocker ignited = Ignite(inventory, activityOpen, serial, roll);
                if (ignited != EngineStandBlocker.None)
                {
                    update.status = EngineStandWorkStatus.Blocked;
                    update.blocker = ignited;
                    return update;
                }
                update.ignitedNow = true;
                update.batchSerial = batchSerial;
                update.multiplier = lastMultiplier;
                update.workRequired = workRequired;
                update.workDone = workDone;
            }

            if (phase != EngineStandPhase.Burning)
            {
                update.status = EngineStandWorkStatus.Blocked;
                update.blocker = EngineStandBlocker.InvalidState;
                return update;
            }

            update.batchSerial = batchSerial;
            update.multiplier = lastMultiplier;
            update.workRequired = workRequired;

            double next = Math.Min(workRequired, workDone + deltaWork);
            if (workRequired - next > 1e-9)
            {
                workDone = next;
                update.workDone = workDone;
                update.status = EngineStandWorkStatus.InProgress;
                return update;
            }

            workDone = workRequired;
            update.workDone = workDone;

            // ── 完工结算（纯核只决定结果；Submit/地图特效由运行时执行）──
            EngineTestOutcome outcome = forcedOutcome != EngineTestOutcome.None ? forcedOutcome : plannedOutcome;
            forcedOutcome = EngineTestOutcome.None;
            int settledBatch = batchSerial;
            double settledMultiplier = lastMultiplier;

            // 单次订单在结算时关闭，连续模式才向搬运工作发出新一批需求。
            phase = oneShot ? EngineStandPhase.Idle : EngineStandPhase.Preparing;
            workDone = 0.0;
            workRequired = Recipe.workRequired;
            batchSerial = 0;
            plannedOutcome = EngineTestOutcome.None;
            orderVersion = NextOrderVersion(orderVersion);

            update.batchSerial = settledBatch;
            update.multiplier = settledMultiplier;
            update.projectKind = projectKind;

            if (outcome == EngineTestOutcome.Success && !activityOpen)
            {
                lastOutcome = EngineTestOutcome.None;
                lastBlocker = EngineStandBlocker.ResearchLocked;
                update.status = EngineStandWorkStatus.CompletionRejected;
                update.blocker = EngineStandBlocker.ResearchLocked;
                update.outcome = EngineTestOutcome.None;
                return update;
            }

            lastOutcome = outcome;
            lastBatchSerial = settledBatch;
            lastBlocker = EngineStandBlocker.None;
            update.outcome = outcome;

            if (outcome == EngineTestOutcome.Success)
            {
                update.status = EngineStandWorkStatus.Success;
                return update;
            }

            update.status = EngineStandWorkStatus.Accident;
            update.wreckSteel = outcome == EngineTestOutcome.Detach ? EngineStandRules.WreckSteel(config, projectKind) : 0;
            return update;
        }

        /// <summary>取消试验：清空项目/进度/批次/强制开关；返回是否已点火（已点火的不退已耗物料；余料放回由运行时处理）。</summary>
        public EngineStandCancelInfo Cancel(IEngineStandInventory? inventory = null)
        {
            var info = new EngineStandCancelInfo
            {
                wasBurning = phase == EngineStandPhase.Burning,
                previousPhase = phase,
                previousBatchSerial = batchSerial,
                previousPlannedOutcome = plannedOutcome
            };
            bool hadState = phase != EngineStandPhase.Idle;
            forcedOutcome = EngineTestOutcome.None;
            plannedOutcome = EngineTestOutcome.None;
            batchSerial = 0;
            workDone = 0.0;
            workRequired = 0f;
            phase = EngineStandPhase.Idle;
            lastOutcome = EngineTestOutcome.None;
            lastBlocker = EngineStandBlocker.None;
            if (hadState) orderVersion = NextOrderVersion(orderVersion);
            return info;
        }
    }
}
