using System;
using System.Collections.Generic;
using System.Linq;
using NFexp.Ground;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace NFexp.Launch;

/// <summary>返航阻断原因（code 供测试/界面分类；message 给玩家可执行说明）。</summary>
public sealed class ReturnBlocker
{
    public string code = "";
    public string message = "";
}

/// <summary>一次返航可得性判定结果（只读；ok = 无阻断）。</summary>
public sealed class ReturnReadiness
{
    public List<ReturnBlocker> blockers = new();
    public bool ok => blockers.Count == 0;
    public string Summary => blockers.Count == 0 ? "" : string.Join("；", blockers.Select(b => b.message));
    public bool Has(string code)
    {
        for (int i = 0; i < blockers.Count; i++)
            if (blockers[i] != null && string.Equals(blockers[i].code, code, StringComparison.Ordinal)) return true;
        return false;
    }
    public void Add(string code, string message) => blockers.Add(new ReturnBlocker { code = code ?? "", message = message ?? "" });
}

/// <summary>
/// 返航对象的只读事实快照（不引用 Verse 对象，便于纯测试）：真实来船身份、脱离状态、控制、
/// 目标殖民地、余油与再入/回收设备。运行期由 TransportReturnService.BuildFacts 从真实对象汇总。
/// </summary>
public sealed class ReturnCandidateFacts
{
    public int craftId = -1;
    public int targetMapId = -1;
    public bool craftExists;
    public bool ownedByPlayer;
    public bool craftReady;
    /// <summary>true = 船籍没有独立地图（无图来船，乘员/物资由 CraftCrewHold 真实持有）。</summary>
    public bool mapless;
    /// <summary>true = 没有活跃停靠关系 / 挂载关系 / 站内作业。</summary>
    public bool detached;
    public bool entityPresent;
    public bool groupActive;
    public bool landed;
    public bool hasOrbit;
    public int bodyId = -1;
    public int targetBodyId = -1;
    public bool targetValid;
    public bool targetRecoverySite;
    public bool hasControl;
    public bool hasReentryEquipment;
    public bool hasMobility;
    public double availableDeltaV;
    public double requiredDeltaV;
}

/// <summary>
/// 安全返场契约（T9）：把返回对象从“试验段 LaunchRecord”切换到已脱离的真实来船（craftId）。
/// 复用 ReturnPlanner / LandingGuidance / RocketReturn 的制导与着陆证据；这里只做可得性判定与预算：
/// 控制、目标、余油、再入与回收设备缺一不可；仍停靠时可先展示其它不可返航原因（分离前原因）。
/// 不把运输艇当成试验型号，也不为返航填报任何科研奖励。
/// </summary>
public static class ReturnContract
{
    /// <summary>离轨制动 Δv 设计值（与再入试验共用口径）。</summary>
    public const double DeorbitDvMps = 220.0;
    /// <summary>再入滑行段修正预留（m/s）。</summary>
    public const double TrimReserveMps = 15.0;
    /// <summary>末段动力着陆开始高度（m，大气稠密段；与 ReentryFlightService 同口径）。</summary>
    public const double BrakeStartAltitudeMeters = 20000.0;
    /// <summary>驾驶员/物资着陆目标接地速度（m/s，与 LandingGuidance 试验段同口径）。</summary>
    public const double TouchdownSpeedMps = ReentryFlightService.TouchdownGroundSpeedMps;
    /// <summary>真实来船的有效阻力面积估算（m²；仅用于预报，实际受力仍由 PFL 按实时姿态计算）。</summary>
    public const double ReturnArea = 40.0;
    /// <summary>有效在轨最低高度（m）：离表面太近不算真实在轨。与 T3 站体部署口径一致。</summary>
    public const double MinOrbitAltitudeMeters = 1000.0;

    /// <summary>可用 Δv（火箭方程，真实干重/余油/比冲换算的排气速度）。参数不全显式返回 0（后续判 low-fuel）。</summary>
    public static double AvailableDeltaV(double dryMassKg, double fuelMassKg, double exhaustVelocity)
    {
        if (!(dryMassKg > 0) || !(fuelMassKg > 0) || !(exhaustVelocity > 0) ||
            !double.IsFinite(dryMassKg) || !double.IsFinite(fuelMassKg) || !double.IsFinite(exhaustVelocity)) return 0.0;
        double ratio = (dryMassKg + fuelMassKg) / dryMassKg;
        if (!(ratio > 0) || !double.IsFinite(ratio)) return 0.0;
        double dv = exhaustVelocity * Math.Log(ratio);
        return double.IsFinite(dv) && dv > 0 ? dv : 0.0;
    }

    /// <summary>
    /// 末段动力着陆预算（m/s）：从 BrakeStartAltitudeMeters 自由下落速度到目标接地速度，按真实净减速度
    /// 0.8·(a−g) 估算（与 LandingGuidance.PlanImpulse 的保守系数同口径）。推重比不足/参数非法返回 +∞
    /// （表示无法软着陆，余油判定必然失败，不静默给默认值）。
    /// </summary>
    public static double LandingBudget(double gravity, double fullAcceleration,
        double brakeStartAltitudeMeters = BrakeStartAltitudeMeters, double touchdownSpeed = TouchdownSpeedMps)
    {
        if (!(brakeStartAltitudeMeters > 0) || !(touchdownSpeed > 0) || !(gravity >= 0) ||
            !double.IsFinite(gravity) || !double.IsFinite(fullAcceleration) || !(fullAcceleration > gravity))
            return double.PositiveInfinity;
        double net = 0.8 * (fullAcceleration - gravity);
        if (!(net > 0)) return double.PositiveInfinity;
        double v0 = Math.Sqrt(2.0 * gravity * brakeStartAltitudeMeters + touchdownSpeed * touchdownSpeed);
        double dv = (v0 - touchdownSpeed) * (1.0 + gravity / net);
        return double.IsFinite(dv) && dv >= 0 ? dv : double.PositiveInfinity;
    }

    /// <summary>完成返航所需总 Δv：离轨制动 + 滑行修正预留 + 末段着陆预算。不可着陆 ⇒ +∞。</summary>
    public static double RequiredDeltaV(double gravity, double fullAcceleration)
        => DeorbitDvMps + TrimReserveMps + LandingBudget(gravity, fullAcceleration);

    /// <summary>
    /// 可得性判定：按真实条件顺序检查，首个硬失败即返回；still-docked 只在真正执行时算阻断，
    /// requireDetached=false 用于分离前展示——仍会把缺控制/缺返场设备/无目标/余油不足等原因提前列出。
    /// </summary>
    public static ReturnReadiness Evaluate(ReturnCandidateFacts? facts, bool requireDetached)
    {
        var result = new ReturnReadiness();
        if (facts == null) { result.Add("missing-facts", "缺少返航判定输入。"); return result; }
        if (!facts.craftExists) { result.Add("missing-craft", $"找不到返航航天器 #{facts.craftId}。"); return result; }
        if (!facts.ownedByPlayer) { result.Add("not-owned", "返航航天器不归玩家控制。"); return result; }
        if (!facts.craftReady) { result.Add("not-ready", "返航航天器当前状态不可返航（未完工/已销毁/已并入/已落地）。"); return result; }
        if (!facts.mapless) { result.Add("on-map", "返航对象是带独立地图的站体/飞船；安全返场只处理已脱离的无图真实来船。"); return result; }
        if (requireDetached && !facts.detached)
            result.Add("still-docked", "仍停靠/挂接或在站作业中，不能直接返航；请先在停靠列表执行单船离站。");
        if (!facts.entityPresent) { result.Add("no-entity", "返航船籍没有对应的真实实体/编队。"); return result; }
        if (!facts.groupActive || facts.landed || !facts.hasOrbit || facts.bodyId < 0)
        {
            result.Add("no-orbit", "返航对象没有真实在轨状态（未入轨/已落地/编队失活/高度不足）。");
            return result;
        }
        if (!facts.hasControl)
        {
            result.Add("no-control", "返航对象没有可用控制通道（需要自主或远程控制能力；远程还需在联）。");
            return result;
        }
        if (!facts.hasMobility) { result.Add("no-mobility", "返航对象没有实际推进能力（Mobility）。"); return result; }
        if (!facts.hasReentryEquipment)
        {
            result.Add("no-reentry-equipment", "返航对象缺少再入热防护/返场回收设备（Recovery 能力，例如返场设备舱）。");
            return result;
        }
        if (!facts.targetValid || facts.targetBodyId != facts.bodyId)
        {
            result.Add("no-target", "返航目标无效或与当前参考天体不一致（需要本天体的玩家殖民地且有回收工位的图）。");
            return result;
        }
        if (!facts.targetRecoverySite) { result.Add("no-recovery-site", "返航目标地图没有回收工位（发射工位/接收场）。"); return result; }
        if (facts.requiredDeltaV <= 0 || !double.IsFinite(facts.requiredDeltaV) || !double.IsFinite(facts.availableDeltaV)
            || !(facts.availableDeltaV > facts.requiredDeltaV))
        {
            result.Add("low-fuel", $"余油不足：可用 Δv {facts.availableDeltaV:0} m/s，完成离轨与着陆需 {facts.requiredDeltaV:0} m/s。");
            return result;
        }
        return result;
    }
}

/// <summary>着陆交接计划（只读快照；对象仍是真实 Thing，不复制）。</summary>
public sealed class ReturnHandoffPlan
{
    public int craftId = -1;
    public int targetMapId = -1;
    public IntVec3 cell = IntVec3.Invalid;
    public List<int> thingIds = new();
    public List<int> crewIds = new();
    public List<int> itemIds = new();
    /// <summary>真实对象引用（仅运行期；不序列化；用于交接后按对象身份核对）。</summary>
    public List<Thing> objects = new();
    public int crewCount;
    public int itemCount;
    public int totalStackCount;
}

/// <summary>着陆交接凭据：只有全部预期对象都唯一出现在目标图且舱内清空，才允许清理飞行对象。</summary>
public sealed class ReturnHandoffReceipt
{
    public bool confirmed;
    public int deliveredPawns;
    public int deliveredItems;
    public List<int> missingIds = new();
    public List<int> stillOnShip = new();
    public List<int> duplicatedIds = new();
    public string reason = "";
}

/// <summary>
/// 着陆交接核对（T9 验收：带回同一名乘员和同一批物资）。按真实 thingIDNumber 核对，
/// 不按名称/数量猜测；缺件、仍在船里、重复出现都拒绝确认，调用方因此不得清理飞行对象。
/// </summary>
public static class ReturnHandoffPlanner
{
    public static bool TryPlan(CraftCrewHold? hold, int craftId, int targetMapId, IntVec3 cell,
        out ReturnHandoffPlan plan, out string error)
    {
        plan = new ReturnHandoffPlan();
        error = "";
        if (craftId < 0) { error = "返航船籍无效。"; return false; }
        if (targetMapId < 0) { error = "返航目标地图无效。"; return false; }
        if (!cell.IsValid) { error = "返航接收格无效。"; return false; }
        plan.craftId = craftId;
        plan.targetMapId = targetMapId;
        plan.cell = cell;
        if (hold?.contents == null) return true;
        foreach (Thing t in hold.contents)
        {
            if (t == null) continue;
            plan.thingIds.Add(t.thingIDNumber);
            plan.objects.Add(t);
            if (t is Pawn) { plan.crewIds.Add(t.thingIDNumber); plan.crewCount++; }
            else { plan.itemIds.Add(t.thingIDNumber); plan.itemCount++; }
            plan.totalStackCount += t.stackCount;
        }
        return true;
    }

    public static ReturnHandoffReceipt Verify(ReturnHandoffPlan plan, IEnumerable<int> deliveredOnTarget, IEnumerable<int> remainingInHold)
    {
        var receipt = new ReturnHandoffReceipt();
        if (plan == null) { receipt.reason = "缺少交接计划。"; return receipt; }
        var delivered = new Dictionary<int, int>();
        if (deliveredOnTarget != null)
            foreach (int id in deliveredOnTarget)
                delivered[id] = delivered.TryGetValue(id, out int seen) ? seen + 1 : 1;
        var remaining = new HashSet<int>();
        if (remainingInHold != null)
            foreach (int id in remainingInHold) remaining.Add(id);
        foreach (int id in plan.thingIds)
        {
            if (!delivered.TryGetValue(id, out int count) || count == 0) receipt.missingIds.Add(id);
            else if (count > 1) receipt.duplicatedIds.Add(id);
            if (remaining.Contains(id)) receipt.stillOnShip.Add(id);
        }
        receipt.deliveredPawns = plan.crewIds.Count(id => delivered.TryGetValue(id, out int n) && n == 1 && !remaining.Contains(id));
        receipt.deliveredItems = plan.itemIds.Count(id => delivered.TryGetValue(id, out int n) && n == 1 && !remaining.Contains(id));
        bool clean = receipt.missingIds.Count == 0 && receipt.stillOnShip.Count == 0 && receipt.duplicatedIds.Count == 0;
        receipt.confirmed = clean;
        if (!clean)
        {
            var why = new List<string>();
            if (receipt.missingIds.Count > 0) why.Add("目标图缺少对象 " + string.Join(",", receipt.missingIds));
            if (receipt.stillOnShip.Count > 0) why.Add("仍在船内 " + string.Join(",", receipt.stillOnShip));
            if (receipt.duplicatedIds.Count > 0) why.Add("目标图重复出现 " + string.Join(",", receipt.duplicatedIds));
            receipt.reason = string.Join("；", why);
        }
        return receipt;
    }

    /// <summary>只有凭据确认接收才允许清理飞行对象（编队/船籍在飞状态）。</summary>
    public static bool CanCleanup(ReturnHandoffReceipt? receipt) => receipt != null && receipt.confirmed;
}

/// <summary>返航失败原因（决定真实损毁与现有回收规则）。</summary>
public enum ReturnFailureCause
{
    Crashed = 0,
    Lost = 1,
    MissedHome = 2,
    Cancelled = 3
}

/// <summary>一次返航失败的结算：是否交接、是否销毁舱内真实内容、是否销毁编队/船籍、是否给科研数据。</summary>
public sealed class ReturnFailureSettlement
{
    public ReturnFailureCause cause;
    /// <summary>失败绝不交接（禁止把未回收对象当作已带回）。</summary>
    public bool handoffAllowed;
    public bool destroyHoldContents;
    public bool destroyGroup;
    public bool craftLost;
    /// <summary>返航失败不提交任何航天活动，数据恒为 0。</summary>
    public double dataGain;
    public int lostPawns;
    public int lostItems;
    public string reason = "";
}

/// <summary>
/// 失败按真实损毁与现有回收规则结算：撞击/失联 → 舱内乘员与物资随船损毁（不凭空复制幸存者），
/// 不交接、不填科研奖励；异地安全着陆 → 任务失败但不移交、不清空真实容器（人/物仍在船上）；
/// 未离轨即取消 → 不损毁。
/// </summary>
public static class ReturnFailureRules
{
    public static ReturnFailureSettlement Settle(ReturnFailureCause cause, CraftCrewHold? hold, string reason)
    {
        var result = new ReturnFailureSettlement { cause = cause, handoffAllowed = false, dataGain = 0.0, reason = reason ?? "" };
        bool destroys = cause == ReturnFailureCause.Crashed || cause == ReturnFailureCause.Lost;
        result.destroyHoldContents = destroys;
        result.destroyGroup = destroys;
        result.craftLost = destroys;
        if (destroys && hold?.contents != null)
        {
            foreach (Thing t in hold.contents)
            {
                if (t == null) continue;
                if (t is Pawn) result.lostPawns++;
                else result.lostItems++;
            }
        }
        return result;
    }
}

/// <summary>一次真实来船返航任务的持久化状态（往返全部由 TransportReturnService 推进）。</summary>
public sealed class TransportReturnState : IExposable
{
    public int returnId = -1;
    public int craftId = -1;
    public int targetMapId = -1;
    public int homeTileId = -1;
    public int bodyId = -1;
    public int groupId = -1;
    public int entityId = -1;
    /// <summary>0=等待圆轨/返场窗口 1=离轨制动 2=再入滑行/修正 3=末段着陆制动 4=已接地待交接 5=结束。</summary>
    public int phase;
    public double departureTick = -1;
    public double departureBank;
    public double nextTrimTick;
    public double lastTick = -1;
    public double lastAltitudeMeters;
    public double lastFuelKg;
    public double startedTick;
    public double homeExtentSquared;
    public bool orbitAchieved;
    public bool safeReturn;
    public bool contactConfirmed;
    public bool handoffConfirmed;
    public int contactTileId = -1;
    public bool missedHome;
    public double crashSpeedMps = -1;
    public int handedPawns;
    public int handedItems;
    public string failureReason = "";
    public string note = "";

    public bool Active => phase >= 0 && phase < TransportReturnService.PhaseFinished;

    public void ExposeData()
    {
        Scribe_Values.Look(ref returnId, "nfRetT9Id", -1);
        Scribe_Values.Look(ref craftId, "nfRetT9Craft", -1);
        Scribe_Values.Look(ref targetMapId, "nfRetT9Map", -1);
        Scribe_Values.Look(ref homeTileId, "nfRetT9HomeTile", -1);
        Scribe_Values.Look(ref bodyId, "nfRetT9Body", -1);
        Scribe_Values.Look(ref groupId, "nfRetT9Group", -1);
        Scribe_Values.Look(ref entityId, "nfRetT9Entity", -1);
        Scribe_Values.Look(ref phase, "nfRetT9Phase", 0);
        Scribe_Values.Look(ref departureTick, "nfRetT9Departure", -1d);
        Scribe_Values.Look(ref departureBank, "nfRetT9Bank", 0d);
        Scribe_Values.Look(ref nextTrimTick, "nfRetT9NextTrim", 0d);
        Scribe_Values.Look(ref lastTick, "nfRetT9LastTick", -1d);
        Scribe_Values.Look(ref lastAltitudeMeters, "nfRetT9LastAlt", 0d);
        Scribe_Values.Look(ref lastFuelKg, "nfRetT9LastFuel", 0d);
        Scribe_Values.Look(ref startedTick, "nfRetT9Started", 0d);
        Scribe_Values.Look(ref homeExtentSquared, "nfRetT9Extent", 0d);
        Scribe_Values.Look(ref orbitAchieved, "nfRetT9Orbit", false);
        Scribe_Values.Look(ref safeReturn, "nfRetT9Safe", false);
        Scribe_Values.Look(ref contactConfirmed, "nfRetT9Contact", false);
        Scribe_Values.Look(ref handoffConfirmed, "nfRetT9Handoff", false);
        Scribe_Values.Look(ref contactTileId, "nfRetT9ContactTile", -1);
        Scribe_Values.Look(ref missedHome, "nfRetT9Missed", false);
        Scribe_Values.Look(ref crashSpeedMps, "nfRetT9Crash", -1d);
        Scribe_Values.Look(ref handedPawns, "nfRetT9Pawns", 0);
        Scribe_Values.Look(ref handedItems, "nfRetT9Items", 0);
        Scribe_Values.Look(ref failureReason, "nfRetT9Fail", "");
        Scribe_Values.Look(ref note, "nfRetT9Note", "");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            failureReason ??= "";
            note ??= "";
        }
    }
}

/// <summary>
/// T9 安全返场服务（真实来船）：以已脱离的无图来船（craftId）为返回对象，复用 RocketReturn/ReturnPlanner/
/// LandingGuidance 的离轨窗口、再入修正与末段制动；落地后经 CraftCrewContainmentService.Unload 把真实 Pawn/物品
/// 交给目标图，按 ReturnHandoffPlanner 核对接收凭据后才清理编队与在飞状态。失败由 ReturnFailureRules 结算，
/// 绝不向航天账本提交奖励、绝不复制幸存者。
/// </summary>
public sealed class TransportReturnService : GameComponent
{
    public const int MaxHistory = 64;
    public const int PhaseWaitOrbit = 0;
    public const int PhaseDeorbitBurn = 1;
    public const int PhaseCoast = 2;
    public const int PhaseLandingBrake = 3;
    public const int PhaseAwaitingHandoff = 4;
    public const int PhaseFinished = 5;

    static TransportReturnService()
    {
        UI.StationOperationsRules.EnsureRegistered();
    }

    private List<TransportReturnState> returns = new();
    private int nextReturnId = 1;
    private SpaceGameComp? observedSpace;

    public TransportReturnService(Game game) { }

    public static TransportReturnService? Instance => Current.Game?.GetComponent<TransportReturnService>();

    public static TransportReturnService Require()
    {
        Game? game = Current.Game;
        if (game == null) throw new InvalidOperationException("TransportReturnService requires Current.Game.");
        TransportReturnService? service = game.GetComponent<TransportReturnService>();
        if (service == null)
        {
            service = new TransportReturnService(game);
            game.components.Add(service);
        }
        return service;
    }

    public IReadOnlyList<TransportReturnState> Returns => returns;

    public TransportReturnState? FindActive(int craftId)
    {
        for (int i = returns.Count - 1; i >= 0; i--)
            if (returns[i] != null && returns[i].craftId == craftId && returns[i].Active) return returns[i];
        return null;
    }

    public TransportReturnState? FindByCraft(int craftId)
    {
        for (int i = returns.Count - 1; i >= 0; i--)
            if (returns[i] != null && returns[i].craftId == craftId) return returns[i];
        return null;
    }

    public TransportReturnState? FindById(int returnId)
    {
        for (int i = 0; i < returns.Count; i++)
            if (returns[i] != null && returns[i].returnId == returnId) return returns[i];
        return null;
    }

    /// <summary>可得性判定（纯事实由真实对象汇总；requireDetached=false 用于分离前展示）。</summary>
    public ReturnReadiness Evaluate(int craftId, int targetMapId, bool requireDetached = true)
        => Evaluate(craftId, targetMapId, requireDetached, PlayerFactionId());

    /// <summary>可得性判定（显式玩家阵营 ID；测试/离线工具用同一入口，不猜玩家阵营）。</summary>
    public ReturnReadiness Evaluate(int craftId, int targetMapId, bool requireDetached, int playerFactionId)
        => ReturnContract.Evaluate(BuildFacts(craftId, targetMapId, playerFactionId), requireDetached);

    /// <summary>分离前原因展示：与真正执行同一套判定，只是不把“仍停靠”算成不可返航原因。</summary>
    public ReturnReadiness PreSeparationReadiness(int craftId, int targetMapId) => Evaluate(craftId, targetMapId, false);
    public ReturnReadiness PreSeparationReadiness(int craftId, int targetMapId, int playerFactionId) => Evaluate(craftId, targetMapId, false, playerFactionId);

    /// <summary>当前玩家阵营 ID：从真实 World 的阵营管理器读取（无游戏/无世界 ⇒ -1，随后判定报 not-owned，不猜）。</summary>
    public static int PlayerFactionId()
    {
        World? world = Current.Game?.World;
        Faction? player = world?.factionManager?.OfPlayer;
        return player != null ? player.loadID : -1;
    }

    /// <summary>从真实游戏对象汇总返航事实（不读历史订单推断；目标图未加载即无目标）。</summary>
    public ReturnCandidateFacts BuildFacts(int craftId, int targetMapId) => BuildFacts(craftId, targetMapId, PlayerFactionId());

    public ReturnCandidateFacts BuildFacts(int craftId, int targetMapId, int playerFactionId)
    {
        var facts = new ReturnCandidateFacts { craftId = craftId, targetMapId = targetMapId };
        CraftRegistry? registry = CraftRegistry.Instance;
        SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
        CelestialBodyManager? manager = Current.Game?.GetComponent<CelestialBodyManager>();
        CraftRecord? craft = registry?.Get(craftId);
        facts.craftExists = craft != null;
        if (craft == null) return facts;
        facts.ownedByPlayer = playerFactionId >= 0 && craft.factionId == playerFactionId;
        facts.craftReady = craft.state is not (CraftState.Designing or CraftState.UnderConstruction or CraftState.Destroyed
            or CraftState.Merged or CraftState.Landed);
        facts.mapless = craft.mapId < 0;
        bool docked = CraftDockingLedger.Instance?.FindAll(craftId).Any(r => r != null) == true;
        bool working = AerospaceGroundService.Instance?.orbitalJobs.Any(j => j != null && j.Has(craftId)) == true;
        bool mounted = CraftMountService.Instance?.FindActiveForChild(craftId) != null;
        facts.detached = !docked && !working && !mounted;
        SpaceEntity? entity = craft.entityId >= 0 && sg != null ? sg.GetEntityById(craft.entityId) : null;
        SpaceEntityGroup? group = craft.groupId >= 0 && sg != null ? sg.GetGroupById(craft.groupId) : null;
        facts.entityPresent = entity != null && group != null && entity.GroupId == group.GroupId && group.ContainsEntity(craft.entityId);
        if (group != null && sg != null)
        {
            facts.groupActive = group.IsActive;
            facts.landed = group.landed;
            facts.bodyId = group.CelestialBodyId;
            double surface = facts.bodyId >= 0 ? sg.GetBodySurfaceRadius(facts.bodyId) : 0.0;
            double r = group.positionBody.magnitude;
            facts.hasOrbit = group.IsActive && !group.landed && facts.bodyId >= 0 && surface > 0 && r > 0
                && r - surface > ReturnContract.MinOrbitAltitudeMeters;
            if (facts.hasOrbit)
            {
                IPropulsionSource? src = sg.GetGroupPropulsionSource(group);
                double dry = 0.0, flow = 0.0, thrust = 0.0;
                foreach (int id in group.GetEntityIds()) dry += sg.GetEntityById(id)?.TotalMass ?? 0.0;
                if (src != null)
                    for (int i = 0; i < src.Networks.Count; i++) { flow += src.Networks[i].MassFlow; thrust += src.Networks[i].Thrust; }
                double fuel = src?.TotalPropellantMass ?? 0.0;
                double exhaust = flow > 0 ? thrust / flow : 0.0;
                facts.availableDeltaV = ReturnContract.AvailableDeltaV(dry, fuel, exhaust);
                double gravity = sg.GetBodyGM(facts.bodyId) / (r * r);
                double accel = dry + fuel > 0 ? thrust / (dry + fuel) : 0.0;
                facts.requiredDeltaV = ReturnContract.RequiredDeltaV(gravity, accel);
                facts.hasMobility = thrust > 0 && flow > 0;
            }
        }
        CraftCapabilities caps = CraftCapabilityService.Evaluate(craft).capabilities;
        facts.hasMobility = facts.hasMobility || (caps & CraftCapabilities.Mobility) != 0;
        facts.hasReentryEquipment = (caps & CraftCapabilities.Recovery) != 0;
        CraftContactState contact = CraftControlService.Instance?.GetContactState(craftId) ?? CraftContactState.Unknown;
        var control = new CraftControlFacts
        {
            craftId = craftId, exists = true, kind = craft.kind, state = craft.state,
            playerOwned = facts.ownedByPlayer, hasLocalMap = craft.mapId >= 0,
            capabilities = caps, contact = contact, phase = CraftControlPhase.Landing
        };
        facts.hasControl = CraftControlRules.EvaluateAutonomous(control).allowed || CraftControlRules.EvaluateRemote(control).allowed;
        Map? target = CraftRegistry.FindMap(targetMapId);
        if (target != null && target.Tile.Valid && facts.bodyId >= 0 && manager != null)
        {
            PlanetLayer? layer = GetSurfaceState.GetLayerForBody(manager, facts.bodyId);
            facts.targetValid = target.IsPlayerHome && layer != null && target.Tile.Layer == layer;
            facts.targetBodyId = facts.targetValid ? facts.bodyId : -1;
            facts.targetRecoverySite = facts.targetValid && MapCompCache.PadsOnMap(target).Count > 0;
        }
        return facts;
    }

    /// <summary>可选的返航目标图：本天体、玩家殖民地、有回收工位（发射工位）的已加载地图；按 mapId 稳定排序。</summary>
    public List<Map> FindTargetMaps(int craftId)
    {
        var list = new List<Map>();
        CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
        SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
        CelestialBodyManager? manager = Current.Game?.GetComponent<CelestialBodyManager>();
        if (craft == null || sg == null || manager == null || craft.groupId < 0) return list;
        SpaceEntityGroup? group = sg.GetGroupById(craft.groupId);
        if (group == null || group.CelestialBodyId < 0) return list;
        PlanetLayer? layer = GetSurfaceState.GetLayerForBody(manager, group.CelestialBodyId);
        if (layer == null || Find.Maps == null) return list;
        foreach (Map map in Find.Maps)
        {
            if (map == null || !map.IsPlayerHome || !map.Tile.Valid || map.Tile.Layer != layer) continue;
            if (MapCompCache.PadsOnMap(map).Count == 0) continue;
            list.Add(map);
        }
        list.Sort((a, b) => a.uniqueID.CompareTo(b.uniqueID));
        return list;
    }

    /// <summary>启动真实来船返航：再次按当前真实状态校验（含已脱离）；失败不创建状态、不动对象。</summary>
    public bool TryBegin(int craftId, int targetMapId, out TransportReturnState? state, out string reason)
        => TryBegin(craftId, targetMapId, PlayerFactionId(), out state, out reason);

    public bool TryBegin(int craftId, int targetMapId, int playerFactionId, out TransportReturnState? state, out string reason)
    {
        state = null;
        reason = "";
        if (FindActive(craftId) != null) { reason = $"航天器 #{craftId} 已有进行中的返航任务。"; return false; }
        ReturnReadiness ready = Evaluate(craftId, targetMapId, requireDetached: true, playerFactionId);
        if (!ready.ok) { reason = ready.Summary; return false; }
        CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
        SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
        Map? target = CraftRegistry.FindMap(targetMapId);
        SpaceEntityGroup? group = craft != null && sg != null && craft.groupId >= 0 ? sg.GetGroupById(craft.groupId) : null;
        if (craft == null || sg == null || target == null || group == null)
        {
            reason = "缺少船籍/太空宿主/目标地图/返航编队，无法启动返航。";
            return false;
        }
        double tick = TimeScaleManager.GetPhysicsTickSafe();
        state = new TransportReturnState
        {
            returnId = nextReturnId++, craftId = craftId, targetMapId = targetMapId, homeTileId = target.Tile,
            bodyId = group.CelestialBodyId, groupId = group.GroupId, entityId = craft.entityId,
            phase = PhaseWaitOrbit, startedTick = tick,
            homeExtentSquared = RocketReturn.TileExtentSquared(target.Tile),
            note = $"安全返场：真实来船 #{craftId}，目标地图 {targetMapId}（地块 {(int)target.Tile}）"
        };
        returns.Add(state);
        TrimHistory();
        Log.Message($"[NFexp·返航] 启动：航天器 #{craftId} → 地图 {targetMapId}（地块 {(int)target.Tile}），编队 G{group.GroupId}。");
        return true;
    }

    /// <summary>
    /// 落地交接（可重试/幂等）：把真实 Pawn/物品从无图容纳舱卸载到目标图可站立接收格，
    /// 逐 ID 核对全部到达且舱内清空后才清理编队与在飞船籍；任何缺件/未加载/失败都保留编队与对象。
    /// </summary>
    public bool TryCompleteHandoff(TransportReturnState state, out string reason)
    {
        reason = "";
        if (state == null) { reason = "返航状态为空。"; return false; }
        if (state.handoffConfirmed) { reason = "交接已完成。"; return true; }
        CraftRecord? craft = CraftRegistry.Instance?.Get(state.craftId);
        if (craft == null) { reason = $"返航船籍 #{state.craftId} 不存在，不能交接。"; state.failureReason = reason; return false; }
        Map? map = CraftRegistry.FindMap(state.targetMapId);
        if (map == null) { reason = "返航目标地图未加载，无法交接乘员与物资；编队保留待重试。"; state.failureReason = reason; return false; }
        var pads = MapCompCache.PadsOnMap(map);
        if (pads.Count == 0) { reason = "返航目标地图没有回收工位（发射工位），不能安全交接。"; state.failureReason = reason; return false; }
        pads.Sort((a, b) => a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber));
        IntVec3 origin = pads[0].parent.Position;
        if (!CellFinder.TryFindRandomCellNear(origin, map, 12, c => c.Standable(map) && !c.Fogged(map), out IntVec3 receive))
        {
            reason = "返航目标工位附近找不到可站立的接收格，不能安全交接。";
            state.failureReason = reason;
            return false;
        }
        CraftCrewContainmentService? containment = CraftCrewContainmentService.Instance;
        CraftCrewHold? hold = containment?.FindHold(state.craftId);
        if (!ReturnHandoffPlanner.TryPlan(hold, state.craftId, map.uniqueID, receive, out ReturnHandoffPlan plan, out string planWhy))
        {
            reason = planWhy;
            state.failureReason = reason;
            return false;
        }
        if (hold != null && hold.contents.Count > 0)
        {
            if (containment == null) { reason = "缺少 CraftCrewContainmentService，无法交接真实乘员与物资。"; state.failureReason = reason; return false; }
            // 逐件从真实容纳舱取出并直接按原对象生成到目标图（不与既有堆叠合并，保留原 Thing/thingIDNumber 身份）；
            // 任一对象放置失败则把本次已放置对象全部退回容器（原子交接，不丢不复制、不留下半批）。
            var snapshot = new List<Thing>();
            foreach (Thing t in hold.contents) if (t != null) snapshot.Add(t);
            var placedObjects = new List<Thing>();
            bool RollbackPlaced()
            {
                bool allBack = true;
                for (int i = placedObjects.Count - 1; i >= 0; i--)
                {
                    Thing p = placedObjects[i];
                    if (p == null) continue;
                    try { if (p.Spawned) p.DeSpawn(DestroyMode.Vanish); } catch (Exception e) { allBack = false; Log.Error("[NFexp·返航] 交接回滚：撤下已放置对象异常：" + e.Message); }
                    try { if (!p.Destroyed && !hold.contents.Contains(p) && !hold.contents.TryAdd(p, false)) { allBack = false; Log.Error($"[NFexp·返航] 交接回滚：对象 {p.thingIDNumber} 未能放回容器，需人工核对。"); } }
                    catch (Exception e) { allBack = false; Log.Error("[NFexp·返航] 交接回滚：放回容器异常：" + e.Message); }
                }
                return allBack;
            }
            foreach (Thing t in snapshot)
            {
                if (!hold.contents.Contains(t)) continue;
                CrewContainmentResult removed = containment.TryRemove(state.craftId, t);
                if (!removed.success)
                {
                    bool rolledBack = RollbackPlaced();
                    state.failureReason = "交接未完成：" + removed.message + (rolledBack ? "（本次已放置对象已退回容器）" : "（回滚不完整，需人工核对）");
                    reason = state.failureReason;
                    return false;
                }
                bool placed;
                try
                {
                    if (t is Pawn pawn)
                    {
                        IntVec3 spot = receive;
                        if (!spot.Standable(map) && !CellFinder.TryFindRandomCellNear(receive, map, 8, c => c.Standable(map) && !c.Fogged(map), out spot)) spot = receive;
                        GenSpawn.Spawn(pawn, spot, map, Rot4.South);
                        placed = pawn.Spawned && pawn.Map == map;
                    }
                    else
                    {
                        // 直接按原对象生成在接收格（不与既有堆叠合并，保留原 Thing/thingIDNumber 供凭据核对）。
                        GenSpawn.Spawn(t, receive, map);
                        placed = t.Spawned && t.Map == map;
                    }
                }
                catch (Exception e) { Log.Warning("[NFexp·返航] 交接放置对象异常：" + e.Message); placed = false; }
                if (!placed)
                {
                    bool rolledBack = RollbackPlaced();
                    bool readded = false;
                    try { readded = hold.contents.TryAdd(t, false); } catch { readded = false; }
                    state.failureReason = (readded && rolledBack)
                        ? $"交接未完成：未能把对象 {t.thingIDNumber} 放到目标图，已退回容器待重试。"
                        : $"交接未完成：未能把对象 {t.thingIDNumber} 放到目标图，且回滚不完整，需人工核对。";
                    reason = state.failureReason;
                    return false;
                }
                placedObjects.Add(t);
            }
        }
        var delivered = new List<int>();
        foreach (Thing thing in plan.objects)
        {
            if (thing != null && !thing.Destroyed && thing.Spawned && thing.Map == map) delivered.Add(thing.thingIDNumber);
        }
        var remaining = new List<int>();
        if (hold?.contents != null)
            foreach (Thing t in hold.contents) if (t != null) remaining.Add(t.thingIDNumber);
        ReturnHandoffReceipt receipt = ReturnHandoffPlanner.Verify(plan, delivered, remaining);
        if (!ReturnHandoffPlanner.CanCleanup(receipt))
        {
            state.failureReason = "交接凭据未确认：" + receipt.reason + "；保留返航编队与目标图对象，不清理飞行对象。";
            reason = state.failureReason;
            return false;
        }
        state.handoffConfirmed = true;
        state.handedPawns = receipt.deliveredPawns;
        state.handedItems = receipt.deliveredItems;
        state.phase = PhaseFinished;
        state.failureReason = "";
        craft.state = CraftState.Landed;
        craft.entityId = -1;
        craft.groupId = -1;
        craft.dockedWithCraftId = -1;
        SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
        if (sg != null && sg.GetGroupById(state.groupId) != null)
        {
            try { sg.DestroyGroup(state.groupId, "返航交接完成（乘员与物资已交给目标图）"); }
            catch (Exception e) { Log.Warning("[NFexp·返航] 清理已落地编队异常：" + e.Message); }
        }
        Log.Message($"[NFexp·返航] 航天器 #{state.craftId} 已返航交接：乘员 {receipt.deliveredPawns} 人、物品 {receipt.deliveredItems} 件（全部原对象，凭据已核对）；编队已清理。");
        Messages.Message("NFexp_UI_ReturnDone".Translate(CraftLabel(craft), receipt.deliveredPawns, receipt.deliveredItems).ToString(),
            MessageTypeDefOf.PositiveEvent, false);
        return true;
    }

    private static string CraftLabel(CraftRecord? craft)
        => craft == null ? "返航船" : (string.IsNullOrWhiteSpace(craft.name) ? "#" + craft.craftId : craft.name);

    private void ObserveCrashes(SpaceGameComp? space)
    {
        if (ReferenceEquals(observedSpace, space)) return;
        if (observedSpace != null) observedSpace.GroupCrashed -= RecordCrash;
        observedSpace = space;
        if (space != null) space.GroupCrashed += RecordCrash;
    }

    private void RecordCrash(GroupLandingEvent impact)
    {
        for (int i = 0; i < returns.Count; i++)
        {
            TransportReturnState? state = returns[i];
            if (state == null || !state.Active || state.groupId != impact.groupId) continue;
            if (ReentryFlightService.TryRecordCrash(state, impact)) return;
        }
    }

    public override void GameComponentTick()
    {
        base.GameComponentTick();
        if (Current.Game == null || returns.Count == 0)
        {
            ObserveCrashes(null);
            return;
        }
        SpaceGameComp? sg = Current.Game.GetComponent<SpaceGameComp>();
        if (sg == null) return;
        ObserveCrashes(sg);
        for (int i = returns.Count - 1; i >= 0; i--)
        {
            TransportReturnState? state = returns[i];
            if (state == null || !state.Active) continue;
            try { TickReturn(sg, state); }
            catch (Exception e)
            {
                Log.Error("[NFexp·返航] 控制循环异常：" + e);
                Fail(sg, state, ReturnFailureCause.Lost, "返航控制异常：" + e.Message);
            }
        }
    }

    private void TickReturn(SpaceGameComp sg, TransportReturnState state)
    {
        if (state.crashSpeedMps >= 0)
        {
            Fail(sg, state, ReturnFailureCause.Crashed, $"火箭坠毁，接地速度 {state.crashSpeedMps:0.0} m/s（安全上限 {SpaceConstants.MaxSafeLandingSpeedMps:0} m/s）。");
            return;
        }
        SpaceEntityGroup? group = sg.GetGroupById(state.groupId);
        if (group == null) { Fail(sg, state, ReturnFailureCause.Lost, "返航编队已不存在（坠毁/失联或已被销毁）。"); return; }
        CraftRecord? craft = CraftRegistry.Instance?.Get(state.craftId);
        if (craft == null) { Fail(sg, state, ReturnFailureCause.Lost, $"返航船籍 #{state.craftId} 不存在。"); return; }
        CelestialBodyManager? bodies = Current.Game?.GetComponent<CelestialBodyManager>();
        double tick = TimeScaleManager.GetPhysicsTickSafe();
        DVector3 pos = group.positionBody;
        DVector3 vel = group.velocityBody + group.pendingImpulse;
        double r = pos.magnitude;
        if (r <= 1e-6) { Fail(sg, state, ReturnFailureCause.Lost, "返航编队位置退化（r=0）。"); return; }
        if (group.CelestialBodyId != state.bodyId)
        {
            Fail(sg, state, ReturnFailureCause.Lost, $"返航参考天体改变（{state.bodyId} → {group.CelestialBodyId}），无法按目标返场。");
            return;
        }
        double surface = sg.GetBodySurfaceRadius(state.bodyId);
        double alt = r - surface;
        DVector3 up = pos / r;
        double vRad = DVector3.Dot(vel, up);
        IPropulsionSource? src = sg.GetGroupPropulsionSource(group);
        state.lastTick = tick;
        state.lastAltitudeMeters = alt;
        state.lastFuelKg = src?.TotalPropellantMass ?? 0.0;

        if (group.landed)
        {
            Map? home = CraftRegistry.FindMap(state.targetMapId);
            if (home == null) { state.failureReason = "返航目标地图未加载，无法核对落点与交接；编队保留待重试。"; return; }
            if (!RocketReturn.CheckContact(state, group, home))
            {
                Fail(sg, state, ReturnFailureCause.MissedHome,
                    $"未在目标殖民地着陆（目标 {state.homeTileId}，实际 {state.contactTileId}）；不交接、不复制乘员/物资。");
                return;
            }
            RocketReturn.AcceptTouchdown(state, group);
            if (state.phase != PhaseAwaitingHandoff)
            {
                state.phase = PhaseAwaitingHandoff;
                state.note += $"; PFL safe landing at alt={alt:0.#} m, fuel={state.lastFuelKg:0.#} kg";
                Log.Message($"[NFexp·返航] 航天器 #{state.craftId} PFL 判定安全接地（目标地块={state.homeTileId}），开始交接真实乘员与物资。");
            }
            TryCompleteHandoff(state, out _);
            return;
        }
        if (!group.IsActive) { Fail(sg, state, ReturnFailureCause.Lost, "返航编队失活（IsActive=false）。"); return; }
        if (!group.ContainsEntity(state.entityId)) { Fail(sg, state, ReturnFailureCause.Lost, "返航实体已不在编队中。"); return; }

        double gravity = sg.GetBodyGM(state.bodyId) / (r * r);
        double fullAccel = LandingGuidance.FullAcceleration(sg, group, src);
        double required = ReturnContract.RequiredDeltaV(gravity, fullAccel);

        if (state.phase == PhaseWaitOrbit)
        {
            if (!group.IsCircularOrbit) return;
            state.orbitAchieved = true;
            if (state.departureTick < 0)
            {
                if (!RocketReturn.PlanFor(sg, group, state.bodyId, state.homeTileId, ReturnContract.ReturnArea, bodies, src, tick,
                        out ReturnPlanner planner, out double available))
                {
                    Fail(sg, state, ReturnFailureCause.Cancelled, "无法预报返场窗口（缺少推进/大气/目标或当前不在可返航轨道）；保留在轨飞行器。", keepGroup: true);
                    return;
                }
                double reserve = required - ReturnContract.DeorbitDvMps;
                if (!(available > required) || !(reserve > 0) || !planner.TryWindow(pos, vel, ReturnContract.DeorbitDvMps, available - reserve, out ReturnPlanner.Window plan))
                {
                    Fail(sg, state, ReturnFailureCause.Cancelled,
                        $"余油不足以完成离轨与着陆（可用 {available:0} m/s，需 {required:0} m/s）；保留在轨飞行器。", keepGroup: true);
                    return;
                }
                state.departureTick = tick + plan.Wait;
                state.departureBank = plan.Bank;
                state.note += $"; 目标地块={state.homeTileId} 等待={plan.Wait:F1}s 离轨预算={plan.Cost:F1}/{available:F1}m/s 转角={plan.Bank:F6}";
                Log.Message($"[NFexp·返航] 航天器 #{state.craftId} 目标地块={state.homeTileId} 等待={plan.Wait:F1}s 离轨预算={plan.Cost:F1}/{available:F1}m/s 转角={plan.Bank:F6}。");
            }
            if (tick < state.departureTick) return;
            var tangent = (vel - up * vRad).normalized;
            if (tangent.sqrMagnitude < 0.9) { Fail(sg, state, ReturnFailureCause.Lost, "圆轨切向速度退化，无法离轨。"); return; }
            var dv = ReturnPlanner.Departure(up, tangent, vel.magnitude, ReturnContract.DeorbitDvMps, state.departureBank);
            group.StartBurn(dv);
            if (!group.HasActiveBurn)
            {
                Fail(sg, state, ReturnFailureCause.Cancelled, "离轨点火被 PFL 拒绝（无可控核心/无工质/姿态或状态不满足）；保留在轨飞行器。", keepGroup: true);
                return;
            }
            state.phase = PhaseDeorbitBurn;
            state.note += $"; deorbit Δv={dv.magnitude:0} m/s";
            Log.Message($"[NFexp·返航] 航天器 #{state.craftId} 开始离轨制动 Δv={dv.magnitude:0} m/s（r={r / 1000.0:0} km）。");
            return;
        }

        if (state.phase == PhaseDeorbitBurn)
        {
            if (!group.HasActiveBurn)
            {
                state.phase = PhaseCoast;
                state.nextTrimTick = tick + 10;
                state.note += $"; deorbit burn ended at alt={alt / 1000.0:0.0} km, fuel={state.lastFuelKg:0.#} kg";
                Log.Message($"[NFexp·返航] 航天器 #{state.craftId} 离轨制动结束：alt={alt / 1000.0:0.0} km，余油 {state.lastFuelKg:0.#} kg。");
            }
            return;
        }

        if (state.phase == PhaseCoast && alt <= ReturnContract.BrakeStartAltitudeMeters) state.phase = PhaseLandingBrake;
        if (state.phase == PhaseCoast && tick >= state.nextTrimTick && !group.HasActiveBurn && vRad < 0)
        {
            state.nextTrimTick = tick + (alt > 130000 ? 170 : alt > 100000 ? 20 : 9);
            if (RocketReturn.PlanFor(sg, group, state.bodyId, state.homeTileId, ReturnContract.ReturnArea, bodies, src, tick,
                    out ReturnPlanner planner, out double available))
            {
                double cap = Math.Min(available - required + ReturnContract.TrimReserveMps, alt > 100000 ? 45 : 15);
                if (cap > 0.12)
                {
                    var impulse = planner.Trim(pos, vel, cap, out double predictedMiss);
                    if (impulse.magnitude > 0.12)
                    {
                        group.StartBurn(impulse);
                        if (Prefs.DevMode) Log.Message($"[NFexp·返航·修正] 航天器 #{state.craftId} 高度={alt:F0}m 偏差={predictedMiss:F0}m 修正={impulse.magnitude:F2}m/s 余量={available:F1}m/s。");
                    }
                }
            }
        }
        if (state.phase == PhaseLandingBrake)
        {
            DVector3 rel = vel - GetSurfaceState.CoRotationVelocity(bodies, state.bodyId, pos, tick);
            bool braking = LandingGuidance.Command(sg, group, src, alt, up, rel, gravity,
                Math.Max(1.0, fullAccel), ReturnContract.TouchdownSpeedMps);
            _ = braking;
        }
    }

    private void Fail(SpaceGameComp? sg, TransportReturnState state, ReturnFailureCause cause, string why, bool keepGroup = false)
    {
        if (state == null || !state.Active) return;
        CraftCrewHold? hold = CraftCrewContainmentService.Instance?.FindHold(state.craftId);
        ReturnFailureSettlement settle = ReturnFailureRules.Settle(cause, hold, why);
        state.phase = PhaseFinished;
        state.failureReason = why;
        state.note += " " + why;
        if (settle.destroyHoldContents && hold?.contents != null)
        {
            var snapshot = new List<Thing>();
            foreach (Thing t in hold.contents) if (t != null) snapshot.Add(t);
            foreach (Thing t in snapshot)
            {
                if (t.Destroyed) continue;
                try { t.Destroy(DestroyMode.Vanish); } catch (Exception e) { Log.Warning("[NFexp·返航] 销毁随船损失对象异常：" + e.Message); }
            }
            try { hold.contents.Clear(); } catch (Exception e) { Log.Warning("[NFexp·返航] 清空损失容纳舱异常：" + e.Message); }
        }
        CraftRecord? craft = CraftRegistry.Instance?.Get(state.craftId);
        if (craft != null && settle.craftLost)
        {
            craft.state = CraftState.Destroyed;
            craft.entityId = -1;
            craft.groupId = -1;
            craft.dockedWithCraftId = -1;
        }
        if (settle.destroyGroup && !keepGroup && sg != null && sg.GetGroupById(state.groupId) != null)
        {
            try { sg.DestroyGroup(state.groupId, "返航失败：" + why); }
            catch (Exception e) { Log.Warning("[NFexp·返航] 失败清理编队异常：" + e.Message); }
        }
        Log.Warning($"[NFexp·返航] 航天器 #{state.craftId} 失败（{cause}）：{why}");
        Messages.Message("NFexp_UI_ReturnFailed".Translate(CraftLabel(craft), why).ToString(), MessageTypeDefOf.NegativeEvent, false);
    }

    private void TrimHistory()
    {
        while (returns.Count > MaxHistory)
        {
            int index = returns.FindIndex(r => r == null || r.phase >= PhaseFinished);
            if (index < 0) break;
            returns.RemoveAt(index);
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref returns, "nfTransportReturns", LookMode.Deep);
        Scribe_Values.Look(ref nextReturnId, "nfTransportNextReturnId", 1);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            returns ??= new List<TransportReturnState>();
            returns.RemoveAll(r => r == null);
            int max = 0;
            foreach (TransportReturnState s in returns) if (s.returnId > max) max = s.returnId;
            nextReturnId = Math.Max(nextReturnId, max + 1);
        }
    }

    public override void StartedNewGame()
    {
        base.StartedNewGame();
        ObserveCrashes(null);
        returns = new List<TransportReturnState>();
        nextReturnId = 1;
    }
}
