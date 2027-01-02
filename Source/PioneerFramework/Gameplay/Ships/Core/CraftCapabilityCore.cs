using System;
using System.Collections.Generic;
using System.Text;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 航天器实际能力（2026-12-27，阶段二 §1「身份与能力」）。
    /// 船、站、卫星、移动母舰共用身份；CraftKind 只做检索/显示，机动、建造、扩展、接收对接、服务等
    /// 一律看本能力集合 + 规则。能力可由子模组通过 <c>ICraftCapabilityProvider</c>、
    /// 船籍显式标记、已装 Part 的能力标签或设施实际状态授予；缺设备即失去能力。
    /// </summary>
    [Flags]
    public enum CraftCapabilities
    {
        None = 0,
        /// <summary>可承担主图保护：普通对接优先保留其地图，作为主图船/站不随意迁移。</summary>
        PrimaryMapKeeper = 1 << 0,
        /// <summary>可接收停靠（可同时保持多条停靠关系；来船不能把它当作普通迁移对象）。</summary>
        DockHost = 1 << 1,
        /// <summary>具备船坞能力：可建造/交付独立 Map 载人飞船（地表或太空船坞均可）。</summary>
        Shipyard = 1 << 2,
        /// <summary>可部署独立居住地图（核心舱/基地）；部署前为空载荷，不预先拥有地图。</summary>
        IndependentMapHabitat = 1 << 3,
        /// <summary>可用无 Map 载人方式容纳乘员（运输舱式容纳）。</summary>
        MaplessCrewed = 1 << 4,
        /// <summary>可机动（实际推进设备/规则授予）。</summary>
        Mobility = 1 << 5,
        /// <summary>可施工/建造。</summary>
        Construction = 1 << 6,
        /// <summary>可扩展（主动扩图入口；当前实现仍明确返回待评估/不可用）。</summary>
        Expansion = 1 << 7,
        /// <summary>可提供停靠/补给/维修等服务。</summary>
        Service = 1 << 8,
        /// <summary>可执行维修/翻新。</summary>
        Repair = 1 << 9,
        /// <summary>可接受远程指令（受通信策略与信号条件限制）。</summary>
        RemoteControl = 1 << 10,
        /// <summary>可自主执行（按子模组提供的程序/规则）。</summary>
        Autonomous = 1 << 11,
        /// <summary>具备通信/追踪能力（通信机制与远程限制由子模组决定）。</summary>
        Communication = 1 << 12,
        /// <summary>可执行在轨工程操作（仅通用接口；具体操作由子模组注册）。</summary>
        OrbitalEngineering = 1 << 13,
        /// <summary>可执行发射/发射后飞行程序。</summary>
        Launch = 1 << 14,
        /// <summary>可执行回收/复用。</summary>
        Recovery = 1 << 15,
        /// <summary>可接收加注（工质/设施/规则由子模组提供）。</summary>
        Refuel = 1 << 16,
        /// <summary>可载货。</summary>
        Cargo = 1 << 17,
        /// <summary>可载人（实际乘员舱/座位）。</summary>
        Crew = 1 << 18
    }

    /// <summary>能力授予来源。用于向玩家/管理界面解释“为什么可用/为什么不可用”。</summary>
    public enum CraftCapabilitySource
    {
        Legacy = 0,
        Explicit = 1,
        InstalledPart = 2,
        MapBuilding = 3,
        MapComponent = 4,
        Facility = 5,
        Submodule = 6
    }

    /// <summary>一条能力授予记录。</summary>
    public sealed class CraftCapabilityGrant
    {
        public CraftCapabilitySource source;
        public CraftCapabilities capabilities;
        public string detail = "";
        public CraftCapabilityGrant() { }
        public CraftCapabilityGrant(CraftCapabilitySource source, CraftCapabilities capabilities, string detail = "")
        {
            this.source = source;
            this.capabilities = capabilities;
            this.detail = detail ?? "";
        }
    }

    /// <summary>一次能力评估结果：能力集合 + 逐项来源 + 说明（只读快照）。</summary>
    public sealed class CraftCapabilityReport
    {
        public CraftCapabilities capabilities;
        public List<CraftCapabilityGrant> grants = new();
        public List<string> notes = new();
        /// <summary>true = 该船籍未写入显式能力，按旧版船种/基准船规则回退（保留旧存档行为）。</summary>
        public bool legacyFallbackUsed;

        public bool Has(CraftCapabilities capability)
            => capability != CraftCapabilities.None && (capabilities & capability) == capability;

        public bool HasAny(CraftCapabilities capability)
            => (capabilities & capability) != 0;

        /// <summary>返回授予指定能力的来源说明；没有则返回空列表。</summary>
        public List<string> Explain(CraftCapabilities capability)
        {
            var result = new List<string>();
            if (capability == CraftCapabilities.None) return result;
            for (int i = 0; i < grants.Count; i++)
            {
                CraftCapabilityGrant grant = grants[i];
                if (grant == null || (grant.capabilities & capability) == CraftCapabilities.None) continue;
                result.Add(string.IsNullOrEmpty(grant.detail) ? grant.source.ToString() : grant.source + ": " + grant.detail);
            }
            return result;
        }

        public string Describe()
        {
            if (capabilities == CraftCapabilities.None) return "无";
            var parts = new List<string>();
            foreach (CraftCapabilities flag in CraftCapabilityRules.AllFlags)
                if ((capabilities & flag) == flag) parts.Add(CraftCapabilityRules.Describe(flag));
            return parts.Count == 0 ? "无" : string.Join("、", parts);
        }
    }

    /// <summary>能力标签/枚举的纯规则；不依赖 Verse/Unity，可被 Pure 测试直接链接。</summary>
    public static class CraftCapabilityRules
    {
        /// <summary>稳定顺序的单个能力列表（用于 UI/文本）。</summary>
        public static readonly CraftCapabilities[] AllFlags =
        {
            CraftCapabilities.PrimaryMapKeeper, CraftCapabilities.DockHost, CraftCapabilities.Shipyard,
            CraftCapabilities.IndependentMapHabitat, CraftCapabilities.MaplessCrewed, CraftCapabilities.Mobility,
            CraftCapabilities.Construction, CraftCapabilities.Expansion, CraftCapabilities.Service,
            CraftCapabilities.Repair, CraftCapabilities.RemoteControl, CraftCapabilities.Autonomous,
            CraftCapabilities.Communication, CraftCapabilities.OrbitalEngineering, CraftCapabilities.Launch,
            CraftCapabilities.Recovery, CraftCapabilities.Refuel, CraftCapabilities.Cargo, CraftCapabilities.Crew
        };

        /// <summary>
        /// 旧版回退：未写入显式能力时，站/基准船仍保留原有主图保护与停靠宿主语义。
        /// 这里只保护“旧存档/旧服务”不因改造丢失主图保护；新对象应写入实际能力。
        /// 普通飞船即使 isBaseCraft（独立船图）也不自动获得 PrimaryMapKeeper（阶段一允许普通船合图/迁移）。
        /// </summary>
        public static CraftCapabilities LegacyDefaults(CraftKind kind, bool isBaseCraft)
        {
            CraftCapabilities flags = CraftCapabilities.None;
            if (kind == CraftKind.Station)
                flags |= CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost | CraftCapabilities.Expansion | CraftCapabilities.Service;
            if (isBaseCraft && kind == CraftKind.Station) flags |= CraftCapabilities.PrimaryMapKeeper;
            return flags;
        }

        /// <summary>解析逗号/分号/空白分隔的能力标签；忽略大小写；未知标签跳过（不伪造能力）。</summary>
        public static CraftCapabilities ParseTags(IEnumerable<string>? tags, List<string>? notes = null)
        {
            CraftCapabilities result = CraftCapabilities.None;
            if (tags == null) return result;
            foreach (string raw in tags)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string[] pieces = raw.Split(new[] { ',', ';', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < pieces.Length; i++)
                {
                    string token = pieces[i].Trim();
                    if (token.Length == 0) continue;
                    if (Enum.TryParse(token, true, out CraftCapabilities parsed) && parsed != CraftCapabilities.None)
                    {
                        result |= parsed;
                        continue;
                    }
                    // 数字标签（例如 5）仅接受明确合法值；未知文本只登记说明，不授予能力。
                    if (int.TryParse(token, out int numeric) && Enum.IsDefined(typeof(CraftCapabilities), numeric))
                    {
                        result |= (CraftCapabilities)numeric;
                        continue;
                    }
                    notes?.Add($"未知能力标签 `{token}` 已忽略（不会凭空授予能力）。");
                }
            }
            return result;
        }

        public static string Describe(CraftCapabilities capability)
        {
            var names = new List<string>();
            foreach (CraftCapabilities flag in AllFlags)
                if ((capability & flag) == flag) names.Add(LabelOf(flag));
            return names.Count == 0 ? "无" : string.Join("、", names);
        }

        private static string LabelOf(CraftCapabilities flag) => flag switch
        {
            CraftCapabilities.PrimaryMapKeeper => "主图保护",
            CraftCapabilities.DockHost => "停靠宿主",
            CraftCapabilities.Shipyard => "船坞制造",
            CraftCapabilities.IndependentMapHabitat => "独立地图居住",
            CraftCapabilities.MaplessCrewed => "无图载人",
            CraftCapabilities.Mobility => "机动",
            CraftCapabilities.Construction => "施工",
            CraftCapabilities.Expansion => "扩展",
            CraftCapabilities.Service => "服务",
            CraftCapabilities.Repair => "维修",
            CraftCapabilities.RemoteControl => "远程控制",
            CraftCapabilities.Autonomous => "自主执行",
            CraftCapabilities.Communication => "通信",
            CraftCapabilities.OrbitalEngineering => "在轨工程",
            CraftCapabilities.Launch => "发射",
            CraftCapabilities.Recovery => "回收",
            CraftCapabilities.Refuel => "加注",
            CraftCapabilities.Cargo => "载货",
            CraftCapabilities.Crew => "载人",
            _ => flag.ToString()
        };

        /// <summary>把多条授予合并为报告；相同来源/明细去重，未知/零能力忽略。</summary>
        public static CraftCapabilityReport Combine(IEnumerable<CraftCapabilityGrant>? grants)
        {
            var report = new CraftCapabilityReport();
            if (grants == null) return report;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (CraftCapabilityGrant grant in grants)
            {
                if (grant == null || grant.capabilities == CraftCapabilities.None) continue;
                string key = (int)grant.source + "|" + (int)grant.capabilities + "|" + (grant.detail ?? "");
                if (!seen.Add(key)) continue;
                // 复制一条，避免调用方后续修改共享授予对象影响报告。
                report.grants.Add(new CraftCapabilityGrant(grant.source, grant.capabilities, grant.detail));
                report.capabilities |= grant.capabilities;
                if (grant.source == CraftCapabilitySource.Legacy) report.legacyFallbackUsed = true;
            }
            return report;
        }

        /// <summary>缺哪些能力（按位返回）；required 为空视为满足。</summary>
        public static CraftCapabilities Missing(CraftCapabilities have, CraftCapabilities required)
            => required & ~have;

        public static string DescribeMissing(CraftCapabilities have, CraftCapabilities required)
        {
            CraftCapabilities missing = Missing(have, required);
            return missing == CraftCapabilities.None ? "" : "缺少能力：" + Describe(missing);
        }

        /// <summary>返回满足 required 所需的全部单项能力（用于可读的逐项原因）。</summary>
        public static List<CraftCapabilities> MissingFlags(CraftCapabilities have, CraftCapabilities required)
        {
            var list = new List<CraftCapabilities>();
            foreach (CraftCapabilities flag in AllFlags)
                if ((required & flag) == flag && (have & flag) != flag) list.Add(flag);
            return list;
        }
    }

}
