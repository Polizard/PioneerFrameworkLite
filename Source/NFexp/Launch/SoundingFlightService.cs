using System;
using System.Collections.Generic;
using System.Text;
using NFexp.Ground;
using NFexp.Payload;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Launch
{
    /// <summary>一次探空飞行的 NFexp 控制器状态（IExposable；稳定 launchId 与 LaunchRecord 对应）。</summary>
    public sealed class SoundingFlightState : IExposable
    {
        public int launchId = -1;
        public int orderId = -1;
        public int mapId = -1;
        public int groupId = -1;
        public int entityId = -1;
        public int bodyId = -1;
        public double surfaceRadius;
        public double atmosphereTopMeters;
        public double targetApogeeRadius;
        public double maxAltitudeMeters;
        public bool ceilingReached;
        public double ceilingTick = -1;
        /// <summary>0=爬升 1=滑行 2=下降/着陆制动 3=已落地待回收 4=已结束。</summary>
        public int phase;
        public double startedTick;
        public double lastTick = -1;
        public double lastAltitudeMeters;
        public double lastRadialSpeed;
        public double lastFuelKg;
        public string note = "";

        public void ExposeData()
        {
            Scribe_Values.Look(ref launchId, "nfSndLaunchId", -1);
            Scribe_Values.Look(ref orderId, "nfSndOrderId", -1);
            Scribe_Values.Look(ref mapId, "nfSndMapId", -1);
            Scribe_Values.Look(ref groupId, "nfSndGroupId", -1);
            Scribe_Values.Look(ref entityId, "nfSndEntityId", -1);
            Scribe_Values.Look(ref bodyId, "nfSndBodyId", -1);
            Scribe_Values.Look(ref surfaceRadius, "nfSndSurfaceRadius", 0.0);
            Scribe_Values.Look(ref atmosphereTopMeters, "nfSndAtmoTop", 0.0);
            Scribe_Values.Look(ref targetApogeeRadius, "nfSndTargetApo", 0.0);
            Scribe_Values.Look(ref maxAltitudeMeters, "nfSndMaxAlt", 0.0);
            Scribe_Values.Look(ref ceilingReached, "nfSndCeiling", false);
            Scribe_Values.Look(ref ceilingTick, "nfSndCeilingTick", -1.0);
            Scribe_Values.Look(ref phase, "nfSndPhase", 0);
            Scribe_Values.Look(ref startedTick, "nfSndStartedTick", 0.0);
            Scribe_Values.Look(ref lastTick, "nfSndLastTick", -1.0);
            Scribe_Values.Look(ref lastAltitudeMeters, "nfSndLastAlt", 0.0);
            Scribe_Values.Look(ref lastRadialSpeed, "nfSndLastVRad", 0.0);
            Scribe_Values.Look(ref lastFuelKg, "nfSndLastFuel", 0.0);
            Scribe_Values.Look(ref note, "nfSndNote", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) note ??= "";
        }
    }

    /// <summary>TryStart 返回给 LaunchCoordinator 的发射结果（仅地面端身份/载荷信息；飞行态在 service 内）。</summary>
    public sealed class SoundingStartOutcome
    {
        public int groupId = -1;
        public int entityId = -1;
        public int bodyId = -1;
        public double atmosphereTopMeters;
        public double surfaceRadius;
        public bool payloadTransferOk;
        public List<string> payloadDefNames = new();
        public List<int> payloadThingIds = new();
    }

    /// <summary>
    /// **探空任务适配器**（设计稿 §3.3 第 1 条 / T5）：把“出大气层 → 弹道返回 → 安全落地并回收 → A2”
    /// 全部落在 NFexp 一侧，**不修改 PFL 后端**，只消费 PFL 公开物理与状态：
    /// · 载具 = 单件“探空试验段”（DMSNF_SoundingVehicle，引擎+10t 罐+载荷舱+控制核心）。
    ///   为什么单件：PFL CheckPlanetCollision 对多 part 无图编队触地一律残骸；单件则走
    ///   “接地速度 ≤ 100 m/s → LandGroup(landed=true)”的 PFL 权威安全着陆分支。
    /// · 物理 = 完全由 PFL SpaceGameComp 积分（重力/质量/推进剂/推力/轨迹），NFexp 只像
    ///   RocketLaunchController 一样给制导：垂直上升（闭环远地点）→ 滑行 → 恒定减速剖面的着陆制动。
    /// · 成功判据：PFL 置 group.landed=true（真实落地，非 NFexp 伪造）且本发曾达到
    ///   ≥ 大气顶 + 1 km（真实出大气层历史）；随后载荷实物经 CompPayloadManifest 放回地图，
    ///   再以 LaunchSuccess/Sounding 提交 A2（sourceInstanceId=launch:<launchId>，重放键稳定）。
    /// · 失败：坠毁/编队销毁/未出大气层/载荷未随箭或无法回收 → 只记录失败，不结算 A2；
    ///   多 part 设计直接拒绝（PFL 会判残骸，不能冒充探空）。
    /// </summary>
    public sealed class SoundingFlightService : GameComponent
    {
        private List<SoundingFlightState> flights = new();
        // 探空飞行期间保持 1 倍速：着陆制动是 2 s 物理步上的闭环，Superfast 的 dt=6~16 s 会破坏接地速度剖面。
        // 玩家原速度在全部探空结束后恢复（暂停仍由玩家控制；不序列化，读档后不恢复旧速度）。
        private TimeSpeed savedSpeed = TimeSpeed.Normal;
        private bool speedSaved;

        /// <summary>着陆制动目标垂直速度（m/s）：远小于 PFL 安全阈值 100 m/s，留足离散步长余量。</summary>
        public const double TouchdownVerticalSpeedMps = 12.0;
        /// <summary>着陆制动设计净减速度（m/s²）：限制在 60 以内，使 2 s 物理步（Normal）下的速度剖面稳定。</summary>
        public const double BrakeDesignNetAccelMps2 = 60.0;
        /// <summary>
        /// 上升段关机用的“无阻力预测远地点”超出大气顶的余量（m）。
        /// 为什么是 100 km 而不是 30 km：关机时仍在稠密大气内（约 30–40 km），PFL 自动 T2 气动
        /// 对 3×8 m 包络盒的 CdA≈3.15 m² 在上升段造成数百 m/s 的阻力损失；按无阻力预测在
        /// atmTop+30 km 关机实测只能到 ~97 km（差一点出不了大气层）。离线模拟（含 rho0=1.225、
        /// H=10340、CdA=3.15）显示余量 100 km 时满罐实测顶点 ~162 km、余油 ~2.9 t；要稳定越过
        /// 100 km 大气顶，满罐 10 t 需至少约 6.3 t（63 单位）推进剂，Validate 的 sounding-dv 门槛
        /// 按同一模型给出。该余量只用于关机判据；真实 apo 仍由 PFL 物理决定，成功后记录真实 maxAlt。
        /// </summary>
        public const double ApogeeMarginMeters = 100000.0;
        /// <summary>上升段单次点火 Δv 预算（m/s）；控制器会在预测远地点达标时提前 EndBurn。</summary>
        public const double AscentBurnDvBudget = 2600.0;
        /// <summary>探空起飞时在发射场上方的出生高度（m），与 PFL LaunchService.LaunchFromGround 同口径。</summary>
        public const double SpawnAltitudeMeters = 10000.0;

        public SoundingFlightService(Game game) { }

        public static SoundingFlightService? Instance => Current.Game?.GetComponent<SoundingFlightService>();

        public static SoundingFlightService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("SoundingFlightService requires Current.Game.");
            SoundingFlightService? service = game.GetComponent<SoundingFlightService>();
            if (service == null)
            {
                service = new SoundingFlightService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<SoundingFlightState> Flights => flights;

        public SoundingFlightState? FindByLaunch(int launchId)
        {
            for (int i = 0; i < flights.Count; i++)
                if (flights[i] != null && flights[i].launchId == launchId) return flights[i];
            return null;
        }

        // ── 起飞（由 LaunchCoordinator 在唯一发射入口内调用）──────────────────────────

        public bool TryStart(int launchId, AerospaceGroundService service, GroundOrderRecord order, CompLaunchPad pad,
            CompRocketAssembler assembler, CompPayloadManifest manifest, LaunchCheckResult check,
            out SoundingStartOutcome outcome, out string reason)
        {
            outcome = new SoundingStartOutcome();
            reason = "";
            if (service == null || order == null || pad?.parent == null || assembler == null) { reason = "发射工位/订单/组装器无效。"; return false; }
            Map? map = pad.parent.Map;
            if (map == null) { reason = "发射工位不在有效地图上。"; return false; }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { reason = "缺少 PFL SpaceGameComp，无法创建探空飞行实体。"; return false; }
            RocketDesignSpec design = assembler.Design;
            if (design?.parts == null || design.parts.Count != 1 || design.parts[0] == null
                || !string.Equals(design.parts[0].defName, FirstFlightPreset.PartSoundingVehicle, StringComparison.Ordinal))
            {
                reason = "探空只能使用单件探空试验段（" + FirstFlightPreset.PartSoundingVehicle + "）：当前设计为多 part 或其它载具；"
                    + "PFL 对多 part 无图编队触地一律判残骸，不能作为可回收探空。请用简易台的“载入探空预设并开工”。";
                return false;
            }
            float fuelKg = Math.Max(0f, check?.fuelKg ?? 0f);
            if (fuelKg <= 0.01f) { reason = "探空火箭没有推进剂（空罐不能起飞）。"; return false; }
            if (!LaunchSite.TryResolve(map, out LaunchSite site, out string siteReason)) { reason = "探空站点无法解析：" + siteReason; return false; }
            double atmTop = site.AtmosphereThickness;
            if (!(atmTop > 0.0)) { reason = "当前发射点天体的物理大气顶无效（atmosphereThickness ≤ 0），不能执行探空出大气层任务。"; return false; }
            double surfaceRadius = site.Radius;
            if (!(surfaceRadius > 0.0)) { reason = "站点天体半径无效。"; return false; }

            int groupId = sg.AllocGroupId();
            int entityId = sg.AllocEntityId();
            int factionId = Faction.OfPlayer?.loadID ?? 0;
            double nowTick = Find.TickManager?.TicksGame ?? 0.0;

            RocketDesignSpec flightSpec = FirstFlightPreset.Clone(design);
            flightSpec.rocketDefName = FirstFlightPreset.FinishedRocketDef;
            flightSpec.CabinType = RocketCabinType.None;
            flightSpec.fuelAmount = fuelKg;
            flightSpec.payloads = new List<RocketPayloadSpec>();
            List<SpacePart> parts = DesignPartAssembler.BuildParts(flightSpec, flightSpec.mapWidth, flightSpec.mapHeight,
                out _, includeUnknownDefs: false, includeCabin: false);
            if (parts.Count != 1) { reason = "探空载具装配后不是单件（实际 " + parts.Count + " 件）；拒绝起飞。"; return false; }
            PropellantTankComponentData? tank = parts[0].GetComponent<PropellantTankComponentData>();
            if (tank == null) { reason = "探空试验段缺少推进剂罐组件。"; return false; }
            if (tank.capacityKg <= 0.0) { reason = "探空试验段推进剂罐容量为 0。"; return false; }
            if (fuelKg > tank.capacityKg + 0.5f) { reason = $"探空燃料 {fuelKg:0.#} kg 超过罐容 {tank.capacityKg:0.#} kg；账本不一致，拒绝起飞。"; return false; }
            // 实存 = 地面逐罐账本读数（不是 Def 满罐）：直接写进飞行件推进剂镜像，随后由 PFL 推进源聚合。
            tank.massKg = fuelKg;
            // 100 kg 科学件是真实额外质量（设计 §2.2）：计入单件试验段的结构质量，使 PFL 的 TWR/加速度/接地判据
            // 与 NFexp 地面 Validate 用同一质量口径（干重 + 载荷 + 燃料）。
            HullMassComponent? hull = parts[0].GetComponent<HullMassComponent>();
            if (hull != null) hull.mass += Math.Max(0f, check?.payloadMassKg ?? 0f);

            // 出生状态：发射场上方 10 km、继承地表自转速度；与 LaunchService.LaunchFromGround 同口径。
            double physicsTick = TimeScaleManager.GetPhysicsTickSafe();
            var (posBody, birthVelBody) = GetSurfaceState.GroundStateAtLaunch(map, SpawnAltitudeMeters, site.BodyId);
            var (pos, birthVel) = site.ToWorld(posBody, birthVelBody, physicsTick);
            DVector3 upLocal = posBody.normalized;
            double cosTilt = Math.Max(-1.0, Math.Min(1.0, DVector3.Dot(DVector3.forward, upLocal)));
            DQuaternion launchRot = cosTilt > 1.0 - 1e-9 ? DQuaternion.identity
                : cosTilt < -1.0 + 1e-9 ? DQuaternion.AngleAxis(Math.PI, DVector3.up)
                : DQuaternion.AngleAxis(Math.Acos(cosTilt), DVector3.Cross(DVector3.forward, upLocal).normalized);

            var group = new SpaceEntityGroup(groupId, factionId)
            {
                IsActive = true,
                IsMovable = true,
                IsCollidable = true,
                CelestialBodyId = site.BodyId,
                attitudeRateScale = 3.0,
                exemptPlanetCollision = true,
                aeroAlignToAirflow = false
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)pos,
                velocitySystem = (SystemVec3)birthVel,
                rotation = launchRot
            };
            // 与 LaunchService 同序：先注册编队（此时尚未挂实体）→ 建实体/零件/推进 → 注册实体 → 编队挂实体。
            sg.RegisterGroup(group, GroupBirthKind.Instantiated);

            var entity = new SpaceEntity(entityId, factionId)
            {
                GroupId = groupId,
                HasMap = false,
                IsMovable = true,
                IsAffectedByGravity = true,
                CanInteract = false,
                IsSelectable = true
            };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetRotation((UnityEngine.Quaternion)launchRot);
            entity.SetParts(parts);
            bool propulsionBuilt = PartPropulsionBuilder.BuildForMapless(entity);
            if (!propulsionBuilt)
            {
                CleanupFailedSpawn(sg, groupId, group);
                reason = "探空试验段未能从零件合成推进源（缺少引擎/工质/储罐组件或推进剂 Def）。";
                return false;
            }
            // 先注册实体并挂进编队，之后才能读推进源/质量（与 LaunchService 同序）。
            sg.RegisterEntity(entity);
            group.AddEntity(entityId);
            // 起飞前硬校验：推力必须大于重力（TWR > 1），否则拒绝起飞且不留空间实体。
            var src0 = sg.GetGroupPropulsionSource(group);
            double thrustN = 0.0;
            if (src0 != null)
                for (int n = 0; n < src0.Networks.Count; n++) thrustN += src0.Networks[n].Thrust;
            double dryMass = entity.TotalMass;
            double propMass = src0 != null ? src0.TotalPropellantMass : 0.0;
            double gSurface = site.Mu / (site.Radius * site.Radius);
            double weightN = (dryMass + propMass) * gSurface;
            if (thrustN <= weightN)
            {
                CleanupFailedSpawn(sg, groupId, group);
                reason = $"推力不足：F={thrustN / 1000.0:0.#} kN ≤ 重力 {weightN / 1000.0:0.#} kN（TWR≤1）；拒绝探空起飞。";
                return false;
            }

            // 载荷实物所有权转移（清单 → 飞行清单；失败不复制，只标记丢失并让 A2 不结算）。
            bool payloadTransferOk = false;
            var payloadDefs = new List<string>();
            var payloadIds = new List<int>();
            if (manifest != null)
            {
                payloadTransferOk = manifest.TryTakeForLaunch(out List<Thing> moved, out string payloadReason);
                if (!payloadTransferOk)
                    Log.Error("[NFexp·探空] 起飞后载荷转移失败：" + payloadReason + "（飞行继续；A2 不会结算）");
                else
                {
                    foreach (Thing t in moved ?? new List<Thing>())
                    {
                        if (t?.def == null) continue;
                        payloadDefs.Add(t.def.defName);
                        payloadIds.Add(t.thingIDNumber);
                    }
                }
            }

            var flight = new SoundingFlightState
            {
                launchId = launchId, orderId = order.orderId, mapId = order.mapId,
                groupId = groupId, entityId = entityId, bodyId = site.BodyId,
                surfaceRadius = surfaceRadius, atmosphereTopMeters = atmTop,
                targetApogeeRadius = surfaceRadius + atmTop + ApogeeMarginMeters,
                maxAltitudeMeters = Math.Max(0.0, posBody.magnitude - surfaceRadius),
                phase = 0, startedTick = nowTick, lastTick = nowTick,
                lastAltitudeMeters = Math.Max(0.0, posBody.magnitude - surfaceRadius),
                lastFuelKg = (float)propMass,
                note = $"spawn alt={SpawnAltitudeMeters:0} m, fuel={fuelKg:0.#} kg, atmTop={atmTop:0} m, targetApo={surfaceRadius + atmTop + ApogeeMarginMeters:0} m"
            };
            flights.Add(flight);

            // 立即点火（上升控制随后每 tick 复核远地点并提前关机）。
            group.StartBurn(upLocal * AscentBurnDvBudget);
            // 探空飞行期间保持 Normal（见字段注释）；记录玩家原速度。
            LimitSpeed();

            outcome.groupId = groupId;
            outcome.entityId = entityId;
            outcome.bodyId = site.BodyId;
            outcome.atmosphereTopMeters = atmTop;
            outcome.surfaceRadius = surfaceRadius;
            outcome.payloadTransferOk = payloadTransferOk;
            outcome.payloadDefNames = payloadDefs;
            outcome.payloadThingIds = payloadIds;
            reason = $"探空已离台：group=G{groupId} entity=E{entityId} fuel={fuelKg:0.#} kg payload={(payloadTransferOk ? string.Join(",", payloadDefs) : "转移失败")}";
            Log.Message("[NFexp·探空] " + reason + "；" + flight.note);
            return true;
        }

        private static void CleanupFailedSpawn(SpaceGameComp sg, int groupId, SpaceEntityGroup group)
        {
            try { sg.DestroyGroup(groupId, "探空起飞前校验失败"); } catch (Exception e) { Log.Warning("[NFexp·探空] 起飞前清理异常：" + e.Message); }
        }

        // ── 每游戏 tick：探空制导 + 落地/失败收束（物理积分在 PFL 物理步）────────────────

        public void LimitSpeed()
        {
            var ticks = Find.TickManager;
            if (ticks == null || ticks.CurTimeSpeed is not (TimeSpeed.Fast or TimeSpeed.Superfast or TimeSpeed.Ultrafast)) return;
            if (!speedSaved) Messages.Message(UI.FlightDesk.T("FlightSpeed"), MessageTypeDefOf.NeutralEvent, false);
            savedSpeed = ticks.CurTimeSpeed;
            speedSaved = true;
            TimeScaleManager? manager = Current.Game?.GetComponent<TimeScaleManager>();
            if (manager != null) manager.SetGameSpeed(TimeSpeed.Normal);
            else ticks.CurTimeSpeed = TimeSpeed.Normal;
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (Current.Game == null) return;
            if (flights.Count == 0)
            {
                if (speedSaved)
                {
                    speedSaved = false;
                    TimeScaleManager? tsmRestore = Current.Game.GetComponent<TimeScaleManager>();
                    if (Find.TickManager is { CurTimeSpeed: TimeSpeed.Normal } ticks)
                    {
                        if (tsmRestore != null) tsmRestore.SetGameSpeed(savedSpeed);
                        else ticks.CurTimeSpeed = savedSpeed;
                    }
                }
                return;
            }
            LimitSpeed();
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service == null) return;
            SpaceGameComp? sg = Current.Game.GetComponent<SpaceGameComp>();
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                SoundingFlightState f = flights[i];
                if (f == null) { flights.RemoveAt(i); continue; }
                try { TickFlight(service, sg, f); }
                catch (Exception e)
                {
                    Log.Error("[NFexp·探空] 控制循环异常：" + e);
                    LaunchRecord? rec = service.GetLaunch(f.launchId);
                    if (rec != null && !rec.settled) Fail(service, rec, f, "探空控制异常：" + e.Message, payloadLost: false);
                    else if (rec == null) flights.RemoveAt(i);
                }
            }
        }

        private void TickFlight(AerospaceGroundService service, SpaceGameComp? sg, SoundingFlightState f)
        {
            LaunchRecord? rec = service.GetLaunch(f.launchId);
            if (rec == null) { flights.RemoveAt(flights.IndexOf(f)); return; }
            if (rec.settled || f.phase >= 4) { flights.RemoveAt(flights.IndexOf(f)); return; }
            if (sg == null) { Fail(service, rec, f, "缺少 SpaceGameComp，无法继续探空。", payloadLost: true); return; }
            if (service.forcedFlightFailure)
            {
                string why = string.IsNullOrEmpty(service.forcedFlightFailureReason) ? "调试注入：探空飞行失败" : service.forcedFlightFailureReason;
                service.forcedFlightFailure = false;
                service.forcedFlightFailureReason = "";
                Fail(service, rec, f, why, payloadLost: true);
                return;
            }
            SpaceEntityGroup? group = sg.GetGroupById(f.groupId);
            if (group == null)
            {
                Fail(service, rec, f, "探空编队已不存在（坠毁/失联或已被销毁）。", payloadLost: true);
                return;
            }
            double tick = TimeScaleManager.GetPhysicsTickSafe();
            DVector3 pos = group.positionBody;
            DVector3 vel = group.velocityBody + group.pendingImpulse;
            double r = pos.magnitude;
            if (r <= 1e-6) { Fail(service, rec, f, "探空编队位置退化（r=0）。", payloadLost: true); return; }
            double alt = r - f.surfaceRadius;
            DVector3 up = pos / r;
            double vRad = DVector3.Dot(vel, up);
            if (alt > f.maxAltitudeMeters) f.maxAltitudeMeters = alt;
            if (!f.ceilingReached && alt >= f.atmosphereTopMeters + 1000.0)
            {
                f.ceilingReached = true;
                f.ceilingTick = tick;
                Log.Message($"[NFexp·探空] L{f.launchId} 已出大气层：alt={alt / 1000.0:0.0} km ≥ 大气顶 {f.atmosphereTopMeters / 1000.0:0.0} km（真实高度历史）。");
            }
            f.lastTick = tick;
            f.lastAltitudeMeters = alt;
            f.lastRadialSpeed = vRad;

            // PFL 权威落地判据：LandGroup 已把编队置 landed=true（仅单件且接地速度 ≤ 100 m/s 会走到这里）。
            if (group.landed)
            {
                OnLanded(service, rec, f, sg, group, alt, tick);
                return;
            }
            if (!group.IsActive)
            {
                Fail(service, rec, f, "探空编队失活（IsActive=false）。", payloadLost: true);
                return;
            }
            // 关键件/载具完整性：探空依赖单件载具仍在。
            if (group.GetEntityIds().Count == 0 || !group.ContainsEntity(f.entityId))
            {
                Fail(service, rec, f, "探空实体已不在编队中。", payloadLost: true);
                return;
            }

            var src = sg.GetGroupPropulsionSource(group);
            double fuel = src != null ? src.TotalPropellantMass : 0.0;
            f.lastFuelKg = fuel;
            PhysicsStepContext ctx = ReadPhysicsStep();

            if (f.phase == 0)
            {
                // ── 上升段：满推力垂直上升；预测远地点达到目标即关机 ──
                double gm = sg.GetBodyGM(f.bodyId);
                double apo = ApoapsisRadius(pos, vel, gm);
                bool fuelLeft = fuel > 0.01;
                if (group.HasActiveBurn && (apo >= f.targetApogeeRadius || !fuelLeft))
                {
                    group.EndBurn();
                    f.phase = 1;
                    f.note += $"; ascent cutoff at alt={alt / 1000.0:0.0} km, apo≈{apo / 1000.0:0.0} km, fuel={fuel:0.#} kg";
                    group.exemptPlanetCollision = false;
                    group.aeroAlignToAirflow = false;
                    Log.Message($"[NFexp·探空] L{f.launchId} 上升关机：alt={alt / 1000.0:0.0} km, 预测远地点≈{apo / 1000.0:0.0} km（目标 {(f.targetApogeeRadius - f.surfaceRadius) / 1000.0:0.0} km），余油 {fuel:0.#} kg。");
                }
                else if (!group.HasActiveBurn && fuelLeft && apo < f.targetApogeeRadius)
                {
                    // 尚未点火/中途熄灭且仍在上升：重新点火（预算远大于所需，靠远地点闭环关机）。
                    group.StartBurn(up * AscentBurnDvBudget);
                }
                else if (!group.HasActiveBurn && !fuelLeft)
                {
                    f.phase = 1;
                    f.note += "; ascent ended with fuel exhausted";
                    group.exemptPlanetCollision = false;
                    group.aeroAlignToAirflow = false;
                }
                return;
            }

            if (f.phase == 1)
            {
                // ── 滑行：等过顶下坠 ──
                if (vRad < -1.0) f.phase = 2;
                return;
            }

            if (f.phase == 2)
            {
                // ── 下降/着陆制动：跟踪“当前高度下还能安全停住”的速度剖面 ──
                // aNet = 当前净减速度（推力/质量 − 当地重力）；vSafe(alt) = sqrt(vt² + 2·aBrake·(alt−余量))。
                double gm = sg.GetBodyGM(f.bodyId);
                double g = gm / (r * r);
                double thrust = 0.0;
                if (src != null)
                    for (int n = 0; n < src.Networks.Count; n++) thrust += src.Networks[n].Thrust;
                double dryPlusFuel = 0.0;
                foreach (int eid in group.GetEntityIds())
                {
                    SpaceEntity? e = sg.GetEntityById(eid);
                    if (e != null) dryPlusFuel += e.TotalMass;
                }
                double mass = dryPlusFuel + fuel;
                double aNet = mass > 1.0 ? thrust / mass - g : 0.0;
                if (!(aNet > 1.0) || fuel <= 0.01)
                {
                    if (group.HasActiveBurn) group.EndBurn();
                    return;
                }
                double aBrake = Math.Min(aNet * 0.8, BrakeDesignNetAccelMps2);
                if (aBrake < 1.0) aBrake = Math.Min(aNet, 1.0);
                double vt = TouchdownVerticalSpeedMps;
                double vSafe = SafeDescentSpeed(alt, aBrake, vt);
                if (vRad < -vSafe)
                {
                    // 需要减速：以“剖面速度 + 误差/dt”为命令减速度（限制在可用净减速度内），
                    // 由 PFL BurnStep 按 burnCommandAccel 实际节流并扣除工质；不施加任何免费冲量。
                    double dt = Math.Max(ctx.DtSeconds, 1.0 / 30.0);
                    double aCmd = BrakeAccel(vRad, vSafe, aNet, aBrake, dt);
                    double dvThisStep = aCmd * dt;
                    group.SetBurnCommand(up * dvThisStep, aCmd);
                }
                else if (group.HasActiveBurn)
                {
                    group.EndBurn();
                }
                return;
            }
        }

        /// <summary>
        /// 由状态向量求远地点半径（m）。用活力公式的比能 ε 与偏心率 e：a = -GM/(2ε)、r_a = a(1+e)；
        /// 近垂直弹道 e≈1 ⇒ r_a≈2a（**不能把半长轴 a 当远地点**）。ε≥0（达到逃逸速度）⇒ +∞。
        /// 公开静态纯函数，便于回归测试（2026-12-28 教训：误把 a 当 r_a 会多烧一倍油、烧干也到不了目标）。
        /// </summary>
        public static double ApoapsisRadius(DVector3 pos, DVector3 vel, double gm)
        {
            if (!(gm > 0.0)) return double.NaN;
            double r = pos.magnitude;
            if (!(r > 1e-6)) return double.NaN;
            double specific = 0.5 * vel.sqrMagnitude - gm / r;
            if (specific >= 0.0) return double.PositiveInfinity;
            DVector3 hVec = DVector3.Cross(pos, vel);
            double h2 = hVec.sqrMagnitude;
            double e = Math.Sqrt(Math.Max(0.0, 1.0 + 2.0 * specific * h2 / (gm * gm)));
            double a = -gm / (2.0 * specific);
            return a * (1.0 + e);
        }

        /// <summary>着陆制动速度剖面：当前高度下仍能以设计净减速度 aBrake 在离地 margin 处降到 vt 的最大下降速度。</summary>
        public static double SafeDescentSpeed(double altitudeMeters, double aBrake, double vt, double marginMeters = 40.0)
        {
            double altAbove = Math.Max(0.0, altitudeMeters - marginMeters);
            return Math.Sqrt(vt * vt + 2.0 * Math.Max(0.0, aBrake) * altAbove);
        }

        /// <summary>本步命令净减速度：剖面减速度 + 速度误差/dt，钳制到 [0, aNet]（aNet≤0 ⇒ 0，无法制动）。</summary>
        public static double BrakeAccel(double vRad, double vSafe, double aNet, double aBrake, double dt)
        {
            if (!(aNet > 0.0)) return 0.0;
            if (!(dt > 1e-6)) dt = 1.0 / 30.0;
            double dvNeed = (-vRad) - vSafe;
            double aCmd = aBrake + dvNeed / dt;
            if (aCmd < 0.0) aCmd = 0.0;
            if (aCmd > aNet) aCmd = aNet;
            return aCmd;
        }

        private readonly struct PhysicsStepContext
        {
            public readonly double DtSeconds;
            public PhysicsStepContext(double dt) { DtSeconds = dt; }
        }

        private static PhysicsStepContext ReadPhysicsStep()
        {
            TimeScaleManager? tsm = Current.Game?.GetComponent<TimeScaleManager>();
            float mult = tsm != null ? tsm.PhysicsSpeedMultiplier : 1f;
            // 与 PFL SpaceGameComp 同口径：dt = UPDATE_INTERVAL_TICKS(2) × 物理流速。仅用于把命令减速度换算成
            // 本步 Δv 预算；实际积分/时间基完全由 PFL 决定。
            double dt = Math.Max(1.0 / 30.0, 2.0 * Math.Max(1.0 / 60.0, mult));
            return new PhysicsStepContext(dt);
        }

        // ── 落地收束：回收载荷 → 结算 A2 → 清理编队 ──────────────────────────────

        private void OnLanded(AerospaceGroundService service, LaunchRecord rec, SoundingFlightState f,
            SpaceGameComp sg, SpaceEntityGroup group, double alt, double tick)
        {
            rec.ceilingConfirmed = f.ceilingReached;
            rec.safeReturn = true;
            if (f.phase != 3)
            {
                f.phase = 3;
                f.note += $"; touched down at alt={alt:0.#} m, maxAlt={f.maxAltitudeMeters / 1000.0:0.0} km";
                Log.Message($"[NFexp·探空] L{f.launchId} PFL 判定安全落地：alt={alt:0.#} m，接地最大高度 {f.maxAltitudeMeters / 1000.0:0.0} km，出大气层={f.ceilingReached}。");
            }
            // 1) 载荷回收（唯一归属：InFlight → 地图实物；失败可重试，不结算奖励）。
            GroundOrderRecord? order = service.GetOrder(f.orderId);
            CompLaunchPad? pad = order != null ? service.PadOf(order) : null;
            CompPayloadManifest? manifest = pad?.Manifest;
            Map? map = pad?.parent?.Map;
            if (manifest == null || map == null)
            {
                Fail(service, rec, f, "已安全落地，但发射工位/载荷清单已不存在，无法回收载荷。", payloadLost: true);
                return;
            }
            if (manifest.Status == PayloadManifestStatus.InFlight && !rec.MatchesManifest(manifest))
            {
                Fail(service, rec, f, "未找到本次飞行的载荷。", payloadLost: false);
                return;
            }
            if (manifest.Status == PayloadManifestStatus.InFlight)
            {
                IntVec3 cell = pad!.parent!.InteractionCell.IsValid ? pad.parent.InteractionCell : pad.parent.Position;
                if (!manifest.TryRecoverToMap(map, cell, out string recoverReason))
                {
                    f.note = "落地待回收：" + recoverReason;
                    // 下一 tick 再试；不提前结算 A2，也不把物品复制到地图。
                    return;
                }
                Log.Message($"[NFexp·探空] L{f.launchId} 载荷已回收至地图（唯一归属转移一次）。");
            }
            else if (manifest.Status != PayloadManifestStatus.Recovered)
            {
                Fail(service, rec, f, "已安全落地，但载荷清单状态为 " + manifest.Status + "（未随箭/已被销毁），无法证明科学件返回并回收。", payloadLost: manifest.Status == PayloadManifestStatus.Lost);
                return;
            }

            // 2) 成功判据：PFL 已落地 + 历史确实飞出大气层 + 起飞载荷转移成功且含科学件。
            var missing = new List<string>();
            if (!f.ceilingReached) missing.Add($"未达到大气层顶（最高 {f.maxAltitudeMeters / 1000.0:0.0} km，大气顶 {f.atmosphereTopMeters / 1000.0:0.0} km）");
            if (!rec.payloadTransferOk) missing.Add("起飞时载荷实物转移未成功");
            bool science = rec.payloadDefNames != null && rec.payloadDefNames.Contains(AerospaceConstants.SciencePayloadDefName);
            if (!science) missing.Add("本次起飞载荷清单不含科学实验载荷 " + AerospaceConstants.SciencePayloadDefName);
            if (missing.Count > 0)
            {
                Fail(service, rec, f, "已安全落地但探空证据不完整：" + string.Join("；", missing), payloadLost: false);
                return;
            }
            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program == null) { Fail(service, rec, f, "缺少航天账本组件（AerospaceProgram），无法结算 A2。", payloadLost: false); return; }
            var evt = new AerospaceEvent
            {
                sourceKind = "sounding",
                sourceInstanceId = "launch:" + rec.launchId,
                occurrenceId = "sounding-return",
                eventType = AerospaceConstants.EventLaunchSuccess,
                missionKind = AerospaceConstants.MissionSounding,
                success = true,
                payloadDefNames = new List<string>(rec.payloadDefNames ?? new List<string>()),
                relatedId = "group:" + rec.groupId + ";entity:" + rec.entityId + ";order:" + rec.orderId,
                gameTick = tick,
                note = $"real sounding flight: PFL landed=true, maxAlt={f.maxAltitudeMeters:0} m > atmTop={f.atmosphereTopMeters:0} m, payload recovered to map; sourceKind=sounding"
            };
            ActivitySettlement s = program.Submit(evt);
            rec.settled = true;
            rec.endedTick = tick;
            rec.dataGain = s.accepted ? s.TotalGain : 0d;
            rec.orbitSuccess = s.accepted;
            rec.status = s.accepted ? "succeeded" : "failed";
            rec.settleSummary = s.summary;
            rec.failureReason = s.accepted ? "" : "探空回收成功但 A2 结算被拒：" + s.rejectReason;
            rec.sourceNote += " " + f.note;
            if (s.accepted)
            {
                UI.FlightDesk.NotifyResult(service, rec);
                Log.Message($"[NFexp·探空] L{f.launchId} 成功：" + s.summary);
            }
            else
            {
                UI.FlightDesk.NotifyResult(service, rec);
                Log.Warning($"[NFexp·探空] L{f.launchId} 回收成功但 A2 被拒：" + s.rejectReason);
            }
            f.phase = 4;
            // 3) 下一次飞行前复位载荷清单（Recovered → Empty；实物已在发射工位旁地图上；不销毁、不复制）。
            ResetManifestForNextFlight(manifest, rec.launchId, "探空回收完成");
            // 4) 试验段为一次性探空载具：回收结果与载荷已记录，清理空间编队（不复制载荷/燃料）。
            try { sg.DestroyGroup(f.groupId, "探空试验段已回收（结果已记录）"); }
            catch (Exception e) { Log.Warning("[NFexp·探空] 清理已落地编队异常：" + e.Message); }
            flights.Remove(f);
        }

        private void Fail(AerospaceGroundService service, LaunchRecord rec, SoundingFlightState f, string why, bool payloadLost)
        {
            if (rec == null) { flights.Remove(f); return; }
            rec.settled = true;
            rec.endedTick = Find.TickManager?.TicksGame ?? 0.0;
            rec.orbitSuccess = false;
            rec.status = "failed";
            rec.failureReason = why;
            rec.settleSummary = "探空未达成 A2：" + why;
            rec.sourceNote += " " + f.note;
            GroundOrderRecord? orderFail = service.GetOrder(f.orderId);
            CompLaunchPad? padFail = orderFail != null ? service.PadOf(orderFail) : null;
            rec.ceilingConfirmed = f.ceilingReached;
            if (rec.MatchesManifest(padFail?.Manifest))
            {
                if (payloadLost) padFail!.Manifest!.TryMarkLost();
                ResetManifestForNextFlight(padFail?.Manifest, f.launchId, "探空失败");
            }
            UI.FlightDesk.NotifyResult(service, rec);
            Log.Warning($"[NFexp·探空] L{f.launchId} 失败：{why}");
            f.phase = 4;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg != null && sg.GetGroupById(f.groupId) != null)
            {
                try { sg.DestroyGroup(f.groupId, "探空失败收束：" + why); }
                catch (Exception e) { Log.Warning("[NFexp·探空] 失败清理异常：" + e.Message); }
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
                    if (manifest.ArchiveAfterFlightSettled(out reason))
                        Log.Message($"[NFexp·探空] L{launchId} 载荷清单归档（{why}）：{reason}");
                }
                else if ((manifest.Status == PayloadManifestStatus.Recovered || manifest.Status == PayloadManifestStatus.Lost)
                    && manifest.TryResetForNextFlight(out reason))
                {
                    Log.Message($"[NFexp·探空] L{launchId} 载荷清单复位（{why}）：{reason}");
                }
            }
            catch (Exception e)
            {
                Log.Warning($"[NFexp·探空] L{launchId} 复位载荷清单异常：" + e.Message);
            }
        }

        // ── 存档 ────────────────────────────────────────────────────────────────

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref flights, "nfSoundingFlights", LookMode.Deep);
            Scribe_Values.Look(ref speedSaved,"nfSoundingRestoreSpeed",false);
            Scribe_Values.Look(ref savedSpeed,"nfSoundingSpeed",TimeSpeed.Normal);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                flights ??= new List<SoundingFlightState>();
                flights.RemoveAll(f => f == null);
                // 读档后未完成的探空由本组件继续制导（物理编队/发射记录均由 PFL/地面服务持久化）。
            }
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            speedSaved = false;
            savedSpeed = TimeSpeed.Normal;
            flights = new List<SoundingFlightState>();
        }

        /// <summary>调试/报告用一行摘要。</summary>
        public static string Describe(SoundingFlightState? f)
        {
            if (f == null) return "无探空飞行态";
            var sb = new StringBuilder();
            sb.Append($"L{f.launchId} G{f.groupId} 阶段={f.phase} 最高={f.maxAltitudeMeters / 1000.0:0.0}km/大气顶={f.atmosphereTopMeters / 1000.0:0.0}km 出大气层={f.ceilingReached}");
            sb.Append($" 高度={f.lastAltitudeMeters / 1000.0:0.00}km 径向速度={f.lastRadialSpeed:0.0}m/s 余油={f.lastFuelKg:0.#}kg");
            if (!string.IsNullOrEmpty(f.note)) sb.Append(" 备注=").Append(f.note);
            return sb.ToString();
        }
    }
}