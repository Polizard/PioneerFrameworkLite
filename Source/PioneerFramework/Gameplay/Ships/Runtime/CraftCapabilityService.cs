using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 子模组能力提供者：从实际设备/地图建筑/特殊规则追加能力授予。
    /// 运行时会合并显式标记、已装 Part 标签、旧版回退和所有提供者；提供者抛异常会被隔离并登记说明。
    /// </summary>
    public interface ICraftCapabilityProvider
    {
        IEnumerable<CraftCapabilityGrant> GetGrants(CraftRecord craft);
    }

    /// <summary>
    /// 能力判定的运行入口（阶段二 §1）：合并“显式标记 + 旧版回退 + 已装 Part 实际能力 + 子模组提供者”。
    /// 管理界面、PFView、地图设施和对接/离坞/扩图都应调用本服务，不再各自读 CraftKind 做能力推断。
    /// 缺设备/Def 缺失时不会凭空授予能力；提供者异常隔离并写入评估说明。
    /// </summary>
    public static class CraftCapabilityService
    {
        private static readonly List<ICraftCapabilityProvider> providers = new();

        public static IReadOnlyList<ICraftCapabilityProvider> Providers => providers;

        /// <summary>注册能力提供者（子模组/测试）。重复注册同一实例会被忽略。</summary>
        public static void RegisterProvider(ICraftCapabilityProvider provider)
        {
            if (provider == null || providers.Contains(provider)) return;
            providers.Add(provider);
        }

        public static bool UnregisterProvider(ICraftCapabilityProvider provider)
            => provider != null && providers.Remove(provider);

        /// <summary>清空子模组提供者（仅测试/重载用；不影响显式/Part/旧版回退）。</summary>
        public static void ClearProviders() => providers.Clear();

        /// <summary>评估一艘船籍的全部能力；每次调用重新读取 Part/提供者，避免能力缓存过期。</summary>
        public static CraftCapabilityReport Evaluate(CraftRecord? craft)
        {
            var report = new CraftCapabilityReport();
            if (craft == null) return report;
            var notes = new List<string>();
            var grants = new List<CraftCapabilityGrant>();

            // 1) 显式能力标记（子模组改造/新船籍写入）；旧存档为 None 时走旧版回退。
            if (craft.capabilities != CraftCapabilities.None)
            {
                grants.Add(new CraftCapabilityGrant(CraftCapabilitySource.Explicit, craft.capabilities, "船籍显式能力"));
            }
            else
            {
                CraftCapabilities legacy = CraftCapabilityRules.LegacyDefaults(craft.kind, craft.isBaseCraft);
                if (legacy != CraftCapabilities.None)
                    grants.Add(new CraftCapabilityGrant(CraftCapabilitySource.Legacy, legacy,
                        $"旧版回退（{craft.kind}；未写显式能力；保留主图/停靠保护）"));
            }

            // 2) 船籍能力标签（XML/子模组可写；未知标签只记说明，不授予能力）。
            CraftCapabilities tags = CraftCapabilityRules.ParseTags(craft.capabilityTags, notes);
            if (tags != CraftCapabilities.None)
                grants.Add(new CraftCapabilityGrant(CraftCapabilitySource.Explicit, tags, "船籍能力标签"));

            // 3) 已实际安装的 Part：只认真实安装件，不读 cancelled/设计草稿/缺失 Def。
            CraftCapabilities partFlags = CollectInstalledPartCapabilities(craft, notes, grants);
            _ = partFlags;

            // 3b) 地图归属格上的真实建筑/设备能力（拆除/摧毁即失去；不扫描未归属格/蓝图/框架）。
            CollectMapBuildingCapabilities(craft, notes, grants);

            // 4) 子模组/设施提供者。
            for (int i = 0; i < providers.Count; i++)
            {
                try
                {
                    IEnumerable<CraftCapabilityGrant>? extra = providers[i].GetGrants(craft);
                    if (extra == null) continue;
                    foreach (CraftCapabilityGrant grant in extra)
                        if (grant != null && grant.capabilities != CraftCapabilities.None) grants.Add(grant);
                }
                catch (Exception e)
                {
                    notes.Add($"能力提供者 {providers[i].GetType().Name} 失败，已隔离：{e.Message}");
                }
            }

            report = CraftCapabilityRules.Combine(grants);
            report.notes = notes;
            return report;
        }

        private static CraftCapabilities CollectInstalledPartCapabilities(CraftRecord craft, List<string> notes,
            List<CraftCapabilityGrant> grants)
        {
            CraftCapabilities flags = CraftCapabilities.None;
            if (craft.installedParts == null) return flags;
            for (int i = 0; i < craft.installedParts.Count; i++)
            {
                PartPlacement? part = craft.installedParts[i];
                if (part == null || part.cancelled || string.IsNullOrEmpty(part.defName)) continue;
                ShipPartDef? def = null;
                try { def = DefDatabase<ShipPartDef>.GetNamedSilentFail(part.defName); }
                catch (Exception e) { notes.Add($"读取 Part Def `{part.defName}` 失败：{e.Message}"); }
                if (def == null)
                {
                    notes.Add($"已装 Part `{part.defName}` 缺失定义：不授予能力。");
                    continue;
                }
                CraftCapabilities partCaps = CraftCapabilityRules.ParseTags(def.capabilityTags, notes);
                // 实际乘员容量给“载人”；无图判定由记录/模块规则决定，不由 Part 单独猜测。
                if (def.crewCapacity > 0f) partCaps |= CraftCapabilities.Crew;
                // 实际推进设备（推进器/RCS）授予机动；不因船种标签授予。
                if (string.Equals(def.category, "thruster", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(def.category, "rcs", StringComparison.OrdinalIgnoreCase))
                    partCaps |= CraftCapabilities.Mobility;
                if (partCaps == CraftCapabilities.None) continue;
                flags |= partCaps;
                grants.Add(new CraftCapabilityGrant(CraftCapabilitySource.InstalledPart, partCaps,
                    $"{part.defName}（{part.instanceId}）"));
            }
            return flags;
        }

        /// <summary>扫描本船在当前地图归属格上的真实建筑；无归属组件/地图未就绪时静默跳过（不伪报能力）。</summary>
        private static void CollectMapBuildingCapabilities(CraftRecord craft, List<string> notes,
            List<CraftCapabilityGrant> grants)
        {
            if (craft.mapId < 0) return;
            Map? map = CraftRegistry.FindMap(craft.mapId);
            if (map == null) return;
            MapComponent_CraftOwnership? comp;
            try { comp = map.GetComponent<MapComponent_CraftOwnership>(); }
            catch { return; } // 未初始化/已销毁的地图不可读：不授予建筑能力，也不影响其它来源。
            if (comp == null) return;
            var seen = new HashSet<int>();
            try
            {
                if (map.thingGrid == null) return;
                foreach (IntVec3 cell in comp.GetCells(craft.craftId))
                {
                    List<Thing> things = map.thingGrid.ThingsListAt(cell);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing thing = things[i];
                        if (thing == null || thing.Destroyed || !seen.Add(thing.thingIDNumber)) continue;
                        CompCraftCapabilitySource? source = thing.TryGetComp<CompCraftCapabilitySource>();
                        CraftCapabilities caps = source?.Capabilities ?? CraftCapabilities.None;
                        // 实际船坞设备：船坞核心/启用的模块化设施授予船坞制造能力；拆除/停用即失去。
                        CompShipyardCore? shipyardCore = thing.TryGetComp<CompShipyardCore>();
                        CompShipyardFacility? shipyardFacility = thing.TryGetComp<CompShipyardFacility>();
                        bool grantsShipyard = (shipyardCore != null && shipyardCore.IsAlive) ||
                                              (shipyardFacility != null && shipyardFacility.IsOperational);
                        if (grantsShipyard) caps |= CraftCapabilities.Shipyard;
                        if (shipyardCore != null && shipyardCore.IsAlive && shipyardCore.Props.capDock)
                            caps |= CraftCapabilities.DockHost;
                        if (caps == CraftCapabilities.None) continue;
                        string reason = source != null && caps == source.Capabilities ? "设备声明" :
                            (grantsShipyard ? "船坞设备" : "实际设备");
                        grants.Add(new CraftCapabilityGrant(CraftCapabilitySource.MapBuilding, caps,
                            $"{thing.def?.defName ?? thing.GetType().Name}（{thing.LabelShort}，{reason}）"));
                    }
                }
            }
            catch (Exception e)
            {
                notes.Add($"扫描地图建筑能力失败（不授予建筑能力）：{e.Message}");
            }
        }

        public static CraftCapabilities Get(CraftRecord? craft) => Evaluate(craft).capabilities;

        public static bool Has(CraftRecord? craft, CraftCapabilities capability)
            => Evaluate(craft).Has(capability);

        public static bool HasAny(CraftRecord? craft, CraftCapabilities anyOf)
            => Evaluate(craft).HasAny(anyOf);

        public static string DescribeMissing(CraftRecord? craft, CraftCapabilities required)
        {
            CraftCapabilityReport report = Evaluate(craft);
            return CraftCapabilityRules.DescribeMissing(report.capabilities, required);
        }

        /// <summary>给船籍追加显式能力（子模组改造现有飞船为基地/服务船等）。不覆盖已安装件能力。</summary>
        public static void Grant(CraftRecord? craft, CraftCapabilities capabilities)
        {
            if (craft == null || capabilities == CraftCapabilities.None) return;
            craft.capabilities |= capabilities;
        }

        /// <summary>替换船籍显式能力集合（传 None 会回到旧版回退，这是旧存档语义）。</summary>
        public static void SetCapabilities(CraftRecord? craft, CraftCapabilities capabilities)
        {
            if (craft == null) return;
            craft.capabilities = capabilities;
        }

        /// <summary>移除显式能力位；若清空后船籍是旧版站/基准船，仍会按旧版回退保留主图保护。</summary>
        public static void Revoke(CraftRecord? craft, CraftCapabilities capabilities)
        {
            if (craft == null || capabilities == CraftCapabilities.None) return;
            craft.capabilities &= ~capabilities;
        }

        /// <summary>把一组能力显示为“所需/缺少”的可读说明（管理面板/规划预览共用）。</summary>
        public static string DescribeRequirement(CraftRecord? craft, CraftCapabilities required)
        {
            if (required == CraftCapabilities.None) return "无额外能力要求。";
            CraftCapabilityReport report = Evaluate(craft);
            CraftCapabilities missing = CraftCapabilityRules.Missing(report.capabilities, required);
            return missing == CraftCapabilities.None
                ? "满足（" + CraftCapabilityRules.Describe(required) + "）"
                : "缺少 " + CraftCapabilityRules.Describe(missing) + "；当前能力：" + report.Describe();
        }
    }
}
