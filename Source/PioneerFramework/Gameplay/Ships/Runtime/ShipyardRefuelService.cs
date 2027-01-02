using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PioneerFramework.Components;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>T8 在坞加注结果/预检代码（稳定字符串）。</summary>
    public static class ShipyardRefuelCodes
    {
        public const string Ok = "ok";
        public const string InvalidRequest = "invalid-request";
        public const string CraftMissing = "craft-missing";
        public const string NoShipyardOrder = "no-shipyard-order";
        public const string OrderNotCompleted = "order-not-completed";
        public const string StationMissing = "station-missing";
        public const string StationRuntimeMissing = "station-runtime-missing";
        public const string StationNoRefuel = "station-no-refuel";
        public const string NoExternalTank = "no-external-tank";
        public const string NoSuchTank = "no-such-tank";
        public const string NoCompatibleTank = "no-compatible-tank";
        public const string TankFull = "tank-full";
        public const string InsufficientStock = "insufficient-stock";
        public const string InsufficientCapacity = "insufficient-capacity";
        public const string RefuelFailed = "refuel-failed";
        public const string RollbackFailed = "rollback-failed";
        public const string AlreadyCompleted = "already-completed";
    }

    /// <summary>一个在坞船的已装件外部储罐选项（只读快照，供 UI 选择真实目标罐）。</summary>
    public sealed class ShipyardRefuelTankOption
    {
        public string partId = "";
        public int stageId = -1;
        public string defName = "";
        public string propellantDefName = "";
        public float actualKg;
        public float capacityKg;
        public float targetKg;
        public float freeKg;
        public bool compatibleWithStation;
        public bool selected;
    }

    /// <summary>在坞加注预检/计划（只读）：本站可用量/需保留量/目标罐空余/本次 kg 与阻塞原因。</summary>
    public sealed class ShipyardRefuelPreview
    {
        public bool allowed;
        public string code = ShipyardRefuelCodes.Ok;
        public string message = "";
        public List<string> blockers = new();
        public int shipyardId = -1;
        public int shipCraftId = -1;
        public int stationCraftId = -1;
        public string propellantDefName = "";
        public string partId = "";
        public int stageId = FuelingCore.AllStages;
        public float requestedKg;
        public float maxTransferKg;
        public float plannedKg;
        public float reserveFraction;
        public float stationActualKg;
        public float stationCapacityKg;
        public float stationReserveKg;
        public float stationAvailableKg;
        public float shipTankActualKg;
        public float shipTankCapacityKg;
        public float shipTankTargetKg;
        public float shipFreeKg;
        public float shipTotalActualKg;
        public float shipTotalCapacityKg;
        public List<ShipyardRefuelTankOption> shipTanks = new();
    }

    /// <summary>在坞加注执行结果（成功给出实际 addedKg 与双方前后实量；失败给 code/原因与是否已回滚）。</summary>
    public sealed class ShipyardRefuelResult
    {
        public bool success;
        public bool alreadyCompleted;
        public bool rolledBack;
        public string code = "";
        public string message = "";
        public List<string> blockers = new();
        public int shipyardId = -1;
        public int shipCraftId = -1;
        public int stationCraftId = -1;
        public string partId = "";
        public int stageId = FuelingCore.AllStages;
        public string propellantDefName = "";
        public string operationId = "";
        public float requestedKg;
        public float addedKg;
        public float stationBeforeKg;
        public float stationAfterKg;
        public float shipBeforeKg;
        public float shipAfterKg;
    }

    /// <summary>一次已完成在坞加注操作的持久化记录（按 operationId 幂等重放，不二次扣油）。</summary>
    public sealed class ShipyardRefuelOperationRecord : IExposable
    {
        public string operationId = "";
        public int shipyardId = -1;
        public int stationCraftId = -1;
        public int shipCraftId = -1;
        public string partId = "";
        public int stageId = FuelingCore.AllStages;
        public string propellantDefName = "";
        public float requestedKg;
        public float addedKg;
        public float stationBeforeKg;
        public float stationAfterKg;
        public float shipBeforeKg;
        public float shipAfterKg;
        public int tick = -1;

        public void ExposeData()
        {
            Scribe_Values.Look(ref operationId, "operationId", "");
            Scribe_Values.Look(ref shipyardId, "shipyardId", -1);
            Scribe_Values.Look(ref stationCraftId, "stationCraftId", -1);
            Scribe_Values.Look(ref shipCraftId, "shipCraftId", -1);
            Scribe_Values.Look(ref partId, "partId", "");
            Scribe_Values.Look(ref stageId, "stageId", FuelingCore.AllStages);
            Scribe_Values.Look(ref propellantDefName, "propellantDefName", "");
            Scribe_Values.Look(ref requestedKg, "requestedKg", 0f);
            Scribe_Values.Look(ref addedKg, "addedKg", 0f);
            Scribe_Values.Look(ref stationBeforeKg, "stationBeforeKg", 0f);
            Scribe_Values.Look(ref stationAfterKg, "stationAfterKg", 0f);
            Scribe_Values.Look(ref shipBeforeKg, "shipBeforeKg", 0f);
            Scribe_Values.Look(ref shipAfterKg, "shipAfterKg", 0f);
            Scribe_Values.Look(ref tick, "tick", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                operationId ??= "";
                partId ??= "";
                propellantDefName ??= "";
                requestedKg = Math.Max(0f, requestedKg);
                addedKg = Math.Max(0f, addedKg);
            }
        }
    }

    /// <summary>
    /// 运行时实体罐/推进池的公共辅助（T8 在坞加注与离坞共用）：
    /// 只按真实运行时 Parts 上的 PropellantTankComponentData / EngineComponentData 工作，不按 Def 容量/初始量估算。
    /// </summary>
    public static class ShipyardFuelRuntime
    {
        /// <summary>实体自带推进池快照（事务回滚用）。</summary>
        public sealed class PropulsionSnapshot
        {
            public bool fromParts;
            public List<PropulsionData> entries = new();
        }

        /// <summary>抓取实体自带推进池（深拷贝条目）；只读。</summary>
        public static PropulsionSnapshot CapturePropulsion(SpaceEntity? entity)
        {
            var snap = new PropulsionSnapshot();
            if (entity == null) return snap;
            snap.fromParts = entity.PropulsionFromParts;
            for (int i = 0; i < entity.propulsion.Count; i++)
            {
                PropulsionData d = entity.propulsion[i];
                if (d == null) continue;
                snap.entries.Add(new PropulsionData
                {
                    propellant = d.propellant, ve = d.ve, massFlow = d.massFlow, mass = d.mass, capacity = d.capacity,
                    isVectoredRcs = d.isVectoredRcs, stageId = d.stageId, blockId = d.blockId
                });
            }
            return snap;
        }

        /// <summary>恢复实体自带推进池快照（事务回滚/失败恢复用）。</summary>
        public static void RestorePropulsion(SpaceEntity? entity, PropulsionSnapshot? snapshot)
        {
            if (entity == null || snapshot == null) return;
            entity.propulsion.Clear();
            for (int i = 0; i < snapshot.entries.Count; i++)
            {
                PropulsionData d = snapshot.entries[i];
                if (d != null) entity.propulsion.Add(d);
            }
            entity.PropulsionFromParts = snapshot.fromParts;
            entity.InvalidatePropulsion();
        }

        /// <summary>实体上全部可用（未损毁、容量&gt;0）的真实储罐组件，按 Parts 顺序。</summary>
        public static List<PropellantTankComponentData> CollectTanks(SpaceEntity? entity)
        {
            var list = new List<PropellantTankComponentData>();
            if (entity == null) return list;
            IReadOnlyList<SpacePart> parts = entity.PartsList;
            for (int i = 0; i < parts.Count; i++)
            {
                SpacePart part = parts[i];
                if (part == null || part.isDestroyed) continue;
                PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
                if (tank == null || !(tank.capacityKg > 0.0)) continue;
                list.Add(tank);
            }
            return list;
        }

        /// <summary>按工质汇总实体真实罐的实存/容量（只算匹配工质的未损毁罐）。</summary>
        public static void SumPropellant(SpaceEntity? entity, string propellantDefName, out float actualKg, out float capacityKg)
        {
            actualKg = 0f;
            capacityKg = 0f;
            if (entity == null || string.IsNullOrEmpty(propellantDefName)) return;
            List<PropellantTankComponentData> tanks = CollectTanks(entity);
            for (int i = 0; i < tanks.Count; i++)
            {
                PropellantTankComponentData tank = tanks[i];
                if (!string.Equals(tank.propellantDefName, propellantDefName, StringComparison.Ordinal)) continue;
                actualKg += (float)tank.massKg;
                capacityKg += (float)tank.capacityKg;
            }
        }

        /// <summary>
        /// 按当前零件（真实罐 + 可用推进器）重建实体的自带推进池（PropulsionData / PropulsionFromParts=false ⇒ 显式推进，
        /// 之后 InvalidateStats 不会把有图实体的推进清空）。重建前抓取各罐当前质量，重建后原样写回，保留按罐实量（不按容量摊平）。
        /// 返回 false 仅当存在可用推进器却无法建出任何网络（缺工质 Def / 级不匹配等），调用方应回滚。
        /// </summary>
        public static bool TrySyncPropulsionFromTankParts(SpaceEntity? entity, out string note)
        {
            note = "";
            if (entity == null) { note = "缺少运行时实体。"; return false; }
            var tanks = new List<(PropellantTankComponentData tank, double massKg)>();
            bool hasUsableEngine = false;
            IReadOnlyList<SpacePart> parts = entity.PartsList;
            for (int i = 0; i < parts.Count; i++)
            {
                SpacePart part = parts[i];
                if (part == null || part.isDestroyed) continue;
                PropellantTankComponentData? tank = part.GetComponent<PropellantTankComponentData>();
                if (tank != null && tank.capacityKg > 0.0) tanks.Add((tank, tank.massKg));
                EngineComponentData? engine = part.GetComponent<EngineComponentData>();
                if (engine != null && engine.massFlowRate > 0f && engine.exhaustVelocity > 0f) hasUsableEngine = true;
            }
            PropulsionSnapshot oldPropulsion = CapturePropulsion(entity);
            bool hadMap = entity.HasMap;
            int oldMapId = entity.MapId;
            entity.HasMap = false;
            entity.propulsion.Clear();
            entity.PropulsionFromParts = false;
            entity.InvalidatePropulsion();
            bool wrote = PartPropulsionBuilder.BuildForMapless(entity);
            entity.PropulsionFromParts = false;
            entity.HasMap = hadMap;
            entity.MapId = oldMapId;
            for (int i = 0; i < tanks.Count; i++) tanks[i].tank.massKg = tanks[i].massKg;
            if (!wrote && hasUsableEngine)
            {
                // 不能把既有推进池留在已被清空的状态：失败时恢复原快照。
                RestorePropulsion(entity, oldPropulsion);
                note = "存在可用推进器但未能按零件重建推进网络（缺少工质 Def 或级/工质不匹配）。";
                return false;
            }
            entity.InvalidatePropulsion();
            note = wrote ? "已按真实罐/推进器重建推进池。" : "没有可用推进器：只保留真实罐与结构质量。";
            return true;
        }
    }

    /// <summary>
    /// T8 在坞加注事务（公开 API）：船坞交付完工后、离坞前，由站体 C 的真实运行时储罐向在建船 S 的**单个真实目标罐**加注。
    /// · 关系校验：船坞订单（C 所在图的基准船、S 是已完成订单目标）+ 站体 C 具备真实 Refuel 能力（不要求 T5 两船停靠记录）；
    /// · 供体：先核实 C 实体上的真实罐（同工质、非损毁、容量&gt;0），按 20% 容量保留量计算可用量；
    /// · 受体：刷新 S 的罐列表（安装件 tankInitialKg 对新造罐从空量起），按 craftId+stageId+part.instanceId 选唯一目标；
    /// · 执行：按单罐调用 CraftFuelingService.AddFuel（整批传总量会超发，禁止），按实际 addedKg 等量扣 C 实罐，
    ///   同步 C 推进池/燃料账；任一步失败恢复双方账本与 C 实罐（原子）；同一 operationId 重放只返回原结果不二次扣油。
    /// 不在本服务内消耗原版物品/生成工质：站体 C 的工质由 T6 补给艇/既有加注路径先行补入（DockingSupply 等）。
    /// </summary>
    public sealed class ShipyardRefuelService : GameComponent
    {
        /// <summary>站体供体默认保留量 = 容量的 20%（与 T5 DockingSupply 的供体保留口径一致）；子模组可改。</summary>
        public const float DefaultStationReserveFraction = 0.20f;

        /// <summary>站体供体保留量比例（0..0.95；默认 0.20）。</summary>
        public static float StationReserveFraction { get; set; } = DefaultStationReserveFraction;

        private List<ShipyardRefuelOperationRecord> operations = new();
        private int autoOperationSeq;

        public ShipyardRefuelService(Game game) { }

        public static ShipyardRefuelService? Instance => Current.Game?.GetComponent<ShipyardRefuelService>();

        public static ShipyardRefuelService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("ShipyardRefuelService requires Current.Game.");
            ShipyardRefuelService? service = game.GetComponent<ShipyardRefuelService>();
            if (service == null)
            {
                service = new ShipyardRefuelService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<ShipyardRefuelOperationRecord> Operations => operations;

        public ShipyardRefuelOperationRecord? FindOperation(string? operationId)
        {
            if (string.IsNullOrWhiteSpace(operationId)) return null;
            for (int i = 0; i < operations.Count; i++)
                if (operations[i] != null && string.Equals(operations[i].operationId, operationId, StringComparison.Ordinal)) return operations[i];
            return null;
        }

        public bool IsCompletedOperation(string? operationId) => FindOperation(operationId) != null;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref operations, "shipyardRefuelOperations", LookMode.Deep);
            Scribe_Values.Look(ref autoOperationSeq, "shipyardRefuelAutoSeq", 0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                operations ??= new List<ShipyardRefuelOperationRecord>();
                operations.RemoveAll(o => o == null);
            }
        }

        public override void StartedNewGame()
        {
            operations = new List<ShipyardRefuelOperationRecord>();
            autoOperationSeq = 0;
        }

        // ── 公开 API ────────────────────────────────────────────────────

        /// <summary>按船坞订单所在船坞 + 目标船 craftId 预检/制定加注计划（只读）。</summary>
        public ShipyardRefuelPreview Preview(int shipyardId, int shipCraftId, float requestedKg, string? partId = null, int stageId = FuelingCore.AllStages)
            => BuildContext(shipyardId, shipCraftId, requestedKg, partId, stageId).preview;

        /// <summary>按目标船 craftId 自动查找其船坞订单后预检/制定加注计划（只读）。</summary>
        public ShipyardRefuelPreview PreviewForShip(int shipCraftId, float requestedKg, string? partId = null, int stageId = FuelingCore.AllStages)
        {
            int shipyardId = ResolveShipyardIdForCraft(shipCraftId);
            return BuildContext(shipyardId, shipCraftId, requestedKg, partId, stageId).preview;
        }

        /// <summary>
        /// 执行在坞加注事务。requestedKg&gt;0 必须不超过 本站可用量 与 目标罐空余；requestedKg&lt;=0 表示按最大可转移量（{max}）。
        /// operationId 非空时按它幂等：已完成操作重放只返回原结果、不二次扣油。
        /// </summary>
        public ShipyardRefuelResult TryRefuel(int shipyardId, int shipCraftId, float requestedKg, string? partId = null,
            int stageId = FuelingCore.AllStages, string? operationId = null)
        {
            var result = new ShipyardRefuelResult
            {
                shipyardId = shipyardId, shipCraftId = shipCraftId, requestedKg = requestedKg,
                stageId = stageId, partId = partId ?? ""
            };
            if (Current.Game == null) { result.code = ShipyardRefuelCodes.InvalidRequest; result.message = "不在游戏内，无法加注。"; return result; }
            string op = string.IsNullOrWhiteSpace(operationId)
                ? "shipyard-refuel:" + shipyardId.ToString(CultureInfo.InvariantCulture) + ":" + shipCraftId.ToString(CultureInfo.InvariantCulture) +
                  ":" + (Find.TickManager?.TicksGame ?? -1).ToString(CultureInfo.InvariantCulture) + ":" + (++autoOperationSeq).ToString(CultureInfo.InvariantCulture)
                : operationId!.Trim();
            result.operationId = op;
            ShipyardRefuelOperationRecord? existing = FindOperation(op);
            if (existing != null)
            {
                result.success = true;
                result.alreadyCompleted = true;
                result.code = ShipyardRefuelCodes.AlreadyCompleted;
                result.message = $"加注操作 {op} 已完成，重放不重复扣油（已加注 {existing.addedKg:0.#} kg）。";
                result.partId = existing.partId;
                result.stageId = existing.stageId;
                result.propellantDefName = existing.propellantDefName;
                result.requestedKg = existing.requestedKg;
                result.addedKg = 0f;
                result.stationBeforeKg = existing.stationAfterKg;
                result.stationAfterKg = existing.stationAfterKg;
                result.shipBeforeKg = existing.shipAfterKg;
                result.shipAfterKg = existing.shipAfterKg;
                result.stationCraftId = existing.stationCraftId;
                return result;
            }

            CraftFuelingService? fuel = CraftFuelingService.Instance;
            RefuelContext ctx = BuildContext(shipyardId, shipCraftId, requestedKg, partId, stageId);
            result.stationCraftId = ctx.preview.stationCraftId;
            // 先核实供体真实运行时罐并同步站体燃料账（即便本次因库存/兼容性被拒，账本也只反映真实罐；不改变任何燃料量）。
            if (fuel != null && ctx.preview.stationCraftId >= 0 && ctx.stationEntity != null)
                fuel.SyncFromRuntimeEntity(ctx.preview.stationCraftId, out _);
            result.partId = ctx.preview.partId;
            result.stageId = ctx.preview.stageId;
            result.propellantDefName = ctx.preview.propellantDefName;
            result.blockers.AddRange(ctx.preview.blockers);
            if (!ctx.preview.allowed)
            {
                result.code = ctx.preview.code;
                result.message = ctx.preview.message;
                return result;
            }
            float amount = ctx.preview.plannedKg;
            if (!(amount > FuelingRules.Epsilon))
            {
                result.code = ctx.preview.code == ShipyardRefuelCodes.Ok ? ShipyardRefuelCodes.TankFull : ctx.preview.code;
                result.message = "本次没有可转移的加注量。";
                return result;
            }

            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? ship = registry?.Get(shipCraftId);
            CraftRecord? station = registry?.Get(ctx.preview.stationCraftId);
            if (fuel == null || ship == null || station == null || ctx.stationEntity == null)
            {
                result.code = ShipyardRefuelCodes.StationRuntimeMissing;
                result.message = "缺少船籍/燃料账/站体运行时实体，未执行加注。";
                return result;
            }

            fuel.GetActualFuel(station.craftId); // 先确保站体账本已建立，回滚快照不会丢掉既有记录
            fuel.TryGetRecord(shipCraftId, out FuelCraftRecord shipBefore);
            fuel.TryGetRecord(station.craftId, out FuelCraftRecord stationBefore);
            FuelCraftRecord shipSnapshot = shipBefore.Clone();
            FuelCraftRecord stationSnapshot = stationBefore.Clone();
            ShipyardFuelRuntime.PropulsionSnapshot stationPropulsionBefore = ShipyardFuelRuntime.CapturePropulsion(ctx.stationEntity);
            var donorBefore = new List<(PropellantTankComponentData tank, double massKg)>();
            for (int i = 0; i < ctx.donorTanks.Count; i++) donorBefore.Add((ctx.donorTanks[i], ctx.donorTanks[i].massKg));
            float stationBeforeKg = (float)donorBefore.Sum(x => x.massKg);
            float shipBeforeKg = ctx.preview.shipTotalActualKg;
            result.stationBeforeKg = stationBeforeKg;
            result.shipBeforeKg = shipBeforeKg;
            float stationReserve = ctx.preview.stationReserveKg;

            void Rollback(string why, string code)
            {
                var notes = new List<string>();
                for (int i = 0; i < donorBefore.Count; i++) donorBefore[i].tank.massKg = donorBefore[i].massKg;
                ShipyardFuelRuntime.RestorePropulsion(ctx.stationEntity, stationPropulsionBefore);
                fuel.RestoreRecord(shipCraftId, shipSnapshot);
                fuel.RestoreRecord(station.craftId, stationSnapshot);
                if (!fuel.SyncFromRuntimeEntity(station.craftId, out string rollbackSync)) notes.Add(rollbackSync);
                result.rolledBack = notes.Count == 0;
                result.code = notes.Count == 0 ? code : ShipyardRefuelCodes.RollbackFailed;
                result.message = "加注失败，已回滚：" + why + (notes.Count == 0 ? "" : "（回滚备注：" + string.Join("；", notes) + "）");
            }

            FuelingResult add = fuel.AddFuel(shipCraftId, ctx.preview.stageId, ctx.preview.partId, amount, respectTarget: true);
            if (!add.success)
            {
                Rollback("受体加注被拒绝：" + add.message, string.IsNullOrEmpty(add.code) ? ShipyardRefuelCodes.RefuelFailed : add.code);
                result.blockers.Clear();
                result.blockers.Add(add.message);
                return result;
            }
            float added = add.addedKg;
            if (!(added > FuelingRules.Epsilon))
            {
                Rollback($"受体实际加入量为 0（请求 {amount:0.#} kg，目标罐已满或目标受限）。", ShipyardRefuelCodes.TankFull);
                return result;
            }
            if (added > amount + 1e-3f)
            {
                Rollback($"受体实际加入量 {added:0.###} kg 超过计划 {amount:0.###} kg，拒绝超发。", ShipyardRefuelCodes.RefuelFailed);
                return result;
            }

            // 以实际 addedKg 等量扣供体真实罐（按实体 Parts 顺序，绝不多扣）。
            double remaining = added;
            for (int i = 0; i < donorBefore.Count && remaining > 1e-9; i++)
            {
                PropellantTankComponentData tank = donorBefore[i].tank;
                double take = Math.Min(remaining, Math.Max(0.0, tank.massKg));
                if (!(take > 0.0)) continue;
                tank.massKg -= take;
                remaining -= take;
            }
            double donorAfter = 0.0;
            for (int i = 0; i < donorBefore.Count; i++) donorAfter += donorBefore[i].tank.massKg;
            if (remaining > 1e-6 || Math.Abs((stationBeforeKg - donorAfter) - added) > 1e-3)
            {
                Rollback($"供体实罐扣除不足：应扣 {added:0.###} kg，剩 {remaining:0.###} kg 未扣。", ShipyardRefuelCodes.StationRuntimeMissing);
                return result;
            }
            if (donorAfter < stationReserve - 1e-3)
            {
                Rollback($"供体余量 {donorAfter:0.#} kg 低于需保留量 {stationReserve:0.#} kg。", ShipyardRefuelCodes.InsufficientStock);
                return result;
            }

            if (!ShipyardFuelRuntime.TrySyncPropulsionFromTankParts(ctx.stationEntity, out string propFail))
            {
                Rollback("站体推进池同步失败：" + propFail, ShipyardRefuelCodes.RefuelFailed);
                return result;
            }
            if (!fuel.SyncFromRuntimeEntity(station.craftId, out string syncFail))
            {
                Rollback("站体燃料账回写失败：" + syncFail, ShipyardRefuelCodes.RefuelFailed);
                return result;
            }
            if (!fuel.TryGetRecord(shipCraftId, out FuelCraftRecord shipAfterRec))
            {
                Rollback("加注后找不到受体燃料账。", ShipyardRefuelCodes.RefuelFailed);
                return result;
            }
            float shipAfterKg = 0f;
            for (int i = 0; i < shipAfterRec.tanks.Count; i++) if (shipAfterRec.tanks[i] != null) shipAfterKg += Math.Max(0f, shipAfterRec.tanks[i].actualKg);
            float stationAfterKg = fuel.GetActualFuel(station.craftId).totalActualKg;
            var record = new ShipyardRefuelOperationRecord
            {
                operationId = op, shipyardId = shipyardId, stationCraftId = station.craftId, shipCraftId = shipCraftId,
                partId = ctx.preview.partId, stageId = ctx.preview.stageId, propellantDefName = ctx.preview.propellantDefName,
                requestedKg = requestedKg > 0f ? requestedKg : amount, addedKg = added,
                stationBeforeKg = stationBeforeKg, stationAfterKg = stationAfterKg,
                shipBeforeKg = shipBeforeKg, shipAfterKg = shipAfterKg,
                tick = Find.TickManager?.TicksGame ?? -1
            };
            operations.Add(record);
            result.success = true;
            result.code = ShipyardRefuelCodes.Ok;
            result.addedKg = added;
            result.stationAfterKg = stationAfterKg;
            result.shipAfterKg = shipAfterKg;
            result.message = $"由本站加注完成：站体 #{station.craftId} → 船 #{shipCraftId} 目标罐 {ctx.preview.partId}" +
                             $"（{ctx.preview.propellantDefName}）实际 +{added:0.#} kg；站体剩余 {stationAfterKg:0.#} kg（保留 {stationReserve:0.#} kg），" +
                             $"船储罐合计 {shipBeforeKg:0.#} → {shipAfterKg:0.#} kg，操作 {op}。";
            return result;
        }

        /// <summary>按目标船 craftId 自动查找船坞订单后执行加注事务。</summary>
        public ShipyardRefuelResult TryRefuelForShip(int shipCraftId, float requestedKg, string? partId = null,
            int stageId = FuelingCore.AllStages, string? operationId = null)
        {
            int shipyardId = ResolveShipyardIdForCraft(shipCraftId);
            return TryRefuel(shipyardId, shipCraftId, requestedKg, partId, stageId, operationId);
        }

        private static int ResolveShipyardIdForCraft(int craftId)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft == null) return -1;
            ShipyardManager? manager = ShipyardManager.Instance;
            if (manager != null)
            {
                ShipyardRuntime? rt = manager.FindRuntimeForCraft(craftId);
                if (rt != null) return rt.shipyardId;
            }
            return craft.shipyardId;
        }

        // ── 预检/计划（只读）────────────────────────────────────────────

        private sealed class RefuelContext
        {
            public ShipyardRefuelPreview preview = new();
            public SpaceEntity? stationEntity;
            public CraftRecord? station;
            public CraftRecord? ship;
            public List<PropellantTankComponentData> donorTanks = new();
        }

        private RefuelContext BuildContext(int shipyardId, int shipCraftId, float requestedKg, string? partId, int stageId)
        {
            var ctx = new RefuelContext();
            ShipyardRefuelPreview p = ctx.preview;
            p.shipyardId = shipyardId;
            p.shipCraftId = shipCraftId;
            p.requestedKg = requestedKg;
            p.stageId = stageId;
            p.reserveFraction = Math.Clamp(StationReserveFraction, 0f, 0.95f);

            void Block(string code, string message)
            {
                p.blockers.Add(message);
                if (p.code == ShipyardRefuelCodes.Ok || string.IsNullOrEmpty(p.code)) p.code = code;
            }

            CraftFuelingService? fuel = CraftFuelingService.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (Current.Game == null || fuel == null || registry == null || sg == null)
            {
                Block(ShipyardRefuelCodes.InvalidRequest, "不在游戏内或缺少船籍/燃料/太空宿主，无法加注。");
                p.message = string.Join("；", p.blockers);
                return ctx;
            }
            CraftRecord? ship = registry.Get(shipCraftId);
            if (ship == null) { Block(ShipyardRefuelCodes.CraftMissing, $"找不到目标船 #{shipCraftId}。"); p.message = string.Join("；", p.blockers); return ctx; }
            ctx.ship = ship;
            ShipyardRuntime? rt = shipyardId >= 0 ? ShipyardManager.Instance?.Get(shipyardId) : null;
            ShipyardOrder? order = rt?.order;
            if (rt == null || order == null || order.craftId != shipCraftId || ship.shipyardId != shipyardId)
            {
                Block(ShipyardRefuelCodes.NoShipyardOrder, $"船 #{shipCraftId} 不是船坞 #{shipyardId} 当前订单的目标船。");
                p.message = string.Join("；", p.blockers);
                return ctx;
            }
            if (order.status != ShipyardOrderStatus.Completed)
            {
                Block(ShipyardRefuelCodes.OrderNotCompleted, $"船坞订单 {order.orderId} 尚未交付完工（{order.status}），不能在坞加注。");
                p.message = string.Join("；", p.blockers);
                return ctx;
            }
            Map? map = CraftRegistry.FindMap(ship.mapId);
            CraftRecord? station = map != null ? registry.GetBaseCraft(map) : null;
            if (map == null || rt.mapId != ship.mapId || station == null || station.isBaseCraft == false || station.craftId == ship.craftId)
            {
                Block(ShipyardRefuelCodes.StationMissing, $"船 #{shipCraftId} 不在船坞 #{shipyardId} 所在空间站图（mapId={ship.mapId}）上，无法由本站加注。");
                p.message = string.Join("；", p.blockers);
                return ctx;
            }
            ctx.station = station;
            p.stationCraftId = station.craftId;
            if (!CraftCapabilityService.Has(station, CraftCapabilities.Refuel))
                Block(ShipyardRefuelCodes.StationNoRefuel, $"站体 #{station.craftId} 没有可用的真实加注设备（Refuel 能力）。");
            SpaceEntity? stationEntity = station.entityId >= 0 ? sg.GetEntityById(station.entityId) : null;
            if (stationEntity == null)
                Block(ShipyardRefuelCodes.StationRuntimeMissing, $"站体 #{station.craftId} 没有可核实的运行时实体储罐。");
            ctx.stationEntity = stationEntity;
            List<PropellantTankComponentData> stationTanks = ShipyardFuelRuntime.CollectTanks(stationEntity);
            if (stationEntity != null && stationTanks.Count == 0)
                Block(ShipyardRefuelCodes.StationRuntimeMissing, $"站体 #{station.craftId} 的运行时实体上没有可用储罐。");

            FuelSummary shipFuel = fuel.GetActualFuel(shipCraftId);
            p.shipTotalActualKg = shipFuel.totalActualKg;
            p.shipTotalCapacityKg = shipFuel.totalCapacityKg;
            var options = new List<ShipyardRefuelTankOption>();
            for (int i = 0; i < shipFuel.tanks.Count; i++)
            {
                FuelTankRecord tank = shipFuel.tanks[i];
                if (tank == null || tank.isPayload) continue;
                string pid = tank.partId ?? "";
                if (pid.StartsWith("bld:", StringComparison.Ordinal)) continue; // 地图建筑罐不属已装件外部罐（离坞前另有校验）
                float cap = Math.Max(0f, tank.capacityKg);
                float actual = Math.Max(0f, tank.actualKg);
                float target = Math.Min(FuelingRules.EffectiveTargetKg(tank), cap);
                var opt = new ShipyardRefuelTankOption
                {
                    partId = pid, stageId = tank.stageId, defName = tank.partDefName ?? "",
                    propellantDefName = tank.propellantDefName ?? "", actualKg = actual, capacityKg = cap,
                    targetKg = target, freeKg = Math.Max(0f, target - actual)
                };
                if (!string.IsNullOrEmpty(opt.propellantDefName))
                {
                    for (int t = 0; t < stationTanks.Count; t++)
                    {
                        if (stationTanks[t] != null && stationTanks[t].capacityKg > 0.0
                            && string.Equals(stationTanks[t].propellantDefName, opt.propellantDefName, StringComparison.Ordinal))
                        { opt.compatibleWithStation = true; break; }
                    }
                }
                options.Add(opt);
            }
            if (options.Count == 0)
                Block(ShipyardRefuelCodes.NoExternalTank, $"船 #{shipCraftId} 没有已装件外部储罐可作为加注目标。");

            ShipyardRefuelTankOption? selected = null;
            if (!string.IsNullOrEmpty(partId))
            {
                for (int i = 0; i < options.Count; i++)
                {
                    if (!string.Equals(options[i].partId, partId, StringComparison.Ordinal)) continue;
                    if (stageId != FuelingCore.AllStages && options[i].stageId != stageId) continue;
                    selected = options[i];
                    break;
                }
                if (selected == null)
                    Block(ShipyardRefuelCodes.NoSuchTank, $"船 #{shipCraftId} 没有目标罐 {partId}（stage={stageId}）。");
            }
            else if (options.Count > 0)
            {
                ShipyardRefuelTankOption? fallbackCompatible = null;
                for (int i = 0; i < options.Count; i++)
                {
                    if (!options[i].compatibleWithStation) continue;
                    fallbackCompatible ??= options[i];
                    if (options[i].freeKg > FuelingRules.Epsilon) { selected = options[i]; break; }
                }
                if (selected == null)
                {
                    if (fallbackCompatible != null) Block(ShipyardRefuelCodes.TankFull, $"船 #{shipCraftId} 的兼容储罐均已满/无空余。");
                    else Block(ShipyardRefuelCodes.NoCompatibleTank, $"船 #{shipCraftId} 的已装件储罐没有与站体兼容的工质。");
                }
            }

            if (selected != null)
            {
                selected.selected = true;
                p.partId = selected.partId;
                p.stageId = selected.stageId;
                p.propellantDefName = selected.propellantDefName;
                p.shipTankActualKg = selected.actualKg;
                p.shipTankCapacityKg = selected.capacityKg;
                p.shipTankTargetKg = selected.targetKg;
                p.shipFreeKg = selected.freeKg;
                if (stageId != FuelingCore.AllStages && selected.stageId != stageId)
                    Block(ShipyardRefuelCodes.NoSuchTank, $"目标罐 {selected.partId} 不在 stage {stageId}。");
                ctx.donorTanks.Clear();
                for (int i = 0; i < stationTanks.Count; i++)
                {
                    PropellantTankComponentData tank = stationTanks[i];
                    if (tank == null || !(tank.capacityKg > 0.0)) continue;
                    if (!string.Equals(tank.propellantDefName, selected.propellantDefName, StringComparison.Ordinal)) continue;
                    ctx.donorTanks.Add(tank);
                }
                if (ctx.donorTanks.Count == 0)
                    Block(ShipyardRefuelCodes.NoCompatibleTank, $"站体 #{station.craftId} 没有与 {selected.propellantDefName} 兼容的真实运行时储罐。");
                else
                {
                    float actual = 0f, capacity = 0f;
                    for (int i = 0; i < ctx.donorTanks.Count; i++) { actual += (float)ctx.donorTanks[i].massKg; capacity += (float)ctx.donorTanks[i].capacityKg; }
                    p.stationActualKg = actual;
                    p.stationCapacityKg = capacity;
                    p.stationReserveKg = capacity * p.reserveFraction;
                    p.stationAvailableKg = Math.Max(0f, actual - p.stationReserveKg);
                    p.maxTransferKg = Math.Max(0f, Math.Min(p.stationAvailableKg, p.shipFreeKg));
                    if (requestedKg > FuelingRules.Epsilon)
                    {
                        if (requestedKg > p.stationAvailableKg + FuelingRules.Epsilon
                            && p.stationAvailableKg <= p.shipFreeKg + FuelingRules.Epsilon)
                        {
                            Block(ShipyardRefuelCodes.InsufficientStock,
                                $"本站可用量不足：请求 {requestedKg:0.#} kg，可用仅 {p.stationAvailableKg:0.#} kg（实存 {actual:0.#} / 容量 {capacity:0.#} kg，需保留 {p.stationReserveKg:0.#} kg）。");
                        }
                        else if (requestedKg > p.shipFreeKg + FuelingRules.Epsilon)
                        {
                            Block(ShipyardRefuelCodes.InsufficientCapacity,
                                $"目标罐空余不足：请求 {requestedKg:0.#} kg，空余仅 {p.shipFreeKg:0.#} kg（{selected.partId} 实存 {selected.actualKg:0.#} / 目标 {selected.targetKg:0.#} kg）。");
                        }
                        p.plannedKg = p.blockers.Count == 0 ? Math.Min(requestedKg, p.maxTransferKg) : 0f;
                    }
                    else
                    {
                        p.plannedKg = p.maxTransferKg;
                        if (p.stationAvailableKg <= FuelingRules.Epsilon)
                            Block(ShipyardRefuelCodes.InsufficientStock,
                                $"本站可用量不足（实存 {actual:0.#} / 容量 {capacity:0.#} kg，需保留 {p.stationReserveKg:0.#} kg）。");
                        else if (p.shipFreeKg <= FuelingRules.Epsilon)
                            Block(ShipyardRefuelCodes.TankFull, $"目标罐 {selected.partId} 已满/无空余。");
                    }
                }
            }
            p.shipTanks = options;
            p.allowed = p.blockers.Count == 0;
            if (!p.allowed && p.code == ShipyardRefuelCodes.Ok) p.code = ShipyardRefuelCodes.RefuelFailed;
            if (p.allowed)
                p.message = $"站体 #{p.stationCraftId} 可用 {p.stationAvailableKg:0.#} kg（实存 {p.stationActualKg:0.#}/{p.stationCapacityKg:0.#}，需保留 {p.stationReserveKg:0.#}）；" +
                            $"目标罐 {p.partId} 空余 {p.shipFreeKg:0.#} kg；本次 {p.plannedKg:0.#} kg（{p.propellantDefName}）。";
            else
                p.message = string.Join("；", p.blockers);
            return ctx;
        }
    }
}