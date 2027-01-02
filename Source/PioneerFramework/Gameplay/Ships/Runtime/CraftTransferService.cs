using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Celestial;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>T6：一次船↔站/船↔船转运的公开请求（只认 T5 双端精确端口关系；方向由 source/target 决定）。</summary>
    public sealed class CraftTransferRequest
    {
        /// <summary>T5 关系记录里的主船/来船与各自端口稳定 ID（由 CraftDockingService.TryGetRelationAtPort 精确匹配）。</summary>
        public int hostCraftId = -1;
        public int visitorCraftId = -1;
        public string hostPortId = "";
        public string visitorPortId = "";
        /// <summary>转移方向：必须分别等于 hostCraftId / visitorCraftId 之一。</summary>
        public int sourceCraftId = -1;
        public int targetCraftId = -1;
        /// <summary>有图侧的接收点（目标有图时必填；执行时会在其附近按真实安全条件复核）。</summary>
        public IntVec3 cell = IntVec3.Invalid;
        /// <summary>请求方阵营（玩家）；&lt; 0 时从 Faction.OfPlayer 取（需世界存在）。</summary>
        public int requesterFactionId = -1;
    }

    /// <summary>一条转运项：真实来源对象（同一对象，不复制）+ 请求数量（-1 = 整堆/整人）。</summary>
    public sealed class CraftTransferLine
    {
        public Thing? thing;
        public int count = -1;
    }

    public static class CraftTransferCodes
    {
        public const string Ok = "ok";
        public const string Partial = "partial";
        public const string InvalidRequest = "invalid-request";
        public const string RelationInvalid = "relation-invalid";
        public const string PermissionDenied = "permission-denied";
        public const string MapNotLoaded = "map-not-loaded";
        public const string SharedMap = "shared-map";
        public const string CapabilityMissing = "capability-missing";
        public const string SourceNotHeld = "source-not-held";
        public const string TargetCapacity = "target-capacity";
        public const string TargetMassUnknown = "target-mass-unknown";
        public const string ReceiveCellUnsafe = "receive-cell-unsafe";
        public const string ObjectInvalid = "object-invalid";
        public const string ExecutionFailed = "execution-failed";
    }

    public sealed class CraftTransferLineResult
    {
        public Thing? thing;
        public string label = "";
        public bool isPawn;
        public int requestedCount;
        /// <summary>预览阶段：本条允许时=请求数量，否则 0。</summary>
        public int transferableCount;
        /// <summary>执行阶段：实际转移成功数量。</summary>
        public int transferredCount;
        public float massKg;
        public bool allowed;
        public string code = "";
        public string reason = "";
    }

    public sealed class CraftTransferPreview
    {
        public bool allowed;
        public string code = "";
        public string message = "";
        public string relationId = "";
        public DockTransferCapabilities capabilities;
        public bool targetIsMap;
        public IntVec3 receiveCell = IntVec3.Invalid;
        public int targetSeatCapacity;
        public int targetSeatUsed;
        public int targetSeatFree => Math.Max(0, targetSeatCapacity - targetSeatUsed);
        public float targetCargoCapacityKg;
        public float targetCargoUsedKg;
        public float targetCargoIncomingKg;
        public float targetCargoFreeKg => Math.Max(0f, targetCargoCapacityKg - targetCargoUsedKg - targetCargoIncomingKg);
        public bool hasCargoCapacity;
        public List<CraftTransferLineResult> lines = new();
        public List<string> reasons = new();
    }

    public sealed class CraftTransferResult
    {
        public bool success;
        public bool partial;
        public string code = "";
        public string message = "";
        public string relationId = "";
        public int transferredPawns;
        public int transferredItems;
        public int transferredCount => transferredPawns + transferredItems;
        public float transferredKg;
        public CraftTransferPreview preview = null!;
        public List<CraftTransferLineResult> lines = new();
        public List<string> reasons = new();
        public List<string> notes = new();
    }

    /// <summary>
    /// T6 船↔站/船↔船真实持有者转运：
    /// · 有图侧是真实 Map（目标侧按接收点附近的安全舱内格落位；来源侧只认当前生成在该图上的对象）；
    /// · 无图侧是 CraftCrewContainmentService 的真实 CraftCrewHold（不看乘员清单/镜像数据）；
    /// · 双方都有图时走共享地图（不执行容器跨图转运）；禁止对未落地对象清空容器；
    /// · 校验 T5 双端精确对接关系、玩家控制权、具体口、方向、能力（Boarding/Cargo 分开）、容量与真实持有者；
    /// · 按行部分成功时返回成功与拒绝明细，未转移的留在来源；重试只看余量。
    /// </summary>
    public static class CraftTransferService
    {
        private sealed class TransferContext
        {
            public CraftTransferRequest request = null!;
            public CraftDockRelation relation = null!;
            public CraftRecord source = null!;
            public CraftRecord target = null!;
            public DockTransferCapabilities capabilities;
            public Map? sourceMap;
            public Map? targetMap;
            public CraftCrewHold? sourceHold;
            public CraftCrewHold? targetHold;
            public bool sourceMapped;
            public bool targetMapped;
            public float targetCrewCapacity;
            public int targetSeatCapacity;
            public float targetCargoCapacityKg;
            public float targetCargoUsedKg;
            public bool targetCargoUsedKnown;
            public string targetCargoUsedError = "";
            public bool allowCargo = true;
        }

        public static CraftTransferPreview PreviewTransfer(CraftTransferRequest request, IReadOnlyList<CraftTransferLine>? lines)
        {
            var preview = new CraftTransferPreview();
            if (!TryResolve(request, out TransferContext ctx, out string code, out string error))
            {
                preview.allowed = false;
                preview.code = code;
                preview.message = error;
                preview.reasons.Add(error);
                return preview;
            }
            FillTargetSummary(ctx, preview);
            preview.relationId = ctx.relation.relationId ?? "";
            preview.capabilities = ctx.capabilities;
            preview.targetIsMap = ctx.targetMapped;
            if (ctx.targetMapped) preview.receiveCell = request.cell;
            BuildLinePreview(ctx, lines, preview);
            return preview;
        }

        public static CraftTransferResult TryTransfer(CraftTransferRequest request, IReadOnlyList<CraftTransferLine>? lines)
        {
            var result = new CraftTransferResult();
            if (!TryResolve(request, out TransferContext ctx, out string code, out string error))
            {
                result.success = false;
                result.code = code;
                result.message = error;
                result.reasons.Add(error);
                result.preview = new CraftTransferPreview { code = code, message = error, reasons = { error } };
                return result;
            }
            CraftTransferPreview preview = PreviewTransfer(request, lines);
            result.preview = preview;
            result.relationId = preview.relationId;
            if (!preview.allowed && preview.lines.Count == 0)
            {
                result.success = false;
                result.code = preview.code;
                result.message = preview.message;
                result.reasons.AddRange(preview.reasons);
                return result;
            }
            if (preview.lines.Count == 0)
            {
                result.success = false;
                result.code = CraftTransferCodes.InvalidRequest;
                result.message = "没有可转运的转运项。";
                result.reasons.Add(result.message);
                return result;
            }

            // 目标是无图容纳舱时，执行前确保真实持有者存在并与当前真实舱段容量同步。
            if (!ctx.targetMapped)
            {
                CraftCrewContainmentService? containment = CraftCrewContainmentService.Instance;
                if (containment == null)
                {
                    result.success = false;
                    result.code = CraftTransferCodes.ExecutionFailed;
                    result.message = "缺少 CraftCrewContainmentService，无法创建目标容纳舱。";
                    result.reasons.Add(result.message);
                    return result;
                }
                ctx.targetHold = containment.EnsureHold(ctx.target.craftId);
            }

            int failedLines = 0;
            for (int i = 0; i < preview.lines.Count; i++)
            {
                CraftTransferLineResult previewLine = preview.lines[i];
                CraftTransferLine line = lines![i];
                CraftTransferLineResult lineResult = new()
                {
                    thing = previewLine.thing,
                    label = previewLine.label,
                    isPawn = previewLine.isPawn,
                    requestedCount = previewLine.requestedCount,
                    transferableCount = previewLine.transferableCount,
                    massKg = previewLine.massKg,
                    allowed = previewLine.allowed,
                    code = previewLine.code,
                    reason = previewLine.reason
                };
                result.lines.Add(lineResult);
                if (!previewLine.allowed)
                {
                    failedLines++;
                    continue;
                }
                ExecuteLine(ctx, line, lineResult, result);
                if (lineResult.transferredCount < lineResult.requestedCount) failedLines++;
            }
            result.success = result.transferredCount > 0;
            result.partial = result.success && failedLines > 0;
            result.code = !result.success ? CraftTransferCodes.ExecutionFailed : result.partial ? CraftTransferCodes.Partial : CraftTransferCodes.Ok;
            result.message = result.success
                ? $"已转运 {result.transferredPawns} 人 / {result.transferredItems} 件物品（{result.transferredKg:0.#} kg）到目标；"
                    + (failedLines > 0 ? $"仍有 {failedLines} 项未转移，留在来源。" : "全部请求均已转移。")
                : "没有任何对象转移成功；未转移项留在来源。";
            string detail = string.Join("；", result.lines
                .Where(l => l.transferredCount < l.requestedCount && !string.IsNullOrEmpty(l.reason))
                .Take(4).Select(l => l.label + "：" + l.reason));
            if (detail.Length > 0) result.message += " " + detail;
            if (!result.success) result.reasons.Add(result.message);
            return result;
        }

        // ── 关系/权限/地图解析 ───────────────────────────────────────────────

        private static bool TryResolve(CraftTransferRequest? request, out TransferContext ctx, out string code, out string error)
        {
            ctx = null!;
            code = CraftTransferCodes.InvalidRequest;
            error = "";
            if (request == null) { error = "缺少转运请求。"; return false; }
            if (Current.Game == null || CraftRegistry.Instance == null) { error = "不在游戏内或缺少船籍表。"; return false; }
            if (request.sourceCraftId < 0 || request.targetCraftId < 0 || request.sourceCraftId == request.targetCraftId)
            {
                error = "来源船与目标船必须是不同的有效船籍。";
                return false;
            }
            bool sourceIsHost = request.sourceCraftId == request.hostCraftId && request.targetCraftId == request.visitorCraftId;
            bool sourceIsVisitor = request.sourceCraftId == request.visitorCraftId && request.targetCraftId == request.hostCraftId;
            if (!sourceIsHost && !sourceIsVisitor)
            {
                error = "转运方向必须正好是关系记录的主船↔来船两端（不能跨关系/第三方船）。";
                return false;
            }
            code = CraftTransferCodes.RelationInvalid;
            if (!CraftDockingService.TryGetRelationAtPort(new PortRef(request.hostCraftId, request.hostPortId),
                    new PortRef(request.visitorCraftId, request.visitorPortId), out CraftDockRelation? relation, out string relationReason))
            {
                error = "对接关系无效：" + relationReason;
                return false;
            }
            CraftRegistry registry = CraftRegistry.Instance!;
            CraftRecord? source = registry.Get(request.sourceCraftId);
            CraftRecord? target = registry.Get(request.targetCraftId);
            if (source == null || target == null)
            {
                code = CraftTransferCodes.InvalidRequest;
                error = source == null ? $"找不到来源船籍 #{request.sourceCraftId}。" : $"找不到目标船籍 #{request.targetCraftId}。";
                return false;
            }
            code = CraftTransferCodes.PermissionDenied;
            int requester = request.requesterFactionId >= 0
                ? request.requesterFactionId
                : (Find.World != null ? (Faction.OfPlayer?.loadID ?? -1) : -1);
            if (requester < 0) { error = "无法确认请求方玩家阵营；拒绝转运。"; return false; }
            if (source.factionId != requester || target.factionId != requester)
            {
                error = $"来源船（阵营 {source.factionId}）或目标船（阵营 {target.factionId}）不归请求方（阵营 {requester}）控制。";
                return false;
            }

            code = CraftTransferCodes.MapNotLoaded;
            bool sourceMapped = source.mapId >= 0;
            bool targetMapped = target.mapId >= 0;
            Map? sourceMap = sourceMapped ? CraftRegistry.FindMap(source.mapId) : null;
            Map? targetMap = targetMapped ? CraftRegistry.FindMap(target.mapId) : null;
            if (sourceMapped && sourceMap == null) { error = $"来源船 #{source.craftId} 的地图 #{source.mapId} 未加载/已封存。"; return false; }
            if (targetMapped && targetMap == null) { error = $"目标船 #{target.craftId} 的地图 #{target.mapId} 未加载/已封存。"; return false; }

            if (sourceMapped && targetMapped)
            {
                code = CraftTransferCodes.SharedMap;
                error = source.mapId == target.mapId
                    ? "对接双方已共享同一张地图：人员与物品直接在共享图上移动/堆放，不执行容器跨图自动转运。"
                    : $"对接双方各有独立地图（来源 #{source.mapId} / 目标 #{target.mapId}）：不执行容器跨图自动转运；请确认对接是否应共享地图。";
                return false;
            }

            CraftCrewContainmentService? containment = CraftCrewContainmentService.Instance;
            CraftCrewHold? sourceHold = !sourceMapped ? containment?.FindHold(source.craftId) : null;
            CraftCrewHold? targetHold = !targetMapped ? containment?.FindHold(target.craftId) : null;

            var resolved = new TransferContext
            {
                request = request,
                relation = relation!,
                source = source,
                target = target,
                capabilities = CraftDockingService.GetRelationCapabilities(relation),
                sourceMap = sourceMap,
                targetMap = targetMap,
                sourceHold = sourceHold,
                targetHold = targetHold,
                sourceMapped = sourceMapped,
                targetMapped = targetMapped,
                allowCargo = targetHold?.allowCargo ?? true
            };
            if (!targetMapped)
            {
                resolved.targetCrewCapacity = ResolveCrewCapacityForTransfer(containment, target, targetHold, out resolved.targetSeatCapacity);
                resolved.targetCargoCapacityKg = containment != null ? containment.ResolveCargoCapacity(target) : Math.Max(0f, targetHold?.cargoCapacityKg ?? 0f);
                resolved.targetCargoUsedKnown = targetHold == null || CraftCrewContainmentService.TrySumCargoMassKg(targetHold.contents, out resolved.targetCargoUsedKg, out resolved.targetCargoUsedError);
                if (!resolved.targetCargoUsedKnown) resolved.targetCargoUsedKg = 0f;
            }
            if (targetMapped)
            {
                code = CraftTransferCodes.ReceiveCellUnsafe;
                if (!request.cell.InBounds(targetMap!))
                {
                    error = $"目标接收点 {request.cell} 越界（目标地图 #{targetMap!.uniqueID}）。";
                    return false;
                }
                MapComponent_CraftOwnership? ownership = targetMap!.GetComponent<MapComponent_CraftOwnership>();
                if (ownership == null || ownership.GetOwnerCraftId(request.cell) != target.craftId)
                {
                    error = $"目标接收点 {request.cell} 不属于目标船 #{target.craftId} 的甲板（可能舱门受阻/被拆除/越出归属）。";
                    return false;
                }
            }
            ctx = resolved;
            code = CraftTransferCodes.Ok;
            return true;
        }

        private static float ResolveCrewCapacityForTransfer(CraftCrewContainmentService? containment, CraftRecord craft, CraftCrewHold? hold, out int seatCapacity)
        {
            float resolved = containment != null ? containment.ResolveCrewCapacity(craft) : 0f;
            if (hold != null && hold.explicitCapacity)
            {
                seatCapacity = Math.Max(0, hold.capacity);
                return seatCapacity;
            }
            if (resolved <= 0f && hold != null && hold.capacity > 0
                && (craft.installedParts == null || craft.installedParts.Count == 0) && craft.assemblyDesign == null)
            {
                // 与 CraftCrewContainmentService 的旧存档/旧夹具口径一致：确实没有 Part/设计来源时才沿用旧 hold.capacity。
                seatCapacity = hold.capacity;
                return seatCapacity;
            }
            seatCapacity = CrewContainmentRules.CapacityOf(resolved);
            return resolved;
        }

        private static void FillTargetSummary(TransferContext ctx, CraftTransferPreview preview)
        {
            if (ctx.targetMapped) { preview.hasCargoCapacity = false; return; }
            preview.targetSeatCapacity = ctx.targetSeatCapacity;
            preview.targetSeatUsed = ctx.targetHold?.contents?.OfType<Pawn>().Count() ?? 0;
            preview.targetCargoCapacityKg = ctx.targetCargoCapacityKg;
            preview.targetCargoUsedKg = ctx.targetCargoUsedKg;
            preview.hasCargoCapacity = ctx.targetCargoCapacityKg > 0f;
        }

        // ── 预览（只读；按行顺序预留目标容量）────────────────────────────────

        private static void BuildLinePreview(TransferContext ctx, IReadOnlyList<CraftTransferLine>? lines, CraftTransferPreview preview)
        {
            if (lines == null || lines.Count == 0)
            {
                preview.allowed = false;
                preview.code = CraftTransferCodes.InvalidRequest;
                preview.message = "没有可转运的转运项。";
                preview.reasons.Add(preview.message);
                return;
            }
            int acceptedPawns = 0;
            float incomingKg = 0f;
            bool acceptedPawnLegacy = false;
            foreach (CraftTransferLine? line in lines)
            {
                CraftTransferLineResult lineResult = PreviewLine(ctx, line, acceptedPawns, incomingKg, acceptedPawnLegacy);
                if (lineResult.allowed)
                {
                    if (lineResult.isPawn) acceptedPawns++;
                    else if (ctx.targetCargoCapacityKg > 0f) incomingKg += lineResult.massKg;
                    else acceptedPawnLegacy = true;
                }
                preview.lines.Add(lineResult);
                if (!lineResult.allowed) preview.reasons.Add($"{lineResult.label}：{lineResult.reason}");
            }
            preview.targetCargoIncomingKg = incomingKg;
            preview.allowed = preview.lines.Any(l => l.allowed);
            preview.code = preview.allowed ? CraftTransferCodes.Ok : CraftTransferCodes.TargetCapacity;
            preview.message = preview.allowed
                ? $"可转运 {preview.lines.Count(l => l.allowed)} / {preview.lines.Count} 项。"
                : "所有转运项均被拒绝（见逐项原因）；未转移对象留在来源。";
        }

        private static CraftTransferLineResult PreviewLine(TransferContext ctx, CraftTransferLine? line, int acceptedPawns, float incomingKg, bool legacyCargoAccepted)
        {
            var r = new CraftTransferLineResult { allowed = false };
            Thing? thing = line?.thing;
            if (thing == null)
            {
                r.code = CraftTransferCodes.ObjectInvalid;
                r.reason = "转运项没有真实对象（null）。";
                r.label = "对象";
                return r;
            }
            r.thing = thing;
            r.label = LabelOf(thing);
            r.isPawn = thing is Pawn;
            int requested = line!.count < 0 ? thing.stackCount : line.count;
            if (r.isPawn) requested = 1;
            r.requestedCount = requested;
            if (requested <= 0)
            {
                r.code = CraftTransferCodes.ObjectInvalid;
                r.reason = $"请求数量无效（{line.count}）。";
                return r;
            }
            if (!r.isPawn && requested > thing.stackCount)
            {
                r.code = CraftTransferCodes.ObjectInvalid;
                r.reason = $"请求 {requested} 个，但对象只有 {thing.stackCount} 个。";
                return r;
            }
            if (r.isPawn && line.count > 1)
            {
                r.code = CraftTransferCodes.ObjectInvalid;
                r.reason = $"Pawn 不能按堆叠数量转移（请求 {line.count}；每个 Pawn 占 1 人容量）。";
                return r;
            }
            if (thing.Destroyed)
            {
                r.code = CraftTransferCodes.ObjectInvalid;
                r.reason = "对象已销毁。";
                return r;
            }
            if (!IsHeldBySource(ctx, thing, out string heldReason))
            {
                r.code = CraftTransferCodes.SourceNotHeld;
                r.reason = heldReason;
                return r;
            }

            DockTransferCapabilities needed = r.isPawn ? DockTransferCapabilities.Boarding : DockTransferCapabilities.Cargo;
            if ((ctx.capabilities & needed) == 0)
            {
                r.code = CraftTransferCodes.CapabilityMissing;
                r.reason = r.isPawn
                    ? $"该对接关系未授予人员接驳能力（Boarding）；当前能力 {ctx.capabilities}。机械对接不开放跨图步行，也不允许借用机械关系交接人员。"
                    : $"该对接关系未授予货物转运能力（Cargo）；当前能力 {ctx.capabilities}。";
                return r;
            }

            if (!r.isPawn)
            {
                if (!CraftCrewContainmentService.TryGetCargoMassKg(thing, requested, out float mass, out string massError))
                {
                    r.code = CraftTransferCodes.TargetMassUnknown;
                    r.reason = massError;
                    return r;
                }
                r.massKg = mass;
            }

            if (ctx.targetMapped)
            {
                if (r.isPawn)
                {
                    if (!TryFindPawnCell(ctx.targetMap!, ctx.target.craftId, (Pawn)thing, ctx.request.cell, out _, out string cellReason))
                    {
                        r.code = CraftTransferCodes.ReceiveCellUnsafe;
                        r.reason = cellReason;
                        return r;
                    }
                }
                else
                {
                    if (!TryFindCargoCell(ctx.targetMap!, ctx.target.craftId, ctx.request.cell, out _, out string cargoReason))
                    {
                        r.code = CraftTransferCodes.ReceiveCellUnsafe;
                        r.reason = cargoReason;
                        return r;
                    }
                }
                r.allowed = true;
                r.transferableCount = requested;
                r.code = CraftTransferCodes.Ok;
                return r;
            }

            // 目标为无图容纳舱：按真实座位/货舱容量逐项预留。
            if (r.isPawn)
            {
                if (!TryIsPlayerPawn((Pawn)thing, out string pawnReason))
                {
                    r.code = CraftTransferCodes.PermissionDenied;
                    r.reason = pawnReason;
                    return r;
                }
                int currentPawns = (ctx.targetHold?.contents?.OfType<Pawn>().Count() ?? 0) + acceptedPawns;
                CrewContainmentDecision decision = CrewContainmentRules.CanAdd(false, ctx.targetCrewCapacity, currentPawns, 1, false, ctx.allowCargo);
                if (!decision.allowed)
                {
                    r.code = CraftTransferCodes.TargetCapacity;
                    r.reason = decision.message;
                    return r;
                }
            }
            else if (ctx.targetCargoCapacityKg > 0f)
            {
                if (!ctx.targetCargoUsedKnown)
                {
                    r.code = CraftTransferCodes.TargetMassUnknown;
                    r.reason = "目标货舱已用质量读取失败：" + ctx.targetCargoUsedError;
                    return r;
                }
                CrewContainmentDecision decision = CrewContainmentRules.CanAddCargo(false, ctx.targetCargoCapacityKg, ctx.targetCargoUsedKg + incomingKg, r.massKg, ctx.allowCargo);
                if (!decision.allowed)
                {
                    r.code = CraftTransferCodes.TargetCapacity;
                    r.reason = decision.message;
                    return r;
                }
            }
            else
            {
                // 目标无 kg 货舱容量：保留旧 allowCargo/座位语义（同 T4 TryAdd）。
                CrewContainmentDecision decision = CrewContainmentRules.CanAdd(false, ctx.targetCrewCapacity,
                    (ctx.targetHold?.contents?.OfType<Pawn>().Count() ?? 0), 0, true, ctx.allowCargo);
                if (!decision.allowed)
                {
                    r.code = CraftTransferCodes.TargetCapacity;
                    r.reason = decision.message;
                    return r;
                }
            }
            r.allowed = true;
            r.transferableCount = requested;
            r.code = CraftTransferCodes.Ok;
            return r;
        }

        private static bool IsHeldBySource(TransferContext ctx, Thing thing, out string reason)
        {
            reason = "";
            if (ctx.sourceMapped)
            {
                if (!thing.Spawned || thing.Map != ctx.sourceMap)
                {
                    reason = $"对象「{LabelOf(thing)}」当前不在来源船 #{ctx.source.craftId} 的地图 #{ctx.source.mapId} 上。";
                    return false;
                }
                if (thing is Pawn pawn && pawn.Dead)
                {
                    reason = $"对象「{LabelOf(thing)}」已死亡；不能作为人员转运。";
                    return false;
                }
                return true;
            }
            if (ctx.sourceHold == null || ctx.sourceHold.contents == null || !ctx.sourceHold.contents.Contains(thing))
            {
                reason = $"对象「{LabelOf(thing)}」当前不在来源船 #{ctx.source.craftId} 的容纳舱持有者里。";
                return false;
            }
            return true;
        }

        private static bool TryIsPlayerPawn(Pawn pawn, out string reason)
        {
            reason = "";
            Faction? player = Find.World != null ? Faction.OfPlayerSilentFail : null;
            if (pawn.Faction != null && player != null && pawn.Faction != player)
            {
                reason = $"「{LabelOf(pawn)}」不属于玩家阵营（{pawn.Faction.Name}），不能转入玩家船。";
                return false;
            }
            return true;
        }

        // ── 执行（逐行；失败恢复原持有者/留在来源）────────────────────────────

        private static void ExecuteLine(TransferContext ctx, CraftTransferLine line, CraftTransferLineResult lineResult, CraftTransferResult result)
        {
            Thing? thing = line.thing;
            if (thing == null || thing.Destroyed)
            {
                lineResult.code = CraftTransferCodes.ObjectInvalid;
                lineResult.reason = "执行前对象已失效/销毁。";
                lineResult.transferredCount = 0;
                return;
            }
            int requested = line.count < 0 ? thing.stackCount : line.count;
            if (lineResult.isPawn) requested = 1;
            bool fromMap = ctx.sourceMapped;
            bool toMap = ctx.targetMapped;
            if (fromMap && toMap)
            {
                lineResult.code = CraftTransferCodes.SharedMap;
                lineResult.reason = "双方都有地图，不执行容器跨图转运。";
                return;
            }
            try
            {
                if (toMap)
                {
                    ExecuteToMap(ctx, line, thing, requested, lineResult, result);
                }
                else
                {
                    ExecuteToHold(ctx, line, thing, requested, lineResult, result);
                }
            }
            catch (Exception e)
            {
                lineResult.transferredCount = 0;
                lineResult.code = CraftTransferCodes.ExecutionFailed;
                lineResult.reason = "转运执行异常（未转移项留在来源或已恢复）：" + e.Message;
            }
        }

        private static void ExecuteToMap(TransferContext ctx, CraftTransferLine line, Thing thing, int requested,
            CraftTransferLineResult lineResult, CraftTransferResult result)
        {
            Map targetMap = ctx.targetMap!;
            CraftCrewHold? hold = ctx.sourceHold;
            if (hold == null || hold.contents == null || !hold.contents.Contains(thing))
            {
                lineResult.code = CraftTransferCodes.SourceNotHeld;
                lineResult.reason = $"对象「{LabelOf(thing)}」已不在来源船 #{ctx.source.craftId} 的容纳舱内。";
                lineResult.transferredCount = 0;
                return;
            }
            if (thing is Pawn pawn)
            {
                if (!TryFindPawnCell(targetMap, ctx.target.craftId, pawn, ctx.request.cell, out IntVec3 spot, out string cellReason))
                {
                    lineResult.code = CraftTransferCodes.ReceiveCellUnsafe;
                    lineResult.reason = cellReason;
                    lineResult.transferredCount = 0;
                    return;
                }
                if (!hold.contents.Remove(pawn))
                {
                    lineResult.code = CraftTransferCodes.ExecutionFailed;
                    lineResult.reason = $"容器拒绝取出「{LabelOf(pawn)}」。";
                    lineResult.transferredCount = 0;
                    return;
                }
                bool spawned = false;
                try { GenSpawn.Spawn(pawn, spot, targetMap, Rot4.South); spawned = pawn.Spawned && pawn.Map == targetMap; }
                catch { spawned = false; }
                if (!spawned)
                {
                    bool readded = false;
                    try { readded = hold.contents.TryAdd(pawn, false); } catch { readded = false; }
                    lineResult.code = CraftTransferCodes.ExecutionFailed;
                    lineResult.reason = readded
                        ? $"未能把「{LabelOf(pawn)}」放置到站内 {spot}；已放回来源容纳舱。"
                        : $"未能把「{LabelOf(pawn)}」放置到站内 {spot}，且放回来源容纳舱失败（需人工处理）。";
                    lineResult.transferredCount = 0;
                    return;
                }
                lineResult.transferredCount = 1;
                lineResult.code = CraftTransferCodes.Ok;
                result.transferredPawns++;
                return;
            }

            // 物品：从真实容器取出后放到安全接收格附近；失败恢复原持有者。
            if (!TryFindCargoCell(targetMap, ctx.target.craftId, ctx.request.cell, out IntVec3 cargoCell, out string cargoReason))
            {
                lineResult.code = CraftTransferCodes.ReceiveCellUnsafe;
                lineResult.reason = cargoReason;
                lineResult.transferredCount = 0;
                return;
            }
            bool partial = requested < thing.stackCount;
            if (!hold.contents.Remove(thing))
            {
                lineResult.code = CraftTransferCodes.ExecutionFailed;
                lineResult.reason = $"容器拒绝取出「{LabelOf(thing)}」。";
                lineResult.transferredCount = 0;
                return;
            }
            Thing toPlace = thing;
            Thing? remainder = null;
            bool placed = false;
            try
            {
                if (partial)
                {
                    remainder = thing.SplitOff(requested);
                    if (remainder == null) throw new InvalidOperationException("无法拆分堆叠。");
                    toPlace = remainder;
                }
                placed = GenPlace.TryPlaceThing(toPlace, cargoCell, targetMap, ThingPlaceMode.Near, out _);
            }
            catch { placed = false; }
            if (!placed)
            {
                if (partial && remainder != null && remainder != thing)
                {
                    try { thing.TryAbsorbStack(remainder, true); } catch { }
                }
                bool readded = false;
                try { readded = hold.contents.TryAdd(thing, false); } catch { readded = false; }
                lineResult.code = CraftTransferCodes.ExecutionFailed;
                lineResult.reason = readded
                    ? $"未能把「{LabelOf(thing)}」×{requested} 放到站内 {cargoCell}；已放回来源容纳舱。"
                    : $"未能把「{LabelOf(thing)}」×{requested} 放到站内 {cargoCell}，且放回来源容纳舱失败（需人工处理）。";
                lineResult.transferredCount = 0;
                return;
            }
            if (partial)
            {
                bool readded = false;
                try { readded = hold.contents.TryAdd(thing, false); } catch { readded = false; }
                if (!readded) result.notes.Add($"部分转移后，剩余堆叠「{LabelOf(thing)}」×{thing.stackCount} 未能放回来源容纳舱（需人工处理）。");
            }
            lineResult.transferredCount = requested;
            lineResult.code = CraftTransferCodes.Ok;
            result.transferredItems += requested;
            result.transferredKg += lineResult.massKg;
        }

        private static void ExecuteToHold(TransferContext ctx, CraftTransferLine line, Thing thing, int requested,
            CraftTransferLineResult lineResult, CraftTransferResult result)
        {
            CraftCrewContainmentService? containment = CraftCrewContainmentService.Instance;
            if (containment == null)
            {
                lineResult.code = CraftTransferCodes.ExecutionFailed;
                lineResult.reason = "缺少 CraftCrewContainmentService。";
                return;
            }
            if (ctx.sourceMapped)
            {
                // 地图来源 → 无图容纳舱：交给 CraftCrewContainmentService.TryAdd（真实容器 + 容量复核 + 失败回滚）。
                if (!thing.Spawned || thing.Map != ctx.sourceMap)
                {
                    lineResult.code = CraftTransferCodes.SourceNotHeld;
                    lineResult.reason = $"对象「{LabelOf(thing)}」已不在来源船 #{ctx.source.craftId} 的地图 #{ctx.source.mapId} 上。";
                    return;
                }
                CrewContainmentResult add = containment.TryAdd(ctx.target.craftId, thing, thing is Pawn ? -1 : requested);
                if (!add.success)
                {
                    lineResult.code = string.IsNullOrEmpty(add.code) ? CraftTransferCodes.ExecutionFailed : add.code;
                    lineResult.reason = "目标容纳舱拒绝：" + add.message;
                    lineResult.transferredCount = 0;
                    return;
                }
                lineResult.transferredCount = add.addedCount;
                lineResult.code = CraftTransferCodes.Ok;
                if (thing is Pawn) result.transferredPawns += add.addedCount;
                else { result.transferredItems += add.addedCount; result.transferredKg += lineResult.massKg; }
                if (add.notes != null && add.notes.Count > 0) result.notes.AddRange(add.notes);
                return;
            }

            // 无图容纳舱 → 无图容纳舱：同一套真实 ThingOwner 交接，按容量/堆叠原子处理。
            CraftCrewHold? sourceHold = ctx.sourceHold;
            CraftCrewHold? targetHold = ctx.targetHold;
            if (sourceHold == null || sourceHold.contents == null || !sourceHold.contents.Contains(thing))
            {
                lineResult.code = CraftTransferCodes.SourceNotHeld;
                lineResult.reason = $"对象「{LabelOf(thing)}」不在来源船 #{ctx.source.craftId} 的容纳舱内。";
                return;
            }
            if (targetHold == null || targetHold.contents == null)
            {
                lineResult.code = CraftTransferCodes.ExecutionFailed;
                lineResult.reason = $"目标船 #{ctx.target.craftId} 的容纳舱不存在。";
                return;
            }
            bool partial = !(thing is Pawn) && requested < thing.stackCount;
            if (!sourceHold.contents.Remove(thing))
            {
                lineResult.code = CraftTransferCodes.ExecutionFailed;
                lineResult.reason = $"来源容器拒绝取出「{LabelOf(thing)}」。";
                return;
            }
            Thing toAdd = thing;
            Thing? split = null;
            bool added = false;
            string failureDetail = "";
            try
            {
                if (partial)
                {
                    split = thing.SplitOff(requested);
                    if (split == null) throw new InvalidOperationException("无法拆分堆叠。");
                    toAdd = split;
                }
                added = targetHold.contents.TryAdd(toAdd, false);
            }
            catch (Exception e) { added = false; failureDetail = e.GetType().Name + ": " + e.Message; }
            if (!added)
            {
                if (split != null && split != thing) { try { thing.TryAbsorbStack(split, true); } catch { } }
                bool readded = false;
                try { readded = sourceHold.contents.TryAdd(thing, false); } catch { readded = false; }
                lineResult.code = CraftTransferCodes.ExecutionFailed;
                lineResult.reason = (readded
                    ? $"目标容纳舱拒绝「{LabelOf(thing)}」；已恢复来源持有者。"
                    : $"目标容纳舱拒绝「{LabelOf(thing)}」，且恢复来源持有者失败（需人工处理）。")
                    + (failureDetail.Length > 0 ? "（" + failureDetail + "）" : "");
                lineResult.transferredCount = 0;
                return;
            }
            if (partial)
            {
                bool readded = false;
                try { readded = sourceHold.contents.TryAdd(thing, false); } catch { readded = false; }
                if (!readded) result.notes.Add($"部分转移后，剩余堆叠「{LabelOf(thing)}」×{thing.stackCount} 未能放回来源容纳舱（需人工处理）。");
            }
            lineResult.transferredCount = requested;
            lineResult.code = CraftTransferCodes.Ok;
            if (thing is Pawn) result.transferredPawns += requested;
            else { result.transferredItems += requested; result.transferredKg += lineResult.massKg; }
        }

        // ── 接收格安全判定（站内真实可达、密闭、有归属、非真空/可站立）────────

        private static bool TryFindPawnCell(Map map, int craftId, Pawn pawn, IntVec3 center, out IntVec3 spot, out string reason)
        {
            spot = center;
            reason = "";
            if (!center.InBounds(map)) { reason = $"接收点 {center} 越界。"; return false; }
            MapComponent_CraftOwnership? ownership = map.GetComponent<MapComponent_CraftOwnership>();
            if (ownership == null) { reason = "目标地图缺少甲板归属组件，无法确认接收点归属。"; return false; }
            for (int radius = 0; radius <= 8; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dz = -radius; dz <= radius; dz++)
                    {
                        if (radius > 0 && Math.Abs(dx) != radius && Math.Abs(dz) != radius) continue;
                        IntVec3 c = new(center.x + dx, 0, center.z + dz);
                        if (!c.InBounds(map)) continue;
                        if (!IsSafeCellBase(map, ownership, craftId, c)) continue;
                        if (!c.Standable(map)) continue;
                        if (IsVacuumUnsafe(map, c) && pawn.HarmedByVacuum) continue;
                        MapComponent_CelestialEnvironment? env = map.GetComponent<MapComponent_CelestialEnvironment>();
                        if (env != null && env.IsDangerous(pawn, c)) continue;
                        spot = c;
                        return true;
                    }
                }
            }
            reason = $"接收点 {center} 附近没有可供「{LabelOf(pawn)}」安全站立的密闭舱内格（未增压/门受阻/口损坏/归属不符或温度不适）。";
            return false;
        }

        private static bool TryFindCargoCell(Map map, int craftId, IntVec3 center, out IntVec3 spot, out string reason)
        {
            spot = center;
            reason = "";
            if (!center.InBounds(map)) { reason = $"接收点 {center} 越界。"; return false; }
            MapComponent_CraftOwnership? ownership = map.GetComponent<MapComponent_CraftOwnership>();
            if (ownership == null) { reason = "目标地图缺少甲板归属组件，无法确认接收点归属。"; return false; }
            for (int radius = 0; radius <= 8; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dz = -radius; dz <= radius; dz++)
                    {
                        if (radius > 0 && Math.Abs(dx) != radius && Math.Abs(dz) != radius) continue;
                        IntVec3 c = new(center.x + dx, 0, center.z + dz);
                        if (!c.InBounds(map)) continue;
                        if (!IsSafeCellBase(map, ownership, craftId, c)) continue;
                        if (!c.Walkable(map)) continue;
                        if (IsVacuumUnsafe(map, c)) continue;
                        if (c.GetThingList(map).Any(t => t != null && t.def != null && t.def.category == ThingCategory.Item)) continue;
                        spot = c;
                        return true;
                    }
                }
            }
            reason = $"接收点 {center} 附近没有可安全放置物品的密闭舱内空格（未增压/门受阻/口损坏/归属不符或温度不适）。";
            return false;
        }

        private static bool IsSafeCellBase(Map map, MapComponent_CraftOwnership ownership, int craftId, IntVec3 c)
        {
            if (ownership.GetOwnerCraftId(c) != craftId) return false;
            if (!map.roofGrid.Roofed(c)) return false;
            Room? room = c.GetRoom(map);
            if (room == null || room.IsDoorway || room.TouchesMapEdge || room.OpenRoofCount > 0) return false;
            float temperature = c.GetTemperature(map);
            if (!(temperature >= -10f) || temperature > 45f) return false;
            return true;
        }

        private static bool IsVacuumUnsafe(Map map, IntVec3 c)
        {
            if (!ModsConfig.OdysseyActive) return false;
            if (map.Biome == null || !map.Biome.inVacuum) return false;
            return c.GetVacuum(map) >= VacuumUtility.MinVacuumForDamage;
        }

        private static string LabelOf(Thing? thing)
        {
            if (thing == null) return "对象";
            try
            {
                string label = thing.LabelShort;
                if (!string.IsNullOrEmpty(label)) return label;
            }
            catch { }
            try
            {
                string label = thing.def?.label ?? "";
                if (!string.IsNullOrEmpty(label)) return label;
            }
            catch { }
            return thing.def?.defName ?? thing.GetType().Name;
        }
    }
}
