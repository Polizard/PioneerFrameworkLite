using System;
using System.Collections.Generic;

namespace PioneerFramework.Combat
{
    /// <summary>
    /// **part 级线段求交的唯一实现**（2026-11-29 次生影响批）。
    ///
    /// 三条命中路径（射弹 `CheckSegmentGroupHit` / 配置化射击 `ResolveConfiguredSegment` /
    /// 激光 `FireRayWeapon`）过去各写一套 `世界 → 实体局部 → 逐件 slab`，而且**坐标系各错各的**：
    /// `entity.Position`（组体系）当系统系减、`entity.Rotation`（系统系）当组体系用。
    /// 现在统一走：
    /// ```text
    /// 世界线段 --WorldSegmentToEntityLocal--> 实体局部线段 --TryIntersectPart--> 每件 TEntry/TExit
    /// ```
    /// 调用方只做策略（最近件 / 全部件 / 跳过残骸），几何只有一份。
    /// </summary>
    public partial class CombatManager
    {
        /// <summary>一次 part 线段求交结果（TEntry/TExit 是**世界线段**的归一化参数，0..1）。</summary>
        internal readonly struct PartRayHit
        {
            public readonly SpaceEntity Entity;
            public readonly SpacePart Part;
            public readonly int PartIndex;
            public readonly double TEntry;
            public readonly double TExit;

            /// <summary>2026-11-30：命中来自 Mappart 体素块（而不是 part OBB）。</summary>
            public readonly bool IsVoxel;
            public readonly int VoxelX, VoxelY, VoxelZ;
            public readonly int MapId;

            public PartRayHit(SpaceEntity entity, SpacePart part, int partIndex, double tEntry, double tExit)
            {
                Entity = entity;
                Part = part;
                PartIndex = partIndex;
                TEntry = tEntry;
                TExit = tExit;
                IsVoxel = false;
                VoxelX = VoxelY = VoxelZ = 0;
                MapId = -1;
            }

            public PartRayHit(SpaceEntity entity, SpacePart part, int partIndex, double t,
                int voxelX, int voxelY, int voxelZ, int mapId)
            {
                Entity = entity;
                Part = part;
                PartIndex = partIndex;
                TEntry = t;
                TExit = t;
                IsVoxel = true;
                VoxelX = voxelX;
                VoxelY = voxelY;
                VoxelZ = voxelZ;
                MapId = mapId;
            }
        }

        /// <summary>
        /// 世界线段 → 实体局部系（`part.positionShip` 所在系）。**坐标系合成的唯一实现**：
        /// `p_e = R_el⁻¹ · ( R_g⁻¹ · (p_w − groupPos(t)) − entity.Position )`。
        /// 起点/终点各用**自己时刻**的组位置（移动目标参考系）；旋转在一个物理步内视为不变。
        /// 参数化保持：映射是仿射的 ⇒ `t` 与原始世界线段上的 `t` 相同。
        /// </summary>
        internal static void WorldSegmentToEntityLocal(in DVector3 startSystem, in DVector3 endSystem,
            in DVector3 groupPosStart, in DVector3 groupPosEnd, in DQuaternion groupRotation, SpaceEntity entity,
            out DVector3 startEntity, out DVector3 endEntity)
        {
            DQuaternion g = PartGeometry.EffectiveRotation(groupRotation);
            DQuaternion invG = DQuaternion.Inverse(g);
            DQuaternion invEntityLocal = DQuaternion.Inverse(PartWorld.EntityLocalRotation(g, entity.Rotation));
            startEntity = DVector3.Rotate(
                DVector3.Rotate(startSystem - groupPosStart, invG) - entity.Position, invEntityLocal);
            endEntity = DVector3.Rotate(
                DVector3.Rotate(endSystem - groupPosEnd, invG) - entity.Position, invEntityLocal);
        }

        /// <summary>单件线段求交（实体局部线段 × part OBB；part 局部 = 轴对齐盒）。</summary>
        internal static bool TryIntersectPart(SpaceEntity entity, SpacePart part, int partIndex,
            in DVector3 startEntity, in DVector3 endEntity, out PartRayHit hit)
        {
            hit = default;
            if (part == null) return false;
            DQuaternion invPart = DQuaternion.Inverse(PartGeometry.EffectiveRotation(part.rotationShip));
            DVector3 center = PartGeometry.EnvelopeCenterLocal(part.positionShip, part.boundsCenterShip, part.rotationShip);
            DVector3 localStart = DVector3.Rotate(startEntity - center, invPart);
            DVector3 localEnd = DVector3.Rotate(endEntity - center, invPart);
            DVector3 half = part.boundsSizeShip * 0.5;
            if (!CombatGrid.RaySlabIntersection(localStart, localEnd, -half, half,
                    out double tEntry, out double tExit, out _))
                return false;
            hit = new PartRayHit(entity, part, partIndex, tEntry, tExit);
            return true;
        }

        /// <summary>
        /// Mappart 体素命中（2026-11-30）：实体局部线段 → 件局部 → 块局部 → 3D DDA。
        /// 只有“有体素块”的 Mappart 走这里；无块（无壳/未建）由调用方回退 OBB。
        /// </summary>
        internal static bool TryIntersectVoxelPart(SpaceEntity entity, SpacePart part, int partIndex,
            in DVector3 startEntity, in DVector3 endEntity, out PartRayHit hit)
        {
            hit = default;
            if (part == null || part.linkedMapId < 0) return false;
            if (!MappartVoxelRegistry.TryGetForPart(part, out var voxel)) return false;

            DQuaternion invPart = DQuaternion.Inverse(PartGeometry.EffectiveRotation(part.rotationShip));
            DVector3 startPart = DVector3.Rotate(startEntity - part.positionShip, invPart) - voxel.LocalOffset;
            DVector3 endPart = DVector3.Rotate(endEntity - part.positionShip, invPart) - voxel.LocalOffset;
            if (!VoxelRaycast.TryFirstSolid(voxel.Grid, startPart, endPart,
                    out int x, out int y, out int z, out double t))
                return false;
            hit = new PartRayHit(entity, part, partIndex, t, x, y, z, voxel.MapId);
            return true;
        }

        /// <summary>该件是否“有体素块”的 Mappart（决定走 DDA 还是 OBB）。</summary>
        internal static bool IsVoxelPart(SpacePart part)
            => part != null && part.linkedMapId >= 0 && MappartVoxelRegistry.TryGetForPart(part, out _);

        /// <summary>全部命中的件（配置化射击的贯穿/伤害预算用）。</summary>
        internal static void TraceEntityParts(SpaceEntity entity, in DVector3 startEntity, in DVector3 endEntity,
            List<PartRayHit> into, bool skipDestroyed)
        {
            into.Clear();
            var parts = entity.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part == null || (skipDestroyed && part.isDestroyed)) continue;
                if (IsVoxelPart(part))
                {
                    if (TryIntersectVoxelPart(entity, part, i, startEntity, endEntity, out var voxelHit))
                        into.Add(voxelHit);
                }
                else if (TryIntersectPart(entity, part, i, startEntity, endEntity, out var hit))
                {
                    into.Add(hit);
                }
            }
        }

        /// <summary>最近的活件（射弹路径用；已毁件按 2026-10-30 裁定跳过）。</summary>
        internal static bool TryFindNearestPart(SpaceEntity entity, in DVector3 startEntity, in DVector3 endEntity,
            bool skipDestroyed, out PartRayHit best)
        {
            best = default;
            double bestT = double.MaxValue;
            bool found = false;
            var parts = entity.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part == null || (skipDestroyed && part.isDestroyed)) continue;
                bool voxelPart = IsVoxelPart(part);
                bool got;
                PartRayHit hit;
                if (voxelPart) got = TryIntersectVoxelPart(entity, part, i, startEntity, endEntity, out hit);
                else got = TryIntersectPart(entity, part, i, startEntity, endEntity, out hit);
                if (!got) continue;
                double enter = hit.TEntry < 0.0 ? 0.0 : hit.TEntry;
                if (enter < bestT)
                {
                    bestT = enter;
                    best = hit;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>线段上的世界点（`t` 为归一化参数）。</summary>
        internal static DVector3 LerpSegment(in DVector3 start, in DVector3 end, double t)
            => start + (end - start) * t;
    }
}
