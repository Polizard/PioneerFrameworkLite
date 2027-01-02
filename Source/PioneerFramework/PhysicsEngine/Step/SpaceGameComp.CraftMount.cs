using System;
using System.Collections.Generic;
using System.Linq;

namespace PioneerFramework
{
    /// <summary>
    /// T2 按挂载关系分离（与 <see cref="TrySeparateStageMulti"/> 分开，不把最高级当 C）：
    /// 子件由挂载关系记录的 partId 集合指定；拆出后子组继承真实参考天体、分离时位姿/速度/角速度和分离冲量，
    /// 子件在注册前恢复原级号，随后按原规则重建推进。失败不改任何状态。
    /// </summary>
    public partial class SpaceGameComp
    {
        public bool TrySeparateMountedCraft(SpaceEntityGroup parent, IReadOnlyList<int> childPartIds,
            IReadOnlyDictionary<int, int>? restoreStageIds, out SpaceEntityGroup? childGroup, out string reason)
        {
            childGroup = null;
            reason = "";
            if (parent == null) { reason = "invalid-args"; return false; }
            if (childPartIds == null || childPartIds.Count == 0) { reason = "no-child-parts"; return false; }
            SpaceEntity? owner = null;
            int entityCount = 0;
            foreach (int eid in parent.GetEntityIds())
            {
                entityCount++;
                SpaceEntity? e = GetEntityById(eid);
                if (e != null) owner ??= e;
            }
            if (owner == null) { reason = "no-entity"; return false; }
            if (entityCount > 1) { reason = "multi-entity"; return false; }

            var wanted = new HashSet<int>();
            for (int i = 0; i < childPartIds.Count; i++)
            {
                int id = childPartIds[i];
                if (id <= 0 || !wanted.Add(id)) { reason = "duplicate-or-invalid-child-part"; return false; }
            }
            IReadOnlyList<SpacePart> all = owner.PartsList;
            var child = new List<SpacePart>();
            var kept = new List<SpacePart>();
            var found = new HashSet<int>();
            for (int i = 0; i < all.Count; i++)
            {
                SpacePart? p = all[i];
                if (p == null) continue;
                if (wanted.Contains(p.partId)) { child.Add(p); found.Add(p.partId); }
                else kept.Add(p);
            }
            if (found.Count != wanted.Count) { reason = "child-part-missing"; return false; }
            if (child.Count == 0) { reason = "no-child-parts"; return false; }
            if (kept.Count == 0) { reason = "would-orphan"; return false; }
            if (!kept.Any(p => p != null && !p.isDestroyed)) { reason = "no-living-kept-part"; return false; }
            if (!child.Any(p => p != null && !p.isDestroyed)) { reason = "no-living-child-part"; return false; }

            var keptMass = new SeparationMass();
            var childMass = new SeparationMass();
            for (int i = 0; i < all.Count; i++)
            {
                SpacePart? p = all[i];
                if (p == null) continue;
                if (wanted.Contains(p.partId)) StageSeparationCore.Add(ref childMass, StageSeparation.PartMass(p), p.positionShip);
                else StageSeparationCore.Add(ref keptMass, StageSeparation.PartMass(p), p.positionShip);
            }
            if (!(keptMass.mass > 0.0)) { reason = "no-living-kept-part"; return false; }
            if (!(childMass.mass > 0.0)) { reason = "no-living-child-part"; return false; }

            parent.RequirePhysics("craft mount separation");
            if (!StageSeparationCore.Solve(keptMass, childMass,
                    parent.CurrentOrbit.positionSystem.v, parent.CurrentOrbit.velocitySystem.v,
                    parent.angularVelocity, parent.CurrentOrbit.rotation,
                    StageSeparationRelativeSpeedMps, out SeparationSolution sol))
            {
                reason = sol.reason;
                return false;
            }

            // 先校验/修改子件，再一次移除母体；恢复级号必须在注册推进前完成。
            for (int i = 0; i < child.Count; i++)
            {
                SpacePart p = child[i];
                p.positionShip -= sol.centerB;
                if (restoreStageIds != null && restoreStageIds.TryGetValue(p.partId, out int originalStage))
                    p.stageId = originalStage;
                p.NotifyGeometryChanged();
            }
            owner.RemoveParts(childPartIds);
            owner.RecenterParts(sol.centerA);

            int gid = AllocGroupId();
            var group = new SpaceEntityGroup(gid, parent.FactionId)
            {
                IsMovable = true,
                IsCollidable = true,
                CelestialBodyId = parent.CelestialBodyId,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)sol.originB,
                velocitySystem = (SystemVec3)sol.velocityB,
                rotation = parent.CurrentOrbit.rotation,
            };
            group.angularVelocity = parent.angularVelocity;
            RegisterGroup(group, GroupBirthKind.Continuation, parent);

            var entity = new SpaceEntity(AllocEntityId(), parent.FactionId)
            {
                GroupId = gid,
                HasMap = false,
                IsMovable = true,
                IsAffectedByGravity = true,
                CanInteract = false,
                IsSelectable = true,
            };
            entity.SetRotation(owner.Rotation);
            entity.SetParts(child);
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            RegisterEntity(entity);
            PartPropulsionBuilder.BuildForMapless(entity);
            FinishSeparation(parent, sol.originA, sol.velocityA, new[] { group });
            childGroup = group;
            reason = "";
            return true;
        }
    }
}
