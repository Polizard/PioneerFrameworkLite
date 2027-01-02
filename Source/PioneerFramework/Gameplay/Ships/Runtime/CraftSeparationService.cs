using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    public enum CraftSeparationStatus
    {
        Rejected = 0,
        Completed = 1,
        AlreadyCompleted = 2,
        FailedRecovered = 3,
        FailedUnrecovered = 4
    }

    /// <summary>分离范围内一个真实 Thing 的运行期描述（拥有/迁移用；预览只读 label/category）。</summary>
    public sealed class CraftSeparationThingInfo
    {
        public string thingId = "";
        public string label = "";
        public string defName = "";
        /// <summary>building / pawn / item / other。</summary>
        public string category = "other";
        public bool isPawn;
        public bool isBuilding;
        public bool isAnimal;
        public DockCell position;
        public int rotation;
        public List<DockCell> footprint = new();
        public bool migratable = true;
        public string rejectReason = "";
        /// <summary>真实 Thing 引用（真实 world 迁移用；测试替身可为 null）。</summary>
        public Thing? thing;
    }

    /// <summary>一次分离迁移的统计与回滚句柄（rollbackState 由具体 world 实现持有）。</summary>
    public sealed class CraftSeparationApplyOutcome
    {
        public bool applied;
        public int movedCells;
        public int movedThings;
        public int movedPawns;
        public int movedAnimals;
        public int movedItems;
        public int movedBuildings;
        public int movedZones;
        public int movedAreas;
        public int movedBeds;
        public string note = "";
        /// <summary>失败时世界层是否已完整恢复（false = 需人工核对，服务层应阻塞该 operationId）。</summary>
        public bool rollbackComplete = true;
        public object? rollbackState;
    }

    /// <summary>
    /// 主动工程分离对地图世界的访问抽象：默认真实实现迁移真实地形/屋顶/Thing/区划/归属；
    /// 测试可注入最小实现覆盖 S02 流程（真实 Map 生成/寻路/读档仍需游戏内验收）。
    /// </summary>
    public interface ICraftSeparationWorld
    {
        bool TryGetMapInfo(int mapId, out CraftCompositionMapInfo info);
        List<DockCell> GetOwnedCells(int mapId, int craftId);
        List<CraftPendingDeckOrderInfo> GetPendingOrders(int mapId);
        /// <summary>收集与 ownedCells 相交的全部非瞬态 Thing（含 migratable/拒绝原因）。</summary>
        List<CraftSeparationThingInfo> CollectThings(int mapId, IReadOnlyCollection<DockCell> ownedCells);
        /// <summary>预检：分离范围内是否含不支持迁移的区划等（新图无法承接）。</summary>
        List<CraftMigrationFailure> CheckScopePreflight(int mapId, IReadOnlyCollection<DockCell> scopeCells);
        /// <summary>创建独立航天器图（pf-craft- 前缀，独立图清理策略适用）；失败返回 false。</summary>
        bool TryCreateIndependentMap(int width, int height, string tag, out int mapId, out string error);
        /// <summary>
        /// 执行范围内容迁移（地形/屋顶/Thing/区划/区域/床 + 归属重指派）。
        /// 约定：失败时必须自行恢复世界状态并返回 false；成功时 outcome.applied=true 并带 rollbackState 供异常回滚。
        /// </summary>
        bool TryApplySeparation(CraftSeparationPlan plan, IReadOnlyList<CraftSeparationThingInfo> scopeThings,
            CraftRecord source, CraftRecord newCraft, int newMapId,
            out CraftSeparationApplyOutcome outcome, out string error);
        /// <summary>撤销已应用的分离（服务层异常回滚用）；返回是否完整恢复。</summary>
        bool TryRollbackSeparation(CraftSeparationPlan plan, IReadOnlyList<CraftSeparationThingInfo> scopeThings,
            CraftRecord source, CraftRecord newCraft, int newMapId, CraftSeparationApplyOutcome? outcome, List<string> notes);
        /// <summary>销毁本次新建的空图（失败/回滚清理用）。</summary>
        void DestroyIndependentMap(int mapId);
    }

    /// <summary>分离只读预览：范围、包围盒、新图/新船坐标、Thing 实例、Part 根锚点与拒绝原因。</summary>
    public sealed class CraftSeparationPreview
    {
        public bool available;
        public string message = "";
        public string reason = "";
        public int craftId = -1;
        public int mapId = -1;
        public int ownedCount;
        public int scopeCount;
        public List<DockCell> scopeCells = new();
        public int scopeMinX, scopeMinZ, scopeMaxX, scopeMaxZ;
        public int contentWidth, contentHeight;
        public int newMapWidth, newMapHeight;
        public int newCraftOriginX, newCraftOriginZ, newCraftYawSteps;
        public int newCraftHullX, newCraftHullY, newCraftHullZ;
        public List<CraftSeparationFailure> failures = new();
        /// <summary>将随分离体迁移的范围内 Thing（含实例 ID/标签/类别）。</summary>
        public List<CraftSeparationThingInfo> things = new();
        public int thingCount;
        public int buildingCount;
        public int pawnCount;
        public int animalCount;
        public int itemCount;
        public List<string> movedRootPartIds = new();
        public int movedRootCount;
        public int movedPartCount;
        public List<string> movedInterfaceIds = new();
        public int movedInterfaceCount;
        public List<string> unattributedParts = new();
        public List<string> notes = new();
        public CraftSeparationPlan? plan;
        public CraftSeparationPartSelection? parts;
    }

    /// <summary>主动分离结果（success/message/reason；失败不抛给玩家）。</summary>
    public sealed class CraftSeparationResult
    {
        public bool success;
        public CraftSeparationStatus status = CraftSeparationStatus.Rejected;
        public string operationId = "";
        public string message = "";
        public string reason = "";
        public int sourceCraftId = -1;
        public int newCraftId = -1;
        public int sourceMapId = -1;
        public int newMapId = -1;
        public int movedCells;
        public int movedThings;
        public int movedPawns;
        public int movedAnimals;
        public int movedItems;
        public int movedBuildings;
        public int movedParts;
        public int movedInterfaces;
        public int movedZones;
        public int movedAreas;
        public int movedBeds;
        public List<string> notes = new();
        public CraftSeparationPreview? preview;
    }

    /// <summary>
    /// 主动工程分离运行时真实世界实现：真实 Map 迁移（地形/屋顶/Thing 实例/区划/区域/床/归属）。
    ///
    /// 边界（必须游戏内人工验证）：真实 Map 生成/寻路/读档；第三方 ThingComp 指向旧图的引用无法自动改写，
    /// 可通过 CraftMigrationRules.RegisterThingValidator 拒绝；区划仅支持原版 Stockpile/Growing，
    /// 其余类型在预检拒绝；新图区域类型不足时在迁移前拒绝；源图区划/区域沿用现有迁移行为不主动裁剪。
    /// </summary>
    public sealed class CraftSeparationRuntimeWorld : ICraftSeparationWorld
    {
        private readonly CraftCompositionRuntimeWorld composition = new();

        private sealed class ThingSnap
        {
            public Thing thing = null!;
            public IntVec3 source;
            public IntVec3 target;
            public Rot4 sourceRotation;
            public Rot4 targetRotation;
            public int hitPoints;
            public bool drafted;
            public bool moved;
            public List<IntVec3> targetFootprint = new();
        }

        private sealed class RealState
        {
            public Map SourceMap = null!;
            public Map TargetMap = null!;
            public MapComponent_CraftOwnership SourceComp = null!;
            public MapComponent_CraftOwnership TargetComp = null!;
            public int SourceCraftId = -1;
            public int NewCraftId = -1;
            public CraftSeparationPlan Plan = null!;
            public List<ThingSnap> Things = new();
            public Dictionary<IntVec3, TerrainDef> SourceTerrain = new();
            public Dictionary<IntVec3, RoofDef?> SourceRoof = new();
            public Dictionary<IntVec3, TerrainDef> TargetTerrain = new();
            public Dictionary<IntVec3, RoofDef?> TargetRoof = new();
            public CraftDockingStateTransfer? StateTransfer;
            public bool Applied;
        }

        public bool TryGetMapInfo(int mapId, out CraftCompositionMapInfo info) => composition.TryGetMapInfo(mapId, out info);

        public List<DockCell> GetOwnedCells(int mapId, int craftId) => composition.GetOwnedCells(mapId, craftId);

        public List<CraftPendingDeckOrderInfo> GetPendingOrders(int mapId) => composition.GetPendingOrders(mapId);

        public List<CraftSeparationThingInfo> CollectThings(int mapId, IReadOnlyCollection<DockCell> ownedCells)
        {
            var result = new List<CraftSeparationThingInfo>();
            Map? map = CraftRegistry.FindMap(mapId);
            if (map == null || ownedCells == null || ownedCells.Count == 0) return result;
            var owned = new HashSet<DockCell>(ownedCells);
            try
            {
                foreach (Thing thing in map.listerThings.AllThings)
                {
                    if (thing == null || thing.Destroyed || !thing.Spawned || thing.Map != map || thing.def == null) continue;
                    if (thing.def.category == ThingCategory.Mote || thing.def.category == ThingCategory.Projectile) continue;
                    CellRect rect = thing.OccupiedRect();
                    bool intersects = false;
                    foreach (IntVec3 c in rect.Cells)
                        if (owned.Contains(new DockCell(c.x, c.z))) { intersects = true; break; }
                    if (!intersects) continue;
                    bool isPawn = thing is Pawn;
                    bool isBuilding = thing is Building;
                    bool isAnimal = thing is Pawn pawn && pawn.RaceProps != null && pawn.RaceProps.intelligence == Intelligence.Animal;
                    var info = new CraftSeparationThingInfo
                    {
                        thingId = thing.ThingID,
                        label = SafeLabel(thing),
                        defName = thing.def.defName ?? "",
                        category = isPawn ? "pawn" : isBuilding ? "building" : thing.def.category == ThingCategory.Item ? "item" : "other",
                        isPawn = isPawn,
                        isBuilding = isBuilding,
                        isAnimal = isAnimal,
                        position = new DockCell(thing.Position.x, thing.Position.z),
                        rotation = thing.Rotation.AsInt,
                        thing = thing
                    };
                    foreach (IntVec3 c in rect.Cells) info.footprint.Add(new DockCell(c.x, c.z));
                    string? veto = CraftMigrationRules.ValidateThing(thing, map);
                    if (!string.IsNullOrEmpty(veto))
                    {
                        info.migratable = false;
                        info.rejectReason = veto;
                    }
                    result.Add(info);
                }
            }
            catch (Exception e)
            {
                Log.Warning("[PFL Ships] 分离预览收集 Thing 失败（按不可预览处理）：" + e.Message);
            }
            return result;
        }

        private static string SafeLabel(Thing thing)
        {
            try { return thing.Label ?? thing.ThingID; }
            catch { return thing.ThingID; }
        }

        public List<CraftMigrationFailure> CheckScopePreflight(int mapId, IReadOnlyCollection<DockCell> scopeCells)
        {
            var failures = new List<CraftMigrationFailure>();
            Map? map = CraftRegistry.FindMap(mapId);
            if (map == null || scopeCells == null || scopeCells.Count == 0) return failures;
            var scope = new HashSet<DockCell>(scopeCells);
            try
            {
                foreach (Zone zone in map.zoneManager.AllZones)
                {
                    if (zone == null) continue;
                    bool intersects = false;
                    foreach (IntVec3 c in zone.Cells)
                    {
                        if (scope.Contains(new DockCell(c.x, c.z))) { intersects = true; break; }
                    }
                    if (!intersects) continue;
                    if (zone is Zone_Stockpile || zone is Zone_Growing) continue;
                    failures.Add(new CraftMigrationFailure
                    {
                        code = CraftMigrationFailureCode.UnsupportedZone,
                        message = $"分离范围含不支持的区划类型 {zone.GetType().FullName}，无法安全迁移，已拒绝。"
                    });
                    if (failures.Count >= 8) break;
                }
            }
            catch (Exception e)
            {
                failures.Add(new CraftMigrationFailure
                {
                    code = CraftMigrationFailureCode.InvalidRequest,
                    message = "读取区划预检失败：" + e.Message
                });
            }
            return failures;
        }

        public bool TryCreateIndependentMap(int width, int height, string tag, out int mapId, out string error)
        {
            mapId = -1;
            error = "";
            Map? map = CraftMapMigration.CreateIndependentMap(width, height, tag);
            if (map == null)
            {
                error = "创建独立地图失败（生成器/锚点地图不可用）。";
                return false;
            }
            mapId = map.uniqueID;
            return true;
        }

        public void DestroyIndependentMap(int mapId)
        {
            Map? map = CraftRegistry.FindMap(mapId);
            if (map != null)
            {
                try { CraftMapMigration.DestroyTrackedMap(map); }
                catch (Exception e) { Log.Warning("[PFL Ships] 销毁分离失败的新图失败：" + e.Message); }
            }
        }

        public bool TryApplySeparation(CraftSeparationPlan plan, IReadOnlyList<CraftSeparationThingInfo> scopeThings,
            CraftRecord source, CraftRecord newCraft, int newMapId,
            out CraftSeparationApplyOutcome outcome, out string error)
        {
            outcome = new CraftSeparationApplyOutcome();
            error = "";
            var state = new RealState();
            try
            {
                Map? sourceMap = CraftRegistry.FindMap(plan.mapId);
                Map? targetMap = CraftRegistry.FindMap(newMapId);
                if (sourceMap == null || targetMap == null) { error = "源图或分离体新图未加载。"; return false; }
                if (!CraftMapRules.IsTrackedSpaceMap(sourceMap) || !CraftMapRules.IsTrackedSpaceMap(targetMap))
                {
                    error = "源图或新图不是受管的航天器/空间站地图。";
                    return false;
                }
                MapComponent_CraftOwnership? sourceComp = sourceMap.GetComponent<MapComponent_CraftOwnership>();
                if (sourceComp == null) sourceComp = CraftOwnershipService.GetOrAdd(sourceMap);
                if (sourceComp == null) { error = "源图缺少甲板归属组件。"; return false; }
                var scopeSet = plan.ScopeSet();
                foreach (DockCell c in plan.scopeCells)
                {
                    IntVec3 src = new(c.x, 0, c.z);
                    if (sourceComp.GetOwnerCraftId(src) != source.craftId)
                    {
                        error = $"分离格 ({c.x},{c.z}) 当前不归来源船 #{source.craftId}，归属已变化，请重新预览。";
                        return false;
                    }
                }
                CraftRecord? targetBase = CraftRegistry.Instance?.GetBaseCraft(targetMap);
                if (targetBase != null && targetBase.craftId != newCraft.craftId)
                {
                    error = $"新图 {newMapId} 已有其他基准船 #{targetBase.craftId}，无法作为分离体地图。";
                    return false;
                }
                // 新图区划/区域承接能力预检（源图在范围内的非 Allowed 区域需在新图有同类型）。
                foreach (Area area in sourceMap.areaManager.AllAreas)
                {
                    if (area == null || area is Area_Allowed) continue;
                    bool has = false;
                    foreach (IntVec3 c in area.ActiveCells)
                        if (scopeSet.Contains(new DockCell(c.x, c.z))) { has = true; break; }
                    if (!has) continue;
                    bool found = false;
                    foreach (Area targetArea in targetMap.areaManager.AllAreas)
                        if (targetArea != null && targetArea.GetType() == area.GetType()) { found = true; break; }
                    if (!found)
                    {
                        error = $"新图缺少与源图 {area.GetType().FullName} 同类型的区域，无法安全迁移区划/区域。";
                        return false;
                    }
                }

                // 目标图归属组件：手工挂载，避免读档式全图扫描把生成地形当甲板；后续地形回调会按基准船初始化。
                MapComponent_CraftOwnership? targetComp = targetMap.GetComponent<MapComponent_CraftOwnership>();
                if (targetComp == null)
                {
                    targetComp = new MapComponent_CraftOwnership(targetMap);
                    targetMap.components.Add(targetComp);
                }
                else targetComp.EnsureInitialized();

                state.SourceMap = sourceMap;
                state.TargetMap = targetMap;
                state.SourceComp = sourceComp;
                state.TargetComp = targetComp;
                state.SourceCraftId = source.craftId;
                state.NewCraftId = newCraft.craftId;
                state.Plan = plan;

                // Thing 快照：预检后仍以源图实际对象为准；范围外 Thing 不在此列，原样不动。
                var byId = new Dictionary<string, Thing>(StringComparer.Ordinal);
                foreach (Thing t in sourceMap.listerThings.AllThings)
                    if (t != null && !t.Destroyed && t.Spawned && t.Map == sourceMap) byId[t.ThingID] = t;
                foreach (CraftMigrationThing tm in plan.things)
                {
                    if (!byId.TryGetValue(tm.thingId, out Thing? thing))
                        throw new InvalidOperationException($"预检后 Thing {tm.thingId} 已不在源图上，请重新预览。");
                    var snap = new ThingSnap
                    {
                        thing = thing,
                        source = new IntVec3(tm.sourcePosition.x, 0, tm.sourcePosition.z),
                        target = new IntVec3(tm.targetPosition.x, 0, tm.targetPosition.z),
                        sourceRotation = new Rot4(tm.sourceRotation),
                        targetRotation = new Rot4(tm.targetRotation),
                        hitPoints = thing.def.useHitPoints ? thing.HitPoints : 0,
                        drafted = thing is Pawn pawn && pawn.drafter != null && pawn.drafter.Drafted
                    };
                    foreach (DockCell tc in tm.targetFootprint) snap.targetFootprint.Add(new IntVec3(tc.x, 0, tc.z));
                    state.Things.Add(snap);
                }
                // 建筑先落、散落物次之、Pawn 最后；同类按源坐标/ID 稳定排序。
                state.Things.Sort((a, b) =>
                {
                    int c = TransferOrder(a.thing).CompareTo(TransferOrder(b.thing));
                    if (c != 0) return c;
                    int z = a.source.z.CompareTo(b.source.z);
                    if (z != 0) return z;
                    int x = a.source.x.CompareTo(b.source.x);
                    return x != 0 ? x : a.thing.thingIDNumber.CompareTo(b.thing.thingIDNumber);
                });

                var regionSet = new HashSet<IntVec3>();
                var cellMap = new Dictionary<IntVec3, IntVec3>();
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 src = new(cell.source.x, 0, cell.source.z);
                    IntVec3 dst = new(cell.target.x, 0, cell.target.z);
                    regionSet.Add(src);
                    cellMap[src] = dst;
                    state.SourceTerrain[src] = sourceMap.terrainGrid.TerrainAt(src);
                    state.SourceRoof[src] = sourceMap.roofGrid.RoofAt(src);
                    state.TargetTerrain[dst] = targetMap.terrainGrid.TerrainAt(dst);
                    state.TargetRoof[dst] = targetMap.roofGrid.RoofAt(dst);
                }
                // 区划/区域/床/Pawn 活动区状态迁移：先捕获（移动前），移动完成后应用。
                var stateTransfer = new CraftDockingStateTransfer(sourceMap, targetMap, regionSet, cellMap);
                stateTransfer.Capture();
                state.StateTransfer = stateTransfer;

                // 1) 先摘源图屋顶，避免建筑/墙体消失时塌方。
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 src = new(cell.source.x, 0, cell.source.z);
                    if (sourceMap.roofGrid.RoofAt(src) != null) sourceMap.roofGrid.SetRoof(src, null);
                }
                // 2) 目标格地形 = 源格地形（地形回调可能自动归属基准船=新船）；落位前复查目标格空闲。
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 src = new(cell.source.x, 0, cell.source.z);
                    IntVec3 dst = new(cell.target.x, 0, cell.target.z);
                    targetMap.terrainGrid.SetTerrain(dst, state.SourceTerrain[src]);
                }
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 dst = new(cell.target.x, 0, cell.target.z);
                    if (dst.GetThingList(targetMap).Count != 0 || targetMap.roofGrid.RoofAt(dst) != null)
                        throw new InvalidOperationException($"新图目标格 {dst} 在迁移过程中被其他内容占用。");
                }
                // 3) 目标格明确归属新船（即使地形不是甲板类也保持归属）。
                foreach (CraftMigrationCell cell in plan.cells)
                    targetComp.AssignCell(newCraft.craftId, new IntVec3(cell.target.x, 0, cell.target.z));

                // 4) 移动 Thing 实例（保持同一对象/身份，不复制）。
                foreach (ThingSnap snap in state.Things)
                {
                    Thing thing = snap.thing;
                    snap.moved = true;
                    thing.DeSpawn(DestroyMode.Vanish);
                    Thing spawned = GenSpawn.Spawn(thing, snap.target, targetMap, snap.targetRotation, WipeMode.Vanish, false);
                    if (!ReferenceEquals(spawned, thing) || !thing.Spawned || thing.Map != targetMap || thing.Position != snap.target)
                        throw new InvalidOperationException($"Thing {thing.ThingID} 未保持身份/落点。");
                    thing.Rotation = snap.targetRotation;
                    if (thing.def.useHitPoints) thing.HitPoints = snap.hitPoints;
                    if (thing is Pawn pawn && pawn.drafter != null) pawn.drafter.Drafted = snap.drafted;
                    if (!CraftMigrationCore.FootprintMatches(
                            snap.targetFootprint.Select(c => new DockCell(c.x, c.z)),
                            thing.OccupiedRect().Cells.Select(c => new DockCell(c.x, c.z))))
                        throw new InvalidOperationException($"Thing {thing.ThingID} 落位后的占地与预期不一致。");
                }
                // 5) 目标格屋顶跟随源格。
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 src = new(cell.source.x, 0, cell.source.z);
                    IntVec3 dst = new(cell.target.x, 0, cell.target.z);
                    if (state.SourceRoof.TryGetValue(src, out RoofDef? roof) && roof != null)
                        targetMap.roofGrid.SetRoof(dst, roof);
                }
                // 6) 区划/区域/床归属/Pawn 活动区限制。
                stateTransfer.Apply();

                // 7) 源图：移除归属 + 地形还原空地 + 屋顶清零。范围外格/物不动。
                TerrainDef space = SpaceTerrain(sourceMap);
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 src = new(cell.source.x, 0, cell.source.z);
                    if (sourceComp.GetOwnerCraftId(src) > 0) sourceComp.RemoveCell(src);
                    sourceMap.terrainGrid.SetTerrain(src, space);
                    if (sourceMap.roofGrid.RoofAt(src) != null) sourceMap.roofGrid.SetRoof(src, null);
                    // 退回甲板类地形的环境里，地形回调可能把空格记回基准船：再次强制清掉。
                    if (sourceComp.GetOwnerCraftId(src) > 0) sourceComp.RemoveCell(src);
                }

                // 8) 分离体独立实体/挂图（最佳努力，失败只记 note，不回滚已提交的地图/归属）。
                try
                {
                    CraftSpaceIdentity.RebindForMapMove(newCraft, -1, targetMap, claimMapOwner: true, allowCreateEntity: true,
                        anchorCraft: source, anchorMap: sourceMap, out string bindNote);
                    if (!string.IsNullOrEmpty(bindNote)) outcome.note = bindNote.Trim();
                }
                catch (Exception e)
                {
                    outcome.note = "分离体实体绑定失败（不影响地图/归属，需游戏内核对）：" + e.Message;
                }

                // 9) 核对：新图归属/源图清空/Thing 落位/状态迁移。
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 src = new(cell.source.x, 0, cell.source.z);
                    IntVec3 dst = new(cell.target.x, 0, cell.target.z);
                    if (targetComp.GetOwnerCraftId(dst) != newCraft.craftId)
                        throw new InvalidOperationException($"新图格 {dst} 未归属分离体 #{newCraft.craftId}。");
                    if (sourceComp.GetOwnerCraftId(src) > 0)
                        throw new InvalidOperationException($"源图格 {src} 在分离后仍有归属。");
                }
                foreach (ThingSnap snap in state.Things)
                {
                    if (!snap.thing.Spawned || snap.thing.Map != targetMap || snap.thing.Position != snap.target)
                        throw new InvalidOperationException($"Thing {snap.thing.ThingID} 未到达新图目标位置。");
                }
                stateTransfer.Verify();

                state.Applied = true;
                outcome.applied = true;
                outcome.rollbackState = state;
                outcome.movedCells = plan.cells.Count;
                outcome.movedThings = state.Things.Count;
                outcome.movedBuildings = state.Things.Count(s => s.thing is Building);
                outcome.movedPawns = state.Things.Count(s => s.thing is Pawn);
                outcome.movedAnimals = state.Things.Count(s => s.thing is Pawn p && p.RaceProps != null && p.RaceProps.intelligence == Intelligence.Animal);
                outcome.movedItems = state.Things.Count(s => !(s.thing is Building) && !(s.thing is Pawn));
                return true;
            }
            catch (Exception e)
            {
                // 世界层失败：自行回滚已做的部分。
                var partial = new CraftSeparationApplyOutcome { applied = state.Applied || state.Things.Any(t => t.moved), rollbackState = state };
                bool restored = TryRollbackSeparation(plan, scopeThings, source, newCraft, newMapId, partial, new List<string>());
                error = "分离迁移失败：" + e.Message + (restored ? "（已恢复原状）" : "（回滚不完整，需人工核对）");
                outcome = new CraftSeparationApplyOutcome { applied = false, rollbackState = state };
                return false;
            }
        }

        public bool TryRollbackSeparation(CraftSeparationPlan plan, IReadOnlyList<CraftSeparationThingInfo> scopeThings,
            CraftRecord source, CraftRecord newCraft, int newMapId, CraftSeparationApplyOutcome? outcome, List<string> notes)
        {
            if (outcome?.rollbackState is not RealState state) return true;
            bool ok = true;
            Map sourceMap = state.SourceMap;
            Map targetMap = state.TargetMap;
            try
            {
                // 1) Thing 逆序放回源格（保持同一对象、原位置/朝向/HP/征召）。
                for (int i = state.Things.Count - 1; i >= 0; i--)
                {
                    ThingSnap snap = state.Things[i];
                    if (!snap.moved) continue;
                    Thing thing = snap.thing;
                    if (thing.Destroyed)
                    {
                        ok = false;
                        notes.Add($"Thing {thing.ThingID} 已销毁，无法回滚。");
                        continue;
                    }
                    if (thing.Spawned && thing.Map == targetMap) thing.DeSpawn(DestroyMode.Vanish);
                    if (!thing.Spawned) GenSpawn.Spawn(thing, snap.source, sourceMap, snap.sourceRotation, WipeMode.Vanish, false);
                    thing.Rotation = snap.sourceRotation;
                    if (thing.def.useHitPoints) thing.HitPoints = snap.hitPoints;
                    if (thing is Pawn pawn && pawn.drafter != null) pawn.drafter.Drafted = snap.drafted;
                    if (!thing.Spawned || thing.Map != sourceMap || thing.Position != snap.source)
                    {
                        ok = false;
                        notes.Add($"Thing {thing.ThingID} 未回到源格 {snap.source}。");
                    }
                    snap.moved = false;
                }
                // 2) 区划/区域/床归属/Pawn 活动区回滚。
                try { state.StateTransfer?.Rollback(); }
                catch (Exception e) { ok = false; notes.Add("区划/区域回滚异常：" + e.Message); }
                // 3) 目标格残留清理（归属、屋顶、地形）；新图由服务层随后销毁。
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 dst = new(cell.target.x, 0, cell.target.z);
                    try
                    {
                        if (state.TargetComp.GetOwnerCraftId(dst) > 0) state.TargetComp.RemoveCell(dst);
                        targetMap.roofGrid.SetRoof(dst, null);
                        if (state.TargetTerrain.TryGetValue(dst, out TerrainDef? before)) targetMap.terrainGrid.SetTerrain(dst, before);
                    }
                    catch (Exception e) { ok = false; notes.Add($"新图格 {dst} 清理异常：{e.Message}"); }
                }
                // 4) 源图地形/屋顶/归属恢复。
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    IntVec3 src = new(cell.source.x, 0, cell.source.z);
                    try
                    {
                        if (state.SourceTerrain.TryGetValue(src, out TerrainDef? terrain)) sourceMap.terrainGrid.SetTerrain(src, terrain);
                        if (state.SourceRoof.TryGetValue(src, out RoofDef? roof) && roof != null) sourceMap.roofGrid.SetRoof(src, roof);
                        if (state.SourceComp.GetOwnerCraftId(src) != state.SourceCraftId)
                            state.SourceComp.AssignCell(state.SourceCraftId, src);
                        if (state.SourceComp.GetOwnerCraftId(src) != state.SourceCraftId)
                        {
                            ok = false;
                            notes.Add($"源图格 {src} 归属未恢复。");
                        }
                    }
                    catch (Exception e) { ok = false; notes.Add($"源图格 {src} 恢复异常：{e.Message}"); }
                }
                state.Applied = false;
            }
            catch (Exception e)
            {
                ok = false;
                notes.Add("分离回滚异常：" + e.Message);
            }
            return ok;
        }

        private static int TransferOrder(Thing thing) => thing is Pawn ? 2 : thing.def.category == ThingCategory.Building ? 0 : 1;

        private static TerrainDef SpaceTerrain(Map map)
        {
            TerrainDef? space = DefDatabase<TerrainDef>.GetNamedSilentFail("Space");
            if (space != null) return space;
            TerrainDef? fallback = map.generatorDef?.defaultUnderGridTerrain ?? map.terrainGrid.TerrainAt(IntVec3.Zero);
            if (fallback == null) throw new InvalidOperationException("找不到可还原的空地地形（Space / defaultUnderGridTerrain）。");
            return fallback;
        }
    }

    /// <summary>
    /// 主动工程分离运行时服务（阶段二 S02）：
    /// · 预览：在本船归属格上按种子做 4 邻域连通分量（多种子并集）；空/非本船/整船/跨边界/校验器拒绝/不支持区划全部给出原因；
    /// · 执行：原船保留原图；为范围新建独立身份与独立地图（yaw 0、原点=新图中心、布局平移不旋转），
    ///   把范围内真实地形/屋顶/建筑/Pawn/动物/物品按实际位置迁到新图（同一对象/状态）；范围外格与物不动；
    /// · 随行 Part/接口按根锚点是否落在范围内划归新船并换算到新船局部系；锚点不在本船归属格的明确说明并留在原船；
    /// · 世界层失败自行回滚；服务层异常按快照回滚记录/归属；成功返回新 craftId/mapId/来源 craftId/迁移数量并写审计。
    /// 边界（游戏内验证）：真实 Map 生成/寻路/读档、第三方组件跨图引用、分离后物理与实体绑定。
    /// </summary>
    public static class CraftSeparationService
    {
        private static readonly CraftSeparationRuntimeWorld RuntimeWorld = new();
        /// <summary>测试/子模组可注入世界适配器；null = 真实 RimWorld 实现。测试结束请恢复 null。</summary>
        public static ICraftSeparationWorld? WorldOverride { get; set; }

        private static ICraftSeparationWorld World => WorldOverride ?? RuntimeWorld;

        private sealed class SeparationContext
        {
            public CraftRecord craft = null!;
            public CraftCompositionMapInfo mapInfo = null!;
            public List<DockCell> ownedCells = new();
            public CraftSeparationPlan plan = null!;
            public List<CraftSeparationThingInfo> scopeThings = new();
            public CraftSeparationPartSelection selection = null!;
        }

        // ── 公开 API ────────────────────────────────────────────────────────

        /// <summary>只读预览：选择种子格（可多个）自动识别分离范围；不写世界。</summary>
        public static CraftSeparationPreview Preview(int craftId, IEnumerable<DockCell>? seedCells)
            => BuildPreview(craftId, NormalizeSeeds(seedCells), out _);

        /// <summary>只读预览：以已装 Part 所在根件的根锚点格为种子。</summary>
        public static CraftSeparationPreview PreviewForPart(int craftId, string partInstanceId)
        {
            var preview = new CraftSeparationPreview { craftId = craftId };
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft == null) return Unavailable(preview, "craft-missing", $"航天器 #{craftId} 不存在。");
            var source = new CraftGridTransform(craft.originX, craft.originZ, craft.yawSteps);
            if (!CraftSeparationCore.TryResolvePartSeed(craft.installedParts, partInstanceId, source, out DockCell seed,
                    out string rootId, out string reason))
                return Unavailable(preview, "part-seed", reason);
            CraftSeparationPreview result = BuildPreview(craftId, new List<DockCell> { seed }, out _);
            result.message = $"种子取自 Part `{partInstanceId}`（根锚点 {rootId}，地图格 {seed.x},{seed.z}）：" + result.message;
            return result;
        }

        /// <summary>执行主动工程分离（按种子格识别范围）；operationId 必填且稳定，同参数重复调用返回 AlreadyCompleted。</summary>
        public static CraftSeparationResult Separate(int craftId, IEnumerable<DockCell>? seedCells, string operationId)
        {
            var result = new CraftSeparationResult { sourceCraftId = craftId };
            if (Current.Game == null) return RejectSep(result, "not-in-game", "不在游戏内，无法执行分离。");
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return RejectSep(result, "no-registry", "CraftRegistry 不可用。");
            if (string.IsNullOrWhiteSpace(operationId))
                return RejectSep(result, "missing-operation-id", "缺少 operationId（用于幂等与审计，不能为空）。");
            result.operationId = operationId;
            CraftCompositionLedger ledger = CraftCompositionLedger.Require();
            string baseKey = CraftCompositionService.BaseKey(CraftCompositionOperationKind.Separation, operationId);
            List<DockCell> seeds = NormalizeSeeds(seedCells);
            string requestKey = baseKey + "|" + craftId + "|" + string.Join(";", seeds.Select(c => c.x + "," + c.z));

            CraftCompositionRecord? completed = ledger.FindCompleted(baseKey);
            if (completed != null || ledger.HasCompletedKey(baseKey))
            {
                if (completed != null && completed.requestKey != requestKey)
                    return RejectSep(result, "operation-id-conflict", $"操作 ID `{operationId}` 已用于另一组分离参数（不同来源船或种子格），拒绝混用。");
                return AlreadyCompletedSep(result, completed);
            }
            if (ledger.IsBlocked(baseKey))
                return RejectSep(result, "operation-blocked", "该操作 ID 之前失败且回滚不完整，需要人工处理，拒绝重复执行。");
            if (!ledger.TryBegin(baseKey))
                return RejectSep(result, "operation-in-progress", "该操作 ID 正在执行中，拒绝并发重入。");

            CraftSeparationPreview preview = BuildPreview(craftId, seeds, out SeparationContext? ctx);
            result.preview = preview;
            if (!preview.available || ctx == null)
            {
                ledger.Cancel(baseKey);
                RejectSep(result, preview.reason, preview.message);
                AppendSeparationRecord(ledger, result, baseKey, requestKey, preview);
                return result;
            }

            CraftRecord source = ctx.craft;
            CraftSeparationPlan plan = ctx.plan;
            CraftSeparationPartSelection selection = ctx.selection;
            result.sourceMapId = ctx.mapInfo.mapId;
            result.notes = new List<string>(selection.notes);
            List<PartPlacement> sourcePartsBefore = source.installedParts.Select(CraftCompositionCore.ClonePart).ToList();
            List<CraftPartInterfaceDef> sourceInterfacesBefore = source.dockingInterfaces.Select(CraftCompositionCore.CloneInterface).ToList();

            string tag = CraftMapMigration.IndependentMapTagPrefix + "sep-" + source.craftId + "-" + SanitizeTag(operationId);
            int newMapId = -1;
            CraftRecord? newCraft = null;
            CraftSeparationApplyOutcome? outcome = null;
            try
            {
                if (!World.TryCreateIndependentMap(plan.newMapWidth, plan.newMapHeight, tag, out newMapId, out string mapError) || newMapId < 0)
                {
                    ledger.Cancel(baseKey);
                    RejectSep(result, "new-map-failed", "创建分离体独立地图失败：" + mapError);
                    AppendSeparationRecord(ledger, result, baseKey, requestKey, preview);
                    return result;
                }
                result.newMapId = newMapId;

                newCraft = registry.CreateCraft(null, CraftKind.Ship, MakeSeparatedName(source.name), source.factionId, isBaseCraft: true);
                ConfigureSeparatedCraft(newCraft, source, plan, newMapId, selection);
                result.newCraftId = newCraft.craftId;

                bool applied;
                try
                {
                    applied = World.TryApplySeparation(plan, ctx.scopeThings, source, newCraft, newMapId, out outcome, out string applyError);
                    if (!applied && outcome != null && outcome.applied)
                    {
                        // 契约：失败应自行恢复；若 world 声称已应用且返回失败，服务层再尝试回滚一次。
                        bool rolled = true;
                        try { rolled = World.TryRollbackSeparation(plan, ctx.scopeThings, source, newCraft, newMapId, outcome, result.notes); }
                        catch (Exception re) { rolled = false; result.notes.Add("回滚异常：" + re.Message); }
                        if (!rolled) { /* 下面统一按失败处理 */ }
                    }
                    if (!applied)
                    {
                        CleanupNewCraftAndMap(registry, newMapId, newCraft.craftId);
                        ledger.Cancel(baseKey);
                        RejectSep(result, "apply-failed", "分离失败，世界状态已恢复：" + applyError);
                        result.status = CraftSeparationStatus.FailedRecovered;
                        AppendSeparationRecord(ledger, result, baseKey, requestKey, preview);
                        return result;
                    }
                }
                catch (Exception applyException)
                {
                    bool rolled = true;
                    if (outcome != null && outcome.applied)
                    {
                        try { rolled = World.TryRollbackSeparation(plan, ctx.scopeThings, source, newCraft, newMapId, outcome, result.notes); }
                        catch (Exception re) { rolled = false; result.notes.Add("回滚异常：" + re.Message); }
                    }
                    CleanupNewCraftAndMap(registry, newMapId, newCraft.craftId);
                    if (rolled) ledger.Cancel(baseKey); else ledger.Block(baseKey);
                    result.success = false;
                    result.status = rolled ? CraftSeparationStatus.FailedRecovered : CraftSeparationStatus.FailedUnrecovered;
                    result.reason = rolled ? "failed-recovered" : "failed-unrecovered";
                    result.message = rolled
                        ? "分离失败，已恢复原状：" + applyException.Message
                        : "分离失败且回滚不完整，需要人工核对：" + applyException.Message;
                    AppendSeparationRecord(ledger, result, baseKey, requestKey, preview);
                    return result;
                }

                // 记录更新：原船只保留范围外的 Part/接口；分离体在 Configure 时已写好范围内 Part/接口。
                source.installedParts = selection.stayingParts.Select(CraftCompositionCore.ClonePart).ToList();
                source.dockingInterfaces = selection.stayingInterfaces.Select(CraftCompositionCore.CloneInterface).ToList();
                result.movedCells = outcome?.movedCells ?? plan.cells.Count;
                result.movedThings = outcome?.movedThings ?? ctx.scopeThings.Count;
                result.movedPawns = outcome?.movedPawns ?? 0;
                result.movedAnimals = outcome?.movedAnimals ?? 0;
                result.movedItems = outcome?.movedItems ?? 0;
                result.movedBuildings = outcome?.movedBuildings ?? 0;
                result.movedZones = outcome?.movedZones ?? 0;
                result.movedAreas = outcome?.movedAreas ?? 0;
                result.movedBeds = outcome?.movedBeds ?? 0;
                result.movedParts = selection.movedParts.Count;
                result.movedInterfaces = selection.movedInterfaces.Count;
                if (!string.IsNullOrEmpty(outcome?.note)) result.notes.Add(outcome!.note!);
                result.notes.Add("原船保留在原图与原基准身份；原船 hullBounds 不自动缩小（保留余量），实际甲板以归属格为准。");
                result.notes.Add("分离体按独立航天器身份与新图建立；能力来自随行 Part/建筑标签与实际设备，不继承原船的旧版站回退。");
                result.success = true;
                result.status = CraftSeparationStatus.Completed;
                result.reason = "ok";
                result.message = $"主动分离完成：从 {source.name}(#{source.craftId}) 分出 {plan.scopeCells.Count} 格到新航天器 {newCraft.name}(#{newCraft.craftId}) / 新图 {newMapId}；" +
                                 $"迁移 Thing {result.movedThings}（Pawn {result.movedPawns}，其中动物 {result.movedAnimals}；物品 {result.movedItems}；建筑 {result.movedBuildings}），" +
                                 $"随行 Part {result.movedParts}（根锚点 {selection.movedRootCount}）、接口 {result.movedInterfaces}；原船保留 {Math.Max(0, ctx.ownedCells.Count - plan.scopeCells.Count)} 格。";
                ledger.Complete(baseKey);
                AppendSeparationRecord(ledger, result, baseKey, requestKey, preview);
                return result;
            }
            catch (Exception error)
            {
                bool recovered = true;
                if (outcome != null && outcome.applied && newCraft != null)
                {
                    try { recovered = World.TryRollbackSeparation(plan, ctx.scopeThings, source, newCraft, newMapId, outcome, result.notes); }
                    catch (Exception re) { recovered = false; result.notes.Add("回滚异常：" + re.Message); }
                }
                try
                {
                    source.installedParts = sourcePartsBefore.Select(CraftCompositionCore.ClonePart).ToList();
                    source.dockingInterfaces = sourceInterfacesBefore.Select(CraftCompositionCore.CloneInterface).ToList();
                }
                catch { recovered = false; }
                CleanupNewCraftAndMap(registry, newMapId, newCraft?.craftId ?? -1);
                if (recovered) ledger.Cancel(baseKey); else ledger.Block(baseKey);
                result.success = false;
                result.status = recovered ? CraftSeparationStatus.FailedRecovered : CraftSeparationStatus.FailedUnrecovered;
                result.reason = recovered ? "failed-recovered" : "failed-unrecovered";
                result.message = recovered
                    ? "分离失败，已整体恢复原状：" + error.Message
                    : "分离失败且回滚不完整，需要人工核对：" + error.Message;
                AppendSeparationRecord(ledger, result, baseKey, requestKey, preview);
                return result;
            }
        }

        /// <summary>执行主动工程分离（以已装 Part 的根锚点格为种子）。</summary>
        public static CraftSeparationResult SeparateFromPart(int craftId, string partInstanceId, string operationId)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft == null)
            {
                var missing = new CraftSeparationResult { sourceCraftId = craftId };
                return RejectSep(missing, "craft-missing", $"航天器 #{craftId} 不存在。");
            }
            var source = new CraftGridTransform(craft.originX, craft.originZ, craft.yawSteps);
            if (!CraftSeparationCore.TryResolvePartSeed(craft.installedParts, partInstanceId, source, out DockCell seed,
                    out _, out string reason))
            {
                var bad = new CraftSeparationResult { sourceCraftId = craftId };
                return RejectSep(bad, "part-seed", reason);
            }
            return Separate(craftId, new List<DockCell> { seed }, operationId);
        }

        // ── 预览构建 ────────────────────────────────────────────────────────

        private static CraftSeparationPreview BuildPreview(int craftId, List<DockCell> seeds, out SeparationContext? ctx)
        {
            ctx = null;
            var preview = new CraftSeparationPreview { craftId = craftId };
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null || Current.Game == null) return Unavailable(preview, "not-in-game", "不在游戏内，无法规划分离。");
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null) return Unavailable(preview, "craft-missing", $"航天器 #{craftId} 不存在。");
            if (craft.state == CraftState.Destroyed) return Unavailable(preview, "craft-destroyed", $"航天器 {craft.name} 已销毁，不能分离。");
            if (craft.state == CraftState.Merged) return Unavailable(preview, "craft-merged", $"航天器 {craft.name} 已并入其他航天器，不能分离。");
            if (craft.mapId < 0) return Unavailable(preview, "not-on-map", $"航天器 {craft.name} 不在任何已加载地图上，无法分离。");
            if (!World.TryGetMapInfo(craft.mapId, out CraftCompositionMapInfo mapInfo) || !mapInfo.tracked)
                return Unavailable(preview, "map-not-tracked", $"航天器 {craft.name} 所在地图 {craft.mapId} 未加载或不是受管的航天器/空间站地图。");
            preview.mapId = mapInfo.mapId;

            foreach (CraftPendingDeckOrderInfo order in World.GetPendingOrders(mapInfo.mapId))
            {
                if (order == null || order.craftId != craft.craftId) continue;
                return Unavailable(preview, "pending-deck-order",
                    $"航天器 {craft.name} 仍有待完工的甲板订单（格 {order.cellX},{order.cellZ}），请先取消蓝图或完成施工再分离。");
            }
            if (FindActiveShipyardOrderFor(craft.craftId, out int yard, out string orderDetail))
                return Unavailable(preview, "active-shipyard-order",
                    $"船坞 #{yard} 仍有未结束订单（{orderDetail}）；请先取消或完成船坞订单再分离。");

            List<DockCell> owned = World.GetOwnedCells(mapInfo.mapId, craft.craftId);
            preview.ownedCount = owned.Count;
            if (owned.Count == 0) return Unavailable(preview, "no-cells", "本船在当前地图上没有已归属甲板格，无法识别分离范围。");
            var ownedSet = new HashSet<DockCell>(owned);

            List<DockCell> scope = CraftSeparationCore.FindConnectedScope(owned, seeds, out List<CraftSeparationFailure> scopeFailures);
            if (scopeFailures.Count > 0)
            {
                preview.failures = scopeFailures;
                return Unavailable(preview, "separation-precheck:" + scopeFailures[0].code, string.Join("；", scopeFailures.Select(f => f.message)), scopeFailures);
            }
            var scopeSet = new HashSet<DockCell>(scope);

            List<CraftSeparationThingInfo> allThings = World.CollectThings(mapInfo.mapId, ownedSet);
            var inputs = new List<CraftMigrationThingInput>();
            foreach (CraftSeparationThingInfo info in allThings)
            {
                if (info == null) continue;
                var input = new CraftMigrationThingInput
                {
                    thingId = info.thingId ?? "",
                    position = info.position,
                    rotation = info.rotation,
                    migratable = info.migratable,
                    rejectReason = info.rejectReason ?? ""
                };
                if (info.footprint != null) foreach (DockCell c in info.footprint) input.footprint.Add(c);
                inputs.Add(input);
            }
            List<CraftMigrationFailure> preflight = World.CheckScopePreflight(mapInfo.mapId, scopeSet);
            var request = new CraftSeparationRequest
            {
                operationId = "",
                craftId = craft.craftId,
                mapId = mapInfo.mapId,
                mapWidth = mapInfo.width,
                mapHeight = mapInfo.height,
                source = new CraftGridTransform(craft.originX, craft.originZ, craft.yawSteps),
                ownedCells = owned,
                seedCells = new List<DockCell>(seeds),
                things = inputs,
                preflightFailures = preflight,
                sourceHullHeight = craft.hullBounds.Y
            };
            CraftSeparationPlan plan = CraftSeparationCore.Plan(request);
            preview.plan = plan;
            if (!plan.Success)
            {
                preview.failures = plan.failures;
                return Unavailable(preview, "separation-precheck:" + plan.failures[0].code, string.Join("；", plan.failures.Select(f => f.message)), plan.failures);
            }

            preview.scopeCells = new List<DockCell>(plan.scopeCells);
            preview.scopeCount = plan.scopeCells.Count;
            preview.scopeMinX = plan.minX; preview.scopeMinZ = plan.minZ; preview.scopeMaxX = plan.maxX; preview.scopeMaxZ = plan.maxZ;
            preview.contentWidth = plan.contentWidth; preview.contentHeight = plan.contentHeight;
            preview.newMapWidth = plan.newMapWidth; preview.newMapHeight = plan.newMapHeight;
            preview.newCraftOriginX = plan.target.originX; preview.newCraftOriginZ = plan.target.originZ; preview.newCraftYawSteps = plan.target.yawSteps;
            preview.newCraftHullX = (int)MathF.Round(plan.newCraftHullBounds.X);
            preview.newCraftHullY = (int)MathF.Round(plan.newCraftHullBounds.Y);
            preview.newCraftHullZ = (int)MathF.Round(plan.newCraftHullBounds.Z);

            var scopeThings = new List<CraftSeparationThingInfo>();
            foreach (CraftSeparationThingInfo info in allThings)
            {
                if (info == null) continue;
                bool intersects = false;
                if (info.footprint != null && info.footprint.Count > 0)
                {
                    foreach (DockCell c in info.footprint)
                        if (scopeSet.Contains(c)) { intersects = true; break; }
                }
                if (!intersects && scopeSet.Contains(info.position)) intersects = true;
                if (intersects) scopeThings.Add(info);
            }
            preview.things = scopeThings;
            preview.thingCount = scopeThings.Count;
            preview.buildingCount = scopeThings.Count(t => t.isBuilding);
            preview.pawnCount = scopeThings.Count(t => t.isPawn);
            preview.animalCount = scopeThings.Count(t => t.isAnimal);
            preview.itemCount = scopeThings.Count(t => t.category == "item");

            CraftSeparationPartSelection selection = CraftSeparationCore.SplitParts(craft.installedParts, craft.dockingInterfaces,
                scopeSet, plan.source, plan.target, plan.mapOffsetX, plan.mapOffsetZ, ownedSet);
            preview.parts = selection;
            preview.movedRootPartIds = new List<string>(selection.movedRootIds);
            preview.movedRootCount = selection.movedRootCount;
            preview.movedPartCount = selection.movedParts.Count;
            preview.movedInterfaceIds = selection.movedInterfaces.Select(i => i.id ?? "").ToList();
            preview.movedInterfaceCount = selection.movedInterfaces.Count;
            preview.unattributedParts = new List<string>(selection.unattributedPartIds);
            preview.notes = new List<string>(selection.notes);
            preview.available = true;
            preview.reason = "ok";
            preview.message = $"可以分离：范围 {plan.scopeCells.Count} 格（X {plan.minX}..{plan.maxX}，Z {plan.minZ}..{plan.maxZ}），" +
                              $"新图 {plan.newMapWidth}x{plan.newMapHeight}（新船 yaw 0、原点 {plan.target.originX},{plan.target.originZ}）；" +
                              $"将迁移 {scopeThings.Count} 个 Thing（Pawn {preview.pawnCount}，其中动物 {preview.animalCount}；物品 {preview.itemCount}；建筑 {preview.buildingCount}），" +
                              $"随行 Part {preview.movedRootCount} 个根锚点（共 {preview.movedPartCount} 件）、接口 {preview.movedInterfaceCount} 个。" +
                              (selection.notes.Count > 0 ? " 注意：" + string.Join("；", selection.notes) : "");
            ctx = new SeparationContext
            {
                craft = craft,
                mapInfo = mapInfo,
                ownedCells = owned,
                plan = plan,
                scopeThings = scopeThings,
                selection = selection
            };
            return preview;
        }

        // ── 辅助 ────────────────────────────────────────────────────────────

        private static CraftSeparationPreview Unavailable(CraftSeparationPreview preview, string reason, string message,
            List<CraftSeparationFailure>? failures = null)
        {
            preview.available = false;
            preview.reason = reason;
            preview.message = message;
            if (failures != null) preview.failures = failures;
            return preview;
        }

        private static List<DockCell> NormalizeSeeds(IEnumerable<DockCell>? seeds)
        {
            var set = new HashSet<DockCell>();
            if (seeds != null) foreach (DockCell c in seeds) set.Add(c);
            var list = new List<DockCell>(set);
            list.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
            return list;
        }

        private static string MakeSeparatedName(string? sourceName)
        {
            string name = string.IsNullOrWhiteSpace(sourceName) ? "航天器" : sourceName.Trim();
            return name + "（分离体）";
        }

        private static void ConfigureSeparatedCraft(CraftRecord newCraft, CraftRecord source, CraftSeparationPlan plan,
            int newMapId, CraftSeparationPartSelection selection)
        {
            newCraft.mapId = newMapId;
            newCraft.state = CraftState.Ready;
            newCraft.originX = plan.target.originX;
            newCraft.originZ = plan.target.originZ;
            newCraft.yawSteps = plan.target.yawSteps;
            newCraft.hullBounds = plan.newCraftHullBounds;
            newCraft.separatedFromCraftId = source.craftId;
            newCraft.mergedIntoCraftId = -1;
            newCraft.designId = "";
            newCraft.shipyardId = -1;
            newCraft.dockedWithCraftId = -1;
            newCraft.dockMode = DockMode.Mechanical;
            newCraft.entityId = -1;
            newCraft.groupId = -1;
            newCraft.isBaseCraft = true;
            newCraft.factionId = source.factionId;
            // 新分离体不继承原船显式/标签能力（避免把旧版站的主图保护复制到分离体）；能力由随行 Part/建筑实际授予。
            newCraft.capabilities = CraftCapabilities.None;
            newCraft.capabilityTags = new List<string>();
            newCraft.installedParts = selection.movedParts.Select(CraftCompositionCore.ClonePart).ToList();
            newCraft.dockingInterfaces = selection.movedInterfaces.Select(CraftCompositionCore.CloneInterface).ToList();
        }

        private static void CleanupNewCraftAndMap(CraftRegistry registry, int newMapId, int newCraftId)
        {
            if (newCraftId > 0)
            {
                try { if (registry.Get(newCraftId) != null) registry.RemoveCraft(newCraftId); }
                catch (Exception e) { Log.Warning("[PFL Ships] 清理分离失败的新船籍失败：" + e.Message); }
            }
            if (newMapId >= 0)
            {
                try { World.DestroyIndependentMap(newMapId); }
                catch (Exception e) { Log.Warning("[PFL Ships] 清理分离失败的新图失败：" + e.Message); }
            }
        }

        private static string SanitizeTag(string operationId)
        {
            var chars = new List<char>();
            foreach (char ch in operationId ?? "")
            {
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') chars.Add(ch);
                else if (ch == ':' || ch == '>' || ch == '|' || ch == ' ' || ch == '/' || ch == '\\') chars.Add('_');
                if (chars.Count >= 48) break;
            }
            string s = new string(chars.ToArray()).Trim('_');
            return s.Length == 0 ? "op" : s;
        }

        private static bool FindActiveShipyardOrderFor(int craftId, out int shipyardId, out string detail)
        {
            shipyardId = -1;
            detail = "";
            if (craftId <= 0) return false;
            ShipyardManager? manager = ShipyardManager.Instance;
            if (manager == null) return false;
            foreach (ShipyardRuntime rt in manager.All)
            {
                if (rt == null || rt.order == null || rt.order.IsTerminal) continue;
                int targetId = rt.layout != null && rt.layout.craftId >= 0 ? rt.layout.craftId : rt.order.craftId;
                if (rt.order.craftId != craftId && targetId != craftId) continue;
                shipyardId = rt.shipyardId;
                detail = $"船坞 #{rt.shipyardId} 订单（设计 {rt.order.designId}，状态 {rt.order.status}）";
                return true;
            }
            return false;
        }

        private static CraftSeparationResult RejectSep(CraftSeparationResult result, string code, string message)
        {
            result.success = false;
            result.status = CraftSeparationStatus.Rejected;
            result.reason = code;
            result.message = message;
            return result;
        }

        private static CraftSeparationResult AlreadyCompletedSep(CraftSeparationResult result, CraftCompositionRecord? record)
        {
            result.success = true;
            result.status = CraftSeparationStatus.AlreadyCompleted;
            result.reason = "ok";
            result.message = "该分离操作已完成，不重复执行。";
            if (record != null)
            {
                result.sourceCraftId = record.sourceCraftId;
                result.newCraftId = record.newCraftId;
                result.sourceMapId = record.mapId;
                result.newMapId = record.newMapId;
                result.movedCells = record.transferredCells;
                result.movedThings = record.movedThings;
                result.movedPawns = record.movedPawns;
                result.movedItems = record.movedItems;
                result.movedParts = record.movedParts;
                result.movedInterfaces = record.movedInterfaces;
            }
            return result;
        }

        private static void AppendSeparationRecord(CraftCompositionLedger ledger, CraftSeparationResult result,
            string baseKey, string requestKey, CraftSeparationPreview? preview)
        {
            ledger.Append(new CraftCompositionRecord
            {
                tick = Find.TickManager?.TicksGame ?? -1,
                kind = CraftCompositionOperationKind.Separation,
                operationId = result.operationId ?? "",
                baseKey = baseKey,
                requestKey = requestKey,
                success = result.success,
                code = result.reason ?? "",
                message = result.message ?? "",
                mapId = result.sourceMapId,
                sourceCraftId = result.sourceCraftId,
                newCraftId = result.newCraftId,
                newMapId = result.newMapId,
                sourceOldMapId = result.sourceMapId,
                transferredCells = result.movedCells,
                movedParts = result.movedParts,
                movedInterfaces = result.movedInterfaces,
                movedThings = result.movedThings,
                movedPawns = result.movedPawns,
                movedItems = result.movedItems,
                notes = new List<string>(result.notes ?? new List<string>())
            });
        }
    }
}
