using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 地图视图模式。Interior = 默认内部视图（优先甲板/殖民者）；Exterior = 完整外观；Section = 按高度剖切。
    /// 三者都只影响显示与拾取，不改物理、碰撞、可走格或设备运行（交接稿 §4.2）。
    /// </summary>
    public enum ShipViewMode
    {
        Interior = 0,
        Exterior = 1,
        Section = 2
    }

    /// <summary>单个外部件的显示反馈位。运行时由选择/悬停/状态提供器叠加；纯核只做透传与过滤。</summary>
    [Flags]
    public enum ShipPartVisualFlags
    {
        None = 0,
        Selected = 1,
        Hovered = 2,
        Conflict = 4,
        Working = 8,
        /// <summary>非已安装件：订单/船坞定位用的设计目标轮廓（不可拾取）。</summary>
        Ghost = 16,
        Focused = 32
    }

    /// <summary>
    /// 地图显示与交互的调参（公开常量，便于子模组/测试按同一口径核对）。
    /// 地图相机是自上而下的正交投影：XZ 决定屏幕位置，Y 只决定深度遮挡。
    /// 因此显示 Y 用“基准高度 + 真实高度 × DepthScale”压缩，保证最近缩放下仍在近裁面之内；
    /// 高度排序、剖切与内部视图过滤一律使用真实局部高度（heightBottom/heightTop），不用压缩值。
    /// </summary>
    public static class ShipMapViewTuning
    {
        /// <summary>外部件绘制基准高度（米）。沿用原型在 1.7 地图相机下实测的值：略高于地面，压在原地表/墙体之上。</summary>
        public const float DrawElevation = 8.6f;

        /// <summary>真实高度 → 显示深度（Y）的压缩系数。只影响深度遮挡/相机近裁面，不改变 XZ 投影。</summary>
        public const float DepthScale = 0.05f;

        /// <summary>镜头可超出外部件包围盒的边距（米）。</summary>
        public const float CameraMargin = 8f;

        /// <summary>视口裁剪余量（米）；宁可多画几个也不因取整/视差漏画。</summary>
        public const float ViewCullMargin = 8f;

        /// <summary>内部视图：覆盖地图范围且顶部高于此值的上层结构隐藏（避免舱顶炮塔等遮挡甲板与殖民者）。</summary>
        public const float InteriorCeilingHeight = 2f;

        public const float SectionDefaultHeight = 2f;
        public const float SectionDefaultMin = -2f;
        public const float SectionDefaultMax = 8f;

        /// <summary>重复点击同一投影堆叠时，鼠标像素移动在此范围内视为“继续循环候选”。</summary>
        public const float CyclePixelTolerance = 6f;

        /// <summary>原版 CameraDriver.Update 的 rootPos clamp 内边界（米）；外边界 = 地图尺寸 - 2。</summary>
        public const float VanillaCameraMin = 2f;
        public const float VanillaCameraMargin = 2f;

        public const float HeightEpsilon = 0.001f;
        public const float MinPartSize = 0.05f;

        /// <summary>快照重建最小间隔（帧）。用于发现 installedParts 变化，不平摊到每帧。</summary>
        public const int SnapshotCheckFrames = 15;
    }

    /// <summary>外部件的稳定引用（craftId + 实例 ID）。不参与存档；仅用于本次会话的显示/选择。</summary>
    public readonly struct ShipPartKey : IEquatable<ShipPartKey>
    {
        public readonly int craftId;
        public readonly string instanceId;

        public ShipPartKey(int craftId, string instanceId)
        {
            this.craftId = craftId;
            this.instanceId = instanceId ?? "";
        }

        public static ShipPartKey None => new(-1, "");

        public bool IsValid => craftId >= 0 && !string.IsNullOrEmpty(instanceId);

        public static ShipPartKey Of(in ShipExteriorPart part) => new(part.craftId, part.instanceId);

        public bool Equals(ShipPartKey other)
            => craftId == other.craftId && string.Equals(instanceId, other.instanceId, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ShipPartKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(craftId, instanceId ?? "");

        public static bool operator ==(ShipPartKey a, ShipPartKey b) => a.Equals(b);
        public static bool operator !=(ShipPartKey a, ShipPartKey b) => !a.Equals(b);

        public override string ToString() => instanceId + "@" + craftId;
    }

    /// <summary>选中外部件的公开描述（HUD/订单窗口/子模组只读使用；一次性快照，不引用 PartPlacement）。</summary>
    public readonly struct ShipPartSelection
    {
        public readonly int craftId;
        public readonly string craftName;
        public readonly string instanceId;
        public readonly string defName;
        public readonly string label;
        public readonly bool installed;
        public readonly Vector3 mapPosition;
        public readonly float height;
        public readonly ShipPartVisualFlags flags;

        public ShipPartSelection(int craftId, string craftName, string instanceId, string defName, string label,
            bool installed, Vector3 mapPosition, float height, ShipPartVisualFlags flags)
        {
            this.craftId = craftId;
            this.craftName = craftName ?? "";
            this.instanceId = instanceId ?? "";
            this.defName = defName ?? "";
            this.label = string.IsNullOrEmpty(label) ? defName ?? "" : label;
            this.installed = installed;
            this.mapPosition = mapPosition;
            this.height = height;
            this.flags = flags;
        }

        /// <summary>从纯快照构造（纯测试/子模组也可用）。</summary>
        public static ShipPartSelection FromPart(in ShipExteriorPart part)
            => new(part.craftId, part.craftName, part.instanceId, part.defName, part.label, part.installed,
                part.center, part.heightCenter, part.flags);
    }

    /// <summary>
    /// 当前地图上一个外部件的纯显示快照。运行时由 CraftRecord.installedParts + ShipGeometry + CraftPartCatalog 换算，
    /// 之后只读；不持有 PartPlacement/CraftRecord 引用，切图/读档后不会悬挂。
    /// </summary>
    public struct ShipExteriorPart
    {
        public int craftId;
        public string craftName;
        public string instanceId;
        public string defName;
        public string label;
        public string category;

        /// <summary>显示空间中心（米）：XZ = 地图坐标，Y = DrawElevation + 真实局部 Y × DepthScale。</summary>
        public Vector3 center;
        public Quaternion rotation;
        public Vector3 size;

        /// <summary>真实高度（相对甲板基准，米）：用于内部视图过滤、高度剖切与前后遮挡排序。</summary>
        public float heightCenter;
        public float heightBottom;
        public float heightTop;

        /// <summary>XZ 投影是否与地图矩形（[0,mapSizeX]×[0,mapSizeZ]）重叠。内部视图据此隐藏遮挡甲板的上层结构。</summary>
        public bool overlapsMap;

        /// <summary>true = 已安装（可拾取）；false = 设计目标/施工轮廓（只显示，不可拾取）。</summary>
        public bool installed;

        public ShipPartVisualFlags flags;

        public Obb Bounds => new(center, size * 0.5f, rotation);
    }

    /// <summary>一次射线拾取命中。depth 为从射线起点到 OBB 入射面的距离（方向已归一化），越小越靠近相机。</summary>
    public struct ShipPickHit
    {
        public int partIndex;
        public float depth;
        public int craftId;
        public string instanceId;
    }

    /// <summary>当前地图的镜头可用范围。widened=false 时必须严格按原版 clamp（value,min,max）处理。</summary>
    public struct ShipCameraBounds
    {
        public bool widened;
        public float minX;
        public float maxX;
        public float minZ;
        public float maxZ;
        public float vanillaMinX;
        public float vanillaMaxX;
        public float vanillaMinZ;
        public float vanillaMaxZ;
        public float partMinX;
        public float partMaxX;
        public float partMinZ;
        public float partMaxZ;
        public int visibleParts;
    }

    /// <summary>
    /// 地图外显示/拾取的纯几何与规则（无 Verse/Unity 依赖，纯测试直接覆盖）。
    /// 坐标约定与 CraftMapMath 一致：originX/originZ 直接作为场景米原点，局部 (x,z) 按 yawSteps 旋转后相加；
    /// 连续坐标不做取整（CraftMapMath.LocalMetersToMapUnity 面向格索引，会取整，显示/拾取不能走它）。
    /// </summary>
    public static class ShipMapViewCore
    {
        // ── 坐标/几何 ───────────────────────────────────────────────

        /// <summary>与 CraftMapMath.RotateCell 完全相同的 90° 旋转，但保留浮点连续坐标。</summary>
        public static (float x, float z) RotateLocal(float x, float z, int yawSteps)
        {
            switch (((yawSteps % 4) + 4) % 4)
            {
                case 1: return (z, -x);
                case 2: return (-x, -z);
                case 3: return (-z, x);
                default: return (x, z);
            }
        }

        /// <summary>船体局部米 → 地图显示空间（含 yaw 旋转、基准高度与深度压缩）。</summary>
        public static Vector3 MapPoint(int originX, int originZ, int yawSteps, Vector3 localMeters,
            float drawElevation = ShipMapViewTuning.DrawElevation, float depthScale = ShipMapViewTuning.DepthScale)
        {
            (float x, float z) = RotateLocal(localMeters.X, localMeters.Z, yawSteps);
            return new Vector3(originX + x, drawElevation + localMeters.Y * depthScale, originZ + z);
        }

        /// <summary>船体局部旋转 → 地图旋转（左乘 yaw，和 CraftMapMath.LocalRotationToMap 一致）。</summary>
        public static Quaternion MapRotation(int yawSteps, Quaternion localRotation)
        {
            Quaternion local = ShipMath.SafeNormalize(localRotation);
            int steps = ((yawSteps % 4) + 4) % 4;
            if (steps == 0) return local;
            Quaternion yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, steps * MathF.PI * 0.5f);
            return ShipMath.SafeNormalize(yaw * local);
        }

        /// <summary>由船体局部变换构造显示快照（运行时与纯测试共用，保证换算只有一份）。</summary>
        public static ShipExteriorPart CreatePart(
            int craftId, string? craftName, string? instanceId, string? defName, string? label, string? category,
            int originX, int originZ, int yawSteps,
            Vector3 localMeters, Quaternion localRotation, Vector3 size,
            int mapSizeX, int mapSizeZ,
            bool installed = true, ShipPartVisualFlags flags = ShipPartVisualFlags.None)
        {
            Vector3 s = new(
                MathF.Max(MathF.Abs(size.X), ShipMapViewTuning.MinPartSize),
                MathF.Max(MathF.Abs(size.Y), ShipMapViewTuning.MinPartSize),
                MathF.Max(MathF.Abs(size.Z), ShipMapViewTuning.MinPartSize));
            Vector3 center = MapPoint(originX, originZ, yawSteps, localMeters);
            Quaternion rotation = MapRotation(yawSteps, localRotation);
            Obb obb = new(center, s * 0.5f, rotation);
            float halfY = obb.ExtentAlong(Vector3.UnitY);
            XzExtents(obb, out float minX, out float maxX, out float minZ, out float maxZ);
            return new ShipExteriorPart
            {
                craftId = craftId,
                craftName = craftName ?? "",
                instanceId = instanceId ?? "",
                defName = defName ?? "",
                label = string.IsNullOrEmpty(label) ? defName ?? "" : label!,
                category = category ?? "",
                center = center,
                rotation = rotation,
                size = s,
                heightCenter = localMeters.Y,
                heightBottom = localMeters.Y - halfY,
                heightTop = localMeters.Y + halfY,
                overlapsMap = OverlapsMap(minX, maxX, minZ, maxZ, mapSizeX, mapSizeZ),
                installed = installed,
                flags = flags
            };
        }

        /// <summary>OBB 在世界 X/Z 轴上的投影 AABB（旋转/斜置件不能用中心±尺寸/2 代替）。</summary>
        public static void XzExtents(in Obb obb, out float minX, out float maxX, out float minZ, out float maxZ)
        {
            float ex = obb.ExtentAlong(Vector3.UnitX);
            float ez = obb.ExtentAlong(Vector3.UnitZ);
            minX = obb.center.X - ex;
            maxX = obb.center.X + ex;
            minZ = obb.center.Z - ez;
            maxZ = obb.center.Z + ez;
        }

        /// <summary>XZ 投影是否与地图矩形 [0,sizeX]×[0,sizeZ] 相交（仅边界相切不算）。</summary>
        public static bool OverlapsMap(float minX, float maxX, float minZ, float maxZ, int mapSizeX, int mapSizeZ)
        {
            if (mapSizeX <= 0 || mapSizeZ <= 0) return false;
            return maxX > 0f && minX < mapSizeX && maxZ > 0f && minZ < mapSizeZ;
        }

        // ── 视图过滤 ───────────────────────────────────────────────

        /// <summary>
        /// 当前模式下该件是否绘制。注意：Selected/Hovered 状态不改变可见性；隐藏件不拦截输入。
        /// · Interior：轮廓外设备全可见；覆盖地图范围的低层件（顶部 ≤ InteriorCeilingHeight）可见；
        ///   覆盖地图范围的上层结构隐藏，避免挡住甲板与殖民者。
        /// · Exterior：全部可见。
        /// · Section：底部低于剖切面的件可见（含被内部视图隐藏的叠层/底部设备）。
        /// 设计 Ghost 始终可见（订单定位目标），但不可拾取。
        /// </summary>
        public static bool IsVisible(in ShipExteriorPart part, ShipViewMode mode, float sectionHeight)
        {
            if (!part.installed) return true;
            switch (mode)
            {
                case ShipViewMode.Interior:
                    return !part.overlapsMap || part.heightTop <= ShipMapViewTuning.InteriorCeilingHeight + ShipMapViewTuning.HeightEpsilon;
                case ShipViewMode.Section:
                    return part.heightBottom <= sectionHeight + ShipMapViewTuning.HeightEpsilon;
                default:
                    return true;
            }
        }

        /// <summary>可拾取 = 已安装 且 当前可见（Ghost/隐藏件不拦截输入）。</summary>
        public static bool IsPickable(in ShipExteriorPart part, ShipViewMode mode, float sectionHeight)
            => part.installed && IsVisible(part, mode, sectionHeight);

        /// <summary>视口裁剪：与相机可视矩形（XZ，米）加余量后相交才绘制。</summary>
        public static bool IsInView(in ShipExteriorPart part, float viewMinX, float viewMaxX, float viewMinZ, float viewMaxZ,
            float margin = ShipMapViewTuning.ViewCullMargin)
        {
            Obb obb = part.Bounds;
            XzExtents(obb, out float minX, out float maxX, out float minZ, out float maxZ);
            return maxX >= viewMinX - margin && minX <= viewMaxX + margin
                && maxZ >= viewMinZ - margin && minZ <= viewMaxZ + margin;
        }

        /// <summary>高度剖切滑块范围：覆盖当前所有已安装件的真实高度，并保留默认可调区间。</summary>
        public static void SectionRange(IReadOnlyList<ShipExteriorPart> parts, out float minHeight, out float maxHeight)
        {
            minHeight = ShipMapViewTuning.SectionDefaultMin;
            maxHeight = ShipMapViewTuning.SectionDefaultMax;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    ShipExteriorPart p = parts[i];
                    if (!p.installed) continue;
                    if (p.heightBottom < minHeight) minHeight = p.heightBottom;
                    if (p.heightTop > maxHeight) maxHeight = p.heightTop;
                }
            }
            if (maxHeight < minHeight + 1f) maxHeight = minHeight + 1f;
        }

        // ── 射线拾取 ───────────────────────────────────────────────

        /// <summary>
        /// 射线 vs 有向包围盒（slab，先把射线旋到 OBB 局部系；支持斜置/任意 3D 旋转）。
        /// 方向会先归一化，depth = 进入距离；射线起点在盒内时 depth = 0。返回 false = 未命中。
        /// </summary>
        public static bool RayObb(Vector3 origin, Vector3 direction, in Obb obb, out float depth)
        {
            depth = 0f;
            float len2 = direction.LengthSquared();
            if (len2 < 1e-12f) return false;
            Vector3 dir = direction / MathF.Sqrt(len2);
            Quaternion inv = Quaternion.Inverse(obb.rotation);
            Vector3 ro = ShipMath.Rotate(origin - obb.center, inv);
            Vector3 rd = ShipMath.Rotate(dir, inv);
            float tMin = 0f;
            float tMax = float.PositiveInfinity;
            for (int axis = 0; axis < 3; axis++)
            {
                float o = axis == 0 ? ro.X : axis == 1 ? ro.Y : ro.Z;
                float d = axis == 0 ? rd.X : axis == 1 ? rd.Y : rd.Z;
                float h = axis == 0 ? obb.halfExtents.X : axis == 1 ? obb.halfExtents.Y : obb.halfExtents.Z;
                if (MathF.Abs(d) < 1e-8f)
                {
                    if (o < -h || o > h) return false;
                    continue;
                }
                float invD = 1f / d;
                float t1 = (-h - o) * invD;
                float t2 = (h - o) * invD;
                if (t1 > t2) (t1, t2) = (t2, t1);
                if (t1 > tMin) tMin = t1;
                if (t2 < tMax) tMax = t2;
                if (tMin > tMax) return false;
            }
            depth = tMin;
            return true;
        }

        /// <summary>
        /// 汇总拾取命中：仅已安装且当前可见件；按真实 3D 深度（射线入射距离）由近到远排序。
        /// 聚焦某船时：若该船有命中，只返回该船候选（遮挡的别船不抢输入）；若该船无命中，返回全部候选，
        /// 让运行时可以“点别船即切换聚焦”。未命中返回空列表（调用方不得消费事件）。
        /// </summary>
        public static void PickHits(IReadOnlyList<ShipExteriorPart> parts, Vector3 rayOrigin, Vector3 rayDirection,
            ShipViewMode mode, float sectionHeight, int focusCraftId, List<ShipPickHit> hits)
        {
            hits.Clear();
            if (parts == null) return;
            for (int i = 0; i < parts.Count; i++)
            {
                ShipExteriorPart p = parts[i];
                if (!p.installed || !IsVisible(p, mode, sectionHeight)) continue;
                Obb obb = p.Bounds;
                if (!RayObb(rayOrigin, rayDirection, obb, out float depth)) continue;
                hits.Add(new ShipPickHit { partIndex = i, depth = depth, craftId = p.craftId, instanceId = p.instanceId });
            }
            if (hits.Count == 0) return;
            hits.Sort(CompareHits);
            if (focusCraftId < 0) return;
            bool hasFocused = false;
            for (int i = 0; i < hits.Count; i++)
                if (hits[i].craftId == focusCraftId) { hasFocused = true; break; }
            if (!hasFocused) return;
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].craftId != focusCraftId) hits.RemoveAt(i);
        }

        private static int CompareHits(ShipPickHit a, ShipPickHit b)
        {
            int c = a.depth.CompareTo(b.depth);
            if (c != 0) return c;
            c = b.partIndex.CompareTo(a.partIndex);
            if (c != 0) return c;
            c = a.craftId.CompareTo(b.craftId);
            if (c != 0) return c;
            return string.CompareOrdinal(a.instanceId ?? "", b.instanceId ?? "");
        }

        // ── 镜头范围 ───────────────────────────────────────────────

        /// <summary>
        /// 计算当前地图的镜头范围：原版 [2, size-2] 与所有可见外部件 XZ AABB + 边距 的并集。
        /// 没有可见外部件（或显示关闭）时 widened=false，WidenClamp 必须严格回退到原版 (min,max)。
        /// 注意：可见性按当前视图/剖切过滤；被隐藏的件不得放宽镜头。
        /// </summary>
        public static ShipCameraBounds ComputeCameraBounds(int mapSizeX, int mapSizeZ, IReadOnlyList<ShipExteriorPart> parts,
            ShipViewMode mode, float sectionHeight, int focusCraftId, bool enabled, float margin = ShipMapViewTuning.CameraMargin)
        {
            float vMinX = ShipMapViewTuning.VanillaCameraMin;
            float vMaxX = MathF.Max(vMinX, mapSizeX - ShipMapViewTuning.VanillaCameraMargin);
            float vMinZ = ShipMapViewTuning.VanillaCameraMin;
            float vMaxZ = MathF.Max(vMinZ, mapSizeZ - ShipMapViewTuning.VanillaCameraMargin);
            var b = new ShipCameraBounds
            {
                widened = false,
                minX = vMinX, maxX = vMaxX, minZ = vMinZ, maxZ = vMaxZ,
                vanillaMinX = vMinX, vanillaMaxX = vMaxX, vanillaMinZ = vMinZ, vanillaMaxZ = vMaxZ,
                partMinX = float.PositiveInfinity, partMaxX = float.NegativeInfinity,
                partMinZ = float.PositiveInfinity, partMaxZ = float.NegativeInfinity,
                visibleParts = 0
            };
            if (!enabled || parts == null || mapSizeX <= 0 || mapSizeZ <= 0) return b;
            int visible = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                ShipExteriorPart p = parts[i];
                if (!IsVisible(p, mode, sectionHeight)) continue;
                visible++;
                Obb obb = p.Bounds;
                XzExtents(obb, out float minX, out float maxX, out float minZ, out float maxZ);
                if (minX < b.partMinX) b.partMinX = minX;
                if (maxX > b.partMaxX) b.partMaxX = maxX;
                if (minZ < b.partMinZ) b.partMinZ = minZ;
                if (maxZ > b.partMaxZ) b.partMaxZ = maxZ;
            }
            b.visibleParts = visible;
            if (visible == 0) return b;
            b.minX = MathF.Min(vMinX, b.partMinX - margin);
            b.maxX = MathF.Max(vMaxX, b.partMaxX + margin);
            b.minZ = MathF.Min(vMinZ, b.partMinZ - margin);
            b.maxZ = MathF.Max(vMaxZ, b.partMaxZ + margin);
            const float eps = 1e-4f;
            b.widened = b.minX < vMinX - eps || b.maxX > vMaxX + eps || b.minZ < vMinZ - eps || b.maxZ > vMaxZ + eps;
            return b;
        }

        /// <summary>替换 CameraDriver.Update 里的 rootPos.x clamp：widened 时用扩展范围，否则严格原版。</summary>
        public static float WidenClampX(float value, float vanillaMin, float vanillaMax, in ShipCameraBounds bounds)
            => bounds.widened ? Math.Clamp(value, bounds.minX, bounds.maxX) : Math.Clamp(value, vanillaMin, vanillaMax);

        /// <summary>替换 CameraDriver.Update 里的 rootPos.z clamp。</summary>
        public static float WidenClampZ(float value, float vanillaMin, float vanillaMax, in ShipCameraBounds bounds)
            => bounds.widened ? Math.Clamp(value, bounds.minZ, bounds.maxZ) : Math.Clamp(value, vanillaMin, vanillaMax);

        /// <summary>显示顺序：按真实高度从低到高画（高的后画压在上面）；同一高度按 craftId/instanceId 稳定排序。把索引写入 order。</summary>
        public static void BuildDrawOrder(IReadOnlyList<ShipExteriorPart> parts, List<int> order)
        {
            order.Clear();
            if (parts == null) return;
            for (int i = 0; i < parts.Count; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                ShipExteriorPart pa = parts[a];
                ShipExteriorPart pb = parts[b];
                int c = pa.heightCenter.CompareTo(pb.heightCenter);
                if (c != 0) return c;
                c = pa.heightTop.CompareTo(pb.heightTop);
                if (c != 0) return c;
                c = pa.craftId.CompareTo(pb.craftId);
                if (c != 0) return c;
                return string.CompareOrdinal(pa.instanceId ?? "", pb.instanceId ?? "");
            });
        }
    }

    /// <summary>
    /// 视图交互状态机（纯核）：模式、聚焦、选择、候选循环、悬停、切图清理。
    /// 运行时 ShipMapViewService 只负责把快照/射线/事件喂进来；规则可纯测试。
    /// </summary>
    public sealed class ShipViewState
    {
        public int MapId = -1;
        public int MapSizeX;
        public int MapSizeZ;

        public bool Enabled = true;
        public ShipViewMode Mode = ShipViewMode.Interior;
        public float SectionHeight = ShipMapViewTuning.SectionDefaultHeight;
        public int FocusCraftId = -1;

        public ShipPartKey Selected = ShipPartKey.None;
        public ShipPartKey Hovered = ShipPartKey.None;
        /// <summary>HUD 候选行悬停（与场景悬停分开，避免 HUD 鼠标经过时清掉场景高亮）。</summary>
        public ShipPartKey HudHovered = ShipPartKey.None;

        /// <summary>最近一次点击的候选列表（按深度由近到远，按下标循环）。</summary>
        public readonly List<ShipPartKey> Candidates = new();
        public int CandidateCursor = -1;

        public Vector2 LastClickPixel;
        public bool HasLastClick;

        private readonly List<ShipPickHit> hitScratch = new();

        /// <summary>切换地图：清理本图瞬态（选择/悬停/候选/聚焦），保留用户视图偏好（模式/开关/剖切高度）。返回 true = 地图变了。</summary>
        public bool SwitchMap(int mapId, int sizeX, int sizeZ)
        {
            if (MapId == mapId && MapSizeX == sizeX && MapSizeZ == sizeZ) return false;
            MapId = mapId;
            MapSizeX = sizeX;
            MapSizeZ = sizeZ;
            ResetTransient();
            return true;
        }

        /// <summary>清掉所有依附于某张地图/某艘船的瞬态；模式与开关保留。</summary>
        public void ResetTransient()
        {
            Selected = ShipPartKey.None;
            Hovered = ShipPartKey.None;
            HudHovered = ShipPartKey.None;
            Candidates.Clear();
            CandidateCursor = -1;
            HasLastClick = false;
            LastClickPixel = default;
            FocusCraftId = -1;
        }

        public void ClearSelection()
        {
            Selected = ShipPartKey.None;
            Candidates.Clear();
            CandidateCursor = -1;
            HasLastClick = false;
        }

        /// <summary>外部选择（HUD/订单/脚本）：只接受仍存在于快照里的件；清掉候选循环但保留聚焦。</summary>
        public bool SelectKey(IReadOnlyList<ShipExteriorPart> parts, ShipPartKey key)
        {
            if (!key.IsValid || parts == null) return false;
            for (int i = 0; i < parts.Count; i++)
            {
                ShipExteriorPart p = parts[i];
                if (p.craftId == key.craftId && string.Equals(p.instanceId, key.instanceId, StringComparison.Ordinal))
                {
                    Selected = key;
                    Candidates.Clear();
                    CandidateCursor = -1;
                    HasLastClick = false;
                    return true;
                }
            }
            return false;
        }

        public bool SelectCandidate(IReadOnlyList<ShipExteriorPart> parts, int index)
        {
            if (parts == null || index < 0 || index >= Candidates.Count) return false;
            ShipPartKey key = Candidates[index];
            for (int i = 0; i < parts.Count; i++)
            {
                ShipExteriorPart p = parts[i];
                if (p.craftId != key.craftId || !string.Equals(p.instanceId, key.instanceId, StringComparison.Ordinal)) continue;
                if (!p.installed || !ShipMapViewCore.IsVisible(p, Mode, SectionHeight)) return false;
                Selected = key;
                CandidateCursor = index;
                return true;
            }
            return false;
        }

        /// <summary>清理指向已消失/当前不可见件的状态（快照重建、切模式后调用）。返回 true = 选择变了。</summary>
        public bool Validate(IReadOnlyList<ShipExteriorPart> parts)
        {
            bool selectionChanged = false;
            bool selectedExists = false;
            bool focusExists = false;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    ShipExteriorPart p = parts[i];
                    if (p.craftId == Selected.craftId && string.Equals(p.instanceId, Selected.instanceId, StringComparison.Ordinal))
                    {
                        // 施工目标（未安装）不是可拾取件，但可以保持选中用于订单定位信息展示。
                        if (!p.installed || ShipMapViewCore.IsVisible(p, Mode, SectionHeight)) selectedExists = true;
                    }
                    if (FocusCraftId >= 0 && p.craftId == FocusCraftId) focusExists = true;
                }
            }
            if (!selectedExists && Selected.IsValid)
            {
                Selected = ShipPartKey.None;
                selectionChanged = true;
            }
            if (!selectedExists)
            {
                Candidates.Clear();
                CandidateCursor = -1;
                HasLastClick = false;
            }
            else if (CandidateCursor >= Candidates.Count)
            {
                CandidateCursor = Candidates.Count - 1;
            }
            if (FocusCraftId >= 0 && !focusExists) FocusCraftId = -1;
            if (!Hovered.IsValid || !ExistsPickable(parts, Hovered)) Hovered = ShipPartKey.None;
            if (!HudHovered.IsValid || !ExistsVisible(parts, HudHovered)) HudHovered = ShipPartKey.None;
            return selectionChanged;
        }

        private bool ExistsPickable(IReadOnlyList<ShipExteriorPart>? parts, ShipPartKey key)
        {
            if (parts == null) return false;
            for (int i = 0; i < parts.Count; i++)
            {
                ShipExteriorPart p = parts[i];
                if (p.craftId != key.craftId || !string.Equals(p.instanceId, key.instanceId, StringComparison.Ordinal)) continue;
                return p.installed && ShipMapViewCore.IsVisible(p, Mode, SectionHeight);
            }
            return false;
        }

        private bool ExistsVisible(IReadOnlyList<ShipExteriorPart>? parts, ShipPartKey key)
        {
            if (parts == null) return false;
            for (int i = 0; i < parts.Count; i++)
            {
                ShipExteriorPart p = parts[i];
                if (p.craftId != key.craftId || !string.Equals(p.instanceId, key.instanceId, StringComparison.Ordinal)) continue;
                return ShipMapViewCore.IsVisible(p, Mode, SectionHeight);
            }
            return false;
        }

        /// <summary>
        /// 处理一次左键命中：未命中 → 不消费（清选择/候选，返回 false）；命中 → 选最近件；
        /// 同一投影堆叠上重复点击（候选列表相同且像素接近）则按深度循环下一件。
        /// 聚焦他船被命中时返回选中他船，由调用方清除聚焦（聚焦规则见 PickHits）。
        /// </summary>
        public bool Click(IReadOnlyList<ShipExteriorPart> parts, Vector3 rayOrigin, Vector3 rayDirection, Vector2 pixel)
        {
            ShipMapViewCore.PickHits(parts, rayOrigin, rayDirection, Mode, SectionHeight, FocusCraftId, hitScratch);
            if (hitScratch.Count == 0)
            {
                Selected = ShipPartKey.None;
                Candidates.Clear();
                CandidateCursor = -1;
                HasLastClick = false;
                Hovered = ShipPartKey.None;
                // 未命中不消费事件；返回 false 让原版选择器/设计器继续处理。
                return false;
            }
            bool sameStack = HasLastClick
                && (pixel - LastClickPixel).LengthSquared() <= ShipMapViewTuning.CyclePixelTolerance * ShipMapViewTuning.CyclePixelTolerance
                && Candidates.Count == hitScratch.Count;
            if (sameStack)
            {
                for (int i = 0; i < hitScratch.Count; i++)
                {
                    ShipPartKey old = Candidates[i];
                    if (old.craftId != hitScratch[i].craftId || !string.Equals(old.instanceId, hitScratch[i].instanceId, StringComparison.Ordinal))
                    {
                        sameStack = false;
                        break;
                    }
                }
            }
            int cursor = sameStack ? (CandidateCursor + 1) % hitScratch.Count : 0;
            Candidates.Clear();
            for (int i = 0; i < hitScratch.Count; i++)
                Candidates.Add(new ShipPartKey(hitScratch[i].craftId, hitScratch[i].instanceId));
            CandidateCursor = cursor;
            Selected = Candidates[cursor];
            Hovered = Candidates[0];
            HudHovered = ShipPartKey.None;
            LastClickPixel = pixel;
            HasLastClick = true;
            return true;
        }

        /// <summary>更新场景悬停（只取当前最上层可拾取件；隐藏件/未命中 → None）。</summary>
        public bool UpdateHover(IReadOnlyList<ShipExteriorPart> parts, Vector3 rayOrigin, Vector3 rayDirection)
        {
            ShipMapViewCore.PickHits(parts, rayOrigin, rayDirection, Mode, SectionHeight, FocusCraftId, hitScratch);
            if (hitScratch.Count == 0)
            {
                Hovered = ShipPartKey.None;
                return false;
            }
            Hovered = new ShipPartKey(hitScratch[0].craftId, hitScratch[0].instanceId);
            return true;
        }

        /// <summary>点击后若选中他船：清除聚焦（聚焦只服务本船遮挡；点别船即切走）。返回 true = 聚焦被清。</summary>
        public bool SyncFocusAfterClick()
        {
            if (FocusCraftId < 0) return false;
            if (Selected.IsValid && Selected.craftId != FocusCraftId)
            {
                FocusCraftId = -1;
                return true;
            }
            return false;
        }
    }
}
