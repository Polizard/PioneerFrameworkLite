using System;
using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Research;

/// <summary>轨道科研 A 的阻断原因（code 供测试/界面分类；message 给玩家可执行说明）。</summary>
public sealed class OrbitalScienceBlocker
{
    public string code = "";
    public string message = "";
}

/// <summary>一次轨道实验状态判定（只读）。</summary>
public sealed class OrbitalScienceReadiness
{
    public List<OrbitalScienceBlocker> blockers = new();
    public bool ok => blockers.Count == 0;
    public string Summary => blockers.Count == 0 ? "" : string.Join("；", blockers.ConvertAll(b => b.message));
    public bool Has(string code)
    {
        for (int i = 0; i < blockers.Count; i++)
            if (blockers[i] != null && string.Equals(blockers[i].code, code, StringComparison.Ordinal)) return true;
        return false;
    }
    public void Add(string code, string message) => blockers.Add(new OrbitalScienceBlocker { code = code ?? "", message = message ?? "" });
}

/// <summary>
/// 轨道实验的只读事实快照：设备所属船、当前图、供电与真实在轨状态；
/// 开工（BeginWork）与结算（CompleteWork）都重新查询同一套条件，禁止用地面/断电/无实体状态完成实验。
/// </summary>
public sealed class OrbitalScienceContext
{
    public int craftId = -1;
    public int entityId = -1;
    public int mapId = -1;
    public int bodyId = -1;
    public bool devicePresent;
    public bool mapLoaded;
    /// <summary>当前图是已部署站体的空域图（SpaceMapComp.ownerEntityId ≥ 0）且不是普通地面殖民地。</summary>
    public bool mapIsSpaceStationMap;
    public bool craftExists;
    public bool craftOwnedByPlayer;
    public bool craftHasMap;
    public bool entityExists;
    public bool groupExists;
    public bool groupActive;
    public bool groupLanded;
    public bool hasOrbit;
    public double altitudeMeters;
    public double surfaceRadius;
    public bool powered;
    public bool researchOpen;
    public double gameTick;
}

/// <summary>轨道实验设备/工作的持久化进度（随 ThingComp 存档；工作实例号单调递增）。</summary>
public sealed class OrbitalScienceState : IExposable
{
    public int nextWorkSerial = 1;
    public int activeWorkSerial;
    public string activeWorkId = "";
    public float workDone;
    public float workRequired = OrbitalScienceRules.WorkRequired;
    public int completedCount;
    public int lastCompletedSerial;
    public string lastCompletedWorkId = "";
    public string lastOutcome = "";

    public bool HasActiveWork => activeWorkSerial > 0 && !string.IsNullOrWhiteSpace(activeWorkId);
    public bool WorkReady => HasActiveWork && workRequired > 0 && workDone >= workRequired;

    public void ExposeData()
    {
        Scribe_Values.Look(ref nextWorkSerial, "nfOrbSciNextSerial", 1);
        Scribe_Values.Look(ref activeWorkSerial, "nfOrbSciActiveSerial", 0);
        Scribe_Values.Look(ref activeWorkId, "nfOrbSciActiveId", "");
        Scribe_Values.Look(ref workDone, "nfOrbSciWorkDone", 0f);
        Scribe_Values.Look(ref workRequired, "nfOrbSciWorkRequired", OrbitalScienceRules.WorkRequired);
        Scribe_Values.Look(ref completedCount, "nfOrbSciCompleted", 0);
        Scribe_Values.Look(ref lastCompletedSerial, "nfOrbSciLastSerial", 0);
        Scribe_Values.Look(ref lastCompletedWorkId, "nfOrbSciLastId", "");
        Scribe_Values.Look(ref lastOutcome, "nfOrbSciLastOutcome", "");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            activeWorkId ??= "";
            lastCompletedWorkId ??= "";
            lastOutcome ??= "";
            nextWorkSerial = Math.Max(1, nextWorkSerial);
        }
    }
}

/// <summary>一次完成/重放回调的结果（settled=本次真的结算；duplicate=已结算过不重复得分；blocked=条件/研究/工作未满足）。</summary>
public sealed class OrbitalScienceOutcome
{
    public bool settled;
    public bool duplicate;
    public bool blocked;
    public double dataGain;
    public string workId = "";
    public string reason = "";
    public ActivitySettlement? settlement;
}

/// <summary>轨道科研 A 的规则与纯判定：只做一种可在站上建造的基础实验设备和一项普通工作。</summary>
public static class OrbitalScienceRules
{
    public const string SourceKind = "orbital-science";
    public const string OccurrenceId = "experiment-complete";
    public const string ActivityDefName = AerospaceConstants.ActivityOrbitalExperiment;
    public const string ExperimentDefName = "DMSNF_OrbitalExperiment";
    public const float WorkRequired = 3000f;
    public const double MinOrbitAltitudeMeters = 1000.0;

    /// <summary>稳定工作实例 ID：craftId + entityId + 设备持久化工作序号（不是 tick/随机数/界面次数）。</summary>
    public static string WorkInstanceId(int craftId, int entityId, int workSerial)
    {
        if (craftId < 0 || entityId < 0 || workSerial <= 0)
            throw new ArgumentOutOfRangeException(nameof(workSerial), $"轨道实验工作实例需要有效 craft/entity/serial（{craftId}/{entityId}/{workSerial}）。");
        return "orbital-science:C" + craftId + ":E" + entityId + ":W" + workSerial;
    }

    /// <summary>开工与结算共用判定：设备在站体图内、属于玩家的真实在轨船、通电、并在轨。</summary>
    public static OrbitalScienceReadiness Evaluate(OrbitalScienceContext? ctx)
    {
        var result = new OrbitalScienceReadiness();
        if (ctx == null) { result.Add("no-context", "缺少轨道实验判定输入。"); return result; }
        if (!ctx.devicePresent) { result.Add("no-device", "实验设备不存在或已不在当前地图。"); return result; }
        if (!ctx.mapLoaded) { result.Add("map-unloaded", "当前地图未加载，无法核对设备所属船与在轨状态。"); return result; }
        if (!ctx.mapIsSpaceStationMap)
        {
            result.Add("not-orbital-map", "实验设备不在已部署的站体空域图内（在地面/普通地图不能完成轨道实验）。");
            return result;
        }
        if (!ctx.craftExists) { result.Add("no-craft", "找不到实验设备所属的航天器船籍（站体图归属链缺失）。"); return result; }
        if (!ctx.craftOwnedByPlayer) { result.Add("not-owned", "实验设备所属航天器不归玩家控制。"); return result; }
        if (!ctx.craftHasMap) { result.Add("wrong-map", $"当前地图不是设备所属航天器 #{ctx.craftId} 的站图（不得跨图借用船籍）。"); return result; }
        if (!ctx.entityExists) { result.Add("no-entity", "实验设备所属航天器没有对应的真实实体/编队。"); return result; }
        if (!ctx.groupExists || !ctx.groupActive || ctx.groupLanded || !ctx.hasOrbit || ctx.bodyId < 0
            || !(ctx.surfaceRadius > 0) || !(ctx.altitudeMeters > OrbitalScienceRules.MinOrbitAltitudeMeters))
        {
            result.Add("no-orbit", "实验设备所属航天器没有真实在轨状态（未入轨/已落地/编队失活/高度不足）。");
            return result;
        }
        if (!ctx.powered) { result.Add("no-power", "设备未通电（供电中断或断电），不能完成轨道实验。"); return result; }
        if (!ctx.researchOpen)
        {
            result.Add("research-locked", $"轨道实验活动尚未开放：所需研究 {AerospaceConstants.ResearchLogisticsHabitation} 未完成。");
            return result;
        }
        return result;
    }

    /// <summary>构造一次成功事件：来源 = 稳定工作实例 ID，发生项 = experiment-complete；不要求科学实验载荷、不产生专项记录。</summary>
    public static AerospaceEvent BuildSuccessEvent(OrbitalScienceContext ctx, string workId, double gameTick, string note = "")
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        if (string.IsNullOrWhiteSpace(workId)) throw new ArgumentException("轨道实验需要稳定工作实例 ID。", nameof(workId));
        return new AerospaceEvent
        {
            sourceKind = SourceKind,
            sourceInstanceId = workId,
            occurrenceId = OccurrenceId,
            eventType = AerospaceConstants.EventOrbitalExperiment,
            missionKind = AerospaceConstants.MissionOrbitalExperiment,
            success = true,
            payloadDefNames = new List<string>(),
            relatedId = "craft:" + ctx.craftId + ";entity:" + ctx.entityId + ";map:" + ctx.mapId + ";body:" + ctx.bodyId,
            gameTick = gameTick,
            note = string.IsNullOrEmpty(note)
                ? $"real orbital experiment: craft #{ctx.craftId}, station map #{ctx.mapId}, powered, group in orbit (alt={ctx.altitudeMeters:0} m)"
                : note
        };
    }
}

/// <summary>
/// 轨道科研纯核：开始工作 → 推进工作 → 完成结算。只在条件满足且工作完成时调用一次 Submit；
/// 同一工作实例重复回调/读档后重放由 ActivityLedgerCore 去重，不重复得分；下一次真实工作分配新实例 ID 再结算。
/// </summary>
public static class OrbitalScienceCore
{
    /// <summary>
    /// 开始/继续工作：已有进行中的工作实例时复用它（中断后继续，不换 ID）；否则核对条件后分配稳定序号。
    /// 条件不满足不分配序号、不改变状态。
    /// </summary>
    public static bool BeginWork(OrbitalScienceState state, OrbitalScienceContext ctx, out string workId, out string reason)
    {
        workId = "";
        reason = "";
        if (state == null) { reason = "缺少轨道实验进度状态。"; return false; }
        if (ctx == null) { reason = "缺少轨道实验判定输入。"; return false; }
        if (state.HasActiveWork)
        {
            OrbitalScienceReadiness existing = OrbitalScienceRules.Evaluate(ctx);
            if (!existing.ok) { reason = existing.Summary; return false; }
            workId = state.activeWorkId;
            return true;
        }
        OrbitalScienceReadiness ready = OrbitalScienceRules.Evaluate(ctx);
        if (!ready.ok) { reason = ready.Summary; return false; }
        int serial = state.nextWorkSerial++;
        state.activeWorkSerial = serial;
        state.activeWorkId = OrbitalScienceRules.WorkInstanceId(ctx.craftId, ctx.entityId, serial);
        state.workDone = 0f;
        workId = state.activeWorkId;
        return true;
    }

    /// <summary>推进当前工作（封顶到 workRequired）；没有进行中的工作或数量非法时返回 false。</summary>
    public static bool ApplyWork(OrbitalScienceState state, float amount)
    {
        if (state == null || !state.HasActiveWork || !(amount > 0f) || !float.IsFinite(amount)) return false;
        float required = state.workRequired > 0f ? state.workRequired : OrbitalScienceRules.WorkRequired;
        double next = (double)state.workDone + amount;
        state.workDone = next >= required ? required : (float)next;
        return true;
    }

    /// <summary>
    /// 完成结算：workIdOverride 为空 = 结算当前进行中的工作（要求工作已完成）；给定 workId = 重放/重试指定工作实例
    /// （用于保存重载后重放完成通知）。条件在提交前重新核对；只有 Submit 接受才清空当前工作并推进序号。
    /// </summary>
    public static OrbitalScienceOutcome CompleteWork(OrbitalScienceState state, OrbitalScienceContext ctx,
        Func<AerospaceEvent, ActivitySettlement> submit, string? workIdOverride = null)
    {
        var outcome = new OrbitalScienceOutcome();
        if (state == null) { outcome.blocked = true; outcome.reason = "缺少轨道实验进度状态。"; return outcome; }
        if (submit == null) throw new ArgumentNullException(nameof(submit));
        string id = workIdOverride ?? state.activeWorkId;
        outcome.workId = id ?? "";
        if (string.IsNullOrWhiteSpace(id)) { outcome.blocked = true; outcome.reason = "没有可结算的轨道实验工作实例 ID（不允许用 tick/随机数兜底）。"; return outcome; }
        bool active = state.HasActiveWork && string.Equals(id, state.activeWorkId, StringComparison.Ordinal);
        if (active && !state.WorkReady) { outcome.blocked = true; outcome.reason = "轨道实验工作尚未完成。"; return outcome; }
        OrbitalScienceReadiness ready = OrbitalScienceRules.Evaluate(ctx);
        if (!ready.ok) { outcome.blocked = true; outcome.reason = ready.Summary; return outcome; }
        AerospaceEvent evt = OrbitalScienceRules.BuildSuccessEvent(ctx!, id, ctx!.gameTick);
        ActivitySettlement settlement = submit(evt);
        outcome.settlement = settlement;
        if (settlement.accepted)
        {
            outcome.settled = true;
            outcome.dataGain = settlement.TotalGain;
            state.completedCount++;
            state.lastCompletedWorkId = id;
            if (active)
            {
                state.lastCompletedSerial = state.activeWorkSerial;
            }
            state.lastOutcome = settlement.summary;
            if (active)
            {
                state.activeWorkSerial = 0;
                state.activeWorkId = "";
                state.workDone = 0f;
            }
            return outcome;
        }
        if (settlement.duplicate)
        {
            outcome.duplicate = true;
            outcome.reason = settlement.rejectReason;
            state.lastOutcome = settlement.rejectReason;
            // 该工作实例在账本里已结算（例如结算后保存、重放完成通知）：清掉卡住的活动实例，避免阻断下一次真实工作；不重复得分。
            if (active)
            {
                state.lastCompletedSerial = state.activeWorkSerial;
                state.lastCompletedWorkId = id;
                state.activeWorkSerial = 0;
                state.activeWorkId = "";
                state.workDone = 0f;
            }
            return outcome;
        }
        outcome.blocked = true;
        outcome.reason = string.IsNullOrEmpty(settlement.rejectReason) ? settlement.summary : settlement.rejectReason;
        state.lastOutcome = outcome.reason;
        return outcome;
    }
}

[DefOf]
public static class OrbitalScienceDefOf
{
    public static ThingDef DMSNF_OrbitalExperiment = null!;
    public static JobDef NFexp_OrbitalExperiment = null!;

    static OrbitalScienceDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(OrbitalScienceDefOf));
    }
}

/// <summary>轨道实验设备的 XML 配置（workRequired 为完成一次工作所需工时）。</summary>
public class CompProperties_OrbitalExperiment : CompProperties
{
    public float workRequired = OrbitalScienceRules.WorkRequired;

    public CompProperties_OrbitalExperiment()
    {
        compClass = typeof(CompOrbitalExperiment);
    }
}

/// <summary>
/// 站上基础实验设备（T9 轨道科研 A）：普通建筑 + 一项普通工作。
/// 开工/结算都从真实地图与船籍查询所属船、当前图、供电与实际在轨状态；完成一次以稳定工作实例 ID
/// 向 AerospaceProgram.Submit 交一次事件；重复回调由账本防重；不新建专项记录、不要求科学实验载荷。
/// </summary>
public sealed class CompOrbitalExperiment : ThingComp
{
    public OrbitalScienceState state = new();

    public CompProperties_OrbitalExperiment Props => (CompProperties_OrbitalExperiment)props;

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (state == null) state = new OrbitalScienceState();
        if (state.workRequired <= 0f) state.workRequired = Props.workRequired;
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Deep.Look(ref state, "nfOrbitalScienceState");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            state ??= new OrbitalScienceState();
            if (state.workRequired <= 0f) state.workRequired = Props.workRequired;
        }
    }

    /// <summary>从真实设备所属地图/船籍/实体/编队/供电/研究状态汇总判定输入（不缓存；每次重新查询）。</summary>
    public OrbitalScienceContext BuildContext()
    {
        var ctx = new OrbitalScienceContext();
        Map? map = parent?.Map;
        ctx.devicePresent = parent != null && parent.Spawned && !parent.Destroyed && map != null;
        ctx.mapLoaded = map != null;
        ctx.mapId = map?.uniqueID ?? -1;
        ctx.gameTick = Find.TickManager?.TicksGame ?? 0.0;
        if (map != null)
        {
            SpaceMapComp? mapComp = map.GetComponent<SpaceMapComp>();
            int owner = mapComp != null ? mapComp.ownerEntityId : -1;
            ctx.mapIsSpaceStationMap = mapComp != null && owner >= 0;
            if (ctx.mapIsSpaceStationMap)
            {
                SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                SpaceEntity? entity = sg != null ? sg.GetEntityById(owner) : null;
                CraftRecord? craft = null;
                CraftRegistry? registry = CraftRegistry.Instance;
                if (registry != null)
                {
                    for (int i = 0; i < registry.Crafts.Count; i++)
                    {
                        CraftRecord c = registry.Crafts[i];
                        if (c != null && c.entityId == owner) { craft = c; break; }
                    }
                }
                ctx.entityId = owner;
                ctx.craftId = craft?.craftId ?? -1;
                ctx.craftExists = craft != null;
                Faction? player = Faction.OfPlayer;
                ctx.craftOwnedByPlayer = craft != null && player != null && craft.factionId == player.loadID;
                ctx.craftHasMap = craft != null && craft.mapId == map.uniqueID;
                ctx.entityExists = entity != null && craft != null && craft.entityId == owner && entity.GroupId >= 0;
                SpaceEntityGroup? group = entity != null && sg != null ? sg.GetGroupById(entity.GroupId) : null;
                ctx.groupExists = group != null;
                ctx.groupActive = group?.IsActive ?? false;
                ctx.groupLanded = group?.landed ?? false;
                ctx.bodyId = group?.CelestialBodyId ?? -1;
                double r = group?.positionBody.magnitude ?? 0.0;
                ctx.surfaceRadius = sg != null && ctx.bodyId >= 0 ? sg.GetBodySurfaceRadius(ctx.bodyId) : 0.0;
                ctx.altitudeMeters = r - ctx.surfaceRadius;
                ctx.hasOrbit = group != null && group.IsActive && !group.landed && ctx.bodyId >= 0 && ctx.surfaceRadius > 0
                    && r > 0 && ctx.altitudeMeters > OrbitalScienceRules.MinOrbitAltitudeMeters;
            }
            ctx.powered = parent != null && parent.TryGetComp<CompPowerTrader>() is { PowerOn: true };
        }
        AerospaceProgram? program = AerospaceProgram.Instance;
        ctx.researchOpen = program != null && program.IsActivityOpen(OrbitalScienceRules.ActivityDefName);
        return ctx;
    }

    /// <summary>当前是否可开工/继续工作（每次读取实时条件）。</summary>
    public OrbitalScienceReadiness Readiness() => OrbitalScienceRules.Evaluate(BuildContext());

    public bool EnsureWorkStarted(out string workId, out string reason)
        => OrbitalScienceCore.BeginWork(state, BuildContext(), out workId, out reason);

    /// <summary>研究员每 tick 推进工作：速率 = 5 工时/秒 × 研究速度；不修改任何材料。</summary>
    public bool ApplyPawnWork(Pawn? pawn, int elapsedTicks)
    {
        if (pawn == null || elapsedTicks <= 0) return false;
        double speed = Math.Max(0.1, (double)pawn.GetStatValue(StatDefOf.ResearchSpeed));
        double delta = elapsedTicks * 5.0 * speed / 60.0;
        if (double.IsNaN(delta) || double.IsInfinity(delta) || delta <= 0.0) return false;
        return OrbitalScienceCore.ApplyWork(state, (float)delta);
    }

    public bool IsActiveWorkReady => state.WorkReady;

    /// <summary>完成当前进行中的工作：结算前重新核对真实条件，再向 AerospaceProgram.Submit 交一次事件。</summary>
    public OrbitalScienceOutcome CompleteActiveWork()
    {
        AerospaceProgram? program = AerospaceProgram.Instance;
        if (program == null)
        {
            return new OrbitalScienceOutcome { blocked = true, reason = "缺少航天账本组件（AerospaceProgram），无法结算轨道实验。" };
        }
        return OrbitalScienceCore.CompleteWork(state, BuildContext(), e => program.Submit(e));
    }

    /// <summary>重放/重试指定工作实例的完成通知（同 ID 由账本防重；下一次真实工作使用新 ID）。</summary>
    public OrbitalScienceOutcome CompleteWorkById(string workId)
    {
        AerospaceProgram? program = AerospaceProgram.Instance;
        if (program == null)
            return new OrbitalScienceOutcome { blocked = true, reason = "缺少航天账本组件（AerospaceProgram），无法结算轨道实验。" };
        return OrbitalScienceCore.CompleteWork(state, BuildContext(), e => program.Submit(e), workId);
    }

    public override string CompInspectStringExtra()
    {
        OrbitalScienceReadiness ready = Readiness();
        string progress = state.HasActiveWork
            ? $"轨道实验：{state.workDone:0}/{state.workRequired:0} 工时（工作 {state.activeWorkSerial}）"
            : "轨道实验：空闲（等待研究人员在岗）";
        string blocks = ready.ok ? "" : " · 受阻：" + ready.Summary;
        string done = state.completedCount > 0 ? $" · 已结算 {state.completedCount} 次" : "";
        return progress + done + blocks;
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        CraftRecord? craft = parent?.Map != null ? UI.StationOperations.StationCraftForMap(parent.Map) : null;
        yield return new Command_Action
        {
            defaultLabel = "NFexp_UI_StationOps".Translate().ToString(),
            defaultDesc = "NFexp_UI_StationOpsTip".Translate().ToString(),
            icon = TexButton.Info,
            action = () =>
            {
                CraftRecord? live = parent?.Map != null ? UI.StationOperations.StationCraftForMap(parent.Map) : null;
                if (live == null)
                {
                    Messages.Message("NFexp_UI_StationGone".Translate().ToString(), MessageTypeDefOf.RejectInput, false);
                    return;
                }
                Find.WindowStack.Add(new UI.Window_NFexpStation(live.craftId));
            }
        };
    }
}

/// <summary>研究工（沿用原版 Research 工作类型）：在通电且真实在轨的站体实验设备上执行轨道实验。不新建工人调度。</summary>
public sealed class WorkGiver_OrbitalExperiment : WorkGiver_Scanner
{
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForDef(OrbitalScienceDefOf.DMSNF_OrbitalExperiment);
    public override PathEndMode PathEndMode => PathEndMode.InteractionCell;

    public override bool ShouldSkip(Pawn pawn, bool forced = false) => false;

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (pawn == null || t == null || t.Faction != Faction.OfPlayer) return false;
        CompOrbitalExperiment? comp = t.TryGetComp<CompOrbitalExperiment>();
        if (comp == null) return false;
        if (!pawn.CanReach(t, PathEndMode.InteractionCell, Danger.Deadly)) return false;
        if (!pawn.CanReserve(t, 1, -1, null, forced)) return false;
        OrbitalScienceReadiness ready = comp.Readiness();
        if (!ready.ok)
        {
            if (forced) JobFailReason.Is(ready.Summary);
            return false;
        }
        return true;
    }

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        => JobMaker.MakeJob(OrbitalScienceDefOf.NFexp_OrbitalExperiment, t);
}

/// <summary>
/// 研究员在实验设备操作位工作：每 tick 推进工作；断电/离开站图/落地/研究关闭时停止（进度保留在同一工作实例，
/// 恢复后继续，不换 ID、不重复得分）；完成时只调用一次 CompleteActiveWork ⇒ AerospaceProgram.Submit。
/// </summary>
public sealed class JobDriver_OrbitalExperiment : JobDriver
{
    private const TargetIndex Experiment = TargetIndex.A;
    private const int WorkTicksBeforeReschedule = 5000;

    private CompOrbitalExperiment? Comp => job?.targetA.Thing?.TryGetComp<CompOrbitalExperiment>();

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        Thing? thing = job.targetA.Thing;
        CompOrbitalExperiment? comp = thing?.TryGetComp<CompOrbitalExperiment>();
        if (thing == null || comp == null) return false;
        if (!comp.Readiness().ok) return false;
        return pawn.Reserve(thing, job, 1, -1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(Experiment);
        this.FailOn(() => Comp is not { } c || !c.Readiness().ok);
        yield return Toils_Goto.GotoThing(Experiment, PathEndMode.InteractionCell);

        Toil work = ToilMaker.MakeToil("OrbitalScienceWork");
        work.defaultCompleteMode = ToilCompleteMode.Delay;
        work.defaultDuration = WorkTicksBeforeReschedule;
        work.activeSkill = () => SkillDefOf.Intellectual;
        work.handlingFacing = true;
        work.tickAction = () =>
        {
            CompOrbitalExperiment? comp = Comp;
            if (comp == null) { EndJobWith(JobCondition.Incompletable); return; }
            pawn.rotationTracker.FaceTarget(job.targetA);
            if (!comp.EnsureWorkStarted(out _, out string why))
            {
                if (Prefs.DevMode && !string.IsNullOrEmpty(why)) Log.Message("[NFexp·轨道科研] 无法开工：" + why);
                EndJobWith(JobCondition.Incompletable);
                return;
            }
            if (!comp.ApplyPawnWork(pawn, 1)) { EndJobWith(JobCondition.Incompletable); return; }
            pawn.skills?.Learn(SkillDefOf.Intellectual, 0.05f);
            if (!comp.IsActiveWorkReady) return;
            OrbitalScienceOutcome outcome = comp.CompleteActiveWork();
            if (outcome.settled || outcome.duplicate) EndJobWith(JobCondition.Succeeded);
            else
            {
                if (Prefs.DevMode && !string.IsNullOrEmpty(outcome.reason)) Log.Message("[NFexp·轨道科研] 结算未完成：" + outcome.reason);
                EndJobWith(JobCondition.Incompletable);
            }
        };
        yield return work;
    }
}
