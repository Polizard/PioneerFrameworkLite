using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NFexp.Research;
using RimWorld;
using Verse;

namespace NFexp.Testing
{
    /// <summary>试车预览：实耗、预计奖励（base × 0.65^(priorCount) × 倍率）、风险、事故类型、残骸与阻塞原因。</summary>
    public sealed class EngineStandPreview
    {
        public EngineTestProjectKind projectKind;
        public string testKind = "";
        public string activityDefName = "";
        public string opensResearch = "";
        public double multiplier = 1.0;
        public bool allowedMultiplier;
        public bool hasProject;
        public EngineStandPhase phase;
        public float progress01;
        public int fuelRequired;
        public int steelRequired;
        public int componentsRequired;
        public int fuelHave;
        public int steelHave;
        public int componentsHave;
        public int fuelMissing;
        public int steelMissing;
        public int componentsMissing;
        public float workRequired;
        public double baseData;
        public int priorCount;
        public double decayFactor = 1.0;
        public double expectedData;
        public double fireChance;
        public double explosionChance;
        public double detachChance;
        public double totalAccidentChance;
        public int wreckSteel;
        public bool activityOpen;
        public bool programAvailable;
        public bool ruleAvailable;
        public string blockerDetail = "";
        public EngineStandBlocker blocker;
        public bool canStart;
        public EngineTestOutcome forcedOutcome;
    }

    /// <summary>试车台只读快照（调试菜单 20 / 只读检查用）。</summary>
    public sealed class EngineStandSnapshot
    {
        public int thingId;
        public string label = "";
        public int mapId = -1;
        public EngineStandPhase phase;
        public EngineTestProjectKind projectKind;
        public double multiplier;
        public bool hasProject;
        public bool isBurning;
        public int batchSerial;
        public int orderVersion;
        public double workDone;
        public float workRequired;
        public double progress01;
        public EngineTestOutcome plannedOutcome;
        public EngineTestOutcome forcedOutcome;
        public EngineTestOutcome lastOutcome;
        public EngineStandBlocker lastBlocker;
        public int lastBatchSerial;
        public double lastMultiplier;
        public int lastConsumedFuel;
        public int lastConsumedSteel;
        public int lastConsumedComponents;
        public bool lastSettlementAccepted;
        public double lastDataGain;
        public string lastSettlementSummary = "";
        public int pendingWreckSteel;
        public int fuelHave;
        public int steelHave;
        public int componentsHave;
        public int fuelRequired;
        public int steelRequired;
        public int componentsRequired;
        public int fuelMissing;
        public int steelMissing;
        public int componentsMissing;
        public bool hasStock;
    }

    /// <summary>
    /// 试车台 public 调试入口（菜单 20 接入；不依赖开发者模式本身，是否可用由菜单层按 Prefs.DevMode 控制）。
    /// 所有方法只做参数校验并调用 CompEngineStand 的 public 逻辑；不改 PFL；强制结果一次性，取消/离岗/读档清除。
    /// </summary>
    public static class EngineStandDebug
    {
        public static bool TryGetStand(Thing thing, out CompEngineStand stand, out string reason)
        {
            stand = null!;
            reason = "";
            if (thing == null)
            {
                reason = "NFexp_EngineTest_Debug_NotStandOrConsole".Translate().ToString();
                return false;
            }
            CompEngineStand? direct = thing.TryGetComp<CompEngineStand>();
            if (direct != null)
            {
                stand = direct;
                return true;
            }
            CompEngineTestConsole? console = thing.TryGetComp<CompEngineTestConsole>();
            if (console != null)
            {
                CompEngineStand? paired = console.FindPairedStandForDisplay();
                if (paired != null)
                {
                    stand = paired;
                    return true;
                }
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            reason = "NFexp_EngineTest_Debug_NotStandOrConsole".Translate().ToString();
            return false;
        }

        /// <summary>给控制台（或台体）找配对/附近的试车台；找不到返回 null 并给原因。</summary>
        public static CompEngineStand? FindStandNear(Thing console, out string reason)
        {
            reason = "";
            if (console == null)
            {
                reason = "NFexp_EngineTest_Debug_NotStandOrConsole".Translate().ToString();
                return null;
            }
            CompEngineStand? self = console.TryGetComp<CompEngineStand>();
            if (self != null) return self;
            CompEngineTestConsole? comp = console.TryGetComp<CompEngineTestConsole>();
            if (comp == null)
            {
                reason = "NFexp_EngineTest_Debug_NotStandOrConsole".Translate().ToString();
                return null;
            }
            CompEngineStand? stand = comp.FindPairedStandForDisplay();
            if (stand == null) reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
            return stand;
        }

        public static string DescribeBlocker(CompEngineStand stand, EngineStandBlocker blocker)
        {
            if (stand != null && blocker == EngineStandBlocker.InvalidConfig)
                return EngineStandText.BlockerText(blocker, EngineStandRules.ConfigError(stand.Config));
            if (stand != null && blocker == EngineStandBlocker.ResearchLocked)
                return EngineStandText.BlockerText(blocker, EngineStandRules.OpensResearch(stand.ProjectKind));
            return EngineStandText.BlockerText(blocker);
        }

        private static string AllowedText(EngineStandConfig config)
        {
            if (config?.allowedMultipliers == null || config.allowedMultipliers.Count == 0) return "—";
            var parts = new List<string>();
            for (int i = 0; i < config.allowedMultipliers.Count; i++)
                parts.Add(EngineStandText.Mul(config.allowedMultipliers[i]));
            return string.Join(" / ", parts);
        }

        public static bool SelectProject(CompEngineStand stand, EngineTestProjectKind kind, out string reason)
        {
            reason = "";
            if (stand == null)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            if (!stand.SelectProject(kind, out EngineStandBlocker blocker))
            {
                reason = DescribeBlocker(stand, blocker);
                return false;
            }
            return true;
        }

        public static bool SetMultiplier(CompEngineStand stand, double multiplier, out string reason)
        {
            reason = "";
            if (stand == null)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            if (!stand.SetMultiplier(multiplier, out EngineStandBlocker blocker))
            {
                reason = blocker == EngineStandBlocker.InvalidMultiplier
                    ? "NFexp_EngineTest_Debug_NotAllowedMultiplier".Translate(EngineStandText.Mul(multiplier), AllowedText(stand.Config)).ToString()
                    : DescribeBlocker(stand, blocker);
                return false;
            }
            return true;
        }

        public static bool ForceNextOutcome(CompEngineStand stand, EngineTestOutcome outcome, out string reason)
        {
            reason = "";
            if (stand == null)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            if (!stand.ForceNextOutcome(outcome, out reason)) return false;
            return true;
        }

        public static bool ForceNextOutcome(Thing anyStandOrConsole, EngineTestOutcome outcome, out string reason)
        {
            if (!TryGetStand(anyStandOrConsole, out CompEngineStand stand, out reason)) return false;
            return ForceNextOutcome(stand, outcome, out reason);
        }

        public static bool ClearForcedOutcome(CompEngineStand stand)
        {
            if (stand == null) return false;
            return stand.ClearForcedOutcome();
        }

        /// <summary>补齐当前项目/倍率还缺的材料（不超额添加）；已齐备或未选项目/已点火时明确拒绝。</summary>
        public static bool AddMissingMaterials(CompEngineStand stand, out string reason)
        {
            reason = "";
            if (stand == null)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            if (stand.Phase == EngineStandPhase.Idle)
            {
                reason = "NFexp_EngineTest_Block_NoProject".Translate().ToString();
                return false;
            }
            if (stand.Phase == EngineStandPhase.Burning)
            {
                reason = "NFexp_EngineTest_Block_InvalidState".Translate().ToString();
                return false;
            }
            string configError = EngineStandRules.ConfigError(stand.Config);
            if (!string.IsNullOrEmpty(configError))
            {
                reason = EngineStandText.BlockerText(EngineStandBlocker.InvalidConfig, configError);
                return false;
            }
            EngineStandCost cost = EngineStandRules.Cost(stand.ProjectKind, stand.Multiplier);
            var required = new Dictionary<EngineTestMaterialKind, int>
            {
                { EngineTestMaterialKind.Chemfuel, cost.fuelUnits },
                { EngineTestMaterialKind.Steel, cost.steel },
                { EngineTestMaterialKind.Components, cost.components }
            };
            bool addedAny = false;
            foreach (KeyValuePair<EngineTestMaterialKind, int> pair in required)
            {
                int have = stand.Inventory.Count(pair.Key);
                int missing = Math.Max(0, pair.Value - have);
                if (missing <= 0) continue;
                int added = stand.AddToStock(pair.Key, missing, out string addReason);
                if (added != missing)
                {
                    reason = string.IsNullOrEmpty(addReason)
                        ? "NFexp_EngineTest_Debug_MaterialAddFailed".Translate(EngineStandRules.MaterialDefName(pair.Key)).ToString()
                        : addReason;
                    return false;
                }
                addedAny = true;
            }
            if (!addedAny)
            {
                reason = "NFexp_EngineTest_Debug_AlreadyComplete".Translate().ToString();
                return false;
            }
            return true;
        }

        public static int AddMaterial(CompEngineStand stand, EngineTestMaterialKind kind, int units, out string reason)
        {
            if (stand == null)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return 0;
            }
            return stand.AddToStock(kind, units, out reason);
        }

        public static bool RemoveMaterial(CompEngineStand stand, EngineTestMaterialKind kind, int units, out string reason)
        {
            if (stand == null)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            return stand.RemoveFromStock(kind, units, out reason);
        }

        /// <summary>“少一份材料”：三种试车材料各移除 1 单位（有库存的才移除）；没有任何材料时明确拒绝。</summary>
        public static bool RemoveOneUnitOfEach(CompEngineStand stand, out string reason)
        {
            reason = "";
            if (stand == null)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            var kinds = new[]
            {
                EngineTestMaterialKind.Chemfuel, EngineTestMaterialKind.Steel, EngineTestMaterialKind.Components
            };
            int removed = 0;
            for (int i = 0; i < kinds.Length; i++)
            {
                if (stand.Inventory.Count(kinds[i]) <= 0) continue;
                if (!stand.RemoveFromStock(kinds[i], 1, out string r))
                {
                    reason = r;
                    return false;
                }
                removed++;
            }
            if (removed == 0)
            {
                reason = "NFexp_EngineTest_Debug_NothingToRemove".Translate().ToString();
                return false;
            }
            return true;
        }

        /// <summary>取消试车（点火前把库存放回地面；点火后只放回未用余料，已耗不退）；清强制开关。</summary>
        public static bool CancelTest(CompEngineStand stand, out string reason)
        {
            reason = "";
            if (stand == null)
            {
                reason = "NFexp_EngineTest_Block_StandNotFound".Translate().ToString();
                return false;
            }
            stand.CancelTest(out bool stockDropped, out string dropReason);
            reason = dropReason;
            return stockDropped || string.IsNullOrEmpty(dropReason);
        }

        /// <summary>预览：实耗、库存缺口、预计奖励、风险、残骸、阻塞原因。</summary>
        public static EngineStandPreview Preview(CompEngineStand stand) => Preview(stand, stand.ProjectKind, stand.Multiplier);

        public static EngineStandPreview Preview(CompEngineStand stand, EngineTestProjectKind kind, double multiplier)
        {
            if (stand == null) throw new ArgumentNullException(nameof(stand));
            EngineStandCore core = stand.Core;
            EngineStandConfig config = stand.Config;
            EngineStandPreview p = new EngineStandPreview();
            p.phase = core.phase;
            p.hasProject = core.HasProject;
            p.projectKind = kind;
            p.forcedOutcome = core.forcedOutcome;
            p.progress01 = (float)core.Progress01;

            double displayMultiplier = core.phase == EngineStandPhase.Burning ? core.lastMultiplier : multiplier;
            p.multiplier = displayMultiplier;
            p.allowedMultiplier = EngineStandRules.IsAllowedMultiplier(config, displayMultiplier);
            p.workRequired = EngineStandRules.Recipe(kind).workRequired;

            EngineTestRecipe recipe = EngineStandRules.Recipe(kind);
            p.testKind = recipe.testKind;
            p.activityDefName = recipe.activityDefName;
            p.opensResearch = recipe.opensResearch;

            string configError = EngineStandRules.ConfigError(config);
            if (string.IsNullOrEmpty(configError) && p.allowedMultiplier)
            {
                EngineStandCost cost = EngineStandRules.Cost(kind, displayMultiplier);
                p.fuelRequired = cost.fuelUnits;
                p.steelRequired = cost.steel;
                p.componentsRequired = cost.components;
                p.workRequired = cost.work;
                EngineStandRisk risk = EngineStandRules.Risk(config, displayMultiplier);
                p.fireChance = risk.fireChance;
                p.explosionChance = risk.explosionChance;
                p.detachChance = risk.detachChance;
                p.totalAccidentChance = risk.totalChance;
                p.wreckSteel = EngineStandRules.WreckSteel(config, kind);
            }

            p.fuelHave = stand.Inventory.Count(EngineTestMaterialKind.Chemfuel);
            p.steelHave = stand.Inventory.Count(EngineTestMaterialKind.Steel);
            p.componentsHave = stand.Inventory.Count(EngineTestMaterialKind.Components);
            p.fuelMissing = Math.Max(0, p.fuelRequired - p.fuelHave);
            p.steelMissing = Math.Max(0, p.steelRequired - p.steelHave);
            p.componentsMissing = Math.Max(0, p.componentsRequired - p.componentsHave);

            AerospaceProgram? program = AerospaceProgram.Instance;
            p.programAvailable = program != null;
            if (program != null)
            {
                p.activityOpen = program.IsActivityOpen(recipe.activityDefName);
                ActivityRule? rule = AerospaceProgram.RuleFor(recipe.activityDefName);
                p.ruleAvailable = rule != null;
                if (rule != null)
                {
                    p.baseData = rule.baseData;
                    p.priorCount = program.SuccessCount(recipe.activityDefName);
                    p.decayFactor = ActivityLedgerCore.DecayFor(p.priorCount);
                    if (p.allowedMultiplier)
                        p.expectedData = EngineStandRules.ExpectedData(rule.baseData, p.priorCount, displayMultiplier);
                }
            }

            EngineStandCheck check = stand.CheckStart();
            p.blocker = check.blocker;
            p.blockerDetail = check.detail;
            if (!string.IsNullOrEmpty(configError))
            {
                p.blocker = EngineStandBlocker.InvalidConfig;
                p.blockerDetail = configError;
            }
            else if (p.programAvailable && !p.ruleAvailable && p.blocker == EngineStandBlocker.ResearchLocked)
            {
                p.blocker = EngineStandBlocker.RuleMissing;
                p.blockerDetail = recipe.activityDefName;
            }
            p.canStart = check.Ok || (string.IsNullOrEmpty(configError) && p.ruleAvailable && p.blocker == EngineStandBlocker.None);
            if (p.blocker != EngineStandBlocker.None) p.canStart = false;
            return p;
        }

        public static string PhaseLabel(EngineStandPhase phase)
        {
            switch (phase)
            {
                case EngineStandPhase.Idle: return "NFexp_EngineTest_Phase_Idle".Translate().ToString();
                case EngineStandPhase.Preparing: return "NFexp_EngineTest_Phase_Preparing".Translate().ToString();
                case EngineStandPhase.Burning: return "NFexp_EngineTest_Phase_Burning".Translate().ToString();
                default: return phase.ToString();
            }
        }

        public static string PreviewText(CompEngineStand stand)
        {
            EngineStandPreview p = Preview(stand);
            var sb = new StringBuilder();
            sb.Append("NFexp_EngineTest_Preview_Header".Translate(EngineStandText.ProjectLabel(p.projectKind), EngineStandText.Mul(p.multiplier)));
            sb.Append("\n").Append("NFexp_EngineTest_Preview_State".Translate(PhaseLabel(p.phase)));
            sb.Append("\n").Append("NFexp_EngineTest_Preview_Cost".Translate(
                EngineStandText.MaterialLabel(EngineTestMaterialKind.Chemfuel), p.fuelRequired,
                EngineStandText.MaterialLabel(EngineTestMaterialKind.Steel), p.steelRequired,
                EngineStandText.MaterialLabel(EngineTestMaterialKind.Components), p.componentsRequired,
                EngineStandText.Num(p.workRequired)));
            sb.Append("\n").Append("NFexp_EngineTest_Preview_Stock".Translate(
                EngineStandText.MaterialLabel(EngineTestMaterialKind.Chemfuel), p.fuelHave,
                EngineStandText.MaterialLabel(EngineTestMaterialKind.Steel), p.steelHave,
                EngineStandText.MaterialLabel(EngineTestMaterialKind.Components), p.componentsHave));
            sb.Append("\n").Append("NFexp_EngineTest_Preview_Reward".Translate(
                EngineStandText.Num(p.expectedData), EngineStandText.Num(p.baseData),
                EngineStandText.Num(p.decayFactor), EngineStandText.Mul(p.multiplier), p.priorCount));
            sb.Append("\n").Append("NFexp_EngineTest_Preview_Risk".Translate(
                Pct(p.fireChance), Pct(p.explosionChance), Pct(p.detachChance), Pct(p.totalAccidentChance)));
            sb.Append("\n").Append("NFexp_EngineTest_Preview_Wreck".Translate(p.wreckSteel));
            if (p.forcedOutcome != EngineTestOutcome.None)
                sb.Append("\n").Append("NFexp_EngineTest_Preview_Forced".Translate(EngineStandText.OutcomeLabel(p.forcedOutcome)));
            if (p.canStart)
                sb.Append("\n").Append("NFexp_EngineTest_Preview_Ready".Translate());
            else
                sb.Append("\n").Append("NFexp_EngineTest_Preview_Blocked".Translate(
                    DescribeBlockerForPreview(stand, p)));
            return sb.ToString();
        }

        private static string DescribeBlockerForPreview(CompEngineStand stand, EngineStandPreview p)
        {
            if (p.blocker == EngineStandBlocker.InvalidConfig)
                return EngineStandText.BlockerText(p.blocker, p.blockerDetail);
            if (p.blocker == EngineStandBlocker.ResearchLocked)
                return EngineStandText.BlockerText(p.blocker, p.opensResearch);
            if (p.blocker == EngineStandBlocker.RuleMissing)
                return EngineStandText.BlockerText(p.blocker, p.activityDefName);
            int required = 0;
            int have = 0;
            switch (p.blocker)
            {
                case EngineStandBlocker.MissingFuel: required = p.fuelRequired; have = p.fuelHave; break;
                case EngineStandBlocker.MissingSteel: required = p.steelRequired; have = p.steelHave; break;
                case EngineStandBlocker.MissingComponents: required = p.componentsRequired; have = p.componentsHave; break;
            }
            return EngineStandText.BlockerText(p.blocker, p.blockerDetail, required, have);
        }

        private static string Pct(double chance)
            => (chance * 100.0).ToString("0.##", CultureInfo.InvariantCulture) + "%";

        /// <summary>只读快照（不改变任何状态）。</summary>
        public static EngineStandSnapshot Snapshot(CompEngineStand stand)
        {
            if (stand == null) throw new ArgumentNullException(nameof(stand));
            EngineStandCore core = stand.Core;
            var s = new EngineStandSnapshot
            {
                thingId = stand.parent?.thingIDNumber ?? -1,
                label = stand.parent?.LabelShort ?? "",
                mapId = stand.parent?.Map?.uniqueID ?? -1,
                phase = core.phase,
                projectKind = core.projectKind,
                multiplier = core.multiplier,
                hasProject = core.HasProject,
                isBurning = core.phase == EngineStandPhase.Burning,
                batchSerial = core.batchSerial,
                orderVersion = core.orderVersion,
                workDone = core.workDone,
                workRequired = core.workRequired,
                progress01 = core.Progress01,
                plannedOutcome = core.plannedOutcome,
                forcedOutcome = core.forcedOutcome,
                lastOutcome = core.lastOutcome,
                lastBlocker = core.lastBlocker,
                lastBatchSerial = core.lastBatchSerial,
                lastMultiplier = core.lastMultiplier,
                lastConsumedFuel = core.lastConsumedFuel,
                lastConsumedSteel = core.lastConsumedSteel,
                lastConsumedComponents = core.lastConsumedComponents,
                lastSettlementAccepted = stand.LastSettlementAccepted,
                lastDataGain = stand.LastDataGain,
                lastSettlementSummary = stand.LastSettlementSummary ?? "",
                pendingWreckSteel = stand.PendingWreckSteel,
                fuelHave = stand.Inventory.Count(EngineTestMaterialKind.Chemfuel),
                steelHave = stand.Inventory.Count(EngineTestMaterialKind.Steel),
                componentsHave = stand.Inventory.Count(EngineTestMaterialKind.Components),
                hasStock = stand.HasStock
            };
            string configError = EngineStandRules.ConfigError(stand.Config);
            if (string.IsNullOrEmpty(configError)
                && EngineStandRules.IsAllowedMultiplier(stand.Config, core.multiplier))
            {
                EngineStandCost cost = EngineStandRules.Cost(core.projectKind, core.multiplier);
                s.fuelRequired = cost.fuelUnits;
                s.steelRequired = cost.steel;
                s.componentsRequired = cost.components;
                s.fuelMissing = Math.Max(0, s.fuelRequired - s.fuelHave);
                s.steelMissing = Math.Max(0, s.steelRequired - s.steelHave);
                s.componentsMissing = Math.Max(0, s.componentsRequired - s.componentsHave);
            }
            return s;
        }
    }
}
