namespace PioneerFramework
{
    /// <summary>
    /// **ECC-3 位置/速度状态的权威归属**（2026-12-21，纯核心）。
    /// 优先级必须与 `SpaceGameComp.ComputeGroupPhysics` 的分支顺序一致：
    /// 落地解析（最先早退）→ 解析搬运 → 解析悬浮 → 解析圆轨 → 物理积分。
    /// 只有权威模式负责把状态物化；其余旧解析标志只能被清除，不能反过来覆盖权威状态。
    /// </summary>
    internal enum PhysicsAuthority : byte
    {
        Physics = 0,
        Landed = 1,
        AnalyticTransfer = 2,
        AnalyticHover = 3,
        CircularOrbit = 4
    }

    internal static class PhysicsAuthorityCore
    {
        internal static PhysicsAuthority Resolve(bool landed, bool transferActive, bool hoverActive,
            bool hoverAnalytic, bool isCircularOrbit)
        {
            if (landed) return PhysicsAuthority.Landed;
            if (transferActive) return PhysicsAuthority.AnalyticTransfer;
            if (hoverActive && hoverAnalytic) return PhysicsAuthority.AnalyticHover;
            if (isCircularOrbit) return PhysicsAuthority.CircularOrbit;
            return PhysicsAuthority.Physics;
        }
    }
}
