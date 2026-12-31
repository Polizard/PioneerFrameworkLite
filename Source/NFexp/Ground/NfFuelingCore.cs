using System;
using System.Collections.Generic;

namespace NFexp.Ground
{
    /// <summary>工位加注来源路由：轨道工位走储罐；简易台直接搬入附近化合燃料（R2 不依赖 R3 储罐）。</summary>
    public enum FuelSourceRoute
    {
        Stores = 0,
        NearbyItems = 1
    }

    /// <summary>简易台一次“从附近搬入化合燃料”的纯核计划（整单位；不四舍五入、不超额）。</summary>
    public sealed class NearbyFuelLoadPlan
    {
        /// <summary>附近松散化合燃料单位数（整数物品堆叠单位；1 单位 = 100 kg）。</summary>
        public int nearbyUnits;
        /// <summary>本次请求装入的整单位数 = min(罐内容量可容纳整单位, 预算可容纳整单位)。</summary>
        public int requestedUnits;
        /// <summary>实际可装入的整单位数 = min(requestedUnits, nearbyUnits)。</summary>
        public int movedUnits;
        /// <summary>请求了但因附近供应不足装不进去的整单位数（不足时明确报缺）。</summary>
        public int shortfallUnits;
        /// <summary>罐内容量中不足 1 整单位（<100 kg）的零头空间；整单位搬运永远填不满，如实单列。</summary>
        public double capacityResidueKg;
        public double freeTankKgBefore;

        public double kgMoved => movedUnits * NfFuelingCore.ChemfuelKgPerUnit;
        public double kgRequested => requestedUnits * NfFuelingCore.ChemfuelKgPerUnit;
        public double kgShortfall => shortfallUnits * NfFuelingCore.ChemfuelKgPerUnit;
    }

    /// <summary>一次从储罐取料的分配（稳定顺序：先近后远，同距按稳定 ID；由调用方按该顺序排列）。</summary>
    public sealed class FuelAllocation
    {
        public int storeIndex;
        public float kg;
    }

    /// <summary>地面质量/推重比/Δv 预览（交接稿 §2.2：1 单位化合燃料 = 100 kg 推进剂）。</summary>
    public sealed class RocketMassEstimate
    {
        public double dryMassKg;
        public double payloadMassKg;
        public double fuelMassKg;
        public double totalMassKg;
        public double thrustN;
        public double surfaceGravity;
        public double twr;
        public double exhaustVelocity;
        public double idealDeltaV;
    }

    /// <summary>
    /// NFexp 地面加注/质量纯核（无 Verse/Unity，便于托管测试）：
    /// · 质量守恒：地面储罐 + 箭内燃料之和只在「搬运/加注/回输」时转移；
    /// · 分配按稳定顺序：逐罐取料，受单罐余量/库容约束，缺料等待，不四舍五入；
    /// · 1 单位化合燃料 = 100 kg 推进剂（唯一换算出处）。
    /// </summary>
    public static class NfFuelingCore
    {
        public const double ChemfuelKgPerUnit = 100.0;
        public const double Epsilon = 1e-4;
        public const double UnitEpsilon = 1e-6;
        public const string ChemicalPropellantDefName = "PF_Propellant_Chemical";
        /// <summary>简易台从工位附近直接搬入/放回化合燃料的半径（格，边界含等号）。</summary>
        public const float SimpleFuelRadius = 30f;

        public static double UnitsToKg(double units) => units * ChemfuelKgPerUnit;
        public static double KgToUnits(double kg) => kg / ChemfuelKgPerUnit;

        public static double ClampFuelKg(double kg, double capacityKg)
        {
            if (double.IsNaN(kg) || double.IsInfinity(kg)) return 0.0;
            if (capacityKg <= 0.0) return 0.0;
            if (kg < 0.0) return 0.0;
            return kg > capacityKg ? capacityKg : kg;
        }

        public static double TotalMassKg(double dryMassKg, double payloadMassKg, double fuelMassKg)
            => Math.Max(0.0, dryMassKg) + Math.Max(0.0, payloadMassKg) + Math.Max(0.0, fuelMassKg);

        public static double Twr(double thrustN, double totalMassKg, double surfaceGravity)
        {
            if (totalMassKg <= 0.0 || surfaceGravity <= 0.0) return 0.0;
            return thrustN / (totalMassKg * surfaceGravity);
        }

        public static double IdealDeltaV(double exhaustVelocity, double wetMassKg, double dryPlusPayloadMassKg)
        {
            if (exhaustVelocity <= 0.0 || wetMassKg <= 0.0 || dryPlusPayloadMassKg <= 0.0 || dryPlusPayloadMassKg >= wetMassKg) return 0.0;
            return exhaustVelocity * Math.Log(wetMassKg / dryPlusPayloadMassKg);
        }

        public static RocketMassEstimate Estimate(double dryMassKg, double payloadMassKg, double fuelMassKg,
            double thrustN, double exhaustVelocity, double surfaceGravity)
        {
            double total = TotalMassKg(dryMassKg, payloadMassKg, fuelMassKg);
            return new RocketMassEstimate
            {
                dryMassKg = dryMassKg, payloadMassKg = payloadMassKg, fuelMassKg = fuelMassKg,
                totalMassKg = total, thrustN = thrustN, surfaceGravity = surfaceGravity,
                twr = Twr(thrustN, total, surfaceGravity), exhaustVelocity = exhaustVelocity,
                idealDeltaV = IdealDeltaV(exhaustVelocity, total, dryMassKg + payloadMassKg)
            };
        }

        /// <summary>
        /// 为一次取料（箭内剩余容量 requestKg）按稳定顺序从各储罐分配；返回每罐取多少 kg。
        /// 单罐受 availableKg 与 roomKg 双重约束；总量不超过 requestKg；不补零、不四舍五入。
        /// </summary>
        public static List<FuelAllocation> AllocateFromStores(IReadOnlyList<float> availableKg, IReadOnlyList<float> roomKg, float requestKg)
        {
            var result = new List<FuelAllocation>();
            if (availableKg == null || requestKg <= 0f) return result;
            double remaining = requestKg;
            for (int i = 0; i < availableKg.Count && remaining > Epsilon; i++)
            {
                if (roomKg != null && i < roomKg.Count && roomKg[i] <= 0f) continue;
                double avail = Math.Max(0.0, availableKg[i]);
                if (avail <= Epsilon) continue;
                double take = Math.Min(remaining, avail);
                if (roomKg != null && i < roomKg.Count) take = Math.Min(take, Math.Max(0.0, roomKg[i]));
                if (take <= Epsilon) continue;
                result.Add(new FuelAllocation { storeIndex = i, kg = (float)take });
                remaining -= take;
            }
            return result;
        }

        /// <summary>回输：按稳定顺序把 kg 分配回储罐剩余库容；返回每罐可接收量。</summary>
        public static List<FuelAllocation> AllocateToStores(IReadOnlyList<float> freeKg, float kg)
        {
            var result = new List<FuelAllocation>();
            if (freeKg == null || kg <= 0f) return result;
            double remaining = kg;
            for (int i = 0; i < freeKg.Count && remaining > Epsilon; i++)
            {
                double room = Math.Max(0.0, freeKg[i]);
                if (room <= Epsilon) continue;
                double put = Math.Min(remaining, room);
                result.Add(new FuelAllocation { storeIndex = i, kg = (float)put });
                remaining -= put;
            }
            return result;
        }

        public static double Sum(IReadOnlyList<FuelAllocation>? list)
        {
            double total = 0.0;
            if (list != null) for (int i = 0; i < list.Count; i++) total += list[i].kg;
            return total;
        }

        // ── 简易台直接加注/回输（R2 不依赖 R3 储罐；1 单位 = 100 kg，整单位搬运）──────

        /// <summary>路由：简易台→附近松散物品；轨道工位→原储罐链路（由调用方按此分支，Simple 绝不触碰 StoresForPad）。</summary>
        public static FuelSourceRoute RouteForPad(bool isSimple)
            => isSimple ? FuelSourceRoute.NearbyItems : FuelSourceRoute.Stores;

        /// <summary>
        /// 某部件是否可作化学推进剂罐登记逐罐账本：
        /// 判据只看“容量 &gt; 0 且 propellantDefName == PF_Propellant_Chemical”，不看 category ——
        /// 单件整合“探空试验段”（category=thruster，tank 走 presets）同样须建立逐罐燃料账本。
        /// </summary>
        public static bool IsChemicalTankPart(string? propellantDefName, float tankCapacityKg)
            => tankCapacityKg > 0f && string.Equals(propellantDefName, ChemicalPropellantDefName, StringComparison.Ordinal);

        /// <summary>
        /// 简易台“整单位搬入”计划：
        /// · 只搬整单位（1 单位=100kg，不切分 100kg 以下的零头）；
        /// · 罐内容量取整到不超过空闲 kg 的最大整单位数（free=150 ⇒ 1 单位=100kg，余 50kg 记 capacityResidueKg）；
        /// · 预算 maxKg 同样向下取整到整单位（autoFuel 速率预算可能不足 1 单位 ⇒ 0 单位）；
        /// · 请求 = min(容量整单位, 预算整单位)；实际 = min(请求, 附近单位)；差额 = shortfallUnits（明确报缺）。
        /// </summary>
        public static NearbyFuelLoadPlan PlanNearbyLoad(int nearbyUnits, double freeTankKg, double maxKg)
        {
            var plan = new NearbyFuelLoadPlan
            {
                nearbyUnits = Math.Max(0, nearbyUnits),
                freeTankKgBefore = double.IsNaN(freeTankKg) ? 0.0 : Math.Max(0.0, freeTankKg)
            };
            int freeUnits = 0;
            if (plan.freeTankKgBefore > 0.0)
            {
                double raw = Math.Floor(plan.freeTankKgBefore / ChemfuelKgPerUnit + UnitEpsilon);
                freeUnits = raw >= int.MaxValue ? int.MaxValue : (int)Math.Max(0.0, raw);
            }
            int budgetUnits;
            if (double.IsPositiveInfinity(maxKg)) budgetUnits = int.MaxValue;
            else if (double.IsNaN(maxKg) || maxKg <= 0.0) budgetUnits = 0;
            else
            {
                double raw = Math.Floor(maxKg / ChemfuelKgPerUnit + UnitEpsilon);
                budgetUnits = raw >= int.MaxValue ? int.MaxValue : (int)Math.Max(0.0, raw);
            }
            plan.requestedUnits = Math.Min(freeUnits, budgetUnits);
            plan.movedUnits = Math.Min(plan.requestedUnits, plan.nearbyUnits);
            plan.shortfallUnits = Math.Max(0, plan.requestedUnits - plan.movedUnits);
            plan.capacityResidueKg = Math.Max(0.0, plan.freeTankKgBefore - freeUnits * ChemfuelKgPerUnit);
            return plan;
        }

        public static int LoadableWholeUnits(int nearbyUnits, double freeTankKg, double maxKg)
            => PlanNearbyLoad(nearbyUnits, freeTankKg, maxKg).movedUnits;

        /// <summary>
        /// 简易台“整单位放回地面”的整单位数：floor(min(罐内实存, 请求)/100)；
        /// 零头留在罐内（150kg 请求回输 ⇒ 1 单位=100kg，余 50kg 留罐；不足 100kg ⇒ 0，绝不向上取整）。
        /// </summary>
        public static int ReturnableWholeUnits(double tankActualKg, double requestKg)
        {
            if (double.IsNaN(tankActualKg) || tankActualKg <= 0.0) return 0;
            double limitKg = tankActualKg;
            if (!double.IsPositiveInfinity(requestKg))
            {
                if (double.IsNaN(requestKg) || requestKg <= 0.0) return 0;
                limitKg = Math.Min(limitKg, requestKg);
            }
            if (limitKg + UnitEpsilon < ChemfuelKgPerUnit) return 0;
            double units = Math.Floor((limitKg + UnitEpsilon) / ChemfuelKgPerUnit);
            return units >= int.MaxValue ? int.MaxValue : (int)Math.Max(0.0, units);
        }

        // ── 探空/弹道纯预算估算（Earth: R=5e6 m, GM=2e14；大气顶 100 km）──────

        /// <summary>从地表静止“真空、无损失”到达目标半径所需最小速度增量：√(2μ(1/R − 1/r))。</summary>
        public static double VacuumDeltaVToReachRadius(double mu, double startRadiusMeters, double targetRadiusMeters)
        {
            if (double.IsNaN(mu) || double.IsInfinity(mu) || mu <= 0.0) return 0.0;
            if (double.IsNaN(startRadiusMeters) || startRadiusMeters <= 0.0) return 0.0;
            if (double.IsNaN(targetRadiusMeters) || targetRadiusMeters <= startRadiusMeters) return 0.0;
            return Math.Sqrt(2.0 * mu * (1.0 / startRadiusMeters - 1.0 / targetRadiusMeters));
        }

        /// <summary>
        /// 给定地表速度（已扣损失预算）的真空弹道顶点高度（m）；速度 ≥ 逃逸速度返回 +∞。
        /// 用途：把“理想 Δv − 重力损失 − 阻力预算”换算为可到达高度/余量（纯预算，不含真实气动积分）。
        /// </summary>
        public static double VacuumApogeeAltitude(double mu, double startRadiusMeters, double speedAtSurfaceMps)
        {
            if (double.IsNaN(mu) || double.IsNaN(startRadiusMeters) || mu <= 0.0 || startRadiusMeters <= 0.0) return 0.0;
            if (double.IsNaN(speedAtSurfaceMps) || speedAtSurfaceMps <= 0.0) return 0.0;
            double inv = 1.0 / startRadiusMeters - speedAtSurfaceMps * speedAtSurfaceMps / (2.0 * mu);
            if (inv <= 0.0) return double.PositiveInfinity;
            return Math.Max(0.0, 1.0 / inv - startRadiusMeters);
        }
    }
}
