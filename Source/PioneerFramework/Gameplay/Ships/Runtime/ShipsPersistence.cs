using System.Collections.Generic;
using System.Numerics;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>核心设计数据与 RimWorld Scribe 的适配层；纯核文件本身不引用 Verse/Unity。</summary>
    internal static class ShipScribe
    {
        internal static void Vec3(string label, ref Vector3 v)
        {
            float x = v.X, y = v.Y, z = v.Z;
            Scribe_Values.Look(ref x, label + "_x", 0f);
            Scribe_Values.Look(ref y, label + "_y", 0f);
            Scribe_Values.Look(ref z, label + "_z", 0f);
            if (Scribe.mode == LoadSaveMode.LoadingVars) v = new Vector3(x, y, z);
        }

        internal static void Quat(string label, ref Quaternion q)
        {
            float x = q.X, y = q.Y, z = q.Z, w = q.W;
            Scribe_Values.Look(ref x, label + "_x", 0f);
            Scribe_Values.Look(ref y, label + "_y", 0f);
            Scribe_Values.Look(ref z, label + "_z", 0f);
            Scribe_Values.Look(ref w, label + "_w", 1f);
            if (Scribe.mode == LoadSaveMode.LoadingVars) q = new Quaternion(x, y, z, w);
        }
    }

    public partial class CraftPartInterfaceDef : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id", "socket");
            Scribe_Values.Look(ref kind, "kind", CraftMountKind.Surface);
            Scribe_Values.Look(ref x, "x", 0f);
            Scribe_Values.Look(ref y, "y", 0f);
            Scribe_Values.Look(ref z, "z", 0f);
            Scribe_Values.Look(ref normalX, "normalX", 0f);
            Scribe_Values.Look(ref normalY, "normalY", 0f);
            Scribe_Values.Look(ref normalZ, "normalZ", 0f);
            Scribe_Values.Look(ref upX, "upX", 0f);
            Scribe_Values.Look(ref upY, "upY", 0f);
            Scribe_Values.Look(ref upZ, "upZ", 0f);
            Scribe_Values.Look(ref width, "width", 0f);
            Scribe_Values.Look(ref height, "height", 0f);
            Scribe_Values.Look(ref allowRotation, "allowRotation", false);
            var rolls = new List<float>(allowedRollDegrees ?? System.Array.Empty<float>());
            Scribe_Collections.Look(ref rolls, "allowedRollDegrees", LookMode.Value);
            allowedRollDegrees = rolls?.ToArray() ?? System.Array.Empty<float>();
            Scribe_Values.Look(ref allowContinuousRotation, "allowContinuousRotation", false);
            Scribe_Values.Look(ref fineOffsetMeters, "fineOffsetMeters", 0f);
            Scribe_Values.Look(ref fineRotationDegrees, "fineRotationDegrees", 0f);
            Scribe_Values.Look(ref allowFolded, "allowFolded", true);
            Scribe_Values.Look(ref channelMinLength, "channelMinLength", 0f);
            Scribe_Values.Look(ref channelMaxLength, "channelMaxLength", 0f);
            Scribe_Values.Look(ref supportsTraversable, "supportsTraversable", false);
            Scribe_Values.Look(ref supportsMechanical, "supportsMechanical", false);
            Scribe_Values.Look(ref sharePower, "sharePower", false);
            Scribe_Values.Look(ref shareFuel, "shareFuel", false);
            Scribe_Values.Look(ref shareCargo, "shareCargo", false);
        }
    }

    public sealed partial class CraftHullSpec : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref instanceId, "instanceId", "hull");
            Scribe_Values.Look(ref defName, "defName", "");
            ShipScribe.Vec3("bounds", ref bounds);
            Scribe_Values.Look(ref mapWidth, "mapWidth", 0);
            Scribe_Values.Look(ref mapHeight, "mapHeight", 0);
            Scribe_Values.Look(ref hasMap, "hasMap", false);
            Scribe_Collections.Look(ref interfaces, "interfaces", LookMode.Deep);
            if (interfaces == null) interfaces = new List<CraftPartInterfaceDef>();
            Scribe_Values.Look(ref surfaceMountable, "surfaceMountable", true);
        }
    }

    public sealed partial class PartPlacement : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref instanceId, "instanceId", "");
            Scribe_Values.Look(ref defName, "defName", "");
            Scribe_Values.Look(ref parentPartId, "parentPartId", "");
            Scribe_Values.Look(ref parentInterfaceId, "parentInterfaceId", "");
            ShipScribe.Vec3("localPosition", ref localPosition);
            ShipScribe.Quat("localRotation", ref localRotation);
            ShipScribe.Vec3("fineOffset", ref fineOffset);
            Scribe_Values.Look(ref rollDegrees, "rollDegrees", 0f);
            Scribe_Values.Look(ref fineRotationDegrees, "fineRotationDegrees", 0f);
            Scribe_Values.Look(ref foldState, "foldState", CraftFoldState.Deployed);
            Scribe_Values.Look(ref cancelled, "cancelled", false);
            Scribe_Values.Look(ref stageId, "stageId", 0);
            Scribe_Values.Look(ref blockId, "blockId", -1);
            Scribe_Values.Look(ref hp, "hp", 100f);
            Scribe_Values.Look(ref condition, "condition", 1f);
            Scribe_Values.Look(ref isDestroyed, "isDestroyed", false);
        }

        public PartPlacement Clone()
        {
            return new PartPlacement
            {
                instanceId = instanceId,
                defName = defName,
                parentPartId = parentPartId,
                parentInterfaceId = parentInterfaceId,
                localPosition = localPosition,
                localRotation = localRotation,
                fineOffset = fineOffset,
                rollDegrees = rollDegrees,
                fineRotationDegrees = fineRotationDegrees,
                foldState = foldState,
                cancelled = cancelled,
                stageId = stageId,
                blockId = blockId
                , hp = hp, condition = condition, isDestroyed = isDestroyed
            };
        }
    }

    public sealed partial class CraftHullCell : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref x, "x", 0);
            Scribe_Values.Look(ref z, "z", 0);
        }
    }

    public sealed partial class CraftDesign : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref name, "name", "");
            Scribe_Values.Look(ref kind, "kind", CraftKind.Ship);
            Scribe_Deep.Look(ref hull, "hull");
            if (hull == null) hull = new CraftHullSpec();
            Scribe_Collections.Look(ref parts, "parts", LookMode.Deep);
            if (parts == null) parts = new List<PartPlacement>();
            Scribe_Collections.Look(ref hullCells, "hullCells", LookMode.Deep);
            if (hullCells == null) hullCells = new List<CraftHullCell>();
            Scribe_Values.Look(ref revision, "revision", 0);
            Scribe_Values.Look(ref isCommitted, "isCommitted", false);
        }

        public CraftDesign Clone()
        {
            var copy = new CraftDesign
            {
                designId = designId,
                name = name,
                kind = kind,
                revision = revision,
                isCommitted = isCommitted,
                hull = new CraftHullSpec
                {
                    instanceId = hull?.instanceId ?? "hull",
                    defName = hull?.defName ?? "",
                    bounds = hull?.bounds ?? new Vector3(10f, 4f, 10f),
                    mapWidth = hull?.mapWidth ?? 0,
                    mapHeight = hull?.mapHeight ?? 0,
                    hasMap = hull?.hasMap ?? false,
                    surfaceMountable = hull?.surfaceMountable ?? true,
                    interfaces = new List<CraftPartInterfaceDef>()
                }
            };
            if (hull?.interfaces != null)
                foreach (CraftPartInterfaceDef iface in hull.interfaces)
                    if (iface != null) copy.hull.interfaces.Add(iface);
            if (parts != null)
                foreach (PartPlacement p in parts)
                    if (p != null) copy.parts.Add(p.Clone());
            if (hullCells != null)
                foreach (CraftHullCell c in hullCells)
                    if (c != null) copy.hullCells.Add(new CraftHullCell(c.x, c.z));
            return copy;
        }
    }
}
