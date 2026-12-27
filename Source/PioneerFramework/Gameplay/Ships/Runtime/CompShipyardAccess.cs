using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>施工通道/附属平台配置：默认只负责把占格强制归空间站（可关闭，但正常玩法不需要）。</summary>
    public class CompProperties_ShipyardAccess : CompProperties
    {
        /// <summary>落成/读档后是否把占格强制归空间站。</summary>
        public bool claimStationCells = true;

        public CompProperties_ShipyardAccess()
        {
            compClass = typeof(CompShipyardAccess);
        }
    }

    /// <summary>
    /// 施工通道/附属平台建筑 Comp（交接稿 §3.1：施工通道、船坞自身结构及其附属平台按用途自动识别为空间站）。
    /// 落成与读档恢复时都调用 CraftOwnershipService.ClaimStationCells(parent)，把占格强制归空间站，
    /// 防止这些格被船体订单吞并或读档后归错；本 Comp 不参与船坞能力/订单判定。
    /// 另外 ShipyardManager.FinalizeInit 会在读档后再做一遍船坞类建筑的占格确认，兜住 Thing 生成顺序差异。
    /// </summary>
    public class CompShipyardAccess : ThingComp
    {
        public CompProperties_ShipyardAccess Props => (CompProperties_ShipyardAccess)props;

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (Props.claimStationCells) CraftOwnershipService.ClaimStationCells(parent);
        }
    }
}
