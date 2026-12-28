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
    /// 前提：两艘 NF 对接试验箭已通过 PFL CraftDockingService.DockMechanical 建立真实对接关系
    /// （CraftDockingLedger 有记录）、双方都在圆轨；随后把供体船推进剂罐的实存质量按 kg 转移到受体船罐
    /// （1 kg 对 1 kg 守恒；改的是 SpacePart 的 PropellantTankComponentData.massKg，再走 InvalidateStats 重建推进源），
    /// 同一对对接船的“补给交付”只结算一次（AerospaceProgram 重放键 dockpair:lo:hi + supply）。
    /// 注意：这是 NFexp 的业务内容；通用的“对接关系/机械对接/罐组件”都由 PFL 公开接口提供。
    /// </summary>
    public static class DockingSupplyService
    {
        public const double DefaultTransferKg = 5000.0;
        private const string Chemical = "PF_Propellant_Chemical";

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

        public static void TankTotals(SpaceGameComp sg, int groupId, out double fuel, out double capacity)
        {
            fuel = 0.0; capacity = 0.0;
            SpaceEntityGroup? g = sg.GetGroupById(groupId);
            if (g == null) return;
            foreach (int eid in g.GetEntityIds())
            {
                SpaceEntity? e = sg.GetEntityById(eid);
                if (e == null) continue;
                foreach (SpacePart part in e.Parts)
                {
                    if (part == null || part.isDestroyed) continue;
                    PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
                    if (tank == null || tank.propellantDefName != Chemical || !(tank.capacityKg > 0.0)) continue;
                    fuel += tank.massKg;
                    capacity += tank.capacityKg;
                }
            }
        }

        private static double MoveFuel(SpaceGameComp sg, int donorGroupId, int receiverGroupId, double kg)
        {
            if (!(kg > 0.0)) return 0.0;
            double remaining = kg;
            var donorTanks = new List<PropellantTankComponentData>();
            var receiverTanks = new List<PropellantTankComponentData>();
            var donorEntities = new List<SpaceEntity>();
            var receiverEntities = new List<SpaceEntity>();
            void Collect(int gid, List<PropellantTankComponentData> tanks, List<SpaceEntity> ents)
            {
                SpaceEntityGroup? g = sg.GetGroupById(gid);
                if (g == null) return;
                foreach (int eid in g.GetEntityIds())
                {
                    SpaceEntity? e = sg.GetEntityById(eid);
                    if (e == null) continue;
                    bool any = false;
                    foreach (SpacePart part in e.Parts)
                    {
                        if (part == null || part.isDestroyed) continue;
                        PropellantTankComponentData? t = part.GetComponent<PropellantTankComponentData>();
                        if (t == null || t.propellantDefName != Chemical || !(t.capacityKg > 0.0)) continue;
                        tanks.Add(t); any = true;
                    }
                    if (any) ents.Add(e);
                }
            }
            Collect(donorGroupId, donorTanks, donorEntities);
            Collect(receiverGroupId, receiverTanks, receiverEntities);
            // 先计算可实际移动量（防止一边多余导致不守恒）。
            double donorFuel = 0, donorCap = 0, recvFuel = 0, recvCap = 0;
            foreach (var t in donorTanks) { donorFuel += t.massKg; donorCap += t.capacityKg; }
            foreach (var t in receiverTanks) { recvFuel += t.massKg; recvCap += t.capacityKg; }
            double plan = PlanTransferKg(donorFuel, donorCap, recvFuel, recvCap, remaining);
            if (!(plan > 1.0)) return 0.0;
            double moved = 0.0;
            // 供体逐个罐扣，直到移够；每罐不低于 0。
            for (int i = 0; i < donorTanks.Count && plan > 1e-9; i++)
            {
                var t = donorTanks[i];
                double take = Math.Min(plan, Math.Max(0.0, t.massKg));
                t.massKg -= take;
                plan -= take;
                moved += take;
            }
            // 受体逐个罐加，直到放完（按容量）；实际加入量 = 实际移出量（如果容不下则回滚差额）。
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
                // 受体实际容不下（理论上 PlanTransferKg 已避免）：把差额退回供体，守恒。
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
            if (moved > 1e-9)
            {
                foreach (SpaceEntity e in donorEntities) e.InvalidateStats();
                foreach (SpaceEntity e in receiverEntities) e.InvalidateStats();
            }
            return moved;
        }

        /// <summary>在已建立真实对接关系的两艘船之间交付推进剂，并提交 A8 RoutineSpaceOperation/Routine。</summary>
        public static bool TryDeliver(int craftIdA, int craftIdB, double requestedKg, out string message)
            => TryDeliver(craftIdA, craftIdB, requestedKg, out message, donorFirst: false);

        public static bool TryDeliver(int craftIdA, int craftIdB, double requestedKg, out string message, bool donorFirst)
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
            bool docked = false;
            foreach (CraftDockRelation rel in ledger.Relations)
                if (rel != null && ((rel.hostCraftId == a.craftId && rel.visitorCraftId == b.craftId) || (rel.hostCraftId == b.craftId && rel.visitorCraftId == a.craftId))) { docked = true; break; }
            if (!docked) { message = "两船尚未对接（CraftDockingLedger 无关系），不能补给。"; return false; }
            SpaceEntityGroup? ga = a.groupId >= 0 ? sg.GetGroupById(a.groupId) : null;
            SpaceEntityGroup? gb = b.groupId >= 0 ? sg.GetGroupById(b.groupId) : null;
            if (ga == null || gb == null || ga == gb || !ga.IsActive || !gb.IsActive ||
                !ga.IsCircularOrbit || !gb.IsCircularOrbit || a.state is CraftState.Destroyed or CraftState.Merged ||
                b.state is CraftState.Destroyed or CraftState.Merged) { message = "两船必须都在圆轨上才能进行补给交付。"; return false; }
            if (!PhysicsQueries.TryGetRendezvousProbe(ga.GroupId,gb.GroupId,out double distanceKm,out _,out _) ||
                !double.IsFinite(distanceKm) || distanceKm < 0 || distanceKm > Launch.FollowUpMissions.DockingMaxRendezvousKm)
            { message = UI.FlightDesk.T("PairChanged"); return false; }
            int lo = Math.Min(a.craftId, b.craftId), hi = Math.Max(a.craftId, b.craftId);
            var evt = new AerospaceEvent
            {
                sourceKind = "supply",
                sourceInstanceId = "dockpair:" + lo + ":" + hi,
                occurrenceId = "supply",
                eventType = AerospaceConstants.EventRoutineSpaceOperation,
                missionKind = AerospaceConstants.MissionRoutine,
                success = true,
                relatedId = "craft:" + lo + "+" + hi + ";group:" + ga.GroupId + "+" + gb.GroupId,
                gameTick = Find.TickManager?.TicksGame ?? 0.0,
                note = "real docked propellant transfer between two NF docking test craft (A8 supply delivery)"
            };
            ActivitySettlement preview = program.Preview(evt);
            if (!preview.accepted) { message = "本次补给交付不结算：" + (string.IsNullOrEmpty(preview.rejectReason) ? preview.summary : preview.rejectReason); return false; }
            // 选择供体：剩余可转移量更大的一方；受体另一方。
            TankTotals(sg, ga.GroupId, out double fuelA, out double capA);
            TankTotals(sg, gb.GroupId, out double fuelB, out double capB);
            double spareA = Math.Max(0.0, fuelA - capA * 0.20);
            double spareB = Math.Max(0.0, fuelB - capB * 0.20);
            if (donorFirst && PlanTransferKg(fuelA,capA,fuelB,capB,requestedKg) != requestedKg)
            { message = UI.FlightDesk.T("Changed"); return false; }
            int donor = donorFirst || spareA >= spareB ? ga.GroupId : gb.GroupId;
            int receiver = donor == ga.GroupId ? gb.GroupId : ga.GroupId;
            double moved = MoveFuel(sg, donor, receiver, requestedKg);
            if (!(moved > 1.0)) { message = "没有可转移的推进剂（供体余量不足或受体已满）；未结算 A8。"; return false; }
            ActivitySettlement s = program.Submit(evt);
            TankTotals(sg, ga.GroupId, out double aAfter, out _);
            TankTotals(sg, gb.GroupId, out double bAfter, out _);
            message = $"补给交付 {(donor == ga.GroupId ? a.name : b.name)} → {(donor == ga.GroupId ? b.name : a.name)}：转移 {moved / 1000.0:0.00} t 化学推进剂（逐罐质量守恒；A 船罐内 {aAfter / 1000.0:0.0} t，B 船罐内 {bAfter / 1000.0:0.0} t）；" + s.summary;
            Log.Message("[NFexp·补给] " + message);
            return s.accepted || moved > 0.0;
        }
    }
}
