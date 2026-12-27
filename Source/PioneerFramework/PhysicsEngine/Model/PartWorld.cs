using System;

namespace PioneerFramework
{
    /// <summary>
    /// **零件局部坐标 → 世界坐标的唯一收口**（2026-11-29 次生影响批）。
    ///
    /// ## 为什么要有它
    /// 多 part 化之后，"零件在哪儿"至少被四处各写了一遍，而且**参照系各写各的**：
    /// 物理窄相用组体系（`CollectLocalParts`），渲染快照只抄 `positionShip`（漏实体偏移/姿态），
    /// 射弹/激光把 `entity.Position`（组体系）当系统系用、又把 `entity.Rotation`（系统系）当组体系用，
    /// 爆炸伤害连零件自身姿态都不乘。结果是"同一艘船，物理在一个位置、画在另一个位置、命中判定在第三个位置"。
    ///
    /// ## 唯一公式（与 `CollectLocalParts` 逐位同式）
    /// ```text
    /// R_el = R_g⁻¹ · R_e                    实体相对组的旋转
    /// p_g  = entity.Position + R_el · p_e   实体局部 → 组体系
    /// p_w  = groupPos + R_g · p_g           组体系 → 系统系（世界）
    /// R_w  = R_g · R_el · R_p               零件姿态 → 世界
    /// ```
    /// 其中 `entity.Position` 是**组体系**偏移，`entity.Rotation` 是**系统系**姿态
    /// （`SpaceGameComp.UpdateGroupOrbit`：单 part 化后实体姿态 = 组姿态）。
    ///
    /// ## 纪律
    /// - **逐位不变**：`R_e == R_g`（单 part 化常态，逐位相等）时 `R_el` 直接短路成 identity —
    ///   不给单实体船引入任何末位噪声（渲染/碰撞的旧读数保持逐位一致）。
    /// - **零四元数**（无效默认值）按 identity 处理，与 `PartGeometry.EffectiveRotation` 同口径。
    /// - 新代码**只许**调本类；不许再手写 `gpos + entity.Position + part.positionShip`。
    /// </summary>
    public static class PartWorld
    {
        /// <summary>实体相对组的旋转 `R_g⁻¹ · R_e`。常态（实体姿态 = 组姿态）返回 identity。</summary>
        public static DQuaternion EntityLocalRotation(DQuaternion groupRotation, DQuaternion entityRotation)
        {
            DQuaternion g = PartGeometry.EffectiveRotation(groupRotation);
            DQuaternion e = PartGeometry.EffectiveRotation(entityRotation);
            if (e == g) return DQuaternion.identity;
            return DQuaternion.Inverse(g) * e;
        }

        /// <summary>实体原点相对组原点的偏移（组体系 → 世界要用的旋转后偏移）。</summary>
        public static DVector3 EntityGroupOffset(SpaceEntity entity, DQuaternion groupRotation)
            => DVector3.Rotate(entity.Position, PartGeometry.EffectiveRotation(groupRotation));

        /// <summary>实体世界位 = `groupPos + R_g · entity.Position`。</summary>
        public static DVector3 EntityWorldPos(DVector3 groupPos, DQuaternion groupRotation, SpaceEntity entity)
            => groupPos + EntityGroupOffset(entity, groupRotation);

        /// <summary>实体世界位（快照面版本：给的是实体偏移值，不是 SpaceEntity）。</summary>
        public static DVector3 EntityWorldPos(DVector3 groupPos, DQuaternion groupRotation, in DVector3 entityPosition)
            => groupPos + DVector3.Rotate(entityPosition, PartGeometry.EffectiveRotation(groupRotation));

        /// <summary>零件中心在**组体系**的位置（米）：`entity.Position + R_el · part.positionShip`。</summary>
        public static DVector3 PartGroupLocalPos(SpaceEntity entity, DQuaternion groupRotation, SpacePart part)
        {
            DQuaternion entityLocal = EntityLocalRotation(groupRotation, entity.Rotation);
            return entity.Position + DVector3.Rotate(part.positionShip, entityLocal);
        }

        /// <summary>物理包络中心在**实体局部**的位置（含 `boundsCenterShip` 偏移与件旋转）。</summary>
        public static DVector3 PartBoundsCenterEntityLocal(SpacePart part)
            => PartGeometry.EnvelopeCenterLocal(part.positionShip, part.boundsCenterShip, part.rotationShip);

        /// <summary>物理包络中心在**组体系**的位置（米）：`entity.Position + R_el · (positionShip + R_part·偏移)`。
        /// 偏移全 0 时与 <see cref="PartGroupLocalPos"/> 逐位一致。</summary>
        public static DVector3 PartBoundsCenterGroupLocal(SpaceEntity entity, DQuaternion groupRotation, SpacePart part)
        {
            DQuaternion entityLocal = EntityLocalRotation(groupRotation, entity.Rotation);
            return entity.Position + DVector3.Rotate(PartBoundsCenterEntityLocal(part), entityLocal);
        }

        /// <summary>物理包络中心的世界位：`groupPos + R_g · PartBoundsCenterGroupLocal`。</summary>
        public static DVector3 PartBoundsCenterWorldPos(DVector3 groupPos, DQuaternion groupRotation,
            SpaceEntity entity, SpacePart part)
            => groupPos + DVector3.Rotate(PartBoundsCenterGroupLocal(entity, groupRotation, part),
                PartGeometry.EffectiveRotation(groupRotation));

        /// <summary>零件在**组体系**的姿态：`R_el · R_p`（identity 时逐位返回 identity）。</summary>
        public static DQuaternion PartGroupLocalRotation(SpaceEntity entity, DQuaternion groupRotation, SpacePart part)
        {
            DQuaternion el = EntityLocalRotation(groupRotation, entity.Rotation);
            DQuaternion pr = PartGeometry.EffectiveRotation(part.rotationShip);
            if (PartGeometry.IsIdentityOrZero(el)) return PartGeometry.IsIdentityOrZero(pr) ? DQuaternion.identity : pr;
            return el * pr;
        }

        /// <summary>零件中心的**世界位**：`groupPos + R_g · PartGroupLocalPos`。</summary>
        public static DVector3 PartWorldPos(DVector3 groupPos, DQuaternion groupRotation, SpaceEntity entity, SpacePart part)
            => groupPos + DVector3.Rotate(PartGroupLocalPos(entity, groupRotation, part),
                PartGeometry.EffectiveRotation(groupRotation));

        /// <summary>
        /// 零件中心的**世界位**（组自带位置/姿态）。⚠ 读的是 `CurrentOrbit.positionSystem`（原始状态位），
        /// **不是**圆轨解析位置；战斗/命中路径请先 `GetGroupPos(group)` 再传
        /// <see cref="PartWorldPos(DVector3, DQuaternion, SpaceEntity, SpacePart)"/>。
        /// </summary>
        public static DVector3 PartWorldPos(SpaceEntityGroup group, SpaceEntity entity, SpacePart part)
            => PartWorldPos(group.CurrentOrbit.positionSystem.v, group.CurrentOrbit.rotation, entity, part);

        /// <summary>零件姿态 → 世界：`R_g · R_el · R_p`。</summary>
        public static DQuaternion PartWorldRotation(DQuaternion groupRotation, SpaceEntity entity, SpacePart part)
        {
            DQuaternion g = PartGeometry.EffectiveRotation(groupRotation);
            DQuaternion gl = PartGroupLocalRotation(entity, groupRotation, part);
            return PartGeometry.IsIdentityOrZero(gl) ? g : g * gl;
        }

        /// <summary>零件世界位 + 世界姿态（两个读数一次给齐）。⚠ 同 <see cref="PartWorldPos(SpaceEntityGroup, SpaceEntity, SpacePart)"/>：
        /// 用的是原始 `CurrentOrbit.positionSystem`，圆轨解析位置请走四参重载。</summary>
        public static void PartWorldPose(SpaceEntityGroup group, SpaceEntity entity, SpacePart part,
            out DVector3 position, out DQuaternion rotation)
        {
            DQuaternion g = PartGeometry.EffectiveRotation(group.CurrentOrbit.rotation);
            position = group.CurrentOrbit.positionSystem.v
                       + DVector3.Rotate(PartGroupLocalPos(entity, group.CurrentOrbit.rotation, part), g);
            rotation = PartWorldRotation(group.CurrentOrbit.rotation, entity, part);
        }

        /// <summary>实体局部（"船体系"，`part.positionShip` 所在系）→ 世界。</summary>
        public static DVector3 EntityLocalToWorld(in DVector3 entityLocal, in DVector3 groupPos,
            in DQuaternion groupRotation, SpaceEntity entity)
        {
            DQuaternion g = PartGeometry.EffectiveRotation(groupRotation);
            DQuaternion el = EntityLocalRotation(groupRotation, entity.Rotation);
            return groupPos + DVector3.Rotate(entity.Position + DVector3.Rotate(entityLocal, el), g);
        }

        /// <summary>世界 → 实体局部（<see cref="EntityLocalToWorld"/> 的逆）。</summary>
        public static DVector3 WorldToEntityLocal(in DVector3 world, in DVector3 groupPos,
            in DQuaternion groupRotation, SpaceEntity entity)
        {
            DQuaternion g = PartGeometry.EffectiveRotation(groupRotation);
            DQuaternion invEl = DQuaternion.Inverse(EntityLocalRotation(groupRotation, entity.Rotation));
            return DVector3.Rotate(DVector3.Rotate(world - groupPos, DQuaternion.Inverse(g)) - entity.Position, invEl);
        }

        /// <summary>世界 → 零件局部（<see cref="PartWorldPos"/> 的逆；part 局部 = 盒体轴对齐系）。</summary>
        public static DVector3 WorldToPartLocal(in DVector3 world, in DVector3 groupPos,
            in DQuaternion groupRotation, SpaceEntity entity, SpacePart part)
        {
            DVector3 entityLocal = WorldToEntityLocal(world, groupPos, groupRotation, entity);
            DQuaternion invPart = DQuaternion.Inverse(PartGeometry.EffectiveRotation(part.rotationShip));
            return DVector3.Rotate(entityLocal - part.positionShip, invPart);
        }
    }
}
