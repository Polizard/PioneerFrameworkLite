using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
#if !PURE_MATH
using PioneerFramework.GroundAssembly;
using Verse;
#endif

namespace PioneerFramework.Ships
{
    // ═══════════════════════════════════════════════════════════════════════
    // 地表分体总装纯核（工作项 G / T03 / T13；交接稿 §2.2、§3.3、§6、§8）
    //
    // 本文件只依赖 System/System.Numerics 与 Ships/Core 纯类型；Pure.Tests 的
    // Ships/Core/*.cs 通配会直接链入。宿主适配（RocketDesignSpec / Scribe /
    // Thing / Map）放在各自运行时文件里，纯核不引用 Verse/Unity。
    //
    // 分工：
    // · GroundRocketAdapter：CraftDesign（ship / launcher 可分别给）→ 既有
    //   RocketDesignSpec 的纯计划（GroundRocketPlan），并在运行时映射到
    //   RocketDesignSpec/DesignPartSpec（#if !PURE_MATH）。
    // · GroundTransportPlan：设施 A→B 的可见路径与逐 tick 进度，可纯测。
    // · GroundFlowEngine：订单/kit/转运/总装/发射记录的阶段机，纯函数 + 注入设施。
    // · 发射结果三态分离：LaunchTriggered / OrbitAchieved / PayloadOperating。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>地表制造物在地面流程中的角色。Ship/LaunchVehicle/Payload 为分体入口；RocketStack 为总装产物。</summary>
    public enum GroundCraftRole
    {
        Ship = 0,
        LaunchVehicle = 1,
        Payload = 2,
        RocketStack = 3
    }

    /// <summary>地表设施角色：制造 / 总装 / 发射台。</summary>
    public enum GroundFacilityRole
    {
        Foundry = 0,
        FinalAssembly = 1,
        LaunchPad = 2
    }

    /// <summary>订单阶段（交接稿交付要求的完整链路）。</summary>
    public enum GroundOrderStage
    {
        Design = 0,
        Manufacturing = 1,
        AwaitingTransport = 2,
        TransportingToAssembly = 3,
        AtAssembly = 4,
        AssemblyComplete = 5,
        TransportingToLaunchPad = 6,
        AtLaunchPad = 7,
        LaunchTriggered = 8,
        OrbitAchieved = 9,
        Failed = 10,
        Cancelled = 11
    }

    /// <summary>kit 物理状态。订单是玩家意图，kit 是已经制造出来的实物。</summary>
    public enum GroundKitState
    {
        Pending = 0,
        Ready = 1,
        InTransitToAssembly = 2,
        AtAssembly = 3,
        ConsumedInStack = 4,
        AssembledStack = 5,
        InTransitToLaunchPad = 6,
        AtLaunchPad = 7,
        Launched = 8,
        Lost = 9,
        Cancelled = 10
    }

    public enum GroundTransportDestination
    {
        FinalAssembly = 0,
        LaunchPad = 1
    }

    /// <summary>发射触发结果：被拒 / 已触发（只代表 LaunchService 成功返回实体，不代表入轨）。</summary>
    public enum GroundLaunchTriggerState
    {
        NotTriggered = 0,
        Triggered = 1,
        Rejected = 2
    }

    /// <summary>入轨状态：只按实际实体/群状态判定；Pending 不得显示成已入轨。</summary>
    public enum GroundOrbitState
    {
        Unknown = 0,
        Pending = 1,
        Achieved = 2,
        Failed = 3
    }

    /// <summary>载荷是否开始工作。默认 Unknown；只有事件/钩子报告或外部核实后才改变，不谎报。</summary>
    public enum GroundPayloadOperatingState
    {
        Unknown = 0,
        /// <summary>载荷自身通过事件/钩子报告已开始工作（未经独立核实）。</summary>
        Reported = 1,
        /// <summary>外部核实载荷确实在工作。</summary>
        Verified = 2,
        NotOperating = 3
    }

    public enum GroundFlowEventKind
    {
        OrderCreated = 0,
        OrderStageChanged = 1,
        KitCreated = 2,
        TransportCreated = 3,
        TransportArrived = 4,
        AssemblyCompleted = 5,
        OrderFailed = 6,
        OrderCancelled = 7,
        OrderRetried = 8,
        OrderPaused = 9,
        OrderResumed = 10,
        LaunchResultUpdated = 11
    }

    /// <summary>格坐标（纯核不带 y；1 格 = 1 米）。</summary>
    public readonly struct GroundCell : IEquatable<GroundCell>
    {
        public readonly int x;
        public readonly int z;

        public GroundCell(int x, int z) { this.x = x; this.z = z; }

        public bool Equals(GroundCell other) => x == other.x && z == other.z;
        public override bool Equals(object? obj) => obj is GroundCell other && Equals(other);
        public override int GetHashCode() => (x * 397) ^ z;
        public override string ToString() => $"({x},{z})";
    }

    /// <summary>纯核看到的设施快照。运行时由 CompGroundCraftFacility 填充；测试可手填。</summary>
    public sealed class GroundFacilityInfo
    {
        public int facilityId = -1;
        public int mapId = -1;
        /// <summary>设施显示名（CompGroundCraftFacility.Label；纯测试可留空）。仅用于可读的拒绝原因。</summary>
        public string label = "";
        /// <summary>转运锚点格（设施旁的可走格）；不是设施占格中心，避免转运物压住建筑。</summary>
        public int cellX;
        public int cellZ;
        public int mapWidth;
        public int mapHeight;
        public GroundFacilityRole role = GroundFacilityRole.Foundry;
        public bool exists = true;
        public bool operational = true;
        /// <summary>设施实际能力（阶段二 §1/§2：船坞制造等）。由 CompGroundCraftFacility.DescribeFacility 填真实集合。</summary>
        public CraftCapabilities capabilities = CraftCapabilities.None;
        /// <summary>
        /// true = capabilities 来自真实能力来源（运行时 CompGroundCraftFacility 始终为 true），做船坞能力门槛判定；
        /// false = 旧版纯核设施快照未提供能力信息，仅兼容既有纯核测试/旧宿主，不做能力拒绝（不软化运行时判定）。
        /// </summary>
        public bool capabilitiesKnown;
        /// <summary>制造速率：每秒工时（60 game tick = 1 秒）。</summary>
        public float workPerSecond = 4f;
        /// <summary>转运速度：每格消耗的 game tick。</summary>
        public int ticksPerCell = 15;
        /// <summary>总装设施：双方到齐后是否自动总装；false 时等玩家按「总装」。</summary>
        public bool autoAssemble = true;
    }

    public sealed class GroundFlowEvent
    {
        public GroundFlowEventKind kind;
        public int orderId = -1;
        public int kitId = -1;
        public int transportId = -1;
        public string message = "";
    }

    /// <summary>
    /// 地表流程的宿主注入面。运行时由 GroundCraftService 实现（查 Comp/地图/可走格）；
    /// 纯测试用假设施表即可跑完整链路。
    /// </summary>
    public interface IGroundFlowHost
    {
        GroundFacilityInfo? FindFacility(int facilityId);
        GroundFacilityInfo? FindNearestFacility(int mapId, GroundFacilityRole role, int fromX, int fromZ);
        bool IsCellWalkable(int mapId, int x, int z);
        void OnEvent(GroundFlowEvent evt) { }
    }

    /// <summary>
    /// 设施 A → 设施 B 的可见路径/进度。纯核只维护格序列与索引；运行时按 Current
    /// 用 GenSpawn/DeSpawn 移动真实 Thing。每 ticksPerCell 个 game tick 前进一格。
    /// </summary>
    public sealed partial class GroundTransportPlan
    {
        public List<GroundCell> cells = new();
        public int index;
        public int tickAccumulator;
        public int ticksPerCell = 15;
        public bool pathFound = true;
        public string failureReason = "";

        public bool Arrived => pathFound && cells.Count > 0 && index >= cells.Count - 1;

        public GroundCell Current
        {
            get
            {
                if (cells.Count == 0) return new GroundCell(0, 0);
                int i = index < 0 ? 0 : (index >= cells.Count ? cells.Count - 1 : index);
                return cells[i];
            }
        }

        public GroundCell Goal => cells.Count == 0 ? new GroundCell(0, 0) : cells[cells.Count - 1];

        public float Progress01
        {
            get
            {
                if (!pathFound) return 0f;
                if (cells.Count <= 1) return 1f;
                float p = index / (float)(cells.Count - 1);
                return Math.Clamp(p, 0f, 1f);
            }
        }

        /// <summary>
        /// 求路径：walkable 非空时在 [0,mapWidth)×[0,mapHeight) 上做确定性 BFS（邻格顺序 +X,-X,+Z,-Z）；
        /// walkable 为空时走 L 形直达（先 X 后 Z）。起点/终点始终视为可通过。
        /// 找不到路时 pathFound=false 且 failureReason 指明起止格（失败原因定位到路径）。
        /// </summary>
        public static GroundTransportPlan Build(int startX, int startZ, int goalX, int goalZ,
            int mapWidth, int mapHeight, Func<int, int, bool>? walkable = null, int ticksPerCell = 15)
        {
            var plan = new GroundTransportPlan { ticksPerCell = Math.Max(1, ticksPerCell) };
            if (walkable == null)
            {
                var lpath = new List<GroundCell>();
                int x = startX, z = startZ;
                lpath.Add(new GroundCell(x, z));
                while (x != goalX)
                {
                    x += x < goalX ? 1 : -1;
                    lpath.Add(new GroundCell(x, z));
                }
                while (z != goalZ)
                {
                    z += z < goalZ ? 1 : -1;
                    lpath.Add(new GroundCell(x, z));
                }
                plan.cells = lpath;
                return plan;
            }

            int minX = 0, minZ = 0, maxX, maxZ;
            if (mapWidth > 0 && mapHeight > 0)
            {
                maxX = mapWidth - 1;
                maxZ = mapHeight - 1;
            }
            else
            {
                // 调用方没给图尺寸：以起止点外扩 32 格作为搜索盒（纯测试可无图跑）。
                minX = Math.Min(startX, goalX) - 32;
                minZ = Math.Min(startZ, goalZ) - 32;
                maxX = Math.Max(startX, goalX) + 32;
                maxZ = Math.Max(startZ, goalZ) + 32;
            }

            if (startX < minX || startX > maxX || startZ < minZ || startZ > maxZ
                || goalX < minX || goalX > maxX || goalZ < minZ || goalZ > maxZ)
            {
                plan.pathFound = false;
                plan.failureReason = $"转运路径超出地图范围：({startX},{startZ}) → ({goalX},{goalZ})";
                return plan;
            }

            int width = maxX - minX + 1;
            int height = maxZ - minZ + 1;
            int startIdx = (startZ - minZ) * width + (startX - minX);
            int goalIdx = (goalZ - minZ) * width + (goalX - minX);
            var parent = new int[width * height];
            for (int i = 0; i < parent.Length; i++) parent[i] = -2;
            var queue = new Queue<int>();
            parent[startIdx] = -1;
            queue.Enqueue(startIdx);
            int[] dx = { 1, -1, 0, 0 };
            int[] dz = { 0, 0, 1, -1 };
            bool found = false;
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                if (cur == goalIdx) { found = true; break; }
                int cx = cur % width + minX;
                int cz = cur / width + minZ;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + dx[d];
                    int nz = cz + dz[d];
                    if (nx < minX || nx > maxX || nz < minZ || nz > maxZ) continue;
                    int nidx = (nz - minZ) * width + (nx - minX);
                    if (parent[nidx] != -2) continue;
                    bool isGoal = nidx == goalIdx;
                    if (!isGoal && !walkable(nx, nz)) continue;
                    parent[nidx] = cur;
                    queue.Enqueue(nidx);
                }
            }

            if (!found)
            {
                plan.pathFound = false;
                plan.failureReason = $"无可行转运路径：({startX},{startZ}) → ({goalX},{goalZ})";
                return plan;
            }

            var reverse = new List<GroundCell>();
            int walk = goalIdx;
            while (walk != -1)
            {
                reverse.Add(new GroundCell(walk % width + minX, walk / width + minZ));
                walk = parent[walk];
            }
            reverse.Reverse();
            plan.cells = reverse;
            return plan;
        }

        /// <summary>由显式格序列构造（测试/读档用）。</summary>
        public static GroundTransportPlan FromCells(IEnumerable<GroundCell> cells, int ticksPerCell = 15)
        {
            var plan = new GroundTransportPlan { ticksPerCell = Math.Max(1, ticksPerCell) };
            if (cells != null) plan.cells.AddRange(cells);
            if (plan.cells.Count == 0)
            {
                plan.pathFound = false;
                plan.failureReason = "转运路径为空。";
            }
            return plan;
        }

        /// <summary>推进 ticks 个 game tick。返回 true 表示本步发生了换格或到达。</summary>
        public bool Step(int ticks = 1)
        {
            if (!pathFound || cells.Count == 0 || Arrived || ticks <= 0) return false;
            int stepTicks = Math.Max(1, ticksPerCell);
            tickAccumulator += ticks;
            bool moved = false;
            while (tickAccumulator >= stepTicks && !Arrived)
            {
                tickAccumulator -= stepTicks;
                index++;
                moved = true;
            }
            return moved;
        }

        public void Reset()
        {
            index = 0;
            tickAccumulator = 0;
        }

        public GroundTransportPlan Clone()
        {
            return new GroundTransportPlan
            {
                cells = new List<GroundCell>(cells),
                index = index,
                tickAccumulator = tickAccumulator,
                ticksPerCell = ticksPerCell,
                pathFound = pathFound,
                failureReason = failureReason
            };
        }
    }

    // ── 适配层（CraftDesign → RocketDesignSpec 计划）────────────────────────

    /// <summary>纯核查到的零件目录摘要（运行时由 CraftPartCatalog + ShipPartDef 组装；测试注入）。</summary>
    public struct GroundPartInfo
    {
        public string category;
        public float massKg;
        public float tankCapacityKg;
        /// <summary>乘员容量（人，来自 ShipPartDef.crewCapacity；0 = 不提供）。S01 地表制造门槛据此判定带图载人船。</summary>
        public float crewCapacity;
        /// <summary>与 CraftPartShape.bounds 同口径：X 右、Y 上、Z 前（米）。</summary>
        public Vector3 bounds;
        public bool folds;
    }

    public sealed class GroundRocketAdapterOptions
    {
        public const string DefaultRocketDefName = "PF_Building_Rocket_Recoverable_Basic";

        /// <summary>发射时借用既有火箭外壳/回收标记的 ThingDef（LaunchService 现有约定）。</summary>
        public string RocketDefName = DefaultRocketDefName;

        /// <summary>目录查询：运行时的 DefDatabase&lt;ShipPartDef&gt; + CraftPartCatalog；测试注入。</summary>
        public Func<string, GroundPartInfo?>? PartLookup;

        /// <summary>分体总装时飞船底部与运载器顶部之间的轴向空隙（米，沿 −Z）。</summary>
        public float StackGapMeters = 0.5f;

        /// <summary>0 = 按船体包围自动取；&gt;0 = 显式覆盖 RocketDesignSpec.frameSize。</summary>
        public int FrameSize;
    }

    /// <summary>适配 blocker / 说明：必须能定位到部件，并区分致命与仅提示。</summary>
    public sealed class GroundAdapterNote
    {
        public string code = "";
        public string message = "";
        public string partId = "";
        public bool fatal;
        public override string ToString() => (fatal ? "[blocker] " : "[note] ") + code + ": " + message;
    }

    /// <summary>一条发射部件计划，字段与既有 DesignPartSpec 对齐并额外保留可追踪信息。</summary>
    public sealed class GroundPartPlan
    {
        public string instanceId = "";
        public string defName = "";
        public string category = "misc";
        public int quantity = 1;
        public int parallelCount = 1;
        public string installPosition = "";
        public int stageId;
        public int blockId;
        public bool useExplicitPose = true;
        public DVector3 localPosition;
        public DQuaternion localRotation = DQuaternion.identity;
        public int parentIndex = -1;
        public string parentPartId = "";
        public string parentInterfaceId = "";
        public CraftFoldState foldState = CraftFoldState.Deployed;
        public bool fromLauncher;
        /// <summary>在该设计 parts 列表里的原始下标（总装顺序可能因父先子后而重排）。</summary>
        public int sourceIndex;
        public bool hasCatalogEntry;
        public bool useShapeOverride;
        public InertiaTensor.Shape shapeOverride = InertiaTensor.Shape.Box;
    }

    /// <summary>设计里的地图引用（供总装/kit/发射结果追踪；不代表已被发射链搬运）。</summary>
    public sealed class GroundMapReference
    {
        public string designId = "";
        public string designName = "";
        public string hullInstanceId = "";
        public string hullDefName = "";
        public bool hasMap;
        public int mapWidth;
        public int mapHeight;
        public int revision;
    }

    /// <summary>适配结果：既有 RocketDesignSpec 的纯数据镜像 + 可追踪的父件/位姿/地图引用/说明。</summary>
    public sealed class GroundRocketPlan
    {
        public string rocketDefName = GroundRocketAdapterOptions.DefaultRocketDefName;
        public bool hasMap;
        public int mapWidth;
        public int mapHeight;
        public int frameSize = 3;
        public float fuelAmount;
        public List<GroundPartPlan> parts = new();
        public List<int> keepStageIds = new();
        public List<int> recoverableStageIds = new();
        public List<int> parallelIgnitionStageIds = new();
        public List<string> dockingPorts = new();
        public List<string> assumptions = new();
        public List<GroundAdapterNote> blockers = new();
        public List<GroundMapReference> mapReferences = new();
        public DVector3 dockingOffset;
        public float stackGapMeters;
        public float shipBottomZ;
        public float launcherTopZ;
        public bool hasShip;
        public bool hasLauncher;
        public bool hasFoldedParts;
        public string shipDesignId = "";
        public string shipName = "";
        public string launcherDesignId = "";
        public string launcherName = "";
        public string hullDefName = "";
        public int shipPartCount;
        public int launcherPartCount;

        public bool HasFatalBlockers => blockers.Any(b => b != null && b.fatal);

        public GroundPartPlan? FindPartByInstanceId(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null && parts[i].instanceId == instanceId) return parts[i];
            return null;
        }

        public List<string> FatalBlockerMessages()
        {
            var list = new List<string>();
            for (int i = 0; i < blockers.Count; i++)
                if (blockers[i] != null && blockers[i].fatal) list.Add(blockers[i].message);
            return list;
        }

        public GroundRocketPlan Clone()
        {
            var copy = new GroundRocketPlan
            {
                rocketDefName = rocketDefName, hasMap = hasMap, mapWidth = mapWidth, mapHeight = mapHeight,
                frameSize = frameSize, fuelAmount = fuelAmount, dockingOffset = dockingOffset,
                stackGapMeters = stackGapMeters, shipBottomZ = shipBottomZ, launcherTopZ = launcherTopZ,
                hasShip = hasShip, hasLauncher = hasLauncher, hasFoldedParts = hasFoldedParts,
                shipDesignId = shipDesignId, shipName = shipName, launcherDesignId = launcherDesignId,
                launcherName = launcherName, hullDefName = hullDefName,
                shipPartCount = shipPartCount, launcherPartCount = launcherPartCount
            };
            copy.parts.AddRange(parts);
            copy.keepStageIds.AddRange(keepStageIds);
            copy.recoverableStageIds.AddRange(recoverableStageIds);
            copy.parallelIgnitionStageIds.AddRange(parallelIgnitionStageIds);
            copy.dockingPorts.AddRange(dockingPorts);
            copy.assumptions.AddRange(assumptions);
            copy.blockers.AddRange(blockers);
            copy.mapReferences.AddRange(mapReferences);
            return copy;
        }
    }

    /// <summary>
    /// CraftDesign → GroundRocketPlan 的唯一适配口。要点：
    /// · 每个零件用 ShipGeometry.TryResolveWorld 求真实相对世界位姿，写成 useExplicitPose=true；
    /// · 父件用 parentIndex（spec 顺序、父先子后）表达，接口/折叠/旋转保留在 plan 行里；
    /// · 分体总装把运载器整体沿 −Z 平移到飞船底部下方，偏移量可测（dockingOffset）；
    /// · 带图船体保留 hasMap/mapWidth/mapHeight，输出 CabinType.Spacecraft 意图；无图设计输出 None，
    ///   不生成 fake cabin 行；
    /// · 既有 LaunchService 固定 includeCabin:false 并强制 CabinType=None —— 这是明确限制，写进 assumptions 与
    ///   发射结果，不谎称带图入轨。
    /// </summary>
    public static class GroundRocketAdapter
    {
        public static GroundRocketPlan BuildForDesign(CraftDesign? design, GroundRocketAdapterOptions? options = null)
        {
            if (design == null) return BuildPlan(null, null, options);
            return design.kind == CraftKind.LaunchVehicle
                ? BuildPlan(null, design, options)
                : BuildPlan(design, null, options);
        }

        /// <summary>按订单快照出计划：整箭订单带 ship + launcher 两份快照；单件订单按设计种类落位。</summary>
        public static GroundRocketPlan BuildForOrder(GroundCraftOrder? order, GroundRocketAdapterOptions? options = null)
        {
            if (order == null) return BuildPlan(null, null, options);
            if (order.launcherDesign != null) return BuildPlan(order.design, order.launcherDesign, options);
            if (order.designKind == CraftKind.LaunchVehicle) return BuildPlan(null, order.design, options);
            return BuildPlan(order.design, null, options);
        }

        public static GroundRocketPlan BuildPlan(CraftDesign? ship, CraftDesign? launcher, GroundRocketAdapterOptions? options = null)
        {
            options ??= new GroundRocketAdapterOptions();
            var plan = new GroundRocketPlan
            {
                rocketDefName = string.IsNullOrEmpty(options.RocketDefName)
                    ? GroundRocketAdapterOptions.DefaultRocketDefName : options.RocketDefName,
                stackGapMeters = Math.Max(0f, options.StackGapMeters),
                hasShip = ship != null,
                hasLauncher = launcher != null,
                shipDesignId = ship?.designId ?? "",
                shipName = ship?.name ?? "",
                launcherDesignId = launcher?.designId ?? "",
                launcherName = launcher?.name ?? ""
            };

            if (ship == null && launcher == null)
            {
                AddBlocker(plan, "missing-design", "没有可适配的设计：ship 与 launcher 均为空。");
                return plan;
            }

            // ── 地图引用：带图船体（hull.hasMap）保留尺寸/引用；无图载荷不生成舱 ──
            CraftDesign? mapSource = null;
            if (ship != null && ship.hull != null && ship.hull.hasMap) mapSource = ship;
            if (launcher != null && launcher.hull != null && launcher.hull.hasMap)
            {
                if (mapSource != null)
                    AddBlocker(plan, "multi-map", "飞船与运载器都声明了内部 Map；既有 RocketDesignSpec 只能携带一个舱体，请只保留一个带图设计。");
                else mapSource = launcher;
            }
            plan.hasMap = mapSource != null;
            if (plan.hasMap)
            {
                plan.mapWidth = mapSource!.hull.mapWidth;
                plan.mapHeight = mapSource.hull.mapHeight;
                if (plan.mapWidth <= 0 || plan.mapHeight <= 0)
                    AddBlocker(plan, "missing-map-size", $"带图船体缺少 mapWidth/mapHeight（{plan.mapWidth}×{plan.mapHeight}）。");
            }
            else
            {
                plan.mapWidth = 0;
                plan.mapHeight = 0;
            }
            plan.hullDefName = mapSource?.hull?.defName ?? ship?.hull?.defName ?? launcher?.hull?.defName ?? "";
            AddMapReference(plan, ship);
            if (launcher != null && !ReferenceEquals(launcher, ship)) AddMapReference(plan, launcher);
            if (ship != null && ship.hull != null && !ship.hull.hasMap && (ship.hull.mapWidth > 0 || ship.hull.mapHeight > 0))
                plan.assumptions.Add("飞船 hull 填了 mapWidth/mapHeight 但 hasMap=false：按无图处理，不生成舱盒。");

            // ── 船体（上段）与运载器（下段）的零件行 ──
            var shipRows = new List<GroundPartPlan>();
            float shipMinZ = 0f, shipMaxZ = 0f;
            int shipMaxStage = -1;
            if (ship != null)
            {
                BuildDesignRows(plan, options, ship, fromLauncher: false, parentBase: 0, stageOffset: 0,
                    rows: shipRows, out shipMaxStage, out shipMinZ, out shipMaxZ);
            }
            plan.shipPartCount = shipRows.Count;
            int launcherStageOffset = ship != null ? Math.Max(0, shipMaxStage + 1) : 0;
            var launcherRows = new List<GroundPartPlan>();
            float launcherMinZ = 0f, launcherMaxZ = 0f;
            int launcherMaxStage = -1;
            if (launcher != null)
            {
                BuildDesignRows(plan, options, launcher, fromLauncher: true, parentBase: shipRows.Count,
                    stageOffset: launcherStageOffset, rows: launcherRows, out launcherMaxStage,
                    out launcherMinZ, out launcherMaxZ);
            }
            plan.launcherPartCount = launcherRows.Count;

            // ── 分体总装：运载器整体沿 −Z 置于飞船底部下方；偏移量明确可测 ──
            float offsetZ = 0f;
            if (ship != null && launcher != null)
            {
                offsetZ = shipMinZ - plan.stackGapMeters - launcherMaxZ;
                for (int i = 0; i < launcherRows.Count; i++) launcherRows[i].localPosition.z += offsetZ;
            }
            plan.shipBottomZ = shipMinZ;
            plan.launcherTopZ = launcherMaxZ;
            plan.dockingOffset = new DVector3(0.0, 0.0, offsetZ);
            plan.parts.AddRange(shipRows);
            plan.parts.AddRange(launcherRows);

            // ── 对接接口引用（可追踪）──
            if (mapSource?.hull?.interfaces != null)
            {
                for (int i = 0; i < mapSource.hull.interfaces.Count; i++)
                {
                    CraftPartInterfaceDef? iface = mapSource.hull.interfaces[i];
                    if (iface != null && iface.kind == CraftMountKind.Docking && !string.IsNullOrEmpty(iface.id))
                        plan.dockingPorts.Add(iface.id);
                }
            }

            // ── 发射预检（与 RocketLaunchConditions 的硬条件同口径，提前在适配层标明）──
            int thrusterCount = 0;
            float fuelCapacity = 0f;
            for (int i = 0; i < plan.parts.Count; i++)
            {
                GroundPartPlan row = plan.parts[i];
                if (row.hasCatalogEntry && row.category == "thruster") thrusterCount += row.quantity * row.parallelCount;
                if (row.hasCatalogEntry)
                {
                    GroundPartInfo? info = options.PartLookup?.Invoke(row.defName);
                    if (info.HasValue && info.Value.tankCapacityKg > 0f) fuelCapacity += info.Value.tankCapacityKg;
                }
            }
            plan.fuelAmount = fuelCapacity;
            if (thrusterCount < 1)
                AddBlocker(plan, "no-thruster", "未安装推进器：至少需要 1 个 thruster 零件（RocketLaunchConditions 会拒绝发射）。");
            if (fuelCapacity <= 0.001f)
                AddBlocker(plan, "no-fuel", "缺少可用工质罐（tankCapacityKg=0）：发射燃料为 0，RocketLaunchConditions 会拒绝发射。");

            // ── frameSize / 假设说明 ──
            float maxSpan = 0f;
            if (ship?.hull != null) maxSpan = Math.Max(maxSpan, Math.Max(MathF.Abs(ship.hull.bounds.X), MathF.Abs(ship.hull.bounds.Z)));
            if (launcher?.hull != null) maxSpan = Math.Max(maxSpan, Math.Max(MathF.Abs(launcher.hull.bounds.X), MathF.Abs(launcher.hull.bounds.Z)));
            int autoFrame = Math.Max(1, (int)MathF.Ceiling(maxSpan));
            plan.frameSize = Math.Clamp(options.FrameSize > 0 ? options.FrameSize : autoFrame, 1, 64);

            plan.assumptions.Add("适配到既有 RocketDesignSpec/DesignPartSpec：全部零件行 useExplicitPose=true，位置/旋转取自 ShipGeometry 解析出的船体局部世界位姿，父件用 parentIndex（父先子后）保留，接口/折叠状态保留在 plan 行中。");
            if (plan.hasFoldedParts)
                plan.assumptions.Add("旧 DesignPartSpec 没有折叠字段：折叠状态只保留在 GroundPartPlan.foldState 与设计快照/kit 中；发射时按计划位姿装入，不在旧规格里补字段。");
            if (plan.hasMap)
                plan.assumptions.Add("带图船体输出 CabinType.Spacecraft 与 mapWidth/mapHeight；但既有 LaunchService 固定 includeCabin:false 并在发射时强制 CabinType=None ⇒ 内部 Map 与舱盒不会随本次发射进入轨道；地图引用保留在设计/订单/kit 快照与 plan.mapReferences 中。");
            else
                plan.assumptions.Add("无图设计输出 CabinType.None、mapWidth/mapHeight=0；适配层不生成舱盒/fake cabin，既有 LaunchService 也以 includeCabin:false 构建部件。");
            if (ship != null && launcher != null)
                plan.assumptions.Add($"分体总装：运载器整体沿 -Z 平移 {offsetZ:F2} m，置于飞船底部下方 {plan.stackGapMeters:F2} m（飞船底 Z={shipMinZ:F2}，运载器原顶 Z={launcherMaxZ:F2}）；运载器阶段号整体偏移 {launcherStageOffset}，各自父件/接口链保留。");
            else
                plan.assumptions.Add("单件入口：无对接偏移；保持设计内父件/接口链与显式位姿。");
            plan.assumptions.Add("推进/入轨条件仍由既有 LaunchService（站点、安全高度、控制/推力/TWR、RocketLaunchController）判定；适配层只保证规格与设计几何一致。");
            return plan;
        }

        private static void AddMapReference(GroundRocketPlan plan, CraftDesign? design)
        {
            if (design == null || design.hull == null) return;
            plan.mapReferences.Add(new GroundMapReference
            {
                designId = design.designId ?? "",
                designName = design.name ?? "",
                hullInstanceId = design.hull.instanceId ?? "",
                hullDefName = design.hull.defName ?? "",
                hasMap = design.hull.hasMap,
                mapWidth = design.hull.mapWidth,
                mapHeight = design.hull.mapHeight,
                revision = design.revision
            });
        }

        private static void AddBlocker(GroundRocketPlan plan, string code, string message, string partId = "", bool fatal = true)
        {
            plan.blockers.Add(new GroundAdapterNote { code = code, message = message, partId = partId, fatal = fatal });
        }

        private static CraftPartShapeLookup? ShapeLookupOf(GroundRocketAdapterOptions options)
        {
            if (options.PartLookup == null) return null;
            return (string defName, out CraftPartShape shape) =>
            {
                GroundPartInfo? info = options.PartLookup(defName);
                if (!info.HasValue)
                {
                    shape = default;
                    return false;
                }
                shape = new CraftPartShape
                {
                    defName = defName,
                    bounds = info.Value.bounds,
                    foldedBounds = info.Value.bounds,
                    deployedClearance = Vector3.Zero,
                    folds = info.Value.folds,
                    surfaceMountable = true,
                    interfaces = Array.Empty<CraftPartInterfaceDef>()
                };
                return true;
            };
        }

        private static List<PartPlacement> OrderDesignParts(CraftDesign design)
        {
            var active = new List<PartPlacement>();
            for (int i = 0; i < design.parts.Count; i++)
            {
                PartPlacement? p = design.parts[i];
                if (p != null && !p.cancelled) active.Add(p);
            }
            var emitted = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<PartPlacement>();
            bool progress = true;
            while (result.Count < active.Count && progress)
            {
                progress = false;
                for (int i = 0; i < active.Count; i++)
                {
                    PartPlacement p = active[i];
                    string id = p.instanceId ?? "";
                    if (id.Length > 0 && emitted.Contains(id)) continue;
                    string parent = p.parentPartId ?? "";
                    bool hullParent = parent.Length == 0 || parent == "hull"
                        || parent == (design.hull?.instanceId ?? "hull");
                    bool parentReady = hullParent || (parent.Length > 0 && emitted.Contains(parent));
                    if (!parentReady) continue;
                    result.Add(p);
                    if (id.Length > 0) emitted.Add(id);
                    progress = true;
                }
            }
            // 环或缺失父件：剩余件按原顺序追加，由位姿解析报 blocker（不静默丢弃）。
            for (int i = 0; i < active.Count; i++)
            {
                PartPlacement p = active[i];
                string id = p.instanceId ?? "";
                if (id.Length > 0 && emitted.Contains(id)) continue;
                result.Add(p);
                if (id.Length > 0) emitted.Add(id);
            }
            return result;
        }

        private static void BuildDesignRows(GroundRocketPlan plan, GroundRocketAdapterOptions options, CraftDesign design,
            bool fromLauncher, int parentBase, int stageOffset, List<GroundPartPlan> rows,
            out int maxStage, out float minZ, out float maxZ)
        {
            string side = fromLauncher ? "launcher" : "ship";
            float hullHalfZ = design.hull != null ? MathF.Abs(design.hull.bounds.Z) * 0.5f : 0f;
            minZ = -hullHalfZ;
            maxZ = hullHalfZ;
            maxStage = -1;
            CraftPartShapeLookup? shapeLookup = ShapeLookupOf(options);
            var localIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            List<PartPlacement> ordered = OrderDesignParts(design);
            for (int i = 0; i < ordered.Count; i++)
            {
                PartPlacement part = ordered[i];
                string instanceId = part.instanceId ?? "";
                string parentId = part.parentPartId ?? "";
                bool hullParent = parentId.Length == 0 || parentId == "hull"
                    || parentId == (design.hull?.instanceId ?? "hull");
                int parentIndex = -1;
                if (!hullParent)
                {
                    if (localIndex.TryGetValue(parentId, out int localParent)) parentIndex = parentBase + localParent;
                    else AddBlocker(plan, "unresolved-parent", $"零件 {instanceId}（{part.defName}）的父件 {parentId} 缺失或成环，无法确定 parentIndex。", instanceId);
                }

                bool resolved = ShipGeometry.TryResolveWorld(design, part, shapeLookup, out PartWorldTransform world);
                Vector3 pos = resolved ? world.position : new Vector3(part.localPosition.X, part.localPosition.Y, part.localPosition.Z);
                Quaternion rot = resolved ? world.rotation : part.localRotation;
                if (!resolved)
                    AddBlocker(plan, "unresolved-pose", $"零件 {instanceId}（{part.defName}）的父链无法解析，退回其局部位姿。", instanceId);

                GroundPartInfo? info = options.PartLookup?.Invoke(part.defName ?? "");
                string category = info.HasValue && !string.IsNullOrEmpty(info.Value.category) ? info.Value.category : "misc";
                bool hasCatalog = info.HasValue;
                if (!hasCatalog)
                    AddBlocker(plan, "catalog-missing", $"零件 {part.defName}（{instanceId}）未收录于 ShipPartDef 目录：既有 LaunchService 以 includeUnknownDefs:false 构建，会静默丢件。", instanceId);

                float halfZ = info.HasValue && info.Value.bounds.Z > 0f ? info.Value.bounds.Z * 0.5f : 0f;
                minZ = Math.Min(minZ, pos.Z - halfZ);
                maxZ = Math.Max(maxZ, pos.Z + halfZ);

                int sourceIndex = -1;
                for (int s = 0; s < design.parts.Count; s++)
                    if (ReferenceEquals(design.parts[s], part)) { sourceIndex = s; break; }

                var row = new GroundPartPlan
                {
                    instanceId = instanceId,
                    defName = part.defName ?? "",
                    category = category,
                    quantity = 1,
                    parallelCount = 1,
                    installPosition = side + ":" + instanceId + ";parent=" + parentId + ";iface=" + (part.parentInterfaceId ?? "")
                        + (part.foldState == CraftFoldState.Folded ? ";fold=Folded" : ""),
                    stageId = part.stageId + stageOffset,
                    blockId = Math.Max(0, part.blockId),
                    useExplicitPose = true,
                    localPosition = new DVector3(pos.X, pos.Y, pos.Z),
                    localRotation = new DQuaternion(rot.X, rot.Y, rot.Z, rot.W),
                    parentIndex = parentIndex,
                    parentPartId = parentId,
                    parentInterfaceId = part.parentInterfaceId ?? "",
                    foldState = part.foldState,
                    fromLauncher = fromLauncher,
                    sourceIndex = sourceIndex,
                    hasCatalogEntry = hasCatalog
                };
                localIndex[instanceId] = rows.Count;
                rows.Add(row);
                if (part.foldState == CraftFoldState.Folded) plan.hasFoldedParts = true;
                maxStage = Math.Max(maxStage, part.stageId + stageOffset);
            }
        }

        // ── 运行时映射：纯计划 → 既有 RocketDesignSpec（PURE_MATH 下不编译）──
        // 注意：LaunchService 固定 includeCabin:false 并强制 CabinType=None；这里只是忠实输出设计意图，
        // 不通过 includeCabin 语义偷造空舱，也不修改 LaunchService。
#if !PURE_MATH
        /// <summary>运行时默认目录查询：CraftPartCatalog 形状 + ShipPartDef 类别。</summary>
        public static GroundRocketAdapterOptions DefaultOptions()
        {
            return new GroundRocketAdapterOptions
            {
                PartLookup = defName =>
                {
                    if (string.IsNullOrEmpty(defName)) return null;
                    ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(defName);
                    if (def == null || !CraftPartCatalog.TryLookup(defName, out CraftPartShape shape)) return null;
                    return new GroundPartInfo
                    {
                        category = string.IsNullOrEmpty(def.category) ? "misc" : def.category,
                        massKg = shape.massKg > 0f ? shape.massKg : def.massKg,
                        tankCapacityKg = shape.tankCapacityKg,
                        bounds = shape.bounds,
                        folds = shape.folds
                    };
                }
            };
        }

        /// <summary>把纯计划映射为既有 RocketDesignSpec（字段一一对应；带图=Spacecraft，无图=None）。</summary>
        public static RocketDesignSpec ToRocketSpec(GroundRocketPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            var spec = new RocketDesignSpec
            {
                rocketDefName = string.IsNullOrEmpty(plan.rocketDefName)
                    ? GroundRocketAdapterOptions.DefaultRocketDefName : plan.rocketDefName,
                CabinType = plan.hasMap ? RocketCabinType.Spacecraft : RocketCabinType.None,
                frameSize = Math.Max(1, plan.frameSize),
                mapWidth = plan.hasMap ? plan.mapWidth : 0,
                mapHeight = plan.hasMap ? plan.mapHeight : 0,
                fuelAmount = plan.fuelAmount
            };
            spec.keepStageIds.AddRange(plan.keepStageIds);
            spec.recoverableStageIds.AddRange(plan.recoverableStageIds);
            spec.parallelIgnitionStageIds.AddRange(plan.parallelIgnitionStageIds);
            spec.dockingPorts.AddRange(plan.dockingPorts);
            for (int i = 0; i < plan.parts.Count; i++)
            {
                GroundPartPlan p = plan.parts[i];
                if (p == null) continue;
                spec.parts.Add(new DesignPartSpec
                {
                    defName = p.defName,
                    category = p.category,
                    quantity = p.quantity,
                    parallelCount = p.parallelCount,
                    installPosition = p.installPosition,
                    stageId = p.stageId,
                    blockId = p.blockId,
                    useExplicitPose = p.useExplicitPose,
                    localPosition = p.localPosition,
                    localRotation = p.localRotation,
                    parentIndex = p.parentIndex,
                    useShapeOverride = p.useShapeOverride,
                    shapeOverride = p.shapeOverride
                });
            }
            return spec;
        }
#endif
    }

    // ── 订单 / kit / 转运 / 发射结果 ────────────────────────────────────────

    /// <summary>制造出来的实体 kit（设计快照与身份在订单里；kit 只记物理状态与位置）。</summary>
    public sealed partial class GroundCraftKit
    {
        public int kitId;
        public int orderId = -1;
        public int groupId = -1;
        public GroundCraftRole role;
        public CraftKind kind;
        public string designId = "";
        public string designName = "";
        public string label = "";
        public bool hasMap;
        public int mapWidth;
        public int mapHeight;
        public int partCount;
        public GroundKitState state = GroundKitState.Pending;
        public int lastFacilityId = -1;
        public int lastCellX;
        public int lastCellZ;
        public int mapId = -1;
        public int sourceOrderId = -1;
        public int consumedByStackOrderId = -1;
        /// <summary>整级复用来源回收级（-1 = 全新制造）；随 kit 保留以追踪实物身份与免重复收费。</summary>
        public int recoveredStageId = -1;
        public bool reuseApplied;
        public float reuseWorkSaved;
        public int reuseReusedPartCount;
        public int reuseMissingPartCount;
        public string reuseSummary = "";

        public GroundCraftKit Clone()
        {
            return new GroundCraftKit
            {
                kitId = kitId, orderId = orderId, groupId = groupId, role = role, kind = kind,
                designId = designId, designName = designName, label = label, hasMap = hasMap,
                mapWidth = mapWidth, mapHeight = mapHeight, partCount = partCount, state = state,
                lastFacilityId = lastFacilityId, lastCellX = lastCellX, lastCellZ = lastCellZ,
                mapId = mapId, sourceOrderId = sourceOrderId, consumedByStackOrderId = consumedByStackOrderId
                , recoveredStageId = recoveredStageId, reuseApplied = reuseApplied, reuseWorkSaved = reuseWorkSaved
                , reuseReusedPartCount = reuseReusedPartCount, reuseMissingPartCount = reuseMissingPartCount
                , reuseSummary = reuseSummary ?? ""
            };
        }
    }

    /// <summary>玩家订单。design/launcherDesign 是下单时的深拷贝快照（设计库之后改动不影响订单）。</summary>
    public sealed partial class GroundCraftOrder
    {
        public int orderId;
        public int groupId = -1;
        public GroundCraftRole role;
        public CraftKind designKind = CraftKind.Ship;
        public string designId = "";
        public string designName = "";
        public CraftDesign? design;
        public CraftDesign? launcherDesign;
        public int designRevision;
        public GroundOrderStage stage = GroundOrderStage.Design;
        public bool paused;
        public bool standalone;
        public string failureReason = "";
        public string failureTarget = "";
        public string waitingReason = "";
        public int foundryFacilityId = -1;
        public int assemblyFacilityId = -1;
        public int launchPadFacilityId = -1;
        public int kitId = -1;
        public float workDone;
        public float workRequired;
        public int createdTick;
        public int stageChangedTick;
        public bool assemblyRequested;
        public int stackOrderId = -1;
        public List<int> sourceOrderIds = new();
        public int transportId = -1;
        public int parkedTransportId = -1;
        public int launchResultId = -1;
        /// <summary>下单时算出的制造能力要求（S01：独立 Map 船/站/载人飞船 = Shipyard；其余 None）。制造中能力变化按此复核。</summary>
        public CraftCapabilities requiredCapabilities = CraftCapabilities.None;
        /// <summary>下单时从设计实际 Part 求得的乘员容量（仅用于制造中能力复核的可读原因）。</summary>
        public float designCrewCapacity;
        /// <summary>true = workRequired 由调用方/整级复用报价固定（含 0 工时的整级复用）；不得被 TickDesign 重算覆盖。</summary>
        public bool workRequiredFixed;
        /// <summary>整级复用来源回收级（-1 = 全新制造）。</summary>
        public int recoveredStageId = -1;
        public bool reuseApplied;
        public float reuseWorkSaved;
        public int reuseReusedPartCount;
        public int reuseMissingPartCount;
        /// <summary>复用/退化说明（含不兼容原因，便于 UI/追溯）。</summary>
        public string reuseSummary = "";

        public bool IsStack => role == GroundCraftRole.RocketStack;
        public bool IsMergedSource => !IsStack && stackOrderId >= 0;
        public bool IsTerminal => stage == GroundOrderStage.OrbitAchieved || stage == GroundOrderStage.Cancelled || stage == GroundOrderStage.Failed;

        public float WorkProgress01 => workRequired > 1e-4f ? Math.Clamp(workDone / workRequired, 0f, 1f) : 0f;

        public GroundCraftOrder Clone()
        {
            var copy = new GroundCraftOrder
            {
                orderId = orderId, groupId = groupId, role = role, designKind = designKind,
                designId = designId, designName = designName,
                design = GroundDesignCopy.Clone(design), launcherDesign = GroundDesignCopy.Clone(launcherDesign),
                designRevision = designRevision, stage = stage, paused = paused, standalone = standalone,
                failureReason = failureReason, failureTarget = failureTarget, waitingReason = waitingReason,
                foundryFacilityId = foundryFacilityId, assemblyFacilityId = assemblyFacilityId,
                launchPadFacilityId = launchPadFacilityId, kitId = kitId, workDone = workDone,
                workRequired = workRequired, createdTick = createdTick, stageChangedTick = stageChangedTick,
                assemblyRequested = assemblyRequested, stackOrderId = stackOrderId,
                transportId = transportId, parkedTransportId = parkedTransportId,
                launchResultId = launchResultId, requiredCapabilities = requiredCapabilities,
                designCrewCapacity = designCrewCapacity,
                workRequiredFixed = workRequiredFixed, recoveredStageId = recoveredStageId,
                reuseApplied = reuseApplied, reuseWorkSaved = reuseWorkSaved,
                reuseReusedPartCount = reuseReusedPartCount, reuseMissingPartCount = reuseMissingPartCount,
                reuseSummary = reuseSummary ?? ""
            };
            copy.sourceOrderIds.AddRange(sourceOrderIds);
            return copy;
        }
    }

    /// <summary>可见转运物的纯状态（Thing 由运行时按 Current 同步）。</summary>
    public sealed partial class GroundTransportState
    {
        public int transportId;
        public int orderId = -1;
        public int kitId = -1;
        public int groupId = -1;
        public GroundCraftRole role;
        public string label = "";
        public int mapId = -1;
        public int fromFacilityId = -1;
        public int toFacilityId = -1;
        public GroundTransportDestination destination;
        public GroundTransportPlan plan = new();
        public bool parked;
        public bool active = true;

        public GroundTransportState Clone()
        {
            return new GroundTransportState
            {
                transportId = transportId, orderId = orderId, kitId = kitId, groupId = groupId,
                role = role, label = label, mapId = mapId, fromFacilityId = fromFacilityId,
                toFacilityId = toFacilityId, destination = destination, plan = plan?.Clone() ?? new GroundTransportPlan(),
                parked = parked, active = active
            };
        }
    }

    /// <summary>发射结果三态：发射触发（是否成功调用 LaunchService）、入轨（实际实体/群状态）、载荷（事件/钩子）。</summary>
    public sealed partial class GroundLaunchResult
    {
        public int resultId;
        public int orderId = -1;
        public int entityId = -1;
        public int groupId = -1;
        public int launchTick;
        public int launchPadFacilityId = -1;
        public GroundLaunchTriggerState trigger = GroundLaunchTriggerState.NotTriggered;
        public string triggerReason = "";
        public GroundOrbitState orbit = GroundOrbitState.Unknown;
        public string orbitEvidence = "";
        public int orbitCheckTick = -1;
        public GroundPayloadOperatingState payloadOperating = GroundPayloadOperatingState.Unknown;
        public string payloadEvidence = "";
        /// <summary>设计是否带内部 Map（CraftDesign.hull.hasMap）。</summary>
        public bool designHasMap;
        /// <summary>既有 LaunchService 固定 includeCabin:false + CabinType=None：本次入轨不携带地图/舱盒。</summary>
        public bool mapCarriedToOrbit;
        public bool cabinBoxSpawned;
        public string mapNote = "";
        public string notes = "";

        public GroundLaunchResult Clone()
        {
            return new GroundLaunchResult
            {
                resultId = resultId, orderId = orderId, entityId = entityId, groupId = groupId,
                launchTick = launchTick, launchPadFacilityId = launchPadFacilityId, trigger = trigger,
                triggerReason = triggerReason, orbit = orbit, orbitEvidence = orbitEvidence,
                orbitCheckTick = orbitCheckTick, payloadOperating = payloadOperating,
                payloadEvidence = payloadEvidence, designHasMap = designHasMap,
                mapCarriedToOrbit = mapCarriedToOrbit, cabinBoxSpawned = cabinBoxSpawned,
                mapNote = mapNote, notes = notes
            };
        }
    }

    /// <summary>入轨判定证据：只描述实际实体/群状态，不看点火或 BeginCircularize 日志。</summary>
    public sealed class GroundOrbitEvidence
    {
        public bool groupExists;
        public bool trackedEntityExists;
        public bool trackedEntityInGroup;
        public int groupEntityCount;
        public bool isCircularOrbit;
        public bool hasPendingCircularize;
        public bool landed;
        public double orbitPositionMagnitude;
        public string detail = "";

        public string Describe()
        {
            return $"groupExists={groupExists}, trackedEntityExists={trackedEntityExists}, trackedEntityInGroup={trackedEntityInGroup}, "
                + $"groupEntityCount={groupEntityCount}, isCircularOrbit={isCircularOrbit}, hasPendingCircularize={hasPendingCircularize}, "
                + $"landed={landed}, |pos|={orbitPositionMagnitude:F0}m"
                + (string.IsNullOrEmpty(detail) ? "" : " | " + detail);
        }
    }

    /// <summary>发射结果判定器：三态严格分离，默认不谎报。</summary>
    public static class GroundLaunchResultEvaluator
    {
        /// <summary>
        /// 入轨判据（实际状态，不是日志）：群存在且至少有一个实体、未落地、处于圆轨模式且位置非零。
        /// 仅 HasPendingCircularize（BeginCircularize 开始）不算入轨；群/实体消失算失败。
        /// </summary>
        public static GroundOrbitState ClassifyOrbit(GroundOrbitEvidence? e)
        {
            if (e == null) return GroundOrbitState.Unknown;
            if (!e.groupExists || e.groupEntityCount <= 0) return GroundOrbitState.Failed;
            if (e.landed) return GroundOrbitState.Failed;
            if (e.isCircularOrbit && e.orbitPositionMagnitude > 0.0) return GroundOrbitState.Achieved;
            return GroundOrbitState.Pending;
        }

        /// <summary>把证据写进结果；返回入轨状态是否变化。只对已触发的结果生效。</summary>
        public static bool ApplyOrbitEvidence(GroundLaunchResult? result, GroundOrbitEvidence? evidence, int tick)
        {
            if (result == null || evidence == null) return false;
            if (result.trigger != GroundLaunchTriggerState.Triggered) return false;
            GroundOrbitState before = result.orbit;
            result.orbit = ClassifyOrbit(evidence);
            result.orbitCheckTick = tick;
            result.orbitEvidence = evidence.Describe();
            return before != result.orbit;
        }
    }

    /// <summary>整套地表流程状态（随存档持久化；运行时由 GroundFlowPersistence 补 ExposeData）。</summary>
    public sealed partial class GroundFlowState
    {
        public List<GroundCraftOrder> orders = new();
        public List<GroundCraftKit> kits = new();
        public List<GroundTransportState> transports = new();
        public List<GroundLaunchResult> launchResults = new();
        public int nextOrderId = 1;
        public int nextKitId = 1;
        public int nextTransportId = 1;
        public int nextGroupId = 1;
        public int nextResultId = 1;
        public int currentTick;

        public GroundCraftOrder? FindOrder(int orderId)
        {
            for (int i = 0; i < orders.Count; i++)
                if (orders[i] != null && orders[i].orderId == orderId) return orders[i];
            return null;
        }

        public GroundCraftKit? FindKit(int kitId)
        {
            for (int i = 0; i < kits.Count; i++)
                if (kits[i] != null && kits[i].kitId == kitId) return kits[i];
            return null;
        }

        public GroundTransportState? FindTransport(int transportId)
        {
            for (int i = 0; i < transports.Count; i++)
                if (transports[i] != null && transports[i].transportId == transportId) return transports[i];
            return null;
        }

        public GroundTransportState? FindTransportForOrder(int orderId)
        {
            for (int i = 0; i < transports.Count; i++)
                if (transports[i] != null && transports[i].orderId == orderId) return transports[i];
            return null;
        }

        public GroundLaunchResult? FindResult(int resultId)
        {
            for (int i = 0; i < launchResults.Count; i++)
                if (launchResults[i] != null && launchResults[i].resultId == resultId) return launchResults[i];
            return null;
        }

        public GroundLaunchResult? ResultOf(GroundCraftOrder? order)
            => order == null ? null : FindResult(order.launchResultId);

        public GroundFlowState Clone()
        {
            var copy = new GroundFlowState
            {
                nextOrderId = nextOrderId, nextKitId = nextKitId, nextTransportId = nextTransportId,
                nextGroupId = nextGroupId, nextResultId = nextResultId, currentTick = currentTick
            };
            for (int i = 0; i < orders.Count; i++) if (orders[i] != null) copy.orders.Add(orders[i].Clone());
            for (int i = 0; i < kits.Count; i++) if (kits[i] != null) copy.kits.Add(kits[i].Clone());
            for (int i = 0; i < transports.Count; i++) if (transports[i] != null) copy.transports.Add(transports[i].Clone());
            for (int i = 0; i < launchResults.Count; i++) if (launchResults[i] != null) copy.launchResults.Add(launchResults[i].Clone());
            return copy;
        }
    }

    /// <summary>纯核设计深拷贝（CraftDesign.Clone 在运行时适配层；纯测试不链接 ShipsPersistence）。</summary>
    public static class GroundDesignCopy
    {
        public static CraftDesign? Clone(CraftDesign? design)
        {
            if (design == null) return null;
            var copy = new CraftDesign
            {
                designId = design.designId ?? "",
                name = design.name ?? "",
                kind = design.kind,
                revision = design.revision,
                isCommitted = design.isCommitted,
                hull = CloneHull(design.hull)
            };
            if (design.parts != null)
            {
                for (int i = 0; i < design.parts.Count; i++)
                {
                    PartPlacement? p = design.parts[i];
                    if (p != null) copy.parts.Add(ClonePart(p));
                }
            }
            if (design.hullCells != null)
            {
                for (int i = 0; i < design.hullCells.Count; i++)
                {
                    CraftHullCell? c = design.hullCells[i];
                    if (c != null) copy.hullCells.Add(new CraftHullCell(c.x, c.z));
                }
            }
            return copy;
        }

        public static CraftHullSpec CloneHull(CraftHullSpec? hull)
        {
            var copy = new CraftHullSpec
            {
                instanceId = hull?.instanceId ?? ShipGeometry.HullPartId,
                defName = hull?.defName ?? "",
                bounds = hull?.bounds ?? new Vector3(10f, 4f, 10f),
                mapWidth = hull?.mapWidth ?? 0,
                mapHeight = hull?.mapHeight ?? 0,
                hasMap = hull?.hasMap ?? false,
                surfaceMountable = hull?.surfaceMountable ?? true
            };
            if (hull?.interfaces != null)
            {
                for (int i = 0; i < hull.interfaces.Count; i++)
                {
                    CraftPartInterfaceDef? iface = hull.interfaces[i];
                    if (iface != null) copy.interfaces.Add(CloneInterface(iface));
                }
            }
            return copy;
        }

        public static CraftPartInterfaceDef CloneInterface(CraftPartInterfaceDef iface)
        {
            return new CraftPartInterfaceDef
            {
                id = iface.id, kind = iface.kind, x = iface.x, y = iface.y, z = iface.z,
                normalX = iface.normalX, normalY = iface.normalY, normalZ = iface.normalZ,
                upX = iface.upX, upY = iface.upY, upZ = iface.upZ,
                width = iface.width, height = iface.height, allowRotation = iface.allowRotation,
                allowedRollDegrees = iface.allowedRollDegrees != null ? (float[])iface.allowedRollDegrees.Clone() : Array.Empty<float>(),
                allowContinuousRotation = iface.allowContinuousRotation,
                fineOffsetMeters = iface.fineOffsetMeters, fineRotationDegrees = iface.fineRotationDegrees,
                allowFolded = iface.allowFolded, channelMinLength = iface.channelMinLength,
                channelMaxLength = iface.channelMaxLength, supportsTraversable = iface.supportsTraversable,
                supportsMechanical = iface.supportsMechanical, sharePower = iface.sharePower,
                shareFuel = iface.shareFuel, shareCargo = iface.shareCargo
            };
        }

        public static PartPlacement ClonePart(PartPlacement p)
        {
            return new PartPlacement
            {
                instanceId = p.instanceId ?? "", defName = p.defName ?? "",
                parentPartId = p.parentPartId ?? "", parentInterfaceId = p.parentInterfaceId ?? "",
                localPosition = p.localPosition, localRotation = p.localRotation,
                fineOffset = p.fineOffset, rollDegrees = p.rollDegrees,
                fineRotationDegrees = p.fineRotationDegrees, foldState = p.foldState,
                cancelled = p.cancelled, stageId = p.stageId, blockId = p.blockId
            };
        }
    }

    /// <summary>工时/角色等纯规则。</summary>
    public static class GroundCraftWork
    {
        public const float MinWork = 60f;
        public const float MaxWork = 12000f;

        /// <summary>单个 Part 的制造工时（与 WorkRequired 同一算式；缺失目录按兜底 100kg/0 罐容）。</summary>
        public static float PartWork(GroundPartInfo? info)
        {
            float mass = info.HasValue && info.Value.massKg > 0f ? info.Value.massKg : 100f;
            float cap = info.HasValue && info.Value.tankCapacityKg > 0f ? info.Value.tankCapacityKg : 0f;
            return 40f + mass / 100f + cap / 1000f;
        }

        /// <summary>
        /// 设计实际乘员容量 = Σ 未取消 Part 的 ShipPartDef.crewCapacity（运行时 PartLookup 从 ShipPartDef 填）。
        /// 不读 hull、不读地图；缺目录/缺 Def 的件按 0（不凭空授予载人能力）。
        /// </summary>
        public static float CrewCapacity(CraftDesign? design, Func<string, GroundPartInfo?>? partLookup = null)
        {
            if (design?.parts == null || partLookup == null) return 0f;
            float sum = 0f;
            for (int i = 0; i < design.parts.Count; i++)
            {
                PartPlacement? p = design.parts[i];
                if (p == null || p.cancelled) continue;
                GroundPartInfo? info = partLookup(p.defName ?? "");
                if (info.HasValue && info.Value.crewCapacity > 0f) sum += info.Value.crewCapacity;
            }
            return sum;
        }

        /// <summary>制造工时：Σ(40 + 干重/100 + 罐容/1000)，夹在 [60,12000]；空设计也占基本工时。</summary>
        public static float WorkRequired(CraftDesign? design, Func<string, GroundPartInfo?>? partLookup = null)
        {
            if (design == null) return 0f;
            float work = 0f;
            int count = 0;
            if (design.parts != null)
            {
                for (int i = 0; i < design.parts.Count; i++)
                {
                    PartPlacement? p = design.parts[i];
                    if (p == null || p.cancelled) continue;
                    count++;
                    GroundPartInfo? info = partLookup?.Invoke(p.defName ?? "");
                    work += PartWork(info);
                }
            }
            if (count == 0) work = MinWork;
            return Math.Clamp(work, MinWork, MaxWork);
        }

        public static GroundCraftRole RoleForKind(CraftKind kind) => kind switch
        {
            CraftKind.Ship => GroundCraftRole.Ship,
            CraftKind.LaunchVehicle => GroundCraftRole.LaunchVehicle,
            CraftKind.Payload => GroundCraftRole.Payload,
            CraftKind.RocketStack => GroundCraftRole.RocketStack,
            _ => (GroundCraftRole)(-1)
        };

        public static bool IsGroundDesignKind(CraftKind kind)
            => kind == CraftKind.Ship || kind == CraftKind.LaunchVehicle || kind == CraftKind.Payload;

        public static string RoleText(GroundCraftRole role) => role switch
        {
            GroundCraftRole.Ship => "飞船",
            GroundCraftRole.LaunchVehicle => "运载器",
            GroundCraftRole.Payload => "载荷",
            GroundCraftRole.RocketStack => "整箭",
            _ => "未知"
        };

        public static string FacilityRoleText(GroundFacilityRole role) => role switch
        {
            GroundFacilityRole.Foundry => "制造车间",
            GroundFacilityRole.FinalAssembly => "总装工位",
            GroundFacilityRole.LaunchPad => "发射台",
            _ => "设施"
        };

        public static string StageText(GroundOrderStage stage) => stage switch
        {
            GroundOrderStage.Design => "设计",
            GroundOrderStage.Manufacturing => "制造中",
            GroundOrderStage.AwaitingTransport => "待转运",
            GroundOrderStage.TransportingToAssembly => "转运到总装",
            GroundOrderStage.AtAssembly => "总装等待双方",
            GroundOrderStage.AssemblyComplete => "总装完成",
            GroundOrderStage.TransportingToLaunchPad => "转运到发射台",
            GroundOrderStage.AtLaunchPad => "待发射",
            GroundOrderStage.LaunchTriggered => "已触发发射（入轨未验证）",
            GroundOrderStage.OrbitAchieved => "已入轨",
            GroundOrderStage.Failed => "失败",
            GroundOrderStage.Cancelled => "已取消",
            _ => "未知"
        };

        public static bool RoleMatchesKind(GroundCraftRole role, CraftKind kind)
            => role != GroundCraftRole.RocketStack && RoleForKind(kind) == role;
    }

    /// <summary>S01 地表制造门槛结果：所需能力/实际能力/缺失能力 + 可读原因。</summary>
    public sealed class GroundManufacturingCheck
    {
        public bool allowed;
        public CraftCapabilities required = CraftCapabilities.None;
        public CraftCapabilities actual = CraftCapabilities.None;
        public CraftCapabilities missing = CraftCapabilities.None;
        public bool capabilitiesKnown;
        public bool designHasMap;
        public float crewCapacity;
        public string reason = "";
        public string summary = "";
    }

    /// <summary>
    /// S01「设计图、地表制造与发射准备」地表门槛纯规则（阶段二 §2；CrewedCraftRules 的唯一地表落点）：
    /// · 有独立 Map 的船/站/载人飞船（以及带图火箭整箭）必须由具备 Shipyard 能力的制造设施建造；
    /// · 无 Map 核心舱/无图载人艇/普通载荷允许普通 Foundry（不通过改 hasMap 规避——hasMap 只看设计 hull）；
    /// · 乘员容量从设计实际 Part 的 ShipPartDef.crewCapacity 求和；
    /// · 设施能力来源消失/被拆时（capabilitiesKnown=true 且缺 Shipyard）明确拒绝并说明缺少哪种能力；
    /// · capabilitiesKnown=false 仅用于旧版纯核设施快照（运行时 CompGroundCraftFacility 始终填 true）。
    /// 制造中能力变化由 GroundFlowEngine.TickDesign/TickManufacturing 复核同一规则。
    /// </summary>
    public static class GroundManufacturingGate
    {
        public static CraftCapabilities RequiredCapabilities(CraftDesign? design, Func<string, GroundPartInfo?>? partLookup = null)
        {
            if (design == null) return CraftCapabilities.None;
            bool hasMap = design.hull != null && design.hull.hasMap;
            float crew = GroundCraftWork.CrewCapacity(design, partLookup);
            return CrewedCraftRules.RequiresShipyardForManufacturing(design.kind, hasMap, crew)
                ? CraftCapabilities.Shipyard : CraftCapabilities.None;
        }

        public static GroundManufacturingCheck Check(CraftDesign? design, GroundFacilityInfo? facility,
            Func<string, GroundPartInfo?>? partLookup = null)
        {
            if (design == null)
                return new GroundManufacturingCheck { allowed = false, reason = "缺少设计，无法检查制造能力。", summary = "缺少设计。" };
            if (facility == null || !facility.exists || !facility.operational)
                return new GroundManufacturingCheck
                {
                    allowed = false,
                    reason = "制造设施不存在或当前不可用，无法检查/开工制造。",
                    summary = "制造设施不存在或当前不可用。"
                };
            bool hasMap = design.hull != null && design.hull.hasMap;
            float crew = GroundCraftWork.CrewCapacity(design, partLookup);
            CraftCapabilities required = RequiredCapabilities(design, partLookup);
            CraftCapabilities actual = facility.capabilities;
            bool known = facility.capabilitiesKnown;
            GroundManufacturingCheck check = CheckCapabilities(required, actual, known, hasMap, crew,
                $"设计「{design.name}」({design.kind})");
            check.summary = BuildSummary(design, facility, check);
            return check;
        }

        public static GroundManufacturingCheck CheckCapabilities(CraftCapabilities required, CraftCapabilities actual,
            bool capabilitiesKnown, bool designHasMap, float crewCapacity, string subject = "")
        {
            var check = new GroundManufacturingCheck
            {
                required = required,
                actual = actual,
                capabilitiesKnown = capabilitiesKnown,
                designHasMap = designHasMap,
                crewCapacity = crewCapacity
            };
            if (required == CraftCapabilities.None)
            {
                check.allowed = true;
                check.summary = "不要求船坞能力（无图载荷/无图载人艇/普通载荷）。";
                return check;
            }
            if (!capabilitiesKnown)
            {
                // 仅旧版纯核设施快照走这里（运行时始终 known=true）；保留旧纯核算例，不用于真实制造判定。
                check.allowed = true;
                check.summary = "旧版设施快照未提供能力信息：按兼容回退不拦截（运行时 CompGroundCraftFacility 始终提供真实能力）。";
                return check;
            }
            check.missing = required & ~actual;
            if (check.missing == CraftCapabilities.None)
            {
                check.allowed = true;
                check.summary = "设施能力满足：" + CraftCapabilityRules.Describe(required) + "。";
                return check;
            }
            check.allowed = false;
            string who = string.IsNullOrEmpty(subject) ? "该制造项" : subject;
            string kindText = designHasMap ? "带独立 Map（有内部地图）" : "无 Map";
            string crewText = CrewedCraftRules.HasCrewCapacity(crewCapacity)
                ? $"乘员容量 {crewCapacity:0.#} 人" : "未声明乘员容量";
            check.reason = $"{who} 为{kindText}航天器（{crewText}），必须由具备船坞能力（Shipyard）的设施建造；"
                + $"当前设施能力：{CraftCapabilityRules.Describe(actual)}，{CraftCapabilityRules.DescribeMissing(actual, required)}。"
                + "请改用带 capabilityTags=Shipyard 的制造设施（如 PF_GroundCraft_Shipyard），或改用无 Map 设计（核心舱/无图载人艇/载荷）。";
            check.summary = check.reason;
            return check;
        }

        private static string BuildSummary(CraftDesign design, GroundFacilityInfo? facility, GroundManufacturingCheck check)
        {
            if (!check.allowed) return check.reason;
            if (check.required == CraftCapabilities.None) return check.summary;
            string fac = facility == null ? "未知设施" : (string.IsNullOrEmpty(facility.label) ? $"设施 #{facility.facilityId}" : facility.label);
            return $"「{design.name}」要求 {CraftCapabilityRules.Describe(check.required)}；{fac} 满足。";
        }
    }

    /// <summary>
    /// 地表流程阶段机（纯核）。宿主注入设施快照与可走格；运行时按 state 同步可见 Thing。
    /// 不变量：同一订单不会重复生成 kit / 运输单元；失败/取消保留设计快照与 kit 位置；重试幂等。
    /// </summary>
    public static class GroundFlowEngine
    {
        // ── 订单创建 ───────────────────────────────────────────────────────

        public static GroundCraftOrder? CreateOrder(GroundFlowState state, IGroundFlowHost host, CraftDesign? design,
            GroundCraftRole role, int foundryFacilityId, out string error, bool standalone = false,
            int assemblyFacilityId = -1, int launchPadFacilityId = -1, int groupId = -1, float workRequired = -1f,
            Func<string, GroundPartInfo?>? partLookup = null, RecoveredStageQuote? reuseQuote = null,
            int recoveredStageId = -1)
        {
            error = "";
            if (state == null || host == null) { error = "流程状态或宿主为空。"; return null; }
            if (design == null) { error = "缺少设计，无法下单。"; return null; }
            if (role == GroundCraftRole.RocketStack)
            {
                error = "整箭直接设计沿用既有火箭组装器（CompRocketAssembler），不在地表分体流程中重复下单。";
                return null;
            }
            if (!GroundCraftWork.RoleMatchesKind(role, design.kind))
            {
                error = $"设计「{design.name}」的类型 {design.kind} 与订单角色 {role} 不匹配。";
                return null;
            }
            GroundFacilityInfo? foundry = ResolveFacility(host, foundryFacilityId, GroundFacilityRole.Foundry);
            if (foundry == null)
            {
                error = $"制造设施不可用（facility:{foundryFacilityId}）。";
                return null;
            }

            // S01 地表制造门槛：有独立 Map 的船/站/载人飞船必须有 Shipyard 能力；无图核心舱/无图载人艇/载荷不要求。
            CraftCapabilities required = GroundManufacturingGate.RequiredCapabilities(design, partLookup);
            GroundManufacturingCheck gate = GroundManufacturingGate.Check(design, foundry, partLookup);
            if (!gate.allowed)
            {
                error = gate.reason;
                return null;
            }

            // S04 整级复用：必须由调用方给出兼容报价；workRequired 固定为「只制造缺失件」的工时（可为 0）。
            bool workFixed = false;
            float work;
            if (reuseQuote != null)
            {
                if (!reuseQuote.compatible || !reuseQuote.usable)
                {
                    error = "回收一级不可整级复用：" + (string.IsNullOrEmpty(reuseQuote.reason) ? "接口不兼容。" : reuseQuote.reason);
                    return null;
                }
                if (recoveredStageId < 0 && reuseQuote.stageId > 0) recoveredStageId = reuseQuote.stageId;
                if (recoveredStageId < 0)
                {
                    error = "整级复用缺少回收级来源 id。";
                    return null;
                }
                work = Math.Max(0f, reuseQuote.remainingWork);
                workFixed = true;
            }
            else
            {
                work = workRequired > 0f ? workRequired : GroundCraftWork.WorkRequired(design, partLookup);
                workFixed = workRequired > 0f;
            }

            CraftDesign snapshot = GroundDesignCopy.Clone(design)!;
            var order = new GroundCraftOrder
            {
                orderId = state.nextOrderId++,
                groupId = groupId >= 0 ? groupId : -1,
                role = role,
                designKind = design.kind,
                designId = design.designId ?? "",
                designName = design.name ?? "",
                design = snapshot,
                designRevision = design.revision,
                stage = GroundOrderStage.Design,
                standalone = standalone,
                foundryFacilityId = foundryFacilityId,
                assemblyFacilityId = assemblyFacilityId,
                launchPadFacilityId = launchPadFacilityId,
                workRequired = work,
                workRequiredFixed = workFixed,
                requiredCapabilities = required,
                designCrewCapacity = GroundCraftWork.CrewCapacity(snapshot, partLookup),
                recoveredStageId = reuseQuote != null ? recoveredStageId : -1,
                reuseApplied = reuseQuote != null,
                reuseWorkSaved = reuseQuote != null ? reuseQuote.reusedWork : 0f,
                reuseReusedPartCount = reuseQuote != null ? reuseQuote.reusedParts.Count : 0,
                reuseMissingPartCount = reuseQuote != null ? reuseQuote.missingParts.Count : 0,
                reuseSummary = reuseQuote != null ? reuseQuote.summary : "",
                createdTick = state.currentTick,
                stageChangedTick = state.currentTick
            };
            state.orders.Add(order);
            Emit(host, GroundFlowEventKind.OrderCreated, order.orderId, -1, -1,
                $"订单 #{order.orderId}：{GroundCraftWork.RoleText(role)}「{order.designName}」已下单到{GroundCraftWork.FacilityRoleText(GroundFacilityRole.Foundry)} #{foundryFacilityId}");
            return order;
        }

        public static GroundFacilityInfo? ResolveFacility(IGroundFlowHost host, int facilityId, GroundFacilityRole role)
        {
            if (host == null || facilityId < 0) return null;
            GroundFacilityInfo? f = host.FindFacility(facilityId);
            if (f == null || !f.exists || !f.operational || f.role != role) return null;
            return f;
        }

        // ── Tick ──────────────────────────────────────────────────────────

        public static void Tick(GroundFlowState state, IGroundFlowHost host, int ticks = 1)
        {
            if (state == null || host == null || ticks <= 0) return;
            for (int i = 0; i < ticks; i++)
            {
                state.currentTick++;
                TickTransports(state, host);
                TickOrders(state, host);
            }
        }

        private static void TickTransports(GroundFlowState state, IGroundFlowHost host)
        {
            if (state.transports.Count == 0) return;
            for (int i = 0; i < state.transports.Count; i++)
            {
                GroundTransportState? tr = state.transports[i];
                if (tr == null) { state.transports.RemoveAt(i--); continue; }
                if (tr.parked) continue;
                if (tr.plan == null)
                {
                    GroundCraftOrder? broken = state.FindOrder(tr.orderId);
                    if (broken != null) FailOrder(state, host, broken, "转运路径状态丢失。", $"path:order:{broken.orderId}");
                    state.transports.RemoveAt(i--);
                    continue;
                }
                GroundCraftOrder? order = state.FindOrder(tr.orderId);
                if (order == null)
                {
                    state.transports.RemoveAt(i--);
                    continue;
                }
                if (order.paused || order.stage == GroundOrderStage.Failed || order.stage == GroundOrderStage.Cancelled
                    || order.stage == GroundOrderStage.OrbitAchieved || order.stage == GroundOrderStage.LaunchTriggered)
                    continue;
                GroundOrderStage expected = tr.destination == GroundTransportDestination.FinalAssembly
                    ? GroundOrderStage.TransportingToAssembly : GroundOrderStage.TransportingToLaunchPad;
                if (order.stage != expected) continue;

                GroundFacilityRole destRole = tr.destination == GroundTransportDestination.FinalAssembly
                    ? GroundFacilityRole.FinalAssembly : GroundFacilityRole.LaunchPad;
                GroundFacilityInfo? dest = ResolveFacility(host, tr.toFacilityId, destRole);
                if (dest == null)
                {
                    GroundCraftKit? lostKit = state.FindKit(tr.kitId);
                    if (lostKit != null)
                    {
                        lostKit.state = tr.destination == GroundTransportDestination.FinalAssembly
                            ? GroundKitState.Ready : GroundKitState.AssembledStack;
                        if (tr.destination == GroundTransportDestination.FinalAssembly) order.assemblyFacilityId = -1;
                        else order.launchPadFacilityId = -1;
                    }
                    order.transportId = -1;
                    order.parkedTransportId = -1;
                    state.transports.RemoveAt(i--);
                    FailOrder(state, host, order,
                        $"转运目标丢失：{GroundCraftWork.FacilityRoleText(destRole)} 设施 #{tr.toFacilityId} 已不存在。",
                        $"facility:{tr.toFacilityId}");
                    continue;
                }

                tr.plan.Step(1);
                if (tr.plan.Arrived)
                {
                    GroundCraftKit? kit = state.FindKit(tr.kitId);
                    order.transportId = -1;
                    if (kit != null)
                    {
                        kit.lastFacilityId = tr.toFacilityId;
                        kit.lastCellX = tr.plan.Goal.x;
                        kit.lastCellZ = tr.plan.Goal.z;
                        kit.mapId = dest.mapId;
                    }
                    if (tr.destination == GroundTransportDestination.FinalAssembly)
                    {
                        if (kit != null) kit.state = GroundKitState.AtAssembly;
                        order.assemblyFacilityId = tr.toFacilityId;
                        int arrivedX = tr.plan.Goal.x, arrivedZ = tr.plan.Goal.z;
                        state.transports.RemoveAt(i--);
                        // S04 可见实物：到达总装设施后保留停放实体（等待配套件/总装），不进入"无实体"空窗。
                        EnsureParkedTransport(state, order, kit, dest.mapId, tr.toFacilityId, arrivedX, arrivedZ,
                            GroundTransportDestination.FinalAssembly);
                        SetStage(state, host, order, GroundOrderStage.AtAssembly,
                            $"订单 #{order.orderId}：{GroundCraftWork.RoleText(order.role)} 已入站总装设施 #{tr.toFacilityId}");
                    }
                    else
                    {
                        if (kit != null) kit.state = GroundKitState.AtLaunchPad;
                        order.launchPadFacilityId = tr.toFacilityId;
                        tr.parked = true;
                        tr.active = false;
                        order.parkedTransportId = tr.transportId;
                        SetStage(state, host, order, GroundOrderStage.AtLaunchPad,
                            $"订单 #{order.orderId}：整箭已到达发射台 #{tr.toFacilityId}（待发射）");
                    }
                }
            }
        }

        private static void TickOrders(GroundFlowState state, IGroundFlowHost host)
        {
            // 先拍快照：总装会在本轮追加新整箭订单，新订单从下个 tick 开始处理。
            var snapshot = new List<GroundCraftOrder>(state.orders);
            for (int i = 0; i < snapshot.Count; i++)
            {
                GroundCraftOrder? order = snapshot[i];
                if (order == null || order.paused) continue;
                if (order.stage == GroundOrderStage.OrbitAchieved || order.stage == GroundOrderStage.Cancelled
                    || order.stage == GroundOrderStage.Failed || order.stage == GroundOrderStage.LaunchTriggered)
                    continue;
                if (order.IsMergedSource) continue;
                switch (order.stage)
                {
                    case GroundOrderStage.Design:
                        TickDesign(state, host, order);
                        break;
                    case GroundOrderStage.Manufacturing:
                        TickManufacturing(state, host, order);
                        break;
                    case GroundOrderStage.AwaitingTransport:
                        TickAwaitingTransport(state, host, order);
                        break;
                    case GroundOrderStage.TransportingToAssembly:
                        TickTransporting(state, host, order, GroundTransportDestination.FinalAssembly);
                        break;
                    case GroundOrderStage.AtAssembly:
                        TickAtAssembly(state, host, order);
                        break;
                    case GroundOrderStage.AssemblyComplete:
                        TickAssemblyComplete(state, host, order);
                        break;
                    case GroundOrderStage.TransportingToLaunchPad:
                        TickTransporting(state, host, order, GroundTransportDestination.LaunchPad);
                        break;
                    case GroundOrderStage.AtLaunchPad:
                        TickAtLaunchPad(state, host, order);
                        break;
                    default:
                        break;
                }
            }
        }

        private static void TickDesign(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder order)
        {
            if (order.design == null)
            {
                FailOrder(state, host, order, "订单缺少设计快照，无法开始制造。", $"order:{order.orderId}");
                return;
            }
            GroundFacilityInfo? foundry = ResolveFacility(host, order.foundryFacilityId, GroundFacilityRole.Foundry);
            if (foundry == null)
            {
                FailOrder(state, host, order,
                    $"制造设施 #{order.foundryFacilityId} 不存在或不可用。", $"facility:{order.foundryFacilityId}");
                return;
            }
            CraftCapabilities required = RequiredCapabilitiesOf(order);
            GroundManufacturingCheck gate = GroundManufacturingGate.CheckCapabilities(required, foundry.capabilities,
                foundry.capabilitiesKnown, order.design.hull != null && order.design.hull.hasMap,
                order.designCrewCapacity, $"订单 #{order.orderId} 的设计「{order.designName}」");
            if (!gate.allowed)
            {
                FailOrder(state, host, order,
                    "制造设施能力不满足 S01 船坞门槛：" + gate.reason + "（设计快照已保留；改用具备 Shipyard 能力的设施后可重试）",
                    $"facility:{foundry.facilityId}:capability:{gate.missing}");
                return;
            }
            if (!order.workRequiredFixed && order.workRequired <= 0f)
                order.workRequired = GroundCraftWork.WorkRequired(order.design, null);
            SetStage(state, host, order, GroundOrderStage.Manufacturing,
                $"订单 #{order.orderId}：开始制造「{order.designName}」（工时 {order.workRequired:F0}）");
        }

        private static void TickManufacturing(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder order)
        {
            GroundFacilityInfo? foundry = ResolveFacility(host, order.foundryFacilityId, GroundFacilityRole.Foundry);
            if (foundry == null)
            {
                FailOrder(state, host, order,
                    $"制造设施 #{order.foundryFacilityId} 在制造中被拆除或不可用（设计快照与进度已保留）。",
                    $"facility:{order.foundryFacilityId}");
                return;
            }
            // 制造中设施能力变化：S01 要求按同一门槛复核；缺 Shipyard 时拒绝继续并说明（进度保留，补足能力后可重试）。
            CraftCapabilities required = RequiredCapabilitiesOf(order);
            if (required != CraftCapabilities.None)
            {
                GroundManufacturingCheck gate = GroundManufacturingGate.CheckCapabilities(required, foundry.capabilities,
                    foundry.capabilitiesKnown, order.design != null && order.design.hull != null && order.design.hull.hasMap,
                    order.designCrewCapacity, $"订单 #{order.orderId} 的设计「{order.designName}」");
                if (!gate.allowed)
                {
                    FailOrder(state, host, order,
                        "制造中设施能力变化：" + gate.reason + $"（已投入工时 {order.workDone:F0}/{order.workRequired:F0} 已保留；补足能力后可重试）",
                        $"facility:{foundry.facilityId}:capability:{gate.missing}");
                    return;
                }
            }
            if (order.kitId >= 0)
            {
                // 幂等兜底：已有 kit（例如读档/重入）则直接进入待转运，不重复生成。
                GroundCraftKit? existing = state.FindKit(order.kitId);
                if (existing != null)
                {
                    EnsureParkedTransport(state, order, existing, existing.mapId, foundry.facilityId,
                        existing.lastCellX, existing.lastCellZ, GroundTransportDestination.FinalAssembly);
                    SetStage(state, host, order, GroundOrderStage.AwaitingTransport, $"订单 #{order.orderId}：kit 已存在，进入待转运。");
                    return;
                }
                order.kitId = -1;
            }
            float perTick = foundry.workPerSecond > 0f ? foundry.workPerSecond / 60f : 0.01f;
            order.workDone += perTick;
            if (order.workDone < order.workRequired) return;
            order.workDone = order.workRequired;
            GroundCraftKit kit = CreateKitForOrder(state, order, foundry, GroundKitState.Ready, order.role);
            order.kitId = kit.kitId;
            // 制造完成即刻生成停放可见实体（AwaitingTransport 期间不再"隐身"）；下一 tick 找到总装设施后转成
            // 在途运输单元（同一 transport 机制，不重复生成）。
            EnsureParkedTransport(state, order, kit, foundry.mapId, foundry.facilityId, kit.lastCellX, kit.lastCellZ,
                GroundTransportDestination.FinalAssembly);
            Emit(host, GroundFlowEventKind.KitCreated, order.orderId, kit.kitId, -1,
                $"订单 #{order.orderId}：制造完成，生成 kit #{kit.kitId}（{kit.label}）");
            order.waitingReason = "";
            SetStage(state, host, order, GroundOrderStage.AwaitingTransport, $"订单 #{order.orderId}：制造完成，待转运到总装");
        }

        private static CraftCapabilities RequiredCapabilitiesOf(GroundCraftOrder order)
        {
            if (order == null) return CraftCapabilities.None;
            if (order.requiredCapabilities != CraftCapabilities.None) return order.requiredCapabilities;
            // 旧存档订单没有 requiredCapabilities：按设计快照（无 partLookup 时 crew=0）保守补算带图船/站要求。
            return GroundManufacturingGate.RequiredCapabilities(order.design, null);
        }

        private static void TickAwaitingTransport(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder order)
        {
            GroundCraftKit? kit = state.FindKit(order.kitId);
            if (kit == null)
            {
                // kit 丢失：若工单还没造出实体，退回制造；否则明确失败（保留订单信息）。
                if (order.workDone <= 0f)
                {
                    order.kitId = -1;
                    SetStage(state, host, order, GroundOrderStage.Manufacturing, $"订单 #{order.orderId}：kit 丢失，重新制造。");
                }
                else FailOrder(state, host, order, $"订单 #{order.orderId} 的 kit #{order.kitId} 丢失。", $"kit:{order.kitId}");
                return;
            }
            EnsureParkedTransport(state, order, kit, kit.mapId, kit.lastFacilityId, kit.lastCellX, kit.lastCellZ,
                GroundTransportDestination.FinalAssembly);

            GroundFacilityInfo? assembly = order.assemblyFacilityId >= 0
                ? ResolveFacility(host, order.assemblyFacilityId, GroundFacilityRole.FinalAssembly)
                : host.FindNearestFacility(kit.mapId, GroundFacilityRole.FinalAssembly, kit.lastCellX, kit.lastCellZ);
            if (assembly == null)
            {
                if (order.assemblyFacilityId >= 0)
                {
                    int lostId = order.assemblyFacilityId;
                    order.assemblyFacilityId = -1;
                    kit.state = GroundKitState.Ready;
                    FailOrder(state, host, order,
                        $"总装设施 #{lostId} 已不可用；kit #{kit.kitId} 保留在 ({kit.lastCellX},{kit.lastCellZ})，可重试改派。",
                        $"facility:{lostId}");
                }
                else order.waitingReason = "未找到可用总装设施（等待建造）";
                return;
            }
            order.assemblyFacilityId = assembly.facilityId;
            order.waitingReason = "";
            if (kit.mapId >= 0 && assembly.mapId >= 0 && kit.mapId != assembly.mapId)
            {
                order.assemblyFacilityId = -1;
                FailOrder(state, host, order,
                    $"总装设施 #{assembly.facilityId} 与 kit 不在同一地图（kit mapId={kit.mapId}，设施 mapId={assembly.mapId}）。",
                    $"facility:{assembly.facilityId}");
                return;
            }

            GroundFacilityInfo? from = kit.lastFacilityId >= 0 ? host.FindFacility(kit.lastFacilityId) : null;
            int fromMap = from != null ? from.mapId : kit.mapId;
            int fromX = kit.lastCellX, fromZ = kit.lastCellZ;
            if (fromMap < 0) fromMap = assembly.mapId;
            int ticksPerCell = from != null && from.ticksPerCell > 0 ? from.ticksPerCell
                : (assembly.ticksPerCell > 0 ? assembly.ticksPerCell : 15);
            GroundTransportPlan plan = BuildPlan(host, fromMap, assembly.mapId, fromX, fromZ,
                assembly.cellX, assembly.cellZ, assembly.mapWidth, assembly.mapHeight, ticksPerCell);
            if (!plan.pathFound)
            {
                FailOrder(state, host, order,
                    $"转运到总装失败：{plan.failureReason}",
                    $"path:({fromX},{fromZ})->({assembly.cellX},{assembly.cellZ})");
                return;
            }
            RemoveParkedTransportsForOrder(state, order);
            GroundTransportState tr = CreateTransport(state, order, kit, fromMap, from != null ? from.facilityId : -1,
                assembly.facilityId, GroundTransportDestination.FinalAssembly, plan);
            kit.state = GroundKitState.InTransitToAssembly;
            order.transportId = tr.transportId;
            Emit(host, GroundFlowEventKind.TransportCreated, order.orderId, kit.kitId, tr.transportId,
                $"订单 #{order.orderId}：可见运输单元 #{tr.transportId} 出发前往总装设施 #{assembly.facilityId}");
            SetStage(state, host, order, GroundOrderStage.TransportingToAssembly,
                $"订单 #{order.orderId}：转运中 → 总装设施 #{assembly.facilityId}（{plan.cells.Count} 格）");
        }

        private static void TickTransporting(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder order,
            GroundTransportDestination destination)
        {
            GroundTransportState? tr = order.transportId >= 0 ? state.FindTransport(order.transportId) : null;
            if (tr != null) return;
            // 运输状态丢失（坏档/异常）：回退到可恢复阶段，不重复生成 kit。
            GroundCraftKit? kit = state.FindKit(order.kitId);
            order.transportId = -1;
            if (destination == GroundTransportDestination.FinalAssembly)
            {
                if (kit != null && kit.state == GroundKitState.InTransitToAssembly) kit.state = GroundKitState.Ready;
                order.waitingReason = "运输单元状态丢失，回到待转运";
                SetStage(state, host, order, GroundOrderStage.AwaitingTransport, $"订单 #{order.orderId}：运输状态丢失，回退待转运。");
                if (kit != null) EnsureParkedTransport(state, order, kit, kit.mapId, kit.lastFacilityId, kit.lastCellX, kit.lastCellZ,
                    GroundTransportDestination.FinalAssembly);
            }
            else
            {
                if (kit != null && kit.state == GroundKitState.InTransitToLaunchPad) kit.state = GroundKitState.AssembledStack;
                SetStage(state, host, order, GroundOrderStage.AssemblyComplete, $"订单 #{order.orderId}：整箭运输状态丢失，回到总装完成。");
                if (kit != null) EnsureParkedTransport(state, order, kit, kit.mapId, kit.lastFacilityId, kit.lastCellX, kit.lastCellZ,
                    GroundTransportDestination.LaunchPad);
            }
        }

        private static void TickAtAssembly(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder order)
        {
            if (order.IsStack)
            {
                // 整箭订单不会停在 AtAssembly；若异常到达则按总装完成续走。
                SetStage(state, host, order, GroundOrderStage.AssemblyComplete, $"订单 #{order.orderId}：整箭直接续走发射台转运。");
                return;
            }
            GroundFacilityInfo? assembly = ResolveFacility(host, order.assemblyFacilityId, GroundFacilityRole.FinalAssembly);
            if (assembly == null)
            {
                int lostId = order.assemblyFacilityId;
                GroundCraftKit? lostKit = state.FindKit(order.kitId);
                if (lostKit != null) lostKit.state = GroundKitState.Ready;
                order.assemblyFacilityId = -1;
                FailOrder(state, host, order,
                    $"总装设施 #{lostId} 已不可用；kit #{order.kitId} 保留在原位 ({GroundKitCellText(lostKit)})，可重试改派。",
                    $"facility:{lostId}");
                return;
            }
            GroundCraftKit? waitingKit = state.FindKit(order.kitId);
            if (waitingKit != null)
                EnsureParkedTransport(state, order, waitingKit, waitingKit.mapId, assembly.facilityId,
                    waitingKit.lastCellX, waitingKit.lastCellZ, GroundTransportDestination.FinalAssembly);
            TryAssembleAt(state, host, order, assembly);
        }

        private static void TickAssemblyComplete(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder order)
        {
            if (!order.IsStack)
            {
                // 源订单被并入整箭后由 IsMergedSource 跳过；异常情况下不重复生成运输。
                return;
            }
            GroundCraftKit? kit = state.FindKit(order.kitId);
            if (kit == null)
            {
                FailOrder(state, host, order, $"整箭 kit #{order.kitId} 丢失。", $"kit:{order.kitId}");
                return;
            }
            // 总装完成待运期间整箭必须有可见实体（停在总装设施原位）；发运时再替换为在途运输单元。
            EnsureParkedTransport(state, order, kit, kit.mapId, kit.lastFacilityId, kit.lastCellX, kit.lastCellZ,
                GroundTransportDestination.LaunchPad);
            if (kit.state == GroundKitState.AtLaunchPad)
            {
                SetStage(state, host, order, GroundOrderStage.AtLaunchPad, $"订单 #{order.orderId}：整箭已在发射台。");
                return;
            }
            if (kit.state == GroundKitState.InTransitToLaunchPad && order.transportId >= 0)
            {
                SetStage(state, host, order, GroundOrderStage.TransportingToLaunchPad, $"订单 #{order.orderId}：整箭转运中。");
                return;
            }

            GroundFacilityInfo? assembly = ResolveFacility(host, order.assemblyFacilityId, GroundFacilityRole.FinalAssembly);
            // 总装设施被拆：首次发现时明确失败并保留整箭位置；重试后 assemblyFacilityId 已清 -1，
            // 只要发射台可用，仍可从 kit 最后位置发往发射台（不因原点设施没了而永久卡死）。
            if (assembly == null && order.assemblyFacilityId >= 0)
            {
                // 总装设施被拆：整箭仍在最后位置（kit.lastCell），可改派发射台重试。
                int lostId = order.assemblyFacilityId;
                order.assemblyFacilityId = -1;
                FailOrder(state, host, order,
                    $"总装设施 #{lostId} 已不可用；整箭 kit #{kit.kitId} 保留在原位 ({GroundKitCellText(kit)})，可重试改派发射台。",
                    $"facility:{lostId}");
                return;
            }
            GroundFacilityInfo? pad = order.launchPadFacilityId >= 0
                ? ResolveFacility(host, order.launchPadFacilityId, GroundFacilityRole.LaunchPad)
                : host.FindNearestFacility(kit.mapId, GroundFacilityRole.LaunchPad, kit.lastCellX, kit.lastCellZ);
            if (pad == null)
            {
                if (order.launchPadFacilityId >= 0)
                {
                    int lostId = order.launchPadFacilityId;
                    order.launchPadFacilityId = -1;
                    FailOrder(state, host, order,
                        $"发射台 #{lostId} 已不可用；整箭 kit #{kit.kitId} 保留在原位 ({GroundKitCellText(kit)})，可重试改派。",
                        $"facility:{lostId}");
                }
                else order.waitingReason = "未找到可用发射台（等待建造）";
                return;
            }
            order.launchPadFacilityId = pad.facilityId;
            order.waitingReason = "";
            if (kit.mapId >= 0 && pad.mapId >= 0 && kit.mapId != pad.mapId)
            {
                order.launchPadFacilityId = -1;
                FailOrder(state, host, order,
                    $"发射台 #{pad.facilityId} 与整箭不在同一地图（整箭 mapId={kit.mapId}，发射台 mapId={pad.mapId}）。",
                    $"facility:{pad.facilityId}");
                return;
            }
            int fromMap = kit.mapId >= 0 ? kit.mapId : (assembly?.mapId ?? -1);
            int ticksPerCell = assembly != null && assembly.ticksPerCell > 0 ? assembly.ticksPerCell
                : (pad.ticksPerCell > 0 ? pad.ticksPerCell : 15);
            GroundTransportPlan plan = BuildPlan(host, fromMap, pad.mapId, kit.lastCellX, kit.lastCellZ,
                pad.cellX, pad.cellZ, pad.mapWidth, pad.mapHeight, ticksPerCell);
            if (!plan.pathFound)
            {
                FailOrder(state, host, order,
                    $"转运到发射台失败：{plan.failureReason}",
                    $"path:({kit.lastCellX},{kit.lastCellZ})->({pad.cellX},{pad.cellZ})");
                return;
            }
            RemoveParkedTransportsForOrder(state, order);
            GroundTransportState tr = CreateTransport(state, order, kit, fromMap, assembly?.facilityId ?? -1,
                pad.facilityId, GroundTransportDestination.LaunchPad, plan);
            kit.state = GroundKitState.InTransitToLaunchPad;
            order.transportId = tr.transportId;
            Emit(host, GroundFlowEventKind.TransportCreated, order.orderId, kit.kitId, tr.transportId,
                $"订单 #{order.orderId}：整箭运输单元 #{tr.transportId} 出发前往发射台 #{pad.facilityId}");
            SetStage(state, host, order, GroundOrderStage.TransportingToLaunchPad,
                $"订单 #{order.orderId}：转运中 → 发射台 #{pad.facilityId}（{plan.cells.Count} 格）");
        }

        private static void TickAtLaunchPad(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder order)
        {
            if (!order.IsStack) return;
            if (ResolveFacility(host, order.launchPadFacilityId, GroundFacilityRole.LaunchPad) == null)
            {
                int lostId = order.launchPadFacilityId;
                order.launchPadFacilityId = -1;
                GroundCraftKit? kit = state.FindKit(order.kitId);
                if (kit != null && kit.state == GroundKitState.AtLaunchPad) kit.state = GroundKitState.AssembledStack;
                RemoveTransportsForOrder(state, order);
                order.parkedTransportId = -1;
                FailOrder(state, host, order,
                    $"发射台 #{lostId} 已不可用；整箭 kit #{order.kitId} 保留在原位 ({GroundKitCellText(kit)})，可重试改派。",
                    $"facility:{lostId}");
                return;
            }
            // 待发射阶段始终有可见可选实体（停靠的转运单元）；旧存档/异常缺失时按 kit 原位补回。
            if (FindParkedTransport(state, order.orderId) == null)
            {
                GroundCraftKit? kit = state.FindKit(order.kitId);
                if (kit != null)
                    EnsureParkedTransport(state, order, kit, kit.mapId, order.launchPadFacilityId,
                        kit.lastCellX, kit.lastCellZ, GroundTransportDestination.LaunchPad);
            }
        }

        // ── 总装 ──────────────────────────────────────────────────────────

        /// <summary>按按钮总装：有配套件则请求双方，无配套件则转为单件总装。返回是否已执行/已登记。</summary>
        public static bool RequestAssembly(GroundFlowState state, IGroundFlowHost host, int orderId, out string reason)
        {
            reason = "";
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || host == null || order == null) { reason = "订单不存在。"; return false; }
            if (order.IsStack) { reason = "整箭订单已是总装产物。"; return false; }
            if (order.IsMergedSource) { reason = "该订单已并入整箭。"; return false; }
            if (order.paused) { reason = "订单已暂停，先继续再总装。"; return false; }
            if (order.stage != GroundOrderStage.AtAssembly) { reason = "订单尚未到达总装设施。"; return false; }
            GroundFacilityInfo? assembly = ResolveFacility(host, order.assemblyFacilityId, GroundFacilityRole.FinalAssembly);
            if (assembly == null) { reason = "总装设施不可用。"; return false; }
            GroundCraftOrder? partner = FindPartner(state, order, assembly.facilityId);
            if (partner != null) partner.assemblyRequested = true;
            else order.standalone = true;
            order.assemblyRequested = true;
            if (TryAssembleAt(state, host, order, assembly)) { reason = ""; return true; }
            reason = "当前无法完成总装（请检查配套件/总装设施）。";
            return false;
        }

        private static GroundCraftOrder? FindPartner(GroundFlowState state, GroundCraftOrder order, int assemblyFacilityId)
        {
            if (order.IsStack) return null;
            bool wantLauncher = order.role != GroundCraftRole.LaunchVehicle;
            GroundCraftOrder? best = null;
            for (int i = 0; i < state.orders.Count; i++)
            {
                GroundCraftOrder? other = state.orders[i];
                if (other == null || ReferenceEquals(other, order)) continue;
                if (other.IsStack || other.IsMergedSource) continue;
                if (other.paused || other.stage != GroundOrderStage.AtAssembly) continue;
                if (other.assemblyFacilityId != assemblyFacilityId) continue;
                if ((other.role == GroundCraftRole.LaunchVehicle) != wantLauncher) continue;
                GroundCraftKit? otherKit = state.FindKit(other.kitId);
                if (otherKit == null || otherKit.state != GroundKitState.AtAssembly) continue;
                if (best == null) { best = other; continue; }
                // 同组优先；否则取最早下单（orderId 最小）保证确定性。
                bool sameGroup = order.groupId >= 0 && other.groupId == order.groupId;
                bool bestSameGroup = order.groupId >= 0 && best.groupId == order.groupId;
                if (sameGroup && !bestSameGroup) best = other;
                else if (sameGroup == bestSameGroup && other.orderId < best.orderId) best = other;
            }
            return best;
        }

        private static bool TryAssembleAt(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder order,
            GroundFacilityInfo assembly)
        {
            if (order.IsStack || order.IsMergedSource) return false;
            GroundCraftKit? kit = state.FindKit(order.kitId);
            if (kit == null || kit.state != GroundKitState.AtAssembly) return false;
            GroundCraftOrder? partner = FindPartner(state, order, assembly.facilityId);
            bool auto = assembly.autoAssemble || order.assemblyRequested || (partner != null && partner.assemblyRequested);
            if (partner == null && !order.standalone)
            {
                order.waitingReason = order.role == GroundCraftRole.LaunchVehicle
                    ? "总装等待飞船/载荷 kit 到达" : "总装等待运载器 kit 到达";
                return false;
            }
            if (!auto)
            {
                order.waitingReason = "等待手动总装（按「总装」按钮）";
                return false;
            }

            GroundCraftOrder primary = order.role == GroundCraftRole.LaunchVehicle && partner != null ? partner : order;
            GroundCraftOrder? launcherOrder = primary.role == GroundCraftRole.LaunchVehicle
                ? primary : (partner != null && partner.role == GroundCraftRole.LaunchVehicle ? partner : null);
            GroundCraftKit? primaryKit = state.FindKit(primary.kitId);
            GroundCraftKit? launcherKit = launcherOrder != null ? state.FindKit(launcherOrder.kitId) : null;
            if (primaryKit == null) return false;

            string shipLabel = primary.designName ?? "";
            string stackLabel = launcherOrder != null && !ReferenceEquals(primary, launcherOrder)
                ? $"{shipLabel} + {launcherOrder.designName}" : shipLabel;
            var stackOrder = new GroundCraftOrder
            {
                orderId = state.nextOrderId++,
                groupId = primary.groupId >= 0 ? primary.groupId : (launcherOrder?.groupId ?? -1),
                role = GroundCraftRole.RocketStack,
                designKind = primary.designKind,
                designId = primary.designId,
                designName = stackLabel,
                design = GroundDesignCopy.Clone(primary.design),
                launcherDesign = launcherOrder != null ? GroundDesignCopy.Clone(launcherOrder.design) : null,
                designRevision = primary.designRevision,
                stage = GroundOrderStage.AssemblyComplete,
                standalone = launcherOrder == null,
                assemblyFacilityId = assembly.facilityId,
                foundryFacilityId = -1,
                workDone = 0f,
                workRequired = 0f,
                workRequiredFixed = launcherOrder != null && launcherOrder.reuseApplied,
                recoveredStageId = launcherOrder != null ? launcherOrder.recoveredStageId : -1,
                reuseApplied = launcherOrder != null && launcherOrder.reuseApplied,
                reuseWorkSaved = launcherOrder != null ? launcherOrder.reuseWorkSaved : 0f,
                reuseReusedPartCount = launcherOrder != null ? launcherOrder.reuseReusedPartCount : 0,
                reuseMissingPartCount = launcherOrder != null ? launcherOrder.reuseMissingPartCount : 0,
                reuseSummary = launcherOrder != null ? launcherOrder.reuseSummary ?? "" : "",
                createdTick = state.currentTick,
                stageChangedTick = state.currentTick
            };
            stackOrder.sourceOrderIds.Add(primary.orderId);
            if (launcherOrder != null) stackOrder.sourceOrderIds.Add(launcherOrder.orderId);
            state.orders.Add(stackOrder);

            GroundCraftKit stackKit = CreateKitForOrder(state, stackOrder, assembly, GroundKitState.AssembledStack,
                GroundCraftRole.RocketStack);
            stackKit.designName = stackLabel;
            stackKit.label = stackLabel;
            stackKit.partCount = primaryKit.partCount + (launcherKit != null ? launcherKit.partCount : 0);
            if (launcherKit != null)
            {
                stackKit.hasMap = primaryKit.hasMap;
                stackKit.mapWidth = primaryKit.mapWidth;
                stackKit.mapHeight = primaryKit.mapHeight;
            }
            stackOrder.kitId = stackKit.kitId;
            stackOrder.stageChangedTick = state.currentTick;

            // 源订单止于「总装完成」，kit 标记已消耗；整箭订单接续后续阶段。
            FinishSourceOrder(state, host, primary, stackOrder, primaryKit);
            if (launcherOrder != null && !ReferenceEquals(launcherOrder, primary)) FinishSourceOrder(state, host, launcherOrder, stackOrder, launcherKit);
            // 新整箭 kit 在原地有停放实体（AssemblyComplete 待运）；源 kit 的停放实体已随并入移除。
            EnsureParkedTransport(state, stackOrder, stackKit, assembly.mapId, assembly.facilityId,
                stackKit.lastCellX, stackKit.lastCellZ, GroundTransportDestination.LaunchPad);
            Emit(host, GroundFlowEventKind.AssemblyCompleted, stackOrder.orderId, stackKit.kitId, -1,
                $"总装完成：订单 #{stackOrder.orderId}「{stackLabel}」");
            return true;
        }

        private static void FinishSourceOrder(GroundFlowState state, IGroundFlowHost host, GroundCraftOrder source,
            GroundCraftOrder stackOrder, GroundCraftKit? sourceKit)
        {
            source.stackOrderId = stackOrder.orderId;
            source.transportId = -1;
            source.parkedTransportId = -1;
            source.waitingReason = "";
            source.assemblyRequested = false;
            RemoveParkedTransportsForOrder(state, source);
            if (sourceKit != null)
            {
                sourceKit.state = GroundKitState.ConsumedInStack;
                sourceKit.consumedByStackOrderId = stackOrder.orderId;
            }
            SetStage(state, host, source, GroundOrderStage.AssemblyComplete,
                $"订单 #{source.orderId}：已并入整箭订单 #{stackOrder.orderId}（总装完成）");
        }

        private static GroundCraftKit CreateKitForOrder(GroundFlowState state, GroundCraftOrder order,
            GroundFacilityInfo facility, GroundKitState kitState, GroundCraftRole role)
        {
            int partCount = 0;
            if (order.design?.parts != null)
                for (int i = 0; i < order.design.parts.Count; i++)
                    if (order.design.parts[i] != null && !order.design.parts[i].cancelled) partCount++;
            if (order.launcherDesign?.parts != null)
                for (int i = 0; i < order.launcherDesign.parts.Count; i++)
                    if (order.launcherDesign.parts[i] != null && !order.launcherDesign.parts[i].cancelled) partCount++;
            CraftDesign? mapDesign = order.design != null && order.design.hull != null && order.design.hull.hasMap
                ? order.design : (order.launcherDesign != null && order.launcherDesign.hull != null && order.launcherDesign.hull.hasMap
                    ? order.launcherDesign : null);
            var kit = new GroundCraftKit
            {
                kitId = state.nextKitId++,
                orderId = order.orderId,
                groupId = order.groupId,
                role = role,
                kind = order.designKind,
                designId = order.designId,
                designName = order.designName,
                label = order.designName ?? "",
                hasMap = mapDesign != null,
                mapWidth = mapDesign?.hull?.mapWidth ?? 0,
                mapHeight = mapDesign?.hull?.mapHeight ?? 0,
                partCount = partCount,
                state = kitState,
                lastFacilityId = facility.facilityId,
                lastCellX = facility.cellX,
                lastCellZ = facility.cellZ,
                mapId = facility.mapId,
                sourceOrderId = order.orderId,
                recoveredStageId = order.recoveredStageId,
                reuseApplied = order.reuseApplied,
                reuseWorkSaved = order.reuseWorkSaved,
                reuseReusedPartCount = order.reuseReusedPartCount,
                reuseMissingPartCount = order.reuseMissingPartCount,
                reuseSummary = order.reuseSummary ?? ""
            };
            state.kits.Add(kit);
            return kit;
        }

        private static GroundTransportState CreateTransport(GroundFlowState state, GroundCraftOrder order,
            GroundCraftKit kit, int mapId, int fromFacilityId, int toFacilityId,
            GroundTransportDestination destination, GroundTransportPlan plan)
        {
            var tr = new GroundTransportState
            {
                transportId = state.nextTransportId++,
                orderId = order.orderId,
                kitId = kit.kitId,
                groupId = order.groupId,
                role = order.role,
                label = kit.label,
                mapId = mapId,
                fromFacilityId = fromFacilityId,
                toFacilityId = toFacilityId,
                destination = destination,
                plan = plan,
                parked = false,
                active = true
            };
            state.transports.Add(tr);
            return tr;
        }

        // ── S04 可见实物：停放实体（等待转运 / 总装完成待运 / 待发射）────────────
        // 复用既有 GroundTransportState + parked 机制：单一格 plan，运行时由 GroundCraftService 映成
        // 同一种 PF_GroundTransportUnit（原版 Thing）停留不动；读档后按 transportId/orderId/kitId 重关联。
        // 不新增第二套表面视觉系统。

        private static GroundTransportState? EnsureParkedTransport(GroundFlowState state, GroundCraftOrder order,
            GroundCraftKit? kit, int mapId, int facilityId, int cellX, int cellZ, GroundTransportDestination destination)
        {
            if (state == null || order == null) return null;
            GroundTransportState? existing = FindParkedTransport(state, order.orderId);
            if (existing != null)
            {
                if (kit != null) existing.kitId = kit.kitId;
                existing.mapId = mapId;
                existing.fromFacilityId = facilityId;
                existing.toFacilityId = facilityId;
                existing.destination = destination;
                existing.plan = GroundTransportPlan.FromCells(new[] { new GroundCell(cellX, cellZ) }, 1);
                existing.parked = true;
                existing.active = false;
                existing.label = kit?.label ?? existing.label;
                order.parkedTransportId = existing.transportId;
                return existing;
            }
            var tr = new GroundTransportState
            {
                transportId = state.nextTransportId++,
                orderId = order.orderId,
                kitId = kit?.kitId ?? order.kitId,
                groupId = order.groupId,
                role = kit != null ? kit.role : order.role,
                label = kit?.label ?? order.designName ?? "",
                mapId = mapId,
                fromFacilityId = facilityId,
                toFacilityId = facilityId,
                destination = destination,
                plan = GroundTransportPlan.FromCells(new[] { new GroundCell(cellX, cellZ) }, 1),
                parked = true,
                active = false
            };
            state.transports.Add(tr);
            order.parkedTransportId = tr.transportId;
            return tr;
        }

        private static void RemoveParkedTransportsForOrder(GroundFlowState state, GroundCraftOrder order)
        {
            if (state == null || order == null) return;
            for (int i = state.transports.Count - 1; i >= 0; i--)
            {
                GroundTransportState? tr = state.transports[i];
                if (tr != null && tr.orderId == order.orderId && tr.parked) state.transports.RemoveAt(i);
            }
            if (order.parkedTransportId >= 0 && state.FindTransport(order.parkedTransportId) == null)
                order.parkedTransportId = -1;
        }

        private static GroundTransportPlan BuildPlan(IGroundFlowHost host, int fromMap, int toMap,
            int fromX, int fromZ, int toX, int toZ, int mapWidth, int mapHeight, int ticksPerCell)
        {
            if (fromMap >= 0 && toMap >= 0 && fromMap != toMap)
                return new GroundTransportPlan { pathFound = false, failureReason = $"设施不在同一地图（{fromMap} → {toMap}）" };
            int mapId = fromMap >= 0 ? fromMap : toMap;
            return GroundTransportPlan.Build(fromX, fromZ, toX, toZ, mapWidth, mapHeight,
                (x, z) => host.IsCellWalkable(mapId, x, z), ticksPerCell);
        }

        // ── 暂停 / 取消 / 重试（幂等）─────────────────────────────────────

        public static bool PauseOrder(GroundFlowState state, int orderId, out string reason)
        {
            reason = "";
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null) { reason = "订单不存在。"; return false; }
            if (order.paused) { reason = "订单已处于暂停状态。"; return false; }
            if (order.IsMergedSource) { reason = "已并入整箭的订单不能单独暂停。"; return false; }
            if (order.IsTerminal || order.stage == GroundOrderStage.LaunchTriggered)
            {
                reason = $"当前阶段（{GroundCraftWork.StageText(order.stage)}）不能暂停。";
                return false;
            }
            order.paused = true;
            Emit(null, GroundFlowEventKind.OrderPaused, order.orderId, order.kitId, -1, $"订单 #{order.orderId}：已暂停");
            return true;
        }

        public static bool ResumeOrder(GroundFlowState state, int orderId, out string reason)
        {
            reason = "";
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null) { reason = "订单不存在。"; return false; }
            if (!order.paused) { reason = "订单未在暂停状态。"; return false; }
            order.paused = false;
            Emit(null, GroundFlowEventKind.OrderResumed, order.orderId, order.kitId, -1, $"订单 #{order.orderId}：继续");
            return true;
        }

        public static bool CancelOrder(GroundFlowState state, IGroundFlowHost host, int orderId, out string reason)
        {
            reason = "";
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null) { reason = "订单不存在。"; return false; }
            if (order.stage == GroundOrderStage.Cancelled) { reason = "订单已取消。"; return false; }
            if (order.stage == GroundOrderStage.OrbitAchieved) { reason = "订单已完成（已入轨），不能取消。"; return false; }
            if (order.IsMergedSource) { reason = "该订单已并入整箭；请取消整箭订单。"; return false; }

            GroundCraftKit? kit = state.FindKit(order.kitId);
            GroundTransportState? parked = null;
            for (int i = state.transports.Count - 1; i >= 0; i--)
            {
                GroundTransportState? tr = state.transports[i];
                if (tr == null || tr.orderId != order.orderId) continue;
                if (tr.parked)
                {
                    // 只有发射台上停靠待发射的整箭在取消后仍保留可见实体；其余停放（待转运/总装待运）随取消移除，
                    // 失败/取消不伪装成"仍可转运"，重试时重新生成。
                    if (order.IsStack && order.stage == GroundOrderStage.AtLaunchPad) { parked = tr; continue; }
                    state.transports.RemoveAt(i);
                    continue;
                }
                if (kit != null)
                {
                    if (tr.destination == GroundTransportDestination.FinalAssembly && kit.state == GroundKitState.InTransitToAssembly)
                        kit.state = GroundKitState.Ready;
                    else if (tr.destination == GroundTransportDestination.LaunchPad && kit.state == GroundKitState.InTransitToLaunchPad)
                        kit.state = GroundKitState.AssembledStack;
                }
                state.transports.RemoveAt(i);
            }
            if (parked != null)
            {
                // 发射台上的整箭保持可见（停在那里），重试可直接回到待发射。
                order.parkedTransportId = parked.transportId;
                if (kit != null) kit.state = GroundKitState.AtLaunchPad;
            }
            else
            {
                order.transportId = -1;
                order.parkedTransportId = -1;
                if (kit != null && order.IsStack && kit.state == GroundKitState.AtLaunchPad)
                    kit.state = GroundKitState.AssembledStack;
            }
            order.paused = false;
            order.waitingReason = "";
            order.assemblyRequested = false;
            order.failureReason = "";
            order.failureTarget = "";
            SetStage(state, host, order, GroundOrderStage.Cancelled, $"订单 #{order.orderId}：已取消（kit/设计保留）");
            Emit(host, GroundFlowEventKind.OrderCancelled, order.orderId, order.kitId, -1, $"订单 #{order.orderId}：已取消");
            return true;
        }

        public static bool RetryOrder(GroundFlowState state, IGroundFlowHost host, int orderId, out string reason)
        {
            reason = "";
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null) { reason = "订单不存在。"; return false; }
            if (order.IsMergedSource) { reason = "该订单已并入整箭，不能单独重试。"; return false; }
            if (order.stage != GroundOrderStage.Failed && order.stage != GroundOrderStage.Cancelled)
            {
                reason = "只有失败或已取消的订单可以重试。";
                return false;
            }
            GroundCraftKit? kit = state.FindKit(order.kitId);
            if (order.IsStack)
            {
                if (kit == null) { reason = $"整箭 kit #{order.kitId} 丢失，无法重试。"; return false; }
                if (kit.state == GroundKitState.Launched || kit.state == GroundKitState.Lost)
                {
                    reason = "整箭已离开发射台（发射后未入轨/已失联），无法原地重试；订单与设计已保留。";
                    return false;
                }
                GroundFacilityInfo? pad = ResolveFacility(host, order.launchPadFacilityId, GroundFacilityRole.LaunchPad);
                GroundTransportState? parked = FindParkedTransport(state, order.orderId);
                if (kit.state == GroundKitState.AtLaunchPad && pad != null && parked != null)
                {
                    order.transportId = -1;
                    order.parkedTransportId = parked.transportId;
                    order.waitingReason = "";
                    order.failureReason = "";
                    order.failureTarget = "";
                    order.paused = false;
                    SetStage(state, host, order, GroundOrderStage.AtLaunchPad, $"订单 #{order.orderId}：重试恢复为待发射。");
                    Emit(host, GroundFlowEventKind.OrderRetried, order.orderId, order.kitId, -1, $"订单 #{order.orderId}：已重试（恢复待发射）");
                    return true;
                }
                RemoveTransportsForOrder(state, order);
                order.transportId = -1;
                order.parkedTransportId = -1;
                kit.state = GroundKitState.AssembledStack;
                if (pad == null) order.launchPadFacilityId = -1;
                order.waitingReason = "";
                order.failureReason = "";
                order.failureTarget = "";
                order.paused = false;
                EnsureParkedTransport(state, order, kit, kit.mapId, kit.lastFacilityId, kit.lastCellX, kit.lastCellZ,
                    GroundTransportDestination.LaunchPad);
                SetStage(state, host, order, GroundOrderStage.AssemblyComplete, $"订单 #{order.orderId}：重试，重新发往发射台。");
                Emit(host, GroundFlowEventKind.OrderRetried, order.orderId, order.kitId, -1, $"订单 #{order.orderId}：已重试（重新转运到发射台）");
                return true;
            }

            // 分体/单件订单重试：保留设计快照、kit 位置与已投入工时，不重复造 kit。
            order.paused = false;
            order.assemblyRequested = false;
            order.waitingReason = "";
            order.failureReason = "";
            order.failureTarget = "";
            if (kit == null)
            {
                if (order.kitId >= 0) { order.kitId = -1; order.workDone = 0f; }
                SetStage(state, host, order, order.workDone > 0f ? GroundOrderStage.Manufacturing : GroundOrderStage.Design,
                    $"订单 #{order.orderId}：重试，继续制造。");
                Emit(host, GroundFlowEventKind.OrderRetried, order.orderId, order.kitId, -1, $"订单 #{order.orderId}：已重试（继续制造）");
                return true;
            }
            if (kit.state == GroundKitState.ConsumedInStack) { reason = "该 kit 已并入整箭，不能单独重试。"; return false; }
            if (kit.state == GroundKitState.AtAssembly)
            {
                GroundFacilityInfo? assembly = ResolveFacility(host, order.assemblyFacilityId, GroundFacilityRole.FinalAssembly);
                if (assembly != null)
                {
                    EnsureParkedTransport(state, order, kit, kit.mapId, assembly.facilityId, kit.lastCellX, kit.lastCellZ,
                        GroundTransportDestination.FinalAssembly);
                    SetStage(state, host, order, GroundOrderStage.AtAssembly, $"订单 #{order.orderId}：重试，回到总装等待。");
                    Emit(host, GroundFlowEventKind.OrderRetried, order.orderId, order.kitId, -1, $"订单 #{order.orderId}：已重试（继续总装）");
                    return true;
                }
                kit.state = GroundKitState.Ready;
                order.assemblyFacilityId = -1;
            }
            RemoveTransportsForOrder(state, order);
            order.transportId = -1;
            order.parkedTransportId = -1;
            if (kit.state != GroundKitState.Ready) kit.state = GroundKitState.Ready;
            EnsureParkedTransport(state, order, kit, kit.mapId, kit.lastFacilityId, kit.lastCellX, kit.lastCellZ,
                GroundTransportDestination.FinalAssembly);
            SetStage(state, host, order, GroundOrderStage.AwaitingTransport, $"订单 #{order.orderId}：重试，重新安排转运。");
            Emit(host, GroundFlowEventKind.OrderRetried, order.orderId, order.kitId, -1, $"订单 #{order.orderId}：已重试（重新转运）");
            return true;
        }

        private static GroundTransportState? FindParkedTransport(GroundFlowState state, int orderId)
        {
            for (int i = 0; i < state.transports.Count; i++)
            {
                GroundTransportState? tr = state.transports[i];
                if (tr != null && tr.orderId == orderId && tr.parked) return tr;
            }
            return null;
        }

        private static void RemoveTransportsForOrder(GroundFlowState state, GroundCraftOrder order)
        {
            for (int i = state.transports.Count - 1; i >= 0; i--)
            {
                GroundTransportState? tr = state.transports[i];
                if (tr != null && tr.orderId == order.orderId) state.transports.RemoveAt(i);
            }
            order.transportId = -1;
            order.parkedTransportId = -1;
        }

        // ── 发射结果记录（三态分离）───────────────────────────────────────

        /// <summary>记录一次成功的 LaunchService 触发。重复调用幂等（已触发/已入轨直接返回旧结果，不重复建结果）。</summary>
        public static GroundLaunchResult? RecordLaunchTriggered(GroundFlowState state, IGroundFlowHost host,
            int orderId, int entityId, int groupId, string notes = "")
        {
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null || !order.IsStack) return null;
            if (order.stage == GroundOrderStage.LaunchTriggered || order.stage == GroundOrderStage.OrbitAchieved)
                return state.FindResult(order.launchResultId);
            if (order.stage != GroundOrderStage.AtLaunchPad) return null;
            GroundCraftKit? kit = state.FindKit(order.kitId);
            GroundLaunchResult result = NewLaunchResult(state, order);
            result.trigger = GroundLaunchTriggerState.Triggered;
            result.entityId = entityId;
            result.groupId = groupId;
            result.orbit = GroundOrbitState.Pending;
            result.launchTick = state.currentTick;
            result.notes = notes ?? "";
            result.mapCarriedToOrbit = false;
            result.cabinBoxSpawned = false;
            result.designHasMap = kit != null && kit.hasMap;
            result.mapNote = result.designHasMap
                ? "设计带内部 Map；既有 LaunchService 固定 includeCabin:false 并强制 CabinType=None：内部 Map/舱盒未随本次发射进入轨道，地图引用仅保留在设计/订单/kit 快照。"
                : "无图设计：既有 LaunchService 固定 includeCabin:false 且不生成舱盒/内部 Map。";
            order.launchResultId = result.resultId;
            order.failureReason = "";
            order.failureTarget = "";
            order.waitingReason = "";
            RemoveTransportsForOrder(state, order);
            if (kit != null) kit.state = GroundKitState.Launched;
            SetStage(state, host, order, GroundOrderStage.LaunchTriggered,
                $"订单 #{order.orderId}：发射已触发（entity={entityId}, group={groupId}），入轨未验证");
            Emit(host, GroundFlowEventKind.LaunchResultUpdated, order.orderId, order.kitId, -1,
                $"订单 #{order.orderId}：LaunchTriggered（entity={entityId}, group={groupId}）；OrbitAchieved=Pending，PayloadOperating=Unknown");
            return result;
        }

        /// <summary>记录发射被拒（LaunchService 返回 null / 适配 blocker）。订单留在待发射，可修正后重试。返回新结果。</summary>
        public static GroundLaunchResult? RecordLaunchRejected(GroundFlowState state, IGroundFlowHost host,
            int orderId, string reason, GroundRocketPlan? plan = null)
        {
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null || !order.IsStack) return null;
            if (order.stage != GroundOrderStage.AtLaunchPad && order.stage != GroundOrderStage.Failed) return null;
            GroundLaunchResult result = NewLaunchResult(state, order);
            result.trigger = GroundLaunchTriggerState.Rejected;
            result.triggerReason = reason ?? "发射被拒绝。";
            result.orbit = GroundOrbitState.Unknown;
            result.payloadOperating = GroundPayloadOperatingState.Unknown;
            result.launchTick = state.currentTick;
            result.designHasMap = plan?.hasMap ?? (state.FindKit(order.kitId)?.hasMap ?? false);
            result.mapNote = "发射未触发：未产生轨道实体。";
            order.launchResultId = result.resultId;
            order.failureReason = result.triggerReason;
            order.failureTarget = "launch";
            Emit(host, GroundFlowEventKind.LaunchResultUpdated, order.orderId, order.kitId, -1,
                $"订单 #{order.orderId}：LaunchTriggered=Rejected（{result.triggerReason}）");
            return result;
        }

        /// <summary>写入实际实体/群状态证据；只有真正处于圆轨才转 OrbitAchieved，群/实体消失则 Failed。</summary>
        public static bool RecordOrbitEvidence(GroundFlowState state, IGroundFlowHost host, int orderId,
            GroundOrbitEvidence evidence)
        {
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null || evidence == null) return false;
            GroundLaunchResult? result = state.FindResult(order.launchResultId);
            if (result == null || result.trigger != GroundLaunchTriggerState.Triggered) return false;
            // 只有仍在 LaunchTriggered 的订单接受入轨证据；已判失联/已入轨的不再被后续证据翻案。
            if (order.stage != GroundOrderStage.LaunchTriggered) return false;
            bool changed = GroundLaunchResultEvaluator.ApplyOrbitEvidence(result, evidence, state.currentTick);
            if (result.orbit == GroundOrbitState.Achieved && order.stage != GroundOrderStage.OrbitAchieved)
            {
                order.failureReason = "";
                order.failureTarget = "";
                SetStage(state, host, order, GroundOrderStage.OrbitAchieved,
                    $"订单 #{order.orderId}：已入轨（实际实体/群处于圆轨，entity={result.entityId}, group={result.groupId}）");
                Emit(host, GroundFlowEventKind.LaunchResultUpdated, order.orderId, order.kitId, -1,
                    $"订单 #{order.orderId}：OrbitAchieved（entity={result.entityId}, group={result.groupId}）");
                return true;
            }
            if (result.orbit == GroundOrbitState.Failed && order.stage != GroundOrderStage.Failed)
            {
                GroundCraftKit? kit = state.FindKit(order.kitId);
                if (kit != null) kit.state = GroundKitState.Lost;
                order.failureReason = $"入轨未达成：{evidence.Describe()}";
                order.failureTarget = $"orbit:group:{result.groupId}";
                SetStage(state, host, order, GroundOrderStage.Failed,
                    $"订单 #{order.orderId}：入轨失败（实体/群已消失或落地）");
                Emit(host, GroundFlowEventKind.OrderFailed, order.orderId, order.kitId, -1,
                    $"订单 #{order.orderId}：{order.failureReason}");
                return true;
            }
            if (changed)
            {
                // 仍为 Pending：只更新证据，不改变订单阶段（不把 BeginCircularize 日志当日志入轨）。
                Emit(host, GroundFlowEventKind.LaunchResultUpdated, order.orderId, order.kitId, -1,
                    $"订单 #{order.orderId}：OrbitAchieved=未达成（{result.orbitEvidence}）");
            }
            return changed;
        }

        /// <summary>载荷工作状态钩子：默认 Unknown；只有收到明确报告/核实才更新，不谎报。</summary>
        public static bool ReportPayloadOperating(GroundFlowState state, int orderId,
            GroundPayloadOperatingState payloadState, string evidence = "")
        {
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null) return false;
            GroundLaunchResult? result = state.FindResult(order.launchResultId);
            if (result == null || result.trigger != GroundLaunchTriggerState.Triggered) return false;
            result.payloadOperating = payloadState;
            result.payloadEvidence = evidence ?? "";
            return true;
        }

        private static GroundLaunchResult NewLaunchResult(GroundFlowState state, GroundCraftOrder order)
        {
            var result = new GroundLaunchResult
            {
                resultId = state.nextResultId++,
                orderId = order.orderId,
                launchPadFacilityId = order.launchPadFacilityId,
                orbit = GroundOrbitState.Unknown,
                payloadOperating = GroundPayloadOperatingState.Unknown
            };
            state.launchResults.Add(result);
            return result;
        }

        // ── 小工具 ────────────────────────────────────────────────────────

        private static void SetStage(GroundFlowState state, IGroundFlowHost? host, GroundCraftOrder order,
            GroundOrderStage stage, string message)
        {
            if (order.stage == stage) return;
            GroundOrderStage from = order.stage;
            order.stage = stage;
            order.stageChangedTick = state.currentTick;
            if (stage != GroundOrderStage.Failed && stage != GroundOrderStage.Cancelled) order.waitingReason = "";
            Emit(host, GroundFlowEventKind.OrderStageChanged, order.orderId, order.kitId, order.transportId,
                message ?? $"订单 #{order.orderId}：{GroundCraftWork.StageText(from)} → {GroundCraftWork.StageText(stage)}");
        }

        private static void FailOrder(GroundFlowState state, IGroundFlowHost? host, GroundCraftOrder order,
            string reason, string target)
        {
            order.failureReason = reason ?? "未知失败。";
            order.failureTarget = target ?? "";
            order.waitingReason = "";
            order.transportId = -1;
            RemoveTransportsForOrder(state, order);
            SetStage(state, host, order, GroundOrderStage.Failed, null);
            Emit(host, GroundFlowEventKind.OrderFailed, order.orderId, order.kitId, -1,
                $"订单 #{order.orderId} 失败：{order.failureReason}（{order.failureTarget}）");
        }

        /// <summary>
        /// 供运行时服务（如整级复用的回收级实体丢失/被消耗）按订单 id 明确失败订单；终态订单不重复失败。
        /// 与内部 FailOrder 同名重载：订单对象 vs 订单 id。
        /// </summary>
        public static bool FailOrder(GroundFlowState state, IGroundFlowHost? host, int orderId, string reason, string target)
        {
            GroundCraftOrder? order = state?.FindOrder(orderId);
            if (state == null || order == null) return false;
            if (order.IsTerminal || order.stage == GroundOrderStage.LaunchTriggered) return false;
            FailOrder(state, host, order, reason, target);
            return true;
        }

        private static void Emit(IGroundFlowHost? host, GroundFlowEventKind kind, int orderId, int kitId,
            int transportId, string message)
        {
            host?.OnEvent(new GroundFlowEvent
            {
                kind = kind, orderId = orderId, kitId = kitId, transportId = transportId, message = message ?? ""
            });
        }

        private static string GroundKitCellText(GroundCraftKit? kit)
            => kit == null ? "未知" : $"({kit.lastCellX},{kit.lastCellZ}) map={kit.mapId}";
    }
}
