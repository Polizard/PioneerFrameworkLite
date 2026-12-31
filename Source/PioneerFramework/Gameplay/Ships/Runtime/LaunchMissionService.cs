using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>发射任务实例的生命周期状态（与任务控制权 FlightMissionControlState 分开）。</summary>
    public enum LaunchMissionStatus
    {
        Planned = 0,
        Running = 1,
        Paused = 2,
        Completed = 3,
        Failed = 4,
        Cancelled = 5
    }

    /// <summary>
    /// 一次发射任务实例：绑定 LaunchMissionSpec（目标/时间/载荷/执行计划/实物）、默认或自定义飞行程序、
    /// 纯核运行状态机 FlightProgramRunner 与入口记录。分项结果在 runner.results 中独立保存。
    /// </summary>
    public sealed class LaunchMission : IExposable
    {
        public int missionId = -1;
        public LaunchMissionSpec spec = new();
        public FlightProgramRunner runner = new();
        public LaunchMissionStatus status = LaunchMissionStatus.Planned;
        public int mainGroupId = -1;
        public int mainEntityId = -1;
        public string statusMessage = "";
        public double createdPhysicsTick = -1;
        public double startedPhysicsTick = -1;
        public double endedPhysicsTick = -1;
        public int groundMapId = -1;
        public int launchCellX;
        public int launchCellZ;
        public string launcherNote = "";
        public bool backendAutoStage;

        /// <summary>最近一次推进读到的真实上下文（不写档；用于观看/查询/调试）。</summary>
        public FlightProgramContext? lastMainContext;
        public Dictionary<int, FlightProgramContext> lastBodyContexts = new();
        public double lastUpdatePhysicsTick = -1;

        public bool IsActive => status == LaunchMissionStatus.Running || status == LaunchMissionStatus.Paused;
        public FlightProgram? Program => spec?.program;
        public FlightMissionResults Results => runner?.results ?? new FlightMissionResults();
        public FlightMissionControlState ControlState => runner?.controlState ?? FlightMissionControlState.Autopilot;

        public void ExposeData()
        {
            Scribe_Values.Look(ref missionId, "missionId", -1);
            Scribe_Deep.Look(ref spec, "spec");
            Scribe_Deep.Look(ref runner, "runner");
            Scribe_Values.Look(ref status, "status", LaunchMissionStatus.Planned);
            Scribe_Values.Look(ref mainGroupId, "mainGroupId", -1);
            Scribe_Values.Look(ref mainEntityId, "mainEntityId", -1);
            Scribe_Values.Look(ref statusMessage, "statusMessage", "");
            Scribe_Values.Look(ref createdPhysicsTick, "createdPhysicsTick", -1.0);
            Scribe_Values.Look(ref startedPhysicsTick, "startedPhysicsTick", -1.0);
            Scribe_Values.Look(ref endedPhysicsTick, "endedPhysicsTick", -1.0);
            Scribe_Values.Look(ref groundMapId, "groundMapId", -1);
            Scribe_Values.Look(ref launchCellX, "launchCellX", 0);
            Scribe_Values.Look(ref launchCellZ, "launchCellZ", 0);
            Scribe_Values.Look(ref launcherNote, "launcherNote", "");
            Scribe_Values.Look(ref backendAutoStage, "backendAutoStage", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                spec ??= new LaunchMissionSpec();
                runner ??= new FlightProgramRunner();
                statusMessage ??= "";
                launcherNote ??= "";
                lastMainContext = null;
                lastBodyContexts = new Dictionary<int, FlightProgramContext>();
                lastUpdatePhysicsTick = -1;
            }
        }
    }

    /// <summary>任务创建结果：成功 + 实例 + 可行性/拒绝原因。</summary>
    public sealed class LaunchMissionCreateResult
    {
        public bool success;
        public LaunchMission? mission;
        public string reason = "";
        public FlightProgramFeasibility feasibility = new();
    }

    /// <summary>启动请求：实际发射入口（地图/落点/火箭规格）或挂接外部已发射编队；可选观看设置。</summary>
    public sealed class LaunchMissionStartRequest
    {
        public Map? groundMap;
        public IntVec3 launchCell;
        public RocketDesignSpec? rocketSpec;
        public GroundLaunchLoad? actualLoad;
        public bool debug = true;
        /// <summary>true = 不发射，只挂接外部（如地面发射流程）已经创建好的编队/实体。</summary>
        public bool attachOnly;
        public int existingGroupId = -1;
        public int existingEntityId = -1;
        /// <summary>同时启用后端自动抛级（SetAutoStage）；与程序内的 stage-separation 动作二选一。</summary>
        public bool useBackendAutoStage;
        public double autoStageFuelFraction = 0.02;
        public double autoStageMinSeconds = 20.0;
        /// <summary>非空 = 启动时打开可选观看（地表跟随→PFView 跟随主体）；null = 不观看。</summary>
        public LaunchViewingSettings? viewing;
    }

    /// <summary>发射器适配结果（真实发射或外部挂接）。</summary>
    public sealed class LaunchMissionLaunchOutcome
    {
        public bool success;
        public string message = "";
        public int groupId = -1;
        public int entityId = -1;
        public int groundMapId = -1;
        public int launchCellX;
        public int launchCellZ;
        public string evidence = "";
    }

    /// <summary>发射适配器扩展点：真实入口用 LaunchService；测试/子模组可提供替身。</summary>
    public interface ILaunchMissionLauncher
    {
        LaunchMissionLaunchOutcome TryLaunch(LaunchMission mission, LaunchMissionStartRequest request);
    }

    /// <summary>默认发射适配器：调用既有 LaunchService.LaunchFromGround（冻结/后端文件不改）；attachOnly 只校验已有编队。</summary>
    public sealed class GroundLaunchMissionLauncher : ILaunchMissionLauncher
    {
        public LaunchMissionLaunchOutcome TryLaunch(LaunchMission mission, LaunchMissionStartRequest request)
        {
            var outcome = new LaunchMissionLaunchOutcome();
            if (mission == null || request == null) { outcome.message = "缺少任务或启动请求。"; return outcome; }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (request.attachOnly)
            {
                if (sg == null) { outcome.message = "缺少 SpaceGameComp，无法挂接外部发射编队。"; return outcome; }
                SpaceEntityGroup? group = sg.GetGroupById(request.existingGroupId);
                if (group == null) { outcome.message = $"待挂接编队 G{request.existingGroupId} 不存在。"; return outcome; }
                outcome.success = true;
                outcome.groupId = group.GroupId;
                outcome.entityId = request.existingEntityId;
                outcome.message = $"已挂接外部发射流程的编队 G{group.GroupId}。";
                outcome.evidence = $"attach-only：既有编队 G{group.GroupId} 已存在";
                return outcome;
            }
            if (request.groundMap == null || request.rocketSpec == null)
            {
                outcome.message = "缺少发射地图或火箭设计规格（RocketDesignSpec）；请先在地面总装/发射台完成发射准备，或使用 attachOnly 挂接已有编队。";
                return outcome;
            }
            SpaceEntity? entity = LaunchService.LaunchFromGround(request.groundMap, request.launchCell, request.rocketSpec, request.debug, request.actualLoad);
            if (entity == null)
            {
                outcome.message = "LaunchService.LaunchFromGround 拒绝发射（站点/安全高度/推进/控制/TWR 等条件未过；详见游戏提示与日志）。";
                return outcome;
            }
            outcome.success = true;
            outcome.groupId = entity.GroupId;
            outcome.entityId = entity.EntityId;
            outcome.groundMapId = request.groundMap.uniqueID;
            outcome.launchCellX = request.launchCell.x;
            outcome.launchCellZ = request.launchCell.z;
            outcome.message = $"已发射：entity={entity.EntityId}, group={entity.GroupId}。";
            outcome.evidence = $"LaunchService.LaunchFromGround 返回 entity={entity.EntityId}, group={entity.GroupId}；既有 LaunchService 固定 includeCabin:false + CabinType=None。";
            return outcome;
        }
    }

    /// <summary>读取一次任务推进上下文（供真实飞行状态或测试替身填充 FlightProgramContext）。</summary>
    public sealed class FlightStateReadRequest
    {
        public int groupId = -1;
        public double physicsTick;
        public int targetBodyId = -1;
        public double targetRadiusMeters = double.NaN;
    }

    /// <summary>飞行状态读取适配点：默认从 SpaceGameComp/真实编队读取；测试可替换。</summary>
    public interface IFlightStateReader
    {
        FlightProgramContext Read(FlightStateReadRequest request);
    }

    /// <summary>
    /// 默认状态读取器：读真实 SpaceEntityGroup / 部件 / 初始推进数据（只读）。
    /// · 高度/速度用 GetBodyPosition/GetBodyVelocity(request.physicsTick) 现算，不依赖全局时钟；
    /// · 实际入轨 = group.IsCircularOrbit（圆轨解析档已建立）；
    /// · 活动级燃料比 = 最大 stageId 的罐件（同块）最低油比（与后端油尽抛级判据同口径；未知 = NaN）；
    /// · 不修改任何物理/任务状态。
    /// </summary>
    public sealed class SpaceGroupFlightStateReader : IFlightStateReader
    {
        public FlightProgramContext Read(FlightStateReadRequest request)
        {
            var ctx = new FlightProgramContext
            {
                groupId = request.groupId, physicsTick = request.physicsTick, targetRadiusMeters = request.targetRadiusMeters
            };
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null)
            {
                ctx.groupExists = false; ctx.groupActive = false; ctx.notes = "缺少 SpaceGameComp";
                return ctx;
            }
            SpaceEntityGroup? group = sg.GetGroupById(request.groupId);
            if (group == null)
            {
                ctx.groupExists = false; ctx.groupActive = false;
                ctx.notes = $"编队 G{request.groupId} 不存在";
                return ctx;
            }
            ctx.groupExists = true;
            ctx.groupActive = group.IsActive;
            ctx.hasOrbit = group.IsCircularOrbit;
            double tick = double.IsFinite(request.physicsTick) && request.physicsTick >= 0.0 ? request.physicsTick : 0.0;
            DVector3 pos, vel;
            try
            {
                pos = group.GetBodyPosition(tick).v;
                vel = group.GetBodyVelocity(tick).v;
            }
            catch
            {
                pos = group.CurrentOrbit.positionSystem.v;
                vel = group.CurrentOrbit.velocitySystem.v;
            }
            ctx.radiusMeters = pos.magnitude;
            ctx.speedMetersPerSecond = vel.magnitude;
            double bodyRadius = sg.GetBodySurfaceRadius(group.CelestialBodyId);
            ctx.altitudeMeters = ctx.radiusMeters - bodyRadius;
            // 活动级 = 最大 stageId；同块罐件最低油比（与后端 StepAutoStagePlans 判据一致）。
            int maxStage = 0;
            var entityIds = group.GetEntityIds();
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    blockMass.Clear();
                    blockCap.Clear();
                }
                foreach (int eid in entityIds)
                {
                    SpaceEntity? e = sg.GetEntityById(eid);
                    if (e?.PartsList == null) continue;
                    for (int i = 0; i < e.PartsList.Count; i++)
                    {
                        SpacePart? part = e.PartsList[i];
                        if (part == null || part.isDestroyed) continue;
                        if (pass == 0)
                        {
                            if (part.stageId > maxStage) maxStage = part.stageId;
                            continue;
                        }
                        if (part.stageId != maxStage) continue;
                        PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
                        if (tank == null || tank.leaked || tank.capacityKg <= 0.0) continue;
                        ctx.fuelKg = double.IsNaN(ctx.fuelKg) ? tank.massKg : ctx.fuelKg + tank.massKg;
                        blockMass.TryGetValue(part.blockId, out double m);
                        blockCap.TryGetValue(part.blockId, out double c);
                        blockMass[part.blockId] = m + tank.massKg;
                        blockCap[part.blockId] = c + tank.capacityKg;
                    }
                }
            }
            ctx.currentStageId = maxStage;
            if (blockCap.Count > 0)
            {
                double minFrac = double.MaxValue;
                foreach (KeyValuePair<int, double> kv in blockCap)
                {
                    if (kv.Value <= 0.0) continue;
                    double frac = blockMass[kv.Key] / kv.Value;
                    if (frac < minFrac) minFrac = frac;
                }
                if (minFrac != double.MaxValue) ctx.fuelFraction = minFrac;
            }
            return ctx;
        }

        private readonly Dictionary<int, double> blockMass = new();
        private readonly Dictionary<int, double> blockCap = new();
    }

    /// <summary>
    /// 发射任务业务入口（阶段二 §3 / 验收 S05；GameComponent 随存档持久化）：
    /// · CreateMission：先做可行性检查与 craft 成品校验，再绑定实物创建实例；设计/程序可复用；
    /// · StartMission / AttachMission：真实 LaunchService 发射或挂接外部已发射编队，启动默认/自定义程序；
    /// · UpdateAll（物理步）：读取真实飞行状态 → 推进 FlightProgramRunner → 同步任务状态；
    /// · TakeOver / ReturnControl：手动接管/按真实状态交还（不重置进度与任务时间）；
    /// · RecordOutcome：子模组/其它系统上报分项结果（交会/对接/设备运行/回收等各自独立）。
    /// 不修改 Launch/、SpaceGameComp、GroundAssembly 任何后端文件；只调用其公开 API。
    /// </summary>
    public sealed class LaunchMissionService : GameComponent
    {
        private List<LaunchMission> missions = new();
        private int nextMissionId = 1;
        public const int MaxMissions = 512;

        /// <summary>发射适配器（默认走 LaunchService；测试可换成 fake）。</summary>
        public ILaunchMissionLauncher Launcher { get; set; } = new GroundLaunchMissionLauncher();
        /// <summary>真实飞行状态读取器（测试可换成 fake）。</summary>
        public IFlightStateReader StateReader { get; set; } = new SpaceGroupFlightStateReader();

        public LaunchMissionService(Game game) { }

        public static LaunchMissionService? Instance => Current.Game?.GetComponent<LaunchMissionService>();

        public static LaunchMissionService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("LaunchMissionService requires Current.Game.");
            LaunchMissionService? service = game.GetComponent<LaunchMissionService>();
            if (service == null)
            {
                service = new LaunchMissionService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<LaunchMission> Missions => missions;

        public LaunchMission? GetMission(int missionId)
        {
            if (missionId < 0 || missions == null) return null;
            for (int i = 0; i < missions.Count; i++)
                if (missions[i] != null && missions[i].missionId == missionId) return missions[i];
            return null;
        }

        public LaunchMission? FindByGroup(int groupId)
        {
            if (missions == null || groupId < 0) return null;
            for (int i = 0; i < missions.Count; i++)
                if (missions[i] != null && missions[i].mainGroupId == groupId) return missions[i];
            return null;
        }

        public List<LaunchMission> GetByStatus(LaunchMissionStatus status)
        {
            var list = new List<LaunchMission>();
            if (missions == null) return list;
            for (int i = 0; i < missions.Count; i++)
                if (missions[i] != null && missions[i].status == status) list.Add(missions[i]);
            return list;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref missions, "launchMissions", LookMode.Deep);
            Scribe_Values.Look(ref nextMissionId, "launchMissionNextId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                missions ??= new List<LaunchMission>();
                missions.RemoveAll(m => m == null);
                int max = 0;
                for (int i = 0; i < missions.Count; i++)
                {
                    LaunchMission m = missions[i];
                    m.runner ??= new FlightProgramRunner();
                    m.spec ??= new LaunchMissionSpec();
                    if (m.missionId > max) max = m.missionId;
                }
                nextMissionId = Math.Max(nextMissionId, max + 1);
            }
        }

        public override void StartedNewGame()
        {
            missions.Clear();
            nextMissionId = 1;
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            double tick = CurrentPhysicsTick();
            UpdateAll(tick);
        }

        /// <summary>当前物理 tick；无 TimeScaleManager 时返回 0（测试/无时钟环境不依赖 Find）。</summary>
        public static double CurrentPhysicsTick()
        {
            Game? game = Current.Game;
            if (game == null) return 0.0;
            if (game.GetComponent<TimeScaleManager>() == null) return 0.0;
            return TimeScaleManager.GetPhysicsTickSafe();
        }

        // ── 计划 / 创建 ────────────────────────────────────────────────

        /// <summary>计划/可行性查询（与执行分开；不修改世界、不创建任务）。返回不可行原因与改进方向。</summary>
        public FlightProgramFeasibility PlanMission(LaunchMissionSpec? spec, RocketDesignSpec? rocketSpec = null)
            => FlightProgramService.PlanMission(spec, rocketSpec);

        /// <summary>
        /// 创建实际任务：先做可行性检查（craft 必须存在且为成品/就绪状态，不延后自动创建），
        /// 通过后克隆任务规格、按默认编排生成程序（若未提供）、写入分级构成并绑定实物。
        /// </summary>
        public LaunchMissionCreateResult CreateMission(LaunchMissionSpec? spec)
        {
            var result = new LaunchMissionCreateResult();
            FlightProgramService.EnsureBuiltIns();
            if (spec == null)
            {
                result.reason = "缺少任务规格。";
                result.feasibility = new FlightProgramFeasibility { feasible = false, summary = result.reason };
                return result;
            }
            LaunchMissionSpec work = spec.Clone();
            FlightPlanInput input = FlightProgramService.BuildPlanInput(work);
            FlightProgramFeasibility feasibility = FlightProgramPlanner.Evaluate(input);
            result.feasibility = feasibility;
            if (!feasibility.feasible)
            {
                result.reason = feasibility.summary;
                return result;
            }
            double tick = CurrentPhysicsTick();
            CraftCapabilities caps = input.craft?.capabilities ?? CraftCapabilities.None;
            if (work.program == null || work.program.actions == null || work.program.actions.Count == 0)
            {
                FlightProgram composed = FlightProgramService.ComposeDefaultProgram(work, input.design, caps, out string composeReason, null, input.stagePlan);
                if (composed.actions == null || composed.actions.Count == 0)
                {
                    result.reason = "默认程序自动编排失败：" + composeReason;
                    return result;
                }
                work.program = composed;
            }
            if (work.stagePlan == null || work.stagePlan.IsEmpty) work.stagePlan = input.stagePlan?.Clone() ?? new FlightStagePlan();
            FlightProgramRules.NormalizeActionIds(work.program);
            if (string.IsNullOrEmpty(work.program!.programId)) work.program.programId = FlightProgramDefaults.DefaultProgramId;
            if (string.IsNullOrEmpty(work.program.name)) work.program.name = FlightProgramDefaults.DefaultProgramName;
            if (work.payloads == null) work.payloads = new List<FlightPayloadSpec>();
            int missionId = nextMissionId++;
            var mission = new LaunchMission
            {
                missionId = missionId, spec = work, status = LaunchMissionStatus.Planned,
                statusMessage = "已创建（绑定成品航天器），等待启动。", createdPhysicsTick = tick,
                runner = new FlightProgramRunner()
            };
            mission.runner.results = new FlightMissionResults();
            missions.Add(mission);
            if (missions.Count > MaxMissions)
            {
                int removed = missions.RemoveAll(m => m != null && (m.status == LaunchMissionStatus.Completed || m.status == LaunchMissionStatus.Failed || m.status == LaunchMissionStatus.Cancelled));
                if (removed > 0) Log.Message($"[PFL·发射任务] 历史任务超过 {MaxMissions}，已裁剪 {removed} 条终态记录。");
            }
            result.success = true;
            result.mission = mission;
            result.reason = $"已创建任务 M{missionId}「{work.missionName}」，绑定航天器 #{work.craftId}。";
            if (work.plannedStartPhysicsTick >= 0.0 && Math.Abs(work.plannedStartPhysicsTick - tick) > 0.5)
                result.reason += $"（计划时间 tick={work.plannedStartPhysicsTick:F0}，创建于 tick={tick:F0}；启动时以实际调用为准）";
            Log.Message("[PFL·发射任务] " + result.reason + "；" + FlightProgramRules.Describe(work.program));
            return result;
        }

        /// <summary>更换执行对象（仅未启动任务；同样要求目标航天器存在且为成品/就绪状态）。</summary>
        public bool BindCraft(int missionId, int craftId, out string reason)
        {
            reason = "";
            LaunchMission? mission = GetMission(missionId);
            if (mission == null) { reason = $"任务 M{missionId} 不存在。"; return false; }
            if (mission.status != LaunchMissionStatus.Planned) { reason = $"只有未启动的任务可以更换执行对象（当前：{mission.status}）。"; return false; }
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            var snap = new MissionCraftSnapshot { craftId = craftId, exists = craft != null };
            if (craft != null)
            {
                snap.name = craft.name ?? ""; snap.kind = craft.kind; snap.state = craft.state; snap.capabilities = CraftCapabilityService.Get(craft);
                snap.designId = craft.designId ?? ""; snap.mapId = craft.mapId;
            }
            MissionCheckResult check = MissionCraftRules.CheckBindable(snap);
            if (!check.available) { reason = check.reason; return false; }
            mission.spec.craftId = craftId;
            if (!string.IsNullOrEmpty(snap.designId) && string.IsNullOrEmpty(mission.spec.designId)) mission.spec.designId = snap.designId;
            mission.statusMessage = $"执行对象已更换为 #{craftId} {snap.name}。";
            reason = mission.statusMessage;
            return true;
        }

        // ── 启动 / 挂接 ────────────────────────────────────────────────

        /// <summary>启动任务（使用当前物理 tick；无时钟环境为 0）。</summary>
        public bool StartMission(int missionId, LaunchMissionStartRequest? request, out string reason)
            => StartMissionAt(missionId, request, CurrentPhysicsTick(), out reason);

        /// <summary>启动任务（指定物理 tick；测试/外部流程用）。</summary>
        public bool StartMissionAt(int missionId, LaunchMissionStartRequest? request, double physicsTick, out string reason)
        {
            reason = "";
            FlightProgramService.EnsureBuiltIns();
            LaunchMission? mission = GetMission(missionId);
            if (mission == null) { reason = $"任务 M{missionId} 不存在。"; return false; }
            if (mission.status != LaunchMissionStatus.Planned) { reason = $"任务 M{missionId} 当前状态为 {mission.status}，不能重复启动。"; return false; }
            if (mission.spec.program == null || mission.spec.program.actions == null || mission.spec.program.actions.Count == 0)
            {
                FlightPlanInput input = FlightProgramService.BuildPlanInput(mission.spec);
                CraftCapabilities caps = input.craft?.capabilities ?? CraftCapabilities.None;
                FlightProgram composed = FlightProgramService.ComposeDefaultProgram(mission.spec, input.design, caps, out string composeReason, null, input.stagePlan);
                if (composed.actions == null || composed.actions.Count == 0) { reason = "默认程序自动编排失败：" + composeReason; return false; }
                mission.spec.program = composed;
                FlightProgramRules.NormalizeActionIds(mission.spec.program);
            }
            request ??= new LaunchMissionStartRequest();
            ILaunchMissionLauncher launcher = Launcher ?? new GroundLaunchMissionLauncher();
            LaunchMissionLaunchOutcome outcome;
            try { outcome = launcher.TryLaunch(mission, request) ?? new LaunchMissionLaunchOutcome { message = "发射适配器返回空结果。" }; }
            catch (Exception e) { outcome = new LaunchMissionLaunchOutcome { message = "发射适配器异常：" + e.Message }; }
            if (!outcome.success || outcome.groupId < 0)
            {
                mission.statusMessage = "启动失败：" + (string.IsNullOrWhiteSpace(outcome.message) ? "发射器未返回有效编队。" : outcome.message);
                reason = mission.statusMessage;
                Log.Warning("[PFL·发射任务] " + reason);
                return false;
            }
            mission.mainGroupId = outcome.groupId;
            mission.mainEntityId = outcome.entityId;
            mission.groundMapId = outcome.groundMapId;
            mission.launchCellX = outcome.launchCellX;
            mission.launchCellZ = outcome.launchCellZ;
            mission.launcherNote = outcome.message ?? "";
            mission.startedPhysicsTick = physicsTick;
            mission.backendAutoStage = request.useBackendAutoStage;
            mission.runner.Start(outcome.groupId, physicsTick);
            mission.status = LaunchMissionStatus.Running;
            mission.runner.results.Record(FlightOutcomeKind.Launch, FlightOutcomeStatus.Succeeded,
                string.IsNullOrWhiteSpace(outcome.message) ? "发射成功。" : outcome.message, 0.0, physicsTick,
                outcome.groupId, outcome.evidence ?? "", "launcher");
            if (request.useBackendAutoStage)
            {
                SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                SpaceEntityGroup? group = sg?.GetGroupById(outcome.groupId);
                if (sg != null && group != null)
                {
                    group.autoStageFuelFraction = request.autoStageFuelFraction;
                    group.autoStageMinSeconds = request.autoStageMinSeconds;
                    sg.SetAutoStage(group, true);
                    mission.runner.AddEvent($"已启用后端自动抛级（油比 {group.autoStageFuelFraction:F3}，最少 {group.autoStageMinSeconds:F1}s）。");
                }
            }
            mission.statusMessage = mission.runner.lastStatus;
            if (request.viewing != null)
            {
                LaunchViewingService? viewing = LaunchViewingService.Instance ?? LaunchViewingService.Require();
                if (!viewing.StartViewing(missionId, request.viewing, out string viewReason))
                    mission.runner.AddEvent("观看未能启动：" + viewReason);
                else
                    mission.runner.AddEvent("已启动观看：" + viewReason);
            }
            reason = outcome.message;
            Log.Message($"[PFL·发射任务] 任务 M{missionId} 启动：group={outcome.groupId}, entity={outcome.entityId}");
            return true;
        }

        /// <summary>挂接外部（地面发射流程）已经创建好的编队/实体：不重复发射，只绑定并开始程序推进。</summary>
        public bool AttachMission(int missionId, int groupId, int entityId, double physicsTick, out string reason)
        {
            var request = new LaunchMissionStartRequest { attachOnly = true, existingGroupId = groupId, existingEntityId = entityId };
            return StartMissionAt(missionId, request, physicsTick, out reason);
        }

        // ── 手动接管 / 交还 / 取消 ──────────────────────────────────────

        /// <summary>
        /// 手动接管（可在任意运行时刻）：暂停主机自动程序；撤掉后端自动抛级与交会引导（公开 API）。
        /// 注意：既有 RocketLaunchController 的爬升制导没有公开“暂停/移除单个编队”钩子（后端锁），
        /// 发射爬升段的实际制导停止需要 lead 后续在 Launch 层补 public 钩子；本服务不反射改其私有表。
        /// </summary>
        public bool TakeOver(int missionId, out string reason)
        {
            reason = "";
            LaunchMission? mission = GetMission(missionId);
            if (mission == null) { reason = $"任务 M{missionId} 不存在。"; return false; }
            if (mission.status != LaunchMissionStatus.Running) { reason = $"任务 M{missionId} 当前状态为 {mission.status}，不能接管。"; return false; }
            bool ok = mission.runner.TakeOver(out reason);
            if (!ok) return false;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceEntityGroup? group = sg?.GetGroupById(mission.mainGroupId);
            if (sg != null && group != null && group.autoStageEnabled) sg.SetAutoStage(group, false);
            if (mission.mainGroupId >= 0) PhysicsCommands.ClearRendezvousGuidance(mission.mainGroupId);
            mission.statusMessage = mission.runner.lastStatus;
            mission.runner.AddEvent("手动接管：已撤自动抛级/交会引导；爬升制导暂停需后端 public 钩子（未反射改私有状态）。");
            Log.Message($"[PFL·发射任务] 任务 M{missionId} 手动接管。");
            return true;
        }

        /// <summary>交还控制权：下一物理步按当前真实状态继续自动推进（不重置动作进度、任务时间或已完成动作）。</summary>
        public bool ReturnControl(int missionId, out string reason)
        {
            reason = "";
            LaunchMission? mission = GetMission(missionId);
            if (mission == null) { reason = $"任务 M{missionId} 不存在。"; return false; }
            if (mission.status != LaunchMissionStatus.Running) { reason = $"任务 M{missionId} 当前状态为 {mission.status}，不能交还。"; return false; }
            bool ok = mission.runner.ReturnControl(out reason);
            if (!ok) return false;
            mission.statusMessage = mission.runner.lastStatus;
            Log.Message($"[PFL·发射任务] 任务 M{missionId} 交还控制权。");
            return true;
        }

        /// <summary>取消任务（保留已记录分项结果，不再自动推进）。</summary>
        public bool CancelMission(int missionId, string reason = "")
        {
            LaunchMission? mission = GetMission(missionId);
            if (mission == null || mission.status == LaunchMissionStatus.Completed || mission.status == LaunchMissionStatus.Failed || mission.status == LaunchMissionStatus.Cancelled) return false;
            mission.runner.Cancel(reason);
            mission.status = LaunchMissionStatus.Cancelled;
            mission.endedPhysicsTick = CurrentPhysicsTick();
            mission.statusMessage = mission.runner.lastStatus;
            return true;
        }

        // ── 分项结果上报 ────────────────────────────────────────────────

        /// <summary>子模组/其它系统上报某个分项结果（交会/对接/设备运行/回收等）；各项独立，不覆盖其他分项。</summary>
        public bool RecordOutcome(int missionId, FlightOutcomeKind kind, FlightOutcomeStatus status, string message,
            string evidence = "", string owner = "submodule", int groupId = -1)
        {
            LaunchMission? mission = GetMission(missionId);
            if (mission == null || kind == FlightOutcomeKind.None) return false;
            mission.runner.results.Record(kind, status, message, mission.runner.missionTimeSeconds,
                mission.lastUpdatePhysicsTick, groupId >= 0 ? groupId : mission.mainGroupId, evidence, owner);
            mission.runner.AddEvent($"[submodule] 分项 {FlightOutcomeRules.Describe(kind)}={FlightOutcomeRules.Describe(status)}：{message}");
            return true;
        }

        // ── 物理步推进 ──────────────────────────────────────────────────

        /// <summary>推进全部 Running 任务（物理步；由 GameComponentTick 或测试/外部钩子调用）。</summary>
        public void UpdateAll(double physicsTick)
        {
            if (missions == null || missions.Count == 0) return;
            for (int i = 0; i < missions.Count; i++)
            {
                LaunchMission? m = missions[i];
                if (m == null || m.status != LaunchMissionStatus.Running) continue;
                try { UpdateMission(m, physicsTick); }
                catch (Exception e)
                {
                    m.statusMessage = "任务推进异常：" + e.Message;
                    Log.Error($"[PFL·发射任务] 任务 M{m.missionId} 推进异常：{e}");
                }
            }
            // 观看与任务推进同一物理时间轴：任务状态更新后立即同步观看（不另开时钟；无观看服务则跳过）。
            LaunchViewingService? viewing = LaunchViewingService.Instance;
            if (viewing != null) viewing.UpdateAll(physicsTick);
        }

        private void UpdateMission(LaunchMission mission, double physicsTick)
        {
            if (mission == null || mission.runner == null) return;
            if (mission.runner.IsTerminal)
            {
                SyncMissionStatus(mission, physicsTick);
                return;
            }
            double targetRadius = ComputeTargetRadius(mission.spec);
            int targetBody = mission.spec?.target?.bodyId ?? -1;
            FlightProgramContext main = SafeRead(new FlightStateReadRequest
            {
                groupId = mission.mainGroupId, physicsTick = physicsTick, targetBodyId = targetBody, targetRadiusMeters = targetRadius
            });
            main.stageSeparationCount = mission.runner.stageSeparationCount;
            var bodyContexts = new Dictionary<int, FlightProgramContext>();
            if (mission.runner.bodies != null)
            {
                for (int i = 0; i < mission.runner.bodies.Count; i++)
                {
                    FlightSeparatedBodyState? b = mission.runner.bodies[i];
                    if (b == null || b.programFinished) continue;
                    FlightProgramContext ctx = SafeRead(new FlightStateReadRequest
                    {
                        groupId = b.bodyId, physicsTick = physicsTick, targetBodyId = targetBody, targetRadiusMeters = double.NaN
                    });
                    ctx.stageSeparationCount = 0;
                    bodyContexts[b.bodyId] = ctx;
                }
            }
            bool mainLost = !main.groupExists || !main.groupActive;
            string lostReason = main.groupExists ? $"编队 G{mission.mainGroupId} 失联（IsActive=false）" : (string.IsNullOrEmpty(main.notes) ? $"编队 G{mission.mainGroupId} 不存在" : main.notes);
            bool orbitFailed = false;
            string orbitFailedReason = "";
            RocketLaunchController? ctrl = Current.Game?.GetComponent<RocketLaunchController>();
            if (ctrl?.RecentLog != null && !main.hasOrbit)
            {
                for (int i = 0; i < ctrl.RecentLog.Count; i++)
                {
                    RocketLaunchController.LaunchLogEntry entry = ctrl.RecentLog[i];
                    if (entry.groupId != mission.mainGroupId) continue;
                    if (entry.outcome == "Destroyed" || entry.outcome == "CircularizeFailed")
                    {
                        orbitFailed = true;
                        orbitFailedReason = $"爬升/入轨失败（{entry.outcome}）：{entry.detail}";
                    }
                    break;
                }
            }
            var input = new FlightProgramTickInput
            {
                physicsTick = physicsTick, mission = mission.spec, main = main, bodyContexts = bodyContexts,
                mainGroupLost = mainLost, mainGroupLostReason = lostReason,
                orbitFailed = orbitFailed, orbitFailedReason = orbitFailedReason
            };
            FlightProgramTickResult tickResult = mission.runner.Tick(mission.spec?.program, input);
            mission.lastMainContext = main;
            mission.lastBodyContexts = bodyContexts;
            mission.lastUpdatePhysicsTick = physicsTick;
            SyncMissionStatus(mission, physicsTick);
            if (tickResult.events.Count > 0 || tickResult.newBodyIds.Count > 0 || tickResult.orbitRecorded)
            {
                // 事件已写入 runner.eventLog；此处只保留同步后的状态说明。
            }
        }

        private FlightProgramContext SafeRead(FlightStateReadRequest request)
        {
            try
            {
                IFlightStateReader reader = StateReader ?? new SpaceGroupFlightStateReader();
                return reader.Read(request) ?? new FlightProgramContext { groupId = request.groupId, physicsTick = request.physicsTick, groupExists = false, groupActive = false };
            }
            catch (Exception e)
            {
                return new FlightProgramContext
                {
                    groupId = request.groupId, physicsTick = request.physicsTick, groupExists = false, groupActive = false,
                    notes = "读取飞行状态异常：" + e.Message
                };
            }
        }

        private static double ComputeTargetRadius(LaunchMissionSpec? spec)
        {
            LaunchMissionTarget? target = spec?.target;
            if (target == null || target.kind != FlightMissionTargetKind.Orbit || target.bodyId < 0) return double.NaN;
            CelestialBodyManager? mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            CelestialBodyInfo? body = mgr?.GetBodyById(target.bodyId);
            double bodyRadius = body?.radius ?? SpaceConstants.PlanetRadiusMeters;
            return target.EffectiveRadiusMeters(bodyRadius);
        }

        private void SyncMissionStatus(LaunchMission mission, double physicsTick)
        {
            FlightMissionControlState state = mission.runner.controlState;
            if (state == FlightMissionControlState.Completed)
            {
                mission.status = LaunchMissionStatus.Completed;
                if (mission.endedPhysicsTick < 0) mission.endedPhysicsTick = physicsTick;
            }
            else if (state == FlightMissionControlState.Failed)
            {
                mission.status = LaunchMissionStatus.Failed;
                if (mission.endedPhysicsTick < 0) mission.endedPhysicsTick = physicsTick;
            }
            else if (state == FlightMissionControlState.Cancelled)
            {
                mission.status = LaunchMissionStatus.Cancelled;
                if (mission.endedPhysicsTick < 0) mission.endedPhysicsTick = physicsTick;
            }
            else
            {
                mission.status = LaunchMissionStatus.Running;
            }
            mission.statusMessage = mission.runner.lastStatus ?? "";
        }

        /// <summary>任务状态摘要（调试/管理界面用）。</summary>
        public static string Describe(LaunchMission? mission)
        {
            if (mission == null) return "无任务";
            var sb = new System.Text.StringBuilder();
            sb.Append($"M{mission.missionId}「{mission.spec.missionName}」 status={mission.status} 控制={FlightOutcomeRules.Describe(mission.runner.controlState)}");
            sb.Append($" craft=#{mission.spec.craftId} group=G{mission.mainGroupId} t={mission.runner.missionTimeSeconds:F1}s");
            sb.Append(" ｜ " + mission.runner.results.Describe());
            if (mission.runner.bodies.Count > 0)
            {
                sb.Append($" ｜ 分离体 {mission.runner.bodies.Count}：");
                for (int i = 0; i < mission.runner.bodies.Count; i++)
                {
                    FlightSeparatedBodyState b = mission.runner.bodies[i];
                    if (i > 0) sb.Append("，");
                    sb.Append($"G{b.bodyId} 能力={CraftCapabilityRules.Describe(b.capabilities)} 程序={b.programId}({(b.programFinished ? "完成" : "运行")})");
                }
            }
            return sb.ToString();
        }
    }
}

