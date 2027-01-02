using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using NFexp.Ground;
using PioneerFramework;
using PioneerFramework.Components;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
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

    /// <summary>
    /// T5 回归：NFexp 侧通用对接口内容、按关系/按单船罐补给（同组不抽错油）、补给去重键、
    /// 来船有无图决定机械/可通行模式（封存图不降级）。不启动游戏；真实地图/交会物理另列 UNCHECKED。
    /// </summary>
    public sealed class UniversalDockingT5Tests
    {
        private sealed class TankWorld : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly SpaceGameComp Space;

            public TankWorld()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.components = new List<GameComponent>();
                Current.Game = Game;
                Registry = new CraftRegistry(Game);
                Game.components.Add(Registry);
                Space = new SpaceGameComp(Game);
                Game.components.Add(Space);
            }

            public void Dispose() => Current.Game = previous;

            public (CraftRecord craft, SpaceEntity entity) CraftInGroup(string name, int groupId, int entityId, double fuelKg, double capacityKg)
            {
                CraftRecord craft = Registry.CreateCraft(null, CraftKind.Ship, name, factionId: 0);
                var group = Space.GetGroupById(groupId);
                if (group == null)
                {
                    group = new SpaceEntityGroup(groupId, 0)
                    {
                        IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 0,
                        CurrentOrbit = new OrbitState
                        {
                            positionSystem = (SystemVec3)new DVector3(7_000_000, 0, 0),
                            velocitySystem = (SystemVec3)new DVector3(0, 0, 7500), rotation = DQuaternion.identity
                        }
                    };
                    Space.RegisterGroup(group);
                }
                var part = new SpacePart
                {
                    partId = entityId, defName = "test-tank", positionShip = DVector3.zero,
                    boundsSizeShip = new DVector3(1, 1, 1)
                };
                part.AddComponent(new PropellantTankComponentData
                {
                    propellantDefName = "PF_Propellant_Chemical", capacityKg = capacityKg, massKg = fuelKg
                });
                var entity = new SpaceEntity(entityId, 0)
                {
                    GroupId = groupId, HasMap = false, IsMovable = true, IsAffectedByGravity = true,
                    CanInteract = false, IsSelectable = true
                };
                entity.SetParts(new List<SpacePart> { part });
                Space.RegisterEntity(entity);
                group.AddEntity(entityId);
                craft.entityId = entityId;
                craft.groupId = groupId;
                return (craft, entity);
            }

            public static double TankFuel(SpaceEntity entity)
                => entity.Parts.Single().GetComponent<PropellantTankComponentData>()!.massKg;
        }

        private static CraftDockRelation Relation(string relationId, int host, int visitor, string hostPort, string visitorPort,
            DockMode mode = DockMode.Mechanical)
            => new()
            {
                relationId = relationId, operationId = "dock-mech:" + host + ">" + visitor,
                hostCraftId = host, visitorCraftId = visitor, hostPortId = hostPort, visitorPortId = visitorPort,
                mode = mode, mapMode = mode == DockMode.Mechanical ? DockingMapMode.SeparateMaps : DockingMapMode.ReuseExistingMap
            };

        [Fact]
        public void SupplyPerCraftTanks_NeverDrainsThirdShipInSameGroup()
        {
            using var w = new TankWorld();
            // A 与 C 同组（C 是“第三艘”）；B 在另一组。三艘各有自己的罐实例。
            (CraftRecord a, SpaceEntity ea) = w.CraftInGroup("A货船", 700, 7001, 80_000, 100_000);
            (CraftRecord c, SpaceEntity ec) = w.CraftInGroup("C同组第三艘", 700, 7002, 90_000, 100_000);
            (CraftRecord b, SpaceEntity eb) = w.CraftInGroup("B接收船", 701, 7011, 0, 100_000);

            DockingSupplyService.TankTotalsForCraft(w.Space, a, out double fuelA, out double capA);
            Assert.Equal(80_000, fuelA, 6);
            Assert.Equal(100_000, capA, 6);
            // 兼容整组读数仍把同组 C 算进去，但正式补给绝不用它来取油。
            DockingSupplyService.TankTotals(w.Space, 700, out double groupFuel, out double groupCap);
            Assert.Equal(170_000, groupFuel, 6);
            Assert.Equal(200_000, groupCap, 6);

            double moved = DockingSupplyService.TransferFuelBetweenCrafts(w.Space, a, b, 5_000);
            Assert.Equal(5_000, moved, 6);
            Assert.Equal(75_000, TankWorld.TankFuel(ea), 6);
            Assert.Equal(5_000, TankWorld.TankFuel(eb), 6);
            Assert.Equal(90_000, TankWorld.TankFuel(ec), 6); // 同组第三艘的油一格未动
            Assert.Equal(80_000 + 90_000 + 0, TankWorld.TankFuel(ea) + TankWorld.TankFuel(ec) + TankWorld.TankFuel(eb), 6);

            // 关系/端口校验：两口都允许燃料共享才算这条关系可补给；关掉任一端共享即拒绝。
            CraftDockingService.AddDockingInterface(a, "port-a", Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, shareFuel: true);
            CraftDockingService.AddDockingInterface(b, "port", Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, shareFuel: true);
            CraftDockRelation rel = Relation("rel:test:supply", a.craftId, b.craftId, "port-a", "port");
            Assert.True(DockingSupplyService.RelationSharesFuel(a, b, rel));
            b.dockingInterfaces[0].shareFuel = false;
            Assert.False(DockingSupplyService.RelationSharesFuel(a, b, rel));
        }

        [Fact]
        public void SupplyDedupe_KeepsLegacyKey_AndFormalTaskCanSettleAgainWithNewOperation()
        {
            CraftDockRelation legacy = Relation("rel:legacy", 3, 7, "nf-dock", "nf-dock");
            Assert.True(DockingSupplyService.IsLegacyExperimentRelation(legacy));
            Assert.Equal("dockpair:3:7", DockingSupplyService.SupplyDedupeSource(legacy, 3, 7, ""));
            Assert.Equal("supply", DockingSupplyService.SupplyOccurrence(legacy, ""));

            CraftDockRelation formal = Relation("rel:formal", 1, 2, "port-a", "port", DockMode.Mechanical);
            Assert.False(DockingSupplyService.IsLegacyExperimentRelation(formal));
            string source1 = DockingSupplyService.SupplyDedupeSource(formal, 1, 2, "supply-op-1");
            string source1Again = DockingSupplyService.SupplyDedupeSource(formal, 1, 2, "supply-op-1");
            string source2 = DockingSupplyService.SupplyDedupeSource(formal, 1, 2, "supply-op-2");
            Assert.Equal(source1, source1Again); // 同一补给操作重放同键（只结算一次）
            Assert.NotEqual(source1, source2);   // 下一次新补给任务可再转（不同键）
            Assert.Equal("supply:supply-op-1", DockingSupplyService.SupplyOccurrence(formal, "supply-op-1"));
            Assert.Equal("supply:supply-op-2", DockingSupplyService.SupplyOccurrence(formal, "supply-op-2"));
            Assert.StartsWith("docksupply:rel:formal:", source1);
            Assert.NotEqual("dockpair:1:2", source1); // 正式补给不占用旧试验去重键
        }

        [Fact]
        public void UniversalDockingPortDef_IsBuildableDeconstructible_AndHasStablePortComp()
        {
            string path = Path.Combine(RepoRoot(), "NFexp", "1.7", "Defs", "Ships", "NFexp_StationModules.xml");
            XDocument doc = XDocument.Load(path);
            XElement def = doc.Root!.Elements("ThingDef").Single(e => (string?)e.Element("defName") == "DMSNF_UniversalDockingPort");
            Assert.NotNull(def.Element("costList"));
            Assert.NotEmpty(def.Element("costList")!.Elements());
            Assert.NotEmpty(def.Element("researchPrerequisites")!.Elements());
            Assert.False(string.IsNullOrEmpty((string?)def.Element("designationCategory")));
            Assert.NotEqual("false", (string?)def.Element("building")?.Element("deconstructible"));
            XElement? comp = def.Element("comps")?.Elements("li")
                .FirstOrDefault(e => (string?)e.Attribute("Class") == "PioneerFramework.Ships.CompProperties_DockingPort");
            Assert.NotNull(comp);
            Assert.Equal("true", (string?)comp!.Element("supportsTraversable"));
            Assert.Equal("true", (string?)comp.Element("supportsMechanical"));
            Assert.Equal("true", (string?)comp.Element("shareFuel"));
            // 稳定端口 Comp 与 T5 公共查询在交付 DLL 上确实可见。
            Assert.NotNull(typeof(CraftDockingService).Assembly.GetType("PioneerFramework.Ships.CompDockingPort"));
            Assert.NotNull(typeof(CraftDockingService).Assembly.GetType("PioneerFramework.Ships.CompProperties_DockingPort"));
            Assert.Contains(typeof(CraftDockingService).GetMethods(), m => m.Name == "GetPortStates");
            Assert.Contains(typeof(CraftDockingService).GetMethods(), m => m.Name == "TryReservePorts");
            Assert.Contains(typeof(CraftDockingService).GetMethods(), m => m.Name == "UndockRelation");
            Assert.Contains(typeof(CraftDockingService).GetMethods(), m => m.Name == "DockAuto");
            Assert.Contains(typeof(CraftDockingService).GetMethods(), m => m.Name == "TryGetRelationAtPort");
            Assert.True((int)DockTransferCapabilities.Boarding == 16);
        }

        [Fact]
        public void DockingModeFollowsVisitorMapPresence_SealedMapStaysTraversable()
        {
            var mapless = new CraftRecord { craftId = 1, mapId = -1 };
            Assert.False(CraftDockingService.VisitorHasMap(mapless));
            Assert.Equal(DockMode.Mechanical, CraftDockingService.DockingModeForVisitor(mapless));
            var withMap = new CraftRecord { craftId = 2, mapId = 77 };
            Assert.True(CraftDockingService.VisitorHasMap(withMap));
            Assert.Equal(DockMode.Traversable, CraftDockingService.DockingModeForVisitor(withMap)); // 有图（含封存/未加载）→ 可通行，绝不自动改机械
        }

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
    }
}
