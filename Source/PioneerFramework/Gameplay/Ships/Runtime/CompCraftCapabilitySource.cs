using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 地图建筑/设备的实际能力来源（阶段二 §1）：子模组给建筑加本 Comp 并声明能力标签，
    /// 能力判定会扫描本船归属格上的真实建筑；设备被拆除/摧毁后能力随之消失，不做永久核心硬编码。
    /// </summary>
    public class CompProperties_CraftCapabilitySource : CompProperties
    {
        public List<string> capabilityTags = new();

        public CompProperties_CraftCapabilitySource()
        {
            compClass = typeof(CompCraftCapabilitySource);
        }
    }

    public class CompCraftCapabilitySource : ThingComp
    {
        public CompProperties_CraftCapabilitySource Props => (CompProperties_CraftCapabilitySource)props;

        public CraftCapabilities Capabilities => CraftCapabilityRules.ParseTags(Props.capabilityTags);

        public override string CompInspectStringExtra()
        {
            CraftCapabilities caps = Capabilities;
            return caps == CraftCapabilities.None ? "" : "提供能力：" + CraftCapabilityRules.Describe(caps);
        }
    }
}