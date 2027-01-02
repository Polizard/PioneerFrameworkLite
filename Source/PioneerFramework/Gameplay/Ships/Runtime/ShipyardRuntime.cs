using System;
using System.Collections.Generic;
using System.Numerics;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 材料扣用范围：MapWide = 全图实物堆叠；DeliveryRange = 只在船坞设施交付位半径内的实物堆叠。
    /// 两者都从地图上真实 Thing 堆叠扣除（不是抽象资源账）；扣多少由 ShipyardOrder 的 charged 字段记账，防重复。
    /// </summary>
    public enum ShipyardMaterialSource
    {
        MapWide = 0,
        DeliveryRange = 1
    }

    /// <summary>
    /// 取消结算扩展点。取消退款规则未定（交接稿 §8），框架默认不退款、只留账（订单 items 里的 charged/delivered 保留）；
    /// 子模组可在此一次性返还/回收材料。Manager 保证每张订单至多回调一次（order.cancelSettled）。
    /// 注意：调用时订单已置 Cancelled，再走 ShipyardOrder.TryChargeMaterials 会被拒绝，不会二次扣料。
    /// </summary>
    public interface IShipyardSettlementPolicy
    {
        void SettleCancelledOrder(ShipyardManager manager, ShipyardRuntime shipyard, ShipyardOrder order);
    }

    /// <summary>默认结算：什么都不做（不自动退款，材料账留在 order.items[].materials 里）。</summary>
    public sealed class NoRefundSettlementPolicy : IShipyardSettlementPolicy
    {
        public void SettleCancelledOrder(ShipyardManager manager, ShipyardRuntime shipyard, ShipyardOrder order) { }
    }

    /// <summary>
    /// 施工推进策略扩展点：怎样把设施工时变成某件 item 的每秒进度。
    /// 自动化、人员操作、机械施工、子模组施工方式都在这里替换（框架不强制殖民者寻路到工地，见 T07）。
    /// </summary>
    public interface IShipyardWorkPolicy
    {
        float GetWorkPerSecond(ShipyardRuntime shipyard, ShipyardWorkItem item, ShipyardFacilityData facility);
    }

    /// <summary>
    /// 默认施工策略：额定速率取覆盖安装目标的 InstallPart 设施 workPerSecond；
    /// 仅当设施带 Automation 能力时，把 automation(0..1) 当作额外产出倍率（0 = ×1，1 = ×2）。
    /// 这是给原型用的占位默认（框架不模拟殖民者排班/寻路），子模组应通过 IShipyardWorkPolicy 换成自己的规则。
    /// </summary>
    public sealed class StandardShipyardWorkPolicy : IShipyardWorkPolicy
    {
        public float GetWorkPerSecond(ShipyardRuntime shipyard, ShipyardWorkItem item, ShipyardFacilityData facility)
        {
            if (facility == null || !facility.isOperational || facility.workPerSecond <= 0f) return 0f;
            float rate = facility.workPerSecond;
            if (facility.Has(ShipyardCapabilities.Automation))
                rate *= 1f + Math.Clamp(facility.automation, 0f, 1f);
            return rate;
        }
    }

    /// <summary>
    /// 与 ShipyardPlanner 同口径的选机/工时纯规则：Manager 与子模组共用，避免再写一套“哪台设备能施工”。
    /// 规划器（硬失败判断）与本类（推进工时）必须选出同一台 InstallPart 设备，否则会出现“显示可施工但进度不动”。
    /// </summary>
    public static class ShipyardWorkRules
    {
        /// <summary>RimWorld 每秒 60 个游戏 tick。</summary>
        public const float TicksPerSecond = 60f;
        public const float SecondsPerTick = 1f / TicksPerSecond;
        public const float RangeEpsilon = 0.001f;

        /// <summary>
        /// 选出能施工 <paramref name="target"/> 的 InstallPart 设备：运行中、workRange &gt; 0、三维距离在范围内；
        /// 取最近者，距离相同取 facilityId 字典序较小者（与布局重建顺序无关，保证跨读档确定）。
        /// </summary>
        public static ShipyardFacilityData? FindWorkFacility(ShipyardLayoutData? layout, Vector3 target)
        {
            if (layout == null) return null;
            ShipyardFacilityData? best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < layout.facilities.Count; i++)
            {
                ShipyardFacilityData? f = layout.facilities[i];
                if (f == null || (f.capabilities & ShipyardCapabilities.InstallPart) == 0) continue;
                if (!f.isOperational || f.workRange <= 0f) continue;
                float distance = Vector3.Distance(f.position, target);
                if (distance > f.workRange + RangeEpsilon) continue;
                if (distance < bestDistance - 1e-5f ||
                    (MathF.Abs(distance - bestDistance) <= 1e-5f && best != null &&
                     string.CompareOrdinal(f.facilityId, best.facilityId) < 0))
                {
                    best = f;
                    bestDistance = distance;
                }
            }
            return best;
        }

        /// <summary>
        /// 覆盖目标但当前被停用/不可用的 InstallPart 设备（用于把核心的 EquipmentOutOfRange 细化为“设备已停用”，
        /// 让“缺设备/设备停用/超范围”三类原因能区分显示；核心 Refresh 不区分停用与超范围）。
        /// </summary>
        public static ShipyardFacilityData? FindDisabledInstallFacilityCovering(ShipyardLayoutData? layout, Vector3 target)
        {
            if (layout == null) return null;
            ShipyardFacilityData? best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < layout.facilities.Count; i++)
            {
                ShipyardFacilityData? f = layout.facilities[i];
                if (f == null || (f.capabilities & ShipyardCapabilities.InstallPart) == 0) continue;
                if (f.isOperational || f.workRange <= 0f) continue;
                float distance = Vector3.Distance(f.position, target);
                if (distance > f.workRange + RangeEpsilon) continue;
                if (distance < bestDistance - 1e-5f ||
                    (MathF.Abs(distance - bestDistance) <= 1e-5f && best != null &&
                     string.CompareOrdinal(f.facilityId, best.facilityId) < 0))
                {
                    best = f;
                    bestDistance = distance;
                }
            }
            return best;
        }

        /// <summary>水平（XZ）距离：地图格与设施都在同一平面上，高度不参与“在不在交付范围”判断。</summary>
        public static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.X - b.X;
            float dz = a.Z - b.Z;
            return MathF.Sqrt(dx * dx + dz * dz);
        }
    }

    /// <summary>
    /// 订单与当前设计的同步（纯逻辑，可单测）：
    /// · 设计里新增的件 → 追加为新 item（带材料/工时/前置）；
    /// · 设计里移除/取消且尚未完成的件 → 标记 Cancelled（保留已扣材料账，不自动退款）；
    /// · 已完成的件不动（实物已安装）。
    /// 这是“边建边设计”在订单层的落点；ShipyardPlanner.Refresh 只刷新已有 item，不会自己发现新增/删除。
    /// </summary>
    public static class ShipyardOrderSync
    {
        public static bool SyncWithDesign(CraftDesign? design, ShipyardLayoutData layout, ShipyardOrder order,
            Vector3 craftOrigin, CraftPartShapeLookup? lookup)
        {
            if (design == null || order == null || order.IsTerminal) return false;
            bool changed = false;

            // 1) 已不在设计中的未完成件 → 取消（保留材料账）。
            for (int i = 0; i < order.items.Count; i++)
            {
                ShipyardWorkItem item = order.items[i];
                if (item.kind != ShipyardItemKind.Part || item.IsTerminal) continue;
                PartPlacement? placement = design.FindPart(item.partInstanceId);
                if (placement == null || placement.cancelled)
                {
                    item.status = ShipyardItemStatus.Cancelled;
                    item.blockedByItemId = "";
                    item.lastFailure = null;
                    changed = true;
                }
            }

            // 2) 设计里新增的件 → 用 Plan 生成同样的工作项后追加；已有件保留进度与扣料。
            var known = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < order.items.Count; i++)
                if (!string.IsNullOrEmpty(order.items[i].partInstanceId)) known.Add(order.items[i].partInstanceId);
            bool hasNew = false;
            foreach (PartPlacement placement in design.ActiveParts)
                if (!known.Contains(placement.instanceId)) { hasNew = true; break; }
            if (hasNew)
            {
                ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, craftOrigin, null, lookup);
                for (int i = 0; i < plan.items.Count; i++)
                {
                    ShipyardWorkItem fresh = plan.items[i];
                    if (fresh == null || string.IsNullOrEmpty(fresh.partInstanceId)) continue;
                    if (!known.Add(fresh.partInstanceId)) continue;
                    order.items.Add(fresh);
                    changed = true;
                }
            }

            if (order.designRevision != design.revision)
            {
                order.designRevision = design.revision;
                changed = true;
            }
            if (!string.IsNullOrEmpty(design.designId) && order.designId != design.designId)
            {
                order.designId = design.designId;
                changed = true;
            }
            if (changed) order.revision++;
            return changed;
        }
    }


    /// <summary>
    /// “同一艘船继续施工”判定与后续订单计划（纯逻辑，可单测）：
    /// · 订单已 Cancelled 且仍在建同一设计 → 继续原目标船（cancel 后重新开工不应把已有甲板甩给旧船）；
    /// · 订单已 Completed 但设计里又新增了尚未装船的件（边建边设计，或先开工铺甲板再设计外部件）→ 继续原目标船补建；
    /// · 其它（设计换了 / 已完成且没有新件 = 重复开工）→ 由 Manager 新建目标船。
    /// 后续订单沿用 ShipyardPlanner.Plan 生成全部有效件，已装船的件记 Completed（不重复扣料/推进），
    /// 这样新增子件的前置仍指向订单内的已完成父件，不会被 Refresh 误判为永久阻塞。
    /// </summary>
    public static class ShipyardOrderContinuation
    {
        public static bool ShouldContinueOnSameCraft(ShipyardOrder? previous, CraftRecord? craft, string? designId, CraftDesign? design)
        {
            if (previous == null || !previous.IsTerminal || craft == null || design == null) return false;
            if (string.IsNullOrEmpty(designId)) return false;
            if (craft.state == CraftState.Destroyed) return false;
            if (craft.designId != designId || previous.designId != designId) return false;
            if (previous.status == ShipyardOrderStatus.Cancelled) return true;
            if (previous.status != ShipyardOrderStatus.Completed) return false;
            foreach (PartPlacement placement in design.ActiveParts)
                if (craft.FindInstalledPart(placement.instanceId) == null) return true;
            return false;
        }

        public static ShipyardPlan BuildFollowUpPlan(CraftDesign design, CraftRecord craft, ShipyardLayoutData layout,
            Vector3 craftOrigin, CraftPartShapeLookup? lookup)
        {
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, craftOrigin, null, lookup);
            for (int i = 0; i < plan.items.Count; i++)
            {
                ShipyardWorkItem item = plan.items[i];
                if (item.kind != ShipyardItemKind.Part || string.IsNullOrEmpty(item.partInstanceId)) continue;
                if (craft.FindInstalledPart(item.partInstanceId) == null) continue;
                item.status = ShipyardItemStatus.Completed;
                item.workDone = item.workRequired;
                item.workStarted = true;
                item.materialsCharged = true;
                for (int m = 0; m < item.materials.Count; m++)
                {
                    item.materials[m].charged = item.materials[m].required;
                    item.materials[m].delivered = item.materials[m].required;
                }
                item.lastFailure = null;
                item.blockedByItemId = "";
                item.blockedByFacilityId = "";
            }
            return plan;
        }
    }

    /// <summary>
    /// 一个船坞实例的运行时状态（持久化布局+订单，不持久化设施列表）。
    /// 设施能力/位置每次从地图上的 CompShipyardCore/CompShipyardFacility 重建，避免存档里的设施快照与实际建筑脱节
    /// （设施被拆/停用后读档即反映真实能力）。
    /// </summary>
    public sealed class ShipyardRuntime : IExposable
    {
        public int shipyardId = -1;
        public int mapId = -1;

        /// <summary>当前选择的设计（开工后与 order.designId 一致；完工/取消后可保持供“重复开工”沿用）。</summary>
        public string designId = "";
        public int designRevision;
        public int nextOrderNumber = 1;

        public ShipyardLayoutData layout = new();
        public ShipyardOrder? order;

        // ── 以下不存档，运行时由 Manager 重建 ──
        public CompShipyardCore? core;
        public readonly List<CompShipyardFacility> facilityComps = new();

        /// <summary>船坞级交付半径（取关联设施/核心 deliveryRange 的最大值）；核心没有交付位时用核心位置。</summary>
        public float deliveryRange = 12f;

        /// <summary>上次刷新时记录的待完工甲板订单数，用于 tick 时判断是否需要重新评估甲板格失败。</summary>
        public int lastPendingDeckCount = -1;

        /// <summary>核心建筑仍在场上（有地图、未被毁）。</summary>
        public bool HasLivingCore => core != null && core.parent != null && !core.parent.Destroyed && core.parent.Map != null;

        /// <summary>订单进行中（已提交且未结束，不含暂停）。</summary>
        public bool HasActiveOrder => order != null && order.started && !order.IsTerminal && !order.paused;

        /// <summary>船坞正在为一艘在建船服务（已开工、订单未结束，含暂停/阻塞）。</summary>
        public bool IsBuilding => order != null && order.started && !order.IsTerminal;

        public void PrepareAfterLoad()
        {
            layout ??= new ShipyardLayoutData();
            layout.shipyardId = shipyardId;
            layout.region ??= new ShipyardRegion();
            layout.facilities.Clear();
            facilityComps.Clear();
            if (order != null)
            {
                order.shipyardId = shipyardId;
                if (order.items == null) order.items = new List<ShipyardWorkItem>();
                if (order.failures == null) order.failures = new List<ShipyardFailure>();
            }
            lastPendingDeckCount = -1;
        }

        // 存档用临时对象（Scribe 在 Saving 时写入、LoadingVars 时读出后立即转回核心对象）。
        private ShipyardRegionSave? regionSave;
        private ShipyardOrderSave? orderSave;

        public void ExposeData()
        {
            Scribe_Values.Look(ref shipyardId, "shipyardId", -1);
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref designRevision, "designRevision", 0);
            Scribe_Values.Look(ref nextOrderNumber, "nextOrderNumber", 1);

            string label = "";
            bool isPrefab = false;
            bool isStarted = false;
            bool isPaused = false;
            int craftId = -1;
            if (Scribe.mode == LoadSaveMode.Saving && layout != null)
            {
                label = layout.label ?? "";
                isPrefab = layout.isPrefab;
                isStarted = layout.isStarted;
                isPaused = layout.isPaused;
                craftId = layout.craftId;
                regionSave = ShipyardRegionSave.From(layout.region);
                orderSave = order != null ? ShipyardOrderSave.From(order) : null;
            }
            Scribe_Values.Look(ref label, "layoutLabel", "");
            Scribe_Values.Look(ref isPrefab, "layoutIsPrefab", false);
            Scribe_Values.Look(ref isStarted, "layoutIsStarted", false);
            Scribe_Values.Look(ref isPaused, "layoutIsPaused", false);
            Scribe_Values.Look(ref craftId, "layoutCraftId", -1);
            Scribe_Deep.Look(ref regionSave, "region");
            Scribe_Deep.Look(ref orderSave, "order");

            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                layout ??= new ShipyardLayoutData();
                layout.shipyardId = shipyardId;
                layout.label = label ?? "";
                layout.isPrefab = isPrefab;
                layout.isStarted = isStarted;
                layout.isPaused = isPaused;
                layout.craftId = craftId;
                layout.region = regionSave != null ? regionSave.ToRegion() : new ShipyardRegion();
                layout.facilities.Clear();
                order = orderSave != null ? orderSave.ToOrder() : null;
                if (order != null)
                {
                    order.shipyardId = shipyardId;
                    if (order.items == null) order.items = new List<ShipyardWorkItem>();
                    if (order.failures == null) order.failures = new List<ShipyardFailure>();
                }
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  存档 DTO：ShipyardCore 的纯数据类型是 sealed 且不实现 IExposable（共享核心不依赖 Verse），
    //  故在适配层做显式字段映射；只存状态，不存可重建的设施列表与 lastFailure（读档后由 Refresh 重建）。
    // ═══════════════════════════════════════════════════════════════════════

    public sealed class ShipyardRegionSave : IExposable
    {
        public int minX;
        public int minZ;
        public int width;
        public int height;
        public bool rectangular = true;
        public List<int> cellCoords = new();

        public static ShipyardRegionSave From(ShipyardRegion? region)
        {
            var save = new ShipyardRegionSave();
            if (region == null) return save;
            save.minX = region.minX;
            save.minZ = region.minZ;
            save.width = region.width;
            save.height = region.height;
            save.rectangular = region.rectangular;
            if (!region.rectangular && region.cells != null)
            {
                for (int i = 0; i < region.cells.Count; i++)
                {
                    save.cellCoords.Add(region.cells[i].x);
                    save.cellCoords.Add(region.cells[i].z);
                }
            }
            return save;
        }

        public ShipyardRegion ToRegion()
        {
            if (rectangular) return ShipyardRegion.FromRect(minX, minZ, width, height);
            var cells = new List<ShipyardCell>();
            if (cellCoords != null)
                for (int i = 0; i + 1 < cellCoords.Count; i += 2) cells.Add(new ShipyardCell(cellCoords[i], cellCoords[i + 1]));
            return ShipyardRegion.FromCells(cells);
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref minX, "minX", 0);
            Scribe_Values.Look(ref minZ, "minZ", 0);
            Scribe_Values.Look(ref width, "width", 0);
            Scribe_Values.Look(ref height, "height", 0);
            Scribe_Values.Look(ref rectangular, "rectangular", true);
            Scribe_Collections.Look(ref cellCoords, "cellCoords", LookMode.Value);
            cellCoords ??= new List<int>();
        }
    }

    public sealed class ShipyardMaterialSave : IExposable
    {
        public string thingDefName = "";
        public int required;
        public int charged;
        public int delivered;

        public static ShipyardMaterialSave From(ShipyardMaterialRequirement row) => new()
        {
            thingDefName = row.thingDefName, required = row.required, charged = row.charged, delivered = row.delivered
        };

        public ShipyardMaterialRequirement ToRequirement() => new()
        {
            thingDefName = thingDefName, required = required, charged = charged, delivered = delivered
        };

        public void ExposeData()
        {
            Scribe_Values.Look(ref thingDefName, "thingDefName", "");
            Scribe_Values.Look(ref required, "required", 0);
            Scribe_Values.Look(ref charged, "charged", 0);
            Scribe_Values.Look(ref delivered, "delivered", 0);
        }
    }

    public sealed class ShipyardFailureSave : IExposable
    {
        public ShipyardFailureCode code;
        public string itemId = "";
        public string facilityId = "";
        public string partId = "";
        public string interfaceId = "";
        public Vector3 worldPosition;
        public string message = "";
        public bool soft;

        public static ShipyardFailureSave From(ShipyardFailure f) => new()
        {
            code = f.code, itemId = f.itemId ?? "", facilityId = f.facilityId ?? "", partId = f.partId ?? "",
            interfaceId = f.interfaceId ?? "", worldPosition = f.worldPosition, message = f.message ?? "", soft = f.soft
        };

        public ShipyardFailure ToFailure() => new()
        {
            code = code, itemId = itemId ?? "", facilityId = facilityId ?? "", partId = partId ?? "",
            interfaceId = interfaceId ?? "", worldPosition = worldPosition, message = message ?? "", soft = soft
        };

        public void ExposeData()
        {
            Scribe_Values.Look(ref code, "code", ShipyardFailureCode.None);
            Scribe_Values.Look(ref itemId, "itemId", "");
            Scribe_Values.Look(ref facilityId, "facilityId", "");
            Scribe_Values.Look(ref partId, "partId", "");
            Scribe_Values.Look(ref interfaceId, "interfaceId", "");
            ShipScribe.Vec3("worldPosition", ref worldPosition);
            Scribe_Values.Look(ref message, "message", "");
            Scribe_Values.Look(ref soft, "soft", false);
        }
    }

    public sealed class ShipyardItemSave : IExposable
    {
        public string itemId = "";
        public ShipyardItemKind kind;
        public string label = "";
        public string partInstanceId = "";
        public string parentPartId = "";
        public string parentInterfaceId = "";
        public int cellX;
        public int cellZ;
        public Vector3 targetPosition;
        public Vector3 operatorPosition;
        public Vector3 deliveryPosition;
        public bool hasOperatorPosition;
        public bool hasDeliveryPosition;
        public List<ShipyardMaterialSave> materials = new();
        public float workRequired;
        public float workDone;
        public List<string> prerequisites = new();
        public ShipyardItemStatus status;
        public ShipyardFailureSave? lastFailure;
        public string blockedByItemId = "";
        public string blockedByFacilityId = "";
        public bool materialsCharged;
        public bool workStarted;

        public static ShipyardItemSave From(ShipyardWorkItem item)
        {
            var save = new ShipyardItemSave
            {
                itemId = item.itemId ?? "", kind = item.kind, label = item.label ?? "",
                partInstanceId = item.partInstanceId ?? "", parentPartId = item.parentPartId ?? "",
                parentInterfaceId = item.parentInterfaceId ?? "", cellX = item.cellX, cellZ = item.cellZ,
                targetPosition = item.targetPosition, operatorPosition = item.operatorPosition,
                deliveryPosition = item.deliveryPosition, hasOperatorPosition = item.hasOperatorPosition,
                hasDeliveryPosition = item.hasDeliveryPosition, workRequired = item.workRequired,
                workDone = item.workDone, status = item.status,
                lastFailure = item.lastFailure != null ? ShipyardFailureSave.From(item.lastFailure) : null,
                blockedByItemId = item.blockedByItemId ?? "", blockedByFacilityId = item.blockedByFacilityId ?? "",
                materialsCharged = item.materialsCharged, workStarted = item.workStarted
            };
            if (item.materials != null)
                for (int i = 0; i < item.materials.Count; i++)
                    if (item.materials[i] != null) save.materials.Add(ShipyardMaterialSave.From(item.materials[i]));
            if (item.prerequisites != null) save.prerequisites.AddRange(item.prerequisites);
            return save;
        }

        public ShipyardWorkItem ToItem()
        {
            var item = new ShipyardWorkItem
            {
                itemId = itemId ?? "", kind = kind, label = label ?? "", partInstanceId = partInstanceId ?? "",
                parentPartId = parentPartId ?? "", parentInterfaceId = parentInterfaceId ?? "",
                cellX = cellX, cellZ = cellZ, targetPosition = targetPosition,
                operatorPosition = operatorPosition, deliveryPosition = deliveryPosition,
                hasOperatorPosition = hasOperatorPosition, hasDeliveryPosition = hasDeliveryPosition,
                workRequired = workRequired, workDone = workDone, status = status,
                blockedByItemId = blockedByItemId ?? "", blockedByFacilityId = blockedByFacilityId ?? "",
                materialsCharged = materialsCharged, workStarted = workStarted
            };
            if (materials != null)
                for (int i = 0; i < materials.Count; i++)
                    if (materials[i] != null) item.materials.Add(materials[i].ToRequirement());
            if (prerequisites != null) item.prerequisites.AddRange(prerequisites);
            item.lastFailure = lastFailure != null ? lastFailure.ToFailure() : null;
            return item;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref itemId, "itemId", "");
            Scribe_Values.Look(ref kind, "kind", ShipyardItemKind.Part);
            Scribe_Values.Look(ref label, "label", "");
            Scribe_Values.Look(ref partInstanceId, "partInstanceId", "");
            Scribe_Values.Look(ref parentPartId, "parentPartId", "");
            Scribe_Values.Look(ref parentInterfaceId, "parentInterfaceId", "");
            Scribe_Values.Look(ref cellX, "cellX", 0);
            Scribe_Values.Look(ref cellZ, "cellZ", 0);
            ShipScribe.Vec3("targetPosition", ref targetPosition);
            ShipScribe.Vec3("operatorPosition", ref operatorPosition);
            ShipScribe.Vec3("deliveryPosition", ref deliveryPosition);
            Scribe_Values.Look(ref hasOperatorPosition, "hasOperatorPosition", false);
            Scribe_Values.Look(ref hasDeliveryPosition, "hasDeliveryPosition", false);
            Scribe_Collections.Look(ref materials, "materials", LookMode.Deep);
            materials ??= new List<ShipyardMaterialSave>();
            Scribe_Values.Look(ref workRequired, "workRequired", 0f);
            Scribe_Values.Look(ref workDone, "workDone", 0f);
            Scribe_Collections.Look(ref prerequisites, "prerequisites", LookMode.Value);
            prerequisites ??= new List<string>();
            Scribe_Values.Look(ref status, "status", ShipyardItemStatus.Pending);
            Scribe_Deep.Look(ref lastFailure, "lastFailure");
            Scribe_Values.Look(ref blockedByItemId, "blockedByItemId", "");
            Scribe_Values.Look(ref blockedByFacilityId, "blockedByFacilityId", "");
            Scribe_Values.Look(ref materialsCharged, "materialsCharged", false);
            Scribe_Values.Look(ref workStarted, "workStarted", false);
        }
    }

    public sealed class ShipyardOrderSave : IExposable
    {
        public string orderId = "";
        public int shipyardId = -1;
        public string designId = "";
        public string craftName = "";
        public int craftId = -1;
        public int designRevision;
        public ShipyardOrderStatus status;
        public bool started;
        public bool paused;
        public int revision;
        public bool cancelSettled;
        public string cancelReason = "";
        public List<ShipyardItemSave> items = new();
        public List<ShipyardFailureSave> failures = new();

        public static ShipyardOrderSave From(ShipyardOrder order)
        {
            var save = new ShipyardOrderSave
            {
                orderId = order.orderId ?? "", shipyardId = order.shipyardId, designId = order.designId ?? "",
                craftName = order.craftName ?? "", craftId = order.craftId, designRevision = order.designRevision,
                status = order.status, started = order.started, paused = order.paused, revision = order.revision,
                cancelSettled = order.cancelSettled, cancelReason = order.cancelReason ?? ""
            };
            if (order.items != null)
                for (int i = 0; i < order.items.Count; i++)
                    if (order.items[i] != null) save.items.Add(ShipyardItemSave.From(order.items[i]));
            if (order.failures != null)
                for (int i = 0; i < order.failures.Count; i++)
                    if (order.failures[i] != null) save.failures.Add(ShipyardFailureSave.From(order.failures[i]));
            return save;
        }

        public ShipyardOrder ToOrder()
        {
            var order = new ShipyardOrder
            {
                orderId = orderId ?? "", shipyardId = shipyardId, designId = designId ?? "",
                craftName = craftName ?? "", craftId = craftId, designRevision = designRevision,
                status = status, started = started, paused = paused, revision = revision,
                cancelSettled = cancelSettled, cancelReason = cancelReason ?? ""
            };
            if (items != null)
                for (int i = 0; i < items.Count; i++)
                    if (items[i] != null) order.items.Add(items[i].ToItem());
            if (failures != null)
                for (int i = 0; i < failures.Count; i++)
                    if (failures[i] != null) order.failures.Add(failures[i].ToFailure());
            return order;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref orderId, "orderId", "");
            Scribe_Values.Look(ref shipyardId, "shipyardId", -1);
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref craftName, "craftName", "");
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref designRevision, "designRevision", 0);
            Scribe_Values.Look(ref status, "status", ShipyardOrderStatus.Draft);
            Scribe_Values.Look(ref started, "started", false);
            Scribe_Values.Look(ref paused, "paused", false);
            Scribe_Values.Look(ref revision, "revision", 0);
            Scribe_Values.Look(ref cancelSettled, "cancelSettled", false);
            Scribe_Values.Look(ref cancelReason, "cancelReason", "");
            Scribe_Collections.Look(ref items, "items", LookMode.Deep);
            items ??= new List<ShipyardItemSave>();
            Scribe_Collections.Look(ref failures, "failures", LookMode.Deep);
            failures ??= new List<ShipyardFailureSave>();
        }
    }
}
