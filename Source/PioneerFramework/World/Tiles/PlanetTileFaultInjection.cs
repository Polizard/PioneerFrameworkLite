// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：e92a378
using System;

namespace PioneerFramework.Tiles
{
    /// <summary>故障注入点（P2 验收用；**默认关闭**：<see cref="PlanetTileFaultPoint.None"/>）。</summary>
    public enum PlanetTileFaultPoint
    {
        /// <summary>不注入（默认）。</summary>
        None = 0,
        /// <summary>S2：新对象已造好、H2 已算，尚未写层 —— 抛异常 ⇒ 应零改动失败（层未动，H==H0）。</summary>
        S2Prepare = 1,
        /// <summary>S3：已覆写层字段、尚未读回 H3 —— 抛异常 ⇒ 应回滚到 H0。</summary>
        S3Write = 2,
        /// <summary>S4：外部状态已刷新、尚未读回 H4 —— 抛异常 ⇒ 应回滚到 H0（含外部影子）。</summary>
        S4Refresh = 3,
        /// <summary>S5：H4 已校验、尚未收尾 —— 抛异常 ⇒ 应回滚到 H0。</summary>
        S5Finalize = 4,
        /// <summary>回滚 R1：旧层字段已换回、尚未校验 R1 —— 抛异常 ⇒ 回滚失败 ⇒ FATAL（仅此组合会 FATAL）。</summary>
        RollbackR1 = 5,
        /// <summary>
        /// 组合：先在 S3（已覆写层）抛异常触发回滚，再在回滚 R1 抛异常 ⇒ 模拟"回滚本身失败" ⇒ FATAL + 抛。
        /// 单独 Arm(RollbackR1) 不会触发（没有失败就没有回滚）。
        /// </summary>
        S3WriteAndRollbackR1 = 6,
    }

    /// <summary>
    /// 故障注入钩子（计划 §5.2："测试钩子必须在每个检查点都能抛/伪造不符，验证走回滚并回到 H0"）。
    /// 默认 <see cref="Armed"/> = None：不注入、零行为变化。调试动作在跑一次编辑前 <see cref="Arm"/>，
    /// 触发一次后自动清除（一次性）。生产路径不 Arm。
    /// </summary>
    public static class PlanetTileFaultInjection
    {
        /// <summary>当前已武装的注入点（默认 None）。</summary>
        public static PlanetTileFaultPoint Armed { get; private set; } = PlanetTileFaultPoint.None;

        /// <summary>武装一个注入点（一次性；触发后自动清为 None）。</summary>
        public static void Arm(PlanetTileFaultPoint point) => Armed = point;

        /// <summary>撤销武装。</summary>
        public static void Clear() => Armed = PlanetTileFaultPoint.None;

        /// <summary>若当前武装点 == <paramref name="point"/> 则消耗它并抛异常（模拟该检查点失败）。</summary>
        internal static void Fire(PlanetTileFaultPoint point)
        {
            if (Armed == point)
            {
                Armed = PlanetTileFaultPoint.None;
                throw new InvalidOperationException("瓦片编辑故障注入：" + point);
            }
            if (Armed == PlanetTileFaultPoint.S3WriteAndRollbackR1)
            {
                if (point == PlanetTileFaultPoint.S3Write)
                {
                    // 保留武装（留给回滚阶段）
                    throw new InvalidOperationException("瓦片编辑故障注入：S3Write（为触发回滚）");
                }
                if (point == PlanetTileFaultPoint.RollbackR1)
                {
                    Armed = PlanetTileFaultPoint.None;
                    throw new InvalidOperationException("瓦片编辑故障注入：RollbackR1（回滚阶段）");
                }
            }
        }
    }
}
