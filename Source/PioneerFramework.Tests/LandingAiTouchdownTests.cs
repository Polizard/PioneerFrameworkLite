using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

/// <summary>
/// P0-3（D4）AI 分支：AI 有图组触地 ⇒ 销毁 Group（不走安全着陆 / 不进等待访问任务）。
/// 这里只钉「分派 + DestroyGroup 注销 + 收尸事件」；残骸（P1-1）与船上地图处置需要
/// CelestialBodyManager / 真 Map，headless 夹具搭不起来，见报告。
/// </summary>
public sealed class LandingAiTouchdownTests
{
    private static Faction player;
    private static bool SupplyPlayer(ref Faction __result) { __result = player; return false; }

    [Fact]
    public void AiMappedGroupTouchingDownIsDestroyedInsteadOfLanding()
    {
        Game previous = Current.Game;
        var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
        AccessTools.Field(typeof(Game), "tickManager").SetValue(game, RuntimeHelpers.GetUninitializedObject(typeof(TickManager)));
        AccessTools.Field(typeof(Game), "maps").SetValue(game, new List<Map>());
        var space = new SpaceGameComp(game);
        game.components = new List<GameComponent> { space };
        var entity = new SpaceEntity(11) { MapId = 42, HasMap = true, GroupId = 7 };
        var group = new SpaceEntityGroup(7)
        {
            IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 1, FactionId = 5
        };
        group.GetEntityIds().Add(11);
        var position = new DVector3(SpaceConstants.PlanetRadiusMeters, 0, 0);
        group.CurrentOrbit = new OrbitState
        {
            positionSystem = (SystemVec3)position,
            velocitySystem = (SystemVec3)(SurfaceFrame.SurfaceVelocity(position, 2 * Math.PI / 60000) - new DVector3(20, 0, 0))
        };
        ((Dictionary<int, SpaceEntity>)AccessTools.Field(typeof(SpaceGameComp), "entities").GetValue(space)).Add(11, entity);
        ((Dictionary<int, SpaceEntityGroup>)AccessTools.Field(typeof(SpaceGameComp), "groups").GetValue(space)).Add(7, group);
        int destroyed = -1;
        space.GroupDestroyed += id => destroyed = id;
        player = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction)); player.loadID = 9;
        var patch = new Harmony("PFL.Landing.AiTouchdown");
        patch.Patch(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer)),
            prefix: new HarmonyMethod(typeof(LandingAiTouchdownTests), nameof(SupplyPlayer)));
        try
        {
            Current.Game = game;
            AccessTools.Method(typeof(SpaceGameComp), "CheckPlanetCollision").Invoke(space, new object[] { group, 123d });

            Assert.Null(space.GetGroupById(7));
            Assert.Null(space.GetEntityById(11));
            Assert.Equal(7, destroyed);
            // AI 组不产生等待访问任务（有图玩家才走 SurfaceTouchdownService.Capture）。
            Assert.True(string.IsNullOrEmpty(group.LandingTaskId));
            Assert.Empty(Current.Game.Maps);
        }
        finally { patch.UnpatchAll(patch.Id); Current.Game = previous; player = null; }
    }

    [Fact]
    public void PlayerMultiPartGroupTouchingDownIsWreckedNotTasked()
    {
        Game previous = Current.Game;
        var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
        AccessTools.Field(typeof(Game), "tickManager").SetValue(game, RuntimeHelpers.GetUninitializedObject(typeof(TickManager)));
        AccessTools.Field(typeof(Game), "maps").SetValue(game, new List<Map>());
        var space = new SpaceGameComp(game);
        game.components = new List<GameComponent> { space };
        var entity = new SpaceEntity(11) { MapId = 42, HasMap = true, GroupId = 7 };
        entity.SetParts(new List<SpacePart> { new SpacePart { partId = 1 }, new SpacePart { partId = 2 } });
        var group = new SpaceEntityGroup(7)
        {
            IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 1, FactionId = 9
        };
        group.GetEntityIds().Add(11);
        var position = new DVector3(SpaceConstants.PlanetRadiusMeters, 0, 0);
        group.CurrentOrbit = new OrbitState
        {
            positionSystem = (SystemVec3)position,
            velocitySystem = (SystemVec3)(SurfaceFrame.SurfaceVelocity(position, 2 * Math.PI / 60000) - new DVector3(20, 0, 0))
        };
        ((Dictionary<int, SpaceEntity>)AccessTools.Field(typeof(SpaceGameComp), "entities").GetValue(space)).Add(11, entity);
        ((Dictionary<int, SpaceEntityGroup>)AccessTools.Field(typeof(SpaceGameComp), "groups").GetValue(space)).Add(7, group);
        int destroyed = -1;
        space.GroupDestroyed += id => destroyed = id;
        player = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction)); player.loadID = 9;
        var patch = new Harmony("PFL.Landing.PlayerMultiPart");
        patch.Patch(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer)),
            prefix: new HarmonyMethod(typeof(LandingAiTouchdownTests), nameof(SupplyPlayer)));
        try
        {
            Current.Game = game;
            AccessTools.Method(typeof(SpaceGameComp), "CheckPlanetCollision").Invoke(space, new object[] { group, 123d });

            Assert.Null(space.GetGroupById(7));
            Assert.Null(space.GetEntityById(11));
            Assert.Equal(7, destroyed);
            Assert.True(string.IsNullOrEmpty(group.LandingTaskId));
            Assert.Empty(Current.Game.Maps);
        }
        finally { patch.UnpatchAll(patch.Id); Current.Game = previous; player = null; }
    }
}
