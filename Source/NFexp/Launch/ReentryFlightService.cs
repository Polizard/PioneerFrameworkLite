using System;
using System.Collections.Generic;
using NFexp.Ground;
using NFexp.Payload;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Launch
{
    /// <summary>一次 R3 再入试验（A5）的 NFexp 状态（对应 LaunchRecord.missionKind == Reentry）。</summary>
    public sealed class ReentryFlightState : IExposable
    {
        public int launchId = -1;
        public int orderId = -1;
        public int mapId = -1;
        public int groupId = -1;
        public int entityId = -1;
        public int bodyId = -1;
        public double surfaceRadius;
        public double atmosphereTopMeters;
        /// <summary>0=等待入轨 1=离轨点火中 2=再入滑行 3=着陆制动 4=已落地待回收 5=结束。</summary>
        public int phase;
        public bool orbitAchieved;
        public bool CompletedOrbitalLeg => orbitAchieved && hasExitedAtmosphere;
        public double maxAltitudeMeters;
        public bool hasExitedAtmosphere;
        public double deorbitDvMps = DefaultDeorbitDvMps;
        public double departureTick = -1;
        public double departureBank;
        public double nextTrimTick;
        public double predictedMiss = -1;
        public double lastAltitudeMeters;
        public double lastGroundSpeedMps;
        public double lastRadialSpeedMps;
        public double lastFuelKg;
        public double startedTick;
        public double lastTick = -1;
        public string note = "";

        public const double DefaultDeorbitDvMps = 220.0;

        public void ExposeData()
        {
            Scribe_Values.Look(ref launchId, "nfRetLaunchId", -1);
            Scribe_Values.Look(ref orderId, "nfRetOrderId", -1);
            Scribe_Values.Look(ref mapId, "nfRetMapId", -1);
            Scribe_Values.Look(ref groupId, "nfRetGroupId", -1);
            Scribe_Values.Look(ref entityId, "nfRetEntityId", -1);
            Scribe_Values.Look(ref bodyId, "nfRetBodyId", -1);
            Scribe_Values.Look(ref surfaceRadius, "nfRetSurfaceRadius", 0.0);
            Scribe_Values.Look(ref atmosphereTopMeters, "nfRetAtmoTop", 0.0);
            Scribe_Values.Look(ref phase, "nfRetPhase", 0);
            Scribe_Values.Look(ref orbitAchieved, "nfRetOrbit", false);
            Scribe_Values.Look(ref maxAltitudeMeters, "nfRetMaxAlt", 0.0);
            Scribe_Values.Look(ref hasExitedAtmosphere, "nfRetExited", false);
            Scribe_Values.Look(ref departureTick, "nfDepartureTick", -1d);
            Scribe_Values.Look(ref departureBank, "nfDepartureBank", 0d);
            Scribe_Values.Look(ref nextTrimTick, "nfNextTrim", 0d);
            Scribe_Values.Look(ref predictedMiss, "nfPredictedMiss", -1d);
            Scribe_Values.Look(ref deorbitDvMps, "nfRetDeorbitDv", DefaultDeorbitDvMps);
            Scribe_Values.Look(ref lastAltitudeMeters, "nfRetLastAlt", 0.0);
            Scribe_Values.Look(ref lastGroundSpeedMps, "nfRetLastGroundSpeed", 0.0);
            Scribe_Values.Look(ref lastRadialSpeedMps, "nfRetLastVRad", 0.0);
            Scribe_Values.Look(ref lastFuelKg, "nfRetLastFuel", 0.0);
            Scribe_Values.Look(ref startedTick, "nfRetStartedTick", 0.0);
            Scribe_Values.Look(ref lastTick, "nfRetLastTick", -1.0);
            Scribe_Values.Look(ref note, "nfRetNote", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) note ??= "";
        }
    }

    /// <summary>
    /// **R3 再入试验适配器（A5）**：复用 PFL 正常入轨（LaunchMissionService → LaunchFromGround；
    /// 单件 DMSNF_ReentryVehicle，避免多 part 无图触地残骸），入轨后由本服务：
    /// 1) 在圆轨上做一次反向离轨点火（PFL StartBurn/物理步真实扣工质）；
    /// 2) 让 PFL 物理（重力 + T2 气动）完成再入减速；
    /// 3) 在稠密大气内（≤20 km）按“地表相对速度”做动力着陆制动（PFL BurnStep 实际推力/扣料），
    ///    直到 PFL 置 group.landed=true（真实安全接地，≤100 m/s）；
    /// 4) 通过 CompPayloadManifest 回收科学件；确认 PFL 飞行历史 hasExitedAtmosphere（真实出过大气层）、
    ///    载荷随箭且含科学件后，提交 ReentrySuccess/Reentry（A5）；崩溃/丢失/未回收均不结算。
    /// 与 A2 探空完全分离：missionKind=Reentry、事件=ReentrySuccess、occurrence=reentry-return；
    /// 不读取/不推断 A2 记录。使用 PFL 2026-12-28 通用接口 GroupSafelyLanded/GroupCrashed/GroupLandingEvent
    /// 与 SpaceEntityGroup.flightMaxAltitudeMeters/flightHasExitedAtmosphere 作为权威飞行历史/接地结果。
    /// </summary>
    public sealed class ReentryFlightService : GameComponent
    {
        private List<ReentryFlightState> flights = new();
        public const double TouchdownGroundSpeedMps = 18.0;
        public const double BrakeDesignNetAccelMps2 = 60.0;
        /// <summary>大气滑行转入末段制导的高度。仍由 PFL T2 计算实际阻力，推力按当前速度逐步申请。</summary>
        public const double LandingBrakeStartAltitudeMeters = 20000.0;

        public ReentryFlightService(Game game) { }
        public static ReentryFlightService? Instance => Current.Game?.GetComponent<ReentryFlightService>();
        public static ReentryFlightService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("ReentryFlightService requires Current.Game.");
            ReentryFlightService? s = game.GetComponent<ReentryFlightService>();
            if (s == null) { s = new ReentryFlightService(game); game.components.Add(s); }
            return s;
        }
        public IReadOnlyList<ReentryFlightState> Flights => flights;
        public ReentryFlightState? FindByLaunch(int launchId)
        {
            for (int i = 0; i < flights.Count; i++) if (flights[i] != null && flights[i].launchId == launchId) return flights[i];
            return null;
        }

        /// <summary>由 LaunchCoordinator 在轨道工位发射成功、记录建立后调用（missionKind=Reentry）。</summary>
        public ReentryFlightState Register(int launchId, int orderId, int mapId, int groupId, int entityId, int bodyId)
        {
            ReentryFlightState? existing = FindByLaunch(launchId);
            if (existing != null) return existing;
            var f = new ReentryFlightState
            {
                launchId = launchId, orderId = orderId, mapId = mapId, groupId = groupId, entityId = entityId, bodyId = bodyId,
                phase = 0, startedTick = Find.TickManager?.TicksGame ?? 0.0, note = "waiting for PFL circular orbit"
            };
            CelestialBodyInfo? body = bodyId >= 0 ? Current.Game?.GetComponent<CelestialBodyManager>()?.GetBodyById(bodyId) : null;
            if (body != null)
            {
                f.surfaceRadius = body.radius;
                f.atmosphereTopMeters = body.atmosphereThickness;
            }
            flights.Add(f);
            return f;
        }

        private SpaceGameComp? observedSpace;

        private void ObserveCrashes(SpaceGameComp? space)
        {
            if (ReferenceEquals(observedSpace, space)) return;
            if (observedSpace != null) observedSpace.GroupCrashed -= RecordCrash;
            observedSpace = space;
            if (space != null) space.GroupCrashed += RecordCrash;
        }

        // 物理步会在碰撞事件后立即删除编队。回调只保留证据，清单和结算仍在下一次 TickFlight 处理。
        private void RecordCrash(GroupLandingEvent impact)
        {
            var service = AerospaceGroundService.Instance;
            foreach (var f in flights)
            {
                if (f == null || f.groupId != impact.groupId || f.phase >= 4) continue;
                if (TryRecordCrash(service?.GetLaunch(f.launchId), impact)) return;
            }
        }

        public static bool TryRecordCrash(LaunchRecord? flight, GroupLandingEvent impact)
        {
            if (flight == null || flight.safeReturn || flight.settled || flight.crashSpeedMps >= 0 ||
                flight.missionKind is not (FirstFlightPreset.MissionReentry or FirstFlightPreset.MissionShuttle) ||
                impact.outcome != GroupLandingOutcome.Crashed || impact.groupId < 0 || impact.bodyId < 0 ||
                flight.groupId != impact.groupId || flight.targetBodyId != impact.bodyId ||
                !double.IsFinite(impact.groundSpeedMps) || impact.groundSpeedMps < 0) return false;

            flight.crashSpeedMps = impact.groundSpeedMps;
            flight.sourceNote += $"; PFL crash G{impact.groupId}: {impact.reason}, groundSpeed={impact.groundSpeedMps:0.0} m/s";
            return true;
        }

        /// <summary>
        /// T9 真实来船返航：PFL 碰撞事件只保留证据（速度/原因），真实损毁与交接仍在下一次 TickReturn 处理；
        /// 只认本次返航编队与同一天体，已接地/已交接/已结束的不重复记录。
        /// </summary>
        public static bool TryRecordCrash(TransportReturnState? flight, GroupLandingEvent impact)
        {
            if (flight == null || flight.safeReturn || flight.handoffConfirmed || flight.crashSpeedMps >= 0 || flight.phase >= 4 ||
                impact.outcome != GroupLandingOutcome.Crashed || impact.groupId < 0 || impact.bodyId < 0 ||
                flight.groupId != impact.groupId || flight.bodyId != impact.bodyId ||
                !double.IsFinite(impact.groundSpeedMps) || impact.groundSpeedMps < 0) return false;
            flight.crashSpeedMps = impact.groundSpeedMps;
            flight.note += $"; PFL crash G{impact.groupId}: {impact.reason}, groundSpeed={impact.groundSpeedMps:0.0} m/s";
            return true;
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (Current.Game == null || flights.Count == 0)
            {
                ObserveCrashes(null);
                return;
            }
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service == null) return;
            SpaceGameComp? sg = Current.Game.GetComponent<SpaceGameComp>();
            ObserveCrashes(sg);
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                ReentryFlightState f = flights[i];
                if (f == null) { flights.RemoveAt(i); continue; }
                try { TickFlight(service, sg, f); }
                catch (Exception e)
                {
                    Log.Error("[NFexp·再入] 控制循环异常：" + e);
                    LaunchRecord? rec = service.GetLaunch(f.launchId);
                    if (rec != null && !rec.settled) Fail(service, rec, f, "再入控制异常：" + e.Message, payloadLost: false);
                    else if (rec == null) flights.Remove(f);
                }
            }
        }

        private void TickFlight(AerospaceGroundService service, SpaceGameComp? sg, ReentryFlightState f)
        {
            LaunchRecord? rec = service.GetLaunch(f.launchId);
            if (rec == null) { flights.Remove(f); return; }
            if (rec.settled || f.phase >= 5) { flights.Remove(f); return; }
            if (sg == null) { Fail(service, rec, f, "缺少 SpaceGameComp，无法继续再入试验。", payloadLost: true); return; }
            if (service.forcedFlightFailure)
            {
                string why = string.IsNullOrEmpty(service.forcedFlightFailureReason) ? "调试注入：再入试验失败" : service.forcedFlightFailureReason;
                service.forcedFlightFailure = false; service.forcedFlightFailureReason = "";
                Fail(service, rec, f, why, payloadLost: true); return;
            }
            if (rec.crashSpeedMps >= 0)
            {
                string limit = rec.LandedTooFast ? $"，安全上限 {SpaceConstants.MaxSafeLandingSpeedMps:0} m/s" : "";
                Fail(service, rec, f, $"火箭坠毁，接地速度 {rec.crashSpeedMps:0.0} m/s{limit}。", payloadLost: true);
                return;
            }
            SpaceEntityGroup? group = sg.GetGroupById(f.groupId);
            if (group == null) { Fail(service, rec, f, "再入编队已不存在（坠毁/失联或已被销毁）。", payloadLost: true); return; }
            double tick = TimeScaleManager.GetPhysicsTickSafe();
            DVector3 pos = group.positionBody;
            DVector3 vel = group.velocityBody + group.pendingImpulse;
            double r = pos.magnitude;
            if (r <= 1e-6) { Fail(service, rec, f, "再入编队位置退化（r=0）。", payloadLost: true); return; }
            double alt = r - f.surfaceRadius;
            DVector3 up = pos / r;
            double vRad = DVector3.Dot(vel, up);
            // 通用 PFL 飞行历史（2026-12-28）：读 group 字段，不自己维护第二套权威；若尚未更新则用本地观察兜底显示。
            if (group.flightMaxAltitudeMeters > f.maxAltitudeMeters) f.maxAltitudeMeters = group.flightMaxAltitudeMeters;
            if (alt > f.maxAltitudeMeters) f.maxAltitudeMeters = alt;
            if (group.flightHasExitedAtmosphere) f.hasExitedAtmosphere = true;
            if (!f.hasExitedAtmosphere && f.atmosphereTopMeters > 0.0 && alt >= f.atmosphereTopMeters) f.hasExitedAtmosphere = true;
            f.lastTick = tick; f.lastAltitudeMeters = alt;

            CelestialBodyManager? bodies = Current.Game?.GetComponent<CelestialBodyManager>();
            DVector3 rel = vel - GetSurfaceState.CoRotationVelocity(bodies, f.bodyId, pos, tick);
            double groundSpeed = rel.magnitude;
            f.lastGroundSpeedMps = groundSpeed;
            f.lastRadialSpeedMps = DVector3.Dot(rel, up);
            var src = sg.GetGroupPropulsionSource(group);
            double fuel = src != null ? src.TotalPropellantMass : 0.0;
            f.lastFuelKg = fuel;

            // PFL 权威安全接地（GroupSafelyLanded / GroupCrashed 结果落在 group 字段；自然落地无事件旧路径也可 polling）。
            if (group.landed)
            {
                if (!RocketReturn.CheckContact(rec, group))
                {
                    Fail(service, rec, f, $"未在殖民地着陆（目标 {rec.homeTileId}，实际 {rec.contactTileId}），无法在原工位回收。", payloadLost: true);
                    return;
                }
                OnLanded(service, rec, f, sg, group, alt, tick);
                return;
            }
            if (!group.IsActive) { Fail(service, rec, f, "再入编队失活（IsActive=false）。", payloadLost: true); return; }
            if (!group.ContainsEntity(f.entityId)) { Fail(service, rec, f, "再入实体已不在编队中。", payloadLost: true); return; }

            LaunchMissionService? missions = LaunchMissionService.Instance;
            LaunchMission? mission = rec.missionId >= 0 ? missions?.GetMission(rec.missionId) : null;
            if (mission != null && (mission.status == LaunchMissionStatus.Failed || mission.status == LaunchMissionStatus.Cancelled) && !f.orbitAchieved)
            {
                Fail(service, rec, f, "入轨任务已失败/取消：" + (mission.statusMessage ?? mission.status.ToString()), payloadLost: true);
                return;
            }

            if (f.phase == 0)
            {
                if (group.IsCircularOrbit)
                {
                    f.orbitAchieved = true;
                    rec.orbitConfirmed = true;
                    if (rec.status == "in-flight") rec.status = "in-orbit";
                    if (f.departureTick < 0)
                    {
                        if (!RocketReturn.PlanFor(sg, group, rec, bodies, src, tick, out var predictor, out double available) ||
                            !predictor.TryWindow(pos, vel, f.deorbitDvMps, available - 175, out var plan))
                        {
                            Fail(service, rec, f, "没有燃料足够的返场窗口，保留在轨飞行器。", payloadLost: true, keepGroup: true);
                            return;
                        }
                        f.departureTick = tick + plan.Wait;
                        f.departureBank = plan.Bank;
                        Log.Message($"[NFexp·返场] L{f.launchId} 目标地块={rec.homeTileId} 等待={plan.Wait:F1}s 离轨预算={plan.Cost:F1}/{available:F1}m/s 转角={plan.Bank:F6}。");
                    }
                    if (tick < f.departureTick) return;
                    var tangent = (vel - up * vRad).normalized;
                    if (tangent.sqrMagnitude < 0.9) { Fail(service, rec, f, "圆轨切向速度退化，无法离轨。", payloadLost: true); return; }
                    var dv = ReturnPlanner.Departure(up, tangent, vel.magnitude, f.deorbitDvMps, f.departureBank);
                    group.StartBurn(dv);
                    if (!group.HasActiveBurn)
                    {
                        Fail(service, rec, f, "离轨点火被 PFL 拒绝（无可控核心/无工质/姿态或状态不满足）；A5 未执行。", payloadLost: true);
                        return;
                    }
                    f.phase = 1;
                    f.note += $"; orbit reached r={r / 1000.0:0} km, home tile={rec.homeTileId}, deorbit Δv={dv.magnitude:0} m/s";
                    Log.Message($"[NFexp·再入] L{f.launchId} 已入轨（r={r / 1000.0:0} km，alt={alt / 1000.0:0} km），开始离轨制动 Δv={dv.magnitude:0} m/s。");
                }
                else if (mission != null && mission.status == LaunchMissionStatus.Completed)
                {
                    Fail(service, rec, f, "入轨任务已结束但未建立圆轨（IsCircularOrbit=false），不能执行再入试验。", payloadLost: true);
                }
                return;
            }

            if (f.phase == 1)
            {
                if (!group.HasActiveBurn)
                {
                    f.phase = 2;
                    f.nextTrimTick = tick + 10;
                    f.note += $"; deorbit burn ended at alt={alt / 1000.0:0.0} km, groundSpeed={groundSpeed:0} m/s, fuel={fuel:0.#} kg";
                    Log.Message($"[NFexp·再入] L{f.launchId} 离轨制动结束：alt={alt / 1000.0:0.0} km，地表相对速度={groundSpeed:0} m/s，余油 {fuel:0.#} kg。");
                }
                return;
            }

            if (f.phase == 2 && alt <= LandingBrakeStartAltitudeMeters) f.phase = 3;
            if (f.phase == 2 && tick >= f.nextTrimTick && !group.HasActiveBurn && vRad < 0)
            {
                f.nextTrimTick = tick + (alt > 130000 ? 170 : alt > 100000 ? 20 : 9);
                if (RocketReturn.PlanFor(sg, group, rec, bodies, src, tick, out var planner, out double available))
                {
                    double cap = Math.Min(available - 105, alt > 100000 ? 45 : 15);
                    var impulse = planner.Trim(pos, vel, cap, out f.predictedMiss);
                    if (impulse.magnitude > 0.12)
                    {
                        group.StartBurn(impulse);
                        if (Prefs.DevMode) Log.Message($"[NFexp·修正] L{f.launchId} 高度={alt:F0}m 偏差={f.predictedMiss:F0}m 修正={impulse.magnitude:F2}m/s 余量={available:F1}m/s。");
                    }
                }
            }
            if (f.phase == 3)
            {
                bool braking = LandingGuidance.Command(sg, group, src, alt, up, rel,
                    sg.GetBodyGM(f.bodyId) / (r * r), BrakeDesignNetAccelMps2, TouchdownGroundSpeedMps);
                RocketReturn.Track(service, rec, alt, vRad, braking, group);
            }
        }

        private void OnLanded(AerospaceGroundService service, LaunchRecord rec, ReentryFlightState f, SpaceGameComp sg,
            SpaceEntityGroup group, double alt, double tick)
        {
            if (f.phase != 4)
            {
                f.phase = 4;
                double groundSpeed = group.lastLandingGroundSpeedMps >= 0 ? group.lastLandingGroundSpeedMps : f.lastGroundSpeedMps;
                f.note += $"; PFL safe landing at alt={alt:0.#} m, groundSpeed={groundSpeed:0.0} m/s, maxAlt={f.maxAltitudeMeters / 1000.0:0.0} km, exitedAtmo={f.hasExitedAtmosphere}";
                Log.Message($"[NFexp·再入] L{f.launchId} PFL 判定安全接地：接地速度 {groundSpeed:0.0} m/s，最高 {f.maxAltitudeMeters / 1000.0:0.0} km，出大气层={f.hasExitedAtmosphere}。");
            }
            GroundOrderRecord? order = service.GetOrder(f.orderId);
            CompLaunchPad? pad = order != null ? service.PadOf(order) : null;
            CompPayloadManifest? manifest = pad?.Manifest;
            Map? map = pad?.parent?.Map;
            bool needsRecovery = rec.missionKind != FirstFlightPreset.MissionShuttle || rec.payloadThingIds.Count > 0;
            if (needsRecovery && (manifest == null || map == null))
            {
                Fail(service, rec, f, "已安全接地，但发射工位/载荷清单已不存在，无法回收载荷。", payloadLost: true);
                return;
            }
            bool shuttle = string.Equals(rec.missionKind, FirstFlightPreset.MissionShuttle, StringComparison.Ordinal);
            RocketReturn.AcceptTouchdown(rec, group);
            rec.orbitConfirmed |= f.orbitAchieved;
            if (needsRecovery && manifest!.Status == PayloadManifestStatus.InFlight && !rec.MatchesManifest(manifest))
            {
                Fail(service, rec, f, "未找到本次飞行的载荷。", payloadLost: false);
                return;
            }
            if (pad != null && pad.CurrentOrder == null)
            {
                RocketReturn.TouchDown(pad, rec);
                if (!needsRecovery && rec.returnVehicle is { Ready:false }) return;
            }
            if (needsRecovery && manifest!.Status == PayloadManifestStatus.InFlight)
            {
                manifest.BeginRecovery(rec);
                return;
            }
            else if (needsRecovery && manifest!.Status != PayloadManifestStatus.Recovered)
            {
                Fail(service, rec, f, "已安全接地，但载荷清单状态为 " + manifest.Status + "（未随箭/已被销毁），无法证明科学件随再入返回并回收。", payloadLost: manifest.Status == PayloadManifestStatus.Lost);
                return;
            }
            var missing = new List<string>();
            if (!f.CompletedOrbitalLeg && !f.orbitAchieved) missing.Add("未完成入轨");
            if (!f.hasExitedAtmosphere) missing.Add($"未确认出过大气层（最高 {f.maxAltitudeMeters / 1000.0:0.0} km，大气顶 {f.atmosphereTopMeters / 1000.0:0.0} km）");
            if (!shuttle)
            {
                if (!rec.payloadTransferOk) missing.Add("起飞时载荷实物转移未成功");
                bool science = rec.payloadDefNames != null && rec.payloadDefNames.Contains(AerospaceConstants.SciencePayloadDefName);
                if (!science) missing.Add("本次起飞载荷清单不含科学实验载荷 " + AerospaceConstants.SciencePayloadDefName);
            }
            if (missing.Count > 0)
            {
                Fail(service, rec, f, "已安全接地但再入试验证据不完整：" + string.Join("；", missing), payloadLost: false);
                return;
            }
            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program == null) { Fail(service, rec, f, "缺少航天账本组件（AerospaceProgram），无法结算 A5。", payloadLost: false); return; }
            bool shuttleMission = string.Equals(rec.missionKind, FirstFlightPreset.MissionShuttle, StringComparison.Ordinal);
            var evt = new AerospaceEvent
            {
                sourceKind = shuttleMission ? "shuttle" : "reentry",
                sourceInstanceId = "launch:" + rec.launchId,
                occurrenceId = shuttleMission ? "shuttle-return" : "reentry-return",
                eventType = shuttleMission ? AerospaceConstants.EventShuttleFlight : AerospaceConstants.EventReentrySuccess,
                missionKind = shuttleMission ? AerospaceConstants.MissionShuttle : AerospaceConstants.MissionReentry,
                success = true,
                payloadDefNames = new List<string>(rec.payloadDefNames ?? new List<string>()),
                relatedId = "group:" + rec.groupId + ";entity:" + rec.entityId + ";order:" + rec.orderId,
                gameTick = tick,
                note = $"real {(shuttleMission ? "shuttle round trip (surface→orbit→reentry→surface)" : "orbital reentry test")}: PFL group.flightHasExitedAtmosphere={f.hasExitedAtmosphere}, maxAlt={f.maxAltitudeMeters:0} m, PFL landed=true; missionKind={(shuttleMission ? "Shuttle" : "Reentry")}"
            };
            ActivitySettlement s = program.Submit(evt);
            rec.settled = true;
            rec.endedTick = tick;
            rec.dataGain = s.accepted ? s.TotalGain : 0d;
            rec.orbitSuccess = s.accepted;
            rec.status = s.accepted ? "succeeded" : "failed";
            rec.settleSummary = s.summary;
            rec.failureReason = s.accepted ? "" : (shuttleMission ? "穿梭回收成功但 A9 结算被拒：" : "再入回收成功但 A5 结算被拒：") + s.rejectReason;
            rec.sourceNote += " " + f.note;
            if (s.accepted)
            {
                UI.FlightDesk.NotifyResult(service, rec);
                Log.Message($"[NFexp·再入] L{f.launchId} 成功：" + s.summary);
            }
            else
            {
                UI.FlightDesk.NotifyResult(service, rec);
                Log.Warning($"[NFexp·再入] L{f.launchId} 回收成功但结算被拒：" + s.rejectReason);
            }
            f.phase = 5;
            if (needsRecovery) ResetManifestForNextFlight(manifest, rec.launchId, "再入回收完成");
            try { sg.DestroyGroup(f.groupId, "再入试验段已回收（结果已记录）"); } catch (Exception e) { Log.Warning("[NFexp·再入] 清理已落地编队异常：" + e.Message); }
            flights.Remove(f);
        }

        private void Fail(AerospaceGroundService service, LaunchRecord rec, ReentryFlightState f, string why, bool payloadLost, bool keepGroup = false)
        {
            if (rec == null) { flights.Remove(f); return; }
            rec.settled = true;
            rec.endedTick = Find.TickManager?.TicksGame ?? 0.0;
            rec.orbitSuccess = false;
            rec.status = "failed";
            rec.failureReason = why;
            rec.settleSummary = (rec.missionKind == FirstFlightPreset.MissionShuttle
                ? "穿梭试验未达成 A9：" : "再入试验未达成 A5：") + why;
            rec.sourceNote += " " + f.note;
            GroundOrderRecord? order = service.GetOrder(f.orderId);
            CompLaunchPad? pad = order != null ? service.PadOf(order) : null;
            if (rec.MatchesManifest(pad?.Manifest))
            {
                if (payloadLost) pad!.Manifest!.TryMarkLost();
                ResetManifestForNextFlight(pad?.Manifest, f.launchId, "再入失败");
            }
            UI.FlightDesk.NotifyResult(service, rec);
            Log.Warning($"[NFexp·再入] L{f.launchId} 失败：{why}");
            f.phase = 5;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (!keepGroup && !rec.missedHome && sg != null && sg.GetGroupById(f.groupId) != null)
            {
                try { sg.DestroyGroup(f.groupId, "再入失败收束：" + why); } catch (Exception e) { Log.Warning("[NFexp·再入] 失败清理异常：" + e.Message); }
            }
            flights.Remove(f);
        }

        private static void ResetManifestForNextFlight(CompPayloadManifest? manifest, int launchId, string why)
        {
            if (manifest == null) return;
            try
            {
                string reason;
                if (manifest.Status == PayloadManifestStatus.InFlight)
                {
                    if (manifest.ArchiveAfterFlightSettled(out reason)) Log.Message($"[NFexp·再入] L{launchId} 载荷清单归档（{why}）：{reason}");
                }
                else if ((manifest.Status == PayloadManifestStatus.Recovered || manifest.Status == PayloadManifestStatus.Lost)
                    && manifest.TryResetForNextFlight(out reason))
                {
                    Log.Message($"[NFexp·再入] L{launchId} 载荷清单复位（{why}）：{reason}");
                }
            }
            catch (Exception e) { Log.Warning($"[NFexp·再入] L{launchId} 复位载荷清单异常：" + e.Message); }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref flights, "nfReentryFlights", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                flights ??= new List<ReentryFlightState>();
                flights.RemoveAll(f => f == null);
            }
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            ObserveCrashes(null);
            flights = new List<ReentryFlightState>();
        }

        public static string Describe(ReentryFlightState? f)
        {
            if (f == null) return "无再入飞行态";
            return $"L{f.launchId} G{f.groupId} 阶段={f.phase} 最高={f.maxAltitudeMeters / 1000.0:0}km 出大气层={f.hasExitedAtmosphere} " +
                $"高度={f.lastAltitudeMeters / 1000.0:0.00}km 地表速度={f.lastGroundSpeedMps:0}m/s 余油={f.lastFuelKg:0}kg {f.note}";
        }
    }
}
