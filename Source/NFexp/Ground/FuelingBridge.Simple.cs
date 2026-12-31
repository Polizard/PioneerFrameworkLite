using System;
using System.Collections.Generic;
using System.Text;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace NFexp.Ground
{
    /// <summary>
    /// 简易台“装入化合燃料（附近）”结果：
    /// · 整单位搬运（1 单位=100 kg），不切分物品、不四舍五入；
    /// · requestedUnits 受“罐容可容纳整单位”与“预算（手动=不限，自动=速率×秒）”双重约束；
    /// · shortfallUnits/shortfallKg = 请求但因附近供应不足未装入的部分（不足时明确报缺）。
    /// </summary>
    public sealed class SimpleFuelLoadResult
    {
        public bool ok;
        public string reason = "";
        public int requestedUnits;
        public int unitsMoved;
        public float kgAdded;
        public float kgRequested;
        public int shortfallUnits;
        public float shortfallKg;
        /// <summary>罐内容量中不足 1 整单位（&lt;100 kg）的零头空间（整单位物品永远填不满，单列不隐瞒）。</summary>
        public float capacityResidueKg;
        public float tankFreeKgBefore;
        public float tankFreeKgAfter;
        public float tankActualKgAfter;
        public float tankCapacityKg;
        public int nearbyUnitsBefore;
        public int nearbyUnitsAfter;
        public int nearbyStacksAfter;
        public float nearbyKgAfter;

        public string Summary
        {
            get
            {
                if (!ok) return string.IsNullOrEmpty(reason) ? "未能装入化合燃料。" : reason;
                var sb = new StringBuilder();
                if (unitsMoved > 0)
                    sb.Append("已装入 ").Append(unitsMoved).Append(" 单位（").Append(kgAdded.ToString("0.#")).Append(" kg）化合燃料到逐罐账本（1 单位 = 100 kg）");
                else if (requestedUnits == 0)
                    sb.Append("罐容已满（").Append(tankActualKgAfter.ToString("0.#")).Append("/").Append(tankCapacityKg.ToString("0.#")).Append(" kg），无需装入");
                else
                    sb.Append("附近没有可用的化合燃料，未装入");
                if (shortfallUnits > 0)
                    sb.Append("；还缺 ").Append(shortfallUnits).Append(" 单位（").Append(shortfallKg.ToString("0.#")).Append(" kg）");
                if (unitsMoved > 0 || shortfallUnits > 0)
                    sb.Append("；罐内 ").Append(tankActualKgAfter.ToString("0.#")).Append("/").Append(tankCapacityKg.ToString("0.#"))
                      .Append(" kg；附近剩余 ").Append(nearbyUnitsAfter).Append(" 单位（").Append(nearbyKgAfter.ToString("0.#"))
                      .Append(" kg，").Append(nearbyStacksAfter).Append(" 堆）");
                if (capacityResidueKg > 0.001f)
                    sb.Append("；罐容余 ").Append(capacityResidueKg.ToString("0.#")).Append(" kg 不足 1 整单位，无法用化合燃料物品填入");
                sb.Append("。");
                return sb.ToString();
            }
        }
    }

    /// <summary>简易台附近燃料库存/罐容/缺口只读状态（供 UI 显示“剩余库存”）。</summary>
    public sealed class SimpleFuelStatus
    {
        public bool ok;
        public string reason = "";
        public bool isSimplePad;
        public int nearbyUnits;
        public int nearbyStacks;
        public float nearbyKg;
        public float tankActualKg;
        public float tankCapacityKg;
        public float tankFreeKg;
        /// <summary>装满罐容还需的整单位数（向下取整；零头空间单列 capacityResidueKg）。</summary>
        public int wholeUnitsToFill;
        /// <summary>其中附近化合燃料还缺的整单位数（0 = 附近库存足够装满）。</summary>
        public int missingUnits;
        public float missingKg;
        public float capacityResidueKg;
        public bool autoFuel;

        public string Summary
        {
            get
            {
                if (!ok) return string.IsNullOrEmpty(reason) ? "无法读取简易台燃料状态。" : reason;
                var sb = new StringBuilder();
                sb.Append("附近化合燃料：").Append(nearbyUnits).Append(" 单位 / ").Append(nearbyKg.ToString("0.#"))
                  .Append(" kg（").Append(nearbyStacks).Append(" 堆，半径 ").Append(NfFuelingCore.SimpleFuelRadius.ToString("0")).Append(" 格）；罐内 ")
                  .Append(tankActualKg.ToString("0.#")).Append("/").Append(tankCapacityKg.ToString("0.#"))
                  .Append(" kg，装满还需 ").Append(wholeUnitsToFill).Append(" 单位（").Append(tankFreeKg.ToString("0.#")).Append(" kg）");
                if (missingUnits > 0)
                    sb.Append("，附近还缺 ").Append(missingUnits).Append(" 单位（").Append(missingKg.ToString("0.#")).Append(" kg）");
                if (capacityResidueKg > 0.001f)
                    sb.Append("；罐容余 ").Append(capacityResidueKg.ToString("0.#")).Append(" kg 不足 1 整单位");
                sb.Append("；自动装料=").Append(autoFuel ? "开" : "停").Append("。");
                return sb.ToString();
            }
        }
    }

    /// <summary>
    /// 简易台“回输到工位附近”结果：
    /// · 只放回整单位 Chemfuel 到地图（1 单位=100 kg）；罐内不足 1 单位的零头保留在罐内；
    /// · 请求 150 kg 只回 1 单位（100 kg），余 50 kg 留罐；罐内 &lt;100 kg 时回 0，绝不四舍五入刷物品；
    /// · 落地失败/扣料不足的未回部分回滚到罐内，保证“罐内 + 地面”守恒。
    /// </summary>
    public sealed class SimpleFuelReturnResult
    {
        public bool ok;
        public string reason = "";
        public int requestedUnits;
        public int unitsReturned;
        public float kgRequested;
        public float kgReturned;
        public int shortfallUnits;
        public float shortfallKg;
        public float tankActualKgBefore;
        public float tankActualKgAfter;
        public float residualKg;
        public float tankCapacityKg;
        public int stacksPlaced;
        public int nearbyUnitsAfter;
        public float nearbyKgAfter;

        public string Summary
        {
            get
            {
                if (!ok) return string.IsNullOrEmpty(reason) ? "未能回输化合燃料。" : reason;
                var sb = new StringBuilder();
                if (requestedUnits == 0)
                {
                    if (tankActualKgBefore + NfFuelingCore.UnitEpsilon < NfFuelingCore.ChemfuelKgPerUnit)
                        sb.Append("罐内仅 ").Append(tankActualKgBefore.ToString("0.#")).Append(" kg，不足 1 单位（100 kg），未回输；零头保留在罐内");
                    else
                        sb.Append("请求回输量不足 1 单位（100 kg），未回输；罐内 ").Append(tankActualKgBefore.ToString("0.#")).Append(" kg 保留");
                }
                else
                {
                    sb.Append("已把 ").Append(unitsReturned).Append(" 单位（").Append(kgReturned.ToString("0.#")).Append(" kg）化合燃料放回工位附近地面（")
                      .Append(stacksPlaced).Append(" 堆）；罐内余 ").Append(residualKg.ToString("0.#")).Append(" kg（零头保留，不四舍五入）");
                    if (shortfallUnits > 0)
                        sb.Append("；应回 ").Append(requestedUnits).Append(" 单位，实际少回 ").Append(shortfallUnits)
                          .Append(" 单位（").Append(shortfallKg.ToString("0.#")).Append(" kg），未落地部分已回滚，请查日志");
                }
                sb.Append("。");
                return sb.ToString();
            }
        }
    }

    public static partial class FuelingBridge
    {
        /// <summary>
        /// 化学推进剂罐容量判定（2026-12-28 架构调整：不再看 category）：
        /// · 任何 category 的部件，只要 tankCapacityKg &gt; 0 且 propellantDefName == PF_Propellant_Chemical 即视为化学罐；
        ///   单件“探空试验段”（category=thruster，罐走 presets，def.tankCapacityKg=10000）由此登记逐罐账本；
        /// · 若 def.tankCapacityKg 未写但 presets 里带 PropellantTankComponentData 容量且 Def 声明化学推进剂，取 presets 容量兜底；
        /// · 同一部件只取一个容量（def 优先，避免 def + preset 重复计容）。
        /// </summary>
        public static float ChemicalTankCapacityKgOf(ShipPartDef? def)
        {
            if (def == null) return 0f;
            if (!string.Equals(def.propellantDefName, ChemicalPropellant, StringComparison.Ordinal)) return 0f;
            if (def.tankCapacityKg > 0f) return def.tankCapacityKg;
            if (!string.Equals(def.category, "tank", StringComparison.Ordinal))
            {
                float preset = PartCatalogTraits.PresetTankCapacityKg(def);
                if (preset > 0f) return preset;
            }
            return 0f;
        }

        private static bool IsListableNearbyChemfuel(Thing? t, Faction? playerFaction)
        {
            if (t == null || t.Destroyed || !t.Spawned || t.stackCount <= 0) return false;
            if (t.def != ThingDefOf.Chemfuel) return false;
            // 与储罐收货同口径：玩家禁止（forbidden）的化合燃料不自动拿走，避免抢走指定用途的库存。
            if (playerFaction != null && t.IsForbidden(playerFaction)) return false;
            return true;
        }

        private static List<Thing> NearbyChemfuelCandidates(Map? map, IntVec3 padPos, float radius)
        {
            var list = new List<Thing>();
            if (map?.listerThings == null || !padPos.IsValid) return list;
            float r = Math.Max(0f, radius) + 0.001f;
            float r2 = r * r;
            Faction? player = Faction.OfPlayer;
            foreach (Thing t in map.listerThings.ThingsOfDef(ThingDefOf.Chemfuel))
            {
                if (!IsListableNearbyChemfuel(t, player)) continue;
                if ((t.Position - padPos).LengthHorizontalSquared > r2) continue;
                list.Add(t);
            }
            list.Sort((a, b) =>
            {
                int c = (a.Position - padPos).LengthHorizontalSquared.CompareTo((b.Position - padPos).LengthHorizontalSquared);
                return c != 0 ? c : a.thingIDNumber.CompareTo(b.thingIDNumber);
            });
            return list;
        }

        /// <summary>统计工位附近（半径含等号）可用的松散化合燃料：总单位数（1 单位=100 kg）与堆数；跳过 forbidden。</summary>
        public static void CountNearbyChemfuel(Map? map, IntVec3 padPos, float radius, out int units, out int stacks)
        {
            units = 0;
            stacks = 0;
            List<Thing> list = NearbyChemfuelCandidates(map, padPos, radius);
            for (int i = 0; i < list.Count; i++)
            {
                units += list[i].stackCount;
                stacks++;
            }
        }

        private static void RollBackAddedFuel(CraftFuelingService fuel, int craftId, List<(FuelTankRecord tank, float kg)> added, float kg)
        {
            if (!(kg > 1e-4f)) return;
            float left = kg;
            for (int i = 0; i < added.Count && left > 1e-4f; i++)
            {
                (FuelTankRecord tank, float kg) entry = added[i];
                float take = Math.Min(entry.kg, left);
                if (take <= 1e-4f) continue;
                FuelingResult res = fuel.DrainFuel(craftId, entry.tank.stageId, entry.tank.partId, take);
                if (res.success && res.removedKg > 0f) left -= res.removedKg;
                else Log.Error("[NFexp·简易台装料] 回滚失败（tank=" + entry.tank.partId + "，kg=" + take.ToString("0.#") + "）：" + res.message);
            }
            if (left > 1e-3f)
                Log.Error("[NFexp·简易台装料] 回滚不足：仍有 " + left.ToString("0.###") + " kg 无法从罐内退回。");
        }

        private static void RollBackFuelToTanks(CraftFuelingService fuel, int craftId, float kg)
        {
            if (!(kg > 1e-4f)) return;
            FuelSummary? summary = fuel.GetActualFuel(craftId);
            if (summary == null) { Log.Error("[NFexp·简易台回输] 回滚时无法读取燃料账本。"); return; }
            float left = kg;
            foreach (FuelTankRecord tank in summary.tanks)
            {
                if (left <= 1e-4f) break;
                if (tank == null || tank.isPayload) continue;
                float room = Math.Max(0f, tank.capacityKg - tank.actualKg);
                if (room <= 1e-4f) continue;
                float put = Math.Min(room, left);
                FuelingResult res = fuel.AddFuel(craftId, tank.stageId, tank.partId, put, respectTarget: false);
                if (res.success && res.addedKg > 0f) left -= res.addedKg;
                else Log.Error("[NFexp·简易台回输] 回滚失败（tank=" + tank.partId + "，kg=" + put.ToString("0.#") + "）：" + res.message);
            }
            if (left > 1e-3f)
                Log.Error("[NFexp·简易台回输] 回滚不足：仍有 " + left.ToString("0.###") + " kg 无法加回罐内。");
        }

        /// <summary>
        /// 简易台直接搬入附近松散化合燃料：按整单位从地图 Chemfuel 堆搬运（不经过储罐/控制台），
        /// 每单位 100 kg 记入 PFL 逐罐燃料账本（CraftFuelingService.AddFuel）；受罐容/预算/附近供应约束。
        /// 地勤只交付手中实物。无工人的直接转移仅供开发者调试。
        /// 守恒：先加箭内、再扣地图物品；若扣减不足则回滚已加注的对应 kg（不复制、不凭空造质量）。
        /// </summary>
        public static float PumpNearbyFuel(Map? map, GroundOrderRecord order, IntVec3 padPos, float maxKg, out SimpleFuelLoadResult result, Pawn? worker = null)
        {
            result = new SimpleFuelLoadResult();
            if (worker != null ? worker.jobs.curDriver is not JobDriver_GroundCrew crew ||
                !crew.Servicing(order, GroundTask.FillPad) || worker.Map != map : !Prefs.DevMode)
            { result.reason = UI.FlightDesk.T("GroundBusy"); return 0f; }
            if (map == null || order == null) { result.reason = "缺少地图/订单，无法从附近装入化合燃料。"; return 0f; }
            if (order.craftId < 0) { result.reason = "订单还没有成品船籍（先完工）。"; return 0f; }
            if (!padPos.IsValid) { result.reason = "工位位置无效。"; return 0f; }
            CraftFuelingService? fuel = CraftFuelingService.Instance;
            if (fuel == null) { result.reason = "缺少 CraftFuelingService（游戏未加载 PFL 船籍/加注服务）。"; return 0f; }
            FuelSummary? summary = fuel.GetActualFuel(order.craftId);
            if (summary == null || summary.tanks.Count == 0) { result.reason = "尚未建立逐罐燃料账本（等待完工同步）。"; return 0f; }

            List<Thing> candidates;
            if (worker != null)
            {
                var held = worker.carryTracker.CarriedThing;
                if (held == null || held.def != ThingDefOf.Chemfuel) return 0f;
                candidates = new List<Thing> { held };
            }
            else candidates = NearbyChemfuelCandidates(map, padPos, SimpleFuelRadius);
            int nearbyBefore = 0;
            for (int i = 0; i < candidates.Count; i++) nearbyBefore += candidates[i].stackCount;
            double freeKgBefore = Math.Max(0.0, (double)summary.totalCapacityKg - summary.totalActualKg);
            NearbyFuelLoadPlan plan = NfFuelingCore.PlanNearbyLoad(nearbyBefore, freeKgBefore, maxKg);

            result.ok = true;
            result.nearbyUnitsBefore = nearbyBefore;
            result.requestedUnits = plan.requestedUnits;
            result.kgRequested = (float)plan.kgRequested;
            result.tankFreeKgBefore = (float)freeKgBefore;
            result.tankCapacityKg = summary.totalCapacityKg;
            result.capacityResidueKg = (float)plan.capacityResidueKg;

            int targetUnits = plan.movedUnits;
            int addedUnits = 0;
            var addedTanks = new List<(FuelTankRecord tank, float kg)>();
            foreach (FuelTankRecord tank in summary.tanks)
            {
                if (addedUnits >= targetUnits) break;
                if (tank == null || tank.isPayload) continue;
                double room = Math.Max(0.0, (double)tank.capacityKg - tank.actualKg);
                int roomUnits = (int)Math.Floor(room / NfFuelingCore.ChemfuelKgPerUnit + NfFuelingCore.UnitEpsilon);
                int wantUnits = Math.Min(targetUnits - addedUnits, roomUnits);
                if (wantUnits <= 0) continue;
                float wantKg = (float)(wantUnits * NfFuelingCore.ChemfuelKgPerUnit);
                FuelingResult res = fuel.AddFuel(order.craftId, tank.stageId, tank.partId, wantKg, respectTarget: false);
                if (!res.success || res.addedKg <= 0f)
                {
                    Log.Warning("[NFexp·简易台装料] AddFuel 拒绝/未接受（tank=" + tank.partId + ", take=" + wantKg.ToString("0.#") + "）：" + res.message);
                    continue;
                }
                int acceptedUnits = (int)Math.Floor(res.addedKg / NfFuelingCore.ChemfuelKgPerUnit + 1e-9);
                float acceptedKg = (float)(acceptedUnits * NfFuelingCore.ChemfuelKgPerUnit);
                float excessKg = res.addedKg - acceptedKg;
                if (excessKg > 1e-4f)
                {
                    // 只记整单位：AddFuel 多接受的零头回滚回罐内（保持 1 单位=100kg 的整数搬运口径）。
                    FuelingResult rollback = fuel.DrainFuel(order.craftId, tank.stageId, tank.partId, excessKg);
                    if (!rollback.success || rollback.removedKg < excessKg - 1e-3f)
                        Log.Error("[NFexp·简易台装料] 非整单位零头回滚失败（应退 " + excessKg.ToString("0.###") + " kg）：" + rollback.message);
                }
                if (acceptedUnits <= 0) continue;
                addedTanks.Add((tank, acceptedKg));
                addedUnits += acceptedUnits;
            }

            int unitsToConsume = addedUnits;
            int consumedUnits = 0;
            Faction? player = Faction.OfPlayer;
            for (int i = 0; i < candidates.Count && unitsToConsume > 0; i++)
            {
                Thing t = candidates[i];
                if (worker != null ? worker.carryTracker.CarriedThing != t : !IsListableNearbyChemfuel(t, player)) continue;
                int take = Math.Min(t.stackCount, unitsToConsume);
                if (take <= 0) continue;
                Thing part = t.SplitOff(take);
                if (part == null) { Log.Error("[NFexp·简易台装料] SplitOff 失败，停止扣减地图物品。"); break; }
                part.Destroy(DestroyMode.Vanish);
                consumedUnits += take;
                unitsToConsume -= take;
            }
            if (consumedUnits < addedUnits)
            {
                int rollbackUnits = addedUnits - consumedUnits;
                float rollbackKg = rollbackUnits * (float)NfFuelingCore.ChemfuelKgPerUnit;
                Log.Error("[NFexp·简易台装料] 地图物品扣减不足：已加注 " + addedUnits + " 单位但只扣到 " + consumedUnits + " 单位，回滚 " + rollbackKg.ToString("0.#") + " kg。");
                RollBackAddedFuel(fuel, order.craftId, addedTanks, rollbackKg);
                addedUnits = consumedUnits;
            }

            FuelSummary? after = fuel.GetActualFuel(order.craftId);
            int afterUnits;
            int afterStacks;
            CountNearbyChemfuel(map, padPos, SimpleFuelRadius, out afterUnits, out afterStacks);
            result.unitsMoved = addedUnits;
            result.kgAdded = (float)(addedUnits * NfFuelingCore.ChemfuelKgPerUnit);
            result.shortfallUnits = Math.Max(0, plan.requestedUnits - addedUnits);
            result.shortfallKg = (float)(result.shortfallUnits * NfFuelingCore.ChemfuelKgPerUnit);
            result.tankActualKgAfter = after != null ? after.totalActualKg : summary.totalActualKg;
            result.tankCapacityKg = after != null ? after.totalCapacityKg : summary.totalCapacityKg;
            result.tankFreeKgAfter = Math.Max(0f, result.tankCapacityKg - result.tankActualKgAfter);
            result.nearbyUnitsAfter = afterUnits;
            result.nearbyStacksAfter = afterStacks;
            result.nearbyKgAfter = (float)(afterUnits * NfFuelingCore.ChemfuelKgPerUnit);
            if (plan.movedUnits > 0 && addedUnits == 0)
            {
                // 附近有料但 PFL AddFuel 一个整单位都没接受：明确失败并保留缺口数，不假装“附近没有”。
                result.ok = false;
                result.reason = "罐内加注被 PFL 拒绝/未接受（AddFuel 未接受任何整单位）；还缺 " + result.shortfallUnits + " 单位（"
                    + result.shortfallKg.ToString("0.#") + " kg）。详见日志。";
            }
            return result.kgAdded;
        }

        /// <summary>
        /// 简易台回输到工位附近地面：只按整单位放回 Chemfuel 物品（1 单位=100 kg），零头留罐内；
        /// 请求 150kg 只回 1 单位，罐内 &lt;100kg 回 0；不经过储罐。落地失败或扣料不足时回滚未回部分，守恒。
        /// </summary>
        public static float DrainToNearby(Map? map, GroundOrderRecord order, IntVec3 padPos, float kg, out SimpleFuelReturnResult result, Pawn? worker = null)
        {
            result = new SimpleFuelReturnResult();
            if (worker != null ? worker.jobs.curDriver is not JobDriver_GroundCrew crew ||
                !crew.Servicing(order, GroundTask.DrainPad) || worker.Map != map : !Prefs.DevMode)
            { result.reason = UI.FlightDesk.T("GroundBusy"); return 0f; }
            if (map == null || order == null) { result.reason = "缺少地图/订单，无法回输到附近。"; return 0f; }
            if (order.craftId < 0) { result.reason = "订单还没有成品船籍（先完工）。"; return 0f; }
            if (!padPos.IsValid) { result.reason = "工位位置无效。"; return 0f; }
            CraftFuelingService? fuel = CraftFuelingService.Instance;
            if (fuel == null) { result.reason = "缺少 CraftFuelingService（游戏未加载 PFL 船籍/加注服务）。"; return 0f; }
            FuelSummary? summary = fuel.GetActualFuel(order.craftId);
            if (summary == null || summary.tanks.Count == 0) { result.reason = "尚未建立逐罐燃料账本（等待完工同步）。"; return 0f; }

            float actualBefore = summary.totalActualKg;
            int requestedUnits = NfFuelingCore.ReturnableWholeUnits(actualBefore, kg);
            result.ok = true;
            result.requestedUnits = requestedUnits;
            result.kgRequested = (float)(requestedUnits * NfFuelingCore.ChemfuelKgPerUnit);
            result.tankActualKgBefore = actualBefore;
            result.tankCapacityKg = summary.totalCapacityKg;

            int placedUnits = 0;
            int stacksPlaced = 0;
            if (requestedUnits > 0)
            {
                float targetKg = (float)(requestedUnits * NfFuelingCore.ChemfuelKgPerUnit);
                float remainingKg = targetKg;
                foreach (FuelTankRecord tank in summary.tanks)
                {
                    if (remainingKg <= 1e-4f) break;
                    if (tank == null || tank.isPayload) continue;
                    float available = Math.Max(0f, tank.actualKg);
                    if (available <= 1e-4f) continue;
                    float take = Math.Min(available, remainingKg);
                    FuelingResult res = fuel.DrainFuel(order.craftId, tank.stageId, tank.partId, take);
                    if (!res.success || res.removedKg <= 0f)
                    {
                        Log.Warning("[NFexp·简易台回输] DrainFuel 拒绝/未移除（tank=" + tank.partId + ", take=" + take.ToString("0.#") + "）：" + res.message);
                        continue;
                    }
                    remainingKg -= res.removedKg;
                }
                float removedKg = targetKg - remainingKg;
                int removedUnits = (int)Math.Floor((removedKg + NfFuelingCore.UnitEpsilon) / NfFuelingCore.ChemfuelKgPerUnit);
                float wholeRemovedKg = (float)(removedUnits * NfFuelingCore.ChemfuelKgPerUnit);
                float excessKg = removedKg - wholeRemovedKg;
                if (excessKg > 1e-4f)
                {
                    // 只回整单位：把多抽出的零头加回罐内（零头留罐，不四舍五入成物品）。
                    RollBackFuelToTanks(fuel, order.craftId, excessKg);
                }
                if (removedUnits > 0)
                {
                    int stackLimit = Math.Max(1, ThingDefOf.Chemfuel.stackLimit);
                    int remainingUnits = removedUnits;
                    while (remainingUnits > 0)
                    {
                        int chunk = Math.Min(remainingUnits, stackLimit);
                        Thing stack = ThingMaker.MakeThing(ThingDefOf.Chemfuel);
                        stack.stackCount = chunk;
                        // Near placement may partly merge into an existing stack and still return false.
                        int deposited = 0;
                        bool complete = GenPlace.TryPlaceThing(stack, worker?.Position ?? padPos, map,
                            ThingPlaceMode.Near, placedAction: (_, count) => { deposited += count; stacksPlaced++; });
                        int credited = complete ? chunk : Math.Clamp(deposited, 0, chunk);
                        placedUnits += credited;
                        remainingUnits -= credited;
                        if (!complete)
                        {
                            if (!stack.Destroyed) stack.Destroy(DestroyMode.Vanish);
                            Log.Error("[NFexp·简易台回输] 无法把化合燃料放到工位附近（剩余 " + remainingUnits + " 单位）；未落地部分回滚到罐内。");
                            RollBackFuelToTanks(fuel, order.craftId, remainingUnits * (float)NfFuelingCore.ChemfuelKgPerUnit);
                            break;
                        }
                    }
                }
            }

            FuelSummary? after = fuel.GetActualFuel(order.craftId);
            int afterUnits;
            int afterStacks;
            CountNearbyChemfuel(map, padPos, SimpleFuelRadius, out afterUnits, out afterStacks);
            result.unitsReturned = placedUnits;
            result.kgReturned = (float)(placedUnits * NfFuelingCore.ChemfuelKgPerUnit);
            result.shortfallUnits = Math.Max(0, requestedUnits - placedUnits);
            result.shortfallKg = (float)(result.shortfallUnits * NfFuelingCore.ChemfuelKgPerUnit);
            result.stacksPlaced = stacksPlaced;
            result.tankActualKgAfter = after != null ? after.totalActualKg : actualBefore;
            result.residualKg = result.tankActualKgAfter;
            result.tankCapacityKg = after != null ? after.totalCapacityKg : summary.totalCapacityKg;
            result.nearbyUnitsAfter = afterUnits;
            result.nearbyKgAfter = (float)(afterUnits * NfFuelingCore.ChemfuelKgPerUnit);
            return result.kgReturned;
        }

        /// <summary>简易台燃料状态（附近库存/罐内/缺口/自动装料开关）；供 UI 显示剩余库存与缺口。</summary>
        public static SimpleFuelStatus BuildSimpleFuelStatus(Map? map, GroundOrderRecord order, IntVec3 padPos)
        {
            var s = new SimpleFuelStatus();
            if (map == null || order == null || !padPos.IsValid) { s.reason = "缺少地图/订单/工位位置。"; return s; }
            s.ok = true;
            s.isSimplePad = true;
            s.autoFuel = order.autoFuel;
            FuelSummary? summary = FuelSummaryOf(order);
            if (summary == null)
            {
                s.ok = false;
                s.reason = "尚未建立逐罐燃料账本（等待完工同步）。";
            }
            else
            {
                s.tankActualKg = summary.totalActualKg;
                s.tankCapacityKg = summary.totalCapacityKg;
            }
            CountNearbyChemfuel(map, padPos, SimpleFuelRadius, out int units, out int stacks);
            s.nearbyUnits = units;
            s.nearbyStacks = stacks;
            s.nearbyKg = (float)(units * NfFuelingCore.ChemfuelKgPerUnit);
            s.tankFreeKg = Math.Max(0f, s.tankCapacityKg - s.tankActualKg);
            NearbyFuelLoadPlan plan = NfFuelingCore.PlanNearbyLoad(units, s.tankFreeKg, double.PositiveInfinity);
            s.wholeUnitsToFill = plan.requestedUnits;
            s.missingUnits = plan.shortfallUnits;
            s.missingKg = (float)plan.kgShortfall;
            s.capacityResidueKg = (float)plan.capacityResidueKg;
            return s;
        }
    }
}
