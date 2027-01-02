using System;
using System.Collections.Generic;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Ground
{
    /// <summary>
    /// A8「航天业务化运行」最小真实任务：**对接船之间的推进剂补给交付**。
    /// 前提：两艘船已通过 PFL CraftDockingService 建立真实对接关系（CraftDockingLedger 有记录）、
    /// 双方在轨（或已被停靠关系物理耦合到同组）；随后把供体船**本人实体**推进剂罐的实存质量按 kg
    /// 转移到受体船**本人实体**罐（1 kg 对 1 kg 守恒；改的是 SpacePart 的 PropellantTankComponentData.massKg，
    /// 再走 InvalidateStats 重建推进源）。
    /// T5/T6：正式补给按实际关系与具体端口筛选，并按两艘船各自的罐实例取油（绝不按整组抽油）。
    /// 原 R5 试验的奖励去重键 dockpair:lo:hi + supply 单独保留；正式补给按关系 + 补给操作 ID 去重，
    /// 同一操作只转一次、下一次新补给任务可再转。
    /// </summary>
    public static class DockingSupplyService
    {
        public const double DefaultTransferKg = 5000.0;
        private const string Chemical = "PF_Propellant_Chemical";
        private const string LegacyDockPortId = "nf-dock";

        /// <summary>纯规划：给定供体剩余/容量与受体剩余/容量，返回本次可转移 kg（保留供体 20% 容量、受体 5% 余量）。</summary>
        public static double PlanTransferKg(double donorFuelKg, double donorCapacityKg, double receiverFuelKg, double receiverCapacityKg, double requestedKg)
        {
            if (!double.IsFinite(donorCapacityKg) || !double.IsFinite(receiverCapacityKg) ||
                !double.IsFinite(donorFuelKg) || !double.IsFinite(receiverFuelKg) || !double.IsFinite(requestedKg) ||
                donorCapacityKg <= 0 || receiverCapacityKg <= 0 || requestedKg <= 0 ||
                donorFuelKg < 0 || donorFuelKg > donorCapacityKg || receiverFuelKg < 0 || receiverFuelKg > receiverCapacityKg)
                return 0.0;
            double donorReserve = donorCapacityKg * 0.20;
            double receiverHeadroom = receiverCapacityKg * 0.05;
            double donorSpare = Math.Max(0.0, donorFuelKg - donorReserve);
            double receiverFree = Math.Max(0.0, receiverCapacityKg - receiverHeadroom - receiverFuelKg);
            return Math.Max(0.0, Math.Min(requestedKg, Math.Min(donorSpare, receiverFree)));
        }

        /// <summary>兼容旧 UI 的整组罐合计（仅用于展示/旧路径；正式补给按船籍实例取罐）。</summary>
        public static void TankTotals(SpaceGameComp sg, int groupId, out double fuel, out double capacity)
        {
            fuel = 0.0; capacity = 0.0;
            SpaceEntityGroup? g = sg.GetGroupById(groupId);
            if (g == null) return;
            foreach (int eid in g.GetEntityIds())
            {
                SpaceEntity? e = sg.GetEntityById(eid);
                if (e == null) continue;
                AccumulateEntityTanks(e, ref fuel, ref capacity);
            }
        }

        private static void AccumulateEntityTanks(SpaceEntity e, ref double fuel, ref double capacity)
        {
            foreach (SpacePart part in e.Parts)
            {
                if (part == null || part.isDestroyed) continue;
                PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
                if (tank == null || tank.propellantDefName != Chemical || !(tank.capacityKg > 0.0)) continue;
                fuel += tank.massKg;
                capacity += tank.capacityKg;
            }
        }

        private static bool CollectCraftTanks(SpaceGameComp sg, CraftRecord? craft, List<PropellantTankComponentData> tanks)
        {
            if (sg == null || craft == null || craft.entityId < 0) return false;
            SpaceEntity? entity = sg.GetEntityById(craft.entityId);
            if (entity == null) return false;
            foreach (SpacePart part in entity.Parts)
            {
                if (part == null || part.isDestroyed) continue;
                PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
                if (tank == null || tank.propellantDefName != Chemical || !(tank.capacityKg > 0.0)) continue;
                tanks.Add(tank);
            }
            return true;
        }

        /// <summary>
        /// 按**单个船籍实例**汇总推进剂罐（T5/T6：同组另一艘船的油不计入本船）。缺 entityId/实体时返回 0，不退回整组求和。
        /// </summary>
        public static void TankTotalsForCraft(SpaceGameComp sg, CraftRecord? craft, out double fuel, out double capacity)
        {
            fuel = 0.0; capacity = 0.0;
            var tanks = new List<PropellantTankComponentData>();
            if (!CollectCraftTanks(sg, craft, tanks)) return;
            foreach (var t in tanks) { fuel += t.massKg; capacity += t.capacityKg; }
        }

        private static double MoveFuelTanks(List<PropellantTankComponentData> donorTanks, List<PropellantTankComponentData> receiverTanks, double requestedKg)
        {
            if (!(requestedKg > 0.0)) return 0.0;
            double donorFuel = 0, donorCap = 0, recvFuel = 0, recvCap = 0;
            foreach (var t in donorTanks) { donorFuel += t.massKg; donorCap += t.capacityKg; }
            foreach (var t in receiverTanks) { recvFuel += t.massKg; recvCap += t.capacityKg; }
            double plan = PlanTransferKg(donorFuel, donorCap, recvFuel, recvCap, requestedKg);
            if (!(plan > 1e-9)) return 0.0;
            double moved = 0.0;
            for (int i = 0; i < donorTanks.Count && plan > 1e-9; i++)
            {
                var t = donorTanks[i];
                double take = Math.Min(plan, Math.Max(0.0, t.massKg));
                t.massKg -= take;
                plan -= take;
                moved += take;
            }
            double toPlace = moved;
            for (int i = 0; i < receiverTanks.Count && toPlace > 1e-9; i++)
            {
                var t = receiverTanks[i];
                double room = Math.Max(0.0, t.capacityKg - t.massKg);
                double add = Math.Min(toPlace, room);
                t.massKg += add;
                toPlace -= add;
            }
            if (toPlace > 1e-9)
            {
                double back = toPlace;
                for (int i = 0; i < donorTanks.Count && back > 1e-9; i++)
                {
                    var t = donorTanks[i];
                    double room = Math.Max(0.0, t.capacityKg - t.massKg);
                    double add = Math.Min(back, room);
                    t.massKg += add;
                    back -= add;
                }
                moved -= toPlace;
            }
            return moved;
        }

        /// <summary>
        /// 按真实船籍实例转移推进剂：只动 donor.entityId / receiver.entityId 这两个实体的罐实例；
        /// 同组第三艘船的罐绝不参与汇总或扣加。返回实际移动 kg（守恒）。
        /// </summary>
        public static double TransferFuelBetweenCrafts(SpaceGameComp sg, CraftRecord? donor, CraftRecord? receiver, double kg)
        {
            if (sg == null || donor == null || receiver == null || donor.craftId == receiver.craftId || !(kg > 0.0)) return 0.0;
            SpaceEntity? donorEntity = donor.entityId >= 0 ? sg.GetEntityById(donor.entityId) : null;
            SpaceEntity? receiverEntity = receiver.entityId >= 0 ? sg.GetEntityById(receiver.entityId) : null;
            if (donorEntity == null || receiverEntity == null) return 0.0;
            var donorTanks = new List<PropellantTankComponentData>();
            var receiverTanks = new List<PropellantTankComponentData>();
            if (!CollectCraftTanks(sg, donor, donorTanks) || !CollectCraftTanks(sg, receiver, receiverTanks)) return 0.0;
            double moved = MoveFuelTanks(donorTanks, receiverTanks, kg);
            if (moved > 1e-9)
            {
                donorEntity.InvalidateStats();
                receiverEntity.InvalidateStats();
            }
            return moved;
        }

        /// <summary>原 R5 对接试验箭（单口 nf-dock / 旧档缺端口）的奖励去重键单独保留。</summary>
        public static bool IsLegacyExperimentRelation(CraftDockRelation? link)
        {
            if (link == null || link.mode != DockMode.Mechanical) return false;
            string hp = link.hostPortId ?? "";
            string vp = link.visitorPortId ?? "";
            bool hostLegacy = hp.Length == 0 || hp == LegacyDockPortId;
            bool visitorLegacy = vp.Length == 0 || vp == LegacyDockPortId;
            return hostLegacy && visitorLegacy;
        }

        /// <summary>
        /// 补给结算来源键：旧试验保留 dockpair:lo:hi；正式关系按 docksupply:relationId:supplyOperationId 去重。
        /// 同一补给操作重放同键；下一次新补给任务（新 operationId）可再次结算。
        /// </summary>
        public static string SupplyDedupeSource(CraftDockRelation? link, int craftIdA, int craftIdB, string? supplyOperationId)
        {
            if (string.IsNullOrEmpty(supplyOperationId))
            {
                int lo = Math.Min(craftIdA, craftIdB), hi = Math.Max(craftIdA, craftIdB);
                return "dockpair:" + lo + ":" + hi;
            }
            return "docksupply:" + (link?.relationId ?? "") + ":" + supplyOperationId;
        }

        public static string SupplyOccurrence(CraftDockRelation? link, string? supplyOperationId)
            => string.IsNullOrEmpty(supplyOperationId) ? "supply" : "supply:" + supplyOperationId;

        /// <summary>按实际关系与具体端口校验推进剂共享能力（旧档缺端口 ID 时才回退到双方有燃料口）。</summary>
        public static bool RelationSharesFuel(CraftRecord? a, CraftRecord? b, CraftDockRelation? link)
        {
            if (a == null || b == null || link == null || a.craftId == b.craftId) return false;
            if (!link.Involves(a.craftId) || !link.Involves(b.craftId)) return false;
            if (!string.IsNullOrEmpty(link.hostPortId) && !string.IsNullOrEmpty(link.visitorPortId))
                return (CraftDockingService.GetRelationCapabilities(link) & DockTransferCapabilities.Fuel) != 0;
            return OrbitalServiceJob.HasPort(a, true) && OrbitalServiceJob.HasPort(b, true);
        }

        /// <summary>关系内两船当前是否在交会阈值内（同组=已被停靠关系物理耦合，直接算在接触）。</summary>
        public static bool InContactForRelation(CraftRecord? a, CraftRecord? b, CraftDockRelation? link)
        {
            if (a == null || b == null || !RelationSharesFuel(a, b, link)) return false;
            var space = Current.Game?.GetComponent<SpaceGameComp>();
            var x = space?.GetGroupById(a.groupId);
            var y = space?.GetGroupById(b.groupId);
            if (x is not { IsActive: true, IsCircularOrbit: true } || y is not { IsActive: true, IsCircularOrbit: true }) return false;
            if ((x.circularCentralBodyId >= 0 ? x.circularCentralBodyId : x.CelestialBodyId) !=
                (y.circularCentralBodyId >= 0 ? y.circularCentralBodyId : y.CelestialBodyId)) return false;
            if (a.groupId == b.groupId) return true;
            return PhysicsQueries.TryGetRendezvousProbe(a.groupId, b.groupId, out var km, out var speed, out _) &&
                   OrbitalServiceJob.Contact(km, speed, Math.Min(x.rendezvousArriveDist, y.rendezvousArriveDist),
                       Math.Min(x.rendezvousArriveRelVel, y.rendezvousArriveRelVel));
        }

        /// <summary>在已建立真实对接关系的两艘船之间交付推进剂，并提交 A8 RoutineSpaceOperation/Routine。</summary>
        public static bool TryDeliver(int craftIdA, int craftIdB, double requestedKg, out string message)
            => TryDeliver(craftIdA, craftIdB, requestedKg, out message, donorFirst: false);

        public static bool TryDeliver(int craftIdA, int craftIdB, double requestedKg, out string message, bool donorFirst)
            => Process(craftIdA, craftIdB, requestedKg, out message, donorFirst, null, "", "");

        /// <summary>
        /// T5/T6 正式补给：按关系 ID + 具体端口 + 独立补给操作 ID 执行；同一 supplyOperationId 只结算一次，新任务可再转。
        /// </summary>
        public static bool TryDeliverOnRelation(string relationId, int craftIdA, int craftIdB, double requestedKg,
            bool donorFirst, string supplyOperationId, out string message)
        {
            if (string.IsNullOrWhiteSpace(relationId) || string.IsNullOrWhiteSpace(supplyOperationId))
            {
                message = "正式补给需要关系 ID 与补给操作 ID（operationId）。";
                return false;
            }
            return Process(craftIdA, craftIdB, requestedKg, out message, donorFirst, null, relationId, supplyOperationId);
        }

        internal static bool Advance(OrbitalServiceJob job) =>
            Process(job.first, job.second, job.requested - job.transferred, out _, true, job,
                job.relationId ?? "", job.supplyOperationId ?? "");

        static bool Process(int craftIdA, int craftIdB, double requestedKg, out string message,
            bool donorFirst, OrbitalServiceJob? job, string relationId, string supplyOperationId)
        {
            message = "";
            AerospaceProgram? program = AerospaceProgram.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            if (program == null || registry == null || sg == null || ledger == null) { message = "缺少账本/船籍/太空宿主/对接记录，无法补给。"; return false; }
            CraftRecord? a = registry.Get(craftIdA);
            CraftRecord? b = registry.Get(craftIdB);
            if (a == null || b == null || a.craftId == b.craftId) { message = "补给双方船籍无效。"; return false; }
            if (job != null)
            {
                if (!string.IsNullOrEmpty(job.relationId)) relationId = job.relationId;
                if (!string.IsNullOrEmpty(job.supplyOperationId)) supplyOperationId = job.supplyOperationId;
            }
            CraftDockRelation? link = null;
            if (!string.IsNullOrEmpty(relationId))
            {
                link = ledger.FindByRelationId(relationId);
                if (link == null || !link.Involves(a.craftId) || !link.Involves(b.craftId))
                {
                    message = UI.FlightDesk.T("PairChanged");
                    return false;
                }
            }
            else
            {
                foreach (var relation in ledger.Relations)
                {
                    if (relation == null) continue;
                    if ((relation.hostCraftId == a.craftId && relation.visitorCraftId == b.craftId) ||
                        (relation.hostCraftId == b.craftId && relation.visitorCraftId == a.craftId))
                    {
                        link = relation;
                        break;
                    }
                }
            }
            if (link == null || !RelationSharesFuel(a, b, link) || !InContactForRelation(a, b, link))
            {
                message = UI.FlightDesk.T("PairChanged");
                return false;
            }
            if (job != null)
            {
                if (!string.IsNullOrEmpty(job.connection) && job.connection != link.operationId && job.connection != link.relationId)
                {
                    message = UI.FlightDesk.T("PairChanged");
                    return false;
                }
                if (!string.IsNullOrEmpty(job.hostPortId) || !string.IsNullOrEmpty(job.visitorPortId))
                {
                    bool hostOk = string.IsNullOrEmpty(job.hostPortId) || link.hostPortId == job.hostPortId || link.visitorPortId == job.hostPortId;
                    bool visitorOk = string.IsNullOrEmpty(job.visitorPortId) || link.visitorPortId == job.visitorPortId || link.hostPortId == job.visitorPortId;
                    if (!hostOk || !visitorOk)
                    {
                        message = UI.FlightDesk.T("PairChanged");
                        return false;
                    }
                }
            }
            int lo = Math.Min(a.craftId, b.craftId), hi = Math.Max(a.craftId, b.craftId);
            string source = SupplyDedupeSource(link, a.craftId, b.craftId, supplyOperationId);
            string occurrence = SupplyOccurrence(link, supplyOperationId);
            var evt = new AerospaceEvent
            {
                sourceKind = "supply",
                sourceInstanceId = source,
                occurrenceId = occurrence,
                eventType = AerospaceConstants.EventRoutineSpaceOperation,
                missionKind = AerospaceConstants.MissionRoutine,
                success = true,
                relatedId = "craft:" + lo + "+" + hi + ";relation:" + link.relationId + ";group:" + a.groupId + "+" + b.groupId,
                gameTick = Find.TickManager?.TicksGame ?? 0.0,
                note = "real docked propellant transfer between two craft (A8 supply delivery; relation=" + link.relationId + ")"
            };
            ActivitySettlement preview = program.Preview(evt);
            if (!preview.accepted) { message = "本次补给交付不结算：" + (string.IsNullOrEmpty(preview.rejectReason) ? preview.summary : preview.rejectReason); return false; }
            // 选择供体：按两艘船各自的罐实例（绝不整组求和）；剩余可转移量更大的一方。
            TankTotalsForCraft(sg, a, out double fuelA, out double capA);
            TankTotalsForCraft(sg, b, out double fuelB, out double capB);
            double spareA = Math.Max(0.0, fuelA - capA * 0.20);
            double spareB = Math.Max(0.0, fuelB - capB * 0.20);
            bool forward = donorFirst || spareA >= spareB;
            double planned = forward ? PlanTransferKg(fuelA, capA, fuelB, capB, requestedKg)
                : PlanTransferKg(fuelB, capB, fuelA, capA, requestedKg);
            if (planned <= 0 || (donorFirst && requestedKg - planned > 1e-7))
            { message = UI.FlightDesk.T("Changed"); return false; }
            if (job == null)
            {
                message = UI.FlightDesk.T("PairChanged");
                if (planned <= 1) return false;
                CraftRecord donor = forward ? a : b;
                CraftRecord receiver = forward ? b : a;
                bool queued;
                if (string.IsNullOrEmpty(supplyOperationId))
                {
                    queued = OrbitalServiceJob.Queue(donor, receiver, planned, link.operationId);
                }
                else
                {
                    queued = OrbitalServiceJob.QueueSupply(donor, receiver, planned, link, supplyOperationId, out string queueWhy);
                    if (!queued && !string.IsNullOrEmpty(queueWhy)) message = queueWhy;
                }
                if (!queued) return false;
                message = UI.FlightDesk.T("Priming");
                return true;
            }
            if (job.NextKg <= 0) return true;
            CraftRecord? donorCraft = registry.Get(job.first);
            CraftRecord? receiverCraft = registry.Get(job.second);
            if (donorCraft == null || receiverCraft == null || !link.Involves(donorCraft.craftId) || !link.Involves(receiverCraft.craftId))
            {
                message = UI.FlightDesk.T("PairChanged");
                return false;
            }
            double moved = TransferFuelBetweenCrafts(sg, donorCraft, receiverCraft, job.NextKg);
            if (!(moved > 0)) return false;
            job.transferred += moved;
            if (job.transferred + 1e-7 < job.requested) return true;
            ActivitySettlement s = program.Submit(evt);
            message = $"{donorCraft.name} → {receiverCraft.name}  {job.transferred:0.##} kg  " + s.summary;
            Log.Message("[NFexp·补给] " + message);
            return s.accepted;
        }
    }
}
