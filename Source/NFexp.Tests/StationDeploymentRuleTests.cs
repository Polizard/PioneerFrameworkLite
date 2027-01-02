using System;
using System.Collections.Generic;
using NFexp.Ground;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace NFexp.Tests;

/// <summary>T3：首站核心舱在轨部署条件规则（不启动游戏；地图生成/真实落位由游戏内验收）。</summary>
public sealed class StationDeploymentRuleTests
{
    private sealed class World : IDisposable
    {
        private readonly Game? previous;
        public readonly Game Game;
        public readonly CraftRegistry Registry;
        public readonly CraftMountService Mounts;
        public readonly SpaceGameComp SpaceGame;

        public World()
        {
            previous = Current.Game;
            Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
            Game.components = new List<GameComponent>();
            Current.Game = Game;
            Registry = CraftRegistry.Require();
            Mounts = CraftMountService.Require();
            SpaceGame = new SpaceGameComp(Game);
            Game.components.Add(SpaceGame);
        }

        public void Dispose() => Current.Game = previous;
    }

    private static ModuleDeploymentContext Context(int craftId) => new()
    {
        category = CraftModuleCategory.Core,
        moduleDefName = StationPreset.CoreModuleDefName,
        craftId = craftId,
        craftExists = true,
        craftOperational = true,
        craftHasMap = false,
        craftState = CraftState.Ready,
        craftPayloadBound = true,
        craftFactionId = 0, playerFactionId = 0,
        payloadCrewCapacity = 0f,
        payloadOccupantCount = 0
    };

    private static CraftRecord CraftWithOrbit(World world, DVector3 position, DVector3 velocity, int factionId, out SpaceEntityGroup group)
    {
        CraftRecord craft = world.Registry.CreateCraft(null, CraftKind.Payload, "首站核心舱", factionId);
        craft.state = CraftState.Ready;
        int groupId = 700 + world.Registry.Crafts.Count * 2;
        int entityId = groupId + 1;
        group = new SpaceEntityGroup(groupId, factionId)
        {
            IsActive = true, IsMovable = true, IsCollidable = true, CelestialBodyId = 0,
            CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)position, velocitySystem = (SystemVec3)velocity, rotation = DQuaternion.identity
            }
        };
        var entity = new SpaceEntity(entityId, factionId)
        {
            GroupId = groupId, HasMap = false, IsMovable = true, IsAffectedByGravity = true, CanInteract = false, IsSelectable = true
        };
        world.SpaceGame.RegisterGroup(group);
        world.SpaceGame.RegisterEntity(entity);
        craft.entityId = entityId;
        craft.groupId = groupId;
        return craft;
    }

    [Fact]
    public void Rule_AllowsIndependentPlayerCoreInRealOrbit_AndRejectsMissingEntityOrLowAltitude()
    {
        using var world = new World();
        var rule = new NFexpCoreDeploymentRule();
        CraftRecord craft = CraftWithOrbit(world, new DVector3(7_000_000, 0, 0), new DVector3(0, 0, 7_500), 0, out _);
        ModuleDeploymentDecision ok = rule.Evaluate(Context(craft.craftId));
        Assert.True(ok.allowed, ok.message);

        CraftRecord noEntity = world.Registry.CreateCraft(null, CraftKind.Payload, "无实体核心舱", 0);
        noEntity.state = CraftState.Ready;
        ModuleDeploymentDecision rejected = rule.Evaluate(Context(noEntity.craftId));
        Assert.False(rejected.allowed);
        Assert.Contains("尚未分离为独立真实实体/编队", rejected.message);

        CraftRecord low = CraftWithOrbit(world, new DVector3(4_000_000, 0, 0), new DVector3(0, 0, 100), 0, out _);
        ModuleDeploymentDecision lowDecision = rule.Evaluate(Context(low.craftId));
        Assert.False(lowDecision.allowed);
        Assert.Contains("高度未离开天体表面", lowDecision.message);
    }

    [Fact]
    public void Rule_IgnoresOtherModules_AndRejectsNonPlayerCore()
    {
        using var world = new World();
        var rule = new NFexpCoreDeploymentRule();
        CraftRecord craft = CraftWithOrbit(world, new DVector3(7_000_000, 0, 0), new DVector3(0, 0, 7_500), 42, out _);
        ModuleDeploymentDecision enemy = rule.Evaluate(Context(craft.craftId));
        Assert.False(enemy.allowed);
        Assert.Contains("不归玩家控制", enemy.message);

        ModuleDeploymentContext other = Context(craft.craftId);
        other.moduleDefName = "PF_CraftModule_Core_Habitat";
        ModuleDeploymentDecision allowed = rule.Evaluate(other);
        Assert.True(allowed.allowed);
        Assert.Contains("非首站核心舱", allowed.message);
    }
}
