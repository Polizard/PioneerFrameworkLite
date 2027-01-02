using System.Collections.Generic;
using PioneerFramework.Landing;
using Xunit;

namespace PioneerFramework.Tests;

public class LandingDestinationPolicyTests
{
    private static readonly LandingMapStatus[] AllPending =
    {
        LandingMapStatus.Pending, LandingMapStatus.Pending
    };

    [Fact]
    public void AllPendingAtAwaitingPlacementAllowsAbandon()
    {
        Assert.True(LandingDestinationPolicy.CanAbandon(LandingTransitStatus.AwaitingPlacement, AllPending));
    }

    [Theory]
    [InlineData(LandingMapStatus.Transferred)]
    [InlineData(LandingMapStatus.Cleaned)]
    public void AnyNonPendingSourceBlocksAbandon(LandingMapStatus status)
    {
        var sources = new[] { LandingMapStatus.Pending, status };
        Assert.False(LandingDestinationPolicy.CanAbandon(LandingTransitStatus.AwaitingPlacement, sources));
    }

    [Fact]
    public void EmptySourceListBlocksAbandon()
    {
        Assert.False(LandingDestinationPolicy.CanAbandon(LandingTransitStatus.AwaitingPlacement, new LandingMapStatus[0]));
    }

    [Theory]
    [InlineData(LandingTransitStatus.PreparingDestination)]
    [InlineData(LandingTransitStatus.Transferring)]
    [InlineData(LandingTransitStatus.Completing)]
    [InlineData(LandingTransitStatus.FailedRecoverable)]
    public void NonPlacementStatusBlocksAbandon(LandingTransitStatus status)
    {
        Assert.False(LandingDestinationPolicy.CanAbandon(status, AllPending));
    }

    [Fact]
    public void ExistingMapDoesNotRequireExpandedSearch()
    {
        Assert.False(LandingDestinationPolicy.RequiresExpandedSearch(true));
    }

    [Fact]
    public void MissingExistingMapRequiresExpandedSearch()
    {
        Assert.True(LandingDestinationPolicy.RequiresExpandedSearch(false));
    }
}
