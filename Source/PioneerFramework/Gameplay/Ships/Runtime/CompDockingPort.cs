using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// T5 通用对接口建筑 Comp：让建造/读数/重建列表使用同一个稳定端口 ID。
    /// 属性来自 XML（口径、通道长度、机械/可通行、共享电力/推进剂/货物）。
    /// </summary>
    public class CompProperties_DockingPort : CompProperties
    {
        public float width = 2f;
        public float height = 2f;
        public float channelMinLength = 0.5f;
        public float channelMaxLength = 8f;
        public bool supportsTraversable = true;
        public bool supportsMechanical = true;
        public bool sharePower = true;
        public bool shareFuel = true;
        public bool shareCargo = true;

        public CompProperties_DockingPort()
        {
            compClass = typeof(CompDockingPort);
        }
    }

    /// <summary>
    /// T5 建筑来源通用对接口的生命周期
    /// （交接稿 T5.1/T5.7）：建成/读档时登记到所在基准船籍（稳定 ID 由来源实例保存），
    /// 拆除/摧毁后注销；新建筑生成新 ThingID → 新 portId，不会被当成已拆旧口。
    /// 地图建筑与船体/3D 表现共用同一稳定 portId（首站外壁旧口按外法线复用 port-a/port-b）。
    /// </summary>
    public class CompDockingPort : ThingComp
    {
        /// <summary>本建筑对应的稳定端口 ID（与 CraftPartInterfaceDef.id / 关系 hostPortId/visitorPortId 一致）。</summary>
        public string pfDockPortId = "";
        public bool pfDockPortRegistered;

        public CompProperties_DockingPort Props => (CompProperties_DockingPort)props;

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            TryRegister();
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref pfDockPortId, "pfDockPortId", "");
            Scribe_Values.Look(ref pfDockPortRegistered, "pfDockPortRegistered", false);
        }

        public override void CompTick()
        {
            base.CompTick();
            // 只在尚未登记时重试（站体基准船籍可能晚于建筑生成一拍绑定）；不做全图扫描。
            if (!pfDockPortRegistered && parent != null && parent.Spawned && !parent.Destroyed) TryRegister();
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            if (pfDockPortRegistered && parent is Building building)
            {
                if (CraftDockingService.UnregisterDockingPortFromBuilding(building, out string portId, out _, map))
                    pfDockPortId = portId;
                pfDockPortRegistered = false;
            }
            base.PostDeSpawn(map, mode);
        }

        private void TryRegister()
        {
            if (parent is not Building building || building.Map == null || !building.Spawned || building.Destroyed) return;
            CompProperties_DockingPort p = Props;
            if (CraftDockingService.RegisterDockingPortFromBuilding(building, out string portId, out _,
                    p.width, p.height, p.channelMinLength, p.channelMaxLength,
                    p.supportsTraversable, p.supportsMechanical, p.sharePower, p.shareFuel, p.shareCargo))
            {
                pfDockPortId = portId;
                pfDockPortRegistered = true;
            }
        }
    }
}
