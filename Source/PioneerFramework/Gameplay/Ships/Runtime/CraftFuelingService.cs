using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>单个储罐的存档镜像（FuelTankRecord 是纯核类型，不依赖 Scribe；运行时用本类持久化）。</summary>
    public sealed class FuelTankSave : IExposable
    {
        public string partId = "";
        public string partDefName = "";
        public string propellantDefName = "";
        public int stageId = -1;
        public bool isPayload;
        public bool isManual;
        public float capacityKg;
        public float actualKg;
        public bool targetOverridden;
        public float targetKg;

        public void ExposeData()
        {
            Scribe_Values.Look(ref partId, "partId", "");
            Scribe_Values.Look(ref partDefName, "partDefName", "");
            Scribe_Values.Look(ref propellantDefName, "propellantDefName", "");
            Scribe_Values.Look(ref stageId, "stageId", -1);
            Scribe_Values.Look(ref isPayload, "isPayload", false);
            Scribe_Values.Look(ref isManual, "isManual", false);
            Scribe_Values.Look(ref capacityKg, "capacityKg", 0f);
            Scribe_Values.Look(ref actualKg, "actualKg", 0f);
            Scribe_Values.Look(ref targetOverridden, "targetOverridden", false);
            Scribe_Values.Look(ref targetKg, "targetKg", 0f);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                partId ??= ""; partDefName ??= ""; propellantDefName ??= "";
                capacityKg = Math.Max(0f, capacityKg);
                actualKg = Math.Max(0f, actualKg);
            }
        }

        public static FuelTankSave From(FuelTankRecord r) => new()
        {
            partId = r.partId, partDefName = r.partDefName, propellantDefName = r.propellantDefName,
            stageId = r.stageId, isPayload = r.isPayload, isManual = r.isManual,
            capacityKg = r.capacityKg, actualKg = r.actualKg, targetOverridden = r.targetOverridden, targetKg = r.targetKg
        };

        public FuelTankRecord ToRecord() => new()
        {
            partId = partId ?? "", partDefName = partDefName ?? "", propellantDefName = propellantDefName ?? "",
            stageId = stageId, isPayload = isPayload, isManual = isManual, capacityKg = capacityKg, actualKg = actualKg,
            targetOverridden = targetOverridden, targetKg = targetKg
        };
    }

    /// <summary>单艘航天器燃料账本的存档镜像。</summary>
    public sealed class FuelCraftSave : IExposable
    {
        public int craftId = -1;
        public List<FuelTankSave> tanks = new();

        public void ExposeData()
        {
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Collections.Look(ref tanks, "tanks", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                tanks ??= new List<FuelTankSave>();
                tanks.RemoveAll(t => t == null);
            }
        }

        public static FuelCraftSave From(FuelCraftRecord r)
        {
            var save = new FuelCraftSave { craftId = r.craftId };
            foreach (FuelTankRecord t in r.tanks) if (t != null) save.tanks.Add(FuelTankSave.From(t));
            return save;
        }

        public FuelCraftRecord ToRecord()
        {
            var record = new FuelCraftRecord { craftId = craftId };
            if (tanks != null) foreach (FuelTankSave t in tanks) if (t != null) record.tanks.Add(t.ToRecord());
            return record;
        }
    }

    /// <summary>
    /// 加注运行时服务（阶段二 §2 加注；与制造分开）。
    /// · 默认目标 = 加满；可按整船/级(stageId)/载荷/单个 Part 调整目标；实际燃料记录在账本里并与真实储罐同步；
    /// · 工质/设施/作业由子模组 ICraftFuelingRule 提供；全部规则允许才执行实际加注；没有规则时不伪造能力限制（备注说明）；
    /// · 推荐加注量只读（IRecommendedFuelProvider），绝不自动改目标/自动加注；
    /// · 性能/发射读 GetActualFuel / ComputePerformanceInput / ApplyActualFuelToContributions / TryApplyToRocketDesignSpec。
    /// 边界：真实 Pawn/物品搬运不在加注里；基础玩法不消耗原版物品/不产生工质，工质来源与作业由子模组规则/任务处理。
    /// </summary>
    public sealed class CraftFuelingService : GameComponent
    {
        private List<FuelCraftRecord> records = new();
        private List<FuelCraftSave> saves = new();

        public CraftFuelingService(Game game) { }

        public static CraftFuelingService? Instance => Current.Game?.GetComponent<CraftFuelingService>();

        public static CraftFuelingService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftFuelingService requires Current.Game.");
            CraftFuelingService? service = game.GetComponent<CraftFuelingService>();
            if (service == null)
            {
                service = new CraftFuelingService(game);
                game.components.Add(service);
            }
            return service;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                saves = new List<FuelCraftSave>();
                foreach (FuelCraftRecord r in records) if (r != null) saves.Add(FuelCraftSave.From(r));
            }
            Scribe_Collections.Look(ref saves, "craftFuelRecords", LookMode.Deep);
            // 在 LoadingVars 就读回账本（真实读档随后还有 PostLoadInit；测试的简化读取只到 LoadingVars）。
            if (Scribe.mode == LoadSaveMode.PostLoadInit || Scribe.mode == LoadSaveMode.LoadingVars)
            {
                saves ??= new List<FuelCraftSave>();
                saves.RemoveAll(s => s == null);
                records = new List<FuelCraftRecord>();
                foreach (FuelCraftSave s in saves) if (s != null) records.Add(s.ToRecord());
            }
        }

        public override void StartedNewGame()
        {
            records.Clear();
            saves.Clear();
        }

        // ── 账本读写 ────────────────────────────────────────────────────────

        private FuelCraftRecord GetOrCreateRecord(int craftId)
        {
            for (int i = 0; i < records.Count; i++)
                if (records[i] != null && records[i].craftId == craftId) return records[i];
            var record = new FuelCraftRecord { craftId = craftId };
            records.Add(record);
            return record;
        }

        /// <summary>只读副本（含目标/实际/容量）；不存在返回 false。</summary>
        public bool TryGetRecord(int craftId, out FuelCraftRecord record)
        {
            FuelCraftRecord? existing = null;
            for (int i = 0; i < records.Count; i++)
                if (records[i] != null && records[i].craftId == craftId) { existing = records[i]; break; }
            record = existing?.Clone() ?? new FuelCraftRecord { craftId = craftId };
            return existing != null;
        }

        /// <summary>移除某船的燃料账本（仅测试/清理；不影响地图储罐实物）。</summary>
        public bool RemoveRecord(int craftId) => records.RemoveAll(r => r != null && r.craftId == craftId) > 0;

        /// <summary>
        /// T8：新造安装件储罐的初始实量。船坞新建（shipyardId≥0）或仍在建的船从**空量**开始，
        /// 实际交付/加注量以账本已登记的 reused 实量为准，不按 Def.tankInitialKg 凭空满罐；
        /// 其他既有路径（地面成品/预制载荷）保持原 tankInitialKg 口径。
        /// </summary>
        private static float InitialTankActualKg(CraftRecord craft, ShipPartDef def, float capacityKg)
        {
            if (def == null) return 0f;
            if (craft != null && (craft.shipyardId >= 0 || craft.state == CraftState.UnderConstruction)) return 0f;
            return Math.Clamp(def.tankInitialKg, 0f, Math.Max(0f, capacityKg));
        }

        /// <summary>
        /// 用运行时实体上的真实储罐质量回写账本（C 站体实罐/离坞船的实体罐）：
        /// 按已装件里 def.tankCapacityKg&gt;0 的件与实体 Parts 中的 tank 件一一对应（顺序一致、工质/容量必须相符），
        /// 任一不匹配即失败（返回 false 且不写半个账本），不允许静默回退到旧值。
        /// </summary>
        public bool SyncFromRuntimeEntity(int craftId, out string message)
        {
            message = "";
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? craft = registry?.Get(craftId);
            if (craft == null) { message = $"找不到航天器 #{craftId}。"; return false; }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { message = "缺少 SpaceGameComp，无法核对运行时实体储罐。"; return false; }
            SpaceEntity? entity = craft.entityId >= 0 ? sg.GetEntityById(craft.entityId) : null;
            if (entity == null)
            {
                int departedEntityId = ShipyardLeaveDockService.Instance != null
                    ? ShipyardLeaveDockService.Instance.FindDeparture(craftId)?.entityId ?? -1 : -1;
                if (departedEntityId >= 0) entity = sg.GetEntityById(departedEntityId);
            }
            if (entity == null) { message = $"航天器 #{craftId} 没有可核对的运行时实体。"; return false; }
            FuelCraftRecord? record = SyncTanks(craftId);
            if (record == null) { message = $"找不到航天器 #{craftId} 的燃料账本。"; return false; }

            var installedTanks = new List<(string instanceId, int stageId, string propellant, float capacityKg)>();
            if (craft.installedParts != null)
            {
                for (int i = 0; i < craft.installedParts.Count; i++)
                {
                    PartPlacement? part = craft.installedParts[i];
                    if (part == null || part.cancelled || string.IsNullOrEmpty(part.defName)) continue;
                    ShipPartDef? def = null;
                    try { def = DefDatabase<ShipPartDef>.GetNamedSilentFail(part.defName); } catch { }
                    if (def == null || !(def.tankCapacityKg > 0f)) continue;
                    installedTanks.Add((part.instanceId, part.stageId, def.propellantDefName ?? "", Math.Max(0f, def.tankCapacityKg)));
                }
            }
            var entityTanks = new List<PropellantTankComponentData>();
            IReadOnlyList<SpacePart> parts = entity.PartsList;
            for (int i = 0; i < parts.Count; i++)
            {
                SpacePart? part = parts[i];
                if (part == null || part.isDestroyed) continue;
                PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
                if (tank == null || !(tank.capacityKg > 0.0)) continue;
                entityTanks.Add(tank);
            }
            if (installedTanks.Count == 0) { message = $"航天器 #{craftId} 没有已装件储罐可核对。"; return false; }
            if (installedTanks.Count != entityTanks.Count)
            {
                message = $"航天器 #{craftId} 的已装件储罐数 {installedTanks.Count} 与运行时实体罐数 {entityTanks.Count} 不一致，拒绝回写。";
                return false;
            }
            var updates = new List<(FuelTankRecord record, float actualKg)>(installedTanks.Count);
            for (int i = 0; i < installedTanks.Count; i++)
            {
                var inst = installedTanks[i];
                PropellantTankComponentData tank = entityTanks[i];
                if (Math.Abs(tank.capacityKg - inst.capacityKg) > 1e-3)
                {
                    message = $"储罐 #{i} 容量不一致：已装件 {inst.capacityKg:0.##} kg，实体 {tank.capacityKg:0.##} kg，拒绝回写。";
                    return false;
                }
                if (!string.IsNullOrEmpty(inst.propellant) && !string.IsNullOrEmpty(tank.propellantDefName)
                    && !string.Equals(inst.propellant, tank.propellantDefName, StringComparison.Ordinal))
                {
                    message = $"储罐 #{i} 工质不一致：已装件 {inst.propellant}，实体 {tank.propellantDefName}，拒绝回写。";
                    return false;
                }
                FuelTankRecord? target = record.tanks.Find(t => t != null && !t.isPayload && t.partId == inst.instanceId && t.stageId == inst.stageId);
                if (target == null)
                {
                    message = $"燃料账缺少储罐 {inst.instanceId}（stage {inst.stageId}），拒绝回写。";
                    return false;
                }
                updates.Add((target, Math.Clamp((float)tank.massKg, 0f, Math.Max(0f, target.capacityKg))));
            }
            for (int i = 0; i < updates.Count; i++) updates[i].record.actualKg = updates[i].actualKg;
            FuelSummary summary = FuelingRules.Summarize(record);
            message = $"已按运行时实体回写 #{craftId} 的 {updates.Count} 个储罐：实际合计 {summary.totalActualKg:0.#} / 容量 {summary.totalCapacityKg:0.#} kg。";
            return true;
        }

        /// <summary>整份替换某船燃料账本快照（事务回滚/子模组恢复用；null 表示移除该船账本）。</summary>
        public bool RestoreRecord(int craftId, FuelCraftRecord? snapshot)
        {
            if (Current.Game == null) return false;
            records.RemoveAll(r => r != null && r.craftId == craftId);
            if (snapshot == null) return true;
            FuelCraftRecord copy = snapshot.Clone();
            copy.craftId = craftId;
            records.Add(copy);
            return true;
        }

        /// <summary>
        /// 扫描真实来源重建储罐清单：已安装 Part（ShipPartDef.tankCapacityKg）、地图归属格上的 CompPropellantTank、
        /// 未部署模块载荷的 payload 级容量；手动登记（isManual）的储罐保留。已有目标/实际值按 Key 保留。
        /// </summary>
        private FuelCraftRecord? SyncTanks(int craftId, List<string>? notes = null)
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return null;
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null) return null;
            FuelCraftRecord record = GetOrCreateRecord(craftId);
            var existing = new Dictionary<string, FuelTankRecord>(StringComparer.Ordinal);
            foreach (FuelTankRecord old in record.tanks)
            {
                if (old == null) continue;
                if (!existing.ContainsKey(old.Key)) existing[old.Key] = old;
            }
            var fresh = new List<FuelTankRecord>();
            var used = new HashSet<string>(StringComparer.Ordinal);

            // 1) 已安装 Part 的储罐（容量/工质来自 ShipPartDef；实际加注量记录在账本）。
            if (craft.installedParts != null)
            {
                for (int i = 0; i < craft.installedParts.Count; i++)
                {
                    PartPlacement? part = craft.installedParts[i];
                    if (part == null || part.cancelled || string.IsNullOrEmpty(part.defName)) continue;
                    ShipPartDef? def = null;
                    try { def = DefDatabase<ShipPartDef>.GetNamedSilentFail(part.defName); } catch { }
                    if (def == null || def.tankCapacityKg <= 0f) continue;
                    float cap = Math.Max(0f, def.tankCapacityKg);
                    string key = "stage" + part.stageId + ":" + part.instanceId;
                    if (!used.Add(key)) continue;
                    bool reused = existing.TryGetValue(key, out FuelTankRecord? old);
                    FuelTankRecord tank = reused && old != null ? old.Clone() : new FuelTankRecord();
                    tank.partId = part.instanceId;
                    tank.partDefName = part.defName;
                    tank.propellantDefName = def.propellantDefName ?? "";
                    tank.stageId = part.stageId;
                    tank.isPayload = false;
                    tank.isManual = false;
                    tank.capacityKg = cap;
                    float actualKg = reused ? Math.Clamp(tank.actualKg, 0f, cap) : InitialTankActualKg(craft, def, cap);
                    if (part.isDestroyed)
                    {
                        // B5 损毁储罐泄漏：真实罐已不在，账本也不得保留幽灵燃料；有差异就明确记说明。
                        if (reused && tank.actualKg > 0.5f)
                            notes?.Add($"已装件 {part.instanceId} 的储罐已损毁：账本登记燃料 {tank.actualKg:0.#} kg 按损毁泄漏规则清零。");
                        actualKg = 0f;
                    }
                    else if (ShipyardLeaveDockService.Instance != null && ShipyardLeaveDockService.Instance.HasDeparted(craftId))
                    {
                        // T8 离坞后以运行时实体上的真实罐为权威（战斗/机动消耗直接写回 tank 件）；读不到就沿用已登记账本值并明确记说明。
                        if (ShipyardLeaveDockService.Instance.TryGetRuntimeTankMass(craftId, part.instanceId, out float runtimeMass))
                            actualKg = Math.Clamp(runtimeMass, 0f, cap);
                        else
                            notes?.Add($"运行时实体储罐不可读（{part.instanceId}）：燃料账沿用已登记值 {actualKg:0.#} kg。");
                    }
                    tank.actualKg = actualKg;
                    if (tank.targetOverridden) tank.targetKg = Math.Clamp(tank.targetKg, 0f, cap);
                    else tank.targetKg = cap;
                    fresh.Add(tank);
                }
            }

            // 2) 地图归属格上的真实储罐建筑（实际燃料以 CompPropellantTank.StoredMass 为权威）。
            if (craft.mapId >= 0)
            {
                Map? map = CraftRegistry.FindMap(craft.mapId);
                MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
                if (map != null && comp != null)
                {
                    var mapTanks = new List<(int thingId, CompPropellantTank tank, string defName)>();
                    var seen = new HashSet<int>();
                    try
                    {
                        foreach (IntVec3 cell in comp.GetCells(craftId))
                        {
                            List<Thing> things = map.thingGrid.ThingsListAt(cell);
                            for (int i = 0; i < things.Count; i++)
                            {
                                Thing thing = things[i];
                                if (thing == null || thing.Destroyed || !seen.Add(thing.thingIDNumber)) continue;
                                CompPropellantTank? tankComp = thing.TryGetComp<CompPropellantTank>();
                                if (tankComp == null) continue;
                                mapTanks.Add((thing.thingIDNumber, tankComp, thing.def?.defName ?? ""));
                            }
                        }
                    }
                    catch { mapTanks.Clear(); }
                    mapTanks.Sort((a, b) => a.thingId.CompareTo(b.thingId));
                    foreach (var entry in mapTanks)
                    {
                        float cap = Math.Max(0f, entry.tank.Capacity);
                        string key = "stage-1:bld:" + entry.thingId;
                        if (!used.Add(key)) continue;
                        bool reused = existing.TryGetValue(key, out FuelTankRecord? old);
                        FuelTankRecord tank = reused && old != null ? old.Clone() : new FuelTankRecord();
                        tank.partId = "bld:" + entry.thingId;
                        tank.partDefName = entry.defName;
                        tank.propellantDefName = entry.tank.PropellantDef?.defName ?? entry.tank.Props.propellantDefName ?? "";
                        tank.stageId = -1;
                        tank.isPayload = false;
                        tank.isManual = false;
                        tank.capacityKg = cap;
                        tank.actualKg = Math.Clamp(entry.tank.StoredMass, 0f, cap);
                        if (tank.targetOverridden) tank.targetKg = Math.Clamp(tank.targetKg, 0f, cap);
                        else tank.targetKg = cap;
                        fresh.Add(tank);
                    }
                }
            }

            // 3) 模块载荷级燃料容量：仅无图载荷阶段（或部署后没有任何真实储罐时保留，避免已记录燃料凭空消失）。
            CraftModulePayload? payload = CraftDeploymentService.Instance?.FindPayload(craftId);
            if (payload != null && payload.fuelCapacityKg > 0f && (!payload.deployed || fresh.Count == 0))
            {
                float cap = Math.Max(0f, payload.fuelCapacityKg);
                const string key = "payload:payload";
                if (used.Add(key))
                {
                    bool reused = existing.TryGetValue(key, out FuelTankRecord? old);
                    FuelTankRecord tank = reused && old != null ? old.Clone() : new FuelTankRecord();
                    tank.partId = "payload";
                    tank.partDefName = payload.moduleDefName ?? "";
                    tank.propellantDefName = payload.propellantDefName ?? "";
                    tank.stageId = -1;
                    tank.isPayload = true;
                    tank.isManual = false;
                    tank.capacityKg = cap;
                    tank.actualKg = reused ? Math.Clamp(tank.actualKg, 0f, cap) : 0f;
                    if (tank.targetOverridden) tank.targetKg = Math.Clamp(tank.targetKg, 0f, cap);
                    else tank.targetKg = cap;
                    fresh.Add(tank);
                }
            }

            // 4) 手动登记的储罐（子模组自定义工质/储罐；同步不删除）。
            foreach (FuelTankRecord old in existing.Values)
            {
                if (old == null || !old.isManual) continue;
                if (!used.Add(old.Key)) continue;
                fresh.Add(old.Clone());
            }

            record.tanks = fresh;
            return record;
        }

        /// <summary>手动登记/更新一个储罐记录（不依赖 ShipPartDef/地图建筑；子模组自定义燃料存储用）。</summary>
        public FuelingResult RegisterTank(int craftId, FuelTankRecord? tank, bool markManual = true)
        {
            if (Current.Game == null || CraftRegistry.Instance == null) return FuelingResult.Fail(FuelingCodes.WorldError, "不在游戏内或缺少船籍表。");
            if (CraftRegistry.Instance.Get(craftId) == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            if (tank == null) return FuelingResult.Fail(FuelingCodes.InvalidRequest, "缺少储罐记录。");
            if (string.IsNullOrWhiteSpace(tank.partId) && string.IsNullOrWhiteSpace(tank.partDefName))
                return FuelingResult.Fail(FuelingCodes.InvalidRequest, "手动储罐必须提供 partId 或 partDefName。");
            if (!FuelingRules.IsValidNumber(tank.capacityKg) || tank.capacityKg < 0f)
                return FuelingResult.Fail(FuelingCodes.InvalidAmount, "储罐容量无效。");
            if (!FuelingRules.IsValidNumber(tank.actualKg) || tank.actualKg < 0f)
                return FuelingResult.Fail(FuelingCodes.InvalidAmount, "储罐实际燃料无效。");
            FuelCraftRecord record = GetOrCreateRecord(craftId);
            FuelTankRecord copy = tank.Clone();
            copy.isManual = markManual;
            copy.capacityKg = Math.Max(0f, copy.capacityKg);
            copy.actualKg = Math.Clamp(copy.actualKg, 0f, copy.capacityKg);
            if (copy.targetOverridden) copy.targetKg = Math.Clamp(copy.targetKg, 0f, copy.capacityKg);
            else copy.targetKg = copy.capacityKg;
            int index = record.tanks.FindIndex(t => t != null && t.Key == copy.Key);
            if (index >= 0) record.tanks[index] = copy; else record.tanks.Add(copy);
            FuelSummary summary = FuelingRules.Summarize(record);
            FuelingResult result = FuelingResult.Ok($"已登记储罐 {copy.Key}：容量 {copy.capacityKg:0.#} kg，实际 {copy.actualKg:0.#} kg。", 1);
            FuelingRules.FillTotals(result, summary);
            return result;
        }

        /// <summary>按真实来源同步账本（不改变玩家目标；实际值来自地图储罐/已装件/载荷记录）。</summary>
        public FuelingResult RefreshTanks(int craftId)
        {
            if (Current.Game == null || CraftRegistry.Instance == null) return FuelingResult.Fail(FuelingCodes.WorldError, "不在游戏内或缺少船籍表。");
            var notes = new List<string>();
            FuelCraftRecord? record = SyncTanks(craftId, notes);
            if (record == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            FuelSummary summary = FuelingRules.Summarize(record);
            FuelingResult result = FuelingResult.Ok($"已同步 #{craftId} 的燃料记录：{summary.tanks.Count} 个储罐，实际 {summary.totalActualKg:0.#} / 容量 {summary.totalCapacityKg:0.#} kg，目标 {summary.totalTargetKg:0.#} kg。", summary.tanks.Count);
            FuelingRules.FillTotals(result, summary);
            result.notes.AddRange(notes);
            return result;
        }

        // ── 实际燃料 / 性能 / 发射对接 ─────────────────────────────────────

        /// <summary>实际燃料总览（同步真实储罐后返回；不按容量/满罐估算）。</summary>
        public FuelSummary GetActualFuel(int craftId)
        {
            FuelCraftRecord? record = SyncTanks(craftId);
            return FuelingRules.Summarize(record);
        }

        /// <summary>按级读取实际燃料（stageId=FuelingCore.AllStages 表示全部；载荷用 FuelingCore.Unstaged + payload）。</summary>
        public FuelSummary GetActualFuel(int craftId, int stageId)
        {
            FuelSummary all = GetActualFuel(craftId);
            if (stageId == FuelingCore.AllStages) return all;
            var filtered = new FuelSummary { craftId = all.craftId };
            foreach (FuelTankRecord t in all.tanks)
            {
                if (t == null || t.isPayload || t.stageId != stageId) continue;
                filtered.tanks.Add(t);
                filtered.totalActualKg += Math.Max(0f, t.actualKg);
                filtered.totalCapacityKg += Math.Max(0f, t.capacityKg);
                filtered.totalTargetKg += FuelingRules.EffectiveTargetKg(t);
            }
            return filtered;
        }

        public FuelSummary GetActualFuelForPart(int craftId, string partId)
        {
            FuelSummary all = GetActualFuel(craftId);
            var filtered = new FuelSummary { craftId = all.craftId };
            foreach (FuelTankRecord t in all.tanks)
            {
                if (t == null || t.partId != (partId ?? "")) continue;
                filtered.tanks.Add(t);
                filtered.totalActualKg += Math.Max(0f, t.actualKg);
                filtered.totalCapacityKg += Math.Max(0f, t.capacityKg);
                filtered.totalTargetKg += FuelingRules.EffectiveTargetKg(t);
            }
            return filtered;
        }

        /// <summary>UI 列表面板用：返回所有有燃料记录航天器的总览（只读快照；按 craftId 升序）。</summary>
        public List<FuelSummary> GetAllSummaries()
        {
            var list = new List<FuelSummary>();
            for (int i = 0; i < records.Count; i++)
            {
                FuelCraftRecord r = records[i];
                if (r == null) continue;
                if (CraftRegistry.Instance?.Get(r.craftId) == null) continue;
                list.Add(GetActualFuel(r.craftId));
            }
            list.Sort((a, b) => a.craftId.CompareTo(b.craftId));
            return list;
        }

        /// <summary>性能输入：实际燃料（按储罐记录，非容量估算）。</summary>
        public FuelPerformanceInput ComputePerformanceInput(int craftId)
        {
            FuelCraftRecord? record = SyncTanks(craftId);
            return FuelingRules.ComputePerformanceInput(record);
        }

        /// <summary>
        /// 把实际燃料应用到既有性能贡献（按 planKey=part:&lt;instanceId&gt; 匹配已安装 Part 的燃料项），
        /// 替换 `CraftPerformanceSourceBuilder` 的“按满罐容量估算”假设。返回被更新的贡献数。
        /// 同图建筑储罐的 PerformanceContribution 本来就读取 CompPropellantTank.StoredMass，不在此重复改。
        /// </summary>
        public int ApplyActualFuelToContributions(int craftId, IList<PerformanceContribution>? contributions)
        {
            if (contributions == null || contributions.Count == 0) return 0;
            FuelSummary summary = GetActualFuel(craftId);
            int updated = 0;
            foreach (FuelTankRecord tank in summary.tanks)
            {
                if (tank == null || tank.isPayload) continue;
                if (string.IsNullOrEmpty(tank.partId) || tank.partId.StartsWith("bld:", StringComparison.Ordinal)) continue;
                string planKey = CraftPerformancePlanKeys.ForExternalPart(tank.partId);
                for (int i = 0; i < contributions.Count; i++)
                {
                    PerformanceContribution c = contributions[i];
                    if (c == null || c.planKey != planKey) continue;
                    FuelingRules.ApplyActualFuel(c, tank);
                    updated++;
                    break;
                }
            }
            return updated;
        }

        /// <summary>把既有 RocketDesignSpec.fuelAmount 对接为实际燃料（发射/条件校验读实际值，而不是满罐/初始量）。</summary>
        public bool TryApplyToRocketDesignSpec(int craftId, RocketDesignSpec? spec, out string note)
        {
            FuelSummary summary = GetActualFuel(craftId);
            if (spec == null)
            {
                note = "缺少 RocketDesignSpec，未对接。";
                return false;
            }
            spec.fuelAmount = summary.totalActualKg;
            bool exists = CraftRegistry.Instance?.Get(craftId) != null;
            note = $"RocketDesignSpec.fuelAmount 已对接为航天器 #{craftId} 的实际燃料 {summary.totalActualKg:0.#} kg（容量 {summary.totalCapacityKg:0.#} kg；发射条件/性能应以实际值为准）。";
            return exists;
        }

        // ── 目标调整（不执行实际加注）──────────────────────────────────────

        /// <summary>按范围调整加注目标（默认满；不注入/不消耗燃料、不自动执行加注）。</summary>
        public FuelingResult SetTarget(int craftId, FuelTargetScope scope, int stageId, string partId, float targetKg)
        {
            if (Current.Game == null || CraftRegistry.Instance == null) return FuelingResult.Fail(FuelingCodes.WorldError, "不在游戏内或缺少船籍表。");
            CraftRecord? craft = CraftRegistry.Instance.Get(craftId);
            if (craft == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            FuelCraftRecord? record = SyncTanks(craftId);
            if (record == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            FuelingResult result = FuelingRules.SetTarget(record, scope, stageId, partId, targetKg);
            if (result.success) result.message = $"#{craftId}：" + result.message;
            return result;
        }

        public FuelingResult SetStageTarget(int craftId, int stageId, float targetKg)
            => SetTarget(craftId, FuelTargetScope.Stage, stageId, "", targetKg);

        public FuelingResult SetPayloadTarget(int craftId, float targetKg)
            => SetTarget(craftId, FuelTargetScope.Payload, FuelingCore.Unstaged, "", targetKg);

        public FuelingResult SetPartTarget(int craftId, string partId, float targetKg, int stageId = FuelingCore.AllStages)
            => SetTarget(craftId, FuelTargetScope.Part, stageId, partId, targetKg);

        public FuelingResult ResetTargetsToFull(int craftId)
        {
            if (Current.Game == null || CraftRegistry.Instance == null) return FuelingResult.Fail(FuelingCodes.WorldError, "不在游戏内或缺少船籍表。");
            if (CraftRegistry.Instance.Get(craftId) == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            FuelCraftRecord? record = SyncTanks(craftId);
            if (record == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            FuelingRules.ResetTargetsToFull(record);
            FuelSummary summary = FuelingRules.Summarize(record);
            FuelingResult result = FuelingResult.Ok($"#{craftId} 的全部储罐目标已重置为加满（合计 {summary.totalCapacityKg:0.#} kg）。", summary.tanks.Count);
            FuelingRules.FillTotals(result, summary);
            return result;
        }

        /// <summary>T8 离坞后的船：通用加注/抽取/按目标加注改的是账本，必须同步回运行时实体罐与推进池（不静默丢变化）。</summary>
        private static void PushToRuntimeIfDeparted(int craftId)
        {
            ShipyardLeaveDockService? leave = ShipyardLeaveDockService.Instance;
            if (leave == null || !leave.HasDeparted(craftId)) return;
            leave.PushLedgerToRuntime(craftId, out _);
        }

        // ── 实际加注 / 抽取（显式请求 + 子模组规则复核）────────────────────

        private static List<FuelTankRecord> ResolveTargetTanks(FuelCraftRecord record, int stageId, string partId)
        {
            if (!string.IsNullOrEmpty(partId)) return FuelingRules.FindTargets(record, FuelTargetScope.Part, stageId, partId);
            if (stageId == FuelingCore.AllStages) return FuelingRules.FindTargets(record, FuelTargetScope.All, FuelingCore.AllStages, "");
            return FuelingRules.FindTargets(record, FuelTargetScope.Stage, stageId, "");
        }

        private static List<string> ScanFacilityDefNames(CraftRecord? craft, Map? map)
        {
            var result = new List<string>();
            if (craft == null || map == null) return result;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || map.thingGrid == null) return result;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (IntVec3 cell in comp.GetCells(craft.craftId))
                {
                    List<Thing> things = map.thingGrid.ThingsListAt(cell);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing t = things[i];
                        if (t == null || t.Destroyed) continue;
                        string name = t.def?.defName ?? "";
                        if (!string.IsNullOrEmpty(name)) seen.Add(name);
                    }
                }
            }
            catch { return result; }
            result.AddRange(seen);
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        public List<string> GetFacilityDefNames(int craftId)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            Map? map = craft != null && craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
            return ScanFacilityDefNames(craft, map);
        }

        private static List<string> CollectInstalledPartDefNames(CraftRecord craft)
        {
            var list = new List<string>();
            if (craft.installedParts == null) return list;
            foreach (PartPlacement p in craft.installedParts)
            {
                if (p == null || p.cancelled || string.IsNullOrEmpty(p.defName)) continue;
                list.Add(p.defName);
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static FuelingRuleDecision EvaluateRulesForPlan(CraftRecord craft, FuelCraftRecord record,
            List<string> facilityNames, FuelingOperation operation, List<(FuelTankRecord tank, float requestedKg)> plan,
            out List<string> notes)
        {
            notes = new List<string>();
            if (CraftFuelingRegistry.Rules.Count == 0)
            {
                notes.Add("未注册加注规则：框架未做设施/工质/能力限制（由子模组提供）。");
                return FuelingRuleDecision.Allow("未注册加注规则。");
            }
            CraftCapabilities capabilities = CraftCapabilityService.Get(craft);
            List<string> installed = CollectInstalledPartDefNames(craft);
            List<FuelTankRecord> tanksSnapshot = new();
            foreach (FuelTankRecord t in record.tanks) if (t != null) tanksSnapshot.Add(t.Clone());
            foreach (var entry in plan)
            {
                var context = new FuelingRuleContext
                {
                    craftId = craft.craftId,
                    operation = operation,
                    hasMap = craft.mapId >= 0,
                    craftCapabilities = capabilities,
                    facilityDefNames = new List<string>(facilityNames),
                    installedPartDefNames = new List<string>(installed),
                    tanks = new List<FuelTankRecord>()
                };
                foreach (FuelTankRecord t in tanksSnapshot) context.tanks.Add(t.Clone());
                context.tank = entry.tank.Clone();
                context.requestedKg = entry.requestedKg;
                FuelingRuleDecision decision = FuelingRules.EvaluateRules(context);
                if (!decision.allowed) return decision;
            }
            return FuelingRuleDecision.Allow($"加注规则通过（{CraftFuelingRegistry.Rules.Count} 条）。");
        }

        private static Dictionary<int, CompPropellantTank> BuildMapTankLookup(CraftRecord craft)
        {
            var lookup = new Dictionary<int, CompPropellantTank>();
            if (craft.mapId < 0) return lookup;
            Map? map = CraftRegistry.FindMap(craft.mapId);
            MapComponent_CraftOwnership? comp = map?.GetComponent<MapComponent_CraftOwnership>();
            if (map == null || comp == null) return lookup;
            try
            {
                var seen = new HashSet<int>();
                foreach (IntVec3 cell in comp.GetCells(craft.craftId))
                {
                    List<Thing> things = map.thingGrid.ThingsListAt(cell);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing t = things[i];
                        if (t == null || t.Destroyed || !seen.Add(t.thingIDNumber)) continue;
                        CompPropellantTank? tank = t.TryGetComp<CompPropellantTank>();
                        if (tank != null) lookup[t.thingIDNumber] = tank;
                    }
                }
            }
            catch { lookup.Clear(); }
            return lookup;
        }

        private static bool TryFindMapTank(Dictionary<int, CompPropellantTank> lookup, FuelTankRecord tank, out CompPropellantTank? mapTank)
        {
            mapTank = null;
            if (tank.partId != null && tank.partId.StartsWith("bld:", StringComparison.Ordinal) && int.TryParse(tank.partId.AsSpan(4), out int thingId))
                lookup.TryGetValue(thingId, out mapTank);
            return mapTank != null;
        }

        /// <summary>
        /// 按当前目标加注（默认目标=加满；显式调用才执行；全部规则允许才动燃料）。
        /// stageId=FuelingCore.AllStages 且 partId 为空 ⇒ 全部储罐；partId 非空 ⇒ 指定 Part/载荷；否则按 stageId。
        /// </summary>
        public FuelingResult FillToTargets(int craftId, int stageId = FuelingCore.AllStages, string partId = "")
        {
            if (Current.Game == null || CraftRegistry.Instance == null) return FuelingResult.Fail(FuelingCodes.WorldError, "不在游戏内或缺少船籍表。");
            CraftRecord? craft = CraftRegistry.Instance.Get(craftId);
            if (craft == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            FuelCraftRecord? record = SyncTanks(craftId);
            if (record == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            List<FuelTankRecord> targets = ResolveTargetTanks(record, stageId, partId);
            if (targets.Count == 0) return FuelingResult.Fail(FuelingCodes.NotFound, $"没有匹配的燃料储罐（stageId={stageId}, partId={partId}）。");
            var plan = new List<(FuelTankRecord tank, float requestedKg)>();
            foreach (FuelTankRecord tank in targets)
            {
                float room = FuelingRules.RemainingToTarget(tank);
                if (room > FuelingRules.Epsilon) plan.Add((tank, room));
            }
            if (plan.Count == 0)
            {
                FuelSummary done = FuelingRules.Summarize(record);
                FuelingResult noop = FuelingResult.Ok($"无需加注：#{craftId} 选中的 {targets.Count} 个储罐已达到目标（实际 {done.totalActualKg:0.#} kg）。", 0);
                noop.code = FuelingCodes.NothingToDo;
                FuelingRules.FillTotals(noop, done);
                return noop;
            }
            Map? map = craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
            List<string> facilities = ScanFacilityDefNames(craft, map);
            FuelingRuleDecision rule = EvaluateRulesForPlan(craft, record, facilities, FuelingOperation.FillToTarget, plan, out List<string> ruleNotes);
            if (!rule.allowed) return FailFromRule(rule, record);
            Dictionary<int, CompPropellantTank> mapTanks = BuildMapTankLookup(craft);
            var result = FuelingResult.Ok("", plan.Count);
            foreach (var entry in plan)
            {
                FuelTankRecord tank = entry.tank;
                if (TryFindMapTank(mapTanks, tank, out CompPropellantTank? mapTank) && mapTank != null)
                {
                    float added = mapTank.TryFill(entry.requestedKg);
                    tank.actualKg = Math.Clamp(mapTank.StoredMass, 0f, tank.capacityKg);
                    result.addedKg += added;
                }
                else
                {
                    result.addedKg += FuelingRules.Fill(tank, entry.requestedKg);
                }
            }
            FuelSummary summary = FuelingRules.Summarize(record);
            FuelingRules.FillTotals(result, summary);
            result.notes.AddRange(ruleNotes);
            result.message = result.addedKg > FuelingRules.Epsilon
                ? $"#{craftId} 已按目标加注 {result.addedKg:0.#} kg（实际 {summary.totalActualKg:0.#} / 容量 {summary.totalCapacityKg:0.#} kg，目标 {summary.totalTargetKg:0.#} kg）。"
                : $"#{craftId} 本次未实际加入燃料（实际 {summary.totalActualKg:0.#} / 容量 {summary.totalCapacityKg:0.#} kg，目标 {summary.totalTargetKg:0.#} kg）。";
            PushToRuntimeIfDeparted(craftId);
            return result;
        }

        private static FuelingResult FailFromRule(FuelingRuleDecision rule, FuelCraftRecord? record)
        {
            var fail = FuelingResult.Fail(string.IsNullOrEmpty(rule.code) ? FuelingCodes.RuleRejected : rule.code,
                "加注被拒绝（未执行任何加注）：" + (string.IsNullOrWhiteSpace(rule.message) ? "规则不允许。" : rule.message));
            if (rule.reasons != null) fail.reasons.AddRange(rule.reasons);
            if (record != null) FuelingRules.FillTotals(fail, FuelingRules.Summarize(record));
            return fail;
        }

        /// <summary>向指定储罐显式加入最多 kg 燃料（默认不超过目标；规则拒绝则不执行；不消耗物品/工质来源由子模组负责）。</summary>
        public FuelingResult AddFuel(int craftId, int stageId, string partId, float kg, bool respectTarget = true)
        {
            if (Current.Game == null || CraftRegistry.Instance == null) return FuelingResult.Fail(FuelingCodes.WorldError, "不在游戏内或缺少船籍表。");
            if (!FuelingRules.IsValidNumber(kg) || kg <= 0f) return FuelingResult.Fail(FuelingCodes.InvalidAmount, $"加注量无效：{kg}（必须 > 0）。");
            CraftRecord? craft = CraftRegistry.Instance.Get(craftId);
            if (craft == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            FuelCraftRecord? record = SyncTanks(craftId);
            if (record == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            List<FuelTankRecord> targets = ResolveTargetTanks(record, stageId, partId);
            if (targets.Count == 0) return FuelingResult.Fail(FuelingCodes.NotFound, $"没有匹配的燃料储罐（stageId={stageId}, partId={partId}）。");
            var plan = new List<(FuelTankRecord tank, float requestedKg)>();
            foreach (FuelTankRecord tank in targets)
            {
                float cap = Math.Max(0f, tank.capacityKg);
                float actual = Math.Max(0f, tank.actualKg);
                float requested;
                if (respectTarget)
                {
                    float room = Math.Max(0f, Math.Min(FuelingRules.EffectiveTargetKg(tank), cap) - actual);
                    requested = Math.Min(kg, room);
                }
                else requested = Math.Min(kg, Math.Max(0f, cap - actual));
                if (requested > FuelingRules.Epsilon) plan.Add((tank, requested));
            }
            if (plan.Count == 0)
            {
                FuelSummary done = FuelingRules.Summarize(record);
                FuelingResult noop = FuelingResult.Ok($"无需加注：#{craftId} 选中储罐已无剩余空间/目标额度（实际 {done.totalActualKg:0.#} kg）。", 0);
                noop.code = FuelingCodes.NothingToDo;
                FuelingRules.FillTotals(noop, done);
                return noop;
            }
            Map? map = craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
            List<string> facilities = ScanFacilityDefNames(craft, map);
            FuelingRuleDecision rule = EvaluateRulesForPlan(craft, record, facilities, FuelingOperation.AddFuel, plan, out List<string> ruleNotes);
            if (!rule.allowed) return FailFromRule(rule, record);
            Dictionary<int, CompPropellantTank> mapTanks = BuildMapTankLookup(craft);
            var result = FuelingResult.Ok("", plan.Count);
            float requestedTotal = 0f;
            foreach (var entry in plan)
            {
                requestedTotal += entry.requestedKg;
                FuelTankRecord tank = entry.tank;
                if (TryFindMapTank(mapTanks, tank, out CompPropellantTank? mapTank) && mapTank != null)
                {
                    float added = mapTank.TryFill(entry.requestedKg);
                    tank.actualKg = Math.Clamp(mapTank.StoredMass, 0f, tank.capacityKg);
                    result.addedKg += added;
                }
                else
                {
                    result.addedKg += FuelingRules.Fill(tank, entry.requestedKg, respectTarget);
                }
            }
            result.requestedKg = requestedTotal;
            FuelSummary summary = FuelingRules.Summarize(record);
            FuelingRules.FillTotals(result, summary);
            result.notes.AddRange(ruleNotes);
            result.message = $"#{craftId} 加注 {result.addedKg:0.#} kg（请求 {requestedTotal:0.#} kg；实际 {summary.totalActualKg:0.#} / 容量 {summary.totalCapacityKg:0.#} kg）。";
            PushToRuntimeIfDeparted(craftId);
            return result;
        }

        /// <summary>从指定储罐抽取最多 kg 燃料（同样走子模组规则；与制造分开）。</summary>
        public FuelingResult DrainFuel(int craftId, int stageId, string partId, float kg)
        {
            if (Current.Game == null || CraftRegistry.Instance == null) return FuelingResult.Fail(FuelingCodes.WorldError, "不在游戏内或缺少船籍表。");
            if (!FuelingRules.IsValidNumber(kg) || kg <= 0f) return FuelingResult.Fail(FuelingCodes.InvalidAmount, $"抽取量无效：{kg}（必须 > 0）。");
            CraftRecord? craft = CraftRegistry.Instance.Get(craftId);
            if (craft == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            FuelCraftRecord? record = SyncTanks(craftId);
            if (record == null) return FuelingResult.Fail(FuelingCodes.CraftMissing, $"找不到航天器 #{craftId}。");
            List<FuelTankRecord> targets = ResolveTargetTanks(record, stageId, partId);
            if (targets.Count == 0) return FuelingResult.Fail(FuelingCodes.NotFound, $"没有匹配的燃料储罐（stageId={stageId}, partId={partId}）。");
            var plan = new List<(FuelTankRecord tank, float requestedKg)>();
            foreach (FuelTankRecord tank in targets)
            {
                float amount = Math.Min(kg, Math.Max(0f, tank.actualKg));
                if (amount > FuelingRules.Epsilon) plan.Add((tank, amount));
            }
            if (plan.Count == 0)
            {
                FuelSummary done = FuelingRules.Summarize(record);
                FuelingResult noop = FuelingResult.Ok($"无燃料可抽取：#{craftId} 选中储罐实际燃料为 0。", 0);
                noop.code = FuelingCodes.NothingToDo;
                FuelingRules.FillTotals(noop, done);
                return noop;
            }
            Map? map = craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
            List<string> facilities = ScanFacilityDefNames(craft, map);
            FuelingRuleDecision rule = EvaluateRulesForPlan(craft, record, facilities, FuelingOperation.Drain, plan, out List<string> ruleNotes);
            if (!rule.allowed) return FailFromRule(rule, record);
            Dictionary<int, CompPropellantTank> mapTanks = BuildMapTankLookup(craft);
            var result = FuelingResult.Ok("", plan.Count);
            foreach (var entry in plan)
            {
                FuelTankRecord tank = entry.tank;
                if (TryFindMapTank(mapTanks, tank, out CompPropellantTank? mapTank) && mapTank != null)
                {
                    float removed = mapTank.TryDrain(entry.requestedKg);
                    tank.actualKg = Math.Clamp(mapTank.StoredMass, 0f, tank.capacityKg);
                    result.removedKg += removed;
                }
                else
                {
                    result.removedKg += FuelingRules.Drain(tank, entry.requestedKg);
                }
            }
            FuelSummary summary = FuelingRules.Summarize(record);
            FuelingRules.FillTotals(result, summary);
            result.notes.AddRange(ruleNotes);
            result.message = $"#{craftId} 已抽取 {result.removedKg:0.#} kg 燃料（剩余 {summary.totalActualKg:0.#} / 容量 {summary.totalCapacityKg:0.#} kg）。";
            PushToRuntimeIfDeparted(craftId);
            return result;
        }

        // ── 推荐加注量（只读，不自动应用）──────────────────────────────────

        /// <summary>收集全部推荐加注量（只读；不修改目标/实际，不触发加注；没有提供者时返回空）。</summary>
        public List<FuelRecommendation> GetRecommendations(int craftId, FuelRecommendationContext? context = null, List<string>? notes = null)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            FuelCraftRecord? record = craft != null ? SyncTanks(craftId, notes) : null;
            var ctx = new FuelRecommendationContext
            {
                craftId = craftId,
                craftKind = craft?.kind ?? CraftKind.Ship,
                hasMap = (craft?.mapId ?? -1) >= 0,
                craftCapabilities = craft != null ? CraftCapabilityService.Get(craft) : CraftCapabilities.None,
                missionId = context?.missionId ?? "",
                targetOrbit = context?.targetOrbit ?? "",
                notes = context?.notes ?? ""
            };
            return FuelingRules.CollectRecommendations(record, ctx, notes);
        }

        /// <summary>取第一条推荐加注量（仅建议；基础玩法绝不据此自动改目标或自动加注）。</summary>
        public FuelRecommendation? GetRecommendedFuel(int craftId, FuelRecommendationContext? context = null, List<string>? notes = null)
        {
            List<FuelRecommendation> all = GetRecommendations(craftId, context, notes);
            return all.Count > 0 ? all[0] : null;
        }
    }
}
