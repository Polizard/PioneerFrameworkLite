using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    /// <summary>纯数据的零件外形查询结果（运行时由 ShipPartDef 适配；测试可手填）。</summary>
    public struct CraftPartShape
    {
        public string defName;
        public Vector3 bounds;
        public Vector3 foldedBounds;
        public Vector3 deployedClearance;
        public bool folds;
        public bool requiresSocket;
        public bool surfaceMountable;
        public float fineOffsetMeters;
        public float fineRotationDegrees;
        public CraftPartInterfaceDef[] interfaces;

        // ── 性能/施工/订单用的目录元数据（运行时由 ShipPartDef 适配；缺省 0/空）──
        public float massKg;
        public float tankCapacityKg;
        public float powerSupplyWatts;
        public float powerDrawWatts;
        public float crewCapacity;
        public float thrustNewtons;
        public float exhaustVelocity;
        public float massFlowRate;
        public string[] materialDefNames;
        public int[] materialCounts;

        public Vector3 FoldedBounds
        {
            get
            {
                if (!folds) return bounds;
                return new Vector3(
                    foldedBounds.X > 1e-5f ? foldedBounds.X : bounds.X,
                    foldedBounds.Y > 1e-5f ? foldedBounds.Y : bounds.Y,
                    foldedBounds.Z > 1e-5f ? foldedBounds.Z : bounds.Z);
            }
        }
    }

    /// <summary>查找目录/测试注入的零件外形。返回 false = 未收录。</summary>
    public delegate bool CraftPartShapeLookup(string defName, out CraftPartShape shape);

    /// <summary>接口解析结果：接口定义 + 父件世界变换 + 接口世界位姿。</summary>
    public readonly struct ResolvedInterface
    {
        public readonly string ownerPartId;
        public readonly CraftPartInterfaceDef definition;
        public readonly Vector3 worldPosition;
        public readonly Quaternion worldRotation;
        public readonly Vector3 worldNormal;
        public readonly Vector3 worldRight;
        public readonly Vector3 worldUp;
        public readonly bool occupied;
        public readonly string occupantPartId;

        public ResolvedInterface(string ownerPartId, CraftPartInterfaceDef definition, Vector3 worldPosition,
            Quaternion worldRotation, Vector3 worldNormal, Vector3 worldRight, Vector3 worldUp,
            bool occupied, string occupantPartId)
        {
            this.ownerPartId = ownerPartId;
            this.definition = definition;
            this.worldPosition = worldPosition;
            this.worldRotation = worldRotation;
            this.worldNormal = worldNormal;
            this.worldRight = worldRight;
            this.worldUp = worldUp;
            this.occupied = occupied;
            this.occupantPartId = occupantPartId;
        }
    }

    /// <summary>Part 的世界变换（仅局部链计算结果，不含地图平移；地图平移只作用于整船）。</summary>
    public readonly struct PartWorldTransform
    {
        public readonly Vector3 position;
        public readonly Quaternion rotation;
        public readonly Vector3 center;
        public readonly Vector3 size;
        public readonly bool valid;

        public PartWorldTransform(Vector3 position, Quaternion rotation, Vector3 center, Vector3 size, bool valid)
        {
            this.position = position;
            this.rotation = rotation;
            this.center = center;
            this.size = size;
            this.valid = valid;
        }
    }

    /// <summary>有向包围盒（OBB）与 SAT 相交测试。用于安装碰撞、展开净空和对接几何。</summary>
    public readonly struct Obb
    {
        public readonly Vector3 center;
        public readonly Vector3 halfExtents;
        public readonly Quaternion rotation;

        public Obb(Vector3 center, Vector3 halfExtents, Quaternion rotation)
        {
            this.center = center;
            this.halfExtents = new Vector3(MathF.Abs(halfExtents.X), MathF.Abs(halfExtents.Y), MathF.Abs(halfExtents.Z));
            this.rotation = ShipMath.SafeNormalize(rotation);
        }

        public static Obb FromCenterSize(Vector3 center, Vector3 size, Quaternion rotation)
            => new(center, size * 0.5f, rotation);

        public Vector3 Axis(int index)
        {
            Vector3 axis = index switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
            return ShipMath.Rotate(axis, rotation);
        }

        public Vector3 ProjectExtent(Vector3 axis)
        {
            Vector3 ax = Axis(0), ay = Axis(1), az = Axis(2);
            return new Vector3(
                halfExtents.X * MathF.Abs(Vector3.Dot(ax, axis)) +
                halfExtents.Y * MathF.Abs(Vector3.Dot(ay, axis)) +
                halfExtents.Z * MathF.Abs(Vector3.Dot(az, axis)),
                0f, 0f);
        }

        public float ExtentAlong(Vector3 axis)
        {
            Vector3 ax = Axis(0), ay = Axis(1), az = Axis(2);
            return halfExtents.X * MathF.Abs(Vector3.Dot(ax, axis)) +
                   halfExtents.Y * MathF.Abs(Vector3.Dot(ay, axis)) +
                   halfExtents.Z * MathF.Abs(Vector3.Dot(az, axis));
        }

        public Vector3 Support(Vector3 direction)
        {
            Vector3 ax = Axis(0), ay = Axis(1), az = Axis(2);
            float sx = Vector3.Dot(direction, ax) >= 0 ? 1f : -1f;
            float sy = Vector3.Dot(direction, ay) >= 0 ? 1f : -1f;
            float sz = Vector3.Dot(direction, az) >= 0 ? 1f : -1f;
            return center + ax * (sx * halfExtents.X) + ay * (sy * halfExtents.Y) + az * (sz * halfExtents.Z);
        }

        public bool Overlaps(Obb other, float tolerance = 0f)
        {
            Vector3 delta = other.center - center;
            Vector3[] axes = new Vector3[15];
            Vector3 a0 = Axis(0), a1 = Axis(1), a2 = Axis(2);
            Vector3 b0 = other.Axis(0), b1 = other.Axis(1), b2 = other.Axis(2);
            axes[0] = a0; axes[1] = a1; axes[2] = a2;
            axes[3] = b0; axes[4] = b1; axes[5] = b2;
            axes[6] = Vector3.Cross(a0, b0);
            axes[7] = Vector3.Cross(a0, b1);
            axes[8] = Vector3.Cross(a0, b2);
            axes[9] = Vector3.Cross(a1, b0);
            axes[10] = Vector3.Cross(a1, b1);
            axes[11] = Vector3.Cross(a1, b2);
            axes[12] = Vector3.Cross(a2, b0);
            axes[13] = Vector3.Cross(a2, b1);
            axes[14] = Vector3.Cross(a2, b2);

            for (int i = 0; i < axes.Length; i++)
            {
                Vector3 axis = axes[i];
                float len2 = axis.LengthSquared();
                if (len2 < 1e-10f) continue;
                axis /= MathF.Sqrt(len2);
                float distance = MathF.Abs(Vector3.Dot(delta, axis));
                float ra = ExtentAlong(axis);
                float rb = other.ExtentAlong(axis);
                if (distance > ra + rb - MathF.Max(0f, tolerance)) return false;
            }
            return true;
        }

        public Vector3 ClosestPoint(Vector3 point)
        {
            Vector3 d = ShipMath.Rotate(point - center, Quaternion.Inverse(rotation));
            d = Vector3.Clamp(d, -halfExtents, halfExtents);
            return center + ShipMath.Rotate(d, rotation);
        }
    }

    /// <summary>
    /// 装配几何纯核：接口枚举、父子变换链、挂接姿态、碰撞/折叠净空校验。
    /// 设计器预览、施工落位、完工实体和太空渲染都调用这一份，禁止各自重算一套。
    /// </summary>
    public static class ShipGeometry
    {
        public const string HullPartId = "hull";

        private static readonly Vector3[] FaceNormals =
        [
            new(1f, 0f, 0f), new(-1f, 0f, 0f),
            new(0f, 1f, 0f), new(0f, -1f, 0f),
            new(0f, 0f, 1f), new(0f, 0f, -1f)
        ];

        private static readonly string[] FaceNames = ["+x", "-x", "+y", "-y", "+z", "-z"];

        public static CraftPartShape HullShape(CraftDesign design, CraftPartShapeLookup? lookup = null)
        {
            CraftHullSpec hull = design?.hull ?? new CraftHullSpec();
            CraftPartShape? defShape = null;
            if (lookup != null && !string.IsNullOrEmpty(hull.defName) && lookup(hull.defName, out CraftPartShape found))
                defShape = found;
            var interfaces = new List<CraftPartInterfaceDef>();
            if (hull.interfaces != null) interfaces.AddRange(hull.interfaces);
            if (defShape.HasValue && defShape.Value.interfaces != null)
                foreach (CraftPartInterfaceDef defInterface in defShape.Value.interfaces)
                    if (!interfaces.Exists(x => x != null && x.id == defInterface.id)) interfaces.Add(defInterface);
            return new CraftPartShape
            {
                defName = hull.defName,
                bounds = hull.bounds,
                foldedBounds = hull.bounds,
                deployedClearance = Vector3.Zero,
                folds = false,
                requiresSocket = false,
                surfaceMountable = hull.surfaceMountable,
                fineOffsetMeters = 0f,
                fineRotationDegrees = 0f,
                interfaces = interfaces.ToArray()
            };
        }

        public static CraftPartShape ShapeOf(PartPlacement placement, CraftPartShapeLookup? lookup, out bool found)
        {
            found = false;
            if (placement == null) return default;
            if (lookup != null && !string.IsNullOrEmpty(placement.defName) && lookup(placement.defName, out CraftPartShape shape))
            {
                found = true;
                return shape;
            }
            return new CraftPartShape
            {
                defName = placement.defName,
                bounds = Vector3.One,
                foldedBounds = Vector3.One,
                deployedClearance = Vector3.Zero,
                folds = false,
                surfaceMountable = true,
                interfaces = Array.Empty<CraftPartInterfaceDef>()
            };
        }

        /// <summary>父件全部可用接口（含占用标记）。ownerPartId = "" 表示船体根件。</summary>
        public static List<ResolvedInterface> EnumerateInterfaces(CraftDesign design, string ownerPartId,
            CraftPartShapeLookup? lookup = null)
        {
            var result = new List<ResolvedInterface>();
            if (design == null) return result;
            CraftPartShape shape;
            Vector3 ownerWorldPos;
            Quaternion ownerWorldRot;
            string resolvedOwner = ownerPartId ?? "";
            if (resolvedOwner.Length == 0 || resolvedOwner == (design.hull?.instanceId ?? HullPartId))
            {
                resolvedOwner = design.hull?.instanceId ?? HullPartId;
                shape = HullShape(design, lookup);
                ownerWorldPos = Vector3.Zero;
                ownerWorldRot = Quaternion.Identity;
            }
            else
            {
                PartPlacement? owner = design.FindPart(resolvedOwner);
                if (owner == null) return result;
                shape = ShapeOf(owner, lookup, out _);
                if (!TryResolveWorld(design, owner, lookup, out PartWorldTransform world)) return result;
                ownerWorldPos = world.position;
                ownerWorldRot = world.rotation;
            }

            var definitions = new List<CraftPartInterfaceDef>();
            if (shape.interfaces != null) definitions.AddRange(shape.interfaces);
            if (shape.surfaceMountable)
                foreach (CraftPartInterfaceDef surface in DynamicSurfaceInterfaces(shape, definitions))
                    definitions.Add(surface);

            // 占用标记：真实子件当前挂在哪个接口上。
            var occupied = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (PartPlacement part in design.ActiveParts)
                if (part.parentPartId == resolvedOwner && !string.IsNullOrEmpty(part.parentInterfaceId))
                    occupied[part.parentInterfaceId] = part.instanceId;

            foreach (CraftPartInterfaceDef def in definitions)
            {
                if (def == null || string.IsNullOrEmpty(def.id)) continue;
                Vector3 normal = def.Normal;
                Vector3 upHint = def.UpHint;
                ShipMath.OrthonormalBasis(normal, upHint, out Vector3 right, out Vector3 up, out Vector3 forward);
                Vector3 worldNormal = ShipMath.Rotate(normal, ownerWorldRot);
                Vector3 worldRight = ShipMath.Rotate(right, ownerWorldRot);
                Vector3 worldUp = ShipMath.Rotate(up, ownerWorldRot);
                Vector3 worldPos = ownerWorldPos + ShipMath.Rotate(def.LocalPosition, ownerWorldRot);
                Quaternion worldRot = ShipMath.SafeNormalize(ownerWorldRot * ShipMath.FromBasis(right, normal, up));
                occupied.TryGetValue(def.id, out string? occupant);
                result.Add(new ResolvedInterface(resolvedOwner, def, worldPos, worldRot, worldNormal,
                    worldRight, worldUp, !string.IsNullOrEmpty(occupant), occupant ?? ""));
            }
            return result;
        }

        public static bool TryGetInterface(CraftDesign design, string ownerPartId, string interfaceId,
            CraftPartShapeLookup? lookup, out ResolvedInterface resolved)
        {
            resolved = default;
            foreach (ResolvedInterface candidate in EnumerateInterfaces(design, ownerPartId, lookup))
                if (candidate.definition.id == interfaceId)
                {
                    resolved = candidate;
                    return true;
                }
            return false;
        }

        private static IEnumerable<CraftPartInterfaceDef> DynamicSurfaceInterfaces(CraftPartShape shape,
            List<CraftPartInterfaceDef> existing)
        {
            Vector3 half = shape.bounds * 0.5f;
            for (int i = 0; i < FaceNormals.Length; i++)
            {
                string id = "surface" + FaceNames[i];
                bool covered = false;
                for (int j = 0; j < existing.Count; j++)
                    if (existing[j] != null && existing[j].id == id) { covered = true; break; }
                if (covered) continue;
                Vector3 n = FaceNormals[i];
                Vector3 pos = new(n.X * half.X, n.Y * half.Y, n.Z * half.Z);
                Vector3 upHint = MathF.Abs(n.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY;
                float width, height;
                if (MathF.Abs(n.X) > 0.5f) { width = shape.bounds.Z; height = shape.bounds.Y; }
                else if (MathF.Abs(n.Y) > 0.5f) { width = shape.bounds.X; height = shape.bounds.Z; }
                else { width = shape.bounds.X; height = shape.bounds.Y; }
                yield return new CraftPartInterfaceDef
                {
                    id = id,
                    kind = CraftMountKind.Surface,
                    x = pos.X, y = pos.Y, z = pos.Z,
                    normalX = n.X, normalY = n.Y, normalZ = n.Z,
                    upX = upHint.X, upY = upHint.Y, upZ = upHint.Z,
                    width = width,
                    height = height,
                    allowRotation = true,
                    allowContinuousRotation = true,
                    fineOffsetMeters = 0f,
                    fineRotationDegrees = 0f
                };
            }
        }

        /// <summary>解析某件在船体局部系中的实际世界变换（不依赖地图）。</summary>
        public static bool TryResolveWorld(CraftDesign design, PartPlacement placement,
            CraftPartShapeLookup? lookup, out PartWorldTransform world)
        {
            world = default;
            if (design == null || placement == null) return false;
            var chain = new List<PartPlacement>();
            PartPlacement? current = placement;
            int guard = 0;
            while (current != null)
            {
                if (++guard > 256) return false;
                chain.Add(current);
                if (current.IsRoot) break;
                string parentId = current.parentPartId;
                if (parentId == (design.hull?.instanceId ?? HullPartId) || parentId == HullPartId)
                    break; // 直接挂在船体上，船体局部即世界
                current = design.FindPart(parentId);
                if (current == null) return false;
            }
            Vector3 pos = Vector3.Zero;
            Quaternion rot = Quaternion.Identity;
            bool attachedToHull = false;
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                PartPlacement node = chain[i];
                if (i == chain.Count - 1)
                {
                    // 最上层节点：若是根件或直挂船体的件，其 localPosition/localRotation 在船体系。
                    pos = node.localPosition;
                    rot = ShipMath.SafeNormalize(node.localRotation);
                    attachedToHull = node.parentPartId == (design.hull?.instanceId ?? HullPartId) || node.IsRoot;
                    continue;
                }
                pos = pos + ShipMath.Rotate(node.localPosition, rot);
                rot = ShipMath.SafeNormalize(rot * node.localRotation);
            }
            if (!attachedToHull)
            {
                // 父链缺失（不完整）
                return false;
            }
            CraftPartShape shape = ShapeOf(placement, lookup, out _);
            world = new PartWorldTransform(pos, rot, pos, shape.bounds, true);
            return true;
        }

        /// <summary>根件：挂在船体原点。若 parentPartId 为空视为自由根件。</summary>
        public static bool TryResolveWorldRaw(CraftDesign design, PartPlacement placement,
            CraftPartShapeLookup? lookup, out PartWorldTransform world)
        {
            world = default;
            if (design == null || placement == null) return false;
            var chain = new List<PartPlacement>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            PartPlacement? current = placement;
            while (current != null)
            {
                if (!string.IsNullOrEmpty(current.instanceId) && !seen.Add(current.instanceId)) return false;
                chain.Add(current);
                if (current.IsRoot) break;
                if (current.parentPartId == "hull" || current.parentPartId == (design.hull?.instanceId ?? HullPartId))
                    break;
                current = design.FindPart(current.parentPartId);
                if (current == null) return false;
            }
            Vector3 pos = Vector3.Zero;
            Quaternion rot = Quaternion.Identity;
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                PartPlacement node = chain[i];
                pos = pos + ShipMath.Rotate(node.localPosition, rot);
                rot = ShipMath.SafeNormalize(rot * node.localRotation);
            }
            CraftPartShape shape = ShapeOf(placement, lookup, out _);
            world = new PartWorldTransform(pos, rot, pos, shape.bounds, true);
            return true;
        }

        /// <summary>按接口生成一个初始放置（不改 design）：法线朝外、贴表面并留 gap，滚转可按选定额。</summary>
        public static bool TryCreatePlacement(CraftDesign design, string defName, string parentPartId,
            string interfaceId, CraftPartShapeLookup? lookup, out PartPlacement placement,
            out PartPlacementReport report, float rollDegrees = 0f, Vector3 fineOffset = default,
            float fineRotationDegrees = 0f, string? instanceId = null)
        {
            placement = null!;
            report = new PartPlacementReport();
            if (design == null) return false;
            CraftPartShape shape = default;
            bool known = lookup != null && !string.IsNullOrEmpty(defName) && lookup(defName, out shape);
            if (!known)
            {
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.MissingPartDef,
                    partId = instanceId ?? defName,
                    message = $"未收录的零件定义：{defName}"
                });
                return false;
            }
            string hullId = design.hull?.instanceId ?? HullPartId;
            string owner = string.IsNullOrEmpty(parentPartId) || parentPartId == HullPartId ? hullId : parentPartId;
            if (!TryGetInterface(design, owner, interfaceId, lookup, out ResolvedInterface iface))
            {
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.MissingInterface,
                    partId = instanceId ?? "",
                    interfaceId = interfaceId ?? "",
                    message = $"找不到挂接接口：{owner}/{interfaceId}"
                });
                return false;
            }
            if (iface.occupied)
            {
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.MissingInterface,
                    partId = instanceId ?? "",
                    interfaceId = interfaceId,
                    otherPartId = iface.occupantPartId,
                    message = $"接口 {interfaceId} 已被 {iface.occupantPartId} 占用"
                });
                return false;
            }
            if (!ValidateInterfaceForChild(shape, iface.definition, design, owner, interfaceId, instanceId ?? "", out CraftValidationIssue? kindIssue))
            {
                report.issues.Add(kindIssue!);
                return false;
            }

            Vector3 normal = iface.definition.Normal;
            ShipMath.OrthonormalBasis(normal, iface.definition.UpHint, out Vector3 right, out Vector3 up, out _);
            Quaternion baseRot = ShipMath.FromBasis(right, normal, up);
            float halfY = shape.bounds.Y * 0.5f;
            Vector3 basePos = iface.definition.LocalPosition + normal * (halfY + ShipMath.DefaultGapMeters);
            placement = new PartPlacement
            {
                instanceId = string.IsNullOrEmpty(instanceId) ? AllocatePartId(design, defName) : instanceId!,
                defName = defName,
                parentPartId = owner,
                parentInterfaceId = interfaceId,
                localPosition = basePos + fineOffset,
                localRotation = ShipMath.SafeNormalize(baseRot * ShipMath.RollAroundLocalY(rollDegrees + fineRotationDegrees)),
                fineOffset = fineOffset,
                rollDegrees = rollDegrees,
                fineRotationDegrees = fineRotationDegrees,
                // 可折叠件默认收拢安装；但接口明确禁止折叠安装时改用展开态（随后照常校验展开碰撞）。
                foldState = shape.folds && iface.definition.allowFolded ? CraftFoldState.Folded : CraftFoldState.Deployed
            };
            report = ValidatePlacement(design, placement, lookup);
            return true;
        }

        private static bool ValidateInterfaceForChild(CraftPartShape shape, CraftPartInterfaceDef iface,
            CraftDesign design, string owner, string interfaceId, string partId, out CraftValidationIssue? issue)
        {
            issue = null;
            if (iface.kind == CraftMountKind.Docking)
            {
                issue = new CraftValidationIssue
                {
                    code = CraftValidationCode.InterfaceKindMismatch, partId = partId, interfaceId = interfaceId,
                    message = $"接口 {interfaceId} 是对接接口，不能挂外部零件"
                };
                return false;
            }
            if (shape.requiresSocket && iface.kind != CraftMountKind.Socket)
            {
                issue = new CraftValidationIssue
                {
                    code = CraftValidationCode.InterfaceKindMismatch, partId = partId, interfaceId = interfaceId,
                    message = $"零件 {shape.defName} 需要实体安装座；接口 {interfaceId} 是动态表面"
                };
                return false;
            }
            return true;
        }

        public static string AllocatePartId(CraftDesign design, string defName)
        {
            int n = design.parts.Count + 1;
            string prefix = string.IsNullOrEmpty(defName) ? "part" : defName;
            string id;
            do
            {
                id = prefix + "#" + n.ToString();
                n++;
            } while (design.FindPart(id) != null);
            return id;
        }

        /// <summary>给设计加一件。通过接口挂接时自动计算初始位置/朝向；失败也返回 placement 供预览。</summary>
        public static bool TryAddPart(CraftDesign design, string defName, string parentPartId, string interfaceId,
            CraftPartShapeLookup lookup, out PartPlacement? placement, out PartPlacementReport report,
            float rollDegrees = 0f, Vector3 fineOffset = default, float fineRotationDegrees = 0f,
            string? instanceId = null, bool addEvenIfInvalid = false)
        {
            placement = null;
            if (!TryCreatePlacement(design, defName, parentPartId, interfaceId, lookup, out PartPlacement created,
                out report, rollDegrees, fineOffset, fineRotationDegrees, instanceId))
                return false;
            placement = created;
            if (!report.CanInstall && !addEvenIfInvalid) return false;
            design.parts.Add(created);
            return report.CanInstall;
        }

        /// <summary>删除零件及其所有后代（保持设计树一致）。</summary>
        public static int RemovePartCascade(CraftDesign design, string instanceId)
        {
            if (design == null || string.IsNullOrEmpty(instanceId)) return 0;
            var toRemove = new HashSet<string>(StringComparer.Ordinal) { instanceId };
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (PartPlacement p in design.parts)
                {
                    if (p == null || p.cancelled) continue;
                    if (toRemove.Contains(p.parentPartId) && toRemove.Add(p.instanceId)) changed = true;
                }
            }
            int removed = 0;
            foreach (PartPlacement p in design.parts)
            {
                if (p == null || p.cancelled) continue;
                if (!toRemove.Contains(p.instanceId)) continue;
                p.cancelled = true;
                removed++;
            }
            return removed;
        }

        /// <summary>单件放置校验：挂接条件、微调范围、安装/展开碰撞分开给出。</summary>
        public static PartPlacementReport ValidatePlacement(CraftDesign design, PartPlacement placement,
            CraftPartShapeLookup? lookup, bool reportDeployed = true)
        {
            var report = new PartPlacementReport { mountValid = true, foldedValid = true, deployedValid = true };
            if (design == null || placement == null)
            {
                report.mountValid = report.foldedValid = report.deployedValid = false;
                return report;
            }
            CraftPartShape shape = ShapeOf(placement, lookup, out bool found);
            if (!found)
            {
                report.mountValid = report.foldedValid = report.deployedValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.MissingPartDef,
                    partId = placement.instanceId,
                    message = $"未收录的零件定义：{placement.defName}"
                });
                return report;
            }
            if (string.IsNullOrEmpty(placement.instanceId))
            {
                report.mountValid = report.foldedValid = report.deployedValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.InvalidTransform,
                    partId = placement.instanceId,
                    message = "零件实例缺少稳定 ID"
                });
                return report;
            }
            if (placement.foldState == CraftFoldState.Folded && !shape.folds)
            {
                report.mountValid = false;
                report.foldedValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.FoldedNotSupported,
                    partId = placement.instanceId,
                    message = $"{shape.defName} 不是可折叠零件"
                });
            }

            ResolvedInterface? iface = null;
            if (!placement.IsRoot)
            {
                PartPlacement? parent = design.FindPart(placement.parentPartId);
                bool parentIsHull = placement.parentPartId == (design.hull?.instanceId ?? HullPartId) || placement.parentPartId == HullPartId;
                if (parent == null && !parentIsHull)
                {
                    report.mountValid = report.foldedValid = report.deployedValid = false;
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.MissingParent,
                        partId = placement.instanceId,
                        otherPartId = placement.parentPartId,
                        message = $"父件不存在：{placement.parentPartId}"
                    });
                    return report;
                }
                // 环检测
                string walk = placement.parentPartId;
                int guard = 0;
                while (!string.IsNullOrEmpty(walk) && walk != HullPartId && walk != (design.hull?.instanceId ?? HullPartId))
                {
                    if (walk == placement.instanceId || ++guard > 256)
                    {
                        report.mountValid = report.foldedValid = report.deployedValid = false;
                        report.issues.Add(new CraftValidationIssue
                        {
                            code = CraftValidationCode.ParentCycle,
                            partId = placement.instanceId,
                            message = "挂接关系存在环"
                        });
                        return report;
                    }
                    walk = design.FindPart(walk)?.parentPartId ?? "";
                }
                if (string.IsNullOrEmpty(placement.parentInterfaceId))
                {
                    report.mountValid = false;
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.MissingInterface,
                        partId = placement.instanceId,
                        otherPartId = placement.parentPartId,
                        message = "子件未记录挂接接口"
                    });
                }
                else if (!TryGetInterface(design, placement.parentPartId, placement.parentInterfaceId, lookup, out ResolvedInterface resolved))
                {
                    report.mountValid = false;
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.MissingInterface,
                        partId = placement.instanceId,
                        interfaceId = placement.parentInterfaceId,
                        message = $"接口不存在：{placement.parentPartId}/{placement.parentInterfaceId}"
                    });
                }
                else
                {
                    iface = resolved;
                    if (!ValidateInterfaceForChild(shape, resolved.definition, design, resolved.ownerPartId,
                            resolved.definition.id, placement.instanceId, out CraftValidationIssue? kindIssue))
                    {
                        report.mountValid = false;
                        report.issues.Add(kindIssue!);
                    }
                    else
                    {
                        // 占用：同一接口不允许两个有效子件。
                        foreach (PartPlacement other in design.ActiveParts)
                        {
                            if (ReferenceEquals(other, placement) || other.instanceId == placement.instanceId) continue;
                            if (other.parentPartId == placement.parentPartId && other.parentInterfaceId == placement.parentInterfaceId)
                            {
                                report.mountValid = false;
                                report.issues.Add(new CraftValidationIssue
                                {
                                    code = CraftValidationCode.MissingInterface,
                                    partId = placement.instanceId,
                                    otherPartId = other.instanceId,
                                    interfaceId = placement.parentInterfaceId,
                                    message = $"接口已被 {other.instanceId} 占用"
                                });
                                break;
                            }
                        }
                        ValidateMountFit(shape, placement, resolved.definition, report);
                        ValidateFineTuning(shape, placement, resolved.definition, report);
                    }
                }
            }
            else
            {
                if (!IsFinite(placement.localPosition) || !IsFinite(placement.localRotation))
                {
                    report.mountValid = false;
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.InvalidTransform,
                        partId = placement.instanceId,
                        message = "根件位置或旋转非有限值"
                    });
                }
            }

            if (!TryResolveWorldRaw(design, placement, lookup, out PartWorldTransform world))
            {
                report.mountValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.MissingParent,
                    partId = placement.instanceId,
                    message = "父链无法解析"
                });
                return report;
            }
            Vector3 installedSize = placement.foldState == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
            Vector3 deployedSize = shape.bounds;
            Vector3 clearance = shape.folds ? shape.deployedClearance : Vector3.Zero;
            Vector3 deployedSizeWithClearance = deployedSize + clearance * 2f;
            Obb installed = Obb.FromCenterSize(world.position, installedSize, world.rotation);
            Obb deployed = Obb.FromCenterSize(world.position, deployedSizeWithClearance, world.rotation);

            Obb hullObb = new(Vector3.Zero, (design.hull?.bounds ?? Vector3.Zero) * 0.5f, Quaternion.Identity);
            if (hullObb.halfExtents.LengthSquared() > 1e-8f && hullObb.Overlaps(installed, 0.001f))
            {
                bool targetIsHull = placement.parentPartId == HullPartId || placement.parentPartId == (design.hull?.instanceId ?? HullPartId);
                if (!targetIsHull)
                {
                    report.mountValid = false;
                    report.foldedValid = false;
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.Collision,
                        partId = placement.instanceId,
                        otherPartId = HullPartId,
                        message = $"与船体碰撞：{shape.defName}",
                        worldPosition = world.position
                    });
                }
            }
            if (hullObb.halfExtents.LengthSquared() > 1e-8f && hullObb.Overlaps(deployed, 0.001f))
            {
                bool targetIsHull = placement.parentPartId == HullPartId || placement.parentPartId == (design.hull?.instanceId ?? HullPartId);
                if (!targetIsHull)
                {
                    report.deployedValid = false;
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.DeployedCollision,
                        partId = placement.instanceId,
                        otherPartId = HullPartId,
                        message = $"展开状态与船体碰撞：{shape.defName}",
                        worldPosition = world.position,
                        deployedOnly = true
                    });
                }
            }

            foreach (PartPlacement other in design.ActiveParts)
            {
                if (other == null || ReferenceEquals(other, placement) || other.instanceId == placement.instanceId) continue;
                CraftPartShape otherShape = ShapeOf(other, lookup, out _);
                if (!TryResolveWorldRaw(design, other, lookup, out PartWorldTransform otherWorld)) continue;
                Vector3 otherInstalledSize = other.foldState == CraftFoldState.Folded ? otherShape.FoldedBounds : otherShape.bounds;
                Obb otherInstalled = Obb.FromCenterSize(otherWorld.position, otherInstalledSize, otherWorld.rotation);
                if (otherInstalled.Overlaps(installed, 0.001f))
                {
                    report.mountValid = false;
                    report.foldedValid = false;
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.Collision,
                        partId = placement.instanceId,
                        otherPartId = other.instanceId,
                        message = $"安装碰撞：{shape.defName} 与 {otherShape.defName}",
                        worldPosition = world.position
                    });
                }
                if (reportDeployed)
                {
                    Vector3 otherDeployedSize = otherShape.bounds + (otherShape.folds ? otherShape.deployedClearance * 2f : Vector3.Zero);
                    Obb otherDeployed = Obb.FromCenterSize(otherWorld.position, otherDeployedSize, otherWorld.rotation);
                    if (otherDeployed.Overlaps(deployed, 0.001f))
                    {
                        report.deployedValid = false;
                        report.issues.Add(new CraftValidationIssue
                        {
                            code = CraftValidationCode.DeployedClearanceBlocked,
                            partId = placement.instanceId,
                            otherPartId = other.instanceId,
                            message = $"展开净空受阻：{shape.defName} 与 {otherShape.defName}",
                            worldPosition = world.position,
                            deployedOnly = true
                        });
                    }
                }
            }
            if (!report.mountValid) report.foldedValid = false;
            return report;
        }

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        private static bool IsFinite(Quaternion q) => float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);

        private static void ValidateMountFit(CraftPartShape shape, PartPlacement placement,
            CraftPartInterfaceDef iface, PartPlacementReport report)
        {
            Vector3 installed = placement.foldState == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
            // 子件局部 X 对应接口 right，局部 Z 对应接口 up；宽度不足时拒绝。
            // 按安装滚转角计算接触面在接口平面上的投影尺寸（45° 时 X/Z 不再等于零件原宽/高）。
            // 微调旋转是接口允许的小范围修正，不重复收紧承托面宽/高；实际碰撞仍由 OBB 校验负责。
            float radians = placement.rollDegrees * MathF.PI / 180f;
            float c = MathF.Abs(MathF.Cos(radians));
            float s = MathF.Abs(MathF.Sin(radians));
            float projectedWidth = installed.X * c + installed.Z * s;
            float projectedHeight = installed.X * s + installed.Z * c;
            if (iface.width > 0f && projectedWidth > iface.width + 0.01f)
            {
                report.mountValid = false;
                report.foldedValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.InterfaceTooSmall,
                    partId = placement.instanceId,
                    interfaceId = iface.id,
                    message = $"接口宽度不足：{shape.defName} 需要 {projectedWidth:F2}m，接口 {iface.id} 只有 {iface.width:F2}m"
                });
            }
            if (iface.height > 0f && projectedHeight > iface.height + 0.01f)
            {
                report.mountValid = false;
                report.foldedValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.InterfaceTooSmall,
                    partId = placement.instanceId,
                    interfaceId = iface.id,
                    message = $"接口高度不足：{shape.defName} 需要 {projectedHeight:F2}m，接口 {iface.id} 只有 {iface.height:F2}m"
                });
            }
            if (placement.foldState == CraftFoldState.Folded && !iface.allowFolded)
            {
                report.mountValid = false;
                report.foldedValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.InterfaceKindMismatch,
                    partId = placement.instanceId,
                    interfaceId = iface.id,
                    message = $"接口 {iface.id} 不允许折叠安装"
                });
            }
        }

        private static void ValidateFineTuning(CraftPartShape shape, PartPlacement placement,
            CraftPartInterfaceDef iface, PartPlacementReport report)
        {
            float allowedOffset = iface.fineOffsetMeters > 0f ? iface.fineOffsetMeters
                : shape.fineOffsetMeters > 0f ? shape.fineOffsetMeters : ShipMath.DefaultFineOffsetMeters;
            float allowedRot = iface.fineRotationDegrees > 0f ? iface.fineRotationDegrees
                : shape.fineRotationDegrees > 0f ? shape.fineRotationDegrees : ShipMath.DefaultFineRotationDegrees;
            float offset = placement.fineOffset.Length();
            if (offset > allowedOffset + 0.005f)
            {
                report.mountValid = false;
                report.foldedValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.FineOffsetOutOfRange,
                    partId = placement.instanceId,
                    interfaceId = iface.id,
                    message = $"微调平移超限：{offset:F2}m > {allowedOffset:F2}m"
                });
            }
            if (MathF.Abs(placement.fineRotationDegrees) > allowedRot + 0.05f)
            {
                report.mountValid = false;
                report.foldedValid = false;
                report.issues.Add(new CraftValidationIssue
                {
                    code = CraftValidationCode.FineRotationOutOfRange,
                    partId = placement.instanceId,
                    interfaceId = iface.id,
                    message = $"微调旋转超限：{placement.fineRotationDegrees:F1}° > {allowedRot:F1}°"
                });
            }
            // 旋转允许集合：连续旋转时任意 roll；离散时必须命中允许角；不允许旋转时只能 0。
            if (!iface.allowRotation)
            {
                if (MathF.Abs(placement.rollDegrees) > 0.05f)
                {
                    report.mountValid = false;
                    report.foldedValid = false;
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.RotationNotAllowed,
                        partId = placement.instanceId,
                        interfaceId = iface.id,
                        message = $"接口 {iface.id} 不允许旋转"
                    });
                }
            }
            else if (!iface.allowContinuousRotation)
            {
                float[] allowed = iface.allowedRollDegrees ?? Array.Empty<float>();
                if (allowed.Length == 0)
                {
                    if (MathF.Abs(NormalizeDegrees(placement.rollDegrees)) > 0.05f)
                    {
                        report.mountValid = false;
                        report.foldedValid = false;
                        report.issues.Add(new CraftValidationIssue
                        {
                            code = CraftValidationCode.RotationNotAllowed,
                            partId = placement.instanceId,
                            interfaceId = iface.id,
                            message = $"接口 {iface.id} 只允许 0° 安装"
                        });
                    }
                }
                else
                {
                    bool ok = false;
                    foreach (float angle in allowed)
                        if (MathF.Abs(NormalizeDegrees(placement.rollDegrees - angle)) < 0.05f) { ok = true; break; }
                    if (!ok)
                    {
                        report.mountValid = false;
                        report.foldedValid = false;
                        report.issues.Add(new CraftValidationIssue
                        {
                            code = CraftValidationCode.RotationNotAllowed,
                            partId = placement.instanceId,
                            interfaceId = iface.id,
                            message = $"滚转角 {placement.rollDegrees:F1}° 不在接口 {iface.id} 允许集合内"
                        });
                    }
                }
            }
        }

        public static float NormalizeDegrees(float degrees)
        {
            float d = degrees % 360f;
            if (d > 180f) d -= 360f;
            if (d <= -180f) d += 360f;
            return d;
        }

        /// <summary>全设计校验：重复 ID、缺失/环、挂接、碰撞、折叠净空；按 partId 定位。</summary>
        public static CraftValidationReport ValidateAll(CraftDesign design, CraftPartShapeLookup? lookup)
        {
            var report = new CraftValidationReport();
            if (design == null) return report;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (PartPlacement part in design.parts)
            {
                if (part == null || part.cancelled) continue;
                if (string.IsNullOrEmpty(part.instanceId) || !seen.Add(part.instanceId))
                {
                    report.issues.Add(new CraftValidationIssue
                    {
                        code = CraftValidationCode.DuplicateInstanceId,
                        partId = part.instanceId,
                        message = $"零件实例 ID 重复或为空：{part.instanceId}"
                    });
                }
            }
            foreach (PartPlacement part in design.parts)
            {
                if (part == null || part.cancelled) continue;
                PartPlacementReport single = ValidatePlacement(design, part, lookup);
                foreach (CraftValidationIssue issue in single.issues)
                {
                    // 碰撞按实例 ID 去重：同一对件只报一次（发生在较小实例上），避免全设计清单重复。
                    if ((issue.code == CraftValidationCode.Collision || issue.code == CraftValidationCode.DeployedClearanceBlocked || issue.code == CraftValidationCode.DeployedCollision) &&
                        !string.IsNullOrEmpty(issue.otherPartId) &&
                        string.CompareOrdinal(part.instanceId, issue.otherPartId) > 0)
                        continue;
                    report.issues.Add(issue);
                }
            }
            return report;
        }
    }
}
