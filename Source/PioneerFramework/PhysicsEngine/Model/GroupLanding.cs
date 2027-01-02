using System;

namespace PioneerFramework
{
    /// <summary>编队接地结果（通用；与 LANDING 任务状态机/GroupLanded 分离）。</summary>
    public enum GroupLandingOutcome
    {
        None = 0,
        /// <summary>以 ≤ SpaceConstants.MaxSafeLandingSpeedMps 接地并进入 Landed 解析档（或已由 LandingTask 接管）。</summary>
        SafelyLanded = 1,
        /// <summary>接地超速 / 多 part 无图触地 / AI 有图触地等被销毁的撞击。</summary>
        Crashed = 2
    }

    /// <summary>
    /// **通用无图返回/接地结果事件载荷**（2026-12-28；见 `SpaceGameComp.GroupSafelyLanded` / `GroupCrashed`）。
    /// 只读快照；回调触发时 group 可能仍在 groups 中（Crashed 在 DestroyGroup 之前触发），也可能已销毁——
    /// 订阅方不要假设 group 一定还能查到。不会因订阅方异常而中断物理步（逐个 handler try/catch + Log.Error）。
    /// </summary>
    public sealed class GroupLandingEvent
    {
        public int groupId = -1;
        public int bodyId = -1;
        /// <summary>接地瞬间相对地表的速率（m/s，已扣自转）；与 CheckPlanetCollision 的 impactSpeed 同口径。</summary>
        public double groundSpeedMps;
        public double physicsTick;
        public DVector3 positionBody;
        public double latitudeRad;
        public double longitudeRad;
        /// <summary>本编队自创建/上次复位以来的最高高度（m，相对当前中心天体表面）。</summary>
        public double maxAltitudeMeters;
        /// <summary>本编队是否曾达到当前中心天体物理大气顶（atmosphereThickness；无大气天体恒 false）。</summary>
        public bool hasExitedAtmosphere;
        public GroupLandingOutcome outcome = GroupLandingOutcome.None;
        public string reason = "";
    }
}
