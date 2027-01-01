using System;
using System.Collections.Generic;
using System.Globalization;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>一次成功离坞的持久化记录：新图/实体/编队/已装件↔实体件映射（离坞后燃料账读取运行时实罐用）。</summary>
    public sealed class ShipyardDepartureRecord : IExposable
    {
        public int craftId = -1;
        public int shipyardId = -1;
        public int stationCraftId = -1;
        public int sourceMapId = -1;
        public int targetMapId = -1;
        public int entityId = -1;
        public int groupId = -1;
        public int cabinPartId = 1;
        public string operationId = "";
        public int tick = -1;
        public List<ShipyardLeaveDockPartMapping> parts = new();
        public List<string> notes = new();

        public void ExposeData()
        {
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref shipyardId, "shipyardId", -1);
            Scribe_Values.Look(ref stationCraftId, "stationCraftId", -1);
            Scribe_Values.Look(ref sourceMapId, "sourceMapId", -1);
            Scribe_Values.Look(ref targetMapId, "targetMapId", -1);
            Scribe_Values.Look(ref entityId, "entityId", -1);
            Scribe_Values.Look(ref groupId, "groupId", -1);
            Scribe_Values.Look(ref cabinPartId, "cabinPartId", 1);
            Scribe_Values.Look(ref operationId, "operationId", "");
            Scribe_Values.Look(ref tick, "tick", -1);
            Scribe_Collections.Look(ref parts, "parts", LookMode.Deep);
            Scribe_Collections.Look(ref notes, "notes", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                parts ??= new List<ShipyardLeaveDockPartMapping>();
                parts.RemoveAll(p => p == null);
                notes ??= new List<string>();
                operationId ??= "";
            }
        }
    }

    /// <summary>离坞预检快照（只读；UI 用它显示“检查离坞”的通过/阻塞原因）。</summary>
    public sealed class ShipyardLeaveDockPreview
    {
        public bool allowed;
        public string code = ShipyardLeaveDockCodes.Ok;
        public string message = "";
        public List<string> blockers = new();
        public List<string> notes = new();
        public int craftId = -1;
        public int shipyardId = -1;
        public int stationCraftId = -1;
        public int sourceMapId = -1;
        public int ownedCellCount;
        public int pendingDeckOrderCount;
        public int pendingConstructionCount;
        public int crossBoundaryThingCount;
        public bool hasAnchor;
        public int installedPartCount;
        public int mapWidth;
        public int mapHeight;
        public int mapOriginX;
        public int mapOriginZ;
        public string operationId = "";
    }

    /// <summary>离坞执行结果（成功/已幂等重放/预检拒绝/迁移失败已回滚/未恢复）。</summary>
    public sealed class ShipyardLeaveDockResult
    {
        public bool success;
        public bool alreadyCompleted;
        public string status = "rejected";
        public string code = "";
        public string message = "";
        public List<string> blockers = new();
        public List<string> notes = new();
        public int craftId = -1;
        public int shipyardId = -1;
        public int stationCraftId = -1;
        public int sourceMapId = -1;
        public int targetMapId = -1;
        public int entityId = -1;
        public int groupId = -1;
        public int ownedCellCount;
        public int mapWidth;
        public int mapHeight;
        public string operationId = "";
    }

    /// <summary>
    /// T8 离坞服务（GameComponent，持久化离坞记录）：
    /// · 预检：S 是船坞已完成订单的目标船、有来源图/归属格/有效站体锚点、无待完工甲板/待施工站用甲板/跨界物件、
    ///   已装件 Def 齐全、燃料账只含已装件储罐；
    /// · 执行：用 PFL_EmptyVacuumPocket 建独立图 → CraftMapMigration.TryMoveMany + 自定义 ICraftMoveFinalizer（只搬 S 归属格及内容，
    ///   在迁移事务内创建独立实体/编队、按 installedParts 还原外部 Part/损伤/燃料/控制/推进、继承站体运动、与站体不重叠、
    ///   挂图并 MarkLaunched、释放订单/工位）；任一关键绑定失败由 TryMoveMany 整体回滚原图/船籍/实体与工位；
    /// · 幂等：同一操作/已登记离坞后重试直接返回 AlreadyCompleted，不二次扣油/不重复建实体。
    /// 复用 CraftMapMigration 的迁移参与者/回滚（CraftDockingStateTransfer 等）；不修改 CraftDockingService 的 Undock/LeaveDock。
    /// </summary>
    public sealed class ShipyardLeaveDockService : GameComponent
    {
        /// <summary>新船独立图使用的空域底图生成器（T3 起 CraftMapMigration.CreateIndependentMap 支持显式 generator）。</summary>
        public const string IndependentMapGeneratorDefName = "PFL_EmptyVacuumPocket";

        private List<ShipyardDepartureRecord> departures = new();

        public ShipyardLeaveDockService(Game game) { }

        public static ShipyardLeaveDockService? Instance => Current.Game?.GetComponent<ShipyardLeaveDockService>();

        public static ShipyardLeaveDockService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("ShipyardLeaveDockService requires Current.Game.");
            ShipyardLeaveDockService? service = game.GetComponent<ShipyardLeaveDockService>();
            if (service == null)
            {
                service = new ShipyardLeaveDockService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<ShipyardDepartureRecord> Departures => departures;

        public ShipyardDepartureRecord? FindDeparture(int craftId)
        {
            for (int i = 0; i < departures.Count; i++)
                if (departures[i] != null && departures[i].craftId == craftId) return departures[i];
            return null;
        }

        public bool HasDeparted(int craftId) => FindDeparture(craftId) != null;

        public static string DefaultOperationId(int shipyardId, int craftId)
            => "shipyard-leave:" + shipyardId.ToString(CultureInfo.InvariantCulture) + ":" + craftId.ToString(CultureInfo.InvariantCulture);

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref departures, "shipyardDepartures", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                departures ??= new List<ShipyardDepartureRecord>();
                departures.RemoveAll(d => d == null);
            }
        }

        public override void StartedNewGame()
        {
            departures = new List<ShipyardDepartureRecord>();
        }

        // ── 离坞记录/燃料实体映射（也供 CraftFuelingService 读运行时实罐）──────────

        /// <summary>登记一条成功离坞记录（幂等：同 craftId 同 operationId 同实体返回 true）。</summary>
        public bool TryRecordDeparture(ShipyardDepartureRecord? record, out string reason)
        {
            reason = "";
            if (record == null) { reason = "离坞记录为空。"; return false; }
            if (record.craftId < 0 || string.IsNullOrWhiteSpace(record.operationId)) { reason = "离坞记录缺少 craftId 或 operationId。"; return false; }
            ShipyardDepartureRecord? existing = FindDeparture(record.craftId);
            if (existing != null)
            {
                if (existing.operationId == record.operationId && existing.entityId == record.entityId) return true;
                reason = $"船 #{record.craftId} 已有另一条离坞记录（{existing.operationId}），拒绝覆盖。";
                return false;
            }
            departures.Add(record);
            return true;
        }

        /// <summary>读取已离坞船在运行时实体上的真实罐质量（按离坞记录 instanceId→partId 映射）；未离坞或读不到返回 false 并给原因。</summary>
        public bool TryGetRuntimeTankMass(int craftId, string partInstanceId, out float massKg, out string reason)
        {
            massKg = 0f;
            reason = "";
            ShipyardDepartureRecord? dep = FindDeparture(craftId);
            if (dep == null) { reason = "尚未登记离坞记录。"; return false; }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { reason = "缺少 SpaceGameComp。"; return false; }
            SpaceEntity? entity = sg.GetEntityById(dep.entityId);
            if (entity == null) { reason = $"离坞实体 E{dep.entityId} 不存在。"; return false; }
            ShipyardLeaveDockPartMapping? mapping = null;
            for (int i = 0; i < dep.parts.Count; i++)
                if (dep.parts[i] != null && dep.parts[i].instanceId == partInstanceId) { mapping = dep.parts[i]; break; }
            if (mapping == null) { reason = $"离坞记录里没有已装件 {partInstanceId} 的实体件映射。"; return false; }
            SpacePart? part = entity.GetPartById(mapping.partId);
            if (part == null) { reason = $"实体 E{dep.entityId} 上没有 partId={mapping.partId}（{partInstanceId}）。"; return false; }
            PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
            if (tank == null) { reason = $"实体件 P{mapping.partId}（{partInstanceId}）不是储罐。"; return false; }
            massKg = (float)tank.massKg;
            return true;
        }

        /// <summary>便捷重载：读不到时返回 false（调用方按账本已有值处理并记说明）。</summary>
        public bool TryGetRuntimeTankMass(int craftId, string partInstanceId, out float massKg)
            => TryGetRuntimeTankMass(craftId, partInstanceId, out massKg, out _);

        /// <summary>把账本上已装件储罐的 actualKg 写回离坞实体的真实罐 + 重建显式推进池（离坞后的通用加注/抽取同步用）。</summary>
        public bool PushLedgerToRuntime(int craftId, out string message)
        {
            message = "";
            ShipyardDepartureRecord? dep = FindDeparture(craftId);
            if (dep == null) { message = $"船 #{craftId} 尚未离坞。"; return false; }
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? craft = registry?.Get(craftId);
            if (craft == null) { message = $"找不到船籍 #{craftId}。"; return false; }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceEntity? entity = sg?.GetEntityById(dep.entityId);
            if (entity == null) { message = $"离坞实体 E{dep.entityId} 不存在。"; return false; }
            CraftFuelingService? fuel = CraftFuelingService.Instance;
            if (fuel == null || !fuel.TryGetRecord(craftId, out FuelCraftRecord record)) { message = $"船 #{craftId} 缺少燃料账。"; return false; }
            int updated = 0;
            for (int i = 0; i < dep.parts.Count; i++)
            {
                ShipyardLeaveDockPartMapping map = dep.parts[i];
                if (map == null) continue;
                PartPlacement? placement = craft.FindInstalledPart(map.instanceId);
                if (placement == null) continue;
                ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(placement.defName);
                if (def == null || !(def.tankCapacityKg > 0f)) continue;
                FuelTankRecord? tankRecord = record.tanks.Find(t => t != null && !t.isPayload && t.partId == placement.instanceId && t.stageId == placement.stageId);
                if (tankRecord == null) { message = $"燃料账缺少储罐 {placement.instanceId}。"; return false; }
                SpacePart? part = entity.GetPartById(map.partId);
                PropellantTankComponentData? tank = part?.GetComponent<PropellantTankComponentData>();
                if (tank == null) { message = $"实体件 P{map.partId}（{map.instanceId}）不是储罐。"; return false; }
                if (Math.Abs(tank.capacityKg - def.tankCapacityKg) > 1e-3)
                {
                    message = $"储罐 {placement.instanceId} 容量不一致（Def {def.tankCapacityKg:0.##} / 实体 {tank.capacityKg:0.##}）。";
                    return false;
                }
                tank.massKg = Math.Clamp((double)tankRecord.actualKg, 0.0, tank.capacityKg);
                updated++;
            }
            if (!ShipyardFuelRuntime.TrySyncPropulsionFromTankParts(entity, out string propNote)) { message = propNote; return false; }
            message = $"已把 #{craftId} 的 {updated} 个账本储罐写回实体的真实罐（{propNote}）。";
            return true;
        }

        // ── 预检 ────────────────────────────────────────────────────────

        /// <summary>只读预检：检查订单/归属/待完工甲板/跨界物件/有效锚点/已装件 Def/燃料账/图规划。不改任何状态。</summary>
        public ShipyardLeaveDockPreview Preview(int craftId)
        {
            var preview = new ShipyardLeaveDockPreview { craftId = craftId };
            var facts = new ShipyardLeaveDockFacts { craftId = craftId };
            var notes = new List<string>();
            CraftRegistry? registry = CraftRegistry.Instance;
            ShipyardManager? manager = ShipyardManager.Instance;
            CraftFuelingService? fueling = CraftFuelingService.Instance;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            CraftRecord? ship = registry?.Get(craftId);
            if (Current.Game == null || registry == null || ship == null)
            {
                facts.craftExists = false;
                return FinishPreview(preview, facts, notes, manager);
            }
            facts.craftExists = true;
            facts.craftKind = ship.kind;
            facts.craftState = ship.state;
            facts.sourceMapId = ship.mapId;
            facts.isBaseCraft = ship.isBaseCraft;
            facts.hasPrimaryMapKeeper = CraftCapabilityService.Has(ship, CraftCapabilities.PrimaryMapKeeper);
            facts.hasExistingEntity = ship.entityId >= 0 || ship.groupId >= 0;

            ShipyardRuntime? rt = manager?.FindRuntimeForCraft(craftId);
            if (rt != null) { facts.hasShipyardRuntime = true; facts.shipyardId = rt.shipyardId; }
            ShipyardOrder? order = rt?.order;
            facts.hasOrder = order != null;
            if (order != null)
            {
                facts.orderTargetsCraft = order.craftId == craftId;
                facts.orderCompleted = order.status == ShipyardOrderStatus.Completed;
                facts.orderCancelled = order.status == ShipyardOrderStatus.Cancelled;
            }

            Map? map = ship.mapId >= 0 ? CraftRegistry.FindMap(ship.mapId) : null;
            facts.sourceMapLoaded = map != null;
            facts.sourceMapTracked = map != null && CraftMapRules.IsTrackedSpaceMap(map);
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            IntVec3[] owned = comp != null ? comp.GetCells(craftId) : Array.Empty<IntVec3>();
            facts.ownedCellCount = owned.Length;
            if (comp != null)
            {
                foreach (PendingDeckOrder pending in comp.PendingOrders)
                    if (pending != null && pending.craftId == craftId) facts.pendingDeckOrderCount++;
                foreach (PendingDeckConstruction pending in comp.PendingConstructions)
                    if (pending != null && pending.craftId == craftId) facts.pendingConstructionCount++;
            }
            if (map != null && owned.Length > 0) ScanCrossBoundaryThings(map, owned, facts, notes);

            CraftRecord? station = map != null ? registry.GetBaseCraft(map) : null;
            if (station == null)
            {
                facts.anchorDetail = "来源图没有基准站体船籍";
            }
            else
            {
                facts.anchorCraftExists = true;
                facts.anchorCraftIsBase = station.isBaseCraft;
                SpaceEntity? stationEntity = sg != null && station.entityId >= 0 ? sg.GetEntityById(station.entityId) : null;
                SpaceEntityGroup? stationGroup = sg != null && station.groupId >= 0 ? sg.GetGroupById(station.groupId) : null;
                facts.anchorEntityExists = stationEntity != null;
                facts.anchorGroupActive = stationGroup != null && stationGroup.IsActive;
                facts.anchorEntityInGroup = stationEntity != null && stationGroup != null && stationEntity.GroupId == stationGroup.GroupId;
                if (stationGroup == null) facts.anchorDetail = "站体没有真实太空编队";
                else if (stationEntity == null) facts.anchorDetail = "站体没有真实太空实体";
                else if (!facts.anchorEntityInGroup) facts.anchorDetail = $"站体实体 E{stationEntity.EntityId} 不属于编队 G{station.groupId}";
                else
                {
                    DVector3 pos = stationGroup.CurrentOrbit.positionSystem.v;
                    DVector3 vel = stationGroup.CurrentOrbit.velocitySystem.v;
                    bool finite = IsFinite(pos) && IsFinite(vel);
                    bool ok = finite && stationGroup.CelestialBodyId >= 0
                        && pos.magnitude > ShipyardLeaveDockRules.MinAnchorPositionMagnitude
                        && vel.magnitude > ShipyardLeaveDockRules.MinAnchorVelocityMagnitude;
                    facts.anchorOrbitValid = ok;
                    if (!ok) facts.anchorDetail = $"站体轨道状态无效（天体 {stationGroup.CelestialBodyId}，|r|={pos.magnitude:0.#}，|v|={vel.magnitude:0.#}）";
                }
                SpaceMapComp? mapComp = map!.GetComponent<SpaceMapComp>();
                facts.sourceMapOwnerMatchesAnchor = mapComp != null && station.entityId >= 0 && mapComp.ownerEntityId == station.entityId;
                if (!facts.sourceMapOwnerMatchesAnchor)
                    facts.sourceMapOwnerDetail = mapComp == null ? "源图缺少 SpaceMapComp" : $"源图宿主实体 E{mapComp.ownerEntityId} 不是站体实体 E{station.entityId}";
            }

            FuelSummary? fuelSummary = fueling?.GetActualFuel(craftId);
            var activeParts = new List<PartPlacement>();
            var activeDefs = new List<ShipPartDef?>();
            if (ship.installedParts != null)
            {
                for (int i = 0; i < ship.installedParts.Count; i++)
                {
                    PartPlacement? p = ship.installedParts[i];
                    if (p == null || p.cancelled) continue;
                    activeParts.Add(p);
                    ShipPartDef? def = null;
                    try { def = DefDatabase<ShipPartDef>.GetNamedSilentFail(p.defName); } catch { }
                    if (def == null) facts.missingPartDefCount++;
                    activeDefs.Add(def);
                }
            }
            facts.installedPartCount = activeParts.Count;
            if (fuelSummary != null)
            {
                var unbacked = new List<string>();
                for (int i = 0; i < fuelSummary.tanks.Count; i++)
                {
                    FuelTankRecord tank = fuelSummary.tanks[i];
                    if (tank == null) continue;
                    bool externalPartTank = !tank.isPayload && !tank.isManual
                        && !(tank.partId ?? "").StartsWith("bld:", StringComparison.Ordinal);
                    if (!externalPartTank)
                    {
                        if (Math.Max(0f, tank.actualKg) > 0.5f) unbacked.Add(tank.Key + "=" + tank.actualKg.ToString("0.#", CultureInfo.InvariantCulture) + "kg");
                        continue;
                    }
                    int match = -1;
                    for (int a = 0; a < activeParts.Count; a++)
                        if (activeParts[a].instanceId == tank.partId && activeParts[a].stageId == tank.stageId) { match = a; break; }
                    if (match < 0)
                    {
                        if (Math.Max(0f, tank.actualKg) > 0.5f) unbacked.Add(tank.Key + "=" + tank.actualKg.ToString("0.#", CultureInfo.InvariantCulture) + "kg");
                        continue;
                    }
                    ShipPartDef? def = activeDefs[match];
                    if (def != null && def.tankCapacityKg > 0f && activeParts[match].isDestroyed && tank.actualKg > 0.5f)
                        facts.destroyedTankWithFuelCount++;
                }
                facts.unbackedTankCount = unbacked.Count;
                facts.unbackedTankDetail = string.Join(",", unbacked);
            }

            if (owned.Length > 0)
            {
                var lx = new List<int>(owned.Length);
                var lz = new List<int>(owned.Length);
                for (int i = 0; i < owned.Length; i++)
                {
                    (int x, int z) = CraftMapMath.InverseRotateCell(owned[i].x - ship.originX, owned[i].z - ship.originZ, ship.yawSteps);
                    lx.Add(x);
                    lz.Add(z);
                }
                var plan = ShipyardLeaveDockRules.PlanExtractionMap(lx, lz);
                facts.mapPlanValid = plan.ok;
                facts.mapWidth = plan.width;
                facts.mapHeight = plan.height;
                facts.mapOriginX = plan.originX;
                facts.mapOriginZ = plan.originZ;
                facts.mapPlanDetail = plan.error;
            }
            preview.shipyardId = facts.shipyardId >= 0 ? facts.shipyardId : ship.shipyardId;
            preview.stationCraftId = station?.craftId ?? -1;
            preview.sourceMapId = ship.mapId;
            preview.ownedCellCount = facts.ownedCellCount;
            preview.pendingDeckOrderCount = facts.pendingDeckOrderCount;
            preview.pendingConstructionCount = facts.pendingConstructionCount;
            preview.crossBoundaryThingCount = facts.crossBoundaryThingCount;
            preview.hasAnchor = facts.anchorCraftExists && facts.anchorCraftIsBase && facts.anchorEntityExists && facts.anchorGroupActive && facts.anchorEntityInGroup && facts.anchorOrbitValid && facts.sourceMapOwnerMatchesAnchor;
            preview.installedPartCount = facts.installedPartCount;
            preview.mapWidth = facts.mapWidth;
            preview.mapHeight = facts.mapHeight;
            preview.mapOriginX = facts.mapOriginX;
            preview.mapOriginZ = facts.mapOriginZ;
            preview.operationId = DefaultOperationId(preview.shipyardId, craftId);
            ShipyardLeaveDockAssessment assessment = ShipyardLeaveDockRules.Evaluate(facts);
            preview.allowed = assessment.allowed;
            preview.code = assessment.code;
            preview.message = assessment.message;
            preview.blockers.AddRange(assessment.blockers);
            preview.notes.AddRange(notes);
            return preview;
        }

        private static ShipyardLeaveDockPreview FinishPreview(ShipyardLeaveDockPreview preview, ShipyardLeaveDockFacts facts, List<string> notes, ShipyardManager? manager)
        {
            ShipyardLeaveDockAssessment assessment = ShipyardLeaveDockRules.Evaluate(facts);
            preview.allowed = assessment.allowed;
            preview.code = assessment.code;
            preview.message = assessment.message;
            preview.blockers.AddRange(assessment.blockers);
            preview.notes.AddRange(notes);
            preview.operationId = DefaultOperationId(preview.shipyardId, facts.craftId);
            return preview;
        }

        private static bool IsFinite(DVector3 v)
            => !double.IsNaN(v.x) && !double.IsInfinity(v.x) && !double.IsNaN(v.y) && !double.IsInfinity(v.y) && !double.IsNaN(v.z) && !double.IsInfinity(v.z);

        /// <summary>扫描与 S 归属格相交的 Thing：占用格跨出 S 归属格（或站用船坞设施落在船体格上）即计入跨界，阻止带走 C/他船内容。</summary>
        private static void ScanCrossBoundaryThings(Map map, IntVec3[] owned, ShipyardLeaveDockFacts facts, List<string> notes)
        {
            var ownedSet = new HashSet<IntVec3>(owned);
            try
            {
                ListerThings? lister = map.listerThings;
                if (lister == null)
                {
                    notes.Add("地图物件表不可用（未完全初始化的地图/测试夹具）：未扫描跨界物件。");
                    return;
                }
                foreach (Thing thing in lister.AllThings)
                {
                    if (thing == null || thing.Destroyed || !thing.Spawned || thing.Map != map) continue;
                    if (thing.def == null || thing.def.category == ThingCategory.Mote || thing.def.category == ThingCategory.Projectile) continue;
                    CellRect rect = thing.OccupiedRect();
                    bool intersects = false, outside = false;
                    foreach (IntVec3 c in rect.Cells)
                    {
                        if (ownedSet.Contains(c)) intersects = true;
                        else outside = true;
                    }
                    if (!intersects) continue;
                    bool stationYard = thing.TryGetComp<CompShipyardCore>() != null
                        || thing.TryGetComp<CompShipyardFacility>() != null
                        || thing.TryGetComp<CompShipyardAccess>() != null;
                    if (!outside && !stationYard) continue;
                    facts.crossBoundaryThingCount++;
                    if (string.IsNullOrEmpty(facts.crossBoundaryDetail))
                        facts.crossBoundaryDetail = (thing.LabelShort ?? thing.def.defName) + "@(" + thing.Position.x + "," + thing.Position.z + ")";
                }
            }
            catch (Exception e)
            {
                notes.Add("跨界物件扫描异常（未当作通过）：" + e.Message);
                facts.crossBoundaryThingCount++;
                if (string.IsNullOrEmpty(facts.crossBoundaryDetail)) facts.crossBoundaryDetail = "扫描异常：" + e.Message;
            }
        }

        // ── 执行离坞（事务）─────────────────────────────────────────────

        /// <summary>
        /// 执行离坞：预检 → 新建空域独立图 → TryMoveMany（内部 finalizer 建实体/编队/挂图/释放订单）→ 登记离坞记录。
        /// 任一关键步骤失败由 TryMoveMany 回滚原图/船籍/实体/工位；离坞失败保留已成功加注结果，重试不二次扣油。
        /// operationId 缺省用 DefaultOperationId（shipyardId+craftId，稳定防重）。
        /// </summary>
        public ShipyardLeaveDockResult TryLeaveDock(int craftId, string? operationId = null)
        {
            var result = new ShipyardLeaveDockResult { craftId = craftId };
            if (Current.Game == null) return FailLeave(result, "rejected", ShipyardLeaveDockCodes.CraftMissing, "不在游戏内，无法离坞。");
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return FailLeave(result, "rejected", ShipyardLeaveDockCodes.CraftMissing, "缺少船籍表，无法离坞。");
            CraftRecord? ship = registry.Get(craftId);
            if (ship == null) return FailLeave(result, "rejected", ShipyardLeaveDockCodes.CraftMissing, $"找不到航天器 #{craftId}。");

            ShipyardDepartureRecord? existingDeparture = FindDeparture(craftId);
            if (existingDeparture != null) return AlreadyCompleted(result, existingDeparture);

            string op = string.IsNullOrWhiteSpace(operationId) ? DefaultOperationId(ship.shipyardId, craftId) : operationId!.Trim();
            result.operationId = op;
            ShipSurfaceTransferLedger? ledger = Current.Game.GetComponent<ShipSurfaceTransferLedger>();
            if (ledger != null && ledger.IsCompleted(CraftMapMigration.MoveOperationKey(op, craftId)))
                return ReconcileAlreadyMigrated(ship, op, result);

            ShipyardLeaveDockPreview preview = Preview(craftId);
            result.shipyardId = preview.shipyardId;
            result.stationCraftId = preview.stationCraftId;
            result.sourceMapId = preview.sourceMapId;
            result.ownedCellCount = preview.ownedCellCount;
            result.mapWidth = preview.mapWidth;
            result.mapHeight = preview.mapHeight;
            result.blockers.AddRange(preview.blockers);
            result.notes.AddRange(preview.notes);
            if (!preview.allowed) return FailLeave(result, "rejected", preview.code, preview.message);

            Map? newMap = null;
            try
            {
                newMap = CraftMapMigration.CreateIndependentMap(preview.mapWidth, preview.mapHeight,
                    CraftMapMigration.IndependentMapTagPrefix + craftId.ToString(CultureInfo.InvariantCulture) + "-shipyard", IndependentMapGeneratorDefName);
            }
            catch (Exception e)
            {
                return FailLeave(result, "rejected", ShipyardLeaveDockCodes.MapCreateFailed, "创建独立空域图异常：" + e.Message);
            }
            if (newMap == null)
                return FailLeave(result, "rejected", ShipyardLeaveDockCodes.MapCreateFailed,
                    $"创建独立空域图失败（需要 {IndependentMapGeneratorDefName} 生成器与可用锚点地图），未做任何迁移/扣料。");
            result.targetMapId = newMap.uniqueID;

            CraftRecord? station = preview.stationCraftId >= 0 ? registry.Get(preview.stationCraftId) : null;
            if (station == null)
            {
                try { CraftMapMigration.DestroyTrackedMap(newMap); } catch { }
                return FailLeave(result, "rejected", ShipyardLeaveDockCodes.StationMissing, "找不到离坞锚点站体船籍。");
            }
            var finalizer = new ShipyardEntityBindFinalizer(this, ship, station, newMap, preview);
            var spec = new CraftMoveSpec
            {
                craftId = craftId, targetMap = newMap, targetOriginX = preview.mapOriginX, targetOriginZ = preview.mapOriginZ,
                targetYawSteps = 0, ownsTargetMap = true, keepSourceMap = true, baseCraftId = craftId
            };
            CraftMoveBatchResult batch;
            try
            {
                batch = CraftMapMigration.TryMoveMany(new[] { spec }, op, finalizer);
            }
            catch (Exception e)
            {
                result.notes.Add("离坞迁移异常：" + e.Message);
                return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.MigrationFailedUnrecovered,
                    "离坞迁移异常，状态可能未恢复，需要人工核对：" + e.Message);
            }
            if (batch.status == CraftMoveBatchStatus.Rejected)
            {
                try { CraftMapMigration.DestroyTrackedMap(newMap); } catch { }
                result.blockers.AddRange(batch.failures.ConvertAll(f => f?.message ?? ""));
                return FailLeave(result, "rejected", ShipyardLeaveDockCodes.MigrationRejected, batch.message);
            }
            if (batch.status == CraftMoveBatchStatus.FailedRecovered)
                return FailLeave(result, "failed-recovered", ShipyardLeaveDockCodes.MigrationFailedRecovered, batch.message);
            if (batch.status == CraftMoveBatchStatus.FailedUnrecovered)
                return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.MigrationFailedUnrecovered, batch.message + "；需要人工恢复。");
            if (batch.status == CraftMoveBatchStatus.AlreadyCompleted)
            {
                try { CraftMapMigration.DestroyTrackedMap(newMap); } catch { }
                return ReconcileAlreadyMigrated(ship, op, result);
            }
            if (finalizer.EntityId < 0 || finalizer.Built == null)
                return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.EntityBindFailed,
                    "离坞迁移已完成但未记录到新建实体/已装件映射，需要人工核对（不重复建船）。");

            var record = new ShipyardDepartureRecord
            {
                craftId = craftId, shipyardId = preview.shipyardId, stationCraftId = preview.stationCraftId,
                sourceMapId = preview.sourceMapId, targetMapId = newMap.uniqueID,
                entityId = finalizer.EntityId, groupId = finalizer.GroupId, cabinPartId = finalizer.Built.cabinPartId,
                operationId = op, tick = Find.TickManager?.TicksGame ?? -1,
                parts = finalizer.Built.parts
            };
            record.notes.AddRange(finalizer.Notes);
            if (!TryRecordDeparture(record, out string recWhy))
                return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.PostVerifyFailed,
                    "离坞已完成但登记离坞记录失败：" + recWhy + "；不重复建船，请人工核对。");
            if (!VerifyDepartureState(ship, station, newMap, record, out string verifyError))
                return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.PostVerifyFailed,
                    "离坞后核对失败：" + verifyError + "；不重复建船，请人工核对。");

            result.success = true;
            result.status = "completed";
            result.code = ShipyardLeaveDockCodes.Ok;
            result.entityId = record.entityId;
            result.groupId = record.groupId;
            result.message = $"离坞完成：{ship.name}（#{craftId}）已迁移到独立空域图 #{newMap.uniqueID}（{preview.mapWidth}x{preview.mapHeight}，{preview.ownedCellCount} 格），" +
                             $"独立实体 E{record.entityId}/编队 G{record.groupId}；站体 #{station.craftId} 与源图 #{preview.sourceMapId} 保留，订单/工位已释放。";
            result.notes.AddRange(finalizer.Notes);
            return result;
        }

        /// <summary>按目标船 craftId 自动查找其船坞订单后执行离坞。</summary>
        public ShipyardLeaveDockResult TryLeaveDockForCraft(int craftId, string? operationId = null) => TryLeaveDock(craftId, operationId);

        private static ShipyardLeaveDockResult FailLeave(ShipyardLeaveDockResult result, string status, string code, string message)
        {
            result.success = false;
            result.status = status;
            result.code = code;
            result.message = message;
            if (result.blockers.Count == 0 && !string.IsNullOrEmpty(message)) result.blockers.Add(message);
            return result;
        }

        private static ShipyardLeaveDockResult AlreadyCompleted(ShipyardLeaveDockResult result, ShipyardDepartureRecord dep)
        {
            result.success = true;
            result.alreadyCompleted = true;
            result.status = "already-completed";
            result.code = ShipyardLeaveDockCodes.AlreadyCompleted;
            result.craftId = dep.craftId;
            result.shipyardId = dep.shipyardId;
            result.stationCraftId = dep.stationCraftId;
            result.sourceMapId = dep.sourceMapId;
            result.targetMapId = dep.targetMapId;
            result.entityId = dep.entityId;
            result.groupId = dep.groupId;
            result.operationId = dep.operationId;
            result.message = $"船 #{dep.craftId} 已离坞（操作 {dep.operationId}，图 #{dep.targetMapId}，实体 E{dep.entityId}/G{dep.groupId}）；幂等重放不重复扣油/建船。";
            return result;
        }

        /// <summary>迁移台账已完成但离坞记录缺失（上次在清理阶段中断）：只核对并补记/释放工位，不再迁移或扣油。</summary>
        private ShipyardLeaveDockResult ReconcileAlreadyMigrated(CraftRecord ship, string op, ShipyardLeaveDockResult result)
        {
            result.operationId = op;
            ShipyardDepartureRecord? existing = FindDeparture(ship.craftId);
            if (existing != null) return AlreadyCompleted(result, existing);
            Map? map = ship.mapId >= 0 ? CraftRegistry.FindMap(ship.mapId) : null;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceEntity? entity = sg != null && ship.entityId >= 0 ? sg.GetEntityById(ship.entityId) : null;
            if (map == null || !CraftMapMigration.IsIndependentCraftMap(map) || entity == null || ship.groupId < 0)
                return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.PostVerifyFailed,
                    "迁移台账显示离坞已完成，但船不在独立图上或缺少实体/编队；未改动状态，需要人工核对。");
            if (ship.shipyardId >= 0)
            {
                ShipyardManager? manager = ShipyardManager.Instance;
                ShipyardRuntime? rt = manager?.Get(ship.shipyardId);
                if (rt != null && rt.order != null && rt.order.craftId == ship.craftId && rt.order.status == ShipyardOrderStatus.Completed)
                {
                    if (manager != null && !manager.TryReleaseCompletedOrder(ship.shipyardId, ship.craftId, out string why))
                        return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.PostVerifyFailed, "补释放工位失败：" + why);
                }
            }
            SpacePart? linked = entity.GetPartForMap(map.uniqueID);
            if (linked == null)
                return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.PostVerifyFailed, "已离坞实体没有挂到其独立图的舱盒 Part，需要人工核对。");
            var record = new ShipyardDepartureRecord
            {
                craftId = ship.craftId, shipyardId = ship.shipyardId, stationCraftId = -1,
                sourceMapId = -1, targetMapId = map.uniqueID, entityId = entity.EntityId, groupId = ship.groupId,
                cabinPartId = linked.partId, operationId = op, tick = Find.TickManager?.TicksGame ?? -1
            };
            if (ship.installedParts != null)
            {
                int nextPartId = 2;
                for (int i = 0; i < ship.installedParts.Count; i++)
                {
                    PartPlacement? p = ship.installedParts[i];
                    if (p == null || p.cancelled) continue;
                    record.parts.Add(new ShipyardLeaveDockPartMapping { instanceId = p.instanceId, partId = nextPartId++ });
                }
            }
            if (!TryRecordDeparture(record, out string recWhy))
                return FailLeave(result, "failed-unrecovered", ShipyardLeaveDockCodes.PostVerifyFailed, "补登记离坞记录失败：" + recWhy);
            return AlreadyCompleted(result, record);
        }

        /// <summary>离坞后独立核对（真实 Map 上）：图/实体/编队/挂图/订单释放/与站体不重叠。</summary>
        public static bool VerifyDepartureState(CraftRecord ship, CraftRecord station, Map newMap, ShipyardDepartureRecord record, out string error)
        {
            error = "";
            if (ship == null || station == null || newMap == null || record == null) { error = "缺少核对对象。"; return false; }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { error = "缺少 SpaceGameComp。"; return false; }
            if (!CraftMapMigration.IsIndependentCraftMap(newMap)) { error = $"新图 #{newMap.uniqueID} 不是独立航天器图。"; return false; }
            if (newMap.Parent is not SpacecraftMapParent parent || parent.state != SpacecraftState.InSpace)
            {
                error = $"新图 #{newMap.uniqueID} 未标记在轨（SpacecraftMapParent.state）。";
                return false;
            }
            if (ship.mapId != newMap.uniqueID) { error = $"船籍地图 {ship.mapId} ≠ 新图 {newMap.uniqueID}。"; return false; }
            if (!ship.isBaseCraft) { error = "离坞船不是新图的基准船籍。"; return false; }
            if (ship.entityId != record.entityId || ship.groupId != record.groupId) { error = "船籍实体/编队与离坞记录不一致。"; return false; }
            SpaceEntity? entity = sg.GetEntityById(record.entityId);
            SpaceEntityGroup? group = sg.GetGroupById(record.groupId);
            if (entity == null) { error = $"离坞实体 E{record.entityId} 不存在。"; return false; }
            if (group == null || !group.IsActive) { error = $"离坞编队 G{record.groupId} 不存在或失活。"; return false; }
            if (entity.GroupId != record.groupId) { error = $"实体 E{record.entityId} 不属于编队 G{record.groupId}。"; return false; }
            if (!entity.HasMap || entity.MapId != newMap.uniqueID) { error = $"实体 E{record.entityId} 未挂到新图 {newMap.uniqueID}。"; return false; }
            SpacePart? cabin = entity.GetPartById(record.cabinPartId);
            if (cabin == null || cabin.linkedMapId != newMap.uniqueID) { error = $"舱盒 Part P{record.cabinPartId} 未挂新图。"; return false; }
            SpaceMapComp? mapComp = newMap.GetComponent<SpaceMapComp>();
            if (mapComp == null || mapComp.ownerEntityId != entity.EntityId || mapComp.ownerPartId != record.cabinPartId)
            {
                error = $"新图宿主绑定不一致（ownerEntityId={mapComp?.ownerEntityId}, ownerPartId={mapComp?.ownerPartId}）。";
                return false;
            }
            for (int i = 0; i < record.parts.Count; i++)
            {
                ShipyardLeaveDockPartMapping m = record.parts[i];
                if (m == null || entity.GetPartById(m.partId) == null) { error = $"已装件 {m?.instanceId} 未在实体上恢复为 P{m?.partId}。"; return false; }
            }
            SpaceEntityGroup? stationGroup = sg.GetGroupById(station.groupId);
            if (stationGroup == null || !stationGroup.IsActive) { error = "站体编队缺失/失活（站被同步带走）。"; return false; }
            if (station.entityId < 0 || sg.GetEntityById(station.entityId) == null) { error = "站体实体缺失。"; return false; }
            if (group.GroupId == stationGroup.GroupId) { error = "离坞船与站体共用同一编队。"; return false; }
            DVector3 a = stationGroup.CurrentOrbit.positionSystem.v;
            DVector3 b = group.CurrentOrbit.positionSystem.v;
            double distance = (b - a).magnitude;
            float required = ShipyardLeaveDockRules.ComputeSeparationDistance(station.hullBounds.X, station.hullBounds.Z, ship.hullBounds.X, ship.hullBounds.Z);
            if (!(distance >= required - 1e-3)) { error = $"离坞编队与站体编队中心距 {distance:0.##} m < 安全间距 {required:0.##} m（可能重叠）。"; return false; }
            if (ship.shipyardId >= 0)
            {
                ShipyardRuntime? rt = ShipyardManager.Instance?.Get(ship.shipyardId);
                if (rt == null) { error = $"船坞 #{ship.shipyardId} 运行时缺失。"; return false; }
                if (rt.order != null && rt.order.craftId == ship.craftId) { error = $"离坞后船坞订单未释放（仍指向船 #{ship.craftId}）。"; return false; }
                if (rt.layout.isStarted || rt.layout.isPaused || rt.layout.craftId != -1) { error = "离坞后船坞工位未释放。"; return false; }
            }
            return true;
        }

        // ── 迁移事务内绑定（自定义 finalizer）────────────────────────────

        private sealed class AnchorSnapshot
        {
            public int groupId = -1;
            public int entityId = -1;
            public int celestialBodyId = -1;
            public int factionId = -1;
            public DVector3 position;
            public DVector3 velocity;
            public DVector3 angularVelocity;
            public DQuaternion rotation = DQuaternion.identity;
        }

        /// <summary>
        /// 在 CraftMapMigration.TryMoveMany 事务内完成 T8 严格绑定：
        /// 新建独立编队/实体（真实已装件/损伤/燃料/控制/推进）→ 继承站体运动 + 安全偏移（不重叠）→ 挂图 + MarkLaunched →
        /// 核对 → 释放订单/工位。任一失败抛异常，由 TryMoveMany 回滚地图/船籍并调用本类 Rollback 撤销实体/编队/工位。
        /// </summary>
        private sealed class ShipyardEntityBindFinalizer : ICraftMoveFinalizer
        {
            private readonly ShipyardLeaveDockService service;
            private readonly CraftRecord ship;
            private readonly CraftRecord station;
            private readonly Map newMap;
            private readonly ShipyardLeaveDockPreview preview;
            private readonly AnchorSnapshot anchor = new();
            private readonly float separationDistance;
            private readonly DVector3 separatedPosition;
            private readonly ShipyardRuntime? runtime;
            private readonly ShipyardOrder? orderSnapshot;
            private readonly bool oldIsStarted, oldIsPaused;
            private readonly int oldLayoutCraftId, oldLastPendingDeckCount;
            private readonly int oldEntityId, oldGroupId;
            private readonly int oldMapId, oldOriginX, oldOriginZ, oldYawSteps;
            private readonly bool oldIsBaseCraft;
            private CraftState oldState;
            private bool applied;
            private bool orderReleased;
            private bool mapOwnerSet;
            private SpaceEntity? entity;
            private SpaceEntityGroup? group;
            private SpaceMapComp? mapComp;
            public ShipyardBuiltShip? Built { get; private set; }
            public int EntityId => entity?.EntityId ?? -1;
            public int GroupId => group?.GroupId ?? -1;
            public List<string> Notes { get; } = new();

            public ShipyardEntityBindFinalizer(ShipyardLeaveDockService service, CraftRecord ship, CraftRecord station, Map newMap, ShipyardLeaveDockPreview preview)
            {
                this.service = service;
                this.ship = ship;
                this.station = station;
                this.newMap = newMap;
                this.preview = preview;
                oldEntityId = ship.entityId;
                oldGroupId = ship.groupId;
                oldMapId = ship.mapId;
                oldOriginX = ship.originX;
                oldOriginZ = ship.originZ;
                oldYawSteps = ship.yawSteps;
                oldIsBaseCraft = ship.isBaseCraft;
                oldState = ship.state;
                SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                SpaceEntityGroup? anchorGroup = sg != null && station.groupId >= 0 ? sg.GetGroupById(station.groupId) : null;
                if (anchorGroup != null)
                {
                    anchor.groupId = anchorGroup.GroupId;
                    anchor.entityId = station.entityId;
                    anchor.celestialBodyId = anchorGroup.CelestialBodyId;
                    anchor.factionId = anchorGroup.FactionId;
                    anchor.position = anchorGroup.CurrentOrbit.positionSystem.v;
                    anchor.velocity = anchorGroup.CurrentOrbit.velocitySystem.v;
                    anchor.angularVelocity = anchorGroup.angularVelocity;
                    anchor.rotation = anchorGroup.CurrentOrbit.rotation;
                }
                separationDistance = ShipyardLeaveDockRules.ComputeSeparationDistance(
                    station.hullBounds.X, station.hullBounds.Z, ship.hullBounds.X, ship.hullBounds.Z);
                separatedPosition = ShipyardLeaveDockRules.ComputeSeparatedPosition(anchor.position, anchor.rotation, separationDistance);
                ShipyardRuntime? rt = ShipyardManager.Instance?.FindRuntimeForCraft(ship.craftId);
                if (rt != null && rt.order != null && rt.order.craftId == ship.craftId)
                {
                    runtime = rt;
                    orderSnapshot = rt.order;
                    oldIsStarted = rt.layout.isStarted;
                    oldIsPaused = rt.layout.isPaused;
                    oldLayoutCraftId = rt.layout.craftId;
                    oldLastPendingDeckCount = rt.lastPendingDeckCount;
                }
            }

            public void Apply()
            {
                SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                if (sg == null) throw new InvalidOperationException("缺少 SpaceGameComp，无法创建离坞实体。");
                if (anchor.groupId < 0 || anchor.entityId < 0) throw new InvalidOperationException("站体锚点编队/实体缺失。");
                SpaceEntityGroup? anchorGroup = sg.GetGroupById(anchor.groupId);
                if (anchorGroup == null || !anchorGroup.IsActive) throw new InvalidOperationException($"站体锚点编队 G{anchor.groupId} 不存在或已失活。");
                if ((anchorGroup.CurrentOrbit.positionSystem.v - anchor.position).magnitude > 1e-6
                    || (anchorGroup.CurrentOrbit.velocitySystem.v - anchor.velocity).magnitude > 1e-6)
                    throw new InvalidOperationException("站体编队在离坞执行期间发生了位移/速度变化，拒绝继承过期运动状态。");

                CraftFuelingService? fuel = CraftFuelingService.Instance;
                if (fuel == null) throw new InvalidOperationException("缺少 CraftFuelingService，无法读取真实燃料账。");
                FuelSummary fuelSummary = fuel.GetActualFuel(ship.craftId);
                int entityId = sg.AllocEntityId();
                int groupId = sg.AllocGroupId();
                if (!ShipyardShipEntityBuilder.TryBuild(ship, fuelSummary, preview.mapWidth, preview.mapHeight, entityId, groupId, out ShipyardBuiltShip? built, out string buildError))
                    throw new InvalidOperationException("离坞实体装配失败：" + buildError);
                if (built == null) throw new InvalidOperationException("离坞实体装配返回空。");
                Built = built;
                entity = built.entity;
                entity.SetRotation(anchor.rotation);
                group = new SpaceEntityGroup(groupId, anchor.factionId)
                {
                    IsActive = true, IsMovable = true, IsCollidable = true,
                    CelestialBodyId = anchor.celestialBodyId,
                    angularVelocity = anchor.angularVelocity
                };
                group.CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)separatedPosition,
                    velocitySystem = (SystemVec3)anchor.velocity,
                    rotation = anchor.rotation
                };
                sg.RegisterGroup(group, GroupBirthKind.Instantiated);
                if (!ReferenceEquals(sg.GetGroupById(groupId), group)) throw new InvalidOperationException($"新编队 G{groupId} 注册失败。");
                sg.RegisterEntity(entity);
                if (!ReferenceEquals(sg.GetEntityById(entityId), entity)) throw new InvalidOperationException($"新实体 E{entityId} 注册失败。");
                if (!group.ContainsEntity(entityId)) group.AddEntity(entityId);
                ship.entityId = entityId;
                ship.groupId = groupId;
                ship.isBaseCraft = true;
                applied = true;

                SpaceMapGenerator.LinkEntityToMap(entity, newMap, built.cabinPartId);
                mapComp = newMap.GetComponent<SpaceMapComp>();
                if (mapComp == null) throw new InvalidOperationException($"新图 #{newMap.uniqueID} 缺少 SpaceMapComp。");
                mapOwnerSet = mapComp.ownerEntityId == entityId;
                if (!mapOwnerSet || mapComp.ownerPartId != built.cabinPartId)
                    throw new InvalidOperationException($"新图宿主绑定失败（ownerEntityId={mapComp.ownerEntityId}, ownerPartId={mapComp.ownerPartId}）。");
                if (newMap.Parent is not SpacecraftMapParent parent) throw new InvalidOperationException("新图缺少 SpacecraftMapParent（不是独立航天器图）。");
                parent.MarkLaunched();
                if (parent.state != SpacecraftState.InSpace) throw new InvalidOperationException("新图未进入在轨状态（MarkLaunched 失败）。");
                Notes.Add($"已创建独立实体 E{entityId}/编队 G{groupId}，继承站体 G{anchor.groupId} 运动并偏移 {separationDistance:0.#} m（不重叠）。");
            }

            public void Verify()
            {
                if (!applied || entity == null || group == null || Built == null)
                    throw new InvalidOperationException("离坞绑定尚未应用，无法核对。");
                SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                if (sg == null) throw new InvalidOperationException("缺少 SpaceGameComp。");
                if (!ReferenceEquals(sg.GetEntityById(entity.EntityId), entity)) throw new InvalidOperationException("离坞实体未注册到 SpaceGameComp。");
                if (!ReferenceEquals(sg.GetGroupById(group.GroupId), group)) throw new InvalidOperationException("离坞编队未注册到 SpaceGameComp。");
                if (!group.IsActive) throw new InvalidOperationException("离坞编队不是活跃状态。");
                if (!group.ContainsEntity(entity.EntityId)) throw new InvalidOperationException("离坞实体不在新编队中。");
                if (group.CelestialBodyId != anchor.celestialBodyId) throw new InvalidOperationException("离坞编队未继承站体参考天体。");
                DVector3 pos = group.CurrentOrbit.positionSystem.v;
                DVector3 vel = group.CurrentOrbit.velocitySystem.v;
                if ((pos - separatedPosition).magnitude > 1e-3) throw new InvalidOperationException($"离坞编队位置 {pos} ≠ 预期安全偏移位置 {separatedPosition}。");
                if ((vel - anchor.velocity).magnitude > 1e-3) throw new InvalidOperationException("离坞编队未继承站体速度。");
                if (Math.Abs(group.CurrentOrbit.rotation.x - anchor.rotation.x) > 1e-9 || Math.Abs(group.CurrentOrbit.rotation.y - anchor.rotation.y) > 1e-9
                    || Math.Abs(group.CurrentOrbit.rotation.z - anchor.rotation.z) > 1e-9 || Math.Abs(group.CurrentOrbit.rotation.w - anchor.rotation.w) > 1e-9
                    || Math.Abs(group.angularVelocity.x - anchor.angularVelocity.x) > 1e-9
                    || Math.Abs(group.angularVelocity.y - anchor.angularVelocity.y) > 1e-9
                    || Math.Abs(group.angularVelocity.z - anchor.angularVelocity.z) > 1e-9)
                    throw new InvalidOperationException("离坞编队未继承站体姿态/角速度。");
                if (!ship.isBaseCraft) throw new InvalidOperationException("离坞船不是新图基准船籍。");
                if (ship.entityId != entity.EntityId || ship.groupId != group.GroupId) throw new InvalidOperationException("船籍实体/编队指针不正确。");
                if (ship.mapId != newMap.uniqueID) throw new InvalidOperationException($"船籍地图指针 {ship.mapId} 未指向新图 {newMap.uniqueID}。");
                if (mapComp == null || mapComp.ownerEntityId != entity.EntityId || mapComp.ownerPartId != Built.cabinPartId)
                    throw new InvalidOperationException("新图宿主绑定在提交前丢失。");
                SpacePart? cabin = entity.GetPartById(Built.cabinPartId);
                if (cabin == null || cabin.linkedMapId != newMap.uniqueID) throw new InvalidOperationException("舱盒 Part 未挂新图。");
                if (newMap.Parent is not SpacecraftMapParent parent || parent.state != SpacecraftState.InSpace)
                    throw new InvalidOperationException("新图未标记在轨。");
                if (entity.Parts.Count != Built.parts.Count + 1) throw new InvalidOperationException($"实体部件数 {entity.Parts.Count} ≠ 已装件 {Built.parts.Count}+1。");
                double fuelSum = 0.0;
                for (int i = 0; i < Built.parts.Count; i++)
                {
                    ShipyardLeaveDockPartMapping m = Built.parts[i];
                    SpacePart? p = entity.GetPartById(m.partId);
                    if (p == null) throw new InvalidOperationException($"已装件 {m.instanceId} 未恢复为实体 P{m.partId}。");
                    PropellantTankComponentData? tank = p.GetComponent<PropellantTankComponentData>();
                    if (tank != null && !p.isDestroyed) fuelSum += tank.massKg;
                }
                if (Math.Abs(fuelSum - Built.fuelKg) > 0.01) throw new InvalidOperationException($"实体真实罐合计 {fuelSum:0.###} kg ≠ 离坞前已加注实量 {Built.fuelKg:0.###} kg。");
                if (Built.propulsionNetworkCount > 0 && !entity.HasPropulsionData) throw new InvalidOperationException("实体推进池未恢复。");
                if (entity.PropulsionFromParts) throw new InvalidOperationException("实体推进被标为按零件重建（有图后会被清空），应为显式推进。");
                if (Built.hasControlCore && !entity.IsControllable) throw new InvalidOperationException("实体控制核心未恢复（不可控）。");

                // 站体未被同步带走 / 不重叠。
                SpaceEntityGroup? stationGroup = sg.GetGroupById(anchor.groupId);
                if (stationGroup == null || !stationGroup.IsActive) throw new InvalidOperationException("站体锚点编队丢失/失活。");
                if ((stationGroup.CurrentOrbit.positionSystem.v - anchor.position).magnitude > 1e-3
                    || (stationGroup.CurrentOrbit.velocitySystem.v - anchor.velocity).magnitude > 1e-3)
                    throw new InvalidOperationException("站体编队在离坞过程中被改动。");
                if (group.GroupId == stationGroup.GroupId) throw new InvalidOperationException("离坞船与站体共用同一编队。");
                double distance = (pos - stationGroup.CurrentOrbit.positionSystem.v).magnitude;
                if (!(distance >= separationDistance - 1e-3)) throw new InvalidOperationException($"离坞编队距站体 {distance:0.##} m 小于安全间距 {separationDistance:0.##} m（可能重叠）。");

                // 最后释放订单/工位（在事务提交前；若后续失败由 Rollback 恢复快照）。
                if (runtime != null && orderSnapshot != null)
                {
                    if (!ReferenceEquals(runtime.order, orderSnapshot) || orderSnapshot.craftId != ship.craftId || orderSnapshot.status != ShipyardOrderStatus.Completed)
                        throw new InvalidOperationException("离坞期间船坞订单已变化，拒绝释放工位。");
                    runtime.order = null;
                    runtime.layout.isStarted = false;
                    runtime.layout.isPaused = false;
                    runtime.layout.craftId = -1;
                    runtime.lastPendingDeckCount = -1;
                    orderReleased = true;
                    if (runtime.order != null || runtime.layout.isStarted || runtime.layout.isPaused || runtime.layout.craftId != -1)
                        throw new InvalidOperationException("释放船坞订单/工位失败。");
                }
            }

            public void Rollback()
            {
                var errors = new List<string>();
                // 先撤销新实体/编队与挂图指针（新图即将由迁移回滚销毁）。
                try
                {
                    if (mapComp != null && mapOwnerSet && entity != null && mapComp.ownerEntityId == entity.EntityId)
                    {
                        mapComp.ownerEntityId = -1;
                        mapComp.ownerPartId = -1;
                    }
                }
                catch (Exception e) { errors.Add("清理新图宿主失败：" + e.Message); }
                try
                {
                    if (entity != null)
                    {
                        IReadOnlyList<SpacePart> parts = entity.PartsList;
                        for (int i = 0; i < parts.Count; i++)
                            if (parts[i] != null && parts[i].linkedMapId == newMap.uniqueID) parts[i].linkedMapId = -1;
                        if (entity.MapId == newMap.uniqueID) entity.MapId = -1;
                        entity.HasMap = false;
                        entity.NotifyMapLinksChanged();
                    }
                }
                catch (Exception e) { errors.Add("解挂实体失败：" + e.Message); }
                SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                try
                {
                    if (sg != null && entity != null && ReferenceEquals(sg.GetEntityById(entity.EntityId), entity))
                        sg.UnregisterEntity(entity);
                }
                catch (Exception e) { errors.Add("撤销实体失败：" + e.Message); }
                try
                {
                    if (sg != null && group != null && ReferenceEquals(sg.GetGroupById(group.GroupId), group))
                        sg.UnregisterGroup(group);
                }
                catch (Exception e) { errors.Add("撤销编队失败：" + e.Message); }
                // 恢复船籍与工位快照。
                try
                {
                    ship.entityId = oldEntityId;
                    ship.groupId = oldGroupId;
                    ship.mapId = oldMapId;
                    ship.originX = oldOriginX;
                    ship.originZ = oldOriginZ;
                    ship.yawSteps = oldYawSteps;
                    ship.isBaseCraft = oldIsBaseCraft;
                    ship.state = oldState;
                }
                catch (Exception e) { errors.Add("恢复船籍失败：" + e.Message); }
                try
                {
                    if (runtime != null && orderReleased)
                    {
                        runtime.order = orderSnapshot;
                        runtime.layout.isStarted = oldIsStarted;
                        runtime.layout.isPaused = oldIsPaused;
                        runtime.layout.craftId = oldLayoutCraftId;
                        runtime.lastPendingDeckCount = oldLastPendingDeckCount;
                        orderReleased = false;
                    }
                }
                catch (Exception e) { errors.Add("恢复工位失败：" + e.Message); }
                applied = false;
                if (errors.Count > 0) throw new InvalidOperationException("离坞回滚不完整：" + string.Join("；", errors));
            }
        }
    }
}