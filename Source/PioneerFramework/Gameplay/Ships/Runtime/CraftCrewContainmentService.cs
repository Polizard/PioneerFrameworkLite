using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 无图载人容纳舱（真实容器）：保存真实 Pawn/Thing，不复制乘员清单；
    /// 与 CompTransporter 同构——用 ThingOwner&lt;Thing&gt;(this, false, LookMode.Deep) 持有并用 Scribe 随存档持久化。
    /// </summary>
    public sealed class CraftCrewHold : IExposable, IThingHolder
    {
        public int craftId = -1;
        public int capacity;
        public bool allowCargo = true;
        public bool explicitCapacity;
        public string boundMissionId = "";
        public ThingOwner<Thing> contents;

        public CraftCrewHold()
        {
            contents = new ThingOwner<Thing>(this, false, LookMode.Deep);
        }

        public CraftCrewHold(int craftId, int capacity) : this()
        {
            this.craftId = craftId;
            this.capacity = Math.Max(0, capacity);
        }

        public IThingHolder? ParentHolder => null;

        public ThingOwner GetDirectlyHeldThings() => contents;

        public void GetChildHolders(List<IThingHolder> outChildren)
            => ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, contents);

        public void ExposeData()
        {
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref capacity, "capacity", 0);
            Scribe_Values.Look(ref allowCargo, "allowCargo", true);
            Scribe_Values.Look(ref explicitCapacity, "explicitCapacity", false);
            Scribe_Values.Look(ref boundMissionId, "boundMissionId", "");
            Scribe_Deep.Look(ref contents, "contents", this);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                contents ??= new ThingOwner<Thing>(this, false, LookMode.Deep);
                boundMissionId ??= "";
                capacity = Math.Max(0, capacity);
            }
        }
    }

    /// <summary>无图容纳操作结果（Board/TryAdd/TryRemove/Unload/绑定任务）。</summary>
    public sealed class CrewContainmentResult
    {
        public bool success;
        public string code = "";
        public string message = "";
        public int craftId = -1;
        public int addedCount;
        public int removedCount;
        public int occupantCount;
        public int capacity;
        public string thingLabel = "";
        public Thing? thing;
        public List<string> reasons = new();
        public List<string> notes = new();

        public static CrewContainmentResult Fail(string code, string message)
            => new() { success = false, code = string.IsNullOrEmpty(code) ? CrewContainmentCodes.InvalidRequest : code, message = message ?? "", reasons = { message ?? "" } };
    }

    /// <summary>
    /// 无图载人容纳服务（阶段二 §2）：无 Map 载人艇/核心舱载荷可容纳真实 Pawn/Thing；
    /// 有独立地图的飞船走船坞/本地 Map 逻辑，本服务拒绝。
    /// 与原版运输舱/CompTransporter 的对应与限制：
    /// · 对应：ThingOwner 真实容器、随宿主存读档、乘员/物品一起移动、不复制清单；
    /// · 限制：不提供原版发射/落地流程；不要求船坞制造（无图载人艇由普通组装器制造）；
    ///   不回写任务系统，仅记录 boundMissionId 供任务/登舰查询；有图飞船不能借此绕过本地 Map 登舰。
    /// </summary>
    public sealed class CraftCrewContainmentService : GameComponent
    {
        private List<CraftCrewHold> holds = new();

        public CraftCrewContainmentService(Game game) { }

        public static CraftCrewContainmentService? Instance => Current.Game?.GetComponent<CraftCrewContainmentService>();

        public static CraftCrewContainmentService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftCrewContainmentService requires Current.Game.");
            CraftCrewContainmentService? service = game.GetComponent<CraftCrewContainmentService>();
            if (service == null)
            {
                service = new CraftCrewContainmentService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<CraftCrewHold> Holds => holds;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref holds, "craftCrewHolds", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                holds ??= new List<CraftCrewHold>();
                holds.RemoveAll(h => h == null);
            }
        }

        public override void StartedNewGame() => holds.Clear();

        public CraftCrewHold? FindHold(int craftId)
        {
            for (int i = 0; i < holds.Count; i++)
                if (holds[i] != null && holds[i].craftId == craftId) return holds[i];
            return null;
        }

        /// <summary>容量来自模块载荷记录（crewCapacity）与已安装 Part 的 crewCapacity 较大者；部署后仍保留模块容量记录。</summary>
        public float ResolveCrewCapacity(CraftRecord? craft)
        {
            if (craft == null) return 0f;
            float payloadCapacity = 0f;
            try { payloadCapacity = CraftDeploymentService.Instance?.FindPayload(craft.craftId)?.crewCapacity ?? 0f; } catch { payloadCapacity = 0f; }
            float partCapacity = 0f;
            if (craft.installedParts != null)
            {
                for (int i = 0; i < craft.installedParts.Count; i++)
                {
                    PartPlacement? part = craft.installedParts[i];
                    if (part == null || part.cancelled || string.IsNullOrEmpty(part.defName)) continue;
                    ShipPartDef? def = null;
                    try { def = DefDatabase<ShipPartDef>.GetNamedSilentFail(part.defName); } catch { }
                    if (def != null && def.crewCapacity > 0f) partCapacity += def.crewCapacity;
                }
            }
            return Math.Max(Math.Max(0f, payloadCapacity), Math.Max(0f, partCapacity));
        }

        /// <summary>取或建容纳舱；capacityOverride 用于子模组/调试夹具显式指定容量（持久化 explicitCapacity）。</summary>
        public CraftCrewHold EnsureHold(int craftId, int? capacityOverride = null)
        {
            CraftCrewHold? hold = FindHold(craftId);
            if (hold == null)
            {
                int capacity = capacityOverride ?? CrewContainmentRules.CapacityOf(ResolveCrewCapacity(CraftRegistry.Instance?.Get(craftId)));
                hold = new CraftCrewHold(craftId, capacity);
                holds.Add(hold);
            }
            if (capacityOverride.HasValue)
            {
                hold.capacity = Math.Max(0, capacityOverride.Value);
                hold.explicitCapacity = true;
            }
            return hold;
        }

        private int EffectiveCapacity(CraftRecord craft, CraftCrewHold hold, out float crewCapacityForRule)
        {
            if (hold.explicitCapacity)
            {
                crewCapacityForRule = hold.capacity;
                return Math.Max(0, hold.capacity);
            }
            float resolved = ResolveCrewCapacity(craft);
            if (resolved <= 0f && hold.capacity > 0) resolved = hold.capacity;
            crewCapacityForRule = resolved;
            int cap = CrewContainmentRules.CapacityOf(resolved);
            hold.capacity = cap;
            return cap;
        }

        private static bool IsOperational(CraftState state)
            => state != CraftState.Destroyed && state != CraftState.Merged && state != CraftState.Designing && state != CraftState.UnderConstruction;

        public int CountHeldObjects(int craftId)
        {
            CraftCrewHold? hold = FindHold(craftId);
            return hold?.contents?.Count ?? 0;
        }

        public List<Thing> GetContents(int craftId)
        {
            var list = new List<Thing>();
            CraftCrewHold? hold = FindHold(craftId);
            if (hold?.contents == null) return list;
            foreach (Thing t in hold.contents) if (t != null) list.Add(t);
            return list;
        }

        /// <summary>UI 列表面板用：返回所有已存在容纳舱的状态快照（只读，按 craftId 升序）。</summary>
        public List<CrewContainmentStatus> GetAllStatuses()
        {
            var list = new List<CrewContainmentStatus>();
            for (int i = 0; i < holds.Count; i++)
            {
                CraftCrewHold h = holds[i];
                if (h == null) continue;
                list.Add(GetStatus(h.craftId));
            }
            list.Sort((a, b) => a.craftId.CompareTo(b.craftId));
            return list;
        }

        /// <summary>只读状态快照（容量/已容纳 Pawn 与物品/登舰路径/绑定任务）。</summary>
        public CrewContainmentStatus GetStatus(int craftId)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            CraftCrewHold? hold = FindHold(craftId);
            var status = new CrewContainmentStatus { craftId = craftId, craftExists = craft != null };
            if (craft == null) { status.summary = $"找不到航天器 #{craftId}。"; return status; }
            status.hasMap = craft.mapId >= 0;
            status.crewCapacity = ResolveCrewCapacity(craft);
            if (hold != null)
            {
                status.capacity = hold.explicitCapacity ? hold.capacity : (status.crewCapacity > 0f ? CrewContainmentRules.CapacityOf(status.crewCapacity) : hold.capacity);
                status.boundMissionId = hold.boundMissionId ?? "";
                if (hold.contents != null)
                {
                    foreach (Thing t in hold.contents)
                    {
                        if (t == null) continue;
                        if (t is Pawn) status.occupantPawns++;
                        else { status.occupantThings++; status.cargoStacks++; }
                    }
                }
            }
            else
            {
                status.capacity = CrewContainmentRules.CapacityOf(status.crewCapacity);
            }
            status.boardingPath = CrewContainmentRules.BoardingPath(status.hasMap, status.crewCapacity);
            status.canBoard = CrewContainmentRules.CanAdd(status.hasMap, status.crewCapacity, status.occupantPawns, 1, false, false).allowed
                || CrewContainmentRules.CanAdd(status.hasMap, status.crewCapacity, status.occupantPawns, 0, true, hold?.allowCargo ?? true).allowed;
            status.canUnload = status.occupantPawns + status.occupantThings > 0;
            status.summary = $"#{craftId}「{craft.name}」：{CrewContainmentRules.DescribeBoardingPath(status.hasMap, status.crewCapacity)} 容量 {status.capacity}，已容纳 {status.occupantPawns} 人 / {status.occupantThings} 件物品"
                + (string.IsNullOrEmpty(status.boundMissionId) ? "" : $"，绑定任务 {status.boundMissionId}") + "。";
            return status;
        }

        /// <summary>
        /// 尝试把真实 Thing/Pawn 放入无图容纳舱（保留同一对象；若已在地图上则先 DeSpawn）。
        /// count &lt; 0 = 整堆；count &gt; 0 且小于堆叠数时拆出该数量（原堆余量放回原地图）。
        /// 拒绝条件：有独立地图（走船坞/本地 Map）、无乘员容量、容量已满、容器拒绝、对象无效。
        /// </summary>
        public CrewContainmentResult TryAdd(int craftId, Thing? thing, int count = -1)
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (Current.Game == null || registry == null) return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, "不在游戏内或缺少船籍表。");
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null) return CrewContainmentResult.Fail(CrewContainmentCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            if (!IsOperational(craft.state)) return CrewContainmentResult.Fail(CrewContainmentCodes.CraftNotOperational, $"航天器 #{craftId} 当前不可作业（未完工/已销毁/已并入）。");
            if (thing == null) return CrewContainmentResult.Fail(CrewContainmentCodes.InvalidThing, "没有可容纳的对象（null）。");
            if (thing.Destroyed) return CrewContainmentResult.Fail(CrewContainmentCodes.InvalidThing, $"对象「{LabelOf(thing)}」已销毁。");
            if (count == 0) return CrewContainmentResult.Fail(CrewContainmentCodes.InvalidThing, "容纳数量不能为 0。");
            if (count > 0 && count > thing.stackCount) return CrewContainmentResult.Fail(CrewContainmentCodes.InvalidThing, $"请求容纳 {count} 个，但「{LabelOf(thing)}」只有 {thing.stackCount} 个。");
            if (thing is Pawn && count > 1) return CrewContainmentResult.Fail(CrewContainmentCodes.InvalidThing, "Pawn 不能按堆叠数量容纳（每个 Pawn 占 1 人容量）。");

            CraftCrewHold hold = EnsureHold(craftId);
            int capacity = EffectiveCapacity(craft, hold, out float crewCapacityForRule);
            int pawns = hold.contents.OfType<Pawn>().Count();
            bool isPawn = thing is Pawn;
            int incomingPawns = isPawn ? (count < 0 ? 1 : count) : 0;
            CrewContainmentDecision decision = CrewContainmentRules.CanAdd(craft.mapId >= 0, crewCapacityForRule, pawns, incomingPawns, !isPawn, hold.allowCargo);
            if (!decision.allowed)
            {
                return new CrewContainmentResult
                {
                    success = false, code = decision.code, message = decision.message, craftId = craftId,
                    capacity = capacity, occupantCount = pawns, thingLabel = LabelOf(thing) ?? "", thing = thing,
                    reasons = { decision.message }
                };
            }

            bool wasSpawned = thing.Spawned;
            Map? oldMap = wasSpawned ? thing.Map : null;
            IntVec3 oldPos = wasSpawned ? thing.Position : default;
            Rot4 oldRot = wasSpawned ? thing.Rotation : Rot4.North;
            if (wasSpawned && oldMap == null) return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, "对象已生成但地图为空，无法安全容纳。");

            bool partial = count > 0 && count < thing.stackCount;
            Thing? split = null;
            Thing toAdd = thing;
            var notes = new List<string>();
            try
            {
                if (wasSpawned) thing.DeSpawn(DestroyMode.Vanish);
                if (partial)
                {
                    split = thing.SplitOff(count);
                    if (split == null) throw new InvalidOperationException("无法拆分堆叠。");
                    toAdd = split;
                }
                bool added;
                try { added = hold.contents.TryAdd(toAdd, false); }
                catch { added = false; }
                if (!added)
                {
                    // 回滚：拆分先并回，再把原对象放回地图。
                    if (split != null)
                    {
                        try { thing.TryAbsorbStack(split, true); } catch { }
                    }
                    if (wasSpawned && oldMap != null && !thing.Spawned && !thing.Destroyed)
                    {
                        try { GenSpawn.Spawn(thing, oldPos, oldMap, oldRot); } catch { }
                    }
                    return CrewContainmentResult.Fail(CrewContainmentCodes.InvalidThing, $"容纳容器拒绝加入「{LabelOf(thing)}」（可能已被其他容器持有）。");
                }
                // 部分容纳：原堆叠余量放回原地图（若原本在地图上）。
                if (partial && wasSpawned && oldMap != null && !thing.Spawned && !thing.Destroyed)
                {
                    bool placed = false;
                    try { placed = GenPlace.TryPlaceThing(thing, oldPos, oldMap, ThingPlaceMode.Near, out _); } catch { placed = false; }
                    if (!placed) notes.Add($"部分容纳后，剩余堆叠未能放回地图（{LabelOf(thing)}×{thing.stackCount}，仍在原处由调用方处理）。");
                }
                int addedCount = toAdd.stackCount;
                int occupants = hold.contents.OfType<Pawn>().Count();
                var ok = new CrewContainmentResult
                {
                    success = true, code = CrewContainmentCodes.Ok, craftId = craftId,
                    addedCount = addedCount, occupantCount = occupants, capacity = capacity,
                    thingLabel = LabelOf(thing) ?? "", thing = toAdd,
                    message = $"已容纳「{LabelOf(thing)}」×{addedCount} 到 #{craftId}「{craft.name}」的无图容纳舱（乘员 {occupants} / {capacity}，容器共 {hold.contents.Count} 项）。",
                    notes = notes
                };
                return ok;
            }
            catch (Exception e)
            {
                // 异常回滚：尽量恢复原对象位置与未拆分状态。
                try
                {
                    if (toAdd != null && hold.contents.Contains(toAdd)) hold.contents.Remove(toAdd);
                    if (split != null && split != thing) { try { thing.TryAbsorbStack(split, true); } catch { } }
                    if (wasSpawned && oldMap != null && !thing.Spawned && !thing.Destroyed) GenSpawn.Spawn(thing, oldPos, oldMap, oldRot);
                }
                catch { }
                return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, "容纳失败，已尝试回滚：" + e.Message);
            }
        }

        /// <summary>Board = TryAdd 的登舰语义别名（真实 Pawn/Thing 纳入 ThingOwner）。</summary>
        public CrewContainmentResult Board(int craftId, Thing? thing, int count = -1) => TryAdd(craftId, thing, count);

        /// <summary>
        /// 读取显示名时不让名称派生异常（例如测试/模组尚未初始化 Pawn 的 KindLabel）破坏已成功的容纳结果；
        /// 回退到 Def label / defName / 类型名；只影响文案，不影响容器中的真实对象。
        /// </summary>
        private static string LabelOf(Thing? thing)
        {
            if (thing == null) return "对象";
            try
            {
                string label = thing.LabelShort;
                if (!string.IsNullOrEmpty(label)) return label;
            }
            catch { }
            try
            {
                string label = thing.def?.label ?? "";
                if (!string.IsNullOrEmpty(label)) return label;
            }
            catch { }
            return thing.def?.defName ?? thing.GetType().Name;
        }

        /// <summary>从容器取出一个真实对象（不自动放回地图；调用方随后自行放置/转运）。返回在 thing 字段。
        /// 若拆分过/合并过，thing.stackCount 反映取出的数量。对象不在容器中时明确拒绝。</summary>
        public CrewContainmentResult TryRemove(int craftId, Thing? thing)
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (Current.Game == null || registry == null) return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, "不在游戏内或缺少船籍表。");
            CraftCrewHold? hold = FindHold(craftId);
            if (hold?.contents == null) return CrewContainmentResult.Fail(CrewContainmentCodes.Empty, $"航天器 #{craftId} 没有无图容纳舱或为空。");
            if (thing == null) return CrewContainmentResult.Fail(CrewContainmentCodes.InvalidThing, "没有可移除的对象（null）。");
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null) return CrewContainmentResult.Fail(CrewContainmentCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            if (craft.mapId >= 0)
                return CrewContainmentResult.Fail(CrewContainmentCodes.HasMap, $"航天器 #{craftId} 已有独立地图：乘员走本地 Map 流程，不使用无图容纳。");
            int total = hold.contents.Count;
            CrewContainmentDecision can = CrewContainmentRules.CanRemove(false, Math.Max(1f, hold.capacity), total, 1);
            if (!can.allowed && can.code != CrewContainmentCodes.HasMap) return CrewContainmentResult.Fail(can.code, can.message);
            if (!hold.contents.Contains(thing))
                return CrewContainmentResult.Fail(CrewContainmentCodes.NotFound, $"容纳舱里没有「{LabelOf(thing)}」。");
            int removedCount = thing.stackCount;
            bool removed;
            try { removed = hold.contents.Remove(thing); } catch { removed = false; }
            if (!removed) return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, $"容器拒绝移除「{LabelOf(thing)}」。");
            int occupants = hold.contents.OfType<Pawn>().Count();
            return new CrewContainmentResult
            {
                success = true, code = CrewContainmentCodes.Ok, craftId = craftId,
                removedCount = removedCount, occupantCount = occupants, capacity = hold.capacity,
                thingLabel = LabelOf(thing) ?? "", thing = thing,
                message = $"已从 #{craftId} 的无图容纳舱取出「{LabelOf(thing)}」×{removedCount}（乘员 {occupants} / {hold.capacity}，容器剩 {hold.contents.Count} 项）。对象保持未生成状态，由调用方放置。"
            };
        }

        /// <summary>
        /// 卸载全部内容到目标地图（真实 GenSpawn/GenPlace；Pawn 生成在附近可站立格）。
        /// 全部放置成功才 success=true；有失败时报告 partial/WorldError 并忠实列出未放回项，不伪报成功。
        /// </summary>
        public CrewContainmentResult Unload(int craftId, Map? targetMap, IntVec3 cell)
        {
            var result = new CrewContainmentResult { craftId = craftId };
            if (Current.Game == null) return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, "不在游戏内，无法卸载。");
            CraftCrewHold? hold = FindHold(craftId);
            if (hold?.contents == null || hold.contents.Count == 0)
                return CrewContainmentResult.Fail(CrewContainmentCodes.Empty, $"航天器 #{craftId} 的无图容纳舱是空的，没有可卸载对象。");
            if (targetMap == null) return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, "缺少卸载目标地图（无图容纳不能凭空把乘员放到太空）。");
            if (!cell.InBounds(targetMap)) return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, $"卸载目标格 ({cell.x},{cell.z}) 越界。");

            var snapshot = new List<Thing>();
            foreach (Thing t in hold.contents) if (t != null) snapshot.Add(t);
            int unloaded = 0, failed = 0;
            var failures = new List<string>();
            foreach (Thing t in snapshot)
            {
                if (t == null) continue;
                if (!hold.contents.Contains(t)) continue;
                int amount = t.stackCount;
                hold.contents.Remove(t);
                bool placed = false;
                try
                {
                    if (t is Pawn pawn)
                    {
                        IntVec3 spot = cell;
                        if (pawn.RaceProps != null && !spot.Standable(targetMap))
                        {
                            if (!CellFinder.TryFindRandomCellNear(cell, targetMap, 8, c => c.Standable(targetMap), out spot)) spot = cell;
                        }
                        GenSpawn.Spawn(pawn, spot, targetMap, Rot4.South);
                        placed = pawn.Spawned && pawn.Map == targetMap;
                    }
                    else
                    {
                        placed = GenPlace.TryPlaceThing(t, cell, targetMap, ThingPlaceMode.Near, out _);
                    }
                }
                catch { placed = false; }
                if (placed)
                {
                    unloaded += amount;
                }
                else
                {
                    failed++;
                    bool readded = false;
                    try { readded = hold.contents.TryAdd(t, false); } catch { readded = false; }
                    failures.Add(readded
                        ? $"未能放置「{LabelOf(t)}」，已放回容器。"
                        : $"未能放置「{LabelOf(t)}」，且放回容器失败（留在当前状态，需人工处理）。");
                }
            }
            result.addedCount = 0; result.removedCount = unloaded;
            result.capacity = hold.capacity;
            result.occupantCount = hold.contents.OfType<Pawn>().Count();
            result.notes.AddRange(failures);
            if (failed == 0)
            {
                result.success = true;
                result.code = CrewContainmentCodes.Ok;
                result.message = $"已把 #{craftId} 的 {snapshot.Count} 项内容全部卸载到地图 #{targetMap.uniqueID} ({cell.x},{cell.z})，共 {unloaded} 个对象。";
            }
            else if (unloaded > 0)
            {
                result.success = false;
                result.code = CrewContainmentCodes.Partial;
                result.message = $"部分卸载：已放置 {unloaded} 个对象，{failed} 项失败（未放回项见 notes）。";
                result.reasons.AddRange(failures);
            }
            else
            {
                result.success = false;
                result.code = CrewContainmentCodes.WorldError;
                result.message = $"卸载失败：{failed} 项都未能放置到地图 #{targetMap.uniqueID}。";
                result.reasons.AddRange(failures);
            }
            return result;
        }

        /// <summary>
        /// 绑定任务/登舰关系（只记录任务号；不复制乘员清单）。只有无图载人艇可绑定；
        /// 有图飞船按本地 Map 实际位置处理，本方法拒绝。发车/登舰判定用 CrewContainmentRules.EvaluateMissionBoarding。
        /// </summary>
        public CrewContainmentResult BindMission(int craftId, string missionId)
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (Current.Game == null || registry == null) return CrewContainmentResult.Fail(CrewContainmentCodes.WorldError, "不在游戏内或缺少船籍表。");
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null) return CrewContainmentResult.Fail(CrewContainmentCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            CraftCrewHold hold = EnsureHold(craftId);
            EffectiveCapacity(craft, hold, out float crewCapacityForRule);
            int pawns = hold.contents.OfType<Pawn>().Count();
            CrewContainmentDecision decision = CrewContainmentRules.EvaluateMissionBoarding(craft.mapId >= 0, crewCapacityForRule, pawns);
            if (!decision.allowed) return CrewContainmentResult.Fail(decision.code, decision.message);
            hold.boundMissionId = missionId ?? "";
            return new CrewContainmentResult
            {
                success = true, code = CrewContainmentCodes.Ok, craftId = craftId, occupantCount = pawns, capacity = hold.capacity,
                message = string.IsNullOrEmpty(hold.boundMissionId)
                    ? $"已清除 #{craftId} 的绑定任务。"
                    : $"已把 #{craftId}「{craft.name}」绑定到任务 `{hold.boundMissionId}`（实际在舱乘员 {pawns}，不复制清单）。"
            };
        }

        public CrewContainmentResult ClearMission(int craftId) => BindMission(craftId, "");
    }
}
