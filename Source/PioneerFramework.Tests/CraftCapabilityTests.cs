using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>阶段二 §1 能力判定：显式/旧版回退/已装 Part/提供者，以及基于能力的停靠宿主与旧版保护。</summary>
    public sealed class CraftCapabilityTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftDockingLedger Ledger;

            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Ledger = new CraftDockingLedger(Game);
                Game.components = new List<GameComponent> { Registry, Ledger };
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class TestDefs : IDisposable
        {
            private readonly ShipPartDef[] previous = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();

            public TestDefs()
            {
                DefDatabase<ShipPartDef>.Add(new ShipPartDef
                {
                    defName = "CapTestPart", label = "能力测试件", category = "radiator",
                    capabilityTags = new List<string> { "Construction, DockHost", "UnknownTag" }, crewCapacity = 3f
                });
            }

            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previous);
            }
        }

        private sealed class TestProvider : ICraftCapabilityProvider
        {
            public CraftCapabilities grants;
            public bool throwError;
            public IEnumerable<CraftCapabilityGrant> GetGrants(CraftRecord craft)
            {
                if (throwError) throw new InvalidOperationException("provider boom");
                yield return new CraftCapabilityGrant(CraftCapabilitySource.Submodule, grants, "测试提供者");
            }
        }

        [Fact]
        public void NewStationGetsExplicitLegacyEquivalentCapabilities_AndOldSaveFallsBack()
        {
            using var world = new FakeGame();
            CraftRecord fresh = world.Registry.CreateCraft(null, CraftKind.Station, "新站", factionId: 0, isBaseCraft: true);
            Assert.NotEqual(CraftCapabilities.None, fresh.capabilities);
            CraftCapabilityReport report = CraftCapabilityService.Evaluate(fresh);
            Assert.True(report.Has(CraftCapabilities.PrimaryMapKeeper));
            Assert.True(report.Has(CraftCapabilities.DockHost));
            Assert.False(report.legacyFallbackUsed);

            CraftRecord oldSave = new CraftRecord { craftId = 99, kind = CraftKind.Station, mapId = 3 };
            CraftCapabilityReport oldReport = CraftCapabilityService.Evaluate(oldSave);
            Assert.True(oldReport.Has(CraftCapabilities.PrimaryMapKeeper));
            Assert.True(oldReport.Has(CraftCapabilities.DockHost));
            Assert.True(oldReport.legacyFallbackUsed);
            Assert.Contains(oldReport.grants, g => g.source == CraftCapabilitySource.Legacy);

            CraftRecord ordinaryShip = world.Registry.CreateCraft(null, CraftKind.Ship, "普通船", factionId: 0, isBaseCraft: true);
            Assert.False(CraftCapabilityService.Has(ordinaryShip, CraftCapabilities.PrimaryMapKeeper));
            Assert.False(CraftCapabilityService.Has(ordinaryShip, CraftCapabilities.DockHost));
        }

        [Fact]
        public void ExplicitCapabilitiesOverrideLegacyAndTagsAddWithoutFabricatingKindAbility()
        {
            using var world = new FakeGame();
            CraftRecord station = world.Registry.CreateCraft(null, CraftKind.Station, "改造站", factionId: 0);
            CraftCapabilityService.SetCapabilities(station, CraftCapabilities.Mobility);
            station.capabilityTags.Add("Communication");
            CraftCapabilityReport report = CraftCapabilityService.Evaluate(station);
            Assert.True(report.Has(CraftCapabilities.Mobility));
            Assert.True(report.Has(CraftCapabilities.Communication));
            Assert.False(report.Has(CraftCapabilities.PrimaryMapKeeper)); // 显式集合覆盖旧版回退
            Assert.False(report.Has(CraftCapabilities.DockHost));
            Assert.Contains("显式", string.Join("|", report.Explain(CraftCapabilities.Mobility)));

            CraftRecord ship = world.Registry.CreateCraft(null, CraftKind.Ship, "民船", factionId: 0);
            CraftCapabilityService.Grant(ship, CraftCapabilities.Construction | CraftCapabilities.DockHost);
            Assert.True(CraftCapabilityService.Has(ship, CraftCapabilities.Construction));
            CraftCapabilityService.Revoke(ship, CraftCapabilities.DockHost);
            Assert.False(CraftCapabilityService.Has(ship, CraftCapabilities.DockHost));
            Assert.True(CraftCapabilityService.Has(ship, CraftCapabilities.Construction));
        }

        [Fact]
        public void InstalledPartGrantsActualCapabilities_MissingDefDoesNot()
        {
            using var defs = new TestDefs();
            using var world = new FakeGame();
            CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.Ship, "设备船", factionId: 0);
            craft.InstallPart(new PartPlacement { instanceId = "p1", defName = "CapTestPart" });
            craft.InstallPart(new PartPlacement { instanceId = "p2", defName = "MissingCapDef" });
            craft.InstallPart(new PartPlacement { instanceId = "p3", defName = "CapTestPart", cancelled = true });
            CraftCapabilityReport report = CraftCapabilityService.Evaluate(craft);
            Assert.True(report.Has(CraftCapabilities.Construction));
            Assert.True(report.Has(CraftCapabilities.DockHost));
            Assert.True(report.Has(CraftCapabilities.Crew));
            Assert.False(report.Has(CraftCapabilities.Mobility)); // 测试件是 radiator，不因船种/标签猜测机动
            Assert.Contains(report.grants, g => g.source == CraftCapabilitySource.InstalledPart && g.detail.Contains("CapTestPart"));
            Assert.Contains(report.notes, n => n.Contains("MissingCapDef"));
            Assert.Contains(report.notes, n => n.Contains("UnknownTag"));
        }

        [Fact]
        public void SubmoduleProvidersMergeAndFaultIsIsolated()
        {
            using var world = new FakeGame();
            CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.Ship, "扩展船", factionId: 0);
            var provider = new TestProvider { grants = CraftCapabilities.OrbitalEngineering | CraftCapabilities.Shipyard };
            CraftCapabilityService.RegisterProvider(provider);
            try
            {
                CraftCapabilityReport ok = CraftCapabilityService.Evaluate(craft);
                Assert.True(ok.Has(CraftCapabilities.OrbitalEngineering));
                Assert.True(ok.Has(CraftCapabilities.Shipyard));
                Assert.Contains(ok.grants, g => g.source == CraftCapabilitySource.Submodule);
                Assert.Contains("船坞制造", CraftCapabilityService.DescribeRequirement(craft, CraftCapabilities.Shipyard));

                provider.throwError = true;
                CraftCapabilityReport faulted = CraftCapabilityService.Evaluate(craft);
                Assert.False(faulted.Has(CraftCapabilities.Shipyard)); // 故障提供者不授予能力
                Assert.Contains(faulted.notes, n => n.Contains("provider boom"));
            }
            finally
            {
                CraftCapabilityService.ClearProviders();
            }
            Assert.Empty(CraftCapabilityService.Providers);
        }

        private static CraftPartInterfaceDef MechPort(string id, float x, float z, float nx, float nz)
            => new()
            {
                id = id, kind = CraftMountKind.Docking, x = x, y = 0, z = z,
                normalX = nx, normalY = 0, normalZ = nz, upX = 0, upY = 0, upZ = 1,
                width = 2f, height = 2f, channelMinLength = 1f, channelMaxLength = 2f,
                supportsTraversable = false, supportsMechanical = true,
                sharePower = true, shareFuel = false, shareCargo = true
            };

        private static CraftRecord MakeKeeper(FakeGame world, bool legacy) => new()
        {
            craftId = 100, name = "主船", kind = CraftKind.Station, factionId = 0, isBaseCraft = true,
            capabilities = legacy ? CraftCapabilities.None : CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost,
            hullBounds = new Vector3(6, 4, 6),
            dockingInterfaces = { MechPort("port-a", 3, -1, 1, 0), MechPort("port-b", 3, 1, 1, 0) }
        };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DockHostCapabilityReplacesKindForMultipleVisitors(bool legacyRecord)
        {
            using var world = new FakeGame();
            CraftRecord host = MakeKeeper(world, legacyRecord);
            CraftRecord host2 = world.Registry.CreateCraft(null, CraftKind.Station, "主船", factionId: 0, isBaseCraft: true);
            host2.capabilities = host.capabilities;
            host2.hullBounds = host.hullBounds;
            host2.dockingInterfaces.AddRange(host.dockingInterfaces);
            CraftRecord v1 = world.Registry.CreateCraft(null, CraftKind.Ship, "来船1", factionId: 0);
            CraftRecord v2 = world.Registry.CreateCraft(null, CraftKind.Ship, "来船2", factionId: 0);
            foreach (CraftRecord v in new[] { v1, v2 })
            {
                v.hullBounds = new Vector3(4, 4, 4);
                v.dockingInterfaces.Add(MechPort("port", -2, 0, -1, 0));
            }
            var request = new DockRequest { mode = DockMode.Mechanical, gapStep = 0.25f, maxGapSteps = 8f, maxApproachDistance = 8f };
            CraftDockResult first = CraftDockingService.Dock(host2.craftId, v1.craftId, request);
            Assert.True(first.success, first.message);
            CraftDockResult second = CraftDockingService.Dock(host2.craftId, v2.craftId, request);
            Assert.True(second.success, second.message);
            Assert.Equal(2, world.Ledger.Relations.Count);
            if (legacyRecord)
            {
                Assert.Equal(CraftCapabilities.None, host2.capabilities);
                Assert.True(CraftCapabilityService.Evaluate(host2).legacyFallbackUsed);
            }
            else
            {
                Assert.Equal(CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost, host2.capabilities);
            }
        }

        [Fact]
        public void ShipWithoutDockHostCannotAcceptSecondVisitor_EvenIfPrimaryKeeper()
        {
            using var world = new FakeGame();
            CraftRecord host = world.Registry.CreateCraft(null, CraftKind.Ship, "主船", factionId: 0, isBaseCraft: true);
            host.capabilities = CraftCapabilities.PrimaryMapKeeper;
            host.hullBounds = new Vector3(6, 4, 6);
            host.dockingInterfaces.Add(MechPort("port-a", 3, -1, 1, 0));
            host.dockingInterfaces.Add(MechPort("port-b", 3, 1, 1, 0));
            var request = new DockRequest { mode = DockMode.Mechanical, gapStep = 0.25f, maxGapSteps = 8f, maxApproachDistance = 8f };
            for (int i = 1; i <= 2; i++)
            {
                CraftRecord v = world.Registry.CreateCraft(null, CraftKind.Ship, "来船" + i, factionId: 0);
                v.hullBounds = new Vector3(4, 4, 4);
                v.dockingInterfaces.Add(MechPort("port", -2, 0, -1, 0));
                CraftDockResult r = CraftDockingService.Dock(host.craftId, v.craftId, request);
                if (i == 1) Assert.True(r.success, r.message);
                else
                {
                    Assert.False(r.success);
                    Assert.Contains("已有对接关系", r.message);
                }
            }
        }
    }
}
