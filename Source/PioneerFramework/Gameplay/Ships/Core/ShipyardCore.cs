using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    public readonly struct ShipyardCell : IEquatable<ShipyardCell>
    {
        public readonly int x;
        public readonly int z;

        public ShipyardCell(int x, int z) { this.x = x; this.z = z; }
        public bool Equals(ShipyardCell other) => x == other.x && z == other.z;
        public override bool Equals(object? obj) => obj is ShipyardCell other && Equals(other);
        public override int GetHashCode() => (x * 397) ^ z;
        public override string ToString() => $"({x},{z})";
    }

    /// <summary>玩家规划的船坞施工范围（只限制新船甲板可用格；不改写已有归属）。</summary>
    public sealed class ShipyardRegion
    {
        public int minX;
        public int minZ;
        public int width;
        public int height;

        /// <summary>true = 矩形范围；false = cells 显式列表。</summary>
        public bool rectangular = true;
        public List<ShipyardCell> cells = new();

        public bool IsEmpty => rectangular ? width <= 0 || height <= 0 : cells.Count == 0;

        public bool Contains(int x, int z)
        {
            if (rectangular)
                return x >= minX && z >= minZ && x < minX + width && z < minZ + height;
            for (int i = 0; i < cells.Count; i++)
                if (cells[i].x == x && cells[i].z == z) return true;
            return false;
        }

        public bool Contains(ShipyardCell cell) => Contains(cell.x, cell.z);

        public List<ShipyardCell> EnumerateCells()
        {
            var result = new List<ShipyardCell>();
            if (rectangular)
            {
                for (int z = minZ; z < minZ + height; z++)
                    for (int x = minX; x < minX + width; x++)
                        result.Add(new ShipyardCell(x, z));
            }
            else result.AddRange(cells);
            return result;
        }

        public static ShipyardRegion FromRect(int minX, int minZ, int width, int height)
            => new() { rectangular = true, minX = minX, minZ = minZ, width = Math.Max(0, width), height = Math.Max(0, height) };

        public static ShipyardRegion FromCells(IEnumerable<ShipyardCell> cells)
        {
            var region = new ShipyardRegion { rectangular = false };
            if (cells != null) region.cells.AddRange(cells);
            return region;
        }

        public ShipyardRegion Clone() => new()
        {
            minX = minX, minZ = minZ, width = width, height = height, rectangular = rectangular,
            cells = new List<ShipyardCell>(cells)
        };
    }

    [Flags]
    public enum ShipyardCapabilities
    {
        None = 0,
        /// <summary>允许在施工范围内开工铺设/归属新船甲板。</summary>
        HullBuild = 1 << 0,
        /// <summary>具备把外部 Part 安装到目标三维位置的能力。</summary>
        InstallPart = 1 << 1,
        /// <summary>具备向工地交付/扣用施工物资的能力。</summary>
        MaterialDelivery = 1 << 2,
        /// <summary>重件吊装（由子模组决定具体吨位限制）。</summary>
        HeavyLift = 1 << 3,
        /// <summary>可无人/自动化施工（自动化程度由 facility.automation 给出）。</summary>
        Automation = 1 << 4,
        /// <summary>允许停靠/离坞操作。</summary>
        Dock = 1 << 5
    }

    public enum ShipyardFacilityKind
    {
        Core = 0,
        Module = 1,
        Prefab = 2,
        Access = 3
    }

    /// <summary>船坞设施/模块能力数据。位置为地图世界坐标（米/格，1 格 = 1 米），可超出地图边界。</summary>
    public sealed class ShipyardFacilityData
    {
        public string facilityId = "";
        public string label = "";
        public string definitionId = "";
        public ShipyardFacilityKind kind = ShipyardFacilityKind.Module;
        public ShipyardCapabilities capabilities = ShipyardCapabilities.None;

        /// <summary>设备工作中心（地图世界坐标，米）。</summary>
        public Vector3 position;

        /// <summary>施工范围半径（米）；≤0 表示该设施不能施工定位。</summary>
        public float workRange = 12f;

        /// <summary>每秒推进工时。</summary>
        public float workPerSecond = 1f;

        /// <summary>自动化程度（0 = 必须人工/人工辅助，1 = 全自动）；由子模组解释。</summary>
        public float automation;

        public bool isOperational = true;
        public string disabledReason = "";

        /// <summary>人员操作位置（可与安装目标不同）；未设置时取设施中心。</summary>
        public Vector3 operatorPosition;
        public bool hasOperatorPosition;

        /// <summary>物资交付位置（可与安装目标不同）；未设置时取设施中心。</summary>
        public Vector3 deliveryPosition;
        public bool hasDeliveryPosition;

        public bool Has(ShipyardCapabilities cap) => isOperational && (capabilities & cap) == cap;

        public Vector3 EffectiveOperatorPosition => hasOperatorPosition ? operatorPosition : position;
        public Vector3 EffectiveDeliveryPosition => hasDeliveryPosition ? deliveryPosition : position;
    }

    /// <summary>一个船坞实例的纯数据布局：施工范围 + 模块能力 + 开工/暂停状态。</summary>
    public sealed class ShipyardLayoutData
    {
        public int shipyardId = -1;
        public string label = "";
        public bool isPrefab;
        public ShipyardRegion region = new();
        public List<ShipyardFacilityData> facilities = new();
        public bool isStarted;
        public bool isPaused;
        public int craftId = -1;

        public ShipyardCapabilities Capabilities
        {
            get
            {
                ShipyardCapabilities caps = ShipyardCapabilities.None;
                for (int i = 0; i < facilities.Count; i++)
                    if (facilities[i] != null && facilities[i].isOperational) caps |= facilities[i].capabilities;
                return caps;
            }
        }

        public bool HasCapability(ShipyardCapabilities cap)
        {
            for (int i = 0; i < facilities.Count; i++)
                if (facilities[i] != null && facilities[i].Has(cap)) return true;
            return false;
        }

        public ShipyardFacilityData? FindFacility(string facilityId)
        {
            for (int i = 0; i < facilities.Count; i++)
                if (facilities[i] != null && facilities[i].facilityId == facilityId) return facilities[i];
            return null;
        }
    }

    public enum ShipyardItemKind { Part = 0, DeckCell = 1, SubAssembly = 2 }

    public enum ShipyardItemStatus
    {
        Pending = 0,
        Blocked = 1,
        Ready = 2,
        InProgress = 3,
        Completed = 4,
        Cancelled = 5
    }

    public enum ShipyardFailureCode
    {
        None = 0,
        NotStarted,
        Paused,
        RegionEmpty,
        CellOutsideRegion,
        NoHullBuildCapability,
        MissingInstallCapability,
        EquipmentDisabled,
        EquipmentOutOfRange,
        MissingMaterialDelivery,
        MissingPrerequisite,
        MissingMaterial,
        UnknownPart,
        MissingPartDef,
        Collision,
        FoldedBlocked,
        DeployedBlocked,
        CollisionWithHull,
        InvalidDesign,
        FacilityChanged,
        Cancelled,
        Completed,
        NoOrder
    }

    public sealed class ShipyardFailure
    {
        public ShipyardFailureCode code;
        public string itemId = "";
        public string facilityId = "";
        public string partId = "";
        public string interfaceId = "";
        public Vector3 worldPosition;
        public string message = "";
        public bool soft; // 缺料等可等待解除的原因；false = 硬阻塞（范围/能力/碰撞/前置）
    }

    public sealed class ShipyardMaterialRequirement
    {
        public string thingDefName = "";
        public int required;
        public int charged;
        public int delivered;

        public int Remaining => Math.Max(0, required - charged);
        public bool IsSatisfied => charged >= required;
    }

    public sealed class ShipyardWorkItem
    {
        public string itemId = "";
        public ShipyardItemKind kind = ShipyardItemKind.Part;
        public string label = "";
        public string partInstanceId = "";
        public string parentPartId = "";
        public string parentInterfaceId = "";
        public int cellX;
        public int cellZ;

        /// <summary>安装目标（船体/设计世界坐标 + 船坞世界原点）。</summary>
        public Vector3 targetPosition;

        /// <summary>人员操作位置与物资交付位置（工地自动沿用；与安装位置可以不同）。</summary>
        public Vector3 operatorPosition;
        public Vector3 deliveryPosition;
        public bool hasOperatorPosition;
        public bool hasDeliveryPosition;

        public List<ShipyardMaterialRequirement> materials = new();
        public float workRequired;
        public float workDone;
        public List<string> prerequisites = new();
        public ShipyardItemStatus status = ShipyardItemStatus.Pending;

        public ShipyardFailure? lastFailure;
        public string blockedByItemId = "";
        public string blockedByFacilityId = "";
        public bool materialsCharged;
        public bool workStarted;

        public float Progress01 => workRequired > 1e-4f ? Math.Clamp(workDone / workRequired, 0f, 1f) : 1f;
        public bool IsComplete => status == ShipyardItemStatus.Completed;
        public bool IsTerminal => status == ShipyardItemStatus.Completed || status == ShipyardItemStatus.Cancelled;
    }

    public enum ShipyardOrderStatus
    {
        Draft = 0,
        WaitingForMaterials = 1,
        InProgress = 2,
        Paused = 3,
        Blocked = 4,
        Completed = 5,
        Cancelled = 6
    }

    /// <summary>
    /// 单个船坞同时只服务一艘在建船（交接稿 §2.3）。订单状态、材料扣用、暂停/继续/取消均幂等；
    /// 退款规则未定，因此取消只结算一次并留账，默认不自动退款（由子模组策略扩展）。
    /// </summary>
    public sealed class ShipyardOrder
    {
        public string orderId = "";
        public int shipyardId = -1;
        public string designId = "";
        public string craftName = "";
        public int craftId = -1;
        public int designRevision;
        public ShipyardOrderStatus status = ShipyardOrderStatus.Draft;
        public bool started;
        public bool paused;
        public int revision;

        /// <summary>取消结算只允许发生一次（防重复退款/重复清账）。</summary>
        public bool cancelSettled;
        public string cancelReason = "";

        public List<ShipyardWorkItem> items = new();
        public List<ShipyardFailure> failures = new();

        public bool IsTerminal => status == ShipyardOrderStatus.Completed || status == ShipyardOrderStatus.Cancelled;
        public float TotalWork
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < items.Count; i++) sum += items[i].workRequired;
                return sum;
            }
        }
        public float DoneWork
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < items.Count; i++) sum += items[i].workDone;
                return sum;
            }
        }
        public float Progress01 => TotalWork > 1e-4f ? Math.Clamp(DoneWork / TotalWork, 0f, 1f) : 0f;

        public ShipyardWorkItem? FindItem(string itemId)
        {
            for (int i = 0; i < items.Count; i++)
                if (items[i].itemId == itemId) return items[i];
            return null;
        }

        public IEnumerable<ShipyardFailure> HardFailures
        {
            get
            {
                for (int i = 0; i < failures.Count; i++)
                    if (!failures[i].soft) yield return failures[i];
            }
        }

        public IEnumerable<ShipyardFailure> SoftFailures
        {
            get
            {
                for (int i = 0; i < failures.Count; i++)
                    if (failures[i].soft) yield return failures[i];
            }
        }

        /// <summary>提交订单（幂等）：区域/能力/碰撞/前置失败 ⇒ Blocked；缺料 ⇒ WaitingForMaterials；否则 InProgress。</summary>
        public bool TryStart(out string reason)
        {
            reason = "";
            if (IsTerminal) { reason = status == ShipyardOrderStatus.Completed ? "订单已完成。" : "订单已取消。"; return false; }
            if (started) return true;
            started = true;
            paused = false;
            revision++;
            RefreshStatus();
            if (status == ShipyardOrderStatus.Blocked)
            {
                ShipyardFailure? first = FirstHardFailure;
                reason = first?.message ?? "订单存在阻塞项。";
                return false;
            }
            return true;
        }

        public ShipyardFailure? FirstHardFailure
        {
            get
            {
                for (int i = 0; i < failures.Count; i++) if (!failures[i].soft) return failures[i];
                return null;
            }
        }

        public bool Pause()
        {
            if (IsTerminal || !started || paused) return false;
            paused = true;
            revision++;
            status = ShipyardOrderStatus.Paused;
            return true;
        }

        public bool Resume()
        {
            if (IsTerminal || !started || !paused) return false;
            paused = false;
            revision++;
            RefreshStatus();
            return status != ShipyardOrderStatus.Paused;
        }

        /// <summary>取消订单：状态迁移与 cancelSettled 只发生一次；不自动退款。</summary>
        public bool Cancel(string reason)
        {
            if (status == ShipyardOrderStatus.Cancelled) return false;
            if (status == ShipyardOrderStatus.Completed) return false;
            status = ShipyardOrderStatus.Cancelled;
            paused = false;
            cancelReason = reason ?? "";
            cancelSettled = true;
            revision++;
            for (int i = 0; i < items.Count; i++)
                if (items[i].status != ShipyardItemStatus.Completed)
                    items[i].status = ShipyardItemStatus.Cancelled;
            return true;
        }

        /// <summary>
        /// 扣用材料（幂等）：每行只扣 required - charged 的缺口；consume 返回实际扣到的数量。
        /// 重复调用不会重复扣已 charged 的部分。
        /// </summary>
        public bool TryChargeMaterials(Func<string, int, int> consume, out string reason)
        {
            reason = "";
            if (IsTerminal) { reason = "订单已结束，不能再扣料。"; return false; }
            if (consume == null) { reason = "缺少物资扣用接口。"; return false; }
            for (int i = 0; i < items.Count; i++)
            {
                ShipyardWorkItem item = items[i];
                if (item.status == ShipyardItemStatus.Cancelled) continue;
                for (int m = 0; m < item.materials.Count; m++)
                {
                    ShipyardMaterialRequirement row = item.materials[m];
                    int need = row.Remaining;
                    if (need <= 0) continue;
                    int taken = Math.Max(0, Math.Min(need, consume(row.thingDefName, need)));
                    row.charged += taken;
                    row.delivered += taken;
                }
                bool all = true;
                for (int m = 0; m < item.materials.Count; m++)
                    if (!item.materials[m].IsSatisfied) { all = false; break; }
                item.materialsCharged = all;
                RefreshBlockers();
                if (all && item.status == ShipyardItemStatus.Pending) item.status = ShipyardItemStatus.Ready;
            }
            RefreshStatus();
            bool complete = AllMaterialsCharged();
            if (!complete) reason = "材料尚未齐备。";
            return complete;
        }

        public bool AllMaterialsCharged()
        {
            for (int i = 0; i < items.Count; i++)
            {
                ShipyardWorkItem item = items[i];
                if (item.status == ShipyardItemStatus.Cancelled) continue;
                for (int m = 0; m < item.materials.Count; m++)
                    if (!item.materials[m].IsSatisfied) return false;
            }
            return true;
        }

        /// <summary>推进某件工时；前置未完成/未扣料/暂停/阻塞时拒绝。返回本次是否完成订单。</summary>
        public bool AdvanceWork(string itemId, float work, Func<string, ShipyardFacilityData?>? facilityLookup = null)
        {
            if (IsTerminal || !started || paused) return false;
            ShipyardWorkItem? item = FindItem(itemId);
            if (item == null || item.IsTerminal) return false;
            if (!item.materialsCharged) return false;
            if (work <= 0f || float.IsNaN(work)) return false;
            if (item.lastFailure != null && !item.lastFailure.soft) return false;
            for (int p = 0; p < item.prerequisites.Count; p++)
            {
                ShipyardWorkItem? pre = FindItem(item.prerequisites[p]);
                if (pre != null && pre.status != ShipyardItemStatus.Completed) return false;
            }
            item.workStarted = true;
            item.workDone = Math.Min(item.workRequired, item.workDone + work);
            if (item.workDone >= item.workRequired - 1e-5f)
            {
                item.workDone = item.workRequired;
                item.status = ShipyardItemStatus.Completed;
            }
            else item.status = ShipyardItemStatus.InProgress;
            RefreshBlockers();
            RefreshStatus();
            return true;
        }

        /// <summary>根据当前前置完成情况刷新各件的 blockedByItemId，并把可开工的 Pending 件提升为 Ready。</summary>
        private void RefreshBlockers()
        {
            for (int i = 0; i < items.Count; i++)
            {
                ShipyardWorkItem item = items[i];
                if (item.IsTerminal) continue;
                item.blockedByItemId = "";
                for (int p = 0; p < item.prerequisites.Count; p++)
                {
                    ShipyardWorkItem? pre = FindItem(item.prerequisites[p]);
                    if (pre != null && pre.status != ShipyardItemStatus.Completed) { item.blockedByItemId = pre.itemId; break; }
                }
                if (item.blockedByItemId.Length > 0) { item.status = ShipyardItemStatus.Blocked; continue; }
                if (item.lastFailure != null && !item.lastFailure.soft) { item.status = ShipyardItemStatus.Blocked; continue; }
                if (!item.materialsCharged) { item.status = ShipyardItemStatus.Pending; continue; }
                if (item.workStarted && item.workDone > 0f) item.status = ShipyardItemStatus.InProgress;
                else item.status = ShipyardItemStatus.Ready;
            }
        }

        /// <summary>按当前 item 状态、阻塞项与材料情况刷新订单状态（不改已完成/取消）。</summary>
        public void RefreshStatus()
        {
            if (status == ShipyardOrderStatus.Cancelled || status == ShipyardOrderStatus.Completed) return;
            if (!started) { status = ShipyardOrderStatus.Draft; return; }
            if (paused) { status = ShipyardOrderStatus.Paused; return; }
            bool allDone = true;
            for (int i = 0; i < items.Count; i++)
            {
                ShipyardWorkItem item = items[i];
                if (item.status == ShipyardItemStatus.Cancelled) continue;
                if (item.status != ShipyardItemStatus.Completed) { allDone = false; break; }
            }
            if (allDone)
            {
                status = ShipyardOrderStatus.Completed;
                return;
            }
            bool hard = false;
            for (int i = 0; i < failures.Count; i++)
                if (!failures[i].soft) { hard = true; break; }
            if (hard) { status = ShipyardOrderStatus.Blocked; return; }
            if (!AllMaterialsCharged()) { status = ShipyardOrderStatus.WaitingForMaterials; return; }
            status = ShipyardOrderStatus.InProgress;
        }
    }

    public sealed class ShipyardPlan
    {
        public ShipyardRegion region = new();
        public List<ShipyardWorkItem> items = new();
        public List<ShipyardFailure> failures = new();

        public bool HasHardFailure
        {
            get
            {
                for (int i = 0; i < failures.Count; i++) if (!failures[i].soft) return true;
                return false;
            }
        }
    }

    /// <summary>
    /// 船坞规划/能力评估纯核。三项判断分开定位：
    /// ① 甲板格是否在船体建造区域；② 设备施工范围是否覆盖三维安装位置；③ 安装/展开占用是否碰撞。
    /// 外部件可以越出甲板区域甚至地图边界，但目标位置仍需落在某台可工作设备范围内。
    /// </summary>
    public static class ShipyardPlanner
    {
        public const float DefaultPartWork = 40f;
        public const float DefaultDeckCellWork = 20f;

        public static ShipyardPlan Plan(CraftDesign design, ShipyardLayoutData layout, Vector3 craftOrigin,
            IEnumerable<ShipyardCell>? deckCells, CraftPartShapeLookup? lookup)
        {
            var plan = new ShipyardPlan();
            if (layout == null)
            {
                plan.failures.Add(new ShipyardFailure { code = ShipyardFailureCode.RegionEmpty, message = "船坞布局为空。" });
                return plan;
            }
            plan.region = layout.region ?? new ShipyardRegion();
            var cells = new List<ShipyardCell>();
            if (deckCells != null) cells.AddRange(deckCells);

            if (design == null) return plan;
            var built = new Dictionary<string, ShipyardWorkItem>(StringComparer.Ordinal);
            foreach (PartPlacement placement in design.ActiveParts)
            {
                if (lookup == null || !lookup(placement.defName, out CraftPartShape shape))
                {
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.MissingPartDef,
                        partId = placement.instanceId,
                        message = $"未收录的零件定义：{placement.defName}"
                    });
                    continue;
                }
                if (!ShipGeometry.TryResolveWorldRaw(design, placement, lookup, out PartWorldTransform world))
                {
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.MissingPrerequisite,
                        partId = placement.instanceId,
                        message = $"父链缺失，无法确定 {placement.defName} 的安装位置。"
                    });
                    continue;
                }
                var item = new ShipyardWorkItem
                {
                    itemId = "part:" + placement.instanceId,
                    kind = ShipyardItemKind.Part,
                    label = placement.defName,
                    partInstanceId = placement.instanceId,
                    parentPartId = placement.parentPartId,
                    parentInterfaceId = placement.parentInterfaceId,
                    targetPosition = craftOrigin + world.position,
                    workRequired = WorkFor(shape),
                    status = ShipyardItemStatus.Pending
                };
                BuildMaterialRows(shape, item);
                plan.items.Add(item);
                built[placement.instanceId] = item;
            }
            foreach (ShipyardWorkItem item in plan.items)
            {
                if (!string.IsNullOrEmpty(item.parentPartId) && item.parentPartId != ShipGeometry.HullPartId &&
                    item.parentPartId != (design.hull?.instanceId ?? ShipGeometry.HullPartId))
                {
                    ShipyardWorkItem? parentItem;
                    if (built.TryGetValue(item.parentPartId, out parentItem) && parentItem != null)
                        item.prerequisites.Add(parentItem.itemId);
                }
            }

            Evaluate(design, layout, plan, lookup, built, isRefresh: false, cells);
            foreach (ShipyardWorkItem item in plan.items)
            {
                if (item.status == ShipyardItemStatus.Completed || item.status == ShipyardItemStatus.Cancelled) continue;
                item.status = item.blockedByItemId.Length > 0 || HasHardFailureFor(plan, item.itemId)
                    ? ShipyardItemStatus.Blocked : ShipyardItemStatus.Pending;
            }
            return plan;
        }

        /// <summary>设备/能力/碰撞/前置变化后刷新现有计划；保留工作进度与已扣材料。</summary>
        public static void Refresh(CraftDesign design, ShipyardLayoutData layout, ShipyardOrder order,
            Vector3 craftOrigin, CraftPartShapeLookup? lookup)
        {
            if (order == null) return;
            var byId = new Dictionary<string, ShipyardWorkItem>(StringComparer.Ordinal);
            for (int i = 0; i < order.items.Count; i++) byId[order.items[i].partInstanceId] = order.items[i];
            var plan = new ShipyardPlan();
            plan.items.AddRange(order.items);
            if (layout != null)
            {
                plan.region = layout.region ?? new ShipyardRegion();
            }
            Evaluate(design, layout ?? new ShipyardLayoutData(), plan, lookup, byId, isRefresh: true, null);
            order.failures.Clear();
            order.failures.AddRange(plan.failures);
            for (int i = 0; i < order.items.Count; i++)
            {
                ShipyardWorkItem item = order.items[i];
                if (item.status == ShipyardItemStatus.Completed || item.status == ShipyardItemStatus.Cancelled) continue;
                ShipyardFailure? failure = FirstHardFailureFor(plan, item.itemId);
                item.lastFailure = failure;
                if (failure != null) item.status = ShipyardItemStatus.Blocked;
                else if (item.blockedByItemId.Length > 0) item.status = ShipyardItemStatus.Blocked;
                else if (!item.materialsCharged) item.status = ShipyardItemStatus.Pending;
                else if (item.workStarted && item.workDone > 0f) item.status = ShipyardItemStatus.InProgress;
                else item.status = ShipyardItemStatus.Ready;
            }
            order.RefreshStatus();
        }

        /// <summary>把一次规划结果封装成可提交/暂停/取消的订单（不自动开始）。</summary>
        public static ShipyardOrder CreateOrder(ShipyardPlan plan, string orderId, int shipyardId,
            int craftId, string designId, string craftName, int designRevision)
        {
            var order = new ShipyardOrder
            {
                orderId = orderId ?? "",
                shipyardId = shipyardId,
                craftId = craftId,
                designId = designId ?? "",
                craftName = craftName ?? "",
                designRevision = designRevision,
                status = ShipyardOrderStatus.Draft
            };
            if (plan != null)
            {
                order.items.AddRange(plan.items);
                order.failures.AddRange(plan.failures);
                foreach (ShipyardWorkItem item in order.items)
                {
                    if (item.status == ShipyardItemStatus.Completed || item.status == ShipyardItemStatus.Cancelled) continue;
                    ShipyardFailure? hard = FirstHardFailureFor(plan, item.itemId);
                    item.lastFailure = hard;
                    item.blockedByItemId = "";
                    for (int p = 0; p < item.prerequisites.Count; p++)
                    {
                        if (item.prerequisites[p] == item.itemId) continue;
                        ShipyardWorkItem? pre = order.FindItem(item.prerequisites[p]);
                        if (pre != null && pre.status != ShipyardItemStatus.Completed)
                        { item.blockedByItemId = pre.itemId; break; }
                    }
                    item.status = hard != null || item.blockedByItemId.Length > 0
                        ? ShipyardItemStatus.Blocked : ShipyardItemStatus.Pending;
                }
            }
            return order;
        }

        private static bool HasHardFailureFor(ShipyardPlan plan, string itemId)
            => FirstHardFailureFor(plan, itemId) != null;

        private static ShipyardFailure? FirstHardFailureFor(ShipyardPlan plan, string itemId)
        {
            for (int i = 0; i < plan.failures.Count; i++)
                if (plan.failures[i].itemId == itemId && !plan.failures[i].soft) return plan.failures[i];
            return null;
        }

        private static void Evaluate(CraftDesign design, ShipyardLayoutData layout, ShipyardPlan plan,
            CraftPartShapeLookup? lookup, Dictionary<string, ShipyardWorkItem> built, bool isRefresh,
            List<ShipyardCell>? deckCells)
        {
            if (layout.region == null || layout.region.IsEmpty)
                plan.failures.Add(new ShipyardFailure { code = ShipyardFailureCode.RegionEmpty, message = "船体建造区域为空：请先规划船坞施工范围。" });
            if (deckCells != null && deckCells.Count > 0)
            {
                if (!layout.HasCapability(ShipyardCapabilities.HullBuild))
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.NoHullBuildCapability,
                        message = "船坞没有可用的船体建造能力（HullBuild）。",
                        facilityId = FindAnyFacilityId(layout, ShipyardCapabilities.HullBuild) ?? ""
                    });
                foreach (ShipyardCell cell in deckCells)
                {
                    if (layout.region == null || layout.region.Contains(cell)) continue;
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.CellOutsideRegion,
                        itemId = $"deck:{cell.x},{cell.z}",
                        message = $"甲板格 {cell} 不在船体建造区域内。"
                    });
                }
            }

            foreach (ShipyardWorkItem item in plan.items)
            {
                if (item.status == ShipyardItemStatus.Completed || item.status == ShipyardItemStatus.Cancelled) continue;
                item.lastFailure = null;
                PartPlacement? placement = design?.FindPart(item.partInstanceId);
                if (placement == null || placement.cancelled)
                {
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.UnknownPart, itemId = item.itemId, partId = item.partInstanceId,
                        message = $"设计里找不到零件 {item.partInstanceId}。"
                    });
                    continue;
                }
                if (lookup == null || !lookup(placement.defName, out CraftPartShape shape))
                {
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.MissingPartDef, itemId = item.itemId, partId = item.partInstanceId,
                        message = $"未收录的零件定义：{placement.defName}"
                    });
                    continue;
                }

                // ③ 实际占用：先看设计内的安装/折叠/展开冲突。
                PartPlacementReport designReport = ShipGeometry.ValidatePlacement(design, placement, lookup);
                foreach (CraftValidationIssue issue in designReport.issues)
                {
                    ShipyardFailureCode code = issue.code == CraftValidationCode.DeployedClearanceBlocked ||
                                               issue.code == CraftValidationCode.DeployedCollision
                        ? ShipyardFailureCode.DeployedBlocked
                        : issue.code == CraftValidationCode.FoldedNotSupported || issue.code == CraftValidationCode.Collision
                            ? ShipyardFailureCode.Collision
                            : ShipyardFailureCode.FoldedBlocked;
                    bool deployedOnly = issue.deployedOnly;
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = code, itemId = item.itemId, partId = item.partInstanceId,
                        interfaceId = issue.interfaceId, worldPosition = issue.worldPosition,
                        message = issue.message,
                        soft = deployedOnly // 展开受阻单独反馈；折叠/安装阻塞才是硬阻塞
                    });
                }

                // ② 设备施工范围：必须存在一台运行中的 InstallPart 设备覆盖该三维目标。
                ShipyardFacilityData? facility = FindInstallFacility(layout, item.targetPosition, out bool hasAnyInstall);
                if (facility == null)
                {
                    bool anyInstall = hasAnyInstall;
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = anyInstall ? ShipyardFailureCode.EquipmentOutOfRange : ShipyardFailureCode.MissingInstallCapability,
                        itemId = item.itemId, partId = item.partInstanceId,
                        worldPosition = item.targetPosition,
                        facilityId = FindAnyFacilityId(layout, ShipyardCapabilities.InstallPart) ?? "",
                        message = anyInstall
                            ? $"设备施工范围不足：没有任何可工作设备能到达 {item.targetPosition}（零件 {placement.defName}）。"
                            : "船坞没有可用的零件安装能力（InstallPart）。"
                    });
                }
                else
                {
                    item.hasOperatorPosition = true;
                    item.operatorPosition = facility.EffectiveOperatorPosition;
                    item.hasDeliveryPosition = true;
                    item.deliveryPosition = facility.EffectiveDeliveryPosition;
                }

                // 供料能力：如果没有专用 MaterialDelivery，允许安装设备自身完成交付（子模组可覆盖）。
                if (!layout.HasCapability(ShipyardCapabilities.MaterialDelivery) &&
                    !(facility != null && facility.Has(ShipyardCapabilities.InstallPart)))
                {
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.MissingMaterialDelivery, itemId = item.itemId,
                        partId = item.partInstanceId,
                        message = "船坞没有可用的物资交付能力（MaterialDelivery）。"
                    });
                }

                // 前置件：父件未完成则该件等待（item 级阻塞，不是订单硬失败）；互不依赖的件不互相阻塞。
                item.blockedByItemId = "";
                foreach (string pre in item.prerequisites)
                {
                    ShipyardWorkItem? preItem = built.TryGetValue(FindPartIdFromItemId(pre), out ShipyardWorkItem? found)
                        ? found : null;
                    if (preItem == null || preItem.status != ShipyardItemStatus.Completed)
                    {
                        item.blockedByItemId = pre;
                        break;
                    }
                }

                // 材料：缺料可等待，是软阻塞。
                for (int m = 0; m < item.materials.Count; m++)
                {
                    ShipyardMaterialRequirement row = item.materials[m];
                    if (row.IsSatisfied) continue;
                    plan.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.MissingMaterial, itemId = item.itemId,
                        partId = item.partInstanceId,
                        message = $"缺料：{row.thingDefName} {row.delivered}/{row.required}", soft = true
                    });
                    break;
                }
            }
        }

        private static string FindPartIdFromItemId(string itemId)
            => itemId.StartsWith("part:", StringComparison.Ordinal) ? itemId.Substring(5) : itemId;

        private static string? FindAnyFacilityId(ShipyardLayoutData layout, ShipyardCapabilities cap)
        {
            for (int i = 0; i < layout.facilities.Count; i++)
                if (layout.facilities[i] != null && (layout.facilities[i].capabilities & cap) == cap)
                    return layout.facilities[i].facilityId;
            return null;
        }

        private static ShipyardFacilityData? FindInstallFacility(ShipyardLayoutData layout, Vector3 target, out bool hasAnyInstall)
        {
            hasAnyInstall = false;
            ShipyardFacilityData? best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < layout.facilities.Count; i++)
            {
                ShipyardFacilityData? f = layout.facilities[i];
                if (f == null) continue;
                if ((f.capabilities & ShipyardCapabilities.InstallPart) == 0) continue;
                hasAnyInstall = true;
                if (!f.isOperational || f.workRange <= 0f) continue;
                float distance = Vector3.Distance(f.position, target);
                if (distance <= f.workRange + 0.001f && distance < bestDistance)
                {
                    best = f;
                    bestDistance = distance;
                }
            }
            return best;
        }

        private static float WorkFor(CraftPartShape shape)
        {
            float work = DefaultPartWork + Math.Max(0f, shape.massKg) / 100f + Math.Max(0f, shape.tankCapacityKg) / 1000f;
            return Math.Clamp(work, 5f, 12000f);
        }

        private static void BuildMaterialRows(CraftPartShape shape, ShipyardWorkItem item)
        {
            if (shape.materialDefNames != null && shape.materialDefNames.Length > 0)
            {
                for (int i = 0; i < shape.materialDefNames.Length; i++)
                {
                    if (string.IsNullOrEmpty(shape.materialDefNames[i])) continue;
                    int count = shape.materialCounts != null && i < shape.materialCounts.Length ? shape.materialCounts[i] : 1;
                    if (count <= 0) continue;
                    item.materials.Add(new ShipyardMaterialRequirement { thingDefName = shape.materialDefNames[i], required = count });
                }
            }
            if (item.materials.Count == 0)
            {
                item.materials.Add(new ShipyardMaterialRequirement { thingDefName = "Steel", required = 60 });
                item.materials.Add(new ShipyardMaterialRequirement { thingDefName = "ComponentIndustrial", required = 2 });
            }
        }
    }
}
