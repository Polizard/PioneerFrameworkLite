using System;
using NFexp.Ground;
using NFexp.Launch;
using PioneerFramework;
using Xunit;
using Xunit.Abstractions;

namespace NFexp.Tests;

public sealed class HomeReturnTests(ITestOutputHelper output)
{
    const double Radius = 5000000, Mu = 2e14, Rate = Math.Tau / 60000;
    static ReturnPlanner Planner(DVector3 home, double mass = 7920) =>
        new(Radius, Mu, LandingGuidanceTests.ReadPressureProfile().BuildProfile(), -DVector3.up * Rate,
            home, 40, mass, 3000);

    [Fact]
    public void OriginalTrajectoryMissesHomeAndNewWindowPredictsTheMapCenter()
    {
        var p = new DVector3(-4062653.699264, -3536618.767430, 1106115.996915);
        var v = new DVector3(350.437866, -2160.224658, -5619.829560);
        var plan = Planner(new DVector3(2625270.983280, 3681258.187947, 2134546.888223));
        var old = plan.ForecastWindow(p,v,0,0,220,out _);
        Assert.True((old - plan.Home).magnitude * Radius > 8500000);
        CheckWindow(plan, p, v, 700);
        Assert.False(plan.TryWindow(p,v,220,185,out _));
    }

    void CheckWindow(ReturnPlanner plan, DVector3 p, DVector3 v, double budget)
    {
        Assert.True(plan.TryWindow(p, v, 220, budget, out var window));
        var impact = plan.ForecastWindow(p, v, window.Wait, window.Bank, 220, out var cost);
        double error = (impact - plan.Home).magnitude * Radius;
        output.WriteLine($"wait={window.Wait:F1} dv={cost:F1} miss={error:F1}");
        Assert.InRange(error, 0, 300);
        Assert.InRange(cost, 219.99, budget);
        Assert.True(window.Wait >= 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(-32)]
    [InlineData(47)]
    [InlineData(60)]
    [InlineData(-77)]
    [InlineData(89)]
    public void WindowAccountsForPlanetRotationInBothHemispheres(double latitude)
    {
        double lat = latitude * Math.PI / 180;
        var start = new DVector3(Math.Cos(lat), Math.Sin(lat), 0);
        var east = DVector3.forward;
        double r = Radius + 500000;
        var p = (start * Math.Cos(2.64) + east * Math.Sin(2.64)) * r;
        var v = (east * Math.Cos(2.64) - start * Math.Sin(2.64)) * Math.Sqrt(Mu / r);
        CheckWindow(Planner(SurfaceFrame.FixedToEci(start,Rate,2500)), p, v, 690);
    }

    [Fact]
    public void PoweredCorrectionRespectsBudgetAndReducesMissFromActualCoast()
    {
        var p = new DVector3(-3996039.201276, -3739462.642601, 503475.869291);
        var v = new DVector3(871.720212, -1599.185187, -5521.547638);
        var initial = Planner(DVector3.up, 7340);
        var predicted = initial.Predict(p, v, initial.Mass);
        var shifted = ReturnPlanner.Turn(predicted, DVector3.up, 0.014);
        var plan = Planner(shifted, 7340);
        var coast = plan.Trim(p, v, 0, out var originalMiss);
        Assert.Equal(0, coast.magnitude);
        Assert.True(originalMiss > 40000);
        var correction = plan.Trim(p, v, 15, out _);
        Assert.InRange(correction.magnitude, 0.001, 15.00000001);
        double miss = (plan.Predict(p, v + correction, plan.Mass) - plan.Home).magnitude * Radius;
        Assert.True(miss < originalMiss);
    }

    [Fact]
    public void OnlyTheRecordedGroupCanConfirmItsOwnTouchdown()
    {
        var flight = new LaunchRecord { groupId = 7, homeTileId = 321, contactTileId = 321, safeReturn = true };
        var other = new SpaceEntityGroup { GroupId = 8, landed = true, pendingImpulse = DVector3.up };
        Assert.False(RocketReturn.CheckContact(flight, other));
        Assert.Equal(1d, other.pendingImpulse.magnitude);
        var own = new SpaceEntityGroup { GroupId = 7 };
        Assert.False(RocketReturn.CheckContact(flight, own));
        own.landed = true;
        Assert.True(RocketReturn.CheckContact(flight, own));
        flight.settled = true;
        Assert.False(RocketReturn.CheckContact(flight, own));
    }

    [Fact]
    public void SafeContactAloneDoesNotReleaseCargo()
    {
        var flight = new LaunchRecord { safeReturn = true };
        Assert.False(flight.HomeConfirmed);
        flight.homeTileId = 114977;
        flight.contactTileId = 13032;
        Assert.False(flight.HomeConfirmed);
        flight.contactTileId = flight.homeTileId;
        Assert.True(flight.HomeConfirmed);
        flight.missedHome = true;
        Assert.False(flight.HomeConfirmed);
        flight.missedHome = false;
        flight.safeReturn = false;
        Assert.False(flight.HomeConfirmed);
    }
}
