using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// T8 内容侧回归（不启动游戏）：首站船坞三件套的工料合计与文档一致（360 钢 + 14 工业部件）、
    /// 站用甲板承重覆盖船坞所需 Heavy/Medium、首站核心舱外部件化学罐与可选飞船化学罐/推进器同工质，
    /// 站体初始为空罐（由 T6 补给艇补油），保证“由本站加注”的首个验证构型能用同一种工质。
    /// </summary>
    public sealed class ShipyardT8ContentTests
    {
        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "global.json")) && Directory.Exists(Path.Combine(dir, "NFexp"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            }
            throw new DirectoryNotFoundException("找不到 PFL 仓库根：" + AppContext.BaseDirectory);
        }

        private static XDocument LoadPfl(string relative)
        {
            string path = Path.Combine(FindRepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "缺少文件：" + path);
            return XDocument.Load(path);
        }

        private static Dictionary<string, XElement> DefsOf(string relative, string elementName)
            => LoadPfl(relative).Root!.Elements(elementName).Where(e => (string?)e.Element("defName") != null)
                .ToDictionary(e => (string)e.Element("defName")!, e => e);

        private static Dictionary<string, XElement> Things(string relative) => DefsOf(relative, "ThingDef");

        private static Dictionary<string, XElement> ShipParts(string relative) => DefsOf(relative, "ShipPartDef");

        [Fact]
        public void ShipyardMaterialExample_MatchesDocs_AndStationDeckCoversAffordances()
        {
            Dictionary<string, XElement> yard = Things("1.7/Defs/Things/Shipyard/PF_Shipyard.xml");
            var required = new Dictionary<string, string>
            {
                ["PF_Shipyard_Core"] = "Heavy",
                ["PF_Shipyard_Arm"] = "Medium",
                ["PF_Shipyard_Access"] = "Medium"
            };
            int steel = 0, components = 0;
            foreach (var pair in required)
            {
                Assert.True(yard.ContainsKey(pair.Key), "缺少船坞设施 Def：" + pair.Key);
                XElement def = yard[pair.Key];
                steel += (int?)def.Element("costList")!.Element("Steel") ?? 0;
                components += (int?)def.Element("costList")!.Element("ComponentIndustrial") ?? 0;
                Assert.Equal(pair.Value, ((string?)def.Element("terrainAffordanceNeeded"))?.Trim());
            }
            // 文档“第一批备料示例”：核心 + 机械臂 + 通道 = 360 钢材、14 工业零部件。
            Assert.Equal(360, steel);
            Assert.Equal(14, components);

            XElement deckDef = LoadPfl("NFexp/1.7/Defs/TerrainDefs/NFexp_StationDeck.xml").Root!.Elements("TerrainDef")
                .Single(e => (string?)e.Element("defName") == "DMSNF_StationDeck");
            var affordances = deckDef.Element("affordances")!.Elements("li").Select(e => e.Value.Trim()).ToHashSet();
            foreach (string need in required.Values) Assert.Contains(need, affordances);
            Assert.Contains("Walkable", affordances);
        }

        [Fact]
        public void FirstRefuelConfiguration_StationAndShipPartsShareChemicalPropellant_StationStartsEmpty()
        {
            Dictionary<string, XElement> parts = ShipParts("NFexp/1.7/Defs/ShipParts/NFexp_StationCore.xml");
            XElement core = Assert.Single(parts.Values, e => (string?)e.Element("defName") == "DMSNF_StationCore");
            string propellant = ((string?)core.Element("propellantDefName"))?.Trim() ?? "";
            Assert.Equal("PF_Propellant_Chemical", propellant);
            Assert.True((float?)core.Element("tankCapacityKg") > 0f);
            // 首站核心舱不凭空满罐：由 T6 补给艇先给站体实罐补兼容推进剂。
            Assert.Equal(0f, (float?)core.Element("tankInitialKg") ?? -1f);

            // 可选外部件里存在同工质（化学）的储罐与推进器，作为“由本站加注”的首个验证构型。
            Dictionary<string, XElement> realistic = ShipParts("1.7/Defs/ShipParts/ShipParts_Realistic.xml");
            bool chemicalTank = realistic.Values.Any(e =>
                ((string?)e.Element("propellantDefName"))?.Trim() == propellant && (float?)e.Element("tankCapacityKg") > 0f);
            bool chemicalThruster = realistic.Values.Any(e =>
                ((string?)e.Element("propellantDefName"))?.Trim() == propellant && (float?)e.Element("massFlowRate") > 0f);
            Assert.True(chemicalTank, "缺少与站体同工质（化学）的 ShipPartDef 储罐");
            Assert.True(chemicalThruster, "缺少与站体同工质（化学）的 ShipPartDef 推进器");

            // 首站模块仍为独立地图部署的 Station（T3 契约，T8 在此基础上造船坞/离坞）。
            XElement module = LoadPfl("NFexp/1.7/Defs/Ships/NFexp_StationModules.xml").Root!.Elements("CraftModuleDef").Single();
            Assert.Equal("DMSNF_CraftModule_Core_Station", ((string?)module.Element("defName"))?.Trim());
            Assert.Equal("independent_map", ((string?)module.Element("deploymentMethod"))?.Trim());
            Assert.Equal("Station", ((string?)module.Element("resultKind"))?.Trim());
        }
    }
}