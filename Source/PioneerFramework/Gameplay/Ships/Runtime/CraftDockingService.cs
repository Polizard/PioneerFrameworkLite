using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    public enum CraftDockStatus
    {
        Rejected,
        Completed,
        AlreadyDocked
    }

    /// <summary>对接搜索结果（服务层包装：附带合成出来的主船/来船设计与原因）。</summary>
    public sealed class CraftDockingSearchResult
    {
        public bool success;
        public string message = "";
        public CraftRecord? host;
        public CraftRecord? visitor;
        public CraftRecord? hostCraft => host;
        public CraftRecord? visitorCraft => visitor;
        public CraftDesign? hostDesign;
        public CraftDesign? visitorDesign;
        public DockSearchResult search = new();
        public DockRequest request = new();
        public string designNote = "";
        public List<DockFailure> failures => search.failures;
        public List<DockCandidate> candidates => search.candidates;
        public DockCandidate? best => search.Best;
        public bool mechanicalAlternativeAvailable => search.mechanicalAlternativeAvailable;
    }

    /// <summary>对接方案（只含规划结果；不落任何世界改动，除必要时确保目标图归属组件已初始化）。</summary>
    public sealed class CraftDockingPlan
    {
        public bool success;
        public string message = "";
        public DockMode mode = DockMode.Traversable;
        public DockingMapMode mapMode = DockingMapMode.SeparateMaps;
        public DockCandidate? candidate;
        public DockMapPlan? mapPlan;
        public CraftRecord? host;
        public CraftRecord? visitor;
        public CraftRecord? keeper;
        public CraftRecord? mover;
        public Map? keeperMap;
        public Map? moverMap;
        public bool mirrored;
        public int jointWidth;
        public int jointHeight;
        public int hostJointOriginX;
        public int hostJointOriginZ;
        public int visitorJointOriginX;
        public int visitorJointOriginZ;
        public int visitorJointYawSteps;
        public List<DockCell> channelCells = new();
        public List<DockFailure> failures = new();
        public List<CraftMigrationFailure> migrationFailures = new();
        public bool mechanicalAlternativeAvailable;
        public bool mechanicalFallbackUsed;
    }

    public sealed class CraftDockResult
    {
        public CraftDockStatus status = CraftDockStatus.Rejected;
        public bool success;
        public string message = "";
        public string operationId = "";
        public int hostCraftId = -1;
        public int visitorCraftId = -1;
        public DockMode mode = DockMode.Traversable;
        public DockingMapMode mapMode = DockingMapMode.SeparateMaps;
        public DockTransferCapabilities capabilities = DockTransferCapabilities.None;
        public List<DockFailure> failures = new();
        public List<CraftMigrationFailure> migrationFailures = new();
        public bool mechanicalAlternativeAvailable;
        public int createdMapId = -1;
    }

    /// <summary>一条持久化的对接关系（谁和谁、什么模式、共享哪张图、通道建在哪些格、通道地形）。</summary>
    public sealed class CraftDockRelation : IExposable
    {
        public string operationId = "";
        public int hostCraftId = -1;
        public int visitorCraftId = -1;
        /// <summary>共享图的基准船籍（站或主船）。机械对接 = -1。</summary>
        public int keeperCraftId = -1;
        public DockMode mode = DockMode.Mechanical;
        public DockingMapMode mapMode = DockingMapsSeparate;
        public int mapId = -1;
        public int visitorOriginX;
        public int visitorOriginZ;
        public int visitorYawSteps;
        public string channelTerrainDefName = "";
        /// <summary>本次对接在共享图上新建的通道格（解除对接时只清理这些格，绝不动原主图甲板）。</summary>
        public List<IntVec3> createdChannelCells = new();

        public const DockingMapMode DockingMapsSeparate = DockingMapMode.SeparateMaps;

        public bool Involves(int craftId) => hostCraftId == craftId || visitorCraftId == craftId;

        public int PartnerOf(int craftId)
            => hostCraftId == craftId ? visitorCraftId : visitorCraftId == craftId ? hostCraftId : -1;

        public void ExposeData()
        {
            Scribe_Values.Look(ref operationId, "operationId", "");
            Scribe_Values.Look(ref hostCraftId, "hostCraftId", -1);
            Scribe_Values.Look(ref visitorCraftId, "visitorCraftId", -1);
            Scribe_Values.Look(ref keeperCraftId, "keeperCraftId", -1);
            Scribe_Values.Look(ref mode, "mode", DockMode.Mechanical);
            Scribe_Values.Look(ref mapMode, "mapMode", DockingMapMode.SeparateMaps);
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref visitorOriginX, "visitorOriginX", 0);
            Scribe_Values.Look(ref visitorOriginZ, "visitorOriginZ", 0);
            Scribe_Values.Look(ref visitorYawSteps, "visitorYawSteps", 0);
            Scribe_Values.Look(ref channelTerrainDefName, "channelTerrainDefName", "");
            Scribe_Collections.Look(ref createdChannelCells, "createdChannelCells", LookMode.Value);
            if (createdChannelCells == null) createdChannelCells = new List<IntVec3>();
        }
    }

    /// <summary>对接关系表（GameComponent，随存档持久化；RimWorld 自动实例化所有 GameComponent 子类）。</summary>
    public sealed class CraftDockingLedger : GameComponent
    {
        private List<CraftDockRelation> relations = new();

        public CraftDockingLedger(Game game) { }

        public static CraftDockingLedger? Instance => Current.Game?.GetComponent<CraftDockingLedger>();

        public static CraftDockingLedger Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftDockingLedger requires Current.Game.");
            CraftDockingLedger? ledger = game.GetComponent<CraftDockingLedger>();
            if (ledger == null)
            {
                ledger = new CraftDockingLedger(game);
                game.components.Add(ledger);
            }
            return ledger;
        }

        public IReadOnlyList<CraftDockRelation> Relations => relations;

        public CraftDockRelation? FindRelation(int craftId)
        {
            for (int i = 0; i < relations.Count; i++)
                if (relations[i] != null && relations[i].Involves(craftId)) return relations[i];
            return null;
        }

        public List<CraftDockRelation> FindAll(int craftId)
        {
            var list = new List<CraftDockRelation>();
            for (int i = 0; i < relations.Count; i++)
                if (relations[i] != null && relations[i].Involves(craftId)) list.Add(relations[i]);
            return list;
        }

        public void AddOrReplace(CraftDockRelation relation)
        {
            if (relation == null) return;
            relations.RemoveAll(r => r == null ||
                (r.hostCraftId == relation.hostCraftId && r.visitorCraftId == relation.visitorCraftId) ||
                (r.hostCraftId == relation.visitorCraftId && r.visitorCraftId == relation.hostCraftId));
            relations.Add(relation);
        }

        public bool RemoveRelation(CraftDockRelation? relation)
        {
            if (relation == null) return false;
            return relations.Remove(relation);
        }

        public int RemoveAll(Func<CraftDockRelation, bool> predicate)
        {
            if (predicate == null) return 0;
            return relations.RemoveAll(r => r != null && predicate(r));
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref relations, "pfCraftDockRelations", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                relations ??= new List<CraftDockRelation>();
                relations.RemoveAll(r => r == null);
            }
        }

        public override void StartedNewGame()
        {
            relations.Clear();
        }
    }

    /// <summary>读档/手动对账结果。</summary>
    public sealed class CraftReconcileReport
    {
        public List<string> issues = new();
        public int relationsChecked;
        public int craftsChecked;
        public int staleRelationsRepaired;
        public bool Ok => issues.Count == 0;
    }

    /// <summary>
    /// 离坞、对接、分离服务（交接稿 §5；验收 T09–T12）。
    ///
    /// 对外 API（UI/子模组可直接调用）：
    /// · Search(host, visitor, request) / BuildDockingDesign(craft) —— 由船籍+设计合成对接设计并找候选；
    /// · GetTransferCapabilities(candidate) —— 资源/人员互通能力（机械对接不含 Crew）；
    /// · PlanDock(host, visitor, request, allowJointMap) —— 只读规划（含站图/船图/联合图落位与通道检查）；
    /// · Dock(hostCraftId, visitorCraftId, request, allowJointMap, operationId) —— 执行对接；
    /// · Undock(craftId, operationId) / LeaveDock —— 分离/离坞（非主图船按当前归属提取到独立图，主图/站图保留）；
    /// · Reconcile() / ReconcileAndRepair() —— 读档核对（mapId/origin/yaw/归属/对接关系），修复明显失效关系。
    ///
    /// 主图优先级（§5.3）：
    /// 1) 站参与时只用站图（谁在 host 角色都一样）：先按原候选检查，失败依次尝试其他候选；不自动扩图/重建站图；
    /// 2) 两艘普通船：先主船图，再镜像而来船图（保留来船图、主船搬入），都放不下且 allowJointMap 时按实际甲板+通道新建联合图；
    /// 3) 机械对接不迁移、不共享地图，只记录 dockedWithCraftId/dockMode；可通行失败不会静默变机械（除非 request.allowMechanicalFallback）。
    /// </summary>
    public static class CraftDockingService
    {
        public const int JointMapMargin = 4;
        public const int MaxMapSide = 250;

        // ── 设计合成 ─────────────────────────────────────────────────────────

        /// <summary>
        /// **通用对接接口登记**（2026-12-28）：给 CraftRecord 添加/替换一个 Docking 接口（不要求船有地图/designId）。
        /// 只写公开的 `craft.dockingInterfaces`；不改船体其它字段。位置/法线为船体局部米制坐标（+Y 为船体上向，
        /// 法线为接口朝外方向；无地图的机械对接用 hullBounds + 这些接口即可被 `BuildDockingDesign` 合成）。
        /// 调用方负责先给 `craft.hullBounds` 一个能包住接口的包围盒（接口位置应落在表面附近）。
        /// 返回实际写入的接口（找不到/参数非法返回 null；不静默用默认值）。
        /// </summary>
        public static CraftPartInterfaceDef? AddDockingInterface(CraftRecord craft, string id,
            System.Numerics.Vector3 localPosition, System.Numerics.Vector3 normal, System.Numerics.Vector3 up,
            float width = 2f, float height = 2f,
            float channelMinLength = 0.5f, float channelMaxLength = 6f,
            bool supportsTraversable = false, bool supportsMechanical = true,
            bool sharePower = false, bool shareFuel = false, bool shareCargo = false)
        {
            if (craft == null || string.IsNullOrWhiteSpace(id)) return null;
            if (!(width > 0f) || !(height > 0f) || !(channelMinLength > 0f) || !(channelMaxLength >= channelMinLength)) return null;
            if (normal.LengthSquared() < 1e-8f || up.LengthSquared() < 1e-8f) return null;
            if (craft.dockingInterfaces == null) craft.dockingInterfaces = new List<CraftPartInterfaceDef>();
            craft.dockingInterfaces.RemoveAll(x => x == null || x.id == id);
            System.Numerics.Vector3 n = System.Numerics.Vector3.Normalize(normal);
            System.Numerics.Vector3 u = up - n * System.Numerics.Vector3.Dot(up, n);
            if (u.LengthSquared() < 1e-8f) u = System.Numerics.Vector3.Cross(n, System.Numerics.Vector3.UnitY);
            if (u.LengthSquared() < 1e-8f) u = System.Numerics.Vector3.UnitZ;
            u = System.Numerics.Vector3.Normalize(u);
            var iface = new CraftPartInterfaceDef
            {
                id = id,
                kind = CraftMountKind.Docking,
                x = localPosition.X, y = localPosition.Y, z = localPosition.Z,
                normalX = n.X, normalY = n.Y, normalZ = n.Z,
                upX = u.X, upY = u.Y, upZ = u.Z,
                width = width, height = height,
                channelMinLength = channelMinLength, channelMaxLength = channelMaxLength,
                supportsTraversable = supportsTraversable, supportsMechanical = supportsMechanical,
                sharePower = sharePower, shareFuel = shareFuel, shareCargo = shareCargo
            };
            craft.dockingInterfaces.Add(iface);
            return iface;
        }

        /// <summary>
        /// **机械对接便捷入口**（2026-12-28）：明确以 `DockMode.Mechanical`（不迁移、不共享地图、不开放跨图步行）
        /// 调用既有 `Dock`；不静默降级/升级模式。返回 `Dock` 原始结果（成功/拒绝原因/operationId 可追溯）。
        /// 两艘无地图编队只要 `hullBounds` 与双方 Docking 接口满足几何条件即可对接（记录关系由 `CraftDockingLedger` 持久化）。
        /// </summary>
        public static CraftDockResult DockMechanical(int hostCraftId, int visitorCraftId, string? operationId = null)
        {
            var request = new DockRequest { mode = DockMode.Mechanical, allowMechanicalFallback = false };
            return Dock(hostCraftId, visitorCraftId, request, allowJointMap: false, operationId: operationId);
        }

        /// <summary>
        /// 合成对接用 CraftDesign：优先 craft.designId 的保存设计（hull/Part 接口）；缺设计/站体时用
        /// record.hullBounds + record.dockingInterfaces + record.installedParts 构造临时设计。
        /// 已安装外部 Part（installedParts）是实际物理状态，存在时覆盖设计草稿里的 Part 列表。
        /// </summary>
        public static CraftDesign? BuildDockingDesign(CraftRecord craft, out string note)
        {
            note = "";
            if (craft == null) { note = "无船籍。"; return null; }
            CraftDesign? design = null;
            if (!string.IsNullOrEmpty(craft.designId))
            {
                design = CraftDesignStore.Instance?.GetCopy(craft.designId);
                if (design == null) note = $"船 {craft.name} 的设计 {craft.designId} 不在设计库，改用船籍记录构造临时设计。";
            }
            if (design == null)
            {
                design = new CraftDesign
                {
                    designId = "",
                    name = craft.name,
                    kind = craft.kind,
                    hull = new CraftHullSpec
                    {
                        instanceId = ShipGeometry.HullPartId,
                        defName = "",
                        bounds = craft.hullBounds,
                        hasMap = craft.mapId >= 0 || craft.hullBounds.X > 0f,
                        interfaces = new List<CraftPartInterfaceDef>()
                    }
                };
            }
            if (design.hull == null)
                design.hull = new CraftHullSpec { instanceId = ShipGeometry.HullPartId, bounds = craft.hullBounds };
            if (design.hull.bounds.LengthSquared() < 1e-8f && craft.hullBounds.LengthSquared() > 1e-8f)
                design.hull.bounds = craft.hullBounds;
            if (design.hull.interfaces == null) design.hull.interfaces = new List<CraftPartInterfaceDef>();
            // 船籍记录的对接接口（站/船都可由子模组或调试夹具登记）合并进船体接口；设计里已有的同 id 不重复。
            foreach (CraftPartInterfaceDef iface in craft.dockingInterfaces)
            {
                if (iface == null) continue;
                if (!design.hull.interfaces.Any(x => x != null && x.id == iface.id))
                    design.hull.interfaces.Add(iface);
            }
            if (craft.installedParts != null && craft.installedParts.Count > 0)
            {
                design.parts = new List<PartPlacement>();
                foreach (PartPlacement p in craft.installedParts)
                    if (p != null) design.parts.Add(p.Clone());
            }
            return design;
        }

        // ── 搜索与能力 ───────────────────────────────────────────────────────

        public static CraftDockingSearchResult Search(CraftRecord host, CraftRecord visitor, DockRequest? request = null)
            => Search(host, visitor, request, CraftPartCatalog.TryLookup);

        public static CraftDockingSearchResult Search(CraftRecord host, CraftRecord visitor, DockRequest? request,
            CraftPartShapeLookup? lookup)
        {
            var result = new CraftDockingSearchResult { host = host, visitor = visitor };
            request ??= new DockRequest { mode = DockMode.Traversable };
            result.request = request;
            if (host == null || visitor == null || host.craftId == visitor.craftId)
            {
                result.message = "主船/来船无效或为同一艘船。";
                return result;
            }
            CraftDesign? hostDesign = BuildDockingDesign(host, out string n1);
            CraftDesign? visitorDesign = BuildDockingDesign(visitor, out string n2);
            result.hostDesign = hostDesign;
            result.visitorDesign = visitorDesign;
            result.designNote = (n1 + " " + n2).Trim();
            if (hostDesign == null || visitorDesign == null)
            {
                result.message = "无法构造对接设计：" + result.designNote;
                return result;
            }
            result.search = DockPlanner.Search(hostDesign, "host", visitorDesign, "visitor", request, lookup);
            result.success = result.search.candidates.Count > 0;
            if (result.success)
                result.message = $"找到 {result.search.candidates.Count} 个对接候选。";
            else if (result.search.failures.Count > 0)
                result.message = result.search.failures[0].message;
            else
                result.message = "没有满足条件的对接候选（接口/姿态/通道/碰撞）。";
            return result;
        }

        /// <summary>
        /// 接口给出的资源/人员互通能力（双方接口能力的交集）。机械对接不开放跨图步行，因此不含 Crew。
        /// 资源是否真的合并/转移由子模组按此能力决定；本服务不会把站/船的全部资源自动合并。
        /// </summary>
        public static DockTransferCapabilities GetTransferCapabilities(DockCandidate? candidate)
        {
            if (candidate == null || candidate.hostInterface == null || candidate.visitorInterface == null)
                return DockTransferCapabilities.None;
            DockTransferCapabilities caps = candidate.hostInterface.Transfers & candidate.visitorInterface.Transfers;
            if (!candidate.traversable) caps &= ~DockTransferCapabilities.Crew;
            return caps;
        }

        // ── 规划 ────────────────────────────────────────────────────────────

        /// <summary>
        /// 规划对接（可能为确保目标图归属组件而初始化基准船籍，但不迁移任何船/格）。
        /// request.mode=Traversable 且只有机械可行时：除非 request.allowMechanicalFallback，否则返回失败并带机械可行提示。
        /// </summary>
        public static CraftDockingPlan PlanDock(CraftRecord host, CraftRecord visitor, DockRequest? request = null,
            bool allowJointMap = false, CraftPartShapeLookup? lookup = null)
        {
            var plan = new CraftDockingPlan { host = host, visitor = visitor };
            var registry = CraftRegistry.Instance;
            if (registry == null || Current.Game == null) { plan.message = "不在游戏内，无法规划对接。"; return plan; }
            if (host == null || visitor == null || host.craftId == visitor.craftId)
            {
                plan.message = "主船/来船无效或为同一艘船。";
                return plan;
            }
            request ??= new DockRequest { mode = DockMode.Traversable };
            plan.mode = request.mode;
            CraftDockingSearchResult search = Search(host, visitor, request, lookup ?? CraftPartCatalog.TryLookup);
            plan.failures = search.search.failures;
            plan.mechanicalAlternativeAvailable = search.search.mechanicalAlternativeAvailable;
            plan.mechanicalFallbackUsed = search.search.usedMechanicalFallback;
            if (!search.success || search.best == null)
            {
                plan.message = request.mode == DockMode.Traversable && search.search.mechanicalAlternativeAvailable
                    ? "没有满足可通行条件的对接方案；机械对接可行，但不会静默改成机械对接（请明确选择机械对接或允许降级）。"
                    : search.message;
                return plan;
            }
            DockCandidate candidate = search.best;
            if (request.mode == DockMode.Traversable && !candidate.traversable && !search.search.usedMechanicalFallback)
            {
                // 理论上 Search 已在可通行成功时清掉机械候选；这里防御：玩家要求通行就不能给机械方案。
                plan.message = "没有满足可通行条件的对接方案（不静默降级为机械对接）。";
                return plan;
            }
            bool mechanical = request.mode == DockMode.Mechanical || search.search.usedMechanicalFallback || !candidate.traversable;
            plan.candidate = candidate;
            if (mechanical)
            {
                plan.mode = DockMode.Mechanical;
                plan.mapMode = DockingMapMode.SeparateMaps;
                plan.success = true;
                plan.message = search.search.usedMechanicalFallback
                    ? "可通行不可行，已按调用方明确允许降级为机械对接（各自保留地图、不开放跨图步行）。"
                    : "机械对接可行：各自保留地图、不开放跨图步行、不迁移/不共享地图。";
                return plan;
            }
            plan.mode = DockMode.Traversable;

            Map? hostMap = CraftRegistry.FindMap(host.mapId);
            Map? visitorMap = CraftRegistry.FindMap(visitor.mapId);
            if (hostMap == null || visitorMap == null)
            {
                plan.message = "可通行对接需要主船与来船都在已加载的地图上。";
                return plan;
            }
            if (hostMap == visitorMap)
            {
                plan.message = "两船已在同一张地图上；无需再次迁移（若已对接请先分离）。";
                return plan;
            }

            // 阶段二：主图保护由能力判定（显式能力 / 旧版站回退 / 子模组改造），不再直接依赖 kind 标签。
            // 同时保留旧行为：若某图的主图基准船有 PrimaryMapKeeper，则该图上的船也不被当作可随意迁移的普通船。
            bool hostIsStation = MapHasPrimaryKeeper(host, hostMap, registry);
            bool visitorIsStation = MapHasPrimaryKeeper(visitor, visitorMap, registry);

            var failureBag = new List<DockFailure>();
            // 依次尝试候选（按物理搜索得分序）：优先满足主图优先级，再试其他接口/姿态。
            foreach (DockCandidate cand in search.search.candidates)
            {
                if (!cand.traversable) continue;
                // 1) 保留主船图（站优先 / 普通船先主船图）。若来船是站而主船不是，则不能占来船站图，跳过。
                if (!(visitorIsStation && !hostIsStation) && TryPlanIntoExisting(plan, cand, keeper: host, mover: visitor,
                        keeperMap: hostMap, moverMap: visitorMap, mirrored: false, failureBag))
                    return plan;
                // 2) 保留来船图（镜像）：来船是站时必须走这里；两普通船在主船图放不下时再试来船图。
                if (!hostIsStation && TryPlanIntoExisting(plan, cand, keeper: visitor, mover: host,
                        keeperMap: visitorMap, moverMap: hostMap, mirrored: true, failureBag))
                    return plan;
                // 3) 两艘普通船且允许合图：按实际甲板+通道范围新建联合图（站不迁移，不参与合图）。
                if (allowJointMap && !hostIsStation && !visitorIsStation &&
                    TryPlanJoint(plan, cand, host, visitor, hostMap, visitorMap, failureBag))
                    return plan;
            }

            plan.failures = failureBag.Count > 0 ? failureBag : search.search.failures;
            string detail = failureBag.Count > 0 ? failureBag[0].message : "没有可落位的候选接口/姿态。";
            plan.message = "现有地图放不下来船，且不会自动扩图/重建：" + detail +
                           (allowJointMap || hostIsStation || visitorIsStation ? "" : "（可尝试 allowJointMap 或机械对接）");
            if (hostIsStation || visitorIsStation) plan.message += " 站图不足时可尝试其他接口，或由接口允许时选择机械对接。";
            return plan;
        }

        private static bool TryPlanIntoExisting(CraftDockingPlan plan, DockCandidate candidate, CraftRecord keeper,
            CraftRecord mover, Map keeperMap, Map moverMap, bool mirrored, List<DockFailure> failureBag)
        {
            MapComponent_CraftOwnership? keeperComp = PrepareKeeperOwnership(keeper, keeperMap);
            MapComponent_CraftOwnership? moverComp = moverMap.GetComponent<MapComponent_CraftOwnership>();
            if (moverComp != null) moverComp.EnsureInitialized();
            if (keeperComp == null || moverComp == null)
            {
                failureBag.Add(new DockFailure { code = DockFailureCode.NoMapSpace, message = "源图/目标图归属组件不可用。" });
                return false;
            }
            List<DockCell> moverLocal = LocalCells(mover, moverComp);
            if (moverLocal.Count == 0)
            {
                failureBag.Add(new DockFailure { code = DockFailureCode.NoMapSpace, message = $"船 {mover.name} 没有已归属甲板格，无法迁入共享图。" });
                return false;
            }
            List<DockCell> keeperBlocked = CraftMapMigration.CollectBlockedCells(keeperMap, keeperComp, false);
            List<DockCell> channelBlocked = CollectChannelBlocked(keeperMap, keeperComp, keeper.craftId);
            DockCandidate mapCandidate = mirrored
                ? CraftDockingFrame.ToMapFrame(CraftDockingFrame.Mirror(candidate), keeper.yawSteps)
                : CraftDockingFrame.ToMapFrame(candidate, keeper.yawSteps);
            DockMapPlan mapPlan = DockMapPlanner.PlanIntoExistingMap(mapCandidate, keeperMap.Size.x, keeperMap.Size.z,
                keeper.originX, keeper.originZ, keeperBlocked, moverLocal, channelBlocked);
            if (!mapPlan.success)
            {
                if (mapPlan.failure != null) failureBag.Add(mapPlan.failure);
                return false;
            }
            // 通道必须真实连通双方甲板；否则不算可通行。
            if (!ValidateChannelOnExistingMap(keeperMap, keeperComp, keeper.craftId, mover.craftId, mapPlan, out DockFailure? chFailure))
            {
                if (chFailure != null) failureBag.Add(chFailure);
                return false;
            }
            plan.success = true;
            plan.mapMode = DockingMapMode.ReuseExistingMap;
            plan.candidate = candidate;
            plan.mapPlan = mapPlan;
            plan.keeper = keeper;
            plan.mover = mover;
            plan.keeperMap = keeperMap;
            plan.moverMap = moverMap;
            plan.mirrored = mirrored;
            plan.channelCells = mapPlan.channelCells;
            plan.message = mirrored
                ? $"保留来船 {keeper.name} 的地图：主船 {mover.name} 迁入（{mapPlan.visitorOriginX},{mapPlan.visitorOriginZ}，yaw {mapPlan.yawSteps}）。"
                : $"保留主船 {keeper.name} 的地图：来船 {mover.name} 迁入（{mapPlan.visitorOriginX},{mapPlan.visitorOriginZ}，yaw {mapPlan.yawSteps}）。";
            return true;
        }

        private static bool TryPlanJoint(CraftDockingPlan plan, DockCandidate candidate, CraftRecord host, CraftRecord visitor,
            Map hostMap, Map visitorMap, List<DockFailure> failureBag)
        {
            MapComponent_CraftOwnership? hostComp = hostMap.GetComponent<MapComponent_CraftOwnership>();
            MapComponent_CraftOwnership? visitorComp = visitorMap.GetComponent<MapComponent_CraftOwnership>();
            if (hostComp != null) hostComp.EnsureInitialized();
            if (visitorComp != null) visitorComp.EnsureInitialized();
            if (hostComp == null || visitorComp == null)
            {
                failureBag.Add(new DockFailure { code = DockFailureCode.NoMapSpace, message = "合图预检：源图归属组件不可用。" });
                return false;
            }
            List<DockCell> hostLocal = LocalCells(host, hostComp);
            List<DockCell> visitorLocal = LocalCells(visitor, visitorComp);
            if (hostLocal.Count == 0 || visitorLocal.Count == 0)
            {
                failureBag.Add(new DockFailure { code = DockFailureCode.NoMapSpace, message = "合图预检：至少一艘船没有已归属甲板格。" });
                return false;
            }
            DockMapPlan joint = DockMapPlanner.PlanJointMap(candidate, hostLocal, visitorLocal, JointMapMargin);
            if (!joint.success || joint.failure != null)
            {
                if (joint.failure != null) failureBag.Add(joint.failure);
                return false;
            }
            if (joint.jointWidth > MaxMapSide || joint.jointHeight > MaxMapSide)
            {
                failureBag.Add(new DockFailure
                {
                    code = DockFailureCode.JointMapTooLarge,
                    message = $"联合图 {joint.jointWidth}x{joint.jointHeight} 超过上限 {MaxMapSide}，不做超大合图。"
                });
                return false;
            }
            // 通道连通性：主机局部格 → 联合图格；来船落位格来自 PlanJointMap。
            var hostJointCells = new HashSet<DockCell>();
            foreach (DockCell local in hostLocal)
                hostJointCells.Add(new DockCell(joint.hostOriginX + local.x, joint.hostOriginZ + local.z));
            if (!CraftMigrationCore.AreChannelCellsConnected(hostJointCells, joint.visitorTargetCells, joint.channelCells))
            {
                failureBag.Add(new DockFailure
                {
                    code = DockFailureCode.ChannelBlocked,
                    message = "合图预检：对接通道取整后未能连通主船与来船甲板。"
                });
                return false;
            }
            plan.success = true;
            plan.mapMode = DockingMapMode.NewJointMap;
            plan.candidate = candidate;
            plan.keeper = host;
            plan.mover = visitor;
            plan.keeperMap = null;
            plan.moverMap = null;
            plan.mirrored = false;
            plan.jointWidth = joint.jointWidth;
            plan.jointHeight = joint.jointHeight;
            plan.hostJointOriginX = joint.hostOriginX;
            plan.hostJointOriginZ = joint.hostOriginZ;
            plan.visitorJointOriginX = joint.visitorJointOriginX;
            plan.visitorJointOriginZ = joint.visitorJointOriginZ;
            plan.visitorJointYawSteps = joint.yawSteps;
            plan.channelCells = joint.channelCells;
            plan.message = $"两船现有图都放不下对方：新建联合图 {joint.jointWidth}x{joint.jointHeight}（按实际甲板+通道+{JointMapMargin}格边距）。";
            return true;
        }

        private static MapComponent_CraftOwnership? PrepareKeeperOwnership(CraftRecord keeper, Map keeperMap)
        {
            MapComponent_CraftOwnership? comp = keeperMap.GetComponent<MapComponent_CraftOwnership>();
            if (comp != null) { comp.EnsureInitialized(); return comp; }
            if (CraftRegistry.Instance?.GetBaseCraft(keeperMap) == null) keeper.isBaseCraft = true;
            CraftOwnershipService.GetOrAdd(keeperMap);
            return keeperMap.GetComponent<MapComponent_CraftOwnership>();
        }

        /// <summary>
        /// 阶段二兼容旧行为的主图保护判定：船本身有 PrimaryMapKeeper，或其所在图的主图基准船有该能力。
        /// 旧的 kind==Station / GetStationOnMap 分支由此取代；旧存档站经旧版回退仍得到相同保护。
        /// </summary>
        private static bool MapHasPrimaryKeeper(CraftRecord craft, Map? map, CraftRegistry registry)
        {
            if (CraftCapabilityService.Has(craft, CraftCapabilities.PrimaryMapKeeper)) return true;
            if (map == null) return false;
            CraftRecord? baseCraft = registry.GetBaseCraft(map);
            return baseCraft != null && CraftCapabilityService.Has(baseCraft, CraftCapabilities.PrimaryMapKeeper);
        }

        private static List<DockCell> LocalCells(CraftRecord craft, MapComponent_CraftOwnership comp)
        {
            var list = new List<DockCell>();
            foreach (IntVec3 c in comp.GetCells(craft.craftId))
            {
                (int x, int z) = CraftMapMath.InverseRotateCell(c.x - craft.originX, c.z - craft.originZ, craft.yawSteps);
                list.Add(new DockCell(x, z));
            }
            list.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
            return list;
        }

        private static List<DockCell> CollectChannelBlocked(Map map, MapComponent_CraftOwnership comp, int keeperCraftId)
        {
            var set = new HashSet<DockCell>();
            int sx = map.Size.x, sz = map.Size.z;
            for (int z = 0; z < sz; z++)
            {
                for (int x = 0; x < sx; x++)
                {
                    var c = new IntVec3(x, 0, z);
                    int owner = comp.GetOwnerCraftId(c);
                    if (owner > 0 && owner != keeperCraftId) { set.Add(new DockCell(x, z)); continue; }
                    if (map.roofGrid.RoofAt(c) != null) { set.Add(new DockCell(x, z)); continue; }
                    if (owner <= 0 && !SpaceTerrainUtility.IsSpaceFloor(map.terrainGrid.TerrainAt(c))) set.Add(new DockCell(x, z));
                }
            }
            foreach (Thing t in map.listerThings.AllThings)
            {
                if (t == null || t.Destroyed || !t.Spawned || t.Map != map) continue;
                if (t.def.category == ThingCategory.Mote || t.def.category == ThingCategory.Projectile) continue;
                foreach (IntVec3 c in t.OccupiedRect().Cells) set.Add(new DockCell(c.x, c.z));
            }
            return set.ToList();
        }

        private static bool ValidateChannelOnExistingMap(Map map, MapComponent_CraftOwnership comp, int keeperCraftId,
            int moverCraftId, DockMapPlan plan, out DockFailure? failure)
        {
            failure = null;
            if (plan.channelCells.Count == 0)
            {
                failure = new DockFailure { code = DockFailureCode.ChannelBlocked, message = "可通行对接没有产生任何可步行通道格。" };
                return false;
            }
            var targetSet = new HashSet<DockCell>(plan.visitorTargetCells);
            foreach (DockCell cell in plan.channelCells)
            {
                if (cell.x < 0 || cell.z < 0 || cell.x >= map.Size.x || cell.z >= map.Size.z)
                {
                    failure = new DockFailure { code = DockFailureCode.HostMapOutOfBounds, position = new System.Numerics.Vector3(cell.x, 0f, cell.z), message = $"通道格 {cell} 越界。" };
                    return false;
                }
                if (targetSet.Contains(cell)) continue;
                var v = new IntVec3(cell.x, 0, cell.z);
                int owner = comp.GetOwnerCraftId(v);
                if (owner == keeperCraftId) continue;
                if (owner > 0)
                {
                    failure = new DockFailure
                    {
                        code = DockFailureCode.ChannelBlocked, position = new System.Numerics.Vector3(cell.x, 0f, cell.z),
                        message = $"通道格 {cell} 被其他船（craftId={owner}）占用。"
                    };
                    return false;
                }
                if (v.GetThingList(map).Count != 0 || map.roofGrid.RoofAt(v) != null ||
                    !SpaceTerrainUtility.IsSpaceFloor(map.terrainGrid.TerrainAt(v)))
                {
                    failure = new DockFailure
                    {
                        code = DockFailureCode.ChannelBlocked, position = new System.Numerics.Vector3(cell.x, 0f, cell.z),
                        message = $"通道格 {cell} 被建筑/屋顶/非空地形占用，无法铺出可步行通道。"
                    };
                    return false;
                }
            }
            // 连通性：主船甲板 ↔ 通道 ↔ 来船落位甲板。
            var keeperCells = new List<DockCell>();
            foreach (IntVec3 c in comp.GetCells(keeperCraftId)) keeperCells.Add(new DockCell(c.x, c.z));
            if (!CraftMigrationCore.AreChannelCellsConnected(keeperCells, plan.visitorTargetCells, plan.channelCells))
            {
                failure = new DockFailure
                {
                    code = DockFailureCode.ChannelBlocked,
                    message = "通道格取整后没有把主船甲板与来船落位甲板连通（不是真可通行）。"
                };
                return false;
            }
            return true;
        }

        private static TerrainDef? PickChannelTerrain(Map map, int keeperCraftId)
        {
            if (map == null) return null;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp != null)
            {
                foreach (IntVec3 c in comp.GetCells(keeperCraftId))
                {
                    TerrainDef terrain = map.terrainGrid.TerrainAt(c);
                    if (SpaceTerrainUtility.HasDeckFloor(terrain) && terrain.passability != Traversability.Impassable)
                        return terrain;
                }
            }
            TerrainDef? fallback = DefDatabase<TerrainDef>.GetNamedSilentFail("PFL_ShipDeck")
                ?? DefDatabase<TerrainDef>.GetNamedSilentFail("PFL_ShipFloor")
                ?? DefDatabase<TerrainDef>.GetNamedSilentFail("Concrete")
                ?? DefDatabase<TerrainDef>.GetNamedSilentFail("MetalTile");
            if (fallback != null && fallback.passability != Traversability.Impassable) return fallback;
            return null;
        }

        // ── 执行对接 ─────────────────────────────────────────────────────────

        /// <summary>
        /// 执行对接。operationId 可留空（按当前船/图/落点生成稳定的）；成功后同一操作 ID 重试返回 AlreadyDocked/AlreadyCompleted。
        /// allowJointMap=true 才允许两艘普通船在双方现有图都放不下时新建联合图；站永不迁移。
        /// </summary>
        public static CraftDockResult Dock(int hostCraftId, int visitorCraftId, DockRequest? request = null,
            bool allowJointMap = false, string? operationId = null)
        {
            var result = new CraftDockResult { hostCraftId = hostCraftId, visitorCraftId = visitorCraftId };
            var registry = CraftRegistry.Instance;
            if (registry == null || Current.Game == null) { result.message = "不在游戏内，无法对接。"; return result; }
            CraftRecord? host = registry.Get(hostCraftId);
            CraftRecord? visitor = registry.Get(visitorCraftId);
            if (host == null || visitor == null || host == visitor)
            {
                result.message = "主船/来船不存在或为同一艘船。";
                return result;
            }
            if (host.dockedWithCraftId == visitor.craftId && visitor.dockedWithCraftId == host.craftId)
            {
                result.status = CraftDockStatus.AlreadyDocked;
                result.success = true;
                result.message = host.mapId == visitor.mapId
                    ? "两船已经共享地图并对接，无需重复执行。"
                    : "两船已有机械对接关系，无需重复执行。";
                return result;
            }
            if (visitor.dockedWithCraftId >= 0)
            {
                result.message = "来船已有对接关系，请先分离后再对接。";
                return result;
            }
            if (host.dockedWithCraftId >= 0)
            {
                // 主船记录只能记一个 dockedWithCraftId；站可以同时停靠多艘（关系表逐条记录），
                // 但普通船/已被占用且对象不在地图上时要求先分离，避免关系歧义。
                CraftRecord? existing = registry.Get(host.dockedWithCraftId);
                bool hostCanHostMore = CraftCapabilityService.Has(host, CraftCapabilities.DockHost) && existing != null &&
                                       existing.craftId != visitor.craftId && existing.mapId == host.mapId;
                if (!hostCanHostMore)
                {
                    result.message = "主船已有对接关系，请先分离后再对接。";
                    return result;
                }
            }
            CraftDockingPlan plan = PlanDock(host, visitor, request, allowJointMap, CraftPartCatalog.TryLookup);
            result.failures = plan.failures;
            result.mechanicalAlternativeAvailable = plan.mechanicalAlternativeAvailable;
            result.mode = plan.mode;
            result.mapMode = plan.mapMode;
            result.capabilities = GetTransferCapabilities(plan.candidate);
            if (!plan.success || plan.candidate == null)
            {
                result.message = plan.message;
                return result;
            }

            if (plan.mapMode == DockingMapMode.SeparateMaps)
            {
                // 机械对接：不迁移、不共享地图；只记录关系/模式。若两船已有实体则保持不动。
                string mechOp = string.IsNullOrWhiteSpace(operationId)
                    ? "dock-mech:" + hostCraftId + ">" + visitorCraftId
                    : operationId;
                CraftDockRelation relation = BuildRelation(mechOp, host, visitor, null, DockMode.Mechanical,
                    DockingMapMode.SeparateMaps, null, null);
                ApplyDockRelation(host, visitor, relation, DockMode.Mechanical);
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.operationId = mechOp;
                result.message = plan.message + " 已记录 dockedWithCraftId/dockMode；未迁移、未共享地图、未开放跨图步行。";
                return result;
            }

            string op = string.IsNullOrWhiteSpace(operationId) ? BuildOperationId(host, visitor) : operationId!;
            CraftDockingLedger ledger = CraftDockingLedger.Require();
            result.operationId = op;

            try
            {
                if (plan.mapMode == DockingMapMode.ReuseExistingMap)
                {
                    CraftRecord keeper = plan.keeper!;
                    CraftRecord mover = plan.mover!;
                    Map keeperMap = plan.keeperMap!;
                    Map moverMap = plan.moverMap!;
                    DockMapPlan mapPlan = plan.mapPlan!;
                    TerrainDef? channelTerrain = PickChannelTerrain(keeperMap, keeper.craftId) ?? PickChannelTerrain(moverMap, mover.craftId);
                    if (channelTerrain == null)
                    {
                        result.message = "找不到可用作对接通道的甲板地形，未执行迁移。";
                        return result;
                    }
                    // 复用主图：确保主图已有宿主绑定，再由来船挂到该图（不覆盖 SpaceMapComp 单宿主）。
                    CraftSpaceIdentity.EnsureMapOwner(keeper, keeperMap, out _);
                    var finalizer = new CraftChannelFinalizer(keeperMap, plan.channelCells, keeper.craftId, mover.craftId, channelTerrain);
                    var spec = new CraftMoveSpec
                    {
                        craftId = mover.craftId,
                        targetMap = keeperMap,
                        targetOriginX = mapPlan.visitorOriginX,
                        targetOriginZ = mapPlan.visitorOriginZ,
                        targetYawSteps = mapPlan.yawSteps,
                        ownsTargetMap = false,
                        keepSourceMap = false,
                        baseCraftId = keeper.craftId
                    };
                    CraftMoveBatchResult batch = CraftMapMigration.TryMoveMany(new[] { spec }, op, finalizer);
                    if (batch.status != CraftMoveBatchStatus.Completed && batch.status != CraftMoveBatchStatus.AlreadyCompleted)
                    {
                        result.migrationFailures.AddRange(batch.failures);
                        result.message = batch.message;
                        return result;
                    }
                    bool alreadyCompleted = batch.status == CraftMoveBatchStatus.AlreadyCompleted;
                    CraftDockRelation relation = BuildRelation(op, host, visitor, keeper, DockMode.Traversable,
                        DockingMapMode.ReuseExistingMap, keeperMap, mover);
                    foreach (DockCell cell in plan.channelCells)
                        if (finalizer.CreatedCells.Any(c => c.x == cell.x && c.z == cell.z))
                            relation.createdChannelCells.Add(new IntVec3(cell.x, 0, cell.z));
                    relation.channelTerrainDefName = channelTerrain.defName;
                    ApplyDockRelation(host, visitor, relation, DockMode.Traversable);
                    result.status = CraftDockStatus.Completed;
                    result.success = true;
                    result.message = (alreadyCompleted ? "迁移步骤此前已完成，补记对接关系：" : plan.message + " ") +
                                     $"通道 {relation.createdChannelCells.Count} 格（地形 {channelTerrain.defName}），互通能力：{result.capabilities}。";
                    string note = batch.outcomes.Count > 0 ? batch.outcomes[0].note : "";
                    if (!string.IsNullOrEmpty(note)) result.message += " " + note;
                    return result;
                }

                // 新建联合图：两船一起迁入，一起成功或一起恢复；旧图搬空才清理。
                Map? jointMap = CraftMapMigration.CreateIndependentMap(plan.jointWidth, plan.jointHeight,
                    CraftMapMigration.JointMapTagPrefix + hostCraftId + "-" + visitorCraftId);
                if (jointMap == null)
                {
                    result.message = "创建联合地图失败（生成器/锚点地图不可用），未迁移。";
                    return result;
                }
                result.createdMapId = jointMap.uniqueID;
                TerrainDef? channelTerrainJoint = PickChannelTerrain(plan.keeperMap ?? CraftRegistry.FindMap(host.mapId)!, hostCraftId)
                    ?? PickChannelTerrain(plan.moverMap ?? CraftRegistry.FindMap(visitor.mapId)!, visitorCraftId);
                if (channelTerrainJoint == null)
                {
                    CraftMapMigration.DestroyTrackedMap(jointMap);
                    result.createdMapId = -1;
                    result.message = "找不到可用作对接通道的甲板地形，联合图已销毁。";
                    return result;
                }
                var jointFinalizer = new CraftChannelFinalizer(jointMap, plan.channelCells, hostCraftId, visitorCraftId, channelTerrainJoint);
                var specs = new List<CraftMoveSpec>
                {
                    new()
                    {
                        craftId = hostCraftId, targetMap = jointMap,
                        targetOriginX = plan.hostJointOriginX, targetOriginZ = plan.hostJointOriginZ, targetYawSteps = 0,
                        ownsTargetMap = true, keepSourceMap = false, baseCraftId = hostCraftId
                    },
                    new()
                    {
                        craftId = visitorCraftId, targetMap = jointMap,
                        targetOriginX = plan.visitorJointOriginX, targetOriginZ = plan.visitorJointOriginZ,
                        targetYawSteps = plan.visitorJointYawSteps,
                        ownsTargetMap = false, keepSourceMap = false, baseCraftId = hostCraftId
                    }
                };
                CraftMoveBatchResult jointBatch = CraftMapMigration.TryMoveMany(specs, op, jointFinalizer);
                if (jointBatch.status != CraftMoveBatchStatus.Completed && jointBatch.status != CraftMoveBatchStatus.AlreadyCompleted)
                {
                    if (jointBatch.status == CraftMoveBatchStatus.Rejected) CraftMapMigration.DestroyTrackedMap(jointMap);
                    result.createdMapId = jointMap.uniqueID;
                    result.migrationFailures.AddRange(jointBatch.failures);
                    result.message = jointBatch.message;
                    return result;
                }
                CraftDockRelation jointRelation = BuildRelation(op, host, visitor, host, DockMode.Traversable,
                    DockingMapMode.NewJointMap, jointMap, visitor);
                foreach (IntVec3 cell in jointFinalizer.CreatedCells)
                    jointRelation.createdChannelCells.Add(cell);
                jointRelation.channelTerrainDefName = channelTerrainJoint.defName;
                ApplyDockRelation(host, visitor, jointRelation, DockMode.Traversable);
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.message = plan.message + $" 通道 {jointRelation.createdChannelCells.Count} 格（地形 {channelTerrainJoint.defName}），互通能力：{result.capabilities}。";
                return result;
            }
            catch (Exception e)
            {
                result.message = "对接执行异常：" + e.Message;
                return result;
            }
        }

        private static string BuildOperationId(CraftRecord host, CraftRecord visitor)
            => "dock:" + host.craftId + ">" + visitor.craftId + ":" + host.mapId + "(" + host.originX + "," + host.originZ + "):" +
               visitor.mapId + "(" + visitor.originX + "," + visitor.originZ + "," + visitor.yawSteps + ")";

        private static CraftDockRelation BuildRelation(string op, CraftRecord host, CraftRecord visitor, CraftRecord? keeper,
            DockMode mode, DockingMapMode mapMode, Map? map, CraftRecord? mover)
        {
            return new CraftDockRelation
            {
                operationId = op,
                hostCraftId = host.craftId,
                visitorCraftId = visitor.craftId,
                keeperCraftId = keeper?.craftId ?? -1,
                mode = mode,
                mapMode = mapMode,
                mapId = map?.uniqueID ?? -1,
                visitorOriginX = mover?.originX ?? visitor.originX,
                visitorOriginZ = mover?.originZ ?? visitor.originZ,
                visitorYawSteps = mover?.yawSteps ?? visitor.yawSteps
            };
        }

        /// <summary>写入关系台账 + 双向 dockedWithCraftId/dockMode + Docked 状态（不迁移地图）。</summary>
        private static void ApplyDockRelation(CraftRecord host, CraftRecord visitor, CraftDockRelation relation, DockMode mode)
        {
            CraftDockingLedger.Require().AddOrReplace(relation);
            visitor.dockedWithCraftId = host.craftId;
            visitor.dockMode = mode;
            // 主船记录只保存一个对象（核心字段限制）：已有其他来船时保持指向第一艘，完整关系以 CraftDockingLedger 为准。
            if (host.dockedWithCraftId < 0 || host.dockedWithCraftId == visitor.craftId)
            {
                host.dockedWithCraftId = visitor.craftId;
                host.dockMode = mode;
            }
            if (visitor.state != CraftState.Destroyed) visitor.state = CraftState.Docked;
        }

        // ── 分离/离坞 ────────────────────────────────────────────────────────

        /// <summary>
        /// 分离/离坞：
        /// · 机械对接：只清关系，各自地图保留；
        /// · 共享图上的非主图船（含刚在站上建好、未登记对接关系的船）：按当前归属格提取到新的独立图，
        ///   站图/主图保留；保留对接期间的人/物/改建/损伤（提取的是当前实际状态，不回放旧快照）；
        /// · 主图船/站：若有停靠中的来船则拒绝（先分离来船），否则已是独立图（只清机械关系/重复调用幂等）。
        /// </summary>
        public static CraftDockResult Undock(int craftId, string? operationId = null)
        {
            var result = new CraftDockResult { hostCraftId = craftId, visitorCraftId = craftId };
            var registry = CraftRegistry.Instance;
            if (registry == null || Current.Game == null) { result.message = "不在游戏内，无法分离/离坞。"; return result; }
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null) { result.message = "船籍不存在。"; return result; }
            CraftDockingLedger ledger = CraftDockingLedger.Require();
            List<CraftDockRelation> relations = ledger.FindAll(craftId);
            List<CraftDockRelation> mechanical = relations.Where(r => r.mode == DockMode.Mechanical).ToList();
            foreach (CraftDockRelation rel in mechanical) ClearOneRelation(rel, craft);
            if (mechanical.Count > 0 && relations.Count == mechanical.Count)
            {
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.mode = DockMode.Mechanical;
                result.mapMode = DockingMapMode.SeparateMaps;
                result.message = "机械分离：已解除对接关系，两船各自保留地图（未迁移、未开放跨图步行）。";
                return result;
            }
            Map? map = CraftRegistry.FindMap(craft.mapId);
            if (map == null)
            {
                // 不在图上（仅实体）：只能清关系。
                foreach (CraftDockRelation rel in relations) ClearOneRelation(rel, craft);
                craft.dockedWithCraftId = -1;
                if (craft.state == CraftState.Docked) craft.state = CraftState.Ready;
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.message = "船不在任何地图上：已清除对接关系（无地图可迁移）。";
                return result;
            }
            CraftRecord? baseCraft = registry.GetBaseCraft(map);
            bool isBase = baseCraft != null && baseCraft.craftId == craft.craftId;
            if (isBase)
            {
                if (CraftCapabilityService.Has(craft, CraftCapabilities.PrimaryMapKeeper))
                {
                    result.message = "具备主图保护能力的航天器/空间站不能离坞或离开自己的主图；请对其停靠的船执行分离。";
                    return result;
                }
                // 主图船/站不能带着停靠中的船离开：任何“同图、非本船”的共享图对接关系都要求先分离对方。
                var occupants = relations.Where(r => r.mode == DockMode.Traversable && r.mapId == map.uniqueID)
                    .Select(r => registry.Get(r.PartnerOf(craft.craftId)))
                    .Where(p => p != null && p.craftId != craft.craftId && p.mapId == map.uniqueID)
                    .Select(p => p!)
                    .Distinct()
                    .ToList();
                if (occupants.Count > 0)
                {
                    string names = string.Join("、", occupants.Select(p => p.name + " #" + p.craftId));
                    result.message = $"主图船 {craft.name} 不能直接离坞：请先分离仍停靠在同一图上的船（{names}）。";
                    return result;
                }
                craft.dockedWithCraftId = -1;
                if (craft.state == CraftState.Docked) craft.state = CraftState.Ready;
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.message = $"{craft.name} 已是独立主图，无需迁移；已清理残留对接记录。";
                return result;
            }

            // 非主图船 → 提取到新的独立图（按当前实际归属格；保留当前一切状态）。
            MapComponent_CraftOwnership? sourceComp = map.GetComponent<MapComponent_CraftOwnership>();
            if (sourceComp != null) sourceComp.EnsureInitialized();
            if (sourceComp == null)
            {
                result.message = "源图没有归属组件，无法按归属提取。";
                return result;
            }
            IntVec3[] owned = sourceComp.GetCells(craft.craftId);
            if (owned.Length == 0)
            {
                result.message = $"船 {craft.name} 在当前图上没有归属甲板格，无法提取为独立图。";
                return result;
            }
            foreach (PendingDeckOrder pending in sourceComp.PendingOrders)
            {
                if (pending != null && pending.craftId == craft.craftId)
                {
                    result.message = $"船 {craft.name} 仍有待完工的甲板订单（格 {pending.cell}），请先取消蓝图或完成施工。";
                    return result;
                }
            }
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (IntVec3 c in owned)
            {
                (int lx, int lz) = CraftMapMath.InverseRotateCell(c.x - craft.originX, c.z - craft.originZ, craft.yawSteps);
                if (lx < minX) minX = lx;
                if (lz < minZ) minZ = lz;
                if (lx > maxX) maxX = lx;
                if (lz > maxZ) maxZ = lz;
            }
            int width = maxX - minX + 1 + CraftMapMigration.DefaultExtractMargin * 2;
            int height = maxZ - minZ + 1 + CraftMapMigration.DefaultExtractMargin * 2;
            width = Math.Max(width, CraftMapMigration.MinIndependentMapSize);
            height = Math.Max(height, CraftMapMigration.MinIndependentMapSize);
            if (width > MaxMapSide || height > MaxMapSide)
            {
                result.message = $"船 {craft.name} 的甲板范围对应 {width}x{height} 地图，超过上限 {MaxMapSide}，未自动拆分/缩放。";
                return result;
            }
            int targetOriginX = CraftMapMigration.DefaultExtractMargin - minX;
            int targetOriginZ = CraftMapMigration.DefaultExtractMargin - minZ;
            string op = string.IsNullOrWhiteSpace(operationId)
                ? "undock:" + craftId + ":" + map.uniqueID + ":" + craft.originX + "," + craft.originZ + "," + craft.yawSteps
                : operationId!;
            result.operationId = op;

            Map? newMap = CraftMapMigration.CreateIndependentMap(width, height,
                CraftMapMigration.IndependentMapTagPrefix + craftId + "-" + map.uniqueID);
            if (newMap == null)
            {
                result.message = "创建独立地图失败（生成器/锚点地图不可用），未提取。";
                return result;
            }
            result.createdMapId = newMap.uniqueID;
            MapComponent_CraftOwnership? newComp = newMap.GetComponent<MapComponent_CraftOwnership>();
            if (newComp == null)
            {
                newComp = new MapComponent_CraftOwnership(newMap);
                newMap.components.Add(newComp);
            }
            try
            {
                // 通道清理：只清理本船相关对接关系在源图新建的通道格；源图原有甲板/建筑不动。
                var cleanupCells = new List<IntVec3>();
                TerrainDef? channelTerrain = null;
                foreach (CraftDockRelation rel in relations)
                {
                    if (rel.mapId != map.uniqueID || rel.createdChannelCells.Count == 0) continue;
                    if (channelTerrain == null && !string.IsNullOrEmpty(rel.channelTerrainDefName))
                        channelTerrain = DefDatabase<TerrainDef>.GetNamedSilentFail(rel.channelTerrainDefName);
                    foreach (IntVec3 c in rel.createdChannelCells)
                        if (!owned.Contains(c) && !cleanupCells.Contains(c)) cleanupCells.Add(c);
                }
                var cleanupFinalizer = channelTerrain != null && cleanupCells.Count > 0
                    ? new CraftChannelCleanupFinalizer(map, cleanupCells, channelTerrain,
                        new[] { baseCraft?.craftId ?? -1, craft.craftId, craftId })
                    : null;
                var spec = new CraftMoveSpec
                {
                    craftId = craftId,
                    targetMap = newMap,
                    targetOriginX = targetOriginX,
                    targetOriginZ = targetOriginZ,
                    targetYawSteps = 0,
                    ownsTargetMap = true,
                    keepSourceMap = true,
                    baseCraftId = craftId
                };
                CraftMoveBatchResult batch = CraftMapMigration.TryMoveMany(new[] { spec }, op, cleanupFinalizer);
                result.mapMode = DockingMapMode.ReuseExistingMap; // 提取：源图保留，本船进入新独立图
                if (batch.status == CraftMoveBatchStatus.AlreadyCompleted)
                {
                    // 该操作 ID 之前已完成：本次新建的空图未使用，销毁并保留“已提取”的成功语义。
                    CraftMapMigration.DestroyTrackedMap(newMap);
                    result.createdMapId = -1;
                }
                if (batch.status != CraftMoveBatchStatus.Completed && batch.status != CraftMoveBatchStatus.AlreadyCompleted)
                {
                    if (batch.status == CraftMoveBatchStatus.Rejected) CraftMapMigration.DestroyTrackedMap(newMap);
                    result.createdMapId = batch.status == CraftMoveBatchStatus.Rejected ? -1 : newMap.uniqueID;
                    result.migrationFailures.AddRange(batch.failures);
                    result.message = batch.message;
                    return result;
                }
                // 清关系：本船参与的全部关系（主图船保留；其他来船的关系不动）。
                foreach (CraftDockRelation rel in ledger.FindAll(craftId).ToList())
                {
                    if (rel.mode == DockMode.Mechanical) { ClearOneRelation(rel, craft); continue; }
                    int keeperId = rel.keeperCraftId;
                    int partnerId = rel.PartnerOf(craftId);
                    ledger.RemoveRelation(rel);
                    CraftRecord? partner = partnerId >= 0 ? registry.Get(partnerId) : null;
                    if (partner != null)
                    {
                        if (partner.dockedWithCraftId == craftId)
                        {
                            // 主图船还有其他来船时指向下一艘，否则清空。
                            CraftRecord? next = null;
                            foreach (CraftDockRelation other in ledger.FindAll(partner.craftId))
                            {
                                int otherId = other.PartnerOf(partner.craftId);
                                CraftRecord? otherCraft = otherId >= 0 ? registry.Get(otherId) : null;
                                if (otherCraft != null && otherCraft.mapId == map.uniqueID) { next = otherCraft; break; }
                            }
                            partner.dockedWithCraftId = next?.craftId ?? -1;
                            if (next == null)
                            {
                                partner.dockMode = DockMode.Mechanical;
                                if (partner.state == CraftState.Docked) partner.state = CraftState.Ready;
                            }
                        }
                    }
                }
                craft.dockedWithCraftId = -1;
                craft.dockMode = DockMode.Mechanical;
                if (craft.state == CraftState.Docked) craft.state = CraftState.Ready;
                result.status = CraftDockStatus.Completed;
                result.success = true;
                string outcomeNote = batch.outcomes.Count > 0 ? batch.outcomes[0].note : "";
                string targetIdText = batch.status == CraftMoveBatchStatus.AlreadyCompleted ? (craft.mapId.ToString()) : newMap.uniqueID.ToString();
                result.message = $"离坞/分离完成：{craft.name} 已按当前归属格提取到独立图 {targetIdText}（{width}x{height}），" +
                                 $"源图 {map.uniqueID} 保留（{(channelTerrain != null ? cleanupCells.Count + " 个通道格已清理" : "无通道残留")}）。" +
                                 (string.IsNullOrEmpty(outcomeNote) ? "" : " " + outcomeNote);
                return result;
            }
            catch (Exception e)
            {
                result.message = "离坞/分离执行异常：" + e.Message;
                return result;
            }
        }

        /// <summary>离坞 = 分离的别名（站上刚建好的船按当前归属提取到独立图）。</summary>
        public static CraftDockResult LeaveDock(int craftId, string? operationId = null) => Undock(craftId, operationId);

        private static void ClearOneRelation(CraftDockRelation relation, CraftRecord craft)
        {
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (ledger != null) ledger.RemoveRelation(relation);
            var registry = CraftRegistry.Instance;
            int partnerId = relation.PartnerOf(craft.craftId);
            CraftRecord? partner = registry?.Get(partnerId);
            if (partner != null && partner.dockedWithCraftId == craft.craftId)
            {
                partner.dockedWithCraftId = -1;
                partner.dockMode = DockMode.Mechanical;
                if (partner.state == CraftState.Docked) partner.state = CraftState.Ready;
            }
            if (craft.dockedWithCraftId == partnerId) craft.dockedWithCraftId = -1;
            if (craft.state == CraftState.Docked) craft.state = CraftState.Ready;
        }

        // ── 对账 ─────────────────────────────────────────────────────────────

        /// <summary>只读核对：地图/原点/朝向/归属/对接关系是否自洽。</summary>
        public static CraftReconcileReport Reconcile()
        {
            var report = new CraftReconcileReport();
            var registry = CraftRegistry.Instance;
            if (registry == null || Current.Game == null) { report.issues.Add("不在游戏内。"); return report; }
            var ledger = CraftDockingLedger.Instance;
            var seen = new HashSet<int>();
            foreach (CraftRecord craft in registry.Crafts)
            {
                if (craft == null) continue;
                report.craftsChecked++;
                if (craft.mapId < 0) continue;
                Map? map = CraftRegistry.FindMap(craft.mapId);
                if (map == null)
                {
                    report.issues.Add($"船 {craft.name}(#{craft.craftId}) 的 mapId={craft.mapId} 未加载。");
                    continue;
                }
                if (!CraftMapRules.IsTrackedSpaceMap(map))
                {
                    report.issues.Add($"船 {craft.name}(#{craft.craftId}) 在非舰船受管地图 {map.uniqueID} 上。");
                    continue;
                }
                MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
                if (comp == null) { report.issues.Add($"地图 {map.uniqueID} 缺少归属组件。"); continue; }
                int cellCount = comp.CountOf(craft.craftId);
                int maxSide = Math.Max(map.Size.x, map.Size.z);
                if (craft.originX < 0 || craft.originZ < 0 || craft.originX > map.Size.x + maxSide || craft.originZ > map.Size.z + maxSide)
                    report.issues.Add($"船 {craft.name}(#{craft.craftId}) 原点 ({craft.originX},{craft.originZ}) 远离地图 {map.uniqueID}。");
                if (cellCount == 0 && craft.dockedWithCraftId >= 0 && craft.dockMode == DockMode.Traversable)
                    report.issues.Add($"已对接的船 {craft.name}(#{craft.craftId}) 在地图 {map.uniqueID} 上没有归属甲板格。");
                if (craft.dockedWithCraftId >= 0)
                {
                    CraftRecord? partner = registry.Get(craft.dockedWithCraftId);
                    if (partner == null) report.issues.Add($"船 {craft.name}(#{craft.craftId}) 的对接对象 #{craft.dockedWithCraftId} 不存在（可清理）。");
                    else if (partner.dockedWithCraftId != craft.craftId && craft.dockMode == DockMode.Mechanical)
                        report.issues.Add($"机械对接关系不对称：{craft.name}(#{craft.craftId}) ↔ {partner.name}(#{partner.craftId})。");
                }
                seen.Add(craft.craftId);
            }
            if (ledger != null)
            {
                foreach (CraftDockRelation rel in ledger.Relations)
                {
                    if (rel == null) continue;
                    report.relationsChecked++;
                    CraftRecord? host = registry.Get(rel.hostCraftId);
                    CraftRecord? visitor = registry.Get(rel.visitorCraftId);
                    if (host == null || visitor == null)
                    {
                        report.issues.Add($"对接关系 {rel.operationId} 引用了不存在的船（host {rel.hostCraftId} / visitor {rel.visitorCraftId}）。");
                        continue;
                    }
                    if (rel.mode == DockMode.Mechanical)
                    {
                        if (host.mapId == visitor.mapId)
                            report.issues.Add($"机械对接关系 {rel.operationId} 的两船却在同一张图上（地图 {host.mapId}）。");
                        continue;
                    }
                    if (host.mapId != rel.mapId || visitor.mapId != rel.mapId)
                        report.issues.Add($"共享地图对接关系 {rel.operationId} 与船的实际地图不一致（关系图 {rel.mapId}，主 {host.mapId}，客 {visitor.mapId}）。");
                    if (rel.keeperCraftId >= 0)
                    {
                        Map? map = CraftRegistry.FindMap(rel.mapId);
                        CraftRecord? keeper = registry.Get(rel.keeperCraftId);
                        CraftRecord? baseCraft = map != null ? registry.GetBaseCraft(map) : null;
                        if (map != null && baseCraft != null && baseCraft.craftId != rel.keeperCraftId)
                            report.issues.Add($"对接关系 {rel.operationId} 记录的基准船 #{rel.keeperCraftId} 与地图 {rel.mapId} 的基准船 #{baseCraft.craftId} 不一致。");
                        if (keeper == null) report.issues.Add($"对接关系 {rel.operationId} 的基准船 #{rel.keeperCraftId} 不存在。");
                    }
                }
            }
            return report;
        }

        /// <summary>核对并修复明显失效的关系（船不存在 / 已不在同一图 / 机械关系却同图）；不迁移、不改归属。</summary>
        public static CraftReconcileReport ReconcileAndRepair()
        {
            CraftReconcileReport report = Reconcile();
            var ledger = CraftDockingLedger.Instance;
            var registry = CraftRegistry.Instance;
            if (ledger == null || registry == null) return report;
            int repaired = 0;
            foreach (CraftDockRelation rel in ledger.Relations.ToList())
            {
                if (rel == null) { ledger.RemoveRelation(rel); repaired++; continue; }
                CraftRecord? host = registry.Get(rel.hostCraftId);
                CraftRecord? visitor = registry.Get(rel.visitorCraftId);
                bool bad = host == null || visitor == null;
                if (!bad && rel.mode == DockMode.Mechanical)
                    bad = host!.mapId == visitor!.mapId;
                if (!bad && rel.mode == DockMode.Traversable)
                    bad = host!.mapId != rel.mapId || visitor!.mapId != rel.mapId;
                if (!bad) continue;
                ledger.RemoveRelation(rel);
                if (host != null && host.dockedWithCraftId == rel.visitorCraftId) { host.dockedWithCraftId = -1; host.dockMode = DockMode.Mechanical; if (host.state == CraftState.Docked) host.state = CraftState.Ready; }
                if (visitor != null && visitor.dockedWithCraftId == rel.hostCraftId) { visitor.dockedWithCraftId = -1; visitor.dockMode = DockMode.Mechanical; if (visitor.state == CraftState.Docked) visitor.state = CraftState.Ready; }
                repaired++;
            }
            // 清理指向不存在/不匹配对象的 dockedWithCraftId。
            foreach (CraftRecord craft in registry.Crafts)
            {
                if (craft == null || craft.dockedWithCraftId < 0) continue;
                CraftRecord? partner = registry.Get(craft.dockedWithCraftId);
                if (partner == null)
                {
                    craft.dockedWithCraftId = -1;
                    if (craft.state == CraftState.Docked) craft.state = CraftState.Ready;
                    repaired++;
                }
            }
            report.staleRelationsRepaired = repaired;
            if (repaired > 0) report.issues.Add($"已清理 {repaired} 条失效对接关系/引用。");
            return report;
        }

        // ── 通道格 finalizer ─────────────────────────────────────────────────

        /// <summary>对接提交前在共享图/联合图铺出实际可行走通道格；回滚时只撤销本次新建的格。</summary>
        private sealed class CraftChannelFinalizer : ICraftMoveFinalizer
        {
            private readonly Map map;
            private readonly List<DockCell> channelCells;
            private readonly int keeperCraftId;
            private readonly int moverCraftId;
            private readonly TerrainDef channelTerrain;
            private readonly TerrainDef? spaceTerrain;
            private readonly List<IntVec3> created = new();

            public IReadOnlyList<IntVec3> CreatedCells => created;

            public CraftChannelFinalizer(Map map, List<DockCell> channelCells, int keeperCraftId, int moverCraftId,
                TerrainDef channelTerrain)
            {
                this.map = map;
                this.channelCells = channelCells;
                this.keeperCraftId = keeperCraftId;
                this.moverCraftId = moverCraftId;
                this.channelTerrain = channelTerrain;
                spaceTerrain = DefDatabase<TerrainDef>.GetNamedSilentFail("Space") ?? map.generatorDef?.defaultUnderGridTerrain;
            }

            public void Apply()
            {
                MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
                foreach (DockCell c in channelCells)
                {
                    var cell = new IntVec3(c.x, 0, c.z);
                    if (!cell.InBounds(map)) throw new InvalidOperationException($"通道格 {cell} 越界。");
                    int owner = comp?.GetOwnerCraftId(cell) ?? -1;
                    if (owner > 0) continue; // 已被双方甲板覆盖
                    if (cell.GetThingList(map).Count != 0 || map.roofGrid.RoofAt(cell) != null)
                        throw new InvalidOperationException($"通道格 {cell} 被 Thing/屋顶占用。");
                    if (!SpaceTerrainUtility.IsSpaceFloor(map.terrainGrid.TerrainAt(cell)))
                        throw new InvalidOperationException($"通道格 {cell} 不是空格地形（{map.terrainGrid.TerrainAt(cell)?.defName}）。");
                    map.terrainGrid.SetTerrain(cell, channelTerrain);
                    if (map.terrainGrid.TerrainAt(cell) != channelTerrain)
                        throw new InvalidOperationException($"通道格 {cell} 地形写入失败。");
                    created.Add(cell);
                }
            }

            public void Verify()
            {
                MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
                foreach (IntVec3 cell in created)
                    if (map.terrainGrid.TerrainAt(cell) != channelTerrain)
                        throw new InvalidOperationException($"通道格 {cell} 未保持通道地形。");
                if (comp != null)
                {
                    var keeperCells = new List<DockCell>();
                    foreach (IntVec3 c in comp.GetCells(keeperCraftId)) keeperCells.Add(new DockCell(c.x, c.z));
                    var moverCells = new List<DockCell>();
                    foreach (IntVec3 c in comp.GetCells(moverCraftId)) moverCells.Add(new DockCell(c.x, c.z));
                    var channel = channelCells.Select(c => new DockCell(c.x, c.z)).ToList();
                    if (!CraftMigrationCore.AreChannelCellsConnected(keeperCells, moverCells, channel))
                        throw new InvalidOperationException("对接通道没有把主船甲板与来船甲板连通。");
                }
            }

            public void Rollback()
            {
                MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
                for (int i = created.Count - 1; i >= 0; i--)
                {
                    IntVec3 cell = created[i];
                    try
                    {
                        int owner = comp?.GetOwnerCraftId(cell) ?? -1;
                        if (owner > 0 && owner != keeperCraftId && owner != moverCraftId) continue;
                        if (cell.GetThingList(map).Count != 0 || map.roofGrid.RoofAt(cell) != null) continue;
                        if (map.terrainGrid.TerrainAt(cell) != channelTerrain) continue;
                        if (owner > 0) comp?.RemoveCell(cell);
                        if (spaceTerrain != null) map.terrainGrid.SetTerrain(cell, spaceTerrain);
                    }
                    catch { /* 回滚尽量继续；最终由状态核对报告 */ }
                }
                created.Clear();
            }
        }

        /// <summary>分离/离坞时清理对接期间新建的通道格（只清本关系记录的新建格；有建筑/被重新占用的格不动）。</summary>
        private sealed class CraftChannelCleanupFinalizer : ICraftMoveFinalizer
        {
            private readonly Map map;
            private readonly List<IntVec3> cells;
            private readonly TerrainDef channelTerrain;
            private readonly HashSet<int> allowedOwners;
            private readonly TerrainDef? spaceTerrain;
            private readonly List<(IntVec3 cell, int owner, TerrainDef terrain)> changed = new();

            public CraftChannelCleanupFinalizer(Map map, List<IntVec3> cells, TerrainDef channelTerrain, IEnumerable<int> allowedOwners)
            {
                this.map = map;
                this.cells = cells;
                this.channelTerrain = channelTerrain;
                this.allowedOwners = new HashSet<int>(allowedOwners);
                spaceTerrain = DefDatabase<TerrainDef>.GetNamedSilentFail("Space") ?? map.generatorDef?.defaultUnderGridTerrain;
            }

            public void Apply()
            {
                MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
                foreach (IntVec3 cell in cells)
                {
                    if (!cell.InBounds(map)) continue;
                    if (cell.GetThingList(map).Count != 0 || map.roofGrid.RoofAt(cell) != null) continue;
                    if (map.terrainGrid.TerrainAt(cell) != channelTerrain) continue;
                    int owner = comp?.GetOwnerCraftId(cell) ?? -1;
                    if (owner > 0 && !allowedOwners.Contains(owner)) continue;
                    changed.Add((cell, owner, map.terrainGrid.TerrainAt(cell)));
                    if (owner > 0) comp?.RemoveCell(cell);
                    if (spaceTerrain != null) map.terrainGrid.SetTerrain(cell, spaceTerrain);
                }
            }

            public void Verify()
            {
                foreach (var entry in changed)
                {
                    if (map.terrainGrid.TerrainAt(entry.cell) == channelTerrain)
                        throw new InvalidOperationException($"通道格 {entry.cell} 未清理回空地。");
                }
            }

            public void Rollback()
            {
                MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
                for (int i = changed.Count - 1; i >= 0; i--)
                {
                    var entry = changed[i];
                    try
                    {
                        map.terrainGrid.SetTerrain(entry.cell, entry.terrain);
                        if (entry.owner > 0) comp?.AssignCell(entry.owner, entry.cell);
                    }
                    catch { }
                }
                changed.Clear();
            }
        }
    }
}
