using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>无图载人容纳的结果代码（失败必须可读；不伪报成功）。</summary>
    public static class CrewContainmentCodes
    {
        public const string Ok = "ok";
        public const string InvalidRequest = "invalid-request";
        public const string CraftMissing = "craft-missing";
        public const string CraftNotOperational = "craft-not-operational";
        public const string HasMap = "craft-has-map";
        public const string NoCrewCapacity = "no-crew-capacity";
        public const string Full = "full";
        public const string Empty = "empty";
        public const string CargoNotAllowed = "cargo-not-allowed";
        public const string CargoFull = "cargo-full";
        public const string NoCargoCapacity = "no-cargo-capacity";
        public const string CargoMassUnknown = "cargo-mass-unknown";
        public const string InvalidThing = "invalid-thing";
        public const string NotFound = "not-found";
        public const string WorldError = "world-error";
        public const string Partial = "partial";
    }

    /// <summary>
    /// 载人形态与登舰路径（与 CrewedCraftRules 对齐）：
    /// · 无 Map 且 crewCapacity &gt; 0 ⇒ 运输舱式容纳；
    /// · 有独立 Map ⇒ 船坞/本地 Map 登舰（RequiresIndependentMapBoarding），本服务拒绝无图容纳；
    /// · 无乘员容量 ⇒ 不适用。
    /// </summary>
    public enum CrewBoardingPath
    {
        None = 0,
        /// <summary>无图载人艇/核心舱载荷：沿用原版运输舱式 ThingOwner 容纳。</summary>
        MaplessContainment = 1,
        /// <summary>有独立 Map 的载人飞船：必须走船坞/本地 Map 登舰，不由本服务容纳。</summary>
        IndependentMapBoarding = 2
    }

    /// <summary>一次容量/登舰/卸载判定的结果（容量、已有乘员、本次增减、可读原因）。</summary>
    public sealed class CrewContainmentDecision
    {
        public bool allowed;
        public string code = CrewContainmentCodes.Ok;
        public string message = "";
        public int capacity;
        public int occupantCount;
        public int incomingCount;
        public float cargoCapacityKg;
        public float cargoUsedKg;
        public float cargoIncomingKg;

        public static CrewContainmentDecision Allow(int capacity = 0, int occupantCount = 0, int incomingCount = 0, string message = "",
            float cargoCapacityKg = 0f, float cargoUsedKg = 0f, float cargoIncomingKg = 0f)
            => new() { allowed = true, code = CrewContainmentCodes.Ok, capacity = capacity, occupantCount = occupantCount, incomingCount = incomingCount, message = message ?? "",
                cargoCapacityKg = cargoCapacityKg, cargoUsedKg = cargoUsedKg, cargoIncomingKg = cargoIncomingKg };

        public static CrewContainmentDecision Reject(string code, string message, int capacity = 0, int occupantCount = 0, int incomingCount = 0,
            float cargoCapacityKg = 0f, float cargoUsedKg = 0f, float cargoIncomingKg = 0f)
            => new() { allowed = false, code = string.IsNullOrEmpty(code) ? CrewContainmentCodes.InvalidRequest : code, message = message ?? "", capacity = capacity, occupantCount = occupantCount, incomingCount = incomingCount,
                cargoCapacityKg = cargoCapacityKg, cargoUsedKg = cargoUsedKg, cargoIncomingKg = cargoIncomingKg };
    }

    /// <summary>
    /// 无图载人容纳纯规则（阶段二 §2 载人）：容量来自真实乘员容量（Part/模块记录），
    /// 保留真实 Pawn/Thing 由运行时 CraftCrewContainmentService 用 ThingOwner 承载；本类只做判定与描述。
    /// 与原版 CompTransporter 的对应：都使用 ThingOwner 装载真实 Pawn/物品、随宿主存读档；
    /// 限制：不提供原版发射/落地流程，不复制乘员清单，不在有图飞船上替代本地 Map 登舰。
    /// </summary>
    public static class CrewContainmentRules
    {
        public const float CapacityEpsilon = 1e-3f;
        public const float CargoEpsilon = 1e-3f;

        /// <summary>把乘员容量换算成整数座位数（向下取整；≤0 或 NaN ⇒ 0）。</summary>
        public static int CapacityOf(float crewCapacity)
        {
            if (float.IsNaN(crewCapacity) || float.IsInfinity(crewCapacity) || crewCapacity <= CapacityEpsilon) return 0;
            return (int)Math.Floor(crewCapacity + CapacityEpsilon);
        }

        public static CrewBoardingPath BoardingPath(bool hasMap, float crewCapacity)
        {
            CraftCrewMode mode = CrewedCraftRules.Classify(hasMap, crewCapacity);
            return mode switch
            {
                CraftCrewMode.MaplessCrewed => CrewBoardingPath.MaplessContainment,
                CraftCrewMode.MapCrewed => CrewBoardingPath.IndependentMapBoarding,
                _ => CrewBoardingPath.None
            };
        }

        public static string DescribeBoardingPath(bool hasMap, float crewCapacity)
            => BoardingPath(hasMap, crewCapacity) switch
            {
                CrewBoardingPath.MaplessContainment => "无图载人：沿用运输舱式容纳（真实 Pawn/Thing 装入 ThingOwner）。",
                CrewBoardingPath.IndependentMapBoarding => "有独立地图的载人飞船：登舰/装卸走船坞或本地 Map 流程，不使用无图容纳。",
                _ => "未声明乘员容量：不适用无图载人容纳。"
            };

        /// <summary>载具本身是否可用无图容纳；拒绝时给出具体原因（有图/无容量/容量不足 1）。</summary>
        public static CrewContainmentDecision EvaluateCraft(bool hasMap, float crewCapacity)
        {
            if (hasMap)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.HasMap,
                    "该航天器已有独立地图：乘员登舰/装卸走船坞或本地 Map 逻辑（CrewedCraftRules.RequiresIndependentMapBoarding），不使用无图运输舱式容纳。",
                    CapacityOf(crewCapacity));
            if (!CrewedCraftRules.HasCrewCapacity(crewCapacity))
                return CrewContainmentDecision.Reject(CrewContainmentCodes.NoCrewCapacity,
                    "未声明乘员容量：无图容纳只适用于无 Map 载人艇/核心舱载荷。");
            int cap = CapacityOf(crewCapacity);
            if (cap <= 0)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.NoCrewCapacity, $"乘员容量不足 1 人（当前 {crewCapacity:0.##}）。");
            return CrewContainmentDecision.Allow(cap, 0, 0, $"可容纳：容量 {cap} 人。");
        }

        /// <summary>
        /// 追加容纳判定：真实 Pawn 占用乘员容量；非 Pawn 物品作为货物需 allowCargo=true。
        /// occupantPawns = 当前已容纳的 Pawn 数；incomingPawns = 本次加入的 Pawn 数。
        /// </summary>
        public static CrewContainmentDecision CanAdd(bool hasMap, float crewCapacity, int occupantPawns, int incomingPawns,
            bool incomingCargo, bool allowCargo = true)
        {
            CrewContainmentDecision craft = EvaluateCraft(hasMap, crewCapacity);
            if (!craft.allowed) return craft;
            if (incomingPawns < 0 || occupantPawns < 0)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.InvalidThing, "乘员数量无效。", craft.capacity, Math.Max(0, occupantPawns), incomingPawns);
            if (incomingCargo && !allowCargo)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoNotAllowed, "该无图容纳舱未允许装载物品/货物。", craft.capacity, occupantPawns, 0);
            if (incomingPawns == 0 && !incomingCargo)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.InvalidThing, "没有可容纳的内容。", craft.capacity, occupantPawns, 0);
            int total = occupantPawns + incomingPawns;
            if (total > craft.capacity)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.Full,
                    $"乘员容量不足：已容纳 {occupantPawns} / {craft.capacity}，本次再容纳 {incomingPawns} 人会超限。", craft.capacity, occupantPawns, incomingPawns);
            return CrewContainmentDecision.Allow(craft.capacity, occupantPawns, incomingPawns,
                incomingPawns > 0 ? $"可容纳：{occupantPawns} + {incomingPawns} / {craft.capacity} 人。" : $"可装载物品（乘员 {occupantPawns} / {craft.capacity}）。");
        }

        /// <summary>移除/卸载判定：容器里必须确实有该对象；占用清单不凭空变化。</summary>
        public static CrewContainmentDecision CanRemove(bool hasMap, float crewCapacity, int occupantTotal, int removingCount)
        {
            CrewContainmentDecision craft = EvaluateCraft(hasMap, crewCapacity);
            if (!craft.allowed) return craft;
            if (removingCount <= 0)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.InvalidThing, "要移除的数量必须大于 0。", craft.capacity, occupantTotal, 0);
            if (occupantTotal <= 0)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.Empty, "容纳舱是空的，没有可卸载的对象。", craft.capacity, 0, 0);
            if (removingCount > occupantTotal)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.NotFound, $"要移除 {removingCount} 个对象，但容器里只有 {occupantTotal} 个。", craft.capacity, occupantTotal, 0);
            return CrewContainmentDecision.Allow(craft.capacity, occupantTotal, removingCount, $"可移除 {removingCount} / {occupantTotal} 个对象。");
        }

        /// <summary>
        /// 货舱载货形态判定（T4）：无独立地图且声明了正的 kg 货舱容量即可装货；零席位货船不需要也不虚构座位。
        /// 有独立地图的飞船仍走本地 Map 装卸，本服务拒绝。
        /// </summary>
        public static CrewContainmentDecision EvaluateCargoCraft(bool hasMap, float cargoCapacityKg)
        {
            bool validCapacity = !float.IsNaN(cargoCapacityKg) && !float.IsInfinity(cargoCapacityKg) && cargoCapacityKg > CargoEpsilon;
            float capacity = validCapacity ? cargoCapacityKg : 0f;
            if (hasMap)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.HasMap,
                    "该航天器已有独立地图：货物装卸走本地 Map 流程，不使用无图货舱容纳。", cargoCapacityKg: capacity);
            if (!validCapacity)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.NoCargoCapacity,
                    $"未声明货舱容量（当前 {cargoCapacityKg:0.##} kg）：无图货舱按 kg 容量装货，不能凭空给容量。", cargoCapacityKg: 0f);
            return CrewContainmentDecision.Allow(cargoCapacityKg: capacity, message: $"货舱可用：容量 {capacity:0.#} kg。");
        }

        /// <summary>
        /// 装货判定（按 kg 货舱容量）：真实货物质量之和不得超过容量；已超载时禁止任何新增（incoming 0 也拒绝），
        /// 但安全卸出不受此约束（见 <see cref="CanUnload"/>）。allowCargo=false 仍拒绝装货。
        /// </summary>
        public static CrewContainmentDecision CanAddCargo(bool hasMap, float cargoCapacityKg, float usedCargoKg, float incomingCargoKg, bool allowCargo = true)
        {
            CrewContainmentDecision craft = EvaluateCargoCraft(hasMap, cargoCapacityKg);
            float capacity = craft.cargoCapacityKg;
            if (!craft.allowed) return craft;
            if (float.IsNaN(usedCargoKg) || float.IsInfinity(usedCargoKg) || usedCargoKg < 0f
                || float.IsNaN(incomingCargoKg) || float.IsInfinity(incomingCargoKg) || incomingCargoKg < 0f)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoMassUnknown, "货物质量无效（必须为有限的非负数）。",
                    cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg, cargoIncomingKg: incomingCargoKg);
            if (!allowCargo)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoNotAllowed, "该无图容纳舱未允许装载物品/货物。",
                    cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg, cargoIncomingKg: incomingCargoKg);
            if (usedCargoKg > capacity + CargoEpsilon)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoFull,
                    $"货舱已超载：已用 {usedCargoKg:0.#} / {capacity:0.#} kg，不能继续装货（仍可安全卸出）。",
                    cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg, cargoIncomingKg: incomingCargoKg);
            if (usedCargoKg + incomingCargoKg > capacity + CargoEpsilon)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoFull,
                    $"货舱容量不足：已用 {usedCargoKg:0.#} / {capacity:0.#} kg，本次再装 {incomingCargoKg:0.#} kg 会超限。",
                    cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg, cargoIncomingKg: incomingCargoKg);
            return CrewContainmentDecision.Allow(cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg, cargoIncomingKg: incomingCargoKg,
                message: $"可装货：{usedCargoKg:0.#} + {incomingCargoKg:0.#} / {capacity:0.#} kg。");
        }

        /// <summary>货舱是否还有余量（不指定具体物品；供状态/UI 的 canLoadCargo 使用）。</summary>
        public static CrewContainmentDecision CanLoadCargo(bool hasMap, float cargoCapacityKg, float usedCargoKg, bool allowCargo = true)
        {
            CrewContainmentDecision craft = EvaluateCargoCraft(hasMap, cargoCapacityKg);
            float capacity = craft.cargoCapacityKg;
            if (!craft.allowed) return craft;
            if (float.IsNaN(usedCargoKg) || float.IsInfinity(usedCargoKg) || usedCargoKg < 0f)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoMassUnknown, "已用货舱质量无效。", cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg);
            if (!allowCargo)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoNotAllowed, "该无图容纳舱未允许装载物品/货物。", cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg);
            if (usedCargoKg > capacity + CargoEpsilon)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoFull, $"货舱已超载：已用 {usedCargoKg:0.#} / {capacity:0.#} kg。", cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg);
            if (usedCargoKg >= capacity - CargoEpsilon)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.CargoFull, $"货舱已满载：已用 {usedCargoKg:0.#} / {capacity:0.#} kg。", cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg);
            return CrewContainmentDecision.Allow(cargoCapacityKg: capacity, cargoUsedKg: usedCargoKg, message: $"货舱尚有余量：{usedCargoKg:0.#} / {capacity:0.#} kg。");
        }

        /// <summary>
        /// 安全卸出判定：只要求容器里确实有对象；不要求乘员容量/货舱余量（过载、座位/货舱损坏、零席位仍可卸出）。
        /// 原 <see cref="CanRemove"/> 的载人语义保持不变。
        /// </summary>
        public static CrewContainmentDecision CanUnload(bool hasMap, int occupantTotal, int removingCount)
        {
            if (hasMap)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.HasMap,
                    "该航天器已有独立地图：乘员/货物走本地 Map 流程，不使用无图容纳。", occupantCount: occupantTotal);
            if (removingCount <= 0)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.InvalidThing, "要卸出的数量必须大于 0。", occupantCount: occupantTotal);
            if (occupantTotal <= 0)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.Empty, "容纳舱是空的，没有可卸出的对象。");
            if (removingCount > occupantTotal)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.NotFound, $"要卸出 {removingCount} 个对象，但容器里只有 {occupantTotal} 个。", occupantCount: occupantTotal);
            return CrewContainmentDecision.Allow(0, occupantTotal, removingCount, $"可安全卸出 {removingCount} / {occupantTotal} 个对象（不要求剩余容量）。");
        }

        /// <summary>
        /// 与任务/登舰的关系：只有无图载人载具才能把“已容纳乘员”作为出发时可用的真实乘员；
        /// 有图飞船的乘员来自本地 Map（船坞/步行登舰），任务绑定不读取无图容器；
        /// 本框架不复制乘员清单，任务/登舰只引用真实容器里的 Pawn。这里给出可读判定。
        /// </summary>
        public static CrewContainmentDecision EvaluateMissionBoarding(bool hasMap, float crewCapacity, int containedPawns)
        {
            CrewBoardingPath path = BoardingPath(hasMap, crewCapacity);
            if (path == CrewBoardingPath.MaplessContainment)
            {
                int cap = CapacityOf(crewCapacity);
                if (containedPawns < 0 || containedPawns > cap)
                    return CrewContainmentDecision.Reject(CrewContainmentCodes.InvalidThing, $"已容纳乘员数 {containedPawns} 超出容量 {cap}。", cap, containedPawns, 0);
                return CrewContainmentDecision.Allow(cap, containedPawns, 0,
                    $"任务可绑定该无图载人艇：出发时实际在舱乘员 {containedPawns} / {cap} 人（容器内真实 Pawn，不复制清单）。");
            }
            if (path == CrewBoardingPath.IndependentMapBoarding)
                return CrewContainmentDecision.Reject(CrewContainmentCodes.HasMap,
                    "有独立地图的载人飞船：任务/登舰按本地 Map 实际位置处理，不读取无图容纳。", CapacityOf(crewCapacity), containedPawns, 0);
            return CrewContainmentDecision.Reject(CrewContainmentCodes.NoCrewCapacity, "未声明乘员容量，任务不能按无图载人艇绑定乘员。", 0, containedPawns, 0);
        }
    }

    /// <summary>无图容纳状态快照（只读；由运行时服务读取真实 ThingOwner 后填充，供 UI/任务/调试查看）。</summary>
    public sealed class CrewContainmentStatus
    {
        public int craftId = -1;
        public bool craftExists;
        public bool hasMap;
        public float crewCapacity;
        public int capacity;
        public int occupantPawns;
        public int occupantThings;
        public int cargoStacks;
        public float cargoCapacityKg;
        public float cargoUsedKg;
        public CrewBoardingPath boardingPath;
        public string boundMissionId = "";
        public bool canBoardCrew;
        public bool canLoadCargo;
        public bool canBoard;
        public bool canUnload;
        public string cargoMassNote = "";
        public string summary = "";
    }
}
