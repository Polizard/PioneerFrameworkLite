using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 子模组扩展点：为“由现有回收流程落地、但缺少来源设计/剩余资源”的 inert 回收件补充可复用信息。
    /// 例如子模组可读取自己的火箭型号/燃烧结果，提供来源设计快照与剩余燃料。
    /// 注册后 RecoveredStageService 在登记回收件时按注册顺序询问；返回 false 则继续下一个。
    /// </summary>
    public interface IRecoveredStageSourceProvider
    {
        string Label { get; }
        bool TryDescribe(Thing returnedThing, RocketRecoveryDef recovery, out RecoveredStageRecord? record);
    }

    /// <summary>
    /// S04 回收与复用运行时服务（GameComponent，随存档持久化）。
    ///
    /// 职责：
    /// · 持有 RecoveredStageState（回收级登记表 + 已发射待回收的来源设计队列）；
    /// · 从现有回收流程登记 inert 的回收一级（CompReturnedBooster / LaunchPadUtility / RocketRecoveryDef；
    ///   不依赖捕获/拖带）；发射触发时在 GroundCraftService.TriggerLaunch 入队来源设计，回收件落地后配对；
    /// · 提供整级复用报价/预留/消耗/释放/废弃，并让 inert 回收件与回收级记录读档后重新关联；
    /// · ReconcileWithFlow：kit 生成 ⇒ 回收级 Consumed、物理回收件移除；订单取消/失败 ⇒ 释放预留；
    ///   回收级丢失 ⇒ 明确失败预留订单；
    /// · 不改变既有 GroundFlow 订单/kit/运输/发射状态机语义（只加可选字段）。
    /// </summary>
    public sealed class RecoveredStageService : GameComponent
    {
        private RecoveredStageState state = new();
        private bool worldScanNeeded = true;
        private int tickCounter;
        private readonly List<IRecoveredStageSourceProvider> providers = new();

        public RecoveredStageService(Game game) { }

        public static RecoveredStageService? Instance => Current.Game?.GetComponent<RecoveredStageService>();

        public static RecoveredStageService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("RecoveredStageService requires Current.Game.");
            RecoveredStageService? service = game.GetComponent<RecoveredStageService>();
            if (service == null)
            {
                service = new RecoveredStageService(game);
                game.components.Add(service);
                service.worldScanNeeded = true;
            }
            return service;
        }

        public RecoveredStageState State => state ??= new RecoveredStageState();

        public IReadOnlyList<RecoveredStageRecord> Stages => State.stages;

        public IReadOnlyList<IRecoveredStageSourceProvider> SourceProviders => providers;

        public void RegisterSourceProvider(IRecoveredStageSourceProvider provider)
        {
            if (provider == null) return;
            if (!providers.Contains(provider)) providers.Add(provider);
        }

        public void UnregisterSourceProvider(IRecoveredStageSourceProvider provider)
        {
            if (provider != null) providers.Remove(provider);
        }

        // ── 生命周期 / 持久化 ────────────────────────────────────────────

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref state, "recoveredStageState");
            if (state == null) state = new RecoveredStageState();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                worldScanNeeded = true;
                tickCounter = 0;
                RepairIds();
            }
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            worldScanNeeded = true;
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            worldScanNeeded = true;
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            state = new RecoveredStageState();
            worldScanNeeded = true;
            tickCounter = 0;
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (Current.Game == null) return;
            tickCounter++;
            if (worldScanNeeded)
            {
                worldScanNeeded = false;
                RefreshFromWorld();
            }
            else if (tickCounter % 120 == 0)
            {
                // 低频兜底：老存档/加载顺序导致 PostSpawnSetup 时服务尚不存在，或回收件被外部生成。
                RefreshFromWorld();
            }
        }

        private void RepairIds()
        {
            RecoveredStageState s = State;
            s.stages ??= new List<RecoveredStageRecord>();
            s.pendingLaunches ??= new List<RecoveredStagePendingLaunch>();
            s.stages.RemoveAll(x => x == null);
            s.pendingLaunches.RemoveAll(x => x == null);
            int maxStage = 0, maxPending = 0;
            for (int i = 0; i < s.stages.Count; i++)
            {
                RecoveredStageRecord r = s.stages[i];
                r.interfaces ??= new List<RecoveredStageInterfaceInfo>();
                r.partDefNames ??= new List<string>();
                r.stageIds ??= new List<int>();
                r.remainingResources ??= new List<RecoveredStageResourceEntry>();
                r.label ??= "";
                r.notes ??= "";
                r.sourceRocketDefName ??= "";
                r.sourceRecoveryDefName ??= "";
                r.returnedThingDefName ??= "";
                r.sourceDesignId ??= "";
                r.sourceDesignName ??= "";
                if (r.stageId > maxStage) maxStage = r.stageId;
            }
            for (int i = 0; i < s.pendingLaunches.Count; i++)
            {
                RecoveredStagePendingLaunch p = s.pendingLaunches[i];
                p.rocketDefName ??= "";
                p.notes ??= "";
                if (p.pendingId > maxPending) maxPending = p.pendingId;
            }
            s.nextStageId = Math.Max(1, Math.Max(s.nextStageId, maxStage + 1));
            s.nextPendingId = Math.Max(1, Math.Max(s.nextPendingId, maxPending + 1));
        }

        // ── 世界扫描 / 登记 ───────────────────────────────────────────────

        /// <summary>扫描地图上全部 inert 回收件：已绑定则重关联，未绑定则登记为可复用成品。</summary>
        public int RefreshFromWorld()
        {
            int changed = 0;
            try
            {
                if (Find.Maps == null) return 0;
                for (int m = 0; m < Find.Maps.Count; m++)
                {
                    Map map = Find.Maps[m];
                    if (map == null) continue;
                    List<Thing> things = BuildingThingsOnMap(map);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing thing = things[i];
                        if (thing == null || thing.Destroyed) continue;
                        CompReturnedBooster? comp = thing.TryGetComp<CompReturnedBooster>();
                        if (comp == null) continue;
                        if (comp.recoveredStageId >= 0 && State.FindStage(comp.recoveredStageId) != null)
                        {
                            RelinkReturnedBooster(comp);
                            continue;
                        }
                        comp.recoveredStageId = -1;
                        if (TryRegisterReturnedBooster(thing, out _, out _)) changed++;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warning("[PFL] RecoveredStageService.RefreshFromWorld 失败：" + ex.Message);
            }
            return changed;
        }

        /// <summary>按现有回收配置/来源设计做一次登记（不要求 Thing 存在；测试/子模组可显式调用）。</summary>
        public RecoveredStageRecord RegisterFromDesign(CraftDesign design, string label = "", int stageId = -1,
            string sourceRocketDefName = "", string sourceRecoveryDefName = "", string returnedThingDefName = "",
            float remainingFuelKg = 0f, IEnumerable<RecoveredStageResourceEntry>? resources = null)
        {
            if (design == null) throw new ArgumentNullException(nameof(design));
            RecoveredStageState s = State;
            if (stageId <= 0) stageId = s.nextStageId++;
            else s.nextStageId = Math.Max(s.nextStageId, stageId + 1);
            RecoveredStageRecord? record = RecoveredStageCore.FromDesign(stageId, design, label, sourceRocketDefName,
                sourceRecoveryDefName, returnedThingDefName, remainingFuelKg, resources);
            if (record == null) throw new InvalidOperationException("设计没有可回收的一级 Part，无法登记回收级。");
            record.notes = string.IsNullOrEmpty(record.notes) ? "显式登记为可复用回收一级。" : record.notes;
            s.stages.Add(record);
            return record;
        }

        /// <summary>
        /// 把一枚 inert 的回收一级（CompReturnedBooster）登记为可复用成品。幂等：同一 Thing 已有记录直接返回并绑定。
        /// 来源设计优先取本次发射队列（GroundCraftService.TriggerLaunch 入队）→ 子模组提供者 → 仅 Def 的惰性记录。
        /// </summary>
        public bool TryRegisterReturnedBooster(Thing? returnedThing, out RecoveredStageRecord? record, out string error)
        {
            record = null;
            error = "";
            try
            {
                if (returnedThing == null || returnedThing.def == null)
                {
                    error = "缺少可登记的回收件。";
                    return false;
                }
                if (!LaunchPadUtility.IsReturnedBooster(returnedThing.def))
                {
                    error = $"物件「{returnedThing.LabelShort}」({returnedThing.def.defName}) 不是回收一级（LaunchPadUtility.IsReturnedBooster=false）。";
                    return false;
                }
                CompReturnedBooster? comp = returnedThing.TryGetComp<CompReturnedBooster>();
                if (comp != null && comp.recoveredStageId >= 0)
                {
                    RecoveredStageRecord? bound = State.FindStage(comp.recoveredStageId);
                    if (bound != null)
                    {
                        record = bound;
                        RelinkReturnedBooster(comp);
                        return true;
                    }
                    comp.recoveredStageId = -1;
                }
                RecoveredStageRecord? existing = State.FindStageForThing(returnedThing.thingIDNumber);
                if (existing != null)
                {
                    record = existing;
                    if (comp != null) comp.recoveredStageId = existing.stageId;
                    RelinkReturnedBooster(comp);
                    return true;
                }
                RocketRecoveryDef? recovery = FindRecoveryDefFor(returnedThing.def);
                if (recovery == null)
                {
                    error = $"回收件「{returnedThing.def.defName}」没有对应的 RocketRecoveryDef，无法确定来源型号。";
                    return false;
                }

                RecoveredStageRecord? built = null;
                string sourceRocket = recovery.launchedRocketDef?.defName ?? "";
                string sourceRecovery = recovery.defName ?? "";

                // 1) 子模组提供者（可提供设计快照/剩余燃料/材料/接口补充）
                if (providers.Count > 0)
                {
                    var snapshot = providers.ToArray();
                    for (int i = 0; i < snapshot.Length; i++)
                    {
                        try
                        {
                            if (snapshot[i] != null && snapshot[i].TryDescribe(returnedThing, recovery, out RecoveredStageRecord? provided) && provided != null)
                            {
                                built = provided;
                                break;
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Warning($"[PFL] 回收级来源提供者 {snapshot[i]?.Label} 异常：{ex.Message}");
                        }
                    }
                }

                // 2) 本次发射队列里的来源设计（发射触发时入队；回收件落地时配对）
                if (built == null)
                {
                    RecoveredStagePendingLaunch? pending = TakePendingLaunch(sourceRocket);
                    if (pending?.stageDesign != null)
                    {
                        RecoveredStageState s = State;
                        int newStageId = s.nextStageId++;
                        built = RecoveredStageCore.FromDesign(newStageId, pending.stageDesign,
                            label: pending.stageDesign.name + " 回收一级", sourceRocketDefName: sourceRocket,
                            sourceRecoveryDefName: sourceRecovery, returnedThingDefName: returnedThing.def.defName);
                        if (built != null)
                        {
                            built.notes = $"由发射订单 #{pending.orderId} 的来源设计快照登记；剩余燃料未由现有发射链上报（0 = 未报告，不虚报）。";
                        }
                        else
                        {
                            // 来源设计没有可回收一级 Part：退回惰性记录，但仍保留来源追溯。
                            State.pendingLaunches.Add(pending);
                        }
                    }
                }

                // 3) 仅有回收 Def：登记惰性成品（可查看/保留，但无接口数据不可整级复用，原因明确）
                if (built == null)
                {
                    RecoveredStageState s = State;
                    built = new RecoveredStageRecord
                    {
                        stageId = s.nextStageId++,
                        label = (returnedThing.LabelShort ?? returnedThing.def.label ?? recovery.defName) + "（回收一级）",
                        sourceRocketDefName = sourceRocket,
                        sourceRecoveryDefName = sourceRecovery,
                        returnedThingDefName = returnedThing.def.defName,
                        sourceKind = CraftKind.LaunchVehicle,
                        structuralStage = RecoveredStageCore.FirstStageNumber,
                        sourceStageId = -1,
                        status = RecoveredStageStatus.Available,
                        notes = "仅凭回收 Def 登记：缺少来源设计/Part 定义/接口快照，不能检查整级复用兼容；请由子模组提供者或 RegisterFromDesign 补充来源设计。"
                    };
                }

                if (built.stageId <= 0) built.stageId = State.nextStageId++;
                else State.nextStageId = Math.Max(State.nextStageId, built.stageId + 1);
                built.returnedThingId = returnedThing.thingIDNumber;
                built.returnedThingDefName = returnedThing.def.defName;
                built.mapId = returnedThing.Map?.uniqueID ?? -1;
                built.cellX = returnedThing.Position.x;
                built.cellZ = returnedThing.Position.z;
                built.registeredTick = GroundCraftService.Instance?.CurrentTick ?? 0;
                built.interfaces ??= new List<RecoveredStageInterfaceInfo>();
                built.partDefNames ??= new List<string>();
                built.stageIds ??= new List<int>();
                built.remainingResources ??= new List<RecoveredStageResourceEntry>();
                built.label ??= "";
                built.notes ??= "";
                State.stages.Add(built);
                if (comp != null)
                {
                    comp.recoveredStageId = built.stageId;
                    comp.consumed = false;
                }
                record = built;
                return true;
            }
            catch (Exception ex)
            {
                error = "登记回收一级失败：" + ex.Message;
                Log.Warning("[PFL] RecoveredStageService.TryRegisterReturnedBooster: " + ex);
                return false;
            }
        }

        public bool TryRegisterReturnedBooster(Thing? returnedThing) => TryRegisterReturnedBooster(returnedThing, out _, out _);

        private RecoveredStagePendingLaunch? TakePendingLaunch(string sourceRocketDefName)
        {
            RecoveredStageState s = State;
            for (int i = 0; i < s.pendingLaunches.Count; i++)
            {
                RecoveredStagePendingLaunch p = s.pendingLaunches[i];
                if (p == null) continue;
                if (!string.IsNullOrEmpty(sourceRocketDefName) && !string.IsNullOrEmpty(p.rocketDefName) && p.rocketDefName != sourceRocketDefName) continue;
                s.pendingLaunches.RemoveAt(i);
                return p;
            }
            // 火箭 Def 名不一致时（子模组改写外壳）退回最早已入队的一次可回收发射，保证来源设计不丢。
            if (s.pendingLaunches.Count > 0)
            {
                RecoveredStagePendingLaunch first = s.pendingLaunches[0];
                s.pendingLaunches.RemoveAt(0);
                return first;
            }
            return null;
        }

        private static RocketRecoveryDef? FindRecoveryDefFor(ThingDef? returnedDef)
        {
            if (returnedDef == null) return null;
            foreach (RocketRecoveryDef recovery in DefDatabase<RocketRecoveryDef>.AllDefsListForReading)
                if (recovery != null && recovery.returnedThingDef == returnedDef) return recovery;
            return null;
        }

        /// <summary>记录一次已触发的可回收整箭发射：来源运载器设计入队，等回收件落地时配对登记。</summary>
        public void NotifyLaunchTriggered(GroundCraftOrder? order, GroundLaunchResult? result)
        {
            if (order == null) return;
            CraftDesign? launcher = order.launcherDesign;
            if (launcher == null || launcher.kind != CraftKind.LaunchVehicle) return;
            string rocketDefName = GroundRocketAdapterOptions.DefaultRocketDefName;
            try
            {
                GroundRocketPlan plan = GroundRocketAdapter.BuildForOrder(order, GroundRocketAdapter.DefaultOptions());
                if (!string.IsNullOrEmpty(plan.rocketDefName)) rocketDefName = plan.rocketDefName;
            }
            catch (Exception ex)
            {
                Log.Warning("[PFL] RecoveredStageService.NotifyLaunchTriggered: 读取发射适配失败，按默认可回收型号记录：" + ex.Message);
            }
            ThingDef? rocketDef = DefDatabase<ThingDef>.GetNamedSilentFail(rocketDefName);
            if (rocketDef == null || LaunchPadUtility.RocketRecoveryDefFor(rocketDef) == null) return;
            RecoveredStageState s = State;
            s.pendingLaunches.Add(new RecoveredStagePendingLaunch
            {
                pendingId = s.nextPendingId++,
                orderId = order.orderId,
                rocketDefName = rocketDefName,
                stageDesign = GroundDesignCopy.Clone(launcher),
                createdTick = GroundCraftService.Instance?.CurrentTick ?? 0,
                notes = "发射触发；等待第一级回收实体落地后配对登记（不依赖捕获/拖带）。"
            });
        }

        // ── 物理回收件关联 ────────────────────────────────────────────────

        /// <summary>读档/复活后把 CompReturnedBooster 与已登记回收级重新关联（按 stageId 或 thingIDNumber）。</summary>
        public void RelinkReturnedBooster(CompReturnedBooster? comp)
        {
            if (comp?.parent == null) return;
            Thing thing = comp.parent;
            if (thing.def == null || !LaunchPadUtility.IsReturnedBooster(thing.def)) return;
            RecoveredStageRecord? record = comp.recoveredStageId >= 0 ? State.FindStage(comp.recoveredStageId) : null;
            record ??= State.FindStageForThing(thing.thingIDNumber);
            if (record == null) return;
            comp.recoveredStageId = record.stageId;
            if (record.returnedThingId < 0) record.returnedThingId = thing.thingIDNumber;
            if (string.IsNullOrEmpty(record.returnedThingDefName)) record.returnedThingDefName = thing.def.defName;
            if (thing.Map != null)
            {
                record.mapId = thing.Map.uniqueID;
                record.cellX = thing.Position.x;
                record.cellZ = thing.Position.z;
            }
            if (record.status == RecoveredStageStatus.Lost)
            {
                // 同一 thingID 的物理回收件仍在：此前判断丢失是加载顺序误判，恢复可复用（已消耗的除外）。
                record.status = RecoveredStageStatus.Available;
                record.notes = (record.notes ?? "") + " 物理回收件重新出现，状态恢复为可复用。";
            }
            comp.consumed = record.status == RecoveredStageStatus.Consumed || record.status == RecoveredStageStatus.Discarded;
        }

        /// <summary>回收件被销毁/拆除（非本服务消耗）时调用：标记回收级 Lost，由 ReconcileWithFlow 失败预留订单。</summary>
        public void OnReturnedBoosterRemoved(CompReturnedBooster? comp)
        {
            if (comp == null || comp.consumed) return;
            RecoveredStageRecord? record = comp.recoveredStageId >= 0 ? State.FindStage(comp.recoveredStageId) : null;
            record ??= State.FindStageForThing(comp.parent?.thingIDNumber ?? -1);
            if (record == null) return;
            if (record.status == RecoveredStageStatus.Consumed || record.status == RecoveredStageStatus.Discarded) return;
            record.status = RecoveredStageStatus.Lost;
            record.notes = (record.notes ?? "") + " 物理回收件已被销毁/移除，回收级不可再用。";
            comp.recoveredStageId = -1;
        }

        // ── 报价 / 预留 / 消耗 / 废弃 ─────────────────────────────────────

        public static RecoveredStageReuseOptions DefaultReuseOptions() => new()
        {
            PartLookup = GroundRocketAdapter.DefaultOptions().PartLookup
        };

        /// <summary>整级复用报价（兼容时只含缺失件；不兼容时带原因 + 退化新造工时）。</summary>
        public RecoveredStageQuote QuoteReuse(int stageId, CraftDesign? target, RecoveredStageReuseOptions? options = null)
        {
            options ??= DefaultReuseOptions();
            options.PartLookup ??= GroundRocketAdapter.DefaultOptions().PartLookup;
            return RecoveredStageCore.EvaluateReuse(State.FindStage(stageId), target, options);
        }

        public RecoveredStageQuote QuoteReuse(RecoveredStageRecord? stage, CraftDesign? target, RecoveredStageReuseOptions? options = null)
        {
            options ??= DefaultReuseOptions();
            options.PartLookup ??= GroundRocketAdapter.DefaultOptions().PartLookup;
            return RecoveredStageCore.EvaluateReuse(stage, target, options);
        }

        public RecoveredStageQuote QuoteNewBuild(CraftDesign? target, RecoveredStageReuseOptions? options = null)
        {
            options ??= DefaultReuseOptions();
            options.PartLookup ??= GroundRocketAdapter.DefaultOptions().PartLookup;
            return RecoveredStageCore.QuoteNewBuild(target, options);
        }

        public RecoveredStageRecord? GetStage(int stageId) => State.FindStage(stageId);

        public RecoveredStageRecord? GetStageForThing(Thing? thing)
        {
            if (thing == null) return null;
            CompReturnedBooster? comp = thing.TryGetComp<CompReturnedBooster>();
            if (comp != null && comp.recoveredStageId >= 0)
            {
                RecoveredStageRecord? byId = State.FindStage(comp.recoveredStageId);
                if (byId != null) return byId;
            }
            return State.FindStageForThing(thing.thingIDNumber);
        }

        public bool ReserveStage(int stageId, int orderId, out string reason)
        {
            reason = "";
            RecoveredStageRecord? record = State.FindStage(stageId);
            if (record == null) { reason = $"回收一级 #{stageId} 不存在。"; return false; }
            if (record.status != RecoveredStageStatus.Available)
            {
                reason = $"回收一级 #{stageId} 当前状态为「{RecoveredStageCore.StatusText(record.status)}」，不可预留。";
                return false;
            }
            record.status = RecoveredStageStatus.Reserved;
            record.reservedByOrderId = orderId;
            return true;
        }

        public bool ReleaseStage(int stageId, int orderId, out string reason)
        {
            reason = "";
            RecoveredStageRecord? record = State.FindStage(stageId);
            if (record == null) { reason = $"回收一级 #{stageId} 不存在。"; return false; }
            if (record.status != RecoveredStageStatus.Reserved) return false;
            if (orderId >= 0 && record.reservedByOrderId >= 0 && record.reservedByOrderId != orderId)
            {
                reason = $"回收一级 #{stageId} 由订单 #{record.reservedByOrderId} 预留，不能由订单 #{orderId} 释放。";
                return false;
            }
            record.status = RecoveredStageStatus.Available;
            record.reservedByOrderId = -1;
            return true;
        }

        public bool DiscardStage(int stageId, out string reason)
        {
            reason = "";
            RecoveredStageRecord? record = State.FindStage(stageId);
            if (record == null) { reason = $"回收一级 #{stageId} 不存在。"; return false; }
            if (record.status == RecoveredStageStatus.Reserved)
            {
                reason = $"回收一级 #{stageId} 已被订单 #{record.reservedByOrderId} 预留，不能废弃。";
                return false;
            }
            if (record.status == RecoveredStageStatus.Consumed)
            {
                reason = $"回收一级 #{stageId} 已并入成品，不能废弃。";
                return false;
            }
            record.status = RecoveredStageStatus.Discarded;
            record.notes = (record.notes ?? "") + " 已废弃。";
            DestroyReturnedThing(record);
            return true;
        }

        // ── 与 GroundFlow 对账（kit 生成 ⇒ 消耗；取消/失败 ⇒ 释放；丢失 ⇒ 失败订单）──

        public void ReconcileWithFlow(GroundFlowState? groundState, IGroundFlowHost? host = null)
        {
            groundState ??= GroundCraftService.Instance?.State;
            if (groundState == null) return;
            RecoveredStageState s = State;
            if (s.stages.Count == 0) return;
            try
            {
                // 1) 物理回收件位置/存在性：在已加载地图上找不到且原本有图 ⇒ Lost（被销毁/拆除）。
                for (int i = 0; i < s.stages.Count; i++)
                {
                    RecoveredStageRecord record = s.stages[i];
                    if (record == null) continue;
                    if (record.status == RecoveredStageStatus.Consumed || record.status == RecoveredStageStatus.Discarded) continue;
                    if (record.returnedThingId < 0) continue;
                    Thing? thing = FindThingOnMaps(record.returnedThingId);
                    if (thing != null)
                    {
                        if (thing.Map != null)
                        {
                            record.mapId = thing.Map.uniqueID;
                            record.cellX = thing.Position.x;
                            record.cellZ = thing.Position.z;
                        }
                        CompReturnedBooster? c = thing.TryGetComp<CompReturnedBooster>();
                        if (c != null && c.recoveredStageId != record.stageId) c.recoveredStageId = record.stageId;
                    }
                    else if (record.mapId >= 0 && FindMapById(record.mapId) != null)
                    {
                        record.status = RecoveredStageStatus.Lost;
                        record.notes = (record.notes ?? "") + " 地图上已找不到物理回收件（被销毁/拆除/搬离）。";
                    }
                }

                // 2) 订单对账
                for (int i = 0; i < groundState.orders.Count; i++)
                {
                    GroundCraftOrder? order = groundState.orders[i];
                    if (order == null || order.recoveredStageId < 0 || !order.reuseApplied) continue;
                    RecoveredStageRecord? record = s.FindStage(order.recoveredStageId);
                    GroundCraftKit? kit = order.kitId >= 0 ? groundState.FindKit(order.kitId) : null;
                    if (kit != null)
                    {
                        // kit 已生成：回收级已并入成品，物理回收件消失，回收级永久 Consumed（不再重复收费）。
                        if (record != null && record.status != RecoveredStageStatus.Consumed)
                        {
                            record.status = RecoveredStageStatus.Consumed;
                            record.consumedByOrderId = order.orderId;
                            record.reservedByOrderId = -1;
                            record.notes = (record.notes ?? "") + $" 已并入订单 #{order.orderId} 的 kit #{kit.kitId}。";
                        }
                        DestroyReturnedThing(record);
                        continue;
                    }
                    if (order.stage == GroundOrderStage.Failed || order.stage == GroundOrderStage.Cancelled)
                    {
                        if (record != null && record.status == RecoveredStageStatus.Reserved && record.reservedByOrderId == order.orderId)
                        {
                            record.status = RecoveredStageStatus.Available;
                            record.reservedByOrderId = -1;
                        }
                        continue;
                    }
                    if (record == null)
                    {
                        GroundFlowEngine.FailOrder(groundState, host, order.orderId,
                            $"整级复用来源回收一级 #{order.recoveredStageId} 已不存在（登记表缺失）；设计快照已保留。",
                            $"recovered-stage:{order.recoveredStageId}");
                        continue;
                    }
                    if (record.status == RecoveredStageStatus.Available)
                    {
                        record.status = RecoveredStageStatus.Reserved;
                        record.reservedByOrderId = order.orderId;
                    }
                    else if (record.status == RecoveredStageStatus.Reserved && record.reservedByOrderId >= 0 && record.reservedByOrderId != order.orderId)
                    {
                        GroundFlowEngine.FailOrder(groundState, host, order.orderId,
                            $"整级复用来源回收一级 #{record.stageId} 已被订单 #{record.reservedByOrderId} 预留；设计快照已保留。",
                            $"recovered-stage:{record.stageId}");
                    }
                    else if (record.status == RecoveredStageStatus.Lost || record.status == RecoveredStageStatus.Discarded
                        || record.status == RecoveredStageStatus.Consumed)
                    {
                        GroundFlowEngine.FailOrder(groundState, host, order.orderId,
                            $"整级复用来源回收一级 #{record.stageId} 已不可用（当前：{RecoveredStageCore.StatusText(record.status)}）；设计快照与已投入工时已保留，可改用全新制造。",
                            $"recovered-stage:{record.stageId}");
                    }
                }

                // 3) 预留但订单已消失/不再引用：释放（避免永久占用）。
                for (int i = 0; i < s.stages.Count; i++)
                {
                    RecoveredStageRecord record = s.stages[i];
                    if (record == null || record.status != RecoveredStageStatus.Reserved) continue;
                    bool referenced = false;
                    for (int j = 0; j < groundState.orders.Count; j++)
                    {
                        GroundCraftOrder? o = groundState.orders[j];
                        if (o == null || !o.reuseApplied || o.recoveredStageId != record.stageId) continue;
                        if (o.stage == GroundOrderStage.Cancelled || o.stage == GroundOrderStage.Failed) continue;
                        referenced = true;
                        break;
                    }
                    if (!referenced)
                    {
                        record.status = RecoveredStageStatus.Available;
                        record.reservedByOrderId = -1;
                    }
                }

                // 4) 已消耗/废弃的记录若仍有物理回收件，清掉（防止同一回收级出现两件实物）。
                for (int i = 0; i < s.stages.Count; i++)
                {
                    RecoveredStageRecord record = s.stages[i];
                    if (record == null) continue;
                    if (record.status == RecoveredStageStatus.Consumed || record.status == RecoveredStageStatus.Discarded)
                        DestroyReturnedThing(record);
                }
            }
            catch (Exception ex)
            {
                Log.Warning("[PFL] RecoveredStageService.ReconcileWithFlow 失败：" + ex);
            }
        }

        private void DestroyReturnedThing(RecoveredStageRecord? record)
        {
            if (record == null || record.returnedThingId < 0) return;
            Thing? thing = FindThingOnMaps(record.returnedThingId);
            if (thing == null || thing.Destroyed) return;
            CompReturnedBooster? comp = thing.TryGetComp<CompReturnedBooster>();
            if (comp == null) return;
            comp.consumed = true;
            comp.recoveredStageId = -1;
            thing.Destroy(DestroyMode.Vanish);
        }

        private static Thing? FindThingOnMaps(int thingId)
        {
            if (thingId < 0 || Find.Maps == null) return null;
            for (int m = 0; m < Find.Maps.Count; m++)
            {
                Map map = Find.Maps[m];
                if (map == null) continue;
                // AllThings 覆盖建筑/物品；MinifiedThing 内部的原件也要认（玩家搬动/收存回收件不算丢失）。
                List<Thing> things = map.listerThings?.AllThings;
                if (things == null) continue;
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null || t.Destroyed) continue;
                    if (t.thingIDNumber == thingId) return t;
                    if (t is MinifiedThing minified && minified.InnerThing != null && minified.InnerThing.thingIDNumber == thingId)
                        return minified.InnerThing;
                }
            }
            return null;
        }

        private static Map? FindMapById(int mapId)
        {
            if (mapId < 0 || Find.Maps == null) return null;
            for (int i = 0; i < Find.Maps.Count; i++)
                if (Find.Maps[i] != null && Find.Maps[i].uniqueID == mapId) return Find.Maps[i];
            return null;
        }

        private static List<Thing> BuildingThingsOnMap(Map? map)
        {
            if (map?.listerThings == null) return new List<Thing>();
            return map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial);
        }

        /// <summary>inspect 文本：回收级身份/状态/剩余资源/接口；未登记时说明如何登记。</summary>
        public string DescribeThing(Thing? thing)
        {
            RecoveredStageRecord? record = GetStageForThing(thing);
            if (record == null) return "已回收一级助推器（inert 回收件，尚未登记为可复用成品）。";
            string text = RecoveredStageCore.Describe(record);
            if (record.status == RecoveredStageStatus.Reserved) text += $"｜预留订单 #{record.reservedByOrderId}";
            if (record.status == RecoveredStageStatus.Consumed) text += $"｜已并入订单 #{record.consumedByOrderId}";
            return text;
        }
    }

    // ── 持久化（运行时；纯核 RecoveredStageCore.cs 不引用 Verse）──────────────

    public sealed partial class RecoveredStageResourceEntry : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref defName, "defName", "");
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Values.Look(ref amount, "amount", 0f);
            Scribe_Values.Look(ref unit, "unit", "kg");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { defName ??= ""; label ??= ""; unit ??= "kg"; }
        }
    }

    public sealed partial class RecoveredStageInterfaceInfo : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id", "");
            Scribe_Values.Look(ref kind, "kind", CraftMountKind.Docking);
            Scribe_Values.Look(ref width, "width", 2f);
            Scribe_Values.Look(ref height, "height", 2f);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) id ??= "";
        }
    }

    public sealed partial class RecoveredStageRecord : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref stageId, "stageId", 0);
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Values.Look(ref sourceRocketDefName, "sourceRocketDefName", "");
            Scribe_Values.Look(ref sourceRecoveryDefName, "sourceRecoveryDefName", "");
            Scribe_Values.Look(ref returnedThingDefName, "returnedThingDefName", "");
            Scribe_Values.Look(ref returnedThingId, "returnedThingId", -1);
            Scribe_Values.Look(ref sourceKind, "sourceKind", CraftKind.LaunchVehicle);
            Scribe_Values.Look(ref sourceDesignId, "sourceDesignId", "");
            Scribe_Values.Look(ref sourceDesignName, "sourceDesignName", "");
            Scribe_Values.Look(ref sourceDesignRevision, "sourceDesignRevision", 0);
            bool hasDesign = Scribe.mode == LoadSaveMode.Saving ? stageDesign != null : false;
            if (Scribe.mode == LoadSaveMode.Saving) Scribe_Values.Look(ref hasDesign, "hasStageDesign", false);
            else if (Scribe.mode == LoadSaveMode.LoadingVars) Scribe_Values.Look(ref hasDesign, "hasStageDesign", false);
            if (hasDesign && Scribe.mode != LoadSaveMode.PostLoadInit) Scribe_Deep.Look(ref stageDesign, "stageDesign");
            if (Scribe.mode == LoadSaveMode.LoadingVars && !hasDesign) stageDesign = null;
            Scribe_Values.Look(ref structuralStage, "structuralStage", 1);
            Scribe_Values.Look(ref sourceStageId, "sourceStageId", -1);
            Scribe_Values.Look(ref width, "width", 0f);
            Scribe_Values.Look(ref height, "height", 0f);
            Scribe_Values.Look(ref depth, "depth", 0f);
            Scribe_Collections.Look(ref interfaces, "interfaces", LookMode.Deep);
            Scribe_Collections.Look(ref partDefNames, "partDefNames", LookMode.Value);
            Scribe_Collections.Look(ref stageIds, "stageIds", LookMode.Value);
            Scribe_Values.Look(ref remainingFuelKg, "remainingFuelKg", 0f);
            Scribe_Collections.Look(ref remainingResources, "remainingResources", LookMode.Deep);
            Scribe_Values.Look(ref status, "status", RecoveredStageStatus.Available);
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref cellX, "cellX", 0);
            Scribe_Values.Look(ref cellZ, "cellZ", 0);
            Scribe_Values.Look(ref registeredTick, "registeredTick", 0);
            Scribe_Values.Look(ref reservedByOrderId, "reservedByOrderId", -1);
            Scribe_Values.Look(ref consumedByOrderId, "consumedByOrderId", -1);
            Scribe_Values.Look(ref notes, "notes", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                interfaces ??= new List<RecoveredStageInterfaceInfo>();
                partDefNames ??= new List<string>();
                stageIds ??= new List<int>();
                remainingResources ??= new List<RecoveredStageResourceEntry>();
                label ??= ""; notes ??= ""; sourceRocketDefName ??= ""; sourceRecoveryDefName ??= "";
                returnedThingDefName ??= ""; sourceDesignId ??= ""; sourceDesignName ??= "";
                remainingFuelKg = Math.Max(0f, remainingFuelKg);
            }
        }
    }

    public sealed partial class RecoveredStagePendingLaunch : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref pendingId, "pendingId", 0);
            Scribe_Values.Look(ref orderId, "orderId", -1);
            Scribe_Values.Look(ref rocketDefName, "rocketDefName", "");
            bool hasDesign = Scribe.mode == LoadSaveMode.Saving ? stageDesign != null : false;
            if (Scribe.mode == LoadSaveMode.Saving) Scribe_Values.Look(ref hasDesign, "hasStageDesign", false);
            else if (Scribe.mode == LoadSaveMode.LoadingVars) Scribe_Values.Look(ref hasDesign, "hasStageDesign", false);
            if (hasDesign && Scribe.mode != LoadSaveMode.PostLoadInit) Scribe_Deep.Look(ref stageDesign, "stageDesign");
            if (Scribe.mode == LoadSaveMode.LoadingVars && !hasDesign) stageDesign = null;
            Scribe_Values.Look(ref createdTick, "createdTick", 0);
            Scribe_Values.Look(ref notes, "notes", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) { rocketDefName ??= ""; notes ??= ""; }
        }
    }

    public sealed partial class RecoveredStageState : IExposable
    {
        public void ExposeData()
        {
            Scribe_Collections.Look(ref stages, "stages", LookMode.Deep);
            Scribe_Collections.Look(ref pendingLaunches, "pendingLaunches", LookMode.Deep);
            Scribe_Values.Look(ref nextStageId, "nextStageId", 1);
            Scribe_Values.Look(ref nextPendingId, "nextPendingId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                stages ??= new List<RecoveredStageRecord>();
                pendingLaunches ??= new List<RecoveredStagePendingLaunch>();
                stages.RemoveAll(x => x == null);
                pendingLaunches.RemoveAll(x => x == null);
            }
        }
    }
}
