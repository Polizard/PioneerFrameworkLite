using System;
using System.Collections.Generic;
using PioneerFramework.Components;
using Verse;

namespace PioneerFramework
{
    /// <summary>多部件刚体中的单个部件（对应一个巨构节点）。</summary>
    public struct FragmentPartSpec
    {
        public string NodeId;
        public double MassKg;
        public DVector3 LocalPosition;
        public DQuaternion LocalRotation;
        public DVector3 BoundsSize;
        public bool UseCustomTensor;
        public double Ixx, Iyy, Izz, Ixy, Ixz, Iyz;
    }

    /// <summary>外部（RMS/RDS）交给 PFL 推进的刚性碎片/巨构刚体参数。Parts 非空时创建多部件刚体，否则用旧单部件字段。</summary>
    public struct FragmentSpec
    {
        public string Name;
        public int FactionId;
        public int CelestialBodyId;
        public DVector3 PositionSystem;
        public DVector3 VelocitySystem;
        public DQuaternion Rotation;
        public DVector3 AngularVelocity;
        public double MassKg;
        public DVector3 BoundsSize;
        public bool Collidable;
        public bool ExemptPlanetCollision;
        public bool UseCustomTensor;
        public double Ixx, Iyy, Izz, Ixy, Ixz, Iyz;
        public List<FragmentPartSpec> Parts;
    }

    public struct FragmentImpactInfo
    {
        public int GroupId; public int CelestialBodyId; public double ImpactSpeed; public double SurfaceRadius;
        public DVector3 PositionBody; public DVector3 VelocityBody; public DVector3 PositionSystem; public DVector3 VelocitySystem;
    }

    /// <summary>PFL 对 RMS 公开的最小碎片/物理刚体接口（尽量少而必要，不做关节）。</summary>
    public static class PhysicsFragments
    {
        private static readonly HashSet<int> tracked = new HashSet<int>();
        /// <summary>RMS 撞击拦截：返回 true 表示 RMS 已接管镶嵌，本次不销毁；PFL 将豁免该组继续撞地。</summary>
        public static Func<FragmentImpactInfo, bool> CrashHandler;

        private static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
        private static bool Finite(DVector3 v) { return Finite(v.x) && Finite(v.y) && Finite(v.z); }
        private static bool ValidTensor(bool custom, double ixx, double iyy, double izz, double ixy, double ixz, double iyz, out string error)
        {
            error = ""; if (!custom) return true;
            if (!(ixx > 0.0) || !(iyy > 0.0) || !(izz > 0.0)) { error = "invalid-inertia-diagonal"; return false; }
            if (!Finite(ixx) || !Finite(iyy) || !Finite(izz) || !Finite(ixy) || !Finite(ixz) || !Finite(iyz)) { error = "invalid-inertia"; return false; }
            double d = ixx * iyy * izz + 2.0 * ixy * ixz * iyz - ixx * iyz * iyz - iyy * ixz * ixz - izz * ixy * ixy;
            if (!(d > 0.0)) { error = "inertia-not-positive-definite"; return false; }
            return true;
        }
        private static SpacePart MakePart(int partId, double mass, DVector3 pos, DQuaternion rot, DVector3 bounds, bool custom, double ixx, double iyy, double izz, double ixy, double ixz, double iyz)
        {
            var part = new SpacePart { partId = partId, defName = "PF_ShipPart_Cube", positionShip = pos, rotationShip = rot, boundsSizeShip = bounds, hp = 1f, isIndestructible = true };
            part.AddComponent(new HullMassComponent { mass = (float)mass });
            if (custom) part.AddComponent(new PartInertiaComponent { useCustomTensor = true, cIxx = ixx, cIyy = iyy, cIzz = izz, cIxy = ixy, cIxz = ixz, cIyz = iyz });
            return part;
        }
        private static bool ValidateMotion(DVector3 pos, DVector3 vel, DVector3 ang, DQuaternion rot, out string error)
        {
            error = ""; if (!Finite(pos) || !Finite(vel) || !Finite(ang)) { error = "invalid-motion"; return false; }
            if (!Finite(rot.x) || !Finite(rot.y) || !Finite(rot.z) || !Finite(rot.w)) { error = "invalid-rotation"; return false; }
            return true;
        }

        /// <summary>创建刚体组：Parts 非空为多部件硬连接刚体（节点=部件），否则按旧单部件字段创建。</summary>
        public static bool TryCreateFragment(FragmentSpec spec, out int groupId, out string error)
        {
            groupId = -1; error = "";
            if (!ValidateMotion(spec.PositionSystem, spec.VelocitySystem, spec.AngularVelocity, spec.Rotation, out error)) return false;
            bool multi = spec.Parts != null && spec.Parts.Count > 0;
            if (!multi)
            {
                if (!(spec.MassKg > 0.0) || !Finite(spec.MassKg)) { error = "invalid-mass"; return false; }
                if (!(spec.BoundsSize.x > 0.0 && spec.BoundsSize.y > 0.0 && spec.BoundsSize.z > 0.0) || !Finite(spec.BoundsSize)) { error = "invalid-bounds"; return false; }
                if (!ValidTensor(spec.UseCustomTensor, spec.Ixx, spec.Iyy, spec.Izz, spec.Ixy, spec.Ixz, spec.Iyz, out error)) return false;
            }
            else
            {
                for (int i = 0; i < spec.Parts.Count; i++)
                {
                    FragmentPartSpec p = spec.Parts[i];
                    if (!(p.MassKg > 0.0) || !Finite(p.MassKg)) { error = "invalid-part-mass"; return false; }
                    if (!(p.BoundsSize.x > 0.0 && p.BoundsSize.y > 0.0 && p.BoundsSize.z > 0.0) || !Finite(p.BoundsSize)) { error = "invalid-part-bounds"; return false; }
                    if (!Finite(p.LocalPosition)) { error = "invalid-part-position"; return false; }
                    if (!ValidTensor(p.UseCustomTensor, p.Ixx, p.Iyy, p.Izz, p.Ixy, p.Ixz, p.Iyz, out error)) return false;
                }
            }
            SpaceGameComp? spaceGame = Current.Game?.GetComponent<SpaceGameComp>();
            if (spaceGame == null) { error = "no-space-game"; return false; }
            int gid = spaceGame.AllocGroupId(), eid = spaceGame.AllocEntityId();
            var group = new SpaceEntityGroup(gid, spec.FactionId) { IsMovable = true, IsCollidable = spec.Collidable, CelestialBodyId = spec.CelestialBodyId, angularVelocity = spec.AngularVelocity, exemptPlanetCollision = spec.ExemptPlanetCollision };
            group.CurrentOrbit = new OrbitState { positionSystem = (SystemVec3)spec.PositionSystem, velocitySystem = (SystemVec3)spec.VelocitySystem, rotation = spec.Rotation };
            spaceGame.RegisterGroup(group);
            var entity = new SpaceEntity(eid, spec.FactionId) { HasMap = false, IsMapArchived = false, IsCollidable = spec.Collidable, IsMovable = true, CanInteract = false, IsAffectedByGravity = true, GroupId = gid };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero); entity.SetRotation(spec.Rotation);
            List<SpacePart> parts = new List<SpacePart>();
            if (multi) for (int i = 0; i < spec.Parts.Count; i++) { FragmentPartSpec p = spec.Parts[i]; parts.Add(MakePart(i + 1, p.MassKg, p.LocalPosition, p.LocalRotation, p.BoundsSize, p.UseCustomTensor, p.Ixx, p.Iyy, p.Izz, p.Ixy, p.Ixz, p.Iyz)); }
            else parts.Add(MakePart(1, spec.MassKg, DVector3.zero, DQuaternion.identity, spec.BoundsSize, spec.UseCustomTensor, spec.Ixx, spec.Iyy, spec.Izz, spec.Ixy, spec.Ixz, spec.Iyz));
            entity.SetParts(parts); spaceGame.RegisterEntity(entity); group.AddEntity(eid); tracked.Add(gid); groupId = gid; return true;
        }

        /// <summary>直接设置刚体组的运动状态（RMS 断裂/交接用，不改质量/部件）。</summary>
        public static bool TrySetBodyState(int groupId, DVector3 positionSystem, DVector3 velocitySystem, DQuaternion rotation, DVector3 angularVelocity, out string error)
        {
            error = ""; if (!ValidateMotion(positionSystem, velocitySystem, angularVelocity, rotation, out error)) return false;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>(); SpaceEntityGroup group = sg != null ? sg.GetGroupById(groupId) : null;
            if (group == null) { error = "no-group"; return false; }
            group.CurrentOrbit.positionSystem = (SystemVec3)positionSystem; group.CurrentOrbit.velocitySystem = (SystemVec3)velocitySystem; group.CurrentOrbit.rotation = rotation; group.angularVelocity = angularVelocity; group.OrbitDirty = true; return true;
        }

        /// <summary>按部件 id 集合把一个刚体拆成剩余组 + 拆出组（自由卫星）；重建后返回两个新 groupId。</summary>
        public static bool TrySplitParts(int groupId, IReadOnlyList<int> partIds, out int remainingGroupId, out int splitGroupId, out string error)
        {
            remainingGroupId = -1; splitGroupId = -1; error = "";
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>(); SpaceEntityGroup old = sg != null ? sg.GetGroupById(groupId) : null;
            if (old == null) { error = "no-group"; return false; }
            SpaceEntity entity = null; foreach (int eid in old.GetEntityIds()) { entity = sg.GetEntityById(eid); if (entity != null) break; }
            if (entity == null || entity.Parts.Count < 2) { error = "need-multi-part"; return false; }
            HashSet<int> splitSet = new HashSet<int>(partIds ?? new int[0]); if (splitSet.Count == 0 || splitSet.Count >= entity.Parts.Count) { error = "invalid-part-selection"; return false; }
            FragmentSpec splitSpec = new FragmentSpec { Name = "split", FactionId = old.FactionId, CelestialBodyId = old.CelestialBodyId, PositionSystem = old.CurrentOrbit.positionSystem.v, VelocitySystem = old.CurrentOrbit.velocitySystem.v, Rotation = old.CurrentOrbit.rotation, AngularVelocity = old.angularVelocity, Collidable = old.IsCollidable };
            FragmentSpec remainSpec = splitSpec; splitSpec.Parts = new List<FragmentPartSpec>(); remainSpec.Parts = new List<FragmentPartSpec>();
            int splitCount = 0, remainCount = 0;
            for (int i = 0; i < entity.Parts.Count; i++)
            {
                SpacePart p = entity.Parts[i]; var hm = p.GetComponent<HullMassComponent>(); var ic = p.GetComponent<PartInertiaComponent>();
                FragmentPartSpec ps = new FragmentPartSpec { NodeId = p.partId.ToString(), MassKg = hm != null ? hm.mass : 1.0, LocalPosition = p.positionShip, LocalRotation = p.rotationShip, BoundsSize = p.boundsSizeShip };
                if (ic != null) { ps.UseCustomTensor = ic.useCustomTensor; ps.Ixx = ic.cIxx; ps.Iyy = ic.cIyy; ps.Izz = ic.cIzz; ps.Ixy = ic.cIxy; ps.Ixz = ic.cIxz; ps.Iyz = ic.cIyz; }
                if (splitSet.Contains(p.partId)) { splitSpec.Parts.Add(ps); splitCount++; } else { remainSpec.Parts.Add(ps); remainCount++; }
            }
            if (splitCount == 0 || remainCount == 0) { error = "invalid-part-selection"; return false; }
            tracked.Remove(groupId); sg.DestroyGroup(groupId, "rms-fragment-split");
            if (!TryCreateFragment(splitSpec, out int sid, out error)) { return false; }
            if (!TryCreateFragment(remainSpec, out int rid, out error)) { TryRemoveFragment(sid); return false; }
            splitGroupId = sid; remainingGroupId = rid; return true;
        }

        internal static bool TryInterceptCrash(SpaceEntityGroup group, double impactSpeed, double surfaceRadius, DVector3 posBody, DVector3 velBody)
        {
            if (group == null || !tracked.Contains(group.GroupId) || CrashHandler == null) return false;
            FragmentImpactInfo info = new FragmentImpactInfo { GroupId = group.GroupId, CelestialBodyId = group.CelestialBodyId, ImpactSpeed = impactSpeed, SurfaceRadius = surfaceRadius, PositionBody = posBody, VelocityBody = velBody, PositionSystem = group.CurrentOrbit.positionSystem.v, VelocitySystem = group.CurrentOrbit.velocitySystem.v };
            bool handled = CrashHandler(info); if (handled) group.exemptPlanetCollision = true; return handled;
        }

        /// <summary>控制逻辑的连续推力输入：力(世界系, N) × dt(s) 累加为 PFL 待处理冲量，由下一物理步积分；不直接改位姿。</summary>
        public static bool TryApplyControlForce(int groupId, DVector3 forceSystem, double dt, out string error)
        {
            error = ""; if (!Finite(forceSystem) || !(dt > 0.0) || !Finite(dt)) { error = "invalid-force"; return false; }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>(); SpaceEntityGroup group = sg != null ? sg.GetGroupById(groupId) : null;
            if (group == null) { error = "no-group"; return false; }
            group.pendingImpulse += forceSystem * dt; return true;
        }

        /// <summary>销毁由 TryCreateFragment 创建的刚体组；不存在或已销毁返回 false。</summary>
        public static bool TryRemoveFragment(int groupId)
        {
            SpaceGameComp? spaceGame = Current.Game?.GetComponent<SpaceGameComp>();
            if (spaceGame == null || groupId < 0 || spaceGame.GetGroupById(groupId) == null) return false;
            tracked.Remove(groupId); spaceGame.DestroyGroup(groupId, "rms-fragment-removed"); return true;
        }
    }
}
