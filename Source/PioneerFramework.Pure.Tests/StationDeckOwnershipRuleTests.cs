using System.Collections.Generic;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.ShipCoreTests
{
    /// <summary>
    /// T7 失败回归（纯核）：归属规则对"既有甲板/待完工订单/船坞设施"的边界。
    /// 已有归属不因扩区、接触、暂停、连通或后续订单改写；陈旧待建记录只清记录不改归属。
    /// </summary>
    public sealed class StationDeckOwnershipRuleTests
    {
        [Theory]
        [InlineData(OwnershipTarget.Station)]
        [InlineData(OwnershipTarget.Craft)]
        public void ExistingDeckOwnershipIsNeverRewrittenByPendingShipOrder(OwnershipTarget current)
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.TerrainChanged, isSpaceMap = true,
                isDeck = true, wasDeck = true, current = current,
                pendingShipOrder = true, shipyardStarted = true, inShipyardBuildRegion = true
            });
            Assert.Equal(current, d.target);
            Assert.False(d.changed);
            Assert.True(d.clearPending);
        }

        [Fact]
        public void PendingOrderOnShipyardFacilityOrAccessCellNeverBecomesShipDeck()
        {
            foreach (OwnershipSituation situation in new[]
                     {
                         OwnershipSituation.BlueprintPlaced, OwnershipSituation.TerrainChanged
                     })
            {
                OwnershipDecision access = CraftOwnershipRules.Decide(new OwnershipQuery
                {
                    situation = situation, isSpaceMap = true, isDeck = true,
                    blueprintTargetsDeck = true, current = OwnershipTarget.None,
                    pendingShipOrder = true, shipyardStarted = true, inShipyardBuildRegion = true,
                    isShipyardAccessCell = true
                });
                Assert.Equal(OwnershipTarget.Station, access.target);
                Assert.True(access.changed);

                OwnershipDecision facility = CraftOwnershipRules.Decide(new OwnershipQuery
                {
                    situation = situation, isSpaceMap = true, isDeck = true,
                    blueprintTargetsDeck = true, current = OwnershipTarget.None,
                    pendingShipOrder = true, shipyardStarted = true, inShipyardBuildRegion = true,
                    isShipyardFacilityCell = true
                });
                Assert.Equal(OwnershipTarget.Station, facility.target);
                Assert.True(facility.changed);
            }
        }

        [Fact]
        public void NewStationDeckBlueprintOutsideActiveOrderIsNotReservedForShip()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.BlueprintPlaced, isSpaceMap = true,
                isDeck = true, blueprintTargetsDeck = true, current = OwnershipTarget.None,
                pendingShipOrder = false, shipyardStarted = false, inShipyardBuildRegion = false
            });
            Assert.Equal(OwnershipTarget.None, d.target);
            Assert.False(d.changed);
            Assert.False(d.clearPending);
        }

        [Fact]
        public void CancellingFrameClearsPendingWithoutTouchingOwnership()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.FrameCancelled, isSpaceMap = true,
                isDeck = true, current = OwnershipTarget.Craft, pendingShipOrder = true
            });
            Assert.Equal(OwnershipTarget.Craft, d.target);
            Assert.False(d.changed);
            Assert.True(d.clearPending);
        }

        [Fact]
        public void DeconstructingStationDeckClearsCell_ButRepairKeepsIt()
        {
            OwnershipDecision removed = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.TerrainChanged, isSpaceMap = true,
                isDeck = false, wasDeck = true, current = OwnershipTarget.Station
            });
            Assert.Equal(OwnershipTarget.None, removed.target);
            Assert.True(removed.changed);

            OwnershipDecision repaired = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.TerrainChanged, isSpaceMap = true,
                isDeck = true, wasDeck = true, current = OwnershipTarget.Station
            });
            Assert.Equal(OwnershipTarget.Station, repaired.target);
            Assert.False(repaired.changed);
        }
    }
}
