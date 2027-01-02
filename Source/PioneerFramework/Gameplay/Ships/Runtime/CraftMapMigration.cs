using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    public enum CraftMoveBatchStatus
    {
        Completed,
        AlreadyCompleted,
        Rejected,
        FailedRecovered,
        FailedUnrecovered
    }

    /// <summary>一次整体迁移中的单船移动规格（运行时由对接/离坞服务或子模组构造）。</summary>
    public sealed class CraftMoveSpec
    {
        public int craftId = -1;
        public Map targetMap = null!;
        public int targetOriginX;
        public int targetOriginZ;
        public int targetYawSteps;

        /// <summary>true = 目标图由本次操作新建（回滚时销毁）；false = 复用已有地图（如站图）。</summary>
        public bool ownsTargetMap;

        /// <summary>true = 源图是站图/保留主图，永不自动清理；false = 源图若为独立航天器图且已搬空则清理。</summary>
        public bool keepSourceMap;

        /// <summary>目标图的基准船籍（离坞/分离=本船；合图=主船；复用站图=站）。用于避免读档扫描再生成空壳基准船。</summary>
        public int baseCraftId = -1;
    }

    public sealed class CraftMoveOutcome
    {
        public int craftId = -1;
        public int sourceMapId = -1;
        public int targetMapId = -1;
        public int oldOriginX, oldOriginZ, oldYawSteps;
        public int newOriginX, newOriginZ, newYawSteps;
        public int cellCount;
        public int thingCount;
        public bool sourceMapDestroyed;
        public string note = "";
    }

    public sealed class CraftMoveBatchResult
    {
        public CraftMoveBatchStatus status = CraftMoveBatchStatus.Rejected;
        public string message = "";
        public List<CraftMoveOutcome> outcomes = new();
        public List<CraftMigrationFailure> failures = new();
        public bool Success => status == CraftMoveBatchStatus.Completed;
    }

    /// <summary>迁移提交前的可选后处理（例如对接通道格的创建/清理）；失败时由 TryMoveMany 整体回滚。</summary>
    public interface ICraftMoveFinalizer
    {
        void Apply();
        void Verify();
        void Rollback();
    }

    /// <summary>
    /// 迁移规则的扩展点。第三方/子模组可注册 Thing 校验器以拒绝不安全迁移（返回原因即拒绝并安全中止）；
    /// 默认不注册任何校验，保持“按实际位置、全部随船”的已定规则。
    /// </summary>
    public static class CraftMigrationRules
    {
        public static readonly List<Func<Thing, Map, string?>> ThingValidators = new();

        public static void RegisterThingValidator(Func<Thing, Map, string?> validator)
        {
            if (validator != null && !ThingValidators.Contains(validator)) ThingValidators.Add(validator);
        }

        public static void ClearThingValidators() => ThingValidators.Clear();

        public static string? ValidateThing(Thing thing, Map sourceMap)
        {
            for (int i = 0; i < ThingValidators.Count; i++)
            {
                string? reason = ThingValidators[i](thing, sourceMap);
                if (!string.IsNullOrEmpty(reason)) return reason;
            }
            return null;
        }
    }

    /// <summary>
    /// 按实际位置迁移一艘船的运行期事务（交接稿 §5.1/§5.3/§5.5；验收 T09–T12）。
    ///
    /// 一次事务 = 预检（纯核规划 + 目标占用/边界/跨边界/区划/待完工订单）→ 快照 → 迁移地形/屋顶/Thing 实例/
    /// 归属格/区划/区域/床归属 → 校验 → 提交记录 → 清理搬空的独立源图；任一步失败则全部回滚，多船一起提交或一起恢复。
    ///
    /// 边界/未覆盖（真实游戏内人工验证）：
    /// · 仅支持整船“平移 + 90° 整数倍旋转”；不支持任意角度/局部重排；
    /// · 区划只支持原版 Zone_Stockpile / Zone_Growing，其余类型在预检阶段拒绝并安全中止；
    /// · 第三方 ThingComp 指向旧图的引用无法自动改写，可通过 CraftMigrationRules.RegisterThingValidator 拒绝；
    /// · 被搬空的独立源图只在它是本系统创建的 SpacecraftMapParent（spacecraftId 以 pf-craft-/pf-joint- 开头）时清理，
    ///   不碰站图/口袋图/地面总装图。
    /// </summary>
    public static class CraftMapMigration
    {
        public const string IndependentMapTagPrefix = "pf-craft-";
        public const string JointMapTagPrefix = "pf-joint-";
        public const int DefaultExtractMargin = 4;
        public const int MinIndependentMapSize = 12;

        // ── 对外只读预检（不写任何状态） ─────────────────────────────────────

        /// <summary>只读预检：目标图能否容纳 craft 的整船甲板/Thing；失败时给出第一处具体原因。</summary>
        public static bool TryValidateMove(int craftId, Map targetMap, int targetOriginX, int targetOriginZ,
            int targetYawSteps, bool targetIsNewEmptyMap, out CraftMigrationPlan plan, out CraftMigrationFailure? failure)
        {
            plan = new CraftMigrationPlan();
            failure = null;
            var registry = CraftRegistry.Instance;
            CraftRecord? craft = registry?.Get(craftId);
            if (craft == null) { failure = Fail(CraftMigrationFailureCode.InvalidRequest, "船籍不存在。"); return false; }
            Map? source = CraftRegistry.FindMap(craft.mapId);
            if (source == null || targetMap == null || source == targetMap)
            {
                failure = Fail(CraftMigrationFailureCode.InvalidRequest, "源图/目标图缺失或相同。");
                return false;
            }
            var ctx = new MoveContext { spec = new CraftMoveSpec
            {
                craftId = craftId, targetMap = targetMap, targetOriginX = targetOriginX, targetOriginZ = targetOriginZ,
                targetYawSteps = targetYawSteps, ownsTargetMap = targetIsNewEmptyMap, baseCraftId = craftId
            } };
            try
            {
                Prepare(ctx, craft, source, targetMap, targetIsNewEmptyMap, null);
            }
            catch (Exception e)
            {
                RestoreTemporaryBase(ctx);
                failure = Fail(CraftMigrationFailureCode.InvalidRequest, e.Message);
                return false;
            }
            plan = ctx.plan;
            if (!plan.Success) { failure = plan.failures.Count > 0 ? plan.failures[0] : Fail(CraftMigrationFailureCode.InvalidRequest, "预检失败。"); return false; }
            RestoreTemporaryBase(ctx);
            return true;
        }

        // ── 整体事务 ─────────────────────────────────────────────────────────

        /// <summary>
        /// 把 specs 里的每艘船整体迁移到各自目标图（同一目标图可有多艘，用于合图）。
        /// operationId 必须稳定：成功后同一 ID 再调返回 AlreadyCompleted；失败回滚后可重试；无法恢复时该 ID 被 Block。
        /// </summary>
        public static CraftMoveBatchResult TryMoveMany(IReadOnlyList<CraftMoveSpec> specs, string operationId,
            ICraftMoveFinalizer? finalizer = null)
        {
            var result = new CraftMoveBatchResult();
            if (Current.Game == null) return Reject(result, "不在游戏内，无法迁移。");
            if (specs == null || specs.Count == 0) return Reject(result, "没有要迁移的船只。");
            if (string.IsNullOrWhiteSpace(operationId)) return Reject(result, "迁移操作 ID 为空（需要稳定 ID 防重复触发）。");
            var ledger = Current.Game.GetComponent<ShipSurfaceTransferLedger>();
            if (ledger == null) return Reject(result, "迁移台账 ShipSurfaceTransferLedger 不可用。");
            var registry = CraftRegistry.Instance;
            if (registry == null) return Reject(result, "CraftRegistry 不可用。");

            var keys = new List<string>();
            var seenCraftIds = new HashSet<int>();
            foreach (CraftMoveSpec spec in specs)
            {
                if (spec == null || spec.craftId < 0 || spec.targetMap == null) return Reject(result, "迁移规格不完整。");
                if (!seenCraftIds.Add(spec.craftId)) return Reject(result, $"同一艘船 {spec.craftId} 在本次事务中出现多次。");
                string key = OpKey(operationId, spec.craftId);
                keys.Add(key);
            }
            bool allCompleted = keys.All(ledger.IsCompleted);
            if (allCompleted)
            {
                result.status = CraftMoveBatchStatus.AlreadyCompleted;
                result.message = "该操作 ID 的迁移已经完成，不重复执行。";
                return result;
            }
            if (keys.Any(ledger.IsBlocked)) return Reject(result, "该操作 ID 之前失败且未恢复，需要人工处理，拒绝重复执行。");
            if (keys.Any(k => !ledger.IsCompleted(k) && ledger.IsCompleted(k))) return Reject(result, "操作状态不一致。");

            // 1) 预检所有参与方（只读，失败不改任何状态）。
            var contexts = new List<MoveContext>();
            MoveContext? pending = null;
            try
            {
                foreach (CraftMoveSpec spec in specs)
                {
                    CraftRecord? craft = registry.Get(spec.craftId);
                    if (craft == null) return Reject(result, $"船籍 {spec.craftId} 不存在。");
                    Map? source = CraftRegistry.FindMap(craft.mapId);
                    if (source == null) return Reject(result, $"船 {craft.name} 不在任何已加载地图上。");
                    if (!Find.Maps.Contains(spec.targetMap)) return Reject(result, "目标地图未加载。");
                    if (source == spec.targetMap) return Reject(result, $"船 {craft.name} 已在目标图上。");
                    Map? anchorMap = null;
                    CraftRecord? anchorCraft = null;
                    if (spec.baseCraftId >= 0 && spec.baseCraftId != spec.craftId)
                    {
                        CraftRecord? baseCraft = registry.Get(spec.baseCraftId);
                        if (baseCraft != null)
                        {
                            anchorCraft = baseCraft;
                            anchorMap = CraftRegistry.FindMap(baseCraft.mapId);
                        }
                    }
                    if (anchorCraft == null)
                    {
                        // 离坞/分离：锚点 = 源图的基准船籍（站/主船）的编组；没有则退回源图 SpaceMapComp 的绑定实体。
                        CraftRecord? sourceBase = registry.GetBaseCraft(source);
                        anchorCraft = sourceBase != null && sourceBase.craftId != spec.craftId ? sourceBase : null;
                        anchorMap = anchorCraft != null ? (CraftRegistry.FindMap(anchorCraft.mapId) ?? source) : source;
                    }
                    var ctx = new MoveContext { spec = spec, anchorCraft = anchorCraft, anchorMap = anchorMap };
                    pending = ctx;
                    Prepare(ctx, craft, source, spec.targetMap, spec.ownsTargetMap, anchorCraft);
                    pending = null;
                    if (!ctx.plan.Success)
                    {
                        RestoreTemporaryBase(ctx);
                        result.failures.AddRange(ctx.plan.failures);
                        result.status = CraftMoveBatchStatus.Rejected;
                        result.message = "迁移预检失败：" + (ctx.plan.failures.Count > 0 ? ctx.plan.failures[0].message : "未知原因");
                        return result;
                    }
                    contexts.Add(ctx);
                }
            }
            catch (Exception e)
            {
                RestoreTemporaryBase(pending);
                foreach (MoveContext c in contexts) RestoreTemporaryBase(c);
                return Reject(result, "迁移预检异常：" + e.Message);
            }

            // 2) 占住操作 ID（防重复触发/并发重入）。
            var begun = new List<string>();
            foreach (string key in keys)
            {
                if (!ledger.TryBegin(key)) { foreach (string b in begun) ledger.Cancel(b); return Reject(result, "迁移操作 ID 正在执行中或已被占用。"); }
                begun.Add(key);
            }

            // 3) 依次应用；任何失败 → 逆序整体回滚。
            bool finalizerApplied = false;
            try
            {
                foreach (MoveContext ctx in contexts)
                {
                    ctx.state = new CraftDockingStateTransfer(ctx.source, ctx.target, ctx.regionSet, ctx.cellMap);
                    ctx.state.Capture();
                    ApplyMove(ctx);
                }
                if (finalizer != null)
                {
                    finalizer.Apply();
                    finalizerApplied = true;
                    finalizer.Verify();
                }
                // 提交记录（提交前再做一次落位核对）。
                foreach (MoveContext ctx in contexts) ctx.state.Verify();
                var appliedRecords = new List<(CraftRecord craft, int mapId, int ox, int oz, int yaw, bool isBase)>();
                foreach (MoveContext ctx in contexts)
                {
                    appliedRecords.Add((ctx.craft, ctx.craft.mapId, ctx.craft.originX, ctx.craft.originZ,
                        ctx.craft.yawSteps, ctx.craft.isBaseCraft));
                    ctx.craft.mapId = ctx.target.uniqueID;
                    ctx.craft.originX = ctx.spec.targetOriginX;
                    ctx.craft.originZ = ctx.spec.targetOriginZ;
                    ctx.craft.yawSteps = CraftMigrationCore.NormalizeYaw(ctx.spec.targetYawSteps);
                    int baseId = ctx.spec.baseCraftId >= 0 ? ctx.spec.baseCraftId : ctx.spec.craftId;
                    ctx.craft.isBaseCraft = ctx.craft.craftId == baseId;
                }
                // 实体身份随图走（最佳努力，失败只记 note，不回滚地图迁移）。
                foreach (MoveContext ctx in contexts)
                {
                    string note = "";
                    try
                    {
                        bool claimOwner = ctx.spec.baseCraftId == ctx.craft.craftId || ctx.spec.baseCraftId < 0;
                        CraftSpaceIdentity.RebindForMapMove(ctx.craft, ctx.source.uniqueID, ctx.target, claimOwner, ctx.spec.ownsTargetMap,
                            ctx.anchorCraft, ctx.anchorMap, out note);
                    }
                    catch (Exception e)
                    {
                        note = "实体重绑异常：" + e.Message;
                    }
                    ctx.entityNote = note;
                }
                foreach (string key in keys) ledger.Complete(key);

                // 4) 清理搬空的独立源图（保留主图/站图/他船仍在用的图）。
                var targetIds = new HashSet<int>(contexts.Select(c => c.target.uniqueID));
                foreach (MoveContext ctx in contexts)
                {
                    if (ctx.spec.keepSourceMap) continue;
                    int sourceId = ctx.source.uniqueID;
                    if (targetIds.Contains(sourceId)) continue; // 该图被别的参与方当目标用
                    bool destroyed = false;
                    if (IsIndependentCraftMap(ctx.source) && IsMapEmpty(ctx.source))
                        destroyed = DestroyTrackedMap(ctx.source);
                    var outcome = BuildOutcome(ctx);
                    outcome.sourceMapDestroyed = destroyed;
                    outcome.note = ctx.entityNote;
                    result.outcomes.Add(outcome);
                }
                // 保留下来的源图也补 outcome（保持与 specs 一一对应）。
                foreach (MoveContext ctx in contexts)
                {
                    if (result.outcomes.Any(o => o.craftId == ctx.craft.craftId)) continue;
                    var outcome = BuildOutcome(ctx);
                    outcome.note = ctx.entityNote;
                    result.outcomes.Add(outcome);
                }
                result.status = CraftMoveBatchStatus.Completed;
                result.message = "迁移完成：" + string.Join("；", result.outcomes.Select(o =>
                    $"{o.craftId}: {o.sourceMapId}→{o.targetMapId} {o.cellCount}格/{o.thingCount}件" +
                    (string.IsNullOrEmpty(o.note) ? "" : $"（{o.note}）")));
                return result;
            }
            catch (Exception error)
            {
                bool recovered = true;
                string recoveryError = "";
                // 逆序回滚已应用的部分；每步独立 try，尽量全部恢复并汇总。
                if (finalizerApplied || finalizer != null)
                {
                    try { finalizer?.Rollback(); }
                    catch (Exception e) { recovered = false; recoveryError += " finalizer: " + e.Message; }
                }
                for (int i = contexts.Count - 1; i >= 0; i--)
                {
                    try { RollbackMove(contexts[i]); }
                    catch (Exception e) { recovered = false; recoveryError += $" craft {contexts[i].craft.craftId}: " + e.Message; }
                }
                if (recovered)
                {
                    foreach (string key in keys) ledger.Cancel(key);
                    result.status = CraftMoveBatchStatus.FailedRecovered;
                    result.message = "迁移失败，已整体恢复原状：" + error.Message;
                }
                else
                {
                    foreach (string key in keys) ledger.Block(key);
                    result.status = CraftMoveBatchStatus.FailedUnrecovered;
                    result.message = "迁移失败且回滚不完整，需要人工恢复：" + error.Message + "；" + recoveryError;
                }
                return result;
            }
        }

        private static CraftMoveBatchResult Reject(CraftMoveBatchResult result, string message)
        {
            result.status = CraftMoveBatchStatus.Rejected;
            result.message = message;
            return result;
        }

        private static string OpKey(string operationId, int craftId) => "pf-craft-move:" + operationId + ":" + craftId;

        /// <summary>迁移操作 ID 的幂等键（供离坞/对接等调用方在事务外只读核对“已完成”状态；格式与内部台账一致）。</summary>
        public static string MoveOperationKey(string operationId, int craftId) => OpKey(operationId, craftId);

        private static CraftMigrationFailure Fail(CraftMigrationFailureCode code, string message, string thingId = "")
            => new() { code = code, message = message, thingId = thingId };

        // ── 预检 ────────────────────────────────────────────────────────────

        private sealed class MoveContext
        {
            public CraftMoveSpec spec = null!;
            public CraftRecord craft = null!;
            public Map source = null!;
            public Map target = null!;
            public MapComponent_CraftOwnership sourceComp = null!;
            public MapComponent_CraftOwnership targetComp = null!;
            public CraftMigrationPlan plan = null!;
            public int oldMapId, oldOriginX, oldOriginZ, oldYawSteps;
            public bool oldIsBase;
            public bool temporaryBase;
            public Map? temporaryBaseMap;
            public int temporaryBaseOldMapId;
            public bool temporaryBaseOldIsBase;
            public CraftRecord? anchorCraft;
            public Map? anchorMap;
            public HashSet<IntVec3> regionSet = new();
            public Dictionary<IntVec3, IntVec3> cellMap = new();
            public Dictionary<IntVec3, TerrainDef> sourceTerrainBefore = new();
            public Dictionary<IntVec3, RoofDef?> sourceRoofBefore = new();
            public Dictionary<IntVec3, TerrainDef> targetTerrainBefore = new();
            public Dictionary<IntVec3, RoofDef?> targetRoofBefore = new();
            public List<ThingSnap> things = new();
            public CraftDockingStateTransfer state = null!;
            public bool applied;
            public bool sourceOwnershipRemoved;
            public string entityNote = "";
        }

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

        private static void Prepare(MoveContext ctx, CraftRecord craft, Map source, Map target, bool newTargetMap,
            CraftRecord? baseCraft)
        {
            ctx.craft = craft;
            ctx.source = source;
            ctx.target = target;
            ctx.oldMapId = craft.mapId;
            ctx.oldOriginX = craft.originX;
            ctx.oldOriginZ = craft.originZ;
            ctx.oldYawSteps = craft.yawSteps;
            ctx.oldIsBase = craft.isBaseCraft;

            ctx.sourceComp = source.GetComponent<MapComponent_CraftOwnership>();
            if (ctx.sourceComp == null) ctx.sourceComp = CraftOwnershipService.GetOrAdd(source);
            if (ctx.sourceComp == null) throw new InvalidOperationException("源图没有舰船归属组件。");

            // 目标图归属组件：新图手工挂载（不触发读档式全图扫描，避免把生成的地形整片算成甲板）；
            // 已存在的图走 GetOrAdd，并尽量让本来就属于该图的船做基准船籍。
            if (newTargetMap)
            {
                ctx.targetComp = target.GetComponent<MapComponent_CraftOwnership>();
                if (ctx.targetComp == null)
                {
                    ctx.targetComp = new MapComponent_CraftOwnership(target);
                    target.components.Add(ctx.targetComp);
                }
            }
            else
            {
                ctx.targetComp = target.GetComponent<MapComponent_CraftOwnership>();
                if (ctx.targetComp == null)
                {
                    CraftRecord? baseCandidate = baseCraft ?? (craft.mapId == target.uniqueID ? craft : null);
                    if (baseCandidate != null && CraftRegistry.Instance?.GetBaseCraft(target) == null)
                        baseCandidate.isBaseCraft = true;
                    ctx.targetComp = CraftOwnershipService.GetOrAdd(target);
                }
                else ctx.targetComp.EnsureInitialized();
                if (ctx.targetComp == null) throw new InvalidOperationException("目标图不是受管太空/站内地图，无法初始化归属组件。");
            }

            // 新图/无基准图的既有图：把目标图的基准船籍临时指向 spec.baseCraftId，保证读档扫描不会造出空壳“航天器”。
            if (newTargetMap)
            {
                int baseId = ctx.spec.baseCraftId >= 0 ? ctx.spec.baseCraftId : craft.craftId;
                CraftRecord? baseRecord = CraftRegistry.Instance?.Get(baseId) ?? craft;
                if (baseRecord != null && baseRecord.mapId != target.uniqueID)
                {
                    ctx.temporaryBase = true;
                    ctx.temporaryBaseMap = target;
                    ctx.temporaryBaseOldMapId = baseRecord.mapId;
                    ctx.temporaryBaseOldIsBase = baseRecord.isBaseCraft;
                    baseRecord.mapId = target.uniqueID;
                    baseRecord.isBaseCraft = true;
                }
            }

            // 待完工甲板订单：目标船离开会让订单指向错误的地图/归属，直接拒绝（先取消或完工）。
            foreach (PendingDeckOrder pending in ctx.sourceComp.PendingOrders)
            {
                if (pending != null && pending.craftId == craft.craftId)
                {
                    ctx.plan = new CraftMigrationPlan
                    {
                        failures =
                        {
                            Fail(CraftMigrationFailureCode.InvalidRequest,
                                $"船 {craft.name} 在源图上仍有待完工的甲板订单（格 {pending.cell}），请先取消蓝图或完成施工。")
                        }
                    };
                    RestoreTemporaryBase(ctx);
                    return;
                }
            }

            IntVec3[] owned = ctx.sourceComp.GetCells(craft.craftId);
            if (owned.Length == 0)
            {
                ctx.plan = new CraftMigrationPlan
                {
                    failures = { Fail(CraftMigrationFailureCode.InvalidRequest, $"船 {craft.name} 在源图上没有已归属甲板格，无法按位置迁移。") }
                };
                RestoreTemporaryBase(ctx);
                return;
            }
            foreach (IntVec3 c in owned)
            {
                ctx.regionSet.Add(c);
                ctx.cellMap[c] = IntVec3.Invalid;
            }

            var sourceT = new CraftGridTransform(craft.originX, craft.originZ, craft.yawSteps);
            var targetT = new CraftGridTransform(ctx.spec.targetOriginX, ctx.spec.targetOriginZ, ctx.spec.targetYawSteps);

            var request = new CraftMigrationPlanRequest
            {
                operationId = "craft-move-" + craft.craftId,
                craftId = craft.craftId,
                sourceMapId = source.uniqueID,
                targetMapId = target.uniqueID,
                sourceMapWidth = source.Size.x,
                sourceMapHeight = source.Size.z,
                targetMapWidth = target.Size.x,
                targetMapHeight = target.Size.z,
                source = sourceT,
                target = targetT
            };
            foreach (IntVec3 c in owned) request.sourceCells.Add(new DockCell(c.x, c.z));

            // 目标不可覆盖格：已归属（任何船/站）、有 Thing、有屋顶、非太空地形。
            foreach (IntVec3 c in EnumerateBlockedCells(target, ctx.targetComp, newTargetMap))
                request.targetBlockedCells.Add(new DockCell(c.x, c.z));

            // 源图上与甲板格相交的 Thing：整只检查占地；部分在甲板外 => 纯核报 CrossBoundaryThing。
            foreach (Thing thing in source.listerThings.AllThings)
            {
                if (thing == null || thing.Destroyed || !thing.Spawned || thing.Map != source) continue;
                if (thing.def.category == ThingCategory.Mote || thing.def.category == ThingCategory.Projectile) continue;
                CellRect rect = thing.OccupiedRect();
                bool intersects = false;
                foreach (IntVec3 c in rect.Cells)
                {
                    if (ctx.regionSet.Contains(c)) { intersects = true; break; }
                }
                if (!intersects) continue;
                var input = new CraftMigrationThingInput
                {
                    thingId = thing.ThingID,
                    position = new DockCell(thing.Position.x, thing.Position.z),
                    rotation = thing.Rotation.AsInt
                };
                foreach (IntVec3 c in rect.Cells) input.footprint.Add(new DockCell(c.x, c.z));
                string? veto = CraftMigrationRules.ValidateThing(thing, source);
                if (!string.IsNullOrEmpty(veto))
                {
                    input.migratable = false;
                    input.rejectReason = veto;
                }
                request.things.Add(input);
            }

            // 预检：不支持的区划类型 / 目标图缺少对应区域 → 明确拒绝（可安全中止）。
            var unsupported = new List<CraftMigrationFailure>();
            var targetAreaTypes = new HashSet<Type>(target.areaManager.AllAreas.Select(a => a.GetType()));
            var targetZones = target.zoneManager.AllZones;
            foreach (Zone zone in source.zoneManager.AllZones)
            {
                List<IntVec3> cells = zone.Cells.Where(ctx.regionSet.Contains).ToList();
                if (cells.Count == 0) continue;
                if (zone is Zone_Stockpile || zone is Zone_Growing) continue;
                unsupported.Add(Fail(CraftMigrationFailureCode.UnsupportedZone,
                    $"船 {craft.name} 上有不支持的区划类型 {zone.GetType().FullName}（格 {cells[0]}），无法安全迁移，已中止。"));
            }
            foreach (Area area in source.areaManager.AllAreas)
            {
                bool hasCells = area.ActiveCells.Any(ctx.regionSet.Contains);
                if (!hasCells) continue;
                if (area is Area_Allowed) continue;
                if (!targetAreaTypes.Contains(area.GetType()))
                    unsupported.Add(Fail(CraftMigrationFailureCode.UnsupportedZone,
                        $"目标图缺少与源图 {area.GetType().FullName} 同类型的区域，无法安全迁移，已中止。"));
            }
            request.preflightFailures.AddRange(unsupported);

            ctx.plan = CraftMigrationCore.Plan(request);
            if (!ctx.plan.Success)
            {
                RestoreTemporaryBase(ctx);
                return;
            }

            // 把纯核映射落到实际 IntVec3（后续快照与执行都用这份，保证与规划一致）。
            foreach (CraftMigrationCell cell in ctx.plan.cells)
            {
                var src = new IntVec3(cell.source.x, 0, cell.source.z);
                var dst = new IntVec3(cell.target.x, 0, cell.target.z);
                ctx.cellMap[src] = dst;
            }
            foreach (CraftMigrationThing tm in ctx.plan.things)
            {
                if (!ctx.cellMap.TryGetValue(new IntVec3(tm.sourcePosition.x, 0, tm.sourcePosition.z), out IntVec3 tgt))
                    continue; // 纯核保证不会发生；保守跳过
                // 一个源格只允许映射到一个目标格；锚点映射必须与纯核一致。
                if (tgt.x != tm.targetPosition.x || tgt.z != tm.targetPosition.z)
                    throw new InvalidOperationException($"Thing {tm.thingId} 锚点映射不一致。");
            }
            BuildThingSnapshots(ctx);
        }

        private static void RestoreTemporaryBase(MoveContext ctx)
        {
            if (!ctx.temporaryBase) return;
            int baseId = ctx.spec.baseCraftId >= 0 ? ctx.spec.baseCraftId : ctx.craft.craftId;
            CraftRecord? baseRecord = CraftRegistry.Instance?.Get(baseId) ?? ctx.craft;
            if (baseRecord != null)
            {
                baseRecord.mapId = ctx.temporaryBaseOldMapId;
                baseRecord.isBaseCraft = ctx.temporaryBaseOldIsBase;
            }
            ctx.temporaryBase = false;
        }

        private static IEnumerable<IntVec3> EnumerateBlockedCells(Map map, MapComponent_CraftOwnership comp, bool newEmptyMap)
        {
            int sx = map.Size.x, sz = map.Size.z;
            for (int z = 0; z < sz; z++)
            {
                for (int x = 0; x < sx; x++)
                {
                    var c = new IntVec3(x, 0, z);
                    bool blocked = false;
                    if (comp.GetOwnerCraftId(c) > 0) blocked = true;
                    else if (map.roofGrid.RoofAt(c) != null) blocked = true;
                    else if (!newEmptyMap)
                    {
                        TerrainDef terrain = map.terrainGrid.TerrainAt(c);
                        if (!SpaceTerrainUtility.IsSpaceFloor(terrain)) blocked = true;
                    }
                    if (blocked) yield return c;
                }
            }
            foreach (Thing t in map.listerThings.AllThings)
            {
                if (t == null || t.Destroyed || !t.Spawned || t.Map != map) continue;
                if (t.def.category == ThingCategory.Mote || t.def.category == ThingCategory.Projectile) continue;
                foreach (IntVec3 c in t.OccupiedRect().Cells) yield return c;
            }
        }

        /// <summary>只读收集目标图“不可覆盖格”（归属/屋顶/非太空地形/Thing 占格）；供对接规划与预检共用。</summary>
        public static List<DockCell> CollectBlockedCells(Map map, MapComponent_CraftOwnership comp, bool newEmptyMap)
        {
            var list = new List<DockCell>();
            if (map == null || comp == null) return list;
            foreach (IntVec3 c in EnumerateBlockedCells(map, comp, newEmptyMap)) list.Add(new DockCell(c.x, c.z));
            return list;
        }

        private static void BuildThingSnapshots(MoveContext ctx)
        {
            var byId = new Dictionary<string, Thing>(StringComparer.Ordinal);
            foreach (Thing t in ctx.source.listerThings.AllThings)
                if (t != null && !t.Destroyed && t.Spawned && t.Map == ctx.source) byId[t.ThingID] = t;

            foreach (CraftMigrationThing tm in ctx.plan.things)
            {
                if (!byId.TryGetValue(tm.thingId, out Thing? thing))
                    throw new InvalidOperationException($"预检后 Thing {tm.thingId} 已不在源图上，请重试。");
                var snap = new ThingSnap
                {
                    thing = thing,
                    source = new IntVec3(tm.sourcePosition.x, 0, tm.sourcePosition.z),
                    target = new IntVec3(tm.targetPosition.x, 0, tm.targetPosition.z),
                    sourceRotation = new Rot4(tm.sourceRotation),
                    targetRotation = new Rot4(tm.targetRotation),
                    hitPoints = thing.def.useHitPoints ? thing.HitPoints : 0,
                    drafted = thing is Pawn p && p.drafter != null && p.drafter.Drafted
                };
                foreach (DockCell tc in tm.targetFootprint) snap.targetFootprint.Add(new IntVec3(tc.x, 0, tc.z));
                ctx.things.Add(snap);
            }
            // 建筑先落、散落物次之、Pawn 最后（床先于睡在上面的人）；同类按源坐标/ID 稳定排序。
            ctx.things.Sort((a, b) =>
            {
                int c = TransferOrder(a.thing).CompareTo(TransferOrder(b.thing));
                if (c != 0) return c;
                int z = a.source.z.CompareTo(b.source.z);
                if (z != 0) return z;
                int x = a.source.x.CompareTo(b.source.x);
                return x != 0 ? x : a.thing.thingIDNumber.CompareTo(b.thing.thingIDNumber);
            });
        }

        private static int TransferOrder(Thing thing) => thing is Pawn ? 2 : thing.def.category == ThingCategory.Building ? 0 : 1;

        // ── 执行 ────────────────────────────────────────────────────────────

        private static void ApplyMove(MoveContext ctx)
        {
            Map source = ctx.source, target = ctx.target;
            var sourceRoofs = new Dictionary<IntVec3, RoofDef>();
            var sourceTerrains = new Dictionary<IntVec3, TerrainDef>();
            foreach (var kv in ctx.cellMap)
            {
                sourceTerrains[kv.Key] = source.terrainGrid.TerrainAt(kv.Key);
                RoofDef? roof = source.roofGrid.RoofAt(kv.Key);
                if (roof != null) sourceRoofs[kv.Key] = roof;
                ctx.sourceTerrainBefore[kv.Key] = sourceTerrains[kv.Key];
                ctx.sourceRoofBefore[kv.Key] = roof;
                ctx.targetTerrainBefore[kv.Value] = target.terrainGrid.TerrainAt(kv.Value);
                ctx.targetRoofBefore[kv.Value] = target.roofGrid.RoofAt(kv.Value);
            }

            // 1) 先摘源图屋顶，避免建筑/墙体消失时塌方。
            foreach (var kv in ctx.cellMap)
                if (source.roofGrid.RoofAt(kv.Key) != null) source.roofGrid.SetRoof(kv.Key, null);

            // 2) 目标格地形 = 源格地形；地形回调可能改变目标（原版事件），落位前复查。
            foreach (var kv in ctx.cellMap)
                target.terrainGrid.SetTerrain(kv.Value, sourceTerrains[kv.Key]);
            foreach (var kv in ctx.cellMap)
            {
                if (kv.Value.GetThingList(target).Count != 0 || target.roofGrid.RoofAt(kv.Value) != null)
                    throw new InvalidOperationException($"目标格 {kv.Value} 在迁移过程中被其他内容占用。");
            }

            // 3) 目标格归属本船（会从地形回调临时记到基准船名下改回来）。
            foreach (var kv in ctx.cellMap)
                ctx.targetComp.AssignCell(ctx.craft.craftId, kv.Value);

            // 4) 移动 Thing 实例（保持同一对象/身份，不复制）。
            foreach (ThingSnap snap in ctx.things)
            {
                Thing thing = snap.thing;
                snap.moved = true;
                thing.DeSpawn(DestroyMode.Vanish);
                Thing spawned = GenSpawn.Spawn(thing, snap.target, target, snap.targetRotation, WipeMode.Vanish, false);
                if (!ReferenceEquals(spawned, thing) || !thing.Spawned || thing.Map != target || thing.Position != snap.target)
                    throw new InvalidOperationException($"Thing {thing.ThingID} 未保持身份/落点。");
                thing.Rotation = snap.targetRotation;
                if (thing.def.useHitPoints) thing.HitPoints = snap.hitPoints;
                if (thing is Pawn pawn && pawn.drafter != null) pawn.drafter.Drafted = snap.drafted;
                if (!CraftMigrationCore.FootprintMatches(
                        snap.targetFootprint.Select(c => new DockCell(c.x, c.z)),
                        thing.OccupiedRect().Cells.Select(c => new DockCell(c.x, c.z))))
                    throw new InvalidOperationException($"Thing {thing.ThingID} 落位后的占地与旋转映射期望不一致。");
            }

            // 5) 目标格屋顶跟随（源图无屋顶则目标为空）。
            foreach (var kv in ctx.cellMap)
            {
                if (sourceRoofs.TryGetValue(kv.Key, out RoofDef? roof)) target.roofGrid.SetRoof(kv.Value, roof);
            }

            // 6) 区域/区划/床归属/活动区域限制。
            ctx.state.Apply();

            // 7) 源图：移除本船归属格 + 地形还原成太空（站图/共享图留出空位，独立图搬空后可清理）。
            TerrainDef space = SpaceTerrain(ctx.source);
            foreach (var kv in ctx.cellMap)
            {
                if (ctx.sourceComp.GetOwnerCraftId(kv.Key) == ctx.craft.craftId) ctx.sourceComp.RemoveCell(kv.Key);
                source.terrainGrid.SetTerrain(kv.Key, space);
                // 若环境没有 "Space" 地形而退回甲板类地形，地形回调可能把空格记给基准船；这里强制清掉归属。
                if (ctx.sourceComp.GetOwnerCraftId(kv.Key) > 0) ctx.sourceComp.RemoveCell(kv.Key);
            }
            ctx.sourceOwnershipRemoved = true;
            ctx.applied = true;
        }

        private static TerrainDef SpaceTerrain(Map map)
        {
            TerrainDef? space = DefDatabase<TerrainDef>.GetNamedSilentFail("Space");
            if (space != null) return space;
            // 没有“Space”地形的环境（理论上只有装了奥德赛/太空图才会走迁移）：退回地图默认底地形。
            TerrainDef? fallback = map.generatorDef?.defaultUnderGridTerrain ?? map.terrainGrid.TerrainAt(IntVec3.Zero);
            if (fallback == null) throw new InvalidOperationException("找不到可还原的空地地形（Space / defaultUnderGridTerrain）。");
            return fallback;
        }

        // ── 回滚 ────────────────────────────────────────────────────────────

        private static void RollbackMove(MoveContext ctx)
        {
            Map source = ctx.source, target = ctx.target;
            // 1) Thing 逆序放回源格（保持同一对象、原位置/朝向/HP/征召）。
            for (int i = ctx.things.Count - 1; i >= 0; i--)
            {
                ThingSnap snap = ctx.things[i];
                if (!snap.moved) continue;
                Thing thing = snap.thing;
                if (thing.Destroyed)
                    throw new InvalidOperationException($"Thing {thing.ThingID} 已销毁，无法回滚。");
                if (thing.Spawned && thing.Map == target) thing.DeSpawn(DestroyMode.Vanish);
                if (!thing.Spawned)
                    GenSpawn.Spawn(thing, snap.source, source, snap.sourceRotation, WipeMode.Vanish, false);
                thing.Rotation = snap.sourceRotation;
                if (thing.def.useHitPoints) thing.HitPoints = snap.hitPoints;
                if (thing is Pawn pawn && pawn.drafter != null) pawn.drafter.Drafted = snap.drafted;
                if (!thing.Spawned || thing.Map != source || thing.Position != snap.source)
                    throw new InvalidOperationException($"Thing {thing.ThingID} 未回到源格 {snap.source}。");
                snap.moved = false;
            }
            // 2) 区域/区划/床归属恢复到源图。
            ctx.state?.Rollback();
            // 3) 目标格残留清理（屋顶/地形/归属）；新图直接销毁，不在此处恢复。
            if (!ctx.spec.ownsTargetMap)
            {
                foreach (var kv in ctx.cellMap)
                {
                    if (ctx.targetComp.GetOwnerCraftId(kv.Value) == ctx.craft.craftId) ctx.targetComp.RemoveCell(kv.Value);
                }
            }
            foreach (var kv in ctx.cellMap)
            {
                try
                {
                    // 先清目标格归属（含地形回调临时记到基准船名下的），再还原地形，避免还原回调二次占用。
                    if (ctx.targetComp != null && ctx.targetComp.GetOwnerCraftId(kv.Value) > 0)
                        ctx.targetComp.RemoveCell(kv.Value);
                    target.roofGrid.SetRoof(kv.Value, null);
                    if (ctx.targetTerrainBefore.TryGetValue(kv.Value, out TerrainDef? before))
                        target.terrainGrid.SetTerrain(kv.Value, before);
                }
                catch { /* 新图即将销毁；旧图下面继续核对 */ }
            }
            // 4) 源图地形/屋顶/归属恢复。
            foreach (var kv in ctx.cellMap)
            {
                TerrainDef srcTerrain = ctx.sourceTerrainBefore.TryGetValue(kv.Key, out TerrainDef? t)
                    ? t : (DefDatabase<TerrainDef>.GetNamedSilentFail("Space") ?? source.terrainGrid.TerrainAt(kv.Key));
                source.terrainGrid.SetTerrain(kv.Key, srcTerrain);
                if (ctx.sourceRoofBefore.TryGetValue(kv.Key, out RoofDef? sroof) && sroof != null)
                    source.roofGrid.SetRoof(kv.Key, sroof);
                if (ctx.sourceComp.GetOwnerCraftId(kv.Key) != ctx.craft.craftId)
                    ctx.sourceComp.AssignCell(ctx.craft.craftId, kv.Key);
            }
            // 5) 记录恢复。
            ctx.craft.mapId = ctx.oldMapId;
            ctx.craft.originX = ctx.oldOriginX;
            ctx.craft.originZ = ctx.oldOriginZ;
            ctx.craft.yawSteps = ctx.oldYawSteps;
            ctx.craft.isBaseCraft = ctx.oldIsBase;
            // 6) 新图回滚：销毁本次创建的图（其中 Thing 已移回源图）。
            if (ctx.spec.ownsTargetMap)
            {
                if (ctx.targetComp != null) { try { ctx.targetComp.RemoveCraftCells(ctx.craft.craftId); } catch { } }
                DestroyTrackedMap(ctx.target);
            }
            RestoreTemporaryBase(ctx);
            ctx.applied = false;
        }

        private static CraftMoveOutcome BuildOutcome(MoveContext ctx) => new()
        {
            craftId = ctx.craft.craftId,
            sourceMapId = ctx.source.uniqueID,
            targetMapId = ctx.target.uniqueID,
            oldOriginX = ctx.oldOriginX, oldOriginZ = ctx.oldOriginZ, oldYawSteps = ctx.oldYawSteps,
            newOriginX = ctx.spec.targetOriginX, newOriginZ = ctx.spec.targetOriginZ,
            newYawSteps = CraftMigrationCore.NormalizeYaw(ctx.spec.targetYawSteps),
            cellCount = ctx.plan.cells.Count,
            thingCount = ctx.plan.things.Count
        };

        // ── 新地图 / 清理 ────────────────────────────────────────────────────

        /// <summary>
        /// 创建一张独立的航天器图（SpacecraftMapParent，非站图/非口袋站）。尺寸由调用方按实际甲板范围算出。
        /// 仅可在游戏线程调用；失败返回 null 并记录原因。
        /// </summary>
        public static Map? CreateIndependentMap(int width, int height, string spacecraftTag)
            => CreateIndependentMap(width, height, spacecraftTag, null);

        /// <summary>创建独立航天器图；generatorDefName 为空时保持旧默认（PF_SpacePocket → PF_RocketCabinPocket）。</summary>
        public static Map? CreateIndependentMap(int width, int height, string spacecraftTag, string? generatorDefName)
        {
            if (Current.Game == null) return null;
            if (width <= 0 || height <= 0) return null;
            Map? anchor = SpaceMapGenerator.GetAnchorMap();
            if (anchor == null) anchor = Current.Game.CurrentMap;
            if (anchor == null && Find.Maps != null && Find.Maps.Count > 0) anchor = Find.Maps[0];
            if (anchor == null)
            {
                Log.Warning("[PFL Ships] 无法创建独立航天器图：缺少锚点地图。");
                return null;
            }
            string generator;
            if (!string.IsNullOrWhiteSpace(generatorDefName))
            {
                if (DefDatabase<MapGeneratorDef>.GetNamedSilentFail(generatorDefName) == null)
                {
                    Log.Warning("[PFL Ships] 独立地图生成器不存在：" + generatorDefName);
                    return null;
                }
                generator = generatorDefName;
            }
            else
            {
                generator = DefDatabase<MapGeneratorDef>.GetNamedSilentFail("PF_SpacePocket") != null
                    ? "PF_SpacePocket" : "PF_RocketCabinPocket";
            }
            Map? map = SpaceMapGenerator.GenerateSpacecraftMap(width, height, anchor, spacecraftTag, generator);
            return map;
        }

        /// <summary>独立航天器图 = 本系统迁移流程创建并打标的 SpacecraftMapParent；站图/口袋图/地面总装图永不自动删除。</summary>
        public static bool IsIndependentCraftMap(Map? map)
        {
            if (map?.Parent is not SpacecraftMapParent spacecraft) return false;
            string id = spacecraft.spacecraftId ?? "";
            return id.StartsWith(IndependentMapTagPrefix, StringComparison.Ordinal) ||
                   id.StartsWith(JointMapTagPrefix, StringComparison.Ordinal);
        }

        /// <summary>图上是否已没有需要保留的内容（持久 Thing / 任何船的归属格 / 屋顶）。只读。</summary>
        public static bool IsMapEmpty(Map? map)
        {
            if (map == null) return false;
            try
            {
                foreach (Thing t in map.listerThings.AllThings)
                {
                    if (t == null || t.Destroyed) continue;
                    if (t.def.category == ThingCategory.Mote || t.def.category == ThingCategory.Projectile) continue;
                    return false;
                }
                var comp = map.GetComponent<MapComponent_CraftOwnership>();
                var registry = CraftRegistry.Instance;
                if (comp != null && registry != null)
                {
                    foreach (CraftRecord c in registry.Crafts)
                        if (c != null && comp.CountOf(c.craftId) > 0) return false;
                }
                for (int z = 0; z < map.Size.z; z++)
                    for (int x = 0; x < map.Size.x; x++)
                        if (map.roofGrid.RoofAt(new IntVec3(x, 0, z)) != null) return false;
                return true;
            }
            catch
            {
                return false; // 读不准就不删，宁可留下空图也不丢数据。
            }
        }

        /// <summary>销毁一张独立航天器图并从 SpaceGameComp 注销；返回是否成功。</summary>
        public static bool DestroyTrackedMap(Map? map)
        {
            if (map == null) return false;
            try
            {
                SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                sg?.UnregisterMapComponent(map.uniqueID);
                SpaceMapComp? mapComp = map.GetComponent<SpaceMapComp>();
                if (mapComp != null) mapComp.ownerEntityId = -1;
                var parent = map.Parent;
                Current.Game?.DeinitAndRemoveMap(map, false);
                if (parent is SpacecraftMapParent sc && !sc.Destroyed) sc.Destroy();
                return true;
            }
            catch (Exception e)
            {
                Log.Warning("[PFL Ships] 清理搬空源图失败：" + e.Message);
                return false;
            }
        }
    }

    /// <summary>
    /// 随船迁移的地图状态：区域（活动区/允许区）、区划（储存/种植）、床归属、Pawn 活动区域限制。
    /// 只处理“落在本船归属甲板格内”的格；站体/其他船的区域与区划格原样留在源图。
    /// 不支持的区划类型由 CraftMapMigration 预检提前拒绝；此处再抛一次作为最后防线（会被整体回滚）。
    /// </summary>
    public sealed class CraftDockingStateTransfer : IShipSurfaceTransferParticipant
    {
        private readonly Map source;
        private readonly Map target;
        private readonly HashSet<IntVec3> region;
        private readonly IReadOnlyDictionary<IntVec3, IntVec3> cellMap;
        private readonly List<(Area area, List<IntVec3> cells)> sourceAreas = new();
        private readonly List<(Zone zone, List<IntVec3> cells)> sourceZones = new();
        private readonly Dictionary<Area, Area> areaMap = new();
        private readonly List<Area> createdAreas = new();
        private readonly List<Zone> createdZones = new();
        private readonly List<(Area area, IntVec3 cell, bool before)> modifiedAreas = new();
        private readonly Dictionary<Pawn, Area?> restrictions = new();
        private readonly Dictionary<Building_Bed, List<Pawn>> bedOwners = new();
        private readonly HashSet<Pawn> movedPawns = new();
        private bool captured;

        public CraftDockingStateTransfer(Map source, Map target, HashSet<IntVec3> region,
            IReadOnlyDictionary<IntVec3, IntVec3> cellMap)
        {
            this.source = source;
            this.target = target;
            this.region = region;
            this.cellMap = cellMap;
        }

        public void Capture()
        {
            if (captured) return;
            captured = true;
            foreach (Area area in source.areaManager.AllAreas)
            {
                List<IntVec3> cells = area.ActiveCells.Where(c => region.Contains(c) && cellMap.ContainsKey(c)).ToList();
                if (cells.Count > 0) sourceAreas.Add((area, cells));
            }
            foreach (Zone zone in source.zoneManager.AllZones)
            {
                List<IntVec3> cells = zone.Cells.Where(c => region.Contains(c) && cellMap.ContainsKey(c)).ToList();
                if (cells.Count == 0) continue;
                if (zone is not Zone_Stockpile && zone is not Zone_Growing)
                    throw new InvalidOperationException("不支持的随船区划类型：" + zone.GetType().FullName);
                sourceZones.Add((zone, cells));
            }
            foreach (Pawn pawn in source.mapPawns.AllPawnsSpawned)
            {
                if (pawn == null || pawn.Dead || !pawn.Spawned || pawn.Map != source) continue;
                if (!region.Contains(pawn.Position)) continue;
                movedPawns.Add(pawn);
                if (pawn.playerSettings != null) restrictions[pawn] = pawn.playerSettings.AreaRestrictionInPawnCurrentMap;
            }
            // 随船 Pawn 指向的允许区即使没有格子落在船上，也要在目标图建一个同名空区，避免限制丢失。
            foreach (Area? area in restrictions.Values)
                if (area is Area_Allowed allowed && !sourceAreas.Any(e => ReferenceEquals(e.area, area)))
                    sourceAreas.Add((allowed, new List<IntVec3>()));
            foreach (Thing thing in source.listerThings.AllThings)
            {
                if (thing is Building_Bed bed && !bed.Destroyed && bed.Spawned && bed.Map == source &&
                    region.Contains(bed.Position))
                    bedOwners[bed] = bed.OwnersForReading.ToList();
            }
        }

        public void Apply()
        {
            foreach (var entry in sourceAreas)
            {
                Area destination;
                if (entry.area is Area_Allowed allowed)
                {
                    if (!target.areaManager.TryMakeNewAllowed(out Area_Allowed copy))
                        throw new InvalidOperationException("目标图允许区数量已达上限。");
                    copy.SetLabel(allowed.Label);
                    copy.SetColor(allowed.Color);
                    createdAreas.Add(copy);
                    destination = copy;
                }
                else
                {
                    Area? found = target.areaManager.AllAreas.FirstOrDefault(a => a.GetType() == entry.area.GetType());
                    if (found == null) throw new InvalidOperationException("目标图缺少同类型区域：" + entry.area.GetType().FullName);
                    destination = found;
                }
                areaMap[entry.area] = destination;
                foreach (IntVec3 cell in entry.cells)
                {
                    if (!cellMap.TryGetValue(cell, out IntVec3 to)) continue;
                    modifiedAreas.Add((destination, to, destination[to]));
                    destination[to] = true;
                }
            }
            foreach (var entry in sourceZones)
            {
                Zone copy;
                if (entry.zone is Zone_Stockpile stock)
                {
                    var created = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, target.zoneManager);
                    created.settings.CopyFrom(stock.settings);
                    copy = created;
                }
                else
                {
                    var created = new Zone_Growing(target.zoneManager);
                    created.SetPlantDefToGrow(((Zone_Growing)entry.zone).GetPlantDefToGrow());
                    copy = created;
                }
                copy.RenamableLabel = entry.zone.label;
                createdZones.Add(copy);
                target.zoneManager.RegisterZone(copy);
                foreach (IntVec3 cell in entry.cells)
                    if (cellMap.TryGetValue(cell, out IntVec3 to)) copy.AddCell(to);
            }
            foreach (var entry in restrictions)
            {
                if (!movedPawns.Contains(entry.Key) || entry.Key.playerSettings == null) continue;
                entry.Key.playerSettings.AreaRestrictionInPawnCurrentMap =
                    entry.Value != null && areaMap.TryGetValue(entry.Value, out Area? area) ? area : null;
            }
            foreach (var entry in bedOwners)
            {
                Building_Bed bed = entry.Key;
                CompAssignableToPawn_Bed? comp = bed.GetComp<CompAssignableToPawn_Bed>();
                if (comp == null) continue;
                foreach (Pawn pawn in entry.Value)
                {
                    if (pawn == null) continue;
                    if (movedPawns.Contains(pawn))
                    {
                        try { comp.TryAssignPawn(pawn); } catch { /* 归属异常不阻断迁移；Verify 会核对床/人已到目标图 */ }
                    }
                    else
                    {
                        // 床随船离开：未随船的旧主人不再拥有这张床；这里显式解除，避免跨图引用悬空。
                        try
                        {
                            if (pawn.ownership != null && ReferenceEquals(pawn.ownership.OwnedBed, bed)) pawn.ownership.UnclaimBed();
                        }
                        catch { }
                    }
                }
            }
        }

        public void Verify()
        {
            foreach (Pawn pawn in movedPawns)
            {
                if (pawn == null || pawn.Dead || !pawn.Spawned || pawn.Map != target)
                    throw new InvalidOperationException("随船 Pawn 没有到达目标图：" + (pawn?.ThingID ?? "?"));
                if (pawn.playerSettings != null)
                {
                    Area? area = pawn.playerSettings.AreaRestrictionInPawnCurrentMap;
                    if (area != null && area.Map != target)
                        throw new InvalidOperationException("Pawn " + pawn.ThingID + " 的活动区域仍指向源图。");
                }
            }
            foreach (var entry in bedOwners)
            {
                Building_Bed bed = entry.Key;
                if (bed == null || bed.Destroyed || !bed.Spawned || bed.Map != target)
                    throw new InvalidOperationException("随船床没有到达目标图：" + (bed?.ThingID ?? "?"));
            }
        }

        public void Rollback()
        {
            foreach (var entry in restrictions)
            {
                if (entry.Key == null || entry.Key.playerSettings == null) continue;
                entry.Key.playerSettings.AreaRestrictionInPawnCurrentMap = entry.Value;
            }
            foreach (var entry in bedOwners)
            {
                Building_Bed bed = entry.Key;
                CompAssignableToPawn_Bed? comp = bed != null && !bed.Destroyed ? bed.GetComp<CompAssignableToPawn_Bed>() : null;
                if (comp == null) continue;
                foreach (Pawn pawn in entry.Value)
                {
                    if (pawn == null || pawn.Dead || pawn.Destroyed) continue;
                    try { comp.TryAssignPawn(pawn); } catch { }
                }
            }
            for (int i = createdZones.Count - 1; i >= 0; i--)
                try { target.zoneManager.DeregisterZone(createdZones[i]); } catch { }
            for (int i = modifiedAreas.Count - 1; i >= 0; i--)
                try { modifiedAreas[i].area[modifiedAreas[i].cell] = modifiedAreas[i].before; } catch { }
            for (int i = createdAreas.Count - 1; i >= 0; i--)
                try { createdAreas[i].Delete(); } catch { }
            createdZones.Clear();
            modifiedAreas.Clear();
            createdAreas.Clear();
            areaMap.Clear();
        }
    }

    /// <summary>
    /// CraftRecord.entityId/groupId ↔ SpaceEntity/SpaceEntityGroup 的最小适配层（交接稿 §5.3；lead 补充要求）。
    ///
    /// 边界（未在真实游戏内验证，需人工验收）：
    /// · 离坞/分离到新独立图时，若船没有实体，则按宿主编组（或其地图 SpaceMapComp 绑定实体）的轨道状态新建一个
    ///   最小 SpaceEntity（SpaceMapGenerator.CreateStationEntity 生成船体 part + 新编组），并 LinkEntityToMap；
    ///   没有锚点编组时不凭空造一个“无轨道实体”，只记录原因（留给发射/入轨流程绑定）。
    /// · 共享对接时不清空/不重建已有实体；只把来船的 part 挂到宿主地图（不覆盖 SpaceMapComp 的单宿主绑定），
    ///   两船仍各自有独立 CraftId/原点/归属格；物理编组仍为各自原编组（同组刚性运动不在此做，见最终报告）。
    /// </summary>
    public static class CraftSpaceIdentity
    {
        public static SpaceEntityGroup? ResolveAnchorGroup(CraftRecord? anchorCraft, Map? anchorMap)
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return null;
            if (anchorCraft != null)
            {
                if (anchorCraft.groupId >= 0)
                {
                    SpaceEntityGroup? g = sg.GetGroupById(anchorCraft.groupId);
                    if (g != null) return g;
                }
                if (anchorCraft.entityId >= 0)
                {
                    SpaceEntity? e = sg.GetEntityById(anchorCraft.entityId);
                    if (e != null)
                    {
                        SpaceEntityGroup? g = sg.GetGroupById(e.GroupId);
                        if (g != null) return g;
                    }
                }
            }
            if (anchorMap != null)
            {
                int ownerEntityId = anchorMap.GetComponent<SpaceMapComp>()?.ownerEntityId ?? -1;
                if (ownerEntityId >= 0)
                {
                    SpaceEntity? e = sg.GetEntityById(ownerEntityId);
                    if (e != null)
                    {
                        SpaceEntityGroup? g = sg.GetGroupById(e.GroupId);
                        if (g != null) return g;
                    }
                }
            }
            return null;
        }

        /// <summary>确保船有 SpaceEntity；没有且存在锚点编组时按最小实体创建（不伪造着陆历史）。</summary>
        public static SpaceEntity? EnsureEntity(CraftRecord craft, CraftRecord? anchorCraft, Map? anchorMap, out string note)
        {
            note = "";
            if (craft == null) { note = "无船籍。"; return null; }
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { note = "缺少 SpaceGameComp（不在游戏内），未创建太空实体。"; return null; }
            if (craft.entityId >= 0)
            {
                SpaceEntity? found = sg.GetEntityById(craft.entityId);
                if (found != null)
                {
                    if (craft.groupId < 0) craft.groupId = found.GroupId;
                    return found;
                }
                note = $"船籍 {craft.craftId} 原实体 {craft.entityId} 已不存在，尝试重建；";
            }
            SpaceEntityGroup? anchorGroup = ResolveAnchorGroup(anchorCraft, anchorMap);
            if (anchorGroup == null)
            {
                note += "没有可用的太空编组锚点（宿主无实体/编组、船也无实体），未自动创建实体；请由发射/入轨流程绑定实体后再离坞。";
                return null;
            }
            SpaceEntity? entity = null;
            SpaceEntityGroup? group = null;
            try
            {
                int groupId = sg.AllocGroupId();
                int entityId = sg.AllocEntityId();
                int factionId = craft.factionId >= 0 ? craft.factionId : (Faction.OfPlayer?.loadID ?? -1);
                group = new SpaceEntityGroup(groupId, factionId)
                {
                    IsMovable = true,
                    IsCollidable = true,
                    CelestialBodyId = anchorGroup.CelestialBodyId,
                    CurrentOrbit = new OrbitState
                    {
                        positionSystem = anchorGroup.CurrentOrbit.positionSystem,
                        velocitySystem = anchorGroup.CurrentOrbit.velocitySystem,
                        rotation = DQuaternion.identity
                    }
                };
                sg.RegisterGroup(group, GroupBirthKind.Instantiated);
                if (!ReferenceEquals(sg.GetGroupById(groupId), group)) throw new InvalidOperationException("编组注册失败。");

                int w = Math.Max(1, (int)MathF.Round(craft.hullBounds.X));
                int h = Math.Max(1, (int)MathF.Round(craft.hullBounds.Z));
                Map? map = CraftRegistry.FindMap(craft.mapId);
                if (map != null) { w = map.Size.x; h = map.Size.z; }
                DVector3 pos = (DVector3)anchorGroup.CurrentOrbit.positionSystem;
                entity = SpaceMapGenerator.CreateStationEntity(entityId, factionId, pos, w, h);
                entity.GroupId = groupId;
                entity.HasMap = false;
                entity.IsMapArchived = false;
                entity.IsMovable = true;
                entity.IsCollidable = true;
                entity.CanInteract = true;
                entity.IsSelectable = true;
                entity.IsAffectedByGravity = true;
                entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
                entity.SetRotation(DQuaternion.identity);
                sg.RegisterEntity(entity);
                if (!ReferenceEquals(sg.GetEntityById(entityId), entity)) throw new InvalidOperationException("实体注册失败。");
                group.AddEntity(entityId);
                craft.entityId = entityId;
                craft.groupId = groupId;
                note += $"已按宿主编组轨道创建最小太空实体 {entityId}（编组 {groupId}，尺寸 {w}x{h}）。";
                return entity;
            }
            catch (Exception e)
            {
                try
                {
                    if (entity != null && ReferenceEquals(sg.GetEntityById(entity.EntityId), entity)) sg.UnregisterEntity(entity);
                    if (group != null && ReferenceEquals(sg.GetGroupById(group.GroupId), group)) sg.UnregisterGroup(group);
                }
                catch { }
                craft.entityId = -1;
                craft.groupId = -1;
                note += "创建太空实体失败：" + e.Message;
                return null;
            }
        }

        /// <summary>解除某张图上的 part 挂图（不清实体/编组身份）。</summary>
        public static void UnlinkFromMap(CraftRecord craft, int mapId)
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null || craft == null || mapId < 0) return;
            SpaceEntity? entity = craft.entityId >= 0 ? sg.GetEntityById(craft.entityId) : null;
            if (entity == null) return;
            SpacePart? part = entity.GetPartForMap(mapId);
            if (part != null) part.linkedMapId = -1;
            if (entity.MapId == mapId) entity.MapId = -1;
            entity.NotifyMapLinksChanged();
        }

        /// <summary>
        /// 地图迁移后让实体跟随：先解除旧图 part 挂图，再按 claimMapOwner 决定是否成为宿主图绑定。
        /// claimMapOwner=false 只给来船挂地图指针，不覆盖 SpaceMapComp 的单宿主（宿主保留图绑定）。
        /// </summary>
        public static void RebindForMapMove(CraftRecord craft, int oldMapId, Map newMap, bool claimMapOwner,
            bool allowCreateEntity, CraftRecord? anchorCraft, Map? anchorMap, out string note)
        {
            note = "";
            if (craft == null || newMap == null) return;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return;
            UnlinkFromMap(craft, oldMapId);
            SpaceEntity? entity = craft.entityId >= 0 ? sg.GetEntityById(craft.entityId) : null;
            if (entity == null && allowCreateEntity)
            {
                entity = EnsureEntity(craft, anchorCraft, anchorMap, out string createNote);
                note += createNote;
            }
            if (entity == null) return;
            if (claimMapOwner)
            {
                SpaceMapGenerator.LinkEntityToMap(entity, newMap);
                if (entity.GetPartForMap(newMap.uniqueID) == null)
                    note += "实体未找到可挂到新图的 part，地图已迁移但实体未挂图。";
            }
            else
            {
                SpacePart? part = entity.GetPartForMap(newMap.uniqueID);
                if (part == null)
                {
                    IReadOnlyList<SpacePart> parts = entity.Parts;
                    for (int i = 0; i < parts.Count; i++)
                    {
                        SpacePart p = parts[i];
                        if (p != null && !p.isDestroyed && p.linkedMapId < 0) { part = p; break; }
                    }
                    if (part != null) part.linkedMapId = newMap.uniqueID;
                }
                if (part != null)
                {
                    if (entity.MapId < 0) entity.MapId = newMap.uniqueID;
                    entity.HasMap = true;
                    entity.NotifyMapLinksChanged();
                }
                else note += "来船实体没有空闲 part 可挂到共享图（保留实体身份，未建立图指针）。";
            }
        }

        /// <summary>复用已有图时确保图有宿主绑定（否则来船可成为宿主图绑定）。返回是否已有/建立了绑定。</summary>
        public static bool EnsureMapOwner(CraftRecord keeper, Map map, out string note)
        {
            note = "";
            if (keeper == null || map == null) return false;
            SpaceMapComp? mapComp = map.GetComponent<SpaceMapComp>();
            if (mapComp == null) return false;
            if (mapComp.ownerEntityId >= 0) return true;
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return false;
            SpaceEntity? entity = keeper.entityId >= 0 ? sg.GetEntityById(keeper.entityId) : null;
            if (entity == null)
            {
                note = "宿主船没有太空实体，保留目标图未绑定状态。";
                return false;
            }
            SpaceMapGenerator.LinkEntityToMap(entity, map);
            bool ok = mapComp.ownerEntityId == entity.EntityId;
            if (!ok) note = "宿主实体绑定目标图失败。";
            return ok;
        }
    }
}
