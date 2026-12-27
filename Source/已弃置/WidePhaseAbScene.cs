using PioneerFramework.Combat;
using RimWorld;
using Verse;

namespace PioneerFramework.Debug
{
    /// <summary>
    /// 宽相一键 A/B 的**场景复位**（2026-11-28，宽相性能收口 §3）：在同一对船上连跑多趟时，
    /// 把位置/速度/角速度恢复到刚铺场的值，再丢掉扫掠历史/粗网格登记。
    ///
    /// 为什么不用销毁重建：`SpaceGameComp.DestroyGroup` 在物理步内是禁区（既有验收器为此专门
    /// 等到 UI 安全时机）。复位只写 `CurrentOrbit` 的三个字段 + 调 `CombatManager.ResetSweepHistory`
    /// （后者本来就是"抛级原点重定"用的生产入口），属于既有的步内位置写路径。
    ///
    /// 限制：圆轨船的解析位置由 tick 决定，复位无意义 ⇒ 直接报 false（调用方应判失败而不是硬跑）。
    /// </summary>
    internal static class WidePhaseAbScene
    {
        internal struct Snapshot
        {
            public bool valid;
            public int aId, bId;
            public DVector3 aPos, aVel, bPos, bVel;
            public DQuaternion aRot, bRot;
        }

        /// <summary>抓一对船的初始位姿（铺场后立刻调用）。圆轨/缺组 ⇒ `valid=false`。</summary>
        internal static Snapshot Capture(SpaceEntityGroup a, SpaceEntityGroup b)
        {
            var s = new Snapshot { valid = false };
            if (a == null || b == null) return s;
            if (a.IsCircularOrbit || b.IsCircularOrbit) return s;
            s.aId = a.GroupId;
            s.bId = b.GroupId;
            s.aPos = a.CurrentOrbit.positionSystem.v;
            s.aVel = a.CurrentOrbit.velocitySystem.v;
            s.bPos = b.CurrentOrbit.positionSystem.v;
            s.bVel = b.CurrentOrbit.velocitySystem.v;
            s.aRot = a.CurrentOrbit.rotation;
            s.bRot = b.CurrentOrbit.rotation;
            s.valid = true;
            return s;
        }

        /// <summary>把一对船复位到快照状态；返回是否成功（组不见了/变圆轨 ⇒ false）。
        /// 复位项：位置、速度、姿态（碰撞会给角冲量 ⇒ 不复位姿态就不是同一初始条件）、角速度、扫掠历史。</summary>
        internal static bool Restore(in Snapshot s, out string why)
        {
            why = null;
            if (!s.valid) { why = "快照无效（圆轨船无法复位）"; return false; }
            var sg = SpaceGameComp.GetCached();
            if (sg == null) { why = "没有 SpaceGameComp"; return false; }
            var a = sg.GetGroupById(s.aId);
            var b = sg.GetGroupById(s.bId);
            if (a == null || b == null) { why = "对撞船不在了（可能已爆炸/被清场）"; return false; }
            if (a.IsCircularOrbit || b.IsCircularOrbit) { why = "船变成了圆轨"; return false; }

            a.CurrentOrbit.positionSystem = (SystemVec3)s.aPos;
            a.CurrentOrbit.velocitySystem = (SystemVec3)s.aVel;
            a.CurrentOrbit.rotation = s.aRot;
            b.CurrentOrbit.positionSystem = (SystemVec3)s.bPos;
            b.CurrentOrbit.velocitySystem = (SystemVec3)s.bVel;
            b.CurrentOrbit.rotation = s.bRot;
            a.angularVelocity = DVector3.zero;
            b.angularVelocity = DVector3.zero;

            var cm = Current.Game?.GetComponent<CombatManager>();
            cm?.ResetSweepHistory(a);
            cm?.ResetSweepHistory(b);
            return true;
        }

        internal static string Describe(in Snapshot s)
            => $"A=G{s.aId} pos=({s.aPos.x:F0},{s.aPos.y:F0},{s.aPos.z:F0}) vel=({s.aVel.x:F2},{s.aVel.y:F2},{s.aVel.z:F2})｜" +
               $"B=G{s.bId} pos=({s.bPos.x:F0},{s.bPos.y:F0},{s.bPos.z:F0}) vel=({s.bVel.x:F2},{s.bVel.y:F2},{s.bVel.z:F2})";
    }
}
