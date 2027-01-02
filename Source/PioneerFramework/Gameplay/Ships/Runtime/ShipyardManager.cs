using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 船坞运行时总管理器（GameComponent，RimWorld 0 参数组件自动实例化；随存档持久化）：
    /// · 实现 IShipyardRegionLookup：只对“已开工、订单未取消、目标舰船存在且该格在施工范围内”的船坞返回目标船号；
    ///   甲板蓝图 → 待完工归属、甲板完工 → 归目标舰，全程走既有 CraftOwnershipService 钩子，本类不改写任何已有归属。
    /// · 汇总 CompShipyardCore（核心/一体式预制）与同图最近核心下的 CompShipyardFacility（模块设施）为 ShipyardLayoutData，
    ///   两类来源共用同一套能力判断与订单管理（交接稿 §2.3 / §3.2）。
    /// · 订单生命周期：从 CraftDesignStore 取当前设计 → ShipyardPlanner.Plan → CreateOrder → 提交/暂停/继续/取消（全部幂等）。
    ///   开工时通过 CraftRegistry 建目标舰船（kind Ship）并绑定 designId/shipyardId；每完成一件 Part 写入 CraftRecord.InstallPart；
    ///   全部完成 → 船状态 Ready。
    /// · 材料：默认从地图上的实物堆叠扣除（ShipyardOrder.TryChargeMaterials 只扣 Remaining，重复调用不会重复扣）；
    ///   取消默认不退款、保留材料账，子模组可接 IShipyardSettlementPolicy；施工推进策略可接 IShipyardWorkPolicy。
    /// · T07：安装目标可越出地图/施工范围，只要求某台 InstallPart 设施 workRange 覆盖三维目标；
    ///   操作位/交付位由设施单独给出并记录到 item；设施启停/增删后立即 Refresh，失败原因随能力变化。
    /// </summary>
    public sealed class ShipyardManager : GameComponent, IShipyardRegionLookup
    {
        /// <summary>显式格列表区域的上限，防止手滑/恶意输入拖垮逐格 Contains。</summary>
        public const int MaxRegionCells = 4096;
        /// <summary>公开推进接口单次最多推进的秒数（防浮点溢出；tick 驱动不受影响）。</summary>
        public const float MaxAdvanceSeconds = 3600f;
        /// <summary>材料自动补给/设计变更检测周期（tick）：0.5 秒一次，不逐 tick 扫全图堆叠。</summary>
        public const int MaintenanceIntervalTicks = 30;

        private readonly Dictionary<int, ShipyardRuntime> shipyards = new();
        private readonly List<CompShipyardCore> cores = new();
        private readonly List<CompShipyardFacility> facilities = new();
        private List<ShipyardRuntime> savedShipyards = new();
        private int nextShipyardId = 1;
        private bool dirty = true;
        private int tickCounter;

        /// <summary>全局默认施工策略（子模组可在开局前替换）；实例未单独设置时使用。</summary>
        public static IShipyardWorkPolicy DefaultWorkPolicy { get; set; } = new StandardShipyardWorkPolicy();

        /// <summary>全局默认取消结算策略（默认不退款、只留账）。</summary>
        public static IShipyardSettlementPolicy DefaultSettlementPolicy { get; set; } = new NoRefundSettlementPolicy();

        /// <summary>全局默认材料来源；实例属性在建档时取它，可按局覆盖。</summary>
        public static ShipyardMaterialSource DefaultMaterialSource { get; set; } = ShipyardMaterialSource.MapWide;

        /// <summary>本局施工推进策略；null = 用 DefaultWorkPolicy。</summary>
        public IShipyardWorkPolicy? WorkPolicy { get; set; }

        /// <summary>本局取消结算策略；null = 用 DefaultSettlementPolicy。</summary>
        public IShipyardSettlementPolicy? SettlementPolicy { get; set; }

        /// <summary>材料扣用来源：MapWide（默认，全图实物堆叠）/ DeliveryRange（设施交付位半径内实物堆叠）。不持久化，按局设置。</summary>
        public ShipyardMaterialSource MaterialSource { get; set; } = ShipyardMaterialSource.MapWide;

        public ShipyardManager(Game game)
        {
            MaterialSource = DefaultMaterialSource;
        }

        public static ShipyardManager? Instance => Current.Game?.GetComponent<ShipyardManager>();

        public static ShipyardManager Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("ShipyardManager requires Current.Game.");
            ShipyardManager? manager = game.GetComponent<ShipyardManager>();
            if (manager == null)
            {
                manager = new ShipyardManager(game);
                game.components.Add(manager);
            }
            return manager;
        }

        // ── 查询 ─────────────────────────────────────────────────────────

        public ShipyardRuntime? Get(int shipyardId)
            => shipyards.TryGetValue(shipyardId, out ShipyardRuntime? rt) ? rt : null;

        public IEnumerable<ShipyardRuntime> All => shipyards.Values;

        public int Count => shipyards.Count;

        public List<ShipyardRuntime> GetOnMap(Map? map)
        {
            var result = new List<ShipyardRuntime>();
            if (map == null) return result;
            int mapId = map.uniqueID;
            foreach (ShipyardRuntime rt in shipyards.Values)
                if (rt != null && rt.mapId == mapId) result.Add(rt);
            result.Sort((a, b) => a.shipyardId.CompareTo(b.shipyardId));
            return result;
        }

        public CompShipyardFacility? FindFacilityComp(string facilityId)
        {
            if (string.IsNullOrEmpty(facilityId)) return null;
            for (int i = 0; i < facilities.Count; i++)
                if (facilities[i] != null && facilities[i].FacilityId == facilityId) return facilities[i];
            return null;
        }

        public ShipyardRegion? GetRegion(int shipyardId) => Get(shipyardId)?.layout.region;

        /// <summary>按目标船 craftId 找船坞运行时（优先订单目标匹配；否则退回船籍登记的 shipyardId）。供离坞/加注等公开 API 使用。</summary>
        public ShipyardRuntime? FindRuntimeForCraft(int craftId)
        {
            if (craftId < 0) return null;
            List<int> ids = new List<int>(shipyards.Keys);
            ids.Sort();
            for (int i = 0; i < ids.Count; i++)
            {
                ShipyardRuntime? rt = Get(ids[i]);
                if (rt != null && rt.order != null && rt.order.craftId == craftId) return rt;
            }
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft != null && craft.shipyardId >= 0) return Get(craft.shipyardId);
            return null;
        }

        /// <summary>
        /// 离坞成功后释放工位/清订单：仅当订单已完成且目标船匹配时清空 rt.order 并复位布局开工态（设计选择保留）。
        /// 不做材料退款/归属改写；幂等重放由调用方用离坞记录拦截。
        /// </summary>
        public bool TryReleaseCompletedOrder(int shipyardId, int craftId, out string reason)
        {
            reason = "";
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) { reason = $"找不到船坞 #{shipyardId}。"; return false; }
            ShipyardOrder? order = rt.order;
            if (order == null) { reason = $"船坞 #{shipyardId} 当前没有订单。"; return false; }
            if (order.craftId != craftId) { reason = $"船坞 #{shipyardId} 的订单目标船是 #{order.craftId}，不是 #{craftId}。"; return false; }
            if (order.status != ShipyardOrderStatus.Completed)
            {
                reason = $"船坞 #{shipyardId} 的订单 {order.orderId} 未交付完工（{order.status}），不能释放工位。";
                return false;
            }
            rt.order = null;
            rt.layout.isStarted = false;
            rt.layout.isPaused = false;
            rt.layout.craftId = -1;
            rt.lastPendingDeckCount = -1;
            return true;
        }

        public string? GetDesignId(int shipyardId)
        {
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) return null;
            if (!string.IsNullOrEmpty(rt.designId)) return rt.designId;
            return rt.order?.designId;
        }

        /// <summary>
        /// IShipyardRegionLookup：只对已开工、订单未取消、目标舰船存在（在同图且未毁）、且该格在施工范围内的船坞返回。
        /// 暂停/阻塞不参与此判定——暂停只停施工进度，不改写已有归属，也不应让既定区域突然失去归属入口；
        /// 两船坞区域重叠时按 shipyardId 升序取第一个（确定性）。
        /// </summary>
        public bool TryFindActiveShipyardAt(Map map, IntVec3 cell, out int shipyardId, out int craftId)
        {
            shipyardId = -1;
            craftId = -1;
            if (map == null || Current.Game == null || shipyards.Count == 0) return false;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return false;
            List<int> ids = new List<int>(shipyards.Keys);
            ids.Sort();
            for (int i = 0; i < ids.Count; i++)
            {
                ShipyardRuntime? rt = Get(ids[i]);
                if (rt == null || rt.core == null || rt.core.parent == null || rt.core.parent.Destroyed) continue;
                if (rt.core.parent.Map != map) continue;
                if (!rt.layout.isStarted) continue;
                if (rt.order != null && rt.order.status == ShipyardOrderStatus.Cancelled) continue;
                int targetCraftId = rt.layout.craftId >= 0 ? rt.layout.craftId : (rt.order?.craftId ?? -1);
                if (targetCraftId < 0) continue;
                CraftRecord? craft = registry.Get(targetCraftId);
                if (craft == null || craft.mapId != map.uniqueID || craft.state == CraftState.Destroyed) continue;
                ShipyardRegion? region = rt.layout.region;
                if (region == null || region.IsEmpty || !region.Contains(cell)) continue;
                shipyardId = rt.shipyardId;
                craftId = targetCraftId;
                return true;
            }
            return false;
        }

        // ── 组件注册（由 Comp 生命周期调用）──────────────────────────────

        public void RegisterCore(CompShipyardCore core, bool respawningAfterLoad)
        {
            if (core == null || Current.Game == null) return;
            EnsureLookup();
            if (!cores.Contains(core)) cores.Add(core);
            int id = core.shipyardId;
            ShipyardRuntime? existing = null;
            bool reuse = id >= 0 && shipyards.TryGetValue(id, out existing) &&
                         (existing.core == null || ReferenceEquals(existing.core, core));
            if (!reuse)
            {
                if (id < 0 || shipyards.ContainsKey(id))
                {
                    id = AllocateShipyardId();
                    core.shipyardId = id;
                }
                var rt = new ShipyardRuntime
                {
                    shipyardId = id,
                    mapId = core.parent?.Map?.uniqueID ?? -1,
                    designId = "",
                    layout = new ShipyardLayoutData
                    {
                        shipyardId = id,
                        label = core.ShipyardLabel,
                        isPrefab = core.IsPrefab,
                        region = core.CreateDefaultRegion(),
                        isStarted = false,
                        isPaused = false,
                        craftId = -1
                    }
                };
                rt.core = core;
                shipyards[id] = rt;
                core.shipyardId = id;
            }
            else
            {
                existing!.core = core;
                existing.mapId = core.parent?.Map?.uniqueID ?? existing.mapId;
                core.shipyardId = id;
            }
            dirty = true;
            ShipyardRuntime? bound = Get(core.shipyardId);
            RebuildLayout(bound);
            RefreshOrder(bound);
        }

        public void UnregisterCore(CompShipyardCore core)
        {
            if (core == null) return;
            cores.Remove(core);
            if (!shipyards.TryGetValue(core.shipyardId, out ShipyardRuntime? rt) || !ReferenceEquals(rt.core, core))
            {
                dirty = true;
                return;
            }
            if (rt.order != null && !rt.order.IsTerminal)
            {
                try { CancelOrderInternal(rt, "PF_Shipyard_CancelReason_CoreRemoved".Translate()); }
                catch (Exception e) { Log.Error("[PFL Ships] Shipyard cancel on core removal failed: " + e); }
            }
            shipyards.Remove(rt.shipyardId);
            dirty = true;
        }

        public void RegisterFacility(CompShipyardFacility facility)
        {
            if (facility == null) return;
            if (!facilities.Contains(facility)) facilities.Add(facility);
            dirty = true;
        }

        public void UnregisterFacility(CompShipyardFacility facility)
        {
            if (facility == null) return;
            facilities.Remove(facility);
            dirty = true;
            // 立即重建布局并刷新在办订单：拆掉机械臂后失败原因要当场变成缺设备/超范围，而不是等下一次 tick。
            if (Current.Game == null) return;
            RebuildAllLayouts();
            RefreshAllOpenOrders();
        }

        /// <summary>设施落成/拆除/启停或位置能力变化后调用：重建全部船坞布局并刷新在办订单（失败原因随能力变化）。</summary>
        public void NotifyFacilityChanged()
        {
            if (Current.Game == null) return;
            EnsureLookup();
            dirty = true;
            RebuildAllLayouts();
            RefreshAllOpenOrders();
        }

        // ── 布局重建：设施 → 同图最近核心 ────────────────────────────────

        private int AllocateShipyardId()
        {
            while (shipyards.ContainsKey(nextShipyardId)) nextShipyardId++;
            return nextShipyardId++;
        }

        public void RebuildAllLayouts()
        {
            foreach (ShipyardRuntime rt in shipyards.Values) RebuildLayout(rt);
            dirty = false;
        }

        private void RebuildLayout(ShipyardRuntime? rt)
        {
            if (rt == null) return;
            ShipyardLayoutData layout = rt.layout;
            layout.shipyardId = rt.shipyardId;
            layout.facilities.Clear();
            rt.facilityComps.Clear();
            CompShipyardCore? core = rt.core;
            if (core == null || !core.IsAlive)
            {
                rt.deliveryRange = 0f;
                return;
            }
            Map map = core.parent!.Map;
            layout.label = core.ShipyardLabel;
            layout.isPrefab = core.IsPrefab;
            layout.facilities.Add(core.BuildFacilityData());
            rt.deliveryRange = Math.Max(0f, core.Props.deliveryRange);
            for (int i = 0; i < facilities.Count; i++)
            {
                CompShipyardFacility? f = facilities[i];
                if (f == null || !f.IsAlive || f.parent.Map != map) continue;
                if (!ReferenceEquals(NearestCoreOnMap(f), core)) continue;
                layout.facilities.Add(f.BuildFacilityData());
                rt.facilityComps.Add(f);
                if (f.Props.deliveryRange > rt.deliveryRange) rt.deliveryRange = f.Props.deliveryRange;
            }
            // 确定性排序：核心/预制在前，模块按 facilityId 字典序（UI 行序稳定、选机并列可复现）。
            if (layout.facilities.Count > 2)
            {
                layout.facilities.Sort((a, b) =>
                {
                    if (a == null) return b == null ? 0 : 1;
                    if (b == null) return -1;
                    int rankA = a.kind == ShipyardFacilityKind.Module ? 1 : 0;
                    int rankB = b.kind == ShipyardFacilityKind.Module ? 1 : 0;
                    if (rankA != rankB) return rankA.CompareTo(rankB);
                    return string.CompareOrdinal(a.facilityId, b.facilityId);
                });
            }
        }

        private CompShipyardCore? NearestCoreOnMap(CompShipyardFacility facility)
        {
            if (facility == null || facility.parent == null || facility.parent.Map == null) return null;
            Map map = facility.parent.Map;
            Vector3 fp = facility.Position;
            CompShipyardCore? best = null;
            float bestDistanceSq = float.MaxValue;
            int bestId = int.MaxValue;
            for (int i = 0; i < cores.Count; i++)
            {
                CompShipyardCore? c = cores[i];
                if (c == null || !c.IsAlive || c.parent.Map != map) continue;
                Vector3 cp = c.Position;
                float dx = fp.X - cp.X;
                float dz = fp.Z - cp.Z;
                float d = dx * dx + dz * dz;
                int id = c.shipyardId;
                if (d < bestDistanceSq - 1e-4f || (MathF.Abs(d - bestDistanceSq) <= 1e-4f && id < bestId))
                {
                    best = c;
                    bestDistanceSq = d;
                    bestId = id;
                }
            }
            return best;
        }

        // ── 区域 ─────────────────────────────────────────────────────────

        public static (int x, int z) RegionCenter(ShipyardRegion? region)
        {
            if (region == null || region.IsEmpty) return (0, 0);
            if (region.rectangular) return (region.minX + region.width / 2, region.minZ + region.height / 2);
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            for (int i = 0; i < region.cells.Count; i++)
            {
                ShipyardCell c = region.cells[i];
                if (c.x < minX) minX = c.x;
                if (c.x > maxX) maxX = c.x;
                if (c.z < minZ) minZ = c.z;
                if (c.z > maxZ) maxZ = c.z;
            }
            if (minX == int.MaxValue) return (0, 0);
            return (minX + (maxX - minX) / 2, minZ + (maxZ - minZ) / 2);
        }

        /// <summary>
        /// 设置施工范围。只改 ShipyardRuntime.layout.region 并刷新订单失败项；不碰任何甲板归属、不清理待完工记录
        /// （交接稿 §3.1：区域调整不改写已有归属，无幽灵格）。
        /// </summary>
        public bool SetRegion(int shipyardId, ShipyardRegion? region, out string reason)
        {
            reason = "";
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) { reason = "PF_Shipyard_Msg_NoShipyard".Translate(); return false; }
            if (region == null) { reason = "PF_Shipyard_Msg_RegionNull".Translate(); return false; }
            if (region.rectangular && (region.width < 0 || region.height < 0))
            {
                reason = "PF_Shipyard_Msg_RegionNegative".Translate();
                return false;
            }
            if (!region.rectangular && region.cells != null && region.cells.Count > MaxRegionCells)
            {
                reason = "PF_Shipyard_Msg_RegionTooLarge".Translate(MaxRegionCells);
                return false;
            }
            rt.layout.region = region.Clone();
            RebuildLayout(rt);
            RefreshOrder(rt);
            return true;
        }

        public bool ResetRegionToDefault(int shipyardId, out string reason)
        {
            reason = "";
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null || rt.core == null || !rt.core.IsAlive)
            {
                reason = "PF_Shipyard_Msg_NoShipyard".Translate();
                return false;
            }
            return SetRegion(shipyardId, rt.core.CreateDefaultRegion(), out reason);
        }

        // ── 设计选择 ─────────────────────────────────────────────────────

        /// <summary>选择/更换设计（仅在建订单之外可用；进行中的订单要改设计请用设计器编辑同一设计，Sync 会接入新变化）。</summary>
        public bool SelectDesign(int shipyardId, string? designId, out string reason)
        {
            reason = "";
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) { reason = "PF_Shipyard_Msg_NoShipyard".Translate(); return false; }
            if (string.IsNullOrEmpty(designId)) { reason = "PF_Shipyard_Msg_NoDesign".Translate(); return false; }
            CraftDesignStore? store = CraftDesignStore.Instance;
            CraftDesign? design = store?.Peek(designId!);
            if (design == null) { reason = "PF_Shipyard_Msg_DesignNotFound".Translate(designId); return false; }
            if (rt.IsBuilding) { reason = "PF_Shipyard_Msg_DesignLocked".Translate(); return false; }
            rt.designId = designId!;
            rt.designRevision = design.revision;
            return true;
        }

        /// <summary>设计器保存回调：当前订单的设计被编辑时刷新（Sync 接入新增/移除件）；否则记为新选设计。</summary>
        public void OnDesignSaved(int shipyardId, CraftDesign? saved)
        {
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null || saved == null || string.IsNullOrEmpty(saved.designId)) return;
            if (rt.IsBuilding)
            {
                if (rt.order != null && rt.order.designId == saved.designId)
                {
                    rt.designRevision = saved.revision;
                    RefreshOrder(rt);
                }
                return;
            }
            rt.designId = saved.designId;
            rt.designRevision = saved.revision;
        }

        // ── 订单：提交/开工 ───────────────────────────────────────────────

        public bool TrySubmitOrder(int shipyardId, out string reason) => TrySubmitOrder(shipyardId, null, out reason);

        public bool TryStartShipyard(int shipyardId, out string reason) => TrySubmitOrder(shipyardId, out reason);

        public bool TryStartShipyard(int shipyardId, string designId, out string reason) => TrySubmitOrder(shipyardId, designId, out reason);

        /// <summary>
        /// 提交施工（幂等）：
        /// · 没有进行中订单 → 开工：
        ///   - 上次订单已取消（同一设计、原目标船仍在）或已完成但设计又新增了未装船的件 → 继续原目标船（只补建未完成件，已装件记完成不重复扣料）；
        ///   - 否则（首次开工 / 已完成且没有新件 = 重复开工）→ 新建目标舰船 craft（kind Ship）→ 绑定 designId/shipyardId →
        ///     设船坞 started → 从当前设计生成订单并提交；
        ///   即使存在硬阻塞也会完成“开工”登记（便于先划区铺甲板、后补设备）。
        /// · 已有进行中订单 → 重新同步设计/设施/区域后再次提交；仍有硬阻塞时返回 false 并给出首条原因（缺料属软阻塞，不算失败）。
        /// </summary>
        public bool TrySubmitOrder(int shipyardId, string? designId, out string reason)
        {
            reason = "";
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) { reason = "PF_Shipyard_Msg_NoShipyard".Translate(); return false; }
            if (rt.core == null || !rt.core.IsAlive) { reason = "PF_Shipyard_Msg_NoCore".Translate(); return false; }
            Map map = rt.core.parent!.Map;
            if (!CraftMapRules.IsTrackedSpaceMap(map))
            {
                reason = "PF_Shipyard_Msg_NotSpaceMap".Translate();
                return false;
            }
            CraftDesignStore? store = CraftDesignStore.Instance;
            if (store == null) { reason = "PF_Shipyard_Msg_NoDesignStore".Translate(); return false; }

            bool hasOpenOrder = rt.order != null && !rt.order.IsTerminal;
            if (!string.IsNullOrEmpty(designId) && !hasOpenOrder)
            {
                if (store.Peek(designId!) == null) { reason = "PF_Shipyard_Msg_DesignNotFound".Translate(designId); return false; }
                rt.designId = designId!;
            }
            string chosenDesignId = hasOpenOrder
                ? (!string.IsNullOrEmpty(rt.order!.designId) ? rt.order.designId : rt.designId)
                : rt.designId;
            if (string.IsNullOrEmpty(chosenDesignId)) { reason = "PF_Shipyard_Msg_NoDesign".Translate(); return false; }
            CraftDesign? design = store.Peek(chosenDesignId);
            if (design == null) { reason = "PF_Shipyard_Msg_DesignNotFound".Translate(chosenDesignId); return false; }

            if (hasOpenOrder)
            {
                // 已开工：先按当前设计/设施/区域刷新，再幂等提交。
                rt.layout.isStarted = true;
                if (rt.layout.craftId < 0 && rt.order!.craftId >= 0) rt.layout.craftId = rt.order.craftId;
                rt.order!.TryStart(out _);
                RefreshOrder(rt);
                if (rt.order == null) { reason = "PF_Shipyard_Msg_NoOrder".Translate(); return false; }
                ChargeMaterialsInternal(rt);
                if (rt.order.status == ShipyardOrderStatus.Blocked)
                {
                    reason = rt.order.FirstHardFailure != null
                        ? ShipyardText.Failure(rt.order.FirstHardFailure)
                        : "PF_Shipyard_Msg_Blocked".Translate();
                    return false;
                }
                if (rt.order.status == ShipyardOrderStatus.Cancelled)
                {
                    reason = "PF_Shipyard_Msg_Cancelled".Translate();
                    return false;
                }
                return true;
            }

            // ── 开工：已结束订单可继续同一艘船（取消后重启 / 完成后设计新增件），否则新建目标舰船 ──
            RebuildLayout(rt);
            CraftRegistry registry = CraftRegistry.Instance ?? CraftRegistry.Require();
            CraftRecord? previousCraft = rt.order != null && rt.order.craftId >= 0 ? registry.Get(rt.order.craftId) : null;
            bool continueSameCraft = ShipyardOrderContinuation.ShouldContinueOnSameCraft(rt.order, previousCraft, chosenDesignId, design);
            CraftRecord craft;
            ShipyardPlan plan;
            Vector3 origin;
            if (continueSameCraft)
            {
                // 继续原目标船：已装件记为完成，只补建未装件（未完成的件沿用当前设计重新生成工作项）。
                craft = previousCraft!;
                craft.hullBounds = design.hull != null ? design.hull.bounds : craft.hullBounds;
                origin = new Vector3(craft.originX, 0f, craft.originZ);
                plan = ShipyardOrderContinuation.BuildFollowUpPlan(design, craft, rt.layout, origin, CraftPartCatalog.TryLookup);
                if (craft.state == CraftState.Ready) registry.SetState(craft.craftId, CraftState.UnderConstruction);
            }
            else
            {
                string craftName = "PF_Shipyard_DefaultCraftName".Translate();
                craft = registry.CreateCraft(map, CraftKind.Ship, craftName);
                craft.mapId = map.uniqueID;
                // 船体包围盒跟随设计（否则站点/对接合成临时设计时会落到默认 10×4×10）；后续设计改包围盒在 RefreshOrder 里同步。
                craft.hullBounds = design.hull != null ? design.hull.bounds : new Vector3(10f, 4f, 10f);
                (int cx, int cz) = RegionCenter(rt.layout.region);
                craft.originX = cx;
                craft.originZ = cz;
                registry.BindToShipyard(craft.craftId, shipyardId, chosenDesignId);
                registry.SetState(craft.craftId, CraftState.UnderConstruction);
                origin = new Vector3(cx, 0f, cz);
                plan = ShipyardPlanner.Plan(design, rt.layout, origin, null, CraftPartCatalog.TryLookup);
            }

            rt.layout.isStarted = true;
            rt.layout.isPaused = false;
            rt.layout.craftId = craft.craftId;
            rt.designId = chosenDesignId;
            rt.designRevision = design.revision;
            rt.lastPendingDeckCount = -1;

            string orderId = "order-" + shipyardId.ToString(CultureInfo.InvariantCulture) + "-" +
                             rt.nextOrderNumber.ToString(CultureInfo.InvariantCulture);
            rt.nextOrderNumber++;
            ShipyardOrder order = ShipyardPlanner.CreateOrder(plan, orderId, shipyardId, craft.craftId, chosenDesignId, craft.name, design.revision);
            rt.order = order;
            order.TryStart(out string blockReason);
            RefreshOrder(rt);
            ChargeMaterialsInternal(rt);
            if (rt.order == null) { reason = "PF_Shipyard_Msg_NoOrder".Translate(); return false; }
            if (rt.order.status == ShipyardOrderStatus.Blocked)
            {
                reason = rt.order.FirstHardFailure != null ? ShipyardText.Failure(rt.order.FirstHardFailure) : blockReason;
                return false;
            }
            if (rt.order.status == ShipyardOrderStatus.Cancelled)
            {
                reason = "PF_Shipyard_Msg_Cancelled".Translate();
                return false;
            }
            return true;
        }

        // ── 订单：暂停/继续/取消 ─────────────────────────────────────────

        public bool PauseOrder(int shipyardId)
        {
            ShipyardRuntime? rt = Get(shipyardId);
            ShipyardOrder? order = rt?.order;
            if (rt == null || order == null || order.IsTerminal || !order.started) return false;
            if (!order.Pause()) return false;
            rt.layout.isPaused = true;
            return true;
        }

        public bool ResumeOrder(int shipyardId, out string reason)
        {
            reason = "";
            ShipyardRuntime? rt = Get(shipyardId);
            ShipyardOrder? order = rt?.order;
            if (rt == null || order == null) { reason = "PF_Shipyard_Msg_NoOrder".Translate(); return false; }
            if (order.IsTerminal) { reason = "PF_Shipyard_Msg_OrderEnded".Translate(); return false; }
            if (!order.started) { reason = "PF_Shipyard_Msg_NotStarted".Translate(); return false; }
            if (!order.paused) { reason = "PF_Shipyard_Msg_NotPaused".Translate(); return false; }
            RefreshOrder(rt); // 暂停态下先同步最新能力/设计（RefreshStatus 会保持 Paused）
            if (!order.paused) return true;
            bool resumed = order.Resume();
            rt.layout.isPaused = false;
            RefreshOrder(rt);
            if (!resumed)
            {
                reason = "PF_Shipyard_Msg_ResumeBlocked".Translate();
                return false;
            }
            return true;
        }

        /// <summary>取消订单（幂等）：取消结算只发生一次；默认不退款、保留材料账；不改写既有甲板归属/待完工记录。</summary>
        public bool CancelOrder(int shipyardId, string? reason = null)
        {
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) return false;
            return CancelOrderInternal(rt, string.IsNullOrEmpty(reason) ? "PF_Shipyard_CancelReason_Player".Translate() : reason!);
        }

        private bool CancelOrderInternal(ShipyardRuntime? rt, string reason)
        {
            if (rt == null) return false;
            ShipyardOrder? order = rt.order;
            if (order == null || order.IsTerminal) return false;
            if (!order.Cancel(reason)) return false;
            rt.layout.isPaused = false;
            rt.layout.isStarted = false;
            if (!order.cancelSettled) order.cancelSettled = true;
            IShipyardSettlementPolicy policy = SettlementPolicy ?? DefaultSettlementPolicy;
            try { policy.SettleCancelledOrder(this, rt, order); }
            catch (Exception e) { Log.Error("[PFL Ships] Shipyard settlement policy failed: " + e); }
            return true;
        }

        // ── 刷新/已完成结算 ─────────────────────────────────────────────

        public void RefreshShipyard(int shipyardId)
        {
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) return;
            RebuildLayout(rt);
            RefreshOrder(rt);
        }

        private void RefreshAllOpenOrders()
        {
            List<int> ids = new List<int>(shipyards.Keys);
            ids.Sort();
            for (int i = 0; i < ids.Count; i++)
            {
                ShipyardRuntime? rt = Get(ids[i]);
                if (rt == null) continue;
                if (rt.core != null && rt.core.IsAlive) RebuildLayout(rt);
                RefreshOrder(rt);
            }
        }

        /// <summary>
        /// 重算某船坞当前订单（不抛异常；设计缺失/设施变化/区域变化都会落到 failures/lastFailure）。
        /// 流程：Sync 设计增删 → ShipyardPlanner.Refresh → 追加甲板格失败 → 空订单完成判定 → 已完成结算。
        /// </summary>
        public void RefreshOrder(ShipyardRuntime? rt)
        {
            if (rt == null) return;
            ShipyardOrder? order = rt.order;
            if (order == null || order.IsTerminal) return;
            if (rt.core == null || !rt.core.IsAlive) return;
            Map map = rt.core.parent!.Map;
            CraftDesign? design = CraftDesignStore.Instance?.Peek(order.designId);
            Vector3 origin = CraftOrigin(rt, order);
            if (design != null)
                ShipyardOrderSync.SyncWithDesign(design, rt.layout, order, origin, CraftPartCatalog.TryLookup);
            ShipyardPlanner.Refresh(design!, rt.layout, order, origin, CraftPartCatalog.TryLookup);
            RefineDisabledFacilityFailures(rt, order);
            AppendDeckFailures(rt, order, map);
            // 空订单（只有甲板/还没加外部件）：没有待完成 item 且无硬阻塞时视为完成，避免永远停在 InProgress。
            if (order.status == ShipyardOrderStatus.InProgress && order.started && !order.paused &&
                order.items.Count == 0 && design != null && order.FirstHardFailure == null)
            {
                order.status = ShipyardOrderStatus.Completed;
                order.revision++;
            }
            rt.layout.isPaused = order.paused;
            // 设计改船体包围盒（如扩建船首）时同步目标船记录；只写 hullBounds，不动 origin/甲板归属。
            if (design != null && design.hull != null && order.craftId >= 0)
            {
                CraftRecord? craftRecord = CraftRegistry.Instance?.Get(order.craftId);
                if (craftRecord != null) craftRecord.hullBounds = design.hull.bounds;
            }
            FinalizeOrderIfCompleted(rt, order);
        }

        private Vector3 CraftOrigin(ShipyardRuntime rt, ShipyardOrder? order)
        {
            CraftRecord? craft = order != null && order.craftId >= 0 ? CraftRegistry.Instance?.Get(order.craftId) : null;
            if (craft != null) return new Vector3(craft.originX, 0f, craft.originZ);
            (int cx, int cz) = RegionCenter(rt.layout.region);
            return new Vector3(cx, 0f, cz);
        }

        private Map? ResolveMap(ShipyardRuntime? rt)
        {
            if (rt == null) return null;
            if (rt.core != null && rt.core.IsAlive) return rt.core.parent.Map;
            return CraftRegistry.FindMap(rt.mapId);
        }

        /// <summary>
        /// 收集本订单目标舰船的待完工甲板单。按 craftId 过滤：船坞取消后再次开工（同一 shipyardId 换新船）时，
        /// 上一艘船遗留的待完工记录不应算到新订单头上。
        /// </summary>
        private List<ShipyardCell> CollectPendingDeckCells(ShipyardRuntime rt, Map? map, int craftId = -1)
        {
            var cells = new List<ShipyardCell>();
            if (map == null) return cells;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null) return cells;
            foreach (PendingDeckOrder pending in comp.PendingOrders)
            {
                if (pending == null || pending.shipyardId != rt.shipyardId) continue;
                if (craftId >= 0 && pending.craftId != craftId) continue;
                cells.Add(new ShipyardCell(pending.cell.x, pending.cell.z));
            }
            return cells;
        }

        /// <summary>
        /// 把核心 Refresh 的 EquipmentOutOfRange 细化为 EquipmentDisabled：
        /// 若目标在范围内、只是覆盖它的 InstallPart 设施被停用（isOperational=false），失败原因应是“设备已停用”而非“超范围”。
        /// 直接改 order.failures 里的对象——item.lastFailure 与它同一引用，UI/推进判断自动一致。
        /// </summary>
        private static void RefineDisabledFacilityFailures(ShipyardRuntime rt, ShipyardOrder order)
        {
            for (int i = 0; i < order.failures.Count; i++)
            {
                ShipyardFailure? f = order.failures[i];
                if (f == null || f.code != ShipyardFailureCode.EquipmentOutOfRange || string.IsNullOrEmpty(f.itemId)) continue;
                ShipyardWorkItem? item = order.FindItem(f.itemId);
                if (item == null) continue;
                ShipyardFacilityData? disabled = ShipyardWorkRules.FindDisabledInstallFacilityCovering(rt.layout, item.targetPosition);
                if (disabled == null) continue;
                f.code = ShipyardFailureCode.EquipmentDisabled;
                f.facilityId = disabled.facilityId;
                f.message = "PF_Shipyard_FailureMsg_EquipmentDisabled".Translate(disabled.label);
                f.soft = false;
            }
        }

        /// <summary>
        /// 甲板相关失败（RegionEmpty 已由核心 Refresh 给出）：有待完工甲板单但无 HullBuild 能力 / 甲板单落到了区域外。
        /// 这些失败不挂在 Part item 上，而是订单级（甲板格 itemId = deck:x,z）；不影响“缺料是软阻塞”的判定。
        /// </summary>
        private void AppendDeckFailures(ShipyardRuntime rt, ShipyardOrder order, Map? map)
        {
            List<ShipyardCell> pending = CollectPendingDeckCells(rt, map, order.craftId);
            rt.lastPendingDeckCount = pending.Count;
            if (pending.Count == 0) return;
            bool hasHull = rt.layout.HasCapability(ShipyardCapabilities.HullBuild);
            if (!hasHull)
            {
                bool exists = false;
                for (int i = 0; i < order.failures.Count; i++)
                    if (order.failures[i].code == ShipyardFailureCode.NoHullBuildCapability) { exists = true; break; }
                if (!exists)
                    order.failures.Add(new ShipyardFailure
                    {
                        code = ShipyardFailureCode.NoHullBuildCapability,
                        message = "PF_Shipyard_FailureMsg_NoHullBuild".Translate()
                    });
            }
            for (int i = 0; i < pending.Count; i++)
            {
                ShipyardCell cell = pending[i];
                if (rt.layout.region != null && rt.layout.region.Contains(cell)) continue;
                order.failures.Add(new ShipyardFailure
                {
                    code = ShipyardFailureCode.CellOutsideRegion,
                    itemId = "deck:" + cell.x.ToString(CultureInfo.InvariantCulture) + "," + cell.z.ToString(CultureInfo.InvariantCulture),
                    message = "PF_Shipyard_FailureMsg_CellOutsideRegion".Translate(cell.x, cell.z)
                });
            }
            order.RefreshStatus();
        }

        private bool NeedsRefresh(ShipyardRuntime rt)
        {
            ShipyardOrder? order = rt.order;
            if (order == null || order.IsTerminal) return false;
            CraftDesign? design = CraftDesignStore.Instance?.Peek(order.designId);
            if (design != null && design.revision != order.designRevision) return true;
            int pending = CollectPendingDeckCells(rt, ResolveMap(rt), order.craftId).Count;
            return pending != rt.lastPendingDeckCount;
        }

        /// <summary>已完成订单：把已完成的 Part 幂等写入 CraftRecord.InstallPart，船状态置 Ready。</summary>
        private void FinalizeOrderIfCompleted(ShipyardRuntime rt, ShipyardOrder? order)
        {
            if (order == null || order.status != ShipyardOrderStatus.Completed) return;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return;
            CraftRecord? record = registry.Get(order.craftId);
            if (record == null) return;
            CraftDesign? design = CraftDesignStore.Instance?.Peek(order.designId);
            for (int i = 0; i < order.items.Count; i++)
            {
                ShipyardWorkItem item = order.items[i];
                if (item.kind != ShipyardItemKind.Part || item.status != ShipyardItemStatus.Completed) continue;
                PartPlacement? placement = design?.FindPart(item.partInstanceId);
                if (placement == null || placement.cancelled) continue;
                record.InstallPart(placement);
            }
            if (record.state != CraftState.Ready && record.state != CraftState.Destroyed)
                registry.SetState(record.craftId, CraftState.Ready);
            rt.layout.isPaused = false;
        }

        private void InstallCompletedPart(ShipyardRuntime rt, ShipyardOrder order, ShipyardWorkItem item)
        {
            if (item.kind != ShipyardItemKind.Part || string.IsNullOrEmpty(item.partInstanceId)) return;
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return;
            CraftRecord? record = registry.Get(order.craftId);
            if (record == null) return;
            CraftDesign? design = CraftDesignStore.Instance?.Peek(order.designId);
            PartPlacement? placement = design?.FindPart(item.partInstanceId);
            if (placement == null || placement.cancelled)
            {
                Log.Warning("[PFL Ships] Shipyard completed item without matching design part: " + item.partInstanceId);
                return;
            }
            record.InstallPart(placement);
        }

        // ── 材料：从地图实物堆叠扣用（幂等由 charged 记账保证）──────────────

        /// <summary>显式交付材料（UI「交付材料」）：只在订单已开工、未暂停、无硬阻塞时扣；缺料/无堆叠返回 false 并给原因。</summary>
        public bool TryDeliverMaterials(int shipyardId, out string reason)
        {
            reason = "";
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) { reason = "PF_Shipyard_Msg_NoShipyard".Translate(); return false; }
            RefreshOrder(rt);
            ShipyardOrder? order = rt.order;
            if (order == null || !order.started) { reason = "PF_Shipyard_Msg_NotStarted".Translate(); return false; }
            if (order.IsTerminal) { reason = "PF_Shipyard_Msg_OrderEnded".Translate(); return false; }
            if (order.paused) { reason = "PF_Shipyard_Msg_Paused".Translate(); return false; }
            if (order.FirstHardFailure != null) { reason = ShipyardText.Failure(order.FirstHardFailure); return false; }
            if (order.AllMaterialsCharged()) { reason = "PF_Shipyard_Msg_MaterialsReady".Translate(); return true; }
            bool complete = ChargeMaterialsInternal(rt);
            if (!complete) reason = "PF_Shipyard_Msg_MaterialsMissing".Translate();
            return complete;
        }

        public bool ChargeMaterials(int shipyardId)
        {
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) return false;
            RefreshOrder(rt);
            return ChargeMaterialsInternal(rt);
        }

        private bool ChargeMaterialsInternal(ShipyardRuntime rt)
        {
            ShipyardOrder? order = rt.order;
            if (order == null || order.IsTerminal || order.paused || !order.started) return false;
            if (order.FirstHardFailure != null) return false;
            if (order.AllMaterialsCharged()) return true;
            Map? map = ResolveMap(rt);
            if (map == null) return false;
            return order.TryChargeMaterials((defName, need) => ConsumeFromMap(rt, map, defName, need), out _);
        }

        /// <summary>从地图上的实物堆叠扣用，返回实际扣到的数量；不扣被禁止（forbidden）的堆叠。</summary>
        private int ConsumeFromMap(ShipyardRuntime rt, Map map, string thingDefName, int need)
        {
            if (string.IsNullOrEmpty(thingDefName) || need <= 0 || map == null || map.listerThings == null) return 0;
            ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(thingDefName);
            if (def == null) return 0;
            List<Thing>? stacks = map.listerThings.ThingsOfDef(def);
            if (stacks == null || stacks.Count == 0) return 0;
            bool rangeMode = MaterialSource == ShipyardMaterialSource.DeliveryRange;
            int taken = 0;
            for (int i = 0; i < stacks.Count && taken < need; i++)
            {
                Thing? stack = stacks[i];
                if (stack == null || stack.Destroyed || !stack.Spawned || stack.Map != map || stack.stackCount <= 0) continue;
                if (stack.IsForbidden(Faction.OfPlayer)) continue;
                if (rangeMode && !WithinDeliveryRange(rt, stack.Position)) continue;
                int take = Math.Min(need - taken, stack.stackCount);
                if (take <= 0) continue;
                stack.stackCount -= take;
                if (stack.stackCount <= 0) stack.Destroy(DestroyMode.Vanish);
                taken += take;
            }
            return taken;
        }

        private bool WithinDeliveryRange(ShipyardRuntime rt, IntVec3 cell)
        {
            if (rt.deliveryRange <= 0f || rt.layout.facilities.Count == 0) return false;
            var pos = new Vector3(cell.x + 0.5f, 0f, cell.z + 0.5f);
            for (int i = 0; i < rt.layout.facilities.Count; i++)
            {
                ShipyardFacilityData? f = rt.layout.facilities[i];
                if (f == null || !f.isOperational) continue;
                if (ShipyardWorkRules.HorizontalDistance(f.EffectiveDeliveryPosition, pos) <= rt.deliveryRange + 0.001f) return true;
            }
            return false;
        }

        // ── 工时推进（tick / 公开方法）───────────────────────────────────

        /// <summary>推进单个船坞的施工工时（公开方法，便于测试/子模组驱动）；返回本次是否有任何 item 被推进。</summary>
        public bool AdvanceShipyard(int shipyardId, float seconds)
        {
            ShipyardRuntime? rt = Get(shipyardId);
            if (rt == null) return false;
            RebuildLayout(rt);
            return AdvanceOrder(rt, seconds);
        }

        /// <summary>推进所有在办船坞；返回被推进的船坞数。</summary>
        public int AdvanceAll(float seconds)
        {
            RebuildAllLayouts();
            int count = 0;
            List<int> ids = new List<int>(shipyards.Keys);
            ids.Sort();
            for (int i = 0; i < ids.Count; i++)
            {
                ShipyardRuntime? rt = Get(ids[i]);
                if (rt != null && AdvanceOrder(rt, seconds)) count++;
            }
            return count;
        }

        private bool AdvanceOrder(ShipyardRuntime rt, float seconds)
        {
            if (rt == null || float.IsNaN(seconds) || seconds <= 0f) return false;
            if (seconds > MaxAdvanceSeconds) seconds = MaxAdvanceSeconds;
            ShipyardOrder? order = rt.order;
            if (order == null || order.IsTerminal || !order.started || order.paused) return false;
            if (rt.core == null || !rt.core.IsAlive) return false;
            if (!order.AllMaterialsCharged()) return false;
            IShipyardWorkPolicy policy = WorkPolicy ?? DefaultWorkPolicy;
            bool any = false;
            for (int i = 0; i < order.items.Count; i++)
            {
                ShipyardWorkItem item = order.items[i];
                if (item == null || item.IsTerminal || !item.materialsCharged) continue;
                if (item.lastFailure != null && !item.lastFailure.soft) continue;
                if (HasUnfinishedPrerequisite(order, item)) continue;
                ShipyardFacilityData? facility = ShipyardWorkRules.FindWorkFacility(rt.layout, item.targetPosition);
                if (facility == null) continue;
                float rate = policy.GetWorkPerSecond(rt, item, facility);
                if (rate <= 0f || float.IsNaN(rate)) continue;
                bool wasCompleted = item.status == ShipyardItemStatus.Completed;
                if (!order.AdvanceWork(item.itemId, rate * seconds)) continue;
                any = true;
                if (!wasCompleted && item.status == ShipyardItemStatus.Completed)
                    InstallCompletedPart(rt, order, item);
            }
            if (any) FinalizeOrderIfCompleted(rt, order);
            return any;
        }

        private static bool HasUnfinishedPrerequisite(ShipyardOrder order, ShipyardWorkItem item)
        {
            for (int p = 0; p < item.prerequisites.Count; p++)
            {
                ShipyardWorkItem? pre = order.FindItem(item.prerequisites[p]);
                if (pre != null && pre.status != ShipyardItemStatus.Completed) return true;
            }
            return false;
        }

        // ── tick ─────────────────────────────────────────────────────────

        public override void GameComponentTick()
        {
            base.GameComponentTick();
            if (Current.Game == null || Find.TickManager == null) return;
            EnsureLookup();
            tickCounter++;
            if (dirty) RebuildAllLayouts();
            if (shipyards.Count == 0) return;
            bool anyActive = false;
            foreach (ShipyardRuntime rt in shipyards.Values)
                if (rt != null && rt.HasActiveOrder) { anyActive = true; break; }
            if (!anyActive) return;
            bool maintenance = tickCounter % MaintenanceIntervalTicks == 0;
            foreach (ShipyardRuntime rt in shipyards.Values)
            {
                if (rt == null || !rt.HasActiveOrder) continue;
                if (rt.core == null || !rt.core.IsAlive) continue;
                if (maintenance)
                {
                    if (NeedsRefresh(rt)) RefreshOrder(rt);
                    if (rt.order == null || !rt.HasActiveOrder) continue;
                    if (!rt.order.AllMaterialsCharged()) ChargeMaterialsInternal(rt);
                }
                AdvanceOrder(rt, ShipyardWorkRules.SecondsPerTick);
            }
        }

        // ── 生命周期 / 持久化 ────────────────────────────────────────────

        private void EnsureLookup()
        {
            if (Current.Game == null) return;
            if (!ReferenceEquals(ShipyardDirectory.Lookup, this)) ShipyardDirectory.Lookup = this;
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            EnsureLookup();
            ReconcileAfterInit();
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            EnsureLookup();
            ReconcileAfterInit();
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            EnsureLookup();
            ReconcileAfterInit();
        }

        /// <summary>
        /// 初始化/读档收尾（幂等）：清理无核心的孤儿运行时 → 补注册 → 强制确认船坞类建筑占格归站 →
        /// 重建布局并刷新在办订单。读档时 Thing.PostSpawnSetup 与本函数的先后顺序不影响结果。
        /// </summary>
        private void ReconcileAfterInit()
        {
            if (Current.Game == null) return;
            var orphan = new List<int>();
            foreach (ShipyardRuntime rt in shipyards.Values)
                if (rt == null || rt.core == null) orphan.Add(rt?.shipyardId ?? -1);
            for (int i = 0; i < orphan.Count; i++) shipyards.Remove(orphan[i]);

            for (int i = 0; i < cores.Count; i++)
            {
                CompShipyardCore? c = cores[i];
                if (c == null || !c.IsAlive) continue;
                if (c.shipyardId < 0 || !shipyards.ContainsKey(c.shipyardId)) RegisterCore(c, true);
            }
            for (int i = 0; i < facilities.Count; i++)
            {
                CompShipyardFacility? f = facilities[i];
                if (f != null && f.IsAlive) CraftOwnershipService.ClaimStationCells(f.parent);
            }
            ClaimShipyardStationCells();
            RebuildAllLayouts();
            RefreshAllOpenOrders();
            dirty = false;
        }

        /// <summary>读档后兜底：所有船坞核心/设施/施工通道占格一律强制归空间站（防生成顺序导致设施格被归船体）。</summary>
        private void ClaimShipyardStationCells()
        {
            if (Find.Maps == null) return;
            for (int m = 0; m < Find.Maps.Count; m++)
            {
                Map? map = Find.Maps[m];
                if (map == null || !CraftMapRules.IsTrackedSpaceMap(map)) continue;
                ListerThings? things = map.listerThings;
                if (things == null) continue;
                foreach (Thing t in things.AllThings)
                {
                    if (t == null || t.Destroyed) continue;
                    if (t.TryGetComp<CompShipyardCore>() != null || t.TryGetComp<CompShipyardFacility>() != null ||
                        t.TryGetComp<CompShipyardAccess>() != null)
                        CraftOwnershipService.ClaimStationCells(t);
                }
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                savedShipyards = new List<ShipyardRuntime>(shipyards.Values);
                savedShipyards.Sort((a, b) => a.shipyardId.CompareTo(b.shipyardId));
            }
            Scribe_Collections.Look(ref savedShipyards, "shipyards", LookMode.Deep);
            Scribe_Values.Look(ref nextShipyardId, "nextShipyardId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                savedShipyards ??= new List<ShipyardRuntime>();
                shipyards.Clear();
                cores.Clear();
                facilities.Clear();
                int max = 0;
                for (int i = 0; i < savedShipyards.Count; i++)
                {
                    ShipyardRuntime? rt = savedShipyards[i];
                    if (rt == null || rt.shipyardId < 0) continue;
                    rt.PrepareAfterLoad();
                    shipyards[rt.shipyardId] = rt;
                    if (rt.shipyardId > max) max = rt.shipyardId;
                }
                if (nextShipyardId <= max) nextShipyardId = max + 1;
                dirty = true;
            }
        }
    }
}
