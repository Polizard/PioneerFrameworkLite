using static NFexp.UI.FlightDesk;
using System;
using System.Collections.Generic;
using System.Globalization;
using NFexp.Research;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Testing
{
    /// <summary>试车台配置（XML 字段名必须与 public 字段一致：allowedMultipliers / fireChance / explosionChance / detachChance 等）。</summary>
    public class CompProperties_EngineStand : CompProperties
    {
        /// <summary>允许的装药倍率档位（默认 0.5 / 1 / 1.5 / 2）。</summary>
        public List<float> allowedMultipliers = new List<float> { 0.5f, 1f, 1.5f, 2f };

        /// <summary>初始/默认装药倍率（须在 allowedMultipliers 内；否则阻塞直到玩家切换）。</summary>
        public float defaultMultiplier = 1f;

        /// <summary>试车工作速率（每秒推进的工时；研究员 ResearchSpeed 按比例乘入）。</summary>
        public float workPerSecond = 5f;

        /// <summary>1 倍装药时的事故基准概率；倍率升高时按 multiplier^riskExponent 放大。</summary>
        public float fireChance = 0.05f;
        public float explosionChance = 0.02f;
        public float detachChance = 0.01f;
        public float riskExponent = 1f;
        public float maxAccidentChance = 0.9f;

        /// <summary>发动机脱落残骸可拆出的钢铁（钢渣）量：化学 / 电推。</summary>
        public int wreckSteelChemical = 6;
        public int wreckSteelElectric = 8;

        /// <summary>点火/燃烧时喷焰/蒸汽/热光特效间隔（tick）。</summary>
        public int ignitionFxIntervalTicks = 12;

        /// <summary>火灾/爆炸事故的热影响半径与伤害（邻格灼伤可见）。</summary>
        public float fireEffectRadius = 2f;
        public float explosionEffectRadius = 3.2f;
        public int fireDamage = 8;
        public int explosionDamage = 18;
        public float accidentFireChance = 0.65f;

        public CompProperties_EngineStand()
        {
            compClass = typeof(CompEngineStand);
        }

        public EngineStandConfig ToConfig()
        {
            return new EngineStandConfig
            {
                allowedMultipliers = allowedMultipliers != null ? new List<float>(allowedMultipliers) : new List<float>(),
                defaultMultiplier = defaultMultiplier,
                workPerSecond = workPerSecond,
                fireChance = fireChance,
                explosionChance = explosionChance,
                detachChance = detachChance,
                riskExponent = riskExponent,
                maxAccidentChance = maxAccidentChance,
                wreckSteelChemical = wreckSteelChemical,
                wreckSteelElectric = wreckSteelElectric
            };
        }
    }

    /// <summary>
    /// 露天式发动机试车台（台体）：
    /// · 纯核 EngineStandCore 管项目/倍率/进度/批次/事故/强制结果；本 Comp 管真实物品容器（IThingHolder）、
    ///   配置、特效/事故/残骸、以及把成功结果交给 AerospaceProgram.Submit（唯一结算入口）；
    /// · 材料由搬运工送到台体容器；点火时一次性从容器扣清（燃料/钢铁/零部件），点火前取消只放回未用量；
    /// · 研究员在配对的控制台工作（见 CompEngineTestConsole / JobDriver_EngineTest），台体本身不提供工作位。
    /// </summary>
    public partial class CompEngineStand : ThingComp, IThingHolder
    {
        private static readonly EngineTestMaterialKind[] AllMaterials =
        {
            EngineTestMaterialKind.Chemfuel, EngineTestMaterialKind.Steel, EngineTestMaterialKind.Components
        };

        private ThingOwner<Thing>? stock;
        private EngineStandCore core = new EngineStandCore(EngineStandConfig.Default());
        private ThingOwnerEngineStandInventory? inventory;
        private int lastWorkTick = -1;
        private bool lastSettlementAccepted;
        private double lastDataGain;
        private string lastSettlementSummary = "";
        private int pendingWreckSteel;

        IThingHolder? IThingHolder.ParentHolder => parent?.ParentHolder;

        public ThingOwner GetDirectlyHeldThings() => stock ??= new ThingOwner<Thing>(this, oneStackOnly: false);

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            if (stock != null) ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, stock);
        }

        public CompProperties_EngineStand Props => (CompProperties_EngineStand)(props ?? new CompProperties_EngineStand());
        public EngineStandCore Core => core;
        public EngineStandConfig Config => core.config;
        public IEngineStandInventory Inventory => inventory ??= new ThingOwnerEngineStandInventory(this);
        public EngineStandPhase Phase => core.phase;
        public EngineTestProjectKind ProjectKind => core.projectKind;
        public double Multiplier => core.multiplier;
        public int OrderVersion => core.orderVersion;
        public int BatchSerial => core.batchSerial;
        public float Progress01 => (float)core.Progress01;
        public EngineTestOutcome ForcedOutcome => core.forcedOutcome;
        public EngineTestOutcome LastOutcome => core.lastOutcome;
        public EngineStandBlocker LastBlocker => core.lastBlocker;
        public int LastBatchSerial => core.lastBatchSerial;
        public double LastMultiplier => core.lastMultiplier;
        public int LastConsumedFuel => core.lastConsumedFuel;
        public int LastConsumedSteel => core.lastConsumedSteel;
        public int LastConsumedComponents => core.lastConsumedComponents;
        public bool LastSettlementAccepted => lastSettlementAccepted;
        public double LastDataGain => lastDataGain;
        public string LastSettlementSummary => lastSettlementSummary;
        public int PendingWreckSteel => pendingWreckSteel;
        public int LastWorkTick => lastWorkTick;
        public bool HasStock => stock is { Count: > 0 };
        public bool IsBurning => core.phase == EngineStandPhase.Burning;
        public bool HasProject => core.phase != EngineStandPhase.Idle;

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            SyncConfig();
        }

        /// <summary>仅在装配/读档时把 CompProperties 拷贝进纯核配置；运行中不覆盖。</summary>
        public void SyncConfig()
        {
            core.config = Props.ToConfig();
        }

        public override void CompTick()
        {
            base.CompTick();
            if (parent == null || !parent.Spawned || parent.Map == null) return;
            if (pendingWreckSteel > 0 && parent.IsHashIntervalTick(30)) TryFlushPendingWreck();
            int interval = Math.Max(2, Props.ignitionFxIntervalTicks);
            if (core.phase == EngineStandPhase.Burning && parent.IsHashIntervalTick(interval)) EmitBurningEffects();
        }

        // ── 配置 / 项目 / 倍率 / 强制结果 ─────────────────────────────

        public bool SelectProject(EngineTestProjectKind kind, out EngineStandBlocker blocker)
            {
            if (!core.SelectProject(kind, Inventory, out blocker)) return false;
            core.oneShot = true;
            return true;
        }

        public bool SetMultiplier(double value, out EngineStandBlocker blocker)
            => core.SetMultiplier(value, out blocker);

        public bool ForceNextOutcome(EngineTestOutcome outcome, out string reason)
        {
            if (!EngineStandRules.IsValidOutcome(outcome))
            {
                reason = "未知试车结果：" + outcome;
                return false;
            }
            core.ForceOutcome(outcome);
            reason = "";
            return true;
        }

        public bool ClearForcedOutcome()
        {
            core.ClearForcedOutcome();
            return true;
        }

        /// <summary>作业离岗/结束（未结算）时清除尚未使用的强制结果开关。</summary>
        public void NotifyJobEnded()
        {
            core.ClearForcedOutcome();
        }

        /// <summary>开始/继续核对：项目、配置、倍率、研究开放（未点火时）、材料齐备（未点火时）。</summary>
        public EngineStandCheck CheckStart()
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            EngineStandCheck check = CheckStart(program);
            return check;
        }

        public EngineStandCheck CheckStart(AerospaceProgram? program)
        {
            bool open = program != null && program.IsActivityOpen(EngineStandRules.ActivityDefName(core.projectKind));
            EngineStandCheck check = core.Check(Inventory, open);
            if (program == null && core.phase == EngineStandPhase.Preparing && check.blocker == EngineStandBlocker.ResearchLocked)
            {
                check.blocker = EngineStandBlocker.NoProgram;
                check.detail = "";
            }
            return check;
        }

        /// <summary>台体状态是否允许开始/继续试车（项目、配置、研究开放、材料齐备、未禁止）；不检查预约。</summary>
        public bool IsWorkStateValid(Pawn pawn, out string reason)
        {
            reason = "";
            if (parent == null || !parent.Spawned || parent.Map == null || parent.Faction != Faction.OfPlayer)
            {
                reason = "NFexp_EngineTest_Block_StandNotAvailable".Translate().ToString();
                return false;
            }
            if (pawn == null)
            {
                reason = "NFexp_EngineTest_Block_WorkerUnavailable".Translate().ToString();
                return false;
            }
            if (parent.IsForbidden(pawn))
            {
                reason = "NFexp_EngineTest_Block_StandForbidden".Translate().ToString();
                return false;
            }
            EngineStandCheck check = CheckStart();
            if (!check.Ok)
            {
                reason = EngineStandText.CheckText(check);
                return false;
            }
            return true;
        }

        /// <summary>供 WorkGiver/调试判断：台体此刻是否可被研究员开始或继续（含台体可预约）。</summary>
        public bool CanWorkNow(Pawn pawn, bool forced, out string reason)
        {
            if (!IsWorkStateValid(pawn, out reason)) return false;
            if (!pawn.CanReserve(parent, 1, -1, null, forced))
            {
                reason = "NFexp_EngineTest_Block_StandReserved".Translate().ToString();
                return false;
            }
            return true;
        }

        // ── 材料容器 / 补料 / 退料 ───────────────────────────────────

        private static int RequiredFor(EngineStandCost cost, EngineTestMaterialKind kind)
        {
            switch (kind)
            {
                case EngineTestMaterialKind.Chemfuel: return cost.fuelUnits;
                case EngineTestMaterialKind.Steel: return cost.steel;
                case EngineTestMaterialKind.Components: return cost.components;
                default: return 0;
            }
        }

        public static EngineTestMaterialKind? KindForDefName(string defName)
        {
            switch (defName)
            {
                case EngineStandRules.FuelDefName: return EngineTestMaterialKind.Chemfuel;
                case EngineStandRules.SteelDefName: return EngineTestMaterialKind.Steel;
                case EngineStandRules.ComponentsDefName: return EngineTestMaterialKind.Components;
                default: return null;
            }
        }

        /// <summary>当前项目/倍率下，某种材料还缺多少（只在未点火时有效；点火后已消耗 = 不可再送料）。</summary>
        public int MissingForDef(ThingDef? def)
        {
            if (def == null || core.phase != EngineStandPhase.Preparing) return 0;
            EngineTestMaterialKind? kind = KindForDefName(def.defName);
            if (!kind.HasValue) return 0;
            EngineStandCost cost = EngineStandRules.Cost(core.projectKind, core.multiplier);
            return Math.Max(0, RequiredFor(cost, kind.Value) - Inventory.Count(kind.Value));
        }

        public IEnumerable<EngineStandMaterialRow> MaterialRows()
        {
            if (core.phase != EngineStandPhase.Preparing) yield break;
            EngineStandCost cost = EngineStandRules.Cost(core.projectKind, core.multiplier);
            for (int i = 0; i < AllMaterials.Length; i++)
            {
                EngineTestMaterialKind kind = AllMaterials[i];
                string defName = EngineStandRules.MaterialDefName(kind);
                ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                yield return new EngineStandMaterialRow(kind, defName, def, RequiredFor(cost, kind), Inventory.Count(kind));
            }
        }

        public int AddToStock(EngineTestMaterialKind kind, int units, out string reason)
        {
            reason = "";
            if (parent?.Spawned == true && !Prefs.DevMode) { reason = UI.FlightDesk.T("GroundBusy"); return 0; }
            if (units <= 0)
            {
                reason = "NFexp_EngineTest_Debug_AddAmountInvalid".Translate().ToString();
                return 0;
            }
            ThingDef? def = EngineStandMaterialDefs.Find(kind);
            if (def == null)
            {
                reason = "NFexp_EngineTest_Debug_MaterialDefMissing".Translate(EngineStandRules.MaterialDefName(kind)).ToString();
                return 0;
            }
            ThingOwner owner = GetDirectlyHeldThings();
            int remaining = units;
            int added = 0;
            while (remaining > 0)
            {
                int chunk = Math.Min(remaining, Math.Max(1, def.stackLimit));
                Thing thing = ThingMaker.MakeThing(def);
                thing.stackCount = chunk;
                if (!owner.TryAdd(thing, canMergeWithExistingStacks: true))
                {
                    reason = "NFexp_EngineTest_Debug_MaterialAddFailed".Translate(def.defName).ToString();
                    break;
                }
                remaining -= chunk;
                added += chunk;
            }
            return added;
        }

        public bool RemoveFromStock(EngineTestMaterialKind kind, int units, out string reason)
        {
            reason = "";
            if (parent?.Spawned == true && !Prefs.DevMode) { reason = UI.FlightDesk.T("GroundBusy"); return false; }
            if (units <= 0)
            {
                reason = "NFexp_EngineTest_Debug_RemoveAmountInvalid".Translate().ToString();
                return false;
            }
            int have = Inventory.Count(kind);
            if (have < units)
            {
                reason = "NFexp_EngineTest_Debug_InsufficientToRemove".Translate(EngineStandText.MaterialLabel(kind), units, have).ToString();
                return false;
            }
            if (!Inventory.TryConsume(new[] { new EngineStandMaterialAmount(kind, units) }))
            {
                reason = "NFexp_EngineTest_Debug_RemoveFailed".Translate(EngineStandRules.MaterialDefName(kind)).ToString();
                return false;
            }
            return true;
        }

        public bool TryDropStockToMap()
        {
            if (stock == null || stock.Count == 0) return true;
            Map? map = parent?.Map;
            if (map == null)
            {
                Log.Warning("[NFexp] 试车台不在任何地图上，无法放回材料（材料仍保存在台体容器内）。");
                return false;
            }
            return TryDropStockOnMap(map, parent!.Position);
        }

        public bool TryDropStockOnMap(Map map, IntVec3 position)
        {
            if (stock == null || stock.Count == 0) return true;
            if (map == null || !position.IsValid) return false;
            bool ok = stock.TryDropAll(position, map, ThingPlaceMode.Near);
            if (!ok) Log.Warning("[NFexp] 试车台材料未能全部放回地面（剩余 " + stock.Count + " 堆仍保存在台体容器内）。");
            return ok;
        }

        /// <summary>取消尝试：清空状态、清强制开关；把容器里仍持有的材料（点火前全部/点火后未用余料）放回地面；已耗不退。</summary>
        public EngineStandCancelInfo CancelTest(out bool stockDropped, out string reason)
        {
            stockDropped = false;
            reason = "";
            EngineStandCancelInfo info = core.Cancel(Inventory);
            lastWorkTick = -1;
            // Unused material stays in the stand until a hauler unpacks it.
            stockDropped = !HasStock;
            return info;
        }

        // ── 搬运工送料（WorkGiver_DeliverEngineTestMaterials / JobDriver_DeliverEngineTestMaterials）──

        public int TryReceiveMaterials(Pawn pawn, Job job)
        {
            if (pawn == null || job == null || parent == null || job.targetA.Thing != parent) return 0;
            if (job.count != core.orderVersion) return 0;
            if (core.phase != EngineStandPhase.Preparing) return 0;
            if (pawn.jobs.curDriver is not JobDriver_DeliverEngineTestMaterials { IsDelivering: true }) return 0;
            Thing? item = pawn.carryTracker.CarriedThing;
            if (item == null || item != job.targetB.Thing) return 0;
            int missing = MissingForDef(item.def);
            if (missing <= 0) return 0;
            int count = Math.Min(item.stackCount, missing);
            if (count <= 0) return 0;
            return pawn.carryTracker.GetDirectlyHeldThings().TryTransferToContainer(item, GetDirectlyHeldThings(), count,
                canMergeWithExistingStacks: false);
        }

        // ── 工作推进（由 JobDriver_EngineTest 每 tick 调用）────────────────

        /// <summary>
        /// 推进一个工作步：校验工人/控制台/预约/位置 → 纯核 ApplyWork（未点火则点火扣料）→
        /// 成功 Submit / 事故特效 / 研究关闭拒绝 / 继续燃烧。返回值决定 JobDriver 去留。
        /// </summary>
        public EngineStandWorkStatus ApplyTestWork(Pawn pawn, CompEngineTestConsole console, Job job, int elapsedTicks)
        {
            if (pawn == null || console == null || job == null || elapsedTicks <= 0) return EngineStandWorkStatus.Blocked;
            if (parent == null || console.parent == null) return EngineStandWorkStatus.Blocked;
            if (pawn.CurJob != job || job.targetA.Thing != console.parent || job.targetB.Thing != parent) return EngineStandWorkStatus.Blocked;
            if (!parent.Spawned || parent.Map == null || !console.parent.Spawned || console.parent.Map != parent.Map) return EngineStandWorkStatus.Blocked;
            if (!console.IsUsableNow(pawn, forced: false, out _)) return EngineStandWorkStatus.Blocked;
            if (!core.IsOpenOrder(job.count)) return EngineStandWorkStatus.Blocked;
            if (pawn.Position != console.parent.InteractionCell) return EngineStandWorkStatus.Blocked;
            if (!EngineStandJobUtility.HoldsThing(pawn, job, parent) || !EngineStandJobUtility.HoldsThing(pawn, job, console.parent))
                return EngineStandWorkStatus.Blocked;

            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program == null)
            {
                Log.ErrorOnce("[NFexp] 试车台无法取得 AerospaceProgram（缺少当前游戏组件），试车中止。", 0x4E465420);
                return EngineStandWorkStatus.Blocked;
            }

            double speed = Math.Max(0.1, (double)pawn.GetStatValue(StatDefOf.ResearchSpeed));
            double workPerSecond = Math.Max(0.1, (double)Props.workPerSecond);
            double delta = elapsedTicks * workPerSecond * speed / 60.0;
            if (double.IsNaN(delta) || double.IsInfinity(delta) || delta <= 0.0) return EngineStandWorkStatus.Blocked;

            bool activityOpen = program.IsActivityOpen(EngineStandRules.ActivityDefName(core.projectKind));
            EngineStandWorkUpdate update = core.ApplyWork(Inventory, activityOpen, () => program.AllocateEngineTestBatchSerial(),
                delta, Rand.Value);
            int tick = Find.TickManager.TicksGame;
            lastWorkTick = tick;

            if (update.status == EngineStandWorkStatus.Blocked)
            {
                lastWorkTick = -1;
                return EngineStandWorkStatus.Blocked;
            }

            if (update.ignitedNow)
            {
                Messages.Message("NFexp_EngineTest_Msg_Ignited".Translate(parent.LabelShort, update.batchSerial,
                    EngineStandText.Mul(update.multiplier)).ToString(), MessageTypeDefOf.NeutralEvent, false);
                EmitIgnitionEffects();
            }

            if (update.status == EngineStandWorkStatus.InProgress) return EngineStandWorkStatus.InProgress;

            lastWorkTick = -1;
            if (update.status == EngineStandWorkStatus.Success)
            {
                HandleSuccess(program, update, tick);
                EmitSuccessEffects();
                return EngineStandWorkStatus.Success;
            }
            if (update.status == EngineStandWorkStatus.Accident)
            {
                HandleAccident(update);
                return EngineStandWorkStatus.Accident;
            }
            if (update.status == EngineStandWorkStatus.CompletionRejected)
            {
                lastSettlementAccepted = false;
                lastDataGain = 0.0;
                lastSettlementSummary = "";
                Messages.Message("NFexp_EngineTest_Msg_ResearchLockedAtCompletion".Translate(parent.LabelShort).ToString(),
                    MessageTypeDefOf.NegativeEvent, false);
                EmitAccidentSmoke(2);
                return EngineStandWorkStatus.CompletionRejected;
            }
            return update.status;
        }

        private void HandleSuccess(AerospaceProgram program, EngineStandWorkUpdate update, int tick)
        {
            AerospaceEvent evt = EngineStandRules.BuildSuccessEvent(update.projectKind, update.batchSerial, update.multiplier,
                parent.thingIDNumber, tick, "engine test stand " + parent.LabelShort);
            ActivitySettlement settlement = program.Submit(evt);
            lastSettlementAccepted = settlement.accepted;
            lastDataGain = settlement.TotalGain;
            lastSettlementSummary = settlement.summary ?? "";
            if (settlement.accepted)
            {
                string record = settlement.RecordCount > 0 ? "NFexp_EngineTest_Msg_RecordCreated".Translate().ToString() : "";
                Messages.Message("NFexp_EngineTest_Msg_Success".Translate(parent.LabelShort, update.batchSerial,
                    EngineStandText.Mul(update.multiplier), EngineStandText.Num(settlement.TotalGain), record).ToString(),
                    MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Log.Warning("[NFexp] 试车成功事件未被航天计划账本接受（批次 " + update.batchSerial + "）：" + settlement.rejectReason);
                Messages.Message("NFexp_EngineTest_Msg_SettlementRejected".Translate(parent.LabelShort,
                    settlement.rejectReason ?? "").ToString(), MessageTypeDefOf.NegativeEvent, false);
            }
        }

        // ── 存档 ─────────────────────────────────────────────────────

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Deep.Look(ref stock, "nfEngineTestStock", this);
            Scribe_Values.Look(ref core.oneShot, "nfSingleTest", true);
            Scribe_Values.Look(ref core.phase, "nfEngineTestPhase", EngineStandPhase.Idle);
            Scribe_Values.Look(ref core.projectKind, "nfEngineTestProject", EngineTestProjectKind.Chemical);
            Scribe_Values.Look(ref core.multiplier, "nfEngineTestMultiplier", 1.0);
            Scribe_Values.Look(ref core.orderVersion, "nfEngineTestOrderVersion", 0);
            Scribe_Values.Look(ref core.workDone, "nfEngineTestWorkDone", 0.0);
            Scribe_Values.Look(ref core.workRequired, "nfEngineTestWorkRequired", 0f);
            Scribe_Values.Look(ref core.batchSerial, "nfEngineTestBatchSerial", 0);
            Scribe_Values.Look(ref core.plannedOutcome, "nfEngineTestPlannedOutcome", EngineTestOutcome.None);
            Scribe_Values.Look(ref core.forcedOutcome, "nfEngineTestForcedOutcome", EngineTestOutcome.None);
            Scribe_Values.Look(ref core.lastOutcome, "nfEngineTestLastOutcome", EngineTestOutcome.None);
            Scribe_Values.Look(ref core.lastBlocker, "nfEngineTestLastBlocker", EngineStandBlocker.None);
            Scribe_Values.Look(ref core.lastBatchSerial, "nfEngineTestLastBatchSerial", 0);
            Scribe_Values.Look(ref core.lastMultiplier, "nfEngineTestLastMultiplier", 1.0);
            Scribe_Values.Look(ref core.lastConsumedFuel, "nfEngineTestLastConsumedFuel", 0);
            Scribe_Values.Look(ref core.lastConsumedSteel, "nfEngineTestLastConsumedSteel", 0);
            Scribe_Values.Look(ref core.lastConsumedComponents, "nfEngineTestLastConsumedComponents", 0);
            Scribe_Values.Look(ref lastDataGain, "nfEngineTestLastDataGain", 0.0);
            Scribe_Values.Look(ref lastSettlementAccepted, "nfEngineTestLastSettlementAccepted", false);
            Scribe_Values.Look(ref lastSettlementSummary, "nfEngineTestLastSettlementSummary", "");
            Scribe_Values.Look(ref pendingWreckSteel, "nfEngineTestPendingWreckSteel", 0);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                SyncConfig();
                // 调试强制结果是一次性“未使用”开关：读档时一律清除，不把旧强制带入新会话。
                core.forcedOutcome = EngineTestOutcome.None;
                ValidateLoadedState();
            }
        }

        private void ValidateLoadedState()
        {
            if (!EngineStandRules.IsValidProject(core.projectKind))
            {
                Log.Error("[NFexp] 试车台存档状态无效：未知项目 " + core.projectKind + "，已重置为空闲。");
                core.Cancel();
                core.lastBlocker = EngineStandBlocker.InvalidState;
                return;
            }
            if (core.phase == EngineStandPhase.Burning)
            {
                if (core.batchSerial <= 0 || core.plannedOutcome == EngineTestOutcome.None
                    || !EngineStandRules.IsValidOutcome(core.plannedOutcome))
                {
                    Log.Error("[NFexp] 试车台存档状态无效：已点火但批次/预定结果缺失（batch=" + core.batchSerial
                              + "，planned=" + core.plannedOutcome + "），已中止本次试车（已耗材料不退、不结算）。");
                    core.phase = EngineStandPhase.Preparing;
                    core.workDone = 0.0;
                    core.batchSerial = 0;
                    core.plannedOutcome = EngineTestOutcome.None;
                    core.workRequired = EngineStandRules.Recipe(core.projectKind).workRequired;
                    core.orderVersion = EngineStandCore.NextOrderVersion(core.orderVersion);
                }
            }
            else if (core.phase == EngineStandPhase.Preparing)
            {
                if (core.workDone != 0.0 || core.batchSerial != 0 || core.plannedOutcome != EngineTestOutcome.None)
                {
                    Log.Error("[NFexp] 试车台存档状态无效：未点火却带有进度/批次/预定结果，已清除未点火进度。");
                    core.workDone = 0.0;
                    core.batchSerial = 0;
                    core.plannedOutcome = EngineTestOutcome.None;
                    core.workRequired = EngineStandRules.Recipe(core.projectKind).workRequired;
                }
            }
            else
            {
                core.workDone = 0.0;
                core.batchSerial = 0;
                core.plannedOutcome = EngineTestOutcome.None;
                core.workRequired = 0f;
            }
            if (pendingWreckSteel < 0) pendingWreckSteel = 0;
        }

        // ── 检查/调试信息 ────────────────────────────────────────────

        public override string CompInspectStringExtra() => StandState(this) + " · " + T(ProjectKind == EngineTestProjectKind.Chemical ? "Chemical" : "Electric");

        public override IEnumerable<Gizmo> CompGetGizmosExtra() => Commands(parent, "Test");

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            Ring(parent, Props.explosionEffectRadius);
        }

    }
}
