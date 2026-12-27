using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    public sealed class CraftCapabilityCoreTests
    {
        [Fact]
        public void LegacyDefaultsKeepStationProtectionButDoNotMakeOrdinaryShipsKeepers()
        {
            CraftCapabilities station = CraftCapabilityRules.LegacyDefaults(CraftKind.Station, true);
            Assert.True((station & CraftCapabilities.PrimaryMapKeeper) != 0);
            Assert.True((station & CraftCapabilities.DockHost) != 0);
            Assert.True((station & CraftCapabilities.Expansion) != 0);

            CraftCapabilities ship = CraftCapabilityRules.LegacyDefaults(CraftKind.Ship, true);
            Assert.Equal(CraftCapabilities.None, ship);
            CraftCapabilities payload = CraftCapabilityRules.LegacyDefaults(CraftKind.Payload, false);
            Assert.Equal(CraftCapabilities.None, payload);
        }

        [Fact]
        public void ParseTagsAcceptsKnownNamesAndReportsUnknownWithoutGranting()
        {
            var notes = new List<string>();
            CraftCapabilities caps = CraftCapabilityRules.ParseTags(
                new[] { "Mobility, Construction", "DockHost; unknownFlag", "Crew", "" }, notes);
            Assert.True((caps & CraftCapabilities.Mobility) != 0);
            Assert.True((caps & CraftCapabilities.Construction) != 0);
            Assert.True((caps & CraftCapabilities.DockHost) != 0);
            Assert.True((caps & CraftCapabilities.Crew) != 0);
            Assert.Equal(CraftCapabilities.None, caps & CraftCapabilities.Shipyard);
            Assert.Contains(notes, n => n.Contains("unknownFlag"));
        }

        [Fact]
        public void CombineDeduplicatesGrantsAndExplainsSources()
        {
            var report = CraftCapabilityRules.Combine(new[]
            {
                new CraftCapabilityGrant(CraftCapabilitySource.Explicit, CraftCapabilities.PrimaryMapKeeper, "a"),
                new CraftCapabilityGrant(CraftCapabilitySource.Explicit, CraftCapabilities.PrimaryMapKeeper, "a"),
                new CraftCapabilityGrant(CraftCapabilitySource.InstalledPart, CraftCapabilities.Mobility, "thruster"),
                new CraftCapabilityGrant(CraftCapabilitySource.InstalledPart, CraftCapabilities.None, "ignored")
            });
            Assert.True(report.Has(CraftCapabilities.PrimaryMapKeeper));
            Assert.True(report.Has(CraftCapabilities.Mobility));
            Assert.Equal(2, report.grants.Count);
            Assert.False(report.legacyFallbackUsed);
            Assert.Equal(1, report.Explain(CraftCapabilities.PrimaryMapKeeper).Count);
            Assert.Contains("机动", report.Describe());
        }

        [Fact]
        public void MissingReportsEachUnsatisfiedCapabilityAndEmptyRequirementIsSatisfied()
        {
            CraftCapabilities have = CraftCapabilities.PrimaryMapKeeper;
            CraftCapabilities required = CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost | CraftCapabilities.Shipyard;
            Assert.Equal(CraftCapabilities.DockHost | CraftCapabilities.Shipyard, CraftCapabilityRules.Missing(have, required));
            Assert.Contains("停靠宿主", CraftCapabilityRules.DescribeMissing(have, required));
            Assert.Contains("船坞制造", CraftCapabilityRules.DescribeMissing(have, required));
            Assert.Equal("", CraftCapabilityRules.DescribeMissing(have, CraftCapabilities.None));
            Assert.Equal(2, CraftCapabilityRules.MissingFlags(have, required).Count);
        }
    }
}