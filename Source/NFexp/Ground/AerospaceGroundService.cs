using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Content;
using NFexp.Launch;
using NFexp.Payload;
using NFexp.Research;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Ground
{
    /// <summary>地面临时订单阶段（不是 PFL 的订单对象；由 NFexp 自己持久化）。</summary>
    public enum GroundOrderPhase
    {
        Ordered = 0,
        Building = 1,
        Built = 2,
        Countdown = 3,
        Launched = 4,
        Failed = 5,
        Cancelled = 6
        ,
        /// <summary>独立成品已交付到待装位（建造单终结态；实物仍在成品/船籍记录中）。</summary>
        ProductReady = 7
    }

    /// <summary>地面订单意图：旧发射任务 / 制造独立成品 / 运送已完成成品。</summary>
    public enum GroundOrderIntent
    {
        Launch = 0,
        BuildCraft = 1,
        TransportCraft = 2
    }

    /// <summary>一次地面整箭订单：设计副本在工位（PFL assembler）里；这里保存关联身份与可追溯状态。</summary>
    public sealed partial class GroundOrderRecord : IExposable
    {
        public int orderId = -1;
        public int mapId = -1;
        public int padThingId = -1;
        public int centerThingId = -1;
        public int craftId = -1;
        public int launchId = -1;
        public string designId = "";
        public string designName = "";
        public string missionKind = FirstFlightPreset.MissionOrbital;
        public GroundOrderPhase phase = GroundOrderPhase.Ordered;
        public bool autoFuel = true;
        public int countdownTicksLeft;
        public int countdownTicksTotal;
        public int operatorPawnId = -1;
        public int assignedPawnId = -1;
        public int consoleThingId = -1;
        public int waitingForOperatorTicks;
        public double createdTick;
        public double launchedTick = -1;
        public string lastReason = "";
        /// <summary>T1 三种意图；旧存档缺省 = Launch，保持既有科学/试验流程。</summary>
        public GroundOrderIntent intent = GroundOrderIntent.Launch;
        /// <summary>BuildCraft 完工并交付后的独立成品 craftId（&lt;0 = 尚未交付）。</summary>
        public int productCraftId = -1;
        /// <summary>TransportCraft 绑定/预留的已完成核心舱 craftId（&lt;0 = 未绑定）。</summary>
        public int payloadCraftId = -1;
        /// <summary>BuildCraft 的固定模块 DefName。</summary>
        public string productModuleDefName = "";
        /// <summary>BuildCraft 的稳定完工键（与 PFL 工位 ProductBuildKey 对齐，用于幂等对账）。</summary>
        public string productBuildKey = "";
        /// <summary>T3：分离后自动部署（默认关闭）；地图尺寸/名称由地面任务页预设。</summary>
        public bool autoDeploy;
        public int deployMapWidth = 60;
        public int deployMapHeight = 60;
        public string deployName = "";

        public bool CanTransfer => phase == GroundOrderPhase.Built;
        public bool Reserves(int pawnId, int exceptOrderId) => pawnId >= 0 && orderId != exceptOrderId &&
            phase == GroundOrderPhase.Countdown && operatorPawnId == pawnId;
        public bool IsTerminal => phase == GroundOrderPhase.Launched || phase == GroundOrderPhase.Failed || phase == GroundOrderPhase.Cancelled || phase == GroundOrderPhase.ProductReady;

        public void ExposeData()
        {
            Scribe_Values.Look(ref orderId, "nfOrderId", -1);
            Scribe_Values.Look(ref mapId, "nfOrderMapId", -1);
            Scribe_Values.Look(ref padThingId, "nfOrderPadThingId", -1);
            Scribe_Values.Look(ref centerThingId, "nfOrderCenterThingId", -1);
            Scribe_Values.Look(ref craftId, "nfOrderCraftId", -1);
            Scribe_Values.Look(ref launchId, "nfOrderLaunchId", -1);
            Scribe_Values.Look(ref designId, "nfOrderDesignId", "");
            Scribe_Values.Look(ref designName, "nfOrderDesignName", "");
            Scribe_Values.Look(ref missionKind, "nfOrderMissionKind", FirstFlightPreset.MissionOrbital);
            Scribe_Values.Look(ref phase, "nfOrderPhase", GroundOrderPhase.Ordered);
            Scribe_Deep.Look(ref service, "nfGroundCrew");
            service ??= new GroundServicePlan();
            Scribe_Values.Look(ref autoFuel, "nfOrderAutoFuel", true);
            Scribe_Values.Look(ref countdownTicksLeft, "nfOrderCountdownLeft", 0);
            Scribe_Values.Look(ref countdownTicksTotal, "nfOrderCountdownTotal", 0);
            Scribe_Values.Look(ref operatorPawnId, "nfOrderOperatorPawnId", -1);
            Scribe_Values.Look(ref assignedPawnId, "nfAssignedPawnId", -1);
            Scribe_Values.Look(ref consoleThingId, "nfOrderConsoleThingId", -1);
            Scribe_Values.Look(ref waitingForOperatorTicks, "nfOrderWaitingOperatorTicks", 0);
            Scribe_Values.Look(ref createdTick, "nfOrderCreatedTick", 0.0);
            Scribe_Values.Look(ref launchedTick, "nfOrderLaunchedTick", -1.0);
            Scribe_Values.Look(ref lastReason, "nfOrderLastReason", "");
            Scribe_Values.Look(ref intent, "nfOrderIntent", GroundOrderIntent.Launch);
            Scribe_Values.Look(ref productCraftId, "nfOrderProductCraftId", -1);
            Scribe_Values.Look(ref payloadCraftId, "nfOrderPayloadCraftId", -1);
            Scribe_Values.Look(ref productModuleDefName, "nfOrderProductModuleDef", "");
            Scribe_Values.Look(ref productBuildKey, "nfOrderProductBuildKey", "");
            Scribe_Values.Look(ref autoDeploy, "nfOrderAutoDeploy", false);
            Scribe_Values.Look(ref deployMapWidth, "nfOrderDeployMapWidth", 60);
            Scribe_Values.Look(ref deployMapHeight, "nfOrderDeployMapHeight", 60);
            Scribe_Values.Look(ref deployName, "nfOrderDeployName", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                designId ??= "";
                designName ??= "";
                missionKind ??= FirstFlightPreset.MissionOrbital;
                lastReason ??= "";
                productModuleDefName ??= "";
                productBuildKey ??= "";
                deployName ??= "";
            }
        }
    }

    /// <summary>一次真实发射的飞行记录与结算状态（稳定 launchId 是重放键来源；不随日志轮换清除）。</summary>
    public sealed class LaunchRecord : IExposable
    {
        public int launchId = -1;
        public int orderId = -1;
        public int craftId = -1;
        /// <summary>运送任务绑定的独立成品 craftId（T2；其他任务 -1）。</summary>
        public int payloadCraftId = -1;
        /// <summary>运送任务的挂载关系 ID（T2；其他任务 -1）。</summary>
        public int mountId = -1;
        public int missionId = -1;
        public int groupId = -1;
        public int entityId = -1;
        public int mapId = -1;
        public string missionKind = FirstFlightPreset.MissionOrbital;
        public string designId = "";
        public int targetBodyId = -1;
        public double targetRadiusMeters;
        public double targetAltitudeMeters;
        public float fuelKgAtLiftoff;
        public double dryMassKg;
        public double payloadMassKg;
        public double twrAtLiftoff;
        public bool payloadTransferOk;
        public List<string> payloadDefNames = new();
        public List<int> payloadThingIds = new();
        // 只登记地勤实际放回地图的原物。旧档没有这份证据时只展示起飞清单。
        public List<int> recoveredThingIds = new();

        public void RecordRecovered(int id)
        {
            if (HomeConfirmed && OwnsManifest && payloadThingIds.Contains(id) && !recoveredThingIds.Contains(id))
                recoveredThingIds.Add(id);
        }

        public bool PayloadRecovered(int index) => HomeConfirmed && OwnsManifest && index >= 0 &&
            index < payloadThingIds.Count && recoveredThingIds.Contains(payloadThingIds[index]);
        public double launchedTick;
        public double endedTick = -1;
        /// <summary>in-flight / succeeded / failed / blocked-no-source</summary>
        public string status = "in-flight";
        public bool settled;
        public bool orbitConfirmed;
        public bool cargoConfirmed;
        public bool safeReturn;
        public int homeTileId = -1;
        public int contactTileId = -1;
        public bool missedHome;
        public bool HomeConfirmed => safeReturn && !missedHome && homeTileId >= 0 && contactTileId == homeTileId;
        public double crashSpeedMps = -1;
        public bool LandedTooFast => crashSpeedMps >= 0 && !PioneerFramework.SpaceConstants.IsSafeLandingSpeed(crashSpeedMps);
        public bool approachNotified;
        public bool ReservesReturnPad => !settled && missionKind is
            FirstFlightPreset.MissionSounding or FirstFlightPreset.MissionReentry or FirstFlightPreset.MissionShuttle;
        [Unsaved] public ReturningRocket? returnVehicle;
        [Unsaved] public double homeExtentSquared;
        [Unsaved] public int nextApproachCheck;
        public bool ceilingConfirmed;
        public double dataGain;
        public double finalCheckStarted = -1;
        public bool OwnsManifest => payloadTransferOk && payloadThingIds is { Count: > 0 };

        // 部分回收时已经放回地图的件不再出现在清单里。
        public bool MatchesManifest(IEnumerable<int> ids)
        {
            if (!OwnsManifest) return false;
            bool any = false;
            foreach (int id in ids)
            {
                if (!payloadThingIds.Contains(id)) return false;
                any = true;
            }
            return any;
        }

        public bool MatchesManifest(CompPayloadManifest? manifest) =>
            manifest?.Status == PayloadManifestStatus.InFlight &&
            MatchesManifest(manifest.Items.Select(item => item.thingIDNumber));
        public bool orbitSuccess;
        /// <summary>运送任务：核心舱已按挂载关系成功分离（T2）。</summary>
        public bool coreSeparated;
        public int separatedGroupId = -1;
        public int separatedEntityId = -1;
        /// <summary>T3：自动部署只尝试一次；结果作为独立分项记录，不覆盖已成功的入轨/分离。</summary>
        public bool autoDeployAttempted;
        public bool autoSeparationAttempted;
        public int deployMapId = -1;
        public string deployStatus = "";
        public string deployReason = "";
        public string settleSummary = "";
        public string failureReason = "";
        public string sourceNote = "";

        public bool IsOrbital => string.Equals(missionKind, FirstFlightPreset.MissionOrbital, StringComparison.Ordinal);

        public void ExposeData()
        {
            Scribe_Values.Look(ref launchId, "nfLaunchId", -1);
            Scribe_Values.Look(ref orderId, "nfLaunchOrderId", -1);
            Scribe_Values.Look(ref craftId, "nfLaunchCraftId", -1);
            Scribe_Values.Look(ref payloadCraftId, "nfLaunchPayloadCraftId", -1);
            Scribe_Values.Look(ref mountId, "nfLaunchMountId", -1);
            Scribe_Values.Look(ref missionId, "nfLaunchMissionId", -1);
            Scribe_Values.Look(ref groupId, "nfLaunchGroupId", -1);
            Scribe_Values.Look(ref entityId, "nfLaunchEntityId", -1);
            Scribe_Values.Look(ref mapId, "nfLaunchMapId", -1);
            Scribe_Values.Look(ref missionKind, "nfLaunchMissionKind", FirstFlightPreset.MissionOrbital);
            Scribe_Values.Look(ref designId, "nfLaunchDesignId", "");
            Scribe_Values.Look(ref targetBodyId, "nfLaunchTargetBodyId", -1);
            Scribe_Values.Look(ref targetRadiusMeters, "nfLaunchTargetRadius", 0.0);
            Scribe_Values.Look(ref targetAltitudeMeters, "nfLaunchTargetAltitude", 0.0);
            Scribe_Values.Look(ref fuelKgAtLiftoff, "nfLaunchFuelKg", 0f);
            Scribe_Values.Look(ref dryMassKg, "nfLaunchDryMassKg", 0.0);
            Scribe_Values.Look(ref payloadMassKg, "nfLaunchPayloadMassKg", 0.0);
            Scribe_Values.Look(ref twrAtLiftoff, "nfLaunchTwr", 0.0);
            Scribe_Values.Look(ref payloadTransferOk, "nfLaunchPayloadTransferOk", false);
            Scribe_Collections.Look(ref payloadDefNames, "nfLaunchPayloadDefNames", LookMode.Value);
            Scribe_Collections.Look(ref payloadThingIds, "nfLaunchPayloadThingIds", LookMode.Value);
            Scribe_Collections.Look(ref recoveredThingIds, "nfRecoveredThingIds", LookMode.Value);
            Scribe_Values.Look(ref launchedTick, "nfLaunchStartedTick", 0.0);
            Scribe_Values.Look(ref endedTick, "nfLaunchEndedTick", -1.0);
            Scribe_Values.Look(ref status, "nfLaunchStatus", "in-flight");
            Scribe_Values.Look(ref settled, "nfLaunchSettled", false);
            Scribe_Values.Look(ref orbitConfirmed, "nfOrbitConfirmed", false);
            Scribe_Values.Look(ref cargoConfirmed, "nfCargoConfirmed", false);
            Scribe_Values.Look(ref homeTileId, "nfReturnHomeTile", -1);
            Scribe_Values.Look(ref contactTileId, "nfReturnContactTile", -1);
            Scribe_Values.Look(ref missedHome, "nfMissedHome", false);
            Scribe_Values.Look(ref safeReturn, "nfSafeReturn", false);
            Scribe_Values.Look(ref crashSpeedMps, "nfLaunchCrashSpeed", -1d);
            Scribe_Values.Look(ref approachNotified, "nfApproachNotified", false);
            Scribe_Values.Look(ref ceilingConfirmed, "nfCeilingConfirmed", false);
            Scribe_Values.Look(ref dataGain, "nfLaunchDataGain", 0d);
            Scribe_Values.Look(ref finalCheckStarted, "nfFinalCheckStarted", -1d);
            Scribe_Values.Look(ref orbitSuccess, "nfLaunchOrbitSuccess", false);
            Scribe_Values.Look(ref coreSeparated, "nfLaunchCoreSeparated", false);
            Scribe_Values.Look(ref separatedGroupId, "nfLaunchSeparatedGroupId", -1);
            Scribe_Values.Look(ref separatedEntityId, "nfLaunchSeparatedEntityId", -1);
            Scribe_Values.Look(ref autoDeployAttempted, "nfLaunchAutoDeployAttempted", false);
            Scribe_Values.Look(ref autoSeparationAttempted, "nfLaunchAutoSeparationAttempted", false);
            Scribe_Values.Look(ref deployMapId, "nfLaunchDeployMapId", -1);
            Scribe_Values.Look(ref deployStatus, "nfLaunchDeployStatus", "");
            Scribe_Values.Look(ref deployReason, "nfLaunchDeployReason", "");
            Scribe_Values.Look(ref settleSummary, "nfLaunchSettleSummary", "");
            Scribe_Values.Look(ref failureReason, "nfLaunchFailureReason", "");
            Scribe_Values.Look(ref sourceNote, "nfLaunchSourceNote", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                payloadDefNames ??= new List<string>();
                payloadThingIds ??= new List<int>();
            recoveredThingIds ??= new List<int>();
                missionKind ??= FirstFlightPreset.MissionOrbital;
                designId ??= "";
                status ??= "in-flight";
                settleSummary ??= "";
                failureReason ??= "";
                sourceNote ??= "";
                deployStatus ??= "";
                deployReason ??= "";
            }
        }
    }

    /// <summary>
    /// 地面总装/加注/发射记录服务（GameComponent，随存档持久化）：
    /// · 订单：装配中心/简易台下单 → PFL CompRocketAssembler 施工 → 完工实物 → 创建唯一 CraftRecord + 注册逐罐燃料；
    /// · 加注：范围储罐自动收货与按速率加注（FuelingBridge）；
    /// · 发射与观察：由 LaunchCoordinator 启动、FlightObserver 轮询真实入轨证据并唯一结算。
    /// </summary>
    public sealed partial class AerospaceGroundService : GameComponent
    {
        private const int SlowTickInterval = 30;
        private List<GroundOrderRecord> orders = new();
        private List<LaunchRecord> launches = new();
        public List<OrbitalServiceJob> orbitalJobs = new();
        private int nextOrderId = 1;
        private int nextLaunchId = 1;
        private int lastSlowTick = -1;

        /// <summary>调试/测试用：下一次发射强制拒绝原因（一次性；读档/取消/使用后清除）。</summary>
        public string forcedLaunchRejectReason = "";
        /// <summary>调试/测试用：下一次发射后强制把任务判为失败（一次性；用于“入轨前失败”的负例）。</summary>
        public bool forcedFlightFailure;
        public string forcedFlightFailureReason = "";

        public AerospaceGroundService(Game game) { }

        public static AerospaceGroundService? Instance => Current.Game?.GetComponent<AerospaceGroundService>();

        public static AerospaceGroundService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("AerospaceGroundService requires Current.Game.");
            AerospaceGroundService? service = game.GetComponent<AerospaceGroundService>();
            if (service == null) throw new InvalidOperationException("AerospaceGroundService is not registered on Current.Game (Game.FillComponents should instantiate it).");
            return service;
        }

        public IReadOnlyList<GroundOrderRecord> Orders => orders;
        public IReadOnlyList<LaunchRecord> Launches => launches;
        public int NextLaunchSerialPreview => nextLaunchId;

        /// <summary>分配稳定发射编号（持久化递增；作为重放键来源 launchId）。</summary>
        [ThreadStatic] internal static CompRocketAssembler? AuthorizedSite;

        public static int LastFlight(IReadOnlyList<GroundOrderRecord> records, int mapId, int padId)
        {
            for (int i = records.Count - 1; i >= 0; i--)
            {
                var order = records[i];
                if (order != null && order.phase == GroundOrderPhase.Launched && order.mapId == mapId && order.padThingId == padId)
                    return order.launchId;
            }
            return -1;
        }

        public int AllocateLaunchId() => nextLaunchId++;

        public GroundOrderRecord? GetOrder(int orderId)
        {
            if (orderId < 0) return null;
            for (int i = 0; i < orders.Count; i++)
                if (orders[i] != null && orders[i].orderId == orderId) return orders[i];
            return null;
        }

        public LaunchRecord? GetLaunch(int launchId)
        {
            if (launchId < 0) return null;
            for (int i = 0; i < launches.Count; i++)
                if (launches[i] != null && launches[i].launchId == launchId) return launches[i];
            return null;
        }

        public GroundOrderRecord? FindActiveOrderByPad(int mapId, int padThingId)
        {
            for (int i = orders.Count - 1; i >= 0; i--)
            {
                GroundOrderRecord o = orders[i];
                if (o == null || o.IsTerminal) continue;
                if (o.mapId == mapId && o.padThingId == padThingId) return o;
            }
            return null;
        }

        public LaunchRecord? FindLaunchByMission(int missionId)
        {
            for (int i = launches.Count - 1; i >= 0; i--)
                if (launches[i] != null && launches[i].missionId == missionId) return launches[i];
            return null;
        }

        public LaunchRecord? FindLaunchByGroup(int groupId)
        {
            for (int i = launches.Count - 1; i >= 0; i--)
                if (launches[i] != null && launches[i].groupId == groupId) return launches[i];
            return null;
        }

        public Map? MapOf(GroundOrderRecord order) => order != null && order.mapId >= 0 ? CraftRegistry.FindMap(order.mapId) : null;

        public CompLaunchPad? PadOf(GroundOrderRecord order)
        {
            Map? map = MapOf(order);
            if (map == null || order == null) return null;
            var thing = MapCompCache.FindThingById(map, order.padThingId);
            return thing?.Spawned == true && thing.Faction == Faction.OfPlayer ? thing.TryGetComp<CompLaunchPad>() : null;
        }

        public static int CurrentTick => Find.TickManager?.TicksGame ?? 0;

        /// <summary>
        /// 该设计开单/发射所需的研究（按实际装备推导，而不是按工位类型）：
        /// 含对接接口模块 → R5 通用卫星平台；再入/穿梭试验段 → R3 轨道运载；单件探空试验段 → R2 亚轨道；
        /// 其它（首飞等）→ R3。A5/A6/A9 均以实际载具能力为准；R5 对接试验不因放在轨道工位而只需 R3。
        /// </summary>
        public static string RequiredResearch(RocketDesignSpec? design)
        {
            if (design?.parts == null || design.parts.Count == 0) return AerospaceConstants.ResearchOrbitalLaunch;
            // T1：首站固定核心舱的制造许可放在近地轨道人居基础设施（不额外要求船坞研究）。
            if (StationPreset.MatchesCore(design)) return AerospaceConstants.ResearchLogisticsHabitation;
            if (FlightPreset.HasDock(design))
                return AerospaceConstants.ResearchSatellitePlatform;
            if (FirstFlightPreset.MatchesReentry(design) || FirstFlightPreset.MatchesShuttle(design))
                return AerospaceConstants.ResearchOrbitalLaunch;
            if (FirstFlightPreset.MatchesSoundingDesign(design))
                return AerospaceConstants.ResearchSuborbitalSounding;
            return AerospaceConstants.ResearchOrbitalLaunch;
        }

        /// <summary>

        /// 下单：校验研究/工位/空单 → 把设计副本写入工位 → 调 PFL StartBuild（原版蓝图/框架、材料与工时只算一次）。
        /// 失败时不留下订单。
        /// </summary>
        public GroundOrderRecord? PlaceOrder(Map? map, CompLaunchPad? pad, int centerThingId, RocketDesignSpec? design,
            string designId, string designName, string missionKind, out string reason)
        {
            reason = "";
            if (map == null || pad?.parent == null || pad.parent.Map != map) { reason = "地图或发射工位无效。"; return null; }
            if (design?.parts == null || design.parts.Count == 0) { reason = "设计为空；请先在装配中心载入首飞预设或编辑设计。"; return null; }
            if (pad.IsSimple != (missionKind == FirstFlightPreset.MissionSounding))
            {
                reason = pad.IsSimple ? "简易组装发射台只接受探空任务（R2）；轨道运载任务请使用运载火箭发射工位（R3）。" : "运载火箭发射工位用于轨道任务；探空请使用简易组装发射台。";
                return null;
            }
            // 2026-12-28：按设计识别 R3 再入/穿梭试验与 R5 对接试验预设（UI 仍可传 Orbital；订单保存真实 missionKind/designId）。
            if (FlightDesignCheck.Issue(design, pad.IsSimple) is { } issue)
            {
                reason = UI.FlightDesk.T(issue);
                return null;
            }
            if (missionKind == FirstFlightPreset.MissionReentry && !FirstFlightPreset.MatchesReentry(design)
                || missionKind == FirstFlightPreset.MissionShuttle && !FirstFlightPreset.MatchesShuttle(design))
            {
                reason = UI.FlightDesk.T("PartChanged");
                return null;
            }
            if (!pad.IsSimple && missionKind == FirstFlightPreset.MissionOrbital)
            {
                if (FirstFlightPreset.MatchesReentry(design))
                {
                    missionKind = FirstFlightPreset.MissionReentry;
                    designId = FirstFlightPreset.ReentryDesignId;
                    designName = UI.FlightDesk.T("Reentry");
                }
                else if (FirstFlightPreset.MatchesDockingTester(design))
                {
                    designId = FirstFlightPreset.DockingDesignId;
                    designName = UI.FlightDesk.T("DockTest");
                }
                else if (FirstFlightPreset.MatchesShuttle(design))
                {
                    missionKind = FirstFlightPreset.MissionShuttle;
                    designId = FirstFlightPreset.ShuttleDesignId;
                    designName = UI.FlightDesk.T("Shuttle");
                }
            }
            CompRocketAssembler? assembler = pad.Assembler;
            if (assembler == null) { reason = "发射工位缺少 PFL 组装器组件（CompRocketAssembler）。"; return null; }
            if (FindActiveOrderByPad(map.uniqueID, pad.parent.thingIDNumber) != null) { reason = "本工位已有进行中的订单；一台工位同时只接一单。"; return null; }
            if (pad.AwaitingFlight) { reason = NFexp.UI.FlightDesk.T("AwaitFlight"); return null; }
            if (!assembler.CanEditDesign) { reason = "工位当前状态不能开始新订单（施工中/已完工/倒计时）。"; return null; }
            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program == null) { reason = "缺少航天账本组件（AerospaceProgram）。"; return null; }
            string requiredResearch = RequiredResearch(design);
            if (!program.IsResearchOpen(requiredResearch))
            {
                ResearchProjectDef? rdef = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(requiredResearch);
                reason = UI.FlightDesk.T("ResearchLocked") + " · " + (rdef?.LabelCap.ToString() ?? UI.FlightDesk.T("Research"));
                return null;
            }
            // 工位保存下单时的设计副本（之后改中心模板不影响已开工订单）。
            var original = FirstFlightPreset.Clone(assembler.Design);
            var previous = AuthorizedSite;
            bool started = false;
            try
            {
                FirstFlightPreset.ApplyInto(assembler.Design, design);
                AuthorizedSite = assembler;
                started = assembler.StartBuild(out string buildReason);
                if (!started)
                {
                    reason = buildReason;
                    return null;
                }
            }
            finally
            {
                AuthorizedSite = previous;
                if (!started) FirstFlightPreset.ApplyInto(assembler.Design, original);
            }
            int orderId = nextOrderId++;
            var order = new GroundOrderRecord
            {
                orderId = orderId, mapId = map.uniqueID, padThingId = pad.parent.thingIDNumber, centerThingId = centerThingId,
                designId = designId ?? "", designName = designName ?? "", missionKind = missionKind,
                phase = GroundOrderPhase.Building, autoFuel = true, createdTick = CurrentTick, lastReason = "施工中"
            };
            orders.Add(order);
            pad.SetOrderId(orderId);
            // 同一工位二次下单：Empty 幂等；Loaded/InFlight 拒绝（保护已装载荷）；清理上次 Recovered/Lost，避免旧清单挡住下一次装载。
            pad.Manifest?.TryResetForNextFlight(out _);
            reason = $"订单 #{orderId} 已开工：{order.designName}（材料与工时按工位报价一次结算）。";
            return order;
        }

        public bool CancelOrder(int orderId, out string reason)
        {
            GroundOrderRecord? order = GetOrder(orderId);
            if (order == null) { reason = $"订单 #{orderId} 不存在。"; return false; }
            if (order.intent != GroundOrderIntent.Launch) return CancelStationOrder(order, out reason);
            if (order.phase == GroundOrderPhase.Countdown)
            {
                LaunchCoordinator.CancelCountdown(orderId, "取消订单");
                order.phase = GroundOrderPhase.Built;
                order.lastReason = "倒计时已取消，火箭与载荷/燃料保留";
                reason = order.lastReason;
                return true;
            }
            if (order.phase == GroundOrderPhase.Ordered || order.phase == GroundOrderPhase.Building)
            {
                CompLaunchPad? pad = PadOf(order);
                CompRocketAssembler? assembler = pad?.Assembler;
                if (assembler?.State == AssemblerState.Complete)
                {
                    TrySyncOrder(order, out _);
                    reason = UI.FlightDesk.T("Changed");
                    return false;
                }
                if (assembler != null && assembler.State == AssemblerState.Building)
                    assembler.CancelBuild();   // PFL：销毁蓝图/框架并按原版规则退款
                order.phase = GroundOrderPhase.Cancelled;
                order.lastReason = "订单已取消（未耗材料按原版规则退回）";
                if (pad != null && pad.OrderId == orderId) pad.SetOrderId(-1);
                if (order.craftId >= 0) CraftRegistry.Instance?.SetState(order.craftId, CraftState.Destroyed);
                reason = order.lastReason;
                return true;
            }
            if (order.phase == GroundOrderPhase.Built)
            {
                reason = "订单已完工；成品在工位上，请发射或拆解工位上的成品火箭（不能取消已完工实物）。";
                return false;
            }
            reason = "订单已发射或已终止，不能取消。";
            return false;
        }

        public void AddLaunch(LaunchRecord record)
        {
            if (record == null || GetLaunch(record.launchId) != null) return;
            launches.Add(record);
            TrimHistory();
        }

        public void TrimHistory()
        {
            while (launches.Count > 256)
            {
                int index = launches.FindIndex(l => l.settled);
                if (index < 0) break;
                launches.RemoveAt(index);
            }
        }

        // ── 完工同步：完工实物 → 唯一 craftId → 逐罐燃料账本 ──

        public bool TrySyncOrder(GroundOrderRecord order, out string reason)
        {
            reason = "";
            if (order == null) { reason = "订单为空"; return false; }
            if (order.IsTerminal) { reason = order.lastReason; return false; }
            Map? map = MapOf(order);
            if (map == null) { Fail(order, "地面地图不存在（可能已离开/销毁）"); reason = order.lastReason; return false; }
            CompLaunchPad? pad = PadOf(order);
            if (pad == null) { Fail(order, "发射工位不存在或被拆除"); reason = order.lastReason; return false; }
            CompRocketAssembler? assembler = pad.Assembler;
            if (assembler == null) { Fail(order, "工位缺少 PFL 组装器组件"); reason = order.lastReason; return false; }
            if (order.intent == GroundOrderIntent.BuildCraft) return SyncBuildOrder(order, assembler, pad, out reason);

            if (order.phase == GroundOrderPhase.Ordered || order.phase == GroundOrderPhase.Building)
            {
                if (assembler.State == AssemblerState.Complete)
                {
                    Thing? site = assembler.ConstructionSite;
                    if (site == null || site.def?.defName != FirstFlightPreset.FinishedRocketDef)
                    {
                        reason = "工位显示已完工，但未找到成品火箭实体。";
                        return false;
                    }
                    if (!EnsureCraftAndTanks(order, assembler.Design, out string ensureReason))
                    {
                        reason = "完工登记失败：" + ensureReason;
                        order.lastReason = reason;
                        return false;
                    }
                    order.phase = GroundOrderPhase.Built;
                    order.lastReason = "已完工：等待装载/加注/发射";
                    // 进入 Built 时同样复位载荷清单：Empty 幂等；Loaded/InFlight 拒绝；Recovered/Lost 清空，确保同一工位能二次装载。
                    pad.Manifest?.TryResetForNextFlight(out _);
                    reason = order.lastReason;
                    return true;
                }
                if (assembler.State == AssemblerState.Idle || assembler.State == AssemblerState.Designing)
                {
                    order.phase = GroundOrderPhase.Cancelled;
                    order.lastReason = "工位建造已被取消（原版取消蓝图/框架，材料按原版退回）";
                    if (pad.OrderId == order.orderId) pad.SetOrderId(-1);
                    ReleaseStationReservation(order);
                    reason = order.lastReason;
                    return false;
                }
                if (order.phase == GroundOrderPhase.Ordered) order.phase = GroundOrderPhase.Building;
                reason = "施工中";
                return false;
            }

            if (order.phase == GroundOrderPhase.Built || order.phase == GroundOrderPhase.Countdown)
            {
                Thing? site = assembler.ConstructionSite;
                if (assembler.State != AssemblerState.Complete || site == null || site.def?.defName != FirstFlightPreset.FinishedRocketDef)
                {
                    if (order.phase == GroundOrderPhase.Countdown) LaunchCoordinator.CancelCountdown(order.orderId, "工位上的成品火箭已不存在");
                    Fail(order, "完工实物已不存在（被拆除/销毁/移动）");
                    reason = order.lastReason;
                    return false;
                }
                if (order.craftId < 0 && !EnsureCraftAndTanks(order, assembler.Design, out string ensureReason))
                {
                    reason = "完工登记失败：" + ensureReason;
                    order.lastReason = reason;
                    return false;
                }
                reason = "就绪";
                return true;
            }
            reason = "订单已终止：" + order.phase;
            return false;
        }

        private bool EnsureCraftAndTanks(GroundOrderRecord order, RocketDesignSpec design, out string reason)
        {
            reason = "";
            try
            {
                CraftRegistry registry = CraftRegistry.Require();
                CraftRecord? craft = order.craftId >= 0 ? registry.Get(order.craftId) : null;
                if (craft == null)
                {
                    string name = string.IsNullOrEmpty(order.designName) ? "火箭 #" + order.orderId : order.designName + " #" + order.orderId;
                    craft = registry.CreateCraft(null, CraftKind.RocketStack, name, Faction.OfPlayer?.loadID ?? -1);
                    craft.designId = order.designId ?? "";
                    craft.assemblyDesign = design?.Clone();
                    craft.capabilities = CraftCapabilities.Launch | CraftCapabilities.Autonomous | CraftCapabilities.RemoteControl | CraftCapabilities.Communication;
                    order.craftId = craft.craftId;
                    registry.SetState(order.craftId, CraftState.Ready);
                }
                else if (craft.state == CraftState.Designing || craft.state == CraftState.UnderConstruction)
                {
                    craft.assemblyDesign ??= design?.Clone();
                    craft.capabilities = CraftCapabilities.Launch | CraftCapabilities.Autonomous | CraftCapabilities.RemoteControl | CraftCapabilities.Communication;
                    registry.SetState(order.craftId, CraftState.Ready);
                }
                // 2026-12-28：R5 对接试验载具登记通用对接接口（PFL CraftDockingService.AddDockingInterface；
                // 无地图 CraftRecord 只需 hullBounds + 接口即可被 DockPlanner 合成机械对接候选）。
                if (craft != null && design != null && FlightPreset.HasDock(design))
                {
                    craft.assemblyDesign ??= design.Clone();
                    craft.hullBounds = new System.Numerics.Vector3(8f, 8f, 26f);
                    CraftDockingService.AddDockingInterface(craft, "nf-dock",
                        new System.Numerics.Vector3(0f, 0f, 13f), new System.Numerics.Vector3(0f, 0f, 1f), new System.Numerics.Vector3(0f, 1f, 0f),
                        width: 2f, height: 2f, channelMinLength: 0.5f, channelMaxLength: 8f,
                        supportsTraversable: false, supportsMechanical: true,
                        sharePower: true, shareFuel: true, shareCargo: true);
                }
                if (!FuelingBridge.EnsureTanks(order, design, out string tankReason))
                {
                    reason = tankReason;
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                reason = "登记成品/燃料账本异常：" + e.Message;
                Log.Error("[NFexp·地面] " + reason);
                return false;
            }
        }

        private static void Fail(GroundOrderRecord order, string reason)
        {
            if (order == null || order.IsTerminal) return;
            if (order.phase == GroundOrderPhase.Countdown) LaunchCoordinator.CancelCountdown(order.orderId, reason, silent: true);
            order.StopCargo();
            order.StopFuel();
            order.service.Disconnect();
            order.phase = GroundOrderPhase.Failed;
            var pad = Instance?.PadOf(order);
            if (pad?.OrderId == order.orderId) pad.SetOrderId(-1);
            if (order.craftId >= 0) CraftRegistry.Instance?.SetState(order.craftId, CraftState.Destroyed);
            // 运送任务失败只释放成品预留，不销毁原成品；BuildCraft 的 order.craftId 恒为 -1。
            ReleaseStationReservation(order);
            order.lastReason = reason;
        }

        // ── 物理/游戏步推进 ──

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (Current.Game == null) return;

            for (int i = 0; i < orders.Count; i++)
            {
                GroundOrderRecord? order = orders[i];
                if (order != null && order.phase == GroundOrderPhase.Countdown)
                    LaunchCoordinator.TickCountdown(this, order);
            }

            int ticks = Find.TickManager?.TicksGame ?? 0;
            if (ticks != lastSlowTick && ticks % SlowTickInterval == 0)
            {
                lastSlowTick = ticks;
                SlowTick(SlowTickInterval / 60f);
            }
        }

        private void SlowTick(float seconds)
        {
            for (int i = 0; i < orders.Count; i++)
            {
                GroundOrderRecord? order = orders[i];
                if (order == null || order.IsTerminal) continue;
                Map? map = MapOf(order);
                CompLaunchPad? pad = PadOf(order);
                // 即使建筑已经消失也必须结束旧订单，禁止继续给失效的成品加注。
                if (!TrySyncOrder(order, out _) || map == null || pad?.parent == null) continue;
                if (order.CanTransfer && order.craftId >= 0)
                    order.ServiceTick(pad, seconds);
            }
            FlightObserver.Observe(this);
            if (launches.Count > 256) TrimHistory();
            for (int i = orbitalJobs.Count - 1; i >= 0; --i)
                if (!orbitalJobs[i].Continue(CurrentTick)) orbitalJobs.RemoveAt(i);
            FollowUpMissions.ObserveDocking();
        }

        /// <summary>立即按当前条件加注/回输/观测一步（调试菜单与测试用；不依赖 tick）。</summary>
        public float PumpNow(int orderId, float maxKg)
        {
            if (!Prefs.DevMode) return 0f;
            GroundOrderRecord? order = GetOrder(orderId);
            if (order == null || !order.CanTransfer) return 0f;
            Map? map = MapOf(order);
            CompLaunchPad? pad = PadOf(order);
            if (map == null || pad?.parent == null) return 0f;
            if (NfFuelingCore.RouteForPad(pad.IsSimple) == FuelSourceRoute.NearbyItems)
                return FuelingBridge.PumpNearbyFuel(map, order, pad.parent.Position, maxKg, out _);
            return FuelingBridge.PumpFuel(map, order, pad.parent.Position, maxKg);
        }

        public float DrainNow(int orderId, float kg)
        {
            if (!Prefs.DevMode) return 0f;
            GroundOrderRecord? order = GetOrder(orderId);
            if (order == null || !order.CanTransfer) return 0f;
            Map? map = MapOf(order);
            CompLaunchPad? pad = PadOf(order);
            if (map == null || pad?.parent == null) return 0f;
            float drained = NfFuelingCore.RouteForPad(pad.IsSimple) == FuelSourceRoute.NearbyItems
                ? FuelingBridge.DrainToNearby(map, order, pad.parent.Position, kg, out _)
                : FuelingBridge.DrainToStores(map, order, pad.parent.Position, kg);
            if (drained > 0f) order.StopFuel();
            return drained;
        }

        // ── 简易台（探空，R2）直接搬入/放回附近化合燃料的富结果 API（UI 按钮与剩余库存显示用）──

        /// <summary>
        /// “装入化合燃料（附近）”手动一次性加注：把工位附近 30 格内松散 Chemfuel 按整单位搬入逐罐账本
        /// （1 单位=100 kg，不经过储罐/控制台）。结果带 shortfallUnits/shortfallKg、附近剩余与罐内读数；
        /// 仅简易台可用（轨道工位请用 PumpNow/储罐链路）。
        /// </summary>
        public SimpleFuelLoadResult LoadNearbyFuelNow(int orderId)
        {
            var result = new SimpleFuelLoadResult();
            if (!Prefs.DevMode) { result.reason = UI.FlightDesk.T("GroundBusy"); return result; }
            GroundOrderRecord? order = GetOrder(orderId);
            if (order == null) { result.reason = "订单不存在。"; return result; }
            Map? map = MapOf(order);
            CompLaunchPad? pad = PadOf(order);
            if (map == null || pad?.parent == null) { result.reason = "缺少地图或发射工位。"; return result; }
            if (NfFuelingCore.RouteForPad(pad.IsSimple) != FuelSourceRoute.NearbyItems)
            {
                result.reason = "该工位是轨道运载工位：燃料来自储罐（请用 PumpNow/储罐链路）；只有简易台才从附近直接装入化合燃料。";
                return result;
            }
            if (!order.CanTransfer)
            {
                result.reason = "订单当前状态为 " + order.phase + "（需要已完工待命才能装料）。";
                return result;
            }
            FuelingBridge.PumpNearbyFuel(map, order, pad.parent.Position, float.PositiveInfinity, out result);
            return result;
        }

        /// <summary>
        /// 简易台：把罐内整单位化合燃料放回工位附近地面（1 单位=100 kg；零头留罐内，不足 1 单位不回）并停泵
        /// （autoFuel=false）。结果带 requested/returned/shortfall、罐内余量与附近余量；仅简易台可用。
        /// </summary>
        public SimpleFuelReturnResult ReturnNearbyFuelNow(int orderId, float maxKg)
        {
            var result = new SimpleFuelReturnResult();
            if (!Prefs.DevMode) { result.reason = UI.FlightDesk.T("GroundBusy"); return result; }
            GroundOrderRecord? order = GetOrder(orderId);
            if (order == null) { result.reason = "订单不存在。"; return result; }
            Map? map = MapOf(order);
            CompLaunchPad? pad = PadOf(order);
            if (map == null || pad?.parent == null) { result.reason = "缺少地图或发射工位。"; return result; }
            if (NfFuelingCore.RouteForPad(pad.IsSimple) != FuelSourceRoute.NearbyItems)
            {
                result.reason = "该工位是轨道运载工位：回输走储罐（请用 DrainNow/储罐链路）；只有简易台才放回附近地面。";
                return result;
            }
            if (!order.CanTransfer)
            {
                result.reason = "订单当前状态为 " + order.phase + "（需要已完工待命才能回输）。";
                return result;
            }
            FuelingBridge.DrainToNearby(map, order, pad.parent.Position, maxKg, out result);
            if (result.kgReturned > 0f) order.StopFuel();
            return result;
        }

        /// <summary>
        /// 简易台剩余库存/罐容/缺口只读状态（UI “剩余库存显示”用）：附近 X 单位（Y kg，Z 堆，半径 30 格）、
        /// 罐内 A/B kg、装满还需 U 单位、附近还缺 V 单位。轨道工位返回 ok=false+说明（走储罐预览）。
        /// </summary>
        public SimpleFuelStatus NearbyFuelStatus(int orderId)
        {
            var status = new SimpleFuelStatus();
            GroundOrderRecord? order = GetOrder(orderId);
            if (order == null) { status.reason = "订单不存在。"; return status; }
            Map? map = MapOf(order);
            CompLaunchPad? pad = PadOf(order);
            if (map == null || pad?.parent == null) { status.reason = "缺少地图或发射工位。"; return status; }
            if (NfFuelingCore.RouteForPad(pad.IsSimple) != FuelSourceRoute.NearbyItems)
            {
                status.reason = "该工位是轨道运载工位：燃料来自储罐，请查看燃料预览/逐罐账本（非简易台附近库存）。";
                return status;
            }
            return FuelingBridge.BuildSimpleFuelStatus(map, order, pad.parent.Position);
        }

        // ── 存档 ──

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref orders, "nfGroundOrders", LookMode.Deep);
            Scribe_Collections.Look(ref orbitalJobs, "nfOrbitalJobs", LookMode.Deep);
            Scribe_Collections.Look(ref launches, "nfLaunchRecords", LookMode.Deep);
            Scribe_Values.Look(ref nextOrderId, "nfGroundNextOrderId", 1);
            Scribe_Values.Look(ref nextLaunchId, "nfGroundNextLaunchId", 1);
            Scribe_Values.Look(ref forcedLaunchRejectReason, "nfForcedLaunchReject", "");
            Scribe_Values.Look(ref forcedFlightFailure, "nfForcedFlightFailure", false);
            Scribe_Values.Look(ref forcedFlightFailureReason, "nfForcedFlightFailureReason", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                orders ??= new List<GroundOrderRecord>();
                orbitalJobs ??= new();
                orbitalJobs.RemoveAll(work => work == null);
                launches ??= new List<LaunchRecord>();
                orders.RemoveAll(o => o == null);
                launches.RemoveAll(l => l == null);
                int maxOrder = 0;
                foreach (GroundOrderRecord o in orders) if (o.orderId > maxOrder) maxOrder = o.orderId;
                nextOrderId = Math.Max(nextOrderId, maxOrder + 1);
                int maxLaunch = 0;
                foreach (LaunchRecord l in launches) if (l.launchId > maxLaunch) maxLaunch = l.launchId;
                nextLaunchId = Math.Max(nextLaunchId, maxLaunch + 1);
                forcedLaunchRejectReason ??= "";
                forcedFlightFailureReason ??= "";
                // 读档时清除未使用的强制开关（交接稿 §4.3：强制结果只用一次，读档清除未使用）。
                forcedLaunchRejectReason = "";
                forcedFlightFailure = false;
                forcedFlightFailureReason = "";
            }
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            orbitalJobs.Clear();
            orders = new List<GroundOrderRecord>();
            launches = new List<LaunchRecord>();
            nextOrderId = 1;
            nextLaunchId = 1;
            forcedLaunchRejectReason = "";
            forcedFlightFailure = false;
            forcedFlightFailureReason = "";
        }
    }
}
