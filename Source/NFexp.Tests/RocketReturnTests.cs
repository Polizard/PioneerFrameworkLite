using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using NFexp.Ground;
using NFexp.Launch;
using PioneerFramework;
using Verse;
using Xunit;

namespace NFexp.Tests;

public sealed class RocketReturnTests
{
    [Theory]
    [InlineData(600, 100, false)]
    [InlineData(800, 0, false)]
    [InlineData(0, -20, false)]
    [InlineData(1600, -5, true)]
    [InlineData(1601, -5, false)]
    [InlineData(3600, -200, true)]
    [InlineData(3601, -200, false)]
    [InlineData(15001, -3000, false)]
    public void NoticeIsForFinalDescentOnly(double altitude, double speed, bool expected)
        => Assert.Equal(expected, RocketReturn.Approaching(altitude, speed));

    [Fact]
    public void AnimationFollowsAltitudeAndCrewProgress()
    {
        float last = float.MaxValue;
        foreach (int altitude in new[] {15000, 1800, 500, 120, 50, 8})
        {
            float height = RocketReturn.ScreenHeight(altitude);
            Assert.InRange(height, 0f, last);
            Assert.True(height < last);
            last = height;
        }
        Assert.Equal(0f, ReturningRocket.Extraction(0.21f));
        Assert.InRange(ReturningRocket.Extraction(0.6f), 0.5f, 0.65f);
        Assert.Equal(1f, ReturningRocket.Extraction(0.95f));
    }

    [Fact]
    public void PendingRetroBurnCannotRelaunchRocketAfterFirstSafeContact()
    {
        var flight = new LaunchRecord { missionKind = FirstFlightPreset.MissionSounding };
        var group = new SpaceEntityGroup { pendingImpulse = DVector3.up };
        RocketReturn.AcceptTouchdown(flight, group);
        Assert.False(flight.safeReturn);
        Assert.Equal(1d, group.pendingImpulse.magnitude);
        group.landed = true;
        flight.homeTileId = 100;
        flight.contactTileId = 99;
        RocketReturn.AcceptTouchdown(flight, group);
        Assert.False(flight.safeReturn);
        Assert.Equal(1d, group.pendingImpulse.magnitude);
        flight.contactTileId = 100;
        RocketReturn.AcceptTouchdown(flight, group);
        Assert.True(flight.safeReturn);
        Assert.Equal(0d, group.pendingImpulse.magnitude);
        group.pendingImpulse = DVector3.up;
        RocketReturn.AcceptTouchdown(flight, group);
        Assert.Equal(1d, group.pendingImpulse.magnitude);
    }

    [Theory]
    [InlineData(FirstFlightPreset.MissionSounding, true)]
    [InlineData(FirstFlightPreset.MissionReentry, true)]
    [InlineData(FirstFlightPreset.MissionShuttle, true)]
    [InlineData(FirstFlightPreset.MissionOrbital, false)]
    public void ReturningFlightsReservePadEvenWithoutCargo(string mission, bool reserves)
    {
        var flight = new LaunchRecord { missionKind = mission };
        Assert.Equal(reserves, flight.ReservesReturnPad);
        flight.safeReturn = true;
        Assert.Equal(reserves, flight.ReservesReturnPad);
        flight.settled = true;
        Assert.False(flight.ReservesReturnPad);
    }

    [Fact]
    public void WorkRequiresSettledVehicleAndReloadDoesNotRestartTimer()
    {
        var previous = Current.Game;
        try
        {
            var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            var ticks = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager));
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            typeof(Game).GetField("tickManager", flags)!.SetValue(game, ticks);
            var clock = typeof(TickManager).GetField("ticksGameInt", flags)!;
            Current.Game = game;
            var body = new ReturningRocket();
            clock.SetValue(ticks, 500);
            body.Descend(130, true);
            Assert.True(body.Braking);
            Assert.False(body.Ready);
            body.Land(500, false);
            Assert.False(body.Braking);
            clock.SetValue(ticks, 500 + RocketReturn.SettleTicks - 1);
            Assert.False(body.Ready);
            body.Descend(500, true);
            body.Land(550, false);
            Assert.Equal(0f, body.height);
            Assert.Equal(500, body.touchdownTick);
            clock.SetValue(ticks, 500 + RocketReturn.SettleTicks);
            Assert.True(body.Ready);
        }
        finally
        {
            Current.Game = previous;
        }
    }

    [Fact]
    public void VehicleDoesNotBlockPadInteractionAndNoticeHasBothTranslations()
    {
        var root = AppContext.BaseDirectory;
        var def = XDocument.Load(Path.Combine(root, "Defs", "ThingDefs", "LaunchFacilities.xml"))
            .Root!.Elements("ThingDef").Single(x => (string?)x.Element("defName") == RocketReturn.RocketDef);
        Assert.Equal(typeof(ReturningRocket).FullName, def.Element("thingClass")!.Value);
        Assert.Equal("Standable", def.Element("passability")!.Value);
        Assert.Equal("false", def.Element("selectable")!.Value);
        Assert.Equal("Normal", def.Element("tickerType")!.Value);
        foreach (string lang in new[] {"ChineseSimplified", "English"})
        {
            var keys = XDocument.Load(Path.Combine(root, "Languages", lang, "Keyed", "NFexp_UI.xml"));
            Assert.False(string.IsNullOrWhiteSpace(keys.Root!.Elements("NFexp_UI_Approaching").Single().Value));
        }
    }
}
