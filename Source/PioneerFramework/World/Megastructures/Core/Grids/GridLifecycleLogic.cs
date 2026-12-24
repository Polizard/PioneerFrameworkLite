namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 生命周期切换时应当对“节点状态机”做的动作。
    ///
    /// 分工：
    /// - PFL 的 StructureLifecycle 只表达**结构整体**能不能跑（激活/暂停/退役）；
    /// - 我们的节点状态机表达**每个部件**的形态（完好/损毁/展开…）；
    /// - 两者通过本枚举的四个动作解耦，节点状态机不需要知道生命周期是什么。
    /// </summary>
    public enum GridLifecycleAction
    {
        /// <summary>什么都不做（同一状态、或与节点无关的切换）。</summary>
        None = 0,

        /// <summary>结构被激活：节点按各自状态恢复运行（保留建造进度与状态数据）。</summary>
        ResumeNodes = 1,

        /// <summary>结构被暂停：节点冻结（不推进、不生产），但状态与数据保持不变。</summary>
        FreezeNodes = 2,

        /// <summary>结构进入退役/已退役：节点按退役处理（关闭子节点、停止渲染或切残骸）。</summary>
        RetireNodes = 3
    }

    /// <summary>
    /// 生命周期 → 节点动作的纯映射。
    ///
    /// 规则（表驱动，覆盖所有已知组合）：
    ///   → Active               : ResumeNodes
    ///   Active → Suspended     : FreezeNodes
    ///   Suspended → Created    : None（不该发生；交给上层拒绝）
    ///   → Decommissioning      : RetireNodes
    ///   → Retired              : RetireNodes
    ///   其它（同状态、逆向）    : None
    ///
    /// 为什么单独抽成纯函数：PFL 的生命周期不在我们的测试范围里，
    /// 但“切换后该干什么”可以完全脱离游戏验证。
    /// </summary>
    public static class GridLifecycleLogic
    {
        /// <summary>计算从 <paramref name="from"/> 切到 <paramref name="to"/> 时应对节点做的事。</summary>
        public static GridLifecycleAction OnChanged(StructureLifecycle from, StructureLifecycle to)
        {
            if (from == to)
            {
                return GridLifecycleAction.None;
            }
            switch (to)
            {
                case StructureLifecycle.Active:
                    // 从 Created（刚建好）或 Suspended（恢复）进入运行，都按“恢复节点”处理
                    return GridLifecycleAction.ResumeNodes;
                case StructureLifecycle.Suspended:
                    return GridLifecycleAction.FreezeNodes;
                case StructureLifecycle.Decommissioning:
                case StructureLifecycle.Retired:
                    return GridLifecycleAction.RetireNodes;
                case StructureLifecycle.Created:
                    // 回到 Created 不是合法前进方向；不主动改节点，交给调用方拒绝
                    return GridLifecycleAction.None;
                default:
                    return GridLifecycleAction.None;
            }
        }

        /// <summary>结构当前是否允许节点推进（暂停/退役期间不推进）。</summary>
        public static bool NodesCanRun(StructureLifecycle lifecycle)
        {
            return lifecycle == StructureLifecycle.Active;
        }
    }
}
