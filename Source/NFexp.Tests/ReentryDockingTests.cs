using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using NFexp.Ground;
using PioneerFramework.Ships;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// R3 再入试验（A5）与 R5 对接试验（A6）的静态契约/几何测试（不启动游戏）：
    /// · 预设识别、ShipPartDef 关键参数（单件再入载具必须能入轨且可单件落地；对接模块/接口）；
    /// · 两枚 NF 对接试验箭记录（hullBounds 8×8×26 + +Z 接口）能被 PFL DockPlanner 合成机械对接候选。
    /// 真实入轨/离轨/再入/着陆与游戏内对接需实机验收（LaunchMissionService/ReentryFlightService/FollowUpMissions）。
    /// </summary>
    public sealed class ReentryDockingTests
    {
        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "global.json")) && Directory.Exists(Path.Combine(dir, "NFexp"))) return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            }
            throw new DirectoryNotFoundException("找不到仓库根");
        }

        [Fact]
        public void ReentryPreset_IsSingleVehicle_AndDefHasOrbitCapableStats()
        {
            var d = FirstFlightPreset.BuildReentry();
            Assert.True(FirstFlightPreset.MatchesReentry(d));
            Assert.Single(d.parts);
            Assert.Equal(FirstFlightPreset.PartReentryVehicle, d.parts[0].defName);
            Assert.Equal("thruster", d.parts[0].category);
            Assert.Equal("Reentry", FirstFlightPreset.MissionReentry);
            Assert.Equal(FirstFlightPreset.ReentryDesignId, FirstFlightPreset.DesignIdFor(FirstFlightPreset.MissionReentry));
            Assert.NotNull(FirstFlightPreset.DesignForMission(FirstFlightPreset.MissionReentry));

            string path = Path.Combine(RepoRoot(), "NFexp", "1.7", "Defs", "ShipParts", "NFexp_Reentry.xml");
            XDocument doc = XDocument.Load(path);
            XElement def = doc.Root!.Elements("ShipPartDef").Single(e => (string?)e.Element("defName") == "DMSNF_ReentryVehicle");
            Assert.Equal("thruster", (string?)def.Element("category"));
            Assert.Equal("3000", (string?)def.Element("exhaustVelocity"));
            Assert.Equal("400", (string?)def.Element("massFlowRate"));
            Assert.Equal("100000", (string?)def.Element("tankCapacityKg"));
            Assert.Equal("5800", (string?)def.Element("massKg"));
            var presets = def.Element("presets")!.Elements("li").Select(e => (string?)e.Element("typeId")).ToList();
            Assert.Contains("PropellantTankComponentData", presets);
            Assert.Contains("PayloadBayComponentData", presets);
            Assert.Contains("ControlCoreComponentData", presets);
            // 单件 => PFL 安全落地分支（IsMultiPartShip=false）。必须保持单件；多件套不能作为 A5 载具。
            Assert.Single(d.parts);
        }

        [Fact]
        public void ReentryVehicle_DeltaVAndTwr_MatchOrbitalLaunchBudget()
        {
            // ve 3000, mdot 400 => 1.2 MN；干重 5.8 t + 载荷 0.1 t + 满罐 100 t（=1000 单位，恰一满储罐）。
            // 比首飞（6.7t 干 + 100t 燃料 + 2×600kN）略高的 Δv 余量，供离轨+再入动力着陆（再入主要靠气动减速）。
            double ve = 3000.0, mdot = 400.0, thrust = ve * mdot;
            double dry = 5800.0 + 100.0, fuel = 100000.0;
            double twr = thrust / ((dry + fuel) * 8.0);
            double dv = ve * Math.Log((dry + fuel) / dry);
            Assert.True(twr > 1.15, $"TWR={twr:F2} 应 >1.15");
            Assert.True(dv > 8400.0, $"Δv={dv:F0} m/s 应 >8.4 km/s（首飞约 8.26 km/s；为离轨/着陆留余量）");
        }

        [Fact]
        public void ShuttlePreset_IsSingleShuttleVehicle_AndResearchMapping()
        {
            var d = FirstFlightPreset.BuildShuttle();
            Assert.True(FirstFlightPreset.MatchesShuttle(d));
            Assert.False(FirstFlightPreset.MatchesReentry(d));
            Assert.Single(d.parts);
            Assert.Equal(FirstFlightPreset.PartShuttleVehicle, d.parts[0].defName);
            Assert.Equal("Shuttle", FirstFlightPreset.MissionShuttle);
            Assert.Equal(FirstFlightPreset.ShuttleDesignId, FirstFlightPreset.DesignIdFor(FirstFlightPreset.MissionShuttle));
            Assert.NotNull(FirstFlightPreset.DesignForMission(FirstFlightPreset.MissionShuttle));
            string xml = File.ReadAllText(Path.Combine(RepoRoot(), "NFexp", "1.7", "Defs", "ShipParts", "NFexp_Reentry.xml"));
            Assert.Contains("DMSNF_ShuttleVehicle", xml);
            Assert.Equal(NFexp.Research.AerospaceConstants.ResearchOrbitalLaunch, AerospaceGroundService.RequiredResearch(d));
            Assert.Equal(NFexp.Research.AerospaceConstants.ResearchOrbitalLaunch, AerospaceGroundService.RequiredResearch(FirstFlightPreset.BuildReentry()));
            Assert.Equal(NFexp.Research.AerospaceConstants.ResearchSatellitePlatform, AerospaceGroundService.RequiredResearch(FirstFlightPreset.BuildDockingTester()));
            Assert.Equal(NFexp.Research.AerospaceConstants.ResearchSuborbitalSounding, AerospaceGroundService.RequiredResearch(FirstFlightPreset.BuildSounding()));
        }

        [Fact]
        public void SupplyTransferPlan_ConservesAndRespectsReserveAndCapacity()
        {
            // 供体 80 t / 100 t，受体 40 t / 100 t：供体保留 20% = 20 t → 可给 60 t；受体保留 5% 余量 → 可接 55 t；请求 70 t → 55 t。
            Assert.Equal(5000.0, DockingSupplyService.PlanTransferKg(80000, 100000, 40000, 100000, 5000), 6);
            Assert.Equal(55000.0, DockingSupplyService.PlanTransferKg(80000, 100000, 40000, 100000, 70000), 6);
            // 供体只剩 25 t（保留 20 t）→ 最多 5 t。
            Assert.Equal(5000.0, DockingSupplyService.PlanTransferKg(25000, 100000, 0, 100000, 20000), 6);
            // 供体 21 t → 只能给 1 t。
            Assert.Equal(1000.0, DockingSupplyService.PlanTransferKg(21000, 100000, 0, 100000, 5000), 6);
            // 受体已 97 t（保留 5 t 余量 → 只剩 -2 → 0）。
            Assert.Equal(0.0, DockingSupplyService.PlanTransferKg(80000, 100000, 97000, 100000, 5000), 6);
            // 非法输入/无容量 → 0（不静默给默认值）。
            Assert.Equal(0.0, DockingSupplyService.PlanTransferKg(80000, 0, 0, 100000, 5000), 6);
            Assert.Equal(0.0, DockingSupplyService.PlanTransferKg(80000, 100000, 0, 100000, 0), 6);
        }

        [Fact]
        public void DockingPreset_HasModule_AndMaplessRecordsFindMechanicalCandidate()
        {
            var d = FirstFlightPreset.BuildDockingTester();
            Assert.True(FirstFlightPreset.MatchesDockingTester(d));
            Assert.Contains(d.parts, p => p.defName == FirstFlightPreset.PartDockingModule);
            string xml = File.ReadAllText(Path.Combine(RepoRoot(), "NFexp", "1.7", "Defs", "ShipParts", "NFexp_Reentry.xml"));
            Assert.Contains("DMSNF_DockingModule", xml);

            // 与 AerospaceGroundService.EnsureCraftAndTanks 登记的参数一致：hullBounds(8,8,26)，+Z 接口 (0,0,13)。
            CraftRecord Make(int id)
            {
                var c = new CraftRecord { craftId = id, name = "NF dock " + id, kind = CraftKind.RocketStack, mapId = -1, hullBounds = new Vector3(8f, 8f, 26f) };
                Assert.NotNull(CraftDockingService.AddDockingInterface(c, "nf-dock",
                    new Vector3(0f, 0f, 13f), new Vector3(0f, 0f, 1f), new Vector3(0f, 1f, 0f),
                    width: 2f, height: 2f, channelMinLength: 0.5f, channelMaxLength: 8f,
                    supportsTraversable: false, supportsMechanical: true, sharePower: true, shareFuel: true, shareCargo: true));
                return c;
            }
            CraftRecord a = Make(21), b = Make(22);
            CraftDockingSearchResult search = CraftDockingService.Search(a, b, new DockRequest { mode = DockMode.Mechanical });
            Assert.True(search.success, search.message + " | " + search.designNote + " | " + string.Join(";", search.failures.Select(f => f.code + ":" + f.message)));
            Assert.NotNull(search.best);
            DockTransferCapabilities caps = CraftDockingService.GetTransferCapabilities(search.best);
            Assert.True((caps & DockTransferCapabilities.Fuel) != 0, caps.ToString());
            // 只声明机械接口：可通行模式不应给出候选（不静默降级）。
            CraftDockingSearchResult trav = CraftDockingService.Search(a, b, new DockRequest { mode = DockMode.Traversable });
            Assert.Empty(trav.search.candidates);
            Assert.True(trav.search.mechanicalAlternativeAvailable);
        }
    }
}
