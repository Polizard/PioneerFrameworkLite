using System;
using System.Collections.Generic;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>离坞映射：已装件 instanceId ↔ 新独立实体上的 SpacePart.partId（稳定顺序，供燃料账/实体罐核对复用）。</summary>
    public sealed class ShipyardLeaveDockPartMapping : IExposable
    {
        public string instanceId = "";
        public int partId = -1;

        public void ExposeData()
        {
            Scribe_Values.Look(ref instanceId, "instanceId", "");
            Scribe_Values.Look(ref partId, "partId", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) instanceId ??= "";
        }
    }

    /// <summary>由真实已装件构建出的待注册离坞实体（含外部 Part/损伤/燃料/控制/推进；不含编队/地图绑定，由离坞事务负责）。</summary>
    public sealed class ShipyardBuiltShip
    {
        public SpaceEntity entity = null!;
        public int cabinPartId = 1;
        public List<ShipyardLeaveDockPartMapping> parts = new();
        public float fuelKg;
        public float fuelCapacityKg;
        public int propulsionNetworkCount;
        public bool hasControlCore;
        public bool hasUsableThruster;
        public List<string> notes = new();
    }

    /// <summary>
    /// T8 离坞物理：把在建船的真实 `CraftRecord.installedParts`（含 HP/condition/isDestroyed + 真实燃料账实量）
    /// 还原为独立实体上的外部 Part 与显式推进池：
    /// · 第 0 件 = 舱盒（地图载体，partId=1，几何 = 新内部图尺寸）；第 i 个已装件 = partId 2+i（与 installedParts 非取消顺序一一对应）；
    /// · 燃料只按 FuelSummary/实体罐实量写入（不按 Def.tankInitialKg 初始化；损毁罐按泄漏记 0，调用方预检会先拦截有油损毁罐）；
    /// · 推进用显式 PropulsionData（PropulsionFromParts=false），避免有图实体在后续 InvalidateStats 时被 `BuildForMapless` 的 HasMap 守卫清空；
    /// · 物理状态（编队继承站体运动、位置偏移不与站体重叠、挂图/MarkLaunched）由 ShipyardLeaveDockService 的事务完成。
    /// </summary>
    public static class ShipyardShipEntityBuilder
    {
        public static bool TryBuild(CraftRecord? craft, FuelSummary? fuel, int mapWidth, int mapHeight,
            int entityId, int groupId, out ShipyardBuiltShip? built, out string error)
        {
            built = null;
            error = "";
            if (craft == null) { error = "缺少待离坞船籍。"; return false; }
            if (fuel == null) { error = "缺少该船燃料账（真实燃料是唯一权威）。"; return false; }
            if (mapWidth <= 0 || mapHeight <= 0) { error = $"内部图尺寸无效：{mapWidth}x{mapHeight}。"; return false; }
            if (entityId < 0 || groupId < 0) { error = "需先分配独立实体/编队 ID。"; return false; }

            var active = new List<PartPlacement>();
            if (craft.installedParts != null)
            {
                for (int i = 0; i < craft.installedParts.Count; i++)
                {
                    PartPlacement? p = craft.installedParts[i];
                    if (p == null || p.cancelled) continue;
                    active.Add(p);
                }
            }
            if (active.Count + 1 > DesignPartAssembler.MaxTotalParts)
            {
                error = $"已装件 {active.Count} 件 + 舱盒超过整船部件上限 {DesignPartAssembler.MaxTotalParts}。";
                return false;
            }

            var spec = new RocketDesignSpec
            {
                rocketDefName = craft.name ?? "", CabinType = RocketCabinType.None, frameSize = 1,
                mapWidth = mapWidth, mapHeight = mapHeight, fuelAmount = 0f,
                parts = new List<DesignPartSpec>(active.Count)
            };
            var defs = new List<ShipPartDef?>(active.Count);
            for (int i = 0; i < active.Count; i++)
            {
                PartPlacement p = active[i];
                if (string.IsNullOrEmpty(p.defName)) { error = $"已装件 #{i}（{p.instanceId}）缺少 defName。"; return false; }
                ShipPartDef? def = null;
                try { def = DefDatabase<ShipPartDef>.GetNamedSilentFail(p.defName); } catch { }
                if (def == null) { error = $"已装件 #{i}（{p.instanceId}）的 ShipPartDef `{p.defName}` 缺失。"; return false; }
                defs.Add(def);
                spec.parts.Add(new DesignPartSpec
                {
                    defName = p.defName, category = string.IsNullOrEmpty(def.category) ? "misc" : def.category,
                    quantity = 1, parallelCount = 1, installPosition = "", stageId = p.stageId, blockId = p.blockId,
                    useExplicitPose = true,
                    localPosition = new DVector3(p.localPosition.X, p.localPosition.Y, p.localPosition.Z),
                    localRotation = new DQuaternion(p.localRotation.X, p.localRotation.Y, p.localRotation.Z, p.localRotation.W),
                    parentIndex = -1
                });
            }

            List<SpacePart> parts;
            SpacePart cabin;
            try
            {
                parts = DesignPartAssembler.BuildParts(spec, mapWidth, mapHeight, out cabin,
                    includeUnknownDefs: false, includeCabin: true, stageGapMeters: 0f);
            }
            catch (Exception e)
            {
                error = "按已装件装配外部 Part 异常：" + e.Message;
                return false;
            }
            if (parts == null || parts.Count != active.Count + 1 || cabin == null)
            {
                error = $"按已装件装配数量不符：已装件 {active.Count}，装配 {parts?.Count ?? 0}（含舱盒）。";
                return false;
            }
            if (cabin.partId != 1) { error = $"舱盒 partId 应为 1，实际 {cabin.partId}。"; return false; }

            var fuelByKey = new Dictionary<string, FuelTankRecord>(StringComparer.Ordinal);
            for (int i = 0; i < fuel.tanks.Count; i++)
            {
                FuelTankRecord? t = fuel.tanks[i];
                if (t == null) continue;
                bool externalPartTank = !t.isPayload && !t.isManual
                    && !(t.partId ?? "").StartsWith("bld:", StringComparison.Ordinal);
                if (!externalPartTank)
                {
                    if (Math.Max(0f, t.actualKg) > 0.5f)
                    {
                        error = $"燃料账里有非已装件储罐 {t.Key}（{t.actualKg:0.#} kg），离坞只迁移已装件储罐；请先处理该燃料。";
                        return false;
                    }
                    continue;
                }
                if (fuelByKey.ContainsKey(t.Key)) { error = $"燃料账存在重复储罐键 {t.Key}。"; return false; }
                fuelByKey[t.Key] = t;
            }

            var desiredTankMass = new List<(PropellantTankComponentData tank, double massKg)>();
            float fuelKg = 0f, fuelCapKg = 0f;
            for (int i = 0; i < active.Count; i++)
            {
                PartPlacement p = active[i];
                ShipPartDef def = defs[i]!;
                SpacePart part = parts[i + 1];
                if (part.partId != 2 + i) { error = $"已装件 #{i} 的实体 partId 应为 {2 + i}，实际 {part.partId}。"; return false; }
                part.hp = Math.Clamp(p.hp, 0f, SpacePart.MaxHp);
                part.condition = Math.Clamp(p.condition, 0f, 1f);
                part.isDestroyed = p.isDestroyed;

                if (!(def.tankCapacityKg > 0f)) continue;
                string key = "stage" + p.stageId + ":" + p.instanceId;
                if (!fuelByKey.TryGetValue(key, out FuelTankRecord? tankRecord))
                {
                    error = $"燃料账缺少已装储罐 {p.instanceId}（stage {p.stageId}）的记录，不能按 Def 初始化。";
                    return false;
                }
                if (Math.Abs(tankRecord.capacityKg - def.tankCapacityKg) > 1e-3f)
                {
                    error = $"储罐 {p.instanceId} 账本容量 {tankRecord.capacityKg:0.##} 与 Def {def.tankCapacityKg:0.##} 不一致。";
                    return false;
                }
                PropellantTankComponentData? tankComp = part.GetComponent<PropellantTankComponentData>();
                if (tankComp == null)
                {
                    error = $"已装件 {p.instanceId}（{p.defName}）声明 tankCapacityKg={def.tankCapacityKg:0.##} 但装配出的 Part 没有 PropellantTankComponentData（缺 presets）。";
                    return false;
                }
                if (Math.Abs(tankComp.capacityKg - def.tankCapacityKg) > 1e-3)
                {
                    error = $"储罐 {p.instanceId} 实体容量 {tankComp.capacityKg:0.##} 与 Def {def.tankCapacityKg:0.##} 不一致。";
                    return false;
                }
                double desired = p.isDestroyed ? 0.0 : Math.Clamp((double)tankRecord.actualKg, 0.0, tankComp.capacityKg);
                if (p.isDestroyed && tankRecord.actualKg > 0.5f)
                {
                    error = $"损毁储罐 {p.instanceId} 仍登记 {tankRecord.actualKg:0.#} kg 燃料，拒绝静默丢弃。";
                    return false;
                }
                tankComp.massKg = desired;
                desiredTankMass.Add((tankComp, desired));
                fuelKg += (float)desired;
                fuelCapKg += (float)tankComp.capacityKg;
            }
            // 账本里余额>0却对不上任何已装件的储罐：不静默丢弃。
            for (int i = 0; i < fuel.tanks.Count; i++)
            {
                FuelTankRecord? t = fuel.tanks[i];
                if (t == null || t.isPayload || t.isManual) continue;
                if ((t.partId ?? "").StartsWith("bld:", StringComparison.Ordinal)) continue;
                bool matched = false;
                for (int a = 0; a < active.Count; a++)
                    if (active[a].instanceId == t.partId && active[a].stageId == t.stageId) { matched = true; break; }
                if (!matched && Math.Max(0f, t.actualKg) > 0.5f)
                {
                    error = $"燃料账储罐 {t.Key}（{t.actualKg:0.#} kg）对不上已装件，拒绝离坞丢油。";
                    return false;
                }
            }

            int factionId = craft.factionId >= 0 ? craft.factionId : (Faction.OfPlayer?.loadID ?? -1);
            var entity = new SpaceEntity(entityId, factionId)
            {
                GroupId = groupId, HasMap = false, IsMovable = true, IsCollidable = true,
                IsAffectedByGravity = true, CanInteract = true, IsSelectable = true
            };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetRotation(DQuaternion.identity);
            entity.SetParts(parts);
            // 零件 → 显式推进池（只补空一次）；之后把真实按罐实量写回（BuildForMapless 的 SyncCombinedTankFuel 会按容量摊平，必须还原）。
            entity.HasMap = false;
            PartPropulsionBuilder.BuildForMapless(entity);
            for (int i = 0; i < desiredTankMass.Count; i++) desiredTankMass[i].tank.massKg = desiredTankMass[i].massKg;
            entity.PropulsionFromParts = false; // 显式推进：有图后 InvalidateStats 不再按零件重建/清空
            entity.InvalidatePropulsion();

            bool hasThruster = false, hasControl = false;
            for (int i = 0; i < parts.Count; i++)
            {
                SpacePart part = parts[i];
                if (part == null || part.isDestroyed) continue;
                EngineComponentData? engine = part.GetComponent<EngineComponentData>();
                if (engine != null && engine.massFlowRate > 0f && engine.exhaustVelocity > 0f) hasThruster = true;
                if (part.GetComponent<ControlCoreComponentData>() != null) hasControl = true;
            }
            if (entity.RequiresControlCore && !entity.HasIntactControlCore) hasControl = false;

            var mappings = new List<ShipyardLeaveDockPartMapping>(active.Count);
            for (int i = 0; i < active.Count; i++) mappings.Add(new ShipyardLeaveDockPartMapping { instanceId = active[i].instanceId, partId = 2 + i });
            var result = new ShipyardBuiltShip
            {
                entity = entity, cabinPartId = 1, parts = mappings, fuelKg = fuelKg, fuelCapacityKg = fuelCapKg,
                propulsionNetworkCount = entity.propulsion.Count, hasControlCore = hasControl, hasUsableThruster = hasThruster
            };
            result.notes.Add($"由 {active.Count} 个真实已装件 + 舱盒装配 {parts.Count} 个 Part；燃料 {fuelKg:0.#}/{fuelCapKg:0.#} kg；推进 {entity.propulsion.Count} 个网络。");
            built = result;
            return true;
        }
    }
}