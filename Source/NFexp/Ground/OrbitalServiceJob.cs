using System;
using System.Linq;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Ground;

public sealed class OrbitalServiceJob : IExposable
{
    public int first;
    public int second;
    public int groupA;
    public int groupB;
    public double requested;
    public double transferred;
    public int ticks;
    public int lastTick;
    public string connection = "";
    public string hostPortId = "";
    public string visitorPortId = "";
    public string relationId = "";
    public string supplyOperationId = "";
    public bool autoApproach;
    public bool approached;
    public bool restoreAttempted;
    public string lastReason = "";
    public const int CaptureTicks = 180;
    public const int PrimeTicks = 90;
    public const double KgPerSecond = 1000;
    public bool Docking => requested == 0;
    public bool Has(int id) => id == first || id == second;
    public double NextKg => ticks <= PrimeTicks || requested <= transferred ? 0 :
        Math.Max(0,Math.Min(requested - transferred, KgPerSecond * (ticks - PrimeTicks) / 60 - transferred));
    public float Progress => Docking ? ticks / (float)CaptureTicks : (float)(transferred / requested);
    // PFL's low-thrust rendezvous guidance stops once both tolerances are met.
    // Apply the tighter arrival envelope of the two vehicles plus the NF encounter limit.
    public static bool Contact(double distanceKm, double speed, double toleranceMeters, double toleranceMps) =>
        double.IsFinite(distanceKm) && double.IsFinite(speed) &&
        double.IsFinite(toleranceMeters) && double.IsFinite(toleranceMps) &&
        toleranceMeters > 0 && toleranceMps > 0 && distanceKm >= 0 && speed >= 0 &&
        distanceKm <= Launch.FollowUpMissions.DockingMaxRendezvousKm &&
        distanceKm * 1000 <= toleranceMeters && speed <= toleranceMps;

    public static bool HasPort(CraftRecord ship, bool fuel = false) =>
        ship.state is not (CraftState.Destroyed or CraftState.Merged) && ship.groupId >= 0 &&
        ship.dockingInterfaces?.Any(port => port != null && port.supportsMechanical &&
            !string.IsNullOrEmpty(port.id) && (!fuel || port.shareFuel)) == true;

    public static bool PortsReady(CraftRecord a, CraftRecord b, bool fuel)
    {
        return a.craftId != b.craftId && a.groupId != b.groupId && HasPort(a,fuel) && HasPort(b,fuel);
    }

    public static bool InContact(CraftRecord a, CraftRecord b, bool fuel)
    {
        if (!PortsReady(a,b,fuel)) return false;
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        var x = space?.GetGroupById(a.groupId);
        var y = space?.GetGroupById(b.groupId);
        return x is { IsActive:true, IsCircularOrbit:true } && y is { IsActive:true, IsCircularOrbit:true } &&
            (x.circularCentralBodyId >= 0 ? x.circularCentralBodyId : x.CelestialBodyId) ==
            (y.circularCentralBodyId >= 0 ? y.circularCentralBodyId : y.CelestialBodyId) &&
            PhysicsQueries.TryGetRendezvousProbe(a.groupId,b.groupId,out var km,out var speed,out _) &&
            Contact(km,speed,Math.Min(x.rendezvousArriveDist,y.rendezvousArriveDist),
                Math.Min(x.rendezvousArriveRelVel,y.rendezvousArriveRelVel));
    }

    /// <summary>
    /// T5 自动交会/对接的目标接近判定：不依赖具体端口能力（端口在接触后按模式校验/预留），
    /// 仍复用双方编组到达阈值与 NF 交会距离上限（不把 10 km 单独当成功）。
    /// </summary>
    public static bool InContactForDocking(CraftRecord? a, CraftRecord? b)
    {
        if (a == null || b == null || a.craftId == b.craftId || a.groupId < 0 || a.groupId == b.groupId) return false;
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        var x = space?.GetGroupById(a.groupId);
        var y = space?.GetGroupById(b.groupId);
        if (x is not { IsActive: true, IsCircularOrbit: true } || y is not { IsActive: true, IsCircularOrbit: true }) return false;
        if ((x.circularCentralBodyId >= 0 ? x.circularCentralBodyId : x.CelestialBodyId) !=
            (y.circularCentralBodyId >= 0 ? y.circularCentralBodyId : y.CelestialBodyId)) return false;
        return PhysicsQueries.TryGetRendezvousProbe(a.groupId, b.groupId, out var km, out var speed, out _) &&
               Contact(km, speed, Math.Min(x.rendezvousArriveDist, y.rendezvousArriveDist),
                   Math.Min(x.rendezvousArriveRelVel, y.rendezvousArriveRelVel));
    }

    /// <summary>旧 R5 试验/双箭路径：仅在已经接触时排队，保留原语义。</summary>
    public static bool Queue(CraftRecord a, CraftRecord b, double amount = 0, string connection = "")
    {
        var jobs = AerospaceGroundService.Instance?.orbitalJobs;
        if (jobs == null || jobs.Any(job => job.Has(a.craftId) || job.Has(b.craftId)) ||
            !double.IsFinite(amount) || amount < 0 || !InContact(a,b,amount > 0) ||
            (amount == 0 && (a.dockedWithCraftId >= 0 || b.dockedWithCraftId >= 0)) ||
            AerospaceProgram.Instance?.IsResearchOpen(AerospaceConstants.ResearchSatellitePlatform) != true) return false;
        jobs.Add(new OrbitalServiceJob { first=a.craftId, second=b.craftId, groupA=a.groupId, groupB=b.groupId,
            requested=amount, connection=connection, lastTick=AerospaceGroundService.CurrentTick });
        return true;
    }

    /// <summary>
    /// T5 自动交会+对接排队：玩家选站/指定口即可。未接触时立即登记并接合 PFL 交会引导
    /// （PhysicsCommands.EngageRendezvous，与普通交会窗口同一条路，允许手动接管/取消），
    /// 接近后按来船有无 Map 选 Mechanical/Traversable，再按指定/空闲口校验并预留；接触/封存图恢复失败给明确原因。
    /// </summary>
    public static bool QueueDocking(CraftRecord? host, CraftRecord? visitor, string hostPortId, string visitorPortId, out string reason)
    {
        reason = "";
        var jobs = AerospaceGroundService.Instance?.orbitalJobs;
        if (jobs == null || host == null || visitor == null || host.craftId == visitor.craftId) { reason = UI.FlightDesk.T("PairChanged"); return false; }
        if (jobs.Any(job => job != null && (job.Has(host.craftId) || job.Has(visitor.craftId)))) { reason = "该船已有进行中的在轨作业（请等待或取消）。"; return false; }
        if (AerospaceProgram.Instance?.IsResearchOpen(AerospaceConstants.ResearchSatellitePlatform) != true) { reason = "尚未完成通导研究，不能对接。"; return false; }
        var registry = CraftRegistry.Instance;
        var ledger = CraftDockingLedger.Instance;
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        if (registry == null || ledger == null || space == null) { reason = "缺少船籍/对接账本/太空宿主，无法对接。"; return false; }
        CraftRecord? liveHost = registry.Get(host.craftId);
        CraftRecord? liveVisitor = registry.Get(visitor.craftId);
        if (liveHost == null || liveVisitor == null) { reason = UI.FlightDesk.T("PairChanged"); return false; }
        if (ledger.FindAll(liveVisitor.craftId).Count > 0) { reason = "来船已有对接关系，请先分离后再对接。"; return false; }
        var hostRelations = ledger.FindAll(liveHost.craftId);
        if (hostRelations.Count > 0 &&
            (!CraftCapabilityService.Has(liveHost, CraftCapabilities.DockHost) || hostRelations.Any(r => r != null && r.visitorCraftId == liveHost.craftId)))
        { reason = "主船已有对接关系，请先分离后再对接（多口停靠需要停靠宿主能力）。"; return false; }
        var hg = space.GetGroupById(liveHost.groupId);
        var vg = space.GetGroupById(liveVisitor.groupId);
        if (hg == null || vg == null || !hg.IsActive || !vg.IsActive)
        { reason = "主船/来船没有活跃轨道编组，无法自动交会。"; return false; }
        if (hg.GroupId == vg.GroupId)
        { reason = "两船已在同一轨道编组，无需交会；请直接分离/机动处理。"; return false; }
        if (!CraftCapabilityService.HasAny(liveVisitor, CraftCapabilities.Autonomous | CraftCapabilities.RemoteControl | CraftCapabilities.Mobility))
        { reason = "来船缺少控制或推进能力（自主/远程控制/机动），无法执行自动交会。"; return false; }
        DockMode mode = CraftDockingService.DockingModeForVisitor(liveVisitor);
        if (!string.IsNullOrEmpty(hostPortId))
        {
            var state = CraftDockingService.GetPortStates(liveHost).FirstOrDefault(s => s != null && s.port.portId == hostPortId);
            if (state == null) { reason = $"主船 #{liveHost.craftId} 不存在指定口 {hostPortId}。"; return false; }
            if (!state.available) { reason = $"指定主船口 {hostPortId} 已被占用/预留。"; return false; }
            if (mode == DockMode.Traversable && !state.supportsTraversable) { reason = $"指定主船口 {hostPortId} 不支持可通行对接；来船带地图，不会自动改机械对接。"; return false; }
            if (mode == DockMode.Mechanical && !state.supportsMechanical) { reason = $"指定主船口 {hostPortId} 不支持机械对接。"; return false; }
        }
        if (!string.IsNullOrEmpty(visitorPortId))
        {
            var state = CraftDockingService.GetPortStates(liveVisitor).FirstOrDefault(s => s != null && s.port.portId == visitorPortId);
            if (state == null) { reason = $"来船 #{liveVisitor.craftId} 不存在指定口 {visitorPortId}。"; return false; }
            if (!state.available) { reason = $"指定来船口 {visitorPortId} 已被占用/预留。"; return false; }
            if (mode == DockMode.Traversable && !state.supportsTraversable) { reason = $"指定来船口 {visitorPortId} 不支持可通行对接。"; return false; }
            if (mode == DockMode.Mechanical && !state.supportsMechanical) { reason = $"指定来船口 {visitorPortId} 不支持机械对接。"; return false; }
        }
        bool contact = InContactForDocking(liveHost, liveVisitor);
        if (!contact)
        {
            int tick = (int)Math.Round(TimeScaleManager.GetPhysicsTickSafe());
            // 主动调用 PFL 公开交会动作/引导入口：登记 + 接合交会阶梯引导（与普通交会窗口同一条路）。
            if (!PhysicsCommands.EngageRendezvous(liveVisitor.groupId, liveHost.groupId, tick))
            { reason = "交会引导登记失败（目标/自身编组无效）；请检查目标与来船控制能力。"; return false; }
        }
        string op = "dockjob:" + liveHost.craftId + ">" + liveVisitor.craftId + ":" + AerospaceGroundService.CurrentTick;
        jobs.Add(new OrbitalServiceJob
        {
            first = liveHost.craftId, second = liveVisitor.craftId,
            groupA = liveHost.groupId, groupB = liveVisitor.groupId,
            requested = 0, connection = op,
            hostPortId = hostPortId ?? "", visitorPortId = visitorPortId ?? "",
            autoApproach = !contact, approached = false,
            lastTick = AerospaceGroundService.CurrentTick
        });
        reason = contact ? "" : "已开始自动交会（可手动接管/取消）";
        return true;
    }

    /// <summary>T5/T6 正式补给排队：按关系 ID/端口接触校验，去重键由 Process 的 supplyOperationId 决定。</summary>
    public static bool QueueSupply(CraftRecord donor, CraftRecord receiver, double amount, CraftDockRelation link,
        string supplyOperationId, out string reason)
    {
        reason = "";
        var jobs = AerospaceGroundService.Instance?.orbitalJobs;
        if (jobs == null || donor == null || receiver == null || link == null || !(amount > 0) || !double.IsFinite(amount))
        { reason = "补给队列不可用。"; return false; }
        if (jobs.Any(job => job != null && (job.Has(donor.craftId) || job.Has(receiver.craftId))))
        { reason = "该船已有进行中的在轨作业（请等待或取消）。"; return false; }
        if (AerospaceProgram.Instance?.IsResearchOpen(AerospaceConstants.ResearchSatellitePlatform) != true)
        { reason = "尚未完成通导研究，不能补给。"; return false; }
        if (!DockingSupplyService.RelationSharesFuel(donor, receiver, link) || !DockingSupplyService.InContactForRelation(donor, receiver, link))
        { reason = UI.FlightDesk.T("PairChanged"); return false; }
        jobs.Add(new OrbitalServiceJob
        {
            first = donor.craftId, second = receiver.craftId,
            groupA = donor.groupId, groupB = receiver.groupId,
            requested = amount, connection = link.operationId,
            relationId = link.relationId, hostPortId = link.hostPortId, visitorPortId = link.visitorPortId,
            supplyOperationId = supplyOperationId,
            lastTick = AerospaceGroundService.CurrentTick
        });
        return true;
    }

    public bool Continue(int now)
    {
        var a = CraftRegistry.Instance?.Get(first);
        var b = CraftRegistry.Instance?.Get(second);
        if (a == null || b == null) return Interrupt();
        if (Docking)
        {
            // 旧 R5 对接试验路径（OrbitalServiceJob.Queue）：保持原语义：已接触 → 计锁紧时间 → DockMechanical。
            bool legacyJob = !autoApproach && !approached && string.IsNullOrEmpty(hostPortId) && string.IsNullOrEmpty(visitorPortId) &&
                             string.IsNullOrEmpty(relationId) && string.IsNullOrEmpty(connection);
            if (legacyJob)
            {
                if (a.groupId != groupA || b.groupId != groupB || !InContact(a, b, false)) return Interrupt();
                ticks += Math.Clamp(now - lastTick, 0, 30);
                lastTick = now;
                if (ticks < CaptureTicks) return true;
                var legacyResult = CraftDockingService.DockMechanical(first, second);
                if (!legacyResult.success) { lastReason = legacyResult.message; return Interrupt(); }
                return false;
            }
            return ContinueDocking(now, a, b);
        }
        // 推进剂补给：旧路径仍要求不同组；正式关系补给按关系内端口/同组耦合接触。
        if (a.groupId != groupA || b.groupId != groupB) return Interrupt();
        if (string.IsNullOrEmpty(relationId))
        {
            if (!InContact(a, b, true)) return Interrupt();
        }
        else
        {
            CraftDockRelation? link = CraftDockingLedger.Instance?.FindByRelationId(relationId);
            if (!DockingSupplyService.InContactForRelation(a, b, link)) return Interrupt();
        }
        if (!DockingSupplyService.Advance(this)) return Interrupt();
        if (transferred + 1e-7 < requested) return true;
        Messages.Message(UI.FlightDesk.T("Delivered") + $"  ·  {transferred:0.#} kg",MessageTypeDefOf.TaskCompletion,false);
        return false;
    }

    private bool ContinueDocking(int now, CraftRecord a, CraftRecord b)
    {
        var space = Current.Game?.GetComponent<SpaceGameComp>();
        if (space == null || a.groupId != groupA || b.groupId != groupB)
        { lastReason = "编组已变化，自动对接中止。"; return Interrupt(); }
        var hg = space.GetGroupById(a.groupId);
        var vg = space.GetGroupById(b.groupId);
        if (hg == null || vg == null || !hg.IsActive || !vg.IsActive)
        { lastReason = "停靠目标/来船编组不活跃，自动对接中止。"; return Interrupt(); }
        int delta = Math.Clamp(now - lastTick, 0, 30);
        lastTick = now;
        bool contact = InContactForDocking(a, b);
        if (!contact)
        {
            // 无可用口/未接近时等待；玩家可改目标或取消（等待不消耗锁紧时间）。
            ticks = 0;
            approached = false;
            return true;
        }
        if (!approached)
        {
            approached = true;
            ticks = 0;
            DockMode mode = CraftDockingService.DockingModeForVisitor(b);
            if (mode == DockMode.Traversable)
            {
                Map? visitorMap = CraftRegistry.FindMap(b.mapId);
                if (visitorMap == null)
                {
                    SpaceEntity? ve = b.entityId >= 0 ? space.GetEntityById(b.entityId) : null;
                    if (ve == null)
                    { lastReason = "来船带图但找不到对应实体/地图，无法恢复封存图；不会自动改机械对接、吞并来船或强开新站图。"; return Interrupt(); }
                    if (!ve.HasMap && ve.IsMapArchived)
                    {
                        if (!restoreAttempted)
                        {
                            restoreAttempted = true;
                            if (!space.BeginRestoreMap(ve))
                            { lastReason = "来船封存地图取档失败（地图文件/归档状态不可用，或已有取档/封存进行中）；不会自动改机械对接。"; return Interrupt(); }
                            Messages.Message("正在恢复来船封存地图，恢复后继续对接…", MessageTypeDefOf.SilentInput, false);
                        }
                        if (space.ActiveRestoreOperation != null)
                        {
                            // 等取档完成：重置 approached 让恢复完成后重新校验规划/预留。
                            approached = false;
                            return true;
                        }
                    }
                    if (ve.HasMap && ve.MapId >= 0 && CraftRegistry.FindMap(b.mapId) == null) b.mapId = ve.MapId;
                    visitorMap = CraftRegistry.FindMap(b.mapId);
                    if (visitorMap == null)
                    {
                        lastReason = "来船地图已封存/暂未加载且恢复失败：请先取档来船地图；不会自动改机械对接、吞并来船或强开新站图。";
                        return Interrupt();
                    }
                }
            }
            var request = new DockRequest { mode = mode, allowMechanicalFallback = false };
            if (!string.IsNullOrEmpty(hostPortId)) request.hostPort = new PortRef(a.craftId, hostPortId);
            if (!string.IsNullOrEmpty(visitorPortId)) request.visitorPort = new PortRef(b.craftId, visitorPortId);
            CraftDockingPlan plan = CraftDockingService.PlanDock(a, b, request, allowJointMap: false, lookup: null, operationId: connection);
            if (!plan.success || plan.candidate == null)
            { lastReason = plan.message; return Interrupt(); }
            hostPortId = plan.candidate.hostInterface.portId;
            visitorPortId = plan.candidate.visitorInterface.portId;
            if (!CraftDockingService.TryReservePorts(new PortRef(a.craftId, hostPortId), new PortRef(b.craftId, visitorPortId), connection, plan.mode, out _, out string reserveWhy))
            { lastReason = reserveWhy; return Interrupt(); }
            return true;
        }
        ticks += delta;
        if (ticks < CaptureTicks) return true;
        if (!InContactForDocking(a, b))
        {
            approached = false;
            ticks = 0;
            return true;
        }
        CraftDockResult dock = CraftDockingService.DockAuto(a.craftId, b.craftId,
            string.IsNullOrEmpty(hostPortId) ? null : hostPortId,
            string.IsNullOrEmpty(visitorPortId) ? null : visitorPortId,
            connection, allowJointMap: false);
        if (!dock.success)
        {
            lastReason = dock.blocker.Length > 0 ? dock.blocker : dock.message;
            CraftDockingService.ReleaseReservation(connection);
            return Interrupt();
        }
        relationId = dock.relationId;
        hostPortId = dock.hostPortId;
        visitorPortId = dock.visitorPortId;
        ticks = CaptureTicks;
        return false;
    }

    /// <summary>玩家取消：释放本次预约（不吞并、不留下半条关系）；自动交会引导交给玩家手动接管/清除。</summary>
    public void Cancel()
    {
        if (!string.IsNullOrEmpty(connection)) CraftDockingService.ReleaseReservation(connection);
        if (Docking && autoApproach && !approached && groupB >= 0 && Current.Game != null)
        {
            PhysicsCommands.ClearRendezvousGuidance(groupB);
        }
    }

    public bool Interrupt()
    {
        if (!string.IsNullOrEmpty(connection)) CraftDockingService.ReleaseReservation(connection);
        string why = string.IsNullOrEmpty(lastReason) ? UI.FlightDesk.T("PairChanged") : lastReason;
        lastReason = "";
        Messages.Message(why + (transferred > 0 ? $"  ·  {transferred:0.#} kg" : ""),
            MessageTypeDefOf.RejectInput,false);
        return false;
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref first,"first");
        Scribe_Values.Look(ref second,"second");
        Scribe_Values.Look(ref groupA,"groupA");
        Scribe_Values.Look(ref groupB,"groupB");
        Scribe_Values.Look(ref requested,"requested");
        Scribe_Values.Look(ref transferred,"transferred");
        Scribe_Values.Look(ref ticks,"elapsed");
        Scribe_Values.Look(ref lastTick,"lastTick");
        Scribe_Values.Look(ref connection,"connection","");
        Scribe_Values.Look(ref hostPortId,"hostPortId","");
        Scribe_Values.Look(ref visitorPortId,"visitorPortId","");
        Scribe_Values.Look(ref relationId,"relationId","");
        Scribe_Values.Look(ref supplyOperationId,"supplyOperationId","");
        Scribe_Values.Look(ref autoApproach,"autoApproach",false);
        Scribe_Values.Look(ref approached,"approached",false);
        Scribe_Values.Look(ref restoreAttempted,"restoreAttempted",false);
        Scribe_Values.Look(ref lastReason,"lastReason","");
    }
}
