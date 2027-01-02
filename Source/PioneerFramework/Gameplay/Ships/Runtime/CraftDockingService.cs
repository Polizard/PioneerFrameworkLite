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
        public string relationId = "";
        public string hostPortId = "";
        public string visitorPortId = "";
        public int hostCraftId = -1;
        public int visitorCraftId = -1;
        public DockMode mode = DockMode.Traversable;
        public DockingMapMode mapMode = DockingMapMode.SeparateMaps;
        public DockTransferCapabilities capabilities = DockTransferCapabilities.None;
        public CraftDockRelation? relation;
        public List<DockFailure> failures = new();
        public List<CraftMigrationFailure> migrationFailures = new();
        public bool mechanicalAlternativeAvailable;
        public bool physicalCoupled;
        public string blocker = "";
        public int createdMapId = -1;
    }

    /// <summary>
    /// T5 精确端口预留：双端（hostCraftId/hostPortId + visitorCraftId/visitorPortId）原子预留。
    /// operationId 唯一；取消、超时、对接被拒都必须释放。关系建立成功后由 Dock 消费。
    /// </summary>
    public sealed class CraftDockPortReservation : IExposable
    {
        public string operationId = "";
        public int hostCraftId = -1;
        public int visitorCraftId = -1;
        public string hostPortId = "";
        public string visitorPortId = "";
        public DockMode mode = DockMode.Mechanical;
        public int createdTick;
        public int expiresTick;

        public PortRef HostPort => new(hostCraftId, hostPortId);
        public PortRef VisitorPort => new(visitorCraftId, visitorPortId);
        public bool InvolvesCraft(int craftId) => hostCraftId == craftId || visitorCraftId == craftId;
        public bool InvolvesPort(PortRef port) => HostPort == port || VisitorPort == port;

        public void ExposeData()
        {
            Scribe_Values.Look(ref operationId, "operationId", "");
            Scribe_Values.Look(ref hostCraftId, "hostCraftId", -1);
            Scribe_Values.Look(ref visitorCraftId, "visitorCraftId", -1);
            Scribe_Values.Look(ref hostPortId, "hostPortId", "");
            Scribe_Values.Look(ref visitorPortId, "visitorPortId", "");
            Scribe_Values.Look(ref mode, "mode", DockMode.Mechanical);
            Scribe_Values.Look(ref createdTick, "createdTick", 0);
            Scribe_Values.Look(ref expiresTick, "expiresTick", 0);
        }
    }

    /// <summary>
    /// T5 建筑来源口的持久绑定：建筑 ThingID（来源实例）→ 稳定 portId。拆除后 active=false 保留，
    /// 既抑制旧设计 Part 口复活，也防止新建筑被当成已拆旧口（新建筑新 ThingID → 新 portId）。
    /// </summary>
    public sealed class CraftDockPortBinding : IExposable
    {
        public int craftId = -1;
        public string portId = "";
        public int mapId = -1;
        public int thingId = -1;
        public int cellX;
        public int cellZ;
        public bool active = true;
        public bool adoptedFromPart;
        public string adoptedPartInterfaceId = "";

        public void ExposeData()
        {
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref portId, "portId", "");
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref thingId, "thingId", -1);
            Scribe_Values.Look(ref cellX, "cellX", 0);
            Scribe_Values.Look(ref cellZ, "cellZ", 0);
            Scribe_Values.Look(ref active, "active", true);
            Scribe_Values.Look(ref adoptedFromPart, "adoptedFromPart", false);
            Scribe_Values.Look(ref adoptedPartInterfaceId, "adoptedPartInterfaceId", "");
        }
    }

    /// <summary>T5 公开端口状态：真实口能力 + 当前占用/预留情况（UI 与 T6 选口用）。</summary>
    public sealed class CraftDockPortState
    {
        public PortRef port;
        public string ownerPartId = "";
        public string interfaceId = "";
        public bool supportsTraversable;
        public bool supportsMechanical;
        public DockTransferCapabilities transfers;
        public bool available;
        public int occupiedByCraftId = -1;
        public string occupiedRelationId = "";
        public string reservedOperationId = "";
        public float width;
        public float height;
        public float channelMinLength;
        public float channelMaxLength;
        public System.Numerics.Vector3 localPosition;
        public System.Numerics.Vector3 localNormal;
    }

    /// <summary>一条持久化的对接关系（谁和谁、经哪两个口、什么模式、共享哪张图、通道建在哪些格、相对位姿/接近证据）。</summary>
    public sealed class CraftDockRelation : IExposable
    {
        public string operationId = "";
        /// <summary>T5 关系稳定 ID（UndockRelation 的筛选器；不等同于 operationId）。</summary>
        public string relationId = "";
        public int hostCraftId = -1;
        public int visitorCraftId = -1;
        /// <summary>本次采用的主船端口稳定 ID。</summary>
        public string hostPortId = "";
        /// <summary>本次采用的来船端口稳定 ID。</summary>
        public string visitorPortId = "";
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
        /// <summary>本关系建立时的能力交集（机械关系绝不含 Crew 跨图步行；Boarding 仅真实容器交接）。</summary>
        public DockTransferCapabilities capabilities = DockTransferCapabilities.None;
        /// <summary>停靠时来船在主机局部系的真实相对位置（米）与旋转（刚性停靠位姿）。</summary>
        public float relativeX;
        public float relativeY;
        public float relativeZ;
        public float relativeRotX;
        public float relativeRotY;
        public float relativeRotZ;
        public float relativeRotW = 1f;
        /// <summary>捕获前实际交会距离（km）/相对速度（m/s）；-1 = 离线/无编组未测。</summary>
        public float approachDistanceKm = -1f;
        public float approachRelVelMps = -1f;
        public int captureTick = -1;
        public bool approachVerified;
        /// <summary>已按相对位姿耦合（或同组/离线）并复核；true 才允许宣告停靠物理成立。</summary>
        public bool physicalCoupled;
        /// <summary>旧档缺端口 ID 且无法唯一推断：提示原关系待解除/修复，不随机占位。</summary>
        public bool needsRepair;

        public const DockingMapMode DockingMapsSeparate = DockingMapMode.SeparateMaps;

        public System.Numerics.Vector3 RelativePosition
        {
            get => new(relativeX, relativeY, relativeZ);
            set { relativeX = value.X; relativeY = value.Y; relativeZ = value.Z; }
        }

        public System.Numerics.Quaternion RelativeRotation
        {
            get
            {
                var q = new System.Numerics.Quaternion(relativeRotX, relativeRotY, relativeRotZ, relativeRotW);
                return System.Numerics.Quaternion.Normalize(q);
            }
            set
            {
                System.Numerics.Quaternion q = System.Numerics.Quaternion.Normalize(value);
                relativeRotX = q.X; relativeRotY = q.Y; relativeRotZ = q.Z; relativeRotW = q.W;
            }
        }

        public PortRef HostPort => new(hostCraftId, hostPortId);
        public PortRef VisitorPort => new(visitorCraftId, visitorPortId);
        public bool Involves(int craftId) => hostCraftId == craftId || visitorCraftId == craftId;

        public int PartnerOf(int craftId)
            => hostCraftId == craftId ? visitorCraftId : visitorCraftId == craftId ? hostCraftId : -1;

        public string PortOf(int craftId)
            => hostCraftId == craftId ? hostPortId : visitorCraftId == craftId ? visitorPortId : "";

        public void ExposeData()
        {
            Scribe_Values.Look(ref operationId, "operationId", "");
            Scribe_Values.Look(ref relationId, "relationId", "");
            Scribe_Values.Look(ref hostCraftId, "hostCraftId", -1);
            Scribe_Values.Look(ref visitorCraftId, "visitorCraftId", -1);
            Scribe_Values.Look(ref hostPortId, "hostPortId", "");
            Scribe_Values.Look(ref visitorPortId, "visitorPortId", "");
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
            Scribe_Values.Look(ref capabilities, "capabilities", DockTransferCapabilities.None);
            Scribe_Values.Look(ref relativeX, "relativeX", 0f);
            Scribe_Values.Look(ref relativeY, "relativeY", 0f);
            Scribe_Values.Look(ref relativeZ, "relativeZ", 0f);
            Scribe_Values.Look(ref relativeRotX, "relativeRotX", 0f);
            Scribe_Values.Look(ref relativeRotY, "relativeRotY", 0f);
            Scribe_Values.Look(ref relativeRotZ, "relativeRotZ", 0f);
            Scribe_Values.Look(ref relativeRotW, "relativeRotW", 1f);
            Scribe_Values.Look(ref approachDistanceKm, "approachDistanceKm", -1f);
            Scribe_Values.Look(ref approachRelVelMps, "approachRelVelMps", -1f);
            Scribe_Values.Look(ref captureTick, "captureTick", -1);
            Scribe_Values.Look(ref approachVerified, "approachVerified", false);
            Scribe_Values.Look(ref physicalCoupled, "physicalCoupled", false);
            Scribe_Values.Look(ref needsRepair, "needsRepair", false);
        }
    }

    /// <summary>对接关系表（GameComponent，随存档持久化；RimWorld 自动实例化所有 GameComponent 子类）。</summary>
    public sealed class CraftDockingLedger : GameComponent
    {
        private List<CraftDockRelation> relations = new();
        private List<CraftDockPortReservation> reservations = new();
        private List<CraftDockPortBinding> portBindings = new();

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
        public IReadOnlyList<CraftDockPortReservation> Reservations => reservations;
        public IReadOnlyList<CraftDockPortBinding> PortBindings => portBindings;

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

        public CraftDockRelation? FindByRelationId(string relationId)
        {
            if (string.IsNullOrEmpty(relationId)) return null;
            for (int i = 0; i < relations.Count; i++)
                if (relations[i] != null && string.Equals(relations[i].relationId, relationId, StringComparison.Ordinal)) return relations[i];
            return null;
        }

        public List<CraftDockRelation> FindAllByPort(PortRef port)
        {
            var list = new List<CraftDockRelation>();
            if (!port.IsValid) return list;
            for (int i = 0; i < relations.Count; i++)
            {
                CraftDockRelation? r = relations[i];
                if (r == null) continue;
                if (r.hostCraftId == port.craftId && string.Equals(r.hostPortId, port.portId, StringComparison.Ordinal)) { list.Add(r); continue; }
                if (r.visitorCraftId == port.craftId && string.Equals(r.visitorPortId, port.portId, StringComparison.Ordinal)) list.Add(r);
            }
            return list;
        }

        public CraftDockRelation? FindRelationByPorts(PortRef hostPort, PortRef visitorPort)
        {
            for (int i = 0; i < relations.Count; i++)
            {
                CraftDockRelation? r = relations[i];
                if (r == null) continue;
                if (r.hostCraftId == hostPort.craftId && r.visitorCraftId == visitorPort.craftId &&
                    string.Equals(r.hostPortId, hostPort.portId, StringComparison.Ordinal) &&
                    string.Equals(r.visitorPortId, visitorPort.portId, StringComparison.Ordinal)) return r;
            }
            return null;
        }

        public void AddOrReplaceReservation(CraftDockPortReservation reservation)
        {
            if (reservation == null || string.IsNullOrEmpty(reservation.operationId)) return;
            reservations.RemoveAll(r => r == null || string.Equals(r.operationId, reservation.operationId, StringComparison.Ordinal));
            reservations.Add(reservation);
        }

        public int RemoveExpiredReservations(int now)
        {
            if (now <= 0) return 0;
            return reservations.RemoveAll(r => r != null && r.expiresTick > 0 && now > r.expiresTick);
        }

        public CraftDockPortReservation? FindReservation(string operationId)
        {
            if (string.IsNullOrEmpty(operationId)) return null;
            for (int i = 0; i < reservations.Count; i++)
                if (reservations[i] != null && string.Equals(reservations[i].operationId, operationId, StringComparison.Ordinal)) return reservations[i];
            return null;
        }

        public bool RemoveReservation(string operationId)
        {
            if (string.IsNullOrEmpty(operationId)) return false;
            return reservations.RemoveAll(r => r != null && string.Equals(r.operationId, operationId, StringComparison.Ordinal)) > 0;
        }

        public CraftDockPortBinding? FindBinding(int mapId, int thingId)
        {
            for (int i = 0; i < portBindings.Count; i++)
            {
                CraftDockPortBinding? b = portBindings[i];
                if (b != null && b.mapId == mapId && b.thingId == thingId) return b;
            }
            return null;
        }

        public CraftDockPortBinding? FindBindingByPort(int craftId, string portId)
        {
            if (string.IsNullOrEmpty(portId)) return null;
            for (int i = 0; i < portBindings.Count; i++)
            {
                CraftDockPortBinding? b = portBindings[i];
                if (b != null && b.craftId == craftId && string.Equals(b.portId, portId, StringComparison.Ordinal)) return b;
            }
            return null;
        }

        public void AddOrReplaceBinding(CraftDockPortBinding binding)
        {
            if (binding == null) return;
            portBindings.RemoveAll(b => b == null || (b.mapId == binding.mapId && b.thingId == binding.thingId) ||
                (b.craftId == binding.craftId && string.Equals(b.portId, binding.portId, StringComparison.Ordinal)));
            portBindings.Add(binding);
        }

        /// <summary>端口是否被关系占用：精确口 ID 命中，或该船存在旧档缺端口 ID 的关系（待修复，按保守占用处理）。</summary>
        public bool IsPortOccupied(PortRef port, out CraftDockRelation? relation)
        {
            relation = null;
            if (!port.IsValid) return false;
            for (int i = 0; i < relations.Count; i++)
            {
                CraftDockRelation? r = relations[i];
                if (r == null) continue;
                if ((r.hostCraftId == port.craftId && string.Equals(r.hostPortId, port.portId, StringComparison.Ordinal)) ||
                    (r.visitorCraftId == port.craftId && string.Equals(r.visitorPortId, port.portId, StringComparison.Ordinal)))
                {
                    relation = r;
                    return true;
                }
            }
            for (int i = 0; i < relations.Count; i++)
            {
                CraftDockRelation? r = relations[i];
                if (r == null) continue;
                if (r.hostCraftId == port.craftId && string.IsNullOrEmpty(r.hostPortId)) { relation = r; return true; }
                if (r.visitorCraftId == port.craftId && string.IsNullOrEmpty(r.visitorPortId)) { relation = r; return true; }
            }
            return false;
        }

        public bool IsPortReserved(PortRef port, string? exceptOperationId, out CraftDockPortReservation? reservation)
        {
            reservation = null;
            if (!port.IsValid) return false;
            for (int i = 0; i < reservations.Count; i++)
            {
                CraftDockPortReservation? r = reservations[i];
                if (r == null) continue;
                if (!string.IsNullOrEmpty(exceptOperationId) && string.Equals(r.operationId, exceptOperationId, StringComparison.Ordinal)) continue;
                if (r.InvolvesPort(port)) { reservation = r; return true; }
            }
            return false;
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
            Scribe_Collections.Look(ref reservations, "pfCraftDockReservations", LookMode.Deep);
            Scribe_Collections.Look(ref portBindings, "pfCraftDockPortBindings", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                relations ??= new List<CraftDockRelation>();
                relations.RemoveAll(r => r == null);
                reservations ??= new List<CraftDockPortReservation>();
                reservations.RemoveAll(r => r == null);
                portBindings ??= new List<CraftDockPortBinding>();
                portBindings.RemoveAll(b => b == null);
            }
        }

        public override void StartedNewGame()
        {
            relations.Clear();
            reservations.Clear();
            portBindings.Clear();
        }

        /// <summary>
        /// T5 停靠物理保持：每 tick 在物理步之后把已耦合的来船编队拉回“主机位姿 + 相对位姿”。
        /// 不新建第二套物理；复用 SpaceGameComp.UpdateGroupOrbit 这一个现有约束更新入口。
        /// </summary>
        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (relations.Count > 0) CraftDockingService.TickPhysicalCoupling();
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
        public static CraftDockResult DockMechanical(int hostCraftId, int visitorCraftId, string? operationId = null,
            string? hostPortId = null, string? visitorPortId = null)
        {
            var request = new DockRequest { mode = DockMode.Mechanical, allowMechanicalFallback = false };
            if (!string.IsNullOrEmpty(hostPortId)) request.hostPort = new PortRef(hostCraftId, hostPortId);
            if (!string.IsNullOrEmpty(visitorPortId)) request.visitorPort = new PortRef(visitorCraftId, visitorPortId);
            return Dock(hostCraftId, visitorCraftId, request, allowJointMap: false, operationId: operationId);
        }

        /// <summary>
        /// T5 自动模式入口：按来船有无 Map 选 Mechanical/Traversable（有图/封存图一律可通行，不静默降级），
        /// 支持指定主船/来船端口；带地图进度的原 nf-dock 路径继续用 DockMechanical。
        /// </summary>
        public static CraftDockResult DockAuto(int hostCraftId, int visitorCraftId, string? hostPortId = null,
            string? visitorPortId = null, string? operationId = null, bool allowJointMap = false)
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? visitor = registry?.Get(visitorCraftId);
            if (visitor == null)
            {
                return new CraftDockResult
                {
                    hostCraftId = hostCraftId, visitorCraftId = visitorCraftId,
                    message = "来船不存在，无法决定对接模式。"
                };
            }
            DockMode mode = DockingModeForVisitor(visitor);
            var request = new DockRequest { mode = mode, allowMechanicalFallback = false };
            if (!string.IsNullOrEmpty(hostPortId)) request.hostPort = new PortRef(hostCraftId, hostPortId);
            if (!string.IsNullOrEmpty(visitorPortId)) request.visitorPort = new PortRef(visitorCraftId, visitorPortId);
            CraftDockResult result = Dock(hostCraftId, visitorCraftId, request, allowJointMap, operationId);
            if (!result.success && mode == DockMode.Traversable)
            {
                // 明确说明：有图/封存图必须可通行，不自动吞并、不降级、不强开新站图。
                if (!result.message.Contains("不会"))
                    result.message = (result.blocker.Length > 0 ? result.blocker + " " : "") +
                                     (string.IsNullOrEmpty(result.message) ? "来船带地图，必须走可通行对接；不会自动改成机械对接、吞并来船或重建站图。" : result.message);
            }
            return result;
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
            if (request.hostPort.HasValue && request.hostPort.Value.IsValid && request.hostPort.Value.craftId != host.craftId)
            {
                result.message = $"指定主船口属于 #{request.hostPort.Value.craftId}，不是主船 #{host.craftId}；拒绝按错船口搜索。";
                return result;
            }
            if (request.visitorPort.HasValue && request.visitorPort.Value.IsValid && request.visitorPort.Value.craftId != visitor.craftId)
            {
                result.message = $"指定来船口属于 #{request.visitorPort.Value.craftId}，不是来船 #{visitor.craftId}；拒绝按错船口搜索。";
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

        /// <summary>
        /// T5/T6 关系级能力：在既有点对点能力交集上追加人员接驳策略 Boarding
        /// （仅当两口都同时支持机械与可通行）。机械关系仍不含 Crew（跨图步行）。
        /// GetTransferCapabilities(candidate) 的旧返回值保持不变，避免破坏既有验收。
        /// </summary>
        public static DockTransferCapabilities GetRelationCapabilities(CraftRecord host, CraftRecord visitor, DockCandidate? candidate,
            DockMode mode)
        {
            DockTransferCapabilities caps = GetTransferCapabilities(candidate);
            if (candidate?.hostInterface != null && candidate.visitorInterface != null &&
                candidate.hostInterface.SupportsMechanical && candidate.hostInterface.SupportsTraversable &&
                candidate.visitorInterface.SupportsMechanical && candidate.visitorInterface.SupportsTraversable)
                caps |= DockTransferCapabilities.Boarding;
            if (mode == DockMode.Mechanical) caps &= ~DockTransferCapabilities.Crew;
            return caps;
        }

        // ── T5 端口/关系查询、预留与建筑来源口 ───────────────────────────────

        /// <summary>当前游戏 tick；离线托管测试返回 0（预留永不过期，且不伪造时间）。</summary>
        public static int CurrentTickSafe() => Find.TickManager?.TicksGame ?? 0;

        /// <summary>来船是否有地图（含已封存/暂未加载）。有图必须走可通行对接，不得自动改机械。</summary>
        public static bool VisitorHasMap(CraftRecord? visitor)
        {
            if (visitor == null) return false;
            if (visitor.mapId >= 0) return true;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceEntity? entity = sg != null && visitor.entityId >= 0 ? sg.GetEntityById(visitor.entityId) : null;
            return entity != null && (entity.HasMap || entity.IsMapArchived || entity.MapId >= 0 || entity.ArchivedMapId >= 0);
        }

        /// <summary>T5 模式选择：来船无 Map → 机械；有 Map（含封存图）→ 可通行。不静默降级。</summary>
        public static DockMode DockingModeForVisitor(CraftRecord? visitor)
            => VisitorHasMap(visitor) ? DockMode.Traversable : DockMode.Mechanical;

        /// <summary>枚举某船的真实对接接口（BuildDockingDesign + DockPlanner，同一套稳定 portId）。</summary>
        public static List<DockInterface> EnumeratePorts(CraftRecord craft, CraftPartShapeLookup? lookup = null)
        {
            if (craft == null) return new List<DockInterface>();
            CraftDesign? design = BuildDockingDesign(craft, out _);
            if (design == null) return new List<DockInterface>();
            return DockPlanner.EnumerateDockingInterfaces(design, "craft", lookup ?? CraftPartCatalog.TryLookup);
        }

        public static DockInterface? FindPort(CraftRecord craft, string portId, CraftPartShapeLookup? lookup = null)
        {
            if (craft == null || string.IsNullOrWhiteSpace(portId)) return null;
            foreach (DockInterface iface in EnumeratePorts(craft, lookup))
                if (string.Equals(iface.portId, portId, StringComparison.Ordinal)) return iface;
            return null;
        }

        /// <summary>公开端口状态（真实口 + 占用/预留）；T5 UI 选口与 T6 选船/选口共用。</summary>
        public static List<CraftDockPortState> GetPortStates(CraftRecord craft, string? operationId = null)
        {
            var list = new List<CraftDockPortState>();
            if (craft == null) return list;
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            foreach (DockInterface iface in EnumeratePorts(craft))
            {
                var state = new CraftDockPortState
                {
                    port = new PortRef(craft.craftId, iface.portId),
                    ownerPartId = iface.ownerPartId,
                    interfaceId = iface.interfaceId,
                    supportsTraversable = iface.SupportsTraversable,
                    supportsMechanical = iface.SupportsMechanical,
                    transfers = iface.Transfers,
                    width = iface.Width, height = iface.Height,
                    channelMinLength = iface.ChannelMin, channelMaxLength = iface.ChannelMax,
                    localPosition = iface.localPosition, localNormal = iface.localNormal
                };
                if (ledger != null)
                {
                    if (ledger.IsPortOccupied(state.port, out CraftDockRelation? occupied))
                    {
                        state.occupiedByCraftId = occupied?.PartnerOf(craft.craftId) ?? -1;
                        state.occupiedRelationId = occupied?.relationId ?? "";
                    }
                    if (ledger.IsPortReserved(state.port, operationId, out CraftDockPortReservation? reserved))
                        state.reservedOperationId = reserved?.operationId ?? "";
                }
                state.available = state.occupiedByCraftId < 0 && string.IsNullOrEmpty(state.reservedOperationId) &&
                                   (state.supportsMechanical || state.supportsTraversable);
                list.Add(state);
            }
            return list;
        }

        public static List<CraftDockRelation> FindRelationsAtPort(PortRef port)
            => CraftDockingLedger.Instance?.FindAllByPort(port) ?? new List<CraftDockRelation>();

        public static CraftDockRelation? FindRelation(int craftId, string? portId = null)
        {
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (ledger == null) return null;
            if (string.IsNullOrEmpty(portId)) return ledger.FindRelation(craftId);
            return ledger.FindAllByPort(new PortRef(craftId, portId)).FirstOrDefault();
        }

        public static CraftDockRelation? FindRelationByPorts(PortRef hostPort, PortRef visitorPort)
            => CraftDockingLedger.Instance?.FindRelationByPorts(hostPort, visitorPort);

        /// <summary>T5/T6 校验“两艘船当前真实对接在这两个口”。</summary>
        public static bool TryGetRelationAtPort(PortRef hostPort, PortRef visitorPort,
            out CraftDockRelation? relation, out string reason)
        {
            relation = null;
            reason = "";
            if (!hostPort.IsValid || !visitorPort.IsValid) { reason = "端口引用无效（需 craftId + 稳定 portId）。"; return false; }
            if (hostPort.craftId == visitorPort.craftId) { reason = "主船与来船不能是同一艘船。"; return false; }
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (ledger == null) { reason = "缺少对接账本。"; return false; }
            relation = ledger.FindRelationByPorts(hostPort, visitorPort);
            if (relation == null)
            {
                bool hBlocked = ledger.IsPortOccupied(hostPort, out CraftDockRelation? hRel);
                bool vBlocked = ledger.IsPortOccupied(visitorPort, out CraftDockRelation? vRel);
                if ((hBlocked && (hRel?.needsRepair == true || string.IsNullOrEmpty(hRel?.hostPortId))) ||
                    (vBlocked && (vRel?.needsRepair == true || string.IsNullOrEmpty(vRel?.visitorPortId))))
                    reason = "原对接关系缺少端口 ID，无法唯一推断；请先解除或修复（不随机占位）。";
                else
                    reason = "未找到双端精确匹配的对接关系（指定口与关系记录不一致）。";
                return false;
            }
            return ValidateDockedRelation(relation, out reason);
        }

        /// <summary>T6 执行前复核：关系存在、双方船籍/端口仍有效、模式与地图一致、能力与模式一致。</summary>
        public static bool ValidateDockedRelation(CraftDockRelation? relation, out string reason)
        {
            reason = "";
            if (relation == null) { reason = "对接关系为空。"; return false; }
            if (relation.needsRepair || string.IsNullOrEmpty(relation.hostPortId) || string.IsNullOrEmpty(relation.visitorPortId))
            {
                reason = "原对接关系缺少端口 ID 且无法唯一推断（待解除或修复；不随机占位）。";
                return false;
            }
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) { reason = "缺少船籍表。"; return false; }
            CraftRecord? host = registry.Get(relation.hostCraftId);
            CraftRecord? visitor = registry.Get(relation.visitorCraftId);
            if (host == null || visitor == null) { reason = "对接关系引用了不存在的船籍。"; return false; }
            if (host.state is CraftState.Destroyed or CraftState.Merged || visitor.state is CraftState.Destroyed or CraftState.Merged)
            {
                reason = "对接双方至少一方已不存在（销毁/并入）。";
                return false;
            }
            DockInterface? hi = FindPort(host, relation.hostPortId);
            DockInterface? vi = FindPort(visitor, relation.visitorPortId);
            if (hi == null) { reason = $"主船 #{host.craftId} 的端口 {relation.hostPortId} 已不存在（拆除/损毁？）。"; return false; }
            if (vi == null) { reason = $"来船 #{visitor.craftId} 的端口 {relation.visitorPortId} 已不存在（拆除/损毁？）。"; return false; }
            if (relation.mode == DockMode.Mechanical)
            {
                if (!hi.SupportsMechanical || !vi.SupportsMechanical) { reason = "机械关系引用的端口不支持机械对接。"; return false; }
                if (host.mapId >= 0 && host.mapId == visitor.mapId) { reason = "机械对接关系的两船却共享地图。"; return false; }
                if (relation.mapMode != DockingMapMode.SeparateMaps) { reason = "机械关系不应共享地图；请在模组内拒绝。"; return false; }
                if ((relation.capabilities & DockTransferCapabilities.Crew) != 0) { reason = "机械对接不得授予跨图步行（Crew）。"; return false; }
            }
            else
            {
                if (!hi.SupportsTraversable || !vi.SupportsTraversable) { reason = "可通行关系引用的端口不支持可通行对接。"; return false; }
                if (relation.mapId < 0 || host.mapId != relation.mapId || visitor.mapId != relation.mapId)
                {
                    reason = $"可通行关系记录的地图 {relation.mapId} 与双方实际地图（主 {host.mapId} / 客 {visitor.mapId}）不一致。";
                    return false;
                }
            }
            return true;
        }

        /// <summary>按关系读取互通能力（机械关系永不含 Crew；Boarding = 容器人员交接）。</summary>
        public static DockTransferCapabilities GetRelationCapabilities(CraftDockRelation? relation)
        {
            if (relation == null) return DockTransferCapabilities.None;
            DockTransferCapabilities caps = relation.capabilities;
            if (!string.IsNullOrEmpty(relation.hostPortId) && !string.IsNullOrEmpty(relation.visitorPortId))
            {
                CraftRegistry? registry = CraftRegistry.Instance;
                CraftRecord? host = registry?.Get(relation.hostCraftId);
                CraftRecord? visitor = registry?.Get(relation.visitorCraftId);
                DockInterface? hi = host != null ? FindPort(host, relation.hostPortId) : null;
                DockInterface? vi = visitor != null ? FindPort(visitor, relation.visitorPortId) : null;
                if (hi != null && vi != null)
                {
                    caps = hi.Transfers & vi.Transfers;
                    if (hi.SupportsMechanical && hi.SupportsTraversable && vi.SupportsMechanical && vi.SupportsTraversable)
                        caps |= DockTransferCapabilities.Boarding;
                }
            }
            if (relation.mode == DockMode.Mechanical) caps &= ~DockTransferCapabilities.Crew;
            return caps;
        }

        /// <summary>端点解析：返回两船当前的真实口（校验失败返回 null 并给原因）。</summary>
        public static bool TryResolveRelationPorts(CraftDockRelation relation, out DockInterface? hostInterface,
            out DockInterface? visitorInterface, out string reason)
        {
            hostInterface = null;
            visitorInterface = null;
            reason = "";
            if (relation == null) { reason = "关系为空。"; return false; }
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? host = registry?.Get(relation.hostCraftId);
            CraftRecord? visitor = registry?.Get(relation.visitorCraftId);
            if (host == null || visitor == null) { reason = "关系引用的船籍不存在。"; return false; }
            if (string.IsNullOrEmpty(relation.hostPortId) || string.IsNullOrEmpty(relation.visitorPortId))
            {
                reason = "关系缺少端口 ID（待解除/修复）。";
                return false;
            }
            hostInterface = FindPort(host, relation.hostPortId);
            visitorInterface = FindPort(visitor, relation.visitorPortId);
            if (hostInterface == null || visitorInterface == null)
            {
                reason = "关系引用的端口已不存在（拆除/损毁）。";
                return false;
            }
            return true;
        }

        /// <summary>T5 双端原子预留。同一 operationId 幂等；同口竞争只允许一方成功。</summary>
        public static bool TryReservePorts(PortRef hostPort, PortRef visitorPort, string operationId,
            out CraftDockPortReservation? reservation, out string reason)
            => TryReservePorts(hostPort, visitorPort, operationId, DockMode.Mechanical, out reservation, out reason);

        /// <summary>预留有效期（tick）；超时自动释放。0 tick（离线托管）不过期。</summary>
        public const int ReservationTtlTicks = 600;

        public static bool TryReservePorts(PortRef hostPort, PortRef visitorPort, string operationId, DockMode mode,
            out CraftDockPortReservation? reservation, out string reason)
        {
            reservation = null;
            reason = "";
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (registry == null || ledger == null || Current.Game == null) { reason = "不在游戏内，无法预留端口。"; return false; }
            if (string.IsNullOrWhiteSpace(operationId)) { reason = "缺少 operationId，无法预留端口。"; return false; }
            if (!hostPort.IsValid || !visitorPort.IsValid) { reason = "端口引用无效（需 craftId + 稳定 portId）。"; return false; }
            if (hostPort.craftId == visitorPort.craftId) { reason = "主船与来船不能是同一艘船。"; return false; }
            ReleaseExpiredReservations();
            CraftRecord? host = registry.Get(hostPort.craftId);
            CraftRecord? visitor = registry.Get(visitorPort.craftId);
            if (host == null || visitor == null) { reason = "主船/来船不存在。"; return false; }
            CraftDockPortReservation? existing = ledger.FindReservation(operationId);
            if (existing != null)
            {
                if (existing.HostPort == hostPort && existing.VisitorPort == visitorPort && existing.mode == mode)
                {
                    reservation = existing;
                    return true;
                }
                reason = $"操作 {operationId} 已预留给其他端口对，拒绝混用。";
                return false;
            }
            DockInterface? hi = FindPort(host, hostPort.portId);
            DockInterface? vi = FindPort(visitor, visitorPort.portId);
            if (hi == null) { reason = $"主船 #{host.craftId} 不存在端口 {hostPort.portId}。"; return false; }
            if (vi == null) { reason = $"来船 #{visitor.craftId} 不存在端口 {visitorPort.portId}。"; return false; }
            bool traversable = mode == DockMode.Traversable;
            if (traversable && (!hi.SupportsTraversable || !vi.SupportsTraversable))
            {
                reason = $"端口对 {hostPort} ↔ {visitorPort} 不支持可通行对接；不会自动改成机械对接。";
                return false;
            }
            if (!traversable && (!hi.SupportsMechanical || !vi.SupportsMechanical))
            {
                reason = $"端口对 {hostPort} ↔ {visitorPort} 不支持机械对接。";
                return false;
            }
            if (ledger.IsPortOccupied(hostPort, out CraftDockRelation? hostOccupied)) { reason = DescribePortBlocked(hostPort, hostOccupied); return false; }
            if (ledger.IsPortOccupied(visitorPort, out CraftDockRelation? visitorOccupied)) { reason = DescribePortBlocked(visitorPort, visitorOccupied); return false; }
            if (ledger.FindAll(visitor.craftId).Count > 0)
            {
                reason = $"来船 #{visitor.craftId} 已有对接关系，请先分离后再对接。";
                return false;
            }
            List<CraftDockRelation> hostRelations = ledger.FindAll(host.craftId);
            if (hostRelations.Count > 0 &&
                (!CraftCapabilityService.Has(host, CraftCapabilities.DockHost) || hostRelations.Any(r => r.visitorCraftId == host.craftId)))
            {
                reason = $"主船 #{host.craftId} 已有对接关系，请先分离后再对接（多口停靠需要停靠宿主能力）。";
                return false;
            }
            if (ledger.IsPortReserved(hostPort, operationId, out CraftDockPortReservation? r1))
            {
                reason = $"端口 {hostPort} 已被操作 {r1!.operationId} 预留。";
                return false;
            }
            if (ledger.IsPortReserved(visitorPort, operationId, out CraftDockPortReservation? r2))
            {
                reason = $"端口 {visitorPort} 已被操作 {r2!.operationId} 预留。";
                return false;
            }
            int now = CurrentTickSafe();
            reservation = new CraftDockPortReservation
            {
                operationId = operationId,
                hostCraftId = hostPort.craftId,
                visitorCraftId = visitorPort.craftId,
                hostPortId = hostPort.portId,
                visitorPortId = visitorPort.portId,
                mode = mode,
                createdTick = now,
                expiresTick = now > 0 ? now + ReservationTtlTicks : 0
            };
            ledger.AddOrReplaceReservation(reservation);
            return true;
        }

        public static bool ReleaseReservation(string operationId)
            => CraftDockingLedger.Instance?.RemoveReservation(operationId) ?? false;

        public static int ReleaseExpiredReservations()
        {
            int now = CurrentTickSafe();
            return now > 0 ? CraftDockingLedger.Instance?.RemoveExpiredReservations(now) ?? 0 : 0;
        }

        private static string DescribePortBlocked(PortRef port, CraftDockRelation? relation)
        {
            if (relation == null) return $"端口 {port} 已被占用。";
            bool legacy = relation.needsRepair || string.IsNullOrEmpty(port.portId) ||
                          (relation.hostCraftId == port.craftId && string.IsNullOrEmpty(relation.hostPortId)) ||
                          (relation.visitorCraftId == port.craftId && string.IsNullOrEmpty(relation.visitorPortId));
            if (legacy)
                return $"端口 {port} 的原对接关系缺少端口 ID，无法唯一推断：待解除或修复（不随机占位，也不会重复生成船）。";
            int partner = relation.PartnerOf(port.craftId);
            return $"端口 {port} 已被船 #{partner} 占用（关系 {(string.IsNullOrEmpty(relation.relationId) ? relation.operationId : relation.relationId)}）。";
        }

        // ── T5 建筑来源口：建成登记 / 拆除注销 / 稳定 ID ─────────────────────

        /// <summary>玩家可建通用口建筑的稳定 ID 前缀（新建筑 = port:ThingID；与来源实例一一对应）。</summary>
        public const string GeneratedPortPrefix = "port:";

        /// <summary>
        /// 建筑来源口登记：由建筑 ThingID 持久绑定到稳定 portId；首站核心外壁 Part 的两个旧口按外法线匹配时
        /// 复用其 id（port-a/port-b），使地图建筑与 3D 表现对应同一个口；其余新建筑用 port:ThingID。
        /// 同名 Part 口被船体登记口抑制（拆掉后不会复活；记录保留禁用墓碑继续抑制）。
        /// </summary>
        public static bool RegisterDockingPortFromBuilding(Building building, out string portId, out string reason,
            float width = 2f, float height = 2f, float channelMinLength = 0.5f, float channelMaxLength = 8f,
            bool supportsTraversable = true, bool supportsMechanical = true,
            bool sharePower = true, bool shareFuel = true, bool shareCargo = true)
        {
            portId = "";
            reason = "";
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (registry == null || ledger == null || Current.Game == null) { reason = "不在游戏内，不能登记对接口。"; return false; }
            if (building == null || building.Map == null || !building.Spawned) { reason = "对接口建筑不在已加载地图上。"; return false; }
            Map map = building.Map;
            CraftRecord? craft = registry.GetBaseCraft(map);
            if (craft == null) { reason = "地图上没有基准船籍（站体尚未绑定），稍后重试。"; return false; }
            if (building.thingIDNumber < 0) { reason = "对接口建筑缺少稳定 ThingID。"; return false; }
            CraftDockPortBinding? existing = ledger.FindBinding(map.uniqueID, building.thingIDNumber);
            if (existing != null && existing.active && !string.IsNullOrEmpty(existing.portId))
                portId = existing.portId;

            (int lx, int lz) = CraftMapMath.MapCellToLocal(craft, building.Position);
            int dx = 0, dz = 0;
            int rot = building.Rotation.AsInt;
            if (rot == 1) { dx = 1; }
            else if (rot == 2) { dz = -1; }
            else if (rot == 3) { dx = -1; }
            else
            {
                // 默认朝向：从船体原点指向建筑所在侧的外法线（首站 (1,3)/(5,3) 两口 → -X/+X；外壁新建口同理）。
                if (lx != 0 && Math.Abs(lx) >= Math.Abs(lz)) dx = Math.Sign(lx);
                else if (lz != 0) dz = Math.Sign(lz);
                else dz = 1;
            }
            var normal = new System.Numerics.Vector3(dx, 0f, dz);

            bool adopted = false;
            string adoptedPartId = "";
            if (string.IsNullOrEmpty(portId))
            {
                var usedPartIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (CraftDockPortBinding b in ledger.PortBindings)
                    if (b != null && b.craftId == craft.craftId && b.adoptedFromPart && !string.IsNullOrEmpty(b.adoptedPartInterfaceId))
                        usedPartIds.Add(b.adoptedPartInterfaceId);
                CraftDesign? design = BuildDockingDesign(craft, out _);
                if (design != null)
                {
                    foreach (PartPlacement p in design.ActiveParts)
                    {
                        if (p == null) continue;
                        foreach (ResolvedInterface ri in ShipGeometry.EnumerateInterfaces(design, p.instanceId, CraftPartCatalog.TryLookup))
                        {
                            if (ri.definition == null || ri.definition.kind != CraftMountKind.Docking) continue;
                            if (usedPartIds.Contains(ri.definition.id)) continue;
                            if (System.Numerics.Vector3.Dot(ri.worldNormal, normal) < 0.9f) continue;
                            if (System.Numerics.Vector3.Dot(ri.worldPosition, normal) < 0.5f) continue;
                            adopted = true;
                            adoptedPartId = ri.definition.id;
                            portId = ri.definition.id;
                            break;
                        }
                        if (adopted) break;
                    }
                }
                if (string.IsNullOrEmpty(portId)) portId = GeneratedPortPrefix + building.thingIDNumber;
            }

            var binding = new CraftDockPortBinding
            {
                craftId = craft.craftId,
                portId = portId,
                mapId = map.uniqueID,
                thingId = building.thingIDNumber,
                cellX = building.Position.x,
                cellZ = building.Position.z,
                active = true,
                adoptedFromPart = adopted || (existing?.adoptedFromPart ?? false),
                adoptedPartInterfaceId = adopted ? adoptedPartId : existing?.adoptedPartInterfaceId ?? ""
            };
            ledger.AddOrReplaceBinding(binding);
            UpsertCarriedPort(craft, portId, new System.Numerics.Vector3(lx, 0f, lz), normal,
                width, height, channelMinLength, channelMaxLength, supportsTraversable, supportsMechanical,
                sharePower, shareFuel, shareCargo);
            return true;
        }

        private static void UpsertCarriedPort(CraftRecord craft, string portId, System.Numerics.Vector3 localPosition,
            System.Numerics.Vector3 normal, float width, float height, float channelMinLength, float channelMaxLength,
            bool supportsTraversable, bool supportsMechanical, bool sharePower, bool shareFuel, bool shareCargo)
        {
            if (craft.dockingInterfaces == null) craft.dockingInterfaces = new List<CraftPartInterfaceDef>();
            craft.dockingInterfaces.RemoveAll(x => x == null || x.id == portId);
            System.Numerics.Vector3 n = System.Numerics.Vector3.Normalize(normal);
            System.Numerics.Vector3 u = System.Numerics.Vector3.UnitZ - n * System.Numerics.Vector3.Dot(System.Numerics.Vector3.UnitZ, n);
            if (u.LengthSquared() < 1e-8f) u = System.Numerics.Vector3.UnitY;
            u = System.Numerics.Vector3.Normalize(u);
            craft.dockingInterfaces.Add(new CraftPartInterfaceDef
            {
                id = portId, kind = CraftMountKind.Docking,
                x = localPosition.X, y = localPosition.Y, z = localPosition.Z,
                normalX = n.X, normalY = n.Y, normalZ = n.Z,
                upX = u.X, upY = u.Y, upZ = u.Z,
                width = width, height = height,
                channelMinLength = channelMinLength, channelMaxLength = channelMaxLength,
                supportsTraversable = supportsTraversable, supportsMechanical = supportsMechanical,
                sharePower = sharePower, shareFuel = shareFuel, shareCargo = shareCargo
            });
        }

        /// <summary>建筑拆除/销毁后注销来源口：新生成口移除；复用 Part 旧 id 的口保留禁用墓碑（抑制 Part 口复活）。</summary>
        public static bool UnregisterDockingPortFromBuilding(Building building, out string portId, out string reason, Map? fallbackMap = null)
        {
            portId = "";
            reason = "";
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            Map? map = building?.Map ?? fallbackMap;
            if (ledger == null || registry == null || building == null || map == null) { reason = "不在游戏内，无法注销对接口。"; return false; }
            CraftDockPortBinding? binding = ledger.FindBinding(map.uniqueID, building.thingIDNumber);
            if (binding == null) { reason = "该建筑没有已登记的对接口绑定。"; return false; }
            string resolvedPortId = binding.portId;
            portId = resolvedPortId;
            binding.active = false;
            ledger.AddOrReplaceBinding(binding);
            CraftRecord? craft = registry.Get(binding.craftId);
            if (craft != null && craft.dockingInterfaces != null)
            {
                if (binding.adoptedFromPart)
                {
                    CraftPartInterfaceDef? iface = craft.dockingInterfaces.FirstOrDefault(x => x != null && x.id == resolvedPortId);
                    if (iface == null)
                        craft.dockingInterfaces.Add(new CraftPartInterfaceDef { id = resolvedPortId, kind = CraftMountKind.Docking });
                    iface = craft.dockingInterfaces.FirstOrDefault(x => x != null && x.id == resolvedPortId);
                    if (iface != null)
                    {
                        iface.supportsTraversable = false;
                        iface.supportsMechanical = false;
                        iface.sharePower = false;
                        iface.shareFuel = false;
                        iface.shareCargo = false;
                    }
                }
                else
                {
                    craft.dockingInterfaces.RemoveAll(x => x == null || x.id == resolvedPortId);
                }
            }
            return true;
        }

        /// <summary>读档/对账时核对建筑来源口：源建筑不存在则注销（无建筑的地图无法核对时跳过，不猜）。</summary>
        public static int ReconcilePortBindings()
        {
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (ledger == null || registry == null) return 0;
            int repaired = 0;
            foreach (CraftDockPortBinding binding in ledger.PortBindings.ToList())
            {
                if (binding == null || !binding.active) continue;
                Map? map = CraftRegistry.FindMap(binding.mapId);
                if (map == null || map.thingGrid == null) continue;
                bool found = false;
                try
                {
                    var cell = new IntVec3(binding.cellX, 0, binding.cellZ);
                    if (cell.InBounds(map))
                    {
                        foreach (Thing thing in map.thingGrid.ThingsListAt(cell))
                        {
                            if (thing != null && !thing.Destroyed && thing.thingIDNumber == binding.thingId && thing is Building)
                            { found = true; break; }
                        }
                    }
                }
                catch { continue; }
                if (found) continue;
                binding.active = false;
                ledger.AddOrReplaceBinding(binding);
                CraftRecord? craft = registry.Get(binding.craftId);
                if (craft?.dockingInterfaces != null)
                {
                    if (binding.adoptedFromPart)
                    {
                        CraftPartInterfaceDef? iface = craft.dockingInterfaces.FirstOrDefault(x => x != null && x.id == binding.portId);
                        if (iface != null) { iface.supportsTraversable = false; iface.supportsMechanical = false; iface.sharePower = false; iface.shareFuel = false; iface.shareCargo = false; }
                    }
                    else craft.dockingInterfaces.RemoveAll(x => x == null || x.id == binding.portId);
                }
                repaired++;
            }
            return repaired;
        }

        // ── T5 停靠物理保持（相对位姿 + 接近校验）────────────────────────────

        private static bool ValidateApproach(CraftRecord host, CraftRecord visitor, out float distanceKm,
            out float relVelMps, out int captureTick, out string blocker)
        {
            distanceKm = -1f;
            relVelMps = -1f;
            captureTick = CurrentTickSafe();
            blocker = "";
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return true; // 离线托管测试/无太空宿主：没有可漂移的旧轨道
            SpaceEntityGroup? hg = host.groupId >= 0 ? sg.GetGroupById(host.groupId) : null;
            SpaceEntityGroup? vg = visitor.groupId >= 0 ? sg.GetGroupById(visitor.groupId) : null;
            if (hg == null && vg == null) return true; // 尚未建立实体/编组（例如地面阶段）
            if (hg == null || vg == null) { blocker = "停靠被拒：一方没有可用轨道编组，无法校验接近与保持相对位姿（不会报告成功后把船留在旧轨道）。"; return false; }
            if (!hg.IsActive || !vg.IsActive) { blocker = "停靠被拒：停靠双方至少一方编组不活跃，无法保持相对位姿。"; return false; }
            if (hg.GroupId == vg.GroupId) { distanceKm = 0f; relVelMps = 0f; return true; }
            if (hg.CelestialBodyId != vg.CelestialBodyId)
            {
                blocker = "停靠被拒：双方不在同一中心天体/参考系，无法保持相对位姿。";
                return false;
            }
            DVector3 dp = vg.CurrentOrbit.positionSystem.v - hg.CurrentOrbit.positionSystem.v;
            DVector3 dv = vg.CurrentOrbit.velocitySystem.v - hg.CurrentOrbit.velocitySystem.v;
            distanceKm = (float)(dp.magnitude / 1000.0);
            relVelMps = (float)dv.magnitude;
            double maxDistMeters = Math.Min(hg.rendezvousArriveDist, vg.rendezvousArriveDist);
            double maxRelVel = Math.Min(hg.rendezvousArriveRelVel, vg.rendezvousArriveRelVel);
            if (!(maxDistMeters > 0.0) || !(maxRelVel > 0.0)) { blocker = "停靠被拒：编组交会到达阈值无效，无法校验接近。"; return false; }
            if (distanceKm * 1000.0 > maxDistMeters)
            {
                blocker = $"停靠被拒：交会距离 {distanceKm:0.###} km 超过到达阈值 {maxDistMeters / 1000.0:0.###} km；请先完成交会再对接。";
                return false;
            }
            if (relVelMps > maxRelVel)
            {
                blocker = $"停靠被拒：相对速度 {relVelMps:0.##} m/s 超过到达阈值 {maxRelVel:0.##} m/s；请先匹配速度再对接。";
                return false;
            }
            return true;
        }

        private static bool TryComputeDockedVisitorOrbit(SpaceEntityGroup hostGroup, CraftDockRelation relation,
            out OrbitState desired)
        {
            desired = default;
            if (hostGroup == null || relation == null) return false;
            DVector3 hostPos = hostGroup.CurrentOrbit.positionSystem.v;
            DVector3 hostVel = hostGroup.CurrentOrbit.velocitySystem.v;
            DQuaternion hostRot = hostGroup.CurrentOrbit.rotation;
            System.Numerics.Vector3 localOffset = relation.RelativePosition;
            var hostRotManaged = new System.Numerics.Quaternion((float)hostRot.x, (float)hostRot.y, (float)hostRot.z, (float)hostRot.w);
            System.Numerics.Vector3 rotatedOffset = ShipMath.Rotate(localOffset, hostRotManaged);
            DVector3 offsetSystem = new DVector3(rotatedOffset.X, rotatedOffset.Y, rotatedOffset.Z);
            DVector3 visitorPos = hostPos + offsetSystem;
            DVector3 visitorVel = hostVel + DVector3.Cross(hostGroup.angularVelocity, offsetSystem);
            System.Numerics.Quaternion localRot = relation.RelativeRotation;
            var localRotNative = new DQuaternion(localRot.X, localRot.Y, localRot.Z, localRot.W);
            DQuaternion visitorRot = hostRot * localRotNative;
            desired = new OrbitState
            {
                positionSystem = (SystemVec3)visitorPos,
                velocitySystem = (SystemVec3)visitorVel,
                rotation = visitorRot
            };
            return true;
        }

        private static bool ApplyCouplingNow(CraftDockRelation relation, CraftRecord host, CraftRecord visitor, out string blocker)
        {
            blocker = "";
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null)
            {
                relation.physicalCoupled = true; // 离线/无太空宿主：没有旧轨道可留下；真实物理保持需游戏内验证
                return true;
            }
            SpaceEntityGroup? hg = host.groupId >= 0 ? sg.GetGroupById(host.groupId) : null;
            SpaceEntityGroup? vg = visitor.groupId >= 0 ? sg.GetGroupById(visitor.groupId) : null;
            if (hg == null && vg == null) { relation.physicalCoupled = true; return true; }
            if (hg == null || vg == null) { blocker = "停靠被拒：一方没有可用轨道编组，无法保持相对位姿。"; return false; }
            if (!hg.IsActive || !vg.IsActive) { blocker = "停靠被拒：停靠双方至少一方编组不活跃。"; return false; }
            if (hg.GroupId == vg.GroupId) { relation.physicalCoupled = true; return true; }
            if (hg.CelestialBodyId != vg.CelestialBodyId) { blocker = "停靠被拒：双方不在同一中心天体/参考系。"; return false; }
            if (!TryComputeDockedVisitorOrbit(hg, relation, out OrbitState desired)) { blocker = "停靠被拒：无法计算停靠相对位姿。"; return false; }
            sg.UpdateGroupOrbit(visitor.groupId, desired);
            relation.physicalCoupled = true;
            return true;
        }

        /// <summary>
        /// 每 tick 约束更新：把已耦合的来船编队拉到“主机位姿 + 关系相对位姿”，复用 SpaceGameComp.UpdateGroupOrbit。
        /// 返回本 tick 实际执行耦合的关系数。真实解析圆轨/机动下的表现需游戏内验收（托管测试只验状态运算）。
        /// </summary>
        public static int TickPhysicalCoupling()
        {
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (ledger == null || registry == null || sg == null) return 0;
            int applied = 0;
            foreach (CraftDockRelation relation in ledger.Relations.ToList())
            {
                if (relation == null || relation.needsRepair || !relation.physicalCoupled) continue;
                CraftRecord? host = registry.Get(relation.hostCraftId);
                CraftRecord? visitor = registry.Get(relation.visitorCraftId);
                if (host == null || visitor == null) continue;
                SpaceEntityGroup? hg = host.groupId >= 0 ? sg.GetGroupById(host.groupId) : null;
                SpaceEntityGroup? vg = visitor.groupId >= 0 ? sg.GetGroupById(visitor.groupId) : null;
                if (hg == null || vg == null || hg.GroupId == vg.GroupId) continue;
                if (!hg.IsActive || !vg.IsActive) continue;
                if (hg.CelestialBodyId != vg.CelestialBodyId) continue;
                if (!TryComputeDockedVisitorOrbit(hg, relation, out OrbitState desired)) continue;
                sg.UpdateGroupOrbit(visitor.groupId, desired);
                applied++;
            }
            return applied;
        }

        // ── 规划 ────────────────────────────────────────────────────────────

        private static List<DockCandidate> FilterAvailableCandidates(CraftRecord host, CraftRecord visitor,
            List<DockCandidate> candidates, string? operationId, out string blockedReason)
        {
            blockedReason = "";
            var usable = new List<DockCandidate>();
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (ledger == null) { usable.AddRange(candidates); return usable; }
            CraftDockPortReservation? ownReservation = string.IsNullOrEmpty(operationId) ? null : ledger.FindReservation(operationId);
            if (ownReservation != null &&
                (ownReservation.hostCraftId != host.craftId || ownReservation.visitorCraftId != visitor.craftId))
            {
                blockedReason = $"操作 {operationId} 的预留属于其他船对，拒绝混用。";
                return usable;
            }
            foreach (DockCandidate cand in candidates)
            {
                if (cand?.hostInterface == null || cand.visitorInterface == null) continue;
                var hp = new PortRef(host.craftId, cand.hostInterface.portId);
                var vp = new PortRef(visitor.craftId, cand.visitorInterface.portId);
                if (ownReservation != null && (ownReservation.HostPort != hp || ownReservation.VisitorPort != vp)) continue;
                bool blocked = false;
                if (ledger.IsPortOccupied(hp, out CraftDockRelation? hostOccupied))
                {
                    blocked = true;
                    blockedReason = DescribePortBlocked(hp, hostOccupied);
                }
                else if (ledger.IsPortOccupied(vp, out CraftDockRelation? visitorOccupied))
                {
                    blocked = true;
                    blockedReason = DescribePortBlocked(vp, visitorOccupied);
                }
                else if (ledger.IsPortReserved(hp, operationId, out CraftDockPortReservation? hostReserved))
                {
                    blocked = true;
                    blockedReason = $"端口 {hp} 已被操作 {hostReserved!.operationId} 预留。";
                }
                else if (ledger.IsPortReserved(vp, operationId, out CraftDockPortReservation? visitorReserved))
                {
                    blocked = true;
                    blockedReason = $"端口 {vp} 已被操作 {visitorReserved!.operationId} 预留。";
                }
                if (!blocked) usable.Add(cand);
            }
            if (usable.Count == 0 && string.IsNullOrEmpty(blockedReason) && ownReservation != null)
                blockedReason = $"操作 {operationId} 预留的端口 {ownReservation.HostPort} ↔ {ownReservation.VisitorPort} 与当前几何候选不匹配（船位/朝向已变化）。";
            return usable;
        }

        /// <summary>
        /// 规划对接（可能为确保目标图归属组件而初始化基准船籍，但不迁移任何船/格）。
        /// request.mode=Traversable 且只有机械可行时：除非 request.allowMechanicalFallback，否则返回失败并带机械可行提示。
        /// operationId：可选，用于忽略本次操作自己的端口预留并阻塞其他操作的预留/占用。
        /// </summary>
        public static CraftDockingPlan PlanDock(CraftRecord host, CraftRecord visitor, DockRequest? request = null,
            bool allowJointMap = false, CraftPartShapeLookup? lookup = null, string? operationId = null)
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
            ReleaseExpiredReservations();
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (ledger != null)
            {
                if (ledger.FindAll(visitor.craftId).Count > 0)
                {
                    plan.message = $"来船 #{visitor.craftId} 已有对接关系，请先分离后再对接。";
                    return plan;
                }
                List<CraftDockRelation> hostRelations = ledger.FindAll(host.craftId);
                if (hostRelations.Count > 0 &&
                    (!CraftCapabilityService.Has(host, CraftCapabilities.DockHost) || hostRelations.Any(x => x.visitorCraftId == host.craftId)))
                {
                    plan.message = $"主船 #{host.craftId} 已有对接关系，请先分离后再对接（多口停靠需要停靠宿主能力）。";
                    return plan;
                }
            }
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
            List<DockCandidate> usable = FilterAvailableCandidates(host, visitor, search.search.candidates, operationId, out string blockedReason);
            if (usable.Count == 0)
            {
                plan.message = string.IsNullOrEmpty(blockedReason)
                    ? "没有空闲且兼容的端口（已占用/已预留）；不随机占位。"
                    : blockedReason;
                return plan;
            }
            DockCandidate candidate = usable[0];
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
                if (visitorMap == null)
                    plan.message = $"来船 #{visitor.craftId} 的地图 {visitor.mapId} 未加载/已封存：可通行对接需先恢复来船地图（取档）；失败时给出原因，不会自动改机械、吞并来船或重建站图。";
                else
                    plan.message = $"主船 #{host.craftId} 的地图 {host.mapId} 未加载/已封存：可通行对接需先恢复主船地图（取档）；不会自动改机械、吞并来船或重建站图。";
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
            foreach (DockCandidate cand in usable)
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
            CraftDockingLedger ledger = CraftDockingLedger.Require();
            ReleaseExpiredReservations();
            // 幂等：以关系表为准（多口主船的 dockedWithCraftId 只指第一艘，不能再拿它判重）。
            CraftDockRelation? existingPair = ledger.FindAll(hostCraftId)
                .FirstOrDefault(r => r.visitorCraftId == visitorCraftId || r.hostCraftId == visitorCraftId);
            if (existingPair != null)
            {
                result.status = CraftDockStatus.AlreadyDocked;
                result.success = true;
                result.operationId = existingPair.operationId;
                result.relationId = existingPair.relationId;
                result.hostPortId = existingPair.hostPortId;
                result.visitorPortId = existingPair.visitorPortId;
                result.mode = existingPair.mode;
                result.mapMode = existingPair.mapMode;
                result.relation = existingPair;
                result.message = existingPair.mode == DockMode.Mechanical
                    ? "两船已有机械对接关系，无需重复执行。"
                    : "两船已经共享地图并对接，无需重复执行。";
                return result;
            }
            if (ledger.FindAll(visitorCraftId).Count > 0)
            {
                result.message = "来船已有对接关系，请先分离后再对接。";
                return result;
            }
            List<CraftDockRelation> hostRelations = ledger.FindAll(hostCraftId);
            if (hostRelations.Count > 0 &&
                (!CraftCapabilityService.Has(host, CraftCapabilities.DockHost) || hostRelations.Any(r => r.visitorCraftId == hostCraftId)))
            {
                result.message = "主船已有对接关系，请先分离后再对接（多口停靠需要停靠宿主能力）。";
                return result;
            }
            request ??= new DockRequest { mode = DockMode.Traversable };
            string op = !string.IsNullOrWhiteSpace(operationId)
                ? operationId!
                : request.mode == DockMode.Traversable ? BuildOperationId(host, visitor) : BuildMechanicalOperationId(host, visitor, request);
            result.operationId = op;
            CraftDockingPlan plan = PlanDock(host, visitor, request, allowJointMap, CraftPartCatalog.TryLookup, op);
            result.failures = plan.failures;
            result.mechanicalAlternativeAvailable = plan.mechanicalAlternativeAvailable;
            result.mode = plan.mode;
            result.mapMode = plan.mapMode;
            result.capabilities = plan.candidate != null
                ? GetRelationCapabilities(host, visitor, plan.candidate, plan.mode)
                : DockTransferCapabilities.None;
            if (!plan.success || plan.candidate == null)
            {
                ReleaseReservation(op); // 对接被拒释放本次预约（只释放本操作 id）
                result.message = plan.message;
                result.blocker = plan.message;
                return result;
            }
            DockCandidate candidate = plan.candidate;
            var hostPort = new PortRef(host.craftId, candidate.hostInterface.portId);
            var visitorPort = new PortRef(visitor.craftId, candidate.visitorInterface.portId);
            result.hostPortId = hostPort.portId;
            result.visitorPortId = visitorPort.portId;
            result.capabilities = GetRelationCapabilities(host, visitor, candidate, plan.mode);

            // 双端原子预约：已由调用方预约则校验一致；否则由本次 Dock 原子预约，任何失败都释放。
            CraftDockPortReservation? preReserved = ledger.FindReservation(op);
            if (preReserved != null)
            {
                if (preReserved.HostPort != hostPort || preReserved.VisitorPort != visitorPort || preReserved.mode != plan.mode)
                {
                    ReleaseReservation(op);
                    result.message = $"操作 {op} 预留的端口/模式与本次对接不一致（预留 {preReserved.HostPort} ↔ {preReserved.VisitorPort} / {preReserved.mode}；本次 {hostPort} ↔ {visitorPort} / {plan.mode}）。";
                    result.blocker = result.message;
                    return result;
                }
            }
            else if (!TryReservePorts(hostPort, visitorPort, op, plan.mode, out _, out string reserveWhy))
            {
                result.message = reserveWhy;
                result.blocker = reserveWhy;
                return result;
            }

            if (!ValidateApproach(host, visitor, out float approachKm, out float approachVel, out int captureTick, out string approachBlocker))
            {
                ReleaseReservation(op);
                result.message = approachBlocker;
                result.blocker = approachBlocker;
                return result;
            }

            if (plan.mapMode == DockingMapMode.SeparateMaps)
            {
                // 机械对接：不迁移、不共享地图；记录关系/两端端口/模式/相对位姿与接近证据，并立即按相对位姿耦合。
                CraftDockRelation relation = BuildRelation(op, host, visitor, null, DockMode.Mechanical,
                    DockingMapMode.SeparateMaps, null, null, candidate, approachKm, approachVel, captureTick, approachVerified: approachKm >= 0f);
                ApplyDockRelation(host, visitor, relation, DockMode.Mechanical);
                if (!ApplyCouplingNow(relation, host, visitor, out string coupleBlocker))
                {
                    ledger.RemoveRelation(relation);
                    RebuildCraftDockSummary(host.craftId);
                    RebuildCraftDockSummary(visitor.craftId);
                    ReleaseReservation(op);
                    result.status = CraftDockStatus.Rejected;
                    result.message = coupleBlocker;
                    result.blocker = coupleBlocker;
                    return result;
                }
                ReleaseReservation(op);
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.relation = relation;
                result.relationId = relation.relationId;
                result.physicalCoupled = relation.physicalCoupled;
                result.message = plan.message + " 已记录两端端口/关系 ID/相对位姿；未迁移、未共享地图、未开放跨图步行。";
                return result;
            }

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
                        ReleaseReservation(op);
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
                        ReleaseReservation(op);
                        result.migrationFailures.AddRange(batch.failures);
                        result.message = batch.message;
                        return result;
                    }
                    bool alreadyCompleted = batch.status == CraftMoveBatchStatus.AlreadyCompleted;
                    CraftDockRelation relation = BuildRelation(op, host, visitor, keeper, DockMode.Traversable,
                        DockingMapMode.ReuseExistingMap, keeperMap, mover, candidate, approachKm, approachVel, captureTick, approachKm >= 0f);
                    foreach (DockCell cell in plan.channelCells)
                        if (finalizer.CreatedCells.Any(c => c.x == cell.x && c.z == cell.z))
                            relation.createdChannelCells.Add(new IntVec3(cell.x, 0, cell.z));
                    relation.channelTerrainDefName = channelTerrain.defName;
                    ApplyDockRelation(host, visitor, relation, DockMode.Traversable);
                    if (!ApplyCouplingNow(relation, host, visitor, out string coupleBlocker))
                    {
                        ledger.RemoveRelation(relation);
                        RebuildCraftDockSummary(host.craftId);
                        RebuildCraftDockSummary(visitor.craftId);
                        ReleaseReservation(op);
                        result.status = CraftDockStatus.Rejected;
                        result.message = coupleBlocker;
                        result.blocker = coupleBlocker;
                        return result;
                    }
                    ReleaseReservation(op);
                    result.relation = relation;
                    result.relationId = relation.relationId;
                    result.physicalCoupled = relation.physicalCoupled;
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
                    ReleaseReservation(op);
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
                    ReleaseReservation(op);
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
                    ReleaseReservation(op);
                    result.message = jointBatch.message;
                    return result;
                }
                CraftDockRelation jointRelation = BuildRelation(op, host, visitor, host, DockMode.Traversable,
                    DockingMapMode.NewJointMap, jointMap, visitor, candidate, approachKm, approachVel, captureTick, approachKm >= 0f);
                foreach (IntVec3 cell in jointFinalizer.CreatedCells)
                    jointRelation.createdChannelCells.Add(cell);
                jointRelation.channelTerrainDefName = channelTerrainJoint.defName;
                ApplyDockRelation(host, visitor, jointRelation, DockMode.Traversable);
                if (!ApplyCouplingNow(jointRelation, host, visitor, out string jointCoupleBlocker))
                {
                    ledger.RemoveRelation(jointRelation);
                    RebuildCraftDockSummary(host.craftId);
                    RebuildCraftDockSummary(visitor.craftId);
                    ReleaseReservation(op);
                    result.status = CraftDockStatus.Rejected;
                    result.message = jointCoupleBlocker;
                    result.blocker = jointCoupleBlocker;
                    return result;
                }
                ReleaseReservation(op);
                result.relation = jointRelation;
                result.relationId = jointRelation.relationId;
                result.physicalCoupled = jointRelation.physicalCoupled;
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.message = plan.message + $" 通道 {jointRelation.createdChannelCells.Count} 格（地形 {channelTerrainJoint.defName}），互通能力：{result.capabilities}。";
                return result;
            }
            catch (Exception e)
            {
                ReleaseReservation(op);
                result.message = "对接执行异常：" + e.Message;
                return result;
            }
        }

        private static string BuildOperationId(CraftRecord host, CraftRecord visitor)
            => "dock:" + host.craftId + ">" + visitor.craftId + ":" + host.mapId + "(" + host.originX + "," + host.originZ + "):" +
               visitor.mapId + "(" + visitor.originX + "," + visitor.originZ + "," + visitor.yawSteps + ")";

        private static string BuildMechanicalOperationId(CraftRecord host, CraftRecord visitor, DockRequest request)
        {
            string op = "dock-mech:" + host.craftId + ">" + visitor.craftId;
            if (request.hostPort is { IsValid: true } hp) op += "@" + hp.portId;
            if (request.visitorPort is { IsValid: true } vp) op += ">" + vp.portId;
            return op;
        }

        /// <summary>关系稳定 ID（按 operationId + 两端端口 ID 计算，确定性、可重放；不做随机占位）。</summary>
        public static string BuildRelationId(string operationId, string hostPortId, string visitorPortId)
            => "rel:" + (operationId ?? "") + "|" + (hostPortId ?? "") + "|" + (visitorPortId ?? "");

        private static CraftDockRelation BuildRelation(string op, CraftRecord host, CraftRecord visitor, CraftRecord? keeper,
            DockMode mode, DockingMapMode mapMode, Map? map, CraftRecord? mover, DockCandidate? candidate = null,
            float approachDistanceKm = -1f, float approachRelVelMps = -1f, int captureTick = -1, bool approachVerified = false)
        {
            string hostPortId = candidate?.hostInterface?.portId ?? "";
            string visitorPortId = candidate?.visitorInterface?.portId ?? "";
            return new CraftDockRelation
            {
                operationId = op,
                relationId = BuildRelationId(op, hostPortId, visitorPortId),
                hostCraftId = host.craftId,
                visitorCraftId = visitor.craftId,
                hostPortId = hostPortId,
                visitorPortId = visitorPortId,
                keeperCraftId = keeper?.craftId ?? -1,
                mode = mode,
                mapMode = mapMode,
                mapId = map?.uniqueID ?? -1,
                visitorOriginX = mover?.originX ?? visitor.originX,
                visitorOriginZ = mover?.originZ ?? visitor.originZ,
                visitorYawSteps = mover?.yawSteps ?? visitor.yawSteps,
                capabilities = candidate != null ? GetRelationCapabilities(host, visitor, candidate, mode) : DockTransferCapabilities.None,
                RelativePosition = candidate?.visitorPosition ?? default,
                RelativeRotation = candidate?.visitorRotation ?? System.Numerics.Quaternion.Identity,
                approachDistanceKm = approachDistanceKm,
                approachRelVelMps = approachRelVelMps,
                captureTick = captureTick,
                approachVerified = approachVerified
            };
        }

        /// <summary>按关系表重建某船的兼容摘要（dockedWithCraftId/dockMode/state）；多口主船只保留一个兼容读数。</summary>
        public static void RebuildCraftDockSummary(int craftId)
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            CraftRecord? craft = registry?.Get(craftId);
            if (craft == null || ledger == null) return;
            List<CraftDockRelation> rels = ledger.FindAll(craftId);
            CraftDockRelation? asVisitor = rels.FirstOrDefault(r => r.visitorCraftId == craftId);
            CraftDockRelation? asHost = rels.FirstOrDefault(r => r.hostCraftId == craftId);
            if (asVisitor != null)
            {
                craft.dockedWithCraftId = asVisitor.hostCraftId;
                craft.dockMode = asVisitor.mode;
            }
            else if (asHost != null)
            {
                craft.dockedWithCraftId = asHost.visitorCraftId;
                craft.dockMode = asHost.mode;
            }
            else
            {
                craft.dockedWithCraftId = -1;
                craft.dockMode = DockMode.Mechanical;
            }
            if (asVisitor != null)
            {
                if (craft.state != CraftState.Destroyed) craft.state = CraftState.Docked;
            }
            else if (craft.state == CraftState.Docked)
            {
                craft.state = CraftState.Ready;
            }
        }

        /// <summary>写入关系台账 + 按剩余关系重建双方 dockedWithCraftId/dockMode/state 兼容摘要（不迁移地图）。</summary>
        private static void ApplyDockRelation(CraftRecord host, CraftRecord visitor, CraftDockRelation relation, DockMode mode)
        {
            CraftDockingLedger.Require().AddOrReplace(relation);
            RebuildCraftDockSummary(host.craftId);
            RebuildCraftDockSummary(visitor.craftId);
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
            List<CraftDockRelation> asVisitor = relations.Where(r => r != null && r.visitorCraftId == craftId).ToList();
            if (asVisitor.Count == 1) return UndockRelation(asVisitor[0].relationId, craftId, operationId);
            if (asVisitor.Count > 1)
            {
                result.message = "该船有多条来访关系，请用 UndockRelation(relationId) 逐条释放（不批量清空其他关系）。";
                return result;
            }
            if (relations.Count > 0)
            {
                // 只剩“作为主船”的来访关系：按关系分离应由来访船一端发起，不能把主船的全部来访关系一起清掉。
                var names = string.Join("、", relations.Select(r =>
                {
                    CraftRecord? p = registry.Get(r.PartnerOf(craftId));
                    return p != null ? p.name + " #" + p.craftId : "#" + r.PartnerOf(craftId);
                }));
                result.message = $"主船 {craft.name} 不能通过 Undock 清除来访关系；请对具体来访船调用 UndockRelation(relationId)（当前来访：{names}）。";
                return result;
            }
            Map? map = CraftRegistry.FindMap(craft.mapId);
            if (map == null)
            {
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

        /// <summary>
        /// T5 按关系离站：由来访船一端发起，只解除指定 relationId 的关系与通道，并据剩余关系重建双方摘要。
        /// operationId 不是关系筛选器；旧关系缺 relationId 时按唯一 operationId 兜底。
        /// </summary>
        public static CraftDockResult UndockRelation(string relationId, int initiatorCraftId = -1, string? operationId = null)
        {
            var result = new CraftDockResult();
            var registry = CraftRegistry.Instance;
            if (registry == null || Current.Game == null) { result.message = "不在游戏内，无法按关系分离。"; return result; }
            CraftDockingLedger ledger = CraftDockingLedger.Require();
            CraftDockRelation? relation = ledger.FindByRelationId(relationId);
            if (relation == null && !string.IsNullOrWhiteSpace(relationId))
            {
                List<CraftDockRelation> byOp = ledger.Relations.Where(r => r != null && string.Equals(r.operationId, relationId, StringComparison.Ordinal)).ToList();
                if (byOp.Count == 1) relation = byOp[0];
            }
            if (relation == null)
            {
                result.message = $"找不到对接关系 {relationId}（operationId 不等同于 relationId；请使用关系 ID 或具体来访船 craftId）。";
                return result;
            }
            result.hostCraftId = relation.hostCraftId;
            result.visitorCraftId = relation.visitorCraftId;
            result.relationId = relation.relationId;
            result.operationId = relation.operationId;
            result.mode = relation.mode;
            result.mapMode = relation.mapMode;
            result.hostPortId = relation.hostPortId;
            result.visitorPortId = relation.visitorPortId;
            result.relation = relation;
            if (initiatorCraftId >= 0 && initiatorCraftId != relation.visitorCraftId)
            {
                result.message = "按关系分离只能由来访船一端发起（主船/站不能代拆关系；请对具体来访船操作）。";
                return result;
            }
            CraftRecord? host = registry.Get(relation.hostCraftId);
            CraftRecord? visitor = registry.Get(relation.visitorCraftId);
            if (host == null || visitor == null)
            {
                result.message = "对接关系引用了不存在的船籍，无法按关系分离；可用 ReconcileAndRepair 清理失效关系。";
                return result;
            }
            if (relation.mode == DockMode.Mechanical)
            {
                ledger.RemoveRelation(relation);
                RebuildCraftDockSummary(relation.hostCraftId);
                RebuildCraftDockSummary(relation.visitorCraftId);
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.mode = DockMode.Mechanical;
                result.mapMode = DockingMapMode.SeparateMaps;
                result.message = $"机械分离：已解除关系 {relation.relationId}（端口 {relation.hostPortId} ↔ {relation.visitorPortId}）；两船各自保留地图（未迁移、未开放跨图步行）。";
                return result;
            }

            // 可通行关系：只能从共享图把来访船提取到新的独立图；源站图与其他来船关系保持不动。
            Map? map = CraftRegistry.FindMap(visitor.mapId);
            if (map == null)
            {
                ledger.RemoveRelation(relation);
                RebuildCraftDockSummary(relation.hostCraftId);
                RebuildCraftDockSummary(relation.visitorCraftId);
                result.status = CraftDockStatus.Completed;
                result.success = true;
                result.message = $"来访船 {visitor.name} 不在已加载地图上：已解除关系 {relation.relationId}（无地图可迁移）。";
                return result;
            }
            CraftRecord? keeper = registry.GetBaseCraft(map);
            if (keeper != null && keeper.craftId == visitor.craftId)
            {
                result.message = "按关系分离的来访船不能是主图基准船；请对其他来访船操作或先移交基准身份。";
                return result;
            }
            MapComponent_CraftOwnership? sourceComp = map.GetComponent<MapComponent_CraftOwnership>();
            if (sourceComp != null) sourceComp.EnsureInitialized();
            if (sourceComp == null)
            {
                result.message = "源图没有归属组件，无法按归属提取。";
                return result;
            }
            IntVec3[] owned = sourceComp.GetCells(visitor.craftId);
            if (owned.Length == 0)
            {
                result.message = $"船 {visitor.name} 在当前图上没有归属甲板格，无法提取为独立图。";
                return result;
            }
            foreach (PendingDeckOrder pending in sourceComp.PendingOrders)
            {
                if (pending != null && pending.craftId == visitor.craftId)
                {
                    result.message = $"船 {visitor.name} 仍有待完工的甲板订单（格 {pending.cell}），请先取消蓝图或完成施工。";
                    return result;
                }
            }
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (IntVec3 c in owned)
            {
                (int lx, int lz) = CraftMapMath.InverseRotateCell(c.x - visitor.originX, c.z - visitor.originZ, visitor.yawSteps);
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
                result.message = $"船 {visitor.name} 的甲板范围对应 {width}x{height} 地图，超过上限 {MaxMapSide}，未自动拆分/缩放。";
                return result;
            }
            int targetOriginX = CraftMapMigration.DefaultExtractMargin - minX;
            int targetOriginZ = CraftMapMigration.DefaultExtractMargin - minZ;
            string op = string.IsNullOrWhiteSpace(operationId)
                ? "undockrel:" + relation.relationId + ":" + map.uniqueID + ":" + visitor.originX + "," + visitor.originZ + "," + visitor.yawSteps
                : operationId!;
            result.operationId = op;
            Map? newMap = CraftMapMigration.CreateIndependentMap(width, height,
                CraftMapMigration.IndependentMapTagPrefix + visitor.craftId + "-" + map.uniqueID);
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
                // 只清理本关系的通道格；其他关系占用的通道/甲板不动。
                var cleanupCells = new List<IntVec3>();
                TerrainDef? channelTerrain = null;
                if (relation.mapId == map.uniqueID && relation.createdChannelCells.Count > 0)
                {
                    if (!string.IsNullOrEmpty(relation.channelTerrainDefName))
                        channelTerrain = DefDatabase<TerrainDef>.GetNamedSilentFail(relation.channelTerrainDefName);
                    var otherChannel = new HashSet<IntVec3>();
                    foreach (CraftDockRelation other in ledger.FindAll(visitor.craftId))
                        if (other != null && !ReferenceEquals(other, relation))
                            foreach (IntVec3 c in other.createdChannelCells) otherChannel.Add(c);
                    foreach (IntVec3 c in relation.createdChannelCells)
                        if (!owned.Contains(c) && !otherChannel.Contains(c) && !cleanupCells.Contains(c)) cleanupCells.Add(c);
                }
                var cleanupFinalizer = channelTerrain != null && cleanupCells.Count > 0
                    ? new CraftChannelCleanupFinalizer(map, cleanupCells, channelTerrain,
                        new[] { keeper?.craftId ?? -1, visitor.craftId })
                    : null;
                var spec = new CraftMoveSpec
                {
                    craftId = visitor.craftId,
                    targetMap = newMap,
                    targetOriginX = targetOriginX,
                    targetOriginZ = targetOriginZ,
                    targetYawSteps = 0,
                    ownsTargetMap = true,
                    keepSourceMap = true,
                    baseCraftId = visitor.craftId
                };
                CraftMoveBatchResult batch = CraftMapMigration.TryMoveMany(new[] { spec }, op, cleanupFinalizer);
                result.mapMode = DockingMapMode.ReuseExistingMap;
                if (batch.status == CraftMoveBatchStatus.AlreadyCompleted)
                {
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
                ledger.RemoveRelation(relation);
                RebuildCraftDockSummary(relation.hostCraftId);
                RebuildCraftDockSummary(relation.visitorCraftId);
                result.status = CraftDockStatus.Completed;
                result.success = true;
                string outcomeNote = batch.outcomes.Count > 0 ? batch.outcomes[0].note : "";
                string targetIdText = batch.status == CraftMoveBatchStatus.AlreadyCompleted ? visitor.mapId.ToString() : newMap.uniqueID.ToString();
                result.message = $"按关系分离完成：{visitor.name} 已提取到独立图 {targetIdText}（{width}x{height}），" +
                                 $"源图 {map.uniqueID} 保留；只解除关系 {relation.relationId}，其他停靠关系不变" +
                                 $"（{(channelTerrain != null ? cleanupCells.Count + " 个通道格已清理" : "无通道残留")}）。" +
                                 (string.IsNullOrEmpty(outcomeNote) ? "" : " " + outcomeNote);
                return result;
            }
            catch (Exception e)
            {
                result.message = "按关系分离异常：" + e.Message;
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

        private static bool TryInferLegacyPorts(CraftDockRelation rel, CraftRecord host, CraftRecord visitor,
            out string hostPortId, out string visitorPortId, out DockTransferCapabilities capabilities)
        {
            hostPortId = "";
            visitorPortId = "";
            capabilities = DockTransferCapabilities.None;
            if (rel == null || host == null || visitor == null) return false;
            var request = new DockRequest { mode = rel.mode, allowMechanicalFallback = false };
            CraftDockingSearchResult search = Search(host, visitor, request);
            if (!search.success) return false;
            var pairs = new HashSet<string>(StringComparer.Ordinal);
            string pickedHost = "", pickedVisitor = "";
            DockTransferCapabilities pickedCaps = DockTransferCapabilities.None;
            foreach (DockCandidate cand in search.search.candidates)
            {
                string h = cand.hostInterface?.portId ?? "";
                string v = cand.visitorInterface?.portId ?? "";
                if (string.IsNullOrEmpty(h) || string.IsNullOrEmpty(v)) continue;
                if (!pairs.Add(h + "\u0001" + v)) continue;
                pickedHost = h;
                pickedVisitor = v;
                pickedCaps = GetTransferCapabilities(cand);
            }
            if (pairs.Count != 1) return false;
            hostPortId = pickedHost;
            visitorPortId = pickedVisitor;
            capabilities = pickedCaps;
            return true;
        }

        private static string LegacyRelationId(CraftDockRelation rel)
        {
            string op = string.IsNullOrWhiteSpace(rel.operationId)
                ? "legacy:" + rel.hostCraftId + ">" + rel.visitorCraftId
                : rel.operationId;
            string hp = rel.hostPortId ?? "";
            string vp = rel.visitorPortId ?? "";
            return BuildRelationId(op, hp, vp);
        }

        /// <summary>只读核对：地图/原点/朝向/归属/对接关系/端口是否自洽（多来访主船不误报不对称）。</summary>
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
                    else if (ledger != null && !ledger.FindAll(craft.craftId).Any(r => r != null && r.PartnerOf(craft.craftId) == partner.craftId))
                        report.issues.Add($"船 {craft.name}(#{craft.craftId}) 的兼容读数 dockedWithCraftId=#{partner.craftId} 没有对应关系记录（可清理/重建摘要）。");
                }
                seen.Add(craft.craftId);
            }
            if (ledger != null)
            {
                var usedHostPorts = new HashSet<string>(StringComparer.Ordinal);
                var usedVisitorPorts = new HashSet<string>(StringComparer.Ordinal);
                foreach (CraftDockRelation rel in ledger.Relations)
                {
                    if (rel == null) continue;
                    report.relationsChecked++;
                    string rid = string.IsNullOrEmpty(rel.relationId) ? rel.operationId : rel.relationId;
                    CraftRecord? host = registry.Get(rel.hostCraftId);
                    CraftRecord? visitor = registry.Get(rel.visitorCraftId);
                    if (host == null || visitor == null)
                    {
                        report.issues.Add($"对接关系 {rid} 引用了不存在的船（host {rel.hostCraftId} / visitor {rel.visitorCraftId}）。");
                        continue;
                    }
                    bool hasHostPort = !string.IsNullOrEmpty(rel.hostPortId);
                    bool hasVisitorPort = !string.IsNullOrEmpty(rel.visitorPortId);
                    if (!hasHostPort || !hasVisitorPort)
                    {
                        if (!TryInferLegacyPorts(rel, host, visitor, out string inferredHost, out string inferredVisitor, out _))
                        {
                            report.issues.Add($"原对接关系 {rid} 缺少端口 ID，无法唯一推断：待解除或修复（不随机占位、不重复生成船）。");
                        }
                        else
                        {
                            hasHostPort = !string.IsNullOrEmpty(inferredHost);
                            hasVisitorPort = !string.IsNullOrEmpty(inferredVisitor);
                            // read-only 报告：可唯一推断视为可修复，不占位错误。
                        }
                        if (!hasHostPort || !hasVisitorPort) continue;
                    }
                    if (rel.needsRepair)
                    {
                        report.issues.Add($"原对接关系 {rid} 标记为待解除或修复（缺端口/端口失效）。");
                    }
                    if (hasHostPort)
                    {
                        var hp = new PortRef(rel.hostCraftId, rel.hostPortId);
                        if (FindPort(host, rel.hostPortId) == null)
                            report.issues.Add($"对接关系 {rid} 引用的主船端口 {rel.hostPortId} 已不存在（拆除/损毁？）；待解除或修复。");
                        else if (!usedHostPorts.Add(hp.ToString()))
                            report.issues.Add($"多条对接关系占用同一主船端口 {hp}；待解除或修复。");
                    }
                    if (hasVisitorPort)
                    {
                        var vp = new PortRef(rel.visitorCraftId, rel.visitorPortId);
                        if (FindPort(visitor, rel.visitorPortId) == null)
                            report.issues.Add($"对接关系 {rid} 引用的来船端口 {rel.visitorPortId} 已不存在（拆除/损毁？）；待解除或修复。");
                        else if (!usedVisitorPorts.Add(vp.ToString()))
                            report.issues.Add($"多条对接关系占用同一来船端口 {vp}；待解除或修复。");
                    }
                    if (rel.mode == DockMode.Mechanical)
                    {
                        if (host.mapId >= 0 && host.mapId == visitor.mapId)
                            report.issues.Add($"机械对接关系 {rid} 的两船却在同一张图上（地图 {host.mapId}）。");
                        if ((GetRelationCapabilities(rel) & DockTransferCapabilities.Crew) != 0)
                            report.issues.Add($"机械对接关系 {rid} 授予了跨图步行 Crew（不允许）。");
                        continue;
                    }
                    if (host.mapId != rel.mapId || visitor.mapId != rel.mapId)
                        report.issues.Add($"共享地图对接关系 {rid} 与船的实际地图不一致（关系图 {rel.mapId}，主 {host.mapId}，客 {visitor.mapId}）。");
                    if (rel.keeperCraftId >= 0)
                    {
                        Map? map = CraftRegistry.FindMap(rel.mapId);
                        CraftRecord? keeper = registry.Get(rel.keeperCraftId);
                        CraftRecord? baseCraft = map != null ? registry.GetBaseCraft(map) : null;
                        if (map != null && baseCraft != null && baseCraft.craftId != rel.keeperCraftId)
                            report.issues.Add($"对接关系 {rid} 记录的基准船 #{rel.keeperCraftId} 与地图 {rel.mapId} 的基准船 #{baseCraft.craftId} 不一致。");
                        if (keeper == null) report.issues.Add($"对接关系 {rid} 的基准船 #{rel.keeperCraftId} 不存在。");
                    }
                }
            }
            return report;
        }

        /// <summary>
        /// 核对并修复失效关系：船不存在 / 机械关系却同图 / 共享图不一致的清理；旧档缺端口 ID 只在唯一可推断时回填，
        /// 否则保留关系并标记待解除/修复（不随机占位、不重复生成船）；按关系表重建全部兼容摘要。
        /// </summary>
        public static CraftReconcileReport ReconcileAndRepair()
        {
            var ledger = CraftDockingLedger.Instance;
            var registry = CraftRegistry.Instance;
            if (ledger == null || registry == null) return Reconcile();
            int repaired = 0;
            foreach (CraftDockRelation rel in ledger.Relations.ToList())
            {
                if (rel == null) { ledger.RemoveRelation(rel); repaired++; continue; }
                CraftRecord? host = registry.Get(rel.hostCraftId);
                CraftRecord? visitor = registry.Get(rel.visitorCraftId);
                bool bad = host == null || visitor == null;
                if (!bad && rel.mode == DockMode.Mechanical)
                    bad = host!.mapId >= 0 && host.mapId == visitor!.mapId;
                if (!bad && rel.mode == DockMode.Traversable)
                    bad = host!.mapId != rel.mapId || visitor!.mapId != rel.mapId;
                if (bad)
                {
                    ledger.RemoveRelation(rel);
                    repaired++;
                    continue;
                }
                bool changed = false;
                if (string.IsNullOrEmpty(rel.relationId))
                {
                    rel.relationId = LegacyRelationId(rel);
                    changed = true;
                }
                if (string.IsNullOrEmpty(rel.hostPortId) || string.IsNullOrEmpty(rel.visitorPortId))
                {
                    if (TryInferLegacyPorts(rel, host!, visitor!, out string hp, out string vp, out DockTransferCapabilities caps))
                    {
                        rel.hostPortId = hp;
                        rel.visitorPortId = vp;
                        rel.capabilities = caps;
                        rel.needsRepair = false;
                        if (string.IsNullOrEmpty(rel.relationId) || rel.relationId == LegacyRelationId(rel))
                            rel.relationId = BuildRelationId(rel.operationId, hp, vp);
                        changed = true;
                    }
                    else
                    {
                        if (!rel.needsRepair) { rel.needsRepair = true; changed = true; }
                    }
                }
                else
                {
                    DockInterface? hi = FindPort(host!, rel.hostPortId);
                    DockInterface? vi = FindPort(visitor!, rel.visitorPortId);
                    if (hi == null || vi == null)
                    {
                        if (!rel.needsRepair) { rel.needsRepair = true; changed = true; }
                    }
                    else
                    {
                        DockTransferCapabilities caps = hi.Transfers & vi.Transfers;
                        if (rel.mode == DockMode.Mechanical) caps &= ~DockTransferCapabilities.Crew;
                        if (rel.capabilities != caps) { rel.capabilities = caps; changed = true; }
                        if (rel.needsRepair) { rel.needsRepair = false; changed = true; }
                    }
                }
                if (changed) repaired++;
            }
            repaired += ReconcilePortBindings();
            foreach (CraftRecord craft in registry.Crafts)
                if (craft != null) RebuildCraftDockSummary(craft.craftId);
            CraftReconcileReport report = Reconcile();
            report.staleRelationsRepaired = repaired;
            if (repaired > 0) report.issues.Add($"已修复/清理 {repaired} 条对接记录/端口/摘要。");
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
