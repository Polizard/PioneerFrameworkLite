using System;
using System.Collections.Generic;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 地表分体总装服务（GameComponent，随存档持久化）。
    ///
    /// 职责：
    /// · 持有 GroundFlowState（订单/kit/运输/发射结果），实现 IGroundFlowHost（查设施、可走格、事件）；
    /// · 每 game tick 推进纯核阶段机（制造/可转运/总装/转运/待发射），并把 GroundTransportState 的
    ///   可见路径同步为真实 Thing（GenSpawn/DeSpawn 移动；不创建空 Map；读档按 transportId 重连）；
    /// · 发射台触发既有 LaunchService.LaunchFromGround（debug:true，与 CompRocketAssembler 一致），
    ///   并分别记录 LaunchTriggered / OrbitAchieved / PayloadOperating：
    ///   OrbitAchieved 只看实际 SpaceEntity/SpaceEntityGroup（群存在、有实体、IsCircularOrbit、位置非零），
    ///   不看点火或 BeginCircularize 日志；PayloadOperating 默认 Unknown，只有事件/钩子报告才改变；
    /// · 不改既有 CompRocketAssembler 直接整箭路线，不改 LaunchService（其 includeCabin:false 与强制
    ///   CabinType=None 的既有约束会在适配说明与发射结果里明确记录，不谎称带图入轨）。
    ///
    /// 地面地图不参与 Ships ownership（不调用 CraftOwnershipService.GetOrAdd / ClaimStationCells）。
    /// 地面身份由 orderId/kitId/groupId/designId(+revision) 与设计快照承载；太空船籍仍归 CraftRegistry。
    /// </summary>
    public sealed class GroundCraftService : GameComponent, IGroundFlowHost
    {
        private GroundFlowState state = new GroundFlowState();
        private readonly Dictionary<int, CompGroundCraftFacility> facilityCache = new();
        private readonly List<GroundFlowEvent> pendingEvents = new();
        private bool transportSyncDirty = true;
        private bool orbitPollWarned;

        public GroundCraftService(Game game) { }

        public static GroundCraftService? Instance => Current.Game?.GetComponent<GroundCraftService>();

        public static GroundCraftService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("GroundCraftService requires Current.Game.");
            GroundCraftService? service = game.GetComponent<GroundCraftService>();
            if (service == null)
            {
                service = new GroundCraftService(game);
                game.components.Add(service);
            }
            return service;
        }

        public GroundFlowState State => state ??= new GroundFlowState();

        public IReadOnlyList<GroundCraftOrder> Orders => State.orders;

        public int CurrentTick => State.currentTick;

        // ── 生命周期 / 持久化 ────────────────────────────────────────────

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref state, "groundFlowState");
            if (state == null) state = new GroundFlowState();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                transportSyncDirty = true;
                facilityCache.Clear();
                pendingEvents.Clear();
            }
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            transportSyncDirty = true;
            facilityCache.Clear();
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            transportSyncDirty = true;
            facilityCache.Clear();
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            state = new GroundFlowState();
            facilityCache.Clear();
            pendingEvents.Clear();
            transportSyncDirty = true;
            orbitPollWarned = false;
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (Current.Game == null || Find.TickManager == null) return;
            TickFlow(1);
        }

        /// <summary>供测试/调试显式推进；正常由 GameComponentTick 每 tick 调一次。</summary>
        public void TickFlow(int ticks = 1)
        {
            if (ticks <= 0) return;
            GroundFlowEngine.Tick(State, this, ticks);
            // S04 回收级对账：kit 生成 ⇒ 回收级消耗/物理回收件移除；取消/失败 ⇒ 释放预留；回收件丢失 ⇒ 明确失败。
            RecoveredStageService? stageService = RecoveredStageService.Instance;
            stageService?.ReconcileWithFlow(State, this);
            SyncTransportThings();
            PollOrbit();
            DrainEvents();
        }

        // ── IGroundFlowHost ──────────────────────────────────────────────

        public GroundFacilityInfo? FindFacility(int facilityId)
        {
            CompGroundCraftFacility? comp = ResolveFacilityComp(facilityId);
            return comp?.DescribeFacility();
        }

        public GroundFacilityInfo? FindNearestFacility(int mapId, GroundFacilityRole role, int fromX, int fromZ)
        {
            Map? map = FindMapById(mapId);
            if (map == null) return null;
            GroundFacilityInfo? best = null;
            int bestDist = int.MaxValue;
            List<Thing> things = BuildingThingsOnMap(map);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed) continue;
                CompGroundCraftFacility? comp = t.TryGetComp<CompGroundCraftFacility>();
                if (comp == null) continue;
                GroundFacilityInfo info = comp.DescribeFacility();
                if (!info.exists || !info.operational || info.role != role) continue;
                int d = Math.Abs(info.cellX - fromX) + Math.Abs(info.cellZ - fromZ);
                if (best == null || d < bestDist || (d == bestDist && info.facilityId < best.facilityId))
                {
                    best = info;
                    bestDist = d;
                }
            }
            return best;
        }

        public bool IsCellWalkable(int mapId, int x, int z)
        {
            Map? map = FindMapById(mapId);
            if (map == null) return false;
            IntVec3 c = new IntVec3(x, 0, z);
            if (!c.InBounds(map) || c.Fogged(map) || !c.Walkable(map)) return false;
            List<Thing> things = map.thingGrid.ThingsListAt(c);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t is Building b && !b.Destroyed && b.def?.defName != "PF_GroundTransportUnit") return false;
            }
            return true;
        }

        public void OnEvent(GroundFlowEvent evt)
        {
            if (evt == null) return;
            transportSyncDirty = true;
            if (pendingEvents.Count < 128) pendingEvents.Add(evt);
        }

        // ── 设施查询/注册 ────────────────────────────────────────────────

        public void RegisterFacility(CompGroundCraftFacility comp)
        {
            if (comp == null) return;
            int id = comp.FacilityId;
            if (id >= 0) facilityCache[id] = comp;
        }

        public void UnregisterFacility(CompGroundCraftFacility comp)
        {
            if (comp == null) return;
            int id = comp.FacilityId;
            if (id >= 0 && facilityCache.TryGetValue(id, out CompGroundCraftFacility? cached) && ReferenceEquals(cached, comp))
                facilityCache.Remove(id);
        }

        private CompGroundCraftFacility? ResolveFacilityComp(int facilityId)
        {
            if (facilityId < 0) return null;
            if (facilityCache.TryGetValue(facilityId, out CompGroundCraftFacility? cached) && IsAlive(cached)) return cached;
            facilityCache.Remove(facilityId);
            if (Find.Maps == null) return null;
            for (int m = 0; m < Find.Maps.Count; m++)
            {
                Map map = Find.Maps[m];
                if (map == null) continue;
                List<Thing> things = BuildingThingsOnMap(map);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null || t.Destroyed || t.thingIDNumber != facilityId) continue;
                    CompGroundCraftFacility? comp = t.TryGetComp<CompGroundCraftFacility>();
                    if (comp != null)
                    {
                        facilityCache[facilityId] = comp;
                        return comp;
                    }
                }
            }
            return null;
        }

        private static bool IsAlive(CompGroundCraftFacility? comp)
            => comp != null && comp.parent != null && comp.parent.Spawned && comp.parent.Map != null && !comp.parent.Destroyed;

        /// <summary>同地图全部可用地表装配设施（UI 用来打开总装/发射台/制造列表）。</summary>
        public List<CompGroundCraftFacility> GetFacilitiesOnMap(Map? map, GroundFacilityRole? role = null)
        {
            var list = new List<CompGroundCraftFacility>();
            List<Thing> things = BuildingThingsOnMap(map);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed) continue;
                CompGroundCraftFacility? comp = t.TryGetComp<CompGroundCraftFacility>();
                if (comp == null || !comp.IsOperational) continue;
                if (role.HasValue && comp.Role != role.Value) continue;
                list.Add(comp);
            }
            list.Sort((a, b) => a.FacilityId.CompareTo(b.FacilityId));
            return list;
        }

        public int CountOrdersForFacility(int facilityId)
        {
            int n = 0;
            for (int i = 0; i < State.orders.Count; i++)
            {
                GroundCraftOrder? o = State.orders[i];
                if (o == null) continue;
                if (o.foundryFacilityId == facilityId || o.assemblyFacilityId == facilityId || o.launchPadFacilityId == facilityId) n++;
            }
            return n;
        }

        public GroundCraftOrder? GetOrder(int orderId) => State.FindOrder(orderId);

        public GroundLaunchResult? GetLaunchResult(GroundCraftOrder? order)
            => order == null ? null : State.FindResult(order.launchResultId);

        // ── 下单 / 订单操作（UI 入口）────────────────────────────────────

        public GroundCraftOrder? PlaceOrder(CraftDesign design, CompGroundCraftFacility foundry, bool standalone, out string error)
        {
            error = "";
            if (design == null) { error = "缺少设计。"; return null; }
            if (foundry == null || foundry.parent == null || foundry.parent.Map == null) { error = "制造设施无效。"; return null; }
            if (foundry.Role != GroundFacilityRole.Foundry) { error = "只有制造车间可以下制造订单。"; return null; }
            GroundCraftRole role = GroundCraftWork.RoleForKind(design.kind);
            if (role == GroundCraftRole.RocketStack)
            {
                error = "整箭直接设计请使用既有火箭组装器（CompRocketAssembler）；地表分体流程只接飞船 / 运载器 / 载荷设计。";
                return null;
            }
            if (!GroundCraftWork.IsGroundDesignKind(design.kind)) { error = $"设计类型 {design.kind} 不能在地表制造。"; return null; }
            GroundRocketAdapterOptions options = GroundRocketAdapter.DefaultOptions();
            GroundFacilityInfo facilityInfo = foundry.DescribeFacility();
            GroundManufacturingCheck gate = GroundManufacturingGate.Check(design, facilityInfo, options.PartLookup);
            if (!gate.allowed) { error = gate.reason; return null; }
            float work = GroundCraftWork.WorkRequired(design, options.PartLookup);
            GroundCraftOrder? order = GroundFlowEngine.CreateOrder(State, this, design, role, foundry.FacilityId, out error,
                standalone: standalone, workRequired: work, partLookup: options.PartLookup);
            DrainEvents();
            return order;
        }

        /// <summary>
        /// S04 整级复用下单：用已回收一级整级复用目标型号（通常为运载器设计），只制造/结算缺失件，不重复收费。
        /// · 兼容：订单带 recoveredStageId/reuseApplied，workRequired = 缺失件工时（全部复用为 0），回收级置 Reserved；
        /// · 不兼容：error 给出具体原因并返回 null；fallbackToNewBuild=true 时退化为全新制造订单，
        ///   返回非空订单且 error 写明退化原因（调用方据 order.reuseApplied 区分）。
        /// </summary>
        public GroundCraftOrder? PlaceReuseOrder(CraftDesign design, CompGroundCraftFacility foundry, int recoveredStageId,
            bool standalone, out string error, bool fallbackToNewBuild = false)
        {
            error = "";
            if (design == null) { error = "缺少设计。"; return null; }
            if (foundry == null || foundry.parent == null || foundry.parent.Map == null) { error = "制造设施无效。"; return null; }
            if (foundry.Role != GroundFacilityRole.Foundry) { error = "只有制造车间可以下制造订单。"; return null; }
            GroundCraftRole role = GroundCraftWork.RoleForKind(design.kind);
            if (role == GroundCraftRole.RocketStack || !GroundCraftWork.IsGroundDesignKind(design.kind))
            {
                error = "整级复用只接运载器 / 飞船 / 载荷地表设计（整箭直接设计仍走既有火箭组装器）。";
                return null;
            }
            GroundRocketAdapterOptions options = GroundRocketAdapter.DefaultOptions();
            GroundFacilityInfo facilityInfo = foundry.DescribeFacility();
            GroundManufacturingCheck gate = GroundManufacturingGate.Check(design, facilityInfo, options.PartLookup);
            if (!gate.allowed) { error = gate.reason; return null; }

            RecoveredStageService stageService = RecoveredStageService.Instance ?? RecoveredStageService.Require();
            RecoveredStageQuote quote = stageService.QuoteReuse(recoveredStageId, design,
                new RecoveredStageReuseOptions { PartLookup = options.PartLookup });
            if (!quote.compatible || !quote.usable)
            {
                if (fallbackToNewBuild)
                {
                    GroundCraftOrder? fallback = PlaceOrder(design, foundry, standalone, out string fallbackError);
                    if (fallback == null) { error = fallbackError; return null; }
                    fallback.reuseSummary = $"回收一级 #{recoveredStageId} 不可整级复用，已退化为全新制造：{quote.reason}";
                    error = fallback.reuseSummary;
                    return fallback;
                }
                error = "回收一级不可整级复用：" + quote.reason;
                return null;
            }

            GroundCraftOrder? order = GroundFlowEngine.CreateOrder(State, this, design, role, foundry.FacilityId,
                out error, standalone: standalone, workRequired: quote.remainingWork, partLookup: options.PartLookup,
                reuseQuote: quote, recoveredStageId: recoveredStageId);
            if (order == null) return null;
            if (!stageService.ReserveStage(recoveredStageId, order.orderId, out string reserveError))
            {
                // 状态在报价与预留之间变化（理论上单线程不会发生）：不留 0 工时白单，取消并释放。
                GroundFlowEngine.CancelOrder(State, this, order.orderId, out _);
                order.failureReason = "回收一级预留失败：" + reserveError;
                order.failureTarget = $"recovered-stage:{recoveredStageId}";
                error = order.failureReason;
                DrainEvents();
                return null;
            }
            DrainEvents();
            return order;
        }

        /// <summary>整级复用报价（兼容时只含缺失件；不兼容时带原因 + 退化新造工时）。</summary>
        public RecoveredStageQuote QuoteReuse(int recoveredStageId, CraftDesign design)
        {
            RecoveredStageService stageService = RecoveredStageService.Instance ?? RecoveredStageService.Require();
            return stageService.QuoteReuse(recoveredStageId, design,
                new RecoveredStageReuseOptions { PartLookup = GroundRocketAdapter.DefaultOptions().PartLookup });
        }

        public bool PauseOrder(int orderId, out string reason)
        {
            bool ok = GroundFlowEngine.PauseOrder(State, orderId, out reason);
            DrainEvents();
            return ok;
        }

        public bool ResumeOrder(int orderId, out string reason)
        {
            bool ok = GroundFlowEngine.ResumeOrder(State, orderId, out reason);
            DrainEvents();
            return ok;
        }

        public bool CancelOrder(int orderId, out string reason)
        {
            bool ok = GroundFlowEngine.CancelOrder(State, this, orderId, out reason);
            DrainEvents();
            return ok;
        }

        public bool RetryOrder(int orderId, out string reason)
        {
            bool ok = GroundFlowEngine.RetryOrder(State, this, orderId, out reason);
            DrainEvents();
            return ok;
        }

        public bool RequestAssembly(int orderId, out string reason)
        {
            bool ok = GroundFlowEngine.RequestAssembly(State, this, orderId, out reason);
            DrainEvents();
            return ok;
        }

        /// <summary>载荷开始工作的事件/钩子入口：默认 Unknown，不自动推断。</summary>
        public bool ReportPayloadOperating(int orderId, GroundPayloadOperatingState payloadState, string evidence = "")
        {
            bool ok = GroundFlowEngine.ReportPayloadOperating(State, orderId, payloadState, evidence);
            DrainEvents();
            return ok;
        }

        // ── 发射 ─────────────────────────────────────────────────────────

        /// <summary>供窗口/调试预览：按订单快照适配出发射计划（含 assumptions/blockers）。</summary>
        public GroundRocketPlan? BuildLaunchPlanForOrder(int orderId)
        {
            GroundCraftOrder? order = State.FindOrder(orderId);
            if (order == null) return null;
            return GroundRocketAdapter.BuildForOrder(order, GroundRocketAdapter.DefaultOptions());
        }

        /// <summary>
        /// 发射台触发发射：严格使用适配出的 RocketDesignSpec 调既有 LaunchService.LaunchFromGround。
        /// 触发成功只记 LaunchTriggered + Orbit=Pending + Payload=Unknown；入轨由 PollOrbit 按实际实体/群状态判定。
        /// 被拒（适配 blocker / LaunchService 返回 null）时订单留在待发射，可修正后重试。
        /// </summary>
        public bool TriggerLaunch(int orderId, out string reason)
        {
            reason = "";
            GroundCraftOrder? order = State.FindOrder(orderId);
            if (order == null) { reason = "订单不存在。"; return false; }
            if (!order.IsStack) { reason = "只有总装完成的整箭订单可以发射。"; return false; }
            if (order.paused) { reason = "订单已暂停。"; return false; }
            if (order.stage == GroundOrderStage.LaunchTriggered || order.stage == GroundOrderStage.OrbitAchieved)
            {
                reason = "该整箭已触发发射，不重复触发。";
                return false;
            }
            if (order.stage != GroundOrderStage.AtLaunchPad)
            {
                reason = $"整箭尚未到达发射台（当前：{GroundCraftWork.StageText(order.stage)}）。";
                return false;
            }
            CompGroundCraftFacility? pad = ResolveFacilityComp(order.launchPadFacilityId);
            if (pad == null || !pad.IsOperational || pad.parent == null || pad.parent.Map == null)
            {
                reason = $"发射台 #{order.launchPadFacilityId} 不存在或不可用。";
                GroundFlowEngine.RecordLaunchRejected(State, this, orderId, reason);
                DrainEvents();
                return false;
            }
            GroundCraftKit? kit = State.FindKit(order.kitId);
            if (kit == null || kit.state != GroundKitState.AtLaunchPad)
            {
                reason = $"整箭 kit #{order.kitId} 不在发射台（当前 {kit?.state.ToString() ?? "缺失"}）。";
                GroundFlowEngine.RecordLaunchRejected(State, this, orderId, reason);
                DrainEvents();
                return false;
            }

            GroundRocketPlan plan = GroundRocketAdapter.BuildForOrder(order, GroundRocketAdapter.DefaultOptions());
            if (plan.HasFatalBlockers)
            {
                reason = "发射前检查未通过：" + string.Join("；", plan.FatalBlockerMessages());
                GroundFlowEngine.RecordLaunchRejected(State, this, orderId, reason, plan);
                DrainEvents();
                return false;
            }

            RocketDesignSpec spec = GroundRocketAdapter.ToRocketSpec(plan);
            Map map = pad.parent.Map;
            IntVec3 center = pad.parent.OccupiedRect().CenterCell;
            // debug:true 与既有 CompRocketAssembler.DoLaunch 一致（地面发射台无舱内控制台/封闭房间）。
            // 既有 LaunchService 固定 includeCabin:false 并强制 CabinType=None；本服务不改它，只在结果里如实记录。
            SpaceEntity? entity = LaunchService.LaunchFromGround(map, center, spec, debug: true);
            if (entity == null)
            {
                reason = "LaunchService.LaunchFromGround 拒绝发射（站点/安全高度/推进/控制/TWR 等条件未过；详见游戏提示与日志）。";
                GroundFlowEngine.RecordLaunchRejected(State, this, orderId, reason, plan);
                DrainEvents();
                return false;
            }

            GroundLaunchResult? result = GroundFlowEngine.RecordLaunchTriggered(State, this, orderId,
                entity.EntityId, entity.GroupId,
                $"LaunchService 返回实体 entity={entity.EntityId}, group={entity.GroupId}；既有 LaunchService 固定 includeCabin:false + CabinType=None，mapCarriedToOrbit=false。");
            // S04：可回收整箭发射触发时把来源运载器设计入队；第一级回收件落地后由其配对登记为可复用回收级。
            if (result != null)
            {
                RecoveredStageService? stageService = RecoveredStageService.Instance
                    ?? (Current.Game != null ? RecoveredStageService.Require() : null);
                stageService?.NotifyLaunchTriggered(order, result);
            }
            DrainEvents();
            if (result == null)
            {
                reason = "LaunchService 已返回实体，但订单状态不允许记录触发结果（请检查订单阶段）。";
                return false;
            }
            return true;
        }

        // ── 入轨轮询（只认真实实体/群状态）────────────────────────────────

        private void PollOrbit()
        {
            if (State.orders.Count == 0) return;
            SpaceGameComp? spaceGame = Current.Game?.GetComponent<SpaceGameComp>();
            for (int i = 0; i < State.orders.Count; i++)
            {
                GroundCraftOrder? order = State.orders[i];
                if (order == null || order.stage != GroundOrderStage.LaunchTriggered) continue;
                GroundLaunchResult? result = State.FindResult(order.launchResultId);
                if (result == null || result.trigger != GroundLaunchTriggerState.Triggered) continue;
                if (spaceGame == null)
                {
                    if (!orbitPollWarned)
                    {
                        orbitPollWarned = true;
                        Log.Warning("[PFL] GroundCraftService: SpaceGameComp 缺失，无法轮询入轨状态（保持 Pending，不谎报已入轨）。");
                    }
                    continue;
                }
                GroundOrbitEvidence evidence = BuildOrbitEvidence(spaceGame, result);
                GroundFlowEngine.RecordOrbitEvidence(State, this, order.orderId, evidence);
            }
        }

        private static GroundOrbitEvidence BuildOrbitEvidence(SpaceGameComp spaceGame, GroundLaunchResult result)
        {
            var ev = new GroundOrbitEvidence();
            SpaceEntity? entity = spaceGame.GetEntityById(result.entityId);
            SpaceEntityGroup? group = spaceGame.GetGroupById(result.groupId);
            ev.trackedEntityExists = entity != null;
            ev.groupExists = group != null;
            if (group == null)
            {
                ev.detail = $"group={result.groupId} 不存在；entity={result.entityId}";
                return ev;
            }
            HashSet<int> ids = group.GetEntityIds();
            ev.groupEntityCount = ids.Count;
            ev.trackedEntityInGroup = ids.Contains(result.entityId);
            ev.isCircularOrbit = group.IsCircularOrbit;
            ev.hasPendingCircularize = group.HasPendingCircularize;
            ev.landed = group.landed;
            ev.orbitPositionMagnitude = group.CurrentOrbit.positionSystem.v.magnitude;
            ev.detail = $"group={group.GroupId}, isCircularOrbit={group.IsCircularOrbit}, circularRadius={group.circularRadius:F0}m";
            return ev;
        }

        // ── 可见转运物同步（GenSpawn/DeSpawn 移动真实 Thing；不创建空 Map）──

        private void SyncTransportThings()
        {
            if (State.transports.Count == 0 && !transportSyncDirty) return;
            transportSyncDirty = false;

            var existing = new Dictionary<int, Thing>();
            if (Find.Maps != null)
            {
                for (int m = 0; m < Find.Maps.Count; m++)
                {
                    Map map = Find.Maps[m];
                    List<Thing> things = BuildingThingsOnMap(map);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing t = things[i];
                        if (t == null || t.Destroyed) continue;
                        CompCraftTransportUnit? comp = t.TryGetComp<CompCraftTransportUnit>();
                        if (comp == null) continue;
                        if (comp.transportId < 0)
                        {
                            t.Destroy(DestroyMode.Vanish);
                            continue;
                        }
                        if (existing.ContainsKey(comp.transportId))
                        {
                            // 同 transportId 重复 Thing（坏档/重复触发）：只留一个。
                            t.Destroy(DestroyMode.Vanish);
                            continue;
                        }
                        existing[comp.transportId] = t;
                    }
                }
            }

            var desired = new HashSet<int>();
            for (int i = 0; i < State.transports.Count; i++)
            {
                GroundTransportState? tr = State.transports[i];
                if (tr == null || tr.plan == null || !tr.plan.pathFound || tr.plan.cells.Count == 0) continue;
                desired.Add(tr.transportId);
                GroundCell cell = tr.plan.Current;
                Map? map = FindMapById(tr.mapId);
                existing.TryGetValue(tr.transportId, out Thing? thing);
                if (thing == null)
                {
                    SpawnTransportThing(tr, map, cell);
                    continue;
                }
                CompCraftTransportUnit? comp = thing.TryGetComp<CompCraftTransportUnit>();
                if (comp != null && (comp.orderId != tr.orderId || comp.kitId != tr.kitId || comp.transportId != tr.transportId))
                    comp.Bind(tr);
                if (map != null)
                {
                    IntVec3 target = ResolveTransportCell(map, new IntVec3(cell.x, 0, cell.z), tr.transportId);
                    if (!thing.Spawned || thing.Map != map || thing.Position != target)
                        MoveTransportThing(thing, map, cell, tr.transportId);
                }
            }

            if (existing.Count > 0)
            {
                foreach (KeyValuePair<int, Thing> kv in existing)
                {
                    if (desired.Contains(kv.Key)) continue;
                    Thing? orphan = kv.Value;
                    if (orphan != null && !orphan.Destroyed) orphan.Destroy(DestroyMode.Vanish);
                }
            }
        }

        private void SpawnTransportThing(GroundTransportState tr, Map? map, GroundCell cell)
        {
            if (map == null)
            {
                Log.WarningOnce($"[PFL] GroundCraftService: 转运 #{tr.transportId} 的目标地图 mapId={tr.mapId} 不存在，无法生成可见转运物。", 0x47A001);
                return;
            }
            ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail("PF_GroundTransportUnit");
            if (def == null)
            {
                Log.ErrorOnce("[PFL] 缺少 ThingDef PF_GroundTransportUnit（见 1.7/Defs/Things/GroundAssembly/PF_GroundCraft.xml），无法生成可见转运物。", 0x47A002);
                return;
            }
            IntVec3 pos = ResolveTransportCell(map, new IntVec3(cell.x, 0, cell.z), tr.transportId);
            Thing thing = ThingMaker.MakeThing(def, null);
            thing.SetFaction(Faction.OfPlayer);
            CompCraftTransportUnit? comp = thing.TryGetComp<CompCraftTransportUnit>();
            comp?.Bind(tr);
            GenSpawn.Spawn(thing, pos, map, Rot4.North);
        }

        private static void MoveTransportThing(Thing thing, Map map, GroundCell cell, int selfTransportId)
        {
            IntVec3 desired = new IntVec3(cell.x, 0, cell.z);
            if (thing.Spawned) thing.DeSpawn(DestroyMode.Vanish);
            IntVec3 pos = ResolveTransportCell(map, desired, selfTransportId);
            GenSpawn.Spawn(thing, pos, map, Rot4.North);
        }

        /// <summary>
        /// GenSpawn.Spawn 的 WipeMode.Vanish 会清掉目标格已有 Thing（物品/蓝图等），所以可见转运物
        /// 只落在没有其他 Thing 的格；目标格被占用时在本格邻域找最近的空可走格（路径进度仍按纯核格前进）。
        /// 转运物自身（PF_GroundTransportUnit）不算占用，便于原地停留。
        /// </summary>
        private static IntVec3 ResolveTransportCell(Map map, IntVec3 desired, int selfTransportId)
        {
            if (!desired.InBounds(map)) desired = map.Center;
            if (desired.Walkable(map) && IsCellFreeForTransport(map, desired, selfTransportId)) return desired;
            for (int r = 1; r <= 4; r++)
            {
                IntVec3 best = IntVec3.Invalid;
                int bestScore = int.MaxValue;
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dz = -r; dz <= r; dz++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                        IntVec3 c = new IntVec3(desired.x + dx, 0, desired.z + dz);
                        if (!c.InBounds(map) || !c.Walkable(map) || !IsCellFreeForTransport(map, c, selfTransportId)) continue;
                        int score = Math.Abs(dx) + Math.Abs(dz);
                        if (bestScore == int.MaxValue || score < bestScore || (score == bestScore && (c.z < best.z || (c.z == best.z && c.x < best.x))))
                        {
                            best = c;
                            bestScore = score;
                        }
                    }
                }
                if (best.IsValid) return best;
            }
            return desired;
        }

        private static bool IsCellFreeForTransport(Map map, IntVec3 cell, int selfTransportId)
        {
            List<Thing> things = map.thingGrid.ThingsListAt(cell);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed) continue;
                if (t.def?.defName == "PF_GroundTransportUnit")
                {
                    CompCraftTransportUnit? other = t.TryGetComp<CompCraftTransportUnit>();
                    if (other != null && other.transportId == selfTransportId) continue; // 只忽略自己，别的转运物算占用
                }
                return false;
            }
            return true;
        }

        // ── 事件/消息 ────────────────────────────────────────────────────

        private void DrainEvents()
        {
            if (pendingEvents.Count == 0) return;
            var batch = new List<GroundFlowEvent>(pendingEvents);
            pendingEvents.Clear();
            for (int i = 0; i < batch.Count; i++)
            {
                GroundFlowEvent evt = batch[i];
                switch (evt.kind)
                {
                    case GroundFlowEventKind.OrderFailed:
                        Messages.Message(evt.message, MessageTypeDefOf.RejectInput, false);
                        break;
                    case GroundFlowEventKind.AssemblyCompleted:
                        Messages.Message(evt.message, MessageTypeDefOf.TaskCompletion, false);
                        break;
                    case GroundFlowEventKind.LaunchResultUpdated:
                        if (evt.message.Contains("OrbitAchieved"))
                            Messages.Message(evt.message, MessageTypeDefOf.TaskCompletion, false);
                        else if (evt.message.Contains("Rejected"))
                            Messages.Message(evt.message, MessageTypeDefOf.RejectInput, false);
                        break;
                    case GroundFlowEventKind.OrderCancelled:
                        Messages.Message(evt.message, MessageTypeDefOf.NeutralEvent, false);
                        break;
                    case GroundFlowEventKind.TransportCreated:
                    case GroundFlowEventKind.TransportArrived:
                    case GroundFlowEventKind.KitCreated:
                        Log.Message("[PFL/GroundFlow] " + evt.message);
                        break;
                }
            }
        }

        private static Map? FindMapById(int mapId)
        {
            if (mapId < 0 || Find.Maps == null) return null;
            for (int i = 0; i < Find.Maps.Count; i++)
            {
                Map map = Find.Maps[i];
                if (map != null && map.uniqueID == mapId) return map;
            }
            return null;
        }

        /// <summary>地图上全部建筑（含非玩家/调试生成）：按 Comp 过滤，避免依赖阵营列表漏掉设施。</summary>
        private static List<Thing> BuildingThingsOnMap(Map? map)
        {
            if (map?.listerThings == null) return new List<Thing>();
            return map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial);
        }

    }
}
