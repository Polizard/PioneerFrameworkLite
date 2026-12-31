using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NFexp.Launch;
using PioneerFramework;
using PioneerFramework.Launch;
using Verse;
using Xunit;

namespace NFexp.Tests;

public sealed class FlightSpeedTests
{
    [Fact]
    public void SoundingFlightLeavesPlayerSpeedAloneThroughLandingAndRecovery()
    {
        var previous = Current.Game;
        try
        {
            var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            var ticks = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager));
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            typeof(Game).GetField("tickManager", flags)!.SetValue(game, ticks);
            var speed = typeof(TickManager).GetField("curTimeSpeed", flags)!;
            var clock = new TimeScaleManager(game);
            var service = new SoundingFlightService(game);
            game.components = new List<GameComponent> { clock, service };
            Current.Game = game;

            // 气动精度使用 Combat 物理档。省去地图和地勤，单独检查服务对玩家时钟的影响。
            clock.SetCombatMode();
            var flight = new SoundingFlightState { launchId = 1 };
            var flights = Assert.IsType<List<SoundingFlightState>>(service.Flights);
            flights.Add(flight);
            void Check(TimeSpeed selected)
            {
                // 无世界的宿主无法通过原版的玩家输入检查，直接设置所选档位。
                speed.SetValue(ticks, selected);
                service.GameComponentTick();
                service.GameComponentTick();
                Assert.Equal(selected, ticks.CurTimeSpeed);
                Assert.Equal(1f / 60f, clock.PhysicsSpeedMultiplier);
                Assert.Equal(1.0 / 30.0, LaunchService.GuidanceStepSeconds, 7);
            }

            Check(TimeSpeed.Superfast);
            flight.phase = 1;
            Check(TimeSpeed.Fast);
            Check(TimeSpeed.Paused);
            flight.phase = 2;
            Check(TimeSpeed.Ultrafast);
            Check(TimeSpeed.Normal);
            flight.phase = 3;
            service.GameComponentTick();
            Assert.Equal(TimeSpeed.Normal, ticks.CurTimeSpeed);
            Check(TimeSpeed.Superfast);
            flights.Clear();
            Check(TimeSpeed.Fast);
        }
        finally
        {
            Current.Game = previous;
        }
    }
}
