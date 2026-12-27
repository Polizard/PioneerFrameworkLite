using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    /// <summary>主动工程分离纯核失败原因；每条都定位到格/Thing，供预览与拒绝提示直接显示。</summary>
    public enum CraftSeparationFailureCode
    {
        None = 0,
        InvalidRequest,
        EmptyOwnership,
        EmptySeeds,
        SeedNotOwned,
        WholeShipScope,
        ScopeOutOfBounds,
        MapTooLarge,
        CrossBoundaryThing,
        UnsupportedThing
    }

    public sealed class CraftSeparationFailure
    {
        public CraftSeparationFailureCode code;
        public string message = "";
        public DockCell cell;
        public bool hasCell;
        public string thingId = "";

        public override string ToString() => code + ": " + message;
    }

    /// <summary>
    /// 主动工程分离的纯核输入（阶段二 S02）：本船归属格 + 种子格 + 与归属格相交的 Thing 快照 + 预检拒绝项。
    /// 真实地形/屋顶/区划/停靠关系由运行时服务处理；本核只做范围识别与可迁移性判定。
    /// </summary>
    public sealed class CraftSeparationRequest
    {
        public string operationId = "";
        public int craftId = -1;
        public int mapId = -1;
        public int mapWidth;
        public int mapHeight;
        public CraftGridTransform source;
        public List<DockCell> ownedCells = new();
        public List<DockCell> seedCells = new();
        /// <summary>与 ownedCells 有交集的全部 Thing（非跨边界者）；范围外的 Thing 原样留在原船。</summary>
        public List<CraftMigrationThingInput> things = new();
        /// <summary>运行时预检得到的拒绝原因（不支持区划/区域等），原样并入失败列表。</summary>
        public List<CraftMigrationFailure> preflightFailures = new();
        public int margin = CraftSeparationCore.DefaultExtractMargin;
        public int minMapSize = CraftSeparationCore.MinIndependentMapSize;
        public int maxMapSide = CraftSeparationCore.MaxMapSide;
        public float sourceHullHeight = 4f;
    }

    /// <summary>
    /// 分离规划结果：分离范围（连通分量并集）、包围盒、新图尺寸与内容居中偏移、新船局部系（yaw 0，原点=新图中心）、
    /// 格映射与 Thing 映射。新图不旋转（真实建筑朝向保持原样），船体局部坐标通过 yaw/origin 换算到新船局部系。
    /// </summary>
    public sealed class CraftSeparationPlan
    {
        public string operationId = "";
        public int craftId = -1;
        public int mapId = -1;
        public CraftGridTransform source;
        public CraftGridTransform target;

        public List<DockCell> scopeCells = new();
        public List<DockCell> ownedCells = new();
        public int minX, minZ, maxX, maxZ;
        public int contentWidth, contentHeight;
        public int newMapWidth, newMapHeight;
        public int contentOffsetX, contentOffsetZ;
        /// <summary>旧图格 → 新图格：newCell = oldCell - mapOffset（纯平移，布局不旋转）。</summary>
        public int mapOffsetX, mapOffsetZ;

        public List<CraftMigrationCell> cells = new();
        public List<CraftMigrationThing> things = new();
        public Vector3 newCraftHullBounds = new(10f, 4f, 10f);
        public List<CraftSeparationFailure> failures = new();

        public bool Success => failures.Count == 0;

        public DockCell MapCell(DockCell sourceMapCell)
            => new(sourceMapCell.x - mapOffsetX, sourceMapCell.z - mapOffsetZ);

        public HashSet<DockCell> ScopeSet()
        {
            var set = new HashSet<DockCell>();
            foreach (DockCell c in scopeCells) set.Add(c);
            return set;
        }
    }

    /// <summary>一次分离的 Part/接口归属划分结果（纯核）。无法归属的明确列出并留在原船，不悄悄丢。</summary>
    public sealed class CraftSeparationPartSelection
    {
        public List<PartPlacement> movedParts = new();
        public List<PartPlacement> stayingParts = new();
        public List<CraftPartInterfaceDef> movedInterfaces = new();
        public List<CraftPartInterfaceDef> stayingInterfaces = new();
        /// <summary>根锚点落在分离范围内的根 Part 实例 ID（去重、稳定顺序）。</summary>
        public List<string> movedRootIds = new();
        /// <summary>根锚点不在本船归属格内、无法归属而留在原船的根 Part。</summary>
        public List<string> unattributedPartIds = new();
        public List<string> unattributedInterfaceIds = new();
        public List<string> notes = new();

        public int movedRootCount => movedRootIds.Count;
    }

    /// <summary>
    /// 主动工程分离纯核（阶段二 S02）：
    /// · 在本船归属格上做 4 邻域连通分量；种子（可多个）各自所在分量取并集；整船范围明确拒绝（正常拆建不自动分船）；
    /// · 几何/落地映射按“纯平移 + 新船局部系 yaw=0、原点=新图中心”计算：新图不旋转，建筑朝向保持原样；
    /// · 根锚点落在范围内的已装 Part / 对接接口随分离体走并换算到新船局部系（yaw/origin 换算），子件随根件；
    /// · Thing（建筑/Pawn/动物/物品）占地必须完整落在范围内，跨边界或校验器拒绝即失败；范围外的 Thing 不动。
    /// 运行时服务在同一份规划上执行地图/地形/Thing/区划迁移与归属重指派，失败整体回滚。
    /// </summary>
    public static class CraftSeparationCore
    {
        public const int DefaultExtractMargin = 4;
        public const int MinIndependentMapSize = 12;
        public const int MaxMapSide = 250;

        // ── 连通分量与范围 ──────────────────────────────────────────────────

        /// <summary>4 邻域连通分量；每分量与分量列表都按 (z,x) 稳定排序。</summary>
        public static List<List<DockCell>> ConnectedComponents(IEnumerable<DockCell>? cells)
        {
            var set = new HashSet<DockCell>();
            if (cells != null) foreach (DockCell c in cells) set.Add(c);
            var ordered = new List<DockCell>(set);
            ordered.Sort(CompareCell);
            var result = new List<List<DockCell>>();
            var visited = new HashSet<DockCell>();
            var queue = new Queue<DockCell>();
            foreach (DockCell start in ordered)
            {
                if (!visited.Add(start)) continue;
                var component = new List<DockCell>();
                queue.Clear();
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    DockCell cur = queue.Dequeue();
                    component.Add(cur);
                    var n1 = new DockCell(cur.x + 1, cur.z);
                    if (set.Contains(n1) && visited.Add(n1)) queue.Enqueue(n1);
                    var n2 = new DockCell(cur.x - 1, cur.z);
                    if (set.Contains(n2) && visited.Add(n2)) queue.Enqueue(n2);
                    var n3 = new DockCell(cur.x, cur.z + 1);
                    if (set.Contains(n3) && visited.Add(n3)) queue.Enqueue(n3);
                    var n4 = new DockCell(cur.x, cur.z - 1);
                    if (set.Contains(n4) && visited.Add(n4)) queue.Enqueue(n4);
                }
                component.Sort(CompareCell);
                result.Add(component);
            }
            result.Sort((a, b) => CompareCell(a[0], b[0]));
            return result;
        }

        /// <summary>
        /// 由种子格求分离范围（并集）；空归属/空种子/种子非本船/整船范围全部给出可读失败原因。
        /// 返回的格按 (z,x) 排序，便于预览与逐格映射的确定性。
        /// </summary>
        public static List<DockCell> FindConnectedScope(IEnumerable<DockCell>? ownedCells, IEnumerable<DockCell>? seedCells,
            out List<CraftSeparationFailure> failures)
        {
            failures = new List<CraftSeparationFailure>();
            var owned = new HashSet<DockCell>();
            if (ownedCells != null) foreach (DockCell c in ownedCells) owned.Add(c);
            if (owned.Count == 0)
            {
                failures.Add(Fail(CraftSeparationFailureCode.EmptyOwnership, "本船在当前地图上没有已归属甲板格，无法识别分离范围。"));
                return new List<DockCell>();
            }
            var seeds = new List<DockCell>();
            var seedSeen = new HashSet<DockCell>();
            if (seedCells != null)
            {
                foreach (DockCell s in seedCells)
                    if (seedSeen.Add(s)) seeds.Add(s);
            }
            if (seeds.Count == 0)
            {
                failures.Add(Fail(CraftSeparationFailureCode.EmptySeeds, "未选择目标结构（需要至少一个本船归属格作为种子）。"));
                return new List<DockCell>();
            }
            foreach (DockCell s in seeds)
            {
                if (owned.Contains(s)) continue;
                failures.Add(Fail(CraftSeparationFailureCode.SeedNotOwned,
                    $"种子格 ({s.x},{s.z}) 不是本船的归属甲板格，可能属于其他航天器或空地。", s));
            }
            if (failures.Count > 0) return new List<DockCell>();

            var scope = new HashSet<DockCell>();
            var queue = new Queue<DockCell>();
            foreach (DockCell seed in seeds)
            {
                if (!scope.Add(seed)) continue;
                queue.Clear();
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    DockCell cur = queue.Dequeue();
                    var n1 = new DockCell(cur.x + 1, cur.z);
                    if (owned.Contains(n1) && scope.Add(n1)) queue.Enqueue(n1);
                    var n2 = new DockCell(cur.x - 1, cur.z);
                    if (owned.Contains(n2) && scope.Add(n2)) queue.Enqueue(n2);
                    var n3 = new DockCell(cur.x, cur.z + 1);
                    if (owned.Contains(n3) && scope.Add(n3)) queue.Enqueue(n3);
                    var n4 = new DockCell(cur.x, cur.z - 1);
                    if (owned.Contains(n4) && scope.Add(n4)) queue.Enqueue(n4);
                }
            }
            if (scope.Count == owned.Count)
            {
                failures.Add(Fail(CraftSeparationFailureCode.WholeShipScope,
                    "分离范围覆盖整船，请先断开连接甲板或选择已断开结构。"));
                return new List<DockCell>();
            }
            var result = new List<DockCell>(scope);
            result.Sort(CompareCell);
            return result;
        }

        // ── 规划 ────────────────────────────────────────────────────────────

        public static CraftSeparationPlan Plan(CraftSeparationRequest? request)
        {
            var plan = new CraftSeparationPlan();
            if (request == null)
            {
                AddFailure(plan, new CraftSeparationFailure { code = CraftSeparationFailureCode.InvalidRequest, message = "缺少分离请求。" });
                return plan;
            }
            plan.operationId = request.operationId ?? "";
            plan.craftId = request.craftId;
            plan.mapId = request.mapId;
            plan.source = request.source;

            if (request.craftId <= 0)
            {
                AddFailure(plan, new CraftSeparationFailure { code = CraftSeparationFailureCode.InvalidRequest, message = "目标船籍无效。" });
                return plan;
            }
            if (request.margin < 0 || request.minMapSize <= 0 || request.maxMapSide <= 0)
            {
                AddFailure(plan, new CraftSeparationFailure
                {
                    code = CraftSeparationFailureCode.InvalidRequest,
                    message = "分离地图余量/尺寸参数无效。"
                });
                return plan;
            }

            var owned = new HashSet<DockCell>();
            if (request.ownedCells != null) foreach (DockCell c in request.ownedCells) owned.Add(c);
            var orderedOwned = new List<DockCell>(owned);
            orderedOwned.Sort(CompareCell);
            plan.ownedCells = orderedOwned;
            if (request.mapWidth > 0 && request.mapHeight > 0)
            {
                foreach (DockCell c in orderedOwned)
                {
                    if (c.x < 0 || c.z < 0 || c.x >= request.mapWidth || c.z >= request.mapHeight)
                    {
                        AddFailure(plan, new CraftSeparationFailure
                        {
                            code = CraftSeparationFailureCode.ScopeOutOfBounds, cell = c, hasCell = true,
                            message = $"本船归属格 ({c.x},{c.z}) 越出地图边界 {request.mapWidth}x{request.mapHeight}，归属数据异常，无法分离。"
                        });
                        return plan;
                    }
                }
            }

            List<DockCell> scope = FindConnectedScope(orderedOwned, request.seedCells, out List<CraftSeparationFailure> scopeFailures);
            if (scopeFailures.Count > 0)
            {
                foreach (CraftSeparationFailure f in scopeFailures) AddFailure(plan, f);
                return plan;
            }
            plan.scopeCells = scope;

            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (DockCell c in scope)
            {
                if (c.x < minX) minX = c.x;
                if (c.z < minZ) minZ = c.z;
                if (c.x > maxX) maxX = c.x;
                if (c.z > maxZ) maxZ = c.z;
            }
            plan.minX = minX; plan.minZ = minZ; plan.maxX = maxX; plan.maxZ = maxZ;
            plan.contentWidth = maxX - minX + 1;
            plan.contentHeight = maxZ - minZ + 1;
            plan.newMapWidth = Math.Max(plan.contentWidth + request.margin * 2, request.minMapSize);
            plan.newMapHeight = Math.Max(plan.contentHeight + request.margin * 2, request.minMapSize);
            if (plan.newMapWidth > request.maxMapSide || plan.newMapHeight > request.maxMapSide)
            {
                AddFailure(plan, new CraftSeparationFailure
                {
                    code = CraftSeparationFailureCode.MapTooLarge,
                    message = $"分离范围 {plan.contentWidth}x{plan.contentHeight} 对应的新图 {plan.newMapWidth}x{plan.newMapHeight} 超过上限 {request.maxMapSide}，不自动拆分/缩放。"
                });
                return plan;
            }
            // 内容在新图内居中（余量至少 margin），新船 yaw=0、原点=新图中心；真实建筑朝向不旋转。
            plan.contentOffsetX = (plan.newMapWidth - plan.contentWidth) / 2;
            plan.contentOffsetZ = (plan.newMapHeight - plan.contentHeight) / 2;
            plan.mapOffsetX = minX - plan.contentOffsetX;
            plan.mapOffsetZ = minZ - plan.contentOffsetZ;
            plan.target = new CraftGridTransform(plan.newMapWidth / 2, plan.newMapHeight / 2, 0);
            plan.newCraftHullBounds = new Vector3(plan.contentWidth,
                request.sourceHullHeight > 0.01f ? request.sourceHullHeight : 4f, plan.contentHeight);

            var scopeSet = plan.ScopeSet();
            foreach (DockCell c in scope)
                plan.cells.Add(new CraftMigrationCell { source = c, target = plan.MapCell(c) });

            // Thing：范围外的原样不动；与范围相交者必须完整落在范围内（否则拒绝，绝不裁剪）。
            if (request.things != null)
            {
                foreach (CraftMigrationThingInput? input in request.things)
                {
                    if (input == null) continue;
                    var footprint = new HashSet<DockCell>();
                    if (input.footprint != null)
                        foreach (DockCell c in input.footprint) footprint.Add(c);
                    if (footprint.Count == 0) footprint.Add(input.position);
                    footprint.Add(input.position);
                    bool intersects = false;
                    foreach (DockCell fc in footprint)
                        if (scopeSet.Contains(fc)) { intersects = true; break; }
                    if (!intersects) continue;

                    if (!input.migratable)
                    {
                        AddFailure(plan, new CraftSeparationFailure
                        {
                            code = CraftSeparationFailureCode.UnsupportedThing, thingId = input.thingId ?? "",
                            cell = input.position, hasCell = true,
                            message = string.IsNullOrEmpty(input.rejectReason)
                                ? $"Thing {input.thingId} 不允许安全迁移，已拒绝分离（范围内容保持原样）。"
                                : $"Thing {input.thingId} 不允许安全迁移：{input.rejectReason}"
                        });
                        continue;
                    }
                    DockCell bad = default;
                    bool crossing = false;
                    foreach (DockCell fc in footprint)
                    {
                        if (scopeSet.Contains(fc)) continue;
                        bad = fc;
                        crossing = true;
                        break;
                    }
                    if (crossing)
                    {
                        AddFailure(plan, new CraftSeparationFailure
                        {
                            code = CraftSeparationFailureCode.CrossBoundaryThing, thingId = input.thingId ?? "",
                            cell = bad, hasCell = true,
                            message = $"Thing {input.thingId} 的占地格 ({bad.x},{bad.z}) 跨出分离范围（建筑/物体同时在范围外甲板上），移动会裁剪或吞并，已拒绝。"
                        });
                        continue;
                    }
                    var targetFootprint = new List<DockCell>();
                    foreach (DockCell fc in footprint) targetFootprint.Add(plan.MapCell(fc));
                    targetFootprint.Sort(CompareCell);
                    var sourceFootprint = new List<DockCell>(footprint);
                    sourceFootprint.Sort(CompareCell);
                    DockCell targetPos = plan.MapCell(input.position);
                    plan.things.Add(new CraftMigrationThing
                    {
                        thingId = input.thingId ?? "",
                        sourcePosition = input.position,
                        targetPosition = targetPos,
                        sourceRotation = CraftMigrationCore.NormalizeYaw(input.rotation),
                        // 分离只做旧图→新图平移，地图朝向不旋转：建筑 Rot4 保持原样。
                        targetRotation = CraftMigrationCore.NormalizeYaw(input.rotation),
                        sourceFootprint = sourceFootprint,
                        targetFootprint = targetFootprint
                    });
                }
            }

            if (request.preflightFailures != null)
            {
                foreach (CraftMigrationFailure failure in request.preflightFailures)
                {
                    if (failure == null) continue;
                    AddFailure(plan, new CraftSeparationFailure
                    {
                        code = CraftSeparationFailureCode.UnsupportedThing,
                        message = failure.message ?? "预检拒绝。",
                        thingId = failure.thingId ?? "",
                        cell = new DockCell(failure.sourceX, failure.sourceZ),
                        hasCell = failure.sourceX != 0 || failure.sourceZ != 0
                    });
                }
            }
            return plan;
        }

        // ── Part / 接口归属 ─────────────────────────────────────────────────

        /// <summary>
        /// 按“根锚点是否落在分离范围内”划分已装 Part 与对接接口：
        /// 根件（父件为空/hull/不在已装件内）的局部位置换算为地图格作为锚点；同一根件链上的子件随根件；
        /// 根锚点落在范围内 → 随分离体走并换算到新船局部系（子件只保留相对父件的变换）；
        /// 根锚点不在范围内 → 留在原船；锚点根本不在本船归属格内 → 留在原船并在 notes 说明，不悄悄丢。
        /// </summary>
        public static CraftSeparationPartSelection SplitParts(
            IReadOnlyList<PartPlacement>? installedParts,
            IReadOnlyList<CraftPartInterfaceDef>? dockingInterfaces,
            IEnumerable<DockCell> scopeCells,
            CraftGridTransform source,
            CraftGridTransform target,
            int mapOffsetX,
            int mapOffsetZ,
            IEnumerable<DockCell>? ownedCells = null)
        {
            var selection = new CraftSeparationPartSelection();
            var scopeSet = new HashSet<DockCell>();
            if (scopeCells != null) foreach (DockCell c in scopeCells) scopeSet.Add(c);
            HashSet<DockCell>? ownedSet = null;
            if (ownedCells != null)
            {
                ownedSet = new HashSet<DockCell>();
                foreach (DockCell c in ownedCells) ownedSet.Add(c);
            }

            var parts = new List<PartPlacement>();
            var byId = new Dictionary<string, PartPlacement>(StringComparer.Ordinal);
            if (installedParts != null)
            {
                foreach (PartPlacement p in installedParts)
                {
                    if (p == null) continue;
                    parts.Add(p);
                    string id = p.instanceId ?? "";
                    if (id.Length > 0 && !byId.ContainsKey(id)) byId[id] = p;
                }
            }

            var rootOf = new Dictionary<PartPlacement, PartPlacement>();
            var rootUnresolved = new HashSet<PartPlacement>();
            foreach (PartPlacement p in parts)
            {
                ResolveRoot(p, byId, out PartPlacement root, out bool cycle);
                rootOf[p] = root;
                if (cycle) rootUnresolved.Add(p);
            }

            var rootMoves = new Dictionary<PartPlacement, bool>();
            var rootSeen = new HashSet<PartPlacement>();
            foreach (PartPlacement p in parts)
            {
                PartPlacement root = rootOf[p];
                if (!rootSeen.Add(root)) continue;
                if (rootUnresolved.Contains(root))
                {
                    rootMoves[root] = false;
                    selection.unattributedPartIds.Add(string.IsNullOrEmpty(root.instanceId) ? "(无 id 根件)" : root.instanceId);
                    selection.notes.Add($"Part `{root.instanceId}` 的父件引用成环，无法确定根锚点，随原船保留。");
                    continue;
                }
                DockCell anchor = AnchorCell(root.localPosition, source);
                if (scopeSet.Contains(anchor))
                {
                    rootMoves[root] = true;
                    selection.movedRootIds.Add(string.IsNullOrEmpty(root.instanceId) ? "(无 id 根件)" : root.instanceId);
                }
                else
                {
                    rootMoves[root] = false;
                    if (ownedSet != null && !ownedSet.Contains(anchor))
                    {
                        selection.unattributedPartIds.Add(string.IsNullOrEmpty(root.instanceId) ? "(无 id 根件)" : root.instanceId);
                        selection.notes.Add($"Part `{root.instanceId}` 的根锚点 ({anchor.x},{anchor.z}) 不在本船归属甲板内，无法归属分离体，随原船保留。");
                    }
                }
            }

            foreach (PartPlacement p in parts)
            {
                PartPlacement root = rootOf[p];
                bool moves = rootMoves.TryGetValue(root, out bool m) && m;
                PartPlacement copy = CraftCompositionCore.ClonePart(p);
                if (moves)
                {
                    if (ReferenceEquals(p, root))
                    {
                        copy.parentPartId = string.IsNullOrEmpty(p.parentPartId) ? "" : ShipGeometry.HullPartId;
                        Vector3 local = CraftCompositionCore.ConvertLocalPoint(p.localPosition, source, target, mapOffsetX, mapOffsetZ);
                        copy.localPosition = local;
                        copy.localRotation = CraftCompositionCore.ConvertLocalRotation(p.localRotation, source, target);
                        copy.fineOffset = CraftCompositionCore.ConvertDirection(p.fineOffset, source, target);
                    }
                    selection.movedParts.Add(copy);
                }
                else
                {
                    selection.stayingParts.Add(copy);
                }
            }

            if (dockingInterfaces != null)
            {
                foreach (CraftPartInterfaceDef iface in dockingInterfaces)
                {
                    if (iface == null) continue;
                    DockCell anchor = AnchorCell(new Vector3(iface.x, iface.y, iface.z), source);
                    if (scopeSet.Contains(anchor))
                    {
                        CraftPartInterfaceDef copy = CraftCompositionCore.CloneInterface(iface);
                        Vector3 local = CraftCompositionCore.ConvertLocalPoint(new Vector3(iface.x, iface.y, iface.z), source, target, mapOffsetX, mapOffsetZ);
                        copy.x = local.X; copy.y = local.Y; copy.z = local.Z;
                        Vector3 normal = CraftCompositionCore.ConvertDirection(new Vector3(iface.normalX, iface.normalY, iface.normalZ), source, target);
                        copy.normalX = normal.X; copy.normalY = normal.Y; copy.normalZ = normal.Z;
                        Vector3 up = CraftCompositionCore.ConvertDirection(new Vector3(iface.upX, iface.upY, iface.upZ), source, target);
                        copy.upX = up.X; copy.upY = up.Y; copy.upZ = up.Z;
                        selection.movedInterfaces.Add(copy);
                    }
                    else
                    {
                        selection.stayingInterfaces.Add(CraftCompositionCore.CloneInterface(iface));
                        if (ownedSet != null && !ownedSet.Contains(anchor))
                        {
                            string id = string.IsNullOrWhiteSpace(iface.id) ? "(无 id 接口)" : iface.id;
                            selection.unattributedInterfaceIds.Add(id);
                            selection.notes.Add($"对接接口 `{id}` 的锚点 ({anchor.x},{anchor.z}) 不在本船归属甲板内，无法归属分离体，随原船保留。");
                        }
                    }
                }
            }
            return selection;
        }

        /// <summary>由已装 Part 的实例 ID 求种子格（取该件所在根件的根锚点格）；找不到/成环给出可读原因。</summary>
        public static bool TryResolvePartSeed(IReadOnlyList<PartPlacement>? installedParts, string partInstanceId,
            CraftGridTransform source, out DockCell seed, out string rootInstanceId, out string reason)
        {
            seed = default;
            rootInstanceId = "";
            reason = "";
            if (installedParts == null || string.IsNullOrEmpty(partInstanceId))
            {
                reason = "未指定已装 Part 实例。";
                return false;
            }
            var byId = new Dictionary<string, PartPlacement>(StringComparer.Ordinal);
            PartPlacement? target = null;
            foreach (PartPlacement p in installedParts)
            {
                if (p == null) continue;
                string id = p.instanceId ?? "";
                if (id.Length == 0) continue;
                if (!byId.ContainsKey(id)) byId[id] = p;
                if (id == partInstanceId && target == null) target = p;
            }
            if (target == null)
            {
                reason = $"已装 Part `{partInstanceId}` 不在当前航天器中。";
                return false;
            }
            ResolveRoot(target, byId, out PartPlacement root, out bool cycle);
            if (cycle)
            {
                reason = $"Part `{partInstanceId}` 的父件引用成环，无法确定根锚点。";
                return false;
            }
            rootInstanceId = root.instanceId ?? "";
            seed = AnchorCell(root.localPosition, source);
            return true;
        }

        /// <summary>根件锚点：把局部米制位置四舍五入为局部格，再套用船体变换。</summary>
        public static DockCell AnchorCell(Vector3 localMeters, CraftGridTransform transform)
        {
            (int lx, int lz) = Rotate((int)MathF.Round(localMeters.X), (int)MathF.Round(localMeters.Z), transform.yawSteps);
            return new DockCell(transform.originX + lx, transform.originZ + lz);
        }

        /// <summary>本地格 → 地图格（与 CraftMigrationCore.RotateCell 一致；纯核本地实现避免测试链遗漏）。</summary>
        private static (int x, int z) Rotate(int x, int z, int yawSteps) => CraftMigrationCore.RotateCell(x, z, yawSteps);

        private static void ResolveRoot(PartPlacement part, Dictionary<string, PartPlacement> byId,
            out PartPlacement root, out bool cycle)
        {
            cycle = false;
            PartPlacement current = part;
            var seen = new HashSet<PartPlacement>();
            while (true)
            {
                if (!seen.Add(current)) { cycle = true; root = part; return; }
                string parentId = current.parentPartId ?? "";
                if (parentId.Length == 0 || parentId == ShipGeometry.HullPartId) break;
                if (!byId.TryGetValue(parentId, out PartPlacement? parent)) break; // 父件缺失/自定义 hull id：按根件处理
                current = parent;
            }
            root = current;
        }

        private static int CompareCell(DockCell a, DockCell b)
            => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x);

        private static CraftSeparationFailure Fail(CraftSeparationFailureCode code, string message, DockCell? cell = null)
            => new() { code = code, message = message, cell = cell ?? default, hasCell = cell.HasValue };

        private static void AddFailure(CraftSeparationPlan plan, CraftSeparationFailure failure)
        {
            if (plan.failures.Count >= 32) return;
            plan.failures.Add(failure);
        }
    }
}
