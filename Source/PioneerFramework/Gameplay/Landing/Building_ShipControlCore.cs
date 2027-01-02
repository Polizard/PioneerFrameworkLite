using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P3a：地图侧“船载控制核心”标记（D17 最小成立的一项）。本身不跑物理；起飞前置检查它是否在船 Area 内。
    /// 设计侧 `ControlCoreComponentData` 仍是 part 组件；两者不是同一个东西。
    /// </summary>
    public sealed class Building_ShipControlCore : Building
    {
        public override string GetInspectString() => "PFL_ShipControlCoreInspect".Translate();
    }
}
