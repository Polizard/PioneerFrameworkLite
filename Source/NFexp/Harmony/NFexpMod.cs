using Verse;

namespace NFexp.HarmonyPatches
{
    /// <summary>
    /// NFexp 唯一 Mod 入口（RimWorld 在 LoadAllActiveMods → CreateModClasses 阶段实例化程序集里的 Mod 子类，
    /// 早于 Def XML 解析与 ResolveReferences）。在这里提前安装 Harmony 补丁，确保
    /// ResearchProjectDef.ResolveReferences 的 postfix 首次加载就生效；不改 About.xml、不读写设置。
    /// 唯一性由 Source/NFexp.Tests/ResearchDetailTests 锁定（NFexp 程序集只允许这一个 Mod 子类）。
    /// </summary>
    public class NFexpMod : Mod
    {
        public NFexpMod(ModContentPack content) : base(content)
        {
            NFexpPatchInstaller.EnsurePatched();
            NFexp.Ground.StationDeploymentRules.EnsureRegistered();
            NFexp.UI.StationOperationsRules.EnsureRegistered();
        }
    }
}
