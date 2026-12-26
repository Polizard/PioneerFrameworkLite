using System;
using System.Collections.Generic;
using PioneerFramework.Components;
using Verse;

namespace PioneerFramework
{
    /// <summary>外部（RMS/RDS）交给 PFL 推进的刚性碎片参数：质量/惯量/位姿/速度由断裂方算好，PFL 只负责后续动力学。</summary>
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
        public bool UseCustomTensor;
        public double Ixx, Iyy, Izz, Ixy, Ixz, Iyz;
    }

    /// <summary>PFL 对 RMS 公开的最小碎片生命接口（2026-12-26，用户授权为 RMS 开孔，尽量少而必要）。仅创建/销毁刚体组，不参与断裂判决。</summary>
    public struct FragmentImpactInfo
    {
        public int GroupId; public int CelestialBodyId; public double ImpactSpeed; public double SurfaceRadius;
        public DVector3 PositionBody; public DVector3 VelocityBody; public DVector3 PositionSystem; public DVector3 VelocitySystem;
    }

    public static class PhysicsFragments
    {
        private static readonly HashSet<int> tracked = new HashSet<int>();
        /// <summary>RMS 撞击拦截：返回 true 表示 RMS 已接管镶嵌，本次不销毁；PFL 将豁免该组继续撞地。</summary>
        public static Func<FragmentImpactInfo, bool> CrashHandler;
        private static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
        private static bool Finite(DVector3 v) { return Finite(v.x) && Finite(v.y) && Finite(v.z); }

        /// <summary>按外部给定的质量/惯量/位姿/速度创建一个 PFL 刚体组（单实体单部件，无 Map）。成功返回 groupId。</summary>
        public static bool TryCreateFragment(FragmentSpec spec, out int groupId, out string error)
        {
            groupId = -1; error = "";
            if (!(spec.MassKg > 0.0) || !Finite(spec.MassKg)) { error = "invalid-mass"; return false; }
            if (!(spec.BoundsSize.x > 0.0 && spec.BoundsSize.y > 0.0 && spec.BoundsSize.z > 0.0) || !Finite(spec.BoundsSize)) { error = "invalid-bounds"; return false; }
            if (!Finite(spec.PositionSystem) || !Finite(spec.VelocitySystem) || !Finite(spec.AngularVelocity)) { error = "invalid-motion"; return false; }
            if (!Finite(spec.Rotation.x) || !Finite(spec.Rotation.y) || !Finite(spec.Rotation.z) || !Finite(spec.Rotation.w)) { error = "invalid-rotation"; return false; }
            if (spec.UseCustomTensor)
            {
                if (!(spec.Ixx > 0.0) || !(spec.Iyy > 0.0) || !(spec.Izz > 0.0)) { error = "invalid-inertia-diagonal"; return false; }
                if (!Finite(spec.Ixx) || !Finite(spec.Iyy) || !Finite(spec.Izz) || !Finite(spec.Ixy) || !Finite(spec.Ixz) || !Finite(spec.Iyz)) { error = "invalid-inertia"; return false; }
                double d = spec.Ixx * spec.Iyy * spec.Izz + 2.0 * spec.Ixy * spec.Ixz * spec.Iyz - spec.Ixx * spec.Iyz * spec.Iyz - spec.Iyy * spec.Ixz * spec.Ixz - spec.Izz * spec.Ixy * spec.Ixy;
                if (!(d > 0.0)) { error = "inertia-not-positive-definite"; return false; }
            }
            SpaceGameComp? spaceGame = Current.Game?.GetComponent<SpaceGameComp>();
            if (spaceGame == null) { error = "no-space-game"; return false; }
            int gid = spaceGame.AllocGroupId();
            int eid = spaceGame.AllocEntityId();
            var group = new SpaceEntityGroup(gid, spec.FactionId)
            {
                IsMovable = true,
                IsCollidable = spec.Collidable,
                CelestialBodyId = spec.CelestialBodyId,
                angularVelocity = spec.AngularVelocity
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)spec.PositionSystem,
                velocitySystem = (SystemVec3)spec.VelocitySystem,
                rotation = spec.Rotation
            };
            spaceGame.RegisterGroup(group);
            var entity = new SpaceEntity(eid, spec.FactionId)
            {
                HasMap = false,
                IsMapArchived = false,
                IsCollidable = spec.Collidable,
                IsMovable = true,
                CanInteract = false,
                IsAffectedByGravity = true,
                GroupId = gid
            };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            entity.SetRotation(spec.Rotation);
            var part = new SpacePart
            {
                partId = 1,
                defName = "PF_ShipPart_Cube",
                positionShip = DVector3.zero,
                boundsSizeShip = spec.BoundsSize,
                hp = 1f,
                isIndestructible = true
            };
            part.AddComponent(new HullMassComponent { mass = (float)spec.MassKg });
            if (spec.UseCustomTensor)
            {
                part.AddComponent(new PartInertiaComponent
                {
                    useCustomTensor = true,
                    cIxx = spec.Ixx, cIyy = spec.Iyy, cIzz = spec.Izz,
                    cIxy = spec.Ixy, cIxz = spec.Ixz, cIyz = spec.Iyz
                });
            }
            entity.SetParts(new List<SpacePart> { part });
            spaceGame.RegisterEntity(entity);
            group.AddEntity(eid);
            tracked.Add(gid);
            groupId = gid;
            return true;
        }

        internal static bool TryInterceptCrash(SpaceEntityGroup group, double impactSpeed, double surfaceRadius, DVector3 posBody, DVector3 velBody)
        {
            if (group == null || !tracked.Contains(group.GroupId) || CrashHandler == null) return false;
            FragmentImpactInfo info = new FragmentImpactInfo
            {
                GroupId = group.GroupId, CelestialBodyId = group.CelestialBodyId, ImpactSpeed = impactSpeed, SurfaceRadius = surfaceRadius,
                PositionBody = posBody, VelocityBody = velBody,
                PositionSystem = group.CurrentOrbit.positionSystem.v, VelocitySystem = group.CurrentOrbit.velocitySystem.v
            };
            bool handled = CrashHandler(info);
            if (handled) group.exemptPlanetCollision = true;
            return handled;
        }

        /// <summary>销毁由 TryCreateFragment 创建的碎片组；不存在或已销毁返回 false。</summary>
        public static bool TryRemoveFragment(int groupId)
        {
            SpaceGameComp? spaceGame = Current.Game?.GetComponent<SpaceGameComp>();
            if (spaceGame == null || groupId < 0 || spaceGame.GetGroupById(groupId) == null) return false;
            tracked.Remove(groupId);
            spaceGame.DestroyGroup(groupId, "rms-fragment-removed");
            return true;
        }
    }
}
