using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using Verse;

namespace NFexp.Payload
{
    /// <summary>载荷清单配置：首测 maxItems=1；allowedDefNames 为空表示三类任务载荷。</summary>
    public class CompProperties_PayloadManifest : CompProperties
    {
        public int maxItems = 1;
        public List<string> allowedDefNames = new List<string>();

        public CompProperties_PayloadManifest()
        {
            compClass = typeof(CompPayloadManifest);
        }
    }

    /// <summary>
    /// 载荷实物清单（真实物品容器 + 唯一归属）：
    /// · Loaded：实物在 contents（ThingOwner）；InFlight：同一批实物移入 flightItems（仍在清单里，唯一归属），
    ///   不复制；Lost：销毁 flightItems；Recovered：把 flightItems 放回地图。
    /// · 装入/卸下/起飞/丢失/回收任一时刻一个物品只在一处；同一物品不能装两次。
    /// </summary>
    public class CompPayloadManifest : ThingComp, IThingHolder
    {
        private ThingOwner<Thing>? contents;
        private List<Thing> flightItems = new();
        private PayloadManifestStatus status = PayloadManifestStatus.Empty;

        public CompProperties_PayloadManifest Props => (CompProperties_PayloadManifest)props;

        public ThingOwner<Thing> Contents => contents ??= new ThingOwner<Thing>(this, false, LookMode.Deep);

        public new IThingHolder? ParentHolder => parent?.ParentHolder;

        public ThingOwner GetDirectlyHeldThings() => Contents;

        public void GetChildHolders(List<IThingHolder> outChildren)
            => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, Contents);

        public PayloadManifestStatus Status => status;
        public const int DescentTicks = Launch.RocketReturn.SettleTicks;
        public int recoveryLaunchId = -1;
        public int recoveryStarted = -1;
        public bool Recovering => status == PayloadManifestStatus.InFlight && recoveryLaunchId >= 0;
        public float Descent => Recovering ? Math.Clamp((Ground.AerospaceGroundService.CurrentTick - recoveryStarted)
            / (float)DescentTicks, 0f, 1f) : 0f;

        public bool ReadyForRecovery => Recovering && Descent >= 1f &&
            Launch.RocketReturn.At(parent, recoveryLaunchId) is { Ready:true };

        public void BeginRecovery(Ground.LaunchRecord flight)
        {
            if (Recovering || !flight.HomeConfirmed || flight.settled || !flight.MatchesManifest(this)) return;
            recoveryLaunchId = flight.launchId;
            recoveryStarted = Ground.AerospaceGroundService.CurrentTick;
        }

        public int Count => status == PayloadManifestStatus.InFlight ? flightItems.Count : Contents.Count;

        public IReadOnlyList<Thing> Items
        {
            get
            {
                var list = new List<Thing>();
                if (status == PayloadManifestStatus.InFlight)
                {
                    foreach (Thing t in flightItems) if (t != null) list.Add(t);
                }
                else
                {
                    foreach (Thing t in Contents) if (t != null) list.Add(t);
                }
                return list;
            }
        }

        public float TotalMassKg
        {
            get
            {
                double sum = 0.0;
                foreach (Thing t in Items)
                {
                    if (t?.def == null) continue;
                    double mass = t.def.BaseMass;
                    if (mass <= 0.0) throw new InvalidOperationException($"载荷 {t.def.defName} 缺少 Mass（statBases.Mass）；不能把 0 质量当真。");
                    sum += mass * Math.Max(1, t.stackCount);
                }
                return (float)sum;
            }
        }

        public IReadOnlyCollection<string> AllowedDefNames
            => Props.allowedDefNames != null && Props.allowedDefNames.Count > 0 ? Props.allowedDefNames : PayloadCatalog.AllDefNames;

        public bool HasDef(string defName)
        {
            foreach (Thing t in Items) if (t?.def != null && t.def.defName == defName) return true;
            return false;
        }

        private static string LabelOf(Thing? thing)
        {
            if (thing == null) return "载荷";
            try
            {
                string label = thing.LabelShort;
                if (!string.IsNullOrEmpty(label)) return label;
            }
            catch { }
            if (thing.def == null) return thing.GetType().Name;
            return string.IsNullOrEmpty(thing.def.label) ? thing.def.defName : thing.def.label;
        }

        /// <summary>装入一件真实物品（从地图/其它持有者转移，不复制；同一物品不能装两次）。</summary>
        public bool CanInstall(Thing item, out string reason) => PayloadRules.CanLoad(status,
            Contents.Count + flightItems.Count, Props.maxItems, item.def.defName, AllowedDefNames, out reason);

        public bool InstallFrom(Pawn worker, Thing item)
        {
            if (worker.jobs.curDriver is not Ground.JobDriver_GroundCrew crew ||
                !crew.CanCommit(parent, Ground.GroundTask.Install) || worker.carryTracker.CarriedThing != item ||
                item.stackCount != 1 || !CanInstall(item, out _)) return false;
            if (worker.carryTracker.GetDirectlyHeldThings().TryTransferToContainer(item, Contents, 1,
                    canMergeWithExistingStacks: false) != 1) return false;
            status = PayloadManifestStatus.Loaded;
            return true;
        }

        /// <summary>1.7 的地面实物同样有 holdingOwner。只有本地图直接持有的已生成物品可以取走。</summary>
        public static bool HeldElsewhere(Thing item) => item.holdingOwner != null
            && !(item.Spawned && item.holdingOwner.Owner is Map map && ReferenceEquals(item.Map, map));

        public bool TryLoad(Thing? item, out string reason)
        {
            if ((parent?.Spawned == true || item?.Spawned == true) && !Prefs.DevMode)
            { reason = UI.FlightDesk.T("CrewInstall"); return false; }
            reason = "";
            if (item == null || item.def == null || item.Destroyed) { reason = "没有可装入的载荷实物。"; return false; }
            if (!PayloadRules.CanLoad(status, Contents.Count + flightItems.Count, Props.maxItems, item.def.defName, AllowedDefNames, out reason)) return false;
            if (status != PayloadManifestStatus.Empty && status != PayloadManifestStatus.Loaded)
            {
                reason = "当前清单状态不能装入：" + status;
                return false;
            }
            if (HeldElsewhere(item))
            {
                reason = $"物品「{LabelOf(item)}」已在其它容器/清单中（holdingOwner 非空）；同一物品不能装两次。";
                return false;
            }
            foreach (Thing t in Contents) if (ReferenceEquals(t, item)) { reason = "该物品已在本清单中。"; return false; }
            foreach (Thing t in flightItems) if (ReferenceEquals(t, item)) { reason = "该物品已在本清单的飞行清单中。"; return false; }
            if (item.stackCount <= 0) { reason = $"物品「{LabelOf(item)}」堆叠数量为 0，不能装入。"; return false; }

            bool wasSpawned = item.Spawned;
            Map? oldMap = wasSpawned ? item.Map : null;
            IntVec3 oldPos = wasSpawned ? item.Position : IntVec3.Invalid;
            Rot4 oldRot = wasSpawned ? item.Rotation : Rot4.North;
            if (wasSpawned && oldMap == null) { reason = "物品已生成但地图为空，无法安全装入。"; return false; }

            Thing toAdd = item;
            Thing? split = null;
            try
            {
                if (wasSpawned) item.DeSpawn(DestroyMode.Vanish);
                if (item.stackCount > 1)
                {
                    split = item.SplitOff(1);
                    if (split == null) { reason = "无法拆分堆叠以装入单件。"; return false; }
                    toAdd = split;
                }
                bool added;
                try { added = Contents.TryAdd(toAdd, false); }
                catch { added = false; }
                if (!added)
                {
                    if (split != null) { try { item.TryAbsorbStack(split, true); } catch { } }
                    if (wasSpawned && oldMap != null && !item.Spawned && !item.Destroyed)
                    {
                        try { GenSpawn.Spawn(item, oldPos, oldMap, oldRot); } catch { }
                    }
                    reason = $"载荷容器拒绝加入「{LabelOf(item)}」（可能已被其它容器持有）。";
                    return false;
                }
                // 堆叠拆分：余量必须放回原地图，否则物品会从地图消失（数量不守恒）。
                if (split != null && wasSpawned && oldMap != null && !item.Spawned && !item.Destroyed)
                {
                    bool placed = false;
                    try { placed = GenPlace.TryPlaceThing(item, oldPos, oldMap, ThingPlaceMode.Near, out _); }
                    catch { placed = false; }
                    if (!placed)
                    {
                        if (Contents.Contains(toAdd)) Contents.Remove(toAdd);
                        try { item.TryAbsorbStack(toAdd, false); } catch { }
                        if (!item.Spawned && !item.Destroyed)
                        {
                            try { GenSpawn.Spawn(item, oldPos, oldMap, oldRot); } catch { }
                        }
                        reason = $"堆叠拆分后余量无法放回原地图（「{LabelOf(item)}」），已回滚，未装入。";
                        return false;
                    }
                }
                status = PayloadManifestStatus.Loaded;
                reason = "";
                return true;
            }
            catch (Exception e)
            {
                try
                {
                    if (Contents.Contains(toAdd)) Contents.Remove(toAdd);
                    if (split != null && split != item) { try { item.TryAbsorbStack(split, true); } catch { } }
                    if (wasSpawned && oldMap != null && !item.Spawned && !item.Destroyed) GenSpawn.Spawn(item, oldPos, oldMap, oldRot);
                }
                catch { }
                reason = "装入失败，已尝试回滚：" + e.Message;
                return false;
            }
        }

        /// <summary>
        /// 工位附近搜索中心：默认取工位占用矩形中心；useInteractionCell=true 时取交互格。
        /// 用 OccupiedRect().CenterCell 而非裸 Position：奇数尺寸（5x5/7x7 工位）两者相等，
        /// 偶数尺寸建筑的中心在 Position 偏移一格；统一取占用矩形中心，避免各尺寸工位行为不一致。
        /// </summary>
        public static IntVec3 PadSearchCenter(Thing? pad, bool useInteractionCell = false)
        {
            if (pad == null) return IntVec3.Invalid;
            if (useInteractionCell) return pad.InteractionCell;
            if (pad.def == null) return pad.Position;
            return pad.OccupiedRect().CenterCell;
        }

        /// <summary>
        /// 从附近地图物品中找到指定载荷类型的最近一件并装入（旧签名兼容）。
        /// 默认忽略玩家禁用（IsForbidden）；保留 holdingOwner 唯一归属限制；错误类型不选。
        /// </summary>
        public bool TryLoadFromNearby(Map? map, IntVec3 cell, float radius, string defName, out string reason)
            => TryLoadFromNearby(map, cell, radius, defName, respectForbidden: false, out reason);

        /// <summary>
        /// 从附近地图物品中找到指定载荷类型的最近一件并装入。
        /// respectForbidden=false（默认）：显式装载动作忽略玩家禁用标记；true：跳过禁用物品并在失败原因中计数。
        /// </summary>
        public bool TryLoadFromNearby(Map? map, IntVec3 cell, float radius, string defName, bool respectForbidden, out string reason)
        {
            reason = "";
            if (map == null || map.listerThings == null) { reason = "缺少地图，无法查找附近载荷。"; return false; }
            if (!PayloadRules.CanLoad(status, Contents.Count + flightItems.Count, Props.maxItems, defName, AllowedDefNames, out reason)) return false;
            if (!cell.IsValid || !cell.InBounds(map)) { reason = $"查找中心 ({cell.x},{cell.z}) 不在有效地图内，无法查找附近载荷。"; return false; }
            if (float.IsNaN(radius) || float.IsInfinity(radius) || radius < 0f) { reason = $"搜索半径无效（{radius}）；需为有限非负数。"; return false; }

            // 把地图物品投影为纯候选；禁用标记照常采集（默认不参与筛选，仅用于原因/诊断）。
            Faction? player = Faction.OfPlayer;
            List<Thing> all = map.listerThings.AllThings;
            var candidates = new List<PayloadSearchCandidate>();
            var byId = new Dictionary<int, Thing>();
            for (int i = 0; i < all.Count; i++)
            {
                Thing t = all[i];
                if (t == null || t.def == null) continue;
                // 只保留目标类型与其它任务载荷：普通物资不进入候选，也不污染原因。
                if (t.def.defName != defName && !PayloadCatalog.IsAllowed(t.def.defName)) continue;
                bool forbidden = t.Spawned && player != null && t.IsForbidden(player);
                candidates.Add(new PayloadSearchCandidate(t.thingIDNumber, t.Position.x, t.Position.z, t.def.defName,
                    t.Spawned, t.Destroyed, forbidden, HeldElsewhere(t), t.stackCount));
                byId[t.thingIDNumber] = t;
            }
            PayloadSearchResult result = PayloadSearchRules.SelectNearest(candidates, new PayloadSearchQuery
            {
                CenterX = cell.x, CenterZ = cell.z, Radius = radius, DefName = defName, RespectForbidden = respectForbidden
            });
            if (!result.Found) { reason = result.FailureReason; return false; }
            if (!byId.TryGetValue(result.Selected.ThingId, out Thing? best) || best == null)
            {
                reason = $"选中的载荷 #{result.Selected.ThingId} 已不在附近地图上，请重试。";
                return false;
            }
            return TryLoad(best, out reason);
        }

        /// <summary>按工位占用矩形中心（或交互格）搜索最近载荷并装入；默认忽略玩家禁用。</summary>
        public bool TryLoadFromNearbyPad(string defName, float radius, out string reason)
            => TryLoadFromNearbyPad(defName, radius, useInteractionCell: false, respectForbidden: false, out reason);

        public bool TryLoadFromNearbyPad(string defName, float radius, bool useInteractionCell, bool respectForbidden, out string reason)
        {
            reason = "";
            Thing? pad = parent;
            if (pad == null) { reason = "载荷清单未挂在工位上（parent 为空），无法按工位位置查找附近载荷。"; return false; }
            Map? map = pad.Map;
            if (map == null) { reason = "工位当前不在地图上，无法查找附近载荷。"; return false; }
            IntVec3 center = PadSearchCenter(pad, useInteractionCell);
            if (!center.IsValid) { reason = "工位占用矩形/交互格无效，无法查找附近载荷。"; return false; }
            return TryLoadFromNearby(map, center, radius, defName, respectForbidden, out reason);
        }

        /// <summary>
        /// 准备发射时自动装入科学实验载荷（供 LaunchCoordinator.TryBeginCountdown 在清单为空时调用）：
        /// · 清单为空：按工位占用矩形中心、默认 30 格、忽略玩家禁用，找最近科学件并装入；
        /// · 已有科学件：返回 true（无需重复装入）；
        /// · 已有其它载荷：返回 false 且绝不自动替换（错误载荷由 Validate 报 payload-mismatch / 玩家先卸下）；
        /// · InFlight/Lost/Recovered：返回 false，不改清单。
        /// </summary>
        public bool TryAutoLoadScienceForLaunch(out string reason)
            => TryAutoLoadScienceForLaunch(PayloadSearchRules.DefaultPadSearchRadius, useInteractionCell: false, respectForbidden: false, out reason);

        public bool TryAutoLoadScienceForLaunch(float radius, bool useInteractionCell, bool respectForbidden, out string reason)
        {
            reason = "";
            if (status == PayloadManifestStatus.InFlight) { reason = "载荷已随箭起飞（InFlight），不能自动装载。"; return false; }
            if (status == PayloadManifestStatus.Lost) { reason = "载荷已丢失（Lost），不能自动装载。"; return false; }
            if (status == PayloadManifestStatus.Recovered) { reason = "载荷已回收（Recovered），不能自动装载。"; return false; }
            if (Count > 0 || status == PayloadManifestStatus.Loaded)
            {
                if (HasDef(PayloadCatalog.ScienceDefName))
                {
                    reason = "清单已装有科学实验载荷，无需自动装载。";
                    return true;
                }
                var names = new List<string>();
                foreach (Thing t in Items)
                    if (t?.def != null) names.Add(t.def.defName);
                reason = $"清单已装载其它载荷（{(names.Count > 0 ? string.Join("、", names) : "未知")}），不会自动替换为科学实验载荷（{PayloadCatalog.ScienceDefName}）；请先卸下再重试。";
                return false;
            }
            bool ok = TryLoadFromNearbyPad(PayloadCatalog.ScienceDefName, radius, useInteractionCell, respectForbidden, out string searchReason);
            reason = ok ? $"已自动装入科学实验载荷（{PayloadCatalog.ScienceDefName}）。" : searchReason;
            return ok;
        }

        /// <summary>
        /// 下一次飞行前复位：仅 Recovered / Lost 会清空残留引用并置 Empty；Empty 幂等成功；
        /// Loaded 拒绝（不得清除已装载荷）；InFlight 拒绝（须先由调用方确认飞行终结并调用 ArchiveAfterFlightSettled）。
        /// 只清引用、不销毁实物（Recovered 的实物已在地图；Lost 的实物已在 TryMarkLost 中销毁）。
        /// </summary>
        public bool TryResetForNextFlight(out string reason)
        {
            if (!PayloadRules.CanResetForNextFlight(status, out reason)) return false;
            recoveryLaunchId = recoveryStarted = -1;
            if (status == PayloadManifestStatus.Empty) return true; // 幂等：已经是空清单
            PayloadManifestStatus previous = status;
            int cleared = Contents.Count + flightItems.Count;
            Contents.Clear();
            flightItems.Clear();
            status = PayloadManifestStatus.Empty;
            reason = $"清单已复位为 Empty（{previous} → Empty，清理残留引用 {cleared} 件；不销毁任何实物）。";
            return true;
        }

        /// <summary>
        /// 飞行终结归档（调用方明确表示本次飞行已终结，如 FlightObserver 入轨结算）：
        /// 仅 InFlight 会把 flightItems 清空并置 Empty（不销毁实物；任务/掉落记录由 LaunchRecord 保留）；
        /// Empty 幂等成功；Loaded 拒绝（保护已装载荷）；Recovered/Lost 指路 TryResetForNextFlight。
        /// </summary>
        public bool ArchiveAfterFlightSettled(out string reason)
        {
            if (!PayloadRules.CanArchiveAfterFlightSettled(status, out reason)) return false;
            if (status == PayloadManifestStatus.Empty) return true; // 幂等：已经归档/为空
            var names = new List<string>();
            int cleared = 0;
            foreach (Thing t in flightItems)
            {
                if (t == null) continue;
                cleared++;
                if (t.def != null) names.Add(t.def.defName);
            }
            foreach (Thing t in Contents)
            {
                if (t == null) continue;
                cleared++;
                if (t.def != null) names.Add(t.def.defName);
            }
            flightItems.Clear();
            Contents.Clear();
            status = PayloadManifestStatus.Empty;
            string what = names.Count > 0 ? $"（{string.Join("、", names)} × {cleared}）" : "";
            reason = $"本次飞行已终结，清单归档复位为 Empty{what}；不销毁实物，任务/掉落记录由 LaunchRecord 保留。";
            return true;
        }

        /// <summary>从清单取出载荷（不生成到地图；调用方自行放置）。仅 Loaded 可用。</summary>
        public bool TryUnload(out Thing? item, out string reason)
        {
            item = null;
            if (parent?.Spawned == true && !Prefs.DevMode) { reason = UI.FlightDesk.T("CrewUnload"); return false; }
            if (!PayloadRules.CanUnload(status, Contents.Count, out reason)) return false;
            Thing? first = null;
            foreach (Thing t in Contents) if (t != null) { first = t; break; }
            if (first == null) { reason = "清单为空。"; return false; }
            if (!Contents.Remove(first)) { reason = "清单拒绝移除该载荷。"; return false; }
            item = first;
            status = Contents.Count > 0 ? PayloadManifestStatus.Loaded : PayloadManifestStatus.Empty;
            reason = "";
            return true;
        }

        /// <summary>把载荷卸回地图（原子：放置成功才移除；失败留在容器内）。仅 Loaded 可用。</summary>
        public bool TryUnloadToCell(IntVec3 cell, Map? map, out string reason, Pawn? worker = null)
        {
            if (worker != null ? worker.jobs.curDriver is not Ground.JobDriver_GroundCrew crew ||
                !crew.CanCommit(parent, Ground.GroundTask.Unload) || cell != worker.Position || map != worker.Map :
                parent?.Spawned == true && !Prefs.DevMode)
            { reason = UI.FlightDesk.T("CrewUnload"); return false; }
            reason = "";
            if (!PayloadRules.CanUnload(status, Contents.Count, out reason)) return false;
            if (map == null || !cell.IsValid || !cell.InBounds(map)) { reason = "目标格子/地图无效，无法卸下载荷。"; return false; }
            int chosen = worker?.jobs.curDriver is Ground.JobDriver_GroundCrew driver
                ? driver.Order?.service.unloadThingId ?? -1 : -1;
            Thing? first = null;
            foreach (Thing t in Contents)
                if (t != null && (chosen < 0 || t.thingIDNumber == chosen)) { first = t; break; }
            if (first == null) { reason = "清单为空。"; return false; }
            bool dropped;
            try { dropped = Contents.TryDrop(first, cell, map, ThingPlaceMode.Near, out _); }
            catch (Exception e) { reason = "卸载放置异常：" + e.Message; return false; }
            if (!dropped) { reason = "目标位置附近无法放置载荷；载荷仍在清单中。"; return false; }
            status = Contents.Count > 0 ? PayloadManifestStatus.Loaded : PayloadManifestStatus.Empty;
            reason = "";
            return true;
        }

        /// <summary>起飞转移：同一批实物从 contents 移到飞行清单（flightItems），不复制；状态 Loaded → InFlight。</summary>
        public bool TryTakeForLaunch(out List<Thing> items, out string reason)
        {
            items = new List<Thing>();
            if (!PayloadRules.CanTakeForLaunch(status, Contents.Count, out reason)) return false;
            var taken = new List<Thing>();
            foreach (Thing t in Contents) if (t != null) taken.Add(t);
            if (taken.Count == 0) { reason = "清单为空。"; return false; }
            foreach (Thing t in taken)
            {
                if (!Contents.Remove(t)) { reason = $"无法从清单移除「{t.LabelShort}」以转入飞行清单。"; return false; }
                flightItems.Add(t);
                items.Add(t);
            }
            status = PayloadManifestStatus.InFlight;
            reason = "";
            return true;
        }

        /// <summary>飞行载荷丢失：销毁飞行清单（唯一归属；不复制、不落回地面）。仅 InFlight 可用。</summary>
        public bool TryMarkLost()
        {
            if (!PayloadRules.CanMarkLost(status, flightItems.Count, out _)) return false;
            foreach (Thing t in flightItems)
            {
                if (t == null) continue;
                try { if (!t.Destroyed) t.Destroy(DestroyMode.Vanish); }
                catch (Exception e) { Log.Warning("[NFexp·载荷] 标记丢失时销毁实物异常：" + e.Message); }
            }
            flightItems.Clear();
            recoveryLaunchId = recoveryStarted = -1;
            status = PayloadManifestStatus.Lost;
            return true;
        }

        /// <summary>回收：把飞行清单放回地图（全部成功才置 Recovered；失败的留在飞行清单并明确拒绝）。</summary>
        public bool TryRecoverToMap(Map? map, IntVec3 cell, out string reason, Pawn? worker = null)
        {
            if (worker == null || worker.jobs.curDriver is not Ground.JobDriver_GroundCrew crew ||
                !crew.CanCommit(parent, Ground.GroundTask.Recover) || cell != worker.Position || map != worker.Map ||
                !ReadyForRecovery)
            { reason = UI.FlightDesk.T("Recover"); return false; }
            reason = "";
            if (!PayloadRules.CanRecover(status, flightItems.Count, out reason)) return false;
            if (map == null || !cell.IsValid || !cell.InBounds(map)) { reason = "回收目标地图/格子无效。"; return false; }
            var remaining = new List<Thing>();
            var flight = Ground.AerospaceGroundService.Instance?.GetLaunch(recoveryLaunchId);
            foreach (Thing t in flightItems)
            {
                if (t == null || t.Destroyed) continue;
                bool ok;
                try { ok = GenPlace.TryPlaceThing(t, cell, map, ThingPlaceMode.Near, out _); }
                catch (Exception e) { Log.Warning("[NFexp·载荷] 回收放置异常：" + e.Message); ok = false; }
                if (ok) flight?.RecordRecovered(t.thingIDNumber);
                else remaining.Add(t);
            }
            flightItems = remaining;
            if (remaining.Count > 0)
            {
                reason = $"仍有 {remaining.Count} 件载荷未能放回地图（保留在飞行清单，未标记回收）。";
                return false;
            }
            status = PayloadManifestStatus.Recovered;
            reason = "";
            return true;
        }

        public override string CompInspectStringExtra()
        {
            return Count > 0 ? UI.FlightDesk.CargoNames(Items) : "";
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Deep.Look(ref contents, "nfPayloadContents", this);
            Scribe_Collections.Look(ref flightItems, "nfPayloadFlightItems", LookMode.Deep);
            Scribe_Values.Look(ref recoveryLaunchId, "nfRecoveryFlight", -1);
            Scribe_Values.Look(ref recoveryStarted, "nfRecoveryStarted", -1);
            Scribe_Values.Look(ref status, "nfPayloadStatus", PayloadManifestStatus.Empty);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                contents ??= new ThingOwner<Thing>(this, false, LookMode.Deep);
                flightItems ??= new List<Thing>();
                flightItems.RemoveAll(t => t == null);
            }
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            if (status == PayloadManifestStatus.InFlight)
            {
                // 飞行中的载荷不因地面工位被拆而落回地面：按丢失处理（唯一归属）。
                TryMarkLost();
            }
            else if (Contents.Count > 0)
            {
                if (previousMap != null && parent != null)
                {
                    if (!Contents.TryDropAll(parent.Position, previousMap, ThingPlaceMode.Near))
                    {
                        Log.Warning("[NFexp·载荷] 工位被毁时载荷无法放回地面，按丢失销毁：" + Count + " 件。");
                        Contents.ClearAndDestroyContents(DestroyMode.Vanish);
                        recoveryLaunchId = recoveryStarted = -1;
            status = PayloadManifestStatus.Lost;
                    }
                    else status = PayloadManifestStatus.Empty;
                }
                else
                {
                    Contents.ClearAndDestroyContents(DestroyMode.Vanish);
                    recoveryLaunchId = recoveryStarted = -1;
            status = PayloadManifestStatus.Lost;
                }
            }
            base.PostDestroy(mode, previousMap);
        }
    }
}
