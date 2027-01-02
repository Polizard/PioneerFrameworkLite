using System;
using PioneerFramework;
using PioneerFramework.Launch;

namespace NFexp.Launch
{
    /// <summary>探空与再入共用的末段控制器。只提交发动机指令，碰撞、耗料和着陆由 PFL 处理。</summary>
    public static class LandingGuidance
    {
        public const double ClearanceMarginMeters = 40.0;

        /// <param name="relativeVelocity">已计入上步待施加冲量、已扣除地表共转的速度。</param>
        public static DVector3 PlanImpulse(double altitude, DVector3 up, DVector3 relativeVelocity,
            double gravity, double fullAcceleration, double dt, double designDeceleration, double touchdownSpeed)
        {
            if (!(dt > 0) || !(fullAcceleration > 0) || !(altitude > 0) || !(gravity >= 0)
                || !(designDeceleration > 0) || !(touchdownSpeed > 0)) return DVector3.zero;

            double radial = DVector3.Dot(relativeVelocity, up);
            DVector3 horizontal = relativeVelocity - up * radial;
            double sideways = horizontal.magnitude;

            // 本步下令，冲量在下一物理步开始时才到达。忽略阻力和离心项，保守估计下落距离。
            double nextHeight = altitude + (radial - 0.5 * gravity * dt) * dt;
            if (nextHeight <= 0.0) return DVector3.zero;
            double nextDown = gravity * dt - radial;
            double decel = Math.Min(designDeceleration, 0.8 * Math.Max(0, fullAcceleration - gravity));

            // 留出一整步的滑行距离 v*dt，再允许按净减速度 a 降到目标速度：
            // v*dt + (v² - vt²)/(2a) <= h。解正根，近地保持缓慢下降。
            double step = decel * dt;
            double remaining = Math.Max(0, nextHeight - ClearanceMarginMeters);
            double limit = Math.Max(touchdownSpeed,
                Math.Sqrt(step * step + touchdownSpeed * touchdownSpeed + 2 * decel * remaining) - step);
            double budget = fullAcceleration * dt;
            double verticalDv = Math.Clamp(nextDown - limit, 0, budget);
            DVector3 impulse = up * verticalDv;

            // 在总推力内优先保住垂直制动。滑行时仅纠正超出总速度包线的侧向漂移。
            if (sideways > 1e-6)
            {
                double down = Math.Max(0, nextDown);
                double horizontalLimit = Math.Sqrt(Math.Max(0, limit * limit - down * down));
                double horizontalDv = Math.Clamp(sideways - horizontalLimit, 0,
                    Math.Sqrt(Math.Max(0, budget * budget - verticalDv * verticalDv)));
                impulse -= horizontal * (horizontalDv / sideways);
            }
            return impulse;
        }

        public static bool Command(SpaceGameComp space, SpaceEntityGroup group, IPropulsionSource? source,
            double altitude, DVector3 up, DVector3 relativeVelocity, double gravity,
            double designDeceleration, double touchdownSpeed)
        {
            double dt = LaunchService.GuidanceStepSeconds;
            double thrust = 0;
            if (source != null && source.TotalPropellantMass > 0.01)
                for (int n = 0; n < source.Networks.Count; n++)
                    thrust += source.Networks[n].Thrust;

            double mass = source?.TotalPropellantMass ?? 0;
            foreach (int id in group.GetEntityIds())
                mass += space.GetEntityById(id)?.TotalMass ?? 0;
            DVector3 impulse = PlanImpulse(altitude, up, relativeVelocity, gravity,
                mass > 0 ? thrust / mass : 0, dt, designDeceleration, touchdownSpeed);

            // 每次重新求解方向，清除上一条燃烧指令的轨道坐标分量。保留 PFL 已记账的 pendingImpulse。
            if (group.HasActiveBurn) group.EndBurn();
            if (!(impulse.sqrMagnitude > 1e-12)) return false;
            group.SetBurnCommand(impulse, impulse.magnitude / dt);
            return group.HasActiveBurn;
        }

        /// <summary>
        /// 真实全船可用加速度（推力/总质量）：按当前编队真实推进网络与真实质量汇总（含干重/余油），
        /// 供真实来船返航的末段制导与着陆预算使用；不沿用试验段写死的设计加速度。
        /// </summary>
        public static double FullAcceleration(SpaceGameComp space, SpaceEntityGroup group, IPropulsionSource? source)
        {
            double thrust = 0;
            if (source != null && source.TotalPropellantMass > 0.01)
                for (int n = 0; n < source.Networks.Count; n++)
                    thrust += source.Networks[n].Thrust;
            double mass = source?.TotalPropellantMass ?? 0;
            foreach (int id in group.GetEntityIds())
                mass += space.GetEntityById(id)?.TotalMass ?? 0;
            return mass > 0 ? thrust / mass : 0;
        }
    }
}
