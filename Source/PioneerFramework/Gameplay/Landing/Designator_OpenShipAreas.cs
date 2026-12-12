using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P2-2：挂在原版「区域」分类（<c>DesignationCategoryDef Zone</c>）的入口按钮。
    /// 只负责打开船列表；不进入 Designator 选择态（点一下即开窗）。
    /// </summary>
    public sealed class Designator_OpenShipAreas : Designator
    {
        public Designator_OpenShipAreas()
        {
            defaultLabel = "PFL_ShipAreasButton".Translate();
            defaultDesc = "PFL_ShipAreasDesc".Translate();
            icon = ContentFinder<Texture2D>.Get("UI/Designators/AreaAllowedExpand");
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c) => false;

        public override void DesignateSingleCell(IntVec3 c)
        {
        }

        public override void ProcessInput(Event ev) => Find.WindowStack.Add(new Window_ShipRegistry());
    }
}
