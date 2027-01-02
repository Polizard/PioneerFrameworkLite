using System;
using System.Collections.Generic;
using System.Numerics;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>ShipPartDef → 纯核 CraftPartShape 的唯一适配口。设计器/船坞/性能/对接都从这里取外形，避免各自读字段。</summary>
    public static class CraftPartCatalog
    {
        private static readonly Dictionary<string, CraftPartShape> overrides = new(StringComparer.Ordinal);

        /// <summary>子模组/测试可在运行时覆盖/补录目录外形；同名 Def 仍优先（除非显式覆盖）。</summary>
        public static void RegisterOverride(string defName, CraftPartShape shape)
        {
            if (!string.IsNullOrEmpty(defName)) overrides[defName] = shape;
        }

        public static void ClearOverrides() => overrides.Clear();

        public static CraftPartShape FromDef(ShipPartDef def)
        {
            if (def == null) return default;
            Vector3 bounds = new(def.boundsX, def.boundsY, def.boundsZ);
            Vector3 folded = new(
                def.foldedBoundsX > 1e-5f ? def.foldedBoundsX : def.boundsX,
                def.foldedBoundsY > 1e-5f ? def.foldedBoundsY : def.boundsY,
                def.foldedBoundsZ > 1e-5f ? def.foldedBoundsZ : def.boundsZ);
            var names = new List<string>();
            var counts = new List<int>();
            if (def.assemblyCost != null)
            {
                foreach (ThingDefCountClass row in def.assemblyCost)
                {
                    if (row?.thingDef == null || row.count <= 0) continue;
                    names.Add(row.thingDef.defName);
                    counts.Add(row.count);
                }
            }
            CraftPartInterfaceDef[] interfaces = def.interfaces != null
                ? def.interfaces.ToArray()
                : Array.Empty<CraftPartInterfaceDef>();
            float thrust = def.nominalThrustNewtons > 0f ? def.nominalThrustNewtons : def.massFlowRate * def.exhaustVelocity;
            return new CraftPartShape
            {
                defName = def.defName,
                bounds = bounds,
                foldedBounds = folded,
                deployedClearance = new Vector3(def.deployedClearanceX, def.deployedClearanceY, def.deployedClearanceZ),
                folds = def.folds,
                requiresSocket = def.requiresSocket,
                surfaceMountable = def.surfaceMountable,
                fineOffsetMeters = def.fineOffsetRangeMeters,
                fineRotationDegrees = def.fineRotationRangeDegrees,
                interfaces = interfaces,
                massKg = def.massKg,
                tankCapacityKg = def.tankCapacityKg,
                powerSupplyWatts = def.powerSupplyWatts,
                powerDrawWatts = def.powerDrawWatts,
                crewCapacity = def.crewCapacity,
                thrustNewtons = thrust,
                exhaustVelocity = def.exhaustVelocity,
                massFlowRate = def.massFlowRate,
                materialDefNames = names.ToArray(),
                materialCounts = counts.ToArray()
            };
        }

        public static bool TryLookup(string defName, out CraftPartShape shape)
        {
            shape = default;
            if (string.IsNullOrEmpty(defName)) return false;
            if (overrides.TryGetValue(defName, out shape)) return true;
            ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(defName);
            if (def == null) return false;
            shape = FromDef(def);
            return true;
        }

        public static CraftPartShape LookupOrDefault(string defName)
        {
            return TryLookup(defName, out CraftPartShape shape) ? shape : new CraftPartShape
            {
                defName = defName,
                bounds = Vector3.One,
                foldedBounds = Vector3.One,
                surfaceMountable = true,
                interfaces = Array.Empty<CraftPartInterfaceDef>()
            };
        }
    }
}
