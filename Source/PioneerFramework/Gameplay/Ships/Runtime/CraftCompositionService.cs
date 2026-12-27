using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>合并/分离操作类型（共用一套持久审计记录与幂等台账）。</summary>
    public enum CraftCompositionOperationKind
    {
        Merge = 0,
        Separation = 1
    }

    /// <summary>一次永久并入/主动分离的审计记录（供管理、追溯与幂等判断；不含实时地图引用）。</summary>
    public sealed class CraftCompositionRecord : IExposable
    {
        public int sequence;
        public int tick = -1;
        public CraftCompositionOperationKind kind = CraftCompositionOperationKind.Merge;
        public string operationId = "";
        /// <summary>幂等键：merge:&lt;opId&gt; / sep:&lt;opId&gt;。</summary>
        public string baseKey = "";
        /// <summary>完整参数指纹（并入=目标+来源；分离=来源+种子格），同一 operationId 换参数会被拒绝。</summary>
        public string requestKey = "";
        public bool success;
        public string code = "";
        public string message = "";
        public int mapId = -1;
        /// <summary>并入=目标船；分离=-1。</summary>
        public int targetCraftId = -1;
        /// <summary>并入=来源船；分离=原船。</summary>
        public int sourceCraftId = -1;
        public int newCraftId = -1;
        public int newMapId = -1;
        public int sourceOldMapId = -1;
        public int transferredCells;
        public int movedParts;
        public int movedInterfaces;
        public int movedThings;
        public int movedPawns;
        public int movedItems;
        public Vector3 newHullBounds;
        public List<string> notes = new();

        public void ExposeData()
        {
            Scribe_Values.Look(ref sequence, "sequence", 0);
            Scribe_Values.Look(ref tick, "tick", -1);
            Scribe_Values.Look(ref kind, "kind", CraftCompositionOperationKind.Merge);
            Scribe_Values.Look(ref operationId, "operationId", "");
            Scribe_Values.Look(ref baseKey, "baseKey", "");
            Scribe_Values.Look(ref requestKey, "requestKey", "");
            Scribe_Values.Look(ref success, "success", false);
            Scribe_Values.Look(ref code, "code", "");
            Scribe_Values.Look(ref message, "message", "");
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref targetCraftId, "targetCraftId", -1);
            Scribe_Values.Look(ref sourceCraftId, "sourceCraftId", -1);
            Scribe_Values.Look(ref newCraftId, "newCraftId", -1);
            Scribe_Values.Look(ref newMapId, "newMapId", -1);
            Scribe_Values.Look(ref sourceOldMapId, "sourceOldMapId", -1);
            Scribe_Values.Look(ref transferredCells, "transferredCells", 0);
            Scribe_Values.Look(ref movedParts, "movedParts", 0);
            Scribe_Values.Look(ref movedInterfaces, "movedInterfaces", 0);
            Scribe_Values.Look(ref movedThings, "movedThings", 0);
            Scribe_Values.Look(ref movedPawns, "movedPawns", 0);
            Scribe_Values.Look(ref movedItems, "movedItems", 0);
            ShipScribe.Vec3("newHullBounds", ref newHullBounds);
            Scribe_Collections.Look(ref notes, "notes", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                notes ??= new List<string>();
                operationId ??= "";
                baseKey ??= "";
                requestKey ??= "";
                code ??= "";
                message ??= "";
                if (baseKey.Length == 0 && operationId.Length > 0)
                    baseKey = (kind == CraftCompositionOperationKind.Merge ? "merge:" : "sep:") + operationId;
            }
        }
    }

    /// <summary>
    /// 合并/分离持久台账（GameComponent）：保存成功操作键、阻塞键与审计历史。
    /// · 成功键用于按 operationId 幂等（同参数返回 AlreadyCompleted，不重复执行）；
    /// · 失败且完整回滚的操作可重试；回滚不完整的操作键被 Block，防止在不确定状态上重复提交。
    /// </summary>
    public sealed class CraftCompositionLedger : GameComponent
    {
        public const int MaxHistory = 512;
        private List<CraftCompositionRecord> history = new();
        private List<string> completedKeys = new();
        private List<string> blockedKeys = new();
        private List<string> inProgressKeys = new();
        private int nextSequence = 1;

        public CraftCompositionLedger(Game game) { }

        public static CraftCompositionLedger? Instance => Current.Game?.GetComponent<CraftCompositionLedger>();

        public static CraftCompositionLedger Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftCompositionLedger requires Current.Game.");
            CraftCompositionLedger? ledger = game.GetComponent<CraftCompositionLedger>();
            if (ledger == null)
            {
                ledger = new CraftCompositionLedger(game);
                game.components.Add(ledger);
            }
            return ledger;
        }

        public IReadOnlyList<CraftCompositionRecord> History => history;

        public CraftCompositionRecord? FindCompleted(string baseKey)
        {
            for (int i = history.Count - 1; i >= 0; i--)
            {
                CraftCompositionRecord? r = history[i];
                if (r != null && r.success && r.baseKey == baseKey) return r;
            }
            return null;
        }

        public bool HasCompletedKey(string baseKey) => completedKeys.Contains(baseKey);

        public bool IsBlocked(string baseKey) => blockedKeys.Contains(baseKey);

        public bool IsInProgress(string baseKey) => inProgressKeys.Contains(baseKey);

        public bool TryBegin(string baseKey)
        {
            if (string.IsNullOrEmpty(baseKey)) return false;
            if (inProgressKeys.Contains(baseKey) || completedKeys.Contains(baseKey) || blockedKeys.Contains(baseKey)) return false;
            inProgressKeys.Add(baseKey);
            return true;
        }

        public void Cancel(string baseKey) => inProgressKeys.Remove(baseKey);

        public void Complete(string baseKey)
        {
            inProgressKeys.Remove(baseKey);
            blockedKeys.Remove(baseKey);
            if (!string.IsNullOrEmpty(baseKey) && !completedKeys.Contains(baseKey)) completedKeys.Add(baseKey);
        }

        public void Block(string baseKey)
        {
            inProgressKeys.Remove(baseKey);
            if (!string.IsNullOrEmpty(baseKey) && !blockedKeys.Contains(baseKey)) blockedKeys.Add(baseKey);
        }

        public void Append(CraftCompositionRecord? record)
        {
            if (record == null) return;
            record.sequence = nextSequence++;
            history.Add(record);
            while (history.Count > MaxHistory) history.RemoveAt(0);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref history, "pfCompositionHistory", LookMode.Deep);
            Scribe_Collections.Look(ref completedKeys, "pfCompositionCompletedKeys", LookMode.Value);
            Scribe_Collections.Look(ref blockedKeys, "pfCompositionBlockedKeys", LookMode.Value);
            Scribe_Values.Look(ref nextSequence, "pfCompositionNextSequence", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                history ??= new List<CraftCompositionRecord>();
                history.RemoveAll(r => r == null);
                completedKeys ??= new List<string>();
                completedKeys.RemoveAll(string.IsNullOrEmpty);
                blockedKeys ??= new List<string>();
                blockedKeys.RemoveAll(string.IsNullOrEmpty);
                inProgressKeys.Clear(); // 进程中断留下的“执行中”不跨存档保留；其状态由读档核对兜底。
                nextSequence = Math.Max(nextSequence, history.Count + 1);
            }
        }

        public override void StartedNewGame()
        {
            history.Clear();
            completedKeys.Clear();
            blockedKeys.Clear();
            inProgressKeys.Clear();
            nextSequence = 1;
        }
    }

    /// <summary>运行期地图描述（供合并/分离预检使用；测试可注入）。</summary>
    public sealed class CraftCompositionMapInfo
    {
        public int mapId = -1;
        public int width;
        public int height;
        public bool tracked = true;
        /// <summary>当前地图的基准船籍（CraftRegistry.GetBaseCraft；没有则 -1）。</summary>
        public int baseCraftId = -1;
    }

    /// <summary>待完工甲板订单快照（跨地图组件边界传递；不含内部引用）。</summary>
    public sealed class CraftPendingDeckOrderInfo
    {
        public int cellX;
        public int cellZ;
        public int blueprintThingId = -1;
        public int craftId = -1;
        public int shipyardId = -1;

        public DockCell Cell => new(cellX, cellZ);
    }

    /// <summary>
    /// 永久并入对地图世界的访问抽象：默认真实实现读写 RimWorld Map / MapComponent_CraftOwnership；
    /// 测试可注入最小实现覆盖 S02 流程（不依赖真实 Map 生成）。
    /// </summary>
    public interface ICraftCompositionWorld
    {
        bool TryGetMapInfo(int mapId, out CraftCompositionMapInfo info);
        List<DockCell> GetOwnedCells(int mapId, int craftId);
        /// <summary>把 cells 的归属从 fromCraftId 转给 toCraftId（全部成功才返回 true；失败不得留下部分改动）。</summary>
        bool TryReassignCells(int mapId, int fromCraftId, int toCraftId, IReadOnlyList<DockCell> cells, out string error);
        List<CraftPendingDeckOrderInfo> GetPendingOrders(int mapId);
        bool TrySetPendingOrderCraft(int mapId, CraftPendingDeckOrderInfo order, int craftId, out string error);
        /// <summary>并入后的最佳努力实体/地图宿主重绑（失败只记 note，不回滚已提交记录）。</summary>
        void AfterMergeEntityRebind(int mapId, CraftRecord target, CraftRecord source, bool adoptedSourceEntity, List<string> notes);
    }

    /// <summary>永久并入运行期真实世界实现：归属组件、待完工订单、SpaceEntity 宿主重绑。</summary>
    public sealed class CraftCompositionRuntimeWorld : ICraftCompositionWorld
    {
        public bool TryGetMapInfo(int mapId, out CraftCompositionMapInfo info)
        {
            info = new CraftCompositionMapInfo { mapId = mapId };
            Map? map = CraftRegistry.FindMap(mapId);
            if (map == null) return false;
            info.width = map.Size.x;
            info.height = map.Size.z;
            info.tracked = CraftMapRules.IsTrackedSpaceMap(map);
            info.baseCraftId = CraftRegistry.Instance?.GetBaseCraft(map)?.craftId ?? -1;
            return true;
        }

        public List<DockCell> GetOwnedCells(int mapId, int craftId)
        {
            var result = new List<DockCell>();
            Map? map = CraftRegistry.FindMap(mapId);
            if (map == null) return result;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null) comp = CraftOwnershipService.GetOrAdd(map);
            else comp.EnsureInitialized();
            if (comp == null) return result;
            foreach (IntVec3 c in comp.GetCells(craftId)) result.Add(new DockCell(c.x, c.z));
            return result;
        }

        public bool TryReassignCells(int mapId, int fromCraftId, int toCraftId, IReadOnlyList<DockCell> cells, out string error)
        {
            error = "";
            Map? map = CraftRegistry.FindMap(mapId);
            if (map == null) { error = $"地图 {mapId} 未加载。"; return false; }
            return CraftOwnershipService.TryReassignCraftCells(map, fromCraftId, toCraftId, cells, out error);
        }

        public List<CraftPendingDeckOrderInfo> GetPendingOrders(int mapId)
        {
            var result = new List<CraftPendingDeckOrderInfo>();
            Map? map = CraftRegistry.FindMap(mapId);
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null) return result;
            foreach (PendingDeckOrder pending in comp.PendingOrders)
            {
                if (pending == null) continue;
                result.Add(new CraftPendingDeckOrderInfo
                {
                    cellX = pending.cell.x, cellZ = pending.cell.z,
                    blueprintThingId = pending.blueprintThingId,
                    craftId = pending.craftId,
                    shipyardId = pending.shipyardId
                });
            }
            return result;
        }

        public bool TrySetPendingOrderCraft(int mapId, CraftPendingDeckOrderInfo order, int craftId, out string error)
        {
            error = "";
            if (order == null) { error = "缺少待完工订单。"; return false; }
            Map? map = CraftRegistry.FindMap(mapId);
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null) { error = $"地图 {mapId} 缺少归属组件。"; return false; }
            if (!comp.TrySetPendingCraft(new IntVec3(order.cellX, 0, order.cellZ), order.blueprintThingId, craftId))
            {
                error = $"待完工订单（格 {order.cellX},{order.cellZ}，蓝图 {order.blueprintThingId}）已不存在或与快照不一致。";
                return false;
            }
            return true;
        }

        public void AfterMergeEntityRebind(int mapId, CraftRecord target, CraftRecord source, bool adoptedSourceEntity, List<string> notes)
        {
            try
            {
                Map? map = CraftRegistry.FindMap(mapId);
                if (map == null || target == null || source == null) return;
                SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                SpaceMapComp? mapComp = map.GetComponent<SpaceMapComp>();
                if (sg == null || mapComp == null) return;
                if (adoptedSourceEntity) return; // 目标继承来源实体；若来源是宿主，该实体现在归目标，无需换绑。
                if (source.entityId < 0 || source.entityId == target.entityId) return;
                bool wasOwner = mapComp.ownerEntityId == source.entityId;
                CraftSpaceIdentity.UnlinkFromMap(source, mapId);
                if (!wasOwner) return;
                SpaceEntity? targetEntity = target.entityId >= 0 ? sg.GetEntityById(target.entityId) : null;
                if (targetEntity == null)
                {
                    notes.Add("来源实体曾是地图宿主，但目标没有可用实体，地图宿主未自动转移（需游戏内核对物理汇总）。");
                    return;
                }
                SpaceMapGenerator.LinkEntityToMap(targetEntity, map);
                notes.Add($"地图宿主由来源实体 #{source.entityId} 转给目标实体 #{target.entityId}（最佳努力，需游戏内核对物理汇总）。");
            }
            catch (Exception e)
            {
                notes.Add("并入后实体/宿主重绑失败（不改写已提交记录）：" + e.Message);
            }
        }
    }

    public enum CraftCompositionStatus
    {
        Rejected = 0,
        Completed = 1,
        AlreadyCompleted = 2,
        FailedRecovered = 3,
        FailedUnrecovered = 4
    }

    /// <summary>永久并入结果（success/message/reason 可直接给 UI/调试菜单；失败不抛给玩家）。</summary>
    public sealed class CraftMergeResult
    {
        public bool success;
        public CraftCompositionStatus status = CraftCompositionStatus.Rejected;
        public string operationId = "";
        public string message = "";
        public string reason = "";
        public int targetCraftId = -1;
        public int sourceCraftId = -1;
        public int mapId = -1;
        public int transferredCells;
        public int addedParts;
        public int renamedParts;
        public int addedInterfaces;
        public int renamedInterfaces;
        public Vector3 oldHullBounds;
        public Vector3 newHullBounds;
        public CraftCapabilities mergedCapabilities;
        public bool targetBecomesBaseCraft;
        public List<string> notes = new();
        public CraftCompositionPlan? plan;
    }

    /// <summary>永久并入只读预览（不写世界、不占操作 ID）；供 UI/调试菜单先展示再执行。</summary>
    public sealed class CraftMergePreview
    {
        public bool available;
        public string message = "";
        public string reason = "";
        public int targetCraftId = -1;
        public int sourceCraftId = -1;
        public int mapId = -1;
        public CraftCompositionPlan? plan;
        public List<CraftPendingDeckOrderInfo> pendingOrdersToTransfer = new();
        public List<CraftDockRelation> finalRelations = new();
        public List<string> notes = new();
    }

    /// <summary>
    /// 永久并入运行时服务（阶段二 S02；验收「已改建舱段对接→永久并入→拆临时通道→主动分离」）：
    /// · 仅同图：两船都已加载、同图、非 Destroyed/Merged；跨图明确拒绝（不迁移、不重建实际建筑/人员/物品）；
    /// · 甲板归属 source→target（目标 origin/yaw 不变）；目标 hullBounds 扩张、能力/标签/Part/接口合并；
    /// · 停靠关系：双方关系清理；来源与第三方的停靠关系安全转移给目标（会重复则拒绝）；pending 订单转给目标；
    /// · 任何异常按快照回滚记录/归属/关系/订单/能力；成功写持久审计供追溯，按 operationId 幂等；
    /// · 实体/编组冲突（同实体、不同编组、绑定不完整）在预检拒绝；并入后地图宿主/实体重绑为最佳努力并记 note。
    /// 边界（需游戏内人工验证）：真实地图上的建筑/人员/物品原地保留不迁移；刚性运动/物理汇总/读档后表现不在自动测试内。
    /// </summary>
    public static class CraftCompositionService
    {
        private static readonly CraftCompositionRuntimeWorld RuntimeWorld = new();
        /// <summary>测试/子模组可注入世界适配器；null = 真实 RimWorld 实现。测试结束请恢复 null。</summary>
        public static ICraftCompositionWorld? WorldOverride { get; set; }

        private static ICraftCompositionWorld World => WorldOverride ?? RuntimeWorld;

        private sealed class DockAfter
        {
            public int dockedWith = -1;
            public DockMode mode = DockMode.Mechanical;
            public CraftState state;
        }

        private sealed class MergeContext
        {
            public CraftRecord target = null!;
            public CraftRecord source = null!;
            public CraftCompositionMapInfo mapInfo = null!;
            public CraftCompositionPlan plan = null!;
            public List<CraftPendingDeckOrderInfo> sourcePending = new();
            public List<CraftDockRelation> originalRelations = new();
            public List<CraftDockRelation> finalRelations = new();
            public Dictionary<CraftRecord, DockAfter> dockedAfter = new();
        }

        // ── 公开 API ────────────────────────────────────────────────────────

        /// <summary>只读预览：不写任何状态、不占 operationId；失败给出可读原因。</summary>
        public static CraftMergePreview PreviewMerge(int targetCraftId, int sourceCraftId)
        {
            var preview = new CraftMergePreview { targetCraftId = targetCraftId, sourceCraftId = sourceCraftId };
            if (!TryBuildMergeContext(targetCraftId, sourceCraftId, out MergeContext? ctx, out string code, out string message))
            {
                preview.reason = code;
                preview.message = message;
                return preview;
            }
            preview.available = true;
            preview.reason = "ok";
            preview.message = $"可以并入：来源船 {ctx!.source.name} → 目标船 {ctx.target.name}（同图 {ctx.mapInfo.mapId}，转移 {ctx.plan.transferredCells.Count} 格、" +
                              $"{ctx.plan.mergedParts.Count} 个 Part、{ctx.plan.mergedInterfaces.Count} 个接口）。";
            preview.mapId = ctx.mapInfo.mapId;
            preview.plan = ctx.plan;
            preview.pendingOrdersToTransfer = new List<CraftPendingDeckOrderInfo>(ctx.sourcePending);
            preview.finalRelations = ctx.finalRelations.Select(CloneRelation).ToList();
            preview.notes = new List<string>(ctx.plan.notes);
            return preview;
        }

        /// <summary>
        /// 玩家主动永久并入：把 sourceCraftId 的甲板归属与 Part/接口/能力并入 targetCraftId。
        /// operationId 必填且稳定：同参数重复调用返回 AlreadyCompleted；换参数复用同一 ID 会被拒绝。
        /// </summary>
        public static CraftMergeResult PermanentMerge(int targetCraftId, int sourceCraftId, string operationId)
        {
            var result = new CraftMergeResult { targetCraftId = targetCraftId, sourceCraftId = sourceCraftId };
            if (Current.Game == null) return Reject(result, "not-in-game", "不在游戏内，无法执行永久并入。");
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return Reject(result, "no-registry", "CraftRegistry 不可用。");
            if (string.IsNullOrWhiteSpace(operationId))
                return Reject(result, "missing-operation-id", "缺少 operationId（用于幂等与审计，不能为空）。");
            result.operationId = operationId;
            CraftCompositionLedger ledger = CraftCompositionLedger.Require();
            string baseKey = BaseKey(CraftCompositionOperationKind.Merge, operationId);
            string requestKey = baseKey + "|" + targetCraftId + ">" + sourceCraftId;

            CraftCompositionRecord? completedRecord = ledger.FindCompleted(baseKey);
            if (completedRecord != null || ledger.HasCompletedKey(baseKey))
            {
                if (completedRecord != null && completedRecord.requestKey != requestKey)
                    return Reject(result, "operation-id-conflict", $"操作 ID \"{operationId}\" 已用于另一组并入目标/来源，拒绝混用。");
                return AlreadyCompletedMerge(result, completedRecord);
            }
            if (ledger.IsBlocked(baseKey))
                return Reject(result, "operation-blocked", "该操作 ID 之前失败且回滚不完整，需要人工处理，拒绝重复执行。");
            if (!ledger.TryBegin(baseKey))
                return Reject(result, "operation-in-progress", "该操作 ID 正在执行中，拒绝并发重入。");

            MergeContext? ctx = null;
            try
            {
                if (!TryBuildMergeContext(targetCraftId, sourceCraftId, out ctx, out string code, out string message))
                {
                    ledger.Cancel(baseKey);
                    Reject(result, code, message);
                    AppendMergeRecord(ledger, result, baseKey, requestKey, false, null);
                    return result;
                }
            }
            catch (Exception e)
            {
                ledger.Cancel(baseKey);
                Reject(result, "precheck-exception", "并入预检异常，未做任何改动：" + e.Message);
                AppendMergeRecord(ledger, result, baseKey, requestKey, false, null);
                return result;
            }

            CraftRecord target = ctx!.target;
            CraftRecord source = ctx.source;
            CraftCompositionPlan plan = ctx.plan;
            int mapId = ctx.mapInfo.mapId;
            result.mapId = mapId;
            result.reason = "ok";
            result.oldHullBounds = target.hullBounds;
            result.newHullBounds = plan.mergedHullBounds;
            result.mergedCapabilities = plan.mergedCapabilities;
            result.targetBecomesBaseCraft = plan.targetBecomesBaseCraft;
            result.plan = plan;
            result.notes = new List<string>(plan.notes);

            // 事务前快照（回滚用；不依赖真实 Map）。
            CraftRecord targetBefore = target.Clone();
            CraftRecord sourceBefore = source.Clone();
            CraftDockingLedger? dockingLedger = CraftDockingLedger.Instance;
            List<CraftDockRelation> relationsBefore = dockingLedger != null
                ? dockingLedger.Relations.Where(r => r != null).ToList()
                : new List<CraftDockRelation>();
            var dockedBefore = new Dictionary<CraftRecord, (int docked, DockMode mode, CraftState state)>();
            foreach (CraftRecord craft in ctx.dockedAfter.Keys) dockedBefore[craft] = (craft.dockedWithCraftId, craft.dockMode, craft.state);
            dockedBefore[target] = (target.dockedWithCraftId, target.dockMode, target.state);
            dockedBefore[source] = (source.dockedWithCraftId, source.dockMode, source.state);
            List<CraftPendingDeckOrderInfo> pendingBefore = ctx.sourcePending.Select(p => new CraftPendingDeckOrderInfo
            {
                cellX = p.cellX, cellZ = p.cellZ, blueprintThingId = p.blueprintThingId, craftId = p.craftId, shipyardId = p.shipyardId
            }).ToList();

            try
            {
                // 1) 甲板归属 source → target（同图，格坐标不变）。
                if (!World.TryReassignCells(mapId, source.craftId, target.craftId, plan.transferredCells, out string cellError))
                    throw new InvalidOperationException("甲板归属转移失败：" + cellError);
                HashSet<DockCell> targetCellsNow = new(World.GetOwnedCells(mapId, target.craftId));
                foreach (DockCell c in plan.transferredCells)
                    if (!targetCellsNow.Contains(c))
                        throw new InvalidOperationException($"甲板格 ({c.x},{c.z}) 未转归目标船，归属核对失败。");

                // 2) pending 甲板订单 source → target（完成时按 pending.craftId 自动归目标）。
                foreach (CraftPendingDeckOrderInfo order in pendingBefore)
                {
                    if (!World.TrySetPendingOrderCraft(mapId, order, target.craftId, out string pendingError))
                        throw new InvalidOperationException("转移待完工订单失败：" + pendingError);
                    result.notes.Add($"待完工甲板订单（格 {order.cellX},{order.cellZ}）已转给目标船。");
                }

                // 3) 停靠关系：清理双方关系、转移来源的第三方关系，并同步 dockedWithCraftId/dockMode/state。
                CraftDockingLedger applyDockingLedger = CraftDockingLedger.Require();
                applyDockingLedger.RemoveAll(r => true);
                foreach (CraftDockRelation relation in ctx.finalRelations) applyDockingLedger.AddOrReplace(relation);
                foreach (KeyValuePair<CraftRecord, DockAfter> kv in ctx.dockedAfter)
                {
                    if (kv.Key == source) continue;
                    kv.Key.dockedWithCraftId = kv.Value.dockedWith;
                    kv.Key.dockMode = kv.Value.mode;
                    kv.Key.state = kv.Value.state;
                }

                // 4) 目标记录：Part/接口/hullBounds/能力/标签/基准/实体（在清空来源实体前做宿主重绑）。
                World.AfterMergeEntityRebind(mapId, target, source, plan.adoptedSourceEntity, result.notes);
                target.installedParts.AddRange(plan.mergedParts.Select(CraftCompositionCore.ClonePart));
                target.dockingInterfaces.AddRange(plan.mergedInterfaces.Select(CraftCompositionCore.CloneInterface));
                target.hullBounds = plan.mergedHullBounds;
                target.capabilities = plan.mergedCapabilities;
                target.capabilityTags = new List<string>(plan.mergedCapabilityTags);
                target.isBaseCraft = plan.targetBecomesBaseCraft;
                target.entityId = plan.targetEntityId;
                target.groupId = plan.targetGroupId;

                // 5) 来源记录：保留供追溯（不物理删除），但不再独立存在/占图。
                source.state = CraftState.Merged;
                source.mergedIntoCraftId = target.craftId;
                source.isBaseCraft = false;
                source.mapId = -1;
                source.dockedWithCraftId = -1;
                source.dockMode = DockMode.Mechanical;
                source.entityId = -1;
                source.groupId = -1;
                source.installedParts.Clear();
                source.dockingInterfaces.Clear();

                result.success = true;
                result.status = CraftCompositionStatus.Completed;
                result.transferredCells = plan.transferredCells.Count;
                result.addedParts = plan.mergedParts.Count;
                result.renamedParts = plan.renamedPartIds.Count;
                result.addedInterfaces = plan.mergedInterfaces.Count;
                result.renamedInterfaces = plan.renamedInterfaceIds.Count;
                result.message = $"永久并入完成：来源船 {source.name}(#{source.craftId}) 的 {plan.transferredCells.Count} 个甲板格、" +
                                 $"{plan.mergedParts.Count} 个 Part、{plan.mergedInterfaces.Count} 个接口并入目标船 {target.name}(#{target.craftId})；" +
                                 "实际建筑/人员/物品原地保留（同图未迁移），来源记录标记为已并入。" +
                                 (plan.renamedPartIds.Count + plan.renamedInterfaceIds.Count > 0
                                     ? $" 重命名 {plan.renamedPartIds.Count} 个 Part、{plan.renamedInterfaceIds.Count} 个接口以避免 ID 冲突。"
                                     : "");
                ledger.Complete(baseKey);
                AppendMergeRecord(ledger, result, baseKey, requestKey, true, plan);
                return result;
            }
            catch (Exception error)
            {
                bool recovered = true;
                string recoveryError = RollbackMerge(ledger, mapId, target, source, plan, targetBefore, sourceBefore,
                    relationsBefore, dockedBefore, pendingBefore, ref recovered);
                if (recovered)
                {
                    ledger.Cancel(baseKey);
                    result.success = false;
                    result.status = CraftCompositionStatus.FailedRecovered;
                    result.reason = "failed-recovered";
                    result.message = "永久并入失败，已按快照整体恢复原状：" + error.Message;
                }
                else
                {
                    ledger.Block(baseKey);
                    result.success = false;
                    result.status = CraftCompositionStatus.FailedUnrecovered;
                    result.reason = "failed-unrecovered";
                    result.message = "永久并入失败且回滚不完整，需要人工核对：" + error.Message + "；" + recoveryError;
                }
                AppendMergeRecord(ledger, result, baseKey, requestKey, false, plan);
                return result;
            }
        }

        // ── 预检与规划 ──────────────────────────────────────────────────────

        private static bool TryBuildMergeContext(int targetCraftId, int sourceCraftId, out MergeContext? ctx,
            out string code, out string message)
        {
            ctx = null;
            code = "";
            message = "";
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null || Current.Game == null)
            {
                code = "not-in-game";
                message = "不在游戏内，无法规划永久并入。";
                return false;
            }
            if (targetCraftId <= 0 || sourceCraftId <= 0)
            {
                code = "invalid-craft";
                message = "目标/来源船籍无效。";
                return false;
            }
            if (targetCraftId == sourceCraftId)
            {
                code = "same-craft";
                message = "不能把一艘航天器并入它自己。";
                return false;
            }
            CraftRecord? target = registry.Get(targetCraftId);
            CraftRecord? source = registry.Get(sourceCraftId);
            if (target == null) { code = "target-missing"; message = $"目标航天器 #{targetCraftId} 不存在。"; return false; }
            if (source == null) { code = "source-missing"; message = $"来源航天器 #{sourceCraftId} 不存在。"; return false; }
            if (target.state == CraftState.Destroyed) { code = "target-destroyed"; message = $"目标航天器 {target.name} 已销毁，不能并入。"; return false; }
            if (target.state == CraftState.Merged) { code = "target-merged"; message = $"目标航天器 {target.name} 已并入其他航天器，不能再作为并入目标。"; return false; }
            if (source.state == CraftState.Destroyed) { code = "source-destroyed"; message = $"来源航天器 {source.name} 已销毁，不能并入。"; return false; }
            if (source.state == CraftState.Merged) { code = "source-merged"; message = $"来源航天器 {source.name} 已并入其他航天器，不能重复并入。"; return false; }
            if (target.mapId < 0 || source.mapId < 0)
            {
                code = "not-on-map";
                message = "两艘航天器都必须位于已加载的地图；本阶段永久并入只在同图进行（不跨图迁移）。";
                return false;
            }
            if (target.mapId != source.mapId)
            {
                code = "cross-map";
                message = $"本阶段永久并入要求两船在同一张已加载地图上（目标图 {target.mapId}，来源图 {source.mapId}）；跨图不迁移，请先完成可通行对接让两船同图，再下达并入。";
                return false;
            }
            if (!World.TryGetMapInfo(target.mapId, out CraftCompositionMapInfo mapInfo) || !mapInfo.tracked)
            {
                code = "map-not-tracked";
                message = $"两船所在地图 {target.mapId} 未加载或不是受管的航天器/空间站地图，无法并入甲板归属。";
                return false;
            }
            bool targetYardBusy = FindActiveShipyardOrderFor(targetCraftId, out int targetYard, out string targetOrder);
            bool sourceYardBusy = FindActiveShipyardOrderFor(sourceCraftId, out int sourceYard, out string sourceOrder);
            if (targetYardBusy || sourceYardBusy)
            {
                int yard = targetYardBusy ? targetYard : sourceYard;
                code = "active-shipyard-order";
                message = $"船坞 #{yard} 仍有未结束订单（{(targetYardBusy ? targetOrder : sourceOrder)}）；请先取消或完成船坞订单再并入。";
                return false;
            }

            List<DockCell> targetCells = World.GetOwnedCells(target.mapId, target.craftId);
            List<DockCell> sourceCells = World.GetOwnedCells(source.mapId, source.craftId);
            var request = new CraftMergeRequest
            {
                operationId = "",
                targetCraftId = target.craftId,
                sourceCraftId = source.craftId,
                targetMapId = target.mapId,
                sourceMapId = source.mapId,
                targetOriginX = target.originX, targetOriginZ = target.originZ, targetYawSteps = target.yawSteps,
                sourceOriginX = source.originX, sourceOriginZ = source.originZ, sourceYawSteps = source.yawSteps,
                targetMapWidth = mapInfo.width, targetMapHeight = mapInfo.height,
                targetHullBounds = target.hullBounds,
                sourceHullBounds = source.hullBounds,
                targetCells = targetCells,
                sourceCells = sourceCells,
                targetKind = target.kind,
                sourceKind = source.kind,
                targetIsBaseCraft = target.isBaseCraft,
                // 来源是基准船，或当前地图基准即来源，或地图尚无基准：并入后由目标承担主图基准，不丢保护。
                sourceIsBaseCraft = source.isBaseCraft || mapInfo.baseCraftId == source.craftId || mapInfo.baseCraftId < 0,
                targetInstalledParts = target.installedParts,
                sourceInstalledParts = source.installedParts,
                targetDockingInterfaces = target.dockingInterfaces,
                sourceDockingInterfaces = source.dockingInterfaces,
                targetCapabilities = target.capabilities,
                sourceCapabilities = source.capabilities,
                targetCapabilityTags = target.capabilityTags,
                sourceCapabilityTags = source.capabilityTags,
                targetEntityId = target.entityId,
                targetGroupId = target.groupId,
                sourceEntityId = source.entityId,
                sourceGroupId = source.groupId
            };
            CraftCompositionPlan plan = CraftCompositionCore.Plan(request);
            if (!plan.Success)
            {
                CraftCompositionFailure failure = plan.failures[0];
                code = "merge-precheck:" + failure.code;
                message = string.Join("；", plan.failures.Select(f => f.message));
                return false;
            }

            CraftDockingLedger? dockingLedger = CraftDockingLedger.Instance;
            List<CraftDockRelation> originalRelations = dockingLedger != null
                ? dockingLedger.Relations.Where(r => r != null).ToList()
                : new List<CraftDockRelation>();
            if (!TryPlanRelations(target, source, originalRelations, out List<CraftDockRelation> finalRelations,
                    out string relationError))
            {
                code = "docking-relation-conflict";
                message = relationError;
                return false;
            }
            ComputeDockedAfter(registry, target, source, originalRelations, finalRelations, out Dictionary<CraftRecord, DockAfter> dockedAfter);

            ctx = new MergeContext
            {
                target = target,
                source = source,
                mapInfo = mapInfo,
                plan = plan,
                originalRelations = originalRelations,
                finalRelations = finalRelations,
                dockedAfter = dockedAfter,
                sourcePending = World.GetPendingOrders(mapInfo.mapId)
                    .Where(o => o != null && o.craftId == source.craftId)
                    .Select(o => new CraftPendingDeckOrderInfo
                    {
                        cellX = o.cellX, cellZ = o.cellZ, blueprintThingId = o.blueprintThingId,
                        craftId = o.craftId, shipyardId = o.shipyardId
                    }).ToList()
            };
            return true;
        }

        // ── 回滚 ────────────────────────────────────────────────────────────

        private static string RollbackMerge(CraftCompositionLedger ledger, int mapId, CraftRecord target, CraftRecord source,
            CraftCompositionPlan plan, CraftRecord targetBefore, CraftRecord sourceBefore,
            List<CraftDockRelation> relationsBefore,
            Dictionary<CraftRecord, (int docked, DockMode mode, CraftState state)> dockedBefore,
            List<CraftPendingDeckOrderInfo> pendingBefore, ref bool recovered)
        {
            string errors = "";
            // 1) 甲板归属：目标当前持有的参与格转回来源（只转本次参与且现归目标的格）。
            try
            {
                HashSet<DockCell> targetNow = new(World.GetOwnedCells(mapId, target.craftId));
                var toRestore = plan.transferredCells.Where(c => targetNow.Contains(c)).ToList();
                if (toRestore.Count > 0 && !World.TryReassignCells(mapId, target.craftId, source.craftId, toRestore, out string cellError))
                {
                    recovered = false;
                    errors += " 甲板归属回滚失败：" + cellError;
                }
            }
            catch (Exception e) { recovered = false; errors += " 甲板归属回滚异常：" + e.Message; }

            // 2) 待完工订单转回来源。
            foreach (CraftPendingDeckOrderInfo order in pendingBefore)
            {
                try
                {
                    if (!World.TrySetPendingOrderCraft(mapId, order, source.craftId, out string pendingError) && !string.IsNullOrEmpty(pendingError))
                    {
                        // 若订单本来就没被改过，恢复成来源仍应成功；失败才记不完整。
                        recovered = false;
                        errors += " 待完工订单回滚失败：" + pendingError;
                    }
                }
                catch (Exception e) { recovered = false; errors += " 待完工订单回滚异常：" + e.Message; }
            }

            // 3) 停靠关系与 dockedWith/mode/state 恢复。
            try
            {
                if (CraftDockingLedger.Instance != null)
                {
                    CraftDockingLedger dockingLedger = CraftDockingLedger.Require();
                    dockingLedger.RemoveAll(r => true);
                    foreach (CraftDockRelation relation in relationsBefore) dockingLedger.AddOrReplace(relation);
                }
            }
            catch (Exception e) { recovered = false; errors += " 停靠关系回滚异常：" + e.Message; }
            foreach (KeyValuePair<CraftRecord, (int docked, DockMode mode, CraftState state)> kv in dockedBefore)
            {
                try
                {
                    kv.Key.dockedWithCraftId = kv.Value.docked;
                    kv.Key.dockMode = kv.Value.mode;
                    kv.Key.state = kv.Value.state;
                }
                catch (Exception e) { recovered = false; errors += " docked 字段回滚异常：" + e.Message; }
            }

            // 4) 船籍记录（含 Part/接口/能力/bounds/base/entity）恢复。
            try { CopyRecordState(targetBefore, target); }
            catch (Exception e) { recovered = false; errors += " 目标记录回滚异常：" + e.Message; }
            try { CopyRecordState(sourceBefore, source); }
            catch (Exception e) { recovered = false; errors += " 来源记录回滚异常：" + e.Message; }
            return errors.Trim();
        }

        private static void CopyRecordState(CraftRecord from, CraftRecord to)
        {
            to.craftId = from.craftId;
            to.factionId = from.factionId;
            to.name = from.name;
            to.kind = from.kind;
            to.state = from.state;
            to.mapId = from.mapId;
            to.entityId = from.entityId;
            to.groupId = from.groupId;
            to.originX = from.originX;
            to.originZ = from.originZ;
            to.yawSteps = from.yawSteps;
            to.designId = from.designId;
            to.shipyardId = from.shipyardId;
            to.isBaseCraft = from.isBaseCraft;
            to.hullBounds = from.hullBounds;
            to.dockedWithCraftId = from.dockedWithCraftId;
            to.dockMode = from.dockMode;
            to.capabilities = from.capabilities;
            to.mergedIntoCraftId = from.mergedIntoCraftId;
            to.separatedFromCraftId = from.separatedFromCraftId;
            to.installedParts = from.installedParts.Select(p => p == null ? null! : CraftCompositionCore.ClonePart(p)).ToList();
            to.dockingInterfaces = from.dockingInterfaces.Select(i => i == null ? null! : CraftCompositionCore.CloneInterface(i)).ToList();
            to.capabilityTags = new List<string>(from.capabilityTags);
        }

        // ── 停靠关系规划 ────────────────────────────────────────────────────

        private static bool TryPlanRelations(CraftRecord target, CraftRecord source, List<CraftDockRelation> originals,
            out List<CraftDockRelation> finalRelations, out string error)
        {
            finalRelations = new List<CraftDockRelation>();
            error = "";
            var pairSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (CraftDockRelation relation in originals)
            {
                if (relation == null) continue;
                // 双方关系：来源已并入目标，该关系完成使命，移除（通道格是真实地形，不由并入替玩家拆除）。
                if (relation.Involves(source.craftId) && relation.Involves(target.craftId)) continue;
                CraftDockRelation outRelation = relation;
                bool touchesSource = relation.Involves(source.craftId) || relation.keeperCraftId == source.craftId;
                if (touchesSource)
                {
                    outRelation = CloneRelation(relation);
                    if (outRelation.hostCraftId == source.craftId) outRelation.hostCraftId = target.craftId;
                    if (outRelation.visitorCraftId == source.craftId) outRelation.visitorCraftId = target.craftId;
                    if (outRelation.keeperCraftId == source.craftId) outRelation.keeperCraftId = target.craftId;
                }
                string pairKey = Math.Min(outRelation.hostCraftId, outRelation.visitorCraftId) + "|" +
                                 Math.Max(outRelation.hostCraftId, outRelation.visitorCraftId);
                if (!pairSeen.Add(pairKey))
                {
                    error = $"并入后会产生重复的对接关系（{outRelation.hostCraftId} ↔ {outRelation.visitorCraftId}）；" +
                            "请先解除来源船与第三方的对接，或调整目标船现有对接后再并入。";
                    return false;
                }
                finalRelations.Add(outRelation);
            }
            // 目标接管来源的基准/宿主身份时，地图基准字段同步给目标（关系里的 keeper）。
            foreach (CraftDockRelation relation in finalRelations)
            {
                if (relation.keeperCraftId == source.craftId) relation.keeperCraftId = target.craftId;
            }
            return true;
        }

        private static void ComputeDockedAfter(CraftRegistry registry, CraftRecord target, CraftRecord source,
            List<CraftDockRelation> originals, List<CraftDockRelation> finalRelations,
            out Dictionary<CraftRecord, DockAfter> after)
        {
            after = new Dictionary<CraftRecord, DockAfter>();
            var affected = new HashSet<CraftRecord> { target, source };
            foreach (CraftDockRelation relation in originals) AddCrafts(relation);
            foreach (CraftDockRelation relation in finalRelations) AddCrafts(relation);
            foreach (CraftRecord craft in registry.Crafts)
                if (craft != null && craft.dockedWithCraftId == source.craftId) affected.Add(craft);

            foreach (CraftRecord craft in affected)
            {
                if (craft == source)
                {
                    after[craft] = new DockAfter { dockedWith = -1, mode = DockMode.Mechanical, state = CraftState.Merged };
                    continue;
                }
                List<CraftDockRelation> relations = finalRelations.Where(r => r.Involves(craft.craftId)).ToList();
                int partner = -1;
                DockMode mode = craft.dockMode;
                if (relations.Count > 0)
                {
                    CraftDockRelation pick = relations.FirstOrDefault(r => r.PartnerOf(craft.craftId) == craft.dockedWithCraftId) ?? relations[0];
                    partner = pick.PartnerOf(craft.craftId);
                    mode = pick.mode;
                }
                else
                {
                    partner = -1;
                    mode = craft.dockedWithCraftId >= 0 ? DockMode.Mechanical : craft.dockMode;
                }
                CraftState state = craft.state;
                if (state == CraftState.Docked && relations.Count == 0) state = CraftState.Ready;
                after[craft] = new DockAfter { dockedWith = partner, mode = mode, state = state };
            }

            void AddCrafts(CraftDockRelation relation)
            {
                CraftRecord? host = relation.hostCraftId >= 0 ? registry.Get(relation.hostCraftId) : null;
                CraftRecord? visitor = relation.visitorCraftId >= 0 ? registry.Get(relation.visitorCraftId) : null;
                CraftRecord? keeper = relation.keeperCraftId >= 0 ? registry.Get(relation.keeperCraftId) : null;
                if (host != null) affected.Add(host);
                if (visitor != null) affected.Add(visitor);
                if (keeper != null) affected.Add(keeper);
            }
        }

        public static CraftDockRelation CloneRelation(CraftDockRelation relation)
        {
            var copy = new CraftDockRelation
            {
                operationId = relation.operationId ?? "",
                hostCraftId = relation.hostCraftId,
                visitorCraftId = relation.visitorCraftId,
                keeperCraftId = relation.keeperCraftId,
                mode = relation.mode,
                mapMode = relation.mapMode,
                mapId = relation.mapId,
                visitorOriginX = relation.visitorOriginX,
                visitorOriginZ = relation.visitorOriginZ,
                visitorYawSteps = relation.visitorYawSteps,
                channelTerrainDefName = relation.channelTerrainDefName ?? ""
            };
            if (relation.createdChannelCells != null)
                foreach (IntVec3 c in relation.createdChannelCells) copy.createdChannelCells.Add(c);
            return copy;
        }

        // ── 杂项 ────────────────────────────────────────────────────────────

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

        internal static string BaseKey(CraftCompositionOperationKind kind, string operationId)
            => (kind == CraftCompositionOperationKind.Merge ? "merge:" : "sep:") + operationId;

        internal static CraftMergeResult Reject(CraftMergeResult result, string code, string message)
        {
            result.success = false;
            result.status = CraftCompositionStatus.Rejected;
            result.reason = code;
            result.message = message;
            return result;
        }

        private static CraftMergeResult AlreadyCompletedMerge(CraftMergeResult result, CraftCompositionRecord? record)
        {
            result.success = true;
            result.status = CraftCompositionStatus.AlreadyCompleted;
            result.reason = "ok";
            result.message = "该并入操作已完成，不重复执行。";
            if (record != null)
            {
                result.targetCraftId = record.targetCraftId;
                result.sourceCraftId = record.sourceCraftId;
                result.mapId = record.mapId;
                result.transferredCells = record.transferredCells;
                result.addedParts = record.movedParts;
                result.addedInterfaces = record.movedInterfaces;
                result.newHullBounds = record.newHullBounds;
            }
            return result;
        }

        private static void AppendMergeRecord(CraftCompositionLedger ledger, CraftMergeResult result, string baseKey,
            string requestKey, bool success, CraftCompositionPlan? plan)
        {
            ledger.Append(new CraftCompositionRecord
            {
                tick = Find.TickManager?.TicksGame ?? -1,
                kind = CraftCompositionOperationKind.Merge,
                operationId = result.operationId ?? "",
                baseKey = baseKey,
                requestKey = requestKey,
                success = success,
                code = result.reason ?? "",
                message = result.message ?? "",
                mapId = result.mapId,
                targetCraftId = result.targetCraftId,
                sourceCraftId = result.sourceCraftId,
                sourceOldMapId = -1,
                transferredCells = result.transferredCells,
                movedParts = result.addedParts,
                movedInterfaces = result.addedInterfaces,
                newHullBounds = result.newHullBounds,
                notes = new List<string>(result.notes ?? new List<string>())
            });
        }
    }
}
