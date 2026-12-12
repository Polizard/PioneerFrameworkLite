using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Landing
{
    /// <summary>
    /// P1-1：AI 有图组触地后的纯世界标记。
    /// 无 MapParent/地图、永久、不可打捞、不可进入；只用于世界地图上的「这里毁了一艘船」。
    /// </summary>
    public sealed class LandedWreckWorldObject : WorldObject
    {
        public int SourceGroupId = -1;

        public override string GetInspectString() =>
            LandingWorldObjectPresentation.JoinInspectLines(base.GetInspectString(), "PFL_LandingWreckInspect".Translate());

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref SourceGroupId, "sourceGroupId", -1);
        }
    }
}
