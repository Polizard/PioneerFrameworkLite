using System;
using System.Collections.Generic;
using NFexp.Payload;
using NFexp.Research;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Ground
{
    /// <summary>地面质量/加注/推重比预览（交接稿 §2.2 / §4.2 菜单 40）。</summary>
    public sealed class FuelStatePreview
    {
        public bool siteOk;
        public string siteIssue = "";
        public float fuelKg;
        public float capacityKg;
        public float payloadMassKg;
        public double dryMassKg;
        public double thrustN;
        public double exhaustVelocity;
        public double surfaceGravity;
        public RocketMassEstimate mass = new();
        public float availableStoreKg;
        public int storeCount;
        public int tankCount;
        /// <summary>true = 简易台从工位附近松散化合燃料直接搬入（不经过储罐/控制台）。</summary>
        public bool simpleFuel;
        public int nearbyFuelUnits;
        public float nearbyFuelKg;
        public int nearbyFuelStacks;
        public bool fuelOk;
        public bool twrOk;
        public string Summary = "";
    }

    /// <summary>
    /// 地面加注桥：范围供料（储罐→箭）、回输（箭→储罐）、逐罐守恒、质量/推重比预览。
    /// 箭内实存走 PFL CraftFuelingService 的账本（手动罐，per-part kg）；地面储罐实存走 NF CompPropellantStore。
    /// 关键守恒：转移前地面可用量 + 箭内量 = 转移后两者之和（排除已记录的飞行消耗）。
    /// </summary>
    public static partial class FuelingBridge
    {
        public const string ChemicalPropellant = NfFuelingCore.ChemicalPropellantDefName;
        public const float SimpleFuelRadius = NfFuelingCore.SimpleFuelRadius;

        public static List<CompPropellantStore> StoresForPad(Map? map, IntVec3 padPos)
        {
            var list = new List<CompPropellantStore>();
            if (map == null) return list;
            foreach (CompPropellantStore s in MapCompCache.StoresOnMap(map))
            {
                if (s == null || s.parent == null || s.parent.Destroyed) continue;
                if (s.InRange(padPos)) list.Add(s);
            }
            list.Sort((a, b) =>
            {
                int c = a.DistanceTo(padPos).CompareTo(b.DistanceTo(padPos));
                return c != 0 ? c : a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber);
            });
            return list;
        }

        public static float TotalStoreKg(List<CompPropellantStore> stores)
        {
            float sum = 0f;
            foreach (CompPropellantStore s in stores) if (s != null) sum += s.StoredKg;
            return sum;
        }

        /// <summary>储罐从半径内化合燃料堆自动收货（按完整单位搬运；每单位 +100 kg）。</summary>
        public static int CollectStores(Map? map, float seconds)
        {
            if (map?.listerThings == null) return 0;
            int totalUnits = 0;
            foreach (CompPropellantStore store in MapCompCache.StoresOnMap(map))
            {
                if (store == null || store.parent == null || store.parent.Destroyed) continue;
                if (!store.intakeEnabled || store.parent.Faction != Faction.OfPlayer) continue;
                float free = store.FreeKg;
                if (free < (float)NfFuelingCore.ChemfuelKgPerUnit - 1e-3f) continue;
                float budgetKg = Math.Max(0f, store.Props.intakeKgPerSecond * Math.Max(0f, seconds));
                int maxUnits = (int)Math.Floor(Math.Min(free, budgetKg) / NfFuelingCore.ChemfuelKgPerUnit + 1e-6);
                if (maxUnits <= 0) continue;
                IntVec3 pos = store.parent.Position;
                float radius = store.Props.serviceRadius;
                var candidates = new List<Thing>();
                foreach (Thing t in map.listerThings.ThingsOfDef(ThingDefOf.Chemfuel))
                {
                    if (t == null || t.Destroyed || !t.Spawned || t.stackCount <= 0) continue;
                    if (!store.CanCollect(t.IsForbidden(Faction.OfPlayer))) continue;
                    if ((t.Position - pos).LengthHorizontal > radius + 0.001f) continue;
                    candidates.Add(t);
                }
                candidates.Sort((a, b) =>
                {
                    int c = (a.Position - pos).LengthHorizontalSquared.CompareTo((b.Position - pos).LengthHorizontalSquared);
                    return c != 0 ? c : a.thingIDNumber.CompareTo(b.thingIDNumber);
                });
                int taken = 0;
                foreach (Thing t in candidates)
                {
                    int take = Math.Min(t.stackCount, maxUnits - taken);
                    if (take <= 0) break;
                    Thing part = t.SplitOff(take);
                    if (part != null) part.Destroy(DestroyMode.Vanish);
                    taken += take;
                }
                if (taken > 0)
                {
                    store.AddKg((float)(taken * NfFuelingCore.ChemfuelKgPerUnit));
                    totalUnits += taken;
                }
            }
            return totalUnits;
        }

        /// <summary>为订单的成品注册逐罐燃料账本（空罐初值 0；容量取 Def）。幂等：已有罐则直接成功。</summary>
        public static bool EnsureTanks(GroundOrderRecord order, RocketDesignSpec? design, out string reason)
        {
            reason = "";
            if (order == null) { reason = "缺少订单"; return false; }
            if (order.craftId < 0) { reason = "订单还没有成品船籍（先完工）"; return false; }
            CraftFuelingService? fuel = CraftFuelingService.Instance;
            if (fuel == null) { reason = "缺少 CraftFuelingService（游戏未加载 PFL 船籍/加注服务）"; return false; }
            FuelSummary existing = fuel.GetActualFuel(order.craftId);
            if (existing.tanks.Count > 0) return true;
            if (design?.parts == null || design.parts.Count == 0) { reason = "缺少设计规格"; return false; }
            int index = 0;
            bool any = false;
            foreach (DesignPartSpec entry in design.parts)
            {
                if (entry == null) continue;
                ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(entry.defName);
                if (def == null) { reason = "缺少部件定义：" + entry.defName; return false; }
                // 2026-12-28：罐判定不再看 category —— 单件“探空试验段”是 category=thruster +
                // tank 走 presets（def.tankCapacityKg 也标 10000）；任何带化学推进剂容量 > 0 的部件都建逐罐账本。
                float capacityKg = ChemicalTankCapacityKgOf(def);
                if (capacityKg <= 0f) continue;
                int count = RocketDesignRules.PartCountOf(entry);
                for (int i = 0; i < count; i++)
                {
                    var tank = new FuelTankRecord
                    {
                        partId = "nf-tank:" + index,
                        partDefName = def.defName,
                        propellantDefName = def.propellantDefName,
                        stageId = entry.stageId,
                        capacityKg = capacityKg,
                        actualKg = 0f,
                        isManual = true
                    };
                    FuelingResult r = fuel.RegisterTank(order.craftId, tank, markManual: true);
                    if (!r.success) { reason = "登记储罐失败：" + r.message; return false; }
                    index++;
                    any = true;
                }
            }
            if (!any) { reason = "设计里没有化学推进剂储罐（" + ChemicalPropellant + "）"; return false; }
            reason = "";
            return true;
        }

        public static FuelSummary? FuelSummaryOf(GroundOrderRecord order)
        {
            if (order == null || order.craftId < 0) return null;
            CraftFuelingService? fuel = CraftFuelingService.Instance;
            if (fuel == null) return null;
            return fuel.GetActualFuel(order.craftId);
        }

        public static float FuelKgOf(GroundOrderRecord order) => FuelSummaryOf(order)?.totalActualKg ?? 0f;
        public static float CapacityKgOf(GroundOrderRecord order) => FuelSummaryOf(order)?.totalCapacityKg ?? 0f;

        /// <summary>
        /// 从范围内储罐向箭内加注最多 maxKg（逐罐按容量补满，先近后远、同距按稳定 ID）。
        /// 先按 plan 预留，再用 PFL AddFuel 的实际接受量提交两端账目；拒绝/中断释放预留。
        /// 返回实际加注 kg。
        /// </summary>
        public static float PumpFuel(Map? map, GroundOrderRecord order, IntVec3 padPos, float maxKg)
        {
            if (map == null || order == null || order.craftId < 0 || !(maxKg > 0f)) return 0f;
            CraftFuelingService? fuel = CraftFuelingService.Instance;
            if (fuel == null) return 0f;
            List<CompPropellantStore> stores = StoresForPad(map, padPos);
            if (stores.Count == 0) return 0f;
            FuelSummary summary = fuel.GetActualFuel(order.craftId);
            if (summary.tanks.Count == 0) return 0f;

            // 预留：每个储罐本次最多可供多少（按稳定顺序把 maxKg 摊到储罐/罐位）
            float remaining = maxKg;
            var storeReserve = new float[stores.Count];
            for (int si = 0; si < stores.Count && remaining > 1e-3f; si++)
            {
                float avail = Math.Max(0f, stores[si].StoredKg);
                float take = Math.Min(avail, remaining);
                storeReserve[si] = take;
                remaining -= take;
            }
            float totalAdded = 0f;
            for (int si = 0; si < stores.Count; si++)
            {
                float reserve = storeReserve[si];
                if (reserve <= 1e-3f) continue;
                CompPropellantStore store = stores[si];
                foreach (FuelTankRecord tank in summary.tanks)
                {
                    if (reserve <= 1e-3f) break;
                    if (tank == null || tank.isPayload) continue;
                    float room = Math.Max(0f, tank.capacityKg - tank.actualKg);
                    if (room <= 1e-3f) continue;
                    float take = Math.Min(room, reserve);
                    if (take <= 1e-3f) continue;
                    FuelingResult res = fuel.AddFuel(order.craftId, tank.stageId, tank.partId, take, respectTarget: false);
                    if (!res.success || res.addedKg <= 0f)
                    {
                        Log.Warning($"[NFexp·加注] AddFuel 拒绝/未接受（tank={tank.partId}, take={take:0.#}）：{res.message}");
                        continue;
                    }
                    float moved = store.TakeKg(res.addedKg);
                    if (moved < res.addedKg - 1e-3f)
                    {
                        // 储罐余额不足（不应发生：已按 StoredKg 预留）；以实际可扣量对账，并冲销多出的箭内量。
                        FuelingResult rollback = fuel.DrainFuel(order.craftId, tank.stageId, tank.partId, res.addedKg - moved);
                        if (!rollback.success) Log.Error("[NFexp·加注] 预留对账失败：无法冲销多出的 " + (res.addedKg - moved).ToString("0.###") + " kg：" + rollback.message);
                        totalAdded += moved;
                        reserve -= moved;
                    }
                    else
                    {
                        totalAdded += moved;
                        reserve -= moved;
                    }
                    tank.actualKg += res.addedKg;   // 本地镜像；下一次循环仍以账本为准
                }
                summary = fuel.GetActualFuel(order.craftId);
            }
            return totalAdded;
        }

        /// <summary>回输：把箭内最多 kg 抽回范围内储罐（受剩余库容约束；只移动实际剩余工质，不刷物品）。</summary>
        public static float DrainToStores(Map? map, GroundOrderRecord order, IntVec3 padPos, float kg)
        {
            if (map == null || order == null || order.craftId < 0 || !(kg > 0f)) return 0f;
            CraftFuelingService? fuel = CraftFuelingService.Instance;
            if (fuel == null) return 0f;
            List<CompPropellantStore> stores = StoresForPad(map, padPos);
            if (stores.Count == 0) return 0f;
            FuelSummary summary = fuel.GetActualFuel(order.craftId);
            if (summary.tanks.Count == 0) return 0f;

            float storeRoom = 0f;
            foreach (CompPropellantStore s in stores) storeRoom += s.FreeKg;
            float request = Math.Min(kg, Math.Min(summary.totalActualKg, storeRoom));
            if (request <= 1e-3f) return 0f;

            // 先从箭内逐罐抽取，再按稳定顺序回输到储罐剩余库容。
            float remaining = request;
            float removedTotal = 0f;
            foreach (FuelTankRecord tank in summary.tanks)
            {
                if (remaining <= 1e-3f) break;
                if (tank == null || tank.isPayload) continue;
                float available = Math.Max(0f, tank.actualKg);
                if (available <= 1e-3f) continue;
                float take = Math.Min(available, remaining);
                FuelingResult res = fuel.DrainFuel(order.craftId, tank.stageId, tank.partId, take);
                if (!res.success || res.removedKg <= 0f)
                {
                    Log.Warning($"[NFexp·回输] DrainFuel 拒绝/未移除（tank={tank.partId}, take={take:0.#}）：{res.message}");
                    continue;
                }
                float put = 0f;
                float left = res.removedKg;
                foreach (CompPropellantStore store in stores)
                {
                    if (left <= 1e-3f) break;
                    float accepted = store.AddKg(left);
                    put += accepted;
                    left -= accepted;
                }
                if (left > 1e-3f)
                {
                    // 储罐剩余库容不足（已按 FreeKg 约束请求；并发变化时把未回输的部分退回箭内）。
                    FuelingResult rollback = fuel.AddFuel(order.craftId, tank.stageId, tank.partId, left, respectTarget: false);
                    if (!rollback.success || rollback.addedKg < left - 1e-3f)
                        Log.Error("[NFexp·回输] 回输对账失败：无法退回 " + left.ToString("0.###") + " kg 到箭内：" + rollback.message);
                    removedTotal += put;
                }
                else
                {
                    removedTotal += put;
                }
                remaining -= res.removedKg;
                tank.actualKg = Math.Max(0f, tank.actualKg - res.removedKg);
            }
            return removedTotal;
        }

        /// <summary>按设计 Def 计算干重/推力/有效排气速度（不依赖地图）。</summary>
        public static bool TryGetDesignStats(RocketDesignSpec? design, out double dryMassKg, out double thrustN, out double exhaustVelocity, out string reason)
        {
            dryMassKg = 0.0;
            thrustN = 0.0;
            exhaustVelocity = 0.0;
            reason = "";
            if (design?.parts == null || design.parts.Count == 0) { reason = "设计为空"; return false; }
            double totalFlow = 0.0;
            foreach (DesignPartSpec entry in design.parts)
            {
                if (entry == null) continue;
                ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(entry.defName);
                if (def == null) { reason = "缺少部件定义：" + entry.defName; return false; }
                int count = RocketDesignRules.PartCountOf(entry);
                dryMassKg += (double)def.massKg * count;
                if (string.Equals(def.category, "thruster", StringComparison.Ordinal))
                {
                    thrustN += (double)def.exhaustVelocity * def.massFlowRate * count;
                    totalFlow += (double)def.massFlowRate * count;
                }
            }
            if (totalFlow > 0.0) exhaustVelocity = thrustN / totalFlow;
            if (thrustN <= 0.0) { reason = "设计没有可用推进器"; return false; }
            return true;
        }

        public static bool TryGetSurfaceGravity(Map? map, out int bodyId, out double surfaceGravity, out double targetRadius, out double targetAltitude, out string reason)
        {
            bodyId = -1;
            surfaceGravity = double.NaN;
            targetRadius = double.NaN;
            targetAltitude = double.NaN;
            reason = "";
            if (!LaunchSite.TryResolve(map, out LaunchSite site, out string siteReason))
            {
                reason = "发射站点无法解析：" + siteReason;
                return false;
            }
            bodyId = site.BodyId;
            if (site.Radius <= 0.0 || site.Mu <= 0.0) { reason = "站点天体半径/引力参数无效"; return false; }
            surfaceGravity = site.Mu / (site.Radius * site.Radius);
            LaunchGuidanceParams launchParams = LaunchGuidanceParams.ForBody(site.TargetInputs, out LaunchTargetResult target);
            if (!target.Feasible) { reason = "目标轨道不可行：" + target.Reason; return false; }
            targetRadius = target.TargetRadius;
            targetAltitude = target.TargetAltitude;
            _ = launchParams;
            return true;
        }

        public static FuelStatePreview Preview(Map? map, GroundOrderRecord? order, RocketDesignSpec? design, float payloadMassKg, IntVec3 padPos)
        {
            var p = new FuelStatePreview { payloadMassKg = Math.Max(0f, payloadMassKg) };
            if (map == null || order == null) { p.Summary = "缺少地图/订单"; return p; }
            FuelSummary? summary = FuelSummaryOf(order);
            if (summary != null)
            {
                p.fuelKg = summary.totalActualKg;
                p.capacityKg = summary.totalCapacityKg;
                p.tankCount = summary.tanks.Count;
            }
            // 简易台（探空）不依赖储罐：附近松散 Chemfuel 即来源；轨道工位保持原储罐链路。
            bool simple = string.Equals(order.missionKind, FirstFlightPreset.MissionSounding, StringComparison.Ordinal);
            p.simpleFuel = simple;
            if (simple)
            {
                CountNearbyChemfuel(map, padPos, SimpleFuelRadius, out int units, out int stacks);
                p.nearbyFuelUnits = units;
                p.nearbyFuelStacks = stacks;
                p.nearbyFuelKg = (float)(units * NfFuelingCore.ChemfuelKgPerUnit);
            }
            else
            {
                List<CompPropellantStore> stores = StoresForPad(map, padPos);
                p.storeCount = stores.Count;
                p.availableStoreKg = TotalStoreKg(stores);
            }
            if (!TryGetDesignStats(design, out p.dryMassKg, out p.thrustN, out p.exhaustVelocity, out string designReason))
            {
                p.siteIssue = designReason;
                p.Summary = "无法估算：" + designReason;
                return p;
            }
            if (!TryGetSurfaceGravity(map, out int bodyId, out double g, out double targetRadius, out double targetAltitude, out string siteReason))
            {
                p.siteOk = false;
                p.siteIssue = siteReason;
                p.Summary = "无法估算：" + siteReason;
                return p;
            }
            p.siteOk = true;
            p.surfaceGravity = g;
            p.mass = NfFuelingCore.Estimate(p.dryMassKg, p.payloadMassKg, p.fuelKg, p.thrustN, p.exhaustVelocity, g);
            p.fuelOk = p.fuelKg > 0.001f;
            p.twrOk = p.mass.twr > 1.0;
            string fuelSource = simple
                ? $"附近化合燃料 {p.nearbyFuelUnits} 单位（{p.nearbyFuelKg / 1000.0:F2} t，{p.nearbyFuelStacks} 堆，半径 {SimpleFuelRadius:0} 格；简易台免储罐）"
                : $"储罐 {p.storeCount} 个/可用 {p.availableStoreKg / 1000.0:F2} t";
            p.Summary = $"干重 {p.dryMassKg / 1000.0:F2} t + 载荷 {p.payloadMassKg:0.#} kg + 燃料 {p.fuelKg / 1000.0:F2} t = {p.mass.totalMassKg / 1000.0:F2} t；"
                + $"推力 {p.thrustN / 1000.0:F0} kN；g={g:F2} m/s²；TWR={p.mass.twr:F2}；理论 Δv={p.mass.idealDeltaV / 1000.0:F2} km/s；"
                + $"{fuelSource}；目标 h={targetAltitude / 1000.0:F0} km"
                + (p.fuelOk ? "" : "；空罐不能起飞") + (p.twrOk ? "" : "；推重比≤1");
            return p;
        }
    }
}
