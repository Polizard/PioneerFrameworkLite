using NFexp.Ground;
using NFexp.Launch;
using PioneerFramework;
using Xunit;

namespace NFexp.Tests;

public sealed class ReentryCrashTests
{
    [Theory]
    [InlineData(FirstFlightPreset.MissionReentry, 3, 5116.7)]
    [InlineData(FirstFlightPreset.MissionShuttle, 4, 5067.6)]
    public void ImpactSurvivesRemovalOfThePhysicsGroup(string mission, int groupId, double speed)
    {
        var record = new LaunchRecord { groupId = groupId, targetBodyId = 2, missionKind = mission };
        var impact = new GroupLandingEvent
        {
            groupId = groupId, bodyId = 2, outcome = GroupLandingOutcome.Crashed,
            groundSpeedMps = speed, reason = "impact-speed"
        };
        Assert.True(ReentryFlightService.TryRecordCrash(record, impact));
        Assert.Equal(speed, record.crashSpeedMps);
        Assert.True(record.LandedTooFast);
        Assert.False(record.safeReturn);
        Assert.False(record.settled);
        Assert.Equal(0, record.dataGain);
        impact.groundSpeedMps = 50;
        Assert.False(ReentryFlightService.TryRecordCrash(record, impact));
        Assert.Equal(speed, record.crashSpeedMps);
    }

    [Fact]
    public void UnrelatedOrFinishedFlightsIgnoreCollisionEvents()
    {
        var record = new LaunchRecord { groupId = 7, targetBodyId = 1, missionKind = FirstFlightPreset.MissionReentry };
        var impact = new GroupLandingEvent
        {
            groupId = 6, bodyId = 1, outcome = GroupLandingOutcome.Crashed, groundSpeedMps = 5000
        };
        Assert.False(ReentryFlightService.TryRecordCrash(record, impact));
        impact.groupId = 7;
        impact.bodyId = 3;
        Assert.False(ReentryFlightService.TryRecordCrash(record, impact));
        impact.bodyId = 1;
        impact.outcome = GroupLandingOutcome.SafelyLanded;
        Assert.False(ReentryFlightService.TryRecordCrash(record, impact));
        impact.outcome = GroupLandingOutcome.Crashed;
        record.safeReturn = true;
        Assert.False(ReentryFlightService.TryRecordCrash(record, impact));
        record.safeReturn = false;
        record.settled = true;
        Assert.False(ReentryFlightService.TryRecordCrash(record, impact));
        record.settled = false;
        record.missionKind = FirstFlightPreset.MissionOrbital;
        Assert.False(ReentryFlightService.TryRecordCrash(record, impact));
        Assert.False(record.LandedTooFast);
        Assert.Equal(-1d, record.crashSpeedMps);
    }
}
