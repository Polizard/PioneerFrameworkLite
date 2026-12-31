using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NFexp.Research;

namespace NFexp.Tests
{
    /// <summary>测试用：直接解析 NFexp/1.7/Defs XML（不启动游戏、不依赖 DefDatabase），钉住内容表与门控规则。</summary>
    internal static class TestDefs
    {
        public sealed record ResearchInfo(string DefName, float BaseCost, List<string> Prereqs, List<string> HiddenPrereqs, string Bench, string Tab, string TechLevel);
        public sealed record NodeInfo(string Research, double RequiredData, string RequiredRecord);
        public sealed record ActivityInfo(string DefName, string EventId, string MissionKind, string TestKind, bool RequiresScience, double BaseData, bool GrantsRecord, string OpensResearch, int Order);

        public static string Root => AppContext.BaseDirectory;

        public static string DefPath(params string[] parts) => Path.Combine(new[] { Root, "Defs" }.Concat(parts).ToArray());

        private static XDocument Load(params string[] parts)
        {
            string path = DefPath(parts);
            if (!File.Exists(path))
                throw new FileNotFoundException("测试需要 NFexp Def XML；未找到：" + path, path);
            return XDocument.Load(path);
        }

        public static List<ResearchInfo> Research()
        {
            XDocument doc = Load("ResearchProjectDefs", "Aerospace.xml");
            var list = new List<ResearchInfo>();
            foreach (XElement e in doc.Root!.Elements("ResearchProjectDef"))
            {
                list.Add(new ResearchInfo(
                    (string)e.Element("defName")!,
                    float.Parse((string)e.Element("baseCost") ?? "0", System.Globalization.CultureInfo.InvariantCulture),
                    e.Element("prerequisites")?.Elements("li").Select(x => x.Value.Trim()).ToList() ?? new List<string>(),
                    e.Element("hiddenPrerequisites")?.Elements("li").Select(x => x.Value.Trim()).ToList() ?? new List<string>(),
                    (string)e.Element("requiredResearchBuilding") ?? "",
                    (string)e.Element("tab") ?? "",
                    (string)e.Element("techLevel") ?? ""));
            }
            return list;
        }

        public static List<NodeInfo> Nodes()
        {
            XDocument doc = Load("AerospaceNodeDefs", "AerospaceNodes.xml");
            return doc.Root!.Elements("AerospaceNodeDef").Select(e => new NodeInfo(
                (string)e.Element("research") ?? "",
                double.Parse((string)e.Element("requiredData") ?? "0", System.Globalization.CultureInfo.InvariantCulture),
                (string)e.Element("requiredRecord") ?? "")).ToList();
        }

        public static List<ActivityInfo> Activities()
        {
            XDocument doc = Load("AerospaceActivityDefs", "Activities.xml");
            return doc.Root!.Elements("AerospaceActivityDef").Select(e => new ActivityInfo(
                (string)e.Element("defName") ?? "",
                (string)e.Element("eventId") ?? "",
                (string)e.Element("missionKind") ?? "",
                (string)e.Element("testKind") ?? "",
                string.Equals((string)e.Element("requiresSciencePayload") ?? "false", "true", StringComparison.OrdinalIgnoreCase),
                double.Parse((string)e.Element("baseData") ?? "0", System.Globalization.CultureInfo.InvariantCulture),
                !string.Equals((string)e.Element("grantsRecord") ?? "true", "false", StringComparison.OrdinalIgnoreCase),
                (string)e.Element("opensResearch") ?? "",
                int.Parse((string)e.Element("order") ?? "0", System.Globalization.CultureInfo.InvariantCulture))).ToList();
        }

        public static List<ActivityRule> Rules() => Activities().Select(a => new ActivityRule
        {
            defName = a.DefName, eventId = a.EventId, missionKind = a.MissionKind, testKind = a.TestKind,
            requiresSciencePayload = a.RequiresScience, baseData = a.BaseData, grantsRecord = a.GrantsRecord,
            opensResearch = a.OpensResearch, order = a.Order
        }).ToList();

        public static ActivityInfo Activity(string defName) => Activities().Single(a => a.DefName == defName);
    }
}
