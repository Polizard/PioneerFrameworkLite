using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    /// <summary>永久并入（同图）纯核规划失败原因。只描述规划阶段能确定的问题；运行期异常由服务层事务回滚兜底。</summary>
    public enum CraftCompositionFailureCode
    {
        None = 0,
        InvalidRequest,
        SameCraft,
        NotOnMap,
        CrossMap,
        SourceHasNoCells,
        CellOutOfBounds,
        CellConflict,
        EntityGroupConflict
    }

    public sealed class CraftCompositionFailure
    {
        public CraftCompositionFailureCode code;
        public string message = "";

        public override string ToString() => code + ": " + message;
    }

    /// <summary>
    /// 永久并入的纯核输入（2026-12-27，阶段二 S02）。
    /// 只含身份/坐标/部件/接口/能力/实体编组的快照；真实地图归属与停靠关系由服务层读取并事务提交。
    /// </summary>
    public sealed class CraftMergeRequest
    {
        public string operationId = "";
        public int targetCraftId = -1;
        public int sourceCraftId = -1;
        public int targetMapId = -1;
        public int sourceMapId = -1;
        public int targetOriginX;
        public int targetOriginZ;
        public int targetYawSteps;
        public int sourceOriginX;
        public int sourceOriginZ;
        public int sourceYawSteps;

        /// <summary>0 表示不做边界校验（测试可只给部分信息）；大于 0 时校验来源甲板格在本图内。</summary>
        public int targetMapWidth;
        public int targetMapHeight;

        public Vector3 targetHullBounds = new(10f, 4f, 10f);
        public Vector3 sourceHullBounds = new(10f, 4f, 10f);
        public List<DockCell> targetCells = new();
        public List<DockCell> sourceCells = new();

        public CraftKind targetKind = CraftKind.Ship;
        public CraftKind sourceKind = CraftKind.Ship;
        public bool targetIsBaseCraft;
        /// <summary>来源船在主图上承担基准（含运行时按地图 baseCraft 派生的情况）；并入后目标船成为基准。</summary>
        public bool sourceIsBaseCraft;

        public List<PartPlacement> targetInstalledParts = new();
        public List<PartPlacement> sourceInstalledParts = new();
        public List<CraftPartInterfaceDef> targetDockingInterfaces = new();
        public List<CraftPartInterfaceDef> sourceDockingInterfaces = new();

        /// <summary>船籍显式能力（None = 旧存档，按 LegacyDefaults 回退并冻结进合并结果，防止主图保护丢失）。</summary>
        public CraftCapabilities targetCapabilities = CraftCapabilities.None;
        public CraftCapabilities sourceCapabilities = CraftCapabilities.None;
        public List<string> targetCapabilityTags = new();
        public List<string> sourceCapabilityTags = new();

        public int targetEntityId = -1;
        public int targetGroupId = -1;
        public int sourceEntityId = -1;
        public int sourceGroupId = -1;
    }

    /// <summary>永久并入的纯核规划结果：坐标/旋转换算后的来源根 Part 与接口、重命名表、扩展后的包围盒、合并能力。</summary>
    public sealed class CraftCompositionPlan
    {
        public string operationId = "";
        public int targetCraftId = -1;
        public int sourceCraftId = -1;
        public CraftGridTransform source;
        public CraftGridTransform target;

        /// <summary>来源原点在目标局部系中的米制位置（hull 中心偏移）。</summary>
        public Vector3 sourceOriginInTarget = Vector3.Zero;

        /// <summary>并入后改归目标船的来源甲板格（同图，格坐标不变）。</summary>
        public List<DockCell> transferredCells = new();

        public List<PartPlacement> mergedParts = new();
        public List<CraftPartInterfaceDef> mergedInterfaces = new();
        public List<string> renamedPartIds = new();
        public List<string> renamedInterfaceIds = new();

        public Vector3 mergedHullBounds = new(10f, 4f, 10f);
        /// <summary>并集合在目标局部系中的原始范围（对称扩张前的实测包围），供核对与显示。</summary>
        public Vector3 hullMin;
        public Vector3 hullMax;

        public CraftCapabilities mergedCapabilities = CraftCapabilities.None;
        public List<string> mergedCapabilityTags = new();
        public bool targetBecomesBaseCraft;
        public int targetEntityId = -1;
        public int targetGroupId = -1;
        /// <summary>目标原本没有实体/编组，吸收了来源的实体绑定。</summary>
        public bool adoptedSourceEntity;

        public List<CraftCompositionFailure> failures = new();
        public List<string> notes = new();

        public bool Success => failures.Count == 0;
    }

    /// <summary>
    /// 永久并入纯核（阶段二 S02）：
    /// · 只有“同图”的并入才走本核：两船甲板/建筑/人员/物品原地保留，只把来源甲板归属转给目标（不迁移/不重建）；
    /// · 来源已装 Part 与对接接口按 yaw/origin 换算到目标局部系（90° 整数旋转）；目标 origin 不变；
    /// · 重复 instanceId / 接口 id 重命名并修复父子引用；根 Part 的局部位置与旋转随船体系换算，子件保持相对变换；
    /// · hullBounds 对称扩张以包住目标与换算后的来源包围盒；显式能力（旧版含回退）与能力标签取并集；
    /// · 实体/编组冲突（同实体、不同编组、绑定不完整）在规划阶段明确拒绝。
    /// 真实地图、归属格、停靠关系与 pending 订单由 CraftCompositionService 事务处理。
    /// </summary>
    public static class CraftCompositionCore
    {
        // ── 共享坐标/克隆辅助（分离纯核复用）────────────────────────────────

        public static List<PartPlacement> CloneParts(IEnumerable<PartPlacement>? parts)
        {
            var result = new List<PartPlacement>();
            if (parts == null) return result;
            foreach (PartPlacement p in parts)
                if (p != null) result.Add(ClonePart(p));
            return result;
        }

        /// <summary>纯核 Part 克隆（ShipsPersistence.PartPlacement.Clone 只在运行时工程，纯测试链不到）。</summary>
        public static PartPlacement ClonePart(PartPlacement p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            return new PartPlacement
            {
                instanceId = p.instanceId ?? "",
                defName = p.defName ?? "",
                parentPartId = p.parentPartId ?? "",
                parentInterfaceId = p.parentInterfaceId ?? "",
                localPosition = p.localPosition,
                localRotation = p.localRotation,
                fineOffset = p.fineOffset,
                rollDegrees = p.rollDegrees,
                fineRotationDegrees = p.fineRotationDegrees,
                foldState = p.foldState,
                cancelled = p.cancelled,
                stageId = p.stageId,
                blockId = p.blockId
                , hp = p.hp, condition = p.condition, isDestroyed = p.isDestroyed
            };
        }

        public static CraftPartInterfaceDef CloneInterface(CraftPartInterfaceDef source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var copy = new CraftPartInterfaceDef
            {
                id = source.id ?? "",
                kind = source.kind,
                x = source.x, y = source.y, z = source.z,
                normalX = source.normalX, normalY = source.normalY, normalZ = source.normalZ,
                upX = source.upX, upY = source.upY, upZ = source.upZ,
                width = source.width, height = source.height,
                allowRotation = source.allowRotation,
                allowedRollDegrees = source.allowedRollDegrees != null ? (float[])source.allowedRollDegrees.Clone() : Array.Empty<float>(),
                allowContinuousRotation = source.allowContinuousRotation,
                fineOffsetMeters = source.fineOffsetMeters,
                fineRotationDegrees = source.fineRotationDegrees,
                allowFolded = source.allowFolded,
                channelMinLength = source.channelMinLength,
                channelMaxLength = source.channelMaxLength,
                supportsTraversable = source.supportsTraversable,
                supportsMechanical = source.supportsMechanical,
                sharePower = source.sharePower,
                shareFuel = source.shareFuel,
                shareCargo = source.shareCargo
            };
            return copy;
        }

        public static List<CraftPartInterfaceDef> CloneInterfaces(IEnumerable<CraftPartInterfaceDef>? interfaces)
        {
            var result = new List<CraftPartInterfaceDef>();
            if (interfaces == null) return result;
            foreach (CraftPartInterfaceDef iface in interfaces)
                if (iface != null) result.Add(CloneInterface(iface));
            return result;
        }

        /// <summary>
        /// 船体局部米制点 → 另一艘船的局部米制点：
        /// map = source.origin + R(source.yaw)*local，再平移 mapOffset（分离到新图的平移量，合并为 0），
        /// 最后 targetLocal = R(-target.yaw)*(map - target.origin)。y 轴不受 90° 旋转影响。
        /// </summary>
        public static Vector3 ConvertLocalPoint(Vector3 local, CraftGridTransform source, CraftGridTransform target,
            int mapOffsetX = 0, int mapOffsetZ = 0)
        {
            Vector3 onMap = CraftDockingFrame.RotateHorizontal(local, source.yawSteps) +
                            new Vector3(source.originX, 0f, source.originZ);
            Vector3 moved = onMap - new Vector3(mapOffsetX, 0f, mapOffsetZ);
            Vector3 delta = moved - new Vector3(target.originX, 0f, target.originZ);
            return CraftDockingFrame.RotateHorizontal(delta, -target.yawSteps);
        }

        /// <summary>方向向量（法线/微调轴）的参考系换算：只做 90° 整数倍水平旋转。</summary>
        public static Vector3 ConvertDirection(Vector3 direction, CraftGridTransform source, CraftGridTransform target)
            => CraftDockingFrame.RotateHorizontal(direction, source.yawSteps - target.yawSteps);

        /// <summary>局部四元数换算到另一艘船的局部系：q' = Yaw(source.yaw - target.yaw) * q。</summary>
        public static Quaternion ConvertLocalRotation(Quaternion localRotation, CraftGridTransform source, CraftGridTransform target)
            => ShipMath.SafeNormalize(CraftDockingFrame.YawQuat(source.yawSteps - target.yawSteps) * localRotation);

        /// <summary>
        /// 合并 hullBounds：目标/来源包围盒均以各自局部原点为中心；来源盒按相对 yaw 交换 X/Z 并平移到目标局部系，
        /// 再取并集并按目标原点对称扩张（hullBounds 只存尺寸、无中心，对称扩张保证一定包住两者，不裁剪）。
        /// </summary>
        public static void ComputeMergedHullBounds(Vector3 targetBounds, Vector3 sourceBounds, int sourceMinusTargetYaw,
            Vector3 sourceCenterInTarget, out Vector3 merged, out Vector3 hullMin, out Vector3 hullMax)
        {
            float tw = MathF.Abs(targetBounds.X), th = MathF.Abs(targetBounds.Y), td = MathF.Abs(targetBounds.Z);
            float sw = MathF.Abs(sourceBounds.X), sh = MathF.Abs(sourceBounds.Y), sd = MathF.Abs(sourceBounds.Z);
            if ((CraftMigrationCore.NormalizeYaw(sourceMinusTargetYaw) & 1) != 0)
            {
                (sw, sd) = (sd, sw);
            }
            float tMinX = -tw * 0.5f, tMaxX = tw * 0.5f;
            float tMinY = -th * 0.5f, tMaxY = th * 0.5f;
            float tMinZ = -td * 0.5f, tMaxZ = td * 0.5f;
            float cx = sourceCenterInTarget.X, cy = sourceCenterInTarget.Y, cz = sourceCenterInTarget.Z;
            float sMinX = cx - sw * 0.5f, sMaxX = cx + sw * 0.5f;
            float sMinY = cy - sh * 0.5f, sMaxY = cy + sh * 0.5f;
            float sMinZ = cz - sd * 0.5f, sMaxZ = cz + sd * 0.5f;

            hullMin = new Vector3(MathF.Min(tMinX, sMinX), MathF.Min(tMinY, sMinY), MathF.Min(tMinZ, sMinZ));
            hullMax = new Vector3(MathF.Max(tMaxX, sMaxX), MathF.Max(tMaxY, sMaxY), MathF.Max(tMaxZ, sMaxZ));
            float rx = MathF.Max(MathF.Abs(hullMin.X), MathF.Abs(hullMax.X));
            float ry = MathF.Max(MathF.Abs(hullMin.Y), MathF.Abs(hullMax.Y));
            float rz = MathF.Max(MathF.Abs(hullMin.Z), MathF.Abs(hullMax.Z));
            merged = new Vector3(rx * 2f, ry * 2f, rz * 2f);
            if (merged.X <= 1e-4f) merged.X = MathF.Max(tw, sw);
            if (merged.Y <= 1e-4f) merged.Y = MathF.Max(th, sh);
            if (merged.Z <= 1e-4f) merged.Z = MathF.Max(td, sd);
            if (merged.LengthSquared() < 1e-8f) merged = new Vector3(10f, 4f, 10f);
        }

        /// <summary>旧存档同时代表主图保护/能力标签：None 时取旧版回退，并入结果冻结为显式能力，避免并入后丢保护。</summary>
        public static CraftCapabilities EffectiveCapabilities(CraftCapabilities explicitCapabilities, CraftKind kind, bool isBaseCraft,
            out bool usedLegacyFallback)
        {
            usedLegacyFallback = explicitCapabilities == CraftCapabilities.None;
            return usedLegacyFallback ? CraftCapabilityRules.LegacyDefaults(kind, isBaseCraft) : explicitCapabilities;
        }

        public static List<string> MergeCapabilityTags(IEnumerable<string>? target, IEnumerable<string>? source,
            List<string>? notes = null)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Add(target, "目标");
            Add(source, "来源");
            return result;

            void Add(IEnumerable<string>? tags, string label)
            {
                if (tags == null) return;
                foreach (string raw in tags)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string tag = raw.Trim();
                    if (seen.Add(tag)) result.Add(tag);
                    else notes?.Add(label + "能力标签 `" + tag + "` 与已有重复，已合并。");
                }
            }
        }

        /// <summary>在已用 id 集合中分配唯一 id：优先保留原 id；空 id/保留字/重复时追加 -src&lt;craftId&gt; 与序号。</summary>
        public static string AllocateUniqueId(string preferred, int sourceCraftId, HashSet<string> used, string fallbackPrefix)
        {
            string baseId = string.IsNullOrWhiteSpace(preferred) ? fallbackPrefix + "-src" + sourceCraftId : preferred.Trim();
            if (baseId == ShipGeometry.HullPartId) baseId = baseId + "-src" + sourceCraftId;
            if (used.Add(baseId)) return baseId;
            string stem = baseId + "-src" + sourceCraftId;
            if (used.Add(stem)) return stem;
            for (int i = 2; i < 10000; i++)
            {
                string candidate = stem + "-" + i;
                if (used.Add(candidate)) return candidate;
            }
            string fallback = fallbackPrefix + "-src" + sourceCraftId + "-" + Guid.NewGuid().ToString("N");
            used.Add(fallback);
            return fallback;
        }

        // ── 规划 ────────────────────────────────────────────────────────────

        public static CraftCompositionPlan Plan(CraftMergeRequest? request)
        {
            var plan = new CraftCompositionPlan();
            if (request == null)
            {
                Fail(plan, CraftCompositionFailureCode.InvalidRequest, "缺少并入请求。");
                return plan;
            }
            plan.operationId = request.operationId ?? "";
            plan.targetCraftId = request.targetCraftId;
            plan.sourceCraftId = request.sourceCraftId;
            plan.source = new CraftGridTransform(request.sourceOriginX, request.sourceOriginZ, request.sourceYawSteps);
            plan.target = new CraftGridTransform(request.targetOriginX, request.targetOriginZ, request.targetYawSteps);

            if (request.targetCraftId <= 0 || request.sourceCraftId <= 0)
            {
                Fail(plan, CraftCompositionFailureCode.InvalidRequest, "目标/来源船籍无效。");
                return plan;
            }
            if (request.targetCraftId == request.sourceCraftId)
            {
                Fail(plan, CraftCompositionFailureCode.SameCraft, "不能把一艘航天器并入它自己。");
                return plan;
            }
            if (request.targetMapId < 0 || request.sourceMapId < 0)
            {
                Fail(plan, CraftCompositionFailureCode.NotOnMap,
                    "两艘航天器都必须位于已加载的地图；本阶段永久并入只在同图进行（不跨图迁移）。");
                return plan;
            }
            if (request.targetMapId != request.sourceMapId)
            {
                Fail(plan, CraftCompositionFailureCode.CrossMap,
                    $"本阶段永久并入要求两船在同一张已加载地图上（目标图 {request.targetMapId}，来源图 {request.sourceMapId}）；" +
                    "跨图不迁移，请先完成可通行对接让两船同图，再下达并入。");
                return plan;
            }

            var targetCells = new HashSet<DockCell>();
            if (request.targetCells != null)
                foreach (DockCell c in request.targetCells) targetCells.Add(c);
            var sourceCells = new HashSet<DockCell>();
            if (request.sourceCells != null)
                foreach (DockCell c in request.sourceCells) sourceCells.Add(c);
            if (sourceCells.Count == 0)
            {
                Fail(plan, CraftCompositionFailureCode.SourceHasNoCells,
                    "来源航天器没有已归属甲板格，无法并入甲板；如只是合并身份/部件，请先确认来源船在同图的甲板归属。");
                return plan;
            }
            foreach (DockCell c in sourceCells)
            {
                if (request.targetMapWidth > 0 && request.targetMapHeight > 0 &&
                    (c.x < 0 || c.z < 0 || c.x >= request.targetMapWidth || c.z >= request.targetMapHeight))
                {
                    Fail(plan, CraftCompositionFailureCode.CellOutOfBounds,
                        $"来源甲板格 ({c.x},{c.z}) 越出地图边界 {request.targetMapWidth}x{request.targetMapHeight}。");
                    return plan;
                }
                if (targetCells.Contains(c))
                {
                    Fail(plan, CraftCompositionFailureCode.CellConflict,
                        $"来源与目标的甲板归属在格 ({c.x},{c.z}) 重叠，归属数据不一致，已拒绝并入。");
                    return plan;
                }
            }

            // 实体/编组冲突：只按船籍记录判定（不依赖 SpaceGameComp，纯测试可覆盖）。
            bool targetHasEntity = request.targetEntityId >= 0;
            bool sourceHasEntity = request.sourceEntityId >= 0;
            if ((targetHasEntity && request.targetGroupId < 0) || (sourceHasEntity && request.sourceGroupId < 0))
            {
                Fail(plan, CraftCompositionFailureCode.EntityGroupConflict,
                    "实体/编组绑定不完整（有实体但无编组）；请先修复实体绑定后再并入。");
                return plan;
            }
            if (targetHasEntity && sourceHasEntity && request.targetEntityId == request.sourceEntityId)
            {
                Fail(plan, CraftCompositionFailureCode.EntityGroupConflict,
                    $"目标与来源指向同一个太空实体 #{request.targetEntityId}，无法安全并入。");
                return plan;
            }
            if (targetHasEntity && sourceHasEntity && request.targetGroupId != request.sourceGroupId)
            {
                Fail(plan, CraftCompositionFailureCode.EntityGroupConflict,
                    $"两船分属不同太空编组（目标 #{request.targetGroupId} / 来源 #{request.sourceGroupId}）；" +
                    "永久并入后无法保持统一运动，请先统一编组或解除实体绑定。");
                return plan;
            }

            // ── 甲板归属：同图，原地转归目标（坐标不变）──
            var ordered = new List<DockCell>(sourceCells);
            ordered.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
            plan.transferredCells = ordered;

            // ── 根 Part / 接口换算到目标局部系 ──
            var targetPartIds = new HashSet<string>(StringComparer.Ordinal);
            if (request.targetInstalledParts != null)
                foreach (PartPlacement p in request.targetInstalledParts)
                    if (p != null && !string.IsNullOrEmpty(p.instanceId)) targetPartIds.Add(p.instanceId);
            targetPartIds.Add(ShipGeometry.HullPartId); // hull 为保留哨兵，不与真实 Part 冲突

            var sourceParts = new List<PartPlacement>();
            var sourcePartIndex = new Dictionary<string, PartPlacement>(StringComparer.Ordinal);
            if (request.sourceInstalledParts != null)
            {
                foreach (PartPlacement p in request.sourceInstalledParts)
                {
                    if (p == null) continue;
                    sourceParts.Add(p);
                    string id = p.instanceId ?? "";
                    if (id.Length > 0 && !sourcePartIndex.ContainsKey(id)) sourcePartIndex[id] = p;
                }
            }
            var usedPartIds = new HashSet<string>(targetPartIds, StringComparer.Ordinal);
            var newPartIds = new Dictionary<PartPlacement, string>();
            foreach (PartPlacement p in sourceParts)
            {
                string preferred = p.instanceId ?? "";
                string allocated = AllocateUniqueId(preferred, request.sourceCraftId, usedPartIds, "part");
                newPartIds[p] = allocated;
                if (!string.Equals(allocated, preferred, StringComparison.Ordinal))
                {
                    plan.renamedPartIds.Add((string.IsNullOrEmpty(preferred) ? "(空)" : preferred) + " → " + allocated);
                }
            }
            // 重命名映射按旧 id（首次出现）记录，供子件 parentPartId 修复。
            var partIdMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (PartPlacement p in sourceParts)
            {
                string oldId = p.instanceId ?? "";
                if (oldId.Length == 0) continue;
                if (!partIdMap.ContainsKey(oldId)) partIdMap[oldId] = newPartIds[p];
            }
            foreach (PartPlacement p in sourceParts)
            {
                bool isRoot = IsHullParent(p.parentPartId, sourcePartIndex);
                if (!isRoot && !sourcePartIndex.ContainsKey(p.parentPartId))
                {
                    // 父件引用缺失：按根件处理以免丢失该件；保持原 parentPartId 可能指向别的船，统一归到 hull。
                    isRoot = true;
                }
                PartPlacement copy = ClonePart(p);
                copy.instanceId = newPartIds[p];
                if (isRoot)
                {
                    copy.parentPartId = string.IsNullOrEmpty(p.parentPartId) ? "" : ShipGeometry.HullPartId;
                    copy.localPosition = ConvertLocalPoint(p.localPosition, plan.source, plan.target);
                    copy.localRotation = ConvertLocalRotation(p.localRotation, plan.source, plan.target);
                    copy.fineOffset = ConvertDirection(p.fineOffset, plan.source, plan.target);
                    if (!string.IsNullOrEmpty(p.parentPartId) && p.parentPartId != ShipGeometry.HullPartId)
                        plan.notes.Add($"来源 Part `{p.instanceId}` 的父件 `{p.parentPartId}` 不在已装件内，按船体根件换算。");
                }
                else
                {
                    copy.parentPartId = !string.IsNullOrEmpty(p.parentPartId) &&
                                        partIdMap.TryGetValue(p.parentPartId, out string? mapped) ? mapped : p.parentPartId;
                }
                plan.mergedParts.Add(copy);
            }

            // 接口：锚点/法线/上方向换算 + 重复 id 重命名。
            var usedInterfaceIds = new HashSet<string>(StringComparer.Ordinal);
            if (request.targetDockingInterfaces != null)
                foreach (CraftPartInterfaceDef iface in request.targetDockingInterfaces)
                    if (iface != null && !string.IsNullOrWhiteSpace(iface.id)) usedInterfaceIds.Add(iface.id);
            if (request.sourceDockingInterfaces != null)
            {
                foreach (CraftPartInterfaceDef iface in request.sourceDockingInterfaces)
                {
                    if (iface == null) continue;
                    CraftPartInterfaceDef copy = CloneInterface(iface);
                    string preferred = iface.id ?? "";
                    string allocated = AllocateUniqueId(preferred, request.sourceCraftId, usedInterfaceIds, "port");
                    copy.id = allocated;
                    if (!string.Equals(allocated, preferred, StringComparison.Ordinal))
                        plan.renamedInterfaceIds.Add((string.IsNullOrWhiteSpace(preferred) ? "(空)" : preferred) + " → " + allocated);
                    Vector3 local = new(iface.x, iface.y, iface.z);
                    Vector3 converted = ConvertLocalPoint(local, plan.source, plan.target);
                    copy.x = converted.X; copy.y = converted.Y; copy.z = converted.Z;
                    Vector3 normal = ConvertDirection(new Vector3(iface.normalX, iface.normalY, iface.normalZ), plan.source, plan.target);
                    copy.normalX = normal.X; copy.normalY = normal.Y; copy.normalZ = normal.Z;
                    Vector3 up = ConvertDirection(new Vector3(iface.upX, iface.upY, iface.upZ), plan.source, plan.target);
                    copy.upX = up.X; copy.upY = up.Y; copy.upZ = up.Z;
                    plan.mergedInterfaces.Add(copy);
                }
            }

            // ── hullBounds：包住目标与换算后的来源包围盒 ──
            plan.sourceOriginInTarget = ConvertLocalPoint(Vector3.Zero, plan.source, plan.target);
            ComputeMergedHullBounds(request.targetHullBounds, request.sourceHullBounds,
                plan.source.yawSteps - plan.target.yawSteps, plan.sourceOriginInTarget,
                out plan.mergedHullBounds, out plan.hullMin, out plan.hullMax);

            // ── 能力：显式/旧版回退并集 + 能力标签并集 ──
            CraftCapabilities targetEff = EffectiveCapabilities(request.targetCapabilities, request.targetKind,
                request.targetIsBaseCraft || request.sourceIsBaseCraft, out bool targetLegacy);
            CraftCapabilities sourceEff = EffectiveCapabilities(request.sourceCapabilities, request.sourceKind,
                request.sourceIsBaseCraft, out bool sourceLegacy);
            plan.mergedCapabilities = targetEff | sourceEff;
            if (targetLegacy || sourceLegacy)
                plan.notes.Add("旧版回退能力已并入显式集合（保留主图/停靠保护，不因并入丢失）。");
            plan.mergedCapabilityTags = MergeCapabilityTags(request.targetCapabilityTags, request.sourceCapabilityTags, plan.notes);
            plan.targetBecomesBaseCraft = request.targetIsBaseCraft || request.sourceIsBaseCraft;

            // ── 实体/编组：目标无实体时吸收来源绑定；否则保留目标。──
            if (!targetHasEntity && sourceHasEntity)
            {
                plan.targetEntityId = request.sourceEntityId;
                plan.targetGroupId = request.sourceGroupId;
                plan.adoptedSourceEntity = true;
                plan.notes.Add($"目标船原本没有太空实体，已吸收来源实体 #{request.sourceEntityId}（编组 #{request.sourceGroupId}）。");
            }
            else
            {
                plan.targetEntityId = request.targetEntityId;
                plan.targetGroupId = request.targetGroupId;
                if (targetHasEntity && sourceHasEntity)
                    plan.notes.Add($"两船同属编组 #{request.targetGroupId}；并入后目标保留实体 #{request.targetEntityId}，来源实体 #" +
                                   request.sourceEntityId + " 解除挂图（物理汇总需游戏内核对）。");
            }
            return plan;
        }

        private static bool IsHullParent(string parentPartId, Dictionary<string, PartPlacement> sourceParts)
            => string.IsNullOrEmpty(parentPartId) || parentPartId == ShipGeometry.HullPartId || !sourceParts.ContainsKey(parentPartId);

        private static void Fail(CraftCompositionPlan plan, CraftCompositionFailureCode code, string message)
            => plan.failures.Add(new CraftCompositionFailure { code = code, message = message });
    }
}
