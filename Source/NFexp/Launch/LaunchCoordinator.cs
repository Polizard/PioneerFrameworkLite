using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NFexp.Ground;
using NFexp.Payload;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Launch
{
    public sealed class LaunchCheckIssue
    {
        public string code = "";
        public string message = "";
    }

    /// <summary>发射/倒计时前检查结果：阻塞项 + 操作员/操作位/燃料/质量/推重比/目标读数。</summary>
    public sealed class LaunchCheckResult
    {
        public bool ok;
        public List<LaunchCheckIssue> issues = new();
        public Pawn? operatorPawn;
        public int stationThingId = -1;
        public int consoleThingId = -1;
        public IntVec3 stationCell = IntVec3.Invalid;
        public bool isSimplePad;
        public float fuelKg;
        public float capacityKg;
        public float payloadMassKg;
        public double dryMassKg;
        public double thrustN;
        public double twr;
        public double idealDeltaV;
        public double surfaceGravity;
        public int targetBodyId = -1;
        public double targetRadiusMeters;
        public double targetAltitudeMeters;
        public bool researchOk;
        public bool payloadOk;
        public bool operatorOk;
        public bool powerOk;
        public bool siteOk;
        public bool designOk;
        /// <summary>T2：已挂载核心舱的挂载/质量分项（非运送任务为 0/-1）。</summary>
        public int mountId = -1;
        public double childDryMassKg;
        public double childFuelKg;
        public double usableFuelKg;
        public double totalMassKg;

        public string Summary
        {
            get
            {
                if (ok) return "全部检查通过";
                var sb = new StringBuilder();
                for (int i = 0; i < issues.Count; i++)
                {
                    if (i > 0) sb.Append("；");
                    sb.Append(issues[i].message);
                }
                return sb.ToString();
            }
        }

        public void Add(string code, string message)
            => issues.Add(new LaunchCheckIssue { code = code ?? "", message = message ?? "" });

        public bool Has(string code)
        {
            for (int i = 0; i < issues.Count; i++)
                if (issues[i].code == code) return true;
            return false;
        }
    }

    /// <summary>
    /// NF 发射协调器：唯一发射入口（只调用 LaunchMissionService.CreateMission/StartMission，不调用 PFL 的 BeginLaunch/DoLaunch/TriggerLaunch）。
    /// 状态流：完工待命 → 绑定实物与任务 → 装载/加注/检查 → 等待值守 → 倒计时 → 交接中 → 已离台 → 飞行结果。
    /// · 倒计时中任一条件变化（断电/离岗/取消/载荷或工位变化）都中断，保留原箭与剩余资源；
    /// · 释放前可取消；交接使用稳定 launchId；成功交接后一次性转移持有权并释放工位；
    /// · 正式发射 request.debug=false；值守由 NF 复查（PFL 在无图分支不查控制台/人员）。
    /// </summary>
    public static class LaunchCoordinator
    {
        public const string CodeSoundingUnsupported = "pfl-no-sounding-return";
        public const int WaitingForOperatorAbortTicks = 900;

        public static CompLaunchConsole? LinkedConsole(IEnumerable<CompLaunchConsole> candidates, int padId)
        {
            foreach (var console in candidates)
            {
                if (padId < 0) return null;
                if (console.LinkedPadThingId == padId) return console;
            }
            return null;
        }

        public static CompLaunchConsole? FindConsoleForPad(CompLaunchPad pad)
        {
            if (pad?.parent?.Map == null) return null;
            return LinkedConsole(Candidates(), pad.parent.thingIDNumber);
            IEnumerable<CompLaunchConsole> Candidates()
            {
                foreach (var console in MapCompCache.ConsolesOnMap(pad.parent.Map))
                    if (console?.parent?.Spawned == true && console.parent.Faction == Faction.OfPlayer &&
                        (console.Props.linkRadius <= 0 || (console.parent.Position - pad.parent.Position).LengthHorizontal <= console.Props.linkRadius + 0.001f))
                        yield return console;
            }
        }

        public static bool IsEligibleOperator(Pawn? pawn, Map? map, IntVec3 stationCell)
        {
            if (pawn == null || map == null || !stationCell.IsValid || !stationCell.InBounds(map) || !pawn.Spawned || pawn.Map != map || pawn.Dead || pawn.Downed) return false;
            if (!pawn.IsFreeColonist || pawn.Drafted || pawn.jobs == null || pawn.InMentalState) return false;
            if (pawn.CurJob is { playerForced: true } forced && forced.def != NfLaunchDefOf.DMSNF_LaunchControl) return false;
            if (pawn.workSettings == null || !pawn.workSettings.WorkIsActive(WorkTypeDefOf.Research)) return false;
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return false;
            if (!pawn.CanReach(stationCell, PathEndMode.OnCell, Danger.Deadly)) return false;
            return true;
        }

        public static bool IsAtStation(Pawn? pawn, IntVec3 stationCell, float range)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map == null || pawn.Dead || pawn.Downed) return false;
            if (!stationCell.IsValid) return false;
            float dx = pawn.Position.x - stationCell.x;
            float dz = pawn.Position.z - stationCell.z;
            float r = Math.Max(0.5f, range) + 0.5f;
            return dx * dx + dz * dz <= r * r;
        }

        public static bool CanAssign(Pawn? pawn, Map? map, IntVec3 station, int orderId)
            => station.IsValid && IsEligibleOperator(pawn, map, station)
                && AerospaceGroundService.Instance?.Orders.Any(o => o != null && o.Reserves(pawn!.thingIDNumber, orderId)) != true;

        public static Pawn? FindOperator(Map? map, IntVec3 stationCell, int preferredPawnId)
            => FindAvailableOperator(map, stationCell, preferredPawnId, -1);

        public static Pawn? FindAvailableOperator(Map? map, IntVec3 stationCell, int preferredPawnId, int orderId)
        {
            var orders = AerospaceGroundService.Instance?.Orders;
            bool Busy(Pawn pawn) => orders?.Any(o => o.Reserves(pawn.thingIDNumber, orderId)) == true;
            if (map == null || !stationCell.IsValid) return null;
            Pawn? preferred = preferredPawnId >= 0 ? MapCompCache.FindThingById(map, preferredPawnId) as Pawn : null;
            if (IsEligibleOperator(preferred, map, stationCell) && !Busy(preferred!)) return preferred;
            Pawn? best = null;
            float bestDist = float.MaxValue;
            foreach (Pawn p in map.mapPawns.FreeColonistsSpawned)
            {
                if (p == null || p.thingIDNumber == preferredPawnId) continue;
                if (Busy(p) || !IsEligibleOperator(p, map, stationCell)) continue;
                float dist = (p.Position - stationCell).LengthHorizontalSquared;
                if (dist < bestDist || (dist == bestDist && (best == null || p.thingIDNumber < best.thingIDNumber)))
                {
                    bestDist = dist;
                    best = p;
                }
            }
            return best;
        }

        public static float CountdownDelaySeconds(CompLaunchPad pad, CompLaunchConsole? console)
        {
            if (!pad.IsSimple && console != null) return Math.Max(0f, console.Props.launchDelayGameSeconds);
            return Math.Max(0f, pad.Props.launchDelayGameSeconds);
        }

        public static LaunchCheckResult Validate(AerospaceGroundService service, GroundOrderRecord? order, bool forCountdown, bool requireOperatorOnStation)
        {
            var result = new LaunchCheckResult();
            if (service == null || order == null) { result.Add("no-order", "缺少订单。"); result.ok = false; return result; }
            Map? map = service.MapOf(order);
            if (map == null) { result.Add("no-map", "地面地图不存在。"); result.ok = false; return result; }
            CompLaunchPad? pad = service.PadOf(order);
            if (pad?.parent == null) { result.Add("no-pad", "发射工位不存在或被拆除。"); result.ok = false; return result; }
            result.isSimplePad = pad.IsSimple;
            CraftMountService? mountService = CraftMountService.Instance;
            CraftMountRecord? transportMount = null;
            if (order.intent == GroundOrderIntent.TransportCraft)
            {
                transportMount = order.craftId >= 0 ? mountService?.FindActiveForHost(order.craftId) : null;
                if (transportMount == null)
                    result.Add("transport-not-mounted", NFexp.UI.FlightDesk.T("TransportNotMounted"));
                else if (transportMount.state != CraftMountState.Mounted)
                    result.Add("transport-in-flight", "运送任务已发射/分离，不能再次发射。");
                else
                {
                    result.mountId = transportMount.mountId;
                    result.childDryMassKg = transportMount.childDryMassKg;
                    result.childFuelKg = transportMount.childTanks.Sum(t => (double)t.actualKg);
                }
            }

            if (forCountdown)
            {
                if (order.phase == GroundOrderPhase.Countdown) result.Add("already-countdown", "倒计时已经进行中。");
                else if (order.phase != GroundOrderPhase.Built) result.Add("order-phase", $"订单状态为 {order.phase}，需要「已完工待命」才能准备发射。");
            }
            else
            {
                if (order.phase != GroundOrderPhase.Countdown) result.Add("order-phase", $"订单状态为 {order.phase}，不能在当前状态下释放发射。");
            }

            CompRocketAssembler? assembler = pad.Assembler;
            if (assembler == null) result.Add("no-assembler", "发射工位缺少 PFL 组装器组件（CompRocketAssembler）。");
            else
            {
                if (assembler.State != AssemblerState.Complete) result.Add("not-complete", $"工位尚未完工（当前 {assembler.StateText}）。");
                Thing? site = assembler.ConstructionSite;
                if (site == null || site.def?.defName != FirstFlightPreset.FinishedRocketDef)
                    result.Add("no-rocket", "工位上没有完工的整箭实物（PF_FinishedAssemblyRocket）。");
            }

            if (order.ServicePending || GroundCrew.Worker(pad.parent) != null) result.Add("ground-work", NFexp.UI.FlightDesk.T("GroundBusy"));
            if (!pad.Powered) result.Add("pad-power", "发射工位断电（CompPowerTrader.PowerOn=false）；请恢复供电后重试。");

            // 操作位 / 控制台
            if (pad.IsSimple)
            {
                result.stationThingId = pad.parent.thingIDNumber;
                result.stationCell = pad.OperatorStation;
                if (!result.stationCell.IsValid) result.Add("no-station", "简易台没有可用操作位。");
            }
            else
            {
                CompLaunchConsole? console = FindConsoleForPad(pad);
                if (console == null)
                {
                    result.Add("no-console", "缺少同图关联的发射控制台（DMSNF_LaunchConsole）；请建造并在控制台面板关联本工位。");
                }
                else
                {
                    result.stationThingId = console.parent.thingIDNumber;
                    result.consoleThingId = console.parent.thingIDNumber;
                    if (order.phase == GroundOrderPhase.Countdown && order.consoleThingId != result.consoleThingId)
                        result.Add("console-changed", "NFexp_UI_LinkLost".Translate());
                    result.stationCell = console.parent.InteractionCell;
                    if (!console.Powered) result.Add("console-power", "发射控制台断电（CompPowerTrader.PowerOn=false）。");
                }
            }
            result.powerOk = !result.Has("pad-power") && !result.Has("console-power");

            // 成品船籍
            CraftRecord? craft = order.craftId >= 0 ? CraftRegistry.Instance?.Get(order.craftId) : null;
            if (craft == null) result.Add("no-craft", "订单缺少成品船籍（CraftRecord）；等待完工同步或检查登记。");
            else if (craft.state == CraftState.Designing || craft.state == CraftState.UnderConstruction || craft.state == CraftState.Destroyed || craft.state == CraftState.Merged)
                result.Add("craft-state", $"成品船籍状态为 {craft.state}，不能绑定发射任务。");

            // 研究开放（任务开始与成功时均核对）
            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program == null)
            {
                result.Add("no-program", "缺少航天账本组件（AerospaceProgram）。");
            }
            else
            {
                var task = FlightTask.For(order.missionKind);
                if (task == null)
                {
                    result.Add("unsupported-mission", "未注册的发射任务。");
                    return result;
                }
                string eventType = task.Event;
                string mission = task.Mission;
                List<ActivityRule> locked = program.GetLockedActivities(eventType, mission);
                if (locked.Count > 0)
                {
                    result.Add("research-locked", "所需研究未完成：" + string.Join("、", locked.Select(r => r.defName))
                        + "（任务开始与成功时均核对开放研究）。");
                }
                else result.researchOk = true;
            }

            // 查询保持只读。只有确认操作会转移物品。
            CompPayloadManifest? manifest = pad.Manifest;
            if (manifest == null)
            {
                result.Add("no-manifest", "工位缺少载荷清单组件（CompPayloadManifest）。");
            }
            else
            {
                result.payloadMassKg = manifest.TotalMassKg;
                var task = FlightTask.For(order.missionKind);
                var names = manifest.Items.Select(t => t.def.defName).ToList();
                if (task != null && !task.CanServe(manifest))
                    result.Add("incompatible-pad", "工位不支持本次任务所需的载荷。");
                else if (manifest.Status is not (PayloadManifestStatus.Loaded or PayloadManifestStatus.Empty) ||
                    (manifest.Status == PayloadManifestStatus.Loaded) != (names.Count > 0) ||
                    names.Count > manifest.Props.maxItems || names.Any(name => !manifest.AllowedDefNames.Contains(name)))
                    result.Add("manifest-invalid", "载荷清单状态、容量或类型不符合工位限制。");
                else if (task == null || !task.Satisfied(names))
                    result.Add(names.Count == 0 ? "no-payload" : "payload-mismatch", "缺少任务要求的载荷。");
                else result.payloadOk = true;
            }

            // 质量 / 推重比 / 目标
            FuelSummary? fuel = FuelingBridge.FuelSummaryOf(order);
            if (fuel == null)
            {
                result.Add("no-fuel", "缺少燃料账本（等待完工同步/加注）。");
            }
            else
            {
                result.fuelKg = fuel.totalActualKg;
                result.capacityKg = fuel.totalCapacityKg;
                if (fuel.tanks.Count == 0) result.Add("no-tanks", "尚未建立逐罐燃料账本（等待完工同步）。");
                if (fuel.totalActualKg <= 0.001f) result.Add("empty-tank", "空罐不能起飞：当前燃料 0 kg。");
            }

            if (assembler != null && FuelingBridge.TryGetDesignStats(assembler.Design, out double dry, out double thrust, out double ve, out string designReason))
            {
                result.designOk = true;
                result.dryMassKg = dry;
                result.thrustN = thrust;
                if (FuelingBridge.TryGetSurfaceGravity(map, out int bodyId, out double g, out double targetRadius, out double targetAltitude, out string siteReason))
                {
                    result.siteOk = true;
                    result.targetBodyId = bodyId;
                    result.targetRadiusMeters = targetRadius;
                    result.targetAltitudeMeters = targetAltitude;
                    result.surfaceGravity = g;
                    if (fuel != null)
                    {
                    // T2：已挂载 C 的干重与油量都计入总质量（各一次），但 C 的油不供 L 使用、C 引擎不在 L 活动级。
                    double attachedDry = transportMount?.childDryMassKg ?? 0.0;
                    double attachedFuel = transportMount?.childTanks.Sum(t => (double)t.actualKg) ?? 0.0;
                    RocketMassEstimate mass = NfFuelingCore.Estimate(dry + attachedDry + attachedFuel, result.payloadMassKg,
                        fuel.totalActualKg, thrust, ve, g);
                    result.childDryMassKg = attachedDry;
                    result.childFuelKg = attachedFuel;
                    result.usableFuelKg = fuel.totalActualKg;
                    result.totalMassKg = mass.totalMassKg;
                    result.twr = mass.twr;
                    result.idealDeltaV = mass.idealDeltaV;
                    if (transportMount != null && mass.twr > 1 && fuel.totalActualKg > 0)
                    {
                        double minimum = StationCarrier.SiteMinimum(map, bodyId, g, targetRadius, targetAltitude);
                        if (!double.IsFinite(minimum)) result.Add("site", NFexp.UI.FlightDesk.T("SiteBlocked"));
                        else if (!StationCarrier.HasBudget(mass, minimum))
                        {
                            double fullDeltaV = NfFuelingCore.IdealDeltaV(ve,
                                mass.totalMassKg - mass.fuelMassKg + fuel.totalCapacityKg, mass.dryMassKg + mass.payloadMassKg);
                            result.Add("carrier-dv", StationCarrier.Shortfall(mass.idealDeltaV, minimum, fullDeltaV >= minimum));
                        }
                    }
                        if (thrust <= 0.0) result.Add("no-thrust", "设计没有可用推力（推进器缺失/参数为 0）。");
                        else if (mass.twr <= 1.0)
                            result.Add("low-twr", $"推力不足：TWR={mass.twr:F2} ≤ 1（干重 {dry / 1000.0:F2} t + 随船干重 {attachedDry / 1000.0:F2} t + 载荷 {result.payloadMassKg:0.#} kg + 可用燃料 {fuel.totalActualKg / 1000.0:F2} t + 随船不可用燃料 {attachedFuel / 1000.0:F2} t，推力 {thrust / 1000.0:F0} kN，地表 g={g:F2} m/s²）。");
                        if (pad.IsSimple)
                        {
                            // 探空硬条件（设计 §3.3）：单件探空试验段 + 有效大气层 + 足以“出大气层→弹道返回→着陆制动”的 Δv。
                            List<DesignPartSpec>? dparts = assembler.Design?.parts;
                            if (dparts == null || dparts.Count != 1 || dparts[0] == null
                                || !string.Equals(dparts[0].defName, FirstFlightPreset.PartSoundingVehicle, StringComparison.Ordinal))
                                result.Add("sounding-design", "探空只能使用单件探空试验段（" + FirstFlightPreset.PartSoundingVehicle + "）：当前设计不是探空预设；PFL 对多 part 无图编队触地一律残骸，不能作为可回收探空。请用简易台的“载入探空预设并开工”。");
                            CelestialBodyInfo? body = Current.Game?.GetComponent<CelestialBodyManager>()?.GetBodyById(result.targetBodyId);
                            if (body == null || !(body.atmosphereThickness > 0.0) || !(body.radius > 0.0) || !(body.gravitationalParameter > 0.0))
                                result.Add("sounding-atmosphere", "当前发射点天体没有有效物理大气层（atmosphereThickness/半径/GM 无效），不能执行探空出大气层任务。");
                            else
                            {
                                double r0 = body.radius + SoundingFlightService.SpawnAltitudeMeters;
                                double rApo = body.radius + body.atmosphereThickness + SoundingFlightService.ApogeeMarginMeters;
                                double dvToApo = Math.Sqrt(Math.Max(0.0, 2.0 * body.gravitationalParameter * (1.0 / r0 - 1.0 / rApo)));
                                // 经验预算（含 PFL T2 气动阻力/上升与着陆制动重力损失）：约 2.3×真空能量Δv + 450。
                                // 与 SoundingFlightService.ApogeeMarginMeters=100 km 的关机目标配套；离线模拟（含阻力）
                                // 显示满罐 10 t 至少约 6.3 t 才能稳定越过 100 km 大气顶并完成动力着陆。
                                double requiredIdealDv = 2.3 * dvToApo + 450.0;
                                if (mass.idealDeltaV < requiredIdealDv)
                                {
                                    double baseMass = Math.Max(1.0, dry + result.payloadMassKg);
                                    double minFuelKg = baseMass * (Math.Exp(requiredIdealDv / Math.Max(1.0, ve)) - 1.0);
                                    double minUnits = Math.Ceiling(minFuelKg / NfFuelingCore.ChemfuelKgPerUnit);
                                    result.Add("sounding-dv", $"探空推进剂不足：理论 Δv={mass.idealDeltaV / 1000.0:F2} km/s，至少需约 {requiredIdealDv / 1000.0:F2} km/s（含大气阻力、上升与着陆制动重力损失余量）；请给简易台加注更多化合燃料（约 ≥ {minUnits:0} 单位 = {minUnits * NfFuelingCore.ChemfuelKgPerUnit / 1000.0:F1} t；满罐 100 单位）。");
                                }
                            }
                        }
                    }
                }
                else
                {
                    result.Add("site", siteReason);
                }
            }
            else
            {
                result.Add("design", "无法读取设计/推进器：" + FuelingBridge.TryGetDesignStats(assembler?.Design, out _, out _, out _, out string why) + why);
            }

            // 值守操作员
            if (requireOperatorOnStation)
            {
                Pawn? op = order.operatorPawnId >= 0 ? MapCompCache.FindThingById(map, order.operatorPawnId) as Pawn : null;
                float range = pad.Props.operatorRange;
                if (op == null || !IsEligibleOperator(op, map, result.stationCell) || !Operating(op.CurJob,result.stationCell))
                {
                    result.Add("operator-gone", "值守操作员已离岗/失能/不满足条件（需自由殖民者、研究工作启用、可操作、能到达操作位）。");
                }
                else if (!IsAtStation(op, result.stationCell, range))
                {
                    result.Add("operator-not-at-station", $"值守操作员 {op.LabelShort} 未到岗（需在操作位 {range:0.#} 格内）。");
                }
                else
                {
                    result.operatorPawn = op;
                    result.operatorOk = true;
                }
            }
            else
            {
                int chosenId = forCountdown ? order.assignedPawnId : order.operatorPawnId;
                Pawn? op = chosenId < 0 && forCountdown
                    ? FindAvailableOperator(map, result.stationCell, -1, order.orderId)
                    : MapCompCache.FindThingById(map,chosenId) as Pawn;
                if (chosenId >= 0 && !CanAssign(op,map,result.stationCell,order.orderId))
                {
                    result.Add("operator-gone", UI.FlightDesk.T("UnavailableCrew"));
                    return result;
                }
                if (op == null)
                    result.Add("no-operator", "缺少可用值守操作员：需要一名自由殖民者、可操作、研究工作启用、能到达操作位。");
                else
                {
                    result.operatorPawn = op;
                    result.operatorOk = true;
                }
            }

            result.ok = result.issues.Count == 0;
            return result;
        }

        public static bool Operating(Job? job, IntVec3 stationCell) =>
            job != null && job.def == NfLaunchDefOf.DMSNF_LaunchControl && job.targetA.Cell == stationCell;

        private static void AssignOperatorJob(Pawn pawn, IntVec3 stationCell)
        {
            if (pawn?.jobs == null || !stationCell.IsValid) return;
            Job? current = pawn.jobs.curJob;
            if (Operating(current, stationCell)) return;
            Job job = JobMaker.MakeJob(NfLaunchDefOf.DMSNF_LaunchControl, stationCell);
            pawn.jobs.StartJob(job, JobCondition.InterruptForced);
        }

        private static void ReleaseOperatorJob(GroundOrderRecord order)
        {
            if (order == null || order.operatorPawnId < 0) return;
            Map? map = CraftRegistry.FindMap(order.mapId);
            if (map == null) return;
            Pawn? pawn = MapCompCache.FindThingById(map, order.operatorPawnId) as Pawn;
            if (pawn?.jobs?.curJob != null && pawn.jobs.curJob.def == NfLaunchDefOf.DMSNF_LaunchControl)
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
        }

        public static void ReleaseSite(CompLaunchPad pad, CompRocketAssembler assembler, GroundOrderRecord order)
        {
            if (order.phase != GroundOrderPhase.Launched || pad.OrderId != order.orderId) return;
            pad.SetOrderId(-1);
            if (assembler.State == AssemblerState.Complete && !assembler.StartNewRocket())
                Log.Warning("[NFexp] 工位未能释放，请核对组件中的材料订单。");
        }

        public static bool TryBeginCountdown(int orderId, out string reason)
        {
            reason = "";
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service == null) { reason = "缺少地面服务（AerospaceGroundService）。"; return false; }
            GroundOrderRecord? order = service.GetOrder(orderId);
            if (order == null) { reason = $"订单 #{orderId} 不存在。"; return false; }
            if (!order.CanTransfer) { reason = NFexp.UI.FlightDesk.T("Changed"); return false; }
            // 显式发射命令可自动选择附近允许使用的科学件，普通检查不取料。
            LaunchCheckResult check = Validate(service, order, forCountdown: true, requireOperatorOnStation: false);
            if (!check.ok)
            {
                reason = check.Summary;
                order.lastReason = "无法准备发射：" + reason;
                return false;
            }
            Map? map = service.MapOf(order);
            CompLaunchPad? pad = service.PadOf(order);
            if (map == null || pad?.parent == null || check.operatorPawn == null) { reason = "缺少地图/工位/操作员。"; return false; }

            CompLaunchConsole? console = pad.IsSimple ? null : FindConsoleForPad(pad);
            float delay = CountdownDelaySeconds(pad, console);
            order.service.Disconnect();
            order.phase = GroundOrderPhase.Countdown;
            order.countdownTicksTotal = Math.Max(1, (int)Math.Round(delay * 60.0));
            order.countdownTicksLeft = order.countdownTicksTotal;
            order.operatorPawnId = check.operatorPawn.thingIDNumber;
            order.consoleThingId = check.consoleThingId;
            order.waitingForOperatorTicks = 0;
            order.lastReason = "等待操作员到岗…";
            AssignOperatorJob(check.operatorPawn, check.stationCell);
            if (!Operating(check.operatorPawn.CurJob,check.stationCell))
            {
                reason=UI.FlightDesk.T("UnavailableCrew");
                CancelCountdown(order.orderId, reason, silent:true);
                return false;
            }
            reason = $"倒计时 {delay:0.#} 游戏秒；操作员 {check.operatorPawn.LabelShort} 前往操作位，到岗后开始计时（释放前可取消）。";
            UI.FlightDesk.NotifyPad(pad, check.operatorPawn.LabelShort+" · "+UI.FlightDesk.T("Waiting"), MessageTypeDefOf.NeutralEvent);
            return true;
        }

        public static void CancelCountdown(int orderId, string reason, bool silent = false)
        {
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            GroundOrderRecord? order = service?.GetOrder(orderId);
            if (order == null || order.phase != GroundOrderPhase.Countdown) return;
            ReleaseOperatorJob(order);
            order.phase = GroundOrderPhase.Built;
            order.countdownTicksLeft = 0;
            order.countdownTicksTotal = 0;
            order.waitingForOperatorTicks = 0;
            order.operatorPawnId = -1;
            order.consoleThingId = -1;
            order.lastReason = "倒计时已中断：" + (string.IsNullOrEmpty(reason) ? "未说明原因" : reason);
            if (!silent) UI.FlightDesk.NotifyPad(service?.PadOf(order), UI.FlightDesk.T("Aborted"), MessageTypeDefOf.CautionInput);
            Log.Message($"[NFexp·发射] 订单 #{order.orderId} 倒计时中断：{reason}");
        }

        /// <summary>每游戏 tick 推进倒计时（由 AerospaceGroundService.GameComponentTick 调用）。</summary>
        public static void TickCountdown(AerospaceGroundService service, GroundOrderRecord order)
        {
            if (service == null || order == null || order.phase != GroundOrderPhase.Countdown) return;
            LaunchCheckResult check = Validate(service, order, forCountdown: false, requireOperatorOnStation: false);
            if (!check.ok)
            {
                CancelCountdown(order.orderId, check.Summary);
                return;
            }
            Map? map = service.MapOf(order);
            CompLaunchPad? pad = service.PadOf(order);
            if (map == null || pad?.parent == null || !check.stationCell.IsValid) { CancelCountdown(order.orderId, "地图/工位/操作位失效"); return; }
            var op = check.operatorPawn;
            if (op == null || op.thingIDNumber != order.operatorPawnId || !Operating(op.CurJob,check.stationCell))
            {
                CancelCountdown(order.orderId, "操作员离岗、失能或不满足值守条件");
                return;
            }
            float range = pad.Props.operatorRange;
            if (!IsAtStation(op, check.stationCell, range))
            {
                order.waitingForOperatorTicks++;
                order.lastReason = $"倒计时等待操作员 {op.LabelShort} 到岗（{order.waitingForOperatorTicks / 60f:0.0}s）";
                if (order.waitingForOperatorTicks > WaitingForOperatorAbortTicks)
                    CancelCountdown(order.orderId, "操作员超时未到岗");
                return;
            }
            order.waitingForOperatorTicks = 0;
            if (order.countdownTicksLeft > 0)
            {
                order.countdownTicksLeft--;
                order.lastReason = $"倒计时 {order.countdownTicksLeft / 60f:0.0} s";
                return;
            }
            if (!TryLaunch(service, order, out string launchReason))
            {
                string reason = string.IsNullOrEmpty(launchReason) ? "发射被拒绝" : launchReason;
                UI.FlightDesk.NotifyPad(pad, UI.FlightDesk.T("LaunchDenied"), MessageTypeDefOf.RejectInput);
                CancelCountdown(order.orderId, reason, silent: true);
            }
        }

        /// <summary>调试/测试：把倒计时推进到最后一拍并立即尝试发射（必须已有操作员在岗）。</summary>
        public static bool ForceFinishCountdown(int orderId, out string reason)
        {
            reason = "";
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            GroundOrderRecord? order = service?.GetOrder(orderId);
            if (order == null || order.phase != GroundOrderPhase.Countdown || service == null) { reason = "没有进行中的倒计时。"; return false; }
            LaunchCheckResult check = Validate(service, order, forCountdown: false, requireOperatorOnStation: true);
            if (!check.ok) { reason = check.Summary; return false; }
            if (!TryLaunch(service, order, out string launchReason)) { reason = launchReason; return false; }
            return true;
        }

        /// <summary>真正释放发射：唯一入口 LaunchMissionService.CreateMission + StartMission（debug=false）。</summary>
        private static bool TryLaunch(AerospaceGroundService service, GroundOrderRecord order, out string reason)
        {
            reason = "";
            if (service.forcedLaunchRejectReason.Length > 0)
            {
                reason = "发射被强制拒绝：" + service.forcedLaunchRejectReason;
                service.forcedLaunchRejectReason = "";
                return false;
            }
            LaunchCheckResult check = Validate(service, order, forCountdown: false, requireOperatorOnStation: true);
            if (!check.ok) { reason = check.Summary; return false; }
            Map? map = service.MapOf(order);
            CompLaunchPad? pad = service.PadOf(order);
            if (map == null || pad?.parent == null || pad.Assembler == null) { reason = "地图/工位失效。"; return false; }
            CompRocketAssembler assembler = pad.Assembler;
            CompPayloadManifest? manifest = pad.Manifest;
            if (manifest == null) { reason = "缺少载荷清单组件。"; return false; }
            CraftRecord? craft = CraftRegistry.Instance?.Get(order.craftId);
            if (craft == null) { reason = "成品船籍不存在。"; return false; }
            CraftMountRecord? transportMount = null;
            CraftMountFlightAssembly? transportAssembly = null;
            if (order.intent == GroundOrderIntent.TransportCraft)
            {
                transportMount = CraftMountService.Instance?.FindActiveForHost(order.craftId);
                if (transportMount == null || transportMount.state != CraftMountState.Mounted)
                {
                    reason = NFexp.UI.FlightDesk.T("TransportNotMounted");
                    return false;
                }
                transportAssembly = CraftMountService.Instance!.BuildFlightAssembly(transportMount.mountId, assembler.Design, out string assemblyWhy);
                if (transportAssembly == null) { reason = "挂载组合校验失败：" + assemblyWhy; return false; }
            }

            if (check.isSimplePad) return TryLaunchSounding(service, order, map, pad, assembler, manifest, craft, check, out reason);

            LaunchMissionService? missions = LaunchMissionService.Instance;
            if (missions == null) { reason = "缺少 LaunchMissionService（PFL 阶段二未加载）。"; return false; }
            FlightProgramService.EnsureBuiltIns();

            // 真实载荷清单（起飞前捕获，供任务/结算/追溯）
            var payloadDefs = new List<string>();
            var payloadIds = new List<int>();
            foreach (Thing t in manifest.Items)
            {
                if (t?.def == null) continue;
                payloadDefs.Add(t.def.defName);
                payloadIds.Add(t.thingIDNumber);
            }

            RocketDesignSpec flightSpec = transportAssembly != null ? transportAssembly.design : FirstFlightPreset.Clone(assembler.Design);
            flightSpec.rocketDefName = FirstFlightPreset.FinishedRocketDef;
            flightSpec.CabinType = RocketCabinType.None;
            flightSpec.fuelAmount = (float)(check.fuelKg + check.childFuelKg);
            GroundLaunchLoad actualLoad;
            if (transportAssembly != null)
            {
                actualLoad = transportAssembly.load;
                if (Math.Abs(check.usableFuelKg - transportAssembly.hostFuelKg) > 0.01
                    || Math.Abs(check.childFuelKg - transportAssembly.childFuelKg) > 0.01)
                {
                    reason = NFexp.UI.FlightDesk.T("Changed");
                    return false;
                }
            }
            else
            {
                var supplies = FuelingBridge.FuelSummaryOf(order);
                actualLoad = new GroundLaunchLoad { PayloadKg = check.payloadMassKg };
                if (supplies == null || supplies.tanks.Count == 0 || supplies.totalActualKg != check.fuelKg)
                {
                    reason = NFexp.UI.FlightDesk.T("Changed");
                    return false;
                }
                foreach (var tank in supplies.tanks)
                    actualLoad.Tanks.Add(new GroundLaunchLoad.Tank(tank.stageId, tank.propellantDefName, tank.capacityKg, tank.actualKg));
            }
            flightSpec.payloads = new List<RocketPayloadSpec>();
            foreach (string defName in payloadDefs)
                flightSpec.payloads.Add(new RocketPayloadSpec { defName = defName, installPosition = "bay", quantity = 1 });

            string missionName = (string.IsNullOrEmpty(order.designName) ? "火箭" : order.designName) + " #" + order.orderId
                + (check.isSimplePad ? "（探空）" : "（轨道）");
            var missionSpec = new LaunchMissionSpec
            {
                missionName = missionName,
                target = new LaunchMissionTarget
                {
                    kind = FlightMissionTargetKind.Orbit,
                    bodyId = check.targetBodyId,
                    altitudeMeters = check.targetAltitudeMeters,
                    radiusMeters = check.targetRadiusMeters,
                    description = $"天体 #{check.targetBodyId} 预定圆轨 h={check.targetAltitudeMeters / 1000.0:0} km"
                },
                craftId = order.craftId,
                designId = order.designId,
                payloads = new List<FlightPayloadSpec>(),
                program = new FlightProgram
                {
                    programId = "nfexp-first-flight",
                    name = "首飞自动程序（仅点火；无抛级、无独立部署）",
                    designId = order.designId,
                    actions = new List<FlightProgramAction>
                    {
                        new FlightProgramAction
                        {
                            id = "act-1",
                            actionId = FlightProgramActionIds.Ignition,
                            label = "点火",
                            triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.TimeAtLeast(0.0) }
                        }
                    }
                }
            };
            foreach (Thing t in manifest.Items)
            {
                if (t?.def == null) continue;
                missionSpec.payloads.Add(new FlightPayloadSpec
                {
                    payloadId = t.thingIDNumber.ToString(),
                    defName = t.def.defName,
                    description = t.LabelCap
                });
            }

            LaunchMissionCreateResult created = missions.CreateMission(missionSpec);
            if (!created.success || created.mission == null)
            {
                reason = "创建发射任务被拒：" + (string.IsNullOrEmpty(created.reason) ? "未知原因" : created.reason);
                return false;
            }
            int missionId = created.mission.missionId;
            IntVec3 launchCell = assembler.ConstructionSite?.Position ?? pad.parent.OccupiedRect().CenterCell;
            var request = new LaunchMissionStartRequest
            {
                groundMap = map,
                launchCell = launchCell,
                rocketSpec = flightSpec,
                actualLoad = actualLoad,
                debug = false,
                viewing = null
            };
            bool started = missions.StartMission(missionId, request, out string startReason);
            if (!started)
            {
                missions.CancelMission(missionId, "启动失败：" + startReason);
                reason = "发射被拒：" + (string.IsNullOrEmpty(startReason) ? "LaunchMissionService.StartMission 返回 false" : startReason);
                return false;
            }
            LaunchMission? mission = missions.GetMission(missionId);
            int groupId = mission?.mainGroupId ?? -1;
            int entityId = mission?.mainEntityId ?? -1;
            if (groupId < 0 || entityId < 0)
            {
                reason = "任务启动后未返回有效编队/实体。";
                return false;
            }

            // 载荷实物所有权转移（起飞：容器 → 飞行清单；失败也不复制，只标记丢失）。
            var inFlightItems = new List<Thing>();
            string payloadReason = "";
            bool payloadTransferOk = order.intent == GroundOrderIntent.TransportCraft
                || (order.missionKind == FirstFlightPreset.MissionShuttle && manifest.Count == 0)
                || manifest.TryTakeForLaunch(out inFlightItems, out payloadReason);
            if (!payloadTransferOk)
                Log.Error($"[NFexp·发射] 订单 #{order.orderId} 发射后载荷转移失败：{payloadReason}（任务已发射；记录载荷丢失，不发放 A3/A4）");
            else
                foreach (Thing t in inFlightItems ?? new List<Thing>())
                    if (t?.def != null && !payloadDefs.Contains(t.def.defName)) payloadDefs.Add(t.def.defName);

            int launchId = service.AllocateLaunchId();
            if (transportMount != null)
            {
                if (!CraftMountService.Instance!.BindAfterLaunch(transportMount.mountId, launchId, groupId, entityId, out string bindWhy))
                {
                    Log.Error($"[NFexp·发射] 订单 #{order.orderId} 已离台但挂载关系绑定失败：{bindWhy}");
                    payloadTransferOk = false;
                }
            }
            double now = Find.TickManager?.TicksGame ?? 0.0;
            var record = new LaunchRecord
            {
                launchId = launchId, orderId = order.orderId, craftId = order.craftId, missionId = missionId,
                payloadCraftId = order.payloadCraftId, mountId = transportMount?.mountId ?? -1,
                groupId = groupId, entityId = entityId, mapId = order.mapId, homeTileId = map.Tile, missionKind = order.missionKind,
                designId = order.designId, targetBodyId = check.targetBodyId, targetRadiusMeters = check.targetRadiusMeters,
                targetAltitudeMeters = check.targetAltitudeMeters, fuelKgAtLiftoff = check.fuelKg,
                dryMassKg = check.dryMassKg, payloadMassKg = check.payloadMassKg, twrAtLiftoff = check.twr,
                payloadDefNames = payloadDefs, payloadThingIds = payloadIds, payloadTransferOk = payloadTransferOk, launchedTick = now, status = "in-flight",
                sourceNote = $"LaunchMissionService.StartMission(debug=false, cell={launchCell.x},{launchCell.z}); payloadTransferOk={payloadTransferOk}"
            };
            service.AddLaunch(record);
            if (order.intent == GroundOrderIntent.TransportCraft)
                ConsumeTransportGroundProduct(order, map);
            if (string.Equals(order.missionKind, FirstFlightPreset.MissionReentry, StringComparison.Ordinal)
                || string.Equals(order.missionKind, FirstFlightPreset.MissionShuttle, StringComparison.Ordinal))
            {
                // R3 再入试验（A5）/ A9 穿梭飞行：PFL 正常入轨后由 ReentryFlightService 做离轨/再入/着陆制导与结果提交。
                try { ReentryFlightService.Require().Register(launchId, order.orderId, order.mapId, groupId, entityId, check.targetBodyId); }
                catch (Exception e) { Log.Warning("[NFexp·发射] 再入/穿梭飞行服务注册失败（A5/A9 将无法继续）：" + e.Message); }
            }
            order.phase = GroundOrderPhase.Launched;
            order.launchId = launchId;
            order.launchedTick = now;
            order.lastReason = "已离台，自动程序接管";
            order.countdownTicksLeft = 0;
            order.countdownTicksTotal = 0;
            craft.entityId = entityId;
            craft.groupId = groupId;
            craft.designId = order.designId;
            ReleaseOperatorJob(order);
            order.operatorPawnId = -1;
            order.consoleThingId = -1;
            ReleaseSite(pad, assembler, order);
            Log.Message($"[NFexp·发射] 订单 #{order.orderId} 已离台：launchId=L{launchId} mission=M{missionId} group=G{groupId} entity=E{entityId} fuel={check.fuelKg:0.#}kg payload={string.Join(",", payloadDefs)}");
            UI.FlightDesk.NotifyPad(pad, UI.FlightDesk.T("Launched"), MessageTypeDefOf.TaskCompletion);
            reason = $"已离台（launchId=L{launchId}，mission=M{missionId}，group=G{groupId}，entity=E{entityId}）";
            return true;
        }

        /// <summary>发射成功后把地面待装物从地图移除并把成品标记为已装配（不能在地面再次取用）。</summary>
        private static void ConsumeTransportGroundProduct(GroundOrderRecord order, Map map)
        {
            GroundCraftProductService? products = GroundCraftProductService.Instance;
            if (products == null) return;
            GroundCraftProductRecord? product = products.FindByCraftId(order.payloadCraftId);
            if (product == null) return;
            if (!products.TryMarkConsumed(order.payloadCraftId, AerospaceGroundService.ProductHolder(order), out string why))
                Log.Warning($"[NFexp·发射] 订单 #{order.orderId} 成品 #{order.payloadCraftId} 标记已装配失败：{why}");
            if (product.mapId == map.uniqueID && product.transportThingId >= 0)
            {
                Thing? thing = MapCompCache.FindThingById(map, product.transportThingId);
                if (thing is { Spawned: true }) thing.Destroy(DestroyMode.Vanish);
            }
        }

        /// <summary>T2：把已制造完成（phase=Built）的 L 与已预留的核心舱 C 建立挂载关系。</summary>
        public static bool TryMountTransport(int orderId, out string reason)
        {
            reason = "";
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            GroundOrderRecord? order = service?.GetOrder(orderId);
            if (service == null || order == null) { reason = "订单不存在。"; return false; }
            if (order.intent != GroundOrderIntent.TransportCraft) { reason = "只有运送已有成品订单可以挂载核心舱。"; return false; }
            if (order.phase != GroundOrderPhase.Built) { reason = $"订单状态为 {order.phase}，需要运载器已完工待命才能挂载。"; return false; }
            CompLaunchPad? pad = service.PadOf(order);
            CompRocketAssembler? assembler = pad?.Assembler;
            if (assembler == null || assembler.State != AssemblerState.Complete) { reason = "工位上没有完工的运载器实物。"; return false; }
            CraftMountService? mounts = CraftMountService.Instance;
            if (mounts == null) { reason = "缺少 CraftMountService。"; return false; }
            CraftMountResult result = mounts.TryMount(order.craftId, order.payloadCraftId, "top", AerospaceGroundService.ProductHolder(order));
            if (!result.success) { reason = result.message; return false; }
            order.lastReason = result.message;
            reason = result.message;
            return true;
        }

        /// <summary>T2：发射前解挂（回到待装位，成品记录与预留保留）。</summary>
        public static bool TryUnmountTransport(int orderId, out string reason)
        {
            reason = "";
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            GroundOrderRecord? order = service?.GetOrder(orderId);
            if (service == null || order == null) { reason = "订单不存在。"; return false; }
            if (order.intent != GroundOrderIntent.TransportCraft) { reason = "不是运送订单。"; return false; }
            if (order.phase is GroundOrderPhase.Countdown or GroundOrderPhase.Launched) { reason = "倒计时/已发射不能解挂。"; return false; }
            CraftMountService? mounts = CraftMountService.Instance;
            CraftMountRecord? mount = mounts?.FindActiveForHost(order.craftId);
            if (mount == null) { reason = "当前没有挂载关系。"; return false; }
            if (!mounts!.TryUnmount(mount.mountId, out string why)) { reason = why; return false; }
            order.lastReason = why;
            reason = why;
            return true;
        }

        /// <summary>T2：在轨按挂载关系分离 C（L 留在原组）；成功后把分项结果写入当前 LaunchRecord。</summary>
        public static bool TrySeparateTransportCore(int orderId, out string reason)
        {
            reason = "";
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            GroundOrderRecord? order = service?.GetOrder(orderId);
            if (service == null || order == null) { reason = "订单不存在。"; return false; }
            if (order.intent != GroundOrderIntent.TransportCraft) { reason = "不是运送订单。"; return false; }
            CraftMountRecord? mount = CraftMountService.Instance?.FindActiveForHost(order.craftId);
            if (mount == null) { reason = "找不到挂载关系。"; return false; }
            if (mount.state != CraftMountState.InFlight) { reason = "只有已发射、在飞的挂载关系才能分离。"; return false; }
            LaunchRecord? rec = service.GetLaunch(order.launchId);
            if (rec == null || rec.orderId != orderId || rec.settled || !rec.orbitConfirmed ||
                rec.mountId != mount.mountId || mount.launchId != rec.launchId ||
                rec.payloadCraftId != mount.childCraftId || rec.groupId != mount.parentGroupId ||
                rec.entityId != mount.parentEntityId)
            {
                reason = NFexp.UI.FlightDesk.T("AwaitCarrierOrbit");
                return false;
            }
            CraftMountSeparationResult result = CraftMountService.Instance!.TrySeparate(mount.mountId);
            if (!result.success) { reason = result.message; return false; }
            rec.coreSeparated = true;
            rec.separatedGroupId = result.childGroupId;
            rec.separatedEntityId = result.childEntityId;
            order.lastReason = result.message;
            reason = result.message;
            return true;
        }

        /// <summary>
        /// 探空发射（唯一入口的 Simple 分支）：不走 LaunchMissionService/LaunchFromGround（PFL 只提供入轨圆化），
        /// 而是由 NFexp 探空适配器用 PFL 公开物理 API 建单件无图编队并制导；物理积分、质量/燃料/推力、
        /// 安全着陆判定（GroundSpeed ≤ 100 m/s → LandGroup.landed=true）仍全部由 PFL 负责。
        /// 成功/失败/回收/结算由 SoundingFlightService 观察；此处只负责起飞交接与 LaunchRecord。
        /// </summary>
        private static bool TryLaunchSounding(AerospaceGroundService service, GroundOrderRecord order, Map map,
            CompLaunchPad pad, CompRocketAssembler assembler, CompPayloadManifest manifest, CraftRecord craft,
            LaunchCheckResult check, out string reason)
        {
            reason = "";
            SoundingFlightService? sounding = Current.Game?.GetComponent<SoundingFlightService>();
            if (sounding == null)
            {
                try { sounding = SoundingFlightService.Require(); }
                catch (Exception e) { reason = "缺少探空飞行服务（SoundingFlightService 未注册）：" + e.Message; return false; }
            }
            int launchId = service.AllocateLaunchId();
            if (!sounding.TryStart(launchId, service, order, pad, assembler, manifest, check, out SoundingStartOutcome outcome, out string startReason))
            {
                reason = "探空发射被拒：" + (string.IsNullOrEmpty(startReason) ? "未知原因" : startReason);
                return false;
            }
            double now = Find.TickManager?.TicksGame ?? 0.0;
            var payloadDefs = new List<string>(outcome.payloadDefNames ?? new List<string>());
            var payloadIds = new List<int>(outcome.payloadThingIds ?? new List<int>());
            var record = new LaunchRecord
            {
                launchId = launchId, orderId = order.orderId, craftId = order.craftId, missionId = -1,
                groupId = outcome.groupId, entityId = outcome.entityId, mapId = order.mapId,
                homeTileId = map.Tile, missionKind = FirstFlightPreset.MissionSounding, designId = order.designId,
                targetBodyId = outcome.bodyId,
                targetRadiusMeters = outcome.surfaceRadius + outcome.atmosphereTopMeters,
                targetAltitudeMeters = outcome.atmosphereTopMeters,
                fuelKgAtLiftoff = check.fuelKg, dryMassKg = check.dryMassKg, payloadMassKg = check.payloadMassKg,
                twrAtLiftoff = check.twr,
                payloadDefNames = payloadDefs, payloadThingIds = payloadIds,
                payloadTransferOk = outcome.payloadTransferOk, launchedTick = now, status = "in-flight",
                sourceNote = $"SoundingFlightService: PFL physics group G{outcome.groupId}/E{outcome.entityId} (single-part {FirstFlightPreset.PartSoundingVehicle}, spawn {SoundingFlightService.SpawnAltitudeMeters:0} m, atmTop {outcome.atmosphereTopMeters:0} m, fuel {check.fuelKg:0.#} kg); payloadTransferOk={outcome.payloadTransferOk}"
            };
            service.AddLaunch(record);
            order.phase = GroundOrderPhase.Launched;
            order.launchId = launchId;
            order.launchedTick = now;
            order.lastReason = "已离台：探空制导接管（真实物理飞行；出大气层→弹道返回→安全落地回收）";
            order.countdownTicksLeft = 0;
            order.countdownTicksTotal = 0;
            craft.entityId = outcome.entityId;
            craft.groupId = outcome.groupId;
            craft.designId = order.designId;
            ReleaseOperatorJob(order);
            order.operatorPawnId = -1;
            order.consoleThingId = -1;
            Thing? rocket = assembler.ConstructionSite;
            IntVec3 launchCell = rocket?.Position ?? pad.parent.OccupiedRect().CenterCell;
            ThingDef? rocketDef = rocket?.def ?? DefDatabase<ThingDef>.GetNamedSilentFail(FirstFlightPreset.FinishedRocketDef);
            ReleaseSite(pad, assembler, order);
            if (rocketDef != null) LaunchService.PlayDepartureEffects(map, launchCell, rocketDef);
            Log.Message($"[NFexp·发射] 订单 #{order.orderId} 探空离台：launchId=L{launchId} group=G{outcome.groupId} entity=E{outcome.entityId} fuel={check.fuelKg:0.#}kg payload={string.Join(",", payloadDefs)}");
            UI.FlightDesk.NotifyPad(pad, UI.FlightDesk.T("Sounding")+" · "+UI.FlightDesk.T("Launched"), MessageTypeDefOf.TaskCompletion);
            reason = $"已离台（launchId=L{launchId}，group=G{outcome.groupId}，entity=E{outcome.entityId}）";
            return true;
        }
    }
}
